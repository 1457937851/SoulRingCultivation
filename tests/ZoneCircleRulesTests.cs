using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 旋转法阵纯规则层（ZoneCircleRules）离线测试：类型/元素映射、粒子配额算术边界、
    // 进度钳制（复用 ChannelRangeRules.Clamp01）、年份外圈色（含 year<=0 与万年档提亮下限）。
    public sealed class ZoneCircleRulesTests
    {
        // ---------------- 类型 → 骨架键 ----------------

        [Fact]
        public void SkeletonKey_MapsThreeKinds_AndNullsUnknown()
        {
            Assert.Equal("skeleton_zone", ZoneCircleRules.SkeletonKey("zone"));
            Assert.Equal("skeleton_trap", ZoneCircleRules.SkeletonKey("trap"));
            Assert.Equal("skeleton_channel", ZoneCircleRules.SkeletonKey("channel"));

            Assert.Null(ZoneCircleRules.SkeletonKey(null));
            Assert.Null(ZoneCircleRules.SkeletonKey(""));
            Assert.Null(ZoneCircleRules.SkeletonKey("ZONE"));
            Assert.Null(ZoneCircleRules.SkeletonKey("unknown"));
        }

        [Fact]
        public void SkeletonKey_MapsInstantKinds_ReusingZoneForInstant()
        {
            // Slice 13：瞬时范围圆复用领域骨架；线/扇各用新纹样；2026-12-22 自身法阵 self→skeleton_self
            Assert.Equal("skeleton_zone", ZoneCircleRules.SkeletonKey("instant"));
            Assert.Equal("skeleton_line", ZoneCircleRules.SkeletonKey("line"));
            Assert.Equal("skeleton_cone", ZoneCircleRules.SkeletonKey("cone"));
            Assert.Equal("skeleton_self", ZoneCircleRules.SkeletonKey("self"));
            Assert.Equal("skeleton_self", ZoneCircleRules.SkeletonSelfKey);
        }

        [Fact]
        public void InstantSkeletonKind_MapsCircleLineCone_AndNullsOthers()
        {
            Assert.Equal("instant", ZoneCircleRules.InstantSkeletonKind(AimShapeKind.Circle));
            Assert.Equal("line", ZoneCircleRules.InstantSkeletonKind(AimShapeKind.Line));
            Assert.Equal("cone", ZoneCircleRules.InstantSkeletonKind(AimShapeKind.Cone));
            Assert.Null(ZoneCircleRules.InstantSkeletonKind(AimShapeKind.None));
            Assert.Null(ZoneCircleRules.InstantSkeletonKind((AimShapeKind)99));
            // 所有映射结果都能闭环回一个合法骨架键
            foreach (AimShapeKind sh in new[] { AimShapeKind.Circle, AimShapeKind.Line, AimShapeKind.Cone })
            {
                string kind = ZoneCircleRules.InstantSkeletonKind(sh);
                Assert.False(string.IsNullOrEmpty(kind));
                Assert.False(string.IsNullOrEmpty(ZoneCircleRules.SkeletonKey(kind)));
            }
        }

        [Fact]
        public void InstantFlashConstants_ArePinnedAndInRange()
        {
            Assert.Equal(0.20f, ZoneCircleRules.InstantFlashInSeconds);
            // [规格同步 · 2026-12-22 尘拍板停留 1.0s] 0.10 → 1.0（0.2 展开 + 1.0 停留 + 0.5 淡出 = 1.7s）。
            Assert.Equal(1.0f, ZoneCircleRules.InstantFlashHoldSeconds);
            Assert.Equal(0.15f, ZoneCircleRules.InstantFlashStartScale);
            Assert.Equal(0.5f, ZoneCircleRules.InstantFlashStartAlpha);
            Assert.Equal(0.15f, ZoneCircleRules.InstantLineExpandSeconds);
            Assert.True(ZoneCircleRules.InstantFlashStartScale > 0f && ZoneCircleRules.InstantFlashStartScale < 1f);
            Assert.True(ZoneCircleRules.InstantFlashStartAlpha > 0f && ZoneCircleRules.InstantFlashStartAlpha < 1f);
            Assert.True(ZoneCircleRules.InstantFlashInSeconds > 0f);
            Assert.True(ZoneCircleRules.InstantFlashHoldSeconds > 0f);
            Assert.True(ZoneCircleRules.InstantLineExpandSeconds > 0f);
        }

        [Fact]
        public void SelfCircleRadius_Base2m_AndSameScaleFormulaAsGenericCircle()
        {
            // [2026-12-22 尘拍板] 自身脚下法阵（support → SelfCircle）基础半径 2 米，
            // 缩放口径与通用圆闪 PresetCircleRadius 一致：基础 × (0.85 + 0.15×s)，s 由调用侧 Clamp(scale,0.5,2.5)。
            Assert.Equal(2.0f, ZoneCircleRules.SelfCircleRadiusBase);
            Assert.Equal(1.85f, ZoneCircleRules.SelfCircleRadius(0.5f), 4);
            Assert.Equal(2.0f, ZoneCircleRules.SelfCircleRadius(1.0f), 4);
            Assert.Equal(2.15f, ZoneCircleRules.SelfCircleRadius(1.5f), 4);
            Assert.Equal(2.45f, ZoneCircleRules.SelfCircleRadius(2.5f), 4);

            // 缩放比例与通用圆同 s 全等：Self(s)/Self(1.0) == (0.85+0.15×s)/(0.85+0.15×1.0)
            foreach (float s in new[] { 0.5f, 1.5f, 2.5f })
            {
                float genericRatio = (0.85f + 0.15f * s) / (0.85f + 0.15f * 1.0f);
                float selfRatio = ZoneCircleRules.SelfCircleRadius(s) / ZoneCircleRules.SelfCircleRadius(1.0f);
                Assert.Equal(genericRatio, selfRatio, 4);
            }

            // 区间：全 s 范围落在「约 2 米」（1.85~2.45），单调递增；且与通用圆最小 2.4×0.925=2.22 不同源（不吃技能 radius）
            Assert.InRange(ZoneCircleRules.SelfCircleRadius(0.5f), 1.85f, 2.0f);
            Assert.True(ZoneCircleRules.SelfCircleRadius(1.0f) > ZoneCircleRules.SelfCircleRadius(0.5f));
            Assert.True(ZoneCircleRules.SelfCircleRadius(2.5f) > ZoneCircleRules.SelfCircleRadius(1.0f));
            Assert.True(ZoneCircleRules.SelfCircleRadius(2.5f) <= 2.5f);
        }

        // ---------------- 元素 → 徽章键 ----------------

        [Fact]
        public void ElementBadgeKey_MapsFourElements_AndDefaultsToNeutral()
        {
            Assert.Equal("emblem_fire", ZoneCircleRules.ElementBadgeKey("fire"));
            Assert.Equal("emblem_frost", ZoneCircleRules.ElementBadgeKey("frost"));
            Assert.Equal("emblem_lightning", ZoneCircleRules.ElementBadgeKey("lightning"));
            Assert.Equal("emblem_poison", ZoneCircleRules.ElementBadgeKey("poison"));

            // 其它 / 空 / null / 未知 / 大小写不符一律回退中性兜底
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey(null));
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey(""));
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey("slash"));
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey("blunt"));
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey("FIRE"));
            Assert.Equal("emblem_neutral", ZoneCircleRules.ElementBadgeKey("unknown"));
        }

        [Fact]
        public void AllMappedKeys_ExistInVfxCatalog()
        {
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("zone")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("trap")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("channel")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("instant")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("line")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("cone")));
            Assert.True(VfxCatalog.Contains(ZoneCircleRules.SkeletonKey("self"))); // 2026-12-22 自身法阵
            foreach (string el in new[] { "fire", "frost", "lightning", "poison", null, "", "slash" })
            {
                Assert.True(VfxCatalog.Contains(ZoneCircleRules.ElementBadgeKey(el)), "徽章键不在 VfxCatalog: " + el);
            }
            foreach (string el in new[] { "fire", "frost", "lightning", "poison" })
            {
                string overlay = ZoneCircleRules.ElementOverlayKey(el);
                Assert.NotNull(overlay);
                Assert.True(VfxCatalog.Contains(overlay), "元素纹层键不在 VfxCatalog: " + overlay);
            }
        }

        [Fact]
        public void ElementOverlayKey_MapsFourElements_AndNullsNeutralUnknown()
        {
            Assert.Equal("element_fire", ZoneCircleRules.ElementOverlayKey("fire"));
            Assert.Equal("element_frost", ZoneCircleRules.ElementOverlayKey("frost"));
            Assert.Equal("element_lightning", ZoneCircleRules.ElementOverlayKey("lightning"));
            Assert.Equal("element_poison", ZoneCircleRules.ElementOverlayKey("poison"));
            Assert.Null(ZoneCircleRules.ElementOverlayKey(null));
            Assert.Null(ZoneCircleRules.ElementOverlayKey(""));
            Assert.Null(ZoneCircleRules.ElementOverlayKey("neutral"));
            Assert.Null(ZoneCircleRules.ElementOverlayKey("slash"));
            Assert.Null(ZoneCircleRules.ElementOverlayKey("FIRE"));
            Assert.Null(ZoneCircleRules.ElementOverlayKey("unknown"));
            Assert.Equal(0.9f, ZoneCircleRules.ElementOverlayAlpha);
            Assert.Equal(8f, ZoneCircleRules.ElementOverlayDegPerSecond);
            Assert.True(ZoneCircleRules.ElementOverlayDegPerSecond > 0f);
        }

        [Fact]
        public void TeammateColorConstants_AreCyanBlue()
        {
            // 远端（队友端）青蓝简化颜色常量（2026-12-20 尘拍板）
            Assert.Equal(0.44f, ZoneCircleRules.TeammateColorR);
            Assert.Equal(0.85f, ZoneCircleRules.TeammateColorG);
            Assert.Equal(1.0f, ZoneCircleRules.TeammateColorB);
            Assert.InRange(ZoneCircleRules.TeammateColorR, 0f, 1f);
            Assert.InRange(ZoneCircleRules.TeammateColorG, 0f, 1f);
            Assert.InRange(ZoneCircleRules.TeammateColorB, 0f, 1f);
        }

        // ---------------- 立体范围特效（2.2m 元素幕）常量与纯函数 ----------------

        [Fact]
        public void RangeVolumeConstants_PinnedAndInRange()
        {
            Assert.Equal(2.2f, ZoneCircleRules.RangeVolumeHeight);
            Assert.Equal(0.18f, ZoneCircleRules.RangeVolumeGrowSeconds);
            Assert.Equal(0.50f, ZoneCircleRules.RangeVolumeHoldSeconds); // 规格同步 · 保持=淡出
            Assert.Equal(0.5f, ZoneCircleRules.RangeVolumeFadeSeconds);
            Assert.Equal(0.7f, ZoneCircleRules.RangeVolumeEmberSeconds);
            Assert.Equal(0.32f, ZoneCircleRules.RangeVolumeTrailAlpha);
            Assert.Equal(0.10f, ZoneCircleRules.RangeVolumeTrailLagSeconds);
            Assert.Equal(0.85f, ZoneCircleRules.RangeVolumeBaseAlpha);
            Assert.Equal(0.5f, ZoneCircleRules.RangeVolumeNeutralAlpha);
            Assert.Equal(0.28f, ZoneCircleRules.RangeVolumeEmberAlpha);
            Assert.Equal(0.60f, ZoneCircleRules.RangeVolumeUvRadiusMin);
            Assert.Equal(1.00f, ZoneCircleRules.RangeVolumeUvRadiusMax);
            Assert.Equal(120f, ZoneCircleRules.RangeVolumeLineArcDeg);
            // 远端直线宽度兵底（缺余留形状段时用；仅视觉）
            Assert.Equal(1.0f, ZoneCircleRules.RangeVolumeRemoteFallbackLineWidth);
            Assert.InRange(ZoneCircleRules.RangeVolumeRemoteFallbackLineWidth, 0.1f, 5f);
            Assert.Equal(0.18f, ZoneCircleRules.RangeVolumeEdgeFeather01);
            Assert.Equal(24, ZoneCircleRules.RangeVolumeSegments);
            Assert.Equal(4, ZoneCircleRules.RangeVolumeRows);
            Assert.InRange(ZoneCircleRules.RangeVolumeScrollFire, 0.5f, 5f);
            Assert.InRange(ZoneCircleRules.RangeVolumeScrollFireSecond, 0.2f, ZoneCircleRules.RangeVolumeScrollFire);
            Assert.InRange(ZoneCircleRules.RangeVolumeScrollFrost, 0.05f, 1f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFrostBreathHz, 0.5f, 3f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFrostBreathDepth, 0.05f, 0.5f);
            Assert.InRange(ZoneCircleRules.RangeVolumeLightningJumpMinSeconds, 0.05f, 0.1f);
            Assert.InRange(ZoneCircleRules.RangeVolumeLightningJumpMaxSeconds, ZoneCircleRules.RangeVolumeLightningJumpMinSeconds, 0.12f);
            Assert.InRange(ZoneCircleRules.RangeVolumeLightningArcLifeSeconds, 0.03f, 0.15f);
            Assert.InRange(ZoneCircleRules.RangeVolumeScrollPoison, 0.05f, 1f);
            Assert.InRange(ZoneCircleRules.RangeVolumePoisonDrift, 0.02f, 0.5f);
            Assert.InRange(ZoneCircleRules.RangeVolumeScrollNeutral, 0.05f, 1f);
            // 圆幕绕本地 Y 轴旋转角速度（度/秒，替代会破坏极坐标环带 UV 的整图偏移）
            Assert.Equal(48f, ZoneCircleRules.RangeVolumeSpinFireDegPerSec);
            Assert.Equal(26f, ZoneCircleRules.RangeVolumeSpinFrostDegPerSec);
            Assert.Equal(20f, ZoneCircleRules.RangeVolumeSpinPoisonDegPerSec);
            Assert.Equal(16f, ZoneCircleRules.RangeVolumeSpinNeutralDegPerSec);
            Assert.InRange(ZoneCircleRules.RangeVolumeSpinFireDegPerSec, 20f, 90f);
            Assert.InRange(ZoneCircleRules.RangeVolumeSpinFrostDegPerSec, 10f, 60f);
            Assert.InRange(ZoneCircleRules.RangeVolumeSpinPoisonDegPerSec, 10f, 60f);
            Assert.InRange(ZoneCircleRules.RangeVolumeSpinNeutralDegPerSec, 10f, 60f);
            Assert.True(ZoneCircleRules.RangeVolumeSpinFireDegPerSec > ZoneCircleRules.RangeVolumeSpinFrostDegPerSec);
            // 拖尾层相对主幕的固定角度错开（度）
            Assert.Equal(14f, ZoneCircleRules.RangeVolumeTrailAngleOffsetDeg);
            Assert.InRange(ZoneCircleRules.RangeVolumeTrailAngleOffsetDeg, 5f, 60f);
            // 扇面小幅摆动（幅度有界不偏离瞄准扇形 + 频率）
            Assert.Equal(4.5f, ZoneCircleRules.RangeVolumeConeSwingFireDeg);
            Assert.Equal(3.0f, ZoneCircleRules.RangeVolumeConeSwingFireHz);
            Assert.Equal(2.5f, ZoneCircleRules.RangeVolumeConeSwingFrostDeg);
            Assert.Equal(0.9f, ZoneCircleRules.RangeVolumeConeSwingFrostHz);
            Assert.Equal(3.0f, ZoneCircleRules.RangeVolumeConeSwingPoisonDeg);
            Assert.Equal(1.5f, ZoneCircleRules.RangeVolumeConeSwingPoisonHz);
            Assert.Equal(2.0f, ZoneCircleRules.RangeVolumeConeSwingNeutralDeg);
            Assert.Equal(0.8f, ZoneCircleRules.RangeVolumeConeSwingNeutralHz);
            Assert.Equal(5f, ZoneCircleRules.RangeVolumeConeSwingLightningDeg);
            foreach (float deg in new[]
            {
                ZoneCircleRules.RangeVolumeConeSwingFireDeg, ZoneCircleRules.RangeVolumeConeSwingFrostDeg,
                ZoneCircleRules.RangeVolumeConeSwingPoisonDeg, ZoneCircleRules.RangeVolumeConeSwingNeutralDeg,
                ZoneCircleRules.RangeVolumeConeSwingLightningDeg,
            })
            {
                Assert.InRange(deg, 0.5f, 12f);
            }
            foreach (float hz in new[]
            {
                ZoneCircleRules.RangeVolumeConeSwingFireHz, ZoneCircleRules.RangeVolumeConeSwingFrostHz,
                ZoneCircleRules.RangeVolumeConeSwingPoisonHz, ZoneCircleRules.RangeVolumeConeSwingNeutralHz,
            })
            {
                Assert.InRange(hz, 0.2f, 5f);
            }
            Assert.InRange(ZoneCircleRules.RangeVolumeGrowStartAlpha, 0.1f, 0.9f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFlickerFireMin, 0.5f, 1f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFlickerFireMax, 1f, 2f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFlickerLightningMin, 0.2f, 0.8f);
            Assert.InRange(ZoneCircleRules.RangeVolumeFlickerLightningMax, 1f, 2f);
            Assert.InRange(ZoneCircleRules.RangeVolumeSparkCount, 8, 12);
            Assert.InRange(ZoneCircleRules.RangeVolumeFrostMoteCount, 2, 12);
            Assert.InRange(ZoneCircleRules.RangeVolumePoisonBubbleCount, 2, 12);
            Assert.InRange(ZoneCircleRules.RangeVolumeSparkScaleMeters, 0.02f, 0.3f);
            Assert.InRange(ZoneCircleRules.RangeVolumeSparkLifeMaxSeconds, 0.3f, 1f);
            Assert.Equal(3, ZoneCircleRules.RangeVolumeArcSegments);
            Assert.InRange(ZoneCircleRules.RangeVolumeArcThicknessMeters, 0.01f, 0.2f);
            // 总寿命（起手+保持+max(淡出,余焰)）= 0.18+0.50+0.70 = 1.38 秒（规格同步 · 保持=淡出）
            Assert.Equal(1.38f, ZoneCircleRules.RangeVolumeTotalSeconds(), 4);
            Assert.InRange(ZoneCircleRules.RangeVolumeTotalSeconds(), 1.2f, 1.5f);
        }

        [Fact]
        public void RangeVolumeMotion_MapsFourElements_NeutralFallback()
        {
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionFire, ZoneCircleRules.RangeVolumeMotion("fire"));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionFrost, ZoneCircleRules.RangeVolumeMotion("frost"));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionLightning, ZoneCircleRules.RangeVolumeMotion("lightning"));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionPoison, ZoneCircleRules.RangeVolumeMotion("poison"));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionNeutral, ZoneCircleRules.RangeVolumeMotion(null));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionNeutral, ZoneCircleRules.RangeVolumeMotion(""));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionNeutral, ZoneCircleRules.RangeVolumeMotion("slash"));
            Assert.Equal(ZoneCircleRules.RangeVolumeMotionNeutral, ZoneCircleRules.RangeVolumeMotion("FIRE"));

            Assert.Equal(ZoneCircleRules.RangeVolumeBaseAlpha, ZoneCircleRules.RangeVolumeBaseAlphaFor("fire"));
            Assert.Equal(ZoneCircleRules.RangeVolumeNeutralAlpha, ZoneCircleRules.RangeVolumeBaseAlphaFor("slash"));

            Assert.Equal(ZoneCircleRules.RangeVolumeSparkCount, ZoneCircleRules.RangeVolumeSparkCountFor("fire"));
            Assert.Equal(ZoneCircleRules.RangeVolumeFrostMoteCount, ZoneCircleRules.RangeVolumeSparkCountFor("frost"));
            Assert.Equal(ZoneCircleRules.RangeVolumePoisonBubbleCount, ZoneCircleRules.RangeVolumeSparkCountFor("poison"));
            Assert.Equal(0, ZoneCircleRules.RangeVolumeSparkCountFor("lightning"));
            Assert.Equal(0, ZoneCircleRules.RangeVolumeSparkCountFor(null));
        }

        [Fact]
        public void RangeVolumeTextureKey_ElementsUseOverlayTextures_NeutralFallsBackToSkeletons()
        {
            Assert.Equal("element_fire", ZoneCircleRules.RangeVolumeTextureKey("fire", AimShapeKind.Line));
            Assert.Equal("element_frost", ZoneCircleRules.RangeVolumeTextureKey("frost", AimShapeKind.Circle));
            Assert.Equal("element_lightning", ZoneCircleRules.RangeVolumeTextureKey("lightning", AimShapeKind.Cone));
            Assert.Equal("element_poison", ZoneCircleRules.RangeVolumeTextureKey("poison", AimShapeKind.Line));

            // 无元素/中性/未知 → 按形状回退骨架贴图
            Assert.Equal(ZoneCircleRules.SkeletonZoneKey, ZoneCircleRules.RangeVolumeTextureKey(null, AimShapeKind.Circle));
            Assert.Equal(ZoneCircleRules.SkeletonLineKey, ZoneCircleRules.RangeVolumeTextureKey("", AimShapeKind.Line));
            Assert.Equal(ZoneCircleRules.SkeletonConeKey, ZoneCircleRules.RangeVolumeTextureKey("slash", AimShapeKind.Cone));
            Assert.Null(ZoneCircleRules.RangeVolumeTextureKey("fire", AimShapeKind.None));
            Assert.Null(ZoneCircleRules.RangeVolumeTextureKey(null, AimShapeKind.None));

            // 全部映射结果都在随包 VfxCatalog 内
            foreach (string el in new[] { "fire", "frost", "lightning", "poison", null, "" })
            {
                foreach (AimShapeKind sh in new[] { AimShapeKind.Circle, AimShapeKind.Line, AimShapeKind.Cone })
                {
                    string key = ZoneCircleRules.RangeVolumeTextureKey(el, sh);
                    Assert.False(string.IsNullOrEmpty(key));
                    Assert.True(VfxCatalog.Contains(key), "立体范围贴图键不在 VfxCatalog: " + key);
                }
            }
        }

        [Fact]
        public void RangeVolumeRingUv_MapsAngleToHorizontal_RadiusBandToHeight()
        {
            // height01=0 → 半径带内缘 0.60（UV 半径 0.30）；height01=1 → 外缘 1.00（UV 半径 0.50）
            float u0, v0, u1, v1;
            ZoneCircleRules.RangeVolumeRingUv(0f, 0f, out u0, out v0);
            Assert.Equal(0.5f + 0.30f, u0, 5);
            Assert.Equal(0.5f, v0, 5);
            ZoneCircleRules.RangeVolumeRingUv(0f, 1f, out u1, out v1);
            Assert.Equal(0.5f + 0.50f, u1, 5);
            Assert.Equal(0.5f, v1, 5);

            // 角度→水平方向（极坐标）：90° 转到 +V，180° 转到 -U
            float u90, v90, u180, v180;
            ZoneCircleRules.RangeVolumeRingUv(90f, 0.5f, out u90, out v90);
            Assert.Equal(0.5f, u90, 5);
            Assert.Equal(0.5f + 0.40f, v90, 5);   // 半径带中点 (0.60+1.00)/2×0.5=0.40
            ZoneCircleRules.RangeVolumeRingUv(180f, 0.5f, out u180, out v180);
            Assert.Equal(0.5f - 0.40f, u180, 5);
            Assert.Equal(0.5f, v180, 5);

            // 高度超界被单源钳到 [0,1]（不越出半径带）；全部输出落在 [0,1] 贴图区间
            float uHi, vHi, uLo, vLo;
            ZoneCircleRules.RangeVolumeRingUv(-60f, 5f, out uHi, out vHi);
            ZoneCircleRules.RangeVolumeRingUv(-60f, -5f, out uLo, out vLo);
            Assert.InRange(uHi, 0f, 1f);
            Assert.InRange(vHi, 0f, 1f);
            Assert.InRange(uLo, 0f, 1f);
            Assert.InRange(vLo, 0f, 1f);
            float uMid, vMid;
            ZoneCircleRules.RangeVolumeRingUv(-60f, 1f, out uMid, out vMid);
            Assert.Equal(uMid, uHi, 5);
            Assert.Equal(vMid, vHi, 5);
        }

        // ---------------- 粒子配额 = clamp(floor(60 / max(1,n)), 1, 20) ----------------

        [Fact]
        public void PerZoneParticleCount_ClampsAtTwenty_ForZeroToThreeZones()
        {
            Assert.Equal(20, ZoneCircleRules.PerZoneParticleCount(0));   // 0 → max(1,0)=1 → 60 → 帽 20
            Assert.Equal(20, ZoneCircleRules.PerZoneParticleCount(1));
            Assert.Equal(20, ZoneCircleRules.PerZoneParticleCount(2));
            Assert.Equal(20, ZoneCircleRules.PerZoneParticleCount(3));
            Assert.Equal(20, ZoneCircleRules.PerZoneParticleCount(-5));
        }

        [Fact]
        public void PerZoneParticleCount_DividesCapByZoneCount_WithFloor()
        {
            Assert.Equal(15, ZoneCircleRules.PerZoneParticleCount(4));   // 60/4
            Assert.Equal(12, ZoneCircleRules.PerZoneParticleCount(5));   // 60/5
            Assert.Equal(10, ZoneCircleRules.PerZoneParticleCount(6));   // 60/6
            Assert.Equal(8, ZoneCircleRules.PerZoneParticleCount(7));    // floor(8.57)
            Assert.Equal(7, ZoneCircleRules.PerZoneParticleCount(8));    // floor(7.5)
            Assert.Equal(5, ZoneCircleRules.PerZoneParticleCount(11));   // floor(5.45)
            Assert.Equal(4, ZoneCircleRules.PerZoneParticleCount(15));   // floor(4.0)
            Assert.Equal(3, ZoneCircleRules.PerZoneParticleCount(16));   // floor(3.75)
            Assert.Equal(2, ZoneCircleRules.PerZoneParticleCount(30));   // floor(2.0)
            Assert.Equal(1, ZoneCircleRules.PerZoneParticleCount(59));
            Assert.Equal(1, ZoneCircleRules.PerZoneParticleCount(60));
        }

        [Fact]
        public void PerZoneParticleCount_NeverDropsBelowOne_WhenZonesExceedCap()
        {
            // n > 60：floor(60/n)=0 ⇒ 保底 1 颗（极端情形总帽允许被破，既定裁定）
            Assert.Equal(1, ZoneCircleRules.PerZoneParticleCount(61));
            Assert.Equal(1, ZoneCircleRules.PerZoneParticleCount(100));
            Assert.Equal(1, ZoneCircleRules.PerZoneParticleCount(int.MaxValue));
        }

        [Fact]
        public void PerZoneParticleCount_TotalWithinCap_ForUpToSixtyZones()
        {
            // 1..60 域时，配额总和不得超过全场帽 60（n=1..3 因每域帽 20 最大也只到 60）
            for (int n = 1; n <= 60; n++)
            {
                int per = ZoneCircleRules.PerZoneParticleCount(n);
                Assert.InRange(per, 1, 20);
                Assert.True(per * n <= 60, "n=" + n + " per=" + per + " 总配额超帽");
            }
        }

        // ---------------- 引导进度 → 缩放（单一真源 Clamp01） ----------------

        [Fact]
        public void ScaleForProgress_ClampsToUnitInterval_ReusingChannelRangeRules()
        {
            Assert.Equal(0f, ZoneCircleRules.ScaleForProgress(0f));
            Assert.Equal(0.5f, ZoneCircleRules.ScaleForProgress(0.5f));
            Assert.Equal(1f, ZoneCircleRules.ScaleForProgress(1f));
            Assert.Equal(0f, ZoneCircleRules.ScaleForProgress(-0.25f));
            Assert.Equal(1f, ZoneCircleRules.ScaleForProgress(1.75f));
            Assert.Equal(0f, ZoneCircleRules.ScaleForProgress(float.NaN));
            Assert.Equal(0f, ZoneCircleRules.ScaleForProgress(float.NegativeInfinity));
            Assert.Equal(1f, ZoneCircleRules.ScaleForProgress(float.PositiveInfinity));

            // 与单源逐位一致（不另写第二份钳制判据）
            foreach (float v in new[] { -2f, -0.1f, 0f, 0.37f, 1f, 3f, float.NaN })
            {
                Assert.Equal(ChannelRangeRules.Clamp01(v), ZoneCircleRules.ScaleForProgress(v));
            }
        }

        // ---------------- 层参数常量（design.md §6 初值） ----------------

        [Fact]
        public void ChannelRevealSegments_PinnedForRadialReveal()
        {
            // 引导径向软边揭幕：同心环 × 分段常量（规格同步 · 引导改径向软边揭幕）
            Assert.Equal(16, ZoneCircleRules.ChannelRevealRings);
            Assert.Equal(48, ZoneCircleRules.ChannelRevealSegments);
            Assert.Equal(0.22f, ZoneCircleRules.ChannelRevealSoftness);
            Assert.InRange(ZoneCircleRules.ChannelRevealRings, 4, 64);
            Assert.InRange(ZoneCircleRules.ChannelRevealSegments, 12, 96);
            Assert.Equal(0.7f, ZoneCircleRules.ChannelBadgeRevealStart);

            // 顶点 alpha(r)=clip((p-r)/soft,0,1)：软边渐变、p=1 时 r=1 仍收尾到 0（无亮白前环）
            Assert.Equal(0f, ZoneCircleRules.ChannelRevealVertexAlpha(0f, 0f));
            Assert.Equal(1f, ZoneCircleRules.ChannelRevealVertexAlpha(0.5f, 0f));
            Assert.Equal(0.5f, ZoneCircleRules.ChannelRevealVertexAlpha(0.61f, 0.5f), 4); // (0.61-0.5)/0.22=0.5
            Assert.Equal(0f, ZoneCircleRules.ChannelRevealVertexAlpha(0.5f, 0.5f));
            Assert.Equal(0f, ZoneCircleRules.ChannelRevealVertexAlpha(1f, 1f));
            Assert.Equal(0f, ZoneCircleRules.ChannelRevealVertexAlpha(0.5f, 0.8f));

            // 徽章 70% 后淡入：0→0、0.7→0、0.85→0.5、1→1
            Assert.Equal(0f, ZoneCircleRules.ChannelBadgeRevealAlpha(0f));
            Assert.Equal(0f, ZoneCircleRules.ChannelBadgeRevealAlpha(0.7f));
            Assert.Equal(0.5f, ZoneCircleRules.ChannelBadgeRevealAlpha(0.85f), 5);
            Assert.Equal(1f, ZoneCircleRules.ChannelBadgeRevealAlpha(1f));
            Assert.Equal(0f, ZoneCircleRules.ChannelBadgeRevealAlpha(-1f));
            Assert.Equal(1f, ZoneCircleRules.ChannelBadgeRevealAlpha(2f));
        }

        [Fact]
        public void LayerConstants_MatchDesignInitialValues()
        {
            Assert.Equal(10f, ZoneCircleRules.OuterSkeletonDegPerSecond);
            Assert.Equal(18f, ZoneCircleRules.InnerSkeletonDegPerSecond);
            Assert.Equal(25f, ZoneCircleRules.SunSpinPeriodSeconds);
            Assert.Equal(10f, ZoneCircleRules.MoonOrbitPeriodSeconds);
            Assert.Equal(24, ZoneCircleRules.MoonMeshSegments);
            Assert.Equal(0.08f, ZoneCircleRules.MoonShadowAlpha);
            Assert.Equal(0.5f, ZoneCircleRules.FadeOutSeconds);
            Assert.Equal(60, ZoneCircleRules.ParticleCapTotal);
            Assert.Equal(20, ZoneCircleRules.ParticlesPerZone);
            Assert.Equal(1, ZoneCircleRules.ParticleMinPerZone);

            // 外/内反向旋转：两层转速都为正，方向由渲染侧约定
            Assert.True(ZoneCircleRules.OuterSkeletonDegPerSecond > 0f);
            Assert.True(ZoneCircleRules.InnerSkeletonDegPerSecond > 0f);
            Assert.InRange(ZoneCircleRules.SunSpinPeriodSeconds, 20f, 30f);
            Assert.InRange(ZoneCircleRules.MoonOrbitPeriodSeconds, 8f, 12f);
            Assert.InRange(ZoneCircleRules.MoonMeshSegments, 12, 48);   // 实时月相网格每弧段数（Slice 12 换代 16 帧贴图）
        }

        [Fact]
        public void BoundaryRingDegPerSecond_IsPositiveWithinSanerange()
        {
            // 外圈魂环环带自转速度（符号在渲染侧取负；与骨架外层正向相反）
            Assert.Equal(10f, ZoneCircleRules.BoundaryRingDegPerSecond);
            Assert.InRange(ZoneCircleRules.BoundaryRingDegPerSecond, 1f, 60f);
        }

        // ---------------- 外圈魂环年份色（D14 + Q6） ----------------

        [Fact]
        public void TryOuterRingColor_NonPositiveYear_ReturnsFalseAndNoColorSignal()
        {
            Assert.False(ZoneCircleRules.TryOuterRingColor(0, out float r0, out float g0, out float b0));
            Assert.Equal(0f, r0);
            Assert.Equal(0f, g0);
            Assert.Equal(0f, b0);

            Assert.False(ZoneCircleRules.TryOuterRingColor(-100, out float r1, out float g1, out float b1));
            Assert.Equal(0f, r1);
            Assert.Equal(0f, g1);
            Assert.Equal(0f, b1);
        }

        [Fact]
        public void TryOuterRingColor_OtherFiveTiers_EqualRingBodyRgbVerbatim()
        {
            // 十年 / 百年 / 千年 / 十万年 / 百万年：逐位等于 MonsterYearColorRules.RingBodyRgb（不另存色表）
            int[] years = { 10, 100, 1000, 100000, 1000000 };
            foreach (int year in years)
            {
                MonsterYearColorRules.RingBodyRgb(year, out float er, out float eg, out float eb);
                Assert.True(ZoneCircleRules.TryOuterRingColor(year, out float r, out float g, out float b));
                Assert.Equal(er, r);
                Assert.Equal(eg, g);
                Assert.Equal(eb, b);
            }
        }

        [Fact]
        public void TryOuterRingColor_FortuneTier_AppliesBrightnessFloorOnly()
        {
            MonsterYearColorRules.RingBodyRgb(50000, out float rawR, out float rawG, out float rawB);
            // 自证：本体色确实暗于下限（否则本测无意义）
            Assert.True(rawR < ZoneCircleRules.FortuneOuterFloorR);
            Assert.True(rawG < ZoneCircleRules.FortuneOuterFloorG);
            Assert.True(rawB < ZoneCircleRules.FortuneOuterFloorB);

            // 万年档边界两端（10000 与 99999）都走提亮下限
            foreach (int year in new[] { 10000, 50000, 99999 })
            {
                Assert.Equal(3, MonsterScalingRules.RingTierIndex(year));
                Assert.True(ZoneCircleRules.TryOuterRingColor(year, out float r, out float g, out float b));
                Assert.Equal(ZoneCircleRules.FortuneOuterFloorR, r);
                Assert.Equal(ZoneCircleRules.FortuneOuterFloorG, g);
                Assert.Equal(ZoneCircleRules.FortuneOuterFloorB, b);
                // 逐通道取 max(本体色, 下限)
                Assert.Equal(System.Math.Max(rawR, ZoneCircleRules.FortuneOuterFloorR), r);
                Assert.Equal(System.Math.Max(rawG, ZoneCircleRules.FortuneOuterFloorG), g);
                Assert.Equal(System.Math.Max(rawB, ZoneCircleRules.FortuneOuterFloorB), b);
            }

            // 下限确实是「提亮」暗紫灰（三通道均高于墨黑本体，且低于 1）
            Assert.InRange(ZoneCircleRules.FortuneOuterFloorR, 0f, 1f);
            Assert.InRange(ZoneCircleRules.FortuneOuterFloorG, 0f, 1f);
            Assert.InRange(ZoneCircleRules.FortuneOuterFloorB, 0f, 1f);
            Assert.True(ZoneCircleRules.FortuneOuterFloorR > rawR);
        }
    }
}
