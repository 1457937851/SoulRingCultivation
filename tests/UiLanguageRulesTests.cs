using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// T-lang 界面语言开关（cfg [界面]语言 = auto / zh / en）：纯值部分直测真值表。
    /// auto = 跟随 Valheim 游戏语言（英文系→英文，其余→中文）；zh / en 强制；越界值收敛 auto。
    /// </summary>
    // 串行域（2026-12-11 flaky 根治批）：语言面测试（mode→L.UseEnglish 判定真值表 + 宿主接线源码锁）与全仓
    // 语言态测试同域串行，防后人往本文件加真实 L.UseEnglish 用例时漏挂（口径同静态族 Wiring 类归队先例）。
    [Collection("StaticRuntimeState")]
    public sealed class UiLanguageRulesTests
    {
        [Fact]
        public void Tokens_AreExactlyThreeWithAutoFirst()
        {
            Assert.Equal(new[] { "auto", "zh", "en" }, UiLanguageRules.Tokens);
            // 缺省值必须与候选表首项一致：F1 下拉的缺省项与代码缺省不能各写一套
            Assert.Equal("auto", UiLanguageRules.DefaultMode);
            Assert.Equal(UiLanguageRules.DefaultMode, UiLanguageRules.Tokens[0]);
            Assert.Equal("auto", UiLanguageRules.ModeAuto);
            Assert.Equal("zh", UiLanguageRules.ModeChinese);
            Assert.Equal("en", UiLanguageRules.ModeEnglish);
        }

        // 越界收敛：合法三值以外的任何输入（含 null/空白/中文/近似词）一律收敛 auto
        [Theory]
        [InlineData(null, "auto")]
        [InlineData("", "auto")]
        [InlineData("   ", "auto")]
        [InlineData("auto", "auto")]
        [InlineData(" AUTO ", "auto")]
        [InlineData("zh", "zh")]
        [InlineData(" ZH\t", "zh")]
        [InlineData("en", "en")]
        [InlineData("En", "en")]
        [InlineData("english", "auto")]   // 不做同义词宽容：写错就是写错，收敛方向固定 auto
        [InlineData("中文", "auto")]
        [InlineData("cn", "auto")]
        [InlineData("auto2", "auto")]
        [InlineData("0", "auto")]
        public void Normalize_CollapsesEverythingElseToAuto(string raw, string expected)
        {
            Assert.Equal(expected, UiLanguageRules.Normalize(raw));
        }

        [Theory]
        [InlineData("English", true)]
        [InlineData("english", true)]
        [InlineData(" EN ", true)]
        [InlineData("en", true)]
        [InlineData("eng", true)]
        [InlineData("en-US", true)]        // BCP47 写法也认
        [InlineData("en_US", true)]
        [InlineData("Chinese", false)]
        [InlineData("Swedish", false)]
        [InlineData("England", false)]     // 只认归一化 token，不做前缀匹配
        [InlineData("-en", false)]
        [InlineData(null, false)]
        [InlineData("", false)]
        public void IsEnglishLike_OnlyAcceptsEnglishTokens(string gameLanguage, bool expected)
        {
            Assert.Equal(expected, UiLanguageRules.IsEnglishLike(gameLanguage));
        }

        // 判定真值表：mode × 游戏语言 → L.UseEnglish
        [Theory]
        // zh 强制：不看游戏语言
        [InlineData("zh", "English", false)]
        [InlineData("zh", null, false)]
        // en 强制：不看游戏语言
        [InlineData("en", "Chinese", true)]
        [InlineData("en", null, true)]
        // auto 跟随游戏语言
        [InlineData("auto", "English", true)]
        [InlineData("auto", "en-US", true)]
        [InlineData("auto", "Chinese", false)]
        [InlineData("auto", "Swedish", false)]
        [InlineData("auto", null, false)]      // 读不到游戏语言 → 中文（本 Mod 出厂语言）
        [InlineData("auto", "", false)]
        // 越界值 ⇒ 收敛 auto ⇒ 结果与 auto 完全一致（不是「一律中文」）
        [InlineData("bogus", "English", true)]
        [InlineData("bogus", "Chinese", false)]
        [InlineData(null, "English", true)]
        public void ResolveUseEnglish_TruthTable(string mode, string gameLanguage, bool expected)
        {
            Assert.Equal(expected, UiLanguageRules.ResolveUseEnglish(mode, gameLanguage));
        }
    }

    /// <summary>
    /// T-lang 宿主接线源码锁：① 硬编码 `L.UseEnglish = false` 不得回潮
    /// ② cfg 四链（声明 / 绑定 / 消费 / 游戏语言来源）都在 ③ 帧循环复查先于 CfgEnabled 早退。
    /// </summary>
    public sealed class UiLanguageWiringSourceLockTests
    {
        [Fact]
        public void SourceLock_HardcodedUseEnglishFalseIsGone()
        {
            string code = StripComments(ReadSource("src", "DouluoDalu.cs"));
            Assert.DoesNotContain("L.UseEnglish = false", code);
            // 全宿主只允许一处赋值（= 而非 ==）：再出现第二处就是「同语义两处各写」的前兆
            Assert.Single(Regex.Matches(code, @"L\.UseEnglish\s*=[^=]"));
            Assert.Contains("L.UseEnglish = useEnglish;", code);
        }

        [Fact]
        public void SourceLock_CfgUiLanguageIsDeclaredBoundAndConsumed()
        {
            string code = StripComments(ReadSource("src", "DouluoDalu.cs"));
            // 声明
            Assert.Contains("public static ConfigEntry<string> CfgUiLanguage;", code);
            // 绑定：节名/键名必须是字面量（ConfigLocalizationRules 两把源码锁只认字面量），BindLocal 每人自选，候选 = Core Tokens
            Assert.Contains("CfgUiLanguage = BindLocal(\"界面\", \"语言\", UiLanguageRules.ModeAuto", code);
            Assert.Contains("new AcceptableValueList<string>(UiLanguageRules.Tokens)", code);
            // 消费：唯一判定入口 + 启动首发 + cfg 变更重算
            Assert.Contains("UiLanguageRules.ResolveUseEnglish(", code);
            Assert.Contains("CfgUiLanguage.SettingChanged += (sender, args) => RefreshUiLanguage(true);", code);
            Assert.Contains("RefreshUiLanguage(false);", code);
            // 帧循环按秒复查（auto 要跟随游戏语言；游戏语言可能在 Awake 之后才定 / 游戏内被改）
            Assert.Contains("RefreshUiLanguage(true);", code);
        }

        [Fact]
        public void SourceLock_GameLanguageComesFromValheimLocalization()
        {
            string code = StripComments(ReadSource("src", "DouluoDalu.cs"));
            // 走游戏自己的读数口径，不自己拼 PlatformPrefs 私有键（键名跟版本走会静默错判）
            Assert.Contains("Localization.instance", code);
            Assert.Contains("GetSelectedLanguage()", code);
            Assert.DoesNotContain("PlatformPrefs", code);
            // 游戏未就绪时不得抢先碰 Localization.instance（getter 会当场 new 单例并跑 SetStartupLanguage）
            Assert.Contains("if (FejdStartup.instance == null && Hud.instance == null) return null;", code);
            // 读失败必须告警（禁静默谎报），且只告警一次
            Assert.Contains("s_gameLanguageWarned = true;", code);
        }

        [Fact]
        public void SourceLock_PerFrameRefreshRunsBeforeCfgEnabledEarlyReturn()
        {
            string code = StripComments(ReadSource("src", "DouluoDalu.cs"));
            int update = code.IndexOf("void Update()", StringComparison.Ordinal);
            Assert.True(update > 0, "找不到 Update()");
            string body = SliceBracedBlock(code, code.IndexOf('{', update));

            int refresh = body.IndexOf("RefreshUiLanguage(true);", StringComparison.Ordinal);
            int earlyReturn = body.IndexOf("if (!CfgEnabled.Value) return;", StringComparison.Ordinal);
            Assert.True(refresh > 0, "Update 里找不到界面语言复查");
            Assert.True(earlyReturn > 0, "Update 里找不到 CfgEnabled 早退");
            // 总开关关掉也得跟游戏语言一致（否则下次开总开关要先重启才对齐）
            Assert.True(refresh < earlyReturn, "界面语言复查必须在 CfgEnabled 早退之前");

            // 按秒节流（不得每帧重复求值）
            Assert.Contains("Time.time >= s_nextUiLangRefreshAt", body);
            Assert.Contains("s_nextUiLangRefreshAt = Time.time + 1f;", body);
        }

        // ---- 读源码 / 剔除注释 / 切花括号块（只列本文件用到的极简版，不与其它测试类共享）----

        // 先剔注释再匹配：注释里出现被禁字面量（如说明「已移除 xxx」）不能算违纪（本仓既有教训）
        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧实现是正则块/行注释（不认字符串）；探针核对本文件实际输入 src 语料逐字节相同，委托后字符串内注释符不再被误剥。</summary>
        private static string StripComments(string source)
        {
            return SourceLockKit.StripComments(source);
        }

        /// <summary>从 openBraceIdx 处的 '{' 按花括号配平切出整块（含首尾括号）；委托 tests/SourceLockKit.cs 单源（跳过字符串/char/注释里的花括号，不再依赖「本方法体内没有带裸花括号的字符串」这种假设）。</summary>
        private static string SliceBracedBlock(string source, int openBraceIdx)
        {
            return SourceLockKit.SliceBracedBlock(source, openBraceIdx);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "读不到源码：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
