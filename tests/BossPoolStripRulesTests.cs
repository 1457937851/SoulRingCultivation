using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身重做 BA4 · 池路径剥 m_spawnOnHit（规格 v1.1 §2.2.5 · K-B10 · 取证 C.3）离线锁（OB-12）。
    ///
    /// <para>锁五块：① 白名单单源（BA1 `BossPoolStripWhitelist` 快照：`SeekerQueen_projectile_spit`
    /// ＋ B17 投掷补的 `trollsnow_throw_projectile`）＋③豁免联动（BA1 `IsStripPending` / `Classify` 留池
    /// 与本单剥离用**同一份白名单**）＋⑥持久生成剥离豁免（B17 投掷）；
    /// ② 三门控真值表（`owner==本地玩家` ∧ `真身激活` ∧ `弹体名∈白名单`，缺一不可）；
    /// ③ 变异反例（去 owner 门 / 去真身门 / 去名门 / 白名单扩到别弹体 / 去 `m_spawnOnHit = null` 赋值）；
    /// ④ 宿主 `Projectile.Setup` Prefix 源码锁（六参重载／Setup 之前剥／零 catch／不碰其它字段／宿主零字面量）；
    /// ⑤ S06 槽5 no-op 核实守卫（槽5 键仍是 `S06_volley`，真正 no-op 归 BA5 的 RetiresKey；本单只登记＋
    /// 锁住「池路径剥离不依赖 QueenSpitRuntime」独立生效）。</para>
    /// </summary>
    public sealed class BossPoolStripRulesTests
    {
        private const string CoreRuleRel = "src/Core/BossPoolStripRules.cs";
        private const string PatchRel = "src/BossPoolStripPatch.cs";
        private const string WhitelistCoreRel = "src/Core/BossPoolCarouselExclusions.cs";

        private const string SpitPrefab = "SeekerQueen_projectile_spit";

        /// <summary>B17 冰霜巨魔投掷弹体（B17 缺口补：命中生成持久雪松原木被 ⑥ 剔 ⇒ 加入剥离白名单保留投掷招）。</summary>
        private const string TrollFrostThrowPrefab = "trollsnow_throw_projectile";

        /// <summary>不在白名单的「别处/别条」弹体名（必须一律不被剥；白名单扩到它们 ⇒ 本文件必红）。</summary>
        private static readonly string[] NonWhitelistProjectiles =
        {
            "bonemass_throw_projectile",     // S03#2 投掷（K-B11 池剔除，不剥）
            "Fader_Roar_Projectile",         // S07#7/#11 咆哮（K-B12 池剔除，不剥）
            "gjall_egg_projectile",          // 兽池 B20#1 产卵（仍按 ③ 剔，不剥）
            "projectile_meteor",             // S05#1 陨石载体
            "projectile_beam",               // S05#3 火焰光束
            "staff_FrostOrbs",               // 法杖普攻弹（工坊/原版使用点）
        };

        // ============================================================================================
        // 一、白名单单源（BA1 BossPoolStripWhitelist）＋③豁免联动
        // ============================================================================================

        [Fact]
        public void OB12_白名单快照_酸液弹与B17投掷弹两条_裸名与Clone均可剥()
        {
            // 表本体快照（2 条：BA1 酸液弹 ＋ B17 投掷补的 trollsnow_throw_projectile；字面量仍只在此表）
            Assert.Equal(2, BossPoolStripWhitelist.Count);
            Assert.Equal(SpitPrefab, BossPoolStripWhitelist.Names[0]);
            Assert.Equal(TrollFrostThrowPrefab, BossPoolStripWhitelist.Names[1]);
            Assert.True(BossPoolStripWhitelist.Contains(TrollFrostThrowPrefab));
            Assert.True(BossPoolStripWhitelist.Contains(TrollFrostThrowPrefab + "(Clone)"));
            Assert.False(BossPoolStripWhitelist.Contains("PineTree_Snow_log_half_frost_troll"));

            // 白名单内 ⇒ 三门控全真时判剥（裸名 + Unity 克隆后缀）
            Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, SpitPrefab));
            Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, SpitPrefab + "(Clone)"));

            // 白名单对每一条成员都成立（防将来加条目漏接线）
            foreach (string name in BossPoolStripWhitelist.Names)
            {
                Assert.True(BossPoolStripWhitelist.Contains(name));
                Assert.True(BossPoolStripWhitelist.Contains(name + "(Clone)"));
                Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, name));
                Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, name + "(Clone)"));
            }
        }

        [Fact]
        public void OB12_白名单外弹体一律不剥_防误剥工坊与别处弹体()
        {
            foreach (string name in NonWhitelistProjectiles)
            {
                Assert.False(BossPoolStripWhitelist.Contains(name), "白名单不得含别处弹体: " + name);
                Assert.False(BossPoolStripWhitelist.Contains(name + "(Clone)"), "白名单不得含别处弹体(Clone): " + name);
                Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, name), "别处弹体不得被剥: " + name);
                Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, name + "(Clone)"), "别处弹体(Clone)不得被剥: " + name);
            }

            // 精确匹配（禁含子串）：前后缀/近名/大小写/空/null 一律不认
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, SpitPrefab + "_extra"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "x" + SpitPrefab));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, SpitPrefab + "(Clone)extra"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "seekerqueen_projectile_spit"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, ""));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, null));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "(Clone)"));
        }

        [Fact]
        public void OB12_StripExemptionLink_BA1留池判定与本单剥离共用同一份白名单()
        {
            // BA1 判据：白名单弹体在 ③ 下豁免留池，IsStripPending=true（「剥离待接线」）
            var spitFacts = BeastAttackPoolFacts.Basic(
                MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility);
            spitFacts.ProjectilePrefabName = SpitPrefab;
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(spitFacts));
            Assert.True(BeastAttackPoolFilterRules.IsStripPending(spitFacts));

            // BA1 与本单认的是同一白名单（同一个 Contains 闭环：BA1 豁免 ⇔ 本单剥离，不得一边有一边无）
            foreach (string name in BossPoolStripWhitelist.Names)
            {
                var f = BeastAttackPoolFacts.Basic(
                    MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility);
                f.ProjectilePrefabName = name;
                Assert.Equal(BossPoolStripWhitelist.Contains(name), BeastAttackPoolFilterRules.IsStripPending(f));
                Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(f));
                Assert.Equal(BossPoolStripWhitelist.Contains(name), BossPoolStripRules.ShouldStripOnHit(true, true, name));
            }

            // 非白名单仍按 ③ 剔（S03#2 投掷 / S07 咆哮 / 兽池 B20#1 产卵，兽池 55 不变）
            foreach (string name in new[] { "bonemass_throw_projectile", "Fader_Roar_Projectile", "gjall_egg_projectile" })
            {
                var f = BeastAttackPoolFacts.Basic(
                    MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.SpawnAbility);
                f.ProjectilePrefabName = name;
                Assert.Equal(BeastAttackPoolVerdict.SummonOnHit, BeastAttackPoolFilterRules.Classify(f));
                Assert.False(BeastAttackPoolFilterRules.IsStripPending(f));
                Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, name));
            }
        }

        [Fact]
        public void OB12_持久生成剥离豁免_B17投掷弹留池_去白名单条目回剔()
        {
            // B17 投掷（第一手资产：弹体 m_spawnOnHit → PineTree_Snow_log_half_frost_troll，ZNetView.persistent=1）
            // 事实喂进 Core 判据：命中生成类别 Other（原木无 SpawnAbility）＋直接靶持久＋弹体在剥离白名单
            // ⇒ ⑥ 豁免留池（剥离后不再生成原木）。
            var throwFacts = BeastAttackPoolFacts.Basic(
                MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.Other);
            throwFacts.SpawnOnHitDirectPersistent = true;
            throwFacts.SpawnOnHitDirectName = "PineTree_Snow_log_half_frost_troll";
            throwFacts.ProjectilePrefabName = TrollFrostThrowPrefab;
            throwFacts.ProjectileRootKind = BeastAttackProjectileRootKind.Projectile;
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(throwFacts));
            Assert.False(BeastAttackPoolFilterRules.IsStripPending(throwFacts));   // ③ 标记只属于 SpawnAbility 类

            // (Clone) 后缀同样豁免
            var throwClone = BeastAttackPoolFacts.Basic(
                MonsterAttackKind.Projectile, false, BeastAttackSpawnOnHitKind.Other);
            throwClone.SpawnOnHitDirectPersistent = true;
            throwClone.SpawnOnHitDirectName = "PineTree_Snow_log_half_frost_troll";
            throwClone.ProjectilePrefabName = TrollFrostThrowPrefab + "(Clone)";
            Assert.Equal(BeastAttackPoolVerdict.Keep, BeastAttackPoolFilterRules.Classify(throwClone));

            // 变异反例（去剥离白名单条目 / 弹体名换成不在名单的弹体）⇒ ⑥ 判 PersistentOnHit（被剔）
            var noWhitelist = throwFacts;
            noWhitelist.ProjectilePrefabName = "troll_throw_projectile";
            Assert.Equal(BeastAttackPoolVerdict.PersistentOnHit, BeastAttackPoolFilterRules.Classify(noWhitelist));
            // 同一条持久原木在非白名单弹体上仍剔（豁免按弹体名，不按生成物名）
            Assert.False(BossPoolStripWhitelist.Contains("troll_throw_projectile"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "troll_throw_projectile"));
        }

        // ============================================================================================
        // 二、三门控真值表（owner ∧ 真身 ∧ prefab 名）
        // ============================================================================================

        [Theory]
        // —— 三门控全真 ⇒ 剥 ——
        [InlineData(true, true, SpitPrefab, true)]
        [InlineData(true, true, SpitPrefab + "(Clone)", true)]
        // —— 任一门为假 ⇒ 不剥（每条单独关一次，防「省掉某一条门」）——
        [InlineData(false, true, SpitPrefab, false)]        // ① 去 owner 门：非本地玩家（怪物/队友/远端）不剥
        [InlineData(true, false, SpitPrefab, false)]        // ② 去真身门：非真身期不剥
        [InlineData(true, true, "bonemass_throw_projectile", false)]      // ③ 去名门：白名单外不剥
        [InlineData(true, true, "Fader_Roar_Projectile", false)]
        [InlineData(true, true, "gjall_egg_projectile", false)]
        [InlineData(true, true, "", false)]
        [InlineData(true, true, null, false)]
        // 复门（多条同时为假仍是假）
        [InlineData(false, false, SpitPrefab, false)]
        [InlineData(false, true, "bonemass_throw_projectile", false)]
        [InlineData(true, false, "bonemass_throw_projectile", false)]
        [InlineData(false, false, "bonemass_throw_projectile", false)]
        public void OB12_三门控真值表(bool ownerIsLocalPlayer, bool trueBodyActive, string prefabName, bool expected)
        {
            Assert.Equal(expected, BossPoolStripRules.ShouldStripOnHit(ownerIsLocalPlayer, trueBodyActive, prefabName));
        }

        [Fact]
        public void OB12_三门控穷举_2x2x名字集_与独立口径逐组一致()
        {
            // 独立口径（不复用被测函数）：owner ∧ active ∧ (名 ∈ 白名单表 Names，去 (Clone) 后 Ordinal 相等)
            string[] names = new[]
            {
                SpitPrefab, SpitPrefab + "(Clone)", "bonemass_throw_projectile", "Fader_Roar_Projectile",
                "gjall_egg_projectile", SpitPrefab + "_extra", "", null,
            };
            int checkedCount = 0;
            foreach (bool owner in new[] { false, true })
            {
                foreach (bool active in new[] { false, true })
                {
                    foreach (string name in names)
                    {
                        bool expected = owner && active && InWhitelistByName(name);
                        Assert.True(expected == BossPoolStripRules.ShouldStripOnHit(owner, active, name),
                            "口径不符：owner=" + owner + " active=" + active + " name=" + (name ?? "<null>"));
                        checkedCount++;
                    }
                }
            }
            Assert.Equal(32, checkedCount);
        }

        private static bool InWhitelistByName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            string n = raw;
            const string clone = "(Clone)";
            if (n.EndsWith(clone, StringComparison.Ordinal)) n = n.Substring(0, n.Length - clone.Length);
            foreach (string member in BossPoolStripWhitelist.Names)
            {
                if (string.Equals(member, n, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 三、变异反例（内存替身：去掉任一门的「变异规则」必与真规则结论相反）
        // ============================================================================================

        [Fact]
        public void OB12_变异反例_去三门控任一条_真规则与变异结论相反()
        {
            // 变异①：去掉 owner 门（只判真身＋名字）⇒ 非本地玩家也会被判剥；真规则 false
            Func<bool, string, bool> dropOwner = (active, name) => active && BossPoolStripWhitelist.Contains(name);
            Assert.False(BossPoolStripRules.ShouldStripOnHit(false, true, SpitPrefab + "(Clone)"));
            Assert.True(dropOwner(true, SpitPrefab + "(Clone)"));

            // 变异②：去掉真身门（只判 owner＋名字）⇒ 非真身期也会被判剥；真规则 false
            Func<bool, string, bool> dropTrueBody = (owner, name) => owner && BossPoolStripWhitelist.Contains(name);
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, false, SpitPrefab + "(Clone)"));
            Assert.True(dropTrueBody(true, SpitPrefab + "(Clone)"));

            // 变异③：去掉 prefab 名门（只判 owner＋真身）⇒ 别处弹体也被判剥；真规则 false
            Func<bool, bool, bool> dropNameGate = (owner, active) => owner && active;
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "bonemass_throw_projectile"));
            Assert.True(dropNameGate(true, true));

            // 变异④：白名单扩到别处弹体（+ bonemass_throw_projectile + Fader_Roar_Projectile）⇒ 这些弹体被误剥；
            // 真白名单/真规则必须一律 false（工坊/别处弹体防误剥）
            string[] widened = { SpitPrefab, "bonemass_throw_projectile", "Fader_Roar_Projectile" };
            Func<string, bool> widenedContains = n => Array.IndexOf(widened, n) >= 0;
            Assert.True(widenedContains("bonemass_throw_projectile"));
            Assert.True(widenedContains("Fader_Roar_Projectile"));
            Assert.False(BossPoolStripWhitelist.Contains("bonemass_throw_projectile"));
            Assert.False(BossPoolStripWhitelist.Contains("Fader_Roar_Projectile"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "bonemass_throw_projectile"));
            Assert.False(BossPoolStripRules.ShouldStripOnHit(true, true, "Fader_Roar_Projectile"));
        }

        [Fact]
        public void OB12_变异反例_去m_spawnOnHit赋值_源码锁条件必须判假()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));
            Assert.True(PatchHasGuardedStripAssignment(patch), "真源码：门控之后必须有一句 __instance.m_spawnOnHit = null;");

            // 变异⑤：把赋值行删掉（只留门控判定、不真正剥）⇒ 同一把锁条件判假（测试必红）
            string mutant = patch.Replace("__instance.m_spawnOnHit = null;", "");
            Assert.False(PatchHasGuardedStripAssignment(mutant), "删掉赋值行的变异体必须被同一把锁判假");
        }

        /// <summary>源码锁条件本体：门控调用之后恰有一句 `__instance.m_spawnOnHit = null;`（变异体去掉赋值即假）。</summary>
        private static bool PatchHasGuardedStripAssignment(string strippedPatchCode)
        {
            int guardAt = strippedPatchCode.IndexOf("BossPoolStripRules.ShouldStripOnHit(", StringComparison.Ordinal);
            int writeAt = strippedPatchCode.IndexOf("__instance.m_spawnOnHit = null;", StringComparison.Ordinal);
            return guardAt >= 0 && writeAt > guardAt && CountOf(strippedPatchCode, "__instance.m_spawnOnHit = null;") == 1;
        }

        // ============================================================================================
        // 四、宿主源码锁（Projectile.Setup Prefix 六参重载／三门控 Core 单源／零 catch／零字面量）
        // ============================================================================================

        [Fact]
        public void OB12_SourceLock_Patch_SetupPrefix_ThreeGatesBeforeStrip_NoCatch()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // 挂点：Projectile.Setup 六参重载 Prefix（反编译 Projectile.cs:408）
            Assert.Contains("[HarmonyPatch(typeof(Projectile), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Contains(
                "typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)",
                patch, StringComparison.Ordinal);
            Assert.Contains("private static void Prefix(Projectile __instance, Character owner)", patch, StringComparison.Ordinal);

            // 三门控输入都在宿主接线、判据本体在 Core 单源（宿主不得另写 if 链）
            const string guard = "BossPoolStripRules.ShouldStripOnHit(owner == Player.m_localPlayer, TrueBodyInput.IsActive, prefabName)";
            Assert.Contains(guard, patch, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(patch, "owner == Player.m_localPlayer"));
            Assert.Equal(1, CountOf(patch, "TrueBodyInput.IsActive"));
            Assert.Equal(1, CountOf(patch, "BossPoolStripRules.ShouldStripOnHit("));
            Assert.Contains("__instance.gameObject.name", patch, StringComparison.Ordinal);

            // 守卫必须早于赋值（防「先剥后守」= 等于没守门）
            int guardAt = patch.IndexOf("ShouldStripOnHit(", StringComparison.Ordinal);
            int writeAt = patch.IndexOf("__instance.m_spawnOnHit = null;", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && writeAt > guardAt, "必须先过三门控再置 m_spawnOnHit = null");
            Assert.Equal(1, CountOf(patch, "m_spawnOnHit"));
            Assert.DoesNotContain("m_spawnOnHit = __instance", patch, StringComparison.Ordinal);

            // Gate b：零新增 catch（本文件一个 catch/try 都不许有）
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("try", patch, StringComparison.Ordinal);

            // 不改原版其它字段/不碰伤害：只写 m_spawnOnHit 一个字段
            Assert.DoesNotContain("m_damage", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_ttl", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_vel", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_useAttackSettings", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_onlySpawnedProjectilesDealDamage", patch, StringComparison.Ordinal);

            // 宿主零白名单字面量、零自造归一化（单源只认 Core BossPoolStripWhitelist/Contains）
            Assert.DoesNotContain("\"" + SpitPrefab + "\"", patch, StringComparison.Ordinal);
            foreach (string name in NonWhitelistProjectiles)
                Assert.DoesNotContain("\"" + name + "\"", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("BossPoolStripWhitelist.Contains", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("IndexOf(", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("EndsWith(", patch, StringComparison.Ordinal);

            // 池路径剥离独立于机制位：不得引用 DdQueenSpit / QueenSpitRuntime（槽5 退役后仍生效）
            Assert.DoesNotContain("DdQueenSpit", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("QueenSpitRuntime", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("QueenSkillRules", patch, StringComparison.Ordinal);
        }

        [Fact]
        public void OB12_SourceLock_CoreRule_SingleSourceWhitelist_ThreeGates_NoCatch()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRuleRel));

            Assert.Contains("public static bool ShouldStripOnHit(bool ownerIsLocalPlayer, bool trueBodyActive, string projectilePrefabName)", core, StringComparison.Ordinal);
            // 三门控合取单行（任一条被省 ⇒ 本锁与真值表同时红）
            Assert.Contains("return ownerIsLocalPlayer && trueBodyActive && BossPoolStripWhitelist.Contains(projectilePrefabName);", core, StringComparison.Ordinal);
            // 单一白名单引用点、零第二份字面量、零自造归一化
            Assert.Equal(1, CountOf(core, "BossPoolStripWhitelist.Contains("));
            Assert.DoesNotContain("\"" + SpitPrefab + "\"", core, StringComparison.Ordinal);
            foreach (string name in NonWhitelistProjectiles)
                Assert.DoesNotContain("\"" + name + "\"", core, StringComparison.Ordinal);
            Assert.DoesNotContain("IndexOf(", core, StringComparison.Ordinal);
            Assert.DoesNotContain("EndsWith(", core, StringComparison.Ordinal);
            Assert.DoesNotContain("NormalizePrefabName", core, StringComparison.Ordinal);
            // 纯 Core：零 Unity / 零 Harmony / 零 catch
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            Assert.DoesNotContain("HarmonyLib", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
        }

        [Fact]
        public void OB12_SourceLock_BA1白名单未被本单改动_仍是唯一字面量源()
        {
            string ba1 = SourceLockKit.StripComments(ReadFile(WhitelistCoreRel));
            // 白名单表字面量仍各只一处（酸液弹 1 处；B17 投掷弹 1 处）
            Assert.Equal(1, CountOf(ba1, "\"" + SpitPrefab + "\","));
            Assert.Equal(1, CountOf(ba1, "\"" + TrollFrostThrowPrefab + "\","));
            Assert.Contains("public static class BossPoolStripWhitelist", ba1, StringComparison.Ordinal);
            // 全仓 src（剔注释）里酸液弹 prefab 字面量只在 Core 两处：白名单表 + QueenSkillRules.SpitPrefabName 常量
            int literalHits = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                literalHits += CountOf(text, "\"" + SpitPrefab + "\"");
            }
            Assert.Equal(2, literalHits);

            // B17 投掷弹 prefab 名在 src（剔注释）里只允许出现在白名单表这一处（禁宿主散写第二份名单）
            int trollThrowHits = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                trollThrowHits += CountOf(text, "\"" + TrollFrostThrowPrefab + "\"");
            }
            Assert.Equal(1, trollThrowHits);
        }

        [Fact]
        public void OB12_SourceLock_全仓仅一处Prefix挂在ProjectileSetup上()
        {
            int prefixHits = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                prefixHits += CountOf(text, "private static void Prefix(Projectile __instance, Character owner)");
            }
            Assert.Equal(1, prefixHits);
        }

        // ============================================================================================
        // 五、S06 槽5 no-op 核实守卫（登记型：真正 no-op 归 BA5 的 RetiresKey）
        // ============================================================================================

        [Fact]
        public void OB12_S06槽5_键与槽位现状_退役归BA5谓词_本单只登记不擅改()
        {
            // 现状（第一手）：S06 槽5 绑定＝机制键 `S06_volley`（酸液弹幕），借 S06_A02a 计划
            Assert.Equal("S06_volley", QueenSkillRules.SpitMechanicKey);
            Assert.Equal(QueenSkillRules.SpitMechanicKey, TrueBodyInputRules.SlotMechanicKey("S06", 5));
            Assert.Equal(QueenSkillRules.SpitBorrowSkillId, TrueBodyInputRules.SlotBinding("S06", 5).Value.SkillId);

            // 槽5 的机制载体 prefab 与剥离白名单是同一个 prefab（单源常量一致）→ 池路径（左键轮播）与
            // 机制位/调试旁路剥的是同一条生成链。
            Assert.Equal(QueenSkillRules.SpitPrefabName, BossPoolStripWhitelist.Names[0]);
            Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, QueenSkillRules.SpitPrefabName));

            // 本单不改 S06 槽位绑定表、不新增槽5 开关：BA5 谓词（RetiresKey）落地前槽5 仍可达（本单只登记，
            // 真正 no-op 归 BA5；若谁在本单偷改绑定表 ⇒ 上面的 SlotMechanicKey 断言必红）。
            // 剥离 Prefix 独立于机制位（不引用 QueenSpitRuntime/DdQueenSpit，见上一条源码锁）⇒ 槽5 退役后
            // 池路径（左键轮播酸液）照常被剥，不会因为槽5 关闭而失去剥离保护。
            Assert.True(BossPoolStripRules.ShouldStripOnHit(true, true, QueenSkillRules.SpitPrefabName + "(Clone)"));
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
                if (hit < 0) break;
                n++;
                at = hit + needle.Length;
            }
            return n;
        }
    }
}
