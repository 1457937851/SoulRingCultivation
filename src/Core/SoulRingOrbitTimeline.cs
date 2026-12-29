using System;

namespace DouluoDalu
{
    // 身周魂环三段式演出时间轴的确定性姿态输出：高度/半径/透明度/角速度/微浮偏移/点亮位，全部为纯值类型
    public readonly struct SoulRingOrbitPose
    {
        public SoulRingOrbitPose(float heightMeters, float radiusMeters, float alpha, float spinDegPerSecond, float bobOffsetMeters, bool lit, float collapseWeight)
        {
            HeightMeters = heightMeters;
            RadiusMeters = radiusMeters;
            Alpha = alpha;
            SpinDegPerSecond = spinDegPerSecond;
            BobOffsetMeters = bobOffsetMeters;
            Lit = lit;
            CollapseWeight = collapseWeight;
        }

        public float HeightMeters { get; }
        public float RadiusMeters { get; }
        public float Alpha { get; }
        public float SpinDegPerSecond { get; }
        public float BobOffsetMeters { get; }
        public bool Lit { get; }
        // 阶段 B 收拢 SmoothStep 权重：0=顶点悬浮/阶段 A，1=脚下常驻（双态贴图切换的判据真源）
        public float CollapseWeight { get; }
    }

    // 身周魂环三段式演出时间轴（纯数学核心，零 UnityEngine 依赖）：
    //   阶段 A（0.0s~2.0s）：自脚底 y≈0.10m 按 EaseOutCubic 升空展开为倒锥阵型（高度 0.28m+i*0.22m、半径 0.56m+i*0.085m；
    //                         1~3 环时高度改以「腰位中心」C 对称分层 C-(n-1)*0.11m+i*0.22m，C 缺省 0.90m 可经 [魂环] 开魂悬浮中心高度 调），
    //                         各环按 i*0.09s 依序点亮（末环钳制 <=0.75s），正负交替角速度 (-1)^i × 36°/s；
    //   阶段 H（2.0s~2.0s+holdDuration）：全环停在倒锥顶点最佳高度/半径，自转继续，并伴随平滑连续的微幅呼吸浮沉
    //                         （Sin((elapsed-2.0)*BobSpeed)*0.015m，起点 0 连续衔接），Alpha=1、Lit=true；
    //   阶段 B（2.0s+holdDuration ~ +0.6s，默认 4.0s~4.6s）：SmoothStep 将全环平滑收拢降落至脚下贴地常驻；
    //   常驻（>= 2.0s+holdDuration+0.6s，默认 >=4.6s）：y 严格落在 [0.06m, 0.22m] 闭区间（基准 0.08m~0.19m ± 微浮 0.015m，
    //                         0.08-0.015=0.065>=0.06 且 0.19+0.015=0.205<=0.22，任意微浮与回归 [0.055,0.245] 均不越界），
    //                         半径 0.45m+i*0.10m 窄槽同心分离（i=0 最内 0.45m、i=8 最外 1.25m，逐环固定 gap=0.10m），温和慢转 ±18°/s。
    public static class SoulRingOrbitTimeline
    {
        public const float StageAEndSeconds = 2.0f;
        // 顶点最佳位置 HOLD 悬浮默认时长（可经 Evaluate 第 4 参或 [魂环] 悬浮秒数 本地配置调增；负值钳 0）
        public const float DefaultHoldDuration = 2.0f;
        // 阶段 B 收拢时长：HOLD 结束后 0.6s SmoothStep 平滑收拢至脚下常驻
        public const float CollapseDurationSeconds = 0.6f;
        public const float LightDelayStepSeconds = 0.09f;
        public const float LightDelayClampSeconds = 0.75f;
        public const float LightFadeSeconds = 0.12f;
        public const float PersistentHeightMinMeters = 0.06f;
        public const float PersistentHeightMaxMeters = 0.22f;
        public const float PersistentBobAmplitudeMeters = 0.015f;
        public const float PersistentBaseHeightMinMeters = 0.08f;
        public const float PersistentBaseHeightMaxMeters = 0.19f;
        // 常驻半径（§C 窄槽定案）：i=0 -> 0.45m（最内），i=8 -> 1.25m（最外），逐环固定 gap = 0.10m 清晰分离绝不叠放
        public const float PersistentRadiusBaseMeters = 0.45f;
        public const float PersistentRadiusStepMeters = 0.10f;
        public const float StageASpinDegPerSecond = 36f;
        public const float PersistentSpinDegPerSecond = 18f;
        public const float ConeHeightBaseMeters = 0.28f;
        public const float ConeHeightStepMeters = 0.22f;
        // 低环数（1~3 环）开魂悬浮锥顶改以「腰位中心」对称分层（层距仍 ConeHeightStepMeters，环序 i=0 最低）：
        //   n=1 → [C]；n=2 → [C-0.11, C+0.11]（0.79/1.01）；n=3 → [C-0.22, C, C+0.22]（0.68/0.90/1.12）。
        // 即 C - (n-1)*step/2 + i*step。**4 环及以上仍走 ConeHeightBaseMeters + i*step 原公式**（9 环玩家逐位零感知变化）。
        // （旧公式 1~2 环只升到 0.28/0.50m 脚踝高度，开魂时看着还贴脚边 —— 玩家拍板抬到腰位。）
        public const int LowRingFloatMaxRings = 3;
        public const float LowRingFloatCenterDefaultMeters = 0.90f;
        public const float LowRingFloatCenterMinMeters = 0.30f;
        public const float LowRingFloatCenterMaxMeters = 3.0f;
        // 环数变更（3→4 等）导致锥顶目标突变时的平滑过渡秒数（控制器从当前世界位逼近新时间轴位，不瞬移下坠）
        public const float ConeRetargetSeconds = 0.25f;
        // 升空/悬浮阶段倒锥半径（§A.2）：i=0 -> 0.56m（最内），i=8 -> 1.24m（最外），逐环 gap = 0.085m 与常驻同向严格分离不叠放
        public const float ConeRadiusBaseMeters = 0.56f;
        public const float ConeRadiusStepMeters = 0.085f;
        public const float RiseStartHeightMeters = 0.10f;
        public const float RiseStartRadiusMeters = 0.30f;

