using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;

namespace Jiangnan.Validation
{
    public sealed class WorkshopTests : IMonotonicClock
    {
        public double Seconds { get; set; }
        private static void Check(bool result, string detail)
        {
            if (!result) throw new InvalidOperationException("Workshop: " + detail);
        }

        public static List<string> RunAll()
        {
            var clock = new WorkshopTests();
            var catalog = EditorAssetLibrary.Catalog;
            var host = new SpaceAuthority(catalog, new SpaceRules(-6, 6, -6, 6, 60, catalog), clock, "room");
            var passed = new List<string>();
            host.ReplaceDocument(StreetKit.Template(false));
            SceneEntity Find(string id) => host.Snapshot().entities.Find(e => e.assetId == id);
            string station = Workshop.Loom, who = "vr-first";
            string epoch = host.Snapshot().documentEpoch;
            EditCommand Edit(CraftAction action, int value = 0)
            {
                SceneEntity current = Find(station);
                return new EditCommand { sessionId = "room", documentEpoch = epoch, clientId = who,
                    commandId = Guid.NewGuid().ToString("N"), entityId = current.entityId,
                    expectedEntityVersion = current.entityVersion, type = EditCommandType.Workshop,
                    craftAction = action, craftValue = value };
            }
            void Step(CraftAction action, int value = 0)
            {
                var before = host.Snapshot();
                EditCommand request = Edit(action, value);
                CommandResult result = host.Apply(request);
                Check(result.accepted && host.Apply(request).isReplay, action + " " + result.reason);
                var after = host.Snapshot();
                SpaceDocument patched = RoomWorldSync.ApplyDelta(before, RoomWorldSync.Delta(before, after));
                Check(patched != null && patched.entities.Count == after.entities.Count &&
                    Workshop.Same(patched.entities.Find(e => e.assetId == station).craft, Find(station).craft), "Delta " + action);
            }
            Check(!host.Apply(Edit(CraftAction.Start)).accepted, "Remote without location");
            host.UpdateVisitorPose("room", epoch, who, true, new PositionMeters(-7, 0, -7));
            Step(CraftAction.Start);
            EditCommand stale = Edit(CraftAction.Stitch, 1);
            Step(CraftAction.Color);
            Check(!host.Apply(stale).accepted && !host.Apply(Edit(CraftAction.Stitch, 3)).accepted, "Outdated or invalid stitch");
            Step(CraftAction.Stitch, 1);
            Step(CraftAction.Stitch, 5);
            Step(CraftAction.Back);
            Check(Find(station).craft.trace == "11", "Color or backtracking");
            who = "pc";
            Check(!host.Apply(Edit(CraftAction.Start)).accepted && !host.Apply(Edit(CraftAction.Reset)).accepted,
                "Concurrent takeover");
            Step(CraftAction.Hint);
            Check(Find(station).craft.hint && Find(station).craft.owner == "vr-first", "PC coach hint");
            host.Disconnect("vr-first");
            Check(Find(station).craft.trace == "11" && string.IsNullOrEmpty(Find(station).craft.owner), "Lost work on disconnect");
            passed.Add("Workshop.DistanceOwnerStaleInputWrongPointAndDisconnectResume");
            who = "vr-return";
            host.UpdateVisitorPose("room", epoch, who, true, new PositionMeters(-7, 0, -7));
            Step(CraftAction.Start);
            Step(CraftAction.Stitch, 5);
            Step(CraftAction.Pause);
            who = "pc";
            Step(CraftAction.Start);
            Check(!host.Apply(Edit(CraftAction.Finish)).accepted, "Incomplete banner accepted");
            while (!Find(station).craft.Complete) Step(CraftAction.Stitch, Find(station).craft.NextPoint);
            Step(CraftAction.Finish);
            Check(!host.Apply(Edit(CraftAction.Finish)).accepted && host.Snapshot().entities.FindAll(e => e.assetId == Workshop.Banner).Count == 1,
                "Duplicate completion");
            SceneEntity flag = Find(Workshop.Banner);
            Step(CraftAction.Reset);
            Check(Find(station).craft.Steps == 0 && Find(Workshop.Banner).craft.trace == flag.craft.trace && flag.craft.Steps == 9,
                "Reset removed finished object");
            passed.Add("Workshop.StitchHandoffCompleteOnceAndRetainBannerAfterReset");

            station = Workshop.Wheel;
            Step(CraftAction.Pattern);
            Step(CraftAction.Start);
            Step(CraftAction.Rotate);
            Step(CraftAction.Section, -1);
            Step(CraftAction.Narrow);
            Step(CraftAction.Back);
            Check(Find(station).craft.contour == Workshop.Profiles[1], "Undo rim");
            Step(CraftAction.Widen);
            Step(CraftAction.Color);
            Step(CraftAction.Pause);
            host.ReplaceDocument(host.Snapshot());
            epoch = host.Snapshot().documentEpoch;
            Step(CraftAction.Start);
            Step(CraftAction.Finish);
            Check(Find(Workshop.Pot).craft.contour.EndsWith("9") && Find(Workshop.Pot).transform.positionMeters.y == .85f,
                "Vessel did not rest on the wheel");
            Step(CraftAction.Reset);
            station = Workshop.Pot;
            Step(CraftAction.Start);
            Step(CraftAction.Narrow);
            Step(CraftAction.Finish);
            Check(Find(station).craft.done && host.Snapshot().entities.FindAll(e => e.assetId == Workshop.Pot).Count == 1,
                "Re-edit created a duplicate");
            passed.Add("Workshop.PotteryContourUndoRimGlazeReopenFinishAndReEdit");

            station = Workshop.Parade;
            Step(CraftAction.Route);
            Step(CraftAction.Order);
            Step(CraftAction.Tempo);
            Step(CraftAction.Start);
            Step(CraftAction.Comfort);
            Step(CraftAction.Beat, Find(station).craft.NextPoint);
            Check(!host.Apply(Edit(CraftAction.Beat, Find(station).craft.NextPoint)).accepted, "Rapid duplicate beat");
            Step(CraftAction.Pause);
            Step(CraftAction.Start);
            while (!Find(station).craft.Complete)
            {
                clock.Seconds += .8;
                Step(CraftAction.Beat, Find(station).craft.NextPoint);
            }
            Step(CraftAction.Finish);
            Step(CraftAction.Reset);
            Check(Find(Workshop.Pennant).craft.Steps == 6 && Find(Workshop.Pennant).craft.order == 1 &&
                Find(Workshop.Pennant).craft.Bpm == 75 && Find(station).craft.Steps == 0, "Parade reset");
            passed.Add("Workshop.FestivalRouteSequenceTempoDuplicateBeatPauseAndPennant");
            var invalid = host.Snapshot();
            invalid.entities.Find(e => e.assetId == Workshop.Pot).craft.contour = "123";
            bool rejected = false;
            try { host.ReplaceDocument(invalid); } catch (ArgumentException) { rejected = true; }
            Check(rejected && Find(Workshop.Pot).craft.contour.Length == 8, "Corrupt vessel overwritten");
            Step(CraftAction.Start);
            host.ReplaceDocument(host.Snapshot());
            Check(string.IsNullOrEmpty(Find(station).craft.owner), "Owner leaked into new epoch");
            passed.Add("Workshop.InvalidContourRejectedAndOperatorClearedOnEpochChange");

            host.ReplaceDocument(StreetKit.Exhibition());
            epoch = host.Snapshot().documentEpoch;
            Check(host.Snapshot().Tile(3, 1) != null && Find(Workshop.Pennant).transform.positionMeters.x == 30 &&
                Find(Workshop.Pot).transform.positionMeters.y == .85f && Find(Workshop.Banner).craft.done, "Exhibition setup");
            CommandResult SubmitPlan(StreetPlan plan)
            {
                return host.Apply(new EditCommand { sessionId = "room", documentEpoch = epoch, clientId = "pc",
                    commandId = Guid.NewGuid().ToString("N"), entityId = Guid.NewGuid().ToString("N"),
                    type = EditCommandType.BuildPlan, plan = plan });
            }
            var copy = StreetPlan.Transform(new[] { Find(Workshop.Pennant) }, default, new PositionMeters(1, 0, 0), 0, true);
            copy.copySources.Clear();
            Check(!SubmitPlan(copy).accepted, "Invented pennant accepted");
            copy.copySources.Add(Find(Workshop.Pennant).entityId);
            copy.edits[0].craft.color = 3;
            Check(!SubmitPlan(copy).accepted, "Altered copy accepted");
            copy.edits[0].craft = Find(Workshop.Pennant).craft.Clone();
            Check(SubmitPlan(copy).accepted, "Confirmed copy rejected");
            passed.Add("Workshop.ExhibitionSupportAndOnlyConfirmedProductCopies");

            station = Workshop.Loom;
            EditCommand display = Edit(CraftAction.Display, 1);
            display.craftPoint = new PositionMeters(-6.25f, 0, -7);
            Check(host.Apply(display).accepted, "Set output location");
            var move = StreetPlan.Transform(new[] { Find(station) }, Find(station).transform.positionMeters,
                new PositionMeters(-12, 0, -12), 90, false);
            Check(SubmitPlan(move).accepted && Find(station).craft.display.x == -12 && Find(station).craft.display.z == -14,
                "Display marker did not follow group transform");
            who = "vr-moving";
            host.UpdateVisitorPose("room", epoch, who, true, new PositionMeters(-12, 0, -11));
            Step(CraftAction.Start);
            Step(CraftAction.Stitch, 1);
            host.UpdateVisitorPose("room", epoch, who, true, new PositionMeters(0, 0, 0));
            Check(string.IsNullOrEmpty(Find(station).craft.owner) && Find(station).craft.Steps == 1, "Out-of-range release");
            passed.Add("Workshop.DisplayFollowsGroupAndWalkingAwayPauses");

            var yard = JiangnanCourtyardTemplate.CreateReference(false);
            yard.entities.Clear();
            var original = Find(Workshop.Banner).Clone();
            original.transform.positionMeters = default;
            yard.entities.Add(original);
            host.ReplaceDocument(yard);
            epoch = host.Snapshot().documentEpoch;
            var yardCopy = StreetPlan.Transform(new[] { Find(Workshop.Banner) }, default, new PositionMeters(2, 0, 0), 0, true);
            Check(SubmitPlan(yardCopy).accepted && host.Snapshot().entities.Count == 2, "Yard copy failed");
            passed.Add("Workshop.SingleConfirmedProductCopyInOriginalCourtyard");

            var beforeSurface = StreetKit.Template(false);
            var afterSurface = beforeSurface.Clone();
            afterSurface.revision++;
            SceneEntity afterLoom = afterSurface.entities.Find(e => e.assetId == Workshop.Loom);
            afterLoom.entityVersion++;
            afterLoom.craft.trace = "10";
            Check(ReferenceEquals(Workshop.ChangedSurface(beforeSurface, afterSurface), afterLoom), "Incremental view change");
            afterLoom.transform.positionMeters.x += 1;
            Check(Workshop.ChangedSurface(beforeSurface, afterSurface) == null, "Transform change bypassed spatial refresh");
            passed.Add("Workshop.SingleSurfaceRevisionRefreshAndSpatialChangeFallback");
            return passed;
        }
    }
}
