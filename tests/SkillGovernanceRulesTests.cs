using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14a 治理闸纯函数（SkillGovernanceRules / SkillGovernanceLimitValues / 速率与 VFX 节流）。
    // 覆盖提案 §12 xUnit 锁定点：钳制逐参数边界 / 白名单 / 同表源码锁 / 组合顺序 / G28 正向锁 / 基线零红。
    // ============================================================================================
    public sealed class SkillGovernanceRulesTests
    {
        private static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceLimitValues.Defaults.Clone();
        }

        private static SkillDefV3 BaseDef()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_GOV_TEST",
                WuhunId = "W01",
                Name = "治理测试技",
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
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        private static void AddDamagePayload(SkillDefV3 def, string scale)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            def.Payloads.Add(p);
        }

        private static SkillDefV3 DefWithSummon(string count)
        {
            var def = BaseDef();
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            p.Params["count"] = count;
            // 待办#19（片 3a）：summon 块必须写 unit，否则 lint 红先于治理闸拒收（本类测的是 count 写门，不测 summon 合法性）。
            p.Params[SkillEntityParamKeys.Unit] = SkillSummonUnitCatalog.WritableOf(SkillSummonUnitCatalog.PrefabBlob);
            def.Payloads.Add(p);
            return def;
        }

        private static SkillDefV3 DefWithTeleport(string distance)
        {
            var def = BaseDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = distance;
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.TeleportTargets };
            p.Params[SkillDisplacementRules.DestinationModeKey] = "to_caster";
            def.Payloads.Add(p);
            return def;
        }

        // ============================================================================================
        // 钳制值域：dmg_scale 边界
        // ============================================================================================

        // [规格同步 · 2026-12-23 积分硬上限] 本组测的是 **Limits 门**（dmg_scale 帽），与积分硬上限无关：
        // 夹具把 CD 拉高（+20 产分）保剩余积分 ≥ 0，防 budget_over 红码在 ② 抢先拒收（那就测不到 ③ Limits 了）。
        private static SkillDefV3 LimitsProbeDef()
        {
            var def = BaseDef();
            def.Cd = 300f;
            return def;
        }

        [Fact]
        public void DmgScale_AtCap_Accepted()
        {
            var def = LimitsProbeDef();
            def.DmgScale = 10f;
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(v.Accepted, v.ReasonZh);
        }

        [Fact]
        public void DmgScale_OverCap_Rejected_WithCapInMessage()
        {
            var def = LimitsProbeDef();
            def.DmgScale = 10.01f;
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.DmgScale, v.Code);
            Assert.Contains("上限 10", SkillGovernanceRules.ComposeRejectMessage(v));
        }

        [Fact]
        public void DmgScale_Extreme_Rejected_WithActualValue()
        {
            var def = LimitsProbeDef();
            def.Payloads.Clear(); // 积分硬上限：去掉伤害块让剩余积分不随 DmgScale 转负（本用例只测 Limits 门的 dmg_scale 帽）
            def.DmgScale = 999f;
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.DmgScale, v.Code);
            Assert.Contains("999", v.ActualValue);
        }

        // ============================================================================================
        // radius 四处同表（防「只改一处」变异存活）：每处各一条边界用例
        // ============================================================================================

        [Fact]
        public void TargetRadius_OverCap_Rejected()
        {
            var def = BaseDef();
            def.TargetParams["radius"] = "30";
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, Limits()).Accepted);
            def.TargetParams["radius"] = "30.01";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
        }

        [Fact]
        public void DeliveryRadius_OverCap_Rejected()
        {
            var def = BaseDef();
            // 同上：instant 不收参数 ⇒ 用 projectile + speed，让「半径超帽」成为唯一定罪点
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["radius"] = "31";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
        }

        [Fact]
        public void SplashRadius_OverCap_Rejected()
        {
            var def = BaseDef();
            // splash_radius 是 projectile 的形态专属键（s_deliveryExclusiveOwners）⇒ 形态本来就该是 projectile
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["splash_radius"] = "45";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
        }

        [Fact]
        public void PayloadRadius_OverCap_Rejected()
        {
            var def = BaseDef();
            def.Payloads[0].Params["radius"] = "99";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Radius, v.Code);
        }

        // ============================================================================================
        // 目标数：缺省 0 = 不限不碰（基线口径）；24 过 / 25 拒
        // ============================================================================================

        [Fact]
        public void MaxTargets_Unset_Accepted()
        {
            var def = BaseDef();
            def.TargetParams["max_targets"] = "0";
            Assert.True(SkillGovernanceRules.Evaluate(def, 0, Limits()).Accepted);
        }

        // ============================================================================================
        // 召唤单技 count（2026-12-09 拆闸：工坊写门 5）：5 过 / 6 拒
        // ============================================================================================

        [Fact]
        public void SummonCount_AtCap_Accepted_OverCap_Rejected()
        {
            int cap = SkillGovernanceLimitValues.Defaults.MaxSummonsPerSkillCast;
            Assert.True(SkillGovernanceRules.Evaluate(DefWithSummon(Num(cap)), 0, Limits()).Accepted);
            var v = SkillGovernanceRules.Evaluate(DefWithSummon(Num(cap + 1)), 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.SummonCount, v.Code);
        }

        [Fact]
        public void SummonCountCap_IsFive_AndStaysWithinSharedRosterDomain()
        {
            // 拍板值点锁：工坊写门 5（与运行期同屏上限域 3~5 对齐；Boss 侧不读本值）。
            Assert.Equal(5, SkillGovernanceLimitValues.Defaults.MaxSummonsPerSkillCast);
            Assert.Equal(BossMechanicRules.MaxSummonCap, SkillGovernanceLimitValues.Defaults.MaxSummonsPerSkillCast);
        }

        // ============================================================================================
        // 投射物数量：12 过 / 13 拒；与 OrbitVolleyRules.MaxVolleyCount 同一常量（源码锁）
        // ============================================================================================

        [Fact]
        public void ProjectileCount_AtCap_Accepted_OverCap_Rejected()
        {
            var def = LimitsProbeDef();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["pattern"] = "spread";
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["count"] = "12";
            var ok = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(ok.Accepted, ok.ReasonZh);
            def.DeliveryParams["count"] = "13";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.ProjectileCount, v.Code);
        }

        [Fact]
        public void ProjectileCap_IsSameConstantAsOrbitVolley()
        {
            // 源码锁：治理投射物上限必须复用 OrbitVolleyRules.MaxVolleyCount（禁造第二个数）
            Assert.Equal(OrbitVolleyRules.MaxVolleyCount, SkillGovernanceLimitValues.Defaults.MaxProjectilesPerCast);
        }

        // ============================================================================================
        // 结构门（复用 13a DefaultGate 同源）：空 id / 超长 id / 总数上限
        // ============================================================================================

        [Fact]
        public void EmptyId_Rejected()
        {
            var def = BaseDef();
            def.SkillId = "";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.EmptyId, v.Code);
        }

        [Fact]
        public void TooMany_Rejected_WhenCountAtCap()
        {
            var v = SkillGovernanceRules.Evaluate(BaseDef(), SkillRegistryLimits.MaxDefinitions, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.TooMany, v.Code);
        }

        [Fact]
        public void Oversize_Rejected_BeforeLimits()
        {
            // 组合顺序锁：定义既超 16KB 又有越界 dmg_scale——结构门必须先于 limits，报 TooLarge 而非 DmgScale
            var def = BaseDef();
            def.Name = new string('长', 9000);
            def.DmgScale = 999f;
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.TooLarge, v.Code);
        }

        // ============================================================================================
        // prefab 白名单：arrow_flint 过 / 乱写拒；与 SkillVanillaProjectileCatalog.IsWhitelisted 同源
        // ============================================================================================

        [Fact]
        public void WhitelistedPrefab_Accepted()
        {
            var def = BaseDef();
            // instant 在语法层不收任何投送参数（lint 红 `delivery_params_rejected_by_shape`）⇒
            // 换 projectile（本用例的 prefab 本来就是弹道造型键），并补该形态的必需键 speed。
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["prefab"] = "bow_projectile_flint";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(v.Accepted, v.ReasonZh);
        }

        [Fact]
        public void UnknownPrefab_Rejected_SameSourceAsCatalog()
        {
            var def = BaseDef();
            def.DeliveryParams["prefab"] = "not_a_real_prefab";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            // 组合顺序：lint 先于 limits。04 单 lint 已把未知造型判红（内部走同一条
            // SkillParamRules.TryParseSymbolicDeliveryValue 白名单路径），所以现状契约是 LintRed；
            // Whitelist 码保留为 lint 下游的纵深防御（lint 若调整覆盖，白名单二道门仍拦得住）。
            Assert.True(v.Code == SkillGovernanceRejectCode.LintRed || v.Code == SkillGovernanceRejectCode.Whitelist);
            // 同源锁：治理闸拒掉的名字，策展表也必然不在白名单（两处同一条判定路径）
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted("not_a_real_prefab"));
        }

        [Fact]
        public void UnknownWeaponPrefab_Rejected()
        {
            var def = BaseDef();
            def.DeliveryParams["weapon_prefab"] = "no_such_weapon";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.True(v.Code == SkillGovernanceRejectCode.LintRed || v.Code == SkillGovernanceRejectCode.Whitelist);
        }

        // ============================================================================================
        // 传送距离：含 teleport_targets 块时 > 友军上限 40m 拒；不含块时 distance 不管
        // ============================================================================================

        [Fact]
        public void TeleportDistance_AtFriendlyCap_Accepted_OverCap_Rejected()
        {
            Assert.True(SkillGovernanceRules.Evaluate(DefWithTeleport("40"), 0, Limits()).Accepted);
            var v = SkillGovernanceRules.Evaluate(DefWithTeleport("41"), 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.TeleportDistance, v.Code);
        }

        [Fact]
        public void DashDistance_WithoutTeleportBlock_NotGoverned()
        {
            // 无 teleport_targets 块：distance 是自身位移，不走传送钳制（08 已有 1..40m 收口）
            var def = BaseDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["distance"] = "41";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(v.Accepted, v.ReasonZh);
        }

        // ============================================================================================
        // 同表锁：Evaluate 与 ClampInPlace 用同一张 limits 表（拒到哪钳到哪，数值一致）
        // ============================================================================================

        [Fact]
        public void ClampInPlace_UsesSameTableAsEvaluate()
        {
            var def = BaseDef();
            def.DmgScale = 999f;
            var reject = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(reject.Accepted);

            var clamped = new List<string>();
            var clone = BaseDef();
            clone.DmgScale = 999f;
            int changed = SkillGovernanceRules.ClampInPlace(new[] { clone }, Limits(), (d, detail) => clamped.Add(detail));
            Assert.Equal(1, changed);
            Assert.Equal(10f, clone.DmgScale);                     // 钳到与 Evaluate.LimitValue 同一上限
            Assert.Single(clamped);
            Assert.Contains("dmg_scale", clamped[0]);
        }

        [Fact]
        public void ClampInPlace_ClampsAllFourRadiusSites()
        {
            var def = BaseDef();
            def.TargetParams["radius"] = "31";
            def.DeliveryParams["radius"] = "32";
            def.DeliveryParams["splash_radius"] = "33";
            def.Payloads[0].Params["radius"] = "34";
            var changed = new List<string>();
            int n = SkillGovernanceRules.ClampInPlace(new[] { def }, Limits(), (d, detail) => changed.Add(detail));
            Assert.Equal(4, n);
            Assert.Equal("30", def.TargetParams["radius"]);
            Assert.Equal("30", def.DeliveryParams["radius"]);
            Assert.Equal("30", def.DeliveryParams["splash_radius"]);
            Assert.Equal("30", def.Payloads[0].Params["radius"]);
        }

        [Fact]
        public void ClampInPlace_LeavesBaselineZeroMaxTargetsAlone()
        {
            var def = BaseDef();
            def.TargetParams["max_targets"] = "0";
            Assert.Equal(0, SkillGovernanceRules.ClampInPlace(new[] { def }, Limits(), null));
            Assert.Equal("0", def.TargetParams["max_targets"]);
        }

        // ============================================================================================
        // 片 3a（Q8，2026-12-09）：削韧/击退倍率写门 + 同表钳制（容器全扫，只 Damage kind）
        // ============================================================================================

        [Fact]
        public void StaggerKnockback_AtCap_Accepted_OverCap_Rejected()
        {
            float staggerCap = SkillGovernanceLimitValues.Defaults.MaxStaggerMul;
            float knockCap = SkillGovernanceLimitValues.Defaults.MaxKnockbackMul;

            var ok = BaseDef();
            ok.Payloads[0].Params["stagger"] = Num(MathfFloor(staggerCap));
            ok.Payloads[0].Params["knockback"] = Num(MathfFloor(knockCap));
            var okVerdict = SkillGovernanceRules.Evaluate(ok, 0, Limits());
            Assert.True(okVerdict.Accepted, okVerdict.ReasonZh);

            var overStagger = BaseDef();
            overStagger.Payloads[0].Params["stagger"] = Num(MathfFloor(staggerCap) + 1);
            var sv = SkillGovernanceRules.Evaluate(overStagger, 0, Limits());
            Assert.False(sv.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Stagger, sv.Code);
            Assert.Contains("削韧", sv.ReasonZh);

            var overKnock = BaseDef();
            overKnock.Payloads[0].Params["knockback"] = Num(MathfFloor(knockCap) + 1);
            var kv = SkillGovernanceRules.Evaluate(overKnock, 0, Limits());
            Assert.False(kv.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Knockback, kv.Code);
            // 文案按米（wire 倍率 × 换算系数单源）
            Assert.Contains("米", kv.LimitValue);
            Assert.Contains("米", kv.ActualValue);
        }

        [Fact]
        public void StaggerKnockback_ContainerSitesGoverned_AndClamped()
        {
            var def = BaseDef();
            def.Empower = new SkillDefEmpowerV3 { AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage } };
            def.Empower.AttackPayload.Params["scale"] = "1";
            def.Empower.AttackPayload.Params["stagger"] = "99";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.Stagger, v.Code);

            var clampDef = BaseDef();
            clampDef.Payloads[0].Params["stagger"] = "99";
            clampDef.Payloads[0].Params["knockback"] = "99";
            var details = new List<string>();
            int changed = SkillGovernanceRules.ClampInPlace(new[] { clampDef }, Limits(), (d, detail) => details.Add(detail));
            Assert.Equal(2, changed);
            Assert.Equal("10", clampDef.Payloads[0].Params["stagger"]);
            Assert.Equal("10", clampDef.Payloads[0].Params["knockback"]);
            Assert.Contains(details, x => x.Contains("payload.stagger"));
            Assert.Contains(details, x => x.Contains("payload.knockback"));
        }

        /// <summary>向下取整成 wire 字串（上限是 10 这类整数，直接用 int 形态写进字典）。</summary>
        private static int MathfFloor(float v)
        {
            return (int)Math.Floor(v);
        }

        // ============================================================================================
        // 【规格同步 · 2026-12-23 积分硬上限】原 G28 正向锁「超预算定义可存（Accepted + BudgetOver=true）」
        // 作废：尘拍板剩余积分 < 0 拒收（投稿 / 写入 / 导入三处拦截；施放不拦）。
        // 判据单源 = lint 红码 budget_over ⇒ 治理闸 ② lint 步直接拒收（LintRed + 积分口径原因）。
        // ============================================================================================

        [Fact]
        public void OverBudgetDef_Rejected_ByLintRed_WithBudgetReason()
        {
            var def = BaseDef();
            def.DmgScale = 10f;
            AddDamagePayload(def, "10");
            AddDamagePayload(def, "10");
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.LintRed, v.Code);
            Assert.Contains("余额不足", v.ReasonZh);
            Assert.Contains("剩余积分", v.ReasonZh);
            Assert.Contains("须 ≥ 0 才能保存", v.ReasonZh);
            Assert.DoesNotContain("仅参考", v.ReasonZh);
            Assert.True(v.RedCount > 0);
            Assert.NotNull(v.Suggestion);
        }

        [Fact]
        public void UnderBudgetDef_NoBudgetFlag()
        {
            var def = BaseDef();
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.True(v.Accepted, v.ReasonZh);
            Assert.False(v.BudgetOver);
        }

        // ============================================================================================
        // P2-2：超限定义 Evaluate 返回非空 ClampPreviews（面板「被拒定义」也能展示服务器实际生效值）
        // ============================================================================================

        [Fact]
        public void OverLimitDef_HasClampPreviews()
        {
            var def = LimitsProbeDef();
            def.Payloads.Clear(); // 积分硬上限：去伤害块保剩余积分 ≥ 0（本用例测 Limits 拒收分支的钳制预览）
            def.DmgScale = 999f;
            def.TargetParams["radius"] = "45";
            var v = SkillGovernanceRules.Evaluate(def, 0, Limits());
            Assert.False(v.Accepted);
            Assert.Equal(SkillGovernanceRejectCode.DmgScale, v.Code);
            Assert.NotEmpty(v.ClampPreviews);
            Assert.Contains(v.ClampPreviews, p => p.Contains("dmg_scale"));
            Assert.Contains(v.ClampPreviews, p => p.Contains("target.radius"));
        }

        [Fact]
        public void AcceptedDef_WithNoOverrun_HasEmptyClampPreviews()
        {
            var v = SkillGovernanceRules.Evaluate(BaseDef(), 0, Limits());
            Assert.True(v.Accepted, v.ReasonZh);
            Assert.Empty(v.ClampPreviews);
        }

        // ============================================================================================
        // 基线不误伤（acceptance 硬要求）：真实 Data/active_skill_defs.csv 全量治理 lint 零红
        // ============================================================================================

        [Fact]
        public void BaselineCsv_AllRows_GovernanceAccepted()
        {
            string csv = File.ReadAllText(Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "active_skill_defs.csv", errors);
            Assert.True(rows.Count > 0, "基线表解析为空：" + string.Join("; ", errors));
            Assert.True(rows.Count >= 500, "基线行数异常：" + rows.Count);

            int rejected = 0;
            int budgetRejected = 0;
            var rejectedSummary = new StringBuilder();
            var limits = Limits();
            for (int i = 0; i < rows.Count; i++)
            {
                SkillDefV3 def;
                try
                {
                    def = SkillDefV3Migrator.FromActiveRowV2(rows[i]);
                }
                catch (Exception)
                {
                    continue; // 迁移失败的行由 04/13 既有测试覆盖，不在这里重复判
                }
                if (def == null) continue;
                var v = SkillGovernanceRules.Evaluate(def, 0, limits, requireCustomSkillIdShape: false);
                if (!v.Accepted)
                {
                    // [规格同步 · 2026-12-23 积分硬上限] 存量旧负分不做迁移/豁免（尘拍板，内测）：
                    // legacy CSV（v2 迁移件；随包运行库 v4 1082 条已零负分）有 55 行剩余积分 < 0，
                    // 治理闸 ② 以 lint 红 budget_over 拒收属预期 ⇒ 本用例改判「除 budget_over 外零误拒 + 行数钉死 55」。
                    if (v.Code == SkillGovernanceRejectCode.LintRed && v.ReasonZh.Contains("余额不足")) { budgetRejected++; continue; }
                    rejected++;
                    if (rejected <= 8) rejectedSummary.Append(def.SkillId).Append(": ").Append(v.ReasonZh).Append("; ");
                }
            }
            Assert.Equal(55, budgetRejected); // 存量账（legacy CSV 负分行数；2026-12-23 首次登记）
            Assert.True(rejected == 0, "基线 " + rejected + " 行被治理闸误拒（非积分红）：\n" + rejectedSummary);
        }

        // ============================================================================================
        // 速率滑窗（注入时钟，禁 Time.time）：3 次/10s 的第 4 次拒；窗口滑动后放行
        // ============================================================================================

        [Fact]
        public void RateLimit_FourthRequestInWindow_Rejected()
        {
            SkillRateLimitWindow w = null;
            Assert.True(SkillRateLimitRules.Admit(ref w, 0f, 3, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 1f, 3, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 2f, 3, 10f));
            Assert.False(SkillRateLimitRules.Admit(ref w, 3f, 3, 10f));
        }

        [Fact]
        public void RateLimit_WindowSlides_AdmittedAgain()
        {
            SkillRateLimitWindow w = null;
            Assert.True(SkillRateLimitRules.Admit(ref w, 0f, 3, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 1f, 3, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 2f, 3, 10f));
            Assert.False(SkillRateLimitRules.Admit(ref w, 3f, 3, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 10.5f, 3, 10f)); // 窗口过期重开
        }

        [Fact]
        public void RateLimit_ZeroLimit_AlwaysAdmitted()
        {
            SkillRateLimitWindow w = null;
            Assert.True(SkillRateLimitRules.Admit(ref w, 0f, 0, 10f));
            Assert.True(SkillRateLimitRules.Admit(ref w, 0.1f, 0, 10f));
        }

        [Fact]
        public void RateLimit_NaNClock_Admitted()
        {
            SkillRateLimitWindow w = null;
            Assert.True(SkillRateLimitRules.Admit(ref w, float.NaN, 3, 10f));
        }

        // ============================================================================================
        // VFX 节流（M7 先例同型）：首次放行 / 间隔内拒 / 节流关放行 / 时钟异常放行
        // ============================================================================================

        [Fact]
        public void VfxThrottle_FirstSpawn_Allowed()
        {
            Assert.True(SkillVfxThrottleRules.ShouldSpawn(-1f, 0.25f));
        }

        [Fact]
        public void VfxThrottle_WithinWindow_Rejected()
        {
            Assert.False(SkillVfxThrottleRules.ShouldSpawn(0.1f, 0.25f));
        }

        [Fact]
        public void VfxThrottle_AfterWindow_Allowed()
        {
            Assert.True(SkillVfxThrottleRules.ShouldSpawn(0.25f, 0.25f));
        }

        [Fact]
        public void VfxThrottle_Disabled_Allowed()
        {
            Assert.True(SkillVfxThrottleRules.ShouldSpawn(0.01f, 0f));
            Assert.True(SkillVfxThrottleRules.ShouldSpawn(0.01f, -1f));
        }

        [Fact]
        public void VfxThrottle_BadClock_Allowed()
        {
            Assert.True(SkillVfxThrottleRules.ShouldSpawn(float.NaN, 0.25f));
        }

        // ============================================================================================
        // P2-3：节流键 = skillId|prefabName（不同技能同 prefab 不互相压制）；无 ctx 回落 prefabName
        // ============================================================================================

        [Fact]
        public void VfxKey_DifferentSkillsSamePrefab_AreDifferentKeys()
        {
            string keyA = SkillVfxThrottleRules.Key("CUST_A", "vfx_HitSparks");
            string keyB = SkillVfxThrottleRules.Key("CUST_B", "vfx_HitSparks");
            Assert.NotEqual(keyA, keyB);
            Assert.Contains("CUST_A", keyA);
            Assert.Contains("vfx_HitSparks", keyA);
        }

        [Fact]
        public void VfxKey_NoSkillId_FallsBackToPrefabName()
        {
            Assert.Equal("vfx_HitSparks", SkillVfxThrottleRules.Key(null, "vfx_HitSparks"));
            Assert.Equal("vfx_HitSparks", SkillVfxThrottleRules.Key("", "vfx_HitSparks"));
        }

        [Fact]
        public void VfxKey_EmptyPrefab_FallsBackToPlaceholder()
        {
            Assert.Equal("CUST_A|?", SkillVfxThrottleRules.Key("CUST_A", null));
        }

        // ============================================================================================
        // 治理档 lint options 单源：黄线 = 治理上限、预算阈值 = 治理值
        // ============================================================================================

        [Fact]
        public void LintOptions_ReflectGovernanceLimits()
        {
            var limits = Limits();
            limits.MaxDmgScale = 7f;
            limits.BudgetThreshold = 42f;
            var opt = SkillGovernanceRules.LintOptions(limits);
            Assert.Equal(7f, opt.MaxDmgScale);
            Assert.Equal(30f, opt.MaxRadius);
            Assert.Equal(42f, opt.BudgetThreshold);
            Assert.NotNull(opt.BudgetEstimator);
            Assert.True(opt.RequireCustomSkillIdShape);
        }

        private static string Num(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
