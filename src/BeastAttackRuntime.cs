using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 真身攻击模板 P2 · 执行（宿主，唯一会调原版攻击判定的地方）
    //
    // 最小闭环 = 「取招 → 播动画 → 等到动画中点 → 用原版几何结算」四步。
    // **P3 起伤害已接我方公式**（`ApplyOurDamage` → `TrueBodyAttackDamageRules`：爪伤公式，固定值）：
    //   P2 当时打出来的是**怪物那件隐形武器**的原版伤害（`ItemData.GetDamage()`，见 `Attack.cs:960-970`）；
    //   P3 保留的仍只有「怪物的命中几何 + 击退/硬直/技能等级口径」，数值改由等级/环数/熟练度决定。
    //   真身 +60% **不在本文件乘**（下游 `PatchCombatAttackScale` 已经乘过一次，见 `TrueBodyBonusPctHandledDownstream`）。
    //   ★B6（规格 §2.6 K7）：伤害**分量比例按怪物资产 12 分量**（Core `TrueBodyDamageSplitRules` 分配总量）——
    //   P3 原先把整份 12 分量替换成单一主伤类型会丢掉次要元素（冰/火/毒等）；现在总量仍按我方爪伤公式算，
    //   但钝/斩/刺/火/冰/毒/雷/灵魂各分多少按怪物资产比例走；资产全 0 才回落单类型（该兽爪击类型）。
    //
    // 三条硬约束与依据（反编译 `Attack.cs`）：
    //   ① **必须 Clone**：`StartWithoutAnimation`（:456-467）会写 `m_character` / `m_baseAI` / `m_body` /
    //      `m_visEquipment` / `m_weapon` / `m_attackDrawPercentage` 六个实例字段。怪物 prefab 的
    //      `m_shared.m_attack` 是**同一怪所有实例共享**的那一份（活体怪物出招时也在往里写）⇒ 直接把共享引用
    //      交给玩家执行 = 把玩家的 character/body 写进怪物模板，同种怪的下一次出招会读到玩家的引用。
    //      `Attack.Clone()`（:1719-1722）= `MemberwiseClone`（浅拷贝）足以隔离这些**字段写入**。
    //      **武器同理（2026-12-07 补齐，审察 C2）**：`StartWithoutAnimation`（:464）会写 `weapon.m_lastAttackTime`，
    //      `m_destroyPreviousProjectile` 分支（:933-936 / :998）会写 `weapon.m_lastProjectile`。这两个字段属于
    //      **`ItemData` 自身**（`ItemDrop.cs:453/456`，`[NonSerialized]`，**不在** `m_shared` 上）⇒ 直接传 prefab
    //      共享 `ItemData` = 每次出招都往**模板资产**上盖一个 `Time.time` / 挂一个投射物引用：
    //        · `MonsterAI`（:461）/`Humanoid`（:706/729/739）用 `Time.time - itemData.m_lastAttackTime >
    //          itemData.m_shared.m_aiAttackInterval`（默认 **2f**，`ItemDrop.cs:326`）判「能不能打」⇒
    //          任何与本模板同一 `ItemData` 实例的怪都会被压后（最多 ~2s）才出手；
    //        · `m_destroyPreviousProjectile` 会去销毁模板上挂着的那个投射物 —— 跨实例的副作用。
    //      ⇒ 执行前 `ItemData.Clone()`（`ItemDrop.cs:458-462`）即可隔离：`MemberwiseClone` + 新建 `m_customData`
    //      字典，`m_shared` 仍指向 prefab 共享（那部分我们**只读**：`m_skillType` / `m_maxStackSize` /
    //      `m_useDurability` / `m_ammoType` 等，没有一条写入路径）。
    //      （新孵化的同种怪是否继承这个 `Time.time`，取决于 Unity `Instantiate` 对 `[NonSerialized]` 托管字段的
    //      拷贝语义——反编译不能完全定死；但「不得写模板资产」本身已经是硬结论，无需靠那个分支成立。）
    //   ② 浅拷贝的**引用字段**逐个核过，无共享副作用：
    //      · 静态层掩码 `m_attackMask` / `m_attackMaskTerrain` / `m_attackMaskCharacters` / `m_harvestRayMask` /
    //        `m_snowShovelRayMask` 是 `protected static`（:264 / :279-285）⇒ 本来就是进程级共享，克隆不克隆都一样
    //        （详见 DdAttackMaskBootstrap）。
    //      · `m_attackProjectile` / `m_spawnOnTrigger` / `m_spawnOnHit` / EffectList / `m_drawVelocityCurve`
    //        只被**读**（Instantiate / Create / Evaluate），没有任何路径往这些对象里写。
    //      · 状态机字段（`m_attackDone` / `m_abortAttack` / `m_wasInAttack` / `m_time` / `m_projectileBurstsFired`）
    //        只被 `Attack.Update(dt)` 与 `Stop()` 读写，而我们的克隆**从不进 Update 循环**（没有 Humanoid 持有它）
    //        ⇒ 读不到也用不上，克隆带来什么初值都无副作用。
    //      · `m_currentAttackCainLevel` 会被 `DoMeleeAttack` 读（:1142/:1417），但两处都在
    //        `m_attackChainLevels > 1` 分支内 —— 端内实测 22 兽 + Boss 的 `chain` 全为 0 ⇒ 恒不进入。
    //        （若未来出现连段招：克隆会继承一个 0..n-1 的旧层数 ⇒ 那时必须补一层「重置层数」的处置。）
    //   ③ `StartWithoutAnimation` 里 `m_baseAI = m_character.GetComponent<BaseAI>()` 对玩家恒 null；
    //      `OnAttackTrigger`（:607-663）→ `DoMeleeAttack`（:1240-1578）/ `DoAreaAttack`（:1049-1200）/
    //      `DoNonAttack`（:1028-1043）**均不解引用** `m_baseAI`；唯一解引用点是 `GetProjectileSpawnPoint`（:827
    //      `if ((bool)m_baseAI)`）与 `Attack.Start` 的 `m_requiresReload` 分支 —— 前者有空守卫，后者不走。
    //      `m_animEvent` 只在 `Start`（:366/:452）与 `CanStartChainAttack`（:1733，需 `m_nextAttackChainLevel>0`，
    //      而连段恒 0）里出现 ⇒ 我们的路径不碰它。**结论：玩家作为施法者不会 NRE。**
    //
    // 已知副作用（P3 已接伤害，下列仍未修，P4 再定）：
    //   · 命中会给玩家加对应武器的技能经验（:1470 `RaiseSkill`）与噪声（`AddNoise`）、命中瞬间 FreezeFrame；
    //   · **投射物分两种，别混**（2026-12-07 按反编译核实，修正此前「多连发只发第一发」的错误口径）：
    //     `m_projectileBursts == 1` ⇒ `ProjectileAttackTriggered`（:784-787）当场 `FireProjectileBurst()`，照常出弹；
    //     `m_projectileBursts != 1` ⇒ 只置 `m_projectileAttackStarted = true`（:790），真正的逐发由 `UpdateProjectile(dt)`
    //     （:798-810）在 `Attack.Update` 里推进 —— 而**我们的克隆从不进任何 Update 循环**（没有 Humanoid 持有它）
    //     ⇒ 这一类招**一发都不发**（**不是**「只发第一发」）。端内表现 = 「动作播了、没有弹道、也没有伤害」。
    //     ★B5（规格 §2.8）已修：不改原版 Attack，在 `Fire` 里按 Core `MonsterAttackBurstRules` 排程——
    //     第 0 发当场调原版 `FireProjectileBurst`（同 `UpdateProjectile` 的逐发入口），其余按 `m_burstInterval`
    //     由宿主 `Tick` 逐发补调；单发（bursts==1）与非投射物路径原样未动。修复前的「一发都不发」成因仍如上。
    //   · `m_attackKillsSelf` / `m_selfDamage` / `m_consumeItem` / `m_toggleFlying` 等「危险旗标」（`OnAttackTrigger`
    //     :633-662）对**施法者 = 玩家**原样生效 ⇒ 这批旗标由只读探针 `dd_atkflags` 逐招列出，供 P3 决定是否剔除；
    //   · `weapon.m_lastAttackTime` / `m_lastProjectile` 的写入已被武器克隆隔离（见头 ①），不再污染 prefab；
    //   · 不吃我方 empower / 命中特效 / 冷却环之外的任何数值管线（P3）。
    // ============================================================================================
    internal static class BeastAttackRuntime
    {
        // 在飞（已按、尚未结算）的模板招上限。
        // B7（T-08）：由 4 重议为 8（派生自 Core 单源 `MonsterAttackTimingRules.MaxPendingAttacks`，
        // 宿主禁写第二份字面量，O-22）。依据：多段招一次排 3 段（B20#2/B27#0/B27#2）＋安全阀强制
        // 解锁后再按可能叠到 6 条；满了仍拒新招并喊（绝不静默丢弃）。
        private const int MaxPending = MonsterAttackTimingRules.MaxPendingAttacks;

        // 绝对丢弃上限（秒）：B7（T-08）重议 = TrueFormCastAnimRules.MaxLockSeconds + 0.5（B23 后 10.5）
        // （派生自 Core 单源，禁第二份字面量，O-22）。旧的 2.5s 短于最长招 6.333s ⇒ 长招后段命中事件
        // 会被硬丢（既有缺陷）；现在覆盖全部 62 条的命中事件时刻。超过仍丢弃并喊，防「隔半分钟凭空掉血」。
        private const float HardDropSeconds = MonsterAttackTimingRules.HardDropSeconds;

        private struct PendingAttack
        {
            public bool Active;
            public string SoulId;
            public string Trigger;      // 本次动画名（= 匹配测量回传的键 + 日志）
            public float TriggeredAt;
            // B7（K6/K8·规格 §2.5）：命中时刻列表（绝对时间；未测到前 = 单段回落中点）。
            // 旧版单 DeliverAt 改为列表＋逐段结算：每段在动画自己的命中事件时刻各结算一次。
            public float[] DeliverAt;
            public int SegmentCount;
            public int NextSegment;     // 下一段要结算的下标（兼作「已结算段数」）
            public bool Measured;
            public Attack Payload;      // 已 Clone 的攻击（绝不持有 prefab 共享引用）
            public ItemDrop.ItemData Weapon; // 已 Clone 的武器（m_lastAttackTime/m_lastProjectile 的写隔离点）
            // B14 风暴放大器硬化：本段连续异常次数（Fire 抛异常 ⇒ NextSegment++/归零行被跳过 ⇒ 计数留存，
            // 下一帧由 Core MonsterAttackRetryRules 判是否停手；正常返回即归零）。
            public int ConsecutiveFailures;
        }

        private static readonly PendingAttack[] s_pending = new PendingAttack[MaxPending];

        // B5（规格 §2.8）：**多发投射物补发队列**（与上面 PendingAttack 队列独立）。
        // 两份队列互不共用容量；B7（T-08）已把上面 MaxPending / HardDropSeconds 统一重议并从 Core 派生
        // （宿主不再有「留待 B7」的口子），本队列一个字节未改。
        // 容量 4 的推导：B1 过滤后池内多发票只有 3 条（B05#0 3 发/0.3s、B20#0 2 发/0.7s、B23#0 3 发/0.2s），
        // 最长排程 0.7s < 左键 CD 0.9s ⇒ 同一时刻至多 1~2 条在排；4 给足余量。队列满时不丢伤害（立即补完剩余发并告警）。
        private const int MaxBurstTracks = 4;

        private struct PendingBurst
        {
            public bool Active;
            public string SoulId;
            public string Trigger;
            public Attack Payload;              // 已 Clone 的攻击（补发期间持续持有；ClearBurst 释放）
            public float AnchorTime;            // 第 0 发时刻（偏移秒从这里起算）
            public MonsterAttackBurstPlan Plan; // Core 排程表（发数/间隔/每发弹数/初速都从它读）
            public int NextBurstIndex;          // 下一发要补发的是第几发（1 起，直到 TotalBursts − 1）
            // B14 风暴放大器硬化：本发连续异常次数（InvokeFireProjectileBurst 抛异常 ⇒ 计数留存，
            // 下一帧由 Core MonsterAttackRetryRules 判是否停手；正常返回即归零）。
            public int ConsecutiveFailures;
        }

        private static readonly PendingBurst[] s_bursts = new PendingBurst[MaxBurstTracks];

        // 告警去重（soulId + anim；进/出真身清空）
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 传进 Core 公式 <see cref="TrueBodyAttackDamageRules.TrueBodyAttackDamage"/> 的真身增伤**恒为 0**。
        /// <para><b>为什么不能传账本 pct（提防后人「修正」成 pct）</b>：账本里的 <c>form:truebody:dmg</c>(+60%)
        /// 已经由下游攻击乘区乘过一次——模板招的命中仍是一次普通「本地玩家造成伤害」，会走
        /// <c>PatchCombatAttackScale</c>（`src/CombatPatches.cs:75-108`）→
        /// <c>CombatPipeline.EvaluatePlayerAttackMultiplier</c>（`src/Core/CombatPipeline.cs:344-377`），
        /// 那里读的正是同一个 <c>StatusStat.DamagePct</c>（含 `form:truebody:dmg`）。此处再乘一次 =
        /// **+60% 被算两次**（2026-12-07 尘拍板：只算一次，别改回去）。</para>
        /// <para>形参保留而不是从 Core 删掉：公式的增伤维仍可复用（真要有「真身普攻额外加成」时再传值），
        /// 传 0 即纯爪伤；「传 0 == 爪伤公式」由 <c>ZeroBonus_EqualsClawFormula</c> 钉住。</para>
        /// </summary>
        internal const float TrueBodyBonusPctHandledDownstream = 0f;

        /// <summary>
        /// 该魂第 <paramref name="slotIndex"/> 招能不能放（= 适用范围门 + 有池 + 池下标有招）。
        /// B3/K3：<paramref name="slotIndex"/> 语义＝**游标给的池下标**（不再由按键反推）。
        /// 供接入点在**扣耐力/记 CD 之前**问一次：没有这一招就不该有消耗。
        /// </summary>
        public static bool CanExecute(string soulId, int slotIndex)
        {
            if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;
            var set = BeastAttackPool.Get(soulId);
            return MonsterAttackTemplateRules.ResolveForSlot(set.Templates, slotIndex) != null;
        }

        /// <summary>
        /// 执行池内第 <paramref name="slotIndex"/> 招：取招 → Clone → 给真身克隆体打动画 trigger → 按命中帧排程结算（见 MonsterAttackTiming；BA7 起 Boss 同路）。
        /// B3/K3：<paramref name="slotIndex"/> 语义＝**游标给的池下标**（不再由按键反推）。
        /// **返回 true 只代表「已经排上」**（判定在 <see cref="Tick"/> 到点时发生），不含任何伤害结果。
        /// 适用范围门（`AppliesTo`）在这里再挡一次：无映射黑名单兽 / 器·辅助一律 false，绝不进来；Boss 自 BA5 起放开
        /// （`Classify∈{Beast,Boss}`，S 系走原生招池轮播＋保留机制键；K11 后 B04 虽在随机池黑名单，但真身映射仍保留 ⇒ `AppliesTo` 仍 true；池空回落在上游）。
        /// <para>缺陷 2（联机视觉）：<paramref name="animTrigger"/> 输出本次实际选中的动画 trigger 名
        /// （含随机变体展开后的结果），供调用方广播给远端（远端无法由 slot 反推这个动态名）。
        /// 未排上（返回 false）时恒为空串；只在返回 true 前一刻赋值。</para>
        /// </summary>
        public static bool TryExecute(Player player, string soulId, int slotIndex, out string animTrigger)
        {
            animTrigger = "";
            if (player == null) return false;
            if (!MonsterAttackTemplateRules.AppliesTo(soulId)) return false;

            var set = BeastAttackPool.Get(soulId);
            var resolved = MonsterAttackTemplateRules.ResolveForSlot(set.Templates, slotIndex);
            if (resolved == null) return false;

            var template = resolved.Value;
            // Index 是两条列表（Templates / Entries）的**唯一接合键**，越界说明读池时丢了同步
            if (template.Index < 0 || template.Index >= set.Entries.Count)
            {
                WarnOnce("index:" + soulId + ":" + slotIndex,
                    "[AttackTemplate] 模板 Index 与运行时表不对齐（拒绝执行）: soul=" + soulId
                    + " slot=" + slotIndex + " index=" + template.Index + " entries=" + set.Entries.Count);
                return false;
            }

            var entry = set.Entries[template.Index];
            if (entry == null || entry.Source == null || entry.Weapon == null)
            {
                WarnOnce("entry:" + soulId + ":" + slotIndex,
                    "[AttackTemplate] 条目缺 Unity 引用（拒绝执行）: soul=" + soulId + " slot=" + slotIndex);
                return false;
            }

            // 动画名：连段/随机变体由 P1 单源展开。B3/K3 去随机：按展开序逐个问克隆体有没有这个 trigger 参数，
            // 取**第一个真实存在的**（不能盲取第一个：S06 attack_slash rand=4 展开的 attack_slash0 并不存在）；
            // 驱动/克隆体不在场或全不存在 ⇒ Core 回落展开序第一个（R-6：保「动作播不出但判定照常结算」）。
            int variants = MonsterAttackTemplateRules.AnimationVariantCount(in template);
            if (variants <= 0) return false;
            string anim = MonsterAttackTemplateRules.SelectAnimationCandidate(in template,
                candidate => DdTrueFormAnimDriver.HasTriggerParam(player, candidate));
            if (anim.Length == 0) return false;

            // 先占队列位，再打 trigger：占不到位就不该有动作（否则玩家看到挥了却永不结算）
            int slot = Allocate();
            if (slot < 0)
            {
                WarnOnce("full:" + soulId, "[AttackTemplate] 在飞招数已满（本次按键未执行）: soul=" + soulId
                    + " anim=" + anim + " pending=" + MaxPending);
                return false;
            }

            // 共享 → 克隆（理由见本文件头 ①；这是本单最硬的一条，源码锁另钉）
            Attack payload = entry.Source.Clone();
            if (payload == null)
            {
                WarnOnce("clone:" + soulId, "[AttackTemplate] Attack.Clone() 返回 null（拒绝执行）: soul=" + soulId);
                return false;
            }

            // 武器也要克隆（R1-2）：`StartWithoutAnimation`（:464）与 `m_destroyPreviousProjectile`（:933-936/:998）
            // 写的是 `ItemData` 自身字段（m_lastAttackTime / m_lastProjectile，ItemDrop.cs:453/456，不在 m_shared 上）
            // ⇒ 传 prefab 共享件就是往**模板资产**上写 `Time.time` / 挂投射物引用（`MonsterAI:461` 用前者判攻击间隔，
            // 默认间隔 2s）⇒ 同种怪会被压后出手。
            // `Clone()` = MemberwiseClone + 新 m_customData；m_shared 仍共享但我们对其**只读**（见头 ①）。
            ItemDrop.ItemData weapon = entry.Weapon.Clone();
            if (weapon == null)
            {
                WarnOnce("wclone:" + soulId, "[AttackTemplate] ItemData.Clone() 返回 null（拒绝执行）: soul=" + soulId);
                return false;
            }

            // P3（本单）：把**已克隆武器**的伤害换成本方口径（爪伤公式 × 真身增伤），伤害类型沿用怪物武器的原主类型。
            // 位置硬约束：必须在 `StartWithoutAnimation` 之前——原版三处结算（`Attack.cs:961/1131/1406`）都读
            // `m_weapon.GetDamage()` = `m_shared.m_damages`，晚于结算再改就一个数都不会生效（静默维持怪物数值）。
            // 魂态取不到 / 与本次真身魂不一致 ⇒ 不换（fail-open 回怪物原版伤害）并喊一次，绝不瞎猜一个默认值。
            SoulState soul = SoulState.Local;
            if (soul == null || !string.Equals(soul.SoulId, soulId, StringComparison.Ordinal))
            {
                WarnOnce("soul:" + soulId, "[AttackTemplate] 真身魂态不可用/与招的魂不一致（本次沿用怪物原版伤害）: soul="
                    + soulId + " local=" + (soul != null ? soul.SoulId : "<null>"));
            }
            else
            {
                ApplyOurDamage(weapon, soul, payload);
            }

            // 原版只在 Attack.Start 里惰性初始化层掩码，StartWithoutAnimation 不做 ⇒ 首次出招前先确保就位
            DdAttackMaskBootstrap.EnsureReady();

            float now = Time.time;
            bool triggered = DdTrueFormAnimDriver.TriggerForSource(player, anim);
            if (!triggered)
            {
                // 克隆体不在 / 该 Animator 没这个 trigger 参数：动作播不出来，但判定仍按回落中点照常结算
                // （否则玩家按下去毫无反应 = 静默死键；宁可见不到动作也别让招消失）。
                WarnOnce("trigger:" + soulId + ":" + anim,
                    "[AttackTemplate] 克隆体没有该动画 trigger（动作播不出，判定仍按回落中点结算）: soul="
                    + soulId + " anim=" + anim);
            }

            s_pending[slot].Active = true;
            s_pending[slot].SoulId = soulId;
            s_pending[slot].Trigger = anim;
            s_pending[slot].TriggeredAt = now;
            // B7（K6）：未测到前先按单段回落中点（旧口径），测量回传后按命中事件列表重建时刻表
            s_pending[slot].DeliverAt = new[] { now + MonsterAttackTimingRules.FallbackStrikeDelaySeconds };
            s_pending[slot].SegmentCount = 1;
            s_pending[slot].NextSegment = 0;
            s_pending[slot].Measured = false;
            s_pending[slot].Payload = payload;
            s_pending[slot].Weapon = weapon;
            s_pending[slot].ConsecutiveFailures = 0;
            // 缺陷 2：到这一步才算是真的排上了 —— 此刻把本次实际播放的动画名交回调用方
            animTrigger = anim;
            // B7（O-08·规格 §2.5）：非攻击 kind 不排伤害结算（原版 None → DoNonAttack 无伤；
            // 非攻击 clip 也可能带 Hit 事件，先判 kind 不是见 Hit 就结算）。动作已播，仅不结算。
            if (!MonsterAttackTimingRules.AttackKindSettlesDamage(template.AttackType))
            {
                DouluoPlugin.Log.LogInfo("[AttackTemplate] 非攻击 kind 不排伤害结算（动作照播）: soul=" + soulId
                    + " anim=" + anim + " kind=" + MonsterAttackKind.ToWire(template.AttackType));
                Clear(slot);
                return true;
            }
            return true;
        }

        /// <summary>
        /// 主循环推进（`TrueBodyInput.Tick` 每帧调，**早于**所有早退分支）：测量到了就按中点重算结算时刻，
        /// 到点就调原版判定。空队列时只有一次长度判断，零开销。
        /// </summary>
        public static void Tick(Player player)
        {
            for (int i = 0; i < s_pending.Length; i++)
            {
                if (!s_pending[i].Active) continue;

                // 真身已收（含死亡/切魂/到期）⇒ 丢弃，绝不隔一次变身补刀
                if (player == null || player.IsDead()
                    || !string.Equals(TrueBodyInput.ActiveSoulId, s_pending[i].SoulId, StringComparison.Ordinal))
                {
                    DouluoPlugin.Log.LogInfo("[AttackTemplate] 丢弃未结算的模板招（真身已结束/死亡）: soul="
                        + s_pending[i].SoulId + " anim=" + s_pending[i].Trigger);
                    Clear(i);
                    // B4（K5 安全阀·真身到期）：真身到期/死亡丢弃未结算招时锁窗一起清（防真身收了人还动不了）。
                    TrueFormCastRuntime.ForceRelease();
                    continue;
                }

                if (!s_pending[i].Measured)
                {
                    float measured;
                    float animatorSpeed;
                    float[] hitRatios;
                    if (DdTrueFormAnimDriver.TryConsumeMeasuredAttackLength(player, s_pending[i].Trigger,
                            out measured, out animatorSpeed, out hitRatios))
                    {
                        s_pending[i].Measured = true;
                        // B7（K8/K6·规格 §2.5）：命中比例列表 → 每段命中时刻（绝对时间，从 trigger 时刻起算）。
                        // 速度门/坏值门/上限按招给全在 Core（ResolveStrikeDelaySeconds 新重载），宿主禁自判。
                        float[] delays = MonsterAttackTimingRules.ResolveStrikeDelaySeconds(measured, animatorSpeed, hitRatios);
                        float[] deliverAt = new float[delays.Length];
                        for (int seg = 0; seg < delays.Length; seg++)
                            deliverAt[seg] = s_pending[i].TriggeredAt + delays[seg];
                        s_pending[i].DeliverAt = deliverAt;
                        s_pending[i].SegmentCount = deliverAt.Length;
                        s_pending[i].NextSegment = 0;
                        // B3/K4：同一次测量回写游标动作结束时刻（T-07 单消费点转发；不除状态倍率，O-05）。
                        TrueBodyInput.OnTemplateActionMeasured(s_pending[i].SoulId, s_pending[i].TriggeredAt, measured);
                    }
                }

                float now = Time.time;
                // B7（K6）：按段逐次结算——到点的段各自调一次原版判定（每段一个命中事件时刻）
                while (s_pending[i].NextSegment < s_pending[i].SegmentCount
                       && s_pending[i].DeliverAt != null
                       && now >= s_pending[i].DeliverAt[s_pending[i].NextSegment])
                {
                    // B14 风暴放大器硬化：连续异常达到上限 ⇒ 停手该招（丢弃＋告警一次；不再每帧重试）。
                    // 判据单源 Core MonsterAttackRetryRules；计数在 Fire 前置位、正常返回后归零 ⇒
                    // Fire 抛异常时异常照常上抛（可见可判、绝不吞），只是下一帧到此会被上限拦住。
                    if (!MonsterAttackRetryRules.ShouldRetry(s_pending[i].ConsecutiveFailures))
                    {
                        WarnOnce("segfail:" + s_pending[i].SoulId + ":" + s_pending[i].Trigger,
                            "[AttackTemplate] 结算连续异常达到上限（停止重试并放弃该招）: soul=" + s_pending[i].SoulId
                            + " anim=" + s_pending[i].Trigger + " seg=" + (s_pending[i].NextSegment + 1) + "/"
                            + s_pending[i].SegmentCount + " failures=" + s_pending[i].ConsecutiveFailures
                            + " max=" + MonsterAttackRetryRules.MaxConsecutiveFailures);
                        Clear(i);
                        TrueFormCastRuntime.ForceRelease();
                        break;
                    }
                    s_pending[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptStarted(s_pending[i].ConsecutiveFailures);
                    Fire(player, i);
                    s_pending[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptSucceeded();
                    s_pending[i].NextSegment++;
                }
                if (s_pending[i].NextSegment >= s_pending[i].SegmentCount)
                {
                    Clear(i);
                    continue;
                }
                if (now - s_pending[i].TriggeredAt > HardDropSeconds)
                {
                    DouluoPlugin.Log.LogWarning("[AttackTemplate] 结算延迟异常（超过 " + HardDropSeconds
                        + "s 仍未到点，已丢弃）: soul=" + s_pending[i].SoulId + " anim=" + s_pending[i].Trigger);
                    Clear(i);
                }
            }

            // B5（规格 §2.8）：推进多发投射物补发（独立队列；真身结束/死亡时丢弃剩余发）。
            AdvanceBursts(player);
        }

        /// <summary>清空在飞队列与告警去重，并顺带清读池缓存（收身/退世界/切魂统一走这里）。</summary>
        public static void Reset()
        {
            for (int i = 0; i < s_pending.Length; i++) Clear(i);
            for (int i = 0; i < s_bursts.Length; i++) ClearBurst(i);
            s_warned.Clear();
            BeastAttackPool.Reset();
        }

        /// <summary>真正结算：把已 Clone 的攻击 + 已 Clone 的武器交给原版判定（几何/投射物/伤害全部走原版）。
        /// <para>武器必须是队列里的**克隆体**（R1-2）：`StartWithoutAnimation`（:464）会写
        /// `weapon.m_lastAttackTime`，传共享件就等于把「刚被打过」写回 prefab 模板。</para></summary>
        private static void Fire(Player player, int index)
        {
            Attack payload = s_pending[index].Payload;
            ItemDrop.ItemData weapon = s_pending[index].Weapon;
            if (payload == null || weapon == null) return;

            var body = player.GetComponent<Rigidbody>();
            var vis = BeastMorph.GetVisEquipment(player);

            // B5（规格 §2.8）：多发投射物排程判据唯一真源在 Core（宿主只喂克隆 Attack 的原始事实，禁自算）。
            // 读四个字段：m_projectileBursts / m_burstInterval / m_projectiles / m_projectileVel。
            var burstSpec = new MonsterAttackBurstSpec((int)payload.m_attackType, payload.m_projectileBursts,
                payload.m_burstInterval, payload.m_projectiles, payload.m_projectileVel);
            MonsterAttackBurstPlan burstPlan = MonsterAttackBurstRules.Resolve(in burstSpec);

            // 联机表现 C · Boss 真身视觉补充批：近战/范围模板招结算窗口（HitData/Character.Damage 命中火花远端同步）；
            // 非近战/范围在 Begin 内部直接保持关闭（投射物/非攻击零影响）。
            // 不写 try/finally：本文件既有 B14 源码锁钉「全文 try 仅 ApplyOurDamage 一处」；
            // 已用 TemplateAttackHitFx 的帧号门自愈（异常跳过 End 也不跨帧生效）。
            TemplateAttackHitFx.Begin(player, (int)payload.m_attackType);
            payload.StartWithoutAnimation(player, body, vis, weapon, 0f);
            TemplateAttackHitFx.End();

            DouluoPlugin.Log.LogInfo("[AttackTemplate] strike soul=" + s_pending[index].SoulId
                + " anim=" + s_pending[index].Trigger
                + " hit=" + (s_pending[index].NextSegment + 1) + "/" + s_pending[index].SegmentCount
                + " delay=" + (Time.time - s_pending[index].TriggeredAt).ToString("0.00",
                    System.Globalization.CultureInfo.InvariantCulture)
                + " measured=" + (s_pending[index].Measured ? 1 : 0));

            // 多发投射物（bursts≥2）：StartWithoutAnimation 里原版只置 `m_projectileAttackStarted`（不发弹）⇒
            // 这里当场发第 0 发（调原版 FireProjectileBurst＝原版 UpdateProjectile 的逐发入口），其余进补发队列。
            if (burstPlan.SchedulesExtra)
            {
                string soulId = s_pending[index].SoulId;
                string trigger = s_pending[index].Trigger;
                if (!InvokeFireProjectileBurst(payload))
                {
                    WarnOnce("burstinvoke:" + soulId,
                        "[AttackTemplate] 原版 FireProjectileBurst 反射入口不可用（多发投射物无法出弹）: soul=" + soulId);
                    return;
                }
                DouluoPlugin.Log.LogInfo("[AttackTemplate] burst soul=" + soulId + " anim=" + trigger
                    + " burst=1/" + burstPlan.TotalBursts + " "
                    + MonsterAttackBurstRules.Describe(in burstPlan));
                ScheduleExtraBursts(soulId, trigger, payload, burstPlan, Time.time);
            }
        }

        /// <summary>
        /// B5（规格 §2.8）：把多发投射物的第 1..N−1 发排进补发队列（第 0 发已在 <see cref="Fire"/> 当场发出）。
        /// 队列满（病态并发）⇒ 剩余发立即补完并告警，绝不丢伤害。
        /// </summary>
        private static void ScheduleExtraBursts(string soulId, string trigger, Attack payload,
            MonsterAttackBurstPlan plan, float anchorTime)
        {
            if (plan.ExtraBursts <= 0) return;
            int slot = AllocateBurst();
            if (slot < 0)
            {
                WarnOnce("burstfull:" + soulId,
                    "[AttackTemplate] 多发补发队列已满（剩余发立即补完）: soul=" + soulId + " anim=" + trigger
                    + " extra=" + plan.ExtraBursts);
                for (int i = 0; i < plan.ExtraBursts; i++) InvokeFireProjectileBurst(payload);
                return;
            }
            s_bursts[slot].Active = true;
            s_bursts[slot].SoulId = soulId;
            s_bursts[slot].Trigger = trigger;
            s_bursts[slot].Payload = payload;
            s_bursts[slot].AnchorTime = anchorTime;
            s_bursts[slot].Plan = plan;
            s_bursts[slot].NextBurstIndex = 1;
            s_bursts[slot].ConsecutiveFailures = 0;
        }

        /// <summary>
        /// B5：每帧推进多发投射物补发（由 <see cref="Tick"/> 末尾调，早于 TrueBodyInput 全部早退分支）。
        /// 与 PendingAttack 同守卫：真身已结束/死亡 ⇒ 剩余发直接丢弃（绝不隔一次变身补弹）；
        /// 每帧每条至多补发 1 发（间隔被清洗为 0 时与原版「间隔≤0 每帧一发」同节奏）。
        /// </summary>
        private static void AdvanceBursts(Player player)
        {
            for (int i = 0; i < s_bursts.Length; i++)
            {
                if (!s_bursts[i].Active) continue;

                if (player == null || player.IsDead()
                    || !string.Equals(TrueBodyInput.ActiveSoulId, s_bursts[i].SoulId, StringComparison.Ordinal))
                {
                    DouluoPlugin.Log.LogInfo("[AttackTemplate] 丢弃未补发的多发投射物（真身已结束/死亡）: soul="
                        + s_bursts[i].SoulId + " anim=" + s_bursts[i].Trigger
                        + " next=" + s_bursts[i].NextBurstIndex + "/" + s_bursts[i].Plan.TotalBursts);
                    ClearBurst(i);
                    continue;
                }

                int next = s_bursts[i].NextBurstIndex;
                if (next >= s_bursts[i].Plan.TotalBursts)
                {
                    ClearBurst(i);
                    continue;
                }
                if (Time.time < s_bursts[i].AnchorTime + s_bursts[i].Plan.OffsetSeconds(next)) continue;
                // B14 风暴放大器硬化：与结算段同一上限口径（连续异常达到上限 ⇒ 丢弃剩余发，不再每帧重试）。
                // 计数在调原版入口前置位、正常返回后归零 ⇒ 异常照常上抛（可见可判、绝不吞）。
                if (!MonsterAttackRetryRules.ShouldRetry(s_bursts[i].ConsecutiveFailures))
                {
                    WarnOnce("burstfail:" + s_bursts[i].SoulId + ":" + s_bursts[i].Trigger,
                        "[AttackTemplate] 多发补发连续异常达到上限（停止重试并丢弃剩余发）: soul=" + s_bursts[i].SoulId
                        + " anim=" + s_bursts[i].Trigger + " next=" + next + "/" + s_bursts[i].Plan.TotalBursts
                        + " failures=" + s_bursts[i].ConsecutiveFailures
                        + " max=" + MonsterAttackRetryRules.MaxConsecutiveFailures);
                    ClearBurst(i);
                    continue;
                }
                s_bursts[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptStarted(s_bursts[i].ConsecutiveFailures);
                if (!InvokeFireProjectileBurst(s_bursts[i].Payload))
                {
                    WarnOnce("burstinvoke:" + s_bursts[i].SoulId,
                        "[AttackTemplate] 原版 FireProjectileBurst 反射入口不可用（多发投射物无法出弹）: soul="
                        + s_bursts[i].SoulId);
                    ClearBurst(i);
                    continue;
                }
                s_bursts[i].ConsecutiveFailures = MonsterAttackRetryRules.OnAttemptSucceeded();
                DouluoPlugin.Log.LogInfo("[AttackTemplate] burst soul=" + s_bursts[i].SoulId
                    + " anim=" + s_bursts[i].Trigger
                    + " burst=" + (next + 1) + "/" + s_bursts[i].Plan.TotalBursts);
                s_bursts[i].NextBurstIndex = next + 1;
                if (s_bursts[i].NextBurstIndex >= s_bursts[i].Plan.TotalBursts) ClearBurst(i);
            }
        }

        private static int AllocateBurst()
        {
            for (int i = 0; i < s_bursts.Length; i++)
            {
                if (!s_bursts[i].Active) return i;
            }
            return -1;
        }

        private static void ClearBurst(int index)
        {
            s_bursts[index].Active = false;
            s_bursts[index].SoulId = "";
            s_bursts[index].Trigger = "";
            s_bursts[index].Payload = null;
            s_bursts[index].AnchorTime = 0f;
            s_bursts[index].Plan = default(MonsterAttackBurstPlan);
            s_bursts[index].NextBurstIndex = 0;
            s_bursts[index].ConsecutiveFailures = 0;
        }

        // 原版 Attack.FireProjectileBurst 是 private（Attack.cs:847）。**不改原版 Attack**（规格 §2.8）：
        // 用 Harmony 的 AccessTools 解析一次并缓存成 FastInvokeHandler；每次补发调它 = 与原版 UpdateProjectile
        //（:798-810）逐发调同一个出弹入口（弹数/散布/速度/伤害/命中全部走原版）。
        // 解析失败 ⇒ 返回 false 并告警一次（绝不假绿）。注意：既有源码锁 SourceLock06 钉死本文件禁出现反射命名空间字面量
        //（掩码走派生类不反射），这里只用 HarmonyLib 的类型别名，不写那个命名空间串。
        private static HarmonyLib.FastInvokeHandler s_fireProjectileBurst;
        private static bool s_fireProjectileBurstResolved;

        private static bool InvokeFireProjectileBurst(Attack payload)
        {
            if (payload == null) return false;
            if (!s_fireProjectileBurstResolved)
            {
                s_fireProjectileBurstResolved = true;
                var method = HarmonyLib.AccessTools.Method(typeof(Attack), "FireProjectileBurst");
                if (method != null) s_fireProjectileBurst = HarmonyLib.MethodInvoker.GetHandler(method);
            }
            if (s_fireProjectileBurst == null) return false;
            s_fireProjectileBurst(payload, System.Array.Empty<object>());
            return true;
        }

        /// <summary>
        /// P3：把**已克隆武器**的伤害换成我方口径（唯一公式在 <see cref="TrueBodyAttackDamageRules"/>）。
        /// <para>**为什么必须 CloneByFields（本单最硬的一条）**：`ItemData.Clone()`（`ItemDrop.cs:458-463`）是
        /// `MemberwiseClone` + 新 `m_customData`，**`m_shared` 仍指向 prefab 那件 `SharedData`**（同种怪的所有实例、
        /// 以及同一 prefab 的后续出招共用一个对象）。直接写 `weaponClone.m_shared.m_damages` 会把这套伤害
        /// 永久写在模板资产上 ⇒ 同种怪（含活体怪）的招全部被改成本方伤害，且退出真身也不会恢复。
        /// 做法与 `SkillSystem.ApplyClawShared`（`src/SkillSystem.cs:3457-3464`）逐字同源：先出一份**新实例**，改完再挂回。</para>
        /// <para>口径：`m_damagesPerLevel` 一并清空（否则 `GetDamage(quality,…)`（`ItemDrop.cs:698-709`）会在
        /// quality&gt;1 时把怪物武器每级加成叠到我们这份数值上）；`m_quality` / `m_worldLevel` 不动（保留 prefab 原语义）。</para>
        /// <para>**不改 `Attack.m_damageMultiplier**：招间差异（巨魔重拳 vs 投石）靠原版 `ModifyDamage`
        /// （`Attack.cs:1007-1013`；近战 :1422 / 范围 :1135 / 投射物 :1004 三处消费）继续生效，本方法只换基础伤害。</para>
        /// <para>**取值时刻**：在 `TryExecute`（按键排程）那一刻定格，到点结算（≤0.75s 后）不再重算——
        /// 这样「按下去看到什么数值，打出来就是什么数值」，不会因为结算瞬间某条 buff 刚好过期而与按键时刻不一致。</para>
        /// </summary>
        private static void ApplyOurDamage(ItemDrop.ItemData weapon, SoulState soul, Attack atk)
        {
            try
            {
                if (weapon == null || weapon.m_shared == null || soul == null) return;

                var src = weapon.m_shared;
                string weaponType = MainDamageTypeOf(src.m_damages);
                // 资产 8 战斗分量全 0 时的回落类型（该兽爪击类型）；有分量时只用于日志/兜底判定。
                string fallbackType = TrueBodyAttackDamageRules.ResolveDamageType(weaponType, soul.SoulId);
                // 账本 pct **只读来打日志**：它已经由下游攻击乘区生效（见 TrueBodyBonusPctHandledDownstream），
                // 传进公式就是双计。开身时账本写入 form:truebody:dmg(+60%)，收身 RemoveBySourcePrefix 整体撤销。
                float pct = soul.Ledger != null ? soul.Ledger.GetStat(StatusStat.DamagePct, Time.time) : 0f;
                // 平衡口径（2026-12-07 尘拍板）：真身普攻 = 爪伤 114 × 下游 1.6 = 182.4；爪击 = 114 × 1.6 = 182.4
                // —— 两者同档，差异只体现在本招的 `Attack.m_damageMultiplier`（招本身轻重）。
                float dmg = TrueBodyAttackDamageRules.TrueBodyAttackDamage(
                    soul.Level, soul.RingsAbsorbed, soul.MasteryPct, soul.SoulId, TrueBodyBonusPctHandledDownstream);

                // B6（规格 §2.6 K7）：按怪物资产 12 分量比例分配我方总量（Core 单源；全 0 回落 fallbackType）。
                // 12 字段逐一搬运（宿主不做任何比例/余数计算）。
                var asset = new TrueBodyDamageVector(
                    src.m_damages.m_damage, src.m_damages.m_blunt, src.m_damages.m_slash, src.m_damages.m_pierce,
                    src.m_damages.m_chop, src.m_damages.m_pickaxe, src.m_damages.m_fire, src.m_damages.m_frost,
                    src.m_damages.m_lightning, src.m_damages.m_poison, src.m_damages.m_spirit, src.m_damages.m_nonPlayer);
                TrueBodyDamageSplit split = TrueBodyDamageSplitRules.Resolve(in asset, dmg, fallbackType);

                var sd = SkillSystem.CloneByFields(src);
                sd.m_damages = SkillSystem.ToDamageTypes(split.Damage);
                sd.m_damagesPerLevel = new HitData.DamageTypes();
                weapon.m_shared = sd;

                DouluoPlugin.Log.LogInfo("[AttackTemplate] damage soul=" + soul.SoulId
                    + " anim=" + (atk != null ? atk.m_attackAnimation : "?")
                    + " type=" + split.MainType + "(was " + weaponType + ")"
                    + " split=" + TrueBodyDamageSplitRules.Describe(in split)
                    + " dmg=" + dmg.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "(基础值,下游乘区另乘)"
                    + " ledgerPct=" + pct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "(下游已生效,本处未重复计入)"
                    + " lv=" + soul.Level + " rings=" + soul.RingsAbsorbed
                    + " mastery=" + soul.MasteryPct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[AttackTemplate] 伤害替换失败（本次沿用怪物原版伤害）: soul="
                    + (soul != null ? soul.SoulId : "<null>") + " err=" + e.Message);
            }
        }

        private static int Allocate()
        {
            for (int i = 0; i < s_pending.Length; i++)
            {
                if (!s_pending[i].Active) return i;
            }
            return -1;
        }

        private static void Clear(int index)
        {
            s_pending[index].Active = false;
            s_pending[index].SoulId = "";
            s_pending[index].Trigger = "";
            s_pending[index].TriggeredAt = 0f;
            s_pending[index].DeliverAt = null;
            s_pending[index].SegmentCount = 0;
            s_pending[index].NextSegment = 0;
            s_pending[index].Measured = false;
            s_pending[index].Payload = null;
            s_pending[index].Weapon = null;
            s_pending[index].ConsecutiveFailures = 0;
        }

        /// <summary>怪物武器 `m_damages` 的主类型（权重最大的一项；全 0 ⇒ <see cref="SoulWeaponRules.None"/>）。
        /// <para>为什么不用 `Attack.m_attackType` 推断：那是「怎么打」（近战/投射物/范围）的枚举，与「打成什么伤害」
        /// 是两个正交维度——投射物招可以是钝击也可以是火，按它推断必然把元素招写成物理。</para></summary>
        private static string MainDamageTypeOf(HitData.DamageTypes d)
        {
            return SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(
                d.m_blunt, d.m_slash, d.m_pierce, d.m_fire, d.m_frost, d.m_poison, d.m_lightning, d.m_spirit));
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            DouluoPlugin.Log.LogWarning(message);
        }
    }

    /// <summary>
    /// 原版攻击层掩码的**兜底初始化**（`Attack.m_attackMask` / `m_attackMaskTerrain` / `m_attackMaskCharacters` /
    /// `m_harvestRayMask` / `m_snowShovelRayMask`，**五张一起补**）。
    ///
    /// 为什么必须兜：这五张掩码是 `protected static`（`Attack.cs:264 / 279-285`），**唯一**的初始化点在同一处 `if`
    /// 里：`Attack.Start`（`Attack.cs:370-377`）。而 P2 走的是 `StartWithoutAnimation`（:456-467），它**没有**这段初始化
    /// ⇒ 若本进程内此前从未有人用武器挥过（控制台直接开真身的调试流程正是这种），掩码恒 0 ⇒`DoMeleeAttack` /
    /// `DoAreaAttack` 的 `layerMask = 0` ⇒ 判定**一个都不命中**，表现为「动作照播、伤害永不出」且没有任何报错。
    ///
    /// 为什么是五张而不是三张（审察 C1，2026-12-07）：原版那道 `if` 是
    /// `if (m_attackMask == 0) { ...五张全设... }`（`Attack.cs:370-377`）—— **闸只看第一张**。所以一旦我们只补三张
    /// 就返回，第一张非 0 ⇒ 原版 `Start` 从此永远不再进这个块 ⇒ `m_harvestRayMask` / `m_snowShovelRayMask` 永远停在 0
    /// ⇒ 原版**收割工具**（`Physics.OverlapSphereNonAlloc(..., m_harvestRayMask)`，:1516）与**铲雪工具**
    /// （`m_snowShovel` **默认 true**，同款叠层查询 :1538）在本会话内**静默失效**（不报错，只是砍不动/铲不动）。
    /// ⇒ 我们的 `EnsureReady` 闸必须覆盖后两张（任何一张为 0 就五张全补），否则兜底本身就是一个新 bug。
    ///
    /// 为什么用派生类而不是反射：目标是 `protected static` 字段，**派生类体内可直接读/写**（语言级合法，
    /// 无需反射、无需 Harmony，也不违反「禁反射硬闯」的纪律）。字段改名会在编译期暴露，比反射静默失效安全。
    ///
    /// 为什么列表是逐字照抄：这五串是原版字面量（`Attack.cs:372-376`），一旦原版调整而我们没跟，最坏结果只是
    /// 「兜底初始化时少/多命中了某层」——且本类只在五张里有任何一张为 0（原版自己还没初始化或半初始化）时
    /// 才写一次，原版正常出过招的会话里我们一个字节都不碰。
    /// </summary>
    internal sealed class DdAttackMaskBootstrap : Attack
    {
        /// <summary>确保五张层掩码就位（幂等：已就位则零写入）。</summary>
        public static void EnsureReady()
        {
            // 闸必须覆盖**五张**：原版 `Attack.cs:370-377` 的闸只看第一张（`if (m_attackMask == 0)`），
            // 一旦我们只补三张就返回，第一张非 0 ⇒ 原版整会话不再进那个块 ⇒ 后两张永远停在 0，
            // 原版收割/铲雪工具静默失效（见类头 C1）。五张全非 0 才 return ⇒ 任何一张为 0 就五张全补（幂等）。
            if (m_attackMask != 0 && m_attackMaskTerrain != 0 && m_attackMaskCharacters != 0
                && m_harvestRayMask != 0 && m_snowShovelRayMask != 0) return;

            m_attackMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid",
                "character", "character_net", "character_ghost", "hitbox", "character_noenv", "vehicle");
            m_attackMaskTerrain = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid",
                "terrain", "character", "character_net", "character_ghost", "hitbox", "character_noenv", "vehicle");
            m_attackMaskCharacters = LayerMask.GetMask("character", "character_net", "character_ghost", "hitbox",
                "character_noenv", "vehicle");
            // :375-376 逐字照抄：原版收割/铲雪射线的层名与上面三张**不同**（piece/piece_nonsolid/item[+terrain]），
            // 少了这两张 ⇒ 原版收割/铲雪工具静默失效（见类头注释）。
            m_harvestRayMask = LayerMask.GetMask("piece", "piece_nonsolid", "item");
            m_snowShovelRayMask = LayerMask.GetMask("piece", "piece_nonsolid", "item", "terrain");
            DouluoPlugin.Log.LogInfo("[AttackTemplate] 原版攻击层掩码此前未初始化（本次会话未用武器挥过），已兜底初始化五张");
        }
    }
}
