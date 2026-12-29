using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DouluoDalu
{
    // 运行时生成魂环圆环网格与魂骨/魂环图标，避免依赖自定义资源
    public static class ProcAssets
    {
        private static Material s_matTemplate;

        // Unity 6 Valheim（1.0.21）剥离内建 shader 后的不透明实体 shader 单源解析（懒解析一次，M9 根须洋红修复）：
        // 探针实证（SpiritPhantom.GhostShaderSource）：Shader.Find("Standard") 运行时=null 致洋红，
        // 但 Standard 仍在已加载 shader 枚举内且 _Color 等四要件齐备——按名枚举取实例；取不到则用原版实体材质
        // 模板（BeastMorph.BaseMat 同款范式，端内验证）作不透明底，再退 fx_Adrenaline1 粒子模板（[Glow] 同款兑底）。
        private static Shader s_opaqueShader;
        private static bool s_opaqueShaderResolved;

        private static Shader ResolveOpaqueShader()
        {
            if (s_opaqueShaderResolved) return s_opaqueShader;
            s_opaqueShaderResolved = true;

            // N-2：入口 GetMaterial 已判过 Shader.Find("Standard")==null 才进本链，此处不再重复 Find；
            // source 只在命中时写（初值 none）——三级全灭时诚实输出 `opaque shader=null source=none`，
            // 不会打出误导性的 `source=enum`。回退链语义与顺序零变化。
            string source = "none";
            Shader result = FindLoadedShaderByName("Standard");
            if (result != null) source = "enum";
            if (result == null)
            {
                var wolf = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("Wolf") : null;
                Transform vis = wolf != null ? wolf.transform.Find("Visual") : null;
                if (vis != null)
                {
                    var smrs = vis.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    for (int i = 0; i < smrs.Length && result == null; i++)
                    {
                        if (smrs[i] != null && smrs[i].sharedMaterial != null && smrs[i].sharedMaterial.shader != null)
                        {
                            result = smrs[i].sharedMaterial.shader;
                            source = "wolf";
                        }
                    }
                }
            }
            if (result == null)
            {
                var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("fx_Adrenaline1") : null;
                if (prefab != null)
                {
                    var psr = prefab.GetComponentInChildren<ParticleSystemRenderer>();
                    if (psr != null && psr.sharedMaterial != null && psr.sharedMaterial.shader != null)
                    {
                        result = psr.sharedMaterial.shader;
                        source = "adrenaline";
                    }
                }
            }
            s_opaqueShader = result;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[ProcMat] opaque shader=" + (result != null ? result.name : "null") + " source=" + source);
            }
            return result;
        }

        private static Shader FindLoadedShaderByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Shader[] all;
            try { all = Resources.FindObjectsOfTypeAll<Shader>(); }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcMat] shader enum fail: " + e.Message);
                return null;
            }
            if (all == null) return null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && string.Equals(all[i].name, name, StringComparison.Ordinal)) return all[i];
            }
            return null;
        }

        // 自绘图标 Sprite 缓存与缺失标记（M4 工单 09）：只缓存 PNG 命中图，绝不缓存 fallback 返回的 Sprite。
        // 魂环同键不同年份色、魂食同键不同配方，缓存 fallback 会串色。
        private static readonly Dictionary<string, Sprite> s_iconSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_iconMissing = new HashSet<string>(StringComparer.Ordinal);
        // 染色图标缓存：复合键（IconKeyRules.TintedCacheKey = key#r|g|b）分档，每档年份色各一份；
        // 与 s_iconSprites 的单键缓存隔离，绝不互相污染。
        private static readonly Dictionary<string, Sprite> s_tintedSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        public static Material GetMaterial(Color color)
        {
            try
            {
                Material mat = null;
                var std = Shader.Find("Standard");
                if (std != null) mat = new Material(std);
                if (mat == null)
                {
                    // M9 根须洋红修复：Shader.Find("Standard")=null（Unity 6 剥离）时走 ResolveOpaqueShader
                    // 回退链（枚举 Standard → 原版实体模板 → 粒子模板），杜绝原语网格回落内置 Default-Material 致洋红。
                    std = ResolveOpaqueShader();
                    if (std != null) mat = new Material(std);
                }
                if (mat == null)
                {
                    if (s_matTemplate == null)
                    {
                        var amber = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("Amber") : null;
                        if (amber != null)
                        {
                            var r = amber.GetComponentInChildren<Renderer>();
                            if (r != null && r.sharedMaterial != null) s_matTemplate = r.sharedMaterial;
                        }
                    }
                    if (s_matTemplate != null) mat = new Material(s_matTemplate);
                }
                if (mat == null)
                {
                    var sh = Shader.Find("Unlit/Color");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    if (sh == null) return null;
                    mat = new Material(sh);
                }
                mat.color = color;
                try { mat.SetColor("_EmissionColor", color * 0.8f); } catch { }
                try { mat.EnableKeyword("_EMISSION"); } catch { }
                return mat;
            }
            catch { return null; }
        }

        // 圆环网格（torus）
        public static Mesh CreateTorus(float majorRadius, float minorRadius, int majorSegments, int minorSegments)
        {
            var mesh = new Mesh();
            mesh.name = "dd_torus";
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int i = 0; i <= majorSegments; i++)
            {
                float u = (float)i / majorSegments;
                float theta = u * Mathf.PI * 2f;
                for (int j = 0; j <= minorSegments; j++)
                {
                    float v = (float)j / minorSegments;
                    float phi = v * Mathf.PI * 2f;
                    float x = (majorRadius + minorRadius * Mathf.Cos(phi)) * Mathf.Cos(theta);
                    float y = minorRadius * Mathf.Sin(phi);
                    float z = (majorRadius + minorRadius * Mathf.Cos(phi)) * Mathf.Sin(theta);
                    verts.Add(new Vector3(x, y, z));
                    var n = new Vector3(Mathf.Cos(phi) * Mathf.Cos(theta), Mathf.Sin(phi), Mathf.Cos(phi) * Mathf.Sin(theta));
                    normals.Add(n);
                    uvs.Add(new Vector2(u, v));
                }
            }

            int stride = minorSegments + 1;
            for (int i = 0; i < majorSegments; i++)
            {
                for (int j = 0; j < minorSegments; j++)
                {
                    int a = i * stride + j;
                    int b = a + stride;
                    tris.Add(a); tris.Add(b); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
                }
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // 发光材质：优先用原版粒子的 Unlit 材质（颜色可调、加色混合），魂环光环/光柱用
        public static Material GetGlowMaterial(Color color)
        {
            try
            {
                Material mat = null;
                var sh = Shader.Find("Particles/Standard Unlit");
                if (sh == null) sh = Shader.Find("Legacy Shaders/Particles/Additive");
                if (sh != null) mat = new Material(sh);
                if (mat == null)
                {
                    var prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("fx_Adrenaline1") : null;
                    if (prefab != null)
                    {
                        var psr = prefab.GetComponentInChildren<ParticleSystemRenderer>();
                        if (psr != null && psr.sharedMaterial != null) mat = new Material(psr.sharedMaterial);
                    }
                }
                if (mat == null) return GetMaterial(color);
                // 先守卫属性再写色：无 _Color/_TintColor 的粒子材质不再抛异常产生控制台噪音
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", color);
                try
                {
                    if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                    if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_ALPHABLEND_ON");
                    mat.renderQueue = 3000;
                }
                catch { }
                DouluoPlugin.Log.LogInfo("[Glow] shader=" + (mat.shader != null ? mat.shader.name : "null"));
                return mat;
            }
            catch { return GetMaterial(color); }
        }

        /// <summary>
        /// **真实几何层线框材质**（G2 端内回归修复 2026-12-04）：<see cref="GetGlowMaterial"/> 的「UV 无关」加固版。
        ///
        /// 根因（端内实证）：本仓运行环境里 `Shader.Find("Particles/Standard Unlit")` 被剥离
        /// （端内日志 `[Glow] shader=Legacy Shaders/Particles/Alpha Blended` 即兜底分支命中的铁证）⇒
        /// GetGlowMaterial 走「克隆原版 fx_Adrenaline1 粒子材质」分支，拿到的是**带 _MainTex 纹理**的材质。
        /// 而 ProcAssets 的程序化网格里**只有 CreateTorus 写 UV**（扇面 / 线带 / 法阵只写顶点+三角形+法线），
        /// 无 UV 网格的全部顶点都采样 `(0,0)` 同一个纹素；软点/环状贴图的四角通常是**全透明** ⇒
        /// 整个网格被染成透明 = 「看不见」。这正好解释端内回归的形态分布：
        /// torus 系（领域边界 / 膨胀环 / 引导圆环）全部正常，而扇面/线带（无 UV）的 linger 与预览投影全部不可见，
        /// 且日志无任何告警（材质、网格、摆位、生命周期全部合法）。
        ///
        /// 修法：把 `_MainTex` 置 null ⇒ 采样归 Unity 默认纯白贴图，任何网格/任何 UV 都按 `_TintColor` 均匀着色
        /// （线框本来就无贴图语义）。**写法照抄本文件已有的成功先例**——<see cref="CreateSoulRingItemMaterial"/>
        /// 对同一份模板材质做的是同一件事（其注释原文「清主纹理：采样归 Unity 默认纯白贴图」），
        /// 端内已由魂环物品本体视觉背书。只影响**本函数返回的那份实例材质**，不改
        /// <see cref="GetGlowMaterial"/> 本体（演出层与本波次之外的所有消费点零影响）。
        /// 注：legacy 粒子片元 = 2 × vertexColor × `_TintColor` × tex（见同函数 LegacyParticleDouble 注释），
        /// 本层不做 0.5 抵消（线框消费点如 DdRangeLingerVfx / 引导 Cone·Line 外圈仍为 2× 未补偿口径）；
        /// ⚠ Slice 6 起领域/陷阱边界环与引导圆外圈已改走 SoulRingVisual body 工厂（0.5 补偿标称口径），
        /// 不再与本线框材质同口径（旧「与领域边界同口径」说法已过时）；若端内观感过曝归 G5 调参。
        /// </summary>
        public static Material GetRangeWireMaterial(Color color)
        {
            Material mat = GetGlowMaterial(color);
            if (mat == null) return null;
            // 属性存在性都先守卫（同 GetGlowMaterial 纪律；禁新增空 catch——Catch 双棘轮会红）
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", color);
            return mat;
        }

        public static GameObject CreateRingVisual(Transform parent, float major, float minor, Color color)
        {
            var go = new GameObject("dd_ring_visual");
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.mesh = CreateTorus(major, minor, 28, 10);
            var mr = go.AddComponent<MeshRenderer>();
            var mat = GetGlowMaterial(color);
            if (mat != null) mr.material = mat;
            return go;
        }

        // 生成器武魂虚影（细长刀身 + 护手），运行时网格
        // 程序化兽武魂虚影（避免克隆原版 visual 触发 CharacterAnimEvent 报错）
        public static GameObject CreateBeastSilhouette(Transform parent, Color color, float scale)
        {
            var root = new GameObject("dd_beast_spirit");
            root.transform.SetParent(parent, false);
            var mat = GetMaterial(color);

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            UnityEngine.Object.Destroy(body.GetComponent<Collider>());
            body.name = "body";
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(0.55f, 0.75f, 0.55f);
            body.transform.localPosition = new Vector3(0f, 0.75f, 0f);
            if (mat != null) body.GetComponent<Renderer>().material = mat;

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.Destroy(head.GetComponent<Collider>());
            head.name = "head";
            head.transform.SetParent(root.transform, false);
            head.transform.localScale = new Vector3(0.45f, 0.42f, 0.5f);
            head.transform.localPosition = new Vector3(0f, 1.55f, 0.12f);
            if (mat != null) head.GetComponent<Renderer>().material = new Material(mat);

            root.transform.localScale = Vector3.one * scale;
            return root;
        }

        public static GameObject CreateWeaponSpirit(Transform parent, Color color, bool axe)
        {
            var root = new GameObject("dd_weapon_spirit");
            root.transform.SetParent(parent, false);
            var mat = GetMaterial(color);

            var blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(blade.GetComponent<Collider>());
            blade.name = "blade";
            blade.transform.SetParent(root.transform, false);
            blade.transform.localScale = new Vector3(0.12f, axe ? 1.6f : 2.4f, 0.04f);
            blade.transform.localPosition = new Vector3(0f, axe ? 0.8f : 1.2f, 0f);
            var br = blade.GetComponent<Renderer>();
            if (mat != null) br.material = mat;

            var guard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(guard.GetComponent<Collider>());
            guard.name = "guard";
            guard.transform.SetParent(root.transform, false);
            guard.transform.localScale = new Vector3(0.7f, 0.08f, 0.1f);
            var gr = guard.GetComponent<Renderer>();
            if (mat != null) gr.material = new Material(mat);

            var hilt = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.Destroy(hilt.GetComponent<Collider>());
            hilt.name = "hilt";
            hilt.transform.SetParent(root.transform, false);
            hilt.transform.localScale = new Vector3(0.1f, 0.5f, 0.1f);
            hilt.transform.localPosition = new Vector3(0f, -0.25f, 0f);
            var hr = hilt.GetComponent<Renderer>();
            if (mat != null) hr.material = new Material(mat);

            if (axe)
            {
                var head = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.Destroy(head.GetComponent<Collider>());
                head.name = "axehead";
                head.transform.SetParent(root.transform, false);
                head.transform.localScale = new Vector3(0.6f, 0.5f, 0.07f);
                head.transform.localPosition = new Vector3(0.25f, 1.5f, 0f);
                var ar = head.GetComponent<Renderer>();
                if (mat != null) ar.material = new Material(mat);
            }

            root.transform.localScale = Vector3.one * 1.2f;
            return root;
        }

        // 半透明化（Standard shader 透明模式）
        public static void MakeTransparent(GameObject go, float alpha)
        {
            try
            {
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    var mats = r.materials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        var mat = mats[m];
                        if (mat == null) continue;
                        // 属性守卫：无 _Color/_TintColor 的粒子材质不再静默失效（地面大盘 0.07 透明化修复）
                        if (mat.HasProperty("_Color"))
                        {
                            var c = mat.GetColor("_Color");
                            c.a = alpha;
                            mat.SetColor("_Color", c);
                        }
                        if (mat.HasProperty("_TintColor"))
                        {
                            var c = mat.GetColor("_TintColor");
                            c.a = alpha;
                            mat.SetColor("_TintColor", c);
                        }
                        if (mat.HasProperty("_Mode"))
                        {
                            mat.SetFloat("_Mode", 3f);
                            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                            mat.SetInt("_ZWrite", 0);
                            mat.DisableKeyword("_ALPHATEST_ON");
                            mat.EnableKeyword("_ALPHABLEND_ON");
                            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                            mat.renderQueue = 3000;
                        }
                    }
                    r.materials = mats;
                    try { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; } catch { }
                }
            }
            catch { }
        }

        public static Color BoneColor(string slot)
        {
            switch (slot)
            {
                case "head": return new Color(0.98f, 0.94f, 0.82f, 1f);
                case "torso": return new Color(0.85f, 0.88f, 0.95f, 1f);
                case "armL": case "armR": return new Color(0.80f, 0.90f, 0.98f, 1f);
                case "legL": case "legR": return new Color(0.85f, 0.95f, 0.85f, 1f);
            }
            return new Color(0.95f, 0.9f, 0.8f, 1f);
        }

        /// <summary>
        /// 自绘物品图标解析：命中 `Data/Icons/&lt;key&gt;.png` → Texture2D.LoadImage → Sprite.Create；未命中回退程序化图。
        /// 键非法直接回退；缺失只记「文件不存在/加载失败」，绝不缓存 fallback 返回的 Sprite。
        /// </summary>
        public static Sprite Resolve(string iconKey, Func<Sprite> proceduralFallback)
        {
            if (!IconKeyRules.IsValidKey(iconKey))
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            Sprite cached;
            if (s_iconSprites.TryGetValue(iconKey, out cached) && cached != null) return cached;
            if (s_iconMissing.Contains(iconKey))
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            string path = DataPaths.IconFile(iconKey);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                // 缺图是朋友端正常场景，LogInfo 且每键至多一次（勿 Warning 刷屏）
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[ProcAssets] icon missing (procedural fallback): " + iconKey);
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(data))
                {
                    UnityEngine.Object.Destroy(tex);
                    s_iconMissing.Add(iconKey);
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon decode returned false: " + iconKey);
                    return proceduralFallback != null ? proceduralFallback() : null;
                }
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.name = "dd_icon_" + iconKey;
                // ppu=纹理宽：128px 图 ppu128，与现有 64px ppu64 显示尺寸一致
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
                s_iconSprites[iconKey] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon load failed for " + iconKey + ": " + e.Message);
                return proceduralFallback != null ? proceduralFallback() : null;
            }
        }

        /// <summary>
        /// 染色图标解析：命中 `Data/Icons/&lt;key&gt;.png` 后按 tint 逐像素乘 RGB（保留 alpha 与灰度明暗层次），
        /// tint.alpha 不参与（图标 alpha 只来自 PNG）。缓存键 = key + 颜色复合键（IconKeyRules.TintedCacheKey），
        /// 6 档年份色各一份，与 Resolve 的单键缓存隔离。PNG 缺失/加载失败时回退程序化图（朋友端缺图正常场景，LogInfo 不告警）。
        /// </summary>
        public static Sprite ResolveTinted(string iconKey, Color tint, Func<Sprite> proceduralFallback)
        {
            string cacheKey = IconKeyRules.TintedCacheKey(iconKey, tint.r, tint.g, tint.b);
            if (cacheKey == null)
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            Sprite cached;
            if (s_tintedSprites.TryGetValue(cacheKey, out cached) && cached != null) return cached;
            if (s_iconMissing.Contains(iconKey))
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            string path = DataPaths.IconFile(iconKey);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                // 缺图是朋友端正常场景，LogInfo 且每键至多一次（勿 Warning 刷屏）
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[ProcAssets] icon missing (procedural fallback): " + iconKey);
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(data))
                {
                    UnityEngine.Object.Destroy(tex);
                    s_iconMissing.Add(iconKey);
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon decode returned false: " + iconKey);
                    return proceduralFallback != null ? proceduralFallback() : null;
                }
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.name = "dd_icon_" + iconKey + "_tint";

                // 逐像素乘 tint RGB（保留 alpha 与灰度明暗层次）；tint.alpha 不参与。
                // Clamp01 防 tint>1 时 byte 回绕（当前 TierColor 恒≤1，属硬化）。
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    px[i] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Clamp01((c.r / 255f) * tint.r) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01((c.g / 255f) * tint.g) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01((c.b / 255f) * tint.b) * 255f),
                        c.a);
                }
                tex.SetPixels32(px);
                tex.Apply();

                // ppu=纹理宽：128px 图 ppu128，与 Resolve 同口径
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
                s_tintedSprites[cacheKey] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon tint load failed for " + iconKey + ": " + e.Message);
                return proceduralFallback != null ? proceduralFallback() : null;
            }
        }

        /// <summary>
        /// 不透明剪影图标解析（r3 万年档环预览专用）：同 <see cref="Resolve"/> 读 <c>Data/Icons/&lt;key&gt;.png</c>，但把 PNG 的
        /// alpha 乘 <paramref name="alphaGain"/> 后钳到 1（环体推成不透明实心、环纹清晰；透明底仍透明），RGB 原样保留（白剪影）
        /// —— 颜色交给调用方 <c>NativeSlot.SetIcon(sprite, color)</c> 走 DdUiKit.K 单源着色（上屏即传入的 sRGB 色），
        /// 不再把 tint 逐像素烘进贴图字节（绕开 <see cref="ResolveTinted"/> 把 tint 当线性值乘算导致的上屏提亮/发淡）。
        /// 缓存键 = key + "#opaque@" + gain（与 ResolveTinted 的 TintedCacheKey 同表隔离，互不覆盖）。
        /// 键非法 / 缺图 / 解码失败 ⇒ 回退 proceduralFallback（与 Resolve 同口径，缺失只记一次）。
        /// </summary>
        public static Sprite ResolveOpaqueSilhouette(string iconKey, float alphaGain, Func<Sprite> proceduralFallback)
        {
            if (!IconKeyRules.IsValidKey(iconKey))
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }
            float gain = Mathf.Max(1f, alphaGain);
            string cacheKey = iconKey + "#opaque@" + gain.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            Sprite cached;
            if (s_tintedSprites.TryGetValue(cacheKey, out cached) && cached != null) return cached;
            if (s_iconMissing.Contains(iconKey))
            {
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            string path = DataPaths.IconFile(iconKey);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[ProcAssets] icon missing (procedural fallback): " + iconKey);
                return proceduralFallback != null ? proceduralFallback() : null;
            }

            try
            {
                byte[] data = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(data))
                {
                    UnityEngine.Object.Destroy(tex);
                    s_iconMissing.Add(iconKey);
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon decode returned false: " + iconKey);
                    return proceduralFallback != null ? proceduralFallback() : null;
                }
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.name = "dd_icon_" + iconKey + "_opaque";

                // 逐像素 alpha 增益（钳到 1）：环体不透明、环纹保留；RGB 不动（白剪影，颜色走 Image.color）。
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    if (c.a == 0) continue;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01((c.a / 255f) * gain) * 255f);
                    px[i] = new Color32(c.r, c.g, c.b, a);
                }
                tex.SetPixels32(px);
                tex.Apply();

                // ppu=纹理宽：与 Resolve / ResolveTinted 同口径
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
                s_tintedSprites[cacheKey] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                s_iconMissing.Add(iconKey);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] icon opaque silhouette failed for " + iconKey + ": " + e.Message);
                return proceduralFallback != null ? proceduralFallback() : null;
            }
        }

        /// <summary>
        /// 只读查询某键当前解析来源（供 dd_icons 探针与回归断言稳定输出）。
        /// src=png（已命中 PNG 缓存）/ fallback（缺失或未加载），并回传 PNG 纹理尺寸（fallback 时为 0×0）。
        /// </summary>
        public static bool TryGetIconSource(string iconKey, out string source, out int width, out int height)
        {
            width = 0;
            height = 0;
            source = "fallback";
            if (!IconKeyRules.IsValidKey(iconKey)) return false;
            Sprite cached;
            if (s_iconSprites.TryGetValue(iconKey, out cached) && cached != null)
            {
                source = "png";
                if (cached.texture != null)
                {
                    width = cached.texture.width;
                    height = cached.texture.height;
                }
                return true;
            }
            return false;
        }

        public static Sprite CreateIcon(bool bone, Color color)
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.name = bone ? "dd_icon_bone" : "dd_icon_ring";
            var px = new Color[S * S];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0f, 0f, 0f, 0f);

            Color dark = new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 1f);
            Color light = new Color(Mathf.Min(1f, color.r + 0.35f), Mathf.Min(1f, color.g + 0.35f), Mathf.Min(1f, color.b + 0.35f), 1f);

            if (bone)
            {
                // 骨头：横条 + 四圆头，带描边与高光
                for (int y = 0; y < S; y++)
                {
                    for (int x = 0; x < S; x++)
                    {
                        int dx = x - S / 2;
                        bool bar = Mathf.Abs(y - S / 2) <= 7 && Mathf.Abs(dx) <= 19;
                        bool k1 = (x - 21) * (x - 21) + (y - 19) * (y - 19) <= 64;
                        bool k2 = (x - 43) * (x - 43) + (y - 19) * (y - 19) <= 64;
                        bool k3 = (x - 21) * (x - 21) + (y - 45) * (y - 45) <= 64;
                        bool k4 = (x - 43) * (x - 43) + (y - 45) * (y - 45) <= 64;
                        if (!(bar || k1 || k2 || k3 || k4)) continue;
                        bool outline = Mathf.Abs(y - S / 2) >= 6 || Mathf.Abs(dx) >= 18;
                        px[y * S + x] = outline ? dark : color;
                        if (!outline && (y % 9 == 0)) px[y * S + x] = light;
                    }
                }
            }
            else
            {
                // 魂环：渐变圆环 + 描边
                float cx = S / 2f, cy = S / 2f;
                for (int y = 0; y < S; y++)
                {
                    for (int x = 0; x < S; x++)
                    {
                        float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        if (d >= 26f && d <= 30f) px[y * S + x] = dark;
                        else if (d >= 17f && d < 26f)
                        {
                            float t = (d - 17f) / 9f;
                            px[y * S + x] = Color.Lerp(light, color, t);
                        }
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 64f);
        }

        // ---------- 工单 07：三容器差异化 64×64 程序化图标（2×2 超采样抗锯齿） ----------

        private const int IconPx = 64;
        private const int IconSs = 128;

        // 按物品类别分派专属图标：聚环瓶（青蓝封瓶） / 储环器（紫金八角空间匣） / 封存魂环（封存框符印 + 魂环）。
        // 旧 CreateIcon(bool, Color) 重载保持不变，魂环/魂骨及其余旧调用点零影响。
        public static Sprite CreateContainerOrItemIcon(DdItemKind kind, Color color)
        {
            switch (kind)
            {
                case DdItemKind.RingBottle: return CreateBottleIcon(color);
                case DdItemKind.RingStorage: return CreateStorageIcon(color);
                case DdItemKind.SealedRing: return CreateSealedRingIcon(color);
                default: return CreateIcon(kind == DdItemKind.Bone, color);
            }
        }

        // 聚环瓶：青蓝魂力封瓶塞瓶身造型（瓶身 + 瓶颈 + 瓶口唇 + 瓶塞 + 内部发光魂力液与光点 + 轮廓描边）
        public static Sprite CreateBottleIcon(Color color)
        {
            Color light = Color.Lerp(color, Color.white, 0.5f);
            Color glow = Color.Lerp(color, Color.white, 0.78f);
            Color dark = new Color(0.05f, 0.06f, 0.07f, 1f); // 固定近黑描边（不再随色相漂移）
            Color deep = new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 1f); // 加深瓶身主色，液面反差明显
            Color cork = new Color(0.75f, 0.56f, 0.34f, 1f);
            return BuildIconSprite("dd_icon_bottle", delegate (float u, float v)
            {
                float x = u * IconSs;
                float y = v * IconSs;
                var acc = new IconAcc();
                // 瓶塞
                acc.Put(cork, CovRoundRect(x, y, 53f, 75f, 7f, 20f, 3f));
                // 瓶口唇
                acc.Put(dark, CovRoundRect(x, y, 50f, 78f, 20f, 27f, 3f));
                // 瓶颈
                acc.Put(deep, CovRoundRect(x, y, 54f, 74f, 26f, 44f, 4f));
                // 瓶身（圆角矩形，下宽上窄；宽度 84→104 单位 = 66%→81% 放大）
                acc.Put(deep, CovRoundRect(x, y, 12f, 116f, 40f, 100f, 14f));
                // 内部发光魂力液（下半瓶身内缩，随瓶身加宽）
                acc.Put(light, CovRoundRect(x, y, 20f, 108f, 62f, 92f, 9f));
                // 液面与上升光点
                acc.Put(glow, CovCircle(x, y, 48f, 76f, 3.2f));
                acc.Put(glow, CovCircle(x, y, 72f, 84f, 2.4f));
                acc.Put(glow, CovCircle(x, y, 58f, 66f, 1.8f));
                // 瓶颈高光竖线
                acc.Put(glow, Mathf.Clamp01(CovRect(x, y, 60f, 64f, 30f, 40f)));
                // 轮廓描边（瓶身描边加宽至 5 单位 + 瓶颈外圈）
                float bodyOut = Mathf.Clamp01(
                    CovRoundRect(x, y, 12f, 116f, 40f, 100f, 14f) - CovRoundRect(x, y, 17f, 111f, 45f, 95f, 10f));
                acc.Put(dark, bodyOut);
                float neckOut = Mathf.Clamp01(
                    CovRoundRect(x, y, 54f, 74f, 26f, 44f, 4f) - CovRoundRect(x, y, 57f, 71f, 30f, 41f, 2.5f));
                acc.Put(dark, neckOut);
                return new Color(acc.R, acc.G, acc.B, acc.A);
            });
        }

        // 储环器：紫金八角空间匣造型（金八角外框 + 紫色渐变内面 + 中央菱晶法阵核心 + 内框描边 + 四角金点）
        public static Sprite CreateStorageIcon(Color color)
        {
            Color purple = new Color(color.r, color.g, color.b, 1f);
            Color deep = new Color(purple.r * 0.34f, purple.g * 0.28f, purple.b * 0.52f, 1f);
            Color bright = Color.Lerp(purple, Color.white, 0.55f);
            Color white = Color.Lerp(purple, Color.white, 0.85f);
            Color gold = new Color(1f, 0.85f, 0.35f, 1f);
            Color goldDark = new Color(0.55f, 0.34f, 0.02f, 1f); // 饱和度压沉的暗金描边
            Color nearBlack = new Color(0.05f, 0.06f, 0.07f, 1f); // 最外圈近黑描边
            return BuildIconSprite("dd_icon_storage", delegate (float u, float v)
            {
                float x = u * IconSs;
                float y = v * IconSs;
                var acc = new IconAcc();
                // 最外圈近黑描边（半径 48 与 46 之间，包住金八角外框）
                float outerRim = Mathf.Clamp01(CovOctagon(x, y, 64f, 64f, 48f) - CovOctagon(x, y, 64f, 64f, 46f));
                acc.Put(nearBlack, outerRim);
                // 金八角外框（半径 46 与 40 之间）
                float frame = Mathf.Clamp01(CovOctagon(x, y, 64f, 64f, 46f) - CovOctagon(x, y, 64f, 64f, 40f));
                acc.Put(goldDark, frame);
                // 内八角面：紫色自上而下渐变（左上高光）
                float inner = CovOctagon(x, y, 64f, 64f, 40f);
                acc.Put(Color.Lerp(deep, purple, Mathf.Clamp01(1f - y / 120f)), inner);
                // 中央空间菱晶（法阵核心）
                acc.Put(bright, CovDiamond(x, y, 64f, 64f, 15f));
                acc.Put(white, CovDiamond(x, y, 64f, 64f, 9f));
                // 菱晶内十字闪光
                acc.Put(white, Mathf.Clamp01(CovRect(x, y, 62f, 66f, 48f, 80f)));
                acc.Put(white, Mathf.Clamp01(CovRect(x, y, 48f, 80f, 62f, 66f)));
                // 内八角金描边
                float innerFrame = Mathf.Clamp01(CovOctagon(x, y, 64f, 64f, 36f) - CovOctagon(x, y, 64f, 64f, 33f));
                acc.Put(gold, innerFrame);
                // 四角金点
                acc.Put(gold, CovCircle(x, y, 25f, 25f, 3f));
                acc.Put(gold, CovCircle(x, y, 103f, 25f, 3f));
                acc.Put(gold, CovCircle(x, y, 25f, 103f, 3f));
                acc.Put(gold, CovCircle(x, y, 103f, 103f, 3f));
                return new Color(acc.R, acc.G, acc.B, acc.A);
            });
        }

        // 封存魂环：嵌入半透明封存方框的魂环造型（外圈半透明方框 + 四角封印符纹 + 中央渐变魂环 + 环心小菱形符印）
        public static Sprite CreateSealedRingIcon(Color color)
        {
            Color ring = new Color(color.r, color.g, color.b, 1f);
            Color ringDark = new Color(ring.r * 0.35f, ring.g * 0.35f, ring.b * 0.35f, 1f);
            Color ringLight = Color.Lerp(ring, Color.white, 0.4f);
            Color sealFaint = new Color(ring.r, ring.g, ring.b, 0.80f); // alpha 0.45→0.80：外封存框更醒目
            Color sealMark = new Color(
                Mathf.Min(1f, ring.r + 0.25f), Mathf.Min(1f, ring.g + 0.15f), Mathf.Min(1f, ring.b - 0.05f), 0.95f);
            return BuildIconSprite("dd_icon_sealed_ring", delegate (float u, float v)
            {
                float x = u * IconSs;
                float y = v * IconSs;
                var acc = new IconAcc();
                // 半透明封存方框（外 4..124，内 12..116）
                float frame = Mathf.Clamp01(CovRect(x, y, 4f, 124f, 4f, 124f) - CovRect(x, y, 12f, 116f, 12f, 116f));
                acc.Put(sealFaint, frame);
                // 四角封印符纹（实心小方块）
                acc.Put(sealMark, CovRect(x, y, 6f, 22f, 6f, 22f));
                acc.Put(sealMark, CovRect(x, y, 106f, 122f, 6f, 22f));
                acc.Put(sealMark, CovRect(x, y, 6f, 22f, 106f, 122f));
                acc.Put(sealMark, CovRect(x, y, 106f, 122f, 106f, 122f));
                // 四角对角符点
                acc.Put(sealMark, CovCircle(x, y, 34f, 34f, 3f));
                acc.Put(sealMark, CovCircle(x, y, 94f, 34f, 3f));
                acc.Put(sealMark, CovCircle(x, y, 34f, 94f, 3f));
                acc.Put(sealMark, CovCircle(x, y, 94f, 94f, 3f));
                // 中央魂环：外描边带（56.5..48.3）+ 渐变带（48.3..32.7）——半径缩小约 8%，突出外封存框与四角符纹
                float d = Mathf.Sqrt((x - 64f) * (x - 64f) + (y - 64f) * (y - 64f));
                float bandDark = Mathf.Clamp01(56.5f - d) - Mathf.Clamp01(48.3f - d);
                if (bandDark > 0f) acc.Put(ringDark, bandDark);
                float bandGrad = Mathf.Clamp01(48.3f - d) - Mathf.Clamp01(32.7f - d);
                if (bandGrad > 0f)
                {
                    float t = Mathf.Clamp01((d - 32.7f) / 15.6f);
                    acc.Put(Color.Lerp(ringLight, ring, t), bandGrad);
                }
                // 环心小菱形封印符印
                acc.Put(sealMark, CovDiamond(x, y, 64f, 64f, 7f));
                return new Color(acc.R, acc.G, acc.B, acc.A);
            });
        }

        // 2×2 超采样图标工厂：sample(u,v) 返回归一化坐标 (0..1) 处的直通 RGBA，四子像素平均抗锯齿。
        // v 取 1-…：Unity SetPixels 的 y=0 在纹理底部，而绘制坐标系 y=0 为瓶顶，直通映射会上下颠倒（瓶塞倒置在下）
        private static Sprite BuildIconSprite(string texName, System.Func<float, float, Color> sample)
        {
            var px = new Color[IconPx * IconPx];
            for (int y = 0; y < IconPx; y++)
            {
                for (int x = 0; x < IconPx; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int sy = 0; sy < 2; sy++)
                    {
                        for (int sx = 0; sx < 2; sx++)
                        {
                            float u = (x * 2 + sx + 0.5f) / (float)IconSs;
                            float v = 1f - (y * 2 + sy + 0.5f) / (float)IconSs;
                            Color c = sample(u, v);
                            r += c.r; g += c.g; b += c.b; a += c.a;
                        }
                    }
                    px[y * IconPx + x] = new Color(r * 0.25f, g * 0.25f, b * 0.25f, a * 0.25f);
                }
            }
            var tex = new Texture2D(IconPx, IconPx, TextureFormat.RGBA32, false);
            tex.name = texName;
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, IconPx, IconPx), new Vector2(0.5f, 0.5f), 64f);
        }

        // 像素累积器：src-over 合成（透明底），供各图标绘制器在 128×128 超采样空间逐形状叠加
        private sealed class IconAcc
        {
            public float R, G, B, A;

            public void Put(Color c, float cov)
            {
                if (cov <= 0.0001f) return;
                float srcA = c.a * cov;
                float outA = srcA + A * (1f - srcA);
                if (outA <= 0.0001f) { R = 0f; G = 0f; B = 0f; A = 0f; return; }
                R = (c.r * srcA + R * A * (1f - srcA)) / outA;
                G = (c.g * srcA + G * A * (1f - srcA)) / outA;
                B = (c.b * srcA + B * A * (1f - srcA)) / outA;
                A = outA;
            }
        }

        // 圆：半径 + 0.5px 边缘软过渡
        private static float CovCircle(float x, float y, float cx, float cy, float radius)
        {
            float dx = x - cx, dy = y - cy;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(radius + 0.5f - d);
        }

        // 轴对齐矩形：四边各 + 0.5px 软过渡
        private static float CovRect(float x, float y, float x0, float x1, float y0, float y1)
        {
            float inside = Mathf.Min(x1 - x, x - x0, y1 - y, y - y0);
            return Mathf.Clamp01(inside + 0.5f);
        }

        // 圆角矩形：先取矩形覆盖率，角部按最近角圆心距离衰减
        private static float CovRoundRect(float x, float y, float x0, float x1, float y0, float y1, float radius)
        {
            float inside = Mathf.Min(x1 - x, x - x0, y1 - y, y - y0);
            if (inside >= radius) return 1f;
            float cx = Mathf.Clamp(x, x0 + radius, x1 - radius);
            float cy = Mathf.Clamp(y, y0 + radius, y1 - radius);
            float dx = x - cx, dy = y - cy;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(radius + 0.5f - d);
        }

        // 菱形（旋转 45° 正方形）：曼哈顿距离 + 0.6px 软过渡
        private static float CovDiamond(float x, float y, float cx, float cy, float radius)
        {
            float d = Mathf.Abs(x - cx) + Mathf.Abs(y - cy);
            return Mathf.Clamp01(radius + 0.6f - d);
        }

        // 正八角：切比雪夫圆 + 曼哈顿截角（|dx|+|dy| ≤ R·(1+1/√2)）
        private static float CovOctagon(float x, float y, float cx, float cy, float radius)
        {
            float dx = Mathf.Abs(x - cx), dy = Mathf.Abs(y - cy);
            float cheb = Mathf.Max(dx, dy);
            float manh = dx + dy;
            float limit = radius * 1.7071f;
            float inside = Mathf.Min(radius - cheb, limit - manh);
            return Mathf.Clamp01(inside + 0.5f);
        }

        public static Sprite CreateFoodIcon(SoulFoodTrack track, string recipeId)
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.name = "dd_icon_food_" + (recipeId ?? "item");
            var px = new Color[S * S];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(0f, 0f, 0f, 0f);

            Color primary;
            switch (recipeId)
            {
                case "blood_sausage":
                    primary = new Color(0.86f, 0.24f, 0.22f, 1f);
                    break;
                case "stamina_pastry":
                    primary = new Color(0.95f, 0.74f, 0.25f, 1f);
                    break;
                case "spirit_stew":
                    primary = new Color(0.32f, 0.85f, 0.78f, 1f);
                    break;
                case "burst_elixir":
                    primary = new Color(0.38f, 0.92f, 0.45f, 1f);
                    break;
                case "fury_drink":
                    primary = new Color(0.96f, 0.35f, 0.55f, 1f);
                    break;
                default:
                    primary = new Color(0.92f, 0.76f, 0.36f, 1f);
                    break;
            }

            Color outline = new Color(primary.r * 0.3f, primary.g * 0.3f, primary.b * 0.3f, 1f);
            Color highlight = new Color(Mathf.Min(1f, primary.r + 0.35f), Mathf.Min(1f, primary.g + 0.35f), Mathf.Min(1f, primary.b + 0.35f), 1f);
            Color goldRim = new Color(1f, 0.86f, 0.36f, 1f);

            float cx = S / 2f;
            float cy = S / 2f;

            if (track == SoulFoodTrack.Elixir)
            {
                // 高阶特饮：瓶颈 + 圆腹药瓶 + 金色光环底座
                for (int y = 0; y < S; y++)
                {
                    for (int x = 0; x < S; x++)
                    {
                        float dx = x - cx;
                        float dy = y - 24f;
                        bool body = dx * dx + dy * dy <= 15f * 15f;
                        bool bodyEdge = body && dx * dx + dy * dy >= 12.5f * 12.5f;
                        bool neck = y >= 37 && y <= 49 && Mathf.Abs(dx) <= 6f;
                        bool neckEdge = neck && (Mathf.Abs(dx) >= 4.5f || y >= 48);
                        bool cork = y >= 49 && y <= 54 && Mathf.Abs(dx) <= 7f;
                        if (cork)
                        {
                            px[y * S + x] = y >= 53 || Mathf.Abs(dx) >= 5.5f ? outline : goldRim;
                        }
                        else if (body || neck)
                        {
                            if (bodyEdge || neckEdge) px[y * S + x] = outline;
                            else px[y * S + x] = (dx < -4f && y > 22 && y < 34) ? highlight : primary;
                        }
                    }
                }
            }
            else
            {
                // 常规魂肴主食：碗盘轮廓 + 中心佳肴
                for (int y = 0; y < S; y++)
                {
                    for (int x = 0; x < S; x++)
                    {
                        float dx = x - cx;
                        float dy = y - cy;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist >= 22f && dist <= 26f)
                        {
                            px[y * S + x] = goldRim;
                        }
                        else if (dist >= 18f && dist < 22f)
                        {
                            px[y * S + x] = outline;
                        }
                        else if (dist < 18f)
                        {
                            px[y * S + x] = (dy > 4f && dx < -3f) ? highlight : primary;
                        }
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 64f);
        }

        // ---------------- M2 第一梯队程序化 VFX Mesh 缓存库 ----------------

        private static Mesh s_unitTorusMesh;
        private static Mesh s_unitTorusThinMesh;
        private static Mesh s_sealMesh;
        private static Mesh s_beamMesh;
        private static Mesh s_wallSpikeClusterMesh;
        private static Mesh s_lanceTipMesh;
        private static Mesh s_shieldArcMesh;
        private static Mesh s_lineRibbonMesh;
        private static Mesh s_aimPreviewLineMesh;
        private static readonly Dictionary<int, Mesh> s_aimPreviewConeMeshes = new Dictionary<int, Mesh>();
        private static readonly Dictionary<int, Mesh> s_coneMeshes = new Dictionary<int, Mesh>();

        public static Mesh GetOrCreateUnitTorusMesh()
        {
            if (s_unitTorusMesh == null)
            {
                s_unitTorusMesh = CreateTorus(1f, 0.05f, 36, 8);
            }
            return s_unitTorusMesh;
        }

        /// <summary>
        /// **薄管径**单位圆环（网格半径 1，管径 0.012）：给「最大释放范围圈」这类**大半径细线**用。
        /// 为什么另建一份而不复用 <see cref="GetOrCreateUnitTorusMesh"/>：那份管径 0.05 是给 0.5~1.7m 的
        /// 小光环/落点环设计的；射程圈半径 = 真实射程（3~25m），管径随 localScale 一起放大 ⇒ 12m 时粗到 0.6m，
        /// 端内读作「地上躺着一根管子」而不是一道范围线（本波次端内观感预判，见施工单 A.2「优先做薄版」）。
        /// 网格参数：主环分段 96（半径 25m 时弦长 ≈1.6m，仍平滑）、管截面 6 段（薄管不需要圆度）。
        /// 显存代价 = 一份静态网格（97×7 顶点 ≈ 0.7k），单例缓存不随会话增长。
        /// </summary>
        public static Mesh GetOrCreateUnitTorusThinMesh()
        {
            if (s_unitTorusThinMesh == null)
            {
                s_unitTorusThinMesh = CreateTorus(1f, 0.012f, 96, 6);
            }
            return s_unitTorusThinMesh;
        }

        private static Mesh s_soulRingItemMesh;

        /// <summary>
        /// 掉落魂环物品本体网格：CreateTorus(1.3015, 0.1126, 40, 12) 在 attach/model 的 localScale=0.19977 缩放下，
        /// 得到世界外径≈0.565m、厚≈0.045m 的平放环；尺寸烘进网格，不改任何 transform/碰撞体。
        /// </summary>
        public static Mesh GetOrCreateSoulRingItemMesh()
        {
            if (s_soulRingItemMesh == null)
            {
                s_soulRingItemMesh = CreateTorus(1.3015f, 0.1126f, 40, 12);
                s_soulRingItemMesh.name = "dd_soul_ring_item_torus";
            }
            return s_soulRingItemMesh;
        }

        private static Material s_soulRingBodyGlowMat;

        /// <summary>
        /// 万年黑档（tier 3）本体加色光晕共享材质：复用 GetGlowMaterial 的加色/glow 探针范式（禁 Shader.Find("Standard")），
        /// 颜色取 RingGlowColor 万年档真源（紫 0.58/0.18/0.80，alpha 0.70），只建一次共享缓存；实例仅换 sharedMaterial
        /// 指针/开关渲染器，绝不写共享材质属性。50000 年落在万年档（10000 ≤ year &lt; 100000）取该档色。
        /// </summary>
        public static Material GetOrCreateSoulRingBodyGlowMaterial()
        {
            if (s_soulRingBodyGlowMat != null) return s_soulRingBodyGlowMat;
            s_soulRingBodyGlowMat = GetGlowMaterial(MonsterYear.RingGlowColor(50000));
            return s_soulRingBodyGlowMat;
        }

        /// <summary>
        /// 万年黑档本体加色光晕 torus 子节点：复用同款 torus 网格，localScale=1.06 补偿 attach/model 的 0.19977
        /// 缩放（世界约比本体大 6%），无 Collider、不参与拾取/悬停；默认关闭（十年档非黑档），由
        /// DdRingItemBodyVisual 按档开关。节点名 dd_soul_ring_body_glow（刻意不撞 dd_soul_ring_model 哨兵）。
        /// </summary>
        public static GameObject CreateSoulRingBodyGlow(Transform model)
        {
            var go = new GameObject("dd_soul_ring_body_glow");
            go.transform.SetParent(model, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(1.06f, 1.06f, 1.06f);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrCreateSoulRingItemMesh();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetOrCreateSoulRingBodyGlowMaterial();
            mr.enabled = false; // 默认十年档，非黑档不显光晕（避免白色残影）
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static Material s_soulRingItemBodyTemplate;
        private static bool s_soulRingItemBodyTemplateProbed;
        private static readonly Dictionary<int, Material> s_soulRingItemMats = new Dictionary<int, Material>();

        /// <summary>
        /// 掉落魂环物品本体的六档共享材质（0=十年 … 5=百万年，按 MonsterScalingRules.RingTierIndex 分档懒建）。
        /// 模板 = 原版 fx_Adrenaline1 粒子材质（Legacy Shaders/Particles/Alpha Blended，端内验证可随 _TintColor 换色；
        /// 严禁 Shader.Find("Standard")：Valheim 会剥离致洋红）。只写 _TintColor（内置 LegacyParticleDouble=0.5 抵消
        /// legacy 粒子片元 2× 倍增），绝不写 _Color/_EmissionColor（该 shader 无自发光通道）。
        /// 年份色唯一真源为 MonsterYear.RingBodyColor（本体）；RingGlowColor（发光）由悬浮符文盘 glow 层继续承载。
        /// </summary>
        public static Material GetOrCreateSoulRingItemMaterial(int year)
        {
            int tier = MonsterScalingRules.RingTierIndex(year);
            Material mat;
            if (s_soulRingItemMats.TryGetValue(tier, out mat) && mat != null) return mat;
            mat = CreateSoulRingItemMaterial(year);
            if (mat != null) s_soulRingItemMats[tier] = mat;
            return mat;
        }

        private static Material CreateSoulRingItemMaterial(int year)
        {
            try
            {
                if (s_soulRingItemBodyTemplate == null && !s_soulRingItemBodyTemplateProbed)
                {
                    s_soulRingItemBodyTemplateProbed = true;
                    s_soulRingItemBodyTemplate = ProbeSoulRingItemBodyTemplate();
                }
                if (s_soulRingItemBodyTemplate == null)
                {
                    DouluoPlugin.Log.LogWarning("[ProcAssets] soul ring item body template missing (no alpha-blended particle material in ZNetScene/ObjectDB)");
                    return null;
                }

                var mat = new Material(s_soulRingItemBodyTemplate);
                // 清主纹理：采样归 Unity 默认纯白贴图，颜色全由 _TintColor 驱动（粒子 alpha 混合 shader 无 _Color/_EmissionColor）
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("SOFTPARTICLES_ON");
                mat.renderQueue = 3010;

                Color body = MonsterYear.RingBodyColor(year);
                // legacy 粒子片元 = 2 * i.color * _TintColor * tex：写入 _TintColor 时乘 LegacyParticleDouble 抵消 2× 倍增
                const float LegacyParticleDouble = 0.5f;
                Color t = new Color(body.r * LegacyParticleDouble, body.g * LegacyParticleDouble,
                    body.b * LegacyParticleDouble, body.a * LegacyParticleDouble);
                if (mat.HasProperty("_TintColor"))
                {
                    mat.SetColor("_TintColor", t);
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[ProcAssets] soul ring item body template lacks _TintColor: shader=" + (mat.shader != null ? mat.shader.name : "null"));
                    UnityEngine.Object.Destroy(mat);
                    return null;
                }
                return mat;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ProcAssets] soul ring item material build failed: " + e.Message);
                return null;
            }
        }

        // 一次性探针找 alpha 混合模板（魂环本体层）：首选原版 fx_Adrenaline1 粒子材质（Legacy Shaders/Particles/Alpha Blended），
        // 兜底扫 ZNetScene.m_prefabs + ObjectDB.m_items 中 shader 名含 "Alpha Blended" 且有 _TintColor 且无 _DstBlend 的材质；
        // 命中后仅以 new Material(template) 克隆，绝不写 _SrcBlend/_DstBlend/_ALPHABLEND_ON（与 SoulRingVisual 同族配方）。
        private static Material ProbeSoulRingItemBodyTemplate()
        {
            try
            {
                Material hit = null;
                if (ZNetScene.instance != null)
                {
                    var prefab = ZNetScene.instance.GetPrefab("fx_Adrenaline1");
                    if (prefab != null)
                    {
                        var psr = prefab.GetComponentInChildren<ParticleSystemRenderer>();
                        if (psr != null && psr.sharedMaterial != null) hit = psr.sharedMaterial;
                    }
                }
                if (hit == null)
                {
                    var roots = new List<GameObject>();
                    if (ZNetScene.instance != null && ZNetScene.instance.m_prefabs != null) roots.AddRange(ZNetScene.instance.m_prefabs);
                    if (ObjectDB.instance != null && ObjectDB.instance.m_items != null) roots.AddRange(ObjectDB.instance.m_items);
                    for (int ri = 0; ri < roots.Count && hit == null; ri++)
                    {
                        var root = roots[ri];
                        if (root == null) continue;
                        var renderers = root.GetComponentsInChildren<Renderer>(true);
                        for (int i = 0; i < renderers.Length && hit == null; i++)
                        {
                            var r = renderers[i];
                            if (r == null) continue;
                            var mats = r.sharedMaterials;
                            if (mats == null) continue;
                            for (int m = 0; m < mats.Length && hit == null; m++)
                            {
                                var mat = mats[m];
                                if (mat == null || mat.shader == null) continue;
                                if (mat.shader.name.IndexOf("Alpha Blended", StringComparison.OrdinalIgnoreCase) >= 0
                                    && mat.HasProperty("_TintColor")
                                    && !mat.HasProperty("_DstBlend"))
                                    hit = mat;
                            }
                        }
                    }
                }
                if (hit != null)
                {
                    var clone = new Material(hit);
                    DouluoPlugin.Log.LogInfo("[ProcAssets] soul ring item body template found: shader=" + (hit.shader != null ? hit.shader.name : "null"));
                    return clone;
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[ProcAssets] soul ring item body template probe failed: " + e.Message);
            }
            return null;
        }

        public static void SetMaterialColor(Material mat, Color c)
        {
            if (mat == null) return;
            try
            {
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", c);
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", c * 0.8f);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ProcAssets] SetMaterialColor failed: " + e.Message);
            }
        }

        /// <summary>地面符文阵环网格（XZ 平面，半径 1m，含内外环 + 六芒星纹 + 四象晶标，双面可见）。</summary>
        public static Mesh GetOrCreateSealMesh()
        {
            if (s_sealMesh != null) return s_sealMesh;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            AddRingBand(verts, tris, 0.91f, 1.00f, 36, 0.06f);
            AddRingBand(verts, tris, 0.57f, 0.63f, 24, 0.07f);
            AddRingBand(verts, tris, 0.24f, 0.28f, 18, 0.08f);

            // 六芒星：两组交错正三角形光带
            for (int t = 0; t < 2; t++)
            {
                float offset = t == 0 ? 0f : Mathf.PI / 3f;
                for (int i = 0; i < 3; i++)
                {
                    float a0 = offset + i * (Mathf.PI * 2f / 3f);
                    float a1 = offset + ((i + 1) % 3) * (Mathf.PI * 2f / 3f);
                    Vector3 p0 = new Vector3(Mathf.Cos(a0) * 0.89f, 0.065f, Mathf.Sin(a0) * 0.89f);
                    Vector3 p1 = new Vector3(Mathf.Cos(a1) * 0.89f, 0.065f, Mathf.Sin(a1) * 0.89f);
                    AddRibbonQuad(verts, tris, p0, p1, 0.032f);
                }
            }

            // 四方位晶石菱形符标
            for (int i = 0; i < 4; i++)
            {
                float a = i * (Mathf.PI * 0.5f);
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 side = new Vector3(-dir.z, 0f, dir.x);
                Vector3 c = dir * 0.77f + Vector3.up * 0.075f;
                AddDoubleSidedDiamond(verts, tris, c + dir * 0.11f, c + side * 0.07f, c - dir * 0.11f, c - side * 0.07f);
            }

            var mesh = new Mesh();
            mesh.name = "dd_seal_rune";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_sealMesh = mesh;
            return s_sealMesh;
        }

        /// <summary>能量光柱单位网格（沿 +Z 轴 z∈[0, 1]，半径 0.5f 的 12 棱锥柱）。</summary>
        public static Mesh GetOrCreateBeamMesh()
        {
            if (s_beamMesh != null) return s_beamMesh;

            const int seg = 12;
            float rNear = 0.50f;
            float rFar = 0.34f;
            var verts = new List<Vector3>();
            var tris = new List<int>();

            for (int i = 0; i <= seg; i++)
            {
                float ang = (i / (float)seg) * Mathf.PI * 2f;
                float cx = Mathf.Cos(ang);
                float cy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx * rNear, cy * rNear, 0f));
                verts.Add(new Vector3(cx * rFar, cy * rFar, 1f));
                if (i < seg)
                {
                    int b = i * 2;
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b + 2); tris.Add(b + 1); tris.Add(b + 3);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                    tris.Add(b + 2); tris.Add(b + 3); tris.Add(b + 1);
                }
            }

            var mesh = new Mesh();
            mesh.name = "dd_beam_cylinder";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_beamMesh = mesh;
            return s_beamMesh;
        }

        /// <summary>扇形扫掠光波网格（XZ 平面沿 +Z 展开，按 5° 分桶缓存）。</summary>
        public static Mesh GetOrCreateConeSectorMesh(float totalAngleDeg)
        {
            int bucket = Mathf.Clamp(Mathf.RoundToInt(totalAngleDeg / 5f) * 5, 15, 360);
            Mesh cached;
            if (s_coneMeshes.TryGetValue(bucket, out cached) && cached != null) return cached;

            const int seg = 20;
            float halfRad = (bucket * 0.5f) * Mathf.Deg2Rad;
            float innerR = 0.18f;
            float rimR = 0.86f;
            float outerR = 1.00f;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            // 地面扇形主面 + 边缘立体弧堤（双面可见）
            for (int i = 0; i <= seg; i++)
            {
                float t = -halfRad + (2f * halfRad) * (i / (float)seg);
                float sx = Mathf.Sin(t);
                float cz = Mathf.Cos(t);
                verts.Add(new Vector3(sx * innerR, 0.05f, cz * innerR));
                verts.Add(new Vector3(sx * rimR, 0.08f, cz * rimR));
                verts.Add(new Vector3(sx * outerR, 0.24f, cz * outerR));
                if (i < seg)
                {
                    int b = i * 3;
                    int n = (i + 1) * 3;
                    // 内扇区 (0, 1)
                    tris.Add(b); tris.Add(b + 1); tris.Add(n);
                    tris.Add(n); tris.Add(b + 1); tris.Add(n + 1);
                    tris.Add(b); tris.Add(n); tris.Add(b + 1);
                    tris.Add(n); tris.Add(n + 1); tris.Add(b + 1);
                    // 前缘高亮光弧 (1, 2)
                    tris.Add(b + 1); tris.Add(b + 2); tris.Add(n + 1);
                    tris.Add(n + 1); tris.Add(b + 2); tris.Add(n + 2);
                    tris.Add(b + 1); tris.Add(n + 1); tris.Add(b + 2);
                    tris.Add(n + 1); tris.Add(n + 2); tris.Add(b + 2);
                }
            }

            var mesh = new Mesh();
            mesh.name = "dd_cone_sector_" + bucket;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_coneMeshes[bucket] = mesh;
            return mesh;
        }

        /// <summary>隆起尖刺/光壁网格（沿 X 轴 [-1.5, 1.5]，高度 [0, 1]）。</summary>
        public static Mesh GetOrCreateWallSpikeClusterMesh()
        {
            if (s_wallSpikeClusterMesh != null) return s_wallSpikeClusterMesh;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            float[] xs = { -1.25f, -0.62f, 0f, 0.62f, 1.25f };
            float[] hs = { 0.58f, 0.82f, 1.00f, 0.82f, 0.58f };
            float[] ws = { 0.24f, 0.28f, 0.34f, 0.28f, 0.24f };
            for (int i = 0; i < xs.Length; i++)
            {
                AddPyramidSpike(verts, tris, new Vector3(xs[i], 0f, 0f), ws[i], hs[i], ws[i] * 0.7f);
            }

            var mesh = new Mesh();
            mesh.name = "dd_wall_spikes";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_wallSpikeClusterMesh = mesh;
            return s_wallSpikeClusterMesh;
        }

        /// <summary>锐利枪锋 / 穿透箭矢网格（沿 +Z 轴指向前方）。</summary>
        public static Mesh GetOrCreateLanceTipMesh()
        {
            if (s_lanceTipMesh != null) return s_lanceTipMesh;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            Vector3 tip = new Vector3(0f, 0f, 1.0f);
            Vector3 tail = new Vector3(0f, 0f, -0.55f);
            Vector3 top = new Vector3(0f, 0.16f, 0.18f);
            Vector3 bot = new Vector3(0f, -0.16f, 0.18f);
            Vector3 left = new Vector3(-0.22f, 0f, 0.18f);
            Vector3 right = new Vector3(0.22f, 0f, 0.18f);

            AddDoubleSidedTri(verts, tris, tip, top, right);
            AddDoubleSidedTri(verts, tris, tip, right, bot);
            AddDoubleSidedTri(verts, tris, tip, bot, left);
            AddDoubleSidedTri(verts, tris, tip, left, top);

            AddDoubleSidedTri(verts, tris, tail, right, top);
            AddDoubleSidedTri(verts, tris, tail, bot, right);
            AddDoubleSidedTri(verts, tris, tail, left, bot);
            AddDoubleSidedTri(verts, tris, tail, top, left);

            var mesh = new Mesh();
            mesh.name = "dd_lance_tip";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_lanceTipMesh = mesh;
            return s_lanceTipMesh;
        }

        /// <summary>弧形护盾光壁网格（面向 +Z 弧形屏障）。</summary>
        public static Mesh GetOrCreateShieldArcMesh()
        {
            if (s_shieldArcMesh != null) return s_shieldArcMesh;

            const int seg = 10;
            float halfAngle = 48f * Mathf.Deg2Rad;
            float r = 1.05f;
            float h = 1.45f;
            var verts = new List<Vector3>();
            var tris = new List<int>();

            for (int i = 0; i <= seg; i++)
            {
                float t = i / (float)seg;
                float a = -halfAngle + (2f * halfAngle) * t;
                float edgeShrink = 1f - 0.30f * Mathf.Abs(t - 0.5f) * 2f;
                float x = Mathf.Sin(a) * r;
                float z = Mathf.Cos(a) * r;
                float yBot = 0.25f + (1f - edgeShrink) * 0.35f;
                float yTop = yBot + h * edgeShrink;
                verts.Add(new Vector3(x, yBot, z));
                verts.Add(new Vector3(x, yTop, z));
                if (i < seg)
                {
                    int b = i * 2;
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b + 2); tris.Add(b + 1); tris.Add(b + 3);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                    tris.Add(b + 2); tris.Add(b + 3); tris.Add(b + 1);
                }
            }

            var mesh = new Mesh();
            mesh.name = "dd_shield_arc";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_shieldArcMesh = mesh;
            return s_shieldArcMesh;
        }

        /// <summary>交叉直线光带网格（沿 +Z 轴 z∈[0, 1]）。</summary>
        public static Mesh GetOrCreateLineRibbonMesh()
        {
            if (s_lineRibbonMesh != null) return s_lineRibbonMesh;

            var verts = new List<Vector3>();
            var tris = new List<int>();

            // 水平光带 + 垂直十字光带（3D 全视角可见）
            AddDoubleSidedDiamond(verts, tris,
                new Vector3(0f, 0f, 1f),
                new Vector3(0.45f, 0f, 0.22f),
                new Vector3(0f, 0f, 0f),
                new Vector3(-0.45f, 0f, 0.22f));
            AddDoubleSidedDiamond(verts, tris,
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0.38f, 0.22f),
                new Vector3(0f, 0f, 0f),
                new Vector3(0f, -0.38f, 0.22f));

            var mesh = new Mesh();
            mesh.name = "dd_line_ribbon";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_lineRibbonMesh = mesh;
            return s_lineRibbonMesh;
        }

        // --------------------------------------------------------------------------------------------
        // Stage C（2026-12-20）：瞄准预览带 UV 皮肤网格（旧 torus/coneSector/lineRibbon 全部保留不删，
        // 其它系统仍在用）。以下两份只服务 AimFeedbackPreview，纹理由 SoulRingVisual body 材质采样。
        // --------------------------------------------------------------------------------------------

        /// <summary>
        /// 瞄准预览线带（skeleton_line 贴图）：X∈[-0.5,0.5] 为宽、Z∈[0,1] 为长（起点在施法者）；
        /// UV U 沿长度铺满（0→1），V 取横带内容区 0.38~0.62（原横带图内容约 0.426~0.576，裁带区避免黑边把纹样压太细）。
        /// 共享只读缓存（与 instant 同名网格分开：instant 每发自建自毁，预览常驻共享缓存）。
        /// </summary>
        public static Mesh GetOrCreateAimPreviewLineMesh()
        {
            if (s_aimPreviewLineMesh != null) return s_aimPreviewLineMesh;
            var verts = new List<Vector3>(4);
            var uvs = new List<Vector2>(4);
            var tris = new List<int>(6);
            verts.Add(new Vector3(-0.5f, 0f, 0f));
            verts.Add(new Vector3( 0.5f, 0f, 0f));
            verts.Add(new Vector3(-0.5f, 0f, 1f));
            verts.Add(new Vector3( 0.5f, 0f, 1f));
            uvs.Add(new Vector2(0f, 0.38f));
            uvs.Add(new Vector2(0f, 0.62f));
            uvs.Add(new Vector2(1f, 0.38f));
            uvs.Add(new Vector2(1f, 0.62f));
            tris.Add(0); tris.Add(2); tris.Add(1);
            tris.Add(1); tris.Add(2); tris.Add(3);
            var mesh = new Mesh();
            mesh.name = "dd_aim_preview_line_uv";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_aimPreviewLineMesh = mesh;
            return s_aimPreviewLineMesh;
        }

        /// <summary>
        /// 瞄准预览扇面（skeleton_cone 贴图）：顶点 = 扇心（原点）、半径 1、张角沿 +Z 对称展开；
        /// 沿用既有按 5° 分桶缓存的做法。UV 映射贴合 skeleton_cone 纹样内容框（U 0.052~0.950 / V 0.145~0.868）。
        /// </summary>
        public static Mesh GetOrCreateAimPreviewConeMesh(float totalAngleDeg)
        {
            int bucket = Mathf.Clamp(Mathf.RoundToInt(totalAngleDeg / 5f) * 5, 15, 360);
            Mesh cached;
            if (s_aimPreviewConeMeshes.TryGetValue(bucket, out cached) && cached != null) return cached;

            const int seg = 24;
            const float uMin = 0.052f;
            const float uMax = 0.950f;
            const float vMin = 0.145f;
            const float vMax = 0.868f;
            float halfRad = (bucket * 0.5f) * Mathf.Deg2Rad;
            var verts = new List<Vector3>(seg + 2);
            var uvs = new List<Vector2>(seg + 2);
            var tris = new List<int>(seg * 3);
            verts.Add(Vector3.zero);
            uvs.Add(new Vector2(0.5f, vMin));
            for (int i = 0; i <= seg; i++)
            {
                float f = i / (float)seg;
                float t = -halfRad + (2f * halfRad) * f;
                verts.Add(new Vector3(Mathf.Sin(t), 0f, Mathf.Cos(t)));
                uvs.Add(new Vector2(Mathf.Lerp(uMin, uMax, f), vMax));
            }
            for (int i = 0; i < seg; i++)
            {
                int b = i + 1;
                tris.Add(0); tris.Add(b); tris.Add(b + 1);
            }
            var mesh = new Mesh();
            mesh.name = "dd_aim_preview_cone_uv_" + bucket;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_aimPreviewConeMeshes[bucket] = mesh;
            return mesh;
        }

        /// <summary>
        /// 第一梯队及全武魂差异化幻影/法器造型构建器。
        /// <para><b>器武魂族（G6c）：原版武器模型克隆</b>——禁令区口径（规格书 §0.2「3D 实体禁用代码自拼几何」），
        /// 走现成入口 <see cref="SkillProjectiles.CreateSwordVisual"/> + 78 条武器白名单按武魂族映射
        /// （<see cref="SkillVanillaWeaponCatalog.TryPhantomWeaponFor"/>）；取件失败才回落到旧程序化轮廓（唯一豁免边，
        /// 且告警一次）。</para>
        /// <para><b>兽/Boss/鼎/护甲/盾：自拼分支原样保留</b>（G6d 另片，不静默半改）。</para>
        /// <para><b>材质契约（三个调用方 DdPhantomVfx/DdOrbitAuraVfx/DdCauldronVfx 共用）</b>：本构建器一律用调用方传入的
        /// 统一材质（它们自己在 OnDestroy 里 Destroy 它），所以克隆件也必须**直赋这份材质**——本文件内**不 new Material、
        /// 不 CloneTintedMaterial**（否则调用方那一次 Destroy 覆盖不到 ⇒ 泄漏）。</para>
        /// </summary>
        public static GameObject CreateWuhunPhantomVisual(string wuhunId, Material mat, float scale)
        {
            string wid = string.IsNullOrEmpty(wuhunId) ? "" : wuhunId.Trim().ToUpperInvariant();
            var root = new GameObject("dd_phantom_" + (wid.Length > 0 ? wid : "generic"));

            string weaponPrefab;
            if (SkillVanillaWeaponCatalog.TryPhantomWeaponFor(wid, out weaponPrefab))
            {
                // 正常路径：器武魂 = 原版武器模型克隆（零新管线，纯消费现成入口）
                if (!TryBuildVanillaWeaponPhantom(root, wid, weaponPrefab, mat))
                {
                    // 紧急回落（禁令唯一豁免边）：取件失败时保留旧程序化轮廓，告警已在 TryBuild… 内去过重
                    BuildProceduralPhantom(root, wid, mat);
                }
            }
            else
            {
                // 兽/Boss/鼎/护甲/盾（G6d 另片）：自拼分支原样保留
                BuildProceduralPhantom(root, wid, mat);
            }

            root.transform.localScale = Vector3.one * Mathf.Max(0.2f, scale);
            return root;
        }

        /// <summary>
        /// 器武魂剪影的武器模型缩放常量（G6c）。
        /// 口径：旧自拼武器轮廓局部高≈2.25m（剑 2.0 + 护手/柄，枪/锤同量级），原版单手武器模型典型长度≈1.0–1.1m
        /// ⇒ 取 2.0 让剪影总高与旧轮廓同量级（真正的世界尺寸仍由调用方 `0.65/0.36/0.68 × scale` 决定，本常量只对齐
        /// 「模型自身长度 → 旧轮廓局部高度」这一层）。端内目检要调观感 ⇒ 只改这一处。
        /// </summary>
        private const float PhantomWeaponScale = 2.0f;

        /// <summary>器武魂剪影回落告警去重表（key = 武魂 id | prefab；见 <see cref="WarnPhantomFallbackOnce"/>）。</summary>
        private static readonly HashSet<string> s_warnedPhantomFallback = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 器武魂剪影接入原版武器模型（G6c）。
        /// 消费现成入口 <see cref="SkillProjectiles.CreateSwordVisual"/>（内部链：钉死白名单 prefab → 手持武器 →
        /// 武魂兜底 → 程序化轮廓），命中克隆后**回收掉克隆件的临时材质实例**，再把调用方传入的共享 glow 材质直赋给
        /// 每个渲染器（剪影 = 发光轮廓，美术语义不变）。
        /// 返回 false = 没接上 ⇒ 调用方走旧程序化轮廓（告警已在本方法内发且去重）。
        /// </summary>
        private static bool TryBuildVanillaWeaponPhantom(GameObject root, string wid, string weaponPrefab, Material mat)
        {
            if (root == null || string.IsNullOrEmpty(weaponPrefab)) return false;
            GameObject weapon = null;
            try
            {
                // 先自查一次存在性：CreateSwordVisual 在「钉死件取不到」时会退到**玩家手持武器**，那会把剪影换成
                // 玩家当前那把武器（族别错乱）；剪影要的是族别钉死的原版模型，所以取不到就直接回落并告警。
                var zns = ZNetScene.instance;
                var prefab = zns != null ? zns.GetPrefab(weaponPrefab) : null;
                if (prefab == null)
                {
                    WarnPhantomFallbackOnce(wid, weaponPrefab, "ZNetScene 未登记该原版武器 prefab");
                    return false;
                }

                // color 只喂给 CreateSwordVisual 内部那份**随即被回收**的临时材质；剪影发光色最终只由 mat 决定
                weapon = SkillProjectiles.CreateSwordVisual(root.transform, Color.white, PhantomWeaponScale, weaponPrefab);
                if (weapon == null)
                {
                    WarnPhantomFallbackOnce(wid, weaponPrefab, "构建器返回 null");
                    return false;
                }

                // 克隆命中判据：CloneRenderers 造的部件名恒为 "part_N"（全仓唯一来源）；
                // 一个都没有 ⇒ 走的是 CreateSwordVisual 自己的程序化兜底，不是原版模型。
                var renderers = weapon.GetComponentsInChildren<MeshRenderer>(true);
                int parts = 0;
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r != null && r.gameObject.name.StartsWith("part_", StringComparison.Ordinal)) parts++;
                }
                if (parts <= 0)
                {
                    WarnPhantomFallbackOnce(wid, weaponPrefab, "原版模型无可用网格");
                    DiscardWeaponClone(weapon);
                    return false;
                }

                if (mat != null)
                {
                    // 材质契约铁律：先把 CloneRenderers/CloneTintedMaterial 造出来的临时实例整棵回收（不回收 = 泄漏，
                    // 调用方的 Destroy(_mat) 覆盖不到它们），再逐渲染器直赋调用方那份共享材质。
                    SkillProjectiles.DestroyClonedMaterials(weapon);
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        var r = renderers[i];
                        if (r != null) r.sharedMaterial = mat;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                // 本 catch 必须**自己**打日志（Gate b「silent catch」棘轮的判据：catch 块内要有
                // Log/LogWarning… 直接调用）——去重槽走同一张表，不因走 helper 就变成静默吞
                if (TakePhantomFallbackWarnSlot(wid, weaponPrefab))
                {
                    DouluoPlugin.Log.LogWarning(PhantomFallbackMessage(wid, weaponPrefab, "接入异常：" + e.Message));
                }
                DiscardWeaponClone(weapon);
                return false;
            }
        }

        /// <summary>
        /// 丢掉一棵没接上的武器克隆子树：先回收它自带的材质实例（<see cref="SkillProjectiles.CreateSwordVisual"/> 内部
        /// new 的），再停用 + 销毁，避免与紧随其后的程序化回落轮廓同帧叠着渲染。
        /// </summary>
        private static void DiscardWeaponClone(GameObject weapon)
        {
            if (weapon == null) return;
            SkillProjectiles.DestroyClonedMaterials(weapon);
            weapon.SetActive(false);
            UnityEngine.Object.Destroy(weapon);
        }

        /// <summary>
        /// 器武魂剪影回落告警的去重槽：每 (武魂, prefab) 只喊一次。
        /// **先判日志通道再占槽**（S4 教训：先 Add 会把槽白吃一次）；返回 true = 本组合还没喊过、且日志可用，
        /// 调用方负责真正打日志（这样「回落到程序化」与「接入异常」两条路也能共用同一张去重表）。
        /// </summary>
        private static bool TakePhantomFallbackWarnSlot(string wid, string weaponPrefab)
        {
            if (DouluoPlugin.Log == null) return false;
            return s_warnedPhantomFallback.Add((wid ?? "") + "|" + (weaponPrefab ?? ""));
        }

        /// <summary>告警文案单源（两条告警口只差一个 detail 词）。</summary>
        private static string PhantomFallbackMessage(string wid, string weaponPrefab, string detail)
        {
            return "[WuhunPhantom] 武魂剪影 " + (string.IsNullOrEmpty(wid) ? "generic" : wid)
                + " 的原版武器模型 '" + weaponPrefab + "' " + detail + "，已回退程序化轮廓";
        }

        /// <summary>器武魂剪影回落告警闸（三条正常失败口共用）：去重表在 <see cref="TakePhantomFallbackWarnSlot"/>。</summary>
        private static void WarnPhantomFallbackOnce(string wid, string weaponPrefab, string reason)
        {
            if (!TakePhantomFallbackWarnSlot(wid, weaponPrefab)) return;
            DouluoPlugin.Log.LogWarning(PhantomFallbackMessage(wid, weaponPrefab, "没接上（" + reason + "）"));
        }

        /// <summary>
        /// 旧程序化轮廓（G6c 之后只剩两条入口：非器武魂族走原样保留；器武魂取件失败走紧急回落）。
        /// 支持 W04 长枪 / W07 弓 / W10 法杖 / W11-W13+W18 盾甲 / W22 灵肴鼎 / B05 霜龙 / S01~S08 Boss 与其余器/兽武魂。
        /// 使用调用方传入的统一材质，方便外层组件在销毁时统一释放材质资源。
        /// </summary>
        private static void BuildProceduralPhantom(GameObject root, string wid, Material mat)
        {
            if (wid == "W04" || wid == "W05")
            {
                AddPrimitivePart(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 1.0f, 0f), new Vector3(0.06f, 1.1f, 0.06f), Quaternion.identity, mat);
                AddMeshPart(root.transform, "spear_tip", GetOrCreateLanceTipMesh(), new Vector3(0f, 2.2f, 0f), new Vector3(0.75f, 0.75f, 0.9f), Quaternion.Euler(-90f, 0f, 0f), mat);
                if (wid == "W05")
                {
                    AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.18f, 2.05f, 0f), new Vector3(0.36f, 0.42f, 0.04f), Quaternion.Euler(0f, 0f, -18f), mat);
                }
            }
            else if (wid == "W07" || wid == "W08")
            {
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.45f, 0.12f), new Vector3(0.08f, 0.85f, 0.08f), Quaternion.Euler(28f, 0f, 0f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.72f, 0.12f), new Vector3(0.08f, 0.85f, 0.08f), Quaternion.Euler(-28f, 0f, 0f), mat);
                AddMeshPart(root.transform, "arrow", GetOrCreateLanceTipMesh(), new Vector3(0f, 1.1f, 0.25f), new Vector3(0.45f, 0.45f, 0.9f), Quaternion.identity, mat);
                if (wid == "W08")
                {
                    AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.14f, 0.14f, 0.95f), Quaternion.identity, mat);
                }
            }
            else if (wid == "W10")
            {
                AddPrimitivePart(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.07f, 0.95f, 0.07f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Sphere, new Vector3(0f, 2.15f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Quaternion.identity, mat);
                AddMeshPart(root.transform, "halo", GetOrCreateUnitTorusMesh(), new Vector3(0f, 2.15f, 0f), Vector3.one * 0.48f, Quaternion.Euler(65f, 0f, 0f), mat);
            }
            else if (wid == "W11" || wid == "W12" || wid == "W13" || wid == "W18")
            {
                AddMeshPart(root.transform, "shield_shell", GetOrCreateShieldArcMesh(), new Vector3(0f, 0.2f, -0.55f), new Vector3(0.85f, 0.85f, 0.85f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0.42f), new Vector3(0.32f, 0.52f, 0.10f), Quaternion.Euler(0f, 0f, 45f), mat);
            }
            else if (wid == "W22")
            {
                // 灵肴鼎：三足 + 鼎腹 + 鼎耳环
                AddPrimitivePart(root.transform, PrimitiveType.Sphere, new Vector3(0f, 0.72f, 0f), new Vector3(0.85f, 0.62f, 0.85f), Quaternion.identity, mat);
                AddMeshPart(root.transform, "rim", GetOrCreateUnitTorusMesh(), new Vector3(0f, 0.98f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Quaternion.identity, mat);
                for (int leg = 0; leg < 3; leg++)
                {
                    float ang = leg * 120f * Mathf.Deg2Rad;
                    AddPrimitivePart(root.transform, PrimitiveType.Cylinder,
                        new Vector3(Mathf.Cos(ang) * 0.28f, 0.28f, Mathf.Sin(ang) * 0.28f),
                        new Vector3(0.11f, 0.28f, 0.11f),
                        Quaternion.Euler(Mathf.Sin(ang) * 14f, 0f, -Mathf.Cos(ang) * 14f), mat);
                }
            }
            else if (wid == "W02" || wid == "W20")
            {
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.0f, 0f), new Vector3(0.09f, 1.8f, 0.09f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.28f, 1.5f, 0f), new Vector3(0.58f, 0.52f, 0.07f), Quaternion.identity, mat);
                if (wid == "W20")
                {
                    AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(-0.28f, 1.5f, 0f), new Vector3(0.58f, 0.52f, 0.07f), Quaternion.identity, mat);
                }
            }
            else if (wid == "W03" || wid == "W21")
            {
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.95f, 0f), new Vector3(0.09f, 1.7f, 0.09f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.65f, 0f), new Vector3(0.75f, 0.42f, 0.44f), Quaternion.identity, mat);
            }
            else if (wid == "B05" || wid == "S04" || wid == "S07")
            {
                // 龙类武魂：龙躯 + 角首 + 双展翼
                AddPrimitivePart(root.transform, PrimitiveType.Capsule, new Vector3(0f, 0.95f, 0f), new Vector3(0.50f, 0.72f, 0.50f), Quaternion.Euler(18f, 0f, 0f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Sphere, new Vector3(0f, 1.78f, 0.26f), new Vector3(0.42f, 0.36f, 0.55f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.62f, 1.35f, -0.15f), new Vector3(0.95f, 0.06f, 0.55f), Quaternion.Euler(12f, -20f, 22f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(-0.62f, 1.35f, -0.15f), new Vector3(0.95f, 0.06f, 0.55f), Quaternion.Euler(12f, 20f, -22f), mat);
            }
            else if (wid == "S06")
            {
                // 虫群女王：核心躯体 + 四枚晶翼
                AddPrimitivePart(root.transform, PrimitiveType.Capsule, new Vector3(0f, 1.0f, 0f), new Vector3(0.32f, 0.55f, 0.32f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.46f, 1.28f, -0.08f), new Vector3(0.72f, 0.04f, 0.28f), Quaternion.Euler(0f, -15f, 26f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(-0.46f, 1.28f, -0.08f), new Vector3(0.72f, 0.04f, 0.28f), Quaternion.Euler(0f, 15f, -26f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.40f, 0.92f, -0.08f), new Vector3(0.58f, 0.04f, 0.22f), Quaternion.Euler(0f, -18f, -16f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(-0.40f, 0.92f, -0.08f), new Vector3(0.58f, 0.04f, 0.22f), Quaternion.Euler(0f, 18f, 16f), mat);
            }
            else if (wid == "S02")
            {
                // 古树图腾：主干 + 枝桠 + 冠环
                AddPrimitivePart(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.34f, 0.95f, 0.34f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cylinder, new Vector3(0.38f, 1.55f, 0f), new Vector3(0.14f, 0.55f, 0.14f), Quaternion.Euler(0f, 0f, -35f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cylinder, new Vector3(-0.38f, 1.55f, 0f), new Vector3(0.14f, 0.55f, 0.14f), Quaternion.Euler(0f, 0f, 35f), mat);
                AddMeshPart(root.transform, "crown", GetOrCreateUnitTorusMesh(), new Vector3(0f, 1.85f, 0f), Vector3.one * 0.65f, Quaternion.identity, mat);
            }
            else if (wid.StartsWith("B", StringComparison.Ordinal) || wid.StartsWith("S", StringComparison.Ordinal))
            {
                // 兽/Boss 武魂通用强化轮廓：体躯 + 双角兽首 + 脊刺
                AddPrimitivePart(root.transform, PrimitiveType.Capsule, new Vector3(0f, 0.85f, 0f), new Vector3(0.52f, 0.68f, 0.52f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Sphere, new Vector3(0f, 1.62f, 0.12f), new Vector3(0.42f, 0.38f, 0.46f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0.18f, 1.88f, 0.12f), new Vector3(0.08f, 0.30f, 0.08f), Quaternion.Euler(0f, 0f, -20f), mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(-0.18f, 1.88f, 0.12f), new Vector3(0.08f, 0.30f, 0.08f), Quaternion.Euler(0f, 0f, 20f), mat);
            }
            else
            {
                // 剑系 / 通用武器虚影
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.15f, 0f), new Vector3(0.12f, 2.0f, 0.04f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.25f, 0f), new Vector3(0.55f, 0.08f, 0.10f), Quaternion.identity, mat);
                AddPrimitivePart(root.transform, PrimitiveType.Cube, new Vector3(0f, -0.05f, 0f), new Vector3(0.09f, 0.42f, 0.09f), Quaternion.identity, mat);
            }
        }

        private static void AddPrimitivePart(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
        }

        private static void AddMeshPart(Transform parent, string name, Mesh mesh, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
        }

        private static void AddRingBand(List<Vector3> verts, List<int> tris, float rIn, float rOut, int seg, float y)
        {
            int start = verts.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = (i / (float)seg) * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts.Add(new Vector3(c * rIn, y, s * rIn));
                verts.Add(new Vector3(c * rOut, y, s * rOut));
                if (i < seg)
                {
                    int b = start + i * 2;
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b + 2); tris.Add(b + 1); tris.Add(b + 3);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 1);
                    tris.Add(b + 2); tris.Add(b + 3); tris.Add(b + 1);
                }
            }
        }

        // ============================================================================================
        // visual4 ②③：范围指示器的**描边件网格**（扇形 = 前缘弧 + 两条直边；线 = 中空菱形）。
        //
        // 【Stage C 注】本段描边网格生成器仅保留为旧工具资产（AimFeedbackPreview 已改 skeleton 纹样皮肤，不再消费）；
        // 与填充件的关系（2026-12-05 尘拍板起，历史口径）：
        //   · 扇形/线形的**内部必须透空**——填充件在渲染层被显隐闸关掉（AimFeedbackPreview 的
        //     `_areaRenderer.enabled`，语义单源 AimFeedbackRules.ProjectionFillAlpha = 0）；
        //   · 所以描边件不再是「填充件的装饰」，而是这两个形状**唯一可见的几何**。
        //
        // 线宽口径（本批核心改动）：**固定世界米宽** <see cref="AimFeedbackRules.IndicatorEdgeWidthMeters"/>。
        //   旧版是「比例带」（网格单位 0.02 再乘父节点缩放）⇒ 4.5m 半径的锥前缘 9cm 粗、瞄准远近不同粗细还变。
        //   现在这里直接**按米生成几何**（半径/长度/宽度都是真实米数），父节点缩放必须由调用方补偿成 1
        //   （AimFeedbackPreview 把描边件挂在独立 TRS 上，见该文件 PlaceArea 注释）。
        //
        // 两件都**不写 UV**（走 ProcAssets.GetRangeWireMaterial；写了 UV 会让带贴图的兜底粒子材质在无 UV
        // 顶点上采到透明纹素 = 整件隐形，这正是 G2 端内回归的根因，勿回退）。
        // ============================================================================================

        private static readonly Dictionary<int, Mesh> s_coneOutlineMeshes = new Dictionary<int, Mesh>();
        private static readonly Dictionary<int, Mesh> s_lineOutlineMeshes = new Dictionary<int, Mesh>();

        /// <summary>
        /// 几何尺寸量化步长（米）：缓存键按此取整，避免「每帧瞄准点变一点就新建一份网格」。
        /// 取 0.1m 的理由：描边件是锥/线形投影**唯一可见的几何**（填充件已关），量化误差直接落在显示边界上
        /// ⇒ 0.1m 桶 = 最多 5cm 偏差（25m 射程 0.2%，肉眼不可辨），远优于 0.25m 桶的 12.5cm。
        /// </summary>
        private const float OutlineSizeQuantum = 0.1f;

        private static int QuantizeSize(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters) || meters <= 0f) return 1;
            int q = Mathf.RoundToInt(meters / OutlineSizeQuantum);
            return q < 1 ? 1 : q;
        }

        /// <summary>
        /// 扇形投影的**描边件**（XZ 平面，双面可见，无 UV，按「张角 5° 桶 + 深度 0.25m 桶」缓存）。
        /// 几何（前缘弧带 + 两条直边，带宽恒 = <see cref="AimFeedbackRules.IndicatorEdgeWidthMeters"/> 米）
        /// 全部来自 Core <see cref="RangeIndicatorGeometryRules.BuildConeOutline"/>，这里只做浮点 → Unity 结构拷贝。
        /// <para><b>米制网格</b>：坐标都是真实米 ⇒ 调用方必须把所在节点的世界缩放压到 1（见 AimFeedbackPreview 的
        /// CompensateOutlineScale）。</para>
        /// </summary>
        public static Mesh GetOrCreateConeOutlineMesh(float totalAngleDeg, float depthMeters)
        {
            int bucket = Mathf.Clamp(Mathf.RoundToInt(totalAngleDeg / 5f) * 5, 15, 360);
            int q = QuantizeSize(depthMeters);
            int key = bucket * 10000 + q;
            Mesh cached;
            if (s_coneOutlineMeshes.TryGetValue(key, out cached) && cached != null) return cached;

            var data = RangeIndicatorGeometryRules.BuildConeOutline(bucket, q * OutlineSizeQuantum);
            var mesh = BuildIndicatorMesh("dd_cone_outline_" + bucket + "_" + q, data);
            s_coneOutlineMeshes[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// 线带投影的**描边件**：**中空菱形**四条边（2026-12-05 尘拍板「矩形是错的」），
        /// 内部完全透空（零面片）。几何来自 Core <see cref="RangeIndicatorGeometryRules.BuildLineRhombus"/>。
        /// <para><b>米制网格</b>：坐标都是真实米 ⇒ 调用方必须把所在节点的世界缩放压到 1。</para>
        /// </summary>
        public static Mesh GetOrCreateLineOutlineMesh(float lengthMeters, float halfWidthMeters)
        {
            int qLen = QuantizeSize(lengthMeters);
            int qHalf = QuantizeSize(halfWidthMeters);
            int key = qLen * 10000 + qHalf;
            Mesh cached;
            if (s_lineOutlineMeshes.TryGetValue(key, out cached) && cached != null) return cached;

            var data = RangeIndicatorGeometryRules.BuildLineRhombus(qLen * OutlineSizeQuantum, qHalf * OutlineSizeQuantum);
            var mesh = BuildIndicatorMesh("dd_line_outline_" + qLen + "_" + qHalf, data);
            s_lineOutlineMeshes[key] = mesh;
            return mesh;
        }

        /// <summary>Core 网格数据 → Unity Mesh（无 UV：走 GetRangeWireMaterial 的线框材质纪律）。</summary>
        private static Mesh BuildIndicatorMesh(string name, IndicatorMeshData data)
        {
            var verts = new List<Vector3>(data.Vertices.Length);
            for (int i = 0; i < data.Vertices.Length; i++)
            {
                verts.Add(new Vector3(data.Vertices[i].X, data.Vertices[i].Y, data.Vertices[i].Z));
            }
            var mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(verts);
            mesh.SetTriangles(new List<int>(data.Triangles), 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>贴地直线段（XZ 平面内的窄带，双面可见）；端点重合时静默跳过（不产生退化三角形）。</summary>
        private static void AddOutlineEdge(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, float halfWidth)
        {
            Vector3 d = b - a;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-8f) return;
            Vector3 side = new Vector3(-d.z, 0f, d.x).normalized * halfWidth;
            AddDoubleSidedDiamond(verts, tris, a - side, a + side, b + side, b - side);
        }

        private static void AddRibbonQuad(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, float halfWidth)
        {
            Vector3 d = b - a;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) return;
            Vector3 side = new Vector3(-d.z, 0f, d.x).normalized * halfWidth;
            AddDoubleSidedDiamond(verts, tris, a - side, a + side, b + side, b - side);
        }

        private static void AddDoubleSidedDiamond(List<Vector3> verts, List<int> tris, Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3)
        {
            int idx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
            tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
        }

        private static void AddDoubleSidedTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        }

        private static void AddPyramidSpike(List<Vector3> verts, List<int> tris, Vector3 baseCenter, float halfW, float height, float halfD)
        {
            Vector3 fl = baseCenter + new Vector3(-halfW, 0f, halfD);
            Vector3 fr = baseCenter + new Vector3(halfW, 0f, halfD);
            Vector3 br = baseCenter + new Vector3(halfW, 0f, -halfD);
            Vector3 bl = baseCenter + new Vector3(-halfW, 0f, -halfD);
            Vector3 tip = baseCenter + new Vector3(0f, height, 0f);
            AddDoubleSidedTri(verts, tris, fl, fr, tip);
            AddDoubleSidedTri(verts, tris, fr, br, tip);
            AddDoubleSidedTri(verts, tris, br, bl, tip);
            AddDoubleSidedTri(verts, tris, bl, fl, tip);
        }
    }

    // 魂环缓慢旋转
    public class DdRingSpin : MonoBehaviour
    {
        private Vector3 basePos;
        private float phase;

        void Start()
        {
            basePos = transform.localPosition;
            phase = UnityEngine.Random.value * 6.28f;
        }

        void Update()
        {
            transform.Rotate(Vector3.up, 90f * Time.deltaTime, Space.Self);
            transform.Rotate(Vector3.forward, 25f * Time.deltaTime, Space.Self);
            transform.localPosition = basePos + Vector3.up * Mathf.Sin(Time.time * 2f + phase) * 0.07f;
        }
    }

    // 虚影跟随玩家
    public class DdSpiritFollow : MonoBehaviour
    {
        public Transform Target;
        public Vector3 Offset = new Vector3(0f, 0.2f, -2.2f);

        void LateUpdate()
        {
            if (Target == null) return;
            transform.position = Target.position + Target.rotation * Offset;
            transform.rotation = Target.rotation;
        }
    }

    // 程序化环形冲击波（专属技能的 nova / 爆发效果，大小可控、颜色可调）
    public class DdNovaRing : MonoBehaviour
    {
        public Material Mat;
        public float Radius = 6f;
        public float Duration = 0.45f;
        public Color Color = Color.white;
        private float t0;

        public static void Spawn(Vector3 pos, Color color, float radius, float duration)
        {
            try
            {
                var go = new GameObject("dd_nova_ring");
                go.transform.position = pos + Vector3.up * 0.45f;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = ProcAssets.GetOrCreateUnitTorusMesh();
                var mr = go.AddComponent<MeshRenderer>();
                var mat = ProcAssets.GetGlowMaterial(color);
                if (mat != null) mr.sharedMaterial = mat;
                var c = go.AddComponent<DdNovaRing>();
                c.Mat = mat;
                c.Radius = radius;
                c.Duration = duration;
                c.Color = color;
                c.t0 = Time.time;
                go.transform.localScale = Vector3.one * 0.4f;
            }
            catch { }
        }

        void Update()
        {
            float t = (Time.time - t0) / Mathf.Max(0.05f, Duration);
            if (t >= 1f) { UnityEngine.Object.Destroy(gameObject); return; }
            float s = Mathf.Lerp(0.4f, Radius, t);
            transform.localScale = new Vector3(s, s, s);
            if (Mat != null)
            {
                var c = Color;
                c.a = Mathf.Lerp(1f, 0f, t);
                try { if (Mat.HasProperty("_Color")) Mat.SetColor("_Color", c); } catch { }
                try { if (Mat.HasProperty("_TintColor")) Mat.SetColor("_TintColor", c); } catch { }
            }
        }

        void OnDestroy()
        {
            if (Mat != null)
            {
                UnityEngine.Object.Destroy(Mat);
                Mat = null;
            }
        }
    }
}