using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 魂武武器品质随等级（尘 2026-12-20 拍板「做吧 +10%」）—— 纯规则 + 宿主接线源码锁
    //
    // 规则：品质 = 1 + min(3, max(0, level) / 10)（Lv1~9→1 / 10~19→2 / 20~29→3 / Lv30+→4）；
    // 每 +1 品质 = 该魂武公式面板 ×1.1（品质 q 倍率 = 1 + 0.10×(q−1)，品 4 = ×1.3）。
    // 与档位 prefab 无关；不使用原版 m_damagesPerLevel（尘已否决：木剑 +1/级会变最垃圾）。
    // 适用：带普攻的器武魂武器 + 盾 W18（格挡值×倍率）+ 护甲 W11~W13（ApplySoulArmorStats，护甲值×倍率）
    //   —— 2026-12-20 尘拍板「护甲和盾都套上」；仍排除：W22 灵肴鼎（无攻击/无格挡，品质恒 1）。
    // ============================================================================================
    public sealed class SoulWeaponQualityTests
    {
        [Fact]
        public void Constants_MatchDecidedRule()
        {
            Assert.Equal(4, SoulWeaponRules.WeaponMaxQuality);
            Assert.Equal(0.10f, SoulWeaponRules.WeaponQualityDamageStep);
        }

        [Theory]
        [InlineData(-10, 1)]
        [InlineData(-1, 1)]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(9, 1)]
        [InlineData(10, 2)]
        [InlineData(19, 2)]
        [InlineData(20, 3)]
        [InlineData(29, 3)]
        [InlineData(30, 4)]
        [InlineData(39, 4)]
        [InlineData(100, 4)]
        [InlineData(9999, 4)]
        public void WeaponQualityForLevel_Boundaries_AndCapsAtFour(int level, int expected)
        {
            Assert.Equal(expected, SoulWeaponRules.WeaponQualityForLevel(level));
        }

        [Theory]
        [InlineData(1, 1.0f)]
        [InlineData(2, 1.1f)]
        [InlineData(3, 1.2f)]
        [InlineData(4, 1.3f)]
        public void WeaponQualityDamageMultiplier_QualityOneToFour(int quality, float expected)
        {
            Assert.Equal(expected, SoulWeaponRules.WeaponQualityDamageMultiplier(quality), 5);
        }

        [Fact]
        public void WeaponQualityDamageMultiplier_ClampsOutOfRange()
        {
            Assert.Equal(1.0f, SoulWeaponRules.WeaponQualityDamageMultiplier(0), 5);
            Assert.Equal(1.0f, SoulWeaponRules.WeaponQualityDamageMultiplier(-3), 5);
            Assert.Equal(1.3f, SoulWeaponRules.WeaponQualityDamageMultiplier(5), 5);
            Assert.Equal(1.3f, SoulWeaponRules.WeaponQualityDamageMultiplier(99), 5);
        }

        [Theory]
        // 带普攻的器武魂武器：全部适用（W16/W17 伤害 0，乘不乘都不影响数值；W10 法杖同规则）
        [InlineData("W01", false, true)]
        [InlineData("W02", false, true)]
        [InlineData("W03", false, true)]
        [InlineData("W04", false, true)]
        [InlineData("W05", false, true)]
        [InlineData("W06", false, true)]
        [InlineData("W07", false, true)]
        [InlineData("W08", false, true)]
        [InlineData("W10", false, true)]
        [InlineData("W15", false, true)]
        [InlineData("W16", false, true)]
        [InlineData("W17", false, true)]
        [InlineData("W19", false, true)]
        [InlineData("W20", false, true)]
        [InlineData("W21", false, true)]
        // 2026-12-20 「护甲和盾都套上」：盾 W18（含盾类物品类型）、护甲 W11~W13 均适用；
        // 盾类物品类型自本口径起不再排除（W01+盾类也返回 true，仅作参数占位语义）。
        [InlineData("W18", false, true)]
        [InlineData("W18", true, true)]
        [InlineData("W11", false, true)]
        [InlineData("W12", false, true)]
        [InlineData("W13", false, true)]
        [InlineData("W01", true, true)]
        // 仍排除：W22 灵肴鼎（无攻击/无格挡）、空 soulId
        [InlineData("W22", false, false)]
        [InlineData("W22", true, false)]
        [InlineData("", false, false)]
        [InlineData(null, false, false)]
        public void WeaponQualityApplies_AllGearSouls_ExcludesOnlyFoodUtility(string soulId, bool isShield, bool expected)
        {
            Assert.Equal(expected, SoulWeaponRules.WeaponQualityApplies(soulId, isShield));
        }

        // ----------------------------------------------------------------------------------------
        // 2026-12-20 「护甲和盾都套上」：护甲值 / 盾格挡值的 Lv9/10/20/30 边界倍率
        // （纯规则组合：宿主乘法顺序由下方源码锁钉住）
        // ----------------------------------------------------------------------------------------

        [Theory]
        // 护甲默认公式：CfgArmorBase 4 + Level×0.5（+ Rings×CfgArmorPerRing），无环：
        //   Lv9 = 8.5 ×1.0 / Lv10 = 9 ×1.1 = 9.9 / Lv20 = 14 ×1.2 = 16.8 / Lv30 = 19 ×1.3 = 24.7
        [InlineData(9, 8.5f)]
        [InlineData(10, 9.9f)]
        [InlineData(20, 16.8f)]
        [InlineData(30, 24.7f)]
        public void ArmorValue_Lv9_10_20_30_Boundaries_ApplyQualityMultiplier(int level, float expected)
        {
            float baseArmor = 4f + level * 0.5f;
            float actual = baseArmor * SoulWeaponRules.WeaponQualityDamageMultiplier(
                SoulWeaponRules.WeaponQualityForLevel(level));
            Assert.Equal(expected, actual, 3);
        }

        [Theory]
        // 盾格挡值：ArchetypeRules.ShieldBlockPower(level, 0) = 20 + 0.6×level；
        //   无弹反底座（tier3）×1.5；再 × 品质倍率。
        //   Lv9  = 25.4×1.5×1.0 = 38.1
        //   Lv10 = 26.0×1.5×1.1 = 42.9
        //   Lv20 = 32.0×1.5×1.2 = 57.6
        //   Lv30 = 38.0×1.5×1.3 = 74.1
        [InlineData(9, 38.1f)]
        [InlineData(10, 42.9f)]
        [InlineData(20, 57.6f)]
        [InlineData(30, 74.1f)]
        public void ShieldBlockPower_Lv9_10_20_30_Boundaries_ApplyQualityMultiplier(int level, float expected)
        {
            float block = ArchetypeRules.ShieldBlockPower(level, 0)
                * SoulGrowthRules.ShieldBlockMultiplierFor(3, 1.5f)
                * SoulWeaponRules.WeaponQualityDamageMultiplier(SoulWeaponRules.WeaponQualityForLevel(level));
            Assert.Equal(expected, block, 3);
        }

        [Fact]
        public void ShieldBlockPower_ParryBase_AlsoGetsQualityMultiplier_Lv30()
        {
            // 弹反底座（tier0）×1.0：Lv30 = 20+18 = 38 ×1.0 ×1.3 = 49.4
            float block = ArchetypeRules.ShieldBlockPower(30, 0)
                * SoulGrowthRules.ShieldBlockMultiplierFor(0, 1.5f)
                * SoulWeaponRules.WeaponQualityDamageMultiplier(SoulWeaponRules.WeaponQualityForLevel(30));
            Assert.Equal(49.4f, block, 3);
        }

        [Fact]
        public void W22_FoodUtility_StillExcludedFromQuality()
        {
            Assert.False(SoulWeaponRules.WeaponQualityApplies("W22", false));
            Assert.False(SoulWeaponRules.WeaponQualityApplies("W22", true));
            Assert.True(SoulWeaponRules.IsFoodUtilitySoul("W22"));
        }

        // ----------------------------------------------------------------------------------------
        // 宿主接线源码锁（tests 不进宿主工程 ⇒ 只能钉文本，行为由纯规则 + 端内验收承担）
        // ----------------------------------------------------------------------------------------

        [Fact]
        public void SourceLock_ApplySoulStats_UsesCoreRules_MultiplierAfterArchetypeBeforeVector()
        {
            string skill = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)"));

            // ① 单源：等级→品质、品质→倍率、适用范围全走 SoulWeaponRules（宿主不内联公式常数）
            Assert.Contains("SoulWeaponRules.WeaponQualityForLevel(soul.Level)", body, StringComparison.Ordinal);
            Assert.Contains("SoulWeaponRules.WeaponQualityDamageMultiplier(quality)", body, StringComparison.Ordinal);
            Assert.Contains("SoulWeaponRules.WeaponQualityApplies(soul.SoulId,", body, StringComparison.Ordinal);
            Assert.Contains("sd.m_itemType == ItemDrop.ItemData.ItemType.Shield", body, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.Level / 10", body, StringComparison.Ordinal);
            Assert.DoesNotContain("0.10f", body, StringComparison.Ordinal);
            Assert.DoesNotContain("1.1f", body, StringComparison.Ordinal);

            // ② 乘算顺序：流派系数之后、BuildWeaponDamageVector 之前（最终公式面板整体 ×1.1^(q−1)）
            int archetypeAt = body.IndexOf("ArchetypeRules.WeaponActionMultiplier(soul.SoulId, soul.SoulCategory)", StringComparison.Ordinal);
            int mulAt = body.IndexOf("SoulWeaponRules.WeaponQualityDamageMultiplier(quality)", StringComparison.Ordinal);
            int buildAt = body.IndexOf("BuildWeaponDamageVector(", StringComparison.Ordinal);
            Assert.True(archetypeAt >= 0 && mulAt > archetypeAt && buildAt > mulAt,
                "品质倍率必须在流派系数之后、BuildWeaponDamageVector 之前（archetype @" + archetypeAt + " / mul @" + mulAt + " / build @" + buildAt + "）");

            // ③ 品质写入：sd.m_maxQuality / item.m_quality 用等级对应品质；仅 W22 经 WeaponQualityApplies 得 1
            Assert.Contains("int quality = qualityApplies ? SoulWeaponRules.WeaponQualityForLevel(soul.Level) : 1;", body, StringComparison.Ordinal);
            Assert.Contains("sd.m_maxQuality = quality;", body, StringComparison.Ordinal);
            Assert.Contains("try { item.m_quality = quality; item.m_durability = 1000f; } catch { }", body, StringComparison.Ordinal);
            // ④ m_damagesPerLevel 保持清空（仅两处赋值且都为空 DamageTypes，绝无写非零）
            Assert.Equal(2, CountOf(body, "sd.m_damagesPerLevel = new HitData.DamageTypes();"));
            Assert.Equal(2, CountOf(body, "m_damagesPerLevel"));
        }

        [Fact]
        public void SourceLock_ApplySoulStats_ShieldBlockPower_GetsQualityMultiplier_AndZeroesPerLevel()
        {
            // 2026-12-20 「护甲和盾都套上」：盾分支格挡值在底座系数与真身因子之后 × 品质倍率；
            // m_blockPowerPerLevel 清零（防原版 GetBaseBlockPower(quality) 再叠 per-level）；弹反值不动。
            string skill = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)"));
            Assert.Contains("if (qualityApplies) sd.m_blockPower *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);", body, StringComparison.Ordinal);
            Assert.Contains("sd.m_blockPowerPerLevel = 0f;", body, StringComparison.Ordinal);

            int shieldBranchAt = body.IndexOf("if (sd.m_itemType == ItemDrop.ItemData.ItemType.Shield)", StringComparison.Ordinal);
            int mulAt = body.IndexOf("if (qualityApplies) sd.m_blockPower *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);", StringComparison.Ordinal);
            int trueBodyAt = body.IndexOf("* s_trueBodyWeaponFactor.BlockPowerMultiplier;", StringComparison.Ordinal);
            int perLevelZeroAt = body.IndexOf("sd.m_blockPowerPerLevel = 0f;", StringComparison.Ordinal);
            Assert.True(shieldBranchAt >= 0 && mulAt > shieldBranchAt && trueBodyAt >= 0 && mulAt > trueBodyAt,
                "盾格挡品质倍率必须在底座系数与真身因子之后（shield @" + shieldBranchAt + " / trueBody @" + trueBodyAt + " / mul @" + mulAt + "）");
            Assert.True(perLevelZeroAt > shieldBranchAt && perLevelZeroAt < body.IndexOf("else sd.m_blockPower = 0f;", StringComparison.Ordinal),
                "m_blockPowerPerLevel=0f 必须写在盾分支内（perLevelZero @" + perLevelZeroAt + "）");
            // 弹反值 m_timedBlockBonus 不乘品质倍率（新口径明文不动）
            Assert.DoesNotContain("m_timedBlockBonus *=", body, StringComparison.Ordinal);
            Assert.DoesNotContain("m_timedBlockBonus *= SoulWeaponRules", body, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_ApplySoulArmorStats_AppliesLevelQualityMultiplier()
        {
            // 2026-12-20 「护甲和盾都套上」：护甲 W11~W13 护甲值整体 × 品质倍率；
            // 品质写入 sd.m_maxQuality / item.m_quality（不再是固定 1）；m_armorPerLevel 保持 0。
            string skill = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string armor = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "public static void ApplySoulArmorStats(ItemDrop.ItemData item, SoulState soul)"));
            Assert.Contains("int quality = SoulWeaponRules.WeaponQualityForLevel(soul.Level);", armor, StringComparison.Ordinal);
            Assert.Contains("armor *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);", armor, StringComparison.Ordinal);
            Assert.Contains("sd.m_maxQuality = quality;", armor, StringComparison.Ordinal);
            Assert.Contains("try { item.m_quality = quality; item.m_durability = 1000f; } catch { }", armor, StringComparison.Ordinal);
            Assert.Contains("sd.m_armorPerLevel = 0f;", armor, StringComparison.Ordinal);
            Assert.DoesNotContain("sd.m_maxQuality = 1;", armor, StringComparison.Ordinal);
            Assert.DoesNotContain("m_quality = 1;", armor, StringComparison.Ordinal);
            Assert.DoesNotContain("soul.Level / 10", armor, StringComparison.Ordinal);
            Assert.DoesNotContain("0.10f", armor, StringComparison.Ordinal);
            Assert.DoesNotContain("1.1f", armor, StringComparison.Ordinal);
            // 先乘后写：armor *= 必须在 sd.m_armor = armor; 之前
            int mulAt = armor.IndexOf("armor *= SoulWeaponRules.WeaponQualityDamageMultiplier(quality);", StringComparison.Ordinal);
            int assignAt = armor.IndexOf("sd.m_armor = armor;", StringComparison.Ordinal);
            Assert.True(mulAt >= 0 && assignAt > mulAt,
                "品质倍率必须在写入 sd.m_armor 之前（mul @" + mulAt + " / assign @" + assignAt + "）");
        }

        [Fact]
        public void SourceLock_StatsMarkerIncludesLevel_SoLevelUpReapplies()
        {
            // 升级后 EnsureSoulGear 60 帧对账靠 dd_stats 标记变化触发重套 ApplySoulStats；
            // 标记含 Level ⇒ 升级必然触发，无需新协议/补刷。
            string skill = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string marker = SourceLockKit.ExtractMethodBody(skill, "private static string SoulGearStatsMarker(SoulState soul)");
            Assert.Contains("soul.SoulId + \":\" + soul.Level + \":\" + soul.RingsAbsorbed + \":\" + SoulModels.EffectiveTier(soul)", marker, StringComparison.Ordinal);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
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
