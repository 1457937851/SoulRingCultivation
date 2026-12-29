using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 参考图配色锁（口径来源：端内像素实测 + 尘拍板）。
    ///
    /// 关键结论（2026-12-08 端内实测，防后来者重新踩坑）：K() 已经承担线性化，**常量本值就是上屏值**：
    ///   ① 未反演的 Hex() 常量上屏精确（Num #FFCE00 → 实测 #F8C924、FrameStrong #8C6422 → 混叠后精确）；
    ///   ② 经 Pow(v, 1/2.2) 预反演过的常量上屏 = Pow(目标, 1/2.2) 明显偏亮
    ///      （PanelDark #25292C → 实测 #6E7170、CardFill #171A1D → #5A5D5B、DimText #B4B4B4 → #DEE3E8）。
    /// 所以 DisplayHex 已改为恒等口径，锁一律断言「常量 == 目标 sRGB」（±2/255），不做 K 回代。
    ///
    /// 覆盖：
    ///   ① 上屏值锁——每个目标色断言常量逐通道等于参考图采样 hex（容差 ±2/255）；
    ///   ② Display/DisplayHex 恒等公式锁——禁任何 1/2.2 反演，全文件 Pow(Clamp01(c.)) 只剩 K()；
    ///   ③ 「对得上不动」锁——Num/Accent/TabIdleText/TabActiveText/FrameHi/FrameStrong/White 保持原始 Hex 口径；
    ///   ④ 页签状态切换锁——DdTabButton 在 Selected/Disabled 态同时换 Bg 底色与激活档金框。
    /// </summary>
    public sealed class UiRefreshSkinPaletteLockTests
    {
        private const string KitFile = "DdUiKit.cs";

        // B31：上屏目标表改为「成长路线风格」新 NativePalette 的 Reskin("#hex") 目标值
        // （真源 .scratch/mp-ui-reskin/mockups/mockup-style-tokens.md；角色冻结色板旧值见 NativePaletteLegacy）。
        private static readonly Tuple<string, int, int, int>[] PaletteTargets =
        {
            Tuple.Create("Label", 0xF0, 0xD0, 0x80),
            Tuple.Create("DimText", 0xD0, 0xC2, 0xA8),
            Tuple.Create("BronzeTrack", 0x34, 0x2A, 0x1E),
            Tuple.Create("TabIdleBg", 0x5C, 0x4A, 0x32),
            Tuple.Create("TabActiveBg", 0x8C, 0x52, 0x22),
            Tuple.Create("ModeIdleBg", 0x5C, 0x4A, 0x32),
            Tuple.Create("ModeActiveBg", 0x8C, 0x52, 0x22),
            Tuple.Create("ModeIdleText", 0xF0, 0xD0, 0x80),
            Tuple.Create("ModeActiveText", 0xEB, 0xE1, 0xCD),
            Tuple.Create("TabIdleFrame", 0xAA, 0x94, 0x69),
            Tuple.Create("TabActiveFrame", 0xF0, 0xD0, 0x80),
            Tuple.Create("ModeIdleFrame", 0xAA, 0x94, 0x69),
            Tuple.Create("ModeActiveFrame", 0xF0, 0xD0, 0x80),
            Tuple.Create("CardFill", 0x4A, 0x3B, 0x28),
            Tuple.Create("CardFrame", 0x6B, 0x56, 0x38),
            Tuple.Create("SlotFill", 0xAC, 0x96, 0x70),
            Tuple.Create("SlotFrame", 0x6B, 0x56, 0x38),
            Tuple.Create("Num", 0xF0, 0xD0, 0x80),
            Tuple.Create("Accent", 0xF0, 0xD0, 0x80),
            Tuple.Create("FrameStrong", 0x6B, 0x56, 0x38),
            Tuple.Create("FrameHi", 0xC9, 0xA5, 0x5A),
            Tuple.Create("FrameWeak", 0x76, 0x64, 0x48),
            Tuple.Create("TabGlassIdle", 0x5C, 0x4A, 0x32),
            Tuple.Create("TabGlassActive", 0x8C, 0x52, 0x22),
            Tuple.Create("TabGlassIdleText", 0xF0, 0xD0, 0x80),
            Tuple.Create("TabGlassActiveText", 0xEB, 0xE1, 0xCD),
            Tuple.Create("CardGlassFill", 0x4A, 0x3B, 0x28),
            Tuple.Create("ScrollGlassFill", 0x34, 0x2A, 0x1E),
            Tuple.Create("ScrollWoodFill", 0x34, 0x2A, 0x1E),
            Tuple.Create("FallbackWood", 0xB9, 0xA0, 0x77),
            Tuple.Create("Gold", 0xF0, 0xD0, 0x80),
            Tuple.Create("Dim", 0xBE, 0xB2, 0x9E),
            Tuple.Create("BodyText", 0xEB, 0xE1, 0xCD),
            Tuple.Create("PassiveText", 0x94, 0xCE, 0xEC),
            Tuple.Create("ActiveText", 0xEB, 0xE1, 0xCD),
            Tuple.Create("Good", 0x7E, 0xD8, 0x8C),
            Tuple.Create("WarnText", 0xFF, 0xAA, 0x98),
            Tuple.Create("WarnRed", 0xFF, 0xAA, 0x98),
            Tuple.Create("DisabledBg", 0x4A, 0x3B, 0x28),
            Tuple.Create("DisabledText", 0xC8, 0xC0, 0xB0),
        };

        // B31：角色冻结色板（NativePaletteLegacy）关键项旧值字面量——像素不变，逐句钉死。
        private static readonly string[] LegacyLiteralLocks =
        {
            "public static readonly Color Num = Hex(\"#FFCE00\");",
            "public static readonly Color Accent = Hex(\"#FFD98C\");",
            "public static readonly Color FrameHi = Hex(\"#E39E53\");",
            "public static readonly Color FrameStrong = Hex(\"#8C6422\");",
            "public static readonly Color FrameWeak = Hex(\"#6B5A32\");",
            "public static readonly Color DimText = DisplayHex(\"#D8D8D8\");",
            "public static readonly Color TabIdleFrame = DisplayHex(\"#AD841E\", GlassEdgeAlpha);",
            "public static readonly Color TabActiveFrame = DisplayHex(\"#AD6707\", GlassEdgeAlpha);",
            "public static readonly Color TabGlassIdle = new Color(0.16f, 0.16f, 0.17f, GlassAlpha);",
            "public static readonly Color TabGlassActive = new Color(0.55f, 0.35f, 0.06f, 0.92f);",
            "public static readonly Color TabGlassIdleText = new Color(0.91f, 0.87f, 0.78f, 1f);",
            "public static readonly Color TabGlassActiveText = new Color(1f, 0.96f, 0.85f, 1f);",
            "public static readonly Color CardGlassFill = new Color(0.13f, 0.13f, 0.14f, GlassAlpha);",
            "public static readonly Color ScrollGlassFill = new Color(0.10f, 0.09f, 0.08f, ScrollListAlpha);",
            "public static readonly Color SlotGlassFill = new Color(0.10f, 0.10f, 0.11f, GlassAlpha);",
            "public static readonly Color DisabledBg = new Color(0.11f, 0.12f, 0.14f, GlassAlpha);",
            "public static readonly Color DisabledText = new Color(0.56f, 0.55f, 0.50f, 0.85f);",
            "public static readonly Color BodyText = new Color(0.949f, 0.949f, 0.949f, 1f);",
            "public static readonly Color White = Hex(\"#FFFFFF\");",
        };

        [Fact]
        public void Palette_ConstantsEqualReferenceScreenTargets()
        {
            string code = PaletteClass(KitCode(), "NativePalette");
            for (int i = 0; i < PaletteTargets.Length; i++)
            {
                var t = PaletteTargets[i];
                AssertConstantMatchesScreenTarget(code, t.Item1, t.Item2, t.Item3, t.Item4);
            }
        }

        [Fact]
        public void LegacyPalette_StaysFrozen_OldScreenTargets()
        {
            // B31：角色界面冻结色板（NativePaletteLegacy）必须保留换肤前的原值（逐句字面量）。
            string legacy = PaletteClass(KitCode(), "NativePaletteLegacy");
            for (int i = 0; i < LegacyLiteralLocks.Length; i++)
            {
                Assert.Contains(LegacyLiteralLocks[i], legacy);
            }
        }

        [Fact]
        public void DisplayHelpers_AreIdentity_NoInverseGamma()
        {
            string code = KitCode();
            string display = Body("private static Color Display(float r, float g, float b, float a = 1f)");
            // 恒等口径：K() 已线性化 ⇒ Display 里不许再有任何 gamma 运算（预反演会让上屏整体偏亮一档）
            Assert.DoesNotContain("Mathf.Pow", display);
            Assert.Equal(3, CountOf(display, "Mathf.Clamp01("));
            string displayHex = Body("private static Color DisplayHex(string hex, float a = 1f)");
            Assert.Contains("return Display(", displayHex);
            // B31：1/2.2 预补偿只允许出现在 Reskin() 一处（恰 3 句），与 GrowthRoutePanel.Comp 同口径；
            // 按 R/G/B 通道线性化的 Pow 只剩 K() 一份（3 句）。
            string reskin = Body("private static Color Reskin(string hex, float a = 1f)");
            Assert.Equal(3, CountOf(code, "1f / 2.2f"));
            Assert.Equal(3, CountOf(reskin, "1f / 2.2f"));
            Assert.Contains("Color t = DisplayHex(hex, a);", reskin);
            Assert.Equal(3, CountOf(code, "Mathf.Pow(Mathf.Clamp01(c."));
        }

        [Fact]
        public void UnchangedTokens_StayRawSrgbHex()
        {
            // B31：换肤后「写法口径」分两类——
            //   ① White 仍是纯白 Hex("#FFFFFF")（贴图 tint / ColorBlock 中性值，不参与换肤）；
            //   ② 其余既有语义 token 在**新** NativePalette 里一律 Reskin("#RRGGBB") 预补偿写法；
            //   ③ **旧** NativePaletteLegacy 保留换肤前的 Hex/DisplayHex 原写法（角色界面冻结）。
            string code = KitCode();
            string newP = PaletteClass(KitCode(), "NativePalette");
            string legacy = PaletteClass(code, "NativePaletteLegacy");
            Assert.Contains("public static readonly Color White = Hex(\"#FFFFFF\");", newP);
            Assert.Contains("public static readonly Color Num = Reskin(\"#F0D080\");", newP);
            Assert.Contains("public static readonly Color Accent = Reskin(\"#F0D080\");", newP);
            Assert.Contains("public static readonly Color TabIdleText = Reskin(\"#D0C2A8\");", newP);
            Assert.Contains("public static readonly Color TabActiveText = Reskin(\"#EBE1CD\");", newP);
            Assert.Contains("public static readonly Color FrameHi = Reskin(\"#C9A55A\");", newP);
            Assert.Contains("public static readonly Color FrameStrong = Reskin(\"#6B5638\");", newP);
            Assert.Contains("public static readonly Color Num = Hex(\"#FFCE00\");", legacy);
            Assert.Contains("public static readonly Color Accent = Hex(\"#FFD98C\");", legacy);
            Assert.Contains("public static readonly Color TabIdleText = Hex(\"#D1C7B2\");", legacy);
            Assert.Contains("public static readonly Color TabActiveText = Hex(\"#FFF3D6\");", legacy);
            Assert.Contains("public static readonly Color FrameHi = Hex(\"#E39E53\");", legacy);
            Assert.Contains("public static readonly Color FrameStrong = Hex(\"#8C6422\");", legacy);
            Assert.Contains("public static readonly Color White = Hex(\"#FFFFFF\");", legacy);
        }

        [Fact]
        public void TabFrame_PerStateSync_UsesDisabledAsActive()
        {
            string code = KitCode();
            // 模式切换行（Mode* 色对）走大钮金框档，其余页签走页签金框档
            // B31：NativeTab 自定义重载改经 skin 句柄 p（null ⇒ UiSkinPalette.Reskin，默认路径等价换肤后新色板）
            Assert.Contains("bool modeRow = idleBg == p.ModeIdleBg;", code);
            Assert.Contains("Color idleFrame = modeRow ? p.ModeIdleFrame : p.TabIdleFrame;", code);
            Assert.Contains("Color activeFrame = modeRow ? p.ModeActiveFrame : p.TabActiveFrame;", code);
            Assert.Contains("AddComponent<DdTabButton>()", code);
            // 两态承载：Bg 底色 + 外框金色都由 DdTabButton 换（ColorBlock 退化为恒白明暗乘法）
            Assert.Contains("btn.BgImage = bgImg;", code);
            Assert.Contains("btn.IdleBgColor = idleBg;", code);
            Assert.Contains("btn.ActiveBgColor = activeBg;", code);

            // 状态切换：Selected/Disabled（全仓惯例 interactable=false = 当前页签）换激活档，颜色经 K() 上屏
            string raw = Kit();
            int i = raw.IndexOf("private sealed class DdTabButton : Button", StringComparison.Ordinal);
            Assert.True(i >= 0, "找不到 DdTabButton");
            string cls = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(raw, "private sealed class DdTabButton : Button", i));
            Assert.Contains("base.DoStateTransition(state, instant);", cls);
            Assert.Contains("state == SelectionState.Selected || state == SelectionState.Disabled", cls);
            Assert.Contains("if (FrameImage != null) FrameImage.color = K(active ? ActiveFrameColor : IdleFrameColor);", cls);
            Assert.Contains("if (BgImage != null) BgImage.color = K(active ? ActiveBgColor : IdleBgColor);", cls);
        }

        // ============================================================================================
        // 助手（与 UiRefreshSkinS3S4LockTests 同口径：剥注释 + 方法体抽取 + 上屏值断言）
        // ============================================================================================

        private static string Kit()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", KitFile)).Replace("\r\n", "\n");
        }

        private static string KitCode()
        {
            return SourceLockKit.StripComments(Kit());
        }

        private static string Body(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(Kit(), signature));
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        /// <summary>B31：取指定调色板类的类体（剥注释后）："NativePalette" 新值 / "NativePaletteLegacy" 冻结旧值。</summary>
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

        /// <summary>B31：解析「field = Reskin("#RRGGBB")」常量（新 NativePalette），断言 == 目标上屏 sRGB（±2/255）。</summary>
        private static void AssertConstantMatchesScreenTarget(string code, string field, int r, int g, int b)
        {
            string anchor = field + " = Reskin(\"#";
            int i = code.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(i >= 0, "找不到常量定义：" + field + " = Reskin(\"#RRGGBB\")");
            i += anchor.Length;
            Assert.True(i + 6 <= code.Length, "常量色值过短：" + field);
            string hex = code.Substring(i, 6);
            int cr = Convert.ToInt32(hex.Substring(0, 2), 16);
            int cg = Convert.ToInt32(hex.Substring(2, 2), 16);
            int cb = Convert.ToInt32(hex.Substring(4, 2), 16);
            AssertNear(field, "R", cr, r);
            AssertNear(field, "G", cg, g);
            AssertNear(field, "B", cb, b);
        }

        /// <summary>常量即上屏值（K() 已线性化，端内实测）：直接比对，容差 ±2/255（只容舍入）。</summary>
        private static void AssertNear(string field, string channel, int actual, int target)
        {
            Assert.True(Math.Abs(actual - target) <= 2,
                field + " " + channel + " 通道与参考图上屏值不一致：常量 " + actual + "，目标 " + target);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
