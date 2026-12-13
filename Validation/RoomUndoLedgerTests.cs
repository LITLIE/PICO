using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class RoomUndoLedgerTests
    {
        private const string AssetId = "test.cube";
        private const string SessionId = "11111111111141118111111111111111";
        private const string RemoteClient = "vr-client";
        private const string HostClient = "pc";

        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "RoomUndoLedger.ChainedUndoUsesCurrentSnapshotVersion", ChainedUndoUsesCurrentSnapshotVersion);
            Run(passed, "RoomUndoLedger.DeleteUndoUsesVersionZero", DeleteUndoUsesVersionZero);
            Run(passed, "RoomUndoLedger.OtherAuthorTopKeepsLocalTarget", OtherAuthorTopKeepsLocalTarget);
            Run(passed, "RoomUndoLedger.EpochClearDropsTargetsAndPendingCommands", EpochClearDropsTargetsAndPendingCommands);
            Run(passed, "RoomUndoLedger.HistoryMatchesAuthorityLimit", HistoryMatchesAuthorityLimit);
            Run(passed, "RoomUndoLedger.UndoMetadataSurvivesWireCloneAndAcknowledgement", UndoMetadataSurvivesWireCloneAndAcknowledgement);
            return passed;
        }

        private static void ChainedUndoUsesCurrentSnapshotVersion()
        {
            Fixture fixture = new Fixture();
            RoomUndoLedger ledger = new RoomUndoLedger();
            string entityId = NewId();
            CommandResult created = fixture.Authority.Apply(fixture.Create(RemoteClient, "create", entityId));
            Require(created.accepted, "Initial create failed: " + created.reason);
            ledger.TrackCommitted("create", entityId, EditCommandType.Create);

            CommandResult firstMove = fixture.Authority.Apply(fixture.Transform(RemoteClient, "move-1", entityId, 1, 1f));
            Require(firstMove.accepted, "First transform failed.");
            ledger.TrackCommitted("move-1", entityId, EditCommandType.SetTransform);
            CommandResult secondMove = fixture.Authority.Apply(fixture.Transform(RemoteClient, "move-2", entityId, 2, 2f));
            Require(secondMove.accepted, "Second transform failed.");
            ledger.TrackCommitted("move-2", entityId, EditCommandType.SetTransform);

            UndoThroughLedger(fixture, ledger, entityId, "undo-2");
            Require(ledger.LatestTarget.CommandId == "move-1" && fixture.Authority.Snapshot().entities[0].entityVersion == 4,
                "First undo must restore the previous version and expose the prior local command.");
            UndoThroughLedger(fixture, ledger, entityId, "undo-1");
            SpaceDocument restored = fixture.Authority.Snapshot();
            Require(ledger.LatestTarget.CommandId == "create" && restored.entities[0].entityVersion == 5 &&
                restored.entities[0].transform.positionMeters.x == 0f,
                "A second undo must use the fresh snapshot version rather than the original applied version.");
        }

        private static void DeleteUndoUsesVersionZero()
        {
            Fixture fixture = new Fixture();
            RoomUndoLedger ledger = new RoomUndoLedger();
            string entityId = NewId();
            Require(fixture.Authority.Apply(fixture.Create(RemoteClient, "create", entityId)).accepted, "Delete setup create failed.");
            Require(fixture.Authority.AcquireEdit(SessionId, fixture.EpochId, RemoteClient, entityId).Granted, "Delete lease failed.");
            CommandResult deleted = fixture.Authority.Apply(fixture.Delete(RemoteClient, "delete", entityId, 1));
            Require(deleted.accepted, "Delete failed.");
            ledger.TrackCommitted("delete", entityId, EditCommandType.Delete);
            Require(RoomUndoLedger.CurrentEntityVersion(fixture.Authority.Snapshot(), entityId) == 0,
                "A deleted target must resolve to entity version zero.");

            UndoThroughLedger(fixture, ledger, entityId, "undo-delete");
            SpaceDocument restored = fixture.Authority.Snapshot();
            Require(restored.entities.Count == 1 && restored.entities[0].entityId == entityId && restored.entities[0].entityVersion == 2,
                "Undoing a delete must restore the same entity ID with a newer version.");
        }

        private static void OtherAuthorTopKeepsLocalTarget()
        {
            Fixture fixture = new Fixture();
            RoomUndoLedger ledger = new RoomUndoLedger();
            string entityId = NewId();
            Require(fixture.Authority.Apply(fixture.Create(RemoteClient, "create", entityId)).accepted, "Other-author setup create failed.");
            ledger.TrackCommitted("create", entityId, EditCommandType.Create);
            Require(fixture.Authority.Apply(fixture.Transform(HostClient, "host-move", entityId, 1, 1f)).accepted,
                "Other-author top command failed.");

            EditCommand request = fixture.Undo(RemoteClient, "undo-old", entityId,
                RoomUndoLedger.CurrentEntityVersion(fixture.Authority.Snapshot(), entityId), "create");
            Require(ledger.BeginUndo(request.commandId, "create"), "The local target should remain visible for an authoritative refusal.");
            CommandResult rejected = fixture.Authority.Apply(request);
            Require(!rejected.accepted && rejected.reason.Contains("another participant") &&
                ledger.ResolveUndo(request.commandId, false, rejected.isReplay) && ledger.LatestTarget.CommandId == "create",
                "A different author's global top command must be refused without discarding the local undo target.");
        }

        private static void EpochClearDropsTargetsAndPendingCommands()
        {
            RoomUndoLedger ledger = new RoomUndoLedger();
            ledger.TrackCommitted("committed", "entity", EditCommandType.Create);
            Require(ledger.BeginUndo("pending-undo", "committed"), "Undo setup failed.");
            ledger.Clear();
            Require(ledger.TargetCount == 0 && ledger.PendingCommandCount == 0 && ledger.PendingUndoCount == 0,
                "A work replacement must clear targets and an outstanding undo.");

            ledger.TrackCommitted("next-committed", "entity", EditCommandType.Create);
            ledger.QueueCommand("pending-command", "entity", EditCommandType.SetTransform);
            ledger.Clear();
            Require(ledger.TargetCount == 0 && ledger.PendingCommandCount == 0 && ledger.PendingUndoCount == 0,
                "A rejoin or epoch replacement must also clear unconfirmed formal commands.");
        }

        private static void HistoryMatchesAuthorityLimit()
        {
            RoomUndoLedger ledger = new RoomUndoLedger();
            for (int index = 1; index <= RoomUndoLedger.MaximumTargets + 2; index++)
                ledger.TrackCommitted("command-" + index, "entity-" + index, EditCommandType.Create);

            Require(ledger.TargetCount == SpaceAuthority.MaximumUndoHistory && ledger.LatestTarget.CommandId == "command-32",
                "The local ledger must retain only the same bounded number of entries as the authority.");
            for (int index = 32; index >= 4; index--) ledger.PopLatest("command-" + index);
            Require(ledger.LatestTarget.CommandId == "command-3",
                "Evicted local history must not become eligible after newer entries are consumed.");
        }

        private static void UndoMetadataSurvivesWireCloneAndAcknowledgement()
        {
            Fixture fixture = new Fixture();
            string entityId = NewId();
            Require(fixture.Authority.Apply(fixture.Create(RemoteClient, "wire-create", entityId)).accepted,
                "Wire metadata setup create failed.");
            RoomJoinResult join = fixture.Coordinator.TryJoin(fixture.Hello());
            Require(join.Accepted, "Wire metadata remote join failed.");
            EditCommand undo = fixture.Undo(RemoteClient, "wire-undo", entityId, 1, "wire-create");
            RoomWireMessage request = new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.CommitCommand,
                sessionId = SessionId,
                documentEpoch = fixture.EpochId,
                clientId = RemoteClient,
                commandType = EditCommandType.Undo,
                commandId = undo.commandId,
                entityId = entityId,
                command = undo
            };
            RoomWireMessage cloned = request.Clone();
            Require(cloned.commandType == EditCommandType.Undo && cloned.command != null &&
                cloned.command.type == EditCommandType.Undo && cloned.command.undoTargetCommandId == "wire-create",
                "Cloning a wire request must retain both the outer type and nested undo target.");
            IReadOnlyList<RoomWireMessage> responses = fixture.Coordinator.HandleRemote(cloned);
            RoomWireMessage acknowledgement = responses[0];
            Require(acknowledgement.kind == RoomMessageKind.CommandResult && acknowledgement.accepted &&
                acknowledgement.commandId == "wire-undo" && acknowledgement.commandType == EditCommandType.Undo &&
                acknowledgement.commandResult != null && acknowledgement.commandResult.accepted,
                "The authority acknowledgement must retain the Undo command type and correlated ID.");
        }

        private static void UndoThroughLedger(Fixture fixture, RoomUndoLedger ledger, string entityId, string undoCommandId)
        {
            RoomUndoTarget target = ledger.LatestTarget;
            int expectedVersion = RoomUndoLedger.CurrentEntityVersion(fixture.Authority.Snapshot(), entityId);
            EditCommand command = fixture.Undo(RemoteClient, undoCommandId, entityId, expectedVersion, target.CommandId);
            Require(ledger.BeginUndo(command.commandId, target.CommandId), "Could not begin the current local undo.");
            CommandResult result = fixture.Authority.Apply(command);
            Require(result.accepted, "Authority refused a valid latest local undo: " + result.reason);
            Require(ledger.ResolveUndo(command.commandId, result.accepted, result.isReplay), "Undo result was not correlated.");
        }

        private static void Run(List<string> passed, string name, Action test)
        {
            test();
            passed.Add(name);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static EntityTransform Pose(float horizontal)
        {
            return new EntityTransform
            {
                positionMeters = new PositionMeters(horizontal, 0f, 0f),
                yawDegrees = 0f,
                uniformScale = 1f
            };
        }

        private static string NewId() { return Guid.NewGuid().ToString("N"); }

        private sealed class FakeClock : IMonotonicClock
        {
            public double Seconds { get { return 0d; } }
        }

        private sealed class Fixture
        {
            public readonly AssetCatalog Catalog;
            public readonly SpaceAuthority Authority;
            public readonly RoomProtocolCoordinator Coordinator;
            public readonly string EpochId;

            public Fixture()
            {
                Catalog = new AssetCatalog("graybox-1", new[] { new AssetDefinition(AssetId, 0.5f, 0.5f, 0.5f, 2f) });
                Authority = new SpaceAuthority(Catalog, new SpaceRules(-6f, 6f, -6f, 6f, 60, Catalog), new FakeClock(), SessionId);
                EpochId = Authority.Snapshot().documentEpoch;
                Coordinator = new RoomProtocolCoordinator(Authority, Catalog, new FakeClock(), "m2-graybox-1");
            }

            public EditCommand Create(string clientId, string commandId, string entityId)
            {
                return new EditCommand
                {
                    protocolVersion = 1,
                    sessionId = SessionId,
                    documentEpoch = EpochId,
                    clientId = clientId,
                    commandId = commandId,
                    type = EditCommandType.Create,
                    entityId = entityId,
                    assetId = AssetId,
                    expectedEntityVersion = 0,
                    transform = Pose(0f)
                };
            }

            public EditCommand Transform(string clientId, string commandId, string entityId, int expectedVersion, float horizontal)
            {
                Require(Authority.AcquireEdit(SessionId, EpochId, clientId, entityId).Granted, "Transform lease failed.");
                return new EditCommand
                {
                    protocolVersion = 1,
                    sessionId = SessionId,
                    documentEpoch = EpochId,
                    clientId = clientId,
                    commandId = commandId,
                    type = EditCommandType.SetTransform,
                    entityId = entityId,
                    expectedEntityVersion = expectedVersion,
                    transform = Pose(horizontal)
                };
            }

            public EditCommand Delete(string clientId, string commandId, string entityId, int expectedVersion)
            {
                return new EditCommand
                {
                    protocolVersion = 1,
                    sessionId = SessionId,
                    documentEpoch = EpochId,
                    clientId = clientId,
                    commandId = commandId,
                    type = EditCommandType.Delete,
                    entityId = entityId,
                    expectedEntityVersion = expectedVersion
                };
            }

            public EditCommand Undo(string clientId, string commandId, string entityId, int expectedVersion, string targetCommandId)
            {
                return new EditCommand
                {
                    protocolVersion = 1,
                    sessionId = SessionId,
                    documentEpoch = EpochId,
                    clientId = clientId,
                    commandId = commandId,
                    type = EditCommandType.Undo,
                    entityId = entityId,
                    expectedEntityVersion = expectedVersion,
                    undoTargetCommandId = targetCommandId
                };
            }

            public RoomWireMessage Hello()
            {
                SpaceDocument snapshot = Authority.Snapshot();
                return new RoomWireMessage
                {
                    protocolVersion = 1,
                    kind = RoomMessageKind.Hello,
                    applicationVersion = "m2-graybox-1",
                    catalogVersion = Catalog.Version,
                    sessionId = SessionId,
                    documentEpoch = snapshot.documentEpoch,
                    clientId = RemoteClient,
                    templateId = snapshot.templateId,
                    templateVersion = snapshot.templateVersion
                };
            }
        }
    }
}
