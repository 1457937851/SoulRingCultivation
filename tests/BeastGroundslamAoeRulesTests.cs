using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B2 · 巨魔砸地「接」（口径卡 P1/K13、T-10；规格 v2.2 §2.13 / §6.1 O-21）离线锁。
    ///
    /// <para>锁两块：① Core 纯规则 `BeastGroundslamAoeRules` 的三条件守卫（本地玩家 ∧ 真身激活 ∧ 认实例）
    /// 与复用 B6 `TrueBodyDamageSplitRules`（资产 50 钝 / 50 劈 / 30 镐，`includeToolComponents: true`）
    /// 的换算真值表；② 宿主补丁 `src/BeastGroundslamAoePatch.cs` 的挂点／门条件／单源公式／零 catch 源码锁。</para>
    /// <para>★认实例防误伤生死线：S05 火焰新星 `aoe_nova`（Boss 技能）、法杖霜球 `staff_FrostOrbs_aoe`、
    /// S03 毒雾 `bonemass_aoe` 这三处出手者也是本地玩家且同样走 `Aoe.Setup` ⇒ 去掉实例判据必红。</para>
    /// <para>变异反例（去实例判据 ⇒ S05 新星被误改必红／去真身激活守卫必红／去本地玩家守卫必红）：
    /// 内存替身在 <see cref="O21_Mutant_DropEachGuard_IsCaughtByTruthTable"/>；
    /// 真改源码实跑记录见 `.scratch/mp-a13-keys/build-report-b2.md`。</para>
    /// <para>实际数值效果与联机副作用只能端内验（G-06 / H-18），本文件不冒充已验。</para>
    /// </summary>
    public sealed class BeastGroundslamAoeRulesTests
    {
        private const string CoreRuleRel = "src/Core/BeastGroundslamAoeRules.cs";
        private const string PatchRel = "src/BeastGroundslamAoePatch.cs";

        // 资产第一手事实（UnityPy：troll_groundslam_aoe 的 Aoe.m_damage）：50 钝 + 50 劈 + 30 镐
        private static TrueBodyDamageVector GroundslamAsset()
        {
            return new TrueBodyDamageVector(0f, 50f, 0f, 0f, 50f, 30f, 0f, 0f, 0f, 0f, 0f, 0f);
        }

        private static TrueBodyDamageVector V(
            float blunt = 0f, float slash = 0f, float pierce = 0f, float fire = 0f, float frost = 0f,
            float poison = 0f, float lightning = 0f, float spirit = 0f, float chop = 0f, float pickaxe = 0f,
            float damage = 0f, float nonPlayer = 0f)
        {
            return new TrueBodyDamageVector(damage, blunt, slash, pierce, chop, pickaxe, fire, frost, lightning,
                poison, spirit, nonPlayer);
        }

        private static string GroundslamCloneName()
        {
            // Unity Object.Instantiate(prefab) 的克隆名形如 "<prefab>(Clone)"
            return BeastGroundslamAoeRules.AoePrefabName + "(Clone)";
        }

        // ============================================================================================
        // 一、O-21 门条件真值表（三条件：本地玩家 ∧ 真身激活 ∧ 认实例）
        // ============================================================================================

        [Fact]
        public void O21_Guard_AllThreeTrue_RecognizesGroundslamClone()
        {
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, GroundslamCloneName()));
            // 裸 prefab 名（不带 Clone 后缀）也认（去 (Clone) 后 Ordinal 相等，BA3 T-B09 精确匹配）
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, BeastGroundslamAoeRules.AoePrefabName));
            Assert.True(BeastGroundslamAoeRules.MatchesGroundslamAoe("troll_groundslam_aoe(Clone)"));
            // ★T-B09 作废含子串语义：前后缀不再命中（精确 prefab 名）
            Assert.False(BeastGroundslamAoeRules.MatchesGroundslamAoe("prefix_troll_groundslam_aoe_suffix"));
            Assert.Equal("troll_groundslam_aoe", BeastGroundslamAoeRules.AoePrefabName);
        }

        [Fact]
        public void O21_Guard_RejectsNonLocalPlayerOwner()
        {
            // 原版怪物自己挥砸地：owner 是怪物（不是 Player.m_localPlayer）⇒ 门不进，原版怪物伤害原样
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(false, true, GroundslamCloneName()));
        }

        [Fact]
        public void O21_Guard_RejectsTrueBodyInactive()
        {
            // 非真身期（普通玩家/附体/器武魂）拿到同款 Aoe 也不改
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, false, GroundslamCloneName()));
        }

        [Fact]
        public void O21_Guard_RejectsNonCarrierInstances_And_AcceptsTakeoverCarriers()
        {
            // ★BA3（M-B2）：S05 火焰新星 aoe_nova 进入接管名单（6 Boss 载体＋砸地）⇒ 原反例反转为 true。
            Assert.True(BeastGroundslamAoeRules.ShouldRewrite(true, true, VanillaNovaRules.PrefabName + "(Clone)"));
            // 非名单成员一律仍不认（防误伤生死线）：
            // ① 法杖霜球（SkillSystem 注释记载的原版 staff_FrostOrbs_aoe）
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, "staff_FrostOrbs_aoe(Clone)"));
            // ② S03 毒雾（VanillaAoeCloudRuntime 的 bonemass_aoe，useAttackSettings=1 本就吃武器）
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, VanillaAoeCloudRules.PrefabName + "(Clone)"));
            // ③ 砸地武器 prefab 名 troll_groundslam 少 _aoe 后缀 ⇒ 不误认
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, "troll_groundslam(Clone)"));
            // ④ ★T-B09 含子串防误认：projectile_meteor_fader 不因含 projectile_meteor 命中（K-B13 甲已剔出轮播）
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, "projectile_meteor_fader(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, "projectile_meteor_fader"));
            // ⑤ 大小写敏感（ordinal）、空/ null 一律不认
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, "TROLL_GROUNDSLAM_AOE(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, ""));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, null));
        }

        [Fact]
        public void O21_Mutant_DropEachGuard_IsCaughtByTruthTable()
        {
            // —— 变异体（内存替身）各自去掉一条守卫，模拟真改源码后的错误行为 ——
            Func<bool, bool, string, bool> dropInstance = (owner, active, name) => owner && active;
            Func<bool, bool, string, bool> dropTrueBody = (owner, active, name) => owner && BeastGroundslamAoeRules.MatchesGroundslamAoe(name);
            Func<bool, bool, string, bool> dropOwner = (owner, active, name) => active && BeastGroundslamAoeRules.MatchesGroundslamAoe(name);

            // ★BA3（M-B2 撞锁同步）：改靶霜球（S05 新星已是名单成员，不再作反例）
            string frostOrbs = "staff_FrostOrbs_aoe(Clone)";
            // 去实例判据 ⇒ 法杖霜球会被误改（变异体 true，真规则 false）⇒ 必红
            Assert.True(dropInstance(true, true, frostOrbs));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, true, frostOrbs));
            // 去真身激活守卫 ⇒ 非真身期同款 Aoe 被改 ⇒ 必红
            Assert.True(dropTrueBody(true, false, GroundslamCloneName()));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(true, false, GroundslamCloneName()));
            // 去本地玩家守卫 ⇒ 原版怪物自己砸地被改 ⇒ 必红
            Assert.True(dropOwner(false, true, GroundslamCloneName()));
            Assert.False(BeastGroundslamAoeRules.ShouldRewrite(false, true, GroundslamCloneName()));
        }

        // ============================================================================================
        // 二、O-21 换算真值表（复用 B6 TrueBodyDamageSplitRules，includeToolComponents: true）
        // ============================================================================================

        [Fact]
        public void O21_Resolve_Asset50_50_30_ProportionalWithToolComponents()
        {
            // 总量 130 与资产和 130 同值 ⇒ 份额 50 钝 / 50 劈 / 30 镐（三项按资产比例全留，T-10）
            TrueBodyDamageVector asset = GroundslamAsset();
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.Resolve(in asset, 130f, "B08");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("blunt", s.MainType);
            Assert.Equal(50f, s.Damage.Blunt, 3);
            Assert.Equal(50f, s.Damage.Chop, 3);
            Assert.Equal(30f, s.Damage.Pickaxe, 3);
            Assert.Equal(0f, s.Damage.Slash);
            Assert.Equal(0f, s.Damage.Pierce);
            Assert.Equal(0f, s.Damage.Fire);
            Assert.Equal(0f, s.Damage.Frost);
            Assert.Equal(0f, s.Damage.Poison);
            Assert.Equal(0f, s.Damage.Lightning);
            Assert.Equal(0f, s.Damage.Spirit);
            Assert.Equal(0f, s.Damage.Damage);
            Assert.Equal(0f, s.Damage.NonPlayer);
            Assert.Equal(130.0, s.Damage.SumAll(), 3);

            // 对照 B6 默认（工具分量不参与）⇒ 劈/镐归 0，两项结果不同，证明 B2 真的开了 includeToolComponents
            TrueBodyDamageSplit b6Default = TrueBodyDamageSplitRules.Resolve(in asset, 130f, "blunt", false);
            Assert.Equal(0f, b6Default.Damage.Chop);
            Assert.Equal(0f, b6Default.Damage.Pickaxe);
        }

        [Fact]
        public void O21_Resolve_NonDivisibleTotal_RemainderGoesToLargest_SumEqualsTotal()
        {
            // 总量 100（与 130 不同值）：钝/劈/镐 = 38.4615 / 38.4615 / 23.0769（各项之和恰为 100）
            TrueBodyDamageVector asset = GroundslamAsset();
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.Resolve(in asset, 100f, "B08");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("blunt", s.MainType);
            float chop = 100f * (50f / 130f);
            float pickaxe = 100f * (30f / 130f);
            Assert.Equal(chop, s.Damage.Chop, 3);
            Assert.Equal(pickaxe, s.Damage.Pickaxe, 3);
            // 浮点余数归最大分量：最大分量（钝）份额 = 总量 − 其余已分配之和（float 级逐位相等）
            Assert.Equal(100f - (chop + pickaxe), s.Damage.Blunt, 5);
            Assert.InRange(s.Damage.SumAll(), 100.0 - 1e-3, 100.0 + 1e-3);
            // 钝与劈资产同值（50 vs 50）⇒ 分配后两者份额在 float 精度内同档（钝吃余数，不严格大于）
            Assert.InRange(s.Damage.Blunt - s.Damage.Chop, -1e-3f, 1e-3f);
            Assert.True(s.Damage.Chop > s.Damage.Pickaxe);
        }

        [Fact]
        public void O21_Resolve_ZeroOrNegativeOrNonFiniteTotal_ReturnsZero()
        {
            TrueBodyDamageVector asset = GroundslamAsset();
            foreach (float total in new[] { 0f, -50f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                TrueBodyDamageSplit s = BeastGroundslamAoeRules.Resolve(in asset, total, "B08");
                Assert.Equal(TrueBodyDamageSplitKind.Zero, s.Kind);
                Assert.Equal(0.0, s.Damage.SumAll(), 6);
                Assert.Equal(SoulWeaponRules.None, s.MainType);
            }
        }

        [Fact]
        public void O21_Resolve_AllZeroAsset_FallsBackToSoulClawType()
        {
            // 资产全 0（现网砸地不会发生，防被换型后兜底）：回落该兽爪击类型（单源 ResolveDamageType）
            TrueBodyDamageVector zero = TrueBodyDamageVector.Zero;
            string expectedType = BeastFormRules.ClawDamageType("B08");
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.Resolve(in zero, 80f, "B08");
            Assert.Equal(TrueBodyDamageSplitKind.FallbackSingleType, s.Kind);
            Assert.Equal(expectedType, s.MainType);
            Assert.Equal(80.0, s.Damage.SumAll(), 4);
            Assert.Equal(80f, s.Damage.Blunt, 4);   // B08 山岳巨魔爪击类型 = 钝
        }

        [Fact]
        public void O21_Resolve_SanitizesNegativeAndNonFiniteAssetComponents()
        {
            // 负值 / NaN / ±Inf 资产分量按 0 计（不参与比例、不倒扣）
            var asset = V(blunt: -10f, chop: float.NaN, pickaxe: float.PositiveInfinity, slash: 40f);
            TrueBodyDamageSplit s = BeastGroundslamAoeRules.Resolve(in asset, 90f, "B08");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("slash", s.MainType);
            Assert.Equal(90f, s.Damage.Slash, 4);
            Assert.Equal(0f, s.Damage.Blunt);
            Assert.Equal(0f, s.Damage.Chop);
            Assert.Equal(0f, s.Damage.Pickaxe);
            Assert.Equal(90.0, s.Damage.SumAll(), 4);
        }

        [Fact]
        public void O21_Resolve_MainType_LargestComponent_ToolCanWinWhenStrictlyLarger()
        {
            // 50 钝 vs 50 劈 同值 ⇒ 主类型让战斗分量（钝）；劈严格更大时（100>10）主类型 = chop
            TrueBodyDamageVector tie = GroundslamAsset();
            Assert.Equal("blunt", BeastGroundslamAoeRules.Resolve(in tie, 50f, "B08").MainType);

            var chopHeavy = V(blunt: 10f, chop: 100f, pickaxe: 0f);
            Assert.Equal("chop", BeastGroundslamAoeRules.Resolve(in chopHeavy, 110f, "B08").MainType);
        }

        // ============================================================================================
        // 三、宿主源码锁（补丁存在 / 门条件 / 单源公式 / 零 catch）
        // ============================================================================================

        [Fact]
        public void SourceLock_O21_PatchTargetsAoeSetupPostfix_WithThreeGuards()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // 挂点：Aoe.Setup 六参重载 Postfix（反编译 Aoe.cs:517）
            Assert.Contains("[HarmonyPatch(typeof(Aoe), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Contains("typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)", patch, StringComparison.Ordinal);
            Assert.Contains("private static void Postfix(Aoe __instance, Character owner, HitData hitData)", patch, StringComparison.Ordinal);
            // ★BA3：新增 Projectile.Setup Postfix（同守卫＋同 Resolve）
            Assert.Contains("[HarmonyPatch(typeof(Projectile), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Contains("private static void Postfix(Projectile __instance, Character owner, HitData hitData)", patch, StringComparison.Ordinal);
            // 门条件三输入都在宿主接线（判据本体在 Core ShouldRewrite* 单源）：
            Assert.Contains("owner == Player.m_localPlayer", patch, StringComparison.Ordinal);
            Assert.Contains("TrueBodyInput.IsActive", patch, StringComparison.Ordinal);
            Assert.Contains("BeastGroundslamAoeRules.ShouldRewriteAoe(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null, __instance.m_useAttackSettings)", patch, StringComparison.Ordinal);
            Assert.Contains("BeastGroundslamAoeRules.ShouldRewriteProjectile(owner == Player.m_localPlayer, TrueBodyInput.IsActive, carrierName, hitData == null)", patch, StringComparison.Ordinal);
            Assert.Contains("__instance.gameObject.name", patch, StringComparison.Ordinal);
            // 守卫必须早于写 m_damage（否则等于没守门）
            int guard = patch.IndexOf("ShouldRewriteAoe(", StringComparison.Ordinal);
            int write = patch.IndexOf("__instance.m_damage = rewritten;", StringComparison.Ordinal);
            Assert.True(guard >= 0, "缺门条件调用");
            Assert.True(write > guard, "必须先过三条件守卫再写 __instance.m_damage");
            // 总量走 ApplyOurDamage 同一爪伤公式单源＋零值哨兵（真身增伤由下游乘区负责）
            Assert.Contains("TrueBodyAttackDamageRules.TrueBodyAttackDamage(", patch, StringComparison.Ordinal);
            Assert.Contains("BeastAttackRuntime.TrueBodyBonusPctHandledDownstream);", patch, StringComparison.Ordinal);
            // 分配走 B2 Core 入口（内部复用 B6 TrueBodyDamageSplitRules），写回走 12 分量单源转换
            Assert.Contains("BeastGroundslamAoeRules.ResolveForCarrier(in asset, total, soul.SoulId, carrierName)", patch, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.ToDamageTypes(split.Damage)", patch, StringComparison.Ordinal);
            // 认实例 prefab 名是 Core 单源常量，宿主不得另抄字面量
            Assert.DoesNotContain("\"troll_groundslam_aoe\"", patch, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_O21_Patch_HasNoSecondFormula_NoCatch_NoVanillaFieldTampering()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // 禁第二份爪伤公式（12f / 0.8f / 4f / 0.5f 内联常数一个都不许出现），公式调用恰 1 处
            Assert.DoesNotContain("0.8f", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("12f + ", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("* 4f", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("0.5f", patch, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(patch, "TrueBodyAttackDamage("));
            Assert.Equal(1, CountOf(patch, "BeastGroundslamAoeRules.ResolveForCarrier("));
            // 禁第二份比例/余数/回落判据（含“取最大分量”判据）
            Assert.DoesNotContain("MainDamageType(", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("ResolveDamageType(", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("/ 130", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("50f", patch, StringComparison.Ordinal);
            // Gate b：零新增 catch（本文件一个 catch 都不许有）
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
            // 不改原版 Aoe/Projectile 的其它字段（只改 m_damage；形状/过滤/半径全归原版）
            // ★BA3：m_useAttackSettings 只读不写（固定伤害判别要读它；禁赋值）
            Assert.DoesNotContain("m_useAttackSettings =", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_useAttackSettings=", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_hitProps", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_hitCharacters", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_radius", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_spawnOnHit", patch, StringComparison.Ordinal);
            // 只写 __instance.m_damage（BA3：Aoe＋Projectile 两条 Postfix 各一处，共 2 处；禁写武器/共享件/资产）
            Assert.Equal(2, CountOf(patch, "__instance.m_damage ="));
        }

        [Fact]
        public void SourceLock_O21_CoreRule_ReusesB6SplitRules_ToolComponentsTrue_NoCatch()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRuleRel));

            Assert.Contains("public const string AoePrefabName = \"troll_groundslam_aoe\";", core, StringComparison.Ordinal);
            // 复用 B6 分配器：B2 砸地 includeToolComponents: true（T-10 保留劈/镐分量）
            Assert.Contains("TrueBodyDamageSplitRules.Resolve(in asset, totalDamage, fallbackType, includeToolComponents: true)", core, StringComparison.Ordinal);
            // ★BA3：按载体口径入口（Boss 载体 false／砸地 true，T-B04）
            Assert.Contains("includeToolComponents: UsesToolComponents(gameObjectName)", core, StringComparison.Ordinal);
            Assert.Contains("TrueBodyDamageSplitRules.MainDamageType(in asset)", core, StringComparison.Ordinal);
            Assert.Contains("TrueBodyAttackDamageRules.ResolveDamageType(mainType, soulId)", core, StringComparison.Ordinal);
            // 禁在 Core 规则里另抄比例/余数算术或第二份爪伤公式（全部委托既有单源）
            Assert.DoesNotContain("0.8f", core, StringComparison.Ordinal);
            Assert.DoesNotContain("12f", core, StringComparison.Ordinal);
            Assert.DoesNotContain("/ 130", core, StringComparison.Ordinal);
            // 纯 Core：零 Unity / 零 BepInEx / 零 try-catch
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            Assert.DoesNotContain("Mathf.", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
            Assert.DoesNotContain("HarmonyLib", core, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_O21_AoePatchUniqueInRepo_AndCombatPatchesUntouched()
        {
            // 全仓打在原版 Aoe 上的补丁恰 1 处，且就在本单新文件（防将来第二处重复补丁）
            int aoePatchCount = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                aoePatchCount += CountOf(SourceLockKit.StripComments(text), "[HarmonyPatch(typeof(Aoe)");
            }
            Assert.Equal(1, aoePatchCount);
            Assert.Contains("[HarmonyPatch(typeof(Aoe), \"Setup\"", SourceLockKit.StripComments(ReadFile(PatchRel)), StringComparison.Ordinal);

            // 不碰 CombatPatches 既有补丁链：它不该出现砸地/Aoe 相关改动
            string combat = SourceLockKit.StripComments(ReadFile("src/CombatPatches.cs"));
            Assert.DoesNotContain("troll_groundslam", combat, StringComparison.Ordinal);
            Assert.DoesNotContain("typeof(Aoe)", combat, StringComparison.Ordinal);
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
