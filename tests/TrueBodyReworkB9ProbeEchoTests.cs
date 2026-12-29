using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B9 · **ConsoleCommands 兽侧探针回显改轮播**（P3＝A / M-4）。
    /// 规格真源：`spec-truebody-rework-v2.md` §2.12；口径卡 §36 B9。
    ///
    /// <para><b>M-4 生死线</b>：B9 后兽侧回显改轮播、`SlotIndexForKey` 全仓零活调用点；L-10⑧ 同步后**禁再要求**
    /// ConsoleCommands 含 `SlotIndexForKey(key)`（会逼出假调用点），改钉「轮播回显走 Core ＋ 负向锁零调用」。
    /// （L-10⑧ 本体在 `HudTrueBodyAttackSlotRulesTests.SourceLock08_TrueBodyProbeEchoesCarouselFromCore_NoSlotIndexForKey`。）</para>
    /// </summary>
    public sealed class TrueBodyReworkB9ProbeEchoTests
    {
        [Fact]
        public void ConsoleCommands_BeastProbeEcho_SourceLock_CarouselAndBossEchoKept()
        {
            string cmd = SourceLockKit.StripComments(ReadSource("src", "ConsoleCommands.cs"));
            // dd_truebody atkpool：旧 L=/R= 按左右键取池下标退场，改「普攻键＋轮播整池」
            Assert.DoesNotContain("\" L=\" + PoolMoveName", cmd, StringComparison.Ordinal);
            Assert.DoesNotContain("\" R=\" + PoolMoveName", cmd, StringComparison.Ordinal);
            Assert.Contains("+ \" \" + MonsterAttackTimingRules.BeastAttackKeyLabel + \" \" + PoolCarouselText(pool));", cmd, StringComparison.Ordinal);
            // dd_trueinput 兽分支：三重门与执行侧同源＋只读游标/CD＋轮播回显
            Assert.Contains("if (HudTrueBodyAttackSlotRules.ShowsPoolName(TrueBodyInput.UseTemplateAttacks, appliesBeast, beastPoolCount))", cmd, StringComparison.Ordinal);
            Assert.Contains("HudBeastCarouselRules.NormalizedOrdinal(TrueBodyInput.ComboNextIndex, beastPoolCount)", cmd, StringComparison.Ordinal);
            Assert.Contains("TrueBodyInput.LeftAttackCdRemaining.ToString(\"0.0\")", cmd, StringComparison.Ordinal);
            // Boss 侧 / 池空回落回显原句保留（P4 禁改：S08 断言读的就是这些串）
            Assert.Contains("t.AddString(\"dd: trueinput 左=\" + TrueInputBindingText(map.Left)", cmd, StringComparison.Ordinal);
            Assert.Contains("slotParts.Add(\"槽\" + slot + \"=缺口\");", cmd, StringComparison.Ordinal);
            // dd_bossmechanic 的 Boss 回显原句保留（ConsoleCommands:1592/1593/1596 族，禁改）
            Assert.Contains("bindParts.Add(\"左=\" + MechanicBindText(map.Left));", cmd, StringComparison.Ordinal);
            Assert.Contains("bindParts.Add(\"槽\" + slot + \"=\" + MechanicBindText(map.Slots[slot - 1]));", cmd, StringComparison.Ordinal);
            // 零新增 catch 的旁证：B9 动到的 4 个方法体里没有任何 try/catch（catch 计数门在 check.ps1 Gate b）
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd, "private static string PoolMoveName("), StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd, "private static string PoolCarouselText("), StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd, "private static void DdTrueBody("), StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd, "private static void DdTrueInput("), StringComparison.Ordinal);
            // 命令数不变（155）：dd_trueinput / dd_truebody 注册行各恰 1 处（无新增命令）
            // 注册点仍各恰 1 处（StripComments 后只剩注册行本身；命令数 155 不变，零新增命令）
            Assert.Equal(1, CountOf(cmd, "dd_trueinput"));
            Assert.Equal(1, CountOf(cmd, "dd_truebody"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
