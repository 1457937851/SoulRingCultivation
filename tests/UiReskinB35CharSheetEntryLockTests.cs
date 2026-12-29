using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B35 · 角色界面入口按钮改 Legacy 页签样式（真源 .scratch/mp-ui-reskin/b35-report.md）。
    ///
    /// 尘的反馈：角色页技能子页签右上角入口钮（成长路线 / 管理 / 演出精调 / 魂技工坊）与幻影选择齿轮「设置」，
    /// 在 B31 之后仍吃新全局色板（NativePalette 深棕+金边），与旁边「属性/技能/魂骨」页签（B31 冻结的
    /// Legacy 页签：冷灰/深琥珀金底 + 橙金顶线 + TabGlass 字色）格格不入。
    ///
    /// 本锁：
    ///   ① 5 处角色界面入口构钮（4 个 BuildEntry：GrowthRoute / Admin / PresentationTuning / SkillForge
    ///      + PhantomChoicePanel.BuildGear 齿轮「设置」）的 NativeTab 必须传 UiSkinPalette.Legacy；
    ///   ② 这 5 个构钮方法体内不得出现新全局色板 NativePalette.（只许 NativePaletteLegacy. 或 UiSkinPalette.Legacy）；
    ///   ③ 入口钮字色不得被覆写（交给 DdTabButton 按 Legacy 皮肤态色走，与角色页签一致）；
    ///   ④ 工坊 ForgeTab 的入口分支：SkillForgeEntry 走 Legacy 且不套 SetActionButtonLook；面板内其余按钮不变；
    ///   ⑤ 管理入口的 hover 取 Legacy 色板（面板内部其它按钮仍走 Reskin 色板）；
    ///   ⑥ SkillLibraryAdminPanel 入口宿主在 AdminPanel（Reskin 面板）⇒ 保持 Reskin 默认皮肤，不得改 Legacy（B35 回退锁）；
    ///   ⑦ 变异自证（锁自称 ≠ 锁有效）。
    /// </summary>
    public sealed class UiReskinB35CharSheetEntryLockTests
    {
        private static readonly string[] EntryFiles =
        {
            "GrowthRoutePanel.cs", "AdminPanel.cs", "PresentationTuningPanel.cs",
            "SkillForgePanel.cs", "PhantomChoicePanel.cs",
        };

        [Fact]
        public void EntryButtons_PassLegacySkin_AndNeverReferenceNewPalette()
        {
            string[] entryNames =
            {
                "GrowthRouteEntry", "AdminPanelEntry", "PresTuningEntry",
                "SkillForgeEntry", "PhantomChoiceGear",
            };

            for (int i = 0; i < EntryFiles.Length; i++)
            {
                string code = Code(EntryFiles[i]);
                string body = EntryMethodBody(EntryFiles[i], code);
                Assert.True(body.Length > 0, EntryFiles[i] + " 未取到入口构建方法体");
                // 魂技工坊入口经 ForgeTab 的 Legacy 分支（见 ForgeEntryTab_LegacyBranch 一例）；其余 4 处直接传 Legacy。
                if (EntryFiles[i] == "SkillForgePanel.cs")
                {
                    Assert.Contains("ForgeTab(skillsView, \"SkillForgeEntry\", \"魂技工坊\"", body);
                    Assert.DoesNotContain("DdUiKit.NativeTab(", body);
                }
                else
                {
                    Assert.Contains("DdUiKit.UiSkinPalette.Legacy", body);
                }
                // 入口方法体内不得引用新全局色板（(?<!Legacy) 排除 NativePaletteLegacy.）
                Assert.Empty(Regex.Matches(body, @"(?<!Legacy)\bNativePalette\."));
                // 字色不再被覆写（交给 DdTabButton 的 Legacy 态色，与角色页签同色）
                Assert.DoesNotContain("entryLabel", body);
                Assert.DoesNotContain(".color =", body);
                Assert.Contains(entryNames[i], body);
            }

            // 变异自证：GrowthRoutePanel 去掉 Legacy 参数 ⇒ ① 判红
            string growth = EntryMethodBody("GrowthRoutePanel.cs", Code("GrowthRoutePanel.cs"));
            string mutated = growth.Replace(",\n                DdUiKit.UiSkinPalette.Legacy", "");
            Assert.NotEqual(growth, mutated);
            Assert.DoesNotContain("DdUiKit.UiSkinPalette.Legacy", mutated);
        }

        [Fact]
        public void ForgeEntryTab_LegacyBranch_SkipsActionButtonLook_OtherButtonsUnchanged()
        {
            string panel = Code("SkillForgePanel.cs");
            string helper = SourceLockKit.ExtractMethodBody(panel,
                "private static Button ForgeTab(\n            Transform parent,\n            string name,\n            string label,\n            Vector2 pos,\n            Vector2 size,\n            int fontSize,\n            out TMP_Text tmpLabel)");

            Assert.Contains("string.Equals(name, \"SkillForgeEntry\", StringComparison.Ordinal)", helper);
            Assert.Contains("? DdUiKit.UiSkinPalette.Legacy : null;", helper);
            Assert.Contains("Button btn = DdUiKit.NativeTab(parent, name, label, pos, size, fontSize, out tmpLabel, skin);", helper);
            Assert.Contains("if (skin == null) DdUiKit.SetActionButtonLook(btn);", helper);

            // 工坊面板内动作按钮仍全部经 ForgeTab（直调 NativeTab 只剩包装器 + CatBtn 两处）
            Assert.Equal(2, CountOf(panel, "DdUiKit.NativeTab("));
            Assert.Equal(1, CountOf(panel, "SetActionButtonLook("));

            // 变异自证：把入口分支去掉（无条件套 ActionLook）⇒ 守卫行失锁
            string mutated = helper.Replace("if (skin == null) DdUiKit.SetActionButtonLook(btn);",
                "DdUiKit.SetActionButtonLook(btn);");
            Assert.NotEqual(helper, mutated);
            Assert.DoesNotContain("if (skin == null) DdUiKit.SetActionButtonLook(btn);", mutated);
        }

        [Fact]
        public void EntryHoverFeedback_UsesLegacyPalette_PanelButtonsKeepReskin()
        {
            string admin = Code("AdminPanel.cs");
            string adminEntry = EntryMethodBody("AdminPanel.cs", admin);
            Assert.Contains("ApplyEntryLegacyFeedback(btn, btn.colors.normalColor);", adminEntry);
            string adminLegacy = SourceLockKit.ExtractMethodBody(admin, "private static void ApplyEntryLegacyFeedback(Button btn, Color baseColor)");
            Assert.Contains("DdUiKit.NativePaletteLegacy.FrameHi", adminLegacy);
            // 面板内部按钮的 ApplyFeedback 仍走 Reskin 色板
            string adminInner = SourceLockKit.ExtractMethodBody(admin, "private static void ApplyFeedback(Button btn, Color baseColor)");
            Assert.Contains("DdUiKit.NativePalette.FrameHi", adminInner);

            // SkillLibraryAdmin 入口宿主在 AdminPanel「模板库」页签（AdminPanel 已是 Reskin 新风格）
            // ⇒ 入口保持 NativeTab 默认（Reskin）皮肤，不得改 Legacy（B35 回退锁，含变异自证）。
            string lib = Code("SkillLibraryAdminPanel.cs");
            string libEntry = EntryMethodBody("SkillLibraryAdminPanel.cs", lib);
            Assert.DoesNotContain("UiSkinPalette.Legacy", libEntry);
            Assert.DoesNotContain("ApplyEntryLegacyFeedback", lib);
            Assert.Contains("ApplyFeedback(btn, btn.colors.normalColor);", libEntry);
            Assert.Contains("DdUiKit.NativePalette.BodyText", libEntry);
            Assert.Contains("out TMP_Text entryLabel);", libEntry);
            string libInner = SourceLockKit.ExtractMethodBody(lib, "private static void ApplyFeedback(Button btn, Color baseColor)");
            Assert.Contains("DdUiKit.NativePalette.TabGlassActive", libInner);
            // 变异自证：把 SkillLibraryAdmin 入口改回 Legacy ⇒ 上面的反向断言必红
            string libMutated = libEntry.Replace("out TMP_Text entryLabel);",
                "out TMP_Text entryLabel, DdUiKit.UiSkinPalette.Legacy);");
            Assert.NotEqual(libEntry, libMutated);
            Assert.Contains("UiSkinPalette.Legacy", libMutated);

            // 管理入口不再亮红（与其它入口/角色页签字色统一）
            Assert.DoesNotContain("NativePalette.WarnRed", adminEntry);
        }

        // ---------------- 助手 ----------------

        private static string EntryMethodBody(string fileName, string code)
        {
            if (fileName == "PhantomChoicePanel.cs")
                return SourceLockKit.ExtractMethodBody(code, "public static void BuildGear(Transform wuhunPlate, Vector2 cardSize)");
            return SourceLockKit.ExtractMethodBody(code, "public static void BuildEntry(RectTransform skillsView)");
        }

        private static string Code(string fileName)
        {
            string p = Path.Combine(RepoRoot(), "src", fileName);
            return SourceLockKit.StripComments(File.ReadAllText(p).Replace("\r\n", "\n"));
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
