using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class FrameCodecTests
    {
        public static List<string> RunAll()
        {
            List<string> checks = new List<string>();
            CheckRoundTrip(checks);
            CheckSingleByteSegments(checks);
            CheckCoalescedFrames(checks);
            CheckUtf8ByteLength(checks);
            CheckLengthBoundaries(checks);
            CheckTruncatedFrames(checks);
            CheckInvalidUtf8(checks);
            CheckCleanDisconnect(checks);
            CheckRejectedWritesAreAtomic(checks);
            CheckNullArguments(checks);
            CheckStreamOwnership(checks);
            return checks;
        }

        private static void CheckRoundTrip(List<string> checks)
        {
            const string message = "{\"type\":\"Hello\",\"version\":1}";
            using (MemoryStream stream = new MemoryStream())
            {
                MessageFrameCodec.WriteMessage(stream, message);
                stream.Position = 0;
                Require(MessageFrameCodec.ReadMessage(stream) == message, "Valid ASCII frame did not round-trip.");
                Require(MessageFrameCodec.ReadMessage(stream) == null, "The consumed frame left unexpected bytes.");
            }

            checks.Add("FrameCodec: ASCII JSON round-trip");
        }

        private static void CheckSingleByteSegments(List<string> checks)
        {
            const string message = "{\"name\":\"咫尺江南\"}";
            byte[] frame = Encode(message);
            using (SegmentedReadStream stream = new SegmentedReadStream(frame, 1))
            {
                Require(MessageFrameCodec.ReadMessage(stream) == message, "One-byte fragmented frame did not round-trip.");
            }

            checks.Add("FrameCodec: one-byte header and body segmentation");
        }

        private static void CheckCoalescedFrames(List<string> checks)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                MessageFrameCodec.WriteMessage(stream, "first");
                MessageFrameCodec.WriteMessage(stream, "second");
                MessageFrameCodec.WriteMessage(stream, "第三");
                stream.Position = 0;
                Require(MessageFrameCodec.ReadMessage(stream) == "first", "First coalesced frame is incorrect.");
                Require(MessageFrameCodec.ReadMessage(stream) == "second", "Second coalesced frame is incorrect.");
                Require(MessageFrameCodec.ReadMessage(stream) == "第三", "Third coalesced frame is incorrect.");
                Require(MessageFrameCodec.ReadMessage(stream) == null, "Coalesced frame stream did not end cleanly.");
            }

            checks.Add("FrameCodec: coalesced messages read in order");
        }

        private static void CheckUtf8ByteLength(List<string> checks)
        {
            const string message = "院😀";
            byte[] frame = Encode(message);
            Require(frame[0] == 0 && frame[1] == 0 && frame[2] == 0 && frame[3] == 7,
                "Length header must count UTF-8 bytes rather than UTF-16 characters.");
            Require(frame.Length == 11, "Multibyte frame has an incorrect total size.");
            using (MemoryStream stream = new MemoryStream(frame))
            {
                Require(MessageFrameCodec.ReadMessage(stream) == message, "Supplementary Unicode did not round-trip.");
            }

            checks.Add("FrameCodec: UTF-8 byte length and supplementary Unicode");
        }

        private static void CheckLengthBoundaries(List<string> checks)
        {
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 0, 0, 0 }, "Zero body length was accepted.");
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 16, 0, 1 }, "A body length over one MiB was accepted.");
            ExpectReadFailure<InvalidDataException>(new byte[] { 255, 255, 255, 255 }, "Unsigned maximum length was accepted.");
            string maximumMessage = new string('x', MessageFrameCodec.MaximumBodyBytes);
            byte[] maximumFrame = Encode(maximumMessage);
            Require(maximumFrame[0] == 0 && maximumFrame[1] == 16 && maximumFrame[2] == 0 && maximumFrame[3] == 0,
                "The maximum valid length must use unsigned big-endian encoding.");
            using (MemoryStream stream = new MemoryStream(maximumFrame))
            {
                Require(MessageFrameCodec.ReadMessage(stream) == maximumMessage, "The exact maximum body length was rejected.");
            }

            checks.Add("FrameCodec: zero, maximum, oversized and unsigned-overflow lengths");
        }

        private static void CheckTruncatedFrames(List<string> checks)
        {
            ExpectReadFailure<EndOfStreamException>(new byte[] { 0 }, "A one-byte partial header was accepted.");
            ExpectReadFailure<EndOfStreamException>(new byte[] { 0, 0, 0 }, "A three-byte partial header was accepted.");
            ExpectReadFailure<EndOfStreamException>(new byte[] { 0, 0, 0, 2 }, "An absent body was accepted.");
            ExpectReadFailure<EndOfStreamException>(new byte[] { 0, 0, 0, 2, 65 }, "A partial body was accepted.");
            checks.Add("FrameCodec: partial header and partial body disconnects");
        }

        private static void CheckInvalidUtf8(List<string> checks)
        {
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 0, 0, 2, 0xc3, 0x28 }, "Malformed UTF-8 was accepted.");
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 0, 0, 2, 0xc0, 0xaf }, "Overlong UTF-8 was accepted.");
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 0, 0, 3, 0xed, 0xa0, 0x80 }, "UTF-8 encoded surrogate was accepted.");
            ExpectReadFailure<InvalidDataException>(new byte[] { 0, 0, 0, 1, 0xe4 }, "Truncated UTF-8 codepoint was accepted.");
            checks.Add("FrameCodec: malformed, overlong, surrogate and incomplete UTF-8 rejected");
        }

        private static void CheckCleanDisconnect(List<string> checks)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                Require(MessageFrameCodec.ReadMessage(stream) == null, "Empty input must be a clean disconnect.");
            }

            checks.Add("FrameCodec: clean disconnect before header");
        }

        private static void CheckRejectedWritesAreAtomic(List<string> checks)
        {
            ExpectUnchangedWrite<ArgumentNullException>(null, "A null message was accepted.");
            ExpectUnchangedWrite<InvalidDataException>(string.Empty, "An empty message was accepted.");
            ExpectUnchangedWrite<InvalidDataException>("\ud800", "An unpaired high surrogate was accepted.");
            ExpectUnchangedWrite<InvalidDataException>("\udc00", "An unpaired low surrogate was accepted.");
            ExpectUnchangedWrite<InvalidDataException>(new string('x', MessageFrameCodec.MaximumBodyBytes + 1),
                "An oversized ASCII body was accepted.");
            ExpectUnchangedWrite<InvalidDataException>(new string('院', MessageFrameCodec.MaximumBodyBytes / 3 + 1),
                "An oversized multibyte body was accepted.");
            checks.Add("FrameCodec: invalid writer input rejected before any stream mutation");
        }

        private static void CheckNullArguments(List<string> checks)
        {
            Expect<ArgumentNullException>(() => MessageFrameCodec.ReadMessage(null), "A null input stream was accepted.");
            Expect<ArgumentNullException>(() => MessageFrameCodec.WriteMessage(null, "valid"), "A null output stream was accepted.");
            checks.Add("FrameCodec: null streams rejected");
        }

        private static void CheckStreamOwnership(List<string> checks)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                MessageFrameCodec.WriteMessage(stream, "retain");
                Require(stream.CanWrite, "The writer closed its caller-owned stream.");
                stream.Position = 0;
                Require(MessageFrameCodec.ReadMessage(stream) == "retain", "Ownership check frame was incorrect.");
                Require(stream.CanRead, "The reader closed its caller-owned stream.");
            }

            checks.Add("FrameCodec: caller-owned stream remains open");
        }

        private static byte[] Encode(string message)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                MessageFrameCodec.WriteMessage(stream, message);
                return stream.ToArray();
            }
        }

        private static void ExpectReadFailure<TException>(byte[] bytes, string failureMessage) where TException : Exception
        {
            using (SegmentedReadStream stream = new SegmentedReadStream(bytes, 1))
            {
                Expect<TException>(() => MessageFrameCodec.ReadMessage(stream), failureMessage);
            }
        }

        private static void ExpectUnchangedWrite<TException>(string message, string failureMessage) where TException : Exception
        {
            using (MemoryStream stream = new MemoryStream())
            {
                byte[] sentinel = Encoding.ASCII.GetBytes("existing");
                stream.Write(sentinel, 0, sentinel.Length);
                long initialLength = stream.Length;
                long initialPosition = stream.Position;
                Expect<TException>(() => MessageFrameCodec.WriteMessage(stream, message), failureMessage);
                Require(stream.Length == initialLength && stream.Position == initialPosition,
                    "Rejected output changed stream length or position.");
                byte[] actual = stream.ToArray();
                for (int index = 0; index < sentinel.Length; index++)
                {
                    Require(actual[index] == sentinel[index], "Rejected output changed existing bytes.");
                }
            }
        }

        private static void Expect<TException>(Action action, string failureMessage) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException(failureMessage);
        }

        private static void Require(bool condition, string failureMessage)
        {
            if (!condition)
            {
                throw new InvalidOperationException(failureMessage);
            }
        }

        private sealed class SegmentedReadStream : Stream
        {
            private readonly MemoryStream source;
            private readonly int maximumReadBytes;

            public SegmentedReadStream(byte[] bytes, int maximumReadBytes)
            {
                source = new MemoryStream(bytes, false);
                this.maximumReadBytes = maximumReadBytes;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => source.Length;
            public override long Position
            {
                get => source.Position;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return source.Read(buffer, offset, Math.Min(count, maximumReadBytes));
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    source.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
