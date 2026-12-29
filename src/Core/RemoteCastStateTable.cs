using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· 远端状态表（纯 Core，零 Unity / BepInEx 引用）
    //
    // 按「玩家 instance id」挂账（Player.GetInstanceID()，SpiritRingFloat / BeastMorph 既有逐玩家
    // 账本口径；不用 ZDOID——本表纯显示用途，instance id 即够）。TTL 老化口径见
    // SkillStateBitRules.ResolveFreshness：引导位过期直接移除；充能位过期只标记 Stale
    // （保留最后一次已知真值，显示面按新口径决定灰显或清除）。
    // 换区/退服清理不在此表内做（宿主 0.25s 拍子按 Player.GetAllPlayers() 活跃集调 RemovePlayer）。
    // ============================================================================================

    /// <summary>某玩家的引导位条目（同一玩家同时至多一条引导，新包覆盖旧包）。</summary>
    public sealed class RemoteChannelEntry
    {
        public string SkillId = "";
        public int Order;
        public int Slot;
        /// <summary>发送时刻的已引导毫秒（结束哨兵已在载荷层消化，表内恒 ≥ 0）。</summary>
        public int ValueMs;
        /// <summary>最大维持毫秒（&gt; 0；解析层保证）。</summary>
        public int MaxMs;
        /// <summary>接收时刻（Time.time；外推起点 = sentAtLocal，见 SkillStateBitRules.ExtrapolateElapsed）。</summary>
        public float RecvAt;
    }

    /// <summary>某玩家单个技能的充能位条目。</summary>
    public sealed class RemoteChargeEntry
    {
        public string SkillId = "";
        public int Order;
        public int Slot;
        /// <summary>剩余层数（0..Max；= Max 即满层）。</summary>
        public int Remaining;
        /// <summary>层数上限（2..SkillCostRules.MaxCharges）。</summary>
        public int Max;
        /// <summary>接收时刻（Time.time）。</summary>
        public float RecvAt;
        /// <summary>已过 TTL（SweepStale 标记；再收到该 order 的包自动刷新回 false）。</summary>
        public bool Stale;

        /// <summary>是否值得显示：未过期且剩余 &lt; 上限（满层 = 空闲无语义，不显示）。</summary>
        public bool IsVisible
        {
            get { return !Stale && Max > 1 && Remaining < Max; }
        }
    }

    /// <summary>某玩家单个技能的开关位条目（G45 通用 toggle；t 型状态位）。</summary>
    public sealed class RemoteToggleEntry
    {
        public string SkillId = "";
        public int Order;
        public int Slot;
        /// <summary>接收时刻（Time.time；TTL 老化用）。</summary>
        public float RecvAt;
        /// <summary>已过 TTL（SweepStale 标记；再收到该 order 的 value=1 包自动刷新回 false）。</summary>
        public bool Stale;

        /// <summary>是否值得显示：未过期即显示「开」标签（关闭由 value=0 结束沿直接摘条目）。</summary>
        public bool IsVisible
        {
            get { return !Stale; }
        }
    }

    /// <summary>某玩家的全部远端状态位快照（纯数据）。</summary>
    public sealed class RemotePlayerCastState
    {
        public int PlayerId;
        public RemoteChannelEntry Channel;
        public readonly Dictionary<int, RemoteChargeEntry> Charges = new Dictionary<int, RemoteChargeEntry>();
        /// <summary>开关位条目（按 order 键；value=0 结束沿直接摘除，不留空条目）。</summary>
        public readonly Dictionary<int, RemoteToggleEntry> Toggles = new Dictionary<int, RemoteToggleEntry>();

        /// <summary>是否有「活跃状态位」值得显示（引导中，或存在未过期且已消耗的充能）。</summary>
        public bool HasVisibleStateBits
        {
            get
            {
                if (Channel != null) return true;
                foreach (var kv in Charges)
                {
                    if (kv.Value.IsVisible) return true;
                }
                foreach (var kv in Toggles)
                {
                    if (kv.Value.IsVisible) return true;
                }
                return false;
            }
        }
    }

    /// <summary>
    /// 远端技况状态表：Apply 落表 / SweepStale TTL 老化 / RemovePlayer 活跃集清扫 / Clear 出世界整清。
    /// 全部方法幂等，可从 RPC 线程（主线程派发）与 0.25s 拍子交替调用。
    /// </summary>
    public sealed class RemoteCastStateTable
    {
        private readonly Dictionary<int, RemotePlayerCastState> _players = new Dictionary<int, RemotePlayerCastState>();

        /// <summary>持有条目（引导或充能任一）的玩家数。</summary>
        public int PlayerCount { get { return _players.Count; } }

        /// <summary>落一条引导位（覆盖同玩家旧引导位；maxMs ≤ 0 视为无效调用 → 等价 RemoveChannel）。</summary>
        public void ApplyChannel(int playerId, string skillId, int order, int slot, int valueMs, int maxMs, float recvAt)
        {
            if (maxMs <= 0)
            {
                RemoveChannel(playerId);
                return;
            }
            RemotePlayerCastState st = Ensure(playerId);
            st.Channel = new RemoteChannelEntry
            {
                SkillId = skillId ?? "",
                Order = order,
                Slot = slot,
                ValueMs = valueMs < 0 ? 0 : valueMs,
                MaxMs = maxMs,
                RecvAt = recvAt,
            };
        }

        /// <summary>移除该玩家的引导位（结束哨兵 / 死亡硬判 / 无效包的消费口）。</summary>
        public void RemoveChannel(int playerId)
        {
            RemotePlayerCastState st;
            if (!_players.TryGetValue(playerId, out st)) return;
            st.Channel = null;
            PruneIfEmpty(st);
        }

        /// <summary>
        /// 落一条充能位（按 order 覆盖；max ≤ 1 = 单层技无充能语义 → 等价移除该 order 旧条目）。
        /// 已有条目重收包 ⇒ 刷新 RecvAt 并清除 Stale（丢包自愈）。
        /// </summary>
        public void ApplyCharge(int playerId, string skillId, int order, int slot, int remaining, int max, float recvAt)
        {
            if (max <= 1)
            {
                RemoveCharge(playerId, order);
                return;
            }
            RemotePlayerCastState st = Ensure(playerId);
            st.Charges[order] = new RemoteChargeEntry
            {
                SkillId = skillId ?? "",
                Order = order,
                Slot = slot,
                Remaining = remaining < 0 ? 0 : (remaining > max ? max : remaining),
                Max = max,
                RecvAt = recvAt,
                Stale = false,
            };
        }

        /// <summary>
        /// 落一条开关位（t 型）：value ≠ 0 覆盖该 order 条目并清 Stale；value = 0 = 结束沿 ⇒ 直接摘除。
        /// </summary>
        public void ApplyToggle(int playerId, string skillId, int order, int slot, int value, float recvAt)
        {
            if (value == 0)
            {
                RemoveToggle(playerId, order);
                return;
            }
            RemotePlayerCastState st = Ensure(playerId);
            st.Toggles[order] = new RemoteToggleEntry
            {
                SkillId = skillId ?? "",
                Order = order,
                Slot = slot,
                RecvAt = recvAt,
                Stale = false,
            };
        }

        /// <summary>移除该玩家某个 order 的开关位。</summary>
        public void RemoveToggle(int playerId, int order)
        {
            RemotePlayerCastState st;
            if (!_players.TryGetValue(playerId, out st)) return;
            st.Toggles.Remove(order);
            PruneIfEmpty(st);
        }

        /// <summary>移除该玩家某个 order 的充能位。</summary>
        public void RemoveCharge(int playerId, int order)
        {
            RemotePlayerCastState st;
            if (!_players.TryGetValue(playerId, out st)) return;
            st.Charges.Remove(order);
            PruneIfEmpty(st);
        }

        /// <summary>
        /// TTL 老化（只降级不误删别的玩家）：过期引导位移除；过期充能位标 Stale 保留最后真值。
        /// 空桶（无引导且无充能）顺手剪掉。
        /// </summary>
        public void SweepStale(float now)
        {
            var empty = new List<int>();
            foreach (var kv in _players)
            {
                RemotePlayerCastState st = kv.Value;
                if (st.Channel != null
                    && SkillStateBitRules.ResolveFreshness(now, st.Channel.RecvAt) == SkillStateBitFreshness.Stale)
                {
                    st.Channel = null;
                }
                var staleOrders = new List<int>();
                foreach (var ckv in st.Charges)
                {
                    if (SkillStateBitRules.ResolveFreshness(now, ckv.Value.RecvAt) == SkillStateBitFreshness.Stale)
                    {
                        staleOrders.Add(ckv.Key);
                    }
                }
                for (int i = 0; i < staleOrders.Count; i++)
                {
                    st.Charges[staleOrders[i]].Stale = true;
                }
                // 开关位：过期只标 Stale（不删条目 —— 显示层按 IsVisible 决定是否灰显/跳过；
                // 真正的摘除由 value=0 结束沿或活跃集清扫负责）
                foreach (var tkv in st.Toggles)
                {
                    if (SkillStateBitRules.ResolveFreshness(now, tkv.Value.RecvAt) == SkillStateBitFreshness.Stale)
                    {
                        tkv.Value.Stale = true;
                    }
                }
                if (st.Channel == null && st.Charges.Count == 0 && st.Toggles.Count == 0)
                {
                    empty.Add(kv.Key);
                }
            }
            for (int i = 0; i < empty.Count; i++)
            {
                _players.Remove(empty[i]);
            }
        }

        /// <summary>移除某玩家的全部条目（退服 / 换区活跃集清扫）；幂等。</summary>
        public void RemovePlayer(int playerId)
        {
            _players.Remove(playerId);
        }

        /// <summary>整表清空（出世界）；幂等。</summary>
        public void Clear()
        {
            _players.Clear();
        }

        /// <summary>按 playerId 升序返回非空桶快照（拷贝列表，遍历期间可安全增删）。</summary>
        public List<RemotePlayerCastState> Snapshot()
        {
            var list = new List<RemotePlayerCastState>(_players.Values);
            list.Sort(delegate (RemotePlayerCastState a, RemotePlayerCastState b)
            {
                return a.PlayerId.CompareTo(b.PlayerId);
            });
            return list;
        }

        private RemotePlayerCastState Ensure(int playerId)
        {
            RemotePlayerCastState st;
            if (!_players.TryGetValue(playerId, out st))
            {
                st = new RemotePlayerCastState { PlayerId = playerId };
                _players.Add(playerId, st);
            }
            return st;
        }

        private void PruneIfEmpty(RemotePlayerCastState st)
        {
            if (st.Channel == null && st.Charges.Count == 0 && st.Toggles.Count == 0)
            {
                _players.Remove(st.PlayerId);
            }
        }
    }
}
