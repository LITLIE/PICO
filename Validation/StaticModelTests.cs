using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Domain;
using Jiangnan.Networking;
using Jiangnan.Persistence;

namespace Jiangnan.Validation
{
    public static class StaticModelTests
    {
        public static List<string> RunAll()
        {
            var passed = new List<string>();
            byte[] bytes = MakeModel();
            string id = StaticModel.IdFor(bytes);
            StaticModel model = StaticModel.Decode(bytes, id);
            Require(model.Triangles == 1 && model.Spec.WidthMeters == 2f && model.Spec.DepthMeters == 0.02f &&
                model.Spec.HeightMeters == 1f && model.Spec.DisplayName == "Art");
            passed.Add("Models: bounded geometry, floor origin and minimum proxy thickness");

            var catalog = EditorAssetLibrary.Catalog;
            var rules = new SpaceRules(-6f, 6f, -6f, 6f, 60, catalog);
            var authority = new SpaceAuthority(catalog, rules, new Clock(), "room");
            int initialCount = EditorAssetLibrary.Items.Count;
            try
            {
                EditorAssetLibrary.RegisterModel(model);
                EditorAssetLibrary.RegisterModel(model);
                Require(EditorAssetLibrary.Items.Count == initialCount + 1 && catalog.TryGet(id, out _));
                var command = new EditCommand
                {
                    sessionId = authority.SessionId, documentEpoch = authority.Snapshot().documentEpoch,
                    commandId = "place", clientId = "pc", entityId = "art", type = EditCommandType.Create,
                    assetId = id, transform = new EntityTransform()
                };
                Require(authority.Apply(command).accepted);
                var snapshot = authority.Snapshot();
                Require(WorkDocumentValidator.Validate(snapshot, catalog, rules) == null);
                Require(VisitorSafety.ValidateStandingPosition(catalog, snapshot.entities, new PositionMeters()) != null);
                Require(JiangnanCourtyardTemplate.CreateOcclusionProxies(snapshot).Count == 1);
                snapshot.entities[0].transform.positionMeters.x = 5.5f;
                Require(WorkDocumentValidator.Validate(snapshot, catalog, rules) != null);
                passed.Add("Models: idempotent registration reaches existing authority, work, visitor and occlusion rules");
            }
            finally { EditorAssetLibrary.ClearModels(); }
            Require(!catalog.TryGet(id, out _) && EditorAssetLibrary.Items.Count == initialCount);
            Require(WorkDocumentValidator.Validate(authority.Snapshot(), catalog, rules) != null);
            passed.Add("Models: missing content rejects work without replacing it");

            Reject(() => StaticModel.Decode(bytes, StaticModel.Prefix + new string('0', 64)));
            byte[] invalid = (byte[])bytes.Clone();
            invalid[invalid.Length - 1] = 1;
            Reject(() => StaticModel.Decode(invalid, StaticModel.IdFor(invalid)));
            Array.Copy(BitConverter.GetBytes(float.NaN), 0, invalid, 15, 4);
            Reject(() => StaticModel.Decode(invalid, StaticModel.IdFor(invalid)));
            Require(!StaticModel.ValidId("model../outside") && !StaticModel.ValidId(id.ToUpperInvariant()));
            passed.Add("Models: reject mismatched hashes, out-of-range indices, invalid floats and paths");

            byte[] largeModel = MakeModel(17000);
            Require(CheckTransfer(largeModel, false) == 3);
            Require(CheckTransfer(largeModel, true) == 0);
            passed.Add("Models: three-chunk transfer, verified installation, cache hit and repeat refresh");
            CheckBadTransfer(bytes);
            passed.Add("Models: interrupted, reordered, corrupt or cross-room chunks cannot install");
            return passed;
        }

        public static int CheckTransfer(byte[] bytes, bool cached)
        {
            string id = StaticModel.IdFor(bytes);
            var host = new RoomModelSync("room", "pc", _ => bytes, null);
            int installs = 0, chunks = 0;
            var client = new RoomModelSync("room", "vr", _ => cached ? bytes : null, (key, packet) =>
            {
                Require(StaticModel.Decode(packet, key).Spec.Id == id);
                installs++;
            });
            RoomWireMessage next = host.Offer(new[] { id });
            while (next != null)
            {
                if (next.kind == RoomMessageKind.ModelChunk)
                {
                    Require(next.modelData.Length < MessageFrameCodec.MaximumBodyBytes - 4096);
                    chunks++;
                }
                Require(!host.Shared(id) && chunks < 100);
                RoomWireMessage response = client.Handle(next.Clone(), "pc");
                next = host.Handle(response.Clone(), "vr");
            }
            Require(host.Shared(id) && client.Shared(id) && !host.Busy && !client.Busy);
            Require(installs == (cached ? 0 : 1) && chunks == (cached ? 0 : (bytes.Length + RoomModelSync.ChunkBytes - 1) / RoomModelSync.ChunkBytes));
            Require(host.Offer(new[] { id }) == null);
            return chunks;
        }

        private static void CheckBadTransfer(byte[] bytes)
        {
            var host = new RoomModelSync("room", "pc", _ => bytes, null);
            var client = new RoomModelSync("room", "vr", _ => null, (_, __) => throw new Exception("Corrupt transfer installed"));
            var offer = host.Offer(new[] { StaticModel.IdFor(bytes) });
            var request = client.Handle(offer, "pc");
            var chunk = host.Handle(request, "vr");
            Require(host.Busy && client.Busy && host.SharedCount == 0 && client.SharedCount == 0);
            var wrong = chunk.Clone();
            wrong.modelOffset++;
            Reject(() => client.Handle(wrong, "pc"));
            wrong = chunk.Clone();
            wrong.sessionId = "different";
            Reject(() => client.Handle(wrong, "pc"));
            chunk.modelData = Convert.ToBase64String(new byte[bytes.Length]);
            Reject(() => client.Handle(chunk, "pc"));
            Require(host.SharedCount == 0 && client.SharedCount == 0);
        }

        private static byte[] MakeModel(int triangles = 1)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(0x314d5350);
                writer.Write((ushort)3);
                writer.Write((ushort)1);
                writer.Write(3);
                writer.Write(new byte[] { 65, 114, 116 });
                foreach (float f in new float[] { -1,0,0,0,0, 1,0,0,1,0, 0,1,0,0,1, 1,1,1 }) writer.Write(f);
                writer.Write(0); // no texture
                writer.Write(triangles * 3);
                for (int index = 0; index < triangles; index++)
                {
                    writer.Write(0);
                    writer.Write(1);
                    writer.Write(2);
                }
                return stream.ToArray();
            }
        }

        private static void Reject(Action attempt)
        {
            try { attempt(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid model input accepted");
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new Exception("Static model regression");
        }

        private sealed class Clock : IMonotonicClock { public double Seconds => 0d; }
    }
}
