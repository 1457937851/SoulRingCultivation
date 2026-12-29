using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S6 · C7（多段跳）**宿主面源码锁**（规格 §7.6 的 ①–④）。
    ///
    /// <para>为什么必须锁：Character.Jump 是本波唯一新增 Harmony 目标（高危层），tests 不引用宿主工程 ⇒
    /// 门序、扣魂入口、ForceJump 唯一性只能用文本断言钉住。锁的锚点一律用方法签名 + 调用点（不用行号）。</para>
    /// </summary>
    public sealed class AirJumpLockTests
    {
        // ============================================================================================
        // 一、Harmony 补丁唯一性
        // ============================================================================================

        /// <summary>锁①：`Character.Jump` 的 Harmony 补丁全仓恰 1 处（补丁重了会双倍扣魂/双倍跳）。</summary>
        [Fact]
        public void SourceLock01_CharacterJumpPatchedExactlyOnce()
        {
            int patches = 0;
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                patches += CountOf(text, "[HarmonyPatch(typeof(Character), \"Jump\"");
            }
            Assert.Equal(1, patches);
        }

        /// <summary>锁①-b：补丁必须落在 AirJumpRuntime.cs 内（不是哪个顺手文件）。</summary>
        [Fact]
        public void SourceLock01b_PatchLivesInAirJumpRuntime()
        {
            string text = ReadSource("src", "AirJumpRuntime.cs");
            Assert.Contains("[HarmonyPatch(typeof(Character), \"Jump\"", text, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、ForceJump 唯一 + 门序（顺序是命门）
        // ============================================================================================

        /// <summary>锁②：AirJumpRuntime.cs 内 `ForceJump(` 恰 1 处（起跳施加唯一；第二处 = 双跳）。</summary>
        [Fact]
        public void SourceLock02_ForceJumpCalledExactlyOnce()
        {
            string text = ReadSource("src", "AirJumpRuntime.cs");
            Assert.Equal(1, CountOf(text, "ForceJump("));
        }

        /// <summary>
        /// 锁③：Prefix 门序 —— `Player.m_localPlayer` 门必须出现在**任何施加之前**
        /// （扣魂 / ForceJump 都不得早于本地玩家判定；非本地玩家零副作用）。
        /// </summary>
        [Fact]
        public void SourceLock03_LocalPlayerGateComesBeforeAnyApply()
        {
            string text = ReadSource("src", "AirJumpRuntime.cs");
            int localGate = IndexOfLine(text, "Player.m_localPlayer");
            int spiritApply = IndexOfLine(text, "soul.Spirit -=");
            int forceJump = IndexOfLine(text, "ForceJump(");

            Assert.True(localGate >= 0, "缺少本地玩家门");
            Assert.True(localGate < spiritApply, "扣魂必须先于本地玩家门之后（门序被破坏）");
            Assert.True(localGate < forceJump, "ForceJump 必须先于本地玩家门之后（门序被破坏）");
        }

        /// <summary>锁③-b：先扣魂后起跳（决策已判足 ⇒ 扣完再跳；反了会白跳不扣）。</summary>
        [Fact]
        public void SourceLock03b_SpiritPaidBeforeForceJump()
        {
            string text = ReadSource("src", "AirJumpRuntime.cs");
            int spiritApply = IndexOfLine(text, "soul.Spirit -=");
            int forceJump = IndexOfLine(text, "ForceJump(");
            Assert.True(spiritApply >= 0, "缺少扣魂");
            Assert.True(spiritApply < forceJump, "扣魂必须在 ForceJump 之前");
        }

        /// <summary>锁③-c：扣魂必须走统一计价口 `SkillSystem.SpendSpirit(`，且全文件恰 1 处（禁散写第二份折扣）。</summary>
        [Fact]
        public void SourceLock03c_SpiritCostGoesThroughSpendSpiritOnce()
        {
            string text = ReadSource("src", "AirJumpRuntime.cs");
            Assert.Equal(1, CountOf(text, "SkillSystem.SpendSpirit("));
        }

        // ============================================================================================
        // 三、每帧 ticker 挂点与顺序（m24）
        // ============================================================================================

        /// <summary>
        /// 锁④：`AirJumpRuntime.Tick(` 在 DouluoDalu.cs 恰 1 处，且必须**晚于** `TickToggles(`
        /// （先让 toggle ticker 关掉到期/魂尽的开关，重置判定才能读到诚实的开关态）。
        /// </summary>
        [Fact]
        public void SourceLock04_TickHookedOnce_AndAfterTickToggles()
        {
            string text = ReadSource("src", "DouluoDalu.cs");
            Assert.Equal(1, CountOf(text, "AirJumpRuntime.Tick("));

            int tickToggles = IndexOfLine(text, "SkillSystem.TickToggles(");
            int airTick = IndexOfLine(text, "AirJumpRuntime.Tick(");
            Assert.True(tickToggles >= 0, "缺少 TickToggles 挂点");
            Assert.True(airTick > tickToggles, "AirJumpRuntime.Tick 必须晚于 TickToggles（m24 顺序锁）");
        }

        // ============================================================================================
        // 四、清场与注册（规格 §0.3-7 清单 ③④）
        // ============================================================================================

        /// <summary>锁⑤：`ResetOnExitWorld` 内必须含 `AirJumpRuntime.ClearAll()`（次数表不落存档，跨世界必须清）。</summary>
        [Fact]
        public void SourceLock05_ResetOnExitWorldClearsAirJumpState()
        {
            string text = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Contains("AirJumpRuntime.ClearAll()", text, StringComparison.Ordinal);
        }

        /// <summary>锁⑥：`RegisterSpecialHandler(SkillSpecialHandler.AirJump` 全仓恰 1 处，且注册日志点名 air_jump。</summary>
        [Fact]
        public void SourceLock06_HandlerRegisteredExactlyOnce()
        {
            var sites = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                string[] lines = text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf("RegisterSpecialHandler(SkillSpecialHandler.AirJump", StringComparison.Ordinal) >= 0)
                    {
                        sites.Add(Name(file) + ":" + (i + 1));
                    }
                }
            }

            Assert.True(sites.Count == 1, "AirJump 注册必须恰好 1 处，实际：" + string.Join(" / ", sites));

            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Contains("air_jump", hooks, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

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

        private static int IndexOfLine(string text, string needle)
        {
            int at = text.IndexOf(needle, StringComparison.Ordinal);
            if (at < 0) return -1;
            int line = 1;
            for (int i = 0; i < at; i++)
            {
                if (text[i] == '\n') line++;
            }
            return line;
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

        private static string Name(string path)
        {
            return Path.GetFileName(path);
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
        }
    }
}
