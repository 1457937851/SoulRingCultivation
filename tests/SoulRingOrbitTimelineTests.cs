using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 身周魂环三段式演出时间轴：0~2.0s 倒锥升空依序点亮（半径 0.56m+i*0.085m）、2.0~4.0s 顶点 HOLD 悬浮（默认 2s 可调）、
    // 4.0~4.6s SmoothStep 收拢、>=4.6s 贴地常驻 y∈[0.06,0.22]m 且半径 0.45m+i*0.10m（i=0 最内 0.45m、i=8 最外 1.25m）正负角速度交替；
    // 收拢权重 CollapseWeight：阶段 A/HOLD 恒 0、收拢中段单调递增、常驻恒 1（双态贴图切换判据）
    public sealed class SoulRingOrbitTimelineTests
    {
        // ---------- 逐圈延迟点亮 ----------

        [Fact]
        public void Evaluate_RingsLightSequentiallyWithPerRingDelay()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                float delay = i * 0.09f;
                // 环 0 延迟为 0s，开武魂瞬间即点亮，只对 i>0 断言“未到点亮时间”
                if (i > 0)
                {
                    var before = SoulRingOrbitTimeline.Evaluate(delay - 0.001f, i, count);
                    Assert.False(before.Lit, "环 " + i + " 未到点亮时间");
                    Assert.Equal(0f, before.Alpha, 3);
                }

                var at = SoulRingOrbitTimeline.Evaluate(delay, i, count);
                Assert.True(at.Lit, "环 " + i + " 应在 " + delay + "s 点亮");
            }
        }

        [Fact]
        public void Evaluate_AlphaRampsFromZeroToFullAfterLighting()
        {
            var lit = SoulRingOrbitTimeline.Evaluate(0.09f, 1, 9);
            Assert.True(lit.Lit);
            Assert.Equal(0f, lit.Alpha, 3);

            var mid = SoulRingOrbitTimeline.Evaluate(0.15f, 1, 9);
            Assert.True(mid.Alpha > 0f && mid.Alpha < 1f, "点亮后透明度应平滑上升");

            var full = SoulRingOrbitTimeline.Evaluate(0.30f, 1, 9);
            Assert.Equal(1f, full.Alpha, 3);
        }

        [Fact]
        public void Evaluate_LastRingLightDelayIsClampedTo075Seconds()
        {
            const int count = 20;
            // 索引 9 原始延迟 0.81s 应被钳到 0.75s；索引 8（0.72s）不受钳制
            Assert.False(SoulRingOrbitTimeline.Evaluate(0.74f, 9, count).Lit);
            Assert.True(SoulRingOrbitTimeline.Evaluate(0.75f, 9, count).Lit);
            Assert.False(SoulRingOrbitTimeline.Evaluate(0.71f, 8, count).Lit);
            Assert.True(SoulRingOrbitTimeline.Evaluate(0.72f, 8, count).Lit);
        }

        // ---------- 阶段 A（0~2.0s）倒锥升空展开 ----------

        [Theory]
        [InlineData(0.1f)]
        [InlineData(0.5f)]
        [InlineData(1.0f)]
        [InlineData(1.5f)]
        [InlineData(1.9f)]
        public void Evaluate_StageA_HeightAndRadiusStrictlyIncreaseWithRingIndex(float t)
        {
            const int count = 9;
            for (int i = 0; i < count - 1; i++)
            {
                var inner = SoulRingOrbitTimeline.Evaluate(t, i, count);
                var outer = SoulRingOrbitTimeline.Evaluate(t, i + 1, count);
                Assert.True(outer.HeightMeters > inner.HeightMeters, "t=" + t + " 高度未随环序递增");
                Assert.True(outer.RadiusMeters > inner.RadiusMeters, "t=" + t + " 半径未随环序递增");
            }
        }

        [Fact]
        public void Evaluate_StageAStart_RingsRiseFromFeetHeight()
        {
            var p = SoulRingOrbitTimeline.Evaluate(0f, 0, 9);
            Assert.Equal(0.10f, p.HeightMeters, 3);
            Assert.Equal(0f, p.BobOffsetMeters, 3);
        }

        [Fact]
        public void Evaluate_StageAEnd_ReachesInvertedConeTargetsExactly()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var p = SoulRingOrbitTimeline.Evaluate(2.0f, i, count);
                Assert.Equal(0.28f + i * 0.22f, p.HeightMeters, 3);
                Assert.Equal(0.56f + i * 0.085f, p.RadiusMeters, 3);
            }
        }

        [Fact]
        public void Evaluate_StageA_SpinIsThirtySixWithAlternatingSign()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var p = SoulRingOrbitTimeline.Evaluate(1.0f, i, count);
                Assert.Equal((i % 2 == 0) ? 36f : -36f, p.SpinDegPerSecond, 3);
            }
        }

        // ---------- 阶段 H（2.0~4.0s 默认）顶点最佳位置悬浮 ----------

        [Theory]
        [InlineData(2.1f)]
        [InlineData(2.5f)]
        [InlineData(3.0f)]
        [InlineData(3.9f)]
        public void Evaluate_StageH_RingsHoldAtConeApexWithoutEarlyDescent(float t)
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var p = SoulRingOrbitTimeline.Evaluate(t, i, count);
                float cone = 0.28f + i * 0.22f;
                // 高度 = 倒锥顶点 ± 呼吸浮沉 0.015m，绝不提前下落
                Assert.True(Math.Abs(p.HeightMeters - cone) <= 0.015f + 1e-4f, "环 " + i + " 未停在顶点 t=" + t);
                Assert.True(p.HeightMeters > 0.22f, "环 " + i + " 顶点悬浮期高度应高于常驻带上限");
                Assert.Equal(0.56f + i * 0.085f, p.RadiusMeters, 3); // 半径保持顶点值
                Assert.True(p.Lit && p.Alpha == 1f, "HOLD 期应全亮且透明度满值");
                Assert.Equal((i % 2 == 0) ? 36f : -36f, p.SpinDegPerSecond, 3); // 自转继续
                Assert.True(Math.Abs(p.BobOffsetMeters) <= 0.015f + 1e-4f, "呼吸浮沉应限幅 ±0.015m");
            }
        }

        [Fact]
        public void Evaluate_StageH_StartsSeamlesslyFromStageAEnd()
        {
            var atApex = SoulRingOrbitTimeline.Evaluate(2.0f, 4, 9);
            Assert.Equal(0.28f + 4 * 0.22f, atApex.HeightMeters, 3);
            Assert.Equal(0f, atApex.BobOffsetMeters, 3); // 呼吸浮沉起点为 0，与阶段 A 末帧连续衔接

            var justAfter = SoulRingOrbitTimeline.Evaluate(2.001f, 4, 9);
            Assert.True(Math.Abs(justAfter.HeightMeters - atApex.HeightMeters) < 0.002f, "HOLD 起点应连续无跳变");
        }

        [Fact]
        public void Evaluate_StageH_ToStageB_IsContinuousAtHoldEnd()
        {
            var before = SoulRingOrbitTimeline.Evaluate(3.99f, 5, 9);
            var after = SoulRingOrbitTimeline.Evaluate(4.0f, 5, 9);
            // holdEnd 处收拢权重为 0，高度仅由 holdBob 连续演化，无跳变
            Assert.True(Math.Abs(after.HeightMeters - before.HeightMeters) < 0.002f, "HOLD 末帧与收拢起点应连续");
        }

        // ---------- 自定义 HOLD 时长（含负值钳 0） ----------

        [Fact]
        public void Evaluate_CustomHoldDurationZero_SkipsHoldAndCollapsesImmediately()
        {
            // holdDuration=0：无 HOLD，2.0s 起即收拢，2.6s 已入常驻带（与旧两段式时间轴一致）
            var atApex = SoulRingOrbitTimeline.Evaluate(2.0f, 3, 9, 0f);
            Assert.Equal(0.28f + 3 * 0.22f, atApex.HeightMeters, 3);

            var mid = SoulRingOrbitTimeline.Evaluate(2.3f, 3, 9, 0f);
            Assert.True(mid.HeightMeters < atApex.HeightMeters, "hold=0 时 2.3s 应已开始收拢");

            var settled = SoulRingOrbitTimeline.Evaluate(2.6f, 3, 9, 0f);
            Assert.True(settled.HeightMeters >= 0.06f && settled.HeightMeters <= 0.22f, "hold=0 时 2.6s 应已入常驻带");
            Assert.Equal(0.45f + 3 * 0.10f, settled.RadiusMeters, 3);
        }

        [Fact]
        public void Evaluate_CustomHoldDurationLonger_ExtendsHoldBeforeCollapse()
        {
            // holdDuration=3.5：HOLD 至 5.5s，5.5~6.1s 收拢，6.1s 起常驻
            var duringHold = SoulRingOrbitTimeline.Evaluate(5.0f, 2, 9, 3.5f);
            Assert.True(Math.Abs(duringHold.HeightMeters - (0.28f + 2 * 0.22f)) <= 0.015f + 1e-4f, "自定义 HOLD 期未停在顶点");
            Assert.Equal(0.56f + 2 * 0.085f, duringHold.RadiusMeters, 3);
            Assert.Equal(36f, duringHold.SpinDegPerSecond, 3);

            var settling = SoulRingOrbitTimeline.Evaluate(5.8f, 2, 9, 3.5f); // 5.5~6.1 收拢中段
            Assert.True(settling.HeightMeters < duringHold.HeightMeters, "自定义 HOLD 结束前不应提前收拢");

            var settled = SoulRingOrbitTimeline.Evaluate(6.1f, 2, 9, 3.5f);
            Assert.True(settled.HeightMeters >= 0.06f && settled.HeightMeters <= 0.22f);
            Assert.Equal(0.45f + 2 * 0.10f, settled.RadiusMeters, 3);
        }

        [Fact]
        public void Evaluate_NegativeHoldDuration_IsClampedToZero()
        {
            // 负值钳 0：与 hold=0 行为完全一致（2.0s 起收拢、2.6s 常驻）
            var neg = SoulRingOrbitTimeline.Evaluate(2.6f, 0, 3, -3f);
            Assert.True(neg.HeightMeters >= 0.06f && neg.HeightMeters <= 0.22f);
            Assert.Equal(0.45f, neg.RadiusMeters, 3);

            var zero = SoulRingOrbitTimeline.Evaluate(2.6f, 0, 3, 0f);
            Assert.Equal(zero.HeightMeters, neg.HeightMeters, 6);
        }

        // ---------- 阶段 B（默认 4.0~4.6s）SmoothStep 收拢 ----------

        [Fact]
        public void Evaluate_StageBTransition_EndpointsMatchConeAndPersistentPoses()
        {
            var atStart = SoulRingOrbitTimeline.Evaluate(2.0f, 8, 9);
            Assert.Equal(0.28f + 8 * 0.22f, atStart.HeightMeters, 3); // 2.04m（HOLD 起点 = 倒锥顶点精确值）
            Assert.Equal(0.56f + 8 * 0.085f, atStart.RadiusMeters, 3); // 1.24m

            var atEnd = SoulRingOrbitTimeline.Evaluate(4.6f, 8, 9);
            Assert.Equal(0.45f + 8 * 0.10f, atEnd.RadiusMeters, 3); // 1.25m
            Assert.Equal(0.19f, atEnd.HeightMeters - atEnd.BobOffsetMeters, 3); // 常驻基准 0.19m
        }

        [Fact]
        public void Evaluate_StageBTransition_HeightsCollapseBetweenHoldAndPersistentRange()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var atHold = SoulRingOrbitTimeline.Evaluate(2.5f, i, count);
                var atMid = SoulRingOrbitTimeline.Evaluate(4.3f, i, count);
                var atEnd = SoulRingOrbitTimeline.Evaluate(4.6f, i, count);

                Assert.True(atMid.HeightMeters < atHold.HeightMeters, "环 " + i + " 过渡中段未低于 HOLD 顶点");
                Assert.True(atMid.HeightMeters > atEnd.HeightMeters, "环 " + i + " 过渡中段未高于常驻终态");
            }
        }

        // ---------- 收拢权重 CollapseWeight（双态贴图切换判据真源） ----------

        [Fact]
        public void Evaluate_CollapseWeight_IsZeroDuringStageAAndHold()
        {
            // 阶段 A（0s）与 HOLD 期（2.5s）：收拢权重恒 0
            Assert.Equal(0f, SoulRingOrbitTimeline.Evaluate(0f, 3, 9).CollapseWeight, 3);
            Assert.Equal(0f, SoulRingOrbitTimeline.Evaluate(2.5f, 3, 9).CollapseWeight, 3);
            Assert.Equal(0f, SoulRingOrbitTimeline.Evaluate(3.99f, 3, 9).CollapseWeight, 3); // HOLD 末帧仍未收拢
        }

        [Fact]
        public void Evaluate_CollapseWeight_IsMonotonicInsideCollapsePhase()
        {
            // 收拢中段（4.0~4.6s）：∈(0,1) 且严格单调递增
            var a = SoulRingOrbitTimeline.Evaluate(4.1f, 3, 9);
            var b = SoulRingOrbitTimeline.Evaluate(4.3f, 3, 9);
            var c = SoulRingOrbitTimeline.Evaluate(4.5f, 3, 9);
            Assert.True(a.CollapseWeight > 0f && a.CollapseWeight < 1f, "4.1s 权重应 ∈(0,1)");
            Assert.True(b.CollapseWeight > a.CollapseWeight, "4.3s 权重应大于 4.1s");
            Assert.True(c.CollapseWeight > b.CollapseWeight, "4.5s 权重应大于 4.3s");
            Assert.True(c.CollapseWeight < 1f, "4.5s 权重应仍小于 1");
        }

        [Fact]
        public void Evaluate_CollapseWeight_IsOneInPersistentPhase()
        {
            // 常驻阶段（>=4.6s）：收拢权重恒 1（含自定义 HOLD 与负值钳 0 路径）
            Assert.Equal(1f, SoulRingOrbitTimeline.Evaluate(4.6f, 3, 9).CollapseWeight, 3);
            Assert.Equal(1f, SoulRingOrbitTimeline.Evaluate(9.9f, 3, 9).CollapseWeight, 3);
            Assert.Equal(1f, SoulRingOrbitTimeline.Evaluate(2.6f, 3, 9, 0f).CollapseWeight, 3);   // hold=0：2.6s 已常驻
            Assert.Equal(1f, SoulRingOrbitTimeline.Evaluate(2.6f, 0, 3, -3f).CollapseWeight, 3);  // 负值钳 0
        }

        // ---------- 常驻阶段（默认 >= 4.6s）贴地同心悬浮 ----------

        [Fact]
        public void Evaluate_Persistent_HeightStaysWithinClosedBoundsForAllRingCountsAndPhases()
        {
            for (int count = 1; count <= 9; count++)
            {
                for (float t = 4.6f; t <= 14.0f; t += 0.05f)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var p = SoulRingOrbitTimeline.Evaluate(t, i, count);
                        Assert.True(p.HeightMeters >= 0.06f, "height=" + p.HeightMeters + " count=" + count + " i=" + i + " t=" + t);
                        Assert.True(p.HeightMeters <= 0.22f, "height=" + p.HeightMeters + " count=" + count + " i=" + i + " t=" + t);
                        Assert.True(p.BobOffsetMeters >= -0.015f - 1e-4f, "bob=" + p.BobOffsetMeters);
                        Assert.True(p.BobOffsetMeters <= 0.015f + 1e-4f, "bob=" + p.BobOffsetMeters);
                        Assert.True(p.Lit, "常驻阶段所有环均应已点亮");
                        Assert.Equal(1f, p.Alpha, 3);
                    }
                }
            }
        }

        [Fact]
        public void Evaluate_Persistent_RadiusMatchesNarrowSlotConcentricSeparation()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var p = SoulRingOrbitTimeline.Evaluate(5.0f, i, count);
                Assert.Equal(0.45f + i * 0.10f, p.RadiusMeters, 3);
            }
        }

        [Fact]
        public void Evaluate_Persistent_RadiusBaseAndOutermostRingMatchSpec()
        {
            // 常驻第 1 环（i=0）半径 0.45m、第 9 环（i=8）半径 1.25m（§C 窄槽同心分离定案）
            var inner = SoulRingOrbitTimeline.Evaluate(5.0f, 0, 9);
            Assert.Equal(0.45f, inner.RadiusMeters, 3);
            var outer = SoulRingOrbitTimeline.Evaluate(5.0f, 8, 9);
            Assert.Equal(1.25f, outer.RadiusMeters, 3);
        }

        [Fact]
        public void Evaluate_Persistent_AdjacentRingGapWithinBoundsAndStrictlyIncreasing()
        {
            // 任意相邻两环 R_{i+1} - R_i 固定为 0.10m（窄槽 gap），且严格递增绝不叠放
            const int count = 9;
            for (int i = 0; i < count - 1; i++)
            {
                var inner = SoulRingOrbitTimeline.Evaluate(5.0f, i, count);
                var outer = SoulRingOrbitTimeline.Evaluate(5.0f, i + 1, count);
                float gap = outer.RadiusMeters - inner.RadiusMeters;
                Assert.True(Math.Abs(gap - 0.10f) <= 1e-4f,
                    "环 " + i + "→" + (i + 1) + " 间距 " + gap + " 未对齐窄槽 gap 0.10");
                Assert.True(outer.RadiusMeters > inner.RadiusMeters, "环 " + (i + 1) + " 半径未大于环 " + i);
            }
        }

        [Fact]
        public void Evaluate_Persistent_SpinSignAlternatesAndSlowsDown()
        {
            const int count = 9;
            for (int i = 0; i < count; i++)
            {
                var p = SoulRingOrbitTimeline.Evaluate(5.0f, i, count);
                if (i % 2 == 0) Assert.True(p.SpinDegPerSecond > 0f, "偶数环应为正角速度");
                else Assert.True(p.SpinDegPerSecond < 0f, "奇数环应为负角速度");
                Assert.True(Math.Abs(p.SpinDegPerSecond) <= 18f + 1e-3f, "常驻阶段应温和慢转");
            }
        }

        // ---------- 父级缩放反除补偿（CompensateParentScale） ----------

        [Fact]
        public void CompensateParentScale_UnitParentScalePassesThroughUnchanged()
        {
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(0.19f, 0.98f, 1f, 1f, 1f, out localY, out lsx, out lsy, out lsz);
            Assert.Equal(0.19f, localY, 3);
            Assert.Equal(0.98f, lsx, 3);
            Assert.Equal(0.98f, lsy, 3);
            Assert.Equal(0.98f, lsz, 3);
        }

        [Theory]
        [InlineData(1.42f)] // 兽魂附体
        [InlineData(1.85f)] // 70 级武魂真身
        public void CompensateParentScale_WorldHeightAndRadiusAreInvariantUnderUniformPlayerScale(float parentScale)
        {
            // 全环数全相位扫描：补偿后乘回父缩放，世界常驻高度仍严格落在 [0.06m, 0.22m]，世界半径与时间轴目标完全一致
            for (int count = 1; count <= 9; count++)
            {
                for (float t = 4.6f; t <= 14.0f; t += 0.05f)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var pose = SoulRingOrbitTimeline.Evaluate(t, i, count);
                        float localY, lsx, lsy, lsz;
                        SoulRingOrbitTimeline.CompensateParentScale(
                            pose.HeightMeters, pose.RadiusMeters, parentScale, parentScale, parentScale,
                            out localY, out lsx, out lsy, out lsz);

                        float worldHeight = localY * parentScale;
                        Assert.True(worldHeight >= 0.06f, "worldHeight=" + worldHeight + " scale=" + parentScale + " i=" + i + " t=" + t);
                        Assert.True(worldHeight <= 0.22f, "worldHeight=" + worldHeight + " scale=" + parentScale + " i=" + i + " t=" + t);
                        Assert.Equal(pose.HeightMeters, worldHeight, 3);
                        Assert.Equal(pose.RadiusMeters, lsx * parentScale, 3);
                        Assert.Equal(pose.RadiusMeters, lsz * parentScale, 3);
                    }
                }
            }
        }

        [Fact]
        public void CompensateParentScale_ZeroParentScaleIsClampedToAvoidDivisionByZero()
        {
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(0.14f, 0.62f, 0f, 0f, 0f, out localY, out lsx, out lsy, out lsz);

            // 防除零：全部局部值有限非 NaN，且按钳制下限 0.05 乘回仍精确还原目标世界值
            Assert.True(!float.IsNaN(localY) && !float.IsInfinity(localY));
            Assert.True(!float.IsNaN(lsx) && !float.IsInfinity(lsx));
            Assert.True(!float.IsNaN(lsy) && !float.IsInfinity(lsy));
            Assert.True(!float.IsNaN(lsz) && !float.IsInfinity(lsz));
            Assert.Equal(0.14f, localY * 0.05f, 3);
            Assert.Equal(0.62f, lsx * 0.05f, 3);
            Assert.Equal(0.62f, lsz * 0.05f, 3);
        }

        [Fact]
        public void CompensateParentScale_NegativeParentScaleUsesAbsoluteValue()
        {
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(0.14f, 0.62f, -1.42f, -1.42f, -1.42f, out localY, out lsx, out lsy, out lsz);
            Assert.Equal(0.14f, Math.Abs(localY * -1.42f), 3);
            Assert.Equal(0.62f, Math.Abs(lsx * -1.42f), 3);
            Assert.Equal(0.62f, Math.Abs(lsz * -1.42f), 3);
        }

        // ---------- 退化输入防御 ----------

        [Fact]
        public void Evaluate_ClampsDegenerateInputsSafely()
        {
            var negative = SoulRingOrbitTimeline.Evaluate(-5f, 1, 2); // 负时间钳到 0s，环 1 延迟 0.09s 未到
            Assert.False(negative.Lit);
            Assert.Equal(0f, negative.Alpha, 3);

            var zeroCount = SoulRingOrbitTimeline.Evaluate(5f, 0, 0); // count=0 按 1 环处理
            Assert.True(zeroCount.HeightMeters >= 0.06f && zeroCount.HeightMeters <= 0.22f);
            Assert.True(zeroCount.Lit);

            var outOfRangeIndex = SoulRingOrbitTimeline.Evaluate(5f, 99, 3); // 索引钳到 2
            Assert.Equal(0.45f + 2 * 0.10f, outOfRangeIndex.RadiusMeters, 3);
            Assert.True(outOfRangeIndex.SpinDegPerSecond > 0f, "钳制后索引 2 为偶数环");
        }
    }
}
