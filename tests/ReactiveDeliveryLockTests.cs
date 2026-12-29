using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 B6-b（乙案运行期）**宿主触发点单源源码锁**（最小集）。
    ///
    /// 为什么需要源码锁而不是行为测试：受击钩子跑在 Unity 宿主侧（`Character.RPC_Damage` Prefix），
    /// xUnit 进程拉不起来；而这里的每一条都是「删掉/改字」后**编译照过、测试全绿、端内静默废技**的行：
    ///   · 账本不写 Parry ⇒ 格挡不再免伤（手感回归崩，测试无感）；
    ///   · 受击 ctx 的 targets 传错（self 而不是攻击者）⇒ 眩晕/伤害全被敌我门吃掉（W18 眩晕死洞复活）；
    ///   · 4m 泛型 AoE 被「顺手」接回来 ⇒ 与投送双份伤害；
    ///   · 计划字典不接退世界清场 ⇒ 旧世界的计划带进新世界。
    /// 行为级覆盖（ReactiveDeliveryTests）归 B6-c；本类只钉「这些行还在、且是这么写的」。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ReactiveDeliveryLockTests
    {
        [Fact]
        public void SourceLock_RunnerReactiveDispatchBridge_OpensWindowAndSkipsCarrierSwitch()
        {
            // B6-a 签字第 1 条（归 B6-c）：⑨ 施放分派桥 —— 新形状/legacy 两轨的唯一入口。
            // 删掉这个桥（或把它移到 switch 之后）的端内后果：W01/W18/W19 四行受击技静默废
            // （Parry 账本不写 ⇒ 格挡不再免伤；damage 载荷在施放期被 self 敌我门过滤 0 命中）。
            // 删桥变异：本断言找不到字面就红。
            string runner = ReadSource("src", "SkillPrimitiveRunner.cs").Replace("\r\n", "\n");
            int bridge = runner.IndexOf("if (plan.Delivery.IsReactive)", StringComparison.Ordinal);
            Assert.True(bridge >= 0, "施放分派桥 if (plan.Delivery.IsReactive) 不见了（受击技会静默废）");
            int apply = runner.IndexOf("SkillPayloadExecutor.ApplyReactiveWindow(ctx);", bridge, StringComparison.Ordinal);
            Assert.True(apply > bridge, "桥里不再开窗（ApplyReactiveWindow 缺位 ⇒ Parry 免伤 / 投送计划都没了）");
            int carrierSwitch = runner.IndexOf("switch (plan.Delivery.Kind)", bridge, StringComparison.Ordinal);
            Assert.True(carrierSwitch > apply, "载体 switch 必须排在受击桥之后（否则新形状落 Instant 分支、投送计划不存）");
            // 一桥双轨：桥与载体 switch 之间只能是「else」衔接（若插了 return / 额外分支要重新审语义）。
            string span = runner.Substring(apply, carrierSwitch - apply);
            Assert.Contains("else", span);
            // B6-b 退役的施放期执行已不得回来：受击期投送接管后施放期再执行一次 = 双倍。
            // （注释里那串写法不会被本条命中——针眼是完整调用串。）
            Assert.DoesNotContain("ExecutePayloads(ctx, selection.Characters, impactCenter, 1f, skipDirectDamageForReactive", runner);
        }

        [Fact]
        public void SourceLock_ApplyReactiveWindow_WritesParryLedger_AndPassesZeroCounter()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            // 账本仍然真写（BuildRequests 的产物落到 Ledger）——撤了它格挡就不免伤了。
            Assert.Contains("ctx.Soul.Ledger.Apply(reqs[i], now);", executor);
            // 反击值位固定 0f：账本不写 CounterAttack（投送接管，防双倍）。
            Assert.Contains("window, charges, 0f, blockStun)", executor);
            // 施放期存受击投送计划（否则受击时没有东西可投）。
            Assert.Contains("SkillReactiveRuntime.Arm(", executor);
            // 窗口兜底单源（g5）。
            Assert.Contains("SkillReactiveRules.SanitizeWindow(", executor);
        }

        [Fact]
        public void SourceLock_CombatPatches_TriggersReactiveDeliveryOnBothTimings()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("SkillReactiveDelivery.Trigger(player, soul, attacker, SkillHitTiming.OnBlock, Time.time);", combat);
            Assert.Contains("SkillReactiveDelivery.Trigger(player, soul, hit.GetAttacker(), SkillHitTiming.OnDamage, chargeNow);", combat);
        }

        [Fact]
        public void SourceLock_CombatPatches_RetiresFourMeterAoEAndDoubleShowMsg()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            // 4 米泛型 AoE 与「弹反并反击 N」文案整段退役：由投送执行替代（再留着就是双份反馈/双份伤害）。
            Assert.DoesNotContain("DamageAt(player, attacker.transform.position, 4f", combat);
            Assert.DoesNotContain("格挡反击：弹反并反击", combat);
            Assert.DoesNotContain("SkillChoreography.PlayTriggers(player, trig", combat);
        }

        [Fact]
        public void SourceLock_Delivery_RoutesAttackerBatchToAttacker_AndKeepsSkillSlotFilled()
        {
            string delivery = ReadSource("src", "SkillReactiveDelivery.cs");
            // 攻击者批用攻击者做 ctx 目标（改成 caster = 眩晕/伤害全被敌我门吃掉）。
            Assert.Contains("BuildContext(caster, soul, state, attackerPlan, attacker)", delivery);
            // 施法者批用施法者做目标（真 buff）。
            Assert.Contains("BuildContext(caster, soul, state, casterPlan, caster)", delivery);
            // Skill 位必填（留空 ⇒ 环系数与精调恒 1f）。
            Assert.Contains("Skill = TuneInvestmentRuntime.FindLearned(soul, plan.SkillId)", delivery);
            // 逐 kind 拆两批（签名不动，两次 ExecutePayloads）。
            Assert.Contains("SkillReactiveRules.SplitForReactive(", delivery);
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(attackerCtx, s_targets, attackerCtx.AimPoint, 1f)", delivery);
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(casterCtx, s_targets, caster.transform.position, 1f)", delivery);
        }

        [Fact]
        public void SourceLock_Delivery_NoTargetFallbackIsThrottled()
        {
            string delivery = ReadSource("src", "SkillReactiveDelivery.cs");
            // 降级提示必须接节流单源（否则持续伤害每跳刷一条 HUD）；且无目标不扣次。
            Assert.Contains("SkillAllyRecipientRules.ShouldSuppressFallbackNotice(now, s_lastNoticeAt, skillId, s_lastNoticeSkill)", delivery);
            Assert.Contains("NotifyNoTarget(peek, timing, now);", delivery);
        }

        [Fact]
        public void SourceLock_TwoBatchesKeepAttackerFirstOrdering()
        {
            // 片 B6-c（D3）：两批**共用** `s_targets` 目标缓冲（BuildContext 每次 Clear 重填）⇒
            // 「攻击者批先跑完、再建施法者批」是硬顺序依赖。后人「顺手整理」两段顺序或把两份 ctx 提到一起构造时，
            // 目标是错的（伤害落到施法者/ buff 落到怪）且**编译不报错**——只能靠本锁。
            string delivery = ReadSource("src", "SkillReactiveDelivery.cs").Replace("\r\n", "\n");
            int attackerBatch = delivery.IndexOf("attackerPlan = plan.WithPayloads(s_attackerBatch.ToArray())", StringComparison.Ordinal);
            int attackerExec = delivery.IndexOf("ExecutePayloads(attackerCtx, s_targets", StringComparison.Ordinal);
            int casterBatch = delivery.IndexOf("casterPlan = plan.WithPayloads(s_casterBatch.ToArray())", StringComparison.Ordinal);
            int casterExec = delivery.IndexOf("ExecutePayloads(casterCtx, s_targets", StringComparison.Ordinal);
            Assert.True(attackerBatch > 0 && attackerExec > attackerBatch, "攻击者批不见了（damage/debuff 投给攻击者是受击语义的全部）");
            Assert.True(casterBatch > attackerExec, "施法者批必须在攻击者批执行完之后才开始（共用 s_targets ⇒ 换序就是目标串位）");
            Assert.True(casterExec > casterBatch, "施法者批的执行不见了");
            // 共用缓冲的事实在注释里显式声明（改缓冲语义的人必须先撞到这段话）。
            Assert.Contains("顺序依赖", delivery);
        }

        [Fact]
        public void SourceLock_ResetOnExitWorld_ClearsReactivePlanLedger()
        {
            string runner = ReadSource("src", "SkillPrimitiveRunner.cs");
            Assert.Contains("SkillReactiveRuntime.ClearAll();", runner);
            Assert.Contains("SkillReactiveDelivery.ResetNotice();", runner);
        }

        [Fact]
        public void SourceLock_DeliveryMarksHitsRanged_ForPvpReflectLoop()
        {
            // 片 B6-c（D2）：受击投送的目标可能是**敌对玩家**（PvP）——对方的反伤钩子只反近战
            // （`if (hit.m_ranged) return;`）⇒ 投送命中不标远程就会被反回来再跑一次受击链（多层/多计划时=回环）。
            // PvE 零影响（怪不反伤，且攻击者不可能是自己）；其余投送路径不读本字段 ⇒ m_ranged 保持原版缺省。
            string delivery = ReadSource("src", "SkillReactiveDelivery.cs");
            Assert.Contains("MarkHitsAsRanged = true", delivery);
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("if (ctx.MarkHitsAsRanged) hit.m_ranged = true;", executor);
        }

        [Fact]
        public void SourceLock_ApplyBuffDurationFallback_ReadsIsReactive()
        {
            // 片 B6-c（D4 / 规格 g3）：缺 duration 的 apply_buff 在受击窗口行上应跟窗口同长。
            // 旧判据只认 Kind==ReactiveWindow ⇒ 新形状（instant+修饰键）会落到 ShieldDuration 缺省值，
            // 作者的卡上 buff 比窗口短一大截且无任何报错。本锁钉回落到 IsReactive 单源。
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("float dur = p.Duration > 0f ? p.Duration : (ctx.Plan.Delivery.IsReactive", executor);
            Assert.DoesNotContain("Delivery.Kind == SkillDelivery.ReactiveWindow && ctx.Plan.Delivery.ReactiveWindow", executor);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
