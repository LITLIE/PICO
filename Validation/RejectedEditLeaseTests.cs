using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class RejectedEditLeaseTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            VisitorRejectedTransformReleasesLeaseAndAllowsUndo();
            passed.Add("RejectedEditLease.VisitorTransformReleasesAndUndoWorks");
            InvalidPlacementReleasesLease();
            passed.Add("RejectedEditLease.InvalidPlacementReleases");
            SupportedDeleteReleasesLease();
            passed.Add("RejectedEditLease.SupportedDeleteReleases");
            WrongOwnerStaleVersionAndEpochKeepLease();
            passed.Add("RejectedEditLease.WrongOwnerAndStaleContextPreserve");
            ReplayedRejectionDoesNotClearNewLease();
            passed.Add("RejectedEditLease.ReplayPreservesNewOwner");
            return passed;
        }

        private static void VisitorRejectedTransformReleasesLeaseAndAllowsUndo()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create("vr", "visitor-cube", "builtin.graybox.cube", Pose(3f));
            Require(fixture.Authority.Apply(create).accepted, "Create setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "vr", "visitor-cube").Granted,
                "Lease setup failed.");
            Require(fixture.Authority.UpdateVisitorPose(fixture.Authority.SessionId, fixture.Epoch, "pc", true,
                new PositionMeters(0f, 0f, 0f)) == null, "Visitor setup failed.");

            EditCommand move = fixture.Transform("vr", "visitor-cube", 1, Pose(0f), "visitor-overlap");
            CommandResult refused = fixture.Authority.Apply(move);
            Require(!refused.accepted && refused.reason.Contains("protected standing volume"),
                "Visitor overlap must reject the transform.");
            Require(!fixture.Authority.TryGetLeaseOwner("visitor-cube", out _),
                "Rejected owned transform must release its lease.");

            EditCommand undo = fixture.Undo("vr", "visitor-cube", 1, create.commandId, "undo-create");
            Require(fixture.Authority.Apply(undo).accepted,
                "Undo must proceed after the rejected transform releases its lease.");
        }

        private static void InvalidPlacementReleasesLease()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create("pc", "bounds-cube", "builtin.graybox.cube", Pose(3f))).accepted,
                "Create setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "bounds-cube").Granted,
                "Lease setup failed.");

            CommandResult refused = fixture.Authority.Apply(fixture.Transform("pc", "bounds-cube", 1, Pose(20f), "outside-bounds"));
            Require(!refused.accepted && refused.reason.Contains("space boundary"), "Out-of-bounds transform must be rejected.");
            Require(!fixture.Authority.TryGetLeaseOwner("bounds-cube", out _),
                "Rejected current-version placement must release the owner's lease.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "bounds-cube").Granted,
                "The participant must be able to start a new edit after rejection.");
            Require(fixture.Authority.Apply(fixture.Transform("pc", "bounds-cube", 1, Pose(2f), "valid-retry")).accepted,
                "A safe command with a new ID should succeed after rejected placement.");
        }

        private static void SupportedDeleteReleasesLease()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create("pc", "support-wall", "builtin.yard.low-wall", Pose(-3f))).accepted,
                "Support wall setup failed.");
            Require(fixture.Authority.Apply(fixture.Create("pc", "supported-cube", "builtin.graybox.cube", Pose(-3f, 0.75f, 0.5f))).accepted,
                "Supported object setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "support-wall").Granted,
                "Support lease setup failed.");

            CommandResult refused = fixture.Authority.Apply(fixture.Delete("pc", "support-wall", 1, "delete-support"));
            Require(!refused.accepted && refused.reason.Contains("objects resting"), "A support with dependents must not be deleted.");
            Require(!fixture.Authority.TryGetLeaseOwner("support-wall", out _),
                "A semantically rejected delete must release its owner's lease.");
        }

        private static void WrongOwnerStaleVersionAndEpochKeepLease()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create("pc", "protected-cube", "builtin.graybox.cube", Pose(3f))).accepted,
                "Create setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "protected-cube").Granted,
                "Lease setup failed.");

            CommandResult wrongOwner = fixture.Authority.Apply(fixture.Transform("vr", "protected-cube", 1, Pose(2f), "wrong-owner"));
            Require(!wrongOwner.accepted && fixture.Authority.TryGetLeaseOwner("protected-cube", out string owner) && owner == "pc",
                "A wrong-owner rejection must preserve the existing lease.");

            EditCommand staleVersion = fixture.Transform("pc", "protected-cube", 0, Pose(2f), "stale-version");
            CommandResult staleVersionResult = fixture.Authority.Apply(staleVersion);
            Require(!staleVersionResult.accepted && fixture.Authority.TryGetLeaseOwner("protected-cube", out owner) && owner == "pc",
                "A stale entity version must not release a valid lease.");

            EditCommand validMove = fixture.Transform("pc", "protected-cube", 1, Pose(2f), "valid-move");
            Require(fixture.Authority.Apply(validMove).accepted, "Valid version-1 move setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "protected-cube").Granted,
                "Version-2 reacquire setup failed.");

            EditCommand staleVersionAfterReacquire = fixture.Transform("pc", "protected-cube", 1, Pose(3f), "stale-after-reacquire");
            CommandResult staleAfterReacquireResult = fixture.Authority.Apply(staleVersionAfterReacquire);
            Require(!staleAfterReacquireResult.accepted &&
                fixture.Authority.TryGetLeaseOwner("protected-cube", out owner) && owner == "pc",
                "An old entity version must not release the owner's newer version-2 lease.");

            EditCommand staleEpoch = fixture.Transform("pc", "protected-cube", 1, Pose(2f), "stale-epoch");
            staleEpoch.documentEpoch = "old-epoch";
            staleEpoch.expectedEntityVersion = 2;
            CommandResult staleEpochResult = fixture.Authority.Apply(staleEpoch);
            Require(!staleEpochResult.accepted && fixture.Authority.TryGetLeaseOwner("protected-cube", out owner) && owner == "pc",
                "A stale epoch must not release a current lease.");
        }

        private static void ReplayedRejectionDoesNotClearNewLease()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create("vr", "replay-cube", "builtin.graybox.cube", Pose(3f))).accepted,
                "Create setup failed.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "vr", "replay-cube").Granted,
                "VR lease setup failed.");
            Require(fixture.Authority.UpdateVisitorPose(fixture.Authority.SessionId, fixture.Epoch, "pc", true,
                new PositionMeters(0f, 0f, 0f)) == null, "Visitor setup failed.");

            EditCommand command = fixture.Transform("vr", "replay-cube", 1, Pose(0f), "replay-denial");
            CommandResult first = fixture.Authority.Apply(command);
            Require(!first.accepted && !fixture.Authority.TryGetLeaseOwner("replay-cube", out _),
                "Initial visitor rejection must release the lease.");
            Require(fixture.Authority.AcquireEdit(fixture.Authority.SessionId, fixture.Epoch, "pc", "replay-cube").Granted,
                "Another participant must be able to acquire the released object.");

            CommandResult replay = fixture.Authority.Apply(command);
            Require(replay.isReplay && !replay.accepted && replay.reason == first.reason && replay.revision == first.revision,
                "A retry with the same command ID must return the remembered rejection unchanged.");
            Require(fixture.Authority.TryGetLeaseOwner("replay-cube", out string owner) && owner == "pc",
                "Replaying an old rejection must not clear a newer participant's lease.");
        }

        private static EntityTransform Pose(float horizontal, float vertical = 0f, float scale = 1f)
        {
            return new EntityTransform { positionMeters = new PositionMeters(horizontal, vertical, 0f), yawDegrees = 0f, uniformScale = scale };
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class TestClock : IMonotonicClock
        {
            public double Seconds => 0d;
        }

        private sealed class Fixture
        {
            public readonly SpaceAuthority Authority;
            public string Epoch => Authority.Snapshot().documentEpoch;

            public Fixture()
            {
                AssetCatalog catalog = EditorAssetLibrary.Catalog;
                Authority = new SpaceAuthority(catalog, new SpaceRules(-6f, 6f, -6f, 6f, 60, catalog),
                    new TestClock(), Guid.NewGuid().ToString("N"));
            }

            public EditCommand Create(string clientId, string entityId, string assetId, EntityTransform transform)
            {
                return new EditCommand
                {
                    sessionId = Authority.SessionId,
                    documentEpoch = Epoch,
                    clientId = clientId,
                    commandId = Guid.NewGuid().ToString("N"),
                    entityId = entityId,
                    assetId = assetId,
                    type = EditCommandType.Create,
                    expectedEntityVersion = 0,
                    transform = transform
                };
            }

            public EditCommand Transform(string clientId, string entityId, int expectedVersion, EntityTransform transform, string commandId)
            {
                return new EditCommand
                {
                    sessionId = Authority.SessionId,
                    documentEpoch = Epoch,
                    clientId = clientId,
                    commandId = commandId,
                    entityId = entityId,
                    assetId = "builtin.graybox.cube",
                    type = EditCommandType.SetTransform,
                    expectedEntityVersion = expectedVersion,
                    transform = transform
                };
            }

            public EditCommand Delete(string clientId, string entityId, int expectedVersion, string commandId)
            {
                return new EditCommand
                {
                    sessionId = Authority.SessionId,
                    documentEpoch = Epoch,
                    clientId = clientId,
                    commandId = commandId,
                    entityId = entityId,
                    assetId = "builtin.yard.low-wall",
                    type = EditCommandType.Delete,
                    expectedEntityVersion = expectedVersion
                };
            }

            public EditCommand Undo(string clientId, string entityId, int expectedVersion, string targetCommandId, string commandId)
            {
                return new EditCommand
                {
                    sessionId = Authority.SessionId,
                    documentEpoch = Epoch,
                    clientId = clientId,
                    commandId = commandId,
                    entityId = entityId,
                    type = EditCommandType.Undo,
                    expectedEntityVersion = expectedVersion,
                    undoTargetCommandId = targetCommandId
                };
            }
        }
    }
}
