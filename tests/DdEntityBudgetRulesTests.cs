using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-14c 实体预算判定（DdEntityBudgetRules）：计划新增提取 + 表驱动超限判定。
    // 计数聚合宿主（DdEntityBudgetRuntime）离线不可测的部分走源码锁（见本文件尾）。
    // ============================================================================================
    public sealed class DdEntityBudgetRulesTests
    {
        private static SkillPrimitivePlan PlanWithSummon(string count)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_SUMMON_BUDGET",
                WuhunId = "W01",
                Name = "召唤预算",
                School = "强攻",
                Kind = SkillDefKind.Active,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["angle"] = "60";
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            if (!string.IsNullOrEmpty(count)) p.Params["count"] = count;
            def.Payloads.Add(p);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译失败：" + error);
            return plan;
        }

        private static SkillPrimitivePlan PlanWithProjectileDelivery(string count)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_PROJ_BUDGET",
                WuhunId = "W01",
                Name = "投射物预算",
                School = "强攻",
                Kind = SkillDefKind.Active,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Projectile,
            };
            def.TargetParams["radius"] = "5";
            def.TargetParams["angle"] = "60";
            def.DeliveryParams["speed"] = "20";
            if (!string.IsNullOrEmpty(count)) def.DeliveryParams["count"] = count;
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            def.Payloads.Add(p);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译失败：" + error);
            return plan;
        }

        // ============================================================================================
        // PlannedAdd：Summon 块数量（缺省 1）/ 投射物投送 count（缺省 1）/ PersistentZone = 1
        // ============================================================================================

        [Fact]
        public void PlannedAdd_SummonWithCount_Two()
        {
            var add = DdEntityBudgetRules.PlannedAdd(PlanWithSummon("2"));
            Assert.Equal(2, add.Summon);
            Assert.Equal(0, add.Projectile);
        }

        [Fact]
        public void PlannedAdd_SummonWithoutCount_DefaultsToOne()
        {
            var add = DdEntityBudgetRules.PlannedAdd(PlanWithSummon(null));
            Assert.Equal(1, add.Summon);
        }

        [Fact]
        public void PlannedAdd_ProjectileDeliveryCount_Five()
        {
            var add = DdEntityBudgetRules.PlannedAdd(PlanWithProjectileDelivery("5"));
            Assert.Equal(5, add.Projectile);
        }

        [Fact]
        public void PlannedAdd_NullPlan_Empty()
        {
            var add = DdEntityBudgetRules.PlannedAdd(null);
            Assert.True(add.IsEmpty);
        }

        [Fact]
        public void PlannedAdd_PersistentZone_CountsZone()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_ZONE_BUDGET",
                WuhunId = "W01",
                Name = "域预算",
                School = "强攻",
                Kind = SkillDefKind.Active,
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.PersistentZone,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["duration"] = "6";
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            def.Payloads.Add(p);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译失败：" + error);
            var add = DdEntityBudgetRules.PlannedAdd(plan);
            Assert.Equal(1, add.Zone);
            Assert.Equal(0, add.Trap);
        }

        [Fact]
        public void PlannedAdd_PersistentZoneWithTriggerOnEnter_CountsTrap()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_TRAP_BUDGET",
                WuhunId = "W01",
                Name = "陷阱预算",
                School = "强攻",
                Kind = SkillDefKind.Active,
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.PersistentZone,
            };
            def.TargetParams["radius"] = "5";
            def.DeliveryParams["duration"] = "6";
            def.DeliveryParams["trigger_on_enter"] = "1";
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = "1";
            def.Payloads.Add(p);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "编译失败：" + error);
            var add = DdEntityBudgetRules.PlannedAdd(plan);
            Assert.Equal(1, add.Trap);
            Assert.Equal(0, add.Zone);
        }

        // ============================================================================================
        // Allows 表驱动：各类超限 + 合计超限 + 上限 0 = 不限
        // ============================================================================================

        private static SkillGovernanceLimitValues Limits()
        {
            return SkillGovernanceLimitValues.Defaults.Clone();
        }

        private static DdEntityBudgetVerdict Judge(DdEntityBudgetSnapshot cur, PlannedEntityAdd add,
            SkillGovernanceLimitValues limits, out string detail, out DdEntityKind kind)
        {
            return DdEntityBudgetRules.Allows(cur, limits, add, out detail, out kind);
        }

        [Fact]
        public void Allows_UnderBudget_Allowed()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.Allowed,
                Judge(new DdEntityBudgetSnapshot { Summon = 3 }, new PlannedEntityAdd { Summon = 2 }, limits, out detail, out kind));
        }

        [Fact]
        public void Allows_SummonOverPerPlayerCap_Rejected()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            // [规格同步 · mp-client-restrict-relax R9] 预算上限 6→8（不是放宽，仍钉上限超 1 必拒）
            var verdict = Judge(new DdEntityBudgetSnapshot { Summon = 7 }, new PlannedEntityAdd { Summon = 2 }, limits, out detail, out kind);
            Assert.Equal(DdEntityBudgetVerdict.OverLimit, verdict);
            Assert.Equal(DdEntityKind.Summon, kind);
            Assert.Contains("8", detail); // 上限 8 进人话
        }

        [Fact]
        public void Allows_SummonAtCapPlusZeroAdd_Allowed()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.Allowed,
                Judge(new DdEntityBudgetSnapshot { Summon = 8 }, new PlannedEntityAdd { Summon = 0 }, limits, out detail, out kind));
        }

        [Fact]
        public void Allows_ZoneAtCapPlusNewZone_Rejected()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            var verdict = Judge(new DdEntityBudgetSnapshot { Zone = 6 }, new PlannedEntityAdd { Zone = 1 }, limits, out detail, out kind);
            Assert.Equal(DdEntityBudgetVerdict.OverLimit, verdict);
            Assert.Equal(DdEntityKind.Zone, kind);
        }

        [Fact]
        public void Allows_ZoneFull_ButPlanAddsNoZone_Allowed()
        {
            // P1-3：已有 6 片域时放纯伤害技/无实体计划不得被误拒（只有本次计划新增该 kind 才核账）
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.Allowed,
                Judge(new DdEntityBudgetSnapshot { Zone = 6 }, new PlannedEntityAdd(), limits, out detail, out kind));
        }

        [Fact]
        public void Allows_TrapAtCapPlusNewTrap_Rejected()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.OverLimit,
                Judge(new DdEntityBudgetSnapshot { Trap = 6 }, new PlannedEntityAdd { Trap = 1 }, limits, out detail, out kind));
        }

        [Fact]
        public void Allows_ProjectileOverCap_Rejected()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            var verdict = Judge(new DdEntityBudgetSnapshot { Projectile = 14 }, new PlannedEntityAdd { Projectile = 3 }, limits, out detail, out kind);
            Assert.Equal(DdEntityBudgetVerdict.OverLimit, verdict);
            Assert.Equal(DdEntityKind.Projectile, kind);
        }

        [Fact]
        public void Allows_TotalOverCap_Rejected()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            // 各单类都不超（Zone 5/6、Trap 5/6、Summon 8/8、Projectile 7/16），但合计 18+7=25 > 24 → 合计拒
            var verdict = Judge(
                new DdEntityBudgetSnapshot { Zone = 5, Trap = 5, Summon = 8, Projectile = 0 },
                new PlannedEntityAdd { Projectile = 7 }, limits, out detail, out kind);
            Assert.Equal(DdEntityBudgetVerdict.OverLimit, verdict);
            Assert.Contains("合计", detail);
        }

        [Fact]
        public void Allows_ZeroCap_Unlimited()
        {
            var limits = Limits();
            limits.MaxSummonsPerPlayer = 0;
            limits.MaxEntityTotalPerPlayer = 0;
            limits.MaxProjectilePerPlayer = 0;
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.Allowed,
                Judge(new DdEntityBudgetSnapshot { Summon = 900 }, new PlannedEntityAdd { Summon = 900 }, limits, out detail, out kind));
        }

        [Fact]
        public void Allows_NullInputs_TreatedAsEmpty()
        {
            var limits = Limits();
            DdEntityKind kind;
            string detail;
            Assert.Equal(DdEntityBudgetVerdict.Allowed, Judge(null, null, limits, out detail, out kind));
        }

        // ============================================================================================
        // 宿主源码锁：施放前预算门接在 CastSkill 内（判定单源 + 超预算拒绝 + 审计）
        // ============================================================================================

        [Fact]
        public void SkillSystem_CastSkill_HasBudgetGate()
        {
            string src = System.IO.File.ReadAllText(
                System.IO.Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            int gate = src.IndexOf("DdEntityBudgetRuntime.AllowsPlannedCast", StringComparison.Ordinal);
            Assert.True(gate >= 0, "CastSkill 缺施放前预算门调用");
            int castSkill = src.IndexOf("public static bool CastSkill", StringComparison.Ordinal);
            Assert.True(gate > castSkill, "预算门必须位于 CastSkill 体内");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
