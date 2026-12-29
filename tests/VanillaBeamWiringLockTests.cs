using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // m11「原版载体直放」试点 · 生产接线源码锁（宿主程序集引用 Unity，测试项目只能读源码，本仓库既有范式）。
    //
    // **每条锁的写法统一为「谓词 + 变异真红」**：把判据抽成一个纯谓词，同一谓词既跑正本（Assert.True）、
    // 也跑**变异本**（Assert.False），并先自证变异真的发生（正本里能找到、变异本里找不到）。
    // 这样变异断言不是「改个字符串再自夸」，而是真喂进判据 —— 判据写空/写错方向会立刻露馅（V2 改造）。
    //
    // 锁面：
    //   ① DispatchVolley 分支顺序 skyStrike → beam → fan → 旧环状回落，且分支真的调起光束驱动；
    //   ①b V1：beam 档自带 BorrowSkillId 的兜底解析真被消费（TryGetPlan，非摆设）；
    //   ② Projectile.Setup 调用点唯一且 owner 必传施法者；
    //   ③ HitData.m_skillRaiseAmount = 0f（不涨原版元素魔法等级）；
    //   ④ 销毁一律 ZNetDestroyUtil（禁裸 Object.Destroy / 裸 ZNetScene.Destroy）；
    //   ⑤ 根 ZNetView 不剥（禁 DestroyImmediate / StripNestedNetworkFace / GetComponent<ZNetView>()，正向锚 SetParent 脱离暂存）；
    //   ⑥ HitData 注入链四件套（交付倍率 1 / 单发换算 / m_onHit 补减速 / 原版手感回填）；
    //   ⑦ G5 熔断（catch 带日志 + 置满发数自杀）；
    //   ⑧ V7 委托悬空守卫（OnBeamHit 首行 this == null）；
    //   ⑨ V11 起射偏移走 Core 常量（运行时禁写字面量 0.4f）；
    //   ⑩ Core 契约段落存在（「根 ZNetView 绝不能剥」）；
    //   ⑪ 点光火橙（尘微补裁决 2）：常量锁（RGBA 四值）+ FireShot 前置消费锁（激活前改、只碰 Point light）——
    //      常量锁放在本文件而非 RulesTests，是本趟微补「≤4 文件」的约束所致（值域极短、无 Unity 依赖）。
    //
    // 说明：⑩ 是文本存在性锁（守护范式文档不掉），不是行为锁；行为面靠端内验收。
    public sealed class VanillaBeamWiringLockTests
    {
        private const string DispatchVolleySignature =
            "public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)";

        private const string FireShotSignature = "private void FireShot()";

        private const string OnBeamHitSignature =
            "private void OnBeamHit(Collider collider, Vector3 hitPoint, bool water)";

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

        private static string RuntimeRaw()
        {
            return ReadSource("src", "VanillaBeamRuntime.cs");
        }

        private static string RuntimeCode()
        {
            return SourceLockKit.StripComments(RuntimeRaw());
        }

        private static string DispatchBody()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), DispatchVolleySignature));
        }

        private static string FireShotBody()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(RuntimeRaw(), FireShotSignature));
        }

        private static string OnBeamHitBody()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(RuntimeRaw(), OnBeamHitSignature));
        }

        /// <summary>Core 契约段落**故意不剔注释**（契约本体就写在文档注释里）。</summary>
        private static string CoreRulesCode()
        {
            return ReadSource("src", "Core", "VanillaBeamRules.cs");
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

        /// <summary>① 三分支顺序：skyStrike → beam → fan → 旧环状回落（旧回落永远兜底）。</summary>
        private static bool DispatchOrderInvariant(string body)
        {
            int sky = body.IndexOf("if (skyStrike)", StringComparison.Ordinal);
            int beam = body.IndexOf("else if (beam.Enabled)", StringComparison.Ordinal);
            int fan = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            int fallback = body.IndexOf("DdNovaRing.Spawn(", StringComparison.Ordinal);
            bool wired = body.Contains("DdVanillaBeam.Spawn(caster, soul, plan, center, beam)")
                && body.Contains("VanillaBeamRules.BeamProfileFor(spec.Key)");
            return wired && sky >= 0 && beam > sky && fan > beam && fallback > fan;
        }

        /// <summary>①b V1：plan 为 null 时按 beam 档 BorrowSkillId 自行兜底解析（真消费，不是摆设）。</summary>
        private static bool BeamBorrowFallbackInvariant(string body)
        {
            return body.Contains("plan == null && beamProfile.Enabled")
                && body.Contains("SkillPrimitiveRunner.TryGetPlan(beamProfile.BorrowSkillId");
        }

        /// <summary>② Setup 调用点唯一 + owner 必传施法者（owner=null 会跳过原版友军筛选）。</summary>
        private static bool SetupOwnerInvariant(string code)
        {
            return CountOf(code, ".Setup(") == 1
                && code.Contains("proj.Setup(_caster, _dir * _profile.Speed, -1f, hit, null, null);");
        }

        /// <summary>③ 不涨原版元素魔法等级（Setup 会把 m_skillRaiseAmount 抄进 Projectile.m_raiseSkillAmount）。</summary>
        private static bool SkillRaiseInvariant(string code)
        {
            return code.Contains("hit.m_skillRaiseAmount = 0f;")
                && code.Contains("hit.m_hitType = HitData.HitType.PlayerHit;")
                && code.Contains("hit.m_skill = Skills.SkillType.ElementalMagic;")
                && code.Contains("hit.SetAttacker(_caster);");
        }

        /// <summary>④ 销毁链：FireShot 走 ZNetDestroyUtil 双件套，且文件级无裸销毁。</summary>
        private static bool DestroyChainInvariant(string fileCode, string fireShotBody)
        {
            bool shot = fireShotBody.Contains("ZNetDestroyUtil.ScheduleDestroyTree(go, VanillaBeamRules.BackupLifetimeSeconds);")
                && fireShotBody.Contains("ZNetDestroyUtil.SafeDestroyZNetTree(staging);")
                && !fireShotBody.Contains("Object.Destroy")
                && !fireShotBody.Contains("ZNetScene.instance.Destroy");
            bool file = !fileCode.Contains("Object.Destroy") && !fileCode.Contains("ZNetScene.instance.Destroy");
            return shot && file;
        }

        /// <summary>⑤ 根 ZNetView 不剥：无剥离手法 + 正向锚「脱离非激活暂存」激活。</summary>
        private static bool RootNViewInvariant(string code)
        {
            return !code.Contains("DestroyImmediate")
                && !code.Contains("StripNestedNetworkFace")
                && !code.Contains("GetComponent<ZNetView>()")
                && code.Contains("go.transform.SetParent(null, true);");
        }

        /// <summary>
        /// ⑥ 注入链（m17 泛化债收敛）：伤害链已交给 Core 内核，宿主只剩**恰一次** <c>DdVanillaCarrierDamage.TryBuildDose</c>
        /// （发数 / 落回份数 / 倍率 / 次序全按档传参，零算术回流）；本载体特有的四件套（m_onHit 减速、
        /// 手感回填）仍在宿主原位，不得随迁移一并消失。
        /// <para>
        /// 计数锁 == 1（闸门 G3）：只用 <c>Contains</c> 的话，将来在本文件里再长一处内核调用（另一条链、
        /// 旁路重试、调试入口）锁仍会绿 —— 而「多一处调用」正是单源化最怕的回退形态。
        /// </para>
        /// </summary>
        private static bool InjectionChainInvariant(string code)
        {
            return CountOf(code, "DdVanillaCarrierDamage.TryBuildDose(") == 1
                && code.Contains("soul, plan, burstCount, VanillaBeamRules.BurstCount,")
                && code.Contains("VanillaBeamRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot,")
                && !code.Contains("ComputePayloadCoeff")
                && !code.Contains("ComputeSkillDamage")
                && !code.Contains("WriteDamage")
                && !code.Contains("splitScale")
                && code.Contains("proj.m_onHit += OnBeamHit;")
                && code.Contains("DdEnemyDebuffs.ApplySlow(victim, _profile.SlowPct, _profile.SlowSeconds);")
                && code.Contains("hit.m_blockable = proj.m_blockable;")
                && code.Contains("hit.m_dodgeable = proj.m_dodgeable;");
        }

        /// <summary>⑦ G5 熔断：catch 带日志（非静默）+ 置满发数让下一帧自杀（不逐发重试）。</summary>
        private static bool FuseInvariant(string fireShotBody)
        {
            return fireShotBody.Contains("catch (Exception e)")
                && fireShotBody.Contains("_shotsFired = _profile.BurstCount;")
                && fireShotBody.Contains("LogWarning(");
        }

        /// <summary>⑧ V7 委托悬空守卫：OnBeamHit 首行 this == null 硬挡。</summary>
        private static bool GuardInvariant(string onBeamHitBody)
        {
            int guard = onBeamHitBody.IndexOf("if (this == null) return;", StringComparison.Ordinal);
            int water = onBeamHitBody.IndexOf("if (water || collider == null) return;", StringComparison.Ordinal);
            return guard >= 0 && water > guard;
        }

        /// <summary>⑨ V11：起射偏移走 Core 常量，运行时禁写裸字面量。</summary>
        private static bool LaunchOffsetInvariant(string code)
        {
            return code.Contains("_dir * VanillaBeamRules.LaunchOffsetMeters")
                && !code.Contains("* 0.4f");
        }

        /// <summary>⑪ 点光火橙：FireShot 在**激活前**调 TintPointLights，且改色只碰 Point light、取自 Core 四常量。</summary>
        private static bool BeamLightTintInvariant(string fileCode, string fireShotBody)
        {
            bool called = fireShotBody.Contains("TintPointLights(go);");
            // 调用必须早于「脱离暂存=激活」那一行（激活后再改会先闪一帧原版品红）
            bool beforeActivate = false;
            if (called)
            {
                int call = fireShotBody.IndexOf("TintPointLights(go);", StringComparison.Ordinal);
                int activate = fireShotBody.IndexOf("go.transform.SetParent(null, true);", StringComparison.Ordinal);
                beforeActivate = activate > call && call >= 0;
            }
            bool consumes = fileCode.Contains("light.color = orange;")
                && fileCode.Contains("VanillaBeamRules.BeamLightColorR")
                && fileCode.Contains("VanillaBeamRules.BeamLightColorG")
                && fileCode.Contains("VanillaBeamRules.BeamLightColorB")
                && fileCode.Contains("VanillaBeamRules.BeamLightColorA")
                && fileCode.Contains("light.type != LightType.Point");
            return called && beforeActivate && consumes;
        }

        /// <summary>⑩ Core 契约段落（文本存在性锁）。</summary>
        private static bool CoreContractInvariant(string coreCode)
        {
            return coreCode.Contains("根 ZNetView 绝不能剥")
                && coreCode.Contains("suppress_vanilla_ms");
        }

        // ============================================================================================
        // ① 分派接线与顺序
        // ============================================================================================

        [Fact]
        public void DispatchVolley_BeamBranch_PrecedesFanAndLegacyFallback()
        {
            string body = DispatchBody();
            Assert.True(DispatchOrderInvariant(body),
                "DispatchVolley 分支顺序必须是 skyStrike → beam.Enabled → fan.Enabled → 旧环状回落，且 beam 分支真的调起 DdVanillaBeam");
        }

        [Fact]
        public void DispatchVolley_BeamBranchOrder_Mutation_IsCaughtByLock()
        {
            // 变异：把 beam 分支整段搬到 fan 之后（顺序颠倒）
            string body = DispatchBody();
            int beamAt = body.IndexOf("else if (beam.Enabled)", StringComparison.Ordinal);
            int fanAt = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            Assert.True(beamAt >= 0 && fanAt > beamAt);
            string mutated = body.Substring(0, beamAt) + body.Substring(fanAt) + body.Substring(beamAt, fanAt - beamAt);

            Assert.Contains("else if (beam.Enabled)", mutated);                       // 自证变异真的发生（分支还在，只是位置变了）
            Assert.False(DispatchOrderInvariant(mutated), "顺序颠倒后锁必须判红");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_IsReallyConsumed()
        {
            Assert.True(BeamBorrowFallbackInvariant(DispatchBody()),
                "V1：plan==null 时必须按档内 BorrowSkillId 自行 TryGetPlan 兜底（否则 BorrowSkillId 就是写了没人消费的断环）");
        }

        [Fact]
        public void DispatchVolley_BorrowFallback_Mutation_IsCaughtByLock()
        {
            // 变异：删掉兜底解析（回到「只认入参」的断环态）
            string body = DispatchBody();
            string mutated = body.Replace("SkillPrimitiveRunner.TryGetPlan(beamProfile.BorrowSkillId", "Ignore(beamProfile.BorrowSkillId");

            Assert.DoesNotContain("SkillPrimitiveRunner.TryGetPlan(beamProfile.BorrowSkillId", mutated);   // 自证变异真的发生
            Assert.False(BeamBorrowFallbackInvariant(mutated), "删掉借用行兜底后锁必须判红");
        }

        // ============================================================================================
        // ② / ③ Setup 与「不涨原版等级」
        // ============================================================================================

        [Fact]
        public void ProjectileSetup_IsCalledOnce_WithCasterAsOwner()
        {
            Assert.True(SetupOwnerInvariant(RuntimeCode()));
        }

        [Fact]
        public void ProjectileSetup_OwnerNull_Mutation_IsCaughtByLock()
        {
            // 变异：owner 传 null（原版友军筛选被跳过 ⇒ 可能误伤自己/队友）
            string code = RuntimeCode();
            string mutated = code.Replace("proj.Setup(_caster,", "proj.Setup(null,");

            Assert.DoesNotContain("proj.Setup(_caster,", mutated);        // 自证变异真的发生
            Assert.False(SetupOwnerInvariant(mutated), "owner=null 必须被锁判红");
        }

        [Fact]
        public void HitData_DoesNotRaiseVanillaSkillLevel()
        {
            Assert.True(SkillRaiseInvariant(RuntimeCode()));
        }

        [Fact]
        public void HitData_SkillRaiseAmountOne_Mutation_IsCaughtByLock()
        {
            // 变异：0f → 1f（每次命中白涨原版元素魔法等级）
            string code = RuntimeCode();
            string mutated = code.Replace("hit.m_skillRaiseAmount = 0f;", "hit.m_skillRaiseAmount = 1f;");

            Assert.DoesNotContain("hit.m_skillRaiseAmount = 0f;", mutated);   // 自证变异真的发生
            Assert.False(SkillRaiseInvariant(mutated), "改成 1f 必须被锁判红");
        }

        // ============================================================================================
        // ④ 销毁链
        // ============================================================================================

        [Fact]
        public void FireShot_DestroysThroughZNetDestroyUtil_NeverBareDestroy()
        {
            Assert.True(DestroyChainInvariant(RuntimeCode(), FireShotBody()));
            // 驱动自身（无 ZNetView 的纯本地调度器）仍走裸 Destroy(gameObject)，与 DdVolleyFan 同口径 —— 数量锁防新增裸销毁
            Assert.Equal(2, CountOf(RuntimeCode(), "Destroy(gameObject);"));
        }

        [Fact]
        public void FireShot_BareDestroy_Mutation_IsCaughtByLock()
        {
            // 变异：把兜底改成裸 ZNetScene.instance.Destroy
            string body = FireShotBody();
            string mutated = body.Replace("ZNetDestroyUtil.ScheduleDestroyTree(go,",
                "ZNetScene.instance.Destroy(go); ZNetDestroyUtil.ScheduleDestroyTree(go,");

            Assert.Contains("ZNetScene.instance.Destroy", mutated);       // 自证变异真的发生
            Assert.False(DestroyChainInvariant(RuntimeCode(), mutated), "裸 ZNetScene.Destroy 必须被锁判红");
        }

        // ============================================================================================
        // ⑤ 根 ZNetView 不剥（+ 变异：退回「保留暂存父节点」= 永不激活）
        // ============================================================================================

        [Fact]
        public void RootZNetView_IsNeverStripped()
        {
            string code = RuntimeCode();
            Assert.True(RootNViewInvariant(code));
            // 范式文档面在案（另见 ⑩）
            Assert.Contains("根 ZNetView 绝不能剥", ReadSource("src", "Core", "VanillaBeamRules.cs"));
        }

        [Fact]
        public void RootZNetView_KeepStagingParent_Mutation_IsCaughtByLock()
        {
            // 变异：不脱离暂存父节点（= 永远非激活 ⇒ ZNetView.Awake 不跑 ⇒ 无 ZDO ⇒ 投射物原地不动永不命中）
            string code = RuntimeCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "go.transform.SetParent(staging.transform, true);");

            Assert.DoesNotContain("go.transform.SetParent(null, true);", mutated);   // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "保留暂存父节点（不激活）必须被锁判红");
        }

        [Fact]
        public void RootZNetView_StripNestedNetworkFace_Mutation_IsCaughtByLock()
        {
            // 变异：抄陨石那套「摘网络面」写法（对投射物是致命的：无 ZDO ⇒ 永远不动）
            string code = RuntimeCode();
            string mutated = code.Replace("go.transform.SetParent(null, true);",
                "MeteorFireballSync.StripNestedNetworkFace(go);\n                go.transform.SetParent(null, true);");

            Assert.Contains("StripNestedNetworkFace", mutated);          // 自证变异真的发生
            Assert.False(RootNViewInvariant(mutated), "剥网络面必须被锁判红");
        }

        // ============================================================================================
        // ⑥ 注入链四件套
        // ============================================================================================

        [Fact]
        public void HitData_InjectionChain_KeepsContractFlags()
        {
            Assert.True(InjectionChainInvariant(RuntimeCode()));
        }

        [Fact]
        public void HitData_InjectionChain_Mutation_IsCaughtByLock()
        {
            // 变异：把次序改成「先乘后除」（位级不等 ⇒ 单发 ULP 漂移；位级证据见 VanillaCarrierDoseRulesTests 两序锁）
            string code = RuntimeCode();
            string mutated = code.Replace(
                "VanillaBeamRules.TotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot",
                "VanillaBeamRules.TotalPlanMultiplier, true, VanillaCarrierDoseNaming.PerShot");

            Assert.Contains("Multiplier, true,", mutated);   // 自证变异真的发生
            Assert.False(InjectionChainInvariant(mutated), "次序漂移必须被锁判红");
        }

        [Fact]
        public void HitData_InjectionChain_OwnArithmetic_Mutation_IsCaughtByLock()
        {
            // 变异：宿主把属性链写回一份（= 迁移回流）
            string code = RuntimeCode();
            string mutated = code.Replace("WarnOnce, out damage", "float splitScale = perShot / planTotal; WarnOnce, out damage");

            Assert.Contains("splitScale", mutated);   // 自证变异真的发生
            Assert.False(InjectionChainInvariant(mutated), "宿主回写算术必须被锁判红");
        }

        // ============================================================================================
        // ⑦ G5 熔断 / ⑧ V7 悬空守卫 / ⑨ V11 常量
        // ============================================================================================

        [Fact]
        public void FireShot_FailureFuse_StopsBurstLoop()
        {
            Assert.True(FuseInvariant(FireShotBody()));
        }

        [Fact]
        public void FireShot_FailureFuse_Mutation_IsCaughtByLock()
        {
            // 变异：catch 里只打日志、不置满发数（⇒ 每 0.1s 重试刷屏）
            string body = FireShotBody();
            string mutated = body.Replace("_shotsFired = _profile.BurstCount;", "_shotsFired = _shotsFired;");

            Assert.DoesNotContain("_shotsFired = _profile.BurstCount;", mutated);   // 自证变异真的发生
            Assert.False(FuseInvariant(mutated), "不熔断（保留逐发重试）必须被锁判红");
        }

        [Fact]
        public void OnBeamHit_HasDanglingDelegateGuard()
        {
            Assert.True(GuardInvariant(OnBeamHitBody()));
        }

        [Fact]
        public void OnBeamHit_GuardRemoved_Mutation_IsCaughtByLock()
        {
            // 变异：删掉 this == null 守卫（驱动先于末发 ttl 销毁时回调会落在已销毁组件上）
            string body = OnBeamHitBody();
            string mutated = body.Replace("if (this == null) return;", "if (false) return;");

            Assert.DoesNotContain("if (this == null) return;", mutated);   // 自证变异真的发生
            Assert.False(GuardInvariant(mutated), "删掉悬空守卫必须被锁判红");
        }

        [Fact]
        public void LaunchOffset_ComesFromCoreConstant()
        {
            Assert.True(LaunchOffsetInvariant(RuntimeCode()));
        }

        [Fact]
        public void LaunchOffset_LiteralRestored_Mutation_IsCaughtByLock()
        {
            // 变异：把偏移退回运行时字面量（两处各写一份起射偏移）
            string code = RuntimeCode();
            string mutated = code.Replace("_dir * VanillaBeamRules.LaunchOffsetMeters", "_dir * 0.4f");

            Assert.DoesNotContain("_dir * VanillaBeamRules.LaunchOffsetMeters", mutated);   // 自证变异真的发生
            Assert.False(LaunchOffsetInvariant(mutated), "运行时写死偏移必须被锁判红");
        }

        // ============================================================================================
        // ⑪ 点光火橙（尘微补裁决 2，端内回归后拍板）
        // ============================================================================================

        [Fact]
        public void BeamLightColor_IsFireOrange_NotVanillaMagenta()
        {
            // 尘裁决：调火橙（偏离原版资产的品红 RGBA(1, 0.154, 0.312)）；
            // 取值与仓内火系主色同值（SoulSkillFx/SkillProjectiles 的 fire = 1, 0.55, 0.2）。
            Assert.Equal(1f, VanillaBeamRules.BeamLightColorR, 4);
            Assert.Equal(0.55f, VanillaBeamRules.BeamLightColorG, 4);
            Assert.Equal(0.2f, VanillaBeamRules.BeamLightColorB, 4);
            Assert.Equal(1f, VanillaBeamRules.BeamLightColorA, 4);
            // 反证：不是原版品红（原版 R=1/G=0.154/B=0.312）
            Assert.NotEqual(0.154f, VanillaBeamRules.BeamLightColorG, 3);
            Assert.NotEqual(0.312f, VanillaBeamRules.BeamLightColorB, 3);
        }

        [Fact]
        public void FireShot_TintsPointLightBeforeActivation()
        {
            Assert.True(BeamLightTintInvariant(RuntimeCode(), FireShotBody()),
                "FireShot 必须在「脱离暂存=激活」之前调 TintPointLights，且改色只碰 LightType.Point、取 Core 四常量");
        }

        [Fact]
        public void FireShot_LightTintRemoved_Mutation_IsCaughtByLock()
        {
            // 变异：删掉激活前的改色调用（回到原版品红）
            string body = FireShotBody();
            string mutated = body.Replace("TintPointLights(go);", "Ignored(tint);");

            Assert.DoesNotContain("TintPointLights(go);", mutated);   // 自证变异真的发生
            Assert.False(BeamLightTintInvariant(RuntimeCode(), mutated), "删掉改色调用必须被锁判红");
        }

        [Fact]
        public void FireShot_LightTintAfterActivation_Mutation_IsCaughtByLock()
        {
            // 变异：把改色搬到激活之后（首帧先闪原版品红）
            string body = FireShotBody();
            int call = body.IndexOf("TintPointLights(go);", StringComparison.Ordinal);
            Assert.True(call > 0);
            string removed = body.Remove(call, "TintPointLights(go);".Length);
            string mutated = removed.Replace(
                "go.transform.SetParent(null, true);",
                "go.transform.SetParent(null, true); TintPointLights(go);");

            Assert.Contains("SetParent(null, true); TintPointLights(go);", mutated);   // 自证变异真的发生
            Assert.False(BeamLightTintInvariant(RuntimeCode(), mutated), "改色晚于激活必须被锁判红");
        }

        // ============================================================================================
        // ⑩ Core 契约段落（文本存在性锁，防范式文档静默掉）
        // ============================================================================================

        [Fact]
        public void CoreRules_KeepRootZNetViewAndSuppressContract()
        {
            Assert.True(CoreContractInvariant(CoreRulesCode()));
        }

        [Fact]
        public void CoreRules_ContractRemoved_Mutation_IsCaughtByLock()
        {
            // 变异：删掉「根 ZNetView 绝不能剥」这段契约说明
            string code = CoreRulesCode();
            string mutated = code.Replace("根 ZNetView 绝不能剥", "根 ZNetView 可剥");

            Assert.DoesNotContain("根 ZNetView 绝不能剥", mutated);   // 自证变异真的发生
            Assert.False(CoreContractInvariant(mutated), "删掉契约段落必须被锁判红");
        }
    }
}
