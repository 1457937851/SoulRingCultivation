using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 引导状态机（纯核心层，零 Unity / BepInEx 引用）
    //   Idle ──Begin──▶ Channeling ──到期/魂力耗尽/提前结算/松手结算──▶ Finished
    //                        └────────右键 / Esc / 翻滚──────────────▶ Finished(Cancel)
    // 复用而不是重写：按下判定走 ChannelInputRules.DecidePress，
    // 取消优先级走 ChannelInputRules.ShouldCancel，松手判定走 ChannelHoldTracker。
    // 本类只在外面加「到期 / 魂力耗尽 / 周期命中」这三种新转换。
    // ============================================================================================

    /// <summary>引导生命周期。</summary>
    public enum SkillChannelState
    {
        Idle,
        Channeling,
        Finished
    }

    /// <summary>一次状态机步进的动作结果。</summary>
    public enum SkillChannelAction
    {
        /// <summary>本帧无状态变化（继续引导）。</summary>
        None,
        /// <summary>当前没有引导，宿主可以调 <see cref="SkillChannelStateMachine.Begin"/> 开始。</summary>
        Begin,
        /// <summary>仍在 0.4 秒防误触窗口内：忽略这次按下，引导继续。</summary>
        IgnoreGuard,
        /// <summary>已过防误触窗口：同一槽位再按 = 提前结算。</summary>
        SettleEarly,
        /// <summary>到了周期命中点：本帧应结算一次脉冲伤害。</summary>
        HitTick,
        /// <summary>到达最大维持时长，正常结束。</summary>
        ExpireSettle,
        /// <summary>魂力耗尽，强制结束。</summary>
        OutOfSpiritSettle,
        /// <summary>玩家主动取消（右键 / Esc / 翻滚）。</summary>
        Cancel
    }

    /// <summary>取消原因；仅供 trace 与端内断言使用。</summary>
    public enum SkillChannelCancelReason
    {
        None,
        RightClick,
        Escape,
        Dodge
    }

    /// <summary>一次 <see cref="SkillChannelStateMachine.Tick"/> 的输出（不可变快照）。</summary>
    public sealed class SkillChannelTick
    {
        public readonly SkillChannelState State;
        public readonly SkillChannelAction Action;
        public readonly SkillChannelCancelReason CancelReason;
        /// <summary>本帧之后是否仍锁移动（= 仍在引导 && LockMove 开关打开）。</summary>
        public readonly bool IsMovementLocked;
        /// <summary>本帧是否发出了一次周期命中。</summary>
        public readonly bool EmittedHit;
        /// <summary>本帧是否结束了引导（到期 / 魂力耗尽 / 取消）。</summary>
        public readonly bool Settled;
        /// <summary>累计发出的周期命中次数（1 起；未命中为 0）。</summary>
        public readonly int TickIndex;
        /// <summary>本帧结束时已引导的秒数。</summary>
        public readonly float Elapsed;

        public SkillChannelTick(
            SkillChannelState state,
            SkillChannelAction action,
            SkillChannelCancelReason cancelReason,
            bool isMovementLocked,
            bool emittedHit,
            bool settled,
            int tickIndex,
            float elapsed)
        {
            State = state;
            Action = action;
            CancelReason = cancelReason;
            IsMovementLocked = isMovementLocked;
            EmittedHit = emittedHit;
            Settled = settled;
            TickIndex = tickIndex;
            Elapsed = elapsed;
        }
    }

    /// <summary>
    /// 引导技状态机。宿主每帧把时间增量、当前魂力与取消键状态喂进来，
    /// 拿到的 <see cref="SkillChannelTick"/> 直接决定这一帧做什么。
    /// </summary>
    public sealed class SkillChannelStateMachine
    {
        /// <summary>防误触窗口：与 <see cref="ChannelInputRules.GuardSeconds"/> 同一口径（0.4 秒）。</summary>
        public const float GuardSeconds = ChannelInputRules.GuardSeconds;

        private const float Epsilon = 1e-4f;

        private readonly ChannelHoldTracker _hold = new ChannelHoldTracker();
        private float _tickAccumulator;
        private int _hitCount;

        public SkillChannelState State { get; private set; }

        /// <summary>
        /// M8-10：本条引导的矩阵快照（move/turn/release/min/release_on_interrupt/打断源矩阵）。
        /// 缺省 = <see cref="SkillChannelMatrix.Legacy"/>（锁移动 + 松手结算 + 无最短时长 + 无打断）⇒ 旧行为。
        /// </summary>
        public SkillChannelMatrix Matrix { get; private set; } = SkillChannelMatrix.Legacy;

        /// <summary>引导期已消耗的魂力（含施放首扣；供打断退费比例计算）。</summary>
        public float SpentSpirit { get; private set; }

        /// <summary>正在引导（或最近一次引导）的技能 id。</summary>
        public string SkillId { get; private set; }

        /// <summary>最大维持时长（秒）。</summary>
        public float MaxDuration { get; private set; }

        /// <summary>是否锁移动（`delivery_params` 的 `lock_move`）。</summary>
        public bool LockMove { get; private set; }

        /// <summary>每秒魂力消耗；0 = 不消耗。</summary>
        public float SpiritDrainPerSec { get; private set; }

        /// <summary>周期命中间隔（秒）；0 = 不产生周期命中。</summary>
        public float TickInterval { get; private set; }

        /// <summary>本次引导的起始时间戳。</summary>
        public float StartedAt { get; private set; }

        /// <summary>已发出的周期命中次数。</summary>
        public int HitCount { get { return _hitCount; } }

        /// <summary>是否已确认长按（过窗仍按住）。</summary>
        public bool ConfirmedHold { get { return _hold.ConfirmedHold; } }

        public bool IsChanneling { get { return State == SkillChannelState.Channeling; } }

        /// <summary>是否锁移动：只有「仍在引导 && LockMove 打开」才算锁。</summary>
        public bool IsMovementLocked { get { return State == SkillChannelState.Channeling && LockMove; } }

        public float Elapsed(float now)
        {
            return now - StartedAt;
        }

        /// <summary>设置引导矩阵（在 <see cref="Begin"/> 之前或之后调用均可；null = 回旧行为）。</summary>
        public void SetMatrix(SkillChannelMatrix matrix)
        {
            Matrix = matrix ?? SkillChannelMatrix.Legacy;
        }

        /// <summary>累计已消耗魂力（首扣 + 逐 tick 扣费；打断退费按此基数乘比例）。</summary>
        public void AddSpentSpirit(float amount)
        {
            if (amount <= 0f) return;
            SpentSpirit += amount;
        }

        /// <summary>
        /// 松手/到期时的结算裁决（纯转发到 <see cref="SkillChannelMatrixRules.ResolveSettle"/>，把矩阵与已引导时长绑好）。
        /// 返回的裁决里 <c>EmitFinal=false && Reason=None</c> = 「这次松手不算结束」（`on_complete` 撑满档），调用方必须继续引导。
        /// </summary>
        public SkillChannelSettle SettleOnRelease(float now, bool releasedEarly)
        {
            float elapsed = Elapsed(now);
            return SkillChannelMatrixRules.ResolveSettle(
                Matrix.ReleaseMode, Matrix.MinSeconds, elapsed, releasedEarly, !releasedEarly);
        }

        /// <summary>打断源命中时的结算裁决（未声明该源 / interrupt=false ⇒ 返回不打断）。</summary>
        public SkillChannelSettle SettleOnInterrupt(SkillChannelInterruptSource source)
        {
            return SkillChannelMatrixRules.ResolveInterrupt(Matrix, source, SpentSpirit);
        }

        /// <summary>该打断源在当前矩阵下是否真的打断（运行时每帧轮询用，避免每个源都造裁决对象）。</summary>
        public bool InterruptsOn(SkillChannelInterruptSource source)
        {
            return SkillChannelMatrixRules.InterruptsOn(Matrix, source);
        }

        /// <summary>标记引导已结束（打断 / 作废路径专用：不走周期命中，只是把状态推到 Finished）。</summary>
        public void MarkFinished()
        {
            State = SkillChannelState.Finished;
        }

        /// <summary>
        /// 开始一次引导。参数非法属于程序错误（不是数据错误），直接抛异常，绝不静默兜底。
        /// 重复调用会把上一次引导清空重开。
        /// </summary>
        public SkillChannelAction Begin(
            string skillId,
            float maxDuration,
            bool lockMove,
            float spiritDrainPerSec,
            float tickInterval,
            float now)
        {
            if (!(maxDuration > 0f))
            {
                throw new ArgumentOutOfRangeException("maxDuration", maxDuration, "引导最大维持时长必须 > 0");
            }
            if (spiritDrainPerSec < 0f)
            {
                throw new ArgumentOutOfRangeException("spiritDrainPerSec", spiritDrainPerSec, "引导每秒耗魂不能为负");
            }
            if (tickInterval < 0f)
            {
                throw new ArgumentOutOfRangeException("tickInterval", tickInterval, "周期命中间隔不能为负");
            }

            SkillId = skillId ?? "";
            MaxDuration = maxDuration;
            LockMove = lockMove;
            SpiritDrainPerSec = spiritDrainPerSec;
            TickInterval = tickInterval;
            StartedAt = now;
            State = SkillChannelState.Channeling;
            _tickAccumulator = 0f;
            _hitCount = 0;
            SpentSpirit = 0f;
            _hold.Reset();
            return SkillChannelAction.Begin;
        }

        /// <summary>
        /// 处理一次「按下同一槽位」：0.4 秒内 = 误触忽略；过窗 = 提前结算并结束引导。
        /// 未在引导时返回 <see cref="SkillChannelAction.Begin"/>，由宿主带参数调 <see cref="Begin"/>。
        /// </summary>
        public SkillChannelAction HandlePress(float now)
        {
            ChannelPressDecision decision = ChannelInputRules.DecidePress(IsChanneling, Elapsed(now));
            switch (decision)
            {
                case ChannelPressDecision.Begin:
                    return SkillChannelAction.Begin;
                case ChannelPressDecision.IgnoreGuard:
                    return SkillChannelAction.IgnoreGuard;
                default:
                    State = SkillChannelState.Finished;
                    return SkillChannelAction.SettleEarly;
            }
        }

        /// <summary>
        /// 只刷新「按住/松手」跟踪状态（过 0.4s 防误触窗且曾确认长按才返回 true），**不改状态机状态**：
        /// 是否真的结束引导由宿主按引导矩阵（release_mode × channel.min）裁决，见 <see cref="SettleOnRelease"/>。
        /// 与 <see cref="HandleRelease"/> 的区别：后者会把状态推到 Finished（旧契约，供旧调用方一步到位）。
        /// </summary>
        public bool RefreshHold(float now, bool comboHeld)
        {
            if (!IsChanneling) return false;
            return _hold.Tick(Elapsed(now), comboHeld);
        }

        /// <summary>
        /// 返回 true 表示现在应当结算（调用方负责走正常结算流程）。
        /// 0.4 秒窗口内松手视为点按开关，引导继续。
        /// </summary>
        public bool HandleRelease(float now, bool comboHeld)
        {
            if (!IsChanneling) return false;
            if (!_hold.Tick(Elapsed(now), comboHeld)) return false;
            State = SkillChannelState.Finished;
            return true;
        }

        /// <summary>
        /// 每帧步进。判定优先级（固定顺序，便于 trace 与回归断言）：
        /// 取消 &gt; 到期 &gt; 魂力耗尽 &gt; 周期命中。
        /// </summary>
        public SkillChannelTick Tick(
            float now,
            float dt,
            float currentSpirit,
            bool rightClick,
            bool escape,
            bool escapeBlockedByModal,
            bool dodge)
        {
            float elapsed = Elapsed(now);

            if (!IsChanneling)
            {
                return new SkillChannelTick(State, SkillChannelAction.None, SkillChannelCancelReason.None, false, false, false, _hitCount, elapsed);
            }

            // 1) 取消：右键（明确放弃）> Esc（未被弹窗占用）> 翻滚
            if (ChannelInputRules.ShouldCancel(rightClick, escape, escapeBlockedByModal, dodge))
            {
                SkillChannelCancelReason reason = rightClick
                    ? SkillChannelCancelReason.RightClick
                    : (escape && !escapeBlockedByModal ? SkillChannelCancelReason.Escape : SkillChannelCancelReason.Dodge);
                State = SkillChannelState.Finished;
                return new SkillChannelTick(State, SkillChannelAction.Cancel, reason, false, false, true, _hitCount, elapsed);
            }

            // 2) 到期：正常结束（同帧既到期又没魂力时，报「到期」）
            if (elapsed + Epsilon >= MaxDuration)
            {
                State = SkillChannelState.Finished;
                return new SkillChannelTick(State, SkillChannelAction.ExpireSettle, SkillChannelCancelReason.None, false, false, true, _hitCount, elapsed);
            }

            // 3) 魂力耗尽：强制结束
            if (SpiritDrainPerSec > 0f && currentSpirit <= 0f)
            {
                State = SkillChannelState.Finished;
                return new SkillChannelTick(State, SkillChannelAction.OutOfSpiritSettle, SkillChannelCancelReason.None, false, false, true, _hitCount, elapsed);
            }

            // 4) 周期命中：一帧最多发一次脉冲（与引擎每帧一脉冲的口径一致）
            if (TickInterval > 0f)
            {
                _tickAccumulator += dt > 0f ? dt : 0f;
                if (_tickAccumulator + Epsilon >= TickInterval)
                {
                    _tickAccumulator -= TickInterval;
                    if (_tickAccumulator < 0f) _tickAccumulator = 0f;
                    _hitCount++;
                    return new SkillChannelTick(State, SkillChannelAction.HitTick, SkillChannelCancelReason.None, IsMovementLocked, true, false, _hitCount, elapsed);
                }
            }

            return new SkillChannelTick(State, SkillChannelAction.None, SkillChannelCancelReason.None, IsMovementLocked, false, false, _hitCount, elapsed);
        }

        /// <summary>复位到空闲态（供测试与端内复用同一实例）。</summary>
        public void Reset()
        {
            State = SkillChannelState.Idle;
            SkillId = "";
            MaxDuration = 0f;
            LockMove = false;
            SpiritDrainPerSec = 0f;
            TickInterval = 0f;
            StartedAt = 0f;
            _tickAccumulator = 0f;
            _hitCount = 0;
            SpentSpirit = 0f;
            Matrix = SkillChannelMatrix.Legacy;
            _hold.Reset();
        }
    }
}
