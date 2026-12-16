using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RoomGrayboxView
    {
        private enum PlanMode { None, Draw, Box, Move, Copy, Visit, Review, Display, PlaceProduct }
        private PlanMode planMode;
        private Vector2 planningScroll;
        private bool asphalt, elbow, streetVisit, hasStart, hasPlanPoint;
        private float roadWidth = 5, streetSpacing = 8, blockYaw;
        private int streetSide;
        private string liningAsset, planError;
        private StreetPlan draft;
        private PositionMeters planStart, planPoint, blockCenter;
        private readonly List<SceneEntity> members = new List<SceneEntity>();
        private MaterialPropertyBlock previewColor;
        private int affectedCount;

        private void OpenPlanning()
        {
            activeTab = DeskTab.Plan;
            sidebarCollapsed = false;
            planningScroll = Vector2.zero;
        }

        private void DrawPlanning()
        {
            if (streetVisit)
            {
                if (GUILayout.Button("退出街面观察")) ExitTaskObservation();
                GUILayout.Label("WASD 行走 · 右键转头 · Shift 加速 · Esc 返回");
                return;
            }
            GUI.enabled = adapter.IsReady && pendingOperation == Operation.None && pendingAsset == null;
            if (planMode != PlanMode.None || members.Count > 0)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("取消方案")) CancelPlan();
                GUI.enabled &= draft != null && planError == null && planMode == PlanMode.Review;
                if (GUILayout.Button("确认整组")) ConfirmPlan();
                GUILayout.EndHorizontal();
                GUI.enabled = adapter.IsReady && pendingOperation == Operation.None && pendingAsset == null;
                if (draft != null) GUILayout.Label(planError ?? $"{draft.edits.Count} 件 · 新增 {draft.additions.Count} 块 · 影响邻物 {affectedCount} 件");
            }
            if (members.Count > 0)
            {
                GUILayout.Label("街坊选择  ·  " + members.Count + " 件");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("移动")) BeginPlan(PlanMode.Move);
                if (GUILayout.Button("复制")) BeginPlan(PlanMode.Copy);
                if (GUILayout.Button("转 90°"))
                {
                    blockYaw = (blockYaw + 90) % 360;
                    ReviewMembers(false);
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("成组")) ReviewMembers(false);
                if (GUILayout.Button("解组")) ReviewMembers(true);
                if (GUILayout.Button("删除整组"))
                    ReviewPlan(new StreetPlan { edits = members.ConvertAll(e => e.Clone()), remove = true });
                GUILayout.EndHorizontal();
                if (members.Exists(e => StreetKit.IsRoad(e.assetId)) && GUILayout.Button($"预览改道宽至 {roadWidth:0.#} 米"))
                {
                    var road = new StreetPlan { edits = members.ConvertAll(e => e.Clone()) };
                    foreach (SceneEntity item in road.edits)
                        if (StreetKit.IsRoad(item.assetId)) item.transform.uniformScale = roadWidth / StreetKit.RoadUnit;
                    ReviewPlan(road);
                }
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("点选绘路")) BeginPlan(PlanMode.Draw);
            if (GUILayout.Button("框选街坊")) BeginPlan(PlanMode.Box);
            if (GUILayout.Button("街面观察")) BeginPlan(PlanMode.Visit);
            GUILayout.EndHorizontal();
            GUILayout.Space(6);
            GUILayout.Label("路网与沿街布置", titleStyle);
            GUI.enabled &= planMode == PlanMode.None || planMode == PlanMode.Draw;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(asphalt ? "柏油路" : "青石路")) asphalt = !asphalt;
            if (GUILayout.Button(elbow ? "直角转弯" : "直线")) elbow = !elbow;
            if (GUILayout.Button(streetSide == 0 ? "双侧" : streetSide < 0 ? "左侧" : "右侧"))
                streetSide = streetSide == 1 ? -1 : streetSide + 1;
            GUILayout.EndHorizontal();
            roadWidth = MeterControl("路宽", roadWidth, 2, 8, .5f);
            streetSpacing = MeterControl("间距", streetSpacing, 1, 40, 1);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("仅道路")) liningAsset = null;
            if (GUILayout.Button("店铺")) liningAsset = asphalt ? StreetKit.Tower : StreetKit.Shop;
            if (GUILayout.Button("树木")) liningAsset = StreetKit.Tree;
            if (GUILayout.Button("灯具")) liningAsset = StreetKit.Lamp;
            GUILayout.EndHorizontal();
            SceneEntity selected = FindEntity(selectedEntityId);
            if (selected != null && !StreetKit.IsRoad(selected.assetId) && !Workshop.IsProduct(selected.assetId) &&
                GUILayout.Button("沿街排列当前选中模型")) liningAsset = selected.assetId;
            GUILayout.Label(EditorAssetLibrary.TryGet(liningAsset, out GrayboxAssetSpec spec) ? "沿街  ·  " + spec.DisplayName : "沿街  ·  仅道路");
            GUI.enabled = true;
            GUILayout.Label("点选两端或拖动，靠近路口自动吸附。\nEnter 确认 · Esc 取消");
            GUI.enabled = adapter.IsReady && planMode == PlanMode.None;
            GUILayout.Space(6);
            GUILayout.Label("现场反馈", titleStyle);
            int pins = 0;
            foreach (SceneEntity entity in visibleDocument.entities)
            {
                if (!StreetKit.IsPin(entity.assetId) || !EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec pin)) continue;
                ++pins;
                PositionMeters p = entity.transform.positionMeters;
                if (GUILayout.Button($"{pin.DisplayName}   {p.x:0.#}, {p.z:0.#} m")) FocusPin(entity);
            }
            if (pins == 0) GUILayout.Label("暂无现场标记");
            DrawWorkshopList();
            GUI.enabled = true;
        }

        private static float MeterControl(string label, float value, float minimum, float maximum, float step)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}   {value:0.#} m");
            if (GUILayout.Button("−", GUILayout.Width(55))) value -= step;
            if (GUILayout.Button("+", GUILayout.Width(55))) value += step;
            GUILayout.EndHorizontal();
            return Mathf.Clamp(value, minimum, maximum);
        }

        private void FocusPin(SceneEntity pin)
        {
            PositionMeters p = pin.transform.positionMeters;
            cameraTarget = new Vector3(p.x, 0, p.z);
            cameraDistance = 11;
            UpdateCamera();
            Select(pin.entityId);
            message = "已定位现场反馈。可移动周边物件，请现场玩家复核后关闭标记。";
        }

        private void SelectBlock(SceneEntity source)
        {
            CancelPlan();
            foreach (SceneEntity entity in visibleDocument.entities)
                if (entity.entityId == source.entityId || !string.IsNullOrEmpty(source.groupId) && entity.groupId == source.groupId)
                    members.Add(entity.Clone());
            FinishSelection();
        }

        private void FinishSelection()
        {
            OpenPlanning();
            planMode = PlanMode.None;
            blockCenter = default;
            blockYaw = 0;
            foreach (SceneEntity member in members)
            {
                blockCenter.x += member.transform.positionMeters.x / members.Count;
                blockCenter.z += member.transform.positionMeters.z / members.Count;
            }
            message = members.Count == 0 ? "范围内没有可编辑物件。" : $"已选 {members.Count} 件，选择移动、复制或成组。";
            UpdateCamera();
        }

        private void BeginPlan(PlanMode mode)
        {
            StopExtending();
            if (mode != PlanMode.Move && mode != PlanMode.Copy) { members.Clear(); blockYaw = 0; }
            draft = null;
            hasStart = hasPlanPoint = false;
            planMode = mode;
            UpdateCamera();
            message = mode == PlanMode.Draw ? "单击起点，移动鼠标预览道路及地块。" : mode == PlanMode.Box ?
                "单击对角两点框选街坊，也可按住拖动。" : mode == PlanMode.Visit ? "点击地面选择站位。" : "点击街坊新中心预览。";
        }

        private void CancelPlan()
        {
            bool reset = planMode != PlanMode.None;
            planMode = PlanMode.None;
            members.Clear();
            draft = null;
            hasPlanPoint = hasStart = false;
            if (reset && !taskObservationMode) UpdateCamera();
        }

        private void ProcessPlanPointer()
        {
            if (planMode == PlanMode.Review) return;
            if (!TryPlacementPlane(Camera.main.ScreenPointToRay(Input.mousePosition), 0, out Vector3 floor)) return;
            var point = new PositionMeters(SnapPosition(floor.x), 0, SnapPosition(floor.z));
            bool snapped = false;
            if (planMode == PlanMode.Draw) point = StreetPlan.Snap(visibleDocument, point, out snapped);
            bool click = Input.GetMouseButtonDown(0);
            if (planMode == PlanMode.Display || planMode == PlanMode.PlaceProduct)
            {
                if (click) PlaceCraft(point, Camera.main.ScreenPointToRay(Input.mousePosition));
                return;
            }
            if (planMode == PlanMode.Visit)
            {
                if (click) EnterStreet(point);
                return;
            }
            if ((planMode == PlanMode.Draw || planMode == PlanMode.Box) && !hasStart)
            {
                if (click) { hasStart = true; planStart = point; }
                return;
            }
            bool dragEnd = Input.GetMouseButtonUp(0) && hasStart &&
                (Mathf.Abs(point.x - planStart.x) > .5f || Mathf.Abs(point.z - planStart.z) > .5f);
            if (!click && !dragEnd && hasPlanPoint && point.x == planPoint.x && point.z == planPoint.z) return;
            hasPlanPoint = true;
            planPoint = point;
            if (planMode == PlanMode.Box)
            {
                if (click || dragEnd) SelectRectangle(planStart, point);
                return;
            }
            try
            {
                StreetPlan proposal = planMode == PlanMode.Draw ? PlanRoad(planStart, point) :
                    StreetPlan.Transform(members, blockCenter, point, blockYaw, planMode == PlanMode.Copy);
                PreviewPlan(proposal);
                if (planError == null && (click || dragEnd)) planMode = PlanMode.Review;
                message = planError ?? (snapped ? "已吸附 · " : "") + $"{draft.edits.Count} 件 · 新铺 {draft.additions.Count} 块 · " +
                    (planMode == PlanMode.Review ? "Enter 确认，Esc 取消" : "单击锁定预览");
            }
            catch (ArgumentException ex) { draft = null; message = ex.Message; }
        }

        private void SelectRectangle(PositionMeters a, PositionMeters b)
        {
            members.Clear();
            foreach (SceneEntity entity in visibleDocument.entities)
            {
                PositionMeters p = entity.transform.positionMeters;
                if (p.x >= Mathf.Min(a.x, b.x) && p.x <= Mathf.Max(a.x, b.x) &&
                    p.z >= Mathf.Min(a.z, b.z) && p.z <= Mathf.Max(a.z, b.z)) members.Add(entity.Clone());
            }
            FinishSelection();
        }

        private StreetPlan PlanRoad(PositionMeters start, PositionMeters end)
        {
            var plan = new StreetPlan();
            string material = asphalt ? StreetKit.Avenue : StreetKit.Road;
            string group = Guid.NewGuid().ToString("N");
            if (elbow && Mathf.Abs(start.x - end.x) >= .5f && Mathf.Abs(start.z - end.z) >= .5f)
            {
                var corner = new PositionMeters(end.x, 0, start.z);
                plan.Road(start, corner, roadWidth, material, liningAsset, streetSpacing, streetSide, group);
                plan.Place(asphalt ? StreetKit.Crossing : StreetKit.Square, corner.x, corner.z, 0, group,
                    asphalt ? Mathf.Max(.5f, roadWidth / 6) : Mathf.Max(.4f, roadWidth / 10));
                start = corner;
            }
            plan.Road(start, end, roadWidth, material, liningAsset, streetSpacing, streetSide, group);
            plan.AddIntersections(visibleDocument);
            return plan;
        }

        private void ReviewMembers(bool ungroup)
        {
            ReviewPlan(StreetPlan.Transform(members, blockCenter, blockCenter, blockYaw, false, ungroup));
        }

        private void ReviewPlan(StreetPlan proposal)
        {
            planMode = PlanMode.Review;
            PreviewPlan(proposal);
            UpdateCamera();
            message = planError ?? $"预览 {draft.edits.Count} 件，Enter 确认，Esc 取消。";
        }

        private void PreviewPlan(StreetPlan proposal)
        {
            draft = proposal;
            planError = draft.PrepareTiles(visibleDocument);
            affectedCount = 0;
            if (planError != null || draft.remove) return;
            foreach (SceneEntity item in draft.edits)
            {
                if (!EditorAssetLibrary.Catalog.TryGet(item.assetId, out AssetDefinition asset)) continue;
                if (placementRules.GetOverlapWarning(asset, item.transform, visibleDocument.entities, item.entityId) != null) affectedCount++;
            }
        }

        private void ConfirmPlan()
        {
            if (planMode != PlanMode.Review || draft == null || planError != null || !adapter.IsReady) return;
            TryRun(() =>
            {
                CommandResult result = adapter.BuildPlan(draft);
                if (result != null && !result.accepted) { message = result.reason; return; }
                message = result == null ? "方案已交主机确认。" : $"已提交 {draft.edits.Count} 件，Ctrl+Z 可撤销整组。";
                CancelPlan();
            });
        }

        private void DrawPlanPreview()
        {
            if (planMode == PlanMode.None && (members.Count == 0 || activeTab != DeskTab.Plan)) return;
            if (previewColor == null) previewColor = new MaterialPropertyBlock();
            void Highlight(Vector3 center, Vector3 size, float yaw, Color color)
            {
                previewColor.SetColor("_Color", color);
                previewColor.SetColor("_BaseColor", color);
                Graphics.DrawMesh(referenceMesh, Matrix4x4.TRS(center - RenderOrigin, Quaternion.Euler(0, yaw, 0), size),
                    referenceMaterial, 0, Camera.main, 0, previewColor, false, false);
            }
            if (planMode == PlanMode.Box && hasPlanPoint)
            {
                float x = (planStart.x + planPoint.x) / 2, z = (planStart.z + planPoint.z) / 2;
                foreach (PositionMeters p in new[] { planStart, planPoint })
                {
                    Highlight(new Vector3(x, .19f, p.z), new Vector3(Mathf.Abs(planStart.x - planPoint.x), .06f, .12f), 0, Amber);
                    Highlight(new Vector3(p.x, .19f, z), new Vector3(.12f, .06f, Mathf.Abs(planStart.z - planPoint.z)), 0, Amber);
                }
            }
            if (draft != null)
                foreach (WorldTile tile in draft.additions)
                    Highlight(new Vector3(WorldMap.Center(tile.x), -.01f, WorldMap.Center(tile.z)), new Vector3(9.82f, .04f, 9.82f), 0, Slate);
            foreach (SceneEntity item in draft?.edits ?? members)
            {
                if (!EditorAssetLibrary.TryGet(item.assetId, out GrayboxAssetSpec asset)) continue;
                EntityTransform pose = item.transform;
                PositionMeters p = pose.positionMeters;
                bool road = StreetKit.IsRoad(item.assetId);
                float height = asset.HeightMeters * pose.uniformScale;
                Color tint = draft == null ? Amber : planError != null || draft.remove ? new Color(.9f, .22f, .1f) :
                    road ? new Color(.1f, .63f, .55f) : new Color(.86f, .62f, .22f);
                Highlight(new Vector3(p.x, p.y + height + .15f, p.z), new Vector3(asset.WidthMeters * pose.uniformScale,
                    .08f, asset.DepthMeters * pose.DepthScale), pose.yawDegrees, tint);
            }
        }

        private void EnterStreet(PositionMeters feet)
        {
            if (VisitorSafety.ValidateStandingPosition(EditorAssetLibrary.Catalog, visibleDocument.entities, feet, visibleDocument) != null)
            {
                message = "此处有障碍或未铺地，请选可站立的空地。";
                return;
            }
            CancelPlan();
            Select(null);
            streetVisit = taskObservationMode = true;
            sidebarCollapsed = true;
            taskObservationCamera = Camera.main;
            taskObservationCamera.ResetProjectionMatrix();
            lastViewArea = default;
            taskObservationPitch = taskObservationYaw = 0;
            cameraTarget = new Vector3(feet.x, 0, feet.z);
            cameraDistance = 14;
            RefreshStage();
            taskObservationCamera.transform.SetPositionAndRotation(cameraTarget - RenderOrigin + Vector3.up * 1.6f, Quaternion.identity);
            adapter.UpdateVisitorPose(true, feet);
            message = "WASD 行走 · 右键转头 · Shift 加速 · Esc 返回规划";
        }

        private void MoveStreetObserver(Vector3 delta)
        {
            PositionMeters feet = GardenTraversal.Slide(EditorAssetLibrary.Catalog, visibleDocument.entities,
                new PositionMeters(cameraTarget.x, 0, cameraTarget.z), new PositionMeters(delta.x, 0, delta.z), out bool blocked, visibleDocument);
            cameraTarget = new Vector3(feet.x, 0, feet.z);
            if (WorldStage.TileCenter(cameraTarget) != stageCenter) RefreshStage();
            taskObservationCamera.transform.position = cameraTarget - RenderOrigin + Vector3.up * 1.6f;
            if (adapter.IsReady) adapter.UpdateVisitorPose(true, feet);
            message = blocked ? "前方受阻，请换个方向。" : "WASD 行走 · 右键转头 · Shift 加速 · Esc 返回规划";
        }
    }
}
