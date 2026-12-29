using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    // ================================================================================================
    // M6 工单 09：AnimBrowser / SoundBrowser 面板避让原版背包窗口的共享宿主层助手。
    // 纯几何决策在 Core 的 PanelAvoidanceRules（离线可测）；本类只负责把运行时 Unity 几何
    // （背包窗口本体 m_player 世界角点、容器同屏开启时并集 m_container、面板尺寸×缩放、屏幕尺寸）
    // 换算到同一参考坐标系后套用纯函数，并输出端内帧证用的只读探针文本（含面板画布 sortingOrder 与
    // 屏幕四角点）。避让目标不再是全屏根节点 m_inventoryRoot（实测铺满 1920×1080，见
    // E:\tools\dd-backlog\r2b-calib-log.txt）。
    // ================================================================================================
    public static class PanelBackpackAvoidance
    {
        private static readonly Vector3[] s_corners = new Vector3[4];

        /// <summary>面板默认 anchoredPosition（左上锚点，x 向右、y 向下为负）。</summary>
        public static Vector2 DefaultAnchoredPosition
        {
            get { return new Vector2(PanelAvoidanceRules.DefaultLeft, -PanelAvoidanceRules.DefaultTop); }
        }

        /// <summary>
        /// 计算面板当前应摆放的 anchoredPosition。背包不可见 / InventoryGui 未就绪 / 取矩形失败时，
        /// 一律返回默认位 (10,-10)（明确降级语义，不吞异常）。
        /// 避让目标为背包窗口本体 m_player（非全屏根节点 m_inventoryRoot）；容器窗口同屏且开启时，
        /// 把 m_container 的屏幕 AABB 并集进避让矩形，避免面板压容器。
        /// </summary>
        public static Vector2 Compute(RectTransform panel, Canvas canvas)
        {
            if (panel == null) return DefaultAnchoredPosition;

            var gui = InventoryGui.instance;
            if (gui == null || !InventoryGui.IsVisible()) return DefaultAnchoredPosition;

            var player = gui.m_player;
            if (player == null) return DefaultAnchoredPosition;

            float sf = canvas != null ? canvas.scaleFactor : 1f;
            if (!(sf > 0f) || !float.IsFinite(sf)) sf = 1f;

            // 背包窗口屏幕 AABB（y 向上屏幕像素；overlay 画布世界角点即屏幕像素）
            if (!TryGetScreenBounds(player, out float xMin, out float xMax, out float yMin, out float yMax))
                return DefaultAnchoredPosition;

            // 容器窗口同屏且开启 → 并集其矩形（原版 UpdateContainer 控制 m_container SetActive）
            if (gui.m_container != null && gui.m_container.gameObject.activeInHierarchy
                && TryGetScreenBounds(gui.m_container, out float cxMin, out float cxMax, out float cyMin, out float cyMax))
            {
                xMin = Mathf.Min(xMin, cxMin);
                xMax = Mathf.Max(xMax, cxMax);
                yMin = Mathf.Min(yMin, cyMin);
                yMax = Mathf.Max(yMax, cyMax);
            }

            // 换算到面板画布参考坐标系（左上原点、y 向下；参考单位 = 屏幕像素 / scaleFactor）
            float refScreenW = Screen.width / sf;
            float refScreenH = Screen.height / sf;
            float invLeft = xMin / sf;
            float invTop = (Screen.height - yMax) / sf;
            float invW = (xMax - xMin) / sf;
            float invH = (yMax - yMin) / sf;

            // 面板实际占屏尺寸（参考单位）：sizeDelta × localScale（SetScale 后实际尺寸）
            Vector2 sd = panel.sizeDelta;
            Vector3 ls = panel.localScale;
            float pw = Mathf.Abs(sd.x * ls.x);
            float ph = Mathf.Abs(sd.y * ls.y);

            var result = PanelAvoidanceRules.AvoidOverlap(
                new PanelAvoidanceRules.Rect(invLeft, invTop, invW, invH),
                pw, ph, refScreenW, refScreenH,
                new PanelAvoidanceRules.Point(PanelAvoidanceRules.DefaultLeft, PanelAvoidanceRules.DefaultTop));

            // 左上原点(y 向下) → anchoredPosition(y 向上为负)
            return new Vector2(result.X, -result.Y);
        }

        /// <summary>
        /// 应用避让：计算目标 anchoredPosition，仅在位移平方超过 0.01（去抖）时写入，避免每帧冗余赋值。
        /// 供 AnimBrowser / SoundBrowser 的 Update 首行调用。
        /// </summary>
        public static void Apply(RectTransform panel, Canvas canvas)
        {
            if (panel == null) return;
            Vector2 target = Compute(panel, canvas);
            // 背包开合/缩放变化时才写，避免每帧冗余赋值
            if ((panel.anchoredPosition - target).sqrMagnitude > 0.01f)
                panel.anchoredPosition = target;
        }

        /// <summary>
        /// 取 RectTransform 世界角点的屏幕 AABB；返回 false 表示角点非法/退化（调用方安全回退默认位）。
        /// </summary>
        private static bool TryGetScreenBounds(RectTransform rt, out float xMin, out float xMax, out float yMin, out float yMax)
        {
            xMin = xMax = yMin = yMax = 0f;
            if (rt == null) return false;
            rt.GetWorldCorners(s_corners);
            xMin = float.MaxValue;
            xMax = float.MinValue;
            yMin = float.MaxValue;
            yMax = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 c = s_corners[i];
                if (!float.IsFinite(c.x) || !float.IsFinite(c.y)) return false;
                if (c.x < xMin) xMin = c.x;
                if (c.x > xMax) xMax = c.x;
                if (c.y < yMin) yMin = c.y;
                if (c.y > yMax) yMax = c.y;
            }
            return xMax > xMin && yMax > yMin;
        }

        /// <summary>
        /// 只读探针：面板尺寸/锚位/缩放/画布 sortingOrder/激活态 + 屏幕四角点（左下/左上/右上/右下），
        /// 供端内帧证背包开合时是否避让、避让后是否归位。
        /// </summary>
        public static string Probe(string tag, RectTransform panel, Canvas canvas)
        {
            var sb = new StringBuilder();
            sb.Append(" |").Append(tag).Append('=');
            if (panel == null)
            {
                sb.Append("null");
                return sb.ToString();
            }
            sb.Append("w=").Append(panel.sizeDelta.x.ToString("0.#"))
              .Append("h=").Append(panel.sizeDelta.y.ToString("0.#"))
              .Append(" ap=").Append(panel.anchoredPosition.x.ToString("0.#")).Append('/').Append(panel.anchoredPosition.y.ToString("0.#"))
              .Append(" scale=").Append(panel.localScale.x.ToString("0.##"))
              .Append(" sort=").Append(canvas != null ? canvas.sortingOrder : -1)
              .Append(" act=").Append(panel.gameObject.activeInHierarchy ? 1 : 0);
            if (TryGetScreenBounds(panel, out float xMin, out float xMax, out float yMin, out float yMax))
            {
                sb.Append(" scr=").Append(xMin.ToString("0.#")).Append('/').Append(yMin.ToString("0.#"))
                  .Append(',').Append(xMin.ToString("0.#")).Append('/').Append(yMax.ToString("0.#"))
                  .Append(',').Append(xMax.ToString("0.#")).Append('/').Append(yMax.ToString("0.#"))
                  .Append(',').Append(xMax.ToString("0.#")).Append('/').Append(yMin.ToString("0.#"));
            }
            return sb.ToString();
        }
    }
}
