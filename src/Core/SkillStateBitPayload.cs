using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· 线上载荷（纯 Core，零 Unity / BepInEx 引用）
    //
    // 形态：版本化单字符串七段（对齐 13b2 SkillCastVisualPayload 的 ddcastvis1 范式）：
    //   ddcaststate1 \t <type> \t <skill_id> \t <order> \t <slot> \t <value> \t <max>
    //   type: c=channel 引导（value=已引导毫秒，-1=结束哨兵）/ h=charge 充能（value=剩余层数）
    //         / t=toggle 开关（G45 已落地：value 1=开 / 0=关；发送侧总开关
    //         SkillStateBitLimits.ToggleEmitEnabled=true 已翻闸，通道名与七段格式零变更，零协议变更）
    // 整包丢弃原则（不猜、不补、不退回按槽位猜定义）：坏载荷一律 false + 中文 error。
    // ============================================================================================

    /// <summary>状态位类型（线上 type 段的枚举）。</summary>
    public enum SkillStateBitType
    {
        /// <summary>引导态：value = 已引导毫秒（-1 = 结束哨兵）。</summary>
        Channel = 0,
        /// <summary>充能态：value = 剩余层数，max = 层数上限。</summary>
        Charge = 1,
        /// <summary>开关态（协议留位）：本片不发送不消费（dd_vis_morph ZDO 同步）。</summary>
        Toggle = 2,
    }

    /// <summary>
    /// 状态位载荷的纯编解码。解析侧做全部钳制（发送侧只传真源采集值），钳制口径与
    /// <see cref="SkillCostRules.MaxCharges"/> 同源，禁止在此另写第二套上限。
    /// </summary>
    public static class SkillStateBitPayload
    {
        /// <summary>载荷版本头（= 七段布局的版本号）。</summary>
        public const string Header = "ddcaststate1";

        // skill_id 长度上限不在本类另设第二套数字：归一化统一走 SkillCastVisualPayload.NormalizeSkillId，
        // 其内部消费 SkillCastVisualPayload.MaxSkillIdLength（单真源；闸门 P2-2 删除本类死常量）。

        private const char FieldSeparator = '\t';

        /// <summary>type 枚举 → 线上单字符。未知枚举按 t 处理（调用方负责只传合法枚举）。</summary>
        public static char ToChar(SkillStateBitType type)
        {
            switch (type)
            {
                case SkillStateBitType.Channel: return 'c';
                case SkillStateBitType.Charge: return 'h';
                default: return 't';
            }
        }

        /// <summary>value 是否为「引导结束哨兵」（仅 c 型有意义；-1 由解析钳制后保留）。</summary>
        public static bool IsClear(int value)
        {
            return value < 0;
        }

        /// <summary>
        /// 序列化（七段）。skill_id 走 <see cref="SkillCastVisualPayload.NormalizeSkillId"/> 归一
        /// （剥控制字符 + 截断 64，单源复用）；数字一律 InvariantCulture 十进制定式。
        /// </summary>
        public static string Serialize(SkillStateBitType type, string skillId, int order, int slot, int value, int max)
        {
            return string.Concat(
                Header, FieldSeparator.ToString(),
                ToChar(type).ToString(), FieldSeparator.ToString(),
                SkillCastVisualPayload.NormalizeSkillId(skillId), FieldSeparator.ToString(),
                order.ToString(CultureInfo.InvariantCulture), FieldSeparator.ToString(),
                slot.ToString(CultureInfo.InvariantCulture), FieldSeparator.ToString(),
                value.ToString(CultureInfo.InvariantCulture), FieldSeparator.ToString(),
                max.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// 解析 + 钳制。版本头不认 / 段数 ≠ 7 / type 不在 {c,h,t} / value-max 非整数 / skill_id 空 ⇒
        /// false + 中文 error（调用方整包丢弃）。
        /// 钳制：c 型 max ≤ 0 ⇒ 丢（无时长的引导位无意义），value 钳 [-1, max]；
        /// h 型 max 钳 [1, MaxCharges]（= SkillCostRules.MaxCharges 同源），value 钳 [0, max]；
        /// t 型 value 只接受 0/1。
        /// </summary>
        public static bool TryParse(string text, out SkillStateBitType type, out string skillId, out int order, out int slot, out int value, out int max, out string error)
        {
            type = SkillStateBitType.Channel;
            skillId = "";
            order = 0;
            slot = 0;
            value = 0;
            max = 0;
            error = null;
            if (string.IsNullOrEmpty(text))
            {
                error = "状态位载荷为空";
                return false;
            }

            string[] parts = text.Split(FieldSeparator);
            if (parts.Length != 7)
            {
                error = "状态位载荷段数不合法（期望 7 段，实收 " + parts.Length.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }
            if (!string.Equals(parts[0], Header, StringComparison.Ordinal))
            {
                error = "状态位载荷版本不识别：" + parts[0];
                return false;
            }
            char typeChar = parts[1].Length == 1 ? parts[1][0] : '\0';
            switch (typeChar)
            {
                case 'c': type = SkillStateBitType.Channel; break;
                case 'h': type = SkillStateBitType.Charge; break;
                case 't': type = SkillStateBitType.Toggle; break;
                default:
                    error = "状态位类型不识别：" + parts[1];
                    return false;
            }
            skillId = SkillCastVisualPayload.NormalizeSkillId(parts[2]);
            if (skillId.Length == 0)
            {
                error = "状态位 skill_id 为空（拒绝按槽位猜定义）";
                return false;
            }
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out order))
            {
                error = "状态位 order 不合法：" + parts[3];
                return false;
            }
            if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
            {
                error = "状态位 slot 不合法：" + parts[4];
                return false;
            }
            if (!int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = "状态位 value 不合法：" + parts[5];
                return false;
            }
            if (!int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out max))
            {
                error = "状态位 max 不合法：" + parts[6];
                return false;
            }

            switch (type)
            {
                case SkillStateBitType.Channel:
                    if (max <= 0)
                    {
                        error = "引导位无时长（max=" + max.ToString(CultureInfo.InvariantCulture) + "）";
                        return false;
                    }
                    value = ClampInt(value, -1, max);
                    break;
                case SkillStateBitType.Charge:
                    max = ClampInt(max, 1, SkillCostRules.MaxCharges);
                    value = ClampInt(value, 0, max);
                    break;
                default: // Toggle：协议留位，本片不消费；value 只接受 0/1
                    if (value != 0 && value != 1)
                    {
                        error = "开关位 value 只接受 0/1，实收 " + value.ToString(CultureInfo.InvariantCulture);
                        return false;
                    }
                    break;
            }
            return true;
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
