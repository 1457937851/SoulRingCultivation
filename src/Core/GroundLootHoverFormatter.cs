using System;
using System.Globalization;

namespace DouluoDalu
{
    // 地面掉落悬停三态：他人吸收占用（优先）> 他人 30s 归属保护 > 可交互三行
    public enum GroundLootHoverState
    {
        OccupiedByOther,
        ProtectedByOther,
        Interactive
    }

    // 纯输入快照：插件层（GroundLootHoverPatches / BoneUIPatches）负责采集状态与键位标签，本层零 Unity 依赖
    public sealed class GroundLootHoverInput
    {
        // 归属 / 占用状态（可为 null = 无主人、无保护）
        public CoopLootStateMachine State;
        public long LocalPeerId;
        public float Now;

        // 魂环数据
        public int Year;
        public string RingAffixCsv = "";

        // 魂骨数据（IsBone = true 时生效）
        public bool IsBone;
        public string BoneSlot = "";
        public string BoneSpecialIds = "";
        public int EquippedSameSlotYear;   // 已装备同部位年份；0 = 未装备

        // 自身下一环理论上限（含体质加成）与已吸收环数
        public float NextRingCap;
        public int RingsAbsorbed;

        // P2-27 等级门槛采集：-1 = 未采集（不渲染等级要求，保持旧文案不变），
        // 非负 = 玩家当前等级；MaxLevel 为 cfg [成长]魂力等级上限（与 SoulState.LevelCap 同源）
        public int Level = -1;
        public int MaxLevel = 99;

        // 背包容器持有情况
        public bool HasStorageDevice;
        public int BottleCount;

        // 已缩写的动态热键标签（由 ShortcutFormatter 产出，如 "H" / "LShift+E" / "F6"）
        public string AbsorbKeyLabel = "-";
        public string InteractKeyLabel = "E";
        public string AbandonKeyLabel = "-";
    }

    // 工单 07：地面掉落三态悬停与三容器/封存魂环 Tooltip 的纯格式化规则（红绿上限预警 / 容器优先级 / 动态热键）
    public static class GroundLootHoverFormatter
    {
        private const string ColorGreen = "#7FE27F";
        private const string ColorRed = "#FF6B6B";
        private const string ColorGold = "#FFD966";
        private const string ColorGrey = "#B8C0C8";
        private const string ColorKey = "yellow";

        // 态 1 他人吸收占用（非空名字）优先；否则态 2 他人归属保护；其余一律可交互态
        public static GroundLootHoverState DecideState(GroundLootHoverInput input)
        {
            if (input == null || input.State == null) return GroundLootHoverState.Interactive;
            var sm = input.State;
            if (sm.OccupiedByPeerId != 0L && sm.OccupiedByPeerId != input.LocalPeerId
                && !string.IsNullOrWhiteSpace(sm.OccupiedByName))
            {
                return GroundLootHoverState.OccupiedByOther;
            }
            if (sm.OwnerPeerId != 0L && sm.OwnerPeerId != input.LocalPeerId
                && sm.ProtectionRemainingSeconds(input.Now) > 0f)
            {
                return GroundLootHoverState.ProtectedByOther;
            }
            return GroundLootHoverState.Interactive;
        }

        // 整段悬停文本：占用/保护为单行，可交互态为三行（名称 → 上限预警 → 动态操作）
        public static string FormatHover(GroundLootHoverInput input)
        {
            if (input == null) return "";
            GroundLootHoverState state = DecideState(input);
            if (state == GroundLootHoverState.OccupiedByOther)
            {
                return "<color=#FF9A6B>吸收占用中：" + OccupyName(input.State) + "</color>";
            }
            if (state == GroundLootHoverState.ProtectedByOther)
            {
                int secs = (int)Math.Ceiling(input.State.ProtectionRemainingSeconds(input.Now));
                return "<color=" + ColorGold + ">归属：" + OwnerName(input.State) + "（剩余 " + secs + "s）</color>"
                     + "<color=" + ColorRed + ">[锁定]</color>";
            }
            return FormatNameLine(input) + "\n" + FormatCapLine(input) + "\n" + FormatActionLine(input);
        }

        // 第 1 行：年份着色名称 + 完整词缀明细（魂骨为年份/部位/基础/特殊词条）
        public static string FormatNameLine(GroundLootHoverInput input)
        {
            if (input == null) return "";
            if (input.IsBone)
            {
                // 名字基干走唯一单源 BoneVisualRules.BaseName（裸数字年份、禁千分位）；本处只再拼数值/特殊段。
                string line = "<color=#" + MonsterYearColorRules.RingBodyHex(input.Year) + ">"
                    + BoneVisualRules.BaseName(input.BoneSlot, input.Year) + "</color>";
                var probe = new BoneEntry { Slot = input.BoneSlot, Year = input.Year };
                line += " <color=#C9B98A>生命+" + probe.CalcHpPct().ToString("0")
                      + "% 伤害+" + probe.CalcDmgPct().ToString("0") + "%</color>";
                string special = BoneSpecial.DisplayCsv(input.BoneSpecialIds, input.Year);
                if (special.Length > 0) line += " <color=#C9B98A>特殊：" + special + "</color>";
                return line;
            }

            string ringLine = "<color=#" + MonsterYearColorRules.RingBodyHex(input.Year) + ">魂环·" + input.Year + "年</color>";
            string affix = Affix.Display(input.RingAffixCsv);
            if (affix.Length > 0) ringLine += " <color=#9BE7FF>词缀：" + affix + "</color>";
            return ringLine;
        }

