using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-3 ⑤：**变异靶锁**（四个靶面各自的「一删就红」守卫）。
    ///
    /// 为什么单开一份：前面三份锁按功能面组织（喂入 / 结束 / 换魂），本文件按**变异靶**组织，
    /// 保证每个靶都有「指向那行本身」的断言（不是文件夹里出现过某字就放行）：
    ///   M1 双源门面去掉域源 ⇒ 域开着的技 IsActive 变假（9 被动全瞎 + 钩子自毁）；
    ///   M2 执法点不过滤 ⇒ 域条目进 TickToggles 被 DefinitionGone 秒杀（刚开就死）；
    ///   M3 SoulId 安全网去掉比对 ⇒ dd_awaken 等第 5 路径换魂后域残留；
    ///   M4 小 ticker 去掉扣租 ⇒ 9 条钩子行白嫖（drain 不扣）/ 不到期。
    ///
    /// 集合：账本是进程级静态表 ⇒ StaticRuntimeState。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ZoneActivityMutationTargetLocks : IDisposable
    {
        public void Dispose()
        {
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
            SkillZoneActivityRuntime.ClearAll();
        }

        /// <summary>M1：IsActive 的第二源那一行本身（删掉它 ⇒ 本行断言先红，行为测试随后红）。</summary>
        [Fact]
        public void M1_FacadeIsActiveConsultsZoneLedger()
        {
            string src = Read("src/Core/SkillToggleRuntime.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "public static bool IsActive(int ownerId, string skillId)");
            Assert.Contains("return SkillZoneActivityRuntime.IsActive(ownerId, skillId);", body, StringComparison.Ordinal);

            // 行为面：域源开着 ⇒ 门面真；域源退掉 ⇒ 门面假
            Assert.True(SkillZoneActivityRuntime.Enter(1, "Z", 1, "W16", 10f, SkillZoneActivitySource.Zone, 9));
            Assert.True(SkillToggleRuntime.IsActive(1, "Z"));
            Assert.True(SkillZoneActivityRuntime.Exit(1, "Z", 9));
            Assert.False(SkillToggleRuntime.IsActive(1, "Z"));
        }

        /// <summary>M1b：Count / SnapshotActive 也必须是双源（3 个读 Count/Snapshot 的被动消费点靠它）。</summary>
        [Fact]
        public void M1b_FacadeCountAndSnapshotMergeZone()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(2, "Z", 4, "W16", 10f, SkillZoneActivitySource.Zone, 9));
            Assert.Equal(1, SkillToggleRuntime.Count);
            Assert.Equal(0, SkillToggleRuntime.CountTogglesOnly);

            var buf = new List<SkillToggleSnapshot>();
            Assert.Equal(1, SkillToggleRuntime.SnapshotActive(2, buf, 11f));
            Assert.Equal(4, buf[0].Order);            // B-3：Order 必带
            Assert.Equal(0, buf[0].DrainTicks);       // C 级七审③：域条目 drain 在域侧
            Assert.Equal(0, SkillToggleRuntime.SnapshotActiveTogglesOnly(2, buf, 11f));
        }

        /// <summary>M2：两个执法点只取真 toggle 快照（域条目绝不进 DefinitionGone 判据）。</summary>
        [Fact]
        public void M2_EnforcementPointsUseTogglesOnlyApis()
        {
            string src = Read("src/SkillSystem.cs");
            string tick = SourceLockKit.ExtractMethodBodyCode(src, "public static void TickToggles");
            Assert.Contains("SkillToggleRuntime.CountTogglesOnly == 0", tick, StringComparison.Ordinal);
            Assert.Contains("SkillToggleRuntime.SnapshotActiveTogglesOnly(ownerId, s_toggleScratch, now)", tick, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillToggleRuntime.SnapshotActive(ownerId", tick, StringComparison.Ordinal);

            string force = SourceLockKit.ExtractMethodBodyCode(src, "private static void ForceExitToggles");
            Assert.Contains("SkillToggleRuntime.SnapshotActiveTogglesOnly(", force, StringComparison.Ordinal);

            // 行为面：只有域条目时，真 toggle 执法面读到 0 条（否则 v4 每条域都会被杀）
            Assert.True(SkillZoneActivityRuntime.Enter(3, "Z", 1, "W16", 10f, SkillZoneActivitySource.Zone, 9));
            var buf = new List<SkillToggleSnapshot>();
            Assert.Equal(0, SkillToggleRuntime.SnapshotActiveTogglesOnly(3, buf, 11f));
        }

        /// <summary>M3：SoulId 安全网比对那一行本身（删掉 ⇒ 换魂残留型回归无人拦）。</summary>
        [Fact]
        public void M3_TickerComparesSoulIdAndEnds()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "public static void TickHookZoneActivity");
            Assert.Contains("if (!string.Equals(snap.SoulId, soul.SoulId ?? \"\", StringComparison.Ordinal))", body, StringComparison.Ordinal);
            Assert.Contains("EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.SoulChanged);", body, StringComparison.Ordinal);
            // Enter 时记的 SoulId 必须来自 soul（不是空串哨兵），否则安全网恒假
            string feed = SourceLockKit.ExtractMethodBody(src, "internal static bool FeedHookZoneActivity");
            Assert.Contains("ctx.Soul != null ? (ctx.Soul.SoulId ?? \"\") : \"\"", feed, StringComparison.Ordinal);
        }

        /// <summary>M4：钩子扣租与到期两条消费都必须在小 ticker 里（删掉 ⇒ 9 行白嫖 drain / 不到期）。</summary>
        [Fact]
        public void M4_TickerChargesDrainAndExpires()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "public static void TickHookZoneActivity");
            Assert.Contains("SkillZoneActivityRuntime.TryCollectHookDrain(ownerId, snap.SkillId, now, out chargedSeconds)", body, StringComparison.Ordinal);
            Assert.Contains("PayHookZoneDrain(player, soul, snap, chargedSeconds)", body, StringComparison.Ordinal);
            Assert.Contains("SkillZoneActivityRuntime.IsExpired(snap, now)", body, StringComparison.Ordinal);

            // 行为面：到点才收、一次一拍、只 Hook 源
            Assert.True(SkillZoneActivityRuntime.Enter(4, "H", 1, "W16", 10f, SkillZoneActivitySource.Hook, 0, 30f, 1f, 0f, 0f));
            float seconds;
            Assert.False(SkillZoneActivityRuntime.TryCollectHookDrain(4, "H", 10.5f, out seconds));
            Assert.True(SkillZoneActivityRuntime.TryCollectHookDrain(4, "H", 11f, out seconds));
            Assert.Equal(1f, seconds);
        }

        /// <summary>
        /// M5（N1 裁决）：**魂变安全网必须覆盖 Zone 条目**，且必须在来源过滤之前。
        /// 旧版把比对放在 `if (snap.Source != Hook) continue;` 之后 ⇒ 18 条 duration=0 无限 Spawn 域裸奔
        /// （缺口①只闭合一半）。本锁钉两件：① 比对出现在来源过滤之前；② 比对分支与循环头之间不得出现任何
        /// `snap.Source` 条件（防有人把它挪回 Hook 专属区）。
        /// </summary>
        [Fact]
        public void M5_ZoneSoulChangeNetPrecedesSourceFilter()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "public static void TickHookZoneActivity");

            int loop = body.IndexOf("for (int i = 0; i < s_hookZoneScratch.Count; i++)", StringComparison.Ordinal);
            int soulCheck = body.IndexOf("if (!string.Equals(snap.SoulId, soul.SoulId ?? \"\", StringComparison.Ordinal))", StringComparison.Ordinal);
            int sourceFilter = body.IndexOf("if (snap.Source != SkillZoneActivitySource.Hook) continue;", StringComparison.Ordinal);
            int soulEnd = body.IndexOf("EndHookZoneActivity(player, soul, snap.SkillId, SkillToggleExitReason.SoulChanged);", StringComparison.Ordinal);

            Assert.True(loop >= 0, "找不到 ticker 主循环");
            Assert.True(soulCheck > loop, "魂变比对必须在循环体内");
            Assert.True(soulEnd > soulCheck, "魂变分支必须真的退条目并清理");
            Assert.True(sourceFilter > soulEnd,
                "魂变比对必须**先于**来源过滤（否则 Zone 条目裸奔 = 缺口①只闭合一半）");

            // 比对分支不得被任何 snap.Source 条件包住
            string beforeSoul = body.Substring(loop, soulCheck - loop);
            Assert.DoesNotContain("snap.Source", beforeSoul, StringComparison.Ordinal);
        }

        /// <summary>
        /// M5b（N1 行为面，Core 可测的那一段）：duration=0 的无限域条目**不会自己到期**，
        /// 魂变后唯一能结束它的是安全网的 Exit ⇒ 门面转假 ⇒ 宿主侧清理链（含 RecallOwnedBy 拆域）随之执行。
        /// （RecallOwnedBy / 清理链本身是 Unity 宿主面，xUnit 进不来：那部分由 M5 源码锁 + ② 锁钉住。）
        /// </summary>
        [Fact]
        public void M5b_ZoneSoulChangeBehaviorEndsInfiniteZone()
        {
            const int owner = 4321;
            const float now = 500f;
            // 18 条 duration=0 无限域的形态：MaxDuration=0（永不到期）+ Source=Zone + Token=实体身份
            Assert.True(SkillZoneActivityRuntime.Enter(owner, "W01_A08b", 3, "W01", now,
                SkillZoneActivitySource.Zone, token: 777));
            Assert.True(SkillToggleRuntime.IsActive(owner, "W01_A08b"));

            SkillZoneActivitySnapshot snap;
            var buf = new List<SkillZoneActivitySnapshot>();
            Assert.Equal(1, SkillZoneActivityRuntime.SnapshotActive(owner, buf, now + 3600f));
            snap = buf[0];
            Assert.False(SkillZoneActivityRuntime.IsExpired(snap, now + 3600f));   // 一小时后仍不到期
            Assert.Equal("W01", snap.SoulId);

            // 魂变（如 dd_awaken 第 5 路径）⇒ 安全网判假 ⇒ Exit ⇒ 门面转假
            Assert.False(string.Equals(snap.SoulId, "W02", StringComparison.Ordinal));
            Assert.True(SkillZoneActivityRuntime.Exit(owner, snap.SkillId, 0));
            Assert.False(SkillToggleRuntime.IsActive(owner, "W01_A08b"));
            Assert.Equal(0, SkillZoneActivityRuntime.CountForOwner(owner));
        }

        /// <summary>
        /// M6（N1 裁决）：换魂清场**步②**的清理必须**无条件**（不读 Exit 返回值）。
        /// 若照旧简报改成 `if (Exit(...)) CleanupSkillOwnedState(...)`，「未被登记过条目的域」
        /// （同技多域次实体）会残留 buff/flag —— C-a 的实质意图就是这条不许被 gate 掉。
        /// </summary>
        [Fact]
        public void M6_SoulChangeStepTwoCleansUnconditionally()
        {
            string src = Read("src/SkillSystem.cs");
            string body = SourceLockKit.ExtractMethodBodyCode(src, "internal static void ClearSkillOwnedStateForSoulChange");

            // 步② 的两句必须各自独立成句：Exit(...) 与 CleanupSkillOwnedState(...) 之间不得有 if 包裹
            Assert.Contains("SkillZoneActivityRuntime.Exit(ownerId, snap.SkillId, 0);", body, StringComparison.Ordinal);
            Assert.Contains("CleanupSkillOwnedState(player, soul, snap.SkillId);", body, StringComparison.Ordinal);
            Assert.DoesNotContain("if (SkillZoneActivityRuntime.Exit(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("if (Exit(", body, StringComparison.Ordinal);

            int exit = body.LastIndexOf("SkillZoneActivityRuntime.Exit(ownerId, snap.SkillId, 0);", StringComparison.Ordinal);
            int cleanup = body.LastIndexOf("CleanupSkillOwnedState(player, soul, snap.SkillId);", StringComparison.Ordinal);
            Assert.True(exit >= 0 && cleanup > exit, "同一条目上先摘条目再清理（顺序可读）");
            // 同一行级相邻（中间只允许 NoteExit 一句），证明确实无条件执行
            string window = body.Substring(exit, cleanup - exit);
            Assert.DoesNotContain("if (", window, StringComparison.Ordinal);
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
