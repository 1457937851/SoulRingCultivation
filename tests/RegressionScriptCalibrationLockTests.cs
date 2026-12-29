using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 施工单 F1（脚本校准，2026-12-17）配套离线锁：把 R1 端内回归 4 条合法红的发现时机前移到构建期。
    ///
    /// <para><b>背景</b>：<c>dev/regression.ps1</c> 的 t13 / f04 「obstacle cast-time placement parse」两条红是
    /// 断言正则自身的校准 bug（Unity <c>Vector3.ToString("0.0")</c> 输出的坐标逗号后带空格，脚本正则
    /// <c>pos=\(x,y,z\)</c> 缺 <c>\s*</c> ⇒ 必不匹配）。这类脚本文本缺陷在构建期就能机械发现，无需烧一轮客户端。
    /// 本锁直接读 <c>dev/regression.ps1</c> 文本，用 <c>System.Text.RegularExpressions</c>（与 PowerShell 同引擎）
    /// 对**真实端内日志行**跑匹配。</para>
    ///
    /// <para><b>守四件事</b>：① 从脚本抽出的两处 spawned 正则（F21 / F04）对真实日志 fixture（含逗号后空格）
    /// 必须 Match=True，且坐标/旗标分组取值正确；② 旧形式（无 <c>\s*</c>，即 1.0.2 发布基线）对同一 fixture
    /// 必须 Match=False（证明这把锁真能抓这个 bug）；③ F21 判定段含三分支阈值字面量
    /// （1.75 / 2.25 / 12.0 / 0.25 / 1.95 / 12.05）与探针旗标交叉核对（与 F04 同口径）；
    /// ④ 另两条脚本 setup 修复（t06 洗练前给木石、W11 穿戴那发前清 CD）顺序不回退，且 <c>dd_pos</c> 那条
    /// 本就正确的正则没被一起乱改。</para>
    ///
    /// <para><b>fixture 真源</b>：<c>.scratch/mp-bugs-2026-12-17/logs-r1/fail-lines-full.txt</c>
    /// 第 26 行（t13）/ 第 28 行（f04）原文摘录。裁决依据：<c>.scratch/mp-bugs-2026-12-17/adjudication-5new.md</c> §2.4/§2.5。</para>
    /// </summary>
    public sealed class RegressionScriptCalibrationLockTests
    {
        // 真实日志行（R1 fail-lines-full.txt:26 / :28，逐字抄录；注意逗号后空格是 Unity Vector3.ToString("0.0") 的格式）
        private const string T13SpawnLine =
            "[BoneWall] spawned skin=vine pos=(-32.0, 30.4, 9.6) yaw=-103 hp=240 ttl=7 pushedOut=False clamped=False";
        private const string F04SpawnLine =
            "[BoneWall] spawned skin=vine pos=(-72.6, 33.2, 3.8) yaw=-34 hp=240 ttl=7 pushedOut=False clamped=True";
        private const string T13CastPosLine = "dd: pos -28.67,30.78,10.36";
        private const string F04CastPosLine = "dd: pos -65.88,33.36,-6.14";

        // ============================================================================================
        // 一、spawned 正则：真实日志 fixture 必须匹配 ＋ 旧形式必须不匹配
        // ============================================================================================

        [Fact]
        public void SpawnRegex_ExtractedFromScript_ExactlyTwo_AndMatchRealLogFixtures()
        {
            var patterns = ExtractSpawnRegexes(RegressionScriptText());
            Assert.Equal(2, patterns.Count);
            foreach (string pattern in patterns)
            {
                foreach (string line in new[] { T13SpawnLine, F04SpawnLine })
                {
                    Match m = Regex.Match(line, pattern);
                    Assert.True(m.Success,
                        "脚本 spawned 正则必须匹配真实日志行（含逗号后空格）：" + line + " | 正则：" + pattern);
                }
            }
        }

        [Fact]
        public void SpawnRegex_Mutation_OldFormWithoutWhitespace_FailsOnRealLogFixtures()
        {
            // 旧形式＝两个坐标逗号后没有 \s*（1.0.2 发布基线的形态）⇒ 对真实日志行必然 Match=False。
            // 这条是「锁真的能抓这个 bug」的自证（变异测试口径）。
            var patterns = ExtractSpawnRegexes(RegressionScriptText());
            Assert.Equal(2, patterns.Count);
            foreach (string pattern in patterns)
            {
                string oldForm = pattern.Replace(",\\s*", ",");
                Assert.NotEqual(pattern, oldForm);   // 自证当前脚本已含 \s*
                Assert.False(Regex.IsMatch(T13SpawnLine, oldForm), "旧正则（无 \\s*）不得匹配真实 t13 日志行");
                Assert.False(Regex.IsMatch(F04SpawnLine, oldForm), "旧正则（无 \\s*）不得匹配真实 f04 日志行");
            }
        }

        [Fact]
        public void SpawnRegex_Groups_AndThreeBranchVerdicts_MatchAdjudication()
        {
            var patterns = ExtractSpawnRegexes(RegressionScriptText());
            Assert.Equal(2, patterns.Count);
            foreach (string pattern in patterns)
            {
                AssertSpawnGroups(pattern, T13SpawnLine, "-32.0", "30.4", "9.6", "-103", "240", "False", "False");
                AssertSpawnGroups(pattern, F04SpawnLine, "-72.6", "33.2", "3.8", "-34", "240", "False", "True");
            }

            // dd_pos 手工拼串（逗号后无空格）：脚本 :1915/:2962 那条正则不动，仍能解出 x/z
            string ddPosPattern = @"dd: pos\s+(-?[\d.]+),(-?[\d.]+),(-?[\d.]+)";
            Match c13 = Regex.Match(T13CastPosLine, ddPosPattern);
            Match c04 = Regex.Match(F04CastPosLine, ddPosPattern);
            Assert.True(c13.Success);
            Assert.True(c04.Success);
            Assert.Equal("-28.67", c13.Groups[1].Value);
            Assert.Equal("10.36", c13.Groups[3].Value);
            Assert.Equal("-65.88", c04.Groups[1].Value);
            Assert.Equal("-6.14", c04.Groups[3].Value);

            // 复算 J1 裁决的距离与分支：t13 dist≈3.4156 ⇒ 分支③（不推不截）；f04 dist≈11.9984 ⇒ 分支②（截断）
            double dist13 = HorizontalDistance(-28.67, 10.36, -32.0, 9.6);
            double dist04 = HorizontalDistance(-65.88, -6.14, -72.6, 3.8);
            Assert.InRange(dist13, 3.40, 3.43);
            Assert.InRange(dist04, 11.98, 12.01);
            Assert.True(PlacementVerdict(false, false, dist13), "t13（3.42m，不推不截）必须判合法（分支③）");
            Assert.True(PlacementVerdict(false, true, dist04), "f04（11.9984m，clamped=True）必须判合法（分支②）");

            // 三分支各自的边界与反例（防「凡距离都绿」的假放宽）
            Assert.True(PlacementVerdict(true, false, 2.0), "分支①：推出到恰 2.0m");
            Assert.True(PlacementVerdict(false, true, 12.0), "分支②：截断到恰 12.0m");
            Assert.True(PlacementVerdict(false, false, 12.0), "分支③：上限内原样落点");
            Assert.False(PlacementVerdict(true, false, 3.42), "旗标说推出但距 2.0m 太远 ⇒ 必须红");
            Assert.False(PlacementVerdict(false, true, 11.0), "旗标说截断但距 12.0m 太远 ⇒ 必须红");
            Assert.False(PlacementVerdict(false, false, 1.0), "总门 dist<1.95 ⇒ 必须红");
            Assert.False(PlacementVerdict(false, false, 12.5), "分支③超 12.05 ⇒ 必须红");
            Assert.False(PlacementVerdict(true, true, 2.0), "两旗标不可能同真 ⇒ 必须红");
        }

        // ============================================================================================
        // 二、F21 判定段：三分支阈值字面量 ＋ 总门 ＋ 探针旗标交叉核对（与 F04 同口径）
        // ============================================================================================

        [Fact]
        public void F21PlacementSection_HasThreeBranches_ThresholdLiterals_AndProbeFlagCrossChecks()
        {
            string section = F21PlacementSection(RegressionScriptText());

            // 三分支阈值字面量（逐字沿用 F04 口径，不新放宽）
            Assert.Contains("-ge 1.75", section);
            Assert.Contains("-le 2.25", section);
            Assert.Contains("12.0) -lt 0.25", section);
            Assert.Contains("-ge 1.95", section);
            Assert.Contains("-le 12.05", section);

            // 三分支结构 ＋ 总门
            Assert.Contains("$bwConsistent = $false", section);
            Assert.Contains("if ($bwPushed -eq 'True' -and $bwClamped -eq 'False'", section);
            Assert.Contains("elseif ($bwClamped -eq 'True'", section);
            Assert.Contains("elseif ($bwPushed -eq 'False' -and $bwClamped -eq 'False'", section);
            Assert.Contains("if ($bwCastDist -ge 1.95 -and $bwConsistent)", section);

            // 探针旗标交叉核对（照 F04 补上：dd_bonewalls 的 lastPushedOut/lastClamped 必须与生成日志同值）
            Assert.Contains("Assert 't13 obstacle probe lastPushedOut matches spawn log' $bw13", section);
            Assert.Contains("Assert 't13 obstacle probe lastClamped matches spawn log' $bw13", section);

            // 解析失败必 FAIL（不许改成静默跳过；本轮它正确地把 bug 照出来了）
            string script = RegressionScriptText();
            Assert.Contains("FAIL  t13 obstacle cast-time placement parse", script);
            Assert.Contains("FAIL  f04 obstacle cast-time placement parse", script);
        }

        [Fact]
        public void F04PlacementSection_KeepsThreeBranches_AndItsSpawnRegexHasWhitespaceToo()
        {
            // 同因同批：F04 段三分支原本就在，这里只钉「两处 spawned 正则同批带 \\s*」与 F04 三分支未被回退
            string script = RegressionScriptText();
            int start = script.IndexOf("$bw04CastPosOk = $false; $bw04CX", StringComparison.Ordinal);
            Assert.True(start >= 0, "未找到 F04 落点判定段起点");
            int end = script.IndexOf("f04 obstacle cast-time placement parse", start, StringComparison.Ordinal);
            Assert.True(end > start, "未找到 F04 parse 失败支锚点");
            string section = script.Substring(start, end - start);
            Assert.Contains("12.0) -lt 0.25", section);
            Assert.Contains("-ge 1.95", section);
            Assert.Contains("-le 12.05", section);
            Assert.Contains("Assert 'f04 obstacle probe lastPushedOut matches spawn log' $bw04", section);
            Assert.Contains("Assert 'f04 obstacle probe lastClamped matches spawn log' $bw04", section);
        }

        // ============================================================================================
        // 三、另两处 setup 修复（t06 / W11）：顺序锁，防被改回去
        // ============================================================================================

        [Fact]
        public void T06_GivesWoodAndStone_BeforeRerollcheckAssert_AndExpectationUntouched()
        {
            string s = RegressionScriptText();
            Assert.Equal(1, CountOf(s, "RunCmd 'dd_give Wood 60'"));
            Assert.Equal(1, CountOf(s, "RunCmd 'dd_give Stone 60'"));

            int wood = s.IndexOf("RunCmd 'dd_give Wood 60'", StringComparison.Ordinal);
            int stone = s.IndexOf("RunCmd 'dd_give Stone 60'", StringComparison.Ordinal);
            int rc1 = s.IndexOf("$rc1 = RunCmd 'dd_rerollcheck'", StringComparison.Ordinal);
            int assert = s.IndexOf("Assert 't06 reroll blocked after ring live' $rc1 'can=True'", StringComparison.Ordinal);
            Assert.True(wood >= 0 && stone > wood && rc1 > stone && assert > rc1,
                "dd_give Wood/Stone 60 必须在 $rc1 = dd_rerollcheck 与 can=True 断言之前");
            Assert.DoesNotContain("dd_clearinv", s.Substring(wood, assert - wood));
            // 期望值 can=True 一字未动（不是放宽/改弱）
            Assert.Contains("Assert 't06 reroll blocked after ring live' $rc1 'can=True'", s);
        }

        [Fact]
        public void W11_ClearsCooldownAndRefillsSpirit_BeforeWornCast_AndExpectationUntouched()
        {
            string s = RegressionScriptText();
            int bagCast = s.IndexOf("$w11CastBag = RunCmd 'dd_cast 1'", StringComparison.Ordinal);
            int assert = s.IndexOf("Assert 't02 W11 cast allowed when worn' (RunCmd 'dd_cast 1') 'ok=True'", StringComparison.Ordinal);
            Assert.True(bagCast >= 0 && assert > bagCast);
            string between = s.Substring(bagCast, assert - bagCast);
            Assert.Contains("RunCmd 'dd_clearcd' | Out-Null", between);
            Assert.Contains("RunCmd 'dd_spiritfull' | Out-Null", between);
            // 期望值 ok=True 一字未动
            Assert.Contains("Assert 't02 W11 cast allowed when worn' (RunCmd 'dd_cast 1') 'ok=True'", s);
        }

        [Fact]
        public void DdPosRegex_Unchanged_NotGivenWhitespaceVariant()
        {
            // dd_pos 输出是手工拼串（逗号后无空格）；:1915/:2962 那条正则本来就对，不应跟着加 \s*
            string s = RegressionScriptText();
            Assert.Equal(2, CountOf(s, @"'dd: pos\s+(-?[\d.]+),(-?[\d.]+),(-?[\d.]+)'"));
            Assert.DoesNotContain(@"'dd: pos\s+(-?[\d.]+),\s*", s);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string RegressionScriptText()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "dev", "regression.ps1")).Replace("\r\n", "\n");
        }

        /// <summary>抽出脚本里所有「-match '…spawned skin=…'」单引号正则字面量（当前应为 F21 / F04 两处）。</summary>
        private static List<string> ExtractSpawnRegexes(string script)
        {
            var result = new List<string>();
            foreach (string line in script.Split('\n'))
            {
                if (!line.Contains("spawned skin=") || !line.Contains("-match '")) continue;
                int m = line.IndexOf("-match '", StringComparison.Ordinal);
                int start = m + "-match '".Length;
                int end = line.IndexOf("')", start, StringComparison.Ordinal);
                if (end < 0) continue;
                result.Add(line.Substring(start, end - start));
            }
            return result;
        }

        private static void AssertSpawnGroups(string pattern, string line,
            string x, string y, string z, string yaw, string hp, string pushed, string clamped)
        {
            Match m = Regex.Match(line, pattern);
            Assert.True(m.Success, "spawned 正则未匹配：" + line);
            Assert.Equal("vine", m.Groups[1].Value);
            Assert.Equal(x, m.Groups[2].Value);
            Assert.Equal(y, m.Groups[3].Value);
            Assert.Equal(z, m.Groups[4].Value);
            Assert.Equal(yaw, m.Groups[5].Value);
            Assert.Equal(hp, m.Groups[6].Value);
            Assert.Equal(pushed, m.Groups[7].Value);
            Assert.Equal(clamped, m.Groups[8].Value);
        }

        private static double HorizontalDistance(double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>与脚本 F21/F04 判定式逐字同口径：三分支 ＋ 总门 dist≥1.95。</summary>
        private static bool PlacementVerdict(bool pushedOut, bool clamped, double dist)
        {
            bool consistent = false;
            if (pushedOut && !clamped && dist >= 1.75 && dist <= 2.25) consistent = true;
            else if (clamped && Math.Abs(dist - 12.0) < 0.25) consistent = true;
            else if (!pushedOut && !clamped && dist >= 1.95 && dist <= 12.05) consistent = true;
            return dist >= 1.95 && consistent;
        }

        private static string F21PlacementSection(string script)
        {
            int start = script.IndexOf("$bwCastPosOk = $false; $bwCX", StringComparison.Ordinal);
            Assert.True(start >= 0, "未找到 F21 落点判定段起点（$bwCastPosOk = $false; $bwCX）");
            int end = script.IndexOf("t13 obstacle cast-time placement parse", start, StringComparison.Ordinal);
            Assert.True(end > start, "未找到 F21 parse 失败支锚点");
            return script.Substring(start, end - start);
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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
