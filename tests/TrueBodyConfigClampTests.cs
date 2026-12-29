using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单 truebody-cfg：武魂真身时长/冷却改为 cfg 可配（方案 A）。
    /// 运行时取值 = cfg（[武魂] 真身持续秒数 / 真身冷却秒数）经 BalanceClampRules 钳位；
    /// cfg 未绑定（null）或玩家手改出 NaN/±Infinity 一律回落 TrueBodyRules canon 默认。
    /// </summary>
    public sealed class TrueBodyConfigClampTests
    {
        // ---------- 时长：默认 300s（T4-a 由 25 改定），下限 1s，不设上限 ----------

        [Theory]
        [InlineData(300f, 300f)]      // canon 默认值原样通过（需求 truebody-v1 §B1：25 -> 300）
        [InlineData(1f, 1f)]          // 恰好下限
        [InlineData(0f, 1f)]          // 0 → 钳到 1 秒（0 会让真身开即关）
        [InlineData(-30f, 1f)]        // 负数 → 钳到 1 秒
        [InlineData(0.001f, 1f)]      // 极小正数 → 钳到 1 秒
        [InlineData(30f, 30f)]        // 正常调大
        [InlineData(120.5f, 120.5f)]  // 小数原样保留
        [InlineData(3600f, 3600f)]    // 不设上限
        public void TrueBodyDurationSeconds_ClampsFloorAtOneSecondWithoutCeiling(float configured, float expected)
        {
            Assert.Equal(expected, BalanceClampRules.TrueBodyDurationSeconds(configured));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void TrueBodyDurationSeconds_FallsBackToCanonOnNanOrInfinity(float configured)
        {
            // 坏值进 TrueBodyUntil 会让真身状态机永远卡死/立刻结束，必须回落默认值
            Assert.Equal(TrueBodyRules.DurationSeconds, BalanceClampRules.TrueBodyDurationSeconds(configured));
        }

        [Fact]
        public void TrueBodyDurationSeconds_FallsBackToCanonWhenConfigNotBound()
        {
            // cfg 条目尚未绑定（BindConfig 之前或绑定失败）→ 宿主传 null
            Assert.Equal(TrueBodyRules.DurationSeconds, BalanceClampRules.TrueBodyDurationSeconds(null));
        }

        // ---------- 冷却：默认 600s，下限 0s（0 = 可连续开启），不设上限 ----------

        [Theory]
        [InlineData(600f, 600f)]      // canon 默认值原样通过
        [InlineData(0f, 0f)]          // 0 = 无冷却（管理员调试口径）
        [InlineData(-5f, 0f)]         // 负数 → 钳到 0
        [InlineData(0.001f, 0.001f)]  // 极小正数原样保留（冷却没有 1 秒下限）
        [InlineData(30f, 30f)]
        [InlineData(1200f, 1200f)]    // 不设上限
        public void TrueBodyCooldownSeconds_ClampsFloorAtZeroWithoutCeiling(float configured, float expected)
        {
            Assert.Equal(expected, BalanceClampRules.TrueBodyCooldownSeconds(configured));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void TrueBodyCooldownSeconds_FallsBackToCanonOnNanOrInfinity(float configured)
        {
            Assert.Equal(TrueBodyRules.CooldownSeconds, BalanceClampRules.TrueBodyCooldownSeconds(configured));
        }

        [Fact]
        public void TrueBodyCooldownSeconds_FallsBackToCanonWhenConfigNotBound()
        {
            Assert.Equal(TrueBodyRules.CooldownSeconds, BalanceClampRules.TrueBodyCooldownSeconds(null));
        }

        [Fact]
        public void CanonDefaults_KeepDocAgreedValues()
        {
            // cfg 默认值说明（「默认 300」「默认 600」）与 canon 常量必须同源，改一个不改另一个即为文案谎报
            Assert.Equal(300f, TrueBodyRules.DurationSeconds);
            Assert.Equal(600f, TrueBodyRules.CooldownSeconds);
        }
    }

    /// <summary>
    /// 工单 truebody-cfg · 源码锁：真身时长/冷却只能经 cfg + BalanceClampRules 一处消费。
    /// 防回归：任何人再在 SkillSystem 里直读 TrueBodyRules.DurationSeconds / CooldownSeconds，
    /// 就会出现「cfg 改了但某条账本/某个计时器还是 25/600」的断环。
    /// 注：仓库 src 文件是 CRLF，File.ReadAllText 不归一化换行，含换行的断言必须先归一化。
    /// </summary>
    public sealed class TrueBodyConfigSourceLockTests
    {
        [Fact]
        public void SourceLock_SkillSystemHasNoDirectCanonConstantReads()
        {
            string skillSystem = ReadSource("src", "SkillSystem.cs");

            Assert.DoesNotContain("TrueBodyRules.DurationSeconds", skillSystem);
            Assert.DoesNotContain("TrueBodyRules.CooldownSeconds", skillSystem);
        }

        [Fact]
        public void SourceLock_SkillSystemResolvesBothValuesThroughClampRulesOnce()
        {
            string skillSystem = ReadSource("src", "SkillSystem.cs");

            // 正向锁：不只是「删干净了」，而是必须真经钳位函数解析一次（否则把功能删掉也能过上面那条）
            Assert.Equal(1, CountOf(skillSystem, "BalanceClampRules.TrueBodyDurationSeconds("));
            Assert.Equal(1, CountOf(skillSystem, "BalanceClampRules.TrueBodyCooldownSeconds("));
            Assert.Contains("soul.TrueBodyUntil = Time.time + durationSeconds;", skillSystem);
            Assert.Contains("soul.TrueBodyReady = Time.time + cooldownSeconds;", skillSystem);
            // 账本 Duration 与 TrueBodyUntil 同源：两处具名参数 + 盾反构造一处位置参数，共三处全部改读局部变量
            Assert.Equal(2, CountOf(skillSystem, "Duration = durationSeconds"));
            // 缩进/换行无关计数（T1 truebody-v1 把开启序列包进 try 后整体右移了一级，缩进宽度不是契约）：
            // 锁的语义 = 盾反构造按「位置参数 durationSeconds → InitialCharges」传值，且全文件只有这一处
            Assert.Equal(1, CountOfWhitespaceAgnostic(skillSystem, "durationSeconds, parrySpec.Value.InitialCharges,"));
        }

        [Fact]
        public void SourceLock_TrueBodyMessageUsesResolvedDurationNotHardcoded25()
        {
            string skillSystem = ReadSource("src", "SkillSystem.cs");
            // r2 P3①：提示文案不得再写死「（25 秒）」：cfg 把时长改成 12 秒时文案必须跟着变
            Assert.DoesNotContain("（25 秒）", skillSystem);
            // truebody-open-notice：提示整句拼装下沉 Core（TrueBodyRules.BuildOpenNotice，秒数模板与格式化在 Core 单源），
            // 宿主只把本次实际生效的 durationSeconds 传进去；旧 durationText / dmgPart / 辅助文案分支副本绝迹。
            Assert.Contains("DouluoPlugin.ShowMsg(TrueBodyRules.BuildOpenNotice(soul.SoulId, soul.SoulCategory, durationSeconds, visualPart, stowedHandItems));", skillSystem);
            Assert.Equal(1, CountOf(skillSystem, "TrueBodyRules.BuildOpenNotice("));
            Assert.DoesNotContain("durationText", skillSystem);
            Assert.DoesNotContain("dmgPart", skillSystem);
            Assert.DoesNotContain("团队增益展开", skillSystem);
        }

        [Fact]
        public void SourceLock_PluginBindsBothEntriesWithCanonDefaults()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            Assert.Contains("public static ConfigEntry<float> CfgTrueBodySeconds;", plugin);
            Assert.Contains("public static ConfigEntry<float> CfgTrueBodyCooldownSeconds;", plugin);
            Assert.Contains("CfgTrueBodySeconds = BindRule(\"武魂\", \"真身持续秒数\", TrueBodyRules.DurationSeconds", plugin);
            Assert.Contains("CfgTrueBodyCooldownSeconds = BindRule(\"武魂\", \"真身冷却秒数\", TrueBodyRules.CooldownSeconds", plugin);
        }

        [Fact]
        public void SourceLock_OnlyAllowlistedFilesTouchTheCanonConstants()
        {
            // 允许引用 canon 常量的**完整名单**（多一个就是断环，少一个就有人自己拷字面量）：
            //   BalanceClampRules.cs      —— 钳位回落真源（null / NaN / ±∞）
            //   TrueBodyRules.cs          —— 常量声明处
            //   DouluoDalu.cs             —— cfg BindRule 默认值
            //   ConfigDefaultMigrationRules.cs —— 第 7 版迁移**目标值**（必须等于 canon，禁另抄 300f）
            //   TrueBodyWeaknessRules.cs  —— 虚弱公式缺省入参（缺省 = canon 本次时长）
            // 其余 src 文件直读即为断环（本次工单只核真身两条常量）。
            string srcDir = Path.Combine(RepoRoot(), "src");
            string[] files = Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories);
            string[] allow =
            {
                "BalanceClampRules.cs", "TrueBodyRules.cs", "DouluoDalu.cs",
                "ConfigDefaultMigrationRules.cs", "TrueBodyWeaknessRules.cs"
            };
            foreach (string file in files)
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                string name = Path.GetFileName(file);
                if (Array.IndexOf(allow, name) >= 0) continue;
                string text = File.ReadAllText(file);
                Assert.DoesNotContain("TrueBodyRules.DurationSeconds", text);
                Assert.DoesNotContain("TrueBodyRules.CooldownSeconds", text);
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        /// <summary>
        /// 缩进/换行无关的锚点计数：先把连续空白折叠成单个空格再数。
        /// 只用于「参数按序传入」这类**语义**锁——缩进宽度不该成为红（T1 把真身开启序列包进 try 后整体右移了一级）。
        /// </summary>
        private static int CountOfWhitespaceAgnostic(string text, string needle)
        {
            return CountOf(CollapseWhitespace(text), CollapseWhitespace(needle));
        }

        private static string CollapseWhitespace(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            bool lastWasSpace = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastWasSpace) { sb.Append(' '); lastWasSpace = true; }
                    continue;
                }
                sb.Append(c);
                lastWasSpace = false;
            }
            return sb.ToString();
        }
    }
}