        // 父级 lossyScale 分量的绝对值钳制下限：防除零（真实父缩放为 0 时按 0.05 计）
        public const float ParentScaleClampMin = 0.05f;

        /// <summary>
        /// 父级缩放反除补偿：把“目标世界高度/半径缩放”换算为局部值，使乘回父级 lossyScale 后：
        /// 世界高度恒为 targetHeightMeters，水平半径恒为 targetRadiusScale × 基础半径（正圆不压扁、
        /// 不被兽魂附体/武魂真身等玩家整体缩放放大）。各父缩放分量先取绝对值并钳制下限防除零。
        /// </summary>
        public static void CompensateParentScale(
            float targetHeightMeters,
            float targetRadiusScale,
            float parentScaleX,
            float parentScaleY,
            float parentScaleZ,
            out float localHeightMeters,
            out float localScaleX,
            out float localScaleY,
            out float localScaleZ)
        {
            float px = Math.Max(ParentScaleClampMin, Math.Abs(parentScaleX));
            float py = Math.Max(ParentScaleClampMin, Math.Abs(parentScaleY));
            float pz = Math.Max(ParentScaleClampMin, Math.Abs(parentScaleZ));
            localHeightMeters = targetHeightMeters / py;
            localScaleX = targetRadiusScale / px;
            localScaleY = targetRadiusScale / py;
            localScaleZ = targetRadiusScale / pz;
        }

        // 常驻微浮相位：elapsed 扫过任意值即等价于任意相位角，振幅固定 ±0.015m
        private const float BobRadPerSecond = 1.6f;
        private const float BobPhaseStepRadians = 0.9f;
        // 顶点 HOLD 呼吸浮沉角速度：起点（elapsed=StageAEnd）为 0 连续衔接，振幅与常驻微浮一致 ±0.015m
        private const float HoldBobRadPerSecond = 1.6f;

        public static SoulRingOrbitPose Evaluate(float elapsed, int index, int count)
        {
            return Evaluate(elapsed, index, count, DefaultHoldDuration, LowRingFloatCenterDefaultMeters);
        }

        public static SoulRingOrbitPose Evaluate(float elapsed, int index, int count, float holdDuration)
        {
            return Evaluate(elapsed, index, count, holdDuration, LowRingFloatCenterDefaultMeters);
        }

