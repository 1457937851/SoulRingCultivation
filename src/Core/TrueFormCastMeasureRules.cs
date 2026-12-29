using System;

namespace DouluoDalu
{
    // B23fix-v2（口径卡 §51 · 修缺陷 B）：真身施法锁「测量帧」的**有界重试到攻击态 settled ＋ 攻击态身份判据**（纯 Core，零 Unity）。
    //
    // 要治的病（裁决 adjudication-b11-rerun §1.3）：宿主 DdTrueFormAnimDriver.UpdateCastLockMeasurement 打完 trigger
    //   后只等固定 2 帧、且**不校验**读到的状态是不是本次 trigger 的攻击态 ⇒ 状态机晚切就读到 Idle（B23 吐息
    //   2.667÷0.1=26.67s > 上限 ⇒ 判废回落 1.0s）或 locomotion blend（无命中事件 ⇒ 伤害回落旧中点 0.75s）。
    //   B23 吐息 5/5 fallback、whip_slam/punch/slam_drive 伤害早到 = 同一条测量通道的同一个缺口（B7 命中帧因此没落地）。
    //
    // 本类只回答「这一帧能不能读、读哪一个状态、还能不能再等一帧」这一条纯判据（与仓内零新枚举纪律一致：整数常量）。
    //   它**不改**任何锁窗数值判据：速度门（MinTrustedAnimatorSpeed 0.05）／坏值门（>MaxLockSeconds 10.0）／六安全阀
    //   仍在 TrueFormCastAnimRules（ResolveLockSeconds / ShouldForceReleaseCastLock）一字不动；有效性/判废判定仍全在
    //   Core（宿主禁自判）—— 超预算时宿主送「无效读数」（0f），由 ResolveLockSeconds 的坏值门自己判 Fallback 走兜底；
    //   本类不碰秒数、不碰乐观锁、不碰任何上限/下限。
    public static class TrueFormCastMeasureRules
    {
        /// <summary>测量结论①：过渡期目标是攻击态（读 next 状态长度）。</summary>
        public const int MeasureSettleReadNext = 0;

        /// <summary>
        /// 测量结论②：已非过渡、且当前状态就是本次新切进来的攻击态（读 current 状态长度）。
        /// 必须同时满足「tag == 攻击态」与「短名已变（<c>stateChanged</c>）」两个条件——只满足前者会把
        /// 「上一招还是攻击态、本次 trigger 还没切进来」的旧动作长度当成本次读数。
        /// </summary>
        public const int MeasureSettleReadCurrent = 1;

        /// <summary>测量结论③：还没 settle 到本次攻击态（读到的是旧状态/Idle/locomotion blend）⇒ 下一帧再判（有界）。</summary>
        public const int MeasureSettleRetry = 2;

        /// <summary>
        /// 测量结论④：预算用尽仍未 settle 到攻击态 ⇒ 回落（宿主送无效读数 0f，由 Core 坏值门判 Fallback 走兜底，
        /// 绝不拿读错的 clip 长度硬算）。
        /// </summary>
        public const int MeasureSettleFallback = 3;

        /// <summary>
        /// 测量窗上限（帧）：打 trigger 那一帧记为 0，最多看到第 10 帧（≈0.167s@60fps；裁决 §2.1 建议 ≤10 帧）。
        /// 到第 10 帧仍未 settle ⇒ <see cref="MeasureSettleFallback"/>。为什么有界：锁窗在测到之前一直是乐观兜底
        /// 1.0s 在跑（BeginLock），重试不得把锁窗悬空（保「绝不卡死」红线）；10 帧仍不切只可能是该 trigger 根本没落到
        /// 攻击态，此时宁回落也不读错值。
        /// </summary>
        public const int MeasureSettleMaxFrames = 10;

        /// <summary>
        /// 这一帧的测量结论（唯一判据）。入参全部来自宿主读到的 Unity 状态字段（宿主只搬值、不自判）：
        /// <paramref name="inTransition"/> = <c>Animator.IsInTransition(0)</c>；
        /// <paramref name="currentTagHash"/> = 当前状态 <c>tagHash</c>；
        /// <paramref name="nextTagHash"/> = 过渡期目标状态 <c>tagHash</c>（非过渡期宿主传 0）；
        /// <paramref name="stateChanged"/> = 当前状态短名是否已不是打 trigger 那一刻的状态（<c>shortNameHash != _castPreStateHash</c>）；
        /// <paramref name="attackTagHash"/> = 攻击态 tag 的哈希（宿主复用驱动已有的 <c>_attackTagHash</c>）；
        /// <paramref name="framesSinceTrigger"/> = 距打 trigger 那一帧过了几帧（trigger 帧 = 0，下一帧 = 1）。
        ///
        /// 判据（与驱动的攻击检测 <c>BeastAnimRules.MatchesAttackTag</c> 同源：过渡期看 next、否则看 current）：
        /// <list type="number">
        /// <item>过渡期：目标状态（next）的 tagHash == 攻击态 ⇒ <see cref="MeasureSettleReadNext"/>；否则未 settle。</item>
        /// <item>非过渡：当前状态 tagHash == 攻击态 **且** <paramref name="stateChanged"/> ⇒ <see cref="MeasureSettleReadCurrent"/>；
        ///   否则未 settle（当前还是旧的 Idle/locomotion blend，或旧状态也带攻击 tag 但本次 trigger 还没切进来）。</item>
        /// <item>未 settle：<paramref name="framesSinceTrigger"/> &lt; <see cref="MeasureSettleMaxFrames"/> ⇒
        ///   <see cref="MeasureSettleRetry"/>；达到/超过上限 ⇒ <see cref="MeasureSettleFallback"/>。</item>
        /// </list>
        /// </summary>
        public static int ResolveSettleDecision(bool inTransition, int currentTagHash, int nextTagHash,
            bool stateChanged, int attackTagHash, int framesSinceTrigger)
        {
            if (inTransition)
            {
                if (nextTagHash == attackTagHash) return MeasureSettleReadNext;
            }
            else
            {
                if (currentTagHash == attackTagHash && stateChanged) return MeasureSettleReadCurrent;
            }
            return framesSinceTrigger < MeasureSettleMaxFrames ? MeasureSettleRetry : MeasureSettleFallback;
        }
    }
}
