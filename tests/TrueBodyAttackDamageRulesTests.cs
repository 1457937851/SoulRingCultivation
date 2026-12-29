using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 真身普攻伤害口径（攻击模板 P3）· Core 纯函数真值表
    //
    // 被锁对象：`TrueBodyAttackDamageRules`（src/Core/TrueBodyAttackDamageRules.cs）。
    // 口径真源（尘 2026-12-07 拍板）：**与爪击同一套公式**（`SkillSystem.ApplyClawShared`）再乘真身增伤。
    //
    // 本文件只做数值断言，不做宿主行为断言（宿主面见 TrueBodyAttackDamageHostLockTests）。
    // 所有期望值都在注释里写成可手算的算式——改公式的人必须手算一遍才能过，不靠「改常量改期望」蒙混。
    //
    // 单位铁律：masteryPct 与 `SoulState.MasteryPct` 同单位 = **0~1 的比例**（0.5 = 50% 熟练度）。
    // ============================================================================================
    public sealed class TrueBodyAttackDamageRulesTests
    {
        // 常规兽（B01，非 S0 开头）⇒ 爪伤倍率 0.95；Boss（S01）⇒ 1.15。
        // 2026-12-20 尘拍板「兽爪也套上每 10 级 ×1.1」：爪伤再乘等级品质倍率
        // （复用 SoulWeaponRules：Lv1~9 ×1.0 / Lv10~19 ×1.1 / Lv20~29 ×1.2 / Lv30+ ×1.3 封顶）。
        private const string RegularSoul = "B01";
        private const string BossSoul = "S01";

        /// <summary>
        /// 主真值：70 级 / 7 环 / 熟练度 50% / 增伤 +60%（真身基础增伤）。
        /// <para>基础爪伤 = (12 + 70×0.8 + 7×4) × 0.95 = (12+56+28)×0.95 = 96×0.95 = 91.2；</para>
        /// <para>等级品质倍率 Lv70 ⇒ 品质 4 ×1.3 ⇒ 91.2×1.3 = **118.56**；</para>
        /// <para>熟练度 ×(1 + 0.5×0.5) = ×1.25 ⇒ 118.56×1.25 = **148.2**（= 端内爪击面板那份数）；</para>
        /// <para>真身增伤 ×(1 + 60/100) = ×1.6 ⇒ 148.2×1.6 = **237.12**（平衡复核就看这个数）。</para>
        /// </summary>
        [Fact]
        public void TruthTable_Level70SevenRingsMastery50Pct_Plus60Pct()
        {
            Assert.Equal(118.56f, TrueBodyAttackDamageRules.ClawDamage(70, 7, 0f, RegularSoul), 3);
            Assert.Equal(148.2f, TrueBodyAttackDamageRules.ClawDamage(70, 7, 0.5f, RegularSoul), 3);
            Assert.Equal(237.12f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, 60f), 3);
        }

        /// <summary>
        /// **核心不变量**：增伤为 0 ⇒ 结果与爪伤公式**逐位相同**（这就是「真身普攻与爪击同一套口径」的可断言形态）。
        /// <para>期望值用与 `ApplyClawShared` 逐字相同的算式现算一遍（不是调同一个函数对拍，防「同一处错两遍」）。</para>
        /// </summary>
        [Theory]
        [InlineData(1, 0, 0.0f)]
        [InlineData(70, 7, 0.5f)]
        [InlineData(70, 7, 1.0f)]
        [InlineData(120, 12, 0.37f)]
        [InlineData(200, 20, 0.8f)]
        public void ZeroBonus_EqualsClawFormula(int level, int rings, float masteryPct)
        {
            float expected = (12f + level * 0.8f + rings * 4f)
                * BeastFormRules.ClawDamageMultiplier(RegularSoul)
                * SoulWeaponRules.WeaponQualityDamageMultiplier(SoulWeaponRules.WeaponQualityForLevel(level))
                * (1f + masteryPct * 0.5f);
            Assert.Equal(expected, TrueBodyAttackDamageRules.TrueBodyAttackDamage(level, rings, masteryPct, RegularSoul, 0f), 3);
            Assert.Equal(expected, TrueBodyAttackDamageRules.ClawDamage(level, rings, masteryPct, RegularSoul), 3);
        }

        /// <summary>Boss 档（爪伤倍率 1.15 + Lv70 品质 ×1.3）：96×1.15=110.4 ⇒ ×1.3=143.52 ⇒ ×1.25=179.4 ⇒ ×1.6=**287.04**。</summary>
        [Fact]
        public void TruthTable_BossSoulUsesBossClawMultiplier()
        {
            Assert.Equal(179.4f, TrueBodyAttackDamageRules.ClawDamage(70, 7, 0.5f, BossSoul), 3);
            Assert.Equal(287.04f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, BossSoul, 60f), 3);
        }

        /// <summary>增伤乘区的线性性：+60% 与 +120% 两档 ⇒ 237.12 / 326.04（148.2 × 1.6 / 148.2 × 2.2，B01 70/7/50%，含 Lv70 品质 ×1.3）。</summary>
        [Fact]
        public void TruthTable_BonusPctScalesLinearly()
        {
            Assert.Equal(148.2f, TrueBodyAttackDamageRules.ClawDamage(70, 7, 0.5f, RegularSoul), 3);
            Assert.Equal(237.12f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, 60f), 3);
            Assert.Equal(326.04f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, 120f), 3);
        }

        /// <summary>
        /// 边界：等级 / 环数 / 熟练度 / 增伤 全为 0 ⇒ 只剩基础 12 × 0.95 × 品质1(×1.0) = **11.4**（不会出现 0 或负值）。
        /// </summary>
        [Fact]
        public void Boundary_AllZeroYieldsBaseTwelveTimesMultiplier()
        {
            Assert.Equal(11.4f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(0, 0, 0f, RegularSoul, 0f), 3);
            Assert.Equal(11.4f, TrueBodyAttackDamageRules.ClawDamage(0, 0, 0f, RegularSoul), 3);
        }

        /// <summary>
        /// 边界：负入参一律按 0 / 边界计，**绝不产生负伤害**。
        /// <para>负伤害在原版会被当成回血（`Character.Damage` 对负值不做保护），比 0 更危险，所以这里是硬断言。</para>
        /// </summary>
        [Fact]
        public void Boundary_NegativeInputsNeverProduceNegativeDamage()
        {
            // 负等级 / 负环数 ⇒ 按 0 计：只剩 12×0.95=11.4，×1.6 = 18.24
            Assert.Equal(18.24f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(-50, -7, 0f, RegularSoul, 60f), 3);
            // 负熟练度 ⇒ 按 0 计（不是 ×0.5）
            Assert.Equal(TrueBodyAttackDamageRules.ClawDamage(70, 7, 0f, RegularSoul),
                TrueBodyAttackDamageRules.ClawDamage(70, 7, -1f, RegularSoul), 3);
            // 负增伤 ⇒ 乘区恒 1（与 MonsterSkillDamageMultiplier 同口径），结果为 148.2 而非 148.2×0.4
            Assert.Equal(148.2f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, -60f), 3);
            Assert.True(TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, -5f, RegularSoul, -500f) >= 0f);
        }

        /// <summary>边界：NaN / ±Inf 入参不得把 NaN 传进伤害（原版 `HitData` 一旦吃到 NaN，血条会直接消失）。</summary>
        [Fact]
        public void Boundary_NaNInputsAreSanitizedToZero()
        {
            // 熟练度 NaN ⇒ 按 0 计（乘区仍是 ×1）
            Assert.Equal(118.56f, TrueBodyAttackDamageRules.ClawDamage(70, 7, float.NaN, RegularSoul), 3);
            Assert.Equal(148.2f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, float.NaN), 3);
            Assert.Equal(148.2f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, 0.5f, RegularSoul, float.PositiveInfinity), 3);
            Assert.False(float.IsNaN(TrueBodyAttackDamageRules.TrueBodyAttackDamage(70, 7, float.NaN, RegularSoul, float.NaN)));
        }

        /// <summary>
        /// 单位铁律：masteryPct 是 0~1 的**比例**。把 50（百分点）误传进来最多只能到 1.5 倍（= ×1.0 熟练度），
        /// 绝不能变成 ×26 的爆伤。
        /// </summary>
        [Fact]
        public void Boundary_MasteryIsFractionNotPercentPoints()
        {
            Assert.Equal(TrueBodyAttackDamageRules.ClawDamage(70, 7, 1f, RegularSoul),
                TrueBodyAttackDamageRules.ClawDamage(70, 7, 50f, RegularSoul), 3);
            Assert.Equal(177.84f, TrueBodyAttackDamageRules.ClawDamage(70, 7, 1f, RegularSoul), 3); // 96×0.95×1.3×1.5
        }

        // ============================================================================================
        // 等级品质倍率（2026-12-20 尘拍板「兽爪也套上每 10 级 ×1.1」）
        // 复用器武魂同一条 Core 规则 SoulWeaponRules：Lv1~9 ×1.0 / Lv10~19 ×1.1 / Lv20~29 ×1.2 / Lv30+ ×1.3
        // ============================================================================================

        [Theory]
        [InlineData(9, 18.24f)]    // 19.2 × 0.95 × 1.0
        [InlineData(10, 20.9f)]    // 20.0 × 0.95 × 1.1
        [InlineData(19, 28.424f)]  // 27.2 × 0.95 × 1.1
        [InlineData(20, 31.92f)]   // 28.0 × 0.95 × 1.2
        [InlineData(29, 40.128f)]  // 35.2 × 0.95 × 1.2
        [InlineData(30, 44.46f)]   // 36.0 × 0.95 × 1.3
        [InlineData(100, 113.62f)] // 92.0 × 0.95 × 1.3（封顶）
        public void QualityTier_BeastSoul_StepsEveryTenLevelsAndCapsAtLevel30(int level, float expected)
        {
            Assert.Equal(expected, TrueBodyAttackDamageRules.ClawDamage(level, 0, 0f, RegularSoul), 3);
        }

        [Theory]
        [InlineData(9, 22.08f)]    // 19.2 × 1.15 × 1.0
        [InlineData(10, 25.3f)]    // 20.0 × 1.15 × 1.1
        [InlineData(19, 34.408f)]  // 27.2 × 1.15 × 1.1
        [InlineData(20, 38.64f)]   // 28.0 × 1.15 × 1.2
        [InlineData(29, 48.576f)]  // 35.2 × 1.15 × 1.2
        [InlineData(30, 53.82f)]   // 36.0 × 1.15 × 1.3
        [InlineData(100, 137.54f)] // 92.0 × 1.15 × 1.3（封顶）
        public void QualityTier_BossSoul_StepsEveryTenLevelsAndCapsAtLevel30(int level, float expected)
        {
            Assert.Equal(expected, TrueBodyAttackDamageRules.ClawDamage(level, 0, 0f, BossSoul), 3);
        }

        [Fact]
        public void QualityTier_FlowsIntoTrueBodyAttackDamage()
        {
            // Lv10 B01：20.0 × 0.95 × 1.1 = 20.9；真身增伤 +60% ⇒ 33.44
            Assert.Equal(33.44f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(10, 0, 0f, RegularSoul, 60f), 3);
            // Lv9 仍是品质 1：19.2 × 0.95 × 1.0 × 1.6 = 29.184
            Assert.Equal(29.184f, TrueBodyAttackDamageRules.TrueBodyAttackDamage(9, 0, 0f, RegularSoul, 60f), 3);
        }

        [Fact]
        public void QualityTier_UsesSameRuleAsSoulWeaponRules()
        {
            // 边界与 SoulWeaponRules 单源锁死（防两处品质曲线各自漂移）
            Assert.Equal(
                SoulWeaponRules.WeaponQualityDamageMultiplier(SoulWeaponRules.WeaponQualityForLevel(9)) * (12f + 9 * 0.8f) * 0.95f,
                TrueBodyAttackDamageRules.ClawDamage(9, 0, 0f, RegularSoul), 3);
            Assert.Equal(1.3f, SoulWeaponRules.WeaponQualityDamageMultiplier(SoulWeaponRules.WeaponQualityForLevel(30)), 5);
        }

        // ============================================================================================
        // 源码锁：宿主 ApplyClawShared 必须走 Core 单源（禁内联爪伤公式，防品质倍率漏挂爪击/附体）
        // ============================================================================================

        [Fact]
        public void SourceLock_ApplyClawShared_DelegatesToCoreClawDamage()
        {
            string skill = ReadSource("src", "SkillSystem.cs");
            int at = skill.IndexOf("private static void ApplyClawShared(SoulState soul, Player player, bool needSnapshot)", StringComparison.Ordinal);
            Assert.True(at >= 0, "ApplyClawShared 缺失");
            int end = skill.IndexOf("public static void ActivateFormClaws", at, StringComparison.Ordinal);
            Assert.True(end > at, "切片终点缺失");
            string body = skill.Substring(at, end - at);
            Assert.Contains("TrueBodyAttackDamageRules.ClawDamage(soul.Level, soul.RingsAbsorbed, soul.MasteryPct, soul.SoulId)", body, StringComparison.Ordinal);
            // 反向锁：旧内联公式（四处常数/爪倍率直调）不得回来
            Assert.DoesNotContain("ClawDamageMultiplier", body, StringComparison.Ordinal);
            Assert.DoesNotContain("0.8f", body, StringComparison.Ordinal);
            Assert.DoesNotContain("12f + ", body, StringComparison.Ordinal);
            Assert.DoesNotContain("* 0.5f", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 伤害类型归属：保留怪物武器的原主类型；读不出才回落该魂的爪击类型
        // ============================================================================================

        /// <summary>武器主类型已知 ⇒ **原样保留**（钝/斩/刺/元素是 prefab 数据，本单只换数值）。</summary>
        [Theory]
        [InlineData("blunt")]
        [InlineData("slash")]
        [InlineData("pierce")]
        [InlineData("fire")]
        [InlineData("frost")]
        [InlineData("poison")]
        [InlineData("lightning")]
        [InlineData("spirit")]
        public void ResolveDamageType_KeepsWeaponMainType(string weaponType)
        {
            Assert.Equal(weaponType, TrueBodyAttackDamageRules.ResolveDamageType(weaponType, RegularSoul));
            // Boss 魂也不改变「武器原类型优先」这条
            Assert.Equal(weaponType, TrueBodyAttackDamageRules.ResolveDamageType(weaponType, BossSoul));
        }

        /// <summary>
        /// 武器伤害全 0（主类型读成 `none`）/ 空串 / null ⇒ 回落**该魂自己的爪击类型**。
        /// <para>B01=斩击、B03=穿刺、S01=雷电、S05=火焰（真源 `BeastFormRules.ClawDamageType`）。</para>
        /// </summary>
        [Theory]
        [InlineData("none", "B01", "slash")]
        [InlineData("", "B03", "pierce")]
        [InlineData(null, "S01", "lightning")]
        [InlineData("unknown_type", "S05", "fire")]
        public void ResolveDamageType_FallsBackToSoulClawType(string weaponType, string soulId, string expected)
        {
            Assert.Equal(expected, TrueBodyAttackDamageRules.ResolveDamageType(weaponType, soulId));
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
