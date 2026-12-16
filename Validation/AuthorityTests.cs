using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class AuthorityTests
    {
        private const string CubeAsset = "test.cube";
        private const string PlatformAsset = "test.platform";
        private const string PcClient = "pc-client";
        private const string VrClient = "vr-client";

        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "Authority.CreateAssignsVersions", CreateAssignsVersions);
            Run(passed, "Authority.SnapshotCommandAndResultAreIsolated", SnapshotCommandAndResultAreIsolated);
            Run(passed, "Authority.CommandReplayIsExactlyOnce", CommandReplayIsExactlyOnce);
            Run(passed, "Authority.CommandIdPayloadReuseIsRejected", CommandIdPayloadReuseIsRejected);
            Run(passed, "Authority.CommandIdsAreScopedPerClient", CommandIdsAreScopedPerClient);
            Run(passed, "Authority.CommandBudgetPreservesReplayHistory", CommandBudgetPreservesReplayHistory);
            Run(passed, "Authority.WrongContextCannotMutate", WrongContextCannotMutate);
            Run(passed, "Authority.SetAndDeleteRequireOwnership", SetAndDeleteRequireOwnership);
            Run(passed, "Authority.CompetingLeaseIsDenied", CompetingLeaseIsDenied);
            Run(passed, "Authority.LeaseExpiresOnMonotonicClock", LeaseExpiresOnMonotonicClock);
            Run(passed, "Authority.RenewExtendsOnlyOwnersLease", RenewExtendsOnlyOwnersLease);
            Run(passed, "Authority.StaleEntityVersionIsRejected", StaleEntityVersionIsRejected);
            Run(passed, "Authority.CommitReleasesOwnership", CommitReleasesOwnership);
            Run(passed, "Authority.DisconnectReleasesOwnership", DisconnectReleasesOwnership);
            Run(passed, "Authority.DeleteReplayDoesNotResurrect", DeleteReplayDoesNotResurrect);
            Run(passed, "Authority.EntityLimitIsEnforced", EntityLimitIsEnforced);
            Run(passed, "Authority.InvalidNumbersAndScalesAreRejected", InvalidNumbersAndScalesAreRejected);
            Run(passed, "Assets.InvalidGenericDescriptionsAreRejected", InvalidGenericDescriptionsAreRejected);
            Run(passed, "Authority.RotatedFootprintStaysInBounds", RotatedFootprintStaysInBounds);
            Run(passed, "Authority.OverlappingObjectsProduceWarningsWithoutBlocking", OverlappingObjectsProduceWarningsWithoutBlocking);
            Run(passed, "Authority.TransformCannotOverlapAnotherObject", TransformCannotOverlapAnotherObject);
            Run(passed, "Authority.StackingRequiresDeclaredFullSupport", StackingRequiresDeclaredFullSupport);
            Run(passed, "Authority.SupportCannotMoveOrDeleteWhileObjectsRestOnIt", SupportCannotMoveOrDeleteWhileObjectsRestOnIt);
            Run(passed, "Authority.OverlappingDocumentLoadsWithWarning", OverlappingDocumentLoadsWithWarning);
            Run(passed, "Authority.CanonicalYawAndExactBoundaryAgree", CanonicalYawAndExactBoundaryAgree);
            Run(passed, "Authority.HugeYawCannotBypassCreateSetOrLoadBounds", HugeYawCannotBypassCreateSetOrLoadBounds);
            Run(passed, "Authority.RejectedOutcomeCannotBeReplayedIntoSuccess", RejectedOutcomeCannotBeReplayedIntoSuccess);
            Run(passed, "Authority.ExpiredLeaseCannotCommitAtExactExpiry", ExpiredLeaseCannotCommitAtExactExpiry);
            Run(passed, "Authority.UnknownAssetIsRejected", UnknownAssetIsRejected);
            Run(passed, "Authority.ReplaceDocumentStartsFreshEpoch", ReplaceDocumentStartsFreshEpoch);
            Run(passed, "Authority.ReplaceClearsTransientContext", ReplaceClearsTransientContext);
            Run(passed, "Authority.InvalidDocumentPreservesCurrentState", InvalidDocumentPreservesCurrentState);
            Run(passed, "Authority.DuplicateDocumentIdsAreRejected", DuplicateDocumentIdsAreRejected);
            Run(passed, "Authority.LeaseMessagesCheckEpochAndSession", LeaseMessagesCheckEpochAndSession);
            Run(passed, "Authority.UndoCreateRemovesOnlyItsTopCreatedEntity", UndoCreateRemovesOnlyItsTopCreatedEntity);
            Run(passed, "Authority.UndoTransformRestoresBeforeWithNewRevision", UndoTransformRestoresBeforeWithNewRevision);
            Run(passed, "Authority.UndoDeleteRestoresSameIDWithNewVersion", UndoDeleteRestoresSameIDWithNewVersion);
            Run(passed, "Authority.UndoRejectsOtherAuthorAndActiveLease", UndoRejectsOtherAuthorAndActiveLease);
            Run(passed, "Authority.UndoRejectsOldTargetAndDuplicateIsIdempotent", UndoRejectsOldTargetAndDuplicateIsIdempotent);
            Run(passed, "Authority.UndoHistoryRetainsOnlyThirtyEntries", UndoHistoryRetainsOnlyThirtyEntries);
            return passed;
        }

        private static void CreateAssignsVersions()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            CommandResult result = fixture.Authority.Apply(create);
            Require(result.accepted, "A valid create must be accepted.");
            Require(result.revision == 1, "First accepted create must produce revision one.");
            Require(result.entity != null && result.entity.entityVersion == 1, "A new entity starts at version one.");
            SpaceDocument snapshot = fixture.Authority.Snapshot();
            Require(snapshot.entities.Count == 1 && snapshot.entities[0].entityId == create.entityId, "Snapshot must contain the created entity ID.");
            Require(snapshot.revision == 1 && snapshot.documentEpoch == create.documentEpoch, "A create advances only the current epoch revision.");
        }

        private static void SnapshotCommandAndResultAreIsolated()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            EditCommand original = create.Clone();
            CommandResult result = fixture.Authority.Apply(create);
            Require(result.accepted && result.entity != null, "Setup create failed.");
            create.transform.positionMeters = new PositionMeters(500f, 0f, 0f);
            result.entity.transform.positionMeters = new PositionMeters(600f, 0f, 0f);
            SpaceDocument changedSnapshot = fixture.Authority.Snapshot();
            changedSnapshot.entities[0].transform.positionMeters = new PositionMeters(700f, 0f, 0f);
            changedSnapshot.entities.Clear();
            changedSnapshot.documentEpoch = "modified-outside-authority";
            SpaceDocument actual = fixture.Authority.Snapshot();
            Require(actual.entities.Count == 1 && actual.entities[0].transform.positionMeters.x == 0f, "Mutable caller references must not alter formal state.");
            Require(actual.documentEpoch == original.documentEpoch, "Snapshot edits must not replace authority epoch.");
            CommandResult replay = fixture.Authority.Apply(original);
            Require(replay.accepted && replay.entity != null && replay.entity.transform.positionMeters.x == 0f, "Caller changes to a returned result must not corrupt its remembered outcome.");
            Require(fixture.Authority.Snapshot().revision == 1, "Replay after caller mutation must not apply a second create.");
        }

        private static void CommandReplayIsExactlyOnce()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            CommandResult first = fixture.Authority.Apply(create);
            CommandResult second = fixture.Authority.Apply(create.Clone());
            Require(first.accepted && second.accepted, "A repeated confirmed command returns its original accepted result.");
            Require(first.commandId == second.commandId && first.revision == second.revision, "Duplicate acknowledgement must describe the original formal operation.");
            Require(!first.isReplay && second.isReplay, "The authority must mark only repeated acknowledgements as replayed.");
            Require(fixture.Authority.Snapshot().entities.Count == 1 && fixture.Authority.Snapshot().revision == 1, "Duplicate create must not add another entity or revision.");
        }

        private static void CommandIdPayloadReuseIsRejected()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            Require(fixture.Authority.Apply(create).accepted, "Setup create failed.");
            EditCommand changedPayload = create.Clone();
            changedPayload.transform.positionMeters = new PositionMeters(1f, 0f, 0f);
            Require(!fixture.Authority.Apply(changedPayload).accepted, "A commandId cannot authorize a changed transform payload.");
            changedPayload = create.Clone();
            changedPayload.entityId = NewId();
            Require(!fixture.Authority.Apply(changedPayload).accepted, "A commandId cannot authorize a different entity.");
            Require(fixture.Authority.Snapshot().revision == 1 && fixture.Authority.Snapshot().entities.Count == 1, "Conflicting commandId reuse must not mutate state.");
        }

        private static void WrongContextCannotMutate()
        {
            Fixture fixture = new Fixture();
            EditCommand wrongSession = fixture.Create();
            wrongSession.sessionId = NewId();
            Require(!fixture.Authority.Apply(wrongSession).accepted, "Wrong session must be rejected.");
            EditCommand wrongEpoch = fixture.Create();
            wrongEpoch.documentEpoch = NewId();
            Require(!fixture.Authority.Apply(wrongEpoch).accepted, "Old or wrong epoch must be rejected.");
            EditCommand wrongProtocol = fixture.Create();
            wrongProtocol.protocolVersion = 99;
            Require(!fixture.Authority.Apply(wrongProtocol).accepted, "Wrong protocol must be rejected.");
            Require(fixture.Authority.Snapshot().entities.Count == 0 && fixture.Authority.Snapshot().revision == 0, "Context rejection must leave formal state unchanged.");
        }

        private static void CommandIdsAreScopedPerClient()
        {
            Fixture fixture = new Fixture();
            EditCommand pcCreate = fixture.Create();
            Require(fixture.Authority.Apply(pcCreate).accepted, "PC create failed.");
            EditCommand vrCreate = fixture.Create();
            vrCreate.clientId = VrClient;
            vrCreate.commandId = pcCreate.commandId;
            vrCreate.transform.positionMeters = new PositionMeters(1.25f, 0f, 0f);
            Require(fixture.Authority.Apply(vrCreate).accepted, "A different client's commandId must have its own outcome context.");
            Require(fixture.Authority.Snapshot().revision == 2 && fixture.Authority.Snapshot().entities.Count == 2, "Per-client commands must each produce their own formal result.");
        }

        private static void CommandBudgetPreservesReplayHistory()
        {
            Fixture fixture = new Fixture();
            EditCommand first = fixture.Create();
            Require(fixture.Authority.Apply(first).accepted, "Initial create failed.");
            Require(SpaceAuthority.MaximumRememberedCommands > 1 && SpaceAuthority.MaximumRememberedCommands <= 100000, "Command budget must be finite and appropriate for the offline boundary check.");
            for (int commandNumber = 1; commandNumber < SpaceAuthority.MaximumRememberedCommands; commandNumber++)
            {
                EditCommand rejected = fixture.Create();
                rejected.assetId = "unknown.asset";
                Require(!fixture.Authority.Apply(rejected).accepted, "Invalid command must not change formal state.");
            }

            CommandResult replay = fixture.Authority.Apply(first.Clone());
            Require(replay.accepted && replay.revision == 1, "Reaching the command budget must not evict the earliest confirmed outcome.");
            CommandResult overBudget = fixture.Authority.Apply(fixture.Create());
            Require(!overBudget.accepted && !string.IsNullOrWhiteSpace(overBudget.reason), "A full command budget must reject new work with a reason.");
            Require(fixture.Authority.Snapshot().revision == 1 && fixture.Authority.Snapshot().entities.Count == 1, "Budget handling must neither mutate state nor evict dedup history.");
        }

        private static void SetAndDeleteRequireOwnership()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            Require(fixture.Authority.Apply(create).accepted, "Setup create failed.");
            Require(!fixture.Authority.Apply(fixture.Edit(create.entityId, 1, EditCommandType.SetTransform)).accepted, "Transform without a lease must be rejected.");
            Require(!fixture.Authority.Apply(fixture.Edit(create.entityId, 1, EditCommandType.Delete)).accepted, "Delete without a lease must be rejected.");
            Require(fixture.Authority.Snapshot().entities.Count == 1 && fixture.Authority.Snapshot().revision == 1, "Unowned edits cannot change state.");
        }

        private static void CompetingLeaseIsDenied()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "PC should acquire an unowned object.");
            LeaseResult competing = fixture.Acquire(VrClient, entityId);
            Require(!competing.Granted && !string.IsNullOrWhiteSpace(competing.Reason), "Another client must get an understandable ownership denial.");
            EditCommand vrEdit = fixture.Edit(entityId, 1, EditCommandType.SetTransform, VrClient);
            Require(!fixture.Authority.Apply(vrEdit).accepted, "A denied client cannot commit an edit.");
            Require(!fixture.Release(VrClient, entityId).Granted, "Another client cannot release the owner's lease.");
            Require(!fixture.Acquire(VrClient, entityId).Granted, "Unauthorized release must not remove ownership.");
        }

        private static void LeaseExpiresOnMonotonicClock()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            fixture.Clock.Now = 4.99;
            Require(!fixture.Acquire(VrClient, entityId).Granted, "Five-second lease must still be active before expiry.");
            fixture.Clock.Now = 5.01;
            Require(fixture.Acquire(VrClient, entityId).Granted, "Expired lease must be reclaimable.");
            Require(!fixture.Authority.Apply(fixture.Edit(entityId, 1, EditCommandType.SetTransform, PcClient)).accepted, "Expired owner cannot commit after another client acquires.");
        }

        private static void RenewExtendsOnlyOwnersLease()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            fixture.Clock.Now = 4.9;
            Require(!fixture.Renew(VrClient, entityId).Granted, "Another client cannot renew a lease.");
            Require(fixture.Renew(PcClient, entityId).Granted, "Owner should renew before expiry.");
            fixture.Clock.Now = 5.1;
            Require(!fixture.Acquire(VrClient, entityId).Granted, "Renewal must extend beyond the original expiry.");
            fixture.Clock.Now = 10.0;
            Require(!fixture.Renew(PcClient, entityId).Granted, "An expired lease cannot be renewed as though still owned.");
            Require(fixture.Acquire(VrClient, entityId).Granted, "Expired renewed lease must become available.");
        }

        private static void StaleEntityVersionIsRejected()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            EditCommand stale = fixture.Edit(entityId, 0, EditCommandType.SetTransform);
            Require(!fixture.Authority.Apply(stale).accepted, "Expected version zero must not overwrite an existing version-one object.");
            Require(fixture.Authority.Snapshot().revision == 1, "Version rejection must not advance revision.");
            fixture.Release(PcClient, entityId);
            Require(fixture.Acquire(PcClient, entityId).Granted, "Reacquisition failed.");
            EditCommand current = fixture.Edit(entityId, 1, EditCommandType.SetTransform);
            current.transform.positionMeters = new PositionMeters(2f, 0f, -1f);
            CommandResult accepted = fixture.Authority.Apply(current);
            Require(accepted.accepted && accepted.revision == 2 && accepted.entity.entityVersion == 2, "Accepted transform must advance document and entity versions.");
            Require(fixture.Acquire(PcClient, entityId).Granted, "Reacquisition after commit failed.");
            Require(!fixture.Authority.Apply(fixture.Edit(entityId, 1, EditCommandType.Delete)).accepted, "Stale delete must not remove a newer entity.");
            Require(fixture.Authority.Snapshot().entities.Count == 1 && fixture.Authority.Snapshot().revision == 2, "Stale delete must preserve current state.");
        }

        private static void CommitReleasesOwnership()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            Require(fixture.Authority.Apply(fixture.Edit(entityId, 1, EditCommandType.SetTransform)).accepted, "Commit failed.");
            Require(fixture.Acquire(VrClient, entityId).Granted, "A completed commit must release editing ownership.");
        }

        private static void DisconnectReleasesOwnership()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            fixture.Authority.Disconnect(PcClient);
            Require(fixture.Acquire(VrClient, entityId).Granted, "Disconnected owner must not keep the object occupied.");
            Require(fixture.Authority.Snapshot().revision == 1, "Disconnect cleanup must not change formal document revision.");
        }

        private static void DeleteReplayDoesNotResurrect()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            Require(fixture.Authority.Apply(create).accepted, "Setup create failed.");
            Require(fixture.Acquire(PcClient, create.entityId).Granted, "Initial lease failed.");
            EditCommand delete = fixture.Edit(create.entityId, 1, EditCommandType.Delete);
            Require(fixture.Authority.Apply(delete).accepted, "Delete failed.");
            CommandResult repeatedDelete = fixture.Authority.Apply(delete.Clone());
            Require(repeatedDelete.accepted && repeatedDelete.revision == 2, "Repeated delete must return the original result even after the entity is gone.");
            CommandResult repeatedCreate = fixture.Authority.Apply(create.Clone());
            Require(repeatedCreate.accepted && repeatedCreate.revision == 1, "An old confirmed create returns its old acknowledgement.");
            EditCommand reusedEntityId = fixture.Create();
            reusedEntityId.entityId = create.entityId;
            Require(!fixture.Authority.Apply(reusedEntityId).accepted, "Deleted IDs must remain reserved within the epoch.");
            Require(fixture.Authority.Snapshot().entities.Count == 0 && fixture.Authority.Snapshot().revision == 2, "Neither old command nor reused ID may resurrect a deleted entity.");
        }

        private static void EntityLimitIsEnforced()
        {
            Fixture fixture = new Fixture(2);
            fixture.AddCube();
            EditCommand second = fixture.Create();
            second.transform = Pose(1.25f, 0f, 0f);
            Require(fixture.Authority.Apply(second).accepted, "Second object for the cap check must be placed without overlap.");
            Require(!fixture.Authority.Apply(fixture.Create()).accepted, "Create above the configured limit must be rejected.");
            Require(fixture.Authority.Snapshot().entities.Count == 2 && fixture.Authority.Snapshot().revision == 2, "A cap rejection cannot add an entity or revision.");
        }

        private static void InvalidNumbersAndScalesAreRejected()
        {
            Fixture fixture = new Fixture();
            List<EntityTransform> invalid = new List<EntityTransform>
            {
                Pose(float.NaN, 0f, 0f),
                Pose(float.PositiveInfinity, 0f, 0f),
                Pose(0f, float.NegativeInfinity, 0f),
                Pose(0f, 0f, float.NaN),
                Pose(0f, 0f, 0f, float.NaN),
                Pose(0f, 0f, 0f, 0f, float.PositiveInfinity),
                Pose(0f, 0f, 0f, 0f, -1f),
                Pose(0f, 0f, 0f, 0f, 0f),
                Pose(0f, 0f, 0f, 0f, 0.49f),
                Pose(0f, 0f, 0f, 0f, 2.01f),
                Pose(0f, 0.1f, 0f)
            };
            foreach (EntityTransform transform in invalid)
            {
                EditCommand create = fixture.Create();
                create.transform = transform;
                Require(!fixture.Authority.Apply(create).accepted, "Non-finite values, invalid scale, or off-floor placement must be rejected.");
            }

            Require(fixture.Authority.Snapshot().revision == 0 && fixture.Authority.Snapshot().entities.Count == 0, "Invalid inputs must not pollute the document.");
        }

        private static void InvalidGenericDescriptionsAreRejected()
        {
            RequireThrowsArgument(() => new GrayboxAssetSpec("", "Asset", 1f, 1f, 1f, 0.5f, 2f),
                "An asset without a stable ID must be rejected.");
            RequireThrowsArgument(() => new GrayboxAssetSpec("other.crate", "Crate", float.NaN, 1f, 1f, 0.5f, 2f),
                "Non-finite asset dimensions must be rejected before a new catalog entry is registered.");
            RequireThrowsArgument(() => new GrayboxAssetSpec("other.crate", "Crate", 1f, 1f, 1f, 2f, 1f),
                "An inverted scale range must be rejected.");
        }

        private static void RotatedFootprintStaysInBounds()
        {
            Fixture fixture = new Fixture();
            EditCommand inside = fixture.Create();
            inside.transform = Pose(5.4f, 0f, 0f);
            Require(fixture.Authority.Apply(inside).accepted, "An unrotated object whose whole footprint fits should be accepted.");
            EditCommand outside = fixture.Create();
            outside.transform = Pose(5.4f, 0f, 0f, 45f);
            Require(!fixture.Authority.Apply(outside).accepted, "Rotated corners crossing the boundary must be rejected.");
            Require(fixture.Authority.Snapshot().revision == 1, "Rejected rotated footprint must not change revision.");
        }

        private static void OverlappingObjectsProduceWarningsWithoutBlocking()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create()).accepted, "Initial object setup failed.");
            EditCommand overlap = fixture.Create();
            overlap.transform = Pose(0.75f, 0f, 0f);
            string warning = fixture.Rules.GetOverlapWarning(fixture.Catalog.TryGet(CubeAsset, out AssetDefinition cube) ? cube : null,
                overlap.transform, fixture.Authority.Snapshot().entities);
            Require(!string.IsNullOrEmpty(warning) && warning.Contains("外框重叠"), "Intersecting footprints must return an actionable, non-authoritative geometry warning.");
            Require(fixture.Authority.Apply(overlap).accepted, "Greybox overlap warnings must not silently reject the formal edit command.");
            EditCommand touching = fixture.Create();
            touching.transform = Pose(1f, 0f, 0f);
            Require(fixture.Authority.Apply(touching).accepted, "Objects whose footprint edges only touch must remain placeable.");
            Require(fixture.Authority.Snapshot().entities.Count == 3 && fixture.Authority.Snapshot().revision == 3,
                "All valid formal commands should be preserved, including warned proxy overlaps.");
        }

        private static void TransformCannotOverlapAnotherObject()
        {
            Fixture fixture = new Fixture();
            EditCommand first = fixture.Create();
            first.transform = Pose(-2f, 0f, 0f);
            Require(fixture.Authority.Apply(first).accepted, "First transform fixture object failed.");
            EditCommand second = fixture.Create();
            second.transform = Pose(2f, 0f, 0f);
            Require(fixture.Authority.Apply(second).accepted, "Second transform fixture object failed.");
            Require(fixture.Acquire(PcClient, first.entityId).Granted, "Moving object lease setup failed.");
            EditCommand move = fixture.Edit(first.entityId, 1, EditCommandType.SetTransform);
            move.transform = Pose(1.5f, 0f, 0f);
            CommandResult accepted = fixture.Authority.Apply(move);
            SpaceDocument snapshot = fixture.Authority.Snapshot();
            Require(accepted.accepted && snapshot.revision == 3 && snapshot.entities[0].transform.positionMeters.x == 1.5f,
                "A host must accept a valid transform even when the coarse greybox proxy reports an overlap.");
            Require(fixture.Rules.GetOverlapWarning(fixture.Catalog.TryGet(CubeAsset, out AssetDefinition cube) ? cube : null,
                snapshot.entities[0].transform, snapshot.entities, snapshot.entities[0].entityId) != null,
                "The moved entity should retain a queryable, non-blocking overlap warning against other objects.");
        }

        private static void StackingRequiresDeclaredFullSupport()
        {
            Fixture fixture = new Fixture();
            EditCommand platform = fixture.Create();
            platform.assetId = PlatformAsset;
            platform.transform = Pose(0f, 0f, 0f);
            Require(fixture.Authority.Apply(platform).accepted, "A ground-supported stone surface should be placeable.");

            EditCommand supported = fixture.Create();
            supported.transform = Pose(0f, 0.25f, 0f);
            Require(fixture.Authority.Apply(supported).accepted, "A stone-compatible object fully inside a declared top surface should be supported.");

            EditCommand unsupported = fixture.Create();
            unsupported.transform = Pose(3f, 0.25f, 0f);
            CommandResult rejected = fixture.Authority.Apply(unsupported);
            Require(!rejected.accepted && rejected.reason.Contains("support surface"), "Floating objects or partial footprints outside a support must be rejected.");
            Require(fixture.Authority.Snapshot().entities.Count == 2, "An unsupported object must not enter the formal document.");
        }

        private static void SupportCannotMoveOrDeleteWhileObjectsRestOnIt()
        {
            Fixture fixture = new Fixture();
            EditCommand platform = fixture.Create();
            platform.assetId = PlatformAsset;
            platform.transform = Pose(0f, 0f, 0f);
            Require(fixture.Authority.Apply(platform).accepted, "Support platform setup failed.");
            EditCommand supported = fixture.Create();
            supported.transform = Pose(0f, 0.25f, 0f);
            Require(fixture.Authority.Apply(supported).accepted, "Supported child setup failed.");
            Require(fixture.Acquire(PcClient, platform.entityId).Granted, "Support edit lease failed.");

            EditCommand delete = fixture.Edit(platform.entityId, 1, EditCommandType.Delete);
            CommandResult deleteResult = fixture.Authority.Apply(delete);
            Require(fixture.Acquire(PcClient, platform.entityId).Granted, "Support edit lease reacquisition failed after rejected deletion.");
            EditCommand move = fixture.Edit(platform.entityId, 1, EditCommandType.SetTransform);
            move.transform = Pose(2f, 0f, 0f);
            CommandResult moveResult = fixture.Authority.Apply(move);
            Require(!deleteResult.accepted && deleteResult.reason.Contains("resting on this support"),
                "Deleting a support must explain that dependent objects need attention first.");
            Require(!moveResult.accepted && moveResult.reason.Contains("resting on this support"),
                "Moving a support must not orphan a currently supported object.");
            Require(fixture.Authority.Snapshot().revision == 2, "Rejected support movement/deletion must preserve formal state.");

            Require(fixture.Acquire(PcClient, supported.entityId).Granted, "Dependent-object cleanup lease failed.");
            Require(fixture.Authority.Apply(fixture.Edit(supported.entityId, 1, EditCommandType.Delete)).accepted,
                "Removing the dependent object should succeed.");
            Require(fixture.Acquire(PcClient, platform.entityId).Granted, "Support reacquisition failed after dependent removal.");
            move.commandId = NewId();
            move.documentEpoch = fixture.Authority.Snapshot().documentEpoch;
            move.expectedEntityVersion = 1;
            Require(fixture.Authority.Apply(move).accepted, "A support may move after its dependent object is removed.");
        }

        private static void OverlappingDocumentLoadsWithWarning()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Authority.Apply(fixture.Create()).accepted, "Valid replacement setup create failed.");
            SpaceDocument before = fixture.Authority.Snapshot();
            SpaceDocument overlapping = before.Clone();
            SceneEntity duplicate = overlapping.entities[0].Clone();
            duplicate.entityId = NewId();
            overlapping.entities.Add(duplicate);
            fixture.Authority.ReplaceDocument(overlapping);
            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.documentEpoch != before.documentEpoch && after.revision == 0 && after.entities.Count == 2,
                "A previously valid authored document with greybox overlaps must load without losing committed entities.");
        }

        private static void UnknownAssetIsRejected()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            create.assetId = "unknown.asset";
            Require(!fixture.Authority.Apply(create).accepted, "Unknown assets must be rejected instead of silently substituted.");
            Require(fixture.Authority.Snapshot().entities.Count == 0, "Unknown asset cannot enter formal state.");
        }

        private static void CanonicalYawAndExactBoundaryAgree()
        {
            Fixture fixture = new Fixture();
            EditCommand rightAngle = fixture.Create();
            rightAngle.transform = Pose(-5.5f, 0f, 0f, 90f);
            Require(fixture.Authority.Apply(rightAngle).accepted, "An exact right-angle edge cannot be rejected by floating-point trigonometric noise.");
            EditCommand largeAngle = fixture.Create();
            float yaw = float.MaxValue;
            float reducedYaw = yaw % 360f;
            if (reducedYaw < 0f)
            {
                reducedYaw += 360f;
            }

            double angle = reducedYaw * Math.PI / 180.0;
            double halfExtent = 0.5 * (Math.Abs(Math.Cos(angle)) + Math.Abs(Math.Sin(angle)));
            largeAngle.transform = Pose((float)(6.0 - halfExtent - 0.001), 0f, 0f, yaw);
            CommandResult result = fixture.Authority.Apply(largeAngle);
            Require(result.accepted, "A large finite yaw must be checked using the same canonical orientation stored in the document.");
            Require(result.entity.transform.yawDegrees >= 0f && result.entity.transform.yawDegrees < 360f, "Committed yaw must use the canonical range.");
            EditCommand outside = fixture.Create();
            outside.transform = Pose(5.5001f, 0f, 0f, 90f);
            Require(!fixture.Authority.Apply(outside).accepted, "Boundary numerical tolerance must not allow meaningful footprint overflow.");
        }

        private static void RejectedOutcomeCannotBeReplayedIntoSuccess()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            EditCommand missingLease = fixture.Edit(entityId, 1, EditCommandType.SetTransform);
            CommandResult rejected = fixture.Authority.Apply(missingLease);
            Require(!rejected.accepted, "Setup edit should be rejected without a lease.");
            Require(fixture.Acquire(PcClient, entityId).Granted, "Lease acquisition failed.");
            CommandResult replay = fixture.Authority.Apply(missingLease.Clone());
            Require(!replay.accepted && replay.reason == rejected.reason && replay.revision == rejected.revision, "A command result is stable even if later conditions would allow a new command.");
            Require(fixture.Authority.Snapshot().revision == 1, "A rejected replay must not mutate the document.");
            EditCommand fresh = missingLease.Clone();
            fresh.commandId = NewId();
            Require(fixture.Authority.Apply(fresh).accepted, "A new command ID with the now-valid lease should commit once.");
        }

        private static void HugeYawCannotBypassCreateSetOrLoadBounds()
        {
            Fixture fixture = new Fixture();
            EntityTransform outsideAfterNormalization = Pose(5.31f, 0f, 0f, 1e18f);
            EditCommand create = fixture.Create();
            create.transform = outsideAfterNormalization.Clone();
            Require(!fixture.Authority.Apply(create).accepted, "Create must evaluate the saved orientation's actual footprint for huge finite yaw.");
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Lease acquisition failed.");
            EditCommand transform = fixture.Edit(entityId, 1, EditCommandType.SetTransform);
            transform.transform = outsideAfterNormalization.Clone();
            Require(!fixture.Authority.Apply(transform).accepted, "SetTransform cannot admit a footprint that only fits before yaw normalization.");
            SpaceDocument before = fixture.Authority.Snapshot();
            SpaceDocument candidate = before.Clone();
            candidate.entities[0].transform = outsideAfterNormalization.Clone();
            RequireThrowsArgument(() => fixture.Authority.ReplaceDocument(candidate), "Loading must reject the same out-of-bounds canonical orientation.");
            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.revision == before.revision && after.documentEpoch == before.documentEpoch && after.entities[0].transform.positionMeters.x == 0f, "All rejected entry paths must preserve current formal state.");
        }

        private static void ExpiredLeaseCannotCommitAtExactExpiry()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Lease acquisition failed.");
            fixture.Clock.Now = 5.0;
            Require(!fixture.Authority.Apply(fixture.Edit(entityId, 1, EditCommandType.SetTransform)).accepted, "At exact lease expiry the former owner cannot commit.");
            Require(fixture.Acquire(VrClient, entityId).Granted, "The expired object should immediately be available to another participant.");
            Require(fixture.Authority.Snapshot().revision == 1, "Expiry and reacquisition are transient rather than formal edits.");
        }

        private static void ReplaceDocumentStartsFreshEpoch()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            SpaceDocument incoming = fixture.Authority.Snapshot();
            string previousEpoch = incoming.documentEpoch;
            incoming.entities[0].entityVersion = 57;
            incoming.revision = 900;
            fixture.Authority.ReplaceDocument(incoming);
            SpaceDocument replaced = fixture.Authority.Snapshot();
            Require(replaced.documentEpoch != previousEpoch && !string.IsNullOrWhiteSpace(replaced.documentEpoch), "Load must issue a fresh epoch.");
            Require(replaced.revision == 0 && replaced.entities[0].entityVersion == 1, "Versions restart in the new epoch.");
            Require(replaced.entities[0].entityId == entityId, "Loading must preserve the work's stable entity IDs.");
            incoming.entities[0].transform.positionMeters = new PositionMeters(500f, 0f, 0f);
            incoming.entities.Clear();
            Require(fixture.Authority.Snapshot().entities.Count == 1 && fixture.Authority.Snapshot().entities[0].transform.positionMeters.x == 0f, "Authority cannot retain mutable references from loaded input.");
            Require(fixture.Authority.Snapshot().documentEpoch == replaced.documentEpoch, "A snapshot read must not create a new epoch.");
        }

        private static void ReplaceClearsTransientContext()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            Require(fixture.Authority.Apply(create).accepted, "Setup create failed.");
            Require(fixture.Acquire(PcClient, create.entityId).Granted, "Initial lease failed.");
            fixture.Authority.ReplaceDocument(fixture.Authority.Snapshot());
            Require(fixture.Acquire(VrClient, create.entityId).Granted, "Old epoch ownership must be cleared by load.");
            Require(!fixture.Authority.Apply(create.Clone()).accepted, "Old-epoch create must be rejected even if its command was confirmed before loading.");
            SpaceDocument empty = fixture.Authority.Snapshot();
            empty.entities.Clear();
            fixture.Authority.ReplaceDocument(empty);
            create.documentEpoch = fixture.Authority.Snapshot().documentEpoch;
            CommandResult fresh = fixture.Authority.Apply(create);
            Require(fresh.accepted && fresh.revision == 1, "A new epoch must clear old dedup and reserved-ID state.");
        }

        private static void InvalidDocumentPreservesCurrentState()
        {
            Fixture fixture = new Fixture(2);
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            SpaceDocument before = fixture.Authority.Snapshot();
            List<SpaceDocument> invalidDocuments = new List<SpaceDocument> { null };
            SpaceDocument unknownAsset = before.Clone();
            unknownAsset.entities[0].assetId = "missing.asset";
            invalidDocuments.Add(unknownAsset);
            SpaceDocument wrongSchema = before.Clone();
            wrongSchema.schemaVersion = 99;
            invalidDocuments.Add(wrongSchema);
            SpaceDocument missingEntities = before.Clone();
            missingEntities.entities = null;
            invalidDocuments.Add(missingEntities);
            SpaceDocument nonFinite = before.Clone();
            nonFinite.entities[0].transform.positionMeters = new PositionMeters(float.NaN, 0f, 0f);
            invalidDocuments.Add(nonFinite);
            SpaceDocument overLimit = before.Clone();
            SceneEntity second = before.entities[0].Clone();
            second.entityId = NewId();
            SceneEntity third = before.entities[0].Clone();
            third.entityId = NewId();
            overLimit.entities.Add(second);
            overLimit.entities.Add(third);
            invalidDocuments.Add(overLimit);
            foreach (SpaceDocument invalid in invalidDocuments)
            {
                RequireThrowsArgument(() => fixture.Authority.ReplaceDocument(invalid), "Invalid replacement documents must fail validation.");
                SpaceDocument after = fixture.Authority.Snapshot();
                Require(after.documentEpoch == before.documentEpoch && after.revision == before.revision, "Invalid load must not change epoch or revision.");
                Require(after.entities.Count == 1 && after.entities[0].assetId == CubeAsset, "Invalid load must preserve the current document.");
                Require(!fixture.Acquire(VrClient, entityId).Granted, "Invalid load must preserve existing editing ownership.");
            }
        }

        private static void DuplicateDocumentIdsAreRejected()
        {
            Fixture fixture = new Fixture();
            fixture.AddCube();
            SpaceDocument before = fixture.Authority.Snapshot();
            SpaceDocument duplicate = before.Clone();
            duplicate.entities.Add(duplicate.entities[0].Clone());
            RequireThrowsArgument(() => fixture.Authority.ReplaceDocument(duplicate), "Duplicate entity IDs in a loaded document must be rejected.");
            Require(fixture.Authority.Snapshot().documentEpoch == before.documentEpoch && fixture.Authority.Snapshot().entities.Count == 1, "Duplicate-ID rejection must preserve current state.");
        }

        private static void LeaseMessagesCheckEpochAndSession()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            string epoch = fixture.Authority.Snapshot().documentEpoch;
            Require(!fixture.Authority.AcquireEdit(NewId(), epoch, PcClient, entityId).Granted, "Acquire must validate session.");
            Require(!fixture.Authority.AcquireEdit(fixture.SessionId, NewId(), PcClient, entityId).Granted, "Acquire must validate epoch.");
            Require(fixture.Acquire(PcClient, entityId).Granted, "Initial lease failed.");
            Require(!fixture.Authority.RenewEdit(NewId(), epoch, PcClient, entityId).Granted, "Renew must validate session.");
            Require(!fixture.Authority.RenewEdit(fixture.SessionId, NewId(), PcClient, entityId).Granted, "Renew must validate epoch.");
            Require(!fixture.Authority.ReleaseEdit(NewId(), epoch, PcClient, entityId).Granted, "Release must validate session.");
            Require(!fixture.Authority.ReleaseEdit(fixture.SessionId, NewId(), PcClient, entityId).Granted, "Release must validate epoch.");
            Require(!fixture.Acquire(VrClient, entityId).Granted, "Wrong-context messages cannot remove current ownership.");
        }

        private static void UndoCreateRemovesOnlyItsTopCreatedEntity()
        {
            Fixture fixture = new Fixture();
            EditCommand create = fixture.Create();
            Require(fixture.Authority.Apply(create).accepted, "Create setup failed.");
            EditCommand undo = fixture.Undo(create, PcClient, 1);
            CommandResult result = fixture.Authority.Apply(undo);
            Require(result.accepted && result.revision == 2 && fixture.Authority.Snapshot().entities.Count == 0,
                "Undoing the author's latest create removes only that formal entity.");
            Require(fixture.Authority.Apply(undo.Clone()).accepted && fixture.Authority.Snapshot().revision == 2,
                "Repeating the same Undo commandId returns its original acknowledgement without another revision.");
        }

        private static void UndoTransformRestoresBeforeWithNewRevision()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Transform lease setup failed.");
            EditCommand transform = fixture.Edit(entityId, 1, EditCommandType.SetTransform);
            transform.transform.positionMeters = new PositionMeters(1f, 0f, 2f);
            Require(fixture.Authority.Apply(transform).accepted, "Transform setup failed.");
            EditCommand undo = fixture.Undo(transform, PcClient, 2);
            CommandResult result = fixture.Authority.Apply(undo);
            SceneEntity restored = fixture.Authority.Snapshot().entities[0];
            Require(result.accepted && result.revision == 3 && restored.entityVersion == 3 &&
                restored.transform.positionMeters.x == 0f && restored.transform.positionMeters.z == 0f,
                "Undo restores the previous transform while increasing revision and entity version.");
        }

        private static void UndoDeleteRestoresSameIDWithNewVersion()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Delete lease setup failed.");
            EditCommand deletion = fixture.Edit(entityId, 1, EditCommandType.Delete);
            Require(fixture.Authority.Apply(deletion).accepted, "Delete setup failed.");
            CommandResult result = fixture.Authority.Apply(fixture.Undo(deletion, PcClient, 0));
            SpaceDocument restored = fixture.Authority.Snapshot();
            Require(result.accepted && restored.revision == 3 && restored.entities.Count == 1 &&
                restored.entities[0].entityId == entityId && restored.entities[0].entityVersion == 2,
                "Undoing a delete must restore the same identity and advance its version.");
        }

        private static void UndoRejectsOtherAuthorAndActiveLease()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(VrClient, entityId).Granted, "VR edit lease setup failed.");
            EditCommand remoteTransform = fixture.Edit(entityId, 1, EditCommandType.SetTransform, VrClient);
            Require(fixture.Authority.Apply(remoteTransform).accepted, "VR transform setup failed.");
            Require(!fixture.Authority.Apply(fixture.Undo(remoteTransform, PcClient, 2)).accepted,
                "A participant cannot undo the most recent operation authored by someone else.");
            Require(fixture.Acquire(PcClient, entityId).Granted, "Active lease setup failed.");
            Require(!fixture.Authority.Apply(fixture.Undo(remoteTransform, VrClient, 2, NewId())).accepted,
                "Undo is rejected while any participant holds an unfinished editing lease.");
            Require(fixture.Authority.Snapshot().revision == 2 && fixture.Authority.Snapshot().entities[0].transform.positionMeters.x == 1f,
                "Rejected undo attempts must preserve formal state.");
        }

        private static void UndoRejectsOldTargetAndDuplicateIsIdempotent()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Acquire(PcClient, entityId).Granted, "Transform lease setup failed.");
            EditCommand transform = fixture.Edit(entityId, 1, EditCommandType.SetTransform);
            transform.transform.positionMeters = new PositionMeters(1f, 0f, 0f);
            Require(fixture.Authority.Apply(transform).accepted, "Transform setup failed.");
            EditCommand firstUndo = fixture.Undo(transform, PcClient, 2);
            Require(fixture.Authority.Apply(firstUndo).accepted, "First Undo failed.");
            CommandResult replay = fixture.Authority.Apply(firstUndo.Clone());
            Require(replay.accepted && replay.isReplay && replay.revision == 3 && fixture.Authority.Snapshot().revision == 3,
                "The same Undo commandId is idempotent even after its original target leaves the history stack.");
            EditCommand staleUndo = fixture.Undo(transform, PcClient, 3, NewId());
            Require(!fixture.Authority.Apply(staleUndo).accepted && fixture.Authority.Snapshot().revision == 3,
                "A new Undo command cannot reuse the already-undone target ID.");
        }

        private static void UndoHistoryRetainsOnlyThirtyEntries()
        {
            Fixture fixture = new Fixture(60);
            for (int index = 0; index < SpaceAuthority.MaximumUndoHistory + 2; index++)
            {
                EditCommand create = fixture.Create();
                create.transform = Pose((index % 8) * 1.25f - 4.375f, 0f, (index / 8) * 1.25f - 1.875f);
                Require(fixture.Authority.Apply(create).accepted, "History fixture create failed.");
            }

            Require(fixture.Authority.UndoHistoryCount == SpaceAuthority.MaximumUndoHistory,
                "Only the bounded latest thirty operations should remain eligible for undo.");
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

        private static void RequireThrowsArgument(Action action, string failure)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                return;
            }

            throw new InvalidOperationException(failure);
        }

        private static EntityTransform Pose(float horizontal, float vertical, float depth, float yaw = 0f, float scale = 1f)
        {
            return new EntityTransform
            {
                positionMeters = new PositionMeters(horizontal, vertical, depth),
                yawDegrees = yaw,
                uniformScale = scale
            };
        }

        private static string NewId()
        {
            return Guid.NewGuid().ToString("N");
        }

        private sealed class FakeClock : IMonotonicClock
        {
            public double Now;
            public double Seconds => Now;
        }

        private sealed class Fixture
        {
            public readonly string SessionId = NewId();
            public readonly FakeClock Clock = new FakeClock();
            public readonly SpaceAuthority Authority;

            public Fixture(int entityLimit = 60)
            {
                AssetCatalog catalog = new AssetCatalog("graybox-1", new[]
                {
                    new AssetDefinition(CubeAsset, 0.5f, 0.5f, 1f, 0.5f, 2f, PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone),
                new AssetDefinition(PlatformAsset, 1f, 1f, 0.25f, 0.5f, 2f, PlacementSurfaceMask.Ground, PlacementSurfaceMask.Stone)
                });
                Catalog = catalog;
                Rules = new SpaceRules(-6f, 6f, -6f, 6f, entityLimit, catalog);
                Authority = new SpaceAuthority(catalog, Rules, Clock, SessionId);
            }

            public readonly AssetCatalog Catalog;
            public readonly SpaceRules Rules;

            public EditCommand Create()
            {
                return new EditCommand
                {
                    sessionId = SessionId,
                    documentEpoch = Authority.Snapshot().documentEpoch,
                    clientId = PcClient,
                    commandId = NewId(),
                    type = EditCommandType.Create,
                    entityId = NewId(),
                    assetId = CubeAsset,
                    expectedEntityVersion = 0,
                    transform = Pose(0f, 0f, 0f)
                };
            }

            public string AddCube()
            {
                EditCommand create = Create();
                Require(Authority.Apply(create).accepted, "Setup create failed.");
                return create.entityId;
            }

            public EditCommand Edit(string entityId, int expectedVersion, EditCommandType type, string clientId = PcClient)
            {
                return new EditCommand
                {
                    sessionId = SessionId,
                    documentEpoch = Authority.Snapshot().documentEpoch,
                    clientId = clientId,
                    commandId = NewId(),
                    type = type,
                    entityId = entityId,
                    expectedEntityVersion = expectedVersion,
                    transform = type == EditCommandType.SetTransform ? Pose(1f, 0f, 1f) : null
                };
            }

            public EditCommand Undo(EditCommand target, string author, int expectedVersion, string commandId = null)
            {
                SpaceDocument current = Authority.Snapshot();
                return new EditCommand
                {
                    sessionId = SessionId,
                    documentEpoch = current.documentEpoch,
                    clientId = author,
                    commandId = commandId ?? NewId(),
                    type = EditCommandType.Undo,
                    entityId = target.entityId,
                    expectedEntityVersion = expectedVersion,
                    undoTargetCommandId = target.commandId
                };
            }

            public LeaseResult Acquire(string clientId, string entityId)
            {
                return Authority.AcquireEdit(SessionId, Authority.Snapshot().documentEpoch, clientId, entityId);
            }

            public LeaseResult Renew(string clientId, string entityId)
            {
                return Authority.RenewEdit(SessionId, Authority.Snapshot().documentEpoch, clientId, entityId);
            }

            public LeaseResult Release(string clientId, string entityId)
            {
                return Authority.ReleaseEdit(SessionId, Authority.Snapshot().documentEpoch, clientId, entityId);
            }
        }
    }
}
