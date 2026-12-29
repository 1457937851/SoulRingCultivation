using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 加成项运行期接线 xUnit 契约 —— 积分片 b · C5（同批接线禁死字段）+ R2 乙（超限分专款专用牵制兑现）。
    //
    // 兑现点：SkillYearScalingRules.ScaleForYear（主施放 / 空放 fallback / 冷却组写入 / 瞄准预览四处共用的
    // 「装哪环用哪环系数」单源）→ SkillBoostRules.ApplyToPlan → SkillPrimitivePlan.Boosted。
    //
    // 锁面：
    //   W1 未生效（kind=none / 分配 0 / 无 Extras）⇒ **原实例引用返回**（基线 1082 条零行为变化）
    //   W2 伤害：damage / dot 块的 Scale ×倍率（10 分 ⇒ ×1.5）
    //   W3 范围：选敌几何 + 投送几何 + 块级 radius 同步放大（范围超治理闸不在此钳制）
    //   W4 增益强度：apply_buff 的 value/value2 ×倍率
    //   W5 DOT 持续：dot 块 + apply_debuff:stat=dot 的 duration ×倍率
    //   W6 层数：apply_buff 的 max_stacks +整数层（每 3 分 1 层，缺省向下取整）
    //   W7 召唤存续：summon 块的 duration ×倍率
    //   W8 牵制（R2 乙）：实际环年份 < 设计年份 ⇒ 倍率差额按系数比打折；未吸环 ⇒ 完全不兑现
    //   W9 幂等：同一计划连走两次 ScaleForYear 不得二次放大（空放 fallback 场景）
    //   W10 内置 1082：全部走 ScaleForYear 后仍是同一实例（无加成项 + 无 year_scale ⇒ 零分配零行为）
    //
    // 集合口径（验收 D1 收口，2026-12-10，**订正原假主张**）：本类不是纯只读——W8/设计年份语义走
    // SkillBoostRules.DesignYear → SkillForgeIntegralRules.SlotCap（读 SlotCapResolver），本类还直调 SlotCap。
    // ⇒ 必须挂 StaticRuntimeState 串行（写者 = SkillForgeIntegralRulesTests / SkillForgeDesignYearRulesTests）。
    // ============================================================================================
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：读 <c>SlotCap</c>（槽帽 resolver）+ <c>DesignYear</c> 的槽上限链路
    /// ⇒ 必须挂 StaticRuntimeState 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public class SkillBoostWiringTests
    {
        // ---- W1 未生效即恒等 ----

        [Fact]
        public void W1_Inactive_ReturnsSameInstance()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_BOOST_NONE", Damage("2")));
            Assert.Same(plan, SkillBoostRules.ApplyToPlan(plan, 1000f));
            Assert.Same(plan, SkillYearScalingRules.ScaleForYear(plan, 1000f));

            // 选了下拉但分配 0 ⇒ 仍未启用
            SkillPrimitivePlan zero = Compile(Def("CUST_BOOST_ZERO", SkillBoostKind.Damage, 0f, Damage("2")));
            Assert.Same(zero, SkillYearScalingRules.ScaleForYear(zero, 1000f));
        }

        // ---- W2 伤害 ----

        [Fact]
        public void W2_Damage_MultipliesDamageAndDotScale()
        {
            SkillDefV3 def = Def("CUST_BOOST_DMG", SkillBoostKind.Damage, 10f, Damage("2"), Dot("0.4", "5", "1", "poison"));
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            Assert.NotSame(plan, boosted);
            Assert.True(boosted.BoostApplied);
            // damage 块 scale 2 → 3（×1.5）
            Assert.Equal(3f, boosted.Payloads[0].Scale, 3);
            // dot 块同样读 scale（Q15 口径）
            Assert.Equal(0.6f, boosted.Payloads[1].Scale, 3);
            // 非伤害字段不动
            Assert.Equal(plan.Payloads[0].Ratio, boosted.Payloads[0].Ratio, 4);
            Assert.Equal(plan.Payloads[0].Radius, boosted.Payloads[0].Radius, 4);
            Assert.Equal(plan.Cd, boosted.Cd, 4);
        }

        // ---- W3 范围 ----

        [Fact]
        public void W3_Radius_MultipliesGeometry()
        {
            SkillDefV3 def = Def("CUST_BOOST_RADIUS", SkillBoostKind.Radius, 10f,
                Buff("move_speed_pct", "15", "8", radius: "4"));
            def.Targeting = SkillTargeting.EnemyCircleSelf;
            def.TargetParams["radius"] = "6";
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            Assert.Equal(plan.Targeting.Radius * 1.3f, boosted.Targeting.Radius, 3);
            Assert.Equal(plan.Payloads[0].Radius * 1.3f, boosted.Payloads[0].Radius, 3);
            // 范围型不动伤害与增益幅度
            Assert.Equal(plan.Payloads[0].Scale, boosted.Payloads[0].Scale, 4);
            Assert.Equal(plan.Payloads[0].Value, boosted.Payloads[0].Value, 4);
        }

        // ---- W4 增益强度 ----

        [Fact]
        public void W4_BuffStrength_MultipliesBuffValue()
        {
            SkillDefV3 def = Def("CUST_BOOST_BUFF", SkillBoostKind.BuffStrength, 10f,
                Buff("move_speed_pct", "20", "8", stat2: "next_attack_pct", value2: "40"));
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            Assert.Equal(30f, boosted.Payloads[0].Value, 3);
            Assert.Equal(60f, boosted.Payloads[0].Value2, 3);
            // 时长/层数不动
            Assert.Equal(plan.Payloads[0].Duration, boosted.Payloads[0].Duration, 4);
            Assert.Equal(plan.Payloads[0].MaxStacks, boosted.Payloads[0].MaxStacks);
        }

        // ---- W5 DOT 持续 ----

        [Fact]
        public void W5_DotDuration_MultipliesDotDurations()
        {
            SkillDefV3 def = Def("CUST_BOOST_DOTDUR", SkillBoostKind.DotDuration, 10f,
                Dot("0.5", "6", "2", "poison"),
                Debuff("dot", "0.4", "4"));
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            Assert.Equal(plan.Payloads[0].Duration * 1.5f, boosted.Payloads[0].Duration, 3);
            Assert.Equal(plan.Payloads[1].Duration * 1.5f, boosted.Payloads[1].Duration, 3);
            // 幅度不放大（时长专款）
            Assert.Equal(plan.Payloads[0].Scale, boosted.Payloads[0].Scale, 4);
        }

        // ---- W6 层数 ----

        [Fact]
        public void W6_Stacks_AddsIntegerLayers()
        {
            SkillDefV3 def = Def("CUST_BOOST_STACKS", SkillBoostKind.Stacks, 9f,
                Buff("move_speed_pct", "15", "8", maxStacks: "2"));
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            // 9 分 = +3 层
            Assert.Equal(plan.Payloads[0].MaxStacks + 3, boosted.Payloads[0].MaxStacks);
            // 幅度/时长不动
            Assert.Equal(plan.Payloads[0].Value, boosted.Payloads[0].Value, 4);
            Assert.Equal(plan.Payloads[0].Duration, boosted.Payloads[0].Duration, 4);
        }

        // ---- W7 召唤存续 ----

        [Fact]
        public void W7_SummonDuration_MultipliesSummonDuration()
        {
            var summon = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            summon.Params["count"] = "1";
            summon.Params["duration"] = "10";
            SkillDefV3 def = Def("CUST_BOOST_SUMMON", SkillBoostKind.SummonDuration, 10f, summon);
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan boosted = SkillYearScalingRules.ScaleForYear(plan, design);
            Assert.Equal(plan.Payloads[0].Duration * 1.5f, boosted.Payloads[0].Duration, 3);
        }

        // ---- W8 牵制（R2 乙） ----

        [Fact]
        public void W8_Restraint_DiscountsWhenActualYearBelowDesign()
        {
            SkillDefV3 def = Def("CUST_BOOST_RESTRAINT", SkillBoostKind.Damage, 10f, Damage("2"));
            // 设计年份 = 3 倍槽上限（超限设计拿超限分），实际只吸到 1 倍上限
            int cap = SkillForgeIntegralRules.SlotCap(def.Slot);
            def.OverAbsorbYear = cap * 3;
            SkillPrimitivePlan plan = Compile(def);

            SkillPrimitivePlan full = SkillYearScalingRules.ScaleForYear(plan, cap * 3f);
            SkillPrimitivePlan restrained = SkillYearScalingRules.ScaleForYear(plan, cap);

            float designFactor = 1f + 0.5f;   // 10 分红利裸倍率 1.5
            Assert.Equal(2f * designFactor, full.Payloads[0].Scale, 3);
            // 牵制后：1 + 0.5×系数比
            float factor = SkillBoostRules.RestraintFactor(cap, cap * 3);
            Assert.Equal(2f * (1f + 0.5f * factor), restrained.Payloads[0].Scale, 3);
            Assert.True(restrained.Payloads[0].Scale < full.Payloads[0].Scale, "牵制必须真的打折（白嫖锁）");

            // 未吸环（实际年份 0）⇒ 完全不兑现
            SkillPrimitivePlan none = SkillYearScalingRules.ScaleForYear(plan, 0f);
            Assert.Equal(plan.Payloads[0].Scale, none.Payloads[0].Scale, 4);
        }

        // ---- W9 幂等 ----

        [Fact]
        public void W9_Idempotent_NoDoubleApplication()
        {
            SkillDefV3 def = Def("CUST_BOOST_IDEMPOTENT", SkillBoostKind.Damage, 10f, Damage("2"));
            SkillPrimitivePlan plan = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan once = SkillYearScalingRules.ScaleForYear(plan, design);
            SkillPrimitivePlan twice = SkillYearScalingRules.ScaleForYear(once, design);
            // 空放 fallback 会在派生计划上再做一次 ScaleForYear ⇒ 幂等位必须挡住二次放大
            Assert.Same(once, twice);
            Assert.Equal(3f, twice.Payloads[0].Scale, 3);
        }

        // ---- W11 受击 reactive 重放：快照已叠一次，重放不二次缩放（积分片 c · A1 收口） ----

        [Fact]
        public void W11_ReactiveSnapshot_CarriesBoost_AndReplayDoesNotScaleAgain()
        {
            // 受击投送（SkillReactiveRuntime.Arm）存的是**施放期快照** = SkillSystem 里已过 ScaleForYear 的
            // 最终计划（ctx.Plan）⇒ 加成项倍率在快照里已乘过一次；重放执行快照即等价主路径。
            SkillDefV3 def = Def("CUST_BOOST_REACTIVE", SkillBoostKind.Damage, 10f, Damage("2"));
            SkillPrimitivePlan cast = Compile(def);
            float design = SkillBoostRules.DesignYear(def.OverAbsorbYear, def.Slot);

            SkillPrimitivePlan snapshot = SkillYearScalingRules.ScaleForYear(cast, design);
            Assert.True(snapshot.BoostApplied);
            Assert.Equal(3f, snapshot.Payloads[0].Scale, 3);

            // ① 重放若误再缩放：幂等位必须挡成原实例（不二次放大）—— 这就是「受击重放安全」的证据
            Assert.Same(snapshot, SkillYearScalingRules.ScaleForYear(snapshot, design));
            Assert.Equal(3f, snapshot.Payloads[0].Scale, 3);

            // ② 受击拆两批（攻/守）走 WithPayloads：boost 标记与已放大的值必须原样承接（拆批不丢兑现）
            SkillPrimitivePlan split = snapshot.WithPayloads(new[] { snapshot.Payloads[0] });
            Assert.True(split.BoostApplied);
            Assert.Equal(3f, split.Payloads[0].Scale, 3);

            // ③ 未吸环（实际年份 0）⇒ 牵制系数 0 ⇒ 加成完全不兑现（白嫖堵死，与主施放同一判据）
            Assert.Same(cast, SkillYearScalingRules.ScaleForYear(cast, 0f));
        }

        [Fact]
        public void W11_SourceShape_ReactiveArmStoresCastPlan_NoRescaleInExecutor()
        {
            // 源码形状锁：受击开窗只存施放期计划，执行器里**不得**再调 ScaleForYear（防后来者「补一层缩放」把加成放大两次）。
            string src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs"))
                .Replace("\r\n", "\n");
            Assert.Contains("SkillReactiveRuntime.Arm(", src);
            Assert.Contains("ctx.Plan,", src);
            Assert.DoesNotContain("SkillYearScalingRules.ScaleForYear(", src);
            // A1 登记必须留在注释里（禁把「已收口」退化成静默未登记）
            Assert.Contains("A1 收口", src);
        }

        // ---- W10 内置 1082 零行为 ----

        [Fact]
        public void W10_Builtin1082_NoPlanChange()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);
            int checkedPlans = 0, boosted = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                SkillPrimitivePlan plan;
                string error;
                if (!SkillDefV3Migrator.TryCompile(def, out plan, out error) || plan == null) continue;
                checkedPlans++;
                SkillPrimitivePlan scaled = SkillYearScalingRules.ScaleForYear(plan, 1000f);
                if (scaled.BoostApplied) boosted++;
                // 无加成项 ⇒ 不得置幂等位（否则说明判据漏了「未启用」这条短路）
                Assert.False(scaled.BoostApplied, def.SkillId + " 内置定义被误判为带加成项");
            }
            Assert.True(checkedPlans > 500, "内置库编译覆盖过少：" + checkedPlans);
            Assert.Equal(0, boosted);
        }

        // ============================================================================================
        // 构造样板（照抄 SkillRingQualityRulesTests 最小可编译定义形状：自身 + 瞬发 + 指定效果块）
        // ============================================================================================

        private static SkillDefV3 Def(string skillId, params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "加成项接线测试技",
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

        private static SkillDefV3 Def(string skillId, SkillBoostKind kind, float points, params SkillDefPayloadV3[] payloads)
        {
            SkillDefV3 def = Def(skillId, payloads);
            def.BoostKind = kind;
            def.BoostPoints = points;
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        private static SkillDefPayloadV3 Damage(string scale, string ratio = null, string type = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            if (ratio != null) p.Params["ratio"] = ratio;
            if (type != null) p.Params["type"] = type;
            return p;
        }

        private static SkillDefPayloadV3 Dot(string scale, string duration, string interval, string type)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            p.Params["scale"] = scale;
            p.Params["duration"] = duration;
            p.Params["interval"] = interval;
            p.Params["type"] = type;
            return p;
        }

        private static SkillDefPayloadV3 Debuff(string stat, string value, string duration)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            p.Params["duration"] = duration;
            return p;
        }

        private static SkillDefPayloadV3 Buff(string stat, string value, string duration,
            string stat2 = null, string value2 = null, string maxStacks = null, string radius = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            p.Params["duration"] = duration;
            if (stat2 != null) p.Params["stat2"] = stat2;
            if (value2 != null) p.Params["value2"] = value2;
            if (maxStacks != null) p.Params["max_stacks"] = maxStacks;
            if (radius != null) p.Params["radius"] = radius;
            return p;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入: " + result.Error);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
