using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 区域跟随恢复批（zone-follow）· 两枚新红码正反例 + Core 单源判据
    //   ① smoke_zone_follow_forbidden（§4.5 烟幕遮蔽域禁开跟随；判据单源 SkillConcealRules.IsSmokeZoneFollowForbidden）
    //   ② remote_point_follow_forbidden（§4.6 远程选点禁跟随；判据单源 ZoneFollowRules.IsRemotePointFollowForbidden）
    // 本类只读静态表 + 自建定义，不挂 [Collection]（无进程级静态账本消费）。
    // ============================================================================================
    public sealed class ForgeSmokeZoneFollowForbiddenTests
    {
        // ---- 构造 ----

        private static SkillDefPayloadV3 SmokePayload()
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            p.Params["flag"] = SkillConcealRules.FlagSmokeConceal;
            return p;
        }

        private static SkillDefPayloadV3 FlagPayload(string flag)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            p.Params["flag"] = flag;
            return p;
        }

        private static SkillDefV3 ZoneDef(SkillTargeting targeting)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_ZONE_FOLLOW_PROBE",
                WuhunId = "W01",
                Name = "区域跟随探针",
                School = "强攻",
                Enabled = true,
                Targeting = targeting,
                Delivery = SkillDelivery.PersistentZone,
                Cd = 5f,
                CostSpirit = 10f,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["duration"] = "6";
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params["type"] = "slash";
            def.Payloads.Add(dmg);
            return def;
        }

        private static int CountCode(SkillDefLintReport report, string code)
        {
            int n = 0;
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        // ============================================================ ① 烟幕域禁跟随

        [Fact]
        public void SmokeZoneFollow_RedAndBlocksSave()
        {
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            def.Payloads.Add(SmokePayload());

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(1, CountCode(report, SkillDefV3Lint.RSmokeZoneFollowForbidden));
            SkillDefLintIssue issue = report.Issues.First(i => i.Code == SkillDefV3Lint.RSmokeZoneFollowForbidden);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("delivery_params", issue.Field);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void SmokeZoneFollow_Negatives_NoRed()
        {
            // 缺键
            SkillDefV3 noKey = ZoneDef(SkillTargeting.EnemyCircleSelf);
            noKey.Payloads.Add(SmokePayload());
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(noKey), SkillDefV3Lint.RSmokeZoneFollowForbidden));

            // "0"
            SkillDefV3 off = ZoneDef(SkillTargeting.EnemyCircleSelf);
            off.DeliveryParams[ZoneFollowRules.ParamKey] = "0";
            off.Payloads.Add(SmokePayload());
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(off), SkillDefV3Lint.RSmokeZoneFollowForbidden));

            // 有烟幕载荷但非 persistent_zone（projectile）
            var proj = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_SMOKE_PROJ_PROBE",
                WuhunId = "W01",
                Name = "烟幕投射探针",
                School = "强攻",
                Enabled = true,
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Projectile,
                Cd = 5f,
                CostSpirit = 10f,
            };
            proj.TargetParams["angle"] = "45";
            proj.TargetParams["range"] = "8";
            proj.DeliveryParams["speed"] = "25";
            proj.Payloads.Add(SmokePayload());
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(proj), SkillDefV3Lint.RSmokeZoneFollowForbidden));

            // follow=1 但无烟幕载荷
            SkillDefV3 followOnly = ZoneDef(SkillTargeting.EnemyCircleSelf);
            followOnly.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(followOnly), SkillDefV3Lint.RSmokeZoneFollowForbidden));

            // follow=1 + 其它旗标（dd_stealth）：不是烟幕
            SkillDefV3 stealth = ZoneDef(SkillTargeting.EnemyCircleSelf);
            stealth.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            stealth.Payloads.Add(FlagPayload(SkillConcealRules.FlagStealth));
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(stealth), SkillDefV3Lint.RSmokeZoneFollowForbidden));
        }

        [Fact]
        public void SmokeZoneFollow_IgnoresEnabledFlag()
        {
            // 不看 def.Enabled（同 CheckTargetEffectDirection / CheckSwapSemantics 先例）
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            def.Enabled = false;
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            def.Payloads.Add(SmokePayload());
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(1, CountCode(report, SkillDefV3Lint.RSmokeZoneFollowForbidden));
            Assert.False(report.CanSave);
        }

        // ============================================================ ② 远程选点禁跟随

        [Fact]
        public void RemotePointFollow_RedAndBlocksSave()
        {
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCirclePoint);
            def.TargetParams["range"] = "12";
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";

            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(1, CountCode(report, SkillDefV3Lint.RRemotePointFollowForbidden));
            SkillDefLintIssue issue = report.Issues.First(i => i.Code == SkillDefV3Lint.RRemotePointFollowForbidden);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("delivery_params", issue.Field);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void RemotePointFollow_Negatives_NoRed()
        {
            // 缺键
            SkillDefV3 noKey = ZoneDef(SkillTargeting.EnemyCirclePoint);
            noKey.TargetParams["range"] = "12";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(noKey), SkillDefV3Lint.RRemotePointFollowForbidden));

            // "0"
            SkillDefV3 off = ZoneDef(SkillTargeting.EnemyCirclePoint);
            off.TargetParams["range"] = "12";
            off.DeliveryParams[ZoneFollowRules.ParamKey] = "0";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(off), SkillDefV3Lint.RRemotePointFollowForbidden));

            // targeting=enemy_circle_self + follow=1
            SkillDefV3 self = ZoneDef(SkillTargeting.EnemyCircleSelf);
            self.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(self), SkillDefV3Lint.RRemotePointFollowForbidden));

            // targeting=enemy_circle_point 但非 zone
            var instant = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_POINT_INSTANT_PROBE",
                WuhunId = "W01",
                Name = "选点瞬发探针",
                School = "强攻",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
            };
            instant.TargetParams["range"] = "12";
            instant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            instant.Payloads[0].Params["scale"] = "1";
            instant.Payloads[0].Params["type"] = "slash";
            Assert.Equal(0, CountCode(SkillDefV3Lint.LintSingle(instant), SkillDefV3Lint.RRemotePointFollowForbidden));
        }

        [Fact]
        public void RemotePointFollow_IgnoresEnabledFlag()
        {
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCirclePoint);
            def.TargetParams["range"] = "12";
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            def.Enabled = false;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(1, CountCode(report, SkillDefV3Lint.RRemotePointFollowForbidden));
            Assert.False(report.CanSave);
        }

        // ============================================================ ③ Core 单源：SkillConcealRules 烟幕判据

        [Fact]
        public void Core_SkillConcealRules_SmokePredicates_SingleSource()
        {
            Assert.True(SkillConcealRules.IsSmokeConcealFlag("dd_smoke_conceal"));
            Assert.True(SkillConcealRules.IsSmokeConcealFlag("  dd_smoke_conceal\t"));
            Assert.False(SkillConcealRules.IsSmokeConcealFlag("dd_stealth"));
            Assert.False(SkillConcealRules.IsSmokeConcealFlag(""));
            Assert.False(SkillConcealRules.IsSmokeConcealFlag(null));

            Assert.True(SkillConcealRules.HasSmokeConcealPayload(new[] { SmokePayload() }));
            Assert.False(SkillConcealRules.HasSmokeConcealPayload(new[] { FlagPayload("dd_stealth") }));
            Assert.False(SkillConcealRules.HasSmokeConcealPayload(new[] { new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage } }));
            Assert.False(SkillConcealRules.HasSmokeConcealPayload(new SkillDefPayloadV3[0]));
            Assert.False(SkillConcealRules.HasSmokeConcealPayload(null));

            var on = new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "1" } };
            var off = new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "0" } };
            var none = new Dictionary<string, string>();
            var smoke = new List<SkillDefPayloadV3> { SmokePayload() };
            var other = new List<SkillDefPayloadV3> { new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage } };

            Assert.True(SkillConcealRules.IsSmokeZoneFollowForbidden(SkillDelivery.PersistentZone, on, smoke));
            Assert.False(SkillConcealRules.IsSmokeZoneFollowForbidden(SkillDelivery.PersistentZone, off, smoke));
            Assert.False(SkillConcealRules.IsSmokeZoneFollowForbidden(SkillDelivery.PersistentZone, none, smoke));
            Assert.False(SkillConcealRules.IsSmokeZoneFollowForbidden(SkillDelivery.PersistentZone, on, other));
            Assert.False(SkillConcealRules.IsSmokeZoneFollowForbidden(SkillDelivery.Projectile, on, smoke));
        }
    }
}
