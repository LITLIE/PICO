using System;
using System.IO;
using System.Text;

namespace Jiangnan.Networking
{
    public static class MessageFrameCodec
    {
        public const int MaximumBodyBytes = 1048576;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string ReadMessage(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            byte[] header = new byte[4];
            int firstByte = stream.ReadByte();
            if (firstByte < 0)
            {
                return null;
            }

            header[0] = (byte)firstByte;
            ReadExactly(stream, header, 1, 3);
            uint bodyLength = ((uint)header[0] << 24) |
                              ((uint)header[1] << 16) |
                              ((uint)header[2] << 8) |
                              header[3];
            if (bodyLength == 0 || bodyLength > MaximumBodyBytes)
            {
                throw new InvalidDataException("The message body length must be between one byte and one MiB.");
            }

            byte[] body = new byte[(int)bodyLength];
            ReadExactly(stream, body, 0, body.Length);
            try
            {
                return StrictUtf8.GetString(body);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException("The message body is not valid UTF-8.", exception);
            }
        }

        public static void WriteMessage(Stream stream, string message)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            int byteCount;
            try
            {
                byteCount = StrictUtf8.GetByteCount(message);
            }
            catch (EncoderFallbackException exception)
            {
                throw new InvalidDataException("The message contains invalid Unicode surrogate data.", exception);
            }

            if (byteCount == 0 || byteCount > MaximumBodyBytes)
            {
                throw new InvalidDataException("The message body length must be between one byte and one MiB.");
            }

            byte[] body = StrictUtf8.GetBytes(message);
            uint bodyLength = (uint)body.Length;
            byte[] header =
            {
                (byte)((bodyLength >> 24) & 255u),
                (byte)((bodyLength >> 16) & 255u),
                (byte)((bodyLength >> 8) & 255u),
                (byte)(bodyLength & 255u)
            };

            stream.Write(header, 0, header.Length);
            stream.Write(body, 0, body.Length);
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            int remaining = count;
            int destinationOffset = offset;
            while (remaining > 0)
            {
                int received = stream.Read(buffer, destinationOffset, remaining);
                if (received == 0)
                {
                    throw new EndOfStreamException("The connection ended partway through a message frame.");
                }

                remaining -= received;
                destinationOffset += received;
            }
        }
    }
}
