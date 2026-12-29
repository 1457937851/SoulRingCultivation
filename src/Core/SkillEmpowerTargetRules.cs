using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M4（P0-6）empower 载荷命中半径的**目标集合纯规则**（机制补齐波 · 批 1，规格 R4 §4.3 第 5 步）。
    //
    // 职责边界（刻意很窄）：
    //   · 本类只回答两个问题：①这次命中要不要补选目标（IsSplashActive）；②目标集合怎么拼（UnionPrimaryFirst）。
    //   · 球查本身（水平距离 / 敌友分类 / 驯服排除）归宿主 SkillTargetProvider.QuerySphereCharacters；
    //     本类零 Unity、零场景访问 ⇒ xUnit 能用普通引用对象跑真值表（宿主行为后果归端内回归，规格 §4.6）。
    //
    // 为什么并集要「原目标优先 + 去重」：
    //   ① 原目标是这一次命中已经发生的事实（原版已判定命中）⇒ 任何半径配置都不该把它吞掉：球查为空、
    //      原目标刚死、半径写小了，都只能加人不能减人（审察 M9 的裁决）；
    //   ② 原目标同时也在球内时（近战命中的绝大多数情况）不得重复执行载荷（一箭两份伤害 = 作者看不懂的翻倍）。
    //   ⇒ 先放原目标，再追加球查里没出现过的；顺序稳定（原目标在前，其余按球查快照顺序）保证多目标结算可重现。
    //
    // 次数口径（**不变**）：扣次唯一入口是 SkillEmpowerRuntime.CollectCarryHits，每次命中事件扣 1 ——
    //   目标集合只决定「这一份载荷打给谁」，绝不按目标数多扣（规格 §4.2 T2）。
    // ============================================================================================

    /// <summary>empower 命中钩子的目标集合纯规则（M4/P0-6；零 Unity、零 catch）。</summary>
    public static class SkillEmpowerTargetRules
    {
        /// <summary>
        /// 这一次命中要不要按半径补选目标：消毒后的半径 &gt; 0 才走球查。
        /// 0/负/NaN/±Inf ⇒ false（= 未声明 = 逐位旧行为：载荷只打进被命中的那个目标）。
        /// 与 <see cref="SkillEmpowerRules.Resolve"/> 的消毒同向（那里把值域收进 [0, HitRadiusMax]）；
        /// 这里再判一次是给「直构 state 的测试 / 未来调用方」兜底 —— 判据只有这一份，宿主不另写 `radius &gt; 0`。
        /// </summary>
        public static bool IsSplashActive(float hitRadius)
        {
            if (float.IsNaN(hitRadius) || float.IsInfinity(hitRadius)) return false;
            return hitRadius > 0f;
        }

        /// <summary>
        /// 目标集合 = <paramref name="primary"/> ∪ <paramref name="extra"/>（**原目标优先、引用去重**）。
        /// <paramref name="buffer"/> 先清空再填，返回最终条数；null 入参按空集合处理（不抛）。
        ///
        /// 引用去重（<see cref="object.ReferenceEquals(object, object)"/>）而不是 <c>Equals</c>：目标身份就是
        /// Character 实例本身，即便某类型重写了 Equals，也不该让两个不同实例在目标集合里互相吞掉。
        /// </summary>
        public static int UnionPrimaryFirst<T>(IReadOnlyList<T> primary, IReadOnlyList<T> extra, List<T> buffer)
            where T : class
        {
            if (buffer == null) return 0;
            buffer.Clear();
            AppendUnique(primary, buffer);
            AppendUnique(extra, buffer);
            return buffer.Count;
        }

        /// <summary>把 <paramref name="source"/> 里尚未在 <paramref name="buffer"/> 中的引用按序追加（单源去重口径）。</summary>
        private static void AppendUnique<T>(IReadOnlyList<T> source, List<T> buffer) where T : class
        {
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
            {
                T item = source[i];
                if (item == null) continue;
                bool seen = false;
                for (int j = 0; j < buffer.Count; j++)
                {
                    if (ReferenceEquals(buffer[j], item)) { seen = true; break; }
                }
                if (!seen) buffer.Add(item);
            }
        }
    }
}
