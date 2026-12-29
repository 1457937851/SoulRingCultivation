using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B31 · 全局换肤（第一轮）· 角色界面冻结锁。
    ///
    /// 口径（尘 2026-12-23 拍板）：**角色界面锁定不变，其余界面吃全局换肤色板。**
    ///   · 全局色板 = DdUiKit.NativePalette（成长路线风格，见 .scratch/mp-ui-reskin/mockups/mockup-style-tokens.md）；
    ///   · 角色冻结色板 = DdUiKit.NativePaletteLegacy（换肤前原值快照）；
    ///   · 共享工厂（NativeTab / NativeDivider / NativeScrollBox）带 `UiSkinPalette skin = null` 参数
    ///     （null ⇒ Reskin 全局），角色界面调用时显式传 `UiSkinPalette.Legacy`；
    ///   · 角色专用工厂（NativePlate / NativeSlot.Create / DdTooltip / NativePanelCard / NativeStatCard /
    ///     NativeResistCard / NativeDetailRow）直接读 NativePaletteLegacy；
    ///   · 范围外表面（成长路线 / HUD / 盾条 / 升级飘字）也读 Legacy（本轮不动它们）。
    ///
    /// 本锁 = 「角色界面不得引用新全局调色板 / 不得被全局换肤波及」的源码护栏。
    /// </summary>
    public sealed class UiReskinB31CharacterFreezeLockTests
    {
        private static readonly string[] CharacterFiles =
        {
            "CraftingTabHost.cs", "CraftingTabStatsView.cs", "CraftingTabEquipmentView.cs",
            "CraftingTabFoodQuickbarView.cs", "CraftingTabArrowQuickbarView.cs",
            "CraftingTabAppearanceView.cs", "CraftingTabBoneView.cs",
        };

        private static readonly string[] OutOfScopeFiles =
        {
            "GrowthRoutePanel.cs", "ShieldBarOverlay.cs", "HudQuickbarView.cs", "DouluoHud.cs", "DdLevelUpFx.cs",
        };

        [Fact]
        public void CharacterFiles_ReferenceOnlyLegacyPalette_NeverGlobalReskin()
        {
            // ① 7 个角色界面文件（剥注释后）不得出现新全局色板引用 `NativePalette.`（只许 NativePaletteLegacy.）
            for (int i = 0; i < CharacterFiles.Length; i++)
            {
                string code = Code(CharacterFiles[i]);
                int newRefs = Regex.Matches(code, @"(?<!Legacy)\bNativePalette\.").Count;
                int legacyRefs = Regex.Matches(code, @"\bNativePaletteLegacy\.").Count;
                Assert.True(newRefs == 0, CharacterFiles[i] + " 仍在引用换肤后的全局 NativePalette： " + newRefs + " 处（角色界面必须冻结）");
                Assert.True(legacyRefs > 0, CharacterFiles[i] + " 未引用 NativePaletteLegacy（角色冻结色板）——疑似参考表被整体替换");
            }
            // ② 真变异自证：把一处 Legacy 改回新 NativePalette ⇒ ① 判红
            string raw = Code("CraftingTabHost.cs");
            string mutated = raw.Replace("DdUiKit.NativePaletteLegacy.TabGlassIdleText",
                "DdUiKit.NativePalette.TabGlassIdleText");
            Assert.NotEqual(raw, mutated);
            Assert.True(Regex.Matches(mutated, @"(?<!Legacy)\bNativePalette\.").Count > 0);
        }

        [Fact]
        public void CharacterSharedFactoryCalls_PassLegacySkin()
        {
            // 共享工厂（NativeTab / NativeDivider / NativeScrollBox）在角色界面的每一处调用都必须传 UiSkinPalette.Legacy，
            // 否则默认走 Reskin 全局色板 ⇒ 角色界面变色。
            Assert.Equal(6, CountOf(Code("CraftingTabHost.cs"), "DdUiKit.UiSkinPalette.Legacy"));
            Assert.Equal(3, CountOf(Code("CraftingTabStatsView.cs"), "DdUiKit.UiSkinPalette.Legacy"));
            Assert.Equal(2, CountOf(Code("CraftingTabAppearanceView.cs"), "DdUiKit.UiSkinPalette.Legacy"));
            Assert.Equal(1, CountOf(Code("CraftingTabBoneView.cs"), "DdUiKit.UiSkinPalette.Legacy"));

            // 结构接线：共享工厂签名必须带 skin 参数且默认 null（⇒ Reskin），角色调用点传 Legacy 时无遗漏
            string kit = KitCode();
            Assert.Contains("Color activeBg,", kit);
            Assert.Contains("UiSkinPalette skin = null)", kit);
            Assert.Contains("float width, UiSkinPalette skin = null)", kit);   // NativeDivider
            Assert.Contains("bool plainEdge = false,", kit);
            Assert.Contains("UiSkinPalette p = skin ?? UiSkinPalette.Reskin;", kit);

            // NativeTab 的 7 参重载（out label）也必须有 skin 可选参，否则角色子页签只能走默认 Reskin
            string defaultTabBlock = SourceLockKit.ExtractMethodBlockIncludingSignature(kit, "public static Button NativeTab(");
            Assert.Contains("UiSkinPalette skin = null)", defaultTabBlock);
            Assert.Contains("skin != null", defaultTabBlock);
            Assert.Contains("skin.TabGlassIdle, skin.TabGlassActive, skin)", defaultTabBlock);

            // DdTabButton 的态色必须来自创建时写入的 Skin（不能在运行期回读全局色板 —— 否则角色页签 hover 就变色）
            Assert.Contains("public UiSkinPalette Skin;", kit);
            Assert.Contains("btn.Skin = p;", kit);
            Assert.Contains("UiSkinPalette p = Skin ?? UiSkinPalette.Reskin;", kit);
        }

        [Fact]
        public void CharacterOnlyFactories_ReadLegacyPalette()
        {
            // 角色专用工厂（grep 实核调用方只有 CraftingTab*）内部直接读 Legacy —— 调用点无需改。
            string kit = KitCode();
            string plate = Body(kit, "public static RectTransform NativePlate(");
            Assert.Contains("NativePaletteLegacy.FrameStrong", plate);
            Assert.Contains("NativePaletteLegacy.White : NativePaletteLegacy.FallbackWoodDark", plate);
            Assert.DoesNotContain("NativePalette.FrameStrong", plate);

            string slot = Body(kit, "public static NativeSlot Create(");
            Assert.Contains("DdUiKit.NativePaletteLegacy.SlotShadowEdge", slot);
            Assert.Contains("DdUiKit.NativePaletteLegacy.SlotGlassFill", slot);
            Assert.Contains("DdUiKit.NativePaletteLegacy.FrameHi", slot);
            Assert.Contains("DdUiKit.NativePaletteLegacy.Num", slot);

            string card = Body(kit, "public static NativePanelCard Create(");
            Assert.Contains("DdUiKit.NativePaletteLegacy.CardGlassEdge", card);
            Assert.Contains("DdUiKit.NativePaletteLegacy.CardGlassFill", card);

            string detail = Body(kit, "public static NativeDetailRow Create(");
            Assert.Contains("DdUiKit.NativePaletteLegacy.White", detail);
            Assert.Contains("DdUiKit.NativePaletteLegacy.DetailValueText", detail);

            string tooltip = Body(kit, "private void Build(Vector2 size)");
            Assert.Contains("DdUiKit.NativePaletteLegacy.BodyText", tooltip);
            Assert.Contains("DdUiKit.NativePaletteLegacy.Num", tooltip);
        }

        [Fact]
        public void OutOfScopeSurfaces_StayOnLegacyPalette()
        {
            // 成长路线（风格真源）／HUD／盾条／升级飘字不在本轮换肤范围 ⇒ 读 Legacy。
            for (int i = 0; i < OutOfScopeFiles.Length; i++)
            {
                string code = Code(OutOfScopeFiles[i]);
                int newRefs = Regex.Matches(code, @"(?<!Legacy)\bNativePalette\.").Count;
                int legacyRefs = Regex.Matches(code, @"\bNativePaletteLegacy\.").Count;
                Assert.True(newRefs == 0, OutOfScopeFiles[i] + " 引用了换肤后的全局 NativePalette：" + newRefs + " 处");
                Assert.True(legacyRefs > 0, OutOfScopeFiles[i] + " 未引用 NativePaletteLegacy");
            }
            // 真变异自证：成长路线把 Legacy 改回新 NativePalette ⇒ 判红（它外面还套着 Comp，再吃 Comp 就会双补偿）
            string growth = Code("GrowthRoutePanel.cs");
            string mutated = growth.Replace("Comp(DdUiKit.NativePaletteLegacy.BodyText)", "Comp(DdUiKit.NativePalette.BodyText)");
            Assert.NotEqual(growth, mutated);
            Assert.True(Regex.Matches(mutated, @"(?<!Legacy)\bNativePalette\.").Count > 0);
        }

        [Fact]
        public void GlobalPalette_IsCompensated_AndLegacyKeepsOldValues()
        {
            string kit = KitCode();
            string newP = PaletteClass(kit, "NativePalette");
            string legacy = PaletteClass(kit, "NativePaletteLegacy");

            // ① 新全局色板：除「不参与换肤」的 White / Ink* / Hud* 外，全部走 Reskin(...) 预补偿（上屏 = tokens sRGB）
            int reskinCount = CountOf(newP, "Reskin(\"#");
            Assert.True(reskinCount >= 40, "新 NativePalette 的 Reskin 常量过少：" + reskinCount);
            Assert.DoesNotContain("Hex(\"#FFCE00\")", newP);
            Assert.DoesNotContain("#FFD98C", newP);
            Assert.Contains("public static readonly Color White = Hex(\"#FFFFFF\");", newP);
            // HUD 四常量原样（不在换肤范围）
            Assert.Contains("HudSlotBorder = new Color(0.92f, 0.82f, 0.55f, 0.30f);", newP);

            // ② 旧色板 = 原值快照（抽查关键色相 + α 档）
            Assert.Contains("Num = Hex(\"#FFCE00\");", legacy);
            Assert.Contains("Accent = Hex(\"#FFD98C\");", legacy);
            Assert.Contains("FrameStrong = Hex(\"#8C6422\");", legacy);
            Assert.Contains("FrameHi = Hex(\"#E39E53\");", legacy);
            Assert.Contains("TabGlassActive = new Color(0.55f, 0.35f, 0.06f, 0.92f);", legacy);

            // ③ 富文本 HexTag 先经 K 折回上屏 sRGB（否则 Reskin 预补偿值直接进 <color> 会过亮）
            string hexTag = Body(kit, "public static string HexTag(Color c)");
            Assert.Contains("Color v = K(c);", hexTag);
            Assert.Contains("ByteHex(v.r)", hexTag);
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

        private static string KitCode()
        {
            return Code("DdUiKit.cs");
        }

        private static string Body(string code, string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(code, signature));
        }

        private static string PaletteClass(string code, string className)
        {
            string head = "public static class " + className + "\n";
            int start = code.IndexOf(head, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到调色板类：" + className);
            string next = className == "NativePalette" ? "public sealed class UiSkinPalette" : "public static class NativePalette";
            int end = code.IndexOf(next, start + head.Length, StringComparison.Ordinal);
            Assert.True(end > start, "找不到调色板类结尾：" + className);
            return code.Substring(start, end - start);
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
