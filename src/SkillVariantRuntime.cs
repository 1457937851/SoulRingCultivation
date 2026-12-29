using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // P2 波 · 片 1b · P2-9：随机元素（每次施放随机）—— 宿主薄层（有 Unity，只做「掷骰 + 交棒」）。
    //
    // 分层（p2-wave-spec §7.3-3）：
    //   · 候选集 = 加载期旁表 SkillVariantElementRegistry（同组兄弟的元素，按注册表顺序去重）；
    //   · 抽签数学 = SkillVariantRules（Core 纯函数，可 xUnit 直测）；
    //   · 计划重建 = SkillVariantRules.ApplyRolledElement（复制换 DamageType/TypeRaw + 写 RolledElement）。
    // 本文件唯一存在的理由：**随机源必须在宿主**（Core 零 Unity / 零 UnityEngine.Random，源码锁钉死），
    // 而不是把 Random.value 混进规则层 —— 规则层收 roll01 入参才可复现。
    //
    // 插点（唯一）：SkillSystem.Cast 的「M1 质量 → NotePlan」之间 —— NotePlan 是探针的「本发真正要执行的
    // 计划」定稿点，掷骰必须先于它（否则探针摘要看到的元素与实际执行不符）。**空放 fallback 分支不掷**
    // （规格 m2 已知限制：那条分支是第二条定稿链，本片保持单插点，源码锁钉「调用 1 处」）。
    //
    // 中性（原实例返回，位级等价旧行为）：未注册（未标 random_variant / 组空 / 候选 <2）⇒ 直通；
    // 计划无元素载荷 ⇒ 直通；词表外元素 ⇒ 直通。
    // ============================================================================================
    internal static class SkillVariantRuntime
    {
        /// <summary>
        /// 每次施放掷一次元素并落到计划上（单发固定：本方法只在 Cast 的定稿链调一次，
        /// 域 tick / 引导脉冲复用同一 plan ⇒ 一发之内不重掷，规格 T6）。
        /// </summary>
        public static SkillPrimitivePlan ApplyRandomElement(SkillPrimitivePlan plan)
        {
            if (plan == null) return plan;

            IReadOnlyList<string> candidates;
            if (!SkillVariantElementRegistry.TryGetCandidates(plan.SkillId, out candidates)) return plan;
            if (candidates == null || candidates.Count < 2) return plan;

            string element = SkillVariantRules.RollDamageType(candidates, UnityEngine.Random.value);
            if (string.IsNullOrEmpty(element)) return plan;

            SkillPrimitivePlan rolled = SkillVariantRules.ApplyRolledElement(plan, element);
            return rolled != null ? rolled : plan;
        }
    }
}
