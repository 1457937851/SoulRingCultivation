using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgePanelLayerNav：工坊五层面板的**层导航纯逻辑**（片 5b-1）
    //
    // 职责（只做判定，不碰 UI / 不写定义）：
    //   · 层内字段清单：meta 表逐行 → 过 VisibleWhen 求值器（ForgeVisibleWhenEvaluator）+ 无落点键剔除 + 未接线槽剔除（D-1）；
    //   · 投送载体下拉：ForgeTriggerDeliveryMatrix 三维串联（目标 × 触发 × 投送），禁格给中文禁因；
    //   · 载体子层判定：delivery.projectile / zone / chain / effect.dash（自身位移，B4）；
    //   · D1 表外额外键（target_params / delivery_params 里 meta 不认识的键）→ 只读展示清单（写侧永不触碰）；
    //   · empower×projectile（N2）：只开放 launch 词表真正能逆映射的载体参数，其余如实不显示。
    //
    // 铁律：
    //   1) 本文件不写定义（写侧唯一入口 = ForgePanelLayerMap.TryWrite*）；
    //   2) 禁面板第二份条件/过滤/词表（全部经本类）；
    //   3) 零 catch（Gate b 棘轮）。
    // ============================================================================================

    /// <summary>层导航纯逻辑（静态，无状态）。</summary>
    public static class ForgePanelLayerNav
    {
        /// <summary>1 个「无 v3 落点」键：不渲染（Hidden）。真源与 ForgePanelLayerMap 的 Unmapped 绑定一致。
        /// <para>批 B3：`guide_orbit` / `orbit_facing` 已接线到 `delivery_params`（落点 = DeliveryParam）⇒ 从本表移出；
        /// 它们现在由 meta 的 VisibleWhen（载体=投射物 + 引导 / guide_orbit=1）控制显隐。
        /// `boost_total` 是派生行，不在本表（它自己走 Unmapped 不渲染）。</para>
        /// <para>批 C P3c：`spread` 的 meta 行已**整行撤走**（零载体假控件）⇒ 它不再需要在本表「隐身」，
        /// 本表降为 2 项（return_window / trigger_point）。</para>
        /// <para>S5b（2026-12-17）：`trigger_point` 已接线到 `empower.trigger_point`（落点 = EmpowerTriggerPoint）
        /// ⇒ 从本表移出，本表降为 1 项（return_window）。它在 meta 的 VisibleWhen（kind = empower）下显示。</para></summary>
        public static readonly IReadOnlyList<string> NoSlotFields = new[]
        {
            "return_window"
        };

        /// <summary>M6 遗留表：批 B3 后**已清空**（两个投射物两级条件键均已接线）。
        /// <para>保留本字段而不是删掉：计数锁（NavTests）与文档表还引用它，删字段会把「曾经有两个待接线键」
        /// 这件事一起抹掉；空表 = 计数 0，锁面自然跟降。</para></summary>
        public static readonly IReadOnlyList<string> DeferredProjectileFields = new string[0];

        /// <summary>该 (层, 字段) 是否「无落点」不渲染。</summary>
        public static bool IsNoSlotField(string layer, string field)
        {
            if (string.IsNullOrEmpty(field)) return true;
            for (int i = 0; i < NoSlotFields.Count; i++)
            {
                if (string.Equals(NoSlotFields[i], field, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>按 meta 缺省 + 定义当前值构造求值快照（读不到 ⇒ 用 meta 缺省；都没有 ⇒ unset）。</summary>
        public static ForgeVisibleContext BuildContext(SkillDefV3 def)
        {
            var ctx = new ForgeVisibleContext();
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeFieldMeta meta = all[i];
                string value;
                if (def != null && ForgePanelLayerMap.TryRead(def, meta.Layer, meta.Field, out value))
                {
                    ctx.Set(meta.Layer, meta.Field, MetaVisibleValue(meta.Layer, meta.Field, value));
                    continue;
                }
                ctx.Set(meta.Layer, meta.Field, meta.Default);
            }
            return ctx;
        }

        /// <summary>
        /// v3 线值 → 五层可见词表（唯一一份；与 ForgePanelLayerMap.TryWriteDeliveryParam 写侧词表成对）：
        /// trigger_on_enter 0/1 → zone/trap；move_policy 的 lock_move 0/1 → free/locked。
        /// 其它键原样返回。面板显示与 VisibleWhen 求值都必须过这里（否则条件永远不成立）。
        /// </summary>
        public static string MetaVisibleValue(string layer, string field, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            if (string.Equals(field, "trigger_on_enter", StringComparison.Ordinal))
            {
                if (string.Equals(raw, "0", StringComparison.Ordinal)) return "zone";
                if (string.Equals(raw, "1", StringComparison.Ordinal)) return "trap";
                return raw;
            }
            if (string.Equals(field, "move_policy", StringComparison.Ordinal))
            {
                if (string.Equals(raw, "0", StringComparison.Ordinal)) return "free";
                if (string.Equals(raw, "1", StringComparison.Ordinal)) return "locked";
                return raw;
            }
            return raw;
        }

        /// <summary>层是否应显示（主动/被动分流 + effect.* kind 门控；转调求值器单源）。</summary>
        public static bool IsLayerVisible(SkillDefV3 def, string layer)
        {
            return ForgeVisibleWhenEvaluator.IsLayerVisible(layer, BuildContext(def));
        }

        /// <summary>层内可渲染字段（声明序；VisibleWhen 求值通过 + 非无落点键）。</summary>
        public static List<ForgeFieldMeta> FieldsOf(SkillDefV3 def, string layer)
        {
            var ctx = BuildContext(def);
            return FieldsOf(def, layer, ctx);
        }

        /// <summary>层内可渲染字段（复用已建快照，避免逐字段重读）。</summary>
        public static List<ForgeFieldMeta> FieldsOf(SkillDefV3 def, string layer, ForgeVisibleContext context)
        {
            var list = new List<ForgeFieldMeta>();
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                ForgeFieldMeta meta = all[i];
                if (!string.Equals(meta.Layer, layer, StringComparison.Ordinal)) continue;
                if (IsNoSlotField(layer, meta.Field)) continue;
                if (IsEmpowerLaunchCarrier(def) && string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryProjectile, StringComparison.Ordinal)
                    && ForgePanelLayerMap.LaunchKeyOfProjectileField(meta.Field) == null)
                {
                    // N2：附带投射物的真实参数只在 launch 词表（speed/radius/pierce/count），其余键无落点不显示。
                    continue;
                }
                if (meta.VisibleWhen != null
                    && !ForgeVisibleWhenEvaluator.Evaluate(layer, meta.VisibleWhen, context))
                {
                    continue;
                }
                list.Add(meta);
            }
            return list;
        }

        /// <summary>empower 触发 + attack_payload 是 launch_projectile ⇒ 载体参数走 launch 词表（N2）。</summary>
        public static bool IsEmpowerLaunchCarrier(SkillDefV3 def)
        {
            return def != null
                   && string.Equals(ForgePanelLayerMap.ResolveTriggerKind(def), "empower", StringComparison.Ordinal)
                   && def.Empower != null
                   && def.Empower.AttackPayload != null
                   && def.Empower.AttackPayload.Kind == SkillPayloadKind.LaunchProjectile;
        }

        /// <summary>当前投送载体对应的 meta 子层（instant ⇒ null）。</summary>
        /// <para>模块组装化批 B4（R8 接线点 3）：`dash_move` ⇒ **effect.dash 子层**。这是位移参数的渲染容器——
        /// 此前 `ForgePanelLayerMap.HasDashBlock` 全仓零消费、面板对 "dash" 零引用，effect.dash 的 7 行 meta
        /// 与绑定都在却没有任何渲染路径（作者选不出也改不了位移参数）。本支把它接上：面板侧仍是同一套
        /// `BuildMetaDeliveryExtras` → `FieldsOf` → `BuildMetaFieldRow` 管线（读写经 TryRead/TryWrite 单源），
        /// **不新开位移卡**（尘定稿）。`return_window` 在 `NoSlotFields` 里（v3 无落点）⇒ 不渲染。</para>
        /// <remarks>门用 <see cref="ForgePanelLayerMap.HasDashBlock"/>（= 投送槽真的被 dash_move 占着），
        /// 与上面 ResolveDeliveryKind 的结果互校：两者不一致时宁可不渲染，也不给一个写不进的子层。</remarks>
        public static string DeliverySublayerOf(SkillDefV3 def)
        {
            string kind = ForgePanelLayerMap.ResolveDeliveryKind(def);
            switch (kind)
            {
                case "projectile": return ForgeFieldMetaTable.LayerDeliveryProjectile;
                case "persistent_zone": return ForgeFieldMetaTable.LayerDeliveryZone;
                case "chain_jump": return ForgeFieldMetaTable.LayerDeliveryChain;
                case "dash_move":
                    return ForgePanelLayerMap.HasDashBlock(def) ? ForgeFieldMetaTable.LayerEffectDash : null;
                default: return null;
            }
        }

        // ============================================================================================
        // 批 C P5（2026-12-11 下拉统一）：三组主枚举的**可编辑 wire 集合**唯一来源。
        //
        // 为什么集中在这里：百科全书 §4「同一个参数不许有第二个下拉框」的账是——同一个语义此前有
        // 2~3 个入口（基础档旋钮 / 顶层平铺行 / 卡片行），且**选项集互不相同**（targeting 9 vs 7、
        // delivery 11 vs 5）。撤三档 + 撤顶层之后入口只剩卡片，但如果 meta 表自己内联一份 wire 列表，
        // 就会留下「矩阵一份、meta 一份」两份真源——任一侧改动都会让「同一技能在两处显示不同值」复发。
        //
        // 因此：wire 集合一律转调既有单源（ForgeTargetDeliveryMatrix / ForgeTriggerDeliveryMatrix），
        // meta 表的下拉选项集**推导**自本三处，禁再内联字面列表（测试锁逐字相等 + 顺序相等）。
        // 过滤版（按当前 def 的触发/目标摘掉禁格）仍是 <see cref="AllowedDeliveryKinds(SkillDefV3, out List{ForgeTriggerDeliveryBlock})"/>。
        // ============================================================================================

        /// <summary>
        /// 目标类型可编辑 7 值（单源 = <see cref="ForgeTargetDeliveryMatrix.Targets"/>；声明序 = <c>target.kind</c> 枚举序）。
        /// <para>legacy <c>world_terrain</c> / <c>none</c> **不在内**：它们是 v3 存量只读值（R3 预裁），
        /// 面板对这两值走只读 legacy 行（<see cref="IsLegacyTargetingKind"/>），不给下拉。</para>
        /// </summary>
        public static IReadOnlyList<string> AllowedTargetingKinds { get { return ForgeTargetDeliveryMatrix.Targets; } }

        /// <summary>
        /// 投送方式可编辑 5 值（单源 = <see cref="ForgeTriggerDeliveryMatrix.Deliveries"/> → 目标矩阵同一份名单；
        /// 含批 B4 恢复的 <c>dash_move</c>）。声明序 = <c>delivery.common.kind</c> 枚举序。
        /// <para>这是**全量**集合；面板下拉的实际可用项走 <see cref="AllowedDeliveryKinds(SkillDefV3, out List{ForgeTriggerDeliveryBlock})"/>（同一集合的子集 + 禁因）。</para>
        /// </summary>
        public static IReadOnlyList<string> AllowedDeliveryKindSet { get { return ForgeTriggerDeliveryMatrix.Deliveries; } }

        /// <summary>主动触发方式可编辑 4 值（单源 = <see cref="ForgeTriggerDeliveryMatrix.Triggers"/>；声明序 = <c>trigger.kind</c> 枚举序）。</summary>
        public static IReadOnlyList<string> AllowedTriggerKinds { get { return ForgeTriggerDeliveryMatrix.Triggers; } }

        /// <summary>
        /// 目标 wire 是否属 legacy 只读值（不在 7 值内且非空）——例如 <c>world_terrain</c>（7 条独特技 verbatim 通道）
        /// 与 <c>none</c>（空目标）。面板对它们渲染只读行、不给下拉（R3 预裁：写回会毁掉独特技的目标几何）。
        /// </summary>
        public static bool IsLegacyTargetingKind(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return false;
            IReadOnlyList<string> allowed = AllowedTargetingKinds;
            for (int i = 0; i < allowed.Count; i++)
            {
                if (string.Equals(allowed[i], wire, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>legacy 目标 wire 的只读行文案（中文单源 = <see cref="SkillForgeFieldLabels.Targeting"/>）。</summary>
        public static string LegacyTargetLabel(string wire)
        {
            return SkillForgeFieldLabels.Targeting(wire) + "（旧口径保留，只读）";
        }

        /// <summary>
        /// 投送载体下拉可用项（三维串联；未知 wire 旁路不拦）。
        /// 禁格单源 = ForgeTriggerDeliveryMatrix.TryAllowsWithTarget；本类只做「收集」。
        /// </summary>
        public static List<string> AllowedDeliveryKinds(SkillDefV3 def, out List<ForgeTriggerDeliveryBlock> blocked)
        {
            blocked = new List<ForgeTriggerDeliveryBlock>();
            var allowed = new List<string>();
            string trigger = ForgePanelLayerMap.ResolveTriggerKind(def);
            string target = def == null ? "self" : SkillV2Enums.ToWire(def.Targeting);
            IReadOnlyList<string> deliveries = ForgeTriggerDeliveryMatrix.Deliveries;
            for (int i = 0; i < deliveries.Count; i++)
            {
                string wire = deliveries[i];
                bool ok;
                string reason;
                if (!ForgeTriggerDeliveryMatrix.TryAllowsWithTarget(target, trigger, wire, out ok, out reason))
                {
                    allowed.Add(wire); // 旁路：world_terrain / none / legacy 不拦
                    continue;
                }
                if (ok)
                {
                    allowed.Add(wire);
                    continue;
                }
                blocked.Add(new ForgeTriggerDeliveryBlock(trigger, wire, reason));
            }

            if (string.Equals(trigger, "empower", StringComparison.Ordinal))
            {
                // ⑥（工坊组合摸底修复批，尘拍板 UI 禁选）：empower × instant 必红 empower_no_payload ——
                // 面板没有写 empower.attack_payload 的入口，无载体时附带载荷恒缺、永远保存不了；
                // 唯一能存活的路径是 empower × projectile（TryComposeEmpowerLaunch 逆合成写 attack_payload）。
                allowed.RemoveAll(w => string.Equals(w, "instant", StringComparison.Ordinal));
                blocked.Add(new ForgeTriggerDeliveryBlock(trigger, "instant",
                    "攻击时附带必须选「投射物」载体（无载体时附带载荷无处附，保存必被拦）"));

                // 簇 C/M3：empower 的 projectile 载体需要恰一个伤害块才能逆合成（写侧同判据）：
                // 不满足时把「投射物」从可选项里摘掉并给禁因（避免点了写不进去的哑按钮）。
                if (!IsEmpowerLaunchCarrier(def)
                    && (def == null || def.Payloads == null || def.Payloads.Count != 1
                        || def.Payloads[0].Kind != SkillPayloadKind.Damage))
                {
                    allowed.RemoveAll(w => string.Equals(w, "projectile", StringComparison.Ordinal));
                    blocked.Add(new ForgeTriggerDeliveryBlock(trigger, "projectile",
                        "攻击时附带 + 投射物：需要先加「恰一个伤害效果块」（附带只承载一次命中载荷）"));
                }
            }
            return allowed;
        }

        /// <summary>
        /// `effect.apply_buff.stat2` 的当前可选 wire 列表（声明序）：摘掉与当前块主属性 `stat` 同槽位的值
        /// （判据单源 <see cref="SkillBuffVocabulary.AreSameStat"/>；计划编译硬拒「stat 与 stat2 是同一个属性」，
        /// 与写口 <see cref="ForgePanelLayerMap.TryWritePayloadParam"/> 拒写、lint 兜底同一判据）。
        /// 修复 ①（补）：stat2 无 value2 的编译红修掉后才显形出来的同属性编译红。
        /// </summary>
        public static List<string> AllowedApplyBuffStat2Wires(SkillDefV3 def, int payloadIndex)
        {
            var list = new List<string>();
            ForgeFieldMeta meta = null;
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectApplyBuff);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Field, "stat2", StringComparison.Ordinal)) { meta = all[i]; break; }
            }
            if (meta == null) return list;

            string currentStat = "";
            int index = ForgePanelLayerMap.ResolvePayloadIndex(def, payloadIndex, "apply_buff");
            if (index >= 0 && def.Payloads[index] != null && def.Payloads[index].Params != null)
                def.Payloads[index].Params.TryGetValue("stat", out currentStat);
            for (int i = 0; i < meta.EnumValues.Length; i++)
            {
                string wire = meta.EnumValues[i].Wire;
                if (SkillBuffVocabulary.AreSameStat(wire, currentStat)) continue;
                list.Add(wire);
            }
            return list;
        }

        /// <summary>
        /// `effect.common.timing` 的当前可选 wire 列表（声明序）：`per_tick` 只对 damage / heal_resource
        /// 效果块开放（判据单源 <see cref="SkillZoneTimingRules.IsPerTickKindAllowed"/>；与写口
        /// <see cref="ForgePanelLayerMap.TryWritePayloadTiming"/> / lint <see cref="SkillDefV3Lint.RPayloadTimingInvalid"/> 同源）。
        /// 修复工坊组合摸底 ⑤：此前下拉对任何块都给 3 值，选 per_tick 必红。
        /// 块下标缺省/越界时按首块解析（与写口 <see cref="ForgePanelLayerMap.ResolvePayloadIndex"/> 同口径）；
        /// 无块时按 meta 缺省 kind=damage 处理（不隐藏任何值）。
        /// </summary>
        public static List<string> AllowedTimingWires(SkillDefV3 def, int payloadIndex)
        {
            var list = new List<string>();
            ForgeFieldMeta meta = null;
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectCommon);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Field, "timing", StringComparison.Ordinal)) { meta = all[i]; break; }
            }
            if (meta == null) return list;

            int index = ForgePanelLayerMap.ResolvePayloadIndex(def, payloadIndex, null);
            SkillPayloadKind kind = index >= 0 && def.Payloads[index] != null
                ? def.Payloads[index].Kind
                : SkillPayloadKind.Damage;
            bool allowPerTick = SkillZoneTimingRules.IsPerTickKindAllowed(kind);
            for (int i = 0; i < meta.EnumValues.Length; i++)
            {
                string wire = meta.EnumValues[i].Wire;
                if (!allowPerTick && string.Equals(wire, SkillZoneTimingRules.PerTick, StringComparison.Ordinal)) continue;
                list.Add(wire);
            }
            return list;
        }

        /// <summary>
        /// D1：该层里 meta 不认识的**存量额外键**只读清单（"k=v" 文本，按字典序）。
        /// 这些键写侧永不触碰；面板只展示「保留中」，禁删禁改。
        /// </summary>
        public static string ExtraKeysSummary(SkillDefV3 def, string layer)
        {
            if (def == null || string.IsNullOrEmpty(layer)) return null;
            Dictionary<string, string> dict = null;
            string slotLayer = layer;
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal))
            {
                dict = def.TargetParams;
            }
            else if (layer.StartsWith("delivery.", StringComparison.Ordinal))
            {
                dict = def.DeliveryParams;
                slotLayer = layer;
            }
            if (dict == null || dict.Count == 0) return null;

            var keys = new List<string>();
            bool deliveryLayer = slotLayer.StartsWith("delivery.", StringComparison.Ordinal);
            foreach (KeyValuePair<string, string> kv in dict)
            {
                // delivery.* 共用一个 delivery_params 字典：任一子层拥有该键即不算「额外」
                //（否则投送层会把速度/持续时间等正经参数误报成额外键）。
                if (deliveryLayer ? AnyDeliveryLayerOwnsKey(kv.Key) : SlotOwnsKey(slotLayer, kv.Key)) continue;
                // 批 C P1：已撤编辑面的死键不再算「额外参数」——否则摘要说「可改」而实际无处可改
                if (SkillForgeFieldLayering.IsRetiredEditParamKey(kv.Key)) continue;
                keys.Add(kv.Key);
            }
            if (keys.Count == 0) return null;
            keys.Sort(StringComparer.Ordinal);

            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(keys[i]).Append('=').Append(dict[keys[i]] ?? "");
            }
            return sb.ToString();
        }

        /// <summary>delivery_params 的键是否被任一 delivery.* 层绑定拥有。</summary>
        private static bool AnyDeliveryLayerOwnsKey(string key)
        {
            IReadOnlyList<ForgeLayerBinding> bindings = ForgePanelLayerMap.Bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                ForgeLayerBinding b = bindings[i];
                if (!b.Layer.StartsWith("delivery.", StringComparison.Ordinal)) continue;
                if (b.Slot != ForgeV3Slot.DeliveryParam && b.Slot != ForgeV3Slot.ZoneRadiusPriority) continue;
                if (string.Equals(b.Key, key, StringComparison.Ordinal)) return true;
            }
            return string.Equals(key, "radius", StringComparison.Ordinal); // zone 别名（两键均可写）
        }

        /// <summary>该层的 meta 绑定是否拥有这个参数字典键（own ⇒ 不是「额外键」）。</summary>
        private static bool SlotOwnsKey(string layer, string key)
        {
            IReadOnlyList<ForgeLayerBinding> bindings = ForgePanelLayerMap.Bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                ForgeLayerBinding b = bindings[i];
                if (!string.Equals(b.Layer, layer, StringComparison.Ordinal)) continue;
                if (b.Slot != ForgeV3Slot.TargetParam && b.Slot != ForgeV3Slot.DeliveryParam
                    && b.Slot != ForgeV3Slot.ZoneRadiusPriority)
                {
                    continue;
                }
                if (string.Equals(b.Key, key, StringComparison.Ordinal)) return true;
            }
            // zone 子层的 radius 由 ZoneRadiusPriority 独占（跨 delivery.zone 名字登记）；
            // target 子层的 radius 恒读写 target_params.radius（同键别名，不算额外键）。
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryZone, StringComparison.Ordinal)
                && string.Equals(key, "radius", StringComparison.Ordinal))
            {
                return true;
            }
            return false;
        }

        /// <summary>投送层机制说明（§2.7 五条；纯文本，不新增控件）。</summary>
        public static string DeliveryMechanismHint()
        {
            return "投送机制：①无载体＝按下就地结算；②投射物＝飞出弹道，命中才结算；"
                   + "③持续区域＝地面留域，按每跳结算；④连锁跳转＝命中后跳向邻近目标（每跳递减）；"
                   + "⑤自身位移＝朝目标方向挪一段（移动方式二选一：瞬时闪到位 / 按速度飞过去）。";
        }

        /// <summary>触发层说明（受击两行条件显示的单源文案）。</summary>
        public static string TriggerMechanismHint()
        {
            return "触发方式决定「什么时候释放」：受击时只开无载体 / 投射物 / 持续区域（连锁不行）；"
                   + "被动技能不显示窗口次数，只有主动受击才需要窗口时长与次数。"
                   + "「攻击时附带」的触发点：命中时＝砍中目标才触发；挥砍时＝每刀挥完就触发（空砍也扣次也发，只能配发射投射物，窗口不能既不限时也不限次）。";
        }

        /// <summary>目标层提示（allies_radius S1 自动 center=target 的诚实说明）。</summary>
        public static string TargetMechanismHint()
        {
            return "圆形·指定目标：选它保存时会自动把圆心设为「当前目标」（无目标则用准星点），做的是以目标为中心的友军光环。";
        }

        /// <summary>
        /// 「＋效果块」拦截闸（M3/H5）：返回 null = 可加；否则返回中文原因（面板置灰 + 提示用）。
        /// 上限常量单源 = <see cref="ForgeFieldMetaTable.MaxEffectBlocks"/>（禁第三份字面量）；
        /// empower 单槽 = 结构规则 ③（empower.attack_payload 只承载一块）。
        /// </summary>
        public const string PassiveNoEffectBlockReason = "被动技能没有效果块";

        public static string EffectBlockAddBlockReason(SkillDefV3 def)
        {
            if (def == null) return "没有可编辑的技能";
            // UX 批 D-36（2026-12-15）：被动技能没有效果块（与面板 PassiveHint 同一句单源，禁第二份字面）。
            if (def.Kind == SkillDefKind.Passive) return PassiveNoEffectBlockReason;
            if (string.Equals(ForgePanelLayerMap.ResolveTriggerKind(def), "empower", StringComparison.Ordinal))
            {
                return "「攻击时附带」只承载一个效果块（empower.attack_payload 单槽）";
            }
            int count = def.Payloads == null ? 0 : def.Payloads.Count;
            if (count >= ForgeFieldMetaTable.MaxEffectBlocks)
            {
                return "效果块上限 " + ForgeFieldMetaTable.MaxEffectBlocks.ToString(CultureInfo.InvariantCulture) + " 块（删一块才可再加）";
            }
            return null;
        }

        /// <summary>
        /// 特殊机制块（非开放 kind）：反向投影表单源判定（无投影 = 只读块）。返回 null = 开放块。
        /// </summary>
        public static string SpecialPayloadBlockKind(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return null;
            SkillDefPayloadV3 p = def.Payloads[index];
            if (p == null) return null;
            string wire = SkillV2Enums.ToWire(p.Kind);
            return ForgePanelLayerMap.IsOpenPayloadKind(wire) ? null : wire;
        }

        /// <summary>效果块标题（「效果块 #N · 伤害」）：kind 中文名取 meta 枚举（开放种）或旧表（非开放种仅只读行用）。</summary>
        public static string EffectBlockTitle(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return "";
            string wire = SkillV2Enums.ToWire(def.Payloads[index].Kind);
            string label = LabelOf(ForgeFieldMetaTable.LayerEffectCommon, "kind", wire);
            if (string.Equals(label, wire, StringComparison.Ordinal)) label = wire;
            return "效果块 #" + (index + 1).ToString(CultureInfo.InvariantCulture) + " · " + label;
        }

        /// <summary>
        /// 效果块轻量摘要（H8）：只给 damage / dot 一行，**不含 9 环全表**（防 8 块爆视口）；
        /// 其它块 / 无倍率可读 ⇒ null。算术只做乘法，不改口径（真值回落运行期）。
        /// </summary>
        public static string EffectBlockSummary(SkillDefV3 def, int index)
        {
            if (def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return null;
            string wire = SkillV2Enums.ToWire(def.Payloads[index].Kind);
            string layer = ForgePanelLayerMap.LayerOfPayloadKind(wire);
            string scaleText;
            if (string.Equals(wire, "damage", StringComparison.Ordinal))
            {
                if (!ForgePanelLayerMap.TryRead(def, layer, "scale", index, out scaleText)) return null;
                double blockScale;
                if (!ForgePanelLayerMap.TryParseNumber(scaleText, out blockScale) || blockScale <= 0) return null;
                string dmgText;
                double dmgScale;
                if (!ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerCommon, ForgePanelLayerMap.FieldDmgScale, out dmgText)
                    || !ForgePanelLayerMap.TryParseNumber(dmgText, out dmgScale) || dmgScale <= 0)
                {
                    return "本块倍率 ×" + FormatNumber((float)blockScale) + "（技能伤害系数未填，实际伤害不可估算）";
                }
                return "本块倍率 ×" + FormatNumber((float)blockScale) + " × 技能伤害系数 " + FormatNumber((float)dmgScale)
                       + " ⇒ 满档约 " + FormatNumber((float)(blockScale * dmgScale)) + "（实际按魂环年份缩放，9 环全表在顶部年份预览）";
            }
            if (string.Equals(wire, "dot", StringComparison.Ordinal))
            {
                if (!ForgePanelLayerMap.TryRead(def, layer, "scale", index, out scaleText)) return null;
                double blockScale;
                if (!ForgePanelLayerMap.TryParseNumber(scaleText, out blockScale) || blockScale <= 0) return null;
                string durationText;
                double duration = 0;
                if (ForgePanelLayerMap.TryRead(def, layer, "duration", index, out durationText))
                {
                    ForgePanelLayerMap.TryParseNumber(durationText, out duration);
                }
                string text = "每秒本块倍率 ×" + FormatNumber((float)blockScale);
                if (duration > 0) text += "，持续 " + FormatNumber((float)duration) + " 秒（总倍率 ×" + FormatNumber((float)(blockScale * duration)) + "）";
                return text + "；技能伤害系数乘算同伤害块";
            }
            return null;
        }

        /// <summary>composition 复合控件段上限（规格 §12.3：开关 + 4 段）。</summary>
        public const int CompositionMaxSegments = 4;

        /// <summary>把 composition 原串拆成段（'+' 分隔；保留空槽位，面板 4 段布局用）。</summary>
        public static List<string> CompositionSegments(string raw)
        {
            var list = new List<string>(CompositionMaxSegments);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] parts = raw.Split('+');
                for (int i = 0; i < parts.Length; i++) list.Add(parts[i].Trim());
            }
            while (list.Count < CompositionMaxSegments) list.Add("");
            return list;
        }

        /// <summary>4 段 → composition 原串（空段丢弃；全空 ⇒ "" = 关闭拆散）。</summary>
        public static string ComposeComposition(IReadOnlyList<string> segments)
        {
            if (segments == null) return "";
            var parts = new List<string>();
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i] == null) continue;
                string s = segments[i].Trim();
                if (s.Length == 0) continue;
                parts.Add(s);
            }
            return string.Join("+", parts);
        }

        /// <summary>composition 各段比例之和（按 <c>类型@比例</c> 读；非法段按 0 计入）。</summary>
        public static double CompositionRatioSum(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 0;
            var segments = CompositionSegments(raw);
            double sum = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                string s = segments[i];
                if (string.IsNullOrEmpty(s)) continue;
                int at = s.LastIndexOf('@');
                if (at < 0 || at + 1 >= s.Length) continue;
                double ratio;
                if (ForgePanelLayerMap.TryParseNumber(s.Substring(at + 1).Trim(), out ratio)) sum += ratio;
            }
            return sum;
        }

        /// <summary>
        /// composition 合计提示（红字判据单源）：空 ⇒ ""（不渲染）；≠ 1.00 ⇒ "合计 X%（须为 100%）"。
        /// </summary>
        public static string CompositionSumText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            double sum = CompositionRatioSum(raw);
            int pct = (int)Math.Round(sum * 100, MidpointRounding.AwayFromZero);
            if (Math.Abs(sum - 1.0) <= 0.001) return "合计 100%";
            return "合计 " + pct.ToString(CultureInfo.InvariantCulture) + "%（须为 100%）";
        }

        /// <summary>composition 合计容差（与 CompositionSumText 同判据）。</summary>
        public const double CompositionSumTolerance = 0.001;

        /// <summary>把 composition 单段（<c>type@ratio</c>）拆成类型与比例原文；无 '@' 等畸形返回 false。</summary>
        public static bool TrySplitCompositionSegment(string segment, out string type, out string ratioText)
        {
            type = "";
            ratioText = "";
            if (string.IsNullOrEmpty(segment)) return false;
            string s = segment.Trim();
            int at = s.IndexOf('@');
            if (at <= 0 || at + 1 >= s.Length) return false;
            type = s.Substring(0, at).Trim();
            ratioText = s.Substring(at + 1).Trim();
            return type.Length > 0 && ratioText.Length > 0;
        }

        /// <summary>比例小数串（0~1）→ 百分比显示串（去尾零，最多 4 位小数）；非法返回 ""。</summary>
        public static string CompositionPercentText(string ratioText)
        {
            double ratio;
            if (!ForgePanelLayerMap.TryParseNumber(ratioText, out ratio)) return "";
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) return "";
            double pct = Math.Round(ratio * 100.0, 4, MidpointRounding.AwayFromZero);
            return pct.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 百分比串（0~100）→ 比例小数串（最多 6 位小数、去尾零，如 50→"0.5"、33.3→"0.333"）。
        /// 越界 / 非数字 / ≤0 ⇒ false + 中文 error（面板回弹+红字，不写盘）。存储文法不变：仍是 0~1 小数。
        /// </summary>
        public static bool TryCompositionRatioFromPercent(string percentText, out string ratioText, out string error)
        {
            ratioText = null;
            error = null;
            string t = percentText == null ? "" : percentText.Trim();
            if (t.Length == 0) { error = "请填写比例（0~100）"; return false; }
            double pct;
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out pct)
                || double.IsNaN(pct) || double.IsInfinity(pct))
            {
                error = "比例必须为数字（0~100）";
                return false;
            }
            if (pct < 0d || pct > 100d) { error = "比例必须在 0~100 之间"; return false; }
            if (pct <= 0d) { error = "比例必须大于 0"; return false; }
            double ratio = Math.Round(pct / 100.0, 6, MidpointRounding.AwayFromZero);
            if (ratio <= 0d) { error = "比例必须大于 0"; return false; }
            ratioText = ratio.ToString("0.######", CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>
        /// 类型下拉 + 百分比输入 → 单段存储串（<c>type@ratio</c>）。
        /// 两空 = 空槽（segment=""，true；保持空段丢弃口径）；有类型无比例 / 有比例无类型 / 非法 ⇒ false + 中文 error。
        /// </summary>
        public static bool TryBuildCompositionSegment(string typeWire, string percentText, out string segment, out string error)
        {
            segment = null;
            error = null;
            string type = typeWire == null ? "" : typeWire.Trim().ToLowerInvariant();
            string pct = percentText == null ? "" : percentText.Trim();
            if (type.Length == 0 && pct.Length == 0) { segment = ""; return true; }
            if (type.Length == 0) { error = "请选择伤害类型"; return false; }
            if (!SkillDamageComposition.IsKnownType(type)) { error = "未知伤害类型"; return false; }
            string ratio;
            if (!TryCompositionRatioFromPercent(pct, out ratio, out error)) return false;
            segment = type + "@" + ratio;
            return true;
        }

        /// <summary>composition 合计是否正好 100%（±0.001，与 CompositionSumText 同判据）；空串不算 ok。</summary>
        public static bool CompositionSumOk(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            return Math.Abs(CompositionRatioSum(raw) - 1.0) <= CompositionSumTolerance;
        }

        // ============================================================================================
        // 增删段（2026-12-18 尘需求）："开关 + 已用段数 + 可增删"（上限仍 CompositionMaxSegments=4，下限 1 行）
        //   面板不再固定画 4 行空槽；显示行数 = clamp(max(已用非空段数, 玩家点出来的期望行数, 1), 1, 4)。
        //   空行不在 raw 里 ⇒ 期望行数由面板级会话记忆（ForgeCompositionRowMemory）持有。
        // ============================================================================================

        /// <summary>composition 面板分段行最少显示行数（增删段下界：只剩 1 行时「删一段」置灰）。</summary>
        public const int CompositionMinSegments = 1;

        /// <summary>composition 原串里已有非空段数（0~CompositionMaxSegments；面板「已用段数」真源）。</summary>
        public static int CompositionUsedSegmentCount(string raw)
        {
            var segments = CompositionSegments(raw);
            int n = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                if (!string.IsNullOrEmpty(segments[i])) n++;
            }
            return n;
        }

        /// <summary>
        /// 面板 composition 应显示的行数 = clamp(max(已用非空段数, 期望行数, 1), 1, CompositionMaxSegments)。
        /// <paramref name="requestedRows"/> ≤ 0 表示「没记忆」= 按已用段数（至少 1 行）。
        /// </summary>
        public static int CompositionDisplayRowCount(string raw, int requestedRows)
        {
            int used = CompositionUsedSegmentCount(raw);
            int n = Math.Max(used, requestedRows);
            if (n < CompositionMinSegments) n = CompositionMinSegments;
            if (n > CompositionMaxSegments) n = CompositionMaxSegments;
            return n;
        }

        /// <summary>「＋ 加一段」可用（未到上限 4）。</summary>
        public static bool CanAddCompositionSegment(int displayRows)
        {
            return displayRows < CompositionMaxSegments;
        }

        /// <summary>「－ 删一段」可用（不止 1 行）。</summary>
        public static bool CanRemoveCompositionSegment(int displayRows)
        {
            return displayRows > CompositionMinSegments;
        }

        /// <summary>
        /// 点「＋ 加一段」：只多显示一行空段（不动 raw）；到上限 ⇒ false（按钮置灰兜底）。
        /// </summary>
        public static bool TryAddCompositionSegment(int displayRows, out int newDisplayRows)
        {
            newDisplayRows = displayRows;
            if (!CanAddCompositionSegment(displayRows)) return false;
            newDisplayRows = displayRows + 1;
            return true;
        }

        /// <summary>
        /// 点「－ 删一段」：删掉最后显示的一行。
        /// 末行有内容 ⇒ 经 <see cref="ComposeComposition"/> 从 raw 去掉该段（newRaw 变短）；末行只是空行 ⇒ raw 不动。
        /// 只剩 1 行 ⇒ false（按钮置灰兜底）。newDisplayRows = 删后应显示的行数（1~4，已按新 raw 重算）。
        /// </summary>
        public static bool TryRemoveLastCompositionSegment(string raw, int displayRows, out string newRaw, out int newDisplayRows)
        {
            newRaw = raw ?? "";
            newDisplayRows = CompositionMinSegments;
            if (!CanRemoveCompositionSegment(displayRows)) return false;
            int last = Math.Min(displayRows, CompositionMaxSegments) - 1; // 0 基槽位
            var segments = CompositionSegments(raw);
            segments[last] = "";
            newRaw = ComposeComposition(segments);
            int target = Math.Max(CompositionMinSegments, Math.Min(CompositionMaxSegments, displayRows - 1));
            newDisplayRows = CompositionDisplayRowCount(newRaw, target);
            return true;
        }

        /// <summary>
        /// 伤害拆散保存闸（F11 尘批准：合计≠100% 红+拦保存）：扫描全部 damage/dot 块的非空 composition，
        /// 返回第一条拦因人话；全部合规 ⇒ null。
        /// </summary>
        public static string CompositionSaveBlockReason(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null) return null;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null) continue;
                if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.Dot) continue;
                string raw;
                if (!p.Params.TryGetValue("composition", out raw) || string.IsNullOrEmpty(raw)) continue;
                if (CompositionSumOk(raw)) continue;
                return "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 个效果块的伤害拆散合计不是 100%（须正好 100%）";
            }
            return null;
        }

        /// <summary>meta 枚举 wire → 中文名（下拉与卡片标题同源；查不到回退 wire 本体）。</summary>
        public static string LabelOf(string layer, string field, string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (!string.Equals(all[i].Layer, layer, StringComparison.Ordinal)) continue;
                if (!string.Equals(all[i].Field, field, StringComparison.Ordinal)) continue;
                ForgeEnumOption[] options = all[i].EnumValues;
                for (int o = 0; o < options.Length; o++)
                {
                    if (string.Equals(options[o].Wire, wire, StringComparison.Ordinal)) return options[o].Label;
                }
                return wire;
            }
            return wire;
        }

        /// <summary>meta 字段的中文名（渲染行标题与卡片摘要同源）。</summary>
        public static string FieldLabel(string layer, string field)
        {
            IReadOnlyList<ForgeFieldMeta> all = ForgeFieldMetaTable.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Layer, layer, StringComparison.Ordinal)
                    && string.Equals(all[i].Field, field, StringComparison.Ordinal))
                {
                    return all[i].Label;
                }
            }
            return field ?? "";
        }

        /// <summary>属性 wire → 中文名（词表单源；查不到回退 wire）。</summary>
        public static string StatLabel(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            IReadOnlyList<ForgeStatEntry> all = ForgeStatVocabulary.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Wire, wire, StringComparison.Ordinal)) return all[i].Label;
            }
            return wire;
        }

        /// <summary>数量格式化（与 LayerMap 同口径；面板显示用）。</summary>
        public static string FormatNumber(float value)
        {
            return Math.Round(value, 6).ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
