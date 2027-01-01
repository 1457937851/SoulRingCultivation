using System;

namespace DouluoDalu
{
    // 角色面板「可吸收魂环」行 v2（2026-12-30 尘拍板；真源 .scratch/mp-shock-dynamic-cap/mockup-absorb-hint.md「v2 节」）：
    //   主数值 = 当前状态下能吸收的上限（动态上限 D = max(有效上限 E, 按 最大生命+当前 ShieldHP 反解的年份)）；
    //   括号段 = 加成来源拆解（顺序 基础 → 体质 → 血量/护盾，只列非零项）；无任何加成时不写括号（也不再有「· 当前可扛」）。
    // 本类只做**纯算术模型**（切分数字 / 出不出括号 / 折点位置）——xUnit 直测；文案与 <color> 标签在视图层拼（零新本地化键，键数仍 574）。
    // 取整一律向下（ShockYearFormatRules.CapYearToInt）：主数值 / 基础 / 血量护盾增量都按同一个「可承受年」口径，宁可少报不虚报。
    public enum AbsorbHintSegments
    {
        NoneOnly = 0,        // 无拆解项：走 single 模板（无括号）——样图状态 1
        PhysiqueOnly = 1,    // 仅体质：both 模板，单行不折——样图状态 2
        PoolOnly = 2,        // 仅血量/护盾：both 模板，折在「（基础」前——样图状态 3
        PhysiqueAndPool = 3, // 两者都有：both 模板，折在「· 体质」前——样图状态 4
    }

    public struct AbsorbHintBreakdown
    {
        public int MainYear;        // 主数值：floor(D)（= 当前状态下能吸收的上限）
        public int BaseYear;        // 基础：floor(B)（正常槽位上限，不含体质）
        public int PhysiquePct;     // 体质加成百分数（四舍五入到整数；无体质加成时 0）
        public int PoolDeltaYears;  // 血量/护盾加成年数 = floor(D) − floor(E)（相对体质后的有效上限算）
        public AbsorbHintSegments Segments;
    }

    public static class AbsorbHintRules
    {
        // 体质加成判据（沿用 v1 口径：|E − B| ≥ 0.05 才算有体质加成）
        public const float PhysiqueEpsilon = 0.05f;

        // 由三个上限值（B 正常 / E 有效含体质 / D 动态）推出显示模型。
        // 防御：非有限 / ≤0 ⇒ CapYearToInt 给 0；delta < 0（理论不可达，D ≥ E 恒成立）钳到 0（不显示负加成）。
        public static AbsorbHintBreakdown Build(float baseCap, float effectiveCap, float dynamicCap)
        {
            int baseYear = ShockYearFormatRules.CapYearToInt(baseCap);
            int effYear = ShockYearFormatRules.CapYearToInt(effectiveCap);
            int mainYear = ShockYearFormatRules.CapYearToInt(dynamicCap);
            int delta = mainYear - effYear;
            if (delta < 0) delta = 0;

            bool hasPhysique = float.IsFinite(baseCap) && float.IsFinite(effectiveCap) && baseCap > 0f
                && Math.Abs(effectiveCap - baseCap) >= PhysiqueEpsilon;
            int pct = 0;
            if (hasPhysique)
            {
                pct = (int)Math.Round(((double)effectiveCap / baseCap - 1.0) * 100.0, MidpointRounding.AwayFromZero);
            }

            bool hasPool = delta > 0;
            AbsorbHintSegments seg = hasPhysique
                ? (hasPool ? AbsorbHintSegments.PhysiqueAndPool : AbsorbHintSegments.PhysiqueOnly)
                : (hasPool ? AbsorbHintSegments.PoolOnly : AbsorbHintSegments.NoneOnly);

            return new AbsorbHintBreakdown
            {
                MainYear = mainYear,
                BaseYear = baseYear,
                PhysiquePct = pct,
                PoolDeltaYears = delta,
                Segments = seg,
            };
        }

        // 括号内「基础」的数字段：< 10000 只给原数（括号内省略「年」字，避免一行出现三次「年」）；
        // ≥ 10000 带单位（「150 万年」），避免出现孤零零的「150 万」看不出单位。
        public static string BaseSegmentNumber(int baseYear)
        {
            int y = baseYear < 0 ? 0 : baseYear;
            return ShockYearFormatRules.IsWan(y) ? ShockYearFormatRules.Text(y) : ShockYearFormatRules.NumberText(y);
        }

        // 折行位置（视图层据此在拼接时插换行符；本地化模板里不写死折行——状态 2/3/4 共用 both 模板、折点不同）
        public static bool BreaksBeforeOpenParen(AbsorbHintSegments s) { return s == AbsorbHintSegments.PoolOnly; }
        public static bool BreaksBeforePhysique(AbsorbHintSegments s) { return s == AbsorbHintSegments.PhysiqueAndPool; }
    }
}
