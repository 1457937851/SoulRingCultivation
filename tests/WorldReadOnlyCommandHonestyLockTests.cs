using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace DouluoDalu.Tests
{
    // C3（mp-world-store issue 15 / ingame-b4 adjudication §4，2026-12-18 尘拍板修）：只读态写魂管理命令诚实拒绝。
    //   R1 Core 单源直测：拒绝回显格式（前缀 + 只读人话 + 效果尾注 / 空兜底）、覆盖清单 = 19 条全集；
    //   H1 19 条命令体首行门：WorldProfileRuntime.IsReadOnly → 单源 FormatReadOnlyRefusalZh(ReadOnlyHintZh) → return，
    //      门必须早于取 player / Ensure / 任何写点（首个语句即门）；
    //   H2 拒绝串单源：前缀/尾注/兜底句只活在 Core AdminWorldCommandRules，ConsoleCommands 禁自拼只读拒绝字面量；
    //   H3 正常态回显字面零改动（抽锚）+ dd_clearsoul 既有 s.IsReadOnly（未来存档版本闸）保留。
    public sealed class WorldReadOnlyCommandHonestyLockTests
    {
        // 门单行文本（19 条命令体首行逐字相同；任何一条改了措辞/绕开单源都会被逐字比对打红）
        private const string GateLine =
            "if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }";

        // 命令名 ↔ 处理器（与 AdminWorldCommandRules.ReadOnlyGatedCommandNames 同序）
        private static readonly string[,] CommandHandlers =
        {
            { "dd_xp", "DdXp" },
            { "dd_absorb", "DdAbsorb" },
            { "dd_awaken", "DdAwaken" },
            { "dd_reroll", "DdReroll" },
            { "dd_mastery", "DdMastery" },
            { "dd_tune", "DdTune" },
            { "dd_absorbring", "DdAbsorbRing" },
            { "dd_moveskill", "DdMoveSkill" },
            { "dd_spiritfull", "DdSpiritFull" },
            { "dd_learnbyname", "DdLearnByName" },
            { "dd_clearcd", "DdClearCd" },
            { "dd_setspirit", "DdSetSpirit" },
            { "dd_setsoul", "DdSetSoul" },
            { "dd_clearsoul", "DdClearSoul" },
            { "dd_learnskill", "DdLearnSkill" },
            { "dd_clearskills", "DdClearSkills" },
            { "dd_w16test", "DdW16Test" },
            { "dd_w16ally", "DdW16AllyTest" },
            { "dd_trimrings", "DdTrimRings" }
        };

        [Fact]
        public void R1_Core_FormatReadOnlyRefusalZh_UsesPrefixHintSuffix_AndNeverEmpty()
        {
            const string hint = "世界档案损坏，原件已备份为 .bak；请恢复或删除后重启世界";
            string ok = AdminWorldCommandRules.FormatReadOnlyRefusalZh(hint);
            Assert.Equal(AdminWorldCommandRules.ReadOnlyRefusalPrefix + hint + AdminWorldCommandRules.ReadOnlyRefusalSuffixZh, ok);
            Assert.StartsWith("dd: ", ok);
            Assert.Contains(hint, ok);
            Assert.Contains("本次改动未生效、不会保存", ok);
            Assert.DoesNotContain("\n", ok);

            string fromNull = AdminWorldCommandRules.FormatReadOnlyRefusalZh(null);
            string fromEmpty = AdminWorldCommandRules.FormatReadOnlyRefusalZh("");
            string expectedFallback = AdminWorldCommandRules.ReadOnlyRefusalPrefix
                + AdminWorldCommandRules.ReadOnlyRefusalFallbackHintZh + AdminWorldCommandRules.ReadOnlyRefusalSuffixZh;
            Assert.Equal(expectedFallback, fromNull);
            Assert.Equal(expectedFallback, fromEmpty);

            // 单源实现：Core 方法体内就是 前缀 + 人话 + 尾注 + 空兜底（禁在别处另拼）
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminWorldCommandRules.cs"));
            string body = SourceLockKit.ExtractMethodBody(core, "public static string FormatReadOnlyRefusalZh(string hintZh)");
            Assert.Contains("string.IsNullOrEmpty(hintZh) ? ReadOnlyRefusalFallbackHintZh : hintZh", body);
            Assert.Contains("ReadOnlyRefusalPrefix + hint + ReadOnlyRefusalSuffixZh", body);
        }

        [Fact]
        public void R1b_Core_ReadOnlyGatedCommandNames_EqualsWorldDataTable_OrdinalMatch()
        {
            Assert.Equal(19, AdminWorldCommandRules.WorldDataCommandCount);
            Assert.Equal(AdminWorldCommandRules.WorldDataCommandNames.Length, AdminWorldCommandRules.ReadOnlyGatedCommandNames.Length);
            var gated = new HashSet<string>(StringComparer.Ordinal);
            foreach (string n in AdminWorldCommandRules.ReadOnlyGatedCommandNames)
            {
                Assert.True(gated.Add(n), "覆盖清单不得重复：" + n);
                Assert.True(AdminWorldCommandRules.IsWorldDataCommand(n), "覆盖清单必须全部是 19 条写魂命令：" + n);
                Assert.True(AdminWorldCommandRules.IsReadOnlyGatedCommand(n));
            }
            foreach (string n in AdminWorldCommandRules.WorldDataCommandNames)
            {
                Assert.Contains(n, gated);
            }
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand(null));
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand(""));
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand("dd_state"));
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand("dd_worldpurge"));
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand("dd_xp "));
            Assert.False(AdminWorldCommandRules.IsReadOnlyGatedCommand("DD_XP"));
        }

        [Fact]
        public void H1_All19CommandBodies_FirstStatementIsReadOnlyGate_BeforeAnyMutation()
        {
            string console = Stripped("src", "ConsoleCommands.cs");
            Assert.Equal(19, CommandHandlers.GetLength(0));
            Assert.Equal(19, AdminWorldCommandRules.ReadOnlyGatedCommandNames.Length);

            var handlers = new HashSet<string>(StringComparer.Ordinal);
            int gateHit = 0;
            for (int i = 0; i < CommandHandlers.GetLength(0); i++)
            {
                string cmd = CommandHandlers[i, 0];
                string handler = CommandHandlers[i, 1];
                Assert.Equal(AdminWorldCommandRules.ReadOnlyGatedCommandNames[i], cmd);
                Assert.True(AdminWorldCommandRules.IsReadOnlyGatedCommand(cmd));
                Assert.True(handlers.Add(handler), "处理器重复：" + handler);
                Assert.Contains("RegisterAdminCheat(\"" + cmd + "\"", console);
                Assert.Contains(", " + handler + ");", console);

                string body = SourceLockKit.ExtractMethodBody(console,
                    "private static void " + handler + "(Terminal.ConsoleEventArgs args)");
                Assert.StartsWith("{", body.TrimStart());
                string afterBrace = body.TrimStart().Substring(1).TrimStart();
                int nl = afterBrace.IndexOf('\n');
                string firstStmt = (nl > 0 ? afterBrace.Substring(0, nl) : afterBrace).Trim();
                Assert.Equal(GateLine, firstStmt);

                int gateAt = body.IndexOf(GateLine, StringComparison.Ordinal);
                Assert.True(gateAt >= 0);
                Assert.Equal(gateAt, body.LastIndexOf(GateLine, StringComparison.Ordinal));
                int playerAt = body.IndexOf("Player.m_localPlayer", StringComparison.Ordinal);
                if (playerAt >= 0) Assert.True(gateAt < playerAt, cmd + "：只读门必须在取玩家之前（首行）");
                int ensureAt = body.IndexOf("SoulState.Ensure(", StringComparison.Ordinal);
                if (ensureAt >= 0) Assert.True(gateAt < ensureAt, cmd + "：只读门必须在 Ensure 之前");
                int saveAt = body.IndexOf(".Save()", StringComparison.Ordinal);
                if (saveAt >= 0) Assert.True(gateAt < saveAt, cmd + "：只读门必须在任何写盘之前");
                gateHit++;
            }
            Assert.Equal(19, gateHit);
        }

        [Fact]
        public void H2_RefusalString_SingleSourceInCore_NoStrayLiteralInConsole_AndNormalEchoIntact()
        {
            string console = Stripped("src", "ConsoleCommands.cs");
            // 拒绝串单源：尾注/兜底常量名与中文尾注只允许在 Core（命令体只调单源函数）
            Assert.DoesNotContain("ReadOnlyRefusalSuffixZh", console);
            Assert.DoesNotContain("ReadOnlyRefusalFallbackHintZh", console);
            Assert.DoesNotContain("本次改动未生效", console);
            Assert.DoesNotContain("世界档案处于只读保护状态", console);
            // 19 条门全部走同一个单源调用（不许多写一处、不许漏一处）
            Assert.Equal(19, CountOf(console, "AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)"));
            Assert.Equal(19, CountOf(console, "if (WorldProfileRuntime.IsReadOnly) { args.Context.AddString(AdminWorldCommandRules.FormatReadOnlyRefusalZh(WorldProfileRuntime.ReadOnlyHintZh)); return; }"));

            // H3：dd_clearsoul 的既有 s.IsReadOnly 闸（未来存档版本过高只读，非运行期只读）保留，禁被首行门顺手删掉
            string clearSoul = SourceLockKit.ExtractMethodBody(console,
                "private static void DdClearSoul(Terminal.ConsoleEventArgs args)");
            Assert.Contains("if (s.IsReadOnly) { t.AddString(\"dd: 只读保护模式（存档版本过高），拒绝清魂\"); return; }", clearSoul);

            // H3：正常态命令名与回显字面零改动（抽锚：只读门只加在首行，正常路径回显逐字保留）
            string[] echoAnchors =
            {
                "t.AddString(\"dd: +\" + amount + \" 经验 -> \" + s.Level + \" 级\");",                      // dd_xp
                "t.AddString(\"dd: 契合度 = \" + s.Mastery.ToString(\"0.#\"));",                            // dd_mastery
                "t.AddString(\"dd: 武魂设为 \" + def.Id + \" \" + def.Name",                                 // dd_setsoul（前缀）
                "t.AddString(\"dd: 吸收被拒（原因见屏幕提示：只读保护 / 魂环槽已满 / 灵魂震荡中）\");",          // dd_absorb（满环/震荡剩余分支）
                "t.AddString(\"dd: 已清空魂技（0/\" + SkillSlotRules.MaxSlots + \"）\");",                  // dd_clearskills
                "t.AddString(\"dd: spirit=\" + soul.Spirit.ToString(\"0\") + \"/\" + soul.SpiritMax.ToString(\"0\"));" // dd_setspirit
            };
            foreach (string anchor in echoAnchors)
            {
                Assert.Contains(anchor, console);
            }
        }

        // ---------------- 工具 ----------------

        private static string Stripped(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts).Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                idx = hit + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
