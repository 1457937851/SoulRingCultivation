using System;

namespace DouluoDalu
{
    /// <summary>
    /// A3-2「卡住逃生兜底」的决策结果（宿主只负责执行副作用 + 提示）。
    /// </summary>
    public enum StuckEscapeAction
    {
        /// <summary>什么都不做。</summary>
        None = 0,

        /// <summary>判定卡住 ⇒ 立刻把胶囊再缩一档（进入逃生窗口）。</summary>
        BeginEscape = 1,

        /// <summary>
        /// 逃生语义消失（真身结束 / 上飞行 / 入水 / 挂载）⇒ 宿主**无条件**把胶囊写回本体尺寸，不做重叠探针。
        /// 此时玩家已经不在「可能钻进矮洞」的处境（或已不该再缩），探针反而会把缩小的胶囊留在真身之外。
        /// </summary>
        EndEscape = 2,

        /// <summary>
        /// 逃生窗口到期 ⇒ 宿主**先做重叠探针**（Physics 查询），再据此调
        /// <see cref="TrueBodyStuckEscapeRules.ConfirmRestore"/>（没重叠，写回）或
        /// <see cref="TrueBodyStuckEscapeRules.ExtendAfterBlocked"/>（有重叠，继续缩着）。
        /// 本状态下 Core 刻意**不清** Escaping/EscapeUntil：清早了宿主就没有「仍缩着」的语义可写了。
        /// </summary>
        TryRestore = 3,

        /// <summary>
        /// 连续 <see cref="TrueBodyStuckEscapeRules.MaxRestoreAttempts"/> 次探针都报重叠 ⇒
        /// 保持缩小直到真身结束（由 SkillSystem.EndTrueBody → TrueBodyCollider.Restore 收尾），并告警一次。
        /// </summary>
        GiveUpShrunk = 4
    }

    /// <summary>
    /// 卡住逃生的计时状态（纯数据；宿主持有一份，Core 每帧返回下一份）。
    /// </summary>
    public struct StuckEscapeState
    {
        /// <summary>已累计的「按住方向键但几乎没动」秒数。</summary>
        public float StuckSeconds;

        /// <summary>逃生窗口结束时刻（Time.time 口径）。</summary>
        public float EscapeUntil;

        /// <summary>防抖冷却结束时刻（Time.time 口径）：脱困后短时间内不再触发。</summary>
        public float CooldownUntil;

        /// <summary>当前是否处于逃生窗口内（宿主据此决定写「缩过的」还是「本体尺寸」的胶囊）。</summary>
        public bool Escaping;

        /// <summary>
        /// 本轮逃生里「回弹被重叠检测拒绝」的累计次数（达到上限即放弃回弹，见
        /// <see cref="TrueBodyStuckEscapeRules.MaxRestoreAttempts"/>）。
        /// </summary>
        public int BlockedAttempts;

        /// <summary>空状态（无真身态 / 换世界时整体复位）。</summary>
        public static StuckEscapeState Fresh
        {
            get { return default(StuckEscapeState); }
        }
    }

    /// <summary>
    /// A3-2 卡住逃生判定唯一真源（需求真源 .scratch/truebody-v1/requirements.md §A3：
    /// 「真身期内，玩家持续按住方向输入但水平位移约等于 0 达到阈值（建议 2 秒）⇒ 判定卡住」，
    /// 且「**回弹前必须 Physics.CheckCapsule 重叠检测，不得无条件写回**」）。
    ///
    /// 为什么抽成 Core 纯函数：宿主只提供「输入 / 水平速度 / 时间」三个观测量 + 一次物理探针的布尔结果，
    /// 阈值、累计、窗口、重试、放弃全是可离线断言的数值口径——宿主里内联只能靠文本锁，挡不住「阈值改成 20 秒」这类变异。
    ///
    /// 口径明细：
    ///   - 「按住方向输入」判据交给宿主（<c>Character.GetMoveDir()</c> 的平方模长 ≥ <see cref="MinMoveInputSqr"/>），
    ///     Core 只吃布尔；
    ///   - 「水平位移约等于 0」用**水平速度**（米/秒）而不是逐帧位移：逐帧位移随帧率漂移，
    ///     速度阈值 <see cref="MinMoveSpeed"/> 与帧率无关（原版步行 ≈4.5m/s、冲刺 ≈13m/s，0.3m/s 只可能是被卡）；
    ///   - 卡帧/读条跳帧（dt &gt; <see cref="MaxFrameDeltaSeconds"/>）不累计也不清零——既不许一次 5s 跳帧就触发，
    ///     也不许把已经积累的 1.9s 白白清掉；
    ///   - 逃生窗口 <see cref="EscapeHoldSeconds"/> 结束后**不再无条件回弹**：宿主先探针，没重叠才写回
    ///     （<see cref="ConfirmRestore"/>），有重叠就延长窗口再试（<see cref="ExtendAfterBlocked"/>），
    ///     连续 <see cref="MaxRestoreAttempts"/> 次都重叠则保持缩小到真身结束（<see cref="StuckEscapeAction.GiveUpShrunk"/>）；
    ///   - 回弹成功后进入 <see cref="EscapeCooldownSeconds"/> 防抖，避免「缩小 → 仍被卡 → 反复触发」的抖动循环与提示刷屏。
    /// </summary>
    public static class TrueBodyStuckEscapeRules
    {
        /// <summary>「按住方向键却不动」累计到该秒数即判定卡住（需求建议 2 秒）。</summary>
        public const float StuckThresholdSeconds = 2f;

