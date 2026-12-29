using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 施工单 F3（2026-12-17）配套离线锁：钉死 <c>dev/regression.ps1</c> t11 末尾清理段的 J2 时序校准。
    ///
    /// <para><b>背景</b>：t11 清理段先 <c>dd_buffclear</c> 清账本、后 <c>dd_setsoul W01</c>；同武魂重设在
    /// 「维持旧行为」分支里随机重摇档位（<c>src/ConsoleCommands.cs:3302</c>），魂绑武器仍在包（<c>dd_clearinv</c> 保留魂绑）
    /// ⇒ 60 帧 reconciler（<c>src/DouluoDalu.cs:1822-1827</c>）发现档位变化会把「开武魂」常驻加值重写回账本，
    /// 撞进 <c>t11 final cleanup buffs empty</c> 断言窗口就红（间歇，12-16 金剑 / R3 银剑两轮实证）。
    /// 残留是「一次性重写后常驻」，纯轮询等空等不来 ⇒ J2 方案 A：有界（5s）轮询 <c>dd_buffinfo</c> 等重写落地
    /// （见到非空即 break）、再补一次 <c>dd_buffclear</c>、原断言一字不动。裁决真源：
    /// <c>.scratch/mp-bugs-2026-12-17/adjudication-t11-j2.md</c> §④。</para>
    ///
    /// <para><b>守三件事</b>：① 清理段命令序＝首条 buffclear → setsoul W01 → spiritfull → 等重写落地轮询
    /// → 第二次 buffclear → 原断言（顺序不回退、两次 buffclear）；② 轮询判据方向正确（<c>-notmatch 'no custom buffs'</c>
    /// 才 break＝见到重写才停；方向写反会让补清发生在重写之前，用同一调度表模拟自证必红）；③ 原断言
    /// <c>Assert 't11 final cleanup buffs empty' (RunCmd 'dd_buffinfo') 'no custom buffs'</c> 全脚本恰 1 处、一字未改，
    /// 清理段内无任何「允许 form:weapon / 开武魂 残留」的放宽写法。</para>
    /// </summary>
    public sealed class RegressionScriptT11CleanupLockTests
    {
        private const string ClearCmd = "RunCmd 'dd_buffclear' | Out-Null";
        private const string BuffEmptyAssertion =
            "Assert 't11 final cleanup buffs empty' (RunCmd 'dd_buffinfo') 'no custom buffs'";
        private const int SettleUpperBoundMs = 5000;

        // ============================================================================================
        // 一、清理段命令序：两次 buffclear 夹住等重写落地轮询，原断言在最后
        // ============================================================================================

        [Fact]
        public void T11CleanupSection_TwoBuffClears_SettlePollBetween_SetsoulAndAssertionOrdered()
        {
            string section = T11CleanupSection(RegressionScriptText());

            Assert.Equal(2, CountOf(section, ClearCmd));

            int firstClear = section.IndexOf(ClearCmd, StringComparison.Ordinal);
            int setsoul = section.IndexOf("RunCmd 'dd_setsoul W01' | Out-Null", StringComparison.Ordinal);
            int spiritfull = section.IndexOf("RunCmd 'dd_spiritfull' | Out-Null", StringComparison.Ordinal);
            int settleInit = section.IndexOf("$t11SettleMs = 0", StringComparison.Ordinal);
            int whileLoop = section.IndexOf("while ($t11SettleMs -lt 5000) {", StringComparison.Ordinal);
            int poll = section.IndexOf("RunCmd 'dd_buffinfo'", StringComparison.Ordinal);
            int secondClear = section.IndexOf(ClearCmd, firstClear + ClearCmd.Length, StringComparison.Ordinal);
            int assertion = section.IndexOf(BuffEmptyAssertion, StringComparison.Ordinal);

            Assert.True(firstClear >= 0, "清理段缺首条 dd_buffclear");
            Assert.True(setsoul > firstClear, "dd_setsoul W01 应在首条 dd_buffclear 之后（复现窗口前提）");
            Assert.True(spiritfull > setsoul, "dd_spiritfull 应在 dd_setsoul W01 之后");
            Assert.True(settleInit > spiritfull, "等重写落地轮询应插在 dd_spiritfull 之后（J2 落点）");
            Assert.True(whileLoop > settleInit, "等重写落地 while 循环应紧随 $t11SettleMs = 0");
            Assert.True(poll > whileLoop, "轮询体内必须调 dd_buffinfo");
            Assert.True(secondClear > whileLoop, "第二次 dd_buffclear 必须在轮询循环之后（补清）");
            Assert.True(assertion > secondClear, "原 buffs empty 断言必须在第二次 dd_buffclear 之后");
        }

        // ============================================================================================
        // 二、轮询判据方向 ＋ 语义模拟（变异自证：方向写反必红）
        // ============================================================================================

        [Fact]
        public void T11CleanupSettlePoll_PollsBuffInfoUntilRewriteLands_Bounded5s_ThenClears()
        {
            string section = T11CleanupSection(RegressionScriptText());

            Assert.Contains("$t11SettleMs = 0", section);
            Assert.Contains("while ($t11SettleMs -lt 5000) {", section);
            Assert.Contains("if ((RunCmd 'dd_buffinfo') -notmatch 'no custom buffs') { break }", section);
            Assert.Contains("Start-Sleep -Milliseconds 250", section);
            Assert.Contains("$t11SettleMs += 250", section);
            // 方向反了（-match）会让空快照立刻 break（补清落在重写之前）⇒ 不许出现该形态
            Assert.DoesNotContain("if ((RunCmd 'dd_buffinfo') -match 'no custom buffs')", section);
            // 不是「等空」：轮询体内不得出现断言/放宽
            int settleInit = section.IndexOf("$t11SettleMs = 0", StringComparison.Ordinal);
            int secondClear = section.IndexOf(ClearCmd, settleInit, StringComparison.Ordinal);
            Assert.True(settleInit >= 0 && secondClear > settleInit);
            string loopBlock = section.Substring(settleInit, secondClear - settleInit);
            Assert.DoesNotContain(BuffEmptyAssertion, loopBlock);
            Assert.DoesNotContain("Assert ", loopBlock);
        }

        [Fact]
        public void T11CleanupSettlePoll_Simulation_RewriteLandsAt750ms_WaitsThenClears_AndInvertedDirectionFails()
        {
            // 调度表：重写（开武魂常驻两条）在 750ms 落地，此后 dd_buffinfo 一直非空（一次性重写后常驻）。
            const string empty = "dd: buffinfo (no custom buffs)";
            const string rewritten = "dd: buffinfo 开武魂·体力上限 +50 | 开武魂·体力回复 +36%";
            Func<int, string> schedule = ms => ms >= 750 ? rewritten : empty;

            // 正确方向（-notmatch ⇒ 见到非空才 break）：0/250/500 空，750 撞到重写 ⇒ 750 停、补清在重写之后
            int stopMs = SimulateSettleLoop(schedule, invertedDirection: false, out int clearAtMs);
            Assert.Equal(750, stopMs);
            Assert.True(clearAtMs >= 750, "补清必须发生在重写落地之后（此后无人再写 ⇒ 确定性空）");
            Assert.Equal("empty", LedgerAfter(rewrittenAtMs: 750, clearedAtMs: clearAtMs));

            // 变异：方向写反（-match ⇒ 空快照立刻 break）⇒ 0ms 就补清，重写 750ms 落在其后 ⇒ 断言必红
            int badStop = SimulateSettleLoop(schedule, invertedDirection: true, out int badClearAtMs);
            Assert.Equal(0, badStop);
            Assert.Equal("non-empty", LedgerAfter(rewrittenAtMs: 750, clearedAtMs: badClearAtMs));

            // 同档重摇（1/8，无重写）：走满 5s 上界后补清，账本仍空
            int timeoutMs = SimulateSettleLoop(_ => empty, invertedDirection: false, out int timeoutClearAtMs);
            Assert.Equal(SettleUpperBoundMs, timeoutMs);
            Assert.Equal(SettleUpperBoundMs, timeoutClearAtMs);
            Assert.Equal("empty", LedgerAfter(rewrittenAtMs: -1, clearedAtMs: timeoutClearAtMs));

            // 重写恰在上界前最后半拍落地（4750ms）也能被见到
            int lateMs = SimulateSettleLoop(ms => ms >= 4750 ? rewritten : empty, invertedDirection: false, out int lateClearAtMs);
            Assert.Equal(4750, lateMs);
            Assert.Equal("empty", LedgerAfter(rewrittenAtMs: 4750, clearedAtMs: lateClearAtMs));
        }

        // ============================================================================================
        // 三、原断言一字不动（非放宽）
        // ============================================================================================

        [Fact]
        public void T11CleanupBuffAssertion_Untouched_ExactlyOnce_NoRelaxationInCleanupSection()
        {
            string script = RegressionScriptText();
            Assert.Equal(1, CountOf(script, BuffEmptyAssertion));

            string section = T11CleanupSection(script);
            Assert.Contains(BuffEmptyAssertion, section);
            // 清理段 dd_buffinfo 恰 2 处：轮询体 1 ＋ 原断言 1
            Assert.Equal(2, CountOf(section, "'dd_buffinfo'"));
            // 无任何「允许 form:weapon / 开武魂 残留」的放宽写法（注释行排除：本单注释解释了开武魂重写机制）
            string codeOnly = StripCommentLines(section);
            Assert.DoesNotContain("form:weapon", codeOnly);
            Assert.DoesNotContain("开武魂", codeOnly);
            // 清理段其余既有断言仍在（未被顺手改弱/删除）
            Assert.Contains("Assert 't11 final cleanup soul back to W01' (RunCmd 'dd_state') '（weapon）'", section);
            Assert.Contains("Assert 't11 final cleanup skills empty' (RunCmd 'dd_skills') '尚无魂技'", section);
            Assert.Contains("Assert 't11 final cleanup claws=False' $ciFinal 'claws=False'", section);
            // 1.6.0 老债清理：清理段 dd_clearinv 保留魂绑件（留包口径）⇒ zdo active=True；终点断言按新口径同步（本锁随之）
            Assert.Contains("Assert 't11 final cleanup zdo active=True' (RunCmd 'dd_zdocheck') 'active=True'", section);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>与脚本轮询体逐字同口径的模拟：while(ms&lt;5000){ if(buffinfo 非空) break; sleep 250; ms+=250 }，随后补清一次。</summary>
        private static int SimulateSettleLoop(Func<int, string> buffInfo, bool invertedDirection, out int clearAtMs)
        {
            int ms = 0;
            while (ms < SettleUpperBoundMs)
            {
                bool noCustomBuffs = Regex.IsMatch(buffInfo(ms), "no custom buffs");
                // 脚本正确写法＝ -notmatch 'no custom buffs' ⇒ 非空才 break
                bool shouldBreak = invertedDirection ? noCustomBuffs : !noCustomBuffs;
                if (shouldBreak) break;
                ms += 250;
            }
            clearAtMs = ms;
            return ms;
        }

        /// <summary>剔除整行注释（行首空白后 # 开头）后的可执行行。</summary>
        private static string StripCommentLines(string text)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string line in text.Split('\n'))
            {
                if (line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>rewrittenAtMs &lt; 0 表示永不重写（同档重摇）；重写时刻晚于最后一次补清 ⇒ 残留非空。</summary>
        private static string LedgerAfter(int rewrittenAtMs, int clearedAtMs)
        {
            return rewrittenAtMs >= 0 && rewrittenAtMs > clearedAtMs ? "non-empty" : "empty";
        }

        private static string T11CleanupSection(string script)
        {
            int start = script.IndexOf("# ⑥ 末尾恢复清理测试角色", StringComparison.Ordinal);
            Assert.True(start >= 0, "未找到 t11 清理段起点（# ⑥ 末尾恢复清理测试角色）");
            int end = script.IndexOf("Assert 't11 final cleanup zdo active=True'", start, StringComparison.Ordinal);
            Assert.True(end > start, "未找到 t11 清理段终点（t11 final cleanup zdo active=True）");
            int lineEnd = script.IndexOf('\n', end);
            return script.Substring(start, (lineEnd < 0 ? script.Length : lineEnd) - start);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string RegressionScriptText()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "dev", "regression.ps1")).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
