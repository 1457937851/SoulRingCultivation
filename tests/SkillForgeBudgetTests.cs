using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Estimate"/>/
    /// <c>Score</c> → <see cref="SkillForgeIntegralRules.QuotaBreakdown"/>/<c>SlotCap</c> 走
    /// <see cref="SkillForgeIntegralRules.QuotaValues"/>（QuotaResolver）与 SlotCapResolver；本类还直调
    /// <c>Quota</c>/<c>QuotaBreakdown</c>。写者 = SkillIntegralQuotaConfigTests / SkillForgeIntegralRulesTests /
    /// SkillForgeDesignYearRulesTests ⇒ 必须挂 StaticRuntimeState 串行。
    /// </summary>
    /// <summary>
    /// 积分片 a（2026-12-10）门面契约：<see cref="SkillForgeBudget"/> 是
    /// <see cref="SkillForgeIntegralRules"/> 的**薄壳**（C2/R4）。
    /// <para>
    /// 翻面口径（H1 两层锁）：① 拍板费率锁字面（如 damage scale 2.0 ⇒ −4 分）；
    /// ② 占位费率锁结构/方向/免费档边界/单源引用（期望值一律从 <see cref="SkillIntegralRates"/> 常量推导，
    /// 不写第二份字面量）；③ 门面字段契约（Total 可负 / Threshold 恒 0 / OverThreshold = Total&lt;0）。
    /// </para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeBudgetTests
    {
        private static SkillDefV3 Def()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            return def;
        }

        /// <summary>伤害块费率单源：免费档 1.0 起，每 step 收 perStep 分。</summary>
        private static float DamageCost(float effectiveScale)
        {
            // 伤害当量池单源：前 1.0 当量免费，之后每 1.0 当量 −4 分。
            return SkillForgeIntegralRules.DamageEquivalentCost(effectiveScale);
        }

        [Fact]
        public void Estimate_Damage_ScaleTwoIsMinusFour()
        {
            // 拍板费率锁字面：design「scale 免费档 1.0，每 0.5 −2」⇒ scale=2.0 恰好 −4 分。
            var def = Def();
            def.Payloads[0].Params["scale"] = "2";
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).EffectCost, 3);
            // 门面老字段名 Damage 仍指「效果块耗分」分量（R4 字段映射）
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).Damage, 3);
        }

        [Fact]
        public void Estimate_Damage_FreeBelowOnePoint()
        {
            // 免费档边界：scale ≤ 1.0 一分不花（含 damage 块最常用的 1.0 / 0.5）。
            var weak = Def();
            weak.Payloads[0].Params["scale"] = "1";
            Assert.Equal(0f, SkillForgeBudget.Estimate(weak).EffectCost, 3);
            var half = Def();
            half.Payloads[0].Params["scale"] = "0.5";
            Assert.Equal(0f, SkillForgeBudget.Estimate(half).EffectCost, 3);
        }

        [Fact]
        public void Estimate_Damage_RootDmgScaleLegacyPathIsCharged()
        {
            // R1：根 dmg_scale≠1（legacy 261 条现役>1）按块内 scale 同费率计，堵「隐藏了调整行却仍免费加伤」的洞。
            var def = Def();
            def.DmgScale = 2f;   // 1.5 × 2 = 3.0 ⇒ (3−1)/0.5×2 = 8
            Assert.Equal(DamageCost(3f), SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.True(SkillForgeBudget.Estimate(def).EffectCost > SkillForgeBudget.Estimate(Def()).EffectCost);
        }

        [Fact]
        public void Estimate_Damage_MultiPayloadsAddUp()
        {
            // D24（推荐 B，2026-12-17）：damage 免费档改为「技能级（同组）只发一次」——
            // 2 块 1.5 + 2.0 的有效倍率合计 3.5 ⇒ 单块 3.5 同价（旧版逐块各领免费档 = 2 + 4 = 6）。
            var def = Def(); // 1.5
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[1].Params["scale"] = "2"; // Σ = 3.5 ⇒ (3.5−1)/0.5×2 = 10
            Assert.Equal(DamageCost(3.5f), SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.Equal(10f, SkillForgeBudget.Estimate(def).EffectCost, 3);

            var single = Def();
            single.Payloads[0].Params["scale"] = "3.5";
            Assert.Equal(SkillForgeBudget.Estimate(single).EffectCost, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_StaggerAndKnockback_AreCharged()
        {
            // §2 第 2 块：削韧每 1.0 −1、击退每 2 米 −1（今 G28 不读，积分引擎补）
            var def = Def(); // 2
            def.Payloads[0].Params["stagger"] = "2";     // +2
            def.Payloads[0].Params["knockback"] = "4";   // +2
            Assert.Equal(6f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_ExecuteHpThreshold_IsChargedPerFivePercent()
        {
            // 处决线：每 5% −1（帽 0.3 = 6 分；群体帽差异化归 b 批治理线）
            // 【标准分批 a · §22 H2】判据改读 def.FinisherWindow（Enabled+Execute）——payload 侧 execute/hp_threshold
            // 两键在适配器出料时已被剥（scale 钉 1），直接写 payload 参数不再有计价语义。
            var def = Def();
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = 0.3f,
                Multiplier = 1f,   // 倍率中性 ⇒ 只测处决线面
                Execute = true
            };
            // 2（scale）+ 6（0.3/0.05）
            Assert.Equal(8f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_TargetGeometry_BiggerRadiusCostsMore()
        {
            // H5/R11：目标层半径收费（免费档 10 米，每多 5 米 −1）；range 免费。
            var small = Def();
            small.TargetParams["radius"] = "10";   // 免费档内
            Assert.Equal(0f, SkillForgeBudget.Estimate(small).Area, 3);

            var big = Def();
            big.TargetParams["radius"] = "20";     // (20−10)/5 = 2
            Assert.Equal(2f, SkillForgeBudget.Estimate(big).Area, 3);
            Assert.True(SkillForgeBudget.Estimate(big).Total < SkillForgeBudget.Estimate(small).Total);
        }

        [Fact]
        public void Estimate_TargetGeometry_LengthWidthAngleAndFreeRange()
        {
            var def = Def();
            def.TargetParams["length"] = "20";  // (20−10)/5 = 2
            def.TargetParams["width"] = "6.6";  // (6.6−2.6)/2 = 2
            def.TargetParams["angle"] = "135";  // (135−45)/45 = 2
            def.TargetParams["range"] = "8";    // C 平衡批 C4：免费档 8 米内 ⇒ 0（旧口径「射程一律免费」已退役）
            Assert.Equal(6f, SkillForgeBudget.Estimate(def).Area, 3);

            // C4：超出免费档按 (range−8)/5 × 1 计费（60 ⇒ 10.4）
            var ranged = Def();
            ranged.TargetParams["range"] = "60";
            Assert.Equal(10.4f, SkillForgeBudget.Estimate(ranged).Area, 3);
        }

        [Fact]
        public void Estimate_Charges_ExtraLayersCostThreeEach()
        {
            // C7：charges 移出免费，免费档 1 层，每多 1 层 −3
            var def = Def();
            def.Charges = 3; // (3−1)×3 = 6
            var e = SkillForgeBudget.Estimate(def);
            Assert.Equal(6f, e.Cost - e.EffectCost - e.Area, 3);
            Assert.Equal(3f, SkillForgeBudget.Estimate(new SkillDefV3 { Charges = 2 }).Cost, 3);
        }

        [Fact]
        public void Estimate_Credits_CooldownHpSpiritAndStaminaProduceIncome()
        {
            // 产分：cd 每 15 秒 +1 / 一次性血耗每 10 点 +1 / 一次性魂力每 20 点 +1 / 一次性体力每 15 点 +1
            // （计价缺口批 2026-12-15 P1=(c)：魂力/体力不再是免费项，线性无免费档）
            var def = Def();
            def.Cd = 30f;      // +2
            def.CostHp = 20f;  // +2
            def.CostSpirit = 999f;   // 999/20 = 49.95
            def.CostStamina = 15f;   // 15/15 = 1
            Assert.Equal(2f + 2f + 999f / SkillIntegralRates.SpiritCostPerPoint + 15f / SkillIntegralRates.StaminaCostPerPoint,
                SkillForgeBudget.Estimate(def).Credits, 3);
            Assert.True(SkillForgeBudget.Estimate(def).Total > SkillForgeBudget.Estimate(Def()).Total);
        }

        [Fact]
        public void Estimate_Credits_ChannelDurationAndDrain()
        {
            var def = Def();
            def.Channel.Duration = 6f;
            def.Channel.MovePolicy = "free";   // 缺省 move_policy 是 locked ⇒ 会吃 ×1.5 放大器
            def.SpiritDrainPerSec = 10f;
            Assert.Equal(14f, SkillForgeBudget.Estimate(def).Credits, 3);
        }

        [Fact]
        public void Estimate_Credits_AmplifiersMultiplyChannelIncomeOnly()
        {
            var plain = Def();
            plain.Channel.Duration = 10f;
            plain.Channel.MovePolicy = "free";
            float baseCredits = SkillForgeBudget.Estimate(plain).Credits;
            Assert.True(baseCredits > 0f);

            var locked = Def();
            locked.Channel.Duration = 10f;
            locked.Channel.MovePolicy = "locked";
            Assert.Equal(baseCredits * SkillIntegralRates.AmplifierLocked, SkillForgeBudget.Estimate(locked).Credits, 3);

            var full = Def();
            full.Channel.Duration = 10f;
            full.Channel.MovePolicy = "free";
            full.Channel.ReleaseMode = "on_complete";
            Assert.Equal(baseCredits * SkillIntegralRates.AmplifierHoldFull, SkillForgeBudget.Estimate(full).Credits, 3);

            var slow = Def();
            slow.Channel.Duration = 10f;
            slow.Channel.MovePolicy = "slow";
            Assert.Equal(baseCredits * SkillIntegralRates.AmplifierSlow, SkillForgeBudget.Estimate(slow).Credits, 3);
        }

        [Fact]
        public void Estimate_Credits_ZoneDrainIsNotAmplified()
        {
            // zone 投送没有 move_policy ⇒ 放大器不影响区域扣费产分。
            var zone = Def();
            zone.Delivery = SkillDelivery.PersistentZone;
            zone.DeliveryParams["duration"] = "10";
            zone.DeliveryParams["drain_spirit_pct"] = "2";
            float credits = SkillForgeBudget.Estimate(zone).Credits;
            // 2%/2% = 1/秒 × 10 秒 = 10
            Assert.Equal(10f, credits, 3);
        }

        [Fact]
        public void Estimate_TotalIsNeverClampedToZero()
        {
            // R4/H3：退役旧 Math.Max(0) clamp —— 剩余积分可负（欠配额 = 黄字仅参考）。
            var def = Def();
            def.Payloads[0].Params["scale"] = "60"; // 巨大耗分
            var e = SkillForgeBudget.Estimate(def);
            Assert.True(e.Total < 0f);
            Assert.True(e.OverThreshold);
            Assert.False(SkillForgeBudget.Estimate(Def()).OverThreshold);
        }

        [Fact]
        public void Estimate_ThresholdIsRetiredToZero()
        {
            Assert.Equal(0f, SkillForgeBudget.Estimate(Def()).Threshold);
            Assert.Equal(0f, SkillForgeBudget.DefaultThreshold);
        }

        [Fact]
        public void Estimate_TotalEqualsQuotaPlusCreditsMinusCost()
        {
            // 单源引用锁：Total 恒等于三分量的组合（禁用任何形式再 clamp）。
            var def = Def();
            def.Cd = 30f;
            def.TargetParams["radius"] = "20";
            var e = SkillForgeBudget.Estimate(def);
            Assert.Equal(e.Quota + e.Credits - e.Cost, e.Total, 3);
            Assert.Equal(SkillForgeIntegralRules.Quota(def.Slot, 0), e.Quota, 3);
        }

        [Fact]
        public void Score_ReturnsRemainingIntegral_AndNullForNull()
        {
            var def = Def();
            Assert.Equal(SkillForgeBudget.Estimate(def).Total, SkillForgeBudget.Score(def).Value, 3);
            Assert.Null(SkillForgeBudget.Score(null));
        }

        [Fact]
        public void Describe_SaysRemainingIntegral_NotPowerMinusCost()
        {
            string s = SkillForgeBudget.Describe(SkillForgeBudget.Estimate(Def()));
            Assert.Contains("剩余积分", s);
            Assert.Contains("额度", s);
            Assert.Contains("产分", s);
            Assert.Contains("耗分", s);
            Assert.DoesNotContain("净分", s);
            Assert.DoesNotContain("阈值", s);
        }

        [Fact]
        public void Describe_NegativeTotal_SaysSaveBlocked()
        {
            var def = Def();
            def.Payloads[0].Params["scale"] = "60";
            string s = SkillForgeBudget.Describe(SkillForgeBudget.Estimate(def));
            // [规格同步 · 2026-12-23 积分硬上限] 旧「仅参考不影响施放」口径作废：负分 = 余额不足 ⇒ 保存将被拦截。
            Assert.Contains("余额不足", s);
            Assert.Contains("保存将被拦截", s);
            Assert.DoesNotContain("仅参考", s);
            Assert.DoesNotContain("不影响施放", s);
        }

        [Fact]
        public void Describe_Null_ReturnsEmpty()
        {
            Assert.Equal("", SkillForgeBudget.Describe(null));
        }

        [Fact]
        public void Estimate_Null_ReturnsZeroedEstimate()
        {
            var e = SkillForgeBudget.Estimate(null);
            Assert.Equal(0f, e.Total);
            Assert.Equal(0f, e.Cost);
            Assert.False(e.OverThreshold);
        }

        // ============================================================================================
        // 额度模型（provisional 结构，R6：占位非零 + 锁结构不锁量级）
        // ============================================================================================

        [Fact]
        public void Quota_IsNonZero_AndGrowsWithRingYear()
        {
            // chicken-egg 裁决：占位=0 禁止（全 0 ⇒ 收入只剩代价产分 ⇒ 官方技负分洪水）。
            Assert.True(SkillIntegralRates.BasicScore > 0f);
            Assert.True(SkillIntegralRates.NormalYearQuotaBase > 0f);
            Assert.True(SkillIntegralRates.OverQuotaBase > 0f);

            float low = SkillForgeIntegralRules.Quota(1, 0);
            float high = SkillForgeIntegralRules.Quota(9, 0);
            Assert.True(high > low, "九环槽的年份额度必须高于一环");
        }

        [Fact]
        public void Quota_NineRings_IsInYearQuotaBand()
        {
            // 2026-12-22 年份额度改造（尘拍板「年份 = 额度」）：9 环额度 = 8 + 6.5 × T(1500000) ≈ **40.47**（旧 20 + 3.4 = 23.4）。
            // 本锁改守新量级带（不锁字面）：9 环额度必须落在 35~45。
            float q9 = SkillForgeIntegralRules.Quota(9, 0);
            Assert.InRange(q9, 35f, 45f);
        }

        [Fact]
        public void Quota_OverLimitIsZero_WhenRatioNotAboveOne()
        {
            // 锁结构：R ≤ 1 ⇒ 超限额外积分恰为 0（设计年份 = 槽上限 ⇒ 无超限）。
            float b, y, o;
            SkillForgeIntegralRules.QuotaBreakdown(3, 0, out b, out y, out o);
            Assert.Equal(0f, o);
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(1f));
            Assert.Equal(0f, SkillIntegralRates.OverQuotaWeight(0.9f));
        }

        [Fact]
        public void Quota_OverLimitIsMonotonicInRatio()
        {
            // 锁方向：溢出越多（震荡致死风险越高）额外积分越多，且封顶权重 ≤ 1。
            float w13 = SkillIntegralRates.OverQuotaWeight(1.2f);
            float w21 = SkillIntegralRates.OverQuotaWeight(1.5f);
            float w31 = SkillIntegralRates.OverQuotaWeight(1.8f);
            float w55 = SkillIntegralRates.OverQuotaWeight(2.0f);
            Assert.True(w13 > 0f && w13 < w21);
            Assert.True(w21 < w31);
            Assert.True(w31 < w55);
            Assert.Equal(1f, w55, 3);
        }

        [Fact]
        public void Quota_OverLimitCannotBuyStructuralParameters()
        {
            // R2 乙（尘拍）：超限额外积分专款专用——只能分配给加成项 boost_points。
            float over = SkillIntegralRates.OverQuotaBase; // 满权重一档
            Assert.Equal(0f, SkillForgeIntegralRules.OverQuotaOverflow(over * 0.5f, over));
            Assert.Equal(0f, SkillForgeIntegralRules.OverQuotaOverflow(over, over));
            Assert.Equal(over * 0.5f, SkillForgeIntegralRules.OverQuotaOverflow(over * 1.5f, over), 3);
            // 无超限分 ⇒ 一点加成项也买不起
            Assert.Equal(5f, SkillForgeIntegralRules.OverQuotaOverflow(5f, 0f), 3);
        }

        // ============================================================================================
        // 11 块耗分（方向 + 免费档边界；费率单源表驱动）
        // ============================================================================================

        [Fact]
        public void Estimate_ApplyBuff_ChargesByDenominator()
        {
            var weak = new SkillDefV3 { DmgScale = 1f };
            weak.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            weak.Payloads[0].Params["stat"] = "damage_pct";
            weak.Payloads[0].Params["value"] = "10";
            weak.Payloads[0].Params["duration"] = "2";
            // 10×2/20 = 1
            Assert.Equal(1f, SkillForgeBudget.Estimate(weak).EffectCost, 3);

            var strong = new SkillDefV3 { DmgScale = 1f };
            strong.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            strong.Payloads[0].Params["stat"] = "damage_pct";
            strong.Payloads[0].Params["value"] = "20";
            strong.Payloads[0].Params["duration"] = "2";
            Assert.True(SkillForgeBudget.Estimate(strong).EffectCost > SkillForgeBudget.Estimate(weak).EffectCost);
        }

        [Fact]
        public void Estimate_ApplyBuff_SingularityFreeStats()
        {
            // 选择器类（damage_convert_type）无数值 ⇒ 免费（配对 pct 另计）。
            var def = new SkillDefV3 { DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "damage_convert_type";
            def.Payloads[0].Params["value"] = "2";
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_ApplyDebuff_ControlCostsPerSecond_DrDoesNotDiscount()
        {
            var stun = new SkillDefV3 { DmgScale = 1f };
            stun.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff });
            stun.Payloads[0].Params["stat"] = "stun";
            stun.Payloads[0].Params["duration"] = "2";
            // 2 秒 × 4/秒 = 8（DR 不打折）
            Assert.Equal(8f, SkillForgeBudget.Estimate(stun).EffectCost, 3);
        }

        [Fact]
        public void Estimate_Dot_ChargesTotalMultiplier()
        {
            var def = new SkillDefV3 { DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            def.Payloads[0].Params["scale"] = "0.5";
            def.Payloads[0].Params["duration"] = "4";
            def.Payloads[0].Params["interval"] = "1";
            // 2026-12-22 伤害当量池：0.5×4 跳 = 2 × 0.9（DOT 九折）= 1.8 当量 ⇒ (1.8−1)×4 = 3.2 分（旧 8 分）。
            Assert.Equal(3.2f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_Dot_MissingDurationFallsBackToSixtySeconds()
        {
            // M12：duration 未写/≤0 ⇒ 按 60 秒折算（不再是「1 跳」的旧低估）。
            var def = new SkillDefV3 { DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            def.Payloads[0].Params["scale"] = "1";
            // 2026-12-22 伤害当量池：DOT 每跳倍率×跳数×0.9 ⇒ D = 60×0.9 = 54 ⇒ (54−1)×4 = 212。
            Assert.Equal(212f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_Heal_ChargesByResourceTable()
        {
            var spirit = new SkillDefV3 { DmgScale = 1f };
            spirit.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource });
            spirit.Payloads[0].Params["resource"] = "spirit";
            spirit.Payloads[0].Params["amount"] = "10";   // 10/5 = 2
            Assert.Equal(2f, SkillForgeBudget.Estimate(spirit).EffectCost, 3);

            var hp = new SkillDefV3 { DmgScale = 1f };
            hp.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource });
            hp.Payloads[0].Params["resource"] = "hp";
            hp.Payloads[0].Params["amount"] = "60";       // 60/30 = 2
            Assert.Equal(2f, SkillForgeBudget.Estimate(hp).EffectCost, 3);
        }

        [Fact]
        public void Estimate_Cleanse_CapsAtScopeCeiling()
        {
            var def = new SkillDefV3 { DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Cleanse });
            def.Payloads[0].Params["count"] = "9";
            // 2026-12-22 第 3 批：cleanse 参数键是 `type`（cleanse:type=all，SkillPrimitivePlan.CleanseScope 同源）；
            // 旧写法 `scope` 不存在该键上，改读 `type` 后 all 封顶 −3 才真正生效。
            def.Payloads[0].Params["type"] = "all";      // 封顶 −3
            Assert.Equal(3f, SkillForgeBudget.Estimate(def).EffectCost, 3);
            def.Payloads[0].Params["type"] = "control"; // 其它封顶 −2
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Estimate_PassiveContainer_IsPriced()
        {
            // 被动平衡批 3a：H8「免费容器」退役 —— 被动属性行按 PassiveEffectRates 计耗分
            // （damage_pct 费率 1.0/单位，常驻权重 1.0）⇒ 10 ⇒ EffectCost 10。
            var def = new SkillDefV3 { Kind = SkillDefKind.Passive };
            def.PassiveEffects["damage_pct"] = "10";
            Assert.Equal(10f, SkillForgeBudget.Estimate(def).EffectCost, 3);

            // 引擎级三强制（同批）：被动不吃产分/几何/触发/根层/加成，Cost 只有效果行一个分量。
            var rich = new SkillDefV3 { Kind = SkillDefKind.Passive, Cd = 15f, CostHp = 10f };
            rich.OverAbsorbYear = 999;                       // 设计年份（+20 超限通路）对被动必须无效
            rich.BoostKind = SkillBoostKind.Damage;
            rich.BoostPoints = 10f;                          // 加成项对被动必须无效
            rich.PassiveEffects["damage_pct"] = "10";
            SkillDefBudgetEstimate est = SkillForgeBudget.Estimate(rich);
            Assert.Equal(0f, est.Credits, 3);        // cd / cost_hp 对被动是幻影产分
            Assert.Equal(0f, est.Area, 3);           // 几何 + 投送参数 + 半径全 0
            Assert.Equal(0f, est.BoostCost, 3);      // 引擎级封加成项
            Assert.Equal(0f, est.OverQuota, 3);      // 引擎级封设计年份（额度只剩 base + 正常年份）
            Assert.Equal(est.Damage, est.Cost, 3);   // Cost 只有效果行一个分量 ⇒ 触发/根层也必为 0
            // 2026-12-22 年份额度改造：槽 1 额度 21.0683 → **20.6882**（8 + 6.5×T(423)）⇒ Total 11.0683 → **10.6882**。
            Assert.Equal(10.6882f, est.Total, 3);
        }

        // ============================================================================================
        // 源码锁：门面不得再持有费率/公式（唯一计价源在引擎文件）
        // ============================================================================================

        [Fact]
        public void Source_Facade_HasNoPricingMath()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeBudget.cs"));
            Assert.DoesNotContain("Math.Max(0f", src);            // 退役的 clamp
            Assert.DoesNotContain("dmgScaleSum", src);            // 退役的伤害求和
            Assert.DoesNotContain("CostSpirit", src);             // 退役的成本折减
            Assert.DoesNotContain("BudgetHitAnchor", src);        // 退役的等价分锚
            Assert.Contains("SkillForgeIntegralRules.Estimate", src); // 唯一计价源
        }

        [Fact]
        public void Source_IntegralEngine_IsTheOnlyRateSource()
        {
            string engine = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillForgeIntegralRules.cs"));
            Assert.Contains("public const float CdSecondsPerPoint", engine);
            Assert.Contains("SkillIntegralRates.Text", ReadSource("src", "Core", "ForgeFieldMetaTable.cs"));
        }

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
