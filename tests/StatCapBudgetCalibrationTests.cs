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
    // v3.2 前置校准单：StatCapTable 估值表推导链锁 + 预算分对抗校准（排序锁）
    //
    // A 区：每值一条论证测试——输入口径（仓库公式 + 原版常数 + 官方常驻被动 CSV 真源）→ 推导 → 等于表值。
    //       点数池/兑换率/比例期望从 SoulGrowthRules 单源动态派生（DefaultRatiosFor / DimsFor /
    //       Default*PerPoint / DefaultNoParryBlockMultiplier），不手抄第二份数字：比例/兑换率再调时
    //       期望自动跟随，表值（人工常量，设计稿 §2 铁律）脱节即红提醒重标（尘 2026-12-02 拍板两层方案）。
    //       官方常驻被动贡献经 PassiveEngine.Compute 单源公式（真实 CSV 行 → 年份倍率 ×1.0 →
    //       同槽 0.7 衰减 → 34 槽聚合），锁住「数据表 → 引擎 → 表值」全链，数据表改名/删行即红。
    //       「强 → 分高」排序意图与表值一致性的端内实测（强弱排序实测 vs 预算分排序）本单不做，
    //       归尘新回归窗口（验收清单见施工简报）。
    // C 区：≥8 个极端定义样本的预算分排序锁（逐对断言），守护 §2.4 校准后的排序不变式。
    // ============================================================================================
    public sealed class StatCapBudgetCalibrationTests
    {
        // ---------- A 区：估值表推导链 ----------

        [Fact]
        public void Cap_Armor_MatchesComposedDerivation()
        {
            // 口径：武魂护甲单件（W11/12/13，cfg 默认 4 + 0.5×Lv + 1.5×环，SkillSystem.cs:3374 消费点）
            //   + 原版火金满级头/腿 44+44 + WeaponArmor 池护甲 + W12 官方常驻被动（ArmorFlat/ArmorPct 通道）。
            float piece = StatCapTable.SoulArmorPieceBase
                + StatCapTable.SoulArmorPiecePerLevel * StatCapTable.CalibrationLevel
                + StatCapTable.SoulArmorPiecePerRing * StatCapTable.CalibrationRings;
            Assert.Equal(67f, piece, 3); // 4 + 49.5 + 13.5（设计文档 0.5.0 实测 Lv.62 胸甲 47 = 4+31+12 同式）

            float expectedPoolArmor = ExpectedPoolDimension(SoulGrowthTemplate.WeaponArmor, SoulGrowthDim.Armor);
            float poolArmor = SoulGrowthRules.ComputeForTemplate(
                SoulGrowthTemplate.WeaponArmor, StatCapTable.CalibrationLevel, new SoulGrowthConfig()).ArmorFlat;
            Assert.Equal(expectedPoolArmor, poolArmor, 3); // 当前派生：10×(1+0.02×99)=29.8 × (1/10) × 5 = 14.9（5:3:1:1 甲占 1/10）

            // 官方常驻被动（W12 build）：P01 铁鳞重甲 armor_pct=8/armor_flat=3
            //   + P03 减伤成长 armor_flat=2×0.7（ArmorFlat 同槽第 2 次 ×TypeDiminish 0.7）
            var passive = CalibrationPassiveAggregate("W12_P01", "W12_P03");
            Assert.Equal(4.4f, passive.ArmorFlat, 3); // 3 + 2×0.7
            Assert.Equal(8f, passive.ArmorPct, 3);    // 8（armor_pct 仅 P01 一条，rank 0）

            // GetBodyArmor 通道（CombatPipeline.ComputeBodyArmor）：(装备侧 + ArmorFlat 通道) × (1 + ArmorPct/100)
            float composed = CombatPipeline.ComputeBodyArmor(
                piece + StatCapTable.VanillaFlametalQ4HelmetArmor + StatCapTable.VanillaFlametalQ4GreavesArmor,
                poolArmor + passive.ArmorFlat,
                passive.ArmorPct);
            // 独立派生核对：装备侧 155 + 池 14.9 + 被动 4.4 = 174.3 × 1.08 = 188.244（2026-12-19 重标定）
            Assert.Equal((piece + StatCapTable.VanillaFlametalQ4HelmetArmor + StatCapTable.VanillaFlametalQ4GreavesArmor
                    + expectedPoolArmor + passive.ArmorFlat) * (1f + passive.ArmorPct / 100f), composed, 3);
            Assert.Equal(StatCapTable.Armor, RoundCap(composed), 3); // → 188
        }

        [Fact]
        public void Cap_BlockPower_MatchesComposedDerivation()
        {
            // 口径：W18 盾 build 峰值——魂盾 m_blockPower 124.4 × 无弹反塔盾底座系数 1.5 = 186.6
            //   （原版格挡通道）+ WeaponShield 池格挡 183.3846（比例 5:4:2:2、裁决⑥ 兑换率 8→40）
            //   + W18 官方常驻被动 27（BlockValueFlat 独立通道，参数契约 §8.5 ①）。
            float soulShield = ArchetypeRules.ShieldBlockPower(
                StatCapTable.CalibrationLevel, StatCapTable.CalibrationRings);
            Assert.Equal(124.4f, soulShield, 3); // 20 + 0.6×99 + 5×9

            // 兑换率单源（裁决⑥ 8→40）：cfg 默认必须取 SoulGrowthRules.DefaultBlockPerPoint，禁第二份数字；
            //   兑换率若被改，期望随之变 → 表值脱节即红（人工常量关口仍锁住当前 40 口径）。
            var growthConfig = new SoulGrowthConfig();
            Assert.Equal(SoulGrowthRules.DefaultBlockPerPoint, growthConfig.BlockPerPoint, 3);
            float expectedPoolBlock = ExpectedPoolDimension(SoulGrowthTemplate.WeaponShield, SoulGrowthDim.BlockValue);
            float poolBlock = SoulGrowthRules.ComputeForTemplate(
                SoulGrowthTemplate.WeaponShield, StatCapTable.CalibrationLevel, growthConfig).BlockValueFlat;
            Assert.Equal(expectedPoolBlock, poolBlock, 3); // 当前派生：29.8 × (2/13) × 40 = 183.3846（5:4:2:2 格挡占 2/13）

            // 官方常驻被动（W18 build）：P01 格挡值强化 block_value=20
            //   + P08 真身盾域 block_value=10×0.7（BlockValue 同槽第 2 次 ×0.7）
            var passive = CalibrationPassiveAggregate("W18_P01", "W18_P08");
            Assert.Equal(27f, passive.BlockValue, 3); // 20 + 10×0.7

            // 底座系数单源锁（裁决②）：无弹反塔盾底座（tier3 骨塔盾）×1.5 只乘 m_blockPower，
            //   弹反底座（tier0 木盾）恒 ×1.0——池/被动走 BlockValueFlat 不吃底座系数。
            Assert.False(SoulGrowthRules.ShieldBaseIsParry(3)); // tier3 骨塔盾 = 无弹反底座
            float shieldBase = soulShield * SoulGrowthRules.ShieldBlockMultiplierFor(
                3, SoulGrowthRules.DefaultNoParryBlockMultiplier);
            Assert.Equal(soulShield * SoulGrowthRules.DefaultNoParryBlockMultiplier, shieldBase, 3); // 当前 124.4 × 1.5 = 186.6

            float composed = shieldBase + poolBlock + passive.BlockValue;
            Assert.Equal(soulShield * SoulGrowthRules.DefaultNoParryBlockMultiplier + expectedPoolBlock + passive.BlockValue,
                composed, 3); // 当前 186.6 + 183.3846 + 27 = 396.9846
            Assert.Equal(StatCapTable.BlockPower, RoundCap(composed), 3); // → 397

            // 弹反底座路径论证锁：底座系数 ×1.0 → 124.4 + 183.3846 + 27 = 334.7846 < 397——
            //   弹反强度已给在弹反维（0.05/点写 m_timedBlockBonus，与本表格挡维不同通道），峰值取无弹反底座。
            Assert.True(SoulGrowthRules.ShieldBaseIsParry(0)); // tier0 木盾 = 弹反底座
            float parryPath = soulShield * SoulGrowthRules.ShieldBlockMultiplierFor(
                0, SoulGrowthRules.DefaultNoParryBlockMultiplier) + poolBlock + passive.BlockValue;
            Assert.Equal(soulShield * SoulGrowthRules.ParryBaseBlockMultiplier + expectedPoolBlock + passive.BlockValue,
                parryPath, 3); // 当前 334.7846
            Assert.True(composed > parryPath, "无弹反塔盾底座（×1.5 系数）应为格挡峰值路径");

            // 同槽共存论证锁：塔盾与魂盾同为副手槽不可共存。非 W18 路径 = 塔盾 152
            //   + WeaponArmor 模板无格挡维（0）+ W12_P04 被动 15 = 167，低于 W18 路径 397——峰值取 W18 build。
            var altPassive = CalibrationPassiveAggregate("W12_P04");
            Assert.Equal(15f, altPassive.BlockValue, 3); // 数据表锁：W12_P04 block_value=15
            float altShield = StatCapTable.VanillaFlametalTowerShieldQ4Block + altPassive.BlockValue;
            Assert.Equal(StatCapTable.VanillaFlametalTowerShieldQ4Block + 15f, altShield, 3); // 152 + 15 = 167
            Assert.True(composed > altShield, "W18 build（魂盾+池+被动）应为格挡峰值路径");

            // 塔盾升级算术锁：q1 140 每级 +4 → q4 = 140 + 4×3 = 152（wiki 1.0.21；非 140+3×6=158）
            Assert.Equal(152f, StatCapTable.VanillaFlametalTowerShieldQ4Block, 3);
        }

        [Fact]
        public void Cap_MaxHp_MatchesComposedDerivation()
        {
            // 口径：原版基线 25 + 深北顶级三生命食物 325 + WeaponArmor 池生命（MaxHpFlat 通道）
            //   + W12 官方常驻被动（HpMaxPct 先乘、HpMaxFlat 后加）。
            float vanillaMaxHp = StatCapTable.VanillaBaseHp + StatCapTable.VanillaDeepNorthTop3FoodHp;
            Assert.Equal(350f, vanillaMaxHp, 3);

            float expectedPoolHp = ExpectedPoolDimension(SoulGrowthTemplate.WeaponArmor, SoulGrowthDim.Hp);
            float poolHp = SoulGrowthRules.ComputeForTemplate(
                SoulGrowthTemplate.WeaponArmor, StatCapTable.CalibrationLevel, new SoulGrowthConfig()).MaxHpFlat;
            Assert.Equal(expectedPoolHp, poolHp, 3); // 当前派生：29.8 × (5/10) × 10 = 149（5:3:1:1 血占 5/10）

            // 官方常驻被动（W12 build）：P02 生命成长 hp_max_pct=6/hp_max_flat=15
            //   + P08 真身胸铠 hp_max_pct=2×0.7（HpMaxPct 同槽第 2 次 ×0.7）
            var passive = CalibrationPassiveAggregate("W12_P02", "W12_P08");
            Assert.Equal(7.4f, passive.HpMaxPct, 3);  // 6 + 2×0.7
            Assert.Equal(15f, passive.HpMaxFlat, 3);  // 15（hp_max_flat 仅 P02 一条，rank 0）

            // ComputePlayerMaxHealth：vanilla×(1+pct/100) 先乘 + (池+被动 flat) 后加（MonsterYear.cs 消费点）
            float composed = CombatPipeline.ComputePlayerMaxHealth(
                vanillaMaxHp, 0f, passive.HpMaxPct, poolHp + passive.HpMaxFlat);
            Assert.Equal(vanillaMaxHp * (1f + passive.HpMaxPct / 100f) + expectedPoolHp + passive.HpMaxFlat, composed, 3);
            // 当前 350×1.074 + 164 = 539.9（2026-12-19 重标定）
            Assert.Equal(StatCapTable.MaxHp, RoundCap(composed), 3); // → 540
        }

        [Fact]
        public void Cap_CurHp_EqualsMaxHpPeak()
        {
            // 当前生命峰值 = 最大生命（战斗中递减，残血自爆流基数只会更低——预算按峰值口径即 MaxHp）。
            Assert.Equal(StatCapTable.MaxHp, StatCapTable.CurHp);
        }

        [Fact]
        public void Cap_Spirit_MatchesComposedDerivation()
        {
            // 口径：等级基线 × W07/W08 弓弩专享 1.3（先乘基线）+ WeaponBow 池魂力（Flat 后加，SpiritMax getter 口径）
            //   + W07 官方常驻被动 spirit_max=5（SpiritMaxFlat 通道后加）。
            float baseMax = SpiritRules.BaseMax(StatCapTable.CalibrationLevel);
            Assert.Equal(327.5f, baseMax, 3); // 80 + 2.5×99

            float soulBase = SpiritRules.ApplySoulMaxBonus(baseMax, "W07");
            Assert.Equal(425.75f, soulBase, 3); // 327.5 × 1.3（BowCrossbowMaxMultiplier）

            float expectedPoolSpirit = ExpectedPoolDimension(SoulGrowthTemplate.WeaponBow, SoulGrowthDim.SpiritMax);
            float poolSpirit = SoulGrowthRules.ComputeForTemplate(
                SoulGrowthTemplate.WeaponBow, StatCapTable.CalibrationLevel, new SoulGrowthConfig()).SpiritMaxFlat;
            Assert.Equal(expectedPoolSpirit, poolSpirit, 3); // 当前派生：29.8 × (9/20) × 4 = 53.64

            var passive = CalibrationPassiveAggregate("W07_P04");
            Assert.Equal(5f, passive.SpiritMax, 3); // 魂力效率 spirit_max=5（W07 唯一 spirit_max 被动）

            float composed = soulBase + poolSpirit + passive.SpiritMax;
            Assert.Equal(soulBase + expectedPoolSpirit + passive.SpiritMax, composed, 3); // 当前 484.39
            Assert.Equal(StatCapTable.Spirit, RoundCap(composed), 3); // → 484

            // 备选口径论证锁：W10 法杖（无弓弩 1.3 倍率）池 83.44 + 被动 22（P02 15 + P07 真身 10×0.7）
            //   = 432.94，低于 W07 口径——表值取峰值。
            float expectedW10Pool = ExpectedPoolDimension(SoulGrowthTemplate.WeaponStaff, SoulGrowthDim.SpiritMax);
            float w10Pool = SoulGrowthRules.ComputeForTemplate(
                SoulGrowthTemplate.WeaponStaff, StatCapTable.CalibrationLevel, new SoulGrowthConfig()).SpiritMaxFlat;
            Assert.Equal(expectedW10Pool, w10Pool, 3); // 当前派生：29.8 × (7/10) × 4 = 83.44
            var w10Passive = CalibrationPassiveAggregate("W10_P02", "W10_P07");
            Assert.Equal(22f, w10Passive.SpiritMax, 3); // 15 + 10×0.7
            float w10Composed = baseMax + w10Pool + w10Passive.SpiritMax;
            Assert.Equal(baseMax + expectedW10Pool + w10Passive.SpiritMax, w10Composed, 3); // 当前 432.94
            Assert.True(composed > w10Composed, "W07 弓弩倍率口径应为魂力峰值 build");
        }

        [Fact]
        public void Cap_Spirit_TesterEmpiricalAnchorConfirmsBaseFormula()
        {
            // 实证锚：Tester 终态 Lv95/W12（无魂力池、无弓弩倍率）满魂力 318 = 80 + 2.5×95 = 317.5。
            // 实证锁定的是基线公式本身，不是表值（表值取「魂力特化 build」峰值口径）。
            Assert.Equal(317.5f, SpiritRules.BaseMax(95), 3);
        }

        [Fact]
        public void Cap_Speed_MatchesBeastFormMoveSpeedPlusPassivePeak()
        {
            // 口径：兽/Boss 附体移速 +10%（SoulGrowthRules.BeastFormMoveSpeedPct 单源常量，不进池不成长）
            //   + B16 官方常驻被动峰值（P01 6 + P05 4×0.7 + P08 真身 3×0.49 = 10.27）。
            Assert.Equal(10f, SoulGrowthRules.BeastFormMoveSpeedPct);

            var passive = CalibrationPassiveAggregate("B16_P01", "B16_P05", "B16_P08");
            Assert.Equal(10.27f, passive.MoveSpeedPct, 3); // 6 + 2.8 + 1.47（同槽第 2/3 次 ×0.7/×0.49）

            float composed = SoulGrowthRules.BeastFormMoveSpeedPct + passive.MoveSpeedPct;
            Assert.Equal(20.27f, composed, 3);
            Assert.Equal(StatCapTable.Speed, RoundCap(composed), 3); // → 20

            // 峰值论证锁：次优 B14（P02 7 + P04 4×0.7 = 9.8）低于 B16 10.27。
            var b14 = CalibrationPassiveAggregate("B14_P02", "B14_P04");
            Assert.Equal(9.8f, b14.MoveSpeedPct, 3);
            Assert.True(passive.MoveSpeedPct > b14.MoveSpeedPct, "B16 应为移速被动峰值 build");
        }

        [Fact]
        public void Cap_PowerAnchor_MatchesSkillPowerFormula()
        {
            // 归一化参考锚 = 官方锚点 SkillPower(99, 9) = 18 + 1.8×99 + 6×9 = 250.2（单源派生）。
            Assert.Equal(250.2f, StatCapTable.PowerAnchor, 3);
            Assert.Equal(SkillDamageCalculator.SkillPower(
                StatCapTable.CalibrationLevel, StatCapTable.CalibrationRings), StatCapTable.PowerAnchor, 3);
        }

        [Fact]
        public void Cap_TryGet_ResolvesAllSixKeys_AndRejectsUnknown()
        {
            // 第 2 步预算接线入口：六个词表键必须全部命中，未知键禁静默兜底（扩展须加表项+推导+测试）。
            float cap;
            Assert.True(StatCapTable.TryGet(StatCapTable.KeyArmor, out cap));
            Assert.Equal(StatCapTable.Armor, cap);
            Assert.True(StatCapTable.TryGet(StatCapTable.KeyBlockPower, out cap));
            Assert.Equal(StatCapTable.BlockPower, cap);
            Assert.True(StatCapTable.TryGet(StatCapTable.KeyMaxHp, out cap));
            Assert.Equal(StatCapTable.MaxHp, cap);
            Assert.True(StatCapTable.TryGet(StatCapTable.KeyCurHp, out cap));
            Assert.Equal(StatCapTable.CurHp, cap);
            Assert.True(StatCapTable.TryGet(StatCapTable.KeySpirit, out cap));
            Assert.Equal(StatCapTable.Spirit, cap);
            Assert.True(StatCapTable.TryGet(StatCapTable.KeySpeed, out cap));
            Assert.Equal(StatCapTable.Speed, cap);

            Assert.False(StatCapTable.TryGet("power", out cap)); // power 不进表（第 2 步走现状口径）
            Assert.Equal(0f, cap);
            Assert.False(StatCapTable.TryGet("unknown_stat", out cap));
            Assert.Equal(0f, cap);
            Assert.False(StatCapTable.TryGet(null, out cap));
            Assert.Equal(0f, cap);
        }

        [Fact]
        public void Cap_CalibrationLevel_MatchesRepoLevelCapContract()
        {
            // 校准等级 99 = cfg [成长]魂力等级上限默认值（DouluoDalu.cs:629 绑定处）；第 9 环门槛 Lv90。
            Assert.Equal(99, StatCapTable.CalibrationLevel);
            Assert.Equal(9, StatCapTable.CalibrationRings);
            Assert.Equal(29.8f, SoulGrowthRules.PoolFor(
                SoulGrowthTemplate.WeaponArmor, StatCapTable.CalibrationLevel, new SoulGrowthConfig()), 3);
        }

        // ---------- C 区：积分制对抗校准（排序锁翻面；2026-12-10 积分片 a） ----------
        // 翻面口径：G28 的「成本折减」把高消耗/长引导当减分；积分制里它们是**产分**（你付代价 = 系统给你额度）。
        // 所以原 8 条方向反/废的锁在这里重写（H1 实读清单：LongerChannel / HigherSpiritDrain / TotalDrain /
        // HighCost / CostDiscountCombo / ShortChannel / MoreTargets(键删) / PureStandingChannel）。

        private static SkillDefV3 Base()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            return def;
        }

        private static float Total(SkillDefV3 def)
        {
            return SkillForgeBudget.Estimate(def).Total;
        }

        [Fact]
        public void Order_HigherDmgScale_ScoresLower()
        {
            // 方向反转：倍率越高 → 耗分越多 → 剩余积分越低。
            var high = Base(); high.DmgScale = 3f;
            Assert.True(Total(high) < Total(Base()));
        }

        [Fact]
        public void Order_BiggerRadius_ScoresLower()
        {
            // H5：目标半径收费（免费档 10 米）。10 米内免费，20 米 −2 ⇒ 剩余更低。
            var inside = Base(); inside.TargetParams["radius"] = "10";
            var outside = Base(); outside.TargetParams["radius"] = "20";
            Assert.Equal(Total(Base()), Total(inside), 3);
            Assert.True(Total(outside) < Total(inside));
        }

        [Fact]
        public void Order_MoreTargets_KeyIsRetired_AndScoresNothing()
        {
            // max_targets / count 键在 v4 已删（范围全命中）⇒ 积分引擎不读，写进去也不动分。
            var multi = Base();
            multi.TargetParams["max_targets"] = "8";
            multi.TargetParams["count"] = "3";
            Assert.Equal(Total(Base()), Total(multi), 3);
        }

        [Fact]
        public void Order_RadiusOutweighsTargetCount()
        {
            // 设计意图不变：面积类参数（半径）按几何收费，计数量键退役 ⇒ 半径贵、目标数不贵。
            var big = Base(); big.TargetParams["radius"] = "30";     // (30−10)/5 = 4 分
            var multi = Base();
            multi.TargetParams["max_targets"] = "8";                 // 0 分
            multi.TargetParams["count"] = "3";                       // 0 分
            Assert.True(Total(big) < Total(multi));
        }

        [Fact]
        public void Order_MultiPayloadStack_LowersRemaining()
        {
            // 多块叠加 ⇒ 耗分叠加（dot 总倍率 ×4 是本库最高单块费率之一）。
            var stacked = Base();
            stacked.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            stacked.Payloads[1].Params["scale"] = "2";
            stacked.Payloads[1].Params["interval"] = "2";
            stacked.Payloads[1].Params["duration"] = "6";
            var high = Base(); high.DmgScale = 3f;
            Assert.True(Total(stacked) < Total(high));
        }

        [Fact]
        public void Order_LongerChannel_RaisesRemaining_SamePower()
        {
            // 方向反转（原锁名 LongerChannel_LowersScore）：引导时长每 3 秒 +1 产分。
            var none = Base();
            // 缺省 MovePolicy=locked 会吃 ×1.5 放大器（C1：放大器乘引导产分），本锁只量平价产分 ⇒ 显式 free。
            var shortChannel = Base(); shortChannel.Channel.Duration = 3f; shortChannel.Channel.MovePolicy = "free";
            var longChannel = Base(); longChannel.Channel.Duration = 30f; longChannel.Channel.MovePolicy = "free";
            Assert.True(Total(none) < Total(shortChannel));
            Assert.True(Total(shortChannel) < Total(longChannel));
            // D8：旧行 none.Channel.Duration==0 ⇒ 恒真断言（== Total(none)），零信息量。改锁费率本值：
            // 引导时长每 3 秒 +1 产分（SkillIntegralRates.ChannelSecondsPerPoint）⇒ 增量恰为 1 / 10 分。
            float baseTotal = Total(none);
            Assert.Equal(1f, Total(shortChannel) - baseTotal, 3);
            Assert.Equal(10f, Total(longChannel) - baseTotal, 3);
        }

        [Fact]
        public void Order_PureStandingChannel_NowPays()
        {
            var def = Base();
            def.Channel.Duration = 30f;
            def.Channel.MovePolicy = "free";
            Assert.Equal(0f, def.SpiritDrainPerSec);
            Assert.Equal(10f, SkillForgeBudget.Estimate(def).Credits, 3);
            Assert.True(Total(def) > Total(Base()));
        }

        [Fact]
        public void Order_HigherSpiritDrain_RaisesRemaining()
        {
            // 方向反转：引导扣魂每 5 点/秒 +1。
            var low = Base();
            low.Channel.Duration = 10f;
            low.SpiritDrainPerSec = 5f;
            var high = Base();
            high.Channel.Duration = 10f;
            high.SpiritDrainPerSec = 25f;
            Assert.True(Total(high) > Total(low));
        }

        [Fact]
        public void Order_TotalDrainConsumption_OutweighsRateOnly()
        {
            // 总耗 = 速率 × 秒数：同为 5/s 的速率，10 秒引导总耗 50 点 ⇒ 产分 10，无引导 = 0。
            var rateOnly = Base(); rateOnly.SpiritDrainPerSec = 5f;                  // 无引导秒数 ⇒ 0 产分
            var withDuration = Base();
            withDuration.SpiritDrainPerSec = 5f;
            withDuration.Channel.Duration = 10f;                                     // 10 产分 + 时长 3.33
            Assert.Equal(0f, SkillForgeBudget.Estimate(rateOnly).Credits, 3);
            Assert.True(Total(withDuration) > Total(rateOnly));
        }

        [Fact]
        public void Order_OneTimeSpiritCost_AddsSpiritCredit()
        {
            // 废锁重写（计价缺口批 2026-12-15 P1=(c)）：一次性魂耗不再是免费项 ⇒ 每 20 点 +1 产分，剩余单调抬高。
            var highCost = Base(); highCost.CostSpirit = 30f;
            Assert.Equal(Total(Base()) + 30f / SkillIntegralRates.SpiritCostPerPoint, Total(highCost), 3);
            Assert.True(Total(highCost) > Total(Base()));
        }

        [Fact]
        public void Order_ChannelIncomeBeatsNothing_InSameBuild()
        {
            // 废锁重写（原 CostDiscountCombo）：强伤害 + 长引导 = 高耗分 + 高产分，两者都在，
            // 但净效果由「产分增量 < 耗分增量」决定 ⇒ 仍低于纯强伤害。
            var stacked = Base();
            stacked.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            stacked.Payloads[1].Params["scale"] = "2";
            stacked.Payloads[1].Params["interval"] = "2";
            stacked.Payloads[1].Params["duration"] = "6";
            var combo = Base();
            combo.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            combo.Payloads[1].Params["scale"] = "2";
            combo.Payloads[1].Params["interval"] = "2";
            combo.Payloads[1].Params["duration"] = "6";
            combo.Cd = 30f;                  // +2 产分
            combo.Channel.Duration = 30f;    // +10 产分
            Assert.True(Total(combo) > Total(stacked));
        }

        [Fact]
        public void Order_ShortChannel_IsCheaperIncomeThanLongChannel()
        {
            // 废锁重写（原 ShortChannelOutweighsHeavyFlatCost）：产分随引导时长单调增；
            // 计价缺口批 2026-12-15 P1=(c)：一次性魂耗改为产分项（每 20 点 +1）⇒ 100 魂力多 5 分产分。
            var shortChannel = Base(); shortChannel.Channel.Duration = 1f;
            var longChannel = Base(); longChannel.Channel.Duration = 10f;
            var heavyFlat = Base(); heavyFlat.CostSpirit = 100f;
            Assert.True(Total(shortChannel) < Total(longChannel));
            Assert.Equal(Total(Base()) + 100f / SkillIntegralRates.SpiritCostPerPoint, Total(heavyFlat), 3);
        }

        // ---------- 工具 ----------

        /// <summary>
        /// 单源动态派生的点数池单维期望：池（PoolFor，出厂 cfg 默认）按 <see cref="SoulGrowthRules.DimsFor"/> 顺序
        /// 与 <see cref="SoulGrowthRules.DefaultRatiosFor"/> 比例归一化，再乘该维的兑换率单源常量。
        /// 不手抄比例/兑换率数字：模板比例或兑换率调整时期望自动跟随；表值仍是人工常量，脱节即红提醒重标。
        /// </summary>
        private static float ExpectedPoolDimension(SoulGrowthTemplate template, SoulGrowthDim dim)
        {
            float pool = SoulGrowthRules.PoolFor(template, StatCapTable.CalibrationLevel, new SoulGrowthConfig());
            SoulGrowthDim[] dims = SoulGrowthRules.DimsFor(template);
            string[] parts = SoulGrowthRules.DefaultRatiosFor(template).Split(':');
            Assert.Equal(dims.Length, parts.Length); // 出厂比例串格数必须与维度表对齐（单源自洽锁）
            var ratios = new float[parts.Length];
            float sum = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                ratios[i] = float.Parse(parts[i].Trim(), CultureInfo.InvariantCulture);
                Assert.True(ratios[i] >= 0f);
                sum += ratios[i];
            }
            Assert.True(sum > 0f);
            for (int i = 0; i < dims.Length; i++)
            {
                if (dims[i] == dim) return pool * ratios[i] / sum * DefaultExchangeRate(dim);
            }
            Assert.Fail("模板 " + template + " 不含维度 " + dim);
            return 0f;
        }

        /// <summary>维度 → 出厂兑换率单源（SoulGrowthRules.Default*PerPoint，禁第二份数字）。</summary>
        private static float DefaultExchangeRate(SoulGrowthDim dim)
        {
            switch (dim)
            {
                case SoulGrowthDim.Hp: return SoulGrowthRules.DefaultHpPerPoint;
                case SoulGrowthDim.StaminaMax: return SoulGrowthRules.DefaultStaminaPerPoint;
                case SoulGrowthDim.SpiritMax: return SoulGrowthRules.DefaultSpiritPerPoint;
                case SoulGrowthDim.Armor: return SoulGrowthRules.DefaultArmorPerPoint;
                case SoulGrowthDim.DamagePct: return SoulGrowthRules.DefaultDamagePerPoint;
                case SoulGrowthDim.BlockValue: return SoulGrowthRules.DefaultBlockPerPoint;
                case SoulGrowthDim.Parry: return SoulGrowthRules.DefaultParryPerPoint;
                case SoulGrowthDim.StaminaRegen: return SoulGrowthRules.DefaultStaminaRegenPerPoint;
                case SoulGrowthDim.SpiritRegen: return SoulGrowthRules.DefaultSpiritRegenPerPoint;
                case SoulGrowthDim.HpRegen: return SoulGrowthRules.DefaultHpRegenPerPoint;
                case SoulGrowthDim.DamageTakenFlat: return SoulGrowthRules.DefaultDamageReductionPerPoint;
                default: throw new ArgumentOutOfRangeException(nameof(dim), dim, "SoulGrowthDim 无兑换率单源");
            }
        }

        private static float RoundCap(float value)
        {
            return (float)System.Math.Round(value, System.MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 校准口径的官方常驻被动聚合：读仓库真源 `data/passive_skill_defs.csv`，按 skill_id 精确取行，
        /// 以「9 环满配」口径构造条目（RingYear=10 → 年份倍率 ×1.0；无词缀 AffixCount=1）后走
        /// <see cref="PassiveEngine.Compute"/> 单源聚合。清单行改名/删除/换槽即红，锁「数据表 → 引擎 → 表值」全链。
        /// </summary>
        private static PassiveAggregateResult CalibrationPassiveAggregate(params string[] skillIds)
        {
            var wanted = new HashSet<string>(skillIds, StringComparer.Ordinal);
            var entries = new List<PassiveSkillEntry>();
            foreach (var row in PassiveRows())
            {
                if (row == null || string.IsNullOrEmpty(row.SkillId)) continue;
                if (!wanted.Contains(row.SkillId.Trim())) continue;
                entries.Add(new PassiveSkillEntry(row, 10f, 1));
            }
            Assert.Equal(skillIds.Length, entries.Count); // 清单若有行改名/删除，直接红
            return PassiveEngine.Compute(entries, new PassiveContext { SoulId = "W12" });
        }

        private static IReadOnlyList<PassiveSkillRowV2> PassiveRows()
        {
            if (s_passiveRows == null)
            {
                string path = Path.Combine(RepoRoot(), "data", "passive_skill_defs.csv");
                Assert.True(File.Exists(path), "找不到数据文件：" + path);
                var errors = new List<string>();
                var rows = SkillCsvV2Parser.ParsePassiveCsv(
                    new UTF8Encoding(false).GetString(File.ReadAllBytes(path)), "passive_skill_defs.csv", errors);
                Assert.Empty(errors);
                s_passiveRows = rows;
            }
            return s_passiveRows;
        }

        private static IReadOnlyList<PassiveSkillRowV2> s_passiveRows;

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
