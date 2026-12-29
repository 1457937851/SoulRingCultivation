using System;
using UnityEngine;

namespace DouluoDalu
{
    // 武魂祭坛中心模型：Valheim 原版「守护石」(guard_stone) 的蓝化克隆（2026-12-24 尘拍板）。
    // 只取原版 prefab 的 LOD0 网格 + 材质构造视觉（不实例化 prefab 子树 ⇒ 不带 Ward/领域逻辑/灯光/粒子/原版 PlayerBase 领域球），
    // 并在网格节点上照抄原版同款 MeshCollider 做祭坛交互碰撞（2026-12-25 尘拍板：sharedMesh=原版守护石网格、凸包(convex=true)、非 trigger；
    // 复核原版 guard_stone prefab 资源：它的 MeshCollider 字段是 m_Convex=True 凸包，不是非凸 ⇒ 凸包才是真正的「守护石同款」）；
    // 材质一律 new Material(原材质) 克隆后再调蓝，**绝不改共享/原材质**（否则世界其它守护石也会一起变色）。
    // 彩色贴图只生成一份静态缓存（去色按平均亮度归一化后乘蓝基色）；贴图不可读则退回落 _Color 蓝乘并告警一次。
    // 取件失败/异常只告警（调用方降级为仅环塔），保证不崩、不抛。
    internal static class AltarGuardstoneVisual
    {
        // 蓝化石身贴图缓存（进程级共用一份；只读共享，不随单个祭坛销毁）
        private static Texture2D s_blueStoneTexture;
        private static Texture2D s_blueStoneSource;
        private static bool s_textureFallbackLogged;
        private static bool s_meshMissingLogged;
        private static bool s_materialMissingLogged;

