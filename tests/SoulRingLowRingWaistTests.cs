using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 低环数腰位波（玩家拍板）：开魂升空悬浮的锥顶目标高度在 1~3 环时改以「腰位中心 C」对称分层
    //   n=1 → [C]；n=2 → [C-0.11, C+0.11]；n=3 → [C-0.22, C, C+0.22]（层距仍 0.22m、环序 i=0 最低、C 缺省 0.90m）；
    //   4 环及以上维持原公式 0.28 + i*0.22（9 环玩家逐位零感知变化）。
    // 附带锁两件事：① C 经 [魂环] 开魂悬浮中心高度 F1 可调且越界/NaN 收敛到 [0.30, 3.0]；
    //             ② 环数变更（3→4）导致锥顶目标突变时，控制器层「从旧应用世界位平滑过渡到新时轴位」不瞬移下坠。
    public sealed class SoulRingLowRingWaistTests
    {
        // ---------- 1. 低环数对称分层（C 缺省 0.90m）----------

        [Fact]
        public void ConeTargetHeight_OneTwoThreeRingsFormWaistSymmetricLayers()
        {
            const float c = SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters; // 0.90
            Assert.Equal(0.90f, c, 4);

            // n=1：只有 [C]
            Assert.Equal(0.90f, SoulRingOrbitTimeline.ConeTargetHeight(c, 0, 1), 3);

            // n=2：[C-0.11, C+0.11]
            Assert.Equal(0.79f, SoulRingOrbitTimeline.ConeTargetHeight(c, 0, 2), 3);
            Assert.Equal(1.01f, SoulRingOrbitTimeline.ConeTargetHeight(c, 1, 2), 3);

            // n=3：[C-0.22, C, C+0.22]
            Assert.Equal(0.68f, SoulRingOrbitTimeline.ConeTargetHeight(c, 0, 3), 3);
            Assert.Equal(0.90f, SoulRingOrbitTimeline.ConeTargetHeight(c, 1, 3), 3);
            Assert.Equal(1.12f, SoulRingOrbitTimeline.ConeTargetHeight(c, 2, 3), 3);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(2, -1)] // 偶数环无中位环（对称性已覆盖）
        [InlineData(3, 1)]
        public void ConeTargetHeight_LayersAreSymmetricAroundCenterWithFixedStep(int count, int midIndex)
        {
            const float c = 0.90f;
            // 对称性：第 i 环与镜像环高度关于 C 对称
            for (int i = 0; i < count; i++)
            {
                float h = SoulRingOrbitTimeline.ConeTargetHeight(c, i, count);
                float mirror = SoulRingOrbitTimeline.ConeTargetHeight(c, count - 1 - i, count);
                Assert.Equal(c + (c - h), mirror, 3);
            }
            // 层距恒为 ConeHeightStepMeters（0.22m），且 i=0 最低
            for (int i = 0; i < count - 1; i++)
            {
                float gap = SoulRingOrbitTimeline.ConeTargetHeight(c, i + 1, count)
                    - SoulRingOrbitTimeline.ConeTargetHeight(c, i, count);
                Assert.Equal(SoulRingOrbitTimeline.ConeHeightStepMeters, gap, 3);
            }
            // 中位环恰好落在 C 上（count=1 的唯一位 / count=3 的 index=1；count=2 无中位环）
            if (midIndex >= 0) Assert.Equal(c, SoulRingOrbitTimeline.ConeTargetHeight(c, midIndex, count), 3);
        }

        [Theory]
        [InlineData(1.20f, 0, 1, 1.20f)]
        [InlineData(1.20f, 0, 2, 1.09f)]
        [InlineData(1.20f, 1, 2, 1.31f)]
        [InlineData(1.20f, 0, 3, 0.98f)]
        [InlineData(1.20f, 1, 3, 1.20f)]
        [InlineData(1.20f, 2, 3, 1.42f)]
        [InlineData(0.50f, 0, 3, 0.28f)]
        [InlineData(1.80f, 2, 3, 2.02f)]
        public void ConeTargetHeight_FollowsConfiguredCenter(float center, int index, int count, float expected)
        {
            Assert.Equal(expected, SoulRingOrbitTimeline.ConeTargetHeight(center, index, count), 3);
        }

        // ---------- 2. C 的钳制与 NaN 防护 ----------

        [Fact]
        public void SanitizeFloatCenter_ClampsToRangeAndFallsBackOnNaN()
        {
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterMinMeters, SoulRingOrbitTimeline.SanitizeFloatCenter(-5f), 6);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterMinMeters, SoulRingOrbitTimeline.SanitizeFloatCenter(0f), 6);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterMinMeters, SoulRingOrbitTimeline.SanitizeFloatCenter(0.2999f), 6);
            Assert.Equal(0.30f, SoulRingOrbitTimeline.LowRingFloatCenterMinMeters, 6);
            Assert.Equal(1.234f, SoulRingOrbitTimeline.SanitizeFloatCenter(1.234f), 6);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterMaxMeters, SoulRingOrbitTimeline.SanitizeFloatCenter(99f), 6);
            Assert.Equal(3.0f, SoulRingOrbitTimeline.LowRingFloatCenterMaxMeters, 6);

            float nan = SoulRingOrbitTimeline.SanitizeFloatCenter(float.NaN);
            float posInf = SoulRingOrbitTimeline.SanitizeFloatCenter(float.PositiveInfinity);
            float negInf = SoulRingOrbitTimeline.SanitizeFloatCenter(float.NegativeInfinity);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters, nan, 6);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters, posInf, 6);
            Assert.Equal(SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters, negInf, 6);
            Assert.False(float.IsNaN(nan) || float.IsInfinity(nan));
        }

        [Fact]
        public void ConeTargetHeight_ClampsCenterBeforeLayering()
        {
            // 越界 C 先收敛：0.0 → 0.30（n=3 → 0.08/0.30/0.52）；99 → 3.00（n=3 → 2.78/3.00/3.22）
            Assert.Equal(0.08f, SoulRingOrbitTimeline.ConeTargetHeight(0f, 0, 3), 3);
            Assert.Equal(0.30f, SoulRingOrbitTimeline.ConeTargetHeight(0f, 1, 3), 3);
            Assert.Equal(0.52f, SoulRingOrbitTimeline.ConeTargetHeight(0f, 2, 3), 3);
            Assert.Equal(2.78f, SoulRingOrbitTimeline.ConeTargetHeight(99f, 0, 3), 3);
            Assert.Equal(3.22f, SoulRingOrbitTimeline.ConeTargetHeight(99f, 2, 3), 3);

            // NaN → 默认 0.90（与不传 C 的旧行为一致）
            Assert.Equal(0.68f, SoulRingOrbitTimeline.ConeTargetHeight(float.NaN, 0, 3), 3);
            Assert.Equal(1.12f, SoulRingOrbitTimeline.ConeTargetHeight(float.NaN, 2, 3), 3);
        }

        [Fact]
        public void ConeTargetHeight_DefendsDegenerateIndexAndCount()
        {
            // count<1 按 1 环；index 越界钳到 [0, count-1]
            Assert.Equal(0.90f, SoulRingOrbitTimeline.ConeTargetHeight(0.90f, 0, 0), 3);
            Assert.Equal(0.90f, SoulRingOrbitTimeline.ConeTargetHeight(0.90f, 7, 0), 3);
            Assert.Equal(1.12f, SoulRingOrbitTimeline.ConeTargetHeight(0.90f, 99, 3), 3);
            Assert.Equal(0.68f, SoulRingOrbitTimeline.ConeTargetHeight(0.90f, -3, 3), 3);
        }

        // ---------- 3. 4 环及以上逐位不变（9 环零感知回归锁）----------

        [Fact]
        public void ConeTargetHeight_KeepsLegacyFormulaBitIdenticallyForFourOrMoreRings()
        {
            // 逐位相等（不是「近似」）：4 环及以上走的是与旧实现完全相同的一行算式
            for (int count = 4; count <= 9; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    float legacy = SoulRingOrbitTimeline.ConeHeightBaseMeters + i * SoulRingOrbitTimeline.ConeHeightStepMeters;
                    Assert.Equal(legacy, SoulRingOrbitTimeline.ConeTargetHeight(SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters, i, count));
                    // C 怎么变都不影响 4 环及以上（含越界/NaN）
                    Assert.Equal(legacy, SoulRingOrbitTimeline.ConeTargetHeight(0.30f, i, count));
                    Assert.Equal(legacy, SoulRingOrbitTimeline.ConeTargetHeight(3.0f, i, count));
                    Assert.Equal(legacy, SoulRingOrbitTimeline.ConeTargetHeight(float.NaN, i, count));
                }
            }
        }

        [Fact]
        public void NineRingConeTargetsMatchFrozenLiteralTable()
        {
            // 9 环锥顶高度冻结表（0.28 ~ 2.04m）：改常量/改公式这一条立刻红
            float[] frozen = { 0.28f, 0.50f, 0.72f, 0.94f, 1.16f, 1.38f, 1.60f, 1.82f, 2.04f };
            for (int i = 0; i < frozen.Length; i++)
            {
                Assert.Equal(frozen[i], SoulRingOrbitTimeline.ConeTargetHeight(0.90f, i, 9), 3);
                // 时间轴末端（Stage A 到位那一帧）也必须是这张表
                var pose = SoulRingOrbitTimeline.Evaluate(2.0f, i, 9);
                Assert.Equal(frozen[i], pose.HeightMeters, 3);
                Assert.Equal(0.56f + i * 0.085f, pose.RadiusMeters, 3);
            }
        }

        [Fact]
        public void FourToNineRingEvaluateIsIdenticalWithOrWithoutCenter()
        {
            // 4 环及以上：不管 C 传什么，姿态逐字段一致（含 Stage A 中途、HOLD、收拢、常驻四段相位）
            float[] times = { 0f, 0.5f, 1.5f, 2.0f, 2.5f, 3.9f, 4.2f, 4.6f, 9.0f };
            for (int count = 4; count <= 9; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    for (int t = 0; t < times.Length; t++)
                    {
                        var legacy = SoulRingOrbitTimeline.Evaluate(times[t], i, count);
                        var withHigh = SoulRingOrbitTimeline.Evaluate(times[t], i, count, SoulRingOrbitTimeline.DefaultHoldDuration, 3.0f);
                        var withLow = SoulRingOrbitTimeline.Evaluate(times[t], i, count, SoulRingOrbitTimeline.DefaultHoldDuration, 0.30f);
                        AssertSamePose(legacy, withHigh);
                        AssertSamePose(legacy, withLow);
                    }
                }
            }
        }

        [Fact]
        public void LowRingEvaluateReachesWaistLayersAtStageAEnd()
        {
            for (int count = 1; count <= 3; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    var pose = SoulRingOrbitTimeline.Evaluate(2.0f, i, count);
                    Assert.Equal(SoulRingOrbitTimeline.ConeTargetHeight(0.90f, i, count), pose.HeightMeters, 3);
                    // 半径公式不动：0.56 + i*0.085
                    Assert.Equal(0.56f + i * 0.085f, pose.RadiusMeters, 3);
                    // 呼吸浮沉起点为 0（与阶段 A 末帧连续）
                    Assert.Equal(0f, pose.BobOffsetMeters, 3);
                }
            }
        }

        [Fact]
        public void LowRingEvaluateRisesFromFeetStartToWaistLayer()
        {
            // 升空起点仍 0.10m；1 环（C=0.90）2.0s 到位 0.90m，中段严格介于两者之间
            var start = SoulRingOrbitTimeline.Evaluate(0f, 0, 1);
            Assert.Equal(SoulRingOrbitTimeline.RiseStartHeightMeters, start.HeightMeters, 3);
            var mid = SoulRingOrbitTimeline.Evaluate(1.0f, 0, 1);
            Assert.True(mid.HeightMeters > 0.10f && mid.HeightMeters < 0.90f, "1 环升空中段应介于脚底与腰位之间：" + mid.HeightMeters);
            var apex = SoulRingOrbitTimeline.Evaluate(2.0f, 0, 1);
            Assert.Equal(0.90f, apex.HeightMeters, 3);
            // 旧公式在 1 环时只有 0.28m（脚踝）——新口径必须显著更高
            Assert.True(apex.HeightMeters > 0.28f + 0.5f, "1 环到位高度应抬到腰位而非脚踝");
        }

        // ---------- 4. 收拢段与常驻段不受 C 影响（只经由「收拢起点」间接带入）----------

        [Fact]
        public void PersistentPhaseIsCompletelyIndependentOfCenter()
        {
            for (int count = 1; count <= 3; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    for (float t = 4.6f; t <= 8.0f; t += 0.35f)
                    {
                        var low = SoulRingOrbitTimeline.Evaluate(t, i, count, SoulRingOrbitTimeline.DefaultHoldDuration, 0.30f);
                        var high = SoulRingOrbitTimeline.Evaluate(t, i, count, SoulRingOrbitTimeline.DefaultHoldDuration, 3.0f);
                        // 常驻高度/半径/透明度/自转/收拢权重逐字段一致（贴地常驻与 C 无关）。
                        // 精度 5：collapse=1 时 height=Lerp(cone, persistent, 1) 的浮点展开本身有 ~1e-8 舍入差（两个 C 走的是不同 a 值），
                        // 这是 float 的路径差不是语义差 —— 1e-5 米（0.01mm）远严于任何肉眼可辨尺度。
                        AssertSamePose(low, high, 5);
                        Assert.True(low.HeightMeters >= 0.06f && low.HeightMeters <= 0.22f);
                    }
                }
            }
        }

        [Fact]
        public void CollapsePhaseEndsAtSamePoseRegardlessOfCenter()
        {
            // 默认 hold=2：holdEnd=4.0、收拢 4.0~4.6；4.6s 起两者完全重合（C 只影响收拢起点，不影响终点）
            for (int i = 0; i < 3; i++)
            {
                var low = SoulRingOrbitTimeline.Evaluate(4.6f, i, 3, SoulRingOrbitTimeline.DefaultHoldDuration, 0.30f);
                var high = SoulRingOrbitTimeline.Evaluate(4.6f, i, 3, SoulRingOrbitTimeline.DefaultHoldDuration, 3.0f);
                AssertSamePose(low, high, 5); // 精度 5：Lerp(collapse=1) 的 float 展开有 ~1e-8 路径差，非语义差
                Assert.Equal(1f, low.CollapseWeight, 3);
            }
        }

        // ---------- 5. 3→4 锥顶突变平滑过渡（纯函数 + 整段模拟）----------

        [Fact]
        public void ConeRetargetWeight_HasExactEndpointsAndDecaysMonotonically()
        {
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;
            Assert.Equal(0.25f, s, 6);
            Assert.Equal(1f, SoulRingOrbitTimeline.ConeRetargetWeight(0f, s), 6);      // 起点权重 1：应用值 = 旧位
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(s, s), 6);        // 窗口末尾权重 0：应用值 = 时轴位
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(s * 3f, s), 6);

            float prev = 1f;
            for (int frame = 1; frame * (1f / 60f) < s; frame++)
            {
                float w = SoulRingOrbitTimeline.ConeRetargetWeight(frame / 60f, s);
                Assert.True(w > 0f && w < 1f, "窗口内权重应严格落在 (0,1)：" + w);
                Assert.True(w < prev, "权重应单调下降：" + w + " vs " + prev);
                prev = w;
            }
        }

        [Fact]
        public void ConeRetargetWeight_DefensiveInputs()
        {
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;
            Assert.Equal(1f, SoulRingOrbitTimeline.ConeRetargetWeight(-5f, s), 6);      // 负时间按 0
            Assert.Equal(1f, SoulRingOrbitTimeline.ConeRetargetWeight(float.NaN, s), 6); // NaN 时间按 0
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(0f, 0f), 6);       // 非正窗口 = 不做过渡
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(0f, -1f), 6);
            // NaN/Inf 窗口回落默认真源窗口
            Assert.Equal(1f, SoulRingOrbitTimeline.ConeRetargetWeight(0f, float.NaN), 6);
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(s, float.NaN), 6);
            Assert.Equal(0f, SoulRingOrbitTimeline.ConeRetargetWeight(s, float.PositiveInfinity), 6);
        }

        [Fact]
        public void BlendConeRetargetPose_HitsBothEndpointsExactly()
        {
            float h, r;
            // 过渡首帧：targetNow == targetAtStart（同一帧求值）且 weight=1 → 应用值精确等于 from（零瞬移）
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.28f, 0.60f, 1f, out h, out r);
            Assert.Equal(0.68f, h, 6);
            Assert.Equal(0.60f, r, 6);
            // weight=0 → 精确等于当前时轴位（零残留）
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.30f, 0.61f, 0f, out h, out r);
            Assert.Equal(0.30f, h, 6);
            Assert.Equal(0.61f, r, 6);
            // 目标在动（targetNow ≠ targetAtStart）+ weight=1：保留「起点与起点时轴位之差」全部
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.30f, 0.61f, 1f, out h, out r);
            Assert.Equal(0.70f, h, 5);
            Assert.Equal(0.61f, r, 5);
            // 中间权重：叠加「起点与起点时轴位之差」的一半
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.50f, 0.30f, 0.62f, 0.5f, out h, out r);
            Assert.Equal(0.30f + (0.68f - 0.28f) * 0.5f, h, 5);
            Assert.Equal(0.62f + (0.60f - 0.50f) * 0.5f, r, 5);
            // 防御：NaN 权重按 0、越界钳到 [0,1]
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.30f, 0.61f, float.NaN, out h, out r);
            Assert.Equal(0.30f, h, 6);
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.30f, 0.61f, 9f, out h, out r);
            Assert.Equal(0.70f, h, 5);
            SoulRingOrbitTimeline.BlendConeRetargetPose(0.68f, 0.60f, 0.28f, 0.60f, 0.30f, 0.61f, -9f, out h, out r);
            Assert.Equal(0.30f, h, 6);
        }

        [Theory]
        [InlineData(0.8f)]  // 阶段 A 升空中
        [InlineData(1.5f)]  // 阶段 A 尾段（目标差最大）
        [InlineData(2.5f)]  // 阶段 H 顶点悬浮
        [InlineData(4.2f)]  // 阶段 B 收拢段（未落定）
        public void RingCountChangeThreeToFour_GlidesInsteadOfTeleporting(float changeAt)
        {
            const float dt = 1f / 60f;
            const int frames = 30; // 0.5s，覆盖 0.25s 过渡窗口 + 余量
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;

            for (int i = 0; i < 3; i++)
            {
                // 旧环集最后一帧应用位（过渡未激活时应用值 == 时轴值）与新环集首帧时轴位
                var before = SoulRingOrbitTimeline.Evaluate(changeAt, i, 3);
                var afterFirst = SoulRingOrbitTimeline.Evaluate(changeAt, i, 4);
                float rawJump = Math.Abs(afterFirst.HeightMeters - before.HeightMeters);
                Assert.True(rawJump > 0.2f, "3→4 的锥顶目标差应显著（本用例前提）：" + rawJump);

                float prevApplied = before.HeightMeters;
                float maxStep = 0f;
                float appliedAtWindowEnd = 0f;
                for (int frame = 0; frame <= frames; frame++)
                {
                    float t = frame * dt;
                    var target = SoulRingOrbitTimeline.Evaluate(changeAt + t, i, 4);
                    float w = SoulRingOrbitTimeline.ConeRetargetWeight(t, s);
                    float h, r;
                    SoulRingOrbitTimeline.BlendConeRetargetPose(
                        before.HeightMeters, before.RadiusMeters,
                        afterFirst.HeightMeters, afterFirst.RadiusMeters,
                        target.HeightMeters, target.RadiusMeters,
                        w, out h, out r);

                    if (frame == 0)
                    {
                        // 首帧必须精确落在旧位（否则就是瞬时下坠）
                        Assert.Equal(before.HeightMeters, h, 5);
                        Assert.Equal(before.RadiusMeters, r, 5);
                    }
                    else
                    {
                        maxStep = Math.Max(maxStep, Math.Abs(h - prevApplied));
                    }
                    if (Math.Abs(t - s) < dt * 0.5f) appliedAtWindowEnd = h;
                    prevApplied = h;
                }

                // 过渡结束：与「不接力」的时轴位重合（零残留）
                var settled = SoulRingOrbitTimeline.Evaluate(changeAt + s, i, 4);
                Assert.Equal(settled.HeightMeters, appliedAtWindowEnd, 4);

                // 每帧位移被压到突变的一小部分（60fps 下 ≤ 6cm；旧行为是单帧直接跳 rawJump）
                Assert.True(maxStep < rawJump * 0.5f, "环 " + i + " 单帧位移 " + maxStep + " 不该超过突变的一半 " + rawJump);
                Assert.True(maxStep < 0.06f, "环 " + i + " 单帧位移 " + maxStep + " 超过 6cm 平滑上限（t=" + changeAt + "）");
            }
        }

        [Fact]
        public void RingCountChangeThreeToFour_NewFourthRingStartsAtTimelinePosition()
        {
            // 新加的第 4 环没有旧位可接力：CoopSyncManager 不注入 SeedConeRetarget，首帧直接落当前时轴位
            var fourth = SoulRingOrbitTimeline.Evaluate(1.5f, 3, 4);
            Assert.True(fourth.HeightMeters > SoulRingOrbitTimeline.RiseStartHeightMeters);
            Assert.True(fourth.HeightMeters < SoulRingOrbitTimeline.ConeTargetHeight(0.90f, 3, 4));
            // 半径公式与环数无关：第 4 环锥半径 0.56+3*0.085
            var atApex = SoulRingOrbitTimeline.Evaluate(2.0f, 3, 4);
            Assert.Equal(0.56f + 3 * 0.085f, atApex.RadiusMeters, 3);
            Assert.Equal(0.94f, atApex.HeightMeters, 3);
        }

        // ---------- 5b. 低环腰位记债⑦补测包（4→3 反向降环 / 常驻段环数变更 / HOLD 期 C 突变 / n=1×C=3.0）----------
        // 来源：docs/参数契约.md「低环腰位波记债」⑦（两审建议的未覆盖用例）。纯补测，零产品码改动。

        // ⑦-1 4→3 反向降环：现有用例只覆盖 3→4 升环（锥顶下坠），降环方向是锥顶**上抬**（4 环原公式 0.28+i*0.22
        // → 3 环腰位 0.68/0.90/1.12）。CoopSyncManager 的重建路径与升环同一条（沿用原演出起点 + 三环逐个注入旧应用位），
        // 但方向反了之后「起点高于新时轴位」，接力必须同样首帧精确落旧位、窗口内单调逼近、末尾零残留。
        [Theory]
        [InlineData(0.8f)]  // 阶段 A 升空中
        [InlineData(1.5f)]  // 阶段 A 尾段（目标差最大）
        [InlineData(2.5f)]  // 阶段 H 顶点悬浮
        [InlineData(4.2f)]  // 阶段 B 收拢段（未落定）
        public void RingCountChangeFourToThree_GlidesUpInsteadOfTeleporting(float changeAt)
        {
            const float dt = 1f / 60f;
            const int frames = 30; // 0.5s，覆盖 0.25s 过渡窗口 + 余量
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;

            for (int i = 0; i < 3; i++) // 第 4 环（i=3）在降环后被销毁，只有 0..2 需要接力
            {
                var before = SoulRingOrbitTimeline.Evaluate(changeAt, i, 4);
                var afterFirst = SoulRingOrbitTimeline.Evaluate(changeAt, i, 3);
                float rawJump = Math.Abs(afterFirst.HeightMeters - before.HeightMeters);
                Assert.True(afterFirst.HeightMeters > before.HeightMeters, "4→3 降环是锥顶上抬，前提方向：" + rawJump);
                Assert.True(rawJump > 0.2f, "4→3 的锥顶目标差应显著（本用例前提）：" + rawJump);
                // 半径公式只认 index：降环不改变同一 index 的半径路径（锥半径/常驻半径/收拢权重全与环数无关）
                Assert.Equal(before.RadiusMeters, afterFirst.RadiusMeters);

                float prevApplied = before.HeightMeters;
                float maxStep = 0f;
                float appliedAtWindowEnd = 0f;
                for (int frame = 0; frame <= frames; frame++)
                {
                    float t = frame * dt;
                    var target = SoulRingOrbitTimeline.Evaluate(changeAt + t, i, 3);
                    float w = SoulRingOrbitTimeline.ConeRetargetWeight(t, s);
                    float h, r;
                    SoulRingOrbitTimeline.BlendConeRetargetPose(
                        before.HeightMeters, before.RadiusMeters,
                        afterFirst.HeightMeters, afterFirst.RadiusMeters,
                        target.HeightMeters, target.RadiusMeters,
                        w, out h, out r);

                    if (frame == 0)
                    {
                        Assert.Equal(before.HeightMeters, h, 5);
                        Assert.Equal(before.RadiusMeters, r, 5);
                    }
                    else
                    {
                        maxStep = Math.Max(maxStep, Math.Abs(h - prevApplied));
                    }
                    // 半径全程与时间轴位重合（差值恒 0）：降环不得把环在水平方向拉动
                    Assert.Equal(target.RadiusMeters, r, 6);
                    if (Math.Abs(t - s) < dt * 0.5f) appliedAtWindowEnd = h;
                    prevApplied = h;
                }

                var settled = SoulRingOrbitTimeline.Evaluate(changeAt + s, i, 3);
                Assert.Equal(settled.HeightMeters, appliedAtWindowEnd, 4);
                Assert.True(maxStep < rawJump * 0.5f, "环 " + i + " 单帧位移 " + maxStep + " 不该超过突变的一半 " + rawJump);
                Assert.True(maxStep < 0.06f, "环 " + i + " 单帧位移 " + maxStep + " 超过 6cm 平滑上限（t=" + changeAt + "）");
            }
        }

        // ⑦-2 常驻段环数变更：开魂常驻期（collapse=1，非过渡窗口）吸环/降环时，新环集沿用原演出起点，
        // 旧环集应用位由宿主注入。此时锥顶早已不参与渲染（height=Lerp(...,collapse=1)=常驻基准+微浮），
        // 所以滑移量只等于「常驻基准高度按环数重排的微差」：4→3 时最外环 0.19m 不动、中间环 0.135m 不动、
        // i=2 从 0.08+0.11*2/3=0.1533m 抬到 0.19m ⇒ 3.67cm（= 记债①「≤3.67cm 平滑滑移」的算术出处）。
        [Fact]
        public void RingCountChangeDuringPersistentPhase_SlidesAtMostPersistentBaseDelta()
        {
            const float dt = 1f / 60f;
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;
            // 常驻期起点（默认 hold=2 → holdEnd=4.0、收拢 4.0~4.6；4.6s 起 collapse 恒 1）
            float[] times = { 4.6f, 5.0f, 6.5f, 8.0f };

            float expectedMaxSlide = (SoulRingOrbitTimeline.PersistentBaseHeightMaxMeters
                - SoulRingOrbitTimeline.PersistentBaseHeightMinMeters) / 3f; // 旧环数 4 → 分母 count-1=3
            Assert.Equal(0.036667f, expectedMaxSlide, 5);

            float measuredMax = 0f;
            for (int k = 0; k < times.Length; k++)
            {
                float t0 = times[k];
                for (int i = 0; i < 3; i++)
                {
                    var before = SoulRingOrbitTimeline.Evaluate(t0, i, 4);
                    var afterFirst = SoulRingOrbitTimeline.Evaluate(t0, i, 3);

                    // 前提：这两帧确实在常驻段（收拢权重满格、高度落在契约闭区间内）
                    Assert.Equal(1f, before.CollapseWeight, 6);
                    Assert.Equal(1f, afterFirst.CollapseWeight, 6);
                    Assert.True(before.HeightMeters >= SoulRingOrbitTimeline.PersistentHeightMinMeters
                        && before.HeightMeters <= SoulRingOrbitTimeline.PersistentHeightMaxMeters);
                    Assert.True(afterFirst.HeightMeters >= SoulRingOrbitTimeline.PersistentHeightMinMeters
                        && afterFirst.HeightMeters <= SoulRingOrbitTimeline.PersistentHeightMaxMeters);
                    // 常驻段半径与环数完全无关（0.45+i*0.10）：降环不改变水平摆位
                    Assert.Equal(before.RadiusMeters, afterFirst.RadiusMeters);

                    float slide = Math.Abs(afterFirst.HeightMeters - before.HeightMeters);
                    measuredMax = Math.Max(measuredMax, slide);
                    // 微浮相位只认 index×0.9 与 t，与环数无关 ⇒ 这里的差纯粹是常驻基准重排差
                    Assert.Equal(before.BobOffsetMeters, afterFirst.BobOffsetMeters, 6);
                    Assert.True(slide <= expectedMaxSlide + 1e-5f,
                        "常驻段降环滑移超过记债①口径 3.67cm：i=" + i + " slide=" + slide);

                    // 注入式接力：（首个应用帧 == 旧应用位）→ 0.25s 内单调滑到新时轴位，每帧 ≤ 1/10 的滑移量
                    float prev = before.HeightMeters;
                    float maxStep = 0f;
                    float atEnd = 0f;
                    for (int frame = 0; frame <= 30; frame++)
                    {
                        float ft = frame * dt;
                        var target = SoulRingOrbitTimeline.Evaluate(t0 + ft, i, 3);
                        float w = SoulRingOrbitTimeline.ConeRetargetWeight(ft, s);
                        float h, r;
                        SoulRingOrbitTimeline.BlendConeRetargetPose(
                            before.HeightMeters, before.RadiusMeters,
                            afterFirst.HeightMeters, afterFirst.RadiusMeters,
                            target.HeightMeters, target.RadiusMeters,
                            w, out h, out r);
                        if (frame == 0) Assert.Equal(before.HeightMeters, h, 5);
                        else maxStep = Math.Max(maxStep, Math.Abs(h - prev));
                        Assert.True(h >= SoulRingOrbitTimeline.PersistentHeightMinMeters - 1e-4f
                            && h <= SoulRingOrbitTimeline.PersistentHeightMaxMeters + 1e-4f,
                            "常驻段接力中摆位越出契约闭区间：" + h);
                        if (Math.Abs(ft - s) < dt * 0.5f) atEnd = h;
                        prev = h;
                    }
                    Assert.Equal(SoulRingOrbitTimeline.Evaluate(t0 + s, i, 3).HeightMeters, atEnd, 4);
                    // 单帧位移上限 = 滑移量的 SmoothStep 峰值（6/s × 1/60s ≈ 1/10）＋常驻微浮自身的逐帧动幅
                    // （0.015m × 1.6rad/s ÷ 60fps ≈ 0.4mm；i=0 时滑移为 0，这 0.4mm 是唯一运动）。
                    Assert.True(maxStep <= slide * 0.12f + 0.001f,
                        "常驻段接力单帧位移应被 SmoothStep 压到滑移量的约 1/10：maxStep=" + maxStep + " slide=" + slide);
                }
            }
            // 四个时刻里最坏的滑移就是 i=2 的 3.67cm（记债①的口径数值本身）：比它小说明公式变了
            Assert.Equal(expectedMaxSlide, measuredMax, 5);
        }

        // ⑦-2 附带行为（**离线不可测，本类不重复锁** —— 合入前闸门 N3 裁决）：
        // 常驻段（collapse=1）的 C 突变不得触发自检式接力（`pose.CollapseWeight <= 0f` 门）；
        // 但那是 `DdSoulRingOrbitController.SyncOrbitState` 的帧序行为，离线 xUnit 无 Unity 运行时、
        // 要行为锁必须给控制器留注入缝（属产品码，本单禁改）。
        // 同一守卫子串的源码锁已由 `tests/TrueBodyRingHaloRulesTests.cs` 的
        // `SourceLock_HaloSuppressesConeRetargetSelfCheckAndOwnsAppliedPose` 承担（作用域限定在
        // SyncOrbitState 方法体 + 带反锁）；此处的重复子串锁净新增覆盖为 0，故删除，
        // 不在此另写一份（「锁自称≠锁有效」：子串存在性无法否定 `&& false` 式关断）。
        // 真行为验证归端内回归窗口（开魂常驻期改 F1 开魂悬浮中心高度，观察不出现 0.25s 抬升）。

        // ⑦-3 HOLD 期 C 突变：演出中途改 [魂环] 开魂悬浮中心高度（模拟内存 ConfigEntry 变化，控制器每帧现读），
        // 下一帧锥顶目标突变 → 自检式接力从**上一帧应用位**续接。纯数学侧：n≤3 时 HOLD 高度恰为 C-(n-1)*0.11+i*0.22，
        // 故 ΔC 全部 1:1 传到高度（本用例取 0.90→1.50 = 0.60m），半径/呼吸浮沉与 C 无关。
        [Fact]
        public void CenterChangeDuringHold_GlidesToNewWaistLayersWithoutSnap()
        {
            const float dt = 1f / 60f;
            const int frames = 30;
            float s = SoulRingOrbitTimeline.ConeRetargetSeconds;
            float hold = SoulRingOrbitTimeline.DefaultHoldDuration;
            const float t0 = 2.6f;           // 阶段 H 内（2.0~4.0），非收拢段
            const float oldC = 0.90f;
            const float newC = 1.50f;
            const float deltaC = newC - oldC;

            for (int i = 0; i < 3; i++)
            {
                var prevFrame = SoulRingOrbitTimeline.Evaluate(t0 - dt, i, 3, hold, oldC); // 上一帧应用位（含旧 C）
                var before = SoulRingOrbitTimeline.Evaluate(t0, i, 3, hold, oldC);          // 本帧若不改 C 的时间轴位
                var afterFirst = SoulRingOrbitTimeline.Evaluate(t0, i, 3, hold, newC);      // 改 C 后的时间轴位（接力起点基准）

                Assert.Equal(0f, before.CollapseWeight, 6); // 前提：确在 HOLD 期
                Assert.Equal(deltaC, afterFirst.HeightMeters - before.HeightMeters, 4); // ΔC 1:1 进 HOLD 高度
                Assert.Equal(before.RadiusMeters, afterFirst.RadiusMeters);             // 半径与 C 无关
                Assert.Equal(before.BobOffsetMeters, afterFirst.BobOffsetMeters, 6);    // 呼吸浮沉与 C 无关

                float rawJump = Math.Abs(afterFirst.HeightMeters - prevFrame.HeightMeters);
                Assert.True(rawJump > 0.5f, "HOLD 期 0.6m 的 C 突变应产生显著落差（本用例前提）：" + rawJump);

                float prevApplied = prevFrame.HeightMeters;
                float maxStep = 0f;
                float appliedAtWindowEnd = 0f;
                for (int frame = 0; frame <= frames; frame++)
                {
                    float ft = frame * dt;
                    var target = SoulRingOrbitTimeline.Evaluate(t0 + ft, i, 3, hold, newC);
                    float w = SoulRingOrbitTimeline.ConeRetargetWeight(ft, s);
                    float h, r;
                    SoulRingOrbitTimeline.BlendConeRetargetPose(
                        prevFrame.HeightMeters, prevFrame.RadiusMeters,
                        afterFirst.HeightMeters, afterFirst.RadiusMeters,
                        target.HeightMeters, target.RadiusMeters,
                        w, out h, out r);
                    if (frame == 0)
                    {
                        // 首帧精确等于上一帧应用值：改 cfg 那一帧不允许出现任何跳变
                        Assert.Equal(prevFrame.HeightMeters, h, 5);
                        Assert.Equal(prevFrame.RadiusMeters, r, 5);
                    }
                    else
                    {
                        maxStep = Math.Max(maxStep, Math.Abs(h - prevApplied));
                    }
                    prevApplied = h;
                    if (Math.Abs(ft - s) < dt * 0.5f) appliedAtWindowEnd = h;
                }

                var settled = SoulRingOrbitTimeline.Evaluate(t0 + s, i, 3, hold, newC);
                Assert.Equal(settled.HeightMeters, appliedAtWindowEnd, 4); // 窗口末尾零残留
                // SmoothStep 窗口内每帧最大位移 = 突变 × 1.5/窗口秒数 × 帧长 = 0.6×6/60 = 6cm
                Assert.True(maxStep <= 0.062f, "HOLD 期接力单帧位移超过 6cm 上限：" + maxStep);
            }
        }

        // ⑦-4 n=1 × C=3.0（上限端点）：单环 + 悬浮中心取 [开魂悬浮中心高度] 允许的最大值。
        // 契约：阶段 A 起点仍 0.10m（不因 C 抬高而变），2.0s 到位恰为 3.00m（升 2.9m 长程单调无回折），
        // HOLD 期高度 = 3.00 ± 0.015m，收拢到单环常驻中值 0.135 ± 0.015m；半径全程与 C 无关（0.56→0.45）。
        [Fact]
        public void SingleRingAtMaxCenter_RisesToContractApexAndSettles()
        {
            float c = SoulRingOrbitTimeline.LowRingFloatCenterMaxMeters;
            float hold = SoulRingOrbitTimeline.DefaultHoldDuration;
            Assert.Equal(3.0f, c, 6);
            // 上限含端点：3.0 原样通过，再高才钳
            Assert.Equal(c, SoulRingOrbitTimeline.SanitizeFloatCenter(c), 6);
            Assert.Equal(c, SoulRingOrbitTimeline.SanitizeFloatCenter(c + 0.5f), 6);
            Assert.Equal(c, SoulRingOrbitTimeline.ConeTargetHeight(c, 0, 1), 6);

            // 起点关系：升空起点仍 0.10m（低于锥顶 ⇒ 无下沉回折）
            var start = SoulRingOrbitTimeline.Evaluate(0f, 0, 1, hold, c);
            Assert.Equal(SoulRingOrbitTimeline.RiseStartHeightMeters, start.HeightMeters, 6);
            Assert.True(start.HeightMeters < SoulRingOrbitTimeline.ConeTargetHeight(c, 0, 1));
            Assert.Equal(SoulRingOrbitTimeline.RiseStartRadiusMeters, start.RadiusMeters, 6);

            // 阶段 A（0~2.0s）高度严格单调递增（EaseOutCubic，无 NaN/回折）
            float prev = -1f;
            for (float t = 0f; t <= SoulRingOrbitTimeline.StageAEndSeconds + 1e-4f; t += 0.05f)
            {
                float h = SoulRingOrbitTimeline.Evaluate(t, 0, 1, hold, c).HeightMeters;
                Assert.False(float.IsNaN(h) || float.IsInfinity(h), "阶段 A 高度出现 NaN/Inf：t=" + t);
                Assert.True(h > prev, "阶段 A 高度应严格单调递增：t=" + t + " h=" + h + " prev=" + prev);
                prev = h;
            }

            // 阶段 A 末帧恰为 C；半径 0.56（锥半径基准）；呼吸浮沉起点 0
            var apex = SoulRingOrbitTimeline.Evaluate(SoulRingOrbitTimeline.StageAEndSeconds, 0, 1, hold, c);
            Assert.Equal(c, apex.HeightMeters, 4);
            Assert.Equal(SoulRingOrbitTimeline.ConeRadiusBaseMeters, apex.RadiusMeters, 6);
            Assert.Equal(0f, apex.BobOffsetMeters, 6);

            // HOLD 期：height = C + holdBob ⇒ 恒在 C ± 0.015m
            for (float t = SoulRingOrbitTimeline.StageAEndSeconds; t <= SoulRingOrbitTimeline.StageAEndSeconds + hold; t += 0.05f)
            {
                var pose = SoulRingOrbitTimeline.Evaluate(t, 0, 1, hold, c);
                Assert.Equal(SoulRingOrbitTimeline.ConeRadiusBaseMeters, pose.RadiusMeters, 6);
                Assert.True(Math.Abs(pose.HeightMeters - c) <= SoulRingOrbitTimeline.PersistentBobAmplitudeMeters + 1e-4f,
                    "HOLD 期高度应贴在 C±0.015m：t=" + t + " h=" + pose.HeightMeters);
            }

            // 收拢毕（默认 4.6s）：单环常驻中值 0.135m ± 微浮，collapse 满格，半径 0.45m
            var settled = SoulRingOrbitTimeline.Evaluate(4.6f, 0, 1, hold, c);
            float expectedBase = (SoulRingOrbitTimeline.PersistentBaseHeightMinMeters
                + SoulRingOrbitTimeline.PersistentBaseHeightMaxMeters) * 0.5f;
            Assert.Equal(1f, settled.CollapseWeight, 4);
            Assert.Equal(SoulRingOrbitTimeline.PersistentRadiusBaseMeters, settled.RadiusMeters, 6);
            Assert.True(Math.Abs(settled.HeightMeters - expectedBase) <= SoulRingOrbitTimeline.PersistentBobAmplitudeMeters + 1e-4f,
                "单环常驻应落在 0.135±0.015m：" + settled.HeightMeters);
            Assert.True(settled.HeightMeters >= SoulRingOrbitTimeline.PersistentHeightMinMeters
                && settled.HeightMeters <= SoulRingOrbitTimeline.PersistentHeightMaxMeters);
        }

        // ---------- 6. 宿主接线源码锁（防「写了没人调 / 解析≠消费」）----------

        [Fact]
        public void SourceLock_PluginBindsCenterAsLiteralAndClampsThroughCore()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));

            // 节名/键名必须是字面量（ConfigLocalizationRules 两把正则锁只认字面量）
            Assert.Contains("CfgOrbitFloatCenter = BindLocal(\"魂环\", \"开魂悬浮中心高度\", SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters", plugin);
            // 访问器走 Core 唯一钳制点（NaN/越界不在宿主里再写一份）
            Assert.Contains("return SoulRingOrbitTimeline.SanitizeFloatCenter(CfgOrbitFloatCenter.Value);", plugin);
            Assert.Contains("if (CfgOrbitFloatCenter == null) return SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters;", plugin);
            Assert.Contains("public static float OrbitFloatCenter", plugin);
        }

        [Fact]
        public void SourceLock_ControllerConsumesCenterAndAppliesTransitionPose()
        {
            string visual = StripComments(ReadSource("src", "SoulRingVisual.cs"));

            // 每帧现读（F1 改完下一次开魂即生效）+ 带 center 的重载（解析必须被消费）
            Assert.Contains("float floatCenter = DouluoPlugin.OrbitFloatCenter;", visual);
            Assert.Contains("SoulRingOrbitTimeline.Evaluate(elapsed, RingIndex, RingCount, HoldDuration, floatCenter)", visual);
            Assert.Contains("SoulRingOrbitTimeline.ConeTargetHeight(floatCenter, RingIndex, RingCount)", visual);
            // 过渡数学走 Core 纯函数，控制器只持状态
            Assert.Contains("SoulRingOrbitTimeline.ConeRetargetWeight(Time.time - _retargetStartTime, SoulRingOrbitTimeline.ConeRetargetSeconds)", visual);
            Assert.Contains("SoulRingOrbitTimeline.BlendConeRetargetPose(", visual);
            // 摆位必须用**应用值**（过渡偏移才会真的写进 transform）
            Assert.Contains("appliedHeight, Mathf.Max(0.01f, appliedRadius),", visual);
            // 只有 transition 状态真的写回应用值，探针字段才保持纯时轴值
            Assert.Contains("_lastWorldHeight = pose.HeightMeters;", visual);
            Assert.Contains("_appliedWorldHeight = appliedHeight;", visual);
            // 公开接力入口：宿主重建环集时抓旧位 / 取旧位
            Assert.Contains("public void SeedConeRetarget(float fromHeightMeters, float fromRadiusMeters)", visual);
            Assert.Contains("public bool TryGetAppliedPose(out float heightMeters, out float radiusMeters)", visual);
        }

        [Fact]
        public void SourceLock_ManagerCapturesOldPoseAndSeedsBeforeEnabling()
        {
            string coop = StripComments(ReadSource("src", "CoopSyncManager.cs"));

            int capture = coop.IndexOf("oldCtl.TryGetAppliedPose(out ha[i], out ra[i])", StringComparison.Ordinal);
            int nDecl = coop.IndexOf("int n = state.RingYears.Length;", StringComparison.Ordinal);
            int rebuildDestroy = coop.LastIndexOf("DestroyOrbitRings(pid);", nDecl, StringComparison.Ordinal);
            int seed = coop.IndexOf("ctl.SeedConeRetarget(prevAppliedHeights[i], prevAppliedRadii[i]);", StringComparison.Ordinal);
            int enable = coop.IndexOf("ctl.enabled = true;", StringComparison.Ordinal);

            Assert.True(capture > 0, "重建环集前必须先抓旧环集最后一帧应用世界位");
            Assert.True(rebuildDestroy > capture, "抓取必须在销毁旧环集之前（销毁后旧环对象没了）");
            Assert.True(nDecl > rebuildDestroy, "顺序：抓旧位 → 销毁旧环集 → 重建");
            Assert.True(seed > nDecl, "重建后必须注入接力起点");
            Assert.True(enable > seed, "SeedConeRetarget 必须写在 enabled = true 之前（否则 OnEnable 首帧先把新位写死）");
            // 只有「旧环集存在同序环」才接力：新加的第 4 环直接落当前时轴位
            Assert.Contains("if (prevAppliedHeights != null && i < prevAppliedHeights.Length)", coop);
            // 旧环还没跑过任何一帧（无真实旧位）→ 放弃接力，回退为直落新位
            Assert.Contains("if (oldCtl == null || !oldCtl.TryGetAppliedPose(out ha[i], out ra[i])) { captured = false; break; }", coop);
        }

        // ---------- 7. 文档同步锁（低环腰位 ④）：cfg 行必须与 BindRule 实参/常量对证 ----------

        [Fact]
        public void Docs_ConfigGuideAndManualPinFloatCenterKeyDefaultAndRange()
        {
            float def = SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters;
            float min = SoulRingOrbitTimeline.LowRingFloatCenterMinMeters;
            float max = SoulRingOrbitTimeline.LowRingFloatCenterMaxMeters;

            // 常量真值（文档行必须与这三个值同值，值变而文档不变 ⇒ 红）
            Assert.Equal(0.90f, def, 4);
            Assert.Equal(0.30f, min, 4);
            Assert.Equal(3.0f, max, 4);

            // BindRule 实参对证：默认值来自常量（禁字面量）、节名/键名是字面量、访问器走 Core 钳制单点
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("CfgOrbitFloatCenter = BindLocal(\"魂环\", \"开魂悬浮中心高度\", SoulRingOrbitTimeline.LowRingFloatCenterDefaultMeters", plugin);
            Assert.Contains("return SoulRingOrbitTimeline.SanitizeFloatCenter(CfgOrbitFloatCenter.Value);", plugin);

            // 配置说明.md：键名 + 默认值 + 区间（区间取数值比对，不依赖小数位写法）
            string configRow = SingleRow(ReadDoc("配置说明.md"), "开魂悬浮中心高度");
            // 表格形态：| 键名 | 默认 | 说明 | ⇒ 默认值在第 3 列（Split 后下标 2）
            Assert.Equal(def, ParseCellNumber(configRow, 2), 4);
            AssertRangeRow(configRow, "（米，", min, max);

            // 玩家手册.md：同一键的玩家可见行（表格形态 | | `键名` | 默认 | 说明 | ⇒ 默认值下标 3）
            string manualRow = SingleRow(ReadDoc("玩家手册.md"), "开魂悬浮中心高度");
            Assert.Equal(def, ParseCellNumber(manualRow, 3), 4);
            AssertRangeRow(manualRow, "（米，", min, max);
        }

        // ---------- 辅助 ----------

        private static void AssertSamePose(SoulRingOrbitPose expected, SoulRingOrbitPose actual, int digits = 6)
        {
            Assert.Equal(expected.HeightMeters, actual.HeightMeters, digits);
            Assert.Equal(expected.RadiusMeters, actual.RadiusMeters, digits);
            Assert.Equal(expected.Alpha, actual.Alpha, digits);
            Assert.Equal(expected.SpinDegPerSecond, actual.SpinDegPerSecond, digits);
            Assert.Equal(expected.BobOffsetMeters, actual.BobOffsetMeters, digits);
            Assert.Equal(expected.Lit, actual.Lit);
            Assert.Equal(expected.CollapseWeight, actual.CollapseWeight, digits);
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadDoc(string relative)
        {
            string path = Path.Combine(RepoRoot(), "docs", relative);
            Assert.True(File.Exists(path), "文档不存在：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>取包含 key 的唯一一行（多于一行 ⇒ 红，防“多处写、只改一处”）。</summary>
        private static string SingleRow(string text, string key)
        {
            string hit = null;
            int count = 0;
            foreach (string line in text.Split('\n'))
            {
                if (line.IndexOf(key, StringComparison.Ordinal) < 0) continue;
                hit = line;
                count++;
            }
            Assert.True(count == 1, "文档中「" + key + "」应当恰一行（实际 " + count + " 行）");
            return hit;
        }

        /// <summary>取 markdown 表格行里第 cellIndex 个单元格（Split('|') 后下标）的首个数值。</summary>
        private static float ParseCellNumber(string row, int cellIndex)
        {
            string[] cells = row.Split('|');
            Assert.True(cellIndex < cells.Length, "文档行缺少第 " + (cellIndex + 1) + " 个单元格：" + row);
            return ParseNumberAfter(cells[cellIndex], 0);
        }

        /// <summary>从 idx 起读一个十进制数（跳过非数字/小数点）——用于文档区间数值比对。</summary>
        private static float ParseNumberAfter(string text, int idx)
        {
            int i = Math.Max(0, idx);
            while (i < text.Length && !(char.IsDigit(text[i]) || text[i] == '-')) i++;
            int start = i;
            bool dot = false;
            for (; i < text.Length; i++)
            {
                if (char.IsDigit(text[i])) continue;
                if (text[i] == '.' && !dot) { dot = true; continue; }
                break;
            }
            Assert.True(i > start, "文档行里找不到数值（起点 " + idx + "）");
            return float.Parse(text.Substring(start, i - start), System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>断言 row 里 prefix 之后的「A~B」与常量区间数值相等（不写小数字面量）。</summary>
        private static void AssertRangeRow(string row, string prefix, float expectedMin, float expectedMax)
        {
            int p = row.IndexOf(prefix, StringComparison.Ordinal);
            Assert.True(p >= 0, "文档行缺少区间前缀：" + prefix);
            float lo = ParseNumberAfter(row, p + prefix.Length);
            int tilde = row.IndexOf('~', p + prefix.Length);
            Assert.True(tilde > p, "文档行缺少区间分隔符 ~");
            float hi = ParseNumberAfter(row, tilde + 1);
            Assert.Equal(expectedMin, lo, 4);
            Assert.Equal(expectedMax, hi, 4);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