        /// <summary>
        /// 开魂悬浮中心高度收敛（[魂环] 开魂悬浮中心高度）：NaN/Inf → 默认 0.90m；越界 → 钳到 [0.30, 3.0]。
        /// 纯函数，宿主访问器与 ConeTargetHeight 共用这一处（绝不各写一份钳制）。
        /// </summary>
        public static float SanitizeFloatCenter(float center)
        {
            if (float.IsNaN(center) || float.IsInfinity(center)) return LowRingFloatCenterDefaultMeters;
            if (center < LowRingFloatCenterMinMeters) return LowRingFloatCenterMinMeters;
            if (center > LowRingFloatCenterMaxMeters) return LowRingFloatCenterMaxMeters;
            return center;
        }

        /// <summary>
        /// 升空/悬浮阶段倒锥顶目标高度（Evaluate 内部唯一来源）：
        ///   count ≤ 3：以 center（腰位中心）对称分层，第 i 环 = C - (count-1)*step/2 + i*step（层距 0.22m，i=0 最低）；
        ///   count ≥ 4：维持原公式 ConeHeightBaseMeters + i*step（逐位不变，9 环 0.28~2.04m 不回归）。
        /// 防御：count &lt; 1 按 1 环、index 钳到 [0, count-1]、center 经 SanitizeFloatCenter 收敛到 [0.30, 3.0]。
        /// </summary>
        public static float ConeTargetHeight(float center, int index, int count)
        {
            if (count < 1) count = 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            if (count <= LowRingFloatMaxRings)
            {
                float c = SanitizeFloatCenter(center);
                float halfSpan = (count - 1) * ConeHeightStepMeters * 0.5f;
                return c - halfSpan + index * ConeHeightStepMeters;
            }
            return ConeHeightBaseMeters + index * ConeHeightStepMeters;
        }

        /// <summary>
        /// 锥顶目标突变（环数变更 3→4 / [魂环] 开魂悬浮中心高度 热调）时的平滑过渡权重：
        ///   t=0 → 1（应用值 = 过渡起点＝旧环集最后一帧世界位，零瞬移）；
        ///   t ≥ transitionSeconds → 0（应用值 = 时间轴位，零残留）；
        ///   窗口内按 SmoothStep 下降：两端速度为 0，首末帧都没有速度突变（比线性更不「顿一下」）。
        /// 防御：负时间按 0、NaN 时间按 0、NaN/Inf 或非正窗口 → 0（不做过渡，直接落时间轴位）。
        /// </summary>
        public static float ConeRetargetWeight(float elapsedSinceRetarget, float transitionSeconds)
        {
            float s = transitionSeconds;
            if (float.IsNaN(s) || float.IsInfinity(s)) s = ConeRetargetSeconds;
            if (s <= 0f) return 0f;
            float t = elapsedSinceRetarget;
            if (float.IsNaN(t) || t < 0f) t = 0f;
            if (t >= s) return 0f;
            return 1f - SmoothStep(Clamp01(t / s));
        }

        /// <summary>
        /// 过渡位姿合成：把「过渡起点与时间轴起点之差」按权重叠加到**实时**时间轴位姿上：
        ///   height = targetNow + (from - targetAtStart) × weight；radius 同式。
        /// 于是 weight=1 时应用值精确等于 from（旧环集最后一帧世界位，无瞬移），weight=0 时精确等于 targetNow（无残留）。
        /// targetNow 逐帧变化（时间轴继续走升空/呼吸浮沉）也能被正确跟随 —— 只衰减「差值」，不冻结画面。
        /// 防御：weight NaN/越界 → 钳到 [0,1]。
        /// </summary>
        public static void BlendConeRetargetPose(
            float fromHeightMeters, float fromRadiusMeters,
            float targetAtStartHeightMeters, float targetAtStartRadiusMeters,
            float targetNowHeightMeters, float targetNowRadiusMeters,
            float weight,
            out float heightMeters, out float radiusMeters)
        {
            float w = weight;
            if (float.IsNaN(w) || w < 0f) w = 0f;
            else if (w > 1f) w = 1f;
            heightMeters = targetNowHeightMeters + (fromHeightMeters - targetAtStartHeightMeters) * w;
            radiusMeters = targetNowRadiusMeters + (fromRadiusMeters - targetAtStartRadiusMeters) * w;
        }

