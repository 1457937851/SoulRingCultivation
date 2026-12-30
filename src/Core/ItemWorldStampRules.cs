using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §5 / D16 / P2-a）：物品世界出生证纯规则层。
    // 物品侧 ItemData.m_customData 随角色背包跳世界 ⇒ mod 物品必须打「出生世界 UID」标记并在使用入口校验。
    // 本类零 Unity 依赖：世界 UID 通过静态注入点 CurrentWorldUidProvider 由宿主提供
    //   （对齐 SkillSlotRules.ConfiguredMaxSlots 先例；宿主注入点由 B6 落地）。
    // 写入点收口到 SoulSaveCodec.WriteRingItemData / WriteBoneItemData 与魂肴 PrepareSoulFoodInstance（B6 批），
    // 不在本批逐点散写。
    // P2-a 已拍板：Mismatch 与 Unstamped 一律硬拒（不降级、不洗白）；魂绑武器只盖章不强校验。
    // ============================================================================================

    /// <summary>出生证校验三值（spec §5.3，纯判据）。</summary>
    public enum StampVerdict
    {
        /// <summary>有标记且 == 当前世界 uid，或不带任何 mod 物品键的原版物品 ⇒ 放行。</summary>
        Match = 0,
        /// <summary>有标记且 != 当前世界 uid（或标记值非法：非数字 / 0 哨兵；负 UID 合法，见 Check :88 旁防回归注释）⇒ 拒绝。</summary>
        Mismatch = 1,
        /// <summary>无标记（1.0.x 旧物品 / 写入时世界 uid 不可用 / 被人为删标记）⇒ 拒绝（fail-closed）。</summary>
        Unstamped = 2
    }

    public static class ItemWorldStampRules
    {
        /// <summary>
        /// 物品侧出生证键。口径与 spec §5.2 同值 <c>dd_world_uid</c>；常量定义在本类（B1 批不碰 SoulSaveCodec，
        /// B6 批可在 SoulSaveCodec 物品键段以别名引用本常量，保持单一真源）。
        /// </summary>
        public const string KeyItemWorldUid = "dd_world_uid";

        /// <summary>宿主注入点：返回当前世界 UID（<c>ZNet.instance.GetWorldUID()</c>）。null ⇒ 视为不可用（0）。</summary>
        public static Func<long> CurrentWorldUidProvider;

        /// <summary>当前世界 UID；provider 为 null ⇒ 返回 0（0 视为不可用，不写键、不按 0 盖章）。</summary>
        public static long CurrentWorldUid()
        {
            Func<long> provider = CurrentWorldUidProvider;
            return provider != null ? provider() : 0L;
        }

        /// <summary>
        /// 给物品自定义数据盖章：写入 <c>dd_world_uid = 当前世界 UID</c>。
        /// 世界 UID 不可用（provider null 或返回 0）⇒ **不写键**（而不是写 0）；itemData null ⇒ no-op。
        /// </summary>
        public static void Stamp(IDictionary<string, string> itemData)
        {
            if (itemData == null) return;
            long uid = CurrentWorldUid();
            if (uid == 0L) return;
            itemData[KeyItemWorldUid] = uid.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>物品是否带任何 mod 物品键（无 mod 键的原版物品不受出生证约束，直接 Match）。</summary>
        public static bool HasModItemKeys(IDictionary<string, string> itemData)
        {
            if (itemData == null) return false;
            return itemData.ContainsKey(SoulSaveCodec.KeyItemSchema)
                || itemData.ContainsKey(SoulSaveCodec.KeyRingYear)
                || itemData.ContainsKey(SoulSaveCodec.KeyRingAffix)
                || itemData.ContainsKey(SoulSaveCodec.KeyBoneSlot)
                || itemData.ContainsKey(SoulSaveCodec.KeyBoneYear)
                || itemData.ContainsKey(SoulSaveCodec.KeyBoneAffix)
                || itemData.ContainsKey(SoulSaveCodec.KeyBoneSource)
                || itemData.ContainsKey(SoulSaveCodec.KeyBonePassive);
        }

        /// <summary>
        /// 出生证三值判据（纯函数）：
        /// <list type="number">
        /// <item>null 字典或不含任何 mod 物品键 ⇒ <see cref="StampVerdict.Match"/>（不拦原版内容）。</item>
        /// <item>带 mod 物品键但无标记键 / 标记为空串 ⇒ <see cref="StampVerdict.Unstamped"/>。</item>
        /// <item>标记值非法（非数字 / ==0 哨兵；负 UID 合法——Valheim worldUID=签名哈希+随机数之和，可为负，D27 实测 -1682685234）或与 <paramref name="currentUid"/> 不等（含 currentUid==0 不可用）⇒ <see cref="StampVerdict.Mismatch"/>。</item>
        /// <item>标记值 == currentUid 且 currentUid != 0 ⇒ <see cref="StampVerdict.Match"/>。</item>
        /// </list>
        /// </summary>
        public static StampVerdict Check(IDictionary<string, string> itemData, long currentUid)
        {
            if (!HasModItemKeys(itemData)) return StampVerdict.Match;
            string raw;
            if (!itemData.TryGetValue(KeyItemWorldUid, out raw)) return StampVerdict.Unstamped;
            if (string.IsNullOrEmpty(raw)) return StampVerdict.Unstamped;
            long stamped;
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out stamped)) return StampVerdict.Mismatch;
            // O18 / D27 裁决（.scratch/mp-world-store/d27/adjudication.md §3）：validity 只判 0 哨兵，禁改回 <=0。
            // Valheim worldUID = GetStableHashCode() + Utils.GenerateUID()（signed 可为负），D27 实测本世界 -1682685234；
            // 与 SoulFoodRuntime 先例（worldUid != 0L）同口径。改回 <=0 会让负 UID 世界的魂环/魂骨/封装全被硬拒。
            // 0-vs-0 仍 Mismatch（fail-closed 保留）；不等（含负负不等、正负翻转）仍 Mismatch 硬拒（P2-a 不弱化）。
            if (stamped == 0L || currentUid == 0L) return StampVerdict.Mismatch;
            return stamped == currentUid ? StampVerdict.Match : StampVerdict.Mismatch;
        }

        /// <summary>
        /// 使用入口判据（spec §5.2 签名）：true = 放行（verdict == Match）；false = 拒绝，verdict 给出
        /// Mismatch / Unstamped（调用方按 §5.4 出人话提示 + 审计）。P2-a：Unstamped 一律硬拒，禁一次性洗白。
        /// </summary>
        public static bool TryCheck(IDictionary<string, string> itemData, long currentUid, out StampVerdict verdict)
        {
            verdict = Check(itemData, currentUid);
            return verdict == StampVerdict.Match;
        }

        // ----------------------------------------------------------------------------------------
        // B6（spec §5.4 / §3.6）：拒绝提示文案键 / 日志行 / 审计 op 单源（纯函数，离线可测）。
        // 文案本体在 Localization.cs（world_stamp_* 四键，中英双语）；审计落盘走 AdminAuditLog 既有七列格式。
        // ----------------------------------------------------------------------------------------

        /// <summary>出生证拒绝审计 op（spec §3.6 / §5.4）。</summary>
        public const string AuditOpWorldStampReject = "world_stamp_reject";

        /// <summary>读物品上的原始标记值（无键 / null ⇒ ""；不解析，仅用于日志/审计留痕）。</summary>
        public static string ReadStampRaw(IDictionary<string, string> itemData)
        {
            if (itemData == null) return "";
            string raw;
            return itemData.TryGetValue(KeyItemWorldUid, out raw) && raw != null ? raw : "";
        }

        /// <summary>
        /// 拒绝文案本地化键（spec §5.4）：Unstamped 三类物品共用 <c>world_stamp_unstamped</c>；
        /// Mismatch 按物品类别选 <c>world_stamp_mismatch_ring / _bone / _food</c>（未知类回落 ring）。
        /// </summary>
        public static string RejectMessageKey(StampVerdict verdict, string itemKind)
        {
            if (verdict == StampVerdict.Unstamped) return "world_stamp_unstamped";
            if (string.Equals(itemKind, "bone", StringComparison.Ordinal)) return "world_stamp_mismatch_bone";
            if (string.Equals(itemKind, "food", StringComparison.Ordinal)) return "world_stamp_mismatch_food";
            return "world_stamp_mismatch_ring";
        }

        /// <summary>拒绝日志行（spec §5.4 逐字格式：<c>[WorldStamp] reject key=… verdict=… item=… world=…</c>）。</summary>
        public static string FormatRejectLog(string itemKey, StampVerdict verdict, string itemStamp, long worldUid)
        {
            string stamp = string.IsNullOrEmpty(itemStamp) ? "-" : itemStamp;
            return "[WorldStamp] reject key=" + (itemKey ?? "") + " verdict=" + verdict
                + " item=" + stamp + " world=" + worldUid.ToString(CultureInfo.InvariantCulture);
        }
    }
}
