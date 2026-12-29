using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // B 波 B1（尘 2026-12-07 拍板 #1/#2）：矿/石特攻 `empower.terrain_mult` 的**宿主唯一落点**。
    //
    // 为什么必须挂在这里（地形对象不走 `Character.Damage`）：
    //   赋能命中钩子 `PatchCombatEmpowerHit` 挂 `Character.Damage`（`src/CombatPatches.cs`），而
    //   `MineRock5` / `MineRock` / `Destructible` / `TreeBase` 都不经过它 ⇒ 赋能窗口对地形**零影响**（GR-N3）。
    //   原版地形伤害链的两个攻击端入口是 `MineRock5.Damage(HitData)`（`MineRock5.cs:280`）与
    //   `MineRock.Damage(HitData)`（`MineRock.cs:103`）——它们把 `hit` 原样 `InvokeRPC` 过网，
    //   所以在这里改 `hit.m_damage` 会随序列化一起到房主端结算（客机倍伤也生效）。
    //
    // 为什么只挂 `Damage` 前缀（**禁**再挂 `DamageArea` / `RPC_Hit`）：
    //   倍率一旦在两处各乘一次就是 ×4（规格 §1.8 双计风险）。本文件只有两个 Harmony 补丁类、
    //   都只是 `Damage` 前缀；`hit.m_damage.Modify(mult)` 是原版自带的**整分量**乘法
    //   （`HitData.cs:349`：damage/blunt/slash/pierce/chop/pickaxe/fire/frost/lightning/poison/spirit/nonPlayer 全乘）。
    //
    // 判定链（顺序即安全门，宿主只做 Unity 侧的门，纯规则全在 `TerrainBonusRules`）：
    //   ① `SkillHitScope.IsActive` 早退 —— 技能自己的伤害（含 `break_terrain` 载荷）不得被自己的窗口再乘一次；
    //   ② `WorldHookRuntime.IsW15Shattering` 早退 —— W15 震碎那一次 5000 点地形伤害同样不乘（T6）；
    //   ③ 攻击者必须是本地玩家（赋能账本是纯本地态，远端玩家的命中不消耗本机账本）；
    //   ④ 这一击必须带镐分量（`hit.m_damage.m_pickaxe > 0`）—— 斧头砍石 / 空手敲石一律过不去（T5）；
    //   ⑤ 交给 `TerrainBonusRules.ConsumeForTerrainHit`：快照 → 类别门（只认岩/矿）→ 武器过滤 → **逐条扣次**
    //      （`SkillEmpowerRuntime.TryConsume` 的唯一限定调用点）→ 返回本击倍率；
    //   ⑥ 倍率 > 1 才 `Modify`（= 1 时一个字节都不动 = 逐位旧行为）。
    //
    // 已知边界（登记不修，规格 §1.3 末）：同一次挥击若既命中岩矿又命中怪物，两侧各扣 1 次
    // （本处 + `Character.Damage` 的赋能钩子）。镐击同时碰岩与怪的场景罕见，端内如频繁再加单帧去重。

    /// <summary>两个前缀共用的薄接线（Unity 门 + 一次调用 + 一处 `Modify`）。</summary>
    internal static class TerrainBonusHook
    {
        /// <summary>本击被扣到 0 次的纯次数型赋能快照（主线程单发复用；ConsumeForTerrainHit 每次先 Clear）。</summary>
        private static readonly List<SkillEmpowerState> s_exhausted =
            new List<SkillEmpowerState>(SkillEmpowerRuntime.MaxStatesPerOwner);

        internal static void Apply(HitData hit, SkillTerrainMask category)
        {
            try
            {
                if (hit == null) return;

                // ① 防递归/防自乘：技能主动伤害（`ExecutePayloads` 内所有伤害）都在这个作用域里。
                //    注意本行只有在 `SkillTargetProvider.DamageTerrain` 也包了 `SkillHitScope.Enter()` 之后
                //    才真的拦得住 `break_terrain` 路径（B1 落点 0，审察 M11）。
                if (SkillHitScope.IsActive) return;

                // ② W15 震碎（纯破土 5000 点）不参与特攻：它本来就是「破土工具」不是「镐击」。
                if (WorldHookRuntime.IsW15Shattering) return;

                // ③ 只算本地玩家打出去的击。
                var attacker = hit.GetAttacker() as Player;
                if (attacker == null || attacker != Player.m_localPlayer) return;

                // ④ 镐分量门：斧头/空手砍岩走不过去（赋能过滤再挡一层武器种类）。
                float pickaxeComponent = hit.m_damage.m_pickaxe;
                if (!(pickaxeComponent > 0f)) return;

                // itemType 只喂 hands 门（Any 时零影响），取当前手持武器——与 `PatchCombatEmpowerHit` 同口径。
                var currentWeapon = attacker.GetCurrentWeapon();
                int itemType = (currentWeapon != null && currentWeapon.m_shared != null)
                    ? (int)currentWeapon.m_shared.m_itemType : 0;

                int consumed;
                float mult = TerrainBonusRules.ConsumeForTerrainHit(
                    attacker.GetInstanceID(), Time.time, (int)hit.m_skill, itemType, pickaxeComponent, category,
                    out consumed, s_exhausted);

                // 赋能·纯次数型（尘拍板）：次数用完那一刻写完整 CD（非最后一下不写）。
                for (int i = 0; i < s_exhausted.Count; i++)
                {
                    SoulState soul = SoulState.Local ?? SoulState.Ensure(attacker);
                    if (SkillSystem.ApplyEmpowerExhaustCooldown(soul, s_exhausted[i].Order, s_exhausted[i].SkillId))
                        soul.Save();
                }
                s_exhausted.Clear();

                if (mult > TerrainBonusRules.MinTerrainMult)
                {
                    // ⑤ 整分量乘法（原版自带）：one-shot，不碰其余字段（toolTier/技能等级等由原版链路负责）。
                    hit.m_damage.Modify(mult);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Terrain] bonus failed: " + e.Message);
            }
        }
    }

    /// <summary>
    /// 矿脉（`MineRock5`：铜/铁/银/黑曜石等成片矿脉）——类别 = <see cref="SkillTerrainMask.RockBig"/>，
    /// 与 `SkillTargetProvider.DamageTerrain` 的分派同口径（同一条类别 → 同一个掩码位）。
    /// </summary>
    [HarmonyPatch(typeof(MineRock5), "Damage")]
    public static class PatchTerrainBonusMineRock5
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(HitData hit)
        {
            TerrainBonusHook.Apply(hit, SkillTerrainMask.RockBig);
        }
    }

    /// <summary>
    /// 单体石/黑曜石（`MineRock`）——类别 = <see cref="SkillTerrainMask.Rock"/>（同口径第二位）。
    /// </summary>
    [HarmonyPatch(typeof(MineRock), "Damage")]
    public static class PatchTerrainBonusMineRock
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(HitData hit)
        {
            TerrainBonusHook.Apply(hit, SkillTerrainMask.Rock);
        }
    }
}
