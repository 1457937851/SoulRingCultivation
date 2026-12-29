using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// m14「S03 邪骨恶灵真身剩余技能原版对齐」片 4 运行时：**原版近战演出直放**（范式 C 的近战变体）。
    ///
    /// 干了什么：真身左键「骨刺」（`S03_A03`）施放成功那一帧，把原版 `sfx_Bonemass_punch_start` 在本机
    /// 施法者位置直放一次 —— 就是原版 `bonemass_attack_punch` 的 `sharedFx.start` 那一声。
    /// 判据与名单全在 <see cref="BossMeleeSfxRules"/>（宿主只问「该不该放 / 放哪个」），本类只管「实例化 → 剥离 → 激活」。
    ///
    /// <para>
    /// <b>为什么走 staging 而不是 <c>SkillSounds.PlayPrefab</c></b>：后者会把实例上的 AudioSource 的
    /// volume/pitch 覆写成调用方给的表值（mod 自定义 wav 音效需要那个能力），而本条演出要的是**原版作者设定**
    /// （Boss 重拳的音量/远近衰减/空间化是原版调过的）。所以照 m10 吐息演出的四步走：
    /// 非激活 staging 实例化 → 剥离联网/限时/震屏组件（名单复用 `DragonBreathFxRules.CloneStrippedComponentNames`，
    /// 一份「玩家侧演出实例该剥什么」的单源）→ 定位 → 脱离 staging 激活（ZSFX 当场起播）→ 安全定时销毁。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径</b>：剥离 `ZNetView`/`ZSyncTransform` ⇒ 本实例**不建 ZDO、不广播**（与 m10 吐息演出同口径）：
    /// 音效是纯本地演出，队友端各自施放各自听（本波不新增 RPC、不新增 ZDO 键）。
    /// </para>
    ///
    /// **失败诚实**：取不到 prefab / 实例化失败 → 每个 prefab 名只喊一次日志（不静默、不刷屏），演出跳过，
    /// 技能本体行为零变化。
    /// </summary>
    internal static class DdBossMeleeSfx
    {
        /// <summary>缺失 prefab 告警去重（同名字只喊一次）。</summary>
        private static readonly HashSet<string> s_missingPrefab = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 施放成功后的原版近战起手音（未登记该 (soulId, skillId) 直接返回，零开销零副作用）。
        /// </summary>
        public static void PlayCast(Player caster, string soulId, string skillId)
        {
            if (caster == null) return;
            string prefabName = BossMeleeSfxRules.CastSfxPrefabFor(soulId, skillId);
            if (string.IsNullOrEmpty(prefabName)) return;
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null) return;
                GameObject prefab = scene.GetPrefab(prefabName);
                if (prefab == null)
                {
                    if (s_missingPrefab.Add(prefabName) && DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[BossMeleeSfx] 本版本取不到 prefab: " + prefabName + "（本片演出跳过）");
                    }
                    return;
                }

                // ① 非激活 staging：挂起 Awake/OnEnable（剥离才安全、激活才起播）
                GameObject staging = new GameObject("dd_boss_melee_sfx_staging");
                staging.SetActive(false);
                try
                {
                    GameObject go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                    if (go == null)
                    {
                        // 禁静默（m14 微补 S7）：实例化返回 null 属可观测失败，必须留痕
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[BossMeleeSfx] Instantiate 返回 null，本次演出跳过：" + prefabName);
                        }
                        return;
                    }
                    go.name = "dd_boss_melee_" + prefabName;

                    // ② 剥离联网/限时/震屏（名单单源，非龙专属；staging 非激活 ⇒ DestroyImmediate 安全）
                    StripPlayerSideComponents(go);

                    // ③ 定位到施法者胸口（音源随施法者，不跟随移动——与原版一次性攻击音一致）
                    go.transform.position = caster.transform.position + Vector3.up * 1.2f;

                    // ④ 脱离 staging = 激活：ZSFX 当场起播，粒子（若有）playOnAwake 同步
                    go.transform.SetParent(null, true);
                    ZNetDestroyUtil.ScheduleDestroy(go, BossMeleeSfxRules.SfxLifetimeSeconds);
                }
                finally
                {
                    // 绝不泄漏 staging（子物件已在 ④ 脱离，销毁父节点不会连带带走演出实例）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }
            catch (Exception e)
            {
                // 禁静默：演出失败必须留痕（技能本体不受影响）
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BossMeleeSfx] 原版近战演出生成失败 (" + prefabName + "): " + e.Message);
                }
            }
        }

        /// <summary>剥离名单消费点：只按类型名（单源 `DragonBreathFxRules.CloneStrippedComponentNames`）逐个子物件同步销毁。</summary>
        private static void StripPlayerSideComponents(GameObject go)
        {
            if (go == null) return;
            var comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (!DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }
    }
}
