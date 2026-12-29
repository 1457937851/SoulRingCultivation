using System;

namespace DouluoDalu
{
    // ============================================================================================
    // B4（2026-12-18，mp-world-store spec §4.4 / §2.4 / §2.6）：SoulState.Save() 写点三分支路由纯判据。
    // 宿主 src/WorldProfileRuntime.cs 只把运行期事实喂进来、按结果落到目标字典（服务器档案工作字典 /
    // 客机乐观副本 / 只读拒写 / 无世界不写）；判据本体在此，零 Unity / BepInEx 依赖 ⇒ 离线 xUnit 穷举。
    // 真源口径：
    //   · 只读拒写：SoulState.IsReadOnly 或运行期只读（云端/损坏/EnsureWorld 失败/客机通道异常）⇒ 什么都不写；
    //   · 服务器支：store 已初始化且本进程为服务器进程（含单人/房主本机玩家）⇒ 写世界档案条目 Data + 标脏；
    //   · 客机支：store 已初始化且非服务器进程 ⇒ 写客机本地乐观副本（B5 起在此组 mutation 发 RPC）；
    //   · 无世界支：store 未初始化 / 服务器支缺档案键或缺档案条目 / 不可写 ⇒ 什么都不写（日志一次，不刷）。
    // ============================================================================================

    /// <summary>一次 <see cref="WorldProfileRuntimeRules.DecideCommitBranch"/> 的路由结果。</summary>
    public enum WorldProfileCommitBranch
    {
        /// <summary>只读拒写（SoulState.IsReadOnly 或运行期只读）。</summary>
        ReadOnlyRefuse = 0,
        /// <summary>服务器支：写入世界档案条目的工作字典（entry.Data）并标脏。</summary>
        ServerProfile = 1,
        /// <summary>客机支：写入客机本地乐观副本（不写角色侧文件）。</summary>
        ClientOptimistic = 2,
        /// <summary>无世界支 / 缺档案 / 不可写：什么都不写。</summary>
        NoWrite = 3,
        /// <summary>
        /// F-5(c)（issue 28 / D37，2026-12-19 尘拍；2026-12-20 尘拍板最小回退）：「专用服语境」（宿主喂的
        /// <paramref name="dedicatedServer"/>）⇒ 回落角色侧存档字典（m_customData，1.0.x 口径）。
        /// 仅一情形：专用服进程本身（headless：服务器进程且无本地玩家，防御性保留）。
        /// ★原情形 ②「mod 客机连专用服（!IsServer() ∧ IsCurrentServerDedicated()）」已撤销：原版
        /// IsCurrentServerDedicated() 在 P2P 客机恒 true（服务器 peer 的 m_characterID 从不赋值），会把所有普通 P2P 客机
        /// 误判成专用服语境（成长不落盘、重进变新人）⇒ 禁止用于客机判定；将来做专用服支持按新口径同步本注释/锁。
        /// 短路点在 <paramref name="soulReadOnly"/> 之后、<paramref name="runtimeReadOnly"/> 与 storeInitialized 之前：
        /// · 客机连专用服时 store 已初始化（EnsureWorld 先置 s_initialized=true 再「非服务器」返回）⇒ 原放在 !storeInitialized 内永远到不了；
        /// · 专用服上 4 条 world RPC 从未注册 ⇒ 客机 mutation 必然超时⇒连续 3 次⇒MarkClientChannelReadOnly（runtimeReadOnly）误触发，
        ///   若让 runtimeReadOnly 优先会挡住回落。
        /// ★将来支持专用服（a 方案，D37 已记账）：实现时本分支须与宿主回落写点一并拆除。
        /// </summary>
        DedicatedServerLegacyFallback = 4
    }

