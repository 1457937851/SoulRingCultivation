using DouluoDalu;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-05 切片 A：六类虚弱模板真源（TrueBodyWeaknessRules）纯数学锁。
    // 权威 = m5-proposal-tables.md §P5 定档表 + issue 05 监工拍板 9 条。
    public sealed class TrueBodyWeaknessRulesTests
    {
        private static void AssertSpec(WeaknessSpec? spec, float duration, WeaknessMechanic mechanic,
            params (StatusStat stat, float value)[] expected)
        {
            Assert.NotNull(spec);
            Assert.Equal(duration, spec.Value.DurationSeconds, 3);
            Assert.Equal(mechanic, spec.Value.Mechanic);
            Assert.Equal(expected.Length, spec.Value.Stats.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i].stat, spec.Value.Stats[i].Stat);
                Assert.Equal(expected[i].value, spec.Value.Stats[i].Value, 3);
            }
        }

        // ---------- 六类模板数值/时长锁 ----------

        [Fact]
        public void WeaknessFor_Agile_HasMoveAndArmor_19s()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("敏攻", "", "", 300f), 19f, WeaknessMechanic.None,
                (StatusStat.MoveSpeedPct, -40f),
                (StatusStat.ArmorPct, -30f));
        }

        [Fact]
        public void WeaknessFor_Tank_HasAttackSpeedAndStamina_19s()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("坦克", "", "", 300f), 19f, WeaknessMechanic.None,
                (StatusStat.AttackSpeedPct, -35f),
                (StatusStat.StaminaRegen, -50f));
        }

        [Fact]
        public void WeaknessFor_Flight_HasOverheatAttackSpeed_19s()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("飞行", "", "", 300f), 19f, WeaknessMechanic.Overheat,
                (StatusStat.AttackSpeedPct, -20f));
        }

        [Fact]
        public void WeaknessFor_Venom_IsMechanicOnly_19s()
        {
            var spec = TrueBodyWeaknessRules.WeaknessFor("毒虫", "", "", 300f);
            Assert.NotNull(spec);
            Assert.Equal(19f, spec.Value.DurationSeconds, 3);
            Assert.Empty(spec.Value.Stats);
            Assert.True(spec.Value.HasMechanic(WeaknessMechanic.Stun));
            Assert.True(spec.Value.HasMechanic(WeaknessMechanic.Reveal));
        }

        [Fact]
        public void WeaknessFor_Caster_HasSpiritRegen_19s()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("法伤", "", "", 300f), 19f, WeaknessMechanic.None,
                (StatusStat.SpiritRegenPct, -50f));
        }

        [Fact]
        public void WeaknessFor_SpecialMobility_HasMoveLock_19s()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("特殊", "特殊机动", "", 300f), 19f, WeaknessMechanic.MoveLock,
                (StatusStat.MoveSpeedPct, -40f));
        }

        [Fact]
        public void WeaknessFor_SpecialWater_IsEmptyApi_19s()
        {
            // 水→脱水耐力锁：空档（§P5 无兽对应），留 API，无账本条目
            var spec = TrueBodyWeaknessRules.WeaknessFor("特殊", "特殊水", "", 300f);
            Assert.NotNull(spec);
            Assert.Equal(19f, spec.Value.DurationSeconds, 3);
            Assert.Empty(spec.Value.Stats);
            Assert.True(spec.Value.HasMechanic(WeaknessMechanic.WaterStaminaLock));
        }

        // ---------- weapon / 空 / 未知 → null（不施加） ----------

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("未知")]
        [InlineData("   ")]
        public void WeaknessFor_EmptyOrUnknown_ReturnsNull(string weaknessProfile)
        {
            Assert.Null(TrueBodyWeaknessRules.WeaknessFor(weaknessProfile, "", "", 300f));
        }

        // ---------- 源键前缀（form:weak:） ----------

        [Fact]
        public void WeaknessStatSpec_SourceKey_UsesWeakPrefix()
        {
            var spec = TrueBodyWeaknessRules.WeaknessFor("敏攻", "", "", 300f);
            Assert.NotNull(spec);
            Assert.Equal("form:weak:move", spec.Value.Stats[0].SourceKey);
            Assert.Equal("form:weak:armor", spec.Value.Stats[1].SourceKey);

            var tank = TrueBodyWeaknessRules.WeaknessFor("坦克", "", "", 300f);
            Assert.NotNull(tank);
            Assert.Equal("form:weak:atkspd", tank.Value.Stats[0].SourceKey);
            Assert.Equal("form:weak:stamina", tank.Value.Stats[1].SourceKey);

            var caster = TrueBodyWeaknessRules.WeaknessFor("法伤", "", "", 300f);
            Assert.NotNull(caster);
            Assert.Equal("form:weak:spirit", caster.Value.Stats[0].SourceKey);
        }

        // ---------- weakness_profile 分流（B20 壁虱后：坦克身 / 毒虫弱，刻意分离） ----------

        [Fact]
        public void WeaknessFor_B20TankBodyVenomWeakness_ResolvesAsVenom()
        {
            // B20 profile=坦克 但 weakness_profile=毒虫：虚弱按毒虫模板，不按坦克
            var spec = TrueBodyWeaknessRules.WeaknessFor("毒虫", "坦克", "", 300f);
            Assert.NotNull(spec);
            Assert.Empty(spec.Value.Stats);
            Assert.True(spec.Value.HasMechanic(WeaknessMechanic.Stun));
            Assert.True(spec.Value.HasMechanic(WeaknessMechanic.Reveal));
        }

        // ---------- 切片 F：器/辅助通用轻度虚弱（category=weapon → 攻速 -15% / 5s） ----------

        [Fact]
        public void WeaknessFor_WeaponCategory_ReturnsUniversalLightWeakness()
        {
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("", "", "weapon", 300f), 19f, WeaknessMechanic.None,
                (StatusStat.AttackSpeedPct, -15f));
        }

        [Fact]
        public void WeaknessFor_SupportToolAndFood_AreWeaponCategory()
        {
            // W15（天工锤 SupportTool）与 W22（灵肴鼎 SupportFood）均 category=weapon → 通用轻度虚弱
            var w15 = WuhunData.ById("W15");
            var w22 = WuhunData.ById("W22");
            Assert.NotNull(w15);
            Assert.NotNull(w22);
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor(w15.WeaknessProfile, w15.Profile, w15.Category, 300f), 19f, WeaknessMechanic.None,
                (StatusStat.AttackSpeedPct, -15f));
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor(w22.WeaknessProfile, w22.Profile, w22.Category, 300f), 19f, WeaknessMechanic.None,
                (StatusStat.AttackSpeedPct, -15f));
        }

        [Fact]
        public void WeaknessFor_BeastProfileUnaffectedByWeaponCategory()
        {
            // 兽/Boss 按六类剖面，category 参数不影响（即使误传 weapon 也仍走剖面）
            AssertSpec(TrueBodyWeaknessRules.WeaknessFor("敏攻", "敏攻", "weapon", 300f), 19f, WeaknessMechanic.None,
                (StatusStat.MoveSpeedPct, -40f),
                (StatusStat.ArmorPct, -30f));
        }

        [Fact]
        public void WeaknessFor_BeastOrBossEmptyProfile_ReturnsNull()
        {
            // 兽/Boss 空 weakness_profile 且 category 非 weapon → 仍不施加（切片 A 口径不变）
            Assert.Null(TrueBodyWeaknessRules.WeaknessFor("", "", "beast", 300f));
            Assert.Null(TrueBodyWeaknessRules.WeaknessFor("", "", "boss", 300f));
        }

        // ---------- §P5 逐行对表（36 兽/Boss + 20 器，共 56 嵌入式） ----------

        [Fact]
        public void Embedded_WeaknessProfileCountsMatchP5()
        {
            var counts = new Dictionary<string, int>();
            foreach (var def in WuhunData.Embedded)
            {
                var w = def.WeaknessProfile ?? "";
                if (w == "") continue;
                counts[w] = counts.TryGetValue(w, out var c) ? c + 1 : 1;
            }
            Assert.Equal(9, counts["敏攻"]);
            Assert.Equal(12, counts["坦克"]);
            Assert.Equal(4, counts["飞行"]);
            Assert.Equal(5, counts["毒虫"]);
            Assert.Equal(5, counts["法伤"]);
            Assert.Equal(1, counts["特殊"]);
            Assert.Equal(36, counts.Values.Sum());
        }

        [Fact]
        public void WeaknessFor_EveryEmbeddedDefMatchesP5()
        {
            int nonEmpty = 0, empty = 0;
            foreach (var def in WuhunData.Embedded)
            {
                var spec = TrueBodyWeaknessRules.WeaknessFor(def.WeaknessProfile, def.Profile, "", 300f);
                if (string.IsNullOrEmpty(def.WeaknessProfile))
                {
                    Assert.Null(spec);
                    empty++;
                    continue;
                }
                Assert.NotNull(spec);
                nonEmpty++;
                // T4-a（需求 truebody-v1 §E2）：**时长不再按剖面分化**——六类剖面统一 10 + d×3%。
                // 默认入参 = canon 300s ⇒ 全部 19s（旧口径 每剖面 8s/6s 已作废）。
                Assert.Equal(19f, spec.Value.DurationSeconds, 3);
            }
            Assert.Equal(36, nonEmpty);
            Assert.Equal(20, empty);
        }

        // ---------- T4-a §E2：虚弱时长真值表（10s + 本次真身时长 × 3%） ----------

        [Theory]
        [InlineData(300f, 19f)]       // 新默认时长
        [InlineData(25f, 10.75f)]     // 改前旧默认
        [InlineData(60f, 11.8f)]
        [InlineData(120f, 13.6f)]
        [InlineData(1f, 10.03f)]      // 下限帧
        public void WeaknessDurationSecondsFor_IsBasePlusThreePercentOfThisTrueBody(float duration, float expected)
        {
            Assert.Equal(expected, TrueBodyWeaknessRules.WeaknessDurationSecondsFor(duration), 3);
        }

        [Fact]
        public void WeaknessDurationSecondsFor_NonFiniteFallsBackToCanonDuration()
        {
            // NaN/±∞ 进公式会让虚弱窗变成 NaN ⇒ ActiveMechanic 判定全假、虚弱静默失效；一律回落 canon 300s 帧
            float canon = TrueBodyWeaknessRules.WeaknessDurationSecondsFor(TrueBodyRules.DurationSeconds);
            Assert.Equal(19f, canon, 3);
            Assert.Equal(canon, TrueBodyWeaknessRules.WeaknessDurationSecondsFor(float.NaN), 3);
            Assert.Equal(canon, TrueBodyWeaknessRules.WeaknessDurationSecondsFor(float.PositiveInfinity), 3);
            Assert.Equal(canon, TrueBodyWeaknessRules.WeaknessDurationSecondsFor(float.NegativeInfinity), 3);
            // 负时长按 0 算（不能把虚弱窗算成比基础 10s 还短）
            Assert.Equal(10f, TrueBodyWeaknessRules.WeaknessDurationSecondsFor(-50f), 3);
        }

        [Fact]
        public void WeaknessFor_ScalesAllSixProfilesAndWeaponByTheSameFormula()
        {
            // 六类剖面 + 器/辅助：同一入参必须得出同一时长（防未来某一天又给某个档开小灶）
            foreach (string profile in new[] { "敏攻", "坦克", "飞行", "毒虫", "法伤", "特殊" })
            {
                var spec = TrueBodyWeaknessRules.WeaknessFor(profile, "特殊机动", "", 60f);
                Assert.NotNull(spec);
                Assert.Equal(11.8f, spec.Value.DurationSeconds, 3);
            }
            var weapon = TrueBodyWeaknessRules.WeaknessFor("", "", "weapon", 60f);
            Assert.NotNull(weapon);
            Assert.Equal(11.8f, weapon.Value.DurationSeconds, 3);
        }
    }
}