        /// <summary>
        /// 在 <paramref name="parent"/> 下构建蓝化守护石视觉子物体（名字 = <see cref="AltarRingTowerRules.GuardstoneObjectName"/>）。
        /// 返回 true = 已接上原版守护石模型；false = 取件/构建失败（已打告警，调用方保持仅环塔）。
        /// </summary>
        public static bool TryBuild(Transform parent, int layer)
        {
            if (parent == null) return false;
            try
            {
                GameObject prefab = VanillaAssetLookup.Resolve(AltarRingTowerRules.GuardstonePrefabName);
                if (prefab == null) return false; // 取件失败已由 VanillaAssetLookup 告警（去重一次）

                MeshFilter sourceFilter = null;
                MeshRenderer sourceRenderer = null;
                MeshFilter[] filters = prefab.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter f = filters[i];
                    if (f == null || f.sharedMesh == null) continue;
                    MeshRenderer r = f.GetComponent<MeshRenderer>();
                    if (r == null) continue;
                    sourceFilter = f;
                    sourceRenderer = r;
                    break;
                }
                if (sourceFilter == null || sourceRenderer == null)
                {
                    if (!s_meshMissingLogged)
                    {
                        s_meshMissingLogged = true;
                        DouluoPlugin.Log.LogWarning("[Altar] guardstone prefab 无可用 MeshFilter/MeshRenderer（"
                            + AltarRingTowerRules.GuardstonePrefabName + "），降级为仅环塔");
                    }
                    return false;
                }

                Material[] sourceMaterials = sourceRenderer.sharedMaterials;
                if (sourceMaterials == null || sourceMaterials.Length == 0)
                {
                    if (!s_materialMissingLogged)
                    {
                        s_materialMissingLogged = true;
                        DouluoPlugin.Log.LogWarning("[Altar] guardstone prefab 无材质（"
                            + AltarRingTowerRules.GuardstonePrefabName + "），降级为仅环塔");
                    }
                    return false;
                }

                Mesh mesh = sourceFilter.sharedMesh;

                // 世界尺寸口径：网格节点到 prefab 根的 localScale 逐级相乘（guard_stone/new/default = 0.6），
                // 与包围盒一起把模型底端抬到 y=0（网格最低点略负 ≈ -0.0024m）。
                Vector3 scale = Vector3.one;
                for (Transform t = sourceFilter.transform; t != null; t = t.parent)
                {
                    scale = Vector3.Scale(scale, t.localScale);
                    if (t == prefab.transform) break;
                }
                float baseLift = -mesh.bounds.min.y * scale.y;

                var go = new GameObject(AltarRingTowerRules.GuardstoneObjectName);
                go.layer = layer;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(0f, baseLift, 0f);
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = scale;

                MeshFilter filter = go.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh; // 共享原版网格资产（只读，不复制）

                MeshRenderer renderer = go.AddComponent<MeshRenderer>();

                // 交互碰撞（2026-12-25 尘拍板）：照抄原版 guard_stone/new/default 节点上的 MeshCollider——
                // 同一个共享网格（sharedMesh = 原版守护石网格，只读）、非 trigger；本节点 localScale 已 = 0.6（同原版）
                // ⇒ 碰撞大小/形状与原版守护石一致。
                // 凸包口径（2026-12-25 复核原版 prefab 资源）：vanilla guard_stone 的 MeshCollider 字段是 m_Convex=True（凸包），
                // 不是非凸 ⇒ 这里也 convex=true 才是「守护石同款」；凸包 MeshCollider 还能被原版放置流程正常处理
                // （Player.UpdatePlacementGhost 落位循环只跳过非凸 MeshCollider、CheckPlacementGhostVSPlayers 同理、
                // TestGhostClipping 的 Physics.ComputePenetration 也不支持非凸网格）⇒ 自建祭坛直接用这块凸包碰撞
                // （见 JotunnItems.EnsureAltarPiece：移除 clone 自带 Collider、保留本凸包）。
                // 不抄原版 guard_stone/PlayerBase 的 SphereCollider(r=20)（那是守护领域触发球，与祭坛无关）。
                // 轮询不到碰撞时（降级路径）由 BuildAltarVisuals 兜 BoxCollider（见 AwakenAltar.BuildAltarVisuals）。
                MeshCollider collider = go.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                collider.convex = true;
                collider.isTrigger = false;

                Material[] owned = new Material[sourceMaterials.Length];
                for (int i = 0; i < sourceMaterials.Length; i++)
                {
                    Material src = sourceMaterials[i];
                    if (src == null) { owned[i] = null; continue; }
                    Material inst = new Material(src);
                    if (IsRuneGlowMaterial(inst)) ApplyRuneBlue(inst);
                    else ApplyStoneBlue(inst);
                    owned[i] = inst;
                }
                renderer.sharedMaterials = owned;

                // 克隆材质实例归属：视觉根销毁时释放（绝不触碰原版共享材质）
                var lifetime = parent.GetComponent<DdAltarVisualLifetime>();
                if (lifetime == null) lifetime = parent.gameObject.AddComponent<DdAltarVisualLifetime>();
                lifetime.Track(owned);

                DouluoPlugin.Log.LogInfo("[Altar] guardstone model built: prefab=" + prefab.name
                    + " mesh=" + mesh.name + " verts=" + mesh.vertexCount
                    + " materials=" + sourceMaterials.Length
                    + " scale=" + scale.ToString("0.000") + " lift=" + baseLift.ToString("0.000")
                    + " collider=MeshCollider");
                return true;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] guardstone model build failed, fallback to ring-only: " + e.Message);
                return false;
            }
        }

        // 符文发光材质识别：名字含 GuardstoneGlowMaterialToken（OdenGlow），或启用了 _EMISSION 关键字
        private static bool IsRuneGlowMaterial(Material mat)
        {
            if (mat == null) return false;
            string n = mat.name ?? string.Empty;
            if (n.IndexOf(AltarRingTowerRules.GuardstoneGlowMaterialToken, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return mat.HasProperty("_EmissionColor") && mat.IsKeywordEnabled("_EMISSION");
        }

        // 符文发光：_EmissionColor 改亮蓝（原橙色 (1.934,1.017,0.185) → 参考 (0.25,0.60,1.40)）
        private static void ApplyRuneBlue(Material mat)
        {
            var emission = new Color(
                AltarRingTowerRules.RuneEmissionR,
                AltarRingTowerRules.RuneEmissionG,
                AltarRingTowerRules.RuneEmissionB,
                1f);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emission);
            mat.EnableKeyword("_EMISSION");
        }

        // 石身蓝化：优先贴图去色×蓝（保住石纹明暗）；贴图不可读/缺纹理 → 退回 _Color 蓝乘
        private static void ApplyStoneBlue(Material mat)
        {
            var blue = new Color(
                AltarRingTowerRules.StoneBlueR,
                AltarRingTowerRules.StoneBlueG,
                AltarRingTowerRules.StoneBlueB,
                1f);

            Texture2D source = null;
            if (mat.HasProperty("_MainTex")) source = mat.GetTexture("_MainTex") as Texture2D;
            if (source == null) source = mat.mainTexture as Texture2D;

            Texture2D tinted = TryGetBlueStoneTexture(source);
            if (tinted != null)
            {
                mat.mainTexture = tinted;
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tinted);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            }
            else if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", blue);
            }
        }

        // 去色贴图×蓝基色（进程级缓存共用一份；输入原版 OdenStatue_d 棕褐石纹）：
        //   每像素灰度 lum = 0.299R+0.587G+0.114B，除以全图平均亮度归一化后乘蓝基色 (0.42,0.62,1.00)，
        //   既保住石纹明暗、又让平均像素 ≈ 蓝基色（alpha 原样保留）。
        //   贴图不可读（isReadable=false）时返回 null 并告警一次，调用方退回 _Color 蓝乘。
        private static Texture2D TryGetBlueStoneTexture(Texture2D source)
        {
            if (source == null) return null;
            if (ReferenceEquals(source, s_blueStoneSource) && s_blueStoneTexture != null) return s_blueStoneTexture;
            if (!source.isReadable)
            {
                if (!s_textureFallbackLogged)
                {
                    s_textureFallbackLogged = true;
                    DouluoPlugin.Log.LogWarning("[Altar] guardstone stone texture not readable (" + source.name
                        + "), fallback to _Color blue multiply");
                }
                return null;
            }
            try
            {
                Color32[] px = source.GetPixels32();
                if (px == null || px.Length == 0) return null;

                double sum = 0.0;
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    sum += 0.299 * c.r + 0.587 * c.g + 0.114 * c.b;
                }
                double mean = sum / px.Length;
                if (mean < 1.0) mean = 1.0;

                double br = AltarRingTowerRules.StoneBlueR * 255.0;
                double bg = AltarRingTowerRules.StoneBlueG * 255.0;
                double bb = AltarRingTowerRules.StoneBlueB * 255.0;
                var outPx = new Color32[px.Length];
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    double lum = 0.299 * c.r + 0.587 * c.g + 0.114 * c.b;
                    double n = lum / mean;
                    outPx[i] = new Color32(
                        (byte)Mathf.Clamp((int)(n * br + 0.5), 0, 255),
                        (byte)Mathf.Clamp((int)(n * bg + 0.5), 0, 255),
                        (byte)Mathf.Clamp((int)(n * bb + 0.5), 0, 255),
                        c.a);
                }

                var tex = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true);
                tex.name = "dd_altar_guardstone_blue";
                tex.wrapMode = source.wrapMode;
                tex.filterMode = source.filterMode;
                tex.anisoLevel = source.anisoLevel;
                tex.SetPixels32(outPx);
                tex.Apply(true, false);

                s_blueStoneSource = source;
                s_blueStoneTexture = tex;
                DouluoPlugin.Log.LogInfo("[Altar] guardstone stone texture recolored blue: " + source.width + "x"
                    + source.height + " meanLum=" + mean.ToString("0.0"));
                return tex;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[Altar] guardstone texture recolor failed, fallback to _Color blue multiply: " + e.Message);
                return null;
            }
        }
    }

    // 祭坛克隆材质实例的回收组件（挂视觉根）：宿主销毁（自建祭坛被拆/退世界）时释放本轮 new 的材质；
    // 只 Destroy 列表里记录在案的实例，绝不盲扫（原版共享材质/静态贴图缓存不在此列）。
    public sealed class DdAltarVisualLifetime : MonoBehaviour
    {
        private Material[] _ownedMaterials;

        public void Track(Material[] owned)
        {
            _ownedMaterials = owned;
        }

        void OnDestroy()
        {
            Material[] owned = _ownedMaterials;
            _ownedMaterials = null;
            if (owned == null) return;
            for (int i = 0; i < owned.Length; i++)
            {
                if (owned[i] != null) Destroy(owned[i]);
            }
        }
    }
}
