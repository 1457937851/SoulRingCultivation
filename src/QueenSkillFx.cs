using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // S06 蜂后真身技能的原版演出直放（m14-s06-queen，范式 C）。
    //
    // 三个消费者（全部只**借 prefab 资产**，不改原版资产、不新增资产）：
    //   ① 闪烁：`SeekerQueen_projectile_teleport` 的血雾 PS 群 —— 起终点各一团（`SpawnTeleportBurst`）；
    //   ② 穿刺地面：`fx_QueenPierceGround` —— 4 组地面穿刺 + 双段屏震（`SpawnPierceGround`）；
    //   ③ 共用底座：`SpawnProto`（非激活暂存实例化 → 摘自毁计时器 → 激活 → 定时递归销毁）。
    //
    // 与 `FaderEntranceFx` 的 `SpawnStaged` 同一套纪律（本文件是它的**极简同族实现**，不抽取公共基类：
    // 那边带火球时长/屏震钳位/嵌套网络面等专属逻辑，泛化会把 m13 已回归的代码改成「多一个开关」）：
    //   * **非激活暂存实例化**：挂起 Awake/OnEnable ⇒ 激活前可以安全摘组件；
    //   * **摘 `TimedDestruction`**：它只会到点自毁、且销毁走根级 `ZNetScene.Destroy`，留着会抢跑我们自己的
    //     清理（与原版的唯一冲突点）；寿命由调用方按 Core 常量接管；
    //   * **根 ZNetView 保留**（仅在 prefab 有时）：`Awake` 建 ZDO ⇒ 原版同步链按同步距离把演出复制给队友，
    //     零新增 RPC。`fx_QueenPierceGround` 取证 root 有 ZNetView（persistent=0）、
    //     `SeekerQueen_projectile_teleport` 同样有 ⇒ 双端可见；
    //   * **`TeleportAbility` 必须摘**（仅传送载体）：反编译 `TeleportAbility.cs:13` 的 `Setup` 才会瞬移，
    //     不调 Setup 本不会动——但留着它等于把「一个能把 owner 挪 200m 的组件」挂在场景里给未来的调用方，
    //     属于可避免的风险面，故实例化后一律 `DestroyImmediate`；
    //   * 销毁一律 `ZNetDestroyUtil.ScheduleDestroyTree`（递归清 ZDO），禁裸 `Object.Destroy` / `ZNetScene.Destroy`。
    //
    // **为什么不复用「剥离名单」（CloneStrippedComponentNames 那套）**：三道差异各自都是本文件的成立前提 ——
    //   ① 那份名单按虚影/克隆体口径把 **ZNetView 一并剥掉**（克隆体不进 ZDO），而这里必须**保留根 ZNetView**
    //      （双端可见的唯一途径）；直接套名单会让队友看不见任何演出；
    //   ② 名单还会剥 **CamShaker**，而 `fx_QueenPierceGround` 的双段震屏**刻意保留**（原版这一招的手感，
    //      机制档 ShakeStrength 因此留 0 防两处各震一次）；套名单 = 丢掉原版震屏；
    //   ③ 名单没有「剥 TeleportAbility」这一项（那是传送载体独有的能力面，见下）。
    // 所以本文件只做三件最小剥离：TimedDestruction（防抢跑自毁）+ TeleportAbility（传送载体）+ 递归销毁托管。
    // 等价结论：与 `FaderEntranceFx.SpawnStaged` 同纪律、不同名单，两边都不得互抄。
    //
    // 失败诚实：取件失败（prefab 改名/移除）= 一条去重告警 + 返回 null，**不影响机制本体**
    // （位移与伤害已各自结算；演出缺失只是观感降级，不静默吞异常也不抛）。
    // ============================================================================================

    /// <summary>蜂后真身技能的原版演出直放（范式 C，纯本地调度，零新 RPC / 零新 ZDO 键）。</summary>
    public static class QueenSkillFx
    {
        // 告警去重（同一 prefab 缺一次就够；逐发重试失败时不刷屏）
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 传送演出一团（`SeekerQueen_projectile_teleport` 的血雾 PS 群，摘掉 `TeleportAbility` 后只当视觉用）。
        /// 起终点各调一次；寿命取 <see cref="QueenSkillRules.BlinkFxLifetimeSeconds"/>（载体无 TimedDestruction）。
        /// </summary>
        public static GameObject SpawnTeleportBurst(Vector3 position)
        {
            return SpawnProto(QueenSkillRules.BlinkFxPrefab, position, QueenSkillRules.BlinkFxLifetimeSeconds, true);
        }

        /// <summary>
        /// 穿刺地面演出（`fx_QueenPierceGround`：4 组穿刺 PS + ZSFX×4 + **双 CamShaker**（0/+0.2s，各 strength1/range50））。
        /// 屏震**刻意保留**：它是原版这一招的手感（两段震屏），机制档里的 ShakeStrength 因此留 0，防两处各震一次。
        /// 寿命取 `QueenSkillRules.PierceFxLifetimeSeconds`（= prefab 自带 TimedDestruction.timeout 3s，我们接管）。
        /// </summary>
        public static GameObject SpawnPierceGround(Vector3 position)
        {
            return SpawnProto(QueenSkillRules.PierceFxPrefab, position, QueenSkillRules.PierceFxLifetimeSeconds, false);
        }

        /// <summary>
        /// 原版 fx prefab 直放内核（见文件头纪律）。返回 null = 取件失败或组件缺失（已告警），调用方不必处理。
        /// </summary>
        /// <param name="prefabName">原版 prefab 名（只允许来自 Core 常量）。</param>
        /// <param name="position">落点（世界坐标；不做贴地，原版 fx 自带高度偏移）。</param>
        /// <param name="lifetimeSeconds">存活时长（秒；≤0 时回落到 1s 防零寿命秒删）。</param>
        /// <param name="stripTeleportAbility">是否摘掉 `TeleportAbility`（只有传送载体需要）。</param>
        public static GameObject SpawnProto(string prefabName, Vector3 position, float lifetimeSeconds,
            bool stripTeleportAbility)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                WarnOnce("empty-name", "prefab 名为空，演出未生成");
                return null;
            }
            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，演出未生成：" + prefabName);
                return null;
            }
            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab == null)
            {
                WarnOnce("prefab-" + prefabName, "原版 fx prefab 取件失败（资源改名/移除？）：" + prefabName + " —— 本发演出降级为无");
                return null;
            }

            GameObject staging = new GameObject("dd_queen_fx_staging");
            staging.SetActive(false);
            try
            {
                var go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (go == null)
                {
                    WarnOnce("instantiate-null", "Instantiate 返回 null，演出未生成：" + prefabName);
                    return null;
                }
                go.transform.position = position;
                go.transform.rotation = prefab.transform.rotation;

                // 摘自毁计时器（原版到点会抢跑销毁，寿命改由我们接管）
                StripSelfTimers(go);
                if (stripTeleportAbility) StripTeleportAbilities(go);

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO ⇒ 队友可见）
                go.transform.SetParent(null, true);

                float lifetime = lifetimeSeconds > 0f ? lifetimeSeconds : 1f;
                ZNetDestroyUtil.ScheduleDestroyTree(go, lifetime);
                return go;
            }
            catch (Exception e)
            {
                // 不静默：Instantiate/激活任一步抛异常都要进日志（Gate b 的空 catch 棘轮也要求 logged）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[QueenFx] 演出生成异常（" + prefabName + "）：" + e.Message);
                return null;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>摘掉层级内全部 `TimedDestruction`（自毁改由 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/> 接管）。</summary>
        private static void StripSelfTimers(GameObject go)
        {
            TimedDestruction[] timers = go.GetComponentsInChildren<TimedDestruction>(true);
            for (int i = 0; i < timers.Length; i++)
            {
                if (timers[i] == null) continue;
                UnityEngine.Object.DestroyImmediate(timers[i]);
            }
        }

        /// <summary>
        /// 摘掉层级内全部 `TeleportAbility`（原版 Anchored 传送行为：`Setup` 时把 owner 拽到 200m 内随机锚点）。
        /// 我们只借它所在的 prefab 当视觉，绝不能留下这个能力面。
        /// </summary>
        private static void StripTeleportAbilities(GameObject go)
        {
            TeleportAbility[] abilities = go.GetComponentsInChildren<TeleportAbility>(true);
            for (int i = 0; i < abilities.Length; i++)
            {
                if (abilities[i] == null) continue;
                UnityEngine.Object.DestroyImmediate(abilities[i]);
            }
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[QueenFx] " + message);
        }
    }
}
