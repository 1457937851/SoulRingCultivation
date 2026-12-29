using System;
using System.IO;
using Xunit;

namespace DouluoDalu.Tests
{
    // F-3 / F-4 / F-5(c) 迷你代码批（issue 28，2026-12-19 D35 + D37）源码锁与直测。
    // 测试工程不引用插件程序集 ⇒ 宿主侧语义靠源码锁钉死，Core 判据/文案直测。
    [Collection("StaticRuntimeState")]
    public sealed class WorldStoreF34MiniLockTests : IDisposable
    {
        private readonly bool _origEnglish;

        public WorldStoreF34MiniLockTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // F-4：三本地化键（world_profile_readonly / _conflict / _timeout）＋ 回落 Core 单源
        // ============================================================================================

        [Fact]
        public void F4_ThreeKeys_ExistBilingual_AndChineseMatchesCoreSingleSource()
        {
            L.UseEnglish = false;
            Assert.Equal(WorldProfileStoreRules.HintCloudReadOnlyZh, L.T(WorldProfileStoreRules.L10nKeyReadOnly));
            Assert.Equal(WorldMutationErrorZh.IdentityConflictZh, L.T(WorldMutationErrorZh.L10nKeyIdentityConflict));
            Assert.Equal(WorldMutationClientRules.TimeoutPromptZh, L.T(WorldMutationClientRules.L10nKeyTimeout));

            string zhReadonly = L.T("world_profile_readonly");
            string zhConflict = L.T("world_profile_conflict");
            string zhTimeout = L.T("world_profile_timeout");

            L.UseEnglish = true;
            string enReadonly = L.T("world_profile_readonly");
            string enConflict = L.T("world_profile_conflict");
            string enTimeout = L.T("world_profile_timeout");

            // 英文语境不再是中文条、也不是键名本身（禁「英文看到中文」回归）
            Assert.NotEqual("world_profile_readonly", enReadonly);
            Assert.NotEqual("world_profile_conflict", enConflict);
            Assert.NotEqual("world_profile_timeout", enTimeout);
            Assert.NotEqual(zhReadonly, enReadonly);
            Assert.NotEqual(zhConflict, enConflict);
            Assert.NotEqual(zhTimeout, enTimeout);
            Assert.False(string.IsNullOrWhiteSpace(enReadonly));
            Assert.False(string.IsNullOrWhiteSpace(enConflict));
            Assert.False(string.IsNullOrWhiteSpace(enTimeout));
        }

        [Fact]
        public void F4_TOr_FallsBackToCoreSingleSource_WhenKeyMissing()
        {
            L.UseEnglish = true;
            Assert.Equal("中文单源回落", L.TOr("no_such_key_f4_probe", "中文单源回落"));
            Assert.Equal("", L.TOr("no_such_key_f4_probe", null));
            Assert.Equal(L.T("world_profile_timeout"), L.TOr("world_profile_timeout", "不该用到"));
        }

        [Fact]
        public void F4_Consumers_UseLocalizedAccessors_WithCoreFallback()
        {
            // 只读提示：宿主属性走 Core ReadOnlyHintLocalized（键存在走 L.T，键缺回落中文单源）
            string store = Stripped("src", "WorldProfileStore.cs");
            string prop = SourceLockKit.ExtractMethodBody(store, "public static string ReadOnlyHintZh");
            Assert.Contains("WorldProfileStoreRules.ReadOnlyHintLocalized(s_readOnlyReason)", prop);

            string rules = Stripped("src", "Core", "WorldProfileStoreRules.cs");
            Assert.Contains("L10nKeyReadOnly = \"world_profile_readonly\"", rules);
            Assert.Equal("world_profile_readonly", WorldProfileStoreRules.ReadOnlyHintKey(WorldStoreReadOnlyReason.CloudPathUnavailable));
            Assert.Equal("", WorldProfileStoreRules.ReadOnlyHintKey(WorldStoreReadOnlyReason.ProfilesCorrupt));
            string localized = SourceLockKit.ExtractMethodBody(rules, "public static string ReadOnlyHintLocalized(WorldStoreReadOnlyReason reason)");
            Assert.Contains("L.TOr(key, ReadOnlyHintZh(reason))", localized);
        }

