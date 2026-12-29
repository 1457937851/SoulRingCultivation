using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// HUD 经验条三项改造源码锁（2026-12-19 尘拍板；纯源码锁，不引 Unity/BepInEx）：
    /// 1) 条加粗：根 / 轨道 / 填充同高 = 常量 XpBarH = 10f（旧 6f / 4f 全清）；
    ///    锚仍 (1,0) 底对齐（y=84），加粗向上扩展，84 + 10 ≤ 96（技能栏底边）不重叠；
    /// 2) 条左侧玩家等级：xpLevel 锚在条左端外侧（anchor x=0 / pivot x=1 / 负 x 偏移 / MiddleRight 右对齐）、
    ///    亮金 NativePalette.Num + FontStyle.Bold；文本 = L.T("hud_level") + 等级号（不硬编码 "Lv."）；
    /// 3) 条内数值 + 百分比：xpText 居中（MiddleCenter + anchor/pivot 0.5）、亮金 NativePalette.Num +
    ///    DdUiKit.AddOutline 黑描边（alpha 0.9~1.0）；格式 "{0:0}/{1:0} {2:0}%"（Exp / Need / 四舍五入 pct），
    ///    不含「经验」二字；满级（Level >= LevelCap）条填满（frac=1）且条内只显「已满级」。
    /// 断言前统一 StripComments（仓库教训：注释里写着同样字样会误命中）；方法体由 SourceLockKit 提取
    /// （签名/花括号失配即 Assert 失败，绝不静默假绿）。
    /// </summary>
    public sealed class XpBarTests
    {
        private const string BuildSig = "private void BuildXpBar()";
        private const string RefreshSig = "private void RefreshInfo(SoulState soul)";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadHud()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DouluoHud.cs")).Replace("\r\n", "\n");
            return SourceLockKit.StripComments(raw);
        }

        private static string BuildBody(string hud)
        {
            return SourceLockKit.ExtractMethodBody(hud, BuildSig);
        }

        private static string RefreshBody(string hud)
        {
            return SourceLockKit.ExtractMethodBody(hud, RefreshSig);
        }

        // ---------------------------------------------------------------- 1. 加粗 10px（常量单源 + 三处同高）

        [Fact]
        public void XpBarHeight_Constant_IsTenPixels()
        {
            string hud = ReadHud();
            Assert.Contains("private const float XpBarH = 10f;", hud);

            Match m = Regex.Match(hud, @"private const float XpBarH = ([0-9.]+)f;");
            Assert.True(m.Success, "未找到 XpBarH 常量定义");
            float h = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.Equal(10f, h);
        }

        [Fact]
        public void BuildXpBar_RootTrackFill_AllUseTenPixelHeight()
        {
            string build = BuildBody(ReadHud());

            // 根 / 轨道 / 填充三处同高（都引 XpBarH）
            Assert.Contains("root.sizeDelta = new Vector2(w, XpBarH);", build);
            Assert.Contains("DdUiKit.NewBottomLeftImage(root, \"XpTrack\", new Vector2(0f, 0f), new Vector2(w, XpBarH),", build);
            Assert.Contains("DdUiKit.NewBottomLeftImage(root, \"XpFill\", new Vector2(0f, 0f), new Vector2(0f, XpBarH),", build);

            // 反向锁：旧细条高度（6f / 4f）不得残留
            Assert.DoesNotContain(", 4f)", build);
            Assert.DoesNotContain(", 6f)", build);
        }

        [Fact]
        public void RefreshInfo_SetsBarGeometryFromXpBarH_NoLegacyThinHeights()
        {
            string refresh = RefreshBody(ReadHud());

            Assert.Contains("if (xpBarRoot != null) xpBarRoot.sizeDelta = new Vector2(XpBarWidth, XpBarH);", refresh);
            Assert.Contains("if (xpTrack != null) xpTrack.sizeDelta = new Vector2(XpBarWidth, XpBarH);", refresh);
            Assert.Contains("if (xpFill != null) xpFill.sizeDelta = new Vector2(XpBarWidth * frac, XpBarH);", refresh);

            // 反向锁：旧的 6f（根）/ 4f（轨道·填充）不得残留
            Assert.DoesNotContain(", 4f);", refresh);
            Assert.DoesNotContain(", 6f);", refresh);
        }

        [Fact]
        public void XpBar_BottomAnchored_GrowUpward_NoOverlapWithSkillBar()
        {
            string hud = ReadHud();
            string build = BuildBody(hud);

            // 锚保持 (1,0) 右下角，条底 y=84（技能栏底 y=96 在上方 ⇒ 加粗向上扩展也不压技能栏）
            Assert.Contains("DdUiKit.NewRect(canvasGo.transform, \"XpBar\", new Vector2(1f, 0f), new Vector2(1f, 0f));", build);
            Assert.Contains("root.anchoredPosition = new Vector2(-18f, 84f);", build);
            Assert.Contains("skillBarRoot.anchoredPosition = new Vector2(-18f + offX, 96f + offY);", hud);
            Assert.Contains("xpBarRoot.anchoredPosition = new Vector2(-18f + offX, 84f + offY);", hud);

            Match m = Regex.Match(hud, @"private const float XpBarH = ([0-9.]+)f;");
            Assert.True(m.Success, "未找到 XpBarH 常量定义");
            float h = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(84f + h <= 96f, "经验条加粗后顶边 " + (84f + h) + " 压到技能栏底边 96");
        }

        // ---------------------------------------------------------------- 2. 条左侧等级（金·加粗·外侧）

        [Fact]
        public void BuildXpBar_LevelText_AnchoredLeftOfBar_RightAligned_GoldBold()
        {
            string build = BuildBody(ReadHud());

            Assert.Contains("xpLevel = DdUiKit.NewText(", build);
            Assert.Contains("root, \"XpLevel\",", build);
            // 条左端外侧：anchor x=0（条左缘）、pivot x=1（文本右缘）、x 偏移为负 ⇒ 文本整体在条左侧
            Assert.Contains("new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),", build);
            Assert.Contains("new Vector2(-6f, 0f),", build);
            Assert.Contains("TextAnchor.MiddleRight,", build);
            // 金色加粗
            Assert.Contains("xpLevel.fontStyle = FontStyle.Bold;", build);
            // 两个 Text（条内 + 等级）都用亮金 NativePalette.Num
            Assert.Equal(2, CountOf(build, "DdUiKit.NativePaletteLegacy.Num,"));   // B31：HUD 不在换肤范围 ⇒ 读冻结色板
        }

        [Fact]
        public void RefreshInfo_LevelText_UsesHudLevelKey_NoHardcodedLvLabel()
        {
            string refresh = RefreshBody(ReadHud());

            Assert.Contains("xpLevel.text = L.T(\"hud_level\") + soul.Level.ToString(CultureInfo.InvariantCulture);", refresh);
            // 反向锁：不得硬编码 "Lv."（本地化键 hud_level 才是单源）
            Assert.DoesNotContain("\"Lv.\"", refresh);
        }

        // ---------------------------------------------------------------- 3. 条内数值 + 百分比（金字黑描边居中）

        [Fact]
        public void BuildXpBar_InnerText_CenteredInsideBar_WithOutlineOnTopOfFill()
        {
            string build = BuildBody(ReadHud());

            Assert.Contains("xpText = DdUiKit.NewText(", build);
            Assert.Contains("root, \"XpText\",", build);
            // 居中：alignment + anchor + pivot 三处同步 (0.5,0.5)
            Assert.Contains("new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),", build);
            Assert.Contains("TextAnchor.MiddleCenter,", build);
            // 黑描边（DdUiKit.AddOutline 的 effectColor = (0,0,0,alpha)），alpha 须在 0.9~1.0 保清晰
            Match m = Regex.Match(build, @"DdUiKit\.AddOutline\(xpText,\s*([0-9.]+)f\);");
            Assert.True(m.Success, "未找到 DdUiKit.AddOutline(xpText, <alpha>f) 调用");
            float alpha = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.InRange(alpha, 0.9f, 1.0f);

            // 绘制次序：条内文字必须建在 track / fill 之后（后建者盖在上层）
            int fillAt = build.IndexOf("xpFill = DdUiKit.NewBottomLeftImage(", StringComparison.Ordinal);
            int textAt = build.IndexOf("xpText = DdUiKit.NewText(", StringComparison.Ordinal);
            Assert.True(fillAt >= 0 && textAt > fillAt, "条内文字必须建在填充之后（否则被填充挡住）");
        }

        [Fact]
        public void RefreshInfo_InnerTextFormat_IsExpOverNeedPlusPercent_NoWordExp()
        {
            string refresh = RefreshBody(ReadHud());

            // 格式单源：{0:0}/{1:0} {2:0}%（0=Exp 1=Need 2=百分比）
            Assert.Contains("string.Format(CultureInfo.InvariantCulture, \"{0:0}/{1:0} {2:0}%\", soul.Exp, need, pct);", refresh);
            // 百分比 = 四舍五入 frac*100
            Assert.Contains("int pct = Mathf.RoundToInt(frac * 100f);", refresh);
            // 反向锁：条太窄，不带「经验」二字的长文案
            Assert.DoesNotContain("经验", refresh);
        }

        [Fact]
        public void RefreshInfo_MaxLevelFillsBar_AndShowsFullLevelText()
        {
            string refresh = RefreshBody(ReadHud());

            // 满级判据与钳满
            Assert.Contains("bool maxLevel = soul.Level >= soul.LevelCap;", refresh);
            Assert.Contains("float frac = maxLevel ? 1f : (need > 0f ? Mathf.Clamp01(soul.Exp / need) : 0f);", refresh);
            // 满级分支文字
            Assert.Contains("xpText.text = L.UseEnglish ? \"MAX\" : \"已满级\";", refresh);
            Assert.Contains("已满级", refresh);
        }

        // ---------------------------------------------------------------- 附：字段存在性

        [Fact]
        public void DouluoHud_DeclaresXpLevelAndXpTextFields()
        {
            string hud = ReadHud();
            Assert.Contains("private Text xpLevel;", hud);
            Assert.Contains("private Text xpText;", hud);
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }
    }
}