        /// <summary>逃生窗口时长：胶囊缩着多久后尝试回弹（回弹前要过重叠探针）。</summary>
        public const float EscapeHoldSeconds = 0.8f;

        /// <summary>防抖冷却：脱困后这段时间内不再重复触发（含提示）。</summary>
        public const float EscapeCooldownSeconds = 4f;

        /// <summary>
        /// 回弹被重叠检测拒绝的最大次数：每次拒绝把逃生窗口再延长 <see cref="EscapeHoldSeconds"/> 秒重试，
        /// 达到上限（≈ 额外 2.4s）就放弃回弹、保持缩小到真身结束（防「探针一直报重叠 ⇒ 缩着小胶囊直到服务器关服」）。
        /// </summary>
        public const int MaxRestoreAttempts = 3;

        /// <summary>低于该水平速度视为「没在动」（米/秒）。</summary>
        public const float MinMoveSpeed = 0.3f;

        /// <summary>超过该帧时长视为卡帧/读条跳帧，本帧不参与累计。</summary>
        public const float MaxFrameDeltaSeconds = 0.25f;

        /// <summary>方向输入判据：<c>GetMoveDir().sqrMagnitude</c> 大于该值即「按着方向键」。</summary>
        public const float MinMoveInputSqr = 0.01f;

        /// <summary>逃生触发时给玩家的中文提示（单一真源，宿主只 ShowMsg）。</summary>
        public const string PlayerMessage = "真身期疑似被卡住，已临时缩小碰撞体帮你脱困";

        /// <summary>
        /// 放弃回弹（<see cref="StuckEscapeAction.GiveUpShrunk"/>）时给玩家的中文提示（R2-4）。
        /// 此时胶囊会缩着直到真身结束（最长约 297s），命中距离与体型都会变小——不提示的话
        /// 玩家会当成「真身变弱了」的 bug 报上来。
        /// </summary>
        public const string GiveUpMessage = "周围太挤，碰撞体保持缩小直到真身结束";

        /// <summary>
        /// 推进一帧。
        /// </summary>
        /// <param name="state">上一帧状态。</param>
        /// <param name="now">当前时间（Time.time 口径，秒）。</param>
        /// <param name="dt">本帧时长（Time.deltaTime，秒）。</param>
        /// <param name="canEscape">
        /// 是否处于「可逃生」语义（真身活跃 且 非飞行/非游泳/非载具挂载）。为 false 时整体复位；
        /// 若上一帧还在逃生窗口内，返回 <see cref="StuckEscapeAction.EndEscape"/> 让宿主把胶囊写回本体尺寸。
        /// </param>
        /// <param name="hasMoveInput">玩家是否按住方向输入（宿主读 <c>GetMoveDir()</c>）。</param>
        /// <param name="horizontalSpeed">本帧水平速度（米/秒，宿主用位移/dt 算）。</param>
        /// <param name="next">下一帧状态（永远被赋值）。</param>
        public static StuckEscapeAction Step(
            StuckEscapeState state, float now, float dt,
            bool canEscape, bool hasMoveInput, float horizontalSpeed,
            out StuckEscapeState next)
        {
            next = state;

            if (!canEscape)
            {
                // 离开真身/上飞行/入水：状态整体复位；正在逃生则要求宿主立刻把胶囊写回（不能留着缩小的胶囊跨真身）
                bool wasEscaping = state.Escaping;
                next = StuckEscapeState.Fresh;
                return wasEscaping ? StuckEscapeAction.EndEscape : StuckEscapeAction.None;
            }

            if (!TrueBodyColliderRules.IsFinite(now) || !TrueBodyColliderRules.IsFinite(dt) || dt <= 0f)
            {
                // 时间脏数据：本帧不推进（保持原状态），绝不拿 NaN 去累计
                return StuckEscapeAction.None;
            }

            if (state.Escaping)
            {
                // 窗口内：继续缩着
                if (now < state.EscapeUntil) return StuckEscapeAction.None;
                // 窗口到期：**不在这里回弹**——宿主必须先用物理探针确认目标胶囊不会插进地形，再回报结果。
                // 状态刻意保持 Escaping=true + EscapeUntil 已过期，避免宿主漏调确认函数时「静默留在缩小态」。
                return StuckEscapeAction.TryRestore;
            }

            if (now < state.CooldownUntil)
            {
                // 防抖窗口内：不累计（否则冷却一过就立刻二次触发）
                next.StuckSeconds = 0f;
                return StuckEscapeAction.None;
            }

            if (!hasMoveInput)
            {
                next.StuckSeconds = 0f;
                return StuckEscapeAction.None;
            }

            if (!TrueBodyColliderRules.IsFinite(horizontalSpeed))
            {
                // 速度不可信（NaN/Inf）⇒ 不累计：宁可不脱困，也不能凭脏数据把胶囊乱缩
                return StuckEscapeAction.None;
            }

            if (dt > MaxFrameDeltaSeconds)
            {
                // 卡帧/读条跳帧：本帧既不累计也不清零
                return StuckEscapeAction.None;
            }

            if (horizontalSpeed >= MinMoveSpeed)
            {
                next.StuckSeconds = 0f;
                return StuckEscapeAction.None;
            }

            next.StuckSeconds = state.StuckSeconds + dt;
            if (next.StuckSeconds < StuckThresholdSeconds) return StuckEscapeAction.None;

            next.StuckSeconds = 0f;
            next.Escaping = true;
            next.EscapeUntil = now + EscapeHoldSeconds;
            next.BlockedAttempts = 0;
            return StuckEscapeAction.BeginEscape;
        }

