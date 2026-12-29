using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 魂环视觉工厂（工单 10 终版：面纹魔法阵悬浮态 + 地面窄槽花纹常驻态双态切换 + 高不透明深艳主体 + 贴身核心光双层结构；
    //   2026-12-01 新增「显示风格」切键（第 3 轮升三档）：新版 = 完整版面纹 + 星芒落地，经典 = 旧面纹 + 旧窄槽雕花落地，
    //   素阵 = 素雅单带面纹 + 素雅落地阵，三套成对切）：
    // - 程序化贴图（RGB 恒白 (255,255,255)、图案只写入 Alpha，杜绝灰度×灰度平方衰减），
    //   均开 mipmap + 三线性 + 各向异性抗远距欠采样；面纹魔法阵单张共享 1024×1024，地面窄槽花纹每桶一张 1024×1024；
    // - body 层（"starburst"）：面纹 = 内同心双细线 + 主环 + 双股正弦编织线 + 16 花瓣节点 + 四向双层中空剑刺 + 45°×4 三叶短芒
    //   + 外框细线 + 48 扇区古文铭文带；地面常驻 = 照日式 AR 魔法阵参考图重画的**尖锐**霓虹描边魔法阵（精修 4：
    //   双平行 2texel 锐线夹饰件 + 32 锐星芒/鸢尾饰（中央尖瓣 + 两侧外撇短瓣 + 硬菱形核 + 贯穿径向长针）+ 8 大锚两档节奏
    //   + 点列/三角齿/三条 hairline/内外护边全硬边；纹样丰富度随半径桶递进，带宽 8.8cm），
    //   alpha 混合模板克隆，只写 _TintColor 并内置 LegacyParticleDouble=0.5 抵消 legacy 粒子片元 2× 倍增（绝不写 _Color 防双乘）；
    // - glow 层（"glow"）：面纹 = 仅贴面纹主环中心（归一化 0.778）一圈极窄锐利加色核心光（σ=0.008、纹理峰值 0.12）；
    //   地面常驻 = 4 桶各一张（rim 取带宽心 0.90、σ_b=max(0.25·w_b, 0.0078)、peak 0.12、hardCut=0.90+w_b 带外硬切）；
    //   真加色模板克隆，_Color 原值直写（不得乘 0.5）；面纹 r>=0.820 / 地面 r>=0.90+w_b 硬切归零——绝无外光晕裙；
    //   地面与面纹的 glow 主纹理必须与体纹理**同帧同一个 if 块**切换（错帧会把 rim 留在 0.778/0.90=0.864R 处）；
    // - 双层共用共享单位盘网格，缩放单一真源 SoulRingVisual.ApplyDiscScale；
    // - 单位盘按 1f/BandCenterNorm（面纹 0.80 → 1.25）或 1f/GroundBandCenterNorm（地面 0.90）放大：
    //   传入 radius / pose.RadiusMeters 精确等于可见环带中心在世界中的真实半径；
    // - 双态切换：DdSoulRingOrbitController 按 CollapseWeight >= 0.92（环接近落位）从面纹切地面窄槽贴图并同步换带心与缩放。
    // - 显示风格（cfg [魂环] 显示风格，BindLocal 每人自选）：**三档**（新版 / 经典 / 素阵）由四个选择器
    //   （PickFaceBodyTexture / PickFaceGlowTexture / PickGroundBodyTexture / PickGroundGlowTexture）唯一读取；
    //   经典落地态 glow 渲染器每帧按风格隐藏（旧族无 glow），新版/素阵各有自己的 4 桶核心光（peak 0.12 / 0.08）；
    //   贴图族切换与 glow 显隐在同一个同步块 / 同一帧内完成，避免 rim 落在错误的归一化半径上。
    // 兼容契约：Create(Color, radius) 返回可自由 SetParent 的裸 root；地面掉落物（RingItemVisual）继续使用 0.70m 悬浮模型
    // （面纹盘 + 极窄贴身 glow；贴图按 cfg [魂环] 显示风格 取族，见 Create 注释）。
    public static class SoulRingVisual
    {
        // 外光晕盘半径倍率：固定 1.0——加色核心光绝不超出主体环带外缘（贴图与单位盘网格按半径 1 构建，
        // 实际半径由实例缩放决定；贴图/网格为共享只读资源，不随环销毁）
        public const float GlowRadiusScale = 1.0f;
        // 面纹魔法阵可见环带中心所在的归一化纹理半径：主环围绕 0.765..0.790 布局（带心 0.80），单位盘按
        // 1f/BandCenterNorm = 1.25 放大后，传入的 radius / pose.RadiusMeters 精确等于可见环带中心在世界中的真实半径
        public const float BandCenterNorm = 0.80f;
        // 地面窄槽花纹的可见槽心归一化纹理半径（窄槽围绕 0.90 布局），缩放换算同理
        public const float GroundBandCenterNorm = 0.90f;
        private const float DiscScaleFactor = 1f / BandCenterNorm; // =1.25：贴图带心 0.80 落到单位盘半径 1 处
        // 【风格切换（2026-12-01 尘拍板：设置里一个键切整组**组合**，悬浮 + 落地一起切；第 3 轮升三档）】
        //   新版（缺省，cfg [魂环] 显示风格 = 新版）= 完整版面纹家族（FaceFull*，精修 5/7）+ 星芒落地族（Ground*，精修 4）
        //   经典                                          = 旧面纹家族（Face*，工单 10 终版）+ 旧窄槽雕花落地族（GroundLegacy*，git 7ec8d74 原样复活）
        //   素阵（第 3 轮）                        = 素雅单带面纹家族（FacePlain*）+ 素阵落地族（GroundPlain*，带宽复用新版 8.8cm 真源）
        //   **唯一读取点 = 四个选择器**（PickFaceBodyTexture / PickFaceGlowTexture / PickGroundBodyTexture / PickGroundGlowTexture）：
        //   悬浮/浮起/落地所有贴图取用点只经它们；风格判定收口在 Core 纯函数 SoulRingVisualStyleRules.ResolveStyle（三态，
        //   IsClassic / IsPlain 只是它的派生便利函数，Unity 层不得再拿布尔当风格真源——新版↔素阵在布尔上同为 false）。
        //   ★ 旧的编译期实验开关常量（true/false 一键回退）已随本单退役删除（连名字一起删，
        //     源码里不许再出现，由 tests/SoulRingFaceFullPatternTests.cs 的 DoesNotContain 钉死）：缺省即新版，
        //     「退回旧面纹」现在由玩家在 F1 把 [魂环] 显示风格 切成 经典 完成（不再改代码重编译）。
        //   ★ 地面掉落物（RingItemVisual → Create → PickFaceBodyTexture/PickFaceGlowTexture）**也跟随本风格**
        //     （2026-12-01 第 2 轮尘拍板解除上一单「掉落物恒旧面纹」的保护线）：新版 = 完整版魔法阵盘，
        //     经典 = 旧面纹盘，素阵（第 3 轮）= 素阵盘；三档一律经同一对 PickFace* 选择器取；
        //     已存在的掉落盘由装饰器 0.5s 巡检调 RefreshFaceStyleOnModel 热切，不用重掉。
        // legacy 粒子片元 = 2 * i.color * _TintColor * tex：body 材质写入 _TintColor 时内部乘此系数抵消 2× 倍增
        private const float LegacyParticleDouble = 0.5f;
        private const float UnitMeshRadius = 1.0f;

        // 面纹/glow 单张共享贴图缓存（三桶面纹图案与 glow 图案本身一致，收敛为单张共享缓存），
        // 均为共享只读资源，不随环销毁；面纹 1024×1024、贴身 glow 512×512
        private static Texture2D s_faceBodyTex;
        private static Texture2D s_faceGlowTex;
        // 地面窄槽花纹 4 桶共享贴图缓存（桶 0：i<=0 / 桶 1：i<=2 / 桶 2：i<=5 / 桶 3：i>=6），惰性创建
        private static readonly Texture2D[] s_groundBodyTexByBucket = new Texture2D[4];
        // 地面「经典」旧窄槽雕花 4 桶共享贴图缓存（git 7ec8d74 原样复活的平行旧族；与新版缓存完全独立，惰性创建）
        private static readonly Texture2D[] s_groundLegacyBodyTexByBucket = new Texture2D[4];
        // 地面「素阵」4 桶体纹理 + 4 桶淡核心光缓存（第 3 轮平行第三族；带宽/桶宽复用 Core 新规格，仅图案语汇不同）
        private static readonly Texture2D[] s_groundPlainBodyTexByBucket = new Texture2D[4];
        private static readonly Texture2D[] s_groundPlainGlowTexByBucket = new Texture2D[4];
        // 地面常驻 glow 4 桶共享贴图缓存（结构照抄体纹理缓存；rim=带宽心 0.90，与 GroundBandCenterNorm 同值），惰性创建
        private static readonly Texture2D[] s_groundGlowTexByBucket = new Texture2D[4];
        // 面纹「完整版」双张共享缓存（精修 5/7；与旧 s_faceBodyTex / s_faceGlowTex 完全独立，选族经 PickFace*）
        private static Texture2D s_faceFullBodyTex;
        private static Texture2D s_faceFullGlowTex;
        // 面纹「素阵」双张共享缓存（第 3 轮；与上面三套完全独立，惰性创建）
        private static Texture2D s_facePlainBodyTex;
        private static Texture2D s_facePlainGlowTex;
        private static Mesh s_sharedUnitDisc;
        private static bool s_layersLogged;

        // 创建一个魂环视觉（年份入口：按档位推导 body/glow 双色；radius 指可见环带中心的世界半径）
        public static GameObject Create(int year, float radius)
        {
            return Create(year, radius, 0);
        }

        // 三参年份入口：ringIndex 选择 3 档分桶共享贴图（CoopSyncManager 传环序 i；地面掉落沿用双参入口=内环桶）
        public static GameObject Create(int year, float radius, int ringIndex)
        {
            return Create(MonsterYear.RingBodyColor(year), MonsterYear.RingGlowColor(year), radius, ringIndex);
        }

        // 向后兼容旧契约：单色入口内部推导「饱和 Alpha 主体 + 加色核心光」双色
        public static GameObject Create(Color color, float radius)
        {
            var body = Brighten(color, 1.0f);
            body.a = 0.55f;
            var glow = new Color(body.r, body.g, body.b, 0.62f);
            return Create(body, glow, radius, 0);
        }

        // 双色兼容入口：默认内环桶贴图
        public static GameObject Create(Color bodyColor, Color glowColor, float radius)
        {
            return Create(bodyColor, glowColor, radius, 0);
        }

        // 创建一个魂环视觉（默认平放符文星芒盘，radius 指可见环带中心的世界半径）；
        // 贴图按 cfg [魂环] 显示风格 取族（2026-12-01 尘第 2 轮拍板：掉落物盘面也跟随风格键，不再恒旧面纹）：
        //   新版 → 完整版魔法阵族（FaceFull*）｜经典 → 旧面纹族（Face*）｜素阵 → 素阵面纹族（FacePlain*）。
        //   两个调用点（身周环首帧、地面掉落物）同一口径；
        //   ringIndex 保留仅作签名兼容——面纹族两张贴图都是单张共享，不再按桶分图。
        public static GameObject Create(Color bodyColor, Color glowColor, float radius, int ringIndex)
        {
            var root = new GameObject("dd_soul_ring_model");
            try
            {
                // 盘面缩放 ×1f/BandCenterNorm：面纹带心 0.80 精确落在世界半径 radius 处
                float r = Mathf.Max(0.01f, radius) * DiscScaleFactor;
                var bodyMat = CreateBodyMaterial(bodyColor, PickFaceBodyTexture());
                var glowMat = CreateGlowMaterial(glowColor, PickFaceGlowTexture());

                // 主体盘：饱和 Alpha 主体（微抬 2.5mm 与 glow 层错开），renderQueue 3010 盖在外晕之上
                var bodyGo = new GameObject("starburst");
                bodyGo.transform.SetParent(root.transform, false);
                bodyGo.transform.localPosition = new Vector3(0f, 0.0025f, 0f);
                bodyGo.transform.localScale = new Vector3(r, r, r);
                var bodyFilter = bodyGo.AddComponent<MeshFilter>();
                bodyFilter.sharedMesh = GetOrCreateUnitDiscMesh();
                var bodyRenderer = bodyGo.AddComponent<MeshRenderer>();
                bodyRenderer.sharedMaterial = bodyMat;
                bodyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                bodyRenderer.receiveShadows = false;

                // 外光晕盘：贴主体外缘极窄加色 rim（微降 2.5mm，径向倍率 GlowRadiusScale=1.0 不超主体外缘），renderQueue 3000
                var glowGo = new GameObject("glow");
                glowGo.transform.SetParent(root.transform, false);
                glowGo.transform.localPosition = new Vector3(0f, -0.0025f, 0f);
                glowGo.transform.localScale = new Vector3(GlowRadiusScale * r, r, GlowRadiusScale * r);
                var glowFilter = glowGo.AddComponent<MeshFilter>();
                glowFilter.sharedMesh = GetOrCreateUnitDiscMesh();
                var glowRenderer = glowGo.AddComponent<MeshRenderer>();
                glowRenderer.sharedMaterial = glowMat;
                glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                glowRenderer.receiveShadows = false;

                // 资源清理追踪：销毁时显式释放两个实例 Material（共享贴图/网格是只读共享资源，不在此销毁）
                var cleanup = root.AddComponent<DdSoulRingCleanup>();
                cleanup.Track(bodyMat);
                cleanup.Track(glowMat);

                // 兼容旧契约：保留 DdSoulRingSpin（地面掉落物沿用自转+微浮）；演出由 DdSoulRingOrbitController 接管（默认关闭）
                var spin = root.AddComponent<DdSoulRingSpin>();
                spin.Billboard = false;
                spin.SwayDeg = 0f;
                spin.SpinSpeed = 32f;
                spin.BobAmp = 0.05f;
                spin.BobSpeed = 1.4f;
                var ctl = root.AddComponent<DdSoulRingOrbitController>();
                ctl.enabled = false;

                // 静态诊断日志：仅首轮建环打印一次双层材质落点
                if (!s_layersLogged)
                {
                    s_layersLogged = true;
                    DouluoPlugin.Log.LogInfo("[SoulRingVisual] layers: body=" + DescribeMaterial(bodyMat) + " glow=" + DescribeMaterial(glowMat));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] create failed: " + e.Message); }
            return root;
        }

        // 缩放单一真源：主体盘直接按 (sx,sy,sz) × 盘面带心修正（贴图带心 bandCenterNorm 落在世界半径 sx 处），
        // 外晕盘径向同步乘 GlowRadiusScale（=1.0，不超主体外缘）
        public static void ApplyDiscScale(Transform root, float sx, float sy, float sz)
        {
            ApplyDiscScale(root, sx, sy, sz, BandCenterNorm);
        }

        // 四参重载：按传入带心归一化缩放因子（factor = 1f/bandCenterNorm）；地面窄槽态用 GroundBandCenterNorm
        public static void ApplyDiscScale(Transform root, float sx, float sy, float sz, float bandCenterNorm)
        {
            if (root == null) return;
            float factor = 1f / Mathf.Max(0.01f, bandCenterNorm);
            float dsx = sx * factor;
            float dsz = sz * factor;
            var body = root.Find("starburst");
            if (body != null) body.localScale = new Vector3(dsx, sy, dsz);
            var glow = root.Find("glow");
            if (glow != null) glow.localScale = new Vector3(GlowRadiusScale * dsx, sy, GlowRadiusScale * dsz);
        }

        // 年份文字：3D TextMesh（世界空间，稳定可见）+ 始终面向相机
        public static GameObject CreateYearLabel(Transform parent, int year, Color color, float y, float scale)
        {
            var holder = new GameObject("dd_ring_label");
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = new Vector3(0f, y, 0f);
            holder.transform.localScale = Vector3.one;
            holder.AddComponent<DdRingBillboard>();

            string labelText = year.ToString("N0") + " 年";
            Font labelFont = DdUiKit.UiFont ?? DdUiKit.GetFont();
            float charSize = Mathf.Max(0.004f, scale * 6f);

            // 深色描边底字：先渲染（billboard 修正后 +Z 背向相机 = 远离相机，正 z = 前景文字后方 = 底字），亮草地上保证前景年份可读
            var outline = new GameObject("outline");
            outline.transform.SetParent(holder.transform, false);
            outline.transform.localPosition = new Vector3(0f, 0f, 0.004f);
            var otm = outline.AddComponent<TextMesh>();
            otm.text = labelText;
            otm.font = labelFont;
            otm.fontSize = 72;
            otm.characterSize = charSize * 1.08f;
            otm.anchor = TextAnchor.MiddleCenter;
            otm.alignment = TextAlignment.Center;
            otm.color = new Color(0.05f, 0.05f, 0.07f, 1f);
            var omr = outline.GetComponent<MeshRenderer>();
            if (omr != null)
            {
                if (otm.font != null) omr.material = otm.font.material;
                omr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                omr.receiveShadows = false;
            }

            var go = new GameObject("txt");
            go.transform.SetParent(holder.transform, false);
            go.transform.localPosition = Vector3.zero;
            var tm = go.AddComponent<TextMesh>();
            tm.text = labelText;
            tm.font = labelFont;
            tm.fontSize = 72;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Brighten(color, 1.0f); // 原值直出：地面年份文字显示真实档位色彩（S19 ③ 起输入 = HudTierColor = 魂环本体色）
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (tm.font != null) mr.material = tm.font.material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return holder;
        }

        public static Color Brighten(Color c, float mul)
        {
            // 去掉 +0.05 提亮偏移：保留年份纯正色相（十万年红/万年黑不再被洗白）
            return new Color(Mathf.Clamp01(c.r * mul), Mathf.Clamp01(c.g * mul), Mathf.Clamp01(c.b * mul), 1f);
        }

        // ---------- 纯程序化贴图：RGB 恒白 (255,255,255)，图案只写入 Alpha（面纹 1024×1024 / glow 512×512 / 地面 1024×1024） ----------

        // 3 档分桶索引换算（保留公开契约；面纹/glow 三桶图案一致已收敛单张缓存，地面掉落默认 0 与越界索引均钳回合法桶）
        public static int RingBucketOf(int ringIndex)
        {
            if (ringIndex <= 2) return 0;
            return ringIndex <= 5 ? 1 : 2;
        }

        // ---------- 面纹魔法阵几何（工单 10 终版 §A.1/§B.1：3 桶共用同一套统一面纹，桶仅决定缓存槽） ----------
        // 全部为归一化纹理半径 r∈[0,1]；r < 0.70 与 r >= 0.995 严格归 0（图案只写 Alpha，RGB 恒 255）
        private const float FaceInnerRingA = 0.715f;        // 内同心双细线 A：r=0.715
        private const float FaceInnerRingASigma = 0.0045f;
        private const float FaceInnerRingAPeak = 0.95f;
        private const float FaceInnerRingB = 0.735f;        // 内同心双细线 B：r=0.735
        private const float FaceInnerRingBSigma = 0.003f;
        private const float FaceInnerRingBPeak = 0.80f;
        private const float FaceMainBandR0 = 0.765f;        // 主环平顶实心带 [0.765, 0.790]，peak 1.00
        private const float FaceMainBandR1 = 0.790f;
        private const float FaceMainBandEdge = 0.004f;
        private const float FaceWeaveR0 = 0.750f;           // 16 周期双股正弦编织线 [0.750, 0.765]
        private const float FaceWeaveR1 = 0.765f;
        private const float FaceWeaveAlpha = 0.75f;
        private const float FaceWeaveSigma = 0.0014f;       // 高斯 σ=0.0014 → 双股线视觉宽约 0.0028
        private const float FaceNodeRadius = 0.775f;        // 16 等分花瓣/星节点
        private const float FaceNodeLength = 0.045f;
        private const float FaceNodeHalfWidth = 0.018f;
        private const float FaceNodePeak = 0.95f;
        private const float FaceSwordCenter = 0.885f;       // 4 向外指双层中空剑刺
        private const float FaceSwordLength = 0.105f;       // 尖端 0.885+0.105=0.990（不被 0.995 截平头）
        private const float FaceSwordHalfWidth = 0.030f;
        private const float FaceSwordInnerLength = 0.095f;  // 内层中空区（α ≤ 0.16，不填实）
        private const float FaceSwordInnerHalfWidth = 0.021f;
        private const float FaceSwordPeak = 0.98f;
        private const float FaceSwordHollowAlpha = 0.16f;
        private const float FaceSwordAa = 0.015f;           // 硬距离抗锯齿宽度（≈1.5-2 texels 边缘锐利）
        private const float FaceTrefoilRadius = 0.715f;     // 45°×4 内侧三叶短芒
        private const float FaceTrefoilLength = 0.018f;  // 尖端最远 0.724+0.018=0.742（<=0.742，与 0.750 编织线留白）
        private const float FaceTrefoilHalfWidth = 0.007f;
        private const float FaceTrefoilPeak = 0.88f;
        private const float FaceOuterRingCenter = 0.818f;   // 外框细线
        private const float FaceOuterRingSigma = 0.0035f;
        private const float FaceOuterRingPeak = 0.90f;
        private const float FaceRuneBandR0 = 0.830f;        // 48 扇区古文铭文带 [0.830, 0.875]
        private const float FaceRuneBandR1 = 0.875f;
        private const float FaceRuneBandEdge = 0.006f;
        private const float FaceRuneBaseAlpha = 0.30f;      // 铭文带底衬（若有若无，不刷实心带）
        private const float FaceRuneStrokeAlpha = 0.85f;    // 横竖折笔画
        private const float FaceBodyMinR = 0.70f;           // r < 0.70 严格归 0
        private const float FaceBodyMaxR = 0.995f;          // r >= 0.995 严格归 0
        private const int FaceRuneSectors = 48;

        // 地面常驻环带 4 桶分桶定案（设计稿 .scratch/ring-ground-visual/design.md §2.2/§2.3/§2.4，8.8cm 带宽方案 / 尘精修 2 拍板）：
        //   世界带宽 W=2w·R/0.90 ⇒ 桶半宽 w_b = W目标·0.90/(2·R_max,b)（取桶内最大环半径反算，该桶全环不超预算）
        //     桶 0：i=0（R_max=0.45m）→ w=0.08800    桶 1：i<=2（R_max=0.65m）→ w=0.06092
        //     桶 2：i<=5（R_max=0.95m）→ w=0.04168  桶 3：i>=6（R_max=1.25m）→ w=0.02850
        //     桶 3 例外：不按目标反算（0.03168），而被预算②钳住（0.03168 → 1.294m > 1.29m），取 0.02850 → 1.2896m
        //   九环逐环对账（R=0.45+0.10i；W=2w·R/0.90；外缘=(0.90+w)·R/0.90；缝=0.10−(W_i+W_i+1)/2）：
        //     i=0 桶0 R=0.45 w=0.08800 W=88.0mm 外缘=0.4940m 缝=18.8mm
        //     i=1 桶1 R=0.55 w=0.06092 W=74.5mm 外缘=0.5872m 缝=18.8mm
        //     i=2 桶1 R=0.65 w=0.06092 W=88.0mm 外缘=0.6940m 缝=21.3mm
        //     i=3 桶2 R=0.75 w=0.04168 W=69.5mm 外缘=0.7847m 缝=25.9mm
        //     i=4 桶2 R=0.85 w=0.04168 W=78.7mm 外缘=0.8894m 缝=16.6mm  ← 最小缝（带:缝 ≈ 5.3:1）
        //     i=5 桶2 R=0.95 w=0.04168 W=88.0mm 外缘=0.9940m 缝=22.8mm
        //     i=6 桶3 R=1.05 w=0.02850 W=66.5mm 外缘=1.0833m 缝=30.3mm
        //     i=7 桶3 R=1.15 w=0.02850 W=72.8mm 外缘=1.1864m 缝=24.0mm
        //     i=8 桶3 R=1.25 w=0.02850 W=79.2mm 外缘=1.2896m —
        //   三条约束验证（数字由 src/Core/SoulRingGroundBandRules.cs 单一真源给出，tests/SoulRingGroundBandRulesTests.cs 锁定）：
        //     ① 贴图外缘：最外 0.90+0.08800=0.98800 < 0.995 ✓
        //     ② 世界外缘：瓶颈 i=8 → (0.90+0.02850)×1.25/0.90=1.2896m <= 1.29m ✓（**余量只剩 0.4mm**，不能再加宽）
        //     ③ 草地缝：最小 0.10−(0.0787+0.0880)/2=0.0166m >= 0.015m ✓（余量 1.6mm；7.5cm 时是 0.028m）
        // 桶宽真源在 Core：本方法只做转发，Unity 层禁止再各写一份桶宽表（同语义两处各写是本仓三大断环根因之一）。
        public static int GroundRingBucketOf(int ringIndex)
        {
            return SoulRingGroundBandRules.BucketOf(ringIndex);
        }

        // 地面常驻环带归一化半宽（带心 GroundBandCenterNorm=0.90 两侧各 w；世界带宽 = 2w × R/0.90）——转发 Core 单一真源
        private static float GroundHalfWidth(int bucket)
        {
            return SoulRingGroundBandRules.HalfWidthOf(bucket);
        }

        public static Texture2D GetOrCreateBodyTexture()
        {
            return GetOrCreateBodyTexture(0);
        }

        public static Texture2D GetOrCreateBodyTexture(int ringIndex)
        {
            // 三桶面纹图案一致：收敛为单张 1024×1024 共享缓存（ringIndex 仅保留签名兼容，不再决定图案）
            if (s_faceBodyTex != null) return s_faceBodyTex;
            s_faceBodyTex = BuildFaceBodyTexture();
            return s_faceBodyTex;
        }

        public static Texture2D GetOrCreateGlowTexture()
        {
            return GetOrCreateGlowTexture(0);
        }

        public static Texture2D GetOrCreateGlowTexture(int ringIndex)
        {
            // 三桶 glow 图案一致：收敛为单张 512×512 共享缓存
            if (s_faceGlowTex != null) return s_faceGlowTex;
            s_faceGlowTex = BuildFaceGlowTexture();
            return s_faceGlowTex;
        }

        // 面纹「完整版」体/glow 贴图（精修 5 实验；与旧族缓存完全独立，单张 1024² 共享）
        public static Texture2D GetOrCreateFaceFullBodyTexture()
        {
            if (s_faceFullBodyTex != null) return s_faceFullBodyTex;
            s_faceFullBodyTex = BuildFaceFullBodyTexture();
            return s_faceFullBodyTex;
        }

        public static Texture2D GetOrCreateFaceFullGlowTexture()
        {
            if (s_faceFullGlowTex != null) return s_faceFullGlowTex;
            s_faceFullGlowTex = BuildFaceFullGlowTexture();
            return s_faceFullGlowTex;
        }

        // 悬浮/浮起态面纹贴图的**唯一入口**（风格开关作用点之一）：
        //   经典 → 旧面纹族（BuildFaceBodyTexture / BuildFaceGlowTexture）；
        //   素阵 → 素雅单带族（FacePlain*，第 3 轮）；新版 → 完整版族（FaceFull*）。
        //   ⚠ 地面掉落物的盘面**也走这里**（Create → PickFace*），即掉落盘跟随 [魂环] 显示风格三档均生效。
        public static Texture2D PickFaceBodyTexture()
        {
            switch (SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle))
            {
                case SoulRingVisualStyleRules.Style.Classic: return GetOrCreateBodyTexture(0);
                case SoulRingVisualStyleRules.Style.Plain: return GetOrCreateFacePlainBodyTexture();
                default: return GetOrCreateFaceFullBodyTexture();
            }
        }

        public static Texture2D PickFaceGlowTexture()
        {
            switch (SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle))
            {
                case SoulRingVisualStyleRules.Style.Classic: return GetOrCreateGlowTexture(0);
                case SoulRingVisualStyleRules.Style.Plain: return GetOrCreateFacePlainGlowTexture();
                default: return GetOrCreateFaceFullGlowTexture();
            }
        }

        // 落地常驻态体纹理的**唯一入口**（风格开关作用点之一，悬浮 + 落地成对切换的那一半）：
        //   新版 → 星芒落地族（Ground*，8.8cm 带宽，预算真源在 Core.SoulRingGroundBandRules）；
        //   经典 → 旧窄槽雕花族（GroundLegacy*，桶宽自带表在 Core.SoulRingVisualStyleRules，见 git 7ec8d74）；
        //   素阵 → 素阵落地族（GroundPlain*，带宽/桶宽复用新版 Core 真源，只有图案语汇不同）。
        public static Texture2D PickGroundBodyTexture(int ringIndex)
        {
            switch (SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle))
            {
                case SoulRingVisualStyleRules.Style.Classic: return GetOrCreateGroundLegacyBodyTexture(ringIndex);
                case SoulRingVisualStyleRules.Style.Plain: return GetOrCreateGroundPlainBodyTexture(ringIndex);
                default: return GetOrCreateGroundBodyTexture(ringIndex);
            }
        }

        // 落地常驻态 glow 贴图的**唯一入口**：
        //   经典 → null（旧族根本没有 glow 贴图，旧行为恒隐藏）；
        //   素阵 → 4 桶淡核心光（peak 0.08，比新版 0.12 淡一档，只负责落地可见性）；
        //   新版 → 4 桶 rim 0.90 核心光（peak 0.12）。
        //   调用方必须判 null（返回 null = 不要动材质，渲染器本轮已会被隐藏）。
        public static Texture2D PickGroundGlowTexture(int ringIndex)
        {
            switch (SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle))
            {
                case SoulRingVisualStyleRules.Style.Classic: return null;
                case SoulRingVisualStyleRules.Style.Plain: return GetOrCreateGroundPlainGlowTexture(ringIndex);
                default: return GetOrCreateGroundGlowTexture(ringIndex);
            }
        }

        // 已存在盘面的风格热切换（掉落物 0.5s 巡检调用）：把 root 下 starburst / glow 两个**实例材质**的
        // mainTexture 重设为当前风格的贴图，使 F1 切 [魂环] 显示风格 后地上**已有**的魂环盘立即换族（≤0.5s），
        // 不用等重掉一颗。
        // 幂等且廉价：先引用比较，同族直接返回（不写不刷新）；材质是 Create 时为每个实例克隆的，不污染共享材质。
        // ★ 只碰这两张盘面贴图：本体 torus 材质（DdRingItemBodyVisual）、年份文字、万年光晕（dd_soul_ring_body_glow）一律不碰。
        // 返回 true = 本次真的换了（供日志/探针）。
        public static bool RefreshFaceStyleOnModel(GameObject modelRoot)
        {
            if (modelRoot == null) return false;
            Transform root = modelRoot.transform;
            bool changed = false;
            changed |= ApplyMainTexture(FindChildRenderer(root, "starburst"), PickFaceBodyTexture());
            changed |= ApplyMainTexture(FindChildRenderer(root, "glow"), PickFaceGlowTexture());
            return changed;
        }

        // mainTexture + _MainTex 双写（与 Create / 控制器同口径：某些模板改 mainTexture 不影响 shader 采样）
        private static bool ApplyMainTexture(MeshRenderer renderer, Texture2D tex)
        {
            if (renderer == null || tex == null) return false;
            Material mat = renderer.sharedMaterial;
            if (mat == null || mat.mainTexture == tex) return false;
            mat.mainTexture = tex;
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            return true;
        }

        private static MeshRenderer FindChildRenderer(Transform root, string childName)
        {
            Transform child = root.Find(childName);
            return child != null ? child.GetComponent<MeshRenderer>() : null;
        }

        // 地面窄槽花纹贴图（按 4 桶缓存，惰性创建；越界索引经 GroundRingBucketOf 钳回合法桶）
        public static Texture2D GetOrCreateGroundBodyTexture(int ringIndex)
        {
            int bucket = GroundRingBucketOf(ringIndex);
            if (s_groundBodyTexByBucket[bucket] != null) return s_groundBodyTexByBucket[bucket];
            s_groundBodyTexByBucket[bucket] = BuildGroundBodyTexture(bucket);
            return s_groundBodyTexByBucket[bucket];
        }

        // 地面常驻 glow 贴图（按 4 桶缓存，惰性创建；结构照抄 GetOrCreateGroundBodyTexture）——
        // 惰性理由同体纹理：只在首次真正落到地面态时才生成 512² 贴图，避免升空首帧一次生成多张造成卡顿。
        public static Texture2D GetOrCreateGroundGlowTexture(int ringIndex)
        {
            int bucket = GroundRingBucketOf(ringIndex);
            if (s_groundGlowTexByBucket[bucket] != null) return s_groundGlowTexByBucket[bucket];
            s_groundGlowTexByBucket[bucket] = BuildGroundGlowTexture(bucket);
            return s_groundGlowTexByBucket[bucket];
        }

        // 面纹魔法阵 1024×1024：mipmap + 三线性 + 各向异性；RGB 恒 255、图案只写 Alpha；
        // 快速跳过：r<FaceBodyMinR 或 r>=FaceBodyMaxR 直接写 0（免 Atan2/图案采样，消除首建卡顿）
        private static Texture2D BuildFaceBodyTexture()
        {
            const int size = 1024;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_body";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= FaceBodyMinR && r < FaceBodyMaxR)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float af = ComputeBodyIntensity(r, theta);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true); // 必须传 true 才生成 mip 链；上传 GPU 后释放 CPU 副本（共享只读纹理）
            return tex;
        }

        // 面纹贴身 glow 512×512：贴主环中心 0.778 一圈极窄加色核心光，r>=0.820（外框之外）硬切归零绝无光晕裙
        private static Texture2D BuildFaceGlowTexture()
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_glow";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r < GlowHardCutR)
                    {
                        float af = ComputeGlowIntensity(r, GlowRimCenter, GlowRimSigma, GlowRimPeak, GlowHardCutR);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // 地面常驻环带花纹 1024×1024：槽带外快速跳过（只算窄带内约 15% 像素，避免首帧卡顿）；
        // mipmap + 三线性 + 各向异性，RGB 恒 255、图案只写 Alpha
        // 采样参数（精修 1 渲染层排查）：地面盘是贴地近水平面，第三人称远景下采样足迹强烈各向异性且偏斜，
        //   故 anisoLevel 4 → 8（Unity 会把它钳到 QualitySettings.anisotropicFiltering，玩家关各向异性时本值是惰性的）；
        //   filterMode 保持 Trilinear（mip 过渡平滑，不会在带内出现 mip 层级跳变）、wrapMode 保持 Clamp（角度 UV 不出盘）。
        //   加 24 位 mip 不是选项：本贴图 1024² 全盘只有窄带在写 alpha，负 mipMapBias 会把远景拉成闪烁噪点，故不加。
        private static Texture2D BuildGroundBodyTexture(int bucket)
        {
            const int size = 1024;
            float w = GroundHalfWidth(bucket);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_ground_b" + bucket;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            // 带外快速跳过：r 离槽心 GroundBandCenterNorm 超过 w+0.006 直接写 0（只算窄带内约 15% 像素）
            float skipLow = GroundBandCenterNorm - w - 0.006f;
            float skipHigh = GroundBandCenterNorm + w + 0.006f;
            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r <= skipHigh)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float nu = (r - GroundBandCenterNorm) / w; // 槽内归一化坐标（|nu|<=1 为槽内）
                        float af = ComputeGroundBandIntensity(nu, theta, bucket) * GroundSlotCut(nu);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true); // 只读省内存：上传 GPU 后释放 CPU 副本
            return tex;
        }

        // 地面常驻 glow 512×512（4 桶各一张）：贴带宽心（rim = SoulRingGroundBandRules.BandCenterNorm = 0.90）一圈
        // 极窄加色核心光 —— 设计稿 §4 变体二参数（已算定，本单只做落地、不再调参）：
        //   σ_b = max(0.25·w_b, 0.0078)：0.0078 是 512² 下的 2 texel 下限，桶 3 的 0.25×0.02850 = 0.007125 会被抬到它，
        //   否则 σ 只剩 1.7 texel，mip1 就洗掉；换算到世界 σ_world = 0.25·w·R/0.90 = 0.125·W ≈ 8.3–11.0mm（「细窄核心光」而非雾）。
        //   peak 0.12（与面纹同语义强度）、hardCut = 0.90 + w_b（带外硬切，绝不外溢成光晕裙；与面纹 r>=0.820 同纪律）。
        // 快速跳过：r 距 rim 超过 4σ 后 exp(−8) ≈ 0.03%（字节上必舍入到 0）→ 直接写 0，只算窄环内约 3% 像素。
        private static Texture2D BuildGroundGlowTexture(int bucket)
        {
            const int size = 512;
            float rim = SoulRingGroundBandRules.BandCenterNorm;
            float sigma = SoulRingGroundBandRules.GroundGlowSigma(bucket);
            float hardCut = SoulRingGroundBandRules.GroundGlowHardCut(bucket);
            float skipLow = rim - sigma * 4f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_ground_glow_b" + bucket;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r < hardCut)
                    {
                        float af = ComputeGlowIntensity(r, rim, sigma, SoulRingGroundBandRules.GroundGlowPeak, hardCut);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // ============================================================================================
        // ---------- 地面常驻态「经典」族（旧窄槽雕花，git 7ec8d74 原样复活；与新版星芒族平行存在）----------
        //
        // 来源与纪律（工单要求逐条对账，见 .scratch/ring-ground-visual/design.md 与本单简报）：
        //   - 函数体逐行搬自 git 7ec8d74:src/SoulRingVisual.cs 的同名旧函数（本次统一加 GroundLegacy 前缀；
        //     旧名的对照关系写在 tests/SoulRingVisualStyleRulesTests.cs 里，源码里刻意不重写旧名，
        //     以便 SoulRingGroundBandRulesTests 的「旧结构不得复活」DoesNotContain 锁依然有效）；
        //     当时直接借用的 48 扇区常量改成自带的 GroundLegacyRuneSectors=48，避免面纹族将来改扇区数牵连旧族）；
        //   - 桶宽走 SoulRingVisualStyleRules.LegacyHalfWidthOf（自带常量表 0.06800/0.04708/0.03221/0.02448），
        //     **不读 SoulRingGroundBandRules**（那是新版 8.8cm 宽带预算真源）——两代桶宽语义不同，混用就不是「经典」了；
        //   - 旧族**没有 glow**：经典风格下落地态 glow 渲染器恒隐藏（旧行为 `enabled = pose.Lit && !wantGround`），
        //     所以这里只复活体纹理一张，**不建任何 glow 缓存**（旧族完全没有 glow 贴图族）；
        //   - 只增不改：新版星芒族（ComputeGroundBandIntensity 及其全部常量/函数）一行不动，两条路径靠 PickGroundBodyTexture 分流；
        //   - anisoLevel 保持旧值 4（新版星芒族后来抬到 8 是为斜视远景，旧版就是 4；选「经典」的人要的就是老样子）。
        //
        // 旧图案配方（原注释保留）：内侧主圆线 u∈[-0.90,-0.38] 平顶实艳 + 外沿护边细线 u∈[0.76,0.94] +
        //   单排符文刻纹 u∈[-0.32,0.72]（实艳基带 0.95 被横/竖/折深挖刻痕挖到 0.05，高对比镂空）+ 16 等分小菱形节点。
        private const int GroundLegacyRuneSectors = 48;      // 旧实现直接复用 FaceRuneSectors=48，这里自带常量
        private const float GroundLegacyRuneBase = 0.95f;
        private const float GroundLegacyRuneCarveTo = 0.05f;

        // 旧族 4 桶贴图缓存（与新版 s_groundBodyTexByBucket 完全独立；惰性创建，只读共享）
        public static Texture2D GetOrCreateGroundLegacyBodyTexture(int ringIndex)
        {
            int bucket = GroundRingBucketOf(ringIndex);
            if (s_groundLegacyBodyTexByBucket[bucket] != null) return s_groundLegacyBodyTexByBucket[bucket];
            s_groundLegacyBodyTexByBucket[bucket] = BuildGroundLegacyBodyTexture(bucket);
            return s_groundLegacyBodyTexByBucket[bucket];
        }

        // 旧窄槽花纹 1024×1024（同 7ec8d74 BuildGroundBodyTexture：槽带外快速跳过，只算窄带内约 15% 像素）
        private static Texture2D BuildGroundLegacyBodyTexture(int bucket)
        {
            const int size = 1024;
            float w = SoulRingVisualStyleRules.LegacyHalfWidthOf(bucket);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_ground_legacy_b" + bucket;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;

            // 带外快速跳过：r 离槽心 GroundBandCenterNorm 超过 w+0.006 直接写 0
            float skipLow = GroundBandCenterNorm - w - 0.006f;
            float skipHigh = GroundBandCenterNorm + w + 0.006f;
            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r <= skipHigh)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float nu = (r - GroundBandCenterNorm) / w; // 槽内归一化坐标（|nu|<=1 为槽内）
                        float af = ComputeGroundLegacyIntensity(nu, theta, bucket) * GroundSlotCut(nu);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true); // 只读省内存：上传 GPU 后释放 CPU 副本
            return tex;
        }

        // 旧窄槽内花纹 Max 合成：内侧主圆线 + 外沿护边 + 单排符文刻纹 + 16 小节点（逐行同 7ec8d74）
        private static float ComputeGroundLegacyIntensity(float nu, float theta, int bucket)
        {
            float a = 0f;
            // 内侧主圆线：u∈[-0.90,-0.38] 平顶实艳（peak 1.00）
            a = Mathf.Max(a, SmoothBandU(nu, -0.90f, -0.38f, 0.03f) * 1.00f);
            // 外沿护边细线：u∈[0.76,0.94]（peak 0.94）
            a = Mathf.Max(a, SmoothBandU(nu, 0.76f, 0.94f, 0.02f) * 0.94f);
            // 单排符文刻纹：u∈[-0.32,+0.72]，实艳基带 0.95 被横竖折深挖刻痕挖到 0.05（高对比镂空）
            a = Mathf.Max(a, SmoothBandU(nu, -0.32f, 0.72f, 0.02f) * GroundLegacyRuneBase * GroundLegacyRuneCarve(nu, theta, bucket));
            // 16 等分小节点（约束在 |nu|<=0.92，绝不外凸出槽）
            a = Mathf.Max(a, GroundLegacyNodes(nu, theta));
            return Mathf.Clamp01(a);
        }

        // 旧族 48 扇区确定性横竖折刻纹：在实艳基带（0.95）上深挖刻槽至 0.05（逐行同 7ec8d74 的旧刻纹函数）
        private static float GroundLegacyRuneCarve(float nu, float theta, int bucket)
        {
            float sectorRad = Mathf.PI * 2f / GroundLegacyRuneSectors;
            float ang = theta < 0f ? theta + Mathf.PI * 2f : theta;
            int k = (int)Mathf.Round(ang / sectorRad) % GroundLegacyRuneSectors;
            float result = 1f;
            for (int kk = k - 1; kk <= k + 1; kk++)
            {
                int idx = ((kk % GroundLegacyRuneSectors) + GroundLegacyRuneSectors) % GroundLegacyRuneSectors;
                float dAng = AngularDiff(ang, idx * sectorRad);
                result = Mathf.Min(result, GroundLegacySectorCarve(idx, nu, dAng, bucket));
            }
            return result;
        }

        // 每扇区确定性横竖折刻槽（同索引跨机器稳定）；径向宽度按桶补偿 k=w(桶0)/w(桶)，
        // 使各桶刻槽在 1024² 贴图上的像素宽度一致（逐行同 7ec8d74 的旧单扇区刻槽，仅桶宽改走旧族自带表）
        private static float GroundLegacySectorCarve(int idx, float nu, float dAng, int bucket)
        {
            float k = SoulRingVisualStyleRules.LegacyHalfWidthOf(0) / Mathf.Max(0.0001f, SoulRingVisualStyleRules.LegacyHalfWidthOf(bucket)); // 径向像素宽度补偿
            float h1 = Hash01(idx * 31 + 7);
            float h2 = Hash01(idx * 47 + 13);
            float h3 = Hash01(idx * 59 + 29);
            float h4 = Hash01(idx * 71 + 41);
            float halfAng = 0.006f + h1 * 0.005f;
            if (h4 < 0.34f)
            {
                // 横刻槽：径向子区间
                float s0 = -0.24f + h2 * 0.48f;
                float s1 = s0 + (0.05f + h3 * 0.09f) * k;
                if (nu >= s0 && nu <= s1 && Mathf.Abs(dAng) < halfAng) return GroundLegacyRuneCarveTo / GroundLegacyRuneBase;
            }
            else if (h4 < 0.67f)
            {
                // 竖刻槽：切向窄缝（径向窄区间 + 角度宽）
                float sMid = -0.22f + h2 * 0.80f;
                if (Mathf.Abs(nu - sMid) <= (0.02f + h3 * 0.02f) * k && Mathf.Abs(dAng) < halfAng * 2f) return GroundLegacyRuneCarveTo / GroundLegacyRuneBase;
            }
            else
            {
                // 折刻槽：横槽 + 端部切向折痕
                float s0 = -0.24f + h2 * 0.48f;
                float s1 = s0 + (0.05f + h3 * 0.09f) * k;
                if (nu >= s0 && nu <= s1 && Mathf.Abs(dAng) < halfAng) return GroundLegacyRuneCarveTo / GroundLegacyRuneBase;
                if (nu >= s1 - 0.03f * k && nu <= s1 && Mathf.Abs(dAng) < halfAng * 2f) return GroundLegacyRuneCarveTo / GroundLegacyRuneBase;
            }
            return 1f;
        }

        // 旧族 16 等分（每 22.5°）紧凑小菱形节点：角度半宽约 1.1°，径向约束在槽内 |nu|<=0.92 给不外凸，peak 1.00
        private static float GroundLegacyNodes(float nu, float theta)
        {
            float total = 0f;
            float step = Mathf.PI * 2f / 16f;
            for (int k = 0; k < 16; k++)
            {
                float dAng = AngularDiff(theta, k * step);
                float u = nu / 0.92f;
                float v = dAng / (1.1f * Mathf.Deg2Rad);
                total = Mathf.Max(total, Diamond(u, v, 1.0f, 1.0f) * 1.00f);
            }
            return total;
        }

        private static float SmoothStep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // 平滑带：r0..r1 平顶，两侧 edge 宽度平滑过渡（平顶区间 = 规格给定范围，不缩水）
        private static float SmoothBand(float r, float r0, float r1, float edge)
        {
            float enter = SmoothStep01((r - (r0 - edge)) / edge);
            float exit = 1f - SmoothStep01((r - r1) / edge);
            return enter * exit;
        }

        // 面纹各层 Max 合成（工单 10 终版 §A.1/§B.1）：内同心双细线 + 主环 + 双股编织线 + 16 花瓣节点
        // + 四向双层中空剑刺 + 45°×4 三叶短芒 + 外框细线 + 48 扇区铭文带（剑刺与铭文带同为 Max 互不糊掉）
        private static float ComputeBodyIntensity(float r, float theta)
        {
            float x = r * Mathf.Cos(theta);
            float y = r * Mathf.Sin(theta);
            float a = 0f;
            a = Mathf.Max(a, GaussLine(r, FaceInnerRingA, FaceInnerRingASigma) * FaceInnerRingAPeak);
            a = Mathf.Max(a, GaussLine(r, FaceInnerRingB, FaceInnerRingBSigma) * FaceInnerRingBPeak);
            a = Mathf.Max(a, MainBandFace(r));
            a = Mathf.Max(a, WeaveLines(r, theta));
            a = Mathf.Max(a, FaceNodes(r, theta));
            a = Mathf.Max(a, FaceSwords(r, theta));
            a = Mathf.Max(a, FaceTrefoils(x, y, theta));
            a = Mathf.Max(a, GaussLine(r, FaceOuterRingCenter, FaceOuterRingSigma) * FaceOuterRingPeak);
            a = Mathf.Max(a, FaceRuneBand(r, theta));
            return Mathf.Clamp01(a);
        }

        private static float GaussLine(float r, float center, float sigma)
        {
            float d = r - center;
            return Mathf.Exp(-(d * d) / (2f * sigma * sigma));
        }

        // 主环：r∈[0.765,0.790] 平顶实心带，peak 1.00
        private static float MainBandFace(float r)
        {
            return 1.00f * SmoothBand(r, FaceMainBandR0, FaceMainBandR1, FaceMainBandEdge);
        }

        // 双股正弦编织线：r∈[0.750,0.765] 内 16 周期、双股相差半周期交错；纤细双股线视觉宽约 0.0028，
        // 与内细线 0.735 之间保留留白呼吸感，不挤占内细线
        private static float WeaveLines(float r, float theta)
        {
            if (r < FaceWeaveR0 || r > FaceWeaveR1) return 0f;
            float baseR = (FaceWeaveR0 + FaceWeaveR1) * 0.5f;
            float amp = (FaceWeaveR1 - FaceWeaveR0) * 0.5f - FaceWeaveSigma * 2f;
            float d1 = r - (baseR + Mathf.Sin(theta * 16f) * amp);
            float d2 = r - (baseR + Mathf.Sin(theta * 16f + Mathf.PI) * amp);
            float line = Mathf.Exp(-(d1 * d1) / (2f * FaceWeaveSigma * FaceWeaveSigma))
                       + Mathf.Exp(-(d2 * d2) / (2f * FaceWeaveSigma * FaceWeaveSigma));
            return Mathf.Clamp01(line) * FaceWeaveAlpha;
        }

        // 16 等分（每 22.5°）花瓣/星节点：径向长 0.045、半宽 0.018，peak 0.95
        private static float FaceNodes(float r, float theta)
        {
            float total = 0f;
            float step = Mathf.PI * 2f / 16f;
            for (int k = 0; k < 16; k++)
            {
                float dAng = AngularDiff(theta, k * step);
                float u = r - FaceNodeRadius;
                float v = FaceNodeRadius * dAng;
                total = Mathf.Max(total, Diamond(u, v, FaceNodeLength, FaceNodeHalfWidth) * FaceNodePeak);
            }
            return total;
        }

        // 4 向（0°/90°/180°/270°）外指双层中空剑刺：硬距离抗锯齿菱形（边缘在 aa 归一化距离内线性收口），
        // 外轮廓犀利尖矛（peak 0.98、尖端 0.990 清晰挺拔），内部大面积中空留白（中空区仅保留 α≤0.16 薄底衬，绝不填实）
        private static float FaceSwords(float r, float theta)
        {
            float total = 0f;
            for (int k = 0; k < 4; k++)
            {
                float dAng = AngularDiff(theta, k * Mathf.PI * 0.5f);
                float u = r - FaceSwordCenter;          // 径向：中心 0.885，尖端 0.990
                float v = FaceSwordCenter * dAng;       // 切向
                float outer = HardDiamond(u, v, FaceSwordLength, FaceSwordHalfWidth, FaceSwordAa);
                float inner = HardDiamond(u, v, FaceSwordInnerLength, FaceSwordInnerHalfWidth, FaceSwordAa);
                // 外轮廓带 = 外菱形减内菱形；中空区保留 ≤0.16 薄底衬
                float outline = outer * (1f - inner);
                float hollow = outer * inner * FaceSwordHollowAlpha;
                total = Mathf.Max(total, outline * FaceSwordPeak);
                total = Mathf.Max(total, hollow);
            }
            return Mathf.Clamp01(total);
        }

        // 硬距离抗锯齿菱形：|u|/len + |v|/width <= 1，边缘在 aa 归一化距离内线性收口——取代软 SmoothStep
        // 透镜（旧软边缘使剑刺轮廓峰值只有 ~0.399 且尖端几乎消失）；外框线锋利达 FaceSwordPeak 0.98
        private static float HardDiamond(float u, float v, float len, float width, float aa)
        {
            float d = Mathf.Abs(u) / Mathf.Max(0.0001f, len) + Mathf.Abs(v) / Mathf.Max(0.0001f, width);
            return Mathf.Clamp01((1f - d) / Mathf.Max(0.0001f, aa));
        }

        // 45°×4 内侧三叶短芒：中心 r=0.715，三片叶瓣（径向朝外 + 左右各偏 60°）长 0.018（尖端 <=0.742，
        // 不触碰 0.750 编织线黏连）、半宽 0.007、peak 0.88，细轻巧，视觉权重明显弱于 4 向剑刺
        private static float FaceTrefoils(float x, float y, float theta)
        {
            float total = 0f;
            for (int k = 0; k < 4; k++)
            {
                float nodeAng = k * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                for (int p = -1; p <= 1; p++)
                {
                    float leafAng = nodeAng + p * Mathf.PI / 3f; // -60°/0°/+60° 相对径向朝外
                    float centerR = FaceTrefoilRadius + FaceTrefoilLength * 0.5f;
                    float cx = centerR * Mathf.Cos(leafAng);
                    float cy = centerR * Mathf.Sin(leafAng);
                    float cosA = Mathf.Cos(leafAng);
                    float sinA = Mathf.Sin(leafAng);
                    float along = (x - cx) * cosA + (y - cy) * sinA;    // 沿叶瓣方向
                    float across = -(x - cx) * sinA + (y - cy) * cosA;  // 垂直叶瓣方向
                    total = Mathf.Max(total, Diamond(along, across, FaceTrefoilLength, FaceTrefoilHalfWidth) * FaceTrefoilPeak);
                }
            }
            return Mathf.Clamp01(total);
        }

        // 48 扇区古文铭文带：r∈[0.830,0.875] 内横竖折笔画（peak 0.85）+ 若有若无底衬 0.30；
        // 笔画轻巧有间隔，不刷成一坨实心带；剑刺径向穿过 0/90/180/270° 时与铭文带 Max 合成互不糊掉
        private static float FaceRuneBand(float r, float theta)
        {
            float band = SmoothBand(r, FaceRuneBandR0, FaceRuneBandR1, FaceRuneBandEdge);
            if (band <= 0f) return 0f;
            float baseA = band * FaceRuneBaseAlpha;
            float sectorRad = Mathf.PI * 2f / FaceRuneSectors;
            float ang = theta < 0f ? theta + Mathf.PI * 2f : theta;
            int k = (int)Mathf.Round(ang / sectorRad) % FaceRuneSectors;
            float stroke = 0f;
            for (int kk = k - 1; kk <= k + 1; kk++)
            {
                int idx = ((kk % FaceRuneSectors) + FaceRuneSectors) % FaceRuneSectors;
                float dAng = AngularDiff(ang, idx * sectorRad);
                stroke = Mathf.Max(stroke, FaceRuneStroke(idx, r, dAng) * band);
            }
            return Mathf.Clamp01(Mathf.Max(baseA, stroke));
        }

        // 每扇区确定性横竖折笔画（同索引跨机器稳定）：三种样式按 hash 轮换——横（径向短划）/竖（切向短划）/折（横+端部折）
        private static float FaceRuneStroke(int idx, float r, float dAng)
        {
            float h1 = Hash01(idx);
            float h2 = Hash01(idx * 7 + 3);
            float h3 = Hash01(idx * 13 + 5);
            float h4 = Hash01(idx * 17 + 11);
            float halfAng = 0.0050f + h1 * 0.0045f; // 笔画角度半宽 0.0050..0.0095 rad（1024² 下清晰挺拔且留足弧长呼吸感）
            if (Mathf.Abs(dAng) >= halfAng * 1.6f) return 0f;
            if (h4 < 0.34f)
            {
                // 横：径向短划
                float r0 = FaceRuneBandR0 + 0.004f + h2 * 0.010f;
                float r1 = r0 + 0.012f + h3 * 0.018f;
                if (r >= r0 && r <= r1) return FaceRuneStrokeAlpha;
            }
            else if (h4 < 0.67f)
            {
                // 竖：切向短划（径向窄、角度宽）
                float rMid = FaceRuneBandR0 + 0.006f + h2 * (FaceRuneBandR1 - FaceRuneBandR0 - 0.012f);
                if (Mathf.Abs(r - rMid) <= 0.004f + h3 * 0.005f) return FaceRuneStrokeAlpha;
            }
            else
            {
                // 折：横划 + 端部切向折一笔
                float r0 = FaceRuneBandR0 + 0.004f + h2 * 0.010f;
                float r1 = r0 + 0.012f + h3 * 0.018f;
                if (r >= r0 && r <= r1 && Mathf.Abs(dAng) < halfAng) return FaceRuneStrokeAlpha;
                if (r >= r1 - 0.005f && r <= r1 && Mathf.Abs(dAng) < halfAng * 1.6f) return FaceRuneStrokeAlpha;
            }
            return 0f;
        }

        // 菱形 SDF（旋转对齐坐标系）：|u|/len + |v|/width <= 1，边缘平滑
        private static float Diamond(float u, float v, float len, float width)
        {
            float d = Mathf.Abs(u) / Mathf.Max(0.001f, len) + Mathf.Abs(v) / Mathf.Max(0.001f, width);
            if (d >= 1f) return 0f;
            float edge = 1f - d;
            return edge * edge * (3f - 2f * edge); // SmoothStep 柔和边缘
        }

        // ---------- 面纹「完整版」族（精修 5 · 实验）：日式 AR 魔法阵参考图的完整复刻，只在悬浮/浮起态使用 ----------
        //
        // 【为什么悬浮态放得下完整版】旧面纹族被「够不够看清」压缩到 8 层；悬浮带 r∈[0.700,0.995] 的径向预算
        //   = 0.295×512 = **151 texel**（落地态只有 28–45 texel），盘缩放 1.25 → 世界带宽 0.295×1.25 = 0.369R
        //   （R=1.25 时 46cm），且悬浮高度 0.28–2.04m 不受贴地穿插/环缝预算约束、存在仅 ~4.6s
        //   → 参考图被落地态舍弃的元素（多层同心锐线、密排饰件、贯穿长针、4 向长枪、符文文字弧）在这里都能做。
        //
        // 【层序（r 由内到外；括号内为 texel 偏移，1 texel = 1/512 = 0.001953）】
        //   0.7000 带内窗（r < 0.700 严格归 0）                                                    (0)
        //   ① 0.7090 内护边细线 2.5tx α1.00                                                      (4.6)
        //   ② 0.7145–0.7310 符文文字弧 A：72 格，字高 8.4tx（≈4 倍 texel 底限）、3 笔/字 α0.70   (7.4–15.9)
        //   ③ 0.7360 / 0.7440 内双细线 2tx α1.00（夹住内星芒带）                                 (18.4 / 22.5)
        //   ④ 内星芒带：40 个 / 9° 均布，中心 0.7755，径向半长 13.1tx、弧向半长 13.3tx（弧长单位）(25.6–51.7)
        //   ⑤ 0.8070 中细线 2tx α1.00 ｜ 0.8140 / 0.8230 主环双粗线 4tx α1.00 ★glow rim 0.8185 (54.8 / 58.4 / 63.0)
        //   ⑥ 外星芒/鸢尾带：32 个 / 11.25° 均布，中心 0.8560，径向半长 13.3tx、弧向半长 23.0tx  (66.6–93.2)
        //   ⑦ 0.8880 / 0.8960 外双细线 2tx α1.00                                                (96.3 / 100.4)
        //   ⑧ 0.9020–0.9165 符文文字弧 B：96 格，字高 7.4tx α0.70                                (103.4–110.8)
        //   ⑨ 0.9230 外护边粗线 5tx α1.00 + 0.9315 平行细线 2.5tx α1.00（双收边）                (114.2 / 118.5)
        //   ⑩ 4 向叶刃（0/90/180/270°）：嵌套双轮廓细长叶（外叶 + 0.62 缩放内叶，两层 2tx 描边中空）
        //      + 基部两片圆弧钩瓣（花萼，向外后弯）；0.9180→0.9940（尖端 ≤0.995）                (111.6→150.5)
        //      最宽处半宽 10.2 tx（全宽 20.5 tx，落在离基部 ~1/3 处）；**不再有矩形枪格**
        //   ⑪ 精修 7：8 根贯穿长针整体删除（尘看新参考图后拍板「长针去掉」）
        //   全部为「平顶 + 1 texel AA」硬边；三层 alpha：1.00 主结构 / 0.70 饰件与文字 / 0.25 淡底衬。
        //
        // 【与旧族的关系（风格切换 + 旧族逐像素不变）】
        //   - 旧族（BuildFaceBodyTexture/BuildFaceGlowTexture/ComputeBodyIntensity/全部 Face*/Diamond/GaussLine）
        //     **一行不删不改**：地面掉落物 RingItemVisual → SoulRingVisual.Create(year, 0.70f) → GetOrCreateBodyTexture
        //     → s_faceBodyTex 旧缓存，逐像素不变（源码锁 + 变异自证双钉）。
        //   - 本族只写新函数 + 新缓存 s_faceFullBodyTex / s_faceFullGlowTex；选族只发生在
        //     PickFaceBodyTexture / PickFaceGlowTexture（读 cfg [魂环] 显示风格），而这两个 picker 只被 SyncOrbitState / SyncFloatUpState 调用。
        //   - 语汇复用：星芒三个尖瓣 + 硬菱形核的纯 SDF（GroundStarMotif / GroundHardPetal / GroundHardDiamond）
        //     与落地态共用一份实现——它们只吃 (u,v) 与 AA 宽度、与坐标系无关；落地态传 bucket 归一化 nu + 分轴 AA，
        //     本族传「半径单位」+ 各向同性 1 texel AA（u=径向偏移、v=中心半径×角差 = 弧长，两轴同量纲 → 圆 AA 正确）。
        private const float FaceFullMinR = 0.700f;             // 带内窗（与旧族同一套窗口纪律）
        private const float FaceFullMaxR = 0.995f;             // r >= 0.995 严格归 0
        private const float FaceFullTexel = 1f / 512f;         // 1024² 贴图：1 texel = 0.001953 半径单位
        private const float FaceFullAa = 1f / 512f;            // 全族硬边 AA = 1 texel（各向同性，见上）

        private const float FaceFullAlphaMain = 1.00f;         // 主结构（护边/双锐线/主环/长枪轮廓）
        private const float FaceFullAlphaOrnament = 0.70f;     // 饰件与文字（星芒/鸢尾/长针/符文笔画）
        // （曾有的「淡底衬 0.25」常量零消费——全族没有任何一层用它调 α，已连名一起删除；
        //   底衬语义现由各层自己的 α 表达，复活前先确认真有消费点。）

        private const float FaceFullInnerGuardR = 0.7090f;     // ① 内护边细线
        private const float FaceFullInnerGuardTexels = 2.5f;
        private const float FaceFullTextAR0 = 0.7145f;         // ② 文字弧 A 带
        private const float FaceFullTextAR1 = 0.7310f;
        private const int FaceFullTextACells = 72;
        private const float FaceFullInnerLineAR = 0.7360f;     // ③ 内双细线
        private const float FaceFullInnerLineBR = 0.7440f;
        private const float FaceFullLineTexels = 2.0f;         // 双细线/中细线统一 2 texel
        private const int FaceFullStarCount = 40;              // ④ 内星芒 40 个（9° 均布）
        private const float FaceFullStarBandC = 0.7755f;       // 中心（径向/弧向半长见 FaceFullStarRadialHalf/ArcHalf）
        private const float FaceFullMidLineR = 0.8070f;        // ⑤ 中细线
        private const float FaceFullMainRingR0 = 0.8140f;      // ⑤ 主环双粗线（glow rim 取两者中点 0.8185）
        private const float FaceFullMainRingR1 = 0.8230f;
        private const float FaceFullMainRingTexels = 4.0f;
        private const int FaceFullIrisCount = 32;              // ⑥ 外星芒/鸢尾 32 个（11.25° 均布）
        private const float FaceFullIrisBandC = 0.8560f;       // 中心（径向/弧向半长见 FaceFullIrisRadialHalf/ArcHalf）
        private const float FaceFullOuterLineAR = 0.8880f;     // ⑦ 外双细线
        private const float FaceFullOuterLineBR = 0.8960f;
        private const float FaceFullTextBR0 = 0.9020f;         // ⑧ 文字弧 B 带
        private const float FaceFullTextBR1 = 0.9165f;
        private const int FaceFullTextBCells = 96;
        private const float FaceFullGuardR = 0.9230f;          // ⑨ 外护边粗线 + 平行细线
        private const float FaceFullGuardTexels = 5.0f;
        private const float FaceFullGuardLineR = 0.9315f;
        private const float FaceFullGuardLineTexels = 2.5f;
        // ⑩ 4 向叶刃（0/90/180/270°）：参考图最外围那种「嵌套双轮廓细长叶刃」——外层一片尖叶 + 内层一片同形小叶，
        //    两层都是描边中空（stroke 2 texel），基部不是矩形横档，而是两片向外后弯的圆弧钩瓣（花萼）搭回环上。
        //    最宽处约在离基部 1/3 处（FaceFullLeafHalfWidth 的峰），基部微张（PeakWidth × 0.35）。
        private const float FaceFullLeafBaseR = 0.9180f;        // 基部（＝原枪根；压在文字弧 B 之外 0.8 texel）
        private const float FaceFullLeafTipR = 0.9940f;         // 尖端 ≤ 0.995（不被窗口截平头）
        private const float FaceFullLeafHalfWidthMax = 0.0156f; // 外叶最宽处半宽 8.0 texel → 全宽 16.0 texel（读图定的细长比例，见族头 ⑩）
        private const float FaceFullLeafStrokeTexels = 2.0f;    // 单层描边厚度 2 texel（中空：里外都不填实）
        private const float FaceFullLeafInnerScale = 0.62f;     // 内叶同形缩放（参考图约 0.55–0.65）
        private const float FaceFullLeafInnerT0 = 0.06f;        // 内叶基部内缩（归一化轴向 0..1）
        private const float FaceFullLeafInnerT1 = 0.90f;        // 内叶尖端内缩（短于外叶尖端 → 嵌套感）
        private const float FaceFullLeafBaseOpen = 0.35f;       // 基部微张量（= 峰宽的 35%）
        // 剖面归一化峰值：0.751493（flareExp=0.75/baseOpen=0.35/tipTaper=0.75 下的最大值，离线扫点求得）。
        // 除它之后 FaceFullLeafHalfWidthMax 就真的是「最宽处半宽」，否则实际最宽只有 0.72 倍（会读成瘦三角）。
        private const float FaceFullLeafProfilePeak = 0.751493f;
        private const float FaceFullLeafBodyT0 = 0.02f;         // 叶身起点（其下是 2texel 细茎；峰值因此落在环外沿附近 r≈0.937）
        private const float FaceFullLeafFlareExp = 0.75f;       // 张开的幂次（决定最宽处落在 ~1/3 处）
        private const float FaceFullLeafTipTaper = 0.75f;       // 收尖指数（峰到尖 1.8:1，与参考图一致）
        // 基部钩瓣（花萼）：以 (HookCenterU, 0) 为心、半径 [R, R+厚] 的圆弧带，取 ±(A0..A1) 角度窗口 —— 向外后弯的小钩
        private const float FaceFullLeafHookCenterU = 0.0040f;  // 钩瓣圆心（径向偏移，略在基部外侧）
        private const float FaceFullLeafHookRadius = 0.0200f;   // 10.2 texel
        private const float FaceFullLeafHookTexels = 2.5f;      // 弧带厚 2.5 texel
        private const float FaceFullLeafHookA0Deg = 15f;        // 角度窗口近端（贴着叶身内侧）
        private const float FaceFullLeafHookA1Deg = 105f;       // 角度窗口远端（钩回基部，末端 r≈0.9175 不进文字弧 B）

        // 内星芒（40）参数：**四尖瓣星**（径向内/外各一尖瓣 + 切向左/右各一尖瓣，全部线性收窄到尖）
        //   + 鸢尾外撇短瓣 + 硬菱形核。禁「矩形横臂」——实测矩形横臂会读成十字/飞机，尖瓣才像参考图的芒。
        private const float FaceFullStarRadialHalf = 0.0255f;  // 径向半长 13.1 texel
        private const float FaceFullStarArcHalf = 0.0300f;     // 弧向半长 15.4 texel（比径向长 18% → 横张的星）
        private const float FaceFullStarBaseArc = 0.0075f;     // 径向尖瓣底部弧向半宽 3.8 texel
        private const float FaceFullStarBaseRad = 0.0070f;     // 切向尖瓣底部径向半宽 3.6 texel
        private const float FaceFullStarInwardLen = 0.0210f;   // 向内（-u）尖瓣长度 10.8 texel
        private const float FaceFullStarBarbBaseU = -0.0030f;  // 外撇短瓣（鸢尾）
        private const float FaceFullStarBarbApexU = 0.0110f;
        private const float FaceFullStarBarbBaseV = 0.0050f;
        private const float FaceFullStarBarbApexV = 0.0180f;
        private const float FaceFullStarBarbHalf = 0.0038f;
        private const float FaceFullStarCoreHalf = 0.0055f;    // 硬菱形核半长 2.8 texel

        // 外星芒/鸢尾（32）参数：比内星芒更大更张开（径向 13.3texel / 弧向 23.0texel），鸢尾短瓣外撇到 17.4texel
        private const float FaceFullIrisRadialHalf = 0.0260f;
        private const float FaceFullIrisArcHalf = 0.0450f;
        private const float FaceFullIrisBaseArc = 0.0105f;
        private const float FaceFullIrisBaseRad = 0.0090f;
        private const float FaceFullIrisInwardLen = 0.0215f;
        private const float FaceFullIrisBarbBaseU = -0.0040f;
        private const float FaceFullIrisBarbApexU = 0.0150f;
        private const float FaceFullIrisBarbBaseV = 0.0080f;
        private const float FaceFullIrisBarbApexV = 0.0300f;
        private const float FaceFullIrisBarbHalf = 0.0060f;
        private const float FaceFullIrisCoreHalf = 0.0090f;

        // glow：rim 必须与新族主环双粗线中点同值（0.8185），**绝不复用旧族 0.778 死值**（否则 rim 落在 0.778/0.80
        // = 0.9725R 偏内 2.7%，会读成「主环里侧多出一条亮线」）。硬切留在主环外侧、不压外星芒带。
        private const float FaceFullGlowRimCenter = 0.8185f;   // = (FaceFullMainRingR0 + FaceFullMainRingR1) / 2
        private const float FaceFullGlowSigma = 0.0075f;       // 3.8 texel：锐核心
        private const float FaceFullGlowPeak = 0.16f;
        private const float FaceFullGlowHardCut = 0.8500f;     // 主环外 0.027（≈3.6σ）硬切
        private const float FaceFullGlowBloomSigma = 0.0260f;  // 宽晕（霓虹过曝感），与锐核取 Max
        private const float FaceFullGlowBloomPeak = 0.055f;
        private const float FaceFullGlowBloomHardCut = 0.9140f;

        // 面纹完整版饰件参数（四尖瓣星 + 鸢尾外撇短瓣 + 硬菱形核）；半径单位（1 texel = 1/512）
        private struct FaceFullMotifSpec
        {
            public float RadialHalf, ArcHalf;      // 主体半长（径向 / 弧向）
            public float BaseArc, BaseRad;         // 径向尖瓣底部弧向半宽 / 切向尖瓣底部径向半宽
            public float InwardLen;                // 向内（-u）尖瓣长度
            public float BarbBaseU, BarbApexU, BarbBaseV, BarbApexV, BarbHalf;   // 外撇短瓣
            public float CoreHalf;                 // 硬菱形核半长
        }

        private static readonly FaceFullMotifSpec s_faceFullStarSpec = new FaceFullMotifSpec
        {
            RadialHalf = FaceFullStarRadialHalf, ArcHalf = FaceFullStarArcHalf,
            BaseArc = FaceFullStarBaseArc, BaseRad = FaceFullStarBaseRad, InwardLen = FaceFullStarInwardLen,
            BarbBaseU = FaceFullStarBarbBaseU, BarbApexU = FaceFullStarBarbApexU,
            BarbBaseV = FaceFullStarBarbBaseV, BarbApexV = FaceFullStarBarbApexV, BarbHalf = FaceFullStarBarbHalf,
            CoreHalf = FaceFullStarCoreHalf
        };

        private static readonly FaceFullMotifSpec s_faceFullIrisSpec = new FaceFullMotifSpec
        {
            RadialHalf = FaceFullIrisRadialHalf, ArcHalf = FaceFullIrisArcHalf,
            BaseArc = FaceFullIrisBaseArc, BaseRad = FaceFullIrisBaseRad, InwardLen = FaceFullIrisInwardLen,
            BarbBaseU = FaceFullIrisBarbBaseU, BarbApexU = FaceFullIrisBarbApexU,
            BarbBaseV = FaceFullIrisBarbBaseV, BarbApexV = FaceFullIrisBarbApexV, BarbHalf = FaceFullIrisBarbHalf,
            CoreHalf = FaceFullIrisCoreHalf
        };

        // 面纹饰件本体（u=径向偏移、v=弧长偏移，均半径单位）：四个线性收窄尖瓣（径向 +u/-u、切向 +v/-v）
        //   + 两片外撇短瓣 + 硬菱形核。切向尖瓣用「交换 u/v」复用同一个尖瓣 SDF（GroundHardPetal 只吃
        //   (轴向, 侧向) 两个标量，与坐标系无关）——与落地态星芒同一套语汇，此处只改坐标约定与 AA 尺度。
        private static float FaceFullMotif(float u, float v, FaceFullMotifSpec spec)
        {
            float aa = FaceFullAa;
            float cov = GroundHardPetal(u, v, -0.004f, spec.RadialHalf, 0f, 0f, spec.BaseArc, aa, aa);
            cov = Mathf.Max(cov, GroundHardPetal(-u, v, -0.004f, spec.InwardLen, 0f, 0f, spec.BaseArc * 0.8f, aa, aa));
            cov = Mathf.Max(cov, GroundHardPetal(v, u, -0.003f, spec.ArcHalf, 0f, 0f, spec.BaseRad, aa, aa));
            cov = Mathf.Max(cov, GroundHardPetal(-v, u, -0.003f, spec.ArcHalf, 0f, 0f, spec.BaseRad, aa, aa));
            cov = Mathf.Max(cov, GroundHardPetal(u, v, spec.BarbBaseU, spec.BarbApexU,
                spec.BarbBaseV, spec.BarbApexV, spec.BarbHalf, aa, aa));
            cov = Mathf.Max(cov, GroundHardPetal(u, v, spec.BarbBaseU, spec.BarbApexU,
                -spec.BarbBaseV, -spec.BarbApexV, spec.BarbHalf, aa, aa));
            return Mathf.Max(cov, GroundHardDiamond(u, v, spec.CoreHalf, spec.CoreHalf, aa, aa));
        }

        // 半径单位的硬边平顶细线：总厚 widthTexels（texel→半径单位），两侧各 1 texel AA
        private static float FaceFullLineR(float r, float centerR, float widthTexels)
        {
            float half = widthTexels * FaceFullTexel * 0.5f;
            if (half <= 0f) return 0f;
            return Mathf.Clamp01((half - Mathf.Abs(r - centerR)) / FaceFullAa + 0.5f);
        }

        // 轴对齐硬边矩形覆盖率（u=径向偏移、v=弧长，均半径单位；cu/cv 为中心）
        private static float FaceFullRect(float u, float v, float halfU, float halfV, float cu, float cv)
        {
            float du = halfU - Mathf.Abs(u - cu);
            if (du <= -FaceFullAa) return 0f;
            float dv = halfV - Mathf.Abs(v - cv);
            if (dv <= -FaceFullAa) return 0f;
            return Mathf.Min(Mathf.Clamp01(du / FaceFullAa + 0.5f), Mathf.Clamp01(dv / FaceFullAa + 0.5f));
        }

        // 符文文字弧：cells 个等分字格，每格 3 笔（竖 / 横 / 侧竖短笔）由 Hash01 确定性选出 —— 只借「古文铭文」的
        //   横竖折笔画语汇排成字弧感（不抄任何真实文字系统）；字高 = 带高（8.4 / 7.4 texel，远高于 2 texel 底限），
        //   笔画半厚 ≈1.1 texel。同索引跨机器稳定（联机一致性），与旧族 FaceRuneStroke 同一套 Hash01 纪律。
        private static float FaceFullRuneArc(float r, float theta, float bandR0, float bandR1, int cells)
        {
            if (r < bandR0 - 0.004f || r > bandR1 + 0.004f) return 0f;
            float step = Mathf.PI * 2f / cells;
            int k = Mathf.RoundToInt(theta / step);
            int idx = ((k % cells) + cells) % cells;
            float dAng = AngularDiff(theta, idx * step);
            float halfArc = step * 0.5f * bandR1;         // 每格弧半宽（半径单位，按带外沿算，宁大勿小）
            float v = r * dAng;                          // 弧长偏移
            float glyphArc = halfArc * 0.40f;            // 字半宽 = 格宽 80%
            float h = bandR1 - bandR0;
            float u = r - bandR0 - h * 0.5f;             // 带内相对径向位置（0 = 带心）
            float h1 = Hash01(idx * 3 + 1);
            float h2 = Hash01(idx * 5 + 2);
            float h3 = Hash01(idx * 7 + 3);
            float stroke = FaceFullAa * 0.55f;           // 笔画半厚 ≈1.1 texel
            // 笔 1：竖（带内偏 v）
            float cov = FaceFullRect(u, v, h * 0.34f, stroke, 0f, (h2 - 0.5f) * glyphArc * 1.10f);
            // 笔 2：横（带内偏 u）
            cov = Mathf.Max(cov, FaceFullRect(u, v, stroke, glyphArc, (h1 - 0.5f) * h * 0.50f, 0f));
            // 笔 3：侧竖短笔（往一侧收口，出「字」的封闭感）
            cov = Mathf.Max(cov, FaceFullRect(u, v, h * 0.30f, stroke * 0.9f,
                (h3 - 0.5f) * h * 0.40f, (h3 < 0.5f ? -1f : 1f) * glyphArc * 0.86f));
            return cov * FaceFullAlphaOrnament;
        }

        // 密排锐星芒/鸢尾带：count 个均布饰件（u=径向、v=弧长，均半径单位）；饰件本体见 FaceFullMotif
        private static float FaceFullMotifBand(float r, float theta, int count, float centerR, FaceFullMotifSpec spec)
        {
            float u = r - centerR;
            if (u < -spec.RadialHalf * 1.3f || u > spec.RadialHalf * 1.3f) return 0f;   // 径向快跳过
            float step = Mathf.PI * 2f / count;
            float dAng = AngularDiff(theta, Mathf.Round(theta / step) * step);
            float v = centerR * dAng;
            if (Mathf.Abs(v) > spec.ArcHalf * 1.2f) return 0f;                          // 弧向快跳过
            // 饰件臂走 0.70 饰件档；硬菱形核提到 1.00 主结构档 —— 参考图里最亮的就是每颗饰件的中心
            float core = GroundHardDiamond(u, v, spec.CoreHalf, spec.CoreHalf, FaceFullAa, FaceFullAa);
            return Mathf.Max(FaceFullMotif(u, v, spec) * FaceFullAlphaOrnament, core * FaceFullAlphaMain);
        }

        // 叶刃半宽（叶自身归一化轴向 tt∈(0,1)）：基部微张（峰宽 ×FaceFullLeafBaseOpen）→ tt≈0.3 最宽 → 锐尖归零。
        // 两条对称曲线（不是直线三角）：flare 项管「先微张」，(1−tt)^TipTaper 管「长收尖」。
        private static float FaceFullLeafHalfWidth(float tt, float wMax)
        {
            if (tt <= 0f || tt >= 1f) return 0f;
            float flare = FaceFullLeafBaseOpen
                + (1f - FaceFullLeafBaseOpen) * Mathf.Sin(Mathf.PI * Mathf.Pow(tt, FaceFullLeafFlareExp));
            return wMax * flare * Mathf.Pow(1f - tt, FaceFullLeafTipTaper) / FaceFullLeafProfilePeak;
        }

        // 单片叶刃的**描边**覆盖率：到叶边距离 |(|v| − w(t))| ≤ 半个 stroke（中空：叶内叶外都不填）。
        // 尖端因 w→0 自然由两条侧边收成一点；基部是开口（由钩瓣搭接），不做封口。
        private static float FaceFullLeafOutline(float u, float vAbs, float len, float wMax,
            float t0, float t1, float strokeHalf)
        {
            float t = u / len;
            if (t <= t0 || t >= t1) return 0f;
            float tt = (t - t0) / (t1 - t0);
            float w = FaceFullLeafHalfWidth(tt, wMax);
            if (w <= 0f) return 0f;
            float d = Mathf.Abs(vAbs - w);
            return Mathf.Clamp01((strokeHalf - d) / FaceFullAa + 0.5f);
        }

        // 基部钩瓣（花萼）：圆弧带（不是矩形横档）—— 只取本侧的 dv（sgn 分开上下两片），
        //   径向余量与角度余量各自按 1 texel 收 AA；两端开口，读作「向外后弯的小钩」。
        private static float FaceFullLeafHook(float u, float v, float sgn)
        {
            float du = u - FaceFullLeafHookCenterU;
            float ad = Mathf.Abs(du);
            float R = FaceFullLeafHookRadius;
            float thick = FaceFullLeafHookTexels * FaceFullTexel;
            if (ad > R + thick + FaceFullAa * 2f) return 0f;
            if (sgn * v < -FaceFullAa) return 0f;
            float av = Mathf.Abs(v);
            float rad = Mathf.Sqrt(du * du + av * av);
            float dRad = Mathf.Min(rad - R, R + thick - rad);
            if (dRad <= -FaceFullAa) return 0f;
            float ang = Mathf.Atan2(av, du) * Mathf.Rad2Deg;
            float dAngDeg = Mathf.Min(ang - FaceFullLeafHookA0Deg, FaceFullLeafHookA1Deg - ang);
            float dArc = dAngDeg * Mathf.Deg2Rad * R;      // 角度余量换成弧长（半径单位）
            if (dArc <= -FaceFullAa) return 0f;
            float covRad = Mathf.Clamp01(dRad / FaceFullAa + 0.5f);
            float covArc = Mathf.Clamp01(dArc / FaceFullAa + 0.5f);
            return Mathf.Min(covRad, covArc);
        }

        // ⑩ 4 向叶刃（0°/90°/180°/270°）：外叶 + 0.62 缩放内叶（两层描边中空）+ 基部两片圆弧钩瓣。
        //   v 用「当前半径 × 角差」的弧长（形状在弧长空间里定义，四方位与内侧饰件不会互相挤压）。
        private static float FaceFullLeafBlades(float r, float theta)
        {
            if (r < FaceFullLeafBaseR - 0.004f || r > FaceFullLeafTipR + 0.004f) return 0f;
            float len = FaceFullLeafTipR - FaceFullLeafBaseR;
            float u = r - FaceFullLeafBaseR;
            float strokeHalf = FaceFullLeafStrokeTexels * FaceFullTexel * 0.5f;
            float bodyU = FaceFullLeafBodyT0 * len;     // 叶身起点（其下是细茎）
            float stemHalf = FaceFullTexel;             // 细茎半宽 1 texel（全宽 2 texel）
            float total = 0f;
            for (int k = 0; k < 4; k++)
            {
                float dAng = AngularDiff(theta, k * Mathf.PI * 0.5f);
                float v = r * dAng;
                if (Mathf.Abs(v) > FaceFullLeafHalfWidthMax * 1.35f && Mathf.Abs(u) > FaceFullLeafHookRadius) continue;
                float vAbs = Mathf.Abs(v);
                // 细茎（基部→叶身起点，2 texel 宽）：让叶刃像「长在环上的叶」而不是直接贴一条三角
                if (u >= -FaceFullAa && u <= bodyU + FaceFullAa)
                    total = Mathf.Max(total, Mathf.Clamp01((stemHalf - vAbs) / FaceFullAa + 0.5f) * FaceFullAlphaMain);
                // 外叶（叶身：BodyT0 → 尖端）
                total = Mathf.Max(total, FaceFullLeafOutline(u, vAbs, len, FaceFullLeafHalfWidthMax,
                    FaceFullLeafBodyT0, 1f, strokeHalf) * FaceFullAlphaMain);
                // 内叶（同形 0.62 缩放 + 轴向内缩 → 嵌套双轮廓）
                float wInner = FaceFullLeafHalfWidthMax * FaceFullLeafInnerScale;
                total = Mathf.Max(total, FaceFullLeafOutline(u, vAbs, len, wInner,
                    FaceFullLeafInnerT0, FaceFullLeafInnerT1, strokeHalf) * FaceFullAlphaMain);
                // 内叶基部横封（一小段切向描边）：否则内叶只剩两条悬空线，读不出「完整小叶」
                float capU = (FaceFullLeafBodyT0 + FaceFullLeafInnerT0 * (1f - FaceFullLeafBodyT0)) * len;
                if (Mathf.Abs(u - capU) <= strokeHalf)
                {
                    float capHalf = FaceFullLeafHalfWidth(0.02f, wInner);
                    total = Mathf.Max(total, Mathf.Clamp01((capHalf - vAbs) / FaceFullAa + 0.5f) * FaceFullAlphaMain);
                }
                // 基部两片钩瓣（向外后弯）
                total = Mathf.Max(total, FaceFullLeafHook(u, v, 1f) * FaceFullAlphaMain);
                total = Mathf.Max(total, FaceFullLeafHook(u, v, -1f) * FaceFullAlphaMain);
            }
            return Mathf.Clamp01(total);
        }

        // 面纹完整版 Max 合成（层序见本族常量区注释；全部硬边、三层 alpha）
        private static float ComputeFaceFullIntensity(float r, float theta)
        {
            float a = 0f;
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullInnerGuardR, FaceFullInnerGuardTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullRuneArc(r, theta, FaceFullTextAR0, FaceFullTextAR1, FaceFullTextACells));
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullInnerLineAR, FaceFullLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullInnerLineBR, FaceFullLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullMotifBand(r, theta, FaceFullStarCount, FaceFullStarBandC, s_faceFullStarSpec));
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullMidLineR, FaceFullLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullMainRingR0, FaceFullMainRingTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullMainRingR1, FaceFullMainRingTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullMotifBand(r, theta, FaceFullIrisCount, FaceFullIrisBandC, s_faceFullIrisSpec));
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullOuterLineAR, FaceFullLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullOuterLineBR, FaceFullLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullRuneArc(r, theta, FaceFullTextBR0, FaceFullTextBR1, FaceFullTextBCells));
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullGuardR, FaceFullGuardTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLineR(r, FaceFullGuardLineR, FaceFullGuardLineTexels) * FaceFullAlphaMain);
            a = Mathf.Max(a, FaceFullLeafBlades(r, theta));
            return Mathf.Clamp01(a);
        }

        // 面纹完整版体纹理 1024×1024：窗口 r∈[0.700,0.995] 外直接写 0（免 Atan2/图案采样）；
        // mipmap + 三线性 + aniso 8（悬浮盘会斜视、且外缘是细线）
        private static Texture2D BuildFaceFullBodyTexture()
        {
            const int size = 1024;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_body_full";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= FaceFullMinR && r < FaceFullMaxR)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float af = ComputeFaceFullIntensity(r, theta);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // 面纹完整版 glow 1024×1024：锐核（rim=主环中点 0.8185、σ=0.0075、peak 0.16、cut 0.850）
        //   + 宽晕（σ=0.026、peak 0.055、cut 0.914）取 Max —— 同一个参数化 ComputeGlowIntensity，只是两组参数。
        //   两者硬切都在主环之外、不压外星芒带（0.830–0.882），绝不外溢成"光晕裙"。
        private static Texture2D BuildFaceFullGlowTexture()
        {
            const int size = 1024;
            float rim = FaceFullGlowRimCenter;
            float skipLow = rim - FaceFullGlowSigma * 4f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_glow_full";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r < FaceFullGlowBloomHardCut)
                    {
                        float af = ComputeGlowIntensity(r, rim, FaceFullGlowSigma, FaceFullGlowPeak, FaceFullGlowHardCut);
                        af = Mathf.Max(af, ComputeGlowIntensity(r, rim, FaceFullGlowBloomSigma,
                            FaceFullGlowBloomPeak, FaceFullGlowBloomHardCut));
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // ---------- 面纹「素阵」族（第 3 轮：黑白素雅单带魔法阵；尘参考图同构简化） ----------
        //
        // 读图四要素 → 本族层序（径向位置均半径单位，texel = 1/512）：
        //   ① 一条灰半透宽双带：两条 2.4 texel 黑锐线（0.7300 / 0.8460）夹一片平顶灰带填充（0.7360–0.8420，
        //      = 54.3 texel 宽，α 0.35）——这是整张盘的“体”，其余都是压在它上面的线；
        //   ② 带上密排 32 颗小四芒星（径向半长 13.3 tx / 弧向 15.4 tx，压在**外侧锐线**上、跨线 50%），
        //      另 8 颗更大结簇（45°，径向 17.4 tx / 弧向 23.6 tx）——与新版「32+8」同一节奏，但剪影更小更秀；
        //   ③ 带内外两圈细字弧（内 0.7080–0.7232 / 外 0.8880–0.9032，字高各 7.8 tx ≫ 2 tx 底限）；
        //   ④ 四正位**嵌套双叶刃**（此语汇只属悬浮 FacePlain 口径）：直接调用 FaceFullLeafBlades（r7 叶形一行
        //      不重写），因而自带外叶 + 内叶双轮廓与基部双钩瓣；叶基 0.9180 落在发丝线 0.9080 之外、叶尖 0.9940 < 0.995。
        //      ★ 与落地 GroundPlain 不同语汇：窄带径向预算只有 29–90 texel，那里只把缩放的 len/wMax 实参喂给
        //        FaceFullLeafOutline → **单层中空叶刃**（无内叶、无钩瓣），见 GroundPlainLeafBlades；两处注释不得混写；
        //   ⑤ 无 glow 雾/无齿/无点列/无大锚：素雅靠“细线与灰带”自己立住；悬浮态的淡核心光见 FacePlainGlow*（peak 0.06）。
        //
        // 层位对账（由内到外，单调递增，均在窗 [0.700, 0.995] 内）：
        //   0.7080 字弧A内沿 → 0.7232 字弧A外沿 → 0.7300 内锐线 → 0.7360 灰带内沿
        //   → 0.8420 灰带外沿 → 0.8460 外锐线/星心 → 0.8880 字弧B内沿 → 0.9032 字弧B外沿
        //   → 0.9080 发丝线 → 0.9180 叶基 → 0.9940 叶尖
        private const float FacePlainMinR = 0.700f;             // 带内窗（三族同一套窗口纪律）
        private const float FacePlainMaxR = 0.995f;             // r >= 0.995 严格归 0

        // 本族自建两档 alpha（素雅：灰带 0.35 / 锐线发丝线与叶刃 1.00）；
        //   第三档「字弧与星饰 0.70」**不在本族建**：字弧走 FaceFullRuneArc（内部乘 FaceFullAlphaOrnament），
        //   星饰走 FaceFullMotifBand（内部乘 FaceFullAlphaOrnament/FaceFullAlphaMain）——即真源就在完整版族里。
        //   原「素阵字弧 α 0.70」常量声明后零消费（假保证），已连名删除；要单独调素阵字弧浓淡属新需求（见参数契约 §8.5）。
        private const float FacePlainAlphaBand = 0.35f;          // 灰半透带填充
        private const float FacePlainAlphaMain = 1.00f;          // 锐线/发丝线/叶刃

        private const float FacePlainTextInR0 = 0.7080f;         // ① 内字弧
        private const float FacePlainTextInR1 = 0.7232f;         //   字高 7.8 texel
        private const int FacePlainTextInCells = 72;
        private const float FacePlainInnerLineR = 0.7300f;       // ② 内锐线
        private const float FacePlainLineTexels = 2.4f;
        private const float FacePlainBandR0 = 0.7360f;           // ③ 灰带平顶
        private const float FacePlainBandR1 = 0.8420f;           //   带宽 54.3 texel
        private const float FacePlainOuterLineR = 0.8460f;       // ④ 外锐线（星心就压在这条线上）
        private const float FacePlainStarCenterR = 0.8460f;      // ⑤ 32 小四芒星中心（与外侧锐线同半径）
        private const float FacePlainTextOutR0 = 0.8880f;        // ⑦ 外字弧
        private const float FacePlainTextOutR1 = 0.9032f;        //   字高 7.8 texel
        private const int FacePlainTextOutCells = 96;
        private const float FacePlainHairR = 0.9080f;            // ⑧ 发丝线（外字弧之外、叶基之内）
        private const float FacePlainHairTexels = 1.5f;

        // 32 小四芒星（径向半长 13.3 tx / 弧向 15.4 tx）
        private const float FacePlainStarRadialHalf = 0.0260f;
        private const float FacePlainStarArcHalf = 0.0300f;
        private const float FacePlainStarBaseArc = 0.0070f;
        private const float FacePlainStarBaseRad = 0.0065f;
        private const float FacePlainStarInwardLen = 0.0190f;
        private const float FacePlainStarBarbBaseU = -0.0030f;
        private const float FacePlainStarBarbApexU = 0.0100f;
        private const float FacePlainStarBarbBaseV = 0.0045f;
        private const float FacePlainStarBarbApexV = 0.0165f;
        private const float FacePlainStarBarbHalf = 0.0035f;
        private const float FacePlainStarCoreHalf = 0.0050f;

        // 8 大结簇（45°；径向半长 17.4 tx / 弧向 23.6 tx = 小星的 1.31/1.53 倍）
        private const float FacePlainClusterRadialHalf = 0.0340f;
        private const float FacePlainClusterArcHalf = 0.0460f;
        private const float FacePlainClusterBaseArc = 0.0095f;
        private const float FacePlainClusterBaseRad = 0.0080f;
        private const float FacePlainClusterInwardLen = 0.0220f;
        private const float FacePlainClusterBarbBaseU = -0.0035f;
        private const float FacePlainClusterBarbApexU = 0.0130f;
        private const float FacePlainClusterBarbBaseV = 0.0065f;
        private const float FacePlainClusterBarbApexV = 0.0240f;
        private const float FacePlainClusterBarbHalf = 0.0050f;
        private const float FacePlainClusterCoreHalf = 0.0075f;

        // 32 小星 + 8 大结簇的**密度**真源在 Core（与落地星芒族同一份 11.25° / 45° 节奏表：45° = 4×11.25°
        //   → 结簇正落在每第 4 颗星上）。这里只做转发，禁再写第二份 32 / 8 字面量——
        //   A3 缺口修复：合成处原先误引不存在的 FaceFullAnchorCount（FaceFull 族根本没有大锚层，
        //   它的两层是 40 内星芒 / 32 外星芒），本族按族头与 Core 头部拍板口径走「32 + 8」。
        private const int FacePlainStarCount = SoulRingGroundBandRules.StarCount;        // 32（11.25° 均布）
        private const int FacePlainClusterCount = SoulRingGroundBandRules.AnchorCount;   // 8（45° 均布）

        // 悬浮态淡核心光（素雅：peak 0.06，仅为年份色在线上有一层薄雾光，不得读成霓虹）
        private const float FacePlainGlowRimCenter = 0.8460f;    // = FacePlainOuterLineR
        private const float FacePlainGlowSigma = 0.0075f;        // 3.8 texel
        private const float FacePlainGlowPeak = 0.06f;
        private const float FacePlainGlowHardCut = 0.8700f;      // 主锐线之外 0.024（≈3.2σ）硬切，不碰外字弧 0.8880

        // 32 小星 + 8 大结簇 = 同一套尖瓣/外撇瓣/硬菱形核语汇（与完整版共用 FaceFullMotifSpec / FaceFullMotifBand）
        private static readonly FaceFullMotifSpec s_facePlainStarSpec = new FaceFullMotifSpec
        {
            RadialHalf = FacePlainStarRadialHalf, ArcHalf = FacePlainStarArcHalf,
            BaseArc = FacePlainStarBaseArc, BaseRad = FacePlainStarBaseRad, InwardLen = FacePlainStarInwardLen,
            BarbBaseU = FacePlainStarBarbBaseU, BarbApexU = FacePlainStarBarbApexU,
            BarbBaseV = FacePlainStarBarbBaseV, BarbApexV = FacePlainStarBarbApexV, BarbHalf = FacePlainStarBarbHalf,
            CoreHalf = FacePlainStarCoreHalf
        };

        private static readonly FaceFullMotifSpec s_facePlainClusterSpec = new FaceFullMotifSpec
        {
            RadialHalf = FacePlainClusterRadialHalf, ArcHalf = FacePlainClusterArcHalf,
            BaseArc = FacePlainClusterBaseArc, BaseRad = FacePlainClusterBaseRad, InwardLen = FacePlainClusterInwardLen,
            BarbBaseU = FacePlainClusterBarbBaseU, BarbApexU = FacePlainClusterBarbApexU,
            BarbBaseV = FacePlainClusterBarbBaseV, BarbApexV = FacePlainClusterBarbApexV, BarbHalf = FacePlainClusterBarbHalf,
            CoreHalf = FacePlainClusterCoreHalf
        };

        // 灰带填充：平顶（内沿/外沿各 1 texel AA）× α 0.35。素雅的“体”就靠这一片。
        private static float FacePlainBandFill(float r)
        {
            float half = (FacePlainBandR1 - FacePlainBandR0) * 0.5f;
            float c = (FacePlainBandR0 + FacePlainBandR1) * 0.5f;
            return Mathf.Clamp01((half - Mathf.Abs(r - c)) / FaceFullAa + 0.5f) * FacePlainAlphaBand;
        }

        // 素阵 Max 合成（层序 = 上面常量区第①–⑤条；字弧/饰件/叶刃均复用完整版函数，本族只写“带 + 窗 + 三档 α”）
        private static float ComputeFacePlainIntensity(float r, float theta)
        {
            float a = 0f;
            a = Mathf.Max(a, FaceFullRuneArc(r, theta, FacePlainTextInR0, FacePlainTextInR1, FacePlainTextInCells));
            a = Mathf.Max(a, FaceFullLineR(r, FacePlainInnerLineR, FacePlainLineTexels) * FacePlainAlphaMain);
            a = Mathf.Max(a, FacePlainBandFill(r));
            a = Mathf.Max(a, FaceFullLineR(r, FacePlainOuterLineR, FacePlainLineTexels) * FacePlainAlphaMain);
            a = Mathf.Max(a, FaceFullMotifBand(r, theta, FacePlainStarCount, FacePlainStarCenterR, s_facePlainStarSpec));
            a = Mathf.Max(a, FaceFullMotifBand(r, theta, FacePlainClusterCount, FacePlainStarCenterR, s_facePlainClusterSpec));
            a = Mathf.Max(a, FaceFullRuneArc(r, theta, FacePlainTextOutR0, FacePlainTextOutR1, FacePlainTextOutCells));
            a = Mathf.Max(a, FaceFullLineR(r, FacePlainHairR, FacePlainHairTexels) * FacePlainAlphaMain);
            // ④ 四正位嵌套双叶刃：**原地复用** r7 叶刃函数（不重写、不参数化），与新版共用同一份叶形
            a = Mathf.Max(a, FaceFullLeafBlades(r, theta));
            return Mathf.Clamp01(a);
        }

        // 素阵体纹理 1024×1024（窗口 [0.700,0.995] 外直接写 0；mipmap + 三线性 + aniso 8，与完整版同采样参数）
        private static Texture2D BuildFacePlainBodyTexture()
        {
            const int size = 1024;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_body_plain";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= FacePlainMinR && r < FacePlainMaxR)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float af = ComputeFacePlainIntensity(r, theta);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // 素阵淡核心光 512×512（rim = 外侧锐线 0.8460、σ=0.0075、peak 0.06、cut 0.8700）
        private static Texture2D BuildFacePlainGlowTexture()
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_glow_plain";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r < FacePlainGlowHardCut)
                    {
                        float af = ComputeGlowIntensity(r, FacePlainGlowRimCenter, FacePlainGlowSigma,
                            FacePlainGlowPeak, FacePlainGlowHardCut);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // 面纹素阵体/glow 贴图取用（与另两族缓存完全独立）
        public static Texture2D GetOrCreateFacePlainBodyTexture()
        {
            if (s_facePlainBodyTex != null) return s_facePlainBodyTex;
            s_facePlainBodyTex = BuildFacePlainBodyTexture();
            return s_facePlainBodyTex;
        }

        public static Texture2D GetOrCreateFacePlainGlowTexture()
        {
            if (s_facePlainGlowTex != null) return s_facePlainGlowTex;
            s_facePlainGlowTex = BuildFacePlainGlowTexture();
            return s_facePlainGlowTex;
        }

        // ---------- 地面常驻态花纹（面纹同构 · 精修 4：日式 AR 魔法阵 —— 尖锐四芒星/鸢尾饰密排） ----------
        //
        // 精修 3（串珠版）被尘判「圆润串珠手链，不像魔法阵」；参考图换成日式 AR 魔法阵后底线翻转：
        //   **尖刺回归、剪影必须锋利**。故精修 4 把圆滑语汇（四次超椭圆 + 软绳带 + 圆瓣花簇 + 三角形软衰减）
        //   整体换回线性/锐角语汇（收窄三角 + |u|+|v| 硬菱形 + 平顶直线），对应工单「本轮 4 项改动」：
        //   ① 节点：24 圆润胶囊 → **32 锐星芒/鸢尾饰**（中央尖瓣 + 两侧外撇短瓣 + 硬菱形核 + 一根贯穿径向长针），
        //      另加 **8 个大锚**（45°，更大更亮）成两档节奏；
        //   ② 主带：单条软绳（−0.08..0.16 的 0.24 nu 平滑带）→ **两条平行 2 texel 锐线**夹住饰件；
        //   ③ 新增常驻 glow 加色层（设计稿 §4 变体二，见 BuildGroundGlowTexture）；
        //   ④ 细针 1→2 texel（远看可见）、外护边保持粗锐；文字弧/伸出带外的长矛**不做**（亚像素噪点 + 外缘预算）。
        //
        // 径向配方（f: 0=带内缘, 1=带外缘；nu = 2f−1；层序见 ComputeGroundBandIntensity）：
        //   f 0.02 内缘护边 2.5tx α1.00 ｜ f 0.12 点列/12° 2×2tx α0.70 ｜ f 0.22 hairline 1tx α0.45
        //   f 0.26–0.38 三角齿 24 枚（齿深 0.24 nu）α0.70 ｜ f 0.42 hairline 1tx α0.50
        //   f 0.46 / f 0.58 **双平行锐线 2tx α1.00**（星芒挤在两条线之间并纵向贯穿它们）
        //   f 0.64 hairline 1tx α0.55 ｜ f 0.88 外缘粗护边 3.5tx α1.00
        //   星芒长针：f 0.15 → f 0.98（贯穿饰件 → 跨过 f=0.88 外护边，是「捅向外护边」的那根针）
        //   另：宽带低 α 雾（峰在带心、到 ±0.90 nu 归零、α0.22）作独立同心环层，替代发光，不做多档 radial 渐变。
        //
        // 【nu 预算（未变）】贴图环带是 |nu|≤1 的硬窗口（GroundSlotCut 在 |nu|>1 分 0.02 内归零），
        //   贴图外缘约束 r = 0.90+nu·w ≤ 0.995。逐桶上限 nu_max = (0.995−0.90)/w = 1.080 / 1.559 / 2.279 / 3.333，
        //   而 GroundSlotCut 卡在 1.00 —— **真正卡住的是收口窗，不是贴图外缘**，故图案常量一律落 ±0.96。
        //   星芒径向跨度 −0.40（针尾）..+0.96（针尖）= 1.36 nu ≈ 带宽的 68%（「尽量用满收口窗」的取值）。
        //   核对：b0 针尖 r = 0.90+0.96×0.088 = 0.9845 < 0.995 ✓；b3 r = 0.9274 < 0.995 ✓；世界外缘不受影响。
        //
        // 3 级 alpha 纪律：1.00 主结构（护边/双锐线/星芒/长针/大锚）｜0.70–0.75 次级（齿/点列/切向横臂）｜0.22 雾。
        //   三条 hairline 保留 0.45/0.50/0.55 —— 它们都是 1 texel 宽的线，面积占比 <3%，视觉权重低于次级档，
        //   不构成第四级（若强行并成一级，三条线会失去「由内到外逐渐变亮」的层次，那是参考图的描边语言）。
        //
        // 硬边纪律（精修 4 新增，取代精修 3 的三角形软衰减）：所有线/边一律「平顶 + 1 texel AA」：
        //   线宽按 texel 定义（Core.TexelThicknessToNu），AA 宽度恒为 GroundSharpAaTexels = 1 texel；
        //   星芒三角的径向 AA 走 Core.BandEdgeSoftnessNormalized(…, 径向半长, bucket)（已除半跨距），
        //   切向 AA 走 Core.AngularTexelWidthToDegrees(1)/(半角) —— 两条轴各按自己的 texel 尺度换算，禁混用（D1 同类台阶）。
        //   禁回退到三角形软衰减（精修 3 的软衰减连线函数已删，源码锁 DoesNotContain 兜住）。
        private const float GroundAlphaMain = 1.00f;          // 主结构档
        private const float GroundAlphaSecondary = 0.70f;      // 次级饰件档（齿/点列）
        private const float GroundAlphaOrnament = 0.75f;       // 次级饰件档（切向横臂/大锚副臂）
        private const float GroundAlphaFog = 0.12f;            // 雾档（精修 4 下调 0.22→0.12：宽雾带是「手链感」的最后来源）
        private const float GroundAlphaHairA = 0.45f;          // hairline 三档（细线专用）
        private const float GroundAlphaHairB = 0.50f;
        private const float GroundAlphaHairC = 0.55f;
        private const float GroundSharpAaTexels = 1.0f;        // 全族硬边 AA 宽度（1 texel；平顶线两侧各压 1 texel）

        private const float GroundInnerGuardNu = -0.96f;       // L1 内缘护边（内移到 0.96 防被收口窗裁一半）
        private const float GroundInnerGuardTexels = 2.5f;
        private const float GroundDotRowNu = -0.76f;           // L2 点列（f=0.12）
        private const float GroundDotTexels = 2.0f;
        private const float GroundHairlineANu = -0.56f;        // L3（f=0.22）
        private const float GroundHairlineBNu = -0.16f;        // L5（f=0.42）
        private const float GroundHairlineCNu = 0.28f;         // L7（f=0.64）
        private const float GroundHairlineTexels = 1.0f;       // 三条 hairline 统一 1 texel（硬 1 texel 脉冲）
        private const float GroundTeethR0 = -0.48f;            // L4 三角齿底边（f=0.26）
        private const float GroundTeethR1 = -0.24f;            // L4 齿尖（f=0.38，齿深 0.24 nu）
        private const float GroundRailInnerNu = -0.08f;        // L6 双平行锐线（内）：正好压在旧软绳的内边界
        private const float GroundRailOuterNu = 0.16f;         // L6 双平行锐线（外）：旧软绳的外边界
        private const float GroundRailTexels = 2.0f;           // 单线 2 texel 平顶（旧 0.24 nu 平滑软绳已退役）
        private const float GroundOuterGuardNu = 0.76f;        // L9 外缘粗护边（f=0.88，收口线，保持粗锐）
        private const float GroundOuterGuardTexels = 3.5f;

        // ---- 锐星芒 / 鸢尾饰（32 颗，11.25° 均布；密度真源在 Core）----
        // 局部坐标：u = (nu − 中心)/径向半长（D1 台阶：texel 边宽已除过这一半长）、v = 角差/切向半角（±1 是饰件标称半宽）
        private const int GroundStarCount = SoulRingGroundBandRules.StarCount;   // 32（11.25° 均布，密度真源在 Core）
        private const float GroundStarCenterNu = 0.04f;        // 两条锐线（−0.08 / 0.16）的中点
        private const float GroundStarRadialHalf = 0.60f;      // u∈[−1,1] ⇒ nu∈[−0.56,0.64]（饰件主体 1.20 nu）
        private const float GroundStarHalfAngleDeg = 2.60f;    // 切向半角（全宽 5.2°，相邻星之间留 6.05° 空当）
        private const float GroundStarReachDeg = 3.70f;        // 角向最远触达（外撇瓣顶 1.35×2.60=3.51 + AA），须 < 半节距 5.625°
        private const float GroundStarPetalBaseU = -0.55f;     // 中央尖瓣底边（径向，f=0.335）
        private const float GroundStarPetalApexU = 0.92f;      // 中央尖瓣尖端（→ nu=0.59，线性收窄到 0 = 锐）
        private const float GroundStarPetalBaseV = 0.55f;      // 尖瓣底半宽（切向，v 单位）
        private const float GroundStarSideBaseU = -0.05f;      // 外撇短瓣底边（径向）
        private const float GroundStarSideApexU = 0.62f;       // 外撇短瓣尖端（径向）
        private const float GroundStarSideBaseV = 0.10f;       // 短瓣轴心底边（切向）
        private const float GroundStarSideApexV = 1.35f;       // 短瓣轴心尖端（切向外撇量 → 3.51°）
        private const float GroundStarSideBaseHalfV = 0.42f;   // 短瓣底半宽
        private const float GroundStarCoreHalfU = 0.35f;       // 硬菱形核（径向半长：|u|/0.35 + |v|/0.75 ≤ 1）
        private const float GroundStarCoreHalfV = 0.75f;       // 硬菱形核（切向半宽）
        private const float GroundStarSpineTexels = 2.0f;      // 贯穿径向长针宽 2 texel（精修 4：1→2，远看可见）
        private const float GroundStarSpineTailNu = -0.70f;    // 针尾（f=0.15；贯通饰件后还向内多探 5 texel → 「贯穿」读得出来）
        private const float GroundStarSpineTipNu = 0.96f;      // 针尖（f=0.98，收口窗内；一路跨过 f=0.88 外护边）
        private const float GroundStarBarNu = 0.13f;           // 切向横臂位置（f=0.565）
        private const float GroundStarBarHalfV = 1.60f;        // 横臂切向半长（×2.60° = 4.16°）
        private const float GroundStarBarTexels = 2.0f;        // 横臂径向厚 2 texel
        private const float GroundStarBarReachDeg = 4.30f;     // 横臂最远触达（4.16 + AA），须 < 半节距 5.625°

        // ---- 8 大锚（45° 均布，更大更亮；45° = 4×11.25° → 正落在每第 4 颗星上，不做半格错位）----
        private const int GroundAnchorCount = SoulRingGroundBandRules.AnchorCount;  // 8（45° 均布，密度真源在 Core）
        private const float GroundAnchorCenterNu = 0.04f;
        private const float GroundAnchorRadialHalf = 0.80f;     // 比星芒大 33%：u∈[−1,1] ⇒ nu∈[−0.76,0.84]
        private const float GroundAnchorHalfAngleDeg = 4.20f;   // 切向半角（全宽 8.4°）
        private const float GroundAnchorReachDeg = 7.00f;       // 外撇瓣顶 1.60×4.20=6.72 + AA（半节距 22.5°，安全）
        private const float GroundAnchorPetalBaseU = -0.65f;
        private const float GroundAnchorPetalApexU = 0.95f;     // → nu=0.80（收口窗前，穿出 f=0.88 外护边内侧）
        private const float GroundAnchorPetalBaseV = 0.60f;
        private const float GroundAnchorSideBaseU = -0.05f;
        private const float GroundAnchorSideApexU = 0.70f;
        private const float GroundAnchorSideBaseV = 0.12f;
        private const float GroundAnchorSideApexV = 1.60f;      // 6.72°
        private const float GroundAnchorSideBaseHalfV = 0.48f;
        private const float GroundAnchorCoreHalfU = 0.45f;
        private const float GroundAnchorCoreHalfV = 0.85f;
        private const float GroundAnchorSpineTexels = 3.0f;     // 3 texel 粗针（大锚「更亮」的一部分）
        private const float GroundAnchorSpineTailNu = -0.76f;   // 针尾（f=0.12，比星芒针尾更长 → 读作更长的矛）
        private const float GroundAnchorSpineTipNu = 0.96f;
        private const float GroundAnchorBarNu = 0.13f;
        private const float GroundAnchorBarHalfV = 2.20f;       // 9.24°
        private const float GroundAnchorBarTexels = 3.0f;

        private const int GroundDotCount = 30;                 // 点列：每 12° 一枚
        private const int GroundTeethCount = 24;               // 三角齿：24 枚（30 也试过，24 的节奏更粗、远看不糊）

        // 星芒/大锚共用一套硬边 SDF 语汇（同语义只写一处）：三个收窄尖瓣 + 一个硬菱形核
        private struct GroundStarSpec
        {
            public float PetalBaseU, PetalApexU, PetalBaseV;
            public float SideBaseU, SideApexU, SideBaseV, SideApexV, SideBaseHalfV;
            public float CoreHalfU, CoreHalfV;
        }

        private static readonly GroundStarSpec s_groundStarSpec = new GroundStarSpec
        {
            PetalBaseU = GroundStarPetalBaseU, PetalApexU = GroundStarPetalApexU, PetalBaseV = GroundStarPetalBaseV,
            SideBaseU = GroundStarSideBaseU, SideApexU = GroundStarSideApexU,
            SideBaseV = GroundStarSideBaseV, SideApexV = GroundStarSideApexV, SideBaseHalfV = GroundStarSideBaseHalfV,
            CoreHalfU = GroundStarCoreHalfU, CoreHalfV = GroundStarCoreHalfV
        };

        private static readonly GroundStarSpec s_groundAnchorSpec = new GroundStarSpec
        {
            PetalBaseU = GroundAnchorPetalBaseU, PetalApexU = GroundAnchorPetalApexU, PetalBaseV = GroundAnchorPetalBaseV,
            SideBaseU = GroundAnchorSideBaseU, SideApexU = GroundAnchorSideApexU,
            SideBaseV = GroundAnchorSideBaseV, SideApexV = GroundAnchorSideApexV, SideBaseHalfV = GroundAnchorSideBaseHalfV,
            CoreHalfU = GroundAnchorCoreHalfU, CoreHalfV = GroundAnchorCoreHalfV
        };

        // 槽边快速收口：|nu|>1 平滑过渡至 0，严格裁在 |nu|<=1.02（过渡宽度 0.02 <= 0.06）
        private static float GroundSlotCut(float nu)
        {
            float a = Mathf.Abs(nu);
            if (a <= 1f) return 1f;
            if (a >= 1.02f) return 0f;
            return 1f - SmoothStep01((a - 1f) / 0.02f);
        }

        // 常驻态（落地）图案 Max 合成：雾 → 内护边 → [点列/三条 hairline/三角齿] → 双平行锐线 + 32 锐星芒
        //   → 外缘粗护边 → [切向横臂：四芒星] → [8 大锚]；方括号层随半径桶递进（桶 0 最简、桶 3 最丰）。
        // 远看可辨的核心是「两条平行锐线 + 一串带长针的锐星芒」；hairline/齿/点列是近看层次，远景交给雾与星芒。
        private static float ComputeGroundBandIntensity(float nu, float theta, int bucket)
        {
            // 雾层：宽带低 α 同心环（所有桶都有，是「霓虹」的底光）
            float a = GroundFog(nu);
            // L1 内缘护边（所有桶）
            a = Mathf.Max(a, HardLineU(nu, GroundInnerGuardNu, GroundInnerGuardTexels, bucket) * GroundAlphaMain);
            // L2/L3/L4/L5：桶 1 起才有（小环看不清，保持干净）
            if (bucket >= 1)
            {
                a = Mathf.Max(a, GroundDotRow(nu, theta, bucket));
                a = Mathf.Max(a, HardLineU(nu, GroundHairlineANu, GroundHairlineTexels, bucket) * GroundAlphaHairA);
                a = Mathf.Max(a, GroundTeeth(nu, theta, bucket));
                a = Mathf.Max(a, HardLineU(nu, GroundHairlineBNu, GroundHairlineTexels, bucket) * GroundAlphaHairB);
                a = Mathf.Max(a, HardLineU(nu, GroundHairlineCNu, GroundHairlineTexels, bucket) * GroundAlphaHairC);
            }
            // L6 双平行锐线（所有桶）：两条 2 texel 平顶锐线夹住饰件，取代精修 3 的单条软绳
            a = Mathf.Max(a, HardLineU(nu, GroundRailInnerNu, GroundRailTexels, bucket) * GroundAlphaMain);
            a = Mathf.Max(a, HardLineU(nu, GroundRailOuterNu, GroundRailTexels, bucket) * GroundAlphaMain);
            // L7 32 锐星芒 / 鸢尾饰（所有桶；自带贯穿径向长针）
            a = Mathf.Max(a, GroundStars(nu, theta, bucket));
            // L9 外缘粗护边（所有桶；收口线，粗且锐）
            a = Mathf.Max(a, HardLineU(nu, GroundOuterGuardNu, GroundOuterGuardTexels, bucket) * GroundAlphaMain);
            // 切向横臂：桶 2 起（星芒补上横向一掌 → 四面开锋的四芒星）
            if (bucket >= 2) a = Mathf.Max(a, GroundStarBars(nu, theta, bucket));
            // L8 8 大锚：仅桶 3（最大的环才放得下；替代精修 3 的三瓣花簇，占同一个 45° 槽位）
            if (bucket >= 3) a = Mathf.Max(a, GroundAnchors(nu, theta, bucket));
            return Mathf.Clamp01(a);
        }

        // 槽内平滑带（nu 坐标版）：r0..r1 平顶、两侧 edge 平滑（雾层专用；线族一律走 HardLineU 的平顶 + 1 texel AA）
        private static float SmoothBandU(float nu, float r0, float r1, float edge)
        {
            float enter = SmoothStep01((nu - (r0 - edge)) / edge);
            float exit = 1f - SmoothStep01((nu - r1) / edge);
            return enter * exit;
        }

        // 硬边平顶细线（精修 4 取代三角形软衰减）：中心 centerNu、总厚 widthTexels（texel 定宽，逐桶换算 nu），
        // 两侧各 GroundSharpAaTexels 的 AA —— 平顶区间就是真·widthTexels 宽，不再是「峰一个像素、两侧斜下去」。
        private static float HardLineU(float nu, float centerNu, float widthTexels, int bucket)
        {
            float halfNu = SoulRingGroundBandRules.TexelThicknessToNu(widthTexels, bucket) * 0.5f;
            if (halfNu <= 0f) return 0f;
            float aaNu = Mathf.Max(1e-5f, SoulRingGroundBandRules.TexelThicknessToNu(GroundSharpAaTexels, bucket));
            return Mathf.Clamp01((halfNu - Mathf.Abs(nu - centerNu)) / aaNu + 0.5f);
        }

        // 雾层：峰在带心、到 ±0.90 nu 归零（峰 f≈0.5、半宽 0.9×半带宽），单档 α，不做多段 radial 渐变。
        // 注意别写成「平顶盖满整条带」——那是填色不是光晕；平顶区间只有 ±0.62，剩下 0.28 nu 是衰减。
        private static float GroundFog(float nu)
        {
            return SmoothBandU(nu, -0.62f, 0.62f, 0.28f) * GroundAlphaFog;
        }

        // 最近节点角向偏移（节点均布）：|dAng| > reach 直接判空（快路径，省 32 次求值）——
        //   前提 reach < 半节距（星芒 3.70° / 横臂 4.30° 均 < 5.625°；大锚 7.00° < 22.5°），超了就会把相邻饰件切掉一角。
        //   该前提由 tests/SoulRingGroundBandRulesTests.cs 用 Core.StarPitchDegrees 反查三个 reach 常量锁住。
        private static bool GroundNearestNode(float theta, int count, float reachDeg, out float dAng)
        {
            float step = Mathf.PI * 2f / count;
            dAng = AngularDiff(theta, Mathf.Round(theta / step) * step);
            return Mathf.Abs(dAng) <= reachDeg * Mathf.Deg2Rad;
        }

        // L2 点列：每 12° 一枚 2×2 texel 小方点（径向/角向都按 texel 定 → 四桶像素尺寸一致；平顶 + 1 texel AA）
        private static float GroundDotRow(float nu, float theta, int bucket)
        {
            float halfNu = SoulRingGroundBandRules.TexelThicknessToNu(GroundDotTexels, bucket) * 0.5f;
            float aaNu = Mathf.Max(1e-5f, SoulRingGroundBandRules.TexelThicknessToNu(GroundSharpAaTexels, bucket));
            float dRad = halfNu - Mathf.Abs(nu - GroundDotRowNu);
            if (dRad <= -aaNu) return 0f;
            float halfAng = SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundDotTexels * 0.5f) * Mathf.Deg2Rad;
            float aaAng = SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) * Mathf.Deg2Rad;
            float step = Mathf.PI * 2f / GroundDotCount;
            float dAng = Mathf.Abs(AngularDiff(theta, Mathf.Round(theta / step) * step));
            float dLat = halfAng - dAng;
            return Mathf.Min(Mathf.Clamp01(dRad / aaNu + 0.5f), Mathf.Clamp01(dLat / Mathf.Max(1e-6f, aaAng) + 0.5f))
                * GroundAlphaSecondary;
        }

        // L4 三角齿：底边 f=0.26、尖端朝外到 f=0.38（齿深 0.24 nu）；24 枚低频，三角硬边（禁精修 3 的 fade 柔化）
        private static float GroundTeeth(float nu, float theta, int bucket)
        {
            float t = (nu - GroundTeethR0) / (GroundTeethR1 - GroundTeethR0);   // 0=底边 1=齿尖
            if (t < 0f || t > 1f) return 0f;
            float aaNu = Mathf.Max(1e-5f, SoulRingGroundBandRules.TexelThicknessToNu(GroundSharpAaTexels, bucket));
            float aaAng = SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) * Mathf.Deg2Rad;
            float step = Mathf.PI * 2f / GroundTeethCount;
            float halfAng = step * 0.5f * (1f - t) * 0.85f;                     // 齿宽向尖端线性收窄 → 锐角
            if (halfAng <= 0f) return 0f;
            float dAng = Mathf.Abs(AngularDiff(theta, Mathf.Round(theta / step) * step));
            float dLat = halfAng - dAng;
            float dAx = Mathf.Min(t, 1f - t) * (GroundTeethR1 - GroundTeethR0);  // 底边/齿尖两端的轴向余量（nu）
            return Mathf.Min(Mathf.Clamp01(dLat / Mathf.Max(1e-6f, aaAng) + 0.5f), Mathf.Clamp01(dAx / aaNu + 0.5f))
                * GroundAlphaSecondary;
        }

        // 硬边收窄尖瓣（归一化空间 u=径向 / v=切向）：底边 u=baseU 处半宽 baseHalfV，沿 +u 线性收窄到 apexU 处为 0（锐角尖端）；
        //   轴心在 v 方向从 baseV 漂到 apexV（外撇）。径向 AA（aaU，已除径向半长）与切向 AA（aaV，已除半角）各用各的，
        //   混用就把 1 texel 边宽打成 1/半跨距 倍（D1 同类台阶：柔边变硬像素锯齿或反过来糊成一片）。
        private static float GroundHardPetal(float u, float v, float baseU, float apexU, float baseV, float apexV,
            float baseHalfV, float aaU, float aaV)
        {
            float span = apexU - baseU;
            if (span <= 0f) return 0f;
            float t = (u - baseU) / span;
            if (t < 0f || t > 1f) return 0f;
            float axisV = baseV + (apexV - baseV) * t;
            float halfV = baseHalfV * (1f - t);                                  // 线性收窄 → 尖端为 0（锐）
            float dLat = halfV - Mathf.Abs(v - axisV);
            float dAx = Mathf.Min(u - baseU, apexU - u);
            float covLat = Mathf.Clamp01(dLat / Mathf.Max(1e-5f, aaV) + 0.5f);
            float covAx = Mathf.Clamp01(dAx / Mathf.Max(1e-5f, aaU) + 0.5f);
            return Mathf.Min(covLat, covAx);
        }

        // 硬菱形核（线性 |u|/halfU + |v|/halfV ≤ 1；禁圆滑超椭圆）：AA 取两轴里更保守（更窄）的一方
        private static float GroundHardDiamond(float u, float v, float halfU, float halfV, float aaU, float aaV)
        {
            float d = Mathf.Abs(u) / Mathf.Max(1e-5f, halfU) + Mathf.Abs(v) / Mathf.Max(1e-5f, halfV);
            float aa = Mathf.Min(aaU / Mathf.Max(1e-5f, halfU), aaV / Mathf.Max(1e-5f, halfV));
            return Mathf.Clamp01((1f - d) / Mathf.Max(1e-5f, aa) + 0.5f);
        }

        // 三个尖瓣 + 硬菱形核的合成（星芒/大锚共用同一套语汇，只有 spec 参数不同）
        private static float GroundStarMotif(float u, float v, GroundStarSpec spec, float aaU, float aaV)
        {
            float cov = GroundHardPetal(u, v, spec.PetalBaseU, spec.PetalApexU, 0f, 0f, spec.PetalBaseV, aaU, aaV);
            cov = Mathf.Max(cov, GroundHardPetal(u, v, spec.SideBaseU, spec.SideApexU,
                spec.SideBaseV, spec.SideApexV, spec.SideBaseHalfV, aaU, aaV));
            cov = Mathf.Max(cov, GroundHardPetal(u, v, spec.SideBaseU, spec.SideApexU,
                -spec.SideBaseV, -spec.SideApexV, spec.SideBaseHalfV, aaU, aaV));
            cov = Mathf.Max(cov, GroundHardDiamond(u, v, spec.CoreHalfU, spec.CoreHalfV, aaU, aaV));
            return cov;
        }

        // 贯穿径向长针（硬边矩形 + 1 texel 侧向 AA）：tailNu..tipNu、宽 widthTexels（角向按 texel 定宽，与桶无关）
        private static float GroundRadialNeedle(float nu, float dAng, float tailNu, float tipNu, float widthTexels)
        {
            if (nu < tailNu || nu > tipNu) return 0f;
            float halfAng = SoulRingGroundBandRules.AngularTexelWidthToDegrees(widthTexels * 0.5f) * Mathf.Deg2Rad;
            float aaAng = Mathf.Max(1e-6f, SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) * Mathf.Deg2Rad);
            return Mathf.Clamp01((halfAng - Mathf.Abs(dAng)) / aaAng + 0.5f);
        }

        // 切向横臂（硬边矩形）：径向厚 barTexels（texel→nu 逐桶换算）、切向半长 halfV×半角
        private static float GroundTangentialBar(float nu, float dAng, float barNu, float halfV,
            float halfAngleDeg, float barTexels, int bucket)
        {
            float halfNu = SoulRingGroundBandRules.TexelThicknessToNu(barTexels, bucket) * 0.5f;
            float aaNu = Mathf.Max(1e-5f, SoulRingGroundBandRules.TexelThicknessToNu(GroundSharpAaTexels, bucket));
            float dRad = halfNu - Mathf.Abs(nu - barNu);
            if (dRad <= -aaNu) return 0f;
            float halfAng = halfV * halfAngleDeg * Mathf.Deg2Rad;
            float aaAng = Mathf.Max(1e-6f, SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) * Mathf.Deg2Rad);
            float dLat = halfAng - Mathf.Abs(dAng);
            return Mathf.Min(Mathf.Clamp01(dRad / aaNu + 0.5f), Mathf.Clamp01(dLat / aaAng + 0.5f));
        }

        // L7 32 颗锐星芒 / 鸢尾饰（11.25° 均布）：中央尖瓣 + 两侧外撇短瓣 + 硬菱形核 + 一根贯穿径向长针。
        //   长针从 f=0.15（针尾 −0.70）一路捅到 f=0.98（+0.96，跨过 f=0.88 外护边）—— 这就是「捅向外护边」的那根针，宽 2 texel。
        private static float GroundStars(float nu, float theta, int bucket)
        {
            float dAng;
            if (!GroundNearestNode(theta, GroundStarCount, GroundStarReachDeg, out dAng)) return 0f;
            float aaU = SoulRingGroundBandRules.BandEdgeSoftnessNormalized(GroundSharpAaTexels, GroundStarRadialHalf, bucket);
            float aaV = SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) / GroundStarHalfAngleDeg;
            float u = (nu - GroundStarCenterNu) / GroundStarRadialHalf;
            float v = dAng * Mathf.Rad2Deg / GroundStarHalfAngleDeg;
            float cov = GroundStarMotif(u, v, s_groundStarSpec, aaU, aaV);
            cov = Mathf.Max(cov, GroundRadialNeedle(nu, dAng, GroundStarSpineTailNu, GroundStarSpineTipNu, GroundStarSpineTexels));
            return cov * GroundAlphaMain;
        }

        // 桶 2 起：每颗星补一掌切向横臂 → 四面开锋的四芒星（径向那两掌由 LongNeedle + 中央尖瓣担任）
        private static float GroundStarBars(float nu, float theta, int bucket)
        {
            float dAng;
            if (!GroundNearestNode(theta, GroundStarCount, GroundStarBarReachDeg, out dAng)) return 0f;
            return GroundTangentialBar(nu, dAng, GroundStarBarNu, GroundStarBarHalfV,
                GroundStarHalfAngleDeg, GroundStarBarTexels, bucket) * GroundAlphaOrnament;
        }

        // L8 8 大锚（45°，更大更亮）：与星芒同一套硬边语汇，但径向半长 +33%、切向半角 +62%、针 3 texel 更粗、
        //   自带一掌横臂（不靠桶 2 的 GroundStarBars）—— 每第 4 颗星上的「重音」。
        private static float GroundAnchors(float nu, float theta, int bucket)
        {
            float dAng;
            if (!GroundNearestNode(theta, GroundAnchorCount, GroundAnchorReachDeg, out dAng)) return 0f;
            float aaU = SoulRingGroundBandRules.BandEdgeSoftnessNormalized(GroundSharpAaTexels, GroundAnchorRadialHalf, bucket);
            float aaV = SoulRingGroundBandRules.AngularTexelWidthToDegrees(GroundSharpAaTexels) / GroundAnchorHalfAngleDeg;
            float u = (nu - GroundAnchorCenterNu) / GroundAnchorRadialHalf;
            float v = dAng * Mathf.Rad2Deg / GroundAnchorHalfAngleDeg;
            float cov = GroundStarMotif(u, v, s_groundAnchorSpec, aaU, aaV);
            cov = Mathf.Max(cov, GroundRadialNeedle(nu, dAng, GroundAnchorSpineTailNu, GroundAnchorSpineTipNu, GroundAnchorSpineTexels));
            cov = Mathf.Max(cov, GroundTangentialBar(nu, dAng, GroundAnchorBarNu, GroundAnchorBarHalfV,
                GroundAnchorHalfAngleDeg, GroundAnchorBarTexels, bucket));
            return cov * GroundAlphaMain;
        }

        // ============================================================================================
        // ---------- 地面常驻态「素阵」族（第 3 轮：与 FacePlain 同气质的素雅落地阵；带宽复用新版 8.8cm 真源）----------
        //
        // 与星芒族的关系（**只增不改**，结构照抄星芒族的缓存/Build/合成三件套范式）：
        //   - 带宽 / 桶宽 / texel 换算全部复用 Core 新规格真源（SoulRingGroundBandRules.HalfWidthOf /
        //     TexelThicknessToNu / AngularTexelWidthToDegrees / BandEdgeSoftnessNormalized，经本文件
        //     GroundHalfWidth 与 HardLineU / GroundStars 等既有函数转发）：素阵与新版同走 8.8cm 宽带预算，
        //     只有图案语汇不同——这与「经典」族（自带 6.8cm 窄槽表，见 SoulRingVisualStyleRules.LegacyHalfWidthOf）相反。
        //   - 图案层 = 星芒族减去「雾 / 三角齿 / 三条 hairline / 点列 / 8 大锚 / 内外护边」，只留：
        //       ① 双平行 2 texel 锐线（复用同一条层位真源 GroundRailInnerNu/GroundRailOuterNu/GroundRailTexels）；
        //       ② 32 四芒星（复用同一条密度真源 StarCount=32 与 s_groundStarSpec + 贯穿径向长针），
        //          并且**把横臂从「桶 2 起」放宽到四桶都给**——星芒补上横向一掌才四面开锋，
        //          素阵没有其它装饰层兜可读性，不能让最外两桶退化成三瓣；
        //       ③ 四正位小叶刃（0/90/180/270°，复用 FaceFull 叶刃 SDF 的**缩放版**：只把全长/半宽按带宽同比缩小，
        //          叶形剖面函数 FaceFullLeafOutline / FaceFullLeafHalfWidth 一行不重写）。
        //   - 「无雾/无齿/无 hairline/无点列/无大锚」= 素阵的「素」；线仍然按 texel 定宽、
        //     形状仍按 nu 定义 = 「阵」仍是同一套锐角语汇（不是旧雕花的实底镂空）。
        //   - 星芒/横臂在原族里按半径桶递进（桶 0 最简、桶 3 最丰），本族刻意**不做逐桶递进**：
        //     被取消的恰好全是「按桶加层」的装饰层，剩下的两层在原族里本就是所有桶都有；
        //     于是四桶同图，玩家在任何环序上看到的都是同一张素阵。
        //   - 缓存独立（s_groundPlainBodyTexByBucket / s_groundPlainGlowTexByBucket），与星芒族、经典族零交集。
        //
        //   叶刃层位对账（nu 定形、texel 定线宽；1 nu = Core.TexelsPerNu(bucket) texel）】
        //   叶基 nu=+0.20（外锐线 0.16 之外 0.04 nu，由锐线充当叶根的「插座」）→ 叶尖 nu=+0.92（< 0.96 收口上限）；
        //   全长 0.72 nu = 桶0 32.4 tx / 桶1 22.4 tx / 桶2 15.3 tx / 桶3 10.5 tx；
        //   半宽 = 全长 × FaceFull 同比例 0.2053 → 桶0 6.7 tx / 桶3 2.2 tx；描边厚恒 2 texel（线宽按 texel 定，逐桶不换）；
        //   角向最远触达 = （半宽 + 1 texel AA）/（0.90×512）→ 桶0 0.95° / 桶1 0.70° / 桶2 0.52° / 桶3 0.39°，
        //   远小于叶刃 90° 节距的半格 45°，四片互不相切（叶刃节距弧长在 r=0.90 处有 723.8 texel，容得下）。
        //   四正位与星芒的 0°/90°/180°/270° 槽位重合（11.25°×4 的整数倍）：Max 合成下读作「星坐在叶根上」，
        //   与新版「大锚落在每第 4 颗星上」同一手法（饰件叠在节点重音位，不是彼此避让）。
        //
        // 【层序（由内到外，全部落在收口窗 |nu|≤1 内）】
        //   −0.96 …… 收口窗内缘（本族不铺内护边，留白）
        //   −0.08 ① 内锐线 2tx α1.00   ｜ 0.04 ② 星芒中心（长针 −0.70..0.96 贯穿） ｜ +0.13 ③ 切向横臂 2tx α0.75
        //   +0.16 ① 外锐线 2tx α1.00   ｜ +0.20→+0.92 ④ 四正位小叶刃（描边中空）
        private const float GroundPlainLeafBaseNu = 0.20f;        // 叶基（外锐线之外 0.04 nu）
        private const float GroundPlainLeafTipNu = 0.92f;         // 叶尖（≤0.96 收口预算，与星芒针尖同档）
        // 半宽 / 全长：**派生自 FaceFull 叶刃真源**（不是手算 0.2053 副本——副本会在叶刃调形后静默漂移）：
        //   FaceFullLeafHalfWidthMax 0.0156 ÷ 全长 (FaceFullLeafTipR 0.9940 − FaceFullLeafBaseR 0.9180 = 0.0760) ≈ 0.2053
        private const float GroundPlainLeafAspect = FaceFullLeafHalfWidthMax / (FaceFullLeafTipR - FaceFullLeafBaseR);
        private const float GroundPlainLeafStrokeTexels = 2.0f;   // 叶刃描边 2 texel（与 FaceFull 同档；中空不填实）
        // 落地素阵淡核心光：几何（rim=带心 0.90、σ_b=max(0.25·w_b,0.0078)、hardCut=0.90+w_b）全量复用 Core 真源，
        //   只把峰值从新版 0.12 降到 0.08——素阵靠锐线自己立住，核心光只负责「落地仍看得见」，不得读成霓虹。
        private const float GroundPlainGlowPeak = 0.08f;

        // 素阵落地体纹理 4 桶取用（结构照抄 GetOrCreateGroundBodyTexture；越界索引经 GroundRingBucketOf 钳回合法桶）
        public static Texture2D GetOrCreateGroundPlainBodyTexture(int ringIndex)
        {
            int bucket = GroundRingBucketOf(ringIndex);
            if (s_groundPlainBodyTexByBucket[bucket] != null) return s_groundPlainBodyTexByBucket[bucket];
            s_groundPlainBodyTexByBucket[bucket] = BuildGroundPlainBodyTexture(bucket);
            return s_groundPlainBodyTexByBucket[bucket];
        }

        // 素阵落地 glow 4 桶取用（惰性理由同体纹理：只在首次真正落到地面态时才生成 512² 贴图）
        public static Texture2D GetOrCreateGroundPlainGlowTexture(int ringIndex)
        {
            int bucket = GroundRingBucketOf(ringIndex);
            if (s_groundPlainGlowTexByBucket[bucket] != null) return s_groundPlainGlowTexByBucket[bucket];
            s_groundPlainGlowTexByBucket[bucket] = BuildGroundPlainGlowTexture(bucket);
            return s_groundPlainGlowTexByBucket[bucket];
        }

        // 素阵落地花纹 1024×1024：带外快速跳过窗按 w 参数化（与星芒族/经典族同一套，无需新值）；
        // mipmap + 三线性 + aniso 8（贴地斜视远景，与星芒族同采样参数）
        private static Texture2D BuildGroundPlainBodyTexture(int bucket)
        {
            const int size = 1024;
            float w = GroundHalfWidth(bucket);   // 带宽真源 = Core 新规格（8.8cm），本族不另写一份桶宽表
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_ground_plain_b" + bucket;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            float skipLow = GroundBandCenterNorm - w - 0.006f;
            float skipHigh = GroundBandCenterNorm + w + 0.006f;
            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r <= skipHigh)
                    {
                        float theta = Mathf.Atan2(v, u);
                        float nu = (r - GroundBandCenterNorm) / w; // 槽内归一化坐标（|nu|<=1 为槽内）
                        float af = ComputeGroundPlainIntensity(nu, theta, bucket) * GroundSlotCut(nu);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true); // 只读省内存：上传 GPU 后释放 CPU 副本
            return tex;
        }

        // 素阵落地 glow 512×512（4 桶各一张）：与新版同一参数化高斯（ComputeGlowIntensity）与同一 Core 几何真源
        //   （rim=BandCenterNorm=0.90 / σ=GroundGlowSigma(bucket) / hardCut=GroundGlowHardCut(bucket)），只差峰值 0.08。
        //   rim 必须与带宽心同值（错用面纹 0.778 会落在 0.864R，读成「锐线里侧多出一条亮线」）。
        private static Texture2D BuildGroundPlainGlowTexture(int bucket)
        {
            const int size = 512;
            float rim = SoulRingGroundBandRules.BandCenterNorm;
            float sigma = SoulRingGroundBandRules.GroundGlowSigma(bucket);
            float hardCut = SoulRingGroundBandRules.GroundGlowHardCut(bucket);
            float skipLow = rim - sigma * 4f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            tex.name = "dd_soul_ring_ground_plain_glow_b" + bucket;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;

            var pixels = new Color32[size * size];
            float inv = 1f / (size - 1);
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float u = px * inv * 2f - 1f;
                    float v = py * inv * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    byte a = 0;
                    if (r >= skipLow && r < hardCut)
                    {
                        float af = ComputeGlowIntensity(r, rim, sigma, GroundPlainGlowPeak, hardCut);
                        a = (byte)(Mathf.Clamp01(af) * 255f + 0.5f);
                    }
                    pixels[py * size + px] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        // 素阵窄带内 Max 合成：双平行锐线 → 32 四芒星（含贯穿径向长针）→ 切向横臂 → 四正位小叶刃。
        // 全部层所有桶都给（不做逐桶递进），且不含雾/齿/hairline/点列/大锚/护边（由源码锁 DoesNotContain 钉住）。
        private static float ComputeGroundPlainIntensity(float nu, float theta, int bucket)
        {
            float a = 0f;
            // ① 双平行锐线（2 texel 平顶，线宽走 Core texel→nu 逐桶换算）
            a = Mathf.Max(a, HardLineU(nu, GroundRailInnerNu, GroundRailTexels, bucket) * GroundAlphaMain);
            a = Mathf.Max(a, HardLineU(nu, GroundRailOuterNu, GroundRailTexels, bucket) * GroundAlphaMain);
            // ② 32 四芒星（含硬菱形核与贯穿径向长针；语汇与星芒族共用一份实现）
            a = Mathf.Max(a, GroundStars(nu, theta, bucket));
            // ③ 切向横臂（原族桶 2 起才有，本族四桶都给 → 任何桶都是四面开锋）
            a = Mathf.Max(a, GroundStarBars(nu, theta, bucket));
            // ④ 四正位小叶刃（FaceFull 叶刃 SDF 的缩放版）
            a = Mathf.Max(a, GroundPlainLeafBlades(nu, theta, bucket));
            return Mathf.Clamp01(a);
        }

        // ④ 四正位小叶刃：把 FaceFull 叶形**同比缩小**塞进窄带（全长/半宽按本桶带宽缩放，
        //   叶形剖面与 AA 仍由 FaceFullLeafOutline / FaceFullLeafHalfWidth 给，本函数不重写任何叶形数学）。
        //   与 FacePlain 的「原地复用 FaceFullLeafBlades」不同：悬浮盘面有 151 texel 径向预算，落地窄带只有 29–90 texel，
        //   所以这里必须缩放，而缩放只发生在传给 SDF 的 len / wMax 两个实参上。
        private static float GroundPlainLeafBlades(float nu, float theta, int bucket)
        {
            float w = GroundHalfWidth(bucket);
            float len = (GroundPlainLeafTipNu - GroundPlainLeafBaseNu) * w;   // 全长（半径单位）
            float u = (nu - GroundPlainLeafBaseNu) * w;                       // 距叶基的径向偏移（半径单位）
            if (u < -FaceFullAa || u > len + FaceFullAa) return 0f;
            float wMax = len * GroundPlainLeafAspect;                          // 最宽处半宽（与全长同比）
            float strokeHalf = GroundPlainLeafStrokeTexels * FaceFullTexel * 0.5f;
            float total = 0f;
            for (int k = 0; k < 4; k++)
            {
                float dAng = AngularDiff(theta, k * Mathf.PI * 0.5f);
                float v = GroundBandCenterNorm * dAng;                        // 弧长偏移（与 FaceFull 同量纲约定）
                // 快跳过上限必须覆盖「叶边 + 描边半厚 + 1 texel AA」（描边是压在叶边上的，外侧还会外探 strokeHalf+AA）；
                // 只留 wMax+AA 会把最宽处的外描边 AA 裁掉半格（实测影响 <1 texel，但是真量纲错位）
                if (Mathf.Abs(v) > wMax + strokeHalf + FaceFullAa) continue;
                total = Mathf.Max(total, FaceFullLeafOutline(u, Mathf.Abs(v), len, wMax, 0f, 1f, strokeHalf));
            }
            return total * GroundAlphaMain;
        }

        // glow 层：贴面纹主环中心（归一化 0.778）一圈极窄锐利加色核心光（σ=0.008、纹理峰值 0.12，
        // 加色模板无 legacy 2× 倍增故峰值高于旧 rim），r>=0.820（外框之外）硬切归零——
        // 物理上绝无外光晕裙（工单 10 终版 §A.1/§B.1）
        private const float GlowRimCenter = 0.778f;
        private const float GlowRimSigma = 0.008f;
        private const float GlowRimPeak = 0.12f;
        private const float GlowHardCutR = 0.820f;

        // glow 层径向强度（参数化后：面纹与地面共用一套高斯 + 硬切）：
        //   面纹路径传 (GlowRimCenter, GlowRimSigma, GlowRimPeak, GlowHardCutR) = (0.778, 0.008, 0.12, 0.820) **原值**
        //   → 逐像素与参数化前的写死版本完全一致（同一表达式同一求值顺序）；
        //   地面路径传 (0.90, max(0.25·w_b, 0.0078), 0.12, 0.90+w_b)（参数真源在 Core.GroundGlowSigma/HardCut）。
        // hardCut 之外直接归零（面纹 0.820 / 地面 带外沿）—— 物理上绝无外光晕裙。
        private static float ComputeGlowIntensity(float r, float rimCenter, float sigma, float peak, float hardCut)
        {
            if (r >= hardCut) return 0f;
            float d = r - rimCenter;
            return peak * Mathf.Exp(-(d * d) / (2f * sigma * sigma));
        }

        private static float AngularDiff(float a, float b)
        {
            float d = a - b;
            while (d > Mathf.PI) d -= Mathf.PI * 2f;
            while (d < -Mathf.PI) d += Mathf.PI * 2f;
            return d;
        }

        // 确定性伪随机（同种子跨机器稳定，用于符文/光束图案）
        private static float Hash01(int seed)
        {
            float f = Mathf.Sin(seed * 12.9898f + 78.233f) * 43758.5453f;
            return f - Mathf.Floor(f);
        }

        // ---------- 双层材质模板与实例 ----------

        private static Material s_additiveTemplate;   // 探针命中的模板克隆（仅作克隆母版，随会话存活不销毁）
        private static bool s_additiveTemplateProbed; // 一次性探针已执行标记（未命中也缓存 null 结果，避免每环重扫）
        private static Material s_alphaBlendedTemplate;
        private static bool s_alphaBlendedTemplateProbed;

        // 一次性只读遍历 ZNetScene.m_prefabs 与 ObjectDB.m_items 的 Renderer.sharedMaterials（要求有 _MainTex），
        // 按优先级找真加色模板：①_SrcBlend==SrcAlpha 且 _DstBlend==One ②shader 名含 Additive（不区分大小写，
        // 可命中无 _DstBlend 属性的内置 Legacy Shaders/Particles/Additive 预制体）③_DstBlend==One。
        // 命中后仅以 new Material(template) 克隆并只改 tint，绝不写入 _SrcBlend/_DstBlend/_ALPHABLEND_ON。
        private static Material GetAdditiveTemplate()
        {
            if (s_additiveTemplateProbed) return s_additiveTemplate;
            s_additiveTemplateProbed = true;
            try
            {
                Material pass1 = null, pass2 = null, pass3 = null;
                var roots = new List<GameObject>();
                if (ZNetScene.instance != null && ZNetScene.instance.m_prefabs != null) roots.AddRange(ZNetScene.instance.m_prefabs);
                if (ObjectDB.instance != null && ObjectDB.instance.m_items != null) roots.AddRange(ObjectDB.instance.m_items);
                bool allFound = false;
                for (int ri = 0; ri < roots.Count && !allFound; ri++)
                {
                    var root = roots[ri];
                    if (root == null) continue;
                    var renderers = root.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < renderers.Length && !allFound; i++)
                    {
                        var r = renderers[i];
                        if (r == null) continue;
                        var mats = r.sharedMaterials;
                        if (mats == null) continue;
                        for (int m = 0; m < mats.Length && !allFound; m++)
                        {
                            var mat = mats[m];
                            if (mat == null || !mat.HasProperty("_MainTex")) continue;
                            if (pass1 == null && mat.HasProperty("_SrcBlend")
                                && mat.GetInt("_SrcBlend") == (int)UnityEngine.Rendering.BlendMode.SrcAlpha
                                && mat.HasProperty("_DstBlend")
                                && mat.GetInt("_DstBlend") == (int)UnityEngine.Rendering.BlendMode.One) pass1 = mat;
                            if (pass2 == null && mat.shader != null
                                && mat.shader.name.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0) pass2 = mat;
                            if (pass3 == null && mat.HasProperty("_DstBlend")
                                && mat.GetInt("_DstBlend") == (int)UnityEngine.Rendering.BlendMode.One) pass3 = mat;
                            if (pass1 != null && pass2 != null && pass3 != null) allFound = true;
                        }
                    }
                }
                var hit = pass1 ?? pass2 ?? pass3;
                if (hit != null)
                {
                    s_additiveTemplate = new Material(hit);
                    string which = hit == pass1 ? "pass1(SrcAlpha/One)" : (hit == pass2 ? "pass2(shader-name)" : "pass3(DstBlend=One)");
                    DouluoPlugin.Log.LogInfo("[SoulRingVisual] additive template found via " + which + ": shader=" + (hit.shader != null ? hit.shader.name : "null"));
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[SoulRingVisual] additive template probe miss: no additive material in ZNetScene/ObjectDB");
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] additive template probe failed: " + e.Message); }
            return s_additiveTemplate;
        }

        // 一次性探针找 alpha 混合模板（body 层）：首选原版 fx_Adrenaline1 粒子材质（Legacy Shaders/Particles/Alpha Blended），
        // 兜底扫 ZNetScene.m_prefabs 中 shader 名含 "Alpha Blended" 且有 _TintColor 且无 _DstBlend 的材质；
        // 命中后仅以 new Material(template) 克隆，绝不写 _SrcBlend/_DstBlend/_ALPHABLEND_ON。
        private static Material GetAlphaBlendedTemplate()
        {
            if (s_alphaBlendedTemplateProbed) return s_alphaBlendedTemplate;
            s_alphaBlendedTemplateProbed = true;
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
                if (hit == null && ZNetScene.instance != null && ZNetScene.instance.m_prefabs != null)
                {
                    foreach (var root in ZNetScene.instance.m_prefabs)
                    {
                        if (root == null) continue;
                        var renderers = root.GetComponentsInChildren<Renderer>(true);
                        for (int i = 0; i < renderers.Length; i++)
                        {
                            var r = renderers[i];
                            if (r == null) continue;
                            var mats = r.sharedMaterials;
                            if (mats == null) continue;
                            for (int m = 0; m < mats.Length; m++)
                            {
                                var mat = mats[m];
                                if (mat == null || mat.shader == null) continue;
                                if (mat.shader.name.IndexOf("Alpha Blended", StringComparison.OrdinalIgnoreCase) >= 0
                                    && mat.HasProperty("_TintColor")
                                    && !mat.HasProperty("_DstBlend"))
                                {
                                    hit = mat;
                                    break;
                                }
                            }
                            if (hit != null) break;
                        }
                        if (hit != null) break;
                    }
                }
                if (hit != null)
                {
                    s_alphaBlendedTemplate = new Material(hit);
                    DouluoPlugin.Log.LogInfo("[SoulRingVisual] alpha-blended template found: shader=" + (hit.shader != null ? hit.shader.name : "null"));
                }
                else
                {
                    DouluoPlugin.Log.LogWarning("[SoulRingVisual] alpha-blended template probe miss: no _TintColor alpha-blended material in ZNetScene");
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] alpha-blended template probe failed: " + e.Message); }
            return s_alphaBlendedTemplate;
        }

        // body 层材质：alpha 混合模板克隆，只写 _TintColor（内置 LegacyParticleDouble 抵消 legacy 粒子片元 2×，
        // 绝不写 _Color 防双乘），_ZWrite=0、关软粒子、renderQueue 3010
        private static Material CreateBodyMaterial(Color body, Texture2D tex)
        {
            Material mat = null;
            var template = GetAlphaBlendedTemplate();
            if (template != null)
            {
                try { mat = new Material(template); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] clone alpha-blended template failed: " + e.Message); }
            }
            if (mat == null)
            {
                DouluoPlugin.Log.LogWarning("[SoulRingVisual] no alpha-blended material template found (ZNetScene empty?)");
                return null;
            }
            try
            {
                mat.mainTexture = tex;
                if (mat.HasProperty("_MainTex"))
                {
                    mat.SetTextureScale("_MainTex", Vector2.one);
                    mat.SetTextureOffset("_MainTex", Vector2.zero);
                }
                // 全通道乘 LegacyParticleDouble 抵消 legacy 粒子片元 2× 倍增；绝不写入 _SrcBlend/_DstBlend/_ALPHABLEND_ON
                Color t = new Color(body.r * LegacyParticleDouble, body.g * LegacyParticleDouble,
                    body.b * LegacyParticleDouble, body.a * LegacyParticleDouble);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", t);
                else DouluoPlugin.Log.LogWarning("[SoulRingVisual] body template lacks _TintColor: shader=" + ShaderNameOf(mat));
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("SOFTPARTICLES_ON");
                mat.renderQueue = 3010;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] body material setup failed: " + e.Message); }
            // 复检守卫：body 层出现加色混合状态显式打点，绝不静默失效
            try
            {
                if ((mat.HasProperty("_DstBlend") && mat.GetInt("_DstBlend") == (int)UnityEngine.Rendering.BlendMode.One)
                    || (mat.shader != null && mat.shader.name.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    DouluoPlugin.Log.LogWarning("[SoulRingVisual] body material unexpectedly additive: shader=" + ShaderNameOf(mat)
                        + " dstBlend=" + (mat.HasProperty("_DstBlend") ? mat.GetInt("_DstBlend").ToString() : "n/a"));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] body material guard failed: " + e.Message); }
            return mat;
        }

        // glow 层材质：真加色模板克隆，_Color 原值直写（不得乘 LegacyParticleDouble），
        // 关软粒子与自发光，_ZWrite=0，renderQueue 3000
        private static Material CreateGlowMaterial(Color glow, Texture2D tex)
        {
            Material mat = null;
            var template = GetAdditiveTemplate();
            if (template != null)
            {
                try { mat = new Material(template); }
                catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] clone additive template failed: " + e.Message); }
            }
            if (mat == null)
            {
                DouluoPlugin.Log.LogWarning("[SoulRingVisual] no additive material template found (ZNetScene/ObjectDB empty?)");
                return null;
            }
            try
            {
                mat.mainTexture = tex;
                if (mat.HasProperty("_MainTex"))
                {
                    mat.SetTextureScale("_MainTex", Vector2.one);
                    mat.SetTextureOffset("_MainTex", Vector2.zero);
                }
                // 原值直写：加色外光晕需要充分亮度（绝不乘 LegacyParticleDouble）
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", glow);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", glow);
                if (mat.HasProperty("_SoftParticlesEnabled")) mat.SetFloat("_SoftParticlesEnabled", 0f);
                mat.DisableKeyword("SOFTPARTICLES_ON");
                if (mat.HasProperty("_EmissionEnabled")) mat.SetFloat("_EmissionEnabled", 0f);
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.clear);
                if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 3000;
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] glow material setup failed: " + e.Message); }
            // 复检守卫：混合状态异常显式打点，绝不静默失效
            try
            {
                bool additive = (mat.shader != null && mat.shader.name.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0)
                    || (mat.HasProperty("_DstBlend") && mat.GetInt("_DstBlend") == (int)UnityEngine.Rendering.BlendMode.One);
                if (!additive)
                {
                    DouluoPlugin.Log.LogWarning("[SoulRingVisual] glow material NOT additive: shader=" + ShaderNameOf(mat)
                        + " dstBlend=" + (mat.HasProperty("_DstBlend") ? mat.GetInt("_DstBlend").ToString() : "n/a"));
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SoulRingVisual] glow material guard failed: " + e.Message); }
            return mat;
        }

        private static string ShaderNameOf(Material m)
        {
            return m != null && m.shader != null ? m.shader.name : "null";
        }

        private static string DescribeMaterial(Material m)
        {
            if (m == null) return "null";
            return ShaderNameOf(m) + "(dst=" + (m.HasProperty("_DstBlend") ? m.GetInt("_DstBlend").ToString() : "n/a") + ")";
        }

        // 单位半径水平盘网格（XZ 平面、朝上、UV 铺满整张贴图），共享只读
        private static Mesh GetOrCreateUnitDiscMesh()
        {
            if (s_sharedUnitDisc != null) return s_sharedUnitDisc;
            var mesh = new Mesh();
            mesh.name = "dd_soul_ring_starburst_disc";
            mesh.vertices = new Vector3[]
            {
                new Vector3(-UnitMeshRadius, 0f, -UnitMeshRadius),
                new Vector3( UnitMeshRadius, 0f, -UnitMeshRadius),
                new Vector3(-UnitMeshRadius, 0f,  UnitMeshRadius),
                new Vector3( UnitMeshRadius, 0f,  UnitMeshRadius),
            };
            mesh.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            mesh.triangles = new int[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_sharedUnitDisc = mesh;
            return mesh;
        }

        // ================= 公共通用入口（常驻领域/陷阱/引导 · 旋转法阵特效 Slice 2） =================
        // 法阵层需要「带贴图圆盘」：网格仅复用同一张单位圆盘（±1.0 方形平面，localScale=radius ⇒ 直径 2r），
        // 材质复用既有 body（alpha 混合 + LegacyParticleDouble 0.5 补偿，图案锐利）或 glow（加色）工厂——
        // 新文件禁止复制探针/工厂（Gate b catch 双棘轮），故只在此处做最小公共转发。
        // 本段不改 Create 方法体、不改风格选择器、不动 cfg 读取链。
        public static Mesh GetUnitDiscMesh()
        {
            return GetOrCreateUnitDiscMesh();
        }

        public static Material CreateTintedDiscMaterial(Color tint, Texture2D tex, bool additive = false)
        {
            return additive ? CreateGlowMaterial(tint, tex) : CreateBodyMaterial(tint, tex);
        }
    }

    // 销毁追踪：显式释放实例 Material；共享只读贴图/网格不在此销毁，杜绝重复开武魂的资源泄漏
    public class DdSoulRingCleanup : MonoBehaviour
    {
        private readonly List<Material> _instanceMaterials = new List<Material>();

        public void Track(Material instanceMaterial)
        {
            if (instanceMaterial != null) _instanceMaterials.Add(instanceMaterial);
        }

        void OnDestroy()
        {
            for (int i = 0; i < _instanceMaterials.Count; i++)
            {
                if (_instanceMaterials[i] != null) UnityEngine.Object.Destroy(_instanceMaterials[i]);
            }
            _instanceMaterials.Clear();
        }
    }

    // 演出驱动：按 SoulRingOrbitTimeline.Evaluate 驱动环的局部高度、半径缩放、透明度与正负交替自转，
    // 并按 CollapseWeight >= GroundSwitchCollapseThreshold 在「面纹魔法阵（悬浮态）/地面窄槽花纹（常驻态）」间切换贴图与带心。
    // （默认关闭：地面掉落物模型只走 DdSoulRingSpin 的自转+微浮，保持面纹贴图 + 极窄贴身 glow 不受双态切换影响；身周魂环由 CoopSyncManager 开启）
    public class DdSoulRingOrbitController : MonoBehaviour
    {
        // 收拢权重双态切换阈值：pose.CollapseWeight >= 0.92（t≈4.5s，环接近落位）即从面纹魔法阵切到地面窄槽花纹，
        // 避免半空 ~0.38m 处大跨度跳变（旧 0.65 于 t≈4.38s 切换时外环仍在 ~0.84m 半空）
        public const float GroundSwitchCollapseThreshold = 0.92f;

        public int RingIndex;
        public int RingCount = 1;
        public float StartTime = -1f;
        // 顶点最佳位置 HOLD 悬浮秒数（CoopSyncManager 按 [魂环] 悬浮秒数 钳制 [0,10] 透传；负值由时间轴钳 0）
        public float HoldDuration = SoulRingOrbitTimeline.DefaultHoldDuration;
        public bool DriveTimeline = true;

        private DdSoulRingSpin _spin;
        private Transform _bodyT;
        private Transform _glowT;
        private MeshRenderer _bodyRenderer;
        private Material _bodyMaterial;
        private Color _bodyBaseTint = Color.white;
        private string _bodyColorProp = "_Color";
        private MeshRenderer _glowRenderer;
        private Material _glowMaterial;
        private Color _glowBaseTint = Color.white;
        private string _glowColorProp = "_Color";
        private float _yaw; // 自转累积角（每帧累加后 Mathf.Repeat 回绕到 [0,360)，正负转速均安全）

        // 工单 09 黑盒探针只读快照：最近一帧时间轴姿态（首帧 Update 前为默认零值）
        private float _lastElapsed;
        private float _lastWorldHeight;
        private float _lastWorldRadius;
        private bool _lastLit;

        // 低环数腰位波：锥顶目标突变的平滑过渡（纯数学在 SoulRingOrbitTimeline.ConeRetargetWeight / BlendConeRetargetPose，
        // 控制器只持状态：起点＋起点当时的时轴位＋起始时刻；每帧把差值按权重衰减叠加到实时时轴位上）。
        // 两个触发源：
        //   ① 注入式（环数变更 3→4：CoopSyncManager 重建环集，先抓旧环集最后一帧应用世界位再 SeedConeRetarget）；
        //   ② 自检式（同一控制器内锥顶目标突变，如 F1 改 [魂环] 开魂悬浮中心高度）——从当前应用位起过渡。
        private bool _retargetPending;
        private float _retargetFromAppliedHeight;
        private float _retargetFromAppliedRadius;
        private bool _retargetActive;
        private float _retargetStartTime;
        private float _retargetBaseHeight;
        private float _retargetBaseRadius;
        // 最近一帧**实际应用**的世界位（含过渡偏移）：重建环集时由 CoopSyncManager 取作接力起点（探针字段仍为纯时轴值）
        private float _appliedWorldHeight;
        private float _appliedWorldRadius;
        private bool _hasAppliedPose;
        // 上次 Evaluate 用的锥顶目标高度（检测突变：>1cm 且未进入收拢段才起过渡，避免常驻微差反复触发）
        private float _lastConeTarget;
        private bool _hasConeTarget;
        // 锥顶目标突变阈值（米）：低于 1cm 的差异肉眼看不出，不值得起一次过渡
        public const float ConeRetargetEpsilonMeters = 0.01f;

        // 双态贴图不再逐实例缓存：三族贴图都由静态桶缓存惰性持有，实例每次同步只经选择器取「当前风格」的贴图
        //（风格可在 F1 里随时改，实例侧若留一份「上次的贴图」副本，切风格后就会拿到过期引用）。
        // _syncedStyle 记录上次同步用的**三态**风格（int = SoulRingVisualStyleRules.Style 数值）：cfg 一改就与本帧读到的风格不等
        // → 同步块重跑（换贴图 + 换带心），下一帧生效。
        //   ★ 第 3 轮由 bool 升为 int：布尔只能区分「经典 / 非经典」，新版 ↔ 素阵两档在 bool 上同为 false
        //     → 切风格时双态门不会重跑，玩家会拿着上一档的贴图族（本仓「写了没人调 / 解析≠消费」同类缺口）。
        //   初值 0 = Style.Modern（与字段默认值一致，且缺省就是新版：首轮不会多跑一次同步块）。
        private int _syncedStyle;
        private float _activeBandCenterNorm = SoulRingVisual.BandCenterNorm;
        private bool _textureSynced;
        private int _lastSyncFrame = -1; // 同帧守卫：OnEnable 初始化位姿与 Update 同一帧时只推进一次

        // 切片三：魂技魂环浮起状态（-1=未浮起）；优先于身周时间轴驱动，演出毕交还/自毁
        private float _floatStartTime = -1f;
        private float _floatHeight;
        private float _floatRadius;
        private float _floatRestHeight;
        private float _floatRestRadius;
        private float _floatHoldSeconds;
        private bool _floatTransient;
        private bool _floatDestroyOnDone;
        // 切片六（C8）：脚底常驻环压暗因子（1=正常；浮起期间由 SpiritRingFloat 压到 GroundDimAlpha）
        private float _groundDimFactor = 1f;
        // 工单 09：浮起模式（None=未浮起；RiseHoldReturn=C 升-驻-回；RiseHoldRetarget=C 重排升-驻-回（升空起点=当前位）；Settle=B/F5 滞留回升）
        private enum FloatMode { None = 0, RiseHoldReturn = 1, RiseHoldRetarget = 2, Settle = 3 }
        private FloatMode _floatMode;
        // 工单 09（B/F5 滞留回升）：起始（当前世界位）与目标（槽位/滞留目标）高度/半径（世界米）
        private float _floatStartHeight;
        private float _floatStartRadius;
        private float _floatTargetHeight;
        private float _floatTargetRadius;
        // 工单 09（G2）：C 环重排升空起点（当前世界位）
        private float _retargetStartHeight;
        private float _retargetStartRadius;
        // 工单 09（F5）：最近一帧浮起世界位（供 RefreshFloatHold 有过渡回升，不从回落中途瞬跳）
        private float _lastFloatWorldHeight;
        private float _lastFloatWorldRadius;
        // 工单 09：原地闪烁开始（Time.time；-1=未闪烁）
        private float _blinkStartTime = -1f;
        // 波 truebody-halo：第 7 环真身贴背光环状态（-1=未参与，否则=真身截止时刻，Time.time 域）。
        // 由 CoopSyncManager 每 0.25s 拍子经 SetTrueBodyHalo 喂入；环 transform 的写入权仍唯一属于本类
        // （SyncOrbitState / SyncFloatUpState），禁为本功能另起 MonoBehaviour 写同一 transform。
        private float _tbEndTime = -1f;
        // 真身总时长（RemainingFrac 的分母）：本地玩家=cfg 真身持续秒数实值，远端=按房主锁 cfg 估算的同一时长
        private float _tbDuration;
        // 最近一次进场/回落过渡起点（Time.time）：只在边沿上重置，每拍重复喂入不会把过渡顶回起点
        private float _tbTransitionStart;
        // 目标态：true=应竖立贴背，false=正在回落（实际权重由过渡时间独立推导）
        private bool _tbActive;
        // 最近一帧实际应用的权重：回落要「从当前权重起算」（浮起期间根本没显示过 ⇒ 0，绝不在浮起落幕时弹跳）
        private float _tbWeight;
        // 回落起始权重（进场打断/到期时快照 _tbWeight）
        private float _tbOutFrom;
        // 盘面法线自转累积角（环面内自旋）：与 _yaw（绕世界 Y 轴水平自转）互不共用，回落时不污染时间轴姿态
        private float _tbYaw;

        // 工单 09（S4）：闪烁已流逝时间（未闪烁返回 +∞，供帧驱动复用）
        private float BlinkElapsed
        {
            get { return _blinkStartTime >= 0f ? Time.time - _blinkStartTime : float.PositiveInfinity; }
        }

        public float Elapsed { get { return _lastElapsed; } }
        public float WorldHeight { get { return _lastWorldHeight; } }
        public float WorldRadius { get { return _lastWorldRadius; } }
        public bool Lit { get { return _lastLit; } }
        // 探针（dd_orbit）：时间轴自转角；真身贴背期回显盘面自转角 _tbYaw——光环期的自转速度是「越接近结束越快」，
        // 不回显的话端内就没有可读的转速证据（贴背期 worldHeight≈1.15 / worldRadius≈0.55 配合 yaw 即可定量取证）。
        public float YawDegrees { get { return _tbWeight > 0f ? _tbYaw : _yaw; } }
        // 工单 10 只读探针：最近一帧收拢权重与当前双态（面纹悬浮 false / 地面窄槽 true）
        public float CollapseWeight { get; private set; }
        public bool GroundMode { get; private set; }

        void Awake()
        {
            _spin = GetComponent<DdSoulRingSpin>();

            // N1：一次性缓存双层盘 Transform，避免每帧 9 环 × 2 次 Transform.Find（缩放直接写缓存引用）
            _bodyT = transform.Find("starburst");
            _glowT = transform.Find("glow");

            if (_bodyT != null)
            {
                _bodyRenderer = _bodyT.GetComponent<MeshRenderer>();
                if (_bodyRenderer != null)
                {
                    _bodyMaterial = _bodyRenderer.sharedMaterial;
                    if (_bodyMaterial != null)
                    {
                        // 主体材质只写 _TintColor（alpha 混合模板），兼取 _Color 以防模板异型；初始 tint 保留其 alpha
                        _bodyColorProp = _bodyMaterial.HasProperty("_TintColor") ? "_TintColor" : "_Color";
                        if (_bodyMaterial.HasProperty(_bodyColorProp)) _bodyBaseTint = _bodyMaterial.GetColor(_bodyColorProp);
                    }
                }
            }

            if (_glowT != null)
            {
                _glowRenderer = _glowT.GetComponent<MeshRenderer>();
                if (_glowRenderer != null)
                {
                    _glowMaterial = _glowRenderer.sharedMaterial;
                    if (_glowMaterial != null)
                    {
                        // 外晕材质直写 _Color（加色模板），兼取 _TintColor；初始 tint 保留其 alpha
                        _glowColorProp = _glowMaterial.HasProperty("_Color") ? "_Color" : "_TintColor";
                        if (_glowMaterial.HasProperty(_glowColorProp)) _glowBaseTint = _glowMaterial.GetColor(_glowColorProp);
                    }
                }
            }
        }

        void OnEnable()
        {
            // 守卫：Create() 内 AddComponent 时物体处于激活态会立即触发 OnEnable，此时 StartTime 仍为 -1（占位状态），
            // 若放任 SyncOrbitState 会把占位 Alpha(0) 写进实例材质；地面掉落物随后 ctl.enabled=false 永久不恢复 → 符文盘隐形。
            // 仅当 CoopSyncManager 已赋值 StartTime 并显式 enabled=true 时才允许首次同步（Update 亦逐帧推进，行为不丢）。
            if (!DriveTimeline || StartTime < 0f || _bodyRenderer == null) return;
            SyncOrbitState();
        }

        void Update()
        {
            if (_spin != null && _spin.enabled) _spin.enabled = false; // 接管位置与旋转
            // 切片三：魂技魂环浮起（事件驱动，优先于身周时间轴；演出毕交还时间轴 / 兜底实例自毁）
            if (_floatStartTime >= 0f)
            {
                // 波 truebody-halo：浮起期本位不参与光环姿态（浮起优先），权重恒 0——
                // ① 进场过渡起点逐帧顺延到浮起结束，否则过渡时间在浮起期就被消耗完，
                //   浮起落幕那一帧会从贴地槽位瞬跳到背心竖立位；
                // ② _tbWeight 也要归零（G2）：浮起期间屏幕上显示的是浮起姿态，光环实际权重恒为 0，
                //   不归零的话「真身在浮起中结束」会把冻结的旧权重当回落起点，落幕瞬间弹跳一下。
                if (_tbActive) _tbTransitionStart = Time.time;
                _tbWeight = 0f;
                SyncFloatUpState();
                return;
            }
            if (!DriveTimeline) return;
            SyncOrbitState();
        }

        /// <summary>
        /// 切片三：魂技魂环浮起触发（主动魂技释放）。floatHeight/floatRadius=浮起目标（身侧），
        /// restHeight/restRadius=回落归位（复用槽位=身周窄槽基准，兜底=脚底/自身半径），
        /// transient=true 表示兜底新实例（升空渐入、回落渐隐后自毁），false 表示复用槽位（全程可见、交还时间轴）。
        /// 年份色 glow 已内置双层材质（Create 时写入），浮起仅做脉冲强度调制，无需再传 year。
        /// </summary>
        public void StartFloatUp(float floatHeight, float floatRadius, float restHeight, float restRadius, float holdSeconds, bool transient, bool destroyOnDone)
        {
            _floatHeight = floatHeight;
            _floatRadius = floatRadius;
            _floatRestHeight = restHeight;
            _floatRestRadius = restRadius;
            _floatHoldSeconds = holdSeconds;
            _floatTransient = transient;
            _floatDestroyOnDone = destroyOnDone;
            _floatMode = FloatMode.RiseHoldReturn;
            _floatStartTime = Time.time;
        }

        // 强制结束浮起（切换新环时交还旧环到时间轴；兜底实例由宿主直接销毁）
        public void EndFloatUp()
        {
            _floatStartTime = -1f;
            _floatMode = FloatMode.None;
        }

        public bool FloatUpActive { get { return _floatStartTime >= 0f; } }

        // 工单 09：身周时间轴阶段（供 SpiritRingFloat 判定 A/B/C 行为）
        public enum OrbitPhase { InAir, Collapsing, Grounded }

        public OrbitPhase CurrentOrbitPhase
        {
            get
            {
                if (FloatUpActive) return OrbitPhase.InAir; // 浮起中视为「空中」（宿主用 FloatUpActive 门区分 A 段与浮起中，见 SpiritRingFloat.FloatForPlayer）
                if (CollapseWeight <= 0f) return OrbitPhase.InAir;
                if (CollapseWeight < 1f) return OrbitPhase.Collapsing;
                return OrbitPhase.Grounded;
            }
        }

        // 切片六（C8）：设置脚底常驻环压暗因子（仅作用于身周时间轴 SyncOrbitState，浮起演出 SyncFloatUpState 不受影响）
        public void SetGroundDim(float alphaFactor)
        {
            _groundDimFactor = Mathf.Clamp01(alphaFactor);
        }

        // 工单 09：原地闪烁开始（glow 通道 3 下约 1.0s）
        public void StartBlink()
        {
            _blinkStartTime = Time.time;
        }

        /// <summary>
        /// 波 truebody-halo：真身贴背光环喂入（CoopSyncManager 每 0.25s 拍子调；只对 RingIndex == TrueBodyRingHaloRules.RingIndex 生效）。
        /// active=true（且 endTime 尚未过期）时记下真身截止时刻与总时长并触发进场过渡；否则触发回落过渡。
        /// 两条边沿各自幂等（G1）：true 边沿只在「未在光环中」时重开进场，false 边沿只在「已在光环中」时重开回落；
        /// 其余拍子一律不碰状态——否则每拍 0.25s 都把回落过渡重置回起点，0.45s 回落永远走不完（环拖几十秒才落回）。
        /// 到期也由 UpdateTrueBodyHaloWeight 的自清路径一次性转成回落（不依赖喂入勤快）。
        /// 带 past 截止时刻的 active 按关闭处理（防「喂入滞后」与帧内到期自清互推成振荡）。
        /// </summary>
        public void SetTrueBodyHalo(bool active, float endTime, float duration)
        {
            if (RingIndex != TrueBodyRingHaloRules.RingIndex) return; // 双保险：只有第 7 环接受竖立贴背姿态
            if (active && endTime > Time.time)
            {
                _tbEndTime = endTime;
                _tbDuration = duration;
                if (!_tbActive)
                {
                    _tbActive = true;
                    _tbTransitionStart = Time.time;
                }
                return;
            }
            // 不在光环中（从未进过 / 已在回落）：false 不入任何状态。
            // 旧守卫写成 `!_tbActive && _tbEndTime < 0f` 时，回落期间 _tbActive 已是 false 而 _tbEndTime 仍 >= 0
            // → 每拍又会重置 _tbTransitionStart → 剩余时间不够 0.45s → 回落过渡永远走不完（G1 缺陷）。
            if (!_tbActive) return;
            _tbActive = false;
            _tbOutFrom = _tbWeight; // 回落从当前实际显示的权重起算（未显示过则 0，不弹跳）
            _tbTransitionStart = Time.time;
        }

        // 工单 09（B/F5）：滞留回升——从 start（当前世界位）平滑升到 target（槽位/滞留目标），停 holdSeconds 后有过渡落回 rest（无瞬跳）
        public void StartSettle(float startHeight, float startRadius, float targetHeight, float targetRadius, float restHeight, float restRadius, float holdSeconds)
        {
            _floatMode = FloatMode.Settle;
            _floatStartHeight = startHeight;
            _floatStartRadius = startRadius;
            _floatTargetHeight = targetHeight;
            _floatTargetRadius = targetRadius;
            _floatRestHeight = restHeight;
            _floatRestRadius = restRadius;
            _floatHoldSeconds = holdSeconds;
            _floatTransient = false;
            // A2：保留 _floatDestroyOnDone 原值（兜底环 transient 需保持 destroyOnDone=true，回落中途刷新后仍自毁）
            _floatStartTime = Time.time;
        }

        // 工单 09（F5/H4）：同环重复释放——刷新驻留（不新增环）。升空/回落段均走 StartSettle 从当前世界位有过渡回升/续升，不从槽位高度瞬跳。
        public void RefreshFloatHold()
        {
            if (_floatStartTime < 0f) return;
            float rise = SpiritRingFloatRules.RiseSeconds;
            float elapsed = Time.time - _floatStartTime;
            if (elapsed >= rise && elapsed < rise + _floatHoldSeconds)
            {
                // 驻留段：回到驻留起点重新驻留（环已在目标高度，无瞬跳）
                _floatStartTime = Time.time - rise;
            }
            else
            {
                // 升空段（H4）/回落段（F5）：从当前世界位有过渡回升/续升到目标，不瞬跳
                StartSettle(_lastFloatWorldHeight, _lastFloatWorldRadius, CurrentTargetHeight, CurrentTargetRadius, _floatRestHeight, _floatRestRadius, _floatHoldSeconds);
            }
        }

        // 工单 09（A1/G2）：槽位紧凑重排——从当前世界位有过渡升/降到新目标；C 环保持 C 光晕语义，B 环保持 Settle（尺寸不重排）
        public void RetargetFloat(float targetHeight, float targetRadius, float restHeight, float restRadius, float holdSeconds)
        {
            if (_floatStartTime < 0f) return;
            if (_floatMode == FloatMode.Settle)
            {
                // B 环：保持 Settle 模式（尺寸不重排，r2 ④；glow 恒亮）
                StartSettle(_lastFloatWorldHeight, _lastFloatWorldRadius, targetHeight, targetRadius, restHeight, restRadius, holdSeconds);
            }
            else
            {
                // C 环（G2）：保持 C 光晕语义（驻留脉冲/回落渐隐），仅从当前位短过渡到新目标，不切 Settle 恒亮
                _floatMode = FloatMode.RiseHoldRetarget;
                _retargetStartHeight = _lastFloatWorldHeight;
                _retargetStartRadius = _lastFloatWorldRadius;
                _floatHeight = targetHeight;
                _floatRadius = targetRadius;
                _floatRestHeight = restHeight;
                _floatRestRadius = restRadius;
                _floatHoldSeconds = holdSeconds;
                _floatStartTime = Time.time;
            }
        }

        // 当前浮起目标高度/半径（C=槽位高度，B/回升=滞留目标）；供槽位紧凑重排比较是否需 Retarget
        public float FloatTargetHeight { get { return _floatMode == FloatMode.Settle ? _floatTargetHeight : _floatHeight; } }
        public float FloatTargetRadius { get { return _floatMode == FloatMode.Settle ? _floatTargetRadius : _floatRadius; } }

        // 当前浮起目标高度/半径（C=槽位高度，B/回升=滞留目标）
        private float CurrentTargetHeight { get { return _floatMode == FloatMode.Settle ? _floatTargetHeight : _floatHeight; } }
        private float CurrentTargetRadius { get { return _floatMode == FloatMode.Settle ? _floatTargetRadius : _floatRadius; } }

        // 工单 09（A）：整队驻留重算——把驻留终点从现在起再延 holdSeconds 秒（时间轴签名不动）
        public void ResetHoldFromCurrent(float holdSeconds)
        {
            float elapsed = StartTime >= 0f ? Time.time - StartTime : 0f;
            HoldDuration = SpiritRingFloatRules.ResetOrbitHoldDuration(elapsed, holdSeconds);
        }

        /// <summary>
        /// 低环数腰位波（环数变更 3→4）：CoopSyncManager 重建环集前先抓旧环集**最后一帧实际应用世界位**，
        /// 重建后逐个交回新控制器 —— 新环集首帧应用值精确等于旧位（零瞬移），在
        /// SoulRingOrbitTimeline.ConeRetargetSeconds（默认 0.25s）内平滑逼近新时间轴位（零残留）。
        /// 必须在 RingIndex / RingCount / StartTime 已赋值之后、enabled = true（触发 OnEnable 首次同步）之前调用。
        /// </summary>
        public void SeedConeRetarget(float fromHeightMeters, float fromRadiusMeters)
        {
            _retargetPending = true;
            _retargetFromAppliedHeight = fromHeightMeters;
            _retargetFromAppliedRadius = fromRadiusMeters;
        }

        /// <summary>
        /// 最近一帧**实际应用**的世界高度/半径（含锥顶过渡偏移，世界米）。
        /// 返回 false = 本实例还没跑过任何一帧（重建接力时无真实旧位可用，宿主应放弃接力、直接落新时轴位）。
        /// 注：不包含自转/贴图等其它状态，与覆盖只读探针 WorldHeight 的「纯时间轴姿态」口径刻意分开。
        /// </summary>
        public bool TryGetAppliedPose(out float heightMeters, out float radiusMeters)
        {
            heightMeters = _appliedWorldHeight;
            radiusMeters = _appliedWorldRadius;
            return _hasAppliedPose;
        }

        // 起一段锥顶过渡：记下起点（当前世界位）、起点当时的时轴位与起始时刻；
        // 每帧按 SoulRingOrbitTimeline.ConeRetargetWeight 衰减「起点与实时时轴位之差」
        private void BeginConeRetarget(float fromHeight, float fromRadius, float targetNowHeight, float targetNowRadius)
        {
            _retargetActive = true;
            _retargetStartTime = Time.time;
            _retargetFromAppliedHeight = fromHeight;
            _retargetFromAppliedRadius = fromRadius;
            _retargetBaseHeight = targetNowHeight;
            _retargetBaseRadius = targetNowRadius;
        }

        // 波 truebody-halo：每帧推进贴背光环权重（0=完全走时间轴姿态、1=完全竖立贴背），并把过期光环转成回落。
        // 到期自清：真身窗口（_tbEndTime）已过而喂入因故迟到/停摆时，不得把环永远钉在半空的竖立姿态；
        // 回落权重归 0 后才把 _tbEndTime 复位 -1（否则下一帧又判成「过期」重开回落，权重永远归不了零）。
        private float UpdateTrueBodyHaloWeight()
        {
            if (RingIndex != TrueBodyRingHaloRules.RingIndex || _tbEndTime < 0f) return 0f;
            if (_tbActive && Time.time >= _tbEndTime)
            {
                _tbActive = false;
                _tbOutFrom = _tbWeight;
                _tbTransitionStart = Time.time;
            }
            float t = TrueBodyRingHaloRules.TransitionWeight(Time.time - _tbTransitionStart, TrueBodyRingHaloRules.TransitionSec);
            float weight;
            if (_tbActive)
            {
                weight = t;
            }
            else
            {
                weight = _tbOutFrom * (1f - t);
                if (weight <= 0f)
                {
                    _tbEndTime = -1f;
                    _tbWeight = 0f;
                    return 0f;
                }
            }
            _tbWeight = weight;
            return weight;
        }

        // 核心同步：时间轴姿态 → 探针快照 → 双态贴图/带心切换 → 父缩放反除摆位/自转 → 渲染器显隐 → 透明度。
        // 同帧守卫保证 OnEnable 初始化与 Update 不会同帧重复推进（避免首帧多转一帧/双倍位姿推进）
        private void SyncOrbitState()
        {
            if (_lastSyncFrame == Time.frameCount) return;
            _lastSyncFrame = Time.frameCount;

            float elapsed = StartTime >= 0f ? Time.time - StartTime : 0f;
            // [魂环] 开魂悬浮中心高度（1~3 环腰位分层）：每帧现读 → F1 改完下一次开魂即生效，演出中改也走下面的平滑过渡
            float floatCenter = DouluoPlugin.OrbitFloatCenter;
            var pose = SoulRingOrbitTimeline.Evaluate(elapsed, RingIndex, RingCount, HoldDuration, floatCenter);
            float coneTarget = SoulRingOrbitTimeline.ConeTargetHeight(floatCenter, RingIndex, RingCount);

            // 波 truebody-halo：真身贴背光环权重（0=未参与，本帧与时间轴完全一致）。
            // 必须算在 wantGround 判定**之前**：光环态一律走面纹族（竖立盘不铺地面窄槽），
            // 由 wantGround 由 true 变 false 去驱动下面**既有**的「贴图 + 带心同块切换」重跑
            // （不在这里再调一次 ResolveStyle / 再写第二个切换块——风格解析点位数有源码锁）。
            float haloWeight = UpdateTrueBodyHaloWeight();
            bool haloOn = haloWeight > 0f;
            TrueBodyRingHaloPose haloPose = haloOn
                ? TrueBodyRingHaloRules.Evaluate(TrueBodyRingHaloRules.RemainingFrac(Time.time, _tbEndTime, _tbDuration))
                : default;
            // 生长/消散缩放占比（简报 §2.6）：进场从 0 长到 1（脚下贴地态瞬间消失→长大出现），
            // 退场从 1 轻微缩到 FadeShrinkFloor；数值真源在 Core ScaleFraction，宿主只负责乘到缩放下。
            // growing 取 _tbActive（进场/驻留=true，回落=false），与权重推进器同一个方向信号。
            float haloScaleFraction = haloOn
                ? TrueBodyRingHaloRules.ScaleFraction(haloWeight, _tbActive)
                : 0f;

            // 工单 09：缓存最近一帧姿态供只读探针（dd_orbit）回显。
            // 口径分层（rebase 冲突后与 orbit-waist 锁对齐）：这里只存**纯时间轴值**（保持他窗
            // SoulRingLowRingWaistTests 的「探针字段 = 纯时轴值」不变式）；真身光环期由下方光环分支
            // 把探针改写成光环实际真值（与 applied* 同一口径），两段不互相冒充。
            _lastElapsed = elapsed;
            _lastWorldHeight = pose.HeightMeters;
            _lastWorldRadius = pose.RadiusMeters;
            _lastLit = pose.Lit;
            CollapseWeight = pose.CollapseWeight;

            // 【真身光环 × 锥顶接力的优先级裁决（rebase 9d19ecd→c23adb7 冲突点，本单裁决，勿改回）】
            //  · 锥顶接力（低环数腰位波）解决的是「环数变更重建环集时新环首帧别瞬移」，它作用于**时间轴位**；
            //  · 真身光环期第 7 环的位置由光环分支独占（恒定背心位），时间轴位压根不参与渲染；
            //  → 自检式点火在光环期**跳过**：否则光环结束时会残留一段把环从光环位拽回时间轴位的“幽灵过渡”，
            //    与「消散毕直接恢复贴地」的编排（简报 §2.6）相矛盾；
            //  → 注入式接力（_retargetPending）**照常处理**：它是宿主显式喂的旧环集位，丢掉会让重建后首帧跳变；
            //    它只影响 _retargetActive/应用值，光环期渲染仍由下方的光环分支接管，零观感副作用。
            //  · _appliedWorld* 口径：光环期记**光环实际位**（与 WorldHeight/WorldRadius 探针的“回显真值”
            //    口径一致）；记时间轴位会与本单“探针回显插值真值”的纪律相矛盾。
            //  · _lastConeTarget 照常推进：防光环结束那一帧把“光环期改过中心高度”误判成锥顶突变而补点火。
            // 锥顶目标突变 → 起一段「从当前世界位平滑逼近新目标」的过渡（不改变时间轴的确定性输出，只衰减应用值上的差值）：
            //   ① 注入式：环数变更重建环集时由 CoopSyncManager 给出旧环集最后一帧应用位（3→4 锥顶 0.68/0.90/1.12 → 0.28/0.50/0.72/0.94，
            //      不处理就整队下坠瞬移）；
            //   ② 自检式：同一控制器里目标变了（F1 改中心高度）且演出未进入收拢段 → 从当前应用位续接。
            if (_retargetPending)
            {
                BeginConeRetarget(_retargetFromAppliedHeight, _retargetFromAppliedRadius, pose.HeightMeters, pose.RadiusMeters);
                _retargetPending = false;
            }
            else if (!haloOn && _hasConeTarget && _hasAppliedPose && pose.CollapseWeight <= 0f
                && Mathf.Abs(coneTarget - _lastConeTarget) > ConeRetargetEpsilonMeters)
            {
                BeginConeRetarget(_appliedWorldHeight, _appliedWorldRadius, pose.HeightMeters, pose.RadiusMeters);
            }
            _lastConeTarget = coneTarget;
            _hasConeTarget = true;

            float appliedHeight = pose.HeightMeters;
            float appliedRadius = pose.RadiusMeters;
            if (_retargetActive)
            {
                float weight = SoulRingOrbitTimeline.ConeRetargetWeight(Time.time - _retargetStartTime, SoulRingOrbitTimeline.ConeRetargetSeconds);
                SoulRingOrbitTimeline.BlendConeRetargetPose(
                    _retargetFromAppliedHeight, _retargetFromAppliedRadius, _retargetBaseHeight, _retargetBaseRadius,
                    pose.HeightMeters, pose.RadiusMeters, weight,
                    out appliedHeight, out appliedRadius);
                if (weight <= 0f) _retargetActive = false; // 窗口结束：应用值已与时间轴重合，回到零开销路径
            }
            // 光环期：实际应用位 = 光环位（裁决见上方注释）——渲染由光环分支接管，这里只保证
            // _appliedWorld* 与“探针回显真值”口径一致（环数重建取旧位时也拿到玩家实际看得到的那个位）。
            if (haloOn)
            {
                appliedHeight = haloPose.HeightMeters;
                appliedRadius = haloPose.RadiusMeters * haloScaleFraction;
            }
            _appliedWorldHeight = appliedHeight;
            _appliedWorldRadius = appliedRadius;
            _hasAppliedPose = true;

            // 双态判定：收拢权重达到阈值后切地面窄槽花纹（常驻态）；光环参与期间恒面纹族
            bool wantGround = !haloOn && pose.CollapseWeight >= GroundSwitchCollapseThreshold;
            // 显示风格（cfg [魂环] 显示风格，BindLocal；悬浮族 + 落地族三套成对切）：每帧现读，改完下一帧即换。
            // 三态用 int 比较（新版/经典/素阵 任一变都重跑同步块），classicStyle 只是它的经典派生位（供显隐与取 glow）。
            int style = (int)SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle);
            bool classicStyle = style == (int)SoulRingVisualStyleRules.Style.Classic;
            if (!_textureSynced || wantGround != GroundMode || style != _syncedStyle)
            {
                // 贴图只经选择器取（风格判定的唯一作用点；RingIndex 在 enabled=true 前才被赋值，所以绝不能缓存在 Awake）。
                // 地面贴图仍是真·惰性：选择器内的 GetOrCreate* 只在首次真正需要地面态时才生成 1024² 贴图。
                Texture2D tex = wantGround
                    ? SoulRingVisual.PickGroundBodyTexture(RingIndex)
                    : SoulRingVisual.PickFaceBodyTexture();
                // glow 主纹理必须与体纹理**同帧、同一个 if 块**切换（设计稿 §4 R3）：地面盘按 1/0.90 放大，
                // 若还挂面纹 glow（rim 0.778）就落在 0.778/0.90 = 0.864R（偏内 13.6%）——肉眼读成「双锐线里侧多出一条亮线 / 图案画歪」。
                // 落地 glow 同样只经选择器取：经典 → null（旧族根本没有 glow，不取也不建）；
                // 素阵 → 4 桶淡核心光（peak 0.08）；新版 → 4 桶核心光（peak 0.12）。null 时不动材质（渲染器本轮已会隐藏）。
                Texture2D glowTex = wantGround
                    ? SoulRingVisual.PickGroundGlowTexture(RingIndex)
                    : SoulRingVisual.PickFaceGlowTexture();
                if (_bodyMaterial != null)
                {
                    _bodyMaterial.mainTexture = tex;
                    if (_bodyMaterial.HasProperty("_MainTex")) _bodyMaterial.SetTexture("_MainTex", tex);
                }
                if (_glowMaterial != null && glowTex != null)
                {
                    _glowMaterial.mainTexture = glowTex;
                    if (_glowMaterial.HasProperty("_MainTex")) _glowMaterial.SetTexture("_MainTex", glowTex);
                }
                _activeBandCenterNorm = wantGround ? SoulRingVisual.GroundBandCenterNorm : SoulRingVisual.BandCenterNorm;
                GroundMode = wantGround;
                _syncedStyle = style;
                _textureSynced = true;
            }

            // 父级缩放反除补偿：兽魂附体(1.42)/武魂真身(1.85)时世界高度仍严格贴地、世界半径不被放大
            // （用**应用值**：过渡窗口内也一样经反除，世界米值口径不变）
            Vector3 parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(
                appliedHeight, Mathf.Max(0.01f, appliedRadius),
                parentScale.x, parentScale.y, parentScale.z,
                out localY, out lsx, out lsy, out lsz);

            _yaw = Mathf.Repeat(_yaw + pose.SpinDegPerSecond * Time.deltaTime, 360f);
            Quaternion localRot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 localPos = new Vector3(0f, localY, 0f);
            if (haloOn)
            {
                // 真身贴背光环（尘 2026-12-01 端内目检追加裁决，简报 §2.6）：**位置恒定 + 生长/消散**，
                // 不做「从贴地槽位滑到背心」的位移插值：
                //   · 进场：本帧起环就钉在背心位（0.35m/-Z、1.15m 高），但缩放占比从 0 起 ⇒ 脚下贴地态
                //           “瞬间消失”（同一实例已不在原位且尺寸为 0），随后从小长大出现；
                //   · 退场：位置不动，alpha 渐隐 + 轻微缩小（ScaleFraction 退场支有 0.75 下限），
                //           权重归 0 后本分支不再进入，环直接按时间轴姿态恢复贴地（无滑回动画）。
                // 世界米量纲的贴背位姿同样按父级 lossyScale 逐轴反除（照 SpiritPhantom 先例），
                // 竖立后径向分量仍覆盖盘面两向，缩放公式不另立一套（直接用同一种 CompensateParentScale）。
                float haloY, haloSx, haloSy, haloSz;
                SoulRingOrbitTimeline.CompensateParentScale(
                    haloPose.HeightMeters, Mathf.Max(0.01f, haloPose.RadiusMeters),
                    parentScale.x, parentScale.y, parentScale.z,
                    out haloY, out haloSx, out haloSy, out haloSz);
                // 背后偏移：只取 Z 分量并逐轴反除（-Z = 玩家背后，与 DdSpiritFollow 的 Target.rotation * Offset 同侧）
                float backLocal = haloPose.BackOffsetMeters
                    / Mathf.Max(SoulRingOrbitTimeline.ParentScaleClampMin, Mathf.Abs(parentScale.z));
                // 位置恒定：绝不与时间轴姿态插值（禁令：任何 Lerp/Slerp/滑移都会把「原地出现」变回「位移过渡」）
                localPos = new Vector3(0f, haloY, -backLocal);
                // 生长（进场 0→1）/ 渐缩（退场 1→0.75）只作用在缩放上
                lsx = haloSx * haloScaleFraction;
                lsy = haloSy * haloScaleFraction;
                lsz = haloSz * haloScaleFraction;
                // 探针改写成光环实际真值（dd_orbit 取证口径）：贴背期 worldHeight≈1.15、
                // worldRadius≈0.55×生长占比（驻留段 0.55，生长/消散段逐步变化）——端内可直接读这两个数验编排。
                _lastWorldHeight = haloPose.HeightMeters;
                _lastWorldRadius = haloPose.RadiusMeters * haloScaleFraction;
                // 盘面自转：恒定速度是 Core 算的（越接近结束越快），自转角独立累积，不影响时间轴 _yaw；
                // 生长/消散期间照常自旋（观感为“转着长出来 / 转着淡掉”）。
                _tbYaw = Mathf.Repeat(_tbYaw + haloPose.SpinDegPerSecond * Time.deltaTime, 360f);
                // 竖立姿态：绕局部 X 转 TiltDegrees（+Y 法线 → -Z，朝第三人称镜头那侧），再绕自身法线自转 _tbYaw。
                // 朝向直接给终值、不 Slerp 入场角：权重 0 时缩放也为 0 本就不可见，少一条插值路径（也不影响观感）。
                localRot = Quaternion.Euler(haloPose.TiltDegrees, 0f, 0f) * Quaternion.Euler(0f, _tbYaw, 0f);
            }
            transform.localPosition = localPos;
            transform.localRotation = localRot;

            // 缩放单一真源（实例版）：直接用 Awake 缓存的双层盘 Transform 设缩放（与静态 ApplyDiscScale 同公式）
            ApplyOwnDiscScale(lsx, lsy, lsz, _activeBandCenterNorm);
            // 渲染器显隐：两层同亮同暗；**落地态 glow 例外** —— 新版照旧点亮（4 桶贴身核心光），
            // 经典恒隐藏（旧行为：旧族根本没有 glow 贴图）。每帧现算，与体纹理同帧生效：
            // 在 F1 切完风格的那一帧起就不再多一层光，不需要等下一次双态切换。
            if (_bodyRenderer != null) _bodyRenderer.enabled = pose.Lit;
            if (_glowRenderer != null) _glowRenderer.enabled = pose.Lit && !(wantGround && classicStyle);
            if (haloOn)
            {
                // 生长/消散的透明度：进场 0→1、退场 1→0（与缩放占比共用同一条 SmoothStep 权重，端点连续）；
                // 这里不乘 _groundDimFactor：C8 压暗是给“浮起期脚底常驻环”用的，真身光环本就不是贴地环。
                ApplyAlpha(haloWeight);
            }
            else if (BlinkElapsed < SpiritRingFloatRules.BlinkDurationSeconds && CollapseWeight <= 0f)
            {
                // 工单 09（A）+ r2：原地闪烁期间（仅空中 A/H 段，H3 相位门），glow RGB 由闪烁波形独占调制，环面透明度同步下探（暗相更深）
                float blink = SpiritRingFloatRules.BlinkGlowFactor(BlinkElapsed);
                ApplyFloatAlpha(pose.Alpha * _groundDimFactor * blink, blink);
            }
            else
            {
                ApplyAlpha(pose.Alpha * _groundDimFactor);
            }
        }

        // N1：实例级盘面缩放（同静态 ApplyDiscScale 四参公式：factor=1f/bandCenterNorm，glow 径向乘 GlowRadiusScale）；
        // 静态公开签名保持不动，外部调用方（CoopSyncManager 首帧补偿）不受影响
        private void ApplyOwnDiscScale(float sx, float sy, float sz, float bandCenterNorm)
        {
            float factor = 1f / Mathf.Max(0.01f, bandCenterNorm);
            float dsx = sx * factor;
            float dsz = sz * factor;
            if (_bodyT != null) _bodyT.localScale = new Vector3(dsx, sy, dsz);
            if (_glowT != null) _glowT.localScale = new Vector3(SoulRingVisual.GlowRadiusScale * dsx, sy, SoulRingVisual.GlowRadiusScale * dsz);
        }

        // 两层各自按「初始 tint 的 alpha × 演出 alpha」更新单一颜色属性；初始 tint 已在材质创建时内置
        // legacy 2× 抵消（主体）/原值直写（外晕），此处绝不再乘任何系数
        private void ApplyAlpha(float alpha)
        {
            float a = Mathf.Clamp01(alpha);
            if (_bodyMaterial != null)
            {
                Color c = _bodyBaseTint;
                c.a = _bodyBaseTint.a * a;
                if (_bodyMaterial.HasProperty(_bodyColorProp)) _bodyMaterial.SetColor(_bodyColorProp, c);
            }
            if (_glowMaterial != null)
            {
                Color g = _glowBaseTint;
                g.a = _glowBaseTint.a * a;
                if (_glowMaterial.HasProperty(_glowColorProp)) _glowMaterial.SetColor(_glowColorProp, g);
            }
        }

        // 切片三：魂技魂环浮起驱动。升空→驻留脉冲→回落归位；兜底实例演出毕自毁，复用槽位交还时间轴。
        // 工单 09：按 _floatMode 分支（RiseHoldReturn=C 升-驻-回；RiseHoldRetarget=C 重排；Settle=B/F5 滞留回升）。
        // 风格口径：**浮起恒为面纹族**（三族面纹各一张盘，全部经 PickFaceBodyTexture/PickFaceGlowTexture），
        //   浮起期间不铺地面窄槽，glow 也恒为面纹 glow（亮度只由浮起演出脉冲给）；因此本块只需要 style 值比对
        //   来换贴图，无需经典/素阵判定——旧有的 bool classicStyle 在全函数体内零读取，已删除（勿复活）。
        private void SyncFloatUpState()
        {
            float elapsed = Time.time - _floatStartTime;
            SpiritRingFloatPose pose;
            if (_floatMode == FloatMode.Settle)
            {
                pose = SpiritRingFloatRules.EvaluateSettle(elapsed, _floatStartHeight, _floatStartRadius, _floatTargetHeight, _floatTargetRadius, _floatRestHeight, _floatRestRadius, _floatHoldSeconds);
            }
            else if (_floatMode == FloatMode.RiseHoldRetarget)
            {
                pose = SpiritRingFloatRules.EvaluateRetarget(elapsed, _retargetStartHeight, _retargetStartRadius, _floatHeight, _floatRadius, _floatRestHeight, _floatRestRadius, _floatHoldSeconds);
            }
            else
            {
                pose = SpiritRingFloatRules.Evaluate(elapsed, _floatHeight, _floatRadius, _floatRestHeight, _floatRestRadius, _floatHoldSeconds, _floatTransient);
            }

            // 工单 09（F5）：缓存最近一帧浮起世界位，供 RefreshFloatHold 有过渡回升
            _lastFloatWorldHeight = pose.HeightMeters;
            _lastFloatWorldRadius = pose.RadiusMeters;

            if (pose.Done)
            {
                _floatStartTime = -1f;
                _floatMode = FloatMode.None;
                // 切片六（C8）+ 工单 09：浮起自然毕（非打断），移除浮空条目并还原被压暗的脚底常驻环（最后一个浮空环落定后还原）
                SpiritRingFloat.OnFloatFinished(transform.parent, RingIndex);
                if (_floatDestroyOnDone)
                {
                    // 无身周环兜底实例：演出毕销毁（面纹魔法阵态，不交还时间轴）
                    if (gameObject != null) UnityEngine.Object.Destroy(gameObject);
                }
                return;
            }

            // 浮起期间强制面纹魔法阵态（贴图 + 带心），回落交还后由 SyncOrbitState 按收拢权重切回地面窄槽；
            // 风格同样每帧现读：在浮起中切风格也要立即换面纹贴图（三族面纹口径不同，不能挂错）。
            // 与落地路径同一个 int 比较真源（新版 ↔ 素阵也必须能让本块重跑，否则浮起中切到素阵仍挂着 FaceFull 盘）。
            int style = (int)SoulRingVisualStyleRules.ResolveStyle(DouluoPlugin.RingVisualStyle);
            if (!_textureSynced || _activeBandCenterNorm != SoulRingVisual.BandCenterNorm || GroundMode
                || style != _syncedStyle)
            {
                Texture2D tex = SoulRingVisual.PickFaceBodyTexture();
                if (_bodyMaterial != null)
                {
                    _bodyMaterial.mainTexture = tex;
                    if (_bodyMaterial.HasProperty("_MainTex")) _bodyMaterial.SetTexture("_MainTex", tex);
                }
                // 浮起期间必须把 glow 一并换回面纹贴图：地面 glow 的 rim 写在 0.90（带心），
                // 而浮起盘按 1/0.80 放大 → 0.90/0.80 = 1.125R 落到主环外，会凭空多出一圈盘外亮环。
                Texture2D glowTex = SoulRingVisual.PickFaceGlowTexture();
                if (_glowMaterial != null)
                {
                    _glowMaterial.mainTexture = glowTex;
                    if (_glowMaterial.HasProperty("_MainTex")) _glowMaterial.SetTexture("_MainTex", glowTex);
                }
                _activeBandCenterNorm = SoulRingVisual.BandCenterNorm;
                GroundMode = false;
                _syncedStyle = style;
                _textureSynced = true;
            }

            // 父级缩放反除补偿：浮起高度/半径与身周时间轴同口径，附体/真身缩放不影响世界米值
            Vector3 parentScale = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
            float localY, lsx, lsy, lsz;
            SoulRingOrbitTimeline.CompensateParentScale(
                pose.HeightMeters, Mathf.Max(0.01f, pose.RadiusMeters),
                parentScale.x, parentScale.y, parentScale.z,
                out localY, out lsx, out lsy, out lsz);
            // 2026-12-22 尘拍板：浮起期间放大（回落恢复 1×）——倍率只乘到盘面缩放，不改变世界米位姿口径
            float floatScale = Mathf.Max(0.01f, pose.Scale);
            lsx *= floatScale;
            lsy *= floatScale;
            lsz *= floatScale;

            transform.localPosition = new Vector3(0f, localY, 0f);
            // 2026-12-22 尘拍板：浮起期间快速旋转（升空加速 → 驻留匀速快转 → 回落减速归位，转速真源 = pose.SpinDegPerSecond）。
            // 仍必须显式写朝向（水平 + 自转角）：不能靠“既有朝向就是水平”这个隐含前提，
            // 因为真身光环（本波）会把第 7 环转成竖立姿态（TiltDegrees）；若光环在位时施放环序 Order=7 的
            // 主动魂技，浮起通道不写旋转就会把竖立姿态带到空中，环“竖着飞”全程 4~5s（缺陷 H-1）。
            // 旋转写回仍由本控制器完成（环 transform 唯一所有者纪律不变）。
            _yaw = Mathf.Repeat(_yaw + pose.SpinDegPerSecond * Time.deltaTime, 360f);
            transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            // 缩放单一真源（实例版）：直接用 Awake 缓存的双层盘 Transform 设缩放（与本文件同一条公式）
            ApplyOwnDiscScale(lsx, lsy, lsz, _activeBandCenterNorm);

            if (_bodyRenderer != null) _bodyRenderer.enabled = true;
            if (_glowRenderer != null) _glowRenderer.enabled = true;
            // r2：B/C 浮起/滞留不闪，glow 只随浮起演出（升空渐亮/驻留脉冲/回落渐隐）
            float glowPulse = pose.GlowPulse;
            if (DouluoPlugin.CfgPhantomRingGlowPulse != null && !DouluoPlugin.CfgPhantomRingGlowPulse.Value)
            {
                glowPulse = glowPulse > 0f ? 1f : 0f;
            }
            ApplyFloatAlpha(pose.Alpha, glowPulse);
        }

        // 浮起透明度 + 年份色 glow 高亮脉冲：body 只按 alpha 缩放；glow 加色模板直写 _Color，RGB 乘脉冲强度（绝不再乘 legacy 系数）
        private void ApplyFloatAlpha(float alpha, float glowPulse)
        {
            float a = Mathf.Clamp01(alpha);
            float p = Mathf.Clamp01(glowPulse);
            if (_bodyMaterial != null)
            {
                Color c = _bodyBaseTint;
                c.a = _bodyBaseTint.a * a;
                if (_bodyMaterial.HasProperty(_bodyColorProp)) _bodyMaterial.SetColor(_bodyColorProp, c);
            }
            if (_glowMaterial != null)
            {
                Color g = _glowBaseTint;
                g = new Color(g.r * p, g.g * p, g.b * p, g.a * a);
                if (_glowMaterial.HasProperty(_glowColorProp)) _glowMaterial.SetColor(_glowColorProp, g);
            }
        }
    }

    // 始终面向相机（用于魂环和年份文字）
    public class DdRingBillboard : MonoBehaviour
    {
        public bool Enabled = true;

        void LateUpdate()
        {
            if (!Enabled) return;
            var cam = Camera.main;
            if (cam == null)
            {
                var cams = Camera.allCameras;
                for (int i = 0; i < cams.Length; i++)
                {
                    var c = cams[i];
                    if (c != null && !c.orthographic && c.enabled) { cam = c; break; }
                }
            }
            if (cam == null) return;
            Vector3 dir = transform.position - cam.transform.position;
            // 距离过近守卫：与相机几乎重合时朝向无定义，保留上一帧
            if (dir.sqrMagnitude < 0.001f) return;
            // 近竖直退化守卫：玩家低头直视正脚下时 forward 与相机 up 近乎平行，
            // LookRotation 的 cross(up, forward) 趋近 0 会让每帧朝向随机 180° 翻转抖动；保留上一帧
            if (Mathf.Abs(Vector3.Dot(dir.normalized, cam.transform.up)) > 0.995f) return;
            // +Z 背向相机、-Z 可读正面朝相机：Unity 3D TextMesh 字符沿 +X 排布、可读正面在 -Z，
            // 因此用「由相机指向物体的 dir」作 forward，+X 与 cam.transform.right 对齐——俯视平视全部正读不镜像。
            // 几何等价性：LookRotation(dir, up) ≡ LookRotation(-dir, up) × Euler(0,180,0)，故不写盲目硬翻转。
            transform.rotation = Quaternion.LookRotation(dir, cam.transform.up);
        }
    }

    // 魂环悬浮动画：轻微摇摆 + 上下浮动（朝向由 DdRingBillboard 负责）
    public class DdSoulRingSpin : MonoBehaviour
    {
        public bool Billboard = true;
        public float SpinSpeed = 45f;
        public float BobAmp = 0.05f;
        public float BobSpeed = 1.4f;
        public float SwayDeg = 6f;
        public float BaseY;
        private float phase;
        private bool baseCaptured;

        void Start() { phase = UnityEngine.Random.value * 6.28f; }

        void Update()
        {
            if (!baseCaptured)
            {
                baseCaptured = true;
                BaseY = transform.localPosition.y;
            }
            Vector3 p = transform.localPosition;
            p.y = BaseY + Mathf.Sin(Time.time * BobSpeed + phase) * BobAmp;
            transform.localPosition = p;
            if (!Billboard)
            {
                transform.Rotate(0f, SpinSpeed * Time.deltaTime, 0f, Space.World);
            }
            else if (SwayDeg > 0f && transform.parent != null)
            {
                transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 0.9f + phase) * SwayDeg);
            }
        }
    }
}
