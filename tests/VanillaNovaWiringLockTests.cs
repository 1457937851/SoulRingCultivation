using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14 S05「火焰新星」原版 Aoe 载体直放 · 片 3：生产接线源码锁（宿主程序集引用 Unity，测试只能读源码，本仓库既有范式）。
    //
    // **每条锁的写法统一为「谓词 + 变异真红」**（照 m11 `VanillaBeamWiringLockTests` / m12 `RootBarrageWiringLockTests`）：
    // 判据抽成纯谓词，同一谓词既跑正本（Assert.True）、也跑**变异本**（Assert.False），并先自证变异真的发生。
    //
    // 锁面：
    //   ① Nova 分派接线（DispatchDetailedCore 有 Nova 分支 → DispatchNova）+ ①b 借用行兜底真被消费；
    //   ② 载体实例字段四连（useAttackSettings 翻 1 / hitFriendly·hitEnemy·hitOwner）且**全在激活之前**写；
    //   ③ `Aoe.Setup` 唯一调用点 + owner 必传施法者；
    //   ④ 根 ZNetView 不剥（禁 DestroyImmediate / StripNestedNetworkFace / GetComponent<ZNetView>()，正向锚 SetParent 脱离暂存）；
    //   ⑤ 销毁链走 ZNetDestroyUtil 双件套（禁裸 Destroy / 裸 ZNetScene.Destroy）；
    //   ⑥ 零染色（点光保真蓝色：文件内无 Light 组件访问 / 无 Color 构造）；
    //   ⑦ 不涨原版等级（`m_skill = Skills.SkillType.None`，反证不含 ElementalMagic）；
    //   ⑧ 伤害链单源（交付倍率恒 1 的调用形态 + 倍率/跳数取 Core 档，禁跨档引用 m11/m12）；
    //   ⑨ 演出真消费 Core 两个 prefab 名 + 取件三级回落 + 剥离名单单源（不许本地再抄一份 "ZNetView"）；
    //   ⑩ 咆哮接线（合入统一后）：宿主只调通用入口 BossRoarRuntime.PlaySkillRow，按**施法者 soulId** 门控（不是 plan.WuhunId）；
    //   ⑩b 运行时单源：门控/抬高量/寿命全取 BossRoarRules（原独立表 BossTauntFxRules 已删，禁复活）；
    //   ⑪ Core 契约段落存在（「根 ZNetView 绝不能剥」/ useAttackSettings / 蓝点光）；
    //   ⑫ 数据锁：S05_nova 不得同时落在光束/扇形/根刺/陨石/障碍 tick 任一张表（同键两处启用 = 后者永不执行）；
    //   ⑭ 跳数语义实例钉住（m14 端内回归 FAIL2）：ttl / ttlMax / hitInterval / hitAfterTtl 四字段全取 Core 档、
    //      且**全在激活之前**写 —— 否则「算分按档、跳动按 prefab」，总伤静默漂移（单源断环）。
    public sealed class VanillaNovaWiringLockTests
    {
        private const string DispatchCoreSignature =
            "private static BossMechanicDispatchResult DispatchDetailedCore(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)";

        private const string DispatchNovaSignature =
            "public static bool DispatchNova(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan volleyPlan)";

        private const string SpawnSignature =
            "public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 center, VanillaNovaProfile profile)";

        private const string BuildHitDataSignature =
            "private static HitData BuildHitData(VanillaNovaProfile profile, HitData.DamageTypes tickDamage)";

        private const string PlayPresentationSignature = "private static void PlayPresentation(Vector3 center)";

        private const string CenterForSignature = "public static Vector3 CenterFor(Player caster, VanillaNovaProfile profile)";

        private const string TryBuildTickDamageSignature =
            "private static bool TryBuildTickDamage(SoulState soul, SkillPrimitivePlan plan, int ticks,";

        private const string SpawnPresentationVfxSignature = "public static void SpawnPresentationVfx(SkillExecutionContext ctx)";

        private const string PlaySkillRowSignature =
            "public static void PlaySkillRow(Player caster, string casterSoulId, string skillId, bool trueBodyActive)";

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string NovaRaw() => ReadSource("src", "VanillaNovaRuntime.cs");
        private static string NovaCode() => SourceLockKit.StripComments(NovaRaw());
        private static string FxCloneCode() => SourceLockKit.StripComments(ReadSource("src", "VanillaFxClone.cs"));
        private static string MethodCode(string file, string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(ReadSource(file.Split('/')[0], file.Split('/')[1]), signature));
        }

        private static string NovaMethodCode(string signature) => MethodCode("src/VanillaNovaRuntime.cs", signature);

        /// <summary>Core 契约段落**故意不剔注释**（契约本体就写在文档注释里）。</summary>
        private static string CoreRulesCode() => ReadSource("src", "Core", "VanillaNovaRules.cs");

        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, i, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                i = at + needle.Length;
            }
        }

        // ============================================================================================
        // 判据（谓词）：正本与变异本共用
        // ============================================================================================

        /// <summary>① 分派内核有 Nova 分支，且真的调起 DispatchNova。</summary>
        private static bool DispatchWiredInvariant(string body)
        {
            int at = body.IndexOf("case BossMechanicKind.Nova:", StringComparison.Ordinal);
            if (at < 0) return false;
            int call = body.IndexOf("DispatchNova(caster, soul, spec, volleyPlan)", at, StringComparison.Ordinal);
            int nextCase = body.IndexOf("case BossMechanicKind.", at + 1, StringComparison.Ordinal);
            return call > at && (nextCase < 0 || call < nextCase);
        }

        /// <summary>①b 借用行兜底：plan == null 时按档内 BorrowSkillId 自行 TryGetPlan（真消费）。</summary>
        private static bool BorrowFallbackInvariant(string body)
        {
            return body.Contains("plan == null && !string.IsNullOrEmpty(profile.BorrowSkillId)")
                && body.Contains("SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId");
        }

        /// <summary>② 四个实例字段都在激活（SetParent 脱离暂存）之前写，且取值取 Core 常量。</summary>
        private static bool InstanceFieldsBeforeActivation(string body)
        {
            int useAtk = body.IndexOf("aoe.m_useAttackSettings = VanillaNovaRules.UseAttackSettings;", StringComparison.Ordinal);
            int friendly = body.IndexOf("aoe.m_hitFriendly = VanillaNovaRules.HitFriendly;", StringComparison.Ordinal);
            int enemy = body.IndexOf("aoe.m_hitEnemy = VanillaNovaRules.HitEnemy;", StringComparison.Ordinal);
            int owner = body.IndexOf("aoe.m_hitOwner = VanillaNovaRules.HitOwner;", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int setup = body.IndexOf(".Setup(", StringComparison.Ordinal);
            if (useAtk < 0 || friendly < 0 || enemy < 0 || owner < 0 || activate < 0 || setup < 0) return false;
            // 四个字段都必须早于「脱离暂存 = 激活」与 Setup（激活前写，照 m11 改点光的先例）
            return useAtk < activate && friendly < activate && enemy < activate && owner < activate
                && useAtk < setup && activate < setup;
        }

        /// <summary>③ Setup 唯一 + owner 必传施法者 + 手感/伤害来自 BuildHitData。</summary>
        private static bool SetupOwnerInvariant(string code, string spawnBody)
        {
            return CountOf(code, ".Setup(") == 1
                && spawnBody.Contains("aoe.Setup(caster, caster.transform.forward, -1f, BuildHitData(profile, tickDamage), null, null);");
        }

        /// <summary>④ 根 ZNetView 不剥 + 正向锚「脱离非激活暂存」激活。</summary>
        private static bool RootNViewInvariant(string code)
        {
            return !code.Contains("DestroyImmediate")
                && !code.Contains("StripNestedNetworkFace")
                && !code.Contains("GetComponent<ZNetView>()")
                && code.Contains("go.transform.SetParent(null, true);");
        }

        /// <summary>⑤ 销毁链：载体走 ScheduleDestroyTree 兜底，暂存走 SafeDestroyZNetTree，文件级无裸销毁。</summary>
        private static bool DestroyChainInvariant(string fileCode, string spawnBody)
        {
            bool body = spawnBody.Contains("ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaNovaRules.BackupLifetimeSeconds);")
                && spawnBody.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(staging);");
            bool file = !fileCode.Contains("Object.Destroy(") && !fileCode.Contains("ZNetScene.instance.Destroy");
            // 方法体侧也要单独判（fileCode 传的是整份文件 ⇒ 只改方法体的变异必须由这一条抓到）
            bool bodyNoBare = !spawnBody.Contains("Object.Destroy(") && !spawnBody.Contains("ZNetScene.instance.Destroy");
            return body && file && bodyNoBare;
        }

        /// <summary>⑥ 零染色：无 Light 组件访问 / 无 Color 构造（点光保真蓝色）。</summary>
        private static bool NoTintInvariant(string code)
        {
            return !code.Contains("GetComponentsInChildren<Light>")
                && !code.Contains("light.color")
                && !code.Contains("new Color(")
                && !code.Contains("LightType");
        }

        /// <summary>
        /// ⑦ 不涨原版元素魔法等级：m_skill 置 None（反证不得写 ElementalMagic）+ 死赋值不得回头
        /// （`Aoe.OnHit` 每个目标都重建 HitData 并自己填 m_hitType/SetAttacker ⇒ 注入这两个字段零消费方）。
        /// </summary>
        private static bool SkillRaiseNeutralInvariant(string code, string buildHitDataBody)
        {
            return buildHitDataBody.Contains("hit.m_skill = Skills.SkillType.None;")
                && !buildHitDataBody.Contains("hit.m_hitType")
                && !buildHitDataBody.Contains("SetAttacker(")
                && !code.Contains("Skills.SkillType.ElementalMagic");
        }

        /// <summary>⑫ 档内值真被消费：跳数走 TickCountFor(档内 ttl/interval)、落点走档内两个偏移量（禁写死）。</summary>
        private static bool ProfileValuesConsumedInvariant(string spawnBody, string centerForBody)
        {
            bool ticks = spawnBody.Contains("VanillaNovaRules.TickCountFor(profile.TtlSeconds, profile.HitIntervalSeconds)");
            bool offset = centerForBody.Contains("profile.ForwardOffsetMeters")
                && centerForBody.Contains("profile.HeightMeters");
            bool noLiteral = !centerForBody.Contains("4.51f")
                && !centerForBody.Contains("0.36f")
                && !spawnBody.Contains("int ticks = 10");
            return ticks && offset && noLiteral;
        }

        /// <summary>⑭ 跳数语义实例钉住（m14 端内回归 FAIL2）：四字段全取 Core 档 / 全在激活之前写 / 无字面量抄回。</summary>
        private static bool TickPinsInvariant(string body)
        {
            int ttl = body.IndexOf("aoe.m_ttl = profile.TtlSeconds;", StringComparison.Ordinal);
            int ttlMax = body.IndexOf("aoe.m_ttlMax = 0f;", StringComparison.Ordinal);
            int interval = body.IndexOf("aoe.m_hitInterval = profile.HitIntervalSeconds;", StringComparison.Ordinal);
            int afterTtl = body.IndexOf("aoe.m_hitAfterTtl = VanillaNovaRules.HitAfterTtl;", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            if (ttl < 0 || ttlMax < 0 || interval < 0 || afterTtl < 0 || activate < 0) return false;
            bool beforeActivation = ttl < activate && ttlMax < activate && interval < activate && afterTtl < activate;
            // 禁把档内值抄成字面量（抄了改档不改行为）
            bool noLiteral = !body.Contains("aoe.m_ttl = 10f")
                && !body.Contains("aoe.m_hitInterval = 1f");
            return beforeActivation && noLiteral;
        }

        /// <summary>⑬ 水平拍平单源 DdHorizontalAim.Flatten（禁本地再写一份拍平/退化回落）。</summary>
        private static bool HorizontalAimSingleSourceInvariant(string centerForBody)
        {
            return centerForBody.Contains("DdHorizontalAim.Flatten(caster.transform.forward, caster.transform.forward)")
                && !centerForBody.Contains("1e-4f")
                && !centerForBody.Contains("Vector3.forward");
        }

        /// <summary>
        /// ⑧ 伤害链单源（m17 泛化债收敛）：本载体不再自己写链，只剩一次内核调用；
        /// 三条本载体语义仍必须显式可见：① 跳数回落取 Core 派生单源 `TickCountFor(ttl,interval)`；
        /// ② 倍率走形参（档内解析）而不是字面量；③ **次序必须 true（MultiplyThenDivide）** —— 六载体里只有新星是这条，
        /// 写反就是位级漂移（ULP），由内核两序锁与本源码锚点双层守。且不跨档引用 m11/m12。
        /// </summary>
        private static bool DamageChainSingleSourceInvariant(string code, string tryBuildBody)
        {
            bool chain = tryBuildBody.Contains("DdVanillaCarrierDamage.TryBuildDose(")
                && tryBuildBody.Contains("VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds)")
                && tryBuildBody.Contains("totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick,")
                && tryBuildBody.Contains("WarnOnce, out damage, out planTotal, out perTick")
                && !tryBuildBody.Contains("ComputePayloadCoeff")
                && !tryBuildBody.Contains("ComputeSkillDamage")
                && !tryBuildBody.Contains("WriteDamage")
                && !tryBuildBody.Contains("splitScale");
            bool noCross = !code.Contains("VanillaBeamRules") && !code.Contains("RootBarrageRules");
            return chain && noCross;
        }

        /// <summary>⑨ 演出：两个 Core prefab 名真被消费 + 冻结证据（剥离名单复用 DragonBreathFxRules 单源）。</summary>
        private static bool PresentationInvariant(string playBody, string fxCloneCode)
        {
            bool consumed = playBody.Contains("DdVanillaFxClone.SpawnAt(VanillaNovaRules.FxPrefab")
                && playBody.Contains("DdVanillaFxClone.SpawnAt(VanillaNovaRules.VoicePrefab");
            bool lookup = fxCloneCode.Contains("scene.GetPrefab(prefabName)")
                && fxCloneCode.Contains("scene.m_prefabs")
                && fxCloneCode.Contains("Resources.FindObjectsOfTypeAll<GameObject>()");
            bool strip = fxCloneCode.Contains("DragonBreathFxRules.ShouldStripComponent(")
                && !fxCloneCode.Contains("ZNetView");   // 剥离名单不许本地再抄一份
            return consumed && lookup && strip;
        }

        /// <summary>
        /// ⑩ 咆哮接线（m14 S05 合入统一后口径）：宿主只调通用入口 BossRoarRuntime.PlaySkillRow，
        /// 只递「真身态布尔值 + 施法者 soulId + skillId」，门控语义在 Core 一处（BossRoarRules.RoarSfxFor，
        /// m10 吐息同范式）。原独立表 BossTauntFxRules 已整表并入 BossRoarRules 并删除，禁复活；
        /// 抬高量/寿命消费点已移运行时侧（见 TauntRuntimeSingleSourceInvariant），宿主禁绕过通用入口直实例化。
        /// </summary>
        private static bool TauntWiringInvariant(string publishBody)
        {
            return publishBody.Contains("BossRoarRuntime.PlaySkillRow(")
                && publishBody.Contains("casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul)")
                && !publishBody.Contains("TrueBodyInput")   // G41 层 2 双口径铁律：禁引第 0 层判据
                && !publishBody.Contains("PlaySkillRow(ctx.Caster, wid")
                && !publishBody.Contains("PlaySkillRow(ctx.Caster, ctx.Plan.WuhunId")
                && !publishBody.Contains("BossTauntFxRules")   // 旧表已删：禁同语义两处各写
                && !publishBody.Contains("SpawnAt(tauntSfx");  // 禁绕过通用入口直实例化（合并前旧形状）
        }

        /// <summary>⑩b 咆哮运行时单源：PlaySkillRow 门控走 Core 谓词、抬高量/寿命取 Core 常量、实例化走 DdVanillaFxClone，禁本地抄资产名。</summary>
        private static bool TauntRuntimeSingleSourceInvariant(string playSkillRowBody)
        {
            return playSkillRowBody.Contains("BossRoarRules.RoarSfxFor(casterSoulId, skillId, trueBodyActive)")
                && playSkillRowBody.Contains("DdVanillaFxClone.SpawnAt(sfx,")
                && playSkillRowBody.Contains("BossRoarRules.TauntSfxUpMeters")
                && playSkillRowBody.Contains("BossRoarRules.TauntSfxLifetimeSeconds")
                && !playSkillRowBody.Contains("\"sfx_goblinking_taunt\"");
        }

        /// <summary>⑪ Core 契约段落（文本存在性锁）。</summary>
        private static bool CoreContractInvariant(string coreCode)
        {
            return coreCode.Contains("根 ZNetView 绝不能剥")
                && coreCode.Contains("useAttackSettings")
                && coreCode.Contains("蓝");
        }

        // ============================================================================================
        // ① 分派接线
        // ============================================================================================

        [Fact]
        public void DispatchCore_WiresNovaBranch()
        {
            Assert.True(DispatchWiredInvariant(SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchCoreSignature)));
        }

        [Fact]
        public void DispatchCore_NovaBranchToFailed_Mutation_IsCaughtByLock()
        {
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchCoreSignature));
            string mutated = body.Replace("DispatchNova(caster, soul, spec, volleyPlan)", "DispatchZone(caster, soul, spec)");

            Assert.DoesNotContain("DispatchNova(caster, soul, spec, volleyPlan)", mutated);   // 自证变异真的发生
            Assert.False(DispatchWiredInvariant(mutated), "Nova 分支不调 DispatchNova 必须被锁判红");
        }

        [Fact]
        public void DispatchCore_NovaCaseRemoved_Mutation_IsCaughtByLock()
        {
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchCoreSignature));
            string mutated = body.Replace("case BossMechanicKind.Nova:", "case BossMechanicKind.Zone:");

            Assert.DoesNotContain("case BossMechanicKind.Nova:", mutated);   // 自证变异真的发生
            Assert.False(DispatchWiredInvariant(mutated), "删掉 Nova 分支必须被锁判红");
        }

        [Fact]
        public void DispatchNova_BorrowFallback_IsReallyConsumed()
        {
            Assert.True(BorrowFallbackInvariant(NovaMethodCodeOf("src/BossMechanicRuntime.cs", DispatchNovaSignature)));
        }

        [Fact]
        public void DispatchNova_BorrowFallback_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCodeOf("src/BossMechanicRuntime.cs", DispatchNovaSignature);
            string mutated = body.Replace("SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId", "Ignore(profile.BorrowSkillId");

            Assert.DoesNotContain("SkillPrimitiveRunner.TryGetPlan(profile.BorrowSkillId", mutated);   // 自证变异真的发生
            Assert.False(BorrowFallbackInvariant(mutated), "删掉借用行兜底必须被锁判红");
        }

        // ============================================================================================
        // ② / ③ 实例字段顺序 + Setup owner
        // ============================================================================================

        [Fact]
        public void Spawn_WritesCarrierInstanceFieldsBeforeActivation()
        {
            Assert.True(InstanceFieldsBeforeActivation(NovaMethodCode(SpawnSignature)),
                "useAttackSettings/友军三连必须在「脱离暂存 = 激活」与 Aoe.Setup 之前写（激活前写实例字段）");
        }

        [Fact]
        public void Spawn_UseAttackSettingsWrittenAfterActivation_Mutation_IsCaughtByLock()
        {
            // 变异：把翻字段挪到 Setup 之后（这时 Aoe.Setup 已经按 useAttackSettings=0 走过，注入被忽略）
            string body = NovaMethodCode(SpawnSignature);
            int at = body.IndexOf("aoe.m_useAttackSettings = VanillaNovaRules.UseAttackSettings;", StringComparison.Ordinal);
            Assert.True(at >= 0);
            string line = "aoe.m_useAttackSettings = VanillaNovaRules.UseAttackSettings;";
            string mutated = body.Remove(at, line.Length) + "\n" + line;

            Assert.NotEqual(body, mutated);                        // 自证只是挪位（文本真变了）
            Assert.Equal(1, CountOf(mutated, line));                // 且行内容没被删   // 自证只是挪位
            Assert.False(InstanceFieldsBeforeActivation(mutated), "翻字段晚于激活/Setup 必须被锁判红");
        }

        [Fact]
        public void Spawn_HostilityFieldDropped_Mutation_IsCaughtByLock()
        {
            // 变异：删掉友军关闭那行（默认 m_hitFriendly 默认为真 ⇒ 队友被烧）
            string body = NovaMethodCode(SpawnSignature);
            string mutated = body.Replace("aoe.m_hitFriendly = VanillaNovaRules.HitFriendly;", "");

            Assert.DoesNotContain("aoe.m_hitFriendly", mutated);   // 自证变异真的发生
            Assert.False(InstanceFieldsBeforeActivation(mutated), "漏写友军字段必须被锁判红");
        }

        [Fact]
        public void AoeSetup_IsCalledOnce_WithCasterAsOwner()
        {
            Assert.True(SetupOwnerInvariant(NovaCode(), NovaMethodCode(SpawnSignature)));
        }

        [Fact]
        public void AoeSetup_OwnerNull_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(SpawnSignature);
            string mutated = body.Replace("aoe.Setup(caster,", "aoe.Setup(null,");

            Assert.DoesNotContain("aoe.Setup(caster,", mutated);   // 自证变异真的发生
            Assert.False(SetupOwnerInvariant(NovaCode(), mutated), "owner=null 必须被锁判红");
        }

        // ============================================================================================
        // ④ / ⑤ 根网络面与销毁链
        // ============================================================================================

        [Fact]
        public void RootZNetView_IsNeverStripped()
        {
            Assert.True(RootNViewInvariant(NovaCode()));
            Assert.Contains("根 ZNetView 绝不能剥", CoreRulesCode());
        }

        [Fact]
        public void RootZNetView_KeepStagingParent_Mutation_IsCaughtByLock()
        {
            string code = NovaCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "go.transform.SetParent(staging.transform, true);");

            Assert.DoesNotContain("go.transform.SetParent(null, true);", mutated);   // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "保留暂存父节点（不激活）必须被锁判红");
        }

        [Fact]
        public void RootZNetView_StripNestedNetworkFace_Mutation_IsCaughtByLock()
        {
            string code = NovaCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "MeteorFireballSync.StripNestedNetworkFace(go);\n                go.transform.SetParent(null, true);");

            Assert.Contains("StripNestedNetworkFace", mutated);   // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "剥网络面必须被锁判红");
        }

        [Fact]
        public void Spawn_DestroysThroughZNetDestroyUtil_NeverBareDestroy()
        {
            Assert.True(DestroyChainInvariant(NovaCode(), NovaMethodCode(SpawnSignature)));
        }

        [Fact]
        public void Spawn_BareDestroy_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(SpawnSignature);
            string mutated = body.Replace("ZNetDestroyUtil.ScheduleDestroyTree(go,",
                "ZNetScene.instance.Destroy(go); ZNetDestroyUtil.ScheduleDestroyTree(go,");

            Assert.Contains("ZNetScene.instance.Destroy", mutated);   // 自证变异真的发生
            Assert.False(DestroyChainInvariant(NovaCode(), mutated), "裸 ZNetScene.Destroy 必须被锁判红");
        }

        // ============================================================================================
        // ⑥ / ⑦ 保真：零染色（蓝点光）+ 不涨原版等级
        // ============================================================================================

        [Fact]
        public void Runtime_HasNoTintPath_NovaLightStaysVanillaBlue()
        {
            Assert.True(NoTintInvariant(NovaCode()),
                "原版新星点光是蓝紫（aoe_nova 0.070,0.757,0.992 / fx 0.228,0.457,1）⇒ 运行时不得出现染色代码");
        }

        [Fact]
        public void Runtime_OrangeTintCopiedFromBeam_Mutation_IsCaughtByLock()
        {
            // 变异：照 m11 光束抄一段点光调火橙进来（新星是蓝的，抄进来就是「想当然调橙」）
            string mutatedFile = NovaCode()
                + "\n        Light[] lights = go.GetComponentsInChildren<Light>(true);\n"
                + "        light.color = new Color(1f, 0.55f, 0.2f, 1f);\n";

            Assert.Contains("GetComponentsInChildren<Light>", mutatedFile);   // 自证变异真的发生
            Assert.False(NoTintInvariant(mutatedFile), "抄回点光染色必须被锁判红");
        }

        [Fact]
        public void BuildHitData_DoesNotDoubleDipVanillaSkillFactor()
        {
            Assert.True(SkillRaiseNeutralInvariant(NovaCode(), NovaMethodCode(BuildHitDataSignature)),
                "Aoe 对玩家 owner 会乘 GetRandomSkillFactor 并 RaiseSkill ⇒ m_skill 必须置 None");
        }

        [Fact]
        public void BuildHitData_ElementalMagic_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(BuildHitDataSignature);
            string mutated = body.Replace("hit.m_skill = Skills.SkillType.None;", "hit.m_skill = Skills.SkillType.ElementalMagic;");

            Assert.DoesNotContain("Skills.SkillType.None", mutated);   // 自证变异真的发生
            Assert.False(SkillRaiseNeutralInvariant(NovaCode(), mutated),
                "照光束写 ElementalMagic 必须被锁判红（会乘随机技能因子并涨原版等级）");
        }

        // ============================================================================================
        // ⑫ / ⑬ 档内值消费（G6）+ 水平拍平单源（V1）
        // ============================================================================================

        [Fact]
        public void SpawnAndCenterFor_ConsumeProfileValuesOnly()
        {
            Assert.True(ProfileValuesConsumedInvariant(NovaMethodCode(SpawnSignature), NovaMethodCode(CenterForSignature)),
                "跳数必须走 TickCountFor(profile.TtlSeconds, profile.HitIntervalSeconds)；落点必须走 profile.ForwardOffsetMeters/HeightMeters（禁写死 4.51f/0.36f/10 跳）");
        }

        [Fact]
        public void CenterFor_HardcodedOffset_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(CenterForSignature);
            string mutated = body.Replace("fwd * profile.ForwardOffsetMeters", "fwd * 4.51f");

            Assert.DoesNotContain("profile.ForwardOffsetMeters", mutated);   // 自证变异真的发生
            Assert.False(ProfileValuesConsumedInvariant(NovaMethodCode(SpawnSignature), mutated),
                "写死落点偏移必须被锁判红");
        }

        [Fact]
        public void Spawn_HardcodedTickCount_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(SpawnSignature);
            string mutated = body.Replace(
                "VanillaNovaRules.TickCountFor(profile.TtlSeconds, profile.HitIntervalSeconds)", "10");

            Assert.DoesNotContain("TickCountFor(profile.TtlSeconds", mutated);   // 自证变异真的发生
            Assert.False(ProfileValuesConsumedInvariant(mutated, NovaMethodCode(CenterForSignature)),
                "写死跳数必须被锁判红（改 ttl/interval 会静默不改伤害）");
        }

        // ---- ⑭ 跳数语义实例钉住（m14 端内回归 FAIL2） ----

        [Fact]
        public void Spawn_PinsTickSemanticsOnInstance_BeforeActivation()
        {
            Assert.True(TickPinsInvariant(NovaMethodCode(SpawnSignature)),
                "ttl/ttlMax/hitInterval/hitAfterTtl 必须全取 Core 档并在激活前写给实例（否则伤害摊分按档、实际跳动按 prefab）");
        }

        [Fact]
        public void Spawn_HitAfterTtlPinDropped_Mutation_IsCaughtByLock()
        {
            // 变异：删掉 hitAfterTtl 钉行 ⇒ ttl 到期可能补一跳（总量 = 设计 11/10）
            string body = NovaMethodCode(SpawnSignature);
            string mutated = body.Replace("aoe.m_hitAfterTtl = VanillaNovaRules.HitAfterTtl;", "");

            Assert.DoesNotContain("aoe.m_hitAfterTtl", mutated);   // 自证变异真的发生
            Assert.False(TickPinsInvariant(mutated), "丢掉 hitAfterTtl 钉行必须被锁判红");
        }

        [Fact]
        public void Spawn_TickPinMovedAfterActivation_Mutation_IsCaughtByLock()
        {
            // 变异：把 m_ttl / m_hitInterval 钉行挪到激活之后（Awake 已经按 prefab 值走过，钉了也不生效）
            string body = NovaMethodCode(SpawnSignature);
            string ttlLine = "aoe.m_ttl = profile.TtlSeconds;";
            string intervalLine = "aoe.m_hitInterval = profile.HitIntervalSeconds;";
            string activateLine = "go.transform.SetParent(null, true);";
            string mutated = body.Replace(ttlLine, "").Replace(intervalLine, "")
                .Replace(activateLine, activateLine + "\n" + ttlLine + "\n" + intervalLine);

            int activate = mutated.IndexOf(activateLine, StringComparison.Ordinal);
            int ttl = mutated.IndexOf(ttlLine, StringComparison.Ordinal);
            Assert.True(ttl > activate);   // 自证变异真的发生（钉行已晚于激活）
            Assert.False(TickPinsInvariant(mutated), "钉行晚于激活必须被锁判红");
        }

        [Fact]
        public void CenterFor_UsesHorizontalAimSingleSource()
        {
            Assert.True(HorizontalAimSingleSourceInvariant(NovaMethodCode(CenterForSignature)),
                "水平拍平必须复用 DdHorizontalAim.Flatten（m10 既有单源），禁本地再写一份拍平/退化回落");
        }

        [Fact]
        public void CenterFor_LocalFlattenCopy_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(CenterForSignature);
            string mutated = body.Replace(
                "Vector3 fwd = DdHorizontalAim.Flatten(caster.transform.forward, caster.transform.forward);",
                "Vector3 fwd = caster.transform.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;");

            Assert.Contains("1e-4f", mutated);   // 自证变异真的发生
            Assert.False(HorizontalAimSingleSourceInvariant(mutated), "本地抄一份拍平必须被锁判红");
        }

        // ============================================================================================
        // ⑧ 伤害链单源
        // ============================================================================================

        [Fact]
        public void TickDamageChain_IsSingleSourced()
        {
            Assert.True(DamageChainSingleSourceInvariant(NovaCode(), NovaMethodCode(TryBuildTickDamageSignature)));
        }

        [Fact]
        public void TickDamageChain_OrderingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把 MultiplyThenDivide 写回 DivideThenMultiply（与其余五份同形但位级不等 ⇒ 单跳 ULP 漂移）
            string body = NovaMethodCode(TryBuildTickDamageSignature);
            string mutated = body.Replace("totalPlanMultiplier, true, VanillaCarrierDoseNaming.SingleTick", "totalPlanMultiplier, false, VanillaCarrierDoseNaming.SingleTick");

            Assert.Contains("totalPlanMultiplier, false,", mutated);   // 自证变异真的发生
            Assert.False(DamageChainSingleSourceInvariant(NovaCode(), mutated), "次序写反必须被锁判红");
        }

        [Fact]
        public void TickDamageChain_HardcodedDivisor_Mutation_IsCaughtByLock()
        {
            // 变异：把跳数回落换成运行时字面量（丢派生单源 ⇒ 改 ttl/interval 时行为不跟）
            string body = NovaMethodCode(TryBuildTickDamageSignature);
            string mutated = body.Replace(
                "VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds)",
                "10");

            Assert.DoesNotContain("TickCountFor", mutated);   // 自证变异真的发生
            Assert.False(DamageChainSingleSourceInvariant(NovaCode(), mutated), "写死跳数/跳过分档必须被锁判红");
        }

        // ============================================================================================
        // ⑨ 演出消费 + 取件回落 + 剥离名单单源
        // ============================================================================================

        [Fact]
        public void Presentation_ConsumesCorePrefabsAndStripsViaSingleSource()
        {
            Assert.True(PresentationInvariant(NovaMethodCode(PlayPresentationSignature), FxCloneCode()));
        }

        [Fact]
        public void Presentation_VoicePrefabDropped_Mutation_IsCaughtByLock()
        {
            string body = NovaMethodCode(PlayPresentationSignature);
            string mutated = body.Replace("DdVanillaFxClone.SpawnAt(VanillaNovaRules.VoicePrefab", "// dropped(VoicePrefab");

            Assert.DoesNotContain("DdVanillaFxClone.SpawnAt(VanillaNovaRules.VoicePrefab", mutated);   // 自证变异真的发生
            Assert.False(PresentationInvariant(mutated, FxCloneCode()), "漏放原版吼声必须被锁判红");
        }

        [Fact]
        public void FxClone_LocalStripListCopy_Mutation_IsCaughtByLock()
        {
            // 变异：在克隆器里本地再抄一份剥离名单（同语义两处各写）
            string mutated = FxCloneCode() + "\n                if (c.GetType().Name == \"ZNetView\") continue;\n";

            Assert.Contains("ZNetView", mutated);   // 自证变异真的发生
            Assert.False(PresentationInvariant(NovaMethodCode(PlayPresentationSignature), mutated),
                "剥离名单本地抄一份必须被锁判红（单源 DragonBreathFxRules）");
        }

        // ============================================================================================
        // ⑩ 咆哮接线
        // ============================================================================================

        [Fact]
        public void TauntRoar_IsWiredByCasterSoulId()
        {
            Assert.True(TauntWiringInvariant(SoulSkillFxMethodCode(SpawnPresentationVfxSignature)));
        }

        [Fact]
        public void TauntRoar_RuntimeConsumesCoreTableAndConstants()
        {
            Assert.True(TauntRuntimeSingleSourceInvariant(MethodCode("src/BossRoarRuntime.cs", PlaySkillRowSignature)));
        }

        [Fact]
        public void TauntRoar_RuntimeHardcodedLift_Mutation_IsCaughtByLock()
        {
            // 变异：运行时把抬高量抄回字面量（同语义两处各写，正是合并统一要消灭的形态）
            string body = MethodCode("src/BossRoarRuntime.cs", PlaySkillRowSignature);
            string mutated = body.Replace("BossRoarRules.TauntSfxUpMeters", "1.4f");

            Assert.DoesNotContain("BossRoarRules.TauntSfxUpMeters", mutated);   // 自证变异真的发生
            Assert.False(TauntRuntimeSingleSourceInvariant(mutated), "运行时抄抬高量字面量必须被锁判红（单源 BossRoarRules）");
        }

        [Fact]
        public void TauntRoar_PlacedWithCoopBreathHint_Mutation_IsCaughtByLock()
        {
            // 变异：门控改用 plan.WuhunId（借行场景会误伤别家 Boss，正是 m10 踩过的坑）
            string body = SoulSkillFxMethodCode(SpawnPresentationVfxSignature);
            string mutated = body.Replace("casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul)",
                "ctx.Plan.WuhunId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive(ctx.Soul)");

            Assert.DoesNotContain("casterSoulId, ctx.Plan.SkillId, SkillTrueBodyState.IsActive", mutated);   // 自证变异真的发生
            Assert.False(TauntWiringInvariant(mutated), "按 wuhun_id 门控必须被锁判红");
        }

        // ============================================================================================
        // ⑪ Core 契约段落
        // ============================================================================================

        [Fact]
        public void CoreRules_KeepContractParagraphs()
        {
            Assert.True(CoreContractInvariant(CoreRulesCode()));
        }

        [Fact]
        public void CoreRules_ContractRemoved_Mutation_IsCaughtByLock()
        {
            string mutated = CoreRulesCode().Replace("根 ZNetView 绝不能剥", "根 ZNetView 可剥");

            Assert.DoesNotContain("根 ZNetView 绝不能剥", mutated);   // 自证变异真的发生
            Assert.False(CoreContractInvariant(mutated), "删掉契约段落必须被锁判红");
        }

        // ============================================================================================
        // ⑫ 数据锁：同键不得同时落在别的载体表上
        // ============================================================================================

        [Fact]
        public void Nova_KeyNotAlsoBeamFanRootObstacle()
        {
            // 「同键两处各写」是断环重灾区：本键是 Nova 类，绝不可是光束/扇形/根刺/陨石/障碍 tick。
            string key = VanillaNovaRules.MechanicKey;
            Assert.True(VanillaNovaRules.NovaProfileFor(key).Enabled);
            Assert.False(VanillaBeamRules.BeamProfileFor(key).Enabled);
            Assert.False(RootBarrageRules.RootBarrageProfileFor(key).Enabled);
            Assert.False(BossMechanicRules.VolleyFanProfileFor(key).Enabled);
            Assert.False(BossMechanicRules.MeteorProfileFor(key).Enabled);
            Assert.False(BossMechanicRules.TickProfileFor(key).Enabled);
            // 顺手锁住「机制表里它是 Nova 类」（不是 Zone / Volley）
            bool found = false;
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S05"))
            {
                if (spec.Key != key) continue;
                found = true;
                Assert.Equal(BossMechanicKind.Nova, spec.Kind);
            }
            Assert.True(found);
        }

        [Fact]
        public void Nova_KeyNotAlsoZone_GuardIsRealByProbe()
        {
            // 自证上一条的数据锁不是恒假：换一个确实落在别档的键读同一批判据（S05_volley 命中光束档）
            Assert.True(VanillaBeamRules.BeamProfileFor("S05_volley").Enabled);
            Assert.False(VanillaNovaRules.NovaProfileFor("S05_volley").Enabled);
        }

        private static string NovaMethodCodeOf(string relPath, string signature)
        {
            string[] parts = relPath.Split('/');
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(ReadSource(parts[0], parts[1]), signature));
        }

        private static string SoulSkillFxMethodCode(string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(ReadSource("src", "SoulSkillFx.cs"), signature));
        }
    }
}
