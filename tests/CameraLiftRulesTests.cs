using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m18 真身相机抬高（片 1）：纯规则边界锁。
    // 目标：证明「非法高度一律不抬 / 公式与封顶是唯一真源 / 第一人称下限与顶棚钳制退化安全 /
    // 端内覆盖与陨石压制状态成对可清」，为片 2 的 Harmony 补丁提供可离线验证的数值底座。
    //
    // 本类会改 CameraLiftRules 的**静态运行时态**（dd_camtune 覆盖 / 陨石压制计数）——按仓库惯例（同
    // SkillTrueBodyVariantRegistry）用 [Collection] 把触碰同一份静态态的测试类串行化，防并行互踩。
    [Collection("CameraLiftState")]
    public sealed class CameraLiftRulesTests
    {
        // ---------- 1. 高度清洗：NaN / ±Inf / 负值 / 0 一律 0 ----------

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-1f)]
        [InlineData(-0.0001f)]
        [InlineData(0f)]
        public void SanitizeHeight_InvalidInputsCollapseToZero(float raw)
        {
            Assert.Equal(0f, CameraLiftRules.SanitizeHeight(raw));
            // 下游两个公式在非法高度上必须一起哑火（不是只有清洗函数记得判）
            Assert.Equal(0f, CameraLiftRules.LiftMeters(raw));
            Assert.Equal(0f, CameraLiftRules.BackMeters(raw));
        }

        [Fact]
        public void SanitizeHeight_PositiveFinitePassesThrough()
        {
            Assert.Equal(17.47f, CameraLiftRules.SanitizeHeight(17.47f), 4);
            Assert.Equal(0.01f, CameraLiftRules.SanitizeHeight(0.01f), 4);
        }

        // ---------- 2. 公式与尘裁决数值：统一公式，不按 soulId 降档 ----------

        [Fact]
        public void LiftMeters_FollowsUnifiedFormula_S03CaseIsNotDowngraded()
        {
            // S03 17.47m ⇒ 0.55×17.47−1.2 = 8.4085m（尘裁决 ④：照算，不单独降档）
            Assert.Equal(8.4085f, CameraLiftRules.LiftMeters(17.47f), 3);
            // 斜率/截距常量为唯一真源
            Assert.Equal(0.55f, CameraLiftRules.LiftPerHeight);
            Assert.Equal(1.2f, CameraLiftRules.LiftBaseMeters);
        }

        [Fact]
        public void BackMeters_FollowsUnifiedFormula()
        {
            // 17.47m ⇒ 0.85×17.47−2.0 = 12.8495m（未到 14m 帽）
            Assert.Equal(12.8495f, CameraLiftRules.BackMeters(17.47f), 3);
            Assert.Equal(0.85f, CameraLiftRules.BackPerHeight);
            Assert.Equal(2.0f, CameraLiftRules.BackBaseMeters);
        }

        [Fact]
        public void SmallHeights_BelowIntercepts_ProduceZeroOffset()
        {
            // lift 零点 = 1.2/0.55 ≈ 2.1818m；back 零点 = 2.0/0.85 ≈ 2.3529m
            Assert.Equal(0f, CameraLiftRules.LiftMeters(2.18f));
            Assert.Equal(0f, CameraLiftRules.BackMeters(2.18f));
            Assert.Equal(0f, CameraLiftRules.LiftMeters(2.0f));
            Assert.Equal(0f, CameraLiftRules.BackMeters(2.0f));
            // 3m 小兽：位移很小（观感≈不抬），但公式仍如实给出
            Assert.Equal(0.45f, CameraLiftRules.LiftMeters(3f), 3);
            Assert.Equal(0.55f, CameraLiftRules.BackMeters(3f), 3);
        }

        [Fact]
        public void Caps_AreNineAndFourteenMeters()
        {
            Assert.Equal(9f, CameraLiftRules.LiftCapMeters);
            Assert.Equal(14f, CameraLiftRules.BackCapMeters);
            Assert.Equal(9f, CameraLiftRules.LiftMeters(1000f));
            Assert.Equal(14f, CameraLiftRules.BackMeters(1000f));
            // float.MaxValue 也不溢出成 Infinity
            Assert.Equal(9f, CameraLiftRules.LiftMeters(float.MaxValue));
            Assert.Equal(14f, CameraLiftRules.BackMeters(float.MaxValue));
        }

        [Fact]
        public void Offsets_AreMonotonicNonDecreasing_UntilCap()
        {
            float prevLift = -1f;
            float prevBack = -1f;
            for (float h = 0f; h <= 100f; h += 0.5f)
            {
                float lift = CameraLiftRules.LiftMeters(h);
                float back = CameraLiftRules.BackMeters(h);
                Assert.True(lift >= prevLift, "lift 在 H=" + h + " 处回退");
                Assert.True(back >= prevBack, "back 在 H=" + h + " 处回退");
                Assert.True(lift <= CameraLiftRules.LiftCapMeters + 1e-4f);
                Assert.True(back <= CameraLiftRules.BackCapMeters + 1e-4f);
                prevLift = lift;
                prevBack = back;
            }
        }

        // ---------- 3. R2 第一人称下限 ----------

        [Fact]
        public void DistanceGate_FirstPersonGetsMinimumBackOffset()
        {
            Assert.Equal(1.2f, CameraLiftRules.MinFpsBackMeters);
            Assert.Equal(0f, CameraLiftRules.FpsDistanceThreshold);

            // m_distance <= 0 = 第一人称（相机在眼位=龙头内部）⇒ 下限 1.2m（G1：是下限，不是叠加量）
            Assert.Equal(1.2f, CameraLiftRules.DistanceGate(0f));
            Assert.Equal(1.2f, CameraLiftRules.DistanceGate(-0.5f));
            // 第三人称已有自己的 m_distance 后撤，不再叠加（无下限）
            Assert.Equal(0f, CameraLiftRules.DistanceGate(0.01f));
            Assert.Equal(0f, CameraLiftRules.DistanceGate(4f));
        }

        [Fact]
        public void DistanceGate_NonFiniteDistanceIsTreatedAsThirdPerson()
        {
            // 反射口径异常不在本函数崩：宿主另有有限性门（R7 不抬升降级），这里保守给 0
            Assert.Equal(0f, CameraLiftRules.DistanceGate(float.NaN));
            Assert.Equal(0f, CameraLiftRules.DistanceGate(float.PositiveInfinity));
            Assert.Equal(0f, CameraLiftRules.DistanceGate(float.NegativeInfinity));
        }

        // ---------- 3b. G1（2026-12-04 尘拍板）：后撤量严格下限 max(back, 1.2m) ----------

        /// <summary>
        /// G2/G1 影子 oracle：**独立照抄**「公式后撤」与「第一人称下限」两个口径，不调 CameraLiftRules。
        /// 为什么不调被测实现：跟着实现算就是自己跟自己比——「删掉下限贡献」「改 max 为加号」两种漂移都会永远绿。
        /// </summary>
        private static float ShadowFormulaBack(float worldHeight)
        {
            if (float.IsNaN(worldHeight) || float.IsInfinity(worldHeight) || worldHeight <= 0f) return 0f;
            float raw = 0.85f * worldHeight - 2.0f;
            if (raw <= 0f) return 0f;
            return raw < 14f ? raw : 14f;
        }

        /// <summary>影子口径的下限值：第一人称 1.2m，第三人称无下限 0。</summary>
        private static float ShadowFpsFloor(float cameraDistance)
        {
            if (float.IsNaN(cameraDistance) || float.IsInfinity(cameraDistance)) return 0f;
            return cameraDistance <= 0f ? 1.2f : 0f;
        }

        [Theory]
        // 大龙（S03 H=17.47）第一人称：公式 12.8495 已 > 1.2 ⇒ **不补**（含下限与剔除下限同值：这就是 G1「够了不动」；
        // 旧叠加式在此给 14.0495m，是 G1 要除掉的越帽值）
        [InlineData(17.47f, 0f, 12.8495f, 12.8495f)]
        // 大龙第三人称：同上，含/剔除同值
        [InlineData(17.47f, 4f, 12.8495f, 12.8495f)]
        // 小兽（H=3）第一人称：公式 0.55 < 1.2 ⇒ 补到下限（真分歧）
        [InlineData(3f, 0f, 1.2f, 0.55f)]
        // H=2.18（公式零点）第一人称：0 < 1.2 ⇒ 补到下限（真分歧）
        [InlineData(2.18f, 0f, 1.2f, 0f)]
        // H=2.18 第三人称：无下限 ⇒ 0 原样（含/剔除同值，因为下限贡献本来就是 0）
        [InlineData(2.18f, 4f, 0f, 0f)]
        // G1 核心不变量：再高也是 14m 封顶（第一人称也不例外）
        [InlineData(1000f, 0f, 14f, 14f)]
        // 高度量不到（NaN）：公式 0 ⇒ 仍补到第一人称下限
        [InlineData(float.NaN, 0f, 1.2f, 0f)]
        public void ComposedBackMeters_IsStrictLowerBound_MaxNotSum(float height, float distance,
            float expectedWithFloor, float expectedWithoutFloor)
        {
            float actual = CameraLiftRules.ComposedBackMeters(height, distance);

            // ① 实际值必须命中「含下限贡献」侧
            Assert.Equal(expectedWithFloor, actual, 4);
            Assert.Equal(ShadowWithFloor(height, distance), actual, 4);

            // ② 每例强制分歧断言（分歧性本身要被断言，不是默默允许）：
            //    含/剔除两侧影子期望真的不同 ⇒ 实际值还必须**同时**不等于剔除侧（真分歧，不是恰好撞值）；
            //    两侧影子相同（InlineData 注释已逐条说明原因：公式后撤本就 > 下限，或无下限态）⇒ 实际值等于剔除侧。
            float withoutFloor = ShadowFormulaBack(height);
            Assert.Equal(expectedWithoutFloor, withoutFloor, 4);
            bool mustDiverge = Math.Abs(expectedWithFloor - expectedWithoutFloor) > 1e-4f;
            Assert.Equal(mustDiverge, Math.Abs(actual - withoutFloor) > 1e-4f);
        }

        /// <summary>影子口径的「含下限」合成值（与实现同义但独立书写，作区分度 oracle）。</summary>
        private static float ShadowWithFloor(float worldHeight, float cameraDistance)
        {
            float back = ShadowFormulaBack(worldHeight);
            float floor = ShadowFpsFloor(cameraDistance);
            return back < floor ? floor : back;
        }

        [Fact]
        public void ComposedBackMeters_S03FirstPerson_IsNotOverlayBeyondCap()
        {
            // 端内回归实证过的旧值：叠加式在 S03（H=17.47）第一人称给 14.05m（超 14m 封顶）——
            // G1 之后必须是 12.85m，且**恰好等于**第三人称同值（第一人称不再多出一截）。
            float fps = CameraLiftRules.ComposedBackMeters(17.47f, 0f);
            float third = CameraLiftRules.ComposedBackMeters(17.47f, 3f);
            Assert.Equal(12.8495f, fps, 3);
            Assert.Equal(third, fps, 4);
            Assert.True(fps <= CameraLiftRules.BackCapMeters,
                "第一人称后撤越过了 " + CameraLiftRules.BackCapMeters + "m 封顶：" + fps);
        }

        // ---------- 4. R1 顶棚/洞穴钳制 ----------

        [Fact]
        public void ClampByHeadroom_ClampsToHeadroomMinusPadding()
        {
            Assert.Equal(0.15f, CameraLiftRules.HeadroomPaddingMeters);
            // 头顶 3m 净空 ⇒ 最多抬 2.85m
            Assert.Equal(2.85f, CameraLiftRules.ClampByHeadroom(8.4f, 3f), 3);
            // 净空足够 ⇒ 原样
            Assert.Equal(8.4f, CameraLiftRules.ClampByHeadroom(8.4f, 20f), 3);
            // 净空恰好等于余量 ⇒ 0
            Assert.Equal(0f, CameraLiftRules.ClampByHeadroom(8.4f, 0.15f));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void ClampByHeadroom_DegenerateHeadroomDoesNotLift(float headroom)
        {
            // 「退化不抬」：命中距离 0（球投起点已在碰撞体内）/ 非法值 ⇒ 抬高 0
            Assert.Equal(0f, CameraLiftRules.ClampByHeadroom(8.4f, headroom));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void ClampByHeadroom_NonPositiveLiftStaysZero(float lift)
        {
            Assert.Equal(0f, CameraLiftRules.ClampByHeadroom(lift, 5f));
        }

        [Fact]
        public void ClampByHeadroom_WallBehindHead_LowersFpsMinimumToo()
        {
            // G3 贴墙：同一份口径也钳「沿后撤方向」量到的后撤量。墙在 0.5m ⇒ 连 1.2m 的第一人称下限
            // 也压到 0.35m（几何优先于观感：硬推 1.2m 就是把相机推进岩体，原版 CollideRay2 本来也会压到 0）。
            Assert.Equal(0.35f, CameraLiftRules.ClampByHeadroom(CameraLiftRules.MinFpsBackMeters, 0.5f), 3);
        }

        // ---------- 4b. G3（三审几何盲区）：低头时后撤带向上分量，也吃头顶净空预算 ----------

        [Theory]
        [InlineData(5f)]    // 俯角小：后撤向上分量 sin5°×12.85 ≈ 1.12m
        [InlineData(10f)]   // 俯角小（多一档）：≈ 2.23m
        [InlineData(30f)]   // 俯角中：0.5×12.85 ≈ 6.43m
        [InlineData(60f)]   // 俯角大：0.866×12.85 ≈ 11.13m
        public void ClampRiseByHeadroom_HeadDown_NeverExceedsHeadroomBudget(float pitchDegrees)
        {
            float upY = (float)Math.Sin(pitchDegrees * Math.PI / 180.0);
            const float lift0 = 8.4085f;   // S03 公式值
            const float back0 = 12.8495f;
            const float clearance = 6f;    // 贴墙/低天花板：头顶净空 6m

            float rise0 = CameraLiftRules.RiseMeters(lift0, back0, upY);
            Assert.True(rise0 > clearance,
                "用例前提：俯角 " + pitchDegrees + "° 的合成上升量 " + rise0 + "m 必须超过净空 " + clearance + "m");

            CameraLiftOffset clamped = CameraLiftRules.ClampRiseByHeadroom(lift0, back0, upY, clearance);
            float rise = CameraLiftRules.RiseMeters(clamped.Lift, clamped.Back, upY);

            // ① 核心不变量：合成上升量落在「净空 − 余量」内（G3 要的就是这一条）
            Assert.True(rise <= clearance - CameraLiftRules.HeadroomPaddingMeters + 1e-3f,
                "俯角 " + pitchDegrees + "° 合成上升量 " + rise + "m 顶穿了净空预算");
            // ② 两分量等比收缩（保持合成位移方向不变），且都比原值小
            Assert.True(clamped.Lift < lift0);
            Assert.True(clamped.Back < back0);
            Assert.Equal(clamped.Lift / lift0, clamped.Back / back0, 3);
            // ③ 不是「归零保平安」：仍然留有一部分位移（否则等于又埋回龙头）
            Assert.True(clamped.Lift > 0f && clamped.Back > 0f);
        }

        [Fact]
        public void ClampRiseByHeadroom_HeadDownPreservesTheComposedDirection()
        {
            // 方向不变直证：合成向量（up×lift + 后撤方向×back）在等比收缩前后必须平行（叉积为零）。
            // 后撤方向取俯角 30° 下的 -forward = (0, sin30°, -cos30°)，只用纯数学、不碰 UnityEngine。
            float upY = 0.5f;
            float horizontal = (float)-Math.Cos(30.0 * Math.PI / 180.0);
            const float lift0 = 8.4085f;
            const float back0 = 12.8495f;

            CameraLiftOffset clamped = CameraLiftRules.ClampRiseByHeadroom(lift0, back0, upY, 6f);

            // 原向量 v0 = (h0, y0)、新向量 v1 = (h1, y1)：叉积 h0*y1 − y0*h1 应为 0
            float h0 = horizontal * back0;
            float y0 = lift0 + upY * back0;
            float h1 = horizontal * clamped.Back;
            float y1 = clamped.Lift + upY * clamped.Back;
            Assert.Equal(0f, h0 * y1 - y0 * h1, 3);
            Assert.True(Math.Abs(h1) > 0f && y1 > 0f, "收缩后两分量都必须仍为正");
        }

        [Theory]
        [InlineData(0f)]    // 平视：后撤无向上分量
        [InlineData(-30f)]  // 仰视：后撤向下（更不可能顶天花板）
        public void ClampRiseByHeadroom_LevelOrUpwardLook_KeepsBackUntouched(float pitchDegrees)
        {
            // 回归风险最小化：后撤没向上分量时口径与 G3 之前**逐字相同**（只钳 lift，back 原样）。
            float upY = (float)Math.Sin(pitchDegrees * Math.PI / 180.0);
            CameraLiftOffset clamped = CameraLiftRules.ClampRiseByHeadroom(8.4f, 12.85f, upY, 3f);
            Assert.Equal(CameraLiftRules.ClampByHeadroom(8.4f, 3f), clamped.Lift, 3);
            Assert.Equal(12.85f, clamped.Back, 3);
            // 净空大于抬高量 ⇒ 不钳（与老口径一致）
            CameraLiftOffset roomy = CameraLiftRules.ClampRiseByHeadroom(8.4f, 12.85f, upY, 20f);
            Assert.Equal(8.4f, roomy.Lift, 3);
            Assert.Equal(12.85f, roomy.Back, 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(-1f)]
        public void ClampRiseByHeadroom_DegenerateClearance_DegradesWithoutThrowing(float clearance)
        {
            // 平视退化：只把 lift 归零，back 原样保住（保住 m8 以来的默认后撤）
            CameraLiftOffset level = CameraLiftRules.ClampRiseByHeadroom(8.4f, 12.85f, 0f, clearance);
            Assert.Equal(0f, level.Lift);
            Assert.Equal(12.85f, level.Back, 3);
            // 低头退化：几何上没有任何空间 ⇒ 两分量归零（宁可不位移也不顶穿）
            CameraLiftOffset headDown = CameraLiftRules.ClampRiseByHeadroom(8.4f, 12.85f, 0.866f, clearance);
            Assert.Equal(0f, headDown.Lift);
            Assert.Equal(0f, headDown.Back);
        }

        [Fact]
        public void RiseMeters_CountsOnlyTheUpwardPartOfBack()
        {
            Assert.Equal(8.4f, CameraLiftRules.RiseMeters(8.4f, 12.85f, 0f), 3);
            Assert.Equal(8.4f, CameraLiftRules.RiseMeters(8.4f, 12.85f, -0.5f), 3);   // 仰视不计
            Assert.Equal(8.4f + 0.5f * 12.85f, CameraLiftRules.RiseMeters(8.4f, 12.85f, 0.5f), 3);
            // 入参清洗：非法值一律当 0（与其它规则函数同口径）
            Assert.Equal(0f, CameraLiftRules.RiseMeters(float.NaN, float.NaN, float.NaN));
            Assert.Equal(0f, CameraLiftRules.RiseMeters(-3f, -3f, 0.5f));
        }

        // ---------- 5. R11 双条件门 ----------

        [Fact]
        public void ShouldLift_RequiresCloneAndUsableHeight()
        {
            // 器武魂/附体：没有克隆体 ⇒ 天然排除，哪怕高度值再大
            Assert.False(CameraLiftRules.ShouldLift(false, 17.47f));
            // 有克隆体但高度不可测 ⇒ 不抬
            Assert.False(CameraLiftRules.ShouldLift(true, 0f));
            Assert.False(CameraLiftRules.ShouldLift(true, -3f));
            Assert.False(CameraLiftRules.ShouldLift(true, float.NaN));
            Assert.False(CameraLiftRules.ShouldLift(true, float.PositiveInfinity));
            // 有克隆体 + 合法高度 ⇒ 抬（3m 小兽 back 0.55 > 0 也算；1m 两分量皆 0 ⇒ 不抬）
            Assert.True(CameraLiftRules.ShouldLift(true, 17.47f));
            Assert.True(CameraLiftRules.ShouldLift(true, 3f));
            Assert.False(CameraLiftRules.ShouldLift(true, 1f));
        }

        // ---------- 6. dd_camtune 端内覆盖状态 ----------

        [Fact]
        public void Tune_SetShowClear_RoundTrip()
        {
            try
            {
                CameraLiftRules.ClearTune();
                Assert.False(CameraLiftRules.TuneActive);

                Assert.True(CameraLiftRules.TrySetTune(8.4f, 12.85f));
                Assert.True(CameraLiftRules.TuneActive);
                Assert.Equal(8.4f, CameraLiftRules.TuneLift, 3);
                Assert.Equal(12.85f, CameraLiftRules.TuneBack, 3);

                // 允许 0（对照默认公式的 A/B 观感）
                Assert.True(CameraLiftRules.TrySetTune(0f, 0f));
                Assert.Equal(0f, CameraLiftRules.TuneLift);
                Assert.Equal(0f, CameraLiftRules.TuneBack);

                CameraLiftRules.ClearTune();
                Assert.False(CameraLiftRules.TuneActive);
            }
            finally
            {
                CameraLiftRules.ClearTune();
            }
        }

        [Theory]
        [InlineData(-1f, 5f)]
        [InlineData(5f, -1f)]
        [InlineData(float.NaN, 5f)]
        [InlineData(5f, float.NaN)]
        [InlineData(float.PositiveInfinity, 5f)]
        [InlineData(5f, float.NegativeInfinity)]
        [InlineData(51f, 5f)]
        [InlineData(5f, 51f)]
        public void Tune_InvalidValuesRejectedWithoutMutatingState(float lift, float back)
        {
            try
            {
                CameraLiftRules.ClearTune();
                Assert.False(CameraLiftRules.TrySetTune(lift, back));
                Assert.False(CameraLiftRules.TuneActive);
                Assert.Equal(0f, CameraLiftRules.TuneLift);
                Assert.Equal(0f, CameraLiftRules.TuneBack);
                Assert.Equal(50f, CameraLiftRules.MaxTuneMeters);
            }
            finally
            {
                CameraLiftRules.ClearTune();
            }
        }

        // ---------- 7. R6 陨石压制计数（成对 + 下限 0） ----------

        [Fact]
        public void Suppression_CountsEntriesAndReleasesNeverGoNegative()
        {
            try
            {
                CameraLiftRules.ResetOnExitWorld();
                Assert.False(CameraLiftRules.Suppressed);
                Assert.Equal(0, CameraLiftRules.SuppressedCount);

                Assert.Equal(1, CameraLiftRules.Suppress());
                Assert.True(CameraLiftRules.Suppressed);
                Assert.Equal(2, CameraLiftRules.Suppress());
                Assert.Equal(2, CameraLiftRules.SuppressedCount);

                Assert.Equal(1, CameraLiftRules.Release());
                Assert.True(CameraLiftRules.Suppressed);
                Assert.Equal(0, CameraLiftRules.Release());
                Assert.False(CameraLiftRules.Suppressed);
                // 多释放一次也不会变负（防「释放路径跑两遍」把计数打成负数后永远判定压制）
                Assert.Equal(0, CameraLiftRules.Release());
                Assert.Equal(0, CameraLiftRules.SuppressedCount);
            }
            finally
            {
                CameraLiftRules.ResetOnExitWorld();
            }
        }

        [Fact]
        public void ResetOnExitWorld_ClearsSuppressionAndTune()
        {
            try
            {
                CameraLiftRules.Suppress();
                Assert.True(CameraLiftRules.TrySetTune(3f, 4f));
                CameraLiftRules.ResetOnExitWorld();
                Assert.False(CameraLiftRules.Suppressed);
                Assert.False(CameraLiftRules.TuneActive);
            }
            finally
            {
                CameraLiftRules.ResetOnExitWorld();
            }
        }

        // ---------- 8. 常量单源（片 2 宿主锁会再次核对引用面） ----------

        [Fact]
        public void Constants_AreSingleSourcedInThisRuleFile()
        {
            Assert.Equal(0.35f, CameraLiftRules.SmoothTimeSeconds);
            Assert.Equal(0.3f, CameraLiftRules.HeadroomProbeRadiusMeters);
            Assert.Equal(1.2f, CameraLiftRules.MinFpsBackMeters);
            Assert.Equal(9f, CameraLiftRules.LiftCapMeters);
            Assert.Equal(14f, CameraLiftRules.BackCapMeters);
            // 低级④（行为数字提常量）：补丁里不再内联这两个数
            Assert.Equal(1e-4f, CameraLiftRules.SnapEpsilonMeters);
            Assert.Equal(1f, CameraLiftRules.StaleCallGuardSeconds);
            Assert.Equal(0.15f, CameraLiftRules.HeadroomPaddingMeters);
        }
    }
}
