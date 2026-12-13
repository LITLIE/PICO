using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public enum ThroughWindowResultKind
    {
        OutsideObservationZone,
        NotVisibleThroughOpening,
        Occluded,
        Visible
    }

    public sealed class GardenBounds
    {
        public PositionMeters Minimum { get; }
        public PositionMeters Maximum { get; }

        public GardenBounds(PositionMeters minimum, PositionMeters maximum)
        {
            if (!IsFinite(minimum) || !IsFinite(maximum) || minimum.x >= maximum.x || minimum.y >= maximum.y || minimum.z >= maximum.z)
                throw new ArgumentException("The observation bounds must be finite and ordered.");
            Minimum = minimum;
            Maximum = maximum;
        }

        public bool Contains(PositionMeters point)
        {
            return IsFinite(point) && point.x >= Minimum.x && point.x <= Maximum.x &&
                point.y >= Minimum.y && point.y <= Maximum.y && point.z >= Minimum.z && point.z <= Maximum.z;
        }

        private static bool IsFinite(PositionMeters point)
        {
            return AssetDefinition.IsFinite(point.x) && AssetDefinition.IsFinite(point.y) && AssetDefinition.IsFinite(point.z);
        }
    }

    public enum WindowApertureShape
    {
        Rectangle,
        Ellipse
    }

    public sealed class WindowAperture
    {
        public string ApertureId { get; }
        public PositionMeters CenterMeters { get; }
        public float YawDegrees { get; }
        public float HalfWidthMeters { get; }
        public float BottomMeters { get; }
        public float TopMeters { get; }
        public string HostEntityId { get; }
        public WindowApertureShape Shape { get; }
        public float ThicknessMeters { get; }
        public int ContourSegments { get; }

        public WindowAperture(string apertureId, PositionMeters centerMeters, float yawDegrees, float halfWidthMeters,
            float bottomMeters, float topMeters, string hostEntityId = null,
            WindowApertureShape shape = WindowApertureShape.Rectangle, float thicknessMeters = 0f, int contourSegments = 32)
        {
            if (string.IsNullOrWhiteSpace(apertureId) || !IsFinite(centerMeters) ||
                !AssetDefinition.IsFinite(yawDegrees) || !AssetDefinition.IsFinite(halfWidthMeters) || halfWidthMeters <= 0f ||
                !AssetDefinition.IsFinite(bottomMeters) || !AssetDefinition.IsFinite(topMeters) || bottomMeters >= topMeters ||
                !AssetDefinition.IsFinite(thicknessMeters) || thicknessMeters < 0f ||
                shape != WindowApertureShape.Rectangle && shape != WindowApertureShape.Ellipse ||
                contourSegments < 8 || contourSegments > 128)
            {
                throw new ArgumentException("The window aperture requires a stable ID and finite opening geometry.");
            }

            ApertureId = apertureId;
            CenterMeters = centerMeters;
            YawDegrees = GardenSpaceMapper.NormalizeYaw(yawDegrees);
            HalfWidthMeters = halfWidthMeters;
            BottomMeters = bottomMeters;
            TopMeters = topMeters;
            HostEntityId = hostEntityId;
            Shape = shape;
            ThicknessMeters = thicknessMeters;
            ContourSegments = contourSegments;
        }

        private static bool IsFinite(PositionMeters point)
        {
            return AssetDefinition.IsFinite(point.x) && AssetDefinition.IsFinite(point.y) && AssetDefinition.IsFinite(point.z);
        }
    }

    public sealed class OcclusionBox
    {
        public string EntityId { get; }
        public PositionMeters CenterMeters { get; }
        public float YawDegrees { get; }
        public float HalfWidthMeters { get; }
        public float HalfHeightMeters { get; }
        public float HalfDepthMeters { get; }

        public OcclusionBox(string entityId, PositionMeters centerMeters, float yawDegrees, float halfWidthMeters,
            float halfHeightMeters, float halfDepthMeters)
        {
            if (string.IsNullOrWhiteSpace(entityId) || !IsFinite(centerMeters) ||
                !AssetDefinition.IsFinite(yawDegrees) || !AssetDefinition.IsFinite(halfWidthMeters) || halfWidthMeters <= 0f ||
                !AssetDefinition.IsFinite(halfHeightMeters) || halfHeightMeters <= 0f ||
                !AssetDefinition.IsFinite(halfDepthMeters) || halfDepthMeters <= 0f)
            {
                throw new ArgumentException("An occlusion proxy requires a stable entity ID and finite positive dimensions.");
            }

            EntityId = entityId;
            CenterMeters = centerMeters;
            YawDegrees = GardenSpaceMapper.NormalizeYaw(yawDegrees);
            HalfWidthMeters = halfWidthMeters;
            HalfHeightMeters = halfHeightMeters;
            HalfDepthMeters = halfDepthMeters;
        }

        private static bool IsFinite(PositionMeters point)
        {
            return AssetDefinition.IsFinite(point.x) && AssetDefinition.IsFinite(point.y) && AssetDefinition.IsFinite(point.z);
        }
    }

    public sealed class ThroughWindowChallengeConfig
    {
        public string ObservationRegionId { get; }
        public GardenBounds ObservationBounds { get; }
        public WindowAperture Aperture { get; }
        public IList<PositionMeters> TargetSamples { get; }
        public int MinimumVisibleSamples { get; }
        public float HorizontalHalfFieldOfViewDegrees { get; }
        public float VerticalHalfFieldOfViewDegrees { get; }

        public ThroughWindowChallengeConfig(string observationRegionId, GardenBounds observationBounds, WindowAperture aperture,
            IList<PositionMeters> targetSamples, int minimumVisibleSamples, float horizontalHalfFieldOfViewDegrees,
            float verticalHalfFieldOfViewDegrees = 25f)
        {
            if (string.IsNullOrWhiteSpace(observationRegionId) || observationBounds == null || aperture == null ||
                targetSamples == null || targetSamples.Count < 1 || minimumVisibleSamples < 1 || minimumVisibleSamples > targetSamples.Count ||
                !AssetDefinition.IsFinite(horizontalHalfFieldOfViewDegrees) || horizontalHalfFieldOfViewDegrees <= 0f ||
                horizontalHalfFieldOfViewDegrees >= 90f || !AssetDefinition.IsFinite(verticalHalfFieldOfViewDegrees) ||
                verticalHalfFieldOfViewDegrees <= 0f || verticalHalfFieldOfViewDegrees >= 90f)
            {
                throw new ArgumentException("A through-window task needs a valid observation region, opening, target samples, threshold and view field.");
            }
            foreach (PositionMeters sample in targetSamples)
            {
                if (!IsFinite(sample)) throw new ArgumentException("Tower sample positions must be finite.");
            }

            ObservationRegionId = observationRegionId;
            ObservationBounds = observationBounds;
            Aperture = aperture;
            TargetSamples = new List<PositionMeters>(targetSamples).AsReadOnly();
            MinimumVisibleSamples = minimumVisibleSamples;
            HorizontalHalfFieldOfViewDegrees = horizontalHalfFieldOfViewDegrees;
            VerticalHalfFieldOfViewDegrees = verticalHalfFieldOfViewDegrees;
        }

        private static bool IsFinite(PositionMeters point)
        {
            return AssetDefinition.IsFinite(point.x) && AssetDefinition.IsFinite(point.y) && AssetDefinition.IsFinite(point.z);
        }
    }

    public sealed class ThroughWindowEvaluation
    {
        public ThroughWindowResultKind Kind { get; }
        public int VisibleSampleCount { get; }
        public int TotalSampleCount { get; }
        public string MainOccluderEntityId { get; }
        public string Explanation { get; }

        internal ThroughWindowEvaluation(ThroughWindowResultKind kind, int visibleSampleCount, int totalSampleCount,
            string mainOccluderEntityId, string explanation)
        {
            Kind = kind;
            VisibleSampleCount = visibleSampleCount;
            TotalSampleCount = totalSampleCount;
            MainOccluderEntityId = mainOccluderEntityId;
            Explanation = explanation;
        }
    }

    public static class ThroughWindowChallengeEvaluator
    {
        private const double Epsilon = 1e-7;

        public static ThroughWindowEvaluation Evaluate(ThroughWindowChallengeConfig config, PositionMeters observerMeters,
            float observerYawDegrees, float observerPitchUpDegrees, IEnumerable<OcclusionBox> occluders)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (!IsFinite(observerMeters) || !AssetDefinition.IsFinite(observerYawDegrees) || !AssetDefinition.IsFinite(observerPitchUpDegrees))
                throw new ArgumentException("Observer pose must be finite.");
            if (!config.ObservationBounds.Contains(observerMeters))
                return Result(ThroughWindowResultKind.OutsideObservationZone, 0, config, null,
                    "Move into observation region " + config.ObservationRegionId + " before checking the composition.");

            int visibleCount = 0;
            int throughOpeningCount = 0;
            string mainOccluder = null;
            Dictionary<string, int> occluderCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (PositionMeters target in config.TargetSamples)
            {
                if (!InView(observerMeters, observerYawDegrees, observerPitchUpDegrees, target, config.HorizontalHalfFieldOfViewDegrees,
                    config.VerticalHalfFieldOfViewDegrees)) continue;
                if (!RayPassesOpening(observerMeters, target, config.Aperture, out _)) continue;
                throughOpeningCount++;
                string blocker = FindFirstOccluder(observerMeters, target, config.Aperture.HostEntityId, occluders);
                if (blocker == null) visibleCount++;
                else
                {
                    occluderCounts.TryGetValue(blocker, out int count);
                    occluderCounts[blocker] = count + 1;
                }
            }

            foreach (KeyValuePair<string, int> pair in occluderCounts)
            {
                if (mainOccluder == null || pair.Value > occluderCounts[mainOccluder]) mainOccluder = pair.Key;
            }

            if (visibleCount >= config.MinimumVisibleSamples)
            {
                return Result(ThroughWindowResultKind.Visible, visibleCount, config, mainOccluder,
                    "Visible tower samples through " + config.Aperture.ApertureId + ": " + visibleCount + "/" + config.TargetSamples.Count +
                    ". This is geometric guidance, not an aesthetic score.");
            }
            if (throughOpeningCount == 0)
            {
                return Result(ThroughWindowResultKind.NotVisibleThroughOpening, visibleCount, config, null,
                    "No tower sample currently passes through the configured opening and view field.");
            }
            if (mainOccluder != null)
            {
                return Result(ThroughWindowResultKind.Occluded, visibleCount, config, mainOccluder,
                    "Visible tower samples through opening: " + visibleCount + "/" + config.TargetSamples.Count +
                    "; main occluder: " + mainOccluder + ". Adjust the scene and check again.");
            }

            return Result(ThroughWindowResultKind.NotVisibleThroughOpening, visibleCount, config, null,
                "Visible tower samples through opening: " + visibleCount + "/" + config.TargetSamples.Count +
                "; widen or recenter the view through the opening.");
        }

        private static ThroughWindowEvaluation Result(ThroughWindowResultKind kind, int visible, ThroughWindowChallengeConfig config,
            string occluder, string explanation)
        {
            return new ThroughWindowEvaluation(kind, visible, config.TargetSamples.Count, occluder, explanation);
        }

        private static bool InView(PositionMeters observer, float yawDegrees, float pitchDegrees, PositionMeters target,
            float horizontalHalfFov, float verticalHalfFov)
        {
            double yaw = yawDegrees * (Math.PI / 180.0);
            double pitch = pitchDegrees * (Math.PI / 180.0);
            double cosineYaw = Math.Cos(yaw);
            double sineYaw = Math.Sin(yaw);
            double cosinePitch = Math.Cos(pitch);
            double sinePitch = Math.Sin(pitch);
            double directionX = target.x - observer.x;
            double directionY = target.y - observer.y;
            double directionZ = target.z - observer.z;
            double length = Math.Sqrt(directionX * directionX + directionY * directionY + directionZ * directionZ);
            if (length <= Epsilon) return false;
            directionX /= length;
            directionY /= length;
            directionZ /= length;

            double forwardX = sineYaw * cosinePitch;
            double forwardY = sinePitch;
            double forwardZ = cosineYaw * cosinePitch;
            double rightX = cosineYaw;
            double rightZ = -sineYaw;
            double upX = -sineYaw * sinePitch;
            double upY = cosinePitch;
            double upZ = -cosineYaw * sinePitch;
            double forwardDot = directionX * forwardX + directionY * forwardY + directionZ * forwardZ;
            double horizontalAngle = Math.Atan2(directionX * rightX + directionZ * rightZ, forwardDot) * (180.0 / Math.PI);
            double verticalAngle = Math.Atan2(directionX * upX + directionY * upY + directionZ * upZ, forwardDot) * (180.0 / Math.PI);
            return forwardDot > 0d && Math.Abs(horizontalAngle) <= horizontalHalfFov && Math.Abs(verticalAngle) <= verticalHalfFov;
        }

        private static bool RayPassesOpening(PositionMeters observer, PositionMeters target, WindowAperture aperture, out double rayT)
        {
            WorldToLocal(observer, aperture, out double observerX, out double observerY, out double observerZ);
            WorldToLocal(target, aperture, out double targetX, out double targetY, out double targetZ);
            double deltaZ = targetZ - observerZ;
            if (Math.Abs(deltaZ) <= Epsilon)
            {
                rayT = 0d;
                return false;
            }

            rayT = -observerZ / deltaZ;
            if (rayT <= Epsilon || rayT >= 1d - Epsilon) return false;
            double frontT = (-aperture.ThicknessMeters * 0.5d - observerZ) / deltaZ;
            double backT = (aperture.ThicknessMeters * 0.5d - observerZ) / deltaZ;
            if (frontT <= Epsilon || frontT >= 1d - Epsilon || backT <= Epsilon || backT >= 1d - Epsilon) return false;
            return PointInsideOpening(observerX + (targetX - observerX) * frontT,
                    observerY + (targetY - observerY) * frontT, aperture) &&
                PointInsideOpening(observerX + (targetX - observerX) * backT,
                    observerY + (targetY - observerY) * backT, aperture);
        }

        private static bool PointInsideOpening(double hitX, double hitY, WindowAperture aperture)
        {
            double localBottom = aperture.BottomMeters - aperture.CenterMeters.y;
            double localTop = aperture.TopMeters - aperture.CenterMeters.y;
            if (Math.Abs(hitX) > aperture.HalfWidthMeters + Epsilon || hitY < localBottom - Epsilon || hitY > localTop + Epsilon)
                return false;
            if (aperture.Shape == WindowApertureShape.Rectangle) return true;
            double normalizedX = hitX / aperture.HalfWidthMeters;
            double normalizedY = (hitY - (localBottom + localTop) * 0.5d) / ((localTop - localBottom) * 0.5d);
            double angularStep = Math.PI * 2d / aperture.ContourSegments;
            double edgeDistance = Math.Cos(Math.PI / aperture.ContourSegments);
            for (int index = 0; index < aperture.ContourSegments; index++)
            {
                double normalAngle = (index + 0.5d) * angularStep;
                if (normalizedX * Math.Cos(normalAngle) + normalizedY * Math.Sin(normalAngle) > edgeDistance + Epsilon)
                    return false;
            }
            return true;
        }

        private static string FindFirstOccluder(PositionMeters observer, PositionMeters target, string apertureHostEntityId,
            IEnumerable<OcclusionBox> occluders)
        {
            if (occluders == null) return null;
            string firstHit = null;
            double firstT = double.PositiveInfinity;
            foreach (OcclusionBox box in occluders)
            {
                if (box == null || box.EntityId == apertureHostEntityId ||
                    !RayIntersectsBox(observer, target, box, out double hitT) || hitT >= 1d - Epsilon) continue;
                if (hitT < firstT)
                {
                    firstT = hitT;
                    firstHit = box.EntityId;
                }
            }
            return firstHit;
        }

        private static bool RayIntersectsBox(PositionMeters observer, PositionMeters target, OcclusionBox box, out double hitT)
        {
            WorldToLocal(observer, box.CenterMeters, box.YawDegrees, out double startX, out double startY, out double startZ);
            WorldToLocal(target, box.CenterMeters, box.YawDegrees, out double endX, out double endY, out double endZ);
            double minimumT = 0d;
            double maximumT = 1d;
            if (!ClipAxis(startX, endX - startX, -box.HalfWidthMeters, box.HalfWidthMeters, ref minimumT, ref maximumT) ||
                !ClipAxis(startY, endY - startY, -box.HalfHeightMeters, box.HalfHeightMeters, ref minimumT, ref maximumT) ||
                !ClipAxis(startZ, endZ - startZ, -box.HalfDepthMeters, box.HalfDepthMeters, ref minimumT, ref maximumT))
            {
                hitT = 0d;
                return false;
            }
            hitT = minimumT;
            return maximumT >= 0d && minimumT <= 1d;
        }

        private static bool ClipAxis(double start, double delta, double minimum, double maximum, ref double minimumT, ref double maximumT)
        {
            if (Math.Abs(delta) <= Epsilon) return start >= minimum && start <= maximum;
            double first = (minimum - start) / delta;
            double second = (maximum - start) / delta;
            if (first > second)
            {
                double swap = first;
                first = second;
                second = swap;
            }
            minimumT = Math.Max(minimumT, first);
            maximumT = Math.Min(maximumT, second);
            return minimumT <= maximumT;
        }

        private static void WorldToLocal(PositionMeters point, WindowAperture aperture, out double localX, out double localY, out double localZ)
        {
            WorldToLocal(point, aperture.CenterMeters, aperture.YawDegrees, out localX, out localY, out localZ);
        }

        private static void WorldToLocal(PositionMeters point, PositionMeters center, float yawDegrees,
            out double localX, out double localY, out double localZ)
        {
            double x = point.x - center.x;
            double z = point.z - center.z;
            double radians = yawDegrees * (Math.PI / 180.0);
            double cosine = Math.Cos(radians);
            double sine = Math.Sin(radians);
            localX = x * cosine - z * sine;
            localY = point.y - center.y;
            localZ = x * sine + z * cosine;
        }

        private static bool IsFinite(PositionMeters point)
        {
            return AssetDefinition.IsFinite(point.x) && AssetDefinition.IsFinite(point.y) && AssetDefinition.IsFinite(point.z);
        }
    }

    public sealed class ThroughWindowChallengeState
    {
        private const float ObserverDistanceThresholdMeters = 0.02f;
        private const float ObserverAngleThresholdDegrees = 0.5f;

        public ThroughWindowEvaluation CurrentResult { get; private set; }
        public PositionMeters ResultObserverMeters { get; private set; }
        public float ResultObserverYawDegrees { get; private set; }
        public float ResultObserverPitchUpDegrees { get; private set; }
        public long ResultRevision { get; private set; } = -1;
        public string ResultEpoch { get; private set; }
        public bool IsHistorical { get; private set; }

        public ThroughWindowEvaluation Evaluate(ThroughWindowChallengeConfig config, PositionMeters observerMeters,
            float observerYawDegrees, float observerPitchUpDegrees, IEnumerable<OcclusionBox> occluders, string documentEpoch, long documentRevision)
        {
            ThroughWindowEvaluation result = ThroughWindowChallengeEvaluator.Evaluate(config, observerMeters, observerYawDegrees,
                observerPitchUpDegrees, occluders);
            return RecordEvaluation(result, observerMeters, observerYawDegrees, observerPitchUpDegrees, documentEpoch, documentRevision);
        }

        public ThroughWindowEvaluation RecordEvaluation(ThroughWindowEvaluation result, PositionMeters observerMeters,
            float observerYawDegrees, float observerPitchUpDegrees, string documentEpoch, long documentRevision)
        {
            if (string.IsNullOrWhiteSpace(documentEpoch) || documentEpoch.Length > 128 || documentRevision < 0)
                throw new ArgumentException("Challenge evaluation requires the current document epoch and revision.");
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!IsFinite(observerMeters) || !AssetDefinition.IsFinite(observerYawDegrees) || !AssetDefinition.IsFinite(observerPitchUpDegrees))
                throw new ArgumentException("Observer pose must be finite.");
            CurrentResult = result;
            ResultObserverMeters = observerMeters;
            ResultObserverYawDegrees = GardenSpaceMapper.NormalizeYaw(observerYawDegrees);
            ResultObserverPitchUpDegrees = observerPitchUpDegrees;
            ResultRevision = documentRevision;
            ResultEpoch = documentEpoch;
            IsHistorical = false;
            return CurrentResult;
        }

        public void OnDocumentChanged(string currentEpoch, long currentRevision)
        {
            if (string.IsNullOrWhiteSpace(currentEpoch) || currentRevision < 0)
                throw new ArgumentException("A current document epoch and revision are required.");
            if (currentEpoch != ResultEpoch || currentRevision != ResultRevision) MarkHistorical();
        }

        public void OnObserverChanged(PositionMeters currentObserverMeters, float currentYawDegrees, float currentPitchUpDegrees)
        {
            if (CurrentResult != null && !IsHistorical && HasMeaningfulObserverChange(ResultObserverMeters, ResultObserverYawDegrees,
                ResultObserverPitchUpDegrees, currentObserverMeters, currentYawDegrees, currentPitchUpDegrees)) MarkHistorical();
        }

        public static bool HasMeaningfulObserverChange(PositionMeters originalMeters, float originalYawDegrees, float originalPitchUpDegrees,
            PositionMeters currentObserverMeters, float currentYawDegrees, float currentPitchUpDegrees)
        {
            if (!IsFinite(originalMeters) || !AssetDefinition.IsFinite(originalYawDegrees) || !AssetDefinition.IsFinite(originalPitchUpDegrees) ||
                !IsFinite(currentObserverMeters) || !AssetDefinition.IsFinite(currentYawDegrees) ||
                !AssetDefinition.IsFinite(currentPitchUpDegrees))
                throw new ArgumentException("The current observer pose must contain finite values.");

            float currentYaw = GardenSpaceMapper.NormalizeYaw(currentYawDegrees);
            float yawDifference = Math.Abs(currentYaw - GardenSpaceMapper.NormalizeYaw(originalYawDegrees));
            yawDifference = Math.Min(yawDifference, 360f - yawDifference);
            float horizontalDelta = currentObserverMeters.x - originalMeters.x;
            float verticalDelta = currentObserverMeters.y - originalMeters.y;
            float depthDelta = currentObserverMeters.z - originalMeters.z;
            return horizontalDelta * horizontalDelta + verticalDelta * verticalDelta + depthDelta * depthDelta >
                ObserverDistanceThresholdMeters * ObserverDistanceThresholdMeters || yawDifference > ObserverAngleThresholdDegrees ||
                Math.Abs(currentPitchUpDegrees - originalPitchUpDegrees) > ObserverAngleThresholdDegrees;
        }

        public void MarkHistorical()
        {
            if (CurrentResult != null) IsHistorical = true;
        }

        public void Reset()
        {
            CurrentResult = null;
            ResultObserverMeters = default(PositionMeters);
            ResultObserverYawDegrees = 0f;
            ResultObserverPitchUpDegrees = 0f;
            ResultRevision = -1;
            ResultEpoch = null;
            IsHistorical = false;
        }

        private static bool IsFinite(PositionMeters position)
        {
            return AssetDefinition.IsFinite(position.x) && AssetDefinition.IsFinite(position.y) &&
                AssetDefinition.IsFinite(position.z);
        }
    }
}
