using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // S9b（B08/B09 第二阶段，2026-12-17 尘 07:2x 拍板）· 工具档位成长 **源码锁**
    //
    // 离线跑不了 Unity ⇒ 用真实文本子串钉住接线与边界：
    //   ① Core 单源 ToolTierProgressRules 的显式表/注释/武魂归属（W02/W20 斧列、W15 镐列、其它不写）；
    //   ② 宿主只读原版 ZoneSystem 全局键（8 个指定键 + 判空），不碰 m_uniques/m_trophies、不新增 RPC；
    //   ③ 只有工具武魂写 m_toolTier，且写在 CloneByFields 副本上（不污染原版 prefab）；
    //   ④ dd_stats 标记纳入工具档位 ⇒ 既有 60 帧 EnsureSoulGear 对账会在 Boss 击杀后约 1 秒内自动重刷；
    //   ⑤ SoulModels.EffectiveTier（觉醒随机档位）不删：仍决定武器外观 prefab 与伤害档位。
    // ============================================================================================
    public sealed class ToolTierWiringLockTests
    {
        /// <summary>锁①：Core 单源有显式两列表与裁定注释，只有 W02/W20/W15 吃表（W16/W17 与其它武魂不吃）。</summary>
        [Fact]
        public void SourceLock01_CoreExplicitTables_AndOnlyToolSouls()
        {
            string raw = ReadSource("src", "Core", "ToolTierProgressRules.cs");
            Assert.Contains("AxeTiersByProgress = { 0, 1, 2, 3, 3, 4, 4, 6, 6 };", raw, StringComparison.Ordinal);
            Assert.Contains("PickaxeTiersByProgress = { 0, 0, 1, 2, 2, 3, 3, 3, 3 };", raw, StringComparison.Ordinal);
            Assert.Contains("defeated_frozenking_p3", raw, StringComparison.Ordinal);
            // 注释必须留存「监工裁定 / 可推翻」的可追溯口径
            Assert.Contains("监工裁定", raw, StringComparison.Ordinal);
            Assert.Contains("可推翻", raw, StringComparison.Ordinal);

            string code = SourceLockKit.StripComments(raw);
            Assert.Contains("soulId == \"W02\" || soulId == \"W20\"", code, StringComparison.Ordinal);
            Assert.Contains("soulId == \"W15\"", code, StringComparison.Ordinal);
            Assert.DoesNotContain("W16", code, StringComparison.Ordinal);
            Assert.DoesNotContain("W17", code, StringComparison.Ordinal);
        }

        /// <summary>锁②：宿主只读原版 8 个全局键 + 判空；不读玩家私有存档键；不新增 RPC。</summary>
        [Fact]
        public void SourceLock02_HostReadsOriginalGlobalKeys_WithNullGuard_NoRpc()
        {
            string skill = ReadSource("src", "SkillSystem.cs");
            string body = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "private static int DefeatedWorldBossCount()"));

            Assert.Contains("var zs = ZoneSystem.instance;", body, StringComparison.Ordinal);
            Assert.Contains("if (zs == null) return 0;", body, StringComparison.Ordinal);
            Assert.Equal(8, CountOf(body, "zs.GetGlobalKey("));
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_eikthyr)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_gdking)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_bonemass)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_dragon)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_goblinking)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_queen)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(GlobalKeys.defeated_fader)", body, StringComparison.Ordinal);
            Assert.Contains("zs.GetGlobalKey(ToolTierProgressRules.DefeatedFrozenKingP3Key)", body, StringComparison.Ordinal);
            // 不得改用 D14 明确不可靠的玩家私有口径
            Assert.DoesNotContain("m_uniques", body, StringComparison.Ordinal);
            Assert.DoesNotContain("m_trophies", body, StringComparison.Ordinal);
            Assert.DoesNotContain("m_addUniqueKeyQueue", body, StringComparison.Ordinal);
            // 不得新增 RPC
            Assert.DoesNotContain("ZRoutedRpc", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Register", body, StringComparison.Ordinal);

            string helper = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "private static void ApplyToolTierForProgress(ItemDrop.ItemData.SharedData sd, string soulId)"));
            Assert.DoesNotContain("ZRoutedRpc", helper, StringComparison.Ordinal);
            Assert.DoesNotContain("Register", helper, StringComparison.Ordinal);

            // 全仓 RPC 注册数终值 29（按预留口子同步：终值来自 admin 链 A06-b 新增 DdAdminRemoteOp，
            // 尘拍板服主远程管理阶段2；S9b 本单自身零新增——上方宿主/helper 无 Register 负锁原样保留）
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            // 按预留口子同步（2026-12-19）：33→34 —— 新增 DdDamageNumberTint（伤害数字分色·多人全端同步，1.2.1 发布链统一 bump）。
            // 按预留口子同步（2026-12-20）：34→37 —— 新增 DdSlowEnemy / DdStunEnemy / DdStaggerEnemy（联机同步修复批 G-5/G-1，换包边界）。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38。
            // forge-audit §4.3：新增 DdSkillRegistryAudit（1 条 ZPackage RPC），注册数 38 → 39。
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
        }

        /// <summary>锁③：只有工具武魂写 m_toolTier（单源判定），且写在 CloneByFields 副本 sd 上。</summary>
        [Fact]
        public void SourceLock03_OnlyToolSoulsWriteToolTier_OnClone()
        {
            string skill = ReadSource("src", "SkillSystem.cs");
            string stripped = SourceLockKit.StripComments(skill);
            Assert.Equal(1, CountOf(stripped, "m_toolTier"));
            Assert.DoesNotContain("src.m_toolTier", stripped, StringComparison.Ordinal);

            string helper = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "private static void ApplyToolTierForProgress(ItemDrop.ItemData.SharedData sd, string soulId)"));
            Assert.Contains("if (!ToolTierProgressRules.TryGetToolTier(soulId, DefeatedWorldBossCount(), out tier)) return;", helper, StringComparison.Ordinal);
            Assert.Contains("sd.m_toolTier = tier;", helper, StringComparison.Ordinal);
        }

        /// <summary>锁④：dd_stats 标记纳入工具档位 ⇒ Boss 击杀/进房键同步后由既有 60 帧 EnsureSoulGear 自动重刷。</summary>
        [Fact]
        public void SourceLock04_SoulGearMarkerCarriesToolTier_AndSixtyFrameReconcilerExists()
        {
            string skill = ReadSource("src", "SkillSystem.cs");
            string marker = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "private static string SoulGearStatsMarker(SoulState soul)"));
            Assert.Contains("soul.SoulId + \":\" + soul.Level + \":\" + soul.RingsAbsorbed + \":\" + SoulModels.EffectiveTier(soul)", marker, StringComparison.Ordinal);
            Assert.Contains("ToolTierProgressRules.TryGetToolTier(soul.SoulId, DefeatedWorldBossCount(), out toolTier)", marker, StringComparison.Ordinal);
            Assert.Contains("return marker + \":T\" + toolTier;", marker, StringComparison.Ordinal);
            Assert.Contains("return marker;", marker, StringComparison.Ordinal);

            string ensure = SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(
                skill, "public static void EnsureSoulGear(Player player, SoulState soul)"));
            Assert.Contains("string marker = SoulGearStatsMarker(soul);", ensure, StringComparison.Ordinal);
            Assert.Contains("it.m_customData[\"dd_stats\"] == marker", ensure, StringComparison.Ordinal);

            // 既有 60 帧对账承载（不改 DouluoDalu.cs 也能让击杀 Boss 后约 1 秒内生效）
            string host = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("if (Time.frameCount % 60 == 0)", host, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.EnsureSoulGear(player, soul);", host, StringComparison.Ordinal);
        }

        /// <summary>锁⑤：SoulModels.EffectiveTier（觉醒随机档位）不删；外观 prefab 仍由它决定（与工具能力解耦）。</summary>
        [Fact]
        public void SourceLock05_EffectiveTierPreserved_VisualPrefabStillAwakenedTier()
        {
            // 两份：宿主侧 SoulState 重载（src/SoulModels.cs）与 Core 纯函数（src/Core/SoulModels.cs）都保留
            string hostModels = SourceLockKit.StripComments(ReadSource("src", "SoulModels.cs"));
            Assert.Contains("public static int EffectiveTier(SoulState soul)", hostModels, StringComparison.Ordinal);
            string coreModels = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulModels.cs"));
            Assert.Contains("public static int EffectiveTier(string soulId, int modelTier)", coreModels, StringComparison.Ordinal);

            string skill = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string tierPrefab = SourceLockKit.ExtractMethodBody(skill, "public static string TierPrefab(SoulState soul)");
            Assert.Contains("SoulWeaponTiers.WeaponPrefabAt(soul.SoulId, SoulModels.EffectiveTier(soul))", tierPrefab, StringComparison.Ordinal);
            Assert.DoesNotContain("ToolTierProgressRules", tierPrefab, StringComparison.Ordinal);

            string apply = SourceLockKit.ExtractMethodBody(skill, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)");
            Assert.Contains("int tierIndex = SoulModels.EffectiveTier(soul);", apply, StringComparison.Ordinal);
        }

        // ============================================================================================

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
