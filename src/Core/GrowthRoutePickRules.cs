using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B1（2026-12-23）选技池灰原因 / 折叠 / 变体兄弟提示（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §5.4 / §6.4 / §10 Q5/Q8/Q9/Q10 + Q9 补充（2026-12-23 尘拍板）：
    //   同一 variant_group 可排多个槽，但添加后要在成长路线上那个变体技能上提示「已有变体存在」。
    //
    // 判据单源转调（禁另写第二份）：
    //   · 已学会       ⇒ SkillLearnedGate.Classify（id 优先 / 名字别名兜底）
    //   · 最低年份门槛 ⇒ MonsterScalingRules.RingTierIndex + RingTierNames（**原始 SlotCap**，Q10）
    //   · 档位钳制     ⇒ SkillForgeDesignYearRules.ClampSlot（0/越界 ⇒ 1）
    //   · 同组兄弟被占 ⇒ SkillGrantRules.BlockedGroupsOf（与随机池同一判据）
    // 零 Unity / BepInEx 依赖；零 catch；纯静态无状态。
    // ============================================================================================

    /// <summary>选技界面灰行原因（spec §5.4）。</summary>
    public enum GrowthRoutePickReason
    {
        /// <summary>可选。</summary>
        None = 0,
        /// <summary>已学会（SkillLearnedGate.Classify 非 New）。</summary>
        AlreadyLearned = 1,
        /// <summary>已在路线其它槽（按 skillId 判；同槽当前选中不算）。</summary>
        AlreadyInRoute = 2,
        /// <summary>最低年份门槛未达到（用原始 SlotCap 判，Q10）。</summary>
        MinYearUnmet = 3,
        /// <summary>第 7 槽固定为武魂真身。</summary>
        ReservedSlot = 4,
        /// <summary>他人作品（owner 过滤后通常不在池里；UI 直读库展示用）。</summary>
        OwnerRestricted = 5,
        /// <summary>acquire_mode=manual（仅服主直授）不进路线可选（Q5）。</summary>
        ManualOnly = 6,
        /// <summary>定义已不存在（仅展示路线里残留的旧条目时用）。</summary>
        DefinitionMissing = 7
    }

    /// <summary>
    /// 选技界面的「已学」输入项：与 <see cref="LearnedSkillKey"/> 同形 + 已学技能所在魂技位
    /// （用于「已学会 · 第{slot}魂技」文案；0 = 槽号未知）。
    /// </summary>
    public sealed class GrowthRouteLearnedRef
    {
        public string SkillId = "";
        public string Name = "";
        public string AliasName = "";
        public int Slot;

        /// <summary>投影到已学门单源键（只带身份三字段）。</summary>
        public LearnedSkillKey ToKey()
        {
            return new LearnedSkillKey { SkillId = SkillId ?? "", Name = Name ?? "", AliasName = AliasName ?? "" };
        }

        /// <summary>批量投影（null 安全）。</summary>
        public static List<LearnedSkillKey> ToKeys(IList<GrowthRouteLearnedRef> refs)
        {
            var keys = new List<LearnedSkillKey>();
            if (refs == null) return keys;
            for (int i = 0; i < refs.Count; i++)
            {
                if (refs[i] != null) keys.Add(refs[i].ToKey());
            }
            return keys;
        }
    }

    /// <summary>一次选技评估结果（灰原因 + 显示文案 zh/en）。</summary>
    public sealed class GrowthRoutePickStatus
    {
        public GrowthRoutePickReason Reason;
        /// <summary>相关槽号：AlreadyInRoute = 路线别槽号；AlreadyLearned = 已学技能槽号（0 = 未知）。</summary>
        public int OtherSlot;
        /// <summary>MinYearUnmet：技能最低年份档（tier 索引）与原始槽上限年。</summary>
        public int MinYear;
        public int SlotTier;
        public int SlotCapRaw;
        public string TextZh = "";
        public string TextEn = "";

        /// <summary>是否不可选（灰行）。</summary>
        public bool IsBlocked
        {
            get { return Reason != GrowthRoutePickReason.None; }
        }
    }

    /// <summary>变体兄弟提示（Q9 补充：同 variant_group 已排在别的槽 / 已学同组 ⇒ 该技能上提示「已有变体存在」）。</summary>
    public readonly struct GrowthRouteVariantHint
    {
        public readonly bool HasSibling;
        public readonly string VariantGroup;
        /// <summary>命中的同组兄弟所在路线槽号（0 = 来自已学同组）。</summary>
        public readonly int OtherSlot;
        /// <summary>命中的同组兄弟 skillId（已学同组时为空串）。</summary>
        public readonly string OtherSkillId;
        /// <summary>提示主文案（逐字「已有变体存在」/「A variant already exists」）。</summary>
        public readonly string HintZh;
        public readonly string HintEn;
        /// <summary>带出处的说明（唯一/同组槽/已学同组）。</summary>
        public readonly string DetailZh;

        public GrowthRouteVariantHint(bool hasSibling, string variantGroup, int otherSlot, string otherSkillId,
            string hintZh, string hintEn, string detailZh)
        {
            HasSibling = hasSibling;
            VariantGroup = variantGroup ?? "";
            OtherSlot = otherSlot;
            OtherSkillId = otherSkillId ?? "";
            HintZh = hintZh ?? "";
            HintEn = hintEn ?? "";
            DetailZh = detailZh ?? "";
        }
    }

    public static class GrowthRoutePickRules
    {
        /// <summary>变体兄弟提示逐字主文案（Q9 补充 · 尘 2026-12-23 拍板）。</summary>
        public const string VariantSiblingHintZh = "已有变体存在";
        public const string VariantSiblingHintEn = "A variant already exists";

        private static readonly string[] RingTierNamesEn = { "Decade", "Century", "Millennium", "Ten-thousand-year", "Hundred-thousand-year", "Million-year" };

        /// <summary>
        /// 选技池单项评估（判定顺序固定：保留槽 → 定义缺失 → owner → manual → 已学会 → 已在路线 → 最低年份 → 可选）。
        /// </summary>
        /// <param name="entry">池条目（取自当前武魂授予池，已按 owner 过滤）。</param>
        /// <param name="slot">目标槽位（1..9；7 = 保留槽）。</param>
        /// <param name="route">当前路线（同槽当前选中不算「已在路线」）。</param>
        /// <param name="learned">已学列表（可带槽号用于文案）。</param>
        /// <param name="slotCapRaw">本槽原始上限年（<see cref="SkillForgeIntegralRules.SlotCap"/>；判门槛用原始值，Q10）。</param>
        /// <param name="slotCapBonus">本槽体质后上限年（显示/预览用；不参与门槛判定）。</param>
        /// <param name="def">技能定义（用于 acquire_mode=manual 判定；可 null）。</param>
        /// <param name="viewerOwnerId">看图者 owner id（null = 池已过滤，不判 owner；非 null 时判陌生 owner）。</param>
        public static GrowthRoutePickStatus Evaluate(
            SkillGrantEntry entry,
            int slot,
            GrowthRouteState route,
            IList<GrowthRouteLearnedRef> learned,
            int slotCapRaw,
            int slotCapBonus,
            SkillDefV3 def = null,
            string viewerOwnerId = null)
        {
            var status = new GrowthRoutePickStatus
            {
                Reason = GrowthRoutePickReason.None,
                SlotTier = Math.Max(0, MonsterScalingRules.RingTierIndex(Math.Max(0, slotCapRaw))),
                SlotCapRaw = slotCapRaw
            };

            if (slot < 1 || slot > GrowthRouteRules.SlotCount || slot == GrowthRouteRules.TrueBodySlot)
            {
                status.Reason = GrowthRoutePickReason.ReservedSlot;
                FillText(status);
                return status;
            }

            if (entry == null)
            {
                status.Reason = GrowthRoutePickReason.DefinitionMissing;
                FillText(status);
                return status;
            }

            if (IsOwnerRestricted(entry, def, viewerOwnerId))
            {
                status.Reason = GrowthRoutePickReason.OwnerRestricted;
                FillText(status);
                return status;
            }

            if (def != null && def.AcquireMode == SkillDefAcquireMode.Manual)
            {
                status.Reason = GrowthRoutePickReason.ManualOnly;
                FillText(status);
                return status;
            }

            List<LearnedSkillKey> keys = GrowthRouteLearnedRef.ToKeys(learned);
            if (SkillLearnedGate.Classify(entry, keys) != LearnedGateOutcome.New)
            {
                status.Reason = GrowthRoutePickReason.AlreadyLearned;
                status.OtherSlot = FindLearnedSlot(learned, entry);
                FillText(status);
                return status;
            }

            int otherSlot = FindRouteSlot(route, entry.SkillId, slot);
            if (otherSlot > 0)
            {
                status.Reason = GrowthRoutePickReason.AlreadyInRoute;
                status.OtherSlot = otherSlot;
                FillText(status);
                return status;
            }

            if (entry.MinYear > 0 && MonsterScalingRules.RingTierIndex(Math.Max(0, slotCapRaw)) < entry.MinYear)
            {
                status.Reason = GrowthRoutePickReason.MinYearUnmet;
                status.MinYear = entry.MinYear;
                FillText(status);
                return status;
            }

            FillText(status);
            return status;
        }

        /// <summary>路线里除 <paramref name="exceptSlot"/> 外是否已有该 skillId（按 id Ordinal 判；返回命中的最新小槽号，0 = 无）。</summary>
        public static int FindRouteSlot(GrowthRouteState route, string skillId, int exceptSlot)
        {
            if (route == null || string.IsNullOrEmpty(skillId)) return 0;
            for (int s = 1; s <= GrowthRouteRules.SlotCount; s++)
            {
                if (s == GrowthRouteRules.TrueBodySlot || s == exceptSlot) continue;
                if (string.Equals(GrowthRouteRules.GetSlot(route.Slots, s), skillId, StringComparison.Ordinal)) return s;
            }
            return 0;
        }

        private static bool IsOwnerRestricted(SkillGrantEntry entry, SkillDefV3 def, string viewerOwnerId)
        {
            string owner = entry.OwnerId ?? "";
            if (owner.Length == 0 && def != null) owner = def.OwnerId ?? "";
            if (owner.Length == 0) return false;
            if (viewerOwnerId == null) return false;   // 池已按 owner 过滤 ⇒ 不判
            return !string.Equals(owner, viewerOwnerId, StringComparison.Ordinal);
        }

        private static int FindLearnedSlot(IList<GrowthRouteLearnedRef> learned, SkillGrantEntry entry)
        {
            if (learned == null || entry == null) return 0;
            string id = entry.SkillId ?? "";
            if (id.Length > 0)
            {
                for (int i = 0; i < learned.Count; i++)
                {
                    GrowthRouteLearnedRef r = learned[i];
                    if (r != null && string.Equals(r.SkillId ?? "", id, StringComparison.Ordinal)) return r.Slot;
                }
            }
            string name = entry.Name ?? "";
            if (name.Length == 0) return 0;
            for (int i = 0; i < learned.Count; i++)
            {
                GrowthRouteLearnedRef r = learned[i];
                if (r == null) continue;
                bool hit = string.Equals(r.Name ?? "", name, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(r.AliasName) && string.Equals(r.AliasName, name, StringComparison.Ordinal));
                if (hit) return r.Slot;
            }
            return 0;
        }

        private static void FillText(GrowthRoutePickStatus status)
        {
            int slot = status.OtherSlot;
            switch (status.Reason)
            {
                case GrowthRoutePickReason.None:
                    status.TextZh = "";
                    status.TextEn = "";
                    return;
                case GrowthRoutePickReason.AlreadyLearned:
                    status.TextZh = slot > 0
                        ? "已学会 · 第" + slot.ToString(CultureInfo.InvariantCulture) + "魂技"
                        : "已学会";
                    status.TextEn = slot > 0
                        ? "Already learned · Skill slot " + slot.ToString(CultureInfo.InvariantCulture)
                        : "Already learned";
                    return;
                case GrowthRoutePickReason.AlreadyInRoute:
                    status.TextZh = "已在路线中 · 第" + slot.ToString(CultureInfo.InvariantCulture) + "魂技";
                    status.TextEn = "Already in route · Skill slot " + slot.ToString(CultureInfo.InvariantCulture);
                    return;
                case GrowthRoutePickReason.MinYearUnmet:
                {
                    int tier = ClampTier(status.MinYear);
                    int slotTier = ClampTier(status.SlotTier);
                    status.TextZh = "最低年份 " + MonsterScalingRules.RingTierNames[tier] + " 未达到（本槽上限 "
                        + status.SlotCapRaw.ToString(CultureInfo.InvariantCulture) + " 年＝"
                        + MonsterScalingRules.RingTierNames[slotTier] + "档）";
                    status.TextEn = "Minimum year " + RingTierNamesEn[tier] + " not met (slot cap "
                        + status.SlotCapRaw.ToString(CultureInfo.InvariantCulture) + " y = " + RingTierNamesEn[slotTier] + " tier)";
                    return;
                }
                case GrowthRoutePickReason.ReservedSlot:
                    status.TextZh = "第 7 魂技固定为武魂真身";
                    status.TextEn = "Skill slot 7 is reserved for the martial soul true body";
                    return;
                case GrowthRoutePickReason.OwnerRestricted:
                    status.TextZh = "他人作品，无法获得";
                    status.TextEn = "Another author's work — unavailable";
                    return;
                case GrowthRoutePickReason.ManualOnly:
                    status.TextZh = "仅服主直授，不进路线可选";
                    status.TextEn = "Manual grant only — not selectable for routes";
                    return;
                default:
                    status.TextZh = "定义已不存在";
                    status.TextEn = "Definition no longer exists";
                    return;
            }
        }

        private static int ClampTier(int tier)
        {
            if (tier < 0) return 0;
            return tier >= MonsterScalingRules.RingTierNames.Length ? MonsterScalingRules.RingTierNames.Length - 1 : tier;
        }

        // ---------------- 「只看可选」过滤 / 折叠 / 排序 / 档位 ----------------

        /// <summary>灰行是否显示：勾「只看可选」时隐藏被挡行；未勾时灰行仍带原因展示（spec §5.4）。</summary>
        public static bool IsRowVisible(GrowthRoutePickStatus status, bool onlyPickable)
        {
            if (!onlyPickable) return true;
            return status != null && !status.IsBlocked;
        }

        /// <summary>技能预设魂环年限档位（entry.CsvSlot ← def.Slot；0/越界 ⇒ 1，与工坊档位同钳）。</summary>
        public static int TierSlotOf(SkillGrantEntry entry)
        {
            return SkillForgeDesignYearRules.ClampSlot(entry != null ? entry.CsvSlot : 0);
        }

        /// <summary>默认展开判据：档位 ≤ 当前槽位档（v3 口径：符合档位展开、更高档收起）。</summary>
        public static bool DefaultExpanded(int tierSlot, int targetSlot)
        {
            return SkillForgeDesignYearRules.ClampSlot(tierSlot) <= SkillForgeDesignYearRules.ClampSlot(targetSlot);
        }

        /// <summary>是否「当前槽位档」（段头高亮 + ▶ 当前槽位档；可收起，标记保留，Q8）。</summary>
        public static bool IsCurrentTier(int tierSlot, int targetSlot)
        {
            return SkillForgeDesignYearRules.ClampSlot(tierSlot) == SkillForgeDesignYearRules.ClampSlot(targetSlot);
        }

        /// <summary>
        /// 选技池稳定排序：按预设档位升序（同档保持池内原序，便于测试与 UI 稳定渲染）；null 项跳过。
        /// </summary>
        public static List<SkillGrantEntry> SortByTierStable(IReadOnlyList<SkillGrantEntry> pool)
        {
            var result = new List<SkillGrantEntry>();
            if (pool == null) return result;
            for (int tier = 1; tier <= GrowthRouteRules.SlotCount; tier++)
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    SkillGrantEntry e = pool[i];
                    if (e == null) continue;
                    if (TierSlotOf(e) == tier) result.Add(e);
                }
            }
            return result;
        }

        // ---------------- Q9 补充：变体兄弟提示 ----------------

        /// <summary>
        /// 变体兄弟提示规则（Q9 补充 · 尘 2026-12-23 拍板）：
        /// 同一 variant_group 可排多个槽（不额外拦），但添加后若路线别的槽已有同组兄弟，
        /// （或已学技能里已有同组兄弟）⇒ 返回 HasSibling=true + 逐字提示「已有变体存在」。
        /// </summary>
        /// <param name="entry">被提示的那条技能（必须带非空 VariantGroup）。</param>
        /// <param name="slot">它所在的路线槽（查兄弟时跳过本槽）。</param>
        /// <param name="route">当前路线。</param>
        /// <param name="pool">当前武魂池（用 skillId 反查兄弟的 VariantGroup）。</param>
        /// <param name="learned">可选：已学列表（同组已学也提示；entry 自己已学不算）。</param>
        public static GrowthRouteVariantHint VariantSiblingHint(
            SkillGrantEntry entry,
            int slot,
            GrowthRouteState route,
            IReadOnlyList<SkillGrantEntry> pool,
            IList<GrowthRouteLearnedRef> learned = null)
        {
            var none = new GrowthRouteVariantHint(false, "", 0, "", "", "", "");
            if (entry == null || string.IsNullOrEmpty(entry.VariantGroup)) return none;

            if (route != null)
            {
                for (int s = 1; s <= GrowthRouteRules.SlotCount; s++)
                {
                    if (s == GrowthRouteRules.TrueBodySlot || s == slot) continue;
                    string otherId = GrowthRouteRules.GetSlot(route.Slots, s);
                    if (string.IsNullOrEmpty(otherId)) continue;
                    if (string.Equals(otherId, entry.SkillId ?? "", StringComparison.Ordinal)) continue;
                    SkillGrantEntry other = GrowthRouteGrantRules.FindEntryById(pool, otherId);
                    if (other == null) continue;
                    if (!string.Equals(other.VariantGroup ?? "", entry.VariantGroup, StringComparison.Ordinal)) continue;
                    return MakeHint(entry.VariantGroup, s, otherId, "第" + s.ToString(CultureInfo.InvariantCulture) + "魂技");
                }
            }

            if (learned != null && learned.Count > 0)
            {
                List<LearnedSkillKey> keys = GrowthRouteLearnedRef.ToKeys(learned);
                if (SkillLearnedGate.Classify(entry, keys) == LearnedGateOutcome.New)
                {
                    HashSet<string> blocked = SkillGrantRules.BlockedGroupsOf(pool, keys);
                    if (blocked.Contains(entry.VariantGroup))
                        return MakeHint(entry.VariantGroup, 0, "", "已学会");
                }
            }
            return none;
        }

        private static GrowthRouteVariantHint MakeHint(string variantGroup, int otherSlot, string otherSkillId, string whereZh)
        {
            return new GrowthRouteVariantHint(
                true, variantGroup, otherSlot, otherSkillId,
                VariantSiblingHintZh, VariantSiblingHintEn,
                VariantSiblingHintZh + " · " + whereZh);
        }

        // ============================================================================================
        // B15（2026-12-23 尘拍板）：选技行「类别徽章」——把「主动/被动」细化成「主动·伤害」等。
        //   · 纯函数，零 Unity / 零状态：扫 def.Payloads + def.Empower?.AttackPayload 的 Kind + Delivery；
        //   · 实读 v4 全库 active 技能（1082 条里 578 条 active）确认载荷种类全集：
        //     damage / dot / apply_buff / apply_debuff / heal_resource / cleanse / ally_damage_share /
        //     damage_redirect / set_cooldown_or_flag / dash（适配器落 Delivery=DashMove）/ break_terrain /
        //     foot_platform / air_jump；empower 剑气经适配器落 Empower.AttackPayload=LaunchProjectile。
        //     v4 的 W08_A07a（瞄准）无任何 payload ⇒ 类别空 ⇒ 文案退回旧「主动」。
        //   · 多类别按下列固定优先级取主类别（伤害 > 增益 > 减益 > 治疗 > 净化 > 召唤 > 传送 > 辅助 > 位移 > 功能）。
        // ============================================================================================

        public const string CategoryDamageZh = "伤害";
        public const string CategoryBuffZh = "增益";
        public const string CategoryDebuffZh = "减益";
        public const string CategoryHealZh = "治疗";
        public const string CategoryCleanseZh = "净化";
        public const string CategorySummonZh = "召唤";
        public const string CategoryTeleportZh = "传送";
        public const string CategorySupportZh = "辅助";
        public const string CategoryMoveZh = "位移";
        public const string CategoryUtilityZh = "功能";

        private const int CatBitDamage = 1 << 0;
        private const int CatBitBuff = 1 << 1;
        private const int CatBitDebuff = 1 << 2;
        private const int CatBitHeal = 1 << 3;
        private const int CatBitCleanse = 1 << 4;
        private const int CatBitSummon = 1 << 5;
        private const int CatBitTeleport = 1 << 6;
        private const int CatBitSupport = 1 << 7;
        private const int CatBitMove = 1 << 8;
        private const int CatBitUtility = 1 << 9;

        /// <summary>
        /// B15：从技能定义的载荷（+投送形态）推「类别」中文标签（伤害/增益/减益/治疗/净化/召唤/传送/辅助/位移/功能）。
        /// 无任何可识别载荷且非位移投送 ⇒ 空串（调用方保持旧文案）。
        /// </summary>
        public static string PayloadCategoryZh(SkillDefV3 def)
        {
            if (def == null) return "";
            int bits = 0;
            if (def.Delivery == SkillDelivery.DashMove) bits |= CatBitMove;
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    SkillDefPayloadV3 p = def.Payloads[i];
                    if (p != null) bits |= CategoryBitOf(p.Kind);
                }
            }
            if (def.Empower != null && def.Empower.AttackPayload != null)
                bits |= CategoryBitOf(def.Empower.AttackPayload.Kind);
            if ((bits & CatBitDamage) != 0) return CategoryDamageZh;
            if ((bits & CatBitBuff) != 0) return CategoryBuffZh;
            if ((bits & CatBitDebuff) != 0) return CategoryDebuffZh;
            if ((bits & CatBitHeal) != 0) return CategoryHealZh;
            if ((bits & CatBitCleanse) != 0) return CategoryCleanseZh;
            if ((bits & CatBitSummon) != 0) return CategorySummonZh;
            if ((bits & CatBitTeleport) != 0) return CategoryTeleportZh;
            if ((bits & CatBitSupport) != 0) return CategorySupportZh;
            if ((bits & CatBitMove) != 0) return CategoryMoveZh;
            if ((bits & CatBitUtility) != 0) return CategoryUtilityZh;
            return "";
        }

        private static int CategoryBitOf(SkillPayloadKind kind)
        {
            switch (kind)
            {
                case SkillPayloadKind.Damage:
                case SkillPayloadKind.Dot:
                case SkillPayloadKind.LaunchProjectile:
                    return CatBitDamage;
                case SkillPayloadKind.ApplyBuff:
                    return CatBitBuff;
                case SkillPayloadKind.ApplyDebuff:
                    return CatBitDebuff;
                case SkillPayloadKind.HealResource:
                    return CatBitHeal;
                case SkillPayloadKind.Cleanse:
                    return CatBitCleanse;
                case SkillPayloadKind.Summon:
                    return CatBitSummon;
                case SkillPayloadKind.TeleportTargets:
                    return CatBitTeleport;
                case SkillPayloadKind.AllyDamageShare:
                case SkillPayloadKind.DamageRedirect:
                    return CatBitSupport;
                // 位移：空中漫步/水上行走/多段跳属移动能力（自身冲刺走 Delivery=DashMove，见上）
                case SkillPayloadKind.FootPlatform:
                case SkillPayloadKind.AirJump:
                    return CatBitMove;
                // 工具类：设冷却/标记（含制作、种植、烹饪等开关技）、破坏地形
                case SkillPayloadKind.SetCooldownOrFlag:
                case SkillPayloadKind.BreakTerrain:
                    return CatBitUtility;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// B15：选技行/悬浮框用的类型徽章文案：主动 ⇒「主动·类别」（无类别时退回旧「主动」）；
        /// 被动/真身保持旧文案不动。
        /// </summary>
        public static string PickerTypeBadgeZh(string type, SkillDefV3 def)
        {
            if (string.Equals(type, "active", StringComparison.Ordinal))
            {
                string cat = PayloadCategoryZh(def);
                string badge = cat.Length > 0 ? "主动·" + cat : "主动";
                // B20（2026-12-23 尘改口径）：补「形态」维度（赋能 / 领域 / 远程）——回答「远程还是赋能还是领域」
                string shape = DeliveryShapeZh(def);
                return shape.Length > 0 ? badge + "·" + shape : badge;
            }
            if (string.Equals(type, "passive", StringComparison.Ordinal)) return "被动";
            if (string.Equals(type, "truebody", StringComparison.Ordinal)) return "真身";
            return "";
        }

        // ============================================================================================
        // B20（2026-12-23 尘改口径）：类型徽章「形态」维度（赋能 / 领域 / 远程）。
        //   实读 v4 全库 578 条 active 适配后 Delivery 分布：
        //     Instant 347 / Empower 140 / PersistentZone 58 / DashMove 17 / Projectile 16。
        //   ⇒ 只给有数据支撑且玩家分得清的三个形态词：
        //     Empower → 「赋能」；PersistentZone → 「领域」；Projectile → 「远程」。
        //     Instant / DashMove 不加（DashMove 的纯位移技类别已是「位移」）；不自造「近战」类无数据支撑的词。
        // ============================================================================================
        public const string ShapeEmpowerZh = "赋能";
        public const string ShapeZoneZh = "领域";
        public const string ShapeRangedZh = "远程";

        /// <summary>B20：投送形态词（赋能 / 领域 / 远程）；Instant / DashMove / 其它 ⇒ 空串（不写）。def 空 ⇒ 空串。</summary>
        public static string DeliveryShapeZh(SkillDefV3 def)
        {
            if (def == null) return "";
            switch (def.Delivery)
            {
                case SkillDelivery.Empower: return ShapeEmpowerZh;
                case SkillDelivery.PersistentZone: return ShapeZoneZh;
                case SkillDelivery.Projectile: return ShapeRangedZh;
                default: return "";
            }
        }
    }
}
