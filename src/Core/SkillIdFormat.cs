using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    /// <summary>
    /// M2 唯一 <c>SkillId</c> 口径：<c>{WuhunId}_{A|P}{Slot:00}</c>（例：<c>W01_A01</c>、<c>B18_P03</c>）。
    ///
    /// 为什么需要它：v1 存档落的是旧口径 <c>{WuhunId}_{active|passive}_{Slot}</c>（例：<c>W01_active_1</c>），
    /// 由旧的 <c>skills.csv</c> 第 4 列 + 第 5 列拼出来；而 M2 四表的主键是 <c>W01_A01</c>。
    /// 两种写法必须只有一个「格式来源」，否则迁移、解析、幂等判断会各写一遍正则而逐渐漂移。
    ///
    /// 本类型只做**字符串格式**转换，不查表、不猜语义：
    /// 类型判不出来（<c>active</c>/<c>passive</c> 都认不出）时一律返回空串，由调用方决定兜底策略，
    /// 绝不擅自把 <c>A</c> 猜成 <c>P</c>。
    /// </summary>
    public static class SkillIdFormat
    {
        /// <summary>主动技的规范类型串（与旧 <c>skills.csv</c> 第 4 列、<c>SkillRefRecord.Type</c> 同口径）。</summary>
        public const string TypeActive = "active";

        /// <summary>被动技的规范类型串。</summary>
        public const string TypePassive = "passive";

        /// <summary>槽位下界（数据侧 1~9，解析层放宽到 99 只为兼容脏存档）。</summary>
        public const int MinSlot = 1;

        /// <summary>槽位上界（解析层放宽值；<c>1~9</c> 的严格校验仍归 <see cref="FourCsvValidator"/>）。</summary>
        public const int MaxSlot = 99;

        /// <summary>主动技后缀字母。</summary>
        public const string ActiveSuffix = "A";

        /// <summary>被动技后缀字母。</summary>
        public const string PassiveSuffix = "P";

        /// <summary>槽位是否落在可解析区间。</summary>
        public static bool IsValidSlot(int slot)
        {
            return slot >= MinSlot && slot <= MaxSlot;
        }

        /// <summary>把任意写法的类型串收敛为 <c>active</c> / <c>passive</c>；认不出返回空串。</summary>
        public static string CanonicalType(string type)
        {
            if (string.IsNullOrEmpty(type)) return "";
            string t = type.Trim();
            if (t.Length == 0) return "";
            if (t.Equals(TypeActive, StringComparison.OrdinalIgnoreCase) || t.Equals("a", StringComparison.OrdinalIgnoreCase))
                return TypeActive;
            if (t.Equals(TypePassive, StringComparison.OrdinalIgnoreCase) || t.Equals("p", StringComparison.OrdinalIgnoreCase))
                return TypePassive;
            return "";
        }

        /// <summary>是否主动技类型串。</summary>
        public static bool IsActiveType(string type)
        {
            return CanonicalType(type) == TypeActive;
        }

        /// <summary>是否被动技类型串。</summary>
        public static bool IsPassiveType(string type)
        {
            return CanonicalType(type) == TypePassive;
        }

        /// <summary>
        /// 拼规范 <c>SkillId</c>。类型认不出或槽位越界时返回空串（调用方据此决定是否保留原值）。
        /// </summary>
        public static string Build(string wuhunId, string type, int slot)
        {
            string wid = (wuhunId ?? "").Trim();
            if (!IsWuhunIdShape(wid)) return "";
            if (!IsValidSlot(slot)) return "";

            string canonicalType = CanonicalType(type);
            string suffix;
            if (canonicalType == TypeActive) suffix = ActiveSuffix;
            else if (canonicalType == TypePassive) suffix = PassiveSuffix;
            else return "";

            return wid + "_" + suffix + slot.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>拼主动技规范 <c>SkillId</c>。</summary>
        public static string BuildActive(string wuhunId, int slot)
        {
            return Build(wuhunId, TypeActive, slot);
        }

        /// <summary>拼被动技规范 <c>SkillId</c>。</summary>
        public static string BuildPassive(string wuhunId, int slot)
        {
            return Build(wuhunId, TypePassive, slot);
        }

        /// <summary>
        /// 解析任意已知写法：<c>W01_A01</c> / <c>W01_P03</c> / <c>W01_active_1</c> / <c>W01_passive_3</c>
        /// （类型串大小写不敏感，槽位允许 1 位或 2 位数字）。
        /// </summary>
        public static bool TryParse(string skillId, out string wuhunId, out string type, out int slot)
        {
            wuhunId = "";
            type = "";
            slot = 0;

            if (string.IsNullOrEmpty(skillId)) return false;
            string text = skillId.Trim();
            if (text.Length < 5) return false;

            string[] parts = text.Split('_');
            if (parts.Length == 2)
            {
                // 新口径：`W01_A01` / `W01_P03`
                string wid = parts[0];
                string tail = parts[1];
                if (!IsWuhunIdShape(wid)) return false;
                if (tail.Length < 2) return false;

                char flag = tail[0];
                string slotText = tail.Substring(1);
                string canonicalType;
                if (flag == 'A' || flag == 'a') canonicalType = TypeActive;
                else if (flag == 'P' || flag == 'p') canonicalType = TypePassive;
                else return false;

                int parsedSlot;
                if (!TryParseSlot(slotText, out parsedSlot)) return false;

                wuhunId = wid;
                type = canonicalType;
                slot = parsedSlot;
                return true;
            }

            if (parts.Length == 3)
            {
                // 旧口径：`W01_active_1` / `W01_passive_3`
                string wid = parts[0];
                if (!IsWuhunIdShape(wid)) return false;
                string canonicalType = CanonicalType(parts[1]);
                if (canonicalType.Length == 0) return false;

                int parsedSlot;
                if (!TryParseSlot(parts[2], out parsedSlot)) return false;

                wuhunId = wid;
                type = canonicalType;
                slot = parsedSlot;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 规范化为 <c>{WuhunId}_{A|P}{Slot:00}</c>；认不出格式时原样返回（已 trim）。
        /// 对已规范的 id 幂等：<c>Normalize("W01_A01") == "W01_A01"</c>。
        /// </summary>
        public static string Normalize(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return "";
            string trimmed = skillId.Trim();
            if (trimmed.Length == 0) return "";

            string wid, type;
            int slot;
            if (!TryParse(trimmed, out wid, out type, out slot)) return trimmed;
            string rebuilt = Build(wid, type, slot);
            return rebuilt.Length > 0 ? rebuilt : trimmed;
        }

        /// <summary>
        /// 表现表（<c>skill_presentation.csv</c>）查询候选键——**全仓唯一一处「剥变体后缀」实现**。
        /// <para>
        /// 为什么需要：v3 内置库 515 条 id 里 509 条带变体字母（<c>W01_A01a</c> / <c>B04_A02c</c>），
        /// 而 1028 行表现表 id 一律不带后缀；<see cref="Normalize"/> 认不出变体后缀
        /// （<c>int.TryParse(&quot;01a&quot;)</c> 失败 ⇒ 原样返回）⇒ 直查恒 miss。本方法给出
        /// 「直查键 + 剥后缀键」的有序候选，由消费点按序尝试。
        /// </para>
        /// <para>
        /// <b>顺序铁律</b>：首项恒 = <see cref="Normalize"/> 的直查键，剥后缀项恒在最后且至多一项
        /// （保「零回退」：直查命中时与旧口径逐字一致）。已规范的 id 返回**单元素**表（幂等）。
        /// </para>
        /// <para>
        /// <b>anim / vfx / 音效三条链共用</b>（2026-12-24 器武魂音效修复：音效链 <c>SkillSounds.Resolve</c> 也接入本方法；
        /// 此前「音效不剥后缀 / 保持静音」的旧口径已废——剥后缀后 B/S 系会按 base 行命中表现表里本有的音效，属预期结果）。
        /// 全仓剥后缀实现仍只有 <see cref="TryStripVariantSuffix"/> 一处（锁见 tests/PresentationResolveRulesTests.cs）。
        /// </para>
        /// <para>
        /// 不剥后缀（返回单元素）的形状：<c>SHARED_BLINK</c>（共享定义，无「字母+数字」武魂前缀）、
        /// <c>CUST_X1a</c>（自定义 id 不满足 <c>{字母+数字}_{A|P}{槽}</c>）。剥后缀要求
        /// 「末位是 ASCII 字母」且「去掉后恰好是规范 id」两条同时成立，故 <c>W01_A010</c> 的数字位不会被误剥。
        /// </para>
        /// </summary>
        public static IReadOnlyList<string> PresentationKeyCandidates(string skillId)
        {
            string direct = Normalize(skillId);
            if (direct.Length == 0) return s_noCandidates;

            string stripped = TryStripVariantSuffix(direct);
            if (stripped.Length == 0) return new[] { direct };
            return new[] { direct, stripped };
        }

        /// <summary>
        /// 剥掉末尾变体后缀后的**基线规范 id**（不成立返回空串）。2026-12-07 片 1′ 新增的对外只读窗口。
        /// <para><b>为何要开这个口子</b>：lint 需要判「<c>W01_A01a</c> 这类基线变体形态」（规格 §8 P0-1），
        /// 而当前全仓只有一个剥后缀实现点（<see cref="TryStripVariantSuffix"/>）；在 lint 里另写一份
        /// 「去掉末位字符」就是第二套判据，会撞 <c>PresentationResolveRulesTests.SourceLock_StripSuffixImplementedExactlyOnce</c>
        /// 的「实现恰 1 处」锁。故把结果翻译成公开只读函数，算法仍只有一份。</para>
        /// </summary>
        public static string StripVariantSuffix(string skillId)
        {
            string direct = Normalize(skillId);
            if (direct.Length == 0) return "";
            return TryStripVariantSuffix(direct);
        }

        /// <summary>
        /// 去掉末尾的单个变体字母，返回剩下的规范 id；不成立返回空串。
        /// 判据两条：末位是 ASCII 字母 + 去掉后 <see cref="IsCanonical"/> 为真（不猜、不截多位）。
        /// </summary>
        private static string TryStripVariantSuffix(string id)
        {
            if (id.Length < 6) return "";
            char last = id[id.Length - 1];
            if (!((last >= 'a' && last <= 'z') || (last >= 'A' && last <= 'Z'))) return "";
            string head = id.Substring(0, id.Length - 1);
            return IsCanonical(head) ? head : "";
        }

        private static readonly string[] s_noCandidates = new string[0];

        /// <summary>严格规范化：认不出格式时返回空串（用于「能不能改写成新口径」的判定）。</summary>
        public static string NormalizeStrict(string skillId)
        {
            string wid, type;
            int slot;
            if (!TryParse(skillId, out wid, out type, out slot)) return "";
            return Build(wid, type, slot);
        }

        /// <summary>是否已经是规范口径（<c>W01_A01</c>）。</summary>
        public static bool IsCanonical(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            string trimmed = skillId.Trim();
            return trimmed.Length > 0 && NormalizeStrict(trimmed) == trimmed;
        }

        /// <summary>
        /// 一条技能引用记录的最可信 <c>SkillId</c>：
        /// 先按现有 <c>SkillId</c> 规范化，再退到 <c>WuhunId + Type + Slot</c> 重建，两者都不成立返回空串。
        /// </summary>
        public static string CanonicalizeRecord(string skillId, string wuhunId, string type, int slot)
        {
            string fromId = NormalizeStrict(skillId);
            if (fromId.Length > 0) return fromId;
            return Build(wuhunId, type, slot);
        }

        /// <summary>
        /// 从 `<c>SkillId</c>` 里读出槽位；读不出时退到 <paramref name="fallbackSlot"/>。
        /// 用于「旧存档按槽回落」——名字改过的技能只要槽位还在，就还能找到专属技能。
        /// </summary>
        public static int SlotOf(string skillId, int fallbackSlot)
        {
            string wid, type;
            int slot;
            if (TryParse(skillId, out wid, out type, out slot) && IsValidSlot(slot)) return slot;
            return fallbackSlot;
        }

        // ---------------- 内部 ----------------

        private static bool TryParseSlot(string raw, out int slot)
        {
            slot = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) return false;
            return IsValidSlot(slot);
        }

        /// <summary>武魂 id 形状：字母开头 + 至少 2 位数字（数据里的 <c>W01</c>/<c>B28</c>/<c>S08</c>）。</summary>
        private static bool IsWuhunIdShape(string wid)
        {
            if (string.IsNullOrEmpty(wid) || wid.Length < 3) return false;
            char first = wid[0];
            if (!((first >= 'A' && first <= 'Z') || (first >= 'a' && first <= 'z'))) return false;
            for (int i = 1; i < wid.Length; i++)
            {
                char c = wid[i];
                if (c < '0' || c > '9') return false;
            }
            return true;
        }
    }
}
