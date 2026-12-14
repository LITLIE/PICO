using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    // A single outstanding request bounds memory and leaves the queue available for edits and heartbeats.
    internal sealed class RoomModelSync
    {
        internal const int Protocol = 1;
        internal const int MaxModels = 32;
        internal const int ChunkBytes = 96 * 1024;
        private readonly HashSet<string> shared = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> pending = new Queue<string>();
        private readonly string participant;
        private readonly Func<string, byte[]> lookup;
        private readonly Action<string, byte[]> install;
        private string current;
        private byte[] buffer;
        private int offset;
        internal string Session { get; }
        internal bool Busy => current != null;
        internal int SharedCount => shared.Count;
        internal bool Shared(string id) => shared.Contains(id);

        internal RoomModelSync(string session, string participant, Func<string, byte[]> lookup, Action<string, byte[]> install)
        {
            if (string.IsNullOrWhiteSpace(session) || session.Length > 128 || string.IsNullOrWhiteSpace(participant))
                throw new InvalidDataException("模型同步缺少房间或参与者");
            Session = session;
            this.participant = participant;
            this.lookup = lookup;
            this.install = install;
        }

        internal static bool IsModelMessage(RoomMessageKind kind) => kind >= RoomMessageKind.ModelOffer && kind <= RoomMessageKind.ModelReady;

        internal RoomWireMessage Offer(IEnumerable<string> ids)
        {
            if (participant != "pc" || Busy) throw new InvalidOperationException("已有模型正在发送");
            foreach (string id in ids)
            {
                if (shared.Contains(id)) continue;
                if (!StaticModel.ValidId(id) || pending.Contains(id) || pending.Count + shared.Count >= MaxModels)
                    throw new InvalidDataException("共享模型目录无效");
                pending.Enqueue(id);
            }
            return NextOffer();
        }

        private RoomWireMessage NextOffer()
        {
            if (pending.Count == 0) return null;
            current = pending.Dequeue();
            buffer = lookup(current);
            offset = 0;
            if (buffer == null || buffer.Length < 12 || buffer.Length > StaticModel.MaximumBytes) throw new InvalidDataException("主机缺少模型包");
            return Packet(RoomMessageKind.ModelOffer);
        }

        internal RoomWireMessage Handle(RoomWireMessage message, string sender)
        {
            if (message.protocolVersion != 1 || message.modelProtocol != Protocol || message.sessionId != Session ||
                message.clientId != sender || !StaticModel.ValidId(message.modelId) || message.modelBytes < 12 ||
                message.modelBytes > StaticModel.MaximumBytes) throw new InvalidDataException("模型同步上下文无效");
            if (participant != "pc" && message.kind == RoomMessageKind.ModelOffer)
            {
                if (Busy || message.modelOffset != 0 || shared.Count >= MaxModels || shared.Contains(message.modelId))
                    throw new InvalidDataException("重复或乱序的模型公告");
                current = message.modelId;
                buffer = lookup(current);
                if (buffer != null)
                {
                    if (buffer.Length != message.modelBytes || StaticModel.IdFor(buffer) != current)
                        throw new InvalidDataException("已缓存的模型与公告不一致");
                    return Ready();
                }
                buffer = new byte[message.modelBytes];
                offset = 0;
                return Packet(RoomMessageKind.ModelRequest);
            }
            if (!Busy || message.modelId != current || message.modelBytes != buffer.Length || message.modelOffset != offset)
                throw new InvalidDataException("模型分块序号无效");
            if (participant == "pc")
            {
                if (message.kind == RoomMessageKind.ModelReady && (offset == 0 || offset == buffer.Length))
                {
                    Complete();
                    return NextOffer();
                }
                if (message.kind != RoomMessageKind.ModelRequest || offset >= buffer.Length) throw new InvalidDataException("模型请求无效");
                var reply = Packet(RoomMessageKind.ModelChunk);
                int length = Math.Min(ChunkBytes, buffer.Length - offset);
                reply.modelData = Convert.ToBase64String(buffer, offset, length);
                offset += length;
                return reply;
            }
            int expected = Math.Min(ChunkBytes, buffer.Length - offset);
            if (message.kind != RoomMessageKind.ModelChunk || message.modelData == null || message.modelData.Length != ((expected + 2) / 3) * 4)
                throw new InvalidDataException("模型分块长度无效");
            byte[] chunk = Convert.FromBase64String(message.modelData);
            if (chunk.Length != expected) throw new InvalidDataException("模型数据不完整");
            Buffer.BlockCopy(chunk, 0, buffer, offset, expected);
            offset += expected;
            if (offset < buffer.Length) return Packet(RoomMessageKind.ModelRequest);
            if (StaticModel.IdFor(buffer) != current) throw new InvalidDataException("模型内容校验失败");
            install(current, buffer);
            return Ready();
        }

        private RoomWireMessage Packet(RoomMessageKind kind) => new RoomWireMessage
        {
            kind = kind, sessionId = Session, clientId = participant, modelProtocol = Protocol,
            modelId = current, modelBytes = buffer.Length, modelOffset = offset
        };

        private RoomWireMessage Ready()
        {
            var ready = Packet(RoomMessageKind.ModelReady);
            Complete();
            return ready;
        }

        private void Complete()
        {
            shared.Add(current);
            buffer = null;
            current = null;
            offset = 0;
        }
    }
}
