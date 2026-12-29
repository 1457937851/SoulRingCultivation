using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-3 ④：**换魂链域活性清场**（A-new-3 / 六审 B-4）+ **库重载 / 退世界 bare-clear**（C 级七审②）。
    ///
    /// 为什么需要这一片：v3 靠 TickToggles 的 SoulId 比对清场；v4 真 toggle 恒空 ⇒ 那条链已灭。
    /// 18 条 duration=0 无限域 + W16 工坊 + W13 平台换魂后若不显式清，会永久存活（admin 可达）。
    ///
    /// 锁面：
    ///   L1 清场顺序：先按域账本逐技 RecallOwnedBy，再清剩余条目，最后 ClearOwner（B-4 拍死）；
    ///   L2 四个宿主调用点（dd_setsoul / dd_clearsoul / 洗练 / AdminPanel）全部接线；
    ///   L3 三处清场链（定义库空 / 异常回落 / 退世界）都 bare-clear 域账本，且都是「先留退因再清表」；
    ///   L4 工坊账本 ClearOwner 的产品调用点不再为零（C 级七审④）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SoulChangeZoneCleanupLockTests : IDisposable
    {
        public void Dispose()
        {
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
            SkillZoneActivityRuntime.ClearAll();
            CraftWorkshopLedger.ClearAll();
        }

        // ============================================================================================
        // L1：清场顺序（B-4 命门）
        // ============================================================================================

        [Fact]
        public void Lock01_SoulChangeOrdersRecallBeforeLedgerClear()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "internal static void ClearSkillOwnedStateForSoulChange");

            int recall = body.IndexOf("DdPersistentZone.RecallOwnedBy(player, snap.SkillId);", StringComparison.Ordinal);
            int exit = body.IndexOf("SkillZoneActivityRuntime.Exit(ownerId, snap.SkillId, 0);", StringComparison.Ordinal);
            int cleanup = body.IndexOf("CleanupSkillOwnedState(player, soul, snap.SkillId);", StringComparison.Ordinal);
            int clearOwner = body.IndexOf("CraftWorkshopLedger.ClearOwner(ownerId);", StringComparison.Ordinal);
            int exitOwner = body.IndexOf("SkillZoneActivityRuntime.ExitOwner(ownerId);", StringComparison.Ordinal);

            Assert.True(recall > 0, "必须先按域账本逐技 RecallOwnedBy（触发域结束清理）");
            Assert.True(exit > recall, "清剩余条目必须在拆域之后（否则 OnDestroy 的 Exit 返 false ⇒ 清理被跳过）");
            Assert.True(cleanup > recall, "逐技清理链必须在拆域之后");
            Assert.True(clearOwner > exit, "工坊账本全清在条目清之后");
            Assert.True(exitOwner > clearOwner, "域账本 ExitOwner 收尾");
        }

        [Fact]
        public void Lock02_SoulChangeClearsBothLedgersAndCraftLedger()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "internal static void ClearSkillOwnedStateForSoulChange");
            Assert.Contains("SkillZoneActivityRuntime.SnapshotActive(ownerId, s_hookZoneScratch, now)", body, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.SoulChanged", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.CountForOwner(ownerId) > 0", body, StringComparison.Ordinal);  // 无条目 ⇒ 早退
        }

        // ============================================================================================
        // L2：四个宿主调用点
        // ============================================================================================

        [Fact]
        public void Lock03_FourHostSitesCallSoulChangeCleanup()
        {
            int console = Count(Read("src/ConsoleCommands.cs"), "SkillSystem.ClearSkillOwnedStateForSoulChange(");
            int reroll = Count(Read("src/DouluoDalu.cs"), "SkillSystem.ClearSkillOwnedStateForSoulChange(");
            int admin = Count(Read("src/AdminOps.cs"), "SkillSystem.ClearSkillOwnedStateForSoulChange(");
            Assert.Equal(2, console);   // dd_setsoul + dd_clearsoul
            Assert.Equal(1, reroll);    // 洗练（Reroll）
            Assert.Equal(1, admin);     // AdminPanel 换魂
            Assert.Equal(4, console + reroll + admin);
        }

        [Fact]
        public void Lock04_SitesCallInsideClearSlotRebindsStep()
        {
            // 必须挂在 ClearSlotRebindsHandler 里（改 SoulId 之前的清场步），而不是 Save/Compensate
            string src = Read("src/ConsoleCommands.cs");
            int at = src.IndexOf("SkillSystem.ClearSkillOwnedStateForSoulChange(", StringComparison.Ordinal);
            Assert.True(at > 0);
            int step = src.LastIndexOf("ClearSlotRebindsHandler = () =>", at, StringComparison.Ordinal);
            int nextHandler = src.IndexOf("ApplySoulIdentityHandler = () =>", at, StringComparison.Ordinal);
            Assert.True(step > 0, "调用必须落在 ClearSlotRebindsHandler 内");
            Assert.True(nextHandler > at, "调用必须早于 ApplySoulIdentityHandler（先清场再改 SoulId）");
        }

        // ============================================================================================
        // L3：三处清场链 bare-clear（C 级七审② 平价口径）
        // ============================================================================================

        [Fact]
        public void Lock05_ThreeClearChainsBareClearZoneLedger()
        {
            string src = Read("src/SkillSystem.cs");
            Assert.Equal(3, Count(src, "SkillZoneActivityRuntime.ClearAll();"));
            Assert.Equal(3, Count(src, "SkillZoneActivityRuntime.NoteAllActiveExits("));
            // 每处 ClearAll 前一行必须先是 NoteAllActiveExits（探针 lastExit 数据源）
            int at = 0;
            int clears = 0;
            while ((at = src.IndexOf("SkillZoneActivityRuntime.ClearAll();", at, StringComparison.Ordinal)) >= 0)
            {
                string window = src.Substring(Math.Max(0, at - 400), 400);
                Assert.Contains("SkillZoneActivityRuntime.NoteAllActiveExits(", window, StringComparison.Ordinal);
                clears++;
                at++;
            }
            Assert.Equal(3, clears);
        }

        // ============================================================================================
        // L4：工坊账本 ClearOwner 产品调用点
        // ============================================================================================

        [Fact]
        public void Lock06_CraftLedgerClearOwnerHasProductCallSite()
        {
            int calls = 0;
            calls += Count(Read("src/SkillSystem.cs"), "CraftWorkshopLedger.ClearOwner(");
            Assert.True(calls >= 1, "换魂链必须接 CraftWorkshopLedger.ClearOwner（C 级七审④：产品零调用点须接）");
        }

        // ============================================================================================
        // 行为：清场后两个账本都空、门面假
        // ============================================================================================

        [Fact]
        public void Behavior_AfterExitOwnerFacadeIsInactive()
        {
            const int owner = 555;
            Assert.True(SkillZoneActivityRuntime.Enter(owner, "ZONE_A", 1, "W16", 100f, SkillZoneActivitySource.Zone, 1));
            Assert.True(SkillZoneActivityRuntime.Enter(owner, "HOOK_B", 2, "W13", 100f, SkillZoneActivitySource.Hook));
            Assert.True(SkillToggleRuntime.IsActive(owner, "ZONE_A"));
            Assert.True(SkillToggleRuntime.IsActive(owner, "HOOK_B"));

            Assert.Equal(2, SkillZoneActivityRuntime.ExitOwner(owner));
            Assert.False(SkillToggleRuntime.IsActive(owner, "ZONE_A"));
            Assert.False(SkillToggleRuntime.IsActive(owner, "HOOK_B"));
            Assert.Equal(0, SkillToggleRuntime.Count);
        }

        private static int Count(string text, string needle)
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

        private static string Read(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "源码文件缺失：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
