using System;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.XR
{
    public sealed partial class PicoGardenRoomView
    {
        private string workshopId;
        private string nearbyPrompt;
        private int craftButtonVersion = -1;
        private double pauseRetryAt;
        private static readonly string[] PotteryActions = { "上一段", "下一段", "转陶坯", "收窄", "放宽", "换釉色", "换器型", "轮廓提示", "完成展示" };
        private static readonly string[] FestivalActions = { "日轮", "山岚", "双菱", "观演模式", "换路线", "换旗序", "鼓速", "文化线索", "领取旗帜" };

        private bool InRange(SceneEntity item)
        {
            if (!fullScaleMode || item?.craft == null || trackingCamera == null) return false;
            return Workshop.DistanceSquared(item, ToGardenMeters(trackingCamera.transform.position)) <= item.craft.Radius * item.craft.Radius;
        }

        private bool FocusCraft(string id)
        {
            SceneEntity item = FindEntity(id);
            if (item?.craft == null || item.craft.kind == 0) return false;
            if (!InRange(item)) { message = "请靠近至 " + item.craft.range + " 米内。"; return true; }
            if (Workshop.IsProduct(item.assetId) && item.assetId != Workshop.Pot)
            {
                message = item.craft.Title + " · 成品，返回沙盘可复制与移动。";
                return true;
            }
            SceneEntity prior = FindEntity(workshopId);
            if (prior != null && prior.entityId != id && prior.craft?.owner == adapter.ClientId)
            {
                message = "请先暂停当前工坊。";
                return true;
            }
            workshopId = id;
            craftButtonVersion = -1;
            RecallPanelToCurrentView();
            SetPanelVisible(true);
            SetMenuPage(7);
            message = item.craft.prompt;
            return true;
        }

        private void RefreshWorkshop()
        {
            if (!fullScaleMode || !adapter.IsReady || trackingCamera == null)
            {
                nearbyPrompt = workshopId = null;
                return;
            }
            SceneEntity item = FindEntity(workshopId);
            if (item?.craft != null && !InRange(item))
            {
                if (Time.unscaledTimeAsDouble >= pauseRetryAt) LeaveWorkshop();
                return;
            }
            if (item?.craft == null)
            {
                item = Workshop.Closest(currentDocument, ToGardenMeters(trackingCamera.transform.position));
                if (item == null) { nearbyPrompt = workshopId = null; return; }
                workshopId = item.entityId;
                craftButtonVersion = -1;
            }
            if (nearbyPrompt != item.entityId)
            {
                nearbyPrompt = item.entityId;
                message = item.craft.prompt + " · 右扳机点互动台或打开第八页。";
                if (item.craft.autoStart && string.IsNullOrEmpty(item.craft.owner) && !item.craft.done)
                {
                    FocusCraft(item.entityId);
                    WorkshopButton("craft_enter");
                }
            }
            if (menuPageIndex >= 7 && craftButtonVersion != item.entityVersion) UpdateWorkshopButtons();
        }

        private void LeaveWorkshop()
        {
            SceneEntity item = FindEntity(workshopId);
            if (adapter.IsReady && item?.craft?.owner == adapter.ClientId)
            {
                pauseRetryAt = Time.unscaledTimeAsDouble + .4;
                try
                {
                    CommandResult result = adapter.Craft(item, CraftAction.Pause);
                    if (result == null || !result.accepted) return;
                }
                catch (Exception ex) { message = ex.Message; return; }
            }
            workshopId = nearbyPrompt = null;
            craftButtonVersion = -1;
        }

        private void UpdateWorkshopButtons()
        {
            SceneEntity item = FindEntity(workshopId);
            WorkshopState s = item?.craft;
            craftButtonVersion = item?.entityVersion ?? -1;
            for (int i = 0; i < 9; i++)
            {
                TextMesh label = buttonLabels["craft_" + i];
                label.text = s?.kind == 2 ? PotteryActions[i] : s?.kind == 3 ? FestivalActions[i] : "点 " + (i + 1);
                bool cue = s != null && s.kind != 2 && i == s.NextPoint;
                label.color = cue ? new Color(1, .77f, .28f) : Color.white;
            }
            buttonLabels["craft_glide"].text = s?.kind == 3 ? s.glide ? "切定点" : "切缓行" : "观演模式";
        }

        private void WorkshopButton(string action)
        {
            if (action == "craft_help")
            {
                message = "入场靠近工坊，开始后切到现场制作。暂停可交接，完成后在沙盘布置成品。";
                return;
            }
            if (!fullScaleMode || !adapter.IsReady) { message = "入场后靠近工作台或节庆鼓。"; return; }
            SceneEntity item = FindEntity(workshopId);
            if (item?.craft == null || action == "craft_find")
                item = Workshop.Closest(currentDocument, ToGardenMeters(trackingCamera.transform.position));
            if (!InRange(item)) { message = "附近没有互动点，请靠近绣架、陶轮或节庆鼓。"; return; }
            if (action == "craft_find") { FocusCraft(item.entityId); return; }
            workshopId = item.entityId;
            WorkshopState s = item.craft;
            if (action == "craft_tools" || action == "craft_operate") { SetMenuPage(action == "craft_tools" ? 7 : 8); return; }
            int value = 0;
            CraftAction step;
            switch (action)
            {
                case "craft_enter": step = CraftAction.Start; break;
                case "craft_pause": step = CraftAction.Pause; break;
                case "craft_finish": step = CraftAction.Finish; break;
                case "craft_palette":
                case "craft_color": step = CraftAction.Color; break;
                case "craft_pattern": step = s.kind == 3 ? CraftAction.Order : CraftAction.Pattern; break;
                case "craft_back":
                case "craft_undo": step = CraftAction.Back; break;
                case "craft_reset": step = CraftAction.Reset; break;
                case "craft_hint": step = CraftAction.Hint; break;
                case "craft_glide": step = CraftAction.Comfort; break;
                default:
                    if (!int.TryParse(action.Substring(6), out value) || value < 0 || value > 8) return;
                    if (s.kind == 1) step = CraftAction.Stitch;
                    else if (s.kind == 2)
                    {
                        step = new[] { CraftAction.Section, CraftAction.Section, CraftAction.Rotate, CraftAction.Narrow,
                            CraftAction.Widen, CraftAction.Color, CraftAction.Pattern, CraftAction.Hint, CraftAction.Finish }[value];
                        if (value == 0) value = -1;
                    }
                    else
                    {
                        if (value == 7) { message = Workshop.Clue(s); return; }
                        step = new[] { CraftAction.Beat, CraftAction.Beat, CraftAction.Beat, CraftAction.Comfort,
                            CraftAction.Route, CraftAction.Order, CraftAction.Tempo, CraftAction.Hint, CraftAction.Finish }[value];
                    }
                    break;
            }
            if (step == CraftAction.Comfort && s.kind != 3) { message = "观演模式适用于节庆鼓。"; return; }
            try
            {
                UpdateVisitorRegistration(false, true);
                CommandResult result = adapter.Craft(item, step, value);
                if (result != null && !result.accepted) { message = result.reason; return; }
                if (step == CraftAction.Start) SetMenuPage(8);
                if (step == CraftAction.Finish || step == CraftAction.Pause || step == CraftAction.Reset) SetMenuPage(7);
                UpdateWorkshopButtons();
                message = result == null ? "正在同步进度。" : step == CraftAction.Finish ? "作品已确认，可回到沙盘布置。" : result.entity.craft.Status;
            }
            catch (Exception ex) { message = ex.Message; }
        }

        private bool TryGlide(bool canMove, Vector2 stick, float elapsed)
        {
            if (!canMove || menuPageIndex != 8 || !panelObject.activeSelf || suppressInputUntilReleased ||
                pendingWorkAction != null || pendingHostEntry != null || Mathf.Abs(stick.x) <= stickDeadzone) return false;
            SceneEntity station = FindEntity(workshopId);
            if (station?.assetId != Workshop.Parade || !station.craft.glide || station.craft.owner != adapter.ClientId ||
                !InRange(station)) return false;
            // Hold to follow the procession. Preserve head rotation, tracking scale and the menu's world pose.
            Vector3 direction = Quaternion.Euler(0, station.transform.yawDegrees, 0) * Vector3.right;
            Vector3 delta = direction * (Mathf.Clamp(stick.x, -1, 1) * .24f * Mathf.Clamp(elapsed, 0, .05f));
            PositionMeters next = ToGardenMeters(trackingCamera.transform.position + delta);
            if (Workshop.DistanceSquared(station, next) > station.craft.Radius * station.craft.Radius) return true;
            if (walkMotor.Move(delta)) ShowWalkBoundaryHint();
            return true;
        }
    }
}