        /// <summary>
        /// 开魂时间轴姿态（含可选「腰位中心」：仅 1~3 环参与锥顶分层，4 环及以上逐位不变）。
        /// </summary>
        public static SoulRingOrbitPose Evaluate(float elapsed, int index, int count, float holdDuration, float floatCenter)
        {
            // 防御性钳制：负时间按 0 计；环数至少 1；索引钳到 [0, count-1]；负 HOLD 时长按 0
            float t = elapsed < 0f ? 0f : elapsed;
            if (holdDuration < 0f) holdDuration = 0f;
            if (count < 1) count = 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;

            // 点亮：i*0.09s 依序延迟，末环延迟钳制 <= 0.75s；点亮后 0.12s 内透明度平滑升至 1
            float lightDelay = Math.Min(index * LightDelayStepSeconds, LightDelayClampSeconds);
            bool lit = t >= lightDelay;
            float alpha = lit ? Clamp01((t - lightDelay) / LightFadeSeconds) : 0f;

            // 阶段 A 倒锥顶端目标（1~3 环走腰位对称分层，4 环及以上走原公式）与常驻贴地目标
            float coneHeight = ConeTargetHeight(floatCenter, index, count);
            float coneRadius = ConeRadiusBaseMeters + index * ConeRadiusStepMeters;
            float persistentBase = PersistentBaseHeight(index, count);
            float persistentRadius = PersistentRadiusBaseMeters + index * PersistentRadiusStepMeters;

            float holdEnd = StageAEndSeconds + holdDuration;

            // 常驻微浮：仅在收拢段随 SmoothStep 权重渐入，常驻阶段满幅 ±0.015m
            float collapse = t <= holdEnd ? 0f : SmoothStep(Clamp01((t - holdEnd) / CollapseDurationSeconds));
            float persistentBob = (float)Math.Sin(t * BobRadPerSecond + index * BobPhaseStepRadians) * PersistentBobAmplitudeMeters * collapse;

            // 顶点 HOLD 呼吸浮沉：起点（elapsed=StageAEnd）为 0 连续衔接；收拢段向常驻微浮平滑交接
            float holdBob = (float)Math.Sin((t - StageAEndSeconds) * HoldBobRadPerSecond) * PersistentBobAmplitudeMeters;

            // 微浮偏移统一量：阶段 A 为 0；HOLD 期 = holdBob；收拢/常驻期由 holdBob 平滑过渡到 persistentBob
            float bob = t <= StageAEndSeconds ? 0f : (t <= holdEnd ? holdBob : Lerp(holdBob, persistentBob, collapse));

            float height;
            float radius;
            float spin;
            if (t <= StageAEndSeconds)
            {
                float k = EaseOutCubic(Clamp01(t / StageAEndSeconds));
                height = RiseStartHeightMeters + (coneHeight - RiseStartHeightMeters) * k;
                radius = RiseStartRadiusMeters + (coneRadius - RiseStartRadiusMeters) * k;
                spin = StageASpinDegPerSecond;
            }
            else if (t <= holdEnd)
            {
                // 阶段 H：全环停在倒锥顶点最佳高度/半径，自转继续，叠加平滑连续的微幅呼吸浮沉
                height = coneHeight + holdBob;
                radius = coneRadius;
                spin = StageASpinDegPerSecond;
            }
            else
            {
                // 阶段 B/C：从「顶点 + 当前呼吸浮沉」SmoothStep 收拢至脚下常驻（起点无缝衔接 HOLD 末帧）
                float persistentHeight = persistentBase + persistentBob;
                height = Lerp(coneHeight + holdBob, persistentHeight, collapse);
                radius = Lerp(coneRadius, persistentRadius, collapse);
                spin = Lerp(StageASpinDegPerSecond, PersistentSpinDegPerSecond, collapse);
            }

            // 正负交替自转角速度：偶数环正向、奇数环负向
            if (index % 2 != 0) spin = -spin;

            return new SoulRingOrbitPose(height, radius, alpha, spin, bob, lit, collapse);
        }

        // 常驻基准高度：0.08m（最内环）~ 0.19m（最外环）按环序均分；单环取中值 0.135m
        public static float PersistentBaseHeight(int index, int count)
        {
            if (count <= 1) return (PersistentBaseHeightMinMeters + PersistentBaseHeightMaxMeters) * 0.5f;
            float f = (float)index / (count - 1);
            return PersistentBaseHeightMinMeters + (PersistentBaseHeightMaxMeters - PersistentBaseHeightMinMeters) * f;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        private static float EaseOutCubic(float t)
        {
            float u = 1f - t;
            return 1f - u * u * u;
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }
    }
}
