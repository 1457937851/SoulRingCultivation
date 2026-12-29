using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 可视化成长路线（Growth Route）· B8（2026-12-23）：控制台驱动命令 dd_growthroute 的纯规则单源。
    //
    // 为什么需要：B8 之前成长路线只有**只读**探针（dd_uiprobe 的 growth / growth.picker / growth.warn
    //   元素 + dd_worldprofiles 末行 growth 摘要），端内验证没法「设路线 / 存读预设 / 清路线 / 开面板」。
    //   本批补一条管理命令 dd_growthroute（RegisterAdminCheat，注册行落在 ConsoleCommands 末段 =
    //   Gate b 12 锚之后，行号锚零平移），所有落盘仍只经 GrowthRouteRuntime 的正式写口。
    //
    // 本文件只做「args → 动作」分派与回显文案（零 Unity / 零 IO / 零 catch / 纯静态函数）⇒ 离线 xUnit 直测；
    //   宿主 ConsoleCommands.DdGrowthRoute 只负责转调运行时写口 + 拼行。
    //
    // 子命令（args.Args[0] = 命令名 dd_growthroute，与 Terminal.ConsoleEventArgs 同形）：
    //   ① dd_growthroute                                  只读状态（默认）
    //   ② dd_growthroute open                             开面板（GrowthRoutePanel.OpenForConsole）
    //   ③ dd_growthroute set <槽 1..9（不含 7）> <skillId|clear>   改当前路线该槽（UI「改草稿→保存」同一写口）
    //   ④ dd_growthroute clear                            清空当前路线（逐槽 TryClearRouteSlot，跳过第 7 槽）
    //   ⑤ dd_growthroute preset save|apply|clear <1..6>   预设三口
    //
    // 槽号 / 预设号的范围校验口径**不在本文件重复**（保持单一口径）：本文件只保证「能解析成 int」，
    //   越界值（如 set 7 x / preset save 0）原样交给 GrowthRouteRuntime，由运行时回它自己的那句人话
    //   （「第 7 魂技固定为武魂真身，不可排入路线」「预设编号超出范围（1..6）」）。
    // ============================================================================================

    /// <summary>dd_growthroute 解析出的动作（宿主 switch 分派用）。</summary>
    public enum GrowthRouteConsoleAction
    {
        /// <summary>无参 = 只读打印状态。</summary>
        Status = 0,
        /// <summary>open：开面板。</summary>
        Open,
        /// <summary>set &lt;slot&gt; &lt;skillId|clear&gt;。</summary>
        SetSlot,
        /// <summary>clear：清空当前路线（逐槽 TryClearRouteSlot）。</summary>
        ClearRoute,
        /// <summary>preset save &lt;n&gt;。</summary>
        PresetSave,
        /// <summary>preset apply &lt;n&gt;。</summary>
        PresetApply,
        /// <summary>preset clear &lt;n&gt;。</summary>
        PresetClear,
        /// <summary>用法错（宿主直接打印 ErrorZh）。</summary>
        Invalid,
    }

    /// <summary>dd_growthroute 一次调用的解析结果（纯数据）。</summary>
    public sealed class GrowthRouteConsoleCommand
    {
        public GrowthRouteConsoleAction Action = GrowthRouteConsoleAction.Status;
        /// <summary>SetSlot 的槽号（已解析成 int；范围校验交给运行时）。</summary>
        public int Slot;
        /// <summary>SetSlot 的技能 id；空串 = 清该槽（"clear" 已归一成空串）。</summary>
        public string SkillId = "";
        /// <summary>preset 子命令的预设号（已解析成 int；范围校验交给运行时）。</summary>
        public int PresetIndex;
        /// <summary>Action == Invalid 时的用法/错误文案（已带 "dd: " 前缀）。</summary>
        public string ErrorZh = "";
    }

    /// <summary>dd_growthroute 只读状态的输入快照（宿主读运行时后填；纯数据，便于离线测文案）。</summary>
    public sealed class GrowthRouteConsoleStatus
    {
        /// <summary>是否在游戏世界里有本地玩家（false = 不在世界中，只列世界档案里能读到的原始内容）。</summary>
        public bool HasPlayer;
        /// <summary>本地玩家是否已觉醒武魂（SoulId 非空）。</summary>
        public bool Awakened;
        /// <summary>当前武魂 id（未觉醒/不在世界 ⇒ 空串）。</summary>
        public string WuhunId = "";
        /// <summary>当前路线 10 格槽数组（下标 1..9 = 槽号，口径同 GrowthRouteRules.CreateEmptySlotArray）。</summary>
        public string[] Slots = GrowthRouteRules.CreateEmptySlotArray();
        /// <summary>6 个预设（**下标 1..6 = 预设号**，下标 0 保留不用）。</summary>
        public GrowthRoutePreset[] Presets = new GrowthRoutePreset[GrowthRouteRules.MaxPresets + 1];
        /// <summary>当前高亮的预设号（0 = 无高亮；见 GrowthRouteRuntime.CurrentPresetIndex）。</summary>
        public int CurrentPresetIndex;
        /// <summary>客机乐观快照是否有内容（GrowthRouteRuntime.HasClientSnapshot）。</summary>
        public bool HasClientSnapshot;
    }

    public static class GrowthRouteConsoleRules
    {
        /// <summary>命令名（注册名 + 回显前缀共用）。</summary>
        public const string CommandName = "dd_growthroute";
        /// <summary>回显前缀（与 dd_* 系列同形："dd: "）。</summary>
        public const string Prefix = "dd: growthroute ";
        /// <summary>set 的「清该槽」词（大小写不敏感；空串同义）。</summary>
        public const string ClearToken = "clear";

        public const string SubOpen = "open";
        public const string SubSet = "set";
        public const string SubClear = "clear";
        public const string SubPreset = "preset";
        public const string SubSave = "save";
        public const string SubApply = "apply";

        public const string UsageZh =
            "dd: 用法 dd_growthroute [open | set <槽 1..9（不含 7）> <skillId|clear> | clear | preset save|apply|clear <1..6>]（无参 = 只读状态）";
        public const string SetUsageZh = "dd: 用法 dd_growthroute set <槽 1..9（不含 7）> <skillId|clear>";
        public const string PresetUsageZh = "dd: 用法 dd_growthroute preset save|apply|clear <1..6>";
        public const string NotInWorldZh = "dd: growthroute 需要本地玩家（不在世界中 / 未进世界）：只读状态请直接输入 dd_growthroute";

        // ========================================================================================
        // 解析
        // ========================================================================================

        /// <summary>
        /// 把控制台参数解析成动作。<paramref name="args"/> 与 Terminal 的 args.Args 同形（[0] = 命令名）。
        /// 任何不认识的写法 ⇒ Invalid（ErrorZh 为用法串），绝不猜测、绝不静默当成功。
        /// </summary>
        public static GrowthRouteConsoleCommand Parse(string[] args)
        {
            var cmd = new GrowthRouteConsoleCommand();
            int n = args != null ? args.Length : 0;
            if (n <= 1) return cmd; // 无参 = 只读状态

            string sub = (args[1] ?? "").Trim();
            if (string.Equals(sub, SubOpen, StringComparison.OrdinalIgnoreCase))
            {
                if (n > 2) return Invalid(UsageZh);
                cmd.Action = GrowthRouteConsoleAction.Open;
                return cmd;
            }
            if (string.Equals(sub, SubSet, StringComparison.OrdinalIgnoreCase))
            {
                if (n < 4) return Invalid(SetUsageZh);
                int slot;
                if (!TryParseInt(args[2], out slot) || slot < 1 || slot > GrowthRouteRules.SlotCount)
                    return Invalid(SetUsageZh);
                cmd.Action = GrowthRouteConsoleAction.SetSlot;
                cmd.Slot = slot;
                cmd.SkillId = NormalizeSkillArg(args[3]);
                return cmd;
            }
            if (string.Equals(sub, SubClear, StringComparison.OrdinalIgnoreCase))
            {
                if (n > 2) return Invalid(UsageZh);
                cmd.Action = GrowthRouteConsoleAction.ClearRoute;
                return cmd;
            }
            if (string.Equals(sub, SubPreset, StringComparison.OrdinalIgnoreCase))
            {
                if (n < 4) return Invalid(PresetUsageZh);
                string op = (args[2] ?? "").Trim();
                int index;
                if (!TryParseInt(args[3], out index)) return Invalid(PresetUsageZh);
                if (string.Equals(op, SubSave, StringComparison.OrdinalIgnoreCase))
                {
                    cmd.Action = GrowthRouteConsoleAction.PresetSave;
                    cmd.PresetIndex = index;
                    return cmd;
                }
                if (string.Equals(op, SubApply, StringComparison.OrdinalIgnoreCase))
                {
                    cmd.Action = GrowthRouteConsoleAction.PresetApply;
                    cmd.PresetIndex = index;
                    return cmd;
                }
                if (string.Equals(op, SubClear, StringComparison.OrdinalIgnoreCase))
                {
                    cmd.Action = GrowthRouteConsoleAction.PresetClear;
                    cmd.PresetIndex = index;
                    return cmd;
                }
                return Invalid(PresetUsageZh);
            }
            return Invalid(UsageZh);
        }

        /// <summary>set 第 3 参归一：空 / 空白 / "clear"（忽略大小写）⇒ 空串（= 清该槽）；其它原样去首尾空白。</summary>
        public static string NormalizeSkillArg(string raw)
        {
            string v = (raw ?? "").Trim();
            if (v.Length == 0) return "";
            if (string.Equals(v, ClearToken, StringComparison.OrdinalIgnoreCase)) return "";
            return v;
        }

        private static bool TryParseInt(string raw, out int value)
        {
            return int.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static GrowthRouteConsoleCommand Invalid(string messageZh)
        {
            return new GrowthRouteConsoleCommand { Action = GrowthRouteConsoleAction.Invalid, ErrorZh = messageZh };
        }

        // ========================================================================================
        // 只读状态文案
        // ========================================================================================

        /// <summary>
        /// 只读状态的输出行（首行摘要 → 非空路线槽逐槽一行 `slotN=skillId(名字)` → 6 个预设各一行）。
        /// <paramref name="nameOf"/> 给 undefined/未命中可返回空串（本函数回 "?"）；可传 null。
        /// </summary>
        public static List<string> FormatStatus(GrowthRouteConsoleStatus status, Func<string, string> nameOf)
        {
            var lines = new List<string>();
            GrowthRouteConsoleStatus st = status ?? new GrowthRouteConsoleStatus();

            if (!st.HasPlayer)
                lines.Add(Prefix + "inWorld=0（不在世界中：无本地玩家，以下为世界档案能读到的原始内容）");

            string wuhun = st.Awakened ? (st.WuhunId ?? "") : "";
            int assigned = GrowthRouteRules.CountAssigned(st.Slots);
            lines.Add(Prefix + "wuhun=" + (wuhun.Length == 0 ? "(无)" : wuhun)
                + " slots=" + assigned.ToString(CultureInfo.InvariantCulture)
                + " currentPreset=" + st.CurrentPresetIndex.ToString(CultureInfo.InvariantCulture)
                + " hasClientSnapshot=" + (st.HasClientSnapshot ? "1" : "0"));

            if (assigned == 0)
            {
                lines.Add(Prefix + "slot=(无)");
            }
            else
            {
                for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
                {
                    string id = GrowthRouteRules.GetSlot(st.Slots, slot);
                    if (id.Length == 0) continue;
                    string name = nameOf != null ? (nameOf(id) ?? "") : "";
                    lines.Add(Prefix + "slot" + slot.ToString(CultureInfo.InvariantCulture) + "=" + id
                        + "(" + (name.Length == 0 ? "?" : name) + ")");
                }
            }

            for (int i = 1; i <= GrowthRouteRules.MaxPresets; i++)
            {
                GrowthRoutePreset preset = st.Presets != null && i < st.Presets.Length ? st.Presets[i] : null;
                lines.Add(Prefix + "preset" + i.ToString(CultureInfo.InvariantCulture) + "=" + FormatPreset(preset));
            }
            return lines;
        }

        /// <summary>一个预设的紧凑文本：空 ⇒ "(空)"；占用 ⇒ "W01 slot2=W01_A01a slot5=W01_A05a"。</summary>
        public static string FormatPreset(GrowthRoutePreset preset)
        {
            if (GrowthRouteRules.IsEmptyPreset(preset)) return "(空)";
            var sb = new StringBuilder();
            sb.Append(preset.WuhunId ?? "");
            for (int slot = 1; slot <= GrowthRouteRules.SlotCount; slot++)
            {
                string id = GrowthRouteRules.GetSlot(preset.Slots, slot);
                if (id.Length == 0) continue;
                sb.Append(" slot").Append(slot.ToString(CultureInfo.InvariantCulture)).Append('=').Append(id);
            }
            return sb.ToString();
        }

        // ========================================================================================
        // 写口回显文案
        // ========================================================================================

        /// <summary>
        /// set 的回显（诚实口径：保存成功但该槽**实际值**与请求不符时必须明说，禁报「已改」——
        /// 例如已获得槽按「已获得槽保留现状」规则不会被改）。
        /// </summary>
        public static string DescribeSetResult(int slot, string requestedSkillId, string actualSkillId, bool ok, string messageZh)
        {
            string want = requestedSkillId ?? "";
            string wantText = want.Length == 0 ? "(空)" : want;
            string slotText = "slot" + slot.ToString(CultureInfo.InvariantCulture);
            if (!ok)
                return Prefix + "set 失败 " + slotText + " <- " + wantText + "：" + (string.IsNullOrEmpty(messageZh) ? "（运行时未给原因）" : messageZh);
            string actual = actualSkillId ?? "";
            string actualText = actual.Length == 0 ? "(空)" : actual;
            if (string.Equals(actual, want, StringComparison.Ordinal))
                return Prefix + "set ok=True " + slotText + "=" + actualText;
            return Prefix + "set ok=True 但 " + slotText + " 仍为 " + actualText
                + "（已获得槽保留现状或该槽不可改，路线未按请求改动）";
        }

        /// <summary>preset save / apply / clear 的回显。</summary>
        public static string FormatPresetResult(string label, int presetIndex, bool ok, string messageZh)
        {
            string head = Prefix + (label ?? "preset") + " " + presetIndex.ToString(CultureInfo.InvariantCulture);
            if (ok) return head + " ok=True";
            return head + " 失败：" + (string.IsNullOrEmpty(messageZh) ? "（运行时未给原因）" : messageZh);
        }

        /// <summary>clear（逐槽清路线）的回显：成功/失败槽数 + 首个失败原因（有失败才附）。</summary>
        public static string FormatClearResult(int okCount, int failCount, string firstFailureZh)
        {
            string s = Prefix + "clear ok=" + okCount.ToString(CultureInfo.InvariantCulture)
                + " fail=" + failCount.ToString(CultureInfo.InvariantCulture);
            if (failCount > 0 && !string.IsNullOrEmpty(firstFailureZh)) s += "：" + firstFailureZh;
            return s;
        }

        /// <summary>写完之后的当前路线线串回显（空 ⇒ "(空)"），端内验证照抄用。</summary>
        public static string FormatRouteWire(string wire)
        {
            return Prefix + "route=" + (string.IsNullOrEmpty(wire) ? "(空)" : wire);
        }

        /// <summary>open 子命令的回显（面板实例是否建起 + 是否处于显示态）。</summary>
        public static string FormatOpenResult(bool instanceExists, bool shown)
        {
            return Prefix + "open instance=" + (instanceExists ? "1" : "0") + " shown=" + (shown ? "1" : "0");
        }
    }
}
