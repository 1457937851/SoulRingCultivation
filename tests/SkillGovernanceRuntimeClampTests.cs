using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 数值配置批 a2 · spec §20 E1/E3/E4/E13 —— **运行期治理钳制层 + 全局主倍率注入**的 xUnit 契约。
    ///
    /// 锁面（逐条对应工单验收）：
    /// <list type="number">
    /// <item><b>逐键钳制语义</b>：dmg_scale / 半径四处 / 目标数 / 召唤数 / 投射物数 / 处决线——超帽钳到帽、
    ///   未超帽**原值位级不变**、0 与脏值不被本层判（各司其职）。</item>
    /// <item><b>E3 boost 豁免</b>：钳作用于 wire/plan 基础值，加成项乘**钳后**值 ⇒ 「买来的 +3%/分」超帽仍然生效
    ///   （若把钳挪到 boost 之后，本组必红——变异靶）。</item>
    /// <item><b>内置 1082 零钳</b>：全库计划在缺省帽下 <c>ClampedForGovernance</c> 恒返回**原实例**
    ///   （内置进 ClampInPlace / 帽被写死小值 → 本锁红）。</item>
    /// <item><b>主倍率不入引擎</b>：Core 引擎源码面零引用主倍率（只付设计强度，不付服主旋钮）。</item>
    /// <item><b>宿主接线源码锁</b>：施放期两链钳在年份/加成项之前、算伤器 dmg_scale 单点、empower 旁表零写、
    ///   控制台诊断同喂、ClampInPlace 无钳层引用（禁内置进净化）。</item>
    /// </list>
    /// <para>集合：除标量/计划层（纯函数，走显式 limits 实例）外，本文件还含**开关期处决窗口热路径**的行为锁
    /// （SkillToggleFinisherRegistry + SkillZoneActivityRuntime + SkillGovernanceRules.RuntimeLimits 三个进程级静态点）
    /// ⇒ 按仓库口径整体挂 StaticRuntimeState。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillGovernanceRuntimeClampTests
    {
        // ============================================================================================
        // 一、逐键钳制语义（标量层）
        // ============================================================================================

        [Fact]
        public void DmgScale_OverCap_ClampsAndUnderCap_IsBitIdentical()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxDmgScale = 4f;

            Assert.Equal(4f, SkillGovernanceRuntimeClamp.DmgScale(7.36f, limits), 6);
            Assert.True(BitConverter.SingleToInt32Bits(3.6f)
                == BitConverter.SingleToInt32Bits(SkillGovernanceRuntimeClamp.DmgScale(3.6f, limits)));
            // 缺省帽下内置极值 7.36 不动（内置「dmg_scale 不受钳」的根）
            Assert.True(BitConverter.SingleToInt32Bits(7.36f)
                == BitConverter.SingleToInt32Bits(SkillGovernanceRuntimeClamp.DmgScale(7.36f, SkillGovernanceLimitValues.Defaults)));
            // 0 / 脏值不归本层判（0 = 不伤害是作者语义）
            Assert.Equal(0f, SkillGovernanceRuntimeClamp.DmgScale(0f, limits), 6);
            Assert.True(float.IsNaN(SkillGovernanceRuntimeClamp.DmgScale(float.NaN, limits)));
        }

        [Fact]
        public void Radius_OverCap_Clamps_ZeroStaysZero()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxRadiusMeters = 12f;

            Assert.Equal(12f, SkillGovernanceRuntimeClamp.RadiusMeters(16f, limits), 6);
            Assert.Equal(15f, SkillGovernanceRuntimeClamp.RadiusMeters(15f, SkillGovernanceLimitValues.Defaults), 6);
            Assert.Equal(0f, SkillGovernanceRuntimeClamp.RadiusMeters(0f, limits), 6);   // 0 = 该几何不适用
        }

        [Fact]
        public void Counts_OnlyPositiveValuesAreClamped_ZeroMeansUnlimited()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxSummonsPerSkillCast = 2;
            limits.MaxProjectilesPerCast = 3;

            // 退役批 R3a：目标数钳制随 max_targets 机制退役（TargetCount 已删），计数两键口径不变
            Assert.Equal(2, SkillGovernanceRuntimeClamp.SummonCount(5, limits));
            Assert.Equal(3, SkillGovernanceRuntimeClamp.ProjectileCount(12, limits));
            Assert.Equal(4, SkillGovernanceRuntimeClamp.ProjectileCount(4, SkillGovernanceLimitValues.Defaults));
        }

        [Fact]
        public void HpThreshold_PerClassCaps_AndExemptPassthrough()
        {
            // 缺省：单体 0.3 / 群体 0.1；豁免（world_terrain）原样
            Assert.Equal(0.3f, SkillGovernanceRuntimeClamp.HpThreshold(0.9f, SkillFinisherAoEClass.Single, null), 6);
            Assert.Equal(0.1f, SkillGovernanceRuntimeClamp.HpThreshold(0.3f, SkillFinisherAoEClass.Group, null), 6);
            Assert.Equal(0.9f, SkillGovernanceRuntimeClamp.HpThreshold(0.9f, SkillFinisherAoEClass.Exempt, null), 6);
            // 帽内值位级不变（内置 W05_A02b 0.3 单体、W06_A07a 0.15 单体）
            Assert.True(BitConverter.SingleToInt32Bits(0.3f) == BitConverter.SingleToInt32Bits(
                SkillGovernanceRuntimeClamp.HpThreshold(0.3f, SkillFinisherAoEClass.Single, null)));
            // 0 / 负 / NaN 不归本层判
            Assert.Equal(0f, SkillGovernanceRuntimeClamp.HpThreshold(0f, SkillFinisherAoEClass.Group, null), 6);
            Assert.True(float.IsNaN(SkillGovernanceRuntimeClamp.HpThreshold(float.NaN, SkillFinisherAoEClass.Group, null)));
        }

        [Fact]
        public void HpThreshold_ZeroCap_DisablesThatClass()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxFinisherHpThresholdGroup = 0f;      // 0 = 禁用群体处决线（合法值）

            Assert.Equal(0f, SkillGovernanceRuntimeClamp.HpThreshold(0.1f, SkillFinisherAoEClass.Group, limits), 6);
            // 单体不受影响
            Assert.Equal(0.25f, SkillGovernanceRuntimeClamp.HpThreshold(0.25f, SkillFinisherAoEClass.Single, limits), 6);
            // 群体 ≤ 单体收敛仍在（raised group 被压回 single）
            var raised = SkillGovernanceLimitValues.Defaults.Clone();
            raised.MaxFinisherHpThresholdSingle = 0.2f;
            raised.MaxFinisherHpThresholdGroup = 0.4f;
            Assert.Equal(0.2f, SkillGovernanceRuntimeClamp.HpThreshold(0.6f, SkillFinisherAoEClass.Group, raised), 6);
        }

        [Fact]
        public void MainMultiplier_SanitizesTo1_AndNeverZeroesDamage()
        {
            Assert.Equal(1f, SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(null), 6);
            Assert.Equal(2.5f, SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(new SkillGovernanceLimitValues
            {
                GlobalSkillDamageMultiplier = 2.5f
            }), 6);
            // ≤0 / 脏值 ⇒ 1（没有「关掉伤害」语义）
            Assert.Equal(1f, SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(new SkillGovernanceLimitValues
            {
                GlobalSkillDamageMultiplier = 0f
            }), 6);
            Assert.Equal(1f, SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(new SkillGovernanceLimitValues
            {
                GlobalSkillDamageMultiplier = float.NaN
            }), 6);
        }

        // ============================================================================================
        // 二、计划级钳制（半径四处 / 计数三键）+ 中性零分配
        // ============================================================================================

        [Fact]
        public void Plan_WithinCaps_ReturnsSameInstance()
        {
            SkillPrimitivePlan plan = Compile(DefWithProjectile("CUST_CLAMP_OK", 12f, 5f, 2f, 3, 2f));

            Assert.Same(plan, plan.ClampedForGovernance(SkillGovernanceLimitValues.Defaults));
            Assert.Same(plan, SkillGovernanceRuntimeClamp.ClampPlan(plan, null));
        }

        [Fact]
        public void Plan_OverCapRadius_ClampsAllFourSites_AndKeepsUnrelatedGeometry()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxRadiusMeters = 10f;
            SkillPrimitivePlan plan = Compile(DefWithProjectile("CUST_CLAMP_RADIUS", 40f, 25f, 12f, 20f, 2f, summonRadius: 18f));

            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);

            Assert.NotSame(plan, clamped);
            Assert.Equal(10f, clamped.Targeting.Radius, 4);         // target.radius
            Assert.Equal(10f, clamped.Delivery.Radius, 4);          // delivery.radius
            Assert.Equal(10f, clamped.Delivery.SplashRadius, 4);    // delivery.splash_radius
            Assert.Equal(10f, clamped.Payloads[1].Radius, 4);       // payload.radius（召唤块）
            // 非治理面原样：target 距离/射程、投送距离、伤害倍率都不得被钳带跑
            Assert.Equal(plan.Targeting.Range, clamped.Targeting.Range, 4);
            Assert.Equal(plan.Delivery.Distance, clamped.Delivery.Distance, 4);
            Assert.Equal(plan.Payloads[0].Scale, clamped.Payloads[0].Scale, 4);
            Assert.Equal(plan.DmgScale, clamped.DmgScale, 4);
        }

        [Fact]
        public void Plan_Counts_ClampTargetsSummonsProjectiles_OnlyWhenPositive()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxSummonsPerSkillCast = 2;
            limits.MaxProjectilesPerCast = 5;
            SkillPrimitivePlan plan = Compile(DefWithProjectile("CUST_CLAMP_COUNT", 4f, 3f, 10f, 0f, 1f, count: 8, summonCount: 5));

            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);

            // 退役批 R3a：target_params.max_targets 机制已删 ⇒ 目标数钳制面退役，其余计数钳制不变
            Assert.Equal(5, clamped.Delivery.Count);
            Assert.Equal(2, clamped.Payloads[1].Count);
            // 缺省帽下该计划全在中性区 ⇒ 原实例
            Assert.Same(plan, plan.ClampedForGovernance(SkillGovernanceLimitValues.Defaults));
        }

        // ============================================================================================
        // 二·补：标准分批 a · spec §22 H3 —— 防超模帽**扩到块内伤害倍率**
        // ============================================================================================

        [Fact]
        public void Plan_BlockInternalDamageScale_IsClampedByDmgScaleCap()
        {
            // 重表达后倍率住进块内（根 = 1）⇒ 只钳根倍率等于没钳主单技上限。
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxDmgScale = 5f;
            SkillPrimitivePlan plan = Compile(DefWithProjectile("CUST_CLAMP_BLOCK_SCALE", 8f, 3f, 10f, 0f, 8f));

            Assert.Equal(8f, plan.Payloads[0].Scale, 4);                    // 编译出料原值
            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);
            Assert.NotSame(plan, clamped);
            Assert.Equal(5f, clamped.Payloads[0].Scale, 4);                 // 块内倍率按 DmgScale 同一张尺钳到帽
            Assert.Equal(plan.DmgScale, clamped.DmgScale, 4);               // 根倍率不归本钳改
            // 缺省帽 10 之下（内置块内极值 7.68）⇒ 原实例、逐位不变（中间态可玩）
            Assert.Same(plan, plan.ClampedForGovernance(SkillGovernanceLimitValues.Defaults));
        }

        [Fact]
        public void Plan_BlockInternalScale_NonDamageKinds_AreNotClamped()
        {
            // 只有伤害族三块（damage / dot / launch_projectile）的 Scale 是伤害倍率；
            // 增益/减益/治疗块的 Scale 不参与伤害链 ⇒ 不得被 DmgScale 帽顺手改（误钳 = 静默改玩法）。
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxDmgScale = 1f;
            SkillDefV3 def = DefWithProjectile("CUST_CLAMP_BLOCK_KIND", 4f, 3f, 10f, 0f, 2f);
            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = "vuln";
            debuff.Params["value"] = "20";
            debuff.Params["duration"] = "5";
            debuff.Params["scale"] = "6";
            def.Payloads.Add(debuff);
            SkillPrimitivePlan plan = Compile(def);

            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);
            Assert.Equal(1f, clamped.Payloads[0].Scale, 4);                 // damage 块被钳
            // apply_debuff 也接受 scale 键（减益强度），但 spec §21 范围 4 只把**伤害族三块**
            // （damage / dot / launch_projectile）列进扩面 ⇒ 本钳不动它；扩到减益族属另单决策（已登记）。
            Assert.Equal(plan.Payloads[1].Scale, clamped.Payloads[1].Scale, 4);
        }

        // ============================================================================================
        // 三、E3：钳在 boost 之前（花积分买的超帽范围不被静默削）
        // ============================================================================================

        [Fact]
        public void Boost_MultipliesClampedBase_NotRawBase()
        {
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxRadiusMeters = 10f;
            SkillDefV3 def = DefWithProjectile("CUST_CLAMP_BOOST", 40f, 3f, 10f, 0f, 2f, projectile: false);
            def.BoostKind = SkillBoostKind.Radius;
            def.BoostPoints = 10f;                       // +30% ⇒ 1.3
            SkillPrimitivePlan plan = Compile(def);

            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);
            Assert.Equal(10f, clamped.Targeting.Radius, 4);

            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);
            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(clamped, design);
            Assert.True(boosted.BoostApplied);

            // 正确口径：10 × 1.3 = 13（超帽生效 = 范围超闸豁免保留）
            Assert.Equal(13f, boosted.Targeting.Radius, 3);
            // 变异靶：若钳放在 boost 之后 ⇒ 会得到 10（被削掉 3 米）或 40×1.3 再钳 10 —— 两种都必红
            Assert.NotEqual(10f, boosted.Targeting.Radius, 3);
            Assert.NotEqual(40f * 1.3f, boosted.Targeting.Radius, 3);
        }

        // ============================================================================================
        // 三之二、开关期处决窗口（toggle×finisher）热路径：帽**现读** cfg、钳在评估前
        // ============================================================================================

        [Fact]
        public void ToggleFinisher_GroupCap_ClampsAtEvaluationTime_AndFollowsCfg()
        {
            SkillGovernanceLimitValues saved = SkillGovernanceRules.RuntimeLimits;
            try
            {
                SkillGovernanceRules.RuntimeLimits = SkillGovernanceLimitValues.Defaults.Clone();
                SkillToggleFinisherRegistry.Clear();
                SkillZoneActivityRuntime.ClearAll();

                var def = new SkillDefV3
                {
                    Kind = SkillDefKind.Active,
                    SkillId = "CUST_TOGGLE_CAP",
                    WuhunId = "W05",
                    Name = "钳制热路径",
                    School = "强攻",
                    Enabled = true,
                    Targeting = SkillTargeting.Self,
                    Delivery = SkillDelivery.PersistentZone,     // zone 载体 ⇒ H10 群体
                    Payloads = new List<SkillDefPayloadV3>()
                };
                def.FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    HpThreshold = 0.3f,                      // 定义值（内置 W05_A02a 同形）
                    Multiplier = 2f,
                    Execute = true
                };
                Assert.Equal(1, SkillToggleFinisherRegistry.Register(new List<SkillDefV3> { def }, new List<string>()));

                const int owner = 9301;
                Assert.True(SkillZoneActivityRuntime.Enter(owner, "CUST_TOGGLE_CAP", 5, "W05", 100f,
                    SkillZoneActivitySource.Zone, 42));

                // 1) 缺省群体帽 0.1 ⇒ 定义 0.3 在评估前被钳 ⇒ 目标 15% **不触发**（裸 0.3 会触发 = 变异靶）
                Assert.False(SkillToggleFinisherRules.EvaluateForOwner(owner, 100f, 15f, 100f, false).Active);
                // 帽内 5% 仍照旧触发（钳不误伤正常值）
                Assert.True(SkillToggleFinisherRules.EvaluateForOwner(owner, 100f, 5f, 100f, false).Active);

                // 2) 房主把群体帽抬到 0.3 ⇒ 同一已开启窗口立刻按新帽生效（钳值现读，不攥载入期旧帽）
                var raised = SkillGovernanceLimitValues.Defaults.Clone();
                raised.MaxFinisherHpThresholdSingle = 0.3f;
                raised.MaxFinisherHpThresholdGroup = 0.3f;
                SkillGovernanceRules.RuntimeLimits = raised;
                Assert.True(SkillToggleFinisherRules.EvaluateForOwner(owner, 100f, 15f, 100f, false).Active);
            }
            finally
            {
                SkillGovernanceRules.RuntimeLimits = saved;
                SkillToggleFinisherRegistry.Clear();
                SkillZoneActivityRuntime.ClearAll();
            }
        }

        [Fact]
        public void BoostDamage_MultipliesClampedBlockScale_NotRawBlockScale()
        {
            // E3 乘序（spec §22 H3）：帽钳块内基础 → boost 乘**钳后**值。
            // 若把帽错放进算伤器入口，则会把 boost/精调后的乘积一起削（这里 boost 后应得 5×1.2=6，
            // 错位实现会得到 min(8×1.2, 5)=5）。
            var limits = SkillGovernanceLimitValues.Defaults.Clone();
            limits.MaxDmgScale = 5f;
            SkillDefV3 def = DefWithProjectile("CUST_CLAMP_BLOCK_BOOST", 4f, 3f, 10f, 0f, 8f, projectile: false);
            def.BoostKind = SkillBoostKind.Damage;
            def.BoostPoints = 4f;                       // 每分 +5% ⇒ ×1.2
            SkillPrimitivePlan plan = Compile(def);

            SkillPrimitivePlan clamped = plan.ClampedForGovernance(limits);
            Assert.Equal(5f, clamped.Payloads[0].Scale, 4);

            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);
            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(clamped, design);
            Assert.True(boosted.BoostApplied);
            Assert.Equal(6f, boosted.Payloads[0].Scale, 3);   // 5（钳后基础）× 1.2
        }

        // ============================================================================================
        // 四、内置 1082 全库零钳（禁内置进 ClampInPlace / 帽被写死小值）
        // ============================================================================================

        [Fact]
        public void Builtin1082_AllPlans_AreUntouchedByGovernanceClamp()
        {
            List<SkillDefV3> defs = LoadAdaptedBaseline();
            Assert.True(defs.Count >= 1082, "内置库条数异常：" + defs.Count);

            var touched = new List<string>();
            int compiled = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null) continue;
                SkillPrimitivePlan plan;
                string error;
                if (!SkillDefV3Migrator.TryCompile(def, out plan, out error))
                {
                    continue;   // 被动/不可编译行：本锁只覆盖能出计划的行（0 编译失败锁另有其测）
                }
                compiled++;
                if (!ReferenceEquals(plan, plan.ClampedForGovernance(SkillGovernanceLimitValues.Defaults)))
                {
                    touched.Add(def.SkillId);
                }
            }
            Assert.True(compiled >= 500, "可编译行数异常：" + compiled);   // 实跑 578 条主动技可出计划
            Assert.True(touched.Count == 0,
                "内置计划被运行期钳制改动（缺省帽下必须逐条零钳）：" + string.Join(",", touched));
        }

        // ============================================================================================
        // 五、源码锁（宿主接线 + 红线）
        // ============================================================================================


        [Fact]
        public void SourceLock_EmpowerSideTable_IsClampedNotMutated()
        {
            string runner = Code("src", "SkillPrimitiveRunner.cs");
            Assert.Contains("SkillGovernanceRuntimeClamp.ClampPlan(", runner, StringComparison.Ordinal);
            // 旁表零写：empower 武装处只能把钳后的新实例交给账本，不得写回注册表
            Assert.DoesNotContain("SkillEmpowerPayloadRegistry.Register(", runner, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_DamageApplier_ClampsDmgScaleAndInjectsMainMultiplier()
        {
            // 用整文件面断言（该类同名重载三处，方法体抽取会命中 2 参转发壳；钳/倍率都只出现在唯一主算伤体内）
            string body = Code("src", "CombatDamageApplier.cs");

            // dmg_scale 单点钳（wire 值，不钳 boost 倍率）
            Assert.Contains("SkillGovernanceRuntimeClamp.DmgScale(dmgScale, SkillGovernanceRules.RuntimeLimits)", body);
            // 主倍率注入：只乘一次，同一 Floor 守卫包住整积（含逐段乘区）
            Assert.Contains("MainSkillDamageMultiplier(SkillGovernanceRules.RuntimeLimits)", body);
            Assert.Contains("Mathf.Max(0.1f, scopeMod.DamageMult * trueBodyMonsterMult * globalSkillMul)", body);
            Assert.Contains("Mathf.Max(0.1f, partMod.DamageMult * trueBodyMonsterMult * globalSkillMul)", body);
            Assert.Equal(1, CountOf(body, "MainSkillDamageMultiplier("));
        }

        [Fact]
        public void SourceLock_ConsoleDiagnostic_SameFeedAsRuntime()
        {
            string body = SourceLockKit.ExtractMethodBody(Code("src", "ConsoleCommands.cs"), "private static void DdSkillCalc(");
            Assert.Contains("MainSkillDamageMultiplier(SkillGovernanceRules.RuntimeLimits)", body);
            Assert.Contains("res.TotalDamage * globalSkillMul", body);
        }

        [Fact]
        public void SourceLock_ClampInPlaceStaysL2Only_AndNeverSeesTheRuntimeLayer()
        {
            // 整个 L2 载入层（ClampInPlace 与其逐定义体 ClampOneInPlace）都不得引用运行期钳层：
            // 只锁 ClampInPlace 方法体会被「顺着 ClampOneInPlace 插进去」绕过（实跑变异已证）。
            string core = SourceLockKit.StripComments(Code("src", "Core", "SkillGovernanceRules.cs"));
            Assert.DoesNotContain("SkillGovernanceRuntimeClamp", core, StringComparison.Ordinal);
            Assert.DoesNotContain("GlobalSkillDamageMultiplier", core, StringComparison.Ordinal);
            Assert.DoesNotContain("MaxFinisherHpThresholdSingle", core, StringComparison.Ordinal);

            // 钳层自己也不得改定义对象（零数据改动：只产出新计划）
            string layer = SourceLockKit.StripComments(Code("src", "Core", "SkillGovernanceRuntimeClamp.cs"));
            Assert.DoesNotContain(".DmgScale =", layer, StringComparison.Ordinal);
            Assert.DoesNotContain(".HpThreshold =", layer, StringComparison.Ordinal);
            Assert.DoesNotContain("ClampInPlace", layer, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_IntegralEngineNeverReadsMainMultiplier()
        {
            foreach (string file in new[] { "SkillForgeIntegralRules.cs", "SkillIntegralQuotaConfig.cs" })
            {
                string core = SourceLockKit.StripComments(Code("src", "Core", file));
                Assert.DoesNotContain("GlobalSkillDamageMultiplier", core, StringComparison.Ordinal);
                Assert.DoesNotContain("MainSkillDamageMultiplier", core, StringComparison.Ordinal);
                Assert.DoesNotContain("SkillGovernanceRuntimeClamp", core, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void SourceLock_FinisherClamp_FeedsConfigNotArithmetic()
        {
            // 处决线：钳在 SkillFinisherConfig 构造前；SkillFinisherRules 文件不得出现钳层引用（算术不动）
            string rules = SourceLockKit.StripComments(Code("src", "Core", "SkillFinisherRules.cs"));
            Assert.DoesNotContain("SkillGovernanceRuntimeClamp", rules, StringComparison.Ordinal);
            Assert.DoesNotContain("MaxFinisherHpThresholdSingle", rules, StringComparison.Ordinal);

            string toggle = SourceLockKit.StripComments(Code("src", "Core", "SkillToggleFinisherRules.cs"));
            Assert.Contains("SkillGovernanceRuntimeClamp.HpThreshold(", toggle, StringComparison.Ordinal);
            Assert.Contains("new SkillFinisherConfig(config.Enabled, config.Trigger, threshold, config.Multiplier)", toggle);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static SkillDefV3 Def(string skillId, params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "运行期钳制测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3,
                Slot = 4
            };
            for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            return def;
        }

        private static SkillDefPayloadV3 Damage(string scale, string radius = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            if (radius != null) p.Params["radius"] = radius;
            return p;
        }

        /// <summary>
        /// 带几何的计划定义：默认「圆域选敌 + 投射物投送」（半径四处 + 计数三键都能覆盖到）；
        /// <paramref name="projectile"/> = false ⇒ 换成 instant（只测选敌半径）。
        /// </summary>
        private static SkillDefV3 DefWithProjectile(string skillId, float targetRadius,
            float deliveryRadius, float distance, float splashRadius, float dmgScale,
            int count = 0, float summonRadius = 0f, int summonCount = 0, bool projectile = true)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "运行期钳制测试技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = projectile ? SkillDelivery.Projectile : SkillDelivery.Instant,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3,
                Slot = 4
            };
            def.TargetParams["radius"] = F(targetRadius);
            if (projectile)
            {
                def.DeliveryParams["speed"] = "20";
                def.DeliveryParams["radius"] = F(deliveryRadius);
                def.DeliveryParams["distance"] = F(distance);
                if (splashRadius > 0f) def.DeliveryParams["splash_radius"] = F(splashRadius);
                if (count > 0) def.DeliveryParams["count"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["scale"] = F(dmgScale);
            def.Payloads.Add(damage);
            if (summonCount > 0 || summonRadius > 0f)
            {
                // payload.params.radius 只有部分效果块消费（召唤/回复/增益/…），damage 块合法键里没有它
                var summon = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
                summon.Params["count"] = (summonCount > 0 ? summonCount : 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (summonRadius > 0f) summon.Params["radius"] = F(summonRadius);
                def.Payloads.Add(summon);
            }
            return def;
        }

        private static string F(float value)
        {
            return value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        private static List<SkillDefV3> LoadAdaptedBaseline()
        {
            string path = FirstExisting("data/skill_baseline_v4.json", "dev/migration/skill_baseline_v4.json");
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ReadText(path), out defs, out error), path + "：" + error);
            return defs;
        }

        private static string FirstExisting(params string[] relativePaths)
        {
            string root = RepoRoot();
            foreach (string relative in relativePaths)
            {
                string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return path;
            }
            throw new InvalidOperationException("找不到库文件（候选：" + string.Join(" / ", relativePaths) + "）");
        }

        private static string ReadText(string path)
        {
            return new System.Text.UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int index = 0;
            while (true)
            {
                index = text.IndexOf(needle, index, StringComparison.Ordinal);
                if (index < 0) return count;
                count++;
                index += needle.Length;
            }
        }

        private static string Code(params string[] parts)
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
    }
}
