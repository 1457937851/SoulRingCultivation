using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 魂技工坊五层模型参数元数据表 xUnit 锁（规格 spec-forge-ui-w1-meta-2026-12-09.md §5）
    // 锁面：
    //   1) L1 总数锁：All.Count == 128（拍板计数，字面量；Q11 删 delivery.zone.zone_dps 后 123→122；片 4a-1 execute 两行 122→124；
    //      片 4a-1R 处决并入 damage：−2 行（execute 层）+2 行（damage.execute/hp_threshold）⇒ **124 不翻**；
    //      积分片 b 加成项 common +3 行（boost_kind / boost_points / boost_total 派生）⇒ **127**；
    //      积分片 c 设计年份 common +1 行（over_absorb_year，A3 收口）⇒ **128**）
    //   2) L2 分层计数锁：每层条数 == §4.7（逐层字面量）
    //   3) L3 唯一性：(Layer, Field) 全表唯一
    //   4) L4 控件不变量：Slider ⇒ Min/Max 非空且 Min≤Max；Select ⇒ EnumValues 或 CatalogRef；
    //      Select 无 CatalogRef ⇒ Default ∈ 枚举 wire ∪ {null,空串}；Toggle ⇒ Default ∈ {0,1}；Hidden ⇒ Notes 非空
    //   5) L5 条件语法：VisibleWhen 按 §3.2 可解析、引用字段存在、引用枚举值存在（防手写条件漂移）
    //   6) L6 负锁：§4 各层「负锁」清单逐层断言禁入（删除字段 / 删除枚举值不得回潮）
    //   7) L7 拍板值点锁（≤20 条，禁锁全表字面；含 target.kind 七值 / trigger.kind 四值中文标签逐字锁 = 验收 D1/D2 防回潮）
    //   8) L8 层名闭集：Layer ∈ §3.1 闭集，且声明序 = LayerNames 序（文档/导出序稳定）
    //
    // 本类只读（表是静态常量），不挂 [Collection]（与范本 SkillSchemaExporterTests 同：只读 ⇒ 无并行竞态）。
    // ============================================================================================
    public class ForgeFieldMetaTableTests
    {
        // ---- 1. L1 总数锁 ----

        [Fact]
        public void L1_TotalCount_Locked()
        {
            // 积分片 b（I2 甲/C6/R7）：加成项 common +3 行 124 → 127；
            // 积分片 c（A3 收口）：设计年份 common +1 行（over_absorb_year）127 → 128
            // 批 C P3b（toggle 单源）：delivery.zone +1 行（toggle_origin 开关技真开关行）128 → 129
            // D22/F10（charge_release 蓄力齐放）：delivery.projectile +1 行 ⇒ 129 → 130
            // 区域跟随恢复批（zone-follow）：delivery.zone +1 行（follow_caster 跟随施法者开关）⇒ 130 → 131
            // 被动条件细化批（passive-condition-tiering，2026-12-23）：passive +1 行（include_self 光环也给自己开关）⇒ 131 → 132
            Assert.Equal(132, ForgeFieldMetaTable.All.Count);
        }

        // ---- 2. L2 分层计数锁（§4.7 逐层字面量） ----

        [Fact]
        public void L2_PerLayerCounts_Locked()
        {
            var expected = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "common", 12 },
                { "target", 14 },
                { "trigger", 18 },
                { "delivery.common", 1 },
                { "delivery.projectile", 14 },
                { "delivery.zone", 9 },
                { "delivery.chain", 2 },
                { "effect.common", 2 },
                { "effect.apply_buff", 13 },
                { "effect.damage", 7 },
                { "effect.apply_debuff", 3 },
                { "effect.dot", 3 },
                { "effect.heal_resource", 3 },
                { "effect.cleanse", 2 },
                { "effect.dash", 7 },
                { "effect.ally_damage_share", 3 },
                { "effect.damage_redirect", 5 },
                { "effect.summon", 6 },
                { "effect.teleport_targets", 3 },
                // passive-condition-tiering：include_self（光环也给自己）⇒ passive 4 → 5
                { "passive", 5 }
            };

            // 层名闭集与计数表键集互锁（任一侧加层不改另一侧即红）
            Assert.Equal(expected.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                ForgeFieldMetaTable.LayerNames.OrderBy(k => k, StringComparer.Ordinal).ToArray());

            foreach (var kv in expected)
            {
                Assert.Equal(kv.Value, ForgeFieldMetaTable.ForLayer(kv.Key).Count);
            }

            // 逐层求和 == 总数（独立复算，不靠单值；passive-condition-tiering 后 132）
            Assert.Equal(132, expected.Values.Sum());
        }

        // ---- 3. L3 唯一性 ----

        [Fact]
        public void L3_LayerFieldPairs_Unique()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in ForgeFieldMetaTable.All)
            {
                Assert.True(seen.Add(m.Layer + "\u0001" + m.Field), "重复条目：" + m.Layer + " / " + m.Field);
            }
        }

        // ---- 4. L4 控件不变量 ----

        [Fact]
        public void L4_ControlInvariants()
        {
            foreach (var m in ForgeFieldMetaTable.All)
            {
                string id = m.Layer + " / " + m.Field;

                Assert.False(string.IsNullOrEmpty(m.Layer), "层名为空");
                Assert.False(string.IsNullOrEmpty(m.Field), "字段名为空：" + id);
                Assert.False(string.IsNullOrEmpty(m.Label), "中文名为空：" + id);

                if (m.Control == ForgeControlKind.Slider)
                {
                    Assert.True(m.Min.HasValue, "Slider 缺 Min：" + id);
                    Assert.True(m.Max.HasValue, "Slider 缺 Max：" + id);
                    Assert.True(m.Min.Value <= m.Max.Value, "Slider Min > Max：" + id);
                }

                if (m.Control == ForgeControlKind.Select)
                {
                    bool hasCatalog = !string.IsNullOrEmpty(m.CatalogRef);
                    Assert.True(m.EnumValues.Length > 0 || hasCatalog, "Select 既无枚举也无目录引用：" + id);
                    if (m.EnumValues.Length > 0 && !hasCatalog)
                    {
                        if (!string.IsNullOrEmpty(m.Default))
                        {
                            Assert.True(m.EnumValues.Any(e => string.Equals(e.Wire, m.Default, StringComparison.Ordinal)),
                                "Select 默认值不在枚举内：" + id + " = " + m.Default);
                        }
                    }
                }

                if (m.Control == ForgeControlKind.Toggle)
                {
                    Assert.True(string.Equals(m.Default, "0", StringComparison.Ordinal)
                        || string.Equals(m.Default, "1", StringComparison.Ordinal),
                        "Toggle 默认值必须 0/1：" + id + " = " + (m.Default ?? "null"));
                }

                if (m.Control == ForgeControlKind.Hidden)
                {
                    Assert.False(string.IsNullOrEmpty(m.Notes), "Hidden 必须写自动规则：" + id);
                }

                // 枚举项自身不变量：wire / 中文双非空且层内不重复
                var wires = new HashSet<string>(StringComparer.Ordinal);
                foreach (var e in m.EnumValues)
                {
                    Assert.False(string.IsNullOrEmpty(e.Wire), "枚举 wire 为空：" + id);
                    Assert.False(string.IsNullOrEmpty(e.Label), "枚举中文为空：" + id + " / " + e.Wire);
                    Assert.True(wires.Add(e.Wire), "枚举 wire 重复：" + id + " / " + e.Wire);
                }
            }
        }

        // ---- 5. L5 条件语法（§3.2 小语法：解析 + 引用存在性） ----

        [Fact]
        public void L5_VisibleWhen_ParsableAndResolvable()
        {
            // 片 5a：私有解析器升级为 Core 单源 ForgeVisibleWhenEvaluator（语法/引用/枚举值三检同源）
            int seen = 0;
            foreach (var m in ForgeFieldMetaTable.All)
            {
                if (m.VisibleWhen == null) continue;
                seen++;
                string error;
                Assert.True(ForgeVisibleWhenEvaluator.CheckSyntax(m.Layer, m.VisibleWhen, out error),
                    "条件不可解析：" + m.Layer + " / " + m.Field + " ⇒ " + error);
            }
            // 表内确有条件行（防「全 null 也通过」的空锁）+ §8 S3 独立复算值
            // 被动平衡批 3b：common 层 boost_kind / boost_points / over_absorb_year 三行加
            // when "common.type = active"（被动不渲染加成项/设计年份）⇒ 70 → 73；distinct 不变 29
            // （这个字面量原本就存在，不是新表达式）。
            // 批 C P3b：delivery.zone.toggle_origin 加 when "delivery.common.kind = persistent_zone" ⇒ 73 → 74
            //（distinct 不变 29：该表达式与 zone 其余 7 行同一句）。
            // D22/F10：delivery.projectile.charge_release 复用与 guide_orbit/interval 同一句 when ⇒ 74 → 75
            //（distinct 仍 29）。
            // 区域跟随恢复批（zone-follow）：delivery.zone.follow_caster 新 when 表达式
            // `delivery.common.kind = persistent_zone && target.kind != enemy_circle_point`（全新 distinct）
            // ⇒ 条件行 75 → 76、distinct 29 → 30。
            // 被动条件细化批（passive-condition-tiering）：passive.include_self 新 when 表达式 `trigger = ally_aura`（全新 distinct）
            // ⇒ 条件行 76 → 77、distinct 30 → 31。
            Assert.Equal(77, seen);
            Assert.Equal(31, ForgeVisibleWhenEvaluator.DistinctExpressions().Count);
        }

        // ---- 6. L6 负锁（§4 各层负锁清单） ----

        [Fact]
        public void L6_NegativeLocks_RemovedFieldsAndValues_NeverReturn()
        {
            // common：gcd（现役 HiddenFields 隐藏项，设计未定义）不进表
            AssertNoField("common", "gcd");

            // target：§1.3 全删字段 + hover_unit（设计未定义）
            AssertNoField("target", "inner_radius");
            AssertNoField("target", "offset");
            AssertNoField("target", "max_height_diff");
            AssertNoField("target", "max_targets");
            AssertNoField("target", "turn_policy");
            AssertNoField("target", "hover_unit");
            // 目标 kind 枚举禁含 world_terrain（并入 circle_point）/ none（仅被动内部值）
            AssertNoEnum("target", "kind", "world_terrain");
            AssertNoEnum("target", "kind", "none");

            // trigger：删除/迁移字段 + 删除枚举值
            AssertNoField("trigger", "repeat");
            AssertNoField("trigger", "weapon_filter");
            AssertNoField("trigger", "block_stun");
            AssertNoField("trigger", "turn_policy");
            AssertNoEnum("trigger", "window_type", "either");
            AssertNoEnum("trigger", "kind", "swing_launch");
            AssertNoEnum("trigger", "hit_timing", "on_parry");

            // delivery.common：现役 11 值收窄为 4（删除/降级/迁移的一律禁回潮）
            // 模块组装化批 B4：`dash_move` 从本负锁移出（已恢复为合法可编辑载体，正向锁见 L7）
            foreach (var wire in new[]
            {
                "multi_hit", "swing_launch", "toggle",
                "channel_hold", "empower", "reactive_window", "none"
            })
            {
                AssertNoEnum("delivery.common", "kind", wire);
            }

            // delivery.projectile：§28.2/§32.5 删并字段
            foreach (var field in new[]
            {
                "pattern", "spread_deg", "gravity", "homing", "bounce",
                "lifetime", "prefab", "weapon_prefab", "weapon_scale", "direction", "hits"
            })
            {
                AssertNoField("delivery.projectile", field);
            }

            // delivery.zone：旧键全部禁入（off_payloads 已迁 effect.common.timing=on_end）
            // 区域跟随恢复批（zone-follow）：`follow_caster` 已恢复为 delivery.zone 第 9 行（正向锁见 L2 层计数 9 与
            // tests/ZoneFollowRulesTests.cs），从本负锁清单移出；其余 7 键仍禁入。
            foreach (var field in new[]
            {
                "lifetime", "manual_close", "max_duration",
                "drain_resource", "drain_per_sec", "delay", "off_payloads"
            })
            {
                AssertNoField("delivery.zone", field);
            }

            // delivery.chain：跳跃间隔固定 0.2 秒不开放
            AssertNoField("delivery.chain", "interval");

            // effect.common：不开放/删除的效果块
            // 模块组装化批 B4：`dash`（位移）同列负锁——它不是载荷种类（SkillPayloadKind 无 Dash），
            // 适配器会把它逆合成投送槽；留在下拉里就是「选了写不进」的死选项。
            foreach (var wire in new[]
            {
                "set_cooldown_or_flag", "break_terrain", "foot_platform", "air_jump", "launch_projectile",
                "dash"
            })
            {
                AssertNoEnum("effect.common", "kind", wire);
            }

            // effect.apply_buff：人群缩放三键禁入
            foreach (var field in new[] { "crowd_scale_pct", "crowd_max_pct", "refresh" })
            {
                AssertNoField("effect.apply_buff", field);
            }

            // effect.apply_debuff / dot / heal_resource / cleanse
            AssertNoEnum("effect.apply_debuff", "stat", "attack_slow");
            AssertNoEnum("effect.apply_debuff", "stat", "dot");
            AssertNoField("effect.dot", "interval");
            AssertNoField("effect.dot", "value");
            AssertNoField("effect.heal_resource", "radius");
            AssertNoField("effect.heal_resource", "zone_duration");
            AssertNoField("effect.cleanse", "radius");
            AssertNoField("effect.cleanse", "custom");
            AssertNoField("effect.cleanse", "vanilla");

            // effect.dash：尘 2026-12-09 裁决开放 to_caster（推翻设计 §17.4 dash 域撤该值的 UI；数据层本就接受，
            // 自身位移下等价原地，开放供组合）；to_marked_point（陨石天降）仍不进工坊枚举（数据层保留）
            Assert.Contains("to_caster", Field("effect.dash", "destination_mode").EnumValues.Select(e => e.Wire));
            AssertNoEnum("effect.dash", "destination_mode", "to_marked_point");

            // passive：attack_pct 不进下拉（但数据层 lint 仍须合法 —— 片 2 词表负责）
            AssertNoEnum("passive", "effects.stat", "attack_pct");
        }

        // ---- 7. L7 拍板值点锁（≤20 条） ----

        [Fact]
        public void L7_DecidedValues_SpotLocks()
        {
            // 1) 效果块上限（设计 §36.1）
            Assert.Equal(8, ForgeFieldMetaTable.MaxEffectBlocks);

            // 2) 投送 kind = 5 值（审察 M6 原 4 值；模块组装化批 B4 恢复「自身位移」dash_move ⇒ 4 → 5）
            Assert.Equal(5, Field("delivery.common", "kind").EnumValues.Length);
            Assert.Contains("dash_move", Field("delivery.common", "kind").EnumValues.Select(e => e.Wire));

            // 3) 投射物判定球上限 12 + 免费档文案 2 米
            var projHit = Field("delivery.projectile", "hit_radius");
            Assert.Equal(12f, projHit.Max);
            Assert.Contains("2 米", projHit.ScoreRule);

            // 4) 投射物数量上限 10
            Assert.Equal(10f, Field("delivery.projectile", "count").Max);

            // 5) 连锁跳数与搜索半径上限
            Assert.Equal(10f, Field("delivery.chain", "count").Max);
            Assert.Equal(24f, Field("delivery.chain", "radius").Max);

            // 6) 区域持续上限 60 + 「0=不限」口径
            var zoneDuration = Field("delivery.zone", "duration");
            Assert.Equal(60f, zoneDuration.Max);
            Assert.Contains("0=不限", zoneDuration.Notes);

            // 7) 区域每跳间隔下限 0.25 秒
            Assert.Equal(0.25f, Field("delivery.zone", "tick_interval").Min);

            // 8) 召唤存续工坊上限 30
            Assert.Equal(30f, Field("effect.summon", "duration").Max);

            // 9) dash instant 费率 −2
            Assert.Contains("instant −2", Field("effect.dash", "mode").ScoreRule);

            // 10) 减益类型 6 值
            Assert.Equal(6, Field("effect.apply_debuff", "stat").EnumValues.Length);

            // 11) 驱散分类 3 值
            Assert.Equal(3, Field("effect.cleanse", "type").EnumValues.Length);

            // 12) 效果块伤害类型 10 值（修复工坊组合摸底 ③：damage.type / dot.type 只收
            //     SkillDamageTypeVocabulary 的 10 个有属性类型；无属性 `damage` 不是语法层/lint
            //     param_value_symbol 认的效果块类型，之前在下拉里诱导出必红组合 ⇒ 摘除）。
            //     「伤害拆散」段下拉仍走 DamageTypeOptions() 11 值（F11 锁，见 FixBatchF11UiTests）。
            Assert.Equal(10, Field("effect.damage", "type").EnumValues.Length);
            Assert.Equal(10, Field("effect.dot", "type").EnumValues.Length);
            AssertNoEnum("effect.damage", "type", "damage");
            AssertNoEnum("effect.dot", "type", "damage");
            Assert.Equal(11, ForgeFieldMetaTable.DamageTypeOptions().Length);

            // 13) 效果块类型 10 值 + 触发时机枚举 3 值（片 3a Q10c：per_tick 新值；片 4a-1R：execute 退役回 11 值；
            //     模块组装化批 B4：`dash` 死选项撤 ⇒ 11 → 10）
            Assert.Equal(10, Field("effect.common", "kind").EnumValues.Length);
            Assert.Equal(3, Field("effect.common", "timing").EnumValues.Length);

            // 13b) 片 4a-1R 处决并入 damage；数值配置批 a1（spec §20 E2）：meta 值域抬到**比例全值域 1.0**
            //      （有效写闸 = cfg 单体/群体帽，缺省 0.3/0.1）；缺省值仍 0.3
            //      + 即死开关 Toggle 缺省 0（倍率不进独立字段：execute=1 时 damage.scale 承载 [0.5,3.0]，B5 单源锁在 L9）
            var hpThreshold = Field("effect.damage", "hp_threshold");
            Assert.Equal(1f, hpThreshold.Max);
            Assert.Equal(0f, hpThreshold.Min);
            Assert.Equal("0.3", hpThreshold.Default);
            Assert.Equal("execute = 1", hpThreshold.VisibleWhen);
            var executeToggle = Field("effect.damage", "execute");
            Assert.Equal(ForgeControlKind.Toggle, executeToggle.Control);
            Assert.Equal("0", executeToggle.Default);

            // 14) 目标类型 7 值（§1.2 删 world_terrain / none 后）
            Assert.Equal(7, Field("target", "kind").EnumValues.Length);

            // 15) 触发方式 4 值（swing_launch 删除后）
            Assert.Equal(4, Field("trigger", "kind").EnumValues.Length);

            // 16) 被动生效条件 11 值（P2/C5 补 on_kill/on_block/on_dodge；旧内联 8 值 → 派生 11 值）
            Assert.Equal(11, Field("passive", "trigger").EnumValues.Length);

            // 17) 主动属性下拉 34 值（词表仍 35：§29.3「都可用 21 + 仅主动 14」；批 C P1 摘掉 counter_attack
            //     —— 片 B6-c 起 apply_buff{stat=counter_attack} 已不产生反击伤害，下拉里再摆就是「选了不生效」的诱饵）
            Assert.Equal(34, Field("effect.apply_buff", "stat").EnumValues.Length);
            Assert.Equal(34, Field("effect.apply_buff", "stat2").EnumValues.Length);
            // 摘的是下拉面不是词表面：属性仍在总表里、仍能编译/计价（黄码 counter_attack_buff_retired 保留）
            Assert.Contains(ForgeStatVocabulary.All, e => e.Wire == "counter_attack");
            Assert.True(ForgeFieldMetaTable.IsStatDropdownRetired("counter_attack"));
            Assert.DoesNotContain(Field("effect.apply_buff", "stat").EnumValues, o => o.Wire == "counter_attack");
            // 被动词表不受牵连（counter_attack 本就不进被动下拉）
            Assert.DoesNotContain(Field("passive", "effects.stat").EnumValues, o => o.Wire == "counter_attack");

            // 18) 被动属性下拉 34 值（§29.3「都可用 21 + 仅被动 14」）
            //     C 平衡批 C2（2026-12-14）：只摘**暂锁**的 next_attack_pct（被动 proc 机制未接线，登记池 G-2）——
            //     与主动 counter_attack 的「退役」不同：这是暂锁，将来会开放（单源 PassiveLockedStatRules）。
            Assert.Equal(34, Field("passive", "effects.stat").EnumValues.Length);
            // 摘的是下拉面不是词表面：35 键全部仍合法、仍计价、仍进导出词表
            Assert.Equal(35, ForgeStatVocabulary.PassiveOptions().Count);
            Assert.True(PassiveLockedStatRules.IsLockedStatWire("next_attack_pct"));
            Assert.DoesNotContain(Field("passive", "effects.stat").EnumValues, o => o.Wire == "next_attack_pct");
            // 锁的是被动卡专属值：主动下拉本就无此键（它不在 ActiveOptions），故主动 34 不受牵连
            Assert.Equal(34, Field("effect.apply_buff", "stat").EnumValues.Length);

            // 20) 目标类型七值中文标签逐字 == §3.3 定稿（设计 §1.1，禁「敌方」前缀；验收 D1 防回潮）
            Assert.Equal(
                "self|自身|enemy_front_single|单体|enemy_cone|扇形|enemy_circle_self|圆形·自己"
                + "|enemy_circle_point|圆形·指定地点|allies_radius|圆形·指定目标|enemy_line|直线",
                JoinWireLabel(Field("target", "kind").EnumValues));

            // 21) 触发方式四值中文标签逐字 == §3.3 定稿（设计 §二，禁现役旧词表；验收 D2 防回潮）
            Assert.Equal(
                "instant|按下立即|channel_hold|按住引导|empower|攻击时附带|reactive_window|受击时",
                JoinWireLabel(Field("trigger", "kind").EnumValues));
        }

        // ---- 7b. 被动 trigger 下拉 **派生单源锁**（P2/C3） ----

        // wire 表 == SkillV2Enums.PassiveTriggerNames（申明序）；中文 == SkillForgeFieldLabels.EnumValue("trigger", wire)
        // （与顶层/专家档 trigger Select 同一个漏斗）。任一侧再写第三套词 / 第二份 wire 列表，本条即红。
        [Fact]
        public void L5b_PassiveTriggerOptions_DeriveFromSingleSource()
        {
            ForgeFieldMeta meta = Field("passive", "trigger");
            Assert.Equal(SkillV2Enums.PassiveTriggerNames.Count, meta.EnumValues.Length);
            Assert.Equal(11, meta.EnumValues.Length);
            for (int i = 0; i < SkillV2Enums.PassiveTriggerNames.Count; i++)
            {
                string wire = SkillV2Enums.PassiveTriggerNames[i];
                Assert.Equal(wire, meta.EnumValues[i].Wire);
                Assert.Equal(SkillForgeFieldLabels.EnumValue("trigger", wire), meta.EnumValues[i].Label);
                Assert.NotEqual(wire, meta.EnumValues[i].Label);   // 11 值必须都有中文
            }
            // 富措辞并入后的逐字锁（工坊现役 UI 用词）：防回退成旧短词或再造内联副本
            Assert.Equal(
                "none|常驻|hp_below|血量低于阈值|backstab|背刺时|on_hit|命中后|on_hit_taken|受伤后"
                + "|on_kill|击杀后|on_block|格挡后|on_dodge|翻滚后|out_of_combat|脱战时|ally_aura|友军光环"
                + "|true_body_active|真身激活时",
                JoinWireLabel(meta.EnumValues));
        }

        // ---- 8. L8 层名闭集 + 声明序 ----

        [Fact]
        public void L8_LayerNames_ClosedSet_AndDeclarationOrder()
        {
            var closed = new HashSet<string>(ForgeFieldMetaTable.LayerNames, StringComparer.Ordinal);
            Assert.Equal(20, closed.Count);   // 片 4a-1R：删 effect.execute 层（21 → 20）

            foreach (var m in ForgeFieldMetaTable.All)
            {
                Assert.Contains(m.Layer, closed);
            }

            // 声明序：层号单调不减（同层连续声明，不许跨层夹花；文档节序/导出层序靠它稳定）
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < ForgeFieldMetaTable.LayerNames.Count; i++) index[ForgeFieldMetaTable.LayerNames[i]] = i;
            int prev = -1;
            foreach (var m in ForgeFieldMetaTable.All)
            {
                int cur = index[m.Layer];
                Assert.True(cur >= prev, "层声明序错乱：" + m.Layer + " / " + m.Field);
                prev = cur;
            }
        }

        // ---- 9. L9 片 4a-1R 处决并入 damage 块属性契约锁 ----

        [Fact]
        public void L9_DamageExecuteAttribute_ContractLocked()
        {
            // ① 独立 execute 层已退役：层名闭集不含它（kind 负锁 = 块种类回 11 值后不得回潮）
            Assert.DoesNotContain("effect.execute", ForgeFieldMetaTable.LayerNames);
            Assert.Empty(ForgeFieldMetaTable.ForLayer("effect.execute"));
            var kindEnum = Field("effect.common", "kind").EnumValues;
            // B4：`dash` 撤除后 10 值（execute 退役口径不变）
            Assert.Equal(10, kindEnum.Length);
            Assert.DoesNotContain(kindEnum, e => string.Equals(e.Wire, "execute", StringComparison.Ordinal));

            // ② 处决属性住 effect.damage 层：execute（即死 Toggle，def 0）+ hp_threshold（处决线，仅 execute=1 显示）
            var damageRows = ForgeFieldMetaTable.ForLayer("effect.damage");
            Assert.Equal(7, damageRows.Count);
            Assert.Contains(damageRows, r => string.Equals(r.Field, "execute", StringComparison.Ordinal));
            Assert.Contains(damageRows, r => string.Equals(r.Field, "hp_threshold", StringComparison.Ordinal));

            var executeToggle = Field("effect.damage", "execute");
            Assert.Equal(ForgeControlKind.Toggle, executeToggle.Control);
            Assert.Equal("0", executeToggle.Default);

            // ③ 值域：阈值 meta max = 比例全值域 1.0（spec §20 E2；有效写闸是 cfg 帽，不是 meta）；
            //     倍率承载在 scale，值域 [0.5,3.0]
            Assert.Equal(1f, Field("effect.damage", "hp_threshold").Max);
            Assert.Contains("MultiplierMin", Field("effect.damage", "scale").Notes);
            Assert.Contains("MultiplierMax", Field("effect.damage", "scale").Notes);

            // ④ 窗口技能级生效（B6）与出料中性化（A1）必须写在 notes 里（不给读者留陷阱）
            Assert.Contains("技能级", executeToggle.Notes);
            Assert.Contains("中性", Field("effect.damage", "scale").Notes);
        }

        // ---- 工具 ----

        private static ForgeFieldMeta Field(string layer, string field)
        {
            var found = TryField(layer, field);
            Assert.True(found != null, "字段不存在：" + layer + " / " + field);
            return found;
        }

        private static ForgeFieldMeta TryField(string layer, string field)
        {
            foreach (var m in ForgeFieldMetaTable.All)
            {
                if (string.Equals(m.Layer, layer, StringComparison.Ordinal)
                    && string.Equals(m.Field, field, StringComparison.Ordinal))
                {
                    return m;
                }
            }
            return null;
        }

        private static void AssertNoField(string layer, string field)
        {
            Assert.True(TryField(layer, field) == null, "负锁字段回潮：" + layer + " / " + field);
        }

        // wire→中文按声明序拉平断言（逐字对位，防标签漂移与重排）
        private static string JoinWireLabel(ForgeEnumOption[] enums)
        {
            return string.Join("|", enums.Select(e => e.Wire + "|" + e.Label));
        }

        private static void AssertNoEnum(string layer, string field, string wire)
        {
            var m = Field(layer, field);
            Assert.True(!m.EnumValues.Any(e => string.Equals(e.Wire, wire, StringComparison.Ordinal)),
                "负锁枚举值回潮：" + layer + " / " + field + " = " + wire);
        }
    }
}
