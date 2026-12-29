using System;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B1（2026-12-23）工坊 fixed_ring 保存联动纯规则（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §5.1（尘拍板口径 4）/ §10 Q14。
    //
    // 联动语义：
    //   · 触发条件：def.FixedRing ∈ 1..9 且 ≠ 7；def.WuhunId == 当前武魂（未觉醒 ⇒ 不触发）；
    //   · 路线上该槽已有技能 X 且 X ≠ def.SkillId ⇒ 保存前黄字提醒「路线上已有 {X}，保存会替换掉」，
    //     保存成功后把路线该槽设为 def.SkillId（走 GrowthRouteRuntime.TrySetRouteSlot，宿主接）；
    //   · 路线上该槽为空 ⇒ 不改路线、不提示（联动只做「替换已安排」）；
    //   · 该槽已获得（玩家已吸出技能、锁定不可改）⇒ 不改路线，提示改口径
    //     「第 N 魂技已获得（{XXX}），路线不可改（不影响该定义）」（Q14）；
    //   · 非本武魂 / 未觉醒 / FixedRing 为 0 或 7 ⇒ 不出提示、不改路线。
    // 反向（路线面板改槽 N）不改工坊定义；面板可显示灰字「原必定技：{Y}（被路线覆盖）」。
    // 零 Unity / BepInEx 依赖；零 catch；纯静态无状态。
    // ============================================================================================

    /// <summary>工坊 fixed_ring 保存联动判定结果类别。</summary>
    public enum GrowthRouteForgeEffect
    {
        /// <summary>不联动（fixed_ring 未设 / 7 / 非本武魂 / 未觉醒 / 路线该槽为空）。</summary>
        None = 0,
        /// <summary>路线该槽已是 def.SkillId（无需改、无需提示）。</summary>
        SameSkill = 1,
        /// <summary>路线该槽已有别的技能 X ⇒ 提示「路线上已有 X，保存会替换掉」+ 保存后把该槽设为 def.SkillId。</summary>
        ReplaceSlot = 2,
        /// <summary>该槽已获得（锁定不可改）⇒ 不改路线，提示「第 N 魂技已获得（X），路线不可改（不影响该定义）」。</summary>
        SlotAcquired = 3
    }

    /// <summary>工坊 fixed_ring 联动决策（纯值）。</summary>
    public sealed class GrowthRouteForgeDecision
    {
        public GrowthRouteForgeEffect Effect;
        /// <summary>联动的路线槽（= def.FixedRing，1..9 且 ≠ 7；未联动时为 0）。</summary>
        public int Slot;
        /// <summary>路线该槽原有 skillId（ReplaceSlot 时非空）。</summary>
        public string ExistingSkillId = "";
        public string ExistingSkillName = "";
        public string NewSkillId = "";
        /// <summary>保存前黄字提醒（无提示时为空串）。</summary>
        public string HintZh = "";
        /// <summary>true ⇒ 该提示应渲染为黄字警示行。</summary>
        public bool Warn;
        /// <summary>true ⇒ 保存成功后宿主应把路线该槽设为 NewSkillId。</summary>
        public bool ShouldSetRouteSlot;
    }

    public static class GrowthRouteForgeRules
    {
        /// <summary>冲突黄字提醒逐字文案（spec §5.1 / 尘拍板口径 4）。</summary>
        public const string RouteConflictPrefixZh = "路线上已有 ";
        public const string RouteConflictSuffixZh = "，保存会替换掉";

        /// <summary>已获得槽的提醒逐字模板（Q14：不改路线，仅提示）。</summary>
        public const string SlotAcquiredPrefixZh = "第 ";
        public const string SlotAcquiredMiddleZh = " 魂技已获得（";
        public const string SlotAcquiredSuffixZh = "），路线不可改（不影响该定义）";

        /// <summary>反向灰字提示（路线面板显示固定环被路线覆盖；spec §5.1 末段）。</summary>
        public const string CoveredFixedPrefixZh = "原必定技：";
        public const string CoveredFixedSuffixZh = "（被路线覆盖）";

        /// <summary>「路线上已有 {existingSkillName}，保存会替换掉」（逐字）。</summary>
        public static string FixedRingRouteConflictHint(string existingSkillName)
        {
            return RouteConflictPrefixZh + (existingSkillName ?? "") + RouteConflictSuffixZh;
        }

        /// <summary>「第 N 魂技已获得（{skillName}），路线不可改（不影响该定义）」（逐字）。</summary>
        public static string SlotAcquiredHintZh(int slot, string skillName)
        {
            return SlotAcquiredPrefixZh + slot.ToString(CultureInfo.InvariantCulture) + SlotAcquiredMiddleZh
                + (skillName ?? "") + SlotAcquiredSuffixZh;
        }

        /// <summary>「原必定技：{name}（被路线覆盖）」（路线面板灰字）。</summary>
        public static string CoveredFixedHintZh(string fixedSkillName)
        {
            return CoveredFixedPrefixZh + (fixedSkillName ?? "") + CoveredFixedSuffixZh;
        }

        /// <summary>
        /// 工坊保存 fixed_ring 定义时的路线联动判定（纯函数，不写任何状态）。
        /// </summary>
        /// <param name="fixedRing">def.FixedRing（0..9）。</param>
        /// <param name="defWuhunId">def.WuhunId。</param>
        /// <param name="defSkillId">def.SkillId。</param>
        /// <param name="defSkillName">def.Name（仅留档）。</param>
        /// <param name="currentWuhunId">玩家当前武魂（soul.SoulId；空 = 未觉醒）。</param>
        /// <param name="route">玩家当前路线（null 安全）。</param>
        /// <param name="acquiredSkillIdAtSlot">该槽已获得的技能 id（空 = 未获得；宿主按 LearnedSkills 的 Slot==FixedRing 取）。</param>
        /// <param name="acquiredSkillNameAtSlot">该槽已获得的技能名（空则回落 id）。</param>
        /// <param name="skillNameOf">路线该槽 skillId → 显示名（可 null：回落 skillId）。</param>
        public static GrowthRouteForgeDecision Evaluate(
            int fixedRing,
            string defWuhunId,
            string defSkillId,
            string defSkillName,
            string currentWuhunId,
            GrowthRouteState route,
            string acquiredSkillIdAtSlot,
            string acquiredSkillNameAtSlot,
            Func<string, string> skillNameOf)
        {
            var decision = new GrowthRouteForgeDecision
            {
                Effect = GrowthRouteForgeEffect.None,
                Slot = 0,
                NewSkillId = defSkillId ?? "",
                HintZh = "",
                Warn = false,
                ShouldSetRouteSlot = false
            };

            if (fixedRing < 1 || fixedRing > GrowthRouteRules.SlotCount) return decision;
            if (fixedRing == GrowthRouteRules.TrueBodySlot) return decision;
            if (string.IsNullOrEmpty(currentWuhunId)) return decision;                 // 未觉醒
            if (!string.Equals(defWuhunId ?? "", currentWuhunId, StringComparison.Ordinal)) return decision;

            decision.Slot = fixedRing;

            // 该槽已获得（锁定不可改）：不改路线，只提示（Q14）
            if (!string.IsNullOrEmpty(acquiredSkillIdAtSlot))
            {
                string name = string.IsNullOrEmpty(acquiredSkillNameAtSlot) ? acquiredSkillIdAtSlot : acquiredSkillNameAtSlot;
                decision.Effect = GrowthRouteForgeEffect.SlotAcquired;
                decision.ExistingSkillId = acquiredSkillIdAtSlot;
                decision.ExistingSkillName = name;
                decision.HintZh = SlotAcquiredHintZh(fixedRing, name);
                decision.Warn = true;
                decision.ShouldSetRouteSlot = false;
                return decision;
            }

            // 路线属于别的武魂 ⇒ 当无路线（绝不改别的武魂的路线）
            string existing = "";
            if (route != null && string.Equals(route.WuhunId ?? "", currentWuhunId, StringComparison.Ordinal))
                existing = GrowthRouteRules.GetSlot(route.Slots, fixedRing);

            if (string.IsNullOrEmpty(existing)) return decision;                       // 空槽 ⇒ 不联动
            if (string.Equals(existing, defSkillId ?? "", StringComparison.Ordinal))
            {
                decision.Effect = GrowthRouteForgeEffect.SameSkill;
                decision.ExistingSkillId = existing;
                decision.ExistingSkillName = ResolveName(existing, skillNameOf);
                return decision;
            }

            string existingName = ResolveName(existing, skillNameOf);
            decision.Effect = GrowthRouteForgeEffect.ReplaceSlot;
            decision.ExistingSkillId = existing;
            decision.ExistingSkillName = existingName;
            decision.HintZh = FixedRingRouteConflictHint(existingName);
            decision.Warn = true;
            decision.ShouldSetRouteSlot = true;
            return decision;
        }

        /// <summary>
        /// 保存成功后把联动决策写进草稿路线（纯规则，返回是否改动）：
        /// 只有 Effect == ReplaceSlot（ShouldSetRouteSlot）才写槽；路线 WuhunId 必须与 NewSkillId 所属武魂一致由调用方保证。
        /// </summary>
        public static bool ApplyDecisionToRoute(GrowthRouteState route, GrowthRouteForgeDecision decision)
        {
            if (route == null || decision == null) return false;
            if (!decision.ShouldSetRouteSlot) return false;
            if (decision.Slot < 1 || decision.Slot > GrowthRouteRules.SlotCount) return false;
            if (decision.Slot == GrowthRouteRules.TrueBodySlot) return false;
            if (string.IsNullOrEmpty(decision.NewSkillId)) return false;
            string current = GrowthRouteRules.GetSlot(route.Slots, decision.Slot);
            if (string.Equals(current, decision.NewSkillId, StringComparison.Ordinal)) return false;
            return GrowthRouteRules.SetSlot(route.Slots, decision.Slot, decision.NewSkillId);
        }

        private static string ResolveName(string skillId, Func<string, string> skillNameOf)
        {
            if (skillNameOf != null)
            {
                string name = skillNameOf(skillId);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            return skillId ?? "";
        }
    }
}
