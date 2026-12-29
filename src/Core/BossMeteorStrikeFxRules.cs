using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Boss 真身视觉补充批：S07 槽1 陨石雨远端重建的纯规则单源（零 Unity）。
    //
    // 本机真源 = BossMechanicRuntime.DdMeteorStrike（原有视觉一字不改）；本文件只记录远端重建
    // 必须对齐的数值与两条纯公式（下落进度 / 岩块高度），供远端运行时消费 + xUnit 漂移锁拴住两边。
    // ============================================================================================
    public static class BossMeteorStrikeFxRules
    {
        /// <summary>预告落点辉光球：抬升 / 三轴缩放（= 本机 BuildTelegraph：0.22 / (1.2, 0.4, 1.2)）。</summary>
        public const float TelegraphYOffsetMeters = 0.22f;
        public const float TelegraphScaleX = 1.2f;
        public const float TelegraphScaleY = 0.4f;
        public const float TelegraphScaleZ = 1.2f;
        /// <summary>预告扩散环：半径 / 比下落时长多出的尾秒（= 本机 SpawnWave：1.8 / FallSeconds + 0.35）。</summary>
        public const float TelegraphRingRadiusMeters = 1.8f;
        public const float TelegraphRingExtraSeconds = 0.35f;
        /// <summary>落地冲击：环半径 / 环时长（= 本机 Land：2.6 / 0.45）。</summary>
        public const float ImpactRingRadiusMeters = 2.6f;
        public const float ImpactRingDurationSeconds = 0.45f;
        /// <summary>落地两件原版 vfx 的抬升（= 本机 Land：fx_fader_meteor_hit +0.4 / vfx_HitSparks +0.7）。</summary>
        public const float ImpactVfxYOffsetMeters = 0.4f;
        public const float ImpactSparksYOffsetMeters = 0.7f;
        /// <summary>岩块落点抬升（= 本机 Update：... + 0.15f）；自转速度（= 本机 Update：240f）。</summary>
        public const float RockLandingOffsetMeters = 0.15f;
        public const float RockSpinDegPerSec = 240f;
        /// <summary>下坠进度分母下限（= 本机 Update：Mathf.Max(0.05f, r.Duration)）。</summary>
        public const float MinFallDurationSeconds = 0.05f;
        /// <summary>下落时长非法/未给时的默认回落（= BossMechanicRules.DefaultMeteorFall 0.7）。</summary>
        public const float DefaultFallSeconds = 0.7f;

        /// <summary>
        /// 与本地 <c>DdMeteorStrike.Update</c> 同式：<c>t = (now - StartAt) / Mathf.Max(0.05f, Duration)</c>。
        /// <paramref name="elapsedSeconds"/> = 从波开始（远端收包时刻）起的秒数；<paramref name="delaySeconds"/> = 同波错峰延迟
        /// （= i × MeteorPerRockStaggerSeconds）；<t>delay 时 t 为负（与本地同口径：岩块仍被定位在起点上方）。
        /// </summary>
        public static float RockFallParam(float elapsedSeconds, float delaySeconds, float fallSeconds)
        {
            float elapsed = IsFinite(elapsedSeconds) ? elapsedSeconds : 0f;
            float delay = IsFinite(delaySeconds) ? delaySeconds : 0f;
            float fall = IsFinite(fallSeconds) ? fallSeconds : DefaultFallSeconds;
            float denom = fall > MinFallDurationSeconds ? fall : MinFallDurationSeconds;
            return (elapsed - delay) / denom;
        }

        /// <summary>
        /// 与本地 <c>DdMeteorStrike.Update</c> 同式：<c>BossMechanicRules.MeteorStartHeightMeters × (1 − t) + 0.15</c>
        /// （返回相对落点的向上米数）。
        /// </summary>
        public static float RockHeightAboveTargetMeters(float t)
        {
            float tt = IsFinite(t) ? t : 0f;
            return BossMechanicRules.MeteorStartHeightMeters * (1f - tt) + RockLandingOffsetMeters;
        }

        /// <summary>与本地同式：<c>if (t &gt;= 1f) Land(...)</c>。</summary>
        public static bool ShouldLand(float t)
        {
            return IsFinite(t) && t >= 1f;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
