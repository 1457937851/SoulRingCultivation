using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-30 A2（器/辅助真身武器光膜「队友可见」）锁定测试：
    /// ① 纯规则 WeaponGlowRemoteRules.ShouldGlow：活着 ∧ MorphMode>=2 ∧ SoulId 属器/辅助档；
    /// ② 源码锁：WeaponGlowFx 远端独立多份登记（s_remote，本地单例 s_entries/Active/Clear 零改动）、
    ///    4Hz 视觉镜像远端分支接线 SyncRemote + 离场/退世界清场、零新 RPC / 零新 ZDO 键 / 零新 catch。
    /// </summary>
    public sealed class WeaponGlowRemoteTests
    {
        private static string ReadSource(params string[] parts)
        {
            string root = RepoRoot();
            string path = root;
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ---------- ① 纯规则 ----------

        [Theory]
        [InlineData("W01")] // 单手剑
        [InlineData("W07")] // 弓
        [InlineData("W08")] // 弩
        [InlineData("W10")] // 法杖
        [InlineData("W11")] // 护甲（无手持武器：防具路径）
        [InlineData("W13")] // 护甲
        [InlineData("W15")] // 辅助工具
        [InlineData("W16")]
        [InlineData("W17")]
        [InlineData("W18")] // 盾
        [InlineData("W21")] // 双手
        [InlineData("W22")] // 辅助食物
        public void ShouldGlow_VesselArchetypes_InTrueBody_AreTrue(string soulId)
        {
            Assert.Equal(2, WeaponGlowRemoteRules.TrueBodyMorphMode);
            Assert.True(WeaponGlowRemoteRules.ShouldGlow(soulId, 2, false), soulId + " 真身期应贴远端光膜");
        }

        [Theory]
        [InlineData("B01")]
        [InlineData("B08")]
        [InlineData("S01")]
        [InlineData("S08")]
        public void ShouldGlow_BeastAndBoss_AreFalse(string soulId)
        {
            // 兽/Boss 真身走 ×1.3 放大与真身克隆体，不吃器档武器光膜（与本地 IsVesselArchetype 守卫同口径）
            Assert.False(WeaponGlowRemoteRules.ShouldGlow(soulId, 2, false));
        }

        [Fact]
        public void ShouldGlow_RequiresTrueBody_Alive_AndSoulId()
        {
            Assert.False(WeaponGlowRemoteRules.ShouldGlow("W01", 0, false));
            Assert.False(WeaponGlowRemoteRules.ShouldGlow("W01", 1, false));  // 附体态不贴
            Assert.False(WeaponGlowRemoteRules.ShouldGlow("W01", 2, true));   // 死亡不贴
            Assert.False(WeaponGlowRemoteRules.ShouldGlow("", 2, false));     // 无武魂 id
            Assert.False(WeaponGlowRemoteRules.ShouldGlow(null, 2, false));
            // 高位形态位（>=2 一律真身，与 PlanRemoteVisual 的归一化一致）
            Assert.True(WeaponGlowRemoteRules.ShouldGlow("W01", 3, false));
            // 未收录 W 前缀回落单手近战 ⇒ 器档（与 IsVesselArchetype 既有降级口径一致）
            Assert.True(WeaponGlowRemoteRules.ShouldGlow("W23", 2, false));
            Assert.False(WeaponGlowRemoteRules.ShouldGlow("B29", 2, false));
        }

        // ---------- ② 源码锁：远端登记 + 本地零改动 ----------

        [Fact]
        public void SourceLock_WeaponGlowFx_RemoteRegistrySeparateFromLocalSingleton()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            Assert.Contains("private static readonly Dictionary<int, RemoteSlot> s_remote = new Dictionary<int, RemoteSlot>();", src);
            Assert.Contains("private sealed class RemoteSlot", src);

            // 本地单例语义零改动：Active 仍只看 s_entries；Clear() 不碰远端登记
            Assert.Contains("public static bool Active { get { return s_entries.Count > 0; } }", src);
            string clear = SourceLockKit.ExtractMethodBody(src, "public static void Clear()");
            Assert.NotEmpty(clear);
            Assert.DoesNotContain("s_remote", clear);
            Assert.DoesNotContain("ClearRemote", clear);
            Assert.Contains("RestoreEntries();", clear);

            // SyncRemote：键 = player instance id；判据单源 Core；不符合即清场
            string sync = SourceLockKit.ExtractMethodBody(src, "public static void SyncRemote(Player remote, PlayerVisualState state)");
            Assert.NotEmpty(sync);
            Assert.Contains("int pid = remote.GetInstanceID();", sync);
            Assert.Contains("WeaponGlowRemoteRules.ShouldGlow(soulId, morphMode, remote.IsDead())", sync);
            Assert.Contains("ClearRemote(pid);", sync);
            Assert.Contains("ApplyRemote(slot, remote, soulId);", sync);
            Assert.DoesNotContain("catch", sync);

            // 远端重建：换玩家对象 / 换武魂 / 采样变化 / 渲染器失配（同本地 Tick 的引用失效重建口径）
            Assert.Contains("!ReferenceEquals(slot.Owner, remote)", sync);
            Assert.Contains("!RemoteSetUnchanged(remote, slot)", sync);
            Assert.Contains("!RemoteStillApplied(slot)", sync);
            string still = SourceLockKit.ExtractMethodBody(src, "private static bool RemoteStillApplied(RemoteSlot slot)");
            Assert.NotEmpty(still);
            Assert.Contains("entry == null || entry.Renderer == null", still);

            // 远端贴膜：双手挂点收渲染器（远端读不到 dd_soulbound ⇒ 不做魂绑过滤）+ 远端专属静默防具收集
            string applyRemote = SourceLockKit.ExtractMethodBody(src, "private static void ApplyRemote(RemoteSlot slot, Player remote, string soulId)");
            Assert.NotEmpty(applyRemote);
            Assert.Contains("RestoreSlot(slot);", applyRemote);
            Assert.Contains("CollectMount(vis.m_rightHand, s_remoteScan);", applyRemote);
            Assert.Contains("CollectMount(vis.m_leftHand, s_remoteScan);", applyRemote);
            Assert.Contains("CollectRemoteArmorRenderers(remote, s_remoteScan);", applyRemote);
            Assert.Contains("BuildEntry(s_remoteScan[i], glow)", applyRemote);
            Assert.DoesNotContain("catch", applyRemote);
            // 本地集实现体仍只被本地 Apply 用（重名调用不得混进远端）
            Assert.Equal(1, CountOf(src, "CollectArmorRenderers(player, s_scan, soulId);"));
            // 远端防具收集与本地同一过滤面（共用白名单判定，不另造一套关键词）
            string remoteArmor = SourceLockKit.ExtractMethodBody(src, "private static void CollectRemoteArmorRenderers(Player player, List<Renderer> into)");
            Assert.NotEmpty(remoteArmor);
            Assert.Contains("FindVisualRoot(player)", remoteArmor);
            Assert.Contains("GetComponentInParent<DdMorphPart>()", remoteArmor);
            Assert.Contains("IsModOwned(r.gameObject)", remoteArmor);
            Assert.Contains("IsArmorCandidate(r)", remoteArmor);
        }

        [Fact]
        public void SourceLock_WeaponGlowFx_RemoteHooksNoNewRpcZdoCatch()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "WeaponGlowFx.cs"));
            // 零新 RPC / 零 ZDO 键（只读宿主传入的已解码 state）
            Assert.DoesNotContain("ZRoutedRpc", src);
            Assert.DoesNotContain("InvokeRoutedRPC", src);
            Assert.DoesNotContain("zdo.Set", src);
            Assert.DoesNotContain("KeyMorphMode", src);
            // 新增清场/同步方法零 catch（Gate b 棘轮：不新增空/静默 catch）
            string[] bodies =
            {
                SourceLockKit.ExtractMethodBody(src, "public static void ClearRemote(int pid)"),
                SourceLockKit.ExtractMethodBody(src, "public static void ClearRemoteAll()"),
                SourceLockKit.ExtractMethodBody(src, "public static void ClearRemoteAbsent(HashSet<int> activeIds, int localId)"),
                SourceLockKit.ExtractMethodBody(src, "private static void RestoreSlot(RemoteSlot slot)"),
                SourceLockKit.ExtractMethodBody(src, "private static void BuildRemoteSample(Player remote, List<int> into, List<Entry> entries)"),
                SourceLockKit.ExtractMethodBody(src, "private static bool RemoteSetUnchanged(Player remote, RemoteSlot slot)"),
            };
            for (int i = 0; i < bodies.Length; i++)
            {
                Assert.NotEmpty(bodies[i]);
                Assert.DoesNotContain("catch", bodies[i]);
            }
            // 本地 Apply 内无 "Clear();" 锁不受影响：远端清场一律走 ClearRemote / RestoreSlot
            string apply = SourceLockKit.ExtractMethodBody(src, "public static void Apply(Player player, string soulId)");
            Assert.DoesNotContain("ClearRemote", apply);
        }

        [Fact]
        public void SourceLock_CoopVisualMirror_ConsumesRemoteGlowAndCleansUp()
        {
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string mirror = SourceLockKit.ExtractMethodBody(coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            Assert.NotEmpty(mirror);

            // 远端分支内（if (p != localPlayer) 之后）调 SyncRemote，且排在既有 A05 补染之后（不挤掉 S4 飞行位）
            int remoteAt = mirror.IndexOf("if (p != localPlayer)", StringComparison.Ordinal);
            Assert.True(remoteAt > 0, "TickVisualMirror 远端分支锚点缺失");
            int syncAt = mirror.IndexOf("WeaponGlowFx.SyncRemote(p, state);", remoteAt, StringComparison.Ordinal);
            Assert.True(syncAt > remoteAt, "WeaponGlowFx.SyncRemote 必须落在远端玩家分支内");
            int drainAt = mirror.IndexOf("BeastTintFx.DrainPendingFor(p,", remoteAt, StringComparison.Ordinal);
            Assert.True(syncAt > drainAt, "光膜同步排在 A05 补染之后（保持 S4/A05 既有顺序锁）");
            Assert.Equal(1, CountOf(mirror, "WeaponGlowFx.SyncRemote("));
            // 本地玩家不走远端路径（本地仍由 SkillSystem.TickTrueBody 维护）
            Assert.DoesNotContain("WeaponGlowFx.SyncRemote(localPlayer", mirror);

            // 离场/缺席清场三条：stale 列表 / 全量 tracked 字典 / 缺席兜底
            Assert.Contains("WeaponGlowFx.ClearRemote(stale[i]);", mirror);
            Assert.Contains("WeaponGlowFx.ClearRemote(trackedId);", mirror);
            Assert.Contains("WeaponGlowFx.ClearRemoteAbsent(activeIds, localId);", mirror);

            // 退世界清场
            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            Assert.NotEmpty(reset);
            Assert.Contains("WeaponGlowFx.ClearRemoteAll();", reset);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }
    }
}
