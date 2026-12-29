using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 BA4 · 池路径剥 m_spawnOnHit（规格 v1.1 §2.2.5 · K-B10 · 取证 C.3）
    //
    // 目标：原版 `Projectile.Setup(Character owner, Vector3 velocity, float hitNoise, HitData hitData,
    //       ItemDrop.ItemData item, ItemDrop.ItemData ammo)`（反编译 `Projectile.cs:408`）挂 **Prefix**。
    //   · 必须在原版 Setup 之前剥：原版 `Projectile.Setup` 会读 `m_spawnOnHit` 决定是否把伤害清零
    //     （`m_spawnOnHit != null && m_onlySpawnedProjectilesDealDamage ⇒ m_damage.Modify(0f)`，反编译
    //     `Projectile.cs:438`；本批白名单弹体该字段实测=0，但先剥仍是对的口径，与机制位 `DdQueenSpit`
    //     的剥离时机一致）。
    //   · 剥掉的是「命中时原地生成生成物」整条链：`SeekerQueen_projectile_spit` 原版每发 30% 概率孵出
    //     **敌对** SeekerBrood（`maxSpawned=30`）⇒ 池路径（左键轮播）不剥就会刷敌对怪。
    //
    // ★三门控（单源在 Core `BossPoolStripRules.ShouldStripOnHit`，宿主不另写判据）：
    //   ① `owner == Player.m_localPlayer`（原版怪物/队友/远端弹体不碰）；
    //   ② `TrueBodyInput.IsActive`（非真身期一概不碰）；
    //   ③ 弹体 prefab 名 ∈ Core 白名单 `BossPoolStripWhitelist`（BA4 首批 `SeekerQueen_projectile_spit`；
    //      B17 投掷补第 2 条 `trollsnow_throw_projectile`；去 `(Clone)` 后 Ordinal 相等）。
    //   ★兽侧 B17 同样走这套三门控：兽真身与 Boss 真身共用同一个 `TrueBodyInput.IsActive` 判据
    //     （`TrueBodyInput.cs` 的「兽/Boss 30 只」真身窗口 ∨ 映射非空），owner 也是本地玩家本体 ⇒ 无需另写判据。
    //   白名单字面量禁在宿主出现（只认 Core 常量，禁散写）。
    //
    // ★多端口径（禁加跨端逻辑）：原版 `Projectile.FixedUpdate` 首行 `IsOwner` 门 ⇒ 只有 Owner 端跑命中
    //   判定与生成物；Owner = 本地玩家（本 Prefix 只在 owner==本地玩家时出手）⇒ Owner 端剥即够，远端
    //   各端收到的是已无 `m_spawnOnHit` 行为的弹体（原版同步链照旧，零新增 RPC）。
    //
    // ★与现役机制位的关系：`DdQueenSpit`（QueenSpitRuntime）自己实例化同一 prefab 并已剥一次
    //   （`proj.m_spawnOnHit = null` 后再 `Setup`）；本 Prefix 命中时再置 null 幂等，不改其任何行为。
    //   槽5 机制位随 BA5 谓词退役后，池路径（左键轮播）与 `dd_bossmechanic cast` 调试旁路都受本 Prefix 保护。
    //
    // 零 try/catch（Gate b catch 计数零新增）；零数值/零数据/零 RPC；不改原版 prefab 资产。
    // ============================================================================================

    /// <summary>
    /// `Projectile.Setup` 六参重载的 Prefix：本地玩家真身期、弹体名在剥离白名单内 ⇒ 原版 Setup 之前把
    /// `__instance.m_spawnOnHit` 置 null（剥掉命中生成链）。
    /// </summary>
    [HarmonyPatch(typeof(Projectile), "Setup", new Type[]
    {
        typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)
    })]
    public static class PatchBossPoolStripSpawnOnHit
    {
        private static void Prefix(Projectile __instance, Character owner)
        {
            if (__instance == null || owner == null) return;

            string prefabName = __instance.gameObject != null ? __instance.gameObject.name : "";
            // 三门控单源判定在 Core（本地玩家 ∧ 真身激活 ∧ 弹体名∈BossPoolStripWhitelist）。
            if (!BossPoolStripRules.ShouldStripOnHit(owner == Player.m_localPlayer, TrueBodyInput.IsActive, prefabName)) return;

            // 原版 Setup 之前剥干净：`m_spawnOnHit = null` ⇒ 命中不再生成 SeekerBrood（也规避 Setup 的伤害清零门）。
            // 幂等：机制位 DdQueenSpit 已剥过的实例再置 null 无副作用。
            __instance.m_spawnOnHit = null;
        }
    }
}
