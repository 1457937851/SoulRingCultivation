using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // Bug 02（2026-12-31）：W10 法杖多弹片/多弹齐射按「一次出弹事件」实际弹片总数均分
    //   · Core 纯规则：档位弹片表 {1,1,12,12,1,1,1}、VolleyFragmentCount、DivisionFactor；
    //   · 源码锁：新补丁类（Attack.ModifyDamage Prefix）挂点/单源门/零 try-catch/负锁（不写 prefab 字段、不新增 RPC）、
    //     新 Core 文件零 Unity 零 catch、PatchStaffSpirit 既有锁面不被连带破坏、SkillSystem Q2 注释已改写。
    // ============================================================================================
    public sealed class StaffMultiFragmentRulesTests
    {
        [Fact]
        public void FragmentsPerCastTable_MatchesVanillaPrefabs()
        {
            int[] expected = { 1, 1, 12, 12, 1, 1, 1 };
            for (int tier = 0; tier < expected.Length; tier++)
                Assert.Equal(expected[tier], StaffMultiFragmentRules.FragmentsPerCastFor(tier));

            Assert.True(StaffMultiFragmentRules.IsMultiFragmentTier("W10", 2));   // 雷电 12 弹
            Assert.True(StaffMultiFragmentRules.IsMultiFragmentTier("W10", 3));   // 集束 12 碎片
            foreach (int tier in new[] { 0, 1, 4, 5, 6 })
                Assert.False(StaffMultiFragmentRules.IsMultiFragmentTier("W10", tier));
            Assert.False(StaffMultiFragmentRules.IsMultiFragmentTier("W01", 2));
            Assert.False(StaffMultiFragmentRules.IsMultiFragmentTier("W07", 3));
            Assert.False(StaffMultiFragmentRules.IsMultiFragmentTier(null, 2));

            // 越界夹紧（绝不越界抛）：-5 → 档 0 = 1；99 → 档 6 = 1
            Assert.Equal(1, StaffMultiFragmentRules.FragmentsPerCastFor(-5));
            Assert.Equal(1, StaffMultiFragmentRules.FragmentsPerCastFor(99));

            // 交叉锁：表长与 W10 档位表长度一致（防将来扩档不同步）
            Assert.Equal(StaffMultiFragmentRules.TierCount, SoulWeaponTiers.WeaponFor("W10").Length);
        }

        [Fact]
        public void VolleyFragmentCount_CoversLightningClusterbombTruebody()
        {
            // 档 2 雷电：Attack.m_projectiles=12（母弹无 Projectile 也能算）
            Assert.Equal(12, StaffMultiFragmentRules.VolleyFragmentCount(12, 1, false, false));
            // 档 3 集束：母弹 m_spawnCount=12 / m_projectilesInheritHitData=1 / m_divideDamageBetweenProjectiles=0
            Assert.Equal(12, StaffMultiFragmentRules.VolleyFragmentCount(1, 12, true, false));
            // 原版 divide 开着 ⇒ 不重复均分（我们绝不翻 prefab 字段；这里只是纯规则兜底）
            Assert.Equal(1, StaffMultiFragmentRules.VolleyFragmentCount(1, 12, true, true));
            // 单弹档：火球 / 冰锥 / 雷血
            Assert.Equal(1, StaffMultiFragmentRules.VolleyFragmentCount(1, 1, false, false));
            // 非法/非正参数夹到 1，绝不返回 <= 0
            Assert.Equal(1, StaffMultiFragmentRules.VolleyFragmentCount(0, 0, false, false));
            Assert.Equal(1, StaffMultiFragmentRules.VolleyFragmentCount(-5, -5, true, false));
            // 不继承 hitData 的母弹不乘 spawnCount
            Assert.Equal(1, StaffMultiFragmentRules.VolleyFragmentCount(1, 12, false, false));
            // 真身期弹数 +1 并入均分（Q2 尘拍板）
            Assert.Equal(13, StaffMultiFragmentRules.VolleyFragmentCount(13, 1, false, false)); // 雷电 12+1
            Assert.Equal(24, StaffMultiFragmentRules.VolleyFragmentCount(2, 12, true, false));  // 集束 2 母弹 × 12
            Assert.Equal(2, StaffMultiFragmentRules.VolleyFragmentCount(2, 1, false, false));   // 单弹档 +1
        }

        [Fact]
        public void DivisionFactor_IsReciprocal_AndNeutralAtOne()
        {
            Assert.Equal(1f / 12f, StaffMultiFragmentRules.DivisionFactor(12));
            Assert.Equal(1f, StaffMultiFragmentRules.DivisionFactor(1));
            Assert.Equal(1f, StaffMultiFragmentRules.DivisionFactor(0));
            Assert.Equal(1f, StaffMultiFragmentRules.DivisionFactor(-3));
            Assert.Equal(1f, 12 * StaffMultiFragmentRules.DivisionFactor(12), 5);
            Assert.Equal(1f, 13 * StaffMultiFragmentRules.DivisionFactor(13), 5);
        }

        [Fact]
        public void SourceLock_CoreRulesFile_IsPureZeroUnity_AndZeroCatch_AndNoPrefabWrite()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "StaffMultiFragmentRules.cs"));
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
            Assert.DoesNotContain("m_divideDamageBetweenProjectiles =", core, StringComparison.Ordinal);
            Assert.Contains("FragmentsPerCast = { 1, 1, 12, 12, 1, 1, 1 }", core, StringComparison.Ordinal);
            Assert.Contains("public static int VolleyFragmentCount(int attackProjectiles, int projectileSpawnCount,", core, StringComparison.Ordinal);
            Assert.Contains("public static float DivisionFactor(int volleyFragmentCount)", core, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_PatchFile_HooksModifyDamage_AndUsesSingleSourceGate()
        {
            string patch = SourceLockKit.StripComments(ReadSource("src", "StaffMultiFragmentPatch.cs"));
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(Attack), \"ModifyDamage\")]", patch, StringComparison.Ordinal);
            Assert.Contains("public static class PatchStaffMultiFragment", patch, StringComparison.Ordinal);
            Assert.Contains("WeaponSpiritCostRules.ShouldChargeStaffBurst(soul.SoulId, soul.IsAwakened, soul.SoulCategory, soulbound)", patch, StringComparison.Ordinal);
            Assert.Contains("StaffMultiFragmentRules.VolleyFragmentCount(__instance.m_projectiles, spawnCount, inherit, divide)", patch, StringComparison.Ordinal);
            Assert.Contains("hitData.m_damage.Modify(StaffMultiFragmentRules.DivisionFactor(volley));", patch, StringComparison.Ordinal);
            Assert.Contains("HarmonyLib.AccessTools.Field(typeof(Attack), \"m_weapon\")", patch, StringComparison.Ordinal);
            // 只对投射物攻击（近战/范围无 m_attackProjectile ⇒ 早退）
            Assert.Contains("if (__instance.m_attackProjectile == null) return;", patch, StringComparison.Ordinal);
            // 零 try / 零 catch（Gate b 棘轮）
            Assert.DoesNotContain("try", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
            // 负锁：绝不写 prefab 字段（m_divideDamageBetweenProjectiles 不许赋值）/ 不新增 RPC
            Assert.DoesNotContain("m_divideDamageBetweenProjectiles =", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("InvokeRoutedRPC", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("Register<", patch, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_PatchStaffSpirit_StillClean_AndSkillSystemQ2CommentRewritten()
        {
            // 既有锁复查：PatchStaffSpirit 类体仍无 m_projectiles / m_attackProjectile / ItemType（新补丁另起文件规避）
            string skill = ReadSource("src", "SkillSystem.cs");
            string staffBlock = SourceLockKit.StripComments(
                SourceLockKit.ExtractBracedBlockAfter(skill, "public static class PatchStaffSpirit", "类块 PatchStaffSpirit"));
            Assert.DoesNotContain("m_projectiles", staffBlock, StringComparison.Ordinal);
            Assert.DoesNotContain("m_attackProjectile", staffBlock, StringComparison.Ordinal);
            Assert.DoesNotContain("ItemType", staffBlock, StringComparison.Ordinal);

            // Q2（2026-12-31 尘拍板）：真身期弹数 +1 并入均分 ⇒ 旧注释「每发全额伤害」不得回潮；弹数赋值行不动
            Assert.DoesNotContain("每发全额伤害", skill, StringComparison.Ordinal);
            Assert.Contains("一次出弹事件总伤不变", skill, StringComparison.Ordinal);
            Assert.Contains("sd.m_attack.m_projectiles = src.m_attack.m_projectiles + s_trueBodyWeaponFactor.ProjectilesExtra;",
                skill, StringComparison.Ordinal);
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