        [Fact]
        public void F4_ConflictAndTimeout_AreLocalized_AtConsumptionPoints()
        {
            L.UseEnglish = true;
            Assert.Equal(L.T("world_profile_conflict"), WorldMutationErrorZh.Of(WorldMutationErrorCode.IdentityConflict));
            Assert.Equal(L.T("world_profile_timeout"), WorldMutationClientRules.TimeoutPromptZhLocalized());
            L.UseEnglish = false;
            Assert.Equal(WorldMutationErrorZh.IdentityConflictZh, WorldMutationErrorZh.Of(WorldMutationErrorCode.IdentityConflict));
            Assert.Equal(WorldMutationClientRules.TimeoutPromptZh, WorldMutationClientRules.TimeoutPromptZhLocalized());

            string runtime = Stripped("src", "WorldMutationRuntime.cs");
            string failure = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleStrongFailure(bool timeout, WorldMutationErrorCode code, string errZh)");
            Assert.Contains("WorldMutationClientRules.TimeoutPromptZhLocalized()", failure);

            string proto = Stripped("src", "Core", "WorldMutationProtocolRules.cs");
            string accessor = SourceLockKit.ExtractMethodBody(proto, "public static string TimeoutPromptZhLocalized()");
            Assert.Contains("L.TOr(L10nKeyTimeout, TimeoutPromptZh)", accessor);
        }

        // ============================================================================================
        // F-3：退化档（trusted=false）进世界一次性人话提示接线（非模态 + 单次闩）
        // ============================================================================================

        [Fact]
        public void F3_DegradedHint_HasRealConsumer_AfterBindPersisted_FailClosedNotReached()
        {
            string plugin = Stripped("src", "DouluoDalu.cs");
            string ensure = SourceLockKit.ExtractMethodBody(plugin, "public static SoulState Ensure(Player p)");
            Assert.Contains("if (!id.Trusted) WorldProfileRuntime.NotifyDegradedOnce(WorldIdentityRules.DegradedHintZh);", ensure);
            // 消费点存在（文本单源常量不再零消费；全 src 仅 Ensure 这一处，不另造第二份文案）
            Assert.Equal(1, CountOf(plugin, "WorldIdentityRules.DegradedHintZh"));
            // 落点＝绑定＋档案落盘成功之后（FlushNow 之后），不在只读/未解析早退分支里
            int flushAt = ensure.IndexOf("WorldProfileStore.FlushNow(", StringComparison.Ordinal);
            int hintAt = ensure.IndexOf("WorldProfileRuntime.NotifyDegradedOnce(", StringComparison.Ordinal);
            Assert.True(flushAt > 0 && hintAt > flushAt, "退化档提示必须在首次建档 FlushNow 之后（绑定成功后）");
        }

