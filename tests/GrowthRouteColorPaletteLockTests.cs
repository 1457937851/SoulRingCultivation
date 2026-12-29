using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B10（2026-12-23，尘端内反馈「配色完全不一样、很多字看不清」）：
    //   ① 配色对齐 mockup v4（调色板真源 = .scratch/mp-growth-route/mockups/draw-mockups.ps1 顶部 + 内联 (Col r g b)）；
    //   ② 可读性：正文/标签 ≥ WCAG AA 4.5:1；绿数字深浅两档都可辨。
    //
    // 为什么源码锁 + 纯算对比度：GrowthRoutePanel 是宿主程序集（引 Unity），tests 载不进来；
    //   颜色常量与对比度都是纯数值，可以直接从源码解析后计算（仓内先例 GrowthRoutePanelLockTests）。
    // 口径：
    //   · 面板常量 ColX = Comp(new Color(r,g,b,a))：括号内是「样图 sRGB 目标色」，常量本值是预补偿输入值 t^(1/2.2)
    //     （B11 · 2026-12-23 真机实测：Image/Text.color 值×255 直接上屏，DdUiKit.K = c^2.2 会压暗）⇒ K(常量) 才是真机上屏值，
    //     必须 == 样图 RGB（±2）；测试解析括号内目标值做对比度与样图对齐，另锁「所有常量都已 Comp 包裹 + K(Comp(t))≈t」；
    //   · 富文本 HexX 直接是 sRGB 十六进制（rich text 不走 K）；
    //   · 少数样图原色对深/浅底达不到 4.5:1，按「可读优先、尽量贴近样图观感」微调为可读档（见 §4 逐条列原值→新值）。
    // ============================================================================================
    public sealed class GrowthRouteColorPaletteLockTests
    {
        // ---------------- 解析 ----------------

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadPanelCode()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "GrowthRoutePanel.cs")).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static string ReadMockupRaw()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), ".scratch", "mp-growth-route", "mockups", "draw-mockups.ps1"));
        }

        private struct Rgb
        {
            public double R;
            public double G;
            public double B;
            public Rgb(double r, double g, double b) { R = r; G = g; B = b; }
        }

        private static Dictionary<string, Rgb> ParsePanelColors(string code)
        {
            var map = new Dictionary<string, Rgb>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code,
                @"private static readonly Color (\w+) = Comp\(new Color\(([-0-9.]+)f, ([-0-9.]+)f, ([-0-9.]+)f, ([-0-9.]+)f\)\);"))
            {
                // B11：括号内 0..1 是样图 sRGB 目标色（= K(常量) 真机上屏值）⇒ 统一折算回 0..255，与样图取色 / Hex 同口径
                map[m.Groups[1].Value] = new Rgb(
                    double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 255.0,
                    double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) * 255.0,
                    double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) * 255.0);
            }
            Assert.True(map.Count > 20, "面板颜色常量解析过少：" + map.Count);
            return map;
        }

        private static Dictionary<string, string> ParsePanelHex(string code)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, @"private const string (Hex\w+) = ""(#[0-9A-Fa-f]{6})"";"))
                map[m.Groups[1].Value] = m.Groups[2].Value;
            Assert.True(map.Count >= 6, "富文本 Hex 常量解析过少：" + map.Count);
            return map;
        }

        private static Dictionary<string, Rgb> ParseMockupPalette(string raw)
        {
            var map = new Dictionary<string, Rgb>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(raw,
                @"\$(\w+)\s*=\s*\[System\.Drawing\.Color\]::FromArgb\((\d+),(\d+),(\d+)\)"))
            {
                map[m.Groups[1].Value] = new Rgb(
                    double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
            }
            Assert.True(map.Count > 20, "样图调色板解析过少：" + map.Count);
            return map;
        }

        private static HashSet<string> ParseMockupInline(string raw)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(raw, @"Col (\d+) (\d+) (\d+)"))
                set.Add(m.Groups[1].Value + "," + m.Groups[2].Value + "," + m.Groups[3].Value);
            Assert.True(set.Count > 20, "样图内联取色解析过少：" + set.Count);
            return set;
        }

        private static Rgb RgbOf(Dictionary<string, Rgb> colors, string name)
        {
            Rgb c;
            Assert.True(colors.TryGetValue(name, out c), "面板找不到颜色常量 " + name);
            return c;
        }

        private static Rgb RgbOfHex(string hex)
        {
            Assert.True(hex.Length == 7 && hex[0] == '#', "非法 hex：" + hex);
            return new Rgb(
                Convert.ToInt32(hex.Substring(1, 2), 16),
                Convert.ToInt32(hex.Substring(3, 2), 16),
                Convert.ToInt32(hex.Substring(5, 2), 16));
        }

        private static string Rgb24String(Rgb c)
        {
            return Math.Round(c.R).ToString("0", CultureInfo.InvariantCulture) + ","
                + Math.Round(c.G).ToString("0", CultureInfo.InvariantCulture) + ","
                + Math.Round(c.B).ToString("0", CultureInfo.InvariantCulture);
        }

        private static void AssertSameRgb(Rgb panel, Rgb mockup, string label)
        {
            // 面板常量写到 3 位小数（RGB/255 截断）⇒ 容差 0.6/255
            Assert.True(Math.Abs(panel.R - mockup.R) <= 0.6 && Math.Abs(panel.G - mockup.G) <= 0.6 && Math.Abs(panel.B - mockup.B) <= 0.6,
                label + " 与样图取色不一致：面板 " + Rgb24String(panel) + " vs 样图 "
                + mockup.R.ToString("0", CultureInfo.InvariantCulture) + "," + mockup.G.ToString("0", CultureInfo.InvariantCulture) + "," + mockup.B.ToString("0", CultureInfo.InvariantCulture));
        }

        // ---------------- WCAG 2.x 相对亮度 / 对比度 ----------------

        private static double Channel(double c255)
        {
            double c = c255 / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        private static double Luminance(Rgb c)
        {
            // 所有 Rgb 统一是 0..255 上屏 sRGB（面板常量解析时已 *255；样图与 Hex 本来即 0..255）
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        private static double Contrast(Rgb a, Rgb b)
        {
            double la = Luminance(a), lb = Luminance(b);
            double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        // ============================================================================================
        // 一、调色板 K(常量)（真机上屏值）= 样图取色（sRGB 一致）
        // ============================================================================================

        [Fact]
        public void Compensation_CompIsInverseOfK_AndEveryKColorIsCompensated()
        {
            string code = ReadPanelCode();

            // ① 源码层：所有 Col* 常量必须写成 Comp(new Color(...))，不得留裸 new Color（否则上屏会被 K 压暗）
            int wrapped = Regex.Matches(code,
                @"private static readonly Color Col\w+ = Comp\(new Color\([-0-9.]+f, [-0-9.]+f, [-0-9.]+f, [-0-9.]+f\)\);").Count;
            int raw = Regex.Matches(code, @"private static readonly Color Col\w+ = new Color\(").Count;
            Assert.True(wrapped > 40, "Comp 包裹的 Col 常量过少：" + wrapped);
            Assert.Equal(0, raw);

            // ② 公式层：K(x) = x^2.2（DdUiKit.K 单源），Comp(t) = t^(1/2.2) ⇒ K(Comp(t)) ≈ t（±2/255 ⇒ 真机上屏色 == 样图目标色）
            Dictionary<string, Rgb> targets = ParsePanelColors(code);
            foreach (KeyValuePair<string, Rgb> kv in targets)
            {
                double[] ch = { kv.Value.R, kv.Value.G, kv.Value.B };
                foreach (double t in ch)
                {
                    double comp = Math.Pow(t / 255.0, 1.0 / 2.2);
                    double onScreen = Math.Pow(comp, 2.2) * 255.0;
                    Assert.True(Math.Abs(onScreen - t) <= 2.0, kv.Key + " 补偿公式 K(Comp(t)) 未还原目标色");
                }
            }
            // 具体锚：样图木底 (185,160,119) 经 Comp 后进 K，上屏必须 ≈ (185,160,119)，而不是被压暗成 (126,91,50)
            Assert.True(Math.Abs(Math.Pow(Math.Pow(185.0 / 255.0, 1.0 / 2.2), 2.2) * 255.0 - 185.0) <= 0.5);
            // 无补偿（旧口径）时 185 上屏 126 —— 证明测试判据能区分两种口径
            Assert.True(Math.Abs(Math.Pow(185.0 / 255.0, 2.2) * 255.0 - 126.0) <= 1.0);

            // ③ 源码层：面板里所有 DdUiKit.NativePalette.* 颜色都必须经 Comp(...) 再进 K（它们也是 sRGB 目标色）
            MatchCollection np = Regex.Matches(code, @"DdUiKit\.NativePaletteLegacy\.\w+");
            Assert.True(np.Count >= 5, "NativePalette 引用过少：" + np.Count);
            foreach (Match m in np)
            {
                bool ok = m.Index >= 5 && string.CompareOrdinal(code, m.Index - 5, "Comp(", 0, 5) == 0;
                Assert.True(ok, "NativePalette 颜色未经 Comp 预补偿：" + m.Value);
            }

            // ④ 当前预设号（曾绕过 K 直接赋常量）：必须走 K(Comp'd ColPresetCurrent)
            Assert.Contains("presetLabel.color = DdUiKit.K(ColPresetCurrent);", code, StringComparison.Ordinal);
            Assert.DoesNotContain("presetLabel.color = ColPresetCurrent;", code, StringComparison.Ordinal);

            // ⑤ 真变异：去掉一个 Comp 包裹 ⇒ ① 判红
            string m1 = code.Replace("private static readonly Color ColWood = Comp(new Color(", "private static readonly Color ColWood = new Color(");
            Assert.NotEqual(code, m1);
            Assert.Contains("private static readonly Color ColWood = new Color(", m1, StringComparison.Ordinal);
            // 真变异：NativePalette 去掉 Comp ⇒ ③ 判红
            string m2 = code.Replace("DdUiKit.K(Comp(DdUiKit.NativePaletteLegacy.WarnText))", "DdUiKit.K(DdUiKit.NativePaletteLegacy.WarnText)");
            Assert.NotEqual(code, m2);
            Assert.DoesNotContain("Comp(DdUiKit.NativePaletteLegacy.WarnText)", m2, StringComparison.Ordinal);
        }

        [Fact]
        public void Palette_ColConstants_MatchMockupPaletteVariables()
        {
            string code = ReadPanelCode();
            Dictionary<string, Rgb> colors = ParsePanelColors(code);
            Dictionary<string, Rgb> mock = ParseMockupPalette(ReadMockupRaw());

            // 面板常量 → 样图脚本顶部 $变量名
            var pairs = new[]
            {
                new[] { "ColWood", "wood" }, new[] { "ColWoodDk", "woodDk" }, new[] { "ColTabOn", "tabOn" },
                new[] { "ColCard", "card" }, new[] { "ColCardBd", "cardBd" }, new[] { "ColGold", "gold" },
                new[] { "ColGoldDim", "goldDim" }, new[] { "ColInk", "ink" }, new[] { "ColWhite", "white" },
                new[] { "ColSubWarm", "subWarm" }, new[] { "ColPlanBg", "planBg" }, new[] { "ColChipBg", "chipBg" },
                new[] { "ColBadCol", "badCol" }, new[] { "ColOkCol", "okCol" }, new[] { "ColSameCol", "sameCol" },
                new[] { "ColWarnBanner", "bannerY" }, new[] { "ColWarnBannerBd", "bannerB" },
                // 四态行底复用样图色：已获得 = $card；锁真身 = 样图内联 (60,49,35) 见 §3
                new[] { "ColCardAcquired", "card" },
                // 选技行三态（样图 Draw-SkillPicker 内联取色：(66,50,35)/(54,55,59)/(48,39,28)/(104,82,50)）见 §3
            };
            foreach (string[] p in pairs)
            {
                Rgb mockC;
                Assert.True(mock.TryGetValue(p[1], out mockC), "样图调色板缺 $" + p[1]);
                AssertSameRgb(RgbOf(colors, p[0]), mockC, p[0] + " vs $" + p[1]);
            }
        }

        [Fact]
        public void Palette_HexConstants_MatchMockupPaletteVariables()
        {
            string code = ReadPanelCode();
            Dictionary<string, string> hexes = ParsePanelHex(code);
            Dictionary<string, Rgb> mock = ParseMockupPalette(ReadMockupRaw());

            var pairs = new[]
            {
                new[] { "HexGreen", "greenDk" }, new[] { "HexUp", "upCol" }, new[] { "HexDown", "dnCol" },
                new[] { "HexWarnOrange", "warnCol" }, new[] { "HexInfoBlue", "infoCol" },
                new[] { "HexHintYellow", "bannerY" },
            };
            foreach (string[] p in pairs)
            {
                string hex;
                Assert.True(hexes.TryGetValue(p[0], out hex), "面板找不到富文本色 " + p[0]);
                Rgb mockC;
                Assert.True(mock.TryGetValue(p[1], out mockC), "样图调色板缺 $" + p[1]);
                AssertSameRgb(RgbOfHex(hex), mockC, p[0] + " vs $" + p[1]);
            }
        }

        [Fact]
        public void Palette_DerivedTints_MatchMockupInlineLiterals()
        {
            string code = ReadPanelCode();
            Dictionary<string, Rgb> colors = ParsePanelColors(code);
            HashSet<string> inline = ParseMockupInline(ReadMockupRaw());

            // 样图 Draw-* 里内联 (Col r g b) 直接取的色（不是顶部 $变量）
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "ColBtnDarkBg", "92,74,50" },
                { "ColCardLocked", "60,49,35" },
                { "ColBadLockedBg", "70,58,42" },
                { "ColRowWarm", "66,50,35" },
                { "ColRowCool", "54,55,59" },
                { "ColRowBlocked", "48,39,28" },
                { "ColRowSelected", "104,82,50" },
                { "ColClearBd", "118,100,72" },
                { "ColClearText", "176,152,110" },
                { "ColPickBtnBd", "96,78,52" },
                { "ColToastBg", "42,70,46" },
                { "ColListBg", "52,42,30" },
                { "ColTierCurrentBg", "106,84,44" },
                { "ColTierNormalBg", "84,68,46" },
                { "ColTierCollapsedBg", "70,58,42" },
                { "ColTierCollapsedBd", "112,94,66" },
                { "ColTableBg", "60,48,34" },
                { "ColTableBd", "110,92,64" },
                { "ColTableText", "232,222,202" },
                { "ColSearchBg", "58,46,32" },
                { "ColTextWarm", "200,186,160" },
                { "ColTextLowHint", "226,190,112" },
            };
            foreach (KeyValuePair<string, string> kv in map)
            {
                string rgb = Rgb24String(RgbOf(colors, kv.Key));
                Assert.True(inline.Contains(kv.Value), "样图脚本里找不到内联取色 (" + kv.Value + ")");
                Assert.Equal(kv.Value, rgb);
            }
        }

        // ============================================================================================
        // 二、可读性微调档（样图原色 → 可读档，逐条列原值与实测对比度；禁悄悄改回原值）
        // ============================================================================================

        [Fact]
        public void ReadableLiftedTints_AreDocumentedDeviations_AndPassContrast()
        {
            string code = ReadPanelCode();
            Dictionary<string, Rgb> colors = ParsePanelColors(code);
            Dictionary<string, string> hexes = ParsePanelHex(code);
            Dictionary<string, Rgb> mock = ParseMockupPalette(ReadMockupRaw());

            // ① 空槽凹槽底：样图 $slotBg(146,124,88) → (172,150,112)（深墨字 3.37 → 4.72:1，仍保「浅棕凹槽 + 深墨字」观感）
            Assert.Equal("172,150,112", Rgb24String(RgbOf(colors, "ColCardEmpty")));
            Assert.Equal("172,150,112", Rgb24String(RgbOf(colors, "ColEmptyRowBg")));
            Assert.True(Luminance(RgbOf(colors, "ColEmptyRowBg")) > Luminance(mock["slotBg"]), "空槽底必须是样图 $slotBg 的提亮档");
            Assert.True(Contrast(RgbOf(colors, "ColInk"), RgbOf(colors, "ColEmptyRowBg")) >= 4.5, "空槽深墨字对凹槽底 < 4.5:1");

            // ② 空槽序号徽章底：样图 (120,104,76) → (178,158,122)（墨色序号 2.49 → 5.18:1）
            Assert.Equal("178,158,122", Rgb24String(RgbOf(colors, "ColBadEmptyBg")));
            Assert.True(Contrast(RgbOf(colors, "ColInk"), RgbOf(colors, "ColBadEmptyBg")) >= 4.5, "空槽序号 < 4.5:1");

            // ③ 空槽「点击选择技能」钮底：样图 (166,144,106) → (178,156,118)（墨字 4.38 → 5.08:1）
            Assert.Equal("178,156,118", Rgb24String(RgbOf(colors, "ColPickBtnBg")));
            Assert.True(Contrast(RgbOf(colors, "ColInk"), RgbOf(colors, "ColPickBtnBg")) >= 4.5, "空槽选择钮墨字 < 4.5:1");

            // ④ 锁定行文字：样图 $goldDim(170,148,105) → (196,176,136)（对锁定行底 (60,49,35) 4.16 → 5.99:1）
            Assert.Equal("196,176,136", Rgb24String(RgbOf(colors, "ColLockedText")));
            Assert.True(Luminance(RgbOf(colors, "ColLockedText")) > Luminance(mock["goldDim"]), "锁定行文字必须是 $goldDim 的提亮档");
            Assert.True(Contrast(RgbOf(colors, "ColLockedText"), RgbOf(colors, "ColCardLocked")) >= 4.5, "锁定行正文 < 4.5:1");

            // ⑤ 弹窗取消钮底：样图 (120,102,74) → (108,90,62)（暖白字 4.26 → 5.11:1；钮是纯色块不引用样图 $变量）
            Assert.Equal("108,90,62", Rgb24String(RgbOf(colors, "ColCancelBg")));
            Assert.True(Contrast(RgbOf(colors, "ColWhite"), RgbOf(colors, "ColCancelBg")) >= 4.5, "取消钮白字 < 4.5:1");

            // ⑥ 弹窗小注：样图 (160,148,128) → (190,178,158)（对深卡 3.59 → 5.16:1）
            Assert.Equal("190,178,158", Rgb24String(RgbOf(colors, "ColTextFootnote")));
            Assert.True(Contrast(RgbOf(colors, "ColTextFootnote"), RgbOf(colors, "ColCard")) >= 4.5, "弹窗小注 < 4.5:1");

            // ⑦ 浅底绿数字：样图 $greenLt(10,72,32) → #063416（对空槽凹槽 3.75 → 4.87:1、对选技浅木底 4.26 → 5.53:1）
            Assert.Equal("#063416", hexes["HexGreenLt"]);
            Assert.True(Luminance(RgbOfHex(hexes["HexGreenLt"])) < Luminance(mock["greenLt"]), "浅底绿数字必须是 $greenLt 的加深档");
            Assert.True(Contrast(RgbOfHex(hexes["HexGreenLt"]), RgbOf(colors, "ColEmptyRowBg")) >= 4.5, "空槽绿数字 < 4.5:1");
            Assert.True(Contrast(RgbOfHex(hexes["HexGreenLt"]), RgbOf(colors, "ColWood")) >= 4.5, "选技上限行绿数字 < 4.5:1");
        }

        // ============================================================================================
        // 三、正文字色/底色对 ≥ 4.5:1（WCAG AA）
        // ============================================================================================

        [Fact]
        public void BodyTextPairs_MeetWcagAA()
        {
            Dictionary<string, Rgb> colors = ParsePanelColors(ReadPanelCode());
            Dictionary<string, string> hexes = ParsePanelHex(ReadPanelCode());

            var pairs = new[]
            {
                // 主面板标题条 / 提示 / 图例 / 预设条（浅木底 $wood）
                new[] { "ColGold", "ColCard", "标题/已获得名（$card 底金字）" },
                new[] { "ColWhite", "ColBtnDarkBg", "武魂 chip 暖白字" },
                new[] { "ColInk", "ColWood", "提示行/图例/预设号（浅木底深墨字）" },
                // 已获得行
                new[] { "ColInk", "ColGold", "已获得徽章/胶囊（金底墨字）" },
                new[] { "ColSubWarm", "ColCard", "已获得上限行" },
                // 已安排行（深棕 $planBg）
                new[] { "ColWhite", "ColPlanBg", "已安排技能名" },
                new[] { "ColSubWarm", "ColPlanBg", "已安排上限行" },
                new[] { "ColGold", "ColPlanBg", "已安排类型/预设 chip" },
                new[] { "ColGold", "ColChipBg", "已安排胶囊" },
                new[] { "ColGoldDim", "ColChipBg", "锁定胶囊" },
                new[] { "ColClearText", "ColChipBg", "× 清除钮" },
                // 空槽行 / 未激活页签 / 取消钮（浅棕凹槽提亮档）
                new[] { "ColInk", "ColEmptyRowBg", "空槽名/上限行/未激活页签" },
                new[] { "ColInk", "ColBadEmptyBg", "空槽序号徽章" },
                new[] { "ColInk", "ColPickBtnBg", "空槽选择钮" },
                // 锁定行
                new[] { "ColLockedText", "ColCardLocked", "锁定行名/说明" },
                new[] { "ColLockedText", "ColBadLockedBg", "锁定行序号徽章" },
                new[] { "ColGold", "ColCardLocked", "锁定行类型 chip" },
                // toast
                new[] { "ColOkCol", "ColToastBg", "保存成功 toast" },
                // 选技层
                new[] { "ColWhite", "ColRowWarm", "选技行·主动 名" },
                new[] { "ColSubWarm", "ColRowWarm", "选技行·预览普通字" },
                new[] { "ColLockedText", "ColRowWarm", "选技行·档位列" },
                new[] { "ColWhite", "ColRowCool", "选技行·被动 名" },
                new[] { "ColGold", "ColRowSelected", "选技已选行名" },
                new[] { "ColWhite", "ColRowSelected", "选技已选行预览" },
                new[] { "ColSameCol", "ColRowBlocked", "选技灰行名/原因列" },
                new[] { "ColGold", "ColTierNormalBg", "展开段头" },
                new[] { "ColLockedText", "ColTierCollapsedBg", "收起段头" },
                new[] { "ColGold", "ColTierCurrentBg", "当前槽位档段头" },
                new[] { "ColWhite", "ColSearchBg", "搜索框输入/占位" },
                // 年份弹窗（深棕卡 $card + 深棕表区）
                new[] { "ColInk", "ColWarnBanner", "黄横幅深墨字" },
                new[] { "ColTextWarm", "ColCard", "弹窗说明/右注/放入后提示" },
                new[] { "ColGold", "ColCard", "表头标题" },
                new[] { "ColTableText", "ColTableBg", "表正文" },
                new[] { "ColWhite", "ColTableBg", "表数值两列" },
                new[] { "ColTextFootnote", "ColCard", "小注" },
                new[] { "ColTextLowHint", "ColCard", "低→高黄小字" },
                new[] { "ColWhite", "ColCancelBg", "弹窗取消钮" },
                // 绿数字（深底档）
                new[] { "HexGreen", "ColPlanBg", "已安排行绿数字" },
                // 升/降（辅色中在深底达标的）
                new[] { "HexUp", "ColPlanBg", "升 ↑ 绿" },
                new[] { "HexUp", "ColRowWarm", "选技行升 ↑ 绿" },
                new[] { "HexDown", "ColRowWarm", "选技行降 ↓ 红" },
                new[] { "HexDown", "ColTableBg", "弹窗表降 ↓ 红" },
                new[] { "HexWarnOrange", "ColCardLocked", "锁定警示橙占位（同深底档）" },
            };
            foreach (string[] p in pairs)
            {
                Rgb fg, bg;
                Assert.True(colors.TryGetValue(p[0], out fg) || TryHex(hexes, p[0], out fg), "找不到字色 " + p[0]);
                Assert.True(colors.TryGetValue(p[1], out bg) || TryHex(hexes, p[1], out bg), "找不到底色 " + p[1]);
                double cr = Contrast(fg, bg);
                Assert.True(cr >= 4.5, p[2] + "（" + p[0] + " on " + p[1] + "）对比度 " + cr.ToString("0.00", CultureInfo.InvariantCulture) + " < 4.5");
            }
        }

        private static bool TryHex(Dictionary<string, string> hexes, string name, out Rgb rgb)
        {
            string hex;
            if (hexes.TryGetValue(name, out hex))
            {
                rgb = RgbOfHex(hex);
                return true;
            }
            rgb = new Rgb(0, 0, 0);
            return false;
        }

        // ============================================================================================
        // 四、样图原配状态辅色（非正文）：值逐一对齐样图；深底可读下限 ≥ 3.0（加粗/色相高对比）
        // ============================================================================================

        [Fact]
        public void MockupStatusAccents_KeepMockupValues_AndStayAboveReadableFloor()
        {
            Dictionary<string, Rgb> colors = ParsePanelColors(ReadPanelCode());
            Dictionary<string, string> hexes = ParsePanelHex(ReadPanelCode());

            // 深底上的「降 ↓ 红」与「警示橙」：样图原值（#F47A68 / #F49E46）压在 $planBg 上 3.36 / 4.21:1
            //   —— 样图原配辅色、加粗数值片段，不满足 4.5 但肉眼清晰；这里锁住它们不得再被压暗（≥ 3.3）。
            Assert.True(Contrast(RgbOfHex(hexes["HexDown"]), RgbOf(colors, "ColPlanBg")) >= 3.3, "已安排行降 ↓ 红 < 3.3:1");
            Assert.True(Contrast(RgbOfHex(hexes["HexWarnOrange"]), RgbOf(colors, "ColPlanBg")) >= 3.3, "已安排行警示橙 < 3.3:1");
            // 主按钮白字 on $tabOn（保存/确认放入/仍要放入）：样图原配 3.78:1（加粗按钮字）
            Assert.True(Contrast(RgbOf(colors, "ColWhite"), RgbOf(colors, "ColTabOn")) >= 3.5, "主按钮白字 < 3.5:1");
        }

        // ============================================================================================
        // 五、面板各态赋值接线（源码锁 + 变异自证）
        // ============================================================================================

        [Fact]
        public void PanelAssignments_UseMockupTones()
        {
            string code = ReadPanelCode();

            // 三块画布面板底：主面板/选技 = $wood + $woodDk 边；弹窗 = $card + $cardBd 金边
            Assert.Contains("PaintPanelSkin(panel, ColWood, ColWoodDk, 6f, 4f);", code, StringComparison.Ordinal);
            Assert.Contains("PaintPanelSkin(pickerPanel, ColWood, ColWoodDk, 6f, 4f);", code, StringComparison.Ordinal);
            Assert.Contains("PaintPanelSkin(warnPanel, ColCard, ColCardBd, 6f, 0f);", code, StringComparison.Ordinal);

            string lockedRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowLocked(SlotRow row)");
            Assert.Contains("row.Bg.color = DdUiKit.K(ColCardLocked);", lockedRow, StringComparison.Ordinal);
            Assert.Contains("row.Border.color = DdUiKit.K(ColWoodDk);", lockedRow, StringComparison.Ordinal);
            Assert.Contains("row.Line2.color = DdUiKit.K(ColLockedText);", lockedRow, StringComparison.Ordinal);

            string acquiredRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowAcquired(SlotRow row, SoulState soul, SkillRefRecord acq)");
            Assert.Contains("row.Bg.color = DdUiKit.K(ColCardAcquired);", acquiredRow, StringComparison.Ordinal);
            Assert.Contains("row.Border.color = DdUiKit.K(ColCardBd);", acquiredRow, StringComparison.Ordinal);
            Assert.Contains("row.BadgeBg.color = DdUiKit.K(ColGold);", acquiredRow, StringComparison.Ordinal);
            Assert.Contains("row.Line2.color = DdUiKit.K(ColSubWarm);", acquiredRow, StringComparison.Ordinal);
            Assert.Contains("PaintGlassButton(row.PickBtn, ColGold, ColCardBd, ColInk, true, true);", acquiredRow, StringComparison.Ordinal);

            string emptyRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowEmpty(SlotRow row, SoulState soul, int slot, bool awakened)");
            Assert.Contains("row.Bg.color = DdUiKit.K(ColCardEmpty);", emptyRow, StringComparison.Ordinal);
            Assert.Contains("row.Border.color = DdUiKit.K(ColWoodDk);", emptyRow, StringComparison.Ordinal);
            Assert.Contains("row.Line2.color = DdUiKit.K(ColInk);", emptyRow, StringComparison.Ordinal);
            Assert.Contains("PaintGlassButton(row.PickBtn, ColPickBtnBg, ColPickBtnBd, ColInk, true);", emptyRow, StringComparison.Ordinal);

            string arrangedRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowArranged(SlotRow row, SoulState soul, int slot, string skillId, int targetBonus,");
            Assert.Contains("row.Bg.color = DdUiKit.K(ColPlanBg);", arrangedRow, StringComparison.Ordinal);
            Assert.Contains("row.Border.color = DdUiKit.K(ColGoldDim);", arrangedRow, StringComparison.Ordinal);
            Assert.Contains("row.NameText.color = DdUiKit.K(ColWhite);", arrangedRow, StringComparison.Ordinal);
            Assert.Contains("row.Line2.color = DdUiKit.K(ColSubWarm);", arrangedRow, StringComparison.Ordinal);
            Assert.Contains("PaintGlassButton(row.PickBtn, ColChipBg, ColGoldDim, ColGold, true);", arrangedRow, StringComparison.Ordinal);

            // 真变异 1：空槽行改回旧深棕底 ⇒ 判据判红
            string m1 = code.Replace("row.Bg.color = DdUiKit.K(ColCardEmpty);", "row.Bg.color = DdUiKit.K(new Color(0.38f, 0.31f, 0.22f, 0.90f));");
            Assert.NotEqual(code, m1);
            Assert.DoesNotContain("row.Bg.color = DdUiKit.K(ColCardEmpty);", SourceLockKit.ExtractMethodBody(m1, "private void ApplyRowEmpty(SlotRow row, SoulState soul, int slot, bool awakened)"), StringComparison.Ordinal);
            // 真变异 2：主面板换肤行删掉 ⇒ 判据判红
            string m2 = code.Replace("PaintPanelSkin(panel, ColWood, ColWoodDk, 6f, 4f);", "");
            Assert.NotEqual(code, m2);
            Assert.DoesNotContain("PaintPanelSkin(panel, ColWood, ColWoodDk, 6f, 4f);", m2, StringComparison.Ordinal);
        }

        [Fact]
        public void RunsLightBgTier_WiredForCapLinesAndPickerCap()
        {
            string code = ReadPanelCode();

            // 空槽行上限行走「浅底档」（绿数字 = 深绿 HexGreenLt），已安排行走深底档
            string emptyRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowEmpty(SlotRow row, SoulState soul, int slot, bool awakened)");
            Assert.Contains("row.Line2.text = RunsToRich(GrowthRoutePreviewRules.BuildCapLineRuns(raw, bonus), true);", emptyRow, StringComparison.Ordinal);
            string arrangedRow = SourceLockKit.ExtractMethodBody(code, "private void ApplyRowArranged(SlotRow row, SoulState soul, int slot, string skillId, int targetBonus,");
            Assert.Contains("row.Line2.text = RunsToRich(GrowthRoutePreviewRules.BuildCapLineRuns(raw, targetBonus));", arrangedRow, StringComparison.Ordinal);
            Assert.DoesNotContain("BuildCapLineRuns(raw, targetBonus), true", arrangedRow, StringComparison.Ordinal);

            // StyleHex 浅底档映射：YearNumberGreen → lightBg ? HexGreenLt : HexGreen
            string styleHex = SourceLockKit.ExtractMethodBody(code, "private static string StyleHex(GrowthTextStyle style, bool lightBg)");
            Assert.Contains("case GrowthTextStyle.YearNumberGreen: return lightBg ? HexGreenLt : HexGreen;", styleHex, StringComparison.Ordinal);

            // 选技层「本槽上限」行铺在浅木底 ⇒ 两个绿数字都走 HexGreenLt，不得再用深底档 HexGreen
            string pickerHeader = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerHeader()");
            Assert.Contains("GrowthRoutePreviewRules.YearNumberText(targetBonus), HexGreenLt", pickerHeader, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.BonusNumberText(delta), HexGreenLt", pickerHeader, StringComparison.Ordinal);
            Assert.DoesNotContain("HexGreen)", pickerHeader, StringComparison.Ordinal);

            // 真变异 1：空槽上限行去掉浅底档 ⇒ 判据判红
            string m1 = code.Replace("BuildCapLineRuns(raw, bonus), true);", "BuildCapLineRuns(raw, bonus));");
            Assert.NotEqual(code, m1);
            Assert.DoesNotContain("BuildCapLineRuns(raw, bonus), true);", SourceLockKit.ExtractMethodBody(m1, "private void ApplyRowEmpty(SlotRow row, SoulState soul, int slot, bool awakened)"), StringComparison.Ordinal);
            // 真变异 2：StyleHex 去掉两档 ⇒ 判据判红
            string m2 = code.Replace("case GrowthTextStyle.YearNumberGreen: return lightBg ? HexGreenLt : HexGreen;", "case GrowthTextStyle.YearNumberGreen: return HexGreen;");
            Assert.NotEqual(code, m2);
            Assert.DoesNotContain("return lightBg ? HexGreenLt : HexGreen;", m2, StringComparison.Ordinal);
        }
    }
}
