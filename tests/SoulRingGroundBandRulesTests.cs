using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 身周魂环常驻态径向带宽预算（设计稿 .scratch/ring-ground-visual/design.md §2.2/§2.3/§6.2）：
    // 把「先算后写」的三条硬预算 + 带宽目标钉进 CI —— 以后谁改桶宽/带宽表，越界立刻红，不靠端内肉眼看。
    // 全部 9 环（i=0..8，R=0.45m+i·0.10m）全遍历；数值取自 SoulRingGroundBandRules 单一真源，不在测试里抄第二份表。
    public sealed class SoulRingGroundBandRulesTests
    {
        // 8.8cm 方案实测九环表（精修 2 拍板；由真源算出，仅供人读对照）：
        //   i=0 桶0 R=0.45 w=0.08800 W=88.0mm 外缘=0.4940m 缝=18.8mm
        //   i=1 桶1 R=0.55 w=0.06092 W=74.5mm 外缘=0.5872m 缝=18.8mm
        //   i=2 桶1 R=0.65 w=0.06092 W=88.0mm 外缘=0.6940m 缝=21.3mm
        //   i=3 桶2 R=0.75 w=0.04168 W=69.5mm 外缘=0.7847m 缝=25.9mm
        //   i=4 桶2 R=0.85 w=0.04168 W=78.7mm 外缘=0.8894m 缝=16.6mm ← 最小缝（带:缝 ≈5.3:1）
        //   i=5 桶2 R=0.95 w=0.04168 W=88.0mm 外缘=0.9940m 缝=22.8mm
        //   i=6 桶3 R=1.05 w=0.02850 W=66.5mm 外缘=1.0833m 缝=30.3mm
        //   i=7 桶3 R=1.15 w=0.02850 W=72.8mm 外缘=1.1864m 缝=24.0mm
        //   i=8 桶3 R=1.25 w=0.02850 W=79.2mm 外缘=1.2896m —（余量 0.4mm，桶 3 被预算②钳住）
        private const float Tol = SoulRingGroundBandRules.ToleranceMeters;

        // 断言 1/6：世界带宽不得越界（≤ 0.088m 含容差），且不得退化成细到看不见的线（≥ 0.065m）。
        // 同时锁住「桶 0/1/2 的最大环恰好打满 0.088m 目标带宽」——这是桶宽反算公式 w = W·0.90/(2·R_max) 的定义式，
        // 谁把桶宽写成经验值、桶分界挪位、或把带心 0.90 改掉，这条立刻红。
        // 桶 3 例外（8.8cm 起）：它被「世界外缘 ≤1.29m」钳住，只打到 79.2mm —— 下面单独断言 + 反证钳位必要性。
        [Fact]
        public void PersistentWorldBandWidth_AllNineRings_StaysWithinBudgetAndHitsTarget()
        {
            Assert.Equal(9, SoulRingGroundBandRules.RingCount);
            // 桶分界真源（i<=0 / i<=2 / i<=5 / i>=6）在本仓是硬约定；每桶最大环与半径一律取自 Core，
            // 测试里不得再手写一份桶宽/半径表（D3：BucketMaxRadius 曾经是硬编码第二份半径表的死代码，现已改为派生）
            int[] expectedBucket = { 0, 1, 1, 2, 2, 2, 3, 3, 3 };

            for (int i = 0; i < SoulRingGroundBandRules.RingCount; i++)
            {
                int bucket = SoulRingGroundBandRules.BucketOf(i);
                Assert.Equal(expectedBucket[i], bucket);

                float w = SoulRingGroundBandRules.HalfWidthOf(bucket);
                float radius = SoulRingGroundBandRules.PersistentRadius(i);
                Assert.InRange(radius, SoulRingOrbitTimeline.PersistentRadiusBaseMeters + i * SoulRingOrbitTimeline.PersistentRadiusStepMeters - Tol,
                    SoulRingOrbitTimeline.PersistentRadiusBaseMeters + i * SoulRingOrbitTimeline.PersistentRadiusStepMeters + Tol);

                float width = SoulRingGroundBandRules.WorldBandWidth(w, radius);
                // 预算①'：带宽区间 [0.065, 0.088]（8.8cm 方案的硬顶，也是目标值本身）
                Assert.InRange(width, 0.065f, 0.088f + Tol);
                Assert.True(width <= SoulRingGroundBandRules.MaxWorldBandWidthMeters + Tol,
                    $"环序 {i} 世界带宽 {width:F6}m 超过硬顶 {SoulRingGroundBandRules.MaxWorldBandWidthMeters:F3}m");

                // 桶内最大环序/半径都走 Core 单一真源（BucketMaxRingIndex → PersistentRadius），
                // 这里用时间轴常量反向复算一遍，确认半径表没有第二份手工副本复活
                int bucketMaxRingIndex = SoulRingGroundBandRules.BucketMaxRingIndex(bucket);
                float bucketMaxRadius = SoulRingOrbitTimeline.PersistentRadiusBaseMeters
                    + bucketMaxRingIndex * SoulRingOrbitTimeline.PersistentRadiusStepMeters;
                Assert.InRange(SoulRingGroundBandRules.BucketMaxRadius(bucket), bucketMaxRadius - Tol, bucketMaxRadius + Tol);

                // 桶 0/1/2 的最大环必须恰好打满目标带宽（反算公式 w = W·0.90/(2·R_max) 的定义式）
                if (bucketMaxRingIndex == i && bucket < SoulRingGroundBandRules.BucketCount - 1)
                {
                    Assert.InRange(radius, bucketMaxRadius - Tol, bucketMaxRadius + Tol);
                    Assert.InRange(width, SoulRingGroundBandRules.TargetWorldBandWidthMeters - Tol,
                        SoulRingGroundBandRules.TargetWorldBandWidthMeters + Tol);
                }
            }

            // 桶 3 的最大环 i=8 只打到 79.2mm（被预算②钳住），与目标 0.088 差 8.8mm —— 显式锁住这个偏差
            float bucket3MaxWidth = SoulRingGroundBandRules.WorldBandWidth(
                SoulRingGroundBandRules.HalfWidthOf(3), SoulRingGroundBandRules.BucketMaxRadius(3));
            Assert.InRange(bucket3MaxWidth, 0.0791f - Tol, 0.0791f + Tol);
            // 反证钳位必要性：若桶 3 也按目标反算（w=0.03168），世界外缘会越 1.29m 预算
            float unclampedW = SoulRingGroundBandRules.TargetWorldBandWidthMeters * SoulRingGroundBandRules.BandCenterNorm
                / (2f * SoulRingGroundBandRules.BucketMaxRadius(3));
            Assert.InRange(unclampedW, 0.03168f - 1e-4f, 0.03168f + 1e-4f);
            Assert.True(SoulRingGroundBandRules.WorldOuterEdge(unclampedW, SoulRingGroundBandRules.BucketMaxRadius(3))
                > SoulRingGroundBandRules.WorldOuterRadiusBudgetMeters,
                "桶 3 若不钳位应当越世界外缘预算（本断言保证 0.02850 是钳出来的、不是随手写的）");

            // 桶内最大环序硬约定（i=0/2/5/8）：桶 3 的瓶颈环 i=8 → R=1.25m（设计稿 §2.2）
            Assert.Equal(0, SoulRingGroundBandRules.BucketMaxRingIndex(0));
            Assert.Equal(2, SoulRingGroundBandRules.BucketMaxRingIndex(1));
            Assert.Equal(5, SoulRingGroundBandRules.BucketMaxRingIndex(2));
            Assert.Equal(8, SoulRingGroundBandRules.BucketMaxRingIndex(3));
            Assert.InRange(SoulRingGroundBandRules.BucketMaxRadius(3), 1.25f - Tol, 1.25f + Tol);
        }

        // 断言 2/6：贴图外缘 0.90 + w 必须 < 0.995（1024² 贴图可见上限），且逐桶换算的 texel 密度不得低到被 mip 抹平。
        // texel 侧同时锁住「层厚按 texel 定义再换算 nu」这条纪律：8.8cm 下桶 0 每 nu = 45.06 texel、桶 3 = 14.59 texel，
        // 2.2 texel 的主环柔化在桶 0 是 0.0488 nu、在桶 3 是 0.1508 nu（旧 k = w(桶0)/w(桶) 线性近似已被精确换算取代）。
        [Fact]
        public void TextureOuterEdge_AllNineRings_StaysInsideTextureAndTexelDensityIsUsable()
        {
            for (int i = 0; i < SoulRingGroundBandRules.RingCount; i++)
            {
                float w = SoulRingGroundBandRules.HalfWidthOf(SoulRingGroundBandRules.BucketOf(i));
                float edge = SoulRingGroundBandRules.TextureOuterEdge(w);
                Assert.InRange(edge, SoulRingGroundBandRules.BandCenterNorm + Tol, SoulRingGroundBandRules.TextureOuterLimitNorm - Tol);
                Assert.True(edge < SoulRingGroundBandRules.TextureOuterLimitNorm,
                    $"环序 {i} 贴图外缘 {edge:F5} 越过 {SoulRingGroundBandRules.TextureOuterLimitNorm:F3} 上限");
            }

            // 带心红线（0.90）：带宽只准在 w 上动，带心一动半径映射与盘面缩放全歪
            Assert.Equal(SoulRingGroundBandRules.BandCenterNorm, 0.90f);

            // texel 密度（8.8cm）：桶 0 = 45.06 texel/nu、桶 3 = 14.59 texel/nu（设计稿 §2.4）
            Assert.InRange(SoulRingGroundBandRules.TexelsPerNu(0), 45.06f - 0.01f, 45.06f + 0.01f);
            Assert.InRange(SoulRingGroundBandRules.TexelsPerNu(1), 31.19f - 0.01f, 31.19f + 0.01f);
            Assert.InRange(SoulRingGroundBandRules.TexelsPerNu(2), 21.34f - 0.01f, 21.34f + 0.01f);
            Assert.InRange(SoulRingGroundBandRules.TexelsPerNu(3), 14.59f - 0.01f, 14.59f + 0.01f);

            // 2.0 texel 厚度换算：桶 0 ≈ 0.0444 nu、桶 3 ≈ 0.1371 nu（桶 3 的 nu 单位更「贵」）
            Assert.InRange(SoulRingGroundBandRules.TexelThicknessToNu(2f, 0), 0.0444f - 0.001f, 0.0444f + 0.001f);
            Assert.InRange(SoulRingGroundBandRules.TexelThicknessToNu(2f, 3), 0.1371f - 0.001f, 0.1371f + 0.001f);

            // 越界桶语义（D4：显式定义并真测，替掉原来 Assert(2f, 99) > 0 的恒真空断言）：
            // 语义 = 钳回最近合法桶（bucket<0 → 桶 0、bucket>=4 → 桶 3），既不返回 0 宽度也不抛异常实现。
            Assert.Equal(SoulRingGroundBandRules.HalfWidthOf(0), SoulRingGroundBandRules.HalfWidthOf(-1));
            Assert.Equal(SoulRingGroundBandRules.HalfWidthOf(0), SoulRingGroundBandRules.HalfWidthOf(int.MinValue));
            Assert.Equal(SoulRingGroundBandRules.HalfWidthOf(SoulRingGroundBandRules.BucketCount - 1), SoulRingGroundBandRules.HalfWidthOf(99));
            Assert.Equal(SoulRingGroundBandRules.HalfWidthOf(SoulRingGroundBandRules.BucketCount - 1), SoulRingGroundBandRules.HalfWidthOf(int.MaxValue));
            Assert.Equal(SoulRingGroundBandRules.TexelThicknessToNu(2f, 3), SoulRingGroundBandRules.TexelThicknessToNu(2f, 99));
            // 越界桶钳到 0.08800 / 0.02850（8.8cm 值），不是 7.5cm 时代的旧值
            Assert.InRange(SoulRingGroundBandRules.HalfWidthOf(0), 0.088f - 1e-6f, 0.088f + 1e-6f);
            Assert.InRange(SoulRingGroundBandRules.HalfWidthOf(99), 0.0285f - 1e-6f, 0.0285f + 1e-6f);
            Assert.Equal(SoulRingGroundBandRules.BucketMaxRadius(SoulRingGroundBandRules.BucketCount - 1), SoulRingGroundBandRules.BucketMaxRadius(99));
            // 非正厚度显式返回 0（TexelThicknessToNu 唯一可达的守卫分支）：负厚度不得反相出负笔画
            Assert.Equal(0f, SoulRingGroundBandRules.TexelThicknessToNu(0f, 3));
            Assert.Equal(0f, SoulRingGroundBandRules.TexelThicknessToNu(-2f, 0));
        }

        // 断言 3/6（D1 量纲护栏 · 精修 4 版）：所有「按 texel 定义的径向尺寸」都必须换算回各自坐标系。
        // 精修 1 的台阶是 texel → nu → 带内局部 m（÷0.44）；精修 2/3/4 换成 texel → nu → 归一化形状空间（÷径向半长），
        // 精修 4 的星芒就在 u=(nu−中心)/径向半长、v=角差/半角 的空间里做硬边 SDF —— 台阶没变，事故类型没变：
        // 漏除一次，1 texel 的 AA 会被当成 1/(半长×每 nu texel) 的裸值，实际边宽被缩成 1×0.60 = 0.6 texel（星芒）/
        // 1×0.80 = 0.8 texel（大锚）—— 远看就是「硬像素锯齿」，而 Core 其它断言全绿也发现不了。
        // 另锁角向 texel 换算：1° = 8.0425 texel（与桶无关）—— 星芒长针/点列的「按 texel 定宽」全靠它。
        [Fact]
        public void BandEdgeSoftness_TexelToNormalized_RoundTripsInTexels()
        {
            // 密度契约（精修 4：32 锐星芒 + 8 大锚两档节奏；精修 3 是 24 圆节点 + 8 三瓣花簇）
            // 口径不是「越少越好」，而是「32 颗密排 + 每第 4 颗一个更大更亮的大锚」。
            Assert.Equal(32, SoulRingGroundBandRules.StarCount);
            Assert.Equal(8, SoulRingGroundBandRules.AnchorCount);
            // 角向节距的唯一定义式：360/32 = 11.25°；45° = 4×11.25°（大锚正落在每第 4 颗星上，不是半格错位）
            Assert.InRange(SoulRingGroundBandRules.StarPitchDegrees, 360f / SoulRingGroundBandRules.StarCount - 1e-3f,
                360f / SoulRingGroundBandRules.StarCount + 1e-3f);
            Assert.InRange(SoulRingGroundBandRules.StarHalfPitchDegrees,
                SoulRingGroundBandRules.StarPitchDegrees * 0.5f - 1e-3f,
                SoulRingGroundBandRules.StarPitchDegrees * 0.5f + 1e-3f);
            Assert.InRange(SoulRingGroundBandRules.AnchorPitchDegrees / SoulRingGroundBandRules.StarPitchDegrees,
                4f - 1e-3f, 4f + 1e-3f);
            Assert.Equal(0f, SoulRingGroundBandRules.AnchorPitchDegrees % SoulRingGroundBandRules.StarPitchDegrees);

            // 角向 texel 密度：r=0.90 处 1° = 8.0425 texel，与桶无关（星芒长针/点列按 texel 定宽的依据）
            Assert.InRange(SoulRingGroundBandRules.AngularTexelsPerDegree, 8.0425f - 0.001f, 8.0425f + 0.001f);
            Assert.InRange(SoulRingGroundBandRules.AngularTexelWidthToDegrees(8.0425f), 0.999f, 1.001f);
            Assert.Equal(0f, SoulRingGroundBandRules.AngularTexelWidthToDegrees(0f));

            // 两级换算：texel → nu（按桶）→ 归一化（÷径向半长）；两个半跨距分别取星芒 0.60 与大锚 0.80（与源码同值）
            const float edgeTexels = 1.0f;   // = SoulRingVisual.GroundSharpAaTexels（1 texel 硬边 AA，取代精修 3 的三角形软衰减）
            float[] halfSpans = { 0.60f, 0.80f };
            foreach (float halfSpan in halfSpans)
            {
                for (int bucket = 0; bucket < SoulRingGroundBandRules.BucketCount; bucket++)
                {
                    float aaNorm = SoulRingGroundBandRules.BandEdgeSoftnessNormalized(edgeTexels, halfSpan, bucket);
                    // 回折成 texel 必须仍是 1：这才是「边宽按 texel 定义」的真正验收式
                    float texels = aaNorm * halfSpan * SoulRingGroundBandRules.TexelsPerNu(bucket);
                    Assert.InRange(texels, edgeTexels - 0.001f, edgeTexels + 0.001f);
                    // 归一化值必须大于 nu 值（半跨距 < 1 时必然放大），且桶越薄放大越多
                    Assert.True(aaNorm > SoulRingGroundBandRules.TexelThicknessToNu(edgeTexels, bucket),
                        $"半跨距 {halfSpan} 桶 {bucket} 的归一化边宽未除半跨距（漏除即 D1 同类量纲事故）");
                }
                // 单调性：桶 3 的 nu 更「贵」，同一 texel 宽度换算出的归一化值必然大于桶 0
                Assert.True(SoulRingGroundBandRules.BandEdgeSoftnessNormalized(edgeTexels, halfSpan, 3)
                    > SoulRingGroundBandRules.BandEdgeSoftnessNormalized(edgeTexels, halfSpan, 0));
            }

            // 具体数值对账（供人读，8.8cm）：桶 0 星芒 aa = 1/45.056/0.60 = 0.0370；桶 3 = 1/14.592/0.60 = 0.1142
            Assert.InRange(SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, 0.60f, 0), 0.0370f - 0.0005f, 0.0370f + 0.0005f);
            Assert.InRange(SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, 0.60f, 3), 0.1142f - 0.001f, 0.1142f + 0.001f);
            // 大锚半跨距更大（0.80）→ 同一 texel 在形状空间里更细（分母更大），两者都不得退化成 0
            float starAaIsh = SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, 0.60f, 0);
            float anchorAaIsh = SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, 0.80f, 0);
            Assert.True(anchorAaIsh > 0f && anchorAaIsh < starAaIsh);

            // 退化输入显式返回 0（防 0/负半跨距除爆或反相）
            Assert.Equal(0f, SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, 0f, 0));
            Assert.Equal(0f, SoulRingGroundBandRules.BandEdgeSoftnessNormalized(1f, -1f, 0));
            Assert.Equal(0f, SoulRingGroundBandRules.BandEdgeSoftnessNormalized(0f, 0.60f, 0));
        }

        // 断言 4/6（源码锁 · 精修 4 版）：Core 单测只能证明「换算本身对」，证明不了「调用点用的是它」。
        // D1 事故恰在调用点，所以每轮结构重画都要把锁搬到新调用点（本单是第 4 次搬家）。文本级锁共 10 条：
        //   ① 四套历史结构的名字不得复活：精修 1（96 扇区铭文 / m 量纲桥 / 剑刺 / 双主环线）、精修 2（实心宽主环）、
        //      精修 3（圆润胶囊节点 / 细针 / 三瓣花簇 / 软绳带 / 三角形软衰减细线）；
        //   ② 双平行锐线：两条 2 texel 平顶线压在旧软绳的两条边界上（−0.08 / 0.16），线宽走 Core 的 texel→nu；
        //   ③ 星芒硬边语汇：线性收窄尖瓣（1−t 收窄）+ 硬菱形核（|u|/halfU + |v|/halfV）+ 径向长针 + 切向横臂；
        //   ④ 星芒 AA 必须走 Core：径向 BandEdgeSoftnessNormalized(GroundSharpAaTexels, 径向半长, bucket)、
        //      切向 AngularTexelWidthToDegrees(GroundSharpAaTexels)/半角（禁手写 texel/度 魔数）；
        //   ⑤ 密度真源引用 Core（32 星芒 / 8 大锚）+ 三个 reach 常量必须落在 [瓣顶触达, 半节距) 区间（快路径前提）；
        //   ⑥ 纹样丰富度必须逐桶递进（桶 0 最简、桶 3 最丰），且颜色不做年份差异化（源码里不得出现 MonsterYear/RingBodyColor）；
        //   ⑦ nu 预算：所有图案径向常量必须 ≤ 0.96（|nu|≤1 收口窗 + 贴图外缘 0.995 双重约束的收敛值）；
        //   ⑧ 3 级 alpha 纪律 + 硬边 AA = 1 texel；
        //   ⑨ 地面贴图采样参数：FilterMode.Trilinear + mipmap + anisoLevel >= 8；
        //   ⑩ glow 同帧同块切换：面纹 glow 参数逐像素不变、ComputeGlowIntensity 五参签名、地面 glow 参数走 Core、
        //      SyncOrbitState 的切换块里**同时**换体纹理与 glow 纹理、显隐按风格每帧判定（新版地面上亮 / 经典地面隐藏）、
        //      浮起路径回切面纹 glow。
        //   ⑪ 显示风格（2026-12-01 新增，第 3 轮升三态）：落地体纹理与 glow 的分叉只经选择器，风格判定只走
        //      Core 唯一入口 ResolveStyle；本件只验证「新版星芒族自身没被风格切换改动」，
        //      风格相关的完整锁在 tests/SoulRingVisualStyleRulesTests.cs。
        [Fact]
        public void SourceLock_SharpStarburstPatternAndGlowSwitchStayInPlace()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // ① 历史结构不得复活（注释里出现名字也算，改名后同样要在这里同步）
            Assert.DoesNotContain("GroundRuneSectors", visual);
            Assert.DoesNotContain("GroundSectorCarve", visual);
            Assert.DoesNotContain("GroundRuneCarve", visual);
            Assert.DoesNotContain("GroundRuneBandR0", visual);
            Assert.DoesNotContain("GroundSwords", visual);
            Assert.DoesNotContain("GroundRuneBlocks", visual);
            Assert.DoesNotContain("GroundMainRingLowR0", visual);
            Assert.DoesNotContain("GroundMainRingHighR0", visual);
            Assert.DoesNotContain("GroundSolidRing", visual);
            Assert.DoesNotContain("GroundRingR0", visual);
            // 精修 3 的圆滑语汇整套退役（超椭圆胶囊节点 / 细针 / 三瓣花簇 / 软绳带 / 三角形软衰减细线）
            Assert.DoesNotContain("GroundNodes", visual);
            Assert.DoesNotContain("GroundNeedles", visual);
            Assert.DoesNotContain("GroundBuds", visual);
            Assert.DoesNotContain("GroundLobe", visual);
            Assert.DoesNotContain("GroundSoftLine", visual);
            Assert.DoesNotContain("GroundStringR0", visual);
            Assert.DoesNotContain("GroundStringR1", visual);
            Assert.DoesNotContain("GroundLineEdgeTexels", visual);
            Assert.DoesNotContain("GroundNodeRadialHalf", visual);
            // 圆滑 SDF 禁复活：四次超椭圆 (u⁴+v⁴)^(1/4) 的写法一律不许出现
            Assert.DoesNotContain("Mathf.Sqrt(Mathf.Sqrt(", visual);

            // ② 双平行锐线（取代单条软绳）+ 线宽走 Core 的 texel→nu 换算
            string compose = SliceMethodBody(visual, "private static float ComputeGroundBandIntensity(");
            Assert.Contains("HardLineU(nu, GroundRailInnerNu, GroundRailTexels, bucket)", compose);
            Assert.Contains("HardLineU(nu, GroundRailOuterNu, GroundRailTexels, bucket)", compose);
            string hardLine = SliceMethodBody(visual, "private static float HardLineU(");
            Assert.Contains("SoulRingGroundBandRules.TexelThicknessToNu(widthTexels, bucket)", hardLine);
            Assert.Contains("SoulRingGroundBandRules.TexelThicknessToNu(GroundSharpAaTexels, bucket)", hardLine);
            // 两条锐线必须分居饰件中心两侧（否则「双平行」退化成一条）
            float railInner = ExtractConstFloat(visual, "GroundRailInnerNu");
            float railOuter = ExtractConstFloat(visual, "GroundRailOuterNu");
            float starCenter = ExtractConstFloat(visual, "GroundStarCenterNu");
            Assert.True(railInner < starCenter && starCenter < railOuter, "两条锐线必须夹住星芒中心");
            Assert.InRange(starCenter, (railInner + railOuter) * 0.5f - 0.02f, (railInner + railOuter) * 0.5f + 0.02f);

            // ③ 星芒硬边语汇（线性收窄 + 硬菱形 + 长针 + 横臂），禁圆滑超椭圆
            string petal = SliceMethodBody(visual, "private static float GroundHardPetal(");
            Assert.Contains("float halfV = baseHalfV * (1f - t)", petal);        // 线性收窄到 0 = 锐角尖端
            Assert.Contains("Mathf.Min(covLat, covAx)", petal);
            string diamond = SliceMethodBody(visual, "private static float GroundHardDiamond(");
            Assert.Contains("Mathf.Abs(u) / Mathf.Max(1e-5f, halfU) + Mathf.Abs(v) / Mathf.Max(1e-5f, halfV)", diamond);
            string needle = SliceMethodBody(visual, "private static float GroundRadialNeedle(");
            Assert.Contains("SoulRingGroundBandRules.AngularTexelWidthToDegrees(widthTexels * 0.5f)", needle);
            string bar = SliceMethodBody(visual, "private static float GroundTangentialBar(");
            Assert.Contains("SoulRingGroundBandRules.TexelThicknessToNu(barTexels, bucket)", bar);
            // 星芒/大锚必须共用同一套 motif（同语义只写一处）
            string stars = SliceMethodBody(visual, "private static float GroundStars(");
            string anchors = SliceMethodBody(visual, "private static float GroundAnchors(");
            Assert.Contains("GroundStarMotif(u, v, s_groundStarSpec, aaU, aaV)", stars);
            Assert.Contains("GroundStarMotif(u, v, s_groundAnchorSpec, aaU, aaV)", anchors);

            // ④ AA 换算必须走 Core（径向除半跨距 / 切向 texel→度 再除半角），禁手写 texel/度 魔数
            Assert.Contains("SoulRingGroundBandRules.BandEdgeSoftnessNormalized(GroundSharpAaTexels, GroundStarRadialHalf, bucket)", stars);
            Assert.Contains("SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) / GroundStarHalfAngleDeg", stars);
            Assert.Contains("SoulRingGroundBandRules.BandEdgeSoftnessNormalized(GroundSharpAaTexels, GroundAnchorRadialHalf, bucket)", anchors);
            Assert.Contains("SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) / GroundAnchorHalfAngleDeg", anchors);
            Assert.False(Regex.IsMatch(visual, @"8\.0[0-9]+f"), "源码里出现手写的角向 texel/度 字面量（应走 Core.AngularTexelsPerDegree）");
            // 长针必须真的是「贯穿」：从饰件内一路捅到收口窗前（跨过外护边）
            float spineTail = ExtractConstFloat(visual, "GroundStarSpineTailNu");
            float spineTip = ExtractConstFloat(visual, "GroundStarSpineTipNu");
            float outerGuard = ExtractConstFloat(visual, "GroundOuterGuardNu");
            Assert.True(spineTail < starCenter && spineTip > outerGuard,
                "星芒长针必须贯穿饰件并越过外护边（否则「捅向外护边」只是文案）");

            // ⑤ 密度真源引用 Core + 快路径 reach 区间（[瓣顶触达, 半节距)）
            Assert.Contains("GroundStarCount = SoulRingGroundBandRules.StarCount", visual);
            Assert.Contains("GroundAnchorCount = SoulRingGroundBandRules.AnchorCount", visual);
            float starFlareDeg = ExtractConstFloat(visual, "GroundStarSideApexV") * ExtractConstFloat(visual, "GroundStarHalfAngleDeg");
            float starReachDeg = ExtractConstFloat(visual, "GroundStarReachDeg");
            Assert.InRange(starReachDeg, starFlareDeg, SoulRingGroundBandRules.StarHalfPitchDegrees - 1e-4f);
            float barFlareDeg = ExtractConstFloat(visual, "GroundStarBarHalfV") * ExtractConstFloat(visual, "GroundStarHalfAngleDeg");
            float barReachDeg = ExtractConstFloat(visual, "GroundStarBarReachDeg");
            Assert.InRange(barReachDeg, barFlareDeg, SoulRingGroundBandRules.StarHalfPitchDegrees - 1e-4f);
            float anchorFlareDeg = ExtractConstFloat(visual, "GroundAnchorSideApexV") * ExtractConstFloat(visual, "GroundAnchorHalfAngleDeg");
            float anchorReachDeg = ExtractConstFloat(visual, "GroundAnchorReachDeg");
            Assert.InRange(anchorReachDeg, anchorFlareDeg, SoulRingGroundBandRules.AnchorPitchDegrees * 0.5f);
            // 大锚必须比星芒更大更亮（径向半长 + 半角 + 针宽三项都更大）
            Assert.True(ExtractConstFloat(visual, "GroundAnchorRadialHalf") > ExtractConstFloat(visual, "GroundStarRadialHalf"));
            Assert.True(ExtractConstFloat(visual, "GroundAnchorHalfAngleDeg") > ExtractConstFloat(visual, "GroundStarHalfAngleDeg"));
            Assert.True(ExtractConstFloat(visual, "GroundAnchorSpineTexels") > ExtractConstFloat(visual, "GroundStarSpineTexels"));
            // 细针 1 → 2 texel（精修 4 第 4 项）：长针宽度必须 >= 2 texel 才远看可见
            Assert.InRange(ExtractConstFloat(visual, "GroundStarSpineTexels"), 2f, 4f);

            // ⑥ 丰富度逐桶递进 + 颜色不按年份差异化
            Assert.Contains("if (bucket >= 1)", compose);
            Assert.Contains("if (bucket >= 2)", compose);
            Assert.Contains("if (bucket >= 3)", compose);
            Assert.DoesNotContain("MonsterYear", compose);
            Assert.DoesNotContain("RingBodyColor", compose);

            // ⑦ nu 预算：所有图案径向常量必须落在 ±0.96 内（针尖 0.96 是最大值，f=0.98）
            foreach (string name in new[]
            {
                "GroundInnerGuardNu", "GroundDotRowNu", "GroundHairlineANu", "GroundTeethR0", "GroundTeethR1",
                "GroundHairlineBNu", "GroundRailInnerNu", "GroundRailOuterNu", "GroundHairlineCNu", "GroundOuterGuardNu",
                "GroundStarCenterNu", "GroundStarSpineTailNu", "GroundStarSpineTipNu", "GroundStarBarNu",
                "GroundAnchorCenterNu", "GroundAnchorSpineTailNu", "GroundAnchorSpineTipNu", "GroundAnchorBarNu",
            })
            {
                float v = ExtractConstFloat(visual, name);
                Assert.InRange(v, -0.96f, 0.96f);
            }
            // 星芒主体径向跨度：中心 ± 半长也要在预算内（0.04 + 0.60 = 0.64）
            float starHalf = ExtractConstFloat(visual, "GroundStarRadialHalf");
            Assert.InRange(starCenter + starHalf, -0.96f, 0.96f);
            Assert.InRange(starCenter - starHalf, -0.96f, 0.96f);
            // 双锐线必须夹在齿尖与外护边之间（否则与齿/护边撞成一片）
            Assert.True(railInner > ExtractConstFloat(visual, "GroundTeethR1"));
            Assert.True(railOuter < outerGuard);
            // 外护边必须保持「粗且锐」（精修 4 第 4 项），且比三条 hairline 粗
            float outerGuardTexels = ExtractConstFloat(visual, "GroundOuterGuardTexels");
            Assert.True(outerGuardTexels >= 3f, "外护边不得被削薄（精修 4 要求保持粗锐）：" + outerGuardTexels);
            Assert.True(outerGuardTexels > ExtractConstFloat(visual, "GroundHairlineTexels") * 2f);

            // ⑧ 3 级 alpha 纪律 + 硬边 AA = 1 texel
            Assert.InRange(ExtractConstFloat(visual, "GroundAlphaMain"), 0.99f, 1.01f);
            Assert.InRange(ExtractConstFloat(visual, "GroundAlphaSecondary"), 0.60f, 0.75f);
            Assert.InRange(ExtractConstFloat(visual, "GroundAlphaOrnament"), 0.60f, 0.75f);
            // 雾档精修 4 由 0.22 下调到 0.12：宽雾带是「圆润手链感」的最后来源（参考图是纯线艺、无填色带）
            Assert.InRange(ExtractConstFloat(visual, "GroundAlphaFog"), 0.10f, 0.13f);
            Assert.InRange(ExtractConstFloat(visual, "GroundSharpAaTexels"), 0.99f, 1.01f);

            // ⑨ 地面贴图采样参数锁：Trilinear + mipmap + anisoLevel >= 8（体纹理与 glow 纹理都要）
            string ground = SliceMethodBody(visual, "private static Texture2D BuildGroundBodyTexture(");
            Assert.Contains("tex.filterMode = FilterMode.Trilinear", ground);
            Assert.Contains("TextureFormat.RGBA32, true", ground); // mipmap 链必须在
            Assert.True(ExtractConstFloat(ground, "anisoLevel") >= 8f,
                "地面环带贴图 anisoLevel 低于 8，远景斜视角会重新糊成一条带：" + ExtractConstFloat(ground, "anisoLevel"));
            string groundGlow = SliceMethodBody(visual, "private static Texture2D BuildGroundGlowTexture(");
            Assert.Contains("tex.filterMode = FilterMode.Trilinear", groundGlow);
            Assert.Contains("TextureFormat.RGBA32, true", groundGlow);
            Assert.True(ExtractConstFloat(groundGlow, "anisoLevel") >= 8f, "地面 glow 贴图 anisoLevel 低于 8");

            // ⑩-a 面纹 glow 参数逐像素不变（红线）：rim/sigma/peak/hardCut 四个原值一个不动
            Assert.Equal(0.778f, ExtractConstFloat(visual, "GlowRimCenter"));
            Assert.Equal(0.008f, ExtractConstFloat(visual, "GlowRimSigma"));
            Assert.Equal(0.12f, ExtractConstFloat(visual, "GlowRimPeak"));
            Assert.Equal(0.820f, ExtractConstFloat(visual, "GlowHardCutR"));
            // 参数化签名 + 面纹路径传原值（写死值搬进实参，求值顺序不变 → 逐像素一致）
            Assert.Contains("private static float ComputeGlowIntensity(float r, float rimCenter, float sigma, float peak, float hardCut)", visual);
            string faceGlow = SliceMethodBody(visual, "private static Texture2D BuildFaceGlowTexture(");
            Assert.Contains("ComputeGlowIntensity(r, GlowRimCenter, GlowRimSigma, GlowRimPeak, GlowHardCutR)", faceGlow);

            // ⑩-b 地面 glow 参数走 Core（rim 与带心同源 = 0.90，σ 与 hardCut 由 Core 单一真源给）
            Assert.Contains("float rim = SoulRingGroundBandRules.BandCenterNorm", groundGlow);
            Assert.Contains("SoulRingGroundBandRules.GroundGlowSigma(bucket)", groundGlow);
            Assert.Contains("SoulRingGroundBandRules.GroundGlowHardCut(bucket)", groundGlow);
            Assert.Contains("SoulRingGroundBandRules.GroundGlowPeak", groundGlow);
            // 4 桶缓存 + 惰性取用（结构照抄体纹理缓存）
            Assert.Contains("s_groundGlowTexByBucket", visual);
            Assert.Contains("GetOrCreateGroundGlowTexture(int ringIndex)", visual);

            // ⑩-c 同帧同块切换（设计稿 §4 R3 的源码锁）：体纹理与 glow 纹理必须在同一个 if 块里换。
            // 进入条件里多了「风格变了」这一支（cfg [魂环] 显示风格 随时可改 → 下一帧就重跑本块）；
            // 第 3 轮三态升级后这一支比较的是 int 风格（_syncedStyle），地面 glow 改走 PickGroundGlowTexture
            //   （经典=null / 素阵 / 新版 的分流收口在选择器里，本件只验「同块换图」这层不变）。
            string sync = SliceMethodBody(visual, "private void SyncOrbitState(");
            string switchBlock = SliceBlockAfter(sync, "if (!_textureSynced || wantGround != GroundMode || style != _syncedStyle)");
            Assert.Contains("_bodyMaterial.mainTexture = tex", switchBlock);
            Assert.Contains("_glowMaterial.mainTexture = glowTex", switchBlock);
            Assert.Contains("SoulRingVisual.PickGroundGlowTexture(RingIndex)", switchBlock);
            // 带心也必须在同一块里换（带心与 glow rim 是同一套 0.90 语义）
            Assert.Contains("_activeBandCenterNorm = wantGround ? SoulRingVisual.GroundBandCenterNorm", switchBlock);
            // 显隐：新版地面常驻也有核心光；经典风格（旧族根本没有 glow 贴图）落地态恒隐藏。
            // 两个条件必须写在同一行里（每帧现算 → 切风格那一帧就生效，不用等下一次双态切换）
            Assert.Contains("_glowRenderer.enabled = pose.Lit && !(wantGround && classicStyle);", sync);
            Assert.DoesNotContain("_glowRenderer.enabled = pose.Lit;", sync);

            // ⑩-d 浮起路径必须把 glow 换回面纹贴图（否则 0.90 rim 在 0.80 带心下落到 1.125R 盘外）；
            // 实例级贴图快照字段（_glowTexFace 等）已整体退役：风格随时可改，快照会拿到过期引用
            string floatSync = SliceMethodBody(visual, "private void SyncFloatUpState(");
            Assert.Contains("_glowMaterial.mainTexture = glowTex", floatSync);
            Assert.Contains("SoulRingVisual.PickFaceGlowTexture()", floatSync);
            Assert.DoesNotContain("_glowTexFace", visual);

            // ⑩ 面纹族（掉落物与悬浮态共用）逐像素不变：本单零接触，关键常量与扇区数一律钉死
            Assert.Equal(48f, ExtractConstFloat(visual, "FaceRuneSectors"));
            Assert.Equal(0.765f, ExtractConstFloat(visual, "FaceMainBandR0"));   // 主环平顶内径
            Assert.Equal(0.775f, ExtractConstFloat(visual, "FaceNodeRadius"));   // 16 花瓣节点
            Assert.Equal(0.885f, ExtractConstFloat(visual, "FaceSwordCenter"));  // 4 向剑刺
            Assert.Equal(0.830f, ExtractConstFloat(visual, "FaceRuneBandR0"));   // 48 扇区铭文带内径
            Assert.Equal(0.70f, ExtractConstFloat(visual, "FaceBodyMinR"));
            Assert.Equal(0.995f, ExtractConstFloat(visual, "FaceBodyMaxR"));
            Assert.Contains("private static float ComputeBodyIntensity(", visual);
            Assert.Contains("private static Texture2D BuildFaceBodyTexture(", visual);
            // 掉落物盘面跟随显示风格（2026-12-01 第 2 轮尘拍板）：Create 只经选择器取面纹族（新版完整版 / 经典旧面纹），
            // 不得直取任一族的缓存；旧面纹族函数体仍零改动（经典风格在用）。地面的星芒族与面纹族仍无交集。
            string createBlock = SliceMethodBody(visual, "public static GameObject Create(Color bodyColor, Color glowColor, float radius, int ringIndex)");
            Assert.Contains("PickFaceBodyTexture()", createBlock);
            Assert.Contains("PickFaceGlowTexture()", createBlock);
            Assert.DoesNotContain("GetOrCreateBodyTexture(", createBlock);
            Assert.DoesNotContain("GetOrCreateGlowTexture(", createBlock);
            Assert.DoesNotContain("GetOrCreateFaceFull", createBlock);
            // 掉落物只走面纹族（选族在 Picker 内），与地面贴图族无交集
            Assert.DoesNotContain("s_groundBodyTexByBucket[0] = BuildFaceBodyTexture", visual);
        }

        // 断言 7/6：常驻 glow 参数（设计稿 §4 变体二，本单已按算定值落地，故把参数本身钉进 CI）。
        // 关键三条：① rim 必须与带宽心同值（0.90）—— 写成面纹 0.778 会落在 0.864R（偏内 13.6%，肉眼读成「图案画歪」）；
        //           ② σ_b = max(0.25·w_b, 0.0078) —— 下限是 512² 下的 2 texel，桶 3 会被它托住；
        //           ③ hardCut = 0.90 + w_b —— 带外硬切，绝不外溢成光晕裙（且必须 < 贴图可见上限 0.995）。
        [Fact]
        public void GroundGlowParameters_SigmaFloorAndHardCutMatchDesign()
        {
            // ① rim 与带心同源
            Assert.Equal(0.90f, SoulRingGroundBandRules.BandCenterNorm);

            // ② σ_b = max(0.25·w_b, 0.0078)：桶 0/1/2 按 0.25w，桶 3 的 0.007125 被 0.0078 下限抬起
            Assert.InRange(SoulRingGroundBandRules.GroundGlowSigma(0), 0.0220f - 1e-5f, 0.0220f + 1e-5f);
            Assert.InRange(SoulRingGroundBandRules.GroundGlowSigma(1), 0.01523f - 1e-5f, 0.01523f + 1e-5f);
            Assert.InRange(SoulRingGroundBandRules.GroundGlowSigma(2), 0.01042f - 1e-5f, 0.01042f + 1e-5f);
            Assert.InRange(SoulRingGroundBandRules.GroundGlowSigma(3), 0.0078f - 1e-5f, 0.0078f + 1e-5f);
            Assert.True(SoulRingGroundBandRules.GroundGlowSigma(3)
                > SoulRingGroundBandRules.GroundGlowSigmaPerHalfWidth * SoulRingGroundBandRules.HalfWidthOf(3),
                "桶 3 的 σ 下限没有生效（0.25×0.02850 = 0.007125 必须被 0.0078 抬起）");
            // σ 随桶单调不增（桶越薄 → 光带越窄，但被下限托住）
            for (int b = 1; b < SoulRingGroundBandRules.BucketCount; b++)
            {
                Assert.True(SoulRingGroundBandRules.GroundGlowSigma(b) <= SoulRingGroundBandRules.GroundGlowSigma(b - 1));
                Assert.True(SoulRingGroundBandRules.GroundGlowSigma(b) > 0f);
            }
            // 世界半高 σ_world = σ_b·R_max,b/0.90 = 0.125·W 恒 ≈ 11mm（四桶同量级：「细窄核心光」而非雾）
            for (int b = 0; b < SoulRingGroundBandRules.BucketCount; b++)
            {
                float worldSigma = SoulRingGroundBandRules.GroundGlowSigma(b)
                    * SoulRingGroundBandRules.BucketMaxRadius(b) / SoulRingGroundBandRules.BandCenterNorm;
                Assert.InRange(worldSigma, 0.0105f, 0.0115f);
            }
            // σ 下限 = 512² 下 2 texel：2/256 = 0.0078125（贴图径向 256 texel/单位）
            Assert.InRange(SoulRingGroundBandRules.GroundGlowSigmaFloorNorm, 2f / 256f - 1e-4f, 2f / 256f + 1e-4f);

            // ③ hardCut = 带外沿，逐桶 < 贴图可见上限 0.995（硬切不外溢），且随桶递减
            for (int b = 0; b < SoulRingGroundBandRules.BucketCount; b++)
            {
                float cut = SoulRingGroundBandRules.GroundGlowHardCut(b);
                Assert.InRange(cut, SoulRingGroundBandRules.BandCenterNorm + SoulRingGroundBandRules.HalfWidthOf(b) - 1e-6f,
                    SoulRingGroundBandRules.BandCenterNorm + SoulRingGroundBandRules.HalfWidthOf(b) + 1e-6f);
                Assert.True(cut < SoulRingGroundBandRules.TextureOuterLimitNorm,
                    $"桶 {b} 的 glow hardCut {cut:F4} 越过贴图可见上限");
                Assert.Equal(SoulRingGroundBandRules.TextureOuterEdge(SoulRingGroundBandRules.HalfWidthOf(b)), cut);
            }
            // 峰值与面纹同语义强度 0.12（保守，不当「漏光」）
            Assert.Equal(0.12f, SoulRingGroundBandRules.GroundGlowPeak);
        }

        // 断言 5/6：世界外缘 (0.90+w)·R/0.90 <= 1.29m；瓶颈是最外环 i=8（8.8cm 下 1.2896m，**仅剩 0.4mm 余量**）。
        // 同时锁住九环外缘严格随环序递增（同向分离，绝不叠放 → 不会读成「地面一坨」）。
        [Fact]
        public void PersistentWorldOuterEdge_AllNineRings_StaysWithinRadiusBudget()
        {
            float previousEdge = 0f;
            for (int i = 0; i < SoulRingGroundBandRules.RingCount; i++)
            {
                float edge = SoulRingGroundBandRules.PersistentWorldOuterEdge(i);
                Assert.InRange(edge, 0f, SoulRingGroundBandRules.WorldOuterRadiusBudgetMeters);
                Assert.True(edge <= SoulRingGroundBandRules.WorldOuterRadiusBudgetMeters + Tol,
                    $"环序 {i} 世界外缘 {edge:F4}m 超过 {SoulRingGroundBandRules.WorldOuterRadiusBudgetMeters:F2}m 预算");
                Assert.True(edge > previousEdge, $"环序 {i} 世界外缘 {edge:F4}m 未随环序递增（前一圈 {previousEdge:F4}m）");
                previousEdge = edge;
            }

            // 瓶颈环 i=8：1.2896m（余量 0.4mm）——设计稿 §2.4 明列；再宽就破 1.29m 预算
            Assert.InRange(SoulRingGroundBandRules.PersistentWorldOuterEdge(8), 1.2896f - Tol, 1.2896f + Tol);
            // 常驻半径也走时间轴常量单一真源（R=0.45+0.10i，i=8 -> 1.25m）
            Assert.InRange(SoulRingGroundBandRules.PersistentRadius(8), 1.25f - Tol, 1.25f + Tol);
            Assert.InRange(SoulRingGroundBandRules.PersistentRadius(0), 0.45f - Tol, 0.45f + Tol);
            // 负索引钳到最内环（防御性，不允许算出 0.35m 这种越界值）
            Assert.InRange(SoulRingGroundBandRules.PersistentRadius(-3), 0.45f - Tol, 0.45f + Tol);
        }

        // 断言 6/6：草地缝 0.10 − (W_i + W_i+1)/2 >= 0.015m（8.8cm 下最小 0.0166m，留 1.6mm 余量），出现在 i=4/i=5。
        // 7.5cm 时代这条下限是 0.025m（最小缝 0.0280m 在 i=7/i=8）——改宽带后 seam 被压掉 11.4mm，是拍板的必然权衡。
        // 这条是本单选 7.5cm 而不是 8.8cm 的直接理由：8.8cm 方案的最小缝只有 0.0166m，会复现「地面一坨」。
        [Fact]
        public void NeighborGrassGap_AllNineRingPairs_StaysAboveFloor()
        {
            float minGap = float.MaxValue;
            int minGapIndex = -1;
            for (int i = 0; i < SoulRingGroundBandRules.RingCount - 1; i++)
            {
                float gap = SoulRingGroundBandRules.NeighborGrassGap(i);
                Assert.True(gap >= SoulRingGroundBandRules.MinGrassGapMeters - Tol,
                    $"环序 {i}/{i + 1} 草地缝 {gap:F4}m 低于下限 {SoulRingGroundBandRules.MinGrassGapMeters:F3}m");
                Assert.InRange(gap, SoulRingGroundBandRules.MinGrassGapMeters - Tol, SoulRingOrbitTimeline.PersistentRadiusStepMeters);
                if (gap < minGap)
                {
                    minGap = gap;
                    minGapIndex = i;
                }
            }

            // 最小缝落在 i=4/i=5（桶 2 / 桶 2，带宽 0.0787m / 0.0880m），值 0.0166m —— 带:缝 ≈5.3:1，端内重点看是否「一坨」
            Assert.Equal(4, minGapIndex);
            Assert.InRange(minGap, 0.0166f - Tol, 0.0166f + Tol);
            // 带外索引（无相邻环）返回整段 0.10m，不得出现负缝
            Assert.InRange(SoulRingGroundBandRules.NeighborGrassGap(SoulRingGroundBandRules.RingCount - 1),
                SoulRingOrbitTimeline.PersistentRadiusStepMeters - Tol, SoulRingOrbitTimeline.PersistentRadiusStepMeters + Tol);
        }

        // ---- 源码锁专用辅助（范式同 tests/ConfigLocalizationRulesTests.cs:631-673）：
        // 路径不用相对路径也不用测试进程工作目录（dotnet test 的 CWD 是 bin 目录，相对路径会找不到仓库），
        // 而是用 [CallerFilePath] 拿编译期的测试文件绝对路径，再上一级即仓库根。
        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            // File.ReadAllText 不归一化换行（仓库里 CRLF/LF 混有），含换行的断言必须先归一化
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        // 切出「方法签名 + 方法体」整块文本（用于对单个函数体内的写法做断言）
        private static string SliceMethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "源码里找不到方法签名（改名/搬走后必须同步更新本源码锁）：" + signature);
            int openBrace = source.IndexOf('{', at);
            string body = SliceBracedBlock(source, openBrace);
            Assert.False(string.IsNullOrEmpty(body), "方法体切不出来（花括号不平衡）：" + signature);
            return body;
        }

        // 从 anchor 所在位置的下一个 { 开始切整块（用于锁「同一个 if 块里的两件事」——如体纹理与 glow 纹理同帧切换）
        private static string SliceBlockAfter(string source, string anchor)
        {
            int at = source.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "源码里找不到锚点（结构改名/换写法后必须同步更新本源码锁）：" + anchor);
            int openBrace = source.IndexOf('{', at);
            string block = SliceBracedBlock(source, openBrace);
            Assert.False(string.IsNullOrEmpty(block), "块切不出来（花括号不平衡）：" + anchor);
            return block;
        }

        // 从源码里提取 "float|int Name = 值" 的数值（锁契约而不锁字面量的位置）
        private static float ExtractConstFloat(string source, string name)
        {
            Match m = Regex.Match(source, @"\b" + Regex.Escape(name) + @"\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)f?\s*;");
            Assert.True(m.Success, "源码里找不到常量 " + name + "（本源码锁依赖它，改名请同步更新）");
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        // 从 openBraceIdx 处的 { 开始按花括号配对切出整块（到配对的 } 为止）。
        // GroundSectorCarve 方法体内没有带裸 { } 的字符串/字符字面量，简单计数即可（与仓库既有范式一致）。
        /// <summary>从 openBraceIdx 处的 '{' 按花括号配平切出整块（含首尾括号）；委托 tests/SourceLockKit.cs 单源（跳过字符串/char/注释里的花括号，不再依赖「本方法体内没有带裸花括号的字符串」这种假设）。</summary>
        private static string SliceBracedBlock(string source, int openBraceIdx)
        {
            return SourceLockKit.SliceBracedBlock(source, openBraceIdx);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
