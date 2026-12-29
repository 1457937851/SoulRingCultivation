using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 模块组装化批 B2：**引导载体结构改造**（引导从「投送形态」升为「触发层」，与片 B6-a 受击同构）。
    ///
    /// 编码口径（本类的锁靶面）：
    /// <list type="bullet">
    /// <item>v3 线：`delivery` = 作者载体（instant/projectile）+ `delivery_params.channel_hold="1"`
    ///   （flag 族钉 "1"）+ 共享键 `duration` / `lock_move` / `interval`。
    ///   无载体引导继续出 legacy `delivery=channel_hold` wire（双轨）。</item>
    /// <item>v4 五层模型：`trigger.kind=channel_hold` + `delivery.kind=作者载体`；迁移器/适配器**不吞载体**。</item>
    /// <item>运行期：`DeliveryPlan.IsChannel` 桥 → `DdPrimitiveChannel` **逐 tick 派发**载体；
    ///   载体=projectile 时 SpawnVolley 取代直结算（灾难点②：禁双份伤害）。</item>
    /// <item>积分：总弹数 = `(floor(duration/tick)+1) × count`，弹数耗分按总弹数计；
    ///   普通投射物（volleys 恒 1）逐位不变（负控）。</item>
    /// </list>
    /// 本类只读文件/纯函数，无进程级静态账本 ⇒ 不挂 [Collection]。
    /// </summary>
    public sealed class SkillChannelCarrierCodingTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        // ============================================================================================
        // ① 三键语法注册（灾难点①：漏注册 ⇒ 整条技能编译红）
        // ============================================================================================

        [Fact]
        public void A_ThreeKeys_RegisteredInAllFourSurfaces()
        {
            // 语法白名单（漏登 = UnknownParamKey 整条拒收）
            Assert.Contains(SkillChannelCarrierRules.ChannelHoldParamKey, SkillParamRules.DeliveryParamKeys);
            Assert.Contains(SkillChannelCarrierRules.GuideOrbitParamKey, SkillParamRules.DeliveryParamKeys);
            Assert.Contains(SkillChannelCarrierRules.OrbitFacingParamKey, SkillParamRules.DeliveryParamKeys);

            // flag 族（值域只收 0/1）
            Assert.True(SkillParamRules.IsFlagParamKey(SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.True(SkillParamRules.IsFlagParamKey(SkillChannelCarrierRules.GuideOrbitParamKey));
            Assert.False(SkillParamRules.IsFlagParamKey(SkillChannelCarrierRules.OrbitFacingParamKey));

            // 枚举族（orbit_facing 四值）
            Assert.True(SkillParamRules.IsEnumParamKey(SkillChannelCarrierRules.OrbitFacingParamKey));
            Assert.True(SkillChannelCarrierRules.TryParseOrbitFacing("down", out _));
            Assert.False(SkillChannelCarrierRules.TryParseOrbitFacing("sideways", out _));

            // 四口径互斥自检（数值/开关/枚举/符号）：新键不得同时命中两族
            Assert.Empty(SkillParamRules.SelfCheck());

            // 键数冻结锁口径：三键都是**跟载体共用**的修饰键（同 reactive_window/hit_timing 先例）⇒
            // 不进形态专属表，专属键冻结数 R4a 后 = 11（摘 spread_deg；增专属键必须显式改冻结表 + 白名单）。
            Assert.Equal(11, SkillParamRules.DeliveryExclusiveParamKeys.Count);
            SkillDelivery ignoredOwner;
            Assert.False(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillChannelCarrierRules.ChannelHoldParamKey, out ignoredOwner));
            Assert.False(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillChannelCarrierRules.GuideOrbitParamKey, out ignoredOwner));
            Assert.False(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillChannelCarrierRules.OrbitFacingParamKey, out ignoredOwner));
        }

        [Fact]
        public void A_NumericAndFlagFamiliesDoNotClaimNewKeys()
        {
            // channel_hold / guide_orbit 是 flag 族（不是数值键），orbit_facing 是枚举族
            Assert.False(SkillParamRules.IsNumericParamKey(SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.False(SkillParamRules.IsNumericParamKey(SkillChannelCarrierRules.OrbitFacingParamKey));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey(SkillChannelCarrierRules.OrbitFacingParamKey));
        }

        // ============================================================================================
        // ② 语法层：载体白名单 + 引导必需键
        // ============================================================================================

        [Fact]
        public void B_ProjectileCarrier_AcceptsChannelModifier_AndRequiresDuration()
        {
            SkillParamMap map;
            string error;

            // 齐全形态（引导×投射物）：duration/speed/channel_hold/interval/guide_orbit 都合法
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=24;count=1;interval=0.5;duration=6;lock_move=1;channel_hold=1;guide_orbit=1;orbit_facing=down",
                out map, out error), error);

            // 缺 duration ⇒ 拒（引导时长是总弹数公式的分母）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=24;channel_hold=1", out map, out error));
            Assert.Contains("duration", error);
        }

        [Fact]
        public void B_ChannelModifier_IsRejectedOnZoneAndChain()
        {
            SkillParamMap map;
            string error;
            // zone / chain：没有「引导内逐 tick 派发区域/连锁」的语义 ⇒ 语法层就拒（与矩阵/适配器同口径）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.PersistentZone,
                "duration=8;channel_hold=1", out map, out error));
            Assert.Contains("channel_hold", error);
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.ChainJump,
                "count=3;channel_hold=1", out map, out error));
            Assert.Contains("channel_hold", error);

            // 普通投射物（无引导标记）不受影响：duration 不是必需键
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=20", out map, out error), error);
        }

        [Fact]
        public void B_FlagValuesAreDomainChecked()
        {
            SkillParamMap map;
            string error;
            // flag 族值域：channel_hold=2 必须拒（ReadsFlagToken 只认 "1"，写 2 会静默读假）
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=20;duration=6;channel_hold=2", out map, out error));
            Assert.False(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=20;duration=6;channel_hold=1;guide_orbit=true", out map, out error));
        }

        // ============================================================================================
        // ③ 编码往返：迁移器（v3 → v4）与适配器（v4 → v3）都不吞载体
        // ============================================================================================

        [Fact]
        public void C_Migrator_ChannelModifierOnProjectile_ProducesChannelTriggerPlusCarrier()
        {
            ForgeJsonValue row = BuildLegacyActive("W98_A10a", "projectile");
            ForgeJsonValue dp = row.Member("delivery_params");
            dp.SetString("speed", "24");
            dp.SetString("count", "1");
            dp.SetString("interval", "0.5");
            dp.SetString("duration", "6");
            dp.SetString("channel_hold", "1");
            dp.SetString("lock_move", "0");
            ForgeJsonValue dmg = ForgeJsonValue.NewObject();
            dmg.SetString("kind", "damage");
            var prms = ForgeJsonValue.NewObject();
            prms.SetString("scale", "1.76");
            prms.SetString("type", "slash");
            dmg.Set("params", prms);
            row.Member("payloads").ArrayAdd(dmg);

            ForgeJsonValue staged = MigrateOneRow(row);
            string triggerKind = staged.Member("trigger").StringOr("kind", "");
            Assert.Equal("channel_hold", triggerKind);
            Assert.Equal(6, staged.Member("trigger").NumberOr("duration", -1));
            // move_policy 的缺省就是 free（ForgeModelDefaults）⇒ 迁移器按稀疏写省键；缺键语义 = free
            Assert.Equal("free", staged.Member("trigger").StringOr("move_policy", "free"));

            ForgeJsonValue delivery = staged.Member("delivery");
            Assert.Equal("projectile", delivery.StringOr("kind", ""));
            ForgeJsonValue projectile = delivery.Member("projectile");
            Assert.NotNull(projectile);
            Assert.Equal(24, projectile.NumberOr("speed", -1));
            Assert.Equal(0.5, projectile.NumberOr("interval", -1), 3);   // interval 必须搬进载体袋
            // channel_hold 标记不进 v4（它已由 trigger.kind 承载）
            Assert.False(projectile.Has("channel_hold"));
            Assert.False(staged.Has("delivery_params"));
        }

        [Fact]
        public void C_Migrator_LegacyChannelHoldWire_StillProducesInstantCarrier()
        {
            // legacy 双轨：旧库/旧 CSV 仍写 delivery=channel_hold（无载体）⇒ 照旧产 trigger=channel_hold + instant
            ForgeJsonValue row = BuildLegacyActive("W98_A11a", "channel_hold");
            row.Member("delivery_params").SetString("duration", "6");
            row.Member("delivery_params").SetString("lock_move", "0");

            ForgeJsonValue staged = MigrateOneRow(row);
            Assert.Equal("channel_hold", staged.Member("trigger").StringOr("kind", ""));
            Assert.Equal("instant", staged.Member("delivery").StringOr("kind", ""));
        }

        [Fact]
        public void C_Migrator_RejectsZoneCarrierUnderChannelModifier()
        {
            ForgeJsonValue row = BuildLegacyActive("W98_A12a", "persistent_zone");
            row.Member("delivery_params").SetString("duration", "6");
            row.Member("delivery_params").SetString("channel_hold", "1");

            string error;
            ForgeJsonValue staged;
            Assert.False(TryMigrateRow(row, out staged, out error));
            Assert.Contains("channel_hold", error);
        }

        [Fact]
        public void C_Adapter_ChannelTriggerKeepsProjectileCarrier()
        {
            string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_channel_shot\",\"wuhun_id\":\"W01\","
                + "\"name\":\"引导齐射探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"channel_hold\",\"duration\":6,\"drain_per_sec\":11,\"move_policy\":\"free\"},"
                + "\"delivery\":{\"kind\":\"projectile\",\"projectile\":{\"speed\":24,\"count\":1,\"interval\":0.5}},"
                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1.76\",\"type\":\"slash\"}}]}],"
                + "\"version\":2}";

            List<ForgeJsonValue> defs;
            int version;
            string parseError;
            Assert.True(ForgeSkillJson.TryParseLibrary(json, out defs, out version, out parseError), parseError);
            Assert.Single(defs);

            SkillDefV3 def;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(defs[0], out def, out error), error);

            // 载体不被吞：delivery 仍是作者选的项目，引导走修饰键
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
            Assert.Equal("6", def.DeliveryParams["duration"]);
            Assert.Equal("0", def.DeliveryParams["lock_move"]);
            Assert.Equal("24", def.DeliveryParams["speed"]);
            Assert.Equal("0.5", def.DeliveryParams["interval"]);
            Assert.Equal(11f, def.SpiritDrainPerSec, 3);

            // 编码必须过语法层 + 运行期判据认得它是引导
            Assert.True(SkillParamRules.TryValidateDeliveryParams(def.Delivery, SkillParamMap.FromDictionary(def.DeliveryParams, ""), out error), error);
            Assert.True(SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams));
        }

        [Fact]
        public void C_Adapter_ChannelInstantCarrier_StaysLegacyWire()
        {
            string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_channel_plain\",\"wuhun_id\":\"W01\","
                + "\"name\":\"引导落地探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"channel_hold\",\"duration\":6},"
                + "\"delivery\":{\"kind\":\"instant\"},"
                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\",\"type\":\"slash\"}}]}],"
                + "\"version\":2}";
            List<ForgeJsonValue> defs;
            int version;
            string parseError;
            Assert.True(ForgeSkillJson.TryParseLibrary(json, out defs, out version, out parseError), parseError);
            SkillDefV3 def;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptDefinition(defs[0], out def, out error), error);
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey(SkillChannelCarrierRules.ChannelHoldParamKey));
        }

        [Fact]
        public void C_Adapter_RejectsZoneCarrierUnderChannelTrigger()
        {
            string json = "{\"skills\":[{\"type\":\"active\",\"skill_id\":\"dd_probe_channel_zone\",\"wuhun_id\":\"W01\","
                + "\"name\":\"引导区域探针\",\"school\":\"强攻\",\"targeting\":\"self\","
                + "\"trigger\":{\"kind\":\"channel_hold\",\"duration\":6},"
                + "\"delivery\":{\"kind\":\"persistent_zone\",\"zone\":{\"radius\":5}},"
                + "\"payloads\":[{\"kind\":\"damage\",\"params\":{\"scale\":\"1\",\"type\":\"slash\"}}]}],"
                + "\"version\":2}";
            List<ForgeJsonValue> defs;
            int version;
            string parseError;
            Assert.True(ForgeSkillJson.TryParseLibrary(json, out defs, out version, out parseError), parseError);
            SkillDefV3 def;
            string error;
            Assert.False(ForgeToV3Adapter.TryAdaptDefinition(defs[0], out def, out error));
            Assert.Contains("载体", error);
            Assert.Contains("dd_probe_channel_zone", error);
        }

        // ============================================================================================
        // ④ 面板读写口径（触发/载体正交）
        // ============================================================================================

        [Fact]
        public void D_PanelReadWrite_ChannelCarrierRoundTrip()
        {
            // 读：引导修饰键 ⇒ 触发卡显示「按住引导」，投送卡显示作者载体
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { SkillChannelCarrierRules.ChannelHoldParamKey, "1" },
                    { "duration", "6" },
                    { "speed", "24" }
                }
            };
            Assert.Equal("channel_hold", ForgePanelLayerMap.ResolveTriggerKind(def));
            Assert.Equal("projectile", ForgePanelLayerMap.ResolveDeliveryKind(def));

            // 写：切投送=instant ⇒ legacy channel_hold wire（无载体引导），修饰键同步摘除
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "instant"));
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.False(def.DeliveryParams.ContainsKey(SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.Equal("channel_hold", ForgePanelLayerMap.ResolveTriggerKind(def));
            Assert.Equal("instant", ForgePanelLayerMap.ResolveDeliveryKind(def));

            // 写：切回 projectile ⇒ 载体 + 修饰键（duration 自动补齐，不造 0 秒引导）
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
            Assert.Contains("duration", def.DeliveryParams.Keys);

            // zone / chain 仍拒（写侧也守一遍，防下拉残留值）
            Assert.False(ForgePanelLayerMap.TryWriteDeliveryKind(def, "persistent_zone"));
            Assert.False(ForgePanelLayerMap.TryWriteDeliveryKind(def, "chain_jump"));
        }

        [Fact]
        public void D_TriggerWritesKeepCarrierAndStayMutuallyExclusive()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal) { { "speed", "24" } }
            };

            // 切到「按住引导」：保留作者载体（旧实现会把 Delivery 强制改成 channel_hold = 吞载体）
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "channel_hold"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);

            // 切到「受击」：引导标记必须摘（两桥互斥），载体保留
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "reactive_window"));
            Assert.False(def.DeliveryParams.ContainsKey(SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey]);

            // 切回「瞬时」：受击与引导标记都摘（否则面板说瞬时、端内还在引导/等受击）
            Assert.True(ForgePanelLayerMap.TryWriteTriggerKind(def, "instant"));
            Assert.False(def.DeliveryParams.ContainsKey(SkillChannelCarrierRules.ChannelHoldParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillReactiveRules.ReactiveWindowParamKey));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
        }

        [Fact]
        public void D_SwitchingCarrierToInstant_KeepsChannelDurationForLegacyWire()
        {
            // 载体从 projectile 切到 instant ⇒ legacy channel_hold；重建参数字典后 duration 不能被删
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Slot = 2,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { SkillChannelCarrierRules.ChannelHoldParamKey, "1" },
                    { "duration", "6" },
                    { "lock_move", "0" }
                }
            };
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "instant"));
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "instant");
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);
            Assert.Equal("6", def.DeliveryParams["duration"]);

            // 载体切到 projectile 时通道键同样跟着走（不被「不属于新形态种子」清掉）
            Assert.True(ForgePanelLayerMap.TryWriteDeliveryKind(def, "projectile"));
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("6", def.DeliveryParams["duration"]);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
        }

        // ============================================================================================
        // ⑤ 积分：总弹数公式 + tick 计价（灾难点③）+ 普通投射物负控
        // ============================================================================================

        [Fact]
        public void E_VolleyCountFormula_FloorDurationOverTickPlusOne()
        {
            var def = ChannelShot(6f, 0.5f, 1f);
            Assert.Equal(13f, SkillForgeIntegralRules.ChannelVolleyCount(def), 3);   // floor(6/0.5)+1 = 13（含终段）
            Assert.Equal(7f, SkillForgeIntegralRules.ChannelVolleyCount(ChannelShot(3f, 0.5f, 1f)), 3);
            Assert.Equal(4f, SkillForgeIntegralRules.ChannelVolleyCount(ChannelShot(6f, 2f, 1f)), 3);
            // 缺 interval ⇒ 运行期缺省 0.5（单源常量 SkillChannelCarrierRules.ChannelTickDefaultSeconds）
            Assert.Equal(13f, SkillForgeIntegralRules.ChannelVolleyCount(ChannelShot(6f, 0f, 1f)), 3);
            // 非法时长 ⇒ 至少 1 波（不产 0/负）
            Assert.True(SkillForgeIntegralRules.ChannelVolleyCount(ChannelShot(0f, 0.5f, 1f)) >= 1f);
        }

        [Fact]
        public void E_ChannelShotCost_MultipliesShotCountByTick()
        {
            // count=1 + 13 波 ⇒ 总弹数 13 ⇒ 比单波多付 12 发弹数耗分
            SkillDefV3 plain = ChannelShot(6f, 0.5f, 1f);
            plain.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);
            float plainCost = SkillForgeIntegralRules.Estimate(plain).GeometryCost;

            SkillDefV3 channel = ChannelShot(6f, 0.5f, 1f);
            float channelCost = SkillForgeIntegralRules.Estimate(channel).GeometryCost;

            float perShot = SkillIntegralRates.ProjectileCountCostPerShot;
            Assert.True(perShot > 0f);
            Assert.Equal(plainCost + 12f * perShot, channelCost, 4);

            // count=3 ⇒ 总弹数 39 ⇒ 多 38 发
            SkillDefV3 wide = ChannelShot(6f, 0.5f, 3f);
            Assert.Equal(plainCost + 38f * perShot, SkillForgeIntegralRules.Estimate(wide).GeometryCost, 4);
        }

        [Fact]
        public void E_NegativeControl_PlainProjectileScoreIsUntouched()
        {
            // 负控：普通投射物（无引导标记）的几何耗分逐位等于旧公式 —
            // 旧式：speed + hit_radius 阶梯 + (count−1)×PerShot（volleys 恒 1）
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Slot = 2,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "speed", "30" },
                    { "hit_radius", "1.5" },
                    { "count", "4" }
                },
                Payloads = new List<SkillDefPayloadV3>()
            };

            float speed = Ramp(30f, SkillIntegralRates.ProjectileSpeedFree,
                SkillIntegralRates.ProjectileSpeedStep, SkillIntegralRates.ProjectileSpeedCostPerStep);
            float hit = Ramp(1.5f, SkillIntegralRates.ProjectileHitRadiusFree,
                SkillIntegralRates.ProjectileHitRadiusStep, SkillIntegralRates.ProjectileHitRadiusCostPerStep);
            float expected = speed + hit + 3f * SkillIntegralRates.ProjectileCountCostPerShot;
            Assert.Equal(expected, SkillForgeIntegralRules.Estimate(def).GeometryCost, 4);
        }

        [Fact]
        public void E_ChannelSeconds_CreditsReadDeliveryParamsForCarrier()
        {
            // 引导段产分：载体形态下也必须读 delivery_params.duration（否则引导段产分恒 0）
            SkillDefV3 channel = ChannelShot(6f, 0.5f, 1f);
            channel.SpiritDrainPerSec = 11f;
            channel.DeliveryParams["lock_move"] = "1";
            SkillDefV3 plain = ChannelShot(6f, 0.5f, 1f);
            plain.SpiritDrainPerSec = 11f;
            plain.DeliveryParams.Remove(SkillChannelCarrierRules.ChannelHoldParamKey);

            float withChannel = SkillForgeIntegralRules.Estimate(channel).Credits;
            float withoutChannel = SkillForgeIntegralRules.Estimate(plain).Credits;
            Assert.True(withChannel > withoutChannel + 1f, "引导载体行的引导段产分必须被记入（>= 时长/3 + 扣魂产分）");
        }

        // ============================================================================================
        // ⑥ lint：引导修饰键必须被识别（否则开关技/时机/引导矩阵三类误判）
        // ============================================================================================

        [Fact]
        public void F_Lint_TogglePlusChannelCarrier_IsRed()
        {
            var def = ChannelShot(6f, 0.5f, 1f);
            def.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 2f,
                DrainResource = SkillResourceKind.Spirit,
                MaxDuration = 20f,
                OffPayloads = new List<SkillDefPayloadV3>()
            };
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RToggleChannelConflict);
        }

        [Fact]
        public void F_Lint_ChannelCarrierConsumesTargetingPhaseAndChannelMatrix()
        {
            var def = ChannelShot(6f, 0.5f, 1f);
            def.TargetParams = new Dictionary<string, string>(StringComparer.Ordinal) { { "targeting_phase", "release" } };
            def.Channel = new SkillDefChannelV3 { MovePolicy = "locked" };

            List<SkillDefLintIssue> issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YTargetingPhaseNotConsumedByShape);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YChannelMatrixNotConsumedByShape);
        }

        [Fact]
        public void F_Lint_ChannelCarrierOnUndispatchedCarrier_IsRed()
        {
            // 绕过语法层直构（编辑器/手写 JSON/模板种子）：引导标记 + 区域载体 = 死配置 ⇒ 红
            var def = ChannelShot(6f, 0.5f, 1f);
            def.Delivery = SkillDelivery.PersistentZone;
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RChannelCarrierNotDispatched);

            // 反向：projectile 载体（有派发器）不报这条
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ChannelShot(6f, 0.5f, 1f)).Issues,
                i => i.Code == SkillDefV3Lint.RChannelCarrierNotDispatched);
        }

        [Fact]
        public void F_Lint_ChannelCarrierMissingDuration_IsRed()
        {
            var def = ChannelShot(6f, 0.5f, 1f);
            def.DeliveryParams.Remove("duration");
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing && i.Message.Contains("duration"));
        }

        // ============================================================================================
        // ⑦ 运行期单结算结构锁（灾难点②：禁双份伤害）
        // ============================================================================================

        [Fact]
        public void G_ChannelPulse_DispatchesCarrierInsteadOfDirectSettlement()
        {
            string src = ReadSource("src", "DdPrimitiveChannel.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private void ExecutePulseWith(SkillTargetSelection sel)");

            // projectile 载体分支必须存在且用 SpawnVolley
            Assert.Contains("SkillDelivery.Projectile", body);
            int spawnAt = body.IndexOf("DdPrimitiveProjectile.SpawnVolley(_ctx);", StringComparison.Ordinal);
            Assert.True(spawnAt > 0, "逐 tick 派发器缺失：载体=projectile 必须 SpawnVolley");

            // 直结算只允许出现在 else 分支（两处同调 = 双份伤害）
            int directAt = body.IndexOf("SkillPayloadExecutor.ExecutePayloads", StringComparison.Ordinal);
            Assert.True(directAt > spawnAt, "直结算必须排在载体派发分支之后（else 分支）");
            Assert.Equal(directAt, body.LastIndexOf("SkillPayloadExecutor.ExecutePayloads", StringComparison.Ordinal));
            Assert.DoesNotContain("ExecutePayloads(_ctx, sel.Characters, center, scale);\n                    DdPrimitiveProjectile", body);
        }

        [Fact]
        public void G_Runner_HasChannelBridgeAndPresentationGuardUsesIt()
        {
            string src = ReadSource("src", "SkillPrimitiveRunner.cs");
            // 桥：switch 之前（同 IsReactive 先例）
            Assert.Contains("else if (plan.Delivery.IsChannel)", src);
            int bridgeAt = src.IndexOf("else if (plan.Delivery.IsChannel)", StringComparison.Ordinal);
            int switchAt = src.IndexOf("switch (plan.Delivery.Kind)", StringComparison.Ordinal);
            Assert.True(bridgeAt > 0 && switchAt > bridgeAt, "IsChannel 桥必须在 switch 之前");

            // 表现守卫同口径（新编码 Kind=Projectile 不得绕过）
            Assert.Contains("if (!plan.Delivery.IsChannel)", src);
            Assert.DoesNotContain("if (plan.Delivery.Kind != SkillDelivery.ChannelHold)\n            {\n                PlayPresentation(ctx);", src);
        }

        [Fact]
        public void G_ChannelTickDefault_SingleSourced()
        {
            // 运行期与积分共用同一个缺省常量（0.5s）；字面量 0.5f 不得再出现在 InitFromPlan
            string src = ReadSource("src", "DdPrimitiveChannel.cs");
            Assert.Contains("SkillChannelCarrierRules.ChannelTickDefaultSeconds", src);
            Assert.Equal(0.5f, SkillChannelCarrierRules.ChannelTickDefaultSeconds, 3);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>引导×投射物的完整定义（duration/tick/count 为参数；默认带 damage 块）。</summary>
        private static SkillDefV3 ChannelShot(float duration, float interval, float count)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                Slot = 2,
                DmgScale = 1f,
                Delivery = SkillDelivery.Projectile,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { SkillChannelCarrierRules.ChannelHoldParamKey, "1" },
                    { "duration", duration.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    { "speed", "24" },
                    { "count", count.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                },
                Payloads = new List<SkillDefPayloadV3>
                {
                    new SkillDefPayloadV3
                    {
                        Kind = SkillPayloadKind.Damage,
                        Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" }, { "type", "slash" } }
                    }
                }
            };
            if (interval > 0f)
                def.DeliveryParams["interval"] = interval.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return def;
        }

        private static float Ramp(float value, float free, float step, float costPerStep)
        {
            if (value <= free) return 0f;
            return (float)Math.Ceiling((value - free) / step) * costPerStep;
        }

        private static ForgeJsonValue BuildLegacyActive(string skillId, string delivery)
        {
            ForgeJsonValue node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", skillId);
            node.SetNumber("def_version", 1);
            node.SetString("name", skillId);
            node.SetString("targeting", "self");
            node.Set("target_params", ForgeJsonValue.NewObject());
            node.SetString("delivery", delivery);
            node.Set("delivery_params", ForgeJsonValue.NewObject());
            node.Set("payloads", ForgeJsonValue.NewArray());
            node.Set("empower", ForgeJsonValue.NewObject());
            node.SetBool("desc_auto", true);
            return node;
        }

        private static ForgeJsonValue MigrateOneRow(ForgeJsonValue row)
        {
            string error;
            ForgeJsonValue staged;
            Assert.True(TryMigrateRow(row, out staged, out error), error);
            return staged;
        }

        private static bool TryMigrateRow(ForgeJsonValue row, out ForgeJsonValue staged, out string error)
        {
            staged = null;
            error = null;
            var lib = ForgeJsonValue.NewObject();
            lib.SetNumber("version", 1);
            var skills = ForgeJsonValue.NewArray();
            skills.ArrayAdd(row);
            lib.Set("skills", skills);

            string stagedText;
            ForgeMigrationReport report;
            if (!ForgeSkillMigrator.TryMigrateLibrary(lib.ToJson(), out stagedText, out report, out error)) return false;

            List<ForgeJsonValue> defs;
            int version;
            if (!ForgeSkillJson.TryParseLibrary(stagedText, out defs, out version, out error)) return false;
            if (defs.Count != 1) { error = "迁移产物条数不是 1"; return false; }
            staged = defs[0];
            return true;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return Utf8NoBom.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
