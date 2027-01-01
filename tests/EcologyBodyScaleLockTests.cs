using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S17 生态批（2026-12-17 尘拍板）源码锁：
    ///   ① 精英概率 8%→1%、年份偏向 2.2→3.0 两条 v9 迁移规则在表里且绑定值同源；
    ///   ② 年份→体型（线性到上限 1.25）写入单源、归一化区间与掷年同源、各端本地按 dd_year 算（零新 RPC / 零新 ZDO 键）；
    ///   ③ 新 cfg 键「年份体型上限」走 BindRule（数值类房主锁）+ 映射表登记、不进迁移表；
    ///   ④ dev/regression.ps1 迁移版本断言=9（按拍板同步）。
    /// </summary>
    public sealed class EcologyBodyScaleLockTests
    {
        [Fact]
        public void MigrationTable_HasTwoV9Rules_TargetingCoreConstants()
        {
            Assert.Contains(ConfigDefaultMigrationRules.FloatRules, r =>
                r.Key == "魂环.精英怪概率" && Math.Abs(r.LegacyValue - 0.08f) < 1e-6 && Math.Abs(r.CurrentValue - MonsterScalingRules.DefaultEliteChance) < 1e-6);
            Assert.Contains(ConfigDefaultMigrationRules.FloatRules, r =>
                r.Key == "怪物年份.年份随机偏向" && Math.Abs(r.LegacyValue - 2.2f) < 1e-6 && Math.Abs(r.CurrentValue - MonsterScalingRules.DefaultYearSkew) < 1e-6);
            Assert.Equal(0.01f, MonsterScalingRules.DefaultEliteChance, 4);
            Assert.Equal(3.0f, MonsterScalingRules.DefaultYearSkew, 4);
        }

        [Fact]
        public void SourceLock_YearBodyScale_SharesRangeWithRoll_AndSingleWritePath()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string rollBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static int RollYear(Heightmap.Biome biome, string prefabName, out bool elite)");
            string scaleBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static float YearBodyScaleFor(Character c, ZDO zdo, int year, bool elite)");
            string ensure = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static DdMonsterInfo EnsureInfo(Character c)");
            string resolveBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static void ResolveYearRange(Heightmap.Biome biome, string prefabName,");

            // 归一化区间与掷年同源（同一份 ResolveYearRange，含 cfg/锚点/Cap）
            Assert.Contains("ResolveYearRange(biome, prefabName,", rollBody);
            Assert.Contains("ResolveYearRange(biome, prefabName,", scaleBody);
            // 体型写入单源：EnsureInfo 只乘 YearBodyScaleFor 的结果，不直接乘精英常量、不写死 1.25f/1.15f
            Assert.Contains("YearBodyScaleFor(c, zdo, info.Year, info.Elite)", ensure);
            Assert.Contains("c.transform.localScale = c.transform.localScale * bodyScale", ensure);
            Assert.DoesNotContain("1.25f", monsterYear);
            Assert.DoesNotContain("1.15f", monsterYear);
            Assert.Contains("MonsterScalingRules.YearBodyScale(", scaleBody);
            Assert.Contains("MonsterScalingRules.CombineBodyScale(", scaleBody);
            Assert.Contains("MonsterScalingRules.DefaultYearScaleMax", scaleBody);
            // ResolveYearRange 内部仍有全仓唯一 ApplyAnchor（单点锁另见 MonsterAnchorHostTests）
            Assert.Contains("MonsterAnchorRules.ApplyAnchor(", resolveBody);
        }

        [Fact]
        public void SourceLock_YearBodyScale_ZeroNewRpc_AndZeroNewZdoKeys()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string scaleBody = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static float YearBodyScaleFor(Character c, ZDO zdo, int year, bool elite)");
            string ensure = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static DdMonsterInfo EnsureInfo(Character c)");

            // 各端按 ZDO 同步的 dd_year / dd_elite 本地算：不新增 RPC、不新增 ZDO 写
            Assert.DoesNotContain("RPC_", scaleBody);
            Assert.DoesNotContain("ZRoutedRpc", scaleBody);
            Assert.DoesNotContain("zdo.Set(", scaleBody);
            Assert.DoesNotContain("RPC_", ensure);
            Assert.Equal(3, CountOf(ensure, "zdo.Set("));
            Assert.Contains("zdo.Set(\"dd_year\", year)", ensure);
            Assert.Contains("zdo.Set(\"dd_elite\", elite)", ensure);
            Assert.Contains("zdo.Set(\"dd_affix\",", ensure);
        }

        [Fact]
        public void SourceLock_CleanupRestore_UsesSameSingleSource()
        {
            string summon = ReadSource("src", "Core", "SummonYearRules.cs");
            string purge = SourceLockKit.ExtractMethodBody(ReadSource("src", "MonsterYear.cs"),
                "public static void PurgeYearForDebugDummy(Character c)");
            string neutralize = SourceLockKit.ExtractMethodBody(ReadSource("src", "SummonUnitRuntime.cs"),
                "private static void NeutralizeYear(Character c)");

            Assert.Contains("MonsterScalingRules.CombineBodyScale(yearScale, elite, EliteScale)", summon);
            Assert.Contains("YearBodyScaleFor(c, zdoRestore, info.Year, info.Elite)", purge);
            Assert.Contains("ComputePurgeRestore(info.Elite, yearScale, info.AffixCsv,", purge);
            Assert.Contains("YearBodyScaleFor(c, zdo, info.Year, info.Elite)", neutralize);
            Assert.Contains("ComputePurgeRestore(info.Elite, yearScale, info.AffixCsv,", neutralize);
        }

        [Fact]
        public void SourceLock_NewCfgKey_YearScaleMax_IsBindRule_WithMapping_AndNotInMigrationTable()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("CfgYearScaleMax = BindRule(\"怪物年份\", \"年份体型上限\", MonsterScalingRules.DefaultYearScaleMax,", host);
            Assert.DoesNotContain("BindLocal(\"怪物年份\", \"年份体型上限\"", host);
            Assert.Equal(MonsterScalingRules.DefaultYearScaleMax, 1.25f, 4);

            string mapping = SourceLockKit.StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            Assert.Equal(1, CountOf(mapping, "new ConfigLocalizationMapping(\"Years\", \"YearScaleMax\", \"怪物年份\", \"年份体型上限\"),"));

            const string fullKey = "怪物年份.年份体型上限";
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.FloatRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.IntRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.ShortcutRules, r => r.Key == fullKey);
        }

        [Fact]
        public void SourceLock_RegressionScript_MigrationVersionAssertionIsThirteen()
        {
            string script = ReadSource("dev", "regression.ps1");
            // 2026-12-31 v13（客机限制放宽批 3 键）后同步（原钉 12）
            Assert.Contains("AssertRegex 't02 cfg 默认值迁移版本=13' $cfgT02", script);
            Assert.DoesNotContain("AssertRegex 't02 cfg 默认值迁移版本=12'", script);
            Assert.DoesNotContain("AssertRegex 't02 cfg 默认值迁移版本=11'", script);
            Assert.DoesNotContain("AssertRegex 't02 cfg 默认值迁移版本=10'", script);
            Assert.DoesNotContain("AssertRegex 't02 cfg 默认值迁移版本=9'", script);
            Assert.DoesNotContain("AssertRegex 't02 cfg 默认值迁移版本=8'", script);
            // 脚本里不得再有对已改默认值的硬断言（精英概率/年份随机偏向）：二者不在脚本断言面
            foreach (string line in script.Split('\n'))
            {
                int hash = line.IndexOf('#');
                string code = hash >= 0 ? line.Substring(0, hash) : line;
                Assert.DoesNotContain("精英怪概率", code);
                Assert.DoesNotContain("年份随机偏向", code);
            }
        }

        [Fact]
        public void SourceLock_HostFallbacks_UseSingleSourceDefaults()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            string rollHelper = SourceLockKit.ExtractMethodBody(monsterYear,
                "private static int RollWeighted(int min, int max)");
            // 空配置回落不得再与出厂默认不一致（旧 skew 回落 1f / 旧精英概率回落 0.08f 已消除）
            Assert.Contains("MonsterScalingRules.DefaultYearSkew", rollHelper);
            Assert.DoesNotContain(": 1f;", rollHelper);
            Assert.Contains("MonsterScalingRules.DefaultEliteChance", monsterYear);
            Assert.DoesNotContain("0.08f", monsterYear);
            Assert.DoesNotContain(": 2.2f", monsterYear);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
