using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class BeastProfileRulesTests
    {
        // 单测运行目录被重定向到 E:\tools\dotnet-home\test-bin，无法靠 cwd 找仓库；
        // 用 [CallerFilePath] 在编译期把本文件绝对路径烘进来，再回退一级拿到仓库根（仅离线门禁用）。
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        [Fact]
        public void ProfileValues_HasFifteenDistinctWhitelistEntries()
        {
            Assert.Equal(15, BeastProfileRules.ProfileValues.Length);
            Assert.Equal(15, new HashSet<string>(BeastProfileRules.ProfileValues).Count);
        }

        [Fact]
        public void WeaknessValues_HasSixDistinctWhitelistEntries()
        {
            Assert.Equal(6, BeastProfileRules.WeaknessValues.Length);
            Assert.Equal(6, new HashSet<string>(BeastProfileRules.WeaknessValues).Count);
        }

        [Fact]
        public void TriValues_HasThreeDistinctWhitelistEntries()
        {
            Assert.Equal(3, BeastProfileRules.TriValues.Length);
            Assert.Equal(3, new HashSet<string>(BeastProfileRules.TriValues).Count);
        }

        [Theory]
        [InlineData("敏攻", true)]
        [InlineData("坦克", true)]
        [InlineData("敏攻冲锋", true)]
        [InlineData("特殊机动", true)]
        [InlineData("法伤AOE", true)]
        [InlineData("毒虫", true)]
        [InlineData("法伤", true)]
        [InlineData("敏攻穿刺", true)]
        [InlineData("火冲锋", true)]
        [InlineData("特殊飞行", true)]
        [InlineData("Boss敏攻", true)]
        [InlineData("Boss坦克", true)]
        [InlineData("Boss飞行", true)]
        [InlineData("Boss法伤", true)]
        [InlineData("Boss敏攻穿刺", true)]
        [InlineData(" 敏攻 ", true)] // Trim 后命中
        [InlineData("", false)]
        [InlineData("毒虫(水演出)", false)] // D1：不带括号注脚
        [InlineData("Boss", false)]
        [InlineData("特殊", false)] // weakness 值，非 profile
        [InlineData("刺客", false)]
        public void IsKnownProfile_AcceptsWhitelist_RejectsOthers(string value, bool expected)
        {
            Assert.Equal(expected, BeastProfileRules.IsKnownProfile(value));
        }

        [Theory]
        [InlineData("敏攻", true)]
        [InlineData("坦克", true)]
        [InlineData("飞行", true)]
        [InlineData("毒虫", true)]
        [InlineData("法伤", true)]
        [InlineData("特殊", true)]
        [InlineData(" 坦克 ", true)]
        [InlineData("", false)]
        [InlineData("Boss敏攻", false)]
        [InlineData("高", false)]
        public void IsKnownWeakness_AcceptsWhitelist_RejectsOthers(string value, bool expected)
        {
            Assert.Equal(expected, BeastProfileRules.IsKnownWeakness(value));
        }

        [Theory]
        [InlineData("高", true)]
        [InlineData("中", true)]
        [InlineData("低", true)]
        [InlineData(" 中 ", true)]
        [InlineData("", false)]
        [InlineData("极高", false)]
        [InlineData("敏攻", false)]
        public void IsKnownTri_AcceptsWhitelist_RejectsOthers(string value, bool expected)
        {
            Assert.Equal(expected, BeastProfileRules.IsKnownTri(value));
        }

        [Theory]
        [InlineData("敏攻", "敏攻")]
        [InlineData("  敏攻  ", "敏攻")]
        [InlineData("", "")]
        [InlineData("  ", "")]
        public void Normalize_TrimsWhitespace_AndKeepsEmpty(string value, string expected)
        {
            Assert.Equal(expected, BeastProfileRules.Normalize(value));
        }

        [Fact]
        public void Normalize_NullInput_ReturnsEmptyString()
        {
            Assert.Equal("", BeastProfileRules.Normalize(null));
        }

        [Fact]
        public void RealWuhunCsv_ThirtySixBeastBossRows_UseOnlyWhitelistedValues_AndWeaponRowsAreEmpty()
        {
            string csvPath = Path.Combine(RepoRoot(), "data", "wuhun.csv");
            Assert.True(File.Exists(csvPath), "找不到 data/wuhun.csv: " + csvPath);

            var fromCsv = WuhunData.ParseCsvLines(File.ReadAllLines(csvPath));
            Assert.Equal(56, fromCsv.Count);

            var usedProfiles = new HashSet<string>();
            var usedWeakness = new HashSet<string>();
            var usedTri = new HashSet<string>();
            int beastLike = 0;

            foreach (var def in fromCsv)
            {
                if (def.Category == "weapon")
                {
                    Assert.Equal("", def.Profile);
                    Assert.Equal("", def.TriSpeed);
                    Assert.Equal("", def.TriAtkSpd);
                    Assert.Equal("", def.TriArmor);
                    Assert.Equal("", def.WeaknessProfile);
                    continue;
                }
                beastLike++;
                Assert.True(BeastProfileRules.IsKnownProfile(def.Profile), def.Id + " profile '" + def.Profile + "' 不在白名单");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriSpeed), def.Id + " tri_speed '" + def.TriSpeed + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriAtkSpd), def.Id + " tri_atkspd '" + def.TriAtkSpd + "' 非法");
                Assert.True(BeastProfileRules.IsKnownTri(def.TriArmor), def.Id + " tri_armor '" + def.TriArmor + "' 非法");
                Assert.True(BeastProfileRules.IsKnownWeakness(def.WeaknessProfile), def.Id + " weakness_profile '" + def.WeaknessProfile + "' 不在白名单");
                usedProfiles.Add(def.Profile);
                usedWeakness.Add(def.WeaknessProfile);
                usedTri.Add(def.TriSpeed);
                usedTri.Add(def.TriAtkSpd);
                usedTri.Add(def.TriArmor);
            }

            Assert.Equal(36, beastLike);
            // 白名单与真实 CSV 实际取值逐字对等（防止白名单膨胀或漏值）
            Assert.True(usedProfiles.SetEquals(BeastProfileRules.ProfileValues), "profile 白名单与 CSV 实际取值不一致");
            Assert.True(usedWeakness.SetEquals(BeastProfileRules.WeaknessValues), "weakness_profile 白名单与 CSV 实际取值不一致");
            Assert.True(usedTri.SetEquals(BeastProfileRules.TriValues), "tri_* 白名单与 CSV 实际取值不一致");
        }
    }
}
