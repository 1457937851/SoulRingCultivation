using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // F2（换档位静默丢手持 · 产品侧方案 A）源码锁：Unity 侧行为只能靠源码锚 + 端内验证，见 build-report-f2。
    // 锁三件事：①换预制体前用四槽引用判 wasHeld 且早于装新/删旧；②装新条件=equip||wasHeld 且先装新再删旧；
    // ③负锁：同预制体刷新数值分支、U 召唤/刷新器/死亡分支调用点、W22 守卫一字未动。
    public sealed class SoulWeaponSwapLockTests
    {
        private const string RefreshSoulWeaponSig =
            "public static void RefreshSoulWeapon(SoulState soul, Player player, bool force, bool equip, bool silent = false)";

        [Fact]
        public void RefreshSoulWeapon_DetectsWasHeld_FromAllFourHandSlots()
        {
            string body = Body();
            Assert.Contains("wasHeld = SoulWeaponSwapRules.IsOldItemHeld(", body);
            Assert.Contains("PatchSoulAttackGate.GetRightItem(player) == old", body);
            Assert.Contains("PatchSoulAttackGate.GetLeftItem(player) == old", body);
            Assert.Contains("s_hiddenRightItemField != null && ReferenceEquals(s_hiddenRightItemField.GetValue(player), old)", body);
            Assert.Contains("s_hiddenLeftItemField != null && ReferenceEquals(s_hiddenLeftItemField.GetValue(player), old)", body);
        }

        [Fact]
        public void RefreshSoulWeapon_WasHeldComputed_BeforeEquipNew_AndBeforeRemoveOld()
        {
            string body = Body();
            int iWas = body.IndexOf("wasHeld = SoulWeaponSwapRules.IsOldItemHeld(", StringComparison.Ordinal);
            int iEquip = body.IndexOf("bool held = EquipSoulItem(player, item, true);", StringComparison.Ordinal);
            int iRemove = body.IndexOf("inv.RemoveItem(old, old.m_stack);", StringComparison.Ordinal);
            Assert.True(iWas >= 0, "找不到 wasHeld 计算");
            Assert.True(iEquip > iWas, "wasHeld 必须在 EquipSoulItem 之前计算（装新时旧件会被从手槽摘掉）");
            Assert.True(iRemove > iEquip, "必须先装新件再删旧件");
        }

        [Fact]
        public void RefreshSoulWeapon_EquipCondition_IsEquipOrWasHeld_AndKeepsW22Guard()
        {
            string body = Body();
            Assert.Contains("if (SoulWeaponSwapRules.ShouldEquipReplacement(equip, wasHeld))", body);
            Assert.DoesNotContain("if (equip)", body);
            Assert.Contains("if (soul.SoulId == \"W22\") equip = false;", body);
            Assert.Contains("bool held = EquipSoulItem(player, item, true);", body);
        }

        [Fact]
        public void RefreshSoulWeapon_OldRemoval_UnequipsWhenEquippedOrHeld()
        {
            string body = Body();
            Assert.Contains("if (SoulWeaponSwapRules.ShouldUnequipOldBeforeRemove(old.m_equipped, wasHeld)) player.UnequipItem(old, true);", body);
            int iUnequip = body.IndexOf("ShouldUnequipOldBeforeRemove(old.m_equipped, wasHeld)", StringComparison.Ordinal);
            int iRemove = body.IndexOf("inv.RemoveItem(old, old.m_stack);", StringComparison.Ordinal);
            Assert.True(iUnequip >= 0 && iRemove > iUnequip, "旧件必须先 UnequipItem（清手槽/隐藏槽引用）再 RemoveItem");
        }

        [Fact]
        public void Negative_SamePrefabRefreshBranchUntouched_AndCallSitesUnchanged()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            // 从 RefreshSoulWeapon 方法体内取早退分支（RefreshSoulArmor 里也有同形 if，必须限定在武器方法内）
            string early = SourceLockKit.ExtractBracedBlockAfter(Body(), "if (!force && oldPrefab == want)", "同预制体早退分支");
            Assert.Contains("ApplySoulStats(old, soul);", early);
            Assert.Contains("old.m_customData[\"dd_stats\"] = SoulGearStatsMarker(soul);", early);
            Assert.Contains("return;", early);
            Assert.DoesNotContain("EquipSoulItem", early);
            Assert.DoesNotContain("AddSoulItem", early);
            Assert.DoesNotContain("wasHeld", early);

            string activate = SourceLockKit.ExtractMethodBody(skill, "public static void ActivateSoulWeapon(SoulState soul, Player player)");
            Assert.Contains("RefreshSoulWeapon(soul, player, true, true);", activate);
            string vitals = SourceLockKit.ExtractMethodBody(skill, "public static bool RefreshArchetypeVitals(SoulState soul, Player player, SoulGrowthConfig config)");
            Assert.Contains("RefreshSoulWeapon(soul, player, false, false);", vitals);
            string tick = SourceLockKit.ExtractMethodBody(skill, "public static void TickTrueBody(SoulState soul, Player player)");
            Assert.Contains("RefreshSoulWeapon(soul, player, false, false);", tick);
        }

        private static string Body()
        {
            string skill = StripComments(ReadSource("src", "SkillSystem.cs"));
            return SourceLockKit.ExtractMethodBody(skill, RefreshSoulWeaponSig);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
