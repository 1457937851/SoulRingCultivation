using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // ① 赋能弹射链（empower.bounce_count / empower.bounce_radius）的**纯规则面**。
    //
    // 语义（规格 = 弹射链机制片）：赋能命中的每一次合格攻击，先把载荷结算给「原命中目标（∪ 命中半径并集）」，
    // 然后**再**取命中点周围**最近 N 名**敌对目标，逐名结算同一份 `attack_payload`：
    //   · **不吃已经吃过的目标**（原目标，以及命中半径并集里已结算过的那些）—— 一箭两份伤害不是设计意图；
    //   · **最近 N 名**：按**水平距离**升序取前 N（与 `SkillTargetProvider.QuerySphereCharacters` 同一距离口径，
    //     即「球查怎么判距，选敌就怎么排序」，绝不引入第二套 3D 距离）；
    //   · **次数仍一次命中扣 1**：扣次的唯一入口是 `SkillEmpowerRuntime.CollectCarryHits`，
    //     发生在本类消费之前；本类只决定「这份载荷还打给谁」，**不认识次数**（与 M4 hit_radius 同一条）；
    //   · `bounce_radius = 0` / `bounce_count = 0` ⇒ 不弹射 ⇒ **逐位旧行为**（载荷只打进已结算的那一份集合）。
    //
    // 职责边界（刻意很窄，与 `SkillEmpowerTargetRules` 同构）：
    //   · 本类**不做**球查、不碰 Character、不读 transform（候选与距离由宿主传入）⇒ 零 Unity，xUnit 用普通引用对象跑真值表；
    //   · 敌友分类 / 驯服排除归宿主复用的既有单源 `SkillTargetProvider.QuerySphereCharacters`
    //     （它只把敌对方放进 `EnemyCharacters`，驯服生物从不进该列表）⇒ 本类不重复判一遍敌友。
    //
    // 为什么是「单跳扇出」而不是「递归再弹」：规格原文是「弹射到周围最近 N 名」，N 数的是**目标数**不是跳数；
    // 递归再弹会让射程随 N 乘方增长（4 跳 × 8m = 32m），且与 `bounce_radius` 的「链跳范围」单一数值语义冲突。
    // 递归展开属未拍板范围，挂在施工报告「挂账」里，不在本片擅自扩权。
    // ============================================================================================

    /// <summary>
    /// 赋能弹射链的纯规则（值域钳制单源 / 生效判据 / 最近 N 名选敌）。零 Unity、零 catch、零时间源。
    /// </summary>
    public static class SkillBounceRules
    {
        // ---------------- 护栏常量（单源；改帽子只改这里，禁宿主/元数据/lint 另写字面量） ----------------

        /// <summary>
        /// `empower.bounce_count` 的上限（名）：<see cref="SkillEmpowerRules.Resolve"/> 钳制、G13 控件元数据值域、
        /// lint 范围红三处读的都是本常量（禁任何一处另写字面量 8）。
        /// 为什么有帽：命中钩子按目标数放大载荷收益，8 名已覆盖「一箭扫一小片」的语义；
        /// 无帽时一次命中等于「全屏附伤」，作者意图几乎不可能是这个（超界由 lint 红提示，运行时钳）。
        /// </summary>
        public const int BounceCountMax = 8;

        /// <summary>
        /// `empower.bounce_radius` 的上限（米）：同 <see cref="BounceCountMax"/> 三处同源。
        /// 为什么有帽：20m 已远超「周围一小片」的战斗语义；再大就等于「瞄一个打一群」的免费 AOE。
        /// </summary>
        public const float BounceRadiusMax = 20f;

        /// <summary>
        /// 「0 = 未声明」哨兵：两个键的缺省与旧定义（无这两个键）都落在这里 ⇒ 不弹射 ⇒ 逐位旧行为。
        /// 与 `empower.hit_radius = 0`、`hit_radius = 0`（投射物）同一范式，**不是**「钳到下限」。
        /// </summary>
        public const int BounceCountUnset = 0;

        /// <summary>「0 = 未声明」哨兵（半径；见 <see cref="BounceCountUnset"/>）。</summary>
        public const float BounceRadiusUnset = 0f;

        // ---------------- ① 消毒（求值层单源；Resolve 转调本对方法，禁第二份） ----------------

        /// <summary>
        /// 弹射名数消毒：&lt; 0（含 int 极值）⇒ 0（未声明）、&gt; <see cref="BounceCountMax"/> ⇒ 钳到上限。
        /// **不置脏**：名数只决定「多打几个目标」，不是窗口契约（与 `hit_radius` 同一条口径：
        /// 半径写坏不该让整条赋能不能武装）。int 没有 NaN/±Inf，故本方法是 `Max(0, Min(count, Max))` 的显式写法。
        /// </summary>
        public static int SanitizeCount(int count)
        {
            if (count < BounceCountUnset) return BounceCountUnset;
            if (count > BounceCountMax) return BounceCountMax;
            return count;
        }

        /// <summary>
        /// 弹射半径消毒：NaN/±Inf/负 ⇒ 0（未声明）、&gt; <see cref="BounceRadiusMax"/> ⇒ 钳到上限。
        /// 同样**不置脏**（理由见 <see cref="SanitizeCount"/>）。
        /// </summary>
        public static float SanitizeRadius(float radius)
        {
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius < 0f) return BounceRadiusUnset;
            if (radius > BounceRadiusMax) return BounceRadiusMax;
            return radius;
        }

        // ---------------- ② 生效判据（唯一一处；宿主不另写 count > 0 && radius > 0） ----------------

        /// <summary>
        /// 这一次命中要不要弹射：消毒后的名数 &gt; 0 **且** 半径 &gt; 0。
        /// 为什么两个都要：名数 0 = 没写要打几个（未声明），半径 0 = 没有范围（未声明）；
        /// 只写一个等于「配置不完整」，按未声明处理（方向保守 = 不弹射 = 旧行为），由 lint 黄提醒作者补另一个。
        /// 与 <see cref="SkillEmpowerTargetRules.IsSplashActive"/> 同样是「再判一次给直构 state 的测试兜底」：
        /// 判据只有这一份，宿主只调本方法。
        /// </summary>
        public static bool IsBounceActive(int count, float radius)
        {
            if (count <= 0) return false;
            if (float.IsNaN(radius) || float.IsInfinity(radius)) return false;
            return radius > 0f;
        }

        // ---------------- ③ 最近 N 名选敌（真值表主面） ----------------

        /// <summary>
        /// 从 <paramref name="candidates"/> 里选出「最近 N 名」并入 <paramref name="buffer"/>（先清空再填），返回条数。
        ///
        /// 全量口径（逐条都是可测的真值）：
        ///   ① **排除已结算**：与 <paramref name="settled"/> 中任一元素**引用相同**的候选一律不选（原目标 + 命中半径并集）；
        ///   ② **去重**：候选里同一引用出现两次只选一次（球查理论上不会重复，但直构调用方可能给重）；
        ///   ③ **最近优先**：按 <paramref name="horizontalDistances"/> **升序**；**同距保持候选原序**（稳定排序，
        ///      与 <see cref="SkillEmpowerTargetRules.UnionPrimaryFirst"/> 的「顺序稳定让多目标结算可重现」同一条）；
        ///   ④ **范围筛**：距离 &gt; <paramref name="radius"/> 的候选不选（宿主球查已按同参数筛过一遍，
        ///      这里再筛是给直构测试/未来调用方兜底 —— 与 <see cref="IsBounceActive"/> 的「再判一次」同一条先例）；
        ///   ⑤ **名数上限**：最多选 <paramref name="count"/> 名；count ≤ 0、半径非有限/≤0 ⇒ 不选（返回 0）；
        ///   ⑥ **脏距离**（NaN/±Inf/负）当「不可达」⇒ 不选（绝不把脏值当成「最近」抢先占名额）。
        ///
        /// 引用去重（<see cref="object.ReferenceEquals(object, object)"/>）而不是 <c>Equals</c>：目标身份就是实例本身
        /// （与 <see cref="SkillEmpowerTargetRules.UnionPrimaryFirst"/> 同一理由）。
        /// null 入参按空集合处理（不抛）；距离数组比候选短 ⇒ 缺的那几个按「不可达」处理（不越界）。
        /// </summary>
        public static int SelectNearest<T>(
            IReadOnlyList<T> settled,
            IReadOnlyList<T> candidates,
            IReadOnlyList<float> horizontalDistances,
            int count,
            float radius,
            List<T> buffer)
            where T : class
        {
            if (buffer == null) return 0;
            buffer.Clear();
            if (!IsBounceActive(count, radius)) return 0;
            if (candidates == null || candidates.Count == 0) return 0;
            if (horizontalDistances == null) return 0;

            int limit = count > BounceCountMax ? BounceCountMax : count;
            int available = candidates.Count < horizontalDistances.Count ? candidates.Count : horizontalDistances.Count;

            // 选法的形状**刻意不用 Sort**：每轮重扫一遍取「剩下里最近的」（O(名数 × 候选)），换来三件事：
            //   ① 零分配、零委托（命中热路；netstandard2.1 的 List.Sort 要比较器 + 闭包）；
            //   ② **同距稳定**：只在 `d < bestDistance` 时更新 ⇒ 同距时先出现的候选先入 buffer（原序保持）；
            //   ③ 不需要第二份「已选距离」平行表：`buffer` 里的引用就是已选集合本身，去重与跳过都复用它。
            for (int slot = 0; slot < limit; slot++)
            {
                int bestIndex = -1;
                float bestDistance = 0f;
                for (int i = 0; i < available; i++)
                {
                    T item = candidates[i];
                    if (item == null) continue;
                    float d = horizontalDistances[i];
                    if (float.IsNaN(d) || float.IsInfinity(d) || d < 0f) continue;   // ⑥ 脏距离 = 不可达
                    if (d > radius) continue;                                        // ④ 范围筛
                    if (ContainsReference(settled, item)) continue;                   // ① 排除已结算
                    if (ContainsReference(buffer, item)) continue;                    // ② 已选去重
                    if (bestIndex >= 0 && d >= bestDistance) continue;                // ③ 同距不抢位（稳定）
                    bestIndex = i;
                    bestDistance = d;
                }
                if (bestIndex < 0) break;   // 剩余候选为空/全被筛掉 ⇒ 早退
                buffer.Add(candidates[bestIndex]);
            }
            return buffer.Count;
        }

        /// <summary>引用是否在集合里（单源去重口径；null 集合恒 false）。</summary>
        private static bool ContainsReference<T>(IReadOnlyList<T> list, T item) where T : class
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return true;
            }
            return false;
        }
    }
}
