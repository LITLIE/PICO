using System;

namespace Jiangnan.Domain
{
    public enum GardenViewScale
    {
        Miniature,
        FullScale
    }

    public sealed class GardenViewFrame
    {
        public PositionMeters OriginMeters { get; }
        public float YawDegrees { get; }
        public float UniformScale { get; }

        public GardenViewFrame(PositionMeters originMeters, float yawDegrees, float uniformScale)
        {
            if (!AssetDefinition.IsFinite(originMeters.x) || !AssetDefinition.IsFinite(originMeters.y) ||
                !AssetDefinition.IsFinite(originMeters.z) || !AssetDefinition.IsFinite(yawDegrees) ||
                !AssetDefinition.IsFinite(uniformScale) || uniformScale <= 0f)
            {
                throw new ArgumentException("A garden view frame requires a finite origin, yaw and positive scale.");
            }

            OriginMeters = originMeters;
            YawDegrees = GardenSpaceMapper.NormalizeYaw(yawDegrees);
            UniformScale = uniformScale;
        }
    }

    public sealed class GardenSpaceMapper
    {
        public const float MiniatureScale = 1f / 15f;

        public GardenViewFrame Frame { get; }

        public GardenSpaceMapper(GardenViewFrame frame)
        {
            Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        }

        public static float ScaleFor(GardenViewScale scale)
        {
            if (scale == GardenViewScale.Miniature) return MiniatureScale;
            if (scale == GardenViewScale.FullScale) return 1f;
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        public PositionMeters GardenToWorld(PositionMeters gardenPositionMeters)
        {
            RequireFinite(gardenPositionMeters);
            Rotate(gardenPositionMeters.x * Frame.UniformScale, gardenPositionMeters.z * Frame.UniformScale,
                Frame.YawDegrees, out float rotatedX, out float rotatedZ);
            return new PositionMeters(
                Frame.OriginMeters.x + rotatedX,
                Frame.OriginMeters.y + gardenPositionMeters.y * Frame.UniformScale,
                Frame.OriginMeters.z + rotatedZ);
        }

        public PositionMeters WorldToGarden(PositionMeters worldPositionMeters)
        {
            RequireFinite(worldPositionMeters);
            float worldX = (worldPositionMeters.x - Frame.OriginMeters.x) / Frame.UniformScale;
            float worldZ = (worldPositionMeters.z - Frame.OriginMeters.z) / Frame.UniformScale;
            Rotate(worldX, worldZ, -Frame.YawDegrees, out float gardenX, out float gardenZ);
            return new PositionMeters(
                gardenX,
                (worldPositionMeters.y - Frame.OriginMeters.y) / Frame.UniformScale,
                gardenZ);
        }

        public float GardenYawToWorld(float gardenYawDegrees)
        {
            if (!AssetDefinition.IsFinite(gardenYawDegrees)) throw new ArgumentOutOfRangeException(nameof(gardenYawDegrees));
            return NormalizeYaw(Frame.YawDegrees + gardenYawDegrees);
        }

        public float WorldYawToGarden(float worldYawDegrees)
        {
            if (!AssetDefinition.IsFinite(worldYawDegrees)) throw new ArgumentOutOfRangeException(nameof(worldYawDegrees));
            return NormalizeYaw(worldYawDegrees - Frame.YawDegrees);
        }

        public static PositionMeters CalculateFullScaleOriginForTrackedHead(PositionMeters gardenAnchorMeters,
            float gardenAnchorYawDegrees, PositionMeters trackedHeadLocalMeters, float trackedHeadLocalYawDegrees,
            float worldOriginYawDegrees)
        {
            RequireFinite(gardenAnchorMeters);
            RequireFinite(trackedHeadLocalMeters);
            if (!AssetDefinition.IsFinite(gardenAnchorYawDegrees) || !AssetDefinition.IsFinite(trackedHeadLocalYawDegrees) ||
                !AssetDefinition.IsFinite(worldOriginYawDegrees))
            {
                throw new ArgumentOutOfRangeException(nameof(gardenAnchorYawDegrees));
            }

            GardenSpaceMapper worldMapper = new GardenSpaceMapper(
                new GardenViewFrame(new PositionMeters(0f, 0f, 0f), worldOriginYawDegrees, 1f));
            PositionMeters targetHeadWorld = worldMapper.GardenToWorld(gardenAnchorMeters);
            float rigYaw = NormalizeYaw(worldMapper.GardenYawToWorld(gardenAnchorYawDegrees) - trackedHeadLocalYawDegrees);
            Rotate(trackedHeadLocalMeters.x, trackedHeadLocalMeters.z, rigYaw, out float rotatedHeadX, out float rotatedHeadZ);
            return new PositionMeters(targetHeadWorld.x - rotatedHeadX,
                targetHeadWorld.y,
                targetHeadWorld.z - rotatedHeadZ);
        }

        public static float CalculateFullScaleRigYaw(float gardenAnchorYawDegrees, float trackedHeadLocalYawDegrees,
            float worldOriginYawDegrees)
        {
            if (!AssetDefinition.IsFinite(gardenAnchorYawDegrees) || !AssetDefinition.IsFinite(trackedHeadLocalYawDegrees) ||
                !AssetDefinition.IsFinite(worldOriginYawDegrees))
            {
                throw new ArgumentOutOfRangeException(nameof(gardenAnchorYawDegrees));
            }

            return NormalizeYaw(worldOriginYawDegrees + gardenAnchorYawDegrees - trackedHeadLocalYawDegrees);
        }

        public static float NormalizeYaw(float yawDegrees)
        {
            float normalized = yawDegrees % 360f;
            if (normalized < 0f) normalized += 360f;
            if (normalized >= 360f) normalized = 0f;
            return normalized;
        }

        private static void RequireFinite(PositionMeters position)
        {
            if (!AssetDefinition.IsFinite(position.x) || !AssetDefinition.IsFinite(position.y) || !AssetDefinition.IsFinite(position.z))
                throw new ArgumentOutOfRangeException(nameof(position));
        }

        private static void Rotate(float x, float z, float yawDegrees, out float rotatedX, out float rotatedZ)
        {
            double radians = yawDegrees * (Math.PI / 180.0);
            double cosine = Math.Cos(radians);
            double sine = Math.Sin(radians);
            rotatedX = (float)(x * cosine + z * sine);
            rotatedZ = (float)(-x * sine + z * cosine);
        }
    }

