namespace DouluoDalu
{
    /// <summary>
    /// fix 批 2 · D-18（尘拍板 = 甲：只读反射）：被动模式**只读展示**的文案单源。
    /// <para>模式与生效条件是**完全划分**（<see cref="SkillV2Enums.AllowedTriggers"/>）：写侧改 trigger 时会反查同步
    /// mode（<see cref="ForgePanelLayerMap"/> 的 PassiveTrigger 分支），因此面板不再给 mode 可编辑入口，
    /// 只把派生分类如实显示（行名 <c>PassiveModeRow</c> 与 <c>row.Control</c> 族籍保留，探针族不漂）。</para>
    /// <para>数据面零改动：504 条内置被动的 <c>mode</c> 100% 可由 <c>trigger</c> 唯一推出（8 组合零例外）。
    /// 派生反查一律走 <see cref="SkillV2Enums.ModeForTrigger"/>，禁在本类或面板里另写第二份 switch。</para>
    /// </summary>
    public static class PassiveModeReflection
    {
        /// <summary>只读行尾提示（面板与 xUnit 同源；禁面板侧另写一份字面）。</summary>
        public const string DerivedSuffix = "（由生效条件自动决定）";

        /// <summary>派生模式的中文值（复用全仓 mode 词表 <see cref="SkillForgeFieldLabels"/>）。</summary>
        public static string ModeText(PassiveTrigger trigger)
        {
            return SkillForgeFieldLabels.EnumValue("mode", SkillV2Enums.ToWire(SkillV2Enums.ModeForTrigger(trigger)));
        }

        /// <summary>只读行显示文本 = 派生模式 + 后缀。</summary>
        public static string Text(PassiveTrigger trigger)
        {
            return ModeText(trigger) + DerivedSuffix;
        }
    }
}
