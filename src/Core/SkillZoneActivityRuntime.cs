using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 4c-3 ①：**域活性账本**（纯 Core，零 Unity / ZDO / RPC / 存档）。
    //
    // 为什么需要一张新账本（四审 A-new-1 乙案）：
    //   v4 的开关技不再有 `extras.toggle`（B15：toggle 不重建，zone 层接管）⇒ 开关技的「开着」这件事
    //   只剩两种载体：① `persistent_zone` 生成的持续域（35 行）；② 独占钩子运行时自己托管的持续态（9 行）。
    //   两者都不会进 <see cref="SkillToggleRuntime"/>（那是 v3 真 toggle 的账本，v4 恒空）。
    //   若把域硬塞进 toggle 账本，`SkillSystem.TickToggles` 的 DefinitionGone 判据（Extras.Toggle==null）
    //   会把刚生成的域立刻强行退出 ⇒ 刚开就死（机械冲突）。
    //   故：**独立账本**承载「域/钩子装着这个技能」，再把 <see cref="SkillToggleRuntime"/> 的读侧
    //   升级成**双源门面**（toggle 账本 ∨ 域活性账本）⇒ 9 个被动消费点真零改动自动重接。
    //
    // 契约（六审 B-3 拍死，缺一条「9 被动零改动」就不成立）：
    //   · Order——Enter 时从 ctx/施放链取（StateBit:227 按 snap.Order 去重；缺省 0 会让多域全塌成一条）；
    //   · ActivatedAt——域开始存续的时刻（探针 onSeconds / 到期判定都以它为原点）；
    //   · SoulId——Enter 记 soul.SoulId（缺口①乙案：小 ticker 以它做换魂安全网）；
    //   · Source——来源判别（Zone = 35 条 Spawn 域；Hook = 9 条独占钩子行），两个执法点按它过滤；
    //   · Token——域实体身份（同技多域共存时的 Enter/Exit 配对校验，见 Exit）。
    //
    // 容量（独立于 toggle 账本的 MaxStatesPerOwner=8——18 条 duration=0 无限域必然撞帽）：
    //   ① <see cref="MaxEntriesPerOwner"/> 单玩家在册上限（比 toggle 的 8 宽得多：同技多域 + 多技并发）；
    //   ② <see cref="MaxEntries"/> 全表硬上限（超帽先回收陈旧再拒新）；
    //   ③ <see cref="MaxIdleSeconds"/> 陈旧判定（**仅在超帽回收时使用**；小 ticker 每帧快照刷新 LastSeenAt，
    //      所以活着的无限域永远不会被判陈旧——陈旧只可能来自「已无人观察」的脏条目）。
    //
    // 分工（禁双扣）：
    //   · 35 条 Spawn 域行的 drain 由 <c>DdPersistentZone</c> 自己扣（片 4c-1 B8 已落），本账本**不带** drain 值；
    //   · 9 条钩子行的 drain/duration 由宿主小 ticker 统一承载（B-new-5：W16 六行无轮询执行者，
    //     「钩子自承载」前提假）——只有 Source=Hook 的条目才带 drain 三键，ticker 也只扣这一种。
    // ============================================================================================

    /// <summary>域活性条目的来源（执法点过滤 + 扣租归属的唯一判据）。</summary>
    public enum SkillZoneActivitySource
    {
        /// <summary>哨兵（不应入库）。</summary>
        None = 0,
        /// <summary>`persistent_zone` 域：drain 归域自身，账本只记活性。</summary>
        Zone = 1,
        /// <summary>独占钩子行（脚底平台 / 空中跳 / 制作工坊 / 世界钩子）：drain/duration 归小 ticker。</summary>
        Hook = 2,
    }

    /// <summary>一条域活性条目（账本内部形态；宿主只读快照，禁直接改账本对象）。</summary>
    public sealed class SkillZoneActivityState
    {
        public string SkillId = "";
        /// <summary>进入时的槽 order（StateBit 跨端状态位去重用；取自施放链，禁缺省 0）。</summary>
        public int Order;
        /// <summary>进入时的魂身份（小 ticker 换魂安全网；缺口①乙案）。</summary>
        public string SoulId = "";
        /// <summary>来源（Zone/Hook；执法点只清真 toggle ⇒ 必须能分辨）。</summary>
        public SkillZoneActivitySource Source = SkillZoneActivitySource.None;
        /// <summary>载体实体身份（域 = GameObject instance id；钩子 = 0）。同技多域的 Exit 配对校验用。</summary>
        public int Token;
        /// <summary>进入时刻（Time.time 口径；到期判定与小 ticker 拍子原点）。</summary>
        public float ActivatedAt;
        /// <summary>最长存续秒数（0 = 不限；只有钩子条目从 zone 层 duration 取，域条目恒 0 = 由域自己管）。</summary>
        public float MaxDuration;
        /// <summary>钩子条目的三条 pct 扣量通道（%/秒，0 = 不扣；域条目恒 0 = 域侧自扣，防双扣）。</summary>
        public float DrainSpiritPct;
        public float DrainHpPct;
        public float DrainStaminaPct;
        /// <summary>下一个扣租拍子的到点时刻（只有钩子条目用）。</summary>
        public float NextDrainAt;
        /// <summary>已结算的 drain 拍数（审计/探针；钩子条目由 ticker 回写）。</summary>
        public int DrainTicks;
        /// <summary>累计已扣的扣租秒数（探针 dd_togglestate 的 drainChargedSeconds 数据源）。</summary>
        public float DrainChargedSeconds;
        /// <summary>最近一次被观察到的时刻（陈旧回收用）。</summary>
        public float LastSeenAt;
    }

    /// <summary>小 ticker / 探针用的只读快照（拷贝值；中途 Exit 不会让宿主读到半更新条目）。</summary>
    public struct SkillZoneActivitySnapshot
    {
        public string SkillId;
        public int Order;
        public string SoulId;
        public SkillZoneActivitySource Source;
        public float ActivatedAt;
        public float MaxDuration;
        public float DrainSpiritPct;
        public float DrainHpPct;
        public float DrainStaminaPct;
        public float NextDrainAt;
        public int DrainTicks;
        public float DrainChargedSeconds;
    }

    /// <summary>域活性账本：(玩家 instance id, skillId) → <see cref="SkillZoneActivityState"/>。全部方法幂等。</summary>
    public static class SkillZoneActivityRuntime
    {
        /// <summary>
        /// 单玩家在册条目上限。**刻意远离** <see cref="SkillToggleRuntime.MaxStatesPerOwner"/>=8：
        /// 18 条 duration=0 无限域并存是数据事实，8 帽会当场拒入（拒入 = 该域不算「开着」= 状态位/HUD 全瞎）。
        /// </summary>
        public const int MaxEntriesPerOwner = 32;

        /// <summary>全表硬上限（一条约 120B ⇒ 满表约 60KB，可忽略）。</summary>
        public const int MaxEntries = 512;

        /// <summary>陈旧判定（秒）：距上次被观察超过此值的条目才可在超帽时回收（活条目由小 ticker 每帧刷新）。</summary>
        public const float MaxIdleSeconds = 1800f;

        private static readonly Dictionary<Key, SkillZoneActivityState> s_entries =
            new Dictionary<Key, SkillZoneActivityState>();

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

        /// <summary>在册条目总数（审计/测试；含尚未回收的陈旧条目）。</summary>
        public static int Count { get { return s_entries.Count; } }

        /// <summary>该玩家在册条目数（容量闸判据；测试用）。</summary>
        public static int CountForOwner(int ownerId)
        {
            int n = 0;
            foreach (var kv in s_entries)
            {
                if (kv.Key.Owner == ownerId) n++;
            }
            return n;
        }

        /// <summary>该玩家在册的 **钩子** 条目数（小 ticker 早退判据；域条目不计）。</summary>
        public static int CountHooksForOwner(int ownerId)
        {
            int n = 0;
            foreach (var kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (kv.Value.Source != SkillZoneActivitySource.Hook) continue;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 进入（或重入）域活性条目。拒绝情形（都返回 false，且不写任何旧态）：
        /// skillId 空 / 时钟脏 / 单玩家超帽（先回收陈旧）/ 全表超帽（先回收陈旧）。
        /// <para><paramref name="token"/>：载体实体身份。域传 GameObject instance id（同技多域用 Exit 配对），
        /// 钩子传 0（同技只一条，重入即刷新）。</para>
        /// </summary>
        public static bool Enter(
            int ownerId,
            string skillId,
            int order,
            string soulId,
            float now,
            SkillZoneActivitySource source,
            int token = 0,
            float maxDuration = 0f,
            float drainSpiritPct = 0f,
            float drainHpPct = 0f,
            float drainStaminaPct = 0f)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            if (source == SkillZoneActivitySource.None) return false;
            if (!SkillToggleRules.Finite(now)) return false;

            var key = new Key(ownerId, skillId);
            bool exists = s_entries.ContainsKey(key);
            if (!exists)
            {
                PruneOwner(ownerId, now);
                if (CountForOwner(ownerId) >= MaxEntriesPerOwner) return false;
                if (s_entries.Count >= MaxEntries)
                {
                    PruneIdle(now);
                    if (s_entries.Count >= MaxEntries) return false;
                }
            }

            s_entries[key] = new SkillZoneActivityState
            {
                SkillId = skillId,
                Order = order,
                SoulId = soulId ?? "",
                Source = source,
                Token = token,
                ActivatedAt = now,
                MaxDuration = maxDuration > 0f && SkillToggleRules.Finite(maxDuration) ? maxDuration : 0f,
                DrainSpiritPct = SkillZoneDrainRules.SanitizePct(drainSpiritPct),
                DrainHpPct = SkillZoneDrainRules.SanitizePct(drainHpPct),
                DrainStaminaPct = SkillZoneDrainRules.SanitizePct(drainStaminaPct),
                NextDrainAt = now + SkillToggleRules.DrainTickSeconds,
                DrainTicks = 0,
                DrainChargedSeconds = 0f,
                LastSeenAt = now,
            };
            return true;
        }

        /// <summary>按 (owner, skillId) 取条目（宿主读侧；返回账本实例，**只读约定**）。</summary>
        public static bool TryGet(int ownerId, string skillId, out SkillZoneActivityState state)
        {
            state = null;
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_entries.TryGetValue(new Key(ownerId, skillId), out state) && state != null;
        }

        /// <summary>是否处于「域/钩子装着本技」态（<see cref="SkillToggleRuntime.IsActive"/> 双源门面的第二源）。</summary>
        public static bool IsActive(int ownerId, string skillId)
        {
            return !string.IsNullOrEmpty(skillId) && s_entries.ContainsKey(new Key(ownerId, skillId));
        }

        /// <summary>
        /// 退出（幂等；返回是否确有条目被移除）。
        /// <para><paramref name="token"/> = 0 ⇒ 不校验身份（强制清：换魂/退世界/ticker 已确认的条目）；
        /// 非 0 ⇒ 只有条目记的 Token 与之一致才移除（同技多域：先被 RecallOwnedBy 拆掉的那个域
        /// 不得把后来者顶进来的条目清掉）。</para>
        /// </summary>
        public static bool Exit(int ownerId, string skillId, int token = 0)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            var key = new Key(ownerId, skillId);
            SkillZoneActivityState st;
            if (!s_entries.TryGetValue(key, out st) || st == null) return false;
            if (token != 0 && st.Token != token) return false;
            return s_entries.Remove(key);
        }

        /// <summary>退出该玩家全部域活性条目（换魂/离场用；返回移除条数）。</summary>
        public static int ExitOwner(int ownerId)
        {
            List<Key> keys = null;
            foreach (var kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (keys == null) keys = new List<Key>(4);
                keys.Add(kv.Key);
            }
            if (keys == null) return 0;
            for (int i = 0; i < keys.Count; i++) s_entries.Remove(keys[i]);
            return keys.Count;
        }

        /// <summary>抓该玩家全部条目快照（小 ticker 用；buffer 先清空再填，顺带刷新 LastSeenAt）。</summary>
        public static int SnapshotActive(int ownerId, List<SkillZoneActivitySnapshot> buffer, float now)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            AppendTo(buffer, ownerId, now);
            return buffer.Count;
        }

        /// <summary>
        /// 把该玩家的域条目**追加**到 <see cref="SkillToggleSnapshot"/> 缓冲（双源门面
        /// <see cref="SkillToggleRuntime.SnapshotActive"/> 用；不清空缓冲）。
        /// </summary>
        public static int AppendToToggleSnapshots(int ownerId, List<SkillToggleSnapshot> buffer, float now)
        {
            if (buffer == null) return 0;
            int before = buffer.Count;
            bool finite = SkillToggleRules.Finite(now);
            foreach (var kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                SkillZoneActivityState st = kv.Value;
                if (st == null) continue;
                if (finite) st.LastSeenAt = now;
                buffer.Add(new SkillToggleSnapshot
                {
                    SkillId = st.SkillId,
                    // B-3：Order 必带（缺省 0 会让 StateBit:227 把多域去重成一条 order=0 状态位）
                    Order = st.Order,
                    SoulId = st.SoulId,
                    ActivatedAt = st.ActivatedAt,
                    NextDrainAt = st.NextDrainAt,
                    // C 级七审③：域条目的 drain 在域侧，探针读 0 是对的（不是「没扣租」）
                    DrainTicks = st.DrainTicks,
                    DrainChargedSeconds = st.DrainChargedSeconds,
                });
            }
            return buffer.Count - before;
        }

        private static void AppendTo(List<SkillZoneActivitySnapshot> buffer, int ownerId, float now)
        {
            bool finite = SkillToggleRules.Finite(now);
            foreach (var kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                SkillZoneActivityState st = kv.Value;
                if (st == null) continue;
                if (finite) st.LastSeenAt = now;
                buffer.Add(new SkillZoneActivitySnapshot
                {
                    SkillId = st.SkillId,
                    Order = st.Order,
                    SoulId = st.SoulId,
                    Source = st.Source,
                    ActivatedAt = st.ActivatedAt,
                    MaxDuration = st.MaxDuration,
                    DrainSpiritPct = st.DrainSpiritPct,
                    DrainHpPct = st.DrainHpPct,
                    DrainStaminaPct = st.DrainStaminaPct,
                    NextDrainAt = st.NextDrainAt,
                    DrainTicks = st.DrainTicks,
                    DrainChargedSeconds = st.DrainChargedSeconds,
                });
            }
        }

        /// <summary>该条目是否已到最长存续（<c>MaxDuration</c> = 0 ⇒ 永不到期）。</summary>
        public static bool IsExpired(SkillZoneActivitySnapshot snap, float now)
        {
            if (!SkillToggleRules.Finite(now)) return false;
            if (snap.MaxDuration <= 0f) return false;
            return now - snap.ActivatedAt >= snap.MaxDuration;
        }

        /// <summary>该条目的钩子扣租通道是否有任何一维声明（无 ⇒ 小 ticker 跳过这一拍）。</summary>
        public static bool HasHookDrain(SkillZoneActivitySnapshot snap)
        {
            return SkillZoneDrainRules.HasAnyPct(snap.DrainSpiritPct, snap.DrainHpPct, snap.DrainStaminaPct);
        }

        /// <summary>
        /// 收一拍钩子扣租：到点（now ≥ NextDrainAt）⇒ 返回 true 并推进下一拍到 <c>now + 1s</c>（卡帧不批量补扣，
        /// 与 <see cref="SkillToggleRuntime.TryCollectDrain"/> 同一口径）。是否够扣由宿主先判——本方法不动任何资源。
        /// </summary>
        public static bool TryCollectHookDrain(int ownerId, string skillId, float now, out float drainSeconds)
        {
            drainSeconds = 0f;
            SkillZoneActivityState st;
            if (!TryGet(ownerId, skillId, out st)) return false;
            if (st.Source != SkillZoneActivitySource.Hook) return false;
            if (!SkillToggleRules.Finite(now) || now < st.NextDrainAt) return false;
            drainSeconds = SkillToggleRules.DrainTickSeconds;
            st.NextDrainAt = now + SkillToggleRules.DrainTickSeconds;
            st.DrainTicks++;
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
            foreach (var kv in s_entries)
            {
                if (ownerScoped && kv.Key.Owner != ownerId) continue;
                if (now - kv.Value.LastSeenAt <= MaxIdleSeconds) continue;
                if (stale == null) stale = new List<Key>(4);
                stale.Add(kv.Key);
            }
            if (stale == null) return 0;
            for (int i = 0; i < stale.Count; i++) s_entries.Remove(stale[i]);
            return stale.Count;
        }

        /// <summary>
        /// 逐条记录「本次清场会关掉哪些域活性条目」（探针 dd_togglestate lastExit 的域侧数据源；
        /// **零行为变更**：不摘条目、不碰增益，调用方随后照旧调 <see cref="ClearAll"/>）。
        /// 与 <see cref="SkillToggleRuntime.NoteAllActiveExits"/> 同形，退出记录落在同一张表里。
        /// </summary>
        public static int NoteAllActiveExits(SkillToggleExitReason reason, float now)
        {
            int recorded = 0;
            foreach (KeyValuePair<Key, SkillZoneActivityState> kv in s_entries)
            {
                if (kv.Value == null) continue;
                SkillToggleRuntime.NoteExit(kv.Key.Owner, kv.Value.SkillId, reason, now);
                recorded++;
            }
            return recorded;
        }

        /// <summary>
        /// 整表清空（出世界 / 定义库重载；返回条数）。
        /// <para><b>退世界/库重载的 bare-clear 平价口径（C 级七审②）</b>：只清表、**不逐条跑清理链**。
        /// 与 v3 <see cref="SkillToggleRuntime.ClearAll"/> 的调用形态逐字对齐（NoteAllActiveExits + ClearAll）：
        /// 域随场景卸载各自 OnDestroy（那时 Exit 返 false ⇒ 分技清理跳过），退世界全清兑底 / 库重载
        /// Empower.ClearAll + 计划清覆盖大部分 ⇒ 与 v3 平价残留有界（buff 自带 duration）。
        /// 施工者**勿**在这里补逐条清理：那会与 OnDestroy 的清理链双跑。</para>
        /// </summary>
        public static int ClearAll()
        {
            int n = s_entries.Count;
            s_entries.Clear();
            return n;
        }
    }
}
