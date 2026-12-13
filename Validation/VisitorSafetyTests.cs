using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class VisitorSafetyTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            GeometryUsesRotatedFootprintAndBodyHeight();
            passed.Add("VisitorSafety.RotatedFootprintAndBodyHeight");
            GroundDecalsDoNotBlockButWaterDoes();
            passed.Add("VisitorSafety.GroundDecalsAndWater");
            AuthorityProtectsCreateTransformAndPreview();
            passed.Add("VisitorSafety.AuthorityCreateTransformPreview");
            UndoCannotRestoreObjectOverVisitor();
            passed.Add("VisitorSafety.UndoTransformAndDeleteRestore");
            VisitorContextAndExplicitRelease();
            passed.Add("VisitorSafety.ContextReleaseEpochDisconnect");
            RemotePoseProtectsLocalHostAndClearsExplicitly();
            passed.Add("VisitorSafety.RemotePoseProtectsHost");
            SweptMovementBlocksAndSlides();
            passed.Add("VisitorSafety.ContinuousWallSlideNoTunneling");
            OpeningsAndPavilionRemainTraversable();
            passed.Add("VisitorSafety.PavilionPostsAndMoonCorridor");
            TraversalPreservesCommittedDocument();
            passed.Add("VisitorSafety.WaterBoundaryAndNoDocumentMutation");
            return passed;
        }

        private static void SweptMovementBlocksAndSlides()
        {
            List<SceneEntity> entities = new List<SceneEntity> { new SceneEntity { entityId = "wall",
                assetId = "builtin.yard.wall", transform = Pose(0f, 0f, 1f) } };
            PositionMeters stop = GardenTraversal.Slide(EditorAssetLibrary.Catalog, entities, new PositionMeters(0f,0f,-2f),
                new PositionMeters(0f,0f,5f), out bool blocked);
            Require(blocked && stop.z < 0.451f && stop.z > 0.3f, "A long move tunneled through a thin wall.");
            PositionMeters slide = GardenTraversal.Slide(EditorAssetLibrary.Catalog, entities, new PositionMeters(0f,0f,0.4f),
                new PositionMeters(1f,0f,1f), out blocked);
            Require(blocked && slide.x > 0.98f && slide.z < 0.451f, "Diagonal movement must slide along a wall.");
        }

        private static void OpeningsAndPavilionRemainTraversable()
        {
            var entities = new List<SceneEntity>();
            var catalog = EditorAssetLibrary.Catalog;
            catalog.TryGet("builtin.yard.gazebo", out AssetDefinition pavilion);
            Require(VisitorSafety.ValidatePlacement(catalog, entities, pavilion, Pose(0f), new PositionMeters()) == null,
                "Pavilion floor must remain accessible between posts.");
            Require(VisitorSafety.ValidatePlacement(catalog, entities, pavilion, Pose(0f), new PositionMeters(0.816f,0f,0.816f)) != null,
                "Pavilion post must block walking.");
            catalog.TryGet("builtin.yard.moon-wall", out AssetDefinition gate);
            Require(VisitorSafety.ValidatePlacement(catalog, entities, gate, Pose(0f), new PositionMeters()) == null &&
                VisitorSafety.ValidatePlacement(catalog, entities, gate, Pose(0f), new PositionMeters(1f,0f,0f)) != null,
                "Moon corridor must be open while its side masonry remains solid.");
        }

        private static void TraversalPreservesCommittedDocument()
        {
            var document = JiangnanCourtyardTemplate.CreateReference(false);
            long revision = document.revision;
            int count = document.entities.Count;
            PositionMeters before = document.entities[0].transform.positionMeters;
            var water = new List<SceneEntity> { new SceneEntity { entityId = "pool", assetId = "builtin.yard.pond", transform = Pose(0f,0f,2f) } };
            var stopped = GardenTraversal.Slide(EditorAssetLibrary.Catalog, water, new PositionMeters(), new PositionMeters(0f,0f,5f), out bool blocked);
            Require(blocked && stopped.z < 0.701f, "Water must block continuous walking despite its low height.");
            stopped = GardenTraversal.Slide(EditorAssetLibrary.Catalog, new List<SceneEntity>(), new PositionMeters(5f,0f,0f),
                new PositionMeters(1f,0f,1f), out blocked);
            Require(blocked && stopped.x <= VisitorSafety.MaximumFloorCoordinateMeters && stopped.z > 0.98f, "Courtyard boundary must slide rather than wrap.");
            GardenTraversal.Slide(EditorAssetLibrary.Catalog, document.entities, new PositionMeters(), new PositionMeters(1f,0f,0f), out _);
            Require(document.revision == revision && document.entities.Count == count &&
                document.entities[0].transform.positionMeters.x == before.x, "Walking mutated a committed layout.");
        }

        private static void GeometryUsesRotatedFootprintAndBodyHeight()
        {
            AssetCatalog catalog = EditorAssetLibrary.Catalog;
            List<SceneEntity> entities = new List<SceneEntity>();
            catalog.TryGet("builtin.yard.wall", out AssetDefinition wall);
            EntityTransform pose = Pose(0f, 0f, 0f, 90f);
            Require(VisitorSafety.ValidatePlacement(catalog, entities, wall, pose, new PositionMeters(0f, 0f, 1.8f)) != null,
                "Rotated wall must block a body along its long axis.");
            Require(VisitorSafety.ValidatePlacement(catalog, entities, wall, pose, new PositionMeters(1f, 0f, 0f)) == null,
                "Rotated wall should not use unrotated dimensions.");
            pose.positionMeters.y = 2f;
            Require(VisitorSafety.ValidatePlacement(catalog, entities, wall, pose, new PositionMeters(0f, 0f, 0f)) == null,
                "Geometry entirely above body height should not intersect ground observer.");
            Require(VisitorSafety.ValidateFloorPosition(new PositionMeters(float.NaN, 0f, 0f)) != null &&
                VisitorSafety.ValidateFloorPosition(new PositionMeters(6f, 0f, 0f)) != null &&
                VisitorSafety.ValidateFloorPosition(new PositionMeters(0f, 1.65f, 0f)) != null,
                "Nonfinite, out-of-bounds and eye-height values are not floor positions.");
        }

        private static void GroundDecalsDoNotBlockButWaterDoes()
        {
            AssetCatalog catalog = EditorAssetLibrary.Catalog;
            List<SceneEntity> entities = new List<SceneEntity>();
            catalog.TryGet("builtin.yard.paving", out AssetDefinition paving);
            catalog.TryGet("builtin.yard.pond", out AssetDefinition pond);
            Require(!paving.BlocksGroundTraversal && pond.BlocksGroundTraversal, "Traversal policy must come from catalog definitions.");
            Require(VisitorSafety.ValidatePlacement(catalog, entities, paving, Pose(0f), new PositionMeters()) == null,
                "Ground paving should not prevent entry.");
            Require(VisitorSafety.ValidatePlacement(catalog, entities, pond, Pose(0f), new PositionMeters()) != null,
                "Pond footprint must refuse a ground teleport even though it is thin.");
            entities.Add(new SceneEntity { entityId = "pond", assetId = pond.AssetId, transform = Pose(0f), entityVersion = 1 });
            Require(VisitorSafety.ValidateStandingPosition(catalog, entities, new PositionMeters()) != null,
                "Standing validation must consult committed water footprint.");
            Require(VisitorSafety.ValidateStandingPosition(catalog, entities, new PositionMeters(3f, 0f, 0f)) == null,
                "Clear courtyard position should remain usable.");
        }

        private static void AuthorityProtectsCreateTransformAndPreview()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Visitor(true, 0f) == null, "Visitor registration failed.");
            EditCommand blocked = fixture.Command(EditCommandType.Create, "blocked", 0f);
            CommandResult refused = fixture.Authority.Apply(blocked);
            Require(!refused.accepted && fixture.Authority.Snapshot().revision == 0, "Create may not cover a visitor.");
            Require(fixture.Authority.Apply(blocked).isReplay, "Safety rejection must participate in command deduplication.");
            EditCommand create = fixture.Command(EditCommandType.Create, "cube", 3f);
            Require(fixture.Authority.Apply(create).accepted, "Safe create failed.");
            fixture.Acquire("cube");
            Require(fixture.Authority.ValidateTransformPreview(fixture.Authority.SessionId, fixture.Epoch, "pc", "cube", Pose(0f)) != null,
                "Unsafe preview must not be accepted by authority.");
            EditCommand transform = fixture.Command(EditCommandType.SetTransform, "cube", 0f, 1);
            Require(!fixture.Authority.Apply(transform).accepted && fixture.Authority.Snapshot().revision == 1,
                "Unsafe transform changed committed state.");
            fixture.Clock.Now = 100d;
            Require(!fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "still-protected", 0f)).accepted,
                "Old pose does not silently remove protection while observer remains registered.");
        }

        private static void UndoCannotRestoreObjectOverVisitor()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "cube", 0f)).accepted, "Create setup failed.");
            fixture.Acquire("cube");
            EditCommand move = fixture.Command(EditCommandType.SetTransform, "cube", 3f, 1);
            Require(fixture.Authority.Apply(move).accepted, "Move setup failed.");
            Require(fixture.Visitor(true, 0f) == null, "Visitor setup failed.");
            EditCommand undo = fixture.Command(EditCommandType.Undo, "cube", 0f, 2);
            undo.undoTargetCommandId = move.commandId;
            Require(!fixture.Authority.Apply(undo).accepted && fixture.Authority.Snapshot().revision == 2,
                "Undo transform must not restore object over visitor.");
            Require(fixture.Visitor(false, 0f) == null, "Exit setup failed.");
            undo.commandId = Guid.NewGuid().ToString("N");
            Require(fixture.Authority.Apply(undo).accepted, "Safe retry with a new command ID should undo.");
            fixture.Acquire("cube");
            EditCommand delete = fixture.Command(EditCommandType.Delete, "cube", 0f, 3);
            Require(fixture.Authority.Apply(delete).accepted, "Delete setup failed.");
            Require(fixture.Visitor(true, 0f) == null, "Visitor setup failed.");
            EditCommand restore = fixture.Command(EditCommandType.Undo, "cube", 0f, 0);
            restore.undoTargetCommandId = delete.commandId;
            Require(!fixture.Authority.Apply(restore).accepted && fixture.Authority.Snapshot().entities.Count == 0,
                "Undo deletion must not resurrect an intersecting object.");
        }

        private static void VisitorContextAndExplicitRelease()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Visitor(true, 0f) == null, "Visitor setup failed.");
            Require(fixture.Authority.UpdateVisitorPose(fixture.Authority.SessionId, "old-epoch", "vr", false, new PositionMeters()) != null,
                "Old epoch may not clear a current observer.");
            Require(!fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "old-clear", 0f)).accepted,
                "Rejected inactive message must retain protection.");
            Require(fixture.Visitor(false, 0f) == null, "Explicit inactive failed.");
            Require(fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "released", 0f)).accepted,
                "Explicit exit must release protection.");
            Require(fixture.Visitor(true, 3f) == null, "Visitor setup failed.");
            fixture.Authority.Disconnect("vr");
            Require(fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "disconnect", 3f)).accepted,
                "Disconnect must release protection.");
            Require(fixture.Visitor(true, -3f) == null, "Visitor setup failed.");
            SpaceDocument replacement = fixture.Authority.Snapshot();
            replacement.entities.Clear();
            fixture.Authority.ReplaceDocument(replacement);
            Require(fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "new-epoch", -3f)).accepted,
                "Work replacement must clear previous epoch observers.");
        }

        private static void RemotePoseProtectsLocalHostAndClearsExplicitly()
        {
            Fixture fixture = new Fixture();
            RoomProtocolCoordinator coordinator = new RoomProtocolCoordinator(fixture.Authority, EditorAssetLibrary.Catalog, fixture.Clock, "test");
            SpaceDocument snapshot = fixture.Authority.Snapshot();
            Require(coordinator.TryJoin(new RoomWireMessage { kind = RoomMessageKind.Hello, clientId = "vr",
                applicationVersion = "test", catalogVersion = EditorAssetLibrary.Version,
                templateId = snapshot.templateId, templateVersion = snapshot.templateVersion }).Accepted, "Join setup failed.");
            RoomWireMessage pose = new RoomWireMessage { kind = RoomMessageKind.VisitorPose,
                clientId = "vr", sessionId = fixture.Authority.SessionId, documentEpoch = fixture.Epoch,
                visitorActive = true, positionMeters = new PositionMeters() };
            Require(coordinator.HandleRemote(pose).Count == 0, "Remote pose should be accepted.");
            Require(coordinator.TryGetFreshVisitorPosition(1d, out _), "Fresh position should be observable.");
            Require(!fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "host-overlap", 0f)).accepted,
                "Remote observer must protect against local PC commands too.");
            fixture.Clock.Now = 3d;
            Require(!coordinator.TryGetFreshVisitorPosition(1d, out _), "Diagnostic freshness must expire.");
            Require(!fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "stale-protected", 0f)).accepted,
                "Diagnostic age alone must not erase protection.");
            pose.visitorActive = false;
            Require(!pose.Clone().visitorActive && coordinator.HandleRemote(pose).Count == 0, "Explicit exit clone/receive failed.");
            Require(!coordinator.TryGetFreshVisitorPosition(1d, out _) &&
                fixture.Authority.Apply(fixture.Command(EditCommandType.Create, "after-exit", 0f)).accepted,
                "Explicit exit must clear both pose display and authority protection.");
        }

        private static EntityTransform Pose(float horizontal, float vertical = 0f, float depth = 0f, float yaw = 0f)
        {
            return new EntityTransform { positionMeters = new PositionMeters(horizontal, vertical, depth), yawDegrees = yaw };
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class TestClock : IMonotonicClock
        {
            public double Now;
            public double Seconds => Now;
        }

        private sealed class Fixture
        {
            public readonly TestClock Clock = new TestClock();
            public readonly SpaceAuthority Authority;
            public string Epoch => Authority.Snapshot().documentEpoch;

            public Fixture()
            {
                Authority = new SpaceAuthority(EditorAssetLibrary.Catalog,
                    new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog), Clock, Guid.NewGuid().ToString("N"));
            }

            public string Visitor(bool active, float horizontal)
            {
                return Authority.UpdateVisitorPose(Authority.SessionId, Epoch, "vr", active, new PositionMeters(horizontal, 0f, 0f));
            }

            public void Acquire(string entityId)
            {
                Require(Authority.AcquireEdit(Authority.SessionId, Epoch, "pc", entityId).Granted, "Lease setup failed.");
            }

            public EditCommand Command(EditCommandType type, string entityId, float horizontal, int expectedVersion = 0)
            {
                return new EditCommand { sessionId = Authority.SessionId, documentEpoch = Epoch, clientId = "pc",
                    commandId = Guid.NewGuid().ToString("N"), entityId = entityId, assetId = "builtin.graybox.cube",
                    type = type, expectedEntityVersion = expectedVersion, transform = Pose(horizontal) };
            }
        }
    }
}
