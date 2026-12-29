using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 脱战判定的限频缓存（纯 Core，零 Unity 依赖；尘 2026-12-27 追加单）。
    //
    // 为什么需要：回魂点（DouluoDalu.cs Update）每帧都要问一次战况，而脱战判定单源
    // PassiveRuntime.IsOutOfCombat 里面要全量遍历 BaseAI.GetAllInstances()（≈60 次/秒）。
    // 被动脱战 ticker 本来就以 0.15s 粒度算同一个判定，回魂点没必要每帧重扫。
    //
    // 本类只做「限频」不做「判定」：判定本身永远是同一个 IsOutOfCombat（单源，禁另写第二份）。
    // 语义：
    //   · 缓存键 = (玩家实例 ID, 魂 id, LastCombatAt 参战时间戳)；
    //     参战时间一变（进战是即时事件）立即失效重算；玩家/魂切换不串缓存；
    //   · TTL = DefaultTtlSeconds（0.2s，与被动脱战 ticker 0.15s 同粒度且略宽：
    //     ticker 每拍写入的结果刚够被回魂点复用，一个 tick 间隔里不会重算两遍）；
    //   · 时间回退（now < 计算时刻，如读档/切世界）立即失效重算；
    //   · 脏入参（NaN/Inf 的 now 或 lastCombatAt、非正/非有限的 TTL）一律不缓存、不命中，
    //     调用方安全回退到直接判定。
    // 非线程安全（只由 Unity 主线程读写）。
    // ============================================================================================

    /// <summary>脱战判定缓存槽：<see cref="TryGet"/> 命中即复用 <see cref="Store"/> 写入的结果。</summary>
    public sealed class OutOfCombatCache
    {
        /// <summary>复查间隔（秒）。下限对齐被动脱战 ticker 0.15s，上限 0.25s（进战延迟不超过 0.25s）。</summary>
        public const float DefaultTtlSeconds = 0.2f;

        /// <summary>复查间隔（秒）。允许测试/调用方改小改大；脏值（非有限 / ≤0）⇒ 不命中不缓存。</summary>
        public float TtlSeconds = DefaultTtlSeconds;

        private bool _hasValue;
        private bool _value;
        private float _computedAt;
        private float _lastCombatAtKey;
        private int _playerIdKey;
        private string _soulIdKey = "";

        /// <summary>当前是否持有一个缓存值（不代表一定命中——还要过键与 TTL 校验）。</summary>
        public bool HasCachedValue { get { return _hasValue; } }

        /// <summary>
        /// 命中返回 true 并带出缓存值；密钥不符 / 过期 / 时间回退 / 脏入参 / 空槽一律返回 false（调用方应重算）。
        /// </summary>
        public bool TryGet(float now, int playerId, string soulId, float lastCombatAt, out bool isOutOfCombat)
        {
            isOutOfCombat = false;
            if (!_hasValue) return false;
            if (!IsFinite(now) || !IsFinite(lastCombatAt)) return false;
            float ttl = TtlSeconds;
            if (!IsFinite(ttl) || ttl <= 0f) return false;
            if (playerId != _playerIdKey) return false;
            if (lastCombatAt != _lastCombatAtKey) return false;
            if (!string.Equals(NormalizeSoulId(soulId), _soulIdKey, StringComparison.Ordinal)) return false;
            if (now < _computedAt) return false;
            if ((now - _computedAt) >= ttl) return false;
            isOutOfCombat = _value;
            return true;
        }

        /// <summary>写入一条结果（时间戳 = 本次判定所用的时刻）。脏入参 ⇒ 清空缓存（宁可不缓存也不留脏值）。</summary>
        public void Store(float now, int playerId, string soulId, float lastCombatAt, bool isOutOfCombat)
        {
            float ttl = TtlSeconds;
            if (!IsFinite(now) || !IsFinite(lastCombatAt) || !IsFinite(ttl) || ttl <= 0f)
            {
                Invalidate();
                return;
            }
            _hasValue = true;
            _value = isOutOfCombat;
            _computedAt = now;
            _lastCombatAtKey = lastCombatAt;
            _playerIdKey = playerId;
            _soulIdKey = NormalizeSoulId(soulId);
        }

        /// <summary>清空缓存（死亡重生 / 退世界等生命周期点调用；幂等）。</summary>
        public void Invalidate()
        {
            _hasValue = false;
            _value = false;
            _computedAt = 0f;
            _lastCombatAtKey = 0f;
            _playerIdKey = 0;
            _soulIdKey = "";
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static string NormalizeSoulId(string soulId)
        {
            return soulId ?? "";
        }
    }
}
