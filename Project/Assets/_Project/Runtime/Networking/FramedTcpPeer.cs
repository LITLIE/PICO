using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jiangnan.Networking
{
    public sealed class FramedTcpPeer : IDisposable
    {
        public const int MaximumQueuedBytes = 4 * 1024 * 1024;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly TcpClient client;
        private readonly NetworkStream stream;
        private readonly object sendGate = new object();
        private readonly object receiveGate = new object();
        private readonly Queue<QueuedMessage> sendQueue = new Queue<QueuedMessage>();
        private readonly ConcurrentQueue<QueuedMessage> receiveQueue = new ConcurrentQueue<QueuedMessage>();
        private readonly AutoResetEvent sendSignal = new AutoResetEvent(false);
        private readonly int sendQueueCapacity;
        private readonly int receiveQueueCapacity;
        private readonly Thread senderThread;
        private readonly Thread receiverThread;
        private int queuedSendBytes;
        private int queuedReceiveBytes;
        private int closed;
        private int disposed;
        private int senderFinished;
        private int receiverFinished;
        private int signalDisposed;
        private string closeReason;

        public bool IsClosed => Volatile.Read(ref closed) != 0;
        public string CloseReason => Volatile.Read(ref closeReason);
        public string RemoteEndPoint { get; }
        public bool WorkersStopped => !senderThread.IsAlive && !receiverThread.IsAlive;

        public int PendingSendCount
        {
            get
            {
                lock (sendGate)
                {
                    return sendQueue.Count;
                }
            }
        }

        public int PendingReceiveCount
        {
            get
            {
                lock (receiveGate)
                {
                    return receiveQueue.Count;
                }
            }
        }

        public FramedTcpPeer(TcpClient client, int sendQueueCapacity = 128, int receiveQueueCapacity = 128, int ioTimeoutMilliseconds = 10000)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }

            if (sendQueueCapacity < 1 || receiveQueueCapacity < 1 || ioTimeoutMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(sendQueueCapacity), "Queue capacities and the I/O timeout must be positive.");
            }

            this.client = client;
            this.sendQueueCapacity = sendQueueCapacity;
            this.receiveQueueCapacity = receiveQueueCapacity;
            try
            {
                client.NoDelay = true;
                client.SendTimeout = ioTimeoutMilliseconds;
                client.ReceiveTimeout = ioTimeoutMilliseconds;
                RemoteEndPoint = client.Client.RemoteEndPoint == null ? string.Empty : client.Client.RemoteEndPoint.ToString();
                stream = client.GetStream();
                senderThread = new Thread(SendLoop) { IsBackground = true, Name = "Jiangnan TCP sender" };
                receiverThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "Jiangnan TCP receiver" };
                senderThread.Start();
                receiverThread.Start();
            }
            catch
            {
                Close("The connection could not initialize.");
                if (senderThread != null && senderThread.IsAlive)
                {
                    senderThread.Join(1000);
                }

                if (Interlocked.Exchange(ref signalDisposed, 1) == 0)
                {
                    sendSignal.Dispose();
                }
                throw;
            }
        }

        public static FramedTcpPeer Connect(string ipv4Address, int port, int connectTimeoutMilliseconds = 5000,
            int sendQueueCapacity = 128, int receiveQueueCapacity = 128, int ioTimeoutMilliseconds = 10000)
        {
            if (!IPAddress.TryParse(ipv4Address, out IPAddress address) || address.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new ArgumentException("Enter a numeric IPv4 address.", nameof(ipv4Address));
            }

            if (port < 1 || port > 65535 || connectTimeoutMilliseconds < 1 || sendQueueCapacity < 1 ||
                receiveQueueCapacity < 1 || ioTimeoutMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Use a valid port and positive timeout and queue capacities.");
            }

            TcpClient connectingClient = new TcpClient(AddressFamily.InterNetwork);
            Task connectTask = null;
            try
            {
                connectTask = connectingClient.ConnectAsync(address, port);
                bool completed;
                try
                {
                    completed = connectTask.Wait(connectTimeoutMilliseconds);
                }
                catch (AggregateException)
                {
                    connectTask.GetAwaiter().GetResult();
                    throw;
                }

                if (!completed)
                {
                    connectingClient.Dispose();
                    connectTask.ContinueWith(completedTask => GC.KeepAlive(completedTask.Exception),
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    throw new TimeoutException("The host did not accept the TCP connection before the timeout.");
                }

                connectTask.GetAwaiter().GetResult();
                return new FramedTcpPeer(connectingClient, sendQueueCapacity, receiveQueueCapacity, ioTimeoutMilliseconds);
            }
            catch
            {
                connectingClient.Dispose();
                throw;
            }
        }

        public bool TrySend(string message, out string reason)
        {
            reason = null;
            if (IsClosed)
            {
                reason = CloseReason ?? "The connection is closed.";
                return false;
            }

            if (message == null)
            {
                reason = "A message is required.";
                return false;
            }

            int bodyBytes;
            try
            {
                bodyBytes = StrictUtf8.GetByteCount(message);
            }
            catch (EncoderFallbackException)
            {
                reason = "The message contains invalid Unicode surrogate data.";
                return false;
            }

            if (bodyBytes < 1 || bodyBytes > MessageFrameCodec.MaximumBodyBytes)
            {
                reason = "The message body must contain one byte to one MiB of UTF-8 data.";
                return false;
            }

            int frameBytes = bodyBytes + 4;
            lock (sendGate)
            {
                if (IsClosed)
                {
                    reason = CloseReason ?? "The connection is closed.";
                    return false;
                }

                if (sendQueue.Count >= sendQueueCapacity || queuedSendBytes > MaximumQueuedBytes - frameBytes)
                {
                    reason = "The send queue is full. Wait for the host or reconnect if it has stopped responding.";
                    return false;
                }

                sendQueue.Enqueue(new QueuedMessage(message, frameBytes));
                queuedSendBytes += frameBytes;
            }

            try
            {
                sendSignal.Set();
            }
            catch (ObjectDisposedException)
            {
                reason = CloseReason ?? "The connection closed while queuing the message.";
                return false;
            }

            return true;
        }

        public bool TryReceive(out string message)
        {
            lock (receiveGate)
            {
                if (!receiveQueue.TryDequeue(out QueuedMessage queued))
                {
                    message = null;
                    return false;
                }

                queuedReceiveBytes -= queued.FrameBytes;
                message = queued.Message;
                return true;
            }
        }

        public void Close(string reason = "The connection was closed locally.")
        {
            if (Interlocked.CompareExchange(ref closed, 1, 0) != 0)
            {
                return;
            }

            Volatile.Write(ref closeReason, string.IsNullOrWhiteSpace(reason) ? "The connection is closed." : reason);
            lock (sendGate)
            {
                sendQueue.Clear();
                queuedSendBytes = 0;
            }

            try
            {
                client.Close();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                sendSignal.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            Close();
            bool senderStopped = StopWorker(senderThread);
            bool receiverStopped = StopWorker(receiverThread);
            lock (receiveGate)
            {
                while (receiveQueue.TryDequeue(out QueuedMessage discarded))
                {
                    GC.KeepAlive(discarded);
                }
                queuedReceiveBytes = 0;
            }

            if (senderStopped && receiverStopped || Volatile.Read(ref senderFinished) != 0 && Volatile.Read(ref receiverFinished) != 0)
            {
                DisposeSignalOnce();
            }
        }

        private void SendLoop()
        {
            try
            {
                while (!IsClosed)
                {
                    QueuedMessage next = null;
                    lock (sendGate)
                    {
                        if (sendQueue.Count > 0)
                        {
                            next = sendQueue.Dequeue();
                            queuedSendBytes -= next.FrameBytes;
                        }
                    }

                    if (next == null)
                    {
                        sendSignal.WaitOne(250);
                        continue;
                    }

                    if (!IsClosed)
                    {
                        MessageFrameCodec.WriteMessage(stream, next.Message);
                    }
                }
            }
            catch (Exception exception)
            {
                if (!IsClosed)
                {
                    Close("TCP send failed: " + exception.GetType().Name + ": " + exception.Message);
                }
            }
            finally
            {
                Volatile.Write(ref senderFinished, 1);
                DisposeSignalAfterWorkers();
            }
        }

        private void ReceiveLoop()
        {
            try
            {
                while (!IsClosed)
                {
                    string message = MessageFrameCodec.ReadMessage(stream);
                    if (message == null)
                    {
                        Close("The remote participant closed the connection.");
                        return;
                    }

                    int frameBytes = StrictUtf8.GetByteCount(message) + 4;
                    bool overflow = false;
                    lock (receiveGate)
                    {
                        if (IsClosed)
                        {
                            return;
                        }

                        if (receiveQueue.Count >= receiveQueueCapacity || queuedReceiveBytes > MaximumQueuedBytes - frameBytes)
                        {
                            overflow = true;
                        }
                        else
                        {
                            receiveQueue.Enqueue(new QueuedMessage(message, frameBytes));
                            queuedReceiveBytes += frameBytes;
                        }
                    }

                    if (overflow)
                    {
                        Close("The receive queue is full. The application could not keep up with the incoming messages.");
                        return;
                    }
                }
            }
            catch (Exception exception)
            {
                if (!IsClosed)
                {
                    Close("TCP receive failed: " + exception.GetType().Name + ": " + exception.Message);
                }
            }
            finally
            {
                Volatile.Write(ref receiverFinished, 1);
                DisposeSignalAfterWorkers();
            }
        }

        private void DisposeSignalAfterWorkers()
        {
            if (Volatile.Read(ref disposed) != 0 && Volatile.Read(ref senderFinished) != 0 && Volatile.Read(ref receiverFinished) != 0)
            {
                DisposeSignalOnce();
            }
        }

        private void DisposeSignalOnce()
        {
            if (Interlocked.Exchange(ref signalDisposed, 1) == 0)
            {
                sendSignal.Dispose();
            }
        }

        private static bool StopWorker(Thread worker)
        {
            if (worker == null || !worker.IsAlive)
            {
                return true;
            }

            if (Thread.CurrentThread == worker)
            {
                return false;
            }

            return worker.Join(1000);
        }

        private sealed class QueuedMessage
        {
            public string Message { get; }
            public int FrameBytes { get; }

            public QueuedMessage(string message, int frameBytes)
            {
                Message = message;
                FrameBytes = frameBytes;
            }
        }
    }
}
