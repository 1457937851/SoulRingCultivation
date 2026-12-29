using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B8 半B · K11「B04 灵鹿进随机池黑名单」离线锁（O-20）。
    /// 规格真源：spec-truebody-rework-v2.md §2.11 / §6.1 O-20；口径卡 K11；forensics-blacklist.md。
    ///
    /// <para>锁 4 件事：① 黑名单恰 7 只（原 6 只不动 + B04）；② 全池 49 / 兽桶 21（器 20 / Boss 8 不动，
    /// 百分比 47/47/6 独立常量不动）；③ 定向兽池/随机兽桶种子抽样恰 21 只且永不出 B04；
    /// ④ 真身映射表不变（MappedSouls 30、映射兽 22 含 B04、AppliesTo("B04")=true）——
    /// 两个「22」别混：映射兽 22 含 B04 ≠ 随机池兽 21 不含 B04。附源码锁与内存变异反例。</para>
    /// </summary>
    public sealed class TrueBodyReworkB8K11Tests
    {
        private static readonly string[] Blacklist7 = { "B04", "B09", "B12", "B13", "B21", "B22", "B24" };

        [Fact]
        public void O20_Blacklist_ExactlySeven_IncludesB04_OldSixRetained()
        {
            Assert.NotNull(WuhunData.ById("B01")); // 触发 EnsureLoaded
            foreach (string id in Blacklist7)
            {
                Assert.NotNull(WuhunData.ById(id)); // 不删 roster（老档仍可解析）
                Assert.True(WuhunData.IsRandomPoolExcluded(id), id + " 应在随机池黑名单");
            }
            Assert.False(WuhunData.IsRandomPoolExcluded("B01"));
            Assert.False(WuhunData.IsRandomPoolExcluded(null));

            int excluded = 0;
            foreach (WuhunDef def in WuhunData.All)
            {
                if (WuhunData.IsRandomPoolExcluded(def.Id)) excluded++;
            }
            Assert.Equal(7, excluded);
        }

        [Fact]
        public void O20_PoolSpecs_FullPool49_Beast21_Weapon20_Boss8_PercentUnchanged()
        {
            Assert.Equal(49, AwakenRerollRules.AwakenPoolSpecs.RandomPoolTotal);
            Assert.Equal(20, AwakenRerollRules.AwakenPoolSpecs.WeaponPoolTotal);
            Assert.Equal(21, AwakenRerollRules.AwakenPoolSpecs.BeastPoolTotal);
            Assert.Equal(8, AwakenRerollRules.AwakenPoolSpecs.BossPoolTotal);

            var random = AwakenRerollRules.AwakenPoolSpecs.RandomPool;
            Assert.Equal(49, random.Total);
            Assert.Equal(20, random.WeaponCount);
            Assert.Equal(21, random.BeastCount);
            Assert.Equal(8, random.BossCount);
            Assert.Equal(49, random.WeaponCount + random.BeastCount + random.BossCount);

            var beast = AwakenRerollRules.AwakenPoolSpecs.BeastPool;
            Assert.Equal(21, beast.Total);
            Assert.Equal(21, beast.BeastCount);
            Assert.Equal(0, beast.BossCount);

            // 百分比 47/47/6 是独立常量（黑名单只缩分母，权重不动）
            Assert.Equal(47, AwakenRerollRules.AwakenPoolSpecs.RandomWeaponPct);
            Assert.Equal(47, AwakenRerollRules.AwakenPoolSpecs.RandomBeastPct);
            Assert.Equal(6, AwakenRerollRules.AwakenPoolSpecs.RandomBossPct);
        }

        [Fact]
        public void O20_RollBeastBucket_SeededDraw_Exactly21Souls_NoB04()
        {
            Assert.NotNull(WuhunData.ById("B01"));
            var rng = new Random(20261218);
            var hits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 8000; i++)
            {
                WuhunDef def = WuhunData.Roll("beast", () => 0f, n => rng.Next(n));
                Assert.NotNull(def);
                Assert.Equal("beast", def.Category);
                Assert.False(WuhunData.IsRandomPoolExcluded(def.Id), def.Id + " 不应从 beast 池抽出");
                hits.Add(def.Id);
            }
            Assert.Equal(21, hits.Count);
            Assert.DoesNotContain("B04", hits);
        }

        [Fact]
        public void O20_RollRandomBeastBranch_SeededDraw_Exactly21Souls_NoB04()
        {
            Assert.NotNull(WuhunData.ById("B01"));
            var rng = new Random(20261218);
            var hits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 8000; i++)
            {
                WuhunDef def = WuhunData.Roll("random", () => 0.8f, n => rng.Next(n));
                Assert.NotNull(def);
                Assert.Equal("beast", def.Category);
                Assert.False(WuhunData.IsRandomPoolExcluded(def.Id), def.Id + " 不应从 random 兽桶抽出");
                hits.Add(def.Id);
            }
            Assert.Equal(21, hits.Count);
            Assert.DoesNotContain("B04", hits);
        }

        [Fact]
        public void O20_TwoTwentyTwos_Distinct_Mapping22RetainsB04_RandomPool21ExcludesB04()
        {
            Assert.NotNull(WuhunData.ById("B01"));

            // ① 真身映射兽 22 只（含 B04）——K11 禁删 B04 映射
            Assert.Equal(30, TrueBodyInputRules.MappedSouls.Count);
            Assert.Contains("B04", TrueBodyInputRules.MappedSouls);
            int mappedBeasts = 0;
            foreach (string soul in TrueBodyInputRules.MappedSouls)
            {
                if (soul.StartsWith("B", StringComparison.Ordinal)) mappedBeasts++;
            }
            Assert.Equal(22, mappedBeasts);
            Assert.NotNull(TrueBodyInputRules.MappingFor("B04"));
            Assert.True(MonsterAttackTemplateRules.AppliesTo("B04"));

            // ② 随机池兽 21 只（不含 B04）+ 器 20 + Boss 8 = 49
            int poolWeapons = 0, poolBeasts = 0, poolBosses = 0;
            foreach (WuhunDef def in WuhunData.All)
            {
                if (WuhunData.IsRandomPoolExcluded(def.Id)) continue;
                if (def.Category == "weapon") poolWeapons++;
                else if (def.Category == "beast") poolBeasts++;
                else if (def.Category == "boss") poolBosses++;
            }
            Assert.Equal(20, poolWeapons);
            Assert.Equal(21, poolBeasts);
            Assert.Equal(8, poolBosses);
            Assert.Equal(49, poolWeapons + poolBeasts + poolBosses);
            Assert.True(WuhunData.IsRandomPoolExcluded("B04"));
        }

        [Fact]
        public void O20_SourceLock_Constants_AndMutationIsCaught()
        {
            string wuhun = ReadCode("src/Core/WuhunData.cs");
            string awaken = ReadCode("src/Core/AwakenRerollRules.cs");

            Assert.True(WuhunBlacklistInvariant(wuhun), "WuhunData 黑名单集合应恰含 7 只（含 B04）");
            Assert.True(AwakenConstantsInvariant(awaken), "AwakenRerollRules 应 49/21/20/8＋百分比 47/47/6");

            // 变异反例：去掉 B04（黑名单 7→6）必红
            string mutatedBlacklist = wuhun.Replace("\"B04\", \"B09\"", "\"B09\"");
            Assert.NotEqual(wuhun, mutatedBlacklist);
            Assert.False(WuhunBlacklistInvariant(mutatedBlacklist), "去 B04 后黑名单锁必须判红");

            // 变异反例：全池 49→50 或兽桶 21→22 必红
            string mutatedTotal = awaken.Replace("RandomPoolTotal = 49;", "RandomPoolTotal = 50;");
            Assert.NotEqual(awaken, mutatedTotal);
            Assert.False(AwakenConstantsInvariant(mutatedTotal), "全池改回 50 必红");

            string mutatedBeast = awaken.Replace("BeastPoolTotal = 21;", "BeastPoolTotal = 22;");
            Assert.NotEqual(awaken, mutatedBeast);
            Assert.False(AwakenConstantsInvariant(mutatedBeast), "兽桶改回 22 必红");
        }

        private static bool WuhunBlacklistInvariant(string code)
        {
            int at = code.IndexOf("s_randomPoolExcluded", StringComparison.Ordinal);
            if (at < 0) return false;
            int open = code.IndexOf('{', at);
            if (open < 0) return false;
            int close = code.IndexOf('}', open);
            if (close < 0) return false;
            string body = code.Substring(open, close - open);
            foreach (string id in Blacklist7)
            {
                if (!body.Contains("\"" + id + "\"", StringComparison.Ordinal)) return false;
            }
            // 恰 7 个字符串字面量（防偷偷多塞/少塞）
            int count = 0;
            int idx = 0;
            while ((idx = body.IndexOf('"', idx)) >= 0) { count++; idx++; }
            return count == 14; // 7 个 id × 2 个引号
        }

        private static bool AwakenConstantsInvariant(string code)
        {
            return code.Contains("public const int RandomPoolTotal = 49;", StringComparison.Ordinal)
                && code.Contains("public const int WeaponPoolTotal = 20;", StringComparison.Ordinal)
                && code.Contains("public const int BeastPoolTotal = 21;", StringComparison.Ordinal)
                && code.Contains("public const int BossPoolTotal = 8;", StringComparison.Ordinal)
                && code.Contains("public const int RandomWeaponPct = 47;", StringComparison.Ordinal)
                && code.Contains("public const int RandomBeastPct = 47;", StringComparison.Ordinal)
                && code.Contains("public const int RandomBossPct = 6;", StringComparison.Ordinal);
        }

        private static string ReadRaw(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadCode(string rel)
        {
            return SourceLockKit.StripComments(ReadRaw(rel));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Directory.Build.props"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("找不到仓库根（Directory.Build.props）");
        }
    }
}
