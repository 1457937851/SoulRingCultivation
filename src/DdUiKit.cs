using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // 统一纯代码 UI 构造原语与线性色彩 helper（ADR-0006），供各界面与 HUD 共用。
    // 工单 01 起：字体与圆角九宫格贴图的真实实现下沉到本类（UiFont / GetFont / RoundSprite），
    // 不再反向依赖任何面板或 HUD 单例（DouluoHud 仅保留单句兼容转发）。
    public static class DdUiKit
    {
        // ---------- 统一配色常量 ----------
        // S4（2026-12-08）：三个 legacy 常量的**取值**对齐原版系（符号名与 Color 类型不变，调用面广禁改名）：
        //   金边 → 原版 FrameHi（#E39E53）系；暗底 → 原版 PlateTop(#1B1F22)/PlateBot(#101315) 中值；
        //   按钮底 → 原版 button 木纹贴图的中性暖灰（无贴图时仍是可读的中性底）。
        // 赋给 Image/Text 前仍统一经 K() 转线性（单点不动）。

        /// <summary>暗底金边面板默认金色边框色（原版 FrameHi 系；旧值偏橙红已废）。</summary>
        public static readonly Color PanelGold = new Color(0.890f, 0.620f, 0.325f, 0.92f);

        // α 必须 1.0（端内实测 2026-12-08）：α<1 时面板底会与背后 NativePlate.Frame 那层 item_background
        // 金 tint 贴图混合，暗色被那几% 的暖层抬成暖棕（面板底实测 #321600、目标 #25292C）。
        /// <summary>暗底金边面板默认深色背景色（参考图采样面板底 #25292C，常量即上屏值；不透明；赋色前仍经 K() 线性化）。</summary>
        public static readonly Color PanelDark = DisplayHex("#25292C");

        /// <summary>标准按钮默认底（原版 button 木纹贴图的中性暖灰底；符号名沿用历史 ButtonBlue）。</summary>
        public static readonly Color ButtonBlue = new Color(0.420f, 0.345f, 0.235f, 0.96f);

        // ---------- 字体（独立持有，全仓唯一来源） ----------

        /// <summary>全仓共享中文字体（惰性创建，见 GetFont）。允许外部预注入自定义字体。</summary>
        public static Font UiFont;

        private static readonly string[] PreferredFontNames = { "Microsoft YaHei", "SimHei", "SimSun", "Arial" };
        private const int OsFontSize = 14;

        /// <summary>
        /// 获取全仓共享中文字体：优先按「微软雅黑 → 黑体 → 宋体 → Arial」顺序取操作系统已安装字体，
        /// 全部缺失时回退到 Unity 内置 LegacyRuntime.ttf。实现不依赖任何面板/HUD 单例。
        /// </summary>
        public static Font GetFont()
        {
            if (UiFont != null) return UiFont;
            UiFont = CreatePreferredOsFont();
            if (UiFont == null)
            {
                UiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            return UiFont;
        }

        private static Font CreatePreferredOsFont()
        {
            string[] installed = Font.GetOSInstalledFontNames();
            if (installed == null) return null;
            for (int i = 0; i < PreferredFontNames.Length; i++)
            {
                for (int j = 0; j < installed.Length; j++)
                {
                    if (!string.Equals(installed[j], PreferredFontNames[i], StringComparison.OrdinalIgnoreCase)) continue;
                    Font font = Font.CreateDynamicFontFromOSFont(PreferredFontNames[i], OsFontSize);
                    if (font != null) return font;
                }
            }
            return null;
        }

        // ---------- 全界面 TMP 字体：微软雅黑动态资产（S1 字体链，单例惰性 + 失败闩） ----------
        //
        // 端内实测口径（2026-12-08，probe-report.md §3.5 与 uifont-raw-lines.txt）：
        //   · TMP_FontAsset.CreateFontAsset("Microsoft YaHei", "Regular", 90) 可行（DynamicOS，图集从 1×1 按需扩容）；
        //   · CreateFontAsset(Font) 对 Font.CreateDynamicFontFromOSFont 产物恒 null（无字体面数据），禁止再走那条；
        //   · HasCharacter(char) 单参对 Dynamic/DynamicOS 资产恒 false，禁止用作判据（要判用 (c,false,true) 三参）；
        //   · 中文族名「微软雅黑」取不到，只认英文族名 "Microsoft YaHei"。

        /// <summary>新建 TMP 字体资产的固定名（只对 CreateFontAsset 新建的资产改名；游戏共享资产禁改名）。</summary>
        private const string TmpFontAssetName = "Dd-YaHei";

        /// <summary>CreateFontAsset 的采样字号（端内实测 90 得 DynamicOS 资产，1024×1024 只是图集上限）。</summary>
        private const int TmpFontPointSize = 90;

        /// <summary>
        /// TMP 字体候选链（"族名|样式名"，优先级从高到低）：雅黑 Regular → 雅黑 Bold → 黑体 → 宋体。
        /// 逐条试 CreateFontAsset，失败（返回 null 或抛异常）进下一级；全失败才落到游戏自带简中资产。
        /// </summary>
        private static readonly string[] TmpFontCandidates =
        {
            "Microsoft YaHei|Regular",
            "Microsoft YaHei|Bold",
            "SimHei|Regular",
            "SimSun|Regular",
        };

        /// <summary>游戏自带简中兜底资产路径（端内实测 Resources.Load 非 null；共享实例只读）。</summary>
        private const string NotoSansScResourcePath = "fonts & materials/noto_fallback_fonts/noto_sans/notosanssc-regular sdf";

        /// <summary>新建资产 fallbackFontAssetTable 的目标名单（顺序即表内顺序；去重、跳过 null 与自身）。</summary>
        private static readonly string[] TmpFallbackAssetNames =
        {
            "NotoSansSC-Regular SDF",
            "Fallback-NotoSansNormal",
        };

        /// <summary>全界面 TMP 字体单例（雅黑动态资产或回落共享资产；全部失败时为 null ⇒ 调用方走 legacy Text）。</summary>
        private static TMP_FontAsset s_tmpFont;

        /// <summary>解析闩：无论成功/失败只解析一次（禁止每控件重建；雅黑缺装时也不反复尝试）。</summary>
        private static bool s_tmpFontResolved;

        /// <summary>CreateFontAsset 异常告警闩（只报第一次；每个 catch 块内仍直接调 Log，见 Gate b 约束）。</summary>
        private static bool s_tmpFontCreateWarned;

        private static TMP_FontAsset s_notoSansScAsset;
        private static bool s_notoSansScLoaded;

        /// <summary>
        /// 取全界面 TMP 字体资产（惰性一次）：新建雅黑 DynamicOS 资产 → 游戏自带 NotoSansSC（Resources.Load，只读共享）
        /// → TMP_Settings.defaultFontAsset（实测 null）→ null（调用方回落 legacy Text + GetFont()）。
        /// 首次解析后写一行 <c>[DdUiKit] font=&lt;资产名&gt; src=&lt;命中来源&gt;</c> 供端内验收核对。
        /// 注意：本方法只产出「资产」，不碰材质——描边是否随字体切换保留属端内实测项。
        /// </summary>
        public static TMP_FontAsset GetTmpFont()
        {
            if (s_tmpFontResolved) return s_tmpFont;
            string source;
            var resolved = CreatePreferredTmpFont(out source);
            s_tmpFont = resolved;
            s_tmpFontResolved = true;
            LogTmpFontResolution(resolved, source);
            return s_tmpFont;
        }

        /// <summary>首次字体解析日志（仅一次，跟随 s_tmpFontResolved 闩）。</summary>
        private static void LogTmpFontResolution(TMP_FontAsset asset, string source)
        {
            if (DouluoPlugin.Log == null) return;
            string name = asset != null && !string.IsNullOrEmpty(asset.name) ? asset.name : "<none>";
            DouluoPlugin.Log.LogInfo("[DdUiKit] font=" + name + " src=" + source);
        }

        /// <summary>
        /// 按候选链解析 TMP 字体（只调一次，见 GetTmpFont）：
        ///   1) 四个 CreateFontAsset 候选逐个试（失败进下一级）；
        ///   2) 游戏自带 NotoSansSC-Regular SDF（Resources.Load，只读共享，不改名不改表）；
        ///   3) TMP_Settings.defaultFontAsset（实测 null）；
        ///   4) 返回 null ⇒ 调用方回落 legacy Text（legacy GetFont() 链保持不变，世界空间 TextMesh 依赖它）。
        /// source 回传命中来源，仅用于首次日志。
        /// </summary>
        private static TMP_FontAsset CreatePreferredTmpFont(out string source)
        {
            source = "none";
            for (int i = 0; i < TmpFontCandidates.Length; i++)
            {
                string pair = TmpFontCandidates[i];
                int bar = pair != null ? pair.IndexOf('|') : -1;
                if (bar <= 0 || bar >= pair.Length - 1) continue;
                string family = pair.Substring(0, bar);
                string style = pair.Substring(bar + 1);
                TMP_FontAsset created = null;
                try
                {
                    created = TMP_FontAsset.CreateFontAsset(family, style, TmpFontPointSize);
                }
                catch (Exception e)
                {
                    // Gate b：Log 调用必须直接出现在 catch 块语法内（禁经助手方法转日志），warn-once 闩可包在块内
                    if (!s_tmpFontCreateWarned)
                    {
                        s_tmpFontCreateWarned = true;
                        if (DouluoPlugin.Log != null)
                            DouluoPlugin.Log.LogWarning("[DdUiKit] TMP CreateFontAsset \"" + pair + "\" failed: " + e.Message);
                    }
                }
                if (created == null) continue;
                // 只有「新建」资产才改名 + 挂回退表：Resources.Load / TMP_Settings 拿到的是游戏内存共享实例，
                // 改它们会污染原版界面（共享资产只读）
                created.name = TmpFontAssetName;
                ApplyTmpFallbackTable(created);
                source = family + "/" + style;
                return created;
            }

            var shared = LoadNotoSansScAsset();
            if (shared != null)
            {
                source = "resources:" + NotoSansScResourcePath;
                return shared;
            }

            var settingsDefault = TMP_Settings.defaultFontAsset;
            if (settingsDefault != null)
            {
                source = "TMP_Settings default asset";
                return settingsDefault;
            }

            source = "legacy Text (no TMP asset)";
            return null;
        }

        /// <summary>惰性加载游戏自带简中兜底资产（只读共享实例：禁止改名、禁止改其 fallbackFontAssetTable）。</summary>
        private static TMP_FontAsset LoadNotoSansScAsset()
        {
            if (s_notoSansScLoaded) return s_notoSansScAsset;
            s_notoSansScLoaded = true;
            s_notoSansScAsset = Resources.Load<TMP_FontAsset>(NotoSansScResourcePath);
            return s_notoSansScAsset;
        }

        /// <summary>
        /// 给<b>新建</b>资产挂简中回退表：[NotoSansSC-Regular SDF, Fallback-NotoSansNormal]（去重、跳过 null 与自身）。
        /// 只允许对 CreateFontAsset 新建的资产调用；共享资产（Resources / TMP_Settings）一律只读引用。
        /// </summary>
        private static void ApplyTmpFallbackTable(TMP_FontAsset asset)
        {
            if (asset == null) return;
            List<TMP_FontAsset> table = asset.fallbackFontAssetTable;
            if (table == null)
            {
                table = new List<TMP_FontAsset>(TmpFallbackAssetNames.Length);
                asset.fallbackFontAssetTable = table;
            }
            for (int i = 0; i < TmpFallbackAssetNames.Length; i++)
            {
                AppendFallbackAsset(table, FindSharedTmpFont(TmpFallbackAssetNames[i]), asset);
            }
        }

        /// <summary>去重追加回退资产：跳过 null、跳过自身（按引用比较，同名共享实例也不会重复进表）。</summary>
        private static void AppendFallbackAsset(List<TMP_FontAsset> table, TMP_FontAsset asset, TMP_FontAsset owner)
        {
            if (table == null || asset == null || owner == null || asset == owner) return;
            for (int i = 0; i < table.Count; i++)
            {
                if (table[i] == asset) return;
            }
            table.Add(asset);
        }

        /// <summary>
        /// 按名在内存共享资产里找 TMP 字体（只读）：NotoSansSC-Regular SDF（Resources）→
        /// TMP_Settings.fallbackFontAssets → 已捕获克隆模板自带的回退表。找不到返回 null（调用方跳过）。
        /// </summary>
        private static TMP_FontAsset FindSharedTmpFont(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var notoSansSc = LoadNotoSansScAsset();
            if (notoSansSc != null && string.Equals(notoSansSc.name, name, StringComparison.Ordinal)) return notoSansSc;

            var settingsFallbacks = TMP_Settings.fallbackFontAssets;
            if (settingsFallbacks != null)
            {
                for (int i = 0; i < settingsFallbacks.Count; i++)
                {
                    var candidate = settingsFallbacks[i];
                    if (candidate != null && string.Equals(candidate.name, name, StringComparison.Ordinal)) return candidate;
                }
            }

            var templateFont = s_tmpTemplate != null ? s_tmpTemplate.font : null;
            var templateFallbacks = templateFont != null ? templateFont.fallbackFontAssetTable : null;
            if (templateFallbacks != null)
            {
                for (int i = 0; i < templateFallbacks.Count; i++)
                {
                    var candidate = templateFallbacks[i];
                    if (candidate != null && string.Equals(candidate.name, name, StringComparison.Ordinal)) return candidate;
                }
            }
            return null;
        }

        // ---------- 圆角九宫格贴图 ----------

        private static readonly Dictionary<float, Sprite> s_roundSprites = new Dictionary<float, Sprite>();

        /// <summary>
        /// 生成（或按圆角半径取缓存）一张白色圆角九宫格贴图：中心不透明、四角按半径平滑淡出，
        /// 9-slice 边框为 radius + 2px，供 Image.Type.Sliced 任意拉伸不变形。默认半径 5 与历史贴图一致。
        /// </summary>
        public static Sprite RoundSprite(float radius = 5f)
        {
            Sprite sprite;
            if (s_roundSprites.TryGetValue(radius, out sprite) && sprite != null) return sprite;

            int size = Mathf.Max(24, Mathf.CeilToInt(radius * 2f + 8f));
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 圆角距离算式单源：与 HollowSprite 共用 RoundCornerDistance，不在此处再写一份 hypot
                    // （两份算式一旦一边改了半径口径，贴图圆角会静默不一致）
                    float d = RoundCornerDistance(x, y, size, radius);
                    float a = d <= 0f ? 1f : Mathf.Clamp01(radius - d + 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(radius + 2f, radius + 2f, radius + 2f, radius + 2f));
            sprite.name = "dd_round";
            s_roundSprites[radius] = sprite;
            return sprite;
        }

        // ---------- 空心圆角九宫格贴图（金框环） ----------

        private static readonly Dictionary<(int Radius, int Thickness), Sprite> s_hollowSprites =
            new Dictionary<(int Radius, int Thickness), Sprite>();

        /// <summary>
        /// 生成（或按 圆角半径/边框厚度 取缓存）一张白色空心圆角九宫格贴图：**中心 alpha=0（完全透明）**、
        /// 距边缘 thickness 像素的边框带 alpha=1（实心），四角按 radius 平滑；9-slice 边框取
        /// ceil(radius)+1（≥ 边框带沿边最大内缩量），供 Image.Type.Sliced 任意拉伸时边框像素厚度不变形、
        /// 中心始终透明（能透出下层原版血条）。与 RoundSprite 互补：RoundSprite 中心 alpha=1（实心底板），
        /// 本函数中心 alpha=0（空心框）。
        /// 注：thickness 上限钳到 radius——超过则内角半径 ≤ 0，环会退化成实心角块。
        /// 缓存键基于**钳后值**，且半径/厚度两维各自量化成整数对（不拼接进位）：钳后参数相同的调用共用
        /// 同一张贴图，也不存在「大厚度进位串进半径桶」取错贴图。
        /// </summary>
        public static Sprite HollowSprite(float radius = 4f, float thickness = 2f)
        {
            float r = Mathf.Max(1f, radius);
            float th = Mathf.Clamp(thickness, 1f, r);
            // 键必须在钳制【之后】用钳后值计算：(4,0)/(4,0.5)/(4,1) 钳后同为 th=1，共用一张图；
            // 旧式「半径*1000 + 厚度*100」拼接还会在 thickness ≥ 10 时进位串进半径桶
            // （(4,12) 与 (4.01,2) 撞同一键 → 拿到错误厚度的贴图）。两维整数对键从结构上排除串桶。
            var key = (Radius: Mathf.RoundToInt(r * 100f), Thickness: Mathf.RoundToInt(th * 100f));
            Sprite sprite;
            if (s_hollowSprites.TryGetValue(key, out sprite) && sprite != null) return sprite;

            int size = Mathf.Max(24, Mathf.CeilToInt(r * 2f + 8f));
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 与 RoundSprite 同口径的「到圆角矩形边缘的距离」：直边区域内部为 0，圆角处向外增长
                    float d = RoundCornerDistance(x, y, size, r);
                    float outer = Mathf.Clamp01(r - d + 0.5f);          // 实心外形
                    float inner = Mathf.Clamp01((r - th) - d + 0.5f);   // 向内收缩 th 后的实心形
                    float a = Mathf.Clamp01(outer - inner);             // 外形减内形 = th 像素宽的环
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            float border = Mathf.CeilToInt(r) + 1f;
            sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.name = "dd_hollow";
            s_hollowSprites[key] = sprite;
            return sprite;
        }

        // ---------- 流光光带贴图（护盾条内鎏金扫光） ----------

        /// <summary>光带贴图宽度（像素）：横向正好一个完整周期，uvRect 宽取 1 时视觉上一条光带横跨整条护盾条——端内验收微调项。</summary>
        private const int SheenTextureWidth = 128;

        /// <summary>
        /// 光带贴图高度（像素）：32。v3 起贴图带斜向（slope 沿 V 平移 U），只有 8 行时斜边会出明显阶梯，
        /// 32 行经 Bilinear 放大后阶梯消失；纵向仍只做管状高光衰减（V 不 tiling，无 V 接缝）——端内验收微调项。
        /// </summary>
        private const int SheenTextureHeight = 32;

        /// <summary>高光指数下钳：1 = 线性三角剖面（不再有凸包）；脏参数退化到此档，不会退化成常亮一片——端内验收微调项。</summary>
        private const float SheenMinBandExponent = 1f;

        /// <summary>高光指数上钳：超过 40 时 128px 宽度下亮带窄到不足 1 像素，只剩闪烁噪声。</summary>
        private const float SheenMaxBandExponent = 40f;

        /// <summary>
        /// 斜向系数钳位：单位是「V 从 0 到 1 时亮带在 U 上平移几个周期」，±2 已足够斜；
        /// 再大就会绕成两条以上亮带，失去「一道掠光」的卡面观感——端内验收微调项。
        /// </summary>
        private const float SheenMaxSlope = 2f;

        /// <summary>管状高光衰减指数 e：1 = 纯线性（1-|v-0.5|·2），1.5 让上下边缘更快压淡、中部更像玻璃管反光——端内验收微调项。</summary>
        private const float SheenPipeExponent = 1.5f;

        /// <summary>
        /// 流光贴图缓存：键是四个参数的量化整数元组（禁用「乘 1000 相加」式拼接——那套在参数 ≥10 时会串桶，HollowSprite 撞过同一个坑）。
        /// 每个参数组只生成一张 128×32 纹理，绝不每帧新建。
        /// </summary>
        private static readonly Dictionary<(int Lead, int Trail, int Streak, int Slope), Texture2D> s_sheenTextures =
            new Dictionary<(int Lead, int Trail, int Streak, int Slope), Texture2D>();

        /// <summary>
        /// 生成（或按参数取缓存）一张 128×32 白色斜向光带贴图，供护盾条流光层用 RawImage + uvRect 滚动。
        /// v3 起参数化到四个维度：三层（halo/mid/core）共用同一生成器，各自一组
        /// (leadExponent, trailExponent, streakAmount, slope)：
        ///   - **沿 U 是无缝周期光带**：t = Repeat(u - slope·v, 1)，band 只依赖 t 且在 t=0/t=1 同值
        ///     → uvRect.x 从 0.999 滚过 0 时不会出现断口/跳变（滚动无缝）；
        ///   - **斜向**：slope≠0 时同一列像素沿 V 平移 → 亮带是斜的（SSR 卡面那种斜掠光），而非竖直窄条；
        ///     V 不 tiling（uvRect 高恒 1、贴图 V 只有一张），故 V 方向不需要周期，斜切不会留 V 接缝；
        ///   - **非对称高光**：d = |Repeat(t+0.5,1) - 0.5|·2 是到峰值（t=0）的距离（0=峰值、1=最远），
        ///     峰值两侧各用一套指数：t &lt; 0.5 侧用 leadExponent、t ≥ 0.5 侧用 trailExponent；
        ///   - **哪边是「前缘」**：竖放血条是主流放方向（局部 +X = 屏幕上方，滚动符号 -1）→ 相位递减、
        ///     uvRect.x 递减 → 亮带特征朝局部 +X（屏幕上方）走 → **t 增大的一侧就是前方**，
        ///     即 t &lt; 0.5 那一侧 = 前缘 = leadExponent。横放血条（局部 +X 朝屏幕下方、符号 +1）取向相反，
        ///     一张贴图做不到两侧都是「前缘陡」，故按竖放主流向定（已定案：lead = 前方锐利光头、trail = 后方长拖尾，不再端内对调）；
        ///   - **叠加细流光条纹**：band × (1 + streakAmount·ripple)，ripple 是 7/13/23 三个**整数倍**频率的余弦叠加
        ///     —— 频率必须整数倍，否则 t=0 与 t=1 相位不同，接缝处会有一道明暗错位；
        ///   - **沿 V 是管状高光**：vProfile = pow(1 - |v-0.5|·2, e)，中间亮、上下边缘全透明
        ///     —— 顺带把矩形层在圆角处的直角溢出抹掉（四角恰好落在 v 边缘，alpha→0）；
        ///   - RGB 恒白、只有 alpha 曲线：最终色调由 RawImage.color 经 K() 给出，金色仍是 NativePalette.Gold 单源；
        ///   - wrapMode=Repeat（滚动无缝的前提）、Bilinear、无 mipmap；Apply(false, true) 上传后标记不可读，
        ///     省一份常驻 CPU 副本（本贴图生成后只给 GPU 采样，永不回读）。
        /// 缓存键在**钳制之后**用钳后值算（同 HollowSprite 教训）：脏参数先退到安全档，不会造出第二张错图。
        /// </summary>
        public static Texture2D SheenTexture(float leadExponent, float trailExponent, float streakAmount, float slope)
        {
            // 脏参数先退化：NaN/±∞ 当脏值处理，不进 pow（负底数配非整数指数会得 NaN，NaN 写进 alpha 就是一层无形）
            float lead = IsFiniteNumber(leadExponent)
                ? Mathf.Clamp(leadExponent, SheenMinBandExponent, SheenMaxBandExponent)
                : SheenMinBandExponent;
            float trail = IsFiniteNumber(trailExponent)
                ? Mathf.Clamp(trailExponent, SheenMinBandExponent, SheenMaxBandExponent)
                : SheenMinBandExponent;
            float streak = IsFiniteNumber(streakAmount) ? Mathf.Clamp01(streakAmount) : 0f;
            float skew = IsFiniteNumber(slope) ? Mathf.Clamp(slope, -SheenMaxSlope, SheenMaxSlope) : 0f;

            var key = (Lead: Mathf.RoundToInt(lead * 100f), Trail: Mathf.RoundToInt(trail * 100f),
                Streak: Mathf.RoundToInt(streak * 100f), Slope: Mathf.RoundToInt(skew * 100f));
            Texture2D cached;
            if (s_sheenTextures.TryGetValue(key, out cached) && cached != null) return cached;

            int w = SheenTextureWidth;
            int h = SheenTextureHeight;
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;

            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                // 像素中心归一化：v 落在 0 / 1 时恰好是贴图上下边缘，衰减到 0（无半像素偏移导致的边亮边暗）
                float v = (y + 0.5f) / h;
                float vProfile = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(v - 0.5f) * 2f), SheenPipeExponent);
                for (int x = 0; x < w; x++)
                {
                    // 像素中心取样 + Clamp01：浮点噪声不会把底数压成负数（负底数配非整数指数会得 NaN）
                    float u = (x + 0.5f) / w;
                    // 斜向：同一列像素沿 V 平移（slope 单位 = V 走完 0→1 时 U 平移几个周期）
                    float t = Mathf.Repeat(u - skew * v, 1f);
                    // 到峰值（t=0）的距离：0 = 峰值、1 = 最远；t=0 与 t=1 同值 → 沿 U 首尾无缝
                    float d = Mathf.Abs(Mathf.Repeat(t + 0.5f, 1f) - 0.5f) * 2f;
                    // 非对称：峰值两侧不同指数 → 一侧陡、一侧长拖尾（哪边是前缘见方法注释）
                    float p = (t < 0.5f) ? lead : trail;
                    float turn = 2f * Mathf.PI * t;
                    float band = Mathf.Pow(Mathf.Clamp01(1f - d), p);
                    float ripple = 0.5f * Mathf.Cos(7f * turn + 1.7f)
                                 + 0.35f * Mathf.Cos(13f * turn + 4.1f)
                                 + 0.15f * Mathf.Cos(23f * turn + 2.3f);
                    float streakGain = 1f + streak * ripple;
                    pixels[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(band * streakGain * vProfile));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            tex.name = "dd_sheen";
            s_sheenTextures[key] = tex;
            return tex;
        }

        /// <summary>有限值判定（NaN / ±∞ 一律视为脏参数，不进 Mathf.Pow，也不参与缓存键）。</summary>
        private static bool IsFiniteNumber(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>像素到圆角矩形边缘的距离：直边区域内部 0、圆角象限按圆心距增长（与 RoundSprite 同口径，保证两者的圆角形状一致）。</summary>
        private static float RoundCornerDistance(int x, int y, int size, float radius)
        {
            float dx = 0f, dy = 0f;
            if (x < radius) dx = radius - x;
            else if (x > size - 1 - radius) dx = x - (size - 1 - radius);
            if (y < radius) dy = radius - y;
            else if (y > size - 1 - radius) dy = y - (size - 1 - radius);
            if (dx <= 0f && dy <= 0f) return 0f;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        // ---------- 既有基础原语 ----------

        // 【口径定案 2026-12-08】Image / legacy Text / TMP 一律 `color = K(常量)`：K() 承担线性化，
        // 常量本值（Hex / DisplayHex 出口）就是目标上屏值。去掉 K 会整体过亮 ≈2.7×
        // （端内实测 #25292C → #6C7171 = encode(常量)）。反向锁见 UiRefreshSkinS3S4LockTests.ImagePaths_MustApplyK_LegacyTextToo。
        // img.color = K(c) 的上屏就是常量 c（旧「不得再走 K()」结论已被端内 dump 证伪，勿按它改回去）。
        // 相机 RT 清屏色例外：那里要的是透明/黑，直传 sRGB（不经 K）。
        public static Color K(Color c)
        {
            return new Color(
                Mathf.Pow(Mathf.Clamp01(c.r), 2.2f),
                Mathf.Pow(Mathf.Clamp01(c.g), 2.2f),
                Mathf.Pow(Mathf.Clamp01(c.b), 2.2f),
                c.a);
        }

        /// <summary>
        /// 只换 alpha 的浅拷贝（RGB 与线性口径不动）。
        /// 玻璃层单点工具：卡片/槽位/动作钮的 Frame 是「size+2 的整面 Image」，只靠四周 1px 外露成边，
        /// 所以边色一律经这里降到 NativePalette.GlassEdgeAlpha，否则满铺的金/黑底板会把木纹完全挡住。
        /// </summary>
        public static Color WithAlpha(Color c, float a)
        {
            return new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
        }

        // ---------- 参考图配色换算（上屏值 → 常量） ----------
        // 端内实测结论（2026-12-08，尘目检 + 像素采样）：K() 已经承担线性化，常量本值就是上屏值（1:1），
        // 既不需要也不允许再预反演：
        //   ① 未反演的 Hex() 常量上屏精确 —— Num #FFCE00 → 实测 #F8C924、FrameStrong #8C6422 → 混叠后精确；
        //   ② 反演过的常量上屏 = Pow(目标, 1/2.2)（明显偏亮）—— PanelDark 目标 #25292C → 实测 #6E7170、
        //      CardFill 目标 #171A1D → 实测 #5A5D5B、DimText 目标 #B4B4B4 → 实测 #DEE3E8。
        // 旧推理「采样值是上屏值 ⇒ 常量必须预反演」已作废：它假设 K() 之外还有一次 gamma，端内证伪。
        // 保留 Display/DisplayHex 两个入口：语义是「这里填的是上屏目标色」，实现恒等（只做 Clamp01）。

        /// <summary>把参考图「上屏目标色」（0..1）写成 DdUiKit 常量（K() 已线性化 ⇒ 恒等，不经 Pow）。</summary>
        private static Color Display(float r, float g, float b, float a = 1f)
        {
            return new Color(
                Mathf.Clamp01(r),
                Mathf.Clamp01(g),
                Mathf.Clamp01(b),
                a);
        }

        /// <summary>同 Display：#RRGGBB 上屏目标 hex 转常量（恒等口径，参考图采样单源入口）。</summary>
        private static Color DisplayHex(string hex, float a = 1f)
        {
            int r = Convert.ToInt32(hex.Substring(1, 2), 16);
            int g = Convert.ToInt32(hex.Substring(3, 2), 16);
            int b = Convert.ToInt32(hex.Substring(5, 2), 16);
            return Display(r / 255f, g / 255f, b / 255f, a);
        }

        /// <summary>
        /// B31 换肤：成长路线风格「目标上屏 sRGB hex」→ 预补偿输入值（逐通道 t^(1/2.2)、alpha 不变）。
        /// 与 GrowthRoutePanel.Comp 同口径：K(Reskin(hex)) 的上屏值 == hex 目标 sRGB。
        /// </summary>
        private static Color Reskin(string hex, float a = 1f)
        {
            Color t = DisplayHex(hex, a);
            return new Color(
                Mathf.Pow(Mathf.Clamp01(t.r), 1f / 2.2f),
                Mathf.Pow(Mathf.Clamp01(t.g), 1f / 2.2f),
                Mathf.Pow(Mathf.Clamp01(t.b), 1f / 2.2f),
                t.a);
        }

        /// <summary>
        /// Color → 富文本 #RRGGBB 标签色（rich text 不走 K 线性转换，直接取 sRGB 十六进制）。
        /// B31 起：调色板常量（Reskin 预补偿值）要先经 K() 折回上屏 sRGB，富文本色才与同色 Image/Text 一致。
        /// </summary>
        public static string HexTag(Color c)
        {
            Color v = K(c);
            return "#" + ByteHex(v.r) + ByteHex(v.g) + ByteHex(v.b);
        }

        private static string ByteHex(float v)
        {
            int b = (int)Math.Round(Mathf.Clamp01(v) * 255f);
            return b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static RectTransform NewRect(Transform parent, string name, Vector2 anchor, Vector2 pivot)
        {
            return NewRect(parent, name, anchor, anchor, pivot);
        }

        public static RectTransform NewRect(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            return rt;
        }

        public static Outline AddOutline(Text t, float alpha = 0.7f)
        {
            if (t == null) return null;
            var o = t.gameObject.AddComponent<Outline>();
            o.effectColor = K(new Color(0f, 0f, 0f, alpha));
            o.effectDistance = new Vector2(1f, -1f);
            return o;
        }

        public static Text NewText(
            Transform parent,
            string name,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.UpperLeft,
            HorizontalWrapMode hWrap = HorizontalWrapMode.Wrap,
            VerticalWrapMode vWrap = VerticalWrapMode.Overflow,
            bool raycastTarget = false,
            Font font = null)
        {
            var rt = NewRect(parent, name, anchor, pivot);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var t = rt.gameObject.AddComponent<Text>();
            t.font = font != null ? font : GetFont();
            t.fontSize = fontSize;
            t.color = K(color);
            t.alignment = alignment;
            t.horizontalOverflow = hWrap;
            t.verticalOverflow = vWrap;
            t.raycastTarget = raycastTarget;
            return t;
        }

        public static Text NewTopLeftText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.UpperLeft,
            bool outline = false,
            float outlineAlpha = 0.7f)
        {
            var t = NewText(
                parent,
                name,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(pos.x, -pos.y),
                size,
                fontSize,
                color,
                alignment,
                HorizontalWrapMode.Wrap,
                VerticalWrapMode.Overflow,
                false);
            if (outline) AddOutline(t, outlineAlpha);
            return t;
        }

        public static Text NewCenteredText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            bool outline = true,
            float outlineAlpha = 0.65f)
        {
            var t = NewText(
                parent,
                name,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                pos,
                size,
                fontSize,
                color,
                TextAnchor.MiddleCenter,
                HorizontalWrapMode.Wrap,
                VerticalWrapMode.Overflow,
                false);
            if (outline) AddOutline(t, outlineAlpha);
            return t;
        }

        public static Text NewBottomLeftText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize)
        {
            return NewText(
                parent,
                name,
                new Vector2(0f, 0f),
                new Vector2(0f, 0f),
                pos,
                size,
                fontSize,
                Color.white,
                TextAnchor.LowerLeft,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
        }

        public static Image NewImage(
            Transform parent,
            string name,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Color color,
            Sprite sprite = null,
            Image.Type imageType = Image.Type.Sliced,
            bool raycastTarget = false)
        {
            var rt = NewRect(parent, name, anchor, pivot);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var img = rt.gameObject.AddComponent<Image>();
            img.color = K(color);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = imageType;
            }
            img.raycastTarget = raycastTarget;
            return img;
        }

        /// <summary>
        /// 创建空心金框 Image（中心透明 + thickness 像素实心框，颜色过 K() 与全仓口径一致）：
        /// 贴图走 HollowSprite(radius, thickness) 九宫格，type=Sliced，任意拉伸不变形。
        /// anchorMin/anchorMax 可不同（如 (0,0)/(1,1) 跟随父容器宽度拉伸，盾条随盾量伸缩即靠此实现）。
        /// </summary>
        public static Image NewHollowImage(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Color color,
            float cornerRadius,
            float thickness,
            bool raycastTarget = false)
        {
            var rt = NewRect(parent, name, anchorMin, anchorMax, pivot);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = HollowSprite(cornerRadius, thickness);
            img.type = Image.Type.Sliced;
            img.color = K(color);
            img.raycastTarget = raycastTarget;
            return img;
        }

        public static Image NewTopLeftImage(Transform parent, string name, Vector2 pos, Vector2 size, Color color, bool raycastTarget = false)
        {
            return NewImage(
                parent,
                name,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(pos.x, -pos.y),
                size,
                color,
                RoundSprite(),
                Image.Type.Sliced,
                raycastTarget);
        }

        public static Image NewCenteredImage(Transform parent, string name, Vector2 pos, Vector2 size, Color color, bool raycastTarget = true)
        {
            return NewImage(
                parent,
                name,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                pos,
                size,
                color,
                RoundSprite(),
                Image.Type.Sliced,
                raycastTarget);
        }

        public static Image NewBottomLeftImage(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
        {
            return NewImage(
                parent,
                name,
                new Vector2(0f, 0f),
                new Vector2(0f, 0f),
                pos,
                size,
                color,
                null,
                Image.Type.Simple,
                false);
        }

        /// <summary>
        /// 创建 RawImage（供渲染纹理预览等直接贴图场景，如角色 3D 预览 RenderTexture）。
        /// 颜色经 K() 转线性与全仓 Image 口径一致；默认不拦截射线（预览区域点击应落到底板）。
        /// </summary>
        public static RawImage NewRawImage(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 pos,
            Vector2 size,
            Color color,
            bool raycastTarget = false)
        {
            var rt = NewRect(parent, name, anchorMin, anchorMax, pivot);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = rt.gameObject.AddComponent<RawImage>();
            img.color = K(color);
            img.raycastTarget = raycastTarget;
            return img;
        }

        // ---------- 暗底金边圆角面板（Backdrop / Border / Panel 工厂） ----------

        /// <summary>
        /// 创建铺满父画布的全屏遮罩 Image（阻断点击穿透并压暗背景）。父节点应为画布根（ScreenSpaceOverlay）。
        /// </summary>
        public static Image NewBackdrop(Transform parent, string name, Color color, bool raycastTarget = true)
        {
            var rt = NewRect(parent, name, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f));
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = rt.gameObject.AddComponent<Image>();
            img.color = K(color);
            img.raycastTarget = raycastTarget;
            return img;
        }

        /// <summary>
        /// 创建居中锚点的圆角金边 Image 边框（九宫格 RoundSprite 拉伸，可配置圆角半径）。
        /// 注意：UGUI 按兄弟顺序从先到后绘制，边框需在背景之前创建（或 SetAsFirstSibling）才能露出边缘。
        /// </summary>
        public static Image NewBorder(Transform parent, string name, Vector2 anchoredPos, Vector2 size, float cornerRadius, Color color, bool raycastTarget = false)
        {
            return NewImage(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), anchoredPos, size, color,
                RoundSprite(cornerRadius), Image.Type.Sliced, raycastTarget);
        }

        /// <summary>
        /// 创建暗底金边圆角面板容器（自定义锚点/轴心）。容器下含两个子节点：
        /// 「Border」（金色圆角边框，尺寸为 size + 2×borderThickness，先绘制）与
        /// 「Bg」（深色圆角底，尺寸 size，后绘制并拦截射线）。返回容器 RectTransform 供继续挂内容。
        /// </summary>
        public static RectTransform NewPanel(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            float cornerRadius = 5f,
            float borderThickness = 4f)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            var border = NewBorder(root, "Border", Vector2.zero,
                new Vector2(size.x + borderThickness * 2f, size.y + borderThickness * 2f), cornerRadius, PanelGold);
            border.transform.SetAsFirstSibling();

            NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size, PanelDark,
                RoundSprite(cornerRadius), Image.Type.Sliced, true);
            return root;
        }

        /// <summary>创建屏幕居中（锚点/轴心 0.5）的暗底金边圆角面板容器，结构见 NewPanel。</summary>
        public static RectTransform NewCenteredPanel(Transform parent, string name, Vector2 size, float cornerRadius = 5f, float borderThickness = 4f)
        {
            return NewPanel(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, size, cornerRadius, borderThickness);
        }

        /// <summary>
        /// 居中木纹面板（r23 新皮肤口径）：几何与 <see cref="NewCenteredPanel"/> 逐字相同，
        /// 只把底换成「原版木纹贴图 + litpanel（跟随昼夜）」，缺贴图回落 PanelDark；边框走金框档（FrameHi × GlassEdgeAlpha）。
        /// </summary>
        public static RectTransform NewWoodCenteredPanel(Transform parent, string name, Vector2 size, float cornerRadius = 5f, float borderThickness = 4f)
        {
            return NewWoodPanel(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, size, cornerRadius, borderThickness);
        }

        /// <summary>木纹面板（自定义锚点版），子节点名与 <see cref="NewPanel"/> 一致（Border/Bg），调用方改色逻辑无需改。</summary>
        public static RectTransform NewWoodPanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPos, Vector2 size, float cornerRadius = 5f, float borderThickness = 4f)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            // r38（尘 2026-12-11 拍板）：**独立面板边框 α = 0（颜色完全透明，节点/几何/射线全部保留）**。
            // 历史：r35-A 把它从 4px 亮橙底板收成 1px FrameStrong 环，端内仍是「一圈不透明橙框」被尘否决；
            // r38 直接归零：Border 节点照旧建在 Bg 之前（选中/特效逻辑仍按名字找得到），只是 α=0 看不见。
            // 角色面板（NativePlate）不在此列，保持原样。
            // B32（逐面板换肤第二轮）：面板底由「原版木纹贴图」改为**平涂 wood (185,160,119)** + **woodDk (107,86,56) 外框边**。
            // 原因：木纹贴图上屏 ≈(165,107,67)，tokens §5 的对比度数字（ink on wood 5.37:1）全建立在平涂 wood 上；
            // 木纹底上金字只有 2.9:1、白字 3.4:1（B31 报告 §6）。平涂后与成长路线 GrowthRoutePanel.PaintPanelSkin
            // 的观感一致（成长路线自己还会再 PaintPanelSkin 一遍：同色覆盖、像素不变）。
            // 不接 litpanel（独立画布光照弱 ⇒ 整页发黑，r38 口径保留）；也不再取 PanelSprite 木纹贴图。
            var border = NewBorder(root, "Border", Vector2.zero,
                new Vector2(size.x + 6f, size.y + 6f), cornerRadius,
                UiReskin.WoodDk);
            border.transform.SetAsFirstSibling();

            NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                UiReskin.Wood, RoundSprite(cornerRadius), Image.Type.Sliced, true);
            return root;
        }

        /// <summary>
        /// 玻璃卡片（r23）：签名与 <see cref="NewPanel"/> 一致，子节点同名（Border/Bg）以便选特效继续改色。
        /// Border = 真 1px 空心环（FrameHi × GlassEdgeAlpha），Bg = CardGlassFill 圆角面。
        /// </summary>
        public static RectTransform NewGlassPanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPos, Vector2 size, float cornerRadius = 5f, float borderThickness = 4f)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            var border = NewImage(root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f),
                WithAlpha(NativePalette.FrameHi, NativePalette.GlassEdgeAlpha),
                HollowSprite(cornerRadius > 0f ? cornerRadius : 3f, 1f), Image.Type.Sliced, false);
            border.transform.SetAsFirstSibling();

            NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                NativePalette.CardGlassFill, RoundSprite(cornerRadius > 0f ? cornerRadius : 3f), Image.Type.Sliced, false);
            return root;
        }

        // ============================================================================================
        // M4 工单 04 切片 A：原生视觉原语（原版 TMP 字体克隆 + 原版 Sprite 提取缓存 + 石质面板/页签/分隔线）。
        // 字体走 S1 雅黑链（GetTmpFont：新建 DynamicOS 雅黑 → NotoSansSC 共享资产 → TMP_Settings 默认 → 旧 NewText），
        // 贴图走 S2 实捕获候选链（PanelSprite / CardSprite，全缺回落 RoundSprite），
        // 且绝不删除 NewText / NewButton / NewRect 等旧 API（HUD、觉醒祭坛、Popup 仍在用）。
        // ============================================================================================

        /// <summary>
        /// 原生面板配色（对齐参考图采样上屏值）。
        /// 常量即上屏 sRGB：K() 已承担线性化，DisplayHex 是恒等口径，**禁止再预反演**
        /// （端内实测预反演会让上屏变成 Pow(目标, 1/2.2) 明显偏亮，见 Display() 头注）。
        /// 赋给 Image.color / Text.color / TMP_Text.color 前仍统一经 K() 转线性（单点不动）；
        /// UGUI ColorBlock（Button ColorTint）直接用常量，不走 K。
        /// </summary>
        public static class NativePaletteLegacy
        {
            // ---------- 玻璃层不透明度（尘 2026-12-08 四次口径：控件 50% 透明，木纹与昼夜色必须透上来；三次口径的 70% 仍偏透） ----------
            // 底与边分成两档而不是同档，是端内实测结论：底/边同为 0.2 时卡片与槽位的轮廓彻底消失
            // （木纹把 1px 边吞掉），故边框比底实一档，只保轮廓不保面积。
            // 这两个常量是**唯一 α 源**：玻璃底/边不许再写裸小数（改口径只改这里两处）。
            /// <summary>玻璃底不透明度（0.5 = 50% 透明；木纹仍透出，同时块与块之间更“实”）。</summary>
            public const float GlassAlpha = 0.50f;

            /// <summary>玻璃边框不透明度（边框单独加实：0.5 底 + 0.80 边，轮廓靠边框而不靠底色）。</summary>
            public const float GlassEdgeAlpha = 0.80f;

            // r37（尘拍板终局口径）：**面板底 = 原版木纹 + litpanel（跟随昼夜，夜晚自然变黑）⇒ 文字整族回到白色系**。
            // r35 那次「整族翻深」是绑在「面板底固定浅色 + 提亮罩」上的，面板底已回退（见 NewWoodPanel/NativePlate），
            // 深色字在夜里变黑的木纹上必然消失 ⇒ 这一族常量同步回到亮色档（禁再翻深，禁再引入第二套口径）。
            // 对照组实测见 .scratch/ui-refresh/r37 留档：白天暖黄木纹 / 夜里灰木纹上，白色系都 ≥4.5:1。
            public static readonly Color Num = Hex("#FFCE00");      // 数值：亮金（原 r35 前口径）
            public static readonly Color Accent = Hex("#FFD98C");   // 标题/真身/强调：亮金（尘 2026-12-10 指定色）
            public static readonly Color Label = DisplayHex("#F7B158"); // 标签：亮橙金
            // 页签字：木纹底上是浅米灰，选中态是暖白（选中底见 TabGlassActive 的深琥珀金，两者对比 ≥4.5:1）
            public static readonly Color TabIdleText = Hex("#D1C7B2");
            public static readonly Color TabActiveText = Hex("#FFF3D6");
            public static readonly Color ModeIdleText = DisplayHex("#EE9643");
            public static readonly Color ModeActiveText = DisplayHex("#F3993A");
            public static readonly Color PlateTop = Hex("#1B1F22");
            public static readonly Color PlateBot = Hex("#101315");
            public static readonly Color PanelTop = Hex("#2E3538");
            public static readonly Color PanelBot = Hex("#23282B");
            public static readonly Color FrameStrong = Hex("#8C6422");
            public static readonly Color FrameHi = Hex("#E39E53");
            public static readonly Color FrameWeak = Hex("#6B5A32");
            public static readonly Color ModeActiveBg = DisplayHex("#383119");
            public static readonly Color ModeIdleBg = DisplayHex("#383E43");
            public static readonly Color TabActiveBg = DisplayHex("#463A1D");
            public static readonly Color TabIdleBg = DisplayHex("#464D53");

            // 页签语义（参考图，重要）：激活比未激活**更暗更饱和**（L 30.0%→19.4%，S 8.5%→41.4%），
            // 两态靠色相+饱和度区分，不靠提亮；旧口径「选中满白 / 未选中压暗」把冷暖两态对调了。
            // 页签底由 Image.color 单点承载（未激活 TabIdleBg #464D53 冷灰 / 激活 TabActiveBg #463A1D 暖棕金），
            // 不再叠 button_tab 贴图 tint（贴图 × K(tint) × ColorBlock 三次乘算，两态上屏只差 1~9/255）。
            public static readonly Color White = Hex("#FFFFFF");
            /// <summary>次要文字（注释/说明列/空行）：浅灰 #D8D8D8（尘 2026-12-10 指定；木纹底上昼夜两档都清晰）。</summary>
            public static readonly Color DimText = DisplayHex("#D8D8D8");

            // ---------- 棕铜面板工厂（原版木纹贴图叠半透明棕铜，取代近黑纯色平涂；M6-01） ----------
            public static readonly Color Bronze = Hex("#5E4A2C");      // 内层面板/卡片棕铜底
            public static readonly Color BronzeHi = Hex("#7A6040");    // 卡片顶部高光棕铜
            public static readonly Color BronzeSlot = Hex("#44351E");  // 槽底棕铜压暗
            public static readonly Color BronzeTrack = DisplayHex("#281A10"); // 滚动轨道近黑棕（参考图实测 #281A10）

            // ---------- 页签/大钮 1px 金框档（参考图边框是纯色单线；页签 #AD841E/#AD6707，大钮 #825B1A/#824A06） ----------
            // RGB 不变（上屏值锁仍成立），α 用 GlassEdgeAlpha（0.80）：页签字底保持 50% 透明，轮廓全靠边框，
            // 金框若不一起降档会变成一块满铺金板（FrameOuter 是 size+2 的整面 Image，只靠 1px 外露成边）。
            public static readonly Color TabIdleFrame = DisplayHex("#AD841E", GlassEdgeAlpha);
            public static readonly Color TabActiveFrame = DisplayHex("#AD6707", GlassEdgeAlpha);
            public static readonly Color ModeIdleFrame = DisplayHex("#825B1A", GlassEdgeAlpha);
            public static readonly Color ModeActiveFrame = DisplayHex("#824A06", GlassEdgeAlpha);

            // ---------- 尘 2026-12-08 口径：半透明「玻璃」层（压在木纹大底上；页面大底由宿主统一承担） ----------
            /// <summary>槽位底：近黑深灰 + 50% 透明（透出背后木纹）+ 半透明暗边；空槽无金框。</summary>
            public static readonly Color SlotGlassFill = new Color(0.10f, 0.10f, 0.11f, GlassAlpha);

            /// <summary>槽位边：近黑半透明（低档轮廓），选中态经 SetFrame(FrameHi) 换金框且同样降档。</summary>
            public static readonly Color SlotShadowEdge = new Color(0.06f, 0.06f, 0.06f, GlassEdgeAlpha);

            /// <summary>卡片底：半透明灰 50%（属性/技能页卡片；子页不再自建整页背景）。</summary>
            public static readonly Color CardGlassFill = new Color(0.13f, 0.13f, 0.14f, GlassAlpha);

            /// <summary>
            /// 滚动区底的固定不透明度（**刻意不引用 GlassAlpha**）：技能页/属性页是信息密集区，
            /// 列表底必须稳定——全局玻璃 α 一变列表就跟着飘（r22 实机投诉根因）。
            /// r37：仍固定不跟昼夜，但底色由「浅灰米」改成半透深色（白字系口径，见 ScrollGlassFill）。
            /// </summary>
            public const float ScrollListAlpha = 0.78f;

            /// <summary>
            /// **标准列表底（全仓统一配方）**：所有「带背景的列表 / 内置区」一律用它——
            /// 半透深棕黑、α 见 ScrollListAlpha（固定不随 GlassAlpha/昼夜漂），文字配白色系
            /// （BodyText 白 / DimText 浅灰 / Accent 亮金 / PassiveText 亮蓝）。
            /// r37（尘拍板「文字全部白色系」）：原 r25 的浅灰米 (0.66,0.62,0.56) 是配深墨字用的；
            /// 面板底回到「原版木纹 + litpanel（夜里变黑）」后白字系回位，浅灰米上白字只有 ≈2.5:1，
            /// 故整块翻深：白天木纹上白字 ≈8:1、夜里 ≈12:1，且木纹仍从 78% 底下隐约透出（不是纯黑洞）。
            /// </summary>
            public static readonly Color ScrollGlassFill = new Color(0.10f, 0.09f, 0.08f, ScrollListAlpha);

            /// <summary>
            /// r38：**独立面板（NewWoodPanel / NewWoodCenteredPanel 及其调用方）滚动区底**——
            /// 木纹原样透出的极轻暖暗色（尘 2026-12-11 拍板：滚动框内部要透出木纹颜色，不要全黑）。
            /// 与 ScrollGlassFill（角色面板技能页/属性页的深色标准列表底）是两个报口：
            /// 后者落在 NativePlate 的 litpanel 木纹上且角色面板用户已确认没问题，不得随本批改动。
            /// 上屏量级：木纹 L≈114 上 α0.22 近黑 ⇒ L≈100，仍是木色，白字对比 ≈4.5:1。
            /// </summary>
            public static readonly Color ScrollWoodFill = new Color(0.06f, 0.05f, 0.04f, 0.22f);

            /// <summary>r38：独立面板外框（Border/Frame 两类节点）不透明度——尘拍板「边缘完全透明」。</summary>
            public const float IndependentPanelEdgeAlpha = 0f;

            /// <summary>r38：全透明色（边框/描边归零用；节点与几何仍保留，不得删节点）。</summary>
            public static readonly Color EdgeClear = new Color(0f, 0f, 0f, 0f);

            /// <summary>卡片边：近黑半透明（低档轮廓）。</summary>
            public static readonly Color CardGlassEdge = new Color(0.05f, 0.05f, 0.06f, GlassEdgeAlpha);

            /// <summary>页签/模式钮 未激活：中性深灰 50% 透明（上屏呈「木纹 + 淡灰」）。</summary>
            public static readonly Color TabGlassIdle = new Color(0.16f, 0.16f, 0.17f, GlassAlpha);

            /// <summary>页签/模式钮 激活：**深琥珀金**（r37 端内实测：原 (1,0.72,0.15)α0.5 上屏是一块亮黄，
            /// 白字压上去只有 ≈2:1；本例白字 ≥4.5:1，同时仍是「暖金」而不是未激活的冷灰）。</summary>
            public static readonly Color TabGlassActive = new Color(0.55f, 0.35f, 0.06f, 0.92f);

            /// <summary>页签 未激活字：暖灰白（深灰玻璃底上清晰）。</summary>
            public static readonly Color TabGlassIdleText = new Color(0.91f, 0.87f, 0.78f, 1f);

            /// <summary>页签 激活字：暖白近白（压得住深琥珀金底）。</summary>
            public static readonly Color TabGlassActiveText = new Color(1f, 0.96f, 0.85f, 1f);

            // ---------- 深墨常量（r37 起**不再用于木纹面板**：木纹底随昼夜变，深墨夜里必然消失） ----------
            // 常量保留（可能还有专门的浅色纸面场景），但任何落在木纹/玻璃/槽位底上的字一律用上面那族白色系。
            /// <summary>主墨（仅浅色纸面场景；木纹面板禁用）。</summary>
            public static readonly Color InkText = DisplayHex("#2A2118");

            /// <summary>次墨（次要说明列、空行）：比主墨浅一档但仍≥3:1。</summary>
            public static readonly Color InkDim = DisplayHex("#4A3E33");

            /// <summary>深金（浅底上的数值/真身行，替代 Accent；保留金色语义）。</summary>
            public static readonly Color InkGold = DisplayHex("#4A3005");

            /// <summary>深蓝墨（浅底上的被动行，替代 PassiveText；保留主动/被动色相区分）。</summary>
            public static readonly Color InkBlue = DisplayHex("#1E2A38");

            // ---------- 中灰底专用亮字（属性明细区底实测 #79705F，提亮而非压黑） ----------
            // 注：该区不是浅米色底，压深墨会把三列拉到 2.1~3.2；故名字列保持 White（4.89:1），
            // 备注/数值两列提亮到达标：底 #79705F 上 #B4B4B4=2.36、#FFB75B=2.83，提亮后见下。
            /// <summary>浅底上的错误红（替代 WarnText/WarnRed；底 #A59A8B 时 WCAG≈4.5:1）。</summary>
            public static readonly Color InkRed = DisplayHex("#6E1414");

            /// <summary>浅底上的成功绿（替代 Good；同底 WCAG≈4.4:1）。</summary>
            public static readonly Color InkGood = DisplayHex("#18401C");

            /// <summary>属性明细备注列（底 #79705F 时 WCAG≈4.37:1）。</summary>
            public static readonly Color DetailNoteText = DisplayHex("#F5F2EB");

            /// <summary>属性明细数值列（底 #79705F 时 WCAG≈4.54:1；略带金色，与备注列区分）。</summary>
            public static readonly Color DetailValueText = DisplayHex("#FFF6E0");

            // ---------- 纯色卡片/槽位底（参考图：卡片 #171A1D 无边框无高光；面板内槽位 #282E31 无金边） ----------
            public static readonly Color CardFill = DisplayHex("#171A1D");
            public static readonly Color CardFrame = DisplayHex("#1D2124");
            public static readonly Color SlotFill = DisplayHex("#282E31");
            public static readonly Color SlotFrame = DisplayHex("#323A3D");

            /// <summary>浅木色 #A08C74（r38 起重新作为**独立面板**的首选回落色：贴图缓存空时用它，绝不回 FallbackWoodDark）。</summary>
            public static readonly Color FallbackWood = DisplayHex("#A08C74");

            /// <summary>暖暗木（仅供角色面板 NativePlate 使用；r38 独立面板禁用，它是「整页发黑」主因之一）。</summary>
            public static readonly Color FallbackWoodDark = DisplayHex("#5A452F");

            // ---------- 文本/状态色（收口自 StatsView/BoneView/AppearanceView 三份重复常量，单一真源） ----------
            public static readonly Color Gold = new Color(0.95f, 0.83f, 0.52f, 1f);
            public static readonly Color Dim = new Color(0.62f, 0.66f, 0.70f, 1f);
            /// <summary>正文：白 #F2F2F2（尘 2026-12-10 指定：白天暖黄木纹与夜里灰木纹上都清晰）。</summary>
            public static readonly Color BodyText = new Color(0.949f, 0.949f, 0.949f, 1f);
            /// <summary>被动行：亮蓝（与主动/金色数值在色相上区分）。</summary>
            public static readonly Color PassiveText = new Color(0.61f, 0.78f, 1f, 1f);
            /// <summary>主动技行：亮米金（比正文暖一档，仍属亮色系）。</summary>
            public static readonly Color ActiveText = new Color(0.96f, 0.90f, 0.74f, 1f);
            public static readonly Color Good = new Color(0.72f, 0.92f, 0.72f, 1f);
            public static readonly Color WarnText = new Color(0.96f, 0.58f, 0.58f, 1f);
            public static readonly Color WarnRed = Hex("#FFA8A8");   // 校验红（红闸/超预算提示；富文本走 HexTag，单一真源；M8-20 提亮对比）
            public static readonly Color FuseBtnBg = new Color(0.20f, 0.34f, 0.24f, GlassAlpha);
            // 剥离钮：r37 回退深冷灰（浅色档是 r35 配浅底用的；木纹+光照底上白字压不住浅色钮）
            public static readonly Color StripBtnBg = new Color(0.18f, 0.21f, 0.24f, GlassAlpha);
            public static readonly Color LockBtnBg = new Color(0.26f, 0.16f, 0.16f, GlassAlpha);
            public static readonly Color LockFrameColor = new Color(0.66f, 0.34f, 0.34f, 1f);
            public static readonly Color DisabledBg = new Color(0.11f, 0.12f, 0.14f, GlassAlpha);
            // r37：禁用字回亮灰（白字系口径；深灰在夜木纹上彻底看不见）
            public static readonly Color DisabledText = new Color(0.56f, 0.55f, 0.50f, 0.85f);
            // 槽底四态：一律与玻璃层同档 50% 透明（尘 2026-12-08 三次口径）。
            // 历史注：旧口径要求不透明（α 0.88~0.98 时会把槽位背后那层金 tint 贴图抬上来）；
            // 现在面板大底已换成原版木纹 + litpanel（跟随昼夜），透上来正是想要的底色，旧结论不再适用。
            public static readonly Color ActiveSlotBg = new Color(0.14f, 0.16f, 0.18f, GlassAlpha);
            public static readonly Color EmptySlotBg = new Color(0.09f, 0.10f, 0.12f, GlassAlpha);
            public static readonly Color SelectedSlotBg = new Color(0.28f, 0.22f, 0.10f, GlassAlpha);
            public static readonly Color DragSlotBg = new Color(0.36f, 0.27f, 0.10f, GlassAlpha);

            // ---------- HUD 六格快捷栏配色（M6-11，收口自 HudQuickbarView 原字面量，单格半透明底/金边/快捷键/数量） ----------
            public static readonly Color HudSlotBg = new Color(0.08f, 0.09f, 0.11f, HudQuickbarRules.BackgroundAlpha);
            public static readonly Color HudSlotBorder = new Color(0.92f, 0.82f, 0.55f, 0.30f);
            public static readonly Color HudKey = new Color(0.85f, 0.81f, 0.70f, 0.92f);
            public static readonly Color HudCount = new Color(1f, 0.92f, 0.55f, 0.95f);

            private static Color Hex(string hex)
            {
                int r = Convert.ToInt32(hex.Substring(1, 2), 16);
                int g = Convert.ToInt32(hex.Substring(3, 2), 16);
                int b = Convert.ToInt32(hex.Substring(5, 2), 16);
                return new Color(r / 255f, g / 255f, b / 255f, 1f);
            }
        }

        /// <summary>
        /// B31 全局换肤调色板（成长路线风格，样图真源 .scratch/mp-ui-reskin/mockups/mockup-style-tokens.md）。
        /// 口径：每个常量 = Reskin("#RRGGBB", a)（Comp 预补偿）⇒ K(常量) 上屏 == tokens 表里的目标 sRGB。
        /// 角色界面（CraftingTab*）与 HUD / 成长路线 / 升级特效不读本类，它们读 NativePaletteLegacy（原值冻结）。
        /// </summary>
        public static class NativePalette
        {
            /// <summary>玻璃底不透明度（口径不变，沿用 Legacy）。</summary>
            public const float GlassAlpha = 0.50f;

            /// <summary>玻璃边框不透明度（口径不变，沿用 Legacy）。</summary>
            public const float GlassEdgeAlpha = 0.80f;

            // ---------- 字 / 强调（深底档：tokens §1.2） ----------
            public static readonly Color Num = Reskin("#F0D080");        // gold：数值金
            public static readonly Color Accent = Reskin("#F0D080");     // gold：标题/强调
            public static readonly Color Label = Reskin("#F0D080");      // gold：标签/小标题
            public static readonly Color TabIdleText = Reskin("#D0C2A8");  // subWarm
            public static readonly Color TabActiveText = Reskin("#EBE1CD"); // white
            public static readonly Color ModeIdleText = Reskin("#F0D080");
            public static readonly Color ModeActiveText = Reskin("#EBE1CD");
            public static readonly Color PlateTop = Reskin("#3A2E20");   // searchBg
            public static readonly Color PlateBot = Reskin("#342A1E");   // listBg
            public static readonly Color PanelTop = Reskin("#4A3B28");   // card
            public static readonly Color PanelBot = Reskin("#342A1E");   // listBg
            public static readonly Color FrameStrong = Reskin("#6B5638");  // woodDk：分隔线/外框描边
            public static readonly Color FrameHi = Reskin("#C9A55A");    // cardBd：金边/高亮
            public static readonly Color FrameWeak = Reskin("#766448");  // clearBd：弱边
            public static readonly Color ModeActiveBg = Reskin("#8C5222"); // btnPri
            public static readonly Color ModeIdleBg = Reskin("#5C4A32");   // btnDark
            public static readonly Color TabActiveBg = Reskin("#8C5222");  // btnPri
            public static readonly Color TabIdleBg = Reskin("#5C4A32");    // btnDark

            /// <summary>纯白（贴图 tint / ColorBlock 乘色中性值；不参与换肤，改它会把整张木纹压暗）。</summary>
            public static readonly Color White = Hex("#FFFFFF");

            /// <summary>次要文字（tokens subWarm）。</summary>
            public static readonly Color DimText = Reskin("#D0C2A8");

            // ---------- 棕铜面板工厂底座（B31 起按 tokens 深盒档） ----------
            public static readonly Color Bronze = Reskin("#382D1F");      // chipBg
            public static readonly Color BronzeHi = Reskin("#AA9469");    // goldDim
            public static readonly Color BronzeSlot = Reskin("#463A2A");  // tierColl
            public static readonly Color BronzeTrack = Reskin("#342A1E"); // listBg：滚动轨道

            // ---------- 页签/大钮 1px 边框档（tokens §3：激活金 / 未激活暗金） ----------
            public static readonly Color TabIdleFrame = Reskin("#AA9469", GlassEdgeAlpha);
            public static readonly Color TabActiveFrame = Reskin("#F0D080", GlassEdgeAlpha);
            public static readonly Color ModeIdleFrame = Reskin("#AA9469", GlassEdgeAlpha);
            public static readonly Color ModeActiveFrame = Reskin("#F0D080", GlassEdgeAlpha);

            // ---------- 玻璃层（tokens §1.1 深面：slotBgLt / card / listBg / chipBg） ----------
            public static readonly Color SlotGlassFill = Reskin("#AC9670", GlassAlpha);
            public static readonly Color SlotShadowEdge = Reskin("#6B5638", GlassEdgeAlpha);
            public static readonly Color CardGlassFill = Reskin("#4A3B28", GlassAlpha);
            public const float ScrollListAlpha = 0.78f;
            public static readonly Color ScrollGlassFill = Reskin("#342A1E", ScrollListAlpha);
            public static readonly Color ScrollWoodFill = Reskin("#342A1E", ScrollListAlpha);
            public const float IndependentPanelEdgeAlpha = 0f;
            public static readonly Color EdgeClear = new Color(0f, 0f, 0f, 0f);
            public static readonly Color CardGlassEdge = Reskin("#766448", GlassEdgeAlpha);
            /// <summary>页签/次按钮 未激活底：btnDark(92,74,50)。</summary>
            public static readonly Color TabGlassIdle = Reskin("#5C4A32", 0.92f);
            /// <summary>页签激活底/主按钮底：btnPri(140,82,34)（白字 4.84:1，tokens §5.2 压档）。</summary>
            public static readonly Color TabGlassActive = Reskin("#8C5222", 0.92f);
            /// <summary>未激活页签/次按钮字：gold(240,208,128)（5.66:1 on btnDark）。</summary>
            public static readonly Color TabGlassIdleText = Reskin("#F0D080");
            /// <summary>激活页签/主按钮字：white(235,225,205)。</summary>
            public static readonly Color TabGlassActiveText = Reskin("#EBE1CD");

            // ---------- 深墨常量（浅底用；B31 未改动，当前无消费点） ----------
            public static readonly Color InkText = DisplayHex("#2A2118");
            public static readonly Color InkDim = DisplayHex("#4A3E33");
            public static readonly Color InkGold = DisplayHex("#4A3005");
            public static readonly Color InkBlue = DisplayHex("#1E2A38");
            public static readonly Color InkRed = DisplayHex("#6E1414");
            public static readonly Color InkGood = DisplayHex("#18401C");

            // ---------- 属性明细三列（角色界面专用；角色读 Legacy，新值仅占位同口径） ----------
            public static readonly Color DetailNoteText = Reskin("#C8BAA0");
            public static readonly Color DetailValueText = Reskin("#EBE1CD");

            public static readonly Color CardFill = Reskin("#4A3B28");   // card
            public static readonly Color CardFrame = Reskin("#6B5638");  // woodDk
            public static readonly Color SlotFill = Reskin("#AC9670");   // slotBgLt
            public static readonly Color SlotFrame = Reskin("#6B5638");  // woodDk

            /// <summary>独立面板木底回落色：tokens wood(185,160,119)。</summary>
            public static readonly Color FallbackWood = Reskin("#B9A077");

            /// <summary>暖暗木（角色面板 NativePlate 专用，读 Legacy 冻结）。</summary>
            public static readonly Color FallbackWoodDark = Reskin("#6B5638");

            // ---------- 文本/状态色（tokens §1.3 语义色，深底用提亮档） ----------
            public static readonly Color Gold = Reskin("#F0D080");
            public static readonly Color Dim = Reskin("#BEB29E");          // textFootnote
            public static readonly Color BodyText = Reskin("#EBE1CD");     // white
            public static readonly Color PassiveText = Reskin("#94CEEC");  // infoCol
            public static readonly Color ActiveText = Reskin("#EBE1CD");   // white
            public static readonly Color Good = Reskin("#7ED88C");         // okLt
            public static readonly Color WarnText = Reskin("#FFAA98");     // badLt
            public static readonly Color WarnRed = Reskin("#FFAA98");      // badLt：校验红
            public static readonly Color FuseBtnBg = Reskin("#7EC484", GlassAlpha);
            public static readonly Color StripBtnBg = Reskin("#5C4A32", GlassAlpha);
            public static readonly Color LockBtnBg = Reskin("#702E24", GlassAlpha);
            public static readonly Color LockFrameColor = Reskin("#D88270");
            public static readonly Color DisabledBg = Reskin("#4A3B28", 0.92f);
            public static readonly Color DisabledText = Reskin("#C8C0B0", 0.85f);
            public static readonly Color ActiveSlotBg = Reskin("#584630", GlassAlpha);
            public static readonly Color EmptySlotBg = Reskin("#342A1E", GlassAlpha);
            public static readonly Color SelectedSlotBg = Reskin("#685232", GlassAlpha);
            public static readonly Color DragSlotBg = Reskin("#685232", GlassAlpha);

            // ---------- HUD 六格快捷栏配色：不参与换肤（同 Legacy 原值，HUD 不在本轮 6 面清单内） ----------
            public static readonly Color HudSlotBg = new Color(0.08f, 0.09f, 0.11f, HudQuickbarRules.BackgroundAlpha);
            public static readonly Color HudSlotBorder = new Color(0.92f, 0.82f, 0.55f, 0.30f);
            public static readonly Color HudKey = new Color(0.85f, 0.81f, 0.70f, 0.92f);
            public static readonly Color HudCount = new Color(1f, 0.92f, 0.55f, 0.95f);

            private static Color Hex(string hex)
            {
                int r = Convert.ToInt32(hex.Substring(1, 2), 16);
                int g = Convert.ToInt32(hex.Substring(3, 2), 16);
                int b = Convert.ToInt32(hex.Substring(5, 2), 16);
                return new Color(r / 255f, g / 255f, b / 255f, 1f);
            }
        }

        /// <summary>
        /// B31：共享工厂（NativeTab / NativeDivider / NativeScrollBox）的「选哪套色板」句柄。
        /// Reskin = 换肤后的全局调色板（默认，null 参数即它）；
        /// Legacy = 角色界面冻结色板（CraftingTab* 调用共享工厂时显式传它 ⇒ 角色界面像素不变）。
        /// </summary>
        public sealed class UiSkinPalette
        {
            public Color White;
            public Color FrameStrong;
            public Color FrameHi;
            public Color FrameWeak;
            public Color ModeIdleBg;
            public Color TabIdleFrame;
            public Color TabActiveFrame;
            public Color ModeIdleFrame;
            public Color ModeActiveFrame;
            public Color TabGlassIdle;
            public Color TabGlassActive;
            public Color TabGlassIdleText;
            public Color TabGlassActiveText;
            public Color DisabledBg;
            public Color DisabledText;
            public Color EdgeClear;
            public Color BronzeTrack;
            public Color ScrollWoodFill;

            public static readonly UiSkinPalette Legacy = new UiSkinPalette
            {
                White = NativePaletteLegacy.White,
                FrameStrong = NativePaletteLegacy.FrameStrong,
                FrameHi = NativePaletteLegacy.FrameHi,
                FrameWeak = NativePaletteLegacy.FrameWeak,
                ModeIdleBg = NativePaletteLegacy.ModeIdleBg,
                TabIdleFrame = NativePaletteLegacy.TabIdleFrame,
                TabActiveFrame = NativePaletteLegacy.TabActiveFrame,
                ModeIdleFrame = NativePaletteLegacy.ModeIdleFrame,
                ModeActiveFrame = NativePaletteLegacy.ModeActiveFrame,
                TabGlassIdle = NativePaletteLegacy.TabGlassIdle,
                TabGlassActive = NativePaletteLegacy.TabGlassActive,
                TabGlassIdleText = NativePaletteLegacy.TabGlassIdleText,
                TabGlassActiveText = NativePaletteLegacy.TabGlassActiveText,
                DisabledBg = NativePaletteLegacy.DisabledBg,
                DisabledText = NativePaletteLegacy.DisabledText,
                EdgeClear = NativePaletteLegacy.EdgeClear,
                BronzeTrack = NativePaletteLegacy.BronzeTrack,
                ScrollWoodFill = NativePaletteLegacy.ScrollWoodFill,
            };

            public static readonly UiSkinPalette Reskin = new UiSkinPalette
            {
                White = NativePalette.White,
                FrameStrong = NativePalette.FrameStrong,
                FrameHi = NativePalette.FrameHi,
                FrameWeak = NativePalette.FrameWeak,
                ModeIdleBg = NativePalette.ModeIdleBg,
                TabIdleFrame = NativePalette.TabIdleFrame,
                TabActiveFrame = NativePalette.TabActiveFrame,
                ModeIdleFrame = NativePalette.ModeIdleFrame,
                ModeActiveFrame = NativePalette.ModeActiveFrame,
                TabGlassIdle = NativePalette.TabGlassIdle,
                TabGlassActive = NativePalette.TabGlassActive,
                TabGlassIdleText = NativePalette.TabGlassIdleText,
                TabGlassActiveText = NativePalette.TabGlassActiveText,
                DisabledBg = NativePalette.DisabledBg,
                DisabledText = NativePalette.DisabledText,
                EdgeClear = NativePalette.EdgeClear,
                BronzeTrack = NativePalette.BronzeTrack,
                ScrollWoodFill = NativePalette.ScrollWoodFill,
            };
        }

        // ============================================================================================
        // B32：逐面板换肤 token + 助手（真源 .scratch/mp-ui-reskin/mockups/mockup-style-tokens.md §1/§2/§3）
        // 口径：常量写 Reskin("#RRGGBB") = Comp(目标 sRGB)；经 K() 上屏 == tokens 目标色。
        // 角色界面（CraftingTab*）不读本块，保持 NativePaletteLegacy 冻结。
        // ============================================================================================

        /// <summary>B32：tokens §1 色板（目标 sRGB → Reskin 预补偿）。浅底（木面）用 ink/inkDim，深盒用 white/subWarm/gold。</summary>
        public static class UiReskin
        {
            // ---- §1.1 木面 / 深面 ----
            public static readonly Color Wood = Reskin("#B9A077");
            public static readonly Color WoodDk = Reskin("#6B5638");
            public static readonly Color PanelFace = Reskin("#A38B64");
            public static readonly Color Card = Reskin("#4A3B28");
            public static readonly Color PlanBg = Reskin("#584630");
            public static readonly Color ChipBg = Reskin("#382D1F");
            public static readonly Color BtnDark = Reskin("#5C4A32");
            public static readonly Color ListBg = Reskin("#342A1E");
            public static readonly Color TierNormal = Reskin("#54442E");
            public static readonly Color TierColl = Reskin("#463A2A");
            public static readonly Color TableBg = Reskin("#3C3022");
            public static readonly Color SearchBg = Reskin("#3A2E20");
            public static readonly Color LockedRowBg = Reskin("#3C3123");
            public static readonly Color SlotBgLt = Reskin("#AC9670");
            public static readonly Color RowWarm = Reskin("#423223");
            public static readonly Color RowCool = Reskin("#36373B");
            public static readonly Color SelRow = Reskin("#685232");
            // ---- §1.2 字与边 ----
            public static readonly Color CardBd = Reskin("#C9A55A");
            public static readonly Color Gold = Reskin("#F0D080");
            public static readonly Color GoldDim = Reskin("#AA9469");
            public static readonly Color White = Reskin("#EBE1CD");
            public static readonly Color SubWarm = Reskin("#D0C2A8");
            public static readonly Color TextWarm = Reskin("#C8BAA0");
            public static readonly Color TableText = Reskin("#E8DECA");
            public static readonly Color PhCol = Reskin("#B0986E");
            public static readonly Color Ink = Reskin("#3A2C1C");
            public static readonly Color InkDim = Reskin("#483722");
            public static readonly Color InkRed = Reskin("#6E1414");   // 浅底（木面）红字：对比 5.05:1（tokens 未列，取 Legacy InkRed 同值）
            public static readonly Color GreenLt = Reskin("#063418");
            public static readonly Color ClearBd = Reskin("#766448");
            public static readonly Color TableBd = Reskin("#6E5C40");
            public static readonly Color InputBd = Reskin("#96805A");
            // ---- §1.4 按钮 / 页签 ----
            public static readonly Color BtnPri = Reskin("#8C5222");
            public static readonly Color BtnDanger = Reskin("#702E24");
            public static readonly Color CancelBg = Reskin("#6C5A3E");
            public static readonly Color DangerBd = Reskin("#D88270");
            // ---- §1.3 语义（深底提亮档） ----
            public static readonly Color WarnLt = Reskin("#FFB260");
            public static readonly Color BadLt = Reskin("#FFAA98");
            public static readonly Color OkLt = Reskin("#7ED88C");
            public static readonly Color InfoCol = Reskin("#94CEEC");
            public static readonly Color WarnBanner = Reskin("#F6C448");
        }

        /// <summary>
        /// B32：把 NewWoodPanel 系容器（含 NewWoodCenteredPanel 建的弹窗盒）重画成指定底/边。
        /// 只改 Bg/Border 两张已有 Image 的 sprite/type/color 与边框外扩，不新建/不改节点名（探针与既有选择器不动）。
        /// </summary>
        public static void RepaintPanel(RectTransform root, Color fill, Color border, float radius = 0f, float borderExtra = 6f)
        {
            if (root == null) return;
            var bg = root.Find("Bg") as RectTransform;
            if (bg != null)
            {
                var bgImg = bg.GetComponent<Image>();
                if (bgImg != null)
                {
                    float r = radius > 0f ? radius : 6f;
                    bgImg.sprite = RoundSprite(r);
                    bgImg.type = Image.Type.Sliced;
                    bgImg.color = K(fill);
                }
            }
            var borderRt = root.Find("Border") as RectTransform;
            if (borderRt != null)
            {
                var borderImg = borderRt.GetComponent<Image>();
                if (borderImg != null)
                {
                    borderImg.sprite = RoundSprite(radius > 0f ? radius : 6f);
                    borderImg.type = Image.Type.Sliced;
                    borderImg.color = K(border);
                }
                if (borderExtra > 0f && root.sizeDelta.x > 0f && root.sizeDelta.y > 0f)
                    borderRt.sizeDelta = new Vector2(root.sizeDelta.x + borderExtra, root.sizeDelta.y + borderExtra);
            }
        }

        /// <summary>B32：弹窗盒皮肤（tokens §3 弹窗盒：card 底 + cardBd 2px 金边，圆角 8）。</summary>
        public static void PaintDialogBox(RectTransform box)
        {
            RepaintPanel(box, UiReskin.Card, UiReskin.CardBd, 8f, 4f);
        }

        /// <summary>
        /// B32：统一标题条（tokens §2）。左上点锚建在 panel 上：条 x=10 y=8 高 38（宽 = panelW−20）、card 底 + cardBd 2px 边；
        /// 标题字 x=条形左+16、y=13 高 28（中线 27）金 20 粗左对齐。返回标题条 RectTransform（调用方可用它定位 chip/按钮）。
        /// </summary>
        public static RectTransform NewTitleBar(Transform panel, float panelW, string title, out Text titleText, int titleFontSize = 20, float titleWidth = 96f)
        {
            const float barX = 10f;
            const float barY = 8f;
            const float barH = 38f;
            const float ctlH = 28f;
            const float padLeft = 16f;
            float barW = panelW - barX * 2f;
            var tl = new Vector2(0f, 1f);
            var bar = NewRect(panel, "TitleBar", tl, tl, tl);
            bar.anchoredPosition = new Vector2(barX, -barY);
            bar.sizeDelta = new Vector2(barW, barH);
            var barImg = bar.gameObject.AddComponent<Image>();
            barImg.sprite = RoundSprite(5f);
            barImg.type = Image.Type.Sliced;
            barImg.color = K(UiReskin.Card);
            barImg.raycastTarget = false;
            NewHollowImage(panel, "TitleBarBorder", tl, tl, tl, new Vector2(barX, -barY), new Vector2(barW, barH), UiReskin.CardBd, 5f, 2f, false);
            titleText = NewText(panel, "Title", tl, tl, new Vector2(barX + padLeft, -(barY + (barH - ctlH) * 0.5f)), new Vector2(titleWidth, ctlH), titleFontSize,
                UiReskin.Gold, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            titleText.text = title ?? "";
            titleText.fontStyle = FontStyle.Bold;
            return bar;
        }

        /// <summary>
        /// B32：标题条内的状态 chip（tokens §2/§3：btnDark 底 + goldDim 1px 边 + white 13，高 28，左内距 10）。
        /// x 为相对面板左边的绝对坐标（= 10 + 条内偏移）。返回文字控件（TMP_Text，调用方可改 .text）。
        /// </summary>
        public static TMP_Text NewTitleChip(Transform panel, float x, float width, string text)
        {
            const float ctlY = 13f;
            const float ctlH = 28f;
            var tl = new Vector2(0f, 1f);
            var chip = NewRect(panel, "TitleChip", tl, tl, tl);
            chip.anchoredPosition = new Vector2(x, -ctlY);
            chip.sizeDelta = new Vector2(width, ctlH);
            var img = chip.gameObject.AddComponent<Image>();
            img.sprite = RoundSprite(4f);
            img.type = Image.Type.Sliced;
            img.color = K(UiReskin.BtnDark);
            img.raycastTarget = false;
            NewHollowImage(chip, "ChipBorder", tl, tl, tl, Vector2.zero, new Vector2(width, ctlH), UiReskin.GoldDim, 4f, 1f, false);
            TMP_Text t = NativeText(chip, "ChipText", new Vector2(10f, 0f), new Vector2(width - 14f, ctlH), 13, UiReskin.White,
                TextAnchor.MiddleLeft, false);
            if (t != null) t.text = text ?? "";
            return t;
        }

        /// <summary>B32：把一枚 NewGlassButton 换成指定底/边/字（只改外观，不碰 onClick / interactable / navigation）。</summary>
        public static void PaintGlassButton(Button btn, Color fill, Color? border, Color labelColor, bool bold = false, float borderThickness = 1f, bool keepDisabledTint = false)
        {
            if (btn == null) return;
            Image bg = btn.GetComponent<Image>();
            if (bg != null)
            {
                bg.sprite = RoundSprite(4f);
                bg.type = Image.Type.Sliced;
                bg.color = K(fill);
            }
            Transform root = btn.transform.parent;
            if (root != null)
            {
                Transform borderTr = root.Find("Border");
                float th = borderThickness > 0f ? borderThickness : 1f;
                if (borderTr == null && border.HasValue)
                {
                    var rt = root as RectTransform;
                    Vector2 size = rt != null ? rt.sizeDelta : new Vector2(1f, 1f);
                    Image added = NewHollowImage(root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                        Vector2.zero, new Vector2(size.x + 2f, size.y + 2f), border.Value, 4f, th, false);
                    if (added != null) added.transform.SetAsFirstSibling();
                }
                else if (borderTr != null)
                {
                    var bimg = borderTr.GetComponent<Image>();
                    if (bimg != null)
                    {
                        if (border.HasValue)
                        {
                            bimg.enabled = true;
                            bimg.sprite = HollowSprite(4f, th);
                            bimg.type = Image.Type.Sliced;
                            bimg.color = K(border.Value);
                        }
                        else bimg.enabled = false;
                    }
                }
                TMP_Text tmpLabel = GlassButtonLabel(btn);
                if (tmpLabel != null)
                {
                    tmpLabel.color = K(labelColor);
                    tmpLabel.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
                }
                else
                {
                    Transform lt = root.Find("Label");
                    Text legacyLabel = lt != null ? lt.GetComponent<Text>() : null;
                    if (legacyLabel != null)
                    {
                        legacyLabel.color = K(labelColor);
                        legacyLabel.fontStyle = bold ? UnityEngine.FontStyle.Bold : UnityEngine.FontStyle.Normal;
                    }
                }
            }
            ColorBlock cb = btn.colors;
            cb.disabledColor = keepDisabledTint ? Color.white : new Color(0.62f, 0.62f, 0.62f, 0.85f);
            btn.colors = cb;
        }

        /// <summary>B32：主按钮（tokens §3：btnPri 底 + gold 2px 边 + white 粗字）。</summary>
        public static void PaintPrimaryButton(Button btn)
        {
            PaintGlassButton(btn, UiReskin.BtnPri, UiReskin.Gold, UiReskin.White, true, 2f);
        }

        /// <summary>B32：次按钮（tokens §3：btnDark 底 + goldDim 1px 边 + gold 字）。</summary>
        public static void PaintSecondaryButton(Button btn)
        {
            PaintGlassButton(btn, UiReskin.BtnDark, UiReskin.GoldDim, UiReskin.Gold, false, 1f);
        }

        /// <summary>B32：危险按钮（tokens §3：btnDanger 底 + (216,130,112) 1.5px 边 + white 粗字）。</summary>
        public static void PaintDangerButton(Button btn)
        {
            PaintGlassButton(btn, UiReskin.BtnDanger, UiReskin.DangerBd, UiReskin.White, true, 1.5f);
        }

        // ---------- 原版资产提取缓存（惰性一次，带判空保护） ----------

        private static TMP_Text s_tmpTemplate;
        private static InventoryGui s_tmpSourceGui;
        private static readonly Dictionary<string, Sprite> s_vanillaSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private static bool s_tmpFallbackWarned;

        /// <summary>
        /// 惰性缓存原版资产（幂等，多开背包重复调用零副作用）：
        ///   1) 从 gui.m_playerName 提取 TMP_Text 模板（记住该游戏实例作为克隆源，GUI 实例变化时重抓）；
        ///   2) 从 gui.m_crafting 与 gui.m_playerGrid.m_elementPrefab 递归扫描一次收集真实 Sprite 字典
        ///      （至少含 woodpanel_crafting_240 / item_background / button_tab / button_small /
        ///       selection_frame / panel_separator / BraidLineHorisontalMedium / UISprite 等）。
        /// 调用时机：背包打开（Craft 模式、m_crafting 仍可见）时由宿主在构建前调用。
        /// </summary>
        public static void CaptureVanillaAssets(InventoryGui gui)
        {
            if (gui == null) return;
            if (s_tmpTemplate == null || s_tmpSourceGui != gui)
            {
                s_tmpSourceGui = gui;
                if (gui.m_playerName != null)
                {
                    s_tmpTemplate = gui.m_playerName;
                }
            }
            ScanSpriteTree(gui.m_crafting);
            ScanSpriteTree(gui.m_player);
            ScanSpriteTree(gui.m_info);

            // 字体回退表补齐：若雅黑资产早于模板捕获建好，那时模板自带的 Fallback-NotoSansNormal 还看不见；
            // 模板到手后补一次（AppendFallbackAsset 去重，幂等，且只动我们自己新建的 Dd-YaHei 资产）。
            if (s_tmpFont != null && string.Equals(s_tmpFont.name, TmpFontAssetName, StringComparison.Ordinal))
            {
                ApplyTmpFallbackTable(s_tmpFont);
            }

            if (gui.m_playerGrid != null && gui.m_playerGrid.m_elementPrefab != null)
            {
                ScanSpriteTree(gui.m_playerGrid.m_elementPrefab.transform);
            }
        }

        private static void ScanSpriteTree(Component root)
        {
            if (root == null) return;
            var images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                var img = images[i];
                var sprite = img != null ? img.sprite : null;
                if (sprite == null || string.IsNullOrEmpty(sprite.name)) continue;
                if (!s_vanillaSprites.ContainsKey(sprite.name)) s_vanillaSprites[sprite.name] = sprite;
                // 原版制作面板底 = woodpanel_crafting_240 + litpanel(Custom/LitGui)：这层材质吃 _SunColor/
                // _AmbientColor 全局色，故会跟随昼夜/环境光。这里只“只读”记住原版共享材质引用，
                // 绝不修改它（改它会影响原版 UI）；拿不到就走 Shader.Find 自建材质的兜底。
                if (string.Equals(sprite.name, LitPanelSpriteKey, StringComparison.Ordinal)
                    && s_litPanelMaterial == null && img.material != null)
                {
                    s_litPanelMaterial = img.material;
                }
            }
        }

        /// <summary>原版面板底贴图键（唯一带木纹色的面板贴图，同时是 litpanel 材质的来源）。</summary>
        private const string LitPanelSpriteKey = "woodpanel_crafting_240";

        /// <summary>原版 litpanel 共享材质引用（只读；仅在 ScanSpriteTree 抓到对应 Image 时赋值一次）。</summary>
        private static Material s_litPanelMaterial;

        /// <summary>Shader.Find 兜底自建材质（惰性一次；双失败时为 null，调用方保持现状）。</summary>
        private static Material s_litPanelMaterialFallback;

        /// <summary>
        /// 给面板底挂原版 litpanel 材质（Custom/LitGui），让面板跟随昼夜/环境光。
        /// 优先级：记住的原版共享材质 → Shader.Find 新建材质（参数照抄原版：_Lighting=1.0 /
        /// _LightingSaturation=0.2 / _Brightness=0.37）→ 双失败保持默认 UI/Default（不改外观、不抛）。
        /// **绝不写原版共享材质的任何参数**（改它会污染原版 UI）。
        /// </summary>
        public static void ApplyLitPanelMaterial(Image img)
        {
            if (img == null) return;
            if (s_litPanelMaterial != null)
            {
                img.material = s_litPanelMaterial;
                return;
            }
            if (s_litPanelMaterialFallback == null)
            {
                var shader = Shader.Find("Custom/LitGui");
                if (shader == null) return;
                var mat = new Material(shader);
                mat.name = "dd_litpanel";
                mat.SetFloat("_Lighting", LitPanelLighting);
                mat.SetFloat("_LightingSaturation", LitPanelSaturation);
                mat.SetFloat("_Brightness", LitPanelBrightness);
                s_litPanelMaterialFallback = mat;
            }
            img.material = s_litPanelMaterialFallback;
        }

        /// <summary>原版 litpanel 参数（照抄原版 Crafting/Bkg 实测值）。</summary>
        private const float LitPanelLighting = 1.0f;
        private const float LitPanelSaturation = 0.2f;
        private const float LitPanelBrightness = 0.37f;

        /// <summary>
        /// 按名字取已捕获的原版 Sprite；未捕获返回 null。
        /// 本方法只做「查表」，不造假贴图：拿一个不存在的键返回白色圆角图会静默掩盖拼写错误，
        /// 故「永不返回 null」的约束落在 PanelSprite / CardSprite / FirstVanillaSprite 这几个出口上。
        /// </summary>
        public static Sprite GetVanillaSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Sprite sprite;
            if (s_vanillaSprites.TryGetValue(name, out sprite) && sprite != null) return sprite;
            return null;
        }

        // ---------- 贴图候选链（键名来自 2026-12-08 端内实捕获，禁止凭直觉加名）----------
        //
        // 允许清单 = 探针在背包可见子树实捕获的 49 键（probe-report.md §2 / §3.1）；本文件只用下面 5 组。
        // 严禁引用未捕获键：button_highlight / button_pressed / button_disabled / button_small_highlight /
        // button_tab_hover / button_tab_selected / text_field* / checkbox / scrollbar / bar_food_8 / panel_bkg* /
        // panel_interior_bkg_128 / woodpanel_settings / woodpanel_large；另有两个名字陷阱：真名是 bar_gradient_40
        // 与 woodpanel_crafting_240（无后缀的 bar_gradient / woodpanel_crafting 均不存在）。
        // 交互态一律「同一贴图 + ColorBlock tint」（NativeTab 的 Brighten 1.16 / Darken 0.82 范式），不找变体图。

        /// <summary>大面板底纹候选链（优先级从高到低；全缺时回落 RoundSprite）。</summary>
        private static readonly string[] PanelSpriteKeys =
        {
            "woodpanel_crafting_240",
            "woodpanel_playerinventory",
            "woodpanel_container",
            "crafting_panel_bkg",
            "ac_bkg_large",
        };

        /// <summary>
        /// 卡片/槽位底纹候选链（优先级从高到低；全缺时回落 RoundSprite）。
        /// 首领必须是<b>木纹</b>：生 2026-12-08 端内目检 —— item_background 是原版道具格的**白色半透明遮罩图**
        /// （原版该节点 rgba=0/0/0/0.57），白 tint 下小框/卡片会变成纯白块（白底白字），不是木纹本色。
        /// </summary>
        private static readonly string[] CardSpriteKeys =
        {
            "woodpanel_crafting_240",
            "woodpanel_playerinventory",
            "item_background",
            "crafting_panel_bkg",
        };

        /// <summary>
        /// 内层大面板底纹（原版木纹）：woodpanel_crafting_240 → woodpanel_playerinventory → woodpanel_container
        /// → crafting_panel_bkg → ac_bkg_large → RoundSprite(5f)。
        /// 键名来自 2026-12-08 端内实捕获，禁止凭直觉加名；本方法永不返回 null。
        /// </summary>
        public static Sprite PanelSprite()
        {
            EnsureVanillaAssetsCaptured();
            return FirstVanillaSprite(PanelSpriteKeys, 5f);
        }

        /// <summary>
        /// 内层卡片/小槽底纹：item_background → crafting_panel_bkg → RoundSprite(5f)。
        /// 键名来自 2026-12-08 端内实捕获，禁止凭直觉加名；本方法永不返回 null。
        /// </summary>
        public static Sprite CardSprite()
        {
            EnsureVanillaAssetsCaptured();
            return FirstVanillaSprite(CardSpriteKeys, 5f);
        }

        /// <summary>
        /// r37：贴图缓存还空时，就地把原版背包资产捞一次（幂等、零副作用）。
        /// 为什么要有它：觉醒/管理/技能库/演出精调这些**独立画布**面板，玩家完全可以先开面板再开背包，
        /// 那时原版贴图还没被 CaptureVanillaAssets 扫过 ⇒ 面板只能用纯色回退，看不到「原版木纹」。
        /// 拿到东西后自然短路（s_vanillaSprites 非空即返回），不会每次建面板都重扫。
        /// 拿不到（InventoryGui 尚未创建 / 原版节点还没构建）时不置失败标记，下次建面板再试。
        /// </summary>
        private static void EnsureVanillaAssetsCaptured()
        {
            if (s_vanillaSprites.Count > 0) return;
            var gui = InventoryGui.instance;
            if (gui == null) return;
            CaptureVanillaAssets(gui);
        }

        /// <summary>按候选键顺序取第一张已捕获的原版贴图；全缺则回落 RoundSprite（永不返回 null）。</summary>
        private static Sprite FirstVanillaSprite(string[] keys, float fallbackRadius)
        {
            if (keys != null)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    var sprite = GetVanillaSprite(keys[i]);
                    if (sprite != null) return sprite;
                }
            }
            return RoundSprite(fallbackRadius);
        }

        // ---------- Tooltip 原版贴图（S4；键名来自 2026-12-08 端内实捕获，禁止凭直觉加名）----------

        /// <summary>Tooltip 边框候选键：selection_frame（原版选中框，九宫格）。</summary>
        private static readonly string[] TooltipFrameSpriteKeys = { "selection_frame" };

        /// <summary>Tooltip 底候选键：woodpanel_info_180（原版信息板）→ woodpanel_crafting_240。</summary>
        private static readonly string[] TooltipBgSpriteKeys = { "woodpanel_info_180", "woodpanel_crafting_240" };

        /// <summary>Tooltip 边框贴图（除 selection_frame 外全缺回落 RoundSprite(5f)，永不返回 null）。</summary>
        public static Sprite TooltipFrameSprite()
        {
            return FirstVanillaSprite(TooltipFrameSpriteKeys, 5f);
        }

        /// <summary>Tooltip 底板贴图（woodpanel_info_180 → woodpanel_crafting_240 → RoundSprite(5f)，永不返回 null）。</summary>
        public static Sprite TooltipBgSprite()
        {
            return FirstVanillaSprite(TooltipBgSpriteKeys, 5f);
        }

        // ---------- 原生文本（TMP 克隆优先，字体走 S1 雅黑链，全链失败才退 legacy Text） ----------

        /// <summary>
        /// 原生 TMP 文本：优先从捕获的原版 TMP_Text 克隆实例化，清除原版多余布局/行为脚本，
        /// 禁自动字号、按 Unity 6 TMP API 设 textWrappingMode、字号、颜色（经 K 转线性）、对齐，
        /// 并固定左上点锚 + 左上轴心与 NewTopLeftText 同一摆位口径。
        /// <b>字体统一</b>：克隆后 font-only 覆写为 <see cref="GetTmpFont"/> 的雅黑动态资产（不改 fontSharedMaterial）；
        /// 未抓到模板时直接用同一单例新建 TextMeshProUGUI（不再依赖实测为 null 的 TMP_Settings.defaultFontAsset）；
        /// 仅当整条 TMP 链都不可用时才回落旧 NewText 并记 1 次 LogWarning（返回 null，调用方需容忍）。
        /// </summary>
        public static TMP_Text NativeText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.MiddleCenter,
            bool raycastTarget = false)
        {
            // 全界面字体单源：雅黑动态资产（或回落共享资产）；null = 整条 TMP 链不可用
            var fontAsset = GetTmpFont();
            if (s_tmpTemplate != null)
            {
                var clone = (TMP_Text)UnityEngine.Object.Instantiate(s_tmpTemplate);
                if (clone != null)
                {
                    var go = clone.gameObject;
                    go.name = name;
                    StripTmpExtras(go);
                    var rt = clone.rectTransform;
                    rt.SetParent(parent, false);
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(pos.x, -pos.y);
                    rt.sizeDelta = size;
                    clone.text = "";
                    clone.raycastTarget = raycastTarget;
                    clone.enableAutoSizing = false;
                    clone.textWrappingMode = TextWrappingModes.Normal;
                    clone.fontSize = fontSize;
                    clone.color = K(color);
                    clone.alignment = ToTmpAlignment(alignment);
                    clone.overflowMode = TextOverflowModes.Overflow;
                    clone.margin = Vector4.zero;
                    // 字体统一（font-only 覆写）：只换 font、不显式改 fontSharedMaterial（与探针第二轮同口径）。
                    // 描边/underlay 是否随 font 切换保留属端内实测项（未验证）；若目检发现描边丢失，
                    // 改用第二方案：显式设 fontSharedMaterial 并重建 OUTLINE keyword（见 spec T1 材质策略）。
                    if (fontAsset != null) clone.font = fontAsset;
                    go.SetActive(true);
                    return clone;
                }
            }

            // 无模板（或克隆失败）：直接用雅黑单例建 TMP。
            // 不再依赖 TMP_Settings.defaultFontAsset 作兜底（端内实测为 null，旧口径实际会掉回 legacy Text）。
            if (fontAsset != null)
            {
                var go = new GameObject(name, typeof(RectTransform));
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(parent, false);
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(pos.x, -pos.y);
                rt.sizeDelta = size;
                var tmp = go.AddComponent<TextMeshProUGUI>();
                tmp.font = fontAsset;
                tmp.text = "";
                tmp.raycastTarget = raycastTarget;
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.Normal;
                tmp.fontSize = fontSize;
                tmp.color = K(color);
                tmp.alignment = ToTmpAlignment(alignment);
                tmp.overflowMode = TextOverflowModes.Overflow;
                tmp.margin = Vector4.zero;
                return tmp;
            }

            if (!s_tmpFallbackWarned)
            {
                s_tmpFallbackWarned = true;
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[DdUiKit] no TMP font asset (YaHei chain failed), NativeText falls back to legacy Text");
            }
            NewText(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(pos.x, -pos.y), size, fontSize, color, alignment,
                HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, raycastTarget);
            return null;
        }

        // 只保留 RectTransform / CanvasRenderer / TMP_Text 本体，剥离克隆自原版的多余脚本（PlayerName、布局组件等）
        private static void StripTmpExtras(GameObject go)
        {
            var t = go.transform;
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i);
                if (child != null) UnityEngine.Object.Destroy(child.gameObject);
            }
            var comps = go.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (c is Transform || c is CanvasRenderer || c is TMP_Text) continue;
                UnityEngine.Object.Destroy(c);
            }
        }

        // UGUI TextAnchor → TMP TextAlignmentOptions 全量映射
        private static TextAlignmentOptions ToTmpAlignment(TextAnchor anchor)
        {
            switch (anchor)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleCenter: return TextAlignmentOptions.Center;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        // ---------- 原生石质大面板 ----------

        /// <summary>
        /// 深色大底板：外 1px 铜金描边（FrameStrong + item_background 九宫格，缺资产回落 RoundSprite）
        /// + 主底原版灰木纹贴图本色（PanelSprite() 单源候选链 + White tint 不压暗；全缺资产时回落 PanelDark #25292C 纯色）
        /// + 原版 litpanel 材质（跟随昼夜/环境光；共享材质只读）。
        /// 主底 raycastTarget=true 吞掉底层残余点击。返回容器 RectTransform。
        /// </summary>
        public static RectTransform NativePlate(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 pos,
            Vector2 size)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            // 统一全仓「左上点锚 + 向下为正」摆位约定（与 NativeTab/NativeText/NativeDivider 一致）：
            // 调用方传向下正偏移，此处写 -pos.y。此前直接 anchoredPosition=pos（向上为正）使外观页
            // 本命武魂/魂力双卡上浮压住 外观|技能|属性 子页签栏（M4/04 E1 缺陷 1 残留）。
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            // r35-A：外框同样只留 1px 细线（原来用 item_background 整面底板当边，四周露出的金 tint 就是「黄底」）
            // B31：角色面板专用底板 ⇒ 读 NativePaletteLegacy（角色界面冻结）。
            var frame = NewImage(root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), NativePaletteLegacy.FrameStrong,
                HollowSprite(5f, 1f), Image.Type.Sliced, false);
            frame.transform.SetAsFirstSibling();

            // 面板底改用原版灰木纹贴图原色（尘 2026-12-08 拍板）：
            // 贴图由 Unity 按 sRGB 正确解码，完全绕开「纯色常量 → K() → 上屏」那条仍在打架的口径；
            // tint 用 White（K(White)=White，绝不压暗），九宫格拉伸保留原版边缘。
            // 候选链单源 = PanelSprite()（PanelSpriteKeys，全部来自 2026-12-08 端内实捕获）；全缺时回落 PanelDark 纯色。
            var plateSprite = PanelSprite();
            bool vanillaPlate = plateSprite != null && !string.Equals(plateSprite.name, "dd_round", StringComparison.Ordinal);
            // r37（尘拍板终局口径）：原版木纹 + litpanel（跟随昼夜），与 NewWoodPanel 同一配方、同一字色口径。
            // Base 已删（浅木衬底会强迫深色字）；缺贴图退回 FallbackWoodDark 暖暗木，白字仍清晰。
            var bgImg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                vanillaPlate ? NativePaletteLegacy.White : NativePaletteLegacy.FallbackWoodDark, plateSprite, Image.Type.Sliced, true);
            ApplyLitPanelMaterial(bgImg);
            return root;
        }

        // ---------- 原生页签按钮（双线金框 + 选中/未选中暖棕/冷灰态） ----------

        /// <summary>原生页签按钮（默认参考图色对：未激活冷灰 TabIdleBg / 激活暖棕金 TabActiveBg）。</summary>
        public static Button NativeTab(
            Transform parent,
            string name,
            string label,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            out TMP_Text tmpLabel,
            UiSkinPalette skin = null)
        {
            // 页签底/框一律纯色 RoundSprite，不取 button_tab 贴图：贴图档会让 贴图 × K(tint) × ColorBlock
            // 三次乘算，两态上屏只差 1~9/255（端内实测未激活 #0D0D00 / 激活 #0D1616），肉眼分不出选中态。
            // 尘 2026-12-08：未激活 = 与背景同色的半透明深灰；激活 = 暖金（选中就变黄）
            if (skin != null)
            {
                // B31：角色界面冻结——用 Legacy 皮肤自带的 TabGlass* 色对与态色。
                return NativeTab(parent, name, label, pos, size, fontSize, out tmpLabel,
                    skin.TabGlassIdle, skin.TabGlassActive, skin);
            }
            return NativeTab(parent, name, label, pos, size, fontSize, out tmpLabel,
                NativePalette.TabGlassIdle, NativePalette.TabGlassActive);
        }

        /// <summary>
        /// 原生页签按钮（可指定 选中/未选中 背景色对，模式切换行用 Mode* 色）：
        /// 根 → FrameOuter（1px 纯色金框外圈）→ Bg（纯色 RoundSprite + Button）
        /// → FrameInner（顶部 1px FrameHi 高光细线）→ Label（NativeText 居中）。
        /// 选中态沿用全仓惯例：interactable=false ⇒ DdTabButton 把 Bg 换成选中底色、外框换激活档金框；
        /// ColorBlock 四态统一白色系（不再承载配色，只留 1.0 / 1.16 / 0.82 的明暗微反馈）。
        /// </summary>
        public static Button NativeTab(
            Transform parent,
            string name,
            string label,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            out TMP_Text tmpLabel,
            Color idleBg,
            Color activeBg,
            UiSkinPalette skin = null)
        {
            // B31：skin 为空走换肤后的全局调色板；角色界面传 UiSkinPalette.Legacy（像素不变）。
            UiSkinPalette p = skin ?? UiSkinPalette.Reskin;
            var root = NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            // 1px 金框档位：全仓页签（模式行 + 子页签）现已统一为玻璃口径 TabGlass* 色对，
            // 因此统一走页签金框档（旧 Mode* 色对只剩 legacy 兜底分支）。
            bool modeRow = idleBg == p.ModeIdleBg;
            Color idleFrame = modeRow ? p.ModeIdleFrame : p.TabIdleFrame;
            Color activeFrame = modeRow ? p.ModeActiveFrame : p.TabActiveFrame;

            // 纯色圆角图单点承载配色（弃 button_tab 贴图：贴图本色不可控，且与 K(tint)、ColorBlock 三次乘算）
            var pure = RoundSprite(3f);
            // 外框同样用空心环（中心 alpha=0）：页签底已 50% 透明，底板式外框会整片遮住木纹
            var frame = NewImage(root, "FrameOuter", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), idleFrame, HollowSprite(3f, 1f), Image.Type.Sliced, false);
            frame.transform.SetAsFirstSibling();

            var bgImg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                idleBg, pure, Image.Type.Sliced, true);

            var inner = NewImage(root, "FrameInner", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, size.y * 0.5f - 1.5f), new Vector2(size.x - 4f, 1f), p.FrameHi,
                RoundSprite(1f), Image.Type.Sliced, false);

            var btn = root.gameObject.AddComponent<DdTabButton>();
            btn.FrameImage = frame;
            btn.BgImage = bgImg;
            btn.FrameInnerImage = inner;
            btn.IdleFrameColor = idleFrame;
            btn.ActiveFrameColor = activeFrame;
            btn.IdleBgColor = idleBg;
            btn.ActiveBgColor = activeBg;
            btn.targetGraphic = bgImg;
            btn.Skin = p;    // B31：态切换用色随之冻结（角色 = Legacy / 其它 = Reskin）
            // 四态一律白色系：配色只由 Image.color 单点承载，ColorBlock 退化成纯明暗乘法（悬停 1.16 被白夹住 = 不变）
            btn.colors = new ColorBlock
            {
                normalColor = p.White,
                highlightedColor = Brighten(p.White, 1.16f),
                pressedColor = Darken(p.White, 0.82f),
                selectedColor = p.White,
                disabledColor = p.White,
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };

            // r37：字色交给 DdTabButton 按态切（未选中暖灰白 / 选中暖白），创建时也直接给未选中档。
            tmpLabel = NativeText(root, "Label", Vector2.zero, size, fontSize, p.TabGlassIdleText,
                TextAnchor.MiddleCenter, false);
            if (tmpLabel != null) tmpLabel.text = label ?? "";
            btn.LabelText = tmpLabel;
            return btn;
        }

        /// <summary>
        /// UX 批 D-42（2026-12-15 尘拍 P4=A）：把 NativeTab 三个装饰子 Image（FrameOuter/Bg/FrameInner）同步到新的
        /// 根尺寸（与上面 NativeTab 创建式逐式同源：Bg=(w,h) / FrameOuter=(w+2,h+2) / FrameInner 顶部 1px 高光线）。
        /// 只给「创建后动态改高」的 NativeTab（拒收红行）显式调用；不改 NativeTab 本体、不改拉伸锚（全仓调用面零波及）。
        /// </summary>
        public static void SyncNativeTabVisuals(Button tab, float width, float height)
        {
            if (tab == null) return;
            Transform root = tab.transform;
            RectTransform outer = root.Find("FrameOuter") as RectTransform;
            if (outer != null) outer.sizeDelta = new Vector2(width + 2f, height + 2f);
            RectTransform bg = root.Find("Bg") as RectTransform;
            if (bg != null) bg.sizeDelta = new Vector2(width, height);
            RectTransform inner = root.Find("FrameInner") as RectTransform;
            if (inner != null)
            {
                inner.anchoredPosition = new Vector2(0f, height * 0.5f - 1.5f);
                inner.sizeDelta = new Vector2(width - 4f, 1f);
            }
        }

        /// <summary>
        /// NativeTab 专用按钮：选中态（Selected/Disabled，含全仓惯例 interactable=false = 当前页签）时
        /// 把 Bg 换成选中底色、FrameOuter 1px 金框换为激活档色，其余状态回未激活档。
        /// 两处颜色都经 K() 上屏（单点承载：ColorBlock 恒白，不再参与配色）。
        /// </summary>
        private sealed class DdTabButton : Button
        {
            public Image FrameImage;
            public Image BgImage;
            public TMP_Text LabelText;
            public Color IdleFrameColor;
            public Color ActiveFrameColor;
            public Color IdleBgColor;
            public Color ActiveBgColor;
            /// <summary>B31：本颗页签/按钮所属的色板句柄（NativeTab 创建时写入；null 视同 Reskin）。</summary>
            public UiSkinPalette Skin;
            /// <summary>由外部显式钉住选中外观（历史「只改字色」的页签/芯片站点走 SetTabSelected）。</summary>
            public bool StickyActive;

            /// <summary>
            /// fix 批 1 · D-13：由外部钉住的**字色**（true 时 <see cref="DoStateTransition"/> 不再按态覆盖 LabelText）。
            /// 场景 = 左栏拒收红行（WarnRed）：态色重置会把「意图红字」刷成米白，钉住后红字对所有态切换恒定。
            /// </summary>
            public bool PinLabelColor;

            /// <summary><see cref="PinLabelColor"/> 生效时使用的字色（经 K() 上屏）。</summary>
            public Color PinnedLabelColor;

            /// <summary>批 C P4：Disabled 态画真灰（而不是「当前页签」的激活档）；由 <see cref="SetDisabledLookDim"/> 打开。</summary>
            public bool DimWhenDisabled;

            /// <summary>
            /// 顶部 1px 高光线（FrameInner）的引用：动作按钮外观（<see cref="ActionLook"/>）在不可点态要把它隐藏，
            /// 而其余路径不碰它（创建时给的 NativePalette.FrameHi 原样留着）。
            /// </summary>
            public Image FrameInnerImage;

            /// <summary>
            /// 动作按钮外观（2026-12-19 尘拍方案 A：<b>不改调色板，只把「可点/不可点」各拿哪一对色换过来</b>）；
            /// 由 <see cref="SetActionButtonLook"/> 打开。与 DimWhenDisabled 的区别：后者只管 Disabled 态，
            /// 本开关同时改「可点（常态）」的底 —— 可点 = 深炭底 DisabledBg + 金框 + 顶部高光 + 暖白字；
            /// 不可点 = 浅灰玻璃底 TabGlassIdle + 外框同底色（无金框）+ 无高光 + 淡灰字。
            /// </summary>
            public bool ActionLook;

            /// <summary>按当前选中态立刻重刷一次外观（<see cref="SetActionButtonLook"/> 打开开关后调用）。</summary>
            public void RefreshLookNow()
            {
                DoStateTransition(currentSelectionState, true);
            }

            protected override void DoStateTransition(SelectionState state, bool instant)
            {
                base.DoStateTransition(state, instant);
                // B31：态色取本颗按钮所属色板（角色界面 = Legacy ⇒ 与换肤前逐通道相同）。
                UiSkinPalette p = Skin ?? UiSkinPalette.Reskin;
                // ★动作按钮外观（工坊面板全部按钮）：可点/不可点两态在这里上色，选中金（StickyActive）不走本分支。
                //   可点 = 深炭底 NativePalette.DisabledBg + idle 金框 IdleFrameColor + 顶部高光 FrameHi + 暖白字 TabGlassIdleText；
                //   不可点 = 浅灰玻璃底 NativePalette.TabGlassIdle + 外框与底同色（无金框）+ 高光透明（隐藏）+ 淡灰字 DisabledText。
                //   hover/pressed 仍由 ColorBlock 白系乘法叠在这套色上（明暗反馈不丢）。
                if (ActionLook && !StickyActive)
                {
                    bool actionDisabled = state == SelectionState.Disabled;
                    if (FrameImage != null) FrameImage.color = K(actionDisabled ? p.TabGlassIdle : IdleFrameColor);
                    if (BgImage != null) BgImage.color = K(actionDisabled ? p.TabGlassIdle : p.DisabledBg);
                    if (FrameInnerImage != null)
                    {
                        FrameInnerImage.color = actionDisabled ? K(p.EdgeClear) : K(p.FrameHi);
                    }
                    if (LabelText != null)
                    {
                        LabelText.color = K(PinLabelColor ? PinnedLabelColor
                            : (actionDisabled ? p.DisabledText : p.TabGlassIdleText));
                    }
                    return;
                }
                if (DimWhenDisabled && state == SelectionState.Disabled)
                {
                    // 批 C P4（必填禁保存）：**置灰按钮**要的是真灰。全仓惯例「Disabled = 当前页签激活档」只适用于
                    // 页签/芯片；条件不满足而不可点的按钮若也走激活档，会被读成「已选中」（亮金底）。
                    if (FrameImage != null) FrameImage.color = K(p.DisabledBg);
                    if (BgImage != null) BgImage.color = K(p.DisabledBg);
                    if (LabelText != null) LabelText.color = K(p.DisabledText);
                    return;
                }
                bool active = StickyActive || state == SelectionState.Selected || state == SelectionState.Disabled;
                if (FrameImage != null) FrameImage.color = K(active ? ActiveFrameColor : IdleFrameColor);
                if (BgImage != null) BgImage.color = K(active ? ActiveBgColor : IdleBgColor);
                // r37：字色跟态走 —— 选中底是深琥珀金 ⇒ 选中用暖白近白（≥4.5:1）/ 未选中用暖灰白。
                // 禁回深墨：夜里 litpanel 把木纹压黑，深墨字会与底色同亮度（r35 实机 1.1:1 教训）。
                // fix 批 1 · D-13：外部钉色优先（拒收红行 WarnRed 不被态色覆盖）。
                if (LabelText != null)
                {
                    LabelText.color = K(PinLabelColor ? PinnedLabelColor
                        : (active ? p.TabGlassActiveText : p.TabGlassIdleText));
                }
            }
        }

        /// <summary>
        /// 批 C P4：把 NativeTab 造出来的按钮的 **Disabled 态改成真灰**（底 = DisabledBg、字 = DisabledText）。
        /// 只对显式调用的站点生效（默认仍走全仓惯例 Disabled = 当前页签激活档），不碰 interactable / onClick / 导航：
        /// 可点性与回调完全由调用方既有的 interactable 赋值决定，本方法只改「不可点时长什么样」。
        /// </summary>
        public static void SetDisabledLookDim(Button button)
        {
            if (button is DdTabButton tab) tab.DimWhenDisabled = true;
        }

        /// <summary>
        /// 世界档案页签（mp-world-store / spec-world-profiles-ui §4.3.3）：把 NativeTab 造出来的按钮的
        /// 底色/框色换成指定一对（四颗行钮是尘拍板/样图指定色）。只改外观，不碰 interactable / onClick / 导航；
        /// 字色用既有 PinTabLabelColor 钉住（两者同族）。未建或非 NativeTab 按钮 ⇒ 无操作。
        /// </summary>
        public static void SetTabButtonColors(Button button, Color bg, Color frame)
        {
            if (button is DdTabButton tab)
            {
                tab.IdleBgColor = bg;
                tab.ActiveBgColor = bg;
                tab.IdleFrameColor = frame;
                tab.ActiveFrameColor = frame;
                tab.RefreshLookNow();
            }
        }

        /// <summary>
        /// 2026-12-19 尘拍方案 A：把 NativeTab 造出来的按钮改成**动作按钮外观**——「可点/不可点」各拿哪一对色互换
        /// （不改任何调色板常量）：
        /// <list type="bullet">
        /// <item>可点（常态，非选中）：底 = DisabledBg（深炭）、外框 = idle 金框、顶部 1px 高光 = FrameHi、字 = TabGlassIdleText（暖白）；</item>
        /// <item>不可点（Disabled）：底 = TabGlassIdle（浅灰玻璃）、外框同底色（无金框）、顶部高光隐藏（透明）、字 = DisabledText（淡灰）。</item>
        /// </list>
        /// 只改外观、不碰 interactable / onClick / 导航（可点性完全由调用方既有赋值决定）；<see cref="PinTabLabelColor"/> 钉色优先。
        /// 打开后立刻按当前态刷一次（否则首帧还留着 NativeTab 创建时的旧「可点」配色）。
        /// </summary>
        public static void SetActionButtonLook(Button button)
        {
            if (button is DdTabButton tab)
            {
                tab.ActionLook = true;
                tab.RefreshLookNow();
            }
        }

        /// <summary>
        /// r37：给 NativeTab 造出来的页签/芯片钉住「选中」外观（深琥珀金底 + 暖白字），
        /// 供历史只改字色（Accent/BodyText）的站点统一补底 —— 选中态不再只靠字色区分。
        /// 只写 DdTabButton.StickyActive 与两张纯色图，不碰 interactable / onClick / navigation：
        /// 可点性、回调、键盘导航与旧行为完全一致；悬停/按下的明暗反馈仍由 ColorBlock 乘法叠在选中底色上。
        /// </summary>
        public static void SetTabSelected(Button tab, TMP_Text label, bool selected)
        {
            if (tab is DdTabButton tabBtn)
            {
                tabBtn.StickyActive = selected;
                Color bg = selected ? tabBtn.ActiveBgColor : tabBtn.IdleBgColor;
                Color frame = selected ? tabBtn.ActiveFrameColor : tabBtn.IdleFrameColor;
                if (tabBtn.BgImage != null) tabBtn.BgImage.color = K(bg);
                if (tabBtn.FrameImage != null) tabBtn.FrameImage.color = K(frame);
            }
            if (label != null)
            {
                UiSkinPalette sp = tab is DdTabButton tb ? (tb.Skin ?? UiSkinPalette.Reskin) : UiSkinPalette.Reskin;
                label.color = K(selected ? sp.TabGlassActiveText : sp.TabGlassIdleText);
            }
        }

        /// <summary>
        /// fix 批 1 · D-13：把 <see cref="NativeTab"/> 造出来的按钮的**字色钉住**（不再随 Selected/Disabled 态切换覆盖）。
        /// <para>为什么必须持久化：`DdTabButton.DoStateTransition` 每次态切换（含 hover/press/SetActive 后的 OnEnable）
        /// 都把 `LabelText.color` 重置成 TabGlass 态色 —— 一次性 `label.color = WarnRed` 会在下一次态切换被刷成米白。</para>
        /// <para>与 <see cref="SetDisabledLookDim"/> / <see cref="SetTabSelected"/> 同族：只改外观，不碰 interactable / onClick / 导航。</para>
        /// </summary>
        public static void PinTabLabelColor(Button button, Color color)
        {
            if (button is DdTabButton tab)
            {
                tab.PinLabelColor = true;
                tab.PinnedLabelColor = color;
            }
            if (button == null) return;
            Transform labelTf = button.transform.Find("Label"); // NativeTab 约定：值 label 子物体名固定为 "Label"
            TMP_Text label = labelTf != null ? labelTf.GetComponent<TMP_Text>() : null;
            if (label != null) label.color = K(color);
        }

        // ---------- N20：枚举下拉闭框指示符（独立小 label；值文本不再拼 V） ----------

        /// <summary>指示符小 label 字号：照仓库既有小字号族（DdUiKit 注脚/角标同用 9 号）。</summary>
        public const int DropdownCaretFontSize = 9;

        /// <summary>指示符固定宽（行内右对齐窄带；值 label 让出等宽，避免压字）。</summary>
        private const float DropdownCaretWidth = 10f;

        /// <summary>值 label 让位余量（在指示符窄带外再多让 2px，防文字与 v 贴脸）。</summary>
        private const float DropdownCaretLabelPadding = 2f;

        /// <summary>指示符距钮右内边缘的距离（3px，与钮内 padding 同量级）。</summary>
        private const float DropdownCaretRightInset = 3f;

        /// <summary>指示符上下各留 3px（label 高 = 钮高 - 2×此处）。</summary>
        private const float DropdownCaretVerticalInset = 3f;

        /// <summary>
        /// N20：枚举下拉闭框按钮 ← Button 重载（封装「取值 label + 让位 + 挂指示符」整套样板）。
        /// 7 个闭框站点一律只写一行 <c>DdUiKit.AttachDropdownCaret(btn);</c>，不留人肉取 RectTransform/
        /// 传 label 的重复代码（防新加下拉行时漏挂指示符）。
        /// 值 label 取 NativeTab 约定子物体名 "Label"；取不到则退化为只挂指示符（不缩宽），不抛异常。
        /// </summary>
        public static TMP_Text AttachDropdownCaret(Button button)
        {
            if (button == null) return null;
            var host = button.GetComponent<RectTransform>();
            if (host == null) return null;
            TMP_Text valueLabel = null;
            var labelTf = host.Find("Label"); // NativeTab 约定：值 label 子物体名固定为 "Label"
            if (labelTf != null) valueLabel = labelTf.GetComponent<TMP_Text>();
            return AttachDropdownCaret(host, valueLabel);
        }

        /// <summary>
        /// N20：给枚举下拉闭框按钮挂一枚<b>独立</b>指示符 label（行内右对齐 + 固定宽 10px + 9 号小字 + 次要暗色 DimText）。
        /// 值文本本身不拼指示符（尘目检：「指定点圆形 V」读起来像值的一部分）；选中回显只改值 label
        /// （见 SkillForgePanel.EchoRow / OnDropdownOptionPicked），指示符随按钮建一次常驻、不参与回显。
        /// host 传 NativeTab 返回按钮的 RectTransform（尺寸取自它，自动适配 242 / 120 / 100 / 80 各种宽钮）。
        /// 值 label 统一转 NoWrap + Ellipsis（照仓库单行文本范式 CraftingTab*/PhantomChoicePanel：
        /// 长中文只省略不折行、不溢到指示符上）。展开浮层选项不加指示符（本方法只用于闭框触发器）。
        /// </summary>
        public static TMP_Text AttachDropdownCaret(RectTransform host, TMP_Text valueLabel)
        {
            if (host == null) return null;
            float h = host.sizeDelta.y;
            if (valueLabel != null)
            {
                // 值 label 让出右侧固定窄带（只缩宽不改锚：文字仍在剩余区居中，指示符不压字）
                var vrt = valueLabel.rectTransform;
                float narrowed = vrt.sizeDelta.x - DropdownCaretWidth - DropdownCaretLabelPadding;
                if (narrowed > 0f) vrt.sizeDelta = new Vector2(narrowed, vrt.sizeDelta.y);
                // 单行约束：中文长值省略号收尾，绝不折行溢出到指示符带（仓库范式）
                valueLabel.textWrappingMode = TextWrappingModes.NoWrap;
                valueLabel.overflowMode = TextOverflowModes.Ellipsis;
            }
            var caret = NativeText(host, "Caret", Vector2.zero, new Vector2(DropdownCaretWidth, h),
                DropdownCaretFontSize, NativePalette.DimText, TextAnchor.MiddleRight, false);
            if (caret == null) return null;
            var crt = caret.rectTransform;
            crt.anchorMin = new Vector2(1f, 0f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(1f, 0.5f);
            crt.anchoredPosition = new Vector2(-DropdownCaretRightInset, 0f);
            crt.sizeDelta = new Vector2(DropdownCaretWidth, DropdownCaretVerticalInset * -2f); // 高度随钮拉伸，上下各留 3px
            caret.text = SkillForgeDropdownText.CaretGlyph;
            caret.raycastTarget = false; // 遮罩铁律：指示符不吃点击，点哪都落到按钮
            return caret;
        }

        private static Color Brighten(Color c, float f)
        {
            return new Color(Mathf.Min(1f, c.r * f), Mathf.Min(1f, c.g * f), Mathf.Min(1f, c.b * f), c.a);
        }

        private static Color Darken(Color c, float f)
        {
            return new Color(c.r * f, c.g * f, c.b * f, c.a);
        }

        // ---------- 原生控件原语（S3：原版按钮 / 输入框）----------
        // 贴图键名来自 2026-12-08 端内实捕获（probe-report.md §3.1），禁止凭直觉加名：
        // 只允许 button / button_small / InputFieldBackground / item_background，禁止 button_highlight|pressed|disabled /
        // button_small_highlight / text_field* 这些探针实测缺失的变体键。
        // 本段原语**不自挂** DdHoverAdapter / DdDragAdapter / DdWheelScrollFeeder（冻结面恰 N 处锁）。

        /// <summary>大档按钮字号（原版按钮正文 16）。</summary>
        public const int NativeButtonFontSize = 16;

        /// <summary>小档按钮字号（原版小按钮 12）。</summary>
        public const int NativeButtonSmallFontSize = 12;

        /// <summary>输入框默认字号（与既有 AdminPanel 输入框同档 13）。</summary>
        public const int NativeTextFieldFontSize = 13;

        /// <summary>
        /// 原版风格按钮（S3）：根 → [可选 Frame 金边] → Bg（button / button_small 九宫格 + Button）→
        /// Label（NativeText 雅黑）。
        /// 交互态只靠 ColorBlock tint（Brighten 1.16 / Darken 0.82），**不找任何变体图**（原版也只有同一张图）。
        /// 底色统一用大钮未激活底 ModeIdleBg（上屏 #383E43，DisplayHex 恒等口径）；纯色兜底也不会白底白字。
        /// 大字 16（small=false）/ 小字 12（small=true）。
        /// </summary>
        public static Button NativeButton(
            Transform parent,
            string name,
            string text,
            Vector2 pos,
            Vector2 size,
            Action onClick,
            bool small = false,
            bool goldFrame = false)
        {
            var root = NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            // 键名/兜底单源：统一用大钮未激活底色（贴图缺失时 RoundSprite 纯色兜底同色，不存在白底白字）
            var vanilla = GetVanillaSprite(small ? "button_small" : "button");
            var sprite = vanilla ?? RoundSprite(3f);
            Color baseColor = NativePalette.ModeIdleBg;

            if (goldFrame)
            {
                var frame = NewImage(root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(size.x + 2f, size.y + 2f), NativePalette.TabActiveFrame, sprite, Image.Type.Sliced, false);
                frame.transform.SetAsFirstSibling();
            }

            var bg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                baseColor, sprite, Image.Type.Sliced, true);

            var btn = root.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            // 四态白色系：底色由 Image.color 单点承载（Image 侧已不再预压 K），ColorBlock 只做明暗乘法
            btn.colors = new ColorBlock
            {
                normalColor = NativePalette.White,
                highlightedColor = Brighten(NativePalette.White, 1.16f),
                pressedColor = Darken(NativePalette.White, 0.82f),
                selectedColor = NativePalette.White,
                disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };
            if (onClick != null)
            {
                btn.onClick.AddListener(delegate { onClick(); });
            }

            var label = NativeText(root, "Label", Vector2.zero, size,
                small ? NativeButtonSmallFontSize : NativeButtonFontSize,
                NativePalette.TabIdleText, TextAnchor.MiddleCenter, false);
            if (label != null)
            {
                label.text = text ?? "";
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Ellipsis;
            }
            return btn;
        }

        /// <summary>
        /// 原版风格单行输入框（S3）：根 → Bg（InputFieldBackground → item_background → RoundSprite(3f)，
        /// 九宫格，raycastTarget=true = 输入面）→ Text（NativeText 雅黑，内容）→
        /// Placeholder（NativeText，DimText 占位色，raycastTarget=false）。
        /// 只有底板（输入面）拦射线，文本/占位都是装饰层；输入区左右各留 8px 内缩。
        /// TMP 文本不可用（整条字体链失败）时销毁根并返回 null（调用方需容忍，与 AdminPanel.BuildInputField 同口径）。
        /// </summary>
        public static TMP_InputField NativeTextField(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            string placeholder,
            int characterLimit = 24,
            int fontSize = NativeTextFieldFontSize)
        {
            var root = NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var vanilla = GetVanillaSprite("InputFieldBackground");
            if (vanilla == null) vanilla = GetVanillaSprite("item_background");
            var bg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                vanilla != null ? NativePalette.White : NativePalette.PlateTop,
                vanilla ?? RoundSprite(3f), Image.Type.Sliced, true);

            const float inset = 8f;
            var innerSize = new Vector2(size.x - inset * 2f, size.y);
            var text = NativeText(root, "Text", new Vector2(inset, 0f), innerSize,
                fontSize, NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            var ph = NativeText(root, "Placeholder", new Vector2(inset, 0f), innerSize,
                fontSize, NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }
            text.text = "";
            ph.text = placeholder ?? "";

            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            field.characterLimit = characterLimit;
            field.lineType = TMP_InputField.LineType.SingleLine;
            // 焦点色沿用全仓金色单源（NativePalette.Num），与 AdminPanel 输入框一致
            Color caret = K(NativePalette.Num);
            field.caretColor = caret;
            field.caretWidth = 2;
            field.selectionColor = new Color(caret.r, caret.g, caret.b, 0.35f);
            return field;
        }

        // ---------- 原生分隔线 ----------

        /// <summary>
        /// 1px #8C6422 水平分隔线（panel_separator 九宫格优先，缺资产回落 RoundSprite）；左上点锚摆位。
        /// </summary>
        public static Image NativeDivider(Transform parent, string name, Vector2 pos, float width, UiSkinPalette skin = null)
        {
            // B31：skin 为空走换肤后的全局调色板；角色界面传 UiSkinPalette.Legacy。
            UiSkinPalette p = skin ?? UiSkinPalette.Reskin;
            var sep = GetVanillaSprite("panel_separator");
            return NewImage(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(pos.x, -pos.y), new Vector2(width, 1f), p.FrameStrong,
                sep ?? RoundSprite(1f), sep != null ? Image.Type.Sliced : Image.Type.Sliced, false);
        }

        // ---------- 按钮 ----------

        /// <summary>
        /// 创建居中锚点的标准按钮：容器根 → 「Border」（可选金边）→ 「Bg」（背景图 + Button 组件）→ 「Label」（居中文字）。
        /// 返回 Button；其 rectTransform 即容器根，文字可通过 GetComponentInChildren&lt;Text&gt;() 获取。
        /// </summary>
        public static Button NewButton(Transform parent, string name, Vector2 anchoredPos, Vector2 size, string label, int fontSize = 16, bool goldBorder = false)
        {
            return NewButton(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                anchoredPos, size, label, fontSize, goldBorder);
        }

        /// <summary>
        /// 创建标准按钮（自定义锚点/轴心，适合页签等非居中布局）：容器根 → 「Border」（可选金边）→
        /// 「Bg」（背景图 + Button 组件，targetGraphic 已接好）→ 「Label」（居中文字）。
        /// </summary>
        public static Button NewButton(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            string label,
            int fontSize = 16,
            bool goldBorder = false)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            if (goldBorder)
            {
                var border = NewBorder(root, "Border", Vector2.zero, new Vector2(size.x + 4f, size.y + 4f), 5f, PanelGold);
                border.transform.SetAsFirstSibling();
            }

            var bg = NewRect(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            bg.anchoredPosition = Vector2.zero;
            bg.sizeDelta = size;
            var img = bg.gameObject.AddComponent<Image>();
            img.color = K(ButtonBlue);
            img.raycastTarget = true;
            var btn = bg.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;

            var text = NewText(bg, "Label", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                fontSize, Color.white, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            text.text = label ?? "";
            return btn;
        }

        /// <summary>
        /// 玻璃按钮（r23）：签名与 <see cref="NewButton"/> 居中重载一致，只把皮肤换成
        /// 「TabGlassIdle 底 + 金框环（可选）+ 暖白标签」；点击接线/尺寸完全不变。
        /// </summary>
        public static Button NewGlassButton(Transform parent, string name, Vector2 anchoredPos, Vector2 size, string label, int fontSize = 16, bool goldBorder = false)
        {
            var root = NewRect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            if (goldBorder)
            {
                var border = NewImage(root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(size.x + 2f, size.y + 2f),
                    WithAlpha(NativePalette.FrameHi, NativePalette.GlassEdgeAlpha),
                    HollowSprite(4f, 1f), Image.Type.Sliced, false);
                border.transform.SetAsFirstSibling();
            }

            var bg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                NativePalette.TabGlassIdle, RoundSprite(4f), Image.Type.Sliced, true);
            var btn = bg.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.colors = new ColorBlock
            {
                normalColor = NativePalette.White,
                highlightedColor = Brighten(NativePalette.White, 1.16f),
                pressedColor = Darken(NativePalette.White, 0.82f),
                selectedColor = NativePalette.White,
                disabledColor = new Color(0.62f, 0.62f, 0.62f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };

            var text = NativeText(root, "Label", Vector2.zero, size, fontSize, NativePalette.TabGlassIdleText,
                TextAnchor.MiddleCenter, false);
            if (text != null) text.text = label ?? "";
            return btn;
        }

        /// <summary>玻璃按钮（自定义锚点版，签名同 NewButton 第二个重载）。</summary>
        public static Button NewGlassButton(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 anchoredPos, Vector2 size, string label, int fontSize = 16, bool goldBorder = false)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            if (goldBorder)
            {
                var border = NewImage(root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                    new Vector2(size.x + 2f, size.y + 2f),
                    WithAlpha(NativePalette.FrameHi, NativePalette.GlassEdgeAlpha),
                    HollowSprite(4f, 1f), Image.Type.Sliced, false);
                border.transform.SetAsFirstSibling();
            }

            var bg = NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                NativePalette.TabGlassIdle, RoundSprite(4f), Image.Type.Sliced, true);
            var btn = bg.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.colors = new ColorBlock
            {
                normalColor = NativePalette.White,
                highlightedColor = Brighten(NativePalette.White, 1.16f),
                pressedColor = Darken(NativePalette.White, 0.82f),
                selectedColor = NativePalette.White,
                disabledColor = new Color(0.62f, 0.62f, 0.62f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };

            var text = NativeText(root, "Label", Vector2.zero, size, fontSize, NativePalette.TabGlassIdleText,
                TextAnchor.MiddleCenter, false);
            if (text != null) text.text = label ?? "";
            return btn;
        }

        /// <summary>
        /// 玻璃按钮（<see cref="NewGlassButton"/>）的文字标签。
        /// 该构造把 <c>Button</c> 挂在子节点 <c>Bg</c> 上、<c>Label</c> 是 <c>Bg</c> 的兄弟（同在 root 下）
        /// ⇒ <c>btn.GetComponentInChildren&lt;TMP_Text&gt;()</c> 只搜 Bg 自身与后代、恒 null（B6 · N2）。
        /// 取玻璃按钮文字一律走这里（root.Find("Label")）。
        /// </summary>
        public static TMP_Text GlassButtonLabel(Button btn)
        {
            if (btn == null) return null;
            Transform root = btn.transform.parent;
            if (root == null) return null;
            Transform labelTr = root.Find("Label");
            return labelTr != null ? labelTr.GetComponent<TMP_Text>() : null;
        }

        /// <summary>设置玻璃按钮（<see cref="NewGlassButton"/>）的文字标签（单源走 <see cref="GlassButtonLabel"/> · B6 · N2）。</summary>
        public static void SetGlassButtonLabel(Button btn, string text)
        {
            TMP_Text label = GlassButtonLabel(btn);
            if (label != null) label.text = text ?? "";
        }

        /// <summary>
        /// 显隐玻璃按钮（<see cref="NewGlassButton"/>）的**整个控件**（B8 后修）。
        /// 该构造把 <c>Button</c> 挂在子节点 <c>Bg</c> 上、<c>Label</c> 是 <c>Bg</c> 的兄弟（同在 root 下）
        /// ⇒ <c>btn.gameObject.SetActive(false)</c> 只藏了 <c>Bg</c>，<c>Label</c>（如「×」）仍留在屏上。
        /// 显隐一律走这里（root = <c>btn.transform.parent</c>）。
        /// </summary>
        public static void SetGlassButtonShown(Button btn, bool on)
        {
            if (btn == null) return;
            Transform root = btn.transform.parent;
            if (root == null) return;
            root.gameObject.SetActive(on);
        }

        // ---------- 垂直滚动视图 ----------

        private const float ScrollbarWidth = 10f;

        /// <summary>
        /// 创建带垂直滚动条的 ScrollView：根（Image 拖拽面）→ 「Viewport」（RectMask2D，右侧留滚动条位）→
        /// 「Content」（VerticalLayoutGroup + ContentSizeFitter 自动撑高）＋ 右缘「Scrollbar」（滑动区 + 拖柄，AutoHide）。
        /// 返回 ScrollRect；向 scrollRect.content 挂行元素即可，viewport / verticalScrollbar 均已接线。
        /// </summary>
        public static ScrollRect NewVerticalScrollView(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            float spacing = 6f,
            float padding = 8f,
            Color? bgColor = null)
        {
            var root = NewRect(parent, name, anchorMin, anchorMax, pivot);
            root.anchoredPosition = anchoredPos;
            root.sizeDelta = size;

            var maskImg = root.gameObject.AddComponent<Image>();
            // r27：可传标准列表底；缺省沿用旧的深色薄膜
            maskImg.color = K(bgColor ?? new Color(0f, 0f, 0f, 0.16f));
            maskImg.raycastTarget = true;

            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 24f;

            var viewport = NewRect(root, "Viewport", Vector2.zero, Vector2.one, new Vector2(0f, 1f));
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = new Vector2(-ScrollbarWidth - 4f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = NewRect(viewport, "Content", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset((int)padding, (int)padding, (int)padding, (int)padding);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollbar = NewRect(root, "Scrollbar", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f));
            scrollbar.anchoredPosition = Vector2.zero;
            scrollbar.offsetMin = new Vector2(-ScrollbarWidth, 0f);
            scrollbar.offsetMax = Vector2.zero;
            scrollbar.sizeDelta = Vector2.zero;
            var slidingArea = NewRect(scrollbar, "SlidingArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            slidingArea.offsetMin = Vector2.zero;
            slidingArea.offsetMax = Vector2.zero;
            var handle = NewRect(slidingArea, "Handle", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            handle.offsetMin = new Vector2(2f, 2f);
            handle.offsetMax = new Vector2(-2f, -2f);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = K(new Color(0.55f, 0.55f, 0.58f, 0.85f));
            handleImg.raycastTarget = true;

            var sb = scrollbar.gameObject.AddComponent<Scrollbar>();
            sb.handleRect = handle;
            sb.targetGraphic = handleImg;
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.value = 1f;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = sb;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // M8-20b：滚轮兜底（新输入系统 OnScroll 缺配的全游戏级根因），挂同 GameObject 轮询滚轮。
            scroll.gameObject.AddComponent<DdWheelScrollFeeder>();
            return scroll;
        }

        // ---------- 原生滚动条皮肤（S3：只换贴图，几何/颜色/接线一律不动）----------

        /// <summary>滚动条轨道候选键（键名来自 2026-12-08 端内实捕获，禁止凭直觉加名）：Background → panel_separator。</summary>
        private static readonly string[] ScrollTrackSpriteKeys = { "Background", "panel_separator" };

        /// <summary>滚动条滑块候选键（同上）：UISprite → BraidLineHorisontalMedium。</summary>
        private static readonly string[] ScrollHandleSpriteKeys = { "UISprite", "BraidLineHorisontalMedium" };

        /// <summary>轨道贴图（候选全缺回落 RoundSprite(2f)，永不返回 null）。</summary>
        private static Sprite ScrollTrackSprite()
        {
            return FirstVanillaSprite(ScrollTrackSpriteKeys, 2f);
        }

        /// <summary>滑块贴图（候选全缺回落 RoundSprite(2f)，永不返回 null）。</summary>
        private static Sprite ScrollHandleSprite()
        {
            return FirstVanillaSprite(ScrollHandleSpriteKeys, 2f);
        }

        /// <summary>
        /// 原版滚动条皮肤（S3）：把已接好线的 Scrollbar 的「轨道 Image」与「滑块 Image」换成原版贴图。
        /// **只写 sprite/type**：不写任何几何（offsetMin/offsetMax/sizeDelta/padding/spacing/direction/value 均不碰），
        /// 也不写颜色与射线；handleRect 只读，用于定位滑块 Image（滑块宽度的 7px 口径仍由 NativeScrollBox 的
        /// offsetMin(-10,4) / offsetMax(-3,-4) 决定，本方法不参与），颜色（BronzeTrack / FrameHi）一律保持原样；
        /// type 固定 Sliced 以便九宫格拉伸不变形。不碰 raycastTarget（保持建好时的射线面）。
        /// NativeScrollBox 内部直接消费本方法；阶段 2 若要给 NewVerticalScrollView（10px 版，与 NativeScrollBox 无关）换皮可复用。
        /// </summary>
        public static void NativeScrollTrack(Scrollbar scrollbar)
        {
            if (scrollbar == null) return;
            var track = scrollbar.GetComponent<Image>();
            if (track != null)
            {
                track.sprite = ScrollTrackSprite();
                track.type = Image.Type.Sliced;
            }
            var handle = scrollbar.handleRect;
            if (handle == null) return;
            var handleImage = handle.GetComponent<Image>();
            if (handleImage != null)
            {
                handleImage.sprite = ScrollHandleSprite();
                handleImage.type = Image.Type.Sliced;
            }
        }

        // ---------- 原生石质暗框滚动器（统一 StatsView/BoneView 两份实现） ----------

        /// <summary>
        /// 原生滚框：外 1px FrameWeak 描边（r38：独立面板可传 plainEdge:true 把描边 α 归零）+ 底 bgColor
        /// （默认 r38 改为 ScrollWoodFill 极轻半透：木纹透出，不再是 CardFill 纯黑黑洞）+
        /// 顶金线 + 7px 金色滑块 FrameHi（轨道暗棕铜 BronzeTrack）。返回 ScrollRect，contentOut 为内容根。
        /// </summary>
        public static ScrollRect NativeScrollBox(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            float spacing,
            float padTop,
            float padBottom,
            out RectTransform contentOut,
            Color? bgColor = null,
            bool plainEdge = false,
            UiSkinPalette skin = null)
        {
            // B31：skin 为空走换肤后的全局调色板；角色界面（CraftingTabStatsView）传 UiSkinPalette.Legacy。
            UiSkinPalette p = skin ?? UiSkinPalette.Reskin;
            var box = NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            box.anchoredPosition = new Vector2(pos.x, -pos.y);
            box.sizeDelta = size;

            // B 滚轮失效修复（M8-20）：在 ScrollRect 自身 GameObject 直接挂全透明 raycast 拖拽面，对齐能用的
            // 先例 NewVerticalScrollView（maskImg 挂在 ScrollRect 同 GameObject）。子 Bg 虽也 raycastTarget=true，
            // 但滚轮/拖拽的 IScrollHandler/IDragHandler 事件需从 ScrollRect 自身 GameObject 直达才稳定。
            var dragSurface = box.gameObject.AddComponent<Image>();
            dragSurface.color = K(new Color(0f, 0f, 0f, 0f));
            dragSurface.raycastTarget = true;

            // r38：独立面板（plainEdge:true）描边 α 归零——尘拍板「边缘完全透明」，节点/几何/射线全保留；
            // 角色面板不传该参数 ⇒ 仍是历史 FrameWeak 1px 描边（用户已确认角色面板没问题，不动）。
            var frame = NewImage(box, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(size.x + 2f, size.y + 2f),
                plainEdge ? WithAlpha(p.FrameWeak, NativePalette.IndependentPanelEdgeAlpha) : p.FrameWeak,
                RoundSprite(3f), Image.Type.Sliced, false);
            frame.transform.SetAsFirstSibling();

            // 底：r38 默认 ScrollWoodFill（极轻半透，木纹原样透出）；
            // 角色面板技能页/属性页仍显式传 ScrollGlassFill（深色标准列表底），工坊/管理/演出/技能库等
            // 独立面板显式传 ScrollWoodFill —— 旧的 CardFill 不透明 #171A1D 就是「深黑滚框」本体，已退场。
            NewImage(box, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, size, bgColor ?? p.ScrollWoodFill, RoundSprite(3f), Image.Type.Sliced, true);

            var topLine = NewTopLeftImage(box, "TopGoldLine", Vector2.zero,
                new Vector2(size.x, 1f), p.FrameStrong, raycastTarget: false);
            topLine.transform.SetAsLastSibling();

            var scroll = box.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 28f;

            // Viewport：右侧留 13px（7px 滚动条 + 左右各 3px 呼吸）
            var viewport = NewRect(box, "Viewport", Vector2.zero, Vector2.one, new Vector2(0f, 1f));
            viewport.offsetMin = new Vector2(4f, 4f);
            viewport.offsetMax = new Vector2(-13f, -4f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = NewRect(viewport, "Content", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(2, 2, (int)padTop, (int)padBottom);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 7px 宽金色滑块滚动条（FrameHi），轨道 BronzeTrack 非纯黑
            var scrollbar = NewRect(box, "Scrollbar", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f));
            scrollbar.offsetMin = new Vector2(-10f, 4f);
            scrollbar.offsetMax = new Vector2(-3f, -4f);

            var trackImg = scrollbar.gameObject.AddComponent<Image>();
            trackImg.color = K(p.BronzeTrack);
            trackImg.type = Image.Type.Sliced;
            trackImg.raycastTarget = true;

            var slidingArea = NewRect(scrollbar, "SlidingArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            slidingArea.offsetMin = Vector2.zero;
            slidingArea.offsetMax = Vector2.zero;

            var handle = NewRect(slidingArea, "Handle", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            handle.offsetMin = new Vector2(0.5f, 1f);
            handle.offsetMax = new Vector2(-0.5f, -1f);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = K(p.FrameHi);
            handleImg.type = Image.Type.Sliced;
            handleImg.raycastTarget = true;

            var sb = scrollbar.gameObject.AddComponent<Scrollbar>();
            sb.handleRect = handle;
            sb.targetGraphic = handleImg;
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.value = 1f;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = sb;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // S3：轨道/滑块换原版贴图（只换 sprite，不动上面任何几何/颜色/接线）
            NativeScrollTrack(sb);

            // M8-20b：滚轮兜底（同 NewVerticalScrollView），挂同 GameObject 轮询滚轮。
            scroll.gameObject.AddComponent<DdWheelScrollFeeder>();

            contentOut = content;
            return scroll;
        }

        // ---------- 侧向悬停 Tooltip ----------

        /// <summary>创建侧向悬停 Tooltip 浮窗（创建后默认隐藏），见 <see cref="DdTooltip"/>。</summary>
        public static DdTooltip NewTooltip(Transform parent, string name, Vector2 size)
        {
            return DdTooltip.Create(parent, name, size);
        }
    }

    /// <summary>
    /// 共享内层卡片面板工厂（玻璃口径版）：半透明灰底 CardGlassFill（50% 透明，透出宿主木纹大底）
    /// + 真 1px 空心环弱暗边（Frame 中心 alpha=0；消费方可换 FrameHi/FrameStrong 高亮）
    /// + 顶部高光带极弱化（参考图无高光）。取代历史 PlateBot/PlateTop 近黑纯色平涂与木纹版本。
    /// </summary>
    public sealed class NativePanelCard
    {
        public RectTransform Root;
        public Image Frame;
        public Image Bg;
        public Image TopShade;

        /// <summary>
        /// 构建卡片面板（左上点锚摆位，与 NativeStatCard/NativeResistCard/NativeBoneCard 同一口径）。
        /// shadeAnchorY 为顶部高光带下边界锚点（0..1：数值卡 0.42、抗性卡 0.45、骨卡 0.48）。
        /// </summary>
        public static NativePanelCard Create(Transform parent, string name, Vector2 pos, Vector2 size, float shadeAnchorY)
        {
            var card = new NativePanelCard();
            card.Root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            card.Root.anchoredPosition = new Vector2(pos.x, -pos.y);
            card.Root.sizeDelta = size;

            // 参考图卡片无边框：Frame 保留 1px 极弱暗边结构（消费方仍可换 FrameHi/FrameStrong 高亮）
            // 尘 2026-12-08 二次口径（木纹透底）：Frame 从「size+2 整面底板」改成**真 1px 空心环**
            // （HollowSprite 中心 alpha=0）——底板会把木纹彻底遮住，环只占边缘一圈，内部让给 0.5 玻璃底。
            card.Frame = DdUiKit.NewImage(card.Root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePaletteLegacy.CardGlassEdge,
                DdUiKit.HollowSprite(3f, 1f), Image.Type.Sliced, false);
            card.Frame.transform.SetAsFirstSibling();

            // 卡片底 = CardGlassFill（半透明灰 50%；颜色仍经 K() 线性化）
            // 尘 2026-12-08 口径：卡片一律半透明灰（属性/技能页卡片压在统一大底上，不再自建木纹/独立背景）。
            // Frame 的暗边与消费方换高亮的能力保留。
            card.Bg = DdUiKit.NewImage(card.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, size, DdUiKit.NativePaletteLegacy.CardGlassFill,
                DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);

            var topShade = DdUiKit.NewRect(card.Root, "TopShade", new Vector2(0f, shadeAnchorY), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            topShade.offsetMin = new Vector2(1f, 0f);
            topShade.offsetMax = new Vector2(-1f, -1f);
            card.TopShade = topShade.gameObject.AddComponent<Image>();
            // 参考图卡片无顶部高光带：TopShade 视觉移除（α 0.72 → 0.10 → 0，节点/几何保留，
            // 端内实测 2026-12-08：卡片仍偏暖且比面板亮，暖色只可能来自这层金 tint 或更外层的 Frame）
            card.TopShade.color = DdUiKit.K(new Color(
                DdUiKit.NativePaletteLegacy.BronzeHi.r, DdUiKit.NativePaletteLegacy.BronzeHi.g, DdUiKit.NativePaletteLegacy.BronzeHi.b, 0f));
            card.TopShade.sprite = DdUiKit.RoundSprite(3f);
            card.TopShade.type = Image.Type.Sliced;
            card.TopShade.raycastTarget = false;
            return card;
        }
    }

    /// <summary>
    /// 原生槽位原语（M4 工单 04 切片 B）：暗底小槽，供常驻左区 9 魂环槽 / 6 魂骨槽复用。
    /// 结构：Root → Frame（1px 弱暗边，选中态经 SetFrame 换 FrameHi 金框）→ Bg（SlotGlassFill 半透明灰底，
    /// 拦截射线并充当 Button.targetGraphic）→ Label（NativeText 居中标签，可放年份简称/部位简称）→
    /// Indicator（底部细指示条：魂环年份色调或魂骨可用状态，fill=0 时隐藏）→
    /// CornerBadge（右上小角标文本，如 ↑，空串时隐藏）。
    /// 交互：原生 Button（onClick）+ DdHoverAdapter 悬停事件（PointerEntered / PointerExited 直接挂 Tooltip）。
    /// </summary>
    public sealed class NativeSlot
    {
        public RectTransform Root;
        public Image Frame;
        public Image Bg;
        public TMP_Text Label;
        public Image Indicator;
        public TMP_Text CornerBadge;
        public Button Button;

        /// <summary>四角金色小角框（每角 [横线, 竖线]；空槽隐藏，填充态点亮）。</summary>
        public Image[][] Corners;

        /// <summary>
        /// 填充态：true 点亮四角金色小角框（装备/食物/箭矢有物品），false 全部隐藏（空槽无金框）。
        /// 只切角框，不动底/边/文字，可与 SetFrame / SetIndicator 叠加。
        /// </summary>
        public void SetFilled(bool filled)
        {
            if (Corners == null) return;
            for (int i = 0; i < Corners.Length; i++)
            {
                if (Corners[i] == null) continue;
                for (int k = 0; k < Corners[i].Length; k++)
                {
                    var img = Corners[i][k];
                    if (img == null) continue;
                    if (img.gameObject.activeSelf != filled) img.gameObject.SetActive(filled);
                }
            }
        }

        /// <summary>指针进入槽位（由内部 DdHoverAdapter 转发，调用方订阅以显示 Tooltip）。</summary>
        public Action<PointerEventData> PointerEntered;

        /// <summary>指针离开槽位（内部 DdHoverAdapter 转发，调用方订阅以隐藏 Tooltip）。</summary>
        public Action<PointerEventData> PointerExited;

        /// <summary>
        /// 构建槽位（左上点锚摆位，与 NewTopLeftText 同一摆位口径）。
        /// indicatorColor 为底部指示条颜色（线性前 sRGB），indicatorFill 为 0..1 宽度占比（0 隐藏）。
        /// </summary>
        public static NativeSlot Create(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            Color labelColor,
            Color indicatorColor,
            float indicatorFill,
            bool interactable = true)
        {
            var slot = new NativeSlot();
            slot.Root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            slot.Root.anchoredPosition = new Vector2(pos.x, -pos.y);
            slot.Root.sizeDelta = size;

            // 尘 2026-12-08 口径：槽位初始是「灰色、将近透明的边框阴影」——半透明深灰底 + 1px 半透明暗边，
            // 空槽绝不显示金框；装备后由 SetFilled(true) 在四角点亮金色小角框（见下）。
            // Frame 仍是 1px 环（选中态经 SetFrame(FrameHi) 换金框的能力保留）。
            // 尘 2026-12-08 二次口径：环用 HollowSprite（中心 alpha=0）而不是 RoundSprite 底板，
            // 否则 alpha 0.2 的槽底会把底板透出成金/黑整面，木纹完全看不见。
            slot.Frame = DdUiKit.NewImage(slot.Root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePaletteLegacy.SlotShadowEdge,
                DdUiKit.HollowSprite(3f, 1f), Image.Type.Sliced, false);
            slot.Frame.transform.SetAsFirstSibling();

            // 槽位底：半透明灰（近透明、能透出背后木纹面板），用原版 item_background 白遮罩做内阴影质感；
            // 缺贴图则回落纯色圆角图。alpha/tint 见 NativePalette.SlotGlassFill。
            var slotSprite = DdUiKit.GetVanillaSprite("item_background") ?? DdUiKit.RoundSprite(3f);
            slot.Bg = DdUiKit.NewImage(slot.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, size, DdUiKit.NativePaletteLegacy.SlotGlassFill, slotSprite, Image.Type.Sliced, true);

            // 四角金色小角框（L 形）：每角两条 1px 短线（横 + 竖），默认隐藏，SetFilled(true) 才点亮。
            slot.Corners = new Image[4][];
            for (int ci = 0; ci < 4; ci++)
            {
                bool left = ci == 0 || ci == 3;
                bool top = ci <= 1;
                float ax = left ? 0f : 1f;
                float ay = top ? 1f : 0f;
                var h = DdUiKit.NewImage(slot.Root, "CornerGoldH" + ci, new Vector2(ax, ay), new Vector2(ax, ay),
                    new Vector2(left ? 1.5f : -1.5f, top ? -1.5f : 1.5f), new Vector2(8f, 1.5f),
                    DdUiKit.NativePaletteLegacy.FrameHi, DdUiKit.RoundSprite(1f), Image.Type.Sliced, false);
                var v = DdUiKit.NewImage(slot.Root, "CornerGoldV" + ci, new Vector2(ax, ay), new Vector2(ax, ay),
                    new Vector2(left ? 1.5f : -1.5f, top ? -1.5f : 1.5f), new Vector2(1.5f, 8f),
                    DdUiKit.NativePaletteLegacy.FrameHi, DdUiKit.RoundSprite(1f), Image.Type.Sliced, false);
                slot.Corners[ci] = new Image[] { h, v };
                h.gameObject.SetActive(false);
                v.gameObject.SetActive(false);
            }

            slot.Label = DdUiKit.NativeText(slot.Root, "Label", new Vector2(0f, 2f),
                new Vector2(size.x, size.y - 8f), 11, labelColor, TextAnchor.MiddleCenter, false);

            slot.Indicator = DdUiKit.NewImage(slot.Root, "Indicator", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 1.5f), new Vector2(size.x - 6f, 3f), indicatorColor, DdUiKit.RoundSprite(1f),
                Image.Type.Sliced, false);
            slot.SetIndicator(indicatorColor, indicatorFill);

            slot.CornerBadge = DdUiKit.NativeText(slot.Root, "CornerBadge",
                new Vector2(size.x - 16f, 1f), new Vector2(14f, 14f), 10,
                DdUiKit.NativePaletteLegacy.Num, TextAnchor.UpperRight, false);
            if (slot.CornerBadge != null)
            {
                slot.CornerBadge.text = "";
                slot.CornerBadge.gameObject.SetActive(false);
            }

            slot.Button = slot.Root.gameObject.AddComponent<Button>();
            slot.Button.targetGraphic = slot.Bg;
            slot.Button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(0.76f, 0.76f, 0.76f, 1f),
                pressedColor = new Color(0.52f, 0.52f, 0.52f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };
            slot.Button.interactable = interactable;

            var hover = slot.Root.gameObject.AddComponent<DdHoverAdapter>();
            hover.PointerEntered = delegate (PointerEventData e) { if (slot.PointerEntered != null) slot.PointerEntered(e); };
            hover.PointerExited = delegate (PointerEventData e) { if (slot.PointerExited != null) slot.PointerExited(e); };
            return slot;
        }

        /// <summary>换 1px 金铜边框色（普通态 FrameWeak，高亮态 FrameHi；颜色为 sRGB，内部转线性并降到玻璃边档）。</summary>
        public void SetFrame(Color color)
        {
            if (Frame != null) Frame.color = DdUiKit.K(DdUiKit.WithAlpha(color, DdUiKit.NativePalette.GlassEdgeAlpha));
        }

        /// <summary>
        /// 给槽位底换图标（环预览用）：Sprite 走 Simple 拉伸铺进槽位，着色/透明度走 DdUiKit.K 线性化单源
        /// （禁裸 Color.white 直赋，防止亮度过冲）。只动 Bg，不碰边框/标签/指示条/角标；未建 Bg 直接跳过。
        /// </summary>
        public void SetIcon(Sprite sprite, Color tint)
        {
            if (Bg == null) return;
            Bg.sprite = sprite;
            Bg.type = Image.Type.Simple;
            Bg.color = DdUiKit.K(tint);
        }

        /// <summary>居中标签文本与颜色（sRGB，内部转线性；NativeText 回落 legacy 时 Label 为 null 静默跳过）。</summary>
        public void SetLabel(string text, Color color)
        {
            if (Label != null)
            {
                Label.text = text ?? "";
                Label.color = DdUiKit.K(color);
            }
        }

        /// <summary>居中标签字号。</summary>
        public void SetLabelFontSize(int fontSize)
        {
            if (Label != null) Label.fontSize = fontSize;
        }

        /// <summary>右上小角标文本（如 ↑；传空串或 null 时隐藏）。</summary>
        public void SetCornerBadge(string text, Color color)
        {
            if (CornerBadge == null) return;
            bool show = !string.IsNullOrEmpty(text);
            CornerBadge.gameObject.SetActive(show);
            if (show)
            {
                CornerBadge.text = text;
                CornerBadge.color = DdUiKit.K(color);
            }
        }

        /// <summary>底部细指示条：颜色（sRGB）+ 0..1 宽度占比（0 隐藏，1 满宽）。</summary>
        public void SetIndicator(Color color, float fill)
        {
            if (Indicator == null) return;
            float f = Mathf.Clamp01(fill);
            if (f <= 0.001f)
            {
                Indicator.gameObject.SetActive(false);
                return;
            }
            Indicator.gameObject.SetActive(true);
            Indicator.color = DdUiKit.K(color);
            float full = Root != null ? Mathf.Max(1f, Root.sizeDelta.x - 6f) : 1f;
            Indicator.rectTransform.sizeDelta = new Vector2(full * f, 3f);
        }

        /// <summary>槽位可点击性（置灰态同时压制 Button 悬停变色）。</summary>
        public void SetInteractive(bool interactable)
        {
            if (Button != null) Button.interactable = interactable;
        }
    }

    /// <summary>
    /// 侧向悬停 Tooltip 浮窗原语：暗底金边圆角小面板 + 标题/正文两行文本。
    /// 用法：DdUiKit.NewTooltip 创建 → SetContent 更新内容 → ShowNear(目标 RectTransform) 侧向防出屏定位 → Hide 隐藏。
    /// </summary>
    public sealed class DdTooltip : MonoBehaviour
    {
        private RectTransform _root;
        private TMP_Text _title;
        private TMP_Text _body;
        private Vector2 _size;

        /// <summary>创建并初始化一个 Tooltip（GameObject 初始处于隐藏状态）。</summary>
        public static DdTooltip Create(Transform parent, string name, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            var tip = go.AddComponent<DdTooltip>();
            tip.Build(size);
            go.SetActive(false);
            return tip;
        }

        private void Build(Vector2 size)
        {
            _size = size;
            _root = (RectTransform)transform;
            _root.anchorMin = new Vector2(0.5f, 0.5f);
            _root.anchorMax = new Vector2(0.5f, 0.5f);
            _root.pivot = new Vector2(0.5f, 0.5f);
            _root.sizeDelta = size;

            // S4 换皮：边框 = 原版选中框（selection_frame，九宫格）；底 = 原版信息木纹板（woodpanel_info_180）。
            var border = DdUiKit.NewImage(_root, "Border", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 8f, size.y + 8f), DdUiKit.NativePaletteLegacy.FrameHi, DdUiKit.TooltipFrameSprite(),
                Image.Type.Sliced, false);
            border.transform.SetAsFirstSibling();
            // Tooltip 浮窗绝不拦截射线（M6-08）：拦截会与悬停槽的 PointerEnter/Exit 竞争、
            // 导致移开鼠标后 tooltip 仍 pinned，并吞掉其下方区域的原生点击。底/边均 raycastTarget=false。
            var tipBg = DdUiKit.NewImage(_root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                DdUiKit.NativePaletteLegacy.White, DdUiKit.TooltipBgSprite(), Image.Type.Sliced, false);
            // 第 1 条（尘 2026-12-08）：与面板大底同源 litpanel，Tooltip 也要跟随昼夜——
            // 它挂在原版 InventoryGui 的 ScreenSpaceOverlay Canvas 根下；Custom/LitGui 取的是全局
            // _SunColor/_AmbientColor（原版制作面板就在同一张 Overlay 画布上用同材质随昼夜变色），
            // 与画布渲染模式无关，因此 Overlay 下同样吃全局光照。共享材质只读（见 ApplyLitPanelMaterial 头注）。
            DdUiKit.ApplyLitPanelMaterial(tipBg);

            const float titleH = 24f;
            const float inset = 12f;
            // S4：标题/正文改 NativeText（雅黑）；标题金 Num、正文 BodyText；字号沿用历史 15/13
            _title = DdUiKit.NativeText(_root, "Title", new Vector2(inset, 10f),
                new Vector2(size.x - inset * 2f, titleH), 15,
                DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleLeft, false);
            if (_title != null)
            {
                _title.textWrappingMode = TextWrappingModes.NoWrap;
                _title.overflowMode = TextOverflowModes.Ellipsis;
            }
            _body = DdUiKit.NativeText(_root, "Body", new Vector2(inset, 10f + titleH + 4f),
                new Vector2(size.x - inset * 2f, size.y - titleH - 26f), 13,
                DdUiKit.NativePaletteLegacy.BodyText, TextAnchor.UpperLeft, false);
        }

        /// <summary>更新标题与正文内容（size 为创建时固定值，长正文自动换行、超出部分按创建尺寸裁剪）。</summary>
        public void SetContent(string title, string body)
        {
            if (_title != null) _title.text = title ?? "";
            if (_body != null) _body.text = body ?? "";
        }

        /// <summary>在目标 RectTransform 旁侧显示 Tooltip（目标在屏幕右半区则放到其左侧，反之右侧）。</summary>
        public void ShowNear(RectTransform target)
        {
            if (target == null) return;
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(null, target.position);
            ShowAt(screenPos);
        }

        /// <summary>在指定屏幕像素坐标旁侧显示 Tooltip，并把最终位置钳制在画布范围内防出屏。</summary>
        public void ShowAt(Vector2 screenPos)
        {
            if (_root == null) return;
            gameObject.SetActive(true);

            var canvas = _root.GetComponentInParent<Canvas>();
            var canvasRect = canvas != null ? canvas.transform as RectTransform : null;
            if (canvasRect == null)
            {
                _root.anchoredPosition = Vector2.zero;
                return;
            }

            Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPos, cam, out local))
            {
                local = Vector2.zero;
            }

            float side = screenPos.x <= Screen.width * 0.5f ? 1f : -1f;
            Vector2 pos = local + new Vector2(side * (_size.x * 0.5f + 14f), 0f);

            Rect rect = canvasRect.rect;
            float halfW = _size.x * 0.5f + 8f;
            float halfH = _size.y * 0.5f + 8f;
            pos.x = Mathf.Clamp(pos.x, rect.xMin + halfW, rect.xMax - halfW);
            pos.y = Mathf.Clamp(pos.y, rect.yMin + halfH, rect.yMax - halfH);
            _root.anchoredPosition = pos;
        }

        /// <summary>隐藏 Tooltip（幂等）。</summary>
        public void Hide()
        {
            gameObject.SetActive(false);
        }

        /// <summary>Tooltip 当前是否可见。</summary>
        public bool IsVisible
        {
            get { return gameObject.activeSelf; }
        }
    }

    /// <summary>
    /// 标准拖拽适配器：把 Unity EventSystem 的拖拽接口转发为可订阅回调，
    /// 供工单 04/05 的九槽换位、卡片拖放等场景直接复用（无需手写射线/轮询）。
    /// 用法：go.AddComponent&lt;DdDragAdapter&gt;() 后订阅 BeginDragging / Dragging / EndDragging / Dropped。
    /// </summary>
    public sealed class DdDragAdapter : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
    {
        /// <summary>开始拖拽（携带起始指针数据）。</summary>
        public Action<PointerEventData> BeginDragging;

        /// <summary>拖拽中逐帧回调。</summary>
        public Action<PointerEventData> Dragging;

        /// <summary>结束拖拽。</summary>
        public Action<PointerEventData> EndDragging;

        /// <summary>有拖拽物释放到本组件所在物体上。</summary>
        public Action<PointerEventData> Dropped;

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (BeginDragging != null) BeginDragging(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Dragging != null) Dragging(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (EndDragging != null) EndDragging(eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (Dropped != null) Dropped(eventData);
        }
    }

    /// <summary>
    /// 标准悬停适配器：把 Unity EventSystem 的指针进出转发为可订阅回调，
    /// 与 <see cref="DdTooltip"/> 搭配实现「悬停弹 Tooltip、移出隐藏」。
    /// 用法：go.AddComponent&lt;DdHoverAdapter&gt;() 后订阅 PointerEntered / PointerExited。
    /// </summary>
    public sealed class DdHoverAdapter : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>指针进入本物体。</summary>
        public Action<PointerEventData> PointerEntered;

        /// <summary>指针离开本物体。</summary>
        public Action<PointerEventData> PointerExited;

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (PointerEntered != null) PointerEntered(eventData);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (PointerExited != null) PointerExited(eventData);
        }
    }

    // ============================================================================================
    // M4 工单 04 切片 C：属性页原生卡片与明细行原语（NativeStatCard / NativeResistCard / NativeDetailRow）
    // 严格遵循 NativePalette 深灰石质底（#1B1F22→#101315）与 Unity 6 TMP 零警告规范
    // （enableAutoSizing=false + textWrappingMode=NoWrap），全部经 DdUiKit.K() 转线性。
    // ============================================================================================

    /// <summary>
    /// 原生属性数值卡：支持主卡（数值 + 标签紧凑双行）与次卡（大数值 + 标签 + 脚注三层结构）。
    /// </summary>
    public sealed class NativeStatCard
    {
        public RectTransform Root;
        public Image Frame;
        public Image Bg;
        public TMP_Text ValueLabel;
        public TMP_Text TitleLabel;
        public TMP_Text NoteLabel;

        /// <summary>创建主卡（紧凑双行：上核心黄数值 + 下暖金橙标签）。</summary>
        public static NativeStatCard CreatePrimary(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int valueFontSize = 13,
            int titleFontSize = 10)
        {
            return CreateInternal(parent, name, pos, size, hasNote: false, valueFontSize, titleFontSize, 9);
        }

        /// <summary>创建次卡（三层结构：大数值 + 标签 + 底部灰金脚注）。</summary>
        public static NativeStatCard CreateSecondary(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int valueFontSize = 16,
            int titleFontSize = 11,
            int noteFontSize = 9)
        {
            return CreateInternal(parent, name, pos, size, hasNote: true, valueFontSize, titleFontSize, noteFontSize);
        }

        private static NativeStatCard CreateInternal(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            bool hasNote,
            int valueFontSize,
            int titleFontSize,
            int noteFontSize)
        {
            var card = new NativeStatCard();
            var panel = NativePanelCard.Create(parent, name, pos, size, 0.42f);
            card.Root = panel.Root;
            card.Frame = panel.Frame;
            card.Bg = panel.Bg;

            float pad = 4f;
            float innerW = Mathf.Max(16f, size.x - pad * 2f);
            if (!hasNote)
            {
                float valH = Mathf.Max(14f, size.y * 0.50f);
                float titleH = Mathf.Max(12f, size.y - valH - 4f);
                card.ValueLabel = CreateSingleLineText(card.Root, "Value",
                    new Vector2(pad, 3f), new Vector2(innerW, valH), valueFontSize,
                    DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleCenter, TextOverflowModes.Overflow);
                card.TitleLabel = CreateSingleLineText(card.Root, "Title",
                    new Vector2(pad, valH + 1f), new Vector2(innerW, titleH), titleFontSize,
                    DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleCenter, TextOverflowModes.Ellipsis);
            }
            else
            {
                float valH = Mathf.Max(18f, size.y * 0.44f);
                float titleH = Mathf.Max(13f, size.y * 0.24f);
                float noteH = Mathf.Max(12f, size.y - valH - titleH - 6f);
                card.ValueLabel = CreateSingleLineText(card.Root, "Value",
                    new Vector2(pad, 3f), new Vector2(innerW, valH), valueFontSize,
                    DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleCenter, TextOverflowModes.Overflow);
                card.TitleLabel = CreateSingleLineText(card.Root, "Title",
                    new Vector2(pad, valH + 2f), new Vector2(innerW, titleH), titleFontSize,
                    DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleCenter, TextOverflowModes.Ellipsis);
                card.NoteLabel = CreateSingleLineText(card.Root, "Note",
                    new Vector2(pad, valH + titleH + 3f), new Vector2(innerW, noteH), noteFontSize,
                    DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleCenter, TextOverflowModes.Ellipsis);
            }
            return card;
        }

        public void SetData(string value, string title, string note = null)
        {
            if (ValueLabel != null) ValueLabel.text = value ?? "";
            if (TitleLabel != null) TitleLabel.text = title ?? "";
            if (NoteLabel != null)
            {
                string n = note ?? "";
                NoteLabel.text = n;
                NoteLabel.gameObject.SetActive(n.Length > 0);
            }
        }

        public void SetFrame(Color color)
        {
            if (Frame != null) Frame.color = DdUiKit.K(DdUiKit.WithAlpha(color, DdUiKit.NativePalette.GlassEdgeAlpha));
        }

        private static TMP_Text CreateSingleLineText(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor align,
            TextOverflowModes overflow)
        {
            var tmp = DdUiKit.NativeText(parent, name, pos, size, fontSize, color, align, false);
            if (tmp != null)
            {
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = overflow;
            }
            return tmp;
        }
    }

    /// <summary>
    /// 原生抗性卡（4×2 网格单元）：
    /// 左上简称/小标 + 右上核心百分比（#FFCE00）+ 左下系全名（#FFB75B）+ 右下上限（ / 60%，#C0B291）。
    /// 下行两文本在水平方向物理互斥并强制 NoWrap，保证全名与上限绝不重叠、绝不折行。
    /// </summary>
    public sealed class NativeResistCard
    {
        public RectTransform Root;
        public Image Frame;
        public Image Bg;
        public TMP_Text TagLabel;
        public TMP_Text ValueLabel;
        public TMP_Text NameLabel;
        public TMP_Text CapLabel;

        public static NativeResistCard Create(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int tagFontSize = 10,
            int valueFontSize = 14,
            int bottomFontSize = 10)
        {
            var card = new NativeResistCard();
            var panel = NativePanelCard.Create(parent, name, pos, size, 0.45f);
            card.Root = panel.Root;
            card.Frame = panel.Frame;
            card.Bg = panel.Bg;

            float topH = Mathf.Max(18f, size.y * 0.48f);
            float tagW = Mathf.Clamp(size.x * 0.24f, 18f, 26f);
            card.TagLabel = CreateLine(card.Root, "Tag", new Vector2(6f, 3f), new Vector2(tagW, topH - 2f),
                tagFontSize, DdUiKit.NativePaletteLegacy.Label, TextAnchor.MiddleLeft, TextOverflowModes.Overflow);

            float valX = 6f + tagW + 2f;
            float valW = Mathf.Max(20f, size.x - valX - 6f);
            card.ValueLabel = CreateLine(card.Root, "Value", new Vector2(valX, 2f), new Vector2(valW, topH),
                valueFontSize, DdUiKit.NativePaletteLegacy.Num, TextAnchor.MiddleRight, TextOverflowModes.Overflow);

            // 下行：左系全名与右上限严格分栏 + 2px 安全隙，防止任何分辨率下重叠或折行
            float botH = Mathf.Max(14f, size.y * 0.36f);
            float botY = Mathf.Max(topH + 1f, size.y - botH - 3f);
            float inner = Mathf.Max(24f, size.x - 10f);
            float capW = Mathf.Clamp(inner * 0.40f, 34f, 46f);
            float nameW = Mathf.Max(16f, inner - capW - 2f);
            int capFontSize = Mathf.Max(8, bottomFontSize - 1);

            card.NameLabel = CreateLine(card.Root, "Name", new Vector2(5f, botY), new Vector2(nameW, botH),
                bottomFontSize, DdUiKit.NativePaletteLegacy.Accent, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis);
            card.CapLabel = CreateLine(card.Root, "Cap", new Vector2(5f + nameW + 2f, botY), new Vector2(capW, botH),
                capFontSize, DdUiKit.NativePaletteLegacy.DimText, TextAnchor.MiddleRight, TextOverflowModes.Overflow);

            return card;
        }

        public void SetData(string shortTag, string valueText, string nameText, string capText)
        {
            if (TagLabel != null) TagLabel.text = shortTag ?? "";
            if (ValueLabel != null) ValueLabel.text = valueText ?? "";
            if (NameLabel != null) NameLabel.text = nameText ?? "";
            if (CapLabel != null) CapLabel.text = capText ?? "";
        }

        private static TMP_Text CreateLine(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            Color color,
            TextAnchor align,
            TextOverflowModes overflow)
        {
            var tmp = DdUiKit.NativeText(parent, name, pos, size, fontSize, color, align, false);
            if (tmp != null)
            {
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = overflow;
            }
            return tmp;
        }
    }

    /// <summary>
    /// 原生明细列表行：左键名（#FFFFFF）+ 中小字注记（#C0B291）+ 右数值（#FFB75B 右对齐），
    /// 无粗框分隔线，干净通透，支持滚动复用与动态显隐。
    /// </summary>
    public sealed class NativeDetailRow
    {
        public RectTransform Root;
        public Image ZebraBg;
        public RectTransform NameSlot;
        public RectTransform NoteSlot;
        public RectTransform ValueSlot;
        public TMP_Text NameLabel;
        public TMP_Text NoteLabel;
        public TMP_Text ValueLabel;

        public static NativeDetailRow Create(
            Transform parent,
            string name,
            float height = 24f,
            int fontSize = 11,
            int noteFontSize = 9)
        {
            var row = new NativeDetailRow();
            row.Root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, height);

            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            row.ZebraBg = DdUiKit.NewImage(row.Root, "Bg", new Vector2(0f, 0f), new Vector2(1f, 1f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Color(1f, 1f, 1f, 0f), null, Image.Type.Simple, false);
            row.ZebraBg.rectTransform.offsetMin = Vector2.zero;
            row.ZebraBg.rectTransform.offsetMax = Vector2.zero;

            // 底实测 #79705F 中灰（不是浅色）⇒ 方向是「提亮」而非「压黑」：名字列 White 4.89:1 不动，
            // 备注列 2.36→4.37、数值列 2.83→4.54（原 DimText/Accent 在这块底上不达标）。
            row.NameLabel = CreateAnchoredSlot(row.Root, "Name", 0f, 0.34f, 6f, 2f,
                fontSize, DdUiKit.NativePaletteLegacy.White, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis, out row.NameSlot);
            row.NoteLabel = CreateAnchoredSlot(row.Root, "Note", 0.34f, 0.74f, 2f, 4f,
                noteFontSize, DdUiKit.NativePaletteLegacy.DetailNoteText, TextAnchor.MiddleLeft, TextOverflowModes.Ellipsis, out row.NoteSlot);
            row.ValueLabel = CreateAnchoredSlot(row.Root, "Value", 0.74f, 1f, 2f, 6f,
                fontSize, DdUiKit.NativePaletteLegacy.DetailValueText, TextAnchor.MiddleRight, TextOverflowModes.Ellipsis, out row.ValueSlot);

            return row;
        }

        public void SetData(string name, string value, string note, bool altRow)
        {
            bool hasNote = !string.IsNullOrEmpty(note);
            if (NameSlot != null)
            {
                NameSlot.anchorMax = new Vector2(hasNote ? 0.34f : 0.74f, 1f);
            }
            if (NoteSlot != null) NoteSlot.gameObject.SetActive(hasNote);
            if (NameLabel != null) NameLabel.text = name ?? "";
            if (NoteLabel != null) NoteLabel.text = note ?? "";
            if (ValueLabel != null) ValueLabel.text = value ?? "";
            if (ZebraBg != null)
            {
                ZebraBg.color = DdUiKit.K(altRow ? new Color(1f, 1f, 1f, 0.025f) : new Color(1f, 1f, 1f, 0f));
            }
        }

        public void SetVisible(bool visible)
        {
            if (Root != null && Root.gameObject.activeSelf != visible)
            {
                Root.gameObject.SetActive(visible);
            }
        }

        private static TMP_Text CreateAnchoredSlot(
            Transform parent,
            string name,
            float xMin,
            float xMax,
            float leftPad,
            float rightPad,
            int fontSize,
            Color color,
            TextAnchor align,
            TextOverflowModes overflow,
            out RectTransform slotRt)
        {
            slotRt = DdUiKit.NewRect(parent, name + "Slot", new Vector2(xMin, 0f), new Vector2(xMax, 1f), new Vector2(0.5f, 0.5f));
            slotRt.offsetMin = new Vector2(leftPad, 0f);
            slotRt.offsetMax = new Vector2(-rightPad, 0f);

            var tmp = DdUiKit.NativeText(slotRt, name, Vector2.zero, Vector2.zero, fontSize, color, align, false);
            if (tmp != null)
            {
                StretchFull(tmp.rectTransform);
                tmp.enableAutoSizing = false;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = overflow;
                return tmp;
            }

            if (slotRt.childCount > 0)
            {
                var fallbackRt = slotRt.GetChild(slotRt.childCount - 1) as RectTransform;
                if (fallbackRt != null) StretchFull(fallbackRt);
            }
            return null;
        }

        private static void StretchFull(RectTransform rt)
        {
            if (rt == null) return;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