    public static class WorldProfileRuntimeRules
    {
        /// <summary>
        /// 写点三分支判据（纯函数，穷举可测）——实际分支顺序（F-5(c) 修正后）：
        /// <list type="number">
        /// <item><paramref name="soulReadOnly"/> ⇒ ReadOnlyRefuse（角色侧保护优先，压过一切含专用服回落）；</item>
        /// <item><paramref name="dedicatedServer"/>（宿主喂「专用服语境」：Core 不碰 ZNet/Player）⇒ DedicatedServerLegacyFallback
        /// （★前移到 runtimeReadOnly 与 storeInitialized 之前，理由见枚举值注释）；</item>
        /// <item><paramref name="runtimeReadOnly"/> ⇒ ReadOnlyRefuse（保持既有的在 !storeInitialized 之前：旧用例锁死，语义不变）；</item>
        /// <item>store 未初始化 ⇒ NoWrite（无世界支；单人/房主 EnsureWorld 时序未到，等下一帧）；</item>
        /// <item>服务器进程：不可写 / 无档案键 / 档案条目不存在 ⇒ NoWrite；否则 ServerProfile；</item>
        /// <item>非服务器进程（客机，正常 P2P 客机 dedicatedServer=false）⇒ ClientOptimistic。</item>
        /// </list>
        /// <paramref name="dedicatedServer"/> 默认为 false（既有调用/测试 13 行 Theory + 2 Fact 语义逐字不变）。
        /// ★将来支持专用服（a 方案，D37）时须拆除 DedicatedServerLegacyFallback 分支。
        /// </summary>
        public static WorldProfileCommitBranch DecideCommitBranch(
            bool soulReadOnly,
            bool runtimeReadOnly,
            bool storeInitialized,
            bool isServerProcess,
            bool serverWritable,
            bool hasProfileKey,
            bool profileExists,
            bool dedicatedServer = false)
        {
            if (soulReadOnly) return WorldProfileCommitBranch.ReadOnlyRefuse;
            // F-5(c)：专用服语境短路点（必须在 runtimeReadOnly 与 storeInitialized 之前，见枚举值注释）。
            if (dedicatedServer) return WorldProfileCommitBranch.DedicatedServerLegacyFallback;
            if (runtimeReadOnly) return WorldProfileCommitBranch.ReadOnlyRefuse;
            if (!storeInitialized) return WorldProfileCommitBranch.NoWrite;
            if (isServerProcess)
            {
                if (!serverWritable || !hasProfileKey || !profileExists) return WorldProfileCommitBranch.NoWrite;
                return WorldProfileCommitBranch.ServerProfile;
            }
            return WorldProfileCommitBranch.ClientOptimistic;
        }

        /// <summary>
        /// F-3 客机补全（issue 28 / D35，2026-12-20 尘拍板）：客机进世界是否补弹退化身份提示（纯判据，离线可测）。
        /// 房主/服务器进程走 <c>DouluoDalu.cs</c> <c>SoulState.Ensure</c> 原路径（<c>!id.Trusted</c>），不经过本判据；
        /// 客机在收到房主 <c>ProfileSync ok</c> 并应用（<paramref name="synced"/>）之后、进世界玩家就绪（<paramref name="playerReady"/>）
        /// 且本地身份已解析且不可信（<paramref name="identityResolved"/> ∧ !<paramref name="identityTrusted"/>）、且尚未弹过
        /// （<paramref name="alreadyShown"/>）时返回 true。语义：
        /// <list type="bullet">
        /// <item>非服务器进程（<c>!isServerProcess</c>）∧ 已同步 ∧ 玩家就绪 ∧ 身份已解析且不可信 ∧ 未弹过。</item>
        /// </list>
        /// 不碰 ZNet/Player/MessageHud（宿主层喂事实）；一次性闩与退世界复位由宿主 <see cref="WorldProfileRuntime.NotifyDegradedOnce"/> 承担。
        /// </summary>
        public static bool ShouldNotifyDegradedClient(
            bool isServerProcess,
            bool synced,
            bool playerReady,
            bool identityResolved,
            bool identityTrusted,
            bool alreadyShown)
        {
            if (isServerProcess) return false;
            if (!synced) return false;
            if (!playerReady) return false;
            if (!identityResolved) return false;
            if (identityTrusted) return false;
            if (alreadyShown) return false;
            return true;
        }
    }
}
