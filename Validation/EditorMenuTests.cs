using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class EditorMenuTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            CheckShortAndLongButtonGestures();
            CheckReleaseFrameRecall();
            CheckResponsiveLayouts();
            passed.Add("EditorMenu: short toggle, single long recall, release gating, cancel, and responsive panel geometry");
            return passed;
        }

        private static void CheckShortAndLongButtonGestures()
        {
            MenuPrimaryButton button = new MenuPrimaryButton();
            Require(button.Sample(false, 0d) == MenuGesture.None, "An idle input sample produced a menu action.");
            Require(button.Sample(true, 1d) == MenuGesture.None && button.IsHeld, "A short press started an action before release.");
            Require(button.Sample(true, 1.2d) == MenuGesture.None, "A short hold toggled the menu before release.");
            Require(button.Sample(false, 1.25d) == MenuGesture.Toggle && !button.IsHeld,
                "Releasing a short press did not produce one toggle.");
            Require(button.Sample(false, 1.3d) == MenuGesture.None, "A repeated release produced a second toggle.");

            Require(button.Sample(true, 2d) == MenuGesture.None, "A second press did not start cleanly.");
            Require(button.Sample(true, 2.62d) == MenuGesture.Recall && button.IsHeld,
                "A long press did not produce exactly one recall event.");
            Require(button.Sample(true, 2.8d) == MenuGesture.None && button.Sample(false, 2.81d) == MenuGesture.None,
                "Holding or releasing after recall produced a second gesture.");
            Require(button.Sample(true, 3d) == MenuGesture.None && button.Sample(false, 3.1d) == MenuGesture.Toggle,
                "A new short press after a long recall was suppressed or misclassified.");

            button.Sample(true, 4d);
            button.Cancel();
            Require(!button.IsHeld && button.Sample(false, 4.8d) == MenuGesture.None,
                "Resetting an interrupted gesture allowed a stale release to toggle the menu.");
        }

        private static void CheckReleaseFrameRecall()
        {
            MenuPrimaryButton button = new MenuPrimaryButton();
            button.Sample(true, 10d);
            Require(button.Sample(false, 10.7d) == MenuGesture.Recall,
                "A frame that first samples the button after a long hold was mistaken for a short press.");
            Require(button.Sample(false, 10.71d) == MenuGesture.None, "The release-frame recall fired twice.");
        }

        private static void CheckResponsiveLayouts()
        {
            (float width, float height, float scale)[] displays =
            {
                (1000f, 660f, 1.5f), (1280f, 720f, 1f), (1366f, 768f, 1f), (1366f, 768f, 1.25f),
                (1920f, 1080f, 1f), (1920f, 1080f, 1.5f), (2560f, 1440f, 1f)
            };
            foreach ((float width, float height, float scale) display in displays)
            foreach (bool networkExpanded in new[] { false, true })
            foreach (bool helpExpanded in new[] { false, true })
            {
                EditorMenuLayout layout = new EditorMenuLayout(display.width, display.height, display.scale,
                    470f, false, false, networkExpanded, helpExpanded);
                Require(layout.SidebarWidth <= layout.Width - 2f * EditorMenuLayout.Margin + 0.001f &&
                    layout.PanelHeight <= layout.Height && layout.ContentHeight >= 1f &&
                    layout.ContentTop + layout.ContentHeight + EditorMenuLayout.Gap <= layout.FooterTop + 0.001f,
                    "A supported display scale placed the sidebar or content outside its window.");
                Require(layout.HeaderHeight >= 94f || layout.Width - 348f >= 392f,
                    "Top bar actions overlap the work status at high UI scale.");
                if (layout.SeparateProperties)
                {
                    float propertiesLeft = layout.Width - EditorMenuLayout.PropertyWidth - EditorMenuLayout.Margin;
                    Require(propertiesLeft >= EditorMenuLayout.Margin + layout.SidebarWidth + EditorMenuLayout.Margin,
                        "The property drawer overlapped the model sidebar at a supported display size.");
                }
            }

            EditorMenuLayout compact = new EditorMenuLayout(1280f, 720f, 1.5f, 470f,
                false, false, true, true);
            Require(compact.CompactHeader && compact.ContentHeight >= 80f && compact.SeparateProperties == false,
                "The compact 720p/150% layout did not preserve usable model and status areas.");
            EditorMenuLayout placing = new EditorMenuLayout(1920f, 1080f, 1f, 470f,
                false, true, false, false);
            Require(placing.SidebarWidth <= 360f, "Placement mode did not reserve more of the central view.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
