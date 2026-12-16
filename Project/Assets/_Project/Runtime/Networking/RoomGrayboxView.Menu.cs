using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RoomGrayboxView
    {
        private enum DeskTab { Library, Work, Properties, Plan }
        private DeskTab activeTab;
        private float manualUiScale;
        private Vector2 connectionScroll;
        private string lastMessage;
        private readonly List<GrayboxAssetSpec> visibleAssets = new List<GrayboxAssetSpec>();
        private const float RowHeight = 84f;
        private const float LibraryTop = 130f;
        private static readonly Color Ink = new Color32(17, 40, 43, 250);
        private static readonly Color Jade = new Color32(24, 117, 103, 255);
        private static readonly Color Slate = new Color32(37, 65, 67, 255);
        private static readonly Color Paper = new Color32(249, 246, 233, 255);
        private static readonly Color Mist = new Color32(184, 210, 203, 255);
        private static readonly Color Amber = new Color32(255, 206, 128, 255);
        private GUIStyle titleStyle, textStyle, hintStyle, actionStyle, captionStyle, fieldStyle, promptStyle;
        private GUISkin deskSkin;
        private Texture2D buttonFill, hoverFill, activeFill, insetFill;

        private static Texture2D SolidBackground(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            return texture;
        }

        private GUIStyle TextStyle(int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            return new GUIStyle
            {
                font = interfaceFont, fontSize = size, alignment = alignment,
                clipping = TextClipping.Clip, wordWrap = true, richText = false,
                normal = { textColor = color }
            };
        }

        private void PrepareStyles()
        {
            if (deskSkin != null) return;
            deskSkin = Instantiate(GUI.skin);
            deskSkin.hideFlags = HideFlags.HideAndDontSave;
            deskSkin.font = interfaceFont;
            titleStyle = TextStyle(19, Paper);
            textStyle = TextStyle(15, Paper);
            captionStyle = TextStyle(13, Mist);
            hintStyle = TextStyle(14, Amber);
            actionStyle = TextStyle(14, Paper, TextAnchor.MiddleCenter);
            buttonFill = SolidBackground(Slate);
            hoverFill = SolidBackground(Color.Lerp(Slate, Jade, .65f));
            activeFill = SolidBackground(Jade);
            insetFill = SolidBackground(new Color32(10, 29, 32, 255));
            fieldStyle = new GUIStyle(deskSkin.textField)
            {
                font = interfaceFont, fontSize = 15, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(10, 8, 2, 2), fixedHeight = 34f, border = new RectOffset(),
                normal = { background = insetFill, textColor = Paper },
                hover = { background = buttonFill, textColor = Paper },
                focused = { background = buttonFill, textColor = Paper }
            };
            promptStyle = new GUIStyle(fieldStyle) { fixedHeight = 0, wordWrap = true, richText = false,
                padding = new RectOffset(8, 8, 6, 6), alignment = TextAnchor.UpperLeft };
            deskSkin.label = new GUIStyle(textStyle) { margin = new RectOffset(2, 2, 6, 6) };
            deskSkin.box = new GUIStyle(textStyle)
            {
                normal = { background = insetFill, textColor = Mist },
                margin = new RectOffset(3, 3, 3, 3), padding = new RectOffset(8, 8, 6, 6)
            };
            deskSkin.button = new GUIStyle(actionStyle)
            {
                name = "button", stretchWidth = true,
                padding = new RectOffset(6, 6, 7, 7), margin = new RectOffset(3, 3, 3, 3),
                normal = { background = buttonFill, textColor = Paper },
                hover = { background = hoverFill, textColor = Paper },
                active = { background = activeFill, textColor = Paper },
                onNormal = { background = activeFill, textColor = Paper },
                onHover = { background = hoverFill, textColor = Paper },
                onActive = { background = buttonFill, textColor = Paper }
            };
        }

        private static void Fill(Rect rect, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color old = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private bool ActionButton(Rect area, string label, bool highlighted = false)
        {
            Color color = highlighted ? Jade : Slate;
            if (GUI.enabled && area.Contains(Event.current.mousePosition)) color = Color.Lerp(color, Jade, 0.65f) * 1.16f;
            Fill(area, color);
            bool pressed = GUI.Button(area, GUIContent.none, GUIStyle.none);
            GUI.Label(area, label, actionStyle);
            return pressed;
        }

        private void OnGUI()
        {
            if (scriptedSmoke) return;
            PrepareStyles();
            Matrix4x4 original = GUI.matrix;
            GUISkin priorSkin = GUI.skin;
            bool enabledBefore = GUI.enabled;
            try
            {
                GUI.skin = deskSkin;
                GUI.matrix = original * Matrix4x4.Scale(new Vector3(UiScale, UiScale, 1f));
                EditorMenuLayout layout = menuLayout;
                SceneEntity selected = FindEntity(selectedEntityId);
                bool properties = selected != null && !taskObservationMode;
                if (activeTab == DeskTab.Properties && (!properties || layout.SeparateProperties)) activeTab = DeskTab.Library;
                if (Event.current.type == EventType.MouseDown && !IsPointerOverEditorUi(Event.current.mousePosition)) GUI.FocusControl(null);
                DrawTopBar(layout);
                DrawSidebar(layout, properties);
                if (layout.SeparateProperties && properties) DrawProperties(GetPropertiesDrawerRect(), true);
                DrawFeedback(layout);
                string focus = GUI.GetNameOfFocusedControl();
                textInputFocused = focus == "RoomHostAddress" || focus == "RoomPort" || focus == "RoomModelSearch" || focus == "CraftPrompt";
            }
            finally
            {
                GUI.enabled = enabledBefore;
                GUI.skin = priorSkin;
                GUI.matrix = original;
            }
        }

        private void DrawTopBar(EditorMenuLayout layout)
        {
            Rect bar = new Rect(12f, 12f, layout.Width - 24f, layout.HeaderHeight);
            Fill(bar, Ink);
            Fill(new Rect(12f, 12f, 4f, bar.height), Jade);
            bool twoLines = bar.height > 60f;
            float y = twoLines ? 63f : 22f;
            float right = bar.xMax - 10f;
            string work = visibleDocument.documentId == StreetKit.ExhibitionId ? "锦市灯会" : WorldMap.IsOpen(visibleDocument) ? "开放世界" :
                visibleDocument.templateId == JiangnanCourtyardTemplate.TemplateId ? "江南小院" : "自由庭院";
            GUI.Label(new Rect(30f, 20f, 206f, 38f), "咫尺江南  /  " + work, titleStyle);
            GUI.Label(new Rect(235f, 20f, 145f, 38f), adapter.ShowingWorldPreview ? "近区预览 · 加载中" : SaveStateLabel(), hintStyle);
            if (layout.Width >= 915f)
                GUI.Label(new Rect(385f, 20f, 170f, 38f), "场景物件  " + visibleDocument.entities.Count +
                    (WorldMap.IsOpen(visibleDocument) ? " · " + visibleDocument.tiles.Count + " 块" : " / 60"), captionStyle);
            string state = adapter.IsJoining ? "同步中" : adapter.IsConnected ? "已连接" : adapter.IsHosting ? "主持中" : adapter.IsReady ? "单机" : "已断开";
            if (ActionButton(new Rect(right - 326f, y, 112f, 34f), state + " · 联机", networkPanelExpanded))
            {
                networkPanelExpanded = !networkPanelExpanded;
                GUI.FocusControl(null);
            }
            if (ActionButton(new Rect(right - 208f, y, 64f, 34f), Mathf.RoundToInt(UiScale * 100f) + "%"))
                manualUiScale = UiScale < 1.24f ? 1.25f : UiScale < 1.49f ? 1.5f : 1f;
            GUI.enabled = CanUndoEdit;
            if (ActionButton(new Rect(right - 138f, y, 64f, 34f), "撤销")) UndoEdit();
            GUI.enabled = adapter.CanControlWork && !taskObservationMode;
            if (ActionButton(new Rect(right - 68f, y, 68f, 34f), "保存", true)) SaveWork();
            GUI.enabled = true;
        }

        private void DrawSidebar(EditorMenuLayout layout, bool properties)
        {
            Rect area = panel;
            if (sidebarCollapsed && !networkPanelExpanded)
            {
                if (ActionButton(new Rect(area.x, area.y, area.width, 68f), "展开\n菜单")) sidebarCollapsed = false;
                return;
            }
            Fill(area, Ink);
            Fill(new Rect(area.xMax - 4f, area.center.y - 26f, 3f, 52f), Mist);
            float x = area.x + 10f;
            float y = area.y + 10f;
            if (networkPanelExpanded)
            {
                GUI.Label(new Rect(x + 4f, y, area.width - 92f, 34f), "联机设置", titleStyle);
                if (ActionButton(new Rect(area.xMax - 72f, y, 60f, 34f), "返回")) networkPanelExpanded = false;
                DrawConnection(new Rect(x, y + 44f, area.width - 20f, area.height - 66f));
                return;
            }
            bool open = WorldMap.IsOpen(visibleDocument);
            bool showProperties = properties && !layout.SeparateProperties;
            int tabs = 2 + (open ? 1 : 0) + (showProperties ? 1 : 0);
            float tabWidth = (area.width - 78f) / tabs;
            if (ActionButton(new Rect(x, y, tabWidth - 4f, 34f), "模型库", activeTab == DeskTab.Library)) activeTab = DeskTab.Library;
            if (ActionButton(new Rect(x + tabWidth, y, tabWidth - 4f, 34f), "作品", activeTab == DeskTab.Work)) activeTab = DeskTab.Work;
            if (open && ActionButton(new Rect(x + 2f * tabWidth, y, tabWidth - 4f, 34f), "规划", activeTab == DeskTab.Plan)) OpenPlanning();
            if (showProperties && ActionButton(new Rect(x + (tabs - 1) * tabWidth, y, tabWidth - 4f, 34f), "属性", activeTab == DeskTab.Properties))
                activeTab = DeskTab.Properties;
            if (ActionButton(new Rect(area.xMax - 66f, y, 54f, 34f), "收起")) sidebarCollapsed = true;
            Rect body = new Rect(x, y + 44f, area.width - 20f, area.height - 66f);
            switch (activeTab)
            {
                case DeskTab.Library: DrawAssetLibrary(area); break;
                case DeskTab.Properties: DrawProperties(body, false); break;
                case DeskTab.Plan:
                    GUILayout.BeginArea(body);
                    planningScroll = GUILayout.BeginScrollView(planningScroll);
                    DrawPlanning();
                    GUILayout.EndScrollView();
                    GUILayout.EndArea();
                    break;
                case DeskTab.Work:
                    GUILayout.BeginArea(body);
                    panelScroll = GUILayout.BeginScrollView(panelScroll);
                    DrawWorkTools();
                    GUILayout.Space(10f);
                    if (GUILayout.Button(detailsExpanded ? "收起导入状态" : "模型包目录与导入状态")) detailsExpanded = !detailsExpanded;
                    if (detailsExpanded)
                    {
                        GUILayout.Label(RuntimeModels.Folder ?? "模型目录尚未初始化");
                        GUILayout.Label(adapter.ModelStatus ?? "");
                    }
                    GUILayout.EndScrollView();
                    GUILayout.EndArea();
                    break;
            }
        }

        private void DrawConnection(Rect body)
        {
            GUILayout.BeginArea(body);
            connectionScroll = GUILayout.BeginScrollView(connectionScroll);
            GUILayout.Label("主持电脑的 IPv4 地址");
            GUI.SetNextControlName("RoomHostAddress");
            hostAddress = GUILayout.TextField(hostAddress, 128, fieldStyle, GUILayout.Width(body.width - 26f));
            GUILayout.Label("端口");
            GUI.SetNextControlName("RoomPort");
            portText = GUILayout.TextField(portText, 5, fieldStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("主持")) TryRun(() => adapter.Host(ParsePort()));
            if (GUILayout.Button("加入")) TryRun(() =>
            {
                adapter.Join(hostAddress.Trim(), ParsePort());
                wasJoining = true;
            });
            if (GUILayout.Button("断开")) TryRun(adapter.StopSession);
            GUILayout.EndHorizontal();
            GUILayout.Label(adapter.Status, GUILayout.Width(body.width - 26f));
            if (RuntimeModels.Count > 0 && adapter.CanControlWork)
                GUILayout.Label(WorldMap.IsOpen(visibleDocument) ? "先共享作品引用的模型，加入端可从「自制」请求其余模型。" :
                    "主持时共享 " + RuntimeModels.Count + " 件自制模型。", GUILayout.Width(body.width - 26f));
            if (!adapter.IsReady && GUILayout.Button("保留离线副本")) TryRun(adapter.UseOfflineCopy);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private Rect GetPropertiesDrawerRect()
        {
            EditorMenuLayout layout = menuLayout;
            return new Rect(layout.Width - EditorMenuLayout.PropertyWidth - 12f, layout.ContentTop,
                EditorMenuLayout.PropertyWidth, layout.ContentHeight);
        }

        private void DrawProperties(Rect area, bool separate)
        {
            if (separate)
            {
                Fill(area, Ink);
                GUI.Label(new Rect(area.x + 16f, area.y + 8f, area.width - 88f, 34f), "物件属性", titleStyle);
                if (ActionButton(new Rect(area.xMax - 68f, area.y + 8f, 56f, 32f), "关闭")) Select(null);
                area = new Rect(area.x + 10f, area.y + 50f, area.width - 20f, area.height - 62f);
            }
            GUILayout.BeginArea(area);
            propertyScroll = GUILayout.BeginScrollView(propertyScroll);
            DrawSelectedEntityControls(area.width - 26f);
            GUILayout.BeginHorizontal();
            snapToGrid = GUILayout.Toggle(snapToGrid, "网格吸附", "Button");
            snapToAngle = GUILayout.Toggle(snapToAngle, "角度吸附", "Button");
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawAssetLibrary(Rect area)
        {
            float x = area.x + 10f;
            float y = area.y + 53f;
            GUI.SetNextControlName("RoomModelSearch");
            Rect search = new Rect(x, y, area.width - 143f, 34f);
            string query = GUI.TextField(search, assetSearchText, 128, fieldStyle);
            if (query.Length == 0 && GUI.GetNameOfFocusedControl() != "RoomModelSearch")
                GUI.Label(new Rect(x + 10f, y, search.width - 12f, 34f), "搜索名称或编号", captionStyle);
            if (ActionButton(new Rect(search.xMax + 6f, y, 55f, 34f), "清除")) query = "";
            if (query != assetSearchText) { assetSearchText = query; assetScroll = Vector2.zero; }
            GUI.enabled = adapter.CanRefreshModels && !taskObservationMode;
            if (ActionButton(new Rect(search.xMax + 67f, y, 55f, 34f), "刷新"))
            {
                TryRun(adapter.RefreshModels);
                assetScroll = Vector2.zero;
                message = adapter.ModelStatus;
            }
            GUI.enabled = true;
            float width = (area.width - 18f) / CategoryNames.Length;
            for (int index = 0; index < CategoryNames.Length; index++)
            {
                AssetLibraryCategory category = (AssetLibraryCategory)index;
                if (ActionButton(new Rect(x + index * width, y + 40f, width - 3f, 30f), CategoryNames[index], assetCategory == category))
                    SetAssetCategory(category);
            }
            List<GrayboxAssetSpec> assets = GetVisibleAssets();
            Rect viewport = new Rect(x, area.y + LibraryTop, area.width - 20f, Mathf.Max(1f, area.height - LibraryTop - 10f));
            float rowWidth = viewport.width - 20f;
            Rect content = new Rect(0f, 0f, rowWidth, Mathf.Max(viewport.height, assets.Count * RowHeight));
            assetScroll = GUI.BeginScrollView(viewport, assetScroll, content, false, true);
            if (assets.Count == 0) GUI.Label(new Rect(8f, 8f, rowWidth - 16f, 50f), "没有符合条件的模型", captionStyle);
            int first = Mathf.Max(0, Mathf.FloorToInt(assetScroll.y / RowHeight));
            int last = Math.Min(assets.Count, first + Mathf.CeilToInt(viewport.height / RowHeight) + 1);
            GUI.enabled = adapter.IsReady && !taskObservationMode;
            for (int index = first; index < last; index++)
            {
                GrayboxAssetSpec asset = assets[index];
                Rect row = new Rect(0f, index * RowHeight, rowWidth, RowHeight - 5f);
                bool hover = row.Contains(Event.current.mousePosition);
                Fill(row, hover ? Jade : Slate);
                if (asset.Id == selectedAssetId) Fill(new Rect(row.x, row.y, 3f, row.height), Amber);
                Texture image = thumbnails.Get(asset, false);
                if (image != null) GUI.DrawTexture(new Rect(8f, row.y + 8f, 63f, 63f), image, ScaleMode.ScaleToFit);
                float nameWidth = rowWidth - 90f;
                GUI.Label(new Rect(82f, row.y + 3f, nameWidth, 47f), FitName(asset.DisplayName, nameWidth), textStyle);
                string size = asset.WidthMeters.ToString("0.##") + " × " + asset.DepthMeters.ToString("0.##") + " m";
                GUI.Label(new Rect(82f, row.y + 49f, nameWidth, 24f), EditorAssetLibraryFilter.SourceLabel(asset) + "    " + size, captionStyle);
                if (GUI.Button(row, GUIContent.none, GUIStyle.none))
                {
                    GUI.FocusControl(null);
                    BeginAssetPlacement(asset);
                }
            }
            GUI.enabled = true;
            GUI.EndScrollView();
        }

        private static readonly string[] CategoryNames = { "全部", "建筑", "景观", "家具", "自制", "最近" };

        private string FitName(string name, float width)
        {
            GUIContent content = new GUIContent(name);
            if (textStyle.CalcHeight(content, width) <= 47f) return name;
            int[] offsets = System.Globalization.StringInfo.ParseCombiningCharacters(name);
            int low = 0, high = offsets.Length;
            while (low + 1 < high)
            {
                int index = (low + high) / 2;
                content.text = name.Substring(0, offsets[index]) + "…";
                if (textStyle.CalcHeight(content, width) <= 47f) low = index;
                else high = index;
            }
            return name.Substring(0, offsets[low]) + "…";
        }

        private void UpdateAssetThumbnails()
        {
            if (thumbnails == null) return;
            List<GrayboxAssetSpec> assets = GetVisibleAssets();
            int first = Mathf.Max(0, Mathf.FloorToInt(assetScroll.y / RowHeight));
            int last = Math.Min(assets.Count, first + Mathf.CeilToInt((panel.height - LibraryTop) / RowHeight) + 1);
            for (int index = first; index < last; index++) thumbnails.Get(assets[index], true);
        }

        private void DrawFeedback(EditorMenuLayout layout)
        {
            Rect bar = new Rect(12f, layout.FooterTop, layout.Width - 24f, layout.FooterHeight);
            Fill(bar, Ink);
            GUI.Label(new Rect(bar.x + 14f, bar.y + 8f, 86f, 36f), pendingAsset != null ? "放置预览" : streetVisit ? "街面观察" : taskObservationMode ? "院内观察" : "操作提示", hintStyle);
            if (ActionButton(new Rect(bar.xMax - 90f, bar.y + 10f, 80f, 34f), helpExpanded ? "收起" : "详情")) helpExpanded = !helpExpanded;
            if (message != lastMessage) { messageScroll = Vector2.zero; lastMessage = message; }
            string feedback = message ?? string.Empty;
            if (helpExpanded)
            {
                if (EditorAssetLibrary.TryGet(selectedAssetId, out GrayboxAssetSpec selected)) feedback += "\n当前模型  " + selected.DisplayName;
                feedback += "\n单击放置 · Esc 取消 · Q/E 旋转 · +/− 缩放 · Ctrl+S 保存 · Ctrl+Z 撤销";
            }
            Rect viewport = new Rect(bar.x + 100f, bar.y + 6f, bar.width - 200f, bar.height - 12f);
            GUIContent detail = new GUIContent(feedback);
            float width = viewport.width - 20f;
            Rect content = new Rect(0f, 0f, width, Mathf.Max(viewport.height, textStyle.CalcHeight(detail, width) + 2f));
            messageScroll = GUI.BeginScrollView(viewport, messageScroll, content);
            GUI.Label(content, detail, textStyle);
            GUI.EndScrollView();
        }

        private bool IsPointerOverEditorUi(Vector2 pointer)
        {
            EditorMenuLayout layout = menuLayout;
            if (pointer.y < layout.ContentTop || pointer.y >= layout.FooterTop) return true;
            Rect sidebar = panel;
            if (sidebarCollapsed && !networkPanelExpanded) sidebar.height = 68f;
            if (sidebar.Contains(pointer)) return true;
            return !taskObservationMode && layout.SeparateProperties && FindEntity(selectedEntityId) != null &&
                GetPropertiesDrawerRect().Contains(pointer);
        }
    }
}
