using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M6 工单 09：AnimBrowser / SoundBrowser 面板避让原版背包窗口的纯几何规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / BepInEx / Harmony / Jotunn。
    // 坐标约定：左上原点、x 向右、y 向下（与面板左上锚点摆位口径一致，宿主负责把背包/面板换算进
    // 同一坐标系）。输出为面板左上角的新位置，宿主再转回 anchoredPosition（y 取反）。
    // 决策顺序：默认位与背包不重叠 → 保持；否则优先挪到背包下缘之下（x 保持默认）；放不下则挪到
    // 背包右缘之右（y 保持默认）；都放不下则钳回屏幕内并取与背包重叠面积更小的一侧（平局取下侧）。
    // ================================================================================================
    public static class PanelAvoidanceRules
    {
        /// <summary>面板与背包之间的最小呼吸缝距（参考单位）。</summary>
        public const float Gap = 8f;

        /// <summary>面板默认左上角 x（对应 anchoredPosition.x = 10）。</summary>
        public const float DefaultLeft = 10f;

        /// <summary>面板默认左上角 y（对应 anchoredPosition.y = -10，即距屏幕顶部 10）。</summary>
        public const float DefaultTop = 10f;

        /// <summary>左上原点（y 向下）的轴对齐矩形。</summary>
        public readonly struct Rect
        {
            public readonly float Left;
            public readonly float Top;
            public readonly float Width;
            public readonly float Height;

            public Rect(float left, float top, float width, float height)
            {
                Left = left;
                Top = top;
                Width = width;
                Height = height;
            }

            public float Right => Left + Width;
            public float Bottom => Top + Height;
        }

        /// <summary>左上原点（y 向下）的二维点。</summary>
        public readonly struct Point
        {
            public readonly float X;
            public readonly float Y;

            public Point(float x, float y)
            {
                X = x;
                Y = y;
            }
        }

        /// <summary>
        /// 计算背包可见时面板左上角应摆放的位置。
        /// 输入：背包矩形、面板实际宽高（已乘缩放）、屏幕宽高、面板默认左上角；输出：避让后的左上角。
        /// 任意关键输入非有限、或屏幕尺寸 ≤0 时回退默认位（宿主安全降级语义）。
        /// </summary>
        public static Point AvoidOverlap(Rect inventory, float panelWidth, float panelHeight,
            float screenWidth, float screenHeight, Point defaultPos)
        {
            if (!float.IsFinite(screenWidth) || !float.IsFinite(screenHeight) || screenWidth <= 0f || screenHeight <= 0f)
                return defaultPos;
            if (!float.IsFinite(panelWidth) || !float.IsFinite(panelHeight))
                return defaultPos;
            if (!float.IsFinite(inventory.Left) || !float.IsFinite(inventory.Top)
                || !float.IsFinite(inventory.Width) || !float.IsFinite(inventory.Height))
                return defaultPos;
            if (!float.IsFinite(defaultPos.X) || !float.IsFinite(defaultPos.Y))
                return defaultPos;

            float pw = panelWidth > 0f ? panelWidth : 0f;
            float ph = panelHeight > 0f ? panelHeight : 0f;

            // 1) 默认位与背包不重叠 → 保持默认
            if (OverlapArea(inventory, RectAt(defaultPos, pw, ph)) <= 0f) return defaultPos;

            // 2) 优先挪到背包下缘之下（x 保持默认）
            float belowTop = inventory.Bottom + Gap;
            Point below = new Point(defaultPos.X, belowTop);
            if (FullyInside(below, pw, ph, screenWidth, screenHeight)) return below;

            // 3) 下方放不下 → 挪到背包右缘之右（y 保持默认）
            float rightLeft = inventory.Right + Gap;
            Point right = new Point(rightLeft, defaultPos.Y);
            if (FullyInside(right, pw, ph, screenWidth, screenHeight)) return right;

            // 4) 都放不下 → 钳回屏幕内并取与背包重叠面积更小的一侧（平局取下侧）
            Point belowClamped = ClampToScreen(below, pw, ph, screenWidth, screenHeight);
            Point rightClamped = ClampToScreen(right, pw, ph, screenWidth, screenHeight);
            float belowOverlap = OverlapArea(inventory, RectAt(belowClamped, pw, ph));
            float rightOverlap = OverlapArea(inventory, RectAt(rightClamped, pw, ph));
            return rightOverlap < belowOverlap ? rightClamped : belowClamped;
        }

        private static Rect RectAt(Point topLeft, float w, float h)
        {
            return new Rect(topLeft.X, topLeft.Y, w, h);
        }

        private static float OverlapArea(Rect a, Rect b)
        {
            float ox = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
            float oy = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            if (ox <= 0f || oy <= 0f) return 0f;
            return ox * oy;
        }

        private static bool FullyInside(Point topLeft, float w, float h, float sw, float sh)
        {
            return topLeft.X >= 0f && topLeft.Y >= 0f
                && topLeft.X + w <= sw && topLeft.Y + h <= sh;
        }

        private static Point ClampToScreen(Point p, float w, float h, float sw, float sh)
        {
            float maxX = Math.Max(0f, sw - w);
            float maxY = Math.Max(0f, sh - h);
            return new Point(Clamp(p.X, 0f, maxX), Clamp(p.Y, 0f, maxY));
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
