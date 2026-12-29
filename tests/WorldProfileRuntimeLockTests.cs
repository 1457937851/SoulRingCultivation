using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // B4（mp-world-store spec §8-B4 / §4.4 / §6.3 / §2.4 / §2.6）：
    // 写点三分支路由 + 只读传播 + 老档清理顺序锁/幂等锁 + 生命周期接线源码锁。
    // 测试工程不引用插件程序集（宿主不可直测）⇒ 宿主语义靠源码锁钉死；判据本体在 Core（RulesTests 直测）。
    public sealed class WorldProfileRuntimeLockTests
    {
        private const string RuntimeFile = "WorldProfileRuntime.cs";
        private const string RulesFile = "WorldProfileRuntimeRules.cs";

        [Fact]
        public void NewFiles_ZeroCatch_NoTaskThreadAsync_NotInCatchBaseline()
        {
            string rt = Stripped(RuntimeFile);
            string rules = Stripped("Core", RulesFile);
            Assert.Empty(Regex.Matches(rt, @"\bcatch\b"));
            Assert.Empty(Regex.Matches(rules, @"\bcatch\b"));
            foreach (string code in new[] { rt, rules })
            {
                Assert.Equal(0, CountOf(code, "Task.Run"));
                Assert.Equal(0, CountOf(code, "Thread"));
                Assert.Equal(0, CountOf(code, "async"));
                Assert.Equal(0, CountOf(code, "System.Threading"));
            }
            string baseline = ReadSource("dev", "baselines", "catch_baseline.json");
            Assert.DoesNotContain("WorldProfileRuntime.cs", baseline);
            Assert.DoesNotContain("WorldProfileRuntimeRules.cs", baseline);
        }

        [Fact]
        public void SoulStateSave_OnlyRoutesThroughRuntimeCommit_NoCustomDataWrite()
        {
            string plugin = Stripped("DouluoDalu.cs");
            string save = SourceLockKit.ExtractMethodBody(plugin, "public void Save()");
            Assert.Contains("if (IsReadOnly) return;", save);
            Assert.Contains("if (player == null) return;", save);
            Assert.Contains("WorldProfileRuntime.Commit(this);", save);
            Assert.DoesNotContain("m_customData", save);
            Assert.DoesNotContain("SaveTo(", save);
            Assert.DoesNotContain("SaveTo(player.m_customData)", plugin);
            // SaveTo 签名/语义保留：编码到任意目标字典
            Assert.Contains("internal bool SaveTo(IDictionary<string, string> target)", plugin);
            string saveTo = SourceLockKit.ExtractMethodBody(plugin, "internal bool SaveTo(IDictionary<string, string> target)");
            Assert.Contains("if (IsReadOnly || target == null) return false;", saveTo);
        }

        [Fact]
        public void Commit_RoutesThreeBranches_ViaCoreRules_SingleTargetDicts()
        {
            string rt = Stripped(RuntimeFile);
            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void Commit(SoulState s)");
            Assert.Contains("WorldProfileRuntimeRules.DecideCommitBranch(", commit);
            int ro = commit.IndexOf("case WorldProfileCommitBranch.ReadOnlyRefuse:", StringComparison.Ordinal);
            int sv = commit.IndexOf("case WorldProfileCommitBranch.ServerProfile:", StringComparison.Ordinal);
            int cl = commit.IndexOf("case WorldProfileCommitBranch.ClientOptimistic:", StringComparison.Ordinal);
            int df = commit.IndexOf("default:", StringComparison.Ordinal);
            Assert.True(ro >= 0 && sv > ro && cl > sv && df > cl,
                "三分支顺序：只读拒写 → 服务器工作字典 → 客机乐观副本 → 无世界不写");
            string roSlice = commit.Substring(ro, sv - ro);
            Assert.DoesNotContain("SaveTo", roSlice);
            Assert.DoesNotContain("MarkProfileDirty", roSlice);
            string svSlice = commit.Substring(sv, cl - sv);
            Assert.Contains("s.SaveTo(entry.Data);", svSlice);
            Assert.Contains("WorldProfileStore.MarkProfileDirty(key);", svSlice);
            Assert.True(svSlice.IndexOf("s.SaveTo(entry.Data);", StringComparison.Ordinal)
                        < svSlice.IndexOf("WorldProfileStore.MarkProfileDirty(key);", StringComparison.Ordinal),
                "服务器支：先写工作字典再标脏");
            string clSlice = commit.Substring(cl, df - cl);
            Assert.Contains("s.SaveTo(s_clientOptimistic);", clSlice);
            Assert.DoesNotContain("MarkProfileDirty", clSlice);
            Assert.Equal(2, CountOf(commit, "s.SaveTo("));
            // F-5(c)（issue 28 / D37，2026-12-19 尘拍）：唯一允许碰角色存档字典的地方 = 专用服回落分支
            // SaveLegacyCharacterSideFallback（1.0.x 角色侧存档口径）；Commit 本体与其它方法仍零 m_customData
            // （禁在回落分支之外扩写角色侧 ⇒ 旧 B4 「宿主零碰角色侧」不变式只开这一个口子，且锁住它只在那个方法里）。
            Assert.Equal(0, CountOf(commit, "m_customData"));
            string fallback = SourceLockKit.ExtractMethodBody(rt, "private static void SaveLegacyCharacterSideFallback(SoulState s)");
            Assert.Contains("s.SaveTo(player.m_customData);", fallback);
            Assert.Equal(CountOf(fallback, "m_customData"), CountOf(rt, "m_customData"));
            Assert.Equal(0, CountOf(rt, "SoulSaveCodec.Encode"));
        }


        [Fact]
        public void Ensure_OrderLock_FlushBeforePurge_AndReadOnlyGateBeforeBoth()
        {
            string plugin = Stripped("DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            int flushAt = ensure.IndexOf("WorldProfileStore.FlushNow(", StringComparison.Ordinal);
            int purgeAt = ensure.IndexOf("LegacyCharacterPurgeRules.Purge(", StringComparison.Ordinal);
            int markAt = ensure.IndexOf("LegacyCharacterPurgeRules.MarkPurged(", StringComparison.Ordinal);
            int purgedCheck = ensure.IndexOf("LegacyCharacterPurgeRules.IsPurged(", StringComparison.Ordinal);
            Assert.True(flushAt > 0, "Ensure 必须包含首次建档立即 FlushNow 调用");
            Assert.True(purgeAt > flushAt, "★顺序锁：Purge 行号必须 > FlushNow 行号（顺序反了 = 新档没落盘 + 旧档已删 = 永久双失）");
            Assert.True(purgedCheck > 0 && purgedCheck < purgeAt, "幂等：Purge 前先查 IsPurged（dd_legacy_purged）");
            Assert.True(markAt > purgeAt, "Purge 后写幂等标记 MarkPurged");
            int flushLine = LineOf(ensure, flushAt);
            int purgeLine = LineOf(ensure, purgeAt);
            Assert.True(purgeLine > flushLine, "顺序锁（行号）：Purge line " + purgeLine + " > flush line " + flushLine);
            // 只读/云端/损坏态闸必须在 Flush/Purge 之前且早退（不读角色侧、不清理、不建档）
            int roGate = ensure.IndexOf("if (WorldProfileRuntime.IsReadOnly)", StringComparison.Ordinal);
            Assert.True(roGate > 0 && roGate < flushAt, "只读闸必须早于 FlushNow/Purge");
            string roBlock = SourceLockKit.ExtractBracedBlockAfter(ensure, "if (WorldProfileRuntime.IsReadOnly)", "只读闸");
            Assert.Contains("s.IsReadOnly = true;", roBlock);
            Assert.Contains("WorldProfileRuntime.ReadOnlyHintZh", roBlock);
            Assert.Contains("return s;", roBlock);
            Assert.DoesNotContain("FlushNow", roBlock);
            Assert.DoesNotContain("LegacyCharacterPurgeRules", roBlock);
            // flush 失败分支必须早于 Purge 且置 fail-closed
            int failedCheck = ensure.IndexOf("if (!flushed)", StringComparison.Ordinal);
            Assert.True(failedCheck > flushAt && failedCheck < purgeAt, "flush 失败判断必须在 Purge 之前");
            string failBlock = SourceLockKit.ExtractBracedBlockAfter(ensure, "if (!flushed)", "flush 失败分支");
            Assert.Contains("WorldProfileRuntime.MarkFailClosedReadOnly();", failBlock);
            Assert.Contains("failClosed = true;", failBlock);
            // 首次建档 flush 必须受 MarkFlushAttempt/ClearFlushAttempt 监控（复用宿主既有 catch 记审计）
            int markFlush = ensure.IndexOf("WorldProfileRuntime.MarkFlushAttempt();", StringComparison.Ordinal);
            int clearFlush = ensure.IndexOf("WorldProfileRuntime.ClearFlushAttempt();", StringComparison.Ordinal);
            Assert.True(markFlush > 0 && markFlush < flushAt && clearFlush > flushAt, "FlushNow 由 attempt 标志包裹");
        }

        [Fact]
        public void Ensure_Purge_OnlyServerBranch_UsesCoreConstants_IdempotentMarker()
        {
            string plugin = Stripped("DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            int serverCond = ensure.IndexOf("if (WorldProfileStore.IsInitialized && WorldProfileStore.IsServerProcess)", StringComparison.Ordinal);
            int purgeAt = ensure.IndexOf("LegacyCharacterPurgeRules.Purge(p.m_customData);", StringComparison.Ordinal);
            Assert.True(serverCond > 0 && purgeAt > serverCond, "老档清理只在服务器进程支（客机不清理，B5 收到 ok 回执再说）");
            Assert.Contains("if (!LegacyCharacterPurgeRules.IsPurged(p.m_customData))", ensure);
            Assert.Contains("LegacyCharacterPurgeRules.MarkPurged(p.m_customData);", ensure);
            Assert.DoesNotContain("\"dd_legacy_purged\"", ensure);
            Assert.DoesNotContain("RemoveAllDouluoKeys", plugin);
        }

        [Fact]
        public void ReadOnlyPropagation_StoreToSoulState_HintSingleSource()
        {
            string rt = Stripped(RuntimeFile);
            Assert.Contains("WorldProfileStore.IsReadOnly", SourceLockKit.ExtractMethodBody(rt, "public static bool IsReadOnly"));
            Assert.Contains("WorldProfileStore.ReadOnlyHintZh", SourceLockKit.ExtractMethodBody(rt, "public static string ReadOnlyHintZh"));
            string prop = SourceLockKit.ExtractMethodBody(rt, "private static void PropagateReadOnly(SoulState localSoul)");
            Assert.Contains("localSoul.IsReadOnly = true;", prop);
            Assert.Contains("localSoul.SchemaWarning = ReadOnlyHintZh;", prop);
            Assert.Contains("NotifyReadOnlyOnce(localSoul.SchemaWarning);", prop);
            Assert.Contains("DouluoPlugin.ShowMsg(hintZh);", SourceLockKit.ExtractMethodBody(rt, "public static void NotifyReadOnlyOnce(string hintZh)"));
            string plugin = Stripped("DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            Assert.Contains("WorldProfileRuntime.ReadOnlyHintZh", ensure);
            Assert.Contains("WorldProfileRuntime.NotifyReadOnlyOnce(", ensure);
            Assert.Contains("s.IsReadOnly = true;", ensure);
            Assert.Contains("WorldProfileRuntime.MarkFailClosedReadOnly();", ensure);
            // 高版本存档弹窗只在 SavedSchemaVersion > CurrentSchemaVersion 时弹（世界档案只读走 ShowMsg 人话）
            Assert.Contains("s.IsReadOnly && s.SavedSchemaVersion > SoulSaveCodec.CurrentSchemaVersion", ensure);
            Assert.Contains("soul.IsReadOnly && soul.SavedSchemaVersion > SoulSaveCodec.CurrentSchemaVersion && !s_readOnlyAlertShown", plugin);
        }

        [Fact]
        public void Lifecycle_EnsureWorld_Reset_Tick_FlushPoints_WiredWithExistingCatchReuse()
        {
            string coop = Stripped("CoopSyncManager.cs");
            string ensureRpcs = SourceLockKit.ExtractMethodBody(coop, "public static void EnsureWorldRpcs()");
            int rpcReg = ensureRpcs.IndexOf("ZRoutedRpc.instance.Register<float, float, string>", StringComparison.Ordinal);
            int ensureWorld = ensureRpcs.IndexOf("WorldProfileStore.EnsureWorld();", StringComparison.Ordinal);
            Assert.True(rpcReg > 0 && ensureWorld > rpcReg, "EnsureWorld 时机对齐 EnsureWorldRegistry（RPC 注册后）");
            Assert.Contains("WorldProfileRuntime.MarkEnsureWorldAttempt();", ensureRpcs);
            Assert.Contains("WorldProfileRuntime.ClearEnsureWorldAttempt();", ensureRpcs);
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", ensureRpcs);
            string reset = SourceLockKit.ExtractMethodBody(coop, "public static void ResetOnExitWorld()");
            int flushExit = reset.IndexOf("WorldProfileRuntime.FlushOnExitWorld();", StringComparison.Ordinal);
            int storeReset = reset.IndexOf("WorldProfileStore.ResetOnExitWorld();", StringComparison.Ordinal);
            int rtReset = reset.IndexOf("WorldProfileRuntime.ResetOnExitWorldState();", StringComparison.Ordinal);
            Assert.True(flushExit > 0 && storeReset > flushExit && rtReset > storeReset,
                "退世界/断线：先强制落盘 → 再清 store 会话态 → 再清运行期标志");
            string tick = SourceLockKit.ExtractMethodBody(coop, "public static void TickVisualMirror(Player localPlayer, SoulState localSoul)");
            int gate = tick.IndexOf("s_nextVisualSyncAt = Time.time + 0.25f;", StringComparison.Ordinal);
            int rtTick = tick.IndexOf("WorldProfileRuntime.Tick(localSoul);", StringComparison.Ordinal);
            Assert.True(gate > 0 && rtTick > gate, "世界档案 Tick 位于 0.25s 拍子闸门之后");
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", tick);
        }

        [Fact]
        public void EnsureAndFlushPoints_ReuseExistingCatch_ZeroNewCatch_QuitHook()
        {
            string plugin = Stripped("DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            Assert.Contains("if (WorldProfileRuntime.HandleHostCatch(e))", ensure);
            Assert.Contains("WorldProfileRuntime.MarkEnsureWorldAttempt();", ensure);
            Assert.Contains("WorldProfileRuntime.ClearEnsureWorldAttempt();", ensure);
            string update = SourceLockKit.ExtractMethodBody(plugin, "void Update()");
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", update);
            string quit = SourceLockKit.ExtractMethodBody(plugin, "void OnApplicationQuit()");
            Assert.Contains("WorldProfileRuntime.FlushOnQuit();", quit);
            // D23 裁决：退出路径唯一豁免 catch（带日志+审计，非 empty/silent）
            Assert.Equal(1, CountOf(quit, "catch ("));
            string quitCatch = SourceLockKit.ExtractBracedBlockAfter(quit, "catch (Exception e)", "D23 退出落盘 catch");
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"world profile flush on quit failed: \" + e.Message);", quitCatch);
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", quitCatch);
            string admin = Stripped("AdminRemoteRuntime.cs");
            string trySave = SourceLockKit.ExtractMethodBody(admin, "private static bool TrySavePlayerProfile(out string error)");
            Assert.Contains("WorldProfileRuntime.FlushForced();", trySave);
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", trySave);
            Assert.Equal(3, CountOf(admin, "catch (Exception"));
            string rt = Stripped(RuntimeFile);
            Assert.Equal(1, CountOf(rt, "WorldProfileStore.MarkProfileDirty(key);"));
            Assert.Contains("if (IsReadOnly) return;", Stripped("DouluoDalu.cs"));
        }

        [Fact]
        public void D23_OnApplicationQuit_Catch_UniqueExemption_LogsAndAudits()
        {
            // D23 裁决（2026-12-18）：退出路径唯一豁免 catch——必须含 LogWarning + HandleHostCatch（禁 empty/silent）；
            // 全仓仅此一处新增 catch（其它文件零新增由 NewFiles_ZeroCatch + AdminRemoteRuntime catch 计数锁覆盖）。
            string plugin = Stripped("DouluoDalu.cs");
            string quit = SourceLockKit.ExtractMethodBody(plugin, "void OnApplicationQuit()");
            Assert.Contains("try", quit);
            Assert.Equal(1, CountOf(quit, "catch ("));
            string block = SourceLockKit.ExtractBracedBlockAfter(quit, "catch (Exception e)", "D23 退出落盘 catch");
            Assert.Contains("DouluoPlugin.Log.LogWarning(", block);
            Assert.Contains("world profile flush on quit failed", block);
            Assert.Contains("WorldProfileRuntime.HandleHostCatch(e);", block);
            // FlushOnQuit 必须在受监控尝试内（Mark/ClearFlushAttempt 包裹），HandleHostCatch 才能记审计
            string rt = Stripped(RuntimeFile);
            string flushQuit = SourceLockKit.ExtractMethodBody(rt, "public static void FlushOnQuit()");
            Assert.Contains("FlushIfDirty();", flushQuit);
            string flushIfDirty = SourceLockKit.ExtractMethodBody(rt, "private static void FlushIfDirty()");
            int mark = flushIfDirty.IndexOf("MarkFlushAttempt();", StringComparison.Ordinal);
            int write = flushIfDirty.IndexOf("WorldProfileStore.FlushNow(", StringComparison.Ordinal);
            int clear = flushIfDirty.IndexOf("ClearFlushAttempt();", StringComparison.Ordinal);
            Assert.True(mark > 0 && write > mark && clear > write, "FlushOnQuit 落盘必须受 Mark/ClearFlushAttempt 包裹");
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            string path = RepoRoot();
            path = Path.Combine(path, "src");
            foreach (string part in parts) path = Path.Combine(path, part);
            return SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
        }

        private static int LineOf(string text, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
            return line;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
