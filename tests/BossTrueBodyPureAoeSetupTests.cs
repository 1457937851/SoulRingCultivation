using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// Boss 真身重做 · BA10 r6 裁决 §2 修② · S07 `Fader_Fissure_AOE` / `Fader_WallOfFire_AOE`
    /// 「纯 Aoe 载体接管漏」修复离线锁。
    ///
    /// <para>根因（反编译 `SpawnAbility.Spawn` 结构事实）：纯 Aoe 载体（无 Projectile／无 Character）走
    /// `SpawnAbility` 生成时原版从不调 `Aoe.Setup` ⇒ BA3 的 `Aoe.Setup` Postfix 永不触发 ⇒ 吃原版固定伤害。
    /// 修法＝对这批载体补一次 `Aoe.Setup`（窄门：本地玩家 ∧ 真身激活 ∧ 载体名 ∈ BA3 名单）。</para>
    /// <para>锁三块＋时序锁（修②返修 · `adjudication-aoe-timing.md`）：① Core 窄门 `ShouldInjectAoeSetup` 三守卫真值表（与 `ShouldRewrite` 同判据单源）
    /// ＋ 内存变异（去任一守卫必红）；② 宿主 `src/BossTrueBodyPureAoePatch.cs` 挂点／窄门单源／
    /// 补 Setup 参数与原版一字不差／零 catch／零第二份名单／不碰伤害；③ 名单字面量全仓单源（只在 Core）；
    /// ④ **时序锁 M6**：OwnerTrack 必须 `Prefix`（`SpawnAbility.Setup` 体内 :121 同步 `StartCoroutine("Spawn")`
    /// ⇒ Postfix 登记恒晚于 Spawn kickoff；r7 端内 0 注入根因）。</para>
    /// <para>端内 `[GroundslamAoe] aoe=Fader_Fissure_AOE(Clone)` 是否出现只能端内验，本文件不冒充已验
    /// （含时序锁：形状＋理由可锁，时序本身离线不可 exercising）。</para>
    /// </summary>
    public sealed class BossTrueBodyPureAoeSetupTests
    {
        private const string CoreRuleRel = "src/Core/BeastGroundslamAoeRules.cs";
        private const string PatchRel = "src/BossTrueBodyPureAoePatch.cs";

        // r6 实测两条漏接管载体（裁决 §2.1 / §2.3）
        private static readonly string[] PureAoeCarriers =
        {
            "Fader_Fissure_AOE",     // S07#0 Fader_Fissure（SpawnAbility → 纯 Aoe）
            "Fader_WallOfFire_AOE",  // S07#8 Fader_WallOfFire（SpawnAbility → 纯 Aoe）
        };

        private static string Clone(string name)
        {
            return name + "(Clone)";
        }

        // ============================================================================================
        // 一、Core 窄门真值表（三守卫：本地玩家 ∧ 真身激活 ∧ 名单内）
        // ============================================================================================

        [Fact]
        public void Inject_AllThreeGuardsTrue_RecognizesBothPureAoeCarriers_BareAndClone()
        {
            foreach (string name in PureAoeCarriers)
            {
                Assert.True(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, name), "裸 prefab 名应命中: " + name);
                Assert.True(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, Clone(name)), "克隆名应命中: " + name);
                // 两条都真在 BA3 接管名单里（复用单源，禁散写第二份名单）
                Assert.Contains(name, BeastGroundslamAoeRules.TakeoverCarrierNames);
            }
            // 名单全体（8 名字＝6 Boss 载体＋B2 砸地＋B17 砸地）同一窄门一致通过
            foreach (string name in BeastGroundslamAoeRules.TakeoverCarrierNames)
            {
                Assert.True(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, Clone(name)), "名单成员应通过窄门: " + name);
            }
        }

        [Fact]
        public void Inject_RejectsMonsterSelfCast_NotLocalPlayer()
        {
            // ★禁改原版怪物自放：生成器 owner 不是本地玩家 ⇒ 守卫①假 ⇒ 不补 Setup（原版一字不动）
            foreach (string name in PureAoeCarriers)
            {
                Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(false, true, Clone(name)), "怪物自放不得补 Setup: " + name);
                Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(false, true, name));
                Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(false, false, Clone(name)));
            }
        }

        [Fact]
        public void Inject_RejectsTrueBodyInactive()
        {
            // 守卫②假（非真身期）：本地玩家放的同名载体也不补
            foreach (string name in PureAoeCarriers)
            {
                Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, false, Clone(name)), "非真身期不得补 Setup: " + name);
                Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, false, name));
            }
        }

        [Fact]
        public void Inject_RejectsNonListCarriers_And_NeverSubstringMatches()
        {
            // 守卫③假（非名单载体）：原版其它 Aoe 使用点一律不补
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "staff_FrostOrbs_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "bonemass_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "troll_groundslam(Clone)"));
            // T-B09 精确匹配（禁含子串）：projectile_meteor_fader 不因含 projectile_meteor 通过
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "projectile_meteor_fader(Clone)"));
            // 前后缀/大小写/空
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "prefix_Fader_Fissure_AOE"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "Fader_Fissure_AOE_suffix(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "fader_fissure_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, ""));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, null));
        }

        [Fact]
        public void Inject_SamePredicateAsShouldRewrite_AllGuardCombinations()
        {
            // 判据单源：窄门与 BA3 接管改写同一三守卫判据（本方法委托 ShouldRewrite），全组合逐一比对
            string[] names = { "Fader_Fissure_AOE(Clone)", "Fader_WallOfFire_AOE(Clone)", "bonemass_aoe(Clone)", "", null };
            foreach (bool owner in new[] { false, true })
            {
                foreach (bool active in new[] { false, true })
                {
                    foreach (string name in names)
                    {
                        Assert.Equal(
                            BeastGroundslamAoeRules.ShouldRewrite(owner, active, name),
                            BeastGroundslamAoeRules.ShouldInjectAoeSetup(owner, active, name));
                    }
                }
            }
        }

        [Fact]
        public void Inject_Mutant_DropEachGuard_IsCaughtByTruthTable()
        {
            // —— 内存变异体：各自去掉一条守卫（模拟真改源码后的错误行为）⇒ 真规则必须与之不同 ——
            Func<bool, bool, string, bool> dropOwner =
                (owner, active, name) => active && BeastGroundslamAoeRules.MatchesTakeoverCarrier(name);
            Func<bool, bool, string, bool> dropTrueBody =
                (owner, active, name) => owner && BeastGroundslamAoeRules.MatchesTakeoverCarrier(name);
            Func<bool, bool, string, bool> dropList = (owner, active, name) => owner && active;

            // 去「本地玩家」守卫 ⇒ 怪物自放的裂隙会被补 Setup（变异体 true vs 真规则 false）⇒ 必红
            Assert.True(dropOwner(false, true, Clone("Fader_Fissure_AOE")));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(false, true, Clone("Fader_Fissure_AOE")));
            // 去「真身激活」守卫 ⇒ 非真身期同名载体被补 Setup ⇒ 必红
            Assert.True(dropTrueBody(true, false, Clone("Fader_WallOfFire_AOE")));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, false, Clone("Fader_WallOfFire_AOE")));
            // 去「名单内」守卫 ⇒ 法杖霜球也被补 Setup（误伤原版其它 Aoe）⇒ 必红
            Assert.True(dropList(true, true, "staff_FrostOrbs_aoe(Clone)"));
            Assert.False(BeastGroundslamAoeRules.ShouldInjectAoeSetup(true, true, "staff_FrostOrbs_aoe(Clone)"));
        }

        // ============================================================================================
        // 二、宿主源码锁（挂点／窄门单源／补 Setup 参数／零 catch／不碰伤害）
        // ============================================================================================

        [Fact]
        public void SourceLock_HookOnSpawnAbility_IteratorWrapper_CallsCoreGate_ThenAoeSetup()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // ① 守卫①来源：SpawnAbility.Setup 六参重载 Prefix（反编译 SpawnAbility.cs:117）
            // ★修②返修（同功能第 2 次修改 · adjudication-aoe-timing.md §1/§3.2）：原锁写的是
            // `Postfix(SpawnAbility __instance, Character owner)` —— 那是有 bug 的旧形状。反编译证据：
            // `SpawnAbility.cs:121` Setup 方法体**体内同步** `StartCoroutine("Spawn")` ⇒ Spawn kickoff Postfix
            // 先于 Setup Postfix 执行 ⇒ owner 登记恒晚一步（`IsLocalPlayerAbility` 恒 false、从不外包＝r7 端内
            // 0 注入根因）。本处将锁同步为 Prefix 签名是「按反编译时序事实订正」，**不是为过关放宽**；
            // 时序专项锁另见本文件 `SourceLock_OwnerTrackMustBePrefix_…`（merger 可用 git show 核对该裁决）。
            Assert.Contains("[HarmonyPatch(typeof(SpawnAbility), \"Setup\", new Type[]", patch, StringComparison.Ordinal);
            Assert.Contains("typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)", patch, StringComparison.Ordinal);
            Assert.Contains("private static void Prefix(SpawnAbility __instance, Character owner)", patch, StringComparison.Ordinal);
            Assert.Contains("owner == Player.m_localPlayer", patch, StringComparison.Ordinal);
            // ② 挂点：SpawnAbility.Spawn（私有迭代器方法，Unity 反射入口）Postfix 外包返回的 IEnumerator
            Assert.Contains("[HarmonyPatch(typeof(SpawnAbility), \"Spawn\")]", patch, StringComparison.Ordinal);
            Assert.Contains("private static void Postfix(SpawnAbility __instance, ref IEnumerator __result)", patch, StringComparison.Ordinal);
            Assert.Contains("__result = new PureAoeSetupInjector(__instance, __result);", patch, StringComparison.Ordinal);
            // 迭代器语义全转发（Current/Reset/Dispose）
            Assert.Contains("public object Current => m_inner.Current;", patch, StringComparison.Ordinal);
            Assert.Contains("public void Reset()", patch, StringComparison.Ordinal);
            Assert.Contains("if (m_inner is IDisposable disposable) disposable.Dispose();", patch, StringComparison.Ordinal);
            // ③ 窄门判据单源在 Core（宿主三输入接线，不另写判据）
            Assert.Contains("BeastGroundslamAoeRules.ShouldInjectAoeSetup(ownerIsLocalPlayer, TrueBodyInput.IsActive, carrierName)", patch, StringComparison.Ordinal);
            Assert.Contains("TrueBodyInput.IsActive", patch, StringComparison.Ordinal);
            Assert.Contains("PatchSpawnAbilityOwnerTrack.IsLocalPlayerAbility(__instance)", patch, StringComparison.Ordinal);
            // 名单前置筛也走 Core 单源（不散写字面量）
            Assert.Contains("BeastGroundslamAoeRules.MatchesTakeoverCarrier(prefab.name)", patch, StringComparison.Ordinal);
            // ④ 补的 Setup 参数与原版其它 Aoe 载体被调时一字不差（SpawnAbility.SetupAoe: component.Setup(owner, Vector3.zero, -1f, null, null, null)）
            Assert.Contains("aoe.Setup(Player.m_localPlayer, Vector3.zero, -1f, null, null, null);", patch, StringComparison.Ordinal);
            // 守卫必须早于补 Setup（否则等于没守门）
            int gate = patch.IndexOf("ShouldInjectAoeSetup(", StringComparison.Ordinal);
            int inject = patch.IndexOf("aoe.Setup(Player.m_localPlayer", StringComparison.Ordinal);
            Assert.True(gate >= 0, "缺窄门调用");
            Assert.True(inject > gate, "必须先过 Core 窄门三守卫再补 Aoe.Setup");
            Assert.Equal(1, CountOf(patch, "aoe.Setup("));
        }

        [Fact]
        public void SourceLock_NoCatch_NoSecondCarrierList_NoDamageWrite_HostDoesNotTouchAoeSetupPatch()
        {
            string patch = SourceLockKit.StripComments(ReadFile(PatchRel));

            // Gate b：零新增 catch（本文件一个 catch 都不许有）
            Assert.DoesNotContain("catch", patch, StringComparison.Ordinal);
            // 禁散写第二份名单：宿主不出现任何名单字面量（只认 Core 单源）
            foreach (string name in BeastGroundslamAoeRules.TakeoverCarrierNames)
            {
                Assert.DoesNotContain("\"" + name + "\"", patch, StringComparison.Ordinal);
            }
            Assert.DoesNotContain("\"" + BeastGroundslamAoeRules.AoePrefabName + "\"", patch, StringComparison.Ordinal);
            // 本文件不碰伤害（改写仍只由 BA3 的 Aoe.Setup Postfix 那一处做）与其它原版字段
            Assert.DoesNotContain("m_damage", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("TryRewrite", patch, StringComparison.Ordinal);
            Assert.DoesNotContain("m_useAttackSettings", patch, StringComparison.Ordinal);
            // 不在本文件再打 Aoe 补丁（全仓 [HarmonyPatch(typeof(Aoe) 唯一性由 BeastGroundslamAoeRulesTests 锁，仍只 1 处）
            Assert.DoesNotContain("[HarmonyPatch(typeof(Aoe)", patch, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_OwnerTrackMustBePrefix_SetupBodyStartsCoroutineSynchronously()
        {
            // ★M6 时序锁（修②返修 · `adjudication-aoe-timing.md` §1/§3.2/§4）：反编译 `SpawnAbility.cs:117-122`
            // —— `Setup` 方法体 **:121 体内同步** `StartCoroutine("Spawn")` ⇒ Spawn kickoff Postfix（本轮外包挂点）
            // 先于 Setup Postfix 执行 ⇒ owner 登记若挂 Postfix 则恒晚一步（`IsLocalPlayerAbility` 恒 false、从不外包）。
            // M6 变异（Prefix 回退 Postfix）必红。
            // 离线边界（诚实声明）：时序本身离线不可 exercising（tests 不引用插件程序集、无 Unity）——
            // 本锁只锁「形状＋理由」，注入链真闭环仍靠端内 r8。
            string raw = ReadFile(PatchRel);
            string patch = SourceLockKit.StripComments(raw);

            // ① Prefix 签名逐字存在（void Prefix ⇒ 不跳原方法体，登记逻辑照跑）
            Assert.Contains("private static void Prefix(SpawnAbility __instance, Character owner)", patch, StringComparison.Ordinal);
            // ② Postfix 逐家签名不得存在（回退即 M6 红）
            Assert.DoesNotContain("private static void Postfix(SpawnAbility __instance, Character owner)", patch, StringComparison.Ordinal);
            // ③ 不能改成 bool Prefix（那会跳过原方法体⇒原版 Setup 不跑，怪物自放/一切 Setup 行为变）
            Assert.DoesNotContain("private static bool Prefix(SpawnAbility __instance, Character owner)", patch, StringComparison.Ordinal);
            // ④ 登记两支（Add/Remove）一字不动（只改时序不改逻辑）
            Assert.Contains("s_localPlayerAbilities.Add(__instance);", patch, StringComparison.Ordinal);
            Assert.Contains("s_localPlayerAbilities.Remove(__instance);", patch, StringComparison.Ordinal);
            // ⑤ 时序理由必须写进源码（防后来者无据改回）：锚定反编译行为 `StartCoroutine("Spawn")` ＋裁决引用
            Assert.Contains("StartCoroutine(\"Spawn\")", raw, StringComparison.Ordinal);
            Assert.Contains("adjudication-aoe-timing", raw, StringComparison.Ordinal);
            // 预留口子：若将来反编译复核发现原版 Setup 不再体内同步 StartCoroutine，按新事实同步本锁与签名。
        }

        [Fact]
        public void SourceLock_Core_GateDelegatesToShouldRewrite_SingleSourceOfThreeGuards()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRuleRel));

            Assert.Contains("public static bool ShouldInjectAoeSetup(bool ownerIsLocalPlayer, bool trueBodyActive, string gameObjectName)", core, StringComparison.Ordinal);
            // 三守卫判据单源：委托 ShouldRewrite，禁复制第二份布尔式
            Assert.Contains("return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName);", core, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(core, "public static bool ShouldInjectAoeSetup("));
            Assert.Equal(1, CountOf(core, "return ShouldRewrite(ownerIsLocalPlayer, trueBodyActive, gameObjectName);"));
        }

        [Fact]
        public void SourceLock_CarrierNamesLiteral_OnlyInCore_NoSecondListInSrc()
        {
            // 名单单源：两条纯 Aoe 载体名字面量在 src/ 里只能出现在 Core 规则文件（去注释后判）
            var hitFiles = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/") || norm.Contains("/obj/")) continue;
                string text = SourceLockKit.StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                foreach (string name in PureAoeCarriers)
                {
                    if (CountOf(text, "\"" + name + "\"") > 0) { hitFiles.Add(norm); break; }
                }
            }
            Assert.Single(hitFiles);
            Assert.EndsWith("src/Core/BeastGroundslamAoeRules.cs", hitFiles[0].Replace('\\', '/'), StringComparison.Ordinal);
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
