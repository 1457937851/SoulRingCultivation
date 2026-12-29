using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // M4 工单 02 整改切片 R1（宿主层防黑材质工厂）：
    //  - 三级级联：克隆生物底材剥脏纹理 → ProcAssets.GetMaterial 清 _MainTex → GetGlowMaterial 终极保底；
    //  - 按 Color32 打包键常驻共享缓存，部件全部引用 sharedMaterial，绝不逐部件 new Material 泄漏；
    //  - 永远不发黑：主纹理置空令采样落入 Unity 默认纯白贴图 + 恒定微发光兜底阴影背面；
    //  - 绝不脏斑：毛皮脏纹理（_MainTex）与法线纹理（_SkinBumpMap/_BumpMap）显式剥除；
    //  - 整文件 0 catch（所有判空走早退守卫），Gate b 只降不升。
    public static class FormPartMaterial
    {
        private static readonly Dictionary<int, Material> s_cache = new Dictionary<int, Material>();
        private static readonly HashSet<int> s_failedKeys = new HashSet<int>();

        /// <summary>
        /// 取共享防黑染色材质：按 Color32 打包键缓存，首次构建路径打一条 LogInfo 说明命中层级。
        /// 三级全部失败时每个颜色键只打一次 LogWarning，绝不静默丢材质。
        /// </summary>
        public static Material Get(Material baseCreatureMat, Color tint)
        {
            Color32 c32 = (Color32)tint;
            int key = (c32.r << 24) | (c32.g << 16) | (c32.b << 8) | c32.a;
            Material cached;
            if (s_cache.TryGetValue(key, out cached) && cached != null) return cached;

            int tier;
            Material mat = BuildMaterial(baseCreatureMat, tint, out tier);
            if (mat == null)
            {
                if (s_failedKeys.Add(key))
                {
                    DouluoPlugin.Log.LogWarning("[FormMat] 三级防黑材质全部构建失败 tint key=" + key
                        + "，部件将使用引擎默认材质");
                }
                return null;
            }
            s_cache[key] = mat;
            DouluoPlugin.Log.LogInfo("[FormMat] 首次构建命中 tier=" + tier + " tint key=" + key
                + " shader=" + (mat.shader != null ? mat.shader.name : "null"));
            return mat;
        }

        // 需要时安全清理共享缓存（仅在确认无任何部件仍引用这些材质时调用，如 BeastMorph.ResetAll 清场后）。
        public static void ClearCache()
        {
            foreach (var kv in s_cache)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            s_cache.Clear();
            s_failedKeys.Clear();
        }

        private static Material BuildMaterial(Material baseCreatureMat, Color tint, out int tier)
        {
            tier = 0;

            // Tier 1（首选）：克隆生物底材并显式剥除毛皮脏纹理与法线纹理，
            // 至少 _SkinColor 或 _Color 存在一个才算成功。
            if (baseCreatureMat != null)
            {
                Material m = new Material(baseCreatureMat);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
                if (m.HasProperty("_SkinBumpMap")) m.SetTexture("_SkinBumpMap", null);
                if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", null);
                bool hasSkin = m.HasProperty("_SkinColor");
                bool hasColor = m.HasProperty("_Color");
                if (hasSkin) m.SetColor("_SkinColor", tint);
                if (hasColor) m.SetColor("_Color", tint);
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.18f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                if (m.HasProperty("_EmissionColor"))
                {
                    m.SetColor("_EmissionColor", tint * 0.14f);
                    m.EnableKeyword("_EMISSION");
                }
                if (hasSkin || hasColor)
                {
                    tier = 1;
                    return m;
                }
                // 底材不认任何染色属性：克隆无意义，销毁避免泄漏后回落 Tier 2
                UnityEngine.Object.Destroy(m);
            }

            // Tier 2（回落）：ProcAssets 自建材质并清空主纹理（采样归 Unity 默认纯白贴图）
            Material t2 = ProcAssets.GetMaterial(tint);
            if (t2 != null)
            {
                if (t2.HasProperty("_MainTex")) t2.SetTexture("_MainTex", null);
                tier = 2;
                return t2;
            }

            // Tier 3（终极保底）：发光材质（恒有 _Color/_TintColor 写入点，阴影背面不死黑）
            Material t3 = ProcAssets.GetGlowMaterial(tint);
            if (t3 != null) tier = 3;
            return t3;
        }
    }
}
