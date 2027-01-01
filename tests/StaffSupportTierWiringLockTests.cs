using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // Q7（2026-12-31 尘拍板：彻底止血）：W10 辅助档（霜球/唤灵）排除「魂骨元素定值追加」——宿主接线源码锁
    //   纯规则行为（IsStaffSupportTier / 辅助档零伤害）由 SoulWeaponRulesTests 负责；本文件只管宿主接线。
    // ============================================================================================
    public sealed class StaffSupportTierWiringLockTests
    {
        [Fact]
        public void SourceLock_Gate_Present_WithSingleSourcePredicate_AndZeroTotalCondition()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("SoulWeaponRules.IsStaffSupportTier(soulAtk.SoulId, SoulModels.EffectiveTier(soulAtk))", combat, StringComparison.Ordinal);
            Assert.Contains("&& hit.m_damage.GetTotalDamage() <= 0f;", combat, StringComparison.Ordinal);
            Assert.Contains("if (!skipBoneFlatForSupportStaff)", combat, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_Gate_ComputedBeforeBoneBlocks_AndCountsUnique()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            int gateAt = combat.IndexOf("SoulWeaponRules.IsStaffSupportTier(soulAtk.SoulId", StringComparison.Ordinal);
            int fireAt = combat.IndexOf("soulAtk.BoneFireFlat > 0f", StringComparison.Ordinal);
            int frostAt = combat.IndexOf("if (soulAtk.BoneFrostFlat > 0f)", StringComparison.Ordinal);
            int lightAt = combat.IndexOf("if (soulAtk.BoneLightningFlat > 0f)", StringComparison.Ordinal);
            int poisonAt = combat.IndexOf("if (soulAtk.BonePoisonFlat > 0f)", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && fireAt > gateAt && frostAt > gateAt && lightAt > gateAt && poisonAt > gateAt,
                "门必须先算再判，且包住四段 Bone*Flat（gate @" + gateAt + " fire @" + fireAt + " frost @" + frostAt + " light @" + lightAt + " poison @" + poisonAt + "）");
            Assert.Equal(1, CountOf(combat, "SoulWeaponRules.IsStaffSupportTier("));
            Assert.Equal(1, CountOf(combat, "if (soulAtk.BoneFireFlat > 0f)"));
            Assert.Equal(1, CountOf(combat, "if (soulAtk.BoneFrostFlat > 0f)"));
            Assert.Equal(1, CountOf(combat, "if (soulAtk.BoneLightningFlat > 0f)"));
            Assert.Equal(1, CountOf(combat, "if (soulAtk.BonePoisonFlat > 0f)"));
            int skipAt = combat.IndexOf("bool skipBoneFlatForSupportStaff =", StringComparison.Ordinal);
            int wrapAt = combat.IndexOf("if (!skipBoneFlatForSupportStaff)", StringComparison.Ordinal);
            Assert.True(skipAt > 0 && wrapAt > skipAt && fireAt > wrapAt, "包裹 if 必须在门变量定义之后、四段 Bone*Flat 之前");
        }

        [Fact]
        public void SourceLock_NegativeLocks_NoLiterals_NoWipe_NoNewCatch()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            // 不得另写 W10 / 档位字面量判据（必须走单源 IsStaffSupportTier）
            Assert.DoesNotContain("\"W10\"", combat, StringComparison.Ordinal);
            // 不得清空整笔伤害（只允许把四段魂骨定值包在 if 里）：Q7 包裹块内不得出现 hit.m_damage 整笔赋值 / 通用分量写入
            string wrapped = SourceLockKit.ExtractBracedBlockAfter(combat, "if (!skipBoneFlatForSupportStaff)", "Q7 门包裹块");
            Assert.DoesNotContain("hit.m_damage =", wrapped, StringComparison.Ordinal);
            Assert.DoesNotContain("hit.m_damage.m_damage", wrapped, StringComparison.Ordinal);
            Assert.DoesNotContain("default(HitData.DamageTypes)", combat, StringComparison.Ordinal);
            // 不得新增 catch（Gate b 棘轮）：以施工时实数 13 钉住
            Assert.Equal(13, CountOf(combat, "catch (Exception"));
        }

        [Fact]
        public void SourceLock_ElementConvertBoneLocks_StillIntact()
        {
            // Q7 加门只能包一层 if、不得改四段 Bone*Flat 的 8 条 *= / += 语句（ElementConvertRulesTests 8 条字面锁）
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("hit.m_damage.m_fire *= 1f + Mathf.Min(2f, soulAtk.BoneFireFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_fire += soulAtk.BoneFireFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_frost *= 1f + Mathf.Min(2f, soulAtk.BoneFrostFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_frost += soulAtk.BoneFrostFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_lightning *= 1f + Mathf.Min(2f, soulAtk.BoneLightningFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_lightning += soulAtk.BoneLightningFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_poison *= 1f + Mathf.Min(2f, soulAtk.BonePoisonFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_poison += soulAtk.BonePoisonFlat;", combat, StringComparison.Ordinal);
            // 顺序锁：元素转换 → Q7 门 → 魂骨定值（与 ElementConvertRulesTests 的 convertAt < boneFireAt 同口径）
            int convertAt = combat.IndexOf("ApplyElementConversion(hit", StringComparison.Ordinal);
            int gateAt = combat.IndexOf("SoulWeaponRules.IsStaffSupportTier(soulAtk.SoulId", StringComparison.Ordinal);
            int fireAt = combat.IndexOf("soulAtk.BoneFireFlat > 0f", StringComparison.Ordinal);
            Assert.True(convertAt > 0 && gateAt > convertAt && fireAt > gateAt,
                "顺序必须是 转换 → Q7 门 → 魂骨定值（convert @" + convertAt + " gate @" + gateAt + " fire @" + fireAt + "）");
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
