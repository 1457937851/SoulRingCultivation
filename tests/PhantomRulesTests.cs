using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M7-05 切片一：武魂拟态（虚影替身）体型分类 + 锚点规则纯函数测试。
    // 只验证最高层公开契约：36 只 beast/boss 全覆盖且与 BeastFormRules.s_prefabs 映射一致、
    // 未映射/未知 ID 回落、六类锚点不变量、三档巨大化缩放（切片十d）、守卫与淡出自适应。
    public sealed class PhantomRulesTests
    {
        // ---------- 36 只分类全覆盖 + 与 s_prefabs 映射一致 ----------

        [Fact]
        public void KnownSoulIds_HasExactly36Entries()
        {
            Assert.Equal(36, PhantomRules.KnownSoulIds.Count);
        }

        [Theory]
        [InlineData("B01", BodyPlan.Quadruped)]
        [InlineData("B02", BodyPlan.Quadruped)]
        [InlineData("B03", BodyPlan.Quadruped)]
        [InlineData("B04", BodyPlan.Quadruped)]
        [InlineData("B05", BodyPlan.Winged)]
        [InlineData("B06", BodyPlan.Serpent)]
        [InlineData("B07", BodyPlan.Quadruped)]
        [InlineData("B08", BodyPlan.Humanoid)]
        [InlineData("B09", BodyPlan.Humanoid)]
        [InlineData("B10", BodyPlan.Humanoid)]
        [InlineData("B11", BodyPlan.Humanoid)]
        [InlineData("B12", BodyPlan.Small)]
        [InlineData("B13", BodyPlan.Winged)]
        [InlineData("B14", BodyPlan.Humanoid)]
        [InlineData("B15", BodyPlan.Small)]
        [InlineData("B16", BodyPlan.Quadruped)]
        [InlineData("B17", BodyPlan.Humanoid)]
        [InlineData("B18", BodyPlan.Quadruped)]
        [InlineData("B19", BodyPlan.Quadruped)]
        [InlineData("B20", BodyPlan.Winged)]
        [InlineData("B21", BodyPlan.Small)]
        [InlineData("B22", BodyPlan.Humanoid)]
        [InlineData("B23", BodyPlan.Serpent)]
        [InlineData("B24", BodyPlan.Humanoid)]
        [InlineData("B25", BodyPlan.Quadruped)]
        [InlineData("B26", BodyPlan.Winged)]
        [InlineData("B27", BodyPlan.Humanoid)]
        [InlineData("B28", BodyPlan.Humanoid)]
        [InlineData("S01", BodyPlan.Quadruped)]
        [InlineData("S02", BodyPlan.GiantBoss)]
        [InlineData("S03", BodyPlan.GiantBoss)]
        [InlineData("S04", BodyPlan.Winged)]
        [InlineData("S05", BodyPlan.GiantBoss)]
        [InlineData("S06", BodyPlan.GiantBoss)]
        [InlineData("S07", BodyPlan.Winged)]
        [InlineData("S08", BodyPlan.GiantBoss)]
        public void Classify_MatchesBodyPlanForEveryBeastAndBoss(string soulId, BodyPlan expected)
        {
            Assert.Equal(expected, PhantomRules.Classify(soulId));
        }

        // 36 只逐只核对：分类表与 prefab 映射、锚点规则三方都不落空（任何一只缺映射即告警）
        [Fact]
        public void EveryKnownSoul_HasPrefabMappingAndAnchor()
        {
            foreach (var id in PhantomRules.KnownSoulIds)
            {
                Assert.False(string.IsNullOrEmpty(BeastFormRules.SpiritPrefab(id)),
                    "s_prefabs 缺少映射: " + id);
                Assert.NotNull(PhantomRules.Classify(id));
                Assert.NotNull(PhantomRules.AnchorForSoul(id));
            }
        }

        // ---------- 未映射 / 未知 ID 回落 ----------

        [Theory]
        [InlineData("B99")]
        [InlineData("S09")]
        [InlineData("W01")]
        [InlineData("")]
        [InlineData(null)]
        public void Classify_UnknownOrUnmapped_ReturnsNull(string soulId)
        {
            Assert.Null(PhantomRules.Classify(soulId));
            Assert.Null(PhantomRules.AnchorForSoul(soulId));
        }

        [Fact]
        public void UnmappedSoul_HasNoSpiritPrefabMapping_ConsistentFallback()
        {
            // 无映射兽（不存在于 s_prefabs）必须与分类表一致地回落：两者皆 null
            Assert.Null(BeastFormRules.SpiritPrefab("B99"));
            Assert.Null(PhantomRules.Classify("B99"));
        }

        // ---------- 六类锚点不变量（切片十b：统一玩家中心） ----------

        [Fact]
        public void AnchorFor_AllPlans_UnifiedFootAnchor_Slice10f()
        {
            var allPlans = new[] { BodyPlan.Humanoid, BodyPlan.Quadruped, BodyPlan.Serpent, BodyPlan.Winged, BodyPlan.GiantBoss, BodyPlan.Small };
            foreach (var plan in allPlans)
            {
                var a = PhantomRules.AnchorFor(plan);
                // 切片十f：OffsetX/Z=0、OffsetY=0（脚底落地）、YawDeg=0；作废切片八四足越肩抬高/偏侧特例、切片十b2 肚子中心
                Assert.Equal(0f, a.OffsetX);
                Assert.Equal(0f, a.OffsetY, 3);
                Assert.Equal(0f, a.OffsetZ);
                Assert.Equal(0f, a.YawDeg);
            }
        }

        [Fact]
        public void AnchorFor_NewAnchor_Slice10d()
        {
            // 切片十d：删除 TargetHeight/MinScale/MaxScale/MinVisibleMeters，锚点只剩位置/朝向/HalfBodyFade
            var humanoid = PhantomRules.AnchorFor(BodyPlan.Humanoid);
            Assert.Equal(0f, humanoid.OffsetX);
            Assert.Equal(0f, humanoid.OffsetY, 3);
            Assert.Equal(0f, humanoid.OffsetZ);
            Assert.Equal(0f, humanoid.YawDeg);
            Assert.False(humanoid.HalfBodyFade);

            var quadruped = PhantomRules.AnchorFor(BodyPlan.Quadruped);
            Assert.False(quadruped.HalfBodyFade);

            var serpent = PhantomRules.AnchorFor(BodyPlan.Serpent);
            Assert.True(serpent.HalfBodyFade); // 蛇形只取上半身（截断下半段）

            var winged = PhantomRules.AnchorFor(BodyPlan.Winged);
            Assert.False(winged.HalfBodyFade);

            var boss = PhantomRules.AnchorFor(BodyPlan.GiantBoss);
            Assert.True(boss.HalfBodyFade); // 超屏 45% 下半身渐隐

            var small = PhantomRules.AnchorFor(BodyPlan.Small);
            Assert.False(small.HalfBodyFade);
        }

        // ---------- 切片十d：三档巨大化缩放（Boss 原大 / 大型原大 / 小兽放大） ----------

        [Fact]
        public void SmallBeastPlayerFactor_DefaultsToThree()
        {
            Assert.Equal(3.0f, PhantomRules.SmallBeastPlayerFactor, 3);
        }

        [Fact]
        public void PlayerReferenceHeight_Is1Point8Meters()
        {
            Assert.Equal(1.8f, PhantomRules.PlayerReferenceHeightMeters, 3);
        }

        [Fact]
        public void ScaleFactor_GiantBoss_NativeHeightAny_ReturnsUnitScale()
        {
            // Boss（GiantBoss BodyPlan）恒原大，不管 nativeH 多大（如 S02 gd_king / S04 龙 15m 全保留）
            foreach (float nativeH in new[] { 0.5f, 1.8f, 4.5f, 15f })
            {
                float k = PhantomRules.ScaleFactor(BodyPlan.GiantBoss, new Bounds3(1f, nativeH, 1f), 3f);
                Assert.Equal(1f, k, 6);
            }
        }

        [Fact]
        public void ScaleFactor_LargeBeast_NativeHeightAtOrAbovePlayerReference_ReturnsUnitScale()
        {
            // 大型兽（nativeH ≥ 1.8）原大：如 B08 巨魔 7.88m、S04 龙 15.2m 全保留，不再压到目标高度
            foreach (float nativeH in new[] { 1.8f, 2.0f, 7.88f, 15.2f })
            {
                foreach (var plan in new[] { BodyPlan.Humanoid, BodyPlan.Quadruped, BodyPlan.Serpent, BodyPlan.Winged })
                {
                    float k = PhantomRules.ScaleFactor(plan, new Bounds3(1f, nativeH, 1f), 3f);
                    Assert.Equal(1f, k, 6);
                }
            }
        }

        [Fact]
        public void ScaleFactor_SmallBeast_NativeHeightBelowReference_EnlargesToPlayerFactor()
        {
            // 小型兽（nativeH < 1.8）放大到玩家参考身高 × SmallBeastPlayerFactor = 1.8 × 3.0 = 5.4m
            float nativeH = 0.6f; // 如狼肩高
            float k = PhantomRules.ScaleFactor(BodyPlan.Quadruped, new Bounds3(0.5f, nativeH, 0.5f), 3f);
            Assert.Equal(PhantomRules.PlayerReferenceHeightMeters * PhantomRules.SmallBeastPlayerFactor / nativeH, k, 6);
            Assert.Equal(5.4f, nativeH * k, 3);
        }

        [Fact]
        public void ScaleFactor_SmallBeast_EnlargesToPlayerReferenceTimesFactor()
        {
            // 壁虱等极小 nativeH（0.25m）放大到 5.4m：k = 5.4 / 0.25 = 21.6
            float nativeH = 0.25f;
            float k = PhantomRules.ScaleFactor(BodyPlan.Small, new Bounds3(0.2f, nativeH, 0.2f), 3f);
            float expectedK = (PhantomRules.PlayerReferenceHeightMeters * PhantomRules.SmallBeastPlayerFactor) / nativeH;
            Assert.Equal(expectedK, k, 6);
            Assert.Equal(PhantomRules.PlayerReferenceHeightMeters * PhantomRules.SmallBeastPlayerFactor, nativeH * k, 3);
        }

        [Fact]
        public void ScaleFactor_NativeHeightExactlyPlayerReference_ReturnsUnitScale()
        {
            // 边界：nativeH = 1.8 恰好 → 原大（≥ 判定含等号）
            var allPlans = new[] { BodyPlan.Humanoid, BodyPlan.Quadruped, BodyPlan.Serpent, BodyPlan.Winged, BodyPlan.Small };
            foreach (var plan in allPlans)
            {
                float k = PhantomRules.ScaleFactor(plan, new Bounds3(1f, 1.8f, 1f), 3f);
                Assert.Equal(1f, k, 6);
            }
        }

        [Fact]
        public void ScaleFactor_UnmeasurableBounds_ReturnsUnitScale()
        {
            // 不可测包围盒（高度 NaN/Inf/0/负）回落原大（k=1，安全默认不缩放），绝不产出 NaN/Inf k
            var allPlans = new[] { BodyPlan.Humanoid, BodyPlan.Quadruped, BodyPlan.Serpent, BodyPlan.Winged, BodyPlan.GiantBoss, BodyPlan.Small };
            foreach (var plan in allPlans)
            {
                Assert.Equal(1f, PhantomRules.ScaleFactor(plan, new Bounds3(1f, 0f, 1f), 3f), 6);
                Assert.Equal(1f, PhantomRules.ScaleFactor(plan, new Bounds3(1f, float.NaN, 1f), 3f), 6);
                Assert.Equal(1f, PhantomRules.ScaleFactor(plan, new Bounds3(1f, float.PositiveInfinity, 1f), 3f), 6);
            }
        }

        [Fact]
        public void ScaleFactor_BogusSmallBeastFactor_FallsBackToDefault()
        {
            // smallBeastPlayerFactor 非有限/≤0 回落到常量默认值（不产出 NaN/负缩放）
            var bounds = new Bounds3(0.5f, 0.6f, 0.5f);
            float kDefault = PhantomRules.ScaleFactor(BodyPlan.Quadruped, bounds, PhantomRules.SmallBeastPlayerFactor);
            Assert.Equal(kDefault, PhantomRules.ScaleFactor(BodyPlan.Quadruped, bounds, 0f), 6);
            Assert.Equal(kDefault, PhantomRules.ScaleFactor(BodyPlan.Quadruped, bounds, -1f), 6);
            Assert.Equal(kDefault, PhantomRules.ScaleFactor(BodyPlan.Quadruped, bounds, float.NaN), 6);
            Assert.Equal(kDefault, PhantomRules.ScaleFactor(BodyPlan.Quadruped, bounds, float.PositiveInfinity), 6);
        }

        // ---------- 切片十b：扩大演出 scale 进度纯函数（GrowScale） ----------

        [Fact]
        public void GrowScale_Endpoints_StartAtGrowStartFactor_FullAtOne()
        {
            float k = 1.5f;
            float start = k * PhantomRules.GrowStartFactor;
            Assert.Equal(start, PhantomRules.GrowScale(start, k, 0f), 6);
            Assert.Equal(k, PhantomRules.GrowScale(start, k, 1f), 6);
        }

        [Fact]
        public void GrowScale_ProgressOne_ReturnsFullScaleK()
        {
            // 终值=k：渐入完成即满尺寸 k
            float k = 2.0f;
            Assert.Equal(k, PhantomRules.GrowScale(k * PhantomRules.GrowStartFactor, k, 1f), 6);
        }

        [Fact]
        public void GrowScale_MonotonicIncreasing()
        {
            float start = 0.3f;
            float full = 1.0f;
            float prev = PhantomRules.GrowScale(start, full, 0f);
            for (int i = 1; i <= 10; i++)
            {
                float cur = PhantomRules.GrowScale(start, full, i / 10f);
                Assert.True(cur >= prev, "t=" + (i / 10f) + " cur=" + cur + " prev=" + prev);
                prev = cur;
            }
        }

        [Fact]
        public void GrowScale_ClampsProgressOutOfRange()
        {
            float start = 0.3f;
            float full = 1.0f;
            Assert.Equal(start, PhantomRules.GrowScale(start, full, -1f), 6);
            Assert.Equal(full, PhantomRules.GrowScale(start, full, 2f), 6);
            Assert.Equal(full, PhantomRules.GrowScale(start, full, float.NaN), 6);
            Assert.Equal(full, PhantomRules.GrowScale(start, full, float.PositiveInfinity), 6);
        }

        [Fact]
        public void GrowScale_Midpoint_IsLinearHalfway()
        {
            // 0.3 → 1.0 线性中点 = 0.65
            Assert.Equal(0.65f, PhantomRules.GrowScale(0.3f, 1.0f, 0.5f), 6);
        }

        // ---------- 切片十b2：快速扩大（GrowSeconds=0.25s，扩大与 alpha 渐入解耦） ----------

        [Fact]
        public void GrowSeconds_IsQuarterSecond()
        {
            Assert.Equal(0.25f, PhantomRules.GrowSeconds, 3);
        }

        [Fact]
        public void GrowProgress_AtQuarterSecond_ReachesFull()
        {
            // GrowSeconds=0.25s：0.25s 时进度恰好到 1（扩大完成，触发亮相摆动作）
            Assert.Equal(1f, PhantomRules.GrowProgress(0.25f), 6);
            Assert.Equal(1f, PhantomRules.GrowProgress(0.5f), 6);
        }

        [Fact]
        public void GrowProgress_HalfTime_IsHalf()
        {
            Assert.Equal(0.5f, PhantomRules.GrowProgress(0.125f), 6);
        }

        [Fact]
        public void GrowProgress_MonotonicIncreasing()
        {
            float prev = PhantomRules.GrowProgress(0f);
            for (int i = 1; i <= 10; i++)
            {
                float cur = PhantomRules.GrowProgress(i * 0.025f);
                Assert.True(cur >= prev);
                prev = cur;
            }
        }

        [Fact]
        public void GrowProgress_NonFiniteOrNegative_Clamps()
        {
            Assert.Equal(0f, PhantomRules.GrowProgress(-1f), 6);
            Assert.Equal(1f, PhantomRules.GrowProgress(float.NaN), 6);
            Assert.Equal(1f, PhantomRules.GrowProgress(float.PositiveInfinity), 6);
        }

        // ---------- 切片十e：驻留默认 + 亮相触发时点（扩大启动即触发，驻留从扩大完成起算） ----------

        [Fact]
        public void DefaultHoldSeconds_IsZeroPointSeven()
        {
            // 切片十e 尘拍板：满尺寸驻留默认 0.7s（区间口径 0.5~0.8s），cfg 默认与此常量一致
            Assert.Equal(0.7f, PhantomRules.DefaultHoldSeconds, 3);
        }

        [Fact]
        public void ShouldTriggerEntrancePose_TriggersAtGrowStart_NotAtCompletion()
        {
            // 扩大启动（进度 > 0）即触发亮相动作，与 0.25s 扩大同步；不再等扩大完成（GrowProgress >= 1）
            Assert.False(PhantomRules.ShouldTriggerEntrancePose(0f));      // 尚未启动
            Assert.False(PhantomRules.ShouldTriggerEntrancePose(-0.1f));   // 负 elapsed → 进度 0
            Assert.True(PhantomRules.ShouldTriggerEntrancePose(0.001f));   // 首帧启动即触发
            Assert.True(PhantomRules.ShouldTriggerEntrancePose(0.125f));   // 扩大中途仍真
            Assert.True(PhantomRules.ShouldTriggerEntrancePose(0.25f));    // 扩大完成亦真
        }

        [Fact]
        public void ShouldTriggerEntrancePose_NonFinite_ReturnsTrue()
        {
            // 异常时钟（NaN/Inf）按已启动处理，安全侧不吞亮相动作
            Assert.True(PhantomRules.ShouldTriggerEntrancePose(float.NaN));
            Assert.True(PhantomRules.ShouldTriggerEntrancePose(float.PositiveInfinity));
        }

        // ---------- 切片十b2：包围盒中心对齐补偿（端点/随 scale 同比） ----------

        [Fact]
        public void ScaleBoundsCenterCompensation_FullFactor_ReturnsFullCompensation()
        {
            var full = new Scale3(0.2f, 1.5f, -0.3f);
            var comp = PhantomRules.ScaleBoundsCenterCompensation(full, 1f);
            Assert.Equal(full.X, comp.X, 6);
            Assert.Equal(full.Y, comp.Y, 6);
            Assert.Equal(full.Z, comp.Z, 6);
        }

        [Fact]
        public void ScaleBoundsCenterCompensation_ZeroFactor_ReturnsZero()
        {
            var full = new Scale3(0.2f, 1.5f, -0.3f);
            var comp = PhantomRules.ScaleBoundsCenterCompensation(full, 0f);
            Assert.Equal(0f, comp.X, 6);
            Assert.Equal(0f, comp.Y, 6);
            Assert.Equal(0f, comp.Z, 6);
        }

        [Fact]
        public void ScaleBoundsCenterCompensation_ProportionalToGrowFactor()
        {
            // 补偿随 scale 同比：0.5 系数 → 各轴减半；GrowStartFactor(0.3) → 0.3×
            var full = new Scale3(1.0f, 2.0f, -1.0f);
            var half = PhantomRules.ScaleBoundsCenterCompensation(full, 0.5f);
            Assert.Equal(0.5f, half.X, 6);
            Assert.Equal(1.0f, half.Y, 6);
            Assert.Equal(-0.5f, half.Z, 6);

            var start = PhantomRules.ScaleBoundsCenterCompensation(full, PhantomRules.GrowStartFactor);
            Assert.Equal(full.X * PhantomRules.GrowStartFactor, start.X, 6);
            Assert.Equal(full.Y * PhantomRules.GrowStartFactor, start.Y, 6);
            Assert.Equal(full.Z * PhantomRules.GrowStartFactor, start.Z, 6);
        }

        [Fact]
        public void ScaleBoundsCenterCompensation_BogusFactor_Clamps()
        {
            var full = new Scale3(1f, 2f, 3f);
            var neg = PhantomRules.ScaleBoundsCenterCompensation(full, -1f);
            Assert.Equal(0f, neg.X, 6);
            Assert.Equal(0f, neg.Y, 6);
            Assert.Equal(0f, neg.Z, 6);

            var over = PhantomRules.ScaleBoundsCenterCompensation(full, 2f);
            Assert.Equal(full.X, over.X, 6);
            Assert.Equal(full.Y, over.Y, 6);
            Assert.Equal(full.Z, over.Z, 6);

            var nan = PhantomRules.ScaleBoundsCenterCompensation(full, float.NaN);
            Assert.Equal(full.X, nan.X, 6);
            Assert.Equal(full.Y, nan.Y, 6);
            Assert.Equal(full.Z, nan.Z, 6);
        }

        // ---------- 切片十b3：补偿世界米推导（与玩家世界位置无关） ----------

        [Fact]
        public void BoundsCenterCompensationWorld_PlayerWorldPositionNeverEntersDerivation()
        {
            // 旧 bug：补偿 = InverseTransformPoint(陈旧世界中心) ≈ −playerPos/scale → 甩飞 k×|playerPos|（端内 11–115m）。
            // 修复后补偿由纯局部偏移推导，函数签名不含任何世界位置；同一几何在「玩家在原点 / 玩家在 100m 外」下补偿完全相同。
            var localCenter = new Scale3(0.25f, 1.4f, -0.1f);
            var baseScale = new Scale3(1f, 1f, 1f);
            float k = 0.57f;

            var atOrigin = PhantomRules.BoundsCenterCompensationWorld(localCenter, baseScale, k);
            var atFarPlayer = PhantomRules.BoundsCenterCompensationWorld(localCenter, baseScale, k);
            Assert.Equal(atOrigin.X, atFarPlayer.X, 6);
            Assert.Equal(atOrigin.Y, atFarPlayer.Y, 6);
            Assert.Equal(atOrigin.Z, atFarPlayer.Z, 6);

            // 量级 = 局部偏移×baseScale×k（≈0.14/0.80/-0.06），绝非 −playerPos 量级
            Assert.Equal(0.25f * 1f * k, atOrigin.X, 6);
            Assert.Equal(1.4f * 1f * k, atOrigin.Y, 6);
            Assert.Equal(-0.1f * 1f * k, atOrigin.Z, 6);
        }

        [Fact]
        public void BoundsCenterCompensationWorld_MultipliesLocalOffsetByBaseScaleAndK()
        {
            // 公式锁定：补偿 = localCenterOffset ⊙ baseScale ⊙ k，三轴独立相乘
            var localCenter = new Scale3(0.5f, 1.5f, -0.3f);
            var baseScale = new Scale3(1.2f, 0.8f, 2.0f);
            float k = 0.87f;
            var comp = PhantomRules.BoundsCenterCompensationWorld(localCenter, baseScale, k);
            Assert.Equal(0.5f * 1.2f * k, comp.X, 6);
            Assert.Equal(1.5f * 0.8f * k, comp.Y, 6);
            Assert.Equal(-0.3f * 2.0f * k, comp.Z, 6);
        }

        // ---------- 切片十f：包围盒底边补偿（局部口径：中心 − (0, localBoundsHeight/2, 0)） ----------

        [Fact]
        public void BoundsBottomOffsetLocal_SubtractsHalfLocalHeightFromCenterY()
        {
            // 底边 = 中心 − (0, localBoundsHeight/2, 0)；X/Z 不变（水平仍对齐玩家中心）
            var center = new Scale3(0.25f, 1.5f, -0.1f);
            var bottom = PhantomRules.BoundsBottomOffsetLocal(center, 3.0f);
            Assert.Equal(0.25f, bottom.X, 6);
            Assert.Equal(0f, bottom.Y, 6);   // 1.5 - 3.0/2
            Assert.Equal(-0.1f, bottom.Z, 6);
        }

        [Fact]
        public void BoundsBottomOffsetLocal_PivotAtCenter_BottomIsHalfHeightBelow()
        {
            // 枢轴=包围盒中心时，底边 = 中心下方半个局部高度
            var center = new Scale3(0f, 0f, 0f);
            var bottom = PhantomRules.BoundsBottomOffsetLocal(center, 4.0f);
            Assert.Equal(-2.0f, bottom.Y, 6);
        }

        [Fact]
        public void BoundsBottomOffsetLocal_BogusHeight_FallsBackToCenter()
        {
            // 局部高度非有限/≤0 → 回退中心口径（Y 不减半），不吞显形
            var center = new Scale3(0f, 1.5f, 0f);
            Assert.Equal(1.5f, PhantomRules.BoundsBottomOffsetLocal(center, float.NaN).Y, 6);
            Assert.Equal(1.5f, PhantomRules.BoundsBottomOffsetLocal(center, 0f).Y, 6);
            Assert.Equal(1.5f, PhantomRules.BoundsBottomOffsetLocal(center, -2f).Y, 6);
        }

        [Fact]
        public void BoundsBottomCompensation_BottomStaysGroundedAcrossGrow()
        {
            // 脚底落地不变量：底边补偿随 growFactor 同比，与克隆实际底边世界偏移（随 grow 同比）相消，
            // 底边相对锚点位移恒 0——扩大全程底边恒贴地、只向上长高，与 growFactor 无关。
            var bottomLocal = new Scale3(0f, -2.0f, 0f);   // 枢轴→底边
            var baseScale = new Scale3(1f, 1f, 1f);
            float k = 1f;
            var fullComp = PhantomRules.BoundsCenterCompensationWorld(bottomLocal, baseScale, k);
            foreach (float g in new[] { PhantomRules.GrowStartFactor, 0.5f, 1f })
            {
                float appliedY = PhantomRules.ScaleBoundsCenterCompensation(fullComp, g).Y;
                float bottomOffsetY = fullComp.Y * g;   // 克隆实际底边世界偏移随 grow 同比
                Assert.Equal(0f, -appliedY + bottomOffsetY, 6);
            }
        }

        // ---------- 切片十b3 + 十d：补偿量级守卫（cap = bounds × k × factor，随巨大化同比放大） ----------

        [Fact]
        public void GuardBoundsCenterCompensation_ReasonableCompensation_PassesThroughUnchanged()
        {
            var bounds = new Bounds3(2.0f, 4.0f, 1.5f);
            // 正常枢轴→中心偏移 ≤ bounds/2×k，量级远小于上限
            var reasonable = new Scale3(0.4f, 1.2f, -0.5f);
            var g = PhantomRules.GuardBoundsCenterCompensation(reasonable, bounds, 1f);
            Assert.False(g.Clamped);
            Assert.Equal(reasonable.X, g.Value.X, 6);
            Assert.Equal(reasonable.Y, g.Value.Y, 6);
            Assert.Equal(reasonable.Z, g.Value.Z, 6);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_FlungMagnitude_ClampsToBoundsCapAndFlags()
        {
            var bounds = new Bounds3(2.0f, 4.0f, 1.5f);
            // 复刻旧 bug 甩飞量级（B01 k0.87 dX=−115m）
            var flung = new Scale3(115f, -28f, 52f);
            var g = PhantomRules.GuardBoundsCenterCompensation(flung, bounds, 1f);
            Assert.True(g.Clamped);
            float capX = Math.Max(Math.Abs(bounds.Width), PhantomRules.MinMeasurableBoundsHeight) * 1f * PhantomRules.CompensationGuardFactor;
            float capY = Math.Max(Math.Abs(bounds.Height), PhantomRules.MinMeasurableBoundsHeight) * 1f * PhantomRules.CompensationGuardFactor;
            float capZ = Math.Max(Math.Abs(bounds.Depth), PhantomRules.MinMeasurableBoundsHeight) * 1f * PhantomRules.CompensationGuardFactor;
            Assert.Equal(capX, g.Value.X, 6);
            Assert.Equal(-capY, g.Value.Y, 6);
            Assert.Equal(capZ, g.Value.Z, 6);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_TinyAxis_UsesMinMeasurableFloor()
        {
            // 某轴包围盒极小（如薄片深度 0.01m）时，守卫用 MinMeasurableBoundsHeight 下限，不误钳合法偏移
            var bounds = new Bounds3(2.0f, 4.0f, 0.01f);
            var offset = new Scale3(0.5f, 1.0f, 0.05f);
            var g = PhantomRules.GuardBoundsCenterCompensation(offset, bounds, 1f);
            Assert.False(g.Clamped);
            Assert.Equal(offset.Z, g.Value.Z, 6);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_NonFinite_FallsBackToZeroAndFlags()
        {
            var bounds = new Bounds3(2.0f, 4.0f, 1.5f);
            var nan = PhantomRules.GuardBoundsCenterCompensation(new Scale3(float.NaN, 1f, 2f), bounds, 1f);
            Assert.True(nan.Clamped);
            Assert.Equal(0f, nan.Value.X, 6);
            Assert.Equal(0f, nan.Value.Y, 6);
            Assert.Equal(0f, nan.Value.Z, 6);

            var inf = PhantomRules.GuardBoundsCenterCompensation(new Scale3(1f, float.PositiveInfinity, 2f), bounds, 1f);
            Assert.True(inf.Clamped);
            Assert.Equal(0f, inf.Value.X, 6);
            Assert.Equal(0f, inf.Value.Y, 6);
            Assert.Equal(0f, inf.Value.Z, 6);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_LargeK_ReasonableCompensation_PassesThroughUnchanged()
        {
            // 切片十d：巨大化后 k 可 >>4（小兽 nativeH=0.2 时 k=27）；合法补偿 ≤ bounds/2×k，
            // 守卫 cap = bounds×k×factor（factor=1.0）是合法上限 2 倍，不得误钳正常巨大化。
            var bounds = new Bounds3(0.4f, 0.2f, 0.4f);
            float k = 27f;
            var reasonable = new Scale3(1.0f, 2.0f, -1.0f);
            var g = PhantomRules.GuardBoundsCenterCompensation(reasonable, bounds, k);
            Assert.False(g.Clamped);
            Assert.Equal(reasonable.X, g.Value.X, 6);
            Assert.Equal(reasonable.Y, g.Value.Y, 6);
            Assert.Equal(reasonable.Z, g.Value.Z, 6);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_LargeK_FlungMagnitude_StillClamps()
        {
            // 巨大化 k=27 时，甩飞量（k×|玩家位置| 量级）仍须远高于 cap=bounds×k，稳定触发钳制
            var bounds = new Bounds3(0.4f, 0.2f, 0.4f);
            float k = 27f;
            var flung = new Scale3(115f, -28f, 52f);
            var g = PhantomRules.GuardBoundsCenterCompensation(flung, bounds, k);
            Assert.True(g.Clamped);
        }

        [Fact]
        public void GuardBoundsCenterCompensation_BottomOffsetUpToFullBoundsHeight_PassesWithoutClamp()
        {
            // 切片十f：Y 轴补偿改底边口径（枢轴→底边 ≤ bounds 全高），合法上限升到 1.0×bounds×k；
            // cap=bounds×k×factor（factor=1.0）恰为边界，>cap 才钳、==cap 放行，不得误钳合法底边偏移。
            var bounds = new Bounds3(2.0f, 4.0f, 1.5f);
            float k = 1f;
            var bottomAtFullHeight = new Scale3(0f, -4.0f, 0f);   // 枢轴在包围盒顶，底边 = 全高
            var g = PhantomRules.GuardBoundsCenterCompensation(bottomAtFullHeight, bounds, k);
            Assert.False(g.Clamped);
            Assert.Equal(-4.0f, g.Value.Y, 6);
        }

        // ---------- 相机距离→alpha 曲线（切片六）+ 体型自适应（切片八）+ 阈值加帽（切片十f） ----------

        [Fact]
        public void CameraAlphaFactor_HiddenAtOrBelow1p2Meters()
        {
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(0f), 6);
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.2f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_FullAtOrAbove2Meters()
        {
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(2.0f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(3.5f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(10f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_LinearBetween()
        {
            // 1.2m → 0，2.0m → 1，中点 1.6m → 0.5
            Assert.Equal(0.5f, PhantomRules.CameraAlphaFactor(1.6f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_NonFiniteInput_ReturnsFull()
        {
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(float.NaN));
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(float.PositiveInfinity));
        }

        [Fact]
        public void CameraAlphaFactor_SmallBody_MatchesLegacyThresholds()
        {
            // 小体型（世界高 0.8m）：worldH×0.9=0.72<2.0、worldH×0.45=0.36<1.2 → 阈值回落 1.2/2.0，行为不变
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.2f, 0.8f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(2.0f, 0.8f), 6);
            Assert.Equal(0.5f, PhantomRules.CameraAlphaFactor(1.6f, 0.8f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_LargeBody_CapsThresholds()
        {
            // 巨体世界高 4.5m（切片十f加帽）：hideDist=max(1.2, min(2.025, 2.0))=2.0、fadeStart=max(2.0, min(4.05, 4.0))=4.0
            float hideDist = 2.0f;
            float fadeStart = 4.0f;
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(hideDist, 4.5f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(fadeStart, 4.5f), 6);
            Assert.Equal(0.5f, PhantomRules.CameraAlphaFactor((hideDist + fadeStart) / 2f, 4.5f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(10f, 4.5f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_B08WorldHeight2p4_ExtendsFadeStart()
        {
            // B08 修后世界高 2.4m：fadeStart=max(2.0, min(2.16, 4.0))=2.16（比旧 2.0 更远才恢复满 alpha）；hideDist 仍 1.2
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.2f, 2.4f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(2.16f, 2.4f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_HugeWorldHeight_CapsThresholds()
        {
            // 切片十f：巨大化后 worldH 变大（如 S04 龙原大 15m），淡出阈值加帽：
            // hideDist=max(1.2, min(6.75, 2.0))=2.0、fadeStart=max(2.0, min(13.5, 4.0))=4.0
            float hideDist = 2.0f;
            float fadeStart = 4.0f;
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(hideDist, 15f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(fadeStart, 15f), 6);
            Assert.Equal(0.5f, PhantomRules.CameraAlphaFactor((hideDist + fadeStart) / 2f, 15f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_DefaultCameraDistance_GiantFullVisibility()
        {
            // 切片十f：淡出度量改相机→包围盒中心；hideDist/fadeStart 加帽（2.0/4.0）。
            // 脚底落地后默认第三人称机位距巨兽中心 ≥4m → 满显（不再被旧 hideDist 6.84m 淡没）。
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(4.0f, 15f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(5.0f, 15f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_CameraInsideBodyCavity_FadesOut()
        {
            // 切片十f：相机钻进巨兽躯腔（距中心 ≤ hideDist 2.0）→ 淡出（顺带缓解全屏泛青债）
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.5f, 15f), 6);
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(2.0f, 15f), 6);
        }

        [Fact]
        public void CameraAlphaFactor_NonFiniteWorldHeight_FallsBackToLegacy()
        {
            // 世界高 NaN/Inf/负 → 按 0 处理（阈值回落 1.2/2.0）；dist 非有限仍按最远距离处理
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.2f, float.NaN), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(2.0f, float.PositiveInfinity), 6);
            Assert.Equal(0f, PhantomRules.CameraAlphaFactor(1.2f, -3f), 6);
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(float.NaN, 4.5f));
            Assert.Equal(1f, PhantomRules.CameraAlphaFactor(float.PositiveInfinity, 4.5f));
        }

        // ---------- 三态模式决策（切片五：phantom 态部件抑制） ----------

        [Theory]
        [InlineData("parts", "parts")]
        [InlineData("phantom", "phantom")]
        [InlineData("both", "both")]
        [InlineData("Parts", "parts")]      // 大小写不敏感
        [InlineData("  both  ", "both")]   // 首尾空白 trim
        public void NormalizeMode_KnownModes_Normalize(string input, string expected)
        {
            Assert.Equal(expected, PhantomRules.NormalizeMode(input));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("garbage")]
        [InlineData("parts_and_phantom")]
        public void NormalizeMode_UnknownOrEmpty_FallsBackToBoth(string input)
        {
            // 未知/空值回落默认 both（部件+虚影），绝不静默隐藏两种表现
            Assert.Equal("both", PhantomRules.NormalizeMode(input));
        }

        [Theory]
        [InlineData("parts", false)]
        [InlineData("phantom", true)]
        [InlineData("both", true)]
        [InlineData("garbage", true)] // 未知回落 both → 显虚影
        public void ModeShowsPhantom_MapsMode(string mode, bool expected)
        {
            Assert.Equal(expected, PhantomRules.ModeShowsPhantom(mode));
        }

        [Theory]
        [InlineData("parts", true)]
        [InlineData("phantom", false)]
        [InlineData("both", true)]
        [InlineData("garbage", true)] // 未知回落 both → 挂部件
        public void ModeShowsParts_MapsMode(string mode, bool expected)
        {
            Assert.Equal(expected, PhantomRules.ModeShowsParts(mode));
        }

        [Fact]
        public void ModeShowsPartsAndPhantom_AreConsistent()
        {
            // 三态语义不变量：parts=仅部件（有部件无虚影）、phantom=仅虚影（无部件有虚影）、both=全有；
            // 任意归一化模式下，部件与虚影绝不「同时全无」；且 both 时两者皆真。
            Assert.True(PhantomRules.ModeShowsParts("parts") && !PhantomRules.ModeShowsPhantom("parts"));
            Assert.True(!PhantomRules.ModeShowsParts("phantom") && PhantomRules.ModeShowsPhantom("phantom"));
            Assert.True(PhantomRules.ModeShowsParts("both") && PhantomRules.ModeShowsPhantom("both"));
        }

        // ---------- 切片七：残留网格名字启发黑名单（IsResidueName） ----------

        [Theory]
        [InlineData("vfx_HitSparks", true)]
        [InlineData("VFX_spark", true)]          // 大小写不敏感
        [InlineData("effect_puff", true)]
        [InlineData("projectile_trail", true)]
        [InlineData("trail_ribbon", true)]
        [InlineData("flare_glow", true)]
        [InlineData("shadow_plane", true)]       // 齿轮r3b：地面阴影贴花
        [InlineData("Shadow", true)]             // 大小写不敏感
        [InlineData("decal_ground", true)]
        [InlineData("Wolf", false)]             // 本体网格不误伤
        [InlineData("Troll", false)]            // 本体 SkinnedMeshRenderer 名不含关键词
        [InlineData("", false)]
        public void IsResidueName_MatchesKeywords(string name, bool expected)
        {
            Assert.Equal(expected, PhantomRules.IsResidueName(name));
        }

        [Fact]
        public void IsResidueName_Null_ReturnsFalse()
        {
            Assert.False(PhantomRules.IsResidueName(null));
        }

        // ---------- 精修r2：每兽 dy/scale override（钳制/合法校验/叠加数学/JSON 编解码） ----------

        [Fact]
        public void TuneConstants_AreInExpectedRanges()
        {
            Assert.Equal(-10f, PhantomRules.TuneDyMinMeters, 3);
            Assert.Equal(10f, PhantomRules.TuneDyMaxMeters, 3);
            Assert.Equal(0.2f, PhantomRules.TuneScaleMin, 3);
            Assert.Equal(5f, PhantomRules.TuneScaleMax, 3);
        }

        [Fact]
        public void ClampTuneDy_ClampsToRange()
        {
            Assert.Equal(0f, PhantomRules.ClampTuneDy(0f), 6);
            Assert.Equal(10f, PhantomRules.ClampTuneDy(10f), 6);
            Assert.Equal(-10f, PhantomRules.ClampTuneDy(-10f), 6);
            Assert.Equal(10f, PhantomRules.ClampTuneDy(100f), 6);
            Assert.Equal(-10f, PhantomRules.ClampTuneDy(-100f), 6);
            Assert.Equal(0f, PhantomRules.ClampTuneDy(float.NaN), 6);
            Assert.Equal(0f, PhantomRules.ClampTuneDy(float.PositiveInfinity), 6);
            Assert.Equal(0f, PhantomRules.ClampTuneDy(float.NegativeInfinity), 6);
        }

        [Fact]
        public void ClampTuneScale_ClampsToRange()
        {
            Assert.Equal(1f, PhantomRules.ClampTuneScale(1f), 6);
            Assert.Equal(5f, PhantomRules.ClampTuneScale(5f), 6);
            Assert.Equal(0.2f, PhantomRules.ClampTuneScale(0.2f), 6);
            Assert.Equal(5f, PhantomRules.ClampTuneScale(100f), 6);
            Assert.Equal(0.2f, PhantomRules.ClampTuneScale(0.01f), 6);
            Assert.Equal(1f, PhantomRules.ClampTuneScale(0f), 6);
            Assert.Equal(1f, PhantomRules.ClampTuneScale(-1f), 6);
            Assert.Equal(1f, PhantomRules.ClampTuneScale(float.NaN), 6);
            Assert.Equal(1f, PhantomRules.ClampTuneScale(float.PositiveInfinity), 6);
        }

        [Fact]
        public void IsValidTuneDy_OnlyFiniteInRange()
        {
            Assert.True(PhantomRules.IsValidTuneDy(0f));
            Assert.True(PhantomRules.IsValidTuneDy(10f));
            Assert.True(PhantomRules.IsValidTuneDy(-10f));
            Assert.False(PhantomRules.IsValidTuneDy(10.1f));
            Assert.False(PhantomRules.IsValidTuneDy(-10.1f));
            Assert.False(PhantomRules.IsValidTuneDy(float.NaN));
            Assert.False(PhantomRules.IsValidTuneDy(float.PositiveInfinity));
        }

        [Fact]
        public void IsValidTuneScale_OnlyFiniteInRange()
        {
            Assert.True(PhantomRules.IsValidTuneScale(1f));
            Assert.True(PhantomRules.IsValidTuneScale(0.2f));
            Assert.True(PhantomRules.IsValidTuneScale(5f));
            Assert.False(PhantomRules.IsValidTuneScale(0.19f));
            Assert.False(PhantomRules.IsValidTuneScale(5.1f));
            Assert.False(PhantomRules.IsValidTuneScale(0f));
            Assert.False(PhantomRules.IsValidTuneScale(-1f));
            Assert.False(PhantomRules.IsValidTuneScale(float.NaN));
        }

        [Fact]
        public void EffectiveScaleK_StacksOverrideOnTopOfBaseK()
        {
            // 最终缩放 = 巨大化 k × scale override（叠乘）
            Assert.Equal(2f, PhantomRules.EffectiveScaleK(2f, 1f), 6);
            Assert.Equal(3f, PhantomRules.EffectiveScaleK(2f, 1.5f), 6);
            Assert.Equal(1f, PhantomRules.EffectiveScaleK(1f, 1f), 6);
            Assert.Equal(0.5f, PhantomRules.EffectiveScaleK(1f, 0.5f), 6);
        }

        [Fact]
        public void EffectiveScaleK_ClampsBogusOverride()
        {
            // 越界 scale override 由 ClampTuneScale 收敛，不产出 NaN/负缩放
            Assert.Equal(2f * 5f, PhantomRules.EffectiveScaleK(2f, 100f), 6);
            Assert.Equal(2f * 0.2f, PhantomRules.EffectiveScaleK(2f, 0.001f), 6);
            Assert.Equal(2f * 1f, PhantomRules.EffectiveScaleK(2f, float.NaN), 6);
            Assert.Equal(2f * 1f, PhantomRules.EffectiveScaleK(2f, -3f), 6);
        }

        [Fact]
        public void EffectiveScaleK_BogusBaseK_FallsBackToOne()
        {
            // baseK 非有限/≤0 回落 1（不产出 NaN/负缩放）
            Assert.Equal(1.5f, PhantomRules.EffectiveScaleK(float.NaN, 1.5f), 6);
            Assert.Equal(1.5f, PhantomRules.EffectiveScaleK(0f, 1.5f), 6);
            Assert.Equal(1.5f, PhantomRules.EffectiveScaleK(-2f, 1.5f), 6);
        }

        [Fact]
        public void EffectiveAnchorOffsetY_AddsDyToAnchorOffset()
        {
            Assert.Equal(0f, PhantomRules.EffectiveAnchorOffsetY(0f, 0f), 6);
            Assert.Equal(-2.5f, PhantomRules.EffectiveAnchorOffsetY(0f, -2.5f), 6);
            Assert.Equal(3f, PhantomRules.EffectiveAnchorOffsetY(0.5f, 2.5f), 6);
        }

        [Fact]
        public void EffectiveAnchorOffsetY_ClampsBogusDy()
        {
            Assert.Equal(10f, PhantomRules.EffectiveAnchorOffsetY(0f, 100f), 6);
            Assert.Equal(-10f, PhantomRules.EffectiveAnchorOffsetY(0f, -100f), 6);
            Assert.Equal(0f, PhantomRules.EffectiveAnchorOffsetY(0f, float.NaN), 6);
        }

        // ---------- 精修r2：phantom-tuning.json 编解码往返 ----------

        [Fact]
        public void PhantomTuningJson_RoundTripsOverrides()
        {
            var input = new Dictionary<string, PhantomTune>(StringComparer.OrdinalIgnoreCase)
            {
                { "S04", new PhantomTune(-2.5f, 1f) },
                { "B01", new PhantomTune(0.3f, 1.2f) },
            };
            string json = PhantomTuningJson.Serialize(input);
            Dictionary<string, PhantomTune> parsed;
            Assert.True(PhantomTuningJson.TryParse(json, out parsed));
            Assert.NotNull(parsed);
            Assert.Equal(2, parsed.Count);
            Assert.Equal(-2.5f, parsed["S04"].Dy, 6);
            Assert.Equal(1f, parsed["S04"].Scale, 6);
            Assert.Equal(0.3f, parsed["B01"].Dy, 6);
            Assert.Equal(1.2f, parsed["B01"].Scale, 6);
        }

        [Fact]
        public void PhantomTuningJson_EmptyOverrides_SerializesAndParsesEmpty()
        {
            string json = PhantomTuningJson.Serialize(new Dictionary<string, PhantomTune>());
            Dictionary<string, PhantomTune> parsed;
            Assert.True(PhantomTuningJson.TryParse(json, out parsed));
            Assert.NotNull(parsed);
            Assert.Empty(parsed);
        }

        [Fact]
        public void PhantomTuningJson_BadInput_ReturnsFalse()
        {
            Dictionary<string, PhantomTune> parsed;
            Assert.False(PhantomTuningJson.TryParse("", out parsed));
            Assert.False(PhantomTuningJson.TryParse(null, out parsed));
            Assert.False(PhantomTuningJson.TryParse("{ not json", out parsed));
            Assert.False(PhantomTuningJson.TryParse("{\"version\": 1, \"overrides\": {", out parsed));
            Assert.False(PhantomTuningJson.TryParse("{\"overrides\": { \"S04\": { \"dy\": \"x\" } } }", out parsed));
        }

        [Fact]
        public void PhantomTuningJson_ClampsLoadedValues()
        {
            // 手工改坏文件：dy 越界 → 钳制；scale 越界 → 钳制；缺字段 → 默认
            string json = "{\"version\":1,\"overrides\":{\"S04\":{\"dy\":-99,\"scale\":99},\"B01\":{\"dy\":1.5}}}";
            Dictionary<string, PhantomTune> parsed;
            Assert.True(PhantomTuningJson.TryParse(json, out parsed));
            Assert.Equal(-10f, parsed["S04"].Dy, 6);   // 钳制到下限
            Assert.Equal(5f, parsed["S04"].Scale, 6);  // 钳制到上限
            Assert.Equal(1.5f, parsed["B01"].Dy, 6);
            Assert.Equal(1f, parsed["B01"].Scale, 6);  // 缺 scale → 默认 1
        }

        // ---------- 齿轮r2 + M7-08：pose 排序名表单真源（目录与 spawn 共用，跨端索引铁律；攻击优先+表现组） ----------

        [Fact]
        public void SortedAttackTriggers_FiltersAndSortsOrdinalAscending()
        {
            // Animator 参数顺序乱序 + 非攻击 + 重复；期望 = 攻击语义过滤 + 攻击组 Ordinal 升序去重
            var input = new List<string> { "attack_bite", "attack", "walk", "attack1", "punch", "attack_bite" };
            string[] sorted = PhantomRules.SortedAttackTriggers(input);
            // Ordinal：attack < attack1('1'=0x31) < attack_bite('_'=0x5F) < punch
            Assert.Equal(new[] { "attack", "attack1", "attack_bite", "punch" }, sorted);
        }

        [Fact]
        public void SortedAttackTriggers_EmptyNullAndUnknown_CollapseToEmpty()
        {
            Assert.Empty(PhantomRules.SortedAttackTriggers(null));
            Assert.Empty(PhantomRules.SortedAttackTriggers(new List<string>()));
            Assert.Empty(PhantomRules.SortedAttackTriggers(new List<string> { "walk", "idle", "" }));
            // M7-08：taunt/attack_taunt 不再归 None（表现语义），不能仍断言空
            Assert.Empty(PhantomRules.SortedAttackTriggers(new List<string> { "walk", "idle", "death", "equip" }));
        }

        // M7-08：表现语义纳入目录——攻击组（Ordinal）在前 + 表现组（Ordinal）在后，默认 [0] = 攻击优先不变。
        [Fact]
        public void SortedAttackTriggers_ExpandsExpressionTriggers_AttacksFirstThenExpressions()
        {
            var input = new List<string>
            {
                "howl", "attack", "jump", "attack_bite", "wakeup", "walk", "roar", "attack1"
            };
            string[] sorted = PhantomRules.SortedAttackTriggers(input);
            // 攻击组 Ordinal：attack < attack1 < attack_bite；表现组 Ordinal：howl < jump < roar < wakeup
            Assert.Equal(new[] { "attack", "attack1", "attack_bite", "howl", "jump", "roar", "wakeup" }, sorted);
        }

        // M7-08：默认自动选型 = 名表[0] = 攻击组第一个（攻击优先不变，PickAttackTrigger 语义保持）。
        [Fact]
        public void SortedAttackTriggers_FirstElementIsAttack_WhenAttackExists()
        {
            var input = new List<string> { "roar", "jump", "attack", "howl" };
            string[] sorted = PhantomRules.SortedAttackTriggers(input);
            Assert.NotEmpty(sorted);
            Assert.Equal("attack", sorted[0]); // 默认 [0] 必须是攻击（非表现）
            Assert.True(BeastAnimRules.IsMeleeAttackTriggerName(sorted[0]));
        }

        // M7-08：无攻击但有表现 trigger 的生物（退化）→ 表现组照常入目录。
        [Fact]
        public void SortedAttackTriggers_OnlyExpressions_WhenNoAttack()
        {
            var input = new List<string> { "jump", "wakeup", "stagger", "taunt" };
            string[] sorted = PhantomRules.SortedAttackTriggers(input);
            Assert.Equal(new[] { "jump", "stagger", "taunt", "wakeup" }, sorted);
        }

        // M7-08：attack_roar 归攻击（Attack 优先于 Expression），不落入表现组。
        [Fact]
        public void SortedAttackTriggers_AttackPrefixedExpressionKeyword_ClassifiesAsAttack()
        {
            var input = new List<string> { "attack_roar", "roar" };
            string[] sorted = PhantomRules.SortedAttackTriggers(input);
            Assert.Equal(new[] { "attack_roar", "roar" }, sorted); // 攻击组 [attack_roar] 在前，表现组 [roar] 在后
        }

        // M7-08：跨端字节级一致——同输入重复调用输出逐字节相同（名表稳定是 dd_vis_pose 索引铁律）。
        [Fact]
        public void SortedAttackTriggers_IdempotentAcrossRepeatedCalls()
        {
            var input = new List<string> { "jump", "attack", "howl", "attack1", "attack", "howl" };
            var a = PhantomRules.SortedAttackTriggers(input);
            var b = PhantomRules.SortedAttackTriggers(input);
            Assert.Equal(a, b);
        }

        // ---------- 齿轮r2：缺 key 合并（修复 Set 缺 key 落盘 scale:0 误导） ----------

        [Fact]
        public void MergeTune_MissingKeyOnlyDy_FallsBackScaleToDefaultOne()
        {
            // 核心 bug 回归：缺 key 只设 dy 时，scale 必须回退 1（Default），而非 struct default 的 0
            PhantomTune merged = PhantomRules.MergeTune(default(PhantomTune), false, 2.5f, null);
            Assert.Equal(2.5f, merged.Dy, 6);
            Assert.Equal(1f, merged.Scale, 6);
        }

        [Fact]
        public void MergeTune_MissingKeyOnlyScale_FallsBackDyToZero()
        {
            PhantomTune merged = PhantomRules.MergeTune(default(PhantomTune), false, null, 1.5f);
            Assert.Equal(0f, merged.Dy, 6);
            Assert.Equal(1.5f, merged.Scale, 6);
        }

        [Fact]
        public void MergeTune_MissingKeyBothNull_ReturnsDefault()
        {
            PhantomTune merged = PhantomRules.MergeTune(default(PhantomTune), false, null, null);
            Assert.True(merged.IsDefault);
            Assert.Equal(0f, merged.Dy, 6);
            Assert.Equal(1f, merged.Scale, 6);
        }

        [Fact]
        public void MergeTune_ExistingKey_PreservesUnsetAxis()
        {
            var cur = new PhantomTune(-2.5f, 1.2f);
            // 只设 dy → scale 保留 1.2
            PhantomTune onlyDy = PhantomRules.MergeTune(cur, true, 3f, null);
            Assert.Equal(3f, onlyDy.Dy, 6);
            Assert.Equal(1.2f, onlyDy.Scale, 6);
            // 只设 scale → dy 保留 -2.5
            PhantomTune onlyScale = PhantomRules.MergeTune(cur, true, null, 2f);
            Assert.Equal(-2.5f, onlyScale.Dy, 6);
            Assert.Equal(2f, onlyScale.Scale, 6);
        }

        [Fact]
        public void MergeTune_ClampsOutOfRangeAndNonFinite()
        {
            // 缺 key 只设 scale=99 → 钳到上限 5（而非 99）；只设 dy=NaN → 回退 0
            PhantomTune scaleClamp = PhantomRules.MergeTune(default(PhantomTune), false, null, 99f);
            Assert.Equal(5f, scaleClamp.Scale, 6);
            PhantomTune dyNan = PhantomRules.MergeTune(default(PhantomTune), false, float.NaN, null);
            Assert.Equal(0f, dyNan.Dy, 6);
            Assert.Equal(1f, dyNan.Scale, 6);
        }

        // ---------- 齿轮r6：tuning json hidden 标志 + 滑条步长量化 ----------

        [Fact]
        public void PhantomTuningJson_HiddenRoundTrips()
        {
            var input = new Dictionary<string, PhantomTune>(StringComparer.OrdinalIgnoreCase)
            {
                { "S04", new PhantomTune(-2.5f, 1.2f) },
            };
            string json = PhantomTuningJson.Serialize(input, true);
            Dictionary<string, PhantomTune> parsed;
            bool hidden;
            Assert.True(PhantomTuningJson.TryParse(json, out parsed, out hidden));
            Assert.True(hidden);
            Assert.Equal(-2.5f, parsed["S04"].Dy, 6);
            Assert.Equal(1.2f, parsed["S04"].Scale, 6);
        }

        [Fact]
        public void PhantomTuningJson_HiddenFalseAndLegacyFile_FallBackToFalse()
        {
            // 旧签名（无 hidden）→ hidden=false；旧文件无 hidden 字段 → 回落 false
            Dictionary<string, PhantomTune> parsed;
            bool hidden;
            Assert.True(PhantomTuningJson.TryParse("{\"version\":1,\"overrides\":{}}", out parsed, out hidden));
            Assert.False(hidden);

            var d = new Dictionary<string, PhantomTune>();
            string json = PhantomTuningJson.Serialize(d);
            Assert.DoesNotContain("hidden", json); // false 不落盘
            Assert.True(PhantomTuningJson.TryParse(json, out parsed, out hidden));
            Assert.False(hidden);
        }

        [Fact]
        public void QuantizeTuneDy_RoundsToStep_AndClamps()
        {
            Assert.Equal(0f, PhantomRules.QuantizeTuneDy(0f), 6);
            Assert.Equal(0.1f, PhantomRules.QuantizeTuneDy(0.14f), 6);
            Assert.Equal(0.2f, PhantomRules.QuantizeTuneDy(0.15f), 6);
            Assert.Equal(10f, PhantomRules.QuantizeTuneDy(99f), 6);       // 越界钳到上限
            Assert.Equal(-10f, PhantomRules.QuantizeTuneDy(-99f), 6);     // 越界钳到下限
            Assert.Equal(0f, PhantomRules.QuantizeTuneDy(float.NaN), 6);  // 非有限回落 0
        }

        [Fact]
        public void QuantizeTuneScale_RoundsToStep_AndClamps()
        {
            Assert.Equal(1f, PhantomRules.QuantizeTuneScale(1f), 6);
            Assert.Equal(1.05f, PhantomRules.QuantizeTuneScale(1.049f), 6);
            Assert.Equal(1.1f, PhantomRules.QuantizeTuneScale(1.075f), 6);
            Assert.Equal(5f, PhantomRules.QuantizeTuneScale(99f), 6);       // 越界钳到上限
            Assert.Equal(0.2f, PhantomRules.QuantizeTuneScale(0.01f), 6);   // 越界钳到下限
            Assert.Equal(1f, PhantomRules.QuantizeTuneScale(float.NaN), 6); // 非有限回落 1
        }
    }
}
