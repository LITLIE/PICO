using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RoomGrayboxView
    {
        private string craftTarget, promptTarget, promptText;
        private bool showSkins;
        private float paradeOffset;

        private void UpdateParadeView()
        {
            if (taskObservationMode || planMode != PlanMode.None || Camera.main == null) return;
            SceneEntity item = FindEntity(selectedEntityId);
            bool glide = item?.assetId == Workshop.Parade && item.craft.glide && item.craft.owner == adapter.ClientId;
            if (!glide && paradeOffset == 0) return;
            float target = glide ? Mathf.Clamp((item.craft.Steps - 2.5f) * .16f, -.4f, .4f) : 0;
            float next = Mathf.MoveTowards(paradeOffset, target, Time.unscaledDeltaTime * .24f);
            if (next == paradeOffset) return;
            paradeOffset = next;
            UpdateCamera();
        }

        private void DrawWorkshopList()
        {
            GUILayout.Space(8);
            GUILayout.Label("工坊与作品", titleStyle);
            GUILayout.BeginHorizontal();
            foreach (string id in new[] { Workshop.Loom, Workshop.Wheel, Workshop.Parade })
                if (GUILayout.Button(id == Workshop.Loom ? "放绣架" : id == Workshop.Wheel ? "放陶轮" : "放节庆鼓"))
                {
                    placeOnSelectedSupportSurface = false;
                    if (EditorAssetLibrary.TryGet(id, out GrayboxAssetSpec spec)) BeginAssetPlacement(spec);
                }
            GUILayout.EndHorizontal();
            foreach (SceneEntity item in visibleDocument.entities)
            {
                WorkshopState s = item.craft;
                if (s == null || s.kind == 0 || !EditorAssetLibrary.TryGet(item.assetId, out GrayboxAssetSpec spec)) continue;
                bool product = Workshop.IsProduct(item.assetId);
                GUILayout.BeginHorizontal();
                string caption = product ? s.Title : s.done ? "已完成" : s.Status;
                if (GUILayout.Button(spec.DisplayName + " · " + caption)) FocusWorkshop(item);
                if (product && GUILayout.Button("再布置", GUILayout.Width(76))) BeginCraftPlacement(item, true);
                GUILayout.EndHorizontal();
            }
        }

        private void FocusWorkshop(SceneEntity item)
        {
            CancelPlan();
            var p = item.transform.positionMeters;
            float height = item.assetId == Workshop.Pot ? .32f : Workshop.IsProduct(item.assetId) ? 1.72f : item.assetId == Workshop.Parade ? 1.54f : 1.25f;
            cameraTarget = new Vector3(p.x, p.y + height, p.z);
            cameraDistance = item.assetId == Workshop.Pot ? 1.35f : item.assetId == Workshop.Parade ? 2.15f : 2.65f;
            cameraYaw = item.transform.yawDegrees;
            Select(item.entityId);
            UpdateCamera();
            message = Workshop.IsProduct(item.assetId) ? "成品可移动、转向或在新位置布置副本。" : item.craft.prompt;
        }

        private void DrawCraftControls(SceneEntity item, float contentWidth)
        {
            WorkshopState s = item.craft;
            bool own = s.owner == adapter.ClientId;
            bool busy = !string.IsNullOrEmpty(s.owner) && !own;
            bool product = Workshop.IsProduct(item.assetId);
            bool enabledBefore = GUI.enabled;
            bool canEdit = enabledBefore && adapter.IsReady && pendingOperation == Operation.None && pendingAsset == null && planMode == PlanMode.None;
            GUILayout.Label(s.Title + " · " + Workshop.Colors[s.color], titleStyle);
            GUILayout.Label(s.Status + (busy ? " · 对方操作中" : own ? " · 本人操作中" : s.done ? " · 已完成" : " · 可接手"));
            GUI.enabled = canEdit;
            if (product && GUILayout.Button("在新位置布置副本")) BeginCraftPlacement(item, true);
            if (product && item.assetId != Workshop.Pot) { GUI.enabled = enabledBefore; return; }
            void Button(string label, CraftAction action, int value = 0)
            {
                if (GUILayout.Button(label)) SubmitCraft(item, action, value);
            }
            if (s.kind == 1) Button(s.hint ? "收起轮廓提示" : "提示下一段轮廓", CraftAction.Hint);
            if (s.kind == 2) Button(s.hint ? "收起分段提示" : "标出当前轮廓段", CraftAction.Hint);
            GUI.enabled = canEdit && !busy;
            GUILayout.BeginHorizontal();
            if (own) Button("暂停交接", CraftAction.Pause);
            else if (!s.done || product) Button(s.Steps > 0 ? "继续制作" : "开始制作", CraftAction.Start);
            if (!product) Button("重置练习", CraftAction.Reset);
            GUILayout.EndHorizontal();
            if (s.kind != 3)
            {
                GUILayout.BeginHorizontal();
                if (!product && s.Steps == 0) Button(s.kind == 1 ? "更换纹样" : "更换器型", CraftAction.Pattern);
                Button(s.kind == 1 ? "更换线色" : "更换釉色", CraftAction.Color);
                GUILayout.EndHorizontal();
            }
            if (s.kind == 3)
            {
                GUILayout.BeginHorizontal();
                Button("换路线", CraftAction.Route);
                Button("鼓速", CraftAction.Tempo);
                if (s.Steps == 0) Button("换旗序", CraftAction.Order);
                GUILayout.EndHorizontal();
                Button(s.theme == 0 ? "沿途线索 · 草原盛会" : "沿途线索 · 音乐与诗歌", CraftAction.Theme);
                GUILayout.Label(Workshop.FlagSequence(s), GUILayout.Width(contentWidth));
            }
            if (own)
            {
                if (s.kind == 1)
                {
                    for (int row = 0; row < 3; row++)
                    {
                        GUILayout.BeginHorizontal();
                        for (int column = 0; column < 3; ++column)
                        {
                            int index = row * 3 + column;
                            Color tint = GUI.backgroundColor;
                            if (index == s.NextPoint) GUI.backgroundColor = Amber;
                            Button((index + 1).ToString(), CraftAction.Stitch, index);
                            GUI.backgroundColor = tint;
                        }
                        GUILayout.EndHorizontal();
                    }
                }
                else if (s.kind == 2)
                {
                    GUILayout.BeginHorizontal();
                    Button("上一段", CraftAction.Section, -1);
                    Button("下一段", CraftAction.Section, 1);
                    Button("转陶坯", CraftAction.Rotate);
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    Button("收窄", CraftAction.Narrow);
                    Button("放宽", CraftAction.Widen);
                    GUILayout.EndHorizontal();
                }
                else
                {
                    Button(s.glide ? "缓行中 · 切定点" : "定点观演 · 切缓行", CraftAction.Comfort);
                    GUILayout.Label(Workshop.Clue(s));
                    GUILayout.BeginHorizontal();
                    for (int i = 0; i < 3; ++i) Button(Workshop.EmblemNames[i], CraftAction.Beat, i);
                    GUILayout.EndHorizontal();
                }
                GUILayout.BeginHorizontal();
                GUI.enabled &= s.Steps > 0;
                Button("撤回一步", CraftAction.Back);
                GUI.enabled &= s.Complete;
                Button(product ? "确认修改" : "完成并展示", CraftAction.Finish);
                GUILayout.EndHorizontal();
            }
            GUI.enabled = canEdit && !busy && adapter.CanControlWork;
            if (!product)
            {
                GUILayout.Label("互动点设置", titleStyle);
                GUILayout.BeginHorizontal();
                Button("范围 " + s.range + " m", CraftAction.Range);
                Button(s.autoStart ? "靠近启动" : "手动启动", CraftAction.StartMode);
                GUILayout.EndHorizontal();
                if (item.entityId != promptTarget)
                {
                    promptTarget = item.entityId;
                    promptText = s.prompt;
                    showSkins = false;
                }
                float promptHeight = Mathf.Max(40f, promptStyle.CalcHeight(new GUIContent(promptText), contentWidth));
                GUI.SetNextControlName("CraftPrompt");
                promptText = GUILayout.TextArea(promptText ?? "", 48, promptStyle, GUILayout.Width(contentWidth),
                    GUILayout.Height(promptHeight)).Replace("\r", "").Replace("\n", "");
                if (GUILayout.Button("应用接近提示")) SubmitCraft(item, CraftAction.Prompt, 0, promptText);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("指定展示位置")) BeginCraftPlacement(item, false);
                if (s.hasDisplay) Button("恢复默认", CraftAction.Display);
                GUILayout.EndHorizontal();
                if (GUILayout.Button(showSkins ? "收起外观" : "绑定自制模型外观"))
                {
                    showSkins = !showSkins;
                    if (showSkins) TryRun(adapter.RequestModelLibrary);
                }
                if (showSkins)
                {
                    Button("恢复内置外观", CraftAction.Skin);
                    foreach (GrayboxAssetSpec asset in EditorAssetLibrary.Items)
                        if (StaticModel.ValidId(asset.Id) && adapter.CanUseAsset(asset.Id) &&
                            GUILayout.Button(asset.DisplayName + " · " + EditorAssetLibraryFilter.SourceLabel(asset)))
                            SubmitCraft(item, CraftAction.Skin, 0, asset.Id);
                }
            }
            GUI.enabled = enabledBefore;
        }

        private void SubmitCraft(SceneEntity item, CraftAction action, int value = 0, string text = null, PositionMeters point = default)
        {
            TryRun(() =>
            {
                CommandResult result = adapter.Craft(item, action, value, text, point);
                if (result == null) { message = "等待主持端确认。"; return; }
                if (!result.accepted) { message = result.reason; return; }
                message = action == CraftAction.Finish ? "已确认成品，可从规划页再次布置。" :
                    action == CraftAction.Pause ? "已暂停，其他参与者可接手。" : result.entity.craft.Status;
            });
        }

        private void BeginCraftPlacement(SceneEntity item, bool copy)
        {
            craftTarget = item.entityId;
            cameraDistance = Mathf.Max(15, cameraDistance);
            BeginPlan(copy ? PlanMode.PlaceProduct : PlanMode.Display);
            message = "点击展示位置，陶器也可放到展示台上。Esc 取消。";
        }

        private void PlaceCraft(PositionMeters point, Ray ray)
        {
            SceneEntity item = FindEntity(craftTarget);
            bool copy = planMode == PlanMode.PlaceProduct;
            if (item?.craft == null) { CancelPlan(); message = "原作品已变化。"; return; }
            if (item.craft.kind == 2 && Physics.Raycast(ray, out RaycastHit hit))
            {
                EditableEntityView support = hit.collider.GetComponentInParent<EditableEntityView>();
                SceneEntity surface = support == null ? null : FindEntity(support.EntityId);
                if (surface != null && EditorAssetLibrary.Catalog.TryGet(surface.assetId, out AssetDefinition asset) &&
                    (asset.TopSupportSurface & (PlacementSurfaceMask.Stone | PlacementSurfaceMask.Timber)) != 0)
                {
                    point = surface.transform.positionMeters;
                    point.y += asset.HeightMeters * surface.transform.uniformScale;
                }
            }
            EntityTransform pose = item.transform.Clone();
            pose.positionMeters = point;
            if (!copy) pose.uniformScale = item.craft.kind == 2 ? .85f : 1;
            string error = Validate(Workshop.Product(item.craft.kind), pose);
            if (error != null) { message = error; return; }
            CancelPlan();
            if (copy) TryRun(() => Select(adapter.Duplicate(item, pose)));
            else SubmitCraft(item, CraftAction.Display, 1, null, point);
        }
    }
}
