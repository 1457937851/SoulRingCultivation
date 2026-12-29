using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· 宿主薄壳
    //
    // 职责切分（单真源采集契约，提案 §2.1）：本类只「读真源 + 搬运」，链路内禁止出现第二份
    // 引导判定 / 层数自算 / 形态判定——引导只读 SkillProjectiles.TryGetChannelState，
    // 充能只读 SkillCastStateRuntime.PeekCharges + SkillCostRules.MaxChargesOf；
    // 开关态已随 G45 落地（t 型真发：真源 = SkillToggleRuntime.SnapshotActive；ToggleEmitEnabled 总开关=true，
    // 通道名与 ddcaststate1 七段格式零变更 ⇒ 零协议变更）。
    //
    // 发送引擎 = 变化沿 + 心跳 + 预算闸（0.25s 去抖 / 2s 心跳 / 4 包/秒/玩家硬顶，数字全部
    // 取自 SkillStateBitLimits，14 单直接消费同一常量类）；接收端只落远端表（RemoteCastStateTable），
    // 显示面（头顶 3D 标签）由 TeammateStateLabelView 独立读表渲染。
    // ============================================================================================
    public static class SkillStateBitRuntime
    {
        private static readonly RemoteCastStateTable s_table = new RemoteCastStateTable();

        // ==== 发送侧状态（引导位） ====
        private static string s_prevChannelSig = "";
        private static float s_lastChannelSentAt = -1000f;
        private static string s_lastChannelSkillId = "";
        private static int s_lastChannelOrder = -1;
        private static int s_lastChannelSlot = -1;
        private static int s_lastChannelMaxMs = 0;

        // ==== 发送侧状态（充能位） ====
        private static readonly Dictionary<int, SkillChargeSnapshot> s_prevCharges = new Dictionary<int, SkillChargeSnapshot>();
        private static string s_prevChargeSig = "";
        private static float s_lastChargeSentAt = -1000f;

        // ==== 预算闸（每秒窗口） ====
        private static float s_budgetWindowStart = -1000f;
        private static int s_budgetSent = 0;
        private static bool s_budgetDroppedLogged = false;

        // ==== 发送侧状态（开关位 / t 型：G45 C1） ====
        private static string s_prevToggleSig = "";
        private static float s_lastToggleSentAt = -1000f;
        private static readonly Dictionary<int, SkillChargeRef> s_prevToggleRefs = new Dictionary<int, SkillChargeRef>();
        private static readonly List<SkillToggleSnapshot> s_toggleSnapshots = new List<SkillToggleSnapshot>(SkillToggleRuntime.MaxStatesPerOwner);

        /// <summary>单次采集到的充能条目引用（skill_id + slot，按 order 键）。</summary>
        private struct SkillChargeRef
        {
            public string SkillId;
            public int Slot;
        }

        /// <summary>
        /// 0.25s 拍子入口（CoopSyncManager.TickVisualMirror 在 s_nextVisualSyncAt 闸门之后调用）：
        /// 先发送（变化沿+心跳），后清扫（TTL 老化 + 活跃集退服/换区剔除），
        /// 顺序保证「同拍收到的包不会被立即清掉」（提案 §4.2 的清扫顺序坑）。
        /// </summary>
        public static void Tick(Player localPlayer, SoulState localSoul)
        {
            try
            {
                if (localPlayer == null || localPlayer != Player.m_localPlayer) return;
                float now = Time.time;
                SendBits(localSoul, now);
                Sweep(localPlayer, now);
                TeammateStateLabelView.EnsureHost();
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[StateBit] Tick failed: " + e.Message);
            }
        }

        private static void SendBits(SoulState localSoul, float now)
        {
            if (ZRoutedRpc.instance == null || ZNet.instance == null) return;
            if (ZNet.instance.GetPeerConnections() <= 0) return; // 单机零包（对齐 SendSkillCastVisual 早退）
            if (localSoul == null)
            {
                // 拿不到魂师（未觉醒）：引导/充能都没有可采集的真源，只复位发送侧状态，
                // 保证下次觉醒时重新触发变化沿
                ResetSendState();
                return;
            }
            SendChannelBit(now);
            SendChargeBits(localSoul, now);
            SendToggleBits(now);
        }

        // ==== 引导位：变化沿 + 心跳；结束 = c 型 value=-1 哨兵（只传起点，远端本地外推） ====
        private static void SendChannelBit(float now)
        {
            string skillId;
            int order;
            int slot;
            float elapsed;
            float maxDuration;
            bool active = SkillProjectiles.TryGetChannelState(out skillId, out order, out slot, out elapsed, out maxDuration);
            int maxMs = active ? (int)(maxDuration * 1000f) : 0;
            if (maxMs < 0) maxMs = 0;
            string curSig = active ? SkillStateBitRules.ChannelSignature(skillId, slot, maxMs) : "";
            if (!SkillStateBitRules.ShouldSend(s_prevChannelSig, curSig, now, s_lastChannelSentAt)) return;

            bool sent = false;
            if (active)
            {
                int valueMs = (int)(elapsed * 1000f);
                if (valueMs < 0) valueMs = 0;
                if (valueMs > maxMs) valueMs = maxMs;
                sent = SendPacket(SkillStateBitType.Channel, skillId, order, slot, valueMs, maxMs, now);
                if (sent)
                {
                    s_lastChannelSkillId = skillId;
                    s_lastChannelOrder = order;
                    s_lastChannelSlot = slot;
                    s_lastChannelMaxMs = maxMs;
                }
            }
            else
            {
                // 引导结束：用上一次成功发送的快照发结束哨兵（丢包由 2s 心跳前的下一次变化沿 + TTL 兜底）
                if (!string.IsNullOrEmpty(s_lastChannelSkillId) && s_lastChannelMaxMs > 0)
                {
                    sent = SendPacket(SkillStateBitType.Channel, s_lastChannelSkillId, s_lastChannelOrder, s_lastChannelSlot, -1, s_lastChannelMaxMs, now);
                }
                else
                {
                    sent = true; // 从未发过引导位就结束：没有可通知的远端状态，视为已消化
                }
            }
            if (sent)
            {
                s_prevChannelSig = curSig;
                s_lastChannelSentAt = now;
            }
        }

        // ==== 充能位：变化沿差分（值/上限变化即发）+ 已消耗集 2s 心跳 + 回满时 value=max 包 ====
        private static void SendChargeBits(SoulState soul, float now)
        {
            List<LearnedSkill> learned = null;
            try
            {
                learned = SkillSystem.ParseLearned(soul.LearnedSkills);
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[StateBit] learned parse failed: " + e.Message);
                return;
            }
            if (learned == null) return;

            var cur = new Dictionary<int, SkillChargeSnapshot>();
            var refs = new Dictionary<int, SkillChargeRef>();
            var depleted = new List<KeyValuePair<int, SkillChargeSnapshot>>();

            for (int i = 0; i < learned.Count; i++)
            {
                LearnedSkill l = learned[i];
                if (l == null || string.IsNullOrEmpty(l.SkillId)) continue;
                SkillPrimitivePlan plan;
                if (!SkillPrimitiveRunner.TryGetPlan(l, out plan)) continue;
                int max = SkillCostRules.MaxChargesOf(plan.Extras);
                if (max <= 1) continue;
                int remaining = SkillCastStateRuntime.PeekCharges(soul, l.Order, plan.Extras);
                var snap = new SkillChargeSnapshot { Order = l.Order, Remaining = remaining, Max = max };
                cur[l.Order] = snap;
                refs[l.Order] = new SkillChargeRef { SkillId = l.SkillId, Slot = l.Slot };
                if (remaining < max)
                {
                    depleted.Add(new KeyValuePair<int, SkillChargeSnapshot>(l.Order, snap));
                }
            }
            depleted.Sort(delegate (KeyValuePair<int, SkillChargeSnapshot> a, KeyValuePair<int, SkillChargeSnapshot> b)
            {
                return a.Key.CompareTo(b.Key);
            });

            string curSig = BuildChargeSig(depleted);
            if (!SkillStateBitRules.ShouldSend(s_prevChargeSig, curSig, now, s_lastChargeSentAt)) return;

            bool sentAny = false;
            List<int> changed = SkillStateBitRules.ChangedChargeOrders(s_prevCharges, cur);
            var depletedOrders = new List<int>();
            for (int i = 0; i < depleted.Count; i++)
            {
                depletedOrders.Add(depleted[i].Key);
            }
            // P2-1：变化沿与心跳合并（ChargeOrdersToSend）——距上次充能包 ≥ 心跳周期时顺带重发其余已消耗
            // 条目，否则高频变化的那条技每次把全局心跳计时清零，另一条技在远端 TTL 过期后凭空消失
            List<int> toSend = SkillStateBitRules.ChargeOrdersToSend(changed, depletedOrders, now, s_lastChargeSentAt);
            for (int i = 0; i < toSend.Count; i++)
            {
                int order = toSend[i];
                SkillChargeSnapshot snap = cur[order];
                SkillChargeRef r = refs[order];
                if (SendPacket(SkillStateBitType.Charge, r.SkillId, order, r.Slot, snap.Remaining, snap.Max, now))
                {
                    sentAny = true;
                }
            }

            if (sentAny || toSend.Count == 0)
            {
                // 全部实际发出 → 提交；或无可发条目（「变空且无差分」= 技能中途卸载定义）→ 空提交消化判定，防每拍重试
                s_prevCharges.Clear();
                foreach (var kv in cur)
                {
                    s_prevCharges[kv.Key] = kv.Value;
                }
                s_prevChargeSig = curSig;
                s_lastChargeSentAt = now;
            }
        }

        // ==== 开关位（t 型，G45 C1）：变化沿 + 心跳 + 结束沿；value 1=开 / 0=关 ====
        // 真源 = SkillToggleRuntime（本地开关态账本）；一次 Tick 只发「开着」的条目，
        // 上一拍有、这一拍没有的 order 补一包 value=0 结束沿（发送端消失由接收端 5s TTL 自愈）。
        private static void SendToggleBits(float now)
        {
            Player local = Player.m_localPlayer;
            if (local == null) return;
            int ownerId = local.GetInstanceID();
            SkillToggleRuntime.SnapshotActive(ownerId, s_toggleSnapshots, now);

            var cur = new Dictionary<int, SkillChargeRef>();
            var orders = new List<int>(s_toggleSnapshots.Count);
            for (int i = 0; i < s_toggleSnapshots.Count; i++)
            {
                SkillToggleSnapshot snap = s_toggleSnapshots[i];
                if (string.IsNullOrEmpty(snap.SkillId)) continue;
                if (cur.ContainsKey(snap.Order)) continue;
                cur[snap.Order] = new SkillChargeRef { SkillId = snap.SkillId, Slot = 0 };
                orders.Add(snap.Order);
            }
            orders.Sort();

            var sig = new StringBuilder(48);
            for (int i = 0; i < orders.Count; i++)
            {
                if (i > 0) sig.Append(';');
                sig.Append(SkillStateBitRules.ToggleSignature(cur[orders[i]].SkillId, orders[i]));
            }
            string curSig = sig.ToString();
            if (!SkillStateBitRules.ShouldSend(s_prevToggleSig, curSig, now, s_lastToggleSentAt)) return;

            bool sentAny = false;
            for (int i = 0; i < orders.Count; i++)
            {
                int order = orders[i];
                SkillChargeRef r = cur[order];
                if (SendPacket(SkillStateBitType.Toggle, r.SkillId, order, r.Slot, 1, 0, now)) sentAny = true;
            }
            foreach (var kv in s_prevToggleRefs)
            {
                if (cur.ContainsKey(kv.Key)) continue;
                if (SendPacket(SkillStateBitType.Toggle, kv.Value.SkillId, kv.Key, kv.Value.Slot, 0, 0, now)) sentAny = true;
            }

            if (sentAny || orders.Count == 0)
            {
                s_prevToggleRefs.Clear();
                foreach (var kv in cur) s_prevToggleRefs[kv.Key] = kv.Value;
                s_prevToggleSig = curSig;
                s_lastToggleSentAt = now;
            }
        }

        private static string BuildChargeSig(List<KeyValuePair<int, SkillChargeSnapshot>> depleted)
        {
            if (depleted.Count == 0) return "";
            var sb = new StringBuilder(48);
            for (int i = 0; i < depleted.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(SkillStateBitRules.ChargeSegment(depleted[i].Key, depleted[i].Value.Remaining, depleted[i].Value.Max));
            }
            return sb.ToString();
        }

        // ==== 预算闸 + 实际发包（Everybody 广播，接收端按 CoopRules.AreFriendly 过滤显示，见提案选择 F1） ====
        private static bool SendPacket(SkillStateBitType type, string skillId, int order, int slot, int value, int max, float now)
        {
            // 开关态总开关（P2-2：守卫必须真消费常量——G45 落地翻 true 即开，不再依赖硬写 return）
            if (type == SkillStateBitType.Toggle && !SkillStateBitLimits.ToggleEmitEnabled) return false;
            if (!BudgetGate(now))
            {
                if (!s_budgetDroppedLogged)
                {
                    s_budgetDroppedLogged = true;
                    DouluoPlugin.Log.LogWarning("[StateBit] 本秒发包已达硬顶 " + SkillStateBitLimits.MaxPacketsPerSecondPerPlayer.ToString()
                        + " 包/秒/玩家，丢弃本拍并等待下一拍（治理归 14 单）");
                }
                return false;
            }
            var pkg = new ZPackage();
            pkg.Write(SkillStateBitPayload.Serialize(type, skillId, order, slot, value, max));
            ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, CoopSyncManager.RpcSkillStateBit, pkg);
            s_budgetSent += 1;
            DouluoPlugin.Log.LogInfo("[StateBit] send " + SkillStateBitPayload.ToChar(type)
                + " skill=" + skillId + " order=" + order.ToString() + " slot=" + slot.ToString()
                + " value=" + value.ToString() + "/" + max.ToString());
            return true;
        }

        private static bool BudgetGate(float now)
        {
            if (now - s_budgetWindowStart >= 1f)
            {
                s_budgetWindowStart = now;
                s_budgetSent = 0;
                s_budgetDroppedLogged = false;
            }
            return SkillStateBitRules.BudgetAllows(s_budgetSent);
        }

        // ==== 接收端：整包校验后只落表（显示面由 TeammateStateLabelView 独立消费） ====
        public static void OnRpc(long sender, ZPackage pkg)
        {
            try
            {
                if (pkg == null || ZNetScene.instance == null) return;
                string text = pkg.ReadString();
                SkillStateBitType type;
                string skillId;
                int order;
                int slot;
                int value;
                int max;
                string error;
                if (!SkillStateBitPayload.TryParse(text, out type, out skillId, out order, out slot, out value, out max, out error))
                {
                    DouluoPlugin.Log.LogWarning("[StateBit] RPC 包不可用，已整包丢弃：" + (error ?? ""));
                    return;
                }
                Player caster = CoopSyncManager.FindPlayerByPeer(sender);
                // 自收守卫：Everybody 广播会本地自派发，必须在 Apply 之前早退，否则自己的状态位会落进远端表
                if (caster == null || caster == Player.m_localPlayer) return;
                int playerId = caster.GetInstanceID();
                // G45 C1：开关位落表（value 0 = 结束沿 ⇒ 摘条目；1 = 开 ⇒ 覆盖并清 Stale）
                if (type == SkillStateBitType.Toggle)
                {
                    if (value == 0) s_table.RemoveToggle(playerId, order);
                    else s_table.ApplyToggle(playerId, skillId, order, slot, value, Time.time);
                    return;
                }
                if (type == SkillStateBitType.Channel && SkillStateBitPayload.IsClear(value))
                {
                    // 结束哨兵永远允许清表（闸门 O1）：死亡打断时发送端仍会发 value=-1 结束包，
                    // 若死亡硬判排在清表之前会把结束包丢掉 → 条目最长残留 5s → 死亡后 5s 内复活闪假标签
                    s_table.RemoveChannel(playerId);
                    return;
                }
                if (type == SkillStateBitType.Channel && caster.IsDead()) return; // 死亡硬判：引导起手/心跳包不落表
                if (type == SkillStateBitType.Channel)
                {
                    s_table.ApplyChannel(playerId, skillId, order, slot, value, max, Time.time);
                }
                else
                {
                    s_table.ApplyCharge(playerId, skillId, order, slot, value, max, Time.time);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[StateBit] OnRpc failed: " + e.Message);
            }
        }

        // ==== 0.25s 拍子清扫：先 TTL 老化，再按活跃玩家集剔除退服/换区条目 ====
        private static void Sweep(Player localPlayer, float now)
        {
            s_table.SweepStale(now);
            var players = Player.GetAllPlayers();
            var activeIds = new HashSet<int>();
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                activeIds.Add(p.GetInstanceID());
            }
            int localId = localPlayer != null ? localPlayer.GetInstanceID() : 0;
            List<RemotePlayerCastState> snap = s_table.Snapshot();
            for (int i = 0; i < snap.Count; i++)
            {
                RemotePlayerCastState st = snap[i];
                if (st.PlayerId == localId || !activeIds.Contains(st.PlayerId))
                {
                    s_table.RemovePlayer(st.PlayerId);
                }
            }
        }

        /// <summary>显示面（头顶 3D 标签）读取的远端表快照。</summary>
        public static List<RemotePlayerCastState> SnapshotTable()
        {
            return s_table.Snapshot();
        }

        /// <summary>出世界整清：远端表 + 发送侧状态 + 头顶标签（CoopSyncManager.ResetOnExitWorld 调用）。</summary>
        public static void ResetOnExitWorld()
        {
            s_table.Clear();
            s_prevChannelSig = "";
            s_lastChannelSentAt = -1000f;
            s_lastChannelSkillId = "";
            s_lastChannelOrder = -1;
            s_lastChannelSlot = -1;
            s_lastChannelMaxMs = 0;
            s_prevCharges.Clear();
            s_prevChargeSig = "";
            s_lastChargeSentAt = -1000f;
            s_budgetWindowStart = -1000f;
            s_budgetSent = 0;
            s_budgetDroppedLogged = false;
            s_prevToggleSig = "";
            s_lastToggleSentAt = -1000f;
            s_prevToggleRefs.Clear();
            TeammateStateLabelView.ClearLabels();
        }

        private static void ResetSendState()
        {
            s_prevChannelSig = "";
            s_lastChannelSentAt = -1000f;
            s_lastChannelSkillId = "";
            s_lastChannelOrder = -1;
            s_lastChannelSlot = -1;
            s_lastChannelMaxMs = 0;
            s_prevCharges.Clear();
            s_prevChargeSig = "";
            s_lastChargeSentAt = -1000f;
            s_prevToggleSig = "";
            s_lastToggleSentAt = -1000f;
            s_prevToggleRefs.Clear();
        }
    }
}