        /// <summary>
        /// 探针说「目标胶囊与几何体不重叠」⇒ 允许回弹：清逃生态 + 进入防抖冷却。
        /// 幂等：不在逃生窗口内时返回 <see cref="StuckEscapeAction.None"/>、状态不变。
        /// </summary>
        public static StuckEscapeAction ConfirmRestore(StuckEscapeState state, float now, out StuckEscapeState next)
        {
            next = state;
            if (!state.Escaping) return StuckEscapeAction.None;

            next.Escaping = false;
            next.EscapeUntil = 0f;
            next.StuckSeconds = 0f;
            next.BlockedAttempts = 0;
            next.CooldownUntil = TrueBodyColliderRules.IsFinite(now) ? now + EscapeCooldownSeconds : state.CooldownUntil;
            return StuckEscapeAction.EndEscape;
        }

        /// <summary>
        /// 探针说「目标胶囊与几何体重叠」⇒ 不回弹：延长窗口再试；连续
        /// <see cref="MaxRestoreAttempts"/> 次失败则放弃回弹（保持缩小，<c>EscapeUntil = +∞</c>）。
        /// </summary>
        /// <param name="attempts">已经累计的失败次数（宿主只用于日志）。</param>
        public static StuckEscapeAction ExtendAfterBlocked(
            StuckEscapeState state, float now, out StuckEscapeState next, out int attempts)
        {
            next = state;
            attempts = state.BlockedAttempts;
            if (!state.Escaping) return StuckEscapeAction.None;

            attempts = state.BlockedAttempts + 1;
            next.BlockedAttempts = attempts;

            if (attempts >= MaxRestoreAttempts)
            {
                // 兜底：放弃回弹，保持缩小直到真身结束（EndTrueBody → TrueBodyCollider.Restore 会写回原值）
                next.EscapeUntil = float.PositiveInfinity;
                return StuckEscapeAction.GiveUpShrunk;
            }

            next.EscapeUntil = TrueBodyColliderRules.IsFinite(now) ? now + EscapeHoldSeconds : state.EscapeUntil;
            return StuckEscapeAction.None;
        }

        /// <summary>
        /// 宿主自检「当前是否该写缩小的胶囊」（= 状态说在逃生窗口内**且**窗口没过）。
        /// 逃生窗口的收尾统一由 <see cref="Step"/> 返回 <see cref="StuckEscapeAction.TryRestore"/>
        /// 后再经 <see cref="ConfirmRestore"/> / <see cref="ExtendAfterBlocked"/> 驱动；
        /// 本函数只服务于「缩放中途刷新（RefreshScale）」这种非逐帧路径，防止它在逃生窗口内把胶囊写回本体尺寸。
        /// </summary>
        public static bool IsEscapingAt(StuckEscapeState state, float now)
        {
            return state.Escaping && TrueBodyColliderRules.IsFinite(now) && now < state.EscapeUntil;
        }
    }
}
