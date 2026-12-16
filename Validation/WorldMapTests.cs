using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class WorldMapTests
    {
        private sealed class World : IMonotonicClock
        {
            public double Seconds => 1;
            public readonly AssetCatalog Catalog = new AssetCatalog("maps", new[] { new AssetDefinition("box", .5f, .5f, .5f, 2f) });
            public readonly SpaceAuthority Host;
            public readonly string Epoch;
            public World()
            {
                Host = new SpaceAuthority(Catalog, new SpaceRules(-6, 6, -6, 6, 60, Catalog), this, "session");
                Host.ReplaceDocument(WorldMap.Create());
                Epoch = Host.Snapshot().documentEpoch;
            }
            public EditCommand Command(EditCommandType type, string id = null) => new EditCommand
            {
                type = type, clientId = "host", sessionId = "session", documentEpoch = Epoch,
                commandId = Guid.NewGuid().ToString("N"), entityId = id ?? Guid.NewGuid().ToString("N")
            };
            public CommandResult Extend(int x, int z)
            {
                EditCommand edit = Command(EditCommandType.ExtendTile);
                edit.tileX = x;
                edit.tileZ = z;
                return Host.Apply(edit);
            }
            public CommandResult Create(float x, float z, string id = null)
            {
                EditCommand edit = Command(EditCommandType.Create, id);
                edit.assetId = "box";
                edit.transform = new EntityTransform { positionMeters = new PositionMeters(x, 0, z) };
                return Host.Apply(edit);
            }
            public CommandResult Undo()
            {
                Require(Host.TryGetUndoTarget("host", out string command, out string entity, out int version, out string error), error);
                EditCommand edit = Command(EditCommandType.Undo, entity);
                edit.expectedEntityVersion = version;
                edit.undoTargetCommandId = command;
                return Host.Apply(edit);
            }
        }

        private static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("WorldMap: " + detail);
        }

        public static List<string> RunAll()
        {
            var passed = new List<string>();
            TestTransport(passed);
            var scene = new World();
            SpaceDocument world = scene.Host.Snapshot();
            Require(world.tiles.Count == 25 && world.Tile(-2, 2) != null && Math.Abs(WorldMap.OverviewScale(world) - 1f / 60) < 1e-6f,
                "Initial dimensions");
            Require(WorldMap.TileAt(-5.001) == -1 && WorldMap.TileAt(-5) == 0 && WorldMap.TileAt(5) == 1, "Signed seam mapping");
            Require(!scene.Extend(3, 3).accepted && !scene.Create(24.51f, 0).accepted && scene.Create(24.5f, 0).accepted, "Invisible boundary");
            Require(scene.Extend(3, 0).accepted && scene.Create(25, 0).accepted && !scene.Create(25, 5).accepted, "Irregular corner footprint");
            passed.Add("WorldMap.SignedSeamsAndIrregularFootprints");
            for (int ring = 3; ring <= 5; ring++)
                for (int z = -ring; z <= ring; z++)
                    for (int x = -ring; x <= ring; x++)
                        if (Math.Max(Math.Abs(x), Math.Abs(z)) == ring && (x != 3 || z != 0) &&
                            (ring != 5 || (x < 5 && z < 5)) && Math.Min(Math.Abs(x), Math.Abs(z)) != ring)
                            Require(scene.Extend(x, z).accepted, "Side expansion");
                        else if (x == ring && z == ring)
                        {
                            Require(scene.Extend(-ring, -ring).accepted, "SW corner");
                            if (ring < 5) Require(scene.Extend(-ring, ring).accepted && scene.Extend(ring, -ring).accepted &&
                                scene.Extend(ring, ring).accepted, "Remaining corners");
                        }
            Require(scene.Host.Snapshot().tiles.Count == 100, "100 m square");
            for (int x = 5; x <= 105; x++) Require(scene.Extend(x, 0).accepted, "East extension");
            Require(scene.Create(1050.125f, 0).accepted && WorldMap.OverviewScale(scene.Host.Snapshot()) < 1f / 2000, "Remote tile");
            passed.Add("WorldMap.FourDirections100mAndBeyond1km");
            for (int i = 0; i < 72; i++) Require(scene.Create(i - 40, -11).accepted, "World object limit");
            Require(scene.Host.Snapshot().entities.Count == 75, "Object count changed");
            passed.Add("WorldMap.MoreThan60Objects");
            scene = new World();
            Require(scene.Create(-14, 0, "moving").accepted, "Original object");
            Require(scene.Host.AcquireEdit("session", scene.Epoch, "host", "moving").Granted, "Lease");
            var move = scene.Command(EditCommandType.SetTransform, "moving");
            move.expectedEntityVersion = 1;
            move.transform = new EntityTransform { positionMeters = new PositionMeters(16, 0, 0) };
            Require(scene.Host.Apply(move).accepted && scene.Host.Apply(move).isReplay, "Migration replay");
            world = scene.Host.Snapshot();
            Require(world.entities.Count == 1 && world.entities[0].entityId == "moving" && world.Tile(-1, 0).revision == 2 &&
                world.Tile(2, 0).revision == 1 && world.revision == 2, "Cross-tile revision");
            Require(scene.Undo().accepted && scene.Host.Snapshot().entities[0].transform.positionMeters.x == -14 &&
                scene.Host.Snapshot().Tile(2, 0).revision == 2, "Undo migration");
            passed.Add("WorldMap.AtomicMoveReplayAndUndo");
            var sky = scene.Command(EditCommandType.SetSky);
            sky.sky = WorldMap.Dusk;
            Require(scene.Host.Apply(sky).accepted && scene.Host.Snapshot().environmentPreset == WorldMap.Dusk &&
                scene.Undo().accepted && scene.Host.Snapshot().environmentPreset == WorldMap.Day, "Sky undo");
            Require(scene.Extend(3, 0).accepted, "Extra ground");
            Require(scene.Host.UpdateVisitorPose("session", scene.Epoch, "guest", true, new PositionMeters(26, 0, 0)) == null,
                "Guest cannot visit expansion");
            Require(!scene.Create(26, 0).accepted && !scene.Undo().accepted, "Guest trapped by edit");
            world = scene.Host.Snapshot();
            PositionMeters end = GardenTraversal.Slide(scene.Catalog, world.entities, new PositionMeters(24, 0, 0),
                new PositionMeters(2, 0, 0), out bool blocked, world);
            Require(!blocked && Math.Abs(end.x - 26f) < .001f, "Walk over seam");
            scene.Host.Disconnect("guest");
            Require(scene.Undo().accepted && scene.Host.Snapshot().Tile(3, 0) == null, "Undo extension after disconnect");
            passed.Add("WorldMap.SkyVisitorProtectionAndSeamWalking");
            var yard = new SpaceDocument { documentId = "yard", documentEpoch = "legacy", templateId = "graybox" };
            var copy = WorldMap.Create(yard);
            Require(copy.documentId != yard.documentId && yard.tiles == null && yard.environmentPreset == "neutral", "Original courtyard changed");
            scene.Host.ReplaceDocument(yard);
            Require(VisitorSafety.ValidateFloorPosition(new PositionMeters(10, 0, 0), scene.Host.Snapshot()) != null &&
                WorldMap.OverviewScale(scene.Host.Snapshot()) == 1f / 15, "Legacy yard boundaries");
            passed.Add("WorldMap.LegacyCopyAndReturn");
            return passed;
        }

        private static RoomWorldSync.Receiver ReceiveWorld(SpaceDocument world, SpaceDocument previous, out int pages)
        {
            var sender = new RoomWorldSync.Sender(world, new RoomWireMessage
            {
                kind = previous == null ? RoomMessageKind.Welcome : RoomMessageKind.WorldRepair,
                sessionId = "room", clientId = "pc"
            });
            RoomWireMessage page = sender.Index(0);
            Require(page.snapshot.entities.Count == 0 && page.worldAssets.Length == 1, "First page must contain the asset and tile index");
            var receiver = new RoomWorldSync.Receiver(page.Clone(), previous, new PositionMeters(100, 0, 0));
            pages = 0;
            SpaceDocument firstView = null;
            while (true)
            {
                Require(++pages < 200 && page.snapshot.entities.Count <= RoomWorldSync.ObjectsPerPage &&
                    page.snapshot.tiles.Count <= RoomWorldSync.TilesPerPage, "World transport page budget");
                RoomWireMessage request = receiver.Receive(page.Clone(), "guest");
                SpaceDocument near = receiver.NearPreview();
                if (near != null)
                {
                    Require(previous == null && firstView == null && receiver.Context.snapshot == null &&
                        request.kind == RoomMessageKind.WorldRequest && near.entities.Count == 1200 && near.Tile(15, 0).loading &&
                        !near.Tile(10, 0).loading && near.entities.TrueForAll(item => WorldMap.TileAt(item.transform.positionMeters.x) == 10),
                        "Near preview mixed in an incomplete page or acknowledged the world early");
                    firstView = near;
                }
                if (request.kind == RoomMessageKind.WorldReady)
                {
                    Require(previous != null || firstView != null && firstView.entities.Count == 1200 && firstView.Tile(15, 0).loading,
                        "Missing or mutated near view");
                    Require(receiver.Context.snapshot.tiles.TrueForAll(tile => !tile.loading), "Preview flags reached the final replica");
                    return receiver;
                }
                if (request.snapshot.tiles.Count > 0 && receiver.Downloaded == 0 && previous == null)
                    Require(request.snapshot.tiles[0].x == 10, "Near tile was not requested first");
                page = sender.Respond(request.Clone());
            }
        }

        private static void TestTransport(List<string> passed)
        {
            SpaceDocument world = WorldMap.Create();
            for (int x = 3; x <= 570; x++) world.tiles.Add(new WorldTile { x = x, z = 0, revision = 1 });
            for (int i = 0; i < 6000; i++)
            {
                float coordinate = i < 1200 ? 100f : (i % 99 + 15) * WorldMap.TileSize;
                world.entities.Add(new SceneEntity { entityId = "parcel-" + i, entityVersion = 1, assetId = "box",
                    transform = new EntityTransform { positionMeters = new PositionMeters(coordinate, 0, 0) } });
            }
            var transfer = ReceiveWorld(world, null, out int pages);
            SpaceDocument client = transfer.Context.snapshot;
            Require(transfer.Downloaded == 6000 && client.tiles.Count == 593 && client.entities.Count == 6000 && pages > 60,
                "Large world pagination");
            passed.Add("WorldSync.593Tiles6000ObjectsNearbyFirstAndDensePages");
            passed.Add("WorldSync.PreviewAfter1200NearbyObjectsBefore4800RemoteObjects");
            SpaceDocument moved = world.Clone();
            moved.revision++;
            moved.entities[0].entityVersion++;
            moved.entities[0].transform.positionMeters.x = -21f;
            moved.Tile(-2, 0).revision++;
            moved.Tile(10, 0).revision++;
            SpaceDocument delta = RoomWorldSync.Delta(world, moved);
            Require(delta.tiles.Count == 2 && delta.entities.Count == 1, "Unchanged objects leaked into delta");
            SpaceDocument result = RoomWorldSync.ApplyDelta(client, delta);
            Require(result != null && result.entities.Count == 6000 && result.entities.Find(e => e.entityId == "parcel-0").transform.positionMeters.x == -21f,
                "Invalid move delta");
            Require(RoomWorldSync.ApplyDelta(result, delta) == null && client.Tile(-2, 0).revision == 0, "Duplicate delta or mutation of source");
            delta.tiles[0].revision++;
            Require(RoomWorldSync.ApplyDelta(client, delta) == null, "Per-tile revision gap accepted");
            passed.Add("WorldSync.AtomicSingleEntityMigrationAndRejectStaleRevision");
            moved.revision++;
            moved.environmentPreset = WorldMap.Dusk;
            transfer = ReceiveWorld(moved, client, out _);
            Require(transfer.Downloaded == 1200 && transfer.Context.snapshot.entities.Count == 6000 &&
                transfer.Context.snapshot.environmentPreset == WorldMap.Dusk, "Repair must download only changed partitions");
            passed.Add("WorldSync.GapRepairReused4800UnchangedObjects");
            SpaceDocument removed = moved.Clone();
            removed.revision++;
            removed.entities.RemoveAt(0);
            removed.Tile(-2, 0).revision++;
            removed.tiles.RemoveAt(removed.tiles.Count - 1);
            SpaceDocument patched = RoomWorldSync.ApplyDelta(moved, RoomWorldSync.Delta(moved, removed));
            Require(patched != null && patched.Tile(570, 0) == null && patched.entities.Count == 5999, "Tiles and object tombstones");
            passed.Add("WorldSync.RemovalAndTileUndo");
        }
    }
}
