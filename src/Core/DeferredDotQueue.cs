using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-11 refine#10（找茬 28858 ③）：`first_tick_delay` 延迟起跳队列的纯核心部分（零 Unity，可单测）。
    //
    // 背景：首跳延迟用「延后施加 DoT」实现（DdDeferredDot），每次施法都要排一个待起跳项。
    // 之前的实现每次 new GameObject 且只在起跳时 Destroy —— 退世界/目标失效/连点重复施法都会堆残留。
    // 本文件提供两件事：
    //   1) <see cref="DeferredDotQueue{T}"/>：待起跳队列（同键上限淘汰最老，退世界一键清空）；
    //   2) <see cref="DeferredDotRules"/>：上限与「提前回收」判定（单一真源，运行时只照读）。
    // ============================================================================================

    /// <summary>
    /// 待起跳队列（FIFO 登记 + **同键**上限淘汰 + 整体清场）。键 = 「目标实例 id|来源键」，
    /// 淘汰口径照 09 召唤同来源范式：**只动同键最老**，绝不残杀其它目标/其它来源的待起跳项。
    /// 纯 C#：运行时拿它管 MonoBehaviour 句柄，xUnit 拿它管 string 断言行为。
    /// </summary>
    public sealed class DeferredDotQueue<T> where T : class
    {
        private sealed class Entry
        {
            public string Key;
            public T Item;
        }

        private readonly List<Entry> _entries = new List<Entry>();

        public int Count { get { return _entries.Count; } }

        /// <summary>当前队列里的键（按安排顺序，供自检/诊断）。</summary>
        public List<string> KeysInOrder()
        {
            var keys = new List<string>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++) keys.Add(_entries[i].Key);
            return keys;
        }

        /// <summary>
        /// 入队并按同键上限淘汰最老项。返回**被淘汰**的项（调用端负责销毁），顺序 = 最老优先。
        /// <paramref name="cap"/> &lt;= 0 时取 <see cref="DeferredDotRules.EffectiveCap"/>（治理 cfg 可调，缺省 3 = 现状）。
        /// </summary>
        public IReadOnlyList<T> Enqueue(string key, T item, int cap)
        {
            var evicted = new List<T>();
            if (item == null) return evicted;

            string safeKey = key ?? "";
            _entries.Add(new Entry { Key = safeKey, Item = item });

            int effectiveCap = cap > 0 ? cap : DeferredDotRules.EffectiveCap;
            while (CountSameKey(safeKey) > effectiveCap)
            {
                int victim = FindOldestSameKey(safeKey, item);
                if (victim < 0) break;
                evicted.Add(_entries[victim].Item);
                _entries.RemoveAt(victim);
            }
            return evicted;
        }

        /// <summary>移除某项（起跳完成/提前回收时调用）。</summary>
        public bool Remove(T item)
        {
            if (item == null) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Item, item))
                {
                    _entries.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>取走全部项并清空队列（退世界清场用），返回项清单供调用端逐一销毁。</summary>
        public IReadOnlyList<T> Clear()
        {
            var all = new List<T>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++) all.Add(_entries[i].Item);
            _entries.Clear();
            return all;
        }

        private int CountSameKey(string key)
        {
            int n = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Key, key, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        /// <summary>同键里最老的项下标（跳过刚入队的 <paramref name="except"/>；没有则 -1）。</summary>
        private int FindOldestSameKey(string key, T except)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Item, except)) continue;
                if (string.Equals(_entries[i].Key, key, StringComparison.Ordinal)) return i;
            }
            return -1;
        }
    }

    /// <summary>延迟起跳的共享上限与「提前回收」判定（纯函数，单一真源）。</summary>
    public static class DeferredDotRules
    {
        /// <summary>
        /// 同一「目标 + 来源键」最多排多少个待起跳项。**默认 3（现状，零行为变化）**。
        /// M8-14（§7.2 注 2 记债接单）：上限改由治理 cfg 可调（<see cref="Cap"/> 静态字段，
        /// 宿主在 cfg 绑定时写入 <c>SkillGovernanceConfig.Limits().MaxPendingDotsPerTarget</c>），
        /// cfg 缺省 3 ⇒ 不覆盖时与旧行为逐位一致。
        /// </summary>
        public const int DefaultCap = 3;

        /// <summary>
        /// 运行期生效上限（14 单接入治理 cfg；≤ 0 = 回落 <see cref="DefaultCap"/>）。
        /// 静态可写字段：xUnit 设值后还原；宿主只在 cfg 绑定时写一次（cfg 无热重载）。
        /// </summary>
        public static int Cap = DefaultCap;

        /// <summary>运行期实际生效上限（非正值回落默认）。</summary>
        public static int EffectiveCap { get { return Cap > 0 ? Cap : DefaultCap; } }

        /// <summary>
        /// 是否应当**提前回收**（不起跳直接销毁）：
        /// 目标已失效/已死，或施法者引用失效（角色已卸载/退场）时，排着也没意义。
        /// </summary>
        public static bool ShouldRecycleEarly(bool targetAvailable, bool targetAlive, bool attackerAvailable)
        {
            if (!targetAvailable) return true;
            if (!targetAlive) return true;
            if (!attackerAvailable) return true;
            return false;
        }
    }
}
