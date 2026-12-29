using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // W2b-5a / B4（G29 赋能状态机）—— 本地内存账本（纯核心层，零 Unity / ZDO / RPC / 存档）。
    //
    // 为什么在 Core 而不是 src/：账本必须能被 xUnit 真测（tests 工程只引用 DouluoDalu.Core）；
    // 时间由宿主传入（`now` = Time.time），所以本文件不需要 UnityEngine。判定与算术全在
    // <see cref="SkillEmpowerRules"/>，本类只做**容器**三件事：存取、回收、上限兜底（零第二份公式）。
    //
    // 键：(玩家 instance id, skillId)。玩家侧用 `Player.GetInstanceID()`（与 M8-13e 远端状态表 /
    // SpiritRingFloat / BeastMorph 的逐玩家账本同一口径）；技能侧用最终身份的 plan.SkillId
    // （与四张加载期旁表同键口径：G44 换身份后的 plan.SkillId）。
    // 为什么不用 ConditionalWeakTable<SoulState, …>：SoulState 在 Unity 层，Core 不认识它
    // （跨程序集引用会把 tests 工程一起拖下水）。instance id 是既有替代口径，代价是需要在
    // 出世界/重编译时显式清场 —— 三条清场点已全部接在既有退世界/重载链上（见宿主调用点）。
    //
    // 失效点（与充能/多段/连招窗口同源）：
    //   · 出世界：SkillPrimitiveRunner.ResetOnExitWorld → <see cref="ClearAll"/>；
    //   · 定义库重载/清空：SkillSystem.LoadCustomDefinitions（含异常回落路径）→ <see cref="ClearAll"/>
    //     （旧条目攥着旧定义合成出来的攻击载荷计划，必须随定义一起作废）。
    //
    // 容量（设计与本片都要求「上限」）：三道闸，全部保守方向（宁可不赋能，也不悄悄淘汰活跃窗口）：
    //   ① <see cref="MaxStatesPerOwner"/>：单玩家同时在册赋能技上限（现实只需「同屏可用的赋能技数」）；
    //      只数**活跃**窗口：Arm 前先按 now 回收该玩家的过期/用尽条目（找茬 n1：过期条目不该占用 16 闸）；
    //   ② <see cref="MaxEntries"/>：全表硬上限（多人 + 长会话的内存护栏）；
    //   ③ <see cref="MaxIdleSeconds"/>：超帽时先按「距上次武装的时间」回收陈旧条目，再判超帽。
    // 为什么超帽**拒绝新武装**而不是整表清空：清表会在玩家毫无提示的情况下抹掉正在生效的赋能态
    // （「打得正爽突然不赋能」= 静默功能失效）；拒绝新武装同样是可观测的功能缺失，但既有状态不受影响。
    //
    // 零同步：赋能态是纯本地战术态（Owner 端结算，设计 §3.4）——零新 ZDO 键、零新 RPC；客机只见
    // 「普攻 + 附加效果」，不需要知道赋能态存在。重进世界从头开始是阶段 1 的既定取舍。
    // ============================================================================================

    /// <summary>
    /// 赋能态账本：(玩家 instance id, skillId) → <see cref="SkillEmpowerState"/>。
    ///
    /// 生命周期：进程级静态表；清场点见文件头注（出世界 / 定义重载）。全部方法幂等，可在主线程任意时点调用。
    /// </summary>
    public static class SkillEmpowerRuntime
    {
        /// <summary>单玩家同时在册的赋能技上限（现实只需「同屏可用的赋能技数」；防脏数据/异常 id 撑爆）。</summary>
        public const int MaxStatesPerOwner = 16;

        /// <summary>全表硬上限（一条约 56B ⇒ 满表约 14KB，可忽略；超帽先回收陈旧再拒新）。</summary>
        public const int MaxEntries = 256;

        /// <summary>陈旧判定（秒）：距上次武装超过此值的条目可在超帽时回收（远大于任何合理窗口）。</summary>
        public const float MaxIdleSeconds = 600f;

        private static readonly Dictionary<Key, SkillEmpowerState> s_states =
            new Dictionary<Key, SkillEmpowerState>();

        // 命中钩子的内部暂存（主线程单发命中期间使用；每次调用先 Clear）：
        // 不把 SnapshotActive 的缓冲交给宿主再回收 —— 免得“枚举-扣次”两段之间出现第二份列表口径。
        private static readonly List<SkillEmpowerState> s_hitScratch =
            new List<SkillEmpowerState>(MaxStatesPerOwner);

        // 弹道追踪查询的复用缓冲（P2 小机制片 B）：与 s_hitScratch 分开 —— 追踪查询发生在
        // `Projectile.Setup`（发射帧），命中查询发生在 `Character.Damage`（命中帧），两者不同事件、
        // 也不存在嵌套（Setup 不调 Damage），但分开一张表就不必论证这条不变量。
        private static readonly List<SkillEmpowerState> s_homingScratch =
            new List<SkillEmpowerState>(MaxStatesPerOwner);

        /// <summary>
        /// 账本键：(玩家 instance id, skillId)。skillId 归一到 Trim 后原串（**不做大小写折叠**：
        /// 技能 id 在本仓是 Ordinal 语义，且四张旁表也按 Ordinal 键——折叠会让「CUST_A」与「cust_a」串味）。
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
        /// 武装/刷新一个赋能窗口（runner 的 `case SkillDelivery.Empower` 唯一入口；**不执行任何载荷**）。
        /// 返回 true = 账本确实写入了一个**活跃窗口**。
        ///
        /// 判定链全部在 Core（本方法只做串联与容器写入）：
        /// <see cref="SkillEmpowerRules.Resolve"/>（配置/脏值 ⇒ Openable）
        /// ⇒ <see cref="SkillEmpowerRules.OnTrigger"/>（refresh 重置 / extend 活跃时累加 / ignore 活跃时不动）。
        ///
        /// 拒绝武装的情形（都返回 false），**清不清旧态分两类**（找茬 n2：注释原写「三种都清旧态」与代码不符）：
        /// · 配置缺失/脏值（<see cref="SkillEmpowerSpec.Openable"/> = false） ⇒ **清掉该键的旧态**
        ///   （旧态攥着旧计划，留着就是错的口径）；
        /// · 旁表没有可执行的 attack_payload 计划（<paramref name="attackPayloadPlan"/> = null） ⇒ 同上清旧态
        ///   （武装了也没有载荷可携带 ⇒ 空赋能，不如不武装；lint 红 empower_no_payload 已实装 W2b-5b）；
        /// · 时钟脏（now 为 NaN/±Inf）或容量超帽 ⇒ **保留既有窗口、不写账本**
        ///   （脏时钟不能把旧态误删；超帽不淘汰活跃——见 <see cref="PruneIdle"/> 与找茬 n1）。
        ///
        /// 容量（找茬 n1）：per-owner 16 闸只数**活跃**窗口 —— 判容量前先 <see cref="Prune"/>(ownerId, now)
        /// 回收过期/用尽条目。否则「16 条过期条目」会临时堵死新技武装，而宿主 runner 在调本方法前
        /// 已经扣费/进 CD（Arm 的 false 被静默丢弃）⇒ 白扣费无效果。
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
            // 载荷闸（P2 小机制片 B）：有 attack_payload 计划 ⇒ 正常武装；没计划但声明了追踪通道
            // （`empower.homing > 0`，瞄准型写法）⇒ 也武装 — 窗口的携带物是弹道追踪，不是载荷。
            // 两者都无 = 空赋能 ⇒ 不武装并清旧态（lint 红 empower_no_payload 同判据）。
            if (!spec.Openable || (attackPayloadPlan == null && !spec.HasCarrier))
            {
                // 不武装 + 清旧态：定义已改成空赋能/坏定义时，旧窗口不得继续带着旧计划生效
                s_states.Remove(key);
                return false;
            }
            if (float.IsNaN(now) || float.IsInfinity(now)) return false;   // 时钟脏：保留旧态，不写账本（n2）

            // n1：per-owner 闸只数活跃窗口 —— 先按 now 回收该玩家的过期/用尽条目，再判容量。
            // 全局 256 闸同形（超帽时 PruneIdle 也会回收 inactive/idle）。
            Prune(ownerId, now);

            SkillEmpowerState previous;
            bool hasPrevious = s_states.TryGetValue(key, out previous);

            if (!hasPrevious)
            {
                // 新增条目前的两道容量闸（既有条目一律不动：拒绝新武装比淘汰活跃窗口保守）
                if (CountOwned(ownerId) >= MaxStatesPerOwner) return false;
                if (s_states.Count >= MaxEntries)
                {
                    PruneIdle(now);
                    if (s_states.Count >= MaxEntries) return false;
                }
            }

            SkillEmpowerState next = SkillEmpowerRules.OnTrigger(
                previous, hasPrevious, spec, now, skillId, order, weaponFilter, attackPayloadPlan);
            if (!next.IsDefined) return false;

            s_states[key] = next;
            return true;
        }

        /// <summary>
        /// 读一眼当前窗口态（**不扣次**）。过期条目顺手回收（返回 false）。
        /// </summary>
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

        /// <summary>
        /// 合格攻击**携带一次载荷**时的扣次入口（W2b-5b 命中钩子 `PatchCombatEmpowerHit` 经 `CollectCarryHits` 调用，已落地）：
        /// 返回 true 表示本次可以携带，<paramref name="consumed"/> = 携带时的窗口态快照（含攻击载荷计划与武器过滤）。
        ///
        /// 语义：活跃 ⇒ 计数窗 Remaining 扣 1（扣到 0 当次**仍算携带**，此后不再活跃）；
        /// 所有窗口都累加 Triggered，达 EmpowerBudgetCountCap（运行期与预算同帽 10 次）即耗尽。
        /// 过期/用尽 ⇒ false 并回收条目。**到期不退费**：本方法只动次数，绝不退魂力/冷却。
        /// 递归安全的责任在调用方（W2b-5b）：attack_payload 伤害必须走 <see cref="SkillHitScope"/>，
        /// 钩子据 `SkillHitScope.IsActive` 早退 —— 本层不持有该判据（它是 Unity 宿主层的作用域标记）。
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
                // 已不活跃（到期/用尽）：顺手回收，条目不得在账本里装死
                s_states.Remove(key);
                return false;
            }

            consumed = stored;   // 消费前快照：调用方拿它构造攻击 ctx（计划/过滤都是开窗时的那一份）
            if (SkillEmpowerRules.ShouldPrune(next, now)) s_states.Remove(key);
            else s_states[key] = next;
            return true;
        }

        /// <summary>
        /// 该玩家的**全部活跃赋能态**快照（W2b-5b 命中钩子遍历用：一次命中可能有多条赋能同时在窗）。
        /// <paramref name="buffer"/> 先清空再填；返回写入条数（0 = 无活跃赋能，钩子可早退）。
        /// 顺手回收过期条目（与 <see cref="TryPeek"/> 同一条 <see cref="SkillEmpowerRules.ShouldPrune"/> 判据）。
        /// **禁在 buffer 里就地扣次**：扣次必须走 <see cref="TryConsume"/>（单一扣次点）。
        /// </summary>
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
        /// 命中钩子的**纯决策层**（W2b-5b；宿主 PatchCombatEmpowerHit 调）：
        /// <see cref="SnapshotActive"/> 快照该玩家全部活跃赋能态 → <see cref="SkillEmpowerRules.WeaponQualifies"/>
        /// （B3 武器过滤）→ <see cref="TryConsume"/> 扣次（**唯一扣次点**）⇒ <paramref name="carry"/> 收到
        /// 「本次携带」的窗口态（扣次前快照，含 attack_payload 计划）。返回可携带条数（0 = 本击无赋能）。
        ///
        /// 关键契约：
        /// · **时间窗不扣 Remaining 但记触发次数** —— 统一走 <see cref="SkillEmpowerRules.Consume"/>：
        ///   count 窗 Remaining 减 1，所有窗口 Triggered +1；达 EmpowerBudgetCountCap（10）即耗尽；
        /// · **扣到 0 / 达触发帽当次仍携带** —— <see cref="TryConsume"/> 返回 true 且给扣前快照；
        /// · 多条赋能同时在窗时按 (Order, SkillId) 升序结算（字节级可重现，与 HUD/技能序号同口径）；
        /// · 过期/用尽条目由 <see cref="SnapshotActive"/> / <see cref="TryConsume"/> 懒回收，本层不另判到期。
        ///
        /// **防递归不在本层**：attack_payload 的伤害必须走宿主 SkillHitScope，钩子在 `IsActive` 时早退 ——
        /// 本层不认识 Unity 作用域标记（Core 零 Unity），所以防递归归宿主（源码锁在
        /// CombatPatches 的 PatchCombatEmpowerHit 上钉住）。
        /// <paramref name="carry"/> = null ⇒ 0（不抛，防脏调用）；同一列表可重复使用（先 Clear 再填）。
        /// <paramref name="itemType"/>（批 3 · P1-13）= 原版 <c>ItemDrop.ItemData.ItemType</c> 整数（无武器 ⇒ 0），
        /// 只喂 hands 门（Any 时零影响）；旧调用点传 0 ⇒ 逐字节旧行为。
        /// </summary>
        public static int CollectCarryHits(int ownerId, float now, int attackSkillType, int itemType, List<SkillEmpowerState> carry)
        {
            if (carry == null) return 0;
            carry.Clear();

            int active = SnapshotActive(ownerId, now, s_hitScratch);
            if (active <= 0) return 0;
            if (active > 1) s_hitScratch.Sort(CompareByOrder);

            for (int i = 0; i < s_hitScratch.Count; i++)
            {
                SkillEmpowerState st = s_hitScratch[i];
                if (!SkillEmpowerRules.WeaponQualifies(st.WeaponFilter, attackSkillType, itemType)) continue;

                SkillEmpowerState used;
                if (!TryConsume(ownerId, st.SkillId, now, out used)) continue;   // 唯一扣次点（禁在此手算 Remaining）
                carry.Add(used);
            }

            s_hitScratch.Clear();   // 不攥着状态快照（含计划引用）不放
            return carry.Count;
        }

        /// <summary>
        /// 弹道追踪通道的**只读查询**（P2 小机制片 B；宿主 `PatchEmpowerHomingSetup` 的唯一入口）：
        /// 返回该玩家当前活跃赋能窗里、**武器过滤合格**的最高追踪速率（度/秒）；0 = 无追踪。
        ///
        /// 契约：
        /// · **不扣次**：追踪是「开窗时的一次性弹道标记」，次数核销仍只在命中时走
        ///   <see cref="TryConsume"/>（唯一扣次点）——否则同一发箭会扣两次、或空射也扣次（与既有计数口径冲突）。
        /// · 多条在窗取 **最大** 速率（不叠乘、不累加：转速是物理量，叠加会变成瞬移锁定）。
        /// · 过期/用尽条目由 <see cref="SnapshotActive"/> 懒回收（不另写一份到期判据）。
        /// · 脏时钟 ⇒ 0（不把 NaN 当转速下发）；<paramref name="skillType"/> / <paramref name="itemType"/> 口径
        ///   与命中钩子完全一致（同一个 <see cref="SkillEmpowerRules.WeaponQualifies"/>）。
        /// </summary>
        public static float ResolveProjectileHoming(int ownerId, float now, int skillType, int itemType)
        {
            if (float.IsNaN(now) || float.IsInfinity(now)) return 0f;
            int active = SnapshotActive(ownerId, now, s_homingScratch);
            if (active <= 0) return 0f;

            float best = 0f;
            for (int i = 0; i < s_homingScratch.Count; i++)
            {
                SkillEmpowerState st = s_homingScratch[i];
                if (!(st.Homing > best)) continue;   // 0 / 非最大值直接跳（NaN 比较为假 ⇒ 也跳，方向保守）
                if (!SkillEmpowerRules.WeaponQualifies(st.WeaponFilter, skillType, itemType)) continue;
                best = st.Homing;
            }

            s_homingScratch.Clear();
            return best;
        }

        /// <summary>结算顺序：技能序号升序；同序号按 SkillId 序数升序（确定性，禁依赖字典顺序）。</summary>
        private static int CompareByOrder(SkillEmpowerState a, SkillEmpowerState b)
        {
            int byOrder = a.Order.CompareTo(b.Order);
            if (byOrder != 0) return byOrder;
            return string.CompareOrdinal(a.SkillId, b.SkillId);
        }

        /// <summary>
        /// 回收该玩家的过期赋能态（无拍子调用也不会漏：读路径已各自懒回收；本方法供 HUD/定期清理显式调用）。
        /// 返回移除条数。
        /// </summary>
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

        /// <summary>
        /// 撤掉**单个键**的赋能态（M3：toggle 关闭联退 empower 窗口）。返回 true = 账本里确有该键被摘掉；幂等。
        ///
        /// 为什么不是 <see cref="ClearOwner"/>：那是「该玩家全部赋能态」的口径（换角/重连），拿它退一个开关技
        /// 会把同玩家**其它技**正在生效的赋能窗口一起误杀。
        /// 为什么不是 <see cref="TryConsume"/>：关闭是「撤窗」不是「再携带一次」——不得扣次，也不按到期回收口径走。
        ///
        /// 键口径与 <see cref="Arm"/> 同源：同一把私有键类型、同一 Ordinal 语义、空 id 恒 false。
        /// 宿主 OFF 路径传 plan.SkillId，与 empower 武装时的 ctx.Plan.SkillId 是同一个键。
        /// </summary>
        public static bool Remove(int ownerId, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return false;
            return s_states.Remove(new Key(ownerId, skillId));
        }

        /// <summary>清掉单个玩家的全部赋能态（换角/重连等场景；返回移除条数）。</summary>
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

        /// <summary>
        /// 整表清空（**出世界 / 定义库重载**两条链的落点）。返回值 = 清掉的条数（宿主据此决定是否记一行日志）。
        /// </summary>
        public static int ClearAll()
        {
            int removed = s_states.Count;
            s_states.Clear();
            return removed;
        }

        /// <summary>
        /// 超帽时的陈旧回收（内部；判据与 <see cref="Prune"/> 不同：这里按「距上次武装的时间」，
        /// 因为「双不限窗口」永远不会自然过期，却可能在玩家下线后长期占位）。
        /// 只回收**已不活跃**或**久未触碰**的条目，绝不碰刚武装的活跃窗口。
        /// </summary>
        private static void PruneIdle(float now)
        {
            if (s_states.Count == 0) return;

            List<Key> stale = null;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                bool inactive = SkillEmpowerRules.ShouldPrune(pair.Value, now);
                bool idle = !float.IsNaN(pair.Value.TouchedAt)
                    && !float.IsInfinity(pair.Value.TouchedAt)
                    && (now - pair.Value.TouchedAt) > MaxIdleSeconds;
                if (!inactive && !idle) continue;
                if (stale == null) stale = new List<Key>();
                stale.Add(pair.Key);
            }

            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++) s_states.Remove(stale[i]);
        }

        private static int CountOwned(int ownerId)
        {
            int count = 0;
            foreach (KeyValuePair<Key, SkillEmpowerState> pair in s_states)
            {
                if (pair.Key.Owner == ownerId) count++;
            }
            return count;
        }
    }
}
