using Xunit;

namespace DouluoDalu.Tests
{
    // B4（mp-world-store spec §4.4 / §8-B4）：写点三分支路由纯判据 WorldProfileRuntimeRules.DecideCommitBranch 直测。
    // 宿主 WorldProfileRuntime.Commit 只喂事实并按结果落目标字典；判据本体在 Core，离线穷举。
    public sealed class WorldProfileRuntimeRulesTests
    {
        [Theory]
        // 只读拒写：SoulState.IsReadOnly 或运行期只读（云端/损坏/EnsureWorld 失败/客机通道异常）均拒写。
        [InlineData(true, false, true, true, true, true, true, WorldProfileCommitBranch.ReadOnlyRefuse)]
        [InlineData(false, true, true, true, true, true, true, WorldProfileCommitBranch.ReadOnlyRefuse)]
        [InlineData(true, true, true, true, true, true, true, WorldProfileCommitBranch.ReadOnlyRefuse)]
        [InlineData(true, false, false, false, false, false, false, WorldProfileCommitBranch.ReadOnlyRefuse)]
        // 无世界支：store 未初始化 ⇒ 任何形态都不写（不进角色侧、不进乐观副本）。
        [InlineData(false, false, false, true, true, true, true, WorldProfileCommitBranch.NoWrite)]
        [InlineData(false, false, false, false, true, true, true, WorldProfileCommitBranch.NoWrite)]
        // 服务器支：store 已初始化且服务器进程 + 可写 + 有档案键 + 档案条目存在 ⇒ 写世界档案工作字典。
        [InlineData(false, false, true, true, true, true, true, WorldProfileCommitBranch.ServerProfile)]
        // 服务器支缺任一前置（不可写/无键/档案不存在）⇒ NoWrite（绝不回落角色侧）。
        [InlineData(false, false, true, true, false, true, true, WorldProfileCommitBranch.NoWrite)]
        [InlineData(false, false, true, true, true, false, true, WorldProfileCommitBranch.NoWrite)]
        [InlineData(false, false, true, true, true, true, false, WorldProfileCommitBranch.NoWrite)]
        [InlineData(false, false, true, true, false, false, false, WorldProfileCommitBranch.NoWrite)]
        // 客机支：store 已初始化且非服务器进程 ⇒ 写客机乐观副本（不需要服务器档案键/可写）。
        [InlineData(false, false, true, false, false, false, false, WorldProfileCommitBranch.ClientOptimistic)]
        [InlineData(false, false, true, false, true, true, true, WorldProfileCommitBranch.ClientOptimistic)]
        public void DecideCommitBranch_Matrix(
            bool soulReadOnly, bool runtimeReadOnly, bool storeInitialized, bool isServerProcess,
            bool serverWritable, bool hasProfileKey, bool profileExists,
            WorldProfileCommitBranch expected)
        {
            Assert.Equal(expected, WorldProfileRuntimeRules.DecideCommitBranch(
                soulReadOnly, runtimeReadOnly, storeInitialized, isServerProcess,
                serverWritable, hasProfileKey, profileExists));
        }

        [Fact]
        public void DecideCommitBranch_ReadOnlyBeatsEverything_IncludingClientAndNoWorld()
        {
            Assert.Equal(WorldProfileCommitBranch.ReadOnlyRefuse,
                WorldProfileRuntimeRules.DecideCommitBranch(false, true, true, false, true, true, true));
            Assert.Equal(WorldProfileCommitBranch.ReadOnlyRefuse,
                WorldProfileRuntimeRules.DecideCommitBranch(false, true, false, false, false, false, false));
        }

