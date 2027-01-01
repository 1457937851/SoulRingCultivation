using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C05/S8 行为测试：击杀经验公式的「Boss 专用倍率」乘区。
    ///
    /// 口径（2026-12-17 尘拍板 C05 = (a) 新增 cfg 键，监工裁定默认值 3.0，可推翻）：
    ///   · 非 Boss：不碰这个乘区 ⇒ 与旧公式**逐值相同**（回归保护）；
    ///   · Boss：再乘 bossMult（默认 3.0）；
    ///   · Boss 且恰被掷成精英：与精英倍率 2.5 相乘 ⇒ 3.0 × 2.5 = 7.5 倍（**不设上限**，精英 Boss 本就该更值钱）；
    ///   · max(1, …) 下限仍生效（bossMult = 0 / 极小值都不会吐出 0 或负数）。
    /// 纯规则在 Core（<see cref="SoulProgression.KillXp"/>）里，无需 Unity 即可离线直测。
    /// </summary>
    public sealed class BossXpMultTests
    {
        // ---------- ① 非 Boss 不乘倍率（即使 cfg 传了 3.0）且与旧公式逐值相同 ----------

        [Theory]
        [InlineData(1f, false, 1, 30f)]
        [InlineData(10f, false, 1, 30f)]
        [InlineData(10f, true, 1, 75f)]
        [InlineData(10f, false, 2, 45f)]
        [InlineData(1f, true, 2, 112.5f)]
        [InlineData(100f, false, 1, 150f)]
        [InlineData(100f, true, 2, 562.5f)]
        [InlineData(1000f, false, 1, 270f)]
        [InlineData(1000f, true, 3, 1485f)]
        [InlineData(100000f, false, 1, 510f)]
        public void KillXp_NonBoss_IgnoresBossMultiplier_AndMatchesLegacyValue(float year, bool isElite, int starLevel, float expected)
        {
            // 旧公式（无 boss 参数）与显式 isBoss:false + bossMult:3.0 必须逐值相等（精确比较，不给容差）
            float legacy = SoulProgression.KillXp(year, isElite, starLevel);
            float withBossParam = SoulProgression.KillXp(year, isElite, starLevel, 30f, 120f, 2.5f, false, 3f);
            Assert.Equal(expected, legacy, 2);
            Assert.Equal(legacy, withBossParam);
        }

        // ---------- ② Boss 乘 3.0 ----------

        [Theory]
        [InlineData(10f, 1)]      // 30 → 90
        [InlineData(100f, 1)]     // 150 → 450
        [InlineData(1000f, 1)]    // 270 → 810
        [InlineData(450000f, 1)]  // 588.39 → 1765.16（S08 极北 Boss 区间上界）
        public void KillXp_Boss_MultipliesByThree(float year, int starLevel)
        {
            float normal = SoulProgression.KillXp(year, false, starLevel, 30f, 120f, 2.5f, false, 3f);
            float boss = SoulProgression.KillXp(year, false, starLevel, 30f, 120f, 2.5f, true, 3f);
            Assert.Equal(3f * normal, boss, 3);
        }

        // ---------- ③ Boss 且精英：3.0 × 2.5 = 7.5 倍（相乘、不设上限） ----------

        [Theory]
        [InlineData(10f, 1)]
        [InlineData(100f, 1)]
        [InlineData(1000f, 2)]
        [InlineData(1000f, 3)]
        public void KillXp_BossAndElite_MultipliesBoth_SevenPointFiveTimes(float year, int starLevel)
        {
            float baseOnly = SoulProgression.KillXp(year, false, starLevel, 30f, 120f, 2.5f, false, 1f);
            float bossElite = SoulProgression.KillXp(year, true, starLevel, 30f, 120f, 2.5f, true, 3f);
            Assert.Equal(7.5f * baseOnly, bossElite, 3);
        }

        // ---------- ④ 倍率 = 1.0 时与旧公式逐值相同（Boss 侧回归保护） ----------

        [Theory]
        [InlineData(10f, false, 1)]
        [InlineData(100f, true, 2)]
        [InlineData(1000f, false, 3)]
        [InlineData(450000f, true, 1)]
        public void KillXp_BossMultiplierOne_IsBitIdenticalToLegacy(float year, bool isElite, int starLevel)
        {
            float legacy = SoulProgression.KillXp(year, isElite, starLevel);
            float bossWithOne = SoulProgression.KillXp(year, isElite, starLevel, 30f, 120f, 2.5f, true, 1f);
            Assert.Equal(legacy, bossWithOne);
        }

        // ---------- ⑤ 星级乘区与 Boss 乘区也相乘（2.2 × 3.0） ----------

        [Fact]
        public void KillXp_Boss_StacksWithStarMultiplier()
        {
            float oneStar = SoulProgression.KillXp(100f, false, 1, 30f, 120f, 2.5f, true, 3f);
            float bossNoStar = SoulProgression.KillXp(100f, false, 1, 30f, 120f, 2.5f, false, 3f);
            float threeStar = SoulProgression.KillXp(100f, false, 3, 30f, 120f, 2.5f, true, 3f);
            Assert.Equal(2.2f * oneStar, threeStar, 3);
            Assert.Equal(3f * bossNoStar, oneStar, 3);
        }

        // ---------- ⑥ max(1, …) 下限仍生效 ----------

        [Fact]
        public void KillXp_Boss_StillClampedAtLeastOne()
        {
            Assert.Equal(1f, SoulProgression.KillXp(10f, false, 1, 30f, 120f, 2.5f, true, 0f), 4);
            Assert.Equal(1f, SoulProgression.KillXp(10f, false, 1, 30f, 120f, 2.5f, true, 0.000001f), 4);
            Assert.Equal(1f, SoulProgression.KillXp(10f, false, 1, 30f, 120f, 2.5f, true, -5f), 4);
        }
    }

    /// <summary>
    /// C05/S8「世界 Boss」判据行为测试（纯规则 <see cref="SoulProgression.IsWorldBossForXp"/>）。
    ///
    /// 2026-12-17 监工裁定收紧（纯技术口径、可推翻）：判据从「<c>IsBoss()</c> 单独」收紧为
    /// 「<c>IsBoss() &amp;&amp; BossOrder() &gt; 0</c>」。原因：原版 m_boss=1 的 Character 实测有 12 个
    /// （D14 UnityPy 直读 prefab：<c>E:/tools/dd-tmp/d14-resist/raw_dump.json</c>），除 8 个进度 Boss
    /// （bossOrder 1..8）外，还含冰霜之王前两阶段 FrozenKing / FrozenKing_p2 与 Hive / TheHive
    /// （这 4 个 m_boss=1 但 bossOrder=0）；若只判 IsBoss()，冰霜之王三阶段会各结算一次 ×3 经验。
    /// 推翻方式：宿主 RewardKill 改回只传 <c>victim.IsBoss()</c>（本类断言会随之先红，提醒同步改）。
    /// </summary>
    public sealed class WorldBossXpCriterionTests
    {
        [Theory]
        [InlineData(true, 1, true)]
        [InlineData(true, 2, true)]
        [InlineData(true, 3, true)]
        [InlineData(true, 4, true)]
        [InlineData(true, 5, true)]
        [InlineData(true, 6, true)]
        [InlineData(true, 7, true)]
        [InlineData(true, 8, true)]
        [InlineData(true, 0, false)]
        [InlineData(true, -1, false)]
        [InlineData(false, 0, false)]
        [InlineData(false, 8, false)]
        public void IsWorldBossForXp_RequiresBossFlagAndPositiveOrder(bool isBoss, int bossOrder, bool expected)
        {
            Assert.Equal(expected, SoulProgression.IsWorldBossForXp(isBoss, bossOrder));
        }

        // 原版 Character prefab 实读表（m_boss / m_bossOrder；来源 D14 raw_dump.json）。
        [Theory]
        [InlineData("Eikthyr", true, 1, true)]
        [InlineData("gd_king", true, 2, true)]
        [InlineData("Bonemass", true, 3, true)]
        [InlineData("Dragon", true, 4, true)]
        [InlineData("GoblinKing", true, 5, true)]
        [InlineData("SeekerQueen", true, 6, true)]
        [InlineData("Fader", true, 7, true)]
        [InlineData("FrozenKing_p3", true, 8, true)]
        [InlineData("FrozenKing", true, 0, false)]
        [InlineData("FrozenKing_p2", true, 0, false)]
        [InlineData("Hive", true, 0, false)]
        [InlineData("TheHive", true, 0, false)]
        [InlineData("JotunWarrior", false, 0, false)]
        [InlineData("Aspect_Eikthyr", false, 0, false)]
        public void IsWorldBossForXp_MatchesVanillaPrefabFlags(string prefab, bool isBoss, int bossOrder, bool expected)
        {
            Assert.True(expected == SoulProgression.IsWorldBossForXp(isBoss, bossOrder), prefab);
        }

        [Fact]
        public void IsWorldBossForXp_FrozenKingThreePhases_OnlyPhase3IsEligible()
        {
            // 冰霜之王三阶段各是独立 Character prefab：p1=(m_boss 1, bossOrder 0)、p2=(1, 0)、p3=(1, 8)
            bool phase1 = SoulProgression.IsWorldBossForXp(true, 0);
            bool phase2 = SoulProgression.IsWorldBossForXp(true, 0);
            bool phase3 = SoulProgression.IsWorldBossForXp(true, 8);
            Assert.False(phase1);
            Assert.False(phase2);
            Assert.True(phase3);
            Assert.Equal(1, (phase1 ? 1 : 0) + (phase2 ? 1 : 0) + (phase3 ? 1 : 0));

            // 说明（纯规则层能证与证不到的边界）：
            // · 能证：三个阶段的判据里**只有 p3 放行** ⇒ 一场 Boss 战里「符合条件的击杀」最多一次；
            // · 证不到：「三个 Character 各死一次、宿主 RewardKill 对每个受害者只结算一次」属原版击杀流程事实
            //   （RewardKill 挂在单个 victim 的死亡瞬间），tests 不引用 assembly_valheim / 插件程序集，离线只能靠端内复核。
        }
    }

    /// <summary>
    /// C05/S8 宿主接线与计数锁：
    ///   · 新键必须是**全新键**（[成长]「Boss经验倍率」，BindRule = 房主规则锁、会被 Jotunn 同步给客机）；
    ///   · 默认值 3.0（监工裁定，可推翻——cfg 键玩家可自调；1 = 关闭回到旧公式）；
    ///   · 世界 Boss 判据 = 原版 <c>IsBoss()</c>（m_boss 旗标）**且** <c>BossOrder() &gt; 0</c>
    ///     （2026-12-17 监工裁定收紧、可推翻；经 Core 单源 <c>SoulProgression.IsWorldBossForXp</c>），
    ///     不另列 prefab 名单；
    ///   · 全新键**不进**默认值迁移规则表（S8 落地时 CurrentDefaultsVersion 8 / RuleCount 29 /
    ///     DistinctKeyCount 28；S17 生态批改既有键默认值后已升为 9 / 31 / 30，本键仍不在表里）。
    /// </summary>
    public sealed class BossXpMultSourceLockTests
    {
        private const string Section = "成长";
        private const string Key = "Boss经验倍率";

        [Fact]
        public void SourceLock_HostBindsBossXpMult_AsBindRuleDefaultThree()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // ① 字段声明
            Assert.Equal(1, CountOf(plugin, "public static ConfigEntry<float> CfgBossXpMult;"));
            // ② 字面量绑定（节名/键名都是中文，ConfigLocalizationRules 源码锁会核对映射表一致）
            string bind = "CfgBossXpMult = BindRule(\"" + Section + "\", \"" + Key + "\", 3f, ";
            Assert.Equal(1, CountOf(plugin, bind));
            // ③ 数值类 ⇒ 必须 BindRule（房主规则锁、Jotunn 同步给客机），不得 BindLocal
            Assert.DoesNotContain("BindLocal(\"" + Section + "\", \"" + Key + "\"", plugin);
        }

        [Fact]
        public void SourceLock_KillXpChainPassesIsBossAndReadsCfg()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // ① 宿主包装 SoulMath.KillXp 必须带 isBoss 形参（默认 false ⇒ 既有其它调用点零影响）
            string wrapper = SourceLockKit.ExtractMethodBody(plugin, "public static float KillXp(float year, bool isElite, int starLevel, bool isBoss = false)");
            Assert.Contains("DouluoPlugin.CfgBossXpMult", wrapper);
            Assert.Contains(": 3f;", wrapper);   // 未绑定时的兜底值 = 出厂默认 3.0
            Assert.Contains("SoulProgression.KillXp(year, isElite, starLevel, baseVal, perLogYear, eliteMult, isBoss, bossMult)", wrapper);

            // ② 击杀结算 RewardKill 必须把「受害者是不是世界 Boss」传进去：
            //    判据经 Core 单源 SoulProgression.IsWorldBossForXp(victim.IsBoss(), victim.BossOrder())
            //    （2026-12-17 监工裁定收紧为 m_boss 且 bossOrder > 0，可推翻）
            string reward = SourceLockKit.ExtractMethodBody(plugin, "public static void RewardKill(Character victim, HitData hit, Player killer)");
            Assert.Contains("SoulMath.KillXp(victimYear, victimElite, monsterLevel, SoulProgression.IsWorldBossForXp(victim.IsBoss(), victim.BossOrder()))", reward);
            // 收紧前的旧写法不得残留（否则冰霜之王三阶段会各吃一次 ×3）
            Assert.DoesNotContain("monsterLevel, victim.IsBoss())", reward);
            // 不另列 prefab 名单（避免与 MonsterAnchorRules / BeastFormRules 的各家名单打架）
            Assert.DoesNotContain("Eikthyr", reward);
            Assert.DoesNotContain("FrozenKing", reward);
        }

        [Fact]
        public void SourceLock_CoreWorldBossCriterion_IsBossFlagAndPositiveBossOrder()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulProgression.cs"));
            string body = SourceLockKit.ExtractMethodBody(core, "public static bool IsWorldBossForXp(bool isBoss, int bossOrder)");
            Assert.Contains("return isBoss && bossOrder > 0;", body);
        }

        [Fact]
        public void SourceLock_CoreKillXpOnlyAppliesBossMultWhenIsBoss()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "SoulProgression.cs"));
            string body = SourceLockKit.ExtractMethodBody(core, "public static float KillXp(");
            Assert.Contains("if (isBoss) xp *= bossMult;", body);
            Assert.Contains("MathF.Max(1f, xp)", body);
        }

        [Fact]
        public void Mapping_ConfigLocalization_HasBossXpMultEntry()
        {
            string mapping = SourceLockKit.StripComments(ReadSource("src", "Core", "ConfigLocalizationRules.cs"));
            Assert.Equal(1, CountOf(mapping, "new ConfigLocalizationMapping(\"Leveling\", \"XpBossMult\", \"" + Section + "\", \"" + Key + "\"),"));
        }

        [Fact]
        public void Lock_BossXpMultIsBrandNewKey_NotInMigrationTable()
        {
            // 全新键（老 cfg 里不存在）⇒ BepInEx 首绑写出厂 3，无需迁移规则。
            // 版本/条数按 2026-12-31 v13（mp-client-restrict-relax 3 个 Int 默认值）后的当前值同步（Boss经验倍率自身仍未进表）。
            Assert.Equal(13, ConfigDefaultMigrationRules.CurrentDefaultsVersion);
            Assert.Equal(49, ConfigDefaultMigrationRules.RuleCount);
            Assert.Equal(39, ConfigDefaultMigrationRules.DistinctKeyCount);
            string fullKey = Section + "." + Key;
            Assert.DoesNotContain(ConfigDefaultMigrationRules.StringRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.FloatRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.IntRules, r => r.Key == fullKey);
            Assert.DoesNotContain(ConfigDefaultMigrationRules.ShortcutRules, r => r.Key == fullKey);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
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
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
