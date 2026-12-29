using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 角色页「技能」子页签右上角一排入口按钮的统一排布器。
    /// 各入口 BuildEntry 创建按钮后 Register（RectTransform + 宽度 + 可见性判断），
    /// Relayout() 从右到左累加「宽度 + 间隙」、跳过不可见按钮、动态写每个可见按钮的
    /// anchoredPosition.x，实现「被隐藏的按钮不占位、可见按钮从右到左贴紧」。
    /// </summary>
    public static class EntryButtonStrip
    {
        private sealed class Entry
        {
            public RectTransform Rect;
            public float Width;
            public Func<bool> Visible;
        }

        // 右缘留白：最右按钮右缘距父容器右缘 12px（沿用原 ForgeEntry「x=w-88、宽 76」口径）。
        private const float RightMargin = 12f;
        // 相邻按钮间隙 4px（沿用现有缝宽：Admin↔Growth / Growth↔Tune 现为 4px；统一 4px 替代旧的 8px 手算缝）。
        private const float Gap = 4f;

        private static readonly List<Entry> s_entries = new List<Entry>();

        /// <summary>注册/更新一个入口。同一 rect 重复注册只更新宽度与可见性判断（BuildEntry 幂等重建时用）。</summary>
        public static void Register(RectTransform rect, float width, Func<bool> visible)
        {
            if (rect == null) return;
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].Rect == rect)
                {
                    s_entries[i].Width = width;
                    s_entries[i].Visible = visible;
                    return;
                }
            }
            s_entries.Add(new Entry { Rect = rect, Width = width, Visible = visible });
        }

        /// <summary>从右到左紧挨重排。调用前请先 RefreshEntryVisibility 刷新各按钮 activeSelf，保证可见性一致。</summary>
        public static void Relayout()
        {
            // 剔除已销毁的旧按钮（BuildEntry 重建会 Destroy 旧按钮；Unity 重载 == 使被销毁对象 == null）
            for (int i = s_entries.Count - 1; i >= 0; i--)
            {
                if (s_entries[i].Rect == null) s_entries.RemoveAt(i);
            }

            if (s_entries.Count == 0) return;
            RectTransform parent = s_entries[0].Rect.parent as RectTransform;
            if (parent == null) return;
            float w = Mathf.Max(220f, parent.rect.width);

            float cursorRight = RightMargin; // 当前按钮右缘距父容器右缘的距离
            foreach (Entry e in s_entries)
            {
                bool visible = e.Visible != null && e.Visible();
                if (!visible) continue;
                float leftFromRight = cursorRight + e.Width;
                float x = w - leftFromRight;
                // 值未变不重写，避免 0.15s 周期循环里反复把布局标脏（值确定且无别处改 x 时恒等）。
                if (e.Rect.anchoredPosition.x != x)
                {
                    e.Rect.anchoredPosition = new Vector2(x, e.Rect.anchoredPosition.y);
                }
                cursorRight = leftFromRight + Gap;
            }
        }
    }
}
