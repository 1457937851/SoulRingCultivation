using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B32 · 逐面板换肤（第二轮）源码护栏。
    ///
    /// 口径（真源 .scratch/mp-ui-reskin/mockups/mockup-style-tokens.md）：
    ///   ① 面板底 = 平涂 wood(#B9A077) + woodDk(#6B5638) 3px 外框（不再取原版木纹贴图、不接 litpanel）；
    ///   ② 统一标题条 = card(#4A3B28) 底 + cardBd(#C9A55A) 2px 边 + gold 标题左对齐（条 x10 y8 高 38、控件 y13 高 28 ⇒ 中线 27）；
    ///   ③ 浅底（木面）字用 ink/inkDim、深盒用 white/subWarm/gold；
    ///   ④ 组件：主按钮 btnPri+gold+white、次按钮 btnDark+goldDim+gold、危险钮 btnDanger、弹窗盒 card+cardBd。
    ///
    /// 本锁只钉「共享件口径 + 面板接入标题条 + 旧硬编码橙已清除」，逐面板布局不在锁面（靠端内截图验）。
    /// </summary>
    public sealed class UiReskinB32PanelLockTests
    {
        private static readonly string[] PanelFilesWithTitleBar =
        {
            "AdminPanel.cs", "PresentationTuningPanel.cs", "PresentationExportPanel.cs", "PresentationResourcePicker.cs",
            "SkillForgePanel.cs", "AwakenPanel.cs", "TunePanel.cs", "SkillLibraryAdminPanel.cs",
        };

        private static readonly string[] BrowserFiles =
        {
            "AnimBrowser.cs", "SoundBrowser.cs",
        };

        [Fact]
        public void UiReskinTokens_ArePrecompensatedReskinHex()
        {
            // B32 token 块必须全部走 Reskin("#RRGGBB")（预补偿，K() 后上屏 == tokens 目标色）；
            // 关键色逐位对齐 tokens（木面/外框/标题条/金/墨/按钮）。
            string cls = SourceLockKit.StripComments(Block(Raw("DdUiKit.cs"), "public static class UiReskin"));
            Assert.Contains("public static readonly Color Wood = Reskin(\"#B9A077\");", cls);
            Assert.Contains("public static readonly Color WoodDk = Reskin(\"#6B5638\");", cls);
            Assert.Contains("public static readonly Color Card = Reskin(\"#4A3B28\");", cls);
            Assert.Contains("public static readonly Color CardBd = Reskin(\"#C9A55A\");", cls);
            Assert.Contains("public static readonly Color Gold = Reskin(\"#F0D080\");", cls);
            Assert.Contains("public static readonly Color Ink = Reskin(\"#3A2C1C\");", cls);
            Assert.Contains("public static readonly Color InkDim = Reskin(\"#483722\");", cls);
            Assert.Contains("public static readonly Color BtnPri = Reskin(\"#8C5222\");", cls);
            Assert.Contains("public static readonly Color BtnDark = Reskin(\"#5C4A32\");", cls);
            Assert.Contains("public static readonly Color BtnDanger = Reskin(\"#702E24\");", cls);
            Assert.Contains("public static readonly Color SelRow = Reskin(\"#685232\");", cls);
            Assert.Contains("public static readonly Color RowWarm = Reskin(\"#423223\");", cls);
            // 变异自证：写死 RGB 而不是 hex（不走预补偿）的写法不得出现
            Assert.DoesNotContain("Wood = new Color(", cls);
            Assert.DoesNotContain("Reskin(\"#B9A077\") == null", cls);
        }

        [Fact]
        public void WoodPanelFactory_IsFlatWood_WoodDkBorder_NoTextureNoLitPanel()
        {
            string wood = Body("public static RectTransform NewWoodPanel(");
            Assert.Contains("UiReskin.Wood, RoundSprite(cornerRadius), Image.Type.Sliced, true);", wood);
            Assert.Contains("new Vector2(size.x + 6f, size.y + 6f), cornerRadius,", wood);
            Assert.Contains("UiReskin.WoodDk);", wood);
            // 反假绿（三条回潮闸）：不得取木纹贴图 / 不得接 litpanel / 不得回落发黑木
            Assert.DoesNotContain("PanelSprite()", wood);
            Assert.DoesNotContain("ApplyLitPanelMaterial", wood);
            Assert.DoesNotContain("FallbackWoodDark", wood);

            // 变异自证：把 Bg 颜色改回贴图 tint（NativePalette.White + plate）⇒ 上面的正向断言必红
            string mutated = wood.Replace("UiReskin.Wood, RoundSprite(cornerRadius), Image.Type.Sliced, true);",
                "NativePalette.White, plate, Image.Type.Sliced, true);");
            Assert.NotEqual(wood, mutated);
            Assert.DoesNotContain("UiReskin.Wood, RoundSprite(cornerRadius), Image.Type.Sliced, true);", mutated);
        }

        [Fact]
        public void TitleBar_GeometryAndColors_PerTokensSection2()
        {
            string bar = Body("public static RectTransform NewTitleBar(");
            Assert.Contains("const float barX = 10f;", bar);
            Assert.Contains("const float barY = 8f;", bar);
            Assert.Contains("const float barH = 38f;", bar);
            Assert.Contains("const float ctlH = 28f;", bar);
            Assert.Contains("const float padLeft = 16f;", bar);
            Assert.Contains("barImg.color = K(UiReskin.Card);", bar);
            Assert.Contains("UiReskin.CardBd, 5f, 2f, false);", bar);           // 金边 2px
            Assert.Contains("UiReskin.Gold, TextAnchor.MiddleLeft", bar);      // 金标题左对齐
            Assert.Contains("titleText.fontStyle = FontStyle.Bold;", bar);
            // 垂直中线：标题 y = barY + (barH - ctlH) / 2 = 8 + 5 = 13（控件高 28 → 中线 27）
            Assert.Contains("-(barY + (barH - ctlH) * 0.5f)", bar);

            string chip = Body("public static TMP_Text NewTitleChip(");
            Assert.Contains("img.color = K(UiReskin.BtnDark);", chip);
            Assert.Contains("UiReskin.GoldDim, 4f, 1f, false);", chip);         // chip 暗金 1px 边
            Assert.Contains("UiReskin.White,", chip);
        }

        [Fact]
        public void Panels_UseTitleBar_AndNoHardcodedOrangeTitleLeft()
        {
            for (int i = 0; i < PanelFilesWithTitleBar.Length; i++)
            {
                string code = Code(PanelFilesWithTitleBar[i]);
                Assert.Contains("DdUiKit.NewTitleBar(", code);
                Assert.DoesNotContain("new Color(1f, 0.72f, 0.32f", code);   // 旧硬编码橙标题（木纹上 1.7:1）不得回潮
            }
            for (int i = 0; i < BrowserFiles.Length; i++)
            {
                string code = Code(BrowserFiles[i]);
                Assert.Contains("UiReskin.CardBd", code);
                Assert.Contains("UiReskin.Wood", code);
                Assert.Contains("UiReskin.WoodDk", code);
            }
            // PhantomChoicePanel 的标题条是手建的（子节点名 TitleBar / TitleBarBorder，同 §2 几何与配色）
            string phantom = Code("PhantomChoicePanel.cs");
            Assert.Contains("\"TitleBar\"", phantom);
            Assert.Contains("\"TitleBarBorder\"", phantom);
            Assert.Contains("UiReskin.CardBd, 5f, 2f, false);", phantom);

            // AlertModal 是纯弹窗：走弹窗盒 + 主按钮，不接面板标题条
            string alert = Code("AlertModal.cs");
            Assert.Contains("DdUiKit.PaintDialogBox(panel);", alert);
            Assert.Contains("DdUiKit.PaintPrimaryButton(closeButton);", alert);
        }

        [Fact]
        public void ButtonSkinHelpers_PrimarySecondaryDanger_PerTokens()
        {
            string primary = Body("public static void PaintPrimaryButton(");
            Assert.Contains("PaintGlassButton(btn, UiReskin.BtnPri, UiReskin.Gold, UiReskin.White, true, 2f);", primary);
            string secondary = Body("public static void PaintSecondaryButton(");
            Assert.Contains("PaintGlassButton(btn, UiReskin.BtnDark, UiReskin.GoldDim, UiReskin.Gold, false, 1f);", secondary);
            string danger = Body("public static void PaintDangerButton(");
            Assert.Contains("PaintGlassButton(btn, UiReskin.BtnDanger, UiReskin.DangerBd, UiReskin.White, true, 1.5f);", danger);

            string dialog = Body("public static void PaintDialogBox(");
            Assert.Contains("RepaintPanel(box, UiReskin.Card, UiReskin.CardBd, 8f, 4f);", dialog);

            // 变异自证：主按钮若退回旧玻璃默认（不回填 btnPri/白字）即失锁
            string mutated = primary.Replace("UiReskin.BtnPri, UiReskin.Gold, UiReskin.White", "NativePalette.TabGlassIdle, UiReskin.GoldDim, UiReskin.Gold");
            Assert.NotEqual(primary, mutated);
        }

        [Fact]
        public void Dialogs_UseCardDialogBox_NeverWoodOnConfirm()
        {
            string[] dialogPanels = { "AlertModal.cs", "AwakenPanel.cs", "TunePanel.cs", "AdminPanel.cs", "SkillForgePanel.cs" };
            for (int i = 0; i < dialogPanels.Length; i++)
            {
                Assert.Contains("DdUiKit.PaintDialogBox(", Code(dialogPanels[i]));
            }
        }

        // ---------------- 助手 ----------------

        private static string Raw(string fileName)
        {
            string p = Path.Combine(RepoRoot(), "src", fileName);
            return File.ReadAllText(p).Replace("\r\n", "\n");
        }

        private static string Code(string fileName)
        {
            return SourceLockKit.StripComments(Raw(fileName));
        }

        private static string Body(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(Code("DdUiKit.cs"), signature));
        }

        private static string Block(string code, string signature)
        {
            return SourceLockKit.ExtractMethodBody(code, signature);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