    public enum GardenViewMode
    {
        Miniature,
        FullScale
    }

    public sealed class GardenViewTransitionState
    {
        public GardenViewMode Mode { get; private set; }
        public GardenViewFrame MiniatureFrame { get; }
        public GardenViewFrame FullScaleFrame { get; private set; }
        public GardenViewFrame ActiveFrame => Mode == GardenViewMode.Miniature ? MiniatureFrame : FullScaleFrame;
        public PositionMeters LastEntryAnchorMeters { get; private set; }

        public GardenViewTransitionState(GardenViewFrame miniatureFrame, SpaceDocument world = null)
        {
            MiniatureFrame = miniatureFrame ?? throw new ArgumentNullException(nameof(miniatureFrame));
            if (Math.Abs(MiniatureFrame.UniformScale - GardenSpaceMapper.MiniatureScale) > 1e-7f &&
                Math.Abs(MiniatureFrame.UniformScale - WorldMap.OverviewScale(world)) > 1e-7f)
                throw new ArgumentException("The miniature scale must match the current template or its local view.", nameof(miniatureFrame));
            Mode = GardenViewMode.Miniature;
        }

        public bool TryEnterFullScale(PositionMeters gardenAnchorMeters, float gardenAnchorYawDegrees,
            PositionMeters trackedHeadLocalMeters, float trackedHeadLocalYawDegrees, float worldOriginYawDegrees,
            out string error)
        {
            if (Mode != GardenViewMode.Miniature)
            {
                error = "Return to the miniature before entering full scale again.";
                return false;
            }

            PositionMeters rigOrigin = GardenSpaceMapper.CalculateFullScaleOriginForTrackedHead(gardenAnchorMeters,
                gardenAnchorYawDegrees, trackedHeadLocalMeters, trackedHeadLocalYawDegrees, worldOriginYawDegrees);
            float rigYaw = GardenSpaceMapper.CalculateFullScaleRigYaw(gardenAnchorYawDegrees,
                trackedHeadLocalYawDegrees, worldOriginYawDegrees);
            FullScaleFrame = new GardenViewFrame(rigOrigin, rigYaw, GardenSpaceMapper.ScaleFor(GardenViewScale.FullScale));
            LastEntryAnchorMeters = gardenAnchorMeters;
            Mode = GardenViewMode.FullScale;
            error = null;
            return true;
        }

        public bool TryReturnToMiniature(out GardenViewFrame restoredFrame, out string error)
        {
            if (Mode != GardenViewMode.FullScale)
            {
                restoredFrame = null;
                error = "The current view is already miniature.";
                return false;
            }

            Mode = GardenViewMode.Miniature;
            restoredFrame = MiniatureFrame;
            error = null;
            return true;
        }
    }
}
