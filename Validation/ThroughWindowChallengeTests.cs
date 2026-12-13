using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class ThroughWindowChallengeTests
    {
        private static readonly PositionMeters Observer = new PositionMeters(0f, 1.6f, 0f);

        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            PositiveLayoutPassesWithSampleExplanation();
            passed.Add("ThroughWindowChallenge: clear reference layout reports visible tower sample count");
            WrongViewOrObservationZoneDoesNotPass();
            passed.Add("ThroughWindowChallenge: observation region and viewing direction are enforced");
            NarrowOpeningProvidesFramingExplanation();
            passed.Add("ThroughWindowChallenge: insufficient aperture visibility returns a geometry hint");
            NarrowVerticalViewProvidesFramingExplanation();
            passed.Add("ThroughWindowChallenge: target samples outside the observer view are excluded");
            BlockerNamesTheMainOccluder();
            passed.Add("ThroughWindowChallenge: blocked reference layout identifies its main occluder");
            ApertureHostDoesNotOccludeItsOwnOpening();
            passed.Add("ThroughWindowChallenge: aperture host is excluded from its own line-of-sight test");
            EllipticalCornersAndPolygonBoundaryMatchTheOpening();
            passed.Add("ThroughWindowChallenge: ellipse corners and the 32-edge inner contour reject blocked rays");
            WallThicknessRejectsObliqueAndPartialCrossings();
            passed.Add("ThroughWindowChallenge: both wall faces must be crossed inside the opening");
            ApertureRotationTranslationAndScalePreserveRayResults();
            passed.Add("ThroughWindowChallenge: transformed elliptical openings preserve local geometric decisions");
            InvalidOpeningProfilesAreRejected();
            passed.Add("ThroughWindowChallenge: invalid shape thickness and contour inputs are rejected");
            ResultBecomesHistoricalAndCanReset();
            passed.Add("ThroughWindowChallenge: layout edits mark old results historical and reset clears state");
            ObserverMovementMarksResultHistorical();
            passed.Add("ThroughWindowChallenge: observer position and view changes mark prior results historical");
            ReceivedEvaluationRetainsExactContextAndToleratesTrackingNoise();
            passed.Add("ThroughWindowChallenge: a received result keeps its exact pose revision and epoch while ignoring small tracking jitter");
            return passed;
        }

        private static void PositiveLayoutPassesWithSampleExplanation()
        {
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(
                CreateReferenceChallengeConfig(), Observer, 0f, 0f, null);
            Require(result.Kind == ThroughWindowResultKind.Visible && result.VisibleSampleCount == 9 && result.TotalSampleCount == 9,
                "The clear reference layout must show all tower sample points through the aperture.");
            Require(result.Explanation.Contains("9/9") && result.Explanation.Contains("not an aesthetic score"),
                "Positive feedback must explain its sample count and its non-aesthetic meaning.");
        }

        private static void WrongViewOrObservationZoneDoesNotPass()
        {
            ThroughWindowChallengeConfig config = CreateReferenceChallengeConfig();
            ThroughWindowEvaluation outside = ThroughWindowChallengeEvaluator.Evaluate(config, new PositionMeters(7f, 1.6f, 0f), 0f, 0f, null);
            Require(outside.Kind == ThroughWindowResultKind.OutsideObservationZone && outside.Explanation.Contains(config.ObservationRegionId),
                "An observer outside the configured region must get a clear move-to-region instruction.");
            ThroughWindowEvaluation facingAway = ThroughWindowChallengeEvaluator.Evaluate(config, Observer, 180f, 0f, null);
            Require(facingAway.Kind == ThroughWindowResultKind.NotVisibleThroughOpening && facingAway.VisibleSampleCount == 0,
                "Tower samples behind the observer must not count as visible through the opening.");
            ThroughWindowEvaluation lookingDown = ThroughWindowChallengeEvaluator.Evaluate(config, Observer, 0f, -45f, null);
            Require(lookingDown.Kind == ThroughWindowResultKind.NotVisibleThroughOpening && lookingDown.VisibleSampleCount == 0,
                "Tower samples outside the tracked observer's actual pitch direction must not count as visible.");
        }

        private static void NarrowOpeningProvidesFramingExplanation()
        {
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(
                CreateReferenceChallengeConfig(0.05f), Observer, 0f, 0f, null);
            Require(result.Kind == ThroughWindowResultKind.NotVisibleThroughOpening && result.VisibleSampleCount < 7,
                "A narrow opening that exposes too few target samples must not pass the task.");
            Require(result.Explanation.Contains("widen or recenter") || result.Explanation.Contains("currently passes"),
                "Insufficient opening visibility must explain the framing problem.");
        }

        private static void BlockerNamesTheMainOccluder()
        {
            OcclusionBox blocker = new OcclusionBox("rock-occluder-01", new PositionMeters(0f, 1.8f, 5f),
                0f, 1.1f, 1.8f, 0.4f);
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(
                CreateReferenceChallengeConfig(), Observer, 0f,
                0f, new[] { blocker });
            Require(result.Kind == ThroughWindowResultKind.Occluded && result.VisibleSampleCount == 0 &&
                result.MainOccluderEntityId == blocker.EntityId, "The blocked layout must identify the major blocking object.");
            Require(result.Explanation.Contains(blocker.EntityId), "Blocked feedback must name the object the learner can move.");
        }

        private static void NarrowVerticalViewProvidesFramingExplanation()
        {
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(
                CreateReferenceChallengeConfig(0.75f, 30f, 2f), Observer, 0f, 0f, null);
            Require(result.Kind == ThroughWindowResultKind.NotVisibleThroughOpening && result.VisibleSampleCount < 7,
                "Tower samples outside the observer's vertical field of view must not be counted toward success.");
        }

        private static void ApertureHostDoesNotOccludeItsOwnOpening()
        {
            ThroughWindowChallengeConfig config = CreateReferenceChallengeConfig();
            OcclusionBox hostProxy = new OcclusionBox("window-wall", new PositionMeters(0f, 1.8f, 3f),
                0f, 2f, 1.5f, 0.2f);
            ThroughWindowChallengeConfig hostedAperture = CreateReferenceChallengeConfig(0.75f, 30f, 25f, hostProxy.EntityId);
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(hostedAperture, Observer, 0f, 0f,
                new[] { hostProxy });
            Require(result.Kind == ThroughWindowResultKind.Visible && result.VisibleSampleCount == 9,
                "The opaque wall's designated aperture proxy must not fill its own opening.");
            Require(config.TargetSamples.Count == hostedAperture.TargetSamples.Count, "The host proxy must not alter the task target samples.");
        }

        private static void ResultBecomesHistoricalAndCanReset()
        {
            ThroughWindowChallengeState state = new ThroughWindowChallengeState();
            ThroughWindowEvaluation first = state.Evaluate(CreateReferenceChallengeConfig(), Observer,
                0f, 0f, null, "epoch-a", 12);
            Require(first.Kind == ThroughWindowResultKind.Visible && state.ResultEpoch == "epoch-a" && state.ResultRevision == 12 &&
                state.ResultObserverMeters.x == Observer.x && state.ResultObserverMeters.y == Observer.y &&
                state.ResultObserverMeters.z == Observer.z && state.ResultObserverYawDegrees == 0f &&
                state.ResultObserverPitchUpDegrees == 0f && !state.IsHistorical,
                "A new check must bind its result to the current document revision and observer pose.");
            state.OnDocumentChanged("epoch-a", 13);
            Require(state.IsHistorical, "A later layout revision must mark the old result historical.");
            ThroughWindowEvaluation second = state.Evaluate(CreateReferenceChallengeConfig(), Observer,
                0f, 0f, null, "epoch-a", 0);
            Require(second.Kind == ThroughWindowResultKind.Visible, "A new epoch check must establish a fresh challenge result.");
            state.OnDocumentChanged("epoch-b", 0);
            Require(state.IsHistorical && state.ResultEpoch == "epoch-a",
                "A new document epoch must invalidate a previous challenge result even when its revision number matches.");
            state.Reset();
            Require(state.CurrentResult == null && state.ResultRevision == -1 && state.ResultEpoch == null &&
                state.ResultObserverMeters.x == 0f && state.ResultObserverMeters.y == 0f && state.ResultObserverMeters.z == 0f &&
                state.ResultObserverYawDegrees == 0f && state.ResultObserverPitchUpDegrees == 0f && !state.IsHistorical,
                "Reset must clear the task result and its revision association.");
        }

        private static void EllipticalCornersAndPolygonBoundaryMatchTheOpening()
        {
            WindowAperture ellipse = new WindowAperture("ellipse", new PositionMeters(0f, 1.6f, 3f),
                0f, 1f, 0.6f, 2.6f, "wall", WindowApertureShape.Ellipse);
            WindowAperture rectangle = new WindowAperture("rectangle", ellipse.CenterMeters, 0f, 1f, 0.6f, 2.6f);
            PositionMeters cornerObserver = new PositionMeters(0.8f, 2.4f, 0f);
            PositionMeters cornerTarget = new PositionMeters(0.8f, 2.4f, 6f);
            Require(EvaluateSingle(rectangle, cornerObserver, cornerTarget).Kind == ThroughWindowResultKind.Visible &&
                EvaluateSingle(ellipse, cornerObserver, cornerTarget).VisibleSampleCount == 0,
                "A ray through an ellipse's bounding-box corner must hit masonry, while an unchanged rectangular opening stays open.");
            Require(EvaluateSingle(ellipse, new PositionMeters(1f, 1.6f, 0f), new PositionMeters(1f, 1.6f, 6f)).VisibleSampleCount == 1 &&
                EvaluateSingle(ellipse, new PositionMeters(1.001f, 1.6f, 0f), new PositionMeters(1.001f, 1.6f, 6f)).VisibleSampleCount == 0,
                "An inner-contour cardinal vertex is allowed but a point beyond the true width is rejected.");
            float angle = (float)(Math.PI / 32d);
            PositionMeters polygonOutside = new PositionMeters((float)Math.Cos(angle) * 0.997f,
                1.6f + (float)Math.Sin(angle) * 0.997f, 0f);
            PositionMeters polygonInside = new PositionMeters((float)Math.Cos(angle) * 0.994f,
                1.6f + (float)Math.Sin(angle) * 0.994f, 0f);
            Require(EvaluateSingle(ellipse, polygonOutside, new PositionMeters(polygonOutside.x, polygonOutside.y, 6f)).VisibleSampleCount == 0 &&
                EvaluateSingle(ellipse, polygonInside, new PositionMeters(polygonInside.x, polygonInside.y, 6f)).VisibleSampleCount == 1,
                "A smooth-ellipse point outside the 32-edge mesh opening must not be falsely counted as visible.");
        }

        private static void WallThicknessRejectsObliqueAndPartialCrossings()
        {
            WindowAperture thin = new WindowAperture("thin", new PositionMeters(0f, 1.6f, 3f),
                0f, 1f, 0.6f, 2.6f, "wall", WindowApertureShape.Ellipse);
            WindowAperture thick = new WindowAperture("thick", thin.CenterMeters,
                0f, 1f, 0.6f, 2.6f, "wall", WindowApertureShape.Ellipse, 2f);
            PositionMeters observer = new PositionMeters(4f, 1.6f, 0f);
            PositionMeters target = new PositionMeters(-4f, 1.6f, 6f);
            Require(EvaluateSingle(thin, observer, target).VisibleSampleCount == 1 &&
                EvaluateSingle(thick, observer, target).VisibleSampleCount == 0,
                "An oblique ray clear at the center plane must be rejected when it hits the thick wall's reveal.");
            Require(EvaluateSingle(thick, new PositionMeters(0f, 1.6f, 0f), new PositionMeters(0f, 1.6f, 6f)).VisibleSampleCount == 1 &&
                EvaluateSingle(thick, new PositionMeters(0f, 1.6f, 6f), new PositionMeters(0f, 1.6f, 0f), 180f).VisibleSampleCount == 1,
                "A centered ray must pass the opening in either travel direction.");
            Require(EvaluateSingle(thick, new PositionMeters(0f, 1.6f, 2.5f), new PositionMeters(0f, 1.6f, 6f)).VisibleSampleCount == 0 &&
                EvaluateSingle(thick, new PositionMeters(0f, 1.6f, 0f), new PositionMeters(0f, 1.6f, 3.5f)).VisibleSampleCount == 0,
                "A ray starting or ending between the wall faces cannot prove a complete view through the opening.");
        }

        private static void ApertureRotationTranslationAndScalePreserveRayResults()
        {
            WindowAperture transformed = new WindowAperture("transformed", new PositionMeters(2f, 2.3f, -1f),
                67f, 0.9f, 1.4f, 3.2f, "wall", WindowApertureShape.Ellipse, 0.45f * 0.9f);
            GardenSpaceMapper mapper = new GardenSpaceMapper(new GardenViewFrame(transformed.CenterMeters, 67f, 0.9f));
            PositionMeters observer = mapper.GardenToWorld(new PositionMeters(0.3f, 0.2f, -3f));
            PositionMeters target = mapper.GardenToWorld(new PositionMeters(0.3f, 0.2f, 3f));
            Require(EvaluateSingle(transformed, observer, target, 67f).VisibleSampleCount == 1,
                "Rotation, translation and positive uniform scale must preserve an inside-opening ray.");
            observer = mapper.GardenToWorld(new PositionMeters(0.8f, 0.8f, -3f));
            target = mapper.GardenToWorld(new PositionMeters(0.8f, 0.8f, 3f));
            Require(EvaluateSingle(transformed, observer, target, 67f).VisibleSampleCount == 0,
                "Rotation, translation and scale must not reopen an ellipse corner.");
        }

        private static void InvalidOpeningProfilesAreRejected()
        {
            RequireOpeningRejected(() => new WindowAperture("bad", Observer, 0f, 1f, 0f, 2f,
                null, WindowApertureShape.Ellipse, -0.1f));
            RequireOpeningRejected(() => new WindowAperture("bad", Observer, 0f, 1f, 0f, 2f,
                null, WindowApertureShape.Ellipse, float.NaN));
            RequireOpeningRejected(() => new WindowAperture("bad", Observer, 0f, 1f, 0f, 2f,
                null, (WindowApertureShape)99));
            RequireOpeningRejected(() => new WindowAperture("bad", Observer, 0f, 1f, 0f, 2f,
                null, WindowApertureShape.Ellipse, 0.1f, 7));
            RequireOpeningRejected(() => new WindowAperture("bad", Observer, 0f, 1f, 0f, 2f,
                null, WindowApertureShape.Ellipse, 0.1f, 129));
        }

        private static void RequireOpeningRejected(Func<WindowAperture> create)
        {
            try { create(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("An invalid opening profile was accepted.");
        }

        private static ThroughWindowEvaluation EvaluateSingle(WindowAperture aperture, PositionMeters observer,
            PositionMeters target, float yawDegrees = 0f)
        {
            ThroughWindowChallengeConfig config = new ThroughWindowChallengeConfig("single-ray",
                new GardenBounds(new PositionMeters(-20f, -20f, -20f), new PositionMeters(20f, 20f, 20f)),
                aperture, new[] { target }, 1, 89f, 89f);
            return ThroughWindowChallengeEvaluator.Evaluate(config, observer, yawDegrees, 0f, null);
        }

        private static void ObserverMovementMarksResultHistorical()
        {
            ThroughWindowChallengeState state = new ThroughWindowChallengeState();
            PositionMeters observer = Observer;
            state.Evaluate(CreateReferenceChallengeConfig(), observer, 359f, 0f, null, "epoch-observer", 8);
            state.OnObserverChanged(observer, -1f, 0f);
            Require(!state.IsHistorical,
                "Equivalent yaw values across the wraparound must leave the task observation current.");
            state.OnObserverChanged(observer, 5f, 0f);
            Require(state.IsHistorical,
                "Turning the observer after a result must mark that result historical.");

            state.Evaluate(CreateReferenceChallengeConfig(), observer, 0f, 0f, null, "epoch-observer", 8);
            state.OnObserverChanged(new PositionMeters(0.1f, observer.y, observer.z), 0f, 0f);
            Require(state.IsHistorical,
                "Moving the observer after a result must mark that result historical.");

            state.Evaluate(CreateReferenceChallengeConfig(), observer, 0f, 0f, null, "epoch-observer", 8);
            state.OnObserverChanged(observer, 0f, 1f);
            Require(state.IsHistorical,
                "Changing observer pitch after a result must mark that result historical.");
        }

        private static void ReceivedEvaluationRetainsExactContextAndToleratesTrackingNoise()
        {
            ThroughWindowEvaluation evaluation = ThroughWindowChallengeEvaluator.Evaluate(CreateReferenceChallengeConfig(), Observer, 0f, 0f, null);
            ThroughWindowChallengeState state = new ThroughWindowChallengeState();
            state.RecordEvaluation(evaluation, Observer, 359.9f, 0.1f, "authority-epoch", 123);
            state.OnObserverChanged(new PositionMeters(0.008f, Observer.y + 0.005f, 0f), 0.15f, 0.15f);
            Require(state.CurrentResult == evaluation && state.ResultEpoch == "authority-epoch" && state.ResultRevision == 123 &&
                state.ResultObserverMeters.x == Observer.x && state.ResultObserverMeters.y == Observer.y &&
                state.ResultObserverYawDegrees == 359.9f && state.ResultObserverPitchUpDegrees == 0.1f && !state.IsHistorical,
                "Small tracking jitter must not erase the exact submitted pose or make a received result immediately unusable.");
            state.OnObserverChanged(new PositionMeters(0.021f, Observer.y, 0f), 359.9f, 0.1f);
            state.OnObserverChanged(Observer, 359.9f, 0.1f);
            Require(state.IsHistorical, "Returning to a prior pose must not revive an invalidated challenge result.");
            state.RecordEvaluation(evaluation, Observer, 0f, 0f, "authority-epoch", 123);
            state.MarkHistorical();
            Require(state.IsHistorical && state.CurrentResult == evaluation, "Disconnect or leaving the view must preserve a past result without displaying it as current.");
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static ThroughWindowChallengeConfig CreateReferenceChallengeConfig(float apertureHalfWidthMeters = 0.75f,
            float verticalHalfFieldOfViewDegrees = 25f, string apertureHostEntityId = null)
        {
            return CreateReferenceChallengeConfig(apertureHalfWidthMeters, 30f, verticalHalfFieldOfViewDegrees,
                apertureHostEntityId);
        }

        private static ThroughWindowChallengeConfig CreateReferenceChallengeConfig(float apertureHalfWidthMeters,
            float horizontalHalfFieldOfViewDegrees, float verticalHalfFieldOfViewDegrees, string apertureHostEntityId = null)
        {
            List<PositionMeters> towerSamples = new List<PositionMeters>();
            float[] horizontalOffsets = { -0.5f, 0f, 0.5f };
            float[] heights = { 1.2f, 1.8f, 2.4f };
            foreach (float height in heights)
                foreach (float horizontalOffset in horizontalOffsets)
                    towerSamples.Add(new PositionMeters(horizontalOffset, height, 8f));

            return new ThroughWindowChallengeConfig("test-observation-zone",
                new GardenBounds(new PositionMeters(-1.5f, 1f, -1f), new PositionMeters(1.5f, 1.9f, 1f)),
                new WindowAperture("test-opening", new PositionMeters(0f, 1.6f, 3f),
                    0f, apertureHalfWidthMeters, 1f, 2.7f, apertureHostEntityId), towerSamples, 7,
                horizontalHalfFieldOfViewDegrees, verticalHalfFieldOfViewDegrees);
        }
    }
}
