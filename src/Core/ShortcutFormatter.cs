using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // 热键显示名纯逻辑模型：把「主键 + 修饰符」的 KeyCode 名称翻译成 HUD 角标短标签。
    // 零 Unity/BepInEx 引用 ⇒ xUnit 可直接验证，插件层只负责把 KeyCode.ToString() 喂进来。
    public static class ShortcutFormatter
    {
        // 未绑定键在 HUD 上的占位符（避免空白槽位看起来像「没显示」）
        public const string EmptyLabel = "-";

        public static string Format(string mainKey, string[] modifiers)
        {
            string main = FormatKeyName(mainKey);
            if (string.Equals(main, EmptyLabel, StringComparison.Ordinal)) return EmptyLabel;

            var parts = new List<string>(modifiers != null ? modifiers.Length + 1 : 1);
            if (modifiers != null)
            {
                for (int i = 0; i < modifiers.Length; i++)
                {
                    string mod = FormatKeyName(modifiers[i]);
                    if (string.Equals(mod, EmptyLabel, StringComparison.Ordinal)) continue;
                    parts.Add(mod);
                }
            }
            parts.Add(main);
            return string.Join("+", parts.ToArray());
        }

        // 单个按键名的短标签；None/空 统一成 "-"，未知键名原样返回（例如 F6）
        public static string FormatKeyName(string keyName)
        {
            if (string.IsNullOrEmpty(keyName)) return EmptyLabel;

            switch (keyName)
            {
                case "None": return EmptyLabel;
                case "LeftShift": return "LShift";
                case "RightShift": return "RShift";
                case "LeftControl":
                case "LeftCtrl": return "Ctrl";
                case "RightControl":
                case "RightCtrl": return "RCtrl";
                case "LeftAlt":
                case "LeftAltGr": return "Alt";
                case "RightAlt": return "RAlt";
                case "LeftCommand": return "Cmd";
                case "Comma": return ",";
                case "Period": return ".";
                case "Slash": return "/";
                case "Semicolon": return ";";
                case "Quote": return "'";
                case "BackQuote": return "`";
                case "Minus": return "-";
                case "Equals": return "=";
                case "LeftBracket": return "[";
                case "RightBracket": return "]";
                case "Backslash": return "\\";
            }

            if (keyName.Length == 6 && keyName.StartsWith("Alpha", StringComparison.Ordinal))
                return keyName.Substring(5);
            if (keyName.Length == 7 && keyName.StartsWith("Keypad", StringComparison.Ordinal))
                return "Num" + keyName.Substring(6);

            return keyName;
        }

        // HUD 六格紧凑缩写（M6-14）：修饰键不分左右（Left/Right 统一成 Ctrl/Shift/Alt），
        // 主键仍走 FormatKeyName 短名。供 HudQuickbarView 角标用，不改动 9 槽技能栏等既有 Format 语义。
        // 尘改绑 Ctrl+1~6 后输出 "Ctrl+1" 级短标签，配合 HudQuickbarRules.KeyFontSize 缩档保证不出格。
        public static string FormatCompact(string mainKey, string[] modifiers)
        {
            string main = FormatKeyName(mainKey);
            if (string.Equals(main, EmptyLabel, StringComparison.Ordinal)) return EmptyLabel;

            var parts = new List<string>(modifiers != null ? modifiers.Length + 1 : 1);
            if (modifiers != null)
            {
                for (int i = 0; i < modifiers.Length; i++)
                {
                    string mod = FormatModifierCompact(modifiers[i]);
                    if (string.Equals(mod, EmptyLabel, StringComparison.Ordinal)) continue;
                    parts.Add(mod);
                }
            }
            parts.Add(main);
            return string.Join("+", parts.ToArray());
        }

        // 紧凑修饰键缩写：Left/Right 修饰键不分左右；其余键名退回 FormatKeyName。
        public static string FormatModifierCompact(string keyName)
        {
            if (string.IsNullOrEmpty(keyName)) return EmptyLabel;

            switch (keyName)
            {
                case "LeftControl":
                case "RightControl":
                case "LeftCtrl":
                case "RightCtrl": return "Ctrl";
                case "LeftShift":
                case "RightShift": return "Shift";
                case "LeftAlt":
                case "RightAlt":
                case "LeftAltGr": return "Alt";
                case "LeftCommand":
                case "RightCommand": return "Cmd";
            }

            return FormatKeyName(keyName);
        }

        // 一组槽位键的稳定性校验：仅用于端内 dd_rerollcheck / 回归脚本输出
        public static string Join(IEnumerable<string> labels, string separator)
        {
            if (labels == null) return "";
            var sb = new StringBuilder();
            foreach (string label in labels)
            {
                if (sb.Length > 0) sb.Append(separator);
                sb.Append(label);
            }
            return sb.ToString();
        }
    }

    // 一次「按下」在引导流程里的语义判定结果
    public enum ChannelPressDecision
    {
        // 当前没有引导：开始引导
        Begin,
        // 引导中且仍在 0.4 秒防误触窗口内：忽略这次按下（手抖连点）
        IgnoreGuard,
        // 引导中且已过防误触窗口：按同一槽位 = 提前结算
        SettleEarly
    }

    // 引导技纯输入规则：不含 Unity 输入调用，全部判定都由宿主把物理状态喂进来
    public static class ChannelInputRules
    {
        // 防误触窗口：0.4 秒内的重复按下不结算，避免点按开启时因手抖立刻自毁引导
        public const float GuardSeconds = 0.4f;

        public static ChannelPressDecision DecidePress(bool channeling, float elapsedSinceStart)
        {
            if (!channeling) return ChannelPressDecision.Begin;
            if (elapsedSinceStart < GuardSeconds) return ChannelPressDecision.IgnoreGuard;
            return ChannelPressDecision.SettleEarly;
        }

        // 取消优先级：右键（明确放弃）> Esc（未被弹窗占用时）> 翻滚/格挡（玩家想脱身）
        public static bool ShouldCancel(bool rightClick, bool escape, bool escapeBlockedByModal, bool dodge)
        {
            if (rightClick) return true;
            if (escape && !escapeBlockedByModal) return true;
            return dodge;
        }

        // 组合键是否仍然完整按住：任一修饰键先松手都算「已松手」，这是防止组合键卡引导的唯一判据
        public static bool IsComboHeld(bool mainKeyHeld, int modifierCount, int modifiersHeld)
        {
            if (!mainKeyHeld) return false;
            if (modifierCount <= 0) return true;
            return modifiersHeld >= modifierCount;
        }
    }

    // 长按跟踪器：区分「点按开关式引导」与「长按引导」
    // - 0.4 秒窗口内松手 ⇒ 点按：引导继续，等玩家再按同一槽位结算
    // - 过窗仍按住       ⇒ 确认长按：之后一旦组合键被破坏（含修饰键先松）立刻结算，绝不会卡到超时
    public sealed class ChannelHoldTracker
    {
        public bool ConfirmedHold { get; private set; }

        public void Reset()
        {
            ConfirmedHold = false;
        }

        // 返回 true 表示「现在应当结算引导」
        public bool Tick(float elapsedSinceStart, bool comboHeld)
        {
            if (elapsedSinceStart < ChannelInputRules.GuardSeconds) return false;
            if (comboHeld)
            {
                ConfirmedHold = true;
                return false;
            }
            return ConfirmedHold;
        }
    }
}
