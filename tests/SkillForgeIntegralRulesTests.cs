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
    /// <summary>
    /// 积分引擎本体契约（积分片 a1，新文件）：费率单源表 + 产分/耗分/放大器/额度模型。
    /// <para>
    /// 两层锁口径：① 拍板费率锁字面（scale 2 ⇒ 4 分、stun 4 分/秒…）；
    /// ② 占位费率（额度基数 / 目标几何）只锁结构、方向、免费档边界与单源引用，
    /// 不锁字面量级（§16「数值占位 chicken-egg 裁决」）。
    /// （原「5 条 Unpriced」中 4 条已于 2026-12-26 转正为词表正式费率 → 走标准分支，见 UnpricedStatRatesPromotionTests；
    ///  仅弃用键 block_stun 保留 Unpriced 显式免费 0。）
    /// </para>
    /// <para>本类会注入两个 Core 静态解析器（cfg 分母 / 槽上限），故挂 <c>StaticRuntimeState</c> 集合，
    /// 避免与其它消费进程级静态账本的测试类并行（仓库既有口径）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillForgeIntegralRulesTests : IDisposable
    {
        public void Dispose()
        {
            SkillForgeIntegralRules.SlotCapResolver = null;
            SkillForgeIntegralRules.StatDenominatorResolver = null;
        }

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
        }

        private static float Cost(SkillDefV3 def)
        {
            return SkillForgeIntegralRules.Estimate(def).Cost;
        }

        // ============================================================================================
        // 一、费率单源表（M3）
        // ============================================================================================

        [Fact]
        public void Rates_KeysAreUnique_AndTextNonEmpty()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Assert.True(SkillIntegralRates.All.Count >= 50, "费率表应覆盖 11 块 + 触发 + 投送 + 目标几何");
            for (int i = 0; i < SkillIntegralRates.All.Count; i++)
            {
                SkillIntegralRate rate = SkillIntegralRates.All[i];
                Assert.True(seen.Add(rate.Key), "费率键重复：" + rate.Key);
                Assert.False(string.IsNullOrEmpty(rate.Text), "费率文案不得为空：" + rate.Key);
                Assert.Equal(rate.Text, SkillIntegralRates.Text(rate.Layer, rate.Field));
            }
        }

        [Fact]
        public void Rates_MetaScoreRuleIsGeneratedFromTheSameTable()
        {
            // 文案与计价同源：meta 表里每个计价字段的 ScoreRule 必须逐字等于费率表文本（禁手写第二份）。
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            int matched = 0;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeFieldMeta meta = all[i];
                string text = SkillIntegralRates.Text(meta.Layer, meta.Field);
                if (text == null) continue;
                matched++;
                Assert.Equal(text, meta.ScoreRule);
            }
            Assert.True(matched >= 50, "meta 表应有 ≥50 个字段由费率表生成文案（实际 " + matched + "）");
        }

        [Fact]
        public void Rates_PrintedNumbersMatchConstants()
        {
            // 拍板费率锁字面：文案里的数字必须就是引擎消费的常量（占位项同样如此）。
            Assert.Contains("15", SkillIntegralRates.Text("common", "cd"));
            Assert.Contains("10", SkillIntegralRates.Text("common", "cost_hp"));
            // 计价缺口批（2026-12-15，P1=(c)）：一次性魂力/体力产分（20 / 15 拍板字面）。
            Assert.Contains("20", SkillIntegralRates.Text("common", "cost_spirit"));
            Assert.Contains("15", SkillIntegralRates.Text("common", "cost_stamina"));
            Assert.Contains("3", SkillIntegralRates.Text("trigger", "duration"));
            Assert.Contains("5", SkillIntegralRates.Text("trigger", "drain_per_sec"));
            // 2026-12-22 伤害当量池：effect.damage.scale 文案含免费档 1 与单价 4；effect.dot.scale 含 0.9 折扣。
            Assert.Contains(SkillIntegralRates.DamageFreeEquivalent.ToString("0.##", CultureInfo.InvariantCulture),
                SkillIntegralRates.Text("effect.damage", "scale"));
            Assert.Contains(SkillIntegralRates.DamageCostPerEquivalent.ToString("0.##", CultureInfo.InvariantCulture),
                SkillIntegralRates.Text("effect.damage", "scale"));
            Assert.Contains(SkillIntegralRates.DotEquivalentDiscount.ToString("0.##", CultureInfo.InvariantCulture),
                SkillIntegralRates.Text("effect.dot", "scale"));
            Assert.Contains("30", SkillIntegralRates.Text("effect.heal_resource", "amount"));
        }

        // ============================================================================================
        // 二、分母接入（cfg 注入 + Sanitize 回落）
        // ============================================================================================

        [Fact]
        public void Denominator_CoreDefaultWhenNoResolver()
        {
            float def = SkillForgeIntegralRules.Denominator("damage_pct");
            Assert.True(def > 0f);
            // 与词表缺省一致（单源引用，禁写第二份数字）
            Assert.Equal(20f, def, 3);
        }

        [Fact]
        public void Denominator_InjectedValueWins()
        {
            SkillForgeIntegralRules.StatDenominatorResolver = wire => wire == "damage_pct" ? 10f : (float?)null;
            Assert.Equal(10f, SkillForgeIntegralRules.Denominator("damage_pct"), 3);
            // 注入只覆盖该 wire；其它仍走缺省（2026-12-22 第 3 批：res_all_pct 分母 40 → 16）
            Assert.Equal(16f, SkillForgeIntegralRules.Denominator("res_all_pct"), 3);
        }

        [Fact]
        public void Denominator_DirtyInjectionFallsBackToCoreDefault()
        {
            // M2 Sanitize：≤0 / NaN / ±Inf 一律回落 Core 缺省（手改 cfg 不会把计价改废）。
            foreach (float dirty in new[] { 0f, -5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                float captured = dirty;
                SkillForgeIntegralRules.StatDenominatorResolver = wire => wire == "damage_pct" ? captured : (float?)null;
                Assert.Equal(20f, SkillForgeIntegralRules.Denominator("damage_pct"), 3);
            }
        }

        [Fact]
        public void Denominator_ChangesBuffCost()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "damage_pct";
            def.Payloads[0].Params["value"] = "20";
            def.Payloads[0].Params["duration"] = "2";
            float baseline = Cost(def);              // 20×2/20 = 2
            Assert.Equal(2f, baseline, 3);

            SkillForgeIntegralRules.StatDenominatorResolver = wire => wire == "damage_pct" ? 40f : (float?)null;
            Assert.Equal(1f, Cost(def), 3);          // 分母翻倍 ⇒ 便宜一半
        }

        [Fact]
        public void SlotCap_InjectedCfgValueDrivesQuota()
        {
            int coreCap = SkillForgeIntegralRules.SlotCap(9);
            Assert.True(coreCap > 0);
            SkillForgeIntegralRules.SlotCapResolver = slot => slot == 9 ? coreCap / 2 : 0;
            Assert.Equal(coreCap / 2, SkillForgeIntegralRules.SlotCap(9));
            // 非法注入（≤0）回落 Core 缺省
            SkillForgeIntegralRules.SlotCapResolver = slot => 0;
            Assert.Equal(coreCap, SkillForgeIntegralRules.SlotCap(9));
        }

        // ============================================================================================
        // 三、产分（代价）+ 放大器（C1）
        // ============================================================================================

        [Fact]
        public void Credits_MonotonicInCooldownHpSpiritAndStaminaCost()
        {
            var low = Def();
            low.Cd = 15f;
            var high = Def();
            high.Cd = 60f;
            Assert.True(SkillForgeIntegralRules.CreditsOf(high) > SkillForgeIntegralRules.CreditsOf(low));

            var hp = Def();
            hp.CostHp = 30f;
            Assert.Equal(3f, SkillForgeIntegralRules.CreditsOf(hp), 3);

            // 计价缺口批（2026-12-15，P1=(c)）：一次性魂力/体力不再是免费项 —— 线性产分、无免费档（与 cd/cost_hp 同形）。
            // 拍板字面：魂力每 20 点 +1 分（尘拍）、体力每 15 点 +1 分（对齐引导相对价 hp:stamina:spirit = 10:15:25）。
            Assert.Equal(20f, SkillIntegralRates.SpiritCostPerPoint);
            Assert.Equal(15f, SkillIntegralRates.StaminaCostPerPoint);

            var spirit = Def();
            spirit.CostSpirit = 100f;
            Assert.Equal(100f / SkillIntegralRates.SpiritCostPerPoint, SkillForgeIntegralRules.CreditsOf(spirit), 4);

            var stamina = Def();
            stamina.CostStamina = 100f;
            Assert.Equal(100f / SkillIntegralRates.StaminaCostPerPoint, SkillForgeIntegralRules.CreditsOf(stamina), 4);

            var both = Def();
            both.CostSpirit = 100f;
            both.CostStamina = 100f;
            Assert.Equal(100f / SkillIntegralRates.SpiritCostPerPoint + 100f / SkillIntegralRates.StaminaCostPerPoint,
                SkillForgeIntegralRules.CreditsOf(both), 4);

            // 脏值（负 / NaN）走 SanitizeNonNegative ⇒ 不产分。
            var dirty = Def();
            dirty.CostSpirit = -50f;
            dirty.CostStamina = float.NaN;
            Assert.Equal(0f, SkillForgeIntegralRules.CreditsOf(dirty), 4);
        }

        [Fact]
        public void Credits_ChannelAndDrainScaleWithSeconds()
        {
            var def = Def();
            def.Channel.Duration = 9f;
            def.Channel.MovePolicy = "free";
            def.SpiritDrainPerSec = 5f;
            // 9/3 = 3 + (5/5)×9 = 9 ⇒ 12
            Assert.Equal(12f, SkillForgeIntegralRules.CreditsOf(def), 3);
        }

        [Fact]
        public void Amplifier_MultipliesAndStack()
        {
            var plain = Def();
            plain.Channel.Duration = 6f;
            plain.Channel.MovePolicy = "free";
            float baseline = SkillForgeIntegralRules.CreditsOf(plain);

            var stacked = Def();
            stacked.Channel.Duration = 6f;
            stacked.Channel.MovePolicy = "locked";
            stacked.Channel.ReleaseMode = "on_complete";
            Assert.Equal(baseline * SkillIntegralRates.AmplifierLocked * SkillIntegralRates.AmplifierHoldFull,
                SkillForgeIntegralRules.CreditsOf(stacked), 3);
        }

        [Fact]
        public void Amplifier_DoesNotTouchNonChannelCredits()
        {
            // 放大器只乘「引导段」产分；冷却/血耗产分不受移动限制影响。
            var def = Def();
            def.Cd = 30f;
            def.CostHp = 20f;
            def.Channel.Duration = 0f;
            def.Channel.MovePolicy = "locked";
            Assert.Equal(4f, SkillForgeIntegralRules.CreditsOf(def), 3);
        }

        // ---- 批 B1（模块组装化「只读口径修正」）：v4 出料的引导信息住 delivery_params，根 channel 块不存在 ----

        [Fact]
        public void Credits_ChannelHold_ReadsDeliveryParamsDuration()
        {
            // 适配器出料形状（v4 → v3，库内 W01_A02a / W19_A02a 实证）：
            // Delivery=channel_hold + delivery_params{duration, lock_move}，**根 channel 块不建**。
            // 旧写法读根 channel.duration ⇒ 恒 0（工坊积分显示恒 0 的 bug，本片修）。
            var def = Def();
            def.Delivery = SkillDelivery.ChannelHold;
            def.DeliveryParams["duration"] = "6";
            def.DeliveryParams["lock_move"] = "0";
            def.SpiritDrainPerSec = 11f;
            // 6/3 = 2；扣魂 (11/5)×6 = 13.2 ⇒ 15.2；free（lock_move=0）⇒ 无放大器
            Assert.Equal(15.2f, SkillForgeIntegralRules.CreditsOf(def), 3);
            Assert.True(SkillForgeIntegralRules.CreditsOf(def) > 0f, "引导产分不得再恒 0");
            Assert.Equal(1f, SkillForgeIntegralRules.ChannelAmplifier(def), 3);
        }

        // ---- 模块组装化批 B5a（规格 §4.3）：引导产分 × 载体强度 ----

        [Fact]
        public void Credits_ChannelCarrierProjectile_MultipliesChannelYieldByCarrierStrength()
        {
            // 引导×投射物（作者载体 projectile + channel_hold=1 修饰键）的**引导段**产分按
            // SkillIntegralRates.ProjectileStrengthFactor(0.8) 结算；legacy 无载体引导（delivery=channel_hold）不乘。
            // 6/3 + (11/5)×6 = 15.2 ⇒ 载体形 15.2×0.8 = 12.16。
            var bare = Def();
            bare.Delivery = SkillDelivery.ChannelHold;
            bare.DeliveryParams["duration"] = "6";
            bare.DeliveryParams["lock_move"] = "0";
            bare.SpiritDrainPerSec = 11f;

            var carrier = Def();
            carrier.Delivery = SkillDelivery.Projectile;
            carrier.DeliveryParams["duration"] = "6";
            carrier.DeliveryParams["lock_move"] = "0";
            carrier.DeliveryParams["speed"] = "20";
            carrier.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            carrier.SpiritDrainPerSec = 11f;

            float bareCredits = SkillForgeIntegralRules.CreditsOf(bare);
            Assert.Equal(15.2f, bareCredits, 3);
            Assert.Equal(15.2f * SkillIntegralRates.ProjectileStrengthFactor,
                SkillForgeIntegralRules.CreditsOf(carrier), 3);

            // 负控：非引导行不吃引导产分（投射物载体本身不减冷却/血耗产分）
            var plain = Def();
            plain.Cd = 30f;
            plain.Delivery = SkillDelivery.Projectile;
            plain.DeliveryParams["speed"] = "20";
            Assert.Equal(2f, SkillForgeIntegralRules.CreditsOf(plain), 3);
        }

        [Fact]
        public void DeliveryParamCost_MissingCount_DefaultsToRuntimeOne_SoChannelVolleysAreCharged()
        {
            // 迁移器/适配器对 count=1 **稀疏省键**；若计价把缺键当 0，引导×投射物的总弹数耗分会静默清零
            // （B5a 实测：13 发被算成 0 发，白送 24 分）。缺键必须按运行期缺省 1 计。
            var missing = Def();
            missing.Delivery = SkillDelivery.Projectile;
            missing.DeliveryParams["duration"] = "6";
            missing.DeliveryParams["interval"] = "0.5";
            missing.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";

            float expected = 12f * SkillIntegralRates.ProjectileCountCostPerShot;   // floor(6/0.5)=12 多发
            Assert.Equal(expected, SkillForgeIntegralRules.Estimate(missing).GeometryCost, 4);

            var explicitOne = Def();
            explicitOne.Delivery = SkillDelivery.Projectile;
            explicitOne.DeliveryParams["duration"] = "6";
            explicitOne.DeliveryParams["interval"] = "0.5";
            explicitOne.DeliveryParams["count"] = "1";
            explicitOne.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey] = "1";
            Assert.Equal(SkillForgeIntegralRules.Estimate(missing).GeometryCost,
                SkillForgeIntegralRules.Estimate(explicitOne).GeometryCost, 4);

            // 负控：非引导投射物缺 count ⇒ 总弹数恒 1 ⇒ 弹数耗分仍为 0（旧行零位移）
            var plain = Def();
            plain.Delivery = SkillDelivery.Projectile;
            plain.DeliveryParams["speed"] = "20";
            Assert.Equal(0f, SkillForgeIntegralRules.Estimate(plain).GeometryCost, 4);
        }

        [Fact]
        public void Credits_ChannelHold_FallsBackToRootChannelSeconds()
        {
            // legacy v3 用户库 / 旧锁构造：根 channel.duration 仍必须生效（回退路径）。
            var def = Def();
            def.Delivery = SkillDelivery.ChannelHold;
            def.Channel.Duration = 9f;
            def.Channel.MovePolicy = "free";
            def.SpiritDrainPerSec = 5f;
            Assert.Equal(12f, SkillForgeIntegralRules.CreditsOf(def), 3);
        }

        [Fact]
        public void Credits_ZoneDurationIsNotTreatedAsChannelSeconds()
        {
            // persistent_zone 的 delivery_params.duration 是区域存在时长（ZoneDurationSeconds 同一把键）：
            // 不分形态地把它当引导秒数，会给区域技凭空产一份引导分。
            var def = Def();
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams["duration"] = "8";
            Assert.Equal(0f, SkillForgeIntegralRules.CreditsOf(def), 3);
        }

        [Fact]
        public void Amplifier_ReadsLockMoveFromDeliveryParams()
        {
            var free = Def();
            free.Delivery = SkillDelivery.ChannelHold;
            free.DeliveryParams["duration"] = "6";
            free.DeliveryParams["lock_move"] = "0";
            Assert.Equal(1f, SkillForgeIntegralRules.ChannelAmplifier(free), 3);

            var locked = Def();
            locked.Delivery = SkillDelivery.ChannelHold;
            locked.DeliveryParams["duration"] = "6";
            locked.DeliveryParams["lock_move"] = "1";
            Assert.Equal(SkillIntegralRates.AmplifierLocked, SkillForgeIntegralRules.ChannelAmplifier(locked), 3);

            // 适配器只对 free 落键 0（locked 是 v3 缺省、不落键）⇒「键不在」= 锁死
            var implicitLocked = Def();
            implicitLocked.Delivery = SkillDelivery.ChannelHold;
            implicitLocked.DeliveryParams["duration"] = "6";
            implicitLocked.Channel.MovePolicy = "";
            Assert.Equal(SkillIntegralRates.AmplifierLocked, SkillForgeIntegralRules.ChannelAmplifier(implicitLocked), 3);

            // slow 只有根 channel.move_policy 能表达（lock_move 是 0/1 布尔）
            var slow = Def();
            slow.Delivery = SkillDelivery.ChannelHold;
            slow.DeliveryParams["duration"] = "6";
            slow.Channel.MovePolicy = "slow";
            Assert.Equal(SkillIntegralRates.AmplifierSlow, SkillForgeIntegralRules.ChannelAmplifier(slow), 3);
        }

        // ============================================================================================
        // 四、耗分 11 块（每块在配置齐备时必须收费）
        // ============================================================================================

        [Theory]
        [InlineData(SkillPayloadKind.Damage, "scale", "2")]
        [InlineData(SkillPayloadKind.Dot, "scale", "2")]
        [InlineData(SkillPayloadKind.ApplyBuff, "value", "40")]
        [InlineData(SkillPayloadKind.ApplyDebuff, "duration", "2")]
        [InlineData(SkillPayloadKind.HealResource, "amount", "60")]
        [InlineData(SkillPayloadKind.Cleanse, "count", "3")]
        [InlineData(SkillPayloadKind.AllyDamageShare, "ratio", "20")]
        [InlineData(SkillPayloadKind.DamageRedirect, "ratio", "0.4")]
        [InlineData(SkillPayloadKind.Summon, "unit", "skeleton")]
        [InlineData(SkillPayloadKind.TeleportTargets, "destination_mode", "marked_point")]
        [InlineData(SkillPayloadKind.LaunchProjectile, "scale", "2")]
        public void PayloadCost_EachBlockIsPriced(SkillPayloadKind kind, string key, string value)
        {
            var def = Def();
            var payload = new SkillDefPayloadV3 { Kind = kind };
            payload.Params[key] = value;
            if (kind == SkillPayloadKind.ApplyDebuff) payload.Params["stat"] = "stun";
            if (kind == SkillPayloadKind.ApplyBuff) payload.Params["stat"] = "damage_pct";
            if (kind == SkillPayloadKind.DamageRedirect) payload.Params["redirect_mode"] = "to_enemies";
            def.Payloads.Add(payload);
            Assert.True(SkillForgeIntegralRules.PayloadCost(def, payload) > 0f, kind + " 必须有费率");
            Assert.True(Cost(def) > 0f);
        }

        [Fact]
        public void PayloadCost_AirJumpAndFootPlatformAreExplicitlyFree()
        {
            var def = Def();
            Assert.Equal(0f, SkillForgeIntegralRules.PayloadCost(def, new SkillDefPayloadV3 { Kind = SkillPayloadKind.AirJump }));
            Assert.Equal(0f, SkillForgeIntegralRules.PayloadCost(def, new SkillDefPayloadV3 { Kind = SkillPayloadKind.FootPlatform }));
        }

        [Fact]
        public void PayloadCost_ProjectileDeliveryAppliesStrengthFactor()
        {
            var projectile = Def();
            projectile.Delivery = SkillDelivery.Projectile;
            projectile.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            projectile.Payloads[0].Params["scale"] = "3";
            float withFactor = SkillForgeIntegralRules.Estimate(projectile).EffectCost;

            var instant = Def();
            instant.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            instant.Payloads[0].Params["scale"] = "3";
            float withoutFactor = SkillForgeIntegralRules.Estimate(instant).EffectCost;

            Assert.Equal(withoutFactor * SkillIntegralRates.ProjectileStrengthFactor, withFactor, 3);
        }

        [Fact]
        public void Geometry_FreeTierBoundaries()
        {
            var inside = Def();
            inside.TargetParams["radius"] = "10";
            inside.TargetParams["length"] = "10";
            inside.TargetParams["width"] = "2.6";
            inside.TargetParams["angle"] = "45";
            inside.TargetParams["range"] = "8";
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(inside.TargetParams), 3);

            var outside = Def();
            outside.TargetParams["radius"] = "15";
            outside.TargetParams["length"] = "15";
            outside.TargetParams["width"] = "4.6";
            outside.TargetParams["angle"] = "90";
            outside.TargetParams["range"] = "13";
            float cost = SkillForgeIntegralRules.TargetGeometryCost(outside.TargetParams);
            Assert.Equal(5f, cost, 3);  // 五字段各超一步（range 由 C 平衡批 C4-c 计入）
        }

        // ============================================================================================
        // C 平衡批 C4：range 费率 / 缺键按生效值计费（C4-e/C4-f2）/ 显式 0 防御价（C4-f1）
        // ============================================================================================

        private static Dictionary<string, string> TargetMap(params string[] kv)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) map[kv[i]] = kv[i + 1];
            return map;
        }

        [Theory]
        [InlineData("8", 0f)]
        [InlineData("12", 0.8f)]
        [InlineData("20", 2.4f)]
        [InlineData("25", 3.4f)]
        [InlineData("30", 4.4f)]
        [InlineData("60", 10.4f)]
        public void Geometry_RangeTier_ChargesBeyondFreeEight(string range, float expected)
        {
            // 拍板费率 R-1（free 8 / step 5 / 1 分）：只算 range 一项（其余字段在免费档内）。
            var map = TargetMap("range", range);
            Assert.Equal(expected, SkillForgeIntegralRules.TargetGeometryCost(map, SkillTargeting.AlliesRadius), 3);
        }

        [Fact]
        public void Geometry_MissingAngle_FrontSingle_ChargedAsEffective180()
        {
            // C4-e：运行期缺 angle 的前向单体是 180° 伞面（半角 90f）⇒ 必须按生效值收 3 分。
            var missing = TargetMap("range", "8");
            Assert.Equal(3f, SkillForgeIntegralRules.TargetGeometryCost(missing, SkillTargeting.EnemyFrontSingle), 3);

            // 显式 45° = 免费档 ⇒ 0（O-13a：缺键 ≠ 显式 45）
            var declared = TargetMap("range", "8", "angle", "45");
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(declared, SkillTargeting.EnemyFrontSingle), 3);

            // 非 front_single 形态缺 angle 不按 180 补计（cone 的 angle 是编译必需键 ⇒ 缺键不可达）
            var cone = TargetMap("range", "8");
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(cone, SkillTargeting.EnemyCone), 3);
        }

        [Fact]
        public void Geometry_ConeMissingRange_ChargedAsUnlimited()
        {
            // R-8：cone 缺 range 键 = 运行期不过滤距离 = 不限距 ⇒ 按滑杆顶 60 米折算 10.4 分
            // （生效值同源：SkillPrimitivePlan 的 GetFloat("range", 0f) + SkillTargetQuery 唯一距离消费点）。
            var map = TargetMap("angle", "45");
            Assert.Equal(10.4f, SkillForgeIntegralRules.TargetGeometryCost(map, SkillTargeting.EnemyCone), 3);
        }

        [Fact]
        public void Geometry_CirclePointMissingRange_ChargedAsUnlimited()
        {
            // R-10（尘拍 (a) 扩谓词）：circle_point 缺 range ⇒ 选心不钳制 = 全图任选落点 ⇒ 同样 10.4。
            var map = TargetMap("radius", "5");
            Assert.Equal(10.4f, SkillForgeIntegralRules.TargetGeometryCost(map, SkillTargeting.EnemyCirclePoint), 3);

            // 显式 range=8 ⇒ 0（免费档内）
            var declared = TargetMap("radius", "5", "range", "8");
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(declared, SkillTargeting.EnemyCirclePoint), 3);
        }

        [Fact]
        public void Geometry_ExplicitZeroRange_ChargedAsUnlimited_ButCompileRejected()
        {
            // C4-f1 + R-9：显式 range=0 可存（计 10.4，防「删键不如写 0」），但编译层 CheckPositive 拒 ⇒ 不可施放。
            var map = TargetMap("angle", "45", "range", "0");
            Assert.Equal(10.4f, SkillForgeIntegralRules.TargetGeometryCost(map, SkillTargeting.EnemyCone), 3);

            var row = new ActiveSkillRowV2
            {
                SkillId = "CUST_range_zero",
                Targeting = SkillTargeting.EnemyCone,
                TargetParams = SkillParamMap.FromDictionary(map, "angle=45;range=0"),
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillPayloadSpec>
                {
                    new SkillPayloadSpec(SkillPayloadKind.Damage, SkillParamMap.Empty, "damage:scale=1")
                }
            };
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error),
                "显式 range=0 应在编译层被拒（CheckPositive），实际编译通过");
            Assert.Contains("range", error);
        }

        [Fact]
        public void Geometry_NonConsumingTargetings_OnlyChargeDeclaredRange()
        {
            // 不消费 range 的形态（circle_self 自心 / line 长度型）：缺键 ⇒ 0（排除面回归锁）
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(
                TargetMap("radius", "5"), SkillTargeting.EnemyCircleSelf), 3);
            Assert.Equal(0f, SkillForgeIntegralRules.TargetGeometryCost(
                TargetMap("length", "10", "width", "2"), SkillTargeting.EnemyLine), 3);

            // 但「声明即计费」口径不变：写了 range=25 就收 3.4（不因运行期不读而免单）
            Assert.Equal(3.4f, SkillForgeIntegralRules.TargetGeometryCost(
                TargetMap("radius", "5", "range", "25"), SkillTargeting.EnemyCircleSelf), 3);
        }

        [Fact]
        public void Root_ChargesExtraLayers()
        {
            var one = Def();
            one.Charges = 1;
            Assert.Equal(0f, SkillForgeIntegralRules.RootLayerCost(one), 3);
            var four = Def();
            four.Charges = 4;
            Assert.Equal(3f * SkillIntegralRates.ChargesPerExtraLayerCost, SkillForgeIntegralRules.RootLayerCost(four), 3);
        }

        // ============================================================================================
        // 五、确定性 + 空定义
        // ============================================================================================

        [Fact]
        public void Estimate_IsDeterministic_AndNullSafe()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "2";
            def.Cd = 20f;
            float a = SkillForgeIntegralRules.Estimate(def).Total;
            float b = SkillForgeIntegralRules.Estimate(def).Total;
            Assert.Equal(a, b, 6);

            SkillIntegralEstimate empty = SkillForgeIntegralRules.Estimate(null);
            Assert.Equal(0f, empty.Total, 6);
            Assert.Equal(0f, empty.Quota, 6);
            Assert.Null(SkillForgeIntegralRules.Score(null));
        }

        [Fact]
        public void Describe_MentionsThreeComponents()
        {
            var def = Def();
            def.Cd = 30f;
            string text = SkillForgeIntegralRules.Describe(SkillForgeIntegralRules.Estimate(def));
            Assert.Contains("剩余积分", text);
            Assert.Contains("额度", text);
            Assert.Contains("产分", text);
            Assert.Contains("耗分", text);
        }
    }
}
