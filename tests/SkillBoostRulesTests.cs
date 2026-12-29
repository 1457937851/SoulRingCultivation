using System;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 加成项（6 选 1）规则单源 xUnit 契约 —— 积分片 b · I2 甲 / C5 / C6 / R2 乙 / R8。
    //
    // 锁面：
    //   B1 费率字面值（design §4.3 尘拍：伤害/增益/DOT/召唤 每分 +5%、范围每分 +3%、层数每 3 分 +1 层）
    //   B2 wire 词表往返闭集（7 值含哨兵 none；词表外 TryParse=false，禁静默降级）
    //   B3 倍率 = 1 + 分×费率；层数型倍率恒 1（走整数层）
    //   B4 安全侧：NaN/±Inf/负分配量 ⇒ 中性（1 / 0 层），不产出脏倍率
    //   B5 设计年份缺省语义（R8）：over_absorb_year ≤ 0 ⇒ 槽原始上限
    //   B6 牵制系数（R2 乙）：实际年份/设计年份系数比、上限 1、未装备 ⇒ 0
    //   B7 运行期生效倍率/层数（C5）：(Mult-1)×牵制
    //   B8 IsActive / Describe 人话（「选了下拉但分配 0」= 未启用，禁静默死字段）
    //
    // 集合口径（验收 D1 收口，2026-12-10，**订正原假主张**）：本类不是纯只读——B5 设计年份缺省
    // 走 SkillBoostRules.DesignYear → SkillForgeIntegralRules.SlotCap（读 SlotCapResolver），且直接调
    // SlotCap / Estimate（额度四键 + 槽帽都读进程级静态注入面）⇒ 必须挂 StaticRuntimeState 串行。
    // 费率常量真源仍在 SkillIntegralRates（进程启动构一次的只读表），本类只锁「与拍板值逐字一致」。
    // ============================================================================================
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：读 <c>SlotCap</c>（SlotCapResolver）与 <c>Estimate</c>（额度 resolver）
    /// ⇒ 必须挂 StaticRuntimeState 串行（写者 = SkillForgeIntegralRulesTests / SkillIntegralQuotaConfigTests /
    /// SkillForgeDesignYearRulesTests）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public class SkillBoostRulesTests
    {
        // ---- B1 费率字面值 ----

        [Fact]
        public void B1_Rates_LockedToCharter()
        {
            Assert.Equal(5f, SkillIntegralRates.BoostDamagePctPerPoint, 3);
            Assert.Equal(3f, SkillIntegralRates.BoostRadiusPctPerPoint, 3);
            Assert.Equal(5f, SkillIntegralRates.BoostBuffStrengthPctPerPoint, 3);
            Assert.Equal(5f, SkillIntegralRates.BoostDotDurationPctPerPoint, 3);
            Assert.Equal(5f, SkillIntegralRates.BoostSummonDurationPctPerPoint, 3);
            Assert.Equal(3f, SkillIntegralRates.BoostStacksPointsPerLayer, 3);

            // 逐 kind 的 PercentPerPoint 必须转发同一份常量（禁在 SkillBoostRules 里另抄数字）
            Assert.Equal(SkillIntegralRates.BoostDamagePctPerPoint, SkillBoostRules.PercentPerPoint(SkillBoostKind.Damage), 3);
            Assert.Equal(SkillIntegralRates.BoostRadiusPctPerPoint, SkillBoostRules.PercentPerPoint(SkillBoostKind.Radius), 3);
            Assert.Equal(SkillIntegralRates.BoostBuffStrengthPctPerPoint, SkillBoostRules.PercentPerPoint(SkillBoostKind.BuffStrength), 3);
            Assert.Equal(SkillIntegralRates.BoostDotDurationPctPerPoint, SkillBoostRules.PercentPerPoint(SkillBoostKind.DotDuration), 3);
            Assert.Equal(SkillIntegralRates.BoostSummonDurationPctPerPoint, SkillBoostRules.PercentPerPoint(SkillBoostKind.SummonDuration), 3);
            // 层数型与 None 都无百分点口径
            Assert.Equal(0f, SkillBoostRules.PercentPerPoint(SkillBoostKind.Stacks), 3);
            Assert.Equal(0f, SkillBoostRules.PercentPerPoint(SkillBoostKind.None), 3);
        }

        // ---- B2 wire 词表闭集 ----

        [Fact]
        public void B2_WireNames_RoundTrip_AndClosed()
        {
            Assert.Equal(7, SkillBoostRules.WireNames.Count);
            Assert.Equal(6, SkillBoostRules.All.Count);   // 6 选 1（哨兵 none 不入面板候选）

            for (int i = 0; i < SkillBoostRules.WireNames.Count; i++)
            {
                string wire = SkillBoostRules.WireNames[i];
                SkillBoostKind kind;
                Assert.True(SkillBoostRules.TryParse(wire, out kind), "词表项解析失败：" + wire);
                Assert.Equal(wire, SkillBoostRules.ToWire(kind));
            }

            // 6 个真实候选逐条往返 + 中文标签非空且不原样回退
            for (int i = 0; i < SkillBoostRules.All.Count; i++)
            {
                SkillBoostKind kind = SkillBoostRules.All[i];
                Assert.NotEqual(SkillBoostKind.None, kind);
                string wire = SkillBoostRules.ToWire(kind);
                Assert.Contains(wire, (System.Collections.Generic.IEnumerable<string>)SkillBoostRules.WireNames);
                string label = SkillBoostRules.Label(kind);
                Assert.False(string.IsNullOrEmpty(label), "标签为空：" + wire);
                Assert.NotEqual(wire, label);
            }
            Assert.Equal("不选", SkillBoostRules.Label(SkillBoostKind.None));

            // 词表外 = false（禁静默降级成 None）
            SkillBoostKind bad;
            Assert.False(SkillBoostRules.TryParse("bigger_damage", out bad));
            Assert.Equal(SkillBoostKind.None, bad);
            Assert.False(SkillBoostRules.TryParse("", out bad));
            Assert.False(SkillBoostRules.TryParse(null, out bad));
        }

        // ---- B3 倍率口径 ----

        [Fact]
        public void B3_Multiplier_IsOnePlusPointsTimesRate()
        {
            Assert.Equal(1.5f, SkillBoostRules.Multiplier(SkillBoostKind.Damage, 10f), 3);        // 1 + 5%×10
            Assert.Equal(1.3f, SkillBoostRules.Multiplier(SkillBoostKind.Radius, 10f), 3);        // 1 + 3%×10
            Assert.Equal(1.25f, SkillBoostRules.Multiplier(SkillBoostKind.BuffStrength, 5f), 3);
            Assert.Equal(1.25f, SkillBoostRules.Multiplier(SkillBoostKind.DotDuration, 5f), 3);
            Assert.Equal(1.25f, SkillBoostRules.Multiplier(SkillBoostKind.SummonDuration, 5f), 3);
            // 层数型倍率恒中性（兑现是整数层）
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.Stacks, 9f), 3);
            // 未选 / 零分
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.None, 10f), 3);
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.Damage, 0f), 3);

            // 层数：每 3 分 +1 层向下取整
            Assert.Equal(0, SkillBoostRules.StackBonus(2.9f));
            Assert.Equal(1, SkillBoostRules.StackBonus(3f));
            Assert.Equal(3, SkillBoostRules.StackBonus(9f));
            Assert.Equal(3, SkillBoostRules.StackBonus(11.9f));
        }

        // ---- B4 安全侧 ----

        [Fact]
        public void B4_DirtyPoints_FallBackToNeutral()
        {
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.Damage, float.NaN), 3);
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.Damage, float.PositiveInfinity), 3);
            Assert.Equal(1f, SkillBoostRules.Multiplier(SkillBoostKind.Damage, -5f), 3);
            Assert.Equal(0, SkillBoostRules.StackBonus(float.NaN));
            Assert.Equal(0, SkillBoostRules.StackBonus(-3f));
        }

        // ---- B5 设计年份缺省语义（R8） ----

        [Fact]
        public void B5_DesignYear_DefaultsToSlotCap()
        {
            for (int slot = 0; slot <= 9; slot++)
            {
                // 缺省（0 / 负值）⇒ 槽原始上限（读侧与引擎同一单源 SlotCap，含 cfg 注入）
                Assert.Equal(SkillForgeIntegralRules.SlotCap(slot), SkillBoostRules.DesignYear(0, slot));
                Assert.Equal(SkillForgeIntegralRules.SlotCap(slot), SkillBoostRules.DesignYear(-1, slot));
            }
            // 显式设计年份照用（超限设计）
            int cap = SkillForgeIntegralRules.SlotCap(3);
            Assert.Equal(cap * 3, SkillBoostRules.DesignYear(cap * 3, 3));
        }

        // ---- B6 牵制系数（R2 乙 防白嫖） ----

        [Fact]
        public void B6_RestraintFactor_ScalesByActualOverDesign()
        {
            int design = 300000;
            // 实际 = 设计 ⇒ 1（全兑现）
            Assert.Equal(1f, SkillBoostRules.RestraintFactor(design, design), 4);
            // 实际 > 设计 ⇒ 仍 1（多吸不放大）
            Assert.Equal(1f, SkillBoostRules.RestraintFactor(design * 2, design), 4);
            // 实际 < 设计 ⇒ 系数比 < 1 且 > 0（打折兑现，白嫖不到）
            float half = SkillBoostRules.RestraintFactor(100000, design);
            Assert.True(half > 0f && half < 1f, "实际环年份低于设计年份必须打折：" + half);
            // 未装备 / 未吸环 ⇒ 0（加成完全不兑现）
            Assert.Equal(0f, SkillBoostRules.RestraintFactor(0, design), 4);
            Assert.Equal(0f, SkillBoostRules.RestraintFactor(-5, design), 4);
            // 未声明设计年份 ⇒ 1（无牵制基线）
            Assert.Equal(1f, SkillBoostRules.RestraintFactor(100000, 0), 4);
            // 单调：实际年份越高，牵制系数不减
            float low = SkillBoostRules.RestraintFactor(50000, design);
            float mid = SkillBoostRules.RestraintFactor(150000, design);
            Assert.True(mid >= low, "牵制系数必须随实际环年份单调不减");
        }

        // ---- B7 运行期生效（C5） ----

        [Fact]
        public void B7_Effective_AppliesRestraintOnTheDelta()
        {
            int design = 300000;
            // 全兑现 ⇒ 同裸倍率
            Assert.Equal(1.5f, SkillBoostRules.EffectiveMultiplier(SkillBoostKind.Damage, 10f, design, design), 3);
            // 打折 ⇒ 1 + 0.5×factor
            float factor = SkillBoostRules.RestraintFactor(100000, design);
            Assert.Equal(1f + 0.5f * factor, SkillBoostRules.EffectiveMultiplier(SkillBoostKind.Damage, 10f, 100000, design), 4);
            // 未装备 ⇒ 1（中性）
            Assert.Equal(1f, SkillBoostRules.EffectiveMultiplier(SkillBoostKind.Damage, 10f, 0, design), 4);
            // 层数：9 分 = 3 层，打折后向下取整
            Assert.Equal(3, SkillBoostRules.EffectiveStackBonus(9f, design, design));
            int restrained = SkillBoostRules.EffectiveStackBonus(9f, 100000, design);
            Assert.True(restrained >= 0 && restrained <= 3, "牵制后层数必须在 [0,3]：" + restrained);
            Assert.Equal(0, SkillBoostRules.EffectiveStackBonus(9f, 0, design));
        }

        // ---- B9 R2 乙 分账与越界识别（boost 专款专用） ----

        [Fact]
        public void B9_OverQuotaOnlyBuysBoost_StructuralParamsCannnotUseIt()
        {
            // 结构参数只能吃「基础分 + 正常年份积分 + 代价产分」；超限额外积分只买 boost。
            var def = new SkillDefV3
            {
                SkillId = "CUST_BOOST_SPLIT",
                Kind = SkillDefKind.Active,
                Enabled = true,
                Slot = 3,
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self,
            };
            int cap = SkillForgeIntegralRules.SlotCap(3);
            def.OverAbsorbYear = (int)(cap * 1.2f);
            def.BoostKind = SkillBoostKind.Damage;
            def.BoostPoints = 200f;   // 远超超限额外积分 ⇒ 必须报越界

            SkillIntegralEstimate e = SkillForgeIntegralRules.Estimate(def);
            // 分账恒等式：结构耗分 = 总耗分 − 加成耗分（写门/审计都读这一对，禁两套口径）
            Assert.Equal(e.Cost - e.BoostCost, e.StructuralCost, 3);
            Assert.Equal(200f, e.BoostCost, 3);
            // 超限分不够买这么多 boost ⇒ BoostOverflow > 0（R2 乙 越界识别，白嫆渠道显式化）
            Assert.True(e.BoostOverflow > 0f, "boost 超过可用额度必须报越界");
            Assert.True(e.OverQuota > 0f, "超限设计年份必须真的产生超限额外积分");

            // 同一定义不填设计年份（缺省 = 槽上限）⇒ 无超限额外积分 ⇒ 全部 boost 都是越界
            var plain = new SkillDefV3
            {
                SkillId = "CUST_BOOST_NOCAP",
                Kind = SkillDefKind.Active,
                Enabled = true,
                Slot = 3,
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self,
                BoostKind = SkillBoostKind.Damage,
                BoostPoints = 10f,
            };
            SkillIntegralEstimate p = SkillForgeIntegralRules.Estimate(plain);
            Assert.Equal(0f, p.OverQuota, 3);
            // 普通积分买完结构参数后只剩很少余额 ⇒ 10 分 boost 必然越界
            Assert.True(p.BoostOverflow > 0f, "缺省设计年份下 boost 不得自送超限分");

            // 小额 boost（2 分）在超限额外积分内 ⇒ 不越界（非「一律报越界」的空锁）
            // 2026-12-22 第 5 批方案 A：超限额外分回到旧四档阶梯（20 × 13/55 ≈ 4.73 @ R=1.2）⇒ 1.2×上限买得起 2 分 boost。
            var small = new SkillDefV3
            {
                SkillId = "CUST_BOOST_SMALL",
                Kind = SkillDefKind.Active,
                Enabled = true,
                Slot = 3,
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self,
                OverAbsorbYear = (int)(cap * 1.2f),
                BoostKind = SkillBoostKind.Damage,
                BoostPoints = 2f,
            };
            Assert.Equal(0f, SkillForgeIntegralRules.Estimate(small).BoostOverflow, 3);
        }

        // ---- B8 IsActive / Describe（禁静默死字段） ----

        [Fact]
        public void B8_IsActive_And_Describe()
        {
            var def = new SkillDefV3 { SkillId = "CUST_BOOST" };
            Assert.False(SkillBoostRules.IsActive(def));
            Assert.Equal("未启用", SkillBoostRules.Describe(def));
            Assert.Equal(1f, SkillBoostRules.MultiplierOf(def), 3);

            // 选了下拉但分配 0 ⇒ 未启用（防死字段）
            def.BoostKind = SkillBoostKind.Damage;
            Assert.False(SkillBoostRules.IsActive(def));
            Assert.Equal("未启用", SkillBoostRules.Describe(def));

            def.BoostPoints = 10f;
            Assert.True(SkillBoostRules.IsActive(def));
            Assert.Equal(1.5f, SkillBoostRules.MultiplierOf(def), 3);
            string text = SkillBoostRules.Describe(def);
            Assert.Contains("伤害", text);
            Assert.Contains("1.5", text);
            Assert.Contains("10", text);

            // 层数型文案走整数层 + 分
            def.BoostKind = SkillBoostKind.Stacks;
            def.BoostPoints = 9f;
            string stacks = SkillBoostRules.Describe(def);
            Assert.Contains("层数", stacks);
            Assert.Contains("+3 层", stacks);

            // NaN 分配量不得算生效（IsActive 安全侧）
            def.BoostPoints = float.NaN;
            Assert.False(SkillBoostRules.IsActive(def));
        }
    }
}
