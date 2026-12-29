using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 B6-b（乙案运行期）：**受击触发的完整投送**（宿主层）。
    //
    // 一句话：受击那一刻把「施放时存下的投送计划」执行一遍，目标 = 攻击者（`HitData.GetAttacker()`），
    // 不再折一个反击数值塞账本、也不再打 4 米泛型 AoE（规格 §3 / §4 裁决③）。
    //
    // 三件事必须同时成立（缺一条就是端内事故）：
    //   ① **防双倍**：账本只剩 Parry（免伤 + 次数），`ApplyReactiveWindow` 不再写 CounterAttack；
    //      本文件的伤害全部走 `SkillPayloadExecutor.ExecuteDamage` 既有链（ComputePayloadCoeff +
    //      CombatDamageApplier + c.Damage 原版 RPC），零第二份公式 ⇒ 同一发只结算一次；
    //   ② **targets = 攻击者**：复用 `CombatPatches.BuildPayloadContext` 的先例自建 ctx，
    //      `Skill` 位必填（`TuneInvestmentRuntime.FindLearned`）—— 留空会让环系数与精调恒 1f；
    //   ③ **逐 kind 拆两批**（规格 §5 裁决 5）：damage/dot/apply_debuff 投攻击者，apply_buff 投施法者，
    //      counter_attack / parry 两 stat 豁免（账本机制载体，非真 buff）；`ExecutePayloads` 签名不动，
    //      调用方用 `plan.WithPayloads(...)` 浅重建两批各执行一次（432 instant + 140 empower 零波及）。
    //
    // 反伤交互（摸底 E）：反伤钩子 `PassiveRuntime.TriggerReflectOnHitTaken` 只对本地 Player 生效且在
    // 弹反之前结算（独立钩子，保留）；本文件产出的 HitData 走 `m_hitType = PlayerHit`（执行器内），
    // 怪物侧不走 Player 反伤钩子 ⇒ 不会出现「投送伤害反回来二次进账本」的回环。ctx.HitWasRanged 恒 true
    // 是**刻意的护栏**：受击投送不产 launch 剑气（launch 块读它早退），防「受击 → 再发一次攻击」的链条。
    //
    // 跨端（规格 M4 诚实口径）：伤害权威已解 —— ExecuteDamage → `c.Damage(hit)` → 原版 `Character.Damage`
    // 按 ZDO owner 发 RPC 给怪 owner（房主），与主动 projectile/zone 对怪出伤同链；但弹体/领域**视觉**
    // 只有本端有（DdPersistentZone 零 ZDO/RPC，主动投送同样缺）⇒ 队友只见怪扣血，不见弹体/领域。
    // ============================================================================================

    /// <summary>
    /// 受击投送的执行入口（`CombatPatches` 受击链唯一调用点：on_block = 弹反分支，on_damage = 受击维核销后）。
    /// </summary>
    public static class SkillReactiveDelivery
    {
        // 拆批复用缓冲（主线程单次触发期间使用；每次 SplitForReactive 先 Clear）。
        // 复用而不是每次 new：受击是高频事件（格挡/被围殴），每跳分配两份 List 纯属给 GC 添乱。
        private static readonly List<PayloadPlan> s_attackerBatch = new List<PayloadPlan>(4);
        private static readonly List<PayloadPlan> s_casterBatch = new List<PayloadPlan>(4);
        // ⚠ **顺序依赖（片 B6-c D3）**：`s_targets` 是**两批共用**的目标缓冲，`BuildContext` 每次都
        // `Clear()` 后重填（攻击者批填攻击者，施法者批填施法者）⇒ 「先把攻击者批跑完、再建施法者批」
        // 是硬事实而非风格：两批叠在同一次调用里交错（或用两个 ctx 但只建一次 targets）就会拿错目标
        // （攻击者批的伤害落到施法者身上 / 施法者 buff 落到怪身上，且不会报错）。
        // 锁：`ReactiveDeliveryLockTests.SourceLock_TwoBatchesKeepAttackerFirstOrdering`。
        private static readonly List<Character> s_targets = new List<Character>(1);

        // 「没有可反击的目标」降级提示的节流账（m6：真接 SkillAllyRecipientRules.ShouldSuppressFallbackNotice，
        // 2 秒/同技；防持续伤害每跳刷一条 HUD）。与技能身份同键，换技立即放行。
        private static float s_lastNoticeAt = float.NegativeInfinity;
        private static string s_lastNoticeSkill = "";

        /// <summary>
        /// 受击触发一次投送。返回实际执行的效果块命中数（0 = 没触发/没计划/无有效目标）。
        ///
        /// 语义（逐条对应规格）：
        /// · 无活跃计划 ⇒ 静默返回 0（普通受击/没开受击窗的技能零影响，零提示）；
        /// · 有活跃计划但**无攻击者 / 攻击者非敌对 / 攻击者已死** ⇒ 降级提示（节流）+ **不扣次**
        ///   （环境伤害不白吃一层窗口：窗口是玩家主动开出来的战术资源）；
        /// · 攻击者有效 ⇒ `SkillReactiveRuntime.TryTake`（唯一扣次点，扣到 0 当次仍触发）后按载体投送。
        /// </summary>
        public static int Trigger(Player caster, SoulState soul, Character attacker, SkillHitTiming timing, float now)
        {
            if (caster == null || soul == null || soul.Ledger == null) return 0;

            int ownerId = caster.GetInstanceID();
            SkillReactivePlanState peek;
            if (!SkillReactiveRuntime.TryPeek(ownerId, timing, now, out peek)) return 0;

            bool usable = attacker != null
                && !ReferenceEquals(attacker, caster)
                && !attacker.IsDead()
                && SkillTargetSnapshot.IsHostileEnemy(caster, attacker);
            if (!usable)
            {
                NotifyNoTarget(peek, timing, now);
                return 0;
            }

            SkillReactivePlanState state;
            if (!SkillReactiveRuntime.TryTake(ownerId, timing, now, out state)) return 0;

            return Deliver(caster, soul, state, attacker);
        }

        /// <summary>掉世界/重载时清节流账（新世界第一条降级提示不因上个世界刚报过而被吞）。</summary>
        public static void ResetNotice()
        {
            s_lastNoticeAt = float.NegativeInfinity;
            s_lastNoticeSkill = "";
        }

        /// <summary>
        /// 按载体分派：instant（含 legacy Kind==ReactiveWindow）拆两批执行；projectile 生成弹体；zone 生成领域。
        /// <para>载体本身执行效果块时（弹体命中 / 领域脉冲）不受「拆两批」约束——那两条链的目标集由
        /// 载体自己的命中/球查询决定，逐 kind 路由只在**瞬时结算**这条链上成立。内置 4 行全是 instant；
        /// 受击 + 弹体/领域是乙案新开的作者空间，其 buff 归属口径（本片暂按整份计划随载体走）登记在报告偏离清单。</para>
        /// </summary>
        private static int Deliver(Player caster, SoulState soul, SkillReactivePlanState state, Character attacker)
        {
            SkillPrimitivePlan plan = state.Plan;
            if (plan == null) return 0;

            // 表现：受击那一发播一次技能动作/音效/vfx（原 4m AoE 反段的 SkillChoreography.PlayTriggers 已退役，
            // 表现由这条统一入口承接；PlayPresentation 内部已自 catch，绝不因表现异常吞掉伤害结算）。
            SkillPrimitiveRunner.PlayPresentation(BuildContext(caster, soul, state, plan, attacker));

            DeliveryPlan delivery = plan.Delivery;
            SkillDelivery kind = delivery != null ? delivery.Kind : SkillDelivery.Instant;

            if (kind == SkillDelivery.Projectile)
            {
                DdPrimitiveProjectile.SpawnVolley(BuildContext(caster, soul, state, plan, attacker));
                return 1;
            }
            if (kind == SkillDelivery.PersistentZone)
            {
                DdPersistentZone.Spawn(BuildContext(caster, soul, state, plan, attacker));
                return 1;
            }

            // instant / legacy reactive_window / 其余单值形态（B6-a 适配器已禁止 reactive+chain_jump）
            return ExecuteInstantBatches(caster, soul, state, attacker, plan);
        }

        /// <summary>逐 kind 拆两批，两次 <see cref="SkillPayloadExecutor.ExecutePayloads"/>（签名不动）。</summary>
        private static int ExecuteInstantBatches(
            Player caster, SoulState soul, SkillReactivePlanState state, Character attacker, SkillPrimitivePlan plan)
        {
            IReadOnlyList<PayloadPlan> payloads = plan.Payloads;
            if (payloads == null || payloads.Count == 0) return 0;

            SkillReactiveRules.SplitForReactive(payloads, s_attackerBatch, s_casterBatch);

            int affected = 0;

            // 批一：攻击者（damage / dot / apply_debuff）。IsHostileEnemy 门在执行器内保留 —— 攻击者已过本层
            // 同一道门，这里再过一次是「单源判据不复制」而不是重复劳动。
            // 目标列表由 BuildContext 写入（ctx.Selection 引用同一份）⇒ 执行器直接拿它，不另建第二份。
            if (s_attackerBatch.Count > 0)
            {
                SkillPrimitivePlan attackerPlan = plan.WithPayloads(s_attackerBatch.ToArray());
                SkillExecutionContext attackerCtx = BuildContext(caster, soul, state, attackerPlan, attacker);
                affected += SkillPayloadExecutor.ExecutePayloads(attackerCtx, s_targets, attackerCtx.AimPoint, 1f);
            }

            // 批二：施法者（真 buff；counter_attack / parry 两 stat 在 SplitForReactive 里就被豁免，两批都不进）。
            // ⚠ 顺序依赖（D3）：本段必须在批一**完全跑完之后**才开始——BuildContext 会 Clear 并重填共用的
            // s_targets 缓冲（批一填攻击者、本段填施法者）；把两段换序/合并 = 目标串位。源码锁见
            // ReactiveDeliveryLockTests 的顺序锁。
            if (s_casterBatch.Count > 0)
            {
                SkillPrimitivePlan casterPlan = plan.WithPayloads(s_casterBatch.ToArray());
                SkillExecutionContext casterCtx = BuildContext(caster, soul, state, casterPlan, caster);
                affected += SkillPayloadExecutor.ExecutePayloads(casterCtx, s_targets, caster.transform.position, 1f);
            }

            return affected;
        }

        /// <summary>
        /// 受击语境的 ctx 装配（复用 `CombatPatches.BuildPayloadContext` 的既有先例）。
        /// <para><b>Skill 位必填</b>：`CombatDamageApplier.ComputeSkillDamage` 的「技能来源倍率」=
        /// <c>SkillSystem.SkillYearMultiplier(soul, skill)</c>，再乘精调倍率；留空即两道倍率恒 1f
        /// （端内表现：十年环与百万年环打出同一份伤害）。查不到学记录 ⇒ null ⇒ 回落 1f（fail-open，绝不吞载荷）。</para>
        /// </summary>
        private static SkillExecutionContext BuildContext(
            Player caster,
            SoulState soul,
            SkillReactivePlanState state,
            SkillPrimitivePlan plan,
            Character aimTarget)
        {
            Vector3 casterPos = caster.transform.position;
            Vector3 aim = aimTarget != null ? aimTarget.transform.position + Vector3.up * 1.2f : casterPos;

            Vector3 dir = aim - casterPos;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = caster.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();

            s_targets.Clear();
            if (aimTarget != null) s_targets.Add(aimTarget);

            return new SkillExecutionContext
            {
                Caster = caster,
                Soul = soul,
                Plan = plan,
                Skill = TuneInvestmentRuntime.FindLearned(soul, plan.SkillId),
                Selection = new SkillTargetSelection(
                    s_targets, s_targets, Array.Empty<Character>(), false, aim, 0f, aim),
                Origin = casterPos,
                Forward = dir,
                AimPoint = aim,
                RadiusMultiplier = 1f,
                ControlDurationMultiplier = 1f,
                StaggerMultiplier = 1f,
                EffectiveSlot = state.Slot > 0 ? state.Slot : 1,
                DisplayName = state.DisplayName ?? "",
                Element = state.Element ?? "",
                // 受击投送不产 launch 剑气（launch 块据此早退）：防「受击 → 再发一次攻击」的链条。
                HitWasRanged = true,
                // 片 B6-c（D2）：本 ctx 产出的命中一律标远程（PvP 敌对玩家反伤回环护栏，口径见字段注释）。
                MarkHitsAsRanged = true
            };
        }

        /// <summary>
        /// 降级提示（无攻击者 / 攻击者非敌对）：接 `SkillAllyRecipientRules.ShouldSuppressFallbackNotice`
        /// （2 秒/同技节流）。**只在真的有活跃计划时**才走到这里 —— 普通受击零提示。
        /// </summary>
        private static void NotifyNoTarget(SkillReactivePlanState state, SkillHitTiming timing, float now)
        {
            string skillId = state != null ? state.SkillId : "";
            if (SkillAllyRecipientRules.ShouldSuppressFallbackNotice(now, s_lastNoticeAt, skillId, s_lastNoticeSkill)) return;

            s_lastNoticeAt = now;
            s_lastNoticeSkill = skillId;
            DouluoPlugin.ShowMsg(timing == SkillHitTiming.OnBlock
                ? "格挡弹反：成功弹开攻击"
                : "受击反击：没有可反击的目标");
        }
    }
}
