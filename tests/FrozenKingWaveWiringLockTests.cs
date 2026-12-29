using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m16 S08 冰霜之王（FrozenKing_p3）接线锁：宿主层**写盘事实**锁。
    // 为什么需要源码锁：八招的运行时全部落在 Unity 宿主层（实例化 / 球形选敌 / 原版 prefab 演出 / 多跳调度），
    // 离线 xUnit 跑不到；规则面的等价性只能靠「源码里必须出现 / 必须不出现什么」+ 真文件变异自证来守。
    // 纪律：先 StripComments 再匹配（注释里出现同名串会假绿 —— m13 F2 教训）。
    public sealed class FrozenKingWaveWiringLockTests
    {
        private const string SpikeDamageSignature =
            "private static bool TryBuildShotDamage(SoulState soul, SkillPrimitivePlan plan, int shotCount,";

        private const string SpikeFireShotSignature = "private void FireShot()";

        private const string PierceStrikeSignature =
            "internal static int Strike(Player caster, SoulState soul, SkillPrimitivePlan plan, BossPierceAreaProfile profile)";

        private const string JumpUpdateSignature = "void Update()";

        // ============================================================================================
        // 1. 机制键单源：三处消费者都引用 Core 常量，禁散写 "S08_xxx" 字面量
        // ============================================================================================

        [Fact]
        public void MechanicKeys_AreSingleSourced_NoScatteredS08Literals()
        {
            string mech = Code("src", "Core", "BossMechanicRules.cs");
            string input = Code("src", "Core", "TrueBodyInputRules.cs");

            foreach (string key in new[]
                     {
                         FrozenKingSkillRules.SweepMechanicKey, FrozenKingSkillRules.WhirlMechanicKey,
                         FrozenKingSkillRules.SpikeRainMechanicKey, FrozenKingSkillRules.SummonTendrilMechanicKey,
                         FrozenKingSkillRules.PunchMechanicKey, FrozenKingSkillRules.FlurryMechanicKey,
                         FrozenKingSkillRules.RushMechanicKey
                     })
            {
                Assert.DoesNotContain("\"" + key + "\"", mech);
                Assert.DoesNotContain("\"" + key + "\"", input);
            }
            // 机制表与绑定表都必须真的引用常量（不是「两边都不写」的假绿）
            Assert.Contains("FrozenKingSkillRules.SweepMechanicKey", mech);
            Assert.Contains("FrozenKingSkillRules.SummonTendrilMechanicKey", mech);
            Assert.Contains("FrozenKingSkillRules.WhirlMechanicKey", input);
            Assert.Contains("FrozenKingSkillRules.RushMechanicKey", input);
        }

        [Fact]
        public void MechTable_IsInSlotOrder_RightSweepThenSlotOneToSix()
        {
            var keys = new string[7];
            var specs = BossMechanicRules.MechanicFor("S08");
            Assert.Equal(7, specs.Count);
            for (int i = 0; i < specs.Count; i++) keys[i] = specs[i].Key;
            Assert.Equal(new[]
            {
                FrozenKingSkillRules.SweepMechanicKey,
                FrozenKingSkillRules.WhirlMechanicKey,
                FrozenKingSkillRules.SpikeRainMechanicKey,
                FrozenKingSkillRules.SummonTendrilMechanicKey,
                FrozenKingSkillRules.PunchMechanicKey,
                FrozenKingSkillRules.FlurryMechanicKey,
                FrozenKingSkillRules.RushMechanicKey
            }, keys);
        }

        // ============================================================================================
        // 2. 冰刺雨：路线 B 撒布（分支位置 / Core 常量 / 剥孵化链 / 根 ZNetView 保留 / 不读 bursts）
        // ============================================================================================

        [Fact]
        public void SpikeRain_DispatchBranch_SitsAfterCloudAndBeforeFan()
        {
            string body = MethodCode(
                "public static bool DispatchVolley(Player caster, SoulState soul, BossMechanicSpec spec, SkillPrimitivePlan plan)",
                "src", "BossMechanicRuntime.cs");
            int cloudAt = body.IndexOf("else if (cloud.Enabled)", StringComparison.Ordinal);
            int spikeAt = body.IndexOf("else if (spike.Enabled)", StringComparison.Ordinal);
            int fanAt = body.IndexOf("else if (fan.Enabled)", StringComparison.Ordinal);
            Assert.True(cloudAt > 0 && spikeAt > cloudAt && fanAt > spikeAt,
                "冰刺雨分支必须落在 aoeCloud 之后、fan 之前（键互斥，顺序即优先级）");
            Assert.Contains("DdFrozenKingSpike.Spawn(", body);
            Assert.Contains("FrozenKingSkillRules.SpikeProfileFor(", body);
        }

        [Fact]
        public void SpikeRain_UsesCoreConstants_NoPrefabOrSpeedLiteralsInHost()
        {
            string code = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.Contains("FrozenKingSkillRules.SpikePerShotDamage(", code);
            Assert.Contains("FrozenKingSkillRules.SpikeLaunchVelocity(", code);
            Assert.Contains("FrozenKingSkillRules.SpikeBackupLifetimeSeconds", code);
            Assert.Contains("FrozenKingSkillRules.SpikeGravity", code);
            // 宿主禁写 prefab 名（改名只改 Core 一处）
            Assert.DoesNotContain("\"projectile_spikes_frozenking\"", code);
            Assert.DoesNotContain("\"spawn_frozenking_spikerain\"", code);
            // 不覆写 prefab 自带重力（原版弹道就是 15 m/s + gravity15，覆写等于改手感）
            Assert.DoesNotContain("m_gravity", code);
        }

        [Fact]
        public void SpikeRain_StripsSpawnOnHitBeforeSetup_AndKeepsRootZNetView()
        {
            string body = MethodCode(SpikeFireShotSignature, "src", "FrozenKingSpikeRuntime.cs");
            int stripAt = body.IndexOf("proj.m_spawnOnHit = null;", StringComparison.Ordinal);
            int setupAt = body.IndexOf("proj.Setup(_caster", StringComparison.Ordinal);
            Assert.True(stripAt > 0 && setupAt > stripAt, "m_spawnOnHit 必须在 Setup 之前剥（防资产改动后静默孵化）");
            // owner 必传施法者（原版友军筛选依赖）
            Assert.Contains("proj.Setup(_caster", body);
            // 脱离暂存即激活（建 ZDO ⇒ 队友可见）
            Assert.Contains("SetParent(null, true)", body);
            // 根 ZNetView 绝不剥（剥了原地不动、永不命中）
            string code = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.DoesNotContain("GetComponentsInChildren<ZNetView>", code);
            // 销毁走递归 ZDO 清理，禁裸 Destroy 树
            Assert.Contains("ZNetDestroyUtil.ScheduleDestroyTree(", code);
        }

        [Fact]
        public void SpikeRain_BuildHitData_KeepsNoSkillRaiseAndFeelValues()
        {
            string code = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.Contains("hit.m_skillRaiseAmount = 0f;", code);
            Assert.Contains("hit.m_blockable = proj.m_blockable;", code);
            Assert.Contains("hit.m_dodgeable = proj.m_dodgeable;", code);
            Assert.Contains("hit.m_pushForce = proj.m_attackForce;", code);
            Assert.Contains("hit.m_backstabBonus = proj.m_backstabBonus;", code);
            Assert.Contains("hit.SetAttacker(_caster);", code);
            // 机制位不吃真身增伤乘区（不置来源级标记）
            Assert.DoesNotContain("MonsterSkillCastActive", code);
        }

        [Fact]
        public void SpikeRain_DamageChain_DelegatesToSharedKernel_ThinCall()
        {
            // m17 泛化债收敛：冰刺雨不再自己写一份注入链（旧锁 SpikeRain_DamageChain_IsLineByLineEquivalentToQueenSpit
            // 钉的「与酸液逐行同构」升级为「六份共用同一份 Core 内核」）—— 等价锁删掉，换本薄调用锁：
            // 宿主只剩一次 DdVanillaCarrierDamage.TryBuildDose，六个参数（发数形参 / 档内发数 / 倍率 / 次序 / 命名 / 告警）
            // 全对；一切算术（ComputePayloadCoeff / ComputeSkillDamage / WriteDamage / splitScale / 单发换算）都不许回流宿主。
            string body = Canonical(MethodCode(SpikeDamageSignature, "src", "FrozenKingSpikeRuntime.cs"));
            Assert.True(ThinKernelDelegationInvariant(body));
        }

        [Fact]
        public void SpikeRain_DamageChain_OwnArithmetic_Mutation_IsCaughtByLock()
        {
            // 变异：宿主自己再算一份 splitScale（= 旧双写复发）
            string body = Canonical(MethodCode(SpikeDamageSignature, "src", "FrozenKingSpikeRuntime.cs"));
            string mutated = body.Replace("WarnOnce, out damage", "float splitScale = perShot / planTotal; WarnOnce, out damage");

            Assert.Contains("splitScale", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "宿主回写一份算术必须被薄调用锁判红");
        }

        [Fact]
        public void SpikeRain_DamageChain_OrderingDrift_Mutation_IsCaughtByLock()
        {
            // 变异：把次序改成「先乘后除」（位级不等 ⇒ 单发 ULP 漂移；位级证据见 VanillaCarrierDoseRulesTests 两序锁）
            string body = Canonical(MethodCode(SpikeDamageSignature, "src", "FrozenKingSpikeRuntime.cs"));
            string mutated = body.Replace("false, VanillaCarrierDoseNaming.PerShot", "true, VanillaCarrierDoseNaming.PerShot");

            Assert.Contains("true, VanillaCarrierDoseNaming.PerShot", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "次序漂移必须被薄调用锁判红");
        }

        [Fact]
        public void SpikeRain_DamageChain_FallbackDrift_Mutation_IsCaughtByLock()
        {
            // 变异：回落份数不再取档内单源（改成字面量 = 「两处各写一份」的回流）
            string body = Canonical(MethodCode(SpikeDamageSignature, "src", "FrozenKingSpikeRuntime.cs"));
            string mutated = body.Replace("shotCount, FrozenKingSkillRules.SpikeShotCount,", "shotCount, 20,");

            Assert.Contains("shotCount, 20,", mutated);   // 自证变异真的发生
            Assert.False(ThinKernelDelegationInvariant(mutated), "回落份数写字面量必须被薄调用锁判红");
        }

        /// <summary>
        /// 薄调用谓词（m17）：恰好一次内核调用、六个参数全对，且**任何算术/写伤害口都不在本体内**。
        /// 入参必须已经 <see cref="Canonical(string)"/>（多行调用压成单空格，否则 Contains 会因换行假红）。
        /// </summary>
        private static bool ThinKernelDelegationInvariant(string canonicalBody)
        {
            if (string.IsNullOrEmpty(canonicalBody)) return false;
            return CountOf(canonicalBody, "DdVanillaCarrierDamage.TryBuildDose(") == 1
                && canonicalBody.Contains("soul, plan, shotCount, FrozenKingSkillRules.SpikeShotCount, "
                    + "FrozenKingSkillRules.SpikeTotalPlanMultiplier, false, VanillaCarrierDoseNaming.PerShot, "
                    + "WarnOnce, out damage, out planTotal, out perShot")
                && !canonicalBody.Contains("ComputePayloadCoeff")
                && !canonicalBody.Contains("ComputeSkillDamage")
                && !canonicalBody.Contains("WriteDamage")
                && !canonicalBody.Contains("splitScale")
                && !canonicalBody.Contains("PerShotDamage");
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

        [Fact]
        public void SpikeRain_NeverReadsDeadBurstsField()
        {
            // 取证 §gap-5：bursts 是 Area/投影两路径的死字段混用陷阱；跳数/发数一律按 Core 档，
            // 宿主禁出现 bursts 字段读取（改回读字段 = 又会出现「原版 4 跳」的假保真）。
            string code = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.DoesNotContain("m_projectileBursts", code);
            Assert.DoesNotContain("BurstInterval", code);
            string pierce = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("m_projectileBursts", pierce);
            Assert.DoesNotContain("BurstInterval", pierce);
        }

        // ============================================================================================
        // 3. 召触手：范式 B 真单位（白名单 / 成组闸 / 零掉落双链 / 年份墓碑 / CTD 接管全部复用既有链）
        // ============================================================================================

        [Fact]
        public void TendrilSummon_RoutesToRealUnits_NotCarrierDirectPlay()
        {
            Assert.True(BossMechanicRules.SummonUsesRealUnits(FrozenKingSkillRules.SummonTendrilMechanicKey));
            Assert.Equal(FrozenKingSkillRules.TendrilPrefabName,
                BossMechanicRules.SummonUnitPrefabFor(FrozenKingSkillRules.SummonTendrilMechanicKey));
            Assert.Equal(FrozenKingSkillRules.TendrilPerCastCount,
                BossMechanicRules.SummonUnitPerCastFor(FrozenKingSkillRules.SummonTendrilMechanicKey));
            // 不直放 SpawnAbility 载体（取证：spawn_tendril 会召出敌对单位，须走真单位服务）
            string core = Code("src", "Core", "FrozenKingSkillRules.cs");
            Assert.DoesNotContain("spawn_tendril", core);
            string runtime = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.DoesNotContain("Tendril", runtime);
        }

        [Fact]
        public void SummonUnitService_StillOwnsZeroDropYearTombAndCtdTakeover()
        {
            // 触手「零掉落双链 / 年份墓碑 / CTD 接管自动」全部由既有通用服务承担 —— 本波零改动，
            // 这里锁住那条链仍在（防未来重构把三件套从召唤路径里摘掉而无人察觉）。
            string code = Code("src", "SummonUnitRuntime.cs");
            Assert.Contains("drop.SetDropsEnabled(false);", code);
            Assert.Contains("drop.m_drops.Clear();", code);
            Assert.Contains("NeutralizeYear(", code);
            Assert.Contains("GetComponent<CharacterTimedDestruction>()", code);
        }

        [Fact]
        public void Tendril_StaysOutOfWorkshopCatalog()
        {
            // Boss 独占白名单 vs 工坊可选面（m13 裁决「怪池扩大另立单」）：两处必须分开
            string mech = Code("src", "Core", "BossMechanicRules.cs");
            Assert.Contains("SummonUnitPrefabTendril", mech);
            string catalog = Code("src", "Core", "SkillSummonUnitCatalog.cs");
            Assert.DoesNotContain("\"Tendril\"", catalog);
        }

        // ============================================================================================
        // 4. PierceArea 泛化：自身范围档 → 选敌/伤害/多跳调度（S06 零回归的证据在规则测试里）
        // ============================================================================================

        [Fact]
        public void PierceArea_ExecutesDamageOnly_SoBorrowedRowsGiveNoFreeControls()
        {
            // 三审闸门 G1：借用行 S08_A01 带 stun、S08_A07 带 taunt、S08_A08 带 dot——原版这三招
            // （双横扫/拳震/旋风）**没有任何状态效果**。整行执行 = 白送控制，必须只消费 damage 块。
            string pierce = Code("src", "QueenPierceRuntime.cs");
            Assert.Contains("damageOnly: true", pierce);
            // 开关必须在载荷管线里落地（而不是另建一份只有 damage 的计划：那会绕过缓存与语义解析）
            string executor = Code("src", "SkillPayloadExecutor.cs");
            Assert.Contains("bool damageOnly = false", executor);
            Assert.Contains("if (damageOnly && p.Kind != SkillPayloadKind.Damage) continue;", executor);
            // 开关缺省 false ⇒ 其它调用点零变化（源码锁：只有 QueenPierceRuntime 这一处传 true）
            foreach (string[] file in new[]
                     {
                         new[] { "src", "SkillPrimitiveRunner.cs" },
                         new[] { "src", "QueenSpitRuntime.cs" },
                         new[] { "src", "RootBarrageRuntime.cs" },
                         new[] { "src", "VanillaBeamRuntime.cs" }
                     })
            {
                Assert.DoesNotContain("damageOnly: true", Code(file));
            }
        }

        [Fact]
        public void PierceArea_Profiles_AreKeyedTable_AndHostTakesProfileNotLiterals()
        {
            string rules = Code("src", "Core", "FrozenKingSkillRules.cs");
            foreach (string key in new[]
                     {
                         "l[QueenSkillRules.PierceMechanicKey]", "l[SweepMechanicKey]", "l[WhirlMechanicKey]",
                         "l[PunchMechanicKey]", "l[FlurryMechanicKey]", "l[RushMechanicKey]"
                     })
            {
                Assert.Contains(key, rules);
            }
            // 宿主侧：档驱动的落点/演出/跳数，禁字面量 prefab 名
            string pierce = Code("src", "QueenPierceRuntime.cs");
            Assert.Contains("FrozenKingSkillRules.PierceProfileFor(", Code("src", "BossMechanicRuntime.cs"));
            Assert.Contains("FrozenKingSkillRules.ToTargetingPlan(", pierce);
            Assert.Contains("FrozenKingSkillRules.RequiresScheduledJumps(", pierce);
            Assert.DoesNotContain("\"fx_", pierce);
        }

        [Fact]
        public void PierceArea_MultiJump_ReselectsEachJump_WithCoreTimeline()
        {
            string body = MethodCode(JumpUpdateSignature, "src", "QueenPierceRuntime.cs", 0);
            // DdPierceAreaJumps.Update：按 Core 时刻表到点，逐跳重新选敌+结算
            Assert.Contains("FrozenKingSkillRules.JumpDelay(_profile, _nextJump)", body);
            Assert.Contains("QueenPierceRuntime.Strike(_caster, _soul, _plan, _profile)", body);
            Assert.Contains("_caster.IsDead()", body);
            // 宿主禁写秒数（时刻表单源在 Core）
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("1.226f", code);
            Assert.DoesNotContain("2.449f", code);
        }

        [Fact]
        public void PierceArea_FxPrefabNames_LiveOnlyInCore()
        {
            string core = Code("src", "Core", "FrozenKingSkillRules.cs");
            Assert.Contains("\"fx_frozenking_spin\"", core);
            Assert.Contains("\"fx_frozenking_punch_aoe\"", core);
            Assert.Contains("\"fx_frozenking_chain_fury_ascending\"", core);
            Assert.Contains("\"fx_frozenking_chain_rush\"", core);
            Assert.Contains("\"fx_frozenking_chain_ground_impact_1\"", core);

            string fx = Code("src", "FrozenKingSkillFx.cs");
            Assert.DoesNotContain("\"fx_", fx);
            string pierce = Code("src", "QueenPierceRuntime.cs");
            Assert.DoesNotContain("fx_frozenking", pierce);
            string boss = Code("src", "BossMechanicRuntime.cs");
            Assert.DoesNotContain("fx_frozenking", boss);
        }

        [Fact]
        public void ForbiddenAssets_AreNeverReferenced()
        {
            // 取证：fx_frozenking_chainwhirl 只在 loadedasset（GetPrefab 取不到），
            // fx_frozenking_chain_fury（attach 型）未进资产表 ⇒ 两者都不得出现在代码里
            // （注意 `"fx_frozenking_chain_fury"` 带闭引号，故不会误伤 ..._ascending）。
            foreach (string[] file in new[]
                     {
                         new[] { "src", "Core", "FrozenKingSkillRules.cs" },
                         new[] { "src", "FrozenKingSkillFx.cs" },
                         new[] { "src", "QueenPierceRuntime.cs" }
                     })
            {
                string code = Code(file);
                Assert.DoesNotContain("fx_frozenking_chainwhirl", code);
                Assert.DoesNotContain("\"fx_frozenking_chain_fury\"", code);
            }
        }

        [Fact]
        public void S06PierceFx_KeepsPrefabOrientation_AndOldEntryStaysLive()
        {
            // 三审 G2/G3：S06 穿刺演出必须走**旧路径** QueenSkillFx.SpawnPierceGround（prefab 朝向原样直放），
            // 不许被泛化后的「按施法者前向摆」顺手改掉；同时该入口不再是死代码。
            string body = MethodCode(
                "private static void PlayFx(Vector3 center, Vector3 forward, BossPierceAreaProfile profile)",
                "src", "QueenPierceRuntime.cs");
            Assert.Contains("profile.FxUsesPrefabOrientation", body);
            Assert.Contains("QueenSkillFx.SpawnPierceGround(fxPos)", body);
            // 朝向分叉必须在「prefab 朝向」分支里 return，不得继续往下走到按 forward 摆的分支
            int prefabBranchAt = body.IndexOf("profile.FxUsesPrefabOrientation", StringComparison.Ordinal);
            int spawnPierceAt = body.IndexOf("QueenSkillFx.SpawnPierceGround(fxPos)", StringComparison.Ordinal);
            int frozenAt = body.IndexOf("FrozenKingSkillFx.SpawnPierceArea(", StringComparison.Ordinal);
            Assert.True(prefabBranchAt > 0 && spawnPierceAt > prefabBranchAt && frozenAt > spawnPierceAt,
                "S06 必须先走 prefab 朝向分支并 return，S08 才落到按前向摆的分支");
            // 旧入口仍在（不是被删/被架空）
            Assert.Contains("public static GameObject SpawnPierceGround(Vector3 position)",
                Code("src", "QueenSkillFx.cs"));
        }

        [Fact]
        public void SpikeRain_AppliesCoreAccuracySpread_AndNormalizesProfile()
        {
            // 三审 G4：原版 ±3° 是 SpawnAbility 的字段，Projectile.Setup 不做散布 ⇒ 路线 B 必须自己抖
            string code = Code("src", "FrozenKingSpikeRuntime.cs");
            Assert.Contains("FrozenKingSkillRules.SpikeApplySpread(", code);
            Assert.Contains("FrozenKingSkillRules.SpikeAccuracyDegrees", code);
            // 三审 W9：钳制函数必须有消费点（档先归一再用）
            Assert.Contains("FrozenKingSkillRules.NormalizeSpikeProfile(", code);
            // 不得再声称「抖动由 prefab 自带」（已纠正的错误事实）
            Assert.DoesNotContain("m_projectileAccuracy 在", code);
        }

        [Fact]
        public void PierceAreaJumpScheduler_UsesCoreJumpClamp()
        {
            // 三审 W2：ClampJumpCount 原先零消费点；调度器循环上限必须吃 Core 钳制
            string code = Code("src", "QueenPierceRuntime.cs");
            Assert.Contains("FrozenKingSkillRules.ClampJumpCount(", code);
            Assert.Contains("_nextJump >= _maxJumps", code);
        }

        // ============================================================================================
        // 5. 演出接线：左键（CSV 计划）命中演出只在 Execute 成功时放
        // ============================================================================================

        [Fact]
        public void CastFx_IsWiredAfterExecuteSuccess_NotOnFailure()
        {
            string code = Code("src", "TrueBodyInput.cs");
            int executedAt = code.IndexOf("bool executed;", StringComparison.Ordinal);
            int callAt = code.IndexOf("FrozenKingSkillFx.PlayCastFx(", StringComparison.Ordinal);
            Assert.True(executedAt > 0 && callAt > executedAt, "演出接线必须在 Execute 之后");
            Assert.Contains("if (executed) FrozenKingSkillFx.PlayCastFx(player, soul.SoulId, binding.Value.SkillId);", code);
            // 与既有近战音效同一守卫（同一次成败判定，禁各写一套）
            Assert.Contains("if (executed) DdBossMeleeSfx.PlayCast(", code);
        }

        [Fact]
        public void FrozenKingFx_FollowsParadigmCDiscipline()
        {
            string code = Code("src", "FrozenKingSkillFx.cs");
            Assert.Contains("staging.SetActive(false)", code);
            Assert.Contains("GetComponentsInChildren<TimedDestruction>(true)", code);
            Assert.Contains("ZNetDestroyUtil.ScheduleDestroyTree(", code);
            Assert.DoesNotContain("UnityEngine.Object.Destroy(go", code);
            // 根 ZNetView 不摘（队友可见的前提）；CamShaker 也刻意保留（原版打击感）
            Assert.DoesNotContain("GetComponentsInChildren<ZNetView>", code);
            Assert.DoesNotContain("CamShaker", code);
        }

        // ============================================================================================
        // 6. 红线：零新 CSV 行 / 零新 RPC / 零新枚举值
        // ============================================================================================

        [Fact]
        public void CsvRowCounts_Unchanged()
        {
            Assert.Equal(505, FourCsvValidator.ExpectedActiveCount);
            string active = File.ReadAllText(Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"));
            int rows = 0;
            foreach (string line in active.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.Trim().Length > 0) rows++;
            }
            Assert.Equal(FourCsvValidator.ExpectedActiveCount + 1, rows); // +1 = 表头
        }

        [Fact]
        public void NoNewRpcOrPersistentZdoKeys_InFrozenKingFiles()
        {
            foreach (string[] file in new[]
                     {
                         new[] { "src", "Core", "FrozenKingSkillRules.cs" },
                         new[] { "src", "FrozenKingSpikeRuntime.cs" },
                         new[] { "src", "FrozenKingSkillFx.cs" },
                         new[] { "src", "QueenPierceRuntime.cs" }
                     })
            {
                string code = Code(file);
                Assert.DoesNotContain("RPC_", code);
                Assert.DoesNotContain("ZDOKey", code);
                Assert.DoesNotContain("Persistent = true", code);
            }
        }

        // ============================================================================================
        // 工具（与 QueenWaveWiringLockTests 同口径）
        // ============================================================================================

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

        private static string MethodCode(string signature, string a, string b, int startIndex)
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource(a, b), signature, startIndex));
        }

        /// <summary>把空白压成单个空格（忽略换行/缩进的排版差异，只比语句序列）。</summary>
        private static string Canonical(string methodCode)
        {
            // 全部用字符码（32/10/9/13）：本文件不再出现反斜杠转义（写盘链路会吃掉转义符，
            // 与 QueenWaveWiringLockTests 里「用 (char)10 而不是转义序列」同一条教训）。
            var sb = new System.Text.StringBuilder(methodCode.Length);
            bool lastWasSpace = false;
            foreach (char c in methodCode)
            {
                bool isSpace = c == (char)32 || c == (char)10 || c == (char)9 || c == (char)13;
                if (isSpace)
                {
                    if (!lastWasSpace) sb.Append((char)32);
                    lastWasSpace = true;
                    continue;
                }
                sb.Append(c);
                lastWasSpace = false;
            }
            return sb.ToString().Trim();
        }

        /// <summary>逐行 Trim 去空行（等价锁的比较口径；不做任何语义改写）。</summary>
        private static string NormalizeForEquivalence(string methodCode, string from, string to)
        {
            string replaced = methodCode.Replace(from, to);
            var sb = new System.Text.StringBuilder();
            string[] lines = replaced.Split((char)10);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                sb.Append(line).Append((char)10);
            }
            return sb.ToString();
        }
    }
}
