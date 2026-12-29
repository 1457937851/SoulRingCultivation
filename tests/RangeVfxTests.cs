using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 伤害范围可视化波次 G2（R1 主体：领域常驻边界 + 瞬时技范围余留轮廓）回归锁。
    ///
    /// 锁五层（规格书 §5-G2 验收全列）：
    /// <list type="number">
    /// <item><b>纯函数层</b>：余留 alpha 曲线（前 70% 恒亮 / 后 30% 线性淡出，t=0.69 与 0.71 两侧）、
    ///   边界呼吸 ±10% 带、cfg 收敛（垃圾输入回默认）、ChannelHold 跳过谓词。</item>
    /// <item><b>并发帽 FIFO</b>：<see cref="RangeVfxLingerWindow"/> 第 9 个 spawn 淘汰最旧、释放后回收、
    ///   cfg 覆盖路径（帽 3 ⇒ 第 4 个淘汰）、Clear 重置发号。</item>
    /// <item><b>几何单源</b>：余留轮廓尺寸逐字段等于 G1 <see cref="RangeGeometryRules"/> 快照
    ///   （扇 = range×mul 且张角不乘、圆 = radius×mul、线 = length×mul &amp; width×mul）；
    ///   **每例强制分歧断言**（不乘 mul 的影子必须与本例实测不等，否则本例无鉴别力）。</item>
    /// <item><b>生命周期锁</b>：新组件 OnDestroy 均含实例材质 Destroy（先剔注释）；余留 Update 含 t≥1 自毁；
    ///   边界**无独立 TTL**、**不自判挂起**（负向锁）。</item>
    /// <item><b>接线锁</b>：边界半径只吃宿主 `_radius` 字段（禁第二份半径计算 / 禁 Mathf.Clamp）、
    ///   挂起显隐与结算早退共用同一 `suspended` 判定（跨块状态断言联动）、
    ///   余留挂接点唯一、ChannelHold 判定走 Core 谓词、新组件零手拼几何（禁令边界）。</item>
    /// </list>
    /// 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core ⇒ 读源码文本断言（先剔注释，禁注释满足锁）。
    /// </summary>
    public sealed class RangeVfxBudgetRulesTests
    {
        // ============================================================================================
        // ① 常量真源（文档↔常量锁的锚；改值必须同步 docs/参数契约.md §17，G5 执行）
        // ============================================================================================

        [Fact]
        public void Constants_MatchSpec()
        {
            Assert.Equal(1.8f, RangeVfxBudgetRules.LingerSeconds);
            Assert.Equal(0.7f, RangeVfxBudgetRules.LingerHoldAlphaFraction);
            Assert.Equal(8, RangeVfxBudgetRules.LingerMaxConcurrent);
            Assert.Equal(0.05f, RangeVfxBudgetRules.GroundGapMeters);
            Assert.True(RangeVfxBudgetRules.BoundaryAlpha > 0f && RangeVfxBudgetRules.BoundaryAlpha < 0.9f,
                "边界基准 alpha 必须落在 (0, 0.9)：乘 1.1 呼吸上限后仍 < 1，否则呼吸会把环闪爆");
            Assert.Equal("范围可视化", RangeVfxBudgetRules.CfgSection);
            Assert.True(RangeVfxBudgetRules.DefaultBoundaryEnabled, "边界默认开（D3：所见即所伤是默认体验）");
        }

        [Fact]
        public void BoundaryBreathBand_IsExactlyTenPercent()
        {
            // 规格书「恒定 alpha 呼吸 ±10% 内」：幅度常量就是 10%，改大改小都算改需求
            Assert.Equal(0.1f, RangeVfxBudgetRules.BoundaryBreathAmplitude);
            Assert.True(RangeVfxBudgetRules.BoundaryBreathHz > 0f && RangeVfxBudgetRules.BoundaryBreathHz < 1f,
                "呼吸频率应慢（< 1Hz），快于此会变成闪烁");
        }

        // ============================================================================================
        // ② 余留 alpha 曲线（70% / 30% 分段；t=0.69 / 0.71 两侧）
        // ============================================================================================

        [Fact]
        public void LingerAlpha_HoldsConstantThroughFirstSeventyPercent()
        {
            float a = RangeVfxBudgetRules.LingerAlpha;
            Assert.Equal(a, RangeVfxBudgetRules.LingerAlphaAt(0f));
            Assert.Equal(a, RangeVfxBudgetRules.LingerAlphaAt(0.35f));
            Assert.Equal(a, RangeVfxBudgetRules.LingerAlphaAt(0.69f));   // 断点左侧
            Assert.Equal(a, RangeVfxBudgetRules.LingerAlphaAt(0.7f));    // 断点本身仍恒亮
            Assert.Equal(a, RangeVfxBudgetRules.LingerAlphaAt(-3f));     // 负 t 视为起手
        }

        [Fact]
        public void LingerAlpha_FadesLinearlyThroughLastThirtyPercent()
        {
            float a = RangeVfxBudgetRules.LingerAlpha;
            // t=0.71 ⇒ 淡出进度 (0.71-0.7)/0.3 = 1/30 ⇒ alpha = a × 29/30
            Assert.Equal(a * (29f / 30f), RangeVfxBudgetRules.LingerAlphaAt(0.71f), 5);
            // t=0.85 ⇒ 淡出进度 0.5 ⇒ 半 alpha
            Assert.Equal(a * 0.5f, RangeVfxBudgetRules.LingerAlphaAt(0.85f), 5);
            // t=0.99 ⇒ 接近 0 但未到 0（自毁由 t≥1 判，不靠 alpha 判）
            Assert.True(RangeVfxBudgetRules.LingerAlphaAt(0.99f) > 0f);
            Assert.True(RangeVfxBudgetRules.LingerAlphaAt(0.99f) < a * 0.05f);

            // 强制分歧断言：断点两侧必须分道（左侧恒亮、右侧已开始降），否则曲线形同虚设
            Assert.True(RangeVfxBudgetRules.LingerAlphaAt(0.71f) < RangeVfxBudgetRules.LingerAlphaAt(0.69f));
        }

        [Fact]
        public void LingerAlpha_ReturnsZeroAtEndAndOnGarbage()
        {
            Assert.Equal(0f, RangeVfxBudgetRules.LingerAlphaAt(1f));
            Assert.Equal(0f, RangeVfxBudgetRules.LingerAlphaAt(1.5f));
            Assert.Equal(0f, RangeVfxBudgetRules.LingerAlphaAt(float.NaN));
            Assert.Equal(0f, RangeVfxBudgetRules.LingerAlphaAt(float.PositiveInfinity));
        }

        [Fact]
        public void LingerAlpha_NeverIncreasesOverLifetime()
        {
            float prev = float.MaxValue;
            for (int i = 0; i <= 1000; i++)
            {
                float t = i / 1000f;
                float a = RangeVfxBudgetRules.LingerAlphaAt(t);
                Assert.True(a <= prev + 1e-6f, "alpha 在 t=" + t + " 处上升了（余留轮廓不该越淡越亮）");
                Assert.True(a >= 0f && a <= RangeVfxBudgetRules.LingerAlpha + 1e-6f);
                prev = a;
            }
        }

        [Fact]
        public void LingerAlpha_IsContinuousAtHoldBoundary()
        {
            float left = RangeVfxBudgetRules.LingerAlphaAt(0.7f - 1e-4f);
            float right = RangeVfxBudgetRules.LingerAlphaAt(0.7f + 1e-4f);
            Assert.True(Math.Abs(left - right) < 1e-3f, "70% 断点处 alpha 跳变（应连续）：" + left + " vs " + right);
        }

        // ============================================================================================
        // ③ 边界呼吸曲线（±10% 带 / 周期性 / 垃圾输入回落）
        // ============================================================================================

        [Fact]
        public void BoundaryAlpha_StaysInsideTenPercentBand()
        {
            float baseAlpha = RangeVfxBudgetRules.BoundaryAlpha;
            float lo = baseAlpha * (1f - RangeVfxBudgetRules.BoundaryBreathAmplitude) - 1e-4f;
            float hi = baseAlpha * (1f + RangeVfxBudgetRules.BoundaryBreathAmplitude) + 1e-4f;
            for (int i = 0; i <= 4000; i++)
            {
                float t = i * 0.01f;
                float a = RangeVfxBudgetRules.BoundaryAlphaAt(t, 0f);
                Assert.True(a >= lo && a <= hi, "呼吸越出 ±10% 带：t=" + t + " alpha=" + a);
                Assert.True(a < 1f, "呼吸后 alpha 必须 < 1（否则材质满白）");
            }
        }

        [Fact]
        public void BoundaryAlpha_BreathesWithConfiguredFrequency()
        {
            float baseAlpha = RangeVfxBudgetRules.BoundaryAlpha;
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i <= 2000; i++)
            {
                float a = RangeVfxBudgetRules.BoundaryAlphaAt(i * 0.005f, 0f);
                if (a < min) min = a;
                if (a > max) max = a;
            }
            // 真的在呼吸（不是常数），且摆幅接近满幅（2×10% 的 95% 以上）
            Assert.True(max - min > 2f * baseAlpha * RangeVfxBudgetRules.BoundaryBreathAmplitude * 0.95f,
                "呼吸摆幅过小（实际 " + (max - min) + "）");

            // 周期性：一个完整周期（1/f 秒）后回到同值
            float period = 1f / RangeVfxBudgetRules.BoundaryBreathHz;
            Assert.Equal(RangeVfxBudgetRules.BoundaryAlphaAt(0.3f, 0f), RangeVfxBudgetRules.BoundaryAlphaAt(0.3f + period, 0f), 4);
        }

        [Fact]
        public void BoundaryAlpha_GarbageInputsFallBackToBaseAlpha()
        {
            float baseAlpha = RangeVfxBudgetRules.BoundaryAlpha;
            Assert.Equal(baseAlpha, RangeVfxBudgetRules.BoundaryAlphaAt(float.NaN, 0f));
            Assert.Equal(baseAlpha, RangeVfxBudgetRules.BoundaryAlphaAt(float.PositiveInfinity, 0f));
            // 坏相位等价于相位 0（不闪不炸），而不是 NaN 污染材质
            Assert.Equal(RangeVfxBudgetRules.BoundaryAlphaAt(0.42f, 0f), RangeVfxBudgetRules.BoundaryAlphaAt(0.42f, float.NaN));
        }

        // ============================================================================================
        // ④ cfg 收敛（坏 cfg 不能把视觉预算改废）
        // ============================================================================================

        [Fact]
        public void SanitizeLingerSeconds_Table()
        {
            Assert.Equal(1.8f, RangeVfxBudgetRules.SanitizeLingerSeconds(float.NaN));
            Assert.Equal(1.8f, RangeVfxBudgetRules.SanitizeLingerSeconds(float.PositiveInfinity));
            Assert.Equal(0f, RangeVfxBudgetRules.SanitizeLingerSeconds(0f));      // 0 = 玩家显式关闭
            Assert.Equal(0f, RangeVfxBudgetRules.SanitizeLingerSeconds(-2f));
            Assert.Equal(RangeVfxBudgetRules.LingerMinSeconds, RangeVfxBudgetRules.SanitizeLingerSeconds(0.01f));
            Assert.Equal(5f, RangeVfxBudgetRules.SanitizeLingerSeconds(5f));
            Assert.Equal(RangeVfxBudgetRules.LingerMaxSeconds, RangeVfxBudgetRules.SanitizeLingerSeconds(999f));
        }

        [Fact]
        public void SanitizeConcurrency_Table()
        {
            Assert.Equal(8, RangeVfxBudgetRules.SanitizeConcurrency(0));
            Assert.Equal(8, RangeVfxBudgetRules.SanitizeConcurrency(-5));
            Assert.Equal(8, RangeVfxBudgetRules.SanitizeConcurrency(8));
            Assert.Equal(3, RangeVfxBudgetRules.SanitizeConcurrency(3));
            Assert.Equal(RangeVfxBudgetRules.LingerMaxConcurrentCeiling, RangeVfxBudgetRules.SanitizeConcurrency(999));
        }

        // ============================================================================================
        // ⑤ ChannelHold 跳过谓词（引导技归 G4）
        // ============================================================================================

        [Fact]
        public void ShouldSpawnLinger_SkipsChannelHoldAndPersistentZone()
        {
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.ChannelHold, 1.8f));     // 归 G4
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.PersistentZone, 1.8f));  // 已有常驻边界本体
            Assert.True(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.Instant, 1.8f));
            Assert.True(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.Projectile, 1.8f));
            Assert.True(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.ChainJump, 1.8f));
            Assert.True(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.DashMove, 1.8f));
        }

        [Fact]
        public void ShouldSpawnLinger_ZeroSecondsMeansOff()
        {
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.Instant, 0f));
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.Instant, -1f));
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.ChannelHold, 0f));
            Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(SkillDelivery.PersistentZone, 0f));
        }

        [Fact]
        public void ShouldSpawnLinger_EnumerationMatrixIsExact()
        {
            // 全枚举：只有 ChannelHold / PersistentZone 两档被跳过（新增枚举成员会被本锁逼着表态）
            var skipped = new[] { SkillDelivery.ChannelHold, SkillDelivery.PersistentZone };
            foreach (SkillDelivery delivery in Enum.GetValues(typeof(SkillDelivery)))
            {
                bool expected = Array.IndexOf(skipped, delivery) < 0;
                Assert.Equal(expected, RangeVfxBudgetRules.ShouldSpawnLinger(delivery, 1.8f));
                Assert.False(RangeVfxBudgetRules.ShouldSpawnLinger(delivery, 0f));
            }
        }

        // ============================================================================================
        // ⑥ 并发帽 FIFO 窗口（第 9 个淘汰最旧 / 释放回收 / cfg 覆盖）
        // ============================================================================================

        [Fact]
        public void Window_EightSpawnsFitWithoutEviction()
        {
            var ledger = new RangeVfxLingerWindow();
            for (int i = 0; i < 8; i++)
            {
                int handle = ledger.Acquire(8, out int evicted);
                Assert.Equal(0, evicted);   // 帽 8 内不淘汰
                Assert.Equal(i + 1, handle);
            }
            Assert.Equal(8, ledger.Count);
        }

        [Fact]
        public void Window_NinthSpawnEvictsOldest()
        {
            var ledger = new RangeVfxLingerWindow();
            for (int i = 0; i < 8; i++) ledger.Acquire(8, out _);
            int ninth = ledger.Acquire(8, out int evicted);
            Assert.Equal(1, evicted);              // 最旧 = 第 1 个
            Assert.Equal(9, ninth);
            Assert.Equal(8, ledger.Count);         // 帽内恒 8
            Assert.Equal(2, ledger.ActiveHandles[0]);  // 队首推进
        }

        [Fact]
        public void Window_EvictionOrderStaysFifoAcrossCycles()
        {
            var ledger = new RangeVfxLingerWindow();
            ledger.Acquire(3, out _);   // 1
            ledger.Acquire(3, out _);   // 2
            ledger.Acquire(3, out _);   // 3
            var evictedOrder = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 5; i++)
            {
                ledger.Acquire(3, out int evicted);
                evictedOrder.Add(evicted);
            }
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, evictedOrder);
            Assert.Equal(3, ledger.Count);
        }

        [Fact]
        public void Window_ReleaseFreesCapacityAndIsIdempotent()
        {
            var ledger = new RangeVfxLingerWindow();
            int a = ledger.Acquire(2, out _);
            ledger.Acquire(2, out _);
            ledger.Release(a);
            ledger.Release(a);          // 重复归还静默忽略
            ledger.Release(0);          // 未登记句柄静默忽略
            ledger.Release(12345);
            Assert.Equal(1, ledger.Count);
            ledger.Acquire(2, out int evicted);
            Assert.Equal(0, evicted);   // 腾出的槽位不再触发淘汰
            Assert.Equal(2, ledger.Count);
        }

        [Fact]
        public void Window_ClearResetsCountAndHandleSequence()
        {
            var ledger = new RangeVfxLingerWindow();
            ledger.Acquire(8, out _);
            ledger.Acquire(8, out _);
            ledger.Clear();
            Assert.Equal(0, ledger.Count);
            Assert.Equal(1, ledger.Acquire(8, out int evicted));
            Assert.Equal(0, evicted);
        }

        [Fact]
        public void Window_CfgCapacityOverrideIsHonored()
        {
            // cfg 覆盖路径：帽从 8 收到 3 ⇒ 第 4 个 spawn 就淘汰最旧（Sanitize 后仍是 3）
            int cap = RangeVfxBudgetRules.SanitizeConcurrency(3);
            Assert.Equal(3, cap);
            var ledger = new RangeVfxLingerWindow();
            ledger.Acquire(cap, out _);
            ledger.Acquire(cap, out _);
            ledger.Acquire(cap, out _);
            ledger.Acquire(cap, out int evicted);
            Assert.Equal(1, evicted);
            Assert.Equal(3, ledger.Count);
        }
    }

    /// <summary>
    /// G2 几何锁：余留轮廓尺寸逐字段等于 G1 快照（禁在渲染层二次换算）。每例配强制分歧断言。
    /// </summary>
    public sealed class RangeVfxGeometryLingerTests
    {
        private static readonly DdVec3 Origin = new DdVec3(1f, 2f, 3f);
        private static readonly DdVec3 Forward = new DdVec3(0f, 0f, 1f);

        [Fact]
        public void Cone_MirrorsScaledRangeAndPreservesAngle()
        {
            // 扇：range=6、angle=90、mul=1.6 ⇒ 投影径向长度 9.6m，张角 90°（张角永不乘 mul）
            var plan = new TargetingPlan(SkillTargeting.EnemyCone, 0f, 90f, true, 6f, 0f, 0f);
            RangeGeometry geo = RangeGeometryRules.Build(plan, 1.6f, Origin, Forward);
            Assert.True(geo.IsValid);
            Assert.Equal(AimShapeKind.Cone, geo.Shape.Kind);
            Assert.Equal(9.6f, geo.Shape.Range, 4);
            Assert.Equal(90f, geo.Shape.AngleDeg, 4);

            // 强制分歧断言：不乘 mul 的影子（6m）必须与本例实测不等
            RangeGeometry unscaled = RangeGeometryRules.Build(plan, 1f, Origin, Forward);
            Assert.NotEqual(unscaled.Shape.Range, geo.Shape.Range);
        }

        [Fact]
        public void Circle_MirrorsScaledRadius()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyCirclePoint, 5f, 0f, false, 0f, 0f, 0f);
            RangeGeometry geo = RangeGeometryRules.Build(plan, 2.5f, Origin, Forward);
            Assert.True(geo.IsValid);
            Assert.Equal(AimShapeKind.Circle, geo.Shape.Kind);
            Assert.Equal(12.5f, geo.Shape.Radius, 4);
            // 半径与射程是两回事：圆域的尺寸只认 radius（range 仅元数据透传）
            Assert.Equal(0f, geo.Shape.Range, 4);

            RangeGeometry unscaled = RangeGeometryRules.Build(plan, 1f, Origin, Forward);
            Assert.NotEqual(unscaled.Shape.Radius, geo.Shape.Radius);
        }

        [Fact]
        public void Line_MirrorsScaledLengthAndWidth()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyLine, 0f, 0f, false, 0f, 10f, 2f);
            RangeGeometry geo = RangeGeometryRules.Build(plan, 0.1f, Origin, Forward);
            Assert.True(geo.IsValid);
            Assert.Equal(AimShapeKind.Line, geo.Shape.Kind);
            Assert.Equal(1f, geo.Shape.Length, 4);
            Assert.Equal(0.2f, geo.Shape.Width, 4);

            RangeGeometry unscaled = RangeGeometryRules.Build(plan, 1f, Origin, Forward);
            Assert.NotEqual(unscaled.Shape.Length, geo.Shape.Length);
            Assert.NotEqual(unscaled.Shape.Width, geo.Shape.Width);
        }

        [Fact]
        public void FrontSingle_MirrorsFullAngleAndScaledRange()
        {
            // enemy_front_single 未声明 angle ⇒ 总张角 180°（与结算镜像），射程吃 mul
            var plan = new TargetingPlan(SkillTargeting.EnemyFrontSingle, 0f, 0f, false, 8f, 0f, 0f);
            RangeGeometry geo = RangeGeometryRules.Build(plan, 1.25f, Origin, Forward);
            Assert.True(geo.IsValid);
            Assert.Equal(180f, geo.Shape.AngleDeg, 4);
            Assert.Equal(10f, geo.Shape.Range, 4);

            RangeGeometry unscaled = RangeGeometryRules.Build(plan, 1f, Origin, Forward);
            Assert.NotEqual(unscaled.Shape.Range, geo.Shape.Range);
        }

        [Fact]
        public void DegenerateInputsAreInvalidSoNothingIsDrawn()
        {
            var plan = new TargetingPlan(SkillTargeting.EnemyCone, 0f, 90f, true, 6f, 0f, 0f);
            Assert.False(RangeGeometryRules.Build(plan, 0f, Origin, Forward).IsValid);   // mul ≤ 0
            Assert.False(RangeGeometryRules.Build(plan, float.NaN, Origin, Forward).IsValid);
            Assert.False(RangeGeometryRules.Build(null, 1f, Origin, Forward).IsValid);   // 无 plan
            Assert.False(RangeGeometryRules.Build(
                new TargetingPlan(SkillTargeting.Self, 0f, 0f, false, 0f, 0f, 0f), 1f, Origin, Forward).IsValid);
            // 强制分歧断言：同一 plan + 合法 mul 必须有效，否则上面的负向断言无鉴别力
            Assert.True(RangeGeometryRules.Build(plan, 1f, Origin, Forward).IsValid);
        }
    }

    /// <summary>
    /// G2 接线/生命周期源码锁（先剔注释，禁注释满足锁）。
    /// </summary>
    public sealed class RangeVfxWiringLockTests
    {
        // ---------- ① 领域常驻边界 ----------

        [Fact]
        public void SourceLock_BoundaryRadiusComesFromZoneFieldOnly()
        {
            string zone = DdPersistentZoneBody();
            string init = ExtractMethodBody(zone, "private void Init(");

            // 正锁：半径实参就是字段 _radius（已含 mul 的真实作用半径），不另写表达式
            // [规格同步 · D14] 第三参由 _vfxColor 改为 _boundaryColor（外圈=释放技能的魂环年份色，
            // year<=0 回退 _vfxColor；见设计定稿 D14 + Slice 3）。本次修订是规格变更同步而非放宽：
            // 半径锚点 `_radius` 与下方负锁（禁 */Mathf./RadiusMultiplier）逐字不动。
            Assert.Contains("DdZoneBoundaryVfx.Spawn(transform, _radius, _boundaryColor)", init);
            // 负锁：边界生成处禁出现第二份半径计算（Max/Clamp/mul 都不许）
            string spawnLine = LineContaining(init, "DdZoneBoundaryVfx.Spawn(");
            Assert.DoesNotContain("Mathf.", spawnLine);
            Assert.DoesNotContain("RadiusMultiplier", spawnLine);
            Assert.DoesNotContain("*", spawnLine);
        }

        [Fact]
        public void SourceLock_BoundarySpawnIsCfgGatedAtInitEnd()
        {
            string zone = DdPersistentZoneBody();
            string init = ExtractMethodBody(zone, "private void Init(");
            int gate = init.IndexOf("SkillGovernanceConfig.ZoneBoundaryVisible()", StringComparison.Ordinal);
            int spawn = init.IndexOf("DdZoneBoundaryVfx.Spawn(", StringComparison.Ordinal);
            int register = init.IndexOf("DdEntityHandleRuntime.Register(", StringComparison.Ordinal);
            Assert.True(gate >= 0, "Init 里缺边界 cfg 开关");
            Assert.True(spawn > gate, "边界生成必须在 cfg 开关之后");
            Assert.True(spawn > register, "边界生成必须在账本登记之后（Init 末尾 = 参数全部就绪）");
        }

        [Fact]
        public void SourceLock_BoundaryClassHasNoSecondRadiusMathOrClamp()
        {
            string body = ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdZoneBoundaryVfx");
            // 正锁：等比缩放到真实半径
            // [规格同步 · Slice 6] 外圈改魂环地面窄槽花纹环带：带心对齐真实半径 ⇒ scale = radius / GroundBandCenterNorm
            //（0.90；所见半径 = 圆心到带心）。原断言钉 `new Vector3(radius, radius, radius)`（纯环 torus 时代）。
            Assert.Contains("float scale = radius / SoulRingVisual.GroundBandCenterNorm;", body);
            Assert.Contains("new Vector3(scale, scale, scale)", body);
            // 负锁：真实几何层禁钳制、禁二次缩放
            Assert.DoesNotContain("Mathf.Clamp", body);
            Assert.DoesNotContain("Mathf.Max", body);
            Assert.DoesNotContain("Mathf.Min", body);
            Assert.DoesNotContain("RadiusMultiplier", body);
            Assert.DoesNotContain("* mul", body);
        }

        [Fact]
        public void SourceLock_BoundaryHasNoOwnTtlAndNoOwnSuspendJudge()
        {
            string body = ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdZoneBoundaryVfx");
            // 生命周期只跟宿主：无独立到期表、无自毁、无协程/Invoke 计时
            Assert.DoesNotContain("expireAt", body);
            Assert.DoesNotContain("Destroy(gameObject)", body);
            Assert.DoesNotContain("Invoke(", body);
            Assert.DoesNotContain("Coroutine", body);
            // 挂起判定只在宿主那一份：边界不自算距离/阈值
            Assert.DoesNotContain("ShouldSuspend", body);
            Assert.DoesNotContain("SuspendRadius", body);
            Assert.DoesNotContain("CasterDistance", body);
        }

        [Fact]
        public void SourceLock_BoundaryReleasesInstanceMaterial()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdZoneBoundaryVfx"));
            string onDestroy = ExtractMethodBody(body, "void OnDestroy()");
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("_mat = null", onDestroy);
        }

        [Fact]
        public void SourceLock_BoundaryBreathUsesCoreCurve()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdZoneBoundaryVfx"));
            string update = ExtractMethodBody(body, "void Update()");
            Assert.Contains("RangeVfxBudgetRules.BoundaryAlphaAt(", update);
            // 负锁：呼吸幅度/基准色禁在渲染层另写一份
            Assert.DoesNotContain("0.1f", update);
            Assert.DoesNotContain("0.42f", update);
        }

        [Fact]
        public void SourceLock_SuspendDecisionIsSharedAcrossBlocks()
        {
            string zone = DdPersistentZoneBody();
            string update = ExtractMethodBody(zone, "void Update()");

            // 判定只算一份
            Assert.Equal(1, CountOf(update, "DdEntityLifecycleRules.ShouldSuspend("));
            Assert.Equal(1, CountOf(update, "CasterDistanceMeters()"));

            // 跨块状态断言联动：同一 suspended 既驱动结算早退、也驱动边界显隐
            Assert.Contains("bool suspended = DdEntityLifecycleRules.ShouldSuspend(", update);
            Assert.Contains("SetBoundaryVisible(!suspended)", update);
            Assert.Contains("if (suspended)", update);
            Assert.Equal(1, CountOf(update, "SetBoundaryVisible("));

            // 顺序断言：先算 suspended ⇒ 先摆显隐 ⇒ 再早退（恢复时下一帧先显出来再跑结算）
            int decl = update.IndexOf("bool suspended =", StringComparison.Ordinal);
            int visible = update.IndexOf("SetBoundaryVisible(!suspended)", StringComparison.Ordinal);
            int earlyReturn = update.IndexOf("if (suspended)", StringComparison.Ordinal);
            Assert.True(decl < visible, "显隐必须吃同一个 suspended 变量（先声明后消费）");
            Assert.True(visible < earlyReturn, "显隐必须在早退之前，否则挂起一圈回来边界不显");
        }

        [Fact]
        public void SourceLock_BoundaryVisibilityGoesThroughUnityActiveFlag()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdZoneBoundaryVfx"));
            string setShown = ExtractMethodBody(body, "public void SetShown(bool shown)");
            Assert.Contains("gameObject.SetActive(shown)", setShown);
            Assert.Contains("gameObject.activeSelf != shown", setShown);   // 幂等：同值不churn
        }

        [Fact]
        public void SourceLock_ShouldSpawnLingerConsumesDeliveryEnumNotSkillNames()
        {
            // 批 B3 翻面：真正的判据逻辑搬到三参重载（两参重载只剩转调）⇒ 锁靶改成三参体
            string body = StripComments(ExtractMethodBody(ReadRepoText("src", "Core", "RangeVfxBudgetRules.cs"),
                "public static bool ShouldSpawnLinger(SkillDelivery delivery, bool isChannel, float lingerSeconds)"));
            Assert.Contains("SkillDelivery.ChannelHold", body);
            Assert.Contains("isChannel", body);
            // 负向锁：引导判定禁按中文技能名（W2b 既有纪律：名可改、枚举是身份）
            Assert.DoesNotContain("万剑", body);
            Assert.DoesNotContain("斧刃", body);
            Assert.DoesNotContain("string", body);
        }

        // ---------- ② 瞬时技范围余留 ----------

        [Fact]
        public void SourceLock_LingerSelfDestructsAtEndAndReleasesMaterial()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            string update = ExtractMethodBody(body, "void Update()");
            Assert.Contains("t >= 1f", update);
            Assert.Contains("Destroy(gameObject)", update);
            Assert.Contains("RangeVfxBudgetRules.LingerAlphaAt(", update);

            string onDestroy = ExtractMethodBody(body, "void OnDestroy()");
            Assert.Contains("Destroy(_mat)", onDestroy);
            Assert.Contains("s_window.Release(_handle)", onDestroy);
            Assert.Contains("s_live.Remove(_handle)", onDestroy);
        }

        [Fact]
        public void SourceLock_LingerUsesCoreWindowAndCfgCap()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            Assert.Contains("RangeVfxLingerWindow", body);
            Assert.Contains("s_window.Acquire(", body);
            Assert.Contains("SkillGovernanceConfig.RangeLingerMaxConcurrent()", body);
            // FIFO 淘汰：被淘汰的那个必须销毁（最旧先走），不是静默丢弃
            string emit = ExtractMethodBody(body, "private static void Emit(");
            Assert.Contains("out int evicted", emit);
            Assert.Contains("Destroy(oldest.gameObject)", emit);
        }

        [Fact]
        public void SourceLock_LingerConsumesGeometrySnapshotOnly()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            Assert.Contains("RangeGeometryRules.Build(", body);
            Assert.Contains("ctx.RadiusMultiplier", body);         // mul 只有一个入口（Build 的形参）

            // 正锁：三形状的尺寸逐字段吃 geo.Shape（改硬编码/改常量立刻红；"只禁坏写法"不算锁）
            Assert.Contains("Vector3.one * shape.Radius", body);                                   // 圆 = radius×mul
            Assert.Contains("AimFeedbackRules.ProjectionDepthOf(shape,", body);                     // 扇深度单源
            Assert.Contains("ProcAssets.GetOrCreateConeSectorMesh(shape.AngleDeg)", body);          // 扇张角不乘 mul
            Assert.Contains("new Vector3(shape.Width, shape.Width * AimFeedbackRules.LineYSquash, shape.Length)", body); // 线 = width×mul & length×mul（常量走 G5 单源）

            // 负锁：尺寸/朝向禁在渲染层二次换算（只许读 geo.Shape）
            Assert.DoesNotContain("Mathf.Clamp", body);
            Assert.DoesNotContain("* mul", body);
            Assert.DoesNotContain("Plan.Targeting.Radius", body);
            Assert.DoesNotContain("Plan.Delivery.Radius", body);
            Assert.DoesNotContain("Plan.Targeting.Angle", body);
            Assert.DoesNotContain("Plan.Targeting.Length", body);
        }

        [Fact]
        public void SourceLock_LingerSkipsChannelHoldViaCorePredicate()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            string spawnFor = ExtractMethodBody(body, "public static void SpawnFor(");
            Assert.Contains("RangeVfxBudgetRules.ShouldSpawnLinger(ctx.Plan.Delivery.Kind, ctx.Plan.Delivery.IsChannel, seconds)", spawnFor);
            // 批 B3：调用点必须把运行期引导判据（IsChannel，含引导×投射物新编码）一并交给 Core 谓词——
            // 否则引导×投射物会多画一圈瞬时轮廓（与 G4 双层指示器三重同信息）。
            // 负锁：禁在渲染层另判引导（Delivery.Kind 只经 Core 谓词一处）
            Assert.DoesNotContain("SkillDelivery.ChannelHold", spawnFor);
            Assert.DoesNotContain("SkillDelivery.Projectile", spawnFor);
        }

        [Fact]
        public void SourceLock_LingerHookIsSingleInPresentationEntry()
        {
            // [规格同步 · 尘拍板去掉旧线框余留] 本地 SpawnPresentationVfx 已删 DdRangeLingerVfx.SpawnFor 调用 ⇒ 改钉负锁。
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            Assert.Equal(0, CountOf(fx, "DdRangeLingerVfx.SpawnFor("));
            string body = ExtractMethodBody(fx, "public static void SpawnPresentationVfx(SkillExecutionContext ctx)");
            Assert.DoesNotContain("DdRangeLingerVfx", body);
        }

        // ---------- ③ 禁令边界 / 三层分治 ----------

        [Fact]
        public void SourceLock_NoHandBuiltGeometryInNewComponents()
        {
            string src = StripComments(ReadRepoText("src", "RangeVfx.cs"));
            // P2-7 天降件（DdSkyfallPiece/DdSkyfallVfx）是演出层新系统，不是 G2 真实几何层：
            // 它用 Cube 图元（有 UV，GetGlowMaterial 可见——UV 白名单锁已核），从本锁扫描区剔除；
            // G2 两个组件（边界环 / 余留轮廓）仍守「零现拼立体物」铁律。
            string g2 = src;
            int skyStart = g2.IndexOf("class DdSkyfallPiece", StringComparison.Ordinal);
            int skyEnd = g2.IndexOf("class DdRangeLingerVfx", StringComparison.Ordinal);
            if (skyStart >= 0 && skyEnd > skyStart)
            {
                g2 = g2.Substring(0, skyStart) + g2.Substring(skyEnd);
            }
            // 豁免区铁律：只许 ProcAssets 现成网格 + ProcAssets 材质，禁止现拼立体物
            Assert.DoesNotContain("CreatePrimitive", g2);
            Assert.DoesNotContain("new Mesh(", g2);
            Assert.DoesNotContain("MeshCollider", g2);
            Assert.DoesNotContain("RecalculateNormals", g2);
            Assert.DoesNotContain("Collider", g2);
            // 正锁：网格全部来自 ProcAssets 现成单源
            Assert.Contains("ProcAssets.GetOrCreateUnitTorusMesh()", g2);
            Assert.Contains("ProcAssets.GetOrCreateConeSectorMesh(", g2);
            Assert.Contains("ProcAssets.GetOrCreateLineRibbonMesh()", g2);
            // 材质也必须来自 ProcAssets（G2 端内回归修复后走 UV 无关线框材质，见下方专门锁）
            Assert.Contains("ProcAssets.GetRangeWireMaterial(", g2);
        }

        // ---------- ③b G2 端内回归根因锁（UV 无关线框材质 / 预览每次会话换网格） ----------

        [Fact]
        public void SourceLock_RangeWireMaterialPinsWhiteTexture()
        {
            // 根因：无 UV 的扇面/线带网格 + 带贴图的兜底粒子材质 ⇒ 全网格采到透明纹素 = 看不见。
            // 修法必须是「把贴图钉成 white」（UV 无关），否则回潮即复发。
            string assets = StripComments(ReadRepoText("src", "ProcAssets.cs"));
            string helper = ExtractMethodBody(assets, "public static Material GetRangeWireMaterial(Color color)");
            // 清主纹理（采样归默认纯白）——写法与本文件既有先例 CreateSoulRingItemMaterial 同款
            Assert.Contains("mat.SetTexture(\"_MainTex\", null)", helper);
            // 守卫 + 无空 catch（Catch 双棘轮：新增 silent catch 会让 Gate b 红）
            Assert.Contains("mat.HasProperty(\"_MainTex\")", helper);
            Assert.DoesNotContain("catch", helper);
            // 只加固实例材质，不改 GetGlowMaterial 本体；演出层五类改的是**调用点**（见 PresentationShells 锁）
            string glow = ExtractMethodBody(assets, "public static Material GetGlowMaterial(Color color)");
            Assert.DoesNotContain("whiteTexture", glow);
        }

        [Fact]
        public void SourceLock_PresentationShellsUseRangeWireMaterial()
        {
            // 尘拍板「A 先修隐形」（2026-12-04）：演出层五类程序化特效的材质点一并换 UV 无关线框材质。
            // 判据 = 每类恰 N 处 GetRangeWireMaterial 且零处 GetGlowMaterial（回退即复发「整件透明」）。
            // 只换材质行，不改方法结构 / 不改 case 顺序（SoulSkillFx 属 G41 层 2 的既有源码锁靶面）。
            string fx = StripComments(ReadRepoText("src", "SoulSkillFx.cs"));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdSealVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdSpikeWallVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdConeSweepVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdLineStreakVfx"), "ProcAssets.GetRangeWireMaterial("));
            // 光柱是双层（外层光壳 + 内核亮心）⇒ 两份实例材质，各自都要换
            Assert.Equal(2, CountOf(ExtractClassBody(fx, "public sealed class DdBeamVfx"), "ProcAssets.GetRangeWireMaterial("));
            // 冷门四类（2026-12-04 端内复验追加口径：同为无 UV 网格、同根因，一次收干净）
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdPierceThrustVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdShieldVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdSlashArcVfx"), "ProcAssets.GetRangeWireMaterial("));
            Assert.Equal(1, CountOf(ExtractClassBody(fx, "public sealed class DdChainArcVfx"), "ProcAssets.GetRangeWireMaterial("));
            foreach (string name in new[]
            {
                "DdSealVfx", "DdSpikeWallVfx", "DdConeSweepVfx", "DdLineStreakVfx", "DdBeamVfx",
                "DdPierceThrustVfx", "DdShieldVfx", "DdSlashArcVfx", "DdChainArcVfx",
            })
            {
                Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", ExtractClassBody(fx, "public sealed class " + name));
            }
        }

        // ---------- ③c 月牙弹道（剑气斩飞行物）材质锁 ----------

        [Fact]
        public void SourceLock_CrescentProjectilesUseRangeWireMaterial()
        {
            // 端内目检实锤：剑气斩的飞行月牙看不到（月牙网格 CreateCrescentMesh 不写 UV，
            // 带贴图的兜底粒子材质整件采到透明纹素）。两处弹道生成点都必须用 UV 无关线框材质。
            string proj = StripComments(ReadRepoText("src", "SkillProjectiles.cs"));
            string spawnCrescent = ExtractMethodBody(proj,
                "public static void SpawnCrescent(Player player, SoulState soul, LearnedSkill skill, float speed, float radius)");
            Assert.Equal(1, CountOf(spawnCrescent, "ProcAssets.GetRangeWireMaterial("));
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", spawnCrescent);
            // 几何仍走同一份共享现成月牙构建器（随动记录 2026-12-05：构建器带基色参数
            // CreateCrescentMesh(col)，顶点色吃元素色；tint 必须留白，否则色相被平方 —— 见
            // RangeVfxCrescentIndicatorTests.SourceLock_CrescentSpawnsAtWaistWithNeutralTint）
            Assert.Contains("CreateCrescentMesh(col)", spawnCrescent);

            // 通用原语弹道的 crescent / pierce 两条分支同吃这一份材质 ⇒ 必须也是线框材质
            // 随动记录（联机表现 C · Wave 2 批 B）：造型段抽到单源 SkillProjectileVisualBuilder（SpawnSingle 改调它）
            string comp = StripComments(ReadRepoText("src", "SkillPrimitiveComponents.cs"));
            string spawnSingle = ExtractMethodBody(comp, "private static bool SpawnSingle(");
            Assert.Contains("SkillProjectileVisualBuilder.BuildProjectileVisual(", spawnSingle);
            Assert.DoesNotContain("ProcAssets.GetRangeWireMaterial(", spawnSingle);
            string builder = StripComments(ReadRepoText("src", "SkillProjectileVisualBuilder.cs"));
            Assert.Equal(1, CountOf(builder, "ProcAssets.GetRangeWireMaterial("));
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", builder);
            Assert.Contains("SkillProjectiles.GetOrCreateCrescentMesh()", builder);
            Assert.Contains("ProcAssets.GetOrCreateLanceTipMesh()", builder);
        }

        // ---------- ③d 全仓 GetGlowMaterial 消费点白名单（「收干净」的机器证据） ----------

        [Fact]
        public void SourceLock_GetGlowMaterialConsumersAreOnlyUvBearingOrNonMesh()
        {
            // 判据（2026-12-04 端内复验定谳）：GetGlowMaterial 在本运行环境落到「克隆原版粒子材质」分支，
            // 返回的是**带 _MainTex 贴图**的材质；而程序化网格里只有 CreateTorus 写 UV
            // ⇒ 无 UV 网格所有顶点采同一个纹素，贴图四角通常全透明 ⇒ 整件「隐形」。
            // 因此 GetGlowMaterial 只允许被「网格自带 UV（torus/sphere/cube/cylinder/原版克隆件）」
            // 或「不直接喂网格（材质工厂 / prefab 涂色）」的消费点使用。
            //
            // 本锁 = 逐文件**精确计数**白名单：新增消费点（或旧点回退）都会红，
            // 强迫下一个人先核对「这个网格有没有 UV」再决定用哪个材质函数。
            var expected = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                // —— 有 UV 的网格 / 图元（可见，无需换） ——
                { "src/BuffHaloRuntime.cs", 1 },        // 单位 torus（CreateTorus 写 UV）
                { "src/EnemyHighlightRuntime.cs", 1 },  // P2 波 · 片 1b · P2-8：单位 torus（同 GetOrCreateUnitTorusMesh，有 UV）
                { "src/RangeVfx.cs", 1 },               // P2-7 DdSkyfallPiece：Cube 图元（有 UV，零碰撞）；[规格同步 · Slice 6] DdZoneBoundaryVfx 改魂环窄槽花纹环带后不再消费 GetGlowMaterial（2→1）
                { "src/TraversalRuntime.cs", 1 },       // 单位 torus
                { "src/FootPlatformRuntime.cs", 1 },    // C 波 S6：Cube 图元（有 UV，脚下平台半透明薄片）
                { "src/ProcAssets.cs", 4 },             // 定义之外：GetRangeWireMaterial 转调 / CreateRingVisual(torus) / 魂环本体 glow(torus) / DdNovaRing(torus)
                { "src/SoulRing.cs", 1 },               // Cylinder 图元（有 UV）
                { "src/MeteorDescentRuntime.cs", 1 },   // Sphere 图元
                { "src/RemoteCastMeteorRuntime.cs", 1 }, // Wave 3：远端陨石岩块光晕 = Sphere 图元（与本机 MeteorDescentRuntime 同构，自带 UV）
                { "src/BossMechanicRuntime.cs", 6 },    // Sphere / Cube 图元（6 处）
                { "src/BossObstacleRuntime.cs", 3 },    // Cube / Cylinder 图元（3 处，程序化回退壳）
                { "src/BoneWallRuntime.cs", 1 },        // Cube 图元（紧急回落骨墙核心光条）
                // src/DdLevelUpFx.cs 已于 v3 取消整套升级视觉特效（只剩本地飘字与去重门）⇒ 0 处 GetGlowMaterial 调用，条目已删。
                // —— 不直接喂程序化网格 ——
                // src/AwakenAltar.cs 已于 2026-12-24 改版：祭坛外观整体替换为六环环塔（SoulRingVisual.Create 自带双层材质），
                // 旧 Paint()/GetGlowMaterial 调用已删 ⇒ 该文件 0 处 GetGlowMaterial 调用，条目已删。
                { "src/FormPartMaterial.cs", 1 },       // 材质工厂 Tier-3 兜底（不持网格；Tier-2 常态命中）
                // —— 混用件（已在报告登记，本轮不动）——
                // 材质同时喂「原版克隆件（有 UV）」与「程序化件」：整体换材质会改变已端内验收的剪影外观（G6c），
                // 正修 = G6d 逐渲染器分材质（克隆件保留 glow、无 UV 程序化子件换线框），本轮不做整体替换。
                // 可达性如实登记：器武魂 W04/W05/W07/W08 的枪尖（LanceTip，无 UV）仅取件失败回落分支可达；
                // 护甲 W11/W12/W13 与盾 W18 不在武器白名单（TryPhantomWeaponFor 恒 false）⇒ 盾弧（ShieldArc，无 UV）
                // 为常态自拼路径、当前恒不可见（残留缺陷，归 G6d，禁再误标为「仅回落可达」）；
                // 鼎 W22（DdCauldronVfx）恒程序化但子件全有 UV（Sphere/torus/Cylinder），可见。
                { "src/SoulSkillFx.cs", 5 },            // DdImpactBurstVfx(Sphere)/DdPhantomVfx/DdOrbitAuraVfx/DdCauldronVfx/DdRisingMotesVfx
            };

            string srcDir = Path.Combine(RepoRoot(), "src");
            var actual = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string dir = Path.GetDirectoryName(file) ?? "";
                if (dir.IndexOf("obj", StringComparison.OrdinalIgnoreCase) >= 0
                    || dir.IndexOf("bin", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string text = StripComments(File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n"));
                int calls = CountOf(text, "GetGlowMaterial(") - CountOf(text, "public static Material GetGlowMaterial(");
                if (calls > 0) actual[RelativeToRepo(file)] = calls;
            }

            var problems = new List<string>();
            foreach (var kv in actual)
            {
                int want;
                if (!expected.TryGetValue(kv.Key, out want)) problems.Add("新增 GetGlowMaterial 消费点（未核对网格 UV）：" + kv.Key + " × " + kv.Value);
                else if (want != kv.Value) problems.Add("消费点数量漂移：" + kv.Key + " 期望 " + want + " 实际 " + kv.Value);
            }
            foreach (var kv in expected)
            {
                if (!actual.ContainsKey(kv.Key)) problems.Add("白名单里的消费点已消失（白名单过期，请复核）：" + kv.Key);
            }
            Assert.True(problems.Count == 0, string.Join(" | ", problems));

            // 两个关键弹道文件必须彻底清零（回退即复发「月牙隐形」）
            Assert.False(actual.ContainsKey("src/SkillProjectiles.cs"), "SpawnCrescent 不得再用 GetGlowMaterial");
            Assert.False(actual.ContainsKey("src/SkillPrimitiveComponents.cs"), "通用弹道材质不得再用 GetGlowMaterial");
        }

        [Fact]
        public void SourceLock_LingerUsesRangeWireMaterial()
        {
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            Assert.Equal(1, CountOf(body, "ProcAssets.GetRangeWireMaterial("));
            // 负向：linger 禁再用带贴图的 GetGlowMaterial（那正是看不见的根因）
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", body);
        }

        [Fact]
        public void SourceLock_PreviewUsesRangeWireMaterial()
        {
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            Assert.Equal(1, CountOf(preview, "ProcAssets.GetRangeWireMaterial("));
            Assert.DoesNotContain("ProcAssets.GetGlowMaterial(", preview);
        }

        [Fact]
        public void SourceLock_PreviewAreaMeshAssignedOnEverySession()
        {
            string preview = StripComments(ReadRepoText("src", "AimFeedbackPreview.cs"));
            string begin = ExtractMethodBody(preview, "private void BeginSession(AimShapeSpec shape, Player caster)");
            // 每把会话都强制换网格（旧写法只在「形状变了」时换，End 后同形状会话拿到 null mesh ⇒ 第 2 把起全瞎）
            Assert.Contains("SwapAreaMesh(shape);", begin);
            Assert.DoesNotContain("!= _shape.Kind", begin);
            string end = ExtractMethodBody(preview, "public void End()");
            Assert.Contains("_shape = AimShapeSpec.None;", end);
        }

        [Fact]
        public void SourceLock_LingerSpawnCarriesDiagnostic()
        {
            // 端内复验兜底：每发留一行诊断，若仍不可见先看 pos/scale 是否合理（G5 可裁）
            string body = StripComments(ExtractClassBody(ReadRepoText("src", "RangeVfx.cs"), "public sealed class DdRangeLingerVfx"));
            string emit = ExtractMethodBody(body, "private static void Emit(");
            Assert.Contains("[RangeVfx] linger kind=", emit);
            Assert.Contains("position.ToString(\"F2\")", emit);
            Assert.Contains("scale.ToString(\"F2\")", emit);
        }

        [Fact]
        public void SourceLock_NewComponentsDoNotReusePresentationClasses()
        {
            // 三层分治：真实几何层不寄生在演出层组件上（演出层本波次零改动）
            string src = StripComments(ReadRepoText("src", "RangeVfx.cs"));
            Assert.DoesNotContain("DdConeSweepVfx", src);
            Assert.DoesNotContain("DdSealVfx", src);
            Assert.DoesNotContain("DdNovaRing", src);
        }

        // ---------- ④ cfg 接线 ----------

        [Fact]
        public void SourceLock_CfgKeysBoundViaBindLocalInRangeVfxSection()
        {
            string plugin = StripComments(ReadRepoText("src", "DouluoDalu.cs"));

            // 绑定位置 = 宿主 BindConfigEntries 的 BindLocal（与 G8 光环同节同口径；在 PruneOrphanedConfigEntries 之前绑定）
            Assert.Equal(1, CountOf(plugin,
                "SkillGovernanceConfig.CfgRangeLingerSeconds = BindLocal(\"范围可视化\", \"范围余留秒数\", RangeVfxBudgetRules.LingerSeconds,"));
            Assert.Equal(1, CountOf(plugin,
                "SkillGovernanceConfig.CfgRangeLingerMaxConcurrent = BindLocal(\"范围可视化\", \"范围余留并发上限\", RangeVfxBudgetRules.LingerMaxConcurrent,"));
            Assert.Equal(1, CountOf(plugin,
                "SkillGovernanceConfig.CfgZoneBoundaryVisible = BindLocal(\"范围可视化\", \"领域边界显示\", RangeVfxBudgetRules.DefaultBoundaryEnabled,"));

            // 缺省值单源：绑定处取 Core 常量，禁再写一份 1.8f / 8 / true 字面量
            Assert.DoesNotContain("BindLocal(\"范围可视化\", \"范围余留秒数\", 1.8f", plugin);
            Assert.DoesNotContain("BindLocal(\"范围可视化\", \"范围余留并发上限\", 8,", plugin);
            Assert.DoesNotContain("BindLocal(\"范围可视化\", \"领域边界显示\", true", plugin);

            // 治理侧不再绑第二份（一节两口径是本仓最忌；且 SkillGovernanceConfig.Bind 排在 Prune 之后 = 先清后绑灭值债）
            string cfg = StripComments(ReadRepoText("src", "SkillGovernanceConfig.cs"));
            Assert.DoesNotContain("CfgRangeLingerSeconds = plugin.Config.Bind(", cfg);
            Assert.DoesNotContain("CfgRangeLingerMaxConcurrent = plugin.Config.Bind(", cfg);
            Assert.DoesNotContain("CfgZoneBoundaryVisible = plugin.Config.Bind(", cfg);
            Assert.DoesNotContain("RangeVfxBudgetRules.CfgSection", cfg);
            // 读取器仍在治理侧，且缺省回落 Core 单源
            Assert.Contains("RangeVfxBudgetRules.SanitizeLingerSeconds(", cfg);
            Assert.Contains("RangeVfxBudgetRules.SanitizeConcurrency(", cfg);
            Assert.Contains("RangeVfxBudgetRules.DefaultBoundaryEnabled", cfg);
        }

        [Fact]
        public void SourceLock_CfgSectionLiteralMatchesCoreAnchor()
        {
            // 映射表双向闭合锁按**字面量**核对 ⟹ 绑定处不能用常量（G8 同款权衡，诚实接受）；
            // CfgSection 常量留作文档/测试锚，两边必须同值，任一侧改名立刻红。
            string plugin = StripComments(ReadRepoText("src", "DouluoDalu.cs"));
            string core = StripComments(ReadRepoText("src", "Core", "RangeVfxBudgetRules.cs"));
            Assert.Contains("public const string CfgSection = \"范围可视化\";", core);
            Assert.Equal("范围可视化", RangeVfxBudgetRules.CfgSection);
            Assert.Contains("BindLocal(\"" + RangeVfxBudgetRules.CfgSection + "\", \"范围余留秒数\"", plugin);
            Assert.Contains("BindLocal(\"" + RangeVfxBudgetRules.CfgSection + "\", \"范围余留并发上限\"", plugin);
            Assert.Contains("BindLocal(\"" + RangeVfxBudgetRules.CfgSection + "\", \"领域边界显示\"", plugin);
            // 负向锁：绑定实参禁写成常量表达式（双向闭合锁会漏判）
            Assert.DoesNotContain("BindLocal(RangeVfxBudgetRules.CfgSection", plugin);
        }

        // ---------- 辅助 ----------

        private static string DdPersistentZoneBody()
        {
            return StripComments(ExtractClassBody(ReadRepoText("src", "SkillPrimitiveComponents.cs"),
                "public sealed class DdPersistentZone"));
        }

        private static string ExtractClassBody(string text, string classDecl)
        {
            int idx = text.IndexOf(classDecl, StringComparison.Ordinal);
            Assert.True(idx >= 0, "源码里找不到类型声明：" + classDecl);
            int open = SourceLockKit.IndexOfCodeBrace(text, idx);
            Assert.True(open > idx, "类型声明后缺花括号：" + classDecl);
            int end = SourceLockKit.FindMatchingBrace(text, open);
            Assert.True(end > open, "类型体花括号不闭合：" + classDecl);
            return text.Substring(open, end - open + 1);
        }

        private static string LineContaining(string text, string needle)
        {
            int idx = text.IndexOf(needle, StringComparison.Ordinal);
            Assert.True(idx >= 0, "找不到行片段：" + needle);
            int start = text.LastIndexOf('\n', idx) + 1;
            int end = text.IndexOf('\n', idx);
            if (end < 0) end = text.Length;
            return text.Substring(start, end - start);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        /// <summary>仓库相对路径（正斜杠），供全仓白名单锁的键使用。</summary>
        private static string RelativeToRepo(string absolutePath)
        {
            string root = RepoRoot();
            string full = Path.GetFullPath(absolutePath);
            string rel = full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                : full;
            return rel.Replace('\\', '/');
        }

        private static string ReadRepoText(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
