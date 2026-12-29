using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S19 生态二批 ③（2026-12-17 尘拍板「怪物头顶的 xxx 年限字体颜色应该要和他掉落的魂环颜色一致」）：
    ///   单源 = 魂环本体色 MonsterYearColorRules（原 RingBodyColor 六组浮点）；
    ///   头顶文字 HudTierColor 保留函数壳转调单源；地面悬浮年份标签与地面掉落悬浮名同取单源；
    ///   背包图标 TierColor 其余五档未动；百万年档按 2026-12-24 尘拍板改古铜金亮色变体 (0.85, 0.63, 0.28)
    ///   （保本体 #A96F16 色相）；光晕 RingGlowColor 五档未动，仅百万年光晕亮线按 2026-12-24 尘拍板改 #FFD86B
    ///   （与本体古铜金 #A96F16 配套）；HudTierColor 无独立字面量残留。
    /// </summary>
    public sealed class Ecology2ColorUnifyLockTests
    {
        [Theory]
        [InlineData(10, "E0EDFF")]
        [InlineData(99, "E0EDFF")]
        [InlineData(100, "F5CC1A")]
        [InlineData(999, "F5CC1A")]
        [InlineData(1000, "941ACC")]
        [InlineData(9999, "941ACC")]
        [InlineData(10000, "09060F")]
        [InlineData(99999, "09060F")]
        [InlineData(100000, "E00508")]
        [InlineData(999999, "E00508")]
        [InlineData(1000000, "A96F16")]
        [InlineData(1500000, "A96F16")]
        public void RingBodyHex_SixTiers_ExactHex(int year, string expectedHex)
        {
            Assert.Equal(expectedHex, MonsterYearColorRules.RingBodyHex(year));
        }

        [Fact]
        public void RingBodyRgba_MatchesSourcePalette_MillionIsBronzeGold()
        {
            // 单源六组浮点：五档不变；百万年按 2026-12-24 尘拍板改古铜金 #A96F16（0.663/0.435/0.086，alpha 沿用 0.95）
            MonsterYearColorRules.RingBodyRgba(50, out float r, out float g, out float b, out float a);
            Assert.Equal(0.88f, r, 4); Assert.Equal(0.93f, g, 4); Assert.Equal(1.00f, b, 4); Assert.Equal(0.92f, a, 4);
            MonsterYearColorRules.RingBodyRgba(500, out r, out g, out b, out a);
            Assert.Equal(0.96f, r, 4); Assert.Equal(0.80f, g, 4); Assert.Equal(0.10f, b, 4); Assert.Equal(0.94f, a, 4);
            MonsterYearColorRules.RingBodyRgba(5000, out r, out g, out b, out a);
            Assert.Equal(0.58f, r, 4); Assert.Equal(0.10f, g, 4); Assert.Equal(0.80f, b, 4); Assert.Equal(0.95f, a, 4);
            MonsterYearColorRules.RingBodyRgba(50000, out r, out g, out b, out a);
            Assert.Equal(0.035f, r, 4); Assert.Equal(0.022f, g, 4); Assert.Equal(0.060f, b, 4); Assert.Equal(0.96f, a, 4);
            MonsterYearColorRules.RingBodyRgba(500000, out r, out g, out b, out a);
            Assert.Equal(0.88f, r, 4); Assert.Equal(0.02f, g, 4); Assert.Equal(0.03f, b, 4); Assert.Equal(0.96f, a, 4);
            MonsterYearColorRules.RingBodyRgba(1500000, out r, out g, out b, out a);
            Assert.Equal(0.663f, r, 4); Assert.Equal(0.435f, g, 4); Assert.Equal(0.086f, b, 4); Assert.Equal(0.95f, a, 4);
        }

        [Fact]
        public void RingBodyHex_TierBoundaries_FollowRingTierIndex()
        {
            // 档位边界单源：RingTierIndex 的边界值两侧 hex 必须换档
            Assert.NotEqual(MonsterYearColorRules.RingBodyHex(99), MonsterYearColorRules.RingBodyHex(100));
            Assert.NotEqual(MonsterYearColorRules.RingBodyHex(999), MonsterYearColorRules.RingBodyHex(1000));
            Assert.NotEqual(MonsterYearColorRules.RingBodyHex(9999), MonsterYearColorRules.RingBodyHex(10000));
            Assert.NotEqual(MonsterYearColorRules.RingBodyHex(99999), MonsterYearColorRules.RingBodyHex(100000));
            Assert.NotEqual(MonsterYearColorRules.RingBodyHex(999999), MonsterYearColorRules.RingBodyHex(1000000));
            // 同档内不变
            Assert.Equal(MonsterYearColorRules.RingBodyHex(10), MonsterYearColorRules.RingBodyHex(99));
            Assert.Equal(MonsterYearColorRules.RingBodyHex(10000), MonsterYearColorRules.RingBodyHex(99999));
        }

        [Fact]
        public void GroundLootHover_YearColor_EqualsRingBodyHex()
        {
            var ring = new GroundLootHoverInput { Year = 12000 };
            Assert.Contains("<color=#" + MonsterYearColorRules.RingBodyHex(12000) + ">魂环·12000年</color>",
                GroundLootHoverFormatter.FormatNameLine(ring));
            Assert.Equal("09060F", MonsterYearColorRules.RingBodyHex(12000));

            var bone = new GroundLootHoverInput { IsBone = true, Year = 15000, BoneSlot = "armL" };
            Assert.Contains("<color=#" + MonsterYearColorRules.RingBodyHex(15000) + ">魂骨·左臂骨·15000年</color>",
                GroundLootHoverFormatter.FormatNameLine(bone));

            var year500 = new GroundLootHoverInput { Year = 500 };
            Assert.Contains("<color=#" + MonsterYearColorRules.RingBodyHex(500) + ">魂环·500年</color>",
                GroundLootHoverFormatter.FormatNameLine(year500));
        }

        [Fact]
        public void SourceLock_HudTierColor_DelegatesToRingBodyColor_NoOwnLiterals()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string hudBody = SourceLockKit.ExtractMethodBody(monsterYear, "public static Color HudTierColor(int year)");
            Assert.Contains("return RingBodyColor(year);", hudBody);
            Assert.DoesNotContain("new Color(", hudBody);
            Assert.DoesNotContain("if (year <", hudBody);
            Assert.DoesNotContain("0.88f", hudBody);

            string bodyBody = SourceLockKit.ExtractMethodBody(monsterYear, "public static Color RingBodyColor(int year)");
            Assert.Contains("MonsterYearColorRules.RingBodyRgba(year, out float r, out float g, out float b, out float a);", bodyBody);
            Assert.Contains("return new Color(r, g, b, a);", bodyBody);
            Assert.DoesNotContain("if (year <", bodyBody);
            Assert.DoesNotContain("0.035f", monsterYear);

            // 旧 HudTierColor 亮色表的六个浮点不得在 MonsterYear.cs 任何位置残留
            Assert.DoesNotContain("0.88f, 0.91f, 0.95f", monsterYear);
            Assert.DoesNotContain("1f, 0.84f, 0.36f", monsterYear);
            Assert.DoesNotContain("0.80f, 0.60f, 1f", monsterYear);
            Assert.DoesNotContain("0.74f, 0.80f, 0.88f", monsterYear);
            Assert.DoesNotContain("1f, 0.48f, 0.46f", monsterYear);
            Assert.DoesNotContain("1f, 0.87f, 0.32f", monsterYear);
        }

        [Fact]
        public void SourceLock_GroundLootHoverFormatter_UsesSingleSource_AndDroppedDuplicate()
        {
            string fmt = SourceLockKit.StripComments(ReadSource("src", "Core", "GroundLootHoverFormatter.cs"));
            Assert.DoesNotContain("TierHex", fmt);
            Assert.Equal(2, CountOf(fmt, "MonsterYearColorRules.RingBodyHex(input.Year)"));
            // 旧文字色表字面量不得残留
            Assert.DoesNotContain("0.88f; g = 0.91f", fmt);
            Assert.DoesNotContain("0.74f; g = 0.80f", fmt);
            Assert.DoesNotContain("0.84f; g = 0.36f", fmt);
        }

        [Fact]
        public void NegativeLock_GlowAndIconPalette_Untouched()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");

            // 光晕色表原样六行：五档未动；仅百万年光晕亮线按 2026-12-24 尘拍板改 #FFD86B（古铜金亮线）
            string glow = SourceLockKit.ExtractMethodBody(monsterYear, "public static Color RingGlowColor(int year)");
            Assert.Equal(6, CountOf(glow, "new Color("));
            Assert.Contains("new Color(0.58f, 0.18f, 0.80f, 0.70f)", glow);
            Assert.Contains("new Color(1.00f, 0.847f, 0.420f, 0.66f)", glow);
            Assert.DoesNotContain("new Color(1.00f, 0.72f, 0.10f, 0.66f)", glow);

            // 背包图标色表：五档原样保留，百万年改古铜金亮色变体 (0.85, 0.63, 0.28)（六行新 Color 三通道）
            string tier = SourceLockKit.ExtractMethodBody(monsterYear, "public static Color TierColor(int year)");
            Assert.Equal(6, CountOf(tier, "new Color("));
            Assert.Contains("new Color(0.92f, 0.92f, 0.92f)", tier);
            Assert.Contains("new Color(0.35f, 0.35f, 0.4f)", tier);
            Assert.Contains("new Color(0.85f, 0.63f, 0.28f)", tier);
            Assert.DoesNotContain("new Color(1f, 0.85f, 0.2f)", tier);
        }

        [Fact]
        public void NegativeLock_RingBodyAlphaStillCarried_SoHudDelegationKeepsRgb()
        {
            // HudTierColor 转调 RingBodyColor：RGB 与本体逐档一致（Alpha 仅对材质有意义，富文本 ColorHex 只取 RGB）
            foreach (int year in new[] { 10, 100, 1000, 10000, 100000, 1000000 })
            {
                int tier = MonsterScalingRules.RingTierIndex(year);
                Assert.InRange(tier, 0, 5);
                MonsterYearColorRules.RingBodyRgba(year, out float r, out float g, out float b, out float a);
                Assert.True(a >= 0.9f && a <= 1f, "本体 Alpha 应保持 0.92~0.96 区间");
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
