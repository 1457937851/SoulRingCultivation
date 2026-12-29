using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14-s06-queen 接线锁：蜂后三招（闪烁 / 穿刺 / 酸液）的**写盘事实**锁。
    // 为什么需要源码锁：这三招的运行时全部落在 Unity 宿主层（位移 / 瞬时伤害 / 原版 prefab 实例化），
    // 离线 xUnit 跑不到；规则面的等价性只能靠「源码里必须出现/必须不出现什么」+ 真文件变异自证来守。
    // 纪律：先 StripComments 再匹配（注释里出现同名字符串会假绿 —— m13 F2 教训）。
    public sealed class QueenWaveWiringLockTests
    {
        // ---------- 读取与工具 ----------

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

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

        private static string MethodCode(string signature, params string[] parts)
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource(parts), signature));
        }

        // ============================================================================================
        // 1. 闪烁：复用 08 位移内核（单实现，禁第二份位移数学）
        // ============================================================================================

        private const string ExecuteDashMoveSignature =
            "public static bool ExecuteDashMove(SkillExecutionContext ctx)";

        private const string KernelSignature =
            "private static bool ExecuteResolvedDashMove(SkillExecutionContext ctx, SkillDisplacementSpec spec,";

        private const string BlinkSignature =
            "public static bool TryCastMechanicBlink(Player caster, SoulState soul, string displayName)";

        // m16 起 Cast 多了 Core 档参数（PierceArea 泛化）；单跳结算下沉到 Strike，两条都要锁
        private const string PierceSignature =
            "public static bool Cast(Player caster, SoulState soul, SkillPrimitivePlan plan,";

        private const string PierceStrikeSignature =
            "internal static int Strike(Player caster, SoulState soul, SkillPrimitivePlan plan, BossPierceAreaProfile profile)";

        [Fact]
        public void Blink_GoesThroughSharedDisplacementKernel()
        {
            string body = MethodCode(BlinkSignature, "src", "TraversalRuntime.cs");

            // 必须走抽出来的共用内核（= CSV 魂技那条链的同一个实现）
            Assert.Contains("ExecuteResolvedDashMove(", body);
            // 目的地语义只能来自 Core 单源规格（禁宿主自拼 new SkillDisplacementSpec）
            Assert.Contains("SkillDisplacementRules.MechanicAimPointTeleportSpec", body);
            Assert.DoesNotContain("new SkillDisplacementSpec", body);
            // 距离预算只能来自 Core 常量（禁宿写字面量 20f / 40f 之类）
            Assert.Contains("QueenSkillRules.BlinkMaxDistanceMeters", body);
            // 纯位移：不结算计划载荷（settlePayloads 必须传 false）
            Assert.Contains("false, out landed", body);
        }

        [Fact]
        public void Blink_DoesNotReimplementMovementOrVanillaTeleport()
        {
            string body = MethodCode(BlinkSignature, "src", "TraversalRuntime.cs");

            // 禁自己写 transform / rigidbody（那正是「重写一份位移数学」的形态）
            Assert.DoesNotContain("transform.position =", body);
            Assert.DoesNotContain("MoveCharacterSafely", body);
            // 禁直放原版 TeleportAbility（锚点式，无锚点世界 = 空操作 + 自毁；只借它所在的 prefab 当视觉）
            Assert.DoesNotContain("TeleportAbility", body);
            Assert.DoesNotContain("TeleportTo", body);
            // 禁自己造 prefab 名字面量（单源在 QueenSkillRules）
            Assert.DoesNotContain("SeekerQueen_projectile_teleport", body);
        }

        [Fact]
        public void Blink_SpawnsFxAtBothEnds()
        {
            string body = MethodCode(BlinkSignature, "src", "TraversalRuntime.cs");
            // 起点 + 落点各一团（原版「消失/现身」双端演出）
            Assert.Equal(2, CountOf(body, "QueenSkillFx.SpawnTeleportBurst("));
            Assert.Contains("startPos", body);
        }

        [Fact]
        public void DisplacementKernel_IsTheOnlyPlaceThatSettlesPayloads()
        {
            string kernel = MethodCode(KernelSignature, "src", "TraversalRuntime.cs");
            // 载荷结算只能在 settlePayloads 判据内（闪烁传 false 时一行不结算）
            Assert.Contains("if (settlePayloads)", kernel);
            Assert.Equal(1, CountOf(kernel, "ApplyDashPayloads("));

            // 旧入口（CSV 魂技）必须仍然「结算载荷 + 用 distance 收口后的预算」调用内核
            // 2026-12-07 环系数波：distance 收口已上收为 EffectiveDashDistance（= ResolveMaxDistance × 环系数，6 米地板）
            string legacy = MethodCode(ExecuteDashMoveSignature, "src", "TraversalRuntime.cs");
            Assert.Contains("EffectiveDashDistance(ctx), true, out landed", legacy);
            // 缺省（两键都没写）仍原样透传旧位移实现，零行为变化
            Assert.Contains("SkillDashSweep.Execute(ctx);", legacy);
        }

        [Fact]
        public void DisplacementKernel_ToleratesNullPlan_ForMechanicEntry()
        {
            string kernel = MethodCode(KernelSignature, "src", "TraversalRuntime.cs");
            // 机制位 ctx.Plan == null ⇒ 方向解算不得直接调 ResolveDashDir（那只读 Plan.Targeting，会 NPE）
            Assert.Contains("if (ctx.Plan != null)", kernel);
            Assert.Contains("SkillDashSweep.ResolveDashDir(ctx)", kernel);
        }

        [Fact]
        public void Dispatch_TeleportKindRoutesToBlinkEntry()
        {
            string code = Code("src", "BossMechanicRuntime.cs");
            Assert.Contains("case BossMechanicKind.Teleport:", code);
            Assert.Contains("TraversalRuntime.TryCastMechanicBlink(", code);
            // 三态语义：landed ⇒ Done，否则 Failed（不许把「被拒」当成功记 CD）
            string body = MethodCode(
                "public static BossMechanicDispatchResult DispatchTeleport(Player caster, SoulState soul, BossMechanicSpec spec)",
                "src", "BossMechanicRuntime.cs");
            Assert.Contains("BossMechanicDispatchResult.Done", body);
            Assert.Contains("BossMechanicDispatchResult.Failed", body);
        }

        // ============================================================================================
        // 2. 原版演出直放纪律（QueenSkillFx）
        // ============================================================================================

        [Fact]
        public void QueenFx_UsesCoreConstantsForPrefabNames()
        {
            string code = Code("src", "QueenSkillFx.cs");
            Assert.Contains("QueenSkillRules.BlinkFxPrefab", code);
            Assert.Contains("QueenSkillRules.PierceFxPrefab", code);
            Assert.Contains("QueenSkillRules.BlinkFxLifetimeSeconds", code);
            Assert.Contains("QueenSkillRules.PierceFxLifetimeSeconds", code);
            // 宿主禁写 prefab 字面量（改名只改 Core 一处）
            Assert.DoesNotContain("\"SeekerQueen_projectile_teleport\"", code);
            Assert.DoesNotContain("\"fx_QueenPierceGround\"", code);
        }

        [Fact]
        public void QueenFx_FollowsParadigmCDiscipline()
        {
            string code = Code("src", "QueenSkillFx.cs");
            // 非激活暂存实例化（激活前摘组件的前提）
            Assert.Contains("staging.SetActive(false)", code);
            // 摘自毁计时器 + 摘 TeleportAbility（传送载体专用）
            Assert.Contains("GetComponentsInChildren<TimedDestruction>(true)", code);
            Assert.Contains("GetComponentsInChildren<TeleportAbility>(true)", code);
            // 销毁一律走递归 ZDO 清理，禁裸 Destroy
            Assert.Contains("ZNetDestroyUtil.ScheduleDestroyTree(", code);
            Assert.DoesNotContain("UnityEngine.Object.Destroy(go", code);
            // 根 ZNetView 不摘（队友可见的前提）：不得出现剥 ZNetView 的调用
            Assert.DoesNotContain("GetComponentsInChildren<ZNetView>", code);
        }

        // ============================================================================================
        // 2. 穿刺地面：几何来自 Core 单源、筛选与伤害走既有管线
        // ============================================================================================

        [Fact]
        public void Pierce_UsesCoreShapePlan_AndSharedTargetBridge()
        {
            // m16：形状由 Core 档构造函数给出（ToTargetingPlan），宿主仍**不得** new TargetingPlan(...)
            string body = MethodCode(PierceStrikeSignature, "src", "QueenPierceRuntime.cs");
            Assert.Contains("FrozenKingSkillRules.ToTargetingPlan(", body);
            // 选敌走既有几何桥（敌我/PvP/驯服判定只此一份）
            Assert.Contains("SkillTargetProvider.SelectTargets(", body);
            Assert.DoesNotContain("GetAllCharacters", body);
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("new TargetingPlan", code);
            // S06 档的形状仍由旧 Core 工厂派生（改那里 = 改蜂后几何，两边同源）
            string core = Code("src", "Core", "FrozenKingSkillRules.cs");
            Assert.Contains("QueenSkillRules.PierceArcDegrees", core);
            Assert.Contains("QueenSkillRules.PierceReachMeters", core);
        }

        [Fact]
        public void Pierce_DealsDamageThroughSharedPayloadPipeline()
        {
            string body = MethodCode(PierceStrikeSignature, "src", "QueenPierceRuntime.cs");
            // 伤害走既有载荷管线（禁自拼 HitData / 禁自己调 CombatDamageApplier）
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(", body);
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("new HitData", code);
            Assert.DoesNotContain("CombatDamageApplier", code);
            Assert.DoesNotContain("Character.Damage", code);
            // 每跳吃 Core 档给的份数（禁宿主乘系数）
            Assert.Contains("profile.PlanMultiplierPerJump", body);
        }

        [Fact]
        public void Pierce_SpawnsVanillaGroundFx_EvenWithNoTargets()
        {
            // m16：演出统一收口到 PlayFx（fx 名/寿命来自 Core 档），Cast 里**无条件**调用
            // ⇒ 0 命中照放（原版 Area 不管有没有人，地面照扎）；选敌判据已下沉到 Strike 内部。
            string body = MethodCode(PierceSignature, "src", "QueenPierceRuntime.cs");
            Assert.Contains("PlayFx(center, forward, profile)", body);
            Assert.DoesNotContain("selection.Characters.Count", body);
            // 档里的 fx 名/寿命来自 Core（宿主禁字面量）
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.Contains("profile.FxPrefab", code);
            // 寿命由演出层从档里取（SpawnPierceArea 内部消费），宿主 Cast 不写秒数
            Assert.Contains("FrozenKingSkillFx.SpawnPierceArea(", code);
        }

        [Fact]
        public void Dispatch_PierceAreaKindRoutesToPierceRuntime_WithBorrowFallback()
        {
            string code = Code("src", "BossMechanicRuntime.cs");
            Assert.Contains("case BossMechanicKind.PierceArea:", code);
            Assert.Contains("QueenPierceRuntime.Cast(", code);
            string body = MethodCode(
                "public static BossMechanicDispatchResult DispatchPierce(",
                "src", "BossMechanicRuntime.cs");
            // 档里写了借用 id 就必须有人消费：plan 为 null 时自行兜底解析（S06 档的 id 派生自 Core 常量）
            Assert.Contains("profile.BorrowSkillId", body);
            Assert.Contains("SkillPrimitiveRunner.TryGetPlan(", body);
            // 未登记档必须显式失败（防「机制键漂移 ⇒ 静默无反应」）
            Assert.Contains("FrozenKingSkillRules.PierceProfileFor(", body);
        }

        // ============================================================================================
        // 3. 酸液弹幕：范式 A 第三棒（剥孵化链 / 伤害链等价 / 分支位置）
        // ============================================================================================

        private const string SpitDamageSignature =
            "private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int burstCount,";

        private const string SpitFireShotSignature =
            "private void FireShot()";

        [Fact]
        public void Spit_StripsSpawnOnHit_BeforeSetup()
        {
            string body = MethodCode(SpitFireShotSignature, "src", "QueenSpitRuntime.cs");

            // ★ 命门：实例必须剥掉 m_spawnOnHit（否则命中 30% 概率孵出敌对 SeekerBrood，maxSpawned=30）
            Assert.Contains("proj.m_spawnOnHit = null;", body);
            // 必须在 Setup 之前剥：Setup 会读 m_spawnOnHit 决定是否把伤害清零（Projectile.cs:438）
            int stripAt = body.IndexOf("proj.m_spawnOnHit = null;", StringComparison.Ordinal);
            int setupAt = body.IndexOf("proj.Setup(", StringComparison.Ordinal);
            Assert.True(stripAt > 0 && setupAt > stripAt, "m_spawnOnHit 必须在 Setup 之前剥干净");
        }

        [Fact]
        public void Spit_AcceptsNoSpawnAbilityReferenceInWholeFile()
        {
            // 剥掉之后不得再出现任何「孵化载体」引用（写进来 = 孵化链又回到敌对路径）
            string code = Code("src", "QueenSpitRuntime.cs");
            Assert.DoesNotContain("SpitSpawnAbility", code);
            Assert.DoesNotContain("SpawnAbility", code);
            Assert.DoesNotContain("m_spawnOnHitChance", code);
        }

        [Fact]
        public void Spit_UsesCoreConstantsForPrefabAndTiming()
        {
            string code = Code("src", "QueenSpitRuntime.cs");
            Assert.Contains("QueenSkillRules.SpitBackupLifetimeSeconds", code);
            Assert.Contains("QueenSkillRules.SpitLaunchOffsetMeters", code);
            Assert.Contains("QueenSkillRules.SpitBallisticLiftMeters(", code);
            Assert.Contains("QueenSkillRules.SpitPerShotDamage(", code);
            Assert.Contains("QueenSkillRules.SpitTotalPlanMultiplier", code);
            // 宿主禁写 prefab 字面量（改名只改 Core 一处）
            Assert.DoesNotContain("\"SeekerQueen_projectile_spit\"", code);
        }

        [Fact]
        public void Spit_BackfillsFeel_AndDoesNotRaiseVanillaSkill()
        {
            string body = MethodCode(
                "private HitData BuildHitData(Projectile proj)",
                "src", "QueenSpitRuntime.cs");
            Assert.Contains("hit.m_skillRaiseAmount = 0f;", body);
            Assert.Contains("hit.m_pushForce = proj.m_attackForce;", body);
            Assert.Contains("hit.m_blockable = proj.m_blockable;", body);
            Assert.Contains("hit.m_dodgeable = proj.m_dodgeable;", body);
            Assert.Contains("hit.m_backstabBonus = proj.m_backstabBonus;", body);
            Assert.Contains("hit.SetAttacker(_caster);", body);
        }

        [Fact]
        public void Spit_KeepsResidualAndAoe_ByNotTouchingPrefabFields()
        {
            // 酸液原版手感 = aoe 1.5 溅射 + 命中残留 1s；剥/改这些字段等于改原版手感 ⇒ 全文件禁写这三个字段
            string code = Code("src", "QueenSpitRuntime.cs");
            Assert.DoesNotContain("m_aoe", code);
            Assert.DoesNotContain("m_stayAfterHitStatic", code);
            Assert.DoesNotContain("m_stayAfterHitDynamic", code);
            Assert.DoesNotContain("m_stayTTL", code);
        }

        [Fact]
        public void SpitDamageChain_DelegatesToSharedKernel_ThinCall()
        {
            // m17 泛化债收敛：酸液不再自己写一份注入链（旧锁 SpitDamageChain_IsLineByLineEquivalentToRootBarrage
            // 钉的「与根刺逐行同构」升级为「六份共用同一份 Core 内核」）—— 等价锁删掉，换本薄调用锁。
            string body = Canonical(MethodCode(SpitDamageSignature, "src", "QueenSpitRuntime.cs"));
            Assert.True(ThinKernelDelegationInvariant(body));
        }

        [Fact]
        public void SpitDamageChain_OwnArithmetic_Mutation_IsCaughtByLock()
        {
            // 变异：宿主自己再算一份 splitScale（= 旧双写复发）
            string body = Canonical(MethodCode(SpitDamageSignature, "src", "QueenSpitRuntime.cs"));
            string mutated = body.Replace("WarnOnce, out damage", "float splitScale = perShot / planTotal; WarnOnce, out damage");

            Assert.Contains("splitScale", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "宿主回写一份算术必须被薄调用锁判红");
        }

        [Fact]
        public void SpitDamageChain_OrderingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把次序改成「先乘后除」（位级不等；位级证据见 VanillaCarrierDoseRulesTests 两序锁）
            string body = Canonical(MethodCode(SpitDamageSignature, "src", "QueenSpitRuntime.cs"));
            string mutated = body.Replace("false, VanillaCarrierDoseNaming.PerShot", "true, VanillaCarrierDoseNaming.PerShot");

            Assert.Contains("true, VanillaCarrierDoseNaming.PerShot", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "次序漂移必须被薄调用锁判红");
        }

        /// <summary>
        /// 薄调用谓词（m17）：恰好一次内核调用、六个参数全对，且**任何算术/写伤害口都不在本体内**。
        /// 分四个短锚点而不是一整句：本文件 Canonical 只逐行 Trim（不压行内多空格），
        /// 多行调用用长句 Contains 会假红。
        /// </summary>
        private static bool ThinKernelDelegationInvariant(string canonicalBody)
        {
            if (string.IsNullOrEmpty(canonicalBody)) return false;
            return CountOf(canonicalBody, "DdVanillaCarrierDamage.TryBuildDose(") == 1
                && canonicalBody.Contains("soul, plan, burstCount, QueenSkillRules.SpitBurstCount,")
                && canonicalBody.Contains("QueenSkillRules.SpitTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,")
                && canonicalBody.Contains("WarnOnce, out damage, out planTotal, out perShot")
                && !canonicalBody.Contains("ComputePayloadCoeff")
                && !canonicalBody.Contains("ComputeSkillDamage")
                && !canonicalBody.Contains("WriteDamage")
                && !canonicalBody.Contains("splitScale")
                && !canonicalBody.Contains("PerShotDamage");
        }

        [Fact]
        public void DispatchVolley_SpitBranch_SitsBetweenRootBarrageAndFan()
        {
            string body = MethodCode(
                "public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)",
                "src", "BossMechanicRuntime.cs");

            // 锚点必须是**分支语句**（`else if (x.Enabled)`），不能是入口处的借用行兜底（那个 `if (x.Enabled)`
            // 出现在方法开头）—— 实测变异自证：用裸 `x.Enabled` 作锚点时把 spit 分支挪到 fan 之后**锁仍然绿**（假绿）。
            int beam = body.IndexOf("else if (beam.Enabled)", StringComparison.Ordinal);
            int root = body.IndexOf("else if (rootBarrage.Enabled)", StringComparison.Ordinal);
            int spit = body.IndexOf("else if (spit.Enabled)", StringComparison.Ordinal);
            int fan = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            int legacy = body.IndexOf("else\n            {", StringComparison.Ordinal);
            Assert.True(beam > 0, "找不到 beam 分支");
            Assert.True(root > beam, "根刺分支必须在 beam 之后");
            Assert.True(spit > root, "酸液分支必须在根刺之后（m14 插位）");
            Assert.True(fan > spit, "酸液分支必须在扇形之前");
            Assert.True(legacy > fan, "旧环状回落必须在最后");
            Assert.Contains("DdNovaRing.Spawn(point", body);   // 旧环状回落确实还在（不是拿空行当锚点）
            // 档位在入口处解析（与 beam/root 同构，禁在分支里再取一次档）
            Assert.Equal(1, CountOf(body, "QueenSkillRules.SpitProfileFor("));
        }

        // ============================================================================================
        // 4. 微补片（m14-s06-queen 三审）：单源断链 / 消费点 / 退费 / BuildHitData 等价
        // ============================================================================================

        [Fact]
        public void MechanicKeys_AreSingleSourced_NoLiteralInMechanicTable()
        {
            // V2/G4：机制键字面量只有 QueenSkillRules 一处；机制表散写 = 改常量时本表不跟，
            // 真身槽绑定与机制表就会对不上（玩家表现：按了没反应）。断言前先剔注释（注释里写着键名不算违规）。
            string rules = Code("src", "Core", "BossMechanicRules.cs");
            Assert.DoesNotContain("\"S06_teleport\"", rules);
            Assert.DoesNotContain("\"S06_pierce\"", rules);
            Assert.DoesNotContain("\"S06_volley\"", rules);
            Assert.Contains("QueenSkillRules.SpitMechanicKey", rules);
            Assert.Contains("QueenSkillRules.TeleportMechanicKey", rules);
            Assert.Contains("QueenSkillRules.PierceMechanicKey", rules);

            // 反向自证：键字面量确实只住在 Core 的 QueenSkillRules 里（真身映射表也不许散写）
            string map = Code("src", "Core", "TrueBodyInputRules.cs");
            Assert.DoesNotContain("\"S06_teleport\"", map);
            Assert.DoesNotContain("\"S06_pierce\"", map);
            Assert.DoesNotContain("\"S06_volley\"", map);
        }

        [Fact]
        public void Spit_HostConsumesCoreLaunchDirection_AndNeverComputesPitchItself()
        {
            // G1：抬升（含符号）只能在 Core 纯函数里算；宿主一旦自己摆角度就是「离线测不到」的回归面
            string code = Code("src", "QueenSpitRuntime.cs");
            Assert.Contains("QueenSkillRules.SpitLaunchDirection(", code);
            Assert.DoesNotContain("ATan2", code);
            Assert.DoesNotContain("Rad2Deg", code);
            Assert.DoesNotContain("AngleAxis(-", code);

            // 消费点必须是 Setup 的 velocity 方向（不是算完丢掉）
            string fireShot = MethodCode(SpitFireShotSignature, "src", "QueenSpitRuntime.cs");
            Assert.Contains("proj.Setup(_caster, shotDir * _profile.Speed", fireShot);
            string spawn = MethodCode(
                "public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, QueenSpitProfile profile)",
                "src", "QueenSpitRuntime.cs");
            Assert.Contains("QueenSkillRules.SpitLaunchDirection(", spawn);
            Assert.Contains("spit._dir = fwd;", spawn);
        }

        [Fact]
        public void HorizontalFlatten_IsSingleSourced_NoThirdInlineCopy()
        {
            // G4/V6：水平化（拍平→回落→再拍平→归一）复用全仓单源 DdHorizontalAim.Flatten
            // （真源在 src/SoulSkillFx.cs，m10 片 2.5 已收口；本波三处消费点全部改走它）
            string pierce = Code("src", "QueenPierceRuntime.cs");
            Assert.Contains("DdHorizontalAim.Flatten(", pierce);
            Assert.DoesNotContain("forward.y = 0f", pierce);

            string spawn = MethodCode(
                "public static bool Spawn(Player caster, SoulState soul, SkillPrimitivePlan plan, Vector3 aimCenter, QueenSpitProfile profile)",
                "src", "QueenSpitRuntime.cs");
            Assert.Contains("DdHorizontalAim.Flatten(", spawn);
            Assert.DoesNotContain("toAim.y = 0f", spawn);

            string kernel = MethodCode(KernelSignature, "src", "TraversalRuntime.cs");
            Assert.Contains("DdHorizontalAim.Flatten(ctx.AimPoint - startPos, caster.transform.forward)", kernel);

            // 单源本身只有一处定义（禁第三份内联实现：不得出现同名的第二个 class）
            string soul = Code("src", "SoulSkillFx.cs");
            Assert.Contains("internal static class DdHorizontalAim", soul);
            // 三个消费点各自**不得**再定义一份（期望 0 = 只消费不复制）
            Assert.Equal(0, CountOf(Code("src", "TraversalRuntime.cs"), "class DdHorizontalAim"));
            Assert.Equal(0, CountOf(Code("src", "QueenPierceRuntime.cs"), "class DdHorizontalAim"));
            Assert.Equal(0, CountOf(Code("src", "QueenSpitRuntime.cs"), "class DdHorizontalAim"));
        }

        [Fact]
        public void Pierce_FailureText_UsesCoreBorrowId_NoLiteral()
        {
            // V3：失败文案里的借用行必须引用常量（此前硬写 S06_A03，与 Core 档里两处口径）
            // m16：借用行改为按档取（S06 档的 BorrowSkillId 本身派生自 QueenSkillRules.PierceBorrowSkillId）
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("\"S06_A03\"", code);
            Assert.Contains("profile.BorrowSkillId", code);
        }

        [Fact]
        public void Blink_RejectDoesNotCommitCooldown_RefundPerRuling()
        {
            // G4/尘裁决：位移技被拒（太近/未探索/被挡/骑乘/死）不花 CD ⇒ Core 判据必须对 Teleport 返回 false
            Assert.False(BossMechanicRules.CommitsCooldownBeforeDispatch(BossMechanicKind.Teleport));
            // 其余机制保持旧行为（陨石天降同样延后记账；先记后分派的是剩下那些，防重入）
            Assert.False(BossMechanicRules.CommitsCooldownBeforeDispatch(BossMechanicKind.MeteorDescent));
            foreach (BossMechanicKind kind in Enum.GetValues(typeof(BossMechanicKind)))
            {
                if (kind == BossMechanicKind.Teleport || kind == BossMechanicKind.MeteorDescent) continue;
                Assert.True(BossMechanicRules.CommitsCooldownBeforeDispatch(kind),
                    kind + " 应保持「先记 CD 再分派」的旧行为");
            }
            // 记账点消费同一判据（不是只在 Core 里写着好看）
            string body = Code("src", "TrueBodyInput.cs");
            Assert.Contains("BossMechanicRules.CommitsCooldownBeforeDispatch(spec.Kind)", body);
            // CD 长度仍走单源（闪烁成功后仍是 6s，不因退费裁决而变 0）—— T4-a：入参取 25s 帧（= 改前旧默认）
            Assert.Equal(BossMechanicRules.MechanicCdSeconds, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Teleport, 25f), 4);
        }

        [Fact]
        public void BuildHitData_IsLineByLineEquivalentToRootBarrage()
        {
            // V4/G9：注入用 HitData 的组装是「第二份必须与第一份逐字等价」的典型（差一个字段就静默丢手感）
            const string sig = "private HitData BuildHitData(Projectile proj)";
            string spit = MethodCode(sig, "src", "QueenSpitRuntime.cs");
            string root = MethodCode(sig, "src", "RootBarrageRuntime.cs");

            Assert.True(spit.Length > 200 && root.Length > 200, "方法体过短（等价锁可能已失效）");
            // 差异行集合必须为空（两边逐字相同；注释已在 MethodCode 里剥掉）
            string a = Canonical(spit);
            string b = Canonical(root);
            Assert.Equal(b, a);

            // 自证等价不是空对空：两边都必须有这四处手感回填 + 不涨原版技能
            foreach (string line in new[]
                     {
                         "hit.m_pushForce = proj.m_attackForce;",
                         "hit.m_blockable = proj.m_blockable;",
                         "hit.m_dodgeable = proj.m_dodgeable;",
                         "hit.m_backstabBonus = proj.m_backstabBonus;",
                         "hit.m_skillRaiseAmount = 0f;",
                         "hit.SetAttacker(_caster);"
                     })
            {
                Assert.Contains(line, a);
                Assert.Contains(line, b);
            }
        }

        // ---------- 工具 ----------

        /// <summary>逐行 Trim 去空行（等价锁的比较口径；此处不做任何语义改写）。</summary>
        private static string Canonical(string methodCode)
        {
            // 用 (char)10 而不是转义序列：本文件曾被 heredoc 写盘吃掉转义符，纯字符码不会有这个坑
            var sb = new System.Text.StringBuilder();
            string[] lines = methodCode.Split((char)10);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                sb.Append(line).Append((char)10);
            }
            return sb.ToString();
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

        /// <summary>
        /// 伤害链等价比较的归一化：先把「档名」统一成同一个（两处只允许档名差异），再逐行 Trim 去空行。
        /// 与 <c>RootBarrageWiringLockTests.NormalizeForEquivalence</c> 同法（那边比 beam↔root，本处比 root↔spit）。
        /// </summary>
        private static string NormalizeForEquivalence(string methodCode, string from, string to)
        {
            string replaced = methodCode.Replace(from, to);
            var sb = new System.Text.StringBuilder();
            string[] lines = replaced.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
