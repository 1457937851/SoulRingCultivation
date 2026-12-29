using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-04 切片 S2：实体障碍泛化（冰柱/根须/灰岩）纯数学契约。
    // 锁：各 Boss Obstacle MechanicKey → 视觉类型/数量/尺寸/散布真源、
    // 数量/尺寸/散布钳制、圆环散布偏移（数量恒等于钳制后数量、无 NaN、单点回落、均匀分布）。
    // 运行时行为（生成/可破坏/6~8s 自散/无僵尸 ZDO）留端内验证，见 BossObstacleRuntime。
    public sealed class BossObstacleRuntimeTests
    {
        // ============================================================================================
        // 1. 各 Boss Obstacle MechanicKey → 视觉/几何真源
        // ============================================================================================

        [Theory]
        // S05/S07 两键自 P0 片 2 起走天降陨石驱动（BossMechanicRules.MeteorProfileFor），运行时不再消费本布局
        // （不生成岩柱）；下面两行锁的是已废弃布局行的留存值，仅作校准参考，改值须与 BuildMeteorProfiles 同改防漂移。
        [InlineData("S02_obstacle", BossObstacleVisual.Root, 3, 1.6f, 2.5f)]
        [InlineData("S04_obstacle", BossObstacleVisual.Ice, 4, 1.4f, 3.0f)]
        [InlineData("S05_obstacle", BossObstacleVisual.Rock, 5, 1.3f, 3.5f)]
        [InlineData("S07_obstacle", BossObstacleVisual.Rock, 6, 1.1f, 4.5f)]
        public void ObstacleLayoutFor_KnownKeys_MatchP4VisualAndGeometry(
            string key, BossObstacleVisual visual, int count, float size, float spread)
        {
            BossObstacleLayout layout = BossMechanicRules.ObstacleLayoutFor(key);
            Assert.Equal(visual, layout.Visual);
            Assert.Equal(count, layout.Count);
            Assert.Equal(size, layout.SizeMeters, 3);
            Assert.Equal(spread, layout.SpreadRadiusMeters, 3);
        }

        [Theory]
        [InlineData("S02_obstacle")]
        [InlineData("S04_obstacle")]
        [InlineData("S05_obstacle")]
        [InlineData("S07_obstacle")]
        public void EveryBossObstacleLayout_IsWithinHardBounds(string key)
        {
            BossObstacleLayout layout = BossMechanicRules.ObstacleLayoutFor(key);
            Assert.InRange(layout.Count, BossMechanicRules.MinObstacleCount, BossMechanicRules.MaxObstacleCount);
            Assert.InRange(layout.SizeMeters, BossMechanicRules.MinObstacleSize, BossMechanicRules.MaxObstacleSize);
            Assert.InRange(layout.SpreadRadiusMeters, BossMechanicRules.MinObstacleSpread, BossMechanicRules.MaxObstacleSpread);
        }

        [Fact]
        public void ObstacleLayoutFor_UnknownOrNullKey_FallsBackToDefault()
        {
            Assert.Equal(BossMechanicRules.DefaultObstacleLayout, BossMechanicRules.ObstacleLayoutFor(null));
            Assert.Equal(BossMechanicRules.DefaultObstacleLayout, BossMechanicRules.ObstacleLayoutFor(""));
            Assert.Equal(BossMechanicRules.DefaultObstacleLayout, BossMechanicRules.ObstacleLayoutFor("W01_obstacle"));
            Assert.Equal(BossMechanicRules.DefaultObstacleLayout, BossMechanicRules.ObstacleLayoutFor("S01_volley")); // 非 Obstacle 键
        }

        [Fact]
        public void DefaultObstacleLayout_IsRockThreeWithinBounds()
        {
            Assert.Equal(BossObstacleVisual.Rock, BossMechanicRules.DefaultObstacleLayout.Visual);
            Assert.Equal(3, BossMechanicRules.DefaultObstacleLayout.Count);
            Assert.InRange(BossMechanicRules.DefaultObstacleLayout.SizeMeters, BossMechanicRules.MinObstacleSize, BossMechanicRules.MaxObstacleSize);
            Assert.InRange(BossMechanicRules.DefaultObstacleLayout.SpreadRadiusMeters, BossMechanicRules.MinObstacleSpread, BossMechanicRules.MaxObstacleSpread);
        }

        // ============================================================================================
        // 2. 数量 / 尺寸 / 散布钳制
        // ============================================================================================

        [Theory]
        [InlineData(1, 1)]
        [InlineData(8, 8)]
        [InlineData(3, 3)]
        [InlineData(0, 3)]   // 未配置 → 默认 3
        [InlineData(-2, 3)]  // 非法负值 → 默认 3
        [InlineData(20, 8)]  // 高于上限 → 压到 8
        public void ClampObstacleCount_IsHardClampedIntoOneToEight(int requested, int expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampObstacleCount(requested));
        }

        [Theory]
        [InlineData(0.5f, 0.5f)]
        [InlineData(3.0f, 3.0f)]
        [InlineData(1.5f, 1.5f)]
        [InlineData(0f, 1.5f)]   // 未配置 → 默认 1.5
        [InlineData(-1f, 1.5f)]  // 非法负值 → 默认 1.5
        [InlineData(10f, 3.0f)]  // 高于上限 → 压到 3.0
        public void ClampObstacleSize_IsHardClampedIntoHalfToThree(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampObstacleSize(requested), 3);
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(6f, 6f)]
        [InlineData(3f, 3f)]
        [InlineData(0f, 3f)]   // 未配置 → 默认 3
        [InlineData(-2f, 3f)]  // 非法负值 → 默认 3
        [InlineData(50f, 6f)]  // 高于上限 → 压到 6
        public void ClampObstacleSpread_IsHardClampedIntoOneToSix(float requested, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ClampObstacleSpread(requested), 3);
        }

        [Fact]
        public void ClampObstacleSize_NaNOrInfinityNeverEscapesBounds()
        {
            Assert.Equal(1.5f, BossMechanicRules.ClampObstacleSize(float.NaN), 3);
            Assert.Equal(3.0f, BossMechanicRules.ClampObstacleSize(float.PositiveInfinity), 3);
            Assert.Equal(1.5f, BossMechanicRules.ClampObstacleSize(float.NegativeInfinity), 3);
        }

        // ============================================================================================
        // 3. 圆环散布偏移（落点钳制纯数学）
        // ============================================================================================

        [Fact]
        public void ComputeObstacleOffsets_CountEqualsClampedCount()
        {
            Assert.Equal(3, BossMechanicRules.ComputeObstacleOffsets(0, 3f).Count);   // 0 → 回落默认 3
            Assert.Single(BossMechanicRules.ComputeObstacleOffsets(1, 3f));   // 1 → 单点
            Assert.Equal(8, BossMechanicRules.ComputeObstacleOffsets(99, 3f).Count);  // 超上限 → 压到 8
            Assert.Equal(5, BossMechanicRules.ComputeObstacleOffsets(5, 3f).Count);
        }

        [Fact]
        public void ComputeObstacleOffsets_SingleCount_ReturnsZeroOffset()
        {
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(1, 5f);
            Assert.Single(offsets);
            Assert.True(offsets[0].IsZero);
        }

        [Fact]
        public void ComputeObstacleOffsets_AllPointsSitOnSpreadRadiusRing()
        {
            const int count = 6;
            const float spread = 4f;
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(count, spread);

            Assert.Equal(count, offsets.Count);
            foreach (DdVec3 off in offsets)
            {
                Assert.False(float.IsNaN(off.X));
                Assert.False(float.IsNaN(off.Z));
                Assert.Equal(0f, off.Y);
                Assert.Equal(spread, off.LengthHorizontal, 3);
            }
        }

        [Fact]
        public void ComputeObstacleOffsets_AreUniformlySpacedAroundCircle()
        {
            const int count = 6;
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(count, 3f);

            for (int i = 0; i < count; i++)
            {
                DdVec3 a = offsets[i];
                DdVec3 b = offsets[(i + 1) % count];
                // 相邻两点水平距离应等于弦长 2R·sin(π/n)
                float chord = 2f * 3f * (float)Math.Sin(Math.PI / count);
                Assert.Equal(chord, DdVec3.HorizontalDistance(a, b), 3);
            }
        }

        [Fact]
        public void ComputeObstacleOffsets_SpreadIsClampedBeforeRing()
        {
            // 传一个超上限散布，落点仍应钳在 MaxObstacleSpread
            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(4, 100f);
            Assert.Equal(4, offsets.Count);
            foreach (DdVec3 off in offsets)
            {
                Assert.Equal(BossMechanicRules.MaxObstacleSpread, off.LengthHorizontal, 3);
            }
        }
    }
}
