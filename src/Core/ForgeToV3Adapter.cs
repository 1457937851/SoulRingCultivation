using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>
    /// 片 4a-2（A1/A2）内置库边界适配器：**五层模型（v4）→ v3 定义**，供现役读侧（SkillDefV3Json）继续服务运行时。
    ///
    /// 设计口径（规格 §0「适配器 = JSON 重组复用 v3 解析器」/ §2 映射矩阵 / §8 B14 / §9 B15）：
    /// <list type="bullet">
    /// <item><b>不逐字段映射</b>：把 v4 节点重组成一份**合法 v3 JSON** 文本，再交给
    ///   <see cref="SkillDefV3Json.TryDeserialize"/> —— 72 字段/曲线/条件/nested 全复用既有解析器，
    ///   <c>SkillDefV3Migrator.ShallowCopy</c> 的 9 字段债天然绕开（禁止在片 4 顺手补）。</item>
    /// <item><b>只插内置库边界</b>：调用点唯一 = <see cref="SkillBaselineFile.TryParse"/>；
    ///   <c>SkillForgeLibraryCodec</c> 读侧不动（服务用户库/注册表同步的 v3 形状）——内置/用户双轨。</item>
    /// <item><b>逆迁移</b>：3b 迁移器把 v3 拆成五层（丢的键都有缺省语义），本适配器把五层拼回去：
    ///   根层 verbatim + targeting/delivery wire+params + payloads 块原样 + trigger 层重建
    ///   empower/channel/reactive + dash/execute/launch 三类合成块逆合成。</item>
    /// <item><b>数值归一</b>：v4 的 params 混有裸数字（dash 的 distance/speed）与字符串；
    ///   v3 参数字典全是字符串 ⇒ 本适配器输出**全字符串化**（数字走 <see cref="ForgeJsonValue.FormatNumber"/>，
    ///   布尔 → "1"/"0" —— <c>IsFlagOn</c> 只认字面 "1"，出 "true" 会静默读假）。</item>
    /// <item><b>已知意图变更</b>（黄金等价 oracle 白名单里逐条登记，引迁移报告类目集）：
    ///   toggle 不重建（B15，52 行只保留 zone 层）、damage.execute 合成 FinisherWindow（cost=15 过渡，B14）、
    ///   execute=1 的 damage 块出料 scale 钉 "1" 中性并剥 execute/hp_threshold（A1 乙案 / B3）、
    ///   41 行 instant→zone、drain 折算 pct（B8 消费在 4c-1）、dot interval/refresh 删除、
    ///   （区域跟随恢复批 zone-follow：v4 zone.follow_caster="1" 经 BuildZoneParams 通用循环原样落回
    ///    v3 delivery_params.follow_caster="1"，缺键不落 —— 适配器零改动）
    ///   毒刃 dot 折算、W15_A02a 击退修正、allies_radius 语义重定义（target 层）。</item>
    /// </list>
    /// </summary>
    public static class ForgeToV3Adapter
    {
        /// <summary>受理的五层模型库版本（= <see cref="ForgeSkillMigrator.StagedLibraryVersion"/>）。</summary>
        public const int SourceLibraryVersion = ForgeSkillMigrator.StagedLibraryVersion;

        /// <summary>execute 块合成 FinisherWindow 的过渡设计期代价（B14：基线三条原值 cost=15，保预算零漂移至积分批）。</summary>
        public const float ExecuteTransitionCost = 15f;

        /// <summary>五层模型库（v4）→ v3 定义表。失败时 <paramref name="defs"/> 为空表。</summary>
        public static bool TryAdaptLibrary(string json, out List<SkillDefV3> defs, out string error)
        {
            defs = new List<SkillDefV3>();
            error = null;

            List<ForgeJsonValue> nodes;
            int version;
            if (!ForgeSkillJson.TryParseLibrary(json, out nodes, out version, out error)) return false;
            if (version < SourceLibraryVersion)
            {
                error = "库版本 " + version.ToString(CultureInfo.InvariantCulture)
                        + " 不是五层模型库（要求 ≥ " + SourceLibraryVersion.ToString(CultureInfo.InvariantCulture) + "）";
                return false;
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                SkillDefV3 def;
                string oneError;
                if (!TryAdaptDefinition(nodes[i], out def, out oneError))
                {
                    error = "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 条定义适配失败：" + oneError;
                    return false;
                }
                defs.Add(def);
            }
            return true;
        }

        /// <summary>单条：五层模型节点 → v3 定义（JSON 重组 → 既有 v3 解析器）。</summary>
        public static bool TryAdaptDefinition(ForgeJsonValue node, out SkillDefV3 def, out string error)
        {
            def = null;
            error = null;
            ForgeJsonValue v3Node;
            if (!TryBuildV3Node(node, out v3Node, out error)) return false;
            return SkillDefV3Json.TryDeserialize(v3Node.ToJson(), out def, out error);
        }

        // ============================================================================================
        // 重组主体
        // ============================================================================================

        private static bool TryBuildV3Node(ForgeJsonValue node, out ForgeJsonValue v3, out string error)
        {
            v3 = null;
            error = null;
            if (node == null || node.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义节点不是对象";
                return false;
            }

            // 被动：键值一律 verbatim（504 条 v3 直读零适配；mode/trigger 是字符串，与 v3 同形）
            if (string.Equals(node.StringOr("type", "active"), "passive", StringComparison.Ordinal))
            {
                v3 = node.Clone();
                return true;
            }

            string skillId = node.StringOr("skill_id", "?");
            ForgeJsonValue triggerNode = node.Member("trigger");
            ForgeJsonValue deliveryNode = node.Member("delivery");
            if (triggerNode == null || triggerNode.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 缺少 trigger 对象（五层模型）";
                return false;
            }
            if (deliveryNode == null || deliveryNode.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 缺少 delivery 对象（五层模型）";
                return false;
            }
            string triggerKind = triggerNode.StringOr("kind", "");
            string deliveryKind = deliveryNode.StringOr("kind", "");

            var outp = ForgeJsonValue.NewObject();

            // ---- 根层 verbatim（剔除层拥有键；层负责的键在下面重建）----
            for (int i = 0; i < node.Members.Count; i++)
            {
                string key = node.Members[i].Key;
                if (ForgeModelVocabulary.IsActiveLayerKey(key)) continue; // targeting/target_params/trigger/delivery/payloads
                outp.Set(key, node.Members[i].Value.Clone());
            }

            // ---- 效果块：先取出来处理（dash 要逆合成投送；damage.execute 要合成窗口并中性化出料）----
            List<ForgeJsonValue> effects = ReadEffects(node.Member("payloads"));
            ForgeJsonValue dashBlock = TakeFirst(effects, "dash");
            // 片 4a-1R（尘裁决二 / A1 乙案 / B9）：处决不设独立块 —— 实现在 damage 块属性 execute=1 上。
            // 合成窗口是**技能级**生效（B6），所以扫描范围 = 全部效果块（含 empower 攻击载荷，B9），
            // 且至多一个 execute=1（>1 直接拒，防「多块各吃一次处决」）。
            bool executeWindow;
            double executeHpThreshold;
            double executeMultiplier;
            if (!ScanExecuteDamage(effects, skillId, out executeWindow, out executeHpThreshold, out executeMultiplier, out error))
                return false;

            // ---- 目标层 ----
            string targetWire = node.StringOr("targeting", null);
            if (string.IsNullOrEmpty(targetWire))
            {
                error = "定义 `" + skillId + "` 缺少 targeting";
                return false;
            }
            outp.SetString("targeting", targetWire);
            outp.Set("target_params", ParamDict(ForgeFieldBag.FromJsonObject(node.Member("target_params")), skillId, "target_params", out error));
            if (error != null) return false;

            // ---- 投送层 + 触发层重建 ----
            ForgeJsonValue deliveryParams = ForgeJsonValue.NewObject();
            string deliveryWire;
            switch (triggerKind)
            {
                case "empower":
                    {
                        if (deliveryKind == "projectile")
                        {
                            // 4 条 launch：逆合成 launch_projectile（delivery.projectile → empower.attack_payload）
                            if (!ReverseLaunch(node, deliveryNode, effects, skillId, out ForgeJsonValue attackPayload, out error)) return false;
                            deliveryWire = "empower";
                            if (!BuildEmpower(node, triggerNode, attackPayload, skillId, outp, out error)) return false;
                        }
                        else
                        {
                            if (effects.Count > 1)
                            {
                                error = "定义 `" + skillId + "` 的 empower 行有 " + effects.Count.ToString(CultureInfo.InvariantCulture)
                                        + " 个效果块（v3 的 empower.attack_payload 只能承载单块，禁丢块）";
                                return false;
                            }
                            ForgeJsonValue attackPayload = effects.Count == 1 ? effects[0] : null;
                            effects.Clear();
                            deliveryWire = "empower";
                            if (!BuildEmpower(node, triggerNode, attackPayload, skillId, outp, out error)) return false;
                        }
                        break;
                    }
                case "channel_hold":
                    {
                        // 模块组装化批 B2：引导载体 = 触发层（与片 B6-a 受击同构）。
                        // · 无载体（delivery.kind=instant）⇒ legacy `channel_hold` wire（与旧库同形，双轨保留）；
                        // · 作者载 projectile ⇒ `delivery=projectile` + `delivery_params.channel_hold="1"`
                        //   + duration/lock_move 共享键（不吞载体）；
                        // · zone / chain 显式拒（引导里没有逐 tick 派发它们的语义，语法层/矩阵同口径）。
                        if (string.Equals(deliveryKind, "instant", StringComparison.Ordinal))
                        {
                            deliveryWire = "channel_hold";
                        }
                        else if (string.Equals(deliveryKind, "projectile", StringComparison.Ordinal))
                        {
                            if (!BuildCarrierDelivery(deliveryKind, deliveryNode, dashBlock, targetWire, skillId, deliveryParams, outp, out deliveryWire, out error))
                                return false;
                            deliveryParams.SetString(SkillChannelCarrierRules.ChannelHoldParamKey, "1");
                        }
                        else
                        {
                            error = "定义 `" + skillId + "` 的引导触发暂不支持 " + deliveryKind
                                    + " 载体（目前只开 " + SkillChannelCarrierRules.SupportedCarrierWireList
                                    + "；区域/连锁引导有瞬发等价替代）";
                            return false;
                        }
                        deliveryParams.SetString("duration", NumText(triggerNode.NumberOr("duration", ForgeModelDefaults.TriggerDuration)));
                        // v4 move_policy → v3 delivery_params.lock_move（2026-12-16 尘拍板行为修正）：
                        //   · free（含缺键缺省，ForgeModelDefaults.TriggerMovePolicy="free"）⇒ 显式落 "0"（与既有行为一致）；
                        //   · locked ⇒ 显式落 "1"：v3 运行时 SkillPrimitivePlan 读 lock_move 只认字面 "1"（IsFlagOn，缺键=false），
                        //     且适配器不写 def.Channel（恒缺省对象、A1 口径回落 Legacy 按 lock_move 裁决）⇒ 旧行为「locked 不落键」
                        //     会让 v4 写的锁定落成自由移动（写了锁定却锁不住）。修后「写了 locked 就真锁」。
                        //   · slow / 其它非法值：沿用既有口径不落键（运行时按缺键 = Free；v3 lock_move 无对应表达，本批不另开分支）。
                        // 内置库零影响依据：随包 v4 内置库全 1082 条定义 move_policy 出现 0 次 ⇒ 全走缺省 free
                        // ⇒ 仍落 lock_move=0（W01_A02a/W19_A02a 实测不变）。
                        string movePolicy = triggerNode.StringOr("move_policy", ForgeModelDefaults.TriggerMovePolicy);
                        if (string.Equals(movePolicy, "free", StringComparison.Ordinal)) deliveryParams.SetString("lock_move", "0");
                        else if (string.Equals(movePolicy, "locked", StringComparison.Ordinal)) deliveryParams.SetString("lock_move", "1");
                        double drain = triggerNode.NumberOr("drain_per_sec", ForgeModelDefaults.TriggerDrainPerSec);
                        if (drain > 0) outp.SetNumber("spirit_drain_per_sec", drain);
                        break;
                    }
                case "reactive_window":
                    {
                        // 片 B6-a（乙案）：受击回触发层。旧行为把 delivery 硬覆盖成 "reactive_window"
                        // （受击占投送槽）；现在：载体 = 作者 delivery.kind（instant/projectile/persistent_zone），
                        // 受击语义改由 delivery_params 修饰键承载（reactive_window=1 + hit_timing/window/charges）。
                        // m5：chain_jump 载体**显式守卫**（真源 SkillDelivery 本批只开三载体，守护非静默）：
                        // 若作者在工坊选中 chain，直接拒并说清，而不是出一个 v3 语支链场景的怪计划。
                        if (string.Equals(deliveryKind, "chain", StringComparison.Ordinal))
                        {
                            error = "定义 `" + skillId + "` 的 trigger.kind=reactive_window 暂不支持 chain 载体"
                                    + "（受击投送本批只开 instant/projectile/persistent_zone）";
                            return false;
                        }
                        if (!BuildCarrierDelivery(deliveryKind, deliveryNode, dashBlock, targetWire, skillId, deliveryParams, outp, out deliveryWire, out error))
                            return false;
                        // 修饰键：标记钉 "1"（flag 族）/ 时机缺省 on_block（= 4 条内置行现行为，m4 适配器层缺省）/ window+charges。
                        deliveryParams.SetString(SkillReactiveRules.ReactiveWindowParamKey, "1");
                        deliveryParams.SetString(SkillReactiveRules.HitTimingParamKey,
                            triggerNode.StringOr("hit_timing", SkillReactiveRules.HitTimingOnBlock));
                        // window 是受击窗口的必需值；charges 缺省 0 会改语义 ⇒ 显式回填缺省 1
                        // （双 charges 回归：trigger.charges 优先 —— W18_A01b=3 与根 charges=1 并存时取 trigger 侧）。
                        deliveryParams.SetString("window", NumText(triggerNode.NumberOr("window", ForgeModelDefaults.TriggerWindow)));
                        deliveryParams.SetString("charges", NumText(triggerNode.NumberOr("charges", ForgeModelDefaults.TriggerCharges)));
                        break;
                    }
                case "instant":
                    {
                        if (!BuildCarrierDelivery(deliveryKind, deliveryNode, dashBlock, targetWire, skillId, deliveryParams, outp, out deliveryWire, out error))
                            return false;
                        break;
                    }
                default:
                    error = "定义 `" + skillId + "` 的 trigger.kind=" + triggerKind + " 不受适配器受理";
                    return false;
            }

            outp.SetString("delivery", deliveryWire);
            outp.Set("delivery_params", deliveryParams);

            // ---- damage.execute 属性 → FinisherWindow（enabled/trigger=low_hp/execute=true/cost=15 过渡）----
            // A1①：multiplier 取块 scale（「处决倍率披 scale 外衣」）；出料中性化在 AdaptEffect 里做（②③）。
            if (executeWindow)
            {
                BuildFinisherWindow(executeHpThreshold, executeMultiplier, outp);
            }

            // ---- 效果块：剩余块原样（params 字符串化）----
            var payloadArray = ForgeJsonValue.NewArray();
            for (int i = 0; i < effects.Count; i++)
            {
                ForgeJsonValue adapted;
                if (!AdaptEffect(effects[i], skillId, out adapted, out error)) return false;
                payloadArray.ArrayAdd(adapted);
            }
            outp.Set("payloads", payloadArray);

            v3 = outp;
            return true;
        }

        // ============================================================================================
        // trigger 层重建
        // ============================================================================================

        /// <summary>
        /// 片 B6-a（乙案）：**载体出料**的唯一实现（原 `case "instant"` 的 deliveryKind 子分派抽出来）。
        /// <para>为什么抽出来：受击回触发层后，`trigger.kind=reactive_window` 也要先按作者 `delivery.kind`
        /// 出料载体（instant/projectile/persistent_zone/dash），再叠受击修饰键。两份分派会漂，所以只留一份：
        /// `case "instant"` 与 `case "reactive_window"` 都调本方法。</para>
        /// <para>副作用面不变：dash 块逆合成 / zone 半径归 target_params / projectile 参数包 / chain 拷包
        /// 全部原样；**未知 deliveryKind 回落 instant**（= 旧行为，防 v4 字段缺失时炸库）。</para>
        /// </summary>
        private static bool BuildCarrierDelivery(
            string deliveryKind,
            ForgeJsonValue deliveryNode,
            ForgeJsonValue dashBlock,
            string targetWire,
            string skillId,
            ForgeJsonValue deliveryParams,
            ForgeJsonValue outp,
            out string deliveryWire,
            out string error)
        {
            error = null;
            deliveryWire = "instant";
            if (dashBlock != null)
            {
                // dash 块 → delivery=dash_move + delivery_params（逆迁移 4c 前的唯一承载）
                deliveryWire = "dash_move";
                if (!ReverseDash(dashBlock, skillId, deliveryParams, out error)) return false;
            }
            else if (string.Equals(deliveryKind, "persistent_zone", StringComparison.Ordinal))
            {
                deliveryWire = "persistent_zone";
                if (!BuildZoneParams(deliveryNode.Member("zone"), skillId, deliveryParams, out error)) return false;
                // v3 的区域半径：能携带 target_params.radius 的目标方式住 target_params（DdPersistentZone：d.Radius>0 ? d.Radius : t.Radius），
                // 五层模型把它收进 zone.radius（单归宿）；缺省 10 时 migrate 省键 ⇒ 回填缺省。
                // targeting=self 等在语法层「不接受任何参数」的目标方式（target_params 必须为空）⇒ 半径改走
                // delivery_params.radius（同样是 v3 合法键，读面 = DeliveryPlan.Radius），否则整条定义编译失败。
                ForgeJsonValue targetParamsNode = outp.Member("target_params");
                ForgeJsonValue zoneNode = deliveryNode.Member("zone");
                ForgeJsonValue zoneRadius = zoneNode == null ? null : zoneNode.Member("radius");
                if (zoneRadius != null)
                {
                    if (TargetingNeedsRadius(targetWire)) targetParamsNode.SetString("radius", ValueText(zoneRadius));
                    else deliveryParams.SetString("radius", ValueText(zoneRadius));
                }
                else if (TargetingNeedsRadius(targetWire) && !targetParamsNode.Has("radius"))
                {
                    targetParamsNode.SetString("radius", NumText(ForgeModelDefaults.ZoneRadius));
                }
            }
            else if (string.Equals(deliveryKind, "projectile", StringComparison.Ordinal))
            {
                deliveryWire = "projectile";
                if (!BuildProjectileParams(deliveryNode.Member("projectile"), skillId, deliveryParams, out error)) return false;
            }
            else if (string.Equals(deliveryKind, "chain", StringComparison.Ordinal))
            {
                deliveryWire = "chain_jump";
                if (!CopyBag(deliveryNode.Member("chain"), skillId, "chain", deliveryParams, out error)) return false;
            }
            return true;
        }

        private static bool BuildEmpower(ForgeJsonValue node, ForgeJsonValue triggerNode, ForgeJsonValue attackPayload, string skillId, ForgeJsonValue outp, out string error)
        {
            error = null;
            var empower = ForgeJsonValue.NewObject();
            // v3 缺省 window_type = either，而五层模型缺省 = time ⇒ 必须显式写 time（否则 136 行全变 either）
            string windowType = triggerNode.StringOr("window_type", ForgeModelDefaults.TriggerWindowType);
            if (!string.Equals(windowType, "time", StringComparison.Ordinal) && !string.Equals(windowType, "count", StringComparison.Ordinal))
            {
                // 迁移把 either 全部改写成 time/count（Q12/缺省时间档）；出现 either/none 属数据异常
                error = "定义 `" + skillId + "` 的 empower window_type=" + windowType + " 不受适配器受理（只认 time/count）";
                return false;
            }
            empower.SetString("window_type", windowType);
            // v3 的 empower 块**两键都写**（未用的一侧写 0 = 不限，是基线口径）；五层模型按 type 稀疏省键，
            // 这里回填 0 让定义形状与 v3 原值一致（否则每条 time 行都多一处「缺键 vs 显式 0」的噪声差）。
            //
            // ⚠ 缺省值必须**镜像迁移器**（ForgeSkillMigrator.ApplyEmpower 的稀疏写）：
            //   time 行的 `window_time==5` 被省键、count 行的 `window_count==3` 被省键，
            //   且另一侧恒 0（全库实测：time 行 count 恒 0 / count 行 time 恒 0 / 无类型行两键恒 0）。
            //   若用一刀切的 0 缺省，省键行回填成 0 = 窗口变「不限」（W01_A03a 5 秒 → 永久），
            //   运行期 empower 窗口不再自然到期（lint 同时报 empower_unlimited_window）。
            double windowTime = string.Equals(windowType, "time", StringComparison.Ordinal)
                ? triggerNode.NumberOr("window_time", ForgeModelDefaults.TriggerWindowTime)
                : triggerNode.NumberOr("window_time", 0);
            double windowCount = string.Equals(windowType, "count", StringComparison.Ordinal)
                ? triggerNode.NumberOr("window_count", ForgeModelDefaults.TriggerWindowCount)
                : triggerNode.NumberOr("window_count", 0);
            empower.SetNumber("window_time", windowTime);
            empower.SetNumber("window_count", windowCount);
            // S5b（2026-12-17）：工坊 trigger.trigger_point（on_hit=缺省/on_swing_end=挥砍触发）。
            // 只有 on_swing_end 才写 v3 键（缺省 on_hit 省略 ⇒ 旧 v4 行的适配产物逐字节不变，黄金等价零漂移）。
            string triggerPoint = triggerNode.StringOr(SkillSwingTriggerRules.TriggerPointKey, SkillSwingTriggerRules.DefaultTriggerPoint);
            if (!SkillSwingTriggerRules.IsKnownTriggerPoint(triggerPoint))
            {
                error = "定义 `" + skillId + "` 的 trigger.trigger_point=" + triggerPoint + " 不合法（只认 on_hit / on_swing_end）";
                return false;
            }
            if (string.Equals(SkillSwingTriggerRules.NormalizeTriggerPoint(triggerPoint), SkillSwingTriggerRules.TriggerPointOnSwingEnd, StringComparison.Ordinal))
                empower.SetString(SkillSwingTriggerRules.TriggerPointKey, SkillSwingTriggerRules.TriggerPointOnSwingEnd);
            CopyIfPresent(triggerNode, empower, "hit_radius");
            CopyIfPresent(triggerNode, empower, "bounce_count");
            CopyIfPresent(triggerNode, empower, "bounce_radius");
            CopyIfPresent(triggerNode, empower, "terrain_mult");
            CopyIfPresent(triggerNode, empower, "homing");
            if (attackPayload != null)
            {
                ForgeJsonValue payload;
                if (!AdaptEffect(attackPayload, skillId, out payload, out error)) return false;
                empower.Set("attack_payload", payload);
            }
            outp.Set("empower", empower);
            return true;
        }

        /// <summary>4 条 empower×projectile：delivery.projectile + 单伤害块 ←→ empower.attack_payload=launch_projectile。</summary>
        private static bool ReverseLaunch(ForgeJsonValue node, ForgeJsonValue deliveryNode, List<ForgeJsonValue> effects, string skillId,
            out ForgeJsonValue attackPayload, out string error)
        {
            attackPayload = null;
            error = null;

            ForgeJsonValue projectile = deliveryNode.Member("projectile");
            if (effects.Count != 1)
            {
                error = "定义 `" + skillId + "` 的 empower+projectile 行必须恰有一个伤害块（实际 "
                        + effects.Count.ToString(CultureInfo.InvariantCulture) + " 个）";
                return false;
            }
            ForgeJsonValue damage = effects[0];
            effects.Clear();
            if (!string.Equals(damage.StringOr("kind", ""), "damage", StringComparison.Ordinal))
            {
                error = "定义 `" + skillId + "` 的 empower+projectile 行效果块不是 damage（实际 " + damage.StringOr("kind", "?") + "）";
                return false;
            }
            ForgeJsonValue damageParams = damage.Member("params");
            // D1：本子路径不进 AdaptEffect 的循环（effects 已在上方 Clear），execute 中性化必须在这里再做一次。
            // execute=1 时倍率由合成 finisher_window.multiplier 承载，launch_projectile 的 scale 必须钉 "1"，
            // 否则普通命中再吃一次原倍率 ⇒ 阈值下处决倍率双计。execute/hp_threshold 两键本就不抄进
            // launch_projectile（只抄 scale/type），无需额外剥除。
            var launchParams = ForgeJsonValue.NewObject();
            launchParams.SetString("direction", SkillLaunchParams.DirectionAuto);
            bool executeDamage = damageParams != null && damageParams.Has("execute") && damageParams.NumberOr("execute", 0) != 0;
            string scale = executeDamage
                ? "1"
                : (damageParams == null ? null : damageParams.StringOr("scale", null));
            string type = damageParams == null ? null : damageParams.StringOr("type", null);
            if (!string.IsNullOrEmpty(scale)) launchParams.SetString("scale", scale);
            if (!string.IsNullOrEmpty(type)) launchParams.SetString("type", type);

            // delivery.projectile 的键逆映射（只写回与老缺省不同的值：老缺省 speed=20 / hit_radius=1.2 / pierce=1）
            double speed = projectile == null ? SkillLaunchParams.DefaultSpeed : projectile.NumberOr("speed", SkillLaunchParams.DefaultSpeed);
            double radius = projectile == null ? SkillLaunchParams.DefaultRadius : projectile.NumberOr("radius", SkillLaunchParams.DefaultRadius);
            bool pierce = projectile == null || projectile.BoolOr("pierce", SkillLaunchParams.DefaultPierce);
            if (Math.Abs(speed - SkillLaunchParams.DefaultSpeed) > 1e-4)
                launchParams.SetString("speed", NumText(speed));
            if (Math.Abs(radius - SkillLaunchParams.DefaultRadius) > 1e-4)
                launchParams.SetString("radius", NumText(radius));
            if (pierce != SkillLaunchParams.DefaultPierce)
                launchParams.SetString("pierce", pierce ? "1" : "0");

            // 片 4c-4 确认（Q18）：射程**故意不写**——老 launch 缺键即回落 SkillLaunchParams.DefaultDistance=12 米，
            // delivery.projectile 层也没有射程键可逆映射；这里若再写一份就变成第二个真源（射程会漂）。

            attackPayload = ForgeJsonValue.NewObject();
            attackPayload.SetString("kind", "launch_projectile");
            launchParams.SortMembers();
            attackPayload.Set("params", launchParams);
            attackPayload.SortMembers();
            return true;
        }

        // ============================================================================================
        // 投送参数（v3 delivery_params）
        // ============================================================================================

        private static bool BuildZoneParams(ForgeJsonValue zone, string skillId, ForgeJsonValue outp, out string error)
        {
            error = null;
            if (zone == null || zone.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 的 persistent_zone 缺 zone 块";
                return false;
            }
            for (int i = 0; i < zone.Members.Count; i++)
            {
                string key = zone.Members[i].Key;
                ForgeJsonValue value = zone.Members[i].Value;
                // radius 归 target_params（见调用点注释），不进 delivery_params
                if (string.Equals(key, "radius", StringComparison.Ordinal)) continue;
                if (string.Equals(key, "trigger_on_enter", StringComparison.Ordinal))
                {
                    // v4 的 "trap"/"zone" 词表 → v3 的 0/1 开关键（IsFlagOn 只认字面 "1"；写 "trap" 会静默读假）
                    string wire = value.Kind == ForgeJsonValue.ValueKind.String ? (value.Text ?? "") : "";
                    outp.SetString(key, string.Equals(wire, "trap", StringComparison.Ordinal) ? "1" : "0");
                    continue;
                }
                outp.SetString(key, ValueText(value));
            }
            // duration 是 v3 必需键（迁移总是显式写）；tick_interval 缺省 1（v3 缺键会被当 interval=0，语义改变）
            if (!outp.Has("duration")) outp.SetString("duration", NumText(ForgeModelDefaults.ZoneDuration));
            if (!outp.Has("tick_interval")) outp.SetString("tick_interval", NumText(ForgeModelDefaults.ZoneTickInterval));
            return true;
        }

        private static bool BuildProjectileParams(ForgeJsonValue projectile, string skillId, ForgeJsonValue outp, out string error)
        {
            error = null;
            if (projectile == null || projectile.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 的 projectile 缺 projectile 块";
                return false;
            }
            string shapeKind = projectile.StringOr("shape_kind", "");
            string shape = projectile.StringOr("shape", "");
            for (int i = 0; i < projectile.Members.Count; i++)
            {
                string key = projectile.Members[i].Key;
                ForgeJsonValue value = projectile.Members[i].Value;
                if (string.Equals(key, "shape_kind", StringComparison.Ordinal) || string.Equals(key, "shape", StringComparison.Ordinal)) continue;
                if (string.Equals(key, "scale", StringComparison.Ordinal))
                {
                    // 武器尺寸是 weapon_scale（v3 符号键族）；原版投射物没有该键
                    if (string.Equals(shapeKind, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
                        outp.SetString("weapon_scale", ValueText(value));
                    continue;
                }
                // 布尔（fall/pierce）→ "1"/"0"；数字 → 文本
                outp.SetString(key, ValueText(value));
            }
            if (!string.IsNullOrEmpty(shapeKind) && !string.IsNullOrEmpty(shape))
            {
                if (string.Equals(shapeKind, ForgeShapeCatalog.KindWeapon, StringComparison.Ordinal))
                    outp.SetString(SkillVanillaWeaponCatalog.ParamKey, shape);
                else if (string.Equals(shapeKind, ForgeShapeCatalog.KindVanilla, StringComparison.Ordinal))
                    outp.SetString(SkillVanillaProjectileCatalog.ParamKey, shape);
                else
                {
                    error = "定义 `" + skillId + "` 的 projectile shape_kind=" + shapeKind + " 不受适配器受理";
                    return false;
                }
            }
            // speed 是 v3 必需键（v4 缺省=20 时省键，v3 缺键=0 ⇒ 必须回填）
            if (!outp.Has("speed")) outp.SetString("speed", NumText(ForgeModelDefaults.ProjectileSpeed));
            return true;
        }

        private static bool ReverseDash(ForgeJsonValue dashBlock, string skillId, ForgeJsonValue outp, out string error)
        {
            error = null;
            ForgeJsonValue prms = dashBlock.Member("params");
            if (prms == null || prms.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 的 dash 块缺 params";
                return false;
            }
            outp.SetString("distance", ValueText(prms.Member("distance") ?? ForgeJsonValue.FromNumber(ForgeModelDefaults.DashDistance)));
            // 语义对照（v3 实义）：speed>0 ⇒ 逐步冲刺；speed=0/缺键 ⇒ 瞬移。
            // v4：mode=step（缺省）⇒ 逐步冲刺，speed 等于缺省 20 时迁移**省键**；mode=instant ⇒ 瞬移且无 speed。
            // ⇒ 适配器必须按 mode 回填 step 行速度（省略 = 20），否则 v3 侧缺 speed 退化成瞬移
            //   （实际影响：W02_A04a/W15_A04a/W18_A04a/W20_A04a 的 speed=20 被省 ⇒ 逐步冲刺退化为瞬移）。
            // 注意 v3 的 dash 参数 `mode` 是**特殊形态词表**（sky_dive/shadow_dash/…），
            // v4 的 mode="instant" 不是它的成员 ⇒ 禁把 "instant" 写进 v3（编译红），它只表示「无 step 速度」。
            string dashMode = prms.StringOr("mode", ForgeModelDefaults.DashMode);
            if (!string.Equals(dashMode, "instant", StringComparison.Ordinal))
            {
                outp.SetString("speed", prms.Has("speed")
                    ? ValueText(prms.Member("speed"))
                    : NumText(ForgeModelDefaults.DashSpeed));
            }
            string distanceMode = prms.StringOr("distance_mode", null);
            if (!string.IsNullOrEmpty(distanceMode)) outp.SetString("distance_mode", distanceMode);
            string destinationMode = prms.StringOr("destination_mode", null);
            if (!string.IsNullOrEmpty(destinationMode) && !string.Equals(destinationMode, ForgeModelDefaults.DashDestinationMode, StringComparison.Ordinal))
                outp.SetString("destination_mode", destinationMode);
            string form = prms.StringOr("form", null);
            if (!string.IsNullOrEmpty(form) && !string.Equals(form, ForgeModelDefaults.DashForm, StringComparison.Ordinal))
                outp.SetString("mode", form); // 旧 mode（特殊形态）→ v3 的 delivery_params.mode
            if (!outp.Has("distance")) outp.SetString("distance", NumText(ForgeModelDefaults.DashDistance));
            return true;
        }

        // ============================================================================================
        // damage.execute 属性 → FinisherWindow
        // ============================================================================================

        /// <summary>
        /// 片 4a-1R（尘裁决二 / B6 / B9）：扫描全部效果块里的 <c>damage.execute=1</c> 属性（技能级唯一）。
        /// 纯读不写 —— 出料中性化/剥键在 <see cref="AdaptEffect"/> 做（两件事分开，免两边同时改同一棵树）。
        /// </summary>
        private static bool ScanExecuteDamage(List<ForgeJsonValue> effects, string skillId,
            out bool found, out double hpThreshold, out double multiplier, out string error)
        {
            found = false;
            hpThreshold = SkillFinisherRules.DefaultHpThreshold;
            multiplier = SkillFinisherRules.NeutralFactor;
            error = null;
            for (int i = 0; i < effects.Count; i++)
            {
                if (!string.Equals(effects[i].StringOr("kind", ""), "damage", StringComparison.Ordinal)) continue;
                ForgeJsonValue prms = effects[i].Member("params");
                if (prms == null || !prms.Has("execute")) continue;
                if (prms.NumberOr("execute", 0) == 0) continue;
                if (found)
                {
                    error = "定义 `" + skillId + "` 有多个 execute=1 的 damage 块（合成窗口技能级生效，只许 1 个）";
                    return false;
                }
                found = true;
                hpThreshold = prms.NumberOr("hp_threshold", SkillFinisherRules.DefaultHpThreshold);
                multiplier = prms.NumberOr("scale", SkillFinisherRules.NeutralFactor);
            }
            return true;
        }

        private static void BuildFinisherWindow(double hpThreshold, double multiplier, ForgeJsonValue outp)
        {
            var window = ForgeJsonValue.NewObject();
            window.SetBool("enabled", true);
            window.SetString("trigger", "low_hp");
            window.SetNumber("hp_threshold", hpThreshold);
            window.SetNumber("multiplier", multiplier);
            window.SetBool("execute", true);
            // B14 过渡：合成 cost=15（基线三条原值），保 lint/budget 绿至积分引擎片
            window.SetNumber("cost", ExecuteTransitionCost);
            outp.Set("finisher_window", window);
        }

        // ============================================================================================
        // 效果块
        // ============================================================================================

        private static bool AdaptEffect(ForgeJsonValue block, string skillId, out ForgeJsonValue output, out string error)
        {
            output = null;
            error = null;
            if (block == null || block.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 的效果块不是对象";
                return false;
            }
            string kind = block.StringOr("kind", "");
            if (string.Equals(kind, "dash", StringComparison.Ordinal))
            {
                error = "定义 `" + skillId + "` 的 dash 块未被投送层消费（内部错误）";
                return false;
            }
            // 片 4a-1R（A1 乙案 / B3）：execute=1 的 damage 块出料 —— scale 显式钉 "1"（中性；阈值上真实伤害
            // 仍 base×1），并剥 execute/hp_threshold 两键（v3 damage 白名单没它们，verbatim 出料会编译红）。
            bool executeDamage = false;
            if (string.Equals(kind, "damage", StringComparison.Ordinal))
            {
                ForgeJsonValue srcParams = block.Member("params");
                executeDamage = srcParams != null && srcParams.Has("execute") && srcParams.NumberOr("execute", 0) != 0;
            }

            var outp = ForgeJsonValue.NewObject();
            for (int i = 0; i < block.Members.Count; i++)
            {
                string key = block.Members[i].Key;
                ForgeJsonValue value = block.Members[i].Value;
                if (string.Equals(key, "params", StringComparison.Ordinal))
                {
                    if (value.Kind == ForgeJsonValue.ValueKind.Object)
                    {
                        var dict = ForgeJsonValue.NewObject();
                        for (int m = 0; m < value.Members.Count; m++)
                        {
                            string paramKey = value.Members[m].Key;
                            if (executeDamage)
                            {
                                if (string.Equals(paramKey, "execute", StringComparison.Ordinal)
                                    || string.Equals(paramKey, "hp_threshold", StringComparison.Ordinal)) continue;
                                if (string.Equals(paramKey, "scale", StringComparison.Ordinal))
                                {
                                    dict.SetString(paramKey, "1");
                                    continue;
                                }
                            }
                            dict.SetString(paramKey, ValueText(value.Members[m].Value));
                        }
                        outp.Set("params", dict);
                    }
                    else
                    {
                        outp.Set("params", ForgeJsonValue.NewObject());
                    }
                    continue;
                }
                outp.Set(key, value.Clone());
            }
            output = outp;
            return true;
        }

        // ============================================================================================
        // 小工具
        // ============================================================================================

        private static List<ForgeJsonValue> ReadEffects(ForgeJsonValue array)
        {
            var list = new List<ForgeJsonValue>();
            if (array == null || array.Kind != ForgeJsonValue.ValueKind.Array) return list;
            for (int i = 0; i < array.Items.Count; i++)
            {
                ForgeJsonValue item = array.Items[i];
                if (item == null || item.Kind != ForgeJsonValue.ValueKind.Object) continue;
                list.Add(item.Clone());
            }
            return list;
        }

        /// <summary>摘出首个指定 kind 的块（并从列表移除）；没有返回 null。</summary>
        private static ForgeJsonValue TakeFirst(List<ForgeJsonValue> effects, string kind)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                if (!string.Equals(effects[i].StringOr("kind", ""), kind, StringComparison.Ordinal)) continue;
                ForgeJsonValue found = effects[i];
                effects.RemoveAt(i);
                return found;
            }
            return null;
        }

        private static bool CopyBag(ForgeJsonValue bagNode, string skillId, string layer, ForgeJsonValue outp, out string error)
        {
            error = null;
            if (bagNode == null || bagNode.Kind != ForgeJsonValue.ValueKind.Object) return true;
            for (int i = 0; i < bagNode.Members.Count; i++)
            {
                if (!string.Equals(layer, "chain", StringComparison.Ordinal)) continue;
                outp.SetString(bagNode.Members[i].Key, ValueText(bagNode.Members[i].Value));
            }
            return true;
        }

        private static ForgeJsonValue ParamDict(ForgeFieldBag bag, string skillId, string layer, out string error)
        {
            error = null;
            var dict = ForgeJsonValue.NewObject();
            if (bag == null) return dict;
            for (int i = 0; i < bag.Items.Count; i++)
            {
                dict.SetString(bag.Items[i].Key, ValueText(bag.Items[i].Value));
            }
            return dict;
        }

        private static void CopyIfPresent(ForgeJsonValue from, ForgeJsonValue to, string key)
        {
            ForgeJsonValue value = from.Member(key);
            if (value == null) return;
            to.Set(key, value.Clone());
        }

        /// <summary>v4 值 → v3 参数文本（字符串原样；数字 invariant；布尔 "1"/"0"；null 空串）。</summary>
        private static string ValueText(ForgeJsonValue value)
        {
            if (value == null) return "";
            if (value.Kind == ForgeJsonValue.ValueKind.String) return value.Text ?? "";
            if (value.Kind == ForgeJsonValue.ValueKind.Bool) return value.BoolValue ? "1" : "0";
            if (value.Kind == ForgeJsonValue.ValueKind.Number)
            {
                double number;
                if (value.TryAsNumber(out number)) return NumText(number);
                return "";
            }
            return "";
        }

        /// <summary>该瞄准形态在 v3 语法层是否必需 `target_params.radius`（与 TryValidateTargetParams 同口径）。</summary>
        private static bool TargetingNeedsRadius(string targetWire)
        {
            return string.Equals(targetWire, "allies_radius", StringComparison.Ordinal)
                   || string.Equals(targetWire, "enemy_circle_self", StringComparison.Ordinal)
                   || string.Equals(targetWire, "enemy_circle_point", StringComparison.Ordinal)
                   || string.Equals(targetWire, "world_terrain", StringComparison.Ordinal);
        }

        private static string NumText(double value)
        {
            return ForgeJsonValue.FormatNumber(value);
        }
    }
}
