namespace DouluoDalu
{
    /// <summary>
    /// 护盾条内鎏金流光的纯算术单源（零 Unity / 零 BepInEx 依赖，xUnit 可直测；宿主层只调用不另写算式）：
    ///
    /// 1) <see cref="AdvancePhase"/> —— 相位推进 + 规范化到 [0,1)。uvRect 一旦写进 NaN，整套血条会静默消失，
    ///    故脏输入一律安全退化而不是抛异常；
    /// 2) <see cref="UvScrollSign"/> —— 「视觉朝屏幕上方/左→右流动」→ uvRect.x 增减符号的换算。
    ///    RawImage 的 UV 采样方向与图案移动方向恰好相反，这一层极易写反（写反了光带仍会动，只是朝着
    ///    视觉下方流），故下沉到可测处并配真值表钉死语义。
    /// 3) <see cref="WrapPhase"/> —— 相位规范化单源，供 <see cref="AdvancePhase"/> 与宿主侧相位偏移叠加共用
    ///    （NaN/±∞ → 0、负值补 1，结果恒落 [0,1)）；
    /// 4) <see cref="BreatheScale"/>（明暗呼吸）、<see cref="BurstDecay"/>（获盾闪光衰减）—— 两个形态函数都是
    ///    「host 只调用、绝不在宿主侧另写一份算式」的单源，host 侧抄一份就会在调参时静默分叉。
    ///    v3.1 起不再有相位速度起伏函数（尘拍板：斜向掠光改匀速，速度恒定无起伏）。
    ///
    /// 为什么这两件事不在 host 侧各写一份：仓库三大断环根因之一就是「同语义两处各写」——
    /// 相位 wrap 与方向符号各散一处后，任何一边改口径都会静默造成方向/速度不一致。
    /// </summary>
    public static class ShieldSheenRules
    {
        /// <summary>
        /// 相位推进：<c>phase += deltaTime / period</c>，结果规范到 [0,1)。
        ///
        /// 脏输入处理（全部安全退化，不抛、不把 NaN 传出去）：
        /// - <paramref name="period"/> ≤ 0 / NaN / ±∞：不推进，只把入参 phase 规范化后原样返回；
        /// - <paramref name="deltaTime"/> NaN / +∞ / -∞：同上（时间突刺按坏值处理，宁可停一帧也不写脏 uvRect）；
        /// - **负 deltaTime 是正常输入**：流光方向靠它实现（见 <see cref="UvScrollSign"/>），不得钳成 0；
        /// - 结果溢出成 ±∞（超大 dt ÷ 极小 period）→ 退回 0（取模对 ∞ 无意义，回 0 是最安全的可见相位）。
        ///
        /// 取模用 C# 的 float <c>%</c>（保留被除数符号：-0.25 % 1 = -0.25）→ 负值补 1 落回 [0,1)。
        /// </summary>
        public static float AdvancePhase(float phase, float deltaTime, float period)
        {
            float current = WrapPhase(phase);
            if (!IsFinite(period) || period <= 0f) return current;
            if (!IsFinite(deltaTime)) return current;

            return WrapPhase(current + deltaTime / period);
        }

        /// <summary>
        /// 「视觉流动方向」→ uvRect.x 滚动符号的换算（RawImage 的 UV 语义反直觉，此处一次讲清）：
        ///
        /// 条内某点沿局部 +X 的归一化位置为 s，其采样横坐标 u = uvRect.x + s（uvRect 宽取 1）；
        /// 亮带特征位于贴图的 u0 处 → 它出现在 s = u0 - uvRect.x。
        /// 于是 uvRect.x（即 phase）**递增**时，亮带朝**局部 -X** 移动 —— 采样窗口右移 = 图案左移。
        /// 所以「想让它往哪个视觉方向流」要按相反符号取 phase 方向：
        /// - 血条局部 +X 指向屏幕上方（<paramref name="localRightScreenY"/> &gt; +deadZone）
        ///   → 要朝屏幕上方流 = 朝局部 +X 流 → 必须让 phase 递减 → 返回 <b>-1</b>；
        /// - 局部 +X 指向屏幕下方（&lt; -deadZone）→ 朝屏幕上方流 = 朝局部 -X 流 → phase 递增 → 返回 <b>+1</b>；
        /// - |投影| ≤ deadZone（血条在屏幕上横放，局部 +X 与屏幕竖轴无关）→ 固定左→右流动，
        ///   即朝局部 +X → 返回 <b>-1</b>。
        ///
        /// deadZone 取 0.1：投影绝对值小于 0.1 说明这条轴几乎全落在屏幕水平方向，属横放；
        /// 该值来自血条子树在 prefab 里带 Z 轴旋转（本机原版血条竖放，局部 +X = 屏幕上方，投影接近 ±1，
        /// 远离死区），横放 HUD（其他 UI 缩放/布局）投影接近 0，同样远离死区，中间地带不会来回抖。
        ///
        /// 脏输入（NaN/±∞ 投影、非正 deadZone）一律退回横放默认（左→右）。
        /// </summary>
        /// <param name="localRightScreenY">血条局部 +X 单位向量在屏幕竖轴上的投影（Mathf.Sign 会丢掉幅值，故此处收原始分量）。</param>
        /// <param name="deadZone">横放/竖放判别死区（正数）。</param>
        public static float UvScrollSign(float localRightScreenY, float deadZone)
        {
            if (!IsFinite(localRightScreenY)) return -1f;
            float dz = IsFinite(deadZone) && deadZone > 0f ? deadZone : 0.1f;
            if (localRightScreenY > dz) return -1f;
            if (localRightScreenY < -dz) return 1f;
            return -1f;
        }

