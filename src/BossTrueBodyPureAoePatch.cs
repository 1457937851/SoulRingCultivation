using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身重做 · BA10 r6 裁决 §2 修② · S07 裂隙/火墙「纯 Aoe 载体」补一次 Aoe.Setup
    // （裁决真源 `.scratch/mp-boss-truebody/adjudication-ba10-r6.md` §2.2~§2.5；拍板
    //   `decision-supplement-n1n2.md`「修②接管漏拍板」2026-12-19 尘：修）
    //
    // 根因（反编译 `SpawnAbility.cs:129` `Spawn()` 结构事实）：`SpawnAbility.Spawn` 每轮 Instantiate 载体后只有两处
    //   Setup 机会 —— `if (component2) SetupProjectile(component2, targetPosition)`（仅载体有 Projectile）与
    //   `SetupAoe(gameObject.GetComponent<Character>(), spawnPoint)`（内部要求 `m_aoePrefab != null && owner != null`）。
    //   `Fader_Fissure_AOE` / `Fader_WallOfFire_AOE` 是**纯 Aoe**（根组件 `Transform/Aoe/[CamShaker|SphereCollider]/ZNetView`，
    //   无 Projectile、无 Character）⇒ 两处都不进 ⇒ 原版**从不调 `Aoe.Setup`** ⇒ BA3 挂的 `Aoe.Setup` Postfix
    //   （`src/BeastGroundslamAoePatch.cs` `PatchBeastGroundslamAoe`）永不触发 ⇒ 两条载体吃原版固定伤害。
    //
    // 本修法（不改原版逻辑、不动原版 prefab 资产、不改 BA3 文件、零 transpiler）：
    //   ① `SpawnAbility.Setup` **Prefix**（不是 Postfix）记下「owner == 本地玩家」的生成器实例（守卫①唯一来源，
    //      不反射私有 `m_owner`）。★为何必须 Prefix：反编译 `SpawnAbility.cs:117-122`——`Setup` 方法体 :121
    //      **体内同步** `StartCoroutine("Spawn")` ⇒ Spawn kickoff（本文件 ② 的挂点）嵌套在 Setup 方法体之前就跑了
    //      ⇒ 「Spawn 补丁先、Setup 补丁后」，Postfix 登记恒晚一步 ⇒ `IsLocalPlayerAbility` 恒 false ⇒ 从不外包
    //      （＝r7 端内 0 条 `[GroundslamAoe]` 的根因，裁决 `adjudication-aoe-timing.md` §1）。Prefix 在方法体前跑、
    //      `owner` 是公开形参直接拿到；void Prefix 不跳原方法体；`m_spawnOnAwake` 路径（Awake 直接 StartCoroutine、
    //      从不 Setup）⇒ 未登记 ⇒ 不外包（fail-closed）。
    //   ② `SpawnAbility.Spawn` Postfix（私有迭代器方法；由 `StartCoroutine("Spawn")` 经原生脚本调用回调托管入口
    //      （`MonoBehaviour.StartCoroutineManaged` → 原生 icall，见 `adjudication-aoe-timing.md` §2），托管入口必经
    //      Harmony detour）
    //      只对「本地玩家自己放的生成器 ∧ `m_spawnPrefab` 里至少有一个 BA3 名单载体」把原版返回的迭代器外包一层
    //      （其余原版迭代器原样返回，零行为变化）；
    //   ③ 外包层每推进一步（＝原版循环的一轮：Instantiate → … → `SetupAoe(null)` 空转 → yield）立刻差分
    //      `Aoe.Instances` 里**本轮新出现**的实例（必是这台生成器刚 Instantiate 的），对满足 Core 窄门
    //      `BeastGroundslamAoeRules.ShouldInjectAoeSetup(本地玩家, TrueBodyInput.IsActive, 载体名)` 的实例
    //      补调一次 `aoe.Setup(Player.m_localPlayer, Vector3.zero, -1f, null, null, null)`（参数与原版其它
    //      Aoe 载体被调时一字不差，反编译 `SpawnAbility.SetupAoe`）⇒ 落 BA3 既有 `Aoe.Setup` Postfix ⇒
    //      `ShouldRewriteAoe` 接管（伤害改写仍只由 BA3 那一处做，本文件不碰任何伤害数值）。
    //
    // ★窄门（停手线，Core 单源 `ShouldInjectAoeSetup`）：三守卫任一不成立一律不补 —— 怪物自放（守卫①假）、
    //   非真身期（守卫②假）、非名单载体（守卫③假）⇒ 原版行为一字不改。
    // ★挂点为什么是 `Spawn` 的迭代器外包、而不是 `SpawnAbility.SetupAoe`：后者是私有辅助方法，Mono JIT 可能把它
    //   内联进迭代器 `MoveNext` ⇒ Harmony 补丁可能永不被调（离线不可证、端内才暴露）；`Spawn` 由 Unity 反射调用，
    //   必然经过补丁入口。
    // ★为什么不按坐标/名字在场景里找载体：外包层拿到的「本轮新出现 Aoe」由我们自己这台生成器这一轮
    //   Instantiate，归属无歧义，不会误碰场上的怪物自放载体。
    // ★零 try/catch（Gate b catch 计数零新增）；零数值/零数据/零 RPC；不改原版 prefab 资产。
    // ============================================================================================

    /// <summary>
    /// 守卫①来源：`SpawnAbility.Setup(Character owner, …)` **Prefix** 记下「owner == 本地玩家」的生成器实例。
    /// <para>★为何是 Prefix（不是 Postfix）：反编译 `SpawnAbility.cs:117-122`：`Setup` 方法体 :121 同步
    /// `StartCoroutine("Spawn")` ⇒ Spawn kickoff Postfix 先于 Setup Postfix 执行 ⇒ Postfix 登记恒晚一步
    /// （`IsLocalPlayerAbility` 恒 false、从不外包＝r7 端内 0 注入根因，裁决 `adjudication-aoe-timing.md` §1）。</para>
    /// </summary>
    [HarmonyPatch(typeof(SpawnAbility), "Setup", new Type[]
    {
        typeof(Character), typeof(Vector3), typeof(float), typeof(HitData), typeof(ItemDrop.ItemData), typeof(ItemDrop.ItemData)
    })]
    public static class PatchSpawnAbilityOwnerTrack
    {
        private static readonly HashSet<SpawnAbility> s_localPlayerAbilities = new HashSet<SpawnAbility>();

        /// <summary>该生成器是否由本地玩家 `Setup`（守卫①）。未登记／已销毁 ⇒ false（fail-closed）。</summary>
        internal static bool IsLocalPlayerAbility(SpawnAbility ability)
        {
            return ability != null && s_localPlayerAbilities.Contains(ability);
        }

        // ★时序硬约束（adjudication-aoe-timing §1/§3.2）：必须 Prefix——Setup 方法体内 :121 同步
        // StartCoroutine("Spawn")，Spawn kickoff Postfix 嵌套在 Setup 方法体里先跑；Postfix 太晚（r7 实测 0 注入）。
        // 若将来反编译复核发现 Setup 不再体内同步 StartCoroutine，按新事实同步本注释与本签名（tests 有 M6 锁）。
        private static void Prefix(SpawnAbility __instance, Character owner)
        {
            if (__instance == null) return;
            // 清掉已销毁实例（UnityEngine.Object 的 == 重载对已销毁对象返回 null 语义）。
            s_localPlayerAbilities.RemoveWhere(a => a == null);
            if (owner != null && owner == Player.m_localPlayer)
            {
                s_localPlayerAbilities.Add(__instance);
            }
            else
            {
                s_localPlayerAbilities.Remove(__instance);
            }
        }
    }

    /// <summary>
    /// `SpawnAbility.Spawn` 迭代器外包：只在「本地玩家自己放的生成器 ∧ 生成物名单含 BA3 接管载体」时外包，
    /// 每轮 `MoveNext` 后给「本轮新出现的接管载体」补一次 `Aoe.Setup`（落 BA3 既有 Postfix）。
    /// </summary>
    [HarmonyPatch(typeof(SpawnAbility), "Spawn")]
    public static class PatchSpawnAbilityPureAoeSetup
    {
        private static void Postfix(SpawnAbility __instance, ref IEnumerator __result)
        {
            if (__instance == null || __result == null) return;
            // 守卫①（本地玩家放的生成器）＋ 名单前置筛（生成物名单里至少一个 BA3 接管载体）；其余原版迭代器原样返回。
            if (!PatchSpawnAbilityOwnerTrack.IsLocalPlayerAbility(__instance)) return;
            if (!SpawnsTakeoverCarrier(__instance)) return;
            __result = new PureAoeSetupInjector(__instance, __result);
        }

        /// <summary>生成物名单里是否至少有一个 BA3 接管载体（Core 单源 `MatchesTakeoverCarrier`；宿主零名单字面量）。</summary>
        private static bool SpawnsTakeoverCarrier(SpawnAbility ability)
        {
            GameObject[] prefabs = ability.m_spawnPrefab;
            if (prefabs == null) return false;
            for (int i = 0; i < prefabs.Length; i++)
            {
                GameObject prefab = prefabs[i];
                if (prefab != null && BeastGroundslamAoeRules.MatchesTakeoverCarrier(prefab.name)) return true;
            }
            return false;
        }

        /// <summary>
        /// 迭代器外包：`Current`/`Reset`/`Dispose` 全转发原版迭代器（Unity 协程调度语义不变），
        /// 只在每轮 `MoveNext` 之后给「本轮新出现的接管载体」补一次 `Aoe.Setup`。
        /// </summary>
        private sealed class PureAoeSetupInjector : IEnumerator, IDisposable
        {
            private readonly SpawnAbility m_ability;
            private readonly IEnumerator m_inner;
            private readonly HashSet<Aoe> m_before = new HashSet<Aoe>();
            private readonly HashSet<Aoe> m_injected = new HashSet<Aoe>();

            internal PureAoeSetupInjector(SpawnAbility ability, IEnumerator inner)
            {
                m_ability = ability;
                m_inner = inner;
            }

            public object Current => m_inner.Current;

            public bool MoveNext()
            {
                SnapshotBefore();
                bool more = m_inner.MoveNext();
                InjectNewlySpawned();
                return more;
            }

            public void Reset()
            {
                m_inner.Reset();
            }

            public void Dispose()
            {
                if (m_inner is IDisposable disposable) disposable.Dispose();
            }

            private void SnapshotBefore()
            {
                m_before.Clear();
                List<IMonoUpdater> live = Aoe.Instances;
                for (int i = 0; i < live.Count; i++)
                {
                    Aoe aoe = live[i] as Aoe;
                    if (aoe != null) m_before.Add(aoe);
                }
            }

            private void InjectNewlySpawned()
            {
                bool ownerIsLocalPlayer = PatchSpawnAbilityOwnerTrack.IsLocalPlayerAbility(m_ability);
                List<IMonoUpdater> live = Aoe.Instances;
                for (int i = 0; i < live.Count; i++)
                {
                    Aoe aoe = live[i] as Aoe;
                    if (aoe == null || m_before.Contains(aoe) || m_injected.Contains(aoe)) continue;
                    GameObject go = aoe.gameObject;
                    if (go == null) continue;
                    string carrierName = go.name;
                    // 窄门三守卫单源在 Core（本地玩家 ∧ 真身激活 ∧ 载体名∈名单）；任一假 ⇒ 原版一字不动。
                    if (!BeastGroundslamAoeRules.ShouldInjectAoeSetup(ownerIsLocalPlayer, TrueBodyInput.IsActive, carrierName)) continue;
                    m_injected.Add(aoe);
                    // 参数与原版 `SpawnAbility.SetupAoe` 调 `Aoe.Setup` 一字不差 ⇒ 落 BA3 既有 Aoe.Setup Postfix。
                    aoe.Setup(Player.m_localPlayer, Vector3.zero, -1f, null, null, null);
                }
            }
        }
    }
}
