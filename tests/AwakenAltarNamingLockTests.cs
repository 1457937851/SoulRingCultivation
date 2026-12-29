using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S13 任务2（2026-12-17）：祭坛**双名不一致**统一为「武魂祭坛」＋ 悬停文案补提【清空武魂】。
    ///
    /// 背景（M2 实核）：S7 把自建件显示名改成「武魂祭坛」，但悬停文案 / 小地图引脚 / 物件名仍走
    /// `Localization.altar_name` 等键值为「觉醒祭坛」；且自建件也挂 `DdAwakenAltar` 组件 ⇒ 同一个自建祭坛
    /// 锤子菜单叫「武魂祭坛」、放下后悬停/小地图叫「觉醒祭坛」。另悬停已觉醒分支只宣传【洗练】，
    /// 未提 S11 新增的【清空武魂】——对出厂态多环玩家（`吸环后允许洗练=false` ⇒ 洗练置灰）尤其误导。
    ///
    /// 本单做法：
    ///   · 显示名收成单源常量 `AwakenAltarNaming.DisplayNameZh / DisplayNameEn`（Core 纯常量类）；
    ///   · Localization 6 条键值 / JotunnItems 3 处 / AwakenRerollRules 未觉醒原因全部从它取；
    ///     只改值不改键 ⇒ Localization 仍 509 键；
    ///   · 悬停文案已觉醒分支追加洗练后果提示（字面量，不进 Localization ⇒ 不碰 509 键）。
    ///     ⚠ S16（2026-12-17 尘拍板）：原 S13 提的【清空武魂】按钮已删（洗错方向：不是新增清空武魂，
    ///     是把【洗练】改成清技+清环+换武魂+等级钳10）⇒ 悬停提示已同步改为洗练 v2 后果一句话，
    ///     本文件相关断言按新拍板同步（钉「不再出现清空武魂提示」+「吸环不再阻塞」）。
    ///   · 两个 prefab/世界对象名（`DdSimpleAwakenAltar` / `dd_natural_awaken_altar`）一字不动（存档身份）。
    ///
    /// 范围说明：`src/ConsoleCommands.cs` 的命令帮助串里仍有「天然觉醒祭坛」字样，但该文件被 Gate b
    /// 12 行号锚硬约束**禁改**，不在本单「改动范围内归零」的判定内（源码锁按文件白名单逐文件核）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class AwakenAltarNamingLockTests : IDisposable
    {
        private readonly bool _origEnglish;

        public AwakenAltarNamingLockTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ============================================================================================
        // 一、行为：显示名 & 悬停文案
        // ============================================================================================

        [Fact]
        public void Unit_DisplayNameSingleSource_Values()
        {
            Assert.Equal("武魂祭坛", AwakenAltarNaming.DisplayNameZh);
            Assert.Equal("Martial Soul Altar", AwakenAltarNaming.DisplayNameEn);
        }

        [Fact]
        public void Behavior_AllLocalizationAltarEntries_UseWuhunAltar()
        {
            L.UseEnglish = false;
            Assert.Equal("武魂祭坛", L.T("altar_name"));
            Assert.Contains("武魂祭坛", L.T("altar_hover"));
            Assert.Contains("武魂祭坛", L.T("altar_hover_awaken"));
            Assert.Contains("武魂祭坛", L.T("altar_hover_reroll"));
            Assert.Contains("武魂祭坛", L.T("awaken_hint"));
            Assert.Contains("武魂祭坛", L.T("awaken_hint_altar"));
            foreach (string key in new[] { "altar_hover", "altar_hover_awaken", "altar_hover_reroll", "awaken_hint", "awaken_hint_altar" })
            {
                Assert.DoesNotContain("觉醒祭坛", L.T(key));
            }

            L.UseEnglish = true;
            Assert.Equal(AwakenAltarNaming.DisplayNameEn, L.T("altar_name"));
            Assert.Contains(AwakenAltarNaming.DisplayNameEn, L.T("altar_hover"));
            Assert.Contains(AwakenAltarNaming.DisplayNameEn, L.T("altar_hover_awaken"));
            Assert.Contains(AwakenAltarNaming.DisplayNameEn, L.T("altar_hover_reroll"));
            Assert.Contains(AwakenAltarNaming.DisplayNameEn, L.T("awaken_hint"));
            Assert.Contains(AwakenAltarNaming.DisplayNameEn, L.T("awaken_hint_altar"));
        }

        [Fact]
        public void Behavior_ReasonNotAwakened_UsesWuhunAltar()
        {
            Assert.Contains("武魂祭坛", AwakenRerollRules.ReasonNotAwakenedZh);
            Assert.DoesNotContain("觉醒祭坛", AwakenRerollRules.ReasonNotAwakenedZh);
        }

        [Fact]
        public void Behavior_AltarHover_Awakened_ContainsNameAndRerollV2Hint()
        {
            // S16（2026-12-17 尘拍板）：【清空武魂】按钮已删，悬停改提洗练 v2 后果；已吸环不再阻塞。
            string can = AwakenRerollRules.ComposeAltarHoverText(true, false, 0, false, 10, 10);
            Assert.Contains("武魂祭坛", can);
            Assert.Contains("清空全部魂环", can);
            Assert.Contains("等级高于 10 钳回 10", can);
            Assert.DoesNotContain("清空武魂", can);
            Assert.DoesNotContain("觉醒祭坛", can);

            // 已吸环（allowAfterRing=false）不再是阻塞原因：仍可洗且不显示环数拒绝文案
            string ringAbsorbed = AwakenRerollRules.ComposeAltarHoverText(true, false, 1, false, 99, 99);
            Assert.Contains("武魂祭坛", ringAbsorbed);
            Assert.Contains("清空全部魂环", ringAbsorbed);
            Assert.DoesNotContain("已吸收魂环", ringAbsorbed);
            Assert.DoesNotContain("清空武魂", ringAbsorbed);

            // 材料不足仍阻塞（置灰原因照常显示）
            string noMat = AwakenRerollRules.ComposeAltarHoverText(true, false, 0, false, 5, 12);
            Assert.Contains("武魂祭坛", noMat);
            Assert.Contains("清空全部魂环", noMat);
            Assert.Contains("材料不足", noMat);

            // 未觉醒态：诱导文案同样用新名，且不应提洗练（未觉醒态没有洗练）
            string notAwakened = AwakenRerollRules.ComposeAltarHoverText(false, false, 0, false, 0, 0);
            Assert.Contains("武魂祭坛", notAwakened);
            Assert.DoesNotContain("清空武魂", notAwakened);
            Assert.DoesNotContain("清空全部魂环", notAwakened);
        }

        // ============================================================================================
        // 二、源码锁：旧名归零 / 单源被所有引用点使用 / prefab 名未动
        // ============================================================================================

        [Fact]
        public void SourceLock_OldNameLiteralGone_InChangedFiles()
        {
            // 本单改动范围内：旧名「觉醒祭坛」不得再出现在活代码里（去注释后匹配）
            foreach (string rel in new[]
                     {
                         "src/Core/Localization.cs",
                         "src/JotunnItems.cs",
                         "src/Core/AwakenRerollRules.cs",
                         "src/AwakenAltar.cs",
                     })
            {
                string code = StripComments(ReadSource(rel));
                Assert.DoesNotContain("觉醒祭坛", code);
            }
        }

        [Fact]
        public void SourceLock_SingleSourceConstant_ReferencedByAllSites()
        {
            // ① 单源文件存在且恰一处中文名常量字面量
            string naming = StripComments(ReadSource("src/Core/AwakenAltarNaming.cs"));
            Assert.Contains("public const string DisplayNameZh = \"武魂祭坛\";", naming);
            Assert.Contains("public const string DisplayNameEn = \"Martial Soul Altar\";", naming);

            // ② 引用点（去注释后实数）：Localization 6 条键值 + JotunnItems 3 处 + AwakenRerollRules 1 处
            Assert.Equal(6, CountOf(StripComments(ReadSource("src/Core/Localization.cs")), "AwakenAltarNaming.DisplayNameZh"));
            Assert.Equal(3, CountOf(StripComments(ReadSource("src/JotunnItems.cs")), "AwakenAltarNaming.DisplayNameZh"));
            Assert.Equal(1, CountOf(StripComments(ReadSource("src/Core/AwakenRerollRules.cs")), "AwakenAltarNaming.DisplayNameZh"));

            // ③ 全 src 活代码里中文名字面量只准出现在单源文件里（防再写散字面量）
            int literalHits = 0;
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string path in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string norm = path.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string code = StripComments(File.ReadAllText(path).Replace("\r\n", "\n"));
                literalHits += CountOf(code, "\"武魂祭坛\"");
            }
            Assert.Equal(1, literalHits);
        }

        [Fact]
        public void SourceLock_PrefabAndWorldObjectNamesUnchanged_NegativeLock()
        {
            // ★关键负锁：显示名改了，但 prefab 名 / 世界对象名是存档身份与世界生成锚点，一字不许改。
            string items = StripComments(ReadSource("src/JotunnItems.cs"));
            Assert.Equal(1, CountOf(items, "public const string AltarPieceName = \"DdSimpleAwakenAltar\";"));
            Assert.Contains("clone.name = AltarPieceName;", items);
            Assert.DoesNotContain("clone.name = \"", items);
            // 自建件仍挂同一个交互组件 DdAwakenAltar（与天然祭坛共用面板入口）
            Assert.Contains("clone.AddComponent<DdAwakenAltar>()", items);

            string altar = StripComments(ReadSource("src/AwakenAltar.cs"));
            Assert.Equal(1, CountOf(altar, "public const string NaturalObjectName = \"dd_natural_awaken_altar\";"));
            Assert.Equal(1, CountOf(altar, "public class DdAwakenAltar : MonoBehaviour, Interactable, Hoverable"));
            Assert.Contains("root.AddComponent<DdAwakenAltar>();", altar);
            // 悬停名与小地图引脚都走同一个本地化键 altar_name（其值来自单源常量）
            Assert.Contains("return L.T(\"altar_name\");", altar);
            Assert.Contains("mm.DiscoverLocation(pos, Minimap.PinType.Icon3, L.T(\"altar_name\"), false)", altar);
        }

        // ============================================================================================
        // 帮助器
        // ============================================================================================

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                if (count > 10000) return count;
                at += needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