        /// <summary>
        /// 呼吸缩放：<c>lerp(minScale, maxScale, 0.5 + 0.5·sin(2π·phase))</c>——三层流光各带一点明暗呼吸，
        /// 避免三层同频时整块像一张静止贴图。
        ///
        /// 健壮性口径：
        /// - minScale &gt; maxScale 自动交换（调用方写反不会产出越界值）；
        /// - minScale / maxScale 任一端 NaN 或 ±∞ → 返回中性 1（不污染 alpha）；
        /// - phase 脏值经 <see cref="WrapPhase"/> 归 0（即正弦相位 0 → 取中点）；
        /// - 结果一律钳在 [min,max]（正弦浮点误差不会溢出端点）。
        ///
        /// 为什么这里用 System.Math.Sin 而不是 Mathf：本文件是零 Unity 依赖的纯算术层，xUnit 可直测。
        /// </summary>
        public static float BreatheScale(float phase, float minScale, float maxScale)
        {
            if (!IsFinite(minScale) || !IsFinite(maxScale)) return 1f;
            if (minScale > maxScale)
            {
                float swap = minScale;
                minScale = maxScale;
                maxScale = swap;
            }

            float p = WrapPhase(phase);
            float wave = (float)(0.5 + 0.5 * System.Math.Sin(2.0 * System.Math.PI * p));
            float value = minScale + (maxScale - minScale) * wave;

            if (value < minScale) return minScale;
            if (value > maxScale) return maxScale;
            return value;
        }

        /// <summary>
        /// 获盾闪光的时间衰减：<c>(1 - elapsed/duration)²</c>，从 1 二次曲线衰减到 0
        /// （二次比线性更快「收住」，闪光只有一瞬而不会拖成常亮）。
        ///
        /// 健壮性口径（全部安全退化，不抛）：
        /// - duration ≤ 0 / NaN / ±∞ → 0（无法定义的衰减视为已结束）；
        /// - elapsed NaN / ±∞ → 0；
        /// - elapsed ≤ 0 → 1（刚触发的那一帧取满值）；
        /// - elapsed ≥ duration → 0；
        /// - 结果恒在 [0,1] 且随 elapsed 单调不增（xUnit 真值表逐点钉死）。
        /// </summary>
        public static float BurstDecay(float elapsed, float duration)
        {
            if (!IsFinite(duration) || duration <= 0f) return 0f;
            if (!IsFinite(elapsed)) return 0f;
            if (elapsed <= 0f) return 1f;
            if (elapsed >= duration) return 0f;

            float remaining = 1f - elapsed / duration;
            float value = remaining * remaining;
            return value < 0f ? 0f : value;
        }

        /// <summary>
        /// 相位规范化单源：供 <see cref="AdvancePhase"/> 与宿主侧 offset 叠加共用（两边同一个 wrap 口径）。
        ///
        /// 口径：把相位规范到 [0,1)：NaN / ±∞ → 0；负值补 1；正好 1.0（取模后 0 边界）保持 0。
        ///
        /// 为何必须是 public 单源：宿主层 <c>uvRect.x = Phase + PhaseOffset</c> 必须与推进同一 wrap 规则，
        /// 两边各写一份 wrap 就会静默分叉（仓库三大断环之一的「同语义两处各写」）；
        /// 公开后也让回归/测试直接钉「uvRect 永远落在 [0,1)」这条不变量。
        /// </summary>
        public static float WrapPhase(float value)
        {
            if (!IsFinite(value)) return 0f;
            float wrapped = value % 1f;
            if (wrapped < 0f) wrapped += 1f;
            return wrapped >= 1f ? 0f : wrapped;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
