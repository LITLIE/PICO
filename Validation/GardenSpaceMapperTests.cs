using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class GardenSpaceMapperTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            RoundTripPreservesGardenMetersAcrossViewScales();
            passed.Add("GardenSpaceMapper: miniature/full-scale round trips preserve meter coordinates and height");
            HeadAnchorMappingPreservesTrackedHeadOffsetAndHeight();
            passed.Add("GardenSpaceMapper: full-scale head anchoring preserves local tracked height and heading");
            RepeatedViewTransitionsRestoreMiniatureFrameWithoutDrift();
            passed.Add("GardenSpaceMapper: repeated miniature/full-scale transitions restore the same frame");
            InvalidFramesAndCoordinatesAreRejected();
            passed.Add("GardenSpaceMapper: non-finite frames and view coordinates are rejected");
            return passed;
        }

        private static void RoundTripPreservesGardenMetersAcrossViewScales()
        {
            PositionMeters[] gardenPositions =
            {
                new PositionMeters(0f, 0f, 0f),
                new PositionMeters(5.75f, 0.15f, -5.75f),
                new PositionMeters(-4.25f, 2.8f, 3.5f)
            };
            GardenViewScale[] scales = { GardenViewScale.Miniature, GardenViewScale.FullScale };
            float[] frameYaws = { 0f, 37.5f, 270f };

            for (int scaleIndex = 0; scaleIndex < scales.Length; scaleIndex++)
            {
                float uniformScale = GardenSpaceMapper.ScaleFor(scales[scaleIndex]);
                if (scales[scaleIndex] == GardenViewScale.Miniature && Math.Abs(uniformScale - 1f / 15f) > 1e-8f)
                    throw new InvalidOperationException("The miniature view must use a 1:15 root scale.");

                for (int yawIndex = 0; yawIndex < frameYaws.Length; yawIndex++)
                {
                    GardenSpaceMapper mapper = new GardenSpaceMapper(new GardenViewFrame(
                        new PositionMeters(2.5f, 1.1f, -3.25f), frameYaws[yawIndex], uniformScale));
                    for (int pointIndex = 0; pointIndex < gardenPositions.Length; pointIndex++)
                    {
                        PositionMeters expected = gardenPositions[pointIndex];
                        for (int roundTrip = 0; roundTrip < 10; roundTrip++)
                        {
                            PositionMeters world = mapper.GardenToWorld(expected);
                            expected = mapper.WorldToGarden(world);
                        }

                        RequireNear(expected.x, gardenPositions[pointIndex].x, 0.0001f, "Garden X drifted during scale/yaw round trips.");
                        RequireNear(expected.y, gardenPositions[pointIndex].y, 0.0001f, "Garden height changed during view round trips.");
                        RequireNear(expected.z, gardenPositions[pointIndex].z, 0.0001f, "Garden Z drifted during scale/yaw round trips.");
                    }
                }
            }
        }

        private static void HeadAnchorMappingPreservesTrackedHeadOffsetAndHeight()
        {
            PositionMeters gardenAnchor = new PositionMeters(1.25f, 0f, -2.75f);
            PositionMeters trackedHeadLocal = new PositionMeters(0.18f, 1.32f, -0.11f);
            float originYaw = 28f;
            float gardenYaw = 72f;
            float headLocalYaw = 13f;
            PositionMeters rigOrigin = GardenSpaceMapper.CalculateFullScaleOriginForTrackedHead(
                gardenAnchor, gardenYaw, trackedHeadLocal, headLocalYaw, originYaw);
            float rigYaw = GardenSpaceMapper.CalculateFullScaleRigYaw(gardenYaw, headLocalYaw, originYaw);
            GardenSpaceMapper worldMapper = new GardenSpaceMapper(new GardenViewFrame(rigOrigin, rigYaw, 1f));
            PositionMeters actualHeadWorld = worldMapper.GardenToWorld(trackedHeadLocal);
            GardenSpaceMapper gardenFrame = new GardenSpaceMapper(
                new GardenViewFrame(new PositionMeters(0f, 0f, 0f), originYaw, 1f));
            PositionMeters expectedHeadWorld = gardenFrame.GardenToWorld(gardenAnchor);

            RequireNear(actualHeadWorld.x, expectedHeadWorld.x, 0.0001f, "The tracked head horizontal X must arrive at the selected garden anchor.");
            RequireNear(actualHeadWorld.y, trackedHeadLocal.y, 0.0001f, "The rig must preserve natural tracked head height without imposing an eye height.");
            RequireNear(actualHeadWorld.z, expectedHeadWorld.z, 0.0001f, "The tracked head horizontal Z must arrive at the selected garden anchor.");
            RequireNear(worldMapper.GardenYawToWorld(headLocalYaw), gardenFrame.GardenYawToWorld(gardenYaw), 0.0001f,
                "The tracked head heading must align with the selected full-scale garden heading.");
        }

        private static void InvalidFramesAndCoordinatesAreRejected()
        {
            RequireThrows(() => new GardenViewFrame(new PositionMeters(0f, 0f, 0f), 0f, 0f),
                "A zero-scale view root must be rejected.");
            GardenSpaceMapper mapper = new GardenSpaceMapper(new GardenViewFrame(new PositionMeters(0f, 0f, 0f), 0f, 1f));
            RequireThrows(() => mapper.GardenToWorld(new PositionMeters(float.NaN, 0f, 0f)),
                "A non-finite garden coordinate must be rejected.");
            RequireThrows(() => GardenSpaceMapper.ScaleFor((GardenViewScale)99),
                "Unknown view scale modes must be rejected.");
        }

        private static void RepeatedViewTransitionsRestoreMiniatureFrameWithoutDrift()
        {
            GardenViewFrame miniatureFrame = new GardenViewFrame(new PositionMeters(0.5f, 0.8f, -1.25f), 35f,
                GardenSpaceMapper.ScaleFor(GardenViewScale.Miniature));
            GardenViewTransitionState transition = new GardenViewTransitionState(miniatureFrame);
            for (int roundTrip = 0; roundTrip < 10; roundTrip++)
            {
                Require(transition.Mode == GardenViewMode.Miniature && ReferenceEquals(transition.ActiveFrame, miniatureFrame),
                    "Every return must restore the original miniature frame without accumulated offsets.");
                bool entered = transition.TryEnterFullScale(new PositionMeters(1.5f, 0f, -2f), 90f,
                    new PositionMeters(-0.12f, 1.27f, 0.21f), 8f, 35f, out string enterError);
                Require(entered && enterError == null && transition.Mode == GardenViewMode.FullScale,
                    "A miniature-to-full-scale transition must produce a valid full-scale frame.");
                RequireNear(transition.ActiveFrame.UniformScale, 1f, 1e-7f, "Full-scale mode must preserve normal world tracking scale.");
                Require(!transition.TryEnterFullScale(new PositionMeters(0f, 0f, 0f), 0f, new PositionMeters(0f, 1.2f, 0f), 0f, 0f, out _),
                    "The state machine must not enter full scale twice without returning.");
                Require(transition.TryReturnToMiniature(out GardenViewFrame restored, out string returnError) && returnError == null &&
                    ReferenceEquals(restored, miniatureFrame), "Returning must restore the saved miniature root rather than integrating offsets.");
            }
        }

        private static void RequireNear(float actual, float expected, float tolerance, string failure)
        {
            if (float.IsNaN(actual) || Math.Abs(actual - expected) > tolerance) throw new InvalidOperationException(failure);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static void RequireThrows(Action action, string failure)
        {
            try { action(); }
            catch (Exception) { return; }
            throw new InvalidOperationException(failure);
        }
    }
}
