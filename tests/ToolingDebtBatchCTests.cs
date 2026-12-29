using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 C（2026-12-07 夜间自主批）· 工具债与文档批的**源码锁 + 文档锁**。
    ///
    /// <para><b>为什么锁在测试里而不是只靠人工看 diff</b>：`dev/check.ps1` 是本仓唯一的全门禁入口，
    /// 它的两个新开关（`-TestOutDir` / `-KnownRedContinue`）都带一条「默认行为不得变」的硬约束：
    /// 团队每天都靠「无参 `check.ps1` 在 Gate b 首红停手、exit=1」这条逐字行为判断白名单外有没有新红。
    /// 开关一旦让默认路径悄悄变宽（例如默认也继续、或默认也塞 OutDir），**所有人会拿到一份假绿的日志却毫无察觉**。
    /// 故这里把「默认路径」钉成文本不变量，并配可跑变异（把不变量破坏掉必须判红）。</para>
    ///
    /// <para><b>文档锁为什么在仓内</b>：`dist/DouluoDalu/CHANGELOG.md` 是随包外发文档（Gate e 校验它首条
    /// 版本标题 == ModVersion），它的数字会直接印给玩家与朋友。历史上这一段落曾经长期写着
    /// 「本版交付空占位 {"skills":[],"version":1}」而库里其实已有数百条（见 `beast-rename-build-report.md`
    /// 挂账 #1）。本片起：**CHANGELOG 里声明的内置库条数必须等于 `data/skill_baseline_v4.json` 的实测条数**，
    /// 不一致即红——文档吹的牛必须能被数据兑现。</para>
    ///
    /// <para><b>锁不住的边（显式声明）</b>：这里只锁文本形状与数字一致性，不执行 PowerShell。
    /// 「无参运行逐字等价」的运行时证据是批 C 报告的 §2（旧脚本逐字节副本 vs 新脚本各两轮、掩码耗时后
    /// 逐行 diff=0、stderr 相同、退出码相同），不进 xUnit（跑门禁需要 dotnet + Valheim 目录，属端外动作）。</para>
    /// </summary>
    public class ToolingDebtBatchCTests
    {
        // --------------------------------------------------------------------------------------------
        // 一、dev/check.ps1：默认路径逐字不变（-TestOutDir / -KnownRedContinue 只能是「显式开启」）
        // --------------------------------------------------------------------------------------------

        [Fact]
        public void CheckScript_DefaultGateD_KeepsLegacyCommandAndAddsNoOutDir()
        {
            string text = StripComments(ReadSource("dev", "check.ps1"));

            Assert.True(GateDDefaultInvariant(text),
                "Gate d 默认路径必须与历史逐字一致：$testArgs 只含 test/-c Release/--no-restore/--disable-build-servers，" +
                "只有 -TestOutDir 非空时才追加 -p:OutDir=<隔离目录>；且必须仍以 `& $dotnet @testArgs` 执行。");
        }

        [Fact]
        public void CheckScript_DefaultGateD_Mutation_AlwaysAppendOutDir_IsCaught()
        {
            // 变异：去掉「只有给了 -TestOutDir 才追加」的守卫 ⇒ 默认也带 OutDir（默认行为变了）⇒ 必须判红
            string text = StripComments(ReadSource("dev", "check.ps1"));
            const string guard = "if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) {";
            Assert.Contains(guard, text); // 自证：变异前守卫确实存在

            string mutated = text.Replace(guard, "if ($true) {");
            Assert.DoesNotContain(guard, mutated);
            Assert.False(GateDDefaultInvariant(mutated), "变异（默认也追加 -p:OutDir）必须被锁判红");
        }

        [Fact]
        public void CheckScript_DefaultFirstRed_StillExitsImmediately()
        {
            string text = StripComments(ReadSource("dev", "check.ps1"));

            Assert.True(FirstRedInvariant(text),
                "默认（无 -KnownRedContinue）必须任一非零立即 exit <该门退出码>；" +
                "只有白名单门 b/d 在显式开关下才允许记码继续。");
        }

        [Fact]
        public void CheckScript_DefaultFirstRed_Mutation_AlwaysContinue_IsCaught()
        {
            // 变异：把「默认 exit」改成「默认也继续」（等于把 -KnownRedContinue 变成永真）⇒ 必须判红
            string text = StripComments(ReadSource("dev", "check.ps1"));
            const string guard = "if (-not ($KnownRedContinue -and ($recordableGates -contains $Gate))) { exit $Code }";
            Assert.Contains(guard, text); // 自证变异前存在

            string mutated = text.Replace(guard, "if ($false) { exit $Code }");
            Assert.DoesNotContain(guard, mutated);
            Assert.False(FirstRedInvariant(mutated), "变异（默认不再首红 exit）必须被锁判红");
        }

        [Fact]
        public void CheckScript_KnownRedContinue_OnlySoftensWhitelistedGates()
        {
            string text = StripComments(ReadSource("dev", "check.ps1"));

            Assert.True(KnownRedInvariant(text),
                "-KnownRedContinue 只允许对白名单门 b/d 记码继续；其余门（a/c/ce/e/f）红必须立即停，" +
                "且收尾在存在记码时不得打印 'ALL CHECKS PASSED'（那是真全绿的专用行）。");
        }

        [Fact]
        public void CheckScript_KnownRedContinue_Mutation_WholeWhitelistOpen_IsCaught()
        {
            // 变异：把白名单扩成全部（'b','d' → 'a-core','b','c','d','e','f-docs' 之类）⇒ 必须判红
            string text = StripComments(ReadSource("dev", "check.ps1"));
            const string whitelist = "$recordableGates = @('b', 'd')";
            Assert.Contains(whitelist, text); // 自证变异前存在

            string mutated = text.Replace(whitelist, "$recordableGates = @('a-core', 'b', 'c', 'd', 'e', 'f-docs')");
            Assert.DoesNotContain(whitelist, mutated);
            Assert.False(KnownRedInvariant(mutated), "变异（白名单被扩大）必须被锁判红");
        }

        [Fact]
        public void CheckScript_ParamsAppendedAfterLegacyOnes_KeepsPositionalCompatibility()
        {
            string text = StripComments(ReadSource("dev", "check.ps1"));

            Assert.True(ParamOrderInvariant(text),
                "新开关必须**追加**在既有参数之后（$UpdateBaseline / $ValheimDir / $JotunnDll 的相对顺序不得变），" +
                "否则历史按位置传参的调用点（如 `check.ps1 -ValheimDir X` 之外的 positional 用法）会静默绑错参数。");
        }

        [Fact]
        public void CheckScript_ParamsOrder_Mutation_InsertBeforeLegacy_IsCaught()
        {
            // 变异：把 TestOutDir 插到 ValheimDir 之前（位置参数语义被改）⇒ 必须判红
            string text = StripComments(ReadSource("dev", "check.ps1"));
            const string testOutDecl = "[string]$TestOutDir = ''";
            Assert.Contains(testOutDecl, text); // 自证变异前存在

            string mutated = text.Replace("[string]$ValheimDir = ", testOutDecl + ",\r\n    [string]$ValheimDir = ")
                                 .Replace(testOutDecl + ",\n    [string]$JotunnDll", "[string]$JotunnDll");
            Assert.False(ParamOrderInvariant(mutated), "变异（新参数插到旧参数之前）必须被锁判红");
        }

        // --------------------------------------------------------------------------------------------
        // 二、dist/DouluoDalu/CHANGELOG.md：当前版本段必须与真实数据兑现（条数 / 换包边界 / 无旧占位话术）
        // --------------------------------------------------------------------------------------------

        [Fact]
        public void Changelog_CurrentVersionSection_ExistsAndIsFirst()
        {
            string changelog = ReadSource("dist", "DouluoDalu", "CHANGELOG.md");
            string version = ModVersion();

            Match first = Regex.Match(changelog, @"(?m)^##\s+(\d+\.\d+\.\d+)\b");
            Assert.True(first.Success, "CHANGELOG.md 找不到任何 '## x.y.z' 版本标题");
            Assert.Equal(version, first.Groups[1].Value);
        }

        [Fact]
        public void Changelog_BuiltinLibraryCount_MustMatchRealData()
        {
            string changelog = ReadSource("dist", "DouluoDalu", "CHANGELOG.md");
            int actual = BuiltinLibraryCount();

            Assert.True(actual > 0, "内置库应当至少有一条定义（当前实测 " + actual + " 条）");
            Assert.True(BuiltinCountClaimInvariant(changelog, actual),
                "CHANGELOG 当前版本段里声明的内置库条数必须等于 data/skill_baseline_v4.json 的实测条数（" + actual + " 条）；" +
                "文档数字与数据不一致时以数据为准，改文档。");
        }

        [Fact]
        public void Changelog_BuiltinCount_Mutation_OffByOne_IsCaught()
        {
            // 变异：声明的条数差 1（515 → 514）⇒ 必须判红（这类笔误正是本锁存在的理由）
            string changelog = ReadSource("dist", "DouluoDalu", "CHANGELOG.md");
            int actual = BuiltinLibraryCount();

            Match m = Regex.Match(changelog, @"内置技能库[^\n]*?=\s*(\d+)\s*条");
            Assert.True(m.Success, "CHANGELOG 里找不到「内置技能库 … = N 条」声明行");

            string mutated = changelog.Replace(
                "内置技能库 `Data/skill_baseline_v4.json` = " + m.Groups[1].Value + " 条",
                "内置技能库 `Data/skill_baseline_v4.json` = " + (actual - 1) + " 条");
            Assert.NotEqual(changelog, mutated); // 自证变异真发生
            Assert.False(BuiltinCountClaimInvariant(mutated, actual), "变异（条数差 1）必须被锁判红");
        }

        [Fact]
        public void Changelog_NoStaleEmptyPlaceholderWording()
        {
            string section = CurrentVersionSection(ReadSource("dist", "DouluoDalu", "CHANGELOG.md"));

            Assert.True(NoStaleWordingInvariant(section),
                "当前版本段不得再出现「空占位 {\"skills\":[],\"version\":1}」或「122 条真实定义归数据迁移单」这类" +
                "早已与现实不符的旧话术（beast-rename-build-report.md 挂账 #1 的债）。");
        }

        [Fact]
        public void Changelog_NoStaleWording_Mutation_ReinsertPlaceholder_IsCaught()
        {
            // 变异：把旧话术塞回去 ⇒ 必须判红
            string section = CurrentVersionSection(ReadSource("dist", "DouluoDalu", "CHANGELOG.md"));
            string mutated = section + "\n- 本版交付**空占位** `{\"skills\":[],\"version\":1}`；122 条真实定义归数据迁移单。\n";

            Assert.True(NoStaleWordingInvariant(section));
            Assert.False(NoStaleWordingInvariant(mutated), "变异（塞回空占位旧话术）必须被锁判红");
        }

        [Fact]
        public void Changelog_CurrentVersion_StatesRepackBoundary()
        {
            string section = CurrentVersionSection(ReadSource("dist", "DouluoDalu", "CHANGELOG.md"));

            Assert.Contains("混连", section);
            Assert.Contains("整包换新", section);
        }

        // --------------------------------------------------------------------------------------------
        // 不变量（纯函数：输入文本 → bool；变异测试直接喂被破坏的文本）
        // --------------------------------------------------------------------------------------------

        /// <summary>Gate d 默认路径不变量：只有 -TestOutDir 非空才追加 -p:OutDir，且默认命令行与历史逐字一致。</summary>
        internal static bool GateDDefaultInvariant(string text)
        {
            const string baseArgs = "$testArgs = @('test', $testProj, '-c', 'Release', '--no-restore', '--disable-build-servers')";
            const string guard = "if (-not [string]::IsNullOrWhiteSpace($TestOutDir)) {";
            const string append = "$testArgs += \"-p:OutDir=$isolatedOut\"";
            const string invoke = "& $dotnet @testArgs";
            const string legacyInline = "& $dotnet test $testProj -c Release --no-restore --disable-build-servers";

            if (text.IndexOf(baseArgs, StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf(guard, StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf(append, StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf(invoke, StringComparison.Ordinal) < 0) return false;
            // 历史行内命令行必须已经不存在（否则等于两条路并存，谁生效看执行顺序 ⇒ 不可审计）
            if (text.IndexOf(legacyInline, StringComparison.Ordinal) >= 0) return false;

            // 顺序：guard 必须在 append 之前，append 必须在 invoke 之前（否则隔离参数根本传不进去）
            int g = text.IndexOf(guard, StringComparison.Ordinal);
            int a = text.IndexOf(append, StringComparison.Ordinal);
            int i = text.IndexOf(invoke, StringComparison.Ordinal);
            return g < a && a < i;
        }

        /// <summary>首红策略不变量：默认 exit 分支在、白名单恰为 b/d、12 个门位都收敛到 Assert-Gate。</summary>
        internal static bool FirstRedInvariant(string text)
        {
            const string exitGuard = "if (-not ($KnownRedContinue -and ($recordableGates -contains $Gate))) { exit $Code }";
            if (text.IndexOf(exitGuard, StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("$recordableGates = @('b', 'd')", StringComparison.Ordinal) < 0) return false;

            // 旧的逐条 exit 行不得残留（残留 = 有门绕过了收敛函数，-KnownRedContinue 对它无效且无人察觉）
            if (Regex.IsMatch(text, @"if\s*\(\s*\$LASTEXITCODE\s+-ne\s+0\s*\)\s*\{\s*exit\s+\$LASTEXITCODE\s*\}")) return false;

            // 全部门位都必须在收敛函数上（顺序即执行顺序，锁死）
            string[] gates =
            {
                "a-core", "a-plugin", "a-gatetool", "a-pe", "b", "c", "ce", "d-restore", "d", "e", "f-docs", "f-schema"
            };
            int last = -1;
            foreach (string gate in gates)
            {
                string call = "Assert-Gate '" + gate + "' $LASTEXITCODE";
                int at = text.IndexOf(call, StringComparison.Ordinal);
                if (at < 0 || at < last) return false;
                last = at;
            }
            return true;
        }

        /// <summary>-KnownRedContinue 不变量：白名单恰 b/d、EAP 仅在开关开启时降级、有记码时不得打印 PASSED。</summary>
        internal static bool KnownRedInvariant(string text)
        {
            if (text.IndexOf("$recordableGates = @('b', 'd')", StringComparison.Ordinal) < 0) return false;

            // EAP 降级必须是「开关开启才降」，且原断言（Stop）仍在
            if (text.IndexOf("$ErrorActionPreference = 'Stop'", StringComparison.Ordinal) < 0) return false;
            if (text.IndexOf("if ($KnownRedContinue) { $ErrorActionPreference = 'Continue' }", StringComparison.Ordinal) < 0) return false;

            // 记码分支必须落在「有白名单红」的条件下，且 PASSED 只在无记码时打印
            int completed = text.IndexOf("ALL CHECKS COMPLETED", StringComparison.Ordinal);
            int passed = text.IndexOf("ALL CHECKS PASSED", StringComparison.Ordinal);
            if (completed < 0 || passed < 0) return false;
            if (completed > passed) return false; // COMPLETED 必须先于（所属的 if 分支早于）PASSED
            if (Regex.IsMatch(text, @"if\s*\(\s*\$knownRed\.Count\s+-gt\s+0\s*\)\s*\{" ) == false) return false;
            // 记码模式退出码取首笔（不得无条件 exit 0）
            return Regex.IsMatch(text, @"exit\s*\(\[int\]\(\$knownRed\[0\]\.Substring\(\$knownRed\[0\]\.IndexOf\('='\) \+ 1\)\)\)");
        }

        /// <summary>参数顺序不变量：三个历史参数相对顺序不变，新参数追加其后。</summary>
        internal static bool ParamOrderInvariant(string text)
        {
            int head = text.IndexOf("param(", StringComparison.Ordinal);
            int tail = text.IndexOf(")", head + 6, StringComparison.Ordinal);
            if (head < 0 || tail < 0) return false;
            string block = text.Substring(head, tail - head);

            string[] ordered =
            {
                "[switch]$UpdateBaseline", "[string]$ValheimDir", "[string]$JotunnDll", "[string]$TestOutDir", "[switch]$KnownRedContinue"
            };
            int last = -1;
            foreach (string p in ordered)
            {
                int at = block.IndexOf(p, StringComparison.Ordinal);
                if (at < 0 || at < last) return false;
                last = at;
            }
            return true;
        }

        /// <summary>CHANGELOG 条数兑现不变量：段内「内置技能库 … = N 条」的 N 必须等于实测条数。</summary>
        internal static bool BuiltinCountClaimInvariant(string changelog, int actual)
        {
            string section = CurrentVersionSection(changelog);
            Match m = Regex.Match(section, @"内置技能库[^\n]*?=\s*(\d+)\s*条");
            if (!m.Success) return false;
            int claimed;
            if (!int.TryParse(m.Groups[1].Value, out claimed)) return false;
            return claimed == actual;
        }

        /// <summary>旧话术不变量：空占位与「122 条」迁移口径不得再出现在当前版本段。</summary>
        internal static bool NoStaleWordingInvariant(string section)
        {
            if (section.IndexOf("{\"skills\":[],\"version\":1}", StringComparison.Ordinal) >= 0) return false;
            if (Regex.IsMatch(section, @"122\s*条真实定义")) return false;
            if (section.IndexOf("交付**空占位**", StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        // --------------------------------------------------------------------------------------------
        // helpers
        // --------------------------------------------------------------------------------------------

        /// <summary>取 CHANGELOG 首个版本段（从首条 '## x.y.z' 到下一个 '## ' 之前）。</summary>
        private static string CurrentVersionSection(string changelog)
        {
            Match head = Regex.Match(changelog, @"(?m)^##\s+\d+\.\d+\.\d+");
            Assert.True(head.Success, "CHANGELOG.md 找不到版本段");
            int start = head.Index;
            Match next = Regex.Match(changelog.Substring(start + 3), @"(?m)^##\s+");
            int end = next.Success ? start + 3 + next.Index : changelog.Length;
            return changelog.Substring(start, end - start);
        }

        /// <summary>内置库实测条数（真源 = data/skill_baseline_v4.json，走运行时同一条解析链）。</summary>
        private static int BuiltinLibraryCount()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "缺少内置库：" + path);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "内置库解析失败：" + r.Error);
            return r.Defs.Count;
        }

        /// <summary>单源版本号：Directory.Build.props 的 &lt;ModVersion&gt;。</summary>
        private static string ModVersion()
        {
            string props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"), Encoding.UTF8);
            Match m = Regex.Match(props, @"<ModVersion>\s*([^<\s]+)\s*</ModVersion>");
            Assert.True(m.Success, "Directory.Build.props 缺少 <ModVersion>");
            return m.Groups[1].Value;
        }

        /// <summary>
        /// 剔注释（只针对 PowerShell 的行注释 `#`）：注释里的字样不得满足锁，也不得干扰变异替换。
        /// 保守实现：逐行剥掉「不在单/双引号内」的首个 `#` 之后的全部内容（本脚本的注释都在行首或行尾）。
        /// </summary>
        private static string StripComments(string text)
        {
            var sb = new StringBuilder(text.Length);
            string[] lines = text.Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.EndsWith("\r", StringComparison.Ordinal) ? raw.Substring(0, raw.Length - 1) : raw;
                bool inSingle = false;
                bool inDouble = false;
                int cut = -1;
                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (c == '\'' && !inDouble) { inSingle = !inSingle; continue; }
                    if (c == '"' && !inSingle) { inDouble = !inDouble; continue; }
                    if (c == '#' && !inSingle && !inDouble) { cut = i; break; }
                }
                sb.Append(cut >= 0 ? line.Substring(0, cut) : line).Append('\n');
            }
            return sb.ToString();
        }

        private static string ReadSource(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts)), Encoding.UTF8);
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
