using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class TcpTransportTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "TcpTransport.LoopbackBidirectionalFramesPreserveOrder", LoopbackBidirectionalFramesPreserveOrder);
            Run(passed, "TcpTransport.InvalidFramesCloseWithoutEscapingWorker", InvalidFramesCloseWithoutEscapingWorker);
            Run(passed, "TcpTransport.ReceiveQueueHasCountAndByteBounds", ReceiveQueueHasCountAndByteBounds);
            Run(passed, "TcpTransport.InvalidWriterInputNeverEntersQueue", InvalidWriterInputNeverEntersQueue);
            Run(passed, "TcpTransport.SendQueueBackpressureIsExplicit", SendQueueBackpressureIsExplicit);
            Run(passed, "TcpTransport.DisposeInterruptsBlockedWorkers", DisposeInterruptsBlockedWorkers);
            Run(passed, "TcpTransport.RefusesAdditionalParticipantWithoutReplacingPeer", RefusesAdditionalParticipantWithoutReplacingPeer);
            Run(passed, "TcpTransport.DisconnectCanBeReleasedBeforeReconnect", DisconnectCanBeReleasedBeforeReconnect);
            Run(passed, "TcpTransport.FastRejoinWaitsForMainThreadDrain", FastRejoinWaitsForMainThreadDrain);
            Run(passed, "TcpTransport.PortConflictDoesNotStopExistingHost", PortConflictDoesNotStopExistingHost);
            Run(passed, "TcpTransport.InvalidEndpointsAndStoppedListenerAreExplicit", InvalidEndpointsAndStoppedListenerAreExplicit);
            return passed;
        }

        private static void LoopbackBidirectionalFramesPreserveOrder()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0))
            using (FramedTcpPeer client = FramedTcpPeer.Connect("127.0.0.1", host.Port, 3000))
            {
                FramedTcpPeer server = TakePeer(host);
                for (int index = 0; index < 40; index++)
                {
                    Require(client.TrySend("client-院落😀-" + index, out string clientReason), "Client frame was not queued: " + clientReason);
                    Require(server.TrySend("host-透窗借塔-" + index, out string serverReason), "Host frame was not queued: " + serverReason);
                }

                List<string> serverMessages = ReceiveCount(server, 40);
                List<string> clientMessages = ReceiveCount(client, 40);
                for (int index = 0; index < 40; index++)
                {
                    Require(serverMessages[index] == "client-院落😀-" + index, "Client-to-host ordering or Unicode changed.");
                    Require(clientMessages[index] == "host-透窗借塔-" + index, "Host-to-client ordering or Unicode changed.");
                }

                Require(!client.IsClosed && !server.IsClosed, "A healthy exchange must remain connected.");
            }
        }

        private static void InvalidFramesCloseWithoutEscapingWorker()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0))
            using (TcpClient malformed = new TcpClient(AddressFamily.InterNetwork))
            {
                malformed.Connect(IPAddress.Loopback, host.Port);
                FramedTcpPeer peer = TakePeer(host);
                malformed.GetStream().Write(new byte[] { 0, 0, 0, 0 }, 0, 4);
                WaitUntil(() => peer.IsClosed, "An invalid frame length must close the peer.");
                Require(!string.IsNullOrWhiteSpace(peer.CloseReason) && peer.CloseReason.Contains("InvalidDataException"),
                    "Frame failure should be retained as a readable peer close reason.");
                Require(peer.PendingReceiveCount == 0, "A malformed frame cannot become an application message.");
            }
        }

        private static void ReceiveQueueHasCountAndByteBounds()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0, 128, 2))
            using (TcpClient rawClient = new TcpClient(AddressFamily.InterNetwork))
            {
                rawClient.Connect(IPAddress.Loopback, host.Port);
                FramedTcpPeer server = TakePeer(host);
                NetworkStream stream = rawClient.GetStream();
                MessageFrameCodec.WriteMessage(stream, "first");
                MessageFrameCodec.WriteMessage(stream, "second");
                MessageFrameCodec.WriteMessage(stream, "third");
                WaitUntil(() => server.IsClosed, "Receive queue overflow should close the peer instead of growing forever.");
                Require(server.PendingReceiveCount == 2 && server.CloseReason.Contains("receive queue"), "Receive count capacity was not enforced.");
                Require(server.TryReceive(out string first) && first == "first" && server.TryReceive(out string second) && second == "second",
                    "Complete frames already received before close must remain drainable in order.");
            }

            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0, 128, 128))
            using (TcpClient rawClient = new TcpClient(AddressFamily.InterNetwork))
            {
                rawClient.Connect(IPAddress.Loopback, host.Port);
                rawClient.SendTimeout = 3000;
                FramedTcpPeer server = TakePeer(host);
                string body = new string('x', MessageFrameCodec.MaximumBodyBytes);
                for (int index = 0; index < 4; index++)
                {
                    try
                    {
                        MessageFrameCodec.WriteMessage(rawClient.GetStream(), body);
                    }
                    catch (IOException)
                    {
                        break;
                    }
                }

                WaitUntil(() => server.IsClosed, "Receive byte budget should close the peer.");
                Require(server.PendingReceiveCount <= 3 && server.CloseReason.Contains("receive queue"),
                    "Receive memory budget must include frame headers and remain below four MiB.");
            }
        }

        private static void InvalidWriterInputNeverEntersQueue()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0))
            using (FramedTcpPeer client = FramedTcpPeer.Connect("127.0.0.1", host.Port))
            {
                FramedTcpPeer server = TakePeer(host);
                string[] invalid = { null, string.Empty, "\ud800", new string('x', MessageFrameCodec.MaximumBodyBytes + 1) };
                foreach (string message in invalid)
                {
                    Require(!client.TrySend(message, out string reason) && !string.IsNullOrWhiteSpace(reason), "Invalid payload should be rejected with a reason.");
                }

                Require(client.PendingSendCount == 0 && server.PendingReceiveCount == 0, "Invalid output must not enter either queue.");
                Require(client.TrySend("valid-after-rejection", out string validReason), "Invalid output must not poison a healthy peer: " + validReason);
                Require(ReceiveCount(server, 1)[0] == "valid-after-rejection", "A valid later frame was not delivered.");
            }
        }

        private static void SendQueueBackpressureIsExplicit()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                using (TcpClient sender = new TcpClient(AddressFamily.InterNetwork))
                {
                    sender.SendBufferSize = 1024;
                    sender.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                    using (TcpClient unread = listener.AcceptTcpClient())
                    using (FramedTcpPeer peer = new FramedTcpPeer(sender, 1, 128, 5000))
                    {
                        unread.ReceiveBufferSize = 1024;
                        string payload = new string('q', MessageFrameCodec.MaximumBodyBytes);
                        bool sawQueueLimit = false;
                        for (int index = 0; index < 16; index++)
                        {
                            if (!peer.TrySend(payload, out string reason))
                            {
                                Require(reason.Contains("send queue"), "Backpressure should be distinct from malformed payload or connection failure.");
                                sawQueueLimit = true;
                                break;
                            }
                        }

                        Require(sawQueueLimit && peer.PendingSendCount <= 1, "The bounded sender must reject additional work when its peer does not read.");
                    }
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        private static void DisposeInterruptsBlockedWorkers()
        {
            FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0);
            FramedTcpPeer client = FramedTcpPeer.Connect("127.0.0.1", host.Port);
            FramedTcpPeer server = TakePeer(host);
            Stopwatch elapsed = Stopwatch.StartNew();
            try
            {
                client.Dispose();
                WaitUntil(() => server.IsClosed, "Closing a peer should release the remote blocking read.");
                host.Dispose();
                Require(client.WorkersStopped && server.WorkersStopped && host.WorkerStopped, "Dispose must stop all owned network worker threads.");
                Require(elapsed.ElapsedMilliseconds < 4000, "Network disposal cannot leave an unbounded join/read wait.");
                Require(!client.TrySend("after-close", out string reason) && !string.IsNullOrWhiteSpace(reason), "A closed peer cannot accept sends.");
            }
            finally
            {
                client.Dispose();
                host.Dispose();
            }
        }

        private static void RefusesAdditionalParticipantWithoutReplacingPeer()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0))
            using (FramedTcpPeer firstClient = FramedTcpPeer.Connect("127.0.0.1", host.Port))
            {
                FramedTcpPeer firstServer = TakePeer(host);
                host.RefusalMessage = "room-full";
                using (TcpClient additional = new TcpClient(AddressFamily.InterNetwork))
                {
                    additional.ReceiveTimeout = 3000;
                    additional.Connect(IPAddress.Loopback, host.Port);
                    string refusal = MessageFrameCodec.ReadMessage(additional.GetStream());
                    Require(refusal == "room-full", "An additional participant should receive the caller-supplied refusal frame.");
                    WaitUntil(() => host.RejectedConnections == 1, "Host should record the refused connection.");
                    Require(ReferenceEquals(host.ActivePeer, firstServer) && !firstClient.IsClosed, "A refused newcomer cannot replace the existing peer.");
                }
            }
        }

        private static void DisconnectCanBeReleasedBeforeReconnect()
        {
            using (FramedTcpHost host = new FramedTcpHost(IPAddress.Loopback, 0))
            {
                FramedTcpPeer firstClient = FramedTcpPeer.Connect("127.0.0.1", host.Port);
                FramedTcpPeer firstServer = TakePeer(host);
                firstClient.Close();
                WaitUntil(() => firstServer.IsClosed, "Host should detect a remote disconnect.");
                Require(host.ReleaseClosedPeer(), "The owner should explicitly release a drained, closed peer.");
                firstClient.Dispose();
                using (FramedTcpPeer secondClient = FramedTcpPeer.Connect("127.0.0.1", host.Port))
                {
                    FramedTcpPeer secondServer = TakePeer(host);
                    Require(!ReferenceEquals(firstServer, secondServer), "Reconnect must create a fresh transport peer.");
                    Require(secondClient.TrySend("new-connection", out string reason), "Reconnected send failed: " + reason);
                    Require(ReceiveCount(secondServer, 1)[0] == "new-connection", "Reconnected transport cannot receive old or duplicate data.");
                }
            }
        }

        private static void FastRejoinWaitsForMainThreadDrain()
        {
            using (var host = new FramedTcpHost(IPAddress.Loopback, 0))
            using (var first = FramedTcpPeer.Connect("127.0.0.1", host.Port))
            {
                FramedTcpPeer server = TakePeer(host);
                first.Close();
                WaitUntil(() => server.IsClosed, "Expected closed peer before main-thread drain.");
                using (var next = FramedTcpPeer.Connect("127.0.0.1", host.Port))
                {
                    Require(next.TrySend("returning", out _), "Early reconnect could not queue its hello.");
                    System.Threading.Thread.Sleep(50);
                    Require(host.ReleaseClosedPeer(), "Main thread did not own the old peer during drain.");
                    Require(ReceiveCount(TakePeer(host), 1)[0] == "returning" && host.RejectedConnections == 0,
                        "Reconnection was rejected while the closed peer awaited drain.");
                }
            }
        }

        private static void PortConflictDoesNotStopExistingHost()
        {
            using (FramedTcpHost first = new FramedTcpHost(IPAddress.Loopback, 0))
            {
                bool rejected = false;
                try
                {
                    using (FramedTcpHost conflict = new FramedTcpHost(IPAddress.Loopback, first.Port))
                    {
                    }
                }
                catch (SocketException)
                {
                    rejected = true;
                }

                Require(rejected, "An occupied listener port must produce an explicit socket failure.");
                using (FramedTcpPeer client = FramedTcpPeer.Connect("127.0.0.1", first.Port))
                {
                    Require(TakePeer(first) != null && !first.IsClosed, "A failed competing listener cannot stop the existing room.");
                }
            }
        }

        private static void InvalidEndpointsAndStoppedListenerAreExplicit()
        {
            RequireArgumentFailure(() => FramedTcpPeer.Connect("not-an-ip-address", 47777));
            RequireArgumentFailure(() => FramedTcpPeer.Connect("::1", 47777));
            RequireArgumentFailure(() => FramedTcpPeer.Connect("127.0.0.1", 0));
            RequireArgumentFailure(() => FramedTcpPeer.Connect("127.0.0.1", 65536));
            RequireArgumentFailure(() => new FramedTcpHost(IPAddress.IPv6Loopback, 0));
            FramedTcpHost stopped = new FramedTcpHost(IPAddress.Loopback, 0);
            int port = stopped.Port;
            stopped.Dispose();
            Require(stopped.WorkerStopped && stopped.IsClosed, "Stopping a listener must release its accept thread.");
            bool failed = false;
            try
            {
                using (FramedTcpPeer unused = FramedTcpPeer.Connect("127.0.0.1", port, 1000))
                {
                }
            }
            catch (SocketException)
            {
                failed = true;
            }
            catch (TimeoutException)
            {
                failed = true;
            }

            Require(failed, "Connecting to a stopped listener must fail instead of reporting a ready session.");
        }

        private static FramedTcpPeer TakePeer(FramedTcpHost host)
        {
            FramedTcpPeer peer = null;
            WaitUntil(() => host.TryTakeAcceptedPeer(out peer), "The host did not expose its accepted peer.");
            return peer;
        }

        private static List<string> ReceiveCount(FramedTcpPeer peer, int expected)
        {
            List<string> messages = new List<string>();
            WaitUntil(() =>
            {
                while (peer.TryReceive(out string message))
                {
                    messages.Add(message);
                }

                return messages.Count >= expected;
            }, "The expected TCP frames were not received. " + peer.CloseReason);
            Require(messages.Count == expected, "Transport delivered an unexpected extra frame.");
            return messages;
        }

        private static void WaitUntil(Func<bool> condition, string failure, int timeoutMilliseconds = 3000)
        {
            Stopwatch timer = Stopwatch.StartNew();
            while (!condition())
            {
                if (timer.ElapsedMilliseconds >= timeoutMilliseconds)
                {
                    throw new InvalidOperationException(failure);
                }

                Thread.Sleep(5);
            }
        }

        private static void RequireArgumentFailure(Action action)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                return;
            }

            throw new InvalidOperationException("An invalid endpoint must fail validation before networking.");
        }

        private static void Run(List<string> passed, string name, Action test)
        {
            test();
            passed.Add(name);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition)
            {
                throw new InvalidOperationException(failure);
            }
        }
    }
}
