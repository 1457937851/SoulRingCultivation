using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 持续扣魂活跃账本（Core 单源；尘拍板 2026-12-27「持续扣除魂力的时候，魂力不能回复」）。
    //
    // 口径（三条，照做不另裁）：
    //   ① 「持续扣魂」只认两种：开关技 / 领域的每秒 drain（魂力维：drain_spirit_pct / toggle.drain_sec /
    //      钩子区 drain_spirit_pct）＋ 引导技按住扣魂（spirit_drain_per_sec / 引导逐拍扣 / 飞剑按把扣）。
    //      一次性施放消耗 cost_spirit（含引导首扣 holdCost、武器每发、空中跳、造食）**不算**。
    //   ② 只停宿主唯一自动回魂线（DouluoDalu.cs Update 的每秒自动回复）；其它回魂通道照旧。
    //   ③ 完全停：持续扣魂进行中自动回复 = 0（不打折不 ×0.5）；状态结束立刻恢复（尾巴要短）。
    //
    // 为什么用「发生时刻盖章 + 显式 Clear」而不是状态查询：
    //   · 一次真实扣魂发生时由扣魂点调 <see cref="Note"/> 盖章（同源同帧，零重复口径）；
    //     各扣魂源自己的生命周期结束点（域销毁 / 开关退账本 / 钩子退条目 / 引导 Release·Cancel·OnDestroy）
    //     调 <see cref="Clear"/> ⇒ 结束当帧即恢复，尾巴 = 0 帧；
    //   · 过期窗（tickInterval + <see cref="TickGraceSeconds"/>）只是「漏清 / 异常销毁」的安全网：
    //     最长不超过 1 个 drain 拍子周期 + 100ms，条目自行失效，不会永久卡死回魂；
    //   · 覆盖面天然只含「真的扣了魂」的帧（例如飞剑刷满后不再扣 ⇒ 窗过期后自动恢复回魂），
    //     不会把「引导还在但已不扣魂」「开关在但只扣血/体力」误判成持续扣魂。
    //
    // 容量：全表硬上限 <see cref="MaxEntries"/>（防脏 key 撑爆；超帽先清过期条目）。
    // 纯 Core：零 Unity / ZDO / RPC / 存档，时间由宿主传 Time.time（与 SkillToggleRuntime 同口径）。
    // ============================================================================================

    /// <summary>持续扣魂活跃账本：(ownerId, sourceKey) → 过期时刻。全部方法幂等、只读不抛。</summary>
    public static class SpiritDrainRuntime
    {
        /// <summary>
        /// 过期窗宽限（秒）：拍子间隔 + 本宽限构成漏清时的兜底寿命。
        /// 100ms 只为吸收「到期帧里回魂点早于扣魂点跑」的顺序差；正常结束走 <see cref="Clear"/>（尾巴 0 帧）。
        /// </summary>
        public const float TickGraceSeconds = 0.1f;

        /// <summary>缺省拍子间隔（秒）：调用方未传/传脏值时的兜底（= 开关/域/钩子拍子 1 秒）。</summary>
        public const float DefaultTickIntervalSeconds = 1f;

        /// <summary>全表硬上限（一条约 40B ⇒ 满表约 10KB，可忽略）。</summary>
        public const int MaxEntries = 256;

        private readonly struct Key : IEquatable<Key>
        {
            public readonly int Owner;
            public readonly string Source;

            public Key(int ownerId, string sourceKey)
            {
                Owner = ownerId;
                Source = sourceKey ?? "";
            }

            public bool Equals(Key other)
            {
                return Owner == other.Owner && string.Equals(Source, other.Source, StringComparison.Ordinal);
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
                    h = h * 31 + (Source != null ? Source.GetHashCode() : 0);
                    return h;
                }
            }
        }

        private static readonly Dictionary<Key, float> s_expiresAt = new Dictionary<Key, float>();

        /// <summary>在册条目数（含尚未过期的；审计/测试用）。</summary>
        public static int Count { get { return s_expiresAt.Count; } }

        private static bool Finite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>
        /// 记一次「持续扣魂」发生（由各持续扣魂点在真正扣魂的同一处调用）。
        /// <paramref name="ownerId"/> = 扣魂玩家的 Player.GetInstanceID()；
        /// <paramref name="sourceKey"/> = 扣魂源身份（如 "zone:&lt;instanceId&gt;" / "channel:&lt;instanceId&gt;"）；
        /// <paramref name="now"/> = 宿主 Time.time；
        /// <paramref name="tickIntervalSeconds"/> = 该源两拍之间的间隔（≤0/脏值回落 <see cref="DefaultTickIntervalSeconds"/>）。
        /// 过期时刻 = max(旧值, now + interval + <see cref="TickGraceSeconds"/>)。
        /// </summary>
        public static void Note(int ownerId, string sourceKey, float now, float tickIntervalSeconds = 0f)
        {
            if (string.IsNullOrEmpty(sourceKey)) return;
            if (!Finite(now)) return;
            float interval = tickIntervalSeconds > 0f && Finite(tickIntervalSeconds)
                ? tickIntervalSeconds
                : DefaultTickIntervalSeconds;
            float expiresAt = now + interval + TickGraceSeconds;
            var key = new Key(ownerId, sourceKey);
            float old;
            if (s_expiresAt.TryGetValue(key, out old))
            {
                if (expiresAt > old) s_expiresAt[key] = expiresAt;
                return;
            }
            if (s_expiresAt.Count >= MaxEntries)
            {
                PruneExpired(now);
                if (s_expiresAt.Count >= MaxEntries) return;
            }
            s_expiresAt[key] = expiresAt;
        }

        /// <summary>显式结束一条持续扣魂源（状态结束当帧调用 ⇒ 尾巴 0 帧）。幂等。</summary>
        public static bool Clear(int ownerId, string sourceKey)
        {
            if (string.IsNullOrEmpty(sourceKey)) return false;
            return s_expiresAt.Remove(new Key(ownerId, sourceKey));
        }

        /// <summary>清掉该玩家名下全部持续扣魂条目（换魂等整清口径；返回移除条数）。</summary>
        public static int ClearOwner(int ownerId)
        {
            if (s_expiresAt.Count == 0) return 0;
            List<Key> keys = null;
            foreach (var kv in s_expiresAt)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (keys == null) keys = new List<Key>(4);
                keys.Add(kv.Key);
            }
            if (keys == null) return 0;
            for (int i = 0; i < keys.Count; i++) s_expiresAt.Remove(keys[i]);
            return keys.Count;
        }

        /// <summary>清空全表（退世界 / 测试清场用）。</summary>
        public static void ClearAll()
        {
            s_expiresAt.Clear();
        }

        /// <summary>
        /// 该玩家此刻是否仍在「持续扣魂进行中」（= 自动回魂停回判据）。
        /// 有任意未过期条目 ⇒ true。冷路径（无条目）首行早退，每帧调用零压力。
        /// </summary>
        public static bool IsDraining(int ownerId, float now)
        {
            if (s_expiresAt.Count == 0) return false;
            foreach (var kv in s_expiresAt)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (now < kv.Value) return true;
            }
            return false;
        }

        /// <summary>清掉全部过期条目（超帽回收；也供测试/探针观察）。</summary>
        public static int PruneExpired(float now)
        {
            if (s_expiresAt.Count == 0) return 0;
            List<Key> expired = null;
            foreach (var kv in s_expiresAt)
            {
                if (now < kv.Value) continue;
                if (expired == null) expired = new List<Key>(4);
                expired.Add(kv.Key);
            }
            if (expired == null) return 0;
            for (int i = 0; i < expired.Count; i++) s_expiresAt.Remove(expired[i]);
            return expired.Count;
        }
    }
}
