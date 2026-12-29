using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4a-2（A2 解析承载 / B-new-1 / A8）：**效果块 `timing` 的缺键态载体** xUnit 契约。
    ///
    /// 三件事：
    ///  ① 解析/序列化：`timing` 是**可选键** —— JSON 里没有它 ⇒ <c>SkillDefPayloadV3.Timing == null</c>；
    ///     有它 ⇒ 原文逐字保留；往返幂等（null 不落键、显式值落键）。
    ///  ② 缺键 ≠ 显式 on_cast：降型进 `PayloadPlan` 时 `Timing=null` 与 `"on_cast"` 必须可区分
    ///     （B-new-1：4c-1 三时机分派以「JSON 键存在」判，缺键 = 旧行为每跳全量）。
    ///  ③ lint 红 <see cref="SkillDefV3Lint.RPayloadTimingInvalid"/>：值闭集 + `per_tick` 只允许
    ///     「持续区域 × damage/heal」；缺键不报。
    /// </summary>
    public sealed class SkillPayloadTimingTests
    {
        // ============================================================================================
        // ① 解析 / 序列化
        // ============================================================================================

        [Fact]
        public void Timing_AbsentKey_ParsesAsNull_AndRoundTripOmitsKey()
        {
            const string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"T1\",\"wuhun_id\":\"W01\","
                                + "\"name\":\"t\",\"targeting\":\"self\",\"delivery\":\"instant\","
                                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\"}}]}],\"version\":1}";
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out defs, out error), error);
            Assert.Null(defs[0].Payloads[0].Timing);

            string roundTripped = SkillForgeLibraryCodec.Serialize(defs);
            Assert.DoesNotContain("\"timing\"", roundTripped);
        }

        [Fact]
        public void Timing_ExplicitValue_ParsesVerbatim_AndRoundTrips()
        {
            const string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"T1\",\"wuhun_id\":\"W01\","
                                + "\"name\":\"t\",\"targeting\":\"self\",\"delivery\":\"instant\","
                                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\"},\"timing\":\"on_cast\"}]}],\"version\":1}";
            List<SkillDefV3> defs;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out defs, out error), error);
            Assert.Equal("on_cast", defs[0].Payloads[0].Timing);

            string roundTripped = SkillForgeLibraryCodec.Serialize(defs);
            Assert.Contains("\"timing\":\"on_cast\"", roundTripped);

            List<SkillDefV3> again;
            Assert.True(SkillForgeLibraryCodec.TryParse(roundTripped, out again, out error), error);
            Assert.Equal("on_cast", again[0].Payloads[0].Timing);
        }

        // ============================================================================================
        // ② 缺键态进 PayloadPlan（B-new-1：不得被归一成 on_cast）
        // ============================================================================================

        [Fact]
        public void PayloadPlan_KeepsMissingTimingDistinctFromExplicitOnCast()
        {
            SkillDefV3 withoutKey = ZoneDef(null);
            SkillDefV3 withKey = ZoneDef("on_cast");

            SkillPrimitivePlan a;
            SkillPrimitivePlan b;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(withoutKey, out a, out error), error);
            Assert.True(SkillDefV3Downcast.TryCompile(withKey, out b, out error), error);

            Assert.False(a.Payloads[0].HasTiming);
            Assert.Null(a.Payloads[0].Timing);
            Assert.True(b.Payloads[0].HasTiming);
            Assert.Equal("on_cast", b.Payloads[0].Timing);
        }

        [Fact]
        public void PayloadPlan_TimingSurvivesYearScaleAndQualityReconstruction()
        {
            // 反射锁的姊妹用例：四处重建（年份/环质量/范围曲线/换元素）漏抄 Timing 会静默丢时机。
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(ZoneDef("per_tick"), out plan, out error), error);
            Assert.Equal("per_tick", plan.Payloads[0].Timing);

            var variant = plan.Payloads[0].WithDamageType(SkillDamageType.Fire, "fire");
            Assert.Equal("per_tick", variant.Timing);
            Assert.True(variant.HasTiming);
        }

        // ============================================================================================
        // ③ lint
        // ============================================================================================

        [Fact]
        public void Lint_MissingTiming_NoRed()
        {
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ZoneDef(null)).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
        }

        [Fact]
        public void Lint_PerTickOnZoneDamage_NoRed()
        {
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ZoneDef("per_tick")).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
        }

        [Fact]
        public void Lint_UnknownTimingValue_Red()
        {
            var issue = SkillDefV3Lint.LintSingle(ZoneDef("every_tick")).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("every_tick", issue.Message);
        }

        [Fact]
        public void Lint_PerTickOutsideZone_Red()
        {
            SkillDefV3 def = ZoneDef("per_tick");
            def.Delivery = SkillDelivery.Instant;
            def.DeliveryParams.Clear();

            var issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
            Assert.NotNull(issue);
            Assert.Contains("per_tick", issue.Message);
        }

        [Fact]
        public void Lint_PerTickOnZoneBuffBlock_Red()
        {
            SkillDefV3 def = ZoneDef("per_tick");
            def.Payloads[0].Kind = SkillPayloadKind.ApplyBuff;
            def.Payloads[0].Params.Clear();
            def.Payloads[0].Params["stat"] = "damage_pct";
            def.Payloads[0].Params["value"] = "10";

            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadTimingInvalid);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>一条最小合法的持续区域技（damage 块）。</summary>
        private static SkillDefV3 ZoneDef(string timing)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_TIMING",
                WuhunId = "W01",
                School = "强攻",
                Name = "时机测试",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.PersistentZone,
            };
            def.TargetParams["radius"] = "6";
            def.DeliveryParams["duration"] = "6";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage, Timing = timing };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }
    }
}
