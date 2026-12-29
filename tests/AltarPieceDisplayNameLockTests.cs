using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B06 改名源码锁：可自建祭坛的「显示名」必须是「武魂祭坛」，而「prefab 名」必须仍是
    /// <c>DdSimpleAwakenAltar</c>（存档身份，一旦改了已放置的祭坛就读不回来）。
    ///
    /// 背景（2026-12-17 尘拍板 B06）：尘在 debug 全解锁的锤子建造菜单里按「武魂祭坛」找不到它，
    /// 因为显示名当时写的是「简易觉醒祭坛」（`src/JotunnItems.cs` 的 `EnsureAltarPiece` 里两处中文字面量：
    /// `piece.m_name` 与 `PieceConfig.Name`）。
    /// S13（2026-12-17）把显示名进一步**收成单源常量** `AwakenAltarNaming.DisplayNameZh`
    /// （悬停/小地图引脚/提示也统一从它取，消灭「同一祭坛两个名字」），本锁同步改为钉「从单源取」。
    /// 本锁钉三件事：
    ///   ① 显示名从单源 `AwakenAltarNaming.DisplayNameZh` 取（不是 `$xxx` 本地化键，改它不动 Localization 键数）；
    ///   ② prefab 名常量与 `clone.name` 赋值原样保留（防顺手把 prefab 名也改掉毁存档）；
    ///   ③ 材料门槛 `Stone 8 + Resin 4`、表 `Hammer`、分类 `Misc` 未被顺手改（尘本轮只要求改名）。
    /// </summary>
    public sealed class AltarPieceDisplayNameLockTests
    {
        private const string OldDisplayName = "简易觉醒祭坛";
        private const string NewDisplayName = "武魂祭坛";

        [Fact]
        public void SourceLock_AltarDisplayNameIsWuhunAltar_AsChineseLiteral()
        {
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // ① 两处显示名都从单源常量取（piece.m_name 与 PieceConfig.Name），且各恰 1 处
            Assert.Contains("public const string DisplayNameZh = \"" + NewDisplayName + "\";", SourceLockKit.StripComments(ReadSource("src", "Core", "AwakenAltarNaming.cs")));
            Assert.Equal(1, CountOf(body, "piece.m_name = AwakenAltarNaming.DisplayNameZh;"));
            Assert.Equal(1, CountOf(body, "Name = AwakenAltarNaming.DisplayNameZh,"));

            // ② 旧显示名不得再出现在活代码里（去注释后匹配，注释里的历史说明不算）
            Assert.DoesNotContain(OldDisplayName, body);
            Assert.DoesNotContain(OldDisplayName, source);

            // ③ 不走 Localization 键：EnsureAltarPiece 方法体不引用 Localization，也不以 $ 键名当显示名
            Assert.DoesNotContain("piece.m_name = \"$", body);
            Assert.DoesNotContain("Name = \"$", body);
            Assert.DoesNotContain("Localization", body);
        }

        [Fact]
        public void SourceLock_AltarPrefabNameStaysDdSimpleAwakenAltar_ForSaveIdentity()
        {
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // prefab 名是存档身份（已放置的 Piece ZDO 按 prefab 名 + hash 解析）⇒ 一字不许改
            Assert.Equal(1, CountOf(source, "public const string AltarPieceName = \"DdSimpleAwakenAltar\";"));
            Assert.Equal(1, CountOf(body, "clone.name = AltarPieceName;"));
            // 不允许绕开常量直接写字面量改 prefab 名
            Assert.DoesNotContain("clone.name = \"", body);
        }

        [Fact]
        public void SourceLock_AltarMaterialsAndPlacement_Unchanged()
        {
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // 尘本轮只要求改名：材料门槛（石头 8 + 树脂 4）、锤子表、杂项分类都不许动
            Assert.Contains("new RequirementConfig(\"Stone\", 8, 0, false)", body);
            Assert.Contains("new RequirementConfig(\"Resin\", 4, 0, false)", body);
            Assert.Contains("PieceTable = \"Hammer\"", body);
            Assert.Contains("Category = \"Misc\"", body);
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
