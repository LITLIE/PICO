using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public sealed class StreetPlanTests : IMonotonicClock
    {
        public double Seconds => 0;
        private static AssetCatalog Catalog => EditorAssetLibrary.Catalog;
        private static PositionMeters P(float x, float z) => new PositionMeters(x, 0, z);
        private static void Check(bool pass, string why)
        {
            if (!pass) throw new InvalidOperationException("Street plan: " + why);
        }

        private static void Walk(SpaceDocument doc, PositionMeters start, PositionMeters end)
        {
            PositionMeters delta = P((end.x - start.x) / 5, (end.z - start.z) / 5);
            for (int i = 0; i < 5; i++)
            {
                start = GardenTraversal.Slide(Catalog, doc.entities, start, delta, out bool blocked, doc);
                Check(!blocked, "Unexpected obstruction at " + start.x + "," + start.z);
            }
            Check(Math.Abs(start.x - end.x) < .005 && Math.Abs(start.z - end.z) < .005, "Missed target");
        }

        public static List<string> RunAll()
        {
            var passed = new List<string>();
            var host = new SpaceAuthority(Catalog, new SpaceRules(-6, 6, -6, 6, 60, Catalog), new StreetPlanTests(), "host");
            SpaceDocument ancient = StreetKit.Template(false);
            host.ReplaceDocument(ancient);
            Walk(ancient, P(0, -23), P(0, -7));
            Walk(ancient, P(-7, -7), P(7, -7));
            Walk(ancient, P(0, -7), P(0, 15));
            Walk(ancient, P(0, 0), P(15, 0));
            Check(VisitorSafety.ValidateStandingPosition(Catalog, ancient.entities, P(-11, 0), ancient) != null, "Stall missing");
            ancient.entities.RemoveAll(e => e.assetId == StreetKit.Stall && e.transform.positionMeters.x == -11);
            Walk(ancient, P(0, 0), P(-16, 0));
            passed.Add("StreetKit.Changan.WalkGateBothShopsFestivalStageAndClearStall");
            SpaceDocument city = StreetKit.Template(true);
            host.ReplaceDocument(city);
            Walk(city, P(0, -22), P(0, 0));
            Walk(city, P(0, 0), P(10, 0));
            Walk(city, P(10, 0), P(10, 18));
            passed.Add("StreetKit.City.WalkCrossingPlazaAndPublicHall");

            host.ReplaceDocument(WorldMap.Create());
            string epoch = host.Snapshot().documentEpoch;
            EditCommand Command(StreetPlan plan) => new EditCommand
            {
                sessionId = "host", clientId = "pc", documentEpoch = epoch, type = EditCommandType.BuildPlan,
                plan = plan, commandId = Guid.NewGuid().ToString("N"), entityId = Guid.NewGuid().ToString("N")
            };
            CommandResult Undo()
            {
                Check(host.TryGetUndoTarget("pc", out string id, out string entity, out int version, out string error), error);
                EditCommand undo = Command(null);
                undo.entityId = entity;
                undo.expectedEntityVersion = version;
                undo.undoTargetCommandId = id;
                undo.type = EditCommandType.Undo;
                return host.Apply(undo);
            }
            var road = new StreetPlan();
            road.Road(P(-12, -6), P(-12, 54), 5, StreetKit.Road, StreetKit.Shop, 8);
            Check(road.PrepareTiles(host.Snapshot()) == null && road.additions.Count >= 3, "Tile plan");
            EditCommand draw = Command(road);
            CommandResult result = host.Apply(draw);
            Check(result.accepted && host.Apply(draw).isReplay, result.reason);
            draw.plan.edits[0].transform.roadLength = 4;
            Check(!host.Apply(draw).accepted, "Mismatched replay");
            SpaceDocument built = host.Snapshot();
            Check(built.entities.Count == 22 && built.revision == 1 && built.tiles.TrueForAll(tile => tile.revision <= 1), "Road atomicity");
            PositionMeters snap = StreetPlan.Snap(built, P(-11.2f, 54.2f), out bool attached);
            Check(attached && snap.x == -12 && snap.z == 54, "Junction snap");
            var intersect = new StreetPlan();
            intersect.Road(P(-20, 2), P(20, 2), 6, StreetKit.Avenue);
            intersect.AddIntersections(built);
            Check(intersect.edits.FindAll(e => e.assetId == StreetKit.Crossing).Count == 1 &&
                Math.Abs(intersect.edits[5].transform.positionMeters.x + 12) < .01f, "Missing or duplicated junction");
            passed.Add("StreetPlan.OneCrossingAtSegmentBoundary");
            passed.Add("StreetPlan.SignedExpansionRoadLengthSpacingReplaysAndSnapping");
            SceneEntity shop = built.entities.Find(e => e.assetId == StreetKit.Shop);
            var tweak = new StreetPlan();
            tweak.edits.Add(shop.Clone());
            tweak.edits[0].transform.positionMeters.z += .25f;
            host.AcquireEdit("host", epoch, "pico", shop.entityId);
            Check(!host.Apply(Command(tweak)).accepted, "Lease protected");
            host.Disconnect("pico");
            Check(host.Apply(Command(tweak)).accepted && !host.Apply(Command(tweak)).accepted, "Version protected");
            built = host.Snapshot();
            Check(built.entities.Find(e => e.entityId == shop.entityId).groupId == shop.groupId, "Lost group on manual edit");
            var copy = StreetPlan.Transform(built.entities, P(-12, 0), P(10, 0), 0, true);
            Check(copy.PrepareTiles(built) == null && host.Apply(Command(copy)).accepted, "Copy block");
            Check(host.Snapshot().entities.Count == 44 && Undo().accepted && host.Snapshot().entities.Count == 22, "Undo copy");
            var rotation = StreetPlan.Transform(built.entities, P(-12, 0), P(0, 0), 90, false);
            Check(rotation.PrepareTiles(built) == null && host.Apply(Command(rotation)).accepted, "Rotate");
            Check(Undo().accepted, "Undo rotation");
            built = host.Snapshot();
            var ungroup = StreetPlan.Transform(built.entities, P(0, 0), P(0, 0), 0, false, true);
            Check(host.Apply(Command(ungroup)).accepted && host.Snapshot().entities.TrueForAll(e => string.IsNullOrEmpty(e.groupId)), "Ungroup");
            Check(Undo().accepted && Undo().accepted, "Undo ungroup and tweak");
            passed.Add("StreetPlan.LeaseStaleVersionManualAdjustCopyRotateUngroupUndo");
            host.UpdateVisitorPose("host", epoch, "pico", true, P(-12, 48));
            Check(!Undo().accepted && host.Snapshot().entities.Count == 22, "Removed occupied road");
            var unsafePlan = new StreetPlan();
            unsafePlan.Place(StreetKit.Desk, 0, 0);
            unsafePlan.Place(StreetKit.Stall, -12, 48);
            Check(!host.Apply(Command(unsafePlan)).accepted && host.Snapshot().entities.Count == 22, "Partial batch");
            host.Disconnect("pico");
            Check(Undo().accepted && host.Snapshot().entities.Count == 0 && host.Snapshot().tiles.Count == 25, "Road rollback");
            var malformed = new StreetPlan();
            malformed.Place(StreetKit.Avenue, 0, 0).transform.roadLength = float.NaN;
            Check(!host.Apply(Command(malformed)).accepted, "Invalid length");
            passed.Add("StreetPlan.ProtectVisitorRejectPartialRollBackLandAndInvalidLength");
            return passed;
        }
    }
}
