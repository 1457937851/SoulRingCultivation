using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S3 · C8（闪身步之一：一次性受击免伤层）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/c-wave-spec.md` §8（R2 修订稿；关键裁决 M3 = 计数单源、m25 = 方向口径、
    /// m27 = 不设闪烁键红码）。
    ///
    /// <para>本文件只覆盖「**免伤层**」这一半（伤害归零 + 层数核销 + 与弹反/固定减伤的顺序）；
    /// 方向/边界/G4 闪烁门在 <see cref="BlinkOnHitRulesTests"/>。分两文件不是为了好看：
    /// 免伤层落在 <see cref="CombatPipeline"/>（每个受击帧都跑的防御核心），闪烁落在位移侧，
    /// 两者的回归面与失败后果完全不同（前者错 = 挨打不掉血，后者错 = 人被甩进墙里）。</para>
    ///
    /// <para>测试边界（规格 §0.5）：tests 只引用 Core、不引用宿主工程 ⇒
    /// ① Core xUnit（账本/管道/词表/语法层/lint）；② 源码锁（宿主消费点计数与顺序）；
    /// ③ 端内验收（开闪身步 → 被怪打一下 → 伤害 0 + 后退 4 米 + 0.15s 内第二下不掉血 → 连挨 2 下后不再闪）归 W4 串行。</para>
    /// </summary>
    public sealed class HitImmuneRulesTests
    {
        private const float Now = 100f;

        // ============================================================================================
        // 一、触发维与计数口径（规格 §8.3-1 / M3）
        // ============================================================================================

        [Fact]
        public void TriggerOf_HitImmune_IsIncomingHit_AndItIsNotALegacyChargeStat()
        {
            Assert.Equal(SkillChargeTrigger.IncomingHit, SkillChargeRules.TriggerOf(StatusStat.HitImmune));
            Assert.True(SkillChargeRules.HasConsumer(StatusStat.HitImmune),
                "有消费点却报 false ⇒ lint 会误报 charges_without_consumer（次数看着能写、其实说没人扣）");
            // 规格 §8.3-1 明文：新 stat **不进**旧三闭集 ⇒ 没写 attack_charges 就一层都没有（不是「按 max_stacks 给 1 层」）
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.HitImmune),
                "HitImmune 进了旧三闭集 ⇒ 不写 attack_charges 也会凭空多一层（M3 计数单源被绕过）");
            Assert.True(SkillChargeRules.ShouldConsume(StatusStat.HitImmune, SkillChargeTrigger.IncomingHit));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.HitImmune, SkillChargeTrigger.OutgoingAttack));
        }

        /// <summary>
        /// M3 的核心不变式：**层数只存在账本条目的 Charges 里**。
        /// 一条非次数型条目（有 Value、无 Charges）**不是**一层护体 —— 否则「值恒 1 的 stat」会被读成「永远有一层」，
        /// 就是历史 R1 方案的自相矛盾（G1「持有层即免疫」与 G3「用尽即不免疫」打架）。
        /// 本用例是「误用 GetStat/Value 当层数」这类变异的唯一杀手。
        /// </summary>
        [Fact]
        public void NonChargeEntry_IsNotALayer_AtAll()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:CUST_C8_NO_CHARGES",
                DisplayName = "受击免疫",
                Stat = StatusStat.HitImmune,
                Value = 1f,
                Duration = 30f
                // Charges 缺省 0 ⇒ 非次数型
            }, Now);

            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));

            var d = Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out bool parried, out float counter);
            Assert.False(parried);
            Assert.Equal(0f, counter);
            Assert.Equal(50f, d.Slash, 4);              // 全量照吃：没有层就没有免疫
            Assert.Equal(50f, d.TotalDamage, 4);
        }

        [Fact]
        public void ExpiredEntry_IsNotALayer()
        {
            StatusLedger ledger = LedgerWithImmune(1, duration: 5f);
            var d = Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out _, out _, now: Now + 6f);
            Assert.Equal(50f, d.Slash, 4);
        }

        // ============================================================================================
        // 二、管道步骤 0.5（规格 §8.6 ①–⑤）
        // ============================================================================================

        /// <summary>
        /// ① 无条目 ⇒ 与无本层时的管道**逐位相等**（本条只锁「无 HitImmune 条目 ⇒ 零影响」）。
        /// 数值按 2026-12-30 尘拍板的新口径算（全抗并入八系同层相加，删旧独立乘区）：
        /// ResBlunt 40% + 全抗(20+10)=30 ⇒ 70 → 封顶 60 ⇒ Blunt 200→80；
        /// ResFire 80% + 30 ⇒ 110 → 封顶 60 ⇒ Fire 100→40；总计 120。
        /// （旧口径为两段相乘 84 / 28 / 112，已随新拍板作废。）
        /// 任何「顺手把免伤层塞进抗性之前/之后」的改动都会动这三个数。
        /// </summary>
        [Fact]
        public void NoEntry_IsBitIdenticalToThePreC8Pipeline()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:resall",
                DisplayName = "护体",
                Stat = StatusStat.ResAllPct,
                Value = 20f,
                Duration = 30f
            }, Now);

            var profile = new PlayerDefenseProfile
            {
                ResBluntPct = 40f,
                ResFirePct = 80f,
                PassiveOrBoneResAllPct = 10f,
                ResistCapPct = 60f
            };
            var packet = new IncomingDamagePacket { Blunt = 200f, Fire = 100f };

            var d = Mitigate(ledger, packet, out bool parried, out float counter, profile: profile);

            Assert.False(parried);
            Assert.Equal(0f, counter);
            Assert.Equal(80f, d.Blunt, 4);
            Assert.Equal(40f, d.Fire, 4);
            Assert.Equal(120f, d.TotalDamage, 4);
        }

        /// <summary>② 1 层 ⇒ **任意伤害**整份归零且层 −1（与数值无关，这是「免第一次伤害」的全部意义）。</summary>
        [Theory]
        [InlineData(0.001f)]
        [InlineData(1f)]
        [InlineData(250f)]
        [InlineData(1000000f)]
        public void OneLayer_ZeroesAnyMagnitude_AndConsumesExactlyOnce(float damage)
        {
            StatusLedger ledger = LedgerWithImmune(1);
            var d = Mitigate(ledger, new IncomingDamagePacket { Slash = damage }, out bool parried, out float counter);

            Assert.False(parried);
            Assert.Equal(0f, counter);
            Assert.Equal(0f, d.TotalDamage);
            Assert.Equal(0f, d.Slash);
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
        }

        [Fact]
        public void OneLayer_ZeroesEveryDamageComponent_NotJustOneType()
        {
            StatusLedger ledger = LedgerWithImmune(1);
            var packet = new IncomingDamagePacket
            {
                Blunt = 30f, Slash = 20f, Pierce = 10f, Chop = 5f, Pickaxe = 1f,
                Fire = 40f, Frost = 40f, Lightning = 40f, Poison = 40f, Spirit = 40f
            };

            var d = Mitigate(ledger, packet, out _, out _);

            Assert.Equal(0f, d.TotalDamage);
            Assert.Equal(0f, d.Blunt);
            Assert.Equal(0f, d.Fire);
            Assert.Equal(0f, d.Spirit);
        }

        /// <summary>③ 2 层 ⇒ 连续两次各归零一次，第三次回旧行为（单源计数的端内口径在 Core 侧先钉死）。</summary>
        [Fact]
        public void TwoLayers_ZeroTwoHits_ThenFallBackToOldBehavior()
        {
            StatusLedger ledger = LedgerWithImmune(2);

            Assert.Equal(0f, Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out _, out _).TotalDamage);
            Assert.True(ledger.HasActiveCharge(StatusStat.HitImmune, Now), "第 2 层被第 1 次受击一起扣掉了");

            Assert.Equal(0f, Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out _, out _).TotalDamage);
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));

            var third = Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out bool parried, out _);
            Assert.False(parried);
            Assert.Equal(50f, third.Slash, 4);
        }

        /// <summary>
        /// ④ 弹反优先：同时有弹反层与免疫层 ⇒ 只核销弹反，**免疫层一层不减**。
        /// 理由：弹反是「判定正确」的奖励（事件），不该顺手消耗掉玩家的一次保命资源。
        /// </summary>
        [Fact]
        public void ParryWins_AndTheImmunityLayerIsNotSpent()
        {
            StatusLedger ledger = LedgerWithImmune(1);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W18_A01a:parry",
                DisplayName = "弹反",
                Stat = StatusStat.Parry,
                Value = 1f,
                Charges = 2,
                Duration = 10f
            }, Now);

            var d = Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out bool parried, out _, isBlocking: true);

            Assert.True(parried, "有弹反层且在格挡 ⇒ 必须走弹反分支");
            Assert.Equal(0f, d.TotalDamage);
            Assert.True(ledger.HasActiveCharge(StatusStat.HitImmune, Now), "弹反把免疫层一起吃掉了（白扣一层保命）");

            // 弹反层自己的次数口径不变（2 → 1）
            Assert.True(ledger.HasActiveCharge(StatusStat.Parry, Now));
            Assert.Equal(1f, ledger.ConsumeCharge(StatusStat.Parry, Now), 4);
        }

        /// <summary>⑤ 层用尽 ⇒ 逐位回旧行为（不是「永远减伤一点」，也不是「永不免伤」两种极端）。</summary>
        [Fact]
        public void AfterLastLayer_ResultMatchesALedgerThatNeverHadOne()
        {
            StatusLedger withLayer = LedgerWithImmune(1);
            Mitigate(withLayer, new IncomingDamagePacket { Slash = 50f }, out _, out _);
            var after = Mitigate(withLayer, new IncomingDamagePacket { Slash = 50f, Fire = 25f }, out _, out _);

            var never = new StatusLedger();
            var baseline = Mitigate(never, new IncomingDamagePacket { Slash = 50f, Fire = 25f }, out _, out _);

            Assert.Equal(baseline.Slash, after.Slash, 5);
            Assert.Equal(baseline.Fire, after.Fire, 5);
            Assert.Equal(baseline.TotalDamage, after.TotalDamage, 5);
        }

        /// <summary>
        /// 与固定减伤（步骤 1）共存：层先裁决、伤害整份归零，层照常被消耗。
        /// 顺序本身由源码锁守（见 <see cref="SourceLock_ImmunityStepSitsAfterParryAndBeforeFlatMitigation"/>），
        /// 本用例守「两套机制同时开着时账本不会乱」。
        /// </summary>
        [Fact]
        public void ImmunityAndFlatMitigation_CoexistWithoutDoubleSpending()
        {
            StatusLedger ledger = LedgerWithImmune(1);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:armor:flat",
                DisplayName = "固定减伤",
                Stat = StatusStat.DamageTakenFlat,
                Value = 10f,
                Duration = 30f
            }, Now);

            var d = Mitigate(ledger, new IncomingDamagePacket { Slash = 50f }, out _, out _);
            Assert.Equal(0f, d.TotalDamage);
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
        }

        /// <summary>
        /// 非有限伤害（NaN/±Inf）也必须被免疫层吃掉，**绝不把 NaN 传进后续减伤/护盾公式**：
        /// 免疫层的语义是「与数值无关」，所以它对脏值同样成立（返回 default 而不是继续算）。
        /// </summary>
        [Fact]
        public void NonFiniteDamage_IsZeroedNotPropagated()
        {
            StatusLedger ledger = LedgerWithImmune(2);
            var d = Mitigate(ledger, new IncomingDamagePacket { Blunt = float.NaN }, out _, out _);
            Assert.Equal(0f, d.TotalDamage);
            Assert.False(float.IsNaN(d.TotalDamage));

            var d2 = Mitigate(ledger, new IncomingDamagePacket { Blunt = float.PositiveInfinity }, out _, out _);
            Assert.Equal(0f, d2.TotalDamage);
            Assert.False(ledger.HasActiveCharge(StatusStat.HitImmune, Now));
        }

        /// <summary>
        /// 只读探针（`dd_resistcap`）不得吃层：诊断命令走的是同一条真实管道，
        /// 免伤层是本管道里唯一有副作用的步骤 ⇒ 探针显式传 `consumeHitImmune: false`。
        /// </summary>
        [Fact]
        public void DiagnosticProbe_SkipsTheLayerWithoutSpendingIt()
        {
            StatusLedger ledger = LedgerWithImmune(1);

            var probe = Mitigate(ledger, new IncomingDamagePacket { Blunt = 100f }, out _, out _, consumeHitImmune: false);
            Assert.Equal(100f, probe.Blunt, 4);
            Assert.True(ledger.HasActiveCharge(StatusStat.HitImmune, Now), "探针吃掉了玩家一层保命");

            // 探针之后真打一下仍然全额免疫 ⇒ 层确实没被消耗
            Assert.Equal(0f, Mitigate(ledger, new IncomingDamagePacket { Blunt = 100f }, out _, out _).TotalDamage);
        }

        /// <summary>空账本 / null 账本：零开销、零异常、逐位旧行为（防御链最热路径的硬要求）。</summary>
        [Fact]
        public void NullOrEmptyLedger_IsUntouchedOldBehavior()
        {
            var baseline = Mitigate(new StatusLedger(), new IncomingDamagePacket { Slash = 50f }, out _, out _);
            var noLedger = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Slash = 50f }, null, new PlayerDefenseProfile(), false, Now, out bool parried, out float counter);

            Assert.False(parried);
            Assert.Equal(0f, counter);
            Assert.Equal(baseline.TotalDamage, noLedger.TotalDamage, 5);
            Assert.Equal(50f, noLedger.Slash, 4);
        }

        // ============================================================================================
        // 三、词表 / 键登记 / 语法层值域（四处登记缺一处就静默失效）
        // ============================================================================================

        [Fact]
        public void Vocabulary_RoundTripsThroughWireName()
        {
            Assert.Contains(BlinkOnHitRules.HitImmuneWireName, SkillBuffVocabulary.Names);

            StatusStat stat;
            Assert.True(SkillBuffVocabulary.TryParse(BlinkOnHitRules.HitImmuneWireName, out stat));
            Assert.Equal(StatusStat.HitImmune, stat);
            Assert.Equal(BlinkOnHitRules.HitImmuneWireName, SkillBuffVocabulary.ToWire(StatusStat.HitImmune));

            // 中文标签不得回落 wire（编辑器下拉会直接显英文）
            Assert.NotEqual(BlinkOnHitRules.HitImmuneWireName,
                SkillForgeFieldLabels.Stat(BlinkOnHitRules.HitImmuneWireName));
        }

        [Fact]
        public void BlinkKeys_AreRegisteredInAllFourChains()
        {
            string[] keys = { BlinkOnHitRules.BlinkDistanceKey, BlinkOnHitRules.BlinkPierceKey };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                // 链① 全局白名单 + per-kind（只归 apply_buff）
                Assert.Contains(key, SkillParamRules.PayloadParamKeys);
                Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, key));
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, key));
                // 链④ 编辑器中文标签（不得回落 wire）
                Assert.NotEqual(key, SkillForgeFieldLabels.ParamKey(key));
            }

            // 链② 数值/flag 分类互斥且各归其位
            Assert.True(SkillParamRules.IsNumericParamKey(BlinkOnHitRules.BlinkDistanceKey));
            Assert.False(SkillParamRules.IsFlagParamKey(BlinkOnHitRules.BlinkDistanceKey));
            Assert.True(SkillParamRules.IsFlagParamKey(BlinkOnHitRules.BlinkPierceKey));
            Assert.False(SkillParamRules.IsNumericParamKey(BlinkOnHitRules.BlinkPierceKey));
        }

        [Theory]
        // 合法：只写免伤层（不带闪烁键 = 吃缺省 4 米 + 穿怪）
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1", true)]
        // 合法：带两键
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=4,blink_pierce=1", true)]
        // 合法：副属性也可以是 hit_immune
        [InlineData("apply_buff:stat=move_speed_pct,value=15,stat2=hit_immune,value2=1,attack_charges=1,blink_distance=6", true)]
        // 合法：两键的上/下界（端点闭区间，与运行时钳制同一对常量）
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=0.5", true)]
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=15", true)]
        // 拒：闪烁键写在别的属性上（静默无效 ⇒ 语法层硬拒，规格 m27 的裁决）
        [InlineData("apply_buff:stat=move_speed_pct,value=15,blink_distance=4", false)]
        // 拒：越界 / 非数字 / 非正
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=0.1", false)]
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=40", false)]
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=0", false)]
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_distance=abc", false)]
        // 拒：flag 键只认 0/1
        [InlineData("apply_buff:stat=hit_immune,attack_charges=1,blink_pierce=2", false)]
        public void Syntax_BlinkKeysValueDomain(string payloadText, bool expectedOk)
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.Equal(expectedOk, SkillParamRules.TryParsePayloads(payloadText, out specs, out error));
            if (!expectedOk) Assert.False(string.IsNullOrEmpty(error), "拒收必须给文案");
        }

        [Fact]
        public void BlinkParams_ParseDefaultsAndValues()
        {
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=hit_immune,attack_charges=1,blink_distance=6,blink_pierce=0", out specs, out error), error);

            BlinkParams blink;
            Assert.True(BlinkParams.TryParse(specs[0].Params, out blink, out error), error);
            Assert.Equal(6f, blink.EffectiveDistance, 4);
            Assert.False(blink.EffectivePierce);
            Assert.False(blink.IsDefault);

            // 不写两键 ⇒ 缺省 4 米 + 可穿怪（G2 的缺省行为，不是「不闪」）
            Assert.True(SkillParamRules.TryParsePayloads(
                "apply_buff:stat=hit_immune,attack_charges=1", out specs, out error), error);
            Assert.True(BlinkParams.TryParse(specs[0].Params, out blink, out error), error);
            Assert.True(blink.IsDefault);
            Assert.Equal(BlinkOnHitRules.DefaultBlinkDistanceMeters, blink.EffectiveDistance, 4);
            Assert.True(blink.EffectivePierce);
        }

        // ============================================================================================
        // 四、lint 黄（规格 §8.3-5：hit_immune_without_charges；m27：不设闪烁键红码）
        // ============================================================================================

        [Fact]
        public void Lint_HitImmuneWithoutCharges_IsYellowAndSaysItNeverWorks()
        {
            SkillDefV3 def = BuffDef("CUST_C8_LINT_A");
            AddBuff(def, "hit_immune", null);

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YHitImmuneWithoutCharges);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            // 文案必须说「永不生效」——不是「只有一层」（没写次数 ⇒ 条目不是次数型 ⇒ 一层都没有）
            Assert.Contains("永远不会生效", issue.Message);
            Assert.Contains("attack_charges", issue.Suggestion);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("2")]
        public void Lint_HitImmuneWithCharges_HasNoYellow(string charges)
        {
            SkillDefV3 def = BuffDef("CUST_C8_LINT_OK");
            AddBuff(def, "hit_immune", charges);

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YHitImmuneWithoutCharges);
        }

        [Fact]
        public void Lint_OtherStatsWithCharges_DoNotTriggerTheHitImmuneYellow()
        {
            SkillDefV3 def = BuffDef("CUST_C8_LINT_OTHER");
            AddBuff(def, "damage_taken_flat", "1");

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YHitImmuneWithoutCharges);
        }

        /// <summary>
        /// 规格 m27：**不设** `blink_keys_without_hit_immune` 红码 —— 语法层已硬拒（见
        /// <see cref="Syntax_BlinkKeysValueDomain"/> 的拒收行），lint 再来一条就是同一症状报两遍。
        /// 本用例只在「绕过语法层直构定义」这条路上确认没有该码（也防止将来有人好心加回来）。
        /// </summary>
        [Fact]
        public void Lint_NoBlinkKeysWithoutHitImmuneCode()
        {
            SkillDefV3 def = BuffDef("CUST_C8_LINT_NO_RED");
            AddBuff(def, "move_speed_pct", null);
            def.Payloads[0].Params[BlinkOnHitRules.BlinkDistanceKey] = "4";

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == "blink_keys_without_hit_immune");

            // 但语法层必须拒（两条锁合起来 = 「写了必被拒，且只报一次」）
            List<SkillPayloadSpec> specs;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(
                "apply_buff:stat=move_speed_pct,blink_distance=4", out specs, out error), error);
            Assert.False(SkillParamRules.TryValidatePayload(specs[0], out error));
            Assert.Contains(BlinkOnHitRules.HitImmuneWireName, error);
        }

        // ============================================================================================
        // 五、源码锁（宿主面：Core 拿不到的那些「只准一处」）
        // ============================================================================================

        /// <summary>
        /// 锁①（规格 §8.6）：全仓**恰好一处**核销 `StatusStat.HitImmune` 的次数。
        /// 判据不用「字面量出现次数」（读/写两处本来就要各一次），而是「同一行里既有该 stat 又有核销调用」。
        /// 为什么必须唯一：两处核销 ⇒ 一次受击扣两层（玩家看到「免了一次却少了两层」），
        /// 而且第二处必然在错误的时机（例如减伤写回之后，那时条目可能已经没了）。
        /// </summary>
        [Fact]
        public void SourceLock_HitImmuneConsumptionPointIsExactlyOne()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                string[] lines = File.ReadAllText(file).Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.IndexOf("StatusStat.HitImmune", StringComparison.Ordinal) < 0) continue;
                    if (line.IndexOf("TryConsumeFor", StringComparison.Ordinal) >= 0
                        || line.IndexOf("ConsumeCharge", StringComparison.Ordinal) >= 0
                        || line.IndexOf("TryConsumeCharge", StringComparison.Ordinal) >= 0)
                    {
                        sites.Add(Path.GetFileName(file) + ":" + (i + 1));
                    }
                }
            }

            Assert.True(sites.Count == 1, "HitImmune 核销点必须恰好 1 处，实际：" + string.Join(" / ", sites));
            Assert.Contains("CombatPipeline.cs", sites[0]);
        }

        /// <summary>
        /// 锁②（规格 §8.6）：免伤层的判定**晚于**弹反分支（`parried = true`）、**早于**固定减伤
        /// （`ComputeFlatMitigationScale(` 调用行）。两向顺序都是命门（规格 R1）：
        /// 早了 = 弹反被免疫层抢跑（白扣保命层）；晚了 = 固定减伤先吃掉伤害再扣层（层白扣）。
        /// </summary>
        [Fact]
        public void SourceLock_ImmunityStepSitsAfterParryAndBeforeFlatMitigation()
        {
            string pipeline = ReadSource("src", "Core", "CombatPipeline.cs");

            int parryAt = pipeline.IndexOf("parried = true;", StringComparison.Ordinal);
            int immuneAt = pipeline.IndexOf("StatusStat.HitImmune", StringComparison.Ordinal);
            int flatAt = pipeline.IndexOf("ComputeFlatMitigationScale(d.TotalDamage, flat)", StringComparison.Ordinal);

            Assert.True(parryAt > 0, "找不到弹反分支锚点 parried = true;");
            Assert.True(immuneAt > parryAt, "免伤层判定跑到弹反之前了（弹反会被免疫层抢跑）");
            Assert.True(flatAt > immuneAt, "免伤层判定跑到固定减伤之后了（层白扣）");

            // 0.5 步必须是「整份归零并返回」，不是「缩放到 0」（后者会漏下浮点残值）
            string stepBody = pipeline.Substring(immuneAt, flatAt - immuneAt);
            Assert.Contains("return default(IncomingDamagePacket);", stepBody);
        }

        /// <summary>
        /// 锁③：闪烁发生在 `hit.m_damage` 写回之后，且只在「本次真有免伤层被核销」时发生。
        /// `willNegate` 必须在管道调用**之前**读（调用返回时条目可能已被用尽而移除）。
        /// </summary>
        [Fact]
        public void SourceLock_CombatPatches_ReadsNegateBeforeTheCall_AndBlinksAfterWriteBack()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            // 只看受击防御补丁本体：本文件里还有 4 处 `hit.m_damage = d;`（别的补丁），
            // 全文件 IndexOf 会拿到最早那处，把「写回早于管道」误报成真。
            int bodyAt = combat.IndexOf("static bool Prefix(Character __instance, long sender, HitData hit)", StringComparison.Ordinal);
            Assert.True(bodyAt > 0, "找不到受击防御补丁本体");
            string body = combat.Substring(bodyAt);
            int bodyEnd = body.IndexOf("[HarmonyPatch(", StringComparison.Ordinal);
            if (bodyEnd > 0) body = body.Substring(0, bodyEnd);

            int willNegateAt = body.IndexOf("bool willNegate", StringComparison.Ordinal);
            int pipelineAt = body.IndexOf("CombatPipeline.ApplyDefenseMitigationBeforeShield(", StringComparison.Ordinal);
            int writeBackAt = body.IndexOf("hit.m_damage = d;", StringComparison.Ordinal);
            int blinkAt = body.IndexOf("BlinkOnHitRuntime.TryBlink(", StringComparison.Ordinal);

            Assert.True(willNegateAt > 0, "找不到 willNegate 读点");
            Assert.True(pipelineAt > willNegateAt, "willNegate 必须在管道调用之前读（事后条目可能已被移除）");
            Assert.True(writeBackAt > pipelineAt, "找不到伤害写回锚点 hit.m_damage = d;");
            Assert.True(blinkAt > writeBackAt, "闪烁必须写在伤害写回之后（规格 §8.3-2 位置口径）");

            // 弹反优先不闪：条件里两个变量都要在（否则弹反那一下也会闪）
            Assert.Contains("if (willNegate && !parried)", body);
        }

        /// <summary>
        /// 锁④（M3 反向锁）：**全仓不得出现 `blink_charges` 字面量**（历史双计数器键已删）。
        /// 这条锁防的不是笔误，而是「下一波有人觉得缺一个次数键」把它复活（那会让 G1/G3 重新互相矛盾）。
        /// </summary>
        [Fact]
        public void SourceLock_NoBlinkChargesKeyAnywhere()
        {
            string forbidden = "blink_" + "charges";   // 拼出来，避免本文件自己成为命中项
            string self = Path.GetFileName(SourceFilePath());

            var hits = new List<string>();
            foreach (string file in SourceFiles("src"))
            {
                if (File.ReadAllText(file).IndexOf(forbidden, StringComparison.Ordinal) >= 0) hits.Add(file);
            }
            foreach (string file in DataFiles())
            {
                if (File.ReadAllText(file).IndexOf(forbidden, StringComparison.Ordinal) >= 0) hits.Add(file);
            }

            Assert.True(hits.Count == 0, "禁用的双计数器键复活了：" + string.Join(" / ", hits));
            Assert.False(string.IsNullOrEmpty(self));
        }

        /// <summary>
        /// 锁⑤：扫掠函数**只有一份定义**，且「可穿怪」只由可选参表达（规格 §8.3-3「禁复制扫掠函数」）。
        /// 传 5 个实参的调用点全仓恰好 1 处（= 闪烁运行时），四路既有调用点一个没改。
        /// </summary>
        [Fact]
        public void SourceLock_TryAdvanceStepHasSingleDefinitionAndSinglePierceCaller()
        {
            int definitions = 0;
            var pierceCallers = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file);
                definitions += CountOf(text, "public static StepOutcome TryAdvanceStep(");
                if (text.IndexOf("TryAdvanceStep(player, cur, dir, stepSize, pierceMonsters)", StringComparison.Ordinal) >= 0)
                {
                    pierceCallers.Add(Path.GetFileName(file));
                }
            }

            Assert.Equal(1, definitions);
            Assert.True(pierceCallers.Count == 1, "可穿怪扫掠调用点必须唯一，实际：" + string.Join(" / ", pierceCallers));
            Assert.Equal("BlinkOnHitRuntime.cs", pierceCallers[0]);

            // 缺省 false = 逐位旧行为（四路既有调用点一个没改）
            string sweep = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("float stepDistance, bool passThroughMonsters = false", sweep);
        }

        /// <summary>锁⑥：闪烁规格里**没有**次数（M3 单源：次数只能来自账本条目 Charges）。</summary>
        [Fact]
        public void SourceLock_BlinkProfileHoldsNoChargeCounter()
        {
            string blink = ReadSource("src", "BlinkOnHitRuntime.cs");
            Assert.DoesNotContain("Charges =", blink);
            Assert.DoesNotContain("int Charges", blink);
            Assert.DoesNotContain("blink_pierce =", blink);   // 键名必须走常量（禁裸字面量第二源）
        }

        /// <summary>锁⑦：输入方向只从公开口取一次（`Character.GetMoveDir()`），不反射 `m_moveDir` 第二源。</summary>
        [Fact]
        public void SourceLock_BlinkReadsMoveInputOnce_ThroughThePublicAccessor()
        {
            string blink = ReadSource("src", "BlinkOnHitRuntime.cs");
            Assert.Equal(1, CountOf(blink, "GetMoveDir()"));
            Assert.DoesNotContain("m_moveDir", blink);
        }

        /// <summary>锁⑧：退世界/重生必须清闪烁规格（CWT 弱键回收时机不确定，账本语义要求确定性复原）。</summary>
        [Fact]
        public void SourceLock_BlinkProfileIsClearedOnWorldExit()
        {
            Assert.Contains("BlinkOnHitRuntime.ClearAll()", ReadSource("src", "SkillSpecialHooks.cs"));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static IncomingDamagePacket Mitigate(
            StatusLedger ledger,
            IncomingDamagePacket packet,
            out bool parried,
            out float counter,
            PlayerDefenseProfile profile = null,
            bool isBlocking = false,
            float now = Now,
            bool consumeHitImmune = true)
        {
            return CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, profile, isBlocking, now, out parried, out counter, consumeHitImmune);
        }

        private static StatusLedger LedgerWithImmune(int charges, float duration = 30f, float now = Now)
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W13_A06a:" + BlinkOnHitRules.HitImmuneWireName,
                DisplayName = "受击免疫",
                Stat = StatusStat.HitImmune,
                Value = 1f,
                Charges = charges,
                Duration = duration
            }, now);
            return ledger;
        }

        private static SkillDefV3 BuffDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W13",
                School = "敏攻",
                Name = "闪身步单测",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Enabled = true,
                DmgScale = 1f,
                DefVersion = 3
            };
        }

        private static void AddBuff(SkillDefV3 def, string statWire, string attackCharges)
        {
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = statWire;
            buff.Params["value"] = "1";
            buff.Params["duration"] = "8";
            if (!string.IsNullOrEmpty(attackCharges)) buff.Params[SkillParamRules.AttackChargesKey] = attackCharges;
            def.Payloads.Add(buff);
        }

        private static IEnumerable<string> SourceFiles(params string[] subdirs)
        {
            string root = RepoRoot();
            var roots = new List<string>();
            if (subdirs.Length == 0) roots.Add(Path.Combine(root, "src"));
            else
            {
                for (int i = 0; i < subdirs.Length; i++) roots.Add(Path.Combine(root, subdirs[i]));
            }

            foreach (string dir in roots)
            {
                foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                    if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                    yield return file;
                }
            }
        }

        private static IEnumerable<string> DataFiles()
        {
            string dir = Path.Combine(RepoRoot(), "data");
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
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

        private static string SourceFilePath([CallerFilePath] string testFile = "")
        {
            return testFile;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
