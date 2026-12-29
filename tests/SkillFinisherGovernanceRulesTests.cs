using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**不读**进程级静态注入面——所有帽/计价入口都把 limits
    /// **显式传入**（<c>SkillGovernanceLimitValues.Defaults.Clone()</c> 或 null），从不读可变静态
    /// <c>SkillGovernanceRules.RuntimeLimits</c> ⇒ 不挂 [Collection]。
    /// </summary>
    /// <summary>
    /// 积分片 b · 处决治理帽（C3 安全路径 + H10 群体判定单源）契约锁。
    /// <para>锁面：① 分类闭集逐项（H10）；② 帽值单源（单体 = SkillFinisherRules.DefaultHpThreshold，群体 = 0.1）；
    /// ③ 写门方言才拒（自定义红 / 内置不拒载）；④ 引擎计价按帽封顶；⑤ 红线：SkillFinisherRules 即死单源算术与
    /// DefaultHpThreshold 一字不动（运行期钳制在 SkillFinisherGovernanceRules/引擎侧按当前世界 cfg 帽做，E1 反转）。</para>
    /// </summary>
    public sealed class SkillFinisherGovernanceRulesTests
    {
        // ============================================================================================
        // 一、H10 群体判定闭集（单源 Classify）
        // ============================================================================================

        [Theory]
        [InlineData(SkillTargeting.EnemyCircleSelf)]
        [InlineData(SkillTargeting.EnemyCirclePoint)]
        [InlineData(SkillTargeting.EnemyLine)]
        [InlineData(SkillTargeting.EnemyCone)]
        [InlineData(SkillTargeting.AlliesRadius)]
        public void Classify_RangeTargetingFamily_IsGroup(SkillTargeting targeting)
        {
            var def = new SkillDefV3 { Targeting = targeting, Delivery = SkillDelivery.Instant };
            Assert.Equal(SkillFinisherAoEClass.Group, SkillFinisherGovernanceRules.Classify(def));
        }

        [Theory]
        [InlineData(SkillTargeting.Self)]
        [InlineData(SkillTargeting.EnemyFrontSingle)]
        public void Classify_SingleTargetingFamily_IsSingle(SkillTargeting targeting)
        {
            var def = new SkillDefV3 { Targeting = targeting, Delivery = SkillDelivery.Instant };
            Assert.Equal(SkillFinisherAoEClass.Single, SkillFinisherGovernanceRules.Classify(def));
        }

        [Theory]
        [InlineData(SkillDelivery.PersistentZone)]
        [InlineData(SkillDelivery.ChainJump)]
        public void Classify_ZoneOrChainDelivery_IsGroup(SkillDelivery delivery)
        {
            var def = new SkillDefV3 { Targeting = SkillTargeting.Self, Delivery = delivery };
            Assert.Equal(SkillFinisherAoEClass.Group, SkillFinisherGovernanceRules.Classify(def));
        }

        [Fact]
        public void Classify_ProjectileWithSplash_IsGroup_WithoutSplashIsSingle()
        {
            var splash = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Projectile };
            splash.DeliveryParams["splash_radius"] = "3";
            Assert.Equal(SkillFinisherAoEClass.Group, SkillFinisherGovernanceRules.Classify(splash));

            var plain = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Projectile };
            plain.DeliveryParams["splash_radius"] = "0";
            Assert.Equal(SkillFinisherAoEClass.Single, SkillFinisherGovernanceRules.Classify(plain));
        }

        [Fact]
        public void Classify_EmpowerBounceEffective_IsGroup()
        {
            var bounce = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Empower };
            bounce.Empower = new SkillDefEmpowerV3 { BounceCount = 2, BounceRadius = 6f };
            Assert.Equal(SkillFinisherAoEClass.Group, SkillFinisherGovernanceRules.Classify(bounce));

            // 两键任一为 0 ⇒ 不真的弹（与 SkillBounceRules 同判据）⇒ 单体
            var noRadius = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Empower };
            noRadius.Empower = new SkillDefEmpowerV3 { BounceCount = 2, BounceRadius = 0f };
            Assert.Equal(SkillFinisherAoEClass.Single, SkillFinisherGovernanceRules.Classify(noRadius));
        }

        [Fact]
        public void Classify_WorldTerrain_IsExempt()
        {
            var def = new SkillDefV3 { Targeting = SkillTargeting.WorldTerrain, Delivery = SkillDelivery.Instant };
            Assert.Equal(SkillFinisherAoEClass.Exempt, SkillFinisherGovernanceRules.Classify(def));
        }

        [Fact]
        public void Classify_NullDef_IsSingleConservative()
        {
            Assert.Equal(SkillFinisherAoEClass.Single, SkillFinisherGovernanceRules.Classify(null));
        }

        // ============================================================================================
        // 二、帽值单源（0.3 / 0.1 / 0）
        // ============================================================================================

        [Fact]
        public void Caps_SingleIsFinisherRulesDefault_GroupIsPointOne()
        {
            // 🔴 单源锁：单体帽缺省必须**就是** SkillFinisherRules.DefaultHpThreshold（禁造第二个 0.3）
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, SkillFinisherGovernanceRules.SingleHpThresholdCap);
            Assert.Equal(0.3f, SkillFinisherGovernanceRules.SingleHpThresholdCap, 6);
            Assert.Equal(0.1f, SkillFinisherGovernanceRules.GroupHpThresholdCap, 6);
            Assert.Equal(0f, SkillFinisherGovernanceRules.FreeHpThresholdCap, 6);
            // cfg 缺省注入位也必须是同值（未注入 ⇒ 与历史逐位一致）
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, SkillFinisherGovernanceRules.SingleHpThresholdCapFor(null));
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, SkillFinisherGovernanceRules.SingleHpThresholdCapFor(Limits()));

            var single = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Instant };
            var group = new SkillDefV3 { Targeting = SkillTargeting.EnemyCircleSelf, Delivery = SkillDelivery.Instant };
            Assert.Equal(0.3f, SkillFinisherGovernanceRules.HpThresholdCap(single, null), 6);
            Assert.Equal(0.1f, SkillFinisherGovernanceRules.HpThresholdCap(group, null), 6);
        }

        /// <summary>缺省上限表（含 hp 两档缺省值；与 SkillGovernanceLimitValues.Defaults 同构造）。</summary>
        private static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceLimitValues.Defaults.Clone();
        }

        // ============================================================================================
        // 二-b、数值配置批 a1（spec §20 E8/E9）：单体帽 cfg 化 + group ≤ single 比较 cfg 值
        // ============================================================================================

        [Fact]
        public void Caps_SingleFollowsCfgInjection()
        {
            var single = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Instant };
            var limits = Limits();
            limits.MaxFinisherHpThresholdSingle = 0.9f;

            // 单体定义 ⇒ 帽 = cfg 单体值（90% 斩杀可达，E2 反求的前提）
            Assert.Equal(0.9f, SkillFinisherGovernanceRules.SingleHpThresholdCapFor(limits), 6);
            Assert.Equal(0.9f, SkillFinisherGovernanceRules.HpThresholdCap(single, limits), 6);

            float cap;
            Assert.False(SkillFinisherGovernanceRules.Exceeds(single, 0.9f, limits, out cap));
            Assert.True(SkillFinisherGovernanceRules.Exceeds(single, 0.91f, limits, out cap));
            // 计价帽也随 cfg：帽上调后 0.9 全额计价（防「帽上调、计价仍按 0.3」的低计价洞）
            Assert.Equal(0.9f, SkillFinisherGovernanceRules.PricedThreshold(single, 0.9f, limits), 6);
        }

        [Fact]
        public void Caps_GroupNeverExceedsCfgSingle()
        {
            var group = new SkillDefV3 { Targeting = SkillTargeting.EnemyCirclePoint, Delivery = SkillDelivery.Instant };
            // 正规配置：单体抬到 0.9、群体留在 0.1 ⇒ 各自生效（不再被旧常量 0.3 误伤）
            var raised = Limits();
            raised.MaxFinisherHpThresholdSingle = 0.9f;
            Assert.Equal(0.1f, SkillFinisherGovernanceRules.HpThresholdCap(group, raised), 6);

            // 群体设得比单体还宽松 ⇒ 收敛到 **cfg 单体值**（E8：比较的是 cfg 值，不是常量）
            var absurd = Limits();
            absurd.MaxFinisherHpThresholdSingle = 0.9f;
            absurd.MaxFinisherHpThresholdGroup = 0.95f;
            Assert.Equal(0.9f, SkillFinisherGovernanceRules.HpThresholdCap(group, absurd), 6);

            // 旧断言保留：群体 0.9 配缺省单体 0.3 ⇒ 收敛到 0.3
            var legacy = new SkillGovernanceLimitValues { MaxFinisherHpThresholdGroup = 0.9f };
            Assert.Equal(SkillFinisherGovernanceRules.SingleHpThresholdCap,
                SkillFinisherGovernanceRules.HpThresholdCap(group, legacy), 6);
        }

        [Fact]
        public void Caps_ZeroIsDisable_NegativeFallsBackToDefault()
        {
            var group = new SkillDefV3 { Targeting = SkillTargeting.EnemyCirclePoint, Delivery = SkillDelivery.Instant };
            var single = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Instant };

            // E8：两档都**允许 0**（= 禁用该档处决线）；>0 的阈值因此全部超帽
            var zeroGroup = new SkillGovernanceLimitValues { MaxFinisherHpThresholdGroup = 0f };
            Assert.Equal(0f, SkillFinisherGovernanceRules.HpThresholdCap(group, zeroGroup), 6);
            Assert.True(SkillFinisherGovernanceRules.Exceeds(group, 0.05f, zeroGroup, out _));

            var zeroSingle = new SkillGovernanceLimitValues { MaxFinisherHpThresholdSingle = 0f };
            Assert.Equal(0f, SkillFinisherGovernanceRules.HpThresholdCap(single, zeroSingle), 6);
            Assert.True(SkillFinisherGovernanceRules.Exceeds(single, 0.05f, zeroSingle, out _));

            // 负值 / NaN / ±Inf 是脏值 ⇒ 回落拍板常量（不是「禁用」语义）
            var dirty = new SkillGovernanceLimitValues
            {
                MaxFinisherHpThresholdGroup = -0.5f,
                MaxFinisherHpThresholdSingle = float.NaN,
            };
            Assert.Equal(SkillFinisherGovernanceRules.GroupHpThresholdCap,
                SkillFinisherGovernanceRules.HpThresholdCap(group, dirty), 6);
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold,
                SkillFinisherGovernanceRules.HpThresholdCap(single, dirty), 6);
        }

        [Fact]
        public void Sanitize_HpCapsKeepZeroFallbackNegative_AndAlsoFixSingle()
        {
            // Sanitize 特例（spec §20 E8）：hp 帽 0 合法（= 禁用），负/NaN/±Inf 回落缺省
            var v = new SkillGovernanceLimitValues
            {
                MaxFinisherHpThresholdGroup = 0f,
                MaxFinisherHpThresholdSingle = -0.2f,
            };
            v.Sanitize();
            Assert.Equal(0f, v.MaxFinisherHpThresholdGroup, 6);
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, v.MaxFinisherHpThresholdSingle, 6);

            var nan = new SkillGovernanceLimitValues { MaxFinisherHpThresholdSingle = float.PositiveInfinity };
            nan.Sanitize();
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, nan.MaxFinisherHpThresholdSingle, 6);

            // Sanitize 不写回 group ≤ single 收敛（比较单源在读侧 HpThresholdCapFor）
            var pair = new SkillGovernanceLimitValues
            {
                MaxFinisherHpThresholdSingle = 0.2f,
                MaxFinisherHpThresholdGroup = 0.5f,
            };
            pair.Sanitize();
            Assert.Equal(0.5f, pair.MaxFinisherHpThresholdGroup, 6);
        }

        [Fact]
        public void Exceeds_GroupThresholdAboveCap_True_SingleAtCap_False()
        {
            var group = new SkillDefV3 { Targeting = SkillTargeting.EnemyCircleSelf, Delivery = SkillDelivery.PersistentZone };
            var single = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Instant };
            float cap;

            Assert.True(SkillFinisherGovernanceRules.Exceeds(group, 0.3f, null, out cap));
            Assert.Equal(0.1f, cap, 6);
            Assert.False(SkillFinisherGovernanceRules.Exceeds(group, 0.1f, null, out cap));
            Assert.False(SkillFinisherGovernanceRules.Exceeds(single, 0.3f, null, out cap));

            // 脏值/非正值不在这里判（脏值单源在 lint 与面板回弹）
            Assert.False(SkillFinisherGovernanceRules.Exceeds(group, float.NaN, null, out cap));
            Assert.False(SkillFinisherGovernanceRules.Exceeds(group, float.PositiveInfinity, null, out cap));
            Assert.False(SkillFinisherGovernanceRules.Exceeds(group, 0f, null, out cap));
        }

        [Fact]
        public void PricedThreshold_CapsAtGovernanceCap()
        {
            var group = new SkillDefV3 { Targeting = SkillTargeting.EnemyCone, Delivery = SkillDelivery.Instant };
            var single = new SkillDefV3 { Targeting = SkillTargeting.EnemyFrontSingle, Delivery = SkillDelivery.Instant };

            Assert.Equal(0.1f, SkillFinisherGovernanceRules.PricedThreshold(group, 0.3f, null), 6);
            Assert.Equal(0.1f, SkillFinisherGovernanceRules.PricedThreshold(group, 0.1f, null), 6);
            Assert.Equal(0.3f, SkillFinisherGovernanceRules.PricedThreshold(single, 0.3f, null), 6);
            Assert.Equal(0f, SkillFinisherGovernanceRules.PricedThreshold(single, 0f, null), 6);
            Assert.Equal(0f, SkillFinisherGovernanceRules.PricedThreshold(single, float.NaN, null), 6);
        }

        // ============================================================================================
        // 三、写门方言：自定义红拒 / 内置方言绝不拒载
        // ============================================================================================

        [Fact]
        public void WriteGate_CustomGroupOverCap_RejectedWithFinisherThresholdCode()
        {
            SkillDefV3 def = ExecuteDef("dd_custom_group_execute", SkillTargeting.EnemyCircleSelf, SkillDelivery.PersistentZone, 0.3f);
            SkillGovernanceVerdict verdict = SkillGovernanceRules.Evaluate(def, 0, SkillGovernanceLimitValues.Defaults, true);

            Assert.False(verdict.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.FinisherThreshold, verdict.Code);
            Assert.Contains("群体", verdict.ReasonZh);
            Assert.Contains("0.1", verdict.LimitValue);
        }

        [Fact]
        public void WriteGate_CustomSingleAtCap_Accepted()
        {
            SkillDefV3 def = ExecuteDef("dd_custom_single_execute", SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, 0.3f);
            SkillGovernanceVerdict verdict = SkillGovernanceRules.Evaluate(def, 0, SkillGovernanceLimitValues.Defaults, true);
            Assert.True(verdict.Accepted, verdict.ReasonZh);
        }

        [Fact]
        public void WriteGate_BuiltinDialect_OverCapNotRejected()
        {
            // 内置入池/打包方言（requireCustomSkillIdShape=false）**绝不拒载**：超帽行只留 lint 黄字诊断。
            SkillDefV3 def = ExecuteDef("W05_A02a", SkillTargeting.EnemyCircleSelf, SkillDelivery.PersistentZone, 0.3f);
            SkillGovernanceVerdict verdict = SkillGovernanceRules.Evaluate(def, 0, SkillGovernanceLimitValues.Defaults, false);
            Assert.True(verdict.Accepted, verdict.ReasonZh);

            // 内置入池方言（= SkillGovernanceRules.LintOptions(limits, requireCustomSkillIdShape: false)，
            // 与技能池 Build 同口径）：未知参键不当红（那是打包期口径），处决帽只给黄字。
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues.Defaults, false));
            bool found = false;
            var codes = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                codes.Add(report.Issues[i].Severity + ":" + report.Issues[i].Code);
                Assert.NotEqual(SkillDefLintSeverity.Red, report.Issues[i].Severity);
                if (report.Issues[i].Code == SkillDefV3Lint.YFinisherThresholdGroupCap) found = true;
            }
            Assert.True(found, "内置方言超帽行必须给黄字诊断（finisher_threshold_group_cap）；实际=" + string.Join(",", codes));
        }

        [Fact]
        public void Lint_CustomDialect_NoDuplicateYellowWithWriteGateRed()
        {
            // 自定义方言（RequireCustomSkillIdShape=true）不重复报黄：红由写门 CheckLimits 承担。
            SkillDefV3 def = ExecuteDef("dd_custom_group_execute2", SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, 0.3f);
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues.Defaults));
            for (int i = 0; i < report.Issues.Count; i++)
            {
                Assert.NotEqual(SkillDefV3Lint.YFinisherThresholdGroupCap, report.Issues[i].Code);
            }
        }

        // ============================================================================================
        // 四、引擎计价帽（耗分按帽封顶）
        // ============================================================================================

        [Fact]
        public void Engine_GroupExecuteBlock_PricedAtGroupCap()
        {
            SkillDefV3 group = ExecuteDef("dd_custom_group_price", SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, 0.3f);
            SkillDefV3 groupAtCap = ExecuteDef("dd_custom_group_price2", SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant, 0.1f);
            SkillIntegralEstimate pricedOver = SkillForgeIntegralRules.Estimate(group);
            SkillIntegralEstimate pricedCap = SkillForgeIntegralRules.Estimate(groupAtCap);
            Assert.Equal(pricedCap.Cost, pricedOver.Cost, 3);

            // 单体同值贵 4 分（0.3 在单体档合法且计费：6 步 vs 群体 2 步 ⇒ 差 4）
            SkillDefV3 single = ExecuteDef("dd_custom_single_price", SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant, 0.3f);
            float singleCost = SkillForgeIntegralRules.Estimate(single).Cost;
            Assert.Equal(singleCost - 4f, pricedOver.Cost, 3);
        }

        // ============================================================================================
        // 五、红线：SkillFinisherRules 算术与 DefaultHpThreshold 不动（单源自身不钳；运行期钳制在 SkillGovernanceRuntimeClamp 另层）
        // ============================================================================================

        [Fact]
        public void RedLine_FinisherRulesStillEvaluatesOverCapGroupDef()
        {
            Assert.Equal(0.3f, SkillFinisherRules.DefaultHpThreshold, 6);
            // 单源直调不经过钳制层：超帽值在此照旧按原值判定（真实施放路径由 SkillGovernanceRuntimeClamp.HpThreshold
            // 先按当前世界 cfg 帽钳，钳在 config 构造前）
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(
                new SkillFinisherConfig(true, SkillFinisherTrigger.LowHp, 0.25f, 2f), false, 10f, 100f);
            Assert.True(eval.TriggerMatched);
        }

        // ---- 构造器 ----

        private static SkillDefV3 ExecuteDef(string id, SkillTargeting targeting, SkillDelivery delivery, float hpThreshold)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                SkillId = id,
                WuhunId = "W01",
                School = "强攻",
                Name = "处决探针",
                Targeting = targeting,
                Delivery = delivery,
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    Execute = true,
                    HpThreshold = hpThreshold,
                    Multiplier = 2f,
                    Cost = 15f
                }
            };
            var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            block.Params["scale"] = "1";
            block.Params["type"] = "slash";
            block.Params["execute"] = "1";
            block.Params["hp_threshold"] = hpThreshold.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            def.Payloads.Add(block);
            // 区域投送的必需参数（缺 duration 是 lint 红，会抢在本用例的处决帽前面）
            if (delivery == SkillDelivery.PersistentZone) def.DeliveryParams["duration"] = "5";
            // C 平衡批 C4（2026-12-14）：目标几何缺键改按**生效值**计费（enemy_front_single 缺 angle ⇒ 180° = 3 分）。
            // 本用例只量「处决线治理帽的单体/群体差量」⇒ 显式落免费档值（angle 45 / range 8）把几何费清零，
            // 否则 single 行会多背 3 分几何费，让 4 分差量断言失真。
            def.TargetParams["angle"] = "45";
            def.TargetParams["range"] = "8";
            return def;
        }
    }
}
