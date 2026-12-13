using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public static class RoomCoordinatorTests
    {
        private const string ApplicationVersion = "graybox-1";
        private const string CatalogVersion = "graybox-1";
        private const string CubeAsset = "test.cube";
        private const string HostClient = "pc";
        private const string RemoteClient = "vr-client";
        private const string SessionId = "11111111111141118111111111111111";

        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "RoomCoordinator.JoinRejectsVersionCatalogTemplateAndSession", JoinRejectsVersionCatalogTemplateAndSession);
            Run(passed, "RoomCoordinator.JoinAdoptsHostCourtyardFromCompatibleLocalTemplate", JoinAdoptsHostCourtyardFromCompatibleLocalTemplate);
            Run(passed, "RoomCoordinator.RejectsSecondRemote", RejectsSecondRemote);
            Run(passed, "RoomCoordinator.WelcomeContainsDeepClonedFullSnapshot", WelcomeContainsDeepClonedFullSnapshot);
            Run(passed, "RoomCoordinator.LeaseUsesJoinedRemoteIdentity", LeaseUsesJoinedRemoteIdentity);
            Run(passed, "RoomCoordinator.RejectsWrongContextForEveryKind", RejectsWrongContextForEveryKind);
            Run(passed, "RoomCoordinator.RejectsOuterInnerCommandConflicts", RejectsOuterInnerCommandConflicts);
            Run(passed, "RoomCoordinator.CreateAcknowledgesAndBroadcastsState", CreateAcknowledgesAndBroadcastsState);
            Run(passed, "RoomCoordinator.ReplayOnlyAcknowledgesWithoutReplacingNewerState", ReplayOnlyAcknowledgesWithoutReplacingNewerState);
            Run(passed, "RoomCoordinator.RejectsPreviewWithoutLease", RejectsPreviewWithoutLease);
            Run(passed, "RoomCoordinator.CoalescesPreviewsAtTenHertzWithoutDocumentChanges", CoalescesPreviewsAtTenHertzWithoutDocumentChanges);
            Run(passed, "RoomCoordinator.DoesNotDrainExpiredOrReleasedLeasePreviews", DoesNotDrainExpiredOrReleasedLeasePreviews);
            Run(passed, "RoomCoordinator.VisitorPoseRequiresFiniteFreshCurrentContext", VisitorPoseRequiresFiniteFreshCurrentContext);
            Run(passed, "RoomCoordinator.ReplaceClearsTransientStateAndReturnsSnapshot", ReplaceClearsTransientStateAndReturnsSnapshot);
            Run(passed, "RoomCoordinator.InvalidReplacePreservesStateAndReconnectUsesCurrentEpoch", InvalidReplacePreservesStateAndReconnectUsesCurrentEpoch);
            Run(passed, "RoomCoordinator.PreviewUsesTheCommittedCanonicalPose", PreviewUsesTheCommittedCanonicalPose);
            Run(passed, "RoomCoordinator.RejectedCommitClearsThePendingPreview", RejectedCommitClearsThePendingPreview);
            Run(passed, "RoomCoordinator.SemanticDenialBroadcastsOwnedLeaseRelease", SemanticDenialBroadcastsOwnedLeaseRelease);
            Run(passed, "RoomCoordinator.HeartbeatAndLeaseAcksRetainCorrelation", HeartbeatAndLeaseAcksRetainCorrelation);
            Run(passed, "RoomCoordinator.NotificationIsolationAndReentryGuard", NotificationIsolationAndReentryGuard);
            Run(passed, "RoomCoordinator.RenewCannotReviveAnOldPendingPreview", RenewCannotReviveAnOldPendingPreview);
            Run(passed, "RoomCoordinator.InitialJoinLearnsHostSessionFromWelcome", InitialJoinLearnsHostSessionFromWelcome);
            Run(passed, "RoomCoordinator.ChallengeUsesOnlyCommittedLayout", ChallengeUsesOnlyCommittedLayout);
            Run(passed, "RoomCoordinator.ChallengeRejectsWrongContextAndInvalidPose", ChallengeRejectsWrongContextAndInvalidPose);
            Run(passed, "RoomCoordinator.ChallengeReplyCorrelatesExactRequestAndBoundsOutcome", ChallengeReplyCorrelatesExactRequestAndBoundsOutcome);
            Run(passed, "RoomCoordinator.LocalChallengeUsesTheSameAuthorityAndClearsOldEpoch", LocalChallengeUsesTheSameAuthorityAndClearsOldEpoch);
            return passed;
        }

        private static void ChallengeUsesOnlyCommittedLayout()
        {
            ChallengeFixture fixture = new ChallengeFixture();
            fixture.Join();
            int hostNotifications = 0;
            fixture.Coordinator.HostNotification += _ => hostNotifications++;
            string rockId = JiangnanCourtyardTemplate.BlockedRockEntityId;
            RoomWireMessage request = fixture.Request();
            Require(fixture.Authority.AcquireEdit(SessionId, request.documentEpoch, RemoteClient, rockId).Granted,
                "The test rock must support preview without mutation.");
            RoomWireMessage preview = request.Clone();
            preview.kind = RoomMessageKind.PreviewTransform;
            preview.entityId = rockId;
            preview.transform = Pose(2f, 0f, 4.45f);
            RequireNoError(fixture.Coordinator.HandleRemote(preview), "The rock preview failed to reach the host.");
            Require(fixture.Coordinator.DrainPreviews().Count == 1, "The proposed rock position must actually be pending before its formal commit.");
            request.challengeOutcome = new RoomChallengeOutcome
            {
                kind = ThroughWindowResultKind.Visible, visibleSampleCount = 9, totalSampleCount = 9, explanation = "Untrusted client result"
            };
            IReadOnlyList<RoomWireMessage> replies = fixture.Coordinator.HandleRemote(request);
            Require(replies.Count == 1 && replies[0].accepted && replies[0].IsChallengeReplyTo(request) &&
                replies[0].challengeOutcome.kind == ThroughWindowResultKind.Occluded && replies[0].challengeOutcome.visibleSampleCount == 6 &&
                replies[0].challengeOutcome.mainOccluderEntityId == rockId && hostNotifications == 0 && fixture.Authority.Snapshot().revision == 0,
                "The requester must receive only the authority's 6/9 result for the committed rock; neither preview nor client-claimed success can change it.");

            RoomWireMessage commit = request.Clone();
            commit.kind = RoomMessageKind.CommitCommand;
            commit.entityId = rockId;
            commit.commandId = NewId();
            commit.command = new EditCommand
            {
                sessionId = SessionId, documentEpoch = request.documentEpoch, clientId = RemoteClient, commandId = commit.commandId,
                entityId = rockId, expectedEntityVersion = 1, type = EditCommandType.SetTransform, transform = preview.transform.Clone()
            };
            IReadOnlyList<RoomWireMessage> committed = fixture.Coordinator.HandleRemote(commit);
            Require(committed.Count == 2 && committed[0].accepted && hostNotifications == 1, "The rock move must commit at revision 1.");
            RoomWireMessage stale = fixture.Coordinator.HandleRemote(request)[0];
            Require(stale.IsChallengeReplyTo(request) && !stale.accepted && stale.revision == 1 && stale.challengeOutcome == null,
                "Replaying a check against an older revision must give a correlated rejection, not a new result labeled with old input.");
            RoomWireMessage fresh = fixture.Request();
            RoomWireMessage revised = fixture.Coordinator.HandleRemote(fresh)[0];
            Require(revised.accepted && revised.IsChallengeReplyTo(fresh) && revised.challengeOutcome.kind == ThroughWindowResultKind.Visible &&
                revised.challengeOutcome.visibleSampleCount == 9 && revised.revision == 1 && hostNotifications == 1 &&
                fixture.Authority.Snapshot().revision == 1,
                "After the rock actually commits away from the ray, a fresh request must return 9/9 without another mutation or notification.");
        }

        private static void ChallengeRejectsWrongContextAndInvalidPose()
        {
            ChallengeFixture fixture = new ChallengeFixture();
            RequireRejected(fixture.Coordinator.HandleRemote(fixture.Request()), "An unjoined participant must not get a task result.");
            fixture.Join();
            foreach (Action<RoomWireMessage> invalidate in new Action<RoomWireMessage>[]
            {
                request => request.clientId = "other-client", request => request.clientId = HostClient,
                request => request.protocolVersion = 2, request => request.sessionId = NewId(), request => request.documentEpoch = NewId(),
                request => request.applicationVersion = "unsupported", request => request.catalogVersion = "unsupported",
                request => request.kind = RoomMessageKind.ChallengeResult,
                request => request.commandId = null, request => request.commandId = new string('a', 129), request => request.revision = -1,
                request => request.challengeObservation = null,
                request => request.challengeObservation.positionMeters.x = float.NaN,
                request => request.challengeObservation.positionMeters.y = float.PositiveInfinity,
                request => request.challengeObservation.positionMeters.z = float.MaxValue,
                request => request.challengeObservation.yawDegrees = 360f,
                request => request.challengeObservation.pitchUpDegrees = 91f
            })
            {
                RoomWireMessage request = fixture.Request();
                invalidate(request);
                IReadOnlyList<RoomWireMessage> rejected = fixture.Coordinator.HandleRemote(request);
                RequireRejected(rejected, "A malformed request or spoofed result reached the task.");
                Require(rejected.Count == 1 && rejected[0].challengeOutcome == null, "Invalid peer input must not receive a computed outcome.");
            }
            RoomWireMessage outside = fixture.Request();
            outside.challengeObservation.positionMeters.x = 2f;
            RoomWireMessage response = fixture.Coordinator.HandleRemote(outside)[0];
            Require(response.accepted && response.IsChallengeReplyTo(outside) && response.challengeOutcome.visibleSampleCount == 0 &&
                response.challengeOutcome.kind == ThroughWindowResultKind.OutsideObservationZone && fixture.Evaluations == 1,
                "A valid pose outside the configured region needs typed guidance; malformed poses must never run evaluation.");
        }

        private static void ChallengeReplyCorrelatesExactRequestAndBoundsOutcome()
        {
            ChallengeFixture fixture = new ChallengeFixture();
            fixture.Join();
            RoomWireMessage request = fixture.Request();
            RoomWireMessage response = fixture.Coordinator.HandleRemote(request)[0];
            Require(response.IsChallengeReplyTo(request) && response.challengeOutcome.ToEvaluation().VisibleSampleCount == 6,
                "The host returned an invalid typed task result.");
            foreach (Action<RoomWireMessage> corrupt in new Action<RoomWireMessage>[]
            {
                reply => reply.commandId = NewId(), reply => reply.clientId = RemoteClient, reply => reply.sourceClientId = "other-client",
                reply => reply.sessionId = NewId(), reply => reply.documentEpoch = NewId(), reply => reply.revision++,
                reply => reply.applicationVersion = "wrong app", reply => reply.catalogVersion = "wrong catalog", reply => reply.templateVersion++,
                reply => reply.challengeObservation.positionMeters.y += 0.0001f, reply => reply.challengeObservation.yawDegrees = 1f,
                reply => reply.challengeObservation.pitchUpDegrees = float.NaN, reply => reply.challengeOutcome = null,
                reply => reply.challengeOutcome.visibleSampleCount = -1, reply => reply.challengeOutcome.visibleSampleCount = 10,
                reply => reply.challengeOutcome.totalSampleCount = 65, reply => reply.challengeOutcome.kind = (ThroughWindowResultKind)99,
                reply => reply.challengeOutcome.mainOccluderEntityId = null, reply => reply.challengeOutcome.explanation = new string('a', 513)
            })
            {
                RoomWireMessage malformed = response.Clone();
                corrupt(malformed);
                Require(!malformed.IsChallengeReplyTo(request), "A wrong or malformed task reply matched its request.");
            }
            Require(response.IsChallengeReplyTo(request) && response.challengeOutcome.visibleSampleCount == 6 &&
                request.challengeObservation.positionMeters.y == 1.6f, "Cloning a challenge message exposed its observation or result to mutation.");
            Require(!response.IsChallengeReplyTo(fixture.Request()), "An old reply must not attach to a later check at the same revision and pose.");
        }

        private static void LocalChallengeUsesTheSameAuthorityAndClearsOldEpoch()
        {
            ChallengeFixture fixture = new ChallengeFixture();
            RoomWireMessage hostRequest = fixture.Request(HostClient);
            RoomWireMessage local = fixture.Coordinator.HandleLocalChallenge(hostRequest);
            Require(local.accepted && local.IsChallengeReplyTo(hostRequest) && local.challengeOutcome.kind == ThroughWindowResultKind.Occluded &&
                fixture.Authority.Snapshot().revision == 0, "Local and hosted authority disagreement or document mutation.");
            Require(!fixture.Coordinator.HandleLocalChallenge(fixture.Request(RemoteClient)).accepted,
                "A remote participant cannot call the local authority path.");
            fixture.Join();
            RoomWireMessage oldRemote = fixture.Request();
            fixture.Coordinator.ReplaceDocument(JiangnanCourtyardTemplate.CreateReference(false));
            RequireRejected(fixture.Coordinator.HandleRemote(oldRemote), "An old epoch must not retrieve a result for a replacement layout.");
            RoomWireMessage current = fixture.Request();
            RoomWireMessage newReply = fixture.Coordinator.HandleRemote(current)[0];
            Require(newReply.accepted && newReply.IsChallengeReplyTo(current) && newReply.documentEpoch != oldRemote.documentEpoch &&
                newReply.challengeOutcome.visibleSampleCount == 9 && newReply.revision == 0, "The replacement epoch must evaluate its own committed layout.");
            fixture.Coordinator.Disconnect(RemoteClient);
            RequireRejected(fixture.Coordinator.HandleRemote(current), "A disconnected participant cannot keep querying the last room.");
        }

        private static void JoinRejectsVersionCatalogTemplateAndSession()
        {
            Fixture fixture = new Fixture();
            RoomWireMessage hello = fixture.Hello();
            hello.protocolVersion = 2;
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching protocol version must be rejected.");

            hello = fixture.Hello();
            hello.catalogVersion = "other-catalog";
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching catalog version must be rejected.");

            hello = fixture.Hello();
            hello.templateId = "other-template";
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching template ID must be rejected.");

            hello = fixture.Hello();
            hello.templateVersion++;
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching template version must be rejected.");

            hello = fixture.Hello();
            hello.applicationVersion = "other-application";
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching application version must be rejected.");

            hello = fixture.Hello();
            hello.sessionId = NewId();
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A nonmatching room session must be rejected.");

            hello = fixture.Hello(HostClient);
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "The reserved host identity cannot join as a remote client.");

            hello = fixture.Hello();
            hello.kind = RoomMessageKind.Heartbeat;
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "Only Hello may start a remote join.");

            string[] invalidClientIds = { null, string.Empty, " ", "bad\nclient", new string('x', 129) };
            foreach (string clientId in invalidClientIds)
            {
                Require(!fixture.Coordinator.TryJoin(fixture.Hello(clientId)).Accepted,
                    "Blank, control-character, or overlong client identities must be rejected.");
            }
        }

        private static void JoinAdoptsHostCourtyardFromCompatibleLocalTemplate()
        {
            ChallengeFixture fixture = new ChallengeFixture((templateId, templateVersion) =>
                templateId == "graybox" && templateVersion == 1 ||
                templateId == JiangnanCourtyardTemplate.TemplateId && templateVersion == JiangnanCourtyardTemplate.TemplateVersion);
            SpaceDocument hostBefore = fixture.Authority.Snapshot();
            RoomWireMessage hello = fixture.Request();
            hello.kind = RoomMessageKind.Hello;
            hello.sessionId = null;
            hello.documentEpoch = null;
            hello.templateId = "unknown-template";
            hello.templateVersion = 1;
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "An unregistered template must not join a multi-template room.");
            hello.templateId = "graybox";
            hello.templateVersion = 2;
            Require(!fixture.Coordinator.TryJoin(hello).Accepted, "A known template with an unsupported version must still be rejected.");

            hello.templateVersion = 1;
            RoomJoinResult joined = fixture.Coordinator.TryJoin(hello);
            Require(joined.Accepted && joined.Welcome != null && joined.Welcome.snapshot != null,
                "A client on the compatible startup template must receive the hosted courtyard.");
            RoomWireMessage welcome = joined.Welcome;
            Require(welcome.sessionId == SessionId && welcome.documentEpoch == hostBefore.documentEpoch &&
                welcome.templateId == JiangnanCourtyardTemplate.TemplateId && welcome.templateVersion == JiangnanCourtyardTemplate.TemplateVersion &&
                welcome.revision == hostBefore.revision && welcome.snapshot.documentId == hostBefore.documentId &&
                welcome.snapshot.entities.Count == hostBefore.entities.Count && welcome.snapshot.entities.Count > 0,
                "Welcome must use the authoritative courtyard, not the client's offline template.");
            Require(fixture.Authority.Snapshot().documentEpoch == hostBefore.documentEpoch, "Joining must not replace the hosted work.");

            fixture.Coordinator.Disconnect(RemoteClient);
            hello.templateId = JiangnanCourtyardTemplate.TemplateId;
            hello.templateVersion = JiangnanCourtyardTemplate.TemplateVersion;
            Require(fixture.Coordinator.TryJoin(hello).Accepted, "A client on the same supported template must still join.");
        }

        private static void RejectsSecondRemote()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "The first valid remote should join.");
            RoomJoinResult secondJoin = fixture.Coordinator.TryJoin(fixture.Hello("vr-client-2"));
            Require(!secondJoin.Accepted, "Only one connected remote client is allowed.");
            Require(!fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Reusing the same identity cannot create another active remote connection.");
        }

        private static void PreviewUsesTheCommittedCanonicalPose()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))), "Remote acquire failed.");
            RoomWireMessage preview = fixture.Preview(entityId, 1f);
            preview.transform = Pose(1f, 0.00001f, 1f, 1e18f);
            RequireNoError(fixture.Coordinator.HandleRemote(preview), "A valid preview was rejected.");
            IReadOnlyList<RoomWireMessage> drained = fixture.Coordinator.DrainPreviews();
            Require(drained.Count == 1 && Math.Abs(drained[0].transform.positionMeters.y - 0.00001f) < 1e-8f &&
                drained[0].transform.yawDegrees >= 0f && drained[0].transform.yawDegrees < 360f,
                "Preview must preserve valid support height and use the same canonical yaw as formal commits.");
            Require(fixture.Authority.Snapshot().entities[0].transform.positionMeters.x == 0f && fixture.Authority.Snapshot().revision == 1,
                "Canonical preview must not change formal state.");
            RoomWireMessage commit = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            commit.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = commit.documentEpoch,
                clientId = RemoteClient,
                commandId = commit.commandId,
                entityId = entityId,
                expectedEntityVersion = 1,
                type = EditCommandType.SetTransform,
                transform = preview.transform.Clone()
            };
            IReadOnlyList<RoomWireMessage> committed = fixture.Coordinator.HandleRemote(commit);
            Require(committed.Count == 2 && committed[0].accepted &&
                committed[0].commandResult.entity.transform.yawDegrees == drained[0].transform.yawDegrees,
                "Committed orientation and its valid preview must agree.");
        }

        private static void RejectedCommitClearsThePendingPreview()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))), "Remote acquire failed.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 1f)), "Preview setup failed.");
            RoomWireMessage commit = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            commit.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = commit.documentEpoch,
                clientId = RemoteClient,
                commandId = commit.commandId,
                entityId = entityId,
                expectedEntityVersion = 1,
                type = EditCommandType.SetTransform,
                transform = Pose(100f, 0f, 0f)
            };
            RequireRejected(fixture.Coordinator.HandleRemote(commit), "The out-of-bounds commit must be rejected.");
            Require(fixture.Coordinator.DrainPreviews().Count == 0 && fixture.Authority.Snapshot().revision == 1,
                "A denied final commit must not leave a pending ghost placement to publish later.");
        }

        private static void SemanticDenialBroadcastsOwnedLeaseRelease()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))),
                "Remote lease setup failed.");
            RoomWireMessage visitorPose = fixture.Message(RoomMessageKind.VisitorPose, null);
            visitorPose.positionMeters = new PositionMeters(3f, 0f, 0f);
            RequireNoError(fixture.Coordinator.HandleRemote(visitorPose), "Visitor pose setup failed.");

            RoomWireMessage request = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            request.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = request.documentEpoch,
                clientId = RemoteClient,
                commandId = request.commandId,
                entityId = entityId,
                assetId = CubeAsset,
                expectedEntityVersion = 1,
                type = EditCommandType.SetTransform,
                transform = Pose(3f, 0f, 0f)
            };
            IReadOnlyList<RoomWireMessage> denied = fixture.Coordinator.HandleRemote(request);
            Require(denied.Count == 2 && denied[0].kind == RoomMessageKind.CommandResult && !denied[0].accepted &&
                denied[1].kind == RoomMessageKind.LeaseResult && denied[1].accepted &&
                denied[1].leaseAction == RoomMessageKind.ReleaseEdit && denied[1].entityId == entityId &&
                denied[1].clientId == HostClient && denied[1].sourceClientId == RemoteClient &&
                denied[1].documentEpoch == request.documentEpoch,
                "A visitor-safety denial that releases the current owner's lease must relay an accepted release state.");
            Require(!fixture.Authority.TryGetLeaseOwner(entityId, out _), "The denied command must leave no authoritative lease.");

            Fixture staleFixture = new Fixture();
            string staleEntityId = staleFixture.AddCube();
            Require(staleFixture.Coordinator.TryJoin(staleFixture.Hello()).Accepted, "Stale-version join setup failed.");
            Require(IsAcceptedLease(staleFixture.Coordinator.HandleRemote(staleFixture.Message(RoomMessageKind.AcquireEdit, staleEntityId))),
                "Stale-version lease setup failed.");
            RoomWireMessage staleRequest = staleFixture.Message(RoomMessageKind.CommitCommand, staleEntityId);
            staleRequest.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = staleRequest.documentEpoch,
                clientId = RemoteClient,
                commandId = staleRequest.commandId,
                entityId = staleEntityId,
                assetId = CubeAsset,
                expectedEntityVersion = 0,
                type = EditCommandType.SetTransform,
                transform = Pose(1f, 0f, 0f)
            };
            IReadOnlyList<RoomWireMessage> staleDenied = staleFixture.Coordinator.HandleRemote(staleRequest);
            Require(staleDenied.Count == 1 && staleDenied[0].kind == RoomMessageKind.CommandResult && !staleDenied[0].accepted &&
                staleFixture.Authority.TryGetLeaseOwner(staleEntityId, out string owner) && owner == RemoteClient,
                "A stale-version rejection must retain its current lease and must not broadcast a release.");

            Fixture wrongOwnerFixture = new Fixture();
            string wrongOwnerEntityId = wrongOwnerFixture.AddCube();
            Require(wrongOwnerFixture.Coordinator.TryJoin(wrongOwnerFixture.Hello()).Accepted,
                "Wrong-owner join setup failed.");
            Require(wrongOwnerFixture.Authority.AcquireEdit(SessionId,
                wrongOwnerFixture.Authority.Snapshot().documentEpoch, HostClient, wrongOwnerEntityId).Granted,
                "Host-owned lease setup failed.");
            RoomWireMessage wrongOwnerRequest = wrongOwnerFixture.Message(RoomMessageKind.CommitCommand, wrongOwnerEntityId);
            wrongOwnerRequest.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = wrongOwnerRequest.documentEpoch,
                clientId = RemoteClient,
                commandId = wrongOwnerRequest.commandId,
                entityId = wrongOwnerEntityId,
                assetId = CubeAsset,
                expectedEntityVersion = 1,
                type = EditCommandType.SetTransform,
                transform = Pose(1f, 0f, 0f)
            };
            IReadOnlyList<RoomWireMessage> wrongOwnerDenied = wrongOwnerFixture.Coordinator.HandleRemote(wrongOwnerRequest);
            Require(wrongOwnerDenied.Count == 1 && wrongOwnerDenied[0].kind == RoomMessageKind.CommandResult &&
                !wrongOwnerDenied[0].accepted &&
                wrongOwnerFixture.Authority.TryGetLeaseOwner(wrongOwnerEntityId, out owner) && owner == HostClient,
                "A wrong-owner rejection must not broadcast release of the host's valid lease.");

            Fixture noLeaseFixture = new Fixture();
            string unleasedEntityId = noLeaseFixture.AddCube();
            Require(noLeaseFixture.Coordinator.TryJoin(noLeaseFixture.Hello()).Accepted, "No-lease join setup failed.");
            RoomWireMessage unleasedRequest = noLeaseFixture.Message(RoomMessageKind.CommitCommand, unleasedEntityId);
            unleasedRequest.command = new EditCommand
            {
                sessionId = SessionId,
                documentEpoch = unleasedRequest.documentEpoch,
                clientId = RemoteClient,
                commandId = unleasedRequest.commandId,
                entityId = unleasedEntityId,
                assetId = CubeAsset,
                expectedEntityVersion = 1,
                type = EditCommandType.SetTransform,
                transform = Pose(1f, 0f, 0f)
            };
            IReadOnlyList<RoomWireMessage> unleasedDenied = noLeaseFixture.Coordinator.HandleRemote(unleasedRequest);
            Require(unleasedDenied.Count == 1 && unleasedDenied[0].kind == RoomMessageKind.CommandResult &&
                !unleasedDenied[0].accepted &&
                !noLeaseFixture.Authority.TryGetLeaseOwner(unleasedEntityId, out _),
                "An unleased command rejection must not synthesize a lease release.");
        }

        private static void HeartbeatAndLeaseAcksRetainCorrelation()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            RoomWireMessage acquire = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            IReadOnlyList<RoomWireMessage> acquired = fixture.Coordinator.HandleRemote(acquire);
            Require(acquired.Count == 1 && acquired[0].accepted && acquired[0].commandId == acquire.commandId && acquired[0].revision == 1,
                "Lease acknowledgements must identify the actual request and current formal revision.");
            RoomWireMessage acquiredClone = acquired[0].Clone();
            Require(acquiredClone.leaseAction == RoomMessageKind.AcquireEdit && acquiredClone.sourceClientId == RemoteClient,
                "Lease acknowledgements must retain the request action and owning participant for the occupancy display.");
            RoomWireMessage renewal = fixture.Message(RoomMessageKind.RenewEdit, entityId);
            IReadOnlyList<RoomWireMessage> renewed = fixture.Coordinator.HandleRemote(renewal);
            Require(renewed.Count == 1 && renewed[0].accepted && renewed[0].leaseAction == RoomMessageKind.RenewEdit &&
                renewed[0].sourceClientId == RemoteClient && renewed[0].commandId == renewal.commandId,
                "Lease renewal acknowledgement must retain its action, owner and request correlation.");
            RoomWireMessage release = fixture.Message(RoomMessageKind.ReleaseEdit, entityId);
            IReadOnlyList<RoomWireMessage> released = fixture.Coordinator.HandleRemote(release);
            Require(released.Count == 1 && released[0].accepted && released[0].leaseAction == RoomMessageKind.ReleaseEdit &&
                released[0].sourceClientId == RemoteClient && released[0].commandId == release.commandId,
                "Lease release acknowledgement must retain its action, owner and request correlation.");
            RoomWireMessage heartbeat = fixture.Message(RoomMessageKind.Heartbeat, entityId);
            IReadOnlyList<RoomWireMessage> replied = fixture.Coordinator.HandleRemote(heartbeat);
            Require(replied.Count == 1 && replied[0].kind == RoomMessageKind.Heartbeat && replied[0].accepted &&
                replied[0].commandId == heartbeat.commandId && replied[0].documentEpoch == fixture.Authority.Snapshot().documentEpoch,
                "Heartbeat acknowledgement must use current host context and preserve request correlation.");
        }

        private static void NotificationIsolationAndReentryGuard()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            int observedEntities = -1;
            fixture.Coordinator.HostNotification += message =>
            {
                message.snapshot.entities.Clear();
                fixture.Coordinator.Disconnect(RemoteClient);
            };
            fixture.Coordinator.HostNotification += message => observedEntities = message.snapshot.entities.Count;
            string entityId = "notification-cube-" + NewId();
            RoomWireMessage create = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            create.command = fixture.CreateCommand(entityId, create.commandId);
            IReadOnlyList<RoomWireMessage> result = fixture.Coordinator.HandleRemote(create);
            Require(result.Count == 2 && result[0].accepted && result[1].snapshot.entities.Count == 1 && observedEntities == 1,
                "A subscriber's mutable snapshot must not alter later subscribers or outgoing state.");
            Require(!string.IsNullOrEmpty(fixture.Coordinator.LastNotificationError),
                "A reentrant subscriber failure should be isolated and reported.");
            RoomWireMessage heartbeat = fixture.Message(RoomMessageKind.Heartbeat, entityId);
            RequireNoError(fixture.Coordinator.HandleRemote(heartbeat), "A rejected notification reentry cannot disconnect the room.");
        }

        private static void RenewCannotReviveAnOldPendingPreview()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))), "Remote acquire failed.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 1f)), "Preview setup failed.");
            fixture.Clock.Now = 4.0;
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.RenewEdit, entityId))), "Lease renewal failed.");
            fixture.Clock.Now = 8.0;
            Require(fixture.Coordinator.DrainPreviews().Count == 0, "An eight-second-old pending preview must be discarded even when its lease was renewed.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 2f)), "A fresh preview under the renewed lease should still work.");
            IReadOnlyList<RoomWireMessage> fresh = fixture.Coordinator.DrainPreviews();
            Require(fresh.Count == 1 && fresh[0].transform.positionMeters.x == 2f && fixture.Authority.Snapshot().revision == 1,
                "Discarding stale previews cannot block new previews or mutate formal state.");
        }

        private static void InitialJoinLearnsHostSessionFromWelcome()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            RoomWireMessage initialHello = fixture.Hello();
            initialHello.sessionId = null;
            initialHello.documentEpoch = null;
            RoomJoinResult joined = fixture.Coordinator.TryJoin(initialHello);
            Require(joined.Accepted && joined.Welcome.sessionId == SessionId &&
                joined.Welcome.documentEpoch == fixture.Authority.Snapshot().documentEpoch,
                "A first-time IP/port client must learn session and epoch from the Welcome snapshot rather than enter an unknown session ID.");
            RoomWireMessage missingContext = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            missingContext.sessionId = null;
            RequireRejected(fixture.Coordinator.HandleRemote(missingContext), "Only the initial Hello may omit the host session.");
            RoomWireMessage ready = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            ready.sessionId = joined.Welcome.sessionId;
            ready.documentEpoch = joined.Welcome.documentEpoch;
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(ready)), "The learned Welcome context must authorize subsequent valid requests.");
        }

        private static void WelcomeContainsDeepClonedFullSnapshot()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            SpaceDocument before = fixture.Authority.Snapshot();
            RoomJoinResult join = fixture.Coordinator.TryJoin(fixture.Hello());
            Require(join.Accepted && join.Welcome != null && join.Welcome.kind == RoomMessageKind.Welcome,
                "A valid join must return a Welcome message.");
            Require(join.Welcome.snapshot != null && join.Welcome.snapshot.revision == before.revision,
                "Welcome must carry the current full snapshot revision.");
            Require(join.Welcome.snapshot.entities != null && join.Welcome.snapshot.entities.Count == 1 &&
                join.Welcome.snapshot.entities[0].entityId == entityId,
                "Welcome must include all entities in the current document.");
            Require(join.Welcome.snapshot.documentEpoch == before.documentEpoch &&
                join.Welcome.documentEpoch == before.documentEpoch && join.Welcome.sessionId == SessionId,
                "Welcome must identify the current session and document epoch.");

            join.Welcome.snapshot.entities[0].transform.positionMeters = new PositionMeters(5f, 0f, 5f);
            join.Welcome.snapshot.entities.Clear();
            join.Welcome.snapshot.documentEpoch = NewId();
            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.entities.Count == 1 && after.entities[0].transform.positionMeters.x == 0f &&
                after.entities[0].transform.positionMeters.z == 0f && after.documentEpoch == before.documentEpoch,
                "Mutating the Welcome snapshot must not mutate authoritative state.");
        }

        private static void LeaseUsesJoinedRemoteIdentity()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");

            RoomWireMessage spoofedAcquire = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            spoofedAcquire.clientId = HostClient;
            RequireRejected(fixture.Coordinator.HandleRemote(spoofedAcquire), "A remote cannot acquire a lease as the host.");

            LeaseResult initialHostAcquire = fixture.Authority.AcquireEdit(SessionId,
                fixture.Authority.Snapshot().documentEpoch, HostClient, entityId);
            Require(initialHostAcquire.Granted, "Host lease setup failed.");
            RoomWireMessage competingAcquire = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            IReadOnlyList<RoomWireMessage> competition = fixture.Coordinator.HandleRemote(competingAcquire);
            Require(competition.Count == 1 && !competition[0].accepted &&
                competition[0].leaseAction == RoomMessageKind.AcquireEdit &&
                competition[0].leaseOwnerClientId == HostClient &&
                fixture.Authority.TryGetLeaseOwner(entityId, out string leaseOwner) && leaseOwner == HostClient,
                "A denied competing acquire must expose the actual current owner without changing that lease.");
            RoomWireMessage competitionClone = competition[0].Clone();
            Require(competitionClone.leaseOwnerClientId == HostClient && competitionClone.leaseAction == RoomMessageKind.AcquireEdit,
                "A lease denial clone must preserve its owner and request action for UI consumers.");
            Require(fixture.Authority.ReleaseEdit(SessionId, fixture.Authority.Snapshot().documentEpoch, HostClient, entityId).Granted,
                "Host lease teardown failed.");

            List<RoomWireMessage> remoteAcquire = Copy(fixture.Coordinator.HandleRemote(
                fixture.Message(RoomMessageKind.AcquireEdit, entityId)));
            Require(IsAcceptedLease(remoteAcquire), "The joined remote identity should be allowed to acquire the object lease.");
            LeaseResult hostAcquire = fixture.Authority.AcquireEdit(SessionId,
                fixture.Authority.Snapshot().documentEpoch, HostClient, entityId);
            Require(!hostAcquire.Granted, "The accepted lease must be owned by the joined VR client, not a caller-supplied identity.");

            RoomWireMessage spoofedRenew = fixture.Message(RoomMessageKind.RenewEdit, entityId);
            spoofedRenew.clientId = HostClient;
            RequireRejected(fixture.Coordinator.HandleRemote(spoofedRenew), "A remote cannot renew a lease as the host.");
            RoomWireMessage spoofedRelease = fixture.Message(RoomMessageKind.ReleaseEdit, entityId);
            spoofedRelease.clientId = HostClient;
            RequireRejected(fixture.Coordinator.HandleRemote(spoofedRelease), "A remote cannot release a lease as the host.");
            Require(!fixture.Authority.AcquireEdit(SessionId, fixture.Authority.Snapshot().documentEpoch, HostClient, entityId).Granted,
                "Spoofed lease operations must preserve the real remote's lease.");
        }

        private static void RejectsWrongContextForEveryKind()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            RoomMessageKind[] kinds = (RoomMessageKind[])Enum.GetValues(typeof(RoomMessageKind));
            foreach (RoomMessageKind kind in kinds)
            {
                RoomWireMessage wrongSession = fixture.Message(kind, entityId);
                wrongSession.sessionId = NewId();
                RequireRejected(fixture.Coordinator.HandleRemote(wrongSession), "Wrong session was accepted for " + kind + ".");

                RoomWireMessage wrongEpoch = fixture.Message(kind, entityId);
                wrongEpoch.documentEpoch = NewId();
                RequireRejected(fixture.Coordinator.HandleRemote(wrongEpoch), "Wrong epoch was accepted for " + kind + ".");

                RoomWireMessage wrongProtocol = fixture.Message(kind, entityId);
                wrongProtocol.protocolVersion = 2;
                RequireRejected(fixture.Coordinator.HandleRemote(wrongProtocol), "Wrong protocol was accepted for " + kind + ".");

                RoomWireMessage wrongIdentity = fixture.Message(kind, entityId);
                wrongIdentity.clientId = "unjoined-client";
                RequireRejected(fixture.Coordinator.HandleRemote(wrongIdentity), "Wrong remote identity was accepted for " + kind + ".");
            }

            RoomWireMessage unknownKind = fixture.Message((RoomMessageKind)999, entityId);
            RequireRejected(fixture.Coordinator.HandleRemote(unknownKind), "An unknown message kind must be rejected.");

            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.revision == 1 && after.entities.Count == 1,
                "Wrong-context messages of every kind must leave the formal document unchanged.");
        }

        private static void RejectsOuterInnerCommandConflicts()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            string entityId = "remote-create-" + NewId();
            RoomWireMessage outer = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            outer.commandId = "remote-command-" + NewId();
            outer.command = fixture.CreateCommand(entityId, outer.commandId);

            EditCommand mismatch = outer.command.Clone();
            mismatch.sessionId = NewId();
            AssertCommandConflictRejected(fixture, outer, mismatch, "session");

            mismatch = outer.command.Clone();
            mismatch.protocolVersion = 2;
            AssertCommandConflictRejected(fixture, outer, mismatch, "protocol");

            mismatch = outer.command.Clone();
            mismatch.documentEpoch = NewId();
            AssertCommandConflictRejected(fixture, outer, mismatch, "epoch");

            mismatch = outer.command.Clone();
            mismatch.clientId = "vr-client-2";
            AssertCommandConflictRejected(fixture, outer, mismatch, "client identity");

            mismatch = outer.command.Clone();
            mismatch.commandId = NewId();
            AssertCommandConflictRejected(fixture, outer, mismatch, "command ID");

            mismatch = outer.command.Clone();
            mismatch.entityId = "different-entity-" + NewId();
            AssertCommandConflictRejected(fixture, outer, mismatch, "entity ID");

            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.revision == 0 && after.entities.Count == 0,
                "Conflicting outer and inner command context must not create an object.");
        }

        private static void CreateAcknowledgesAndBroadcastsState()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            string entityId = "remote-create-" + NewId();
            RoomWireMessage request = fixture.Message(RoomMessageKind.CommitCommand, entityId);
            request.commandId = "remote-command-" + NewId();
            request.command = fixture.CreateCommand(entityId, request.commandId);

            List<RoomWireMessage> responses = Copy(fixture.Coordinator.HandleRemote(request));
            Require(responses.Count == 2 && responses[0].kind == RoomMessageKind.CommandResult &&
                responses[1].kind == RoomMessageKind.StateChanged,
                "A new accepted create must return its acknowledgement followed by StateChanged.");
            Require(responses[0].accepted && responses[0].commandResult != null &&
                responses[0].commandResult.accepted && responses[0].commandResult.revision == 1,
                "The create acknowledgement must report acceptance at revision one.");
            Require(responses[1].snapshot != null && responses[1].snapshot.revision == 1 &&
                responses[1].snapshot.entities.Count == 1 && responses[1].snapshot.entities[0].entityId == entityId,
                "StateChanged must carry the new full authoritative snapshot.");
        }

        private static void ReplayOnlyAcknowledgesWithoutReplacingNewerState()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            string firstEntityId = "remote-create-" + NewId();
            RoomWireMessage first = fixture.Message(RoomMessageKind.CommitCommand, firstEntityId);
            first.commandId = "remote-command-" + NewId();
            first.command = fixture.CreateCommand(firstEntityId, first.commandId);
            List<RoomWireMessage> firstResponses = Copy(fixture.Coordinator.HandleRemote(first));
            Require(firstResponses.Count == 2 && firstResponses[0].commandResult != null &&
                firstResponses[0].commandResult.revision == 1, "Initial create setup failed.");

            string secondEntityId = "remote-create-" + NewId();
            RoomWireMessage second = fixture.Message(RoomMessageKind.CommitCommand, secondEntityId);
            second.commandId = "remote-command-" + NewId();
            second.command = fixture.CreateCommand(secondEntityId, second.commandId);
            second.command.transform.positionMeters = new PositionMeters(1.25f, 0f, 0f);
            List<RoomWireMessage> secondResponses = Copy(fixture.Coordinator.HandleRemote(second));
            Require(secondResponses.Count == 2 && secondResponses[0].commandResult != null &&
                secondResponses[0].commandResult.revision == 2, "Second create setup failed.");

            List<RoomWireMessage> replayResponses = Copy(fixture.Coordinator.HandleRemote(first.Clone()));
            Require(replayResponses.Count == 1 && replayResponses[0].kind == RoomMessageKind.CommandResult,
                "A duplicate command must return only its acknowledgement, with no rebroadcast.");
            Require(replayResponses[0].commandResult != null && replayResponses[0].commandResult.accepted &&
                replayResponses[0].commandResult.isReplay && replayResponses[0].commandResult.revision == 1,
                "A replay acknowledgement must identify the original revision and replay status.");
            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.revision == 2 && after.entities.Count == 2,
                "A replay of an older revision must not overwrite or roll back current state.");
        }

        private static void RejectsPreviewWithoutLease()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            RoomWireMessage preview = fixture.Message(RoomMessageKind.PreviewTransform, entityId);
            preview.transform = Pose(1f, 0f, 1f);
            List<RoomWireMessage> responses = Copy(fixture.Coordinator.HandleRemote(preview));
            RequireRejected(responses, "A transform preview without an edit lease must be rejected.");
            Require(fixture.Coordinator.DrainPreviews().Count == 0,
                "A rejected preview must not be queued for publication.");
            Require(fixture.Authority.Snapshot().revision == 1,
                "A preview must not change formal document revision.");

            RoomWireMessage missingEntity = fixture.Message(RoomMessageKind.PreviewTransform, null);
            missingEntity.transform = Pose(1f, 0f, 1f);
            RequireRejected(fixture.Coordinator.HandleRemote(missingEntity), "A preview with a missing entity ID must be rejected without throwing.");
            RoomWireMessage unknownEntity = fixture.Message(RoomMessageKind.PreviewTransform, "missing-entity");
            unknownEntity.transform = Pose(1f, 0f, 1f);
            RequireRejected(fixture.Coordinator.HandleRemote(unknownEntity), "A preview for a nonexistent entity must be rejected without throwing.");
        }

        private static void CoalescesPreviewsAtTenHertzWithoutDocumentChanges()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))),
                "Preview setup lease failed.");
            SpaceDocument before = fixture.Authority.Snapshot();

            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 1f)), "First preview was rejected.");
            List<RoomWireMessage> firstDrain = Copy(fixture.Coordinator.DrainPreviews());
            Require(firstDrain.Count == 1 && firstDrain[0].kind == RoomMessageKind.PreviewTransform,
                "The first available preview should drain immediately.");

            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 2f)), "Second preview was rejected.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 3f)), "Latest preview was rejected.");
            fixture.Clock.Now = 0.099;
            Require(fixture.Coordinator.DrainPreviews().Count == 0,
                "Preview drains must be limited to at most ten per second.");
            fixture.Clock.Now = 0.1;
            List<RoomWireMessage> latestDrain = Copy(fixture.Coordinator.DrainPreviews());
            Require(latestDrain.Count == 1 && latestDrain[0].transform != null &&
                latestDrain[0].transform.positionMeters.x == 3f,
                "The next drain must contain only the latest preview for the object.");

            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.revision == before.revision && after.entities[0].transform.positionMeters.x ==
                before.entities[0].transform.positionMeters.x,
                "Preview traffic must not mutate the document or its revision.");
        }

        private static void DoesNotDrainExpiredOrReleasedLeasePreviews()
        {
            Fixture expiredFixture = new Fixture();
            string expiredEntityId = expiredFixture.AddCube();
            Require(expiredFixture.Coordinator.TryJoin(expiredFixture.Hello()).Accepted, "Expired preview join setup failed.");
            Require(IsAcceptedLease(expiredFixture.Coordinator.HandleRemote(
                expiredFixture.Message(RoomMessageKind.AcquireEdit, expiredEntityId))), "Expired preview lease setup failed.");
            RequireNoError(expiredFixture.Coordinator.HandleRemote(expiredFixture.Preview(expiredEntityId, 1f)),
                "Expired preview queue setup failed.");
            expiredFixture.Clock.Now = 5.01;
            Require(expiredFixture.Coordinator.DrainPreviews().Count == 0,
                "A preview queued under an expired lease must not drain.");

            Fixture releasedFixture = new Fixture();
            string releasedEntityId = releasedFixture.AddCube();
            Require(releasedFixture.Coordinator.TryJoin(releasedFixture.Hello()).Accepted, "Released preview join setup failed.");
            Require(IsAcceptedLease(releasedFixture.Coordinator.HandleRemote(
                releasedFixture.Message(RoomMessageKind.AcquireEdit, releasedEntityId))), "Released preview lease setup failed.");
            RequireNoError(releasedFixture.Coordinator.HandleRemote(releasedFixture.Preview(releasedEntityId, 1f)),
                "Released preview queue setup failed.");
            RoomWireMessage release = releasedFixture.Message(RoomMessageKind.ReleaseEdit, releasedEntityId);
            Require(IsAcceptedLease(releasedFixture.Coordinator.HandleRemote(release)), "Lease release setup failed.");
            Require(releasedFixture.Coordinator.DrainPreviews().Count == 0,
                "A preview queued before lease release must not drain afterward.");
        }

        private static void VisitorPoseRequiresFiniteFreshCurrentContext()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            fixture.Clock.Now = 1.0;
            RoomWireMessage validPose = fixture.Message(RoomMessageKind.VisitorPose, null);
            validPose.positionMeters = new PositionMeters(1.25f, 0f, -2.5f);
            RequireNoError(fixture.Coordinator.HandleRemote(validPose), "A finite visitor pose should be accepted.");
            Require(fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out PositionMeters freshPosition) &&
                freshPosition.x == 1.25f && freshPosition.y == 0f && freshPosition.z == -2.5f,
                "A fresh visitor pose must be returned from monotonic receive time.");

            PositionMeters[] invalidPositions =
            {
                new PositionMeters(float.NaN, 0f, 0f),
                new PositionMeters(float.PositiveInfinity, 0f, 0f),
                new PositionMeters(0f, float.NegativeInfinity, 0f),
                new PositionMeters(0f, 0f, float.NaN)
            };
            foreach (PositionMeters invalidPosition in invalidPositions)
            {
                RoomWireMessage invalidPose = fixture.Message(RoomMessageKind.VisitorPose, null);
                invalidPose.positionMeters = invalidPosition;
                RequireRejected(fixture.Coordinator.HandleRemote(invalidPose), "A non-finite visitor pose coordinate must be rejected.");
            }
            Require(fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out PositionMeters preservedPosition) &&
                preservedPosition.x == 1.25f,
                "Rejecting an invalid pose must not replace the last valid pose.");

            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(-1.0, out _),
                "A negative maximum age must be rejected.");
            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(double.NaN, out _),
                "A non-finite maximum age must be rejected.");
            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(double.PositiveInfinity, out _),
                "An infinite maximum age must be rejected.");
            fixture.Clock.Now = 2.01;
            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out _),
                "A pose older than the requested freshness window must be unavailable.");

            fixture.Clock.Now = 3.0;
            validPose = fixture.Message(RoomMessageKind.VisitorPose, null);
            validPose.positionMeters = new PositionMeters(2f, 0f, 2f);
            RequireNoError(fixture.Coordinator.HandleRemote(validPose), "Second finite visitor pose should be accepted.");
            RoomWireMessage staleEpochPose = fixture.Message(RoomMessageKind.VisitorPose, null);
            staleEpochPose.documentEpoch = NewId();
            staleEpochPose.positionMeters = new PositionMeters(4f, 0f, 4f);
            RequireRejected(fixture.Coordinator.HandleRemote(staleEpochPose), "A visitor pose from another epoch must be rejected.");
            Require(fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out PositionMeters currentPosition) &&
                currentPosition.x == 2f && currentPosition.z == 2f,
                "A stale-epoch pose must not replace the current visitor position.");

            fixture.Coordinator.Disconnect(RemoteClient);
            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out _),
                "Disconnect must clear the visitor pose.");
        }

        private static void ReplaceClearsTransientStateAndReturnsSnapshot()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            string oldEpoch = fixture.Authority.Snapshot().documentEpoch;
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))),
                "Replace lease setup failed.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 2f)), "Replace preview setup failed.");
            RoomWireMessage pose = fixture.Message(RoomMessageKind.VisitorPose, null);
            pose.positionMeters = new PositionMeters(1f, 0f, 1f);
            RequireNoError(fixture.Coordinator.HandleRemote(pose), "Replace visitor pose setup failed.");

            SpaceDocument replacement = fixture.Replacement(entityId);
            RoomWireMessage replaced = fixture.Coordinator.ReplaceDocument(replacement);
            Require(replaced != null && replaced.kind == RoomMessageKind.WorkReplaced && replaced.accepted,
                "A valid replacement must return an accepted WorkReplaced message.");
            Require(replaced.snapshot != null && replaced.snapshot.revision == 0 &&
                replaced.snapshot.entities.Count == 1 && replaced.snapshot.entities[0].entityId == entityId &&
                replaced.snapshot.entities[0].transform.positionMeters.x == -1f,
                "WorkReplaced must carry the complete new snapshot.");
            Require(replaced.documentEpoch == replaced.snapshot.documentEpoch && replaced.documentEpoch != oldEpoch,
                "A valid replacement must establish and publish a new document epoch.");
            Require(fixture.Coordinator.DrainPreviews().Count == 0,
                "Replacing the document must clear queued previews.");
            Require(!fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out _),
                "Replacing the document must clear visitor pose data.");

            LeaseResult hostLease = fixture.Authority.AcquireEdit(SessionId, replaced.documentEpoch, HostClient, entityId);
            Require(hostLease.Granted, "Replacing the document must clear previous edit leases.");
            RoomWireMessage remoteAcquire = fixture.Message(RoomMessageKind.AcquireEdit, entityId);
            remoteAcquire.documentEpoch = replaced.documentEpoch;
            RequireRejected(fixture.Coordinator.HandleRemote(remoteAcquire),
                "The host's new-epoch lease must not be confused with the remote's old lease.");

            replacement.entities[0].transform.positionMeters = new PositionMeters(5f, 0f, 5f);
            replaced.snapshot.entities[0].transform.positionMeters = new PositionMeters(4f, 0f, 4f);
            Require(fixture.Authority.Snapshot().entities[0].transform.positionMeters.x == -1f,
                "Replacement inputs and returned snapshots must not expose mutable authority references.");
            fixture.Coordinator.Disconnect(RemoteClient);
            RoomJoinResult rejoin = fixture.Coordinator.TryJoin(fixture.Hello());
            Require(rejoin.Accepted && rejoin.Welcome != null && rejoin.Welcome.snapshot != null &&
                rejoin.Welcome.documentEpoch == replaced.documentEpoch &&
                rejoin.Welcome.snapshot.documentEpoch == replaced.documentEpoch && rejoin.Welcome.snapshot.revision == 0,
                "A reconnect after replacement must receive the new current epoch and full snapshot.");
        }

        private static void InvalidReplacePreservesStateAndReconnectUsesCurrentEpoch()
        {
            Fixture fixture = new Fixture();
            string entityId = fixture.AddCube();
            Require(fixture.Coordinator.TryJoin(fixture.Hello()).Accepted, "Remote join setup failed.");
            SpaceDocument before = fixture.Authority.Snapshot();
            Require(IsAcceptedLease(fixture.Coordinator.HandleRemote(fixture.Message(RoomMessageKind.AcquireEdit, entityId))),
                "Invalid replace lease setup failed.");
            RequireNoError(fixture.Coordinator.HandleRemote(fixture.Preview(entityId, 2f)), "Invalid replace preview setup failed.");
            RoomWireMessage pose = fixture.Message(RoomMessageKind.VisitorPose, null);
            pose.positionMeters = new PositionMeters(1f, 0f, 1f);
            RequireNoError(fixture.Coordinator.HandleRemote(pose), "Invalid replace visitor pose setup failed.");

            SpaceDocument invalidReplacement = fixture.Replacement(entityId);
            invalidReplacement.entities[0].transform.uniformScale = 99f;
            RoomWireMessage result = null;
            try
            {
                result = fixture.Coordinator.ReplaceDocument(invalidReplacement);
            }
            catch (ArgumentException)
            {
            }

            if (result != null)
            {
                Require(result.kind == RoomMessageKind.Error || !result.accepted,
                    "An invalid replacement response must report rejection.");
            }

            SpaceDocument after = fixture.Authority.Snapshot();
            Require(after.documentEpoch == before.documentEpoch && after.revision == before.revision &&
                after.entities.Count == before.entities.Count && after.entities[0].entityId == before.entities[0].entityId,
                "An invalid replacement must preserve formal state and epoch.");
            Require(fixture.Coordinator.DrainPreviews().Count == 1,
                "An invalid replacement must preserve queued previews.");
            Require(fixture.Coordinator.TryGetFreshVisitorPosition(1.0, out PositionMeters currentPosition) &&
                currentPosition.x == 1f,
                "An invalid replacement must preserve visitor pose data.");
            LeaseResult competingLease = fixture.Authority.AcquireEdit(SessionId, before.documentEpoch, HostClient, entityId);
            Require(!competingLease.Granted, "An invalid replacement must preserve existing leases.");

            fixture.Coordinator.Disconnect(RemoteClient);
            RoomJoinResult rejoin = fixture.Coordinator.TryJoin(fixture.Hello());
            Require(rejoin.Accepted && rejoin.Welcome != null && rejoin.Welcome.snapshot != null &&
                rejoin.Welcome.documentEpoch == before.documentEpoch && rejoin.Welcome.snapshot.documentEpoch == before.documentEpoch &&
                rejoin.Welcome.snapshot.revision == before.revision,
                "A reconnect after rejected replacement must receive the current epoch and full snapshot.");
        }

        private static void AssertCommandConflictRejected(Fixture fixture, RoomWireMessage outer, EditCommand mismatch, string field)
        {
            RoomWireMessage request = outer.Clone();
            request.command = mismatch;
            RequireRejected(fixture.Coordinator.HandleRemote(request), "An outer and inner " + field + " conflict must be rejected.");
        }

        private static bool IsAcceptedLease(IReadOnlyList<RoomWireMessage> responses)
        {
            if (responses == null)
            {
                return false;
            }

            foreach (RoomWireMessage response in responses)
            {
                if (response != null && response.kind == RoomMessageKind.LeaseResult && response.accepted)
                {
                    return true;
                }
            }

            return false;
        }

        private static void RequireRejected(IReadOnlyList<RoomWireMessage> responses, string failure)
        {
            Require(responses != null && responses.Count > 0, failure + " No rejection response was returned.");
            bool foundRejectedOperation = false;
            foreach (RoomWireMessage response in responses)
            {
                if (response != null && response.kind == RoomMessageKind.LeaseResult && response.accepted &&
                    response.leaseAction == RoomMessageKind.ReleaseEdit)
                    continue;
                bool acceptedCommand = response != null && response.commandResult != null && response.commandResult.accepted;
                Require(response != null && !response.accepted && !acceptedCommand, failure);
                Require(!string.IsNullOrWhiteSpace(response.reason) ||
                    (response.commandResult != null && !string.IsNullOrWhiteSpace(response.commandResult.reason)),
                    failure + " A rejection must provide a reason.");
                if (response.commandResult != null && !response.commandResult.accepted) foundRejectedOperation = true;
            }
            Require(foundRejectedOperation || responses[0].kind != RoomMessageKind.CommandResult,
                failure + " A released lease cannot replace the command denial.");
        }

        private static void RequireNoError(IReadOnlyList<RoomWireMessage> responses, string failure)
        {
            if (responses == null)
            {
                return;
            }

            foreach (RoomWireMessage response in responses)
            {
                Require(response == null || response.kind != RoomMessageKind.Error,
                    failure + (response == null ? string.Empty : " " + response.reason));
                Require(response == null || response.accepted || response.kind != RoomMessageKind.LeaseResult,
                    failure + (response == null ? string.Empty : " " + response.reason));
            }
        }

        private static List<RoomWireMessage> Copy(IReadOnlyList<RoomWireMessage> messages)
        {
            List<RoomWireMessage> copy = new List<RoomWireMessage>();
            if (messages != null)
            {
                foreach (RoomWireMessage message in messages)
                {
                    copy.Add(message);
                }
            }

            return copy;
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

        private sealed class MonotonicFakeClock : IMonotonicClock
        {
            public double Now;
            public double Seconds => Now;
        }

        private sealed class ChallengeFixture
        {
            public readonly SpaceAuthority Authority;
            public readonly RoomProtocolCoordinator Coordinator;
            public int Evaluations { get; private set; }

            public ChallengeFixture(Func<string, int, bool> isSupportedTemplate = null)
            {
                AssetCatalog catalog = EditorAssetLibrary.Catalog;
                MonotonicFakeClock clock = new MonotonicFakeClock();
                Authority = new SpaceAuthority(catalog, new SpaceRules(-6f, 6f, -6f, 6f, 60, catalog), clock, SessionId);
                Authority.ReplaceDocument(JiangnanCourtyardTemplate.CreateReference(true));
                Coordinator = new RoomProtocolCoordinator(Authority, catalog, clock, ApplicationVersion, (document, observation) =>
                {
                    Evaluations++;
                    return ThroughWindowChallengeEvaluator.Evaluate(JiangnanCourtyardTemplate.CreateChallengeConfig(document),
                        observation.positionMeters, observation.yawDegrees, observation.pitchUpDegrees,
                        JiangnanCourtyardTemplate.CreateOcclusionProxies(document));
                }, isSupportedTemplate);
            }

            public void Join()
            {
                RoomWireMessage hello = Request();
                hello.kind = RoomMessageKind.Hello;
                Require(Coordinator.TryJoin(hello).Accepted, "The garden task fixture could not join.");
            }

            public RoomWireMessage Request(string client = RemoteClient)
            {
                SpaceDocument snapshot = Authority.Snapshot();
                return new RoomWireMessage
                {
                    kind = RoomMessageKind.ChallengeRequest, applicationVersion = ApplicationVersion, catalogVersion = EditorAssetLibrary.Version,
                    sessionId = SessionId, documentEpoch = snapshot.documentEpoch, templateId = snapshot.templateId,
                    templateVersion = snapshot.templateVersion, revision = snapshot.revision, commandId = NewId(), clientId = client,
                    challengeObservation = new RoomChallengeObservation { positionMeters = new PositionMeters(0f, 1.6f, 0f) }
                };
            }
        }

        private sealed class Fixture
        {
            public readonly MonotonicFakeClock Clock = new MonotonicFakeClock();
            public readonly AssetCatalog Catalog;
            public readonly SpaceAuthority Authority;
            public readonly RoomProtocolCoordinator Coordinator;

            public Fixture()
            {
                Catalog = new AssetCatalog(CatalogVersion,
                    new[] { new AssetDefinition(CubeAsset, 0.5f, 0.5f, 0.5f, 2f) });
                SpaceRules rules = new SpaceRules(-6f, 6f, -6f, 6f, 60, Catalog);
                Authority = new SpaceAuthority(Catalog, rules, Clock, SessionId);
                Coordinator = new RoomProtocolCoordinator(Authority, Catalog, Clock, ApplicationVersion);
            }

            public RoomWireMessage Hello(string clientId = RemoteClient)
            {
                SpaceDocument snapshot = Authority.Snapshot();
                return new RoomWireMessage
                {
                    protocolVersion = 1,
                    kind = RoomMessageKind.Hello,
                    applicationVersion = ApplicationVersion,
                    catalogVersion = CatalogVersion,
                    sessionId = SessionId,
                    documentEpoch = snapshot.documentEpoch,
                    clientId = clientId,
                    templateId = snapshot.templateId,
                    templateVersion = snapshot.templateVersion
                };
            }

            public RoomWireMessage Message(RoomMessageKind kind, string entityId)
            {
                SpaceDocument snapshot = Authority.Snapshot();
                return new RoomWireMessage
                {
                    protocolVersion = 1,
                    kind = kind,
                    applicationVersion = ApplicationVersion,
                    catalogVersion = CatalogVersion,
                    sessionId = SessionId,
                    documentEpoch = snapshot.documentEpoch,
                    clientId = RemoteClient,
                    commandId = "command-" + NewId(),
                    entityId = entityId,
                    templateId = snapshot.templateId,
                    templateVersion = snapshot.templateVersion,
                    positionMeters = new PositionMeters(0f, 0f, 0f),
                    transform = Pose(0f, 0f, 0f)
                };
            }

            public RoomWireMessage Preview(string entityId, float horizontal)
            {
                RoomWireMessage preview = Message(RoomMessageKind.PreviewTransform, entityId);
                preview.transform = Pose(horizontal, 0f, 1f);
                return preview;
            }

            public EditCommand CreateCommand(string entityId, string commandId)
            {
                return new EditCommand
                {
                    protocolVersion = 1,
                    sessionId = SessionId,
                    documentEpoch = Authority.Snapshot().documentEpoch,
                    clientId = RemoteClient,
                    commandId = commandId,
                    type = EditCommandType.Create,
                    entityId = entityId,
                    assetId = CubeAsset,
                    expectedEntityVersion = 0,
                    transform = Pose(0f, 0f, 0f)
                };
            }

            public string AddCube()
            {
                string entityId = "host-cube-" + NewId();
                EditCommand create = new EditCommand
                {
                    sessionId = SessionId,
                    documentEpoch = Authority.Snapshot().documentEpoch,
                    clientId = HostClient,
                    commandId = "host-command-" + NewId(),
                    type = EditCommandType.Create,
                    entityId = entityId,
                    assetId = CubeAsset,
                    expectedEntityVersion = 0,
                    transform = Pose(0f, 0f, 0f)
                };
                Require(Authority.Apply(create).accepted, "Host setup create failed.");
                return entityId;
            }

            public SpaceDocument Replacement(string entityId)
            {
                return new SpaceDocument
                {
                    schemaVersion = 1,
                    documentId = "replacement-document-" + NewId(),
                    templateId = Authority.Snapshot().templateId,
                    templateVersion = Authority.Snapshot().templateVersion,
                    environmentPreset = "neutral",
                    entities = new List<SceneEntity>
                    {
                        new SceneEntity
                        {
                            entityId = entityId,
                            assetId = CubeAsset,
                            entityVersion = 1,
                            transform = Pose(-1f, 0f, -1f)
                        }
                    }
                };
            }
        }
    }
}
