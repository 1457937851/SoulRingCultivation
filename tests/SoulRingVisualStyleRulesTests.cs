using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 魂环「显示风格」切键（尘 2026-12-01 拍板：设置里一个键切两套组合，**悬浮 + 落地一起切**）的四类锁：
    //   ① 值类（Core 纯函数）：风格 token 解析/别名/回落、旧落地族桶宽自带表（逐位等于 git 7ec8d74）；
    //   ② 源码锁 · 选族入口唯一：三个选择器（PickFaceBodyTexture / PickFaceGlowTexture / PickGroundBodyTexture）
    //      是风格判定的唯一读取点，悬浮/浮起/落地全部只经它们；
    //   ③ 源码锁 · 旧族隔离：经典落地族（GroundLegacy*）复用旧桶宽自带表、不读新版预算真源、
    //      没有 glow、缓存与新版互不相干，且新版星芒族与 Core 预算真源零改动；
    //   ④ 源码锁 · 切换生效链路：风格变化让同步块重跑、glow 主纹理与体纹理同帧同块切换、
    //      落地态 glow 渲染器每帧按风格判定（经典=隐藏 / 新版=pose.Lit）；
    //      掉落物盘面也跟随风格（Create 经选择器 + 已存在模型 0.5s 热切）。
    // 为什么图案只能靠读源码：贴图生成在 Unity 层（src/SoulRingVisual.cs），xUnit 只引用 src/Core，跑不了贴图。
    // 本仓范式即「值类断言进 Core、调用点断言读源码」（见 tests/SoulRingGroundBandRulesTests.cs / SoulRingFaceFullPatternTests.cs）。
    public sealed class SoulRingVisualStyleRulesTests
    {
        // ---------- ① 值类：风格 token ----------

        // 第 3 轮升级：两档→**三档**（新版 / 经典 / 素阵），缺省仍是新版。
        // Tokens 数组同时是宿主 AcceptableValueList 的候选源（F1 下拉）与本锁的穷举源：一份表两处用，禁第二份候选表。
        [Fact]
        public void StyleTokens_DefaultIsModernAndAllThreeAreChinese()
        {
            Assert.Equal(SoulRingVisualStyleRules.ModernToken, SoulRingVisualStyleRules.DefaultToken);
            Assert.Equal(3, SoulRingVisualStyleRules.Tokens.Length);
            // F1 下拉顺序：新版在前（缺省项排第一，玩家点开就是当前值），经典次之，素阵末尾（新值只能往后追加）
            Assert.Equal(SoulRingVisualStyleRules.ModernToken, SoulRingVisualStyleRules.Tokens[0]);
            Assert.Equal(SoulRingVisualStyleRules.ClassicToken, SoulRingVisualStyleRules.Tokens[1]);
            Assert.Equal(SoulRingVisualStyleRules.PlainToken, SoulRingVisualStyleRules.Tokens[2]);
            // 键值本身要中文（全中文化：ConfigEntry<enum> 只会在 F1 显示英文成员名，所以选字符串 token）
            foreach (string token in SoulRingVisualStyleRules.Tokens)
            {
                Assert.True(ContainsCjk(token), "风格取值不是中文：" + token);
            }
            // 三档 token 互不相等（合并任何两档就不是「三套组合」了）
            Assert.NotEqual(SoulRingVisualStyleRules.ClassicToken, SoulRingVisualStyleRules.PlainToken);
            // 枚举数值锁：cfg 解析结果 0 新版 / 1 经典 / 2 素阵（新值只准往后追加，插序会让老档的 cfg 数值语义漂位）
            Assert.Equal(0, (int)SoulRingVisualStyleRules.Style.Modern);
            Assert.Equal(1, (int)SoulRingVisualStyleRules.Style.Classic);
            Assert.Equal(2, (int)SoulRingVisualStyleRules.Style.Plain);
            // 未初始化（宿主字段还没绑）与空值必须走缺省
            Assert.Equal(SoulRingVisualStyleRules.ModernToken, SoulRingVisualStyleRules.Normalize(null));
            Assert.Equal(SoulRingVisualStyleRules.ModernToken, SoulRingVisualStyleRules.Normalize(string.Empty));
            Assert.Equal(SoulRingVisualStyleRules.ModernToken, SoulRingVisualStyleRules.Normalize("   "));
        }

        // ResolveStyle 三态穷举：每档自己的 token + 别名都要认得，且**三组别名互不相交**
        //   （相交 = 同一个 cfg 值同时落两档，渲染族会随机漂移）；未知/坏值一律回落新版。
        [Theory]
        [InlineData("新版", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("新", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("modern", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("NEW", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData(" 新版 ", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("经典", SoulRingVisualStyleRules.Style.Classic)]
        [InlineData("经典版", SoulRingVisualStyleRules.Style.Classic)]
        [InlineData("classic", SoulRingVisualStyleRules.Style.Classic)]
        [InlineData("Legacy", SoulRingVisualStyleRules.Style.Classic)]
        [InlineData(" old ", SoulRingVisualStyleRules.Style.Classic)]
        [InlineData("素阵", SoulRingVisualStyleRules.Style.Plain)]
        [InlineData("素", SoulRingVisualStyleRules.Style.Plain)]
        [InlineData("素雅", SoulRingVisualStyleRules.Style.Plain)]
        [InlineData("plain", SoulRingVisualStyleRules.Style.Plain)]
        [InlineData("SUZHEN", SoulRingVisualStyleRules.Style.Plain)]
        // 未知值/坏值一律回落新版（手改 cfg 写坏了绝不能让魂环消失或抛异常）
        [InlineData("", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData(null, SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("古典", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("朴素", SoulRingVisualStyleRules.Style.Modern)]
        [InlineData("新版!!!", SoulRingVisualStyleRules.Style.Modern)]
        public void ResolveStyle_ParsesThreeStylesAndFallsBackToModern(string raw, SoulRingVisualStyleRules.Style expected)
        {
            Assert.Equal(expected, SoulRingVisualStyleRules.ResolveStyle(raw));
            // Normalize 与 ResolveStyle 同口径（日志/探针读到的规范值不会与渲染族背离）：
            //   别名一律被洗成规范 token（"NEW" → "新版"、"classic" → "经典"、坏值 → 缺省「新版」）
            string expectedToken = expected == SoulRingVisualStyleRules.Style.Classic
                ? SoulRingVisualStyleRules.ClassicToken
                : expected == SoulRingVisualStyleRules.Style.Plain
                    ? SoulRingVisualStyleRules.PlainToken
                    : SoulRingVisualStyleRules.ModernToken;
            Assert.Equal(expectedToken, SoulRingVisualStyleRules.Normalize(raw));
            // IsClassic / IsPlain 只是派生便利函数：不得自己再解析一遍字符串（否则一处改别名两处漏）
            Assert.Equal(expected == SoulRingVisualStyleRules.Style.Classic, SoulRingVisualStyleRules.IsClassic(raw));
            Assert.Equal(expected == SoulRingVisualStyleRules.Style.Plain, SoulRingVisualStyleRules.IsPlain(raw));
        }

        // 三组别名互不相交（同值落两档 = 渲染族随机漂移）；且 IsRecognized 与 ResolveStyle 的「认得/回落」口径一致。
        [Fact]
        public void ResolveStyle_AliasSetsAreDisjointAndRecognizedAgrees()
        {
            string[] probe =
            {
                "新版", "新", "modern", "new", "经典", "经典版", "classic", "legacy", "old",
                "素阵", "素", "素雅", "plain", "suzhen", "古典", "朴素", "素雅版", "", "   ", null,
            };
            for (int i = 0; i < probe.Length; i++)
            {
                string raw = probe[i];
                SoulRingVisualStyleRules.Style style = SoulRingVisualStyleRules.ResolveStyle(raw);
                // 三态互斥且穷举：三个判据（新版/经典/素阵）恰好一个为真（同一个 cfg 值不得同时落两档）
                int hits = 0;
                if (style == SoulRingVisualStyleRules.Style.Modern) hits++;
                if (SoulRingVisualStyleRules.IsClassic(raw)) hits++;
                if (SoulRingVisualStyleRules.IsPlain(raw)) hits++;
                Assert.Equal(1, hits);
                // IsPlain 不得误吃近义坏值（「素雅版」不在别名表里 → 回落新版，且不算被认得）
                bool modernFallback = style == SoulRingVisualStyleRules.Style.Modern
                    && !SoulRingVisualStyleRules.ModernToken.Equals((raw ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                    && !"新".Equals(raw) && !"modern".Equals(raw, StringComparison.OrdinalIgnoreCase)
                    && !"new".Equals(raw, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(modernFallback, !SoulRingVisualStyleRules.IsRecognized(raw));
            }
            Assert.False(SoulRingVisualStyleRules.IsRecognized("素雅版"));
            Assert.Equal(SoulRingVisualStyleRules.Style.Modern, SoulRingVisualStyleRules.ResolveStyle("素雅版"));
        }

        [Theory]
        [InlineData("经典", true)]
        [InlineData("经典版", true)]
        [InlineData("classic", true)]
        [InlineData("Legacy", true)]
        [InlineData(" old ", true)]
        [InlineData("新版", false)]
        [InlineData("modern", false)]
        [InlineData("new", false)]
        // 第 3 轮新增：素阵是**第三档**，不是经典（派生判据不得把素阵误当成旧族）
        [InlineData("素阵", false)]
        [InlineData("plain", false)]
        // 未知值/坏值一律回落新版（手改 cfg 写坏了绝不能让魂环消失或抛异常）
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("古典", false)]
        [InlineData("新版!!!", false)]
        public void IsClassic_ParsesTokensAndFallsBackToModern(string raw, bool expected)
        {
            Assert.Equal(expected, SoulRingVisualStyleRules.IsClassic(raw));
            // Normalize 按**解析结果**给规范 token（三态各自洗成自己的 token），不是「非经典就新版」：
            //   第 3 轮新增的素阵在 IsClassic 上为 false，但它的规范值是「素阵」而不是缺省「新版」。
            SoulRingVisualStyleRules.Style style = SoulRingVisualStyleRules.ResolveStyle(raw);
            string token = style == SoulRingVisualStyleRules.Style.Classic ? SoulRingVisualStyleRules.ClassicToken
                : style == SoulRingVisualStyleRules.Style.Plain ? SoulRingVisualStyleRules.PlainToken
                    : SoulRingVisualStyleRules.ModernToken;
            Assert.Equal(token, SoulRingVisualStyleRules.Normalize(raw));
        }

        [Theory]
        [InlineData("素阵", true)]
        [InlineData("素", true)]
        [InlineData("素雅", true)]
        [InlineData("plain", true)]
        [InlineData("suzhen", true)]
        [InlineData("SUZHEN", true)]
        [InlineData(" 素阵 ", true)]
        // 经典与新版都不算素阵（三态不得合并）
        [InlineData("经典", false)]
        [InlineData("新版", false)]
        [InlineData("modern", false)]
        [InlineData("经典版", false)]
        [InlineData("古典", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsPlain_ParsesThirdStyleOnly(string raw, bool expected)
        {
            Assert.Equal(expected, SoulRingVisualStyleRules.IsPlain(raw));
            // 同上：Normalize 跟着解析结果走（素阵档返「素阵」，其余档返各自的规范 token）
            SoulRingVisualStyleRules.Style style = SoulRingVisualStyleRules.ResolveStyle(raw);
            string token = style == SoulRingVisualStyleRules.Style.Classic ? SoulRingVisualStyleRules.ClassicToken
                : style == SoulRingVisualStyleRules.Style.Plain ? SoulRingVisualStyleRules.PlainToken
                    : SoulRingVisualStyleRules.ModernToken;
            Assert.Equal(token, SoulRingVisualStyleRules.Normalize(raw));
        }

        [Theory]
        [InlineData("经典", true)]
        [InlineData("新版", true)]
        [InlineData("素阵", true)]
        [InlineData("素", true)]
        [InlineData("modern", true)]
        [InlineData("CLASSIC", true)]
        [InlineData("plain", true)]
        [InlineData("古典", false)]
        [InlineData("素雅版", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsRecognized_OnlyAcceptsKnownTokensAndAliases(string raw, bool expected)
        {
            Assert.Equal(expected, SoulRingVisualStyleRules.IsRecognized(raw));
        }

        // ---------- ① 值类：旧落地族桶宽自带表 ----------

        // 旧族桶宽逐位等于 git 7ec8d74:src/SoulRingVisual.cs 的 GroundHalfWidth（0.06800/0.04708/0.03221/0.02448）。
        // 这条是本单「复活旧族」的对账锚点：谁把新版 8.8cm 的 0.08800/0.06092/0.04168/0.02850 抄进来，立刻红。
        [Fact]
        public void LegacyHalfWidthTable_MatchesGit7ec8d74Source()
        {
            Assert.Equal(4, SoulRingVisualStyleRules.LegacyBucketCount);
            Assert.Equal(0.06800f, SoulRingVisualStyleRules.LegacyHalfWidthBucket0);
            Assert.Equal(0.04708f, SoulRingVisualStyleRules.LegacyHalfWidthBucket1);
            Assert.Equal(0.03221f, SoulRingVisualStyleRules.LegacyHalfWidthBucket2);
            Assert.Equal(0.02448f, SoulRingVisualStyleRules.LegacyHalfWidthBucket3);

            Assert.Equal(0.06800f, SoulRingVisualStyleRules.LegacyHalfWidthOf(0));
            Assert.Equal(0.04708f, SoulRingVisualStyleRules.LegacyHalfWidthOf(1));
            Assert.Equal(0.03221f, SoulRingVisualStyleRules.LegacyHalfWidthOf(2));
            Assert.Equal(0.02448f, SoulRingVisualStyleRules.LegacyHalfWidthOf(3));

            // 越界桶语义：钳回最近合法桶（与新版 HalfWidthOf 的 D4 返修同口径），不返回 0 宽度、不抛异常
            Assert.Equal(SoulRingVisualStyleRules.LegacyHalfWidthOf(0), SoulRingVisualStyleRules.LegacyHalfWidthOf(-1));
            Assert.Equal(SoulRingVisualStyleRules.LegacyHalfWidthOf(0), SoulRingVisualStyleRules.LegacyHalfWidthOf(int.MinValue));
            Assert.Equal(SoulRingVisualStyleRules.LegacyHalfWidthOf(3), SoulRingVisualStyleRules.LegacyHalfWidthOf(99));
            Assert.Equal(SoulRingVisualStyleRules.LegacyHalfWidthOf(3), SoulRingVisualStyleRules.LegacyHalfWidthOf(int.MaxValue));

            // 旧族与新版是两套规格：任一桶宽都不许相等（相等说明有人把两代合并了）
            for (int b = 0; b < SoulRingVisualStyleRules.LegacyBucketCount; b++)
            {
                Assert.NotEqual(SoulRingGroundBandRules.HalfWidthOf(b), SoulRingVisualStyleRules.LegacyHalfWidthOf(b));
            }
        }

        // 旧表的自洽性：四个桶宽都是「按桶内最大环反算的 6.8cm 定宽方案」——
        // W = 2w·R_max/0.90 必须都落到 68.0mm（±0.2mm）。抄错一位小数、取错桶内最大环，这条立刻红。
        [Fact]
        public void LegacyHalfWidthTable_HitsSixtyEightMillimetreBandOnEveryBucketMaxRing()
        {
            for (int b = 0; b < SoulRingVisualStyleRules.LegacyBucketCount; b++)
            {
                float rMax = SoulRingGroundBandRules.BucketMaxRadius(b);
                float width = SoulRingGroundBandRules.WorldBandWidth(SoulRingVisualStyleRules.LegacyHalfWidthOf(b), rMax);
                Assert.InRange(width, 0.0678f, 0.0682f);
            }

            // 分桶两代一致（旧实现 i<=0 / i<=2 / i<=5 / i>=6）：旧族转发 BucketOf，不另写第二份分桶表
            for (int i = 0; i < SoulRingGroundBandRules.RingCount; i++)
            {
                Assert.Equal(SoulRingGroundBandRules.BucketOf(i), SoulRingVisualStyleRules.LegacyBucketOf(i));
            }
            Assert.Equal(0, SoulRingVisualStyleRules.LegacyBucketOf(-5));
            Assert.Equal(3, SoulRingVisualStyleRules.LegacyBucketOf(99));
        }

        // ---------- ② 源码锁：选族入口唯一 ----------

        // 三态升级（第 3 轮）后的入口锁：四个选择器（多了一个 PickGroundGlowTexture）均以 Core **唯一判定入口**
        //   ResolveStyle 选族，并且全仓只能有 6 处读风格（4 picker + 2 同步块）；
        //   旧的布尔入口 IsClassic 不得再出现在选族路径上（布尔只能区分「经典/非经典」，新版↔素阵会平股）。
        [Fact]
        public void SourceLock_ThreeSelectorsAreTheOnlyStyleReaders()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");

            // 四个选择器都在，且都以 Core 纯函数判风格（不是各自读 cfg 字符串自己解析）
            foreach (string sig in new[]
            {
                "public static Texture2D PickFaceBodyTexture(",
                "public static Texture2D PickFaceGlowTexture(",
                "public static Texture2D PickGroundBodyTexture(",
                "public static Texture2D PickGroundGlowTexture(",
            })
            {
                string body = SliceMethodBody(visual, sig);
                Assert.Contains("SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle)", body);
                Assert.DoesNotContain("SoulRingVisualStyleRules.IsClassic(", body);
            }

            // 面纹选择器的三条分支：经典 → 旧面纹族；素阵 → FacePlain 族；新版 → FaceFull 族
            string pickFace = SliceMethodBody(visual, "public static Texture2D PickFaceBodyTexture(");
            Assert.Contains("Style.Classic: return GetOrCreateBodyTexture(0)", pickFace);
            Assert.Contains("Style.Plain: return GetOrCreateFacePlainBodyTexture()", pickFace);
            Assert.Contains("default: return GetOrCreateFaceFullBodyTexture()", pickFace);

            // 落地选择器的三条分支：经典 → 旧雕花族；素阵 → 素阵族；新版 → 星芒族
            string pickGround = SliceMethodBody(visual, "public static Texture2D PickGroundBodyTexture(");
            Assert.Contains("Style.Classic: return GetOrCreateGroundLegacyBodyTexture(ringIndex)", pickGround);
            Assert.Contains("Style.Plain: return GetOrCreateGroundPlainBodyTexture(ringIndex)", pickGround);
            Assert.Contains("default: return GetOrCreateGroundBodyTexture(ringIndex)", pickGround);

            // 落地 glow 选择器：经典必须返 null（旧族根上没有 glow），其余两档各自取自己的 4 桶族
            string pickGroundGlow = SliceMethodBody(visual, "public static Texture2D PickGroundGlowTexture(");
            Assert.Contains("Style.Classic: return null", pickGroundGlow);
            Assert.Contains("Style.Plain: return GetOrCreateGroundPlainGlowTexture(ringIndex)", pickGroundGlow);
            Assert.Contains("default: return GetOrCreateGroundGlowTexture(ringIndex)", pickGroundGlow);

            // ★ 风格 token 的解析只允许出现在这些位置：4 个选择器 + 2 个同步块（SyncOrbitState / SyncFloatUpState）。
            //   别处再写一次 = 同语义两处各写（本仓三大断环根因之一），多一处/少一处都会让本断言变红。
            Assert.Equal(6, Regex.Matches(visual, @"SoulRingVisualStyleRules\.ResolveStyle\(").Count);
            // 全仓不再走布尔旧入口（IsClassic 仍是 Core 的合法派生函数，只是 Unity 层不得再拿它当风格真源）
            Assert.Empty(Regex.Matches(visual, @"SoulRingVisualStyleRules\.IsClassic\("));
            // 落地/悬浮同步块自身也判一次风格（用于 glow 显隐与「风格变了就重跑」），但只调用 Core 纯函数、不自己比字符串
            Assert.DoesNotContain("== \"经典\"", visual);
            Assert.DoesNotContain("== \"新版\"", visual);
            Assert.DoesNotContain("== \"素阵\"", visual);
            Assert.DoesNotContain("DouluoPlugin.CfgRingVisualStyle.Value", visual);
        }

        // ---------- ③ 源码锁：旧族隔离 ----------

        [Fact]
        public void SourceLock_LegacyGroundFamilyIsIsolatedFromNewSpecTruth()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string core = ReadSource("src", "Core", "SoulRingGroundBandRules.cs");

            // 独立缓存：与新版 s_groundBodyTexByBucket 互不相干
            Assert.Contains("private static readonly Texture2D[] s_groundLegacyBodyTexByBucket = new Texture2D[4];", visual);
            string getLegacy = SliceMethodBody(visual, "public static Texture2D GetOrCreateGroundLegacyBodyTexture(int ringIndex)");
            Assert.Contains("s_groundLegacyBodyTexByBucket", getLegacy);
            Assert.DoesNotContain("s_groundBodyTexByBucket", getLegacy);
            Assert.Contains("BuildGroundLegacyBodyTexture(bucket)", getLegacy);

            // 旧族贴图：桶宽走自带表，禁止转发新版预算真源；贴图外缘跳过窗仍按 0.90 带心
            string build = SliceMethodBody(visual, "private static Texture2D BuildGroundLegacyBodyTexture(int bucket)");
            Assert.Contains("float w = SoulRingVisualStyleRules.LegacyHalfWidthOf(bucket);", build);
            Assert.DoesNotContain("SoulRingGroundBandRules", build);
            Assert.DoesNotContain("GroundHalfWidth(", build);
            Assert.Contains("dd_soul_ring_ground_legacy_b", build);
            Assert.Contains("ComputeGroundLegacyIntensity(nu, theta, bucket) * GroundSlotCut(nu)", build);
            Assert.Contains("float skipLow = GroundBandCenterNorm - w - 0.006f;", build);

            // 旧族图案 = 旧四层配方（内侧主圆线 + 外沿护边 + 单排符文刻纹 + 16 小节点），
            // 不得混入新版星芒族的语汇（雾/硬边细线/星芒/大锚），否则「经典」就名不副实
            string compose = SliceMethodBody(visual, "private static float ComputeGroundLegacyIntensity(");
            Assert.Contains("SmoothBandU(nu, -0.90f, -0.38f, 0.03f)", compose);
            Assert.Contains("SmoothBandU(nu, 0.76f, 0.94f, 0.02f)", compose);
            Assert.Contains("SmoothBandU(nu, -0.32f, 0.72f, 0.02f)", compose);
            Assert.Contains("GroundLegacyRuneCarve(nu, theta, bucket)", compose);
            Assert.Contains("GroundLegacyNodes(nu, theta)", compose);
            foreach (string newVocabulary in new[] { "HardLineU(", "GroundFog(", "GroundStars(", "GroundTeeth(", "GroundAnchors(" })
            {
                Assert.DoesNotContain(newVocabulary, compose);
            }

            // 旧族刻纹：径向宽度补偿与扇区常量都自带（不借 FaceRuneSectors，避免面纹族改扇区数牵连旧族）
            string carve = SliceMethodBody(visual, "private static float GroundLegacyRuneCarve(float nu, float theta, int bucket)");
            Assert.Contains("GroundLegacyRuneSectors", carve);
            Assert.DoesNotContain("FaceRuneSectors", carve);
            string sector = SliceMethodBody(visual, "private static float GroundLegacySectorCarve(int idx, float nu, float dAng, int bucket)");
            Assert.Contains("SoulRingVisualStyleRules.LegacyHalfWidthOf(0)", sector);
            Assert.DoesNotContain("SoulRingGroundBandRules", sector);

            // 旧族没有 glow：不建 glow 缓存、不建 glow 贴图（经典落地态的 glow 由渲染器按风格隐藏）
            Assert.DoesNotContain("GroundLegacyGlow", visual);
            Assert.DoesNotContain("s_groundLegacyGlowTexByBucket", visual);

            // 旧族只增不改：新版预算真源（Core）里一个 Legacy 字样都不许有
            Assert.DoesNotContain("Legacy", core);
            // 新版星芒族仍是自己的桶宽转发（没被旧族反向污染）
            string halfWidth = SliceMethodBody(visual, "private static float GroundHalfWidth(int bucket)");
            Assert.Contains("SoulRingGroundBandRules.HalfWidthOf(bucket)", halfWidth);
        }

        // ---------- ④ 源码锁：切换生效链路 ----------

        // 三态升级（第 3 轮）后的生效链路锁：同步块进入条件必须比较**三态 int**（不能比较布尔，
        //   否则新版↔素阵两档在布尔上同为 false，切风格不会重跑 → 拿着上一档的贴图族），
        //   并且落地 glow 必须经 PickGroundGlowTexture 取（不在此处再写一份「经典=null」的三元分流）。
        [Fact]
        public void SourceLock_OrbitSyncRerunsOnStyleChangeAndSwitchesGlowInSameBlock()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string sync = SliceMethodBody(visual, "private void SyncOrbitState(");

            // 风格每帧现读（cfg 无热重载，但 Value 是现读的 → F1 改完下一帧即生效），且走 Core 唯一入口 ResolveStyle
            Assert.Contains("int style = (int)SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle);", sync);
            Assert.Contains("bool classicStyle = style == (int)SoulRingVisualStyleRules.Style.Classic;", sync);
            // 记录上次同步的风格（三态 int）：cfg 一改，本条件成立 → 同步块重跑（等价于「重置 _textureSynced」，
            // 而且能重复触发：F1 里反复横跳也每次都会重跑）
            Assert.Contains("private int _syncedStyle;", visual);
            // 旧的布尔快照字段已随三态升级退役（它存不住三档，且写而不读 = 「写了没人调」根因）
            Assert.DoesNotContain("_syncedClassicStyle", visual);
            int gate = sync.IndexOf("if (!_textureSynced || wantGround != GroundMode || style != _syncedStyle)", StringComparison.Ordinal);
            Assert.True(gate > 0, "同步块的进入条件必须包含**三态**风格比较（否则切风格不换贴图）");
            string block = SliceBracedBlock(sync, sync.IndexOf('{', gate));
            Assert.False(string.IsNullOrEmpty(block));

            // ★ 体纹理与 glow 主纹理必须在**同一个 if 块内**（错帧会把 rim 留在 0.778/0.90=0.864R 处）
            Assert.Contains("_bodyMaterial.mainTexture = tex;", block);
            Assert.Contains("_glowMaterial.mainTexture = glowTex;", block);
            Assert.Contains("_syncedStyle = style;", block);
            // 体纹理两个分支只经选择器取（不直接抓某族的缓存函数）
            Assert.Contains("SoulRingVisual.PickGroundBodyTexture(RingIndex)", block);
            Assert.Contains("SoulRingVisual.PickFaceBodyTexture()", block);
            Assert.Contains("SoulRingVisual.PickFaceGlowTexture()", block);
            // 落地 glow 也只经选择器取（经典=null / 素阵=0.08 / 新版=0.12 的分流只发生在 picker 里）
            Assert.Contains("SoulRingVisual.PickGroundGlowTexture(RingIndex)", block);
            Assert.DoesNotContain("GetOrCreateGroundGlowTexture", block);
            Assert.DoesNotContain("classicStyle ? null", block);

            // ★ 落地态 glow 渲染器每帧按当前风格重新判定：经典=隐藏、新版/素阵=pose.Lit
            Assert.Contains("if (_glowRenderer != null) _glowRenderer.enabled = pose.Lit && !(wantGround && classicStyle);", sync);
            Assert.Contains("if (_bodyRenderer != null) _bodyRenderer.enabled = pose.Lit;", sync);

            // 浮起态（永远是面纹）同样按风格重算，否则浮起中切风格会挂着另一族的面纹贴图
            string floatSync = SliceMethodBody(visual, "private void SyncFloatUpState(");
            Assert.Contains("int style = (int)SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle);", floatSync);
            Assert.Contains("|| style != _syncedStyle)", floatSync);
            Assert.Contains("SoulRingVisual.PickFaceBodyTexture()", floatSync);
            Assert.Contains("SoulRingVisual.PickFaceGlowTexture()", floatSync);
            Assert.Contains("_syncedStyle = style;", floatSync);
            // 浮起块不得再直接抓地面族贴图（旧写法 _glowTexGround 的快照缓存已整体退役）
            Assert.DoesNotContain("_glowTexGround", visual);
            Assert.DoesNotContain("_bodyTexGround", visual);
            Assert.DoesNotContain("_glowTexFace", visual);
            Assert.DoesNotContain("_bodyTexFace", visual);

            // ★ 掉落物热切不在控制器上（掉落物模型不带演出控制器），只由装饰器巡检调 RefreshFaceStyleOnModel；
            //   控制器里不得出现该调用（避免两套热切互为竞争）
            Assert.DoesNotContain("RefreshFaceStyleOnModel", sync);
            Assert.DoesNotContain("RefreshFaceStyleOnModel", floatSync);
        }

        // ★ 掉落物盘面跟随显示风格（2026-12-01 第 2 轮尘拍板，推翻上一单「掉落物恒旧面纹」的保护线）：
        // Create 必须经选择器取面纹族贴图，不得再直取旧族缓存；且旧族函数体仍零改动（经典风格还在用）。
        [Fact]
        public void SourceLock_DropItemPathFollowsStyleSelector()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string ringItem = ReadSource("src", "RingItemVisual.cs");

            Assert.Contains("SoulRingVisual.Create(year, 0.70f)", ringItem);

            string createBlock = SliceMethodBody(visual,
                "public static GameObject Create(Color bodyColor, Color glowColor, float radius, int ringIndex)");
            // 反转后的语义：必须经选择器（风格判定的唯一入口），不得直取任一族的缓存
            Assert.Contains("PickFaceBodyTexture()", createBlock);
            Assert.Contains("PickFaceGlowTexture()", createBlock);
            Assert.DoesNotContain("GetOrCreateBodyTexture(", createBlock);
            Assert.DoesNotContain("GetOrCreateGlowTexture(", createBlock);
            Assert.DoesNotContain("GetOrCreateFaceFull", createBlock);
            Assert.DoesNotContain("GroundLegacy", createBlock);
            // Create 不直判风格（判定仍只发生在选择器里，防「同语义两处各写」）
            Assert.DoesNotContain("SoulRingVisualStyleRules.IsClassic", createBlock);
            Assert.Contains("CreateBodyMaterial(bodyColor, PickFaceBodyTexture())", createBlock);
            Assert.Contains("CreateGlowMaterial(glowColor, PickFaceGlowTexture())", createBlock);

            // 旧面纹族函数体零改动（经典风格仍用它，逐像素不变的锚点）
            Assert.Contains("ComputeBodyIntensity(r, theta)", SliceMethodBody(visual, "private static Texture2D BuildFaceBodyTexture("));
            Assert.Contains("ComputeGlowIntensity(r, GlowRimCenter, GlowRimSigma, GlowRimPeak, GlowHardCutR)",
                SliceMethodBody(visual, "private static Texture2D BuildFaceGlowTexture("));
        }

        // ★ 已存在的掉落盘必须能热切换（不用重掉一颗）：装饰器 0.5s 巡检里调热切入口，
        //   热切入口只碰 starburst / glow 两张盘面贴图，不碰本体 torus 材质、年份文字、万年光晕。
        [Fact]
        public void SourceLock_ExistingDropModelsRefreshOnStyleChange()
        {
            string visual = ReadSource("src", "SoulRingVisual.cs");
            string ringItem = ReadSource("src", "RingItemVisual.cs");

            string refresh = SliceMethodBody(visual, "public static bool RefreshFaceStyleOnModel(GameObject modelRoot)");
            Assert.Contains("FindChildRenderer(root, \"starburst\")", refresh);
            Assert.Contains("FindChildRenderer(root, \"glow\")", refresh);
            Assert.Contains("PickFaceBodyTexture()", refresh);
            Assert.Contains("PickFaceGlowTexture()", refresh);
            // 不碰本体 torus（attach/model）、不碰年份文字、不碰万年光晕子节点
            Assert.DoesNotContain("dd_soul_ring_body_glow", refresh);
            Assert.DoesNotContain("CreateYearLabel", refresh);
            Assert.DoesNotContain("attach/model", refresh);
            string apply = SliceMethodBody(visual, "private static bool ApplyMainTexture(MeshRenderer renderer, Texture2D tex)");
            Assert.Contains("mat.mainTexture == tex", apply);   // 幂等：同族直接返回
            Assert.Contains("mat.mainTexture = tex;", apply);
            Assert.Contains("mat.SetTexture(\"_MainTex\", tex);", apply);

            // 装饰器巡检：热切必须在「模型已存在 → continue」之前、建盘之前（已存在的盘每轮都要刷）
            int applyOnce = ringItem.IndexOf("DdRingItemBodyVisual.ApplyOnce(it);", StringComparison.Ordinal);
            int refreshCall = ringItem.IndexOf("SoulRingVisual.RefreshFaceStyleOnModel(ringModel.gameObject);", StringComparison.Ordinal);
            int createCall = ringItem.IndexOf("SoulRingVisual.Create(year, 0.70f)", StringComparison.Ordinal);
            Assert.True(applyOnce > 0 && refreshCall > applyOnce, "热切必须写在 0.5s 巡检里、且在 ApplyOnce 之后");
            Assert.True(createCall > refreshCall, "热切必须在建盘分支之前（已存在的盘每轮都要刷）");
            Assert.Contains("s_next = Time.time + 0.5f;", ringItem);   // 同一 0.5s 周期，没有第二套定时器
        }

        // ---------- ④ 源码锁：cfg 注册（BindLocal + 中文键名 + 下拉候选 + 默认新版） ----------

        [Fact]
        public void SourceLock_HostBindsStyleAsLocalChoiceWithModernDefault()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // BindLocal（每人自选自看，不是房主规则锁）+ 中文节/键名 + 取值走 Core 常量（不写字面量第二份）
            Assert.Contains("CfgRingVisualStyle = BindLocal(\"魂环\", \"显示风格\", SoulRingVisualStyleRules.DefaultToken,", plugin);
            // 候选值列表 = Core 里的 token 表（F1 渲染成下拉，玩家不用手打中文）
            Assert.Contains("new AcceptableValueList<string>(SoulRingVisualStyleRules.Tokens));", plugin);
            Assert.Contains("public static ConfigEntry<string> CfgRingVisualStyle;", plugin);

            // 带候选值的重载必须是本地键（IsAdminOnly = false），否则会变成房主锁、联机压别人的显示风格
            string overload = SliceMethodBody(plugin,
                "private ConfigEntry<T> BindLocal<T>(string section, string key, T defaultValue, string desc, AcceptableValueBase acceptableValues)");
            Assert.Contains("new ConfigDescription(desc, acceptableValues, new ConfigurationManagerAttributes { IsAdminOnly = false })", overload);

            // 访问器：未绑/空值回落缺省，原值透传（判定收口在 Core.IsClassic，宿主不自己比字符串）
            string accessor = SliceMethodBody(plugin, "public static string RingVisualStyle");
            Assert.Contains("CfgRingVisualStyle == null", accessor);
            Assert.Contains("SoulRingVisualStyleRules.DefaultToken", accessor);
            Assert.Contains("CfgRingVisualStyle.Value", accessor);
            Assert.DoesNotContain("\"经典\"", accessor);
        }

        // P3-2（尘拍板）：IsRecognized 类头注释承诺的「宿主可用于玩家写错了的提示」必须兑现——
        // 启动路径对「手改 cfg 写错显示风格值」打警告；识别值静默，只对未识别值打。
        [Fact]
        public void SourceLock_StartupWarnsOnUnrecognizedStyleValue()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // 警告必须紧跟显示风格绑定（启动单点，识别值静默——不是无条件每次启动刷日志）
            int bindEnd = plugin.IndexOf("new AcceptableValueList<string>(SoulRingVisualStyleRules.Tokens));", StringComparison.Ordinal);
            Assert.True(bindEnd >= 0, "显示风格绑定语句不存在（键名/绑定方式改动后必须同步本锁）");
            int guard = plugin.IndexOf("if (!SoulRingVisualStyleRules.IsRecognized(DouluoPlugin.RingVisualStyle))", bindEnd, StringComparison.Ordinal);
            Assert.True(guard > bindEnd, "启动警告必须紧跟显示风格绑定，且包着 IsRecognized 判定（未识别值才打）");

            // 警告块里必须真打日志（不能写而不调），提示给中文 + 三档建议值（新版/经典/素阵），玩家才看得懂写错在哪
            string block = SliceBracedBlock(plugin, plugin.IndexOf('{', guard));
            Assert.False(string.IsNullOrEmpty(block), "启动警告的 if 块切不出来（花括号不平衡）");
            Assert.Contains("Log.LogWarning(", block);
            Assert.Contains("[魂环] 显示风格值无法识别", block);
            Assert.Contains("新版 / 经典 / 素阵", block);
        }

        [Fact]
        public void MappingTable_HasRingVisualStyleEntry()
        {
            ConfigLocalizationMapping found = null;
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (mapping.NewSection == "魂环" && mapping.NewKey == "显示风格") found = mapping;
            }
            Assert.NotNull(found);
            // 新增键没有真实旧键可搬：给一个从未用过的占位旧键，老 cfg 里必然查不到 → 判定第一分支为假 → 不搬不动
            Assert.Equal("Rings", found.OldSection);
            Assert.Equal("VisualStyle", found.OldKey);
            // 旧 cfg 快照里不存在该旧键 → 迁移判定必须是 None（既不清旧键也不动新键）
            Assert.Equal(ConfigKeyMigrateAction.None, ConfigLocalizationRules.Decide(false, false));
        }

        // ---------- 辅助（范式同 tests/SoulRingGroundBandRulesTests.cs：路径靠 [CallerFilePath]） ----------

        private static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (c >= '\u4e00' && c <= '\u9fff') return true;
            }
            return false;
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
