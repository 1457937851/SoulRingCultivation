using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // G45 通用 toggle 框架 · G27-C1 —— 开关态账本（纯 Core，零 Unity / ZDO / RPC / 存档）。
    //
    // 键：(玩家 instance id, skillId)。玩家侧用 `Player.GetInstanceID()`（与 M8-13e 远端状态表 /
    // SpiritRingFloat / BeastMorph / 赋能账本同一口径）；技能侧用最终身份的 plan.SkillId
    // （G44 槽重绑后 Cast 已换身份 ⇒ 键随最终定义，不用 order —— order 会随重绑/换槽漂移）。
    // 为什么不是 CWT<SoulState, …>（设计 §2.2 的写法）：SoulState 在 Unity 层，Core 不认识它
    // （跨程序集引用会把 tests 工程拖下水）。instance id 是既有替代口径（<see cref="SkillEmpowerRuntime"/> 同），
    // 代价是必须在换魂/出世界/重载时显式清场 —— 三条清场点都已接在既有链上（见宿主调用点）。
    //
    // 状态数据（每键一条）：开启时刻 / 下一个 drain 拍子 / 累计 drain 拍数 / 记录时的 SoulId。
    // 账本**不落存档**、不跨世界（重进世界从头开始，与充能/多段/赋能同口径）。
    //
    // 容量（与赋能账本同形三闸，保守方向：宁可不开关也不悄悄淘汰活跃态）：
    //   ① <see cref="MaxStatesPerOwner"/> 单玩家在册上限；
    //   ② <see cref="MaxEntries"/> 全表硬上限（超帽先回收陈旧再拒新）；
    //   ③ <see cref="MaxIdleSeconds"/> 陈旧判定（仅在超帽回收时使用）。
    // ============================================================================================

    /// <summary>单个开关态条目（值型快照 + 账本内部形态；宿主只读快照，禁直接改账本对象）。</summary>
    public sealed class SkillToggleState
    {
        public string SkillId = "";
        /// <summary>进入开关态时的槽 order（退 CD 写回要用；G44 重绑后以最新一次 Enter 为准）。</summary>
        public int Order;
        /// <summary>进入时的魂身份（换魂 ⇒ 强制 Exit，不退 CD）。</summary>
        public string SoulId = "";
        /// <summary>开启时刻（Time.time；drain 拍子与 MinOnSeconds/守卫都以它为原点）。</summary>
        public float ActivatedAt;
        /// <summary>下一个持续消耗拍子的到点时刻（= 开启 + k×1s；卡帧不批量补扣）。</summary>
        public float NextDrainAt;
        /// <summary>已结算的 drain 拍数（审计/测试；不参与判定）。</summary>
        public int DrainTicks;
        /// <summary>
        /// 本次开关态**累计已扣的扣租秒数**（探针波 A：dd_togglestate 的 drainChargedSeconds 数据源）。
        /// 纯记账字段：每收一拍 += <see cref="SkillToggleRules.DrainTickSeconds"/>，不参与任何判定。
        /// 用途 = 卡帧判据：chargedSeconds 明显小于 onSeconds 即证明卡帧期间**没有补扣**（一拍最多一秒）。
        /// </summary>
        public float DrainChargedSeconds;
        /// <summary>最近一次被 ticker 观察到的时刻（陈旧回收用）。</summary>
        public float LastSeenAt;
    }

    /// <summary>ticker 只读快照（拷贝值；账本并发/中途 Exit 都不会让宿主读到半更新条目）。</summary>
    public struct SkillToggleSnapshot
    {
        public string SkillId;
        public int Order;
        public string SoulId;
        public float ActivatedAt;
        public float NextDrainAt;
        public int DrainTicks;
        /// <summary>累计已扣的扣租秒数（= ticker 逐拍累加，探针只读）。</summary>
        public float DrainChargedSeconds;
    }

    /// <summary>
    /// 一次开关态**退出记录**（探针波 A：dd_togglestate 的 lastExit 数据源；只读展示，不参与判定）。
    /// 为什么单独留记录：退出原因目前只进 LogDebug（装包 LogLevels 不含 Debug ⇒ 落不了盘），
    /// 而 G45 第 6/7 项判据（drain 打空自动关 / 死亡·换魂·退世界·定义删除四种自动关）
    /// 必须在 states 归零之后仍能读到「为什么关的」。
    /// </summary>
    public struct SkillToggleExitRecord
    {
        /// <summary>退出的技能（= 账本键的 skillId）。</summary>
        public string SkillId;
        /// <summary>退出裁决原因（<see cref="SkillToggleExitReason"/> 单源）。</summary>
        public SkillToggleExitReason Reason;
        /// <summary>退出时刻（Time.time；脏时钟记 0）。</summary>
        public float At;
    }

    /// <summary>开关态账本：(玩家 instance id, skillId) → <see cref="SkillToggleState"/>。全部方法幂等。</summary>
    public static class SkillToggleRuntime
    {
        /// <summary>单玩家同时在册的开关技上限（现实只需「同屏开关技数」；防脏 id 撑爆）。</summary>
        public const int MaxStatesPerOwner = 8;

        /// <summary>全表硬上限（一条约 80B ⇒ 满表约 20KB，可忽略）。</summary>
        public const int MaxEntries = 256;

        /// <summary>陈旧判定（秒）：距上次被观察超过此值的条目可在超帽时回收（远大于任何合理开关）。</summary>
        public const float MaxIdleSeconds = 600f;

        private static readonly Dictionary<Key, SkillToggleState> s_states =
            new Dictionary<Key, SkillToggleState>();

        /// <summary>
        /// 最近一次退出记录（(owner, skillId) → 记录；**探针只读**）。
        /// 与 s_states 分开存：states 清空后记录仍要在（否则 states=0 时读不到 lastExit）；
        /// 容量 = 每玩家 <see cref="MaxStatesPerOwner"/> 条（超帽按 At 淘汰最旧，与状态账本同量级）。
        /// </summary>
        private static readonly Dictionary<Key, SkillToggleExitRecord> s_lastExit =
            new Dictionary<Key, SkillToggleExitRecord>();

        /// <summary>账本键：(玩家 instance id, skillId)。skillId 归一到原串（Ordinal；四张旁表同口径）。</summary>
        private readonly struct Key : IEquatable<Key>
        {
            public readonly int Owner;
            public readonly string Skill;

            public Key(int owner, string skillId)
            {
                Owner = owner;
                Skill = skillId ?? "";
            }

            public bool Equals(Key other)
            {
                return Owner == other.Owner && string.Equals(Skill, other.Skill, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is Key && Equals((Key)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = 17;
                    h = h * 31 + Owner;
                    h = h * 31 + (Skill != null ? Skill.GetHashCode() : 0);
                    return h;
                }
            }
        }

        /// <summary>
        /// 在册条目总数（**双源**：真 toggle 账本 + 片 4c-3 域活性账本；审计/测试；含尚未回收的陈旧条目）。
        /// <para>片 4c-3（四审 A-new-4 R2）：Count/SnapshotActive 也双源合并是刻意的 —— 9 个被动消费点里有 3 个
        /// 读的是 Count/SnapshotActive 而不是 IsActive（斩马窗口 / 跨端状态位 / 探针），只合并 IsActive
        /// 会让它们继续瞎。想只数真 toggle（两个执法点）用 <see cref="CountTogglesOnly"/>。</para>
        /// </summary>
        public static int Count { get { return s_states.Count + SkillZoneActivityRuntime.Count; } }

        /// <summary>
        /// **只数真 toggle**（片 4c-3 执法点专用：<c>TickToggles</c> / <c>ForceExitToggles</c>）。
        /// 域条目绝不能进这两个执法点：TickToggles 的 DefinitionGone 判据（v4 无 Extras.Toggle）会把刚生成的域
        /// 立刻强行退出（秒杀复活）；ForceExitToggles 的死亡路径若也清域，就与域自身 despawn 链双清。
        /// </summary>
        public static int CountTogglesOnly { get { return s_states.Count; } }

        /// <summary>该玩家在册条目数（容量闸判据；测试用）。</summary>
        public static int CountForOwner(int ownerId)
        {
            int n = 0;
            foreach (var kv in s_states)
            {
                if (kv.Key.Owner == ownerId) n++;
            }
            return n;
        }

        /// <summary>
        /// 进入（或重入）开关态：置 Active、记开启时刻与首拍到点、清拍数。
        /// 拒绝情形（都返回 false，宿主按「没能开启」处理，不写任何旧态）：
        /// skillId 空 / 时钟脏 / 单玩家超帽（先回收陈旧）/ 全表超帽（先回收陈旧）。
        /// </summary>
        public static bool Enter(int ownerId, string skillId, int order, string soulId, float now)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            if (!SkillToggleRules.Finite(now)) return false;

            var key = new Key(ownerId, skillId);
            bool exists = s_states.ContainsKey(key);
            if (!exists)
            {
                PruneOwner(ownerId, now);
                if (CountForOwner(ownerId) >= MaxStatesPerOwner) return false;
                if (s_states.Count >= MaxEntries)
                {
                    PruneIdle(now);
                    if (s_states.Count >= MaxEntries) return false;
                }
            }

            var st = new SkillToggleState
            {
                SkillId = skillId,
                Order = order,
                SoulId = soulId ?? "",
                ActivatedAt = now,
                NextDrainAt = now + SkillToggleRules.DrainTickSeconds,
                DrainTicks = 0,
                LastSeenAt = now,
            };
            s_states[key] = st;
            return true;
        }

        /// <summary>按 (owner, skillId) 取条目（宿主读侧；返回账本实例，**只读约定**）。</summary>
        public static bool TryGet(int ownerId, string skillId, out SkillToggleState state)
        {
            state = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_states.TryGetValue(new Key(ownerId, skillId), out state) && state != null;
        }

        /// <summary>
        /// 是否处于「开着」态（宿主每帧 tick / G43 采集点的唯一判据）。
        /// <para><b>片 4c-3（四审 A-new-1 乙案）：双源门面</b> = 真 toggle 账本 ∨ 域活性账本
        /// （<see cref="SkillZoneActivityRuntime"/>）。v4 开关技的「开着」由 zone 层（35 行域）/独占钩子（9 行）
        /// 承载，都记在域账本里 ⇒ 9 个被动消费点（工坊活性 / 斩马窗口 / 空中跳 / 脚底平台 / 飞雷神门控 /
        /// HUD 锁豁免 / 跨端状态位 / 两个执法点）**真零改动**自动重接。</para>
        /// </summary>
        public static bool IsActive(int ownerId, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            if (s_states.ContainsKey(new Key(ownerId, skillId))) return true;
            return SkillZoneActivityRuntime.IsActive(ownerId, skillId);
        }

        /// <summary>退出开关态（幂等；返回是否确有条目被移除）。</summary>
        public static bool Exit(int ownerId, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_states.Remove(new Key(ownerId, skillId));
        }

        /// <summary>退出该玩家的全部开关态（死亡 / 换魂 / 清场用；返回移除条数）。</summary>
        public static int ExitOwner(int ownerId)
        {
            List<Key> keys = null;
            foreach (var kv in s_states)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (keys == null) keys = new List<Key>(4);
                keys.Add(kv.Key);
            }
            if (keys == null) return 0;
            for (int i = 0; i < keys.Count; i++) s_states.Remove(keys[i]);
            return keys.Count;
        }

        /// <summary>
        /// 抓该玩家全部活跃条目的快照（**双源合并**：真 toggle + 域活性；buffer 先清空再填）。
        /// 顺带刷新 LastSeenAt（陈旧回收只看「还在被观察的」条目）。
        /// <para>域条目的 Order 由 Enter 时从施放链取（六审 B-3）：StateBit:227 按 snap.Order 去重，
        /// 缺省 0 会让多域全塌成一条 order=0 状态位。域条目的 DrainTicks/DrainChargedSeconds 为 0
        /// 是正确读数（drain 在域侧，C 级七审③）。</para>
        /// </summary>
        public static int SnapshotActive(int ownerId, List<SkillToggleSnapshot> buffer, float now)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            SnapshotTogglesInto(ownerId, buffer, now);
            SkillZoneActivityRuntime.AppendToToggleSnapshots(ownerId, buffer, now);
            return buffer.Count;
        }

        /// <summary>
        /// **只抓真 toggle** 的快照（片 4c-3 两个执法点专用：<c>TickToggles</c> / <c>ForceExitToggles</c>）。
        /// 域条目一律不进（理由见 <see cref="CountTogglesOnly"/>）。
        /// </summary>
        public static int SnapshotActiveTogglesOnly(int ownerId, List<SkillToggleSnapshot> buffer, float now)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            SnapshotTogglesInto(ownerId, buffer, now);
            return buffer.Count;
        }

        private static void SnapshotTogglesInto(int ownerId, List<SkillToggleSnapshot> buffer, float now)
        {
            foreach (var kv in s_states)
            {
                if (kv.Key.Owner != ownerId) continue;
                SkillToggleState st = kv.Value;
                if (SkillToggleRules.Finite(now)) st.LastSeenAt = now;
                buffer.Add(new SkillToggleSnapshot
                {
                    SkillId = st.SkillId,
                    Order = st.Order,
                    SoulId = st.SoulId,
                    ActivatedAt = st.ActivatedAt,
                    NextDrainAt = st.NextDrainAt,
                    DrainTicks = st.DrainTicks,
                    DrainChargedSeconds = st.DrainChargedSeconds,
                });
            }
        }

        /// <summary>
        /// 收一拍持续消耗：到点（now ≥ NextDrainAt）⇒ 返回 true 并推进下一拍到 <c>now + 1s</c>。
        /// 卡帧不批量补扣（一个拍子最多扣一秒：少扣在玩家侧，方向保守；补扣会把长时间冻帧变成一次暴扣）。
        /// 是否够扣由宿主先按 <see cref="SkillToggleRules.CanAfford"/> 判——本方法**不动**任何资源。
        /// </summary>
        public static bool TryCollectDrain(int ownerId, string skillId, float now, out float drainSeconds)
        {
            drainSeconds = 0f;
            SkillToggleState st;
            if (!TryGet(ownerId, skillId, out st)) return false;
            if (!SkillToggleRules.Finite(now) || now < st.NextDrainAt) return false;
            drainSeconds = SkillToggleRules.DrainTickSeconds;
            st.NextDrainAt = now + SkillToggleRules.DrainTickSeconds;
            st.DrainTicks++;
            // 探针波 A：累计记账（零判定影响）——卡帧不补扣的可观测形态 = 该值 < 经过秒数
            st.DrainChargedSeconds += drainSeconds;
            st.LastSeenAt = now;
            return true;
        }

        /// <summary>该玩家的陈旧条目回收（超过 <see cref="MaxIdleSeconds"/> 未被观察 ⇒ 移除）。返回条数。</summary>
        public static int PruneOwner(int ownerId, float now)
        {
            return Prune(ownerId, now, true);
        }

        /// <summary>全表陈旧回收（仅超帽时调用；返回条数）。</summary>
        public static int PruneIdle(float now)
        {
            return Prune(0, now, false);
        }

        private static int Prune(int ownerId, float now, bool ownerScoped)
        {
            if (!SkillToggleRules.Finite(now)) return 0;
            List<Key> stale = null;
            foreach (var kv in s_states)
            {
                if (ownerScoped && kv.Key.Owner != ownerId) continue;
                if (now - kv.Value.LastSeenAt <= MaxIdleSeconds) continue;
                if (stale == null) stale = new List<Key>(4);
                stale.Add(kv.Key);
            }
            if (stale == null) return 0;
            for (int i = 0; i < stale.Count; i++) s_states.Remove(stale[i]);
            return stale.Count;
        }

        /// <summary>清该玩家（换魂/单个玩家离场；返回条数）。</summary>
        public static int ClearOwner(int ownerId)
        {
            return ExitOwner(ownerId);
        }

        /// <summary>
        /// 整表清空（出世界 / 定义库重载；返回条数）。
        /// **退出记录不清**：那是「刚才为什么被关」的历史证据（dd_togglestate 的 lastExit），
        /// 清掉就等于 states 归零后永远读不到原因；容量由 <see cref="NoteExit"/> 的全局上限兜住。
        /// </summary>
        public static int ClearAll()
        {
            int n = s_states.Count;
            s_states.Clear();
            return n;
        }

        /// <summary>
        /// 逐条记录「本次清场会关掉哪些开关态、原因是什么」（探针波 A 的唯一侵入点之一；**零行为变更**：
        /// 不摘账本、不动增益、不写存档，调用方随后照旧调 <see cref="ClearAll"/>）。
        /// 为什么需要：三条清场链（定义库空 / 重载回落 = DefinitionGone，退世界 = WorldExit）原样只清表，
        /// 退出原因在 states 归零后就永远读不到了（原实现只进 LogDebug，而装包 LogLevels 不含 Debug）。
        /// </summary>
        public static int NoteAllActiveExits(SkillToggleExitReason reason, float now)
        {
            int recorded = 0;
            foreach (KeyValuePair<Key, SkillToggleState> kv in s_states)
            {
                if (kv.Value == null) continue;
                NoteExit(kv.Key.Owner, kv.Value.SkillId, reason, now);
                recorded++;
            }
            return recorded;
        }

        /// <summary>记一次退出原因（探针只读；每条目保留最近一次，容量 = 每玩家 <see cref="MaxStatesPerOwner"/>）。</summary>
        public static void NoteExit(int ownerId, string skillId, SkillToggleExitReason reason, float now)
        {
            if (string.IsNullOrEmpty(skillId)) return;
            int owned = 0;
            Key oldestKey = default(Key);
            float oldestAt = float.MaxValue;
            bool hasOldest = false;
            foreach (KeyValuePair<Key, SkillToggleExitRecord> kv in s_lastExit)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (kv.Key.Skill == skillId) continue;      // 本条自己不算占位（重写同一条不淘汰别人）
                owned++;
                if (!hasOldest || kv.Value.At < oldestAt) { oldestAt = kv.Value.At; oldestKey = kv.Key; hasOldest = true; }
            }
            if (owned >= MaxStatesPerOwner && hasOldest) s_lastExit.Remove(oldestKey);
            // 全局上限：玩家 instance id 随会话变化，旧会话的记录永远不会再被读 ⇒ 超帽按 At 淘汰最旧，
            // 保证整表有界（一条约 24B，封顶约 6KB）。
            if (s_lastExit.Count >= MaxEntries && !s_lastExit.ContainsKey(new Key(ownerId, skillId)))
            {
                Key globalOldest = default(Key);
                float globalOldestAt = float.MaxValue;
                bool hasGlobalOldest = false;
                foreach (KeyValuePair<Key, SkillToggleExitRecord> kv in s_lastExit)
                {
                    if (!hasGlobalOldest || kv.Value.At < globalOldestAt)
                    {
                        globalOldestAt = kv.Value.At;
                        globalOldest = kv.Key;
                        hasGlobalOldest = true;
                    }
                }
                if (hasGlobalOldest) s_lastExit.Remove(globalOldest);
            }
            s_lastExit[new Key(ownerId, skillId)] = new SkillToggleExitRecord
            {
                SkillId = skillId,
                Reason = reason,
                At = SkillToggleRules.Finite(now) ? now : 0f,
            };
        }

        /// <summary>抓该玩家的退出记录（按 At 降序 = 最近一次在前；buffer 先清空）。返回条数。</summary>
        public static int CopyLastExits(int ownerId, List<SkillToggleExitRecord> buffer)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            foreach (KeyValuePair<Key, SkillToggleExitRecord> kv in s_lastExit)
            {
                if (kv.Key.Owner != ownerId) continue;
                buffer.Add(kv.Value);
            }
            buffer.Sort(delegate (SkillToggleExitRecord a, SkillToggleExitRecord b) { return b.At.CompareTo(a.At); });
            return buffer.Count;
        }

        /// <summary>退出记录条数（当前 owner；审计/测试用）。</summary>
        public static int ExitRecordCountForOwner(int ownerId)
        {
            int n = 0;
            foreach (KeyValuePair<Key, SkillToggleExitRecord> kv in s_lastExit)
            {
                if (kv.Key.Owner == ownerId) n++;
            }
            return n;
        }

        /// <summary>整表退出记录清空（测试卫生；产品链由 <see cref="ClearAll()"/> 覆盖）。</summary>
        public static void ClearExitRecords()
        {
            s_lastExit.Clear();
        }
    }
}
