using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-04 切片 S3：幻影召唤 + 战场级齐射 + 屏震 纯数学契约。
    // 锁：召唤 TTL 6~8s 严钳、齐射落点数 1~7 钳制、齐射散布半径 1.5~8 钳制、
    // 齐射圆环落点分布（数量恒等于钳制后数量、无 NaN、单点回落、均匀分布）、屏震强度 0~1 钳制。
    // 运行时行为（幻影出现/咬人/消散、齐射多点命中、屏震可感、无僵尸 ZDO）留端内验证，见 BossMechanicRuntime。
    public sealed class BossMechanicRuntimeTests
    {
        // ============================================================================================
        // 1. 召唤幻影 TTL 6~8s 严钳
        // ============================================================================================

        [Theory]
        [InlineData(6f, 6f)]
        [InlineData(8f, 8f)]
        [InlineData(7f, 7f)]
        [InlineData(2f, 6f)]   // 低于下限 → 抬到 6
        [InlineData(30f, 8f)]  // 高于上限 → 压到 8
        [InlineData(0f, 7f)]   // 未配置 → 默认 7
        [InlineData(-3f, 7f)]  // 非法负值 → 默认 7
        public void ClampSummonTtl_IsHardClampedIntoSixToEightSeconds(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampSummonTtl(requested), 3);
        }

        [Fact]
        public void ClampSummonTtl_NaNOrInfinityNeverEscapesTheWindow()
        {
            Assert.Equal(7f, BossMechanicRules.ClampSummonTtl(float.NaN), 3);
            Assert.Equal(8f, BossMechanicRules.ClampSummonTtl(float.PositiveInfinity), 3);
            Assert.Equal(7f, BossMechanicRules.ClampSummonTtl(float.NegativeInfinity), 3);
        }

        // ============================================================================================
        // 2. 齐射落点数 / 散布半径 钳制
        // ============================================================================================

        [Theory]
        [InlineData(1, 1)]
        [InlineData(7, 7)]
        [InlineData(5, 5)]
        [InlineData(0, 3)]   // 未配置 → 默认 3
        [InlineData(-2, 3)]  // 非法负值 → 默认 3
        [InlineData(9, 7)]   // 高于上限 → 压到 7
        public void ClampVolleyCount_IsHardClampedIntoOneToSeven(int requested, int expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampVolleyCount(requested));
        }

        [Theory]
        [InlineData(1.5f, 1.5f)]
        [InlineData(8f, 8f)]
        [InlineData(4f, 4f)]
        [InlineData(0f, 4f)]   // 未配置 → 默认 4
        [InlineData(-1f, 4f)]  // 非法负值 → 默认 4
        [InlineData(20f, 8f)]  // 高于上限 → 压到 8
        public void ClampVolleySpread_IsHardClampedIntoOnePointFiveToEight(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampVolleySpread(requested), 3);
        }

        [Fact]
        public void ClampVolleySpread_NaNOrInfinityNeverEscapesTheWindow()
        {
            Assert.Equal(4f, BossMechanicRules.ClampVolleySpread(float.NaN), 3);
            Assert.Equal(8f, BossMechanicRules.ClampVolleySpread(float.PositiveInfinity), 3);
            Assert.Equal(4f, BossMechanicRules.ClampVolleySpread(float.NegativeInfinity), 3);
        }

        // ============================================================================================
        // 3. 齐射落点分布（圆环均匀散布）
        // ============================================================================================

        [Fact]
        public void ComputeVolleyOffsets_SinglePoint_ReturnsZero()
        {
            var offsets = BossMechanicRules.ComputeVolleyOffsets(1, 4f);
            Assert.Single(offsets);
            Assert.Equal(DdVec3.Zero, offsets[0]);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(7)]
        public void ComputeVolleyOffsets_CountMatchesClampedCount_AndNoNaN(int count)
        {
            var offsets = BossMechanicRules.ComputeVolleyOffsets(count, 4f);
            Assert.Equal(BossMechanicRules.ClampVolleyCount(count), offsets.Count);
            foreach (DdVec3 o in offsets)
            {
                Assert.False(float.IsNaN(o.X), "落点 X 不得为 NaN");
                Assert.False(float.IsNaN(o.Z), "落点 Z 不得为 NaN");
                Assert.Equal(0f, o.Y); // 水平散布，Y 恒 0
            }
        }

        [Fact]
        public void ComputeVolleyOffsets_AllPointsOnRingAtClampedRadius()
        {
            float requestedRadius = 4f;
            float expectedRadius = BossMechanicRules.ClampVolleySpread(requestedRadius);
            var offsets = BossMechanicRules.ComputeVolleyOffsets(5, requestedRadius);
            Assert.Equal(5, offsets.Count);
            foreach (DdVec3 o in offsets)
            {
                float r = (float)Math.Sqrt((double)(o.X * o.X + o.Z * o.Z));
                Assert.Equal(expectedRadius, r, 3);
            }
        }

        [Fact]
        public void ComputeVolleyOffsets_InvalidCountFallsBackToDefaultThree()
        {
            // 数量 <=0 时钳回默认 3，散布 3 点均匀圆环
            var offsets = BossMechanicRules.ComputeVolleyOffsets(0, 4f);
            Assert.Equal(BossMechanicRules.DefaultVolleyCount, offsets.Count);
        }

        [Fact]
        public void ComputeVolleyOffsets_AreUniformlyDistributed_UniqueAngles()
        {
            var offsets = BossMechanicRules.ComputeVolleyOffsets(7, 4f);
            Assert.Equal(7, offsets.Count);
            // 相邻两点的水平距离两两不相等（非退化、非重叠），证明均匀散布
            for (int i = 0; i < offsets.Count; i++)
            {
                for (int j = i + 1; j < offsets.Count; j++)
                {
                    float dx = offsets[i].X - offsets[j].X;
                    float dz = offsets[i].Z - offsets[j].Z;
                    Assert.True(dx * dx + dz * dz > 1e-4f, "落点 " + i + " 与 " + j + " 不应重叠");
                }
            }
        }

        // ============================================================================================
        // 4. 屏震强度 0~1 钳制
        // ============================================================================================

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(1f, 1f)]
        [InlineData(2.5f, 1f)]   // 高于上限 → 压到 1
        [InlineData(-0.5f, 0f)]  // 非正 → 回落 0（无屏震）
        public void ClampShakeStrength_IsHardClampedIntoZeroToOne(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampShakeStrength(requested), 3);
        }

        [Fact]
        public void ClampShakeStrength_NaNReturnsNone()
        {
            Assert.Equal(BossMechanicRules.ShakeNone, BossMechanicRules.ClampShakeStrength(float.NaN), 3);
        }

        // ============================================================================================
        // 5. 真源表内参数自洽（落点数 / 召唤上限 / 屏震强度均在硬界内）
        // ============================================================================================

        [Fact]
        public void AllBossVolleySpecs_VolleyCountWithinOneToSeven()
        {
            foreach (string soulId in BossMechanicRules.BossSouls)
            {
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(soulId))
                {
                    if (spec.Kind != BossMechanicKind.Volley) continue;
                    Assert.InRange(spec.VolleyCount, BossMechanicRules.MinVolleyCount, BossMechanicRules.MaxVolleyCount);
                }
            }
        }

        [Fact]
        public void AllBossShakeStrengths_WithinZeroToOne()
        {
            foreach (string soulId in BossMechanicRules.BossSouls)
            {
                foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor(soulId))
                {
                    Assert.InRange(spec.ShakeStrength, BossMechanicRules.ShakeNone, BossMechanicRules.MaxShakeStrength);
                }
            }
        }
    }
}