        [Fact]
        public void F3_NotifyDegradedOnce_IsOneShotLatch_NonModal_ResetOnExitWorld()
        {
            string rt = Stripped("src", "WorldProfileRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(rt, "public static void NotifyDegradedOnce(string hintZh)");
            Assert.Contains("if (s_degradedHintShown || string.IsNullOrEmpty(hintZh)) return;", body);
            Assert.Contains("s_degradedHintShown = true;", body);
            Assert.Contains("DouluoPlugin.ShowMsg(hintZh);", body);
            Assert.DoesNotContain("UiModalStack", body);
            string reset = SourceLockKit.ExtractMethodBody(rt, "public static void ResetOnExitWorldState()");
            Assert.Contains("s_degradedHintShown = false;", reset);
            // 非模态：整个运行时文件不往模态栈里塞任何东西
            Assert.DoesNotContain("UiModalStack", rt);
        }

        [Fact]
        public void F3_ClientDegradedHint_ClientPathUsesCorePredicate_AndHostPathStillPresent()
        {
            string rt = Stripped("src", "WorldProfileRuntime.cs");

            // 客机 Tick 支内调用补弹助手（落在 TickClient 之后，即客机支；不在房主/服务器支）
            string tick = SourceLockKit.ExtractMethodBody(rt, "public static void Tick(SoulState localSoul)");
            Assert.Contains("TickClientDegradedHint();", tick);
            int clientBranchAt = tick.IndexOf("WorldMutationRuntime.TickClient(", StringComparison.Ordinal);
            int hintAt = tick.IndexOf("TickClientDegradedHint();", StringComparison.Ordinal);
            Assert.True(clientBranchAt > 0 && hintAt > clientBranchAt, "客机补弹必须落在 TickClient 之后（客机支内）");

            // 助手方法经 Core 纯判据（判据单源），且复用现有一次性闩 + 文案单源
            string body = SourceLockKit.ExtractMethodBody(rt, "private static void TickClientDegradedHint()");
            Assert.Contains("WorldProfileRuntimeRules.ShouldNotifyDegradedClient(", body);
            Assert.Contains("NotifyDegradedOnce(WorldIdentityRules.DegradedHintZh);", body);
            Assert.Contains("WorldMutationRuntime.IsSynced", body);
            Assert.Contains("Player.m_localPlayer != null", body);
            Assert.Contains("s_degradedHintShown", body);
            Assert.Contains("WorldProfileStore.IsServerProcess", body);
            Assert.Contains("WorldIdentityHost.ResolveLocal()", body);
            // 助手里只有一处文案单源（不另造第二份文案）
            Assert.Equal(1, CountOf(rt, "WorldIdentityRules.DegradedHintZh"));

            // Core 判据不碰 ZNet/Player（离线可测）
            string rules = Stripped("src", "Core", "WorldProfileRuntimeRules.cs");
            string pred = SourceLockKit.ExtractMethodBody(rules, "public static bool ShouldNotifyDegradedClient(");
            Assert.DoesNotContain("ZNet", pred);
            Assert.DoesNotContain("Player", pred);

            // 房主原路径（DouluoDalu.cs）不得被误删：唯一消费点仍在 SoulState.Ensure 里（客机补全不得动它）
            string plugin = Stripped("src", "DouluoDalu.cs");
            Assert.Contains("if (!id.Trusted) WorldProfileRuntime.NotifyDegradedOnce(WorldIdentityRules.DegradedHintZh);", plugin);
            Assert.Equal(1, CountOf(plugin, "WorldIdentityRules.DegradedHintZh"));
        }

        // ============================================================================================
        // F-5(c)（issue 28 / D37）：专用服回落角色侧存储＋明示警告（单次闩）＋不 Purge
        // ============================================================================================

        [Fact]
        public void F5c_Predicate_DedicatedServerContext_HeadlessOnly_ClientOnDedicatedWithdrawn()
        {
            string rt = Stripped("src", "WorldProfileRuntime.cs");
            string pred = SourceLockKit.ExtractMethodBody(rt, "private static bool IsDedicatedServerContext()");
            // 新口径（2026-12-20 尘拍板最小回退）：仅 headless 专用服进程（IsServer ∧ 无本地玩家）。
            // 原判据 ②「!IsServer() ∧ IsCurrentServerDedicated()」被尘 2026-12-20 最小回退撤销：
            // 原版 IsCurrentServerDedicated() 在 P2P 客机恒 true（服务器 peer m_characterID 恒 None）⇒
            // 所有普通 P2P 客机被误判为专用服语境（成长不落盘、重进变新人）；
            // 将来做专用服支持按新口径同步本锁。
            Assert.Contains("if (ZNet.instance == null) return false;", pred);
            Assert.Contains("return ZNet.instance.IsServer() && Player.m_localPlayer == null;", pred);
            Assert.DoesNotContain("IsCurrentServerDedicated", pred);
            // Core 不碰 ZNet/Player：判据函数接 bool dedicatedServer 参数，宿主传值
            string rules = Stripped("src", "Core", "WorldProfileRuntimeRules.cs");
            Assert.Contains("bool dedicatedServer = false", rules);
            Assert.DoesNotContain("ZNet", rules);
            Assert.DoesNotContain("Player", rules);
            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void Commit(SoulState s)");
            Assert.Contains("IsDedicatedServerContext()", commit);
            Assert.Contains("case WorldProfileCommitBranch.DedicatedServerLegacyFallback:", commit);
            Assert.True(commit.IndexOf("case WorldProfileCommitBranch.DedicatedServerLegacyFallback:", StringComparison.Ordinal)
                        < commit.IndexOf("default:", StringComparison.Ordinal));
            // 旧名字不得残留（防止双份判据漂移）
            Assert.DoesNotContain("IsHeadlessDedicatedServer", rt);
        }

        [Fact]
        public void F5c_ShortCircuitOrder_SoulReadOnly_ThenDedicated_BeforeRuntimeReadOnlyAndStoreInit()
        {
            string rules = Stripped("src", "Core", "WorldProfileRuntimeRules.cs");
            string body = SourceLockKit.ExtractMethodBody(rules, "public static WorldProfileCommitBranch DecideCommitBranch(");
            int ro = body.IndexOf("if (soulReadOnly) return WorldProfileCommitBranch.ReadOnlyRefuse;", StringComparison.Ordinal);
            int ded = body.IndexOf("if (dedicatedServer) return WorldProfileCommitBranch.DedicatedServerLegacyFallback;", StringComparison.Ordinal);
            int rtRo = body.IndexOf("if (runtimeReadOnly) return WorldProfileCommitBranch.ReadOnlyRefuse;", StringComparison.Ordinal);
            int noInit = body.IndexOf("if (!storeInitialized) return WorldProfileCommitBranch.NoWrite;", StringComparison.Ordinal);
            int srv = body.IndexOf("if (isServerProcess)", StringComparison.Ordinal);
            Assert.True(ro > 0 && ded > ro, "专用服短路点必须在 soulReadOnly 之后（只读仍压过一切）");
            Assert.True(rtRo > ded, "专用服短路点必须前移到 runtimeReadOnly 之前（专用服误起的通道只读不得挡住回落）");
            Assert.True(noInit > ded, "专用服短路点必须前移到 !storeInitialized 之前（客机 store 已初始化，原位置永远到不了）");
            Assert.True(noInit > rtRo && srv > noInit);
            // 旧「soulReadOnly || runtimeReadOnly」合并行不得再存在（否则 dedicated 插不到两者之间）
            Assert.DoesNotContain("if (soulReadOnly || runtimeReadOnly)", body);
        }

        [Fact]
        public void F5c_FallbackWritePoint_WarningOnceLatch_NoPurge()
        {
            string rt = Stripped("src", "WorldProfileRuntime.cs");
            string fallback = SourceLockKit.ExtractMethodBody(rt, "private static void SaveLegacyCharacterSideFallback(SoulState s)");
            Assert.Contains("Player player = s != null ? s.BoundPlayer : null;", fallback);
            Assert.Contains("if (player == null) return;", fallback);
            Assert.Contains("s.SaveTo(player.m_customData);", fallback);
            Assert.Contains("WarnDedicatedFallbackOnce();", fallback);
            // 不 Purge（专用服支不做 B4 老档清理）
            Assert.DoesNotContain("Purge", fallback);
            Assert.DoesNotContain("Purge", rt);
            Assert.DoesNotContain("LegacyCharacterPurgeRules", rt);
            string warn = SourceLockKit.ExtractMethodBody(rt, "private static void WarnDedicatedFallbackOnce()");
            Assert.Contains("if (s_dedicatedFallbackWarned) return;", warn);
            Assert.Contains("s_dedicatedFallbackWarned = true;", warn);
            Assert.Contains("DouluoPlugin.Log.LogWarning(", warn);
            Assert.Contains("专用服未启用世界档案，成长存角色本地（跟角色走，不跟世界走）；世界档案与 mutation 链在专用服不生效。", warn);
            Assert.True(warn.IndexOf("s_dedicatedFallbackWarned = true;", StringComparison.Ordinal)
                        < warn.IndexOf("LogWarning(", StringComparison.Ordinal));
            string reset = SourceLockKit.ExtractMethodBody(rt, "public static void ResetOnExitWorldState()");
            Assert.Contains("s_dedicatedFallbackWarned = false;", reset);
            // 回落写点在 Commit 专用服分支内调用（不是 default 分支），且★不发 mutation RPC（不调 OnClientCommit）
            string commit = SourceLockKit.ExtractMethodBody(rt, "public static void Commit(SoulState s)");
            int cs = commit.IndexOf("case WorldProfileCommitBranch.DedicatedServerLegacyFallback:", StringComparison.Ordinal);
            int sv = commit.IndexOf("SaveLegacyCharacterSideFallback(s);", StringComparison.Ordinal);
            int df = commit.IndexOf("default:", StringComparison.Ordinal);
            Assert.True(cs > 0 && sv > cs && df > sv, "回落写点必须在 DedicatedServerLegacyFallback 分支内、default 之前");
            string slice = commit.Substring(cs, df - cs);
            Assert.DoesNotContain("OnClientCommit", slice);
            Assert.DoesNotContain("WorldMutationRuntime", slice);
            Assert.DoesNotContain("OnClientCommit", fallback);
            Assert.DoesNotContain("WorldMutationRuntime", fallback);
            // OnClientCommit 全文件唯一调用点 = ClientOptimistic 分支（回落不得共享）
            Assert.Equal(1, CountOf(commit, "WorldMutationRuntime.OnClientCommit(s);"));
        }

        [Fact]
        public void F5c_D37_RegisteredInCodeComments_FutureDedicatedSupportMustRemoveFallback()
        {
            string rulesRaw = ReadSource("src", "Core", "WorldProfileRuntimeRules.cs");
            Assert.Contains("D37", rulesRaw);
            Assert.Contains("将来支持专用服（a 方案", rulesRaw);
            Assert.Contains("拆除", rulesRaw);
            string rtRaw = ReadSource("src", "WorldProfileRuntime.cs");
            Assert.Contains("D37", rtRaw);
            Assert.Contains("将来支持专用服（a 方案", rtRaw);
            Assert.Contains("DedicatedServerLegacyFallback", rtRaw);
        }

        [Fact]
        public void F5c_Predicate_MustNotUseIsCurrentServerDedicated_RegressionLock()
        {
            // 回归锁（2026-12-20 最小回退）：宿主判据方法体不得调用原版 IsCurrentServerDedicated()
            // （原版 ZNet.cs:2359-2372 在 P2P 客机恒 true）；整文件剥注释后也不得残留该调用。
            string rt = Stripped("src", "WorldProfileRuntime.cs");
            string pred = SourceLockKit.ExtractMethodBody(rt, "private static bool IsDedicatedServerContext()");
            Assert.DoesNotContain("IsCurrentServerDedicated", pred);
            Assert.DoesNotContain("IsCurrentServerDedicated", rt);
            // 新口径结构：IsServer() 与本地玩家两句必须都在（缺任一 ⇒ 要么单机被误判、要么客机/房主被误判）
            Assert.Contains("ZNet.instance.IsServer() && Player.m_localPlayer == null", pred);
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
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
    }
}
