using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 §A3 / 总则 4-c「碰撞体恒为玩家本体尺度」的离线单测：
    /// 「反除成多少 / 逃生再缩多少 / 世界尺寸对不对」的唯一真源 = <see cref="TrueBodyColliderRules"/>（零 Unity 依赖）。
    /// 宿主 src/TrueBodyCollider.cs 只做读写与计时，接线由 TrueBodyT2WiringLockTests 的源码锁覆盖。
    ///
    /// 原版基准值取自 **Player.prefab 实读**（UnityPy 解 SoftRef bundle c4210710 的 CapsuleCollider，
    /// 2026-12-07 T2 recon）：height 1.85 / radius 0.49 / center (0, 0.925, 0) / direction 1(Y) / isTrigger false。
    /// </summary>
    public sealed class TrueBodyColliderRulesTests
    {
        /// <summary>原版玩家 prefab 的胶囊本体值（世界口径 = 局部口径，根 localScale 为 1）。</summary>
        internal static readonly TrueBodyCapsule Vanilla = new TrueBodyCapsule(1.85f, 0.49f, 0f, 0.925f, 0f, TrueBodyCapsule.AxisY);

        /// <summary>真身视觉倍率（兽/Boss）。</summary>
        private const float TrueBodyScale = 1.3f;

        /// <summary>Boss 附体（1.42）× 真身（1.3）= 1.846，本模组可达到的最大根缩放。</summary>
        private const float BossStackedScale = 1.846f;

        private static void Near(float expected, float actual, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= 1e-4f,
                what + " 期望 " + expected.ToString("0.######") + "，实际 " + actual.ToString("0.######"));
        }

        // ============================================================================================
        // 反除：世界尺寸 == 本体尺寸
        // ============================================================================================

        [Fact]
        public void ReverseDivide_TrueBodyScale_ReturnsLocalsThatRestoreOriginalWorldSize()
        {
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);

            // ×1.3 的根缩放 ⇒ 局部值 = 本体值 / 1.3（height 1.4231 / radius 0.3769 / center 0.7115）
            Near(1.85f / TrueBodyScale, local.Height, "height");
            Near(0.49f / TrueBodyScale, local.Radius, "radius");
            Near(0.925f / TrueBodyScale, local.CenterY, "center.y");
            Near(0f, local.CenterX, "center.x");
            Near(0f, local.CenterZ, "center.z");

            // 命门：乘回真实缩放后必须**精确等于原版世界尺寸**（这就是「过得了 2m 门洞」的全部依据）
            Assert.True(TrueBodyColliderRules.WorldSizeMatches(local, TrueBodyScale, TrueBodyScale, TrueBodyScale, Vanilla),
                "反除后的世界尺寸必须等于本体世界尺寸");
        }

        [Fact]
        public void ReverseDivide_BossFormStackedScale_StillRestoresOriginalWorldSize()
        {
            // 附体（Boss 1.42）× 真身（1.3）叠加：真身期虽禁切附体，但开身前已在附体中 ⇒ 总倍率 1.846
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, BossStackedScale, BossStackedScale, BossStackedScale);

            Near(1.85f / BossStackedScale, local.Height, "height");
            Assert.True(TrueBodyColliderRules.WorldSizeMatches(local, BossStackedScale, BossStackedScale, BossStackedScale, Vanilla),
                "1.846 倍根缩放下世界尺寸仍必须等于本体（否则 3.4m 胶囊过不了门）");
        }

        [Fact]
        public void ReverseDivide_KeepsCapsuleBottomAtFeet()
        {
            // 原版 center.y == height/2 ⇒ 胶囊底面正好在脚底（y=0）。反除后必须保持这个比例，
            // 否则玩家会「悬空 10cm」或「陷地 10cm」（掉血/卡地形）。
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            float worldBottom = local.CenterY * TrueBodyScale - local.Height * TrueBodyScale * 0.5f;
            Near(0f, worldBottom, "世界坐标下的胶囊底面 y");
        }

        [Fact]
        public void ReverseDivide_NonUniformScale_DividesPerAxisUsingDirectionRules()
        {
            // direction=Y：height 随 Y 轴、radius 随 max(X,Z)、center 逐轴各除
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, 2f, 1.3f, 0.5f);
            Near(1.85f / 1.3f, local.Height, "height 只跟 direction 轴（Y）");
            Near(0.49f / 2f, local.Radius, "radius 跟两个横轴的较大者（max(2,0.5)=2）");
            Near(0.925f / 1.3f, local.CenterY, "center.y 按 Y 轴除");
            Assert.True(TrueBodyColliderRules.WorldSizeMatches(local, 2f, 1.3f, 0.5f, Vanilla),
                "非均匀缩放也必须精确还原世界尺寸");
        }

        [Fact]
        public void ReverseDivide_DirectionX_UsesXForHeightAndMaxOfYZForRadius()
        {
            var along = new TrueBodyCapsule(1.85f, 0.49f, 0f, 0.925f, 0f, TrueBodyCapsule.AxisX);
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(along, 1.3f, 2f, 0.5f);
            Near(1.85f / 1.3f, local.Height, "direction=X 时 height 跟 X");
            Near(0.49f / 2f, local.Radius, "direction=X 时 radius 跟 max(Y,Z)");
            Assert.True(TrueBodyColliderRules.WorldSizeMatches(local, 1.3f, 2f, 0.5f, along), "世界尺寸对账");
        }

        [Fact]
        public void ReverseDivide_DirectionZ_UsesZForHeightAndMaxOfXYForRadius()
        {
            var along = new TrueBodyCapsule(1.85f, 0.49f, 0f, 0.925f, 0f, TrueBodyCapsule.AxisZ);
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(along, 2f, 0.5f, 1.3f);
            Near(1.85f / 1.3f, local.Height, "direction=Z 时 height 跟 Z");
            Near(0.49f / 2f, local.Radius, "direction=Z 时 radius 跟 max(X,Y)");
            Assert.True(TrueBodyColliderRules.WorldSizeMatches(local, 2f, 0.5f, 1.3f, along), "世界尺寸对账");
        }

        [Fact]
        public void ReverseDivide_NegativeScale_UsesMagnitude()
        {
            // 负缩放在 Unity 里等价于镜像，尺寸按 |s| 伸缩 ⇒ 反除结果必须与正缩放逐字段一致
            TrueBodyCapsule positive = TrueBodyColliderRules.ReverseDivide(Vanilla, 1.3f, 1.3f, 1.3f);
            TrueBodyCapsule negative = TrueBodyColliderRules.ReverseDivide(Vanilla, -1.3f, -1.3f, -1.3f);
            Near(positive.Height, negative.Height, "height");
            Near(positive.Radius, negative.Radius, "radius");
            Near(positive.CenterY, negative.CenterY, "center.y");
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(float.Epsilon)]
        [InlineData(0.0001f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void ReverseDivide_DirtyScale_ReturnsOriginalUnchanged(float dirty)
        {
            // 脏缩放绝不许造出一个巨大胶囊（那会让玩家直接卡死在门里）；宁可不反除
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, dirty, dirty, dirty);
            Near(Vanilla.Height, local.Height, "height 应原样返回");
            Near(Vanilla.Radius, local.Radius, "radius 应原样返回");
            Near(Vanilla.CenterY, local.CenterY, "center.y 应原样返回");
        }

        [Fact]
        public void ReverseDivide_UnusableOriginal_ReturnsOriginalUnchanged()
        {
            var broken = new TrueBodyCapsule(0f, 0f, 0f, 0f, 0f, TrueBodyCapsule.AxisY);
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(broken, 1.3f, 1.3f, 1.3f);
            Assert.Equal(broken.Height, local.Height);
            Assert.Equal(broken.Radius, local.Radius);
        }

        [Fact]
        public void ReverseDivide_ClampsRadiusToPhysXMinimum_DocumentsWorldInflation()
        {
            // 极端缩放（均匀 1000×）：0.49/1000 = 0.00049 低于 PhysX 可接受的局部半径 ⇒ 只能钳到下限。
            // 钳位会让**世界**尺寸偏大（0.02×1000 = 20m）——这是 Unity「不接受更小局部半径」造成的、
            // 无法绕过的膨胀；但它仍只有「放弃反除」（0.49×1000 = 490m）的 1/24.5。
            // R1-4 收口的是「比不反除更糟」那一类（见 LocalDegenerateShape 用例），不是这种。
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, 1000f, 1000f, 1000f);
            Assert.Equal(TrueBodyCapsule.MinUsableRadius, local.Radius, 5);
            Assert.Equal(TrueBodyCapsule.MinUsableRadius * 2f, local.Height, 5);
            Assert.True(local.Radius * 1000f < Vanilla.Radius * 1000f, "钳位后的世界半径仍远小于「放弃反除」的 490m");
        }

        [Fact]
        public void ReverseDivide_LocalDegenerateShape_AbandonsReverseDivide()
        {
            // 原值本身就矮于直径（别的 mod 改过 prefab，0.3 高 / 0.49 半径）：精确反除会让局部半高为负，
            // PhysX 把形状退化成半径 = radius 的球，世界包围盒变成 (r*sx, r*sy, r*sz) ⇒ 可能远高于本体。
            // 这种位形无解 ⇒ 放弃反除、原样返回（= A3 未生效），绝不靠「把总高抬到直径」制造更大的胶囊。
            var squat = new TrueBodyCapsule(0.3f, 0.49f, 0f, 0.15f, 0f, TrueBodyCapsule.AxisY);
            float[] scales = { 1f, TrueBodyScale, BossStackedScale };
            for (int i = 0; i < scales.Length; i++)
            {
                float s = scales[i];
                TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(squat, s, s, s);
                Assert.Equal(squat.Height, local.Height, 5);
                Assert.Equal(squat.Radius, local.Radius, 5);
                Assert.Equal(squat.CenterY, local.CenterY, 5);
            }
        }

        [Fact]
        public void ReverseDivide_ExtremeNonUniformScale_NeverBuildsWorldCapsuleBiggerThanUnreversed()
        {
            // R1-4 回归锁：lossy=(0.1,1.3,0.1) 下 radius 轴 0.1、height 轴 1.3，旧口径把总高抬到 2*radius = 9.8，
            // 世界高 = 9.8×1.3 = 12.74m（远大于本体的 1.85m）。新口径：这种位形放弃反除，返回原值，
            // 世界高 = 1.85×1.3 = 2.405m（与「A3 不生效」逐字节一致）。
            TrueBodyCapsule local = TrueBodyColliderRules.ReverseDivide(Vanilla, 0.1f, 1.3f, 0.1f);
            Assert.Equal(Vanilla.Height, local.Height, 5);
            Assert.Equal(Vanilla.Radius, local.Radius, 5);
            Assert.True(local.Height * 1.3f < 3f, "旧口径下这里是 12.74m（实测），新口径必须回到 2.405m");
        }

        // ============================================================================================
        // 回弹探针几何（R1-3：探针必须是目标胶囊的子集，否则假阳性会把回弹永久卡死）
        // ============================================================================================

        [Fact]
        public void TryWorldProbe_VanillaReversed_ReturnsInscribedSubsetProbe()
        {
            TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            float radius, half, centerUp;
            Assert.True(TrueBodyColliderRules.TryWorldProbe(reversed, TrueBodyScale, TrueBodyScale, TrueBodyScale, out radius, out half, out centerUp));

            // 世界半径 = 本体 0.49 × 0.9 = 0.441；中心升量 = 抬底/2 = 0.06；半段 = 0.925 − 0.441 − 0.06 = 0.424
            Near(Vanilla.Radius * TrueBodyColliderRules.ProbeRadiusFactor, radius, "探针世界半径");
            Near(TrueBodyColliderRules.ProbeFootClearanceMeters * 0.5f, centerUp, "探针中心升量");
            Near(Vanilla.Height * 0.5f - radius - centerUp, half, "探针半段");
        }

        [Fact]
        public void TryWorldProbe_StaysInsideTargetCapsule()
        {
            // 子集铁律：探针最低点比目标底面高、最高点不超目标顶端（否则「站在地上/顶着天花板」会误报）
            float[] scales = { TrueBodyScale, BossStackedScale };
            for (int i = 0; i < scales.Length; i++)
            {
                float s = scales[i];
                TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, s, s, s);
                float radius, half, centerUp;
                Assert.True(TrueBodyColliderRules.TryWorldProbe(reversed, s, s, s, out radius, out half, out centerUp));

                float bottom = Vanilla.CenterY + centerUp - half - radius;
                float top = Vanilla.CenterY + centerUp + half + radius;
                Assert.True(bottom >= TrueBodyColliderRules.ProbeFootClearanceMeters - 1e-4f,
                    "探针底面必须抬离脚底（缩放 " + s + "，实际 " + bottom + "）");
                Assert.True(top <= Vanilla.CenterY + Vanilla.Height * 0.5f + 1e-4f,
                    "探针顶端不得超出目标胶囊（缩放 " + s + "，实际 " + top + "）");
                Assert.True(radius < Vanilla.Radius, "探针半径必须小于目标世界半径");
            }
        }

        [Fact]
        public void TryWorldProbe_ThinCapsule_DoesNotPushProbeOutOfTarget()
        {
            // 薄胶囊（本体高 0.3）：抬底量必须按目标高度收，不许把探针整体抬出目标
            var thin = new TrueBodyCapsule(0.3f, 0.05f, 0f, 0.15f, 0f, TrueBodyCapsule.AxisY);
            float radius, half, centerUp;
            Assert.True(TrueBodyColliderRules.TryWorldProbe(thin, 1f, 1f, 1f, out radius, out half, out centerUp));
            float top = thin.CenterY + centerUp + half + radius;
            Assert.True(top <= thin.CenterY + thin.Height * 0.5f + 1e-4f, "薄胶囊的探针顶端仍不得超出目标");
        }

        [Fact]
        public void TryWorldProbe_UnusableCapsule_ReturnsFalse()
        {
            var broken = new TrueBodyCapsule(0f, 0f, 0f, 0f, 0f, TrueBodyCapsule.AxisY);
            float radius, half, centerUp;
            Assert.False(TrueBodyColliderRules.TryWorldProbe(broken, 1.3f, 1.3f, 1.3f, out radius, out half, out centerUp));
            Assert.Equal(0f, radius);
        }

        // ============================================================================================
        // 卡住逃生：再缩一档
        // ============================================================================================

        [Fact]
        public void ShrinkForEscape_ScalesHeightRadiusAndCenterTogether()
        {
            TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            TrueBodyCapsule shrunk = TrueBodyColliderRules.ShrinkForEscape(reversed, TrueBodyColliderRules.EscapeShrinkFactor);

            Near(reversed.Height * TrueBodyColliderRules.EscapeShrinkFactor, shrunk.Height, "height");
            Near(reversed.Radius * TrueBodyColliderRules.EscapeShrinkFactor, shrunk.Radius, "radius");
            Near(reversed.CenterY * TrueBodyColliderRules.EscapeShrinkFactor, shrunk.CenterY, "center.y");
        }

        [Fact]
        public void ShrinkForEscape_KeepsBottomAtFeet()
        {
            TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            TrueBodyCapsule shrunk = TrueBodyColliderRules.ShrinkForEscape(reversed, TrueBodyColliderRules.EscapeShrinkFactor);
            float worldBottom = shrunk.CenterY * TrueBodyScale - shrunk.Height * TrueBodyScale * 0.5f;
            Near(0f, worldBottom, "逃生缩小后底面仍须贴脚底（不许悬空/陷地）");
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-0.5f)]
        [InlineData(1f)]
        [InlineData(2f)]
        [InlineData(float.NaN)]
        public void ShrinkForEscape_RejectsNonShrinkingFactor(float factor)
        {
            TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            TrueBodyCapsule shrunk = TrueBodyColliderRules.ShrinkForEscape(reversed, factor);
            Near(reversed.Height, shrunk.Height, "非法 factor 应原样返回");
            Near(reversed.Radius, shrunk.Radius, "非法 factor 应原样返回");
        }

        // ============================================================================================
        // 重记合理性校验（R1-2 第二道闸：拒绝把「被缩小的读数」当原值记下来）
        // ============================================================================================

        [Fact]
        public void IsPlausibleOriginal_AcceptsUnchangedReading()
        {
            Assert.True(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, Vanilla, 1f, 1f, 1f));
        }

        [Fact]
        public void IsPlausibleOriginal_RejectsShrunkReadingButAcceptsReversedReading()
        {
            // 逃生缩小后的可见读数（×0.55）：一旦记成原值 ⇒ 永久缩水，必须拒
            TrueBodyCapsule shrunk = TrueBodyColliderRules.ShrinkForEscape(Vanilla, TrueBodyColliderRules.EscapeShrinkFactor);
            Assert.False(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, shrunk, 1f, 1f, 1f));

            // 反除态读数（局部 0.709）乘回缩放后 == 本体 ⇒ 属于合理读数，不得误杀（否则重记永远失败）
            TrueBodyCapsule reversed = TrueBodyColliderRules.ReverseDivide(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale);
            Assert.True(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, reversed, TrueBodyScale, TrueBodyScale, TrueBodyScale));
        }

        [Fact]
        public void IsPlausibleOriginal_AllowsLargerReading()
        {
            // 只设防「变小」：变大最多多算一点，不会造成不可逆损失
            var bigger = new TrueBodyCapsule(2.2f, 0.6f, 0f, 1.1f, 0f, TrueBodyCapsule.AxisY);
            Assert.True(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, bigger, 1f, 1f, 1f));
        }

        [Fact]
        public void IsPlausibleOriginal_ToleratesTinyDriftOnly()
        {
            var slightly = new TrueBodyCapsule(
                Vanilla.Height * 0.995f, Vanilla.Radius * 0.995f, 0f, Vanilla.CenterY * 0.995f, 0f, TrueBodyCapsule.AxisY);
            Assert.True(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, slightly, 1f, 1f, 1f), "0.5% 浮点漂移不该被拦");

            var wayOff = new TrueBodyCapsule(
                Vanilla.Height * 0.97f, Vanilla.Radius, 0f, Vanilla.CenterY, 0f, TrueBodyCapsule.AxisY);
            Assert.False(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, wayOff, 1f, 1f, 1f), "低于 98% 视为缩水读数");
        }

        [Fact]
        public void IsPlausibleOriginal_NoBaselineOrUnusableCandidate()
        {
            var broken = new TrueBodyCapsule(0f, 0f, 0f, 0f, 0f, TrueBodyCapsule.AxisY);
            Assert.True(TrueBodyColliderRules.IsPlausibleOriginal(broken, Vanilla, 1f, 1f, 1f), "没有可信基准 ⇒ 不拦（否则永久拒继记账）");
            Assert.False(TrueBodyColliderRules.IsPlausibleOriginal(Vanilla, broken, 1f, 1f, 1f), "读数本身不可用 ⇒ 拒");
        }

        // ============================================================================================
        // 结构体守卫
        // ============================================================================================

        [Fact]
        public void Capsule_ClampsDirectionAndReportsUsability()
        {
            Assert.Equal(TrueBodyCapsule.AxisX, new TrueBodyCapsule(1f, 0.5f, 0f, 0.5f, 0f, -3).Direction);
            Assert.Equal(TrueBodyCapsule.AxisZ, new TrueBodyCapsule(1f, 0.5f, 0f, 0.5f, 0f, 9).Direction);
            Assert.True(Vanilla.IsUsable);
            Assert.False(new TrueBodyCapsule(0f, 0.5f, 0f, 0.5f, 0f, 1).IsUsable, "height=0 不可用");
            Assert.False(new TrueBodyCapsule(1f, float.NaN, 0f, 0.5f, 0f, 1).IsUsable, "radius=NaN 不可用");
            Assert.False(new TrueBodyCapsule(1f, 0.5f, float.PositiveInfinity, 0.5f, 0f, 1).IsUsable, "center 非有限不可用");
        }

        [Fact]
        public void WorldSizeMatches_DetectsUnreversedValues()
        {
            // 忘记反除（局部值直接等于本体值）⇒ 世界尺寸会是 1.3 倍，对账必须报 false
            Assert.False(TrueBodyColliderRules.WorldSizeMatches(Vanilla, TrueBodyScale, TrueBodyScale, TrueBodyScale, Vanilla),
                "未反除的胶囊世界尺寸不等于本体，必须被识别出来");
        }
    }
}
