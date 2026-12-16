using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Jiangnan.Networking
{
    public sealed class FramedTcpHost : IDisposable
    {
        private readonly TcpListener listener;
        private readonly Thread acceptThread;
        private readonly object peerGate = new object();
        private readonly int sendQueueCapacity;
        private readonly int receiveQueueCapacity;
        private readonly int ioTimeoutMilliseconds;
        private FramedTcpPeer activePeer;
        private bool acceptedPeerPending;
        private int closed;
        private int disposed;
        private int rejectedConnections;
        private string lastError;
        private string refusalMessage;

        public int Port { get; }
        public bool IsClosed => Volatile.Read(ref closed) != 0;
        public bool WorkerStopped => !acceptThread.IsAlive;
        public int RejectedConnections => Volatile.Read(ref rejectedConnections);
        public string LastError => Volatile.Read(ref lastError);

        public FramedTcpPeer ActivePeer
        {
            get
            {
                lock (peerGate)
                {
                    return activePeer;
                }
            }
        }

        public string RefusalMessage
        {
            get => Volatile.Read(ref refusalMessage);
            set
            {
                if (value != null)
                {
                    int bytes = new UTF8Encoding(false, true).GetByteCount(value);
                    if (bytes < 1 || bytes > 4096)
                    {
                        throw new ArgumentException("A refusal message must contain one to 4096 UTF-8 bytes.", nameof(value));
                    }
                }

                Volatile.Write(ref refusalMessage, value);
            }
        }

        public FramedTcpHost(int port = 47777, int sendQueueCapacity = 128, int receiveQueueCapacity = 128,
            int ioTimeoutMilliseconds = 10000)
            : this(IPAddress.Loopback, port, sendQueueCapacity, receiveQueueCapacity, ioTimeoutMilliseconds)
        {
        }

        public FramedTcpHost(IPAddress bindAddress, int port, int sendQueueCapacity = 128, int receiveQueueCapacity = 128,
            int ioTimeoutMilliseconds = 10000)
        {
            if (bindAddress == null || bindAddress.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new ArgumentException("An IPv4 bind address is required.", nameof(bindAddress));
            }

            if (port < 0 || port > 65535 || sendQueueCapacity < 1 || receiveQueueCapacity < 1 || ioTimeoutMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(port), "Use a valid port and positive timeout and queue capacities.");
            }

            this.sendQueueCapacity = sendQueueCapacity;
            this.receiveQueueCapacity = receiveQueueCapacity;
            this.ioTimeoutMilliseconds = ioTimeoutMilliseconds;
            listener = new TcpListener(bindAddress, port);
            listener.Server.ExclusiveAddressUse = true;
            try
            {
                listener.Start(2);
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Jiangnan TCP listener" };
                acceptThread.Start();
            }
            catch
            {
                listener.Stop();
                throw;
            }
        }

        public bool TryTakeAcceptedPeer(out FramedTcpPeer peer)
        {
            lock (peerGate)
            {
                if (!acceptedPeerPending || activePeer == null)
                {
                    peer = null;
                    return false;
                }

                acceptedPeerPending = false;
                peer = activePeer;
                return true;
            }
        }

        public bool ReleaseClosedPeer()
        {
            FramedTcpPeer released;
            lock (peerGate)
            {
                if (activePeer == null || !activePeer.IsClosed)
                {
                    return false;
                }

                released = activePeer;
                activePeer = null;
                acceptedPeerPending = false;
                Monitor.PulseAll(peerGate);
            }

            released.Dispose();
            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref closed, 1);
            listener.Stop();
            FramedTcpPeer released;
            lock (peerGate)
            {
                released = activePeer;
                activePeer = null;
                acceptedPeerPending = false;
                Monitor.PulseAll(peerGate);
            }

            if (released != null)
            {
                released.Dispose();
            }

            if (acceptThread != null && acceptThread.IsAlive && Thread.CurrentThread != acceptThread)
            {
                acceptThread.Join(1000);
            }
        }

        private void AcceptLoop()
        {
            try
            {
                while (!IsClosed)
                {
                    TcpClient incoming = listener.AcceptTcpClient();
                    bool rejected;
                    lock (peerGate)
                    {
                        // The receiver detects EOF before the main thread drains the last
                        // acknowledgements and releases its participant. Give it a frame.
                        if (!IsClosed && activePeer != null && activePeer.IsClosed)
                            Monitor.Wait(peerGate, 1000);
                        rejected = IsClosed || activePeer != null;
                        if (!rejected)
                        {
                            try
                            {
                                activePeer = new FramedTcpPeer(incoming, sendQueueCapacity, receiveQueueCapacity, ioTimeoutMilliseconds);
                                acceptedPeerPending = true;
                            }
                            catch (Exception exception)
                            {
                                Volatile.Write(ref lastError, "A TCP peer could not start: " + exception.GetType().Name + ": " + exception.Message);
                                incoming.Dispose();
                            }
                        }
                    }

                    if (rejected)
                    {
                        Interlocked.Increment(ref rejectedConnections);
                        SendRefusalAndClose(incoming);
                    }
                }
            }
            catch (Exception exception)
            {
                if (!IsClosed)
                {
                    Volatile.Write(ref lastError, "TCP listening stopped: " + exception.GetType().Name + ": " + exception.Message);
                    Interlocked.Exchange(ref closed, 1);
                    listener.Stop();
                    lock (peerGate)
                    {
                        activePeer?.Close("The host listener stopped unexpectedly.");
                    }
                }
            }
        }

        private void SendRefusalAndClose(TcpClient incoming)
        {
            try
            {
                string message = RefusalMessage;
                if (!IsClosed && message != null)
                {
                    incoming.SendTimeout = 1000;
                    MessageFrameCodec.WriteMessage(incoming.GetStream(), message);
                }
            }
            catch (Exception exception)
            {
                if (!IsClosed)
                {
                    Volatile.Write(ref lastError, "An additional participant was refused: " + exception.GetType().Name + ": " + exception.Message);
                }
            }
            finally
            {
                incoming.Dispose();
            }
        }
    }
}
