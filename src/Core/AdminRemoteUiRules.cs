using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // A06-c（服主远程管理 · 第三单 · 面板 UI 收口）：面板侧纯规则（零 Unity，离线 xUnit 直测）。
    //   ① AdminTargetBindingRules：目标选择器「同名玩家按 Player/peer 绑定」——条目绑定 peerId、同名显示加后缀；
    //   ② AdminSnapshotQueryThrottle：房主侧同一目标快照查询节流窗（具名常量 1 次/秒，防选择器快速切换刷包）；
    //   ③ AdminRemoteWaitState：等待态状态机（发出→禁用→回执/超时→恢复）；
    //   ④ AdminRemoteConfirmRules：不可逆远程操作确认浮层正文（「将修改队友 <名> 的存档并立即保存，不可撤销」+ 具体后果）；
    //   ⑤ AdminRemoteSnapshotFormatter：远程快照只读行（武魂/等级/魂环年份/已学魂技/冷却概要）。
    // 本文件不碰协议（AdminRemoteProtocol / AdminRemoteRules 零改动）也不碰 Unity。
    // ============================================================================================

    /// <summary>在线目标条目（面板从 Player.GetAllPlayers() 收集后喂给规则层；纯数据）。</summary>
    public sealed class AdminTargetEntry
    {
        public string PlayerName = "";
        public long PeerId;
        public bool IsLocal;
    }

    /// <summary>绑定后的目标选择器条目：显示标签（同名加后缀）与真实玩家名/peer 分开保存（发送按 PeerId，不按名字找）。</summary>
    public sealed class AdminTargetBinding
    {
        public string PlayerName = "";
        public string DisplayLabel = "";
        public long PeerId;
        public bool IsLocal;
        public bool DuplicateName;
    }

    /// <summary>目标选择器同名消歧/绑定表（纯规则）：同名玩家显示加后缀、选中项按 peerId 恢复。</summary>
    public static class AdminTargetBindingRules
    {
        /// <summary>
        /// 构建绑定表：保留传入顺序（面板已把本机置顶）。同名（Ordinal、Trim 后）多于 1 个时按 peerId 升序编号
        /// （peerId==0 的排在同名组末尾），同名组内全部加后缀「名字 (1)」「名字 (2)」…；唯一名显示原名不改变现有显示。
        /// </summary>
        public static List<AdminTargetBinding> BuildBindings(IReadOnlyList<AdminTargetEntry> entries)
        {
            var result = new List<AdminTargetBinding>();
            if (entries == null) return result;

            var nameCount = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                AdminTargetEntry e = entries[i];
                if (e == null) continue;
                string name = (e.PlayerName ?? "").Trim();
                if (name.Length == 0) continue;
                int c;
                nameCount.TryGetValue(name, out c);
                nameCount[name] = c + 1;
            }

            var dupGroups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                AdminTargetEntry e = entries[i];
                if (e == null) continue;
                string name = (e.PlayerName ?? "").Trim();
                if (name.Length == 0) continue;
                int count;
                if (!nameCount.TryGetValue(name, out count) || count <= 1) continue;
                List<int> group;
                if (!dupGroups.TryGetValue(name, out group)) { group = new List<int>(); dupGroups[name] = group; }
                group.Add(i);
            }

            var serialByEntryIndex = new Dictionary<int, int>();
            foreach (KeyValuePair<string, List<int>> kv in dupGroups)
            {
                List<int> group = kv.Value;
                group.Sort(delegate (int a, int b)
                {
                    long pa = entries[a].PeerId;
                    long pb = entries[b].PeerId;
                    if (pa == pb) return a.CompareTo(b);
                    if (pa == 0L) return 1;
                    if (pb == 0L) return -1;
                    return pa.CompareTo(pb);
                });
                for (int i = 0; i < group.Count; i++) serialByEntryIndex[group[i]] = i + 1;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                AdminTargetEntry e = entries[i];
                if (e == null) continue;
                string name = (e.PlayerName ?? "").Trim();
                if (name.Length == 0) continue;
                int count;
                nameCount.TryGetValue(name, out count);
                bool dup = count > 1;
                int serial;
                string label = name;
                if (dup && serialByEntryIndex.TryGetValue(i, out serial))
                {
                    label = name + " (" + serial.ToString(CultureInfo.InvariantCulture) + ")";
                }
                result.Add(new AdminTargetBinding
                {
                    PlayerName = name,
                    DisplayLabel = label,
                    PeerId = e.PeerId,
                    IsLocal = e.IsLocal,
                    DuplicateName = dup
                });
            }
            return result;
        }

        /// <summary>按 peerId 恢复选中项下标（刷新选择器后保持选中同一名玩家；未找到返回 -1）。</summary>
        public static int IndexOfPeer(IReadOnlyList<AdminTargetBinding> bindings, long peerId)
        {
            if (bindings == null || peerId == 0L) return -1;
            for (int i = 0; i < bindings.Count; i++)
            {
                AdminTargetBinding b = bindings[i];
                if (b != null && b.PeerId == peerId) return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// 房主侧快照查询节流窗（A06-c）：同一目标 peer 在 MinIntervalSeconds 内最多发一次查询，防选择器快速切换刷包。
    /// 不改协议，纯 UI 侧节流；按 peerId 记账（同名玩家互不串）。
    /// </summary>
    public sealed class AdminSnapshotQueryThrottle
    {
        public const float MinIntervalSeconds = 1f;

        private readonly Dictionary<long, float> _lastAtByPeer = new Dictionary<long, float>();

        /// <summary>节流窗纯判定：now &lt; lastAt（时间源重置）放行；距上次已满 MinIntervalSeconds 放行。</summary>
        public static bool WindowAllows(float lastAt, float now)
        {
            if (now < lastAt) return true;
            return now - lastAt >= MinIntervalSeconds;
        }

        public bool TryAcquire(long peerId, float now)
        {
            if (peerId == 0L) return false;
            float last;
            if (_lastAtByPeer.TryGetValue(peerId, out last) && !WindowAllows(last, now)) return false;
            _lastAtByPeer[peerId] = now;
            return true;
        }

        public void Reset()
        {
            _lastAtByPeer.Clear();
        }

        /// <summary>清除某 peer 的节流记录（远程 op 完成后面板强制重查该目标快照时用）。</summary>
        public void Forget(long peerId)
        {
            _lastAtByPeer.Remove(peerId);
        }
    }

    public enum AdminWaitTransition
    {
        None,
        StillWaiting,
        Settled
    }

    /// <summary>
    /// 等待态状态机（A06-c）：远程 op 发出 → 面板禁用操作按钮（Waiting=true）→ 挂起清零（回执/超时）→ 恢复。
    /// 只做面板 UI 层判定：不改挂起表语义（超时真源仍是 AdminRemotePendingTable.DefaultTimeoutSeconds 与运行时 Tick）。
    /// </summary>
    public sealed class AdminRemoteWaitState
    {
        public bool Waiting { get; private set; }
        public long PeerId { get; private set; }
        public float StartedAt { get; private set; }

        /// <summary>发出远程 op：进入等待态（peerId 0 无效，返回 false 不进入）。</summary>
        public bool Begin(long peerId, float now)
        {
            if (peerId == 0L) return false;
            Waiting = true;
            PeerId = peerId;
            StartedAt = now;
            return true;
        }

        /// <summary>
        /// 每拍轮询：挂起数清零（回执/超时被运行时回收）⇒ Settled；超过挂起表超时仍挂起（兜底）⇒ Settled；
        /// 否则仍等待。非等待态返回 None。
        /// </summary>
        public AdminWaitTransition Poll(int pendingOpCount, float now)
        {
            if (!Waiting) return AdminWaitTransition.None;
            if (pendingOpCount <= 0)
            {
                Waiting = false;
                return AdminWaitTransition.Settled;
            }
            if (now - StartedAt > AdminRemotePendingTable.DefaultTimeoutSeconds)
            {
                Waiting = false;
                return AdminWaitTransition.Settled;
            }
            return AdminWaitTransition.StillWaiting;
        }

        public void Reset()
        {
            Waiting = false;
            PeerId = 0L;
            StartedAt = 0f;
        }
    }

    /// <summary>不可逆远程操作的确认浮层正文（纯规则；不可逆判定单源仍是 AdminRemoteOps.IsIrreversible）。</summary>
    public static class AdminRemoteConfirmRules
    {
        public const string ConfirmTitle = "远程操作确认";

        /// <summary>
        /// 确认正文：固定警示「将修改队友 <显示名> 的存档并立即保存，不可撤销」＋该 op 的具体后果。
        /// 非不可逆 op（加环/加技）返回空串（调用方不弹确认，沿用 A06-a 分类）。
        /// </summary>
        public static string BuildBody(int opCode, string targetDisplayName, string param)
        {
            if (!AdminRemoteOps.IsIrreversible(opCode)) return "";
            string name = string.IsNullOrWhiteSpace(targetDisplayName) ? "（未知队友）" : targetDisplayName.Trim();
            string consequence;
            if (opCode == AdminRemoteOps.OpSwitchSoul)
            {
                string wuhun = string.IsNullOrWhiteSpace(param) ? "所选武魂" : param.Trim();
                consequence = "操作：换魂（目标武魂 " + wuhun + "）—— 对方的武魂、魂环与全部已学魂技将被清空并更换为新武魂（等级上限可能同步回落）。";
            }
            else if (opCode == AdminRemoteOps.OpClearSkillsAll)
            {
                consequence = "操作：清技（全清）—— 对方的全部已学魂技将被清空。";
            }
            else if (opCode == AdminRemoteOps.OpClearSkillOne)
            {
                string skill = string.IsNullOrWhiteSpace(param) ? "所选魂技" : param.Trim();
                consequence = "操作：清技（按技能）—— 对方将失去魂技「" + skill + "」。";
            }
            else
            {
                consequence = "操作：" + AdminRemoteOps.Describe(opCode) + "（" + (param ?? "") + "）。";
            }
            return "将修改队友「" + name + "」的存档并立即保存，不可撤销。\n" + consequence + "\n确定执行？";
        }
    }

    /// <summary>远程快照 → 面板只读行（纯格式化；复用面板 self 态技能行文案口径）。</summary>
    public static class AdminRemoteSnapshotFormatter
    {
        public const string QueryWaitingText = "查询中…";
        public const string QueryFailedText = "查询失败（目标未回应或离线）";
        public const string LocalTargetText = "本机目标：不查询远程快照";
        public const string NoTargetText = "未选择目标";

        public sealed class Row
        {
            public string Label = "";
            public string Meta = "";
        }

        /// <summary>魂技类型中文（与面板 self 态 RefreshSkillRows 同口径；未知类型原样保留不丢信息）。</summary>
        public static string TypeZh(string type)
        {
            if (type == "truebody") return "真身";
            if (type == "active") return "主动";
            if (type == "passive") return "被动";
            return type ?? "";
        }

        /// <summary>
        /// 远程快照 → 只读行：武魂+等级 / 魂环年份 / 每条已学魂技（主标签「显示名（类型 · 槽N）」，Meta「技能ID或武魂ID · 环年份」）
        /// / 冷却概要。已学魂技解码走 AdminRemoteSnapshot.DecodeSkills（SoulSaveCodec 单源）。
        /// </summary>
        public static List<Row> BuildRows(AdminRemoteSnapshot snapshot)
        {
            var rows = new List<Row>();
            if (snapshot == null) return rows;

            string wuhunId = snapshot.WuhunId ?? "";
            string wuhunName = string.IsNullOrEmpty(wuhunId) ? "未觉醒/无" : WuhunData.NameOf(wuhunId);
            string header = "武魂：" + wuhunName
                + (string.IsNullOrEmpty(wuhunId) ? "" : "（" + wuhunId + "）")
                + "　等级 " + snapshot.Level.ToString(CultureInfo.InvariantCulture);
            rows.Add(new Row { Label = header });

            var ringParts = new List<string>();
            if (!string.IsNullOrEmpty(snapshot.RingYearsCsv))
            {
                string[] years = snapshot.RingYearsCsv.Split(',');
                for (int i = 0; i < years.Length; i++)
                {
                    string y = (years[i] ?? "").Trim();
                    if (y.Length > 0) ringParts.Add(y);
                }
            }
            rows.Add(new Row
            {
                Label = ringParts.Count == 0
                    ? "魂环：无"
                    : "魂环（" + ringParts.Count.ToString(CultureInfo.InvariantCulture) + "）：" + string.Join("、", ringParts.ToArray())
            });

            List<SkillRefRecord> skills = snapshot.DecodeSkills();
            int skillShown = 0;
            if (skills != null)
            {
                for (int i = 0; i < skills.Count; i++)
                {
                    SkillRefRecord s = skills[i];
                    if (s == null) continue;
                    string display = (s.Prefix ?? "") + (s.Name ?? "");
                    if (string.IsNullOrEmpty(display)) display = s.SkillId ?? "";
                    rows.Add(new Row
                    {
                        Label = display + "（" + TypeZh(s.Type) + " · 槽" + s.Slot.ToString(CultureInfo.InvariantCulture) + "）",
                        Meta = (string.IsNullOrEmpty(s.SkillId) ? (s.WuhunId ?? "") : s.SkillId)
                            + " · 环" + s.RingYear.ToString(CultureInfo.InvariantCulture)
                    });
                    skillShown++;
                }
            }
            if (skillShown == 0) rows.Add(new Row { Label = "魂技：无" });

            rows.Add(new Row { Label = "冷却：" + FormatCooldownHuman(snapshot.CooldownSummary) });
            return rows;
        }

        /// <summary>冷却概要 `slot:剩余秒`（逗号分隔）→ 人话「槽N 剩 X 秒」；空=无；不识别的片段原样保留不吞信息。</summary>
        public static string FormatCooldownHuman(string summary)
        {
            if (string.IsNullOrWhiteSpace(summary)) return "无";
            string[] entries = summary.Split(',');
            var parts = new List<string>();
            for (int i = 0; i < entries.Length; i++)
            {
                string e = (entries[i] ?? "").Trim();
                if (e.Length == 0) continue;
                int colon = e.IndexOf(':');
                if (colon <= 0 || colon >= e.Length - 1)
                {
                    parts.Add(e);
                    continue;
                }
                string slot = e.Substring(0, colon).Trim();
                string secs = e.Substring(colon + 1).Trim();
                parts.Add("槽" + slot + " 剩 " + secs + " 秒");
            }
            if (parts.Count == 0) return "无";
            return string.Join("；", parts.ToArray());
        }
    }
}
