using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 1 · M5（P0-7 次数型核销通道扩展 · 消费语义与五个核销点）xUnit 契约。
    ///
    /// 本片交付面（规格 R4 §5.2-§5.9）：
    ///   ① 消费语义：次数即层数、用完即移除、**每次按原值**（`EffectiveValue` 对次数条目不吃 `Stacks` 乘区）；
    ///      重施沿用账本现状「取 max」（value 取大、次数取大、到期取更晚）；
    ///   ② Core 单源 <see cref="SkillChargeRules"/>：`TriggerOf` / `HasConsumer` / `ShouldConsume` /
    ///      `IsLegacyChargeStat` / `TryConsumeFor`（每 stat 一个消费点的触发维表）；
    ///   ③ 宿主五个核销点（体力/魂力/受击/暴击/攻速，出伤维另有既有 next_attack_pct 行）；
    ///   ④ 挥空不扣次（与 `NextAttackPct` 同口径：伤害结算事件才扣）；
    ///   ⑤ 盟友仅自身（B6）：远端 WARN + lint 黄；⑥ lint 黄 `charges_without_consumer`。
    ///
    /// **测试边界（规格 §0.4）**：tests 只引用 Core、不引用宿主工程 ⇒ 宿主行为一律以**源码锁**表达，
    /// 禁止把宿主行为写成 Core 假绿断言；端内验收（铁壁 `attack_charges=3` 第 4 击无减伤等）归 W4 回归单。
    /// </summary>
    public sealed class SkillChargeRulesTests
    {
        // ============================================================================================
        // 一、触发维真值表（规格 §5.4-5：每 stat 一个消费点；表外一律 None）
        // ============================================================================================

        /// <summary>期望表：本表 + 「表外 ⇒ None」构成完整真值表（新增 stat 默认 None，被误挂会红）。</summary>
        private static readonly Dictionary<StatusStat, SkillChargeTrigger> ExpectedTriggers =
            new Dictionary<StatusStat, SkillChargeTrigger>
            {
                // 出伤事件（本地玩家为攻击者的 Character.Damage = 一次伤害结算）
                { StatusStat.NextAttackPct, SkillChargeTrigger.OutgoingAttack },
                { StatusStat.CritChancePct, SkillChargeTrigger.OutgoingAttack },
                { StatusStat.AttackSpeedPct, SkillChargeTrigger.OutgoingAttack },
                { StatusStat.DamagePct, SkillChargeTrigger.OutgoingAttack },
                // 受击事件（受击 owner 端减伤写回之后，两 stat 共用同一行）
                { StatusStat.DamageTakenPct, SkillChargeTrigger.IncomingHit },
                { StatusStat.DamageTakenFlat, SkillChargeTrigger.IncomingHit },
                // 体力 / 魂力真实扣减（两个不同入口）
                { StatusStat.StaminaCostPct, SkillChargeTrigger.StaminaSpend },
                { StatusStat.SpiritCostPct, SkillChargeTrigger.SpiritSpend },
                // 格挡 / 反击（既有必弹反分支）
                { StatusStat.Parry, SkillChargeTrigger.Block },
                { StatusStat.CounterAttack, SkillChargeTrigger.Block },
                // 致死拦截（既有护印）
                { StatusStat.DeathWard, SkillChargeTrigger.Lethal },
                // 开火事件（批 3 · P1-3）：弩门每发开火核销
                { StatusStat.AttackIntervalPct, SkillChargeTrigger.ShotFired },
                // 格挡/弹反（C 波 S1 · C10）：盾反眩晕秒数与 Parry/CounterAttack 同一事件（一次弹反 = 一层）
                { StatusStat.BlockStun, SkillChargeTrigger.Block },
                // 受击事件（C 波 S3 · C8）：一次性免伤层——与 DamageTakenPct/Flat 同一维（一次受击 = 一层），
                // 但消费点在防御管道内部的步骤 0.5（弹反后、固定减伤前），不在这张表能表达的位置。
                { StatusStat.HitImmune, SkillChargeTrigger.IncomingHit },
                // 出伤事件（P0-3 元素转换）：`attack_charges=N` = 「接下来 N 次普攻都转换」。两条同挂一维是刻意的——
                // pct 与 type 必须同步扣次（只扣 pct 会留下孤立 type 条目，HUD 挂着「转冰」却不生效）。
                // 消费点 = `PatchCombatAttackScale` 的攻击前缀（转换算完之后同段核销）。
                { StatusStat.DamageConvertPct, SkillChargeTrigger.OutgoingAttack },
                { StatusStat.DamageConvertType, SkillChargeTrigger.OutgoingAttack },
                // 出伤事件（缺口清账波 3）：`attack_stamina_cost_pct` 的 `attack_charges` = 「接下来 N 次攻击都吃折扣」。
                // **不能挂 StaminaSpend**：折扣在 UseStamina 就生效，而奔跑/跳跃/翻滚/格挡/技能也走那条路，
                // 挂那一维会出现「跑两步把三次攻击折扣花光」；次数只应该被攻击消耗 ⇒ 挂出伤结算维
                //（与 next_attack_pct / attack_speed_pct 同处：CombatPatches 攻击前缀）。
                { StatusStat.AttackStaminaCostPct, SkillChargeTrigger.OutgoingAttack }
            };

        [Fact]
        public void TriggerOf_FullEnumTruthTable_EverythingElseIsNone()
        {
            int mapped = 0;
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                SkillChargeTrigger expected;
                if (!ExpectedTriggers.TryGetValue(stat, out expected)) expected = SkillChargeTrigger.None;
                Assert.Equal(expected, SkillChargeRules.TriggerOf(stat));
                if (expected != SkillChargeTrigger.None) mapped++;
            }
            // 表宽是契约：多一支少一支都必须与规格同步（规格 §5.4-5 十一支 + C 波 S1 的 BlockStun 一支
            // + C 波 S3 的 HitImmune 一支 = 十四支 + P0-3 元素转换的 pct/type 两支 = 十六支
            // + 缺口清账波 3 的 attack_stamina_cost_pct 一支 = 十七支）
            Assert.Equal(17, mapped);
            Assert.Equal(17, ExpectedTriggers.Count);
        }

        [Fact]
        public void TriggerOf_SpiritCost_IsSpiritSpend_NotStaminaSpend()
        {
            // 审察 M4 的订正点：`spirit_cost_pct` **不走 UseStamina**，挂的是魂力真实扣减口
            Assert.Equal(SkillChargeTrigger.SpiritSpend, SkillChargeRules.TriggerOf(StatusStat.SpiritCostPct));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.SpiritCostPct, SkillChargeTrigger.StaminaSpend));
            Assert.Equal(SkillChargeTrigger.StaminaSpend, SkillChargeRules.TriggerOf(StatusStat.StaminaCostPct));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.StaminaCostPct, SkillChargeTrigger.SpiritSpend));
        }

        [Fact]
        public void TriggerOf_DamageTakenFlat_IsIncomingHit_LikePct()
        {
            // 审察 M4：`damage_taken_flat` 以前「无消费点」，现在与 pct 共用受击核销行
            Assert.Equal(SkillChargeTrigger.IncomingHit, SkillChargeRules.TriggerOf(StatusStat.DamageTakenFlat));
            Assert.Equal(SkillChargeTrigger.IncomingHit, SkillChargeRules.TriggerOf(StatusStat.DamageTakenPct));
        }

        [Fact]
        public void HasConsumer_ReflectsTable()
        {
            foreach (var kv in ExpectedTriggers) Assert.True(SkillChargeRules.HasConsumer(kv.Key), kv.Key.ToString());
            // 表外常见的「有读数、无核销点」stat：必须诚实报 false（lint 黄 charges_without_consumer 的判据）
            Assert.False(SkillChargeRules.HasConsumer(StatusStat.MoveSpeedPct));
            Assert.False(SkillChargeRules.HasConsumer(StatusStat.CritDamagePct));
            Assert.False(SkillChargeRules.HasConsumer(StatusStat.ShieldHP));
            Assert.False(SkillChargeRules.HasConsumer(StatusStat.LifestealPct));
        }

        [Fact]
        public void ShouldConsume_OnlyForOwnTrigger_AndNeverForNone()
        {
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                Assert.False(SkillChargeRules.ShouldConsume(stat, SkillChargeTrigger.None));
                foreach (SkillChargeTrigger trigger in Enum.GetValues(typeof(SkillChargeTrigger)))
                {
                    if (trigger == SkillChargeTrigger.None) continue;
                    bool expected = SkillChargeRules.TriggerOf(stat) == trigger;
                    Assert.Equal(expected, SkillChargeRules.ShouldConsume(stat, trigger));
                }
            }
        }

        [Fact]
        public void IsLegacyChargeStat_IsTheClosedSetOfThree()
        {
            // 规格 §5.4-4：旧 stat 硬编码下沉 Core 单源，闭集不得扩容（扩容 = 旧定义行为漂移）
            // 2026-12-10 积分-d 单 1a：`parry` 已移出闭集（改走 duration 窗口 / 显式 attack_charges）⇒ **四 → 三**。
            var legacy = new List<StatusStat>();
            foreach (StatusStat stat in Enum.GetValues(typeof(StatusStat)))
            {
                if (SkillChargeRules.IsLegacyChargeStat(stat)) legacy.Add(stat);
            }
            Assert.Equal(3, legacy.Count);
            Assert.DoesNotContain(StatusStat.Parry, legacy);
            Assert.Contains(StatusStat.CounterAttack, legacy);
            Assert.Contains(StatusStat.NextAttackPct, legacy);
            Assert.Contains(StatusStat.DeathWard, legacy);

            // 三支全部落在表内（旧 stat 不是「无消费点」），且新 stat 一个都不许混进来
            foreach (var stat in legacy) Assert.True(SkillChargeRules.HasConsumer(stat));
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.Parry));
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.DamagePct));
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.DamageTakenPct));
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.StaminaCostPct));
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.SpiritCostPct));
        }

        // ============================================================================================
        // 二、有效值三态（规格 §5.3：次数即层数 ⇒ 次数条目不吃 Stacks 乘区；变异 M5-1）
        // ============================================================================================

        [Fact]
        public void EffectiveValue_ChargeBased_IgnoresStacks()
        {
            var ledger = new StatusLedger();
            var e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 3), 0f);
            Assert.True(e.IsChargeBased);
            Assert.Equal(1, e.Stacks);
            Assert.Equal(50f, e.EffectiveValue);

            // 叠层模式下重施：Stacks 会涨到 max_stacks（只剩 HUD 观感），但**取值恒原值**
            var e2 = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 3), 0.1f);
            Assert.Equal(2, e2.Stacks);
            Assert.Equal(50f, e2.EffectiveValue);
            // 全来源合成同样不吃栈（消费点读的就是这个）
            Assert.Equal(50f, ledger.GetStat(StatusStat.DamageTakenPct, 0.2f));
        }

        [Fact]
        public void EffectiveValue_NonCharge_StillMultipliesStacks()
        {
            // 非次数条目（旧口径）逐位不变：叠到 3 层 = 3 倍值
            var ledger = new StatusLedger();
            ledger.Apply(PlainRequest("skill:dmg", StatusStat.DamagePct, 10f, maxStacks: 3), 0f);
            var e = ledger.Apply(PlainRequest("skill:dmg", StatusStat.DamagePct, 10f, maxStacks: 3), 0.1f);
            e = ledger.Apply(PlainRequest("skill:dmg", StatusStat.DamagePct, 10f, maxStacks: 3), 0.2f);
            Assert.False(e.IsChargeBased);
            Assert.Equal(3, e.Stacks);
            Assert.Equal(30f, e.EffectiveValue);
            Assert.Equal(30f, ledger.GetStat(StatusStat.DamagePct, 0.3f));
        }

        [Fact]
        public void EffectiveValue_ShieldHp_StaysRawValue()
        {
            var ledger = new StatusLedger();
            var e = ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:shield",
                Stat = StatusStat.ShieldHP,
                Value = 60f,
                MaxStacks = 3,
                Duration = 30f
            }, 0f);
            Assert.Equal(60f, e.EffectiveValue);
        }

        // ============================================================================================
        // 三、核销语义：每次按原值、用完即移除、不减层（T1；变异 M5-1 反例）
        // ============================================================================================

        [Fact]
        public void TryConsumeCharge_ReturnsRawValueEachTime_AndRemovesAtZero()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 3), 0f);
            // 重施一次把层数抬到 2（max_stacks=3 的叠层观感）：次数仍是 max(3,3)=3，**取值不得跟着翻倍**
            var before = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 3), 0.05f);
            Assert.Equal(2, before.Stacks);
            Assert.Equal(3, before.Charges);
            Assert.Equal(50f, before.EffectiveValue);

            for (int i = 0; i < 3; i++)
            {
                float consumed;
                Assert.True(ledger.TryConsumeCharge(StatusStat.DamageTakenPct, 0.5f, out consumed));
                // T1：前 3 次各 −50%（**不乘栈**，变异 M5-1 会把这里变成 100），每次返回值都是原值 50
                Assert.Equal(50f, consumed);
                // 层数不减（次数即层数，已经由 Charges 表达）
                Assert.Equal(2 - i, RemainingCharges(ledger, StatusStat.DamageTakenPct));
            }

            // 第 4 次：条目已移除 ⇒ 扣不动、值归 0（T1「第 4 次起无」）
            float none;
            Assert.False(ledger.TryConsumeCharge(StatusStat.DamageTakenPct, 0.6f, out none));
            Assert.Equal(0f, none);
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamageTakenPct, 0.6f));
            Assert.Empty(ledger.GetHudEntries(0.6f));
        }

        [Fact]
        public void TryConsumeCharge_ConsumesEveryMatchingEntryOnce()
        {
            // 异源两条都是次数条目：一次事件对每条各扣 1 次（返回合计，旧行为不变）
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:a", StatusStat.DamageTakenPct, 50f, charges: 1, maxStacks: 1), 0f);
            ledger.Apply(ChargeRequest("skill:b", StatusStat.DamageTakenPct, 30f, charges: 2, maxStacks: 1), 0f);
            float consumed;
            Assert.True(ledger.TryConsumeCharge(StatusStat.DamageTakenPct, 0.5f, out consumed));
            Assert.Equal(80f, consumed);
            Assert.Equal(1, RemainingCharges(ledger, StatusStat.DamageTakenPct));   // 只剩 b 的 1 次
        }

        [Fact]
        public void Tick_RemovesChargeEntry_WhenDurationExpiresFirst()
        {
            // 到期与次数谁先到都移除（移除时机不变：规格 §5.3 四断言④）
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 5, maxStacks: 1, duration: 2f), 0f);
            Assert.Single(ledger.GetHudEntries(1.9f));
            Assert.Empty(ledger.GetHudEntries(2.1f));
        }

        // ============================================================================================
        // 四、重施取 max（T10 / M11：value 取大、次数取大、到期取更晚；不叠加、不补满超额）
        // ============================================================================================

        [Fact]
        public void Recast_TakesMaxValueAndMaxCharges_NotSum()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 1), 0f);

            // 用掉一次（3 → 2）后再施放一个 2 次的：两边都是 2，不回退也不叠加
            ledger.ConsumeCharge(StatusStat.DamageTakenPct, 0.1f);
            var e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 2, maxStacks: 1), 0.2f);
            Assert.Equal(2, e.Charges);

            // 施放更多次数的：次数补到请求值（取 max，不是相加）
            e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 5, maxStacks: 1), 0.3f);
            Assert.Equal(5, e.Charges);

            // **关键反例（变异 M5-10 重施改覆盖）**：先用掉 2 次（5 → 3）再施放一个更少的 2 次
            // ⇒ 取 max 保 3（剩余次数不能被一次小请求抹掉）；改成「以本次为准」会退回 2
            ledger.ConsumeCharge(StatusStat.DamageTakenPct, 0.32f);
            ledger.ConsumeCharge(StatusStat.DamageTakenPct, 0.34f);
            Assert.Equal(3, RemainingCharges(ledger, StatusStat.DamageTakenPct));
            e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 2, maxStacks: 1), 0.36f);
            Assert.Equal(3, e.Charges);

            // 值更低的重施：值取大（保持 50），不下降；次数取 max 也不降到 2
            e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 40f, charges: 2, maxStacks: 1), 0.4f);
            Assert.Equal(50f, e.Value);
            Assert.Equal(50f, e.EffectiveValue);
            Assert.Equal(3, e.Charges);

            // 值更高的重施：值取大（60）
            e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 60f, charges: 3, maxStacks: 1), 0.5f);
            Assert.Equal(60f, e.Value);
            Assert.Equal(1, e.Stacks);   // max_stacks=1 ⇒ 不涨层
        }

        [Fact]
        public void Recast_TakesLaterExpiry()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 1, duration: 10f), 0f);
            var e = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 1, duration: 5f), 4f);
            // 到期取更晚：max(10, 4+5=9) = 10
            Assert.Equal(10f, e.ExpiresAt);
            var e2 = ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 3, maxStacks: 1, duration: 30f), 5f);
            Assert.Equal(35f, e2.ExpiresAt);
        }

        // ============================================================================================
        // 五、四 stat 逐位兼容（T5/T6；规格 §5.3 四断言）
        // ============================================================================================

        [Theory]
        [InlineData(StatusStat.CounterAttack)]
        [InlineData(StatusStat.NextAttackPct)]
        [InlineData(StatusStat.DeathWard)]
        public void LegacyThree_DefaultMaxStacksOne_IsBitCompatible(StatusStat stat)
        {
            // ① 判定表不变：不写 attack_charges 时这三支仍是次数条目（宿主 charges = maxStacks）
            Assert.True(SkillChargeRules.IsLegacyChargeStat(stat));

            var ledger = new StatusLedger();
            var e = ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:legacy:" + stat,
                Stat = stat,
                Value = 1f,
                MaxStacks = 1,
                Duration = 10f,
                Charges = 1
            }, 0f);

            // ② Stacks==1 时新旧同值；③ TryConsumeCharge 返回同值；④ 移除时机不变（归零即移除）
            Assert.True(e.IsChargeBased);
            Assert.Equal(1, e.Charges);
            Assert.Equal(1, e.Stacks);
            Assert.Equal(1f, e.EffectiveValue);
            float consumed;
            Assert.True(ledger.TryConsumeCharge(stat, 0.5f, out consumed));
            Assert.Equal(1f, consumed);
            Assert.Empty(ledger.GetHudEntries(0.5f));
        }

        [Fact]
        public void LegacyFour_WithMaxStacks_GetsThatManyCharges_AsBefore()
        {
            // 旧定义写 max_stacks=3（不写 attack_charges）时，今天仍是 3 次 —— 逐位不变
            var ledger = new StatusLedger();
            var e = ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:legacy:parry",
                Stat = StatusStat.Parry,
                Value = 1f,
                MaxStacks = 3,
                Duration = 10f,
                Charges = 3
            }, 0f);
            Assert.Equal(3, e.Charges);
            Assert.Equal(1f, e.EffectiveValue);
        }

        // ============================================================================================
        // 六、消费入口 TryConsumeFor（宿主五站点唯一调用口）：归属自检 + 只扣本条 stat
        // ============================================================================================

        [Fact]
        public void TryConsumeFor_ConsumesOnlyItsOwnStat()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dmg", StatusStat.DamagePct, 30f, charges: 2, maxStacks: 1), 0f);
            ledger.Apply(ChargeRequest("skill:spd", StatusStat.AttackSpeedPct, 20f, charges: 2, maxStacks: 1), 0f);

            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamagePct, SkillChargeTrigger.OutgoingAttack, 0.5f));
            Assert.Equal(1, RemainingCharges(ledger, StatusStat.DamagePct));
            Assert.Equal(2, RemainingCharges(ledger, StatusStat.AttackSpeedPct));   // 别的 stat 一次不动
        }

        [Fact]
        public void TryConsumeFor_WrongTriggerOrNoEntry_ReturnsFalse_AndDoesNotConsume()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:dt", StatusStat.DamageTakenPct, 50f, charges: 2, maxStacks: 1), 0f);

            // 归属不符（受击 stat 拿到出伤维）：不扣
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamageTakenPct, SkillChargeTrigger.OutgoingAttack, 0.5f));
            Assert.Equal(2, RemainingCharges(ledger, StatusStat.DamageTakenPct));

            // 表外 stat（MoveSpeedPct）+ 任何维：不扣（永远没有消费点）
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.MoveSpeedPct, SkillChargeTrigger.OutgoingAttack, 0.5f));

            // 账本为 null：不崩、返回 false
            Assert.False(SkillChargeRules.TryConsumeFor(null, StatusStat.DamageTakenPct, SkillChargeTrigger.IncomingHit, 0.5f));

            // 正维但没条目：false
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.StaminaCostPct, SkillChargeTrigger.StaminaSpend, 0.5f));
        }

        // ============================================================================================
        // 七、源码锁（宿主五核销点 + 单源下沉 + 盟友 WARN；规格 §5.7）
        // ============================================================================================

        [Fact]
        public void SourceLock_FiveConsumerSites_CallSingleSourceWithOwnStatAndTrigger()
        {
            string passive = ReadSource("src/PassiveRuntime.cs");
            string skillSystem = ReadSource("src/SkillSystem.cs");
            string combat = ReadSource("src/CombatPatches.cs");
            string buffs = ReadSource("src/DdBuffs.cs");
            string pipeline = ReadSource("src/Core/CombatPipeline.cs");

            // ① 体力真实扣减（PatchPassiveUseStamina Prefix 末尾；非 UseStamina 之外的第二套）
            string stamina = SourceLockKit.ExtractMethodBody(passive, "static void Prefix(Player __instance, ref float v)");
            Assert.Contains("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.StaminaCostPct, SkillChargeTrigger.StaminaSpend", stamina);

            // ② 魂力真实扣减（SkillSystem.SpendSpirit 折价返回后）
            string spendSpirit = SourceLockKit.ExtractMethodBody(skillSystem, "public static float SpendSpirit(SoulState soul, float baseCost)");
            Assert.Contains("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.SpiritCostPct, SkillChargeTrigger.SpiritSpend", spendSpirit);
            Assert.Contains("TrueBodyRules.SpiritCostAfterDiscount", spendSpirit);

            // ③ 受击核销行（PatchCombatVictimDefense：两个 stat 共用同一行，且必须落在减伤写回之后）
            string victim = SourceLockKit.ExtractMethodBody(combat, "static bool Prefix(Character __instance, long sender, HitData hit)");
            Assert.Contains("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenPct, SkillChargeTrigger.IncomingHit", victim);
            Assert.Contains("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenFlat, SkillChargeTrigger.IncomingHit", victim);
            int writeBack = victim.IndexOf("d.m_spirit = mitigated.Spirit;", StringComparison.Ordinal);
            int consumePct = victim.IndexOf("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.DamageTakenPct", StringComparison.Ordinal);
            Assert.True(writeBack >= 0 && consumePct > writeBack, "受击核销必须在减伤写回之后（顺序是命门，变异 M5-4）");

            // ④ 出伤核销（PatchCombatAttackScale 本地玩家分支：攻速扣次 + 回落动画速度）
            string attackScale = SourceLockKit.ExtractMethodBody(combat, "static void Prefix(Character __instance, HitData hit, bool __runOriginal)");
            Assert.Contains("SkillChargeRules.TryConsumeFor(soulAtk.Ledger, StatusStat.AttackSpeedPct,", attackScale);
            Assert.Contains("StatusRuntimeAdapter.SyncAnimatorSpeed(attackerPlayer, soulAtk);", attackScale);

            // ⑤ 暴击掷骰（RollCritMultiplier：读到 chance>0 之后、掷骰之前核销 ⇒ 无论是否暴击都扣）
            string crit = SourceLockKit.ExtractMethodBody(buffs, "public static float RollCritMultiplier(SoulState soul, float bonusCritChancePct, float bonusCritDamagePct)");
            Assert.Contains("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.CritChancePct, SkillChargeTrigger.OutgoingAttack", crit);
            int consumeCrit = crit.IndexOf("SkillChargeRules.TryConsumeFor(soul.Ledger, StatusStat.CritChancePct", StringComparison.Ordinal);
            int roll = crit.IndexOf("UnityEngine.Random.value * 100f >= chance", StringComparison.Ordinal);
            Assert.True(consumeCrit >= 0 && roll > consumeCrit, "暴击核销必须在掷骰之前（m6：没掷中也扣一次）");

            // ⑥ 既有出伤乘区行（OutgoingAttack 的 DamagePct，与既有 NextAttackPct 核销相邻）
            string evalMul = SourceLockKit.ExtractMethodBody(pipeline, "public static float EvaluatePlayerAttackMultiplier(");
            Assert.Contains("SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamagePct, SkillChargeTrigger.OutgoingAttack, now);", evalMul);
            int nextAtk = evalMul.IndexOf("ConsumeCharge(StatusStat.NextAttackPct, now)", StringComparison.Ordinal);
            int dmgConsume = evalMul.IndexOf("SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamagePct, SkillChargeTrigger.OutgoingAttack, now);", StringComparison.Ordinal);
            Assert.True(nextAtk >= 0 && dmgConsume > nextAtk, "DamagePct 扣次紧挨既有 NextAttackPct 核销（先取值、后扣次）");
        }

        [Fact]
        public void SourceLock_LegacyWhitelistSunkToCore_AndChargesFlowFromAttackCharges()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");

            // ① 旧三 stat 硬编码在宿主**一处不剩**（规格 §5.7 锁①；变异 M5-6）
            Assert.DoesNotContain("stat == StatusStat.Parry", executor);
            Assert.DoesNotContain("stat == StatusStat.CounterAttack", executor);
            Assert.DoesNotContain("stat == StatusStat.NextAttackPct", executor);
            Assert.DoesNotContain("stat == StatusStat.DeathWard", executor);

            // ② 判定表达式单源（chargeBased 只有一处、只看 attackCharges 与 IsLegacyChargeStat）
            Assert.Contains("bool chargeBased = attackCharges > 0 || SkillChargeRules.IsLegacyChargeStat(stat);", executor);
            Assert.Equal(1, CountOccurrences(executor, "bool chargeBased"));
            Assert.Contains("int charges = chargeBased ? (attackCharges > 0 ? attackCharges : maxStacks) : 0;", executor);
            Assert.Contains("Charges = charges", executor);

            // ③ `IsLegacyChargeStat` 全仓 1 定义 + 1 调用（规格 §5.7 锁②）——
            //    两个锚点分开数：注释/文档里的 `<see cref=…>` 引号带括号，不能用裸名计数冒充调用点
            Assert.Equal(1, CountOccurrences(AllSrcText(), "public static bool IsLegacyChargeStat(StatusStat stat)"));
            Assert.Equal(1, CountOccurrences(AllSrcText(), "SkillChargeRules.IsLegacyChargeStat(stat)"));

            // ④ 两个调用点都把载荷域 AttackCharges 传进去（buffStat / buffStat2），一处都不得漏
            Assert.Equal(2, CountOccurrences(executor, "p.AttackCharges"));
        }

        [Fact]
        public void SourceLock_AllyChargesWarnOnce_AndEffectiveValueChargeBranch()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            string ledger = ReadSource("src/Core/StatusLedger.cs");
            string rules = ReadSource("src/Core/SkillChargeRules.cs");

            // B6：远端分支的一次性 WARN（once 闩，不每发刷屏）+ 只有次数条目才提示
            // C 波 · S5（C5）：条件又加一道 charge-only stat 排除（收端已按 maxStacks 派生次数 ⇒ charge-only 真生效，不再告警）
            Assert.Contains("if (chargeBased && !SkillChargeRules.IsChargeOnlyStat(stat)) WarnAllyChargesUnsupportedOnce(ctx, stat);", executor);
            Assert.Contains("if (s_allyChargesWarned) return;", executor);
            Assert.Contains("s_allyChargesWarned = true;", executor);

            // EffectiveValue 三态（规格 §5.4-6；变异 M5-1 指 here）
            Assert.Contains("IsChargeBased ? Value : Value * Stacks", ledger);

            // Core 单源文件存在且三个公开判据都在（规格 §5.7 Core 面）
            Assert.Contains("public static SkillChargeTrigger TriggerOf(StatusStat stat)", rules);
            Assert.Contains("public static bool HasConsumer(StatusStat stat)", rules);
            Assert.Contains("public static bool ShouldConsume(StatusStat stat, SkillChargeTrigger trigger)", rules);
            Assert.Contains("public static bool TryConsumeFor(StatusLedger ledger, StatusStat stat, SkillChargeTrigger trigger, float now)", rules);
        }

        [Fact]
        public void SourceLock_NoSecondStatToTriggerTable()
        {
            // 「每 stat 一个消费点」的表只许在 Core 单源里出现一次：宿主不得自建 stat → 事件映射。
            // 判据：五个消费点文件都**不出现**其它维 stat 的核销调用（各站点只提自己的 stat）。
            string passive = ReadSource("src/PassiveRuntime.cs");
            string skillSystem = ReadSource("src/SkillSystem.cs");
            Assert.DoesNotContain("StatusStat.DamageTakenPct, SkillChargeTrigger", passive);
            Assert.DoesNotContain("StatusStat.StaminaCostPct, SkillChargeTrigger", skillSystem);
        }

        // ============================================================================================
        // 八、lint 黄码（charges_without_consumer / ally_charges_unsupported）
        // ============================================================================================

        [Fact]
        public void Lint_ChargesWithoutConsumer_YellowForStatWithoutConsumerPoint()
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_NOCONS", "move_speed_pct", "3"));
            SkillDefLintIssue issue = FindCode(report, SkillDefV3Lint.YChargesWithoutConsumer);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            // 说清是哪个属性没核销点（作者要知道删哪个键）
            Assert.Contains("move_speed_pct", issue.Message);
            // 与红码分开：值本身合法，不冒充 attack_charges_invalid
            Assert.Null(FindCode(report, SkillDefV3Lint.RAttackChargesInvalid));
        }

        [Theory]
        [InlineData("next_attack_pct")]
        [InlineData("crit_chance_pct")]
        [InlineData("attack_speed_pct")]
        [InlineData("damage_pct")]
        [InlineData("damage_taken_pct")]
        [InlineData("damage_taken_flat")]
        [InlineData("stamina_cost_pct")]
        [InlineData("spirit_cost_pct")]
        [InlineData("parry")]
        [InlineData("counter_attack")]
        [InlineData("death_ward")]
        public void Lint_ChargesWithoutConsumer_SilentForEveryStatWithConsumerPoint(string stat)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_HASCONS", stat, "3"));
            Assert.Null(FindCode(report, SkillDefV3Lint.YChargesWithoutConsumer));
        }

        [Fact]
        public void Lint_ChargesWithoutConsumer_AlsoChecksStat2()
        {
            // 一块两 stat（stat + stat2）：只要有一个没核销点就提醒，且只列没消费点的那个
            SkillDefV3 def = BaseDef("CUST_AC_STAT2");
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_taken_pct";
            buff.Params["value"] = "50";
            buff.Params["stat2"] = "move_speed_pct";
            buff.Params["value2"] = "10";
            buff.Params["duration"] = "60";
            buff.Params[SkillParamRules.AttackChargesKey] = "3";
            def.Payloads.Add(buff);

            SkillDefLintIssue issue = FindCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YChargesWithoutConsumer);
            Assert.NotNull(issue);
            Assert.Contains("move_speed_pct", issue.Message);
            Assert.DoesNotContain("damage_taken_pct", issue.Message);
        }

        [Fact]
        public void Lint_AllyChargesUnsupported_AlwaysYellowWhenChargesPresent()
        {
            // B6：次数 buff 只对自身生效 —— 任何带本键的 apply_buff 都要提示（扩 RPC 归后续单）
            SkillDefLintIssue issue = FindCode(
                SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_ALLY", "damage_taken_pct", "3")),
                SkillDefV3Lint.YAllyChargesUnsupported);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("attack_charges", issue.Message);
        }

        [Fact]
        public void Lint_NoChargeWarnings_WhenKeyAbsent()
        {
            // 旧定义（不写本键）零噪音：两个黄码一条不出
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_OLD", "damage_taken_pct", null));
            Assert.Null(FindCode(report, SkillDefV3Lint.YChargesWithoutConsumer));
            Assert.Null(FindCode(report, SkillDefV3Lint.YAllyChargesUnsupported));
        }

        [Fact]
        public void Lint_OutOfDomainCharges_IsRedOnly_NoChargeYellowDoubleReport()
        {
            // 值域非法（0）⇒ 只有红；黄码不参合（同一个错只说一次）
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(BuffDef("CUST_AC_ZERO", "damage_taken_pct", "0"));
            Assert.NotNull(FindCode(report, SkillDefV3Lint.RAttackChargesInvalid));
            Assert.Null(FindCode(report, SkillDefV3Lint.YChargesWithoutConsumer));
            Assert.Null(FindCode(report, SkillDefV3Lint.YAllyChargesUnsupported));
        }

        [Fact]
        public void Lint_NonApplyBuff_NoAttackChargesSemantics()
        {
            // 写在非 apply_buff 块：per-kind 白名单/黄 param_not_consumed_by_kind 负责，本检查不说话
            SkillDefV3 def = BaseDef("CUST_AC_KIND");
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params[SkillParamRules.AttackChargesKey] = "3";
            def.Payloads.Add(dmg);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Null(FindCode(report, SkillDefV3Lint.YChargesWithoutConsumer));
            Assert.Null(FindCode(report, SkillDefV3Lint.YAllyChargesUnsupported));
            Assert.NotNull(FindCode(report, SkillDefV3Lint.YParamNotConsumedByKind));
        }

        // ============================================================================================
        // 构造辅助
        // ============================================================================================

        private static StatusRequest ChargeRequest(
            string sourceKey, StatusStat stat, float value, int charges, int maxStacks, float duration = 60f)
        {
            return new StatusRequest
            {
                SourceKey = sourceKey,
                Stat = stat,
                Value = value,
                MaxStacks = maxStacks,
                Duration = duration,
                Charges = charges
            };
        }

        private static StatusRequest PlainRequest(string sourceKey, StatusStat stat, float value, int maxStacks)
        {
            return new StatusRequest
            {
                SourceKey = sourceKey,
                Stat = stat,
                Value = value,
                MaxStacks = maxStacks,
                Duration = 60f
            };
        }

        private static int RemainingCharges(StatusLedger ledger, StatusStat stat)
        {
            int sum = 0;
            List<StatusHudEntry> hud = ledger.GetHudEntries(0.5f);
            for (int i = 0; i < hud.Count; i++)
            {
                if (hud[i].Stat == stat) sum += hud[i].RemainingCharges;
            }
            return sum;
        }

        /// <summary>`apply_buff` 单块定义（stat/value=50/duration=60；<paramref name="attackCharges"/> 为 null 则不写本键）。</summary>
        private static SkillDefV3 BuffDef(string skillId, string stat, string attackCharges)
        {
            SkillDefV3 def = BaseDef(skillId);
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = stat;
            buff.Params["value"] = "50";
            buff.Params["duration"] = "60";
            if (attackCharges != null) buff.Params[SkillParamRules.AttackChargesKey] = attackCharges;
            def.Payloads.Add(buff);
            return def;
        }

        private static SkillDefV3 BaseDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "核销次数测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
        }

        private static SkillDefLintIssue FindCode(SkillDefLintReport report, string code)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return report.Issues[i];
            }
            return null;
        }

        private static int CountOccurrences(string text, string needle)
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

        /// <summary>全仓 `src/**.cs` 原文拼接（单源计数用）。</summary>
        private static string AllSrcText()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(srcRoot), "找不到源码根：" + srcRoot);
            var sb = new StringBuilder();
            string[] files = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                sb.Append(new UTF8Encoding(false).GetString(File.ReadAllBytes(files[i]))).Append('\n');
            }
            return sb.ToString();
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
