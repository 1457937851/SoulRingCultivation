using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 护盾条鎏金流光的纯算术真值表（离线可测，不引 Unity）：
    /// 1) <see cref="ShieldSheenRules.AdvancePhase"/> —— 相位推进 + 规范到 [0,1)，脏输入/退化 period 全部安全退化；
    /// 2) <see cref="ShieldSheenRules.UvScrollSign"/> —— 「视觉朝上/左→右」到 uvRect.x 增减符号的换算；
    /// 3) <see cref="ShieldSheenRules.WrapPhase"/> —— [0,1) 归一（uvRect 永远不落 NaN 的最后一道闸，也供宿主侧相位偏移叠加共用）；
    /// 4) v3 三层流光的两个形态函数：BreatheScale（明暗呼吸）、BurstDecay（获盾闪光二次衰减）——
    ///    两者的脏输入/值域/单调性都在此钉死。
    ///    v3.1 起流光改匀速（尘拍板），相位速度起伏函数已删，不再有对应真值表。
    /// 精确到 4 位小数比较（float 累积误差在 wrap 边界会有末位抖动，4 位足够钉死语义）。
    /// </summary>
    public sealed class ShieldSheenRulesTests
    {
        // ---------- 1. 正常推进 ----------

        [Theory]
        // 周期 2.5s，半秒推 0.2 相位
        [InlineData(0.0f, 0.5f, 2.5f, 0.2f)]
        [InlineData(0.5f, 0.5f, 2.5f, 0.7f)]
        // 跨过 1 回绕：0.9 + 0.2 = 1.1 → 0.1
        [InlineData(0.9f, 0.5f, 2.5f, 0.1f)]
        // 一步正好一整轮 → 回到 0
        [InlineData(0.0f, 2.5f, 2.5f, 0.0f)]
        [InlineData(0.35f, 2.5f, 2.5f, 0.35f)]
        // 负 deltaTime 是合法输入（流光反向靠它）：0.1 - 0.2 = -0.1 → 0.9
        [InlineData(0.1f, -0.5f, 2.5f, 0.9f)]
        [InlineData(0.0f, -0.25f, 2.5f, 0.9f)]
        // 入参相位越界先规范化：1.5 → 0.5；-0.25 → 0.75
        [InlineData(1.5f, 0.0f, 2.5f, 0.5f)]
        [InlineData(-0.25f, 0.0f, 2.5f, 0.75f)]
        // 超大 dt 回绕：0.25 + 100 整轮 → 仍 0.25
        [InlineData(0.25f, 250f, 2.5f, 0.25f)]
        public void AdvancePhase_AdvancesAndWraps(float phase, float deltaTime, float period, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.AdvancePhase(phase, deltaTime, period), 4);
        }

        [Fact]
        public void AdvancePhase_FourStepsOfQuarterPeriod_HitTenthsExactly()
        {
            // 用真实调用节奏（每帧 dt≈0.25s、周期 2.5s）连推 4 步，确认没有累积漂移/跳格
            float phase = 0f;
            float[] expected = { 0.1f, 0.2f, 0.3f, 0.4f };
            for (int i = 0; i < expected.Length; i++)
            {
                phase = ShieldSheenRules.AdvancePhase(phase, 0.25f, 2.5f);
                Assert.Equal(expected[i], phase, 4);
            }
        }

        // ---------- 2. 退化输入：period ≤ 0 / NaN / ±∞ ----------

        [Theory]
        [InlineData(0.4f, 1.0f, 0.0f, 0.4f)]     // period = 0 → 不推进
        [InlineData(0.4f, 1.0f, -2.5f, 0.4f)]    // period < 0 → 不推进
        [InlineData(0.4f, 1.0f, float.NaN, 0.4f)]
        [InlineData(0.4f, 1.0f, float.PositiveInfinity, 0.4f)]
        [InlineData(0.4f, 1.0f, float.NegativeInfinity, 0.4f)]
        // period 退化时入参相位仍要规范化（脏 uvRect 的最后一道闸）
        [InlineData(1.4f, 1.0f, 0.0f, 0.4f)]
        [InlineData(-0.6f, 1.0f, 0.0f, 0.4f)]
        [InlineData(float.NaN, 1.0f, 0.0f, 0.0f)]
        public void AdvancePhase_DegeneratePeriod_ReturnsNormalizedPhase(float phase, float deltaTime, float period, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.AdvancePhase(phase, deltaTime, period), 4);
        }

        // ---------- 3. 退化输入：deltaTime NaN / ±∞ / 0 ----------

        [Theory]
        [InlineData(0.4f, 0.0f, 2.5f, 0.4f)]                    // dt = 0 → 原地
        [InlineData(0.4f, float.NaN, 2.5f, 0.4f)]
        [InlineData(0.4f, float.PositiveInfinity, 2.5f, 0.4f)]
        [InlineData(0.4f, float.NegativeInfinity, 2.5f, 0.4f)]
        [InlineData(2.4f, float.NaN, 2.5f, 0.4f)]               // 退化 dt 也要规范化相位
        public void AdvancePhase_DegenerateDeltaTime_ReturnsNormalizedPhase(float phase, float deltaTime, float period, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.AdvancePhase(phase, deltaTime, period), 4);
        }

        [Fact]
        public void AdvancePhase_OverflowToInfinity_FallsBackToZero()
        {
            // dt 极大 ÷ period 极小 → float 溢出成 +∞；取模对 ∞ 无意义，约定回 0（可渲染相位）
            float phase = ShieldSheenRules.AdvancePhase(0.5f, 1e30f, 1e-30f);
            Assert.Equal(0f, phase, 4);
            Assert.False(float.IsNaN(phase));
            Assert.False(float.IsInfinity(phase));
        }

        [Fact]
        public void AdvancePhase_NeverLeavesUnitInterval()
        {
            // 扫一串边界值，结果必须始终落在 [0,1)：uvRect.x 超界会平铺/错位，NaN 会整层血条消失
            float[] phases = { 0f, 0.9999f, 1f, -1f, 2.5f, -2.5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e20f };
            float[] deltas = { 0f, 0.016f, -0.016f, 1f, -1f, 1e6f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            float[] periods = { 2.5f, 0f, -2.5f, 0.001f, 1e6f, float.NaN, float.PositiveInfinity };
            foreach (float p in phases)
            {
                foreach (float dt in deltas)
                {
                    foreach (float period in periods)
                    {
                        float result = ShieldSheenRules.AdvancePhase(p, dt, period);
                        Assert.False(float.IsNaN(result), $"NaN: phase={p} dt={dt} period={period}");
                        Assert.False(float.IsInfinity(result), $"∞: phase={p} dt={dt} period={period}");
                        Assert.InRange(result, 0f, 0.9999999f);
                    }
                }
            }
        }

        // ---------- 4. 方向符号：视觉朝上 → uvRect.x 增减 ----------
        //
        // 语义（RawImage 的 UV 反直觉，这里必须钉死）：
        //   条内位置 s 的采样横坐标 u = uvRect.x + s；亮带位于 u0 → 出现在 s = u0 - uvRect.x。
        //   故 uvRect.x 递增 = 亮带朝局部 -X 移动。
        //   → 想让流光朝局部 +X（屏幕上方/左→右）流，phase 必须递减 → 返回 -1。

        [Theory]
        // 竖放血条：局部 +X 指向屏幕上方（投影≈+1）→ 朝上流 = 朝局部 +X = phase 递减 → -1
        [InlineData(1f, 0.1f, -1f)]
        [InlineData(0.101f, 0.1f, -1f)]
        // 局部 +X 指向屏幕下方（投影≈-1）→ 朝上流 = 朝局部 -X = phase 递增 → +1
        [InlineData(-1f, 0.1f, 1f)]
        [InlineData(-0.101f, 0.1f, 1f)]
        // 横放血条（|投影| ≤ 死区）→ 固定左→右流动 = 朝局部 +X → -1
        [InlineData(0f, 0.1f, -1f)]
        [InlineData(0.05f, 0.1f, -1f)]
        [InlineData(-0.05f, 0.1f, -1f)]
        [InlineData(0.1f, 0.1f, -1f)]     // 边界含在横放侧（严格 > 才算竖放）
        [InlineData(-0.1f, 0.1f, -1f)]
        // 脏投影 / 非法死区：退回横放默认
        [InlineData(float.NaN, 0.1f, -1f)]
        [InlineData(float.PositiveInfinity, 0.1f, -1f)]
        [InlineData(float.NegativeInfinity, 0.1f, -1f)]
        [InlineData(1f, 0f, -1f)]
        [InlineData(1f, float.NaN, -1f)]
        public void UvScrollSign_MapsVisualDirectionToPhaseSign(float localRightScreenY, float deadZone, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.UvScrollSign(localRightScreenY, deadZone), 4);
        }

        [Fact]
        public void UvScrollSign_UpwardBarWithNegativeSignMovesPhaseBackward()
        {
            // 端到端语义自证：竖放血条（局部 +X = 屏幕上方）取到的符号是 -1，
            // 喂进 AdvancePhase 后相位真的递减 → 亮带朝局部 +X（屏幕上方）移动。
            float sign = ShieldSheenRules.UvScrollSign(1f, 0.1f);
            Assert.Equal(-1f, sign, 4);
            float phase = 0.5f;
            phase = ShieldSheenRules.AdvancePhase(phase, 0.25f * sign, 2.5f);
            Assert.Equal(0.4f, phase, 4);
            Assert.True(phase < 0.5f, "竖放血条的相位必须递减，否则光带朝屏幕下方流");
        }

        // ---------- 5. WrapPhase 归一（推进与宿主侧 offset 叠加共用的 wrap 单源） ----------

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.25f, 0.25f)]
        [InlineData(0.3f, 0.3f)]
        [InlineData(0.9999f, 0.9999f)]
        [InlineData(1f, 0f)]
        [InlineData(1.25f, 0.25f)]
        [InlineData(2.3f, 0.3f)]
        [InlineData(-0.2f, 0.8f)]
        [InlineData(-0.25f, 0.75f)]
        [InlineData(-1f, 0f)]
        [InlineData(-1.25f, 0.75f)]
        [InlineData(2.5f, 0.5f)]
        public void WrapPhase_WrapsIntoUnitInterval(float value, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.WrapPhase(value), 4);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void WrapPhase_DirtyInputBecomesZero(float value)
        {
            Assert.Equal(0f, ShieldSheenRules.WrapPhase(value), 4);
        }

        // ---------- 6. BreatheScale：正弦呼吸 + 端点交换/钳制 ----------

        [Theory]
        // phase 0 → sin=0 → 中点；0.25 → sin=1 → max；0.5 → 中点；0.75 → sin=-1 → min
        [InlineData(0f, 0.8f, 1f, 0.9f)]
        [InlineData(0.25f, 0.8f, 1f, 1f)]
        [InlineData(0.5f, 0.8f, 1f, 0.9f)]
        [InlineData(0.75f, 0.8f, 1f, 0.8f)]
        // min > max 自动交换：两向输入结果一致
        [InlineData(0.25f, 1f, 0.8f, 1f)]
        [InlineData(0.75f, 1f, 0.8f, 0.8f)]
        // 越界相位先规范化：1.25 → 0.25 → max
        [InlineData(1.25f, 0.8f, 1f, 1f)]
        public void BreatheScale_OscillatesBetweenBounds(float phase, float minScale, float maxScale, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.BreatheScale(phase, minScale, maxScale), 4);
        }

        [Theory]
        [InlineData(float.NaN, 1f)]
        [InlineData(float.PositiveInfinity, 1f)]
        [InlineData(float.NegativeInfinity, 1f)]
        [InlineData(1f, float.NaN)]
        [InlineData(1f, float.PositiveInfinity)]
        public void BreatheScale_DirtyBoundsFallBackToNeutral(float bad, float good)
        {
            // 任一端 NaN/∞ → 中性 1（不污染 alpha）
            Assert.Equal(1f, ShieldSheenRules.BreatheScale(0.25f, bad, good), 4);
            Assert.Equal(1f, ShieldSheenRules.BreatheScale(0.25f, good, bad), 4);
        }

        [Fact]
        public void BreatheScale_AlwaysInsideBounds()
        {
            for (int i = 0; i <= 360; i++)
            {
                float value = ShieldSheenRules.BreatheScale(i / 360f, 0.82f, 1f);
                Assert.InRange(value, 0.82f, 1f);
            }
        }

        // ---------- 7. BurstDecay：获盾闪光二次衰减 ----------

        [Theory]
        // (1 - elapsed/duration)²：duration 0.6s
        [InlineData(0f, 0.6f, 1f)]
        [InlineData(-1f, 0.6f, 1f)]        // 触发当帧之前也按满值
        [InlineData(0.3f, 0.6f, 0.25f)]    // (1-0.5)²
        [InlineData(0.15f, 0.6f, 0.5625f)] // (1-0.25)²
        [InlineData(0.6f, 0.6f, 0f)]       // 恰好结束
        [InlineData(5f, 0.6f, 0f)]         // 超出也停 0
        public void BurstDecay_FallsToZeroQuadratically(float elapsed, float duration, float expected)
        {
            Assert.Equal(expected, ShieldSheenRules.BurstDecay(elapsed, duration), 4);
        }

        [Theory]
        [InlineData(0f, 0f)]      // duration = 0
        [InlineData(0f, -1f)]     // duration < 0
        [InlineData(0f, float.NaN)]
        [InlineData(0f, float.PositiveInfinity)]
        [InlineData(float.NaN, 0.6f)]
        [InlineData(float.PositiveInfinity, 0.6f)]
        [InlineData(float.NegativeInfinity, 0.6f)]
        public void BurstDecay_DirtyInputsGiveZero(float elapsed, float duration)
        {
            Assert.Equal(0f, ShieldSheenRules.BurstDecay(elapsed, duration), 4);
        }

        [Fact]
        public void BurstDecay_IsMonotonicNonIncreasing()
        {
            float previous = ShieldSheenRules.BurstDecay(0f, 0.6f);
            for (int i = 1; i <= 600; i++)
            {
                float value = ShieldSheenRules.BurstDecay(i / 1000f, 0.6f);
                Assert.InRange(value, 0f, 1f);
                Assert.True(value <= previous + 1e-6f, "闪光衰减必须单调不增：" + i);
                previous = value;
            }
        }
    }
}
