using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace DouluoDalu
{
    // 热键安全封装：绝不直接调用 KeyboardShortcut.IsDown()/IsPressed()/IsUp()。
    //
    // 原因（Valheim 1.0.21 + BepInEx 5.4.23.3 实测）：
    //   KeyboardShortcut.IsDown() 内部还有一层 ModifierKeyTest()，它要求「除本体快捷键声明的键之外，
    //   任何其它被支持的 KeyCode 都不得处于按下状态」。于是走路（WASD）、冲刺（Shift）、跳跃（Space）
    //   时 IsDown() 恒为 false——技能键永远打不出来；IsUp() 同样受害，`LeftShift+E` 先松 Shift 就再也收不到
    //   Up 事件，引导类技能会卡到 20 秒超时。
    //
    // 这里只把 ConfigEntry<KeyboardShortcut> 当作「键位数据的宿主」：自己读 MainKey / Modifiers 再做判定。
    // 注意 KeyboardShortcut 是 struct（不是 class），Modifiers 是 IEnumerable<KeyCode>（每次枚举会分配）。
    public static class ShortcutInput
    {
        private static readonly KeyCode[] BareModifierKeys =
        {
            KeyCode.LeftShift, KeyCode.RightShift,
            KeyCode.LeftControl, KeyCode.RightControl,
            KeyCode.LeftAlt, KeyCode.RightAlt,
        };

        public static bool IsBound(KeyboardShortcut sc)
        {
            return sc.MainKey != KeyCode.None;
        }

        public static bool IsBound(ConfigEntry<KeyboardShortcut> entry)
        {
            return entry != null && IsBound(entry.Value);
        }

        // 「本帧刚按下」：主键 GetKeyDown + 声明的修饰键全部按住
        public static bool IsDown(ConfigEntry<KeyboardShortcut> entry, bool isTyping)
        {
            return entry != null && IsDown(entry.Value, isTyping);
        }

        public static bool IsDown(KeyboardShortcut sc, bool isTyping)
        {
            if (isTyping) return false;
            if (!IsBound(sc)) return false;
            if (!ModifiersSatisfied(sc)) return false;
            return Input.GetKeyDown(sc.MainKey);
        }

        // 共存读法（M8 真身飞行波片 2）：与 IsDown 只差**一条** —— 不排除裸修饰键。
        //
        // 为什么需要它：飞行键要在「按住 Shift 冲刺」的同时按下来切换起飞/降落。IsDown 走的
        // ModifiersSatisfied 在未声明修饰键时会排除 Shift/Ctrl/Alt（防单键 E 抢走 LeftShift+E），
        // 于是飞行中按飞行键恒为 false —— 起飞按得动、降落按不动，只能靠 dd_fly off 收场。
        // 本读法保留 isTyping 与 IsBound 门禁、声明的修饰键仍必须全按住，只跳过裸修饰键排除：
        // 玩家若真给飞行键绑了组合键（如 LeftAlt+Y），语义与 IsDown 完全一致；
        // 只有「裸键 + 手上按着修饰键」这一格从「挡掉」变成「认」（正是因为飞行必须按 Shift）。
        //
        // 消费点仅限飞行键：其余热键（U / H / 魂技 / 食物 / 箭矢）继续用 IsDown —— 它们的防串键保护不能松。
        public static bool IsDownCoexist(ConfigEntry<KeyboardShortcut> entry, bool isTyping)
        {
            return entry != null && IsDownCoexist(entry.Value, isTyping);
        }

        public static bool IsDownCoexist(KeyboardShortcut sc, bool isTyping)
        {
            if (isTyping) return false;
            if (!IsBound(sc)) return false;
            // 声明的修饰键照旧必须全按住；计数丢给 out _：coexist 读法不参与「有没有声明」的分流
            if (!DeclaredModifiersHeld(sc, out _)) return false;
            return Input.GetKeyDown(sc.MainKey);
        }

        // 「现在仍完整按住」：用于引导技的反向释放判定。
        // 只要主键或任一修饰键抬起就返回 false ⇒ 组合键先松修饰键也能安全结算，不会卡死。
        public static bool IsHeld(ConfigEntry<KeyboardShortcut> entry, bool isTyping)
        {
            return entry != null && IsHeld(entry.Value, isTyping);
        }

        public static bool IsHeld(KeyboardShortcut sc, bool isTyping)
        {
            if (isTyping) return false;
            if (!IsBound(sc)) return false;
            if (!ModifiersSatisfied(sc)) return false;
            return Input.GetKey(sc.MainKey);
        }

        // 组合键的「仍按住」判定，交给纯规则层，便于 xUnit 覆盖同一套语义
        public static bool IsComboHeld(KeyboardShortcut sc, bool isTyping)
        {
            if (isTyping) return false;
            if (!IsBound(sc)) return false;
            int declared = 0, held = 0;
            foreach (var k in sc.Modifiers)
            {
                if (k == KeyCode.None) continue;
                declared++;
                if (Input.GetKey(k)) held++;
            }
            return ChannelInputRules.IsComboHeld(Input.GetKey(sc.MainKey), declared, held);
        }

        public static int CountModifiers(KeyboardShortcut sc)
        {
            int count = 0;
            foreach (var k in sc.Modifiers)
            {
                if (k != KeyCode.None) count++;
            }
            return count;
        }

        // 修饰键匹配规则：
        //  - 声明了修饰键 ⇒ 必须全部按住（LeftShift+E 只有在 Shift 按住时才算数）
        //  - 没声明修饰键 ⇒ 手上有 Shift/Ctrl/Alt 时不算，避免单键 E 抢走 LeftShift+E；
        //    但 WASD / Space 这类移动键允许自由按住（这正是原生 IsDown() 的最大坑）
        //
        // 判定本身已下沉到 Core 的 ShortcutModifierRules（纯函数，真值表见 tests/ShortcutModifierRulesTests.cs）。
        // 本方法只负责「把 Unity 的按键状态换算成计数 + 布尔」，判定顺序与抽函数之前逐字一致（防回归硬要求）：
        // 先校验声明的修饰键（缺一个立即 false），再无声明时看裸修饰键。
        private static bool ModifiersSatisfied(KeyboardShortcut sc)
        {
            int declared;
            if (!DeclaredModifiersHeld(sc, out declared)) return false;
            if (ShortcutModifierRules.HasDeclaredModifiers(declared)) return true;
            return !ShortcutModifierRules.BareModifierBlocks(declared, AnyBareModifierHeld());
        }

        // 声明的修饰键是否全部按住，同时回报「声明了几个」（None 跳过，与计数口径一致）
        private static bool DeclaredModifiersHeld(KeyboardShortcut sc, out int declaredCount)
        {
            declaredCount = 0;
            foreach (var k in sc.Modifiers)
            {
                if (k == KeyCode.None) continue;
                declaredCount++;
                if (!Input.GetKey(k)) return false;
            }
            return true;
        }

        // 手上是否按着任一裸修饰键（Shift/Ctrl/Alt 左右共 6 个）
        private static bool AnyBareModifierHeld()
        {
            for (int i = 0; i < BareModifierKeys.Length; i++)
            {
                if (Input.GetKey(BareModifierKeys[i])) return true;
            }
            return false;
        }

        // HUD / 面板角标文本：把 KeyboardShortcut 拆成 KeyCode 名称喂给纯核心 ShortcutFormatter
        public static string Label(ConfigEntry<KeyboardShortcut> entry)
        {
            if (entry == null) return ShortcutFormatter.EmptyLabel;
            return Label(entry.Value);
        }

        public static string Label(KeyboardShortcut sc)
        {
            var mods = new List<string>();
            foreach (var k in sc.Modifiers)
            {
                if (k == KeyCode.None) continue;
                mods.Add(k.ToString());
            }
            return ShortcutFormatter.Format(sc.MainKey.ToString(), mods.ToArray());
        }

        // 引导技取消输入：右键（明确放弃）> Esc（没有任何 Mod 模态窗占用时）> 翻滚/格挡
        public static void ReadChannelCancelInputs(out bool rightClick, out bool escape, out bool dodge)
        {
            rightClick = false;
            escape = false;
            dodge = false;
            try { rightClick = Input.GetMouseButtonDown(1); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShortcutInput] right click probe failed: " + e.Message); }
            try { escape = Input.GetKeyDown(KeyCode.Escape); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShortcutInput] escape probe failed: " + e.Message); }
            try { dodge = ZInput.GetButtonDown("Jump"); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[ShortcutInput] jump probe failed: " + e.Message); }
        }

        public static bool IsChannelCancelPressed()
        {
            bool rightClick;
            bool escape;
            bool dodge;
            ReadChannelCancelInputs(out rightClick, out escape, out dodge);
            return ChannelInputRules.ShouldCancel(rightClick, escape, UiModalStack.IsAnyOpen, dodge);
        }
    }
}