        // 第 2 行：相对自身下一环理论上限的红/绿安全或超限预警（魂骨为部位与同部位年份比较）
        public static string FormatCapLine(GroundLootHoverInput input)
        {
            if (input == null) return "";
            if (input.IsBone)
            {
                string slotName = SoulBoneRules.SlotName(input.BoneSlot);
                if (input.EquippedSameSlotYear <= 0)
                {
                    return "<color=" + ColorGreen + ">部位：" + slotName + " · 未装备（可融合）</color>";
                }
                if (input.Year > input.EquippedSameSlotYear)
                {
                    return "<color=" + ColorGreen + ">部位：" + slotName + " · 已装备 " + Num(input.EquippedSameSlotYear)
                         + " 年（此骨更高，可替换 ↑）</color>";
                }
                return "<color=" + ColorGrey + ">部位：" + slotName + " · 已装备 " + Num(input.EquippedSameSlotYear)
                     + " 年（此骨较低，仅可存箱/转交）</color>";
            }

            int slot = NextSlot(input.RingsAbsorbed);
            if (input.NextRingCap <= 0f)
            {
                return "<color=" + ColorGrey + ">下一环（第 " + slot + " 环）上限未就绪</color>";
            }
            int cap = CapInt(input.NextRingCap);
            string line;
            if (input.Year <= input.NextRingCap)
            {
                line = "<color=" + ColorGreen + ">安全：" + Num(input.Year) + " 年 ≤ 第 " + slot
                     + " 环上限 " + Num(cap) + " 年</color>";
            }
            else
            {
                line = "<color=" + ColorRed + ">越级超限：" + Num(input.Year) + " 年 > 第 " + slot
                     + " 环上限 " + Num(cap) + " 年（强吸将触发 4 轮灵魂震荡）</color>";
            }
            return line + FormatLevelHint(input, slot);
        }

        // P2-27 等级要求尾注（只读采集值，不在本层另算 10*N）：
        // 判据与宿主四道吸水闸同走 SoulProgression.CanAbsorbRingAtLevel，避免 UI 与实际拦截口径分叉。
        // Level < 0 = 调用方未采集（旧调用点/测试），整段不渲染。
        // 满环（RingsAbsorbed >= MaxSlots）= 已无可吸的下一环：等级尾注同样整段不渲染——
        // 否则会拿“下一环要求”去提示一个永远吸不进的槽（NextSlot 已钳到 MaxSlots，文案会变成“才能吸收第 9 环”
        // 这种与事实相矛盾的尾注，属年份波 A 端内回归记债②）。
        private static string FormatLevelHint(GroundLootHoverInput input, int slot)
        {
            if (input.Level < 0) return "";
            if (input.RingsAbsorbed >= SkillSlotRules.MaxSlots) return "";
            int required = SoulProgression.RequiredLevelForNextRing(input.RingsAbsorbed, input.MaxLevel);
            if (SoulProgression.CanAbsorbRingAtLevel(input.Level, input.RingsAbsorbed, input.MaxLevel))
            {
                return " <color=" + ColorGrey + ">· 需 Lv." + required + "（已满足）</color>";
            }
            return " <color=" + ColorRed + ">· 需先升到 Lv." + required + " 才能吸收第 " + slot
                 + " 环（当前 Lv." + input.Level + "）</color>";
        }

        // 第 3 行：动态操作提示（吸收键 / 封装容器高亮 / 自身保护期内放弃归属；魂骨为拾取）
        public static string FormatActionLine(GroundLootHoverInput input)
        {
            if (input == null) return "";
            string line;
            if (input.IsBone)
            {
                line = "[<color=" + ColorKey + "><b>" + Key(input.InteractKeyLabel) + "</b></color>] 拾取魂骨";
            }
            else
            {
                line = "[<color=" + ColorKey + "><b>" + Key(input.AbsorbKeyLabel) + "</b></color>] 原地吸收 "
                     + PackageHint(input);
            }
            if (IsSelfProtected(input))
            {
                line += " [<color=" + ColorKey + "><b>" + Key(input.AbandonKeyLabel) + "</b></color>] 放弃归属";
            }
            return line;
        }

