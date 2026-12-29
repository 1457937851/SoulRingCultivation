using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身期长按真身键提前解除（尘 2026-12-07 拍板）：Core 纯规则（零 Unity / BepInEx / Harmony）。
    //
    // 需求口径（简报「需求（尘 2026-12-07 拍板）」）：
    //   ① 阈值 1.5s —— <see cref="HoldSeconds"/> 是唯一真源，宿主 TrueBodyHoldCancel 直接转引；
    //   ② 只在真身窗口内累计（宿主传 active = Time.time &lt; soul.TrueBodyUntil），非真身期不累计不触发；
    //   ③ 打字 / 模态弹窗打开时不算按住（宿主把 inputBlocked 喂给 ShortcutInput.IsHeld，本层只认 keyHeld）；
    //   ④ 松开或真身结束 ⇒ 归零；触发后由宿主清零 ⇒ 按住不放不会连发。
    //
    // 为什么判定要抽到 Core：时长累加、阈值边界（>=）、非法 deltaTime（NaN / ±Infinity / ≤0）
    // 三类边界都是「端内极难复现、离线一测就明白」的东西。宿主只保留「读键 + 计时 + 调 EndTrueBody + 提示」。
    // ============================================================================================
    public static class TrueBodyHoldCancelRules
    {
        /// <summary>长按多久算「要提前解除真身」（秒）。改这一个数即改手感。</summary>
        /// <remarks>1.5s（尘 2026-12-07 二次拍板，从 0.6s 上调）：开身那一按多按一会儿也不会误关，
        /// 同时仍是「明显是故意按住」的时长。0.5 的倍数（1.5 = 3 × 0.5）在 float 里可精确累加。</remarks>
        public const float HoldSeconds = 1.5f;

        /// <summary>
        /// 累计值天花板（秒）：真身窗口异常长（cfg 被改成很大）且玩家一直按住时，计数也不无限涨。
        /// 600s 远大于任何真身时长（cfg 上限走 BalanceClampRules），只作数值护栏，不参与判定语义。
        /// </summary>
        public const float MaxHeldSeconds = 600f;

        /// <summary>
        /// 每帧累计「真身期内按住真身键」的时长。
        /// <para>归零条件：非真身期（<paramref name="active"/> 假）或键没按住（<paramref name="keyHeld"/> 假）。</para>
        /// <para><paramref name="deltaTime"/> 非有限（NaN / ±Infinity）或 ≤ 0 ⇒ <b>计数原地不动</b>（不污染既有值）；
        /// <paramref name="currentHeld"/> 本身非有限或为负 ⇒ 先归零再累加（防上游串坏值）。</para>
        /// </summary>
        public static float Accumulate(bool keyHeld, bool active, float currentHeld, float deltaTime)
        {
            if (!active || !keyHeld) return 0f;
            if (!IsFinite(currentHeld) || currentHeld < 0f) currentHeld = 0f;
            if (!IsFinite(deltaTime) || deltaTime <= 0f) return Math.Min(currentHeld, MaxHeldSeconds);
            float next = currentHeld + deltaTime;
            if (!IsFinite(next)) return MaxHeldSeconds;
            return Math.Min(next, MaxHeldSeconds);
        }

        /// <summary>
        /// 是否应该提前解除真身。**达阈值即触发**（<c>heldSeconds &gt;= threshold</c>，1.5s 整点算触发）。
        /// <para><paramref name="threshold"/> 非法（NaN / ±Infinity / ≤0）时回落 <see cref="HoldSeconds"/>；
        /// <paramref name="heldSeconds"/> 非有限或为负 ⇒ 不触发。</para>
        /// </summary>
        public static bool ShouldCancel(bool isTrueBodyActive, bool keyHeld, float heldSeconds, float threshold)
        {
            if (!isTrueBodyActive || !keyHeld) return false;
            if (!IsFinite(heldSeconds) || heldSeconds < 0f) return false;
            float limit = IsFinite(threshold) && threshold > 0f ? threshold : HoldSeconds;
            return heldSeconds >= limit;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
