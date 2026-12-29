using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// dist 污染工具缺陷·方案 C 的配套锁（2026-12-16）。
    ///
    /// <para><b>背景</b>：<c>dev/build.ps1</c> 原先无条件重打 <c>dist\*.zip</c>，<c>dev/check.ps1</c> 的 Gate e 无条件调
    /// build.ps1，<c>dev/regression.ps1</c> 默认又同时跑检查段与构建段 ⇒ 每跑一次回归就把发布 zip 重打成含当前 DLL
    /// 的同版本号 zip（「同版本号不同内容」）。方案 C：build.ps1 加 <c>-NoPackage</c>、check.ps1 加 <c>-SkipGateE</c>，
    /// regression.ps1 默认传两者。</para>
    ///
    /// <para><b>本锁守四件事</b>：① 两个开关默认 false（显式开启才生效，历史无参行为不变）；② regression.ps1 确实
    /// 传了这两个开关；③ 打包段与 Gate e 真的在开关门内（变异：去掉门 ⇒ 红）；④ **发布把关不削弱**——
    /// 「发布验收必须不带 -SkipGateE / -NoPackage」的铁律说明必须同时活在 dev/check.ps1 与 docs/项目交接.md（防被删）。</para>
    ///
    /// <para><b>锁不住的边</b>：本锁只锁脚本文本不变量（不执行 PowerShell）；「-NoPackage 真的不重打 zip」的
    /// 运行时证据见 .scratch/mp-fix3-dist/build-report.md（worktree 内实跑 + 前后 md5 对比）。</para>
    /// </summary>
    public sealed class DistPackagingGuardTests
    {
        // ============================================================================================
        // 一、dev/build.ps1：-NoPackage 开关（默认 false）+ 打包段在门内
        // ============================================================================================

        [Fact]
        public void BuildScript_NoPackageSwitch_DefaultsFalse_AndPackagingGuarded()
        {
            string text = ScriptText("build.ps1");
            Assert.True(BuildNoPackageInvariant(text),
                "build.ps1 必须：param 含 [switch]$NoPackage 且无 = $true 默认；打包段（New-CleanZipFromDir 双 zip）" +
                "必须在 if ($NoPackage) { … } else { … } 门内；构建与 -Install 段保留在门外");
        }

        [Fact]
        public void BuildScript_Mutation_GuardRemoved_IsCaught()
        {
            // 变异：把 -NoPackage 门换成 $false（= 永远打包，开关失效）⇒ 必须红
            string text = ScriptText("build.ps1");
            const string guard = "if ($NoPackage) {";
            Assert.Contains(guard, text);   // 自证变异前存在
            string mutated = text.Replace(guard, "if ($false) {");
            Assert.NotEqual(text, mutated);
            Assert.False(BuildNoPackageInvariant(mutated), "变异（-NoPackage 门失效）必须被锁判红");
        }

        [Fact]
        public void BuildScript_Mutation_SwitchDefaultsTrue_IsCaught()
        {
            // 变异：给 switch 加 = $true（无参跑就跳过打包 ⇒ 历史默认行为被改）⇒ 必须红
            string text = ScriptText("build.ps1");
            const string decl = "[switch]$NoPackage";
            Assert.Contains(decl, text);   // 自证变异前存在
            string mutated = text.Replace(decl, "[switch]$NoPackage = $true");
            Assert.NotEqual(text, mutated);
            Assert.False(BuildNoPackageInvariant(mutated), "变异（-NoPackage 默认变 true）必须被锁判红");
        }

        // ============================================================================================
        // 二、dev/check.ps1：-SkipGateE 开关（默认 false）+ Gate e 在门内
        // ============================================================================================

        [Fact]
        public void CheckScript_SkipGateESwitch_DefaultsFalse_AndGateEGuarded()
        {
            string text = ScriptText("check.ps1");
            Assert.True(CheckSkipGateEInvariant(text),
                "check.ps1 必须：param 含 [switch]$SkipGateE 且无 = $true 默认；Gate e 的 build.ps1 调用与 " +
                "Assert-Gate 'e' 必须在 if ($SkipGateE) { … } else { … } 的 else 门内；Gate f 照旧在门后");
        }

        [Fact]
        public void CheckScript_Mutation_GuardRemoved_IsCaught()
        {
            string text = ScriptText("check.ps1");
            const string guard = "if ($SkipGateE) {";
            Assert.Contains(guard, text);   // 自证变异前存在
            string mutated = text.Replace(guard, "if ($false) {");
            Assert.NotEqual(text, mutated);
            Assert.False(CheckSkipGateEInvariant(mutated), "变异（-SkipGateE 门失效）必须被锁判红");
        }

        [Fact]
        public void CheckScript_Mutation_SwitchDefaultsTrue_IsCaught()
        {
            string text = ScriptText("check.ps1");
            const string decl = "[switch]$SkipGateE";
            Assert.Contains(decl, text);   // 自证变异前存在
            string mutated = text.Replace(decl, "[switch]$SkipGateE = $true");
            Assert.NotEqual(text, mutated);
            Assert.False(CheckSkipGateEInvariant(mutated), "变异（-SkipGateE 默认变 true ⇒ 无参 check.ps1 也不验打包）必须被锁判红");
        }

        // ============================================================================================
        // 三、dev/regression.ps1：默认传两个开关（且不是靠 -SkipChecks/-SkipBuild 跳过整段）
        // ============================================================================================

        [Fact]
        public void RegressionScript_PassesSkipGateEAndNoPackage()
        {
            string text = RegressionSource();
            Assert.True(RegressionPackagingInvariant(text),
                "regression.ps1 的 checks 段必须给 check.ps1 追加 -SkipGateE，build 段必须给 build.ps1 传 -Install -NoPackage");
            // 不得改成「跳过整段」来回避打包（那会连门禁/构建装机一起丢）
            Assert.Contains("if (-not $SkipChecks) {", text);
            Assert.Contains("if (-not $SkipBuild) {", text);
        }

        [Fact]
        public void RegressionScript_Mutation_DropSkipGateE_IsCaught()
        {
            string text = RegressionSource();
            const string append = "$chkArgs += @('-SkipGateE')";
            Assert.Contains(append, text);   // 自证变异前存在
            string mutated = text.Replace(append, "$chkArgs += @('-Nothing')");
            Assert.NotEqual(text, mutated);
            Assert.False(RegressionPackagingInvariant(mutated), "变异（回归不再跳过 Gate e ⇒ 会重打 dist）必须被锁判红");
        }

        [Fact]
        public void RegressionScript_Mutation_DropNoPackage_IsCaught()
        {
            string text = RegressionSource();
            const string buildCall = "(Join-Path $root 'dev\\build.ps1') -Install -NoPackage";
            Assert.Contains(buildCall, text);   // 自证变异前存在
            string mutated = text.Replace(buildCall, "(Join-Path $root 'dev\\build.ps1') -Install");
            Assert.NotEqual(text, mutated);
            Assert.False(RegressionPackagingInvariant(mutated), "变异（build 段不再带 -NoPackage ⇒ 会重打 dist）必须被锁判红");
        }

        // ============================================================================================
        // 四、发布把关铁律（防被删）：发布验收必须不带两个开关
        // ============================================================================================

        [Fact]
        public void ReleaseRule_MustRemainInCheckScript_AndReleaseDoc()
        {
            // 用原文（不剥注释）：铁律就写在注释/文档里，被删即红
            string checkRaw = RawScript("check.ps1");
            Assert.Contains("发布验收必须不带", checkRaw);
            Assert.Contains("-SkipGateE", checkRaw);
            Assert.Contains("-NoPackage", checkRaw);
            Assert.Contains("DistPackagingGuardTests.cs", checkRaw);

            string doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "项目交接.md")).Replace("\r\n", "\n");
            Assert.Contains("发布验收必须不带", doc);
            Assert.Contains("-SkipGateE", doc);
            Assert.Contains("-NoPackage", doc);
            Assert.Contains("DistPackagingGuardTests.cs", doc);
        }

        [Fact]
        public void ReleaseRule_Mutation_RuleTextDeleted_IsCaught()
        {
            // 反例：把 check.ps1 里的铁律说明放宽/删掉 ⇒ 规则判红
            string checkRaw = RawScript("check.ps1");
            string relaxed = checkRaw.Replace("发布验收必须不带", "发布验收可带");
            Assert.NotEqual(checkRaw, relaxed);
            Assert.False(RuleTextInvariant(relaxed), "铁律说明被放宽必须被锁判红");
            string unwired = checkRaw.Replace("DistPackagingGuardTests.cs", "其它测试");
            Assert.NotEqual(checkRaw, unwired);
            Assert.False(RuleTextInvariant(unwired), "铁律指向的锁名被删必须被锁判红");
        }

        // ============================================================================================
        // 不变量与辅助
        // ============================================================================================

        private static bool RuleTextInvariant(string checkRaw)
        {
            if (string.IsNullOrEmpty(checkRaw)) return false;
            if (checkRaw.IndexOf("发布验收必须不带", StringComparison.Ordinal) < 0) return false;
            if (checkRaw.IndexOf("DistPackagingGuardTests.cs", StringComparison.Ordinal) < 0) return false;
            return true;
        }

        private static bool BuildNoPackageInvariant(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string paramBlock = ParamBlock(text);
            if (paramBlock == null) return false;
            if (paramBlock.IndexOf("[switch]$NoPackage", StringComparison.Ordinal) < 0) return false;
            if (paramBlock.IndexOf("[switch]$NoPackage =", StringComparison.Ordinal) >= 0) return false;   // 默认只能 false（无初值）
            if (paramBlock.IndexOf("= $true", StringComparison.Ordinal) >= 0) return false;

            // 打包段必须在 if ($NoPackage) { ... } else { ... } 的 else 分支内
            int guard = text.IndexOf("if ($NoPackage) {", StringComparison.Ordinal);
            if (guard < 0) return false;
            int elseAt = text.IndexOf("} else {", guard, StringComparison.Ordinal);
            if (elseAt < 0) return false;
            int z1 = text.IndexOf("New-CleanZipFromDir $manualStage $manualZip", elseAt, StringComparison.Ordinal);
            int z2 = text.IndexOf("New-CleanZipFromDir $managerStage $managerZip", elseAt, StringComparison.Ordinal);
            if (z1 < 0 || z2 < 0) return false;
            // 门的 else 之前不得出现任何打包写盘调用（否则等于无条件打包）
            int firstZipBeforeElse = text.IndexOf("New-CleanZipFromDir $", StringComparison.Ordinal);
            if (firstZipBeforeElse >= 0 && firstZipBeforeElse < elseAt) return false;
            // 构建、-Install 段必须在门之后仍保留（开关只跳打包）
            if (text.IndexOf("INSTALLED -> $dest", elseAt, StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("BUILD OK -> $outDll", StringComparison.Ordinal) < 0) return false;
            return true;
        }

        private static bool CheckSkipGateEInvariant(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string paramBlock = ParamBlock(text);
            if (paramBlock == null) return false;
            if (paramBlock.IndexOf("[switch]$SkipGateE", StringComparison.Ordinal) < 0) return false;
            if (paramBlock.IndexOf("[switch]$SkipGateE =", StringComparison.Ordinal) >= 0) return false;   // 默认只能 false（无初值）
            if (paramBlock.IndexOf("= $true", StringComparison.Ordinal) >= 0) return false;

            int guard = text.IndexOf("if ($SkipGateE) {", StringComparison.Ordinal);
            if (guard < 0) return false;
            int elseAt = text.IndexOf("} else {", guard, StringComparison.Ordinal);
            if (elseAt < 0) return false;
            // Gate e 的重打包调用与收敛点必须在 else 分支内（门后）
            int pkgCall = text.IndexOf("& powershell.exe @pkgArgs", elseAt, StringComparison.Ordinal);
            int gateE = text.IndexOf("Assert-Gate 'e' $LASTEXITCODE", elseAt, StringComparison.Ordinal);
            if (pkgCall < 0 || gateE < 0) return false;
            // 门的 else 之前不得出现 Gate e 的调用（否则 SkipGateE 拦不住）
            int firstPkg = text.IndexOf("& powershell.exe @pkgArgs", StringComparison.Ordinal);
            if (firstPkg < elseAt) return false;
            int firstGateE = text.IndexOf("Assert-Gate 'e' $LASTEXITCODE", StringComparison.Ordinal);
            if (firstGateE < elseAt) return false;
            // Gate f 必须在门之后照常跑（跳过的只有 Gate e）
            int gateF = text.IndexOf("=== [Gate f] Skill-Docs", StringComparison.Ordinal);
            if (gateF < gateE) return false;
            return true;
        }

        private static bool RegressionPackagingInvariant(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            // checks 段：先 -KnownRedContinue，再追加 -SkipGateE（保留既有锁定文本行）
            if (text.IndexOf("$chkArgs += @('-SkipGateE')", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("'-KnownRedContinue')", StringComparison.Ordinal) < 0) return false;
            // build 段：-Install 与 -NoPackage 同传
            if (text.IndexOf("(Join-Path $root 'dev\\build.ps1') -Install -NoPackage", StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>读脚本原文（CRLF→LF；不剥注释：PowerShell 注释不是本仓 SourceLockKit 的 C 风格口径，且铁律文本就在注释里）。</summary>
        private static string ScriptText(string file)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "dev", file)).Replace("\r\n", "\n");
        }

        private static string RawScript(string file)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "dev", file)).Replace("\r\n", "\n");
        }

        /// <summary>去注释后的 regression.ps1（逐行砍 # 注释，同 Batch2ClosureTests 口径）。</summary>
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

        /// <summary>取 param( ... ) 块文本（到第一个 ASCII ')'；注释已在调用方剥离）。</summary>
        private static string ParamBlock(string text)
        {
            int head = text.IndexOf("param(", StringComparison.Ordinal);
            if (head < 0) return null;
            int tail = text.IndexOf(")", head + 6, StringComparison.Ordinal);
            if (tail < 0) return null;
            return text.Substring(head, tail - head + 1);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
