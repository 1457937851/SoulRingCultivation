using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 模板库三来源 + 另存为模板（M8-04d；纯核心层，零 Unity）
    // ①基线 505 适配：ActiveSkillRowV2 → SkillTemplate，元数据从 CSV school/targeting 推导。
    // ②原型模式种子（≥12）：策展自组合调研 + E1 雷泽囚笼 + H4 传送×投送矩阵 + H5 赋能发现。
    // ③另存为模板：自定义 SkillDefV3 → 提升为模板，TMPL_ 唯一 ID 防撞。
    // 降型编译验证在 xUnit（SkillDefV3Downcast.TryCompile）；组合模板把接线藏进模板，
    // field_tag/finisher/反应表等无消费端字段留高级模式（不落地，见各种子注释）。
    // ============================================================================================

    public static class SkillDefV3TemplateSeeds
    {
        // ============================================================================================
        // 来源①：基线 505 适配
        // ============================================================================================

        /// <summary>V2 主动行 → 模板（定义走 SkillDefV3Migrator，元数据从 school/targeting/delivery/payload 推导）。</summary>
        public static SkillTemplate FromActiveRowV2(ActiveSkillRowV2 row)
        {
            if (row == null) return null;
            SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
            var meta = new SkillTemplateMeta
            {
                Category = DeriveCategory(row.Targeting, row.Delivery, row.SpecialHandler, row.Payloads),
                School = row.School ?? "",
                Preview = row.DisplayDesc ?? "",
                Budget = EstimateBudget(def)
            };
            meta.Tags.Add(SkillV2Enums.ToWire(row.Targeting));
            meta.Tags.Add(SkillV2Enums.ToWire(row.Delivery));

            return new SkillTemplate
            {
                Id = SkillTemplateRules.DeriveBaseId(row.SkillId),
                Definition = def,
                Meta = meta,
                Interaction = DeriveInteraction(row.Targeting, row.Delivery),
                Source = SkillTemplateSource.Baseline
            };
        }

        /// <summary>基线全部主动行 → 模板目录（505 个天然即模板；不碰 CSV，输入由调用方解析）。</summary>
        public static List<SkillTemplate> AdaptBaselineActive(IEnumerable<ActiveSkillRowV2> rows)
        {
            var list = new List<SkillTemplate>();
            if (rows == null) return list;
            foreach (var row in rows)
            {
                SkillTemplate t = FromActiveRowV2(row);
                if (t != null) list.Add(t);
            }
            return list;
        }

        // ============================================================================================
        // 来源①-b：v3 运行时库（1082 条，带后缀 id）适配 —— 2026-12-07 片 1′ 模板源换轨
        // ============================================================================================

        /// <summary>
        /// v3 运行时库定义 → 模板目录（换轨后魂技工坊的**基线来源**；<see cref="FromActiveRowV2"/> 的旧 CSV 路径
        /// 仍保留给存量用例，不是死代码）。
        /// <para><b>为什么必须直取 def、禁走 <c>ToActiveRowV2</c> + <c>FromActiveRowV2</c> 往返</b>：V2 行只有 17 列，
        /// 往返会把 <c>gate</c> / <c>modifiers</c> / <c>empower</c> / <c>segments</c> / <c>toggle</c> / <c>passive_link</c> / 演出 7 件 /
        /// 获取 8 件等 V3 专有字段**静默清空** ⇒ 换皮后会退化成「只剩壳」（规格 §1 红线 / §8 P0-3）。</para>
        /// <para><b>隔离深拷贝</b>：<see cref="SkillDefV3Json.Serialize"/> → <see cref="SkillDefV3Json.TryDeserialize"/>。
        /// 面板编辑区改参不得污染模板库（沿用 04d「选用 = 深拷贝」契约）。开销登记见规格 §8 P1-5：
        /// <see cref="SkillBaselineLibrary.LoadAll"/> 已逐条 JSON 往返一次，此处再往返一次 = 每次开面板 2×1082 次序列化
        /// （~0.1s 量级），换来模板库与运行时库互不共享引用，值。</para>
        /// <para><b>id 规则</b>：<see cref="SkillTemplateRules.DeriveBaseId"/> ⇒ <c>TMPL_W01_A01a</c>（带 v3 变体后缀）；
        /// <b>预算</b>：G28 真公式 <see cref="SkillForgeBudget.Estimate"/>（与右栏同源，替换旧
        /// <see cref="EstimateBudget"/> 占位值——属已知改善，见规格 §8 P1-6）。</para>
        /// </summary>
        public static List<SkillTemplate> AdaptBaselineDefs(IEnumerable<SkillDefV3> defs)
        {
            var list = new List<SkillTemplate>();
            if (defs == null) return list;
            foreach (var def in defs)
            {
                SkillTemplate t = FromDef(def);
                if (t != null) list.Add(t);
            }
            return list;
        }

        /// <summary>单条 v3 定义 → 模板（换轨路径，语义见 <see cref="AdaptBaselineDefs"/>）。</summary>
        private static SkillTemplate FromDef(SkillDefV3 def)
        {
            if (def == null) return null;

            // 深拷贝：模板库不得与调用方（运行时库快照 / 编辑器工作副本）共享同一份引用。
            SkillDefV3 isolated;
            string error;
            if (!SkillDefV3Json.TryDeserialize(SkillDefV3Json.Serialize(def), out isolated, out error) || isolated == null)
            {
                // 往返失败 = 定义含序列化无法表达的脏值（NaN/±Inf）：该条不进模板目录，但不静默消失（留痕不抛）。
                var sink = SkillGovernanceRules.WarningSink;
                if (sink != null)
                {
                    sink("魂技工坊：模板\"" + (def.SkillId ?? "")
                        + "\"快照失败（序列化往返不成立），本条不进模板目录" + (string.IsNullOrEmpty(error) ? "" : "：" + error));
                }
                return null;
            }

            var meta = new SkillTemplateMeta
            {
                Category = DeriveCategory(isolated),          // §8 P0-3②：Kind==Passive ⇒ Passive（504 条被动有归宿）
                School = isolated.School ?? "",
                Preview = isolated.DisplayDesc ?? "",
                Budget = SkillForgeBudget.Estimate(isolated).Total // G28 真值（与右栏预算同源）
            };
            // §8 P1-9：Tags 与旧路径对齐（搜索靠这两个 wire 标签过滤瞄准/投送）
            meta.Tags.Add(SkillV2Enums.ToWire(isolated.Targeting));
            meta.Tags.Add(SkillV2Enums.ToWire(isolated.Delivery));

            return new SkillTemplate
            {
                Id = SkillTemplateRules.DeriveBaseId(isolated.SkillId),
                Definition = isolated,
                Meta = meta,
                Interaction = DeriveInteraction(isolated.Targeting, isolated.Delivery),
                Source = SkillTemplateSource.Baseline
            };
        }

        // ============================================================================================
        // 来源②：原型模式种子（≥12）
        // ============================================================================================

        /// <summary>
        /// 构造 14 个原型模式种子模板。除 #4（delivery=empower）外，每个定义都保证能降型→ActiveSkillRowV2→TryCompile 全过
        /// （xUnit 锁定），因此只用现有可编译的 targeting/delivery/payload/param 组合；#4 自 W2b-5a（空参数合法 + Arm 链）
        /// 与 W2b-5b（命中钩子/武器过滤/预算折入/lint 全实装）起运行时已全链可消费，本模板仍按 schema-first 口径展示高级字段。
        /// 尚未接线的语义缺口（G19 反应 / G23 印记引爆 / G3 传送变体）在该种子注释里注明降型口径，字段留高级模式不落地。
        /// **G7 垂直下落 / G12 武器陨石自 R4-b 起已接线**：`spawn_height` / `fall` / `prefab` /
        /// `weapon_prefab` / `weapon_scale` 都是真键（07 单已实装消费端），#1 与 #6 两个模板直接吃这些键，
        /// 不再「降型到投射物钝击」糊过去。
        /// </summary>
        public static List<SkillTemplate> BuildArchetypes()
        {
            var list = new List<SkillTemplate>
            {
                // 1. 武器陨石（G12 archetype）：R4-b/C29 改为**真陨石形态** —— 不再用 orbit_weapon_volley 引导齐射，
                //    而是 07 的天降弹道：fall=1（垂直下落）+ spawn_height（出生高）+ count=3（落点周围小圆环错开）+ 
                //    weapon_prefab / weapon_scale（换武器换尺寸，G8「同模板换剑/斧/锤」就靠这两个键）。
                //    视觉与伤害正交（ADR-0005）：武器只是造型，伤害仍由 payload 的 fire 决定。
                Archetype("weapon_meteor", "武器陨石", SkillTemplateCategory.Damage, "强攻",
                    new[] { "天降", "火", "齐射" }, "在落点上空凝聚三柄巨型武器砸落，落地爆出火焰冲击。",
                    22f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Both, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "4";
                        def.TargetParams["range"] = "25";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "26";
                        def.DeliveryParams["count"] = "3";
                        // G7：垂直下落 + 出生高度（fall=1 且不写 spawn_height 时会回落到 18m 缺省）
                        def.DeliveryParams["fall"] = "1";
                        def.DeliveryParams["spawn_height"] = "22";
                        // G8：武器造型与尺寸（R4-b/C28 新增的 weapon_prefab 键；换斧/锤只改这一个值）
                        def.DeliveryParams[SkillVanillaWeaponCatalog.ParamKey] = "sword_iron";
                        def.DeliveryParams["weapon_scale"] = "1.8";
                        def.DeliveryParams["splash_radius"] = "3.5";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.2", "type=fire"));
                    }),

                // 2. 领域处决·雷泽囚笼（E1 组合模板；本片仅 slow 域 + 雷 stagger=2，Wet 反应/印记引爆接线归 09/11）
                Archetype("domain_execution", "领域处决", SkillTemplateCategory.Combo, "控制",
                    new[] { "领域", "雷", "减益", "组合" }, "铺设雷域减速敌人并雷电爆发削韧处决（反应/印记接线待 09/11 单）。",
                    30f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Both, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "5";
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.PersistentZone;
                        def.DeliveryParams["duration"] = "6";
                        def.DeliveryParams["tick_interval"] = "1";
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat=slow", "duration=4"));
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=lightning", "stagger=2"));
                    }),

                // 3. 传送箭·自身闪（H4；模块组装化 B5b：`special_traversal` 钩子已硬退役，
                //    本模板改为纯模块形态——“自身闪”那个瞬间位移能力归位移卡/`dash_move`，
                //    这里只留“射出火矢 + 落点火伤”的投射物+伤害块，不再挂钩子）
                Archetype("teleport_arrow_self", "传送箭·自身闪", SkillTemplateCategory.Displacement, "敏攻",
                    new[] { "位移", "火", "投射物" }, "射出火矢，命中落点后引燃周围。",
                    24f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "2";
                        def.TargetParams["range"] = "30";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "25";
                        def.DeliveryParams["splash_radius"] = "4";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=fire"));
                    }),

                // 4. 攻击附魔·火箭（G29/G30：delivery=empower 运行时已全链实装（W2b-5a Arm 链 + W2b-5b 命中钩子），
                //    本模板仍按 schema-first 口径展示高级字段；lint 已由 empower_no_payload / unlimited_window 接管）
                Archetype("attack_empower_fire", "攻击附魔·火箭", SkillTemplateCategory.Combo, "强攻",
                    new[] { "赋能", "火", "弓" }, "赋能：下次射击附火爆炸（消费端归 10 单）。",
                    18f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Highlight, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "30";
                        def.Delivery = SkillDelivery.Empower;
                        def.Empower = new SkillDefEmpowerV3
                        {
                            WindowType = SkillDefWindowType.Count,
                            WindowCount = 1,
                            Repeat = SkillDefRepeatMode.Refresh,
                            AttackPayload = Payload(SkillPayloadKind.Damage, "scale=1", "type=fire")
                        };
                        def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = SkillDefWeaponFilter.BowOnly };
                    }),

                // 5. 印记引爆（G23；标记层数+阈值引爆未接线→降型到 vulnerable 减益+精神伤害）
                Archetype("mark_detonate", "印记引爆", SkillTemplateCategory.Debuff, "控制",
                    new[] { "减益", "精神", "单体" }, "给目标烙下弱点印记，随即以精神伤害引爆。",
                    16f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Highlight, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "25";
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat=vuln", "duration=3"));
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.5", "type=spirit", "stagger=1"));
                    }),

                // 6. 天降武器（G7）：R4-b/C29 真接 07 键 —— 垂直下落 + 出生高 + 原版**投射物**造型（prefab）。
                //    使用「燧石/青铜投矛」这类武器形状的原版弹道当从天而降的巨型武器，伤害仍走 payload 钝击
                //    （造型与伤害正交，ADR-0005）。想让天降的是剑/斧/锤，就把 prefab 改成 weapon_prefab（见 #1）。
                Archetype("sky_weapon_drop", "天降武器", SkillTemplateCategory.Damage, "强攻",
                    new[] { "钝击", "天降", "原版造型" }, "召唤一把巨型投矛从天而降，砸中落点造成钝击与踉跄。",
                    20f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "3";
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "24";
                        // G7：垂直下落 + 出生高度
                        def.DeliveryParams["fall"] = "1";
                        def.DeliveryParams["spawn_height"] = "16";
                        // 07 原版弹道造型（值域单源 SkillVanillaProjectileCatalog；青铜投矛 = 武器形状的弹道）
                        def.DeliveryParams[SkillVanillaProjectileCatalog.ParamKey] = "bronzespear_projectile";
                        def.DeliveryParams["weapon_scale"] = "2.5";
                        def.DeliveryParams["splash_radius"] = "3";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.2", "type=blunt", "stagger=1"));
                    }),

                // 7. 范围增益（辅助；allies_radius + apply_buff 双属性可选）
                Archetype("area_buff", "范围增益", SkillTemplateCategory.Buff, "辅助",
                    new[] { "增益", "友军" }, "鼓舞周围友军，一段时间内提升伤害。",
                    12f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.Fixed, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.AlliesRadius;
                        def.TargetParams["radius"] = "8";
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat=damage_pct", "value=30", "duration=10"));
                    }),

                // 8. 单体控制（控制；stun 减益）
                Archetype("single_control", "单体控制", SkillTemplateCategory.Debuff, "控制",
                    new[] { "控制", "单体" }, "眩晕前方单体目标片刻。",
                    10f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Highlight, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "30";
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat=stun", "duration=2"));
                    }),

                // 9. 投射物齐射（敏攻；扇形 spread 齐射）
                Archetype("projectile_volley", "投射物齐射", SkillTemplateCategory.Damage, "敏攻",
                    new[] { "投射物", "扇形", "齐射" }, "向扇形区域齐射多发穿刺弹。",
                    17f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.Fixed, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCone;
                        def.TargetParams["angle"] = "60";
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "25";
                        def.DeliveryParams["count"] = "5";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=pierce"));
                    }),

                // 10. 位移冲刺（敏攻；dash_move 独占位移能力，B5b 已摘 `special_traversal` 钩子）
                Archetype("dash_charge", "位移冲刺", SkillTemplateCategory.Displacement, "敏攻",
                    new[] { "位移", "钝击" }, "沿直线冲刺，路径上敌人受钝击踉跄。",
                    15f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.Fixed, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyLine;
                        def.TargetParams["length"] = "12";
                        def.TargetParams["width"] = "2";
                        def.Delivery = SkillDelivery.DashMove;
                        def.DeliveryParams["distance"] = "12";
                        def.DeliveryParams["mode"] = "shadow_dash";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=blunt", "stagger=1"));
                    }),

                // 11. 护盾（防御；self + apply_buff shield_hp）
                Archetype("shield", "护盾", SkillTemplateCategory.Buff, "防御",
                    new[] { "增益", "自身" }, "给自己套一层临时护盾，吸收伤害。",
                    11f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.None, DistanceMode = SkillTemplateDistanceMode.Fixed, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.Self;
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat=shield_hp", "value=200", "duration=10"));
                    }),

                // 12. 治疗 HoT（治疗；persistent_zone + heal_resource 持续回血）
                Archetype("heal_hot", "治疗 HoT", SkillTemplateCategory.Buff, "治疗",
                    new[] { "治疗", "友军", "领域" }, "铺设治愈领域，持续回复周围友军生命。",
                    13f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Projection, DistanceMode = SkillTemplateDistanceMode.Fixed, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.None },
                    def =>
                    {
                        def.Targeting = SkillTargeting.AlliesRadius;
                        def.TargetParams["radius"] = "8";
                        def.Delivery = SkillDelivery.PersistentZone;
                        def.DeliveryParams["duration"] = "6";
                        def.DeliveryParams["tick_interval"] = "1";
                        def.Payloads.Add(Payload(SkillPayloadKind.HealResource, "resource=hp", "amount=10"));
                    }),

                // 13. 单体爆发（强攻；高速投射物精神伤）
                Archetype("single_nuke", "单体爆发", SkillTemplateCategory.Damage, "强攻",
                    new[] { "精神", "单体" }, "发射高速精神弹，重创单体目标。",
                    19f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Highlight, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "30";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "30";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=2", "type=spirit", "stagger=1"));
                    }),

                // 14. 连锁雷链（强攻；chain_jump 连锁跳击）
                Archetype("chain_lightning", "连锁雷链", SkillTemplateCategory.Damage, "强攻",
                    new[] { "雷", "连锁" }, "雷击单体并在敌人间连锁跳跃。",
                    16f,
                    new SkillTemplateInteraction { AimFeedback = SkillTemplateAimFeedback.Highlight, DistanceMode = SkillTemplateDistanceMode.AimPoint, CastMode = SkillTemplateCastMode.Instant, FailFeedback = SkillTemplateFailFeedback.Hud },
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.ChainJump;
                        def.DeliveryParams["count"] = "4";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=lightning"));
                    })
            };
            return list;
        }

        // ============================================================================================
        // 来源②-b：展示模板（2026-12-08 片 5：片 A 17 条主动形态 + 片 B 16 条特殊/获取/被动/独特 = 33 条）
        // ============================================================================================

        /// <summary>
        /// 构造「展示模板」——给**运行时已实装、lint 已校验、专用编辑器已做完，但内置 1082 条零范例**的机制
        /// 各补一条可看可抄的范例（玩家在工坊里不再面对一片空字段）。
        /// <para><b>为什么单独一个入口、不并进 <see cref="BuildArchetypes"/> / <see cref="BuildModuleTemplates"/></b>：
        /// 原型表被 8 处 <c>Assert.Equal(14, …)</c> 与两条行为禁令钉死（禁 SwingLaunch、empower 恰 1 条），
        /// 模块表被 <c>Assert.Equal(3, …)</c> 钉死；展示模板是**第三张表**，插在任何一张里都会把那批锁打红。</para>
        /// <para><b>wuhun_id 一律留空</b>（唯一例外：<c>showcase_passive_link</c> 的联动壳必挂真实武魂）——与 14 条原型同口径，
        /// 模板只是骨架，归属武魂由「复制为自定义」时绑定；空值由 lint 红 <c>required_wuhun_id</c> 提示玩家
        /// （本表 33 条除 passive_link 一条外全部落在该白名单内）。</para>
        /// <para><b>Meta.Budget 逐条覆写</b>：走 G28 真公式 <see cref="SkillForgeBudget.Estimate"/>（与右栏预算同源）。
        /// 刻意**不改**共享工厂 <see cref="Archetype"/> 的 budget 字面量口径——原型表的 22f / 30f 等手写值
        /// 被 <c>SkillForgeCatalogTests.PreviewCard_CarriesMetadata</c> 逐字断言（武器陨石 Budget==22f），
        /// 一改就红（审察修正案 §9 P0-7）。</para>
        /// <para><b>字段级配置逐条照抄 spec-forge-showcase-2026-12-08.md §9.3「片 A」「片 B」两张表</b>：
        /// 名字 ≤4 字（HUD 截断口径），流派取六系之一，标签首项固定「展示」便于玩家搜索过滤。
        /// 片 B 的 6 条被动在本方法内把 <c>Kind</c> 覆写成 <see cref="SkillDefKind.Passive"/>（工厂只产主动骨架，
        /// 所以不改工厂签名、只在 configure 回填里覆写）。</para>
        /// </summary>
        public static List<SkillTemplate> BuildShowcaseTemplates()
        {
            // 工厂第 7 参 budget 传 0f = 占位：本方法返回前逐条用 G28 真值覆写（见下方循环与 P0-7 说明）。
            var list = new List<SkillTemplate>
            {
                // 1 连锁连击：enemy_front_single（连锁起点）× chain_jump（count=跳数；radius=链跳范围）。
                // legacy 退役批 R3b-2a：原「扇形连击」enemy_cone×multi_hit 随 multi_hit 形态删除改 chain_jump（尘拍）。
                Archetype("showcase_chain_combo", "连锁连击", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "连锁", "连击" }, "对正前方单体发起连锁斩击，在近处敌人之间连续跳跃三次。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.ChainJump),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "12";
                        def.Delivery = SkillDelivery.ChainJump;
                        def.DeliveryParams["count"] = "3";
                        def.DeliveryParams["radius"] = "6";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=slash"));
                    }),

                // 2 连锁电弧：chain_jump（count 必填；radius = 链跳范围）。标签**禁打「雷」**（名不含雷，防名实不一致）
                Archetype("showcase_chain_arc", "连锁电弧", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "连锁", "闪电" }, "电弧击中目标后在近处敌人之间连续跳跃四次。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.ChainJump),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.ChainJump;
                        def.DeliveryParams["count"] = "4";
                        def.DeliveryParams["radius"] = "8";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=lightning"));
                    }),

                // 4 双手赋能：**hands 的唯一正确落点**（§9 P0-1）——delivery=empower 的命中钩子才读 weapon_filter。
                //   empower 投送**不接受任何 delivery_params**（AcceptsNoDeliveryParams），窗口全在 empower 块里。
                Archetype("showcase_twohand_empower", "双手赋能", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "赋能", "双手" }, "赋能：下一次双手武器攻击附带一次火焰爆伤。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Empower),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "30";
                        def.Delivery = SkillDelivery.Empower;
                        def.Empower = new SkillDefEmpowerV3
                        {
                            WindowType = SkillDefWindowType.Count,
                            WindowCount = 1,
                            Repeat = SkillDefRepeatMode.Refresh,
                            AttackPayload = Payload(SkillPayloadKind.Damage, "scale=1.2", "type=fire")
                        };
                        def.WeaponFilter = new SkillDefWeaponFilterV3
                        {
                            Filter = SkillDefWeaponFilter.Any,
                            Hands = SkillWeaponHands.Two
                        };
                    }),

















                // 13 真身形态：true_body_variant（**零 lint 覆盖** ⇒ 写错会静默回落主计划，
                //   测试必须跑 SkillDefV3Migrator.BuildTrueBodyVariant + TryCompile 断言成功，§9.4 / P1-6）
                Archetype("showcase_truebody_form", "真身形态", SkillTemplateCategory.Buff, "强攻",
                    new[] { "展示", "真身", "变体" }, "进入真身态后，本技按变体载荷打出更高一档的火焰爆发。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyCircleSelf, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCircleSelf;
                        def.TargetParams["radius"] = "6";
                        def.Delivery = SkillDelivery.Instant;
                        def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true };
                        def.TrueBodyVariant.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=2", "type=fire"));
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=fire"));
                    }),



                // 15 投掷消耗：cost_item（prefab 与 count **必须同时非空非 0**，半配置等于没配）
                Archetype("showcase_reagent_throw", "投掷消耗", SkillTemplateCategory.Damage, "敏攻",
                    new[] { "展示", "材料消耗", "投掷" }, "每次施放消耗三份木材，掷出一发高速穿刺投矛。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Projectile),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "25";
                        def.Delivery = SkillDelivery.Projectile;
                        def.DeliveryParams["speed"] = "25";
                        def.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 3 };
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.3", "type=pierce"));
                    }),

                // 16 三层充能：charges（多层充能 + 冷却；charges 元数据下限 1）
                Archetype("showcase_charged_shot", "三层充能", SkillTemplateCategory.Damage, "敏攻",
                    new[] { "展示", "充能", "层数" }, "一次存下三层充能，八秒冷却内可连续放出三次。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "25";
                        def.Delivery = SkillDelivery.Instant;
                        def.Charges = 3;
                        def.Cd = 8f;
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.4", "type=pierce"));
                    }),

                // 17 流派共冷：cooldown_group（非空串；与 #6 的 combo_window.scope_value 同名，两条模板互为范例）
                Archetype("showcase_shared_cd", "流派共冷", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "冷却组", "共享冷却" }, "同组技能共享一段冷却：放完这条，同组另一条也在转。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.Cd = 6f;
                        def.CooldownGroup = "showcase_shared";
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=fire"));
                    }),

                // ==================== 片 B（16 条）：特殊投送 / 获取规则 / 被动 / 独特能力 ====================

                // 18 引导汲取：`channel` 矩阵 + `interrupt_matrix` 只在**持续引导**投送里被消费（写在别的投送形态上 =
                //   黄 channel_matrix_not_consumed_by_shape）⇒ 本条必须 delivery=channel_hold + delivery_params{duration}。
                //   🔴 刻意**不写** toggle（开关态与引导互斥，红 toggle_channel_conflict）；
                //   🔴 刻意**不写** delivery_params.lock_move（与 channel.move_policy 双写 ⇒ 黄 channel_move_gate_conflict）
                Archetype("showcase_drain_channel", "引导汲取", SkillTemplateCategory.Debuff, "控制",
                    new[] { "展示", "引导", "持续" }, "按住引导，每秒从周围敌人身上持续抽取魂力并造成伤害。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyCircleSelf, SkillDelivery.ChannelHold),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCircleSelf;
                        def.TargetParams["radius"] = "6";
                        def.Delivery = SkillDelivery.ChannelHold;
                        def.DeliveryParams["duration"] = "6";
                        def.SpiritDrainPerSec = 5f;
                        // 手写叙事文案（desc_auto=false 才显示；true 会被 SkillForgeDescription 的生成串覆盖）
                        def.DescAuto = false;
                        def.DisplayDesc = "按住引导 6 秒，持续汲取周围敌人魂力并造成伤害。引导期间可以慢速走位（移速降到四成）；"
                            + "必须至少引导 2 秒否则本次白费，2 秒后松手无效、要撑满 6 秒才结算终段。"
                            + "引导越久每秒魂力消耗越高（每秒涨半档、最高 2 倍），脉冲伤害也随引导时长提高（最高 2 倍）。";
                        def.Channel = new SkillDefChannelV3
                        {
                            // 🔴 必须与 delivery_params.duration 同写 6：预算 DrainCurveMultiplier / 时间轴读的是这个
                            Duration = 6f,
                            // 最短有效 2s：松手早于它 ⇒ 终段作废
                            Min = 2f,
                            // 非默认：引导期可慢速走位（locked = 旧行为 = 展示面为零）
                            MovePolicy = "slow",
                            // 非默认：移速×0.4（0 = 缺省慢速档 0.5；runtime 夹 [0.1,1]）
                            MoveSlowMult = 0.4f,
                            // 🔴 turn_policy 保持默认 none：slow/free 宿主零消费点（ClampYaw / SlowTurnDegPerSecond 只有
                            //    Core 定义 + xUnit 调用）⇒ 写成 slow/free 就是新的哑范例
                            TurnPolicy = "none",
                            // 非默认：撑满 6s 才结算终段（on_release = 旧行为）
                            ReleaseMode = "on_complete",
                            ReleaseOnInterrupt = false,
                            // 引导越久每秒魂力消耗越高：step ⇒ 1 + 0.5×floor(t)，2s 起封顶 2 倍
                            Drain = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Step, Rate = 0.5f, Cap = 2f }
                        };
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=0.6", "type=spirit"));
                        // 脉冲伤害随引导时长线性提高（0.2/s，封顶 2 倍；效果块级曲线挂 payload 不挂技能）
                        def.Payloads[0].ScaleByChannel = new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = 0.2f, Cap = 2f };
                    }),





                // 21 环位必给：acquire_mode=fixed + fixed_ring + min_year（三键互锁）。
                //   🔴 fixed_ring **禁 7**——第 7 环是武魂真身保留位（红 fixed_ring_7，§9.3 定 3）
                //   min_year 只在必定技（fixed_ring≥1）上被消费；写在非必定技上 ⇒ 黄 min_year_requires_fixed
                Archetype("showcase_ring_fixed", "环位必给", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "必定技", "年份门槛" }, "第 3 环必定授予，但要求该环魂环年份至少百年。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.AcquireMode = SkillDefAcquireMode.Fixed;
                        def.FixedRing = 3;   // ≠ 7（真身保留位，§9.3）
                        def.MinYear = 1;     // 档位索引 1 =「百年」（单源 MonsterScalingRules.RingTierNames）
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.2", "type=slash"));
                    }),

                // 22 稀有权重：weight（抽签权重）+ min_ring（最低入池环位）。与 #21 互为对照：一个必定、一个极稀有
                Archetype("showcase_ring_weighted", "稀有权重", SkillTemplateCategory.Damage, "强攻",
                    new[] { "展示", "权重", "环位" }, "第三环起才进随机池，抽取权重只有常规技能的五分之一。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.MinRing = 3;
                        def.Weight = 0.2f;
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1.5", "type=frost"));
                    }),

                // 23 服主直授：acquire_mode=manual（§9 P0-6 补的覆盖点）——不进随机池、也不占必定环位，只能服主手动授予
                Archetype("showcase_manual_grant", "服主直授", SkillTemplateCategory.Damage, "辅助",
                    new[] { "展示", "直授", "获取" }, "不进抽签池：只能由服主手动授予指定玩家。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyFrontSingle, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyFrontSingle;
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.AcquireMode = SkillDefAcquireMode.Manual;
                        def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale=1", "type=blunt"));
                    }),

                // 24 击杀回响：被动事件门 on_kill + chance 掷点 + icd 独立冷却。
                //   🔴 缺 mode=event ⇒ 必红 passive_mode_trigger_mismatch（默认 Permanent 只允许 trigger=none，§9 P0-3）
                Archetype("showcase_passive_on_kill", "击杀回响", SkillTemplateCategory.Passive, "强攻",
                    new[] { "展示", "被动", "击杀" }, "击杀敌人时有一半概率叠一层伤害加成，五秒内不重复触发。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Kind = SkillDefKind.Passive;
                        def.PassiveMode = PassiveMode.Event;
                        def.PassiveTrigger = PassiveTrigger.OnKill;
                        def.PassiveChance = 0.5f;
                        def.PassiveIcd = 5f;
                        def.PassiveEffects["damage_pct"] = "8";
                    }),

                // 25 格挡回敬：被动 on_block。名字**不用**「格挡反击」——那个名字撞基线 W01_A06a / W19_A06a（§9.3 改名）
                Archetype("showcase_passive_on_block", "格挡回敬", SkillTemplateCategory.Passive, "防御",
                    new[] { "展示", "被动", "格挡" }, "每次成功格挡后 4 秒内额外提高一档格挡值。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Kind = SkillDefKind.Passive;
                        def.PassiveMode = PassiveMode.Event;
                        def.PassiveTrigger = PassiveTrigger.OnBlock;
                        def.PassiveEffects["block_value"] = "10";
                    }),

                // 26 闪避余韵：被动 on_dodge（事件门三新成员之一，15b 起实装）
                Archetype("showcase_passive_on_dodge", "闪避余韵", SkillTemplateCategory.Passive, "敏攻",
                    new[] { "展示", "被动", "闪避" }, "每次成功闪避后 4 秒内额外提高一档移动速度。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Kind = SkillDefKind.Passive;
                        def.PassiveMode = PassiveMode.Event;
                        def.PassiveTrigger = PassiveTrigger.OnDodge;
                        def.PassiveEffects["move_speed_pct"] = "10";
                    }),

                // 27 弹道专精：scope_tag=projectile。
                //   🔴 必须同时带修饰槽 passive_effects{damage_pct}，否则黄 scope_tag_without_modifier_slot（权重恒 0 = 标签白写）
                Archetype("showcase_passive_projectile", "弹道专精", SkillTemplateCategory.Passive, "敏攻",
                    new[] { "展示", "被动", "弹道" }, "只强化投射类魂技：命中的投射技伤害额外提高一成。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Kind = SkillDefKind.Passive;
                        def.PassiveMode = PassiveMode.Event;
                        def.PassiveTrigger = PassiveTrigger.OnHit;
                        def.ScopeTag = PassiveScopeTags.Projectile;
                        def.PassiveEffects["damage_pct"] = "10";
                    }),

                // 28 引导专精：scope_tag=channel（与 #27 同构，只换作用域标签；同样必须带修饰槽）
                Archetype("showcase_passive_channel", "引导专精", SkillTemplateCategory.Passive, "辅助",
                    new[] { "展示", "被动", "引导" }, "只强化引导类魂技：引导技的伤害额外提高一成。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Kind = SkillDefKind.Passive;
                        def.PassiveMode = PassiveMode.Event;
                        def.PassiveTrigger = PassiveTrigger.OnHit;
                        def.ScopeTag = PassiveScopeTags.Channel;
                        def.PassiveEffects["damage_pct"] = "10";
                    }),





                // 31 召唤援军：summon（召真单位）。
                //   🔴 unit 必须是 5 只原版召唤物池内的**小写 wire**（SkillSummonUnitCatalog）——列写 Charred_Melee_Fader 会被值域拒收；
                //   🔴 刻意**不写** scale：真单位是原版生物实例，写了被忽略 ⇒ 黄 summon_scale_ignored
                Archetype("showcase_summon_ally", "召唤援军", SkillTemplateCategory.Creation, "辅助",
                    new[] { "展示", "召唤", "援军" }, "在指定点召出两只灰烬战士替你战斗三十秒。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyCirclePoint, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "6";
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.Summon,
                            "unit=charred_melee_fader", "count=2", "radius=6", "duration=30"));
                    }),

                // 32 牵引传送：teleport_targets（把目标挪到别处）。
                //   🔴 destination_mode **禁 none**（规则层拒收 ⇒ 红；§9.3 用 to_caster）
                //   尘 2026-12-09 裁决：`to_caster` 全保留（拉人能力本体），本模板回到「拉到施法者身边」语义。
                Archetype("showcase_teleport_pull", "牵引传送", SkillTemplateCategory.Displacement, "控制",
                    new[] { "展示", "传送", "牵引" }, "把范围内最多三名敌人拉到施法者身边。",
                    0f,
                    DeriveInteraction(SkillTargeting.EnemyCirclePoint, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.EnemyCirclePoint;
                        def.TargetParams["radius"] = "8";
                        def.TargetParams["range"] = "20";
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.TeleportTargets,
                            "destination_mode=to_caster", "radius=8", "count=3"));
                    }),

                // 33 死志护印：纯模块形态（模块组装化 B5b：`death_ward_seal` 钩子已硬退役，
                //     免死/反击爆炸/保命载荷全由 `apply_buff stat=death_ward` 驱动——与 W06_A09a/W11_A09a 同范式）。
                //   🔴 必须有护印载荷（stat=death_ward）：只写钩子不写载荷 ⇒ 黄 death_ward_without_lethal_keys
                //      （护印只剩「1 血 + 反炸」，不回血、不清负面、不进冷却）
                //   🔴 on_lethal_* 三键只由 stat=death_ward 那一条分支登记；写在别的 stat 上 ⇒ 红 on_lethal_keys_without_death_ward
                Archetype("showcase_last_stand", "死志护印", SkillTemplateCategory.Buff, "防御",
                    new[] { "展示", "护印", "免死" }, "十秒内受致命伤不死：保留 1 血、回三成血，并进六十秒冷却。",
                    0f,
                    DeriveInteraction(SkillTargeting.Self, SkillDelivery.Instant),
                    def =>
                    {
                        def.Targeting = SkillTargeting.Self;
                        def.Delivery = SkillDelivery.Instant;
                        def.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff,
                            "stat=death_ward", "value=1", "duration=10",
                            "on_lethal_heal_pct=30", "on_lethal_cd_s=60"));
                    })
            };

            // P0-7：budget 逐条覆写成 G28 真公式（与右栏预算同源，左栏卡片不再与右栏互相矛盾）。
            // 共享工厂 Archetype 的 budget 口径一字不动——那批手写字面量被原型表测试逐字断言。
            for (int i = 0; i < list.Count; i++)
            {
                SkillTemplate t = list[i];
                if (t == null || t.Definition == null || t.Meta == null) continue;
                t.Meta.Budget = SkillForgeBudget.Estimate(t.Definition).Total;
            }
            return list;
        }

        /// <summary>年份曲线简写（kind 固定 linear，rate/cap 由调用方给；值域由 lint 的 CheckRange 兜）。</summary>
        private static SkillDefCurveV3 Curve(float rate, float cap)
        {
            return new SkillDefCurveV3 { Kind = SkillDefCurveKind.Linear, Rate = rate, Cap = cap };
        }


        /// <summary>前置门单条件（kind + k=v 参数；参数键值域由 lint 按 kind 分流校验）。</summary>
        private static SkillDefConditionV3 Condition(SkillDefConditionKind kind, params string[] kv)
        {
            var c = new SkillDefConditionV3 { Kind = kind };
            if (kv != null)
            {
                for (int i = 0; i < kv.Length; i++)
                {
                    string item = kv[i];
                    int eq = item.IndexOf('=');
                    if (eq <= 0) continue;
                    c.Params[item.Substring(0, eq)] = item.Substring(eq + 1);
                }
            }
            return c;
        }

        private static SkillTemplate Archetype(string slug, string name, SkillTemplateCategory category, string school,
            string[] tags, string preview, float budget, SkillTemplateInteraction interaction, Action<SkillDefV3> configure)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = SkillTemplateRules.CustPrefix + slug,
                WuhunId = "", // 模板骨架：归属武魂由实例化（05 单）时绑定
                School = school,
                Name = name,
                DisplayDesc = preview,
                DescAuto = true,
                DefVersion = SkillDefV3Migrator.CurrentDefVersion
            };
            configure(def);

            // C 平衡批 C3-a2（2026-12-14，O-14=(a)）：工厂层注入缺省代价，覆盖 **33 处 Archetype() 调用**
            // （BuildArchetypes 原型 + BuildShowcaseTemplates 展示）。
            // 谓词 = 红码单源 SkillDefV3Lint.IsZeroCostNoPressure（N-10：镜像全谓词，不另写一份）。
            // 紧跟小批①（2026-12-14，严·双必须红门：红 ⇔ NOT(cd>0 AND 有代价)）⇒ 注入改成**只补缺的那一半**：
            //   · 缺 Cd 补 5、缺任何代价（一次性/持续扣/物品）补魂力 10；作者已写的那半**绝不覆盖**：
            //     显式 Cd=8f/6f 两张只补 CostSpirit=10（Cd 原值保留）；
            //     cost_item 模板（showcase_reagent_throw）代价已有 ⇒ 只补 Cd=5；
            //     被动模板（Kind=Passive）谓词先判 Active ⇒ 不碰；模块模板走 ModuleTemplate 工厂 ⇒ 不走这里。
            //   · 目的：堵死「只给冷却不给代价 / 只给代价不给冷却」两条白嫖路径（原则③ + 双必须）。
            if (SkillDefV3Lint.IsZeroCostNoPressure(def))
            {
                if (def.Cd <= 0f) def.Cd = SkillCostPressureRules.WorkshopDefaultCd;
                if (!SkillCostPressureRules.HasAnyCost(def)) def.CostSpirit = SkillCostPressureRules.WorkshopDefaultCostSpirit;
            }

            var meta = new SkillTemplateMeta
            {
                Category = category,
                School = school,
                Preview = preview,
                Budget = budget
            };
            if (tags != null)
            {
                for (int i = 0; i < tags.Length; i++) meta.Tags.Add(tags[i]);
            }

            return new SkillTemplate
            {
                Id = SkillTemplateRules.Prefix + slug,
                Definition = def,
                Meta = meta,
                Interaction = interaction,
                Source = SkillTemplateSource.Archetype
            };
        }

        /// <summary>
        /// C1：从头设计（空白）入口模板——空 SkillDefV3（默认 targeting=Self / delivery=Instant，无效果块），
        /// 选用即从零编辑。skill_id 留空由用户自填（lint 红 required_skill_id 引导）；名称/预览给出引导文案。
        /// 模板 ID = SkillTemplateRules.Prefix + FromScratchSlug（单源），供目录排序（SkillForgeWorkbench.DisplayOrderKey 判最前）与测试稳定引用。
        /// </summary>
        public static SkillTemplate BuildFromScratchTemplate()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "", // 从零开始：强制用户填自己的 skill_id（CUST_ 前缀）
                WuhunId = "",
                School = "",
                Name = "从头设计（空白）",
                DisplayDesc = "从零开始自由配置瞄准、投送与效果块，先选左侧基础前置模板可快速上手。",
                DescAuto = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                // C 平衡批 C3-a（2026-12-14）+ 紧跟小批①（严·双必须红门）：空白模板出厂即带「冷却 + 代价」两样
                // （cd 5 / 魂力 10，常量取 SkillCostPressureRules 单源），否则「只加一个伤害块」就是白嫖。
                Cd = SkillCostPressureRules.WorkshopDefaultCd,
                CostSpirit = SkillCostPressureRules.WorkshopDefaultCostSpirit,
                DefVersion = SkillDefV3Migrator.CurrentDefVersion,
            };

            var meta = new SkillTemplateMeta
            {
                Category = SkillTemplateCategory.Combo,
                School = "",
                Preview = "从零开始自由配置瞄准、投送与效果块。",
                Budget = 0f,
            };
            meta.Tags.Add("从零");

            return new SkillTemplate
            {
                Id = SkillTemplateRules.Prefix + SkillTemplateRules.FromScratchSlug,
                Definition = def,
                Meta = meta,
                Interaction = new SkillTemplateInteraction(),
                Source = SkillTemplateSource.Archetype,
            };
        }

        // ============================================================================================
        // C1：模块化阶段模板（瞄准/投送/特殊机制），从头设计空白模板之后、原型成品之前。
        // 选用模块模板只「添加」对应阶段卡，不替换当前编辑定义（ApplyModule 只写该阶段字段）。
        // ============================================================================================

        /// <summary>
        /// 三模块模板（瞄准/投送/特殊机制）固定顺序，ID 与 <see cref="SkillForgeModular.ModuleIds"/> 单源一致。
        /// 定义只承载该阶段（其余阶段留默认，仅供 ApplyModule 摘取对应字段；不被「选用模板」整体替换）。
        /// </summary>
        public static List<SkillTemplate> BuildModuleTemplates()
        {
            return new List<SkillTemplate>
            {
                ModuleTemplate(SkillForgeModular.ModuleTargetingId, "瞄准模块",
                    "添加瞄准阶段卡：选定目标形状与范围参数。",
                    def => { def.Targeting = SkillTargeting.EnemyCirclePoint; def.TargetParams["radius"] = "5"; def.TargetParams["range"] = "8"; }),
                ModuleTemplate(SkillForgeModular.ModuleDeliveryId, "投送模块",
                    "添加投送阶段卡：选定弹道/区域/引导等投送形态。",
                    def => { def.Delivery = SkillDelivery.Projectile; def.DeliveryParams["speed"] = "25"; }),
                ModuleTemplate(SkillForgeModular.ModuleHandlerId, SkillForgeFieldLabels.SpecialHandlerConcept() + "模块",
                    // 模块组装化 B5b：默认从「位移跨越」（已硬退役）改为「生成障碍」（留存 6 值之一，仍可下拉改选）。
                    // B6 文案收口：预览名单从枚举单源派生（B5b 前手写的「生命食物」既非真标签也不是合法 wire）。
                    "添加特殊机制阶段卡：" + SkillForgeFieldLabels.SpecialHandlerChoices() + " 等生活/世界类特有行为（默认生成障碍，可在特殊机制卡参数面板改选）。",
                    def => { def.SpecialHandler = SkillSpecialHandler.SpawnObstacle; }),
            };
        }

        private static SkillTemplate ModuleTemplate(string id, string name, string preview, Action<SkillDefV3> configure)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "", // 模块仅承载单阶段，非可保存技能
                WuhunId = "",
                School = "",
                Name = name,
                DisplayDesc = preview,
                DescAuto = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                DefVersion = SkillDefV3Migrator.CurrentDefVersion,
            };
            configure(def);

            var meta = new SkillTemplateMeta
            {
                Category = SkillTemplateCategory.Combo,
                School = "",
                Preview = preview,
                Budget = 0f,
            };
            meta.Tags.Add("模块");

            return new SkillTemplate
            {
                Id = id,
                Definition = def,
                Meta = meta,
                Interaction = new SkillTemplateInteraction(),
                Source = SkillTemplateSource.Archetype,
            };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            if (kv != null)
            {
                for (int i = 0; i < kv.Length; i++)
                {
                    string item = kv[i];
                    int eq = item.IndexOf('=');
                    if (eq <= 0) continue;
                    p.Params[item.Substring(0, eq)] = item.Substring(eq + 1);
                }
            }
            return p;
        }

        // ============================================================================================
        // 来源③：另存为模板（自定义技能一键提升，模板库自己长大）
        // ============================================================================================

        /// <summary>
        /// 另存为模板：自定义 SkillDefV3 → 模板。模板 ID 从 skill_id 派生（去 CUST_ 前缀套 TMPL_），
        /// 与 existingIds 撞名则追加 _2/_3… 保证唯一；元数据未给字段用定义回填，流派镜像 def.School。
        /// </summary>
        public static bool TrySaveAsTemplate(SkillDefV3 def, SkillTemplateMeta meta, SkillTemplateInteraction interaction,
            ISet<string> existingIds, out SkillTemplate template, out string error)
        {
            template = null;
            error = null;
            if (def == null)
            {
                error = "另存为模板的定义对象为空";
                return false;
            }
            if (string.IsNullOrEmpty(def.SkillId))
            {
                error = "定义缺少 skill_id，无法派生模板 ID";
                return false;
            }

            meta = meta ?? new SkillTemplateMeta();
            interaction = interaction ?? new SkillTemplateInteraction();
            if (string.IsNullOrEmpty(meta.School)) meta.School = def.School ?? "";
            if (string.IsNullOrEmpty(meta.Preview)) meta.Preview = def.DisplayDesc ?? "";
            // 预算：积分制（G28 已退役）的剩余积分，**可为负**——负分 = 余额不足 lint 红（2026-12-23 积分硬上限：保存/投稿/导入拦截，施放不拦）。
            // C06：旧实现用 EstimateBudget 占位公式回填，真值 0 的定义会被换成另一种算法的分值→
            // 左栏（目录卡 Budget）与右栏（剩余积分）同屏矛盾。现改用与右栏同一积分公式：
            // 真值 0 回填后仍是 0（幂等，不会被占位值盖掉）；负数 = 真实剩余积分（不再当「未估值」哨兵）。
            if (meta.Budget <= 0f) meta.Budget = SkillForgeBudget.Estimate(def).Total;

            string baseId = SkillTemplateRules.DeriveBaseId(def.SkillId);
            string id = baseId;
            int suffix = 2;
            var existing = existingIds ?? (ISet<string>)new HashSet<string>(StringComparer.Ordinal);
            while (existing.Contains(id))
            {
                id = baseId + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                suffix++;
            }

            template = new SkillTemplate
            {
                Id = id,
                Definition = def,
                Meta = meta,
                Interaction = interaction,
                Source = SkillTemplateSource.SaveAs
            };
            return true;
        }

        // ============================================================================================
        // 元数据推导辅助
        // ============================================================================================

        /// <summary>从 targeting/delivery/special_handler/payload 推导模板类别（确定性启发式，供基线适配与另存为）。</summary>
        /// <summary>
        /// v3 定义版类别推导（换轨路径入口；旧 <see cref="DeriveCategory(SkillTargeting, SkillDelivery, SkillSpecialHandler, IReadOnlyList{SkillPayloadSpec})"/>
        /// 吃的是 V2 payload 列表，v3 的 <c>List&lt;SkillDefPayloadV3&gt;</c> 传不进去——规格 §8 P0-3①）。
        /// <para><b>为什么必须显式 <c>Kind==Passive ⇒ Passive</c></b>：下面各分支只看 targeting/delivery/payload，
        /// 504 条被动**不带 delivery**（缺省 Instant）且 payload 为空 ⇒ 会全部落到末尾 <c>Damage</c>，左栏类别筛选与
        /// 卡片色块集体失真（规格 §8 P0-3②）。</para>
        /// </summary>
        public static SkillTemplateCategory DeriveCategory(SkillDefV3 def)
        {
            if (def == null) return SkillTemplateCategory.Damage;
            if (def.Kind == SkillDefKind.Passive) return SkillTemplateCategory.Passive;
            return DeriveCategoryCore(def.Targeting, def.Delivery, def.SpecialHandler,
                HasPayloadKind(def.Payloads, SkillPayloadKind.ApplyBuff) || HasPayloadKind(def.Payloads, SkillPayloadKind.HealResource),
                HasPayloadKind(def.Payloads, SkillPayloadKind.ApplyDebuff));
        }

        public static SkillTemplateCategory DeriveCategory(SkillTargeting targeting, SkillDelivery delivery,
            SkillSpecialHandler handler, IReadOnlyList<SkillPayloadSpec> payloads)
        {
            return DeriveCategoryCore(targeting, delivery, handler,
                HasPayloadKind(payloads, SkillPayloadKind.ApplyBuff) || HasPayloadKind(payloads, SkillPayloadKind.HealResource),
                HasPayloadKind(payloads, SkillPayloadKind.ApplyDebuff));
        }

        /// <summary>类别判据核心（V2 行入口与 v3 定义入口共用的**唯一**分支序列；两入口只是把 payload 探针求成两个 bool）。</summary>
        private static SkillTemplateCategory DeriveCategoryCore(SkillTargeting targeting, SkillDelivery delivery,
            SkillSpecialHandler handler, bool hasBuffPayload, bool hasDebuffPayload)
        {
            // 模块组装化批 B5b：位移类只看 `dash_move` 投送（`special_traversal` 钩子已硬退役）。
            if (delivery == SkillDelivery.DashMove)
                return SkillTemplateCategory.Displacement;
            if (handler == SkillSpecialHandler.SpawnObstacle || handler == SkillSpecialHandler.ConjureFood)
                return SkillTemplateCategory.Creation;
            if (hasBuffPayload)
                return SkillTemplateCategory.Buff;
            if (hasDebuffPayload)
                return SkillTemplateCategory.Debuff;
            if (delivery == SkillDelivery.PersistentZone)
                return SkillTemplateCategory.Area;
            if (targeting == SkillTargeting.WorldTerrain ||
                targeting == SkillTargeting.EnemyCircleSelf ||
                targeting == SkillTargeting.EnemyCirclePoint)
                return SkillTemplateCategory.Area;
            if (targeting == SkillTargeting.AlliesRadius || targeting == SkillTargeting.Self)
                return SkillTemplateCategory.Buff;
            return SkillTemplateCategory.Damage;
        }

        /// <summary>从 targeting/delivery 推导交互细节默认包（R1：点选/单位型→高亮或投影，点选型默认按住瞄准，单位目标超距拒绝+提示，引导→引导模式）。</summary>
        public static SkillTemplateInteraction DeriveInteraction(SkillTargeting targeting, SkillDelivery delivery)
        {
            var interaction = new SkillTemplateInteraction();
            if (delivery == SkillDelivery.ChannelHold)
            {
                interaction.CastMode = SkillTemplateCastMode.Channel;
            }

            switch (targeting)
            {
                case SkillTargeting.EnemyFrontSingle:
                    interaction.AimFeedback = SkillTemplateAimFeedback.Highlight;
                    interaction.DistanceMode = SkillTemplateDistanceMode.ToTarget;
                    interaction.FailFeedback = SkillTemplateFailFeedback.Hud; // 单位目标超距拒绝 + 提示
                    break;
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyLine:
                    interaction.AimFeedback = SkillTemplateAimFeedback.Projection;
                    interaction.DistanceMode = SkillTemplateDistanceMode.Fixed;
                    break;
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.WorldTerrain:
                    interaction.AimFeedback = SkillTemplateAimFeedback.Projection;
                    interaction.DistanceMode = SkillTemplateDistanceMode.AimPoint;
                    break;
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.AlliesRadius:
                    interaction.AimFeedback = SkillTemplateAimFeedback.Projection;
                    interaction.DistanceMode = SkillTemplateDistanceMode.Fixed;
                    break;
                case SkillTargeting.Self:
                    interaction.AimFeedback = SkillTemplateAimFeedback.None;
                    interaction.DistanceMode = SkillTemplateDistanceMode.Fixed;
                    break;
            }

            // R1：瞄准型（点选/到目标）自动按住瞄准（引导优先，已在上面处理）；其余保持瞬发。
            if (interaction.CastMode == SkillTemplateCastMode.Instant &&
                (interaction.DistanceMode == SkillTemplateDistanceMode.AimPoint ||
                 interaction.DistanceMode == SkillTemplateDistanceMode.ToTarget))
            {
                interaction.CastMode = SkillTemplateCastMode.HoldAim;
            }
            return interaction;
        }

        /// <summary>
        /// 派生预算占位估算（旧口径：伤害倍率×10 + 冷却×0.5 + 魂力消耗 + 各伤害 payload scale×10）。
        /// 现仅服务于基线 505 适配（<see cref="FromActiveRowV2"/>，冻结路径：改公式会动 505 张模板的分值）；
        /// 另存为模板路径已改用 G28 真公式 <see cref="SkillForgeBudget.Estimate"/>（C06：与右栏同源）。
        /// 仅保证确定性且 ≥0，不冒充最终预算公式。
        /// </summary>
        public static float EstimateBudget(SkillDefV3 def)
        {
            if (def == null) return 0f;
            float score = def.DmgScale * 10f + def.Cd * 0.5f + def.CostSpirit;
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Kind != SkillPayloadKind.Damage || p.Params == null) continue;
                    string raw;
                    if (!p.Params.TryGetValue("scale", out raw)) continue;
                    float f;
                    if (SkillParamSyntax.TryParseNumber(raw, out f)) score += f * 10f;
                }
            }
            return score;
        }

        private static bool HasPayloadKind(IReadOnlyList<SkillPayloadSpec> payloads, SkillPayloadKind kind)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                if (payloads[i] != null && payloads[i].Kind == kind) return true;
            }
            return false;
        }

        /// <summary>v3 载荷版同判据（换轨路径用；与 V2 重载同向，不改旧判据）。</summary>
        private static bool HasPayloadKind(IReadOnlyList<SkillDefPayloadV3> payloads, SkillPayloadKind kind)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                if (payloads[i] != null && payloads[i].Kind == kind) return true;
            }
            return false;
        }
    }
}
