using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public static class StreetKit
    {
        public const string Gate = "street.changan.gate";
        public const string Silk = "street.changan.silk";
        public const string Clay = "street.changan.clay";
        public const string Shop = "street.changan.shop";
        public const string Stage = "street.changan.stage";
        public const string Stall = "street.changan.stall";
        public const string Lamp = "street.changan.lantern";
        public const string Road = "street.paving.stone";
        public const string Avenue = "street.paving.asphalt";
        public const string Square = "street.paving.plaza";
        public const string Crossing = "street.paving.crossing";
        public const string Hall = "street.city.hall";
        public const string Tower = "street.city.block";
        public const string Tree = "street.city.tree";
        public const string Desk = "street.timber.table";
        public const string ExhibitionId = "festival.street.exhibition";
        public const string Narrow = "street.pin.narrow";
        public const string Blocked = "street.pin.blocked";
        public const string Wish = "street.pin.wish";
        public const float RoadUnit = 4f;

        public static readonly IReadOnlyList<GrayboxAssetSpec> Items = new[]
        {
            new GrayboxAssetSpec(Gate, "长安 · 朱雀坊门", 10, 3, 7, .85f, 1.5f),
            new GrayboxAssetSpec(Silk, "长安 · 青绫绣坊", 7, 6, 5, .9f, 1.5f),
            new GrayboxAssetSpec(Clay, "长安 · 赤陶坊", 7, 6, 5, .9f, 1.5f),
            new GrayboxAssetSpec(Shop, "长安 · 挑檐商铺", 7, 6, 5, .9f, 1.5f),
            new GrayboxAssetSpec(Stage, "长安 · 节庆乐台", 8, 5, 5, .9f, 1.5f),
            new GrayboxAssetSpec(Stall, "长安 · 斜篷市摊", 2.4f, 1.6f, 2.6f, .7f, 1.4f),
            new GrayboxAssetSpec(Lamp, "长安 · 双悬宫灯", 1.6f, .55f, 3.4f, .85f, 1.5f),
            new GrayboxAssetSpec(Road, "青石街道", RoadUnit, RoadUnit, .026f, .5f, 2f),
            new GrayboxAssetSpec(Avenue, "现代 · 柏油街道", RoadUnit, RoadUnit, .026f, .5f, 2f),
            new GrayboxAssetSpec(Square, "石砖广场", 10, 10, .096f, .4f, 2f),
            new GrayboxAssetSpec(Crossing, "现代 · 十字路口", 6, 6, .077f, .5f, 1.5f),
            new GrayboxAssetSpec(Hall, "现代 · 共享展厅", 7, 6, 5, .9f, 1.5f),
            new GrayboxAssetSpec(Tower, "现代 · 退台街楼", 7, 6, 12, .7f, 1.5f),
            new GrayboxAssetSpec(Tree, "现代 · 树池行道树", 2.4f, 2.4f, 4, .8f, 1.5f),
            new GrayboxAssetSpec(Desk, "实木展示台", 2, .9f, .85f, .75f, 1.5f),
            new GrayboxAssetSpec(Narrow, "标记 · 过窄", .6f, .6f, 1.8f, .8f, 1.5f),
            new GrayboxAssetSpec(Blocked, "标记 · 被遮挡", .6f, .6f, 1.8f, .8f, 1.5f),
            new GrayboxAssetSpec(Wish, "标记 · 想放在这里", .6f, .6f, 1.8f, .8f, 1.5f)
        };

        public static bool IsPin(string id) => id == Narrow || id == Blocked || id == Wish;
        public static bool IsRoad(string id) => id == Road || id == Avenue;
        public static bool HasInterior(string id) => id == Shop || id == Clay || id == Silk || id == Hall;

        public static AssetDefinition Definition(GrayboxAssetSpec spec)
        {
            bool surface = IsRoad(spec.Id) || spec.Id == Square || spec.Id == Crossing;
            return new AssetDefinition(spec.Id, spec.WidthMeters / 2, spec.DepthMeters / 2, spec.HeightMeters,
                spec.MinimumScale, spec.MaximumScale, PlacementSurfaceMask.Ground,
                spec.Id == Desk ? PlacementSurfaceMask.Timber : PlacementSurfaceMask.None, !surface && !IsPin(spec.Id));
        }

        public static void AddShopWalls(List<TraversalBox> boxes)
        {
            boxes.Add(new TraversalBox(0, 1.6f, 2.55f, 6.2f, 3.2f, .2f));
            for (int side = -1; side <= 1; side += 2)
            {
                boxes.Add(new TraversalBox(side * 3f, 1.6f, .4f, .2f, 3.2f, 4.4f));
                boxes.Add(new TraversalBox(side * 2.1f, 1.6f, -1.8f, 2, 3.2f, .16f));
                boxes.Add(new TraversalBox(side * 2.85f, 1.6f, -2.65f, .22f, 3.2f, .22f));
            }
            boxes.Add(new TraversalBox(0, 3.8f, 0, 7, 2.4f, 6));
        }

        public static SpaceDocument Exhibition()
        {
            SpaceDocument world = Template(false);
            world.documentId = ExhibitionId;
            var plan = new StreetPlan();
            // The open passage between the two eastern eaves is two metres wide.
            plan.Road(new PositionMeters(0, 0, 11.5f), new PositionMeters(33, 0, 11.5f), 2, Road);
            plan.Place(Square, 30, 10, 0, "festival.east", .9f);
            plan.Place(Lamp, 27, 13, 0, "festival.east");
            plan.Place(Lamp, 33, 13, 0, "festival.east");
            plan.Place(Desk, 4, -5.1f, 90, "east.clay");
            SceneEntity flag = plan.Place(Workshop.Banner, -3.8f, -5.04f, -90, "west.silk");
            SceneEntity vessel = plan.Place(Workshop.Pot, 4, -5.1f, 90, "east.clay", .85f);
            vessel.transform.positionMeters.y = .85f;
            SceneEntity pennant = plan.Place(Workshop.Pennant, 30, 12, 0, "festival.east");
            foreach (SceneEntity example in new[] { flag, vessel, pennant })
            {
                WorkshopState craft = example.craft;
                example.entityId = "festival.example." + craft.kind;
                if (craft.kind == 2)
                {
                    craft.section = 7;
                    Workshop.Apply(craft, CraftAction.Widen, 0, null, default);
                    craft.section = 3;
                    Workshop.Apply(craft, CraftAction.Widen, 0, null, default);
                }
                else
                {
                    craft.order = 1;
                    craft.route = 1;
                    craft.tempo = 2;
                    while (!craft.Complete)
                    {
                        if (craft.Steps == 4) craft.color = craft.kind == 1 ? 1 : 4;
                        Workshop.Apply(craft, craft.kind == 1 ? CraftAction.Stitch : CraftAction.Beat, craft.NextPoint, null, default);
                    }
                }
                craft.done = true;
            }
            string error = plan.PrepareTiles(world);
            if (error != null) throw new InvalidOperationException(error);
            world.tiles.AddRange(plan.additions);
            foreach (SceneEntity item in plan.edits)
            {
                item.entityVersion = 1;
                world.entities.Add(item);
                WorldMap.Touch(world, item.transform.positionMeters);
            }
            return world;
        }

        public static SpaceDocument Template(bool modern)
        {
            SpaceDocument world = WorldMap.Create();
            var plan = new StreetPlan();
            string road = modern ? Avenue : Road;
            plan.Road(new PositionMeters(0, 0, -24), new PositionMeters(0, 0, 23), modern ? 6 : 5, road);
            plan.Road(new PositionMeters(-23, 0, 0), new PositionMeters(23, 0, 0), modern ? 6 : 3, road);
            if (modern)
            {
                plan.Place(Crossing, 0, 0);
                plan.Place(Square, 10, 10);
                plan.Place(Hall, 10, 18, 0, "city.hall");
                plan.Place(Desk, 10, 19, 0, "city.hall");
                for (int side = -1; side <= 1; side += 2)
                {
                    plan.Place(Tower, side * 10, -17, -side * 90);
                    plan.Place(Tower, side * 10, -8, -side * 90);
                    plan.Place(Tower, -10, 12 + side * 5, -90);
                    for (int z = -20; z <= 20; z += 5)
                        if (z != 0) plan.Place(Tree, side * 4.6f, z);
                    plan.Place("builtin.yard.bench", 10 + side * 3, 11, side * 90);
                }
            }
            else
            {
                plan.Place(Gate, 0, -20);
                plan.Place(Square, 0, 15);
                plan.Place(Stage, 19, 0, 90);
                plan.Place("builtin.yard.far-tower", 0, 22, 0, null, 1.1f);
                plan.Place("builtin.yard.gazebo", -17, 5);
                plan.Place("builtin.yard.plum", -20, 1);
                plan.Place("builtin.yard.pond", -18, -4);
                for (int side = -1; side <= 1; side += 2)
                {
                    float yaw = side * 90;
                    string group = side < 0 ? "west.silk" : "east.clay";
                    plan.Place(side < 0 ? Silk : Clay, 7 * side, -7, yaw, group);
                    plan.Place(side < 0 ? Workshop.Loom : Workshop.Wheel, 8.25f * side, -7, yaw, group);
                    plan.Place(Shop, 7 * side, -15, yaw);
                    plan.Place(Shop, 8 * side, 7, yaw);
                    plan.Place(Shop, 9 * side, 16, yaw);
                    plan.Place(Stall, side * 3.9f, 9, yaw);
                    plan.Place(Stall, side * 4, 17, yaw);
                    plan.Place("builtin.yard.bench", side * 3.6f, 14, yaw);
                    plan.Place("builtin.yard.pine", side * 7, 22);
                    for (int z = -18; z <= 18; z += 7) plan.Place(Lamp, side * 3.1f, z, yaw);
                }
                plan.Place(Stall, -11, 0, 90);
                plan.Place(Workshop.Parade, 0, 17);
                plan.Place("builtin.yard.wall", -11, 2f);
                plan.Place("builtin.yard.wall", -11, -2f);
                plan.Place("builtin.yard.bench", 13, -2);
                plan.Place("builtin.yard.bench", 13, 2);
            }
            foreach (SceneEntity entity in plan.edits)
            {
                entity.entityVersion = 1;
                world.entities.Add(entity);
                WorldMap.Touch(world, entity.transform.positionMeters);
            }
            return world;
        }
    }
}
