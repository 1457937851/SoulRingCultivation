using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 原版资产取件（三级回落）+ 演出克隆（范式 C「非激活 staging → 剥离 → 定位 → 激活」）。
    ///
    /// <para>
    /// <b>为什么要三级回落</b>：本仓取证档案（<c>E:/tools/dd-backlog/boss-carrier-forensics.md</c>）实证
    /// 有一类原版资产**被 prefab 引用但不在 `ZNetScene` 注册表里**（如 S05 新星吼声
    /// <c>fx_goblinking_vo_nova</c>，属「已加载资产」）——只走 <c>ZNetScene.GetPrefab</c> 会漏。
    /// 三级顺序：① <c>ZNetScene.GetPrefab</c>（名字哈希表，绝大多数 fx/投射物走这条）→
    /// ② <c>ZNetScene.m_prefabs</c> 线性扫（个别资源只在列表里）→
    /// ③ <c>Resources.FindObjectsOfTypeAll&lt;GameObject&gt;</c> 里找**资产对象**（<c>scene.IsValid()==false</c>，
    /// 排除场景活实例）。命中即缓存，一次施放只扫一次。
    /// </para>
    ///
    /// <para>
    /// <b>为什么剥离</b>：原版 fx 根上常带 <c>ZNetView</c>（联网）/ <c>TimedDestruction</c>（限时自毁）/
    /// <c>CamShaker</c>（震屏）。玩家侧演出要的是「看得见、听得到、不建 ZDO、不震屏」——
    /// 剥离名单**不另抄一份**，直接用 <see cref="DragonBreathFxRules.ShouldStripComponent"/> 的既有单源
    /// （与 <c>SkillProjectiles.CloneRenderers</c> 同口径）。
    /// </para>
    ///
    /// <para>
    /// <b>与 m10 吐息那套的关系（如实）</b>：<c>DdDragonBreathFx.SpawnStaged</c> 是同一范式的**第一棒**，
    /// 那份实现留在 <c>SoulSkillFx.cs</c> 里私有且已端内回归过；本文件是第二份拷贝（照 m12「路径 A：复制不泛化」
    /// 的既有裁决，不动已验证代码）。两份实现若将来分叉，以本文件为准再统一收敛（记债在案）。
    /// </para>
    /// </summary>
    internal static class VanillaAssetLookup
    {
        private static readonly Dictionary<string, GameObject> s_cache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_reported = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>按名字取原版 prefab（三级回落 + 缓存）；全落空返回 null 并只告警一次（不静默）。</summary>
        public static GameObject Resolve(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;
            GameObject cached;
            if (s_cache.TryGetValue(prefabName, out cached) && cached != null) return cached;

            GameObject found = null;
            ZNetScene scene = ZNetScene.instance;

            // ① 注册表（名字哈希表）
            if (scene != null)
            {
                try { found = scene.GetPrefab(prefabName); }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaAsset] GetPrefab 异常 " + prefabName + ": " + e.Message);
                    found = null;
                }
            }

            // ② m_prefabs 列表（GetPrefab 走哈希表，个别资源只在列表里）
            if (found == null && scene != null && scene.m_prefabs != null)
            {
                List<GameObject> prefabs = scene.m_prefabs;
                for (int i = 0; i < prefabs.Count; i++)
                {
                    GameObject g = prefabs[i];
                    if (g != null && string.Equals(g.name, prefabName, StringComparison.Ordinal)) { found = g; break; }
                }
            }

            // ③ 已加载资产全扫（「被引用但未注册」那一类，见类头）
            if (found == null)
            {
                GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
                for (int i = 0; i < all.Length; i++)
                {
                    GameObject g = all[i];
                    if (g == null) continue;
                    if (!string.Equals(g.name, prefabName, StringComparison.Ordinal)) continue;
                    if (g.scene.IsValid()) continue;   // 场景活实例不算资产（避免抓到同名运行时物体）
                    found = g;
                    break;
                }
            }

            if (found != null)
            {
                s_cache[prefabName] = found;
                return found;
            }
            if (s_reported.Add(prefabName) && DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[VanillaAsset] 本版本取不到 prefab: " + prefabName + "（该演出跳过，其余行为零变化）");
            }
            return null;
        }
    }

    /// <summary>
    /// 原版演出 fx 的「非激活 staging 实例化 → 剥离 → 定位 → 激活」四步走（范式 C 通用版）。
    /// 一个 prefab 一份实例，存活到 <c>lifetimeSeconds</c> 后由统一安全销毁收尾。
    /// </summary>
    internal static class DdVanillaFxClone
    {
        /// <summary>
        /// 在 <paramref name="position"/> 生成一份原版 fx（已剥联网/限时/震屏）。取件失败/异常都只告警一次，
        /// **不抛**——演出失败不该把施法本身拖挂（伤害与载体在前面已经完成）。
        /// </summary>
        public static void SpawnAt(string prefabName, Vector3 position, Quaternion rotation, float lifetimeSeconds)
        {
            if (string.IsNullOrEmpty(prefabName)) return;
            try
            {
                GameObject prefab = VanillaAssetLookup.Resolve(prefabName);
                if (prefab == null) return;

                // ① 非激活 staging：挂起 Awake/OnEnable，剥离才有意义（激活前组件必须物理不存在）
                GameObject staging = new GameObject("dd_vanilla_fx_staging");
                staging.SetActive(false);
                try
                {
                    GameObject go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                    if (go == null) return;
                    go.name = "dd_vanilla_fx_" + prefabName;

                    // ② 剥离联网/限时/震屏（名单单源 DragonBreathFxRules；staging 非激活 ⇒ DestroyImmediate 安全）
                    StripComponents(go);

                    // ③ 定位
                    go.transform.position = position;
                    go.transform.rotation = rotation;

                    // ④ 脱离 staging = 激活（粒子 playOnAwake / ZSFX 起播同时生效）
                    go.transform.SetParent(null, true);
                    // 无 ZNetView 的本地演出走 ScheduleDestroy（有 ZDO 也不会留僵尸）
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
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[VanillaFx] prefab '" + prefabName + "' 生成失败: " + e.Message);
            }
        }

        /// <summary>剥离名单消费点：只按类型名（单源 <see cref="DragonBreathFxRules.ShouldStripComponent"/>）逐个同步销毁。</summary>
        private static void StripComponents(GameObject go)
        {
            if (go == null) return;
            MonoBehaviour[] comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                MonoBehaviour c = comps[i];
                if (c == null) continue;
                if (!DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }
    }
}
