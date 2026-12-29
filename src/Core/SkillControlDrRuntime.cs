using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // C32 控制递减（control_dr）W2b-2 片：本地账本（纯核心层，零 Unity / ZDO / RPC）。
    //
    // 为什么在 Core 而不是 src/：账本要能被 xUnit 真测（tests 工程只引用 DouluoDalu.Core）；
    // 时间由宿主传入（`now` = Time.time），因此本文件不需要 UnityEngine。
    //
    // 键（设计 §5.2 / 决策 B6）：(目标 ZDOID | 目标实例 id, 控制种类, 技能 id) —— **每技能独立计数**，
    // 与 per-def 配置自洽（不同技能的 ratio/window/immune_at 互不串味）；跨技能全局 DR 是另立项（设计 §5.8）。
    //
    // 值的语义：Count = 该键上一次「真正施加」后的窗口内序号 n；LastAt = 该次施加时刻（秒）。
    // 窗口过期**不在账本里判**（window 是每定义配置，规则层 SkillControlDrRules.Apply 判并写回 n=1）；
    // 账本只提供「读一眼 / 写一笔 / 清空 / 上限兜底」四件事。
    //
    // 零同步：纯本地内存，Owner 端结算（与 Stun 既有 locality 一致，设计 §5.2 末条），换世界清空。
    // ============================================================================================

    /// <summary>
    /// 控制递减账本：(目标, 控制种类, 技能) → (窗口内次数, 上次施加时刻)。
    ///
    /// 生命周期：进程级静态表；<see cref="Clear"/> 挂在退出世界/重生链（SkillSystem.ResetOnExitWorld 转发）。
    /// 容量：<see cref="MaxEntries"/> 硬帽；超帽先按 <see cref="MaxIdleSeconds"/> 清陈旧键，
    /// 仍超帽则整表清空并回 true（宿主记一行警告）—— 防长会话/大规模刷怪把字典撑爆。
    /// </summary>
    public static class SkillControlDrRuntime
    {
        /// <summary>账本硬上限（每条约 48B ⇒ 满表约 200KB，可接受；超帽走兜底清空）。</summary>
        public const int MaxEntries = 4096;

        /// <summary>陈旧键判定（秒）：距上次施加超过此值的条目视为可回收（远大于任何合理 window）。</summary>
        public const float MaxIdleSeconds = 600f;

        /// <summary>
        /// 账本键：目标双标识（ZDOID 优先，缺失时用实例 id）+ 控制种类 + 技能 id。
        /// 不做跨端同步，故 ZDOID 的「跨端稳定」只用于「同一目标在本端持续命中」的判定。
        /// </summary>
        public readonly struct Key : IEquatable<Key>
        {
            /// <summary>ZDOID.UserID（无 ZDO 时为 0）。</summary>
            public readonly long ZdoUser;
            /// <summary>ZDOID.ID（无 ZDO 时为 0）。</summary>
            public readonly uint ZdoId;
            /// <summary>目标实例 id（ZDOID 缺失时的兜底标识；ZDO 存在时仅作区分副本的补充位）。</summary>
            public readonly int InstanceId;
            /// <summary>控制种类（<see cref="SkillDebuffKind"/> 的整数值；只对控制闭集有意义）。</summary>
            public readonly int Kind;
            /// <summary>技能 id（已归一：Trim + 小写不变文化；空串 = 无法识别技能时退化为「该种类共用」）。</summary>
            public readonly string Skill;

            public Key(long zdoUser, uint zdoId, int instanceId, SkillDebuffKind kind, string skillId)
            {
                ZdoUser = zdoUser;
                ZdoId = zdoId;
                InstanceId = instanceId;
                Kind = (int)kind;
                Skill = NormalizeSkill(skillId);
            }

            /// <summary>技能 id 归一（单源）：null/空白 ⇒ ""；否则 Trim + ToLowerInvariant（大小写不再分裂计数）。</summary>
            public static string NormalizeSkill(string skillId)
            {
                if (string.IsNullOrEmpty(skillId)) return "";
                string trimmed = skillId.Trim();
                return trimmed.Length == 0 ? "" : trimmed.ToLowerInvariant();
            }

            public bool Equals(Key other)
            {
                return ZdoUser == other.ZdoUser
                    && ZdoId == other.ZdoId
                    && InstanceId == other.InstanceId
                    && Kind == other.Kind
                    && string.Equals(Skill, other.Skill, StringComparison.Ordinal);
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
                    h = h * 31 + (int)(ZdoUser ^ (ZdoUser >> 32));
                    h = h * 31 + (int)ZdoId;
                    h = h * 31 + InstanceId;
                    h = h * 31 + Kind;
                    h = h * 31 + (Skill == null ? 0 : Skill.GetHashCode());
                    return h;
                }
            }

            public override string ToString()
            {
                return "(" + ZdoUser + ":" + ZdoId + "#" + InstanceId + ",kind=" + Kind + ",skill=" + Skill + ")";
            }
        }

        private struct State
        {
            public int Count;
            public float LastAt;
        }

        private static readonly Dictionary<Key, State> s_counts = new Dictionary<Key, State>();

        /// <summary>
        /// 账本条目**只读快照**（探针/审计用）：键 + 窗口内计数 + 上次施加时刻。
        /// 与 <see cref="TryPeek"/> 同为读口，但支持枚举整表；不清理、不写回（零行为变更）。
        /// </summary>
        public readonly struct Entry
        {
            /// <summary>账本键（目标双标识 + 控制种类 + 技能 id）。</summary>
            public readonly Key Key;
            /// <summary>该键上一次「真正施加」后的窗口内序号 n。</summary>
            public readonly int Count;
            /// <summary>该次施加时刻（秒；宿主 Time.time 口径）。</summary>
            public readonly float LastAt;

            public Entry(Key key, int count, float lastAt)
            {
                Key = key;
                Count = count;
                LastAt = lastAt;
            }
        }

        /// <summary>
        /// 复制全表条目到 <paramref name="buffer"/>（先清空），按「技能 id → 控制种类 → ZDOID → 实例 id」
        /// 序数序排序（确定性，禁依赖字典遍历顺序）。返回写入条数（0 = 空表）。
        /// **只读**：不回收陈旧键、不改任何计数（陈旧回收仍走 <see cref="PruneExpired"/> 的既有拍子）。
        /// </summary>
        public static int Collect(List<Entry> buffer)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            if (s_counts.Count == 0) return 0;
            foreach (KeyValuePair<Key, State> kv in s_counts)
            {
                buffer.Add(new Entry(kv.Key, kv.Value.Count, kv.Value.LastAt));
            }
            buffer.Sort(CompareEntries);
            return buffer.Count;
        }

        /// <summary>快照排序（纯字典序，跨进程稳定）：同目标多条时输出顺序可逐字比对。</summary>
        private static int CompareEntries(Entry a, Entry b)
        {
            int bySkill = string.CompareOrdinal(a.Key.Skill, b.Key.Skill);
            if (bySkill != 0) return bySkill;
            int byKind = a.Key.Kind.CompareTo(b.Key.Kind);
            if (byKind != 0) return byKind;
            int byUser = a.Key.ZdoUser.CompareTo(b.Key.ZdoUser);
            if (byUser != 0) return byUser;
            int byZdo = a.Key.ZdoId.CompareTo(b.Key.ZdoId);
            if (byZdo != 0) return byZdo;
            return a.Key.InstanceId.CompareTo(b.Key.InstanceId);
        }

        /// <summary>当前账本条目数（自检/上限测试用）。</summary>
        public static int Count { get { return s_counts.Count; } }

        /// <summary>
        /// 出世界/重生清空（宿主 <c>SkillSystem.ResetOnExitWorld</c> 链转发）。返回清掉的条目数（日志用）。
        /// </summary>
        public static int Clear()
        {
            int n = s_counts.Count;
            s_counts.Clear();
            return n;
        }

        /// <summary>读该键上一次的计数与时刻；无记录返回 false（count=0 / lastAt=0）。</summary>
        public static bool TryPeek(Key key, out int count, out float lastAt)
        {
            State s;
            if (s_counts.TryGetValue(key, out s))
            {
                count = s.Count;
                lastAt = s.LastAt;
                return true;
            }
            count = 0;
            lastAt = 0f;
            return false;
        }

        /// <summary>
        /// 写回一次施加后的计数与时刻。返回 true = 触发容量上限兜底（整表清空后写入，宿主可记一行警告）。
        /// </summary>
        public static bool Record(Key key, int count, float now)
        {
            bool capacityReset = false;
            if (!s_counts.ContainsKey(key) && s_counts.Count >= MaxEntries)
            {
                PruneExpired(now, MaxIdleSeconds);
                if (s_counts.Count >= MaxEntries)
                {
                    s_counts.Clear();
                    capacityReset = true;
                }
            }
            s_counts[key] = new State { Count = count < 0 ? 0 : count, LastAt = now };
            return capacityReset;
        }

        /// <summary>回收「距上次施加超过 <paramref name="maxIdleSeconds"/>」的陈旧键；返回清掉的条目数。</summary>
        public static int PruneExpired(float now, float maxIdleSeconds)
        {
            if (s_counts.Count == 0) return 0;
            var dead = new List<Key>();
            foreach (KeyValuePair<Key, State> kv in s_counts)
            {
                // 非有限 lastAt（脏时间）一并回收；正常路径不会出现
                if (float.IsNaN(kv.Value.LastAt) || float.IsInfinity(kv.Value.LastAt)
                    || now - kv.Value.LastAt > maxIdleSeconds)
                {
                    dead.Add(kv.Key);
                }
            }
            for (int i = 0; i < dead.Count; i++) s_counts.Remove(dead[i]);
            return dead.Count;
        }
    }
}
