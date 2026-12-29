using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B04 源码锁：觉醒面板三张奖池卡必须可点（鼠标点卡面 = 命中整卡 Button）。
    ///
    /// 背景（2026-12-17 诊断 D4）：`DdUiKit.NewGlassPanel` 的 `Bg` 图默认 `raycastTarget=false`
    /// （`NewImage(..., Image.Type.Sliced, false)`），而 `AwakenPanel.BuildStateNotAwakened` 把整卡
    /// `Button` 直接挂在这张 `Bg` 的 GameObject 上 ⇒ 不显式打开射线面时鼠标点卡没有任何 Graphic
    /// 接住射线，onClick 永远收不到（键盘 1/2/3 仍可用，因为它走另一套回调）。
    /// 引入点：`e3588a57`（2026-12-10 四面板统一新皮肤）把 `NewPanel`（Bg raycastTarget=true）换成
    /// `NewGlassPanel`（Bg raycastTarget=false）。
    ///
    /// tests 工程不引用插件程序集（Unity 侧行为跑不了），这里只钉「源码接线事实」：
    ///   ① 卡底 Bg 在挂 Button 之前被显式设成 raycastTarget=true；
    ///   ② NewGlassPanel 的 Bg 默认值保持 false（不改默认值：结果卡 ResultCard 也用它，不需要射线面）；
    ///   ③ 目录里 `awaken.card{i}` 的 src 锚仍指向那个挂 Button 的创建行，且锚总数/宿主数未被改动。
    /// </summary>
    public sealed class AwakenPoolCardRaycastLockTests
    {
        [Fact]
        public void SourceLock_CardBgRaycastTargetEnabledBeforeButtonBind()
        {
            string source = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private void BuildStateNotAwakened(Transform parent)");

            // ① 显式打开射线面这句必须在（去掉注释后再匹配，防「只写在注释里骗绿」）
            const string rayStmt = "cardBg.raycastTarget = true;";
            Assert.Contains(rayStmt, body);

            // ② 必须在 `if (cardBg != null)` 块内、且早于 AddComponent<Button>()（先有射线面再挂按钮）
            int guard = body.IndexOf("if (cardBg != null)", StringComparison.Ordinal);
            Assert.True(guard >= 0, "找不到 if (cardBg != null) 块");
            int open = body.IndexOf('{', guard);
            Assert.True(open > guard, "if (cardBg != null) 块缺方法体");
            int close = SourceLockKit.FindMatchingBrace(body, open);
            Assert.True(close > open, "if (cardBg != null) 块花括号不配平");
            string block = body.Substring(open, close - open + 1);

            int idxRay = block.IndexOf(rayStmt, StringComparison.Ordinal);
            int idxBtn = block.IndexOf("cardBg.gameObject.AddComponent<Button>()", StringComparison.Ordinal);
            Assert.True(idxRay >= 0, "raycastTarget=true 必须写在 if (cardBg != null) 块内：" + rayStmt);
            Assert.True(idxBtn >= 0, "整卡 Button 必须仍挂在 cardBg.gameObject 上（否则本锁的因果链失效）");
            Assert.True(idxRay < idxBtn, "raycastTarget=true 必须在 AddComponent<Button>() 之前");

            // ③ 全方法体恰 1 处（不许多留一处误导性赋值）；onClick 仍指向 OnPoolCardClick
            Assert.Equal(1, CountOf(body, "raycastTarget = true"));
            Assert.Contains("cardBtn.onClick.AddListener(() => OnPoolCardClick(idx))", block);
        }

        [Fact]
        public void SourceLock_NewGlassPanelBgKeepsRaycastOff_SoResultCardUnaffected()
        {
            // 修的是 AwakenPanel 的接线，不是改皮肤工厂默认值：NewGlassPanel 还被结果卡（BuildStateResult）用，
            // 结果卡不需要射线面。若哪天有人改默认值，这里显式红（要改请连同结果卡的影响评估一起改本锁）。
            string kit = SourceLockKit.StripComments(ReadSource("src", "DdUiKit.cs"));
            string body = SourceLockKit.ExtractMethodBody(kit, "public static RectTransform NewGlassPanel(");

            int bgAt = body.IndexOf("NewImage(root, \"Bg\"", StringComparison.Ordinal);
            Assert.True(bgAt >= 0, "NewGlassPanel 里找不到 Bg 的 NewImage 调用");
            int end = body.IndexOf(");", bgAt, StringComparison.Ordinal);
            Assert.True(end > bgAt, "Bg 的 NewImage 调用未收尾");
            string bgCall = body.Substring(bgAt, end - bgAt + 2);

            // 最后一个实参就是 raycastTarget（NewImage 签名末参 bool raycastTarget = false）
            Assert.Contains("Image.Type.Sliced, false)", bgCall);

            // 结果卡仍在用 NewGlassPanel（不设射线面那侧的前提）
            string panel = SourceLockKit.StripComments(ReadSource("src", "AwakenPanel.cs"));
            string result = SourceLockKit.ExtractMethodBody(panel, "private void BuildStateResult(Transform parent)");
            Assert.Contains("DdUiKit.NewGlassPanel(stateResult.transform, \"ResultCard\"", result);
        }

        [Fact]
        public void Catalog_AwakenCardAnchorPointsAtButtonCreation_AndCountsHold()
        {
            // 离线一致性：uiprobe 目录的 src 锚是编译期常量行号，重锚（uiprobe_reanchor.py）之后
            // 「锚数量 171 / 宿主 21」必须仍是原值，且 awaken.card{i} 的锚仍落在那行挂 Button 的创建语句上。
            // A06-e 给经验（2026-12-17 尘需求）：目录 +1 固定条目 admin.grantxp ⇒ 170 + 1 = 171（宿主 21 不变）。
            // world-profiles-ui：目录 +1 固定条目 admin.tab.worlds ⇒ 171 + 1 = 172（宿主 21 不变）。
            var elements = UiProbeCatalog.Elements;
            // [规格同步 · 2026-12-23 成长路线B4] +25 条目（growth 5 + picker 11 + warn 2 + charsheet.entry.growth 1 + 6 族）⇒ 172 + 25 = 197。
            // [规格同步 · 2026-12-23 成长路线B7] +13 固定（growth.presetpick 6 行 + 6 清除 + 取消）⇒ 197 + 13 = 210。
            // [规格同步 · 2026-12-27 forge-audit] 审核页签 +4 固定（admin.tab.audit/shared/approve/reject）+1 运行族（admin.audit.row）⇒ 210 + 5 = 215。
            Assert.Equal(215, elements.Count);

            var hosts = new HashSet<string>(StringComparer.Ordinal);
            UiProbeElementSpec card = null;
            foreach (UiProbeElementSpec spec in elements)
            {
                Assert.False(string.IsNullOrEmpty(spec.Src), "缺 src：" + spec.Key);
                int colon = spec.Src.LastIndexOf(':');
                Assert.True(colon > 0, "src 不是 file:line 形：" + spec.Src);
                hosts.Add(spec.Src.Substring(0, colon));
                if (spec.Key == "awaken.card{i}") card = spec;
            }
            // [规格同步 · 2026-12-23 成长路线B4] +GrowthRoutePanel.cs 宿主 ⇒ 21 + 1 = 22。
            // [规格同步 · 2026-12-27 forge-audit] +AdminPanelAuditTab.cs 宿主（审核页签元素 src 锚落新文件）⇒ 22 + 1 = 23。
            Assert.Equal(23, hosts.Count);
            Assert.NotNull(card);

            const string prefix = "src/AwakenPanel.cs:";
            Assert.StartsWith(prefix, card.Src);
            int lineNo = int.Parse(card.Src.Substring(prefix.Length));
            string[] lines = ReadSource("src", "AwakenPanel.cs").Split('\n');
            Assert.True(lineNo >= 1 && lineNo <= lines.Length, "awaken.card{i} 锚行越界：" + card.Src);
            string anchorLine = lines[lineNo - 1];
            Assert.Contains("AddComponent<Button>()", anchorLine);

            // 同一 if 块内、锚行往前几行内应有显式射线面开关（先有射线面再挂按钮的接线事实）
            bool foundRay = false;
            for (int i = lineNo - 2; i >= 0 && i >= lineNo - 5; i--)
            {
                if (lines[i].Contains("cardBg.raycastTarget = true;")) { foundRay = true; break; }
            }
            Assert.True(foundRay, "awaken.card{i} 锚行往前 5 行内找不到 cardBg.raycastTarget = true;（锚漂或修复被撤？）");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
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
    }
}
