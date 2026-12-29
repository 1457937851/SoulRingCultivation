using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // m14 片 3：S02 古树长老真身「践踏 / 召根」两处**原版演出**的生成链（范式 C）。
    // （咆哮原在此处有 PlayRoar，m14 S02 合入 main 时已按合并协调搬入通用
    //   BossRoarRules 技能行表 + BossRoarRuntime.PlaySkillRow，本文件只留践踏/召根。）
    //
    // 模板 = m10 `DdDragonBreathFx`（`src/SoulSkillFx.cs` 内，四步走：非激活 staging 实例化 → 剥离联网/
    // 限时/震屏 → 定位 → 脱离 staging 激活 → `ZNetDestroyUtil.ScheduleDestroy` 收尾）。**这里刻意复制一份
    // 生成链而不是泛化 m10**：m10 是端内已回归的冻结试点，泛化要改它的实例方法；本文件与它只共用
    // **剥离名单**（`ElderSkillFxRules.ShouldStripComponent` → 转发 `DragonBreathFxRules`，单源），
    // 生成链本身各自独立（与 m11/m12「路径 A 复制驱动」同一批裁决口径）。谁改了那四步顺序，m10 的
    // `DragonBreathFxRulesTests` 与 m14 的 `ElderRealUnitWiringLockTests` 会分别红 —— 两侧都不许偷偷漂移。
    //
    // 两条演出与门控（判据全部在 Core `ElderSkillFxRules`，本文件不自己拼条件）：
    //   · 践踏 `PlayStomp`：原版 `vfx_gdking_stomp` + `sfx_gdking_footstep` + `sfx_gdking_rock_destroyed`
    //   · 召根 `PlaySpawnRoots`：原版 `sfx_gdking_spawn`（在真单位生成点播一次）
    //   · 咆哮（已搬出）：`S02|S02_A07 → sfx_gdking_scream` 行在通用 `BossRoarRules`，播放走
    //     `BossRoarRuntime.PlaySkillRow` → `DdVanillaFxClone.SpawnAt`（staged 克隆 + 三级回落 + 剥联网/限时/震屏）
    //     ⇒ 与践踏/召根音同为**仅本机**；原 PlayRoar 走 SkillSounds.PlayPrefab 不剥 ZNetView 的
    //     「队友可能可闻」差异随删除消失（见 §8.5 合并协调回填）。
    //
    // 红线：只实例化原版 prefab，不改原版资产（每份实例各自的组件剥离与定位）；零新 RPC；零新持久 ZDO 键
    // （`ZNetView`/`ZSyncTransform` 在激活前就被剥掉 ⇒ 演出实例不建 ZDO）；到期统一走
    // `ZNetDestroyUtil.ScheduleDestroy`，绝不裸 `Destroy`。
    // ============================================================================================

    /// <summary>
    /// S02 古树长老原版演出的克隆生成链（践踏视觉 + 三段音效）。门控在
    /// <see cref="ElderSkillFxRules"/>；本类只负责「取件 → 剥离 → 定位 → 激活 → 定时收尾」，
    /// 取不到 prefab 时**诚实告警一次**（同名字只喊一次）并跳过本段演出，其余观感零变化。
    /// </summary>
    internal static class DdElderSkillFx
    {
        // 缺失 prefab 告警去重（照 SkillPrimitiveComponents / DdDragonBreathFx 的 s_missingVanillaPrefab 口径）
        private static readonly HashSet<string> s_missingPrefab = new HashSet<string>(StringComparer.Ordinal);

        // 践踏演出节流状态（判据单源在 ElderSkillFxRules.IsStompCooldownElapsed；初值 -inf ⇒ 首帧必演）
        private static float s_lastStompAt = float.NegativeInfinity;

        /// <summary>
        /// 践踏演出（视觉 + 两段音效），锚点 = 施法者脚下地面。调用点必须已过
        /// <see cref="ElderSkillFxRules.ShouldPlayStomp"/>。
        /// </summary>
        public static void PlayStomp(Player caster)
        {
            if (caster == null) return;
            // 节流：原版 stomp 是 5 秒一招的独立攻击，真身左键却是 0.9s CD 的轻击 ⇒ 不加间隔会「每次平A都震地」。
            // 判据与间隔单源在 Core（IsStompCooldownElapsed / StompPresentationIntervalSeconds），此处只存状态。
            if (!ElderSkillFxRules.IsStompCooldownElapsed(Time.time - s_lastStompAt)) return;
            s_lastStompAt = Time.time;
            Vector3 feet = caster.transform.position + Vector3.up * ElderSkillFxRules.StompAnchorUpMeters;
            SpawnAt(ElderSkillFxRules.StompVfxPrefab, feet, ElderSkillFxRules.StompVfxLifetimeSeconds);
            SpawnAt(ElderSkillFxRules.StompSfxPrefab, feet, ElderSkillFxRules.SfxLifetimeSeconds);
            SpawnAt(ElderSkillFxRules.StompRockSfxPrefab, feet, ElderSkillFxRules.SfxLifetimeSeconds);
        }

        /// <summary>
        /// 召根起手音效（原版 `gd_king_rootspawn` 的 start），锚点 = 真单位生成中心（贴地 +0.2）。
        /// 调用点必须已过 <see cref="ElderSkillFxRules.ShouldPlaySpawnRoots"/>。
        /// </summary>
        public static void PlaySpawnRoots(Vector3 center)
        {
            Vector3 point = center + Vector3.up * ElderSkillFxRules.RootSpawnAnchorUpMeters;
            SpawnAt(ElderSkillFxRules.RootSpawnSfxPrefab, point, ElderSkillFxRules.SfxLifetimeSeconds);
        }

        /// <summary>
        /// 「非激活 staging 实例化 → 剥离 → 定位 → 脱离 staging 激活」四步走；一个 prefab 一份实例，
        /// 存活 <paramref name="lifetimeSeconds"/> 秒后由统一安全销毁收尾。
        /// </summary>
        private static void SpawnAt(string prefabName, Vector3 pos, float lifetimeSeconds)
        {
            if (string.IsNullOrEmpty(prefabName)) return;
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null) return;

                // 取件两条路（**与 SkillSounds.PlayPrefab 对称**，三审 G2）：① ZNetScene 注册表直取；
                // ② 未注册但已随场景加载的 prefab（`m_prefabs` 线性回落）。为什么必须两条：取证档里
                // gdking 系 fx/sfx 有一部分只以「被引用但未注册」形式存在（`boss-carrier-forensics.md` §〇.1
                // 的 10 个载体即此类），只走一条会让整段演出**静默消失**。
                // ②仍取不到才告警一次并跳过。（咆哮已改走通用 DdVanillaFxClone.SpawnAt 三级回落，口径一致。）
                GameObject prefab = null;
                try { prefab = scene.GetPrefab(prefabName); } catch { prefab = null; }
                if (prefab == null && scene.m_prefabs != null)
                {
                    for (int i = 0; i < scene.m_prefabs.Count; i++)
                    {
                        GameObject g = scene.m_prefabs[i];
                        if (g != null && g.name == prefabName) { prefab = g; break; }
                    }
                }
                if (prefab == null)
                {
                    if (s_missingPrefab.Add(prefabName) && DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[ElderSkillFx] 本版本取不到 prefab: " + prefabName + "（本段演出跳过）");
                    }
                    return;
                }

                // ① 非激活 staging：挂起 Awake/OnEnable，剥离才有意义（激活前组件必须物理不存在）
                GameObject staging = new GameObject("dd_elderskillfx_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                    if (go == null) return;
                    go.name = "dd_elderskillfx_" + prefabName;

                    // ② 剥离联网/限时/震屏组件（名单单源 ElderSkillFxRules → m10；staging 非激活 ⇒ DestroyImmediate 安全）
                    StripCloneComponents(go);

                    // ③ 定位：原版 fx 的粒子是 World 空间，激活那一刻的坐标就是发射原点
                    go.transform.position = pos;
                    go.transform.rotation = Quaternion.identity;

                    // ④ 脱离 staging 的那一刻 activeInHierarchy 变真 ⇒ Awake / ZSFX 起播 / 粒子 playOnAwake 同时生效
                    go.transform.SetParent(null, true);
                    // 存活秒数到期走统一安全销毁（无 ZNetView 时即普通 Destroy；有 ZDO 也不会留僵尸）
                    ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);
                }
                finally
                {
                    // 绝不泄漏 staging（子物件已在 ④ 脱离，销毁父节点不会连带带走演出实例）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[ElderSkillFx] prefab '" + prefabName + "' 生成失败: " + e.Message);
                }
            }
        }

        /// <summary>
        /// 剥离名单消费点：只按类型名逐个子物件同步销毁（名单单源在 <see cref="ElderSkillFxRules.ShouldStripComponent"/>，
        /// 转发 m10 <c>DragonBreathFxRules</c>）。**触发面必须是 `MonoBehaviour`**——`ZNetView`/`ZSyncTransform`
        /// 都是 MonoBehaviour 子类，`TimedDestruction`/`CamShaker` 同理，用 Component 收会连 ParticleSystem 一起扫。
        /// </summary>
        private static void StripCloneComponents(GameObject go)
        {
            if (go == null) return;
            var comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (!ElderSkillFxRules.ShouldStripComponent(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }
    }
}
