using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 魂环「素阵」第三族（第 3 轮：面纹 FacePlain* + 落地 GroundPlain*）的四类锁。
    // 为什么图案只能靠读源码：贴图生成在 Unity 层（src/SoulRingVisual.cs），xUnit 只引用 src/Core，跑不了贴图；
    //   本仓范式（见 tests/SoulRingGroundBandRulesTests.cs / SoulRingFaceFullPatternTests.cs）= 值类断言进 Core、调用点断言读源码。
    // 本件锁四件事：
    //   ① GroundPlain 素结构锁：窄带内只允许「双锐线 + 32 四芒星（含长针）+ 切向横臂 + 四正位小叶刃」，
    //      雾 / 三角齿 / hairline / 点列 / 大锚 / 护边六层一律不得出现（「素」的定义本身）；
    //   ② 带宽复用锁：GroundPlain 必须吃 Core 新规格真源（8.8cm 宽带），**不许**像经典族那样自带第二份桶宽表；
    //   ③ 叶刃复用锁：落地叶刃必须是 FaceFull 叶形 SDF 的缩放版（只改 len / wMax 实参），悬浮叶刃原地复用；
    //      FaceFull 族函数体零改动（红线）；
    //   ④ 层位预算锁：nu 常量落在收口窗内、四正位角向触达不越半节距、glow 几何走 Core 真源且峰值低于新版。
    //   另加 ⑤ 全仓读风格点计数锁（ResolveStyle 唯一入口 + 三档候选进 cfg）。
    public sealed class SoulRingPlainPatternTests
    {
        private const float TexelPerUnit = 512f;   // 1024² 贴图：径向 512 texel / 单位半径

        // ---------- ① GroundPlain 素结构锁 ----------

        [Fact]
        public void GroundPlainPattern_KeepsOnlySharpLinesStarsAndLeafBlades()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string compose = SliceMethodBody(visual, "private static float ComputeGroundPlainIntensity(");

            // 允许的四层（顺序即层序；全部复用星芒族既有函数，本族不重写任何 SDF 数学）
            Assert.Contains("HardLineU(nu, GroundRailInnerNu, GroundRailTexels, bucket)", compose);
            Assert.Contains("HardLineU(nu, GroundRailOuterNu, GroundRailTexels, bucket)", compose);
            Assert.Contains("GroundStars(nu, theta, bucket)", compose);
            Assert.Contains("GroundStarBars(nu, theta, bucket)", compose);
            Assert.Contains("GroundPlainLeafBlades(nu, theta, bucket)", compose);

            // ★ 素结构 DoesNotContain：雾 / 齿 / 大锚 / hairline / 点列 / 护边一个都不许有
            //   （星芒族把这些按半径桶递进加回来，素阵刻意全删——写回任何一层，「素雅」就不成立）
            foreach (string forbidden in new[]
            {
                "GroundFog(", "GroundTeeth(", "GroundAnchors(", "GroundDotRow(",
                "GroundAlphaFog", "GroundAlphaHair", "GroundInnerGuardNu", "GroundOuterGuardNu",
                "GroundHairline", "GroundAnchorCount", "s_groundAnchorSpec",
            })
            {
                Assert.DoesNotContain(forbidden, compose);
            }

            // 横臂必须**四桶都给**（星芒族是 if (bucket >= 2) 才给；素阵没有别的装饰层兜可读性，
            //   任何桶都必须四面开锋）→ 合成函数里不得出现桶号分支
            Assert.DoesNotContain("bucket >=", compose);
            Assert.DoesNotContain("bucket <=", compose);
            // 收口窗与槽内坐标仍走同一套（GroundSlotCut 在 Build 里乘上去，不在合成里另裁一次）
            string build = SliceMethodBody(visual, "private static Texture2D BuildGroundPlainBodyTexture(");
            Assert.Contains("ComputeGroundPlainIntensity(nu, theta, bucket) * GroundSlotCut(nu)", build);
        }

        // ---------- ② 带宽复用锁（与经典族的自带表相反） ----------

        [Fact]
        public void GroundPlainReusesNewSpecBandBudgetAndOwnsIndependentCache()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // 独立缓存：与星芒族 / 经典族零交集（四桶体纹理 + 四桶 glow）
            Assert.Contains("private static readonly Texture2D[] s_groundPlainBodyTexByBucket = new Texture2D[4];", visual);
            Assert.Contains("private static readonly Texture2D[] s_groundPlainGlowTexByBucket = new Texture2D[4];", visual);
            string getBody = SliceMethodBody(visual, "public static Texture2D GetOrCreateGroundPlainBodyTexture(int ringIndex)");
            Assert.Contains("s_groundPlainBodyTexByBucket", getBody);
            Assert.DoesNotContain("s_groundBodyTexByBucket[", getBody);
            Assert.DoesNotContain("s_groundLegacy", getBody);
            Assert.Contains("BuildGroundPlainBodyTexture(bucket)", getBody);
            string getGlow = SliceMethodBody(visual, "public static Texture2D GetOrCreateGroundPlainGlowTexture(int ringIndex)");
            Assert.Contains("s_groundPlainGlowTexByBucket", getGlow);
            Assert.DoesNotContain("s_groundGlowTexByBucket[", getGlow);
            Assert.Contains("BuildGroundPlainGlowTexture(bucket)", getGlow);

            // 桶宽走 Core 新规格真源（经本文件 GroundHalfWidth 转发），**不得**用经典族的自带表
            string build = SliceMethodBody(visual, "private static Texture2D BuildGroundPlainBodyTexture(");
            Assert.Contains("float w = GroundHalfWidth(bucket);", build);
            Assert.DoesNotContain("LegacyHalfWidthOf", build);
            string halfWidth = SliceMethodBody(visual, "private static float GroundHalfWidth(int bucket)");
            Assert.Contains("SoulRingGroundBandRules.HalfWidthOf(bucket)", halfWidth);
            // 带外快速跳过窗仍按 0.90 带心 + w 参数化（与两族同口径，不新写一份预算）
            Assert.Contains("float skipLow = GroundBandCenterNorm - w - 0.006f;", build);
            Assert.Contains("float skipHigh = GroundBandCenterNorm + w + 0.006f;", build);
            // 桶索引仍走 BucketOf 单一真源
            Assert.Contains("int bucket = GroundRingBucketOf(ringIndex);", getBody);

            // 采样参数（贴地斜视远景）：mipmap + 三线性 + aniso >= 8，体纹理与 glow 都要
            foreach (string sig in new[] { "private static Texture2D BuildGroundPlainBodyTexture(", "private static Texture2D BuildGroundPlainGlowTexture(" })
            {
                string b = SliceMethodBody(visual, sig);
                Assert.Contains("TextureFormat.RGBA32, true", b);
                Assert.Contains("tex.filterMode = FilterMode.Trilinear", b);
                Assert.True(ExtractConstFloat(b, "anisoLevel") >= 8f, "素阵落地贴图 anisoLevel 低于 8");
            }
            Assert.Contains("dd_soul_ring_ground_plain_b", build);
        }

        // ---------- ③ 叶刃复用锁 ----------

        [Fact]
        public void PlainLeafBladesReuseFaceFullLeafSdfWithoutRewritingIt()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // 落地叶刃：只喂缩放后的 len / wMax 给 FaceFull 的叶形 SDF，本族不写任何叶形剖面数学
            string leaves = SliceMethodBody(visual, "private static float GroundPlainLeafBlades(");
            Assert.Contains("FaceFullLeafOutline(u, Mathf.Abs(v), len, wMax, 0f, 1f, strokeHalf)", leaves);
            Assert.Contains("float len = (GroundPlainLeafTipNu - GroundPlainLeafBaseNu) * w;", leaves);
            Assert.Contains("float wMax = len * GroundPlainLeafAspect;", leaves);
            Assert.Contains("float strokeHalf = GroundPlainLeafStrokeTexels * FaceFullTexel * 0.5f;", leaves);
            // 四正位（0/90/180/270°），且角向快跳过就直接 continue
            Assert.Contains("for (int k = 0; k < 4; k++)", leaves);
            Assert.Contains("AngularDiff(theta, k * Mathf.PI * 0.5f)", leaves);
            // 禁复活：本族不得自带钩瓣/花萼/细茎/内叶（那些是悬浮 151 texel 预算才放得下的细节）
            foreach (string forbidden in new[] { "FaceFullLeafHook", "FaceFullLeafInnerScale", "FaceFullLeafBodyT0", "FaceFullLeafHalfWidth(" })
            {
                Assert.DoesNotContain(forbidden, leaves);
            }

            // 悬浮叶刃：**原地调用** FaceFull 函数（第 3 轮简报口径，不重写、不参数化）
            string faceCompose = SliceMethodBody(visual, "private static float ComputeFacePlainIntensity(");
            Assert.Contains("FaceFullLeafBlades(r, theta)", faceCompose);

            // FaceFull 族函数体零改动（红线）：叶形 SDF 与叶刃本体仍是原实现
            string faceLeaves = SliceMethodBody(visual, "private static float FaceFullLeafBlades(");
            Assert.Contains("FaceFullLeafOutline(u, vAbs, len, FaceFullLeafHalfWidthMax,", faceLeaves);
            Assert.Contains("float wInner = FaceFullLeafHalfWidthMax * FaceFullLeafInnerScale;", faceLeaves);
            Assert.Contains("FaceFullLeafHook(u, v, 1f)", faceLeaves);
            string outline = SliceMethodBody(visual, "private static float FaceFullLeafOutline(");
            Assert.Contains("float d = Mathf.Abs(vAbs - w);", outline);

            // 同语义只写一处：本族叶形只用 FaceFull 的 AA / texel 常量，不另写 1/512 副本
            Assert.DoesNotContain("1f / 512f", leaves);
            Assert.DoesNotContain("0.001953", leaves);
            // 快跳过必须覆盖「半宽 + 描边半厚 + 1 texel AA」（否则最宽处外描边 AA 被裁）——数值余量在层位预算锁里算
            Assert.Contains("if (Mathf.Abs(v) > wMax + strokeHalf + FaceFullAa) continue;", leaves);
        }

        // ---------- ④ 层位预算锁（悬浮 + 落地） ----------

        [Fact]
        public void PlainLayerBudgetsStayInsideBandWindowsAndPitchLimits()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // —— 落地：全部径向常量落在收口窗（|nu| ≤ 0.96）内，且叶基在外锐线之外、叶尖不越窗 ——
            float railInner = ExtractConstFloat(visual, "GroundRailInnerNu");
            float railOuter = ExtractConstFloat(visual, "GroundRailOuterNu");
            float leafBase = ExtractConstFloat(visual, "GroundPlainLeafBaseNu");
            float leafTip = ExtractConstFloat(visual, "GroundPlainLeafTipNu");
            Assert.True(leafBase > railOuter, "落地叶基没落在外锐线之外（会与锐线糊成一块）");
            Assert.True(leafBase > 0f && leafBase < railOuter + 0.4f, "落地叶基必须贴着外锐线外侧");
            Assert.True(railInner < 0f && 0f < railOuter, "双锐线必须分居带心两侧（素阵的「夹」语义）");
            foreach (string name in new[] { "GroundPlainLeafBaseNu", "GroundPlainLeafTipNu" })
            {
                Assert.InRange(ExtractConstFloat(visual, name), -0.96f, 0.96f);
            }
            // 逐桶 texel 对账：全长 = 0.72 nu × Core.TexelsPerNu(bucket)，四桶都必须 >= 10 texel 才读得出「叶」
            float spanNu = leafTip - leafBase;
            // 叶刃比例必须是 FaceFull 叶刃真源的**派生值**（手算 0.2053 副本已删，防叶刃调形后静默漂移）：
            //   HalfWidthMax / (TipR − BaseR)；这里按真源复算一遍与源码声明同口径
            Assert.Contains("private const float GroundPlainLeafAspect = FaceFullLeafHalfWidthMax / (FaceFullLeafTipR - FaceFullLeafBaseR);", visual);
            float aspect = ExtractConstFloat(visual, "FaceFullLeafHalfWidthMax")
                / (ExtractConstFloat(visual, "FaceFullLeafTipR") - ExtractConstFloat(visual, "FaceFullLeafBaseR"));
            float strokeTexels = ExtractConstFloat(visual, "GroundPlainLeafStrokeTexels");
            for (int b = 0; b < SoulRingGroundBandRules.BucketCount; b++)
            {
                float lenTexels = spanNu * SoulRingGroundBandRules.TexelsPerNu(b);
                Assert.True(lenTexels >= 10f, "桶 " + b + " 叶刃全长不足 10 texel（读不出叶形）：" + lenTexels);
                float halfWidthTexels = lenTexels * aspect;
                // 描边 2 texel 必须容得下（两侧描边 + 中空）：全长 >= 4×描边才有「中空」可读
                Assert.True(halfWidthTexels > strokeTexels, "桶 " + b + " 叶刃半宽小于描边厚度（中空会被填实）");
                // 角向最外触达 = 半宽 + 描边半厚 + 1 texel AA（r=0.90 处 1 rad = 0.90×512 = 460.8 texel；180/π=57.29578）
                float reachDeg = (halfWidthTexels + strokeTexels * 0.5f + 1f)
                    / (SoulRingGroundBandRules.BandCenterNorm * TexelPerUnit) * 57.29578f;
                Assert.True(reachDeg < 45f, "桶 " + b + " 叶刃角向触达越过 45° 半节距（四片会互切）：" + reachDeg);
            }

            // —— 悬浮：层位由内到外单调递增，且全在窗 [0.700, 0.995] 内（FacePlain 与 FaceFull 同一套窗口纪律）——
            float minR = ExtractConstFloat(visual, "FacePlainMinR");
            float maxR = ExtractConstFloat(visual, "FacePlainMaxR");
            Assert.Equal(0.700f, minR);
            Assert.Equal(0.995f, maxR);
            string[] ordered =
            {
                "FacePlainTextInR0", "FacePlainTextInR1", "FacePlainInnerLineR", "FacePlainBandR0",
                "FacePlainBandR1", "FacePlainOuterLineR", "FacePlainTextOutR0", "FacePlainTextOutR1",
                "FacePlainHairR", "FaceFullLeafBaseR", "FaceFullLeafTipR",
            };
            float prev = minR;
            foreach (string name in ordered)
            {
                float v = ExtractConstFloat(visual, name);
                Assert.InRange(v, minR, maxR);
                Assert.True(v > prev, "素阵悬浮层位未由内到外递增：" + name + " = " + v + "（前一层 " + prev + "）");
                prev = v;
            }
            // 字高 >= 2 texel（远看不得糊成噪点）；灰带宽 >= 40 texel（素阵的「体」靠这片撑着）
            float textInH = (ExtractConstFloat(visual, "FacePlainTextInR1") - ExtractConstFloat(visual, "FacePlainTextInR0")) * TexelPerUnit;
            float textOutH = (ExtractConstFloat(visual, "FacePlainTextOutR1") - ExtractConstFloat(visual, "FacePlainTextOutR0")) * TexelPerUnit;
            Assert.True(textInH >= 2f && textOutH >= 2f, "素阵字弧字高低于 2 texel 底限");
            float bandTx = (ExtractConstFloat(visual, "FacePlainBandR1") - ExtractConstFloat(visual, "FacePlainBandR0")) * TexelPerUnit;
            Assert.InRange(bandTx, 40f, 70f);
            // 本族自建两档 alpha（灰带 0.35 / 主线 1.00）+ 灰带必须比主线淡（否则读成实底旧雕花）；
            // 第三档「字弧 0.70」不在本族自建（下面按真源锁）
            Assert.InRange(ExtractConstFloat(visual, "FacePlainAlphaBand"), 0.20f, 0.50f);
            Assert.InRange(ExtractConstFloat(visual, "FacePlainAlphaMain"), 0.99f, 1.01f);
            Assert.True(ExtractConstFloat(visual, "FacePlainAlphaBand") < ExtractConstFloat(visual, "FacePlainAlphaMain"));
            // 锐线仍按 texel 定宽（2.4 texel，>= 2 texel 底限），发丝线 >= 1.5 texel
            Assert.InRange(ExtractConstFloat(visual, "FacePlainLineTexels"), 2f, 4f);
            Assert.InRange(ExtractConstFloat(visual, "FacePlainHairTexels"), 1.5f, 3f);
            // 密度真源在 Core（32 星 + 8 结簇），且合成处引用本族转发常量而非 FaceFull 的 40 内星芒
            string faceCompose = SliceMethodBody(visual, "private static float ComputeFacePlainIntensity(");
            Assert.Contains("FacePlainStarCount", faceCompose);
            Assert.Contains("FacePlainClusterCount", faceCompose);
            Assert.DoesNotContain("FaceFullStarCount", faceCompose);
            Assert.DoesNotContain("FaceFullAnchorCount", faceCompose);
            Assert.Contains("FacePlainStarCount = SoulRingGroundBandRules.StarCount", visual);
            Assert.Contains("FacePlainClusterCount = SoulRingGroundBandRules.AnchorCount", visual);
            // 字弧浓度真源：两条字弧都调 FaceFullRuneArc，α 由它内部的 FaceFullAlphaOrnament 给。
            // 素阵曾自建 FacePlainAlphaOrnament 但全族零消费（假保证），已删；将来要单独调素阵字弧浓淡需先给
            // FaceFullRuneArc 加 α 实参（会动完整版函数体）——属新需求，见 docs/参数契约.md §8.5
            Assert.DoesNotContain("FacePlainAlphaOrnament", visual);
            Assert.Contains("FaceFullRuneArc(r, theta, FacePlainTextInR0, FacePlainTextInR1, FacePlainTextInCells)", faceCompose);
            Assert.Contains("FaceFullRuneArc(r, theta, FacePlainTextOutR0, FacePlainTextOutR1, FacePlainTextOutCells)", faceCompose);
            Assert.Contains("return cov * FaceFullAlphaOrnament;", SliceMethodBody(visual, "private static float FaceFullRuneArc("));
            // 素阵悬浮也「无雾无齿无大锚」：合成里不得出现旧雕花的实底镂空语汇
            foreach (string forbidden in new[] { "GroundFog(", "GroundTeeth(", "GroundAnchors(", "RuneCarve(", "GroundLegacyRuneBase" })
            {
                Assert.DoesNotContain(forbidden, faceCompose);
            }
        }

        // 悬浮淡核心光 + 落地淡核心光：几何走真源、峰值必须比所依附的那一档更淡
        [Fact]
        public void PlainGlowGeometryFollowsTruthSourceAndIsDimmer()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // 悬浮：rim = 外侧锐线（同族内语义对齐，绝不复用旧族 0.778 死值），硬切不碰外字弧
            float rim = ExtractConstFloat(visual, "FacePlainGlowRimCenter");
            Assert.Equal(ExtractConstFloat(visual, "FacePlainOuterLineR"), rim);
            Assert.Equal(0.778f, ExtractConstFloat(visual, "GlowRimCenter"));   // 旧族原值仍在（红线）
            float cut = ExtractConstFloat(visual, "FacePlainGlowHardCut");
            Assert.True(cut > rim && cut < ExtractConstFloat(visual, "FacePlainTextOutR0"),
                "素阵悬浮 glow 硬切必须落在锐线与外字弧之间");
            Assert.InRange(ExtractConstFloat(visual, "FacePlainGlowSigma"), 0.004f, 0.02f);
            // 素阵峰值低于完整版（0.06 < 0.16）：只给年份色一层薄雾，不得读成霓虹
            Assert.True(ExtractConstFloat(visual, "FacePlainGlowPeak") < ExtractConstFloat(visual, "FaceFullGlowPeak"));
            string faceGlow = SliceMethodBody(visual, "private static Texture2D BuildFacePlainGlowTexture(");
            Assert.Contains("ComputeGlowIntensity(r, FacePlainGlowRimCenter, FacePlainGlowSigma,", faceGlow);

            // 落地：rim/σ/hardCut 全量复用 Core 真源（与新版同一几何），只差峰值 0.08 < 0.12
            string groundGlow = SliceMethodBody(visual, "private static Texture2D BuildGroundPlainGlowTexture(");
            Assert.Contains("float rim = SoulRingGroundBandRules.BandCenterNorm", groundGlow);
            Assert.Contains("SoulRingGroundBandRules.GroundGlowSigma(bucket)", groundGlow);
            Assert.Contains("SoulRingGroundBandRules.GroundGlowHardCut(bucket)", groundGlow);
            Assert.Contains("ComputeGlowIntensity(r, rim, sigma, GroundPlainGlowPeak, hardCut)", groundGlow);
            Assert.Contains("dd_soul_ring_ground_plain_glow_b", groundGlow);
            Assert.True(ExtractConstFloat(visual, "GroundPlainGlowPeak") < SoulRingGroundBandRules.GroundGlowPeak,
                "素阵落地核心光必须比新版淡一档（0.08 < 0.12）");
            // 四桶几何仍满足 Core 预算（hardCut < 贴图可见上限 0.995）
            for (int b = 0; b < SoulRingGroundBandRules.BucketCount; b++)
            {
                Assert.True(SoulRingGroundBandRules.GroundGlowHardCut(b) < SoulRingGroundBandRules.TextureOuterLimitNorm);
                Assert.True(SoulRingGroundBandRules.GroundGlowSigma(b) > 0f);
            }
            // 不新写第二套高斯：五参参数化函数是唯一实现
            Assert.Contains("private static float ComputeGlowIntensity(float r, float rimCenter, float sigma, float peak, float hardCut)", visual);
        }

        // ---------- ⑤ 全仓读风格点计数 + cfg 三档候选 ----------

        // 全仓（src/ 递归）读 cfg 风格值的点位必须恰好 6 处，且全部是 ResolveStyle（唯一入口）。
        // 任何新增「自己解析字符串 / 自己读 ConfigEntry」的旁路都会让本条红（同语义两处各写 = 本仓三大断环根因之一）。
        [Fact]
        public void SourceLock_WholeRepoStyleReadersAreExactlySixResolveStyleCalls()
        {
            string srcDir = Path.Combine(RepoRoot(), "src");
            int resolveReads = 0;
            int boolReaderReads = 0;
            int accessorReads = 0;
            int cfgFieldLeaks = 0;
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                if (Path.GetFileName(file) == "SoulRingVisualStyleRules.cs") continue;      // 真源本身
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                resolveReads += Regex.Matches(text, @"SoulRingVisualStyleRules\.ResolveStyle\(").Count;
                // 渲染路径上不得再拿布尔旧入口当风格真源（IsClassic 只是 Core 内的派生便利函数）
                boolReaderReads += Regex.Matches(text, @"SoulRingVisualStyleRules\.IsClassic\(DouluoPlugin").Count;
                // 访问器（RingVisualStyle）之外的文件一律不摸 ConfigEntry 本体：防「绕过访问器直读 cfg」的旁路
                if (Path.GetFileName(file) != "DouluoDalu.cs") cfgFieldLeaks += CountOf(text, "CfgRingVisualStyle");
                else accessorReads += CountOf(text, "CfgRingVisualStyle.Value");
            }
            Assert.Equal(6, resolveReads);        // 4 picker + 2 同步块（SyncOrbitState / SyncFloatUpState）
            Assert.Equal(0, boolReaderReads);
            Assert.Equal(0, cfgFieldLeaks);
            Assert.Equal(2, accessorReads);       // 只在访问器的「判空 + 透传」两处读 Value
        }

        // cfg 侧三档口径：候选表来自 Core（禁第二份字面量列表）、默认新版、描述必须三档都点名。
        [Fact]
        public void HostCfgExposesThreeStyleCandidatesWithThreeWayDescription()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // 候选值 = Core token 表（3 项），宿主侧不得再写一份 "新版/经典/素阵" 字面量数组
            Assert.Contains("new AcceptableValueList<string>(SoulRingVisualStyleRules.Tokens));", plugin);
            Assert.Equal(3, SoulRingVisualStyleRules.Tokens.Length);
            Assert.Empty(Regex.Matches(plugin, @"AcceptableValueList<string>\(\s*new\s+string\[\]"));

            // 默认仍是新版（缺省项排第一），BindLocal 每人自选
            Assert.Contains("CfgRingVisualStyle = BindLocal(\"魂环\", \"显示风格\", SoulRingVisualStyleRules.DefaultToken,", plugin);
            Assert.Equal("新版", SoulRingVisualStyleRules.DefaultToken);

            // 描述要三档口径（只提两套 = 玩家不知道有素阵；本条同时兜住「键身份不变」的口径注释）
            int at = plugin.IndexOf("CfgRingVisualStyle = BindLocal(", StringComparison.Ordinal);
            Assert.True(at > 0);
            string bindCall = plugin.Substring(at, plugin.IndexOf(");\n", at, StringComparison.Ordinal) + 2 - at);
            Assert.Contains("素阵", bindCall);
            Assert.Contains("经典", bindCall);
            Assert.Contains("新版", bindCall);
            Assert.Contains("一整组", bindCall);
            Assert.DoesNotContain("两套一起切换", bindCall);
            Assert.Contains("SoulRingVisualStyleRules.Tokens", bindCall);
        }

        // ---------- 辅助（范式同 tests/SoulRingGroundBandRulesTests.cs：路径靠 [CallerFilePath]） ----------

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

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string SliceMethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "源码里找不到签名（改名/搬走后必须同步更新本源码锁）：" + signature);
            int openBrace = source.IndexOf('{', at);
            string body = SliceBracedBlock(source, openBrace);
            Assert.False(string.IsNullOrEmpty(body), "方法体切不出来（花括号不平衡）：" + signature);
            return body;
        }

        /// <summary>从 openBraceIdx 处的 '{' 按花括号配平切出整块（含首尾括号）；委托 tests/SourceLockKit.cs 单源（跳过字符串/char/注释里的花括号，不再依赖「本方法体内没有带裸花括号的字符串」这种假设）。</summary>
        private static string SliceBracedBlock(string source, int openBraceIdx)
        {
            return SourceLockKit.SliceBracedBlock(source, openBraceIdx);
        }

        private static float ExtractConstFloat(string source, string name)
        {
            Match m = Regex.Match(source, @"\b" + Regex.Escape(name) + @"\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)f?\s*;");
            Assert.True(m.Success, "源码里找不到常量 " + name + "（本源码锁依赖它，改名请同步更新）");
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
