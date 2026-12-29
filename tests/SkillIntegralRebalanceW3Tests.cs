using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 2026-12-22 第 3 批 · 积分计价再平衡（增益归一化 + 4 处「标了价却没收费」漏斗补齐）
    //
    // A1 apply_buff stat2/value2 按主属性同一套公式计费（块级字段不重复收）；
    // A2 位移块（dash_move）按 v3 delivery_params 真键逐项收费（distance / speed⇒instant / mode=form / destination_mode）；
    // A3 受击触发窗口（delivery_params.reactive_window="1"）按 window / charges 收费；
    // A4 cleanse 改读 `type`（all 封顶 3 / 其它 2）；
    // B  增益归一化：attack_speed 分母 20 / crit_chance 20 / res_all 16 / phys_res 16 / 固定值去 ×5。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillIntegralRebalanceW3Tests : IDisposable
    {
        public void Dispose()
        {
            SkillForgeIntegralRules.SlotCapResolver = null;
            SkillForgeIntegralRules.StatDenominatorResolver = null;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f, Delivery = SkillDelivery.Instant };
        }

        private static SkillDefPayloadV3 Buff(params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static float EffectCostWithBuff(params string[] kv)
        {
            var def = Def();
            def.Payloads.Add(Buff(kv));
            return SkillForgeIntegralRules.Estimate(def).EffectCost;
        }

        private static float DashCost(params string[] kv)
        {
            var def = Def();
            def.Delivery = SkillDelivery.DashMove;
            for (int i = 0; i + 1 < kv.Length; i += 2) def.DeliveryParams[kv[i]] = kv[i + 1];
            return SkillForgeIntegralRules.Estimate(def).GeometryCost;
        }

        private static float CleanseCost(params string[] kv)
        {
            var def = Def();
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Cleanse };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            def.Payloads.Add(p);
            return SkillForgeIntegralRules.Estimate(def).EffectCost;
        }

        // ============================================================================================
        // A1 · apply_buff stat2 / value2
        // ============================================================================================

        [Fact]
        public void A1_Stat2Percent_PricedSameFormula_DurationShared()
        {
            // damage_pct 20%×10s = 10（锚）；stat2 attack_speed_pct 20%×10s = 20×10/20 = 10 ⇒ 合计 20
            float both = EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10",
                "stat2", "attack_speed_pct", "value2", "20");
            Assert.Equal(20f, both, 3);
            float onlyMain = EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10");
            Assert.Equal(10f, onlyMain, 3);
            Assert.Equal(10f, both - onlyMain, 3);
        }

        [Fact]
        public void A1_Stat2Flat_UsesDenominatorWithoutOldFactor()
        {
            // damage_pct 20×10/20=10；stat2 armor_flat 15 ÷ 200 = 0.075（旧口径 ÷(200×5)=0.015）
            Assert.Equal(10.075f, EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10",
                "stat2", "armor_flat", "value2", "15"), 4);
        }

        [Fact]
        public void A1_Stat2Selector_IsFree()
        {
            // damage_convert_pct 35×8/40 = 7；stat2 damage_convert_type 是 Selector ⇒ 0 分
            float withSelector = EffectCostWithBuff("stat", "damage_convert_pct", "value", "35", "duration", "8",
                "stat2", "damage_convert_type", "value2", "2");
            Assert.Equal(7f, withSelector, 3);
        }

        [Fact]
        public void A1_Stat2MissingValue2_ChargesNothing_LikeRuntime()
        {
            // 审核 m1（对齐运行期 ExecuteApplyBuff）：
            //   主属性 value 缺键/写 0 ⇒ 运行期回落 10（parry → 1）= 真实强度 ⇒ 计价照样收；
            //   副属性运行期是 val2 = p.Value2（**不回退**），且面板选副属性时自动补的缺省值就是 "0" ⇒
            //   stat2 缺 value2 或 value2=0 运行期等于没给副属性 ⇒ 计价不得按回落 10 收（否则白收 5 分）。
            // 预期：只算主属性 damage_pct 20%×10s = 20×10/20 = 10，stat2 部分为 0。
            float cost = EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10",
                "stat2", "damage_pct");
            Assert.Equal(10f, cost, 3);
            float zeroValue2 = EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10",
                "stat2", "damage_pct", "value2", "0");
            Assert.Equal(10f, zeroValue2, 3);
            // 对照：主属性缺 value 仍按运行期回落 10 计费：damage_pct 10×10/20 = 5
            float mainMissing = EffectCostWithBuff("stat", "damage_pct", "duration", "10");
            Assert.Equal(5f, mainMissing, 3);
        }

        [Fact]
        public void A1_Stat2Negative_ChargedZero()
        {
            // 负值维持主属性原口径：SanitizeNonNegative → 0（不反向抵扣）
            float cost = EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10",
                "stat2", "damage_pct", "value2", "-50");
            Assert.Equal(10f, cost, 3);
        }

        [Fact]
        public void A1_Stat2Absent_NoSecondCharge()
        {
            Assert.Equal(10f, EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10"), 3);
            // stat2 空串等同缺键
            Assert.Equal(10f, EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10", "stat2", ""), 3);
        }

        [Fact]
        public void A1_BlockLevelFields_ChargedOnceNotPerStat()
        {
            // 块级：max_stacks 3 ⇒ (3−1)×3=6；attack_charges 4 ⇒ (4/2)×1=2；on_lethal_heal_pct 20 ⇒ 2
            // stat: damage_pct 20×10/20=10；stat2: attack_speed_pct 20×10/20=10
            string[] common =
            {
                "stat", "damage_pct", "value", "20", "duration", "10",
                "max_stacks", "3", SkillParamRules.AttackChargesKey, "4",
                DeathWardSaveRules.OnLethalHealPctKey, "20",
            };
            float baseCost = EffectCostWithBuff(common);
            Assert.Equal(10f + 6f + 2f + 2f, baseCost, 3);

            var withStat2 = new List<string>(common);
            withStat2.AddRange(new[] { "stat2", "attack_speed_pct", "value2", "20" });
            float doubled = EffectCostWithBuff(withStat2.ToArray());
            // 只多出 stat2 自身的 10 分；块级字段不因 stat2 再算一遍
            Assert.Equal(baseCost + 10f, doubled, 3);
        }

        // ============================================================================================
        // A2 · dash_move 位移块收费
        // ============================================================================================

        [Fact]
        public void A2_Dash_DistanceFree12ThenLinearPer4Meters()
        {
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20"), 3);
            Assert.Equal(0f, DashCost("distance", "6", "speed", "20"), 3);
            Assert.Equal(1f, DashCost("distance", "16", "speed", "20"), 3);
            Assert.Equal(2f, DashCost("distance", "20", "speed", "20"), 3);
            Assert.Equal(4.5f, DashCost("distance", "30", "speed", "20"), 3); // (30−12)/4 = 4.5（线性）
        }

        [Fact]
        public void A2_Dash_InstantDerivedFromSpeedPresence()
        {
            // v3 语义：speed>0 ⇒ step（免费）；缺 speed 或 ≤0 ⇒ instant（−2）
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20"), 3);
            Assert.Equal(2f, DashCost("distance", "12"), 3);
            Assert.Equal(2f, DashCost("distance", "12", "speed", "0"), 3);
            // 审核 m3：step/instant 判据单源 = ForgePanelLayerMap.DashModeWire(def)（非数字 speed 也走 instant）
            Assert.Equal(2f, DashCost("distance", "12", "speed", "abc"), 3);
        }

        // 审核 m3 源码锁：计价不得自写第二份 speed 判据，必须调 DashModeWire 单源
        [Fact]
        public void A2_Dash_StepInstantUsesDashModeWireSingleSource()
        {
            string rules = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeIntegralRules.cs")));
            Assert.Contains("ForgePanelLayerMap.DashModeWire(def)", rules);
            Assert.DoesNotContain("ParseNumber(Get(map, \"speed\")) > 0f", rules);
        }

        // 审核 m2 源码锁：apply_debuff:stat=dot 的费率必须走独立常量 DebuffDotCostPerTotalMultiplier，
        // 不再直接乘伤害当量单价 DamageCostPerEquivalent（避免将来调当量单价静默改掉「非伤害块不动」）
        [Fact]
        public void M2_DebuffDotCost_UsesIndependentConstant_NotDamagePoolUnitPrice()
        {
            string rules = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeIntegralRules.cs")));
            string body = SourceLockKit.ExtractMethodBody(rules, "private static float DebuffDotCost(");
            Assert.Contains("SkillIntegralRates.DebuffDotCostPerTotalMultiplier", body);
            Assert.DoesNotContain("DamageCostPerEquivalent", body);
            Assert.Equal(4f, SkillIntegralRates.DebuffDotCostPerTotalMultiplier, 4);
        }

        [Fact]
        public void A2_Dash_FormLivesInV3ModeKey()
        {
            Assert.Equal(1f, DashCost("distance", "12", "speed", "20", "mode", "charge"), 3);
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "mode", "shadow_dash"), 3);
            Assert.Equal(1f, DashCost("distance", "12", "speed", "20", "mode", "swap"), 3);
            Assert.Equal(1f, DashCost("distance", "12", "speed", "20", "mode", "ally_guard"), 3);
            // 旧特殊形态 / 无 form：不收费
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20", "mode", "sky_dive"), 3);
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20"), 3);
        }

        [Fact]
        public void A2_Dash_DestinationModeNearAndPlain()
        {
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_aim_point"), 3);
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_origin"), 3);
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_caster"), 3);
            // 2026-12-22 第 5 批：to_throw_mark / behind_target 也是近距传送落点，补收 2
            // （与近点三件同价；对比 none = 不传送 0）
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_throw_mark"), 3);
            Assert.Equal(2f, DashCost("distance", "12", "speed", "20", "destination_mode", "behind_target"), 3);
            Assert.Equal(20f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_marked_point_plain"), 3);
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20", "destination_mode", "none"), 3);
            // 数据层保留值 to_marked_point（陨石天降，不进工坊枚举）不在收费名单内（与第 3 批同）
            Assert.Equal(0f, DashCost("distance", "12", "speed", "20", "destination_mode", "to_marked_point"), 3);
        }

        [Fact]
        public void A2_Dash_CombinedDistanceInstantShadowDash()
        {
            // distance 6→0 + instant 2 + shadow_dash 2 = 4
            Assert.Equal(4f, DashCost("distance", "6", "mode", "shadow_dash"), 3);
            // 内置 SHARED_CASTLE 形态：distance 24 → 3 + instant 2 + swap 1 = 6
            Assert.Equal(6f, DashCost("distance", "24", "mode", "swap"), 3);
            // 内置 W04_A05a：distance 50 → 9.5 + instant 2 + to_throw_mark 2 = 13.5（2026-12-22 第 5 批补收）
            Assert.Equal(13.5f, DashCost("distance", "50", "destination_mode", "to_throw_mark"), 3);
            // 内置 W06_A01a：distance 30 → 4.5 + instant 2 + behind_target 2 = 8.5
            Assert.Equal(8.5f, DashCost("distance", "30", "destination_mode", "behind_target"), 3);
        }

        // ============================================================================================
        // A3 · 受击触发窗口按 delivery_params.reactive_window="1" 收费
        // ============================================================================================

        private static float TriggerCost(params string[] kv)
        {
            var def = Def();
            for (int i = 0; i + 1 < kv.Length; i += 2) def.DeliveryParams[kv[i]] = kv[i + 1];
            return SkillForgeIntegralRules.TriggerParamCost(def);
        }

        [Fact]
        public void A3_ReactiveWindow_ChargedByDeliveryParamsFlag()
        {
            // window 10 → 2 分；charges 3 → (3−1)×1 = 2 分 ⇒ 4（内置 W18_A01b 承载载体是 instant）
            Assert.Equal(4f, TriggerCost(SkillReactiveRules.ReactiveWindowParamKey, "1",
                "window", "10", "charges", "3"), 3);
            // 内置 W01_A06a / W19_A06a：window 5 charges 1 ⇒ 1
            Assert.Equal(1f, TriggerCost(SkillReactiveRules.ReactiveWindowParamKey, "1",
                "window", "5", "charges", "1"), 3);
            // window 6 → 1.2；charges 3 → +2 ⇒ 3.2
            Assert.Equal(3.2f, TriggerCost(SkillReactiveRules.ReactiveWindowParamKey, "1",
                "window", "6", "charges", "3"), 3);
        }

        [Fact]
        public void A3_ReactiveWindow_LegacyReactiveDeliveryStillCharged()
        {
            var def = Def();
            def.Delivery = SkillDelivery.ReactiveWindow;
            def.DeliveryParams["window"] = "5";
            def.DeliveryParams["charges"] = "1";
            Assert.Equal(1f, SkillForgeIntegralRules.TriggerParamCost(def), 3);
        }

        [Fact]
        public void A3_ReactiveWindow_FlagAbsentOrFalse_NotCharged()
        {
            Assert.Equal(0f, TriggerCost("window", "10", "charges", "3"), 3);
            Assert.Equal(0f, TriggerCost(SkillReactiveRules.ReactiveWindowParamKey, "0",
                "window", "10", "charges", "3"), 3);
        }

        // ============================================================================================
        // A4 · cleanse 改读 type（all → 封顶 3；其它 → 2）
        // ============================================================================================

        [Fact]
        public void A4_Cleanse_TypeAll_CapsAt3()
        {
            Assert.Equal(3f, CleanseCost("type", "all", "count", "9"), 3);
            Assert.Equal(2f, CleanseCost("type", "all", "count", "2"), 3);
            Assert.Equal(1f, CleanseCost("type", "all"), 3);
        }

        [Fact]
        public void A4_Cleanse_TypeScoped_CapsAt2()
        {
            Assert.Equal(2f, CleanseCost("type", "control", "count", "9"), 3);
            Assert.Equal(2f, CleanseCost("type", "dot", "count", "9"), 3);
            Assert.Equal(1f, CleanseCost("type", "control", "count", "1"), 3);
        }

        [Fact]
        public void A4_Cleanse_MissingType_FollowsRuntimeDefaultAll()
        {
            // 运行期 type 缺键 = SkillCleanseScope.All ⇒ 定价同按 all 封顶（防「不写 type 白嫖 2 分封顶」）
            Assert.Equal(3f, CleanseCost("count", "9"), 3);
        }

        // ============================================================================================
        // B · 增益归一化（以「+20% 伤害 × 10 秒 = 10 分」为锚）
        // ============================================================================================

        [Fact]
        public void B_Anchor_DamagePct20For10s_Is10()
        {
            Assert.Equal(10f, EffectCostWithBuff("stat", "damage_pct", "value", "20", "duration", "10"), 3);
        }

        [Fact]
        public void B_AttackSpeedAndCrit_NowMatchAnchorAt20Pct10s()
        {
            Assert.Equal(20f, SkillForgeIntegralRules.Denominator("attack_speed_pct"), 3);
            Assert.Equal(20f, SkillForgeIntegralRules.Denominator("crit_chance_pct"), 3);
            Assert.Equal(10f, EffectCostWithBuff("stat", "attack_speed_pct", "value", "20", "duration", "10"), 3);
            Assert.Equal(10f, EffectCostWithBuff("stat", "crit_chance_pct", "value", "20", "duration", "10"), 3);
        }

        [Fact]
        public void B_ResAllAndPhysRes_Denominator16()
        {
            Assert.Equal(16f, SkillForgeIntegralRules.Denominator("res_all_pct"), 3);
            Assert.Equal(16f, SkillForgeIntegralRules.Denominator("phys_res_pct"), 3);
            Assert.Equal(10f, EffectCostWithBuff("stat", "res_all_pct", "value", "16", "duration", "10"), 3);
            Assert.Equal(10f, EffectCostWithBuff("stat", "phys_res_pct", "value", "16", "duration", "10"), 3);
        }

        [Fact]
        public void B_FlatValue_NoFactor_FiveTimesOldPrice()
        {
            // armor_flat 200 ÷ 200 = 1（旧 ÷(200×5) = 0.2）；shield_hp 25 ÷ 25 = 1；hp_max_flat 100 ÷ 200 = 0.5
            Assert.Equal(1f, EffectCostWithBuff("stat", "armor_flat", "value", "200"), 3);
            Assert.Equal(1f, EffectCostWithBuff("stat", "shield_hp", "value", "25"), 3);
            Assert.Equal(0.5f, EffectCostWithBuff("stat", "hp_max_flat", "value", "100"), 3);
        }

        [Fact]
        public void B_Source_FlatFactorConstantRemoved_AndFlatTextSaysPlainDenominator()
        {
            string src = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeIntegralRules.cs")));
            Assert.DoesNotContain("FlatValueDenominatorFactor", src);
            string text = SkillIntegralRates.Text("effect.apply_buff", "value");
            Assert.Contains("固定值 value÷分母", text);
            Assert.DoesNotContain("分母×5", text);
        }
    }
}
