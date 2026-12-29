using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // v3.2 第 3 步：额度（成长预算）纯规则——纯核心层，零 Unity / BepInEx / Harmony 引用。
    //
    // 【已弃用 2026-12-10，积分制取代，保留身份】
    //   尘拍板 I1 乙：施放判据已翻成「积分引擎剩余积分 < 0」（ SkillForgeBudget.Score → SkillForgeIntegralRules），
    //   本类的额度公式（基础 + Σ 魂环年份档分）不再参与任何判定；SkillSystem 只打审计日志、
    //   SkillForgeEditing.ComputeBudgetSoftHint 也已直读积分引擎。本体逻辑**零改动保留**（不删文件、不改断言），
    //   cfg [治理-成长预算] 两键同理保留身份（1.0 前不删不 bump），原因：旧签名/旧 xUnit 锁与
    //   宿主配置历史值都还挂在它上面，删掉只会制造无收益的连带改动。
    //
    // 公式（设计稿 §3.1）：额度 = BaseBudget + Σ RingTierIndex(每枚已吸收魂环年份)
    //   · 年份档单源复用 MonsterScalingRules.RingTierIndex（0=十年…5=百万年，tier 索引直接当分），
    //     本类禁另写年份边界字面量（一律走 RingTierIndex 单源）；
    //   · 数据源 = SoulState.Rings，施放时现算，零存档字段、零 ZDO/RPC、零换包；
    //   · BaseBudget 出厂常量 20（设计稿 §10#4 低优先级：观察后再决定是否 cfg 化系数，先常量）。
    //
    // 双闸分层（与治理钳制两层，谁也不能替代谁）：
    //   钳制 = 绝对天花板（SkillGovernanceRules/RuntimeLimits 的 dmg_scale≤10 等 8 键，防超模防炸服）；
    //   额度 = 个人成长线（本类，随魂环年份只涨不跌——魂环吸收不可逆，正向成长，无回退路径问题）。
    // ============================================================================================

    /// <summary>施放硬闸判定结果（数字随判定一并给出，拒绝提示与审计共用同一实例口径）。</summary>
    public sealed class PlayerBudgetVerdict
    {
        public bool Allowed = true;
        public float Score;
        public float BaseBudget;
        public int RingTierSum;
        public float Budget;
        public string ReasonKey = "";

        public bool Denied { get { return !Allowed; } }
    }

    /// <summary>
    /// 成长额度纯函数（基础 + Σ 魂环年份档分）。
    /// <para>【已弃用 2026-12-10，积分制取代，保留身份】：施放判据不再读本类（改读积分引擎剩余积分 &lt; 0），
    /// 本体逻辑零改动保留供旧签名/旧锁/审计对照。</para>
    /// </summary>
    public static class PlayerBudgetRules
    {
        /// <summary>出厂基础额度（单源常量；cfg [治理-成长预算]基础额度 缺省即本值）。</summary>
        public const float DefaultBaseBudget = 20f;

        /// <summary>额度闸出厂开关（默认开）。</summary>
        public const bool DefaultGateEnabled = true;

        /// <summary>额度硬闸拒绝提示的本地化键（L 表；数字经 <see cref="DenyDetail"/> 拼接）。</summary>
        public const string DenyReasonKey = "soulbudget_deny_detail";

        /// <summary>Σ RingTierIndex(每枚已吸收魂环年份)——年份档单源复用，本类不另写边界。</summary>
        public static int RingTierSum(IEnumerable<AbsorbedRingRecord> rings)
        {
            if (rings == null) return 0;
            int sum = 0;
            foreach (var ring in rings)
            {
                if (ring != null) sum += MonsterScalingRules.RingTierIndex(ring.Year);
            }
            return sum;
        }

        /// <summary>额度 = 基础 + Σ 魂环年份档分（纯函数，表驱动直测）。</summary>
        public static float BudgetFor(float baseBudget, IEnumerable<AbsorbedRingRecord> rings)
        {
            return baseBudget + RingTierSum(rings);
        }

        /// <summary>
        /// 施放硬闸判定（纯函数，设计稿 §3.2 第二闸）：
        ///   gateEnabled=false → 一律放行（cfg 额度闸开关关掉的旁路，房主锁，全端同值）；
        ///   score ≤ budget → 放行；score &gt; budget → 权威硬拒（ReasonKey=<see cref="DenyReasonKey"/>）。
        /// 放行与拒绝都带完整数字（Score/Budget/BaseBudget/RingTierSum），调用方提示与审计同实例。
        /// 额度经 <see cref="BudgetFor"/> 单源（公式只此一份，禁另写 baseBudget + RingTierSum）。
        /// </summary>
        public static PlayerBudgetVerdict Evaluate(float score, float baseBudget, IEnumerable<AbsorbedRingRecord> rings, bool gateEnabled)
        {
            var verdict = new PlayerBudgetVerdict();
            verdict.Score = score;
            verdict.BaseBudget = baseBudget;
            verdict.RingTierSum = RingTierSum(rings);
            verdict.Budget = BudgetFor(baseBudget, rings);
            if (!gateEnabled || score <= verdict.Budget) return verdict;
            verdict.Allowed = false;
            verdict.ReasonKey = DenyReasonKey;
            return verdict;
        }

        /// <summary>拒绝提示 detail 人话（本地化键 + 数字；单源，宿主只透传不拼串）。</summary>
        public static string DenyDetail(PlayerBudgetVerdict verdict)
        {
            if (verdict == null) return "";
            return L.F(DenyReasonKey,
                Fmt(verdict.Score), Fmt(verdict.Budget), Fmt(verdict.BaseBudget), verdict.RingTierSum);
        }

        private static string Fmt(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
