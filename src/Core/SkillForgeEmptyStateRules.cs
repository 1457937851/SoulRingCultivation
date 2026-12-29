namespace DouluoDalu
{
    // ================================================================================================
    // R1d C02：空态引导规则（纯逻辑，无 Unity / 无 cfg 依赖；xUnit 可直测）
    // 背景：27 轮把试放入口/结果区随 cfg 试放开关关闭后隐藏，旧空态引导文案挂在被隐藏的
    //       试放结果 label 上 → 默认配置（玩家）看到的是空白右栏，一句引导都没有。
    // 修法：文案与可见性判定放在本类，渲染落在独立常显 label（SkillForgePanel.s_emptyHint）。
    //       R1d-r3：本类从插件层 SkillForgePanel.cs 迁到纯核心层 src/Core（依据 docs/项目交接.md
    //       「纯核心层 src/Core 零游戏依赖，xUnit 可直测」；全仓 *Rules 纯逻辑类同在此层）。
    //       可见性只看「是否已选模板」，签名里不存在试放旗标 → 试放隐藏时引导仍可见。
    // ================================================================================================
    public static class SkillForgeEmptyStateRules
    {
        /// <summary>
        /// 空态引导文案（唯一字面量真源）：插件层只引用本常量，不再复制第二份硬编码。
        /// </summary>
        public const string HintText = "请从左侧选择模板开始";

        /// <summary>未选中模板时显示引导（选中后立刻隐藏，把卡片流区还给真实卡片）。</summary>
        public static bool ShouldShow(bool hasSelection)
        {
            return !hasSelection;
        }

        /// <summary>
        /// 引导可见性判定：恒等于 <see cref="ShouldShow"/> 的结果。
        /// R1d-r3：原首参 <c>trialEntryVisible</c> 从未被消费（死参与死代码等价），已删除；
        /// 「试放隐藏 ≠ 引导隐藏」这条铁约束改由**结构**兜住——本类不接收任何试放旗标。
        /// </summary>
        public static bool IsHintVisible(bool hasSelection)
        {
            return ShouldShow(hasSelection);
        }
    }
}
