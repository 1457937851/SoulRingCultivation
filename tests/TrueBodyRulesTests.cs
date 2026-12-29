using DouluoDalu;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-06 切片 A：武魂真身三分类 canon 数值真源（TrueBodyRules）纯数学锁。
    // 权威 = m5-proposal-tables.md §H + 监工拍板 P1~P7。
    public sealed class TrueBodyRulesTests
    {
        private static void AssertSpecs(IReadOnlyList<TrueBodyStatSpec> actual, params (StatusStat stat, float value)[] expected)
        {
            Assert.NotNull(actual);
            Assert.Equal(expected.Length, actual.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].stat, actual[i].Stat);
                Assert.Equal(expected[i].value, actual[i].Value, 3);
            }
        }

        private static string CategoryOf(string soulId)
        {
            if (soulId.StartsWith("S", StringComparison.Ordinal)) return "boss";
            if (soulId.StartsWith("B", StringComparison.Ordinal)) return "beast";
            return "weapon";
        }

        // ---------- 器·近战单手/双手（同一包） ----------

        [Theory]
        [InlineData("W01")]
        [InlineData("W02")]
        [InlineData("W06")]
        [InlineData("W19")]
        [InlineData("W20")]
        [InlineData("W21")]
        public void TrueBodyStatsFor_MeleeHasDamageAtkSpdLifestealCrit(string soulId)
        {
            AssertSpecs(TrueBodyRules.TrueBodyStatsFor(soulId, "weapon"),
                (StatusStat.DamagePct, 60f),
                (StatusStat.AttackSpeedPct, 20f),
                (StatusStat.LifestealPct, 15f),
                (StatusStat.CritChancePct, 40f));
        }

        // ---------- 器·弓/弩（装填走武器字段通道，账本只登记增伤） ----------

        [Theory]
        [InlineData("W07")]
        [InlineData("W08")]
        public void TrueBodyStatsFor_RangedHasDamageOnly(string soulId)
        {
            AssertSpecs(TrueBodyRules.TrueBodyStatsFor(soulId, "weapon"),
                (StatusStat.DamagePct, 60f));
        }

        // ---------- 器·法杖（魂耗 -50%） ----------

        [Fact]
        public void TrueBodyStatsFor_StaffHasDamageAndSpiritCost()
        {
            AssertSpecs(TrueBodyRules.TrueBodyStatsFor("W10", "weapon"),
                (StatusStat.DamagePct, 60f),
                (StatusStat.SpiritCostPct, 50f));
        }

        // ---------- 器·防御甲（减伤 + 反伤） ----------

        [Theory]
        [InlineData("W11")]
        [InlineData("W12")]
        [InlineData("W13")]
        public void TrueBodyStatsFor_ArmorHasDamageDtakenReflect(string soulId)
        {
            AssertSpecs(TrueBodyRules.TrueBodyStatsFor(soulId, "weapon"),
                (StatusStat.DamagePct, 60f),
                (StatusStat.DamageTakenPct, 30f),
                (StatusStat.ReflectPct, 20f));
        }

        // ---------- 器·盾（格挡/Parry 走武器字段与 charge，账本只登记增伤） ----------

        [Fact]
        public void TrueBodyStatsFor_ShieldHasDamageOnly()
        {
            AssertSpecs(TrueBodyRules.TrueBodyStatsFor("W18", "weapon"),
                (StatusStat.DamagePct, 60f));
        }

        // ---------- 辅助（无 DamagePct） ----------

        [Theory]
        [InlineData("W15")]
        [InlineData("W16")]
        [InlineData("W17")]
        [InlineData("W22")]
        public void TrueBodyStatsFor_SupportHasNoDamage(string soulId)
        {
            var specs = TrueBodyRules.TrueBodyStatsFor(soulId, "weapon");
            Assert.Empty(specs);
            Assert.DoesNotContain(specs, s => s.Stat == StatusStat.DamagePct);
        }

        // ---------- 兽 / Boss 同包 ----------

        [Fact]
        public void TrueBodyStatsFor_BeastAndBossSharePackage()
        {
            var beast = TrueBodyRules.TrueBodyStatsFor("B01", "beast");
            var boss = TrueBodyRules.TrueBodyStatsFor("S01", "boss");
            AssertSpecs(beast,
                (StatusStat.DamagePct, 60f),
                (StatusStat.MaxHpPct, 50f),
                (StatusStat.MoveSpeedPct, 30f),
                (StatusStat.KnockbackImmune, 1f));
            AssertSpecs(boss,
                (StatusStat.DamagePct, 60f),
                (StatusStat.MaxHpPct, 50f),
                (StatusStat.MoveSpeedPct, 30f),
                (StatusStat.KnockbackImmune, 1f));
        }

        // ---------- 源键前缀（禁 form:beast:） ----------

        [Theory]
        [InlineData("W01")]
        [InlineData("W07")]
        [InlineData("W10")]
        [InlineData("W11")]
        [InlineData("W18")]
        [InlineData("W15")]
        [InlineData("W22")]
        [InlineData("B01")]
        [InlineData("S01")]
        public void TrueBodyStatsFor_AllSourceKeysUseTrueBodyPrefixOnly(string soulId)
        {
            foreach (var spec in TrueBodyRules.TrueBodyStatsFor(soulId, CategoryOf(soulId)))
            {
                Assert.StartsWith(BeastFormRules.TrueBodySourcePrefix, spec.SourceKey, StringComparison.Ordinal);
                Assert.False(spec.SourceKey.StartsWith(BeastFormRules.SourcePrefix, StringComparison.Ordinal),
                    "真身源键禁止落入 form:beast: 前缀：" + spec.SourceKey);
            }
        }

        [Fact]
        public void TrueBodyStatsFor_DamageKeyAlignsWithLegacyConstant()
        {
            Assert.Equal(BeastFormRules.TrueBodySourceDamage,
                TrueBodyRules.TrueBodyStatsFor("W01", "weapon")[0].SourceKey);
        }

        // ---------- 武器字段通道因子 ----------

        [Fact]
        public void WeaponFactorsFor_ReloadOnBowCrossbowBlockOnShield()
        {
            Assert.Equal(0.5f, TrueBodyRules.WeaponFactorsFor("W07", "weapon").ReloadMultiplier, 3);
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("W07", "weapon").BlockPowerMultiplier, 3);
            Assert.Equal(0.5f, TrueBodyRules.WeaponFactorsFor("W08", "weapon").ReloadMultiplier, 3);
            Assert.Equal(1.5f, TrueBodyRules.WeaponFactorsFor("W18", "weapon").BlockPowerMultiplier, 3);
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("W18", "weapon").ReloadMultiplier, 3);
            // 其余档无因子
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("W01", "weapon").ReloadMultiplier, 3);
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("W01", "weapon").BlockPowerMultiplier, 3);
            Assert.Equal(1f, TrueBodyRules.WeaponFactorsFor("B01", "beast").BlockPowerMultiplier, 3);
        }

        // ---------- 武器字段通道因子（M5-11 切片 A 扩字段：弹数/毁前弹） ----------

        [Fact]
        public void WeaponFactorsFor_StaffGetsProjectileExtraAndDestroyFalse()
        {
            var staff = TrueBodyRules.WeaponFactorsFor("W10", "weapon");
            Assert.Equal(1, staff.ProjectilesExtra);
            Assert.True(staff.ForceDestroyPreviousProjectileFalse);

            // 弓弩（装填档）/盾（格挡档）/近战/兽：弹数加成 0、不强制毁前弹
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W07", "weapon").ProjectilesExtra);
            Assert.False(TrueBodyRules.WeaponFactorsFor("W07", "weapon").ForceDestroyPreviousProjectileFalse);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W18", "weapon").ProjectilesExtra);
            Assert.False(TrueBodyRules.WeaponFactorsFor("W18", "weapon").ForceDestroyPreviousProjectileFalse);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W01", "weapon").ProjectilesExtra);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("B01", "beast").ProjectilesExtra);
        }

        // ---------- Parry 规格 ----------

        [Fact]
        public void ParrySpecFor_OnlyShieldExtendsWindowAndGrantsOneCharge()
        {
            var spec = TrueBodyRules.ParrySpecFor("W18", "weapon");
            Assert.NotNull(spec);
            Assert.Equal(1f, spec.Value.WindowExtensionSeconds, 3);
            Assert.Equal(1, spec.Value.InitialCharges);
            Assert.Null(TrueBodyRules.ParrySpecFor("W01", "weapon"));
            Assert.Null(TrueBodyRules.ParrySpecFor("B01", "beast"));
        }

        // ---------- 辅助真身团队光环 ----------

        [Fact]
        public void SupportAuraFor_ToolAndFood()
        {
            var tool = TrueBodyRules.SupportAuraFor("W15", "weapon");
            Assert.NotNull(tool);
            Assert.Equal(10f, tool.Value.HpRegen, 3);
            Assert.Equal(10f, tool.Value.SpiritRegen, 3);
            Assert.Equal(0f, tool.Value.StaminaRegen, 3);
            Assert.Equal(10f, tool.Value.ResAllPct, 3);
            Assert.Equal(8f, tool.Value.Radius, 3);

            var food = TrueBodyRules.SupportAuraFor("W22", "weapon");
            Assert.NotNull(food);
            Assert.Equal(0f, food.Value.HpRegen, 3);
            Assert.Equal(0f, food.Value.SpiritRegen, 3);
            Assert.Equal(15f, food.Value.StaminaRegen, 3);
            Assert.Equal(0f, food.Value.ResAllPct, 3);
            Assert.Equal(8f, food.Value.Radius, 3);

            Assert.Null(TrueBodyRules.SupportAuraFor("W01", "weapon"));
            Assert.Null(TrueBodyRules.SupportAuraFor("B01", "beast"));
        }

        // ---------- Classify 分流覆盖（基础增伤 / 生命上限） ----------

        [Theory]
        [InlineData("W01", 60f)]
        [InlineData("W07", 60f)]
        [InlineData("W10", 60f)]
        [InlineData("W11", 60f)]
        [InlineData("W18", 60f)]
        [InlineData("W15", 0f)]
        [InlineData("W22", 0f)]
        [InlineData("B01", 60f)]
        [InlineData("S01", 60f)]
        public void BaseDamagePctFor_OffenseAndBeastSixtySupportZero(string soulId, float expected)
        {
            Assert.Equal(expected, TrueBodyRules.BaseDamagePctFor(soulId, CategoryOf(soulId)), 3);
        }

        [Theory]
        [InlineData("W01", 0f)]
        [InlineData("W15", 0f)]
        [InlineData("B01", 50f)]
        [InlineData("S01", 50f)]
        public void BaseMaxHpPctFor_OnlyBeastAndBoss(string soulId, float expected)
        {
            Assert.Equal(expected, TrueBodyRules.BaseMaxHpPctFor(soulId, CategoryOf(soulId)), 3);
        }

        // ---------- 魂耗折价纯数学（工单 06 切片 B） ----------

        [Theory]
        [InlineData(10f, 0f, 10f)]
        [InlineData(10f, -10f, 11f)]   // 批 3 · P1-1 契约变更：-10 = 加价 10%（旧口径当 0 处理）
        [InlineData(10f, 50f, 5f)]
        [InlineData(10f, 100f, 0f)]
        [InlineData(10f, 200f, 0f)]
        [InlineData(0f, 50f, 0f)]
        [InlineData(-5f, 50f, 0f)]
        public void SpiritCostAfterDiscount_HalvesAtFiftyAndClampsAtZero(float baseCost, float pct, float expected)
        {
            Assert.Equal(expected, TrueBodyRules.SpiritCostAfterDiscount(baseCost, pct), 3);
        }

        // ----------------------------------------------------------------------------------------
        // 批 3 · P1-1：魂耗乘率放开负值加价语义（pct &lt; 0 = 加价，钳 [-200,100]）
        // 规格：mechanism-wave-batch3-spec.md R2 §2.1 T1-T7。5 例：中性 / 旧折价 / 翻倍 / 端点 / 零费。
        // ----------------------------------------------------------------------------------------

        /// <summary>T1：pct=0（或未声明）= ×1（逐位旧行为）。</summary>
        [Fact]
        public void Zero_IsNeutral()
        {
            Assert.Equal(20f, TrueBodyRules.SpiritCostAfterDiscount(20f, 0f), 3);
        }

        /// <summary>T2：真身法杖档 pct=50 = ×0.5（旧行为保持，禁反号）。</summary>
        [Fact]
        public void Fifty_StillHalves()
        {
            Assert.Equal(10f, TrueBodyRules.SpiritCostAfterDiscount(20f, 50f), 3);
        }

        /// <summary>
        /// T3+T7：pct=-100 = ×2（20→40；W07 魂力箭每发 5→10）。
        /// 同例带**源码锁**（规格 §2.1 锁①②）：魂力公式在 TrueBodyRules 只出现 1 处 `1f - pct / 100f`；
        /// 体力公式 `1f + staminaCostPct / 100f` 在 CombatPipeline 只出现 1 处（禁顺手统一符号）。
        /// </summary>
        [Fact]
        public void Negative_DoublesAtHundred()
        {
            Assert.Equal(40f, TrueBodyRules.SpiritCostAfterDiscount(20f, -100f), 3);
            Assert.Equal(10f, TrueBodyRules.SpiritCostAfterDiscount(5f, -100f), 3);   // [SpiritShot] 每发口

            string core = ReadSource("src", "Core", "TrueBodyRules.cs");
            Assert.Equal(1, CountOf(core, "1f - pct / 100f"));
            string pipeline = ReadSource("src", "Core", "CombatPipeline.cs");
            Assert.Equal(1, CountOf(pipeline, "1f + staminaCostPct / 100f"));
        }

        /// <summary>T4+T5：pct=-999 钳到 -200 ⇒ ×3（20→60）；pct=200 钳到 100 ⇒ ×0（旧行为）。</summary>
        [Fact]
        public void ClampsAtBounds()
        {
            Assert.Equal(60f, TrueBodyRules.SpiritCostAfterDiscount(20f, -999f), 3);
            Assert.Equal(0f, TrueBodyRules.SpiritCostAfterDiscount(20f, 200f), 3);
            Assert.Equal(TrueBodyRules.SpiritCostSurchargeMinPct, -200f);
            Assert.Equal(TrueBodyRules.SpiritCostDiscountMaxPct, 100f);
        }

        /// <summary>T6：baseCost≤0 恒 0（零费不产生负消耗）。</summary>
        [Fact]
        public void ZeroBase_StaysZero()
        {
            Assert.Equal(0f, TrueBodyRules.SpiritCostAfterDiscount(0f, -100f), 3);
            Assert.Equal(0f, TrueBodyRules.SpiritCostAfterDiscount(-5f, -100f), 3);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = System.IO.Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(System.IO.File.Exists(path), "找不到源文件：" + path);
            return System.Text.Encoding.UTF8.GetString(System.IO.File.ReadAllBytes(path));
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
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

        // ---------- M5-06 切片 D：辅助真身团队光环工厂 + channel 隔离 ----------

        [Fact]
        public void ForTrueBodyAura_ToolHasHpSpiritResKeysFoodHasStaminaKey()
        {
            var tool = PassiveAggregateResult.ForTrueBodyAura(10f, 10f, 10f, 0f);
            Assert.Equal(10f, tool.HpRegen, 3);
            Assert.Equal(10f, tool.SpiritRegen, 3);
            Assert.Equal(10f, tool.ResAllPct, 3);
            Assert.Equal(0f, tool.StaminaRegen, 3);
            Assert.False(tool.IsEmpty);

            var food = PassiveAggregateResult.ForTrueBodyAura(0f, 0f, 0f, 15f);
            Assert.Equal(0f, food.HpRegen, 3);
            Assert.Equal(0f, food.SpiritRegen, 3);
            Assert.Equal(0f, food.ResAllPct, 3);
            Assert.Equal(15f, food.StaminaRegen, 3);
            Assert.False(food.IsEmpty);
        }

        [Fact]
        public void ForTrueBodyAura_OnlyWritesFourSlotsAndNoDamage()
        {
            var agg = PassiveAggregateResult.ForTrueBodyAura(10f, 10f, 10f, 15f);
            for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
            {
                var slot = (PassiveSlot)i;
                float v = agg.Get(slot);
                if (slot == PassiveSlot.HpRegen) Assert.Equal(10f, v, 3);
                else if (slot == PassiveSlot.SpiritRegen) Assert.Equal(10f, v, 3);
                else if (slot == PassiveSlot.ResAllPct) Assert.Equal(10f, v, 3);
                else if (slot == PassiveSlot.StaminaRegen) Assert.Equal(15f, v, 3);
                else Assert.Equal(0f, v, 3);
            }
            // 工厂绝不携带增伤（辅助真身零增伤）
            Assert.Equal(0f, agg.DamagePct, 3);
        }

        [Fact]
        public void SupportAuraChannel_RoundTripsAndIsIsolatedFromAlly()
        {
            var agg = PassiveAggregateResult.ForTrueBodyAura(10f, 10f, 10f, 0f);

            string tbWire = PassiveAuraCodec.Encode(agg, "唐三", 1.8f, clear: false, channel: "tb:support");
            Assert.True(PassiveAuraCodec.TryDecode(tbWire, out bool tbClear, out string tbCaster, out float tbDur, out var tbStats, out string tbChannel));
            Assert.False(tbClear);
            Assert.Equal("tb:support", tbChannel);
            Assert.Equal(3, tbStats.Count);

            // ally 与 tb:support 两个信道隔离
            string allyWire = PassiveAuraCodec.Encode(agg, "唐三", 1.8f, clear: false, channel: "ally");
            Assert.True(PassiveAuraCodec.TryDecode(allyWire, out _, out _, out _, out _, out string allyChannel));
            Assert.Equal("ally", allyChannel);
            Assert.NotEqual(tbChannel, allyChannel);

            // OnTrueBodyEnded 的宽清场信道 tb 与精确清场 tb:support 都满足 tb: 前缀（接收端 isTb 分支）
            string tbClearWire = PassiveAuraCodec.Encode(null, "唐三", 0f, clear: true, channel: "tb");
            Assert.True(PassiveAuraCodec.TryDecode(tbClearWire, out bool c, out _, out _, out var cs, out string cc));
            Assert.True(c);
            Assert.Equal("tb", cc);
            Assert.StartsWith("tb", cc);
            Assert.Empty(cs);
        }
    }
}
