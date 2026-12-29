using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // B7 · T2（2026-12-23，尘拍板）：主面板右下预设条「当前预设」高亮。
    //   · mockup v4 注释：「当前 1 用暗橙加粗」（样图 RGB 142,78,26）。
    //   · 语义：「当前预设」= 上次 apply（TryApplyPreset）或保存（TrySavePreset）落到的预设号（1..6）；
    //     没记（0）就无高亮；改当前路线 / 清除该预设 / 换魂 / 重登 → 归 0。
    //   · 纯会话态（GrowthRouteRuntime 静态字段，不落盘、不进 WorldProfile ⇒ 无换包边界）。
    //
    // 为什么源码锁：GrowthRouteRuntime / GrowthRoutePanel 是宿主程序集（引 Unity），tests 载不进来
    // （仓内先例 GrowthRoutePanelLockTests / PlayerBudgetRulesTests.SourceLock_*）。
    // 每条锁配变异自证负控。
    // ============================================================================================
    public sealed class GrowthRoutePresetHighlightLockTests
    {
        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path);
        }

        // ---------------- 1. GrowthRouteRuntime：会话态 + 记账挂点 ----------------

        private static bool RuntimeInvariant(string code)
        {
            return code.Contains("public static int CurrentPresetIndex(SoulState soul)")
                && code.Contains("private static void SetCurrentPreset(SoulState soul, int indexOneBased)")
                && code.Contains("s_currentPresetIndex = 0;")
                && code.Contains("s_currentPresetSoulId = \"\";")
                // apply 到的预设 = 当前预设
                && code.Contains("if (applied) SetCurrentPreset(soul, indexOneBased);")
                // 保存到的预设 = 当前预设（空 wire = 清除该位 ⇒ 取消）
                && code.Contains("else SetCurrentPreset(soul, indexOneBased);")
                // 改单槽 / 保存当前路线 ⇒ 取消高亮
                && code.Contains("if (saved) SetCurrentPreset(soul, 0);")
                // 清除该预设 ⇒ 取消高亮
                && code.Contains("if (cleared && CurrentPresetIndex(soul) == indexOneBased) SetCurrentPreset(soul, 0);")
                // 换魂 ⇒ 取消高亮（OnSoulIdentityChanged 内；注释被 StripComments 剔除，这里只锁代码）
                && code.Contains("SetCurrentPreset(soul, 0);");
        }

        [Fact]
        public void SourceLock_Runtime_TracksCurrentPreset_OnApplySaveAndInvalidates()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "GrowthRouteRuntime.cs"));
            Assert.True(RuntimeInvariant(code),
                "GrowthRouteRuntime 必须记「上次 apply/保存到的预设」并在改路线/清除/换魂时归 0（B7 · T2）");
        }

        [Fact]
        public void SourceLock_Runtime_ApplyDoesNotRecord_IsCaught()
        {
            string raw = ReadSource("src", "GrowthRouteRuntime.cs");
            string mutated = raw.Replace("if (applied) SetCurrentPreset(soul, indexOneBased);", "// removed");
            Assert.True(mutated != raw, "变异自证：apply 记账行未命中替换");
            Assert.False(RuntimeInvariant(SourceLockKit.StripComments(mutated)), "apply 不记账必须被锁判红");
        }

        [Fact]
        public void SourceLock_Runtime_ResetOnExitWorldState_ClearsHighlight()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "GrowthRouteRuntime.cs"));
            int start = code.IndexOf("public static void ResetOnExitWorldState()", StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到 ResetOnExitWorldState");
            int end = code.IndexOf("public static void ApplyAuthoritativeGrowth", start, StringComparison.Ordinal);
            Assert.True(end > start, "找不到 ResetOnExitWorldState 的下一个锚");
            string body = code.Substring(start, end - start);
            Assert.Contains("s_currentPresetIndex = 0;", body);
            Assert.Contains("s_currentPresetSoulId = \"\";", body);
        }

        // ---------------- 2. GrowthRoutePanel：预设条当前数字暗橙加粗 + 缓存签名带当前预设 ----------------

        private static bool PanelInvariant(string code)
        {
            return code.Contains("GrowthRouteRuntime.CurrentPresetIndex(soul)")
                && code.Contains("|cur=\" + currentPreset")
                && code.Contains("if (index == currentPreset)")
                && code.Contains("DdUiKit.GlassButtonLabel(b)")
                && code.Contains("presetLabel.color = DdUiKit.K(ColPresetCurrent);")
                && code.Contains("presetLabel.fontStyle = FontStyles.Bold;")
                && code.Contains("ColPresetCurrent = Comp(new Color(0.557f, 0.306f, 0.102f, 1f));");
        }

        [Fact]
        public void SourceLock_Panel_PresetBar_HighlightsCurrentPreset_DarkOrangeBold()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "GrowthRoutePanel.cs"));
            Assert.True(PanelInvariant(code),
                "预设条当前预设数字必须暗橙加粗（mockup v4），且刷新签名要带当前预设（否则 apply 后高亮不刷新）");
        }

        [Fact]
        public void SourceLock_Panel_PresetBar_NoBold_IsCaught()
        {
            string raw = ReadSource("src", "GrowthRoutePanel.cs");
            string mutated = raw.Replace("presetLabel.fontStyle = FontStyles.Bold;", "// removed");
            Assert.True(mutated != raw, "变异自证：粗体行未命中替换");
            Assert.False(PanelInvariant(SourceLockKit.StripComments(mutated)), "去掉加粗必须被锁判红");
        }

        [Fact]
        public void SourceLock_Panel_PresetBar_SignatureWithoutCurrentPreset_IsCaught()
        {
            string raw = ReadSource("src", "GrowthRoutePanel.cs");
            string mutated = raw.Replace("\"|cur=\" + currentPreset.ToString(CultureInfo.InvariantCulture)", "\"\"");
            Assert.True(mutated != raw, "变异自证：签名锚未命中替换");
            Assert.False(PanelInvariant(SourceLockKit.StripComments(mutated)), "签名不带当前预设必须被锁判红");
        }

        // ---------------- 3. 语义注释存在（口径可查） ----------------

        [Fact]
        public void SourceLock_Panel_PresetCurrentColor_IsMockupDarkOrange()
        {
            string raw = ReadSource("src", "GrowthRoutePanel.cs");
            Assert.Contains("B7 · T2", raw);
            Assert.Contains("RGB 142,78,26", raw); // 样图 dark orange
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
