using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public enum CraftAction
    {
        Start = 1, Pause, Reset, Finish, Pattern, Color, Stitch, Back, Section, Widen, Narrow,
        Rotate, Beat, Tempo, Route, Hint, Skin, Range, Display, Prompt, StartMode, Order, Comfort, Theme
    }

    [Serializable]
    public sealed class WorkshopState
    {
        public int kind;
        public string owner, skin, prompt;
        public int pattern, color, section, rotation, tempo, route, order, range, theme;
        public string trace, contour;
        public bool done, hint, autoStart, glide, hasDisplay;
        public PositionMeters display;

        public WorkshopState Clone() => (WorkshopState)MemberwiseClone();
        public int Steps => (trace?.Length ?? 0) / 2;
        public float Radius => range > 0 ? range : 3;
        public int Bpm => 60 + tempo * 15;
        public string Next => kind == 1 ? Workshop.Stitches[pattern] : Workshop.Emblems[order];
        public int NextPoint => Steps >= Next.Length ? -1 : Next[Steps] - '0';
        public bool Complete => kind == 2 ? Steps > 0 : Steps == Next.Length;
        public string Status => kind == 2 ? $"{Workshop.SectionNames[section]} · {contour[section]} 档 · {rotation * 30}°" :
            done ? $"{Steps}/{Next.Length}" : $"{Steps}/{Next.Length} · " + (Complete ? "可完成" : kind == 1 ? $"下一点 {NextPoint + 1}" : Workshop.EmblemNames[NextPoint]);
        public string Title => kind == 1 ? Workshop.StitchNames[pattern] : kind == 2 ? Workshop.FormNames[pattern] :
            Workshop.RouteNames[route] + " · " + Bpm + " 拍";
    }

    public static class Workshop
    {
        public const string Loom = "craft.silk.frame";
        public const string Wheel = "craft.clay.wheel";
        public const string Parade = "craft.festival.drum";
        public const string Banner = "craft.silk.banner";
        public const string Pot = "craft.clay.vessel";
        public const string Pennant = "craft.festival.pennant";
        public static readonly string[] Stitches = { "157314642", "043164852", "175302684" };
        public static readonly string[] StitchNames = { "菱花", "双叶", "回纹" };
        public static readonly string[] FormNames = { "长颈瓶", "敞口碗", "圆腹罐" };
        public static readonly string[] Profiles = { "35664334", "23456788", "46677755" };
        public static readonly string[] SectionNames = { "足底", "圈足", "下腹", "腹部", "肩部", "颈部", "口颈", "口沿" };
        public static readonly string[] Emblems = { "012210", "201021", "120102" };
        public static readonly string[] EmblemNames = { "日轮", "山岚", "双菱" };
        public static readonly string[] RouteNames = { "中轴巡游", "曲水巡游", "环场巡游" };
        public static readonly string[] Colors = { "朱砂", "青碧", "鎏金", "靛蓝", "月白" };
        public static readonly string[] Prompts = { "海南织绣 · 选线色，按点连成绣旗", "浙江龙泉 · 转动陶轮，调整器身与口沿", "草原节庆 · 观巡游，听鼓辨认旗纹" };
        public static readonly IReadOnlyList<GrayboxAssetSpec> Items = new[]
        {
            new GrayboxAssetSpec(Loom, "工坊 · 绣旗架", 2, .9f, 1.68f, .85f, 1.4f),
            new GrayboxAssetSpec(Wheel, "工坊 · 陶轮台", 2, .9f, .85f, .85f, 1.4f),
            new GrayboxAssetSpec(Parade, "工坊 · 骑射节庆鼓", 1.6f, 1.4f, 1.4f, .85f, 1.4f),
            new GrayboxAssetSpec(Banner, "作品 · 绣旗", 1.16f, .36f, 2.58f, .5f, 2f),
            new GrayboxAssetSpec(Pot, "作品 · 釉陶", .64f, .64f, .78f, .5f, 1.5f),
            new GrayboxAssetSpec(Pennant, "作品 · 节庆纪念旗", 1.16f, .36f, 2.58f, .5f, 2f)
        };

        public static int Kind(string id)
        {
            if (id == Loom || id == Banner) return 1;
            if (id == Wheel || id == Pot) return 2;
            return id == Parade || id == Pennant ? 3 : 0;
        }
        public static bool IsProduct(string id) => id == Banner || id == Pot || id == Pennant;
        public static string Product(int kind) => kind == 1 ? Banner : kind == 2 ? Pot : Pennant;

        public static SceneEntity ChangedSurface(SpaceDocument before, SpaceDocument after)
        {
            if (before == null || before.documentEpoch != after.documentEpoch || before.revision + 1 != after.revision ||
                before.entities.Count != after.entities.Count || before.environmentPreset != after.environmentPreset ||
                before.tiles?.Count != after.tiles?.Count) return null;
            SceneEntity changed = null;
            for (int i = 0; i < before.entities.Count; i++)
            {
                SceneEntity prior = before.entities[i], item = after.entities[i];
                if (prior.entityId != item.entityId || prior.assetId != item.assetId) return null;
                if (prior.entityVersion == item.entityVersion) continue;
                if (changed != null || item.craft == null || prior.groupId != item.groupId ||
                    !prior.transform.positionMeters.Equals(item.transform.positionMeters) ||
                    prior.transform.yawDegrees != item.transform.yawDegrees || prior.transform.uniformScale != item.transform.uniformScale)
                    return null;
                changed = item;
            }
            return changed;
        }

        public static string FlagSequence(WorkshopState state)
        {
            var route = new string[state.Next.Length];
            for (int i = 0; i < route.Length; i++) route[i] = EmblemNames[state.Next[i] - '0'];
            return string.Join(" · ", route, 0, 3) + "\n" + string.Join(" · ", route, 3, 3);
        }

        public static string Clue(WorkshopState state)
        {
            if (state.Complete) return "六面旗门已点亮，可领取纪念旗。";
            if (state.theme == 1)
            {
                switch (state.NextPoint)
                {
                    case 0: return "日轮 · 长调和马头琴为盛会添彩。";
                    case 1: return "山岚 · 口头传说讲述草原生活。";
                    default: return "双菱 · 赞歌与诗篇献给参赛者。";
                }
            }
            switch (state.NextPoint)
            {
                case 0: return "日轮 · 蒙古国那达慕在七月举行。";
                case 1: return "山岚 · 赛马与草原牧业相连。";
                default: return "双菱 · 盛装、长调与赞歌伴随节庆。";
            }
        }

        public static float DistanceSquared(SceneEntity entity, PositionMeters feet)
        {
            PositionMeters p = entity.transform.positionMeters;
            float dx = p.x - feet.x, dz = p.z - feet.z;
            return dx * dx + dz * dz;
        }

        public static SceneEntity Closest(SpaceDocument document, PositionMeters feet, bool includeProducts = false)
        {
            SceneEntity best = null;
            float nearest = float.MaxValue;
            if (document == null) return null;
            foreach (SceneEntity item in document.entities)
            {
                if (item.craft == null || item.craft.kind == 0 || !includeProducts && IsProduct(item.assetId)) continue;
                float distance = DistanceSquared(item, feet);
                if (distance >= nearest || distance > item.craft.Radius * item.craft.Radius) continue;
                nearest = distance;
                best = item;
            }
            return best;
        }

        public static PositionMeters OutputLocation(SceneEntity station)
        {
            WorkshopState state = station.craft;
            if (state.hasDisplay) return state.display;
            PositionMeters p = station.transform.positionMeters;
            if (state.kind == 2) return new PositionMeters(p.x, p.y + .85f * station.transform.uniformScale, p.z);
            double angle = station.transform.yawDegrees * Math.PI / 180;
            double distance = state.kind == 1 ? 4.45 : 0;
            return new PositionMeters(p.x + (float)(1.96 * Math.Cos(angle) - distance * Math.Sin(angle)), 0,
                p.z - (float)(1.96 * Math.Sin(angle) + distance * Math.Cos(angle)));
        }

        public static string Apply(WorkshopState s, CraftAction action, int value, string text, PositionMeters point)
        {
            switch (action)
            {
                case CraftAction.Pattern:
                    if (s.Steps != 0 || s.kind == 3) return "先重置练习，再换纹样或器型。";
                    s.pattern = (s.pattern + 1) % 3;
                    s.contour = Profiles[s.pattern];
                    break;
                case CraftAction.Color: s.color = (s.color + 1) % Colors.Length; break;
                case CraftAction.Hint: s.hint = !s.hint; break;
                case CraftAction.Skin: s.skin = text; break;
                case CraftAction.Range: s.range = s.range % 8 + 1; break;
                case CraftAction.Prompt: s.prompt = text; break;
                case CraftAction.StartMode: s.autoStart = !s.autoStart; break;
                case CraftAction.Display: s.hasDisplay = value != 0; s.display = point; break;
                case CraftAction.Stitch:
                case CraftAction.Beat:
                    if (s.kind != (action == CraftAction.Stitch ? 1 : 3) || s.Complete || value != s.NextPoint)
                        return "请按当前提示选择对应的点或旗纹。";
                    s.trace += (char)('0' + value);
                    s.trace += (char)('0' + s.color);
                    break;
                case CraftAction.Back:
                    if (s.Steps == 0) return "尚无可撤回步骤。";
                    if (s.kind == 2)
                    {
                        char[] previous = s.contour.ToCharArray();
                        s.section = s.trace[s.trace.Length - 2] - '0';
                        previous[s.section] = s.trace[s.trace.Length - 1];
                        s.contour = new string(previous);
                    }
                    s.trace = s.trace.Substring(0, s.trace.Length - 2);
                    break;
                case CraftAction.Section:
                    if (s.kind != 2) return "请选择陶轮。";
                    s.section = (s.section + (value < 0 ? 7 : 1)) % 8;
                    break;
                case CraftAction.Widen:
                case CraftAction.Narrow:
                    if (s.kind != 2) return "请选择陶轮。";
                    char[] profile = s.contour.ToCharArray();
                    int next = profile[s.section] + (action == CraftAction.Widen ? 1 : -1);
                    if (next < '1' || next > '9') return "已到器身轮廓边界。";
                    if (s.trace.Length == 128) s.trace = s.trace.Substring(2);
                    s.trace += (char)('0' + s.section);
                    s.trace += profile[s.section];
                    profile[s.section] = (char)next;
                    s.contour = new string(profile);
                    break;
                case CraftAction.Rotate: s.rotation = (s.rotation + 1) % 12; break;
                case CraftAction.Tempo: s.tempo = (s.tempo + 1) % 5; break;
                case CraftAction.Route: s.route = (s.route + 1) % 3; break;
                case CraftAction.Order:
                    if (s.Steps != 0) return "先重置巡游，再换旗门顺序。";
                    s.order = (s.order + 1) % 3;
                    break;
                case CraftAction.Comfort: s.glide = !s.glide; break;
                case CraftAction.Theme: s.theme = 1 - s.theme; break;
                default: return "未知工坊操作。";
            }
            return null;
        }

        public static WorkshopState Default(string assetId)
        {
            int kind = Kind(assetId);
            if (kind == 0) return null;
            return new WorkshopState { kind = kind, contour = Profiles[0], trace = "", range = 3,
                color = kind - 1, prompt = Prompts[kind - 1] };
        }

        public static bool Same(WorkshopState a, WorkshopState b)
        {
            if (a == null || b == null) return a == b;
            return a.kind == b.kind && (a.owner ?? "") == (b.owner ?? "") && (a.skin ?? "") == (b.skin ?? "") && a.prompt == b.prompt && a.pattern == b.pattern &&
                a.color == b.color && a.section == b.section && a.rotation == b.rotation && a.tempo == b.tempo && a.route == b.route &&
                a.order == b.order && a.theme == b.theme && a.range == b.range && a.trace == b.trace && a.contour == b.contour && a.done == b.done &&
                a.hint == b.hint && a.autoStart == b.autoStart && a.glide == b.glide && a.hasDisplay == b.hasDisplay &&
                a.display.x == b.display.x && a.display.y == b.display.y && a.display.z == b.display.z;
        }

        public static void MoveDisplay(SceneEntity source, SceneEntity target)
        {
            if (source.craft?.hasDisplay != true) return;
            PositionMeters oldPoint = source.transform.positionMeters, newPoint = target.transform.positionMeters;
            PositionMeters display = source.craft.display;
            double angle = (target.transform.yawDegrees - source.transform.yawDegrees) * Math.PI / 180;
            double dx = display.x - oldPoint.x, dz = display.z - oldPoint.z;
            target.craft.display = new PositionMeters(newPoint.x + (float)(dx * Math.Cos(angle) + dz * Math.Sin(angle)),
                newPoint.y + display.y - oldPoint.y, newPoint.z + (float)(dz * Math.Cos(angle) - dx * Math.Sin(angle)));
        }

        public delegate bool AssetLookup(string id, out AssetDefinition definition);

        public static string Validate(SceneEntity item, AssetLookup lookup)
        {
            int kind = Kind(item.assetId);
            WorkshopState s = item.craft;
            if (kind == 0) return s == null || s.kind == 0 ? null : "普通物件携带了工坊状态。";
            if (s == null || s.kind != kind || s.pattern < 0 || s.pattern >= 3 || s.color < 0 || s.color >= Colors.Length ||
                s.section < 0 || s.section >= 8 || s.rotation < 0 || s.rotation >= 12 || s.tempo < 0 || s.tempo > 4 ||
                s.route < 0 || s.route > 2 || s.order < 0 || s.order > 2 || s.theme < 0 || s.theme > 1 || s.range < 1 || s.range > 8 ||
                s.contour == null || s.contour.Length != 8 || s.trace == null || s.trace.Length % 2 != 0 || s.trace.Length > 128 ||
                string.IsNullOrWhiteSpace(s.prompt) || s.prompt.Length > 48 || s.prompt.IndexOfAny(new[] { '\r', '\n', '<', '>' }) >= 0 ||
                !AssetDefinition.IsFinite(s.display.x) || !AssetDefinition.IsFinite(s.display.y) || !AssetDefinition.IsFinite(s.display.z) ||
                (!string.IsNullOrEmpty(s.owner) && s.owner.Length > 128)) return "工坊参数不完整或超出范围。";
            if (!string.IsNullOrEmpty(s.skin) && (!StaticModel.ValidId(s.skin) || !lookup(s.skin, out _))) return "工坊外观模型未就绪。";
            foreach (char value in s.contour) if (value < '1' || value > '9') return "陶器轮廓无效。";
            if (kind != 2 && s.Steps > s.Next.Length) return "工坊轨迹过长。";
            for (int i = 0; i < s.trace.Length; i += 2)
            {
                if (kind == 2)
                {
                    if (s.trace[i] < '0' || s.trace[i] > '7' || s.trace[i + 1] < '1' || s.trace[i + 1] > '9') return "陶器步骤无效。";
                }
                else if (s.trace[i] != s.Next[i / 2] || s.trace[i + 1] < '0' || s.trace[i + 1] > '4') return "纹样轨迹无效。";
            }
            if (s.done && !s.Complete || IsProduct(item.assetId) && !s.done && kind != 2) return "成品进度无效。";
            return null;
        }
    }
}