        [Fact]
        public void DecideCommitBranch_ServerNeverFallsBackToClientOptimistic()
        {
            // 服务器进程缺档案键/不可写时必须是 NoWrite，绝不能落到 ClientOptimistic 或角色侧。
            Assert.Equal(WorldProfileCommitBranch.NoWrite,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, true, true, false, false));
            Assert.Equal(WorldProfileCommitBranch.NoWrite,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, true, false, true, true));
        }

        // ---------------- F-5(c)（issue 28 / D37；2026-12-19 按施工上报修正）：专用服语境回落角色侧 ----------------
        // 方计（D37(c) 口径）：① soulReadOnly ⇒ ReadOnlyRefuse；② dedicatedServer ⇒ DedicatedServerLegacyFallback（前移到
        // runtimeReadOnly 与 storeInitialized 之前）；③ runtimeReadOnly ⇒ ReadOnlyRefuse；④ !storeInitialized ⇒ NoWrite；…

        [Fact]
        public void DecideCommitBranch_DedicatedServerContext_BothPaths_FallBackToLegacyCharacterSide()
        {
            // 情形②（mod 客机连专用服）：store 已初始化 ∧ 非服务器进程 ∧ dedicated=true ⇒ 仍回落
            // （客机 EnsureWorld 先置 s_initialized=true 再「非服务器」返回 ⇒ 前移后这条才够得着）
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, false, false, false, false, true));
            // 情形①（专用服进程本身）：store 未初始化 ∧ dedicated=true ⇒ 回落（不再是 NoWrite）
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, false, false, false, false, false, true));
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, false, true, true, true, true, true));
            // 即使服务器支已可写（storeInit ∧ isServerProcess ∧ 可写）但 dedicated=true ⇒ 仍回落（短路点无条件前移）
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, true, true, true, true, true));
        }

        [Fact]
        public void DecideCommitBranch_DedicatedBeatsRuntimeReadOnly_ButSoulReadOnlyStillBeatsDedicated()
        {
            // runtimeReadOnly（专用服上因 mutation 超时误触发）不得挡住回落：dedicated 必须排在 runtimeReadOnly 之前
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, true, true, false, false, false, false, true));
            Assert.Equal(WorldProfileCommitBranch.DedicatedServerLegacyFallback,
                WorldProfileRuntimeRules.DecideCommitBranch(false, true, false, false, false, false, false, true));
            // 但角色侧自身的 soulReadOnly（如存档版本过高）仍压过专用服回落（不往只读角色存盘）
            Assert.Equal(WorldProfileCommitBranch.ReadOnlyRefuse,
                WorldProfileRuntimeRules.DecideCommitBranch(true, false, true, false, false, false, false, true));
            Assert.Equal(WorldProfileCommitBranch.ReadOnlyRefuse,
                WorldProfileRuntimeRules.DecideCommitBranch(true, true, false, false, false, false, false, true));
        }

        [Fact]
        public void DecideCommitBranch_NonDedicated_Unchanged_ClientOptimisticHostServerProfileNoWrite()
        {
            // ★防误伤主场景：正常 P2P 客机（store 已初始化 ∧ 非服务器 ∧ dedicated=false）⇒ 必须仍 ClientOptimistic
            Assert.Equal(WorldProfileCommitBranch.ClientOptimistic,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, false, false, false, false, false));
            Assert.Equal(WorldProfileCommitBranch.ClientOptimistic,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, false, true, true, true));
            // 单人/房主：ServerProfile 不变
            Assert.Equal(WorldProfileCommitBranch.ServerProfile,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, true, true, true, true, true, false));
            // 非专用服且 store 未初始化（单机/房主 EnsureWorld 时序未到）⇒ 仍 NoWrite
            Assert.Equal(WorldProfileCommitBranch.NoWrite,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, false, false, false, false, false, false));
            Assert.Equal(WorldProfileCommitBranch.NoWrite,
                WorldProfileRuntimeRules.DecideCommitBranch(false, false, false, true, true, true, true, false));
            // 非专用服时 runtimeReadOnly 仍压过 ClientOptimistic/NoWrite（旧语义不变）
            Assert.Equal(WorldProfileCommitBranch.ReadOnlyRefuse,
                WorldProfileRuntimeRules.DecideCommitBranch(false, true, true, false, false, false, false, false));
        }

        // ---------------- F-3 客机补全（issue 28 / D35，2026-12-20）：客机退化提示纯判据直测 ----------------

        [Fact]
        public void ShouldNotifyDegradedClient_OnlyClient_Synced_Ready_Untrusted_NotShown()
        {
            // 客机 untrusted 弹一次（唯一返回 true 的组合）
            Assert.True(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, true, true, false, false));
            // 客机 trusted 不弹
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, true, true, true, false));
        }

        [Fact]
        public void ShouldNotifyDegradedClient_ServerOrNotSyncedOrNotReady_OrResolvedMissing_OrAlreadyShown_AreAllFalse()
        {
            // 房主/服务器进程不弹（客机专用判据）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(true, true, true, true, false, false));
            // 未同步不弹（还没收到房主 ProfileSync ok）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, false, true, true, false, false));
            // 玩家未就绪不弹（还在加载画面，避免弹丢）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, false, true, false, false));
            // 身份未解析不弹（Resolved=false）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, true, false, false, false));
            // 已弹过不弹（一次性闩）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, true, true, false, true));
        }

        [Fact]
        public void ShouldNotifyDegradedClient_AlreadyShownBeatsEverything_ServerBeatsEverything()
        {
            // 已弹过：即便所有前置都满足也不弹
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(false, true, true, true, false, true));
            // 房主：即便 untrusted 也不走客机判据（房主原路径在 DouluoDalu.cs，不经过本函数）
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(true, true, true, true, false, false));
            Assert.False(WorldProfileRuntimeRules.ShouldNotifyDegradedClient(true, false, false, false, false, false));
        }
    }
}
