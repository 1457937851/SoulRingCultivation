using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 吸收状态机（纯核心层，零 Unity / BepInEx 引用，工单 03）
    //   Idle ──按吸收键（年份<=上限，d<=2.5m）──▶ NormalAbsorb（3.0s 常规读条，地面环立即挂占用锁）
    //   Idle ──按吸收键（年份> 上限，d<=2.5m）──▶ OverlevelConfirm（3.0s 二次确认窗口，不扣血不占锁）
    //   OverlevelConfirm ──3.0s 内再按（d<=2.5m）──▶ ShockAbsorb（4.0s / 4 轮灵魂震荡，地面环挂占用锁）
    //   任意读条期：d > 2.6m / 翻滚 / 硬直 / 阵亡 / 掉落失效 / 右键 Esc → 立即中断并瞬间释放占用锁
    //   距离防抖：2.5m < d <= 2.6m 不可起吸、已读条时不打断（阈值差 0.1m）
    // ============================================================================================

    /// <summary>吸收阶段。</summary>
    public enum SoulAbsorbPhase
    {
        Idle,
        /// <summary>3.0s 常规平滑读条。</summary>
        NormalAbsorb,
        /// <summary>越级 3.0s 二次确认窗口（首次预警后等待再次按键）。</summary>
        OverlevelConfirm,
        /// <summary>4.0s / 4 轮灵魂震荡读条。</summary>
        ShockAbsorb
    }

    /// <summary>状态机一次步进的动作结果。</summary>
    public enum SoulAbsorbAction
    {
        /// <summary>本帧无状态变化。</summary>
        None,
        /// <summary>进入常规 3.0s 读条（地面环宿主应立即 TryBeginOccupy）。</summary>
        BeginNormal,
        /// <summary>越级首次预警：弹红字警告、开启确认窗口（绝不占锁）。</summary>
        WarnOverlevel,
        /// <summary>窗口内二次确认：进入 4.0s / 4 轮灵魂震荡（地面环宿主应立即 TryBeginOccupy）。</summary>
        BeginShock,
        /// <summary>读条被中断（ShouldReleaseOccupy 指示是否需要释放占用锁）。</summary>
        Interrupted,
        /// <summary>读条完成（宿主执行吸收结算；震荡态由 SoulRing.TickShock 完成吸收）。</summary>
        Completed
    }

    /// <summary>一次「按吸收键」的决策结果。</summary>
    public sealed class SoulAbsorbPress
    {
        public SoulAbsorbPress(SoulAbsorbAction action, bool shouldBeginOccupy)
        {
            Action = action;
            ShouldBeginOccupy = shouldBeginOccupy;
        }

        public SoulAbsorbAction Action { get; }
        public bool ShouldBeginOccupy { get; }
    }

    /// <summary>一次 <see cref="SoulAbsorbStateMachine.Tick"/> 的输出（不可变快照）。</summary>
    public sealed class SoulAbsorbTick
    {
        public SoulAbsorbTick(
            SoulAbsorbPhase phase,
            SoulAbsorbAction action,
            bool shouldReleaseOccupy,
            SoulAbsorbPhase transitionPhase,
            int round,
            float elapsed,
            float maxDuration)
        {
            Phase = phase;
            Action = action;
            ShouldReleaseOccupy = shouldReleaseOccupy;
            TransitionPhase = transitionPhase;
            Round = round;
            Elapsed = elapsed;
            MaxDuration = maxDuration;
        }

        /// <summary>本帧结束后的阶段。</summary>
        public SoulAbsorbPhase Phase { get; }

        public SoulAbsorbAction Action { get; }

        /// <summary>中断瞬间是否需要宿主释放地面吸收占用锁。</summary>
        public bool ShouldReleaseOccupy { get; }

        /// <summary>本次完成 / 中断所离开的读条阶段（仅 Completed / Interrupted 时有效）。</summary>
        public SoulAbsorbPhase TransitionPhase { get; }

        /// <summary>震荡态当前轮次（1~4），其余阶段为 0。</summary>
        public int Round { get; }

        /// <summary>本帧结束时的阶段已耗时（秒，钳制到最大时长）。</summary>
        public float Elapsed { get; }

        /// <summary>本阶段最大时长（秒）。</summary>
        public float MaxDuration { get; }
    }

    public sealed class SoulAbsorbStateMachine
    {
        /// <summary>起吸有效距离：距离 &lt;= 该值才允许进入任何吸收流程。</summary>
        public const float StartMaxDistanceMeters = 2.5f;

        /// <summary>超距中断距离：读条期间距离 &gt; 该值立即中断（与起吸阈值差 0.1m 防抖）。</summary>
        public const float CancelDistanceMeters = 2.6f;

        /// <summary>常规吸收读条时长（秒）。</summary>
        public const float NormalAbsorbSeconds = 3.0f;

        /// <summary>越级二次确认窗口时长（秒）。</summary>
        public const float ConfirmWindowSeconds = 3.0f;

        /// <summary>灵魂震荡读条时长（秒）= 4 轮 × 1s。</summary>
        public const float ShockAbsorbSeconds = SoulShockRules.RoundCount * SoulShockRules.IntervalSeconds;

        /// <summary>灵魂震荡轮数（与 M2 SoulShockRules 同源）。</summary>
        public const int ShockRoundCount = SoulShockRules.RoundCount;

        public SoulAbsorbPhase Phase { get; private set; } = SoulAbsorbPhase.Idle;

        /// <summary>当前阶段起始时间戳（宿主时钟）。</summary>
        public float PhaseStartedAt { get; private set; }

        /// <summary>本次吸收目标魂环年份（确认/读条期间有效）。</summary>
        public int RingYear { get; private set; }

        /// <summary>本次吸收判定用的槽位上限。</summary>
        public float SlotCap { get; private set; }

        /// <summary>目标是否为地面魂环（背包魂环不涉及占用锁）。</summary>
        public bool IsGroundLoot { get; private set; }

        /// <summary>当前阶段是否已挂起吸收占用锁（中断时决定是否释放）。</summary>
        public bool HoldsOccupy { get; private set; }

        /// <summary>当前阶段最大时长（Idle 为 0）。</summary>
        public float MaxDuration
        {
            get
            {
                switch (Phase)
                {
                    case SoulAbsorbPhase.NormalAbsorb: return NormalAbsorbSeconds;
                    case SoulAbsorbPhase.OverlevelConfirm: return ConfirmWindowSeconds;
                    case SoulAbsorbPhase.ShockAbsorb: return ShockAbsorbSeconds;
                    default: return 0f;
                }
            }
        }

        public float Elapsed(float now)
        {
            if (Phase == SoulAbsorbPhase.Idle) return 0f;
            return Math.Max(0f, now - PhaseStartedAt);
        }

        /// <summary>震荡态当前轮次（1~4），其余阶段为 0。</summary>
        public int CurrentRound(float now)
        {
            if (Phase != SoulAbsorbPhase.ShockAbsorb) return 0;
            int round = (int)Math.Floor(Elapsed(now) / SoulShockRules.IntervalSeconds) + 1;
            if (round < 1) round = 1;
            if (round > ShockRoundCount) round = ShockRoundCount;
            return round;
        }

        /// <summary>
        /// 处理一次「按吸收键」。距离判定与两段式越级确认全部收敛于此。
        /// 读条期间（Normal / Shock）任何按键都返回 None（禁止重复发起）。
        /// </summary>
        public SoulAbsorbPress EvaluatePress(float now, float distanceMeters, int ringYear, float slotCap, bool isGroundLoot)
        {
            // 确认窗口过期：必须重新经历首次预警（先复位再按全新评估）
            if (Phase == SoulAbsorbPhase.OverlevelConfirm && now > PhaseStartedAt + ConfirmWindowSeconds)
            {
                Reset();
            }

            if (Phase == SoulAbsorbPhase.NormalAbsorb || Phase == SoulAbsorbPhase.ShockAbsorb)
            {
                return new SoulAbsorbPress(SoulAbsorbAction.None, false);
            }

            if (ringYear <= 0) return new SoulAbsorbPress(SoulAbsorbAction.None, false);
            if (float.IsNaN(distanceMeters) || distanceMeters > StartMaxDistanceMeters)
            {
                // 含 2.5m < d <= 2.6m 防抖区间：不可起吸
                return new SoulAbsorbPress(SoulAbsorbAction.None, false);
            }

            if (Phase == SoulAbsorbPhase.OverlevelConfirm)
            {
                // 窗口内（<= 3.0s）再次按吸收键且仍满足距离条件：正式入锁进 4 轮震荡
                BeginPhase(now, ringYear, slotCap, isGroundLoot, SoulAbsorbPhase.ShockAbsorb);
                return new SoulAbsorbPress(SoulAbsorbAction.BeginShock, isGroundLoot);
            }

            if (SoulShockRules.RequiresShock(ringYear, slotCap))
            {
                // 越级强吸：首次按键只预警、不扣血、不挂占用锁
                BeginPhase(now, ringYear, slotCap, isGroundLoot, SoulAbsorbPhase.OverlevelConfirm);
                HoldsOccupy = false;
                return new SoulAbsorbPress(SoulAbsorbAction.WarnOverlevel, false);
            }

            BeginPhase(now, ringYear, slotCap, isGroundLoot, SoulAbsorbPhase.NormalAbsorb);
            return new SoulAbsorbPress(SoulAbsorbAction.BeginNormal, isGroundLoot);
        }

        /// <summary>
        /// 每帧步进。判定优先级：外部中断 / 超距（&gt; 2.6m）&gt; 确认窗口过期 &gt; 读条完成。
        /// 中断瞬间输出 ShouldReleaseOccupy = 中断前是否挂锁。
        /// </summary>
        public SoulAbsorbTick Tick(float now, float distanceMeters, bool externalInterrupt)
        {
            if (Phase == SoulAbsorbPhase.Idle)
            {
                return new SoulAbsorbTick(SoulAbsorbPhase.Idle, SoulAbsorbAction.None, false, SoulAbsorbPhase.Idle, 0, 0f, 0f);
            }

            float elapsed = Math.Min(Elapsed(now), MaxDuration);
            int round = CurrentRound(now);

            bool interrupted = externalInterrupt || (!float.IsNaN(distanceMeters) && distanceMeters > CancelDistanceMeters);
            if (interrupted)
            {
                SoulAbsorbPhase left = Phase;
                bool release = HoldsOccupy;
                Reset();
                return new SoulAbsorbTick(SoulAbsorbPhase.Idle, SoulAbsorbAction.Interrupted, release, left, round, elapsed, MaxDurationOf(left));
            }

            if (Phase == SoulAbsorbPhase.OverlevelConfirm)
            {
                if (now > PhaseStartedAt + ConfirmWindowSeconds)
                {
                    // 窗口过期：静默复位（无可释放；宿主仅需清掉过期提示）
                    Reset();
                    return new SoulAbsorbTick(SoulAbsorbPhase.Idle, SoulAbsorbAction.None, false, SoulAbsorbPhase.OverlevelConfirm, 0, elapsed, MaxDurationOf(SoulAbsorbPhase.OverlevelConfirm));
                }
                return new SoulAbsorbTick(Phase, SoulAbsorbAction.None, false, SoulAbsorbPhase.Idle, 0, elapsed, MaxDuration);
            }

            if (now >= PhaseStartedAt + MaxDuration)
            {
                SoulAbsorbPhase left = Phase;
                Reset();
                return new SoulAbsorbTick(SoulAbsorbPhase.Idle, SoulAbsorbAction.Completed, false, left, round, MaxDuration, MaxDurationOf(left));
            }

            return new SoulAbsorbTick(Phase, SoulAbsorbAction.None, false, SoulAbsorbPhase.Idle, round, elapsed, MaxDuration);
        }

        public void Reset()
        {
            Phase = SoulAbsorbPhase.Idle;
            PhaseStartedAt = 0f;
            RingYear = 0;
            SlotCap = 0f;
            IsGroundLoot = false;
            HoldsOccupy = false;
        }

        private void BeginPhase(float now, int ringYear, float slotCap, bool isGroundLoot, SoulAbsorbPhase phase)
        {
            Phase = phase;
            PhaseStartedAt = now;
            RingYear = ringYear;
            SlotCap = slotCap;
            IsGroundLoot = isGroundLoot;
            HoldsOccupy = isGroundLoot;
        }

        private static float MaxDurationOf(SoulAbsorbPhase phase)
        {
            switch (phase)
            {
                case SoulAbsorbPhase.NormalAbsorb: return NormalAbsorbSeconds;
                case SoulAbsorbPhase.OverlevelConfirm: return ConfirmWindowSeconds;
                case SoulAbsorbPhase.ShockAbsorb: return ShockAbsorbSeconds;
                default: return 0f;
            }
        }
    }
}
