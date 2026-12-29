using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身 · 招池剔除判据（规格 v2.2 §2.9 ／ O-11 ／ O-12 ／ 口径卡 K10，施工单 B1）。
    ///
    /// <para>**要锁什么**：兽武魂真身左键轮播的怪物原生招池**剔 7 条、64→57**——4 嘲讽（攻击类型 `None`，
    /// 真无伤）＋2 飞行开关（邪蛛起飞/降落，`m_toggleFlying`）＋1 产卵（弹体命中生成带 `SpawnAbility`，
    /// 会真孵壁虱幼体）。**砸地 B08#1/B17 双砸地保留**（口径卡 P1＝「接」，它的生成物是 `Aoe`、无 SpawnAbility）、
    /// **B17 投掷 `trollsnow_throw` 保留**（B17 缺口补：弹体 `trollsnow_throw_projectile` 入剥离白名单，
    /// 池路径剥 m_spawnOnHit ⇒ ⑥ 豁免；B17 现映射 TrollFrost，5 读 5 留）、
    /// **灰巨人回身砸 B27#4 保留**（K14 端内实证打得到人）。</para>
    ///
    /// <para>**本文件三部分**：① 判据真值表＋穷举口径互换（O-11）；② 第一手观测 64 行 → 过滤 → 57 条 /21 只的
    /// 逐只快照（O-12）；③ 宿主源码锁（`BeastAttackPool.cs` 走 Core 单源＋接线位置）＋**变异反例**
    /// （把任一条判据改错/漏剔一条，快照锁必红——证明锁有牙）。</para>
    ///
    /// <para>**数据来源（第一手，禁凭印象改）**：64 行观测表逐行取自
    /// `.scratch/mp-a13-keys/forensics-clean-audit.tsv`（攻击类型 / 飞行旗标）＋`forensics-summon-scan.tsv`
    /// （命中时生成物类型）。规则改口径后本表要跟着改——改之前先回 TSV 核，不许凭 HUD 印象调。</para>
    /// </summary>
    public sealed class BeastAttackPoolFilterRulesTests
    {
        // 表内短名（都是 Core 枚举的成员，禁第二份数字）
        private const BeastAttackSpawnOnHitKind NoSpawn = BeastAttackSpawnOnHitKind.None;
        private const BeastAttackSpawnOnHitKind OtherSpawn = BeastAttackSpawnOnHitKind.Other;
        private const BeastAttackSpawnOnHitKind SummonSpawn = BeastAttackSpawnOnHitKind.SpawnAbility;
        private const BeastAttackProjectileRootKind RootNone = BeastAttackProjectileRootKind.None;
        private const BeastAttackProjectileRootKind RootProjectile = BeastAttackProjectileRootKind.Projectile;
        private const BeastAttackProjectileRootKind RootAoe = BeastAttackProjectileRootKind.Aoe;
        private const BeastAttackProjectileRootKind RootSpawnAbility = BeastAttackProjectileRootKind.SpawnAbility;
        private const BeastAttackProjectileRootKind RootTeleport = BeastAttackProjectileRootKind.TeleportAbility;
        private const BeastAttackProjectileRootKind RootTriggerSpawn = BeastAttackProjectileRootKind.TriggerSpawnAbility;
        private const BeastAttackSpawnedTargetKind TargetNone = BeastAttackSpawnedTargetKind.None;
        private const BeastAttackSpawnedTargetKind TargetCharacter = BeastAttackSpawnedTargetKind.Character;
        private const BeastAttackSpawnedTargetKind TargetDamageCarrier = BeastAttackSpawnedTargetKind.DamageCarrier;
        private const BeastAttackSpawnedTargetKind TargetOther = BeastAttackSpawnedTargetKind.Other;

        // ============================================================================================
        // 一、O-11 · 三类判据真值表（含优先级）
        // ============================================================================================

        [Theory]
        // —— ① 非攻击动作（None，且不是飞行开关）⇒ 剔 ——
        [InlineData(MonsterAttackKind.None, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.NonAttack)]
        // 同时带「命中生成真怪」也仍归非攻击（两条都剔，日志归因取更早的判据）
        [InlineData(MonsterAttackKind.None, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackPoolVerdict.NonAttack)]
        // —— ② 飞行开关 ⇒ 剔（不看攻击类型；B16 那两条同时是 None）——
        [InlineData(MonsterAttackKind.None, true, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.FlightToggle)]
        [InlineData(MonsterAttackKind.None, true, BeastAttackSpawnOnHitKind.Other, BeastAttackPoolVerdict.FlightToggle)]
        [InlineData(MonsterAttackKind.Horizontal, true, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.FlightToggle)]
        // —— ③ 命中生成真怪 ⇒ 剔 ——
        [InlineData(MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackPoolVerdict.SummonOnHit)]
        // ★按机制区分：命中生成物**不带** SpawnAbility（砸地 Aoe / 冰墙 Destructible）⇒ 不剔（口径卡 P1）
        [InlineData(MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.Other, BeastAttackPoolVerdict.Keep)]
        [InlineData(MonsterAttackKind.Vertical, false, BeastAttackSpawnOnHitKind.Other, BeastAttackPoolVerdict.Keep)]
        // —— 其余干净招 ⇒ 留 ——
        [InlineData(MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.Keep)]
        [InlineData(MonsterAttackKind.Vertical, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.Keep)]
        [InlineData(MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.Keep)]
        [InlineData(MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.Keep)]
        [InlineData(MonsterAttackKind.TriggerProjectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackPoolVerdict.Keep)]
        public void Classify_三类判据真值表(int attackType, bool toggleFlying,
            BeastAttackSpawnOnHitKind spawnOnHitKind, BeastAttackPoolVerdict expected)
        {
            Assert.Equal(expected, BeastAttackPoolFilterRules.Classify(attackType, toggleFlying, spawnOnHitKind));
            Assert.Equal(expected != BeastAttackPoolVerdict.Keep,
                BeastAttackPoolFilterRules.IsExcluded(attackType, toggleFlying, spawnOnHitKind));
        }

        /// <summary>
        /// **穷举口径互换**（独立判据，不复用被测函数）：攻击类型 0~5 × 飞行旗标 2 × 生成物 3 类 = 36 组，
        /// 逐组断言「留」当且仅当「不是飞行开关 ∧ 不是 None ∧ 生成物不是 SpawnAbility」。
        /// 这条用来抓「某一类判据被悄悄放宽/收紧」——单点真值表可能漏掉组合，这里一网打尽。
        /// </summary>
        [Fact]
        public void Classify_穷举36组_与独立口径逐组一致()
        {
            var kinds = new[] { BeastAttackSpawnOnHitKind.None, BeastAttackSpawnOnHitKind.Other, BeastAttackSpawnOnHitKind.SpawnAbility };
            int checkedCount = 0;
            for (int attackType = 0; attackType <= 5; attackType++)
            {
                for (int t = 0; t < 2; t++)
                {
                    bool toggle = t == 1;
                    foreach (BeastAttackSpawnOnHitKind spawn in kinds)
                    {
                        BeastAttackPoolVerdict v = BeastAttackPoolFilterRules.Classify(attackType, toggle, spawn);
                        bool expectKeep = !toggle
                            && attackType != MonsterAttackKind.None
                            && spawn != BeastAttackSpawnOnHitKind.SpawnAbility;
                        Assert.True(expectKeep == (v == BeastAttackPoolVerdict.Keep),
                            "口径不符：type=" + attackType + " toggle=" + toggle + " spawn=" + spawn + " → " + v);
                        Assert.Equal(!expectKeep, BeastAttackPoolFilterRules.IsExcluded(attackType, toggle, spawn));
                        checkedCount++;
                    }
                }
            }
            Assert.Equal(36, checkedCount);
        }

        [Theory]
        [InlineData(BeastAttackPoolVerdict.Keep, "keep")]
        [InlineData(BeastAttackPoolVerdict.FlightToggle, "flight_toggle")]
        [InlineData(BeastAttackPoolVerdict.NonAttack, "non_attack")]
        [InlineData(BeastAttackPoolVerdict.SummonOnHit, "summon_on_hit")]
        public void VerdictWire_日志回显串稳定(BeastAttackPoolVerdict verdict, string wire)
        {
            Assert.Equal(wire, BeastAttackPoolFilterRules.VerdictWire(verdict));
        }

        [Fact]
        public void VerdictWire_未知值不崩()
        {
            Assert.Equal("unknown", BeastAttackPoolFilterRules.VerdictWire((BeastAttackPoolVerdict)99));
        }

        /// <summary>
        /// **源码不变量（保「飞行开关」判据有牙）**：`NonAttack` 那行必须带 `&& !toggleFlying`。
        /// 为何：B16 起飞/降落同时是 None 与 toggleFlying；去掉这个互斥条件，飞行开关分支就落在 None 身后成死分支
        /// （删它池子不变 ⇒ 变异 A 不红）。行为上两者等价，所以这里只能钉源码——改这行前先读 Core 文件头。
        /// </summary>
        [Fact]
        public void Core源码_非攻击判据必须与飞行开关互斥()
        {
            string core = ReadSource("src", "Core", "BeastAttackPoolFilterRules.cs");
            Assert.Contains(
                "if (facts.AttackType == MonsterAttackKind.None && !facts.ToggleFlying) return BeastAttackPoolVerdict.NonAttack;",
                core, StringComparison.Ordinal);
            Assert.Contains("if (facts.ToggleFlying) return BeastAttackPoolVerdict.FlightToggle;", core, StringComparison.Ordinal);
            Assert.Contains(
                "if (facts.SpawnOnHitKind == BeastAttackSpawnOnHitKind.SpawnAbility",
                core, StringComparison.Ordinal);
            Assert.Contains(
                "&& !BossPoolStripWhitelist.Contains(facts.ProjectilePrefabName))",
                core, StringComparison.Ordinal);
            // BA1 四类新判据的落点（缺一行 ⇒ 对应类别的变异锁失牙）
            Assert.Contains("return BeastAttackPoolVerdict.HostileSpawn;", core, StringComparison.Ordinal);
            Assert.Contains("return BeastAttackPoolVerdict.ActionCarrier;", core, StringComparison.Ordinal);
            Assert.Contains(
                "&& !SpawnOnHitPersistentWhitelist.Contains(facts.SpawnOnHitDirectName)",
                core, StringComparison.Ordinal);
            Assert.Contains("return BeastAttackPoolVerdict.PersistentOnHit;", core, StringComparison.Ordinal);
            // ⑥ 剥离白名单豁免（B17 投掷补）：同一合取串在 ③ 与 ⑥ 各一处（共 2 处，缺任一处本锁红）
            Assert.Equal(2, CountOf(core, "&& !BossPoolStripWhitelist.Contains(facts.ProjectilePrefabName))"));
        }

        // ============================================================================================
        // 二、O-12 · 池 64→57 / 21 只逐只快照
        // ============================================================================================

        /// <summary>
        /// 一条招在 prefab 上的事实（宿主 `BeastAttackPool.ReadPoolFacts` 喂给 Core 判据的同形事实）。
        /// 兽波三列（攻击类型 / 飞行旗标 / 命中生成物类别）＋ BA1 扩读列（弹体根组件 / 生成物类别 /
        /// Aoe.useAttackSettings / 直接生成物 persistent 与名字 / 弹体 prefab 名 / m_spawnOnTrigger）——
        /// 后 7 项的缺省值＝「不命中新判据」（兽池 62 条里大部分如此），只有实测非空的几条显式传入。
        /// </summary>
        private sealed class Obs
        {
            public readonly string Soul;
            public readonly int Index;
            public readonly string Item;
            public readonly int AttackType;
            public readonly bool ToggleFlying;
            public readonly BeastAttackSpawnOnHitKind Spawn;
            public readonly BeastAttackProjectileRootKind Root;
            public readonly BeastAttackSpawnedTargetKind Target;
            public readonly bool AoeUse;
            public readonly bool DirectPersistent;
            public readonly string DirectName;
            public readonly string Projectile;
            public readonly bool SpawnOnTrigger;

            public Obs(string soul, int index, string item, int attackType, bool toggleFlying,
                BeastAttackSpawnOnHitKind spawn,
                BeastAttackProjectileRootKind root = RootNone,
                BeastAttackSpawnedTargetKind target = TargetNone,
                bool aoeUse = true, bool directPersistent = false, string directName = "",
                string projectile = "", bool spawnOnTrigger = false)
            {
                Soul = soul;
                Index = index;
                Item = item;
                AttackType = attackType;
                ToggleFlying = toggleFlying;
                Spawn = spawn;
                Root = root;
                Target = target;
                AoeUse = aoeUse;
                DirectPersistent = directPersistent;
                DirectName = directName;
                Projectile = projectile;
                SpawnOnTrigger = spawnOnTrigger;
            }

            public BeastAttackPoolFacts Facts()
            {
                BeastAttackPoolFacts f = BeastAttackPoolFacts.Basic(AttackType, ToggleFlying, Spawn);
                f.ProjectileRootKind = Root;
                f.SpawnedTargetKind = Target;
                f.ProjectileAoeUseAttackSettings = AoeUse;
                f.SpawnOnHitDirectPersistent = DirectPersistent;
                f.SpawnOnHitDirectName = DirectName;
                f.ProjectilePrefabName = Projectile;
                f.SpawnOnTriggerPresent = SpawnOnTrigger;
                return f;
            }

            public BeastAttackPoolVerdict Verdict()
            {
                return BeastAttackPoolFilterRules.Classify(Facts());
            }

            public string Key { get { return Soul + "/" + Item; } }
        }

        /// <summary>
        /// ★第一手观测表：**剔除前** 21 只兽 64 条怪物招的真实事实（B1 时点 62 条；B17 缺口补按 F-23 后
        /// B17=TrollFrost 实际武器池把 B17 3 行订正为 5 行：trollsnow_punch / groundslam / throw / _r 两条）。
        /// 逐行取自 `forensics-clean-audit.tsv`（soul / pool_index / item_name / m_attackType / toggleFly）
        /// 与 `forensics-summon-scan.tsv`（命中时生成物类别：SpawnAbility=产卵生成器；Other=砸地 Aoe / 冰墙
        /// Destructible；None=无）。**m_attackType 数字口径＝`MonsterAttackKind`**（0 横扫 /1 竖劈 /2 投射物 /
        /// 3 非攻击 /4 范围 /5 声明未用）。
        /// </summary>
        private static readonly Obs[] Observed64 =
        {
            new Obs("B01", 0, "Wolf_Attack1", 0, false, NoSpawn),
            new Obs("B01", 1, "Wolf_Attack2", 0, false, NoSpawn),
            new Obs("B01", 2, "Wolf_Attack3", 0, false, NoSpawn),
            new Obs("B02", 0, "bjorn_bite", 0, false, NoSpawn),
            new Obs("B02", 1, "bjorn_claws", 0, false, NoSpawn),
            new Obs("B02", 2, "bjorn_swipe_l", 0, false, NoSpawn),
            new Obs("B02", 3, "bjorn_swipe_r", 0, false, NoSpawn),
            new Obs("B02", 4, "bjorn_swipe_combo", 0, false, NoSpawn),
            new Obs("B02", 5, "bjorn_slam", 4, false, NoSpawn),
            new Obs("B03", 0, "boar_base_attack", 0, false, NoSpawn),
            new Obs("B05", 0, "hatchling_spit_cold", 2, false, NoSpawn, RootProjectile, TargetNone, true, false, "", "hatchling_cold_projectile"),
            new Obs("B06", 0, "Serpent_attack", 0, false, NoSpawn),
            new Obs("B06", 1, "Serpent_taunt", 3, false, NoSpawn),
            new Obs("B07", 0, "lox_bite", 0, false, NoSpawn),
            new Obs("B07", 1, "lox_stomp", 4, false, NoSpawn),
            new Obs("B08", 0, "troll_punch", 0, false, NoSpawn),
            new Obs("B08", 1, "troll_groundslam", 1, false, OtherSpawn),
            new Obs("B08", 2, "troll_throw", 2, false, NoSpawn, RootProjectile, TargetNone, true, false, "", "troll_throw_projectile"),
            new Obs("B10", 0, "skeleton_sword", 0, false, NoSpawn),
            new Obs("B11", 0, "stonegolem_attack1_spike", 1, false, NoSpawn),
            new Obs("B11", 1, "stonegolem_attack3_spikesweep", 0, false, NoSpawn),
            new Obs("B14", 0, "wraith_melee", 1, false, NoSpawn),
            new Obs("B15", 0, "blob_attack_aoe", 4, false, NoSpawn),
            new Obs("B16", 0, "seeker_takeoff", 3, true, NoSpawn),
            new Obs("B16", 1, "seeker_land", 3, true, OtherSpawn, RootProjectile, TargetNone, true, true, "IceBlocker", "dragon_ice_projectile"),
            new Obs("B16", 2, "seeker_pincers", 0, false, NoSpawn),
            new Obs("B16", 3, "seeker_claw_left", 0, false, NoSpawn),
            new Obs("B16", 4, "seeker_claw_right", 0, false, NoSpawn),
            new Obs("B16", 5, "seeker_groundslam", 0, false, NoSpawn),
            new Obs("B16", 6, "seeker_groundslam_flying", 0, false, NoSpawn),
            // —— B17 冰霜巨魔（F-23 后 prefab=TrollFrost，武器池 m_defaultItems 5 件；B17 缺口补订正）——
            new Obs("B17", 0, "trollsnow_punch", 0, false, NoSpawn),
            new Obs("B17", 1, "trollsnow_groundslam", 1, false, OtherSpawn),
            new Obs("B17", 2, "trollsnow_throw", 2, false, OtherSpawn, RootProjectile, TargetNone, true, true, "PineTree_Snow_log_half_frost_troll", "trollsnow_throw_projectile"),
            new Obs("B17", 3, "trollsnow_punch_r", 0, false, NoSpawn),
            new Obs("B17", 4, "trollsnow_groundslam_r", 1, false, OtherSpawn),
            new Obs("B18", 0, "Fenring_taunt", 3, false, NoSpawn),
            new Obs("B18", 1, "Fenring_attack_claw", 0, false, NoSpawn),
            new Obs("B18", 2, "Fenring_attack_jump", 0, false, NoSpawn),
            new Obs("B19", 0, "Asksvin_Bite", 0, false, NoSpawn),
            new Obs("B19", 1, "Asksvin_Headbutt", 0, false, NoSpawn),
            new Obs("B19", 2, "Asksvin_Pounce", 0, false, NoSpawn),
            new Obs("B20", 0, "gjall_attack_spit", 2, false, NoSpawn, RootProjectile, TargetNone, true, false, "", "gjall_spit_projectile"),
            new Obs("B20", 1, "gjall_attack_egg", 2, false, SummonSpawn, RootProjectile, TargetNone, true, false, "", "gjall_egg_projectile"),
            new Obs("B20", 2, "gjall_attack_shake", 4, false, NoSpawn),
            new Obs("B20", 3, "gjall_attack_taunt", 3, false, NoSpawn),
            new Obs("B23", 0, "BonemawSerpent_spit", 2, false, NoSpawn, RootProjectile, TargetNone, true, false, "", "BonemawSerpent_projectile"),
            new Obs("B23", 1, "BonemawSerpent_taunt", 3, false, NoSpawn),
            new Obs("B23", 2, "BonemawSerpent_bite", 0, false, NoSpawn),
            new Obs("B25", 0, "unbjorn_bite", 0, false, NoSpawn),
            new Obs("B25", 1, "unbjorn_claws", 0, false, NoSpawn),
            new Obs("B25", 2, "unbjorn_swipe_l", 0, false, NoSpawn),
            new Obs("B25", 3, "unbjorn_swipe_r", 0, false, NoSpawn),
            new Obs("B25", 4, "unbjorn_swipe_combo", 0, false, NoSpawn),
            new Obs("B25", 5, "unbjorn_slam", 4, false, NoSpawn),
            new Obs("B26", 0, "volture_talons", 0, false, NoSpawn),
            new Obs("B27", 0, "Barka_HeavySwing", 0, false, NoSpawn),
            new Obs("B27", 1, "Barka_SlamDrive", 1, false, NoSpawn),
            new Obs("B27", 2, "Barka_WhipFlurry", 0, false, NoSpawn),
            new Obs("B27", 3, "Barka_WhipSlam", 1, false, NoSpawn),
            new Obs("B27", 4, "Barka_Backslam", 0, false, NoSpawn),
            new Obs("B28", 0, "charred_greatsword_swing", 1, false, NoSpawn),
            new Obs("B28", 1, "charred_greatsword_thrust", 1, false, NoSpawn),
            new Obs("B28", 2, "charred_greatsword_feint", 1, false, NoSpawn),
            new Obs("B28", 3, "charred_greatsword_thrustfeint", 1, false, NoSpawn),
        };

        /// <summary>剔完的逐只条数快照（规格 §2.9 逐只剩余，合计 55）。</summary>
        private static readonly KeyValuePair<string, int>[] ExpectedKeptBySoul =
        {
            new KeyValuePair<string, int>("B01", 3),
            new KeyValuePair<string, int>("B02", 6),
            new KeyValuePair<string, int>("B03", 1),
            new KeyValuePair<string, int>("B05", 1),
            new KeyValuePair<string, int>("B06", 1),
            new KeyValuePair<string, int>("B07", 2),
            new KeyValuePair<string, int>("B08", 3),
            new KeyValuePair<string, int>("B10", 1),
            new KeyValuePair<string, int>("B11", 2),
            new KeyValuePair<string, int>("B14", 1),
            new KeyValuePair<string, int>("B15", 1),
            new KeyValuePair<string, int>("B16", 5),
            new KeyValuePair<string, int>("B17", 5),
            new KeyValuePair<string, int>("B18", 2),
            new KeyValuePair<string, int>("B19", 3),
            new KeyValuePair<string, int>("B20", 2),
            new KeyValuePair<string, int>("B23", 2),
            new KeyValuePair<string, int>("B25", 6),
            new KeyValuePair<string, int>("B26", 1),
            new KeyValuePair<string, int>("B27", 5),
            new KeyValuePair<string, int>("B28", 4),
        };

        [Fact]
        public void 观测表规模锁_剔前64条21只兽()
        {
            Assert.Equal(64, Observed64.Length);
            var souls = new HashSet<string>(StringComparer.Ordinal);
            foreach (Obs o in Observed64) souls.Add(o.Soul);
            Assert.Equal(21, souls.Count);
            Assert.DoesNotContain("B04", souls);   // B04 灵鹿读不到武器池，本来就不在表里
        }

        /// <summary>
        /// **O-12 主快照**：64 条喂进 Core 判据 ⇒ 留 57 条 / 21 只（B1 时点 62→55；B17 缺口补后 B17 3→5 共 57），
        /// 逐只条数与快照逐字一致。少剔一条（58）或多剔一条（56）都当场红。
        /// </summary>
        [Fact]
        public void 剔除后快照_21只兽57条招()
        {
            var keptBySoul = new Dictionary<string, int>(StringComparer.Ordinal);
            int kept = 0;
            foreach (Obs o in Observed64)
            {
                if (o.Verdict() == BeastAttackPoolVerdict.Keep)
                {
                    kept++;
                    int n;
                    keptBySoul.TryGetValue(o.Soul, out n);
                    keptBySoul[o.Soul] = n + 1;
                }
            }

            Assert.Equal(57, kept);
            Assert.Equal(21, keptBySoul.Count);
            Assert.Equal(ExpectedKeptBySoul.Length, keptBySoul.Count);

            var wrong = new List<string>();
            int expectedSum = 0;
            foreach (KeyValuePair<string, int> kv in ExpectedKeptBySoul)
            {
                expectedSum += kv.Value;
                int actual;
                if (!keptBySoul.TryGetValue(kv.Key, out actual) || actual != kv.Value)
                    wrong.Add(kv.Key + " 期望 " + kv.Value + " 实际 " + (keptBySoul.ContainsKey(kv.Key) ? keptBySoul[kv.Key].ToString() : "（无）"));
            }
            Assert.True(wrong.Count == 0, "逐只条数与快照不符：" + string.Join(" / ", wrong.ToArray()));
            Assert.Equal(57, expectedSum);   // 快照表自身合计也必须是 57（防两处一起写错）

            // 逐只都不得变空池（最少 1 条）
            foreach (KeyValuePair<string, int> kv in keptBySoul)
                Assert.True(kv.Value >= 1, kv.Key + " 剔完变成了空池");
        }

        /// <summary>
        /// **剔掉的 7 条必须逐条对上（兽号＋装备名＋原因）**，且三类原因条数＝4 / 2 / 1（与规格 §2.9 逐字一致）。
        /// </summary>
        [Fact]
        public void 被剔7条逐条快照_四嘲讽两飞行一产卵()
        {
            var expected = new Dictionary<string, BeastAttackPoolVerdict>(StringComparer.Ordinal)
            {
                { "B06/Serpent_taunt", BeastAttackPoolVerdict.NonAttack },
                { "B18/Fenring_taunt", BeastAttackPoolVerdict.NonAttack },
                { "B20/gjall_attack_taunt", BeastAttackPoolVerdict.NonAttack },
                { "B23/BonemawSerpent_taunt", BeastAttackPoolVerdict.NonAttack },
                { "B16/seeker_takeoff", BeastAttackPoolVerdict.FlightToggle },
                { "B16/seeker_land", BeastAttackPoolVerdict.FlightToggle },
                { "B20/gjall_attack_egg", BeastAttackPoolVerdict.SummonOnHit },
            };

            var actual = new Dictionary<string, BeastAttackPoolVerdict>(StringComparer.Ordinal);
            foreach (Obs o in Observed64)
            {
                BeastAttackPoolVerdict v = o.Verdict();
                if (v == BeastAttackPoolVerdict.Keep) continue;
                string key = o.Soul + "/" + o.Item;
                Assert.False(actual.ContainsKey(key), "同一条被重复计数：" + key);
                actual[key] = v;
            }

            Assert.Equal(7, actual.Count);
            foreach (KeyValuePair<string, BeastAttackPoolVerdict> kv in expected)
            {
                BeastAttackPoolVerdict got;
                Assert.True(actual.TryGetValue(kv.Key, out got), "该剔的没被剔：" + kv.Key);
                Assert.True(got == kv.Value, kv.Key + " 剔除原因不符：期望 " + kv.Value + " 实际 " + got);
            }
            foreach (KeyValuePair<string, BeastAttackPoolVerdict> kv in actual)
                Assert.True(expected.ContainsKey(kv.Key), "多剔了不该剔的：" + kv.Key);

            int nonAttack = 0, flight = 0, summon = 0;
            foreach (KeyValuePair<string, BeastAttackPoolVerdict> kv in actual)
            {
                if (kv.Value == BeastAttackPoolVerdict.NonAttack) nonAttack++;
                else if (kv.Value == BeastAttackPoolVerdict.FlightToggle) flight++;
                else if (kv.Value == BeastAttackPoolVerdict.SummonOnHit) summon++;
            }
            Assert.Equal(4, nonAttack);
            Assert.Equal(2, flight);
            Assert.Equal(1, summon);
        }

        /// <summary>
        /// **必须保留的几条**（口径卡 P1/K14 定下的保留项，防有人「顺手多剔」）：
        /// 巨魔砸地 B08#1/B17#1（生成物是 Aoe 无 SpawnAbility）、灰巨人回身砸 B27#4、邪蛛飞砸 #6、
        /// 霜龙唯一招 #0、壁虱后震地 #2 与喷吐 #0。
        /// </summary>
        [Fact]
        public void 必须保留的招_砸地回身砸等()
        {
            var mustKeep = new HashSet<string>(StringComparer.Ordinal)
            {
                "B08/troll_groundslam",        // 砸地（P1 接，不剔）
                "B17/trollsnow_groundslam",    // 冰霜巨魔砸地（同上；F-23 后 TrollFrost 实际招名）
                "B17/trollsnow_groundslam_r",  // 冰霜巨魔砸地右脚（同名 Aoe）
                "B17/trollsnow_throw",         // 冰霜巨魔投掷（B17 缺口补：剥 m_spawnOnHit 后 ⑥ 豁免留池）
                "B17/trollsnow_punch",         // 冰霜巨魔重拳
                "B17/trollsnow_punch_r",       // 冰霜巨魔重拳右
                "B27/Barka_Backslam",          // 灰巨人回身砸（K14 端内实证打得到人）
                "B16/seeker_groundslam_flying",// 邪蛛飞砸（干净招，非飞行开关）
                "B05/hatchling_spit_cold",     // 霜龙唯一招（拔掉就是空池）
                "B20/gjall_attack_shake",      // 壁虱后震地（多段）
                "B20/gjall_attack_spit",       // 壁虱后喷吐（多发投射物）
            };

            var kept = new HashSet<string>(StringComparer.Ordinal);
            foreach (Obs o in Observed64)
                if (o.Verdict() == BeastAttackPoolVerdict.Keep) kept.Add(o.Soul + "/" + o.Item);

            foreach (string key in mustKeep)
                Assert.True(kept.Contains(key), "该保留的招被剔了：" + key);
        }

        // ============================================================================================
        // 三、变异反例（把判据改错/漏剔一条 ⇒ 快照锁必红：证明上面的锁有牙）
        // ============================================================================================

        /// <summary>用给定判据跑全表，返回保留条数与逐只条数（供变异计数用）。</summary>
        private static int CountKept(Func<Obs, BeastAttackPoolVerdict> classify)
        {
            int kept = 0;
            foreach (Obs o in Observed64)
                if (classify(o) == BeastAttackPoolVerdict.Keep) kept++;
            return kept;
        }

        /// <summary>
        /// 变异 A（规格 O-11 点名的那个）：**去掉飞行开关判据**（只按 None/召唤判）。
        /// 期望：B16 起飞/降落两条回到池里 ⇒ 池 57→**59**（快照 `Assert.Equal(57, kept)` 当场红）。
        /// 注：这正依赖 `NonAttack` 判据里的 `&& !toggleFlying`——若把它写成无条件 None，这个变异不会变红
        ///（飞行开关判据被 None 吞成死分支）。
        /// </summary>
        [Fact]
        public void 变异A_去飞行开关判据_池回57必红()
        {
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                // 变异：删掉 if (toggleFlying) ⇒ 只剩 None / SpawnAbility 两条
                if (o.AttackType == MonsterAttackKind.None && !o.ToggleFlying) return BeastAttackPoolVerdict.NonAttack;
                if (o.Spawn == BeastAttackSpawnOnHitKind.SpawnAbility) return BeastAttackPoolVerdict.SummonOnHit;
                return BeastAttackPoolVerdict.Keep;
            };

            Assert.Equal(59, CountKept(mutant));            // 不等于快照的 57 ⇒ 快照锁必红
            Assert.NotEqual(CountKept(o => o.Verdict()), CountKept(mutant));
        }

        /// <summary>变异 B：**去掉非攻击（None）判据** ⇒ 4 条嘲讽回到池 ⇒ 池 57→**61**。</summary>
        [Fact]
        public void 变异B_去非攻击判据_池回59必红()
        {
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                if (o.ToggleFlying) return BeastAttackPoolVerdict.FlightToggle;
                if (o.Spawn == BeastAttackSpawnOnHitKind.SpawnAbility) return BeastAttackPoolVerdict.SummonOnHit;
                return BeastAttackPoolVerdict.Keep;
            };

            Assert.Equal(61, CountKept(mutant));
            Assert.NotEqual(CountKept(o => o.Verdict()), CountKept(mutant));
        }

        /// <summary>变异 C：**去掉命中生成真怪判据**（产卵留回池里）⇒ 池 57→**58**。</summary>
        [Fact]
        public void 变异C_去产卵判据_池回56必红()
        {
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                if (o.ToggleFlying) return BeastAttackPoolVerdict.FlightToggle;
                if (o.AttackType == MonsterAttackKind.None && !o.ToggleFlying) return BeastAttackPoolVerdict.NonAttack;
                return BeastAttackPoolVerdict.Keep;
            };

            Assert.Equal(58, CountKept(mutant));
            Assert.NotEqual(CountKept(o => o.Verdict()), CountKept(mutant));
        }

        /// <summary>
        /// 变异 D：**不区分生成物类别**——凡「命中时生成」都算召唤 ⇒ 被误剔的除产卵外还有 4 条
        /// （B08 砸地 1 ＋ B17 砸地 2 ＋ B17 投掷 1）⇒ 池 57→**53**。
        /// 证明「按机制区分 Aoe 与 SpawnAbility」这条口径有锁护着（去掉它快照必红）。
        /// </summary>
        [Fact]
        public void 变异D_凡命中生成都当召唤_砸地被误剔_池53必红()
        {
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                if (o.ToggleFlying) return BeastAttackPoolVerdict.FlightToggle;
                if (o.AttackType == MonsterAttackKind.None && !o.ToggleFlying) return BeastAttackPoolVerdict.NonAttack;
                if (o.Spawn != BeastAttackSpawnOnHitKind.None) return BeastAttackPoolVerdict.SummonOnHit;
                return BeastAttackPoolVerdict.Keep;
            };

            Assert.Equal(53, CountKept(mutant));
            // 多的四条：B08 砸地 1 ＋ B17 砸地 2（左右脚）＋ B17 投掷 1（弹体命中生成雪松原木，SpawnOnHitKind=Other）；
            // 池 57 − 4 ＝ 53（产卵那条原本就被剔，不另计）
            Assert.True(mutant(FindObs("B08", "troll_groundslam")) == BeastAttackPoolVerdict.SummonOnHit);
            Assert.True(mutant(FindObs("B17", "trollsnow_groundslam")) == BeastAttackPoolVerdict.SummonOnHit);
            Assert.True(mutant(FindObs("B17", "trollsnow_groundslam_r")) == BeastAttackPoolVerdict.SummonOnHit);
            Assert.True(mutant(FindObs("B17", "trollsnow_throw")) == BeastAttackPoolVerdict.SummonOnHit);
            Assert.True(FindObs("B08", "troll_groundslam").Verdict() == BeastAttackPoolVerdict.Keep);
            Assert.True(FindObs("B17", "trollsnow_groundslam").Verdict() == BeastAttackPoolVerdict.Keep);
            Assert.True(FindObs("B17", "trollsnow_throw").Verdict() == BeastAttackPoolVerdict.Keep);
        }

        /// <summary>变异 E（「少剔一条」）：真判据下强行放行产卵这一条 ⇒ 池 **58** ≠ 57。</summary>
        [Fact]
        public void 变异E_少剔一条产卵_池58必红()
        {
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                if (o.Soul == "B20" && o.Item == "gjall_attack_egg") return BeastAttackPoolVerdict.Keep;
                return o.Verdict();
            };

            Assert.Equal(58, CountKept(mutant));
            Assert.NotEqual(CountKept(o => o.Verdict()), CountKept(mutant));
        }

        private static Obs FindObs(string soul, string item)
        {
            foreach (Obs o in Observed64)
                if (o.Soul == soul && o.Item == item) return o;
            throw new InvalidOperationException("观测表里没有：" + soul + "/" + item);
        }

        // ============================================================================================
        // 四、宿主源码锁（`BeastAttackPool.cs`）：走 Core 单源 + 接线位置必须在两道守卫之后
        // ============================================================================================

        [Fact]
        public void 宿主_过滤走Core单源_且在可达性守卫之后入池之前()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            Assert.True(HostWiringInvariant(pool), "宿主接线不符：" + HostWiringProblem(pool));
        }

        /// <summary>变异 F：把宿主里的 Core 判据调用删掉 ⇒ 宿主接线锁必须判红。</summary>
        [Fact]
        public void 宿主变异F_去掉过滤调用必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "BeastAttackPoolFilterRules.Classify(";
            Assert.Contains(needle, pool, StringComparison.Ordinal);   // 自证变异前存在
            string mutated = pool.Replace(needle, "/* [变异] 去掉过滤 */ (");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（去掉 Core 过滤调用）必须被宿主接线锁判红");
        }

        /// <summary>变异 G：宿主不喂 `m_toggleFlying` 事实（喂常量 false）⇒ 接线锁必须判红。</summary>
        [Fact]
        public void 宿主变异G_不喂飞行事实必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "atk.m_toggleFlying";
            Assert.Contains(needle, pool, StringComparison.Ordinal);   // 自证变异前存在
            string mutated = pool.Replace(needle, "false");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（飞行旗标事实没喂给 Core）必须被宿主接线锁判红");
        }

        /// <summary>
        /// 宿主接线不变量（去注释后的 `BeastAttackPool.cs` 文本）：
        /// ① Core 判据单源调用恰 1 处；② 禁在宿主另写 None 判据或直判飞行旗标；
        /// ③ 位置顺序：`IsUsable` → noproj 守卫 → `Classify` → `set.Templates.Add(template)`
        ///   （剔招必须发生在入池之前——放 Add 之后就只剔了 Entries 漏了 Templates，池条数不变）；
        /// ④ 三项事实（攻击类型 / 飞行旗标 / 命中生成物类别）都喂给了 Core；生成物类别由 `ReadSpawnOnHitKind` 读。
        /// </summary>
        private static bool HostWiringInvariant(string text)
        {
            return HostWiringProblem(text).Length == 0;
        }

        private static string HostWiringProblem(string text)
        {
            string body = StripComments(text);

            if (CountOf(body, "BeastAttackPoolFilterRules.Classify(") != 1)
                return "Core 判据调用必须恰 1 处";
            if (body.Contains("MonsterAttackKind.None"))
                return "宿主不得另写 None 判据（判据单源在 Core）";
            if (body.Contains("if (atk.m_toggleFlying)") || body.Contains("atk.m_toggleFlying =="))
                return "宿主不得直判飞行旗标（只许把事实喂给 Core）";
            if (!body.Contains("(int)atk.m_attackType, atk.m_toggleFlying"))
                return "攻击类型与飞行旗标两项事实必须一起喂给 Core";
            if (!body.Contains("ReadSpawnOnHitKind(atk, data.m_shared)"))
                return "命中生成物类别必须由宿主读出后喂给 Core";
            if (!body.Contains("prefab.GetComponent<SpawnAbility>()"))
                return "SpawnAbility 的事实来源（生成物带 SpawnAbility）缺失";
            if (!body.Contains("atk.m_attackProjectile.GetComponent<Projectile>()"))
                return "弹体 prefab 的 Projectile 读取缺失（产卵那条靠它）";

            // —— BA1 扩读事实（规格 §2.2.1）：宿主只报事实，禁在宿主判类 ——
            if (!body.Contains("ReadPoolFacts(atk, data)"))
                return "宿主必须以 ReadPoolFacts 一次性读出全部事实喂 Core";
            if (!body.Contains("atk.m_spawnOnTrigger != null"))
                return "⑤ 事实（m_spawnOnTrigger 非空）缺失";
            if (!body.Contains("projectileGo.GetComponent<SpawnAbility>()"))
                return "④ 弹体根 SpawnAbility 必须用 GetComponent<T> 读根（禁 InChildren）";
            if (!body.Contains("projectileGo.GetComponent<TeleportAbility>()"))
                return "④b 弹体根 TeleportAbility 读取缺失";
            if (!body.Contains("projectileGo.GetComponent<TriggerSpawnAbility>()"))
                return "④b 弹体根 TriggerSpawnAbility 读取缺失";
            if (!body.Contains("projectileGo.GetComponent<Aoe>()"))
                return "⑦ 弹体根 Aoe 读取缺失";
            if (!body.Contains("aoe.m_useAttackSettings"))
                return "⑦ useAttackSettings 事实缺失";
            if (!body.Contains("directSpawn.GetComponent<ZNetView>()") || !body.Contains("view.m_persistent"))
                return "⑥ ZNetView.persistent 事实缺失（直接生成物）";
            if (!body.Contains("spawnAbility.m_spawnPrefab"))
                return "④a/④c SpawnAbility.m_spawnPrefab 生成物读取缺失";
            if (!body.Contains("spawned.GetComponent<Character>()"))
                return "④a 生成物是否 Character 的事实缺失";
            if (!body.Contains("BossPoolCarouselExclusions.IsExcluded(soulId, drop.gameObject.name)"))
                return "产品级剔出轮播（BossPoolCarouselExclusions）未接线";
            if (CountOf(body, "BossPoolAnimDedupeRules.IsDuplicateAnimation(") != 1)
                return "同 anim 去重（BossPoolAnimDedupeRules）必须恰 1 处接线（BA2 · T-B03）";
            if (!body.Contains("BeastAttackPoolFilterRules.ClassifyTakeoverPending(facts)"))
                return "④c/⑤/⑦ 待接管标记未接线（留池但必须可观测）";
            if (!body.Contains("BeastAttackPoolFilterRules.IsStripPending(facts)"))
                return "③ 剥离待接线标记未接线";

            int usable = body.IndexOf("MonsterAttackTemplateRules.IsUsable(in template)", StringComparison.Ordinal);
            int noproj = body.IndexOf("MonsterAttackKind.IsProjectileKind((int)atk.m_attackType) && atk.m_attackProjectile == null", StringComparison.Ordinal);
            int classify = body.IndexOf("BeastAttackPoolFilterRules.Classify(", StringComparison.Ordinal);
            int carousel = body.IndexOf("BossPoolCarouselExclusions.IsExcluded(soulId, drop.gameObject.name)", StringComparison.Ordinal);
            int dedupe = body.IndexOf("BossPoolAnimDedupeRules.IsDuplicateAnimation(", StringComparison.Ordinal);
            int addTemplate = body.IndexOf("set.Templates.Add(template);", StringComparison.Ordinal);
            int addEntry = body.IndexOf("set.Entries.Add(new BeastAttackEntry(in template, atk, data));", StringComparison.Ordinal);
            if (usable < 0) return "IsUsable 硬门缺失";
            if (noproj < 0) return "noproj 守卫缺失";
            if (addTemplate < 0 || addEntry < 0) return "入池追加缺失";
            if (!(classify > usable)) return "过滤必须在 IsUsable 之后";
            if (!(classify > noproj)) return "过滤必须在 noproj 守卫之后";
            if (!(carousel > classify)) return "产品级剔出必须在机制判据之后（不抢判据归因）";
            if (!(dedupe > carousel)) return "同 anim 去重必须在产品级剔出之后";
            if (!(addTemplate > dedupe)) return "同 anim 去重必须在 set.Templates.Add 之前";
            if (!(addTemplate > carousel)) return "产品级剔出必须在 set.Templates.Add 之前";
            if (!(addEntry > addTemplate)) return "Templates/Entries 必须成对追加且同序";
            return "";
        }

        // ============================================================================================
        // 五、BA1 · Boss 波新判据（规格 §2.2.1 ④a/④b/④c/⑤/⑥/⑦ ＋ ③ 酸液剥离豁免 ＋ ⑥ 冰球豁免）
        // ============================================================================================

        private static BeastAttackPoolFacts MakeFacts(int attackType = MonsterAttackKind.Projectile,
            bool toggleFlying = false, BeastAttackSpawnOnHitKind spawn = NoSpawn,
            BeastAttackProjectileRootKind root = RootNone, BeastAttackSpawnedTargetKind target = TargetNone,
            bool aoeUse = true, bool directPersistent = false, string directName = "",
            string projectile = "", bool spawnOnTrigger = false)
        {
            BeastAttackPoolFacts f = BeastAttackPoolFacts.Basic(attackType, toggleFlying, spawn);
            f.ProjectileRootKind = root;
            f.SpawnedTargetKind = target;
            f.ProjectileAoeUseAttackSettings = aoeUse;
            f.SpawnOnHitDirectPersistent = directPersistent;
            f.SpawnOnHitDirectName = directName;
            f.ProjectilePrefabName = projectile;
            f.SpawnOnTriggerPresent = spawnOnTrigger;
            return f;
        }

        [Fact]
        public void Classify_新判据_4a刷敌对怪与4b动作载体_剔()
        {
            // ④a：弹体根 SpawnAbility ∧ 生成物含 Character ⇒ 剔
            var hostileA = MakeFacts(root: RootSpawnAbility, target: TargetCharacter);
            Assert.Equal(BeastAttackPoolVerdict.HostileSpawn, BeastAttackPoolFilterRules.Classify(hostileA));
            Assert.True(BeastAttackPoolFilterRules.IsExcluded(hostileA));
            Assert.Equal(BeastAttackTakeoverPending.None, BeastAttackPoolFilterRules.ClassifyTakeoverPending(hostileA));

            // ④b：弹体根 TeleportAbility / TriggerSpawnAbility ⇒ 剔（动作载体）
            var teleport = MakeFacts(root: RootTeleport);
            Assert.Equal(BeastAttackPoolVerdict.ActionCarrier, BeastAttackPoolFilterRules.Classify(teleport));
            Assert.True(BeastAttackPoolFilterRules.IsExcluded(teleport));
            var triggerSpawn = MakeFacts(root: RootTriggerSpawn);
            Assert.Equal(BeastAttackPoolVerdict.ActionCarrier, BeastAttackPoolFilterRules.Classify(triggerSpawn));
            Assert.True(BeastAttackPoolFilterRules.IsExcluded(triggerSpawn));
        }

        [Fact]
        public void Classify_新判据_4c57_皆留池并标待接管_禁一刀切剔()
        {
            // ④c：弹体根 SpawnAbility ∧ 生成物是伤害载体（Projectile / Aoe / 未知）⇒ Keep + Pending
            foreach (BeastAttackSpawnedTargetKind t in new[] { TargetDamageCarrier, TargetOther })
            {
                var carrier = MakeFacts(root: RootSpawnAbility, target: t);
                Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(carrier));
                Assert.False(BeastAttackPoolFilterRules.IsExcluded(carrier));
                Assert.Equal(BeastAttackTakeoverPending.SpawnedDamageCarrier,
                    BeastAttackPoolFilterRules.ClassifyTakeoverPending(carrier));
            }

            // ⑤：m_spawnOnTrigger 非空 ⇒ Keep + Pending
            var trigger = MakeFacts(attackType: MonsterAttackKind.Area, spawnOnTrigger: true);
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(trigger));
            Assert.Equal(BeastAttackTakeoverPending.SpawnOnTrigger,
                BeastAttackPoolFilterRules.ClassifyTakeoverPending(trigger));

            // ⑦：弹体根 Aoe ∧ m_useAttackSettings==0 ⇒ Keep + Pending；=1 ⇒ Keep 无 Pending（bonemass_aoe 反例）
            var fixedAoe = MakeFacts(root: RootAoe, aoeUse: false);
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(fixedAoe));
            Assert.Equal(BeastAttackTakeoverPending.PrototypeAoeFixedDamage,
                BeastAttackPoolFilterRules.ClassifyTakeoverPending(fixedAoe));
            var weaponAoe = MakeFacts(root: RootAoe, aoeUse: true);
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(weaponAoe));
            Assert.Equal(BeastAttackTakeoverPending.None,
                BeastAttackPoolFilterRules.ClassifyTakeoverPending(weaponAoe));
        }

        [Fact]
        public void Classify_新判据_6持久直接生成物_剔_但IceBlocker豁免()
        {
            // 直接靶持久（非豁免名）⇒ PersistentOnHit
            var persistent = MakeFacts(spawn: OtherSpawn, directPersistent: true, directName: "PersistentCrate");
            Assert.Equal(BeastAttackPoolVerdict.PersistentOnHit, BeastAttackPoolFilterRules.Classify(persistent));
            Assert.True(BeastAttackPoolFilterRules.IsExcluded(persistent));

            // K-B5 豁免：IceBlocker（含 (Clone) 后缀容忍）⇒ Keep 无 Pending
            var ice = MakeFacts(spawn: OtherSpawn, directPersistent: true, directName: "IceBlocker");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(ice));
            Assert.Equal(BeastAttackTakeoverPending.None, BeastAttackPoolFilterRules.ClassifyTakeoverPending(ice));
            var iceClone = MakeFacts(spawn: OtherSpawn, directPersistent: true, directName: "IceBlocker(Clone)");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(iceClone));

            // 非持久直接靶（砸地 Aoe persistent=false）⇒ Keep
            var nonPersistent = MakeFacts(spawn: OtherSpawn, directPersistent: false, directName: "troll_groundslam_aoe");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(nonPersistent));

            // ★B17 投掷（B17 缺口补）：直接靶持久（雪松原木）+ 弹体 ∈ 剥离白名单 ⇒ ⑥ 豁免 Keep；
            //   弹体不在白名单（哪怕同一持久靶）仍按 ⑥ 剔（豁免按「弹体名」，不是按生成物名）
            var trollThrow = MakeFacts(attackType: MonsterAttackKind.Projectile, spawn: OtherSpawn,
                root: RootProjectile, directPersistent: true,
                directName: "PineTree_Snow_log_half_frost_troll", projectile: "trollsnow_throw_projectile");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(trollThrow));
            Assert.Equal(BeastAttackTakeoverPending.None, BeastAttackPoolFilterRules.ClassifyTakeoverPending(trollThrow));
            var otherProjectile = MakeFacts(attackType: MonsterAttackKind.Projectile, spawn: OtherSpawn,
                root: RootProjectile, directPersistent: true,
                directName: "PineTree_Snow_log_half_frost_troll", projectile: "troll_throw_projectile");
            Assert.Equal(BeastAttackPoolVerdict.PersistentOnHit, BeastAttackPoolFilterRules.Classify(otherProjectile));
        }

        [Fact]
        public void Classify_3酸液剥离白名单豁免_其余弹体仍按3剔_兽产卵不豁免()
        {
            // 白名单弹体 SeekerQueen_projectile_spit：③ 豁免留池，IsStripPending=true（剥离待接线，BA4）
            var spit = MakeFacts(spawn: SummonSpawn, projectile: "SeekerQueen_projectile_spit");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(spit));
            Assert.True(BeastAttackPoolFilterRules.IsStripPending(spit));

            // SeekerQueen_projectile_spit(Clone) 同豁免
            var spitClone = MakeFacts(spawn: SummonSpawn, projectile: "SeekerQueen_projectile_spit(Clone)");
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(spitClone));

            // 其它弹体仍按 ③ 剔（S03#2 投掷 / S07 咆哮 / 兽池 B20#1 产卵都不豁免）
            var bonemass = MakeFacts(spawn: SummonSpawn, projectile: "bonemass_throw_projectile");
            Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, BeastAttackPoolFilterRules.Classify(bonemass));
            Assert.False(BeastAttackPoolFilterRules.IsStripPending(bonemass));
            var egg = MakeFacts(spawn: SummonSpawn, projectile: "gjall_egg_projectile");
            Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, BeastAttackPoolFilterRules.Classify(egg));
            Assert.False(BeastAttackPoolFilterRules.IsStripPending(egg));
        }

        [Fact]
        public void Classify_新判据优先级_1飞行与2非攻击先判_新类不得推翻旧类()
        {
            var flightHostile = MakeFacts(attackType: MonsterAttackKind.None, toggleFlying: true,
                root: RootSpawnAbility, target: TargetCharacter);
            Assert.Equal(BeastAttackPoolVerdict.FlightToggle, BeastAttackPoolFilterRules.Classify(flightHostile));

            var noneHostile = MakeFacts(attackType: MonsterAttackKind.None,
                root: RootSpawnAbility, target: TargetCharacter);
            Assert.Equal(BeastAttackPoolVerdict.NonAttack, BeastAttackPoolFilterRules.Classify(noneHostile));

            var flightSummon = MakeFacts(toggleFlying: true, spawn: SummonSpawn, projectile: "bonemass_throw_projectile");
            Assert.Equal(BeastAttackPoolVerdict.FlightToggle, BeastAttackPoolFilterRules.Classify(flightSummon));

            // 被剔的招 ClassifyTakeoverPending 必为 None（不接管被剔招）
            Assert.Equal(BeastAttackTakeoverPending.None, BeastAttackPoolFilterRules.ClassifyTakeoverPending(flightSummon));
        }

        [Theory]
        [InlineData(BeastAttackPoolVerdict.HostileSpawn, "hostile_spawn")]
        [InlineData(BeastAttackPoolVerdict.ActionCarrier, "action_carrier")]
        [InlineData(BeastAttackPoolVerdict.PersistentOnHit, "persistent_on_hit")]
        public void VerdictWire_BA1新枚举串稳定(BeastAttackPoolVerdict verdict, string wire)
        {
            Assert.Equal(wire, BeastAttackPoolFilterRules.VerdictWire(verdict));
        }

        [Theory]
        [InlineData(BeastAttackTakeoverPending.None, "none")]
        [InlineData(BeastAttackTakeoverPending.SpawnedDamageCarrier, "spawned_damage_carrier")]
        [InlineData(BeastAttackTakeoverPending.SpawnOnTrigger, "spawn_on_trigger")]
        [InlineData(BeastAttackTakeoverPending.PrototypeAoeFixedDamage, "prototype_aoe_fixed_damage")]
        public void PendingWire_串稳定(BeastAttackTakeoverPending pending, string wire)
        {
            Assert.Equal(wire, BeastAttackPoolFilterRules.PendingWire(pending));
        }

        // —— 三张 Core 表快照（禁散写字面量）——

        [Fact]
        public void BossPoolCarouselExclusions_表快照_仅S07原生陨石两条()
        {
            Assert.Equal(2, BossPoolCarouselExclusions.Count);
            var entries = BossPoolCarouselExclusions.Entries;
            Assert.Equal("S07/Fader_Meteors", entries[0].Soul + "/" + entries[0].WeaponName);
            Assert.Equal("S07/Fader_Meteors_Intense", entries[1].Soul + "/" + entries[1].WeaponName);
            foreach (var e in entries)
            {
                Assert.False(string.IsNullOrEmpty(e.Reason));
                Assert.True(BossPoolCarouselExclusions.IsExcluded(e.Soul, e.WeaponName));
                Assert.True(BossPoolCarouselExclusions.IsExcluded(e.Soul, e.WeaponName + "(Clone)"));
            }
            // 其余条目不得在表里（它们已被 ② / ③ / ④a / ④b 机制剔，重复登记会让对应变异失牙）
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S07", "Fader_Roar"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S07", "Fader_Roar_Intense"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S03", "bonemass_attack_throw"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S06", "SeekerQueen_Teleport"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S06", "SeekerQueen_Call"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S02", "gd_king_rootspawn"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S08", "FrozenKing_tendrilspawn"));
            Assert.False(BossPoolCarouselExclusions.IsExcluded("S07", null));
            Assert.False(BossPoolCarouselExclusions.IsExcluded(null, "Fader_Meteors"));
            // 兽池任何一条都不命中本表
            foreach (Obs o in Observed64)
                Assert.False(BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Item));
        }

        [Fact]
        public void BossPoolStripWhitelist_表快照_酸液弹与B17投掷弹两条()
        {
            Assert.Equal(2, BossPoolStripWhitelist.Count);
            Assert.Equal("SeekerQueen_projectile_spit", BossPoolStripWhitelist.Names[0]);
            Assert.Equal("trollsnow_throw_projectile", BossPoolStripWhitelist.Names[1]);
            Assert.True(BossPoolStripWhitelist.Contains("SeekerQueen_projectile_spit"));
            Assert.True(BossPoolStripWhitelist.Contains("SeekerQueen_projectile_spit(Clone)"));
            Assert.True(BossPoolStripWhitelist.Contains("trollsnow_throw_projectile"));
            Assert.True(BossPoolStripWhitelist.Contains("trollsnow_throw_projectile(Clone)"));
            Assert.False(BossPoolStripWhitelist.Contains("PineTree_Snow_log_half_frost_troll"));
            Assert.False(BossPoolStripWhitelist.Contains("bonemass_throw_projectile"));
            Assert.False(BossPoolStripWhitelist.Contains("gjall_egg_projectile"));
            Assert.False(BossPoolStripWhitelist.Contains(null));
        }

        [Fact]
        public void SpawnOnHitPersistentWhitelist_表快照_仅IceBlocker()
        {
            Assert.Equal(1, SpawnOnHitPersistentWhitelist.Count);
            Assert.Equal("IceBlocker", SpawnOnHitPersistentWhitelist.Names[0]);
            Assert.True(SpawnOnHitPersistentWhitelist.Contains("IceBlocker"));
            Assert.True(SpawnOnHitPersistentWhitelist.Contains("IceBlocker(Clone)"));
            Assert.False(SpawnOnHitPersistentWhitelist.Contains("PersistentCrate"));
            Assert.False(SpawnOnHitPersistentWhitelist.Contains(null));
        }

        // ============================================================================================
        // 六、BA1 · Boss 47 条第一手观测表（`forensics-boss-clean-audit.tsv` 47×35）＋逐只快照
        // ============================================================================================

        /// <summary>
        /// 一条 Boss 招的事实（`forensics-boss-clean-audit.tsv` 47 行逐行照抄；字段口径＝宿主 `ReadPoolFacts`
        /// 会读出的事实：攻击类型 / 飞行 / 命中生成类别 / 弹体根组件 / 生成物类别 / Aoe.useAttackSettings /
        /// 直接生成物 persistent+名 / 弹体 prefab 名 / m_spawnOnTrigger）。
        /// **第一手，禁凭印象改**：改判据前先回 TSV 核。
        /// </summary>
        private sealed class BossObs
        {
            public readonly string Soul;
            public readonly int Index;
            public readonly string Weapon;
            public readonly string AnimTrigger;
            public readonly BeastAttackPoolFacts Facts;

            public BossObs(string soul, int index, string weapon, string animTrigger,
                int attackType, bool toggleFlying, BeastAttackSpawnOnHitKind spawnOnHitKind,
                BeastAttackProjectileRootKind rootKind, BeastAttackSpawnedTargetKind spawnedTarget,
                bool aoeUseAttackSettings, bool directPersistent, string directName,
                string projectilePrefab, bool spawnOnTrigger)
            {
                Soul = soul;
                Index = index;
                Weapon = weapon;
                AnimTrigger = animTrigger;
                BeastAttackPoolFacts f = BeastAttackPoolFacts.Basic(attackType, toggleFlying, spawnOnHitKind);
                f.ProjectileRootKind = rootKind;
                f.SpawnedTargetKind = spawnedTarget;
                f.ProjectileAoeUseAttackSettings = aoeUseAttackSettings;
                f.SpawnOnHitDirectPersistent = directPersistent;
                f.SpawnOnHitDirectName = directName;
                f.ProjectilePrefabName = projectilePrefab;
                f.SpawnOnTriggerPresent = spawnOnTrigger;
                Facts = f;
            }

            public BeastAttackPoolVerdict Verdict() { return BeastAttackPoolFilterRules.Classify(Facts); }
            public BeastAttackTakeoverPending Pending() { return BeastAttackPoolFilterRules.ClassifyTakeoverPending(Facts); }
            public string Key { get { return Soul + "/" + Weapon; } }
        }

        private static readonly BossObs[] Observed47 =
        {
            new BossObs("S01", 0, "Eikthyr_antler", "attack1", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S01", 1, "Eikthyr_charge", "attack2", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S01", 2, "Eikthyr_stomp", "attack_stomp", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S02", 0, "gd_king_rootspawn", "spawn", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.Character, true, false, "", "spawn_roots", false),
            new BossObs("S02", 1, "gd_king_scream", "scream", MonsterAttackKind.None, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S02", 2, "gd_king_shoot", "shoot", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "gdking_root_projectile", false),
            new BossObs("S02", 3, "gd_king_stomp", "stomp", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S03", 0, "bonemass_attack_aoe", "aoe", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.Aoe, BeastAttackSpawnedTargetKind.None, true, false, "", "bonemass_aoe", false),
            new BossObs("S03", 1, "bonemass_attack_punch", "punch", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S03", 2, "bonemass_attack_throw", "spawn", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "bonemass_throw_projectile", false),
            new BossObs("S04", 0, "dragon_taunt", "attack_taunt", MonsterAttackKind.None, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S04", 1, "dragon_bite", "attack_bite", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S04", 2, "dragon_claw_left", "attack_claw_left", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S04", 3, "dragon_claw_right", "attack_claw_right", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S04", 4, "dragon_spit_shotgun", "attack_iceball", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.Other, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, true, "IceBlocker", "dragon_ice_projectile", false),
            new BossObs("S04", 5, "dragon_coldbreath", "attack_breath", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S05", 0, "GoblinKing_Beam", "beam", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "projectile_beam", false),
            new BossObs("S05", 1, "GoblinKing_Meteors", "cast1", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "spawn_meteors", false),
            new BossObs("S05", 2, "GoblinKing_Nova", "nova", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", true),
            new BossObs("S05", 3, "GoblinKing_Taunt", "taunt", MonsterAttackKind.None, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S06", 0, "SeekerQueen_Teleport", "attack_teleport", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.TeleportAbility, BeastAttackSpawnedTargetKind.None, true, false, "", "SeekerQueen_projectile_teleport", false),
            new BossObs("S06", 1, "SeekerQueen_Rush", "attack_rush", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S06", 2, "SeekerQueen_Bite", "attack_bite", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S06", 3, "SeekerQueen_Call", "attack_call", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.TriggerSpawnAbility, BeastAttackSpawnedTargetKind.None, true, false, "", "SeekerQueen_triggerspawn_ability", false),
            new BossObs("S06", 4, "SeekerQueen_Spit", "attack_spit", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "SeekerQueen_projectile_spit", false),
            new BossObs("S06", 5, "SeekerQueen_Slap", "attack_slash", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S06", 6, "SeekerQueen_PierceAOE", "attack_pierce", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S07", 0, "Fader_Fissure", "attack_Fissure", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "Fader_Fissure_Spawn", false),
            new BossObs("S07", 1, "Fader_Bite", "attack_bite", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S07", 2, "Fader_Claw_Left", "attack_ClawL", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S07", 3, "Fader_Claw_Right", "attack_ClawR", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S07", 4, "Fader_Spin", "attack_Spin", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S07", 5, "Fader_Flamebreath", "attack_flamebreath", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.Aoe, BeastAttackSpawnedTargetKind.None, false, false, "", "Fader_Flamebreath_AOE", false),
            new BossObs("S07", 6, "Fader_Meteors", "taunt", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "spawn_fader_meteors", false),
            new BossObs("S07", 7, "Fader_Roar", "attack_roar", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "Fader_Roar_Projectile", false),
            new BossObs("S07", 8, "Fader_WallOfFire", "attack_WallOfFire", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "Fader_WallOfFire_Spawn", false),
            new BossObs("S07", 9, "Fader_Meteors_Intense", "taunt", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "spawn_fader_meteors", false),
            new BossObs("S07", 10, "Fader_Fissure_Intense", "attack_Fissure", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "Fader_Fissure_Spawn", false),
            new BossObs("S07", 11, "Fader_Roar_Intense", "attack_roar", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility, BeastAttackProjectileRootKind.Projectile, BeastAttackSpawnedTargetKind.None, true, false, "", "Fader_Roar_Projectile", false),
            new BossObs("S08", 0, "FrozenKing_P3_ChainSlam_L_double", "attack_chain_slamL_double", MonsterAttackKind.Vertical, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S08", 1, "FrozenKing_P3_ChainSlam_R_double", "attack_chain_slamR_double", MonsterAttackKind.Vertical, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S08", 2, "FrozenKing_Punch_AOE", "attack_punch_aoe", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S08", 3, "FrozenKing_ChainFlurry", "attack_chain_flurry", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S08", 4, "FrozenKing_DoubleSweep", "attack_double_sweep", MonsterAttackKind.Horizontal, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
            new BossObs("S08", 5, "FrozenKing_SpikeRain", "attack_spike_rain", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.DamageCarrier, true, false, "", "spawn_frozenking_spikerain", false),
            new BossObs("S08", 6, "FrozenKing_tendrilspawn", "spawn", MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.SpawnAbility, BeastAttackSpawnedTargetKind.Character, true, false, "", "spawn_tendril", false),
            new BossObs("S08", 7, "FrozenKing_P3_ChainWhirl", "attack_chain_whirl", MonsterAttackKind.Area, false, BeastAttackSpawnOnHitKind.None, BeastAttackProjectileRootKind.None, BeastAttackSpawnedTargetKind.None, true, false, "", "", false),
        };

        private static readonly string[] BossSoulOrder = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };

        private static bool DefaultBossExcluded(BossObs o)
        {
            return BeastAttackPoolFilterRules.Classify(o.Facts) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon);
        }

        /// <summary>
        /// 按给定剔除函数跑 47 条 Boss 表，返回留池清单。<paramref name="applyDedup"/>=true 时走**生产单源**
        /// `BossPoolAnimDedupeRules.IsDuplicateAnimation`（BA2 · T-B03：同 anim 保首条＝普通版）；
        /// =false 时只跑 BA1 判据/产品表（锁 BA1 判据真值 35，不含 BA2 去重）。
        /// </summary>
        private static List<BossObs> BossCarouselKept(Func<BossObs, bool> isExcluded, bool applyDedup)
        {
            var kept = new List<BossObs>();
            // 每魂各自的已接受清单（与宿主 `set.Templates` 同为单魂池 ⇒ 跨魂同 anim 不算重复）
            var acceptedBySoul = new Dictionary<string, List<MonsterAttackTemplate>>(StringComparer.Ordinal);
            foreach (BossObs o in Observed47)
            {
                if (isExcluded(o)) continue;
                List<MonsterAttackTemplate> accepted;
                if (!acceptedBySoul.TryGetValue(o.Soul, out accepted))
                {
                    accepted = new List<MonsterAttackTemplate>();
                    acceptedBySoul[o.Soul] = accepted;
                }
                if (applyDedup && BossPoolAnimDedupeRules.IsDuplicateAnimation(o.Soul, o.AnimTrigger, accepted))
                    continue;
                accepted.Add(new MonsterAttackTemplate(o.Weapon, kept.Count, o.AnimTrigger,
                    0f, 0f, 0f, 0f, false, MonsterAttackKind.Horizontal));
                kept.Add(o);
            }
            return kept;
        }

        private static string PerSoulWire(List<BossObs> kept)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (BossObs o in kept)
            {
                int n;
                counts.TryGetValue(o.Soul, out n);
                counts[o.Soul] = n + 1;
            }
            var sb = new System.Text.StringBuilder();
            foreach (string soul in BossSoulOrder)
            {
                int n;
                counts.TryGetValue(soul, out n);
                if (sb.Length > 0) sb.Append('/');
                sb.Append(n);
            }
            return sb.ToString();
        }

        private static HashSet<string> KeysOf(IEnumerable<BossObs> seq)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (BossObs o in seq) set.Add(o.Key);
            return set;
        }

        private static void AssertSetEqual(IEnumerable<string> expected, IEnumerable<string> actual, string label)
        {
            var e = new HashSet<string>(expected, StringComparer.Ordinal);
            var a = new HashSet<string>(actual, StringComparer.Ordinal);
            Assert.True(e.SetEquals(a), label + " 不符：期望 [" + string.Join(",", e) + "] 实际 [" + string.Join(",", a) + "]");
        }

        [Fact]
        public void Boss观测表规模锁_47条8只Boss()
        {
            Assert.Equal(47, Observed47.Length);
            var souls = new HashSet<string>(StringComparer.Ordinal);
            var rawCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (BossObs o in Observed47)
            {
                souls.Add(o.Soul);
                int n;
                rawCounts.TryGetValue(o.Soul, out n);
                rawCounts[o.Soul] = n + 1;
            }
            Assert.Equal(8, souls.Count);
            Assert.Equal("3/4/3/6/4/7/12/8", string.Join("/", new[]
            {
                rawCounts["S01"].ToString(), rawCounts["S02"].ToString(), rawCounts["S03"].ToString(),
                rawCounts["S04"].ToString(), rawCounts["S05"].ToString(), rawCounts["S06"].ToString(),
                rawCounts["S07"].ToString(), rawCounts["S08"].ToString(),
            }));
        }

        [Fact]
        public void Boss池快照_BA1判据后_剔12留35()
        {
            List<BossObs> kept = BossCarouselKept(DefaultBossExcluded, false);
            Assert.Equal(35, kept.Count);
            Assert.Equal("3/2/2/5/3/5/8/7", PerSoulWire(kept));

            var byVerdict = new Dictionary<BeastAttackPoolVerdict, HashSet<string>>();
            foreach (BeastAttackPoolVerdict v in new[]
                     {
                         BeastAttackPoolVerdict.FlightToggle, BeastAttackPoolVerdict.NonAttack,
                         BeastAttackPoolVerdict.SummonOnHit, BeastAttackPoolVerdict.HostileSpawn,
                         BeastAttackPoolVerdict.ActionCarrier, BeastAttackPoolVerdict.PersistentOnHit,
                     })
                byVerdict[v] = new HashSet<string>(StringComparer.Ordinal);
            var carousel = new HashSet<string>(StringComparer.Ordinal);
            foreach (BossObs o in Observed47)
            {
                BeastAttackPoolVerdict v = o.Verdict();
                if (v != BeastAttackPoolVerdict.Keep) byVerdict[v].Add(o.Key);
                else if (BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon)) carousel.Add(o.Key);
            }

            // 剔除逐类快照（12 条 = ③3 + ②3 + ④a2 + ④b2 + 产品2）
            AssertSetEqual(new[]
            {
                "S02/gd_king_scream", "S04/dragon_taunt", "S05/GoblinKing_Taunt",
            }, byVerdict[BeastAttackPoolVerdict.NonAttack], "NonAttack");
            AssertSetEqual(new[]
            {
                "S03/bonemass_attack_throw", "S07/Fader_Roar", "S07/Fader_Roar_Intense",
            }, byVerdict[BeastAttackPoolVerdict.SummonOnHit], "SummonOnHit");
            AssertSetEqual(new[]
            {
                "S02/gd_king_rootspawn", "S08/FrozenKing_tendrilspawn",
            }, byVerdict[BeastAttackPoolVerdict.HostileSpawn], "HostileSpawn");
            AssertSetEqual(new[]
            {
                "S06/SeekerQueen_Teleport", "S06/SeekerQueen_Call",
            }, byVerdict[BeastAttackPoolVerdict.ActionCarrier], "ActionCarrier");
            AssertSetEqual(new[]
            {
                "S07/Fader_Meteors", "S07/Fader_Meteors_Intense",
            }, carousel, "产品剔出");
            Assert.Empty(byVerdict[BeastAttackPoolVerdict.FlightToggle]);
            Assert.Empty(byVerdict[BeastAttackPoolVerdict.PersistentOnHit]);

            int excluded = 0;
            foreach (BossObs o in Observed47) if (DefaultBossExcluded(o)) excluded++;
            Assert.Equal(12, excluded);
            Assert.Equal(47 - 12, kept.Count);
        }

        [Fact]
        public void Boss池快照_轮播终态_剔13留34_逐只3_2_2_5_3_5_7_7()
        {
            List<BossObs> kept = BossCarouselKept(DefaultBossExcluded, true);
            Assert.Equal(34, kept.Count);
            Assert.Equal("3/2/2/5/3/5/7/7", PerSoulWire(kept));

            // 13 = ②3 + ③3 + ④a2 + ④b2 + 产品2 + BA2 同 anim 去重 1
            List<BossObs> noDedup = BossCarouselKept(DefaultBossExcluded, false);
            Assert.Equal(35, noDedup.Count);
            var dropped = new HashSet<string>(KeysOf(noDedup), StringComparer.Ordinal);
            foreach (BossObs o in kept) dropped.Remove(o.Key);
            AssertSetEqual(new[] { "S07/Fader_Fissure_Intense" }, dropped, "去重剔除条目");

            // 被去重那条与保留那条同 anim（attack_Fissure），保普通版（#0） / 剔 Intense（#10）
            BossObs intense = null, normal = null;
            foreach (BossObs o in Observed47)
            {
                if (o.Key == "S07/Fader_Fissure_Intense") intense = o;
                if (o.Key == "S07/Fader_Fissure") normal = o;
            }
            Assert.NotNull(intense);
            Assert.NotNull(normal);
            Assert.Equal(normal.AnimTrigger, intense.AnimTrigger);
            Assert.Contains(kept, o => o.Key == "S07/Fader_Fissure");

            // 无空池
            foreach (string soul in BossSoulOrder)
                Assert.True(kept.Exists(o => o.Soul == soul), soul + " 剔完变成了空池");
        }

        [Fact]
        public void Boss接管名单_固定伤害载体9条_4c7_51_71_池内6条()
        {
            var byPending = new Dictionary<BeastAttackTakeoverPending, HashSet<string>>();
            foreach (BossObs o in Observed47)
            {
                BeastAttackTakeoverPending p = o.Pending();
                if (p == BeastAttackTakeoverPending.None) continue;
                // 待接管必须都是 Keep（禁一刀切剔）
                Assert.Equal(BeastAttackPoolVerdict.Keep, o.Verdict());
                HashSet<string> set;
                if (!byPending.TryGetValue(p, out set)) { set = new HashSet<string>(StringComparer.Ordinal); byPending[p] = set; }
                set.Add(o.Key);
            }

            AssertSetEqual(new[]
            {
                "S05/GoblinKing_Meteors", "S07/Fader_Fissure", "S07/Fader_Meteors",
                "S07/Fader_WallOfFire", "S07/Fader_Meteors_Intense", "S07/Fader_Fissure_Intense",
                "S08/FrozenKing_SpikeRain",
            }, byPending[BeastAttackTakeoverPending.SpawnedDamageCarrier], "④c");
            AssertSetEqual(new[] { "S05/GoblinKing_Nova" },
                byPending[BeastAttackTakeoverPending.SpawnOnTrigger], "⑤");
            AssertSetEqual(new[] { "S07/Fader_Flamebreath" },
                byPending[BeastAttackTakeoverPending.PrototypeAoeFixedDamage], "⑦");
            Assert.Equal(7, byPending[BeastAttackTakeoverPending.SpawnedDamageCarrier].Count);
            Assert.Single(byPending[BeastAttackTakeoverPending.SpawnOnTrigger]);
            Assert.Single(byPending[BeastAttackTakeoverPending.PrototypeAoeFixedDamage]);

            // 池内实际接管 6 条（M-B2）：9 条里去掉 S07#6/#9（产品剔出）＋S07#10（同 anim 去重）
            List<BossObs> kept = BossCarouselKept(DefaultBossExcluded, true);
            var pendingKept = new HashSet<string>(StringComparer.Ordinal);
            foreach (BossObs o in kept)
                if (o.Pending() != BeastAttackTakeoverPending.None) pendingKept.Add(o.Key);
            AssertSetEqual(new[]
            {
                "S05/GoblinKing_Meteors", "S05/GoblinKing_Nova", "S07/Fader_Fissure",
                "S07/Fader_WallOfFire", "S07/Fader_Flamebreath", "S08/FrozenKing_SpikeRain",
            }, pendingKept, "池内待接管 6 条");
        }

        [Fact]
        public void Boss豁免与剥离_冰球保留_酸液保留待剥离_咆哮投掷仍剔()
        {
            BossObs iceball = FindBoss("S04", 4);
            Assert.Equal("dragon_spit_shotgun", iceball.Weapon);
            Assert.Equal(BeastAttackPoolVerdict.Keep, iceball.Verdict());
            Assert.Equal(BeastAttackTakeoverPending.None, iceball.Pending());
            Assert.False(BeastAttackPoolFilterRules.IsStripPending(iceball.Facts));

            BossObs spit = FindBoss("S06", 4);
            Assert.Equal("SeekerQueen_Spit", spit.Weapon);
            Assert.Equal(BeastAttackPoolVerdict.Keep, spit.Verdict());
            Assert.True(BeastAttackPoolFilterRules.IsStripPending(spit.Facts));
            Assert.Equal(BeastAttackTakeoverPending.None, spit.Pending());

            // 不豁免的仍剔：S03#2 投掷 / S07#7/#11 咆哮
            Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, FindBoss("S03", 2).Verdict());
            Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, FindBoss("S07", 7).Verdict());
            Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, FindBoss("S07", 11).Verdict());

            // bonemass_aoe（Aoe useAttackSettings=1）不误伤：Keep 无 Pending
            BossObs aoe = FindBoss("S03", 0);
            Assert.Equal(BeastAttackPoolVerdict.Keep, aoe.Verdict());
            Assert.Equal(BeastAttackTakeoverPending.None, aoe.Pending());
        }

        private static BossObs FindBoss(string soul, int idx)
        {
            foreach (BossObs o in Observed47)
                if (o.Soul == soul && o.Index == idx) return o;
            throw new InvalidOperationException("Boss 观测表里没有：" + soul + "#" + idx);
        }

        // ============================================================================================
        // 七、★兽池 55 零变化反向守卫（L-24 生死线）
        // ============================================================================================

        [Fact]
        public void 兽池57零变化反向守卫_新判据命中0()
        {
            int kept = 0, hostile = 0, actionCarrier = 0, persistent = 0, pending = 0, strip = 0, carousel = 0, dedupe = 0;
            var keptBySoul = new Dictionary<string, int>(StringComparer.Ordinal);
            var acceptedBySoul = new Dictionary<string, List<MonsterAttackTemplate>>(StringComparer.Ordinal);
            foreach (Obs o in Observed64)
            {
                BeastAttackPoolFacts f = o.Facts();
                BeastAttackPoolVerdict v = BeastAttackPoolFilterRules.Classify(f);
                if (v == BeastAttackPoolVerdict.Keep)
                {
                    kept++;
                    int n;
                    keptBySoul.TryGetValue(o.Soul, out n);
                    keptBySoul[o.Soul] = n + 1;
                    List<MonsterAttackTemplate> accepted;
                    if (!acceptedBySoul.TryGetValue(o.Soul, out accepted))
                    {
                        accepted = new List<MonsterAttackTemplate>();
                        acceptedBySoul[o.Soul] = accepted;
                    }
                    // 兽观测表无 anim 列：统一喂同一个 anim ⇒ 若 AppliesTo(Boss) 门被拆掉，dedupe 立刻 >0 判红
                    if (BossPoolAnimDedupeRules.IsDuplicateAnimation(o.Soul, "shared_anim", accepted)) dedupe++;
                    accepted.Add(new MonsterAttackTemplate(o.Item, accepted.Count, "shared_anim",
                        0f, 0f, 0f, 0f, false, MonsterAttackKind.Horizontal));
                }
                if (v == BeastAttackPoolVerdict.HostileSpawn) hostile++;
                if (v == BeastAttackPoolVerdict.ActionCarrier) actionCarrier++;
                if (v == BeastAttackPoolVerdict.PersistentOnHit) persistent++;
                if (BeastAttackPoolFilterRules.ClassifyTakeoverPending(f) != BeastAttackTakeoverPending.None) pending++;
                if (BeastAttackPoolFilterRules.IsStripPending(f)) strip++;
                if (BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Item)) carousel++;
            }

            Assert.Equal(57, kept);
            Assert.Equal(0, hostile);
            Assert.Equal(0, actionCarrier);
            Assert.Equal(0, persistent);
            Assert.Equal(0, pending);
            Assert.Equal(0, strip);
            Assert.Equal(0, carousel);
            Assert.Equal(0, dedupe);   // BA2 去重判据仅 Boss 生效 ⇒ 兽池零命中（L-24）
            foreach (Obs o in Observed64) Assert.False(BossPoolAnimDedupeRules.AppliesTo(o.Soul));

            Assert.Equal(ExpectedKeptBySoul.Length, keptBySoul.Count);
            foreach (KeyValuePair<string, int> kv in ExpectedKeptBySoul)
            {
                int actual;
                Assert.True(keptBySoul.TryGetValue(kv.Key, out actual) && actual == kv.Value,
                    "兽池逐只条数被新判据改了：" + kv.Key + " 期望 " + kv.Value);
            }

            // 交叉事实：B16#1 seeker_land 命中 ⑥（IceBlocker 持久），但先被 ① 飞行开关判 FlightToggle ⇒ 不在 57 条内
            Obs seekerLand = FindObs("B16", "seeker_land");
            Assert.Equal(BeastAttackPoolVerdict.FlightToggle, BeastAttackPoolFilterRules.Classify(seekerLand.Facts()));
            Assert.True(seekerLand.DirectPersistent);
            Assert.Equal("IceBlocker", seekerLand.DirectName);
        }

        // ============================================================================================
        // 八、BA1 变异反例（去任一新判据/豁免 ⇒ 快照必红）
        // ============================================================================================

        [Fact]
        public void 变异BA1_去4a_召根与触手回池_必红()
        {
            Func<BossObs, BeastAttackPoolVerdict> mutant = o =>
            {
                BeastAttackPoolVerdict v = o.Verdict();
                return v == BeastAttackPoolVerdict.HostileSpawn ? BeastAttackPoolVerdict.Keep : v;
            };
            List<BossObs> mutated = BossCarouselKept(o => mutant(o) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon), false);
            Assert.Equal(37, mutated.Count);               // 35 + 2（S02#0/S08#6 回池）≠ 35 快照 ⇒ 红
            Assert.NotEqual(35, mutated.Count);
            var keys = KeysOf(mutated);
            Assert.Contains("S02/gd_king_rootspawn", keys);
            Assert.Contains("S08/FrozenKing_tendrilspawn", keys);
        }

        [Fact]
        public void 变异BA1_去4b_传送与召虫回池_必红()
        {
            Func<BossObs, BeastAttackPoolVerdict> mutant = o =>
            {
                BeastAttackPoolVerdict v = o.Verdict();
                return v == BeastAttackPoolVerdict.ActionCarrier ? BeastAttackPoolVerdict.Keep : v;
            };
            List<BossObs> mutated = BossCarouselKept(o => mutant(o) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon), false);
            Assert.Equal(37, mutated.Count);
            var keys = KeysOf(mutated);
            Assert.Contains("S06/SeekerQueen_Teleport", keys);
            Assert.Contains("S06/SeekerQueen_Call", keys);
        }

        [Fact]
        public void 变异BA1_4c被一刀切剔_接管对象丢失_必红()
        {
            Func<BossObs, BeastAttackPoolVerdict> mutant = o =>
            {
                BeastAttackPoolVerdict v = o.Verdict();
                if (v == BeastAttackPoolVerdict.Keep
                    && o.Pending() == BeastAttackTakeoverPending.SpawnedDamageCarrier)
                    return BeastAttackPoolVerdict.PersistentOnHit;   // 误当掉
                return v;
            };
            List<BossObs> mutated = BossCarouselKept(o => mutant(o) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon), false);
            Assert.Equal(30, mutated.Count);               // 35 - 5 条池内④c（S07#6/#9 已先被产品表剔）≠ 35 快照必红
            var keys = KeysOf(mutated);
            Assert.DoesNotContain("S07/Fader_Fissure", keys);
            Assert.DoesNotContain("S05/GoblinKing_Meteors", keys);
            Assert.DoesNotContain("S08/FrozenKing_SpikeRain", keys);
            // 真判据下这三条必须 Keep 且待接管（反证禁一刀切剔）
            Assert.Equal(BeastAttackPoolVerdict.Keep, FindBoss("S07", 0).Verdict());
            Assert.Equal(BeastAttackTakeoverPending.SpawnedDamageCarrier, FindBoss("S07", 0).Pending());
        }

        [Fact]
        public void 变异BA1_去6豁免_冰球被剔_必红()
        {
            Func<BossObs, BeastAttackPoolVerdict> mutant = o =>
            {
                BeastAttackPoolVerdict v = o.Verdict();
                if (v == BeastAttackPoolVerdict.Keep && o.Facts.SpawnOnHitDirectPersistent)
                    return BeastAttackPoolVerdict.PersistentOnHit;   // 无视 IceBlocker 白名单
                return v;
            };
            List<BossObs> mutatedBa1 = BossCarouselKept(o => mutant(o) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon), false);
            Assert.Equal(34, mutatedBa1.Count);             // 35 - 1（S04#4 冰球）≠ 35
            Assert.DoesNotContain("S04/dragon_spit_shotgun", KeysOf(mutatedBa1));
            List<BossObs> mutatedFinal = BossCarouselKept(o => mutant(o) != BeastAttackPoolVerdict.Keep
                || BossPoolCarouselExclusions.IsExcluded(o.Soul, o.Weapon), true);
            Assert.Equal(33, mutatedFinal.Count);          // 34 - 1 ≠ 34
        }

        [Fact]
        public void 变异BA1_去6判据本体_持久直接靶不再被剔_必红()
        {
            var synthetic = MakeFacts(spawn: OtherSpawn, directPersistent: true, directName: "PersistentCrate");
            BeastAttackPoolVerdict real = BeastAttackPoolFilterRules.Classify(synthetic);
            Assert.Equal(BeastAttackPoolVerdict.PersistentOnHit, real);
            BeastAttackPoolVerdict mutant = real == BeastAttackPoolVerdict.PersistentOnHit
                ? BeastAttackPoolVerdict.Keep : real;   // 去 ⑥ ⇒ 回到池内
            Assert.NotEqual(real, mutant);
        }

        [Fact]
        public void 变异BA1_去5判据_新星待接管丢失_必红()
        {
            int count = 0;
            foreach (BossObs o in Observed47)
            {
                BeastAttackTakeoverPending p = o.Pending();
                if (p == BeastAttackTakeoverPending.SpawnOnTrigger) p = BeastAttackTakeoverPending.None; // 变异：去⑤
                if (p != BeastAttackTakeoverPending.None) count++;
            }
            Assert.Equal(8, count);                        // 真值 9 ⇒ 红
            Assert.Equal(BeastAttackTakeoverPending.SpawnOnTrigger, FindBoss("S05", 2).Pending());
        }

        [Fact]
        public void 变异BA1_去7判据_吐息待接管丢失_必红()
        {
            int count = 0;
            foreach (BossObs o in Observed47)
            {
                BeastAttackTakeoverPending p = o.Pending();
                if (p == BeastAttackTakeoverPending.PrototypeAoeFixedDamage) p = BeastAttackTakeoverPending.None; // 变异：去⑦
                if (p != BeastAttackTakeoverPending.None) count++;
            }
            Assert.Equal(8, count);
            Assert.Equal(BeastAttackTakeoverPending.PrototypeAoeFixedDamage, FindBoss("S07", 5).Pending());
        }

        [Fact]
        public void 变异BA1_去S07陨石产品剔出_陨石回轮播_必红()
        {
            // 变异：产品表为空（只跑机制判据）⇒ S07#6/#9 回池：BA1 判据后 37（≠35）；终态去重后 35（≠34）
            List<BossObs> mutatedBa1 = BossCarouselKept(
                o => BeastAttackPoolFilterRules.Classify(o.Facts) != BeastAttackPoolVerdict.Keep, false);
            Assert.Equal(37, mutatedBa1.Count);
            var ba1Keys = KeysOf(mutatedBa1);
            Assert.Contains("S07/Fader_Meteors", ba1Keys);
            Assert.Contains("S07/Fader_Meteors_Intense", ba1Keys);
            List<BossObs> mutatedFinal = BossCarouselKept(
                o => BeastAttackPoolFilterRules.Classify(o.Facts) != BeastAttackPoolVerdict.Keep, true);
            Assert.Equal(35, mutatedFinal.Count);          // 37 - S07#10 Fissure 去重 - S07#9 taunt 去重 = 35 ≠ 34
            Assert.NotEqual(34, mutatedFinal.Count);
            Assert.Contains("S07/Fader_Meteors", KeysOf(mutatedFinal));
        }

        [Fact]
        public void 变异BA1_误伤兽池_6按命中生成剔_砸地被误剔_兽快照必红()
        {
            // 变异：⑥ 不按直接靶 persistent而按「有 spawnOnHit 就剔」⇒ B08 砸地＋B17 砸地×2＋B17 投掷 被误剔
            Func<Obs, BeastAttackPoolVerdict> mutant = o =>
            {
                if (o.Spawn != BeastAttackSpawnOnHitKind.None) return BeastAttackPoolVerdict.PersistentOnHit;
                return o.Verdict();
            };
            int kept = CountKept(mutant);
            Assert.Equal(53, kept);                        // 57 - 4（B08 砸地＋B17 砸地×2＋B17 投掷）≠ 57 ⇒ 兽快照必红
            Assert.NotEqual(57, kept);
            Assert.NotEqual(BeastAttackPoolVerdict.Keep, mutant(FindObs("B08", "troll_groundslam")));
            Assert.NotEqual(BeastAttackPoolVerdict.Keep, mutant(FindObs("B17", "trollsnow_groundslam")));
            Assert.NotEqual(BeastAttackPoolVerdict.Keep, mutant(FindObs("B17", "trollsnow_throw")));
            Assert.Equal(BeastAttackPoolVerdict.Keep, FindObs("B08", "troll_groundslam").Verdict());
            Assert.Equal(BeastAttackPoolVerdict.Keep, FindObs("B17", "trollsnow_groundslam").Verdict());
            Assert.Equal(BeastAttackPoolVerdict.Keep, FindObs("B17", "trollsnow_throw").Verdict());
        }

        // ============================================================================================
        // 九、BA1 宿主扩读事实源码锁（禁 InChildren / 禁不喂新事实）
        // ============================================================================================

        [Fact]
        public void 宿主_扩读事实_每项新事实都有源码锚()
        {
            string pool = StripComments(ReadSource("src", "BeastAttackPool.cs"));
            Assert.Contains("ReadPoolFacts(atk, data)", pool, StringComparison.Ordinal);
            Assert.Contains("atk.m_spawnOnTrigger != null", pool, StringComparison.Ordinal);
            Assert.Contains("projectileGo.GetComponent<SpawnAbility>()", pool, StringComparison.Ordinal);
            Assert.Contains("projectileGo.GetComponent<TeleportAbility>()", pool, StringComparison.Ordinal);
            Assert.Contains("projectileGo.GetComponent<TriggerSpawnAbility>()", pool, StringComparison.Ordinal);
            Assert.Contains("projectileGo.GetComponent<Aoe>()", pool, StringComparison.Ordinal);
            Assert.Contains("aoe.m_useAttackSettings", pool, StringComparison.Ordinal);
            Assert.Contains("directSpawn.GetComponent<ZNetView>()", pool, StringComparison.Ordinal);
            Assert.Contains("view.m_persistent", pool, StringComparison.Ordinal);
            Assert.Contains("spawnAbility.m_spawnPrefab", pool, StringComparison.Ordinal);
            Assert.Contains("spawned.GetComponent<Character>()", pool, StringComparison.Ordinal);
            Assert.Contains("BossPoolCarouselExclusions.IsExcluded(soulId, drop.gameObject.name)", pool, StringComparison.Ordinal);
            Assert.Contains("BeastAttackPoolFilterRules.ClassifyTakeoverPending(facts)", pool, StringComparison.Ordinal);
            Assert.Contains("BeastAttackPoolFilterRules.IsStripPending(facts)", pool, StringComparison.Ordinal);
            // ④ 严禁把弹体根读成 InChildren（生成物子节点不算）
            Assert.DoesNotContain("projectileGo.GetComponentInChildren<SpawnAbility>", pool, StringComparison.Ordinal);
        }

        [Fact]
        public void 宿主变异H_弹体根读成InChildren必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "projectileGo.GetComponent<SpawnAbility>()";
            Assert.Contains(needle, pool, StringComparison.Ordinal);
            string mutated = pool.Replace(needle, "projectileGo.GetComponentInChildren<SpawnAbility>(true)");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（弹体根用 InChildren）必须被宿主接线锁判红");
        }

        [Fact]
        public void 宿主变异I_去掉产品剔出调用必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "BossPoolCarouselExclusions.IsExcluded(soulId, drop.gameObject.name)";
            Assert.Contains(needle, pool, StringComparison.Ordinal);
            string mutated = pool.Replace(needle, "false");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（去掉产品剔出接线）必须被宿主接线锁判红");
        }

        [Fact]
        public void 宿主变异J_不读persistent必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "view.m_persistent";
            Assert.Contains(needle, pool, StringComparison.Ordinal);
            string mutated = pool.Replace(needle, "false");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（⑥ 不读 persistent）必须被宿主接线锁判红");
        }

        [Fact]
        public void 宿主变异K_不读spawnOnTrigger必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "atk.m_spawnOnTrigger != null";
            Assert.Contains(needle, pool, StringComparison.Ordinal);
            string mutated = pool.Replace(needle, "false");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（⑤ 不读 m_spawnOnTrigger）必须被宿主接线锁判红");
        }

        [Fact]
        public void 宿主变异L_去掉同anim去重调用必红()
        {
            string pool = ReadSource("src", "BeastAttackPool.cs");
            const string needle = "BossPoolAnimDedupeRules.IsDuplicateAnimation(soulId, template.AnimationBase, set.Templates)";
            Assert.Contains(needle, pool, StringComparison.Ordinal);
            string mutated = pool.Replace(needle, "false");
            Assert.NotEqual(pool, mutated);
            Assert.False(HostWiringInvariant(mutated), "变异（去掉 BA2 同 anim 去重接线）必须被宿主接线锁判红");
        }

        // ============================================================================================
        // 十、BA2 · S07 同 anim 去重（T-B03，Core 单源 `BossPoolAnimDedupeRules`）＋变异反例
        // ============================================================================================

        [Fact]
        public void Boss同Anim去重真值表_同魂同anim保首条_异anim与兽魂不去重()
        {
            Assert.True(BossPoolAnimDedupeRules.AppliesTo("S07"));
            Assert.True(BossPoolAnimDedupeRules.AppliesTo("S01"));
            Assert.False(BossPoolAnimDedupeRules.AppliesTo("B01"));
            Assert.False(BossPoolAnimDedupeRules.AppliesTo(""));
            Assert.False(BossPoolAnimDedupeRules.AppliesTo(null));

            var accepted = new List<MonsterAttackTemplate>();
            Assert.False(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", "attack_Fissure", accepted));
            accepted.Add(new MonsterAttackTemplate("Fader_Fissure", 0, "attack_Fissure",
                0f, 0f, 0f, 0f, false, MonsterAttackKind.Projectile));
            // 首条已在池里 ⇒ 同 anim 再来即去重（保首条）；空 anim / null 列表不去重
            Assert.True(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", "attack_Fissure", accepted));
            Assert.True(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", " attack_Fissure ", accepted));
            Assert.False(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", "attack_bite", accepted));
            Assert.False(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", "", accepted));
            Assert.False(BossPoolAnimDedupeRules.IsDuplicateAnimation("S07", "attack_Fissure", null));
            // 兽魂即使同 anim 也不去重（AppliesTo 门 ⇒ 兽池 55 零变化）
            Assert.False(BossPoolAnimDedupeRules.IsDuplicateAnimation("B01", "attack_Fissure", accepted));
        }

        [Fact]
        public void S07同Anim去重_保普通版Fissure_剔Intense_8去重为7()
        {
            List<BossObs> ba1 = BossCarouselKept(DefaultBossExcluded, false);
            var s07Before = ba1.FindAll(o => o.Soul == "S07");
            Assert.Equal(8, s07Before.Count);
            // 入池顺序 = prefab 武器池顺序：#0 Fader_Fissure（普通版）在 #10 Fader_Fissure_Intense 之前
            int normalAt = s07Before.FindIndex(o => o.Index == 0);
            int intenseAt = s07Before.FindIndex(o => o.Index == 10);
            Assert.Equal(0, normalAt);
            Assert.True(intenseAt > normalAt, "普通版必须先于 Intense 入池（保首条=保普通版）");

            List<BossObs> after = BossCarouselKept(DefaultBossExcluded, true);
            var s07After = after.FindAll(o => o.Soul == "S07");
            Assert.Equal(7, s07After.Count);
            var s07Keys = KeysOf(s07After);
            Assert.Contains("S07/Fader_Fissure", s07Keys);
            Assert.DoesNotContain("S07/Fader_Fissure_Intense", s07Keys);
            Assert.Equal(34, after.Count);
            Assert.Equal("3/2/2/5/3/5/7/7", PerSoulWire(after));

            // 容量余量（T-B02）：所有 Boss 池条数都在 MaxSlotCount=12 内且有余量（最大池 7）
            int maxPool = 0;
            foreach (string soul in BossSoulOrder)
            {
                int n = after.FindAll(o => o.Soul == soul).Count;
                if (n > maxPool) maxPool = n;
            }
            Assert.Equal(7, maxPool);
            Assert.True(MonsterAttackTemplateRules.MaxSlotCount > maxPool, "12 上限必须留有轮播余量");
        }

        [Fact]
        public void 变异BA2_去重判据删除_Fissure_Intense回池_必红()
        {
            // 变异：同 anim 去重判据恒 false（等效删除）⇒ S07 池 7→8、总数 34→35 ⇒ 终态快照必红
            List<BossObs> mutated = BossCarouselKept(DefaultBossExcluded, false);
            Assert.Equal(35, mutated.Count);
            Assert.NotEqual(34, mutated.Count);                    // 34 快照红
            Assert.Equal(8, mutated.FindAll(o => o.Soul == "S07").Count);
            Assert.NotEqual(7, mutated.FindAll(o => o.Soul == "S07").Count);
            Assert.Contains("S07/Fader_Fissure_Intense", KeysOf(mutated));
        }

        [Fact]
        public void 变异BA2_MaxSlotCount写回8_常量锁与M_B1边界必红()
        {
            // 真值 12；写回 8 ⇒ ① 常量锁 12≠8 红；② M-B1：KeyLabel(8) 退成 "按键" 而锁要求普攻键、
            // MoveOrdinalText(8) 退成空串而锁要求 "第 9 招"（M-B1 边界移 12 整片红）。
            Assert.Equal(12, MonsterAttackTemplateRules.MaxSlotCount);
            const int mutantMax = 8;
            Assert.NotEqual(mutantMax, MonsterAttackTemplateRules.MaxSlotCount);   // 常量锁红

            // 模拟写回 8 的 KeyLabel/MoveOrdinalText（同一 IsSlotIndex 逻辑）
            string mutantKey8 = 8 >= 0 && 8 < mutantMax ? MonsterAttackTimingRules.BeastAttackKeyLabel : "按键";
            Assert.NotEqual(MonsterAttackTimingRules.BeastAttackKeyLabel, mutantKey8);   // KeyLabel(8) 锁红
            string mutantOrdinal8 = 8 >= 0 && 8 < mutantMax ? "第 9 招" : string.Empty;
            Assert.NotEqual("第 9 招", mutantOrdinal8);                                  // MoveOrdinalText(8) 锁红

            // S07 去重前 8 条在旧上限 8 槽下恰占满 0..7 无余量；去重后 7 条，12 上限留 5 条余量
            int s07Before = BossCarouselKept(DefaultBossExcluded, false).FindAll(o => o.Soul == "S07").Count;
            int s07After = BossCarouselKept(DefaultBossExcluded, true).FindAll(o => o.Soul == "S07").Count;
            Assert.Equal(8, s07Before);
            Assert.Equal(7, s07After);
            Assert.True(MonsterAttackTemplateRules.MaxSlotCount - s07After >= 5, "12 上限下余量应 ≥5");
            Assert.False(mutantMax - s07After >= 5);                                      // 写回 8 余量锁红
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>去注释（`//` 行注释与 `/* */` 块注释）：判据放在注释里不算接线。</summary>
        private static string StripComments(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
