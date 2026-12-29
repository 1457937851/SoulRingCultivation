using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 2（2026-12-07）· 非伤害收尾四件的执行面锁。
    ///
    /// <para>件 1：<c>duplicate_skill_id</c> / <c>duplicate_fixed</c> 两码带 <see cref="SkillLibraryIssue"/> 同形归属，
    /// 编辑器保存/预览看得到（批 B 挂账 ①）。<b>入池门不得因此变宽</b>——两码仍不进 <see cref="SkillDefV3Lint.LintLibrary"/>。</para>
    /// <para>件 2：<c>tests/</c> 下 7 个 .cs 剥 BOM，BOM 门禁范围扩到 <c>src/</c> + <c>tests/</c>（批 B 挂账 ②）。</para>
    /// <para>件 3：<c>dev/regression.ps1</c> 前置门改用 <c>check.ps1 -KnownRedContinue</c> 并逐字比对
    /// <c>[KnownRed] gate exits:</c> 与白名单（批 C 挂账 ③：旧写法在白名单两红恒在时必然 FAIL）。</para>
    /// <para>件 4（<c>d-wave-spec.md</c> §5.6 锁①口径订正）在仓库外，校验入口 = <c>batch2-doc-verify.py</c>，
    /// 与批 C 的文档批同口径（仓外文档不进 xUnit，见批 C 挂账 ④）。</para>
    /// </summary>
    public sealed class Batch2ClosureTests
    {
        // ============================================================================================
        // 件 1：两码的归属与编辑器可见性
        // ============================================================================================

        private static SkillDefV3 Active(string id, string wuhun)
        {
            SkillTemplate t = SkillDefV3TemplateSeeds.BuildArchetypes()[0];
            SkillDefV3 def = t.Definition;
            def.SkillId = id;
            def.WuhunId = wuhun;
            def.Enabled = true;
            return def;
        }

        private static SkillDefV3 FixedSlot(string id, string wuhun, int ring)
        {
            SkillDefV3 def = Active(id, wuhun);
            def.AcquireMode = SkillDefAcquireMode.Fixed;
            def.FixedRing = ring;
            return def;
        }

        private static bool HasCode(SkillDefLintReport report, string code)
        {
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static SkillDefLintReport Edit(SkillDefV3 def, List<SkillDefV3> library)
        {
            return SkillForgeEditing.LintForEdit(def, null, library, SkillForgeEditing.BudgetLintOptions());
        }

        [Fact]
        public void IdentityConflicts_DuplicateSkillId_AttributedToTheCollidingId()
        {
            var a = Active("dd_b2_dup", "W01");
            var b = Active("dd_b2_dup", "W02");
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintIdentityConflicts(new[] { a, b });

            SkillLibraryIssue hit = Assert.Single(issues, i => i.Code == SkillDefV3Lint.RDuplicateSkillId);
            Assert.Equal("dd_b2_dup", hit.SkillId);   // 归属 = 撞车的那个 id 本身（两份都匹配得上）
            Assert.Equal(SkillDefLintSeverity.Red, hit.Severity);
        }

        [Fact]
        public void IdentityConflicts_DuplicateFixed_AttributedToLaterMembersOnly()
        {
            var a = FixedSlot("dd_b2_f1", "W01", 3);
            var b = FixedSlot("dd_b2_f2", "W01", 3);
            var c = FixedSlot("dd_b2_f3", "W01", 3);
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintIdentityConflicts(new[] { a, b, c });

            string[] hits = issues.Where(i => i.Code == SkillDefV3Lint.RDuplicateFixed).Select(i => i.SkillId).ToArray();
            Assert.Equal(new[] { "dd_b2_f2", "dd_b2_f3" }, hits);   // 首个 = 保留者，不点名
            Assert.Contains("3 个必定技", issues.First(i => i.Code == SkillDefV3Lint.RDuplicateFixed).Message);
        }

        [Fact]
        public void LintSet_StillEmitsBothCodes_WithLegacyFieldNames()
        {
            // 老行为不许丢：LintSet 仍报这两码，字段名仍是 skill_id / fixed_ring（FieldOfLibraryCode 单源）
            var a = FixedSlot("dd_b2_leg", "W01", 4);
            var b = FixedSlot("dd_b2_leg", "W01", 4);
            SkillDefLintReport report = SkillDefV3Lint.LintSet(new[] { a, b });

            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateSkillId && i.Field == "skill_id");
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed && i.Field == "fixed_ring");
        }

        [Fact]
        public void LintForEdit_WithLibrary_DuplicateIdVisible_AndDoesNotLeakToOthers()
        {
            var a = Active("dd_b2_vis", "W01");
            var b = Active("dd_b2_vis", "W02");   // 同 id 的第二份：整库视图必须保住它，否则无重复可判
            var other = Active("dd_b2_clean", "W03");
            var library = new List<SkillDefV3> { a, b, other };

            Assert.True(HasCode(Edit(a, library), SkillDefV3Lint.RDuplicateSkillId), "编辑 a：应看到本条 id 与库里另一条重复");
            Assert.True(HasCode(Edit(b, library), SkillDefV3Lint.RDuplicateSkillId), "编辑 b：同一 id 的每一份都该看到");
            Assert.False(HasCode(Edit(other, library), SkillDefV3Lint.RDuplicateSkillId), "别人的重复 id 不许污染本条");
        }

        [Fact]
        public void LintForEdit_WithLibrary_DuplicateFixedVisibleOnLaterMemberOnly()
        {
            var a = FixedSlot("dd_b2_vf1", "W01", 5);
            var b = FixedSlot("dd_b2_vf2", "W01", 5);
            var library = new List<SkillDefV3> { a, b };

            Assert.False(HasCode(Edit(a, library), SkillDefV3Lint.RDuplicateFixed), "首个必定技是保留者，不该被判红");
            Assert.True(HasCode(Edit(b, library), SkillDefV3Lint.RDuplicateFixed), "后出现的同环必定技该在编辑器里看到红");
        }

        [Fact]
        public void LintLibrary_PoolGate_StaysFreeOfIdentityCodes()
        {
            // 入池裁决一字未动的硬锁：两码只走 LintIdentityConflicts（编辑器面），不进 LintLibrary（入池门面）
            var lib = new List<SkillDefV3> { FixedSlot("dd_b2_g", "W01", 3), FixedSlot("dd_b2_g", "W01", 3) };
            List<SkillLibraryIssue> issues = SkillDefV3Lint.LintLibrary(lib);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RDuplicateSkillId);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RDuplicateFixed);
        }

        [Fact]
        public void ShippedBaseline_HasNoIdentityConflicts_NoEditorNoise()
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            Assert.True(loaded.Defs.Count > 500, "内置库条数异常：" + loaded.Defs.Count);
            Assert.Empty(SkillDefV3Lint.LintIdentityConflicts(loaded.Defs));
        }

        // ============================================================================================
        // 件 2：BOM 门禁（本类独立扫一遍，防批 B 那道锁被改窄后 tests/ 失守）
        // ============================================================================================

        private static readonly string[] BomStrippedFiles =
        {
            "ArmorBreakRulesTests.cs", "EmpowerHitRadiusTests.cs", "SkillChargeRulesTests.cs",
            "SkillEmpowerRulesTests.cs", "SkillToggleSchemaTests.cs",
            "SkillV2PrimitiveGapTests.cs",
        };

        [Fact]
        public void SrcAndTestsCsFiles_HaveNoUtf8Bom()
        {
            string repo = RepoRoot();
            var offenders = new List<string>();
            foreach (string dir in new[] { "src", "tests" })
            {
                foreach (string path in Directory.GetFiles(Path.Combine(repo, dir), "*.cs", SearchOption.AllDirectories))
                {
                    if (path.Contains("\\obj\\") || path.Contains("\\bin\\")) continue;
                    byte[] head = new byte[3];
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read)) fs.Read(head, 0, 3);
                    if (head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
                        offenders.Add(path.Substring(repo.Length).TrimStart('\\'));
                }
            }
            Assert.True(offenders.Count == 0, "带 BOM 的源码：" + string.Join(" / ", offenders.ToArray()));
        }

        [Fact]
        public void BomStripped_SixTestFiles_KeepTheirContent()
        {
            // 剥 BOM 只该动 3 个字节：首字符不再是 BOM、文件仍有实质内容、末尾换行还在
            foreach (string name in BomStrippedFiles)
            {
                string path = Path.Combine(RepoRoot(), "tests", name);
                Assert.True(File.Exists(path), "找不到 " + name);
                byte[] bytes = File.ReadAllBytes(path);
                Assert.False(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, name + " 又出现 BOM");
                Assert.True(bytes.Length > 10000, name + " 内容疑似被截断：" + bytes.Length + " B");
                Assert.Equal((byte)'\n', bytes[bytes.Length - 1]);
            }
        }

        // ============================================================================================
        // 件 3：regression.ps1 前置门（-KnownRedContinue + 白名单逐字比对）
        // ============================================================================================

        [Fact]
        public void RegressionPreGate_UsesKnownRedContinueAndComparesWhitelist()
        {
            Assert.True(PreGateInvariant(RegressionSource()),
                "前置门必须以 check.ps1 -KnownRedContinue 调用，并把 [KnownRed] gate exits: 的内容与白名单（b=1）逐字比对；" +
                "不通过仍必须 exit 1（批 C 挂账 ③：旧写法在白名单两红恒在时必然 FAIL）");
        }

        [Fact]
        public void RegressionPreGate_Mutation_LegacyExitZeroCondition_IsCaught()
        {
            string text = RegressionSource();
            const string head = "if (Test-CheckGateResult $chk) {";
            Assert.Contains(head, text);   // 自证变异前存在
            string mutated = text.Replace(head, "if ($LASTEXITCODE -eq 0 -and $chk -match 'ALL CHECKS PASSED') {");
            Assert.DoesNotContain(head, mutated);
            Assert.False(PreGateInvariant(mutated), "变异（退回旧口径：exit 0 + PASSED）必须被锁判红");
        }

        [Fact]
        public void RegressionPreGate_Mutation_WhitelistContentNotCompared_IsCaught()
        {
            string text = RegressionSource();
            const string compare = "return ($m.Groups[1].Value.Trim() -eq $script:KnownRedExpected)";
            Assert.Contains(compare, text);   // 自证变异前存在
            string mutated = text.Replace(compare, "return $true");
            Assert.DoesNotContain(compare, mutated);
            Assert.False(PreGateInvariant(mutated), "变异（不比对白名单内容、见记码就放行）必须被锁判红");
        }

        [Fact]
        public void RegressionPreGate_Mutation_WhitelistWidened_IsCaught()
        {
            string text = RegressionSource();
            const string decl = "$script:KnownRedExpected = 'b=1'";
            Assert.Contains(decl, text);   // 自证变异前存在
            string mutated = text.Replace(decl, "$script:KnownRedExpected = 'b=1 f=2'");
            Assert.DoesNotContain(decl, mutated);
            Assert.False(PreGateInvariant(mutated), "变异（白名单被放宽到 b 之外）必须被锁判红");
        }

        [Fact]
        public void RegressionPreGate_Mutation_FailBranchNoLongerExits_IsCaught()
        {
            string text = RegressionSource();
            int failAt = text.IndexOf("Log (\"FAIL  checks`n\" + $chk)", StringComparison.Ordinal);
            Assert.True(failAt >= 0);   // 自证变异前存在
            string tail = text.Substring(failAt);
            Assert.Contains("exit 1", tail);
            string mutated = text.Substring(0, failAt) + tail.Replace("            exit 1", "");
            Assert.False(PreGateInvariant(mutated), "变异（前置门红却继续跑）必须被锁判红");
        }

        [Fact]
        public void RegressionPreGate_Mutation_AlwaysPassTestOutDir_IsCaught()
        {
            // 变异：去掉「只有给了 -TestOutDir 才追加」的守卫 ⇒ 默认也换 Gate d 输出目录（默认行为变了）
            string text = RegressionSource();
            const string guard = "if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) { $chkArgs += @('-TestOutDir', $TestOutDir) }";
            Assert.Contains(guard, text);   // 自证变异前存在
            string mutated = text.Replace(guard, "if ($true) { $chkArgs += @('-TestOutDir', $TestOutDir) }");
            Assert.DoesNotContain(guard, mutated);
            Assert.False(PreGateInvariant(mutated), "变异（默认也透传 -TestOutDir）必须被锁判红");
        }

        [Fact]
        public void RegressionScript_ChecksOnlySwitchAppendedAfterLegacySwitches()
        {
            string text = RegressionSource();
            Assert.Contains("[switch]$ChecksOnly", text);
            Assert.Contains("if ($ChecksOnly) {", text);
            // 位置参数兼容：新开关必须在既有三个 switch 之后（历史按位置传参的调用点不被改绑）
            int skipChecks = text.IndexOf("[switch]$SkipChecks", StringComparison.Ordinal);
            int skipBuild = text.IndexOf("[switch]$SkipBuild", StringComparison.Ordinal);
            int withOcr = text.IndexOf("[switch]$WithOcr", StringComparison.Ordinal);
            int checksOnly = text.IndexOf("[switch]$ChecksOnly", StringComparison.Ordinal);
            Assert.True(skipChecks >= 0 && skipChecks < skipBuild && skipBuild < withOcr && withOcr < checksOnly,
                "param 块顺序被改：" + skipChecks + "/" + skipBuild + "/" + withOcr + "/" + checksOnly);
            // -TestOutDir（字符串）也必须追加在末尾，不得插进三个既有 switch 之间
            Assert.True(checksOnly < text.LastIndexOf("[string]$TestOutDir", StringComparison.Ordinal),
                "-TestOutDir 必须追加在 -ChecksOnly 之后");
        }

        /// <summary>
        /// 前置门文本不变量（去注释后判定）。返回 false = 掉回了「白名单红恒 FAIL」或「记码即放行」任一侧。
        /// </summary>
        private static bool PreGateInvariant(string t)
        {
            // ① 必须以 -KnownRedContinue 调 check.ps1（白名单红恒在时前置门才不再恒 FAIL）
            if (!t.Contains("$chkArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'dev\\check.ps1'), '-KnownRedContinue')")) return false;
            // ② -TestOutDir 只能显式开启时透传（默认命令行与历史一致：Gate d 不换输出目录）
            if (!t.Contains("if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) { $chkArgs += @('-TestOutDir', $TestOutDir) }")) return false;
            // ③ 旧的「exit 0 且 PASSED」判据必须消失
            if (t.Contains("$LASTEXITCODE -eq 0 -and $chk -match 'ALL CHECKS PASSED'")) return false;
            // ④ 白名单期望值单源在场（且恰是 b 一门 1；d 的 StatCap 3 红 2026-12-20 销账后不再记码）
            if (!t.Contains("$script:KnownRedExpected = 'b=1'")) return false;
            // ⑤ 必须提取 [KnownRed] gate exits: 并逐字比对（Trim 后 -eq，不是 Contains / 松 match）
            if (!t.Contains("'\\[KnownRed\\] gate exits:\\s*([^\\r\\n]*)'")) return false;
            if (!t.Contains("return ($m.Groups[1].Value.Trim() -eq $script:KnownRedExpected)")) return false;
            // ⑥ 判定必须由 Test-CheckGateResult 收口
            if (!t.Contains("if (Test-CheckGateResult $chk) {")) return false;
            // ⑦ 通过时要把核对结果写进报告（不许只写一行 PASS checks）
            if (!t.Contains("Log (\"PASS  checks  (\" + (Get-CheckGateDetail $chk) + \")\")")) return false;
            // ⑧ 不通过仍必须立刻 exit 1
            int failAt = t.IndexOf("Log (\"FAIL  checks`n\" + $chk)", StringComparison.Ordinal);
            if (failAt < 0) return false;
            int exitAt = t.IndexOf("exit 1", failAt, StringComparison.Ordinal);
            if (exitAt < 0 || exitAt - failAt > 240) return false;
            return true;
        }

        /// <summary>读 regression.ps1 并归一化：CRLF→LF、逐行砍掉 `#` 注释（锚点全在代码行上）。</summary>
        private static string RegressionSource()
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), "dev", "regression.ps1")).Replace("\r\n", "\n");
            var sb = new System.Text.StringBuilder(raw.Length);
            foreach (string line in raw.Split('\n'))
            {
                int cut = line.IndexOf('#');
                sb.Append(cut < 0 ? line : line.Substring(0, cut)).Append('\n');
            }
            return sb.ToString();
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
