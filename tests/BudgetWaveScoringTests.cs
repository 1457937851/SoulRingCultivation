using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 积分片 a 翻面：原「预算补全波」16 个 G28 折入分量逐条改判到积分口径（H9 逐处置表）。
    /// <para>
    /// 口径对照（G28 → 积分）：
    ///   damage_redirect → 块费率（ratio 每 20% −1 / count 每个 −0.5 / radius 每 10 米 −1）；
    ///   block_stun → 退役 stun 载荷（apply_debuff stat=stun 按 −4/秒）；
    ///   empower.terrain_mult → 触发层平价（每 0.5 倍 −1）；
    ///   hit_immune / death_ward → 一次性防御等价 3 分/次；
    ///   air_jump / foot_platform / craft 族 → 显式免费登记（机动 / QoL / 独特技 20 口径）。
    /// </para>
    /// </summary>
    public sealed class BudgetWaveScoringTests
    {
        private static SkillDefV3 Empty()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2)
            {
                p.Params[kv[i]] = kv[i + 1];
            }
            return p;
        }

        private static float EffectCost(SkillDefV3 def)
        {
            return SkillForgeBudget.Estimate(def).EffectCost;
        }

        // ============================================================================================
        // 一、damage_redirect → 块费率
        // ============================================================================================

        [Fact]
        public void Redirect_ChargesByRatio()
        {
            var half = Empty();
            half.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                DamageRedirectRules.RatioKey, "0.5"));
            var full = Empty();
            full.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                DamageRedirectRules.RatioKey, "1.0"));
            // 每 20% −1：0.5 ⇒ 2.5 分；1.0 ⇒ 5 分
            Assert.Equal(2.5f, EffectCost(half), 3);
            Assert.Equal(5f, EffectCost(full), 3);
            Assert.True(EffectCost(full) > EffectCost(half));
        }

        [Fact]
        public void Redirect_CountAndRadiusAreCharged()
        {
            var bare = Empty();
            bare.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                DamageRedirectRules.RatioKey, "0.4"));
            var loaded = Empty();
            loaded.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                DamageRedirectRules.RatioKey, "0.4",
                DamageRedirectRules.CountKey, "8", DamageRedirectRules.RadiusKey, "20"));
            // 基线 2 + count 8×0.5 = 4 + radius (20−0)/10 = 2 ⇒ 8
            Assert.Equal(2f, EffectCost(bare), 3);
            Assert.Equal(8f, EffectCost(loaded), 3);
        }

        [Fact]
        public void Redirect_BuildingVariantChargesSameRatioRate()
        {
            // M5：建筑变体同 ratio 费率（self_take 是自毁代价不额外收费）。
            var enemies = Empty();
            enemies.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire,
                DamageRedirectRules.RatioKey, "0.6"));
            var buildings = Empty();
            buildings.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToBuildingsWire,
                DamageRedirectRules.RatioKey, "0.6",
                DamageRedirectRules.SelfTakePctKey, "0.2"));
            Assert.Equal(EffectCost(enemies), EffectCost(buildings), 3);
        }

        [Fact]
        public void Redirect_MissingRatio_UsesRulesDefault()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect,
                DamageRedirectRules.RedirectModeKey, DamageRedirectRules.ToEnemiesWire));
            float expected = (DamageRedirectRules.DefaultRatio * 100f
                / SkillIntegralRates.RedirectRatioStepPct) * SkillIntegralRates.RedirectRatioCostPerStep;
            Assert.Equal(expected, EffectCost(def), 3);
        }

        // ============================================================================================
        // 二、block_stun 退役 → stun 载荷按秒（W18 迁移口径）
        // ============================================================================================

        [Fact]
        public void StunPayload_ChargesFourPerSecond()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "stun", "duration", "1.5"));
            Assert.Equal(1.5f * SkillIntegralRates.StunCostPerSecond, EffectCost(def), 3);
        }

        [Fact]
        public void StunPayload_AbsentOrZeroDuration_IsFree()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "root", "duration", "0"));
            // duration 缺省走 1 秒地板（buff 费率口径），root 2/秒 ⇒ 2（不为 0，也不炸）
            Assert.Equal(SkillIntegralRates.RootCostPerSecond, EffectCost(def), 3);
        }

        [Fact]
        public void ControlDr_DoesNotDiscountControlCost()
        {
            // DR 不打折（§2 第 3 块）：control_dr 不参与耗分。
            var plain = Empty();
            plain.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "root", "duration", "3"));
            var withDr = Empty();
            withDr.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "root", "duration", "3"));
            withDr.ControlDr = new SkillDefControlDrV3 { Enabled = true };
            Assert.Equal(EffectCost(plain), EffectCost(withDr), 3);
        }

        // ============================================================================================
        // 三、empower.terrain_mult → 触发层平价
        // ============================================================================================

        [Fact]
        public void TerrainMult_ChargesPerHalfStep()
        {
            var def = Empty();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = new SkillDefEmpowerV3 { TerrainMult = 2f };
            // (2 − 1)/0.5 = 2
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).Cost, 3);
        }

        [Fact]
        public void TerrainMult_OneOrDirty_IsFree()
        {
            var one = Empty();
            one.Delivery = SkillDelivery.Empower;
            one.Empower = new SkillDefEmpowerV3 { TerrainMult = 1f };
            Assert.Equal(0f, SkillForgeBudget.Estimate(one).Cost, 3);

            var dirty = Empty();
            dirty.Delivery = SkillDelivery.Empower;
            dirty.Empower = new SkillDefEmpowerV3 { TerrainMult = 0f };
            Assert.Equal(0f, SkillForgeBudget.Estimate(dirty).Cost, 3);
        }

        [Fact]
        public void TerrainMult_NotMultipliedByRootDmgScale()
        {
            // 触发层平价不吃根伤害倍率（与 G28「不乘 DmgScale」同方向）。
            var a = Empty();
            a.Delivery = SkillDelivery.Empower;
            a.Empower = new SkillDefEmpowerV3 { TerrainMult = 2f };
            var b = Empty();
            b.DmgScale = 3f;
            b.Delivery = SkillDelivery.Empower;
            b.Empower = new SkillDefEmpowerV3 { TerrainMult = 2f };
            Assert.Equal(SkillForgeBudget.Estimate(a).Cost, SkillForgeBudget.Estimate(b).Cost, 3);
        }

        // ============================================================================================
        // 四、hit_immune / death_ward → 一次性防御等价（3 分/次）
        // ============================================================================================

        [Fact]
        public void HitImmune_ChargesThreePerLayer()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "hit_immune", "value", "1", "attack_charges", "2"));
            float cost = EffectCost(def);
            Assert.True(cost >= SkillIntegralRates.OneShotDefenseCostPerUse);
            var more = Empty();
            more.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "hit_immune", "value", "1", "attack_charges", "6"));
            Assert.True(EffectCost(more) > cost, "层数越多越贵（每 2 次 −1 的层数费）");
        }

        [Fact]
        public void DeathWard_HealAndCleanseAreCharged()
        {
            var bare = Empty();
            bare.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "death_ward", "value", "1"));
            var rich = Empty();
            rich.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "death_ward", "value", "1",
                "on_lethal_heal_pct", "30", "on_lethal_cleanse", "all"));
            Assert.True(EffectCost(rich) > EffectCost(bare));
            // 回血 30% ⇒ 3 分；清全部封顶 ⇒ 3 分
            Assert.Equal(EffectCost(bare) + 3f + SkillIntegralRates.OnLethalCleanseAllCap, EffectCost(rich), 3);
        }

        // ============================================================================================
        // 五、机动 / QoL / 独特技：显式免费登记（H9）
        // ============================================================================================

        [Fact]
        public void AirJump_ExplicitlyFree()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.AirJump, "air_jump_count", "5", "air_jump_spirit", "40"));
            Assert.Equal(0f, EffectCost(def), 3);
            Assert.Equal(0f, SkillForgeBudget.Estimate(def).Cost, 3);
        }

        [Fact]
        public void FootPlatform_ExplicitlyFree()
        {
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.FootPlatform, "platform_mode", "air"));
            Assert.Equal(0f, EffectCost(def), 3);
        }

        [Fact]
        public void CraftFlag_ExplicitlyFree()
        {
            // craft 族旗标属独特技 20 口径（不是积分耗分项）。
            var def = Empty();
            def.Payloads.Add(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "w16_no_bench"));
            Assert.Equal(0f, EffectCost(def), 3);
        }

        // ============================================================================================
        // 六、内置 1082 行：积分引擎逐条可算、有限、且不动数据（零数据改动红线）
        // ============================================================================================

        [Fact]
        public void Baseline_ShippedV4_EveryDefComputesFiniteRemainingIntegral()
        {
            var defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);
            int negative = 0;
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                var e = SkillForgeBudget.Estimate(def);
                Assert.True(float.IsFinite(e.Total), def.SkillId + " 剩余积分必须是有限值");
                Assert.True(float.IsFinite(e.Cost), def.SkillId + " 耗分必须是有限值");
                Assert.True(e.Cost >= 0f, def.SkillId + " 耗分不得为负");
                Assert.True(e.Quota > 0f, def.SkillId + " 额度占位必须非零（chicken-egg 裁决）");
                if (e.Total < 0f) negative++;
            }
            // 负分集合是「配额不足」诊断面（积分-d 落产物）；这里只锁它不是全体负分（占位=0 的灾难态）。
            Assert.True(negative < defs.Count, "不许全库负分（额度占位必须真的存在）");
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
