using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 2026-12-08 工单 spec-forge-reskin-payloadgate：治理闸**容器扩扫**（写门/lint/钳制三面同源）。
    //
    // 背景（用户实测）：工坊给 empower.attack_payload / empty_cast.fallback / toggle.off_payloads 的
    // 参数行挂了「超过治理上限 X，保存将被拒绝」的实时红字，但写门 CheckLimits 只扫
    // def.TargetParams / def.DeliveryParams / def.Payloads ⇒ 半径 999 照存（红字说谎）。
    // 本批补治理闸（不是撤提示），并把后续同族缺口一并收口：
    //   ① empower.attack_payload ② empty_cast.fallback ③ toggle.off_payloads
    //   ④ true_body_variant.payloads + 两档字典 ⑤ segments.segments[].params
    //
    // 单源：SkillGovernanceRules.EnumerateAllPayloads（容器清单唯一真源）。
    // 本文件覆盖工单 A9 的六组用例 + A8 防漂移源码锁。
    // ============================================================================================
    public sealed class SkillPayloadGovernanceSitesTests
    {
        private static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceLimitValues.Defaults.Clone();
        }

        private static string Num(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Num(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static SkillDefPayloadV3 SummonPayload(string count, string radius)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            if (count != null) p.Params["count"] = count;
            if (radius != null) p.Params["radius"] = radius;
            // 待办#19（片 3a）：summon 块必须带真单位名，否则 lint 红 summon_unit_required 会先于治理闸拒收，
            // 这批容器测试要测的是治理判定/clamp，不是 summon 合法性 ⇒ 一律补合法单位（首项软泥）。
            p.Params[SkillEntityParamKeys.Unit] = SkillSummonUnitCatalog.WritableOf(SkillSummonUnitCatalog.PrefabBlob);
            return p;
        }

        private static SkillDefPayloadV3 DamagePayload()
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            return p;
        }

        /// <summary>
        /// 基础定义：lint 干净的主动技（custom id 形态 ⇒ 用户库口径），主载荷 = 一条召唤块（count 1 / radius 4）。
        /// 为什么主载荷用召唤块：Summon 是同时放行 count 与 radius 的 kind（半径试验不附带未知键红），
        /// 且段覆盖 count 例外的判据正是「主载荷含召唤块」。
        /// </summary>
        private static SkillDefV3 BaseDef(string id)
        {
            var def = new SkillDefV3
            {
                SkillId = id,
                WuhunId = "W01",
                Name = "容器扩扫测试技",
                School = "强攻",
                Kind = SkillDefKind.Active,
                // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["range"] = "12";
            def.Payloads.Add(SummonPayload("1", "4"));
            return def;
        }

        /// <summary>主载荷换成纯伤害块（= 主载荷不含召唤块，段覆盖 count 例外用）。</summary>
        private static SkillDefV3 DefWithoutMainSummon(string id)
        {
            SkillDefV3 def = BaseDef(id);
            def.Payloads.Clear();
            def.Payloads.Add(DamagePayload());
            return def;
        }

        /// <summary>
        /// projectile 形态的 lint 干净定义（与 SkillGovernanceRulesTests 的 splash 用例同一形状）：
        /// <c>splash_radius</c> 是 projectile 的形态专属键（s_deliveryExclusiveOwners）⇒ 主字典那条溅射半径必须给
        /// projectile + <c>speed</c> 才不会先被 lint 红拦住（否则测的就变成 lint 不是治理）。
        /// </summary>
        private static SkillDefV3 ProjectileDef(string id)
        {
            SkillDefV3 def = DefWithoutMainSummon(id);
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            return def;
        }

        private static SkillDefToggleV3 DisabledToggle()
        {
            var toggle = new SkillDefToggleV3();
            toggle.Enabled = false;
            return toggle;
        }

        // ============================================================================================
        // ① 每容器 radius/count 边界三例（at-cap 收 / over 拒 / 码 + ReasonZh 含位置）
        // ============================================================================================

        /// <summary>
        /// 半径试验的公共骨架：把「往某容器写半径」抽成 setter，三例一次问完。
        /// over 时断错误码 + 理由文本（含容器/路径），at-cap 时必须通过（边界不误伤）。
        /// </summary>
        private static void AssertRadiusGoverned(string label, SkillDefV3 def, Action<SkillDefV3, string> setRadius,
            string expectedReason)
        {
            SkillGovernanceLimitValues limits = Limits();
            float cap = limits.MaxRadiusMeters;

            setRadius(def, Num(cap));
            SkillGovernanceVerdict atCap = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.True(atCap.Accepted, label + " at-cap 应通过：" + SkillGovernanceRules.ComposeRejectMessage(atCap));

            setRadius(def, Num(cap + 1f));
            SkillGovernanceVerdict over = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(over.Accepted, label + " over-cap 应被拒");
            Assert.Equal(SkillGovernanceRejectCode.Radius, over.Code);
            Assert.Equal(expectedReason, over.ReasonZh);
            Assert.Contains(Num(cap), over.LimitValue);
            Assert.Contains("建议不超过", over.Suggestion);
        }

        [Fact]
        public void EmpowerAttackPayload_Radius_Governed()
        {
            var def = BaseDef("CUST_SITE_EMPOWER");
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = SummonPayload("1", "4") };
            AssertRadiusGoverned("赋能载荷 radius", def,
                delegate (SkillDefV3 d, string v) { d.Empower.AttackPayload.Params["radius"] = v; },
                "赋能载荷半径超治理上限");
        }

        [Fact]
        public void ToggleOffPayload_Radius_Governed_WithPathInReason()
        {
            var def = BaseDef("CUST_SITE_TOGGLEOFF");
            def.Toggle = new SkillDefToggleV3();
            def.Toggle.OffPayloads.Add(SummonPayload("1", "4"));
            AssertRadiusGoverned("关闭载荷 radius", def,
                delegate (SkillDefV3 d, string v) { d.Toggle.OffPayloads[0].Params["radius"] = v; },
                "关闭载荷「toggle.off_payloads[0]」半径超治理上限");
        }

        [Fact]
        public void TrueBodyVariantPayload_Radius_Governed_WithPathInReason()
        {
            var def = BaseDef("CUST_SITE_TBVPAYLOAD");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.Payloads.Add(SummonPayload("1", "4"));
            AssertRadiusGoverned("真身载荷 radius", def,
                delegate (SkillDefV3 d, string v) { d.TrueBodyVariant.Payloads[0].Params["radius"] = v; },
                "真身载荷「true_body_variant.payloads[0]」半径超治理上限");
        }

        [Fact]
        public void TrueBodyVariantTargetDict_Radius_Governed()
        {
            var def = BaseDef("CUST_SITE_TBVTARGET");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.TargetParams["range"] = "12";
            AssertRadiusGoverned("真身 target_params radius", def,
                delegate (SkillDefV3 d, string v) { d.TrueBodyVariant.TargetParams["radius"] = v; },
                "真身选目标参数半径超治理上限");
        }

        [Fact]
        public void TrueBodyVariantDeliveryDict_Radius_Governed()
        {
            var def = BaseDef("CUST_SITE_TBVDELIVERY");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["range"] = "12";
            AssertRadiusGoverned("真身 delivery_params radius", def,
                delegate (SkillDefV3 d, string v) { d.TrueBodyVariant.DeliveryParams["radius"] = v; },
                "真身投送参数半径超治理上限");
        }

        /// <summary>
        /// 主载荷半径判定**逐字不变**（红线 4）：同值仍报 Radius + 原理由 + 原实测/上限文本，
        /// 且**不带**任何容器前缀（历史文案 = 「效果块半径超治理上限」）。
        /// </summary>
        [Fact]
        public void MainPayload_Radius_JudgementUnchanged()
        {
            var def = BaseDef("CUST_SITE_MAIN");
            def.Payloads[0].Params["radius"] = Num(Limits().MaxRadiusMeters + 1f);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
            Assert.Equal("效果块半径超治理上限", v.ReasonZh);
            Assert.Equal("31", v.ActualValue);
            Assert.Equal("30 米", v.LimitValue);
            Assert.Equal("建议不超过 30 米", v.Suggestion);
            Assert.Equal("效果块半径超治理上限：实测 31，上限 30 米（建议不超过 30 米）",
                SkillGovernanceRules.ComposeRejectMessage(v));
        }

        [Fact]
        public void EmpowerAttackPayload_SummonCount_Governed()
        {
            var def = BaseDef("CUST_SITE_EMPOWER_COUNT");
            int cap = Limits().MaxSummonsPerSkillCast;
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = SummonPayload(Num(cap), "2") };

            Assert.True(SkillGovernanceRules.Evaluate(def, 0, Limits()).Accepted);

            def.Empower.AttackPayload.Params["count"] = Num(cap + 1);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.SummonCount, v.Code);
            Assert.Equal("赋能载荷召唤数量超治理上限", v.ReasonZh);
        }

        [Fact]
        public void ToggleOffPayload_SummonCount_Governed_EvenWhenToggleDisabled()
        {
            // ⑤ + ① 合并例：toggle 关闭（Enabled=false）也照判——这是「无条件扫」政策在 count 维的钉死。
            var def = BaseDef("CUST_SITE_TOGGLEOFF_COUNT");
            int cap = Limits().MaxSummonsPerSkillCast;
            def.Toggle = DisabledToggle();
            def.Toggle.OffPayloads.Add(SummonPayload(Num(cap), "2"));
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, Limits()).Accepted);

            def.Toggle.OffPayloads[0].Params["count"] = Num(cap + 1);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.SummonCount, v.Code);
            Assert.Equal("关闭载荷「toggle.off_payloads[0]」召唤数量超治理上限", v.ReasonZh);
        }

        [Fact]
        public void TrueBodyVariantDeliveryDict_ProjectileCount_Governed()
        {
            var def = BaseDef("CUST_SITE_TBV_COUNT");
            int cap = Limits().MaxProjectilesPerCast;
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["count"] = Num(cap);
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, Limits()).Accepted);

            def.TrueBodyVariant.DeliveryParams["count"] = Num(cap + 1);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.ProjectileCount, v.Code);
            Assert.Equal("真身投送参数投射物数量超治理上限", v.ReasonZh);
        }

        [Fact]
        public void TrueBodyVariantDeliveryDict_TeleportDistance_Governed_UnderTeleportGate()
        {
            var def = BaseDef("CUST_SITE_TBV_DISTANCE");
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "12";   // dash 必填位移距离（lint 红）：真身字典那侧的 distance 才是被测靶
            var teleport = new SkillDefPayloadV3 { Kind = SkillPayloadKind.TeleportTargets };
            teleport.Params[SkillDisplacementRules.DestinationModeKey] = "to_caster";
            def.Payloads.Add(teleport);
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };

            float cap = Limits().FriendlyTeleportMaxMeters;
            def.TrueBodyVariant.DeliveryParams["distance"] = Num(cap);
            SkillGovernanceVerdict atCap = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(atCap.Accepted, SkillGovernanceRules.ComposeRejectMessage(atCap));

            def.TrueBodyVariant.DeliveryParams["distance"] = Num(cap + 1f);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.TeleportDistance, v.Code);
            Assert.Equal("真身投送参数传送距离超治理上限", v.ReasonZh);
        }

        /// <summary>
        /// distance 的「有传送块」门对真身字典同样生效：整条定义没有任何传送块时，
        /// 真身 delivery_params.distance 只是位移距离，不许被判成传送超限（否则误拒冲刺技）。
        /// </summary>
        [Fact]
        public void TrueBodyVariantDeliveryDict_DistanceWithoutTeleportBlock_NotGoverned()
        {
            var def = BaseDef("CUST_SITE_TBV_DASH");
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "12";
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["distance"] = Num(Limits().FriendlyTeleportMaxMeters + 100f);
            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(v.Accepted, SkillGovernanceRules.ComposeRejectMessage(v));
        }

        // ============================================================================================
        // ② 枚举器完备性反射锁（防未来新容器漏扫）
        // ============================================================================================

        private static SkillDefPayloadV3 SentinelPayload()
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            return p;
        }

        /// <summary>null 定义 / 空容器 ⇒ 空序列（不抛、不 yield 空位）。</summary>
        [Fact]
        public void Enumerator_SkipsNullContainersAndEmptyLists()
        {
            Assert.Empty(SkillGovernanceRules.EnumerateAllPayloads(null));

            var empty = new SkillDefV3 { SkillId = "CUST_SITE_EMPTY" };
            Assert.Empty(SkillGovernanceRules.EnumerateAllPayloads(empty));

            var withNullEntry = new SkillDefV3 { SkillId = "CUST_SITE_NULLENTRY" };
            withNullEntry.Payloads.Add(null);
            Assert.Empty(SkillGovernanceRules.EnumerateAllPayloads(withNullEntry));
        }

        // ============================================================================================
        // ③ ClampInPlace 扩扫（embedded 钳制 + 计数 + label 带路径）
        // ============================================================================================

        /// <summary>主载荷既有 label 字符串不变（既有测试断言 payload.radius / target.radius 等）。</summary>
        [Fact]
        public void ClampInPlace_MainPayloadLabelsUnchanged()
        {
            SkillGovernanceLimitValues limits = Limits();
            string over = Num(limits.MaxRadiusMeters + 1f);
            var def = BaseDef("CUST_SITE_CLAMP_MAIN");
            def.Payloads[0].Params["radius"] = over;
            def.TargetParams["radius"] = over;

            var details = new List<string>();
            int changed = SkillGovernanceRules.ClampInPlace(new[] { def }, limits, (d, detail) => details.Add(detail));

            Assert.Equal(2, changed);
            Assert.Contains("target.radius " + over + " → " + Num(limits.MaxRadiusMeters), details);
            Assert.Contains("payload.radius " + over + " → " + Num(limits.MaxRadiusMeters), details);
        }

        /// <summary>
        /// 钳制不改非治理位：开关关闭的 toggle 的 apply_buff 参数、真身变体的 VFX 等一律不碰
        /// （本批只扩「治理键」，不扩值域——值域面记债另单）。
        /// </summary>
        [Fact]
        public void ClampInPlace_LeavesNonGovernanceEmbeddedParamsAlone()
        {
            SkillGovernanceLimitValues limits = Limits();
            var def = BaseDef("CUST_SITE_CLAMP_NOOP");
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = SummonPayload("1", "4") };
            def.Empower.AttackPayload.Params["duration"] = "9999";
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true, VfxPreset = "spirit" };

            int changed = SkillGovernanceRules.ClampInPlace(new[] { def }, limits, null);
            Assert.Equal(0, changed);
            Assert.Equal("9999", def.Empower.AttackPayload.Params["duration"]);
            Assert.Equal("spirit", def.TrueBodyVariant.VfxPreset);
        }

        // ============================================================================================
        // ④ 三面同源行为锁（写门拒 ⇔ lint 黄 ⇔ 实时红字）
        // ============================================================================================

        [Fact]
        public void ThreeFaces_AgreeOnEmbeddedRadius()
        {
            SkillGovernanceLimitValues limits = Limits();
            string over = Num(limits.MaxRadiusMeters + 1f);

            var def = BaseDef("CUST_SITE_THREEFACES");
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = SummonPayload("1", over) };

            // 面 1：写门（CheckLimits）
            SkillGovernanceVerdict gate = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(gate.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, gate.Code);

            // 面 2：lint 黄（CheckRadiusHigh 走同一枚举器）
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits));
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YRadiusHigh && i.Severity == SkillDefLintSeverity.Yellow);

            // 面 3：面板实时红字（同一张 limits 表）
            float limit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldRadius, limits.MaxRadiusMeters + 1f, limits,
                out limit, out message));
            Assert.Contains("保存将被拒绝", message);

            // 三面一起消失：降到上限以内
            def.Empower.AttackPayload.Params["radius"] = Num(limits.MaxRadiusMeters);
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, limits).Accepted);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits)).Issues,
                i => i.Code == SkillDefV3Lint.YRadiusHigh);
            Assert.False(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.FieldRadius, limits.MaxRadiusMeters, limits,
                out limit, out message));
        }

        /// <summary>
        /// 首中单黄：主载荷与 embedded 同时超限时，lint 只出一条（不是两条），且写门取主载荷那条
        /// （枚举序 Main 先 ⇒ 与历史首中顺序一致；改序会打红本用例）。
        /// </summary>
        [Fact]
        public void ThreeFaces_FirstHitOrderPrefersMainPayload()
        {
            SkillGovernanceLimitValues limits = Limits();
            string over = Num(limits.MaxRadiusMeters + 1f);
            var def = BaseDef("CUST_SITE_FIRSTHIT");
            def.Payloads[0].Params["radius"] = over;
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = SummonPayload("1", over) };

            SkillGovernanceVerdict gate = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(gate.Accepted);
            Assert.Equal("效果块半径超治理上限", gate.ReasonZh);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits));
            Assert.Equal(1, report.Issues.Count(i => i.Code == SkillDefV3Lint.YRadiusHigh));
        }

        // ============================================================================================
        // ⑤ 无条件扫政策钉死例（防后人偷加「活配置」门）
        // ============================================================================================

        // ============================================================================================
        // ⑥ 段覆盖 count 仅召唤块判的例外例（与 MergePayloads 消费表同源）
        // ============================================================================================

        // ============================================================================================
        // A8 防漂移单源锁：三面函数体都必须调用枚举器（剔注释后 grep）
        // ============================================================================================

        [Fact]
        public void SourceLock_ThreeFacesCallEnumerator()
        {
            string governance = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillGovernanceRules.cs"));
            Assert.Contains("EnumerateAllPayloads",
                SourceLockKit.ExtractMethodBodyCode(governance, "private static bool CheckLimits("), StringComparison.Ordinal);
            Assert.Contains("EnumerateAllPayloads",
                SourceLockKit.ExtractMethodBodyCode(governance, "private static int ClampOneInPlace("), StringComparison.Ordinal);
            Assert.Contains("EnumerateAllPayloads",
                SourceLockKit.ExtractMethodBodyCode(governance, "public static bool HasTeleportBlock("), StringComparison.Ordinal);

            string lint = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("EnumerateAllPayloads",
                SourceLockKit.ExtractMethodBodyCode(lint, "private static void CheckRadiusHigh("), StringComparison.Ordinal);

            // 面板规则面的「有传送块」门也必须委托写门同名函数（禁第二份判定）
            string limitRules = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeLimitRules.cs"));
            string teleportGate = SourceLockKit.ExtractMethodBodyCode(limitRules, "public static bool HasTeleportTargetsPayload(SkillDefV3 def)");
            Assert.Contains("SkillGovernanceRules.HasTeleportBlock", teleportGate, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑦ 面板槽映射（面板行的「该不该挂红字」单源）
        // ============================================================================================

        /// <summary>真身两档字典行用的是与主字典同一套映射（面板不另写枚举）。</summary>
        [Theory]
        [InlineData("radius", SkillForgeLimitRules.FieldRadius)]
        [InlineData("splash_radius", SkillForgeLimitRules.FieldRadius)]
        [InlineData("count", SkillForgeLimitRules.FieldProjectileCount)]
        [InlineData("distance", SkillForgeLimitRules.FieldFriendlyTeleport)]
        [InlineData("duration", null)]
        public void VariantDeliveryRowsUseSameFieldMappingAsMainDelivery(string key, string expected)
        {
            Assert.Equal(expected, SkillForgeLimitRules.DeliveryParamField(key));
        }

        [Theory]
        [InlineData("radius", SkillForgeLimitRules.FieldRadius)]
        [InlineData("max_targets", null)]
        [InlineData("count", null)]
        [InlineData("distance", null)]
        public void VariantTargetRowsUseSameFieldMappingAsMainTarget(string key, string expected)
        {
            Assert.Equal(expected, SkillForgeLimitRules.TargetParamField(key));
        }

        // ============================================================================================
        // ⑧ 真身变体投送字典 splash_radius（2026-12-08 补判：写门 / lint / 钳制 三面同源）
        //
        // 背景（主模型实测）：工坊给 `true_body_variant.delivery_params` 的 splash_radius 行挂了
        // 「超过治理上限 30 米，保存将被拒绝」（该行复用 DeliveryParamField ⇒ splash_radius → FieldRadius），
        // 但写门 CheckLimits 的 radius 趟只判 `radius` 键、主字典的 splash_radius 是枚举器**外**单独判的
        // ⇒ 真身字典那侧的 splash_radius 三面（写门 / lint / 钳制）都不判。实测 `tbv_delivery_splash_999`
        // → Accepted=true / clamp=0（红字说谎）。本组用例把三面锁到同一张 MaxRadiusMeters 表上。
        // ============================================================================================

        [Fact]
        public void TrueBodyVariantDeliveryDict_SplashRadius_GovernedOnThreeFaces()
        {
            SkillGovernanceLimitValues limits = Limits();
            float cap = limits.MaxRadiusMeters;

            var def = BaseDef("CUST_SITE_TBV_SPLASH");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(cap);

            // at-cap（= 上限本身）必须收：边界不误伤
            SkillGovernanceVerdict atCap = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.True(atCap.Accepted, "真身溅射半径 at-cap 应通过：" + SkillGovernanceRules.ComposeRejectMessage(atCap));

            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(cap + 1f);

            // 面 1：写门（码复用 Radius，锚点文案沿用主字典那句）
            SkillGovernanceVerdict over = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(over.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, over.Code);
            Assert.Equal("真身投送参数溅射半径超治理上限", over.ReasonZh);
            Assert.Equal(Num(cap + 1f), over.ActualValue);
            Assert.Equal(Num(cap) + " 米", over.LimitValue);
            Assert.Equal("建议不超过 " + Num(cap) + " 米", over.Suggestion);
            // 拒收分支也要带钳制预览（P2-2）：真身溅射半径这一处同样出 preview
            Assert.Contains(over.ClampPreviews,
                p => p.Contains("true_body_variant.delivery_params.splash_radius"));

            // 面 2：lint 黄（同源、首中单黄、文案沿用 AddRadiusHigh 的「保存将被拒绝」）
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits));
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YRadiusHigh
                && i.Field == "splash_radius"
                && i.Severity == SkillDefLintSeverity.Yellow
                && i.Message.Contains("保存将被拒绝"));

            // 面 3：面板实时红字（该行槽映射 = DeliveryParamField，与写门同一张 limits 表）
            float limit;
            string message;
            Assert.True(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.DeliveryParamField("splash_radius"),
                cap + 1f, limits, out limit, out message));
            Assert.Equal(cap, limit);
            Assert.Contains("保存将被拒绝", message);

            // 三面一起消失：降回上限以内
            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(cap);
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, limits).Accepted);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits)).Issues,
                i => i.Code == SkillDefV3Lint.YRadiusHigh);
            Assert.False(SkillForgeLimitRules.TryCheck(SkillForgeLimitRules.DeliveryParamField("splash_radius"),
                cap, limits, out limit, out message));
        }

        [Fact]
        public void TrueBodyVariantDeliveryDict_SplashRadius_ClampedWithDeterministicLabel()
        {
            SkillGovernanceLimitValues limits = Limits();
            float cap = limits.MaxRadiusMeters;

            var def = BaseDef("CUST_SITE_TBV_SPLASH_CLAMP");
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(cap + 5f);

            var details = new List<string>();
            int changed = SkillGovernanceRules.ClampInPlace(new[] { def }, limits, (d, detail) => details.Add(detail));
            Assert.Equal(1, changed);
            Assert.Equal(Num(cap), def.TrueBodyVariant.DeliveryParams["splash_radius"]);
            Assert.Single(details);
            Assert.Contains("true_body_variant.delivery_params.splash_radius", details[0]);
            Assert.Contains("→ " + Num(cap), details[0]);

            // 已在上限内 ⇒ 不再动（钳制不无差别改写）
            Assert.Equal(0, SkillGovernanceRules.ClampInPlace(new[] { def }, limits, null));

            // 真身变体不存在时零成本（null 字典不抛）
            var bare = BaseDef("CUST_SITE_TBV_SPLASH_NONE");
            Assert.Equal(0, SkillGovernanceRules.ClampInPlace(new[] { bare }, limits, null));
        }

        /// <summary>
        /// 红线 5 回归锁：主字典 <c>delivery_params.splash_radius</c> 的判定（码 / 文案 / 实测 / 上限 / 建议 /
        /// 拼装整句 / 钳制 label）必须**逐字不变**——即使真身字典那一侧同时写了更大的值，也不许抢首中序。
        /// </summary>
        [Fact]
        public void MainDeliverySplashRadius_JudgementUnchanged_WhenVariantSplashAlsoOver()
        {
            SkillGovernanceLimitValues limits = Limits();
            float cap = limits.MaxRadiusMeters;

            SkillDefV3 def = ProjectileDef("CUST_SITE_MAIN_SPLASH");
            def.DeliveryParams["splash_radius"] = Num(cap + 1f);
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(cap + 9f);

            SkillGovernanceVerdict v = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
            Assert.Equal("溅射半径超治理上限", v.ReasonZh);
            Assert.Equal(Num(cap + 1f), v.ActualValue);
            Assert.Equal(Num(cap) + " 米", v.LimitValue);
            Assert.Equal("建议不超过 " + Num(cap) + " 米", v.Suggestion);
            Assert.Equal("溅射半径超治理上限：实测 31，上限 30 米（建议不超过 30 米）",
                SkillGovernanceRules.ComposeRejectMessage(v));

            // 主字典 label 不变（历史字符串 "delivery.splash_radius"），真身那处排在其后
            var details = new List<string>();
            int changed = SkillGovernanceRules.ClampInPlace(new[] { def }, limits, (d, detail) => details.Add(detail));
            Assert.Equal(2, changed);
            Assert.Equal("delivery.splash_radius 31 → 30", details[0]);
            Assert.Equal("true_body_variant.delivery_params.splash_radius 39 → 30", details[1]);
            Assert.Equal("30", def.DeliveryParams["splash_radius"]);
            Assert.Equal("30", def.TrueBodyVariant.DeliveryParams["splash_radius"]);
        }

        /// <summary>
        /// 判定序回归锁：真身溅射半径**不得抢在主载荷半径之前**首中（写门取主载荷那句、lint 仍只出一条 radius 黄）。
        /// 把新补的判定插到枚举器 radius 趟之前就会打红本用例。
        /// </summary>
        [Fact]
        public void VariantSplash_DoesNotPreemptMainPayloadRadius()
        {
            SkillGovernanceLimitValues limits = Limits();
            string over = Num(limits.MaxRadiusMeters + 1f);

            var def = BaseDef("CUST_SITE_TBV_SPLASH_ORDER");
            def.Payloads[0].Params["radius"] = over;
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
            def.TrueBodyVariant.DeliveryParams["splash_radius"] = Num(limits.MaxRadiusMeters + 9f);

            SkillGovernanceVerdict gate = SkillGovernanceRules.Evaluate(def, 0, limits);
            Assert.False(gate.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, gate.Code);
            Assert.Equal("效果块半径超治理上限", gate.ReasonZh);

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(limits));
            Assert.Equal(1, report.Issues.Count(i => i.Code == SkillDefV3Lint.YRadiusHigh));
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YRadiusHigh && i.Field == "radius");
        }

        // ---- 小工具 ----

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
    }
}
