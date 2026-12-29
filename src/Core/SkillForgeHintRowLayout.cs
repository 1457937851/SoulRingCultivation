namespace DouluoDalu
{
    /// <summary>
    /// fix 批 1 · D-01：参数面板**说明行自适应高**的布局纯函数（Core 无 Unity 运行时状态，xUnit 可逐值锁）。
    /// <para>根因：说明行 LayoutElement 恒 26（<c>NewRow</c> 的 rowH），而投送机制说明约 140 个全角字、
    /// 在右边栏可用宽下折 3~4 行 ⇒ 文本（TMP Overflow）向下溢出压住下一参数行 = 叠字。</para>
    /// <para>修法：面板用**显式宽度重载** <c>GetPreferredValues(text, 文本宽, 0)</c> 测出真实高，
    /// 交给 <see cref="Height"/> 加 padding 并夹最小行高；测量宽与显示宽必须同源（本类的 WidthFor 派生链）。</para>
    /// <para><b>派生链（禁字面量）</b>：右边栏内容宽 <c>RightW(588)</c> − viewport 内缩 <c>17</c>（左 4 + 右 13）
    /// − content 的 VerticalLayoutGroup 左右 padding <c>4</c>（各 2）− label 内缩 <c>8</c>（左 4 + 右 4）= <c>559</c>。</para>
    /// </summary>
    public static class SkillForgeHintRowLayout
    {
        /// <summary>说明行文本上下 padding（单行也含，保证行高不为 0）。</summary>
        public const float PadV = 4f;

        /// <summary>`DdUiKit.NativeScrollBox` 的 viewport 内缩合计（左 4 + 右 13，见 DdUiKit 的 offsetMin/offsetMax）。</summary>
        public const float ViewportInsetH = 17f;

        /// <summary>scroll content 的 VerticalLayoutGroup 左右 padding 合计（各 2）。</summary>
        public const float LayoutPadH = 4f;

        /// <summary>label 相对行根的左右内缩合计（左 4 + 右 4）。</summary>
        public const float LabelInsetH = 8f;

        /// <summary>说明行最小高（与参数面板标准行高 26 同值；单行说明不缩得比控件行还矮）。</summary>
        public const float MinRowHeight = 26f;

        /// <summary>右侧栏内容宽 → 说明行可用文本宽（派生链单源，面板与 xUnit 同源）。</summary>
        public static float TextWidthFor(float rightColumnWidth)
        {
            float w = rightColumnWidth - ViewportInsetH - LayoutPadH - LabelInsetH;
            return w > 0f ? w : 0f;
        }

        /// <summary>
        /// 右侧栏内容宽 → **滚动内容**的可用宽（无 label 内缩那一档）：`RightW − 17 − 4`。
        /// <para>lint 区（fix 批 1b · D-17 框内滚动）的内容 TMP 直接铺在 scroll content 里，没有额外 label 内缩 ⇒ 用本函数。</para>
        /// </summary>
        public static float ContentWidthFor(float rightColumnWidth)
        {
            float w = rightColumnWidth - ViewportInsetH - LayoutPadH;
            return w > 0f ? w : 0f;
        }

        /// <summary>文本偏好高 → 行高（加上下 padding 后夹最小行高）。</summary>
        public static float Height(float preferredTextHeight)
        {
            float h = preferredTextHeight + PadV * 2f;
            return h < MinRowHeight ? MinRowHeight : h;
        }

        /// <summary>label 盒高 = 行高 − 上下各 4 的 label 内缩（与 BuildHintRow 里 label 的 pos.y=4 同口径）。</summary>
        public static float LabelHeight(float rowHeight)
        {
            float h = rowHeight - PadV * 2f;
            return h > 0f ? h : 0f;
        }
    }
}
