using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DouluoDalu
{
    /// <summary>
    /// C 波 · S2 · C1（免死金牌）**触发载荷运行时**：护印保命之后的那一段——回 %X 血 + 清负面 + 进冷却。
    ///
    /// <para><b>它不管保命</b>：保底 1 血、核销次数、反爆全在 <c>CombatPatches.PatchCombatApplyDamage.Prefix</c>
    /// 的原路径里（一个字都没动）。本类只回答一件事：「这次保命之后，要不要顺手做点什么」。</para>
    ///
    /// <para><b>为什么挂在 Postfix（规格 B1，R2 的核心修订）</b>：拦截有两条分支——<c>AppliedDamage &gt; 0.0001</c>
    /// 时只改 <c>hit.m_damage</c>（**这是 hp&gt;1 的常见路径，不调 SetHealth**），只有 <c>hp ≤ 1</c> 才走 SetHealth。
    /// 所以「回血」既不能写在 Prefix 的 SetHealth 旁边，也不能写在 if/else 之后：原版 <c>ApplyDamage</c> 还没执行，
    /// 先回的血会被随后这笔伤害吃掉，且触顶钳制会按受击前的血算错（hp90/max100/heal30 会得 11 而不是 31）。
    /// Postfix 里两条分支都结算完了（血恰为 1），<c>1 + heal</c> 才成立。</para>
    ///
    /// <para><b>零新 RPC / 零新 ZDO</b>（规格 §1.4）：护印账本、本旁表、回血/清负面/写冷却全在本机 owner 端
    /// （<c>ApplyDamage</c> 只对 <c>IsOwner()</c> 的本地玩家跑）。客机上你自己是 owner，队友护印互不可见也互不干扰。</para>
    /// </summary>
    public static class DeathWardSaveRuntime
    {
        /// <summary>一次护印的触发载荷快照（由 <c>ApplySingleBuffEntry</c> 在护印真正落账时写入）。</summary>
        private sealed class Profile
        {
            /// <summary>施放时该技的 skill_id（日志/回落查找用；空 = 基线技无 id）。</summary>
            public string SkillId = "";

            /// <summary>施放时该技的魂技序号（写冷却的主键：Order 是稳定不变的获得顺序）。</summary>
            public int Order;

            /// <summary>折好的三键计划（HasAny = false 时本类整段 inert）。</summary>
            public DeathWardSavePlan Plan = DeathWardSavePlan.None;

            /// <summary>护印条目的到期时刻（防旧 profile 串新护印，规格 R4）；+∞ = 开关技的无限护印。</summary>
            public float ExpireAt = float.PositiveInfinity;
        }

        // 每 SoulState 单槽：新护印覆盖旧 profile（与 DeathWardRuntime.WardCastProfile / BlinkOnHitRuntime 同口径）。
        // 弱键 ⇒ 玩家对象销毁即自动可回收；退世界另有 ClearAll 确定性清场。
        private static readonly ConditionalWeakTable<SoulState, Profile> s_profiles =
            new ConditionalWeakTable<SoulState, Profile>();

        /// <summary>
        /// 登记/覆盖本 soul 的触发载荷（由 <c>SkillPayloadExecutor.ApplySingleBuffEntry</c> 在
        /// <c>stat=death_ward</c> 真正落账之后调用）。<paramref name="plan"/>.HasAny = false 时**不登记**
        /// （不写 profile ⇒ OnSaved 走不到 ⇒ 逐字节旧行为，规格 G3）。
        /// </summary>
        /// <param name="durationSeconds">护印条目的存续（开关技 = +∞）；≤0 视为永久。</param>
        public static void Register(SoulState soul, string skillId, int order, DeathWardSavePlan plan,
            float durationSeconds, float now)
        {
            if (soul == null) return;
            if (!plan.HasAny)
            {
                // 这条护印没写任何 on_lethal_* ⇒ 必须把上一条的 profile 摘掉，否则旧技的载荷会串到新护印上
                // （同一 soul 单槽，旧 profile 不摘就是 R4 的「串档」）。
                s_profiles.Remove(soul);
                return;
            }

            var profile = new Profile
            {
                SkillId = skillId ?? "",
                Order = order,
                Plan = plan,
                ExpireAt = durationSeconds > 0f && !float.IsInfinity(durationSeconds)
                    ? now + durationSeconds
                    : float.PositiveInfinity
            };
            // ConditionalWeakTable 没有索引器：Remove + Add 才是「覆盖」的确定写法
            //（Add 对已存在的键会抛 ArgumentException，不能只写 Add）。
            s_profiles.Remove(soul);
            s_profiles.Add(soul, profile);
        }

        /// <summary>
        /// 保命结算后调用（<c>PatchCombatApplyDamage.Postfix</c>，此时原版已把血打到 1）。
        /// 按序执行：① 回血 ② 清负面 ③ 写冷却（规格 G1 的顺序；G4 的「技能不在已学列表」只跳过 ③）。
        /// 找不到 profile / 已过期 ⇒ 直接返回 false（**不额外动作**：反爆仍由 Prefix 外层按原逻辑执行）。
        /// </summary>
        /// <returns>真的执行了任一载荷 ⇒ true（端内回归/日志用）。</returns>
        public static bool OnSaved(Player player, SoulState soul, float now)
        {
            if (player == null || soul == null) return false;
            try
            {
                Profile profile;
                if (!s_profiles.TryGetValue(soul, out profile) || profile == null) return false;
                if (now > profile.ExpireAt)
                {
                    // 旧 profile 未过期判据（规格 R4）：这一发护印已经到期，profile 是上一轮的残留 ⇒ 不执行。
                    s_profiles.Remove(soul);
                    return false;
                }

                // 试放抑制态不动本体（§0.3-5：写本体状态的新运行时同一条纪律）。
                if (!ForgePreviewRules.ShouldTouchLocalBody(SkillChoreography.SuppressFor(player))) return false;

                // 一次性消费：先摘 profile 再执行，保证「同一帧第二次 ApplyDamage」不会吃到第二份回血（规格 R2 缓解）。
                s_profiles.Remove(soul);

                DeathWardSavePlan plan = profile.Plan;
                float maxHp = player.GetMaxHealth();

                // ① 回血：heal = heal_pct% × 上限血；setHealth(min(maxHp, hp + heal))，hp 此刻恰为 1。
                float heal = DeathWardSaveRules.ComputeHealAmount(maxHp, plan.HealPct);
                if (heal > 0f)
                {
                    float hpBefore = player.GetHealth();
                    float target = DeathWardSaveRules.ComputeSavedHealth(hpBefore, heal, maxHp);
                    player.SetHealth(target);
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[DeathWard] 免死载荷回血 " + hpBefore.ToString("0.#")
                            + " → " + target.ToString("0.#") + "（heal_pct=" + plan.HealPct.ToString("0.#")
                            + "% of " + maxHp.ToString("0.#") + "）");
                    }
                }

                // ② 清负面：真复用 SkillCleanse.Apply（与 cleanse 载荷同一条实现，禁第二份驱散逻辑）。
                int cleansed = 0;
                if (plan.HasCleanse)
                {
                    cleansed = SkillCleanse.Apply(player, plan.CleanseScope);
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[DeathWard] 免死载荷清负面 scope="
                            + SkillCleanseVocabulary.ToWire(plan.CleanseScope) + " 清除 " + cleansed + " 条");
                    }
                }

                // ③ 写冷却：G4 —— 该技已不在已学列表（换魂/洗技）⇒ 跳过 + 一条 LogWarning，回血与清负面照旧已执行。
                if (plan.CooldownSeconds > 0f)
                {
                    LearnedSkill learned = FindLearned(soul, profile);
                    if (DeathWardSaveRules.ShouldWriteCooldown(plan.CooldownSeconds, learned != null))
                    {
                        SkillProjectiles.StartCooldown(soul, learned, plan.CooldownSeconds);
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogInfo("[DeathWard] 免死载荷进冷却 " + plan.CooldownSeconds.ToString("0.#")
                                + "s skill=" + (string.IsNullOrEmpty(learned.SkillId) ? learned.Name : learned.SkillId));
                        }
                    }
                    else if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[DeathWard] on_lethal_cd_s=" + plan.CooldownSeconds.ToString("0.#")
                            + "s 但技能已不在已学列表（skill_id=" + profile.SkillId + " order=" + profile.Order
                            + "）：跳过写冷却，回血与清负面照常已执行");
                    }
                }

                return heal > 0f || plan.HasCleanse || plan.CooldownSeconds > 0f;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[DeathWard] 免死载荷执行失败: " + e.Message);
                }
                return false;
            }
        }

        /// <summary>
        /// 回查施放时那个技能：先按 Order（稳定不变的获得顺序），再按 skill_id 兜底（洗技后重学 = Order 变了）。
        /// 两条都找不到 ⇒ null（G4 的「已不在已学列表」）。
        /// </summary>
        private static LearnedSkill FindLearned(SoulState soul, Profile profile)
        {
            if (soul == null || profile == null) return null;
            LearnedSkill byOrder = SkillSystem.FindLearnedByOrder(soul, profile.Order);
            if (byOrder != null) return byOrder;
            if (string.IsNullOrEmpty(profile.SkillId)) return null;

            List<LearnedSkill> learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] == null) continue;
                if (string.Equals(learned[i].SkillId ?? "", profile.SkillId, StringComparison.OrdinalIgnoreCase))
                {
                    return learned[i];
                }
            }
            return null;
        }

        /// <summary>退世界/重生清场（与其它运行时同一条清理链，防跨档泄漏一份旧计划）。</summary>
        public static void ClearAll()
        {
            s_profiles.Clear();
        }

        /// <summary>
        /// 清掉单个 soul 的旧计划（不碰其他人）：供「新一张护印上位」的施放点调用
        /// （<c>DeathWardRuntime.Handle</c> 的 `death_ward_seal` 路径自己不带载荷，但会把先前 apply_buff
        /// 留下的计划顶掉——一次致死命中会同时核销所有 DeathWard 条目，所以以最近一张为准）。
        /// </summary>
        public static void ClearOne(SoulState soul)
        {
            if (soul == null) return;
            s_profiles.Remove(soul);
        }
    }
}
