using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // S5b（2026-12-17）：挥砍触发窗口账本（trigger_point=on_swing_end 的本地内存账本）。
    //
    // 为什么独立一张表（与 S5a 的 SkillEmpowerRuntime 物理隔离）：
    //   empower 命中钩子的消费链是 `SnapshotActive(ownerId)` 按 owner 取**全部**活跃条目 →
    //   `CollectCarryHits`。若挥砍窗口写进同一张表，玩家命中时会被命中钩子当作「命中赋能」
    //   再携带一次 ⇒ 同一技能 Stop 发一道、命中再发一道（双发）且扣次口径互相污染。
    //   要避免就得给状态加判别字段并改 S5a 的命中链（本单硬约束「S5a 命中链一字不动」）。
    //   所以本文件照抄容器形状、复用**同一份** `SkillEmpowerState` 与 `SkillEmpowerRules`
    //   （OnTrigger 三态迁移 / IsActive / ShouldPrune / Consume / WeaponQualifies / BadgeText），
    //   但容器独立、与 empower 账本互相不可见。
    //
    // 类名取舍：老类名 `SkillSwingLaunchRuntime` 保留给 LegacyRetireR5aLintHygieneTests 的
    //   「swing_launch 已退役」口径；本类是新触发时机变体，用新名 `SkillSwingTriggerRuntime`。
    //
    // 容量/清场口径与 empower 账本逐条同源（常量直接引用 SkillEmpowerRuntime；出世界与定义重载
    //   全表清空；换角/重连由宿主既有链路按需 ClearOwner）。
    // ============================================================================================

    /// <summary>挥砍触发窗口账本：(玩家 instance id, skillId) → <see cref="SkillEmpowerState"/>。</summary>
    public static class SkillSwingTriggerRuntime
    {
        public const int MaxStatesPerOwner = SkillEmpowerRuntime.MaxStatesPerOwner;
        public const int MaxStatesTotal = SkillEmpowerRuntime.MaxEntries;
        public const float StaleSeconds = SkillEmpowerRuntime.MaxIdleSeconds;

        private static readonly Dictionary<Key, SkillEmpowerState> s_states =
            new Dictionary<Key, SkillEmpowerState>();

        private static readonly List<SkillEmpowerState> s_stopScratch =
            new List<SkillEmpowerState>(MaxStatesPerOwner);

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

        /// <summary>在册条目总数（含已过期但尚未懒回收的条目）。</summary>
        public static int Count
        {
            get { return s_states.Count; }
        }

        /// <summary>
        /// 武装/刷新一个挥砍触发窗口（runner 的 `case SkillDelivery.Empower` 挥砍分支唯一入口；
        /// **不执行任何载荷**）。返回 true = 账本确实写入了一个活跃窗口。
        /// 拒绝链：空 id ⇒ false（不动账本）；非 on_swing_end / 配置脏 / 双不限 / 计划无 launch 载荷 ⇒ 清旧态 + false；
        /// 时钟脏或容量超帽 ⇒ 保留既有窗口、不写账本。
        /// </summary>
        public static bool Arm(
            int ownerId,
            string skillId,
            int order,
            SkillDefEmpowerV3 config,
            SkillPrimitivePlan attackPayloadPlan,
            WeaponFilterSpec weaponFilter,
            float now)
        {
            if (string.IsNullOrEmpty(skillId)) return false;

            Key key = new Key(ownerId, skillId);
            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(config);
            if (!SkillSwingTriggerRules.IsSwingTrigger(config)
                || !SkillSwingTriggerRules.IsOpenable(spec)
                || !SkillSwingTriggerRules.HasLaunchPayload(config)
                || !SkillSwingTriggerRules.HasLaunchPayload(attackPayloadPlan))
            {
                s_states.Remove(key);
                return false;
            }
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;

            Prune(ownerId, now);

            SkillEmpowerState previous;
            bool hasPrevious = s_states.TryGetValue(key, out previous);

            if (!hasPrevious)
            {
                if (CountOwned(ownerId) >= MaxStatesPerOwner) return false;
                if (s_states.Count >= MaxStatesTotal)
                {
                    PruneIdle(now);
                    if (s_states.Count >= MaxStatesTotal) return false;
                }
            }

            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                previous, hasPrevious, spec, now, skillId, order, weaponFilter, attackPayloadPlan);
            if (!next.IsDefined) return false;

            s_states[key] = next;
            return true;
        }

        /// <summary>读一眼当前窗口态（不扣次）；过期条目顺手回收。</summary>
        public static bool TryPeek(int ownerId, string skillId, float now, out SkillEmpowerState state)
        {
            state = SkillEmpowerState.None;
            if (string.IsNullOrEmpty(skillId)) return false;

            Key key = new Key(ownerId, skillId);
            SkillEmpowerState stored;
            if (!s_states.TryGetValue(key, out stored)) return false;
            if (SkillEmpowerRules.ShouldPrune(stored, now))
            {
                s_states.Remove(key);
                return false;
            }
            state = stored;
            return true;
        }

        /// <summary>该玩家的全部活跃窗口快照（Stop 钩子遍历用；先清空 buffer 再填）。</summary>
        public static int SnapshotActive(int ownerId, float now, List<SkillEmpowerState> buffer)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            if (s_states.Count == 0) return 0;

            List<Key> expired = null;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                if (pair.Key.Owner != ownerId) continue;
                if (SkillEmpowerRules.ShouldPrune(pair.Value, now))
                {
                    if (expired == null) expired = new List<Key>();
                    expired.Add(pair.Key);
                    continue;
                }
                buffer.Add(pair.Value);
            }

            if (expired != null)
            {
                for (int i = 0; i < expired.Count; i++) s_states.Remove(expired[i]);
            }
            return buffer.Count;
        }

        /// <summary>
        /// 「本次 Stop 可以放一道」的扣次入口（唯一扣次点）：活跃 ⇒ 计数窗 Remaining 扣 1（扣到 0 当次仍放），
        /// 所有窗口累加 Triggered（达 EmpowerBudgetCountCap=10 即耗尽）。算术全在 <see cref="SkillEmpowerRules.Consume"/>。
        /// </summary>
        public static bool TryConsume(int ownerId, string skillId, float now, out SkillEmpowerState consumed)
        {
            consumed = SkillEmpowerState.None;
            if (string.IsNullOrEmpty(skillId)) return false;

            Key key = new Key(ownerId, skillId);
            SkillEmpowerState stored;
            if (!s_states.TryGetValue(key, out stored)) return false;

            SkillEmpowerState next;
            if (!SkillEmpowerRules.Consume(stored, now, out next))
            {
                s_states.Remove(key);
                return false;
            }

            consumed = stored;
            if (SkillEmpowerRules.ShouldPrune(next, now)) s_states.Remove(key);
            else s_states[key] = next;
            return true;
        }

        /// <summary>
        /// Stop 钩子的纯决策层：SnapshotActive → WeaponQualifies → TryConsume（唯一扣次点）
        /// ⇒ launches 收到「本次要释放」的窗口态（扣次前快照）。返回可释放条数（0 = 本次 Stop 无窗口）。
        /// </summary>
        public static int CollectStopLaunches(
            int ownerId, float now, int weaponSkillType, List<SkillEmpowerState> launches)
        {
            if (launches == null) return 0;
            launches.Clear();

            int active = SnapshotActive(ownerId, now, s_stopScratch);
            if (active <= 0) return 0;
            if (active > 1) s_stopScratch.Sort(CompareByOrder);

            for (int i = 0; i < s_stopScratch.Count; i++)
            {
                SkillEmpowerState st = s_stopScratch[i];
                if (!SkillEmpowerRules.WeaponQualifies(st.WeaponFilter, weaponSkillType, 0)) continue;

                SkillEmpowerState used;
                if (!TryConsume(ownerId, st.SkillId, now, out used)) continue;
                launches.Add(used);
            }

            s_stopScratch.Clear();
            return launches.Count;
        }

        private static int CompareByOrder(SkillEmpowerState a, SkillEmpowerState b)
        {
            int byOrder = a.Order.CompareTo(b.Order);
            if (byOrder != 0) return byOrder;
            return string.CompareOrdinal(a.SkillId, b.SkillId);
        }

        public static int Prune(int ownerId, float now)
        {
            if (s_states.Count == 0) return 0;

            List<Key> expired = null;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                if (pair.Key.Owner != ownerId) continue;
                if (!SkillEmpowerRules.ShouldPrune(pair.Value, now)) continue;
                if (expired == null) expired = new List<Key>();
                expired.Add(pair.Key);
            }

            if (expired == null) return 0;
            for (int i = 0; i < expired.Count; i++) s_states.Remove(expired[i]);
            return expired.Count;
        }

        /// <summary>撤掉单个键的挥砍窗口（toggle 关闭等场景）；幂等。</summary>
        public static bool Remove(int ownerId, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_states.Remove(new Key(ownerId, skillId));
        }

        public static int ClearOwner(int ownerId)
        {
            if (s_states.Count == 0) return 0;

            List<Key> owned = null;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                if (pair.Key.Owner != ownerId) continue;
                if (owned == null) owned = new List<Key>();
                owned.Add(pair.Key);
            }

            if (owned == null) return 0;
            for (int i = 0; i < owned.Count; i++) s_states.Remove(owned[i]);
            return owned.Count;
        }

        /// <summary>整表清空（出世界 / 定义库重载两条链的落点）。</summary>
        public static int ClearAll()
        {
            int removed = s_states.Count;
            s_states.Clear();
            return removed;
        }

        public static int CountOwned(int ownerId)
        {
            int count = 0;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                if (pair.Key.Owner == ownerId) count++;
            }
            return count;
        }

        private static void PruneIdle(float now)
        {
            if (s_states.Count == 0) return;

            List<Key> stale = null;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                bool inactive = SkillEmpowerRules.ShouldPrune(pair.Value, now);
                bool idle = !float.IsNaN(pair.Value.TouchedAt)
                    && !float.IsInfinity(pair.Value.TouchedAt)
                    && (now - pair.Value.TouchedAt) > StaleSeconds;
                if (!inactive && !idle) continue;
                if (stale == null) stale = new List<Key>();
                stale.Add(pair.Key);
            }

            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++) s_states.Remove(stale[i]);
        }
    }
}
