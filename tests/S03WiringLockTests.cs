using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14「S03 邪骨恶灵真身剩余技能原版对齐」片 5：生产接线源码锁（宿主程序集引用 Unity，测试项目只能读源码）。
    //
    // **每条锁统一写法 =「谓词 + 变异真红」**（照 m11/m12 同范式）：判据抽成纯谓词，同一谓词既跑正本
    // （Assert.True）也跑**变异本**（Assert.False），并先自证变异真的发生。判据写空/写反会立刻露馅。
    // 所有取文本的入口一律先 `SourceLockKit.StripComments`（注释里同名串会满足 Contains = 假绿）。
    //
    // 锁面：
    //   ① DispatchVolley 分支顺序 skyStrike → beam → rootBarrage → aoeCloud → fan → 旧环状，且 aoeCloud 分支真调起放云；
    //   ①b 毒云档借用行兜底真被消费（TryGetPlan(cloud.BorrowSkillId)）；
    //   ② 放云：Aoe.Setup 唯一 + owner 必传施法者 + 根 ZNetView 不剥（正向锚「脱离非激活暂存」激活）；
    //   ③ 不涨原版技能级（m_canRaiseSkill=false + hit.m_skillRaiseAmount=0f）+ 注入只走 damage 块（不得消费 dot）；
    //   ④ 销毁链：原版 ttl 自毁为主 + ZNetDestroyUtil 兜底，禁裸销毁；暂存节点不泄漏；
    //   ⑤ 混合召：DispatchSummon 里混合召分支存在且**先于**单 prefab 真单位分支；生成走 SummonUnitRuntime.Spawn
    //      且 Boss 语义（真身窗口 on / 账本 off）；**零处**触碰原版 throw 载体与其 m_spawnOnHit（会召敌对单位）；
    //   ⑥ CD 长度走「按机制键」解析（禁退回只看 kind —— 那会让毒云 28s 变 6s）；
    //   ⑦ 重拳演出：起手音调用点存在且**在 Execute 之后**（技能没发出去就不该出声）。
    public sealed class S03WiringLockTests
    {
        private const string DispatchVolleySignature =
            "public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)";

        private const string DispatchSummonSignature =
            "public static bool DispatchSummon(Player caster, SoulState soul, BossMechanicSpec spec)";

        private const string AoeSpawnSignature =
            "public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 center, VanillaAoeCloudProfile profile)";

        private const string MixedSpawnSignature =
            "public static int SpawnMixedFor(Player caster, SoulState soul, BossMechanicSpec spec)";

        private const string CastMonsterMechanicSignature =
            "private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)";

        private const string CastMonsterAttackSignature =
            "private static bool CastMonsterAttack(Player player, SoulState soul, int key, float fixedCd,";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string MethodBody(string file, string signature)
        {
            return SourceLockKit.StripComments(SourceLockKit.ExtractMethodBody(ReadSource("src", file), signature));
        }

        private static string FileCode(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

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

        /// <summary>① 分支顺序 skyStrike → beam → rootBarrage → aoeCloud → fan → 旧环状回落，且 aoeCloud 分支真调起放云。</summary>
        private static bool DispatchOrderInvariant(string body)
        {
            int sky = body.IndexOf("if (skyStrike)", StringComparison.Ordinal);
            int beam = body.IndexOf("else if (beam.Enabled)", StringComparison.Ordinal);
            int root = body.IndexOf("else if (rootBarrage.Enabled)", StringComparison.Ordinal);
            int cloud = body.IndexOf("else if (cloud.Enabled)", StringComparison.Ordinal);
            int fan = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            int fallback = body.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            bool wired = body.Contains("VanillaAoeCloudRuntime.Spawn(caster, soul, plan, center, cloud)")
                && body.Contains("VanillaAoeCloudRules.CloudProfileFor(spec.Key)");
            return wired && sky >= 0 && beam > sky && root > beam && cloud > root && fan > cloud && fallback > fan;
        }

        /// <summary>①b 借用兜底：plan==null 时按 cloud 档 BorrowSkillId 自行解析（真消费）。</summary>
        private static bool BorrowFallbackInvariant(string body)
        {
            return body.Contains("plan == null && cloud.Enabled")
                && body.Contains("SkillPrimitiveRunner.TryGetPlan(cloud.BorrowSkillId");
        }

        /// <summary>② 放云：Aoe.Setup 唯一 + owner 必传施法者 + 根 ZNetView 不剥 + 脱离暂存激活。</summary>
        private static bool AoeSetupInvariant(string body)
        {
            return CountOf(body, ".Setup(") == 1
                && body.Contains("aoe.Setup(caster, Vector3.zero, -1f, hit, null, null);")
                && body.Contains("go.transform.SetParent(null, true);")
                && !body.Contains("DestroyImmediate")
                && !body.Contains("Destroy(nv)")
                && !body.Contains("RemoveComponent");
        }

        /// <summary>
        /// ②b 只打敌人（m14 微补 F2）：`m_hitFriendly`/`m_hitProps` 必须在**激活前**翻 false
        /// （否则云会毒自己召的骷髅/软泥、tamed 友军与玩家建筑 = 旧毒域 enemy-only 语义回归）。
        /// </summary>
        private static bool EnemyOnlyInvariant(string body)
        {
            int friendly = body.IndexOf("aoe.m_hitFriendly = false;", StringComparison.Ordinal);
            int props = body.IndexOf("aoe.m_hitProps = false;", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            int setup = body.IndexOf("aoe.Setup(caster,", StringComparison.Ordinal);
            return friendly >= 0 && props > friendly && setup > props && activate > setup;
        }

        /// <summary>
        /// ②c 存档残留防线（m14 微补 F1）：必须写 **实例 `ZNetView.m_persistent`**（Awake 会拷进 ZDO），
        /// 且写在激活之前；**禁写 `zdo.Persistent`**（staging 非激活 ⇒ ZDO 未建 ⇒ `IsValid()` 恒 false = 死代码）。
        /// </summary>
        private static bool PersistentGuardInvariant(string body)
        {
            int write = body.IndexOf("nv.m_persistent = false;", StringComparison.Ordinal);
            int activate = body.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
            return write >= 0 && activate > write
                && body.Contains("nv.m_persistent")
                && !body.Contains("zdo.Persistent")
                && !body.Contains("GetZDO()");
        }

        /// <summary>③ 不涨原版技能级 + 只消费 damage 块（不得把 dot 喂进毒云）。
        /// <para>
        /// m17 泛化债收敛：伤害链主体已搬进 Core 内核 + 胶水 => 本谓词改为**跨文件**——宿主只验证「只剩一次内核调用
        /// + 零算术回流 + 档内每跳换算仍被日志消费」；「只消费 damage 块」的过滤随属性链搬到胶水
        /// <c>src/DdVanillaCarrierDamage.cs</c> 单源，一并在这里钉住（否则过滤去哪了无人看守）。**计数锁 == 1（闸门 G3）**：裸 <c>Contains</c> 对本文件里再长一处内核调用（另一条链 / 旁路重试）仍会绿，而「多一处调用」正是单源化最怕的回退形态。
        /// </para>
        /// </summary>
        private static bool DamageInjectionInvariant(string fileCode, string glueCode)
        {
            return fileCode.Contains("aoe.m_canRaiseSkill = false;")
                && fileCode.Contains("hit.m_skillRaiseAmount = 0f;")
                && fileCode.Contains("hit.m_skill = Skills.SkillType.None;")
                && !fileCode.Contains("SkillType.ElementalMagic")   // m14 合并裁决：与 S05 统一 None，禁回退技能税口径
                && fileCode.Contains("hit.SetAttacker(caster);")
                && CountOf(fileCode, "DdVanillaCarrierDamage.TryBuildDose(") == 1
                && !fileCode.Contains("ComputePayloadCoeff")
                && !fileCode.Contains("ComputeSkillDamage")
                && !fileCode.Contains("WriteDamage")
                && !fileCode.Contains("splitScale")
                && glueCode != null
                && glueCode.Contains("p.Kind != SkillPayloadKind.Damage")
                && !glueCode.Contains("SkillPayloadKind.Dot")
                && fileCode.Contains("VanillaAoeCloudRules.PerTickDamage(planTotal, VanillaAoeCloudRules.TickCount)");
        }

        /// <summary>便利重载（胶水取仓内真文件；变异本传给第二参时走上面那条）。</summary>
        private static bool DamageInjectionInvariant(string fileCode)
        {
            return DamageInjectionInvariant(fileCode, FileCode("src", "DdVanillaCarrierDamage.cs"));
        }

        /// <summary>④ 销毁链：兜底销毁 + 暂存回收 + 文件级无裸销毁。</summary>
        private static bool DestroyChainInvariant(string fileCode, string spawnBody)
        {
            bool spawn = spawnBody.Contains("ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaAoeCloudRules.BackupLifetimeSeconds);")
                && spawnBody.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(staging);")
                && !spawnBody.Contains("Object.Destroy")
                && !spawnBody.Contains("ZNetScene.instance.Destroy");
            bool file = !fileCode.Contains("Object.Destroy")
                && !fileCode.Contains("ZNetScene.instance.Destroy")
                && !fileCode.Contains("UnityEngine.Object.Destroy");
            return spawn && file;
        }

        /// <summary>⑤ 混合召：分支先于单 prefab 真单位分支 + 走通用真单位服务 + Boss 语义 + 零触碰 throw 载体。</summary>
        private static bool MixedSummonInvariant(string dispatchBody, string mixedSpawnBody, string runtimeFileCode)
        {
            int mixedBranch = dispatchBody.IndexOf("if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            int singleBranch = dispatchBody.IndexOf("if (BossMechanicRules.SummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            bool ordered = mixedBranch >= 0 && singleBranch > mixedBranch;
            bool routed = dispatchBody.Contains("BossSummonUnitRuntime.SpawnMixedFor(caster, soul, spec)");
            bool spread = mixedSpawnBody.Contains("BossMechanicRules.ComputeObstacleOffsets(")
                && mixedSpawnBody.Contains("BossMechanicRules.MixedSummonSpreadRadiusMeters")
                && !mixedSpawnBody.Contains("137.5f")
                && !mixedSpawnBody.Contains("1.2f");
            bool pool = mixedSpawnBody.Contains("BossMechanicRules.MixedSummonPrefabsFor(spec.Key)")
                && mixedSpawnBody.Contains("BossMechanicRules.MixedSummonPrefabAt(spec.Key, UnityEngine.Random.Range(0, int.MaxValue))")
                && mixedSpawnBody.Contains("BossMechanicRules.MixedSummonPerCast");
            bool bossSemantics = mixedSpawnBody.Contains("SummonUnitRuntime.Spawn(caster, prefabName, pos, cap, ttl, spec.Key,")
                && mixedSpawnBody.Contains("bindTrueBodyWindow: true")
                && mixedSpawnBody.Contains("registerInLedger: false");
            // 铁律：绝不直放原版投掷/召怪载体（SpawnAbility 不友方化 ⇒ 会召出敌对单位），也不得剥/写 m_spawnOnHit
            bool noVanillaThrow = !runtimeFileCode.Contains("bonemass_spawn")
                && !runtimeFileCode.Contains("bonemass_throw_projectile")
                && !runtimeFileCode.Contains("m_spawnOnHit")
                && !mixedSpawnBody.Contains("bonemass_spawn")
                && !mixedSpawnBody.Contains("SpawnAbility");
            return ordered && routed && pool && spread && bossSemantics && noVanillaThrow;
        }

        /// <summary>⑥ CD 长度按机制键解析（覆盖表生效），且不得退回只看 kind。
        /// T4-a（需求 truebody-v1 §E1/E5）：解析入口多一个**本次时长快照**参数（DurationSeconds），
        /// 形状锁随之更新——返回值本身就含时长语义，不再有「只看 kind 不带时长」的退路。</summary>
        private static bool MechanicCdInvariant(string castAttackBody)
        {
            return castAttackBody.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)")
                && !castAttackBody.Contains("BossMechanicRules.ResolveMechanicCdSeconds(spec.Kind)");
        }

        /// <summary>
        /// ⑦ 重拳起手音：只在 Execute **真返回 true** 时出声（m14 微补 nit-1），且调用点在 Execute 之后。
        /// </summary>
        private static bool MeleeSfxInvariant(string castAttackBody)
        {
            int execute = castAttackBody.IndexOf("executed = SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx);", StringComparison.Ordinal);
            int play = castAttackBody.IndexOf("if (executed) DdBossMeleeSfx.PlayCast(player, soul.SoulId, binding.Value.SkillId);", StringComparison.Ordinal);
            return execute >= 0 && play > execute;
        }

        // ============================================================================================
        // ① DispatchVolley 分支顺序
        // ============================================================================================

        [Fact]
        public void DispatchVolley_AoeCloudBranch_SitsBetweenRootBarrageAndFan()
        {
            Assert.True(DispatchOrderInvariant(MethodBody("BossMechanicRuntime.cs", DispatchVolleySignature)),
                "DispatchVolley 分支顺序必须是 skyStrike → beam → rootBarrage → aoeCloud → fan → 旧环状，且 aoeCloud 分支真调起放云");
        }

        [Fact]
        public void DispatchVolley_AoeCloudAfterFan_Mutation_IsCaughtByLock()
        {
            string body = MethodBody("BossMechanicRuntime.cs", DispatchVolleySignature);
            int cloudAt = body.IndexOf("else if (cloud.Enabled)", StringComparison.Ordinal);
            int fanAt = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            Assert.True(cloudAt >= 0 && fanAt > cloudAt);
            string mutated = body.Substring(0, cloudAt) + body.Substring(fanAt) + body.Substring(cloudAt, fanAt - cloudAt);

            Assert.Contains("else if (cloud.Enabled)", mutated);   // 自证变异真的发生（分支还在，只是位置变了）
            Assert.False(DispatchOrderInvariant(mutated), "顺序颠倒后锁必须判红");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_IsReallyConsumed()
        {
            Assert.True(BorrowFallbackInvariant(MethodBody("BossMechanicRuntime.cs", DispatchVolleySignature)),
                "plan==null 必须按 cloud.BorrowSkillId 自行 TryGetPlan 兜底（否则 BorrowSkillId 就是写了没人消费的断环）");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_Mutation_IsCaughtByLock()
        {
            string body = MethodBody("BossMechanicRuntime.cs", DispatchVolleySignature);
            string mutated = body.Replace("SkillPrimitiveRunner.TryGetPlan(cloud.BorrowSkillId", "Ignore(cloud.BorrowSkillId");

            Assert.DoesNotContain("SkillPrimitiveRunner.TryGetPlan(cloud.BorrowSkillId", mutated);
            Assert.False(BorrowFallbackInvariant(mutated), "删掉借用行兜底后锁必须判红");
        }

        // ============================================================================================
        // ② / ③ 放云：Setup 唯一 + 根网络面 + 伤害注入
        // ============================================================================================

        [Fact]
        public void AoeCloud_SetupOnce_WithCasterAsOwner_AndRootNViewKept()
        {
            Assert.True(AoeSetupInvariant(MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature)));
        }

        [Fact]
        public void AoeCloud_OwnerNull_Mutation_IsCaughtByLock()
        {
            string body = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = body.Replace("aoe.Setup(caster,", "aoe.Setup(null,");

            Assert.DoesNotContain("aoe.Setup(caster,", mutated);
            Assert.False(AoeSetupInvariant(mutated), "owner=null 必须被锁判红");
        }

        [Fact]
        public void AoeCloud_KeepStagingParent_Mutation_IsCaughtByLock()
        {
            // 变异：不脱离暂存（实例永远不激活 ⇒ 毒云不出、AWake 不跑）
            string body = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = body.Replace("go.transform.SetParent(null, true);", "go.transform.SetParent(staging.transform, true);");

            Assert.DoesNotContain("go.transform.SetParent(null, true);", mutated);
            Assert.False(AoeSetupInvariant(mutated), "保留暂存父节点（不激活）必须被锁判红");
        }

        [Fact]
        public void AoeCloud_DamageInjection_IsSingleSourcedAndDoesNotRaiseSkill()
        {
            Assert.True(DamageInjectionInvariant(FileCode("src", "VanillaAoeCloudRuntime.cs")));
        }

        [Fact]
        public void AoeCloud_SkillRaiseMutation_IsCaughtByLock()
        {
            string code = FileCode("src", "VanillaAoeCloudRuntime.cs");
            string mutated = code.Replace("aoe.m_canRaiseSkill = false;", "aoe.m_canRaiseSkill = true;");

            Assert.DoesNotContain("aoe.m_canRaiseSkill = false;", mutated);
            Assert.False(DamageInjectionInvariant(mutated), "允许涨原版技能级必须被锁判红");
        }

        [Fact]
        public void AoeCloud_DotPayloadConsumption_Mutation_IsCaughtByLock()
        {
            // 变异：把 dot 块也喂进毒云（原版毒云零 SE ⇒ 越界实现必须被锁判红）。
            // m17 起「只消费 damage 块」的过滤随属性链搬到胶水单源（src/DdVanillaCarrierDamage.cs），
            // 所以变异点在胶水，宿主侧保持不变（否则变的是不存在的代码 = 假绿）。
            string glue = FileCode("src", "DdVanillaCarrierDamage.cs");
            string mutated = glue.Replace("p.Kind != SkillPayloadKind.Damage", "p.Kind != SkillPayloadKind.Dot");

            Assert.DoesNotContain("p.Kind != SkillPayloadKind.Damage", mutated);   // 自证变异真的发生
            Assert.False(
                DamageInjectionInvariant(FileCode("src", "VanillaAoeCloudRuntime.cs"), mutated),
                "把 dot 块消费进毒云必须被锁判红");
        }

        // ============================================================================================
        // ②b / ②c 只打敌人 + 存档残留防线（m14 微补 F2 / F1）
        // ============================================================================================

        [Fact]
        public void AoeCloud_IsEnemyOnly_AndFlipsBeforeActivation()
        {
            Assert.True(EnemyOnlyInvariant(MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature)),
                "m_hitFriendly/m_hitProps 必须在 Setup 之前翻 false（旧毒域 enemy-only 语义）");
        }

        [Fact]
        public void AoeCloud_HitFriendlyMutation_IsCaughtByLock()
        {
            string body = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = body.Replace("aoe.m_hitFriendly = false;", "aoe.m_hitFriendly = true;");

            Assert.DoesNotContain("aoe.m_hitFriendly = false;", mutated);   // 自证变异真的发生
            Assert.False(EnemyOnlyInvariant(mutated), "放开友伤必须被锁判红");
        }

        [Fact]
        public void AoeCloud_HitPropsMutation_IsCaughtByLock()
        {
            string body = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = body.Replace("aoe.m_hitProps = false;", "aoe.m_hitProps = true;");

            Assert.DoesNotContain("aoe.m_hitProps = false;", mutated);
            Assert.False(EnemyOnlyInvariant(mutated), "会打建筑/道具必须被锁判红");
        }

        [Fact]
        public void AoeCloud_PersistentGuard_WritesInstanceFieldBeforeActivation()
        {
            Assert.True(PersistentGuardInvariant(MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature)),
                "必须写 nv.m_persistent 且写在激活前；写 zdo.Persistent 是死代码（staging 无 ZDO）");
        }

        [Fact]
        public void AoeCloud_PersistentGuard_DeadCodeMutation_IsCaughtByLock()
        {
            // 变异：退回旧死代码写法（非激活态拿 ZDO 翻 Persistent）
            string body = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = body.Replace("nv.m_persistent = false;", "nv.GetZDO().Persistent = false;");

            Assert.DoesNotContain("nv.m_persistent = false;", mutated);   // 自证变异真的发生
            Assert.False(PersistentGuardInvariant(mutated), "写 zdo.Persistent（死代码）必须被锁判红");
        }

        // ============================================================================================
        // ④ 销毁链
        // ============================================================================================

        [Fact]
        public void AoeCloud_DestroyGoesThroughZNetDestroyUtil()
        {
            Assert.True(DestroyChainInvariant(FileCode("src", "VanillaAoeCloudRuntime.cs"),
                MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature)));
        }

        [Fact]
        public void AoeCloud_BareDestroy_Mutation_IsCaughtByLock()
        {
            string spawn = MethodBody("VanillaAoeCloudRuntime.cs", AoeSpawnSignature);
            string mutated = spawn.Replace("ZNetDestroyUtil.SafeDestroyZNetTree(staging);", "Object.Destroy(staging);");

            Assert.DoesNotContain("ZNetDestroyUtil.SafeDestroyZNetTree(staging);", mutated);
            Assert.False(DestroyChainInvariant(FileCode("src", "VanillaAoeCloudRuntime.cs"), mutated), "裸销毁必须被锁判红");
        }

        // ============================================================================================
        // ⑤ 混合召接线（含「绝不直放 throw 载体」铁律）
        // ============================================================================================

        [Fact]
        public void MixedSummon_RoutedBeforeSinglePrefabPath_AndNeverInstantiatesVanillaSpawner()
        {
            Assert.True(MixedSummonInvariant(
                MethodBody("BossMechanicRuntime.cs", DispatchSummonSignature),
                MethodBody("BossSummonUnitRuntime.cs", MixedSpawnSignature),
                FileCode("src", "BossSummonUnitRuntime.cs")));
        }

        [Fact]
        public void MixedSummon_OrderMutation_IsCaughtByLock()
        {
            // 变异：把混合召分支挪到单 prefab 真单位分支之后（S03_mixsummon 会被前者先吃掉 = 永不执行）
            string body = MethodBody("BossMechanicRuntime.cs", DispatchSummonSignature);
            int mixedAt = body.IndexOf("if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            int singleAt = body.IndexOf("if (BossMechanicRules.SummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            Assert.True(mixedAt >= 0 && singleAt > mixedAt);
            string mutated = body.Substring(0, mixedAt) + body.Substring(singleAt) + body.Substring(mixedAt, singleAt - mixedAt);

            Assert.Contains("if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))", mutated);   // 自证变异真的发生
            Assert.False(MixedSummonInvariant(mutated,
                MethodBody("BossSummonUnitRuntime.cs", MixedSpawnSignature),
                FileCode("src", "BossSummonUnitRuntime.cs")), "顺序颠倒后锁必须判红");
        }

        [Fact]
        public void MixedSummon_VanillaSpawnerInstantiation_Mutation_IsCaughtByLock()
        {
            // 变异：直放原版召怪载体（SpawnAbility 不友方化 ⇒ 召出敌对单位）
            string body = MethodBody("BossSummonUnitRuntime.cs", MixedSpawnSignature);
            string mutated = body.Replace("SummonUnitRuntime.Spawn(caster, prefabName,",
                "SummonUnitRuntime.Spawn(caster, \"bonemass_spawn\",");

            Assert.DoesNotContain("SummonUnitRuntime.Spawn(caster, prefabName,", mutated);
            Assert.False(MixedSummonInvariant(
                MethodBody("BossMechanicRuntime.cs", DispatchSummonSignature), mutated,
                SourceLockKit.StripComments(ReadSource("src", "BossSummonUnitRuntime.cs").Replace("prefabName", "bonemass_spawn"))),
                "直放原版召怪载体必须被锁判红");
        }

        [Fact]
        public void MixedSummon_LedgerAndWindowSemantics_Mutation_IsCaughtByLock()
        {
            // 变异：进账本（会与工坊预算闸纠缠）+ 不随真身窗口收尾
            string body = MethodBody("BossSummonUnitRuntime.cs", MixedSpawnSignature);
            string mutated = body.Replace("bindTrueBodyWindow: true", "bindTrueBodyWindow: false")
                                 .Replace("registerInLedger: false", "registerInLedger: true");

            Assert.Contains("bindTrueBodyWindow: false", mutated);   // 自证变异真的发生
            Assert.False(MixedSummonInvariant(
                MethodBody("BossMechanicRuntime.cs", DispatchSummonSignature), mutated,
                FileCode("src", "BossSummonUnitRuntime.cs")), "Boss 召唤语义被改必须被锁判红");
        }

        // ============================================================================================
        // ⑥ CD 长度按机制键
        // ============================================================================================

        [Fact]
        public void MechanicCd_UsesPerKeyResolution()
        {
            Assert.True(MechanicCdInvariant(MethodBody("TrueBodyInput.cs", CastMonsterMechanicSignature)));
        }

        [Fact]
        public void MechanicCd_KindOnly_Mutation_IsCaughtByLock()
        {
            string body = MethodBody("TrueBodyInput.cs", CastMonsterMechanicSignature);
            string mutated = body.Replace("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)",
                "BossMechanicRules.ResolveMechanicCdSeconds(spec.Kind)");

            Assert.DoesNotContain("ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)", mutated);
            Assert.False(MechanicCdInvariant(mutated), "退回只看 kind 必须被锁判红（毒云 28s 会变缩放档 / S08 横扫 3s 会被砍半）");
        }

        // ============================================================================================
        // ⑦ 重拳演出调用点
        // ============================================================================================

        [Fact]
        public void MeleeSfx_PlaysAfterSuccessfulExecute()
        {
            Assert.True(MeleeSfxInvariant(MethodBody("TrueBodyInput.cs", CastMonsterAttackSignature)));
        }

        [Fact]
        public void MeleeSfx_BeforeExecute_Mutation_IsCaughtByLock()
        {
            string call = "if (executed) DdBossMeleeSfx.PlayCast(player, soul.SoulId, binding.Value.SkillId);";
            string body = MethodBody("TrueBodyInput.cs", CastMonsterAttackSignature);
            Assert.Contains(call, body);
            // 变异：把这一行整体搬到 Execute 之前（顺序颠倒 = 技能没发先出声）
            string mutated = body.Replace(call, "").Replace(
                "executed = SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx);",
                call + " executed = SkillPrimitiveRunner.Execute(player, soul, plan, null, out castCtx);");

            Assert.Contains(call + " executed = ", mutated);   // 自证变异真的发生
            Assert.False(MeleeSfxInvariant(mutated), "起手音抢在 Execute 之前必须被锁判红");
        }

        [Fact]
        public void MeleeSfx_IgnoresExecuteReturnValue_Mutation_IsCaughtByLock()
        {
            // 变异：无条件出声（Execute 内部失败也响 = 假反馈）
            string body = MethodBody("TrueBodyInput.cs", CastMonsterAttackSignature);
            string mutated = body.Replace("if (executed) DdBossMeleeSfx.PlayCast(player, soul.SoulId, binding.Value.SkillId);",
                "DdBossMeleeSfx.PlayCast(player, soul.SoulId, binding.Value.SkillId);");

            Assert.DoesNotContain("if (executed) DdBossMeleeSfx", mutated);   // 自证变异真的发生
            Assert.False(MeleeSfxInvariant(mutated), "无条件出声必须被锁判红");
        }
    }
}
