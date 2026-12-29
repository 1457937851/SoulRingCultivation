using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-05c1 自动描述生成器（纯核心层，零 Unity / BepInEx / Harmony 引用）。
    // 参数 → 中文 PoE / GW2 式 tooltip，UX 铁律⑦⑤：**讲结果不讲实现**——
    //   例：伤害"造成 1.5× 武器伤害（火焰，对潮湿目标减半）"而非 "damage:scale=1.5,type=fire"。
    // 组合/反应效果必须进描述：潮湿目标 火 0.5× / 冰霜雷电 1.5×（Valheim 原版 Wet 继承，见 FACT）；
    // legacy 退役批 R3a2 + R4a：复合伤害（secondary_type + secondary_ratio）机制已删、键已真删（CSV 改写后摘白名单）。
    // 手改覆盖 desc_auto=false：由 <see cref="RefreshIfAuto"/> 统一执行——desc_auto=true 才回写生成串，
    // 用户手改 display_desc 后由编辑器把 desc_auto 置 false，本生成器即不再覆盖（改数描述跟随）。
    // ============================================================================================

    public static class SkillForgeDescription
    {
        /// <summary>
        /// 生成技能中文描述（纯函数）。返回空串表示无可描述内容（定义空/无效果块）。
        /// </summary>
        public static string Generate(SkillDefV3 def)
        {
            if (def == null) return "";
            // 被动层描述（P1a · 甲案）：被动没有 payloads / cd / 三 cost / delivery / targeting
            //（六个主动段对被动全空，实读 SkillDefV3:727 Instant/Self 缺省、DescribeCostCd 全 0），
            // 全部可描述内容都在 passive_effects 容器里 ⇒ 顶部按 Kind 分派，15 个主动 payload 分支零改动。
            // Resolve / RefreshIfAuto 自动继承（两者都只调 Generate）。
            if (def.Kind == SkillDefKind.Passive) return GeneratePassive(def);
            var sb = new StringBuilder();

            if (def.Payloads != null && def.Payloads.Count > 0)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null) continue;
                    string line = DescribePayload(def, p);
                    if (line.Length == 0) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(line);
                }
            }

            // 积分-d 单 1b（§9.2 阻塞①）：处决窗口是**技能级真源**（def.FinisherWindow），不是 damage params ——
            // 适配器出料已把 execute/hp_threshold 剥掉、scale 钉 "1"，读块内永远是零渲染。
            string finisher = DescribeFinisherWindow(def);
            if (finisher.Length > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(finisher);
            }

            string delivery = DescribeDelivery(def);
            if (delivery.Length > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(delivery);
            }

            // 描述补全批 A（§4 target 层）：Generate 此前零读 def.Targeting/TargetParams（几何命中率 0）。
            string targeting = DescribeTargeting(def);
            if (targeting.Length > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(targeting);
            }

            // 描述补全批 C（§7 #21）：技能级 control_dr 阶梯（单源 SkillControlDrRules.DescribeLadder 从实值推导）。
            string controlDr = SkillControlDrRules.DescribeLadder(SkillControlDrRules.ConfigOf(def.ControlDr));
            if (controlDr.Length > 0)
            {
                if (sb.Length > 0) sb.Append((char)10);
                sb.Append(controlDr);
            }

            string costCd = DescribeCostCd(def);
            if (costCd.Length > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(costCd);
            }

            return sb.ToString();
        }

        /// <summary>
        /// 引导段措辞（“引导 N 秒（每秒消耗 X 魂力）后”），**两种引导编码共用**：
        /// legacy `delivery=channel_hold`（无载体）与 B2 新编码（作者载体 + `channel_hold="1"`）。
        /// <list type="bullet">
        /// <item>时长真源 = `delivery_params.duration`（适配器只在这里落键），回落 `def.Channel.Duration`
        ///   兼容用户库 v3 归档里尚存的 channel 块（均 duration=0 ⇒ 落到空串 = 不说假话）。</item>
        /// <item>每秒魂力消耗读根 `spirit_drain_per_sec`（适配器只对 >0 落键）。</item>
        /// <item>时长为 0 / 缺失 ⇒ 返回空串（调用方各自决定“整句不出”还是“只省引导段”）。</item>
        /// </list>
        /// </summary>
        private static string ChannelDurationLead(SkillDefV3 def)
        {
            string text = ChannelDurationText(def);
            return text.Length == 0 ? "" : text + "后";
        }

        /// <summary>
        /// B21（2026-12-26）：引导段文字单源（**不含尾部「后」**）：`引导 N 秒（每秒消耗 X 魂力）`；无时长 ⇒ ""。
        /// 与 <see cref="ChannelDurationLead"/>（描述层接「后」）同一份取值口径（duration 真源 = delivery_params.duration，
        /// 回落 def.Channel.Duration；魂耗读根 spirit_drain_per_sec）——选技详情「引导」项直接转调本方法（禁再写第二份文案）。
        /// </summary>
        public static string ChannelDurationText(SkillDefV3 def)
        {
            if (def == null) return "";
            string duration = Get(def.DeliveryParams, "duration");
            float seconds = HasNum(duration)
                ? ParseNum(duration)
                : (def.Channel != null ? def.Channel.Duration : 0f);
            if (seconds <= 0f) return "";
            var sb = new StringBuilder();
            sb.Append("引导 ").Append(FmtNum(seconds)).Append(" 秒");
            if (def.SpiritDrainPerSec > 0f)
            {
                sb.Append("（每秒消耗 ").Append(FmtNum(def.SpiritDrainPerSec)).Append(" 魂力）");
            }
            return sb.ToString();
        }

        // ============================================================================================
        // 被动层描述（P1a）：单一消费点 —— 只有 Generate 调它，禁另立公开类（乙案会把
        // Get/HasNum/ParseNum/FmtNum/Norm 与 StatLabel 再复制一份，违反单源纪律）。
        // ============================================================================================

        // -------------------------------------------------------------------------------------------
        // P1b 句式常量（trigger 唯一决定句式：mode×trigger 是完全划分，见 SkillV2Enums.IsPassiveTriggerAllowed）
        // -------------------------------------------------------------------------------------------

        private const string PassivePermanentPrefix = "常驻效果：";
        private const string PassiveOutOfCombatPrefix = "脱战状态下：";
        private const string PassiveBackstabPrefix = "背击命中时：";
        /// <summary>背击 + 无 duration：只走「该次背击掷骰加成」五槽，句首点明这是本次结算。</summary>
        private const string PassiveBackstabRollLead = "该次背击 ";
        private const string PassiveOnHitPrefix = "命中时触发：";
        private const string PassiveOnHitTakenPrefix = "受到攻击时触发：";
        private const string PassiveOnKillPrefix = "击杀时触发：";
        private const string PassiveOnBlockPrefix = "格挡时触发：";
        private const string PassiveOnDodgePrefix = "闪避时触发：";
        /// <summary>W22（灵肴鼎）不支持真身联动：引擎在 Compute 里整条跳过 ⇒ 渲染数值就是假话。</summary>
        private const string PassiveTrueBodyUnsupportedNote = "该武魂不支持真身联动，本被动不会生效。";
        /// <summary>命中吸血无 duration ⇒ 本次伤害按比例立即回血（不入账本时效包）。</summary>
        private const string PassiveLifestealInstantNote = "（本次伤害立即回复）";

        /// <summary>事件包缺省时长（宿主 <c>TriggerOnHit</c>/<c>OnKill</c>/<c>OnBlock</c>/<c>OnDodge</c> 的 4f 回落）。</summary>
        private const float PassiveEventDefaultSeconds = 4f;
        /// <summary>受击事件包缺省时长（宿主 <c>TriggerOnHitTaken</c> 的 5f 回落）。</summary>
        private const float PassiveOnHitTakenDefaultSeconds = 5f;
        /// <summary>`hp_below` 护盾缺省时长与重上闸（宿主 <c>TickHpBelow</c> 的 8f / 15f）。</summary>
        private const float PassiveHpBelowShieldSeconds = 8f;
        private const float PassiveHpBelowShieldReapplySeconds = 15f;
        /// <summary>护盾时长下限（<c>DdBuffs.ApplyShield</c> 的 <c>Mathf.Max(0.5f, seconds)</c>）。</summary>
        private const float PassiveShieldFloorSeconds = 0.5f;
        /// <summary>`condition.tag=slow` 的旧档减速幅度（宿主 <c>TriggerOnHit</c> 的 35f 回落）。</summary>
        private const float PassiveTagSlowPct = 35f;

        /// <summary>
        /// 单行效果值超帽时的提示语（R4）：帽是**全被动汇总后**才削的（ApplyCaps 作用在聚合数组上），
        /// 单行生成器不知道其他行贡献 ⇒ 只能提示「超出上限」，**禁报出具体帽值冒充最终值**。
        /// </summary>
        private const string PassiveOverCapHint = "（超出上限，实际以封顶为准）";

        /// <summary>被动效果列表的渲染选项：决定「哪些键不在这里渲、由谁渲」。</summary>
        private sealed class PassiveListOptions
        {
            public float ResistCap;
            /// <summary>非空 `scope_tag` 的修饰槽四键不入常驻/事件汇总（引擎 <c>excludeScopeChannels</c>），改由 scope 句单独渲染。</summary>
            public bool ExcludeScopeModifierSlots;
            /// <summary>背击无 duration ⇒ 只有五槽作「该次背击掷骰加成」，其余槽引擎完全不生效。</summary>
            public bool BackstabRollSlotsOnly;
            /// <summary>`on_hit_taken` 的 `damage_pct` 被改写成反伤（入账本时 skipDamagePct），单独成句。</summary>
            public bool SkipDamagePct;
            /// <summary>`on_hit` 的 `spirit_regen` 被改写成「每次命中回 N 点」，单独成句。</summary>
            public bool SkipSpiritRegen;
            /// <summary>`on_hit` 且无 duration ⇒ 吸血瞬回（不入账本时效包）。</summary>
            public bool LifestealInstant;
            /// <summary>负向 `move_speed_pct` 在这些触发路径被引擎跳过（skipNegativeMove），渲出来就是假话。</summary>
            public bool SkipNegativeMove;
        }

        /// <summary>被动效果列表结果：渲染项 + 其中「走时效增益包入账本」的项数。</summary>
        private sealed class PassiveItemList
        {
            public readonly List<string> Items = new List<string>();
            /// <summary>0 ⇒ 不渲染「效果持续 N 秒」（全部是瞬发/对敌/护盾/状态型项）。</summary>
            public int TimedCount;
        }

        /// <summary>
        /// 被动定义描述。
        /// <para><b>link 壳判空（R1）</b>：<c>passive_effects</c> 为 null 或空 ⇒ 返回空串、不造话。
        /// 判空按**值**覆盖所有来源，而不是特判 <c>PassiveLink</c>：内置 504 行零 <c>passive_link</c>，
        /// 工坊没有 link 编辑面，而专家档 <c>BuildPassiveLinkEditor</c> 造出来的壳同样 effects 为空；
        /// <see cref="PassiveDefRows.TryBuild"/> 对 effects 空的定义本就按「passive_effects 为空」拒收。</para>
        /// <para><b>句式由 trigger 唯一决定</b>（mode×trigger 完全划分）：11 个 trigger 各一句式，
        /// 纯机械句、无叙事前缀（手写风味前缀不可生成，风格差已登记）。</para>
        /// <para>已知边界（非本批引入）：link 壳行若被手切成 <c>desc_auto=true</c>，
        /// <see cref="RefreshIfAuto"/> 会把手写说明覆写成这里的空串。</para>
        /// </summary>
        private static string GeneratePassive(SkillDefV3 def)
        {
            if (def.PassiveEffects == null || def.PassiveEffects.Count == 0) return "";

            // W22（灵肴鼎）不支持真身联动：引擎整条跳过这段效果（SupportsTrueBodyLink 门）⇒ 只给提示
            //（内置 0 行，工坊可造；渲染数值等于把「永不生效」写成「生效」）。
            if (def.PassiveTrigger == PassiveTrigger.TrueBodyActive
                && !PassiveEngineRules.SupportsTrueBodyLink(def.WuhunId))
            {
                return PassiveTrueBodyUnsupportedNote;
            }

            switch (def.PassiveTrigger)
            {
                case PassiveTrigger.None:
                    return BuildPermanentSentence(def);
                case PassiveTrigger.TrueBodyActive:
                    return BuildTrueBodySentence(def);
                case PassiveTrigger.OutOfCombat:
                    return BuildStateSentence(def, PassiveOutOfCombatPrefix);
                case PassiveTrigger.HpBelow:
                    return BuildHpBelowSentence(def);
                case PassiveTrigger.Backstab:
                    return BuildBackstabSentence(def);
                case PassiveTrigger.OnHit:
                    return BuildOnHitSentence(def);
                case PassiveTrigger.OnHitTaken:
                    return BuildOnHitTakenSentence(def);
                case PassiveTrigger.OnKill:
                    return BuildEventSentence(def, PassiveOnKillPrefix);
                case PassiveTrigger.OnBlock:
                    return BuildEventSentence(def, PassiveOnBlockPrefix);
                case PassiveTrigger.OnDodge:
                    return BuildEventSentence(def, PassiveOnDodgePrefix);
                case PassiveTrigger.AllyAura:
                    return BuildAllyAuraSentence(def);
                default:
                    // 未知 trigger（枚举闭集，实际不可达）：按常驻列表渲，不编造触发条件。
                    return BuildPermanentSentence(def);
            }
        }

        // ---------------- 11 个 trigger 句式 ----------------

        private static string BuildPermanentSentence(SkillDefV3 def)
        {
            PassiveItemList items = CollectPassiveItems(def, ListOptions(def));
            return ComposeSentence(def, PassivePermanentPrefix, items, null, 0f);
        }

        /// <summary>状态型条件（脱战）：条件成立期间持续生效，不是时效包 ⇒ 无时长句。</summary>
        private static string BuildStateSentence(SkillDefV3 def, string lead)
        {
            PassiveItemList items = CollectPassiveItems(def, ListOptions(def));
            return ComposeSentence(def, lead, items, null, 0f);
        }

        private static string BuildHpBelowSentence(SkillDefV3 def)
        {
            PassiveItemList items = CollectPassiveItems(def, ListOptions(def));
            float hpPct = ConditionNum(def, "hp_pct");
            string lead = hpPct > 0f
                ? "生命低于 " + FmtNum(hpPct) + "% 时："
                : "生命低于阈值时：";
            return ComposeSentence(def, lead, items, null, 0f);
        }

        private static string BuildEventSentence(SkillDefV3 def, string lead)
        {
            var options = ListOptions(def);
            options.SkipNegativeMove = true;   // on_kill/on_block/on_dodge 的时效包都 skipNegativeMove
            PassiveItemList items = CollectPassiveItems(def, options);
            return ComposeSentence(def, lead, items, null, ResolveEventDuration(def));
        }

        /// <summary>
        /// 真身联动：平时常驻一批小额加成 + 真身期间同一批全额翻倍 + 以 radius 为界脉冲领域。
        /// `condition.duration` 是**领域脉冲间隔**（缺省 0 = 持续领域，引擎 BuildTrueBodyAura 同口径），
        /// 不是时效 buff 时长 ⇒ 不渲「效果持续 N 秒」。
        /// </summary>
        private static string BuildTrueBodySentence(SkillDefV3 def)
        {
            PassiveItemList items = CollectPassiveItems(def, ListOptions(def));
            float radius = ConditionNum(def, "radius");
            if (radius <= 0f) radius = PassiveEngineRules.DefaultAuraRadius;
            float pulse = ConditionNum(def, "duration");

            var sb = new StringBuilder();
            if (items.Items.Count > 0)
            {
                sb.Append("平时常驻 ");
                AppendJoined(sb, items.Items);
                sb.Append("；真身开启期间同一批加成全额翻倍，以 ");
            }
            else
            {
                sb.Append("真身开启期间以 ");
            }
            sb.Append(FmtNum(radius)).Append(" 米为界");
            if (pulse > 0f)
            {
                sb.Append("每 ").Append(FmtNum(pulse)).Append(" 秒脉冲一次领域。");
            }
            else
            {
                sb.Append("持续展开领域。");
            }
            AppendScopeSentence(sb, def);
            return sb.ToString();
        }

        private static string BuildBackstabSentence(SkillDefV3 def)
        {
            float explicitDur = ConditionNum(def, "duration");
            var options = ListOptions(def);
            // duration>0 ⇒ 全槽时效包；duration<=0 ⇒ 只有五槽作「该次背击掷骰加成」，其余槽完全不生效。
            options.BackstabRollSlotsOnly = explicitDur <= 0f;
            PassiveItemList items = CollectPassiveItems(def, options);
            string lead = explicitDur <= 0f
                ? PassiveBackstabPrefix + PassiveBackstabRollLead
                : PassiveBackstabPrefix;
            return ComposeSentence(def, lead, items, null, explicitDur > 0f ? explicitDur : 0f);
        }

        private static string BuildOnHitSentence(SkillDefV3 def)
        {
            float explicitDur = ConditionNum(def, "duration");
            var options = ListOptions(def);
            options.SkipNegativeMove = true;
            float spirit = EffectValue(def, "spirit_regen");
            options.SkipSpiritRegen = spirit != 0f;
            options.LifestealInstant = explicitDur <= 0f;
            PassiveItemList items = CollectPassiveItems(def, options);

            var extra = new List<string>();
            // ① 命中回魂：spirit_regen 在 on_hit 被引擎改写成「每次命中回 N 点」（直加、不落账、非 /秒）。
            if (spirit != 0f) extra.Add("每次命中回复 " + FmtNum(spirit) + " 点魂力");
            // ② 对敌减速：唯一对敌槽（引擎 ApplySlow），时长取 condition.duration，缺省 4 秒；
            //    未写该槽但 condition.tag=slow 的旧行仍走 35% 缺省档。
            float slowDur = explicitDur > 0f ? explicitDur : PassiveEventDefaultSeconds;
            float slow = EffectValue(def, "hit_slow_pct");
            if (slow != 0f)
            {
                extra.Add("使目标移动速度-" + FmtNum(Math.Abs(slow)) + "%（持续 " + FmtNum(slowDur) + " 秒）");
            }
            else if (IsTagSlow(def))
            {
                extra.Add("使目标移动速度-" + FmtNum(PassiveTagSlowPct) + "%（持续 " + FmtNum(slowDur) + " 秒）");
            }
            return ComposeSentence(def, PassiveOnHitPrefix, items, extra, ResolveEventDuration(def));
        }

        private static string BuildOnHitTakenSentence(SkillDefV3 def)
        {
            var options = ListOptions(def);
            options.SkipDamagePct = true;   // damage_pct 在受击侧被改写成反伤（入账本时 skipDamagePct）
            PassiveItemList items = CollectPassiveItems(def, options);

            var extra = new List<string>();
            float reflect = EffectValue(def, "damage_pct") + EffectValue(def, "attack_pct");
            // 反伤只对近战命中生效（宿主 TriggerReflectOnHitTaken 对 m_ranged 早退），且与 buff 反伤合计封顶 100%。
            if (reflect != 0f) extra.Add("反射 " + FmtNum(reflect) + "% 伤害（仅近战）");
            return ComposeSentence(def, PassiveOnHitTakenPrefix, items, extra, ResolveEventDuration(def));
        }

        private static string BuildAllyAuraSentence(SkillDefV3 def)
        {
            PassiveItemList items = CollectPassiveItems(def, ListOptions(def));
            float radius = ConditionNum(def, "radius");
            if (radius <= 0f) radius = PassiveEngineRules.DefaultAuraRadius;
            string includeRaw = Get(def.PassiveCondition, AuraPulseRules.IncludeSelfKey);
            bool includeSelf = !(HasNum(includeRaw) && ParseNum(includeRaw) == 0f);
            string lead = "为 " + FmtNum(radius) + " 米内队友" + (includeSelf ? "（含自身）" : "") + "提供：";
            // 光环是「范围内持续提供」，脉冲周期是实现细节（讲结果不讲实现）⇒ 不渲时长。
            return ComposeSentence(def, lead, items, null, 0f);
        }

        // ---------------- 列表 / 句式拼装 ----------------

        private static PassiveListOptions ListOptions(SkillDefV3 def)
        {
            return new PassiveListOptions
            {
                ResistCap = PassiveEngineRules.ResolveResistCapPct(def.WuhunId),
                ExcludeScopeModifierSlots = HasScopeSentence(def),
            };
        }

        /// <summary>事件包真实时长：显式 <c>condition.duration</c> 优先，否则按 trigger 取宿主回落值。</summary>
        private static float ResolveEventDuration(SkillDefV3 def)
        {
            float explicitDur = ConditionNum(def, "duration");
            if (explicitDur > 0f) return explicitDur;
            return def.PassiveTrigger == PassiveTrigger.OnHitTaken
                ? PassiveOnHitTakenDefaultSeconds
                : PassiveEventDefaultSeconds;
        }

        /// <summary>
        /// 收集该定义要渲成「标签+值+单位」列表的效果键。
        /// 剔除规则全部对应引擎真实消费面（禁假话）：scope 修饰槽（走出 scope 句）、对敌槽（只 on_hit）、
        /// 被改写的槽（反伤/回魂）、背击非五槽、引擎跳过的负向移速。
        /// </summary>
        private static PassiveItemList CollectPassiveItems(SkillDefV3 def, PassiveListOptions options)
        {
            var list = new PassiveItemList();
            int keyCount = def.PassiveEffects == null ? 0 : def.PassiveEffects.Count;
            IReadOnlyList<string> keys = SkillParamRules.EffectKeys;
            for (int i = 0; i < keys.Count; i++)
            {
                string wire = keys[i];
                string raw = Get(def.PassiveEffects, wire);
                if (!HasNum(raw)) continue;
                float value = ParseNum(raw);
                if (value == 0f) continue;   // 0 不是合法效果值（负值合法、0 非法）：无可述
                PassiveSlot slot;
                if (!PassiveSlotKeys.TryResolve(wire, out slot)) continue;

                if (options.ExcludeScopeModifierSlots && PassiveSlotKeys.IsScopeModifierSlot(slot)) continue;
                if (options.BackstabRollSlotsOnly && !IsBackstabRollSlot(slot)) continue;
                if (options.SkipDamagePct && slot == PassiveSlot.DamagePct) continue;
                if (options.SkipSpiritRegen && slot == PassiveSlot.SpiritRegen) continue;
                // 对敌槽（命中减速）只在 on_hit 有引擎消费：其他 trigger 一律不进列表（由 on_hit 句单独渲）。
                if (slot == PassiveSlot.HitSlowPct) continue;
                if (options.SkipNegativeMove && slot == PassiveSlot.MoveSpeedPct && value < 0f) continue;

                string item = PassiveItem(wire, slot, value, options.ResistCap, keyCount);
                if (slot == PassiveSlot.ShieldHp)
                {
                    // 盾走独立 ApplyShield（不入时效增益包）⇒ 时长单独标注，不计入时效句。
                    list.Items.Add(item + ShieldDurationNote(def));
                    continue;
                }
                if (options.LifestealInstant && slot == PassiveSlot.LifestealPct)
                {
                    list.Items.Add(item + PassiveLifestealInstantNote);
                    continue;
                }
                list.TimedCount++;
                list.Items.Add(item);
            }
            return list;
        }

        /// <summary>
        /// 单个效果的「标签+符号+数值+单位+超帽提示」。
        /// <para><c>keyCount</c> = 本定义 <c>passive_effects</c> 的行数（写侧帽要按它乘键数系数 f(n)）。</para>
        /// </summary>
        private static string PassiveItem(string wire, PassiveSlot slot, float value, float resistCap, int keyCount)
        {
            var sb = new StringBuilder();
            // 36 键中文走 ParamKey 单源：default 回落 Stat，并在 hit_slow_pct 上显式中文化。
            sb.Append(SkillForgeFieldLabels.ParamKey(wire));
            sb.Append(value >= 0f ? "+" : "");
            sb.Append(FmtNum(value));
            sb.Append(PassiveSlotKeys.UnitSuffixLabel(slot));
            if (OverCap(slot, value, resistCap, keyCount)) sb.Append(PassiveOverCapHint);
            return sb.ToString();
        }

        /// <summary>
        /// 护盾时长注记：盾独立于时效增益包（<c>ApplyShield</c>），时长口径按 trigger 分别是
        /// on_hit 4s / on_hit_taken 5s / hp_below 8s（并 15 秒内不重复上盾）/ 其余 4s；
        /// 背击无 duration 时引擎只给 <c>Mathf.Max(0.5f, 0)</c> = 0.5 秒。
        /// </summary>
        private static string ShieldDurationNote(SkillDefV3 def)
        {
            float explicitDur = ConditionNum(def, "duration");
            if (def.PassiveTrigger == PassiveTrigger.HpBelow)
            {
                float dur = explicitDur > 0f ? explicitDur : PassiveHpBelowShieldSeconds;
                return "（护盾持续 " + FmtNum(dur) + " 秒，" + FmtNum(PassiveHpBelowShieldReapplySeconds) + " 秒内不重复上盾）";
            }
            float real = explicitDur > 0f ? explicitDur : ResolveEventDuration(def);   // 受击侧缺省 5s，其余事件 4s
            if (real < PassiveShieldFloorSeconds) real = PassiveShieldFloorSeconds;    // DdBuffs.ApplyShield 的下限
            return "（护盾持续 " + FmtNum(real) + " 秒）";
        }

        /// <summary>句式 = 引导句 + 分项列表 + 句号；再接时效句（仅真有时效项）/ 几率句 / ICD 句 / scope 句。</summary>
        private static string ComposeSentence(
            SkillDefV3 def, string lead, PassiveItemList items, List<string> extraParts, float timedSeconds)
        {
            var parts = new List<string>();
            if (extraParts != null) parts.AddRange(extraParts);
            parts.AddRange(items.Items);

            var sb = new StringBuilder();
            if (parts.Count > 0)
            {
                sb.Append(lead);
                AppendJoined(sb, parts);
                sb.Append('。');
            }
            AppendPassiveTail(sb, def, timedSeconds, items.TimedCount);
            AppendScopeSentence(sb, def);
            return sb.ToString();
        }

        private static void AppendJoined(StringBuilder sb, List<string> parts)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(parts[i]);
            }
        }

        /// <summary>
        /// 时效语义（R9）：事件包缺省 4s / 受击 5s，工坊无 duration 编辑面 ⇒ 新建事件被动必走缺省，
        /// 不写出来就会让读者以为「常驻」（假话）。只在**真有时效项**时才渲（全瞬发/对敌/护盾/状态型不渲）。
        /// 几率/ICD 只在本路径真消费时渲（IsChanceConsumed / SupportsIcd），避免 chance_unused / icd 假话。
        /// </summary>
        private static void AppendPassiveTail(StringBuilder sb, SkillDefV3 def, float timedSeconds, int timedCount)
        {
            if (timedCount > 0 && timedSeconds > 0f)
            {
                sb.Append("效果持续 ").Append(FmtNum(timedSeconds)).Append(" 秒。");
            }
            if (PassiveDefParamRules.IsChanceConsumed(def.PassiveMode, def.PassiveTrigger))
            {
                float chancePct = PassiveRowShape.ChancePct(def.PassiveChance);
                if (chancePct < 100f)
                {
                    sb.Append("触发几率 ").Append(FmtNum(chancePct)).Append("%。");
                }
            }
            if (def.PassiveIcd > 0f && PassiveEventGateRules.SupportsIcd(def.PassiveTrigger))
            {
                sb.Append("内置冷却 ").Append(FmtNum(def.PassiveIcd)).Append(" 秒。");
            }
        }

        // ---------------- scope_tag 流派修饰（C1 核心） ----------------

        /// <summary>
        /// 该定义的 `scope_tag` 是否会真的生效：标签合法 + 至少写了一个修饰槽（权重>0 的必要条件）。
        /// 引擎侧权重 = damage(+attack) + stagger + knockback 三槽之和，四键全缺 ⇒ 权重恒 0 ⇒ 标签白写。
        /// </summary>
        private static bool HasScopeSentence(SkillDefV3 def)
        {
            string tag = PassiveScopeTags.Normalize(def.ScopeTag);
            if (tag.Length == 0 || !PassiveScopeTags.IsKnown(tag)) return false;
            return PassiveDefParamRules.HasScopeModifierSlot(def.PassiveEffects);
        }

        /// <summary>
        /// scope 通道分派（**镜像引擎** <c>PassiveEngine.EvaluateScopeModifier</c> 的全通道口径）：
        /// <c>aoe</c> 标签 ⇒ 全部重量进范围；否则 <c>stagger_pct</c> 单独进削韧，余下重量按
        /// 「<c>control</c> 标签或含击退 ⇒ 控制时长，否则伤害」分派。
        /// <para>为什么不能照抄现役预览（<c>PassiveRuntime.FormatSkillPreview</c> 的 else-if）：那是**单通道**
        /// 且没有削韧分支，多通道行会漏渲；同时真身期 scope 权重恒 ×1（amplify 不翻倍），这里不乘任何倍率。</para>
        /// </summary>
        private static void AppendScopeSentence(StringBuilder sb, SkillDefV3 def)
        {
            if (!HasScopeSentence(def)) return;
            string tag = PassiveScopeTags.Normalize(def.ScopeTag);

            float damage = EffectValue(def, "damage_pct") + EffectValue(def, "attack_pct");   // 同槽相加（与引擎一致）
            float stagger = EffectValue(def, "stagger_pct");
            float knockback = EffectValue(def, "knockback_pct");
            float weight = damage + stagger + knockback;
            if (weight == 0f) return;

            var parts = new List<string>();
            if (PassiveScopeTags.IsRadiusTag(tag))
            {
                parts.Add("范围+" + FmtNum(weight) + "%");
            }
            else
            {
                if (stagger != 0f) parts.Add("削韧+" + FmtNum(stagger) + "%");
                float rest = weight - stagger;
                if (rest != 0f)
                {
                    parts.Add(PassiveScopeTags.IsControlTag(tag) || knockback != 0f
                        ? "控制时长+" + FmtNum(rest) + "%"
                        : "伤害+" + FmtNum(rest) + "%");
                }
            }
            if (parts.Count == 0) return;

            string label = SkillTableRules.ScopeLabel(tag);   // 流派中文单源（与工坊下拉同一套词）
            sb.Append("使用").Append(label);
            if (!label.EndsWith("系", StringComparison.Ordinal)) sb.Append('系');   // 「全系」不自叠
            sb.Append("魂技时：");
            AppendJoined(sb, parts);
            sb.Append('。');
        }

        // ---------------- 取值助手 ----------------

        private static float EffectValue(SkillDefV3 def, string wire)
        {
            string raw = Get(def.PassiveEffects, wire);
            return HasNum(raw) ? ParseNum(raw) : 0f;
        }

        private static float ConditionNum(SkillDefV3 def, string key)
        {
            string raw = Get(def.PassiveCondition, key);
            return HasNum(raw) ? ParseNum(raw) : 0f;
        }

        /// <summary>`condition.tag=slow`（仅 on_hit 消费）：未写 hit_slow_pct 时引擎用 35% 缺省档减速目标。</summary>
        private static bool IsTagSlow(SkillDefV3 def)
        {
            string tag = Get(def.PassiveCondition, "tag");
            return tag.Length > 0 && string.Equals(PassiveScopeTags.Normalize(tag), "slow", StringComparison.Ordinal);
        }

        /// <summary>背击无 duration 时仍生效的五槽（宿主 <c>EvaluateAndApplyBackstab</c> 的 BackstabRollBonus）。</summary>
        private static bool IsBackstabRollSlot(PassiveSlot slot)
        {
            return slot == PassiveSlot.DamagePct
                || slot == PassiveSlot.CritChancePct
                || slot == PassiveSlot.CritDamagePct
                || slot == PassiveSlot.StaggerPct
                || slot == PassiveSlot.KnockbackPct;
        }

        /// <summary>
        /// 单行值是否「超出上限」——**两层判据，命中只出一次提示**（文案逐字不变，R4 精确串锁存活）：
        /// <list type="number">
        /// <item>**运行期汇总帽层**（旧口径，原样保留）：7 个抗性槽 vs 武魂抗性帽 60/70、冷却 vs 50。
        ///   这一层管「叠加后会被削到多少」，抗性/冷却槽以它为准（值 60/50 这类「等于帽」不算超）。</item>
        /// <item>**写侧声明值帽层**（被动平衡批 2 扩到 27 个其余槽）：值超过 `基础帽 × f(行数)` 即「超出上限」。
        ///   这 27 槽没有运行期汇总帽，写侧帽就是它们的真实上限。</item>
        /// </list>
        /// <para>为什么抗性/冷却槽**不**并入写侧层：这两槽以运行期汇总帽为准（抗性 60/70、冷却 50；写侧 2026-12-25 → 百分比类 100 已不再比它窄），并进来会把
        /// 「刚好等于运行期帽、运行期真不削」的既有描述（res_all 60 / cooldown 50 一类）全部改口成「超出上限」，
        /// 与 R4 锁（四条精确串断言）以及「描述不冤枉人」的 UX 铁律冲突；写侧越帽在保存/入池时已被 lint 红拦下，
        /// 描述层不必再喊一次。两层同时命中时也只追加一次提示（单分支 return）。</para>
        /// </summary>
        private static bool OverCap(PassiveSlot slot, float value, float resistCapPct, int keyCount)
        {
            if (PassiveSlotKeys.IsResistSlot(slot)) return value > resistCapPct;
            if (slot == PassiveSlot.CooldownPct) return value > PassiveEngineRules.CooldownCapPct;
            // 键数夹取到 [1, MaxPassiveEffects] 再算帽：描述层必须能渲染**任何**内存态定义
            // （旧档 >3 行的存量被动会被解析层拒收，但工坊一打开仍要能显示它）⇒ 这里夹取而不是让 CountFactor 抛。
            int n = keyCount < 1 ? 1 : (keyCount > SkillParamRules.MaxPassiveEffects ? SkillParamRules.MaxPassiveEffects : keyCount);
            return Math.Abs(value) > PassiveSlotKeys.DeclaredCap(slot, n);
        }

        /// <summary>
        /// 描述是否跟随自动生成：desc_auto=true 时返回生成串；false（手改覆盖）时返回 display_desc。
        /// </summary>
        public static string Resolve(SkillDefV3 def)
        {
            if (def == null) return "";
            return def.DescAuto ? Generate(def) : def.DisplayDesc;
        }

        /// <summary>
        /// 改数描述跟随：desc_auto=true 时把 display_desc 回写为生成串并返回 true；
        /// desc_auto=false（手改覆盖）时不动，返回 false。编辑器每次改数后调用。
        /// </summary>
        public static bool RefreshIfAuto(SkillDefV3 def)
        {
            if (def == null || !def.DescAuto) return false;
            def.DisplayDesc = Generate(def);
            return true;
        }

        // ============================================================================================
        // 效果块描述（讲结果）
        // ============================================================================================

        private static string DescribePayload(SkillDefV3 def, SkillDefPayloadV3 p)
        {
            if (p == null) return "";
            switch (p.Kind)
            {
                case SkillPayloadKind.Damage:
                    return DescribeDamage(p, false);
                case SkillPayloadKind.Dot:
                    return DescribeDot(p);
                case SkillPayloadKind.HealResource:
                    return DescribeHeal(def, p);
                case SkillPayloadKind.ApplyBuff:
                    return DescribeBuff(def, p);
                case SkillPayloadKind.ApplyDebuff:
                    return DescribeDebuff(p);
                case SkillPayloadKind.Cleanse:
                    {
                        // 描述补全批 C（§8 #24）：作用域词表单源 SkillForgeFieldLabels.CleanseScope
                        // （all/custom/vanilla/control/dot 五档）；词表外/空串原样回显不吞信息。
                        string scope = Get(p, "type");
                        string label = string.IsNullOrEmpty(scope) ? "" : SkillForgeFieldLabels.CleanseScope(scope);
                        return label.Length > 0 ? "清除" + label : "驱散目标负面状态";
                    }
                case SkillPayloadKind.BreakTerrain:
                    return DescribeBreakTerrain(p);
                case SkillPayloadKind.SetCooldownOrFlag:
                    return DescribeSetCooldown(p);
                case SkillPayloadKind.AllyDamageShare:
                    {
                        // 描述补全批 C（§8 #29）：ratio/radius/duration 三个键都在载荷上
                        // （AllyDamageShareRuntime 半径链 payload→targeting→delivery、duration 链取 payload）。
                        string ratio = Get(p, "ratio");
                        string radius = Get(p, "radius");
                        string duration = Get(p, "duration");
                        var sbA = new StringBuilder("与友军分摊所受伤害");
                        var partsA = new List<string>();
                        if (HasNum(ratio) && ParseNum(ratio) > 0f)
                            partsA.Add("把所受伤害的 " + FmtNum(ParseNum(ratio) * 100f) + "%");
                        if (HasNum(radius) && ParseNum(radius) > 0f)
                        {
                            // P3 §4.1（裁决③方案甲）：与 heal 同一单源判据——目标层已说同一个友军半径圈 ⇒
                            // 这里只说「分摊给友军」，半径不重复（异值 / empower / 单向瞄准照旧各说各的）。
                            partsA.Add(TryGetAllyGeometryRadius(def, p, out _)
                                ? "分摊给友军"
                                : "分摊给 " + FmtNum(ParseNum(radius)) + " 米内的友军");
                        }
                        if (HasNum(duration) && ParseNum(duration) > 0f)
                            partsA.Add("持续 " + FmtNum(ParseNum(duration)) + " 秒");
                        if (partsA.Count > 0) sbA.Append("：").Append(string.Join("，", partsA));
                        return sbA.ToString();
                    }
                case SkillPayloadKind.Summon:
                    return DescribeSummon(p);
                // 积分-d 单 1b（§4）：B 赋能描述覆盖面 —— 赋能效果块被适配器搬进
                // `empower.attack_payload`，而这里原来缺 5 支（default 返回空串）⇒
                // 于是 95 条 desc_auto 赋能行的生成串只写「附带效果」而不说到底是什么效果。
                case SkillPayloadKind.LaunchProjectile:
                    return DescribeLaunch(p);
                case SkillPayloadKind.DamageRedirect:
                    return DescribeDamageRedirect(p);
                case SkillPayloadKind.TeleportTargets:
                    return DescribeTeleportTargets(p);
                case SkillPayloadKind.AirJump:
                    return DescribeAirJump(p);
                case SkillPayloadKind.FootPlatform:
                    return DescribeFootPlatform(p);
                default:
                    return "";
            }
        }

        private static string DescribeDamage(SkillDefPayloadV3 p, bool isDot)
        {
            string scale = Get(p, "scale");
            string type = Get(p, "type");
            // v3.2 第 2 步：`base` 属性源人话（「护甲 × 3」）；缺省 power → false → 旧「× 武器伤害」文案零变化。
            string statBaseLabel;
            bool hasStatBase = TryGetStatBaseLabel(p, out statBaseLabel);

            var sb = new StringBuilder();
            if (isDot)
            {
                // dot：周期伤害，讲"每几秒多少伤害持续多久"。
                // 时长/间隔/倍率走运行期同一份解析（SkillPayloadScaleRules）：≤0/未写不编「0 秒」「0×」，
                // 而是按运行期实际生效值渲染（duration 缺省 4 秒 / interval 缺省 1 秒且下限 0.2 / scale 缺省 0.35）。
                float interval = SkillPayloadScaleRules.EffectiveDotInterval(ParseNum(Get(p, "interval")));
                float duration = SkillPayloadScaleRules.EffectiveDotDuration(ParseNum(Get(p, "duration")));
                sb.Append(TypeLabel(type)).Append("持续伤害");
                sb.Append(" 每 ").Append(FmtNum(interval)).Append(" 秒造成 ");
                sb.Append(hasStatBase
                    ? statBaseLabel + " × " + ScaleNum(scale, SkillPayloadScaleRules.DefaultDotTickScale) + " 伤害"
                    : ScalePct(scale, SkillPayloadScaleRules.DefaultDotTickScale) + " 武器伤害");
                sb.Append("，持续 ").Append(FmtNum(duration)).Append(" 秒");
                AppendWet(sb, type);
                AppendHitExtras(sb, p);
                return sb.ToString();
            }

            // 描述补全批 B（§5 #26，真源高危）：`composition` 在场时**主类型句必须整段换掉**——
            // W10_A09a 写的是 fire@0.25+frost@0.25+lightning@0.25+poison@0.25（四元素各 25%），
            // 旧渲染只读 `type=fire` 就印「（火焰）（对潮湿目标减半）」= 假话。
            // 单源 = SkillDamageComposition.TryParse（纯解析，plan 编译器 TryReadComposition 同源）；
            // **禁 DamageCompositionOf**（它吃 SkillPrimitivePlan 编译产物，描述层拿不到，硬接就会诱使描述层编译 plan）。
            string compositionRaw = Get(p, "composition");
            if (compositionRaw.Length > 0 && TryAppendComposition(sb, compositionRaw, scale, hasStatBase, statBaseLabel)) return WithHitExtras(sb, p);

            if (hasStatBase)
            {
                sb.Append("造成 ").Append(statBaseLabel).Append(" × ").Append(ScaleNum(scale)).Append(" 伤害");
            }
            else
            {
                sb.Append("造成 ").Append(ScalePct(scale)).Append(" 武器伤害");
            }
            if (type.Length > 0) sb.Append("（").Append(TypeLabel(type)).Append("）");
            AppendWet(sb, type);
            AppendHitExtras(sb, p);
            return sb.ToString();
        }

        /// <summary>
        /// 命中附加维度（§5 #4/#19/#27）：`stagger` 倍率 / `knockback` 倍率 / `flat` 固定伤害。
        ///
        /// <para><b>削韧是倍率不是点数</b>：运行期 `SkillPayloadExecutor` 写
        /// `m_staggerMultiplier = StaggerMul × ctx.StaggerMultiplier`（值域实证 2×39 / 3×2）⇒
        /// 「削韧 ×N」。`stagger=1` 等于不改变（×1），不渲染避免噪声；被动/点数额度通道另有键，禁混写。</para>
        /// <para><b>击退也是倍率</b>：`m_pushForce = knockback × <see cref="SkillV2Enums.KnockbackMetersPerMul"/>(10)`；
        /// 即使写 1 也是**显式覆盖原版推力**（非中性哨兵）⇒ 在场即渲染。</para>
        /// <para>legacy 退役批·R3b：`flat` 定值伤害通道已删（W08_A01a/b 由 R1b 折进 scale），
        /// 本段不再渲染「额外固定伤害」。</para>
        /// </summary>
        private static void AppendHitExtras(StringBuilder sb, SkillDefPayloadV3 p)
        {
            string stagger = Get(p, "stagger");
            if (HasNum(stagger) && ParseNum(stagger) > 1f)
                sb.Append("，削韧 ×").Append(FmtNum(ParseNum(stagger)));
            string knockback = Get(p, "knockback");
            if (HasNum(knockback) && ParseNum(knockback) > 0f)
                sb.Append("，击退 ×").Append(FmtNum(ParseNum(knockback)));
        }

        private static string WithHitExtras(StringBuilder sb, SkillDefPayloadV3 p)
        {
            AppendHitExtras(sb, p);
            return sb.ToString();
        }

        /// <summary>
        /// 复合伤害组成句（§5 #26）：`composition` 在场 ⇒ 整句替换成「各元素 + 归一化占比」，
        /// 逐段接潮湿注记（复用 <see cref="AppendWetType"/> 单源）。
        /// <para>解析失败（脏数据）⇒ 返回 false 交回旧单类型渲染：描述层不编造也不崩，
        /// 非法组成由语法层/lint 报错（与运行时「编译不过就不发」同一道门）。</para>
        /// </summary>
        private static bool TryAppendComposition(StringBuilder sb, string raw, string scale, bool hasStatBase, string statBaseLabel)
        {
            SkillDamageComposition composition;
            string error;
            if (!SkillDamageComposition.TryParse(raw, out composition, out error) || composition == null) return false;
            sb.Append("造成 ");
            if (hasStatBase) sb.Append(statBaseLabel).Append(" × ").Append(ScaleNum(scale)).Append(" 伤害");
            else sb.Append(ScalePct(scale)).Append(" 武器伤害");
            sb.Append("（");
            for (int i = 0; i < composition.Ratios.Count; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(TypeLabel(composition.Ratios[i].Type)).Append(" ")
                  .Append(FmtNum(composition.Ratios[i].Damage * 100f)).Append("%");
            }
            sb.Append("）");
            // 潮湿注记**零重复归并**（P3 §4.2 裁决④）：火族 + 冰霜/雷电族同场 ⇒ 归并成**一个**括号
            //「（对潮湿目标：火焰减半，冰霜、雷电 1.5 倍）」，成员按实际在场类型动态枚举（禁硬编码冰霜/雷电）；
            // 单规则组 ⇒ 保持 AppendWetType 原句（逐字不变）。效应词仍只来自 WetEffectToken 那一个 switch。
            var wetFireTypes = new List<string>();
            var wetColdTypes = new List<string>();
            for (int i = 0; i < composition.Ratios.Count; i++)
            {
                string rawType = composition.Ratios[i].Type;
                string partType = Norm(rawType);
                if (partType == "fire") AddDistinctType(wetFireTypes, rawType);
                else if (partType == "frost" || partType == "lightning") AddDistinctType(wetColdTypes, rawType);
            }
            if (wetFireTypes.Count > 0 && wetColdTypes.Count > 0)
            {
                sb.Append("（对潮湿目标：").Append(TypeLabels(wetFireTypes)).Append(WetEffectToken("fire"));
                sb.Append("，").Append(TypeLabels(wetColdTypes)).Append(WetEffectToken("frost")).Append("）");
            }
            else if (wetFireTypes.Count > 0) AppendWetType(sb, wetFireTypes[0]);
            else if (wetColdTypes.Count > 0) AppendWetType(sb, wetColdTypes[0]);
            return true;
        }

        private static string DescribeDot(SkillDefPayloadV3 p)
        {
            return DescribeDamage(p, true);
        }

        /// <summary>
        /// 09：召唤效果块的人话描述（讲结果：几只、怎么排、存多久、多大）。
        /// 缺省值与运行时单源一致（1 只 / single / 7 秒 / 1.0 倍），不另写一套默认值。
        /// </summary>
        private static string DescribeSummon(SkillDefPayloadV3 p)
        {
            // 单源 = 运行期 <see cref="SummonParams.TryParse"/>（ExecuteSummon 同一处解析）：
            // 非法输入（count≤0 / duration<0 / formation 词表外 / scale≤0）时解析失败且 out 停在 Default
            //（仅「unit 写了但写错」支保留其余键、回落幻影）= 运行期真实行为；数量/TTL/体型一律读 Effective* 钳后值。
            SummonParams summon;
            string parseError;
            SummonParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out summon, out parseError);

            var sb = new StringBuilder();
            bool hasUnit = summon.HasUnit;
            sb.Append("召唤 ").Append(summon.EffectiveCount.ToString(CultureInfo.InvariantCulture));
            sb.Append(hasUnit
                ? " 只真单位（" + SkillSummonUnitCatalog.AliasOf(summon.Unit) + "）"
                : " 只灵体");

            if (summon.EffectiveCount > 1 && summon.Formation != SkillFormationMode.Single)
            {
                sb.Append("，").Append(SkillFormationVocabulary.LabelOf(SkillFormationVocabulary.ToWire(summon.Formation))).Append("分布");
                string radius = Get(p, "radius");
                if (HasPositive(radius))
                {
                    sb.Append("（半径 ").Append(FmtNum(summon.EffectiveSpread)).Append(" 米）");
                }
            }

            float ttl = hasUnit ? summon.EffectiveLifetimeWorkshop : summon.EffectiveLifetime;
            sb.Append("，存续 ").Append(FmtNum(ttl)).Append(" 秒");

            // m13：真单位不消费 scale（缩放原版怪会破碰撞体与动画），所以也不在描述里讲体型
            if (!hasUnit)
            {
                float scale = summon.EffectiveScale;
                if (Math.Abs(scale - 1f) > 0.001f)
                {
                    sb.Append("，体型 ").Append(FmtNum(scale)).Append(" 倍");
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 1b（§4；S5a 恢复）：发射投射物载荷（**包括赋能 `attack_payload` 里的 launch 块**）。
        /// 伤害部分复用 <see cref="DescribeDamage(SkillDefPayloadV3, bool)"/>（与主载荷同一份句式，禁两句漂移）；
        /// 载体参数 `speed` / `pierce` 就在本块 params 里（`ReverseLaunch` 写入），能读到就讲。
        /// </summary>
        private static string DescribeLaunch(SkillDefPayloadV3 p)
        {
            // 单源 = 运行期 <see cref="SkillLaunchParams.Parse"/>（SkillLaunchProjectileRuntime 同一处解析）：
            // 脏值（NaN/负值/闭集外枚举/非 0-1 pierce/非整数 count）⇒ 运行期整块拒发射 ⇒ 描述不出句；
            // 速度走钳后值（[1, 60]），不在描述里回显越界/负值原样。
            SkillLaunchParams launch = SkillLaunchParams.Parse(p.Params);
            if (launch.Dirty) return "";
            var sb = new StringBuilder("发射投射物");
            string damage = DescribeDamage(p, false);
            if (damage.Length > 0) sb.Append("，").Append(damage);
            string speed = Get(p, SkillLaunchParams.SpeedKey);
            if (HasNum(speed)) sb.Append("，飞行速度 ").Append(FmtNum(launch.Speed));
            string pierce = Get(p, SkillLaunchParams.PierceKey);
            if (string.Equals(pierce, "1", StringComparison.Ordinal))
            {
                sb.Append("，可穿透目标");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 1b（§4）：伤害转移 / 转嫁（`redirect_mode` 两值闭集：分给敌人 / 转给己方建筑）。
        /// `ratio` 是**转出比例**（上钳 0.9，留 10% 自身伤害），`self_take_pct` 只在转建筑支消费。
        /// 模式非法时不猜方向（落错方向会把「打怪」说成「拆家」），只说「转嫁给附近目标」。
        /// </summary>
        private static string DescribeDamageRedirect(SkillDefPayloadV3 p)
        {
            // 单源 = 运行期 <see cref="RedirectParams.TryParse"/>（ExecuteDamageRedirect 同一处解析）：
            // 解析失败（缺/非法 redirect_mode、非数字）⇒ 运行期不登记档案、本块零效果 ⇒ 描述不出句；
            // Ratio/RadiusMeters/Count/SelfTakePct 全部读钳后生效值（缺省 0.5 / 8 米 / 2 / 0）。
            RedirectParams parsed;
            string parseError;
            if (!RedirectParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out parsed, out parseError)) return "";
            if (parsed.Ratio <= 0f) return "不转移受到的伤害";

            bool toBuildings = parsed.Aim == RedirectAim.ToBuildings;
            var sb = new StringBuilder("把受到的伤害");
            sb.Append("转移 ").Append(FmtNum(parsed.Ratio * 100f)).Append("%");
            sb.Append("，").Append(toBuildings ? "转嫁给" : "分给");
            sb.Append("半径 ").Append(FmtNum(parsed.RadiusMeters)).Append(" 米内、至多 ")
              .Append(parsed.Count.ToString(CultureInfo.InvariantCulture)).Append(" 个")
              .Append(toBuildings ? "己方建筑" : "敌人");
            if (toBuildings)
            {
                sb.Append("（自身仍承受 ").Append(FmtNum(parsed.SelfTakePct * 100f)).Append("%）");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 1b（§4）：把范围内目标传送走。`destination_mode` 四态词表里只分两族说人话（近点 / 地图标记点），
        /// 词表外不猜（不写「传送到 X」以免读出一个不存在的落点）。
        /// </summary>
        private static string DescribeTeleportTargets(SkillDefPayloadV3 p)
        {
            // 单源 = 运行期 <see cref="SkillDisplacementRules.TryResolveTeleportDestinationMode"/>：
            // 缺/非法目的地 ⇒ 运行期报无效参数并整块放弃（谁都不传送）⇒ 描述不出句；
            // count/radius 只认正数（≤0 是未声明语义，回显 0/-5 就是假话）。
            SkillDestinationMode destMode;
            string modeError;
            if (!SkillDisplacementRules.TryResolveTeleportDestinationMode(
                    Get(p, "destination_mode"), out destMode, out modeError)) return "";

            var sb = new StringBuilder("把范围内");
            string count = Get(p, "count");
            if (HasPositive(count)) sb.Append("至多 ").Append(FmtNum(ParseNum(count))).Append(" 个");
            sb.Append("目标传送走");
            string radius = Get(p, "radius");
            if (HasPositive(radius)) sb.Append("（半径 ").Append(FmtNum(ParseNum(radius))).Append(" 米）");
            if (destMode == SkillDestinationMode.ToMarkedPoint) sb.Append("到地图标记点");
            else sb.Append("到身边落点");
            return sb.ToString();
        }

        /// <summary>1b（§4）：空中多段跳（QoL）——段数与每段魂力都在载荷 params 里。</summary>
        private static string DescribeAirJump(SkillDefPayloadV3 p)
        {
            // 单源 = AirJumpRules（AirJumpPayload.Resolve 同一套归一）：段数缺省/≤0 ⇒ DefaultCount=2、越界钳 1~5；
            // 魂力缺省 ⇒ DefaultSpiritCost=20、负值 ⇒ 0（免费）；0 不渲「每段消耗 0 魂力」。
            string countRaw = Get(p, AirJumpRules.CountKey);
            int rawCount = 0;
            if (!string.IsNullOrEmpty(countRaw))
            {
                int.TryParse(countRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rawCount);
            }
            int count = AirJumpRules.EffectiveCount(rawCount);
            var sb = new StringBuilder("空中可再跳 ");
            sb.Append(count.ToString(CultureInfo.InvariantCulture)).Append(" 段");
            string spiritRaw = Get(p, AirJumpRules.SpiritKey);
            float rawSpirit = HasNum(spiritRaw) ? ParseNum(spiritRaw) : AirJumpRules.DefaultSpiritCost;
            float cost = AirJumpRules.EffectiveSpiritCost(rawSpirit);
            if (cost > 0f) sb.Append("，每段消耗 ").Append(FmtNum(cost)).Append(" 魂力");
            return sb.ToString();
        }

        /// <summary>1b（§4）：踏空平台（`platform_mode`：空中漫步 / 水上行走）。</summary>
        private static string DescribeFootPlatform(SkillDefPayloadV3 p)
        {
            string mode = Get(p, FootPlatformRules.ModeKey);
            if (string.Equals(mode, FootPlatformRules.WaterWire, StringComparison.OrdinalIgnoreCase))
                return "脚下生成水面平台（水上行走）";
            if (string.Equals(mode, FootPlatformRules.AirWire, StringComparison.OrdinalIgnoreCase))
                return "脚下生成透明平台（空中漫步）";
            return "脚下生成可站立平台";
        }

        /// <summary>
        /// 破坏地形句（§8 #28）：`break_terrain.mask/radius/type`。
        /// <para>掩码判据单源 <see cref="SkillTerrainMaskRules"/>（类目枚举 + 位测试 Allows + 顺序 Names），
        /// 中文标签走 <see cref="SkillForgeFieldLabels.TerrainCategory"/>；**禁裸数字**（12 这种位掩码对玩家无意义）。</para>
        /// </summary>
        private static string DescribeBreakTerrain(SkillDefPayloadV3 p)
        {
            string maskRaw = Get(p, "mask");
            string radius = Get(p, "radius");
            var sbT = new StringBuilder("破坏");
            if (HasNum(radius) && ParseNum(radius) > 0f)
                sbT.Append(" ").Append(FmtNum(ParseNum(radius))).Append(" 米内的");
            SkillTerrainMask mask;
            if (!string.IsNullOrEmpty(maskRaw) && SkillTerrainMaskRules.TryParse(maskRaw, out mask)
                && mask != SkillTerrainMask.None && mask != SkillTerrainMask.All)
            {
                var names = new List<string>();
                IReadOnlyList<string> vocab = SkillTerrainMaskRules.Names;
                for (int i = 0; i < vocab.Count; i++)
                {
                    SkillTerrainMask category;
                    if (!SkillTerrainMaskRules.TryParse(vocab[i], out category)) continue;
                    if (category == SkillTerrainMask.All || category == SkillTerrainMask.None) continue;
                    if (!SkillTerrainMaskRules.Allows(mask, category)) continue;
                    names.Add(SkillForgeFieldLabels.TerrainCategory(vocab[i]));
                }
                if (names.Count > 0) sbT.Append(string.Join("、", names));
                else sbT.Append("地形与树木");
            }
            else sbT.Append("地形与树木");
            return sbT.ToString();
        }

        private static string DescribeHeal(SkillDefV3 def, SkillDefPayloadV3 p)
        {
            string resource = Get(p, "resource");
            string amount = Get(p, "amount");
            string label = ResourceLabel(resource);
            // 描述补全批 C（§8 #25）：heal_resource.radius = 只对半径内友军生效
            //（运行期 ExecuteHealResource → ResolveFriendlyPlayers(p.Radius)）⇒ W10_A07a「8 米」。
            string radius = Get(p, "radius");
            // P3 §4.1（裁决③方案甲）：目标层已经说过同一个友军半径圈 ⇒ 本句只留「给友军」，半径不重复。
            // 三条闸（见 TryGetAllyGeometryRadius）：delivery 非 empower/persistent_zone、目标层确为友军半径圈、
            // 且 `target_params.radius == payload.radius`（异值如 15 米圈内 4 米 payload 照旧各说各的）。
            string scope = "";
            if (HasNum(radius) && ParseNum(radius) > 0f)
            {
                scope = TryGetAllyGeometryRadius(def, p, out _)
                    ? "给友军"
                    : "（" + FmtNum(ParseNum(radius)) + " 米内的友军）";
            }
            else if (TryGetAllyCircleRadius(def, out _))
            {
                // legacy 退役批·R3c（残债清账）：payload `radius` 键已按单宿归搬进 `target_params.radius`
                // （R1b §4.2）⇒ 上面「同值才抑」的触发键消失，heal 句会退化成「回复 N 生命」并丢掉友军事实
                // （W10_A07a / W17_A06a 实测）。目标层确为友军半径圈时补回「给友军」——半径事实仍由目标层
                // 那一句独担（同一单源判据 <see cref="TryGetAllyCircleRadius"/>，禁第二份条件）。
                scope = "给友军";
            }
            // 运行期 amount ≤0 不参与结算（另有 20%/20/25 隐性兜底）；≤0 不印「回复 0/-5」。
            if (HasPositive(amount)) return "回复 " + FmtNum(ParseNum(amount)) + " " + label + scope;
            return "回复" + label + scope;
        }

        private static string DescribeBuff(SkillDefV3 def, SkillDefPayloadV3 p)
        {
            string stat = Get(p, "stat");
            string value = Get(p, "value");
            string duration = Get(p, "duration");
            string normStat = Norm(stat);
            // 积分-d 单 1a（R6）：parry **整句替换**通用「弹反 +1，持续 8 秒」前缀。
            // 通用写法对弹反是零信息（玩家看不到「必弹反 / 不限次数 / 伤害归零」），也不能
            // 先写一遍再追加（会得到「弹反 +1；格挡必弹反…」的冗余）⇒ 这里直接返回专文句。
            if (normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.Parry)))
            {
                return DescribeParryWindow(def, p, duration);
            }
            // 运行期 ExecuteApplyBuff：`val = Value != 0 ? Value : (stat==parry ? 1 : 10)` ⇒ 0/未写回落 10，
            // 不把回落前的 0 印成「+0%」（负值合法，如体力消耗 -90%，照原值渲染）。
            float rawBuffVal = ParseNum(value);
            float effectiveBuffVal = rawBuffVal != 0f ? rawBuffVal : 10f;
            var sb = new StringBuilder();
            sb.Append(StatLabel(stat));
            sb.Append(" ").Append(SignedPctOrValue(stat, effectiveBuffVal));
            // 描述补全批 B（§5 #3）：`stat2/value2` 是第二维属性（88 行真实分布：armor_flat39 /
            // attack_speed_pct36 / damage_pct2 / move_speed_pct2 / stamina_max2 / hp_max_flat2 /
            // damage_taken_pct2 / stamina_regen2 / block_value1）——旧文案只读 stat/value，玩家永远看不到第二维。
            // **转换行必须排除**：damage_convert 行 stat2=damage_convert_type 且 value2 是元素编码，
            // 通用渲染会说「转换元素 +2」假话（N1 勘误）。
            AppendSecondStat(sb, p);
            // 显式叠层上限（§5 #9）：max_stacks 缺省=1（Plan:2279），只有**显式在场**才说；
            // max_stacks 渲染跳过集（parry / death_ward / next_attack_pct）：death_ward / next_attack_pct 属
            // IsLegacyChargeStat 闭集（max_stacks = 次数源，由 charge 专文句承担）；parry 走 DescribeParryWindow
            // 专文句（DescribeBuff 开头的 parry 早退支，本分支防御性保留不可达）。
            // 本集合与 IsLegacyChargeStat 闭集（counter_attack / next_attack_pct / death_ward）不同，禁混称。
            AppendMaxStacks(sb, p, normStat);
            if (HasNum(duration))
            {
                // 显式写 ≤0 时运行期回落缺省（反应窗口同长或 10 秒）；不照原样印「持续 0 秒」。未写键保持旧文案（开关技缺省=跟随开关）。
                float seconds = ParseNum(duration);
                if (seconds <= 0f) seconds = EffectiveBuffDefaultDuration(def);
                sb.Append("，持续 ").Append(FmtNum(seconds)).Append(" 秒");
            }
            // 光环半径（§5 #16）：apply_buff.radius = 只对半径内友军生效（SHARED_WARCRY 10 米 / W10_A06a·A08a 8 米）。
            // 同半径去重（单源 TryGetAllyGeometryRadius，heal / ally_damage_share 同一判据）：目标层已印
            // 「影响以自身为中心、半径 N 米内的友军」且 N 与载荷半径同值 ⇒ 效果行不再重复该半径（友军语义由目标层承担）；
            // 异值（大圈包小光环）或目标层不是友军圈（SHARED_WARCRY：敌人减速圈 10 米 + 友军光环 10 米）仍两处分说。
            string auraRadius = Get(p, "radius");
            if (HasNum(auraRadius) && ParseNum(auraRadius) > 0f)
            {
                if (!TryGetAllyGeometryRadius(def, p, out _))
                    sb.Append("（半径 ").Append(FmtNum(ParseNum(auraRadius))).Append(" 米内友军生效）");
            }
            // 描述批：两族的「真正效果」藏在 apply_buff 的载荷参数里（都只在 apply_buff 上合法），
            // 通用三键（stat/value/duration）看不到它们 —— 不在这里补句，玩家就永远只能看到
            // 「死亡守护 +1」「受击免疫 +1」这种零信息量的一行（cwave-data-build-report §5 挂账 W1）。
            if (normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.DeathWard)))
            {
                sb.Append(DescribeDeathWardSave(p));
            }
            else if (normStat == Norm(BlinkOnHitRules.HitImmuneWireName))
            {
                sb.Append(DescribeBlinkOnHit(p));
            }
            else if (normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.DamageConvertPct)))
            {
                sb.Append(DescribeElementConvert(p));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 积分-d 单 1a（§3.3 / R6）：`apply_buff:stat=parry` 的专属描述支（**替换通用前缀，非追加**）。
        ///
        /// <para><b>两种形态按 `attack_charges` 分（R6：读 charges，禁钉死「下一次」）</b>：
        /// 次数型（如 W04_A07a charges=1）⇒「N 秒内前 K 次格挡必定弹反」；charges&gt;1 不能说「下一次」（会说谎）。
        /// duration-based（如 W18_A02a 无 charges）⇒「最长 N 秒内每次格挡必定弹反，不限次数」。
        /// 「开关可提前结束」依据 R1 实读：`SkillSystem.RemoveToggleOwnedState` 按 `skill:&lt;id&gt;:` 前缀清账本，
        /// 关闭开关/领域解散会提前撤掉 parry 条目。</para>
        /// <para><b>措辞与运行时对齐</b>：命中即 `return default(IncomingDamagePacket)`（该次伤害整份归零，
        /// 与减伤层无关）；非次数型条目不会被 `ConsumeCharge` 核销 ⇒ 真「不限次数」。</para>
        /// </summary>
        private static string DescribeParryWindow(SkillDefV3 def, SkillDefPayloadV3 p, string duration)
        {
            float seconds = 0f;
            if (HasNum(duration))
            {
                seconds = ParseNum(duration);
                if (seconds <= 0f) seconds = EffectiveBuffDefaultDuration(def);
            }
            string window = seconds > 0f ? "最长 " + FmtNum(seconds) + " 秒内" : "状态存在期间";
            int charges = ReadAttackCharges(p);
            if (charges > 0)
            {
                string span = seconds > 0f ? FmtNum(seconds) + " 秒内" : "持续时间内";
                string times = charges == 1 ? "下一次格挡" : "前 " + charges + " 次格挡";
                return "格挡必弹反：" + span + times + "必定弹反（该次伤害整份归零）";
            }
            return "格挡必弹反：" + window + "每次格挡必定弹反（该次伤害整份归零），不限次数；开关可提前结束";
        }

        /// <summary>
        /// apply_buff 显式 duration ≤0 时运行期 <c>ExecuteApplyBuff</c> 的回落时长：
        /// 反应投送且窗口 &gt;0 ⇒ 跟窗口同长；否则 <see cref="SkillEntityParamKeys.DefaultShieldDurationSeconds"/>（10 秒）。
        /// </summary>
        private static float EffectiveBuffDefaultDuration(SkillDefV3 def)
        {
            if (def != null && SkillReactiveRules.IsReactiveRow(def.Delivery, def.DeliveryParams))
            {
                string window = Get(def.DeliveryParams, "window");
                if (HasPositive(window)) return ParseNum(window);
            }
            return SkillEntityParamKeys.DefaultShieldDurationSeconds;
        }

        /// <summary>
        /// 第二维属性句（§5 #3，N1 勘误钉 stat2 口径）：`stat2/value2` 在场 ⇒ 追加「、<标签> <带符号值>」。
        /// <para>排除判据 = stat2 为 `damage_convert_type`（那 18 行的 value2 是元素编码，不是属性数值）。</para>
        /// <para>标签沿用 <see cref="StatLabel"/>（→ <see cref="SkillForgeFieldLabels.Stat"/> 回落链），不另写词表。</para>
        /// </summary>
        private static void AppendSecondStat(StringBuilder sb, SkillDefPayloadV3 p)
        {
            string stat2 = Norm(Get(p, "stat2"));
            string value2 = Get(p, "value2");
            if (stat2.Length == 0 || stat2 == "damage_convert_type") return;
            if (!HasNum(value2)) return;
            float v2 = ParseNum(value2);
            if (v2 == 0f) return;
            sb.Append("、").Append(StatLabel(stat2)).Append(" ").Append(SignedPctOrValue(stat2, v2));
        }

        /// <summary>
        /// 叠层上限句（§5 #9，N2 甲案）：`max_stacks` **显式在场**才说话——=1 ⇒「不叠加」；>1 ⇒「最多叠 N 层」；
        /// 缺键不渲（缺省 1 是运行期缺省值，不代表作者声明了叠层语义）。
        /// <para>max_stacks 渲染跳过集（parry / death_ward / next_attack_pct）：death_ward / next_attack_pct 属
        /// IsLegacyChargeStat 闭集（max_stacks = 次数源，由 charge 专文句承担）；parry 走 DescribeParryWindow
        /// 专文句（DescribeBuff 开头的 parry 早退支，本分支防御性保留不可达）。</para>
        /// <para>本集合与 IsLegacyChargeStat 闭集（counter_attack / next_attack_pct / death_ward）不同，禁混称。</para>
        /// </summary>
        private static void AppendMaxStacks(StringBuilder sb, SkillDefPayloadV3 p, string normStat)
        {
            string text = MaxStacksZh(p, normStat);
            if (text.Length > 0) sb.Append("（").Append(text).Append("）");
        }

        /// <summary>
        /// B21：叠层上限文字单源（与 <see cref="AppendMaxStacks"/> 同口径）：=1 ⇒「不叠加」；N&gt;1 ⇒「最多叠 N 层」；
        /// 缺键/非数/≤0/跳过集（parry / death_ward / next_attack_pct）⇒ ""。选技详情「层数」项直接转调（禁第二份文案）。
        /// </summary>
        public static string MaxStacksZh(SkillDefPayloadV3 p)
        {
            return MaxStacksZh(p, Norm(Get(p, "stat")));
        }

        private static string MaxStacksZh(SkillDefPayloadV3 p, string normStat)
        {
            if (normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.Parry))
                || normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.DeathWard))
                || normStat == Norm(SkillBuffVocabulary.ToWire(StatusStat.NextAttackPct)))
            {
                return "";
            }
            string raw = Get(p, "max_stacks");
            if (!HasNum(raw)) return "";
            int stacks = (int)ParseNum(raw);
            if (stacks <= 0) return "";
            return stacks == 1 ? "不叠加" : "最多叠 " + stacks + " 层";
        }

        /// <summary>B21：`attack_charges`（核销次数）读数单源 = <see cref="ReadAttackCharges"/>（0 = 未声明/非法）。</summary>
        public static int AttackCharges(SkillDefPayloadV3 p)
        {
            return ReadAttackCharges(p);
        }

        /// <summary>读 `attack_charges`（次数型阈值）；未写/非数/≤0 ⇒ 0（= duration-based，不猜造）。</summary>
        private static int ReadAttackCharges(SkillDefPayloadV3 p)
        {
            string raw = Get(p, SkillParamRules.AttackChargesKey);
            if (string.IsNullOrEmpty(raw)) return 0;
            int charges;
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out charges)) return 0;
            return charges > 0 ? charges : 0;
        }

        /// <summary>
        /// 描述批（P0-3 元素转换）：`apply_buff:stat=damage_convert_pct` 的**真正效果**藏在 `value2`
        /// （目标元素编码）里——通用三键（stat/value/duration）只读得出「武器伤害转换 +35%」，
        /// 玩家看不到「转成什么元素」，也看不出「转换 ≠ 附伤」这个关键区别。
        ///
        /// <para><b>措辞与运行时对齐</b>：百分比取 <see cref="ElementConvertRules.ClampPct"/> 钳后的值（写 150 就是 100）；
        /// 元素取 <see cref="ElementConvertRules.FromCode"/>（越界/非整数 = None ⇒ 整句消失，与运行时
        /// 「类型非法就不转」同一道门，禁在描述层另编一套判断）。</para>
        /// </summary>
        private static string DescribeElementConvert(SkillDefPayloadV3 p)
        {
            float pct = ElementConvertRules.ClampPct(ParseNum(Get(p, "value")));
            ElementConvertElement element = ElementConvertRules.FromCode(ParseNum(Get(p, "value2")));
            if (pct <= 0f || element == ElementConvertElement.None) return "";
            string elementLabel = SkillForgeFieldLabels.DamageType(ElementConvertRules.ToWire(element));
            // §5 #11：次数型转换（attack_charges，5 行 charges=4）——转换只在前 N 次攻击生效，
            // 不说就是「永久转换」假话。次数读数单源 ReadAttackCharges（与弹反窗口同源）。
            int charges = ReadAttackCharges(p);
            string span = charges > 0 ? "，接下来 " + charges + " 次攻击有效" : "";
            return "；把武器伤害的 " + FmtNum(pct) + "% 从原类型转为" + elementLabel + "（总伤不变）" + span;
        }

        /// <summary>
        /// 描述批（C 波 S1 / C10）：`reactive_window` 的 `block_stun` → 「格挡弹反成功时眩晕攻击者 X 秒」。
        ///
        /// <para><b>为什么句子挂在投送层而不是效果块</b>：`block_stun` 是 `reactive_window` 的形态专属键
        /// （形态归属表 `s_deliveryExclusiveOwners`，写进别的投送 ⇒ 整条定义编译失败），消费点也只有
        /// 宿主弹反分支一处。<b>措辞与运行时对齐</b>：真正施加眩晕的是 `CombatPatches` 的 `parried` 分支
        /// （要求「正在格挡 + 账本里有 Parry 层」），也就是玩家看到的「格挡弹反」，不是任意一次格挡。</para>
        ///
        /// <para><b>显示的是钳制后的秒数</b>（判据单源 <see cref="SkillReactiveRules.EffectiveBlockStunSeconds"/>）：
        /// 作者写 9 秒时端内只晕 3 秒，描述若照着原值写就是当场说谎；脏值/非数/负值该函数一律返回 0，
        /// 于是句子整句消失（与运行时「不施加眩晕」同一条门，禁在描述层另编一套判断）。</para>
        /// </summary>
        /// <param name="raw">`delivery_params.block_stun` 原串（未写 = 空串）。</param>
        private static string DescribeBlockStun(string raw)
        {
            if (!HasNum(raw)) return "";
            float seconds = SkillReactiveRules.EffectiveBlockStunSeconds(ParseNum(raw));
            if (seconds <= 0f) return "";
            return "；格挡弹反成功时眩晕攻击者 " + FmtNum(seconds) + " 秒";
        }

        /// <summary>
        /// 描述批（C 波 S2 / C1）：`apply_buff:stat=death_ward` 的 `on_lethal_*` 三键 → 触发时到底发生什么。
        ///
        /// <para><b>三键折算单源</b>：直接吃 <see cref="DeathWardSaveRules.ResolveSavePlan"/>（运行时同一份换算：
        /// 百分比钳到 [0,100]、冷却钳到 [0,600]、`on_lethal_cleanse` 四词词表），描述层不重算也不另写边界 ——
        /// 否则「描述说回 300% 血、端内只回 100%」这类漂移必然出现。三键全缺省时整段返回空串
        /// （<see cref="DeathWardSavePlan.HasAny"/> = false ⇒ 运行时确实什么都不做，描述也不该凭空加戏）。</para>
        ///
        /// <para><b>为什么不写「保留 1 点血」</b>：那是 `death_ward` 本体的既有语义（免死保底），不是这三个键的；
        /// 三键讲的是「保命之后」的善后（回血/清负面/冷却），混在一句里会让玩家以为是两个效果。</para>
        /// </summary>
        private static string DescribeDeathWardSave(SkillDefPayloadV3 p)
        {
            DeathWardSavePlan plan = DeathWardSaveRules.ResolveSavePlan(
                ParseNum(Get(p, DeathWardSaveRules.OnLethalHealPctKey)),
                Get(p, DeathWardSaveRules.OnLethalCleanseKey),
                ParseNum(Get(p, DeathWardSaveRules.OnLethalCooldownKey)));
            if (!plan.HasAny) return "";

            var effects = new List<string>();
            if (plan.HealPct > 0f)
            {
                // 单位是「% 上限血」（ComputeHealAmount 的分母），不是固定点数 —— 措辞必须带百分号
                effects.Add("回复 " + FmtNum(plan.HealPct) + "% 生命");
            }
            if (plan.HasCleanse)
            {
                // 四词词表 → 人话单源在控件标签层（SkillForgeFieldLabels.CleanseScope），本层只加动词
                effects.Add("清除" + SkillForgeFieldLabels.CleanseScope(plan.CleanseScope));
            }

            var sb = new StringBuilder();
            if (effects.Count > 0)
            {
                sb.Append("；致死时").Append(string.Join("，", effects));
            }
            if (plan.CooldownSeconds > 0f)
            {
                // 「该技能」而不是「本技能」：冷却写在触发这条定义自己的槽位上（SoulState.SetCooldown）
                sb.Append(effects.Count > 0 ? "，随后" : "；致死时")
                  .Append("该技能冷却 ").Append(FmtNum(plan.CooldownSeconds)).Append(" 秒");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 描述批（C 波 S3 / C8）：`apply_buff:stat=hit_immune` 的 `blink_distance` / `blink_pierce` →
        /// 免伤层被核销那一刻会闪多远、能不能穿怪。
        ///
        /// <para><b>两键没写也要出句（关键）</b>：闪烁的开关是 `hit_immune` 本身，不是这两个键 ——
        /// 运行时 `RegisterBlinkProfile` 只按 `stat == HitImmune` 决定「这层带不带闪烁」，距离/穿怪未写就吃
        /// <see cref="BlinkOnHitRules.DefaultBlinkDistanceMeters"/> 与「可穿怪」。所以「没写 = 不闪」是**错的**，
        /// 描述必须按缺省值把结果讲出来（源码同口径注释：缺省不等于关）。</para>
        ///
        /// <para><b>方向与例外都照运行时写</b>：方向优先级定死为「输入方向 → 攻击者反方向 → 视线反方向 → +Z」
        /// （<see cref="BlinkOnHitRules.ResolveDirection"/>），玩家最需要知道的是前两条，否则「我没按方向键它为什么
        /// 往前闪」会被当成 bug；「空中/水里/船上只免疫不闪」是闪烁门（<see cref="BlinkOnHitRules.BlinkBlockReason"/>）
        /// 的真实行为 —— 不写，玩家会以为技能坏了。</para>
        ///
        /// <para><b>非法值⇒不出句</b>：两键越界由语法层硬拒（整条定义编译失败），这里再兜一次手改 json；
        /// 解析失败时不猜数值，交给 lint 的红码说清。</para>
        /// </summary>
        private static string DescribeBlinkOnHit(SkillDefPayloadV3 p)
        {
            BlinkParams blink;
            string error;
            if (!BlinkParams.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out blink, out error)) return "";
            if (blink == null) return "";

            var sb = new StringBuilder();
            sb.Append("；受击时朝移动方向闪烁 ").Append(FmtNum(blink.EffectiveDistance)).Append(" 米");
            sb.Append("（")
              .Append(blink.EffectivePierce ? "可穿过敌人" : "遇到敌人即停")
              .Append("；没有方向输入时朝远离攻击者的方向），空中/水里/船上只免疫不闪");
            return sb.ToString();
        }

        private static string DescribeDebuff(SkillDefPayloadV3 p)
        {
            string stat = Get(p, "stat");
            string rawValue = Get(p, "value");
            string rawDuration = Get(p, "duration");
            SkillDebuffKind kind;
            bool known = SkillDebuffVocabulary.TryParse(stat, out kind);
            var sb = new StringBuilder();
            sb.Append(DebuffLabel(stat));
            if (known)
            {
                // 单源 = 运行期 ExecuteApplyDebuff：幅度 >0 才用、否则回落默认档（slow40/attack35/vuln·破甲20/root100）；
                // 时长 >0 才用、否则回落 DefaultDurationForDebuff（stun2/taunt5/其余4）；随后按各类型运行期硬帽钳制。
                // stun/taunt/dot 不消费 value（stun/taunt 只看时长，dot 读 scale 不读 value）⇒ 不出数值假句。
                float effectivePct = ParseNum(rawValue);
                if (effectivePct <= 0f) effectivePct = DefaultDebuffPct(kind);
                if (UsesDebuffValue(kind))
                {
                    sb.Append(" ").Append(SignedPctOrValue(stat, effectivePct));
                }
                if (kind == SkillDebuffKind.Dot)
                {
                    // 运行期 ExecuteApplyDebuff 的 Dot 分支：每跳系数 = ComputePayloadCoeff(p.Scale, 0, 投送倍率,
                    // DefaultDotTickScale)（scale 未写/≤0 回落 0.35×），跳间隔硬编码 1 秒（DdPrimitiveDot.Apply 传 1f）。
                    // max_stacks 在该路径**零消费点**（DdPrimitiveDot.AddOrRefresh 按 SourceKey 刷新、不叠层）
                    // ⇒ 只写运行期真吃到的倍率，不印「N 层」假话。
                    sb.Append("，每 1 秒造成 ").Append(ScalePct(Get(p, "scale"), SkillPayloadScaleRules.DefaultDotTickScale)).Append(" 武器伤害");
                }
                float duration = ParseNum(rawDuration);
                if (duration <= 0f) duration = SkillPayloadScaleRules.DefaultDurationForDebuff(kind);
                duration = ClampDebuffDuration(kind, duration, effectivePct);
                if (duration > 0f)
                {
                    sb.Append("，持续 ").Append(FmtNum(duration)).Append(" 秒");
                }
                // M2（P0-4）：破甲「无甲目标转为易伤」是运行时静默成立的语义，自动描述必须跟上同一句人话
                // （与 lint 黄码 armor_break_converts_to_vuln 共用单源 ArmorBreakRules.ConvertsToVulnNote，禁两处各写一份）。
                if (kind == SkillDebuffKind.ArmorBreak)
                {
                    sb.Append("（").Append(ArmorBreakRules.ConvertsToVulnNote).Append("）");
                }
            }
            else
            {
                // 词表外（脏定义）：运行期整块不施加；不猜语义，保留旧回显（不吞信息）。
                if (HasNum(rawValue)) sb.Append(" ").Append(SignedPctOrValue(stat, rawValue));
                if (HasPositive(rawDuration)) sb.Append("，持续 ").Append(FmtNum(ParseNum(rawDuration))).Append(" 秒");
                if (string.Equals(stat, "armor_break", StringComparison.Ordinal))
                {
                    sb.Append("（").Append(ArmorBreakRules.ConvertsToVulnNote).Append("）");
                }
            }
            sb.Append(DescribeMark(p));
            return sb.ToString();
        }

        /// <summary>该减益种类是否消费 `value` 当幅度（stun/taunt 只看时长；dot 读 scale 不读 value）。</summary>
        private static bool UsesDebuffValue(SkillDebuffKind kind)
        {
            return kind != SkillDebuffKind.Stun
                && kind != SkillDebuffKind.Taunt
                && kind != SkillDebuffKind.Dot;
        }

        /// <summary>运行期 ExecuteApplyDebuff 的幅度缺省档（≤0/未写时回落；单源 SkillPayloadScaleRules/SkillRootRules）。</summary>
        private static float DefaultDebuffPct(SkillDebuffKind kind)
        {
            switch (kind)
            {
                case SkillDebuffKind.Slow: return SkillPayloadScaleRules.DefaultSlowPct;
                case SkillDebuffKind.AttackSlow: return SkillPayloadScaleRules.DefaultAttackSlowPct;
                case SkillDebuffKind.Vulnerable:
                case SkillDebuffKind.ArmorBreak: return SkillPayloadScaleRules.DefaultVulnPct;
                case SkillDebuffKind.Root: return SkillRootRules.FullRootPct;
                default: return 0f;
            }
        }

        /// <summary>运行期各减益时长硬帽（单源 SkillControlDurationCaps；attack_slow/dot 无帽）。</summary>
        private static float ClampDebuffDuration(SkillDebuffKind kind, float seconds, float effectivePct)
        {
            switch (kind)
            {
                case SkillDebuffKind.Slow: return SkillControlDurationCaps.ClampSlow(seconds);
                case SkillDebuffKind.Vulnerable: return SkillControlDurationCaps.ClampVuln(seconds);
                case SkillDebuffKind.ArmorBreak: return SkillControlDurationCaps.ClampArmorBreak(seconds);
                case SkillDebuffKind.Stun: return SkillControlDurationCaps.ClampStun(seconds);
                case SkillDebuffKind.Taunt: return SkillControlDurationCaps.ClampTaunt(seconds);
                case SkillDebuffKind.Root:
                    return SkillRootRules.RouteOf(effectivePct) == RootRoute.Component
                        ? SkillControlDurationCaps.ClampRoot(seconds)
                        : SkillControlDurationCaps.ClampSlow(seconds);
                default: return seconds;
            }
        }

        /// <summary>
        /// C20（R2-D1）+ R2-D2a：`mark` 的子语义以前对用户完全不可见 —— 阈值读 `max_stacks`、每击层数读 `amount`、
        /// 引爆伤害读 `scale`（倍率）与 `value`（固定值），都是**通用数值键在这个键上换了含义**，
        /// 而 description 全文 0 处 mark 文案 ⇒ 玩家不知道 `max_stacks` 在标记上不是「叠加上限」。
        ///
        /// R2-D2a 单源收敛：本方法**不再自己重算**阈值/层数/引爆（以前它与 lint、与运行期三方各算一遍，
        /// 于是 `max_stacks=150` 时描述说 150 层引爆、运行期 99 层就爆 —— 漂移实证）。现在只吃运行期公开入口
        /// <see cref="PayloadSemantics.TryParse"/> 已解析好的 <see cref="MarkRuleSpec"/>：阈值（含
        /// <see cref="MarkRules.MaxThreshold"/> 封顶）、每击层数（含下限 1）、引爆的 scale/value 三个口径
        /// 全部只在那份实现里算一次，本方法只把它们翻成人话。
        /// </summary>
        private static string DescribeMark(SkillDefPayloadV3 p)
        {
            string mark = Get(p, "mark");
            if (mark.Length == 0) return "";

            var sb = new StringBuilder();
            sb.Append("，命中叠加「").Append(mark).Append("」标记");

            PayloadSemantics sem;
            string parseError;
            if (!PayloadSemantics.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out sem, out parseError)
                || sem.Mark == null)
            {
                // 非法取值由 lint 报红（PayloadSemanticsKeys 值域红 + RParamValueNotNumber），描述层不猜语义
                return sb.ToString();
            }

            MarkRuleSpec spec = sem.Mark;
            sb.Append("，每击 ").Append(spec.StacksPerHit).Append(" 层");

            if (spec.Threshold <= 0)
            {
                // O-4 回显单源：非正数（0）/圆整归零（0.4）别说「未写」，原因与回显原值都来自
                // MarkRules.DescribeThresholdProblem（lint 黄字同一份口径）。
                // 非数字（abc）走不到这里：PayloadSemantics.TryParse 的数值键守卫先整体失败（详 lint 处注释）。
                sb.Append("，只累积不引爆（")
                  .Append(MarkRules.DescribeThresholdProblem(Get(p, "max_stacks")) ?? MarkRules.ThresholdProblemUnknown)
                  .Append("）");
                return sb.ToString();
            }
            sb.Append("，叠到 ").Append(spec.Threshold).Append(" 层引爆");

            // O-1：阈值已被 TryParseMark 钳到 MarkRules.MaxThreshold；写了更大的值时说清「为什么不是那个数」
            string rawThreshold = Get(p, "max_stacks");
            if (HasNum(rawThreshold) && ParseNum(rawThreshold) > MarkRules.MaxThreshold)
            {
                sb.Append("（max_stacks 写了 ").Append(FmtNum(ParseNum(rawThreshold)))
                  .Append("，超过上限 ").Append(MarkRules.MaxThreshold).Append(" 按上限计）");
            }

            if (spec.BlastScale > 0f)
            {
                sb.Append("：额外造成 ").Append(FmtNum(spec.BlastScale)).Append("× 武器伤害");
            }
            else if (spec.BlastFlat > 0f)
            {
                sb.Append("：额外造成 ").Append(FmtNum(spec.BlastFlat)).Append(" 点伤害");
            }
            else
            {
                sb.Append("（未配引爆伤害，只做层数计数）");
            }
            return sb.ToString();
        }

        private static string DescribeSetCooldown(SkillDefPayloadV3 p)
        {
            string cooldown = Get(p, "cooldown");
            string flag = Get(p, "flag");
            string value = Get(p, "value");

            // C17：讲结果不讲实现。`set_cooldown_or_flag` 的冷却语义由 `flag` 与显式 `cd_op`（set / reset / add）
            // 共同决定。flag 侧本层只认单源词表 SkillCooldownFlagVocabulary 的四个线名（设 CD 三别名 + 清 CD）；
            // docs/参数契约.md §8.3 只列了正式写法 set_cd ⇒ set 与 reset_cd ⇒ reset 两条，
            // override_cd / cooldown 是运行时兼容别名（同一张表里登记，两处都照样认）。缺省映射见下方 ResolveCdOp。
            // 旧文案「冷却时间减少 X 秒」是**讲反**：set 档走 SoulState.SetCooldown(slot, cooldown) 的**绝对值设定**
            // （写 Time.time + 秒数，不从当前剩余里减）；reset 档删键立即可用；只有 add 档才在剩余值上加减。
            SkillCostRules.CdOp? op = ResolveCdOp(Get(p, "cd_op"), flag);
            if (op == SkillCostRules.CdOp.Reset) return "冷却立即结束";
            if (op == SkillCostRules.CdOp.Shift)
            {
                // add 档的增减量读 `value`（不是 `cooldown`），正 = 增加剩余、负 = 缩短剩余
                if (!HasNum(value)) return "调整冷却剩余时间";
                float delta = ParseNum(value);
                if (Math.Abs(delta) < 0.001f) return "冷却剩余时间不变";
                return delta > 0f
                    ? "冷却剩余增加 " + FmtNum(delta) + " 秒"
                    : "冷却剩余减少 " + FmtNum(Math.Abs(delta)) + " 秒";
            }
            if (op == SkillCostRules.CdOp.Set)
            {
                // 运行期自作用域只认 cd>=0（负值忽略）；≤0 不印「设为 0 秒 / -5 秒」假话。
                if (HasPositive(cooldown)) return "冷却时间设为 " + FmtNum(ParseNum(cooldown)) + " 秒";
                return "调整技能冷却";
            }

            // 非冷却语义的自由标记（flag 是自由符号，如自定义开关名）——原样回显，不吞信息
            // B 波 · B5 先手：世界钩子旗标（w17_*）能翻成人话的就翻成**结果句**；表外旗标继续原样回显。
            string duration = Get(p, "duration");
            string worldHookPhrase = DescribeWorldHookFlag(flag, duration);
            if (worldHookPhrase.Length > 0) return worldHookPhrase;
            // 表外旗标原样回显（自定义开关名唯一诚实的说法）；但**钩子时长是玩家要的信息**：
            // 写了 duration 就补一句「持续 N 秒」（积分-d 单 2 回写前置修正：W15_A07a 的 12 秒窗口
            // 原来只活在手写 display_desc 里，而 auto 行运行时根本读不到那个字段 ⇒ 等于没写）。
            if (flag.Length > 0)
            {
                // SetFlag：ttlSeconds >0 才计时；≤0 ⇒ 永不过期（无限）⇒ 不出「持续 0/-5 秒」。
                return HasPositive(duration)
                    ? "设置标记「" + flag + "」，持续 " + FmtNum(ParseNum(duration)) + " 秒"
                    : "设置标记「" + flag + "」";
            }
            return "调整技能冷却";
        }

        /// <summary>
        /// 世界钩子旗标 → 玩家能读懂的结果句（B 波 · B5）。
        ///
        /// <para><b>为什么要这张表</b>：`w17_harvest` 这类旗标是**实现细节**，直接回显成「设置标记「w17_harvest」」
        /// 对玩家零信息量（UX 铁律⑦：讲结果不讲实现）。B5 把丰收领域改「一次全熟」后，如果玩家看到的还是标记名，
        /// 那么「改文案」就只改在了 `display_desc` 上——而 `desc_auto=true` 的定义根本不显示那个字段
        /// （<see cref="Resolve"/> 走 <see cref="Generate"/>）⇒ 等于没改。本表就是让「一次全熟」真到玩家眼前的那一层。</para>
        ///
        /// <para><b>只收六条</b>：`HandleW17` 消费 `w17_ripen` / `w17_harvest` / `w17_seed` / `w17_fertile`
        /// （`src/WorldHookRuntime.cs` 旗标段）四条，加上 B4 落地的两条作物系统旗标
        /// `dd_pending_w17_bulk_plant`（W17_A04a 批量种植）/ `dd_pending_w17_simple_plant`（W17_A07a 简易种植）。
        /// 六个旗标语义各自成句；其余 `w17_*` / `dd_*` 旗标走别的 handler，
        /// 不在本表（表外一律返回空串，交给调用方原样回显：那是自定义开关名唯一诚实的说法）。</para>
        /// </summary>
        /// <param name="flag">`set_cooldown_or_flag` 的 `flag` 值。</param>
        /// <param name="duration">同一载荷的 `duration`（世界钩子窗口秒数；未写 = 空串）。</param>
        private static string DescribeWorldHookFlag(string flag, string duration)
        {
            string window = HasPositive(duration) ? FmtNum(ParseNum(duration)) + " 秒" : "";
            switch (Norm(flag))
            {
                case "w17_harvest":
                    // 全熟是瞬时的，25 秒是「采集增产 + 生长光环」窗口 —— 不能写成「一次全熟，持续 25 秒」。
                    return window.Length > 0
                        ? "半径内作物一次全熟，并开启 " + window + "的采集增产与生长光环"
                        : "半径内作物一次全熟";
                case "w17_ripen": return "半径内作物加速成熟";
                case "w17_seed": return "半径内作物采集额外产出种子";
                case "w17_fertile":
                    // B 波 B4 起，这条光环真的附带「无视地区/耕地 + 可密集种植」（Plant.UpdateHealth 后置），
                    // 所以文案必须跟上：光环不再只是「长得快」，而是「种得下去、长得活」。
                    // 两条不放行的情况（屋顶/贴墙藤）直接写清楚，玩家不会白折腾一圈种子。
                    return window.Length > 0
                        ? "半径内作物获得生长光环（无视地区/耕地/间距，屋顶下与贴墙藤不豁免），持续 " + window
                        : "半径内作物获得生长光环（无视地区/耕地/间距，屋顶下与贴墙藤不豁免）";
                // B 波 B4：两条作物系统旗标（过去是惰性标记，现在是真机制）。
                // 文案只讲玩家做得到什么、花什么代价；种子/网格这些数字都来自 CropPatchRules 的定档值。
                case "dd_pending_w17_bulk_plant":
                    return "半径内一键种下选中的作物（每格消耗 1 颗种子，种子耗尽即停）";
                case "dd_pending_w17_simple_plant":
                    return "半径内铺开耕地，并把手动种植的落点对齐到网格";
                default: return "";
            }
        }

        /// <summary>
        /// `cd_op` / `flag` → 冷却动作（返回值 null = 非冷却语义，即 flag 是自由标记名）。
        /// 两条单源：显式 `cd_op` 走 <see cref="SkillCostRules.TryParseOp"/>（set/reset/add + `shift` 兼容写法，
        /// 与跨技冷却消费端同一张表）；缺省由 `flag` 推走
        /// <see cref="SkillCooldownFlagVocabulary.ImpliedCdOp"/>（R2-D2a H-2：以前这里自己写了一遍
        /// `IsReset ? "reset" : "set"`，注释却声称「单源 ImpliedCdOp」——写了没人调）。
        ///
        /// 与运行时判定同源的**只有跨技路径**（cd_scope ≠ self：SkillPayloadExecutor 转 ApplyCrossSkillCooldown，
        /// 显式 op 判定在其中）；自作用域（缺省 self）运行时只认 flag、根本不读 `cd_op`，
        /// 所以 `cd_op=set` + `flag=reset_cd` 时运行时走 Reset（explicitOp ≠ Set）、描述层走 set
        /// —— 该分歧记债 G1，归 G37 / cd_scope 单处理，本层口径先不改。
        /// （本类保持纯核心层：只做字符串/词表判定，不引用运行时类型。）
        /// </summary>
        private static SkillCostRules.CdOp? ResolveCdOp(string cdOp, string flag)
        {
            // 注意 TryParseOp("") 返回 true(Set)，而空 cd_op 的含义是「未显式声明、交给 flag 推」，
            // 所以空串必须先被 Norm 挡住，不能直接丢给 TryParseOp。
            if (Norm(cdOp).Length > 0)
            {
                SkillCostRules.CdOp explicitOp;
                if (SkillCostRules.TryParseOp(cdOp, out explicitOp)) return explicitOp;
            }
            SkillCooldownFlag cdFlag;
            if (!SkillCooldownFlagVocabulary.TryParse(flag, out cdFlag)) return null;
            return SkillCooldownFlagVocabulary.ImpliedCdOp(cdFlag);
        }

        // ============================================================================================
        // 投送 / 消耗冷却补充（只写对结果有影响的）
        // ============================================================================================

        private static string DescribeDelivery(SkillDefV3 def)
        {
            // 片 B6-a（乙案）M-D：受击回触发层后，内置 4 行出料 `delivery=instant` + 修饰键
            // `reactive_window="1"`（载体进投送槽）。描述层必须按**修饰键**识别受击语义，否则 W18_A01a/b
            // （desc_auto=true）的自动文案会丢掉「进入反击窗口，持续 N 秒」句（SkillForgeDescriptionKeyFamiliesTests 红）。
            // 单源：句式与 legacy `delivery=reactive_window` 走同一个私有方法（禁两份文案漂移）。
            if (def.Delivery == SkillDelivery.Instant && IsReactiveModifierOn(def)) return DescribeReactiveWindow(def);

            switch (def.Delivery)
            {
                case SkillDelivery.Projectile:
                    {
                        string speed = Get(def.DeliveryParams, "speed");
                        string count = Get(def.DeliveryParams, "count");
                        string splash = Get(def.DeliveryParams, "splash_radius");
                        var sb = new StringBuilder();
                        // 模块组装化批 B3：引导×投射物（B2 新编码 = `delivery=projectile` + `channel_hold="1"`）
                        // 在描述层只能看到 Kind=Projectile ⇒ 旧写法会“只讲投射物、从句不提引导”，
                        // 玩家看到的描述少了一段真实节奏（先按引导 N 秒、再齐射）。引导段措辞与 legacy
                        // `channel_hold` 支**共用** ChannelDurationLead（禁两份文案漂）。
                        if (SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams))
                        {
                            sb.Append(ChannelDurationLead(def));
                        }
                        sb.Append("发射");
                        if (HasNum(count) && ParseNum(count) > 1) sb.Append(" ").Append(FmtNum(ParseNum(count))).Append(" 发");
                        sb.Append("投射物");
                        // 描述补全批 B（§6 #13）：造型（v3 运行期形态：weapon_prefab / prefab 两个符号键）——
                        // 中文别名走现成目录 AliasOf（禁另写一份武器名单），weapon_scale 只在非 1 时讲「放大 N 倍」。
                        string shapeLabel = ProjectileShapeLabel(def);
                        float scale = ParseNum(Get(def.DeliveryParams, "weapon_scale"));
                        var inner = new List<string>();
                        // 运行期 SkillVolleyLayoutRules.ResolveSpeed：非有限/<1 ⇒ 1（≤0 不印「飞行速度 0」）。
                        if (HasNum(speed)) inner.Add("飞行速度 " + FmtNum(SkillVolleyLayoutRules.ResolveSpeed(ParseNum(speed))));
                        if (shapeLabel.Length > 0) inner.Add(shapeLabel + "造型");
                        if (shapeLabel.Length > 0 && scale > 0f && Math.Abs(scale - 1f) > 1e-4f)
                            inner.Add("模型放大 " + FmtNum(scale) + " 倍");
                        if (inner.Count > 0) sb.Append("（").Append(string.Join("，", inner)).Append("）");
                        // 运行期 isSplash = d.SplashRadius > 0：≤0 是「无溅射」⇒ 不出「命中范围 0 米」假句。
                        if (HasPositive(splash)) sb.Append("，命中范围 ").Append(FmtNum(ParseNum(splash))).Append(" 米");
                        // §6 #14：天降弹道（fall=1 + spawn_height）——不写就只是「发射一颗飞弹」，看不到从天上砸下来。
                        string fall = Get(def.DeliveryParams, "fall");
                        string spawnHeight = Get(def.DeliveryParams, "spawn_height");
                        if (string.Equals(fall, "1", StringComparison.Ordinal))
                        {
                            sb.Append(HasNum(spawnHeight) && ParseNum(spawnHeight) > 0f
                                ? "，从 " + FmtNum(ParseNum(spawnHeight)) + " 米高空砸下"
                                : "，从天而降");
                        }
                        // §6 #15：命中半径；#31：穿透。
                        string hitRadius = Get(def.DeliveryParams, "hit_radius");
                        if (HasNum(hitRadius) && ParseNum(hitRadius) > 0f)
                            sb.Append("，命中半径 ").Append(FmtNum(ParseNum(hitRadius))).Append(" 米");
                        string pierce = Get(def.DeliveryParams, "pierce");
                        if (string.Equals(pierce, "1", StringComparison.Ordinal)) sb.Append("，可穿透目标");
                        // 批 B3：环绕视觉是纯表现，但它影响「这条技能看起来是什么」——作者开了就该说。
                        if (SkillChannelCarrierRules.IsGuideOrbitOn(def.DeliveryParams))
                        {
                            sb.Append("，引导期剑阵绕身");
                        }
                        // D22/F10：蓄力齐放（引导期间只蓄不发、松手一波齐放）——作者开了就该说。
                        if (SkillChannelCarrierRules.IsChargeReleaseOn(def.DeliveryParams))
                        {
                            sb.Append("，引导期间只蓄不发，松手时一次齐放（最多 ")
                                .Append(SkillChargeReleaseRules.MaxChargeShots).Append(" 把）");
                        }
                        return sb.ToString();
                    }
                case SkillDelivery.PersistentZone:
                    {
                        string duration = Get(def.DeliveryParams, "duration");
                        // 描述补全批 A（§3.2 / B2）：区域半径**镜像运行期链**（真源
                        // SkillPrimitiveComponents.cs:1534 `d.Radius>0 ? d.Radius : (t.Radius>0 ? t.Radius : 5f)`；
                        // 面板 ForgePanelLayerMap.TryReadZoneRadius 同序）。
                        // 禁「默认 10 米」兜底：适配器只对四种需要半径的瞄准形态回填 10
                        // （ForgeToV3Adapter:292-295），16 条 targeting=self 的 domain 行运行期就是 5 米 ⇒
                        // 写 10 米等于给这 16 行造一句假话。
                        float radius = ResolveZoneRadius(def);
                        // 积分-d 单 2（回写前置修正）：开关型领域必须告诉玩家「再按一次会立刻关掉」。
                        // 判据 = def.Toggle 启用 或 v4 迁移行的隐藏标记键 toggle_origin="1"
                        // （B15：v4 无 toggle 层，44 行 toggle 迁移靠该键承载活性；两形态都在这里说同一句）。
                        bool toggle = IsToggleOriginMarked(def);
                        // 区域跟随恢复批（zone-follow，2026-12-20）：`follow_caster` 开 ⇒ 多一句「跟随施法者移动」+ 锚点句改
                        //「以施法者为中心」；缺键/关 ⇒ 输出与本批前逐字不变（1072 行 display_desc 零漂移）。
                        bool follow = ZoneFollowRules.IsFollowOn(def.DeliveryParams);
                        // 描述补全批 A（§3.3）：`duration` **严格 0 ⇒ 无限存续**（真源
                        // SkillPrimitiveComponents.cs:1536-1539：0 是唯一哨兵输入，负值/脏值仍吃 0.5s 地板）。
                        // 旧文案「持续 0 秒」是假话（W04_A02a 等 10 行实证）。
                        bool infinite = HasNum(duration) && ParseNum(duration) == 0f;
                        // 空定义（无时长/无开关/无显式半径）照旧返回空串；有任一可讲事实就出句。
                        bool explicitRadius = ParseNum(Get(def.DeliveryParams, "radius")) > 0f
                                              || ParseNum(Get(def.TargetParams, "radius")) > 0f;
                        if (!HasNum(duration) && !toggle && !explicitRadius) return "";
                        var sb = new StringBuilder();
                        // 描述补全批 A（§4 / §14①）：区域行的中心与投送射程归 zone 支（半径也在这里），
                        // 目标层不再重复说同一半径（避双句）。
                        string zoneAnchor = ZoneAnchorPrefix(def);
                        if (zoneAnchor.Length > 0) sb.Append(zoneAnchor);
                        sb.Append("生成持续区域");
                        sb.Append("（半径 ").Append(FmtNum(radius)).Append(" 米）");
                        if (infinite)
                        {
                            sb.Append(toggle
                                ? "，持续到再按一次关闭（无限存续）"
                                : "，持续到关闭为止（无限存续）");
                        }
                        else if (HasNum(duration) && ParseNum(duration) > 0f)
                        {
                            sb.Append("，持续 ").Append(FmtNum(ParseNum(duration))).Append(" 秒");
                        }
                        else if (HasNum(duration))
                        {
                            // 负 duration 运行期吃 0.5 秒地板（SkillPrimitiveComponents 的 Mathf.Max(0.5f, d.Duration)，
                            // 该字面量被 SkillEntityLifetimeTests 源码锁钉住，不在运行期抽常量，这里按同值渲染）。
                            sb.Append("，持续 0.5 秒");
                        }
                        // 区域跟随恢复批（zone-follow §6.3）：句序 = 锚点 → 生成持续区域（半径）→ duration（或无限存续）
                        // →「跟随施法者移动」→「再按一次立即解散」→ drain 三句 → tick → 踏入触发。
                        if (follow) sb.Append("，跟随施法者移动");
                        if (toggle && !infinite) sb.Append("，再按一次立即解散");
                        // 描述补全批 B（§6 #6/#18）：领域扣资源 + 节奏 + 踩踏触发。
                        // 扣量单源 SkillZoneDrainRules.PerSecond（= 上限 × pct/100）；hp 维含 CanAfford
                        // （MinHpRemain 地板：**绝不扣死**，付不起就解散——`SkillPrimitiveComponents:1898-1921`）。
                        // 魂力维走 SpendSpirit 折扣通道，所以文案不能承诺「按上限原值扣」。
                        string drainSpirit = Get(def.DeliveryParams, "drain_spirit_pct");
                        if (HasNum(drainSpirit) && ParseNum(drainSpirit) > 0f)
                            sb.Append("，每秒消耗魂力上限的 ").Append(FmtNum(ParseNum(drainSpirit))).Append("%（按折扣后结算）");
                        string drainHp = Get(def.DeliveryParams, "drain_hp_pct");
                        if (HasNum(drainHp) && ParseNum(drainHp) > 0f)
                            sb.Append("，每秒消耗生命上限的 ").Append(FmtNum(ParseNum(drainHp))).Append("%（绝不扣死；付不起则区域解散）");
                        string drainStamina = Get(def.DeliveryParams, "drain_stamina_pct");
                        if (HasNum(drainStamina) && ParseNum(drainStamina) > 0f)
                            sb.Append("，每秒消耗体力上限的 ").Append(FmtNum(ParseNum(drainStamina))).Append("%（付不起则区域解散）");
                        // 节奏：适配器对**全部** 24 条领域行回填 tick_interval=1 ⇒ 必须「≠1 才出句」，否则 24 行噪声。
                        string tick = Get(def.DeliveryParams, "tick_interval");
                        if (HasNum(tick))
                        {
                            // 运行期 SkillZoneTimingRules.ResolveTickInterval：≤0 ⇒ 1 秒（不印）、正且过小钳到 0.1 秒。
                            float effectiveTick = SkillZoneTimingRules.ResolveTickInterval(ParseNum(tick));
                            if (Math.Abs(effectiveTick - 1f) > 1e-4f)
                                sb.Append("，每 ").Append(FmtNum(effectiveTick)).Append(" 秒结算一次");
                        }
                        // 踩踏陷阱：运行期 IsFlagOn 只认字面 "1"（适配器已把 v4 的 "trap" 翻成 "1"）。
                        if (string.Equals(Get(def.DeliveryParams, "trigger_on_enter"), "1", StringComparison.Ordinal))
                            sb.Append("，敌人踏入即触发");
                        return sb.ToString();
                    }
                case SkillDelivery.ChannelHold:
                    {
                        // 描述补全批 A（§3.1 / #22）：引导时长真源 = `delivery_params.duration`
                        // （适配器 ForgeToV3Adapter:177-187 的 channel_hold 支只写这里 + 根 spirit_drain_per_sec，
                        // 不建 channel 块）；旧读 `def.Channel.Duration` 在适配器出料里恒 0 ⇒
                        // W01_A02a「引导 6 秒每秒 11 魂力」永不出现。
                        // 回落 `def.Channel.Duration` 兼容用户库 v3 归档里尚存的 10 处 channel 块（均 duration=0，落到空串）。
                        // 批 B3：句式提成 ChannelDurationLead（与引导×投射物支共用，禁两份文案）。
                        string lead = ChannelDurationLead(def);
                        if (lead.Length == 0) return "";
                        return lead + "释放";
                    }
                case SkillDelivery.DashMove:
                    {
                        // 描述补全批 B（§6 #10）：DashMove 四个维度都要讲：距离语义 distance_mode / 特殊形态 mode(form) /
                        // 速度（无 speed = 瞬移，适配器对 v4 mode=instant 就不写 speed）/ 目的地 destination_mode。
                        // 旧文案「向目标方向冲刺 N 米」对 aim_point/输入方向/瞬移三种都是半假话。
                        string distance = Get(def.DeliveryParams, "distance");
                        // 运行期：distance>0 才走 ResolveMaxDistance（1..40 钳制）；≤0/未写是「未声明」语义
                        // （dash 扫掠吃 0.5m 地板，不缩放）⇒ 描述不印「瞬移 0 米 / -5 米」假话。
                        bool hasDistance = false;
                        float resolvedDistance = 0f;
                        if (HasNum(distance))
                        {
                            float rawDistance = ParseNum(distance);
                            if (rawDistance > 0f)
                            {
                                hasDistance = true;
                                resolvedDistance = TraversalRules.ResolveMaxDistance(rawDistance);
                            }
                        }
                        string speed = Get(def.DeliveryParams, "speed");
                        bool teleport = !(HasNum(speed) && ParseNum(speed) > 0f);
                        string distanceMode = Norm(Get(def.DeliveryParams, "distance_mode"));
                        string form = Get(def.DeliveryParams, "mode");
                        string formLabel = string.IsNullOrEmpty(form) ? "" : SkillForgeFieldLabels.TraversalMode(form);
                        // 冲撞形态（form=charge）：运行期是突进撞人（不是传送）⇒ 动词直接写「冲撞」，
                        // 旧的「瞬移（冲撞）」是自相矛盾措辞（W04_A01a 现为「向前冲撞 8 米」）。
                        bool chargeForm = string.Equals(Norm(form), "charge", StringComparison.Ordinal);
                        string verb = chargeForm ? "冲撞" : (teleport ? "瞬移" : "冲刺");
                        var sb = new StringBuilder();
                        // 方向状语走 FieldLabels 单源（句子形派生自 DistanceMode 表；禁在本类再写一份 wire↔含义映射）
                        sb.Append(SkillForgeFieldLabels.DistanceModeAdverbial(distanceMode));
                        sb.Append(verb);
                        if (hasDistance) sb.Append(" ").Append(FmtNum(resolvedDistance)).Append(" 米");
                        // 形态标签与动词同词（冲撞）时不再重复括号（其余形态如幽影闪袭照旧附注）。
                        if (formLabel.Length > 0 && !string.Equals(formLabel, verb, StringComparison.Ordinal))
                            sb.Append("（").Append(formLabel).Append("）");
                        return sb.ToString();
                    }
                case SkillDelivery.ChainJump:
                    {
                        string count = Get(def.DeliveryParams, "count");
                        if (HasNum(count) && ParseNum(count) > 1) return "在目标间连锁跳转 " + FmtNum(ParseNum(count)) + " 次";
                        return "";
                    }
                case SkillDelivery.ReactiveWindow:
                    return DescribeReactiveWindow(def);
                case SkillDelivery.Empower:
                    {
                        var emp = def.Empower;
                        if (emp == null) return "进入赋能状态";
                        // 共用模板：工坊新建自动描述也走这条，改一处全部生效（SkillForgeDescription.Generate 是
                        // desc_auto 刷新/Resolve 的唯一生成入口）。
                        // 单源 = SkillEmpowerRules.Resolve：窗口/波及半径/矿石倍率只看消毒后规格；
                        // 脏值（负时间/负次数/越界枚举/非法 repeat）⇒ Openable=false = 运行期拒武装 ⇒ 不印「进入赋能状态」。
                        SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(emp);
                        if (!spec.Openable) return "赋能配置无效，不会生效";
                        var sb = new StringBuilder();
                        sb.Append("进入赋能状态");
                        // 窗口句式按 `window_type`（time / count / either）分支，求值走运行期同一份单源
                        // SkillEmpowerRules.Resolve：Resolve 只消费本模式吃得着的字段（time 不看 N、count 不看 T），
                        // 枚举越界回落 either ⇒ 描述与运行期窗口口径不会分叉。
                        // （SkillDefEmpowerV3 有 WindowType 字段，缺省 Either；上溯退化口径见 EmpowerWindowPhrase 注释。）
                        string windowPhrase = EmpowerWindowPhrase(spec);
                        if (windowPhrase.Length > 0) sb.Append("，").Append(windowPhrase);
                        // 描述补全批 A（§4 #2）：武器过滤是**硬门**——不满足则整个赋能不触发
                        // （运行期 SkillEmpowerRules.WeaponQualifies:666/683 在命中钩子里判），
                        // 所以硬门句必须挂在 empower 句**内**，不是整技能门。
                        string gate = EmpowerWeaponGate(def);
                        if (gate.Length > 0) sb.Append("，仅").Append(gate).Append("命中时触发");
                        // 描述补全批 C（§7 #17）：empower.HitRadius —— 命中点水平球查无衰减（CombatPatches 1035-1046），
                        // 语义是「波及」而不是「射程」，故不说成瞄准半径。读规格钳后值（NaN/负⇒0、超顶⇒HitRadiusMax）。
                        if (spec.HitRadius > 0f)
                            sb.Append("，命中时波及目标周围 ").Append(FmtNum(spec.HitRadius)).Append(" 米内的敌人");
                        // §7 #20：empower.terrain_mult —— 只对**岩石/矿石**乘（TerrainBonusRules.ClassIsRock：
                        // MineRock5=RockBig / MineRock=Rock；树/原木一律不乘），故不能说「对地形」。读规格消毒值。
                        if (spec.TerrainMult > 1f)
                            sb.Append("，对岩石/矿石伤害 ×").Append(FmtNum(spec.TerrainMult));
                        sb.Append("，期间每次合格攻击附带效果");
                        // 积分-d 单 1b（§4 B）：效果块被适配器搬进 `empower.attack_payload`
                        //（`ForgeToV3Adapter.BuildEmpower`，:310）⇒ 原文案只说「附带效果」不说是什么。
                        // 这里追加单块描述（含 launch 的载体参数 speed/pierce，`DescribeLaunch` 内部读 params）。
                        string effect = DescribePayload(def, emp.AttackPayload);
                        if (effect.Length > 0) sb.Append("：").Append(effect);
                        return sb.ToString();
                    }
                default:
                    return "";
            }
        }

        /// <summary>
        /// 赋能窗口句式（单源，只给 <see cref="SkillDelivery.Empower"/> 支用；共用模板：工坊新建自动描述也走这条，改一处全部生效）：
        /// · time（且 T&gt;0）→ 「持续 X 秒」；
        /// · count（且 N&gt;0）→ 「接下来 N 次合格攻击有效」；
        /// · either 且两边都有值（T&gt;0 且 N&gt;0）→ 「持续 X 秒或 N 次合格攻击（先到先结束）」；
        /// · either 但只有一边有值 → 按那一边（同 time / count）；两边都没值 → 空串（只出「进入赋能状态」）。
        /// 口径以 <see cref="SkillEmpowerSpec"/> 的可读字段为准（WindowType + TimeLimited/WindowTime + CountLimited/WindowCount，
        /// 均由 <see cref="SkillEmpowerRules.Resolve(SkillDefEmpowerV3)"/> 消毒后给出）；
        /// 若将来 schema 去掉 WindowType 字段，退化口径 = TimeLimited 取「WindowTime&gt;0 且 type∈{time,either}」、
        /// CountLimited 取「WindowCount&gt;0 且 type∈{count,either}」，与本方法分支等价。
        /// </summary>
        private static string EmpowerWindowPhrase(SkillEmpowerSpec spec)
        {
            bool hasTime = spec.TimeLimited && spec.WindowTime > 0f;
            bool hasCount = spec.CountLimited && spec.WindowCount > 0;
            string timePart = hasTime ? "持续 " + FmtNum(spec.WindowTime) + " 秒" : "";
            string countPart = hasCount ? "接下来 " + spec.WindowCount + " 次合格攻击有效" : "";
            switch (spec.WindowType)
            {
                case SkillDefWindowType.Time:
                    return timePart;
                case SkillDefWindowType.Count:
                    return countPart;
                default:
                    if (timePart.Length > 0 && countPart.Length > 0)
                        return timePart + "或 " + spec.WindowCount + " 次合格攻击（先到先结束）";
                    if (timePart.Length > 0) return timePart;
                    return countPart;
            }
        }

        /// <summary>
        /// 投射物造型标签（单源）：v3 运行期形态里武器模型投影是 `weapon_prefab`（=<see cref="SkillVanillaWeaponCatalog.ParamKey"/>），
        /// 原版投射物是 `prefab`（=<see cref="SkillVanillaProjectileCatalog.ParamKey"/>）。
        /// 中文名一律走两目录现成的 <c>AliasOf</c>（禁另写一份武器/投射物名单）；原版件前加「原版」。
        /// </summary>
        private static string ProjectileShapeLabel(SkillDefV3 def)
        {
            string weapon = Get(def.DeliveryParams, SkillVanillaWeaponCatalog.ParamKey);
            if (!string.IsNullOrEmpty(weapon))
            {
                string alias = SkillVanillaWeaponCatalog.TryNormalize(weapon, out string prefab)
                    ? SkillVanillaWeaponCatalog.AliasOf(prefab)
                    : "";
                return alias.Length > 0 ? alias : weapon;
            }
            string vanilla = Get(def.DeliveryParams, SkillVanillaProjectileCatalog.ParamKey);
            if (!string.IsNullOrEmpty(vanilla))
            {
                string prefab = vanilla;
                string alias = SkillVanillaProjectileCatalog.TryNormalize(vanilla, out prefab)
                    ? SkillVanillaProjectileCatalog.AliasOf(prefab)
                    : "";
                return alias.Length > 0 ? "原版" + alias : "原版" + vanilla;
            }
            return "";
        }

        /// <summary>
        /// 区域行句式前缀（单源，只给 <see cref="SkillDelivery.PersistentZone"/> 支用）：
        /// `follow_caster=1`（区域跟随恢复批）⇒ 「以施法者为中心」优先；
        /// `enemy_circle_self` ⇒ 「以自身为中心」；`enemy_circle_point` ⇒ 「在 N 米内指定点处」
        /// （`center=target` ⇒ 「以目标为中心」）；其余（self）不出前缀。
        /// <para>半径不在这里——它由 zone 支自己的运行期链句承担，目标层对 zone 行整段静默（§14① 避双句）。</para>
        /// </summary>
        private static string ZoneAnchorPrefix(SkillDefV3 def)
        {
            if (def == null) return "";
            // 区域跟随恢复批（zone-follow §6.3）：跟随域运行期以施法者为中心（忽略瞄准点）⇒ 锚点句首判改口。
            if (ZoneFollowRules.IsFollowOn(def.DeliveryParams)) return "以施法者为中心";
            switch (def.Targeting)
            {
                case SkillTargeting.EnemyCircleSelf:
                    return "以自身为中心";
                case SkillTargeting.EnemyCirclePoint:
                    {
                        string center = Norm(Get(def.TargetParams, "center"));
                        if (center == "target") return "以目标为中心";
                        string range = Get(def.TargetParams, "range");
                        if (HasNum(range) && ParseNum(range) > 0f)
                            return "在 " + FmtNum(ParseNum(range)) + " 米内指定点处";
                        return "在指定点处";
                    }
                default:
                    return "";
            }
        }

        /// <summary>
        /// 友军半径圈单源（P3 §4.1 裁决③方案甲）：`allies_radius`，或 `enemy_circle_self` + `creature_filter=friendly`
        /// ⇒ 目标层印「影响以自身为中心、半径 N 米内的友军」这一句，半径就等于 `target_params.radius`。
        /// <para>两处消费者共用本判据：<see cref="DescribeTargeting"/>（印这一句）与 payload 半径句
        /// （<see cref="TryGetAllyGeometryRadius"/>，判「目标层是否已经说过」）。**禁两处各写一份条件**。</para>
        /// <para>排除：`empower` / `persistent_zone` 的目标层本就静默（<see cref="DescribeTargeting"/> 同样早退），
        /// 半径缺省 / 非正 ⇒ 不出句。</para>
        /// </summary>
        private static bool TryGetAllyCircleRadius(SkillDefV3 def, out float radius)
        {
            radius = 0f;
            if (def == null) return false;
            if (def.Delivery == SkillDelivery.Empower || def.Delivery == SkillDelivery.PersistentZone) return false;
            bool allyCircle = def.Targeting == SkillTargeting.AlliesRadius
                || (def.Targeting == SkillTargeting.EnemyCircleSelf
                    && Norm(Get(def.TargetParams, "creature_filter")) == "friendly");
            if (!allyCircle) return false;
            string raw = Get(def.TargetParams, "radius");
            if (!HasNum(raw)) return false;
            float value = ParseNum(raw);
            if (value <= 0f) return false;
            radius = value;
            return true;
        }

        /// <summary>
        /// payload 半径句的去重判据（P3 §4.1 裁决③方案甲）：**目标层已经说过同一个友军半径圈** ⇒ payload 句让位
        /// （目标层 = 几何单源；只动私有渲染器，运行期零触碰）。
        /// <para>三条全中才抑（禁误抑）：① delivery ∉ {empower, persistent_zone}；② 目标层确为友军半径圈
        /// （<see cref="TryGetAllyCircleRadius"/>）；③ `target_params.radius == payload.radius`（同值才抑——
        /// 15 米圈内 4 米 payload 那种异值必须各说各的）。</para>
        /// </summary>
        private static bool TryGetAllyGeometryRadius(SkillDefV3 def, SkillDefPayloadV3 p, out float radius)
        {
            if (!TryGetAllyCircleRadius(def, out radius)) return false;
            if (p == null) return false;
            string raw = Get(p, "radius");
            if (!HasNum(raw)) return false;
            float payloadRadius = ParseNum(raw);
            if (payloadRadius <= 0f) return false;
            return Math.Abs(payloadRadius - radius) < 0.001f;
        }

        // ============================================================================================
        // 目标层（瞄准形态 + 几何参数）——描述补全批 A §4
        // ============================================================================================

        /// <summary>
        /// 目标层句式（半径/射程/走廊长宽/中心/生物过滤 + 瞄准形态）。
        ///
        /// <para><b>①赋能抑制（审察 B3）</b>：`delivery=empower` 的运行期分支
        /// （<see cref="SkillPrimitiveRunner"/> 763-783）**只 Arm 窗口、绝不 ExecutePayloads**，
        /// 载荷由命中钩子携带（CombatPatches 1025-1046：目标 = 攻击原目标 ∪ hit_radius 球查，**不读 def 瞄准层**）。
        /// 6 条 empower 行带着 enemy_front_single/range=30 的草稿残留 ⇒ 原文案「敌方单体（射程 30 米）」是假话，
        /// 故本函数对 empower **整段返回空串**（武器过滤句走 empower 句内，不在这里）。</para>
        ///
        /// <para><b>②区域行静默</b>：`persistent_zone` 的半径/中心/射程全部由 zone 支承担（§14①），
        /// 这里返回空串避免「半径」一句话说两遁。</para>
        ///
        /// <para><b>③无参数不出句</b>：本段只在目标层真有可讲事实（六键任一在场）时出句，
        /// 不给 439 行全量 auto 塞一句「瞄准自身」的噪声。</para>
        /// </summary>
        private static string DescribeTargeting(SkillDefV3 def)
        {
            if (def == null) return "";
            if (def.Delivery == SkillDelivery.Empower) return "";       // ①
            if (def.Delivery == SkillDelivery.PersistentZone) return ""; // ②

            Dictionary<string, string> tp = def.TargetParams;
            string radius = Get(tp, "radius");
            string range = Get(tp, "range");
            string length = Get(tp, "length");
            string width = Get(tp, "width");
            string angle = Get(tp, "angle");
            string center = Norm(Get(tp, "center"));
            string creature = Norm(Get(tp, "creature_filter"));
            bool hasRadius = HasNum(radius) && ParseNum(radius) > 0f;
            bool hasRange = HasNum(range) && ParseNum(range) > 0f;
            bool hasLength = HasNum(length) && ParseNum(length) > 0f;
            bool hasWidth = HasNum(width) && ParseNum(width) > 0f;

            // 生物过滤：内置 42 行全是 friendly（allies_radius 迁移成 enemy_circle_self + friendly）⇒ 「友军」。
            // 其余值（auto/enemy/all/tamed/派系词）不说话也不说谎（enemy 是缺省语义，不需重复）。
            string who = creature == "friendly" ? "友军" : "敌人";

            var sb = new StringBuilder();
            switch (def.Targeting)
            {
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCircleSelf:
                    {
                        // P3 §4.1：友军半径圈是「以自身为中心 + 半径 N 米」的同一几何事实，半径与去重条件
                        // 都从单源 TryGetAllyCircleRadius 取（禁两处各写条件）。非友军的 enemy_circle_self
                        // 落回原句（who 仍是「敌人」），逐字不变。
                        float allyCircleRadius;
                        if (TryGetAllyCircleRadius(def, out allyCircleRadius))
                        {
                            sb.Append("影响以自身为中心、半径 ").Append(FmtNum(allyCircleRadius)).Append(" 米内的友军");
                            return sb.ToString();
                        }
                        if (!hasRadius) return "";
                        sb.Append("影响以自身为中心、半径 ").Append(FmtNum(ParseNum(radius))).Append(" 米内的").Append(who);
                        return sb.ToString();
                    }
                case SkillTargeting.EnemyCirclePoint:
                    {
                        if (!hasRadius && !hasRange) return "";
                        string anchor = center == "target" ? "以目标为中心" : "以指定点为中心";
                        if (hasRange) sb.Append("影响射程 ").Append(FmtNum(ParseNum(range))).Append(" 米内");
                        else sb.Append("影响");
                        sb.Append(anchor);
                        if (hasRadius) sb.Append("、半径 ").Append(FmtNum(ParseNum(radius))).Append(" 米内");
                        sb.Append("的").Append(who);
                        return sb.ToString();
                    }
                case SkillTargeting.EnemyLine:
                    {
                        if (!hasLength && !hasWidth && !hasRange) return "";
                        sb.Append("影响正前方走廊（");
                        var parts = new List<string>();
                        if (hasLength) parts.Add("长 " + FmtNum(ParseNum(length)) + " 米");
                        if (hasWidth) parts.Add("宽 " + FmtNum(ParseNum(width)) + " 米");
                        if (hasRange) parts.Add("射程 " + FmtNum(ParseNum(range)) + " 米");
                        sb.Append(string.Join("、", parts)).Append("）内的").Append(who);
                        return sb.ToString();
                    }
                case SkillTargeting.EnemyFrontSingle:
                    if (!hasRange) return "影响正前方单个" + who;
                    return "影响正前方单个" + who + "（射程 " + FmtNum(ParseNum(range)) + " 米）";
                case SkillTargeting.EnemyCone:
                    {
                        // 运行期 SelectCone 只读 angle（总张角/2 半角）+ range（enemy_cone 的 radius 合法但不参与选敌）；
                        // angle 缺/≤0 ⇒ 半角 ≤0 基本选不到人 ⇒ 不出句，也不印「张角 0°」。
                        bool hasAngle = HasPositive(angle);
                        if (!hasAngle) return "";
                        var parts = new List<string>();
                        parts.Add("张角 " + FmtNum(ParseNum(angle)) + "°");
                        if (hasRange) parts.Add("射程 " + FmtNum(ParseNum(range)) + " 米");
                        return "影响正前方锥形（" + string.Join("、", parts) + "）内的" + who;
                    }
                case SkillTargeting.WorldTerrain:
                    {
                        if (!hasRadius && !hasRange) return "";
                        var sbT = new StringBuilder("影响落点");
                        if (hasRadius) sbT.Append("半径 ").Append(FmtNum(ParseNum(radius))).Append(" 米").Append("范围内的目标与地形");
                        else sbT.Append("范围内的目标与地形");
                        if (hasRange) sbT.Append("（射程 ").Append(FmtNum(ParseNum(range))).Append(" 米）");
                        return sbT.ToString();
                    }
                default:
                    return "";
            }
        }

        /// <summary>
        /// 赋能武器硬门句（单源；返回空串 = 无过滤）：读根 `weapon_filter.filter/skill_types/hands`。
        /// <para>语义真源 <see cref="SkillWeaponFilterRules.Match"/>（kind ∧ hands ∧ skill_types 三条件 AND）：
        /// `melee_only` = 近战 7 词（剑/匕首/钝器/长杆/长矛/斧/镐）；`bow_only` = 弓/弩；
        /// `any` = **有武器**即可（排除徒手与无武器），但 `skill_types` 显式写 `unarmed` 时徒手放行。</para>
        /// <para>缺省 (`WeaponFilterSpec.IsAny`) 也不是「无门」：运行期 `KindMatches(Any)` 仍排除徒手与无武器
        /// （`skill_types` 显式声明 `unarmed` 才放行徒手）⇒ 默认门如实写成「非徒手武器」，不编「只对某武器」，
        /// 也不假装无限制。</para>
        /// </summary>
        private static string EmpowerWeaponGate(SkillDefV3 def)
        {
            // 单源 = SkillWeaponFilterRules.Resolve（运行期 Match/WeaponQualifies 同一份归一：
            // 越界 filter/hands ⇒ 该维不过滤、skill_types 非法词整维丢弃）；
            // 三条件是与关系（kind ∧ hands ∧ skill_types）⇒ 词间用「且」连接（旧「或」会把 AND 门说成 OR）。
            WeaponFilterSpec wf = SkillWeaponFilterRules.Resolve(def == null ? null : def.WeaponFilter);
            // 三条件全缺省 ⇒ 运行期 KindMatches(Any) 仍拒徒手/无武器（除非显式 unarmed）⇒「仅非徒手武器命中时触发」。
            if (wf.IsAny) return "非徒手武器";
            var parts = new List<string>();
            switch (wf.Kind)
            {
                case SkillDefWeaponFilter.MeleeOnly:
                    parts.Add("近战武器");
                    break;
                case SkillDefWeaponFilter.BowOnly:
                    parts.Add("弓类武器");
                    break;
                default:
                    break;
            }
            string types = WeaponSkillTypeLabels(wf.SkillTypeMask);
            if (types.Length > 0) parts.Add(types);
            switch (wf.Hands)
            {
                case SkillWeaponHands.One:
                    parts.Add("单手武器");
                    break;
                case SkillWeaponHands.Two:
                    parts.Add("双手武器");
                    break;
                default:
                    break;
            }
            if (parts.Count == 0) return "";
            return string.Join("且", parts);
        }

        /// <summary>skill_types 位掩码 → 中文（单源 SkillWeaponFilterRules 的词表与位映射 + FieldLabels 标签）。</summary>
        private static string WeaponSkillTypeLabels(int mask)
        {
            if (mask == 0) return "";
            var labels = new List<string>();
            IReadOnlyList<string> names = SkillWeaponFilterRules.SkillTypeNames;
            for (int i = 0; i < names.Count; i++)
            {
                int skillType;
                if (!SkillWeaponFilterRules.TryMapSkillType(names[i], out skillType)) continue;
                if ((mask & (1 << skillType)) == 0) continue;
                labels.Add(SkillForgeFieldLabels.WeaponSkillType(names[i]));
            }
            return string.Join("、", labels);
        }

        /// <summary>
        /// 区域半径（单源）：**镜像运行期链** `delivery_params.radius>`0` → `target_params.radius>`0` → **5 米地板**。
        /// 真源 <see cref="SkillPrimitiveComponents"/> 的 `baseRadius = d.Radius>0 ? d.Radius : (t.Radius>0 ? t.Radius : 5f)`；
        /// 面板读点 <c>ForgePanelLayerMap.TryReadZoneRadius</c> 同序（它不管 5 米地板，因为「没写半径」在面板上是空值）。
        /// <para><b>禁写「默认 10 米」</b>：10 只是适配器对四种圆形瞄准形态的回填值（<c>ForgeModelDefaults.ZoneRadius</c>），
        /// 16 条 `targeting=self` 的领域行无任何半径键、运行期实值 5 米（审察 B2）。</para>
        /// </summary>
        private static float ResolveZoneRadius(SkillDefV3 def)
        {
            float delivery = ParseNum(Get(def.DeliveryParams, "radius"));
            if (delivery > 0f) return delivery;
            float target = ParseNum(Get(def.TargetParams, "radius"));
            if (target > 0f) return target;
            return 5f;
        }

        /// <summary>B21：区域半径读数单源 = <see cref="ResolveZoneRadius"/>（delivery.radius › target.radius › 5 米；选技详情「区域半径」项转调）。</summary>
        public static float ZoneRadius(SkillDefV3 def)
        {
            return ResolveZoneRadius(def);
        }

        /// <summary>
        /// 受击窗口句式（单源）：legacy `delivery=reactive_window` 与 B6-a 的 `instant + reactive_window="1"`
        /// 共用本方法（M-D；两份文案会漂移，禁各写一份）。
        /// </summary>
        private static string DescribeReactiveWindow(SkillDefV3 def)
        {
            var sb = new StringBuilder("进入反击窗口");
            string window = Get(def.DeliveryParams, "window");
            if (HasNum(window))
            {
                // 运行期 ApplyReactiveWindow 走 SkillReactiveRules.SanitizeWindow（NaN/≤0 ⇒ 5 秒兜底）：
                // 显式 0/负值不印「持续 0 秒」，改印实际生效值；未写 key 的旧文案精确串保持不变。
                sb.Append("，持续 ").Append(FmtNum(SkillReactiveRules.SanitizeWindow(ParseNum(window)))).Append(" 秒");
            }
            // 描述补全批 C（§7 #30）：**怎么触发**——`hit_timing` 两值闭集（on_block/on_damage），
            // 旧文案只字未提，玩家看不出窗口要格挡才开（内置两行均 on_block）。常量单源 SkillReactiveRules。
            string timing = Norm(Get(def.DeliveryParams, SkillReactiveRules.HitTimingParamKey));
            if (string.Equals(timing, SkillReactiveRules.HitTimingOnBlock, StringComparison.Ordinal))
                sb.Append("，格挡成功时触发");
            else if (string.Equals(timing, SkillReactiveRules.HitTimingOnDamage, StringComparison.Ordinal))
                sb.Append("，受伤后触发");
            // §7 #30 同函数：窗口内可反击几次——适配器对受击行恒回填 charges（缺省 1）
            // ⇒ W18_A01a(1) / W18_A01b(3) 两行都要说；运行期 safeCharges = charges>0?charges:1。
            string charges = Get(def.DeliveryParams, "charges");
            if (HasNum(charges))
            {
                // 运行期 safeCharges = charges>0 ? charges : 1；显式 0/负值不印「0 次」。
                int chargeCount = (int)Math.Round(ParseNum(charges), MidpointRounding.AwayFromZero);
                if (chargeCount <= 0) chargeCount = 1;
                sb.Append("，窗口内可反击 ").Append(chargeCount.ToString(CultureInfo.InvariantCulture)).Append(" 次");
            }
            sb.Append(DescribeBlockStun(Get(def.DeliveryParams, SkillReactiveRules.BlockStunKey)));
            return sb.ToString();
        }

        /// <summary>
        /// 本定义是否是**开关型**（`def.Toggle` 启用，或 v4 迁移行带隐藏标记键 `delivery_params.toggle_origin="1"`）。
        /// 描述层用它决定要不要说「再按一次立即解散」（B15 后 v4 无 toggle 层，两种形态都要认）。
        /// 只认字面 "1"（`ReadsFlagToken` 同口径；写 "true" 会静默读假）。
        /// </summary>
        private static bool IsToggleOriginMarked(SkillDefV3 def)
        {
            // fix 批 5 · D-16（审察 B-8）：判据已提为公开单源 <see cref="SkillParamRules.IsToggleZoneOn"/>，
            // 本处**只转发**（禁在此另写 def.Toggle.Enabled || toggle_origin 的第二份判据体）；调用点不变。
            return SkillParamRules.IsToggleZoneOn(def);
        }

        /// <summary>
        /// 本定义是否带受击修饰键（`delivery_params.reactive_window == "1"`）。
        /// 读侧只认字面 "1"（与 `ReadsFlagToken` 同口径；写"true"会静默读假）。
        /// 片 B6-c：判据搬到 <see cref="SkillReactiveRules.IsReactiveModifierOn"/> 单源（lint 黄码与自动描述同口径）。
        /// </summary>
        private static bool IsReactiveModifierOn(SkillDefV3 def)
        {
            return SkillReactiveRules.IsReactiveModifierOn(def == null ? null : def.DeliveryParams);
        }

        /// <summary>
        /// §9.2（阻塞①真源修正）：处决窗口描述。**真源 = <see cref="SkillDefV3.FinisherWindow"/>**
        /// （Enabled / Trigger / HpThreshold / Multiplier / Execute），**不读** damage 块的
        /// `execute` / `hp_threshold` / `scale` —— 适配器（<c>ForgeToV3Adapter.ScanExecuteDamage</c>）
        /// 把处决语义收成技能级窗口后，damage 块的这两键已剥、scale 钉 "1"，
        /// 在块内读三个字段永远是零渲染（审察阻塞①的实证）。
        ///
        /// <para><b>措辞两分支（复审④）</b>：①「…时伤害提高 ×N（处决）」② execute 致死分支
        /// 「直接致死（致死额 = 当前 HP×50，不再乘倍率）」—— 运行时 execute 命中即走
        /// <see cref="SkillFinisherRules.LethalDamage"/>，**覆盖**倍率而不是叠加，所以文案必须写「不再乘倍率」。</para>
        ///
        /// <para><b>只渲染 Enabled &amp;&amp; Execute</b>（审察裁决口径）：未声明 execute 的窗口只是条件加伤，
        /// 本批不扩（保持「处决」语义单一）；3 条内置处决行 desc_auto 均为 false ⇒ 内置展示零影响。</para>
        ///
        /// <para><b>数字与运行时对齐</b>：倍率按 <see cref="SkillFinisherRules.MultiplierMin"/> /
        /// <see cref="SkillFinisherRules.MultiplierMax"/> 钳后展示（运行时同源钳制，脏值 1 = 不加伤）；
        /// 致死倍率取 <see cref="SkillFinisherRules.LethalDamageFactor"/> 常量（禁写死 50）。</para>
        /// </summary>
        private static string DescribeFinisherWindow(SkillDefV3 def)
        {
            var w = def == null ? null : def.FinisherWindow;
            // 描述补全批 C（§9 小单 3）：旧 guard 把「Enabled 但未声明 execute」整个吞掉 —— 但那条路径**可达**
            // （TryWriteExecuteToggle(def,false)（ForgePanelLayerMap:1113-1160）只拨 Execute=false 保留 Enabled；
            // G21 专属编辑器也能建 enabled=true/execute=false 窗口），而运行期倍率只吃 Enabled
            // （SkillFinisherRules.Evaluate → MaxPossibleFactor 均先判 Enabled）⇒ 条件加伤真实生效，
            // 不说话等于藏了一条真机制。故按 Enabled 放行，execute 决定尾句走「处决」还是「不致死」。
            if (w == null || !w.Enabled) return "";

            // 运行期 SkillFinisherRules.Evaluate：multiplier 脏值（NaN/±Inf/≤0）回落中性 1.0（= 无加伤）；
            // 非 execute 时整窗零效果 ⇒ 早退不出句（不印「…时（不致死）」空话）。execute 仍可独立触发致死，照渲。
            float multiplier = w.Multiplier;
            bool hasMultiplier = float.IsFinite(multiplier) && multiplier > 0f;
            if (!hasMultiplier && !w.Execute) return "";

            // 阈值脏值（≤0 / >100 / 非有限）时运行期残血分支判不成立：LowHp 整窗失效；Either 只剩失衡半句。
            // 未知枚举与 Staggered 同路（运行期 Evaluate 的 switch default 也是 staggered）。
            string hpText = FinisherHpText(w.HpThreshold);
            var sb = new StringBuilder();
            switch (w.Trigger)
            {
                case SkillFinisherTrigger.LowHp:
                    if (hpText == null) return "";
                    sb.Append("目标血量低于 ").Append(hpText).Append("% 时");
                    break;
                case SkillFinisherTrigger.Either:
                    sb.Append(hpText == null
                        ? "目标处于失衡（削韧硬直）时"
                        : "目标血量低于 " + hpText + "% 或处于失衡（削韧硬直）时");
                    break;
                default:
                    sb.Append("目标处于失衡（削韧硬直）时");
                    break;
            }

            if (hasMultiplier)
            {
                float shown = multiplier;
                if (shown < SkillFinisherRules.MultiplierMin) shown = SkillFinisherRules.MultiplierMin;
                if (shown > SkillFinisherRules.MultiplierMax) shown = SkillFinisherRules.MultiplierMax;
                sb.Append("伤害提高 ×").Append(FmtNum(shown));
            }
            if (w.Execute)
            {
                sb.Append("（处决）");
                sb.Append("；声明 execute 且目标非免疫（Boss/精英/玩家只吃倍率）时直接致死（致死额 = 当前 HP×")
                  .Append(FmtNum(SkillFinisherRules.LethalDamageFactor)).Append("，不再乘倍率）");
            }
            else
            {
                sb.Append("（不致死）");
            }
            return sb.ToString();
        }

        /// <summary>处决线百分数文本：0..1 比例写法 ×100；1..100 视为已写百分比；脏值 ⇒ null（不编造阈值）。</summary>
        private static string FinisherHpText(float hp)
        {
            if (!float.IsFinite(hp) || hp <= 0f || hp > 100f) return null;
            return hp >= 1f ? FmtNum(hp) : FmtNum(hp * 100f);
        }

        private static string DescribeCostCd(SkillDefV3 def)
        {
            var parts = new List<string>();
            if (def.Cd > 0f) parts.Add("冷却 " + FmtNum(def.Cd) + " 秒");
            if (def.CostSpirit > 0f) parts.Add("消耗 " + FmtNum(def.CostSpirit) + " 魂力");
            if (def.CostStamina > 0f) parts.Add("消耗 " + FmtNum(def.CostStamina) + " 体力");
            if (def.CostHp > 0f) parts.Add("消耗 " + FmtNum(def.CostHp) + " 生命");
            if (parts.Count == 0) return "";
            return string.Join("，", parts);
        }

        // ============================================================================================
        // 词表映射（单一真源：伤害类型 / 减益 / 增益 44 维 / 资源）
        // 卫生债（19单）：与 SkillForgeFieldLabels（控件标签）概念重复——本处是「组成语」（自动描述句子的谓词/宾语），
        // FieldLabels 是「控件标签」（编辑器左列/Select 显示值）；后期统一迁 FieldLabels，避免两套 switch 漂移。
        // ============================================================================================

        private static string TypeLabel(string wire)
        {
            // M8-20：单一真源迁移——伤害类型词表收口到 SkillForgeFieldLabels.DamageType（消二套 switch 漂移）；
            // 空串回退「物理」（自动描述句子宾语缺省语义），未知 wire 原样回退。
            if (string.IsNullOrEmpty(wire)) return "物理";
            return SkillForgeFieldLabels.DamageType(wire);
        }

        private static string ResourceLabel(string wire)
        {
            switch (wire)
            {
                case "hp": return "生命";
                case "spirit": return "魂力";
                case "stamina": return "体力";
                default: return wire;
            }
        }

        private static string DebuffLabel(string wire)
        {
            switch (wire)
            {
                case "slow": return "减速";
                case "attack_slow": return "降低攻击速度";
                case "vuln": return "易伤";
                case "stun": return "眩晕";
                case "taunt": return "嘲讽";
                case "dot": return "持续伤害";
                case "armor_break": return "破甲";
                case "root": return "束缚";
                default: return wire.Length == 0 ? "减益" : SkillForgeFieldLabels.Stat(wire);
            }
        }

        private static string StatLabel(string wire)
        {
            // 卫生债（05单）：35 分支 switch 与 StatusLedger 无编译期绑定，应改映射表（枚举改名静默回退英文）。
            switch (wire)
            {
                case "damage_pct": return "伤害加成";
                case "attack_pct": return "攻击加成";
                case "crit_chance_pct": return "暴击率";
                case "crit_damage_pct": return "暴击伤害";
                case "attack_speed_pct": return "攻击速度";
                case "move_speed_pct": return "移动速度";
                case "armor_pct": return "护甲加成";
                case "armor_flat": return "护甲";
                case "phys_res_pct": return "物理抗性";
                case "elem_res_pct": return "元素抗性";
                case "res_all_pct": return "全抗性";
                case "block_value": return "格挡值";
                case "block_reduce_pct": return "格挡减伤";
                case "fire_res_pct": return "火焰抗性";
                case "frost_res_pct": return "冰霜抗性";
                case "lightning_res_pct": return "雷电抗性";
                case "poison_res_pct": return "毒素抗性";
                case "lifesteal_pct": return "吸血";
                case "life_shield_pct": return "伤害转盾";
                // P0-3（元素转换）：与「伤害加成」区分——转换不改总伤
                case "damage_convert_pct": return "武器伤害转换";
                case "damage_convert_type": return "转换元素";
                case "spirit_max": return "魂力上限";
                case "spirit_regen": return "魂力回复";
                case "hp_regen": return "生命回复";
                case "hp_max_pct": return "生命上限";
                case "hp_max_flat": return "生命上限";
                case "cooldown_pct": return "冷却缩减";
                case "next_attack_pct": return "下一次攻击";
                case "shield_hp": return "护盾";
                case "stamina_max": return "体力上限";
                case "stamina_regen": return "体力回复";
                case "stamina_cost_pct": return "体力消耗";
                // 缺口清账波 3：体力定值直补（与「体力回复」区分——那是乘率，本项是点/秒）
                case "stamina_regen_flat": return "体力直补";
                // 缺口清账波 3：攻击体力消耗降低（与「体力消耗」区分——本项只作用于攻击且走次数通道）
                case "attack_stamina_cost_pct": return "攻击体力消耗";
                case "carry_weight": return "负重";
                case "swim_speed_pct": return "游泳速度";
                case "stagger_pct": return "削韧";
                case "knockback_pct": return "击退";
                case "affinity": return "亲和";
                case "fall_dmg_reduce_pct": return "坠落减伤";
                default:
                    // 描述批：**兑现 19 单记债的「统一迁 FieldLabels」**——本 switch 落到 default 时不再把 wire 原样
                    // 甩给玩家，而是回落到控件同一份词表（SkillForgeFieldLabels.Stat）。收益是整类而不是两键：
                    // 库内 desc_auto=true 的定义共 400 条，其中 36 条曾在这里漏成英文 wire
                    // （damage_taken_pct ×31、parry ×2、counter_attack ×1、spirit_cost_pct ×1、death_ward ×1），
                    // 现在全部有中文（death_ward → 死亡守护、hit_immune → 受击免疫）。
                    // 两处词表仍各写一份（上方 36 个 case 与 FieldLabels.Stat 逐字相同），彻底合并属 05 单卫生债，
                    // 本批只闭合「玩家看得见英文」这一面，不动既有文案（零回归）。
                    return wire.Length == 0 ? "增益" : SkillForgeFieldLabels.Stat(wire);
            }
        }

        // ============================================================================================
        // 组合 / 反应与数值格式化
        // ============================================================================================

        /// <summary>
        /// 潮湿反应注记（Valheim 原版 Wet：火 0.5× / 冰霜雷电 1.5×）。
        /// R3a2 / R4a：`secondary_type` / `secondary_ratio` 键机制已删且真删 ⇒ 只有主类型加注记
        /// （复合伤害占比注记 AppendComposite 随键删除）。
        /// </summary>
        private static void AppendWet(StringBuilder sb, string type)
        {
            AppendWetType(sb, type);
        }

        /// <summary>
        /// 潮湿反应效应词（**单一 switch 单源**，P3 §4.2）：火 ⇒「减半」/ 冰霜·雷电 ⇒「 1.5 倍」/ 其它 ⇒ 空串。
        /// <para>词形自带前导空格，是与单类型原句「（对潮湿目标 1.5 倍）」逐字一致的产物；归并句复用同一词形
        /// （「火焰」+「减半」、「冰霜、雷电」+「 1.5 倍」），**禁在别处另写 token**（禁「×1.5」）。</para>
        /// </summary>
        private static string WetEffectToken(string type)
        {
            switch (type)
            {
                case "fire":
                    return "减半";
                case "frost":
                case "lightning":
                    return " 1.5 倍";
                default:
                    return "";
            }
        }

        private static void AppendWetType(StringBuilder sb, string type)
        {
            string token = WetEffectToken(type);
            if (token.Length == 0) return;
            sb.Append("（对潮湿目标").Append(token).Append("）");
        }

        /// <summary>按序去重收集元素类型（归并句成员枚举用；同一类型只列一次）。</summary>
        private static void AddDistinctType(List<string> types, string type)
        {
            for (int i = 0; i < types.Count; i++)
            {
                if (string.Equals(types[i], type, StringComparison.Ordinal)) return;
            }
            types.Add(type);
        }

        /// <summary>元素类型列表 ⇒「火焰、雷电」（中文名一律走 <see cref="TypeLabel"/> 单源）。</summary>
        private static string TypeLabels(List<string> types)
        {
            var labels = new List<string>(types.Count);
            for (int i = 0; i < types.Count; i++) labels.Add(TypeLabel(types[i]));
            return string.Join("、", labels);
        }

        /// <summary>把伤害 scale 显示为倍率（如 1.5 → "1.5×"；缺省按 1.0）。</summary>
        private static string ScalePct(string raw, float fallback = 1f)
        {
            float v = ParseNum(raw);
            if (!HasNum(raw) || v <= 0f) v = fallback;
            return FmtNum(v) + "×";
        }

        /// <summary>
        /// v3.2 第 2 步：`base` 属性源人话（damage/dot 效果块，「护甲 × 3」类）。
        /// base 缺省/空/词表外/power → false（沿用旧「× 武器伤害」文案，零变化）；
        /// 词表单源 <see cref="StatSourceVocabulary"/>（与语法/lint/预算/运行时同一张表，禁散写）。
        /// </summary>
        private static bool TryGetStatBaseLabel(SkillDefPayloadV3 p, out string label)
        {
            label = "";
            if (p == null) return false;
            string wire = Get(p, StatSourceVocabulary.ParamKey);
            StatSourceKind kind;
            if (string.IsNullOrEmpty(wire) || !StatSourceVocabulary.TryParse(wire, out kind)
                || kind == StatSourceKind.Power)
            {
                return false;
            }
            label = StatSourceVocabulary.LabelOf(kind);
            return true;
        }

        /// <summary>伤害 scale 的纯数值（如 1.5 → "1.5"；非数字按 1）。</summary>
        private static string ScaleNum(string raw, float fallback = 1f)
        {
            float v = ParseNum(raw);
            if (!HasNum(raw) || v <= 0f) v = fallback;
            return FmtNum(v);
        }

        /// <summary>增益/减益数值带符号（百分比维度直接 +N%，非百分比带 + 原值）。</summary>
        private static string SignedPctOrValue(string stat, string raw)
        {
            return SignedPctOrValue(stat, ParseNum(raw));
        }

        private static string SignedPctOrValue(string stat, float v)
        {
            bool isPct = stat.EndsWith("_pct", StringComparison.Ordinal) || stat == "affinity" || stat == "lifesteal_pct";
            string sign = v >= 0f ? "+" : "";
            if (isPct) return sign + FmtNum(v) + "%";
            return sign + FmtNum(v);
        }

        private static string Get(SkillDefPayloadV3 p, string key)
        {
            if (p == null || p.Params == null) return "";
            string v;
            return p.Params.TryGetValue(key, out v) ? v : "";
        }

        private static string Get(Dictionary<string, string> map, string key)
        {
            if (map == null) return "";
            string v;
            return map.TryGetValue(key, out v) ? v : "";
        }

        private static bool HasNum(string raw)
        {
            // 卫生债（05单）：HasNum/ParseNum/FmtNum 与 SkillForgeBudget 重复，抽 SkillForgeParamFormat 复用 SkillDefV3Json.Fmt。
            float ignored;
            return SkillParamSyntax.TryParseNumber(raw, out ignored);
        }

        /// <summary>仅当键存在且值是可解析的正有限数（自动描述「≤0 不出句」门，与运行期 >0 才消费的口径同向）。</summary>
        private static bool HasPositive(string raw)
        {
            float v;
            return SkillParamSyntax.TryParseNumber(raw, out v) && v > 0f;
        }

        private static float ParseNum(string raw)
        {
            float v;
            return SkillParamSyntax.TryParseNumber(raw, out v) ? v : 0f;
        }

        /// <summary>
        /// wire 串归一（trim + 小写）；与 SkillCostRules 的 Norm 同口径，供本类内少数大写敏感比较用。
        /// 已知分歧（记债 G1）：本层小写化后比较，运行时 flag 比较是**大小写敏感**的（SkillPayloadExecutor.cs:883-884
        /// 用 == 直比原文）；语法层只收小写标识符（契约 §8.3 口径提示），大写变体在合法载荷里不可达，故零影响。
        /// </summary>
        private static string Norm(string raw)
        {
            return raw == null ? "" : raw.Trim().ToLowerInvariant();
        }

        private static string FmtOr(string raw, string fallback)
        {
            float v;
            if (SkillParamSyntax.TryParseNumber(raw, out v)) return FmtNum(v);
            return fallback;
        }

        private static string FmtNum(float v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
