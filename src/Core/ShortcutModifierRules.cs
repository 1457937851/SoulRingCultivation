namespace DouluoDalu
{
    // ============================================================================================
    // 裸修饰键排除规则（M8 真身飞行波片 2）：Core 纯规则（零 Unity / BepInEx / Harmony 引用）。
    //
    // 背景（为什么要把这条判定抽出来）：
    // 宿主 ShortcutInput 的「裸修饰键排除」是防串键的必要保护 —— 单键 E 不能把 LeftShift+E 抢走，
    // 所以「没声明修饰键」的快捷键在玩家手上有 Shift/Ctrl/Alt 时一律不认。
    // 但飞行键天生要和 Shift 冲刺共存：飞行中必然按住 Shift 加速，此时再按飞行键降落，
    // 裸修饰键排除会把这次按键吞掉 → 键位形同失效（只能靠 dd_fly off 落地）。
    //
    // 所以本片把「该不该排除」这条分界线抽成两个纯函数：
    //   既有 IsDown / IsHeld / IsComboHeld（U 键、H 键、魂技键、食物/箭矢快捷等十几个消费点）
    //     继续走**完整排除**，行为逐字不变（ModifiersSatisfied 改成调用本类，逻辑等价）；
    //   新增的 IsDownCoexist 只校验「声明的修饰键」、**完全不过 BareModifierBlocks**。
    // 抽出来的价值：分界线能被 xUnit 真值表钉死，而不是散落在两个方法体里靠肉眼比对。
    // ============================================================================================
    public static class ShortcutModifierRules
    {
        /// <summary>
        /// 快捷键是否声明了修饰键。
        /// 非正数（含 0 与负数）一律视为「没声明」—— <c>KeyboardShortcut.Modifiers</c> 是
        /// <c>IEnumerable&lt;KeyCode&gt;</c>，宿主按 <c>k != KeyCode.None</c> 计数，物理上不可能给出负数；
        /// 这里把非法输入钉成与 0 同语义，避免调用方误以为负数是「有声明」。
        /// </summary>
        public static bool HasDeclaredModifiers(int declaredCount)
        {
            return declaredCount > 0;
        }

        /// <summary>
        /// 裸修饰键是否应该阻挡这次按键：**只在没有声明任何修饰键时**挡。
        /// 声明了修饰键 ⇒ 恒为 false —— 这正是 coexist 读法能工作的根据：Shift 是玩家自己的冲刺键，
        /// 不是「抢键者」（抢键由玩家给快捷键显式声明修饰键来解决）。
        /// 非正数与 0 同语义（见 <see cref="HasDeclaredModifiers"/>）：非法计数按「没声明」处理，
        /// 即「手上按着裸修饰键就挡」，保持与 HasDeclaredModifiers 同一套口径（两个谓词不会各说各话）。
        /// </summary>
        public static bool BareModifierBlocks(int declaredCount, bool anyBareModifierHeld)
        {
            return declaredCount <= 0 && anyBareModifierHeld;
        }
    }
}
