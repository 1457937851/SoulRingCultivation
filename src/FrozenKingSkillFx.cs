using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // S08 冰霜之王真身技能的原版演出直放（m16，范式 C）。
    //
    // 消费者（全部只**借 prefab 资产**：不改原版资产、不新增资产、零新 RPC）：
    //   ① 自身范围招（旋风 / 拳震 / 乱舞 / 冲撞）：`SpawnPierceArea`——按 Core 档里的 fx 名 + 寿命直放；
    //   ② 冰刺雨起手：`SpawnCast`——`fx_frozenking_spikerain_summoning`；
    //   ③ 左键「锁链砸击」（走 CSV 计划的招）：`PlayCastFx`——按 `soulId|skillId` 查
    //      <see cref="FrozenKingSkillRules.CastFxFor"/> 后直放（与 `DdBossMeleeSfx` 同一坐标轴）。
    //
    // 纪律与 `QueenSkillFx` / `FaderEntranceFx.SpawnStaged` **同族**（本文件是第三份极简实现，
    // 不抽公共基类：那边带 TeleportAbility 剥离、火球时长钳位等专属逻辑，泛化会把已回归的代码改成「多一个开关」）：
    //   * 非激活暂存实例化（挂起 Awake/OnEnable ⇒ 激活前可安全摘组件）；
    //   * **摘 `TimedDestruction`**（原版到点自毁会抢跑我们自己的清理；寿命改由 Core 档 + 本文件接管）；
    //   * **根 ZNetView 保留**（prefab 有时）：`Awake` 建 ZDO ⇒ 原版同步链把演出复制给队友，零新增 RPC；
    //   * **`CamShaker` 刻意保留**（取证：chain_ground_impact_1 2.3/30、punch_aoe 3/50、chain_rush 2/30、
     //     spin 1/50）——那是原版这一招的打击感；机制档因此一律 `ShakeStrength = ShakeNone`，防两处各震一次；
    //   * 销毁一律 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/>（递归清 ZDO），禁裸 `Object.Destroy`。
    //
    // **不取的资产（取证结论，禁「顺手加回来」）**：`fx_frozenking_chainwhirl` 只在 loadedasset
    // （被引用但未注册进 ZNetScene，`GetPrefab` 取不到）⇒ 旋风的演出用 `fx_frozenking_spin`（znetscene）；
    // `fx_frozenking_chain_fury`（attach 型）未进取证资产表 ⇒ 乱舞用 `fx_frozenking_chain_fury_ascending`。
    //
    // 失败诚实：取件失败（prefab 改名/移除）= 一条去重告警 + 返回 null，**不影响机制本体**
    // （伤害/召唤已各自结算；演出缺失只是观感降级，不静默吞异常也不抛）。
    // ============================================================================================

    /// <summary>冰霜之王真身技能的原版演出直放（范式 C，纯本地调度）。</summary>
    public static class FrozenKingSkillFx
    {
        /// <summary>告警去重（同一 prefab 缺一次就够；逐发重试失败时不刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 自身范围招的演出（旋风 / 拳震 / 乱舞 / 冲撞）：名字与寿命全部来自 Core 档
        /// （<see cref="BossPierceAreaProfile.FxPrefab"/> / <see cref="BossPierceAreaProfile.FxLifetimeSeconds"/>）。
        /// </summary>
        public static GameObject SpawnPierceArea(BossPierceAreaProfile profile, Vector3 position, Vector3 faceDirection)
        {
            if (!profile.Enabled || string.IsNullOrEmpty(profile.FxPrefab)) return null;
            return SpawnProto(profile.FxPrefab, position, profile.FxLifetimeSeconds, RotationFor(faceDirection));
        }

        /// <summary>
        /// 施法起手 / 命中演出（按 Core 表命名，不做任何推算）：用于左键砸击与冰刺雨起手。
        /// 返回 null = 未登记演出 / 取件失败（已告警或零开销早退），调用方不必处理。
        /// </summary>
        public static GameObject SpawnCast(string prefabName, Vector3 position, float lifetimeSeconds)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;
            return SpawnProto(prefabName, position, lifetimeSeconds, null);
        }

        /// <summary>
        /// 左键「锁链砸击」这类**走 CSV 计划**的招：查 Core 的 `soulId|skillId` 演出表后直放。
        /// 未登记 ⇒ **零开销早退**（不建 GameObject、不写日志 —— 旧行为）；
        /// 登记了但取件失败 ⇒ 一条去重告警（演出降级，伤害照常）。
        /// </summary>
        public static void PlayCastFx(Player player, string soulId, string skillId)
        {
            if (player == null) return;
            FrozenKingCastFxProfile profile = FrozenKingSkillRules.CastFxFor(soulId, skillId);
            if (!profile.Enabled) return;
            Vector3 forward = DdHorizontalAim.Flatten(player.transform.forward, Vector3.forward);
            Vector3 pos = player.transform.position
                          + Vector3.up * profile.HeightMeters
                          + forward * profile.ForwardOffsetMeters;
            SpawnProto(profile.FxPrefab, pos, profile.LifetimeSeconds, RotationFor(forward));
        }

        /// <summary>
        /// 原版 fx prefab 直放内核（见文件头纪律）。返回 null = 取件失败/组件缺失（已告警）。
        /// </summary>
        /// <param name="prefabName">原版 prefab 名（只允许来自 Core 常量/档）。</param>
        /// <param name="position">落点（世界坐标；不做贴地，原版 fx 自带高度偏移）。</param>
        /// <param name="lifetimeSeconds">存活时长（秒；≤0 时回落 1s 防零寿命秒删）。</param>
        public static GameObject SpawnProto(string prefabName, Vector3 position, float lifetimeSeconds,
            Quaternion? rotation)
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

            GameObject staging = new GameObject("dd_frozenking_fx_staging");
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
                // 朝向必须在**激活之前**写好：激活即建 ZDO，之后再改 transform 会与 ZSyncTransform 抢一次同步帧
                // （S06 那套没有朝向需求，本族 fx 是面向前方的锁链/冰环，需要显式朝向）。
                go.transform.rotation = rotation ?? prefab.transform.rotation;

                StripSelfTimers(go);

                // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO ⇒ 队友可见）
                go.transform.SetParent(null, true);

                float lifetime = lifetimeSeconds > 0f ? lifetimeSeconds : 1f;
                ZNetDestroyUtil.ScheduleDestroyTree(go, lifetime);
                return go;
            }
            catch (Exception e)
            {
                // 不静默：Instantiate/激活任一步抛异常都要进日志（Gate b 的空 catch 棘轮也要求 logged）
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[FrozenKingFx] 演出生成异常（" + prefabName + "）：" + e.Message);
                return null;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走已激活的实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 演出朝向（原版这些 fx 都是面向前方的锁链/冰环，不带朝向会固定朝 +Z）。
        /// 返回 null = 朝向退化（交回 prefab 自带旋转），绝不掷 NaN 四元数。
        /// </summary>
        private static Quaternion? RotationFor(Vector3 faceDirection)
        {
            if (faceDirection.sqrMagnitude <= 1e-6f) return null;
            return Quaternion.LookRotation(faceDirection, Vector3.up);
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

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[FrozenKingFx] " + message);
        }
    }
}