        // 封装提示：储环器优先不耗 > 聚环瓶消耗 1 瓶 > 两者皆无灰显
        private static string PackageHint(GroundLootHoverInput input)
        {
            string key = "[<color=" + ColorKey + "><b>" + Key(input.InteractKeyLabel) + "</b></color>] ";
            if (input.HasStorageDevice && input.BottleCount > 0)
            {
                return key + "<color=" + ColorGreen + ">储环器（优先不耗）</color>/<color=" + ColorGrey
                     + ">聚环瓶（消耗 1 瓶）</color>封装";
            }
            if (input.HasStorageDevice)
            {
                return key + "<color=" + ColorGreen + ">储环器（优先不耗）</color>封装";
            }
            if (input.BottleCount > 0)
            {
                return key + "<color=" + ColorGreen + ">聚环瓶（消耗 1 瓶）</color>封装";
            }
            return "<color=" + ColorGrey + ">[" + Key(input.InteractKeyLabel) + "] 无容器可封装（需储环器或聚环瓶）</color>";
        }

        private static bool IsSelfProtected(GroundLootHoverInput input)
        {
            var sm = input.State;
            return sm != null && sm.OwnerPeerId != 0L && sm.OwnerPeerId == input.LocalPeerId
                && sm.ProtectionRemainingSeconds(input.Now) > 0f;
        }

        // ---------- 三容器 / 封存魂环背包 Tooltip（供 BoneUIPatches 消费） ----------

        public static string FormatBottleTooltip(int bottleCount, int ringsAbsorbed, float nextRingCap)
        {
            // 定义句已由 JotunnItems 物品描述给出（一次性魂导器…吸收时消耗 1 瓶），此处只补操作方式、持有量与下一环上限
            string text = "\n<color=" + ColorGrey + ">对准地面魂环按 [<color=" + ColorKey + "><b>E</b></color>] 封装 · 持有 "
                        + Math.Max(0, bottleCount) + " 瓶";
            if (nextRingCap > 0f)
            {
                text += " · 当前下一环（第 " + NextSlot(ringsAbsorbed) + " 环）理论上限 " + Num(CapInt(nextRingCap)) + " 年";
            }
            text += "</color>";
            return text;
        }

        public static string FormatStorageTooltip(int ringsAbsorbed, float nextRingCap)
        {
            string text = "\n<color=#C9A9FF>储环器：永久魂导器——携带在身即可无限次把地面魂环封装为「封存魂环」带走，"
                        + "优先于聚环瓶使用且不消耗。</color>";
            if (nextRingCap > 0f)
            {
                text += "\n<color=" + ColorGrey + ">当前下一环（第 " + NextSlot(ringsAbsorbed) + " 环）理论上限 "
                      + Num(CapInt(nextRingCap)) + " 年</color>";
            }
            return text;
        }

        public static string FormatSealedRingTooltip(int year, string affixCsv, float nextRingCap, int ringsAbsorbed, string absorbKeyLabel)
        {
            string text = "\n<color=" + ColorGrey + ">已封存魂环：可存箱 / 过传送门 / 转交队友，按 ["
                        + Key(absorbKeyLabel) + "] 吸收</color>";
            string affix = Affix.Display(affixCsv);
            if (affix.Length > 0)
            {
                text += "\n<color=#9BE7FF>封存词缀：" + affix + "</color>";
            }
            if (nextRingCap > 0f)
            {
                int slot = NextSlot(ringsAbsorbed);
                int cap = CapInt(nextRingCap);
                if (year <= nextRingCap)
                {
                    text += "\n<color=" + ColorGreen + ">吸收安全：" + Num(year) + " 年 ≤ 第 " + slot
                          + " 环上限 " + Num(cap) + " 年</color>";
                }
                else
                {
                    text += "\n<color=" + ColorRed + ">越级超限：" + Num(year) + " 年 > 第 " + slot
                          + " 环上限 " + Num(cap) + " 年（吸收将触发 4 轮灵魂震荡）</color>";
                }
            }
            return text;
        }

        // ---------- 内部辅助 ----------

        private static int NextSlot(int ringsAbsorbed)
        {
            int slot = ringsAbsorbed + 1;
            if (slot < 1) slot = 1;
            // M8-17：下一环目标槽钳制到当前最大魂环数（满环后 hover 不再显示永远吸不到的槽号）
            if (slot > SkillSlotRules.MaxSlots) slot = SkillSlotRules.MaxSlots;
            return slot;
        }

        private static int CapInt(float nextRingCap)
        {
            return (int)Math.Round(nextRingCap);
        }

        private static string Num(int value)
        {
            return value.ToString("N0", CultureInfo.InvariantCulture);
        }

        private static string Key(string label)
        {
            return string.IsNullOrEmpty(label) ? "-" : label;
        }

        private static string OccupyName(CoopLootStateMachine sm)
        {
            return (sm != null && !string.IsNullOrWhiteSpace(sm.OccupiedByName)) ? sm.OccupiedByName : "队友";
        }

        private static string OwnerName(CoopLootStateMachine sm)
        {
            return (sm != null && !string.IsNullOrWhiteSpace(sm.OwnerName)) ? sm.OwnerName : "归属者";
        }

    }
}
