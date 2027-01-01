using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身重做 BA3 · 二级载体伤害接管（规格 v1.1 §2.2.4 · M-B2 计数 / M-B4 匹配语义 / T-B04 工具分量 /
    /// T-B09 固定伤害判别 · 决策 K-B13/Q4/Q9）离线锁（OB-11）。
    ///
    /// <para>锁四块：① Core 名单表 `TakeoverCarrierNames`（**8 个名字 ＝ 6 Boss 载体 ＋ B2 砸地 ＋ B17 砸地**）快照；
    /// ② 精确 prefab 名匹配（去 `(Clone)` 后 Ordinal 相等，禁含子串——`projectile_meteor` 不误认
    /// `projectile_meteor_fader`）；③ 守卫三条件（本地玩家 ∧ 真身 ∧ 认实例）＋ T-B09 固定伤害判别
    /// （Projectile 仅 `hitData==null`；Aoe 仅 `hitData==null || !useAttackSettings` ⇒ Flamebreath
    /// hitData≠null∧useAttackSettings=0 仍接管／工坊弹 hitData≠null∧useAttackSettings=1 跳过）；
    /// ④ 宿主补丁源码锁（Aoe.Setup＋Projectile.Setup 两条 Postfix／零 catch／不写回原版其它字段）＋
    /// 载体资产换算真值表（T-B04 Boss 载体 includeToolComponents=false／砸地 true 保留）。</para>
    /// <para>资产第一手来源：`.scratch/mp-boss-truebody/forensics-boss-clean-audit.tsv`。</para>
    /// </summary>
    public sealed class BeastTakeoverCarrierTests
    {
        private const string CoreRuleRel = "src/Core/BeastGroundslamAoeRules.cs";
        private const string PatchRel = "src/BeastGroundslamAoePatch.cs";

        private static readonly string[] BossCarriers =
        {
            "aoe_nova",                      // S05#2 新星
            "projectile_meteor",             // S05#1 陨石
            "Fader_Fissure_AOE",             // S07#0 裂隙
            "Fader_WallOfFire_AOE",          // S07#8 火墙
            "Fader_Flamebreath_AOE",         // S07#5 吐息
            "projectile_spikes_frozenking",  // S08#5 冰刺雨
        };

        private static TrueBodyDamageVector V(
            float blunt = 0f, float slash = 0f, float pierce = 0f, float fire = 0f, float frost = 0f,
            float poison = 0f, float lightning = 0f, float spirit = 0f, float chop = 0f, float pickaxe = 0f,
            float damage = 0f, float nonPlayer = 0f)
        {
            return new TrueBodyDamageVector(damage, blunt, slash, pierce, chop, pickaxe, fire, frost, lightning,
                poison, spirit, nonPlayer);
        }

        // ============================================================================================
        // 一、M-B2：名单表快照（8 个名字含两套砸地）
        // ============================================================================================

        [Fact]
        public void OB11_TakeoverCarrierNames_Snapshot_EightNames_IncludingBothGroundslams()
        {
            Assert.Equal(8, BeastGroundslamAoeRules.TakeoverCarrierNames.Length);
            Assert.Equal(
                new[]
                {
                    "troll_groundslam_aoe",
                    "aoe_nova",
                    "projectile_meteor",
                    "Fader_Fissure_AOE",
                    "Fader_WallOfFire_AOE",
                    "Fader_Flamebreath_AOE",
                    "projectile_spikes_frozenking",
                    "trollsnow_groundslam_aoe",
                },
                BeastGroundslamAoeRules.TakeoverCarrierNames);
            // 6 Boss 载体全在表里（M-B2：池内接管 6 条招/6 个 Boss 载体 prefab）
            foreach (string name in BossCarriers)
            {
                Assert.Contains(name, BeastGroundslamAoeRules.TakeoverCarrierNames);
            }
            // B2 砸地＋B17 冰霜巨魔砸地（B17 缺口补；左右脚 trollsnow_groundslam / _r 共用同一 Aoe）
            Assert.Equal("troll_groundslam_aoe", BeastGroundslamAoeRules.AoePrefabName);
            Assert.Equal("trollsnow_groundslam_aoe", BeastGroundslamAoeRules.TrollFrostAoePrefabName);
            Assert.Contains(BeastGroundslamAoeRules.AoePrefabName, BeastGroundslamAoeRules.TakeoverCarrierNames);
            Assert.Contains(BeastGroundslamAoeRules.TrollFrostAoePrefabName, BeastGroundslamAoeRules.TakeoverCarrierNames);
            // 非名单（明确排除）：S07 原生陨石（K-B13 甲剔出轮播）／法杖霜球／S03 毒雾（useAttackSettings=1）
            Assert.DoesNotContain("projectile_meteor_fader", BeastGroundslamAoeRules.TakeoverCarrierNames);
            Assert.DoesNotContain("staff_FrostOrbs_aoe", BeastGroundslamAoeRules.TakeoverCarrierNames);
            Assert.DoesNotContain("bonemass_aoe", BeastGroundslamAoeRules.TakeoverCarrierNames);
            // 武器名（少 _aoe）不得在名单里（B17 砸地武器 trollsnow_groundslam / _r 是武器不是生成物）
            Assert.DoesNotContain("trollsnow_groundslam", BeastGroundslamAoeRules.TakeoverCarrierNames);
            Assert.DoesNotContain("trollsnow_groundslam_r", BeastGroundslamAoeRules.TakeoverCarrierNames);
            // 6 Boss 载体＋两套砸地＝8；名单去重无重复
            Assert.Equal(8, new System.Collections.Generic.HashSet<string>(BeastGroundslamAoeRules.TakeoverCarrierNames).Count);
        }

        [Fact]
        public void OB11_B17Groundslam_Aoe接管_精确认实例_工具分量同B08_按比例换算()
        {
            const string b17Aoe = "trollsnow_groundslam_aoe";
            // 精确认实例（裸名 + Clone）；武器名/近名不认（T-B09 禁含子串）
            Assert.True(BeastGroundslamAoeRules.MatchesTakeoverCarrier(b17Aoe));
            Assert.True(BeastGroundslamAoeRules.MatchesTakeoverCarrier(b17Aoe + "(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("trollsnow_groundslam"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("trollsnow_groundslam_r"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("prefix_" + b17Aoe));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier(b17Aoe + "_suffix"));
            // 砸地专属判据：B17 认 / B2 不混淆 / 武器名不认
            Assert.True(BeastGroundslamAoeRules.MatchesTrollFrostGroundslamAoe(b17Aoe + "(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTrollFrostGroundslamAoe("troll_groundslam_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTrollFrostGroundslamAoe("trollsnow_groundslam(Clone)"));
            Assert.True(BeastGroundslamAoeRules.MatchesGroundslamAoe("troll_groundslam_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesGroundslamAoe(b17Aoe + "(Clone)"));
            // 守卫三条件（本地玩家 ∧ 真身 ∧ 认实例）＋T-B09 Aoe 判别
            //   B17 第一手资产：m_useAttackSettings=0、shared.m_spawnOnHit 生成（Attack.cs:1487 传 hitData=null）
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, b17Aoe + "(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(false, true, b17Aoe + "(Clone)"), "怪物自放不得改写");
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, false, b17Aoe + "(Clone)"), "非真身期不得改写");
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, b17Aoe + "(Clone)", true, false));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, b17Aoe + "(Clone)", false, false),
                "useAttackSettings=0 ⇒ hitData 非空也接管（T-B09）");
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, b17Aoe + "(Clone)", false, true),
                "hitData≠null 且 useAttackSettings=1 ⇒ 已吃武器伤害，不接管");
            // 工具分量：B17 砸地与 B08 砸地同口径 true；Boss 载体 false
            Assert.True(BeastGroundslamAoeRules.UsesToolComponents(b17Aoe + "(Clone)"));
            Assert.True(BeastGroundslamAoeRules.UsesToolComponents("troll_groundslam_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.UsesToolComponents("trollsnow_groundslam(Clone)"));
            Assert.False(BeastGroundslamAoeRules.UsesToolComponents("aoe_nova(Clone)"));
            // 换算真值（第一手资产：钝220+劈100+镐100；总量 420 同值 ⇒ 份额 220/100/100）
            TrueBodyDamageVector b17Asset = V(blunt: 220f, chop: 100f, pickaxe: 100f);
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.ResolveForCarrier(in b17Asset, 420f, "B17", b17Aoe + "(Clone)");
            Assert.Equal("blunt", s.MainType);
            Assert.Equal(220f, s.Damage.Blunt, 3);
            Assert.Equal(100f, s.Damage.Chop, 3);
            Assert.Equal(100f, s.Damage.Pickaxe, 3);
            Assert.Equal(420.0, s.Damage.SumAll(), 3);
            // 变异反例：名单去掉 B17 砸地 ⇒ 该载体不再被接管（真规则 true）
            Func<bool, bool, string, bool> dropB17Carrier = (owner, active, name) =>
                owner && active && name != null && name.IndexOf(b17Aoe, StringComparison.Ordinal) < 0
                && name.IndexOf("aoe_nova", StringComparison.Ordinal) >= 0;
            Assert.False(dropB17Carrier(true, true, b17Aoe + "(Clone)"));
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, b17Aoe + "(Clone)"));
        }

        // ============================================================================================
        // 二、M-B4/T-B09：精确 prefab 名匹配（禁含子串）
        // ============================================================================================

        [Fact]
        public void OB11_ExactMatching_AllSevenMembersHit_BareAndClone()
        {
            foreach (string name in BeastGroundslamAoeRules.TakeoverCarrierNames)
            {
                Assert.True(BeastGroundslamAoeRules.MatchesTakeoverCarrier(name), "裸 prefab 名应命中: " + name);
                Assert.True(BeastGroundslamAoeRules.MatchesTakeoverCarrier(name + "(Clone)"), "克隆名应命中: " + name);
                Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, name + "(Clone)"), "三条件全真应改写: " + name);
            }
        }

        [Fact]
        public void OB11_ExactMatching_RejectsSubstringAndNonMembers()
        {
            // ★核心防误认：projectile_meteor 是 projectile_meteor_fader 的前缀子串 ⇒ 含子串语义会误认
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("projectile_meteor_fader"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("projectile_meteor_fader(Clone)"));
            // 其它前后缀/近名一律不认（只剥尾部 (Clone)）
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("xprojectile_meteor"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("projectile_meteor2"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("projectile_meteor(Clone)extra"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("prefix_Fader_Fissure_AOE"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("Fader_Fissure_AOE_suffix"));
            // 大小写敏感（Ordinal）、空/null 不认
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("AOE_NOVA(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("fader_fissure_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier(""));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier(null));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("(Clone)"));
            // 非名单原版使用点不认
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("staff_FrostOrbs_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("bonemass_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("troll_groundslam(Clone)"));
        }

        // ============================================================================================
        // 三、守卫三条件结构不动（本地玩家 ∧ 真身激活 ∧ 认实例）
        // ============================================================================================

        [Fact]
        public void OB11_Guard_ThreeConditions_ForAllSixBossCarriers()
        {
            foreach (string name in BossCarriers)
            {
                string clone = name + "(Clone)";
                Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, clone));
                Assert.False(BeastGroundslamAoeRules.ShouldRewrite(false, true, clone), "非本地玩家不得改写: " + name);
                Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, false, clone), "非真身期不得改写: " + name);
                Assert.False(BeastGroundslamAoeRules.ShouldRewrite(false, false, clone));
            }
            // 判别参数不替代守卫：守卫为假时即使 hitData 条件成立仍不改写
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(false, true, "Fader_Flamebreath_AOE(Clone)", true, false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, false, "Fader_Flamebreath_AOE(Clone)", true, false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(false, true, "projectile_meteor(Clone)", true));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, false, "projectile_meteor(Clone)", true));
        }

        // ============================================================================================
        // 四、T-B09 固定伤害判别（Projectile / Aoe 两条口径）
        // ============================================================================================

        [Fact]
        public void OB11_ProjectileDiscriminant_OnlyNullHitData()
        {
            // SpawnAbility 二次生成传 null ⇒ 固定伤害 ⇒ 接管
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_meteor(Clone)", true));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_spikes_frozenking(Clone)", true));
            // hitData≠null（武器/工坊注入）⇒ 已吃玩家伤害 ⇒ 跳过（保护工坊陨石弹 catalog:164）
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_meteor(Clone)", false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_spikes_frozenking(Clone)", false));
            // 非名单/子串误认对象一律不接管
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_meteor_fader(Clone)", true));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "staff_FrostOrbs_aoe(Clone)", true));
        }

        [Fact]
        public void OB11_AoeDiscriminant_FlamebreathNonNullHitData_StillTakenOver()
        {
            // ★Flamebreath 关键 nuance：弹体直接是 Aoe，FireProjectileBurst 传非 null hitData，
            // 但 m_useAttackSettings=0 ⇒ Aoe.Setup 忽略 hitData 吃 prefab 固定值 ⇒ 必须仍接管
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(
                true, true, "Fader_Flamebreath_AOE(Clone)", hitDataIsNull: false, useAttackSettings: false));
            // 另三个 Boss Aoe 载体＋砸地：hitData==null（SpawnAbility / m_spawnOnTrigger / Attack:1487）⇒ 接管
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "aoe_nova(Clone)", true, false));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "Fader_Fissure_AOE(Clone)", true, false));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "Fader_WallOfFire_AOE(Clone)", true, false));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "troll_groundslam_aoe(Clone)", true, false));
            // hitData==null 时无论 useAttackSettings 真/假都接管（判别是「或」）
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "aoe_nova(Clone)", true, true));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "troll_groundslam_aoe(Clone)", true, true));
            // 工坊/武魂注入弹：hitData≠null ∧ useAttackSettings=true ⇒ 已吃武器伤害 ⇒ 跳过
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "Fader_Flamebreath_AOE(Clone)", false, true));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "aoe_nova(Clone)", false, true));
            // 非名单不接管（含 useAttackSettings 各组合）
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "staff_FrostOrbs_aoe(Clone)", true, false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "bonemass_aoe(Clone)", true, false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "bonemass_aoe(Clone)", false, true));
        }

        // ============================================================================================
        // 五、T-B04：换算口径（Boss 载体 includeToolComponents=false／砸地 true 保留）
        // ============================================================================================

        [Fact]
        public void OB11_ResolveForCarrier_ProjectileMeteor_ExcludesToolComponents()
        {
            // 资产（S05#1 projectile_meteor）：钝40 + 劈50 + 镐50 + 火120
            TrueBodyDamageVector asset = V(blunt: 40f, chop: 50f, pickaxe: 50f, fire: 120f);
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.ResolveForCarrier(in asset, 160f, "S05", "projectile_meteor(Clone)");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("fire", s.MainType);
            Assert.Equal(40f, s.Damage.Blunt, 3);
            Assert.Equal(120f, s.Damage.Fire, 3);
            Assert.Equal(0f, s.Damage.Chop);     // Boss 载体工具分量恒 0（T-B04）
            Assert.Equal(0f, s.Damage.Pickaxe);
            Assert.Equal(160.0, s.Damage.SumAll(), 3);

            // 对照旧入口 Resolve（B2 砸地口径 includeToolComponents: true）⇒ 劈/镐参与比例，结果不同
            TrueBodyDamageSplit legacy = BeastGroundslamAoeRules.Resolve(in asset, 160f, "S05");
            Assert.True(legacy.Damage.Chop > 0f);
            Assert.True(legacy.Damage.Pickaxe > 0f);
            Assert.Equal(160.0, legacy.Damage.SumAll(), 3);
        }

        [Fact]
        public void OB11_ResolveForCarrier_FissureWallOfFire_ExcludesToolComponents()
        {
            // S07#0 Fader_Fissure_AOE：劈40 + 镐40 + 火120 + 魂80 ⇒ 火/魂按 120:80
            TrueBodyDamageVector fissure = V(chop: 40f, pickaxe: 40f, fire: 120f, spirit: 80f);
            TrueBodyDamageSplit f = BeastGroundslamAoeRules.ResolveForCarrier(in fissure, 200f, "S07", "Fader_Fissure_AOE(Clone)");
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, f.Kind);
            Assert.Equal("fire", f.MainType);
            Assert.Equal(120f, f.Damage.Fire, 3);
            Assert.Equal(80f, f.Damage.Spirit, 3);
            Assert.Equal(0f, f.Damage.Chop);
            Assert.Equal(0f, f.Damage.Pickaxe);
            Assert.Equal(200.0, f.Damage.SumAll(), 3);

            // S07#8 Fader_WallOfFire_AOE：火80 + 魂80 + 劈30 + 镐30 ⇒ 火/魂各半
            TrueBodyDamageVector wall = V(fire: 80f, spirit: 80f, chop: 30f, pickaxe: 30f);
            TrueBodyDamageSplit w = BeastGroundslamAoeRules.ResolveForCarrier(in wall, 160f, "S07", "Fader_WallOfFire_AOE(Clone)");
            Assert.Equal("fire", w.MainType);
            Assert.Equal(80f, w.Damage.Fire, 3);
            Assert.Equal(80f, w.Damage.Spirit, 3);
            Assert.Equal(0f, w.Damage.Chop);
            Assert.Equal(0f, w.Damage.Pickaxe);
            Assert.Equal(160.0, w.Damage.SumAll(), 3);
        }

        [Fact]
        public void OB11_ResolveForCarrier_FlamebreathNovaSpikes_AndGroundslamKeepsTools()
        {
            // S07#5 Fader_Flamebreath_AOE：劈40 + 镐40 + 火60 ⇒ 去掉工具分量后只剩火 100%
            TrueBodyDamageVector breath = V(chop: 40f, pickaxe: 40f, fire: 60f);
            TrueBodyDamageSplit b = BeastGroundslamAoeRules.ResolveForCarrier(in breath, 90f, "S07", "Fader_Flamebreath_AOE(Clone)");
            Assert.Equal("fire", b.MainType);
            Assert.Equal(90f, b.Damage.Fire, 3);
            Assert.Equal(0f, b.Damage.Chop);
            Assert.Equal(0f, b.Damage.Pickaxe);
            Assert.Equal(90.0, b.Damage.SumAll(), 3);

            // S05#2 aoe_nova：火100 ⇒ 全火
            TrueBodyDamageSplit n = BeastGroundslamAoeRules.ResolveForCarrier(V(fire: 100f), 75f, "S05", "aoe_nova(Clone)");
            Assert.Equal("fire", n.MainType);
            Assert.Equal(75f, n.Damage.Fire, 3);
            Assert.Equal(75.0, n.Damage.SumAll(), 3);

            // S08#5 projectile_spikes_frozenking：钝100 + 劈100 + 镐100 + 冰100 ⇒ 钝/冰各半
            TrueBodyDamageVector spikes = V(blunt: 100f, chop: 100f, pickaxe: 100f, frost: 100f);
            TrueBodyDamageSplit sp = BeastGroundslamAoeRules.ResolveForCarrier(in spikes, 150f, "S08", "projectile_spikes_frozenking(Clone)");
            Assert.Equal("frost", sp.MainType);   // Q25：并列元素优先于物理（blunt100 == frost100 ⇒ frost）
            Assert.Equal(75f, sp.Damage.Blunt, 3);
            Assert.Equal(75f, sp.Damage.Frost, 3);
            Assert.Equal(0f, sp.Damage.Chop);
            Assert.Equal(0f, sp.Damage.Pickaxe);
            Assert.Equal(150.0, sp.Damage.SumAll(), 3);

            // B2 砸地 troll_groundslam_aoe：工具分量 true 保留（T-10 不动）⇒ 50 钝/50 劈/30 镐
            TrueBodyDamageVector slam = V(blunt: 50f, chop: 50f, pickaxe: 30f);
            Assert.True(BeastGroundslamAoeRules.UsesToolComponents("troll_groundslam_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.UsesToolComponents("aoe_nova(Clone)"));
            Assert.False(BeastGroundslamAoeRules.UsesToolComponents("projectile_meteor(Clone)"));
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.ResolveForCarrier(in slam, 130f, "B08", "troll_groundslam_aoe(Clone)");
            Assert.Equal(50f, s.Damage.Blunt, 3);
            Assert.Equal(50f, s.Damage.Chop, 3);
            Assert.Equal(30f, s.Damage.Pickaxe, 3);
            Assert.Equal(130.0, s.Damage.SumAll(), 3);
        }

        [Fact]
        public void OB11_ResolveForCarrier_RemainderAndZeroTotal()
        {
            // 非整除：projectile_meteor 资产（钝40+火120=160）总量 100 ⇒ 钝 25／火 75（余数归最大分量火）
            TrueBodyDamageVector meteor = V(blunt: 40f, chop: 50f, pickaxe: 50f, fire: 120f);
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.ResolveForCarrier(in meteor, 100f, "S05", "projectile_meteor(Clone)");
            Assert.Equal(25f, s.Damage.Blunt, 3);
            Assert.Equal(75f, s.Damage.Fire, 3);
            Assert.InRange(s.Damage.SumAll(), 100.0 - 1e-3, 100.0 + 1e-3);

            // 总量 ≤ 0 / NaN / ±Inf ⇒ 全 0（不产生负伤）
            foreach (float total in new[] { 0f, -10f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                TrueBodyDamageSplit z = BeastGroundslamAoeRules.ResolveForCarrier(in meteor, total, "S05", "projectile_meteor(Clone)");
                Assert.Equal(TrueBodyDamageSplitKind.Zero, z.Kind);
                Assert.Equal(0.0, z.Damage.SumAll(), 6);
                Assert.Equal(SoulWeaponRules.None, z.MainType);
            }
        }

        // ============================================================================================
        // 六、变异反例（内存替身）＋源码锁（OB-11）
        // ============================================================================================

        [Fact]
        public void OB11_Mutant_SubstringMatch_And_DropFlamebreathClause_And_DropList_AreCaught()
        {
            // 变异①：认实例改「含子串」⇒ projectile_meteor_fader 被误认（真规则 false）
            Func<string, bool> substringMatch = n => n != null && n.IndexOf("projectile_meteor", StringComparison.Ordinal) >= 0;
            Assert.True(substringMatch("projectile_meteor_fader(Clone)"));
            Assert.False(BeastGroundslamAoeRules.MatchesTakeoverCarrier("projectile_meteor_fader(Clone)"));

            // 变异②：Aoe 判别去掉「|| !useAttackSettings」只留 hitData==null ⇒ Flamebreath 漏接管（真规则 true）
            Func<bool, bool, string, bool, bool, bool> dropUseAttackSettings =
                (owner, active, name, hitNull, useAttack) => BeastGroundslamAoeRules.ShouldRewrite(owner, active, name) && hitNull;
            Assert.False(dropUseAttackSettings(true, true, "Fader_Flamebreath_AOE(Clone)", false, false));
            Assert.True(BeastGroundslamAoeRules.ShouldRewriteAoe(true, true, "Fader_Flamebreath_AOE(Clone)", false, false));

            // 变异③：Projectile 判别去掉 hitData==null ⇒ 工坊陨石弹（hitData≠null）被误改
            Func<bool, bool, string, bool, bool> dropHitDataCheck =
                (owner, active, name, hitNull) => BeastGroundslamAoeRules.ShouldRewrite(owner, active, name);
            Assert.True(dropHitDataCheck(true, true, "projectile_meteor(Clone)", false));
            Assert.False(BeastGroundslamAoeRules.ShouldRewriteProjectile(true, true, "projectile_meteor(Clone)", false));

            // 变异④：去名单成员（如 aoe_nova 不在表）⇒ 该载体不接管（真规则 true）
            Func<bool, bool, string, bool> dropNovaFromList = (owner, active, name) =>
                owner && active && name != null && name.IndexOf("Fader_Fissure_AOE", StringComparison.Ordinal) >= 0;
            Assert.False(dropNovaFromList(true, true, "aoe_nova(Clone)"));
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, "aoe_nova(Clone)"));
        }

        [Fact]
        public void OB11_SourceLock_Core_HasEightNameTable_ExactMatching_Discriminants_NoCatch()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRuleRel));

            Assert.Contains("public static readonly string[] TakeoverCarrierNames", core, StringComparison.Ordinal);
            foreach (string name in BossCarriers)
            {
                Assert.Contains("\"" + name + "\"", core, StringComparison.Ordinal);
            }
            Assert.Contains("\"" + BeastGroundslamAoeRules.AoePrefabName + "\"", core, StringComparison.Ordinal);
            // B17 冰霜巨魔砸地生成物（B17 缺口补）：const 字面量 ＋ 进名单 ＋ 工具分量同 B08 砸地
            Assert.Contains("public const string TrollFrostAoePrefabName = \"trollsnow_groundslam_aoe\";", core, StringComparison.Ordinal);
            Assert.Contains("TrollFrostAoePrefabName,", core, StringComparison.Ordinal);
            Assert.Contains("return MatchesGroundslamAoe(gameObjectName) || MatchesTrollFrostGroundslamAoe(gameObjectName);", core, StringComparison.Ordinal);
            Assert.Contains("public static bool MatchesTrollFrostGroundslamAoe(string gameObjectName)", core, StringComparison.Ordinal);
            // 精确匹配：禁含子串（无 IndexOf）；
            Assert.DoesNotContain("IndexOf(", core, StringComparison.Ordinal);
            Assert.Contains("StringComparison.Ordinal", core, StringComparison.Ordinal);
            // 守卫结构（三条件）＋T-B09 判别
            Assert.Contains("return ownerIsLocalPlayer && trueBodyActive && MatchesTakeoverCarrier(gameObjectName);", core, StringComparison.Ordinal);
            Assert.Contains("return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName) && hitDataIsNull;", core, StringComparison.Ordinal);
            Assert.Contains("return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName) && (hitDataIsNull || !useAttackSettings);", core, StringComparison.Ordinal);
            // T-B04：按载体口径（砸地 true 保留／Boss 载体 false）
            Assert.Contains("includeToolComponents: UsesToolComponents(gameObjectName)", core, StringComparison.Ordinal);
            Assert.Contains("public static bool UsesToolComponents(string gameObjectName)", core, StringComparison.Ordinal);
            Assert.Contains("includeToolComponents: true)", core, StringComparison.Ordinal);
            // 纯 Core：零 Unity / 零 Harmony / 零 catch
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            Assert.DoesNotContain("HarmonyLib", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
        }

        [Fact]
        public void OB11_SourceLock_Patch_HasBothSetupPostfixes_GuardsBeforeWrite_NoCatch()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // 两条 Setup Postfix 都是六参重载（反编译 Aoe.cs:517 / Projectile.cs:408）
            Assert.Contains("[HarmonyPatch(typeof(Aoe), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Contains("[HarmonyPatch(typeof(Projectile), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Equal(2, CountOf(patch, "typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)"));
            Assert.Contains("private static void Postfix(Aoe __instance, Character owner, HitData hitData)", patch, StringComparison.Ordinal);
            Assert.Contains("private static void Postfix(Projectile __instance, Character owner, HitData hitData)", patch, StringComparison.Ordinal);

            // 守卫三条件＋判别调用（Core 单源）：
            const string aoeGuard = "BeastGroundslamAoeRules.ShouldRewriteAoe(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null, __instance.m_useAttackSettings)";
            const string projGuard = "BeastGroundslamAoeRules.ShouldRewriteProjectile(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null)";
            Assert.Contains(aoeGuard, patch, StringComparison.Ordinal);
            Assert.Contains(projGuard, patch, StringComparison.Ordinal);
            Assert.Equal(2, CountOf(patch, "owner == Player.m_localPlayer"));
            Assert.Equal(2, CountOf(patch, "TrueBodyInput.IsActive"));

            // 守卫都必须早于对应写回（防「先写后守」）
            int aoeGuardAt = patch.IndexOf("ShouldRewriteAoe(", StringComparison.Ordinal);
            int projGuardAt = patch.IndexOf("ShouldRewriteProjectile(", StringComparison.Ordinal);
            int firstWrite = patch.IndexOf("__instance.m_damage = rewritten;", StringComparison.Ordinal);
            int secondWrite = patch.LastIndexOf("__instance.m_damage = rewritten;", StringComparison.Ordinal);
            Assert.True(aoeGuardAt >= 0 && projGuardAt >= 0 && firstWrite >= 0 && secondWrite > firstWrite);
            Assert.True(aoeGuardAt < firstWrite, "Aoe 守卫必须早于写回");
            Assert.True(projGuardAt < secondWrite, "Projectile 守卫必须早于写回");

            // 单源换算：爪伤公式 1 处、B6 分配入口 1 处、12 分量转换 1 处
            Assert.Equal(1, CountOf(patch, "TrueBodyAttackDamage("));
            Assert.Equal(1, CountOf(patch, "BeastGroundslamAoeRules.ResolveForCarrier("));
            Assert.Equal(1, CountOf(patch, "SkillSystem.ToDamageTypes("));
            Assert.Contains("BeastAttackRuntime.TrueBodyBonusPctHandledDownstream);", patch, StringComparison.Ordinal);

            // 零 catch、不改原版其它字段（m_useAttackSettings 只读不写）、宿主零名单字面量
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_useAttackSettings =", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_useAttackSettings=", patch, StringComparison.Ordinal);
            Assert.Contains("__instance.m_useAttackSettings", patch, StringComparison.Ordinal);
            foreach (string name in BossCarriers)
            {
                Assert.DoesNotContain("\"" + name + "\"", patch, StringComparison.Ordinal);
            }
            Assert.DoesNotContain("\"" + BeastGroundslamAoeRules.AoePrefabName + "\"", patch, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadFile(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }
    }
}
