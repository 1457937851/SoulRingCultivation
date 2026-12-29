using System;

namespace DouluoDalu
{
    /// <summary>
    /// 「真身结束但回弹受阻」的待还原轮询决策（宿主只执行副作用 + 提示）。
    /// </summary>
    public enum RestorePendingAction
    {
        /// <summary>无待还原标记（或时间数据脏到无法判定）⇒ 什么都不做。</summary>
        None = 0,

        /// <summary>目标胶囊仍与几何体重叠 ⇒ 继续保持缩小态，下一帧再探。</summary>
        WaitRetry = 1,

        /// <summary>探针放行 ⇒ 立即写回本体原值并清掉待还原标记。</summary>
        Restore = 2,

        /// <summary>超过 <see cref="TrueBodyRestorePendingRules.MaxWaitSeconds"/> ⇒ **无条件**写回原值（宁可被推一下）。</summary>
        ForceRestore = 3
    }

    /// <summary>
    /// 待还原计时状态（纯数据；宿主持有一份，Core 每次返回下一份）。
    /// </summary>
    public struct RestorePendingState
    {
        /// <summary>是否处于「真身已结束、胶囊仍缩着等回弹」状态。</summary>
        public bool Pending;

        /// <summary>强制写回的截止时刻（Time.time 口径）；到点无论探针结果如何都写回。</summary>
        public float Deadline;

        /// <summary>已经重试的次数（宿主只用于日志）。</summary>
        public int Attempts;

        public static RestorePendingState Fresh
        {
            get { return default(RestorePendingState); }
        }
    }

    /// <summary>
    /// 真身结束时「延迟写回 + 超时兜底」的唯一真源（需求 §A3 的 R2-3 补正）。
    ///
    /// 病灶：`EndTrueBody` 一结束就把胶囊写回本体尺寸。若玩家此刻正在矮洞/窄缝里（逃生缩小态，
    /// 世界高 ≈1.02m / 半径 ≈0.27m），世界胶囊会一步从 1.02m 跳到 1.85m —— PhysX 去穿透可能
    /// 把玩家弹飞、挤进地形或穿墙。
    ///
    /// 口径：
    ///   - **先探针再写回**：目标胶囊与静态几何重叠 ⇒ 保持缩小态，每帧重试；
    ///   - **超时兜底**：最多等 <see cref="MaxWaitSeconds"/> 秒，到点无论如何写回（宁可被推一下，
    ///     不能永远缩着——一直缩着会让命中距离与 AI 瞄准长期偏小，玩家会当 bug 报）；
    ///   - **重复进入不延长**：<see cref="Begin"/> 在已有待还原标记时保留原截止时刻，
    ///     否则连续受阻会把 5s 上限无限顺延；
    ///   - 时间数据脏（NaN/Inf）时本帧不判定也不清标记：绝不因脏数据在错误时刻强行写回。
    /// </summary>
    public static class TrueBodyRestorePendingRules
    {
        /// <summary>待还原最长等待秒数，到点强制写回。</summary>
        public const float MaxWaitSeconds = 5f;

        /// <summary>进入待还原态。已有标记时**保留原截止时刻**（不延长上限）。</summary>
        public static RestorePendingState Begin(RestorePendingState current, float now)
        {
            if (current.Pending) return current;

            var next = new RestorePendingState { Pending = true, Attempts = 0 };
            // 时间脏数据 ⇒ 截止时刻落到 0（一旦时间恢复有限，第一次 Step 就会立刻强制写回），
            // 绝不把 Deadline 设成 +∞ 造成「永远缩着没人收尾」
            next.Deadline = TrueBodyColliderRules.IsFinite(now) ? now + MaxWaitSeconds : 0f;
            return next;
        }

        /// <summary>清掉待还原标记（探针放行后 / 真身重新开启 / 换世界 / 账本作废时）。</summary>
        public static RestorePendingState Cancel()
        {
            return RestorePendingState.Fresh;
        }

        /// <summary>是否处于待还原态。</summary>
        public static bool IsPendingAt(RestorePendingState state)
        {
            return state.Pending;
        }

        /// <summary>剩余等待秒数（宿主可用于日志/自检；非待还原返 0）。</summary>
        public static float RemainingSeconds(RestorePendingState state, float now)
        {
            if (!state.Pending || !TrueBodyColliderRules.IsFinite(now)) return 0f;
            float left = state.Deadline - now;
            return left > 0f ? left : 0f;
        }

        /// <summary>
        /// 推进一帧。
        /// </summary>
        /// <param name="state">上一帧状态。</param>
        /// <param name="now">当前时间（Time.time 口径）。</param>
        /// <param name="targetBlocked">宿主探针结果：目标胶囊（本体尺寸）是否与静态几何体重叠。</param>
        /// <param name="next">下一帧状态（永远被赋值）。</param>
        public static RestorePendingAction Step(
            RestorePendingState state, float now, bool targetBlocked, out RestorePendingState next)
        {
            next = state;
            if (!state.Pending) return RestorePendingAction.None;

            if (!TrueBodyColliderRules.IsFinite(now))
            {
                // 时间脏数据：本帧不判定（既不强写也不过期），等时间恢复
                return RestorePendingAction.None;
            }

            if (!targetBlocked)
            {
                next = RestorePendingState.Fresh;
                return RestorePendingAction.Restore;
            }

            next.Attempts = state.Attempts + 1;

            if (now >= state.Deadline)
            {
                next = RestorePendingState.Fresh;
                return RestorePendingAction.ForceRestore;
            }

            return RestorePendingAction.WaitRetry;
        }
    }
}
