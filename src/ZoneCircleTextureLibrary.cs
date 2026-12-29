using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // 常驻领域 / 陷阱 / 引导 · 旋转法阵特效（Slice 2）—— 贴图加载库（Unity 侧）。
    //
    // 1) 随包素材 `Data/Vfx/<key>.png`（黑底白线占位/AI 图）→ Texture2D.LoadImage → 转成魂环同款格式：
    //    读亮度写进 alpha、RGB 恒 255（与 SoulRingVisual 的贴图格式一致 ⇒ 可直接吃 body/glow 染色体系，
    //    避免「灰阶 × 灰阶双乘变暗」）。
    // 2) 缓存：每 key 只加载一次；共享只读纹理，不随法阵实例销毁（P4：不每帧/每实例造资源）。
    // 3) 缺图/解码失败 ⇒ 一次性告警 + 程序化兜底贴图（简单圆环/星芒，不抛异常、不静默不可见）。
    // 4) 太阳日芒与粒子光点程序化生成并缓存；月相自 Slice 12 起改为实时动态网格（见 ZoneCircleVfx，
    //    本库只提供 1×1 白贴图给无纹理需求层），不再生成月相帧贴图。
    //
    // 纪律：本文件**零 catch 块**（Gate b catch 双棘轮：白名单外零容忍）—— 全部守卫式（File.Exists /
    // LoadImage 返回值 / 判空），不复制任何带 catch 的模板探针（材质探针复用 SoulRingVisual 既有工厂）。
    // ============================================================================================

    /// <summary>旋转法阵贴图库：随包 Vfx PNG 转 alpha 贴图 + 程序化日月层，全部按 key 缓存共享。</summary>
    public static class ZoneCircleTextureLibrary
    {
        private static readonly Dictionary<string, Texture2D> s_textures = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Texture2D> s_tilingTextures = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> s_warnedFallback = new HashSet<string>();
        private static Texture2D s_invalidKeyFallback;
        private static Texture2D s_tilingInvalidKeyFallback;
        private static Texture2D s_sunTexture;
        private static Texture2D s_particleDotTexture;
        private static Texture2D s_whitePixelTexture;

        /// <summary>
        /// 取法阵素材贴图：`Data/Vfx/&lt;key&gt;.png` → 亮度转 alpha（RGB 恒 255）→ 缓存共享。
        /// 键非法/缺图/解码失败 ⇒ 一次性日志告警 + 程序化兜底贴图（不抛异常、不静默不可见）。
        /// </summary>
        public static Texture2D GetVfxTexture(string key)
        {
            if (!VfxCatalog.IsValidKey(key))
            {
                WarnFallbackOnce("invalid_key", "invalid key");
                if (s_invalidKeyFallback == null) s_invalidKeyFallback = BuildFallbackTexture("dd_vfx_fallback_invalid");
                return s_invalidKeyFallback;
            }

            Texture2D cached;
            if (s_textures.TryGetValue(key, out cached) && cached != null) return cached;

            string path = DataPaths.VfxFile(key);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                WarnFallbackOnce(key, "missing");
                Texture2D fallbackMissing = BuildFallbackTexture("dd_vfx_fallback_" + key);
                s_textures[key] = fallbackMissing;
                return fallbackMissing;
            }

            byte[] data = File.ReadAllBytes(path);
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!src.LoadImage(data))
            {
                UnityEngine.Object.Destroy(src);
                WarnFallbackOnce(key, "decode failed");
                Texture2D fallbackDecode = BuildFallbackTexture("dd_vfx_fallback_" + key);
                s_textures[key] = fallbackDecode;
                return fallbackDecode;
            }

            Texture2D converted = ConvertInkToAlpha(src, "dd_vfx_" + key);
            UnityEngine.Object.Destroy(src);
            s_textures[key] = converted;
            return converted;
        }

        /// <summary>
        /// 取可平铺（wrapMode=Repeat）变体贴图：供立体范围特效（RangeVolumeVfx）UV 滚动采样用。
        /// 与 <see cref="GetVfxTexture"/> 同源同格式（亮度转 alpha、RGB 恒 255），单独缓存；不影响常规 Clamp 贴图。
        /// </summary>
        public static Texture2D GetTilingVfxTexture(string key)
        {
            if (!VfxCatalog.IsValidKey(key))
            {
                WarnFallbackOnce("tile_invalid_key", "invalid key");
                if (s_tilingInvalidKeyFallback == null) s_tilingInvalidKeyFallback = BuildFallbackTexture("dd_vfx_fallback_invalid_tile", TextureWrapMode.Repeat);
                return s_tilingInvalidKeyFallback;
            }

            Texture2D cached;
            if (s_tilingTextures.TryGetValue(key, out cached) && cached != null) return cached;

            string path = DataPaths.VfxFile(key);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                WarnFallbackOnce("tile_" + key, "missing");
                Texture2D fallbackMissing = BuildFallbackTexture("dd_vfx_fallback_" + key + "_tile", TextureWrapMode.Repeat);
                s_tilingTextures[key] = fallbackMissing;
                return fallbackMissing;
            }

            byte[] data = File.ReadAllBytes(path);
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!src.LoadImage(data))
            {
                UnityEngine.Object.Destroy(src);
                WarnFallbackOnce("tile_" + key, "decode failed");
                Texture2D fallbackDecode = BuildFallbackTexture("dd_vfx_fallback_" + key + "_tile", TextureWrapMode.Repeat);
                s_tilingTextures[key] = fallbackDecode;
                return fallbackDecode;
            }

            Texture2D converted = ConvertInkToAlpha(src, "dd_vfx_" + key + "_tile", TextureWrapMode.Repeat);
            UnityEngine.Object.Destroy(src);
            s_tilingTextures[key] = converted;
            return converted;
        }

        /// <summary>太阳日芒程序化贴图（12 道放射芒 + 核心盘），缓存共享。</summary>
        public static Texture2D GetSunTexture()
        {
            if (s_sunTexture != null) return s_sunTexture;
            s_sunTexture = BuildSunTexture();
            return s_sunTexture;
        }

        /// <summary>共享 1×1 纯白贴图（白 RGB + alpha=1；给实时月相网格等无纹理需求层配 body 材质用；只建一次）。</summary>
        public static Texture2D GetWhitePixelTexture()
        {
            if (s_whitePixelTexture != null) return s_whitePixelTexture;
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.name = "dd_vfx_white_pixel";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Point;
            tex.SetPixels32(new[] { new Color32(255, 255, 255, 255) });
            tex.Apply(false, true);
            s_whitePixelTexture = tex;
            return tex;
        }

        /// <summary>粒子光点贴图（程序化软圆点，白 RGB + alpha 图案，缓存共享；同魂环格式）。</summary>
        public static Texture2D GetParticleDotTexture()
        {
            if (s_particleDotTexture != null) return s_particleDotTexture;
            s_particleDotTexture = BuildParticleDotTexture();
            return s_particleDotTexture;
        }

        private static void WarnFallbackOnce(string cacheKey, string reason)
        {
            if (!s_warnedFallback.Add(cacheKey)) return;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[ZoneCircleTextureLibrary] vfx texture " + reason + " (" + cacheKey + ") -> procedural fallback");
            }
        }

        // 黑底白线 PNG → 魂环同款格式：RGB 恒 255、亮度写 alpha（原 alpha 若存在则一并乘入）
        private static Texture2D ConvertInkToAlpha(Texture2D src, string name, TextureWrapMode wrapMode = TextureWrapMode.Clamp)
        {
            Color32[] px = src.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                Color32 c = px[i];
                int lum = (c.r * 299 + c.g * 587 + c.b * 114) / 1000;
                int a = (lum * c.a) / 255;
                px[i] = new Color32(255, 255, 255, (byte)a);
            }
            var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true);
            tex.name = name;
            tex.wrapMode = wrapMode;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        // 程序化兜底贴图（缺图/解码失败）：双环 + 12 短辐 + 中心点，黑底白线同格式（RGB 恒 255）
        private static Texture2D BuildFallbackTexture(string name, TextureWrapMode wrapMode = TextureWrapMode.Clamp)
        {
            const int size = 256;
            var px = new Color32[size * size];
            float inv = 1f / (size - 1);
            float seg = Mathf.PI * 2f / 12f;
            for (int py = 0; py < size; py++)
            {
                for (int pxi = 0; pxi < size; pxi++)
                {
                    float u = pxi * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float d = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01((0.035f - Mathf.Abs(d - 0.82f)) / 0.012f);
                    float inner = Mathf.Clamp01((0.025f - Mathf.Abs(d - 0.56f)) / 0.012f) * 0.9f;
                    if (inner > a) a = inner;
                    if (d > 0.58f && d < 0.80f)
                    {
                        float ang = Mathf.Atan2(v, u);
                        float off = Mathf.Abs(Mathf.Repeat(ang + seg * 0.5f, seg) - seg * 0.5f);
                        float spoke = Mathf.Clamp01((0.045f - off) / 0.018f);
                        if (spoke > a) a = spoke;
                    }
                    float center = Mathf.Clamp01((0.10f - d) / 0.02f);
                    if (center > a) a = center;
                    px[py * size + pxi] = new Color32(255, 255, 255, (byte)(a * 255f + 0.5f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = name;
            tex.wrapMode = wrapMode;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        // 软圆点：中心实、边缘平滑淡出（alpha 图案；RGB 恒 255）
        private static Texture2D BuildParticleDotTexture()
        {
            const int size = 64;
            var px = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int pxi = 0; pxi < size; pxi++)
                {
                    float u = pxi * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float d = Mathf.Sqrt(u * u + v * v);
                    float falloff = Mathf.Clamp01(1f - d);
                    float a = falloff * falloff;
                    px[py * size + pxi] = new Color32(255, 255, 255, (byte)(a * 255f + 0.5f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_vfx_particle_dot";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        // 太阳日轮（程序化，白 RGB + alpha）：Slice 7 重画 ——
        // ① 中心留空（d ≤ 0.54 alpha=0）：把太阳中心让给元素徽章（领域徽章叠在太阳中心且与太阳同色 tint，
        //    旧实心核心盘会把同色徽章盖住 ⇒ 看不清）；
        // ② 空心日轮环带 r ∈ [0.54, 0.62]（两缘各 0.02 柔化）；
        // ③ 12 道光芒 d ∈ (0.62, 0.98)：halfWidth = 0.16 × (1 - t) 线性收到 0（尖端收 0 ⇒ 真正尖点，不再留钝头）；
        //    边缘软度 0.012、外缘淡出 (0.98-d)/0.012（硬边保持锐利，去掉旧 0.06 大幅淡出避免磨掉尖端）。
        private static Texture2D BuildSunTexture()
        {
            const int size = 256;
            var px = new Color32[size * size];
            float inv = 1f / (size - 1);
            float seg = Mathf.PI * 2f / 12f;
            for (int py = 0; py < size; py++)
            {
                for (int pxi = 0; pxi < size; pxi++)
                {
                    float u = pxi * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float d = Mathf.Sqrt(u * u + v * v);
                    float a = 0f;
                    // ② 空心日轮环带 r∈[0.54,0.62]，两缘柔化 0.02（d ≤ 0.54 恒为 0）
                    if (d > 0.52f && d < 0.64f)
                    {
                        float ring = Mathf.Clamp01((d - 0.54f) / 0.02f) * Mathf.Clamp01((0.62f - d) / 0.02f);
                        if (ring > a) a = ring;
                    }
                    // ③ 12 道光芒 d∈(0.62,0.98)：尖端收 0 + 硬边
                    if (d > 0.62f && d < 0.98f)
                    {
                        float ang = Mathf.Atan2(v, u);
                        float off = Mathf.Abs(Mathf.Repeat(ang + seg * 0.5f, seg) - seg * 0.5f);
                        float t = Mathf.Clamp01((d - 0.62f) / 0.36f);
                        float halfWidth = 0.16f * (1f - t);
                        if (off < halfWidth)
                        {
                            float edge = Mathf.Clamp01((halfWidth - off) / 0.012f);
                            float fade = Mathf.Clamp01((0.98f - d) / 0.012f);
                            float ray = edge * fade;
                            if (ray > a) a = ray;
                        }
                    }
                    px[py * size + pxi] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f + 0.5f));
                }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_vfx_sun";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}
