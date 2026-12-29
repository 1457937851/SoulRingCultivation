using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线 · B1（2026-12-23）线形编解码单源（纯核心层）。
    // 规格真源：.scratch/mp-growth-route/spec.md §2.2。
    //
    // 线形（世界档案子对象与 mutation 参数共用）：
    //   路线：`W01|1=W01_A01a;3=W01_A06a;5=W01_A01b`（wuhunId|slot=skillId;…，槽按 1→9 升序，空槽不写）
    //   预设：同形；空串 = 该预设位未占用
    // 容错（spec §2.2）：非法槽号 / 7 槽 / id 超长 / 重复槽 / 未知段 ⇒ 整条拒收（false + error），绝不半解析；
    //   解码对空串返回空模型。字段按既有 SoulSaveCodec.Escape / Unescape 口径转义一次（防未来出现怪字符）。
    // 零 IO、零 catch、确定性输出（同模型同串）。
    // ============================================================================================

    public static class GrowthRouteCodec
    {
        private const char FieldSeparator = '|';
        private const char EntrySeparator = ';';
        private const char AssignSeparator = '=';

        // ---------------- 路线 ----------------

        /// <summary>编码路线：返回线形串（失败 / 合法空路线 ⇒ 空串）。调用 <see cref="TryEncodeRoute"/> 取原因。</summary>
        public static string EncodeRoute(GrowthRouteState state)
        {
            string wire, error;
            return TryEncodeRoute(state, out wire, out error) ? wire : "";
        }

        /// <summary>编码路线；模型不合法（超长 / 第 7 槽有值 / 无武魂却排了槽）⇒ false + error（不写半截）。</summary>
        public static bool TryEncodeRoute(GrowthRouteState state, out string wire, out string error)
        {
            wire = "";
            if (state == null) { error = null; return true; }
            return TryEncode(state.WuhunId, state.Slots, out wire, out error);
        }

        /// <summary>解码路线；空串 ⇒ 空模型（ok=true）。任何非法形状 ⇒ false + error（调用方按「当空」处理并审计）。</summary>
        public static bool TryDecodeRoute(string wire, out GrowthRouteState state, out string error)
        {
            state = new GrowthRouteState();
            string wuhunId, errorOut;
            string[] slots;
            if (!TryDecode(wire, out wuhunId, out slots, out errorOut))
            {
                error = errorOut;
                return false;
            }
            state.WuhunId = wuhunId;
            state.Slots = slots;
            error = null;
            return true;
        }

        // ---------------- 预设 ----------------

        /// <summary>编码预设：空预设 ⇒ 空串。</summary>
        public static string EncodePreset(GrowthRoutePreset preset)
        {
            string wire, error;
            return TryEncodePreset(preset, out wire, out error) ? wire : "";
        }

        /// <summary>编码预设；不合法 ⇒ false + error。</summary>
        public static bool TryEncodePreset(GrowthRoutePreset preset, out string wire, out string error)
        {
            wire = "";
            if (preset == null) { error = null; return true; }
            return TryEncode(preset.WuhunId, preset.Slots, out wire, out error);
        }

        /// <summary>解码预设；空串 ⇒ 空预设（ok=true）。</summary>
        public static bool TryDecodePreset(string wire, out GrowthRoutePreset preset, out string error)
        {
            preset = new GrowthRoutePreset();
            string wuhunId, errorOut;
            string[] slots;
            if (!TryDecode(wire, out wuhunId, out slots, out errorOut))
            {
                error = errorOut;
                return false;
            }
            preset.WuhunId = wuhunId;
            preset.Slots = slots;
            error = null;
            return true;
        }

        // ---------------- 共用编 / 解码 ----------------

        private static bool TryEncode(string wuhunId, string[] slots, out string wire, out string error)
        {
            wire = "";
            error = null;
            if (string.IsNullOrEmpty(wuhunId))
            {
                if (GrowthRouteRules.HasAnySlot(slots)) { error = "没有武魂 id 却排了技能"; return false; }
                return true;
            }
            if (!GrowthRouteRules.IsValidWuhunId(wuhunId)) { error = "武魂 id 不合法（为空/超长/含空白或控制字符）"; return false; }
            if (slots == null || slots.Length <= GrowthRouteRules.SlotCount)
            {
                // 槽数组形状不对（短于 10）：按「无已排槽」只能编码空路线，绝不截半
                if (!GrowthRouteRules.HasAnySlot(slots)) return true;
                error = "槽数组长度不足 " + GrowthRouteRules.SlotArrayLength.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            string trueBody = GrowthRouteRules.GetSlot(slots, GrowthRouteRules.TrueBodySlot);
            if (!string.IsNullOrEmpty(trueBody)) { error = "第 7 槽保留给武魂真身，不可排入路线"; return false; }

            var sb = new StringBuilder();
            sb.Append(EscapeField(wuhunId)).Append(FieldSeparator);
            bool first = true;
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                if (slot == GrowthRouteRules.TrueBodySlot) continue;
                string skillId = GrowthRouteRules.GetSlot(slots, slot);
                if (string.IsNullOrEmpty(skillId)) continue;
                if (!GrowthRouteRules.IsValidSkillId(skillId))
                {
                    error = "第 " + slot.ToString(CultureInfo.InvariantCulture) + " 槽技能 id 不合法（为空/超长/含空白或控制字符）";
                    return false;
                }
                if (!first) sb.Append(EntrySeparator);
                first = false;
                sb.Append(slot.ToString(CultureInfo.InvariantCulture)).Append(AssignSeparator).Append(EscapeField(skillId));
            }
            if (first) return true;   // 没有任何已排槽 ⇒ 空路线（空串）
            wire = sb.ToString();
            return true;
        }

        private static bool TryDecode(string wire, out string wuhunId, out string[] slots, out string error)
        {
            wuhunId = "";
            slots = GrowthRouteRules.CreateEmptySlotArray();
            error = null;
            if (string.IsNullOrEmpty(wire)) return true;

            string[] head = SplitUnescaped(wire, FieldSeparator);
            if (head.Length != 2) { error = "格式非法：应为 wuhunId|槽位表"; return false; }

            string wuhun = UnescapeField(head[0]);
            if (!GrowthRouteRules.IsValidWuhunId(wuhun)) { error = "武魂 id 不合法（为空/超长/含空白或控制字符）"; return false; }

            string list = head[1];
            if (list.Length == 0) { error = "槽位表为空"; return false; }

            string[] entries = SplitUnescaped(list, EntrySeparator);
            var seen = new bool[GrowthRouteRules.SlotArrayLength];
            for (int i = 0; i < entries.Length; i++)
            {
                string entry = entries[i];
                if (entry.Length == 0) { error = "出现空槽位段"; return false; }
                string[] kv = SplitUnescaped(entry, AssignSeparator);
                if (kv.Length != 2) { error = "槽位段格式非法：应为 槽=技能id"; return false; }

                string slotText = kv[0];
                int slot;
                if (!int.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out slot)
                    || !string.Equals(slot.ToString(CultureInfo.InvariantCulture), slotText, StringComparison.Ordinal))
                {
                    error = "槽号不合法：" + slotText;
                    return false;
                }
                if (slot < 1 || slot > GrowthRouteRules.SlotCount) { error = "槽号超出范围：" + slotText; return false; }
                if (slot == GrowthRouteRules.TrueBodySlot) { error = "第 7 槽保留给武魂真身，不可排入路线"; return false; }
                if (seen[slot]) { error = "槽位重复：" + slotText; return false; }

                string skillId = UnescapeField(kv[1]);
                if (!GrowthRouteRules.IsValidSkillId(skillId))
                {
                    error = "第 " + slotText + " 槽技能 id 不合法（为空/超长/含空白或控制字符）";
                    return false;
                }
                seen[slot] = true;
                slots[slot] = skillId;
            }
            wuhunId = wuhun;
            return true;
        }

        /// <summary>
        /// 字段转义：先走既有 SoulSaveCodec.Escape（\\ ; | : , \r \n），再补逃 `=`
        /// （该函数不逃等号，而线形用等号分隔槽号与技能 id）。成对跳过反斜杠，不误伤原有转义。
        /// </summary>
        private static string EscapeField(string value)
        {
            string escaped = SoulSaveCodec.Escape(value ?? "");
            if (escaped.IndexOf('=') < 0) return escaped;
            var sb = new StringBuilder(escaped.Length + 4);
            for (int i = 0; i < escaped.Length; i++)
            {
                char c = escaped[i];
                if (c == '\\' && i + 1 < escaped.Length)
                {
                    sb.Append(c).Append(escaped[i + 1]);
                    i++;
                    continue;
                }
                if (c == '=') { sb.Append("\\="); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>字段反转义：先还原补逃的 `\=`，再交回 SoulSaveCodec.Unescape（成对跳过反斜杠）。</summary>
        private static string UnescapeField(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    char next = value[i + 1];
                    if (next == '=') { sb.Append('='); i++; continue; }
                    sb.Append(c).Append(next);
                    i++;
                    continue;
                }
                sb.Append(c);
            }
            return SoulSaveCodec.Unescape(sb.ToString());
        }

        /// <summary>按未转义的分隔符切段：`\` + 下一字符成对跳过（与 EscapeField 口径配套）。</summary>
        private static string[] SplitUnescaped(string raw, char separator)
        {
            var parts = new List<string>();
            if (raw == null)
            {
                parts.Add("");
                return parts.ToArray();
            }
            var sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\\' && i + 1 < raw.Length)
                {
                    sb.Append(c).Append(raw[i + 1]);
                    i++;
                    continue;
                }
                if (c == separator)
                {
                    parts.Add(sb.ToString());
                    sb.Length = 0;
                    continue;
                }
                sb.Append(c);
            }
            parts.Add(sb.ToString());
            return parts.ToArray();
        }
    }
}
