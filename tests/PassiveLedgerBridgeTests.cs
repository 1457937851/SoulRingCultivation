using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class PassiveLedgerBridgeTests
    {
        [Fact]
        public void PassiveSlotLedgerMap_CoversAllSelfSlots_AndLeavesTargetSideUnmapped()
        {
            var mappedStats = new HashSet<StatusStat>();
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                StatusStat stat;
                if (PassiveSlotKeys.IsTargetSide(slot))
                {
                    // 对敌槽（hit_slow_pct）故意不入账本：映射了就变成「被动把自己减速」
                    Assert.False(PassiveSlotLedgerMap.TryToStatusStat(slot, out stat), "对敌槽位不得映射玩家属性：" + slot);
                    continue;
                }
                Assert.True(PassiveSlotLedgerMap.TryToStatusStat(slot, out stat), "未映射槽位：" + slot);
                Assert.True(mappedStats.Add(stat), "重复映射到同一 StatusStat：" + stat + " <- " + slot);
                Assert.False(string.IsNullOrEmpty(PassiveSlotLedgerMap.DisplayNameOf(slot)));
            }
            // 35 槽 − 1 个对敌槽 = 34 个自用映射（既有 34 槽一位不动）
            Assert.Equal(34, mappedStats.Count);
        }

        [Fact]
        public void SyncAggregate_WritesAllSlotsIntoStatusLedger_WithCapsAndNegativeStaminaCost()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 本用例锁的是**账本侧**（汇总帽 cdr 50 / 抗性 60 + 负 stamina_cost + 8 槽搬运），
                // 键数与值域都超写侧门 ⇒ 必须直接构造行（批 1 起正常写入路径写不出这种行；见 RowRaw 注释）。
                RowRaw("W01_P01", PassiveMode.Permanent, PassiveTrigger.None,
                    "damage_pct=15;cooldown_pct=70;fire_res_pct=80;stamina_cost_pct=-20;carry_weight=100;spirit_regen=3.5;hp_regen=2.5;affinity=25",
                    slot: 1)
            };

            var agg = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W01" });
            var ledger = new StatusLedger();

            PassiveLedgerBridge.SyncAggregate(ledger, "passive:perm:", agg, float.PositiveInfinity, 10f, "被动", "七杀剑", includeShield: true);

            Assert.Equal(15f, ledger.GetStat(StatusStat.DamagePct, 10f), 3);
            Assert.Equal(50f, ledger.GetStat(StatusStat.CooldownPct, 10f), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.FireResPct, 10f), 3);
            Assert.Equal(-20f, ledger.GetStat(StatusStat.StaminaCostPct, 10f), 3);
            Assert.Equal(100f, ledger.GetStat(StatusStat.CarryWeight, 10f), 3);
            Assert.Equal(3.5f, ledger.GetStat(StatusStat.SpiritRegen, 10f), 3);
            Assert.Equal(2.5f, ledger.GetStat(StatusStat.HpRegen, 10f), 3);
            Assert.Equal(25f, ledger.GetStat(StatusStat.AffinityGainPct, 10f), 3);

            // 再次同步较小值或清空时：旧较大值绝不残留
            PassiveLedgerBridge.SyncAggregate(ledger, "passive:perm:", PassiveAggregateResult.Empty, float.PositiveInfinity, 11f, "被动", "七杀剑");
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamagePct, 11f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.CooldownPct, 11f), 3);
        }

        [Fact]
        public void SyncAggregate_WhenIncludeShieldFalse_PreservesSeparateShieldEntries()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "passive:shield:hp_below",
                Stat = StatusStat.ShieldHP,
                Value = 60f,
                Duration = 8f
            }, 10f);

            var entries = new List<PassiveSkillEntry>
            {
                // 2 键 ⇒ 0.6：damage_pct 帽 12 / shield_hp 帽 24（本用例只断言伤害与「不覆盖旧盾」）
                Row("W11_P01", PassiveMode.Conditional, PassiveTrigger.HpBelow, "damage_pct=12;shield_hp=24", condition: "hp_pct=50")
            };
            var ev = PassiveEngine.EvaluateHpBelow(entries, new PassiveContext { SoulId = "W11", HpRatio = 0.4f });

            PassiveLedgerBridge.SyncAggregate(ledger, "passive:cond:hp_below:", ev.Effects, 1.0f, 10f, "背水", "低血", includeShield: false);

            Assert.Equal(12f, ledger.GetStat(StatusStat.DamagePct, 10f), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.ShieldHP, 10f), 3);
        }

        [Fact]
        public void ComputeTrueBodyDelta_ProducesExactDeltaWithCrossRowDiminish_AndClearsForW22()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Row("W01_P01", PassiveMode.Permanent, PassiveTrigger.None, "damage_pct=10", slot: 1),
                // 2 键 ⇒ 0.6：attack_speed_pct 帽 14.4（damage_pct 帽 12）
                Row("W01_P07", PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, "damage_pct=10;attack_speed_pct=14", slot: 7)
            };

            IReadOnlyList<PassiveTrueBodyAuraSpec> auras;
            var delta = PassiveLedgerBridge.ComputeTrueBodyDelta(entries, new PassiveContext { SoulId = "W01" }, out auras);

            // 第二次出现的 damage_pct 经 0.7 衰减：闲时 10+7=17，真身 10+14=24 -> delta=7
            Assert.Equal(7f, delta.DamagePct, 3);
            Assert.Equal(14f, delta.AttackSpeedPct, 3);
            Assert.Single(auras);
            // a2 纯报废（legacy 退役批·R1a）：condition.radius/duration 已退役，真身光环半径恒缺省 12。
            Assert.Equal(PassiveEngineRules.DefaultAuraRadius, auras[0].Radius, 3);

            // W22 灵肴鼎零真身联动
            var w22Entries = new List<PassiveSkillEntry>
            {
                Row("W22_P07", PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, "damage_pct=10", slot: 7)
            };
            IReadOnlyList<PassiveTrueBodyAuraSpec> w22Auras;
            var w22Delta = PassiveLedgerBridge.ComputeTrueBodyDelta(w22Entries, new PassiveContext { SoulId = "W22" }, out w22Auras);
            Assert.True(w22Delta.IsEmpty);
            Assert.Empty(w22Auras);
        }

        [Fact]
        public void PassiveOutOfCombatRules_ChecksAlertedEnemiesAndCooldownWindow()
        {
            Assert.True(PassiveOutOfCombatRules.IsOutOfCombat(10f, -999f, 6f, false));
            Assert.False(PassiveOutOfCombatRules.IsOutOfCombat(10f, -999f, 6f, true));
            Assert.False(PassiveOutOfCombatRules.IsOutOfCombat(10f, 5f, 6f, false));
            Assert.True(PassiveOutOfCombatRules.IsOutOfCombat(11f, 5f, 6f, false));
            Assert.False(PassiveOutOfCombatRules.IsOutOfCombat(20f, 5f, 6f, true));
        }

        [Fact]
        public void PassiveAuraCodec_RoundTripsStatsAndClearFlagSafely()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 3 键 ⇒ 0.5：res_all_pct 帽 5 / hp_regen 帽 3 / move_speed_pct 帽 7
                Row("W13_P09", PassiveMode.Aura, PassiveTrigger.AllyAura, "res_all_pct=5;hp_regen=3;move_speed_pct=7", slot: 9)
            };
            var res = PassiveEngine.EvaluateAllyAura(entries, new PassiveContext { SoulId = "W13", HasFriendlyAlliesInAura = true });

            string wire = PassiveAuraCodec.Encode(res.Effects, "唐|三;测试", 1.8f, clear: false);
            Assert.True(PassiveAuraCodec.TryDecode(wire, out bool clear, out string caster, out float dur, out var stats));
            Assert.False(clear);
            Assert.Equal("唐|三;测试", caster);
            Assert.Equal(1.8f, dur, 2);
            Assert.Equal(3, stats.Count);
            Assert.Contains(stats, kv => kv.Key == PassiveSlot.ResAllPct && System.Math.Abs(kv.Value - 5f) < 0.01f);
            Assert.Contains(stats, kv => kv.Key == PassiveSlot.HpRegen && System.Math.Abs(kv.Value - 3f) < 0.01f);
            Assert.Contains(stats, kv => kv.Key == PassiveSlot.MoveSpeedPct && System.Math.Abs(kv.Value - 7f) < 0.01f);

            string clearWire = PassiveAuraCodec.Encode(null, "唐三", 0f, clear: true);
            Assert.True(PassiveAuraCodec.TryDecode(clearWire, out bool isClear, out _, out _, out var emptyStats));
            Assert.True(isClear);
            Assert.Empty(emptyStats);

            // 带信道的编码/解码：ally 与 tb:W01_P07 互相隔离
            string tbWire = PassiveAuraCodec.Encode(res.Effects, "唐三", 1.5f, clear: false, channel: "tb:W01_P07");
            Assert.True(PassiveAuraCodec.TryDecode(tbWire, out bool tbClear, out string tbCaster, out float tbDur, out var tbStats, out string tbChannel));
            Assert.False(tbClear);
            Assert.Equal("唐三", tbCaster);
            Assert.Equal(1.5f, tbDur, 2);
            Assert.Equal("tb:W01_P07", tbChannel);
            Assert.Equal(3, tbStats.Count);

            string tbClearWire = PassiveAuraCodec.Encode(null, "唐三", 0f, clear: true, channel: "tb");
            Assert.True(PassiveAuraCodec.TryDecode(tbClearWire, out bool tbIsClear, out _, out _, out var tbEmpty, out string tbClearCh));
            Assert.True(tbIsClear);
            Assert.Equal("tb", tbClearCh);
            Assert.Empty(tbEmpty);

            Assert.False(PassiveAuraCodec.TryDecode("bad|payload", out _, out _, out _, out _));
        }

        [Fact]
        public void SyncShieldSlot_AppliesAndRemovesPermanentShieldIndependently()
        {
            var entries = new List<PassiveSkillEntry>
            {
                // 2 键 ⇒ 0.6：hp_max_pct 帽 14.4 / shield_hp 帽 48（×4 翻倍后；盾值本用例用显式 120 覆写、不参与断言）
                Row("W11_P02", PassiveMode.Permanent, PassiveTrigger.None, "hp_max_pct=7;shield_hp=24", slot: 2)
            };
            var agg = PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W11" });
            var ledger = new StatusLedger();

            PassiveLedgerBridge.SyncAggregate(ledger, "passive:perm:", agg, float.PositiveInfinity, 10f, "被动", "护盾", includeShield: false);
            Assert.Equal(7f, ledger.GetStat(StatusStat.MaxHpPct, 10f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ShieldHP, 10f), 3);

            // 落账值 = min(agg.ShieldHp, 座位帽)：2 键 ⇒ shield_hp 写侧帽 48（×4 翻倍后），agg.ShieldHp = 24（行里写的就是 24）⇒ 座帽 120 不生效、落到 24
            PassiveLedgerBridge.SyncShieldSlot(ledger, "passive:perm:", agg, float.PositiveInfinity, 10f, "被动", "护盾", 120f);
            Assert.Equal(24f, ledger.GetStat(StatusStat.ShieldHP, 10f), 3);

            PassiveLedgerBridge.SyncShieldSlot(ledger, "passive:perm:", PassiveAggregateResult.Empty, float.PositiveInfinity, 11f, "被动", "护盾", 120f);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ShieldHP, 11f), 3);
        }

        [Fact]
        public void StatusLedger_EnforcesArchetypeResistCapsOnElementalResists()
        {
            var ledger = new StatusLedger();
            var defaultCaps = new StatusCaps { ResistCapPct = 60f };
            var defCaps = new StatusCaps { ResistCapPct = 70f };

            ledger.Apply(new StatusRequest { SourceKey = "p:fire", Stat = StatusStat.FireResPct, Value = 85f, Duration = float.PositiveInfinity }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "p:frost", Stat = StatusStat.FrostResPct, Value = 75f, Duration = float.PositiveInfinity }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "p:light", Stat = StatusStat.LightningResPct, Value = 65f, Duration = float.PositiveInfinity }, 1f);
            ledger.Apply(new StatusRequest { SourceKey = "p:poison", Stat = StatusStat.PoisonResPct, Value = 90f, Duration = float.PositiveInfinity }, 1f);

            Assert.Equal(60f, ledger.GetStat(StatusStat.FireResPct, 1f, defaultCaps), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.FrostResPct, 1f, defaultCaps), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.LightningResPct, 1f, defaultCaps), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.PoisonResPct, 1f, defaultCaps), 3);

            Assert.Equal(70f, ledger.GetStat(StatusStat.FireResPct, 1f, defCaps), 3);
            Assert.Equal(70f, ledger.GetStat(StatusStat.FrostResPct, 1f, defCaps), 3);
            Assert.Equal(65f, ledger.GetStat(StatusStat.LightningResPct, 1f, defCaps), 3);
            Assert.Equal(70f, ledger.GetStat(StatusStat.PoisonResPct, 1f, defCaps), 3);
        }

        private static PassiveSkillEntry Row(string skillId, PassiveMode mode, PassiveTrigger trigger, string effects, string condition = "", int slot = 1)
        {
            Assert.True(SkillParamRules.TryParseEffects(effects, out var effMap, out string err1), err1);
            return RowFromMap(skillId, mode, trigger, effMap, condition, slot);
        }

        /// <summary>
        /// **运行期/账本层专用**行构造：effects 只走线语法（<see cref="SkillParamSyntax.TryParseParamMap"/>），
        /// 不过解析层的键数上限（<see cref="SkillParamRules.MaxPassiveEffects"/>）与单键写侧帽。
        /// 仅用于「锁汇总帽 50/60 与多槽搬运」这类写侧门之后不可达的用例；不复制任何值域/帽表，不进生产路径。
        /// </summary>
        private static PassiveSkillEntry RowRaw(string skillId, PassiveMode mode, PassiveTrigger trigger, string effects, string condition = "", int slot = 1)
        {
            Assert.True(SkillParamSyntax.TryParseParamMap(effects, out var effMap, out string err1), err1);
            return RowFromMap(skillId, mode, trigger, effMap, condition, slot);
        }

        private static PassiveSkillEntry RowFromMap(string skillId, PassiveMode mode, PassiveTrigger trigger, SkillParamMap effMap, string condition, int slot)
        {
            Assert.True(SkillParamRules.TryParseCondition(trigger, condition, out var condMap, out string err2), err2);
            return new PassiveSkillEntry(new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = skillId.Substring(0, 3),
                Slot = slot,
                NameBase = skillId,
                DisplayDesc = skillId,
                Mode = mode,
                Trigger = trigger,
                Condition = condMap,
                Effects = effMap
            }, 10f, 1);
        }
    }
}
