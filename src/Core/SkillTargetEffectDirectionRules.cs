using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 效果方向三分类（「语义荒谬」收紧批单源表，见 <see cref="SkillTargetEffectDirectionRules.PayloadDirection"/>）。
    /// </summary>
    public enum SkillEffectDirection
    {
        /// <summary>中性（位移 / 召唤 / 转移类载荷，不表达「给谁好/坏」）。</summary>
        Neutral,
        /// <summary>敌对方向：<c>damage</c> / <c>dot</c> / <c>apply_debuff</c>。</summary>
        Hostile,
        /// <summary>友方方向：<c>apply_buff</c> / <c>heal_resource</c> / <c>cleanse</c>。</summary>
        Friendly
    }

    /// <summary>
    /// 语义荒谬收紧批（S1 / S2 / S3 / S4 / S9）判据单源（纯核心层，lint 与 xUnit 共读，禁在别处另写一份名单）。
    /// <para>口径来自 `.scratch/forge-combo-sweep/semantic-rules-design.md`（pro 设计）+ 尘拍板严重度：</para>
    /// <list type="bullet">
    /// <item>S1 <c>self × 敌对方向</c>（窄判据：仅「有效立即投送」）⇒ 黄 <c>self_target_hostile_effect</c>；</item>
    /// <item>S2 <c>allies_radius × 敌对方向</c>（窄判据：仅「有效立即投送」）⇒ 红 <c>allies_target_hostile_effect</c>；
    /// 外加第 2 轮尘拍板补口：<c>敌选区 × creature_filter∈{friendly,all,tamed} × 伤害/持续伤害（仅 damage/dot，不含 apply_debuff）</c>
    /// 也走同一个红码（另一种「打队友」写法，见 <see cref="HasDamageOrDotPayload"/>）；</item>
    /// <item>S3 <c>敌方选区 × 纯友方方向</c>（窄判据：仅「有效立即投送」∧ 非 friendly/all/tamed 过滤 ∧ 纯友方）⇒ 黄 <c>enemy_target_friendly_effect</c>；</item>
    /// <item>S4 <c>apply_debuff</c> 已归敌对方向 ⇒ 复用 S1/S2 两码；<c>teleport_targets</c> 方向中性（不算荒谬）。</item>
    /// </list>
    /// <para><b>为什么必须看投送逃逸口</b>：v3 的 <c>targeting</c> 只是「选区落在谁身上」，效果最终打给谁由投送 / 修饰键决定 ——
    /// 内置 130 条「self × 敌对方向」全是重定向（empower 打被攻击者 / 受击反击打回攻击者 / dash 冲刺打落点 / zone 打进入者），
    /// 朴素谓词（不看投送）会把它们全报出来，直接破「内置零命中」硬锁。</para>
    /// <para><b>「有效立即投送」为什么不能只看 <c>Delivery==Instant</c></b>：v4→v3 适配器（ForgeToV3Adapter）把
    /// <c>trigger=reactive_window</c> 出料成「载体投送（常为 Instant）+ <c>delivery_params.reactive_window="1"</c>」修饰键
    /// （<c>ForgeToV3Adapter.cs</c> 片 B6-a 乙案）；<c>trigger=channel_hold</c> 同构（<c>channel_hold="1"</c>）。
    /// ⇒ 判据改读两个既有 Core 单源助手 <see cref="SkillReactiveRules.IsReactiveRow"/> /
    /// <see cref="SkillChannelCarrierRules.IsChannelRow"/>（与运行期 <c>DeliveryPlan.IsReactive/IsChannel</c> 同口径）。</para>
    /// </summary>
    public static class SkillTargetEffectDirectionRules
    {
        /// <summary>`target_params` 里生物过滤的键名（与 <c>SkillTargetVocabulary</c> 同一字面量）。</summary>
        public const string CreatureFilterParamKey = "creature_filter";

        /// <summary>是否「敌方选区」的五种 targeting（`enemy_front_single` / `enemy_cone` / `enemy_circle_self` / `enemy_circle_point` / `enemy_line`）。</summary>
        public static bool IsEnemyTargeting(SkillTargeting targeting)
        {
            switch (targeting)
            {
                case SkillTargeting.EnemyFrontSingle:
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.EnemyLine:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 效果方向表（单源）：敌对 = <c>damage</c>/<c>dot</c>/<c>apply_debuff</c>；友方 = <c>apply_buff</c>/<c>heal_resource</c>/<c>cleanse</c>；
        /// 其余（<c>summon</c>/<c>teleport_targets</c>/<c>ally_damage_share</c>/<c>damage_redirect</c>/<c>break_terrain</c>/…）= 中性。
        /// </summary>
        public static SkillEffectDirection PayloadDirection(SkillPayloadKind kind)
        {
            switch (kind)
            {
                case SkillPayloadKind.Damage:
                case SkillPayloadKind.Dot:
                case SkillPayloadKind.ApplyDebuff:
                    return SkillEffectDirection.Hostile;
                case SkillPayloadKind.ApplyBuff:
                case SkillPayloadKind.HealResource:
                case SkillPayloadKind.Cleanse:
                    return SkillEffectDirection.Friendly;
                default:
                    return SkillEffectDirection.Neutral;
            }
        }

        /// <summary>是否含至少一个敌对方向载荷（damage / dot / apply_debuff）。</summary>
        public static bool HasHostilePayload(IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null) continue;
                if (PayloadDirection(p.Kind) == SkillEffectDirection.Hostile) return true;
            }
            return false;
        }

        /// <summary>
        /// 是否「纯友方效果」：至少一个友方方向载荷，且**一个敌对方向载荷都没有**。
        /// <para>中性载荷（召唤/位移等）不阻断 —— 它们是搭头，友方效果仍会落在敌人身上；
        /// 必须排除「减益敌人 + 增益友军」的混合战吼（例如内置 <c>W11_A03a</c> 型，敌对载荷在场即不判 S3）。</para>
        /// </summary>
        public static bool HasOnlyFriendlyPayload(IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            if (payloads == null) return false;
            bool anyFriendly = false;
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null) continue;
                SkillEffectDirection dir = PayloadDirection(p.Kind);
                if (dir == SkillEffectDirection.Hostile) return false;
                if (dir == SkillEffectDirection.Friendly) anyFriendly = true;
            }
            return anyFriendly;
        }

        /// <summary>
        /// 是否含「伤害类」载荷：<b>仅</b> <c>damage</c> / <c>dot</c>（**刻意不含 `apply_debuff`**）。
        /// <para>专供「敌选区 + 友向过滤（friendly/all/tamed）」这一格的打队友红（复用 <c>allies_target_hostile_effect</c>）：
        /// 那个写法语义就是「只选友军」，带真伤害/持续伤害就是把队友当敌人打；但 <c>apply_debuff</c> 属于一种
        /// 合法用法 —— 内置换位技「王车易位」（<c>SHARED_CASTLE</c>）就是 <c>enemy_circle_self</c> +
        /// <c>creature_filter=friendly</c> + <c>apply_debuff(taunt)</c>（嘲讽沿途敌人），把它算敌对会误红合法技能。
        /// </para>
        /// </summary>
        public static bool HasDamageOrDotPayload(IReadOnlyList<SkillDefPayloadV3> payloads)
        {
            if (payloads == null) return false;
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 p = payloads[i];
                if (p == null) continue;
                if (p.Kind == SkillPayloadKind.Damage || p.Kind == SkillPayloadKind.Dot) return true;
            }
            return false;
        }

        /// <summary>
        /// `target_params.creature_filter` 是否把选区翻成友方（`friendly` / `all` / `tamed`）⇒ S3 旁路。
        /// <para>解析走词表单源 <see cref="SkillTargetVocabulary.TryParseCreatureFilter"/>（→ <see cref="SkillCreatureFactionRules.TryParse"/>）；
        /// 缺键 / 解析不出 ⇒ 视为敌方侧（`auto` 缺省口径）。派系词（undead 等）按设计口径也归敌方侧（只有显式三词旁路）。</para>
        /// </summary>
        public static bool IsFriendlyFacingCreatureFilter(IDictionary<string, string> targetParams)
        {
            if (targetParams == null) return false;
            string raw;
            if (!targetParams.TryGetValue(CreatureFilterParamKey, out raw) || string.IsNullOrEmpty(raw)) return false;
            SkillTargetFilter filter;
            if (!SkillTargetVocabulary.TryParseCreatureFilter(raw, out filter)) return false;
            return filter == SkillTargetFilter.Friendly
                   || filter == SkillTargetFilter.All
                   || filter == SkillTargetFilter.Tamed;
        }

        /// <summary>
        /// 「有效立即投送」= 没有任何重定向逃逸：<c>Delivery==Instant</c>，且不带受击修饰键 / 引导修饰键。
        /// <para>逃逸全集（命中任一即不判方向）：投送枚举的 Empower / ReactiveWindow / DashMove / PersistentZone /
        /// ChannelHold / Projectile / ChainJump（后两者在 self/allies 下的语义待确认，设计口径暂不判），
        /// 以及 v3 修饰键形态的受击（<c>reactive_window=1</c>）与引导（<c>channel_hold=1</c>）。</para>
        /// </summary>
        public static bool IsImmediateDelivery(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.Delivery != SkillDelivery.Instant) return false;
            if (SkillReactiveRules.IsReactiveRow(def.Delivery, def.DeliveryParams)) return false;
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)) return false;
            return true;
        }

        /// <summary>
        /// 「完全相同块」窄判据（S9 黄 <c>duplicate_payload_block</c>）：
        /// kind 相同、params 逐键同值（**忽略空值项**：`stat2=""` 与「未写」视同）、块级 timing 相同、块级曲线相同；
        /// 带块级条件（<see cref="SkillDefPayloadV3.Condition"/>）或嵌套子技能（<see cref="SkillDefPayloadV3.Nested"/>）的块
        /// 不参与比较（它们是语义不同的两块，不是冗余）。
        /// </summary>
        public static bool IsSamePayloadBlock(SkillDefPayloadV3 a, SkillDefPayloadV3 b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            if (a.Kind != b.Kind) return false;
            if (a.Condition != null || b.Condition != null) return false;
            if (a.Nested != null || b.Nested != null) return false;
            if (!string.Equals(NormalizeTiming(a.Timing), NormalizeTiming(b.Timing), StringComparison.Ordinal)) return false;
            if (!SameCurve(a.ScaleByChannel, b.ScaleByChannel)) return false;
            return SameParamBag(a.Params, b.Params);
        }

        private static string NormalizeTiming(string raw)
        {
            return string.IsNullOrEmpty(raw) ? "" : raw.Trim();
        }

        private static bool SameCurve(SkillDefCurveV3 a, SkillDefCurveV3 b)
        {
            bool an = a == null;
            bool bn = b == null;
            if (an || bn) return an && bn;
            return a.Kind == b.Kind
                   && a.Rate.Equals(b.Rate)
                   && a.Cap.Equals(b.Cap);
        }

        /// <summary>params 逐键同值（忽略 null / 空串值项；键集合必须一致）。</summary>
        private static bool SameParamBag(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            int countA = CountMeaningful(a);
            int countB = CountMeaningful(b);
            if (countA != countB) return false;
            if (countA == 0) return true;
            foreach (KeyValuePair<string, string> kv in a)
            {
                if (IsMeaningful(kv.Value) == false) continue;
                string other;
                if (b == null || !b.TryGetValue(kv.Key, out other)) return false;
                if (!IsMeaningful(other)) return false;
                if (!string.Equals(kv.Value, other, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static int CountMeaningful(Dictionary<string, string> dict)
        {
            if (dict == null) return 0;
            int n = 0;
            foreach (KeyValuePair<string, string> kv in dict)
            {
                if (IsMeaningful(kv.Value)) n++;
            }
            return n;
        }

        private static bool IsMeaningful(string value)
        {
            return !string.IsNullOrEmpty(value);
        }
    }
}
