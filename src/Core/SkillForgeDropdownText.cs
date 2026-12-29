namespace DouluoDalu
{
    /// <summary>
    /// N20：枚举下拉「闭框文本」单一真源（纯逻辑、零 Unity 依赖、可 xUnit 直测）。
    ///
    /// 尘目检问题：闭框值后拼指示符字母（如「指定点圆形 V」「— V」）读起来像值的一部分。
    /// 修法两条铁律：
    ///   1) <b>值文本里绝不含指示符</b>（本类 ClosedBoxValue 是唯一出口）；
    ///   2) 指示符改由独立小 label 在行内右对齐呈现（见 DdUiKit.AttachDropdownCaret），
    ///      字形与字号/颜色/固定宽都在 UI 侧单源，选中回显只改值 label、指示符常驻不动。
    /// 展开浮层（选项列表）不加任何指示符，保持原样。
    /// </summary>
    public static class SkillForgeDropdownText
    {
        /// <summary>
        /// 闭框指示符字形。▼（U+25BC）在 Valheim TMP 字体（Norse + NotoSansSC）是否含字形未确认，
        /// 用 ASCII 'v' 兜底（零字形风险、零新依赖）；字形单源在此，UI 侧只读不改。
        /// </summary>
        public const string CaretGlyph = "v";

        /// <summary>空值占位（下拉闭框尚未选中时显示的值文本）。</summary>
        public const string EmptyPlaceholder = "—";

        /// <summary>
        /// 闭框值文本：空值给占位「—」，非空原样返回。<b>永不含指示符</b>。
        /// 所有枚举下拉闭框（武魂 / 目标 / 投送 / 效果块种类 / 添加键 / 添加值 / 参数值 / 相位挂载）统一走这里。
        /// </summary>
        public static string ClosedBoxValue(string valueLabel)
        {
            return string.IsNullOrEmpty(valueLabel) ? EmptyPlaceholder : valueLabel;
        }

        /// <summary>
        /// 诊断闸：文本末尾是否混入了指示符（即旧版「值 + 空格 + v/V」拼接痕迹）。
        /// 大小写不敏感：实际字形是小写 'v'，而目检/口头描述常写作大写 V，两种写法都要能识别。
        /// 用于测试与代码审察兜底；正常运行期无调用点，纯判定不改写。
        /// </summary>
        public static bool HasCaretSuffix(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string trimmed = text.TrimEnd();
            if (trimmed.Length == 0) return false;
            return trimmed.EndsWith(CaretGlyph, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
