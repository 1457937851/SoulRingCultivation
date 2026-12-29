using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// B 波 B1（尘 2026-12-07 拍板 #1/#2）：矿/石特攻 `empower.terrain_mult` 的**纯规则面**（零 Unity）。
    ///
    /// 三件规则 + 一个决策入口：
    ///   ① <see cref="Sanitize"/>：值域单源 [1, 3]（NaN/±Inf/≤0 ⇒ 1；&gt;3 ⇒ 3）——`SkillEmpowerRules.Resolve`
    ///      的消毒、G13 元数据值域、lint 范围红三处读同一对常量，禁任何一处另写字面量；
    ///   ② <see cref="ClassIsRock"/>：本乘区**只认岩/矿两类**（`MineRock5` = <see cref="SkillTerrainMask.RockBig"/>、
    ///      `MineRock` = <see cref="SkillTerrainMask.Rock"/>），与 `SkillTargetProvider.DamageTerrain` 的分派同口径；
    ///      树 / 原木 / 可破坏物一律不乘（T3）；
    ///   ③ <see cref="Resolve"/>：单条窗口态的地形倍率（任一前置不成立 ⇒ 1 = 关）；
    ///   ④ <see cref="ConsumeForTerrainHit"/>：宿主一次地形命中的**唯一决策入口**（快照 → 判定 → 扣次 → 出一个倍率）。
    ///
    /// <para>
    /// **为什么扣次在 Core 而不在宿主**：扣次本身是纯账本操作（`SkillEmpowerRuntime.TryConsume`），零 Unity 依赖；
    /// 放进 Core 才能在 xUnit 里真跑「纯次数窗连打 4 次地形命中必须解除」——这是本片最硬的行为承诺：
    /// `W15_A01b` 是纯次数窗（`window_type=count, window_count=3, window_time=0`），**不扣次就在挖矿场景永久挂窗，
    /// 等于白送常驻双倍**（规格 §1.3「扣次裁决」）。宿主（`src/TerrainBonusPatch.cs`）只留 Unity 侧的门
    /// （作用域 / W15 震碎标志 / 攻击者 / 镐分量）与 `hit.m_damage.Modify`。
    /// </para>
    ///
    /// <para>
    /// **扣次口径**（与 <see cref="SkillEmpowerRuntime.CollectCarryHits"/> 同一条纪律，不另写第二份扣次实现）：
    /// · 逐条扣：每条**合格且倍率 &gt; 1** 的窗口各扣 1 次。不做「只扣赢家」的优化——否则另一条纯次数窗的
    ///   次数永远不减，又变成「永久挂着白送」（与上面同一条铁律）；
    /// · 倍率**不复合**：本击最终乘区 = 各合格窗口倍率的**最大值**。`MaxTerrainMult = 3` 是**单键**上限，
    ///   若两条 ×2 的定义复合就会打出 ×4，绕过上限语义；
    /// · 倍率 = 1 的窗口（未声明 / 就写 1）**既不参与乘区也不扣次**：它这一下没出力，扣了就是白扣。
    /// </para>
    ///
    /// <para>
    /// **已知边界（登记不修，规格 §1.3 末）**：同一次挥击若既命中岩矿又命中怪物，两侧各扣 1 次
    /// （本处 + `Character.Damage` 的赋能钩子）。镐击同时命中岩与怪的场景罕见；若端内发现双扣频繁，
    /// 再加 `(ownerId, skillId, Time.frameCount)` 单帧去重，不在这里预埋。
    /// </para>
    /// </summary>
    public static class TerrainBonusRules
    {
        /// <summary>
        /// 倍率下限 = 1（= 关闭）。本键语义是「对岩/矿的**额外**乘区」：1 = 逐位旧行为，绝不小于 1 去削伤害
        /// （0 / 负数 / NaN 一律消毒成 1，不是「无伤害」）。
        /// </summary>
        public const float MinTerrainMult = 1f;

        /// <summary>
        /// 倍率上限 = 3（尘拍板 #1）。<see cref="Sanitize"/> 钳制、G13 控件元数据值域、lint 范围红三处读本常量。
        /// 为什么有帽：矿脉一击即碎时 ×2 本来就没意义，强度只在「需要多镐的节点」有感；无帽时一条写 100 的定义
        /// 等于「一击必碎 + 掉落爆量」，作者意图几乎不可能是这个（超界由 lint 红提示，运行时钳而不置脏）。
        /// </summary>
        public const float MaxTerrainMult = 3f;

        /// <summary>
        /// 地形命中的快照缓冲（主线程单次命中期间复用；<see cref="SkillEmpowerRuntime.SnapshotActive"/> 每次先 Clear）。
        /// 与 `CombatPatches.s_carry` **分开**：一次挥击可能同帧先后碰岩与怪（两个钩子各走一遍），共用缓冲会互相踩。
        /// </summary>
        private static readonly List<SkillEmpowerState> s_scratch =
            new List<SkillEmpowerState>(SkillEmpowerRuntime.MaxStatesPerOwner);

        /// <summary>
        /// 值域消毒（**单源**）：NaN / ±Inf / ≤0 ⇒ <see cref="MinTerrainMult"/>；&gt;3 ⇒ <see cref="MaxTerrainMult"/>；
        /// 其余原样（含 1..3 之间的小数）。
        /// 刻意**不置脏**（与 `SkillEmpowerRules.Resolve` 对 `hit_radius` 的处理同一条）：倍率写坏不该让整条赋能不能武装，
        /// 它只决定「这一下多重」，不是窗口契约。
        /// </summary>
        public static float Sanitize(float requested)
        {
            if (float.IsNaN(requested) || float.IsInfinity(requested) || requested <= 0f) return MinTerrainMult;
            if (requested > MaxTerrainMult) return MaxTerrainMult;
            if (requested < MinTerrainMult) return MinTerrainMult;
            return requested;
        }

        /// <summary>
        /// 该**单一类别**是否属于「岩/矿」（T2/T3 的类别门）。
        /// 只认 <see cref="SkillTerrainMask.RockBig"/> 与 <see cref="SkillTerrainMask.Rock"/> 两个单值：
        /// 掩码组合（<see cref="SkillTerrainMask.All"/>）与 0 一律 false —— 入参在本链上永远是「一个具体目标属于哪一类」，
        /// 组合掩码进来只可能是调用方写错，方向保守（不乘、不扣次）比误乘安全。
        /// </summary>
        public static bool ClassIsRock(SkillTerrainMask category)
        {
            return category == SkillTerrainMask.RockBig || category == SkillTerrainMask.Rock;
        }

        /// <summary>
        /// 单条窗口态在这一击上的地形倍率（<see cref="MinTerrainMult"/> = 不参与）。
        /// 四条前置**顺序即安全门**，任一不成立立即返回 1：
        /// ① 窗口已武装；② 武器过滤合格（`WeaponQualifies` 的结果由调用方给，判定单源仍在 `SkillWeaponFilterRules.Match`）；
        /// ③ 这一击带镐分量（`hit.m_damage.m_pickaxe &gt; 0`，斧头砍石头走不过去 = T5）；④ 目标是岩/矿（T3）。
        /// 末了一步再消毒（防御：手工构造的 state 可能绕过 `SkillEmpowerRules.Resolve`，NaN 漏进来会毁掉 `HitData`）。
        /// </summary>
        public static float Resolve(SkillEmpowerState state, bool weaponQualified, float pickaxeComponent, SkillTerrainMask category)
        {
            if (!state.Armed) return MinTerrainMult;
            if (!weaponQualified) return MinTerrainMult;
            if (!(pickaxeComponent > 0f)) return MinTerrainMult;
            if (!ClassIsRock(category)) return MinTerrainMult;
            float mult = Sanitize(state.TerrainMult);
            return mult > MinTerrainMult ? mult : MinTerrainMult;
        }

        /// <summary>
        /// 宿主一次地形命中的**唯一决策入口**：返回这一击应乘的倍率（<see cref="MinTerrainMult"/> = 不动伤害），
        /// <paramref name="consumedCount"/> = 本次被扣次的窗口条数（诊断/HUD 用，不参与算术）。
        ///
        /// 步骤：前置（镐分量 &gt; 0、类别是岩/矿，省掉一次快照）→ <see cref="SkillEmpowerRuntime.SnapshotActive"/>
        /// → 逐条 `WeaponQualifies` + <see cref="Resolve"/> → 倍率 &gt; 1 的**逐条扣次**（
        /// <see cref="SkillEmpowerRuntime.TryConsume"/>，全仓唯一限定调用点）→ 返回最大值。
        ///
        /// 契约：<paramref name="ownerId"/> 用攻击者的 `GetInstanceID()`（与赋能账本键同口径）；
        /// <paramref name="now"/> 为 `Time.time`；<paramref name="attackSkillType"/> = `(int)hit.m_skill`；
        /// <paramref name="itemType"/> = 手持武器的 `ItemDrop.ItemData.ItemType`（无武器 = 0，只喂 hands 门）。
        /// 时钟脏（NaN）时 `SnapshotActive` 判不活跃 ⇒ 返回 1（方向保守，不续命不扣次）。
        /// </summary>
        public static float ConsumeForTerrainHit(
            int ownerId, float now, int attackSkillType, int itemType, float pickaxeComponent,
            SkillTerrainMask category, out int consumedCount,
            List<SkillEmpowerState> exhausted = null)
        {
            consumedCount = 0;
            if (exhausted != null) exhausted.Clear();
            if (!(pickaxeComponent > 0f)) return MinTerrainMult;
            if (!ClassIsRock(category)) return MinTerrainMult;

            int active = SkillEmpowerRuntime.SnapshotActive(ownerId, now, s_scratch);
            if (active <= 0) return MinTerrainMult;

            float best = MinTerrainMult;
            for (int i = 0; i < s_scratch.Count; i++)
            {
                SkillEmpowerState st = s_scratch[i];
                bool qualified = SkillEmpowerRules.WeaponQualifies(st.WeaponFilter, attackSkillType, itemType);
                float mult = Resolve(st, qualified, pickaxeComponent, category);
                if (mult <= MinTerrainMult) continue;   // 没出力 ⇒ 不扣次（否则白扣）
                if (mult > best) best = mult;

                SkillEmpowerState used;
                if (SkillEmpowerRuntime.TryConsume(ownerId, st.SkillId, now, out used))
                {
                    consumedCount++;
                    // 纯次数型赋能次数耗尽（尘拍板）：把扣前快照交给宿主写完整 CD（不在 Core 写 CD）。
                    if (exhausted != null && SkillEmpowerRules.IsFinalCountConsume(used)) exhausted.Add(used);
                }
            }

            s_scratch.Clear();   // 不攥着状态快照（含计划引用）不放（与 CollectCarryHits 同一条）
            return best;
        }
    }
}
