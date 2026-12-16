using System;

namespace Jiangnan.Domain
{
    public enum MenuGesture { None, Toggle, Recall }

    public sealed class MenuPrimaryButton
    {
        private enum Phase { Idle, Pressed, AwaitRelease }
        private Phase phase;
        private double pressTime;
        public bool IsHeld => phase != Phase.Idle;

        public MenuGesture Sample(bool pressed, double now)
        {
            if (phase == Phase.Idle)
            {
                if (pressed)
                {
                    phase = Phase.Pressed;
                    pressTime = now;
                }
                return MenuGesture.None;
            }
            if (phase == Phase.AwaitRelease)
            {
                if (!pressed) phase = Phase.Idle;
                return MenuGesture.None;
            }
            // A low frame rate can put the first sample after the threshold on the release itself.
            if (now - pressTime >= 0.62d)
            {
                phase = pressed ? Phase.AwaitRelease : Phase.Idle;
                return MenuGesture.Recall;
            }
            if (pressed) return MenuGesture.None;
            phase = Phase.Idle;
            return MenuGesture.Toggle;
        }

        public void Cancel() => phase = Phase.Idle;
    }

    public readonly struct EditorMenuLayout
    {
        public const float Margin = 12f;
        public const float Gap = 8f;
        public const float PropertyWidth = 284f;
        public float Width { get; }
        public float Height { get; }
        public float PanelHeight { get; }
        public float HeaderHeight { get; }
        public float FooterHeight { get; }
        public float SidebarWidth { get; }
        public float ContentTop => Margin + HeaderHeight + Gap;
        public float ContentHeight => Math.Max(1f, PanelHeight - HeaderHeight - FooterHeight - 2f * Gap);
        public float FooterTop => Height - Margin - FooterHeight;
        public bool CompactHeader => Width < 1100f;
        public bool SeparateProperties => Width >= 1100f;

        public EditorMenuLayout(float pixelsWide, float pixelsHigh, float scale, float sidebarWidth,
            bool collapsed, bool placing, bool networkExpanded, bool help)
        {
            float safeScale = scale > 0f ? scale : 1f;
            Width = Math.Max(1f, pixelsWide / safeScale);
            Height = Math.Max(1f, pixelsHigh / safeScale);
            PanelHeight = Math.Max(1f, Height - 2f * Margin);
            // The status ends at x=380. Reserve 348 for actions plus a gap before them.
            HeaderHeight = Width < 740f ? 94f : 54f;
            FooterHeight = help ? 104f : 54f;
            float available = Math.Max(1f, Width - 2f * Margin);
            float maximum = Math.Min(available, Math.Min(520f, Math.Max(340f, Width * 0.52f)));
            float requested = placing ? Math.Min(360f, sidebarWidth) : sidebarWidth;
            SidebarWidth = collapsed && !networkExpanded ? Math.Min(56f, available) : Math.Min(maximum, Math.Max(340f, requested));
        }
    }
}
