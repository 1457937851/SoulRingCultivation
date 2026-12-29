using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S19 生态二批 ②（2026-12-17 尘拍板）：精英生命 ×1.5 / 精英伤害 ×1.3 两个独立 cfg 键——
    ///   ① Core 默认值/单源判据 EliteScale；非法配置回落 1；键=1.0 与旧行为逐点相同（回归用例）；
    ///   ② 两个全新 BindRule 键在 [怪物年份] 节、进本地化映射、不进 cfg 默认值迁移表；
    ///   ③ 消费点：GetMaxHealth 的 HpMult 链与 CombatPatches 的 DmgMult 链乘算叠加（不碰 m_level / 星级）。
    /// <para>
    /// 2026-12-20 口径更新（F-06 + F-19 尘拍板）：<see cref="MonsterScalingRules.EliteScale"/> 现在只作
    /// **保底分支**单源（DeepNorth / Ocean / 未知或 None 群系）；有下一地区的 7 个群系
    /// （Meadows..Ashlands）改经 <see cref="MonsterScalingRules.EliteScaleForBiome"/> 恒返回 1
    /// （不再额外 ×1.5 / ×1.3，精英上限年自然接近下一群系普通上限）。原「全局一律 ×1.5/×1.3」口径作历史保留；
    /// 两个消费行现把 DdMonsterInfo.BiomeKey（EnsureInfo 缓存）传进宿主单源。
    /// </para>
    /// </summary>
    public sealed class Ecology2EliteScaleLockTests
    {
        [Fact]
        public void Defaults_Are1Point5And1Point3()
        {
            Assert.Equal(1.5f, MonsterScalingRules.DefaultEliteHealthMult, 4);
            Assert.Equal(1.3f, MonsterScalingRules.DefaultEliteDamageMult, 4);
        }

        [Theory]
        [InlineData(false, 1.5f, 1.0f)]
        [InlineData(false, 1.3f, 1.0f)]
        [InlineData(true, 1.5f, 1.5f)]
        [InlineData(true, 1.3f, 1.3f)]
        [InlineData(true, 2.0f, 2.0f)]
        public void EliteScale_NonEliteIsOne_EliteUsesConfigured(bool elite, float configured, float expected)
        {
            Assert.Equal(expected, MonsterScalingRules.EliteScale(elite, configured), 4);
        }

        [Fact]
        public void EliteScale_KeyEqualsOne_MatchesLegacyBehaviorPointwise()
        {
            // 键 = 1.0 时精英与普通完全同值（与加键前的旧行为逐点相同）
            Assert.Equal(1f, MonsterScalingRules.EliteScale(true, 1f), 4);
            Assert.Equal(1f, MonsterScalingRules.EliteScale(false, 1f), 4);

            // 组合链：年份 HpMult/DmgMult × 词缀 × 精英倍率。键=1 时乘积 == 旧公式（年份 × 词缀）
            foreach (int year in new[] { 10, 100, 1200, 4000, 8000, 25000, 150000, 1500000 })
            {
                float affixHp = 1.2f;
                float affixDmg = 1.1f;
                float oldHp = MonsterScalingRules.HpMult(year) * affixHp;
                float newHp = MonsterScalingRules.HpMult(year) * affixHp * MonsterScalingRules.EliteScale(true, 1f);
                Assert.Equal(oldHp, newHp, 4);
                float oldDmg = MonsterScalingRules.DmgMult(year) * affixDmg;
                float newDmg = MonsterScalingRules.DmgMult(year) * affixDmg * MonsterScalingRules.EliteScale(true, 1f);
                Assert.Equal(oldDmg, newDmg, 4);
            }

            // 键=默认值时精英是「年份 × 词缀」再乘独立倍率（乘算叠加，不是替换）
            float yHp = MonsterScalingRules.HpMult(8000);
            Assert.Equal(yHp * 1.5f, yHp * MonsterScalingRules.EliteScale(true, MonsterScalingRules.DefaultEliteHealthMult), 4);
            float yDmg = MonsterScalingRules.DmgMult(8000);
            Assert.Equal(yDmg * 1.3f, yDmg * MonsterScalingRules.EliteScale(true, MonsterScalingRules.DefaultEliteDamageMult), 4);
            // 非精英不受新键影响
            Assert.Equal(yHp, yHp * MonsterScalingRules.EliteScale(false, 1.5f), 4);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(0f)]
        [InlineData(-1.5f)]
        public void EliteScale_InvalidConfig_FallsBackToOne_NeverShrinksOrZeroes(float bad)
        {
            Assert.Equal(1f, MonsterScalingRules.EliteScale(true, bad), 4);
            Assert.Equal(1f, MonsterScalingRules.EliteScale(false, bad), 4);
        }

        [Fact]
        public void SourceLock_HostBindsBothKeys_AsBindRule_WithCoreDefaults()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("CfgEliteHpMult = BindRule(\"怪物年份\", \"精英生命倍率\", MonsterScalingRules.DefaultEliteHealthMult,", host);
            Assert.Contains("CfgEliteDmgMult = BindRule(\"怪物年份\", \"精英伤害倍率\", MonsterScalingRules.DefaultEliteDamageMult,", host);
            Assert.DoesNotContain("BindLocal(\"怪物年份\", \"精英生命倍率\"", host);
            Assert.DoesNotContain("BindLocal(\"怪物年份\", \"精英伤害倍率\"", host);
        }

        [Fact]
        public void SourceLock_MappingsRegistered_AndNewKeysAbsentFromMigrationTable()
        {
            string mapping = SourceLockKit.StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            Assert.Equal(1, CountOf(mapping, "new ConfigLocalizationMapping(\"Years\", \"EliteHpMult\", \"怪物年份\", \"精英生命倍率\"),"));
            Assert.Equal(1, CountOf(mapping, "new ConfigLocalizationMapping(\"Years\", \"EliteDmgMult\", \"怪物年份\", \"精英伤害倍率\"),"));

            foreach (string fullKey in new[] { "怪物年份.精英生命倍率", "怪物年份.精英伤害倍率" })
            {
                Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.FloatRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.IntRules, r => r.Key == fullKey);
                Assert.DoesNotContain(ConfigDefaultMigrationRules.ShortcutRules, r => r.Key == fullKey);
            }
        }

        [Fact]
        public void SourceLock_HpChain_MultipliesEliteHpMultInsideYearGate()
        {
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("__result *= info.HpMult;", monsterYear);
            Assert.Contains("if (info.Year > 0 && info.Elite) __result *= MonsterYear.EliteHpMult(info.Elite, info.BiomeKey);", monsterYear);
            int idxYearGate = monsterYear.IndexOf("if (info.Year > 0)", monsterYear.IndexOf("__result *= info.HpMult;", StringComparison.Ordinal) - 120, StringComparison.Ordinal);
            int idxHp = monsterYear.IndexOf("__result *= info.HpMult;", StringComparison.Ordinal);
            int idxElite = monsterYear.IndexOf("__result *= MonsterYear.EliteHpMult(info.Elite, info.BiomeKey);", StringComparison.Ordinal);
            Assert.True(idxYearGate >= 0 && idxYearGate < idxHp && idxHp < idxElite, "群系精英生命倍率必须在 Year>0 门内、info.HpMult 之后乘");

            // 读取单源：配置为 null 回落 Core 默认；经 EliteScaleForBiome（有下一地区=1 / 保底分支经 EliteScale；非精英恒 1）
            Assert.Contains("DouluoPlugin.CfgEliteHpMult", monsterYear);
            Assert.Contains("MonsterScalingRules.DefaultEliteHealthMult", monsterYear);
            Assert.Contains("MonsterScalingRules.EliteScaleForBiome(elite, biomeKey, v)", monsterYear);
        }

        [Fact]
        public void SourceLock_DmgChain_MultipliesEliteDmgMultOnScaleHit()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("if (info.Year > 0 && info.Elite) ScaleHit(hit, MonsterYear.EliteDmgMult(info.Elite, info.BiomeKey));", combat);
            Assert.Contains("ScaleHit(hit, info.DmgMult * info.QualityMult);", combat);
            int idxBase = combat.IndexOf("ScaleHit(hit, info.DmgMult * info.QualityMult);", StringComparison.Ordinal);
            int idxElite = combat.IndexOf("MonsterYear.EliteDmgMult(info.Elite, info.BiomeKey)", StringComparison.Ordinal);
            Assert.True(idxBase >= 0 && idxElite > idxBase, "群系精英伤害倍率须在「年份 × 质量」之后另乘（乘算叠加）");

            string monsterYear = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("DouluoPlugin.CfgEliteDmgMult", monsterYear);
            Assert.Contains("MonsterScalingRules.DefaultEliteDamageMult", monsterYear);
        }

        [Fact]
        public void SourceLock_BiomeKeyCachedAtEnsureInfo_AndCoreSingleSource()
        {
            // 群系键在 EnsureInfo 一次性缓存进 DdMonsterInfo（零新 ZDO 键/RPC），两个消费行只读缓存
            string monsterYear = ReadSource("src", "MonsterYear.cs");
            Assert.Contains("public string BiomeKey = null;", monsterYear);
            string ensure = SourceLockKit.ExtractMethodBody(monsterYear,
                "public static DdMonsterInfo EnsureInfo(Character c)");
            Assert.Contains("Heightmap.Biome biome = Heightmap.FindBiome(c.transform.position);", ensure);
            Assert.Contains("info.BiomeKey = BiomeKey(biome);", ensure);
            Assert.Equal(3, CountOf(ensure, "zdo.Set("));

            // Core 单源：EliteScaleForBiome 有下一地区=1，保底分支回落 EliteScale（非法配置由 EliteScale 处理）
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "MonsterScalingRules.cs"));
            string scaleBody = SourceLockKit.ExtractMethodBody(core,
                "public static float EliteScaleForBiome(bool elite, string biomeKey, float configured)");
            Assert.Contains("HasNextRegion(biomeKey)", scaleBody);
            Assert.Contains("EliteScale(elite, configured)", scaleBody);
            string nextBody = SourceLockKit.ExtractMethodBody(core,
                "public static bool HasNextRegion(string biomeKey)");
            Assert.Contains("\"Meadows\", \"BlackForest\", \"Swamp\", \"Mountain\", \"Plains\", \"Mistlands\", \"Ashlands\", \"DeepNorth\"", core);
            Assert.DoesNotContain("\"Ocean\"", nextBody);
        }

        [Fact]
        public void NegativeLock_NoVanillaStarLevelTouched()
        {
            // 不碰原版星级 m_level / SetLevel / m_isEvent（避免原版 SetLevel 血量×3 与经验×5.5 爆炸）
            string monsterYear = SourceLockKit.StripComments(ReadSource("src", "MonsterYear.cs"));
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "MonsterScalingRules.cs"));
            Assert.DoesNotContain("SetLevel", monsterYear);
            Assert.DoesNotContain("m_level", monsterYear);
            Assert.DoesNotContain("m_isEvent", monsterYear);
            Assert.DoesNotContain("SetLevel", core);
            Assert.DoesNotContain("m_level", core);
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
