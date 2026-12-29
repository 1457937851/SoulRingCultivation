using System;

namespace DouluoDalu
{
    // ============================================================================================
    // R-s2 s2c：下拉列表高度纯函数。原面板写死 listH = min(200, count*24+12)，漏算了
    // NativeScrollBox 的 spacing(2) / padTop(2) / padBottom(2) 与 viewport 上下 offset(4+4)，
    // 导致 n=7 时末项被裁 16px（n=5 裁 12px）。本类把「内容高 + chrome」算术单源化，
    // 逐 n 可 xUnit 断言「静止态不裁」（viewportH >= contentH）。
    // 上限 Cap 仍 200（屏幕适配），超限靠滚动——功能原本正确，只是静止态被裁。
    // ============================================================================================
    public static class SkillForgeDropdownMetrics
    {
        /// <summary>滚动框每项行高。</summary>
        public const float RowHeight = 24f;
        /// <summary>滚动框项间距（DdUiKit.NativeScrollBox spacing 实参）。</summary>
        public const float Spacing = 2f;
        /// <summary>内容上下内边距之和（padTop + padBottom）。</summary>
        public const float PadVertical = 4f;
        /// <summary>列表面板高 → 视口高的固定差（list 背景 padding + viewport offsetMin/offsetMax 上下）。</summary>
        public const float Chrome = 12f;
        /// <summary>列表高度上限（超限靠滚动）。</summary>
        public const float Cap = 200f;

        /// <summary>
        /// 列表面板高（含 chrome）：<c>min(cap, padVertical + count*rowH + (count-1)*spacing + chrome)</c>。
        /// 视口高 = 本值 − <see cref="Chrome"/>；当内容高不超 cap 时，视口高恰等于内容高 ⇒ 静止态不裁。
        /// <c>count &lt;= 0</c> 防御性返回 <see cref="Cap"/>（调用方已保证 count &gt;= 1，永不触发）。
        /// </summary>
        public static float ListHeight(int count, float rowH = RowHeight, float spacing = Spacing,
                                      float padVertical = PadVertical, float chrome = Chrome, float cap = Cap)
        {
            if (count <= 0) return cap;
            float content = padVertical + count * rowH + (count - 1) * spacing;
            return Math.Min(cap, content + chrome);
        }

        /// <summary>滚动框视口高（= 列表面板高 − chrome）。</summary>
        public static float ViewportHeight(int count, float rowH = RowHeight, float spacing = Spacing,
                                           float padVertical = PadVertical, float chrome = Chrome, float cap = Cap)
        {
            return ListHeight(count, rowH, spacing, padVertical, chrome, cap) - chrome;
        }

        /// <summary>内容高（= padVertical + count*rowH + (count-1)*spacing）。</summary>
        public static float ContentHeight(int count, float rowH = RowHeight, float spacing = Spacing,
                                          float padVertical = PadVertical)
        {
            if (count <= 0) return 0f;
            return padVertical + count * rowH + (count - 1) * spacing;
        }
    }
}
