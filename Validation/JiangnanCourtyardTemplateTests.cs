using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class JiangnanCourtyardTemplateTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            ReferenceAndBlockedLayoutsHaveValidEntities();
            passed.Add("JiangnanCourtyardTemplate: success and blocked layouts produce bounded, versioned edit documents");
            GardenDetailsAndWaterSupport();
            passed.Add("JiangnanCourtyardTemplate: seven garden details, supported lotus and walkable tour stops");
            ReferenceAndBlockedLayoutsDriveTheDocumentIndependentTaskGeometry();
            passed.Add("JiangnanCourtyardTemplate: success and obstacle layouts feed window task evaluation");
            OpeningTracksWindowTransform();
            passed.Add("JiangnanCourtyardTemplate: window translation, rotation, height and scale update its queried opening");
            OpeningMatchesMoonGateDimensions();
            passed.Add("JiangnanCourtyardTemplate: moon gate uses the model's 32-edge ellipse and actual wall thickness");
            MissingOrReplacedWindowCannotPass();
            passed.Add("JiangnanCourtyardTemplate: deleted, replaced and unsupported-template openings are rejected");
            GenericAssetIsAnOcclusionCandidate();
            passed.Add("JiangnanCourtyardTemplate: non-garden shared assets remain occlusion candidates");
            return passed;
        }

        private static void ReferenceAndBlockedLayoutsHaveValidEntities()
        {
            SpaceRules rules = new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog);
            SpaceDocument success = JiangnanCourtyardTemplate.CreateReference(false);
            SpaceDocument blocked = JiangnanCourtyardTemplate.CreateReference(true);
            Require(success.templateId == JiangnanCourtyardTemplate.TemplateId && success.templateVersion == 1 &&
                success.entities.Count == 42 && blocked.entities.Count == 43,
                "Both sample templates must expose the versioned courtyard and the blocked variant's additional rock.");
            Require(success.entities.Exists(entity => entity.entityId == JiangnanCourtyardTemplate.WindowHostEntityId) &&
                blocked.entities.Exists(entity => entity.entityId == JiangnanCourtyardTemplate.BlockedRockEntityId),
                "The aperture host and blocked reference object must have stable IDs for task queries.");
            foreach (SceneEntity entity in success.entities)
            {
                EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset);
                Require(rules.ValidateTransform(asset, entity.transform, success.entities, entity.entityId) == null,
                    "The positive courtyard template contains an invalid bounded or unsupported object.");
            }
        }

        private static void GardenDetailsAndWaterSupport()
        {
            var catalog = EditorAssetLibrary.Catalog;
            var rules = new SpaceRules(-6f, 6f, -6f, 6f, 60, catalog);
            var entities = JiangnanCourtyardTemplate.CreateReference(true).entities;
            foreach (string id in new[] { "stone-lantern", "pine", "plum", "lotus", "vase", "tea-table", "taihu-rock" })
                Require(entities.Exists(e => e.assetId == "builtin.yard." + id), "Missing garden detail: " + id);
            SceneEntity pond = entities.Find(e => e.assetId == "builtin.yard.pond");
            SceneEntity lotus = entities.Find(e => e.assetId == "builtin.yard.lotus");
            catalog.TryGet(pond.assetId, out AssetDefinition pool);
            catalog.TryGet(lotus.assetId, out AssetDefinition flower);
            Require(rules.HasSupportedObjects(pool, pond.transform, entities, pond.entityId) &&
                rules.ValidateTransform(flower, lotus.transform, entities, lotus.entityId) == null &&
                rules.ValidateTransform(flower, lotus.transform, null, null) != null,
                "The lotus must be supported by the pond, with no floating placements.");
            foreach (PositionMeters stop in new[] { new PositionMeters(-3.5f, 0f, -2.6f), new PositionMeters(-3.5f, 0f, 0.8f), new PositionMeters() })
                Require(VisitorSafety.ValidateStandingPosition(catalog, entities, stop) == null, "A tour stop has been obstructed.");
        }

        private static void ReferenceAndBlockedLayoutsDriveTheDocumentIndependentTaskGeometry()
        {
            PositionMeters observer = new PositionMeters(0f, 1.6f, 0f);
            SpaceDocument successLayout = JiangnanCourtyardTemplate.CreateReference(false);
            SpaceDocument blockedLayout = JiangnanCourtyardTemplate.CreateReference(true);
            ThroughWindowChallengeConfig config = JiangnanCourtyardTemplate.CreateChallengeConfig(successLayout);
            ThroughWindowEvaluation success = ThroughWindowChallengeEvaluator.Evaluate(config, observer, 0f, 0f,
                JiangnanCourtyardTemplate.CreateOcclusionProxies(successLayout));
            Require(success.Kind == ThroughWindowResultKind.Visible && success.VisibleSampleCount == 9,
                "The reference courtyard must reveal all nine sampled tower points through its true opening.");
            ThroughWindowEvaluation blocked = ThroughWindowChallengeEvaluator.Evaluate(
                JiangnanCourtyardTemplate.CreateChallengeConfig(blockedLayout), observer, 0f, 0f,
                JiangnanCourtyardTemplate.CreateOcclusionProxies(blockedLayout));
            Require(blocked.Kind == ThroughWindowResultKind.Occluded && blocked.VisibleSampleCount == 6 &&
                blocked.MainOccluderEntityId == JiangnanCourtyardTemplate.BlockedRockEntityId,
                "The blocked reference courtyard must identify its test rock as the main occluder.");
        }

        private static void OpeningTracksWindowTransform()
        {
            SpaceDocument document = JiangnanCourtyardTemplate.CreateReference(false);
            SceneEntity window = document.entities.Find(entity => entity.entityId == JiangnanCourtyardTemplate.WindowHostEntityId);
            window.transform.positionMeters.x = 4f;
            ThroughWindowChallengeConfig moved = JiangnanCourtyardTemplate.CreateChallengeConfig(document);
            ThroughWindowEvaluation movedResult = ThroughWindowChallengeEvaluator.Evaluate(moved,
                new PositionMeters(0f, 1.6f, 0f), 0f, 0f, JiangnanCourtyardTemplate.CreateOcclusionProxies(document));
            Require(moved.Aperture.CenterMeters.x == 4f && movedResult.Kind == ThroughWindowResultKind.NotVisibleThroughOpening &&
                movedResult.VisibleSampleCount == 0, "A moved window must not leave a passing opening at its old position.");
            window.transform.positionMeters = new PositionMeters(0f, 0.5f, 3f);
            window.transform.yawDegrees = 90f;
            window.transform.uniformScale = 0.9f;
            ThroughWindowChallengeConfig rotated = JiangnanCourtyardTemplate.CreateChallengeConfig(document);
            Require(rotated.Aperture.YawDegrees == 90f && Math.Abs(rotated.Aperture.HalfWidthMeters - 1.0044f) < 0.0001f &&
                Math.Abs(rotated.Aperture.BottomMeters - 0.5f) < 0.0001f &&
                Math.Abs(rotated.Aperture.TopMeters - 2.687f) < 0.0001f &&
                Math.Abs(rotated.Aperture.CenterMeters.y - 1.5935f) < 0.0001f &&
                Math.Abs(rotated.Aperture.ThicknessMeters - 0.405f) < 0.0001f,
                "Window yaw, supported height and uniform scale must update the physical opening dimensions.");
            ThroughWindowEvaluation rotatedResult = ThroughWindowChallengeEvaluator.Evaluate(rotated,
                new PositionMeters(0f, 1.6f, 0f), 0f, 0f, JiangnanCourtyardTemplate.CreateOcclusionProxies(document));
            Require(rotatedResult.Kind == ThroughWindowResultKind.NotVisibleThroughOpening,
                "A rotated opening parallel to the viewing rays must not pass from the fixed reference observer.");
        }

        private static void OpeningMatchesMoonGateDimensions()
        {
            WindowAperture aperture = JiangnanCourtyardTemplate.CreateChallengeConfig(
                JiangnanCourtyardTemplate.CreateReference(false)).Aperture;
            Require(aperture.Shape == WindowApertureShape.Ellipse && aperture.ContourSegments == 32 &&
                Math.Abs(aperture.HalfWidthMeters - 1.116f) < 0.0001f &&
                Math.Abs(aperture.CenterMeters.y - 1.215f) < 0.0001f &&
                Math.Abs(aperture.BottomMeters) < 0.0001f && Math.Abs(aperture.TopMeters - 2.43f) < 0.0001f &&
                Math.Abs(aperture.ThicknessMeters - 0.45f) < 0.0001f,
                "The task query must use the exact modeled opening, not its old rectangular approximation.");
        }

        private static void MissingOrReplacedWindowCannotPass()
        {
            SpaceDocument document = JiangnanCourtyardTemplate.CreateReference(false);
            SceneEntity window = document.entities.Find(entity => entity.entityId == JiangnanCourtyardTemplate.WindowHostEntityId);
            window.assetId = "builtin.yard.wall";
            RequireConfigRejected(document, "A solid replacement cannot retain the task opening by reusing the host ID.");
            document.entities.Remove(window);
            RequireConfigRejected(document, "A deleted window cannot leave a task opening behind.");
            document = JiangnanCourtyardTemplate.CreateReference(false);
            document.templateVersion++;
            RequireConfigRejected(document, "Unknown template geometry must not silently use the current task configuration.");
        }

        private static void GenericAssetIsAnOcclusionCandidate()
        {
            SpaceDocument document = JiangnanCourtyardTemplate.CreateReference(false);
            document.entities.Add(new SceneEntity
            {
                entityId = "task-generic-crate", assetId = EditorAssetLibrary.IndustrialCrateId, entityVersion = 1,
                transform = new EntityTransform { positionMeters = new PositionMeters(0f, 0f, 4f), uniformScale = 1f }
            });
            IList<OcclusionBox> proxies = JiangnanCourtyardTemplate.CreateOcclusionProxies(document);
            bool found = false;
            foreach (OcclusionBox proxy in proxies) if (proxy.EntityId == "task-generic-crate") found = true;
            Require(found, "The shared generic asset catalog must be used for task obstruction queries.");
        }

        private static void RequireConfigRejected(SpaceDocument document, string failure)
        {
            try { JiangnanCourtyardTemplate.CreateChallengeConfig(document); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException(failure);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}
