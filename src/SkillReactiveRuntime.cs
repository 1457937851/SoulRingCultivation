using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 B6-b（乙案运行期）：**受击投送计划**的本地内存账本。
    //
    // 为什么要有它：B6-a 把“受击”从投送槽搬回了触发层——施放时不再打伤害，只「开窗」；真正的
    // 投送必须等到**受击那一刻**（格挡弹反 / 受伤结算后）才知道攻击者是谁。施放与触发之间要传递
    // 「投什么、投给谁、还剩几次、窗口多长」，这就是本表存的东西。
    //
    // 为什么镜像 SkillEmpowerRuntime 而不是另发明一套：赋能态与受击态是**同构**的——
    //   施放时 arm（开窗）→ 命中/受击时 trigger（取出计划扣一次）→ 出世界整清。
    // 键同样是 (玩家 instance id, skillId)：`Player.GetInstanceID()` 与 M8-13e 远端状态表 /
    // SkillEmpowerRuntime / BlinkOnHitRuntime 同一口径；技能侧用 plan.SkillId（G44 换身份后的最终 id）。
    //
    // 与账本的分工（规格 §4 裁决③，**防双倍是红线**）：
    //   · 账本（SoulState.Ledger）只留 `StatusStat.Parry` —— 免伤判据（CombatPipeline 步骤 0）与
    //     剩余次数；**不再写 CounterAttack 数值**（旧路径把反击值写账本、格挡时用 4m AoE 打出去，
    //     投送接管后同一发会打两次）；
    //   · 本表只存“怎么投”（载体 + 效果块 + 窗口/次数 + 时机），零伤害公式、零 ZDO、零 RPC。
    //
    // 失效点（与赋能态同源，全部挂在既有退世界/重载链上）：
    //   · 出世界：SkillPrimitiveRunner.ResetOnExitWorld → ClearAll（4c-3 域账本清场链同一处）；
    //   · 定义库重载/清空：SkillSystem.LoadCustomDefinitions → ClearAll（旧计划攥着旧定义，必须作废）。
    //
    // 跨端（规格 M4 诚实口径）：本表是纯本地态。投送伤害走 ExecuteDamage → c.Damage 原版链，
    // 由 ZDO owner（房主/怪 owner）结算 ⇒ 伤害跨端权威成立；弹体/领域**视觉**只有本端有
    // （与既有主动 projectile/persistent_zone 同款限制，非本片新增回归）⇒ 队友只见怪扣血。
    // ============================================================================================

    /// <summary>
    /// 一条受击投送计划（开窗时的那一份快照）。字段全部在 <see cref="SkillReactiveRuntime.Arm"/> 写入，
    /// 之后只有 <see cref="SkillReactiveRuntime.TryConsume"/> 会动 <see cref="Charges"/>。
    /// </summary>
    public sealed class SkillReactivePlanState
    {
        /// <summary>玩家 instance id（键的左半；同 <see cref="SkillEmpowerRuntime"/> 口径）。</summary>
        public int Owner;
        /// <summary>技能 id（键的右半；Ordinal 语义，空串 = NameBase 兜底，见 Arm）。</summary>
        public string SkillId = "";
        /// <summary>施放时那份计划（载体 + 效果块；受击时按它的 Delivery.Kind 分派投送）。</summary>
        public SkillPrimitivePlan Plan;
        /// <summary>触发时机（on_block：格挡弹反分支；on_damage：受伤结算后）。</summary>
        public SkillHitTiming Timing;
        /// <summary>窗口截止时刻（Time.time 口径）。到点即作废（读取路径懒回收）。</summary>
        public float WindowEnd;
        /// <summary>剩余可触发次数（扣到 0 当次仍然触发，之后作废）。</summary>
        public int Charges;
        /// <summary>施放时的栏位（ctx.EffectiveSlot；受击 ctx 承接它做表现/日志）。</summary>
        public int Slot = 1;
        /// <summary>施放时的技能序号（HUD 排序口径；多技能同时在窗时用于确定性结算）。</summary>
        public int Order;
        /// <summary>施放时的显示名（ctx.DisplayName；受击 ctx 承接它，空串回落「魂技」）。</summary>
        public string DisplayName = "";
        /// <summary>施放时的元素（ctx.Element；受击 ctx 承接它，影响元素异常/配色）。</summary>
        public string Element = "";
    }

    /// <summary>
    /// 受击投送计划的静态容器：(玩家 instance id, skillId) → <see cref="SkillReactivePlanState"/>。
    /// 纯本地、主线程、幂等；判定（窗口/次数/时机）与容器写在一起，但**零伤害公式**（伤害归执行器）。
    /// </summary>
    public static class SkillReactiveRuntime
    {
        /// <summary>单玩家同时在册的受击计划上限（与赋能态同值：现实只需「同屏可用的受击技数」）。</summary>
        public const int MaxStatesPerOwner = 16;

        /// <summary>全表硬上限（防脏数据/异常 id 撑爆内存；超帽时拒绝新计划，不淘汰活跃窗口）。</summary>
        public const int MaxEntries = 64;

        private static readonly Dictionary<Key, SkillReactivePlanState> s_states =
            new Dictionary<Key, SkillReactivePlanState>();

        /// <summary>
        /// 账本键：(玩家 instance id, skillId)。skillId 归一到 Trim 后原串（**不做大小写折叠**：
        /// 技能 id 在本仓是 Ordinal 语义，四张旁表与赋能态同一口径）。
        /// </summary>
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

        /// <summary>在册条目总数（审计/测试；含已过期但尚未回收的条目）。</summary>
        public static int Count
        {
            get { return s_states.Count; }
        }

        /// <summary>
        /// 开窗：写一条受击投送计划（施放期唯一入口，`ApplyReactiveWindow` 调）。
        /// 返回 true = 账本里确实落了一条**活跃窗口**；同键重开 = 覆盖（窗口/次数以本次施放为准，不叠加）。
        ///
        /// 拒绝开窗的情形（都返回 false，且**一律不清旧态**——拒绝是「这次不落新计划」，不是「把旧计划删了」；
        /// 旧窗口该到期自己到期（读路径懒回收），这样施放失败/时钟脏/超帽都不会让正在生效的受击窗凭空消失）：
        /// · <paramref name="plan"/> 为 null / skillId 归一无内容 ⇒ 没东西可存，旧计划原封不动；
        /// · 时钟脏（now 为 NaN/±Inf）⇒ 写不进可信窗口，同样不碰旧态（脏时钟不能把旧窗口误删）；
        /// · 单玩家在册数超 <see cref="MaxStatesPerOwner"/> 或全表超 <see cref="MaxEntries"/>
        ///   （拒绝新计划比淘汰活跃窗口保守：清表会让正在生效的受击窗毫无提示地消失）。
        /// </summary>
        public static bool Arm(
            int ownerId,
            string skillId,
            SkillPrimitivePlan plan,
            SkillHitTiming timing,
            float windowSeconds,
            int charges,
            int slot,
            int order,
            string displayName,
            string element,
            float now)
        {
            if (plan == null) return false;

            string id = NormalizeSkillId(skillId, plan);
            if (string.IsNullOrEmpty(id)) return false;

            Key key = new Key(ownerId, id);
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;

            // 窗口兜底单源在 Core（g5）：宿主绝不在这里另写一份 0.2/5 的常量。
            float window = SkillReactiveRules.SanitizeWindow(windowSeconds);

            // 先按 now 回收该玩家的过期条目，再判容量（过期条目不占第 16 个名额）。
            Prune(ownerId, now);

            bool hasPrevious = s_states.ContainsKey(key);
            if (!hasPrevious)
            {
                if (CountOwned(ownerId) >= MaxStatesPerOwner) return false;
                if (s_states.Count >= MaxEntries) return false;
            }

            s_states[key] = new SkillReactivePlanState
            {
                Owner = ownerId,
                SkillId = id,
                Plan = plan,
                Timing = timing,
                WindowEnd = now + window,
                Charges = charges > 0 ? charges : 1,
                Slot = slot > 0 ? slot : 1,
                Order = order,
                DisplayName = displayName ?? "",
                Element = element ?? ""
            };
            return true;
        }

        /// <summary>
        /// 只看一眼「有没有可触发的计划」（**不扣次**）。过期条目顺手回收（返回 false）。
        /// 多条候选（同玩家多个受击技同时在窗）按 (WindowEnd, SkillId) 升序取第一条 —— 确定性结算，
        /// 禁依赖字典顺序（多技能同帧受击时行为必须可重现）。
        /// </summary>
        public static bool TryPeek(int ownerId, SkillHitTiming timing, float now, out SkillReactivePlanState state)
        {
            state = null;
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;

            Prune(ownerId, now);

            SkillReactivePlanState best = null;
            foreach (KeyValuePair<Key, SkillReactivePlanState> pair in s_states)
            {
                SkillReactivePlanState st = pair.Value;
                if (st == null || st.Owner != ownerId) continue;
                if (st.Timing != timing || st.Charges <= 0 || now >= st.WindowEnd) continue;
                if (best == null || Precedes(st, best)) best = st;
            }

            state = best;
            return best != null;
        }

        /// <summary>
        /// 扣一次窗口：<paramref name="state"/> 是 <see cref="TryPeek"/> 拿到的候选。
        /// <para>返回 true = 本次触发成立（**扣到 0 的当次仍算成立**，之后条目作废——与赋能态同语义）；</para>
        /// <para>返回 false = 期间窗口已过期/已被别的触发用尽（并发受击同帧多跳时，只有第一次成功）。</para>
        /// <para>**唯一扣次点**：宿主禁自行 <c>state.Charges--</c>。</para>
        /// </summary>
        public static bool TryConsume(int ownerId, SkillReactivePlanState state, float now)
        {
            if (state == null) return false;
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;

            Key key = new Key(ownerId, state.SkillId);
            SkillReactivePlanState stored;
            if (!s_states.TryGetValue(key, out stored) || !ReferenceEquals(stored, state)) return false;
            if (stored.Charges <= 0 || now >= stored.WindowEnd)
            {
                s_states.Remove(key);
                return false;
            }

            stored.Charges--;
            if (stored.Charges <= 0) s_states.Remove(key);
            return true;
        }

        /// <summary>
        /// 便捷入口：选窗 + 扣次一步完成（宿主 `SkillReactiveDelivery.Trigger` 用）。
        /// 攻击者无效时调用方**不该**走到这里（无目标不消耗窗口：环境伤害/无敌对目标不白扣一次）。
        /// </summary>
        public static bool TryTake(int ownerId, SkillHitTiming timing, float now, out SkillReactivePlanState state)
        {
            state = null;
            SkillReactivePlanState candidate;
            if (!TryPeek(ownerId, timing, now, out candidate)) return false;
            if (!TryConsume(ownerId, candidate, now)) return false;
            state = candidate;
            return true;
        }

        /// <summary>回收该玩家的过期/用尽条目（读路径已各自懒回收；本方法供 HUD/定期清理显式调用）。</summary>
        public static int Prune(int ownerId, float now)
        {
            if (s_states.Count == 0) return 0;
            if (float.IsNaN(now) || float.IsInfinity(now)) return 0;

            List<Key> expired = null;
            foreach (KeyValuePair<Key, SkillReactivePlanState> pair in s_states)
            {
                if (pair.Key.Owner != ownerId) continue;
                SkillReactivePlanState st = pair.Value;
                if (st != null && st.Charges > 0 && now < st.WindowEnd) continue;
                if (expired == null) expired = new List<Key>();
                expired.Add(pair.Key);
            }

            if (expired == null) return 0;
            for (int i = 0; i < expired.Count; i++) s_states.Remove(expired[i]);
            return expired.Count;
        }

        /// <summary>清掉单个玩家的全部受击计划（换角/重连；返回移除条数）。</summary>
        public static int ClearOwner(int ownerId)
        {
            if (s_states.Count == 0) return 0;

            List<Key> owned = null;
            foreach (KeyValuePair<Key, SkillReactivePlanState> pair in s_states)
            {
                if (pair.Key.Owner != ownerId) continue;
                if (owned == null) owned = new List<Key>();
                owned.Add(pair.Key);
            }

            if (owned == null) return 0;
            for (int i = 0; i < owned.Count; i++) s_states.Remove(owned[i]);
            return owned.Count;
        }

        /// <summary>
        /// 整表清空（**出世界 / 定义库重载**两条链的落点，与 <see cref="SkillEmpowerRuntime.ClearAll"/> 同链）。
        /// 返回值 = 清掉的条数（宿主据此决定是否记一行日志）。
        /// </summary>
        public static int ClearAll()
        {
            int removed = s_states.Count;
            s_states.Clear();
            return removed;
        }

        /// <summary>技能 id 归一：plan.SkillId 优先，空则回落 NameBase（与账本 SourceKey 的既有兜底同口径）。</summary>
        private static string NormalizeSkillId(string skillId, SkillPrimitivePlan plan)
        {
            string id = skillId;
            if (string.IsNullOrEmpty(id) && plan != null) id = plan.SkillId;
            if (string.IsNullOrEmpty(id) && plan != null) id = plan.NameBase;
            return string.IsNullOrEmpty(id) ? "" : id.Trim();
        }

        /// <summary>结算顺序：先到期者优先；同到期按 SkillId 序数升序（确定性，禁依赖字典顺序）。</summary>
        private static bool Precedes(SkillReactivePlanState a, SkillReactivePlanState b)
        {
            if (a.WindowEnd != b.WindowEnd) return a.WindowEnd < b.WindowEnd;
            return string.CompareOrdinal(a.SkillId, b.SkillId) < 0;
        }

        private static int CountOwned(int ownerId)
        {
            int count = 0;
            foreach (KeyValuePair<Key, SkillReactivePlanState> pair in s_states)
            {
                if (pair.Key.Owner == ownerId) count++;
            }
            return count;
        }
    }
}
