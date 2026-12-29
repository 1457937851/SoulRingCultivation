using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // ForgePanelLayerMap（片 5a 映射 catalog）xUnit 锁
    // 锁面：
    //   M1 覆盖：129 条绑定 = meta 128 + dmg_scale 主旋钮；meta 行逐条有且仅有一条；层名合法
    //   M2 线往返（双向）：每条直接落点 → TryWrite → Serialize → JSON 路径命中 → 反序列化 → TryRead 命中
    //   M3 派生键语义：trigger.kind / delivery.common.kind / dash.mode / drain_resource
    //   M4 结构规则 9 例存在且内容对位（编号唯一、v3 侧/五层侧/写侧非空）
    //   M5 反向投影全枚举（R3）：11 投送 wire + 15 块 kind + 9 目标 wire = 35 行，legacy 判定逐条
    //   M6 三簇单写点（A/B/C）：真源/写点/别名字段非空且点名
    //   M7 簇 A 行为：execute 开关三元组 / 关态 verbatim / 首块投影 / 无块警告
    //   M8 簇 B 行为（R1）：优先序读 / 键存在写它 / 缺键写 target / 双键异值 / 禁删键
    //   M9 簇 C 行为：empower 别名视图写同键读同值
    //   M10 D1 verbatim：额外键写后往返幸存（数据层断言）
    //   M11 S1：allies_radius 自动 center=target
    //   M12 无落点键诚实清单（6 条：旧 5 条 + 积分片 b 的 boost_total 派生行）+ 未知键读写 false
    //
    // 本类只读静态表 + 自建定义，不挂 [Collection]（无进程级静态账本消费）。
    // ============================================================================================
    public class ForgePanelLayerMapTests
    {
        // ---- M1 覆盖 ----

        [Fact]
        public void M1_BindingCoverage_MatchesMetaTableExactly()
        {
            // 批 C P3b（toggle 单源）：delivery.zone.toggle_origin 加绑定 ⇒ 129 → 130（metaBacked 128 → 129）。
            // D22/F10（charge_release 蓄力齐放）：delivery.projectile 加绑定 ⇒ 130 → 131（metaBacked 129 → 130）。
            // 区域跟随恢复批（zone-follow）：delivery.zone.follow_caster 加绑定 ⇒ 131 → 132（metaBacked 130 → 131）。
            // 被动条件细化批（passive-condition-tiering）：passive.include_self 加绑定 ⇒ 132 → 133（metaBacked 131 → 132）。
            Assert.Equal(133, ForgePanelLayerMap.Bindings.Count);

            int metaBacked = 0;
            foreach (ForgeLayerBinding b in ForgePanelLayerMap.Bindings)
            {
                if (b.MetaBacked) metaBacked++;
                Assert.Contains(b.Layer, ForgeFieldMetaTable.LayerNames);
            }
            Assert.Equal(132, metaBacked);
            Assert.Equal(132, ForgeFieldMetaTable.All.Count);

            // meta 行逐条命中且唯一
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ForgeFieldMeta meta in ForgeFieldMetaTable.All)
            {
                Assert.True(seen.Add(meta.Layer + "\u0001" + meta.Field), "meta 重复行：" + meta.Layer + "/" + meta.Field);
                ForgeLayerBinding b = ForgePanelLayerMap.Find(meta.Layer, meta.Field);
                Assert.True(b != null, "meta 行无落点：" + meta.Layer + "/" + meta.Field);
                Assert.True(b.MetaBacked, "meta 行被标成表外：" + meta.Layer + "/" + meta.Field);
            }

            // 绑定里除 dmg_scale 外都是 meta 行（防暗中加私货）
            int extra = 0;
            foreach (ForgeLayerBinding b in ForgePanelLayerMap.Bindings)
            {
                if (b.MetaBacked) continue;
                extra++;
                Assert.Equal(ForgeFieldMetaTable.LayerCommon, b.Layer);
                Assert.Equal(ForgePanelLayerMap.FieldDmgScale, b.Field);
                Assert.Equal("dmg_scale", b.Path);   // 根层 verbatim
            }
            Assert.Equal(1, extra);
        }

        [Fact]
        public void M1b_UnmappedBindings_AreTheDocumentedTwo()
        {
            var unmapped = ForgePanelLayerMap.Bindings
                .Where(b => b.Slot == ForgeV3Slot.Unmapped)
                .Select(b => b.Layer + "/" + b.Field)
                .OrderBy(s => s, StringComparer.Ordinal)
                .ToArray();

            // 批 B3：guide_orbit / orbit_facing 已接线到 delivery_params（不再是无落点）⇒ 6 项 → 4 项
            // 批 C P3c：delivery.projectile/spread 的 meta 行整行撤走（零载体假控件）⇒ 4 项 → 3 项
            // S5b（2026-12-17）：trigger/trigger_point 已接线到 empower.trigger_point ⇒ 3 项 → 2 项
            Assert.Equal(new[]
            {
                "common/boost_total",
                "effect.dash/return_window"
            }, unmapped);

            foreach (string id in unmapped)
            {
                string[] parts = id.Split('/');
                string value;
                Assert.False(ForgePanelLayerMap.TryRead(BaseDef(), parts[0], parts[1], out value), "无落点键不得可读：" + id);
                Assert.False(ForgePanelLayerMap.TryWrite(BaseDef(), parts[0], parts[1], "1"), "无落点键不得可写：" + id);
            }
        }

        [Fact]
        public void M1b2_OrbitBindings_AreDeliveryParamsReadWrite()
        {
            // 批 B3：两键从 Unmapped 升成真落点（delivery_params 字典）
            ForgeLayerBinding guide = ForgePanelLayerMap.Find("delivery.projectile", "guide_orbit");
            Assert.NotNull(guide);
            Assert.Equal(ForgeV3Slot.DeliveryParam, guide.Slot);
            Assert.Equal("delivery_params.guide_orbit", guide.Path);

            ForgeLayerBinding facing = ForgePanelLayerMap.Find("delivery.projectile", "orbit_facing");
            Assert.NotNull(facing);
            Assert.Equal(ForgeV3Slot.DeliveryParam, facing.Slot);
            Assert.Equal("delivery_params.orbit_facing", facing.Path);

            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.Projectile;
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.projectile", "guide_orbit", "1"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.projectile", "orbit_facing", "down"));
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, "delivery.projectile", "guide_orbit", out value));
            Assert.Equal("1", value);
            Assert.True(ForgePanelLayerMap.TryRead(def, "delivery.projectile", "orbit_facing", out value));
            Assert.Equal("down", value);
        }

        [Fact]
        public void M1c_UnknownKey_ReadWriteFalse()
        {
            string value;
            Assert.False(ForgePanelLayerMap.TryRead(BaseDef(), "target", "no_such_field", out value));
            Assert.False(ForgePanelLayerMap.TryWrite(BaseDef(), "target", "no_such_field", "1"));
            Assert.Null(ForgePanelLayerMap.Find("target", "no_such_field"));
        }

        // ---- M0 反发明：键名必须被 v3 语法层/序列化真源认得（防「自洽但写偏」） ----

        [Fact]
        public void M0_Keys_AreKnownToV3WireLayer()
        {
            SkillDefV3 def = BaseDef();
            ForgeJsonValue root;
            string error;
            Assert.True(ForgeSkillJson.TryParse(SkillDefV3Json.Serialize(def), out root, out error), error);

            int checkedCount = 0;
            foreach (ForgeLayerBinding b in ForgePanelLayerMap.Bindings)
            {
                switch (b.Slot)
                {
                    case ForgeV3Slot.RootKind:
                        Assert.NotNull(root.Member("type"));
                        break;
                    case ForgeV3Slot.RootTargeting:
                        Assert.NotNull(root.Member("targeting"));
                        break;
                    case ForgeV3Slot.RootCostItem:
                        Assert.NotNull(root.Member("cost_item").Member("prefab"));
                        break;
                    case ForgeV3Slot.PayloadTiming:
                        Assert.NotNull(root.Member("payloads").Items[0]);   // 块存在（timing 缺键 = 未设）
                        break;
                    case ForgeV3Slot.PassiveCondition:
                        Assert.NotNull(root.Member("passive_condition").Member(b.Key));
                        break;
                    case ForgeV3Slot.RootNumber:
                    case ForgeV3Slot.RootString:
                        // 积分片 b（C6 条件序列化）：boost_points / over_absorb_year 缺省**不写键**（哈希锁定）。
                        // 故这里不能直接 Assert.NotNull：先锁「缺省态缺席」，再写入非缺省值锁「键真出现在 JSON 真源」
                        // （防字段名写偏 + 条件写永不出现 ⇒ 面板改得动但序列化丢了）。
                        if (SkillDefFieldMetaTable.IsConditionalTopLevel(b.Key))
                        {
                            Assert.Null(root.Member(b.Key));
                            string ignored;
                            string probe = ProbeValue(b, out ignored);
                            Assert.True(ForgePanelLayerMap.TryWrite(def, b.Layer, b.Field, probe),
                                "条件写失败：" + b.Layer + "/" + b.Field);
                            Assert.NotNull(Reparse(def).Member(b.Key));
                            break;
                        }
                        Assert.NotNull(root.Member(b.Key));   // 根键真实存在（JSON 真源）
                        break;
                    case ForgeV3Slot.RootBoostKind:
                        // 同上是条件键（缺省 none 不写）：缺省缺席 + 写入后必现
                        Assert.Null(root.Member("boost_kind"));
                        Assert.True(ForgePanelLayerMap.TryWrite(def, b.Layer, b.Field, "damage"));
                        Assert.NotNull(Reparse(def).Member("boost_kind"));
                        break;
                    case ForgeV3Slot.TargetParam:
                        Assert.Contains(b.Key, SkillParamRules.TargetParamKeys);
                        break;
                    case ForgeV3Slot.DeliveryParam:
                        Assert.Contains(b.Key, SkillParamRules.DeliveryParamKeys);
                        break;
                    case ForgeV3Slot.PayloadParam:
                        {
                            string kindWire = ForgePanelLayerMap.KindWireOfLayer(b.Layer);
                            SkillPayloadKind kind;
                            Assert.True(SkillV2Enums.TryParsePayloadKind(kindWire, out kind), kindWire);
                            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(kind, b.Key),
                                "payload 键不被该 kind 消费：" + kindWire + "/" + b.Key);
                            break;
                        }
                    case ForgeV3Slot.EmpowerNumber:
                    case ForgeV3Slot.EmpowerWindowType:
                        Assert.NotNull(root.Member("empower").Member(b.Key));
                        break;
                    case ForgeV3Slot.EmpowerTriggerPoint:
                        // S5b：缺省 on_hit 省略（旧定义逐字节不变）；写入 on_swing_end 后键必现
                        Assert.Null(root.Member("empower").Member(b.Key));
                        {
                            string ignoredTp;
                            string tpProbe = ProbeValue(b, out ignoredTp);
                            Assert.True(ForgePanelLayerMap.TryWrite(def, b.Layer, b.Field, tpProbe),
                                "条件写失败：" + b.Layer + "/" + b.Field);
                            Assert.NotNull(Reparse(def).Member("empower").Member(b.Key));
                        }
                        break;
                    case ForgeV3Slot.ChannelString:
                        Assert.NotNull(root.Member("channel").Member(b.Key));
                        break;
                    case ForgeV3Slot.PassiveTrigger:
                        Assert.NotNull(root.Member("trigger"));
                        break;
                    default:
                        continue;
                }
                checkedCount++;
            }
            Assert.True(checkedCount >= 100, "反发明锁覆盖过少：" + checkedCount);
            // 口径：111/112 直接落点（批 B3 把 guide_orbit/orbit_facing 从 Unmapped 升成 DeliveryParam ⇒ +2）
            // ——唯一漏项是 PayloadKind（块级键，落 default: continue 跳过），
            // 由 M2b 首块规则（M2b_PayloadKindAndTiming_FirstBlockRule）另行锁。本锁不是「110 条全覆盖」。
            // 批 C P3b（toggle 单源）：delivery.zone 加 toggle_origin 绑定（129→130 中 1 条直接落点）⇒ 113→114。
            // 批 C P3c（撤 spread/补 interval）：撤掉的是 Unmapped（spread，不算直接落点）、补上的是 DeliveryParam
            // （interval）⇒ 直接落点 114 → 115；绑定总数仍 130（一增一减）。
            // D22/F10：delivery.projectile.charge_release（DeliveryParam，计）⇒ 116 → 117。
            // 区域跟随恢复批（zone-follow）：delivery.zone.follow_caster（DeliveryParam，计）⇒ 117 → 118。
            // 被动条件细化批（passive-condition-tiering）：passive.include_self（PassiveCondition，计）⇒ 118 → 119。
            Assert.Equal(119, checkedCount);
        }

        // ---- M0b 关键路径点锁（拍板值：键名写偏即红，防「合法但写错键」） ----

        [Fact]
        public void M0b_CriticalMappings_PointLocked()
        {
            AssertPath("target", "radius", "target_params.radius");
            AssertPath("target", "kind", "targeting");
            AssertPath("delivery.common", "kind", "delivery.common.kind（派生）");
            AssertPath("delivery.zone", "radius", "delivery_params.radius > target_params.radius（优先序）");
            AssertPath("delivery.zone", "trigger_on_enter", "delivery_params.trigger_on_enter");
            AssertPath("trigger", "duration", "delivery_params.duration");
            AssertPath("trigger", "move_policy", "delivery_params.lock_move");
            AssertPath("trigger", "release_mode", "channel.release_mode");
            AssertPath("trigger", "charges", "delivery_params.charges");
            AssertPath("trigger", "hit_timing", "delivery_params.hit_timing");
            AssertPath("trigger", "trigger_point", "empower.trigger_point");
            AssertPath("trigger", "window_time", "empower.window_time");
            AssertPath("common", "charges", "charges");
            AssertPath("common", "cost_item", "cost_item{prefab,count}");
            AssertPath("common", "dmg_scale", "dmg_scale");
            AssertPath("delivery.projectile", "hit_radius", "delivery_params.hit_radius");
            AssertPath("delivery.projectile", "scale", "delivery_params.weapon_scale");
            AssertPath("delivery.chain", "radius", "delivery_params.radius");
            AssertPath("effect.damage", "scale", "payloads[].params.scale");
            AssertPath("effect.damage", "execute", "finisher_window.execute（簇 A）");
            AssertPath("effect.apply_buff", "attack_charges", "payloads[].params.attack_charges");
            AssertPath("effect.dash", "form", "delivery_params.mode");
            AssertPath("effect.summon", "unit", "payloads[].params.unit");
            AssertPath("effect.teleport_targets", "destination_mode", "payloads[].params.destination_mode");
            AssertPath("passive", "trigger", "trigger");
            AssertPath("passive", "hp_pct", "passive_condition.hp_pct");
            AssertPath("passive", "include_self", "passive_condition.include_self");
            AssertPath("passive", "effects.stat", "passive_effects.<stat>");
        }

        // ---- M2 线往返（双向） ----

        [Fact]
        public void M2_WireRoundTrip_EveryDirectBinding()
        {
            int checkedCount = 0;
            foreach (ForgeLayerBinding b in ForgePanelLayerMap.Bindings)
            {
                if (!IsDirectSlot(b.Slot)) continue;
                if (b.Slot == ForgeV3Slot.PayloadKind) continue;   // 块级键：换 kind 会让同组断言错位，单测 M2b

                SkillDefV3 def = BaseDef();
                string probe = ProbeValue(b, out string expectedWire);
                Assert.True(ForgePanelLayerMap.TryWrite(def, b.Layer, b.Field, probe),
                    "写失败：" + b.Layer + "/" + b.Field + " → " + b.Path);

                string json = SkillDefV3Json.Serialize(def);
                ForgeJsonValue node;
                string error;
                Assert.True(ForgeSkillJson.TryParse(json, out node, out error), "序列化产物不可解析：" + error);

                ForgeJsonValue at = Navigate(node, b);
                Assert.True(at != null, "JSON 路径不存在：" + b.Path + "（" + b.Layer + "/" + b.Field + "）");
                AssertSameValue(expectedWire, WireText(at), b);

                SkillDefV3 back;
                Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), "反序列化失败：" + error);
                string read;
                Assert.True(ForgePanelLayerMap.TryRead(back, b.Layer, b.Field, out read),
                    "读失败：" + b.Layer + "/" + b.Field);
                AssertSameValue(expectedWire, read, b);
                checkedCount++;
            }
            // 直接落点条目数 = 129 − 派生/复合/簇B/无落点（复算：113；批 B3 接线两键 +2；113 条直接落点中 PayloadKind 归 M2b 首块规则，本锁跳过）
            // 批 C P3b（toggle 单源）：delivery.zone 加 toggle_origin 绑定（129→130 中 1 条直接落点）⇒ 113→114。
            // 批 C P3c：−spread（Unmapped，不计直接落点）+interval（DeliveryParam，计）⇒ 115。
            // S5b：trigger_point（EmpowerTriggerPoint，计）⇒ 116。
            // D22/F10：charge_release（DeliveryParam，计）⇒ 117。
            // 区域跟随恢复批（zone-follow）：follow_caster（DeliveryParam，计）⇒ 118。
            // 被动条件细化批（passive-condition-tiering）：include_self（PassiveCondition，计）⇒ 119。
            Assert.Equal(119, checkedCount);
        }

        [Fact]
        public void M2c_OverAbsorbYear_IntegerWire_ConditionalSerialization()
        {
            // 积分片 c（A3 收口）：over_absorb_year 落根层整数键；缺省 0 **不写键**（C6 条件序列化，
            // 内置 1082 条全缺省 ⇒ 逐字节不变、哈希逐条不变）。
            SkillDefV3 def = BaseDef();
            Assert.True(ForgePanelLayerMap.TryWrite(def, "common", "over_absorb_year", "0"));
            Assert.Equal(0, def.OverAbsorbYear);
            Assert.DoesNotContain("over_absorb_year", SkillDefV3Json.Serialize(def));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "common", "over_absorb_year", "400"));
            Assert.Equal(400, def.OverAbsorbYear);
            Assert.Contains("over_absorb_year", SkillDefV3Json.Serialize(def));

            string read;
            Assert.True(ForgePanelLayerMap.TryRead(def, "common", "over_absorb_year", out read));
            Assert.Equal("400", read);

            // 负数（int 年）拒写且不改值；非数字同样拒写
            Assert.False(ForgePanelLayerMap.TryWrite(def, "common", "over_absorb_year", "-1"));
            Assert.Equal(400, def.OverAbsorbYear);
            Assert.False(ForgePanelLayerMap.TryWrite(def, "common", "over_absorb_year", "abc"));
            Assert.Equal(400, def.OverAbsorbYear);
        }

        [Fact]
        public void M2b_PayloadKindAndTiming_FirstBlockRule()
        {
            SkillDefV3 def = BaseDef();
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.common", "kind", "cleanse"));
            Assert.Equal(SkillPayloadKind.Cleanse, def.Payloads[0].Kind);
            string kind;
            Assert.True(ForgePanelLayerMap.TryRead(def, "effect.common", "kind", out kind));
            Assert.Equal("cleanse", kind);

            // ⑤ per_tick 只对 damage / heal_resource 块开放（判据单源 SkillZoneTimingRules.IsPerTickKindAllowed）：
            // 此处块是 cleanse ⇒ 写 per_tick 被拒（不改旧值）；切回 damage 后可写。
            Assert.False(ForgePanelLayerMap.TryWrite(def, "effect.common", "timing", "per_tick"));
            Assert.Null(def.Payloads[0].Timing);
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.common", "kind", "damage"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.common", "timing", "per_tick"));
            Assert.Equal("per_tick", def.Payloads[0].Timing);
            // 空值 = 删键态（≠ on_cast，序列化口径）
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.common", "timing", ""));
            Assert.Null(def.Payloads[0].Timing);
        }

        // ---- M3 派生键 ----

        [Fact]
        public void M3_TriggerKind_DerivedFromDeliveryAndModifier()
        {
            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.Instant;
            Assert.Equal("instant", Read(def, "trigger", "kind"));

            def.Delivery = SkillDelivery.Projectile;
            Assert.Equal("instant", Read(def, "trigger", "kind"));
            Assert.Equal("projectile", Read(def, "delivery.common", "kind"));

            def.Delivery = SkillDelivery.ChannelHold;
            Assert.Equal("channel_hold", Read(def, "trigger", "kind"));
            Assert.Equal("instant", Read(def, "delivery.common", "kind"));

            def.Delivery = SkillDelivery.Empower;
            Assert.Equal("empower", Read(def, "trigger", "kind"));
            Assert.Equal("instant", Read(def, "delivery.common", "kind"));

            // empower 载 launch_projectile ⇒ 投送层显示投射物（结构规则 ③；S5a 恢复）
            def.Empower.AttackPayload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            Assert.Equal("projectile", Read(def, "delivery.common", "kind"));

            // legacy reactive 占槽 wire ⇒ 受击（R3 投影，镜像 B6）
            def.Delivery = SkillDelivery.ReactiveWindow;
            Assert.Equal("reactive_window", Read(def, "trigger", "kind"));

            // B6 载体形态：delivery 是载体 + delivery_params 修饰键
            def.Delivery = SkillDelivery.PersistentZone;
            def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            Assert.Equal("reactive_window", Read(def, "trigger", "kind"));
            Assert.Equal("persistent_zone", Read(def, "delivery.common", "kind"));
        }

        [Fact]
        public void M3b_TriggerKindWrite_MovesCarrierAndModifiers()
        {
            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.Empower;
            def.Empower = null;

            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "channel_hold"));
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);

            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "empower"));
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);   // 缺字典按缺省建（簇 C 单源，不另存）
            Assert.Equal(SkillDefWindowType.Time, def.Empower.WindowType);

            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "reactive_window"));
            Assert.Equal(SkillDelivery.Instant, def.Delivery);   // 载体仍在档，受击用修饰键表达
            Assert.Equal("1", def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey]);
            Assert.Equal(ForgeModelDefaults.TriggerHitTiming, def.DeliveryParams[SkillReactiveRules.HitTimingParamKey]);
            Assert.Equal("5", def.DeliveryParams["window"]);
            Assert.Equal("1", def.DeliveryParams["charges"]);

            // 回 instant：摘标记键（否则运行期仍按受击走）
            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "instant"));
            Assert.False(def.DeliveryParams.ContainsKey(SkillReactiveRules.ReactiveWindowParamKey));
            Assert.False(ForgePanelLayerMap.TryWrite(def, "trigger", "kind", "swing_launch"));
        }

        [Fact]
        public void M3c_DeliveryKindWrite_RespectsCarrierSlots()
        {
            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.Instant;
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "projectile"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "chain_jump"));
            Assert.Equal(SkillDelivery.ChainJump, def.Delivery);

            // legacy wire 禁写入（模块组装化批 B4：`dash_move` 已恢复为可写载体 ⇒ 从本负锁移出，正向锁见 M3d）
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "multi_hit"));
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "swing_launch"));

            // 模块组装化批 B2：引导回触发层后投送槽解放 —— 载体 instant / projectile 都开闸
            // （projectile ⇒ 载体 + delivery_params.channel_hold="1"），区域/连锁仍拒（无逐 tick 派发语义）
            def.Delivery = SkillDelivery.ChannelHold;
            def.DeliveryParams["duration"] = "6";
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "projectile"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.Equal("1", def.DeliveryParams[SkillChannelCarrierRules.ChannelHoldParamKey]);
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "persistent_zone"));
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "chain_jump"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "instant"));
            Assert.Equal(SkillDelivery.ChannelHold, def.Delivery);

            // empower 载体恒 instant；projectile 走逆合成（单块槽）
            def.Delivery = SkillDelivery.Empower;
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "persistent_zone"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.common", "kind", "instant"));
        }

        [Fact]
        public void M3d_DashVirtualBlock()
        {
            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.DashMove;
            def.DeliveryParams["speed"] = "20";
            Assert.True(ForgePanelLayerMap.HasDashBlock(def));
            Assert.Equal("step", Read(def, "effect.dash", "mode"));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.dash", "mode", "instant"));
            Assert.False(def.DeliveryParams.ContainsKey("speed"));
            Assert.Equal("instant", Read(def, "effect.dash", "mode"));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.dash", "mode", "step"));
            Assert.Equal("20", def.DeliveryParams["speed"]);
        }

        [Fact]
        public void M3e_ProjectileShapeComposite()
        {
            SkillDefV3 def = BaseDef();
            string firstWeapon = SkillVanillaWeaponCatalog.Entries[0].Prefab;
            Assert.True(ForgePanelLayerMap.TryWriteProjectileShape(def, ForgeShapeCatalog.KindWeapon, firstWeapon));
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey));

            string shape;
            Assert.True(ForgePanelLayerMap.TryReadProjectileShape(def, out shape));
            Assert.StartsWith(ForgeShapeCatalog.KindWeapon + ":", shape);

            // 换到原版投射物造型：旧键清理、新键成对写入（禁单键写）
            string firstProjectile = SkillVanillaProjectileCatalog.Entries[0].Prefab;
            Assert.True(ForgePanelLayerMap.TryWriteProjectileShape(def, ForgeShapeCatalog.KindVanilla, firstProjectile));
            Assert.False(def.DeliveryParams.ContainsKey(SkillVanillaWeaponCatalog.ParamKey));
            Assert.True(def.DeliveryParams.ContainsKey(SkillVanillaProjectileCatalog.ParamKey));

            Assert.False(ForgePanelLayerMap.TryWriteProjectileShape(def, ForgeShapeCatalog.KindVanilla, "no_such_prefab"));
            Assert.False(ForgePanelLayerMap.TryWrite(def, "delivery.projectile", "shape", "x"));
        }

        [Fact]
        public void M3f_EmpowerLaunchComposition_SingleBlockSlot()
        {
            // S5a 恢复自 4c8d08fa^：工坊写侧 empower×projectile 逆合成 + 单块槽约束。
            SkillDefV3 def = BaseDef();
            def.Delivery = SkillDelivery.Empower;
            def.Payloads.Clear();
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "2.5";
            dmg.Params["type"] = "frost";
            def.Payloads.Add(dmg);

            string error;
            Assert.True(ForgePanelLayerMap.TryComposeEmpowerLaunch(def, out error), error);
            Assert.Empty(def.Payloads);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, def.Empower.AttackPayload.Kind);
            Assert.Equal("2.5", def.Empower.AttackPayload.Params["scale"]);
            Assert.Equal("frost", def.Empower.AttackPayload.Params["type"]);
            Assert.Equal(SkillLaunchParams.DirectionAuto, def.Empower.AttackPayload.Params["direction"]);
            Assert.Equal("projectile", Read(def, "delivery.common", "kind"));

            // 两块 ⇒ 拒（v3 单槽禁丢块）
            var def2 = BaseDef();
            def2.Delivery = SkillDelivery.Empower;
            def2.Payloads.Clear();
            def2.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def2.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot });
            Assert.False(ForgePanelLayerMap.TryComposeEmpowerLaunch(def2, out error));
            Assert.Contains("恰有一个伤害块", error);
        }

        // S5a 负锁：launch_projectile 运行期恢复，但**不**成为 v4 可编辑独立效果块（仍只读 legacy 投影，
        // 只通过 empower×projectile 逆合成承载）。
        [Fact]
        public void M3g_LaunchProjectileKind_StaysReadOnlyLegacyProjection()
        {
            Assert.False(ForgePanelLayerMap.ProjectionOf("payload_kind", "launch_projectile").HasProjection);
            Assert.False(ForgePanelLayerMap.IsOpenPayloadKind("launch_projectile"));
        }

        // ---- M4 结构规则 ----

        [Fact]
        public void M4_StructRules_NineCases_Complete()
        {
            Assert.Equal(9, ForgePanelLayerMap.StructRules.Count);
            Assert.Equal(new[] { "①", "②", "③", "④", "⑤", "⑥", "⑦", "⑧", "⑨" },
                ForgePanelLayerMap.StructRules.Select(r => r.Id).ToArray());
            foreach (ForgeStructRule r in ForgePanelLayerMap.StructRules)
            {
                Assert.False(string.IsNullOrEmpty(r.Title), r.Id + " 缺标题");
                Assert.False(string.IsNullOrEmpty(r.V3Side), r.Id + " 缺 v3 侧");
                Assert.False(string.IsNullOrEmpty(r.FiveLayerSide), r.Id + " 缺五层侧");
                Assert.False(string.IsNullOrEmpty(r.WriteRule), r.Id + " 缺写侧规则");
            }
            // 逐条点名（防「改写成空壳」）
            Assert.Contains("finisher_window", Rule("④").V3Side);
            Assert.Contains("dash_move", Rule("②").V3Side);
            Assert.Contains("attack_payload", Rule("③").V3Side);
            Assert.Contains("delivery_params.radius", Rule("⑤").WriteRule);
            Assert.Contains("spirit_drain_per_sec", Rule("⑥").V3Side);
            Assert.Contains("delivery_params.charges", Rule("⑧").V3Side);
            Assert.Contains("反向投影", Rule("⑨").Title);
        }

        // ---- M5 反向投影全枚举 ----

        // ---- M6 三簇单写点 ----

        [Fact]
        public void M6_SingleWriteClusters_ABCPinned()
        {
            Assert.Equal(3, ForgePanelLayerMap.SingleWriteClusters.Count);
            Assert.Equal(new[] { "A", "B", "C" }, ForgePanelLayerMap.SingleWriteClusters.Select(c => c.Id).ToArray());
            foreach (ForgeSingleWriteCluster c in ForgePanelLayerMap.SingleWriteClusters)
            {
                Assert.False(string.IsNullOrEmpty(c.TruthSource), c.Id + " 缺真源");
                Assert.False(string.IsNullOrEmpty(c.WritePoint), c.Id + " 缺写点");
                Assert.False(string.IsNullOrEmpty(c.AliasView), c.Id + " 缺别名视图");
                Assert.False(string.IsNullOrEmpty(c.Forbidden), c.Id + " 缺禁令");
            }
            Assert.Contains("finisher_window", ForgePanelLayerMap.SingleWriteClusters.Single(c => c.Id == "A").TruthSource);
            Assert.Contains("d.radius", ForgePanelLayerMap.SingleWriteClusters.Single(c => c.Id == "B").TruthSource);
            Assert.Contains("empower", ForgePanelLayerMap.SingleWriteClusters.Single(c => c.Id == "C").TruthSource);
        }

        // ---- M7 簇 A ----

        [Fact]
        public void M7_ExecuteCluster_ToggleOnNeutralizesBlockScale()
        {
            SkillDefV3 def = BaseDef();
            def.Payloads.Clear();
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "2.5";
            dmg.Params["type"] = "slash";
            def.Payloads.Add(dmg);

            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, true));
            Assert.Equal("1", Read(def, "effect.damage", "execute"));
            Assert.Equal("0.3", Read(def, "effect.damage", "hp_threshold"));
            Assert.Equal("2.5", Read(def, "effect.damage", "scale"));
            Assert.Equal(2.5f, def.FinisherWindow.Multiplier);
            Assert.Equal("1", def.Payloads[0].Params["scale"]);   // 块 scale 钉 1（镜像 AdaptEffect）
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.True(def.FinisherWindow.Enabled);

            // 窗口倍率写点 = 五层 scale；块仍钉 1
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.damage", "scale", "2.0"));
            Assert.Equal(2f, def.FinisherWindow.Multiplier);
            Assert.Equal("1", def.Payloads[0].Params["scale"]);

            // 倍率越界拒（[0.5,3.0] 单源）
            Assert.False(ForgePanelLayerMap.TryWrite(def, "effect.damage", "scale", "5"));
            Assert.False(ForgePanelLayerMap.TryWriteExecuteHpThreshold(def, "0.5"));
        }

        [Fact]
        public void M7b_ExecuteOff_KeepsOtherWindowKeysVerbatim()
        {
            SkillDefV3 def = BaseDef();
            def.Payloads.Clear();
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            def.Payloads.Add(dmg);
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                Execute = true,
                HpThreshold = 0.15f,
                Multiplier = 3f,
                Cost = 15f
            };

            Assert.True(ForgePanelLayerMap.TryWriteExecuteToggle(def, false));
            Assert.False(def.FinisherWindow.Execute);
            // F12（D27 item11）：关开关同时写 Enabled=false（语义变更非放宽）；其余键 verbatim（D1/R2 禁删字典 ≠ 禁改值）
            Assert.False(def.FinisherWindow.Enabled);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            Assert.Equal(0.15f, def.FinisherWindow.HpThreshold);
            Assert.Equal(3f, def.FinisherWindow.Multiplier);
            Assert.Equal(15f, def.FinisherWindow.Cost);

            // 关态：scale 回落到块（可自由编辑）
            Assert.True(ForgePanelLayerMap.TryWrite(def, "effect.damage", "scale", "4.0"));
            Assert.Equal("4.0", def.Payloads[0].Params["scale"]);
            Assert.Equal(3f, def.FinisherWindow.Multiplier);

            // 关态 execute 读 0、hp_threshold 不可读（控件隐藏）
            Assert.Equal("0", Read(def, "effect.damage", "execute"));
            string ignored;
            Assert.False(ForgePanelLayerMap.TryRead(def, "effect.damage", "hp_threshold", out ignored));
            Assert.False(ForgePanelLayerMap.TryWriteExecuteHpThreshold(def, "0.2"));
        }

        [Fact]
        public void M7c_ExecuteFirstBlockRule_NoDamageBlockIsReadOnlyWarning()
        {
            SkillDefV3 def = BaseDef();
            def.Payloads.Clear();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                Execute = true,
                HpThreshold = 0.2f,
                Multiplier = 2f
            };
            Assert.Equal(-1, ForgePanelLayerMap.ExecuteHostPayloadIndex(def));
            // 窗口原样不动（只读警告行）
            Assert.Equal(0.2f, def.FinisherWindow.HpThreshold);
            Assert.Equal(2f, def.FinisherWindow.Multiplier);
            string scale;
            Assert.True(ForgePanelLayerMap.TryRead(def, "effect.damage", "scale", out scale));
            Assert.Equal("2", scale);

            // 非 execute 窗口（staggered）⇒ 五层 execute 控件只读 off
            def.FinisherWindow.Trigger = SkillFinisherTrigger.Staggered;
            Assert.False(ForgePanelLayerMap.IsExecuteWindowActive(def));
            Assert.Equal("0", Read(def, "effect.damage", "execute"));
        }

        // ---- M8 簇 B（R1） ----

        [Fact]
        public void M8_ZoneRadius_PriorityAndWriteTargets()
        {
            SkillDefV3 def = BaseDef();
            def.DeliveryParams["radius"] = "12";
            def.TargetParams["radius"] = "8";

            // 显示按运行期优先序（d.radius>0 优先）
            Assert.Equal("12", Read(def, "delivery.zone", "radius"));
            Assert.True(ForgePanelLayerMap.ZoneRadiusKeysDiverge(def));

            // 键存在 ⇒ 写 delivery_params.radius（保形 verbatim），target 键不删
            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.zone", "radius", "15"));
            Assert.Equal("15", def.DeliveryParams["radius"]);
            Assert.Equal("8", def.TargetParams["radius"]);
            Assert.True(ForgePanelLayerMap.ZoneRadiusKeysDiverge(def));

            // target.radius 恒 target_params.radius
            Assert.True(ForgePanelLayerMap.TryWrite(def, "target", "radius", "9"));
            Assert.Equal("9", def.TargetParams["radius"]);
            Assert.Equal("15", def.DeliveryParams["radius"]);
        }

        [Fact]
        public void M8b_ZoneRadius_MissingDeliveryKeyWritesTarget()
        {
            SkillDefV3 def = BaseDef();
            def.TargetParams["radius"] = "8";
            Assert.Equal("8", Read(def, "delivery.zone", "radius"));
            Assert.False(ForgePanelLayerMap.ZoneRadiusKeysDiverge(def));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.zone", "radius", "11"));
            Assert.False(def.DeliveryParams.ContainsKey("radius"));
            Assert.Equal("11", def.TargetParams["radius"]);
        }

        [Fact]
        public void M8c_ZoneRadius_NoKeysAtAll_WritesTargetAlias()
        {
            SkillDefV3 def = BaseDef();
            def.TargetParams.Remove("radius");
            string value;
            Assert.False(ForgePanelLayerMap.TryRead(def, "delivery.zone", "radius", out value));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "delivery.zone", "radius", "7"));
            Assert.Equal("7", def.TargetParams["radius"]);
        }

        // ---- M9 簇 C ----

        [Fact]
        public void M9_EmpowerAliasView_SameKeySameValue()
        {
            SkillDefV3 def = BaseDef();
            Assert.Equal("5", Read(def, "trigger", "window_time"));
            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "window_time", "12"));
            Assert.Equal(12f, def.Empower.WindowTime);
            Assert.Equal("12", Read(def, "trigger", "window_time"));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "window_type", "count"));
            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.Equal("count", Read(def, "trigger", "window_type"));

            Assert.True(ForgePanelLayerMap.TryWrite(def, "trigger", "bounce_count", "3"));
            Assert.Equal(3, def.Empower.BounceCount);
            Assert.False(ForgePanelLayerMap.TryWrite(def, "trigger", "window_type", "either_x"));
            Assert.Equal(1, ForgePanelLayerMap.EmpowerMaxEffectBlocks);
        }

        // ---- M10 D1 verbatim ----

        [Fact]
        public void M10_ExtraKeys_SurviveEveryMetaWrite()
        {
            SkillDefV3 def = BaseDef();
            // D1 实读额外键（写侧一律不得覆盖/删除）
            // 退役批·R3b：crowd 双键与 damage.flat 的机制/verbatim 条目已删 ⇒ 本锁改用仍在册的存量键。
            var buff = PayloadOf(def, SkillPayloadKind.ApplyBuff);
            buff.Params["refresh"] = "refresh";
            var dmg = PayloadOf(def, SkillPayloadKind.Damage);
            dmg.Params["stagger_flat"] = "12";
            var heal = PayloadOf(def, SkillPayloadKind.HealResource);
            heal.Params["radius"] = "6";
            // 退役批·R3c：heal_resource.zone_duration 机制已整删 ⇒ 表外键条目同批删（同 R3b crowd/flat 先例），
            // 样例不再放该键（负锁见下方 IsVerbatimExtraPayloadKey 断言）。
            var cleanse = PayloadOf(def, SkillPayloadKind.Cleanse);
            cleanse.Params["radius"] = "8";
            var debuff = PayloadOf(def, SkillPayloadKind.ApplyDebuff);
            debuff.Params["mark"] = "poison_blade";
            debuff.Params["mark_blast_flat"] = "40";
            debuff.Params["max_stacks"] = "3";
            def.DeliveryParams[SkillParamRules.ToggleOriginParamKey] = "1";

            for (int i = 0; i < ForgePanelLayerMap.Bindings.Count; i++)
            {
                ForgeLayerBinding b = ForgePanelLayerMap.Bindings[i];
                if (!IsDirectSlot(b.Slot)) continue;
                if (b.Slot == ForgeV3Slot.PayloadKind) continue;
                string expectedWire;
                ForgePanelLayerMap.TryWrite(def, b.Layer, b.Field, ProbeValue(b, out expectedWire));
            }

            string json = SkillDefV3Json.Serialize(def);
            ForgeJsonValue node;
            string error;
            Assert.True(ForgeSkillJson.TryParse(json, out node, out error), error);

            ForgeJsonValue buffNode = PayloadNodeOfKind(node, "apply_buff");
            Assert.Equal("refresh", WireText(buffNode.Member("params").Member("refresh")));
            Assert.Equal("12", WireText(PayloadNodeOfKind(node, "damage").Member("params").Member("stagger_flat")));
            ForgeJsonValue healParams = PayloadNodeOfKind(node, "heal_resource").Member("params");
            Assert.Equal("6", WireText(healParams.Member("radius")));
            Assert.Equal("8", WireText(PayloadNodeOfKind(node, "cleanse").Member("params").Member("radius")));
            ForgeJsonValue debuffParams = PayloadNodeOfKind(node, "apply_debuff").Member("params");
            Assert.Equal("poison_blade", WireText(debuffParams.Member("mark")));
            Assert.Equal("40", WireText(debuffParams.Member("mark_blast_flat")));
            Assert.Equal("3", WireText(debuffParams.Member("max_stacks")));
            Assert.Equal("1", WireText(node.Member("delivery_params").Member(SkillParamRules.ToggleOriginParamKey)));

            // 清单口径同源（D1 表驱动）
            Assert.True(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("apply_buff", "refresh"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("apply_buff", "crowd_scale_pct"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("damage", "flat"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("heal_resource", "zone_duration"));
            Assert.False(ForgePanelLayerMap.IsVerbatimExtraPayloadKey("damage", "scale"));
            // 批 C P3b（toggle 单源）：toggle_origin 已从 VerbatimExtraKeys **摘除**、升为 delivery.zone 的 meta 行
            //（开关技真开关行写官方同一个键）⇒ 单源 = 目录 meta 行，禁再在 verbatim 表里留第二份。
            Assert.DoesNotContain(ForgePanelLayerMap.VerbatimExtraKeys, k => k.Key == SkillParamRules.ToggleOriginParamKey);
            Assert.Contains(ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryZone),
                m => m.Field == SkillParamRules.ToggleOriginParamKey);
        }

        // ---- M11 S1 ----

        [Fact]
        public void M11_AlliesRadius_AutoWritesCenterTarget()
        {
            SkillDefV3 def = BaseDef();
            def.TargetParams.Remove("center");
            Assert.True(ForgePanelLayerMap.TryWrite(def, "target", "kind", "allies_radius"));
            Assert.Equal(SkillTargeting.AlliesRadius, def.Targeting);
            Assert.Equal("target", def.TargetParams["center"]);

            // 其它形态不动 center（自动规则只绑 allies_radius）
            SkillDefV3 def2 = BaseDef();
            def2.TargetParams.Remove("center");
            Assert.True(ForgePanelLayerMap.TryWrite(def2, "target", "kind", "enemy_circle_self"));
            Assert.False(def2.TargetParams.ContainsKey("center"));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static void AssertPath(string layer, string field, string expectedPath)
        {
            ForgeLayerBinding b = ForgePanelLayerMap.Find(layer, field);
            Assert.True(b != null, "绑定不存在：" + layer + "/" + field);
            Assert.Equal(expectedPath, b.Path);
        }

        private static ForgeStructRule Rule(string id)
        {
            return ForgePanelLayerMap.StructRules.Single(r => r.Id == id);
        }

        private static bool IsDirectSlot(ForgeV3Slot slot)
        {
            switch (slot)
            {
                case ForgeV3Slot.RootKind:
                case ForgeV3Slot.RootNumber:
                case ForgeV3Slot.RootString:
                case ForgeV3Slot.RootCostItem:
                case ForgeV3Slot.RootTargeting:
                case ForgeV3Slot.RootBoostKind:
                case ForgeV3Slot.RootDelivery:
                case ForgeV3Slot.TargetParam:
                case ForgeV3Slot.DeliveryParam:
                case ForgeV3Slot.PayloadParam:
                case ForgeV3Slot.PayloadTiming:
                case ForgeV3Slot.EmpowerNumber:
                case ForgeV3Slot.EmpowerWindowType:
                case ForgeV3Slot.EmpowerTriggerPoint:
                case ForgeV3Slot.ChannelString:
                case ForgeV3Slot.PassiveTrigger:
                case ForgeV3Slot.PassiveCondition:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>探针值与线侧期望值（特殊互转键就地表达）。</summary>
        private static string ProbeValue(ForgeLayerBinding b, out string expectedWire)
        {
            expectedWire = null;
            switch (b.Slot)
            {
                case ForgeV3Slot.RootKind: expectedWire = "active"; return "active";
                case ForgeV3Slot.RootCostItem: expectedWire = null; return "Iron|9";
                case ForgeV3Slot.RootTargeting: expectedWire = "enemy_cone"; return "enemy_cone";
                case ForgeV3Slot.RootDelivery: expectedWire = "projectile"; return "projectile";
                case ForgeV3Slot.RootBoostKind: expectedWire = "damage"; return "damage";
                case ForgeV3Slot.RootString: expectedWire = "probe_group"; return "probe_group";
                case ForgeV3Slot.RootNumber:
                    if (b.Key == "charges") { expectedWire = "4"; return "4"; }
                    // 积分片 c：over_absorb_year 是整数年（七点五会被截成 7）⇒ 探针用整数值
                    if (b.Key == "over_absorb_year") { expectedWire = "400"; return "400"; }
                    expectedWire = "7.5"; return "7.5";
                case ForgeV3Slot.EmpowerNumber:
                    if (b.Key == "window_count" || b.Key == "bounce_count") { expectedWire = "4"; return "4"; }
                    expectedWire = "7.5"; return "7.5";
                case ForgeV3Slot.EmpowerWindowType: expectedWire = "count"; return "count";
                case ForgeV3Slot.EmpowerTriggerPoint: expectedWire = "on_swing_end"; return "on_swing_end";
                case ForgeV3Slot.ChannelString: expectedWire = "on_complete"; return "on_complete";
                case ForgeV3Slot.PassiveTrigger: expectedWire = "hp_below"; return "hp_below";
                case ForgeV3Slot.PassiveCondition:
                    // 被动条件细化批：include_self 是 0/1 开关（值域只认 0/1）⇒ 探针用 "0"；hp_pct 仍用数值 "60"
                    if (b.Key == AuraPulseRules.IncludeSelfKey) { expectedWire = "0"; return "0"; }
                    expectedWire = "60"; return "60";
                // ⑤ per_tick 对非 damage/heal 块拒写（BaseDef 首块=apply_buff）⇒ 探针改 on_end（全 kind 合法）
                case ForgeV3Slot.PayloadTiming: expectedWire = "on_end"; return "on_end";
                case ForgeV3Slot.DeliveryParam:
                    if (b.Key == "trigger_on_enter") { expectedWire = "1"; return "trap"; }
                    if (b.Key == "lock_move") { expectedWire = "0"; return "free"; }
                    // 批 C P3b：toggle_origin 是 flag 键族（值域只收字面 "1"/"0"，写 "0" = 删键）⇒ 探针用 "1"。
                    if (b.Key == SkillParamRules.ToggleOriginParamKey) { expectedWire = "1"; return "1"; }
                    // 区域跟随恢复批（zone-follow）：follow_caster 同 toggle_origin（flag 族只落 "1" 或删键）⇒ 探针 "1"。
                    if (b.Key == ZoneFollowRules.ParamKey) { expectedWire = "1"; return "1"; }
                    expectedWire = "7.5"; return "7.5";
                default:
                    expectedWire = "7.5";
                    return "7.5";
            }
        }

        /// <summary>重新序列化 + 解析（条件序列化键的「写入后必现」断言用）。</summary>
        private static ForgeJsonValue Reparse(SkillDefV3 def)
        {
            ForgeJsonValue node;
            string error;
            Assert.True(ForgeSkillJson.TryParse(SkillDefV3Json.Serialize(def), out node, out error), error);
            return node;
        }

        private static ForgeJsonValue Navigate(ForgeJsonValue root, ForgeLayerBinding b)
        {
            switch (b.Slot)
            {
                case ForgeV3Slot.RootKind: return root.Member("type");
                case ForgeV3Slot.RootTargeting: return root.Member("targeting");
                case ForgeV3Slot.RootDelivery: return root.Member("delivery");
                case ForgeV3Slot.RootBoostKind: return root.Member("boost_kind");
                case ForgeV3Slot.RootCostItem: return root.Member("cost_item").Member("prefab");
                case ForgeV3Slot.RootNumber:
                case ForgeV3Slot.RootString: return root.Member(b.Key);
                case ForgeV3Slot.TargetParam: return root.Member("target_params").Member(b.Key);
                case ForgeV3Slot.DeliveryParam: return root.Member("delivery_params").Member(b.Key);
                case ForgeV3Slot.PayloadParam:
                    {
                        ForgeJsonValue payload = PayloadNodeOfKind(root, ForgePanelLayerMap.KindWireOfLayer(b.Layer));
                        return payload == null ? null : payload.Member("params").Member(b.Key);
                    }
                case ForgeV3Slot.PayloadTiming: return root.Member("payloads").Items[0].Member("timing");
                case ForgeV3Slot.EmpowerNumber:
                case ForgeV3Slot.EmpowerWindowType:
                case ForgeV3Slot.EmpowerTriggerPoint: return root.Member("empower").Member(b.Key);
                case ForgeV3Slot.ChannelString: return root.Member("channel").Member(b.Key);
                case ForgeV3Slot.PassiveTrigger: return root.Member("trigger");
                case ForgeV3Slot.PassiveCondition: return root.Member("passive_condition").Member(b.Key);
                default: return null;
            }
        }

        private static ForgeJsonValue PayloadNodeOfKind(ForgeJsonValue root, string kindWire)
        {
            ForgeJsonValue array = root.Member("payloads");
            if (array == null || array.Kind != ForgeJsonValue.ValueKind.Array) return null;
            for (int i = 0; i < array.Items.Count; i++)
            {
                ForgeJsonValue item = array.Items[i];
                if (string.Equals(item.StringOr("kind", ""), kindWire, StringComparison.Ordinal)) return item;
            }
            return null;
        }

        private static string WireText(ForgeJsonValue value)
        {
            if (value == null) return null;
            if (value.Kind == ForgeJsonValue.ValueKind.String) return value.Text ?? "";
            if (value.Kind == ForgeJsonValue.ValueKind.Number)
            {
                double number;
                if (value.TryAsNumber(out number)) return ForgeJsonValue.FormatNumber(number);
                return null;
            }
            if (value.Kind == ForgeJsonValue.ValueKind.Bool) return value.BoolValue ? "1" : "0";
            return null;
        }

        private static void AssertSameValue(string expected, string actual, ForgeLayerBinding b)
        {
            if (expected == null)
            {
                Assert.NotNull(actual);
                return;
            }
            double expectedNumber;
            double actualNumber;
            if (double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out expectedNumber)
                && double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out actualNumber))
            {
                Assert.True(Math.Abs(expectedNumber - actualNumber) < 1e-4,
                    "线值不符：" + b.Layer + "/" + b.Field + " 期望 " + expected + " 实得 " + actual);
                return;
            }
            Assert.Equal(expected, actual);
        }

        private static string Read(SkillDefV3 def, string layer, string field)
        {
            string value;
            Assert.True(ForgePanelLayerMap.TryRead(def, layer, field, out value), "读失败：" + layer + "/" + field);
            return value;
        }

        private static SkillDefPayloadV3 PayloadOf(SkillDefV3 def, SkillPayloadKind kind)
        {
            return def.Payloads.First(p => p.Kind == kind);
        }

        /// <summary>探针定义：含全部直接落点所需的容器与块（10 开放 kind 各一块 + 各参数字典）。</summary>
        private static SkillDefV3 BaseDef()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "w5a_map_probe",
                WuhunId = "W01",
                School = "强攻",
                Name = "映射探针技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                Cd = 1f,
                CostSpirit = 2f,
                CostStamina = 3f,
                CostHp = 4f,
                Charges = 2,
                DmgScale = 1f,
                SpiritDrainPerSec = 0.5f,
                CooldownGroup = "grp",
                CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 3 },
                Channel = new SkillDefChannelV3 { ReleaseMode = "on_release" },
                Empower = new SkillDefEmpowerV3
                {
                    WindowType = SkillDefWindowType.Time,
                    WindowTime = 5f,
                    WindowCount = 3,
                    TerrainMult = 1f
                }
            };
            def.TargetParams["radius"] = "6";
            def.TargetParams["range"] = "10";
            def.TargetParams["length"] = "8";
            def.TargetParams["width"] = "2.6";
            def.TargetParams["angle"] = "90";
            def.TargetParams["sort_by"] = "nearest";
            def.TargetParams["targeting_phase"] = "cast";
            def.TargetParams["over_range"] = "clamp";
            def.TargetParams["creature_filter"] = "auto";
            def.TargetParams["include_players"] = "auto";
            def.TargetParams["map_point"] = "0";
            def.TargetParams["center"] = "point";
            def.TargetParams["line_of_sight"] = "0";
            def.DeliveryParams["duration"] = "8";
            def.DeliveryParams["tick_interval"] = "1";
            def.DeliveryParams["trigger_on_enter"] = "0";
            def.DeliveryParams["drain_spirit_pct"] = "0";
            def.DeliveryParams["drain_hp_pct"] = "0";
            def.DeliveryParams["drain_stamina_pct"] = "0";
            def.DeliveryParams["speed"] = "20";
            def.DeliveryParams["hit_radius"] = "1.3";
            def.DeliveryParams["count"] = "1";
            def.DeliveryParams["spawn_height"] = "0";
            def.DeliveryParams["fall"] = "0";
            def.DeliveryParams["splash_radius"] = "0";
            def.DeliveryParams["pierce"] = "0";
            def.DeliveryParams["lock_move"] = "1";
            def.DeliveryParams["distance"] = "6";
            def.DeliveryParams["distance_mode"] = "aim_point";
            def.DeliveryParams["destination_mode"] = "none";
            def.DeliveryParams["mode"] = "none";
            def.DeliveryParams["window"] = "5";
            def.DeliveryParams["charges"] = "1";

            def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff));
            def.Payloads.Add(Payload(SkillPayloadKind.Damage));
            def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff));
            def.Payloads.Add(Payload(SkillPayloadKind.Dot));
            def.Payloads.Add(Payload(SkillPayloadKind.HealResource));
            def.Payloads.Add(Payload(SkillPayloadKind.Cleanse));
            def.Payloads.Add(Payload(SkillPayloadKind.AllyDamageShare));
            def.Payloads.Add(Payload(SkillPayloadKind.DamageRedirect));
            def.Payloads.Add(Payload(SkillPayloadKind.Summon));
            def.Payloads.Add(Payload(SkillPayloadKind.TeleportTargets));

            def.PassiveEffects["damage_pct"] = "10";
            def.PassiveCondition["hp_pct"] = "50";
            // 被动条件细化批：M0 反发明要求每条 PassiveCondition 绑定在基线定义的序列化产物里能看到键
            def.PassiveCondition[AuraPulseRules.IncludeSelfKey] = "1";
            return def;
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            switch (kind)
            {
                case SkillPayloadKind.ApplyBuff:
                    p.Params["stat"] = "damage_pct";
                    p.Params["value"] = "20";
                    p.Params["duration"] = "10";
                    p.Params["max_stacks"] = "1";
                    p.Params["radius"] = "0";
                    p.Params["blink_distance"] = "4";
                    p.Params["blink_pierce"] = "1";
                    break;
                case SkillPayloadKind.Damage:
                    p.Params["scale"] = "1";
                    p.Params["type"] = "slash";
                    p.Params["stagger"] = "0";
                    p.Params["knockback"] = "0";
                    break;
                case SkillPayloadKind.ApplyDebuff:
                    p.Params["stat"] = "slow";
                    p.Params["value"] = "20";
                    p.Params["duration"] = "3";
                    break;
                case SkillPayloadKind.Dot:
                    p.Params["scale"] = "0.3";
                    p.Params["type"] = "poison";
                    p.Params["duration"] = "3";
                    break;
                case SkillPayloadKind.HealResource:
                    p.Params["resource"] = "hp";
                    p.Params["amount"] = "30";
                    p.Params["ratio"] = "0";
                    break;
                case SkillPayloadKind.Cleanse:
                    p.Params["type"] = "all";
                    p.Params["count"] = "0";
                    break;
                case SkillPayloadKind.AllyDamageShare:
                    p.Params["ratio"] = "0.3";
                    p.Params["radius"] = "12";
                    p.Params["duration"] = "10";
                    break;
                case SkillPayloadKind.DamageRedirect:
                    p.Params["ratio"] = "0.6";
                    p.Params["count"] = "4";
                    p.Params["radius"] = "8";
                    p.Params["self_take_pct"] = "40";
                    p.Params[DamageRedirectRules.RedirectModeKey] = DamageRedirectRules.ToEnemiesWire;
                    break;
                case SkillPayloadKind.Summon:
                    p.Params["unit"] = "blob";
                    p.Params["count"] = "1";
                    p.Params["duration"] = "7";
                    p.Params["scale"] = "1";
                    p.Params["formation"] = "single";
                    p.Params["radius"] = "2";
                    break;
                case SkillPayloadKind.TeleportTargets:
                    p.Params[SkillDisplacementRules.DestinationModeKey] = "to_caster";
                    p.Params["radius"] = "8";
                    p.Params["count"] = "1";
                    break;
            }
            return p;
        }
    }
}
