using System;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // 原版血条金盾（ShieldHP）覆盖层：外圈 2px 金框 + 中间高透明金色薄纱（内含鎏金流光）+ 金色区顶部盾值数字
    //   - holder 挂到 Hud.m_healthBarFast.m_bar.parent（与填充条同级的容器），
    //     宽度 = 原版血条容器宽 × (盾剩余 / 最大生命)，高度 = 原版血条填充条高；
    //   - 六个子物体按创建序渲染（UGUI 兄弟序 = 绘制序，自底向上）：
    //       Text（盾值数字，垫底）→ Fill（高透明金色薄纱）→ SheenHalo → SheenMid → SheenCore → Border（空心金框，最上层）；
    //   - 流光层 v3 是三张 RawImage + 程序斜光带贴图（DdUiKit.SheenTexture(前缘指数, 后缘指数, 条纹, 斜向)），
    //     三层视差叠出层次感，贴图非对称 + 斜向 = SSR 卡面那种斜掠高光；
    //     uvRect.x 与 alpha 由一个 ShieldSheenFlow 组件每帧推进（相位/缓动/呼吸/闪光算式单源在 ShieldSheenRules）；
    //     方向按「血条局部 +X 在屏幕竖轴的投影」建层时算定；
    //   - 盾值数字走**世界空间摆放**（LayoutTextUpright）：holder 所在子树在 prefab 里带 Z 轴旋转
    //     （本机原版血条竖放 → 数字继承旋转会横躺 90°），故每轮 Tick 把数字世界旋转钉成 identity，
    //     再用血条轨道（bar.parent）的包围盒定横向基准、金色区（holder）的包围盒定竖向基准
    //     → 正立 + 轨道水平居中 + 贴金色区上沿（远离条底的原版血量数字）；
    //   - 盾值 ≤0：holder 整体隐藏 **且数字文本清空**（历史缺陷：数字曾与条平级独立显隐，
    //     盾归零后残留上一次的数值 60；数字现挂 holder 下随 holder 隐藏，仍显式清空 text 双保险）；
    //   - 色彩一律经 DdUiKit.K() 线性化——走 NewText / NewImage / NewHollowImage 工厂即自动满足；
    //   - 不修改 Hud.UpdateHealth 原版显示逻辑，不 patch 原版 TMP 血量数字（只避让，不动它）。
    // 真实符号已反射核实：m_healthBarFast / m_healthBarSlow（GuiBar，public RectTransform m_bar），
    // 不是 m_healthFast / m_healthSlow；本层不引用任何 TMP。
    // ============================================================================================
    public static class ShieldBarOverlay
    {
        private static Hud s_boundHud;
        private static GameObject s_holder;
        private static RectTransform s_holderRect;
        private static RectTransform s_fill;
        private static Text s_text;

        /// <summary>三层流光共用的驱动组件（挂 holder 本体；Rebuild 重建，旧实例随旧 holder 一起销毁）。</summary>
        private static ShieldSheenFlow s_sheenFlow;

        /// <summary>
        /// 上一次 Tick 读到的盾值：用于判「盾值上升」→ 触发获盾闪光。
        /// 隐藏时归零（HideHolder），否则下次现身会把「0 → 盾值」误判成获盾、白闪一下。
        /// </summary>
        private static float s_lastShield;

        /// <summary>
        /// Tick 异常告警闩（仓库 once 闩范式：s_loggedXxx 布尔）：宿主按 0.15s 节流调用 Tick，
        /// Rebuild 新增贴图生成面后，同一异常会以约 6.7 行/秒灌满日志。首条写完整消息，之后静默。
        /// 刻意不另设计数器：本类唯一对外输出 DebugInfo() 的四字段格式被 dd_shieldbar / 回归 F05 逐字锁死，
        /// 无处消费的计数器会变成死字段（“写了没人调”）。
        /// </summary>
        private static bool s_tickErrorLogged;

        /// <summary>
        /// 血条轨道世界包围盒的四角缓存：GetWorldCorners 需要一个 Vector3[4]，Tick 按 0.15s 节流调用，
        /// 复用同一数组避免每帧 GC（主线程单路调用，无并发）。顺序无保证，消费方必须四角全取 min/max。
        /// </summary>
        private static readonly Vector3[] s_trackCorners = new Vector3[4];

        /// <summary>
        /// 金色区域（holder，随盾量伸缩的那层）世界包围盒的四角缓存：与 <see cref="s_trackCorners"/> 同理复用，
        /// 盾值数字的竖向基准（金色区上沿 = max Y）从这里取。顺序无保证，消费方必须四角全取 min/max。
        /// </summary>
        private static readonly Vector3[] s_holderCorners = new Vector3[4];

        // ---------- 视觉常量（标注「端内验收微调项」者，观感以真机截图为准） ----------

        /// <summary>外圈金框线宽（像素）——端内验收微调项。</summary>
        private const float ShieldBorderThickness = 2f;

        /// <summary>金框/薄纱圆角半径（像素）：原版血条高约 12~16px，取 4 与仓库 UI 金框圆角口径一致——端内验收微调项。</summary>
        private const float ShieldCornerRadius = 4f;

        /// <summary>中间金色薄纱起步不透明度 0.18（必须能透出下层原版血条，禁调成实心）——端内验收微调项。</summary>
        private const float ShieldFillAlpha = 0.18f;

        /// <summary>盾值数字字号（贴近原版血量数字观感；PIL 实测 14px 数字在 ≤14px 条高下顶出条顶，12 更稳）——端内验收微调项。</summary>
        private const int ShieldTextFontSize = 12;

        /// <summary>盾值数字从金色区域上沿往下内缩（像素），防数字顶出金框上沿——端内验收微调项。</summary>
        private const float ShieldTextTopOffset = 2f;

        // ---------- 三层流光参数（v3）：halo = 宽而暗的底晕，mid = 中间金带，core = 窄白热的斜掠高光 ----------
        // 每层一组：贴图参数（前缘指数 lead + 后缘指数 trail + 条纹强度 streak + 斜向 slope）+ 滚动周期 + 相位偏移 + 色调与基准 alpha。
        // lead/trail 分工（已定案，见 DdUiKit.SheenTexture 注释）：lead 侧 = 流动方向前方 = 锐利光头；trail 侧 = 后方长拖尾。
        //   指数越大 = 越陡越窄，越小 = 越缓越长 → mid/core 取 lead 大、trail 小，画成彗星形；两者相等则退化为对称光带（halo）。
        // 逐项标注「端内验收微调项」：改观感只动这里，不碰建层代码。

        /// <summary>halo 前缘指数：1.4 很宽的一层柔晕，只做底子不抢主带——端内验收微调项。</summary>
        private const float SheenHaloLeadExponent = 1.4f;

        /// <summary>halo 后缘指数：1.4 与 lead 相同 → 对称柔晕（光池不该有方向感）——端内验收微调项。</summary>
        private const float SheenHaloTrailExponent = 1.4f;

        /// <summary>halo 细条纹强度：0.10 极轻，接近纯柔晕——端内验收微调项。</summary>
        private const float SheenHaloStreak = 0.1f;

        /// <summary>halo 斜向系数：0 = 不斜（它只是底池，斜了反而抢 core 的斜掠感）——端内验收微调项。</summary>
        private const float SheenHaloSlope = 0f;

        /// <summary>halo 扫完一轮的秒数：3.0 最慢（三层里最稳的底子）——端内验收微调项。</summary>
        private const float SheenHaloPeriod = 3f;

        /// <summary>halo 相位偏移：0——端内验收微调项。</summary>
        private const float SheenHaloPhaseOffset = 0f;

        /// <summary>halo 色相对 NativePalette.Gold 的倍率：0.85 压成暗金，垫底不抢中层——端内验收微调项。</summary>
        private const float SheenHaloGoldScale = 0.85f;

        /// <summary>halo 基准 alpha：0.12 几乎只是一层暖光——端内验收微调项。</summary>
        private const float SheenHaloAlpha = 0.12f;

        /// <summary>mid 前缘指数：7.0 流动方向前方收得急 → 亮带前端是锐利光头——端内验收微调项。</summary>
        private const float SheenMidLeadExponent = 7f;

        /// <summary>mid 后缘指数：2.5 后方衰减缓 → 拉出一条长拖尾（彗星尾，越长越拖）——端内验收微调项。</summary>
        private const float SheenMidTrailExponent = 2.5f;

        /// <summary>mid 细条纹强度：0.30 已能看出金丝——端内验收微调项。</summary>
        private const float SheenMidStreak = 0.3f;

        /// <summary>mid 斜向系数：0.35（V 走完 0→1 时 U 平移 0.35 个周期），看得出斜但不夸张——端内验收微调项。</summary>
        private const float SheenMidSlope = 0.35f;

        /// <summary>mid 扫完一轮的秒数：2.0（中速）——端内验收微调项。</summary>
        private const float SheenMidPeriod = 2f;

        /// <summary>mid 相位偏移：0.37（与 halo 错开，避免三层叠成一波）——端内验收微调项。</summary>
        private const float SheenMidPhaseOffset = 0.37f;

        /// <summary>mid 色相对 Gold 的提亮倍率：1.05 略提亮，峰值处比金框亮一档——端内验收微调项。</summary>
        private const float SheenMidBrighten = 1.05f;

        /// <summary>mid 基准 alpha：0.30——端内验收微调项。</summary>
        private const float SheenMidAlpha = 0.3f;

        /// <summary>core 前缘指数：12 前方最锐（极陡一刀切 = 白热亮头，几乎无渐入）——端内验收微调项。</summary>
        private const float SheenCoreLeadExponent = 12f;

        /// <summary>core 后缘指数：1.2 后方极缓 → 窄亮芯带后面拖一条很长的高光尾，SSR 卡面那种高光——端内验收微调项。</summary>
        private const float SheenCoreTrailExponent = 1.2f;

        /// <summary>core 细条纹强度：0.80 强条纹，近看能数出金丝在流动——端内验收微调项。</summary>
        private const float SheenCoreStreak = 0.8f;

        /// <summary>core 斜向系数：0.55 三层里最斜，斜掠感主要来自这一层——端内验收微调项。</summary>
        private const float SheenCoreSlope = 0.55f;

        /// <summary>core 扫完一轮的秒数：1.4（最快，形成视差；真机上若觉得太快，先调这一项）——端内验收微调项。</summary>
        private const float SheenCorePeriod = 1.4f;

        /// <summary>core 相位偏移：0.71——端内验收微调项。</summary>
        private const float SheenCorePhaseOffset = 0.71f;

        /// <summary>core 色 = Gold 向白 lerp 的比例：0.65 得偏白热的金，核心带比金框更白更亮——端内验收微调项。</summary>
        private const float SheenCoreWhitening = 0.65f;

        /// <summary>core 基准 alpha：0.55（三层里最亮）——端内验收微调项。</summary>
        private const float SheenCoreAlpha = 0.55f;

        /// <summary>获盾闪光触发阀：盾值比上次增加超过它（绝对量）才算「上升」，容忍再生/浮点抖动——端内验收微调项。</summary>
        private const float ShieldBurstEpsilon = 0.01f;

        /// <summary>
        /// 横放/竖放判别死区：血条局部 +X 在屏幕竖轴上的投影绝对值小于它，视为血条在屏幕上横放
        /// （局部 +X 与屏幕竖轴无关）→ 固定左→右流动——端内验收微调项。
        /// </summary>
        private const float SheenAxisDeadZone = 0.1f;

        /// <summary>
        /// 外圈金框色：取仓库原生亮金单源 DdUiKit.NativePaletteLegacy.Gold（0.95,0.83,0.52），alpha 抬到不透明。
        /// 不用 PanelGold（0.92,0.55,0.20）——那个偏橙红，真机上看像橙边而非金边。
        /// </summary>
        private static readonly Color ShieldBorderColor =
            new Color(DdUiKit.NativePaletteLegacy.Gold.r, DdUiKit.NativePaletteLegacy.Gold.g, DdUiKit.NativePaletteLegacy.Gold.b, 1f);

        /// <summary>中间薄纱色：同一亮金单源 + ShieldFillAlpha（高透明）。</summary>
        private static readonly Color ShieldFillColor =
            new Color(DdUiKit.NativePaletteLegacy.Gold.r, DdUiKit.NativePaletteLegacy.Gold.g, DdUiKit.NativePaletteLegacy.Gold.b, ShieldFillAlpha);

        /// <summary>
        /// halo 色：同一亮金单源 × SheenHaloGoldScale（压暗成暗金）+ SheenHaloAlpha。
        /// 分量 &gt;1 不必在此钳制——NewRawImage 内部走的 K() 会逐个钳到 [0,1]（单源口径不破）。
        /// </summary>
        private static readonly Color ShieldSheenHaloColor = new Color(
            DdUiKit.NativePaletteLegacy.Gold.r * SheenHaloGoldScale,
            DdUiKit.NativePaletteLegacy.Gold.g * SheenHaloGoldScale,
            DdUiKit.NativePaletteLegacy.Gold.b * SheenHaloGoldScale,
            SheenHaloAlpha);

        /// <summary>mid 色：亮金单源 × SheenMidBrighten（略提亮）+ SheenMidAlpha。</summary>
        private static readonly Color ShieldSheenMidColor = new Color(
            DdUiKit.NativePaletteLegacy.Gold.r * SheenMidBrighten,
            DdUiKit.NativePaletteLegacy.Gold.g * SheenMidBrighten,
            DdUiKit.NativePaletteLegacy.Gold.b * SheenMidBrighten,
            SheenMidAlpha);

        /// <summary>core 色：亮金单源向纯白 lerp SheenCoreWhitening（白金）+ SheenCoreAlpha。</summary>
        private static readonly Color ShieldSheenCoreColor = new Color(
            Mathf.Lerp(DdUiKit.NativePaletteLegacy.Gold.r, 1f, SheenCoreWhitening),
            Mathf.Lerp(DdUiKit.NativePaletteLegacy.Gold.g, 1f, SheenCoreWhitening),
            Mathf.Lerp(DdUiKit.NativePaletteLegacy.Gold.b, 1f, SheenCoreWhitening),
            SheenCoreAlpha);

        /// <summary>盾值数字色：亮暖白（仿原版血量数字的亮度）。</summary>
        private static readonly Color ShieldTextColor = new Color(1f, 0.96f, 0.82f, 1f);

        /// <summary>盾值数字深投影色（与描边一起营造原版血量数字的立体感）。</summary>
        private static readonly Color ShieldTextShadowColor = new Color(0f, 0f, 0f, 0.75f);

        /// <summary>每帧（宿主按 0.15s HUD 节流调用）：幂等建层 + 按 ShieldHP 实时刷新显隐/宽度/文本。</summary>
        public static void Tick(Player player, SoulState soul)
        {
            try
            {
                if (player == null || soul == null)
                {
                    HideHolder();
                    return;
                }

                Hud hud = Hud.instance;
                if (hud == null || hud.m_healthBarFast == null || hud.m_healthBarFast.m_bar == null)
                {
                    HideHolder();
                    return;
                }

                if (s_boundHud != hud || s_holder == null)
                {
                    Rebuild(hud);
                    if (s_holder == null) return;
                }

                // 显隐/比例/文本同源判定（Core 纯函数）：盾 ≤0 时 Visible=false 且 Text=""，
                // 隐藏分支不留任何可复现的残留数字。
                float shield = DdBuffs.Get(soul, StatusStat.ShieldHP);
                HudViewModel.ShieldHudView view =
                    HudViewModel.ComputeShieldHud(shield, player.GetMaxHealth());
                if (!view.Visible)
                {
                    HideHolder();
                    return;
                }

                if (!s_holder.activeSelf) s_holder.SetActive(true);

                RectTransform bar = hud.m_healthBarFast.m_bar;
                RectTransform parent = bar.parent as RectTransform;
                if (parent == null) return;

                float width = Mathf.Max(0f, parent.rect.width * view.FillRatio);
                // holder 宽 = 盾宽（空心金框按 (0,0)-(1,1) 跟随 holder 拉伸）；薄纱自身宽 = 盾宽
                // （新盾值黑盒探针 barWidth 读的正是 s_fill.rect.width，非拉伸锚点下它恒等于 sizeDelta.x）
                if (s_holderRect != null) s_holderRect.sizeDelta = new Vector2(width, s_holderRect.sizeDelta.y);
                if (s_fill != null) s_fill.sizeDelta = new Vector2(width, s_fill.sizeDelta.y);
                if (s_text != null) s_text.text = view.Text;

                // 数字世界空间正立摆放：必须排在宽度刷新之后（holder 改宽会连带挪动子节点世界位置，
                // 每轮重摆一次自愈）；详见 LayoutTextUpright 注释
                LayoutTextUpright(parent);

                // 获盾闪光：盾值比上次上升（超过阈值，容忍再生/浮点抖动）→ 重置流光闪光计时。
                // 放在 Tick 末尾、且放在所有提前 return 之后：只有真正刷新过一层的一帧才更新基线，
                // 中途异常时基线不前进，下一帧仍能识别出「盾变多了」。
                if (s_sheenFlow != null && shield > s_lastShield + ShieldBurstEpsilon) s_sheenFlow.Burst();
                s_lastShield = shield;
            }
            catch (Exception e)
            {
                // once 闩：只告警首条（详见 s_tickErrorLogged 声明处注释），不随 0.15s 节流刷屏
                if (!s_tickErrorLogged)
                {
                    s_tickErrorLogged = true;
                    DouluoPlugin.Log.LogWarning("ShieldBarOverlay tick failed: " + e.Message);
                }
            }
        }

        /// <summary>
        /// 盾值数字的世界空间正立摆放（不依赖父节点朝向 —— 横躺 90° 缺陷的根治点）。
        /// 背景：holder 挂在原版血条轨道子树下，该子树在 prefab 里带 Z 轴旋转（本机原版血条呈竖直），
        /// 数字作为其子物体会继承旋转 → 屏幕上横躺；原版血量数字是 TMP 且在另一个未旋转节点下 → 正立。
        /// 做法（每轮 Tick 刷新盾值时调用，宽度更新之后）：
        ///   a) 世界旋转钉成 Quaternion.identity（world 语义，与父节点旋转解耦，这是本修核心）；
        ///   b) **双包围盒**：横向基准取血条轨道（bar.parent）——宽度与水平中心都在整条血条上算，
        ///      不随盾量缩窄而漂移；竖向基准取金色区域（holder，随盾量伸缩的那层）——数字贴它的上沿；
        ///   c) 尺寸 = 轨道包围盒宽高 ÷ 自身 lossyScale 分量绝对值（分量 &lt;1e-4 视为 1，防 0 缩放除爆）；
        ///   d) 世界位置 = 轨道包围盒水平中心 + 金色区包围盒最大 Y 往下内缩 ShieldTextTopOffset×|lossyScale.y|。
        /// 结果：数字正立、水平居中于整条血条、竖向贴着金色区域上沿（远离条底的原版血量数字）。
        /// 高度为何取轨道而非 holder：轨道包围盒才是金框实际覆盖的框内可用空间，holder 只随盾量在横向上伸缩，
        /// 取轨道高度排版框恒足；文本已开 Overflow（VerticalWrapMode.Overflow），两者都不会裁字。
        /// 包围盒为四角 min/max 聚合（GetWorldCorners 顺序无保证）；轴对齐包围盒在 0/90/180/270° 下
        /// 仍是屏幕轴对齐，故横向/竖向血条都成立——宽度不假设 &gt; 高度，也不写死 -90° 角度补偿。
        /// </summary>
        private static void LayoutTextUpright(RectTransform track)
        {
            if (s_text == null || track == null) return;
            RectTransform textRect = s_text.rectTransform;

            // a) 世界正立：与父节点旋转解耦（防退回“继承旋转 → 横躺”的旧行为）
            textRect.rotation = Quaternion.identity;

            // b1) 横向基准：血条轨道世界包围盒（四角全取 min/max；血条可能是竖的，宽高都不做大小假设）
            track.GetWorldCorners(s_trackCorners);
            float minX = s_trackCorners[0].x;
            float maxX = s_trackCorners[0].x;
            float minY = s_trackCorners[0].y;
            float maxY = s_trackCorners[0].y;
            for (int i = 1; i < s_trackCorners.Length; i++)
            {
                if (s_trackCorners[i].x < minX) minX = s_trackCorners[i].x;
                if (s_trackCorners[i].x > maxX) maxX = s_trackCorners[i].x;
                if (s_trackCorners[i].y < minY) minY = s_trackCorners[i].y;
                if (s_trackCorners[i].y > maxY) maxY = s_trackCorners[i].y;
            }

            // b2) 竖向基准：金色区域（holder）世界包围盒顶沿；holder 缺失时退回轨道顶沿（整条血条的顶）
            float topY = maxY;
            if (s_holderRect != null)
            {
                s_holderRect.GetWorldCorners(s_holderCorners);
                topY = s_holderCorners[0].y;
                for (int i = 1; i < s_holderCorners.Length; i++)
                {
                    if (s_holderCorners[i].y > topY) topY = s_holderCorners[i].y;
                }
            }

            // lossyScale 分量绝对值 + 0 保护：世界尺寸 = 本地尺寸 × 缩放分量
            Vector3 scale = textRect.lossyScale;
            float sx = Mathf.Abs(scale.x) < 1e-4f ? 1f : Mathf.Abs(scale.x);
            float sy = Mathf.Abs(scale.y) < 1e-4f ? 1f : Mathf.Abs(scale.y);

            textRect.pivot = new Vector2(0.5f, 1f);
            // 尺寸按轨道世界包围盒反算本地尺寸（文字容器铺满轨道，靠 TextAnchor.UpperCenter 顶部居中）
            textRect.sizeDelta = new Vector2((maxX - minX) / sx, (maxY - minY) / sy);

            // d) 世界摆放：轨道水平中心 + 金色区上沿往下内缩一档（内缩量按世界量换算，父节点缩放越大字顶越往下）
            textRect.position = new Vector3(
                (minX + maxX) * 0.5f,
                topY - ShieldTextTopOffset * sy,
                s_trackCorners[0].z);
        }

        /// <summary>
        /// 隐藏金框/薄纱/数字（整体 SetActive(false)）并清空盾值文本。
        /// 数字虽已挂 holder 之下、随 holder 一起隐藏，仍显式清空 text：原版血量数字是 TMP、不归本层管，
        /// 本层任何残留都会直接叠印在血条上（盾归零后残留「60」的历史缺陷即由此而来）。
        /// 同时把获盾闪光基线归零：否则重新出现时「0 → 盾值」会被误判成获盾、白闪一下。
        /// </summary>
        private static void HideHolder()
        {
            if (s_text != null) s_text.text = string.Empty;
            if (s_holder != null && s_holder.activeSelf) s_holder.SetActive(false);
            s_lastShield = 0f;
        }

        /// <summary>
        /// 工单 09 黑盒探针只读输出：金盾覆盖层显隐 / 填充宽度 / 盾值文本 / 当前 ShieldHP。
        /// 不新建任何 UI、不改变世界状态；隐藏态（或覆盖层尚未 Tick 过）barWidth 一律回退 0，绝不输出陈旧宽度。
        /// 字段与语义保持不变（端内回归 F05 与 dd_shieldbar 强依赖此格式）。
        /// </summary>
        public static string DebugInfo()
        {
            float shield = 0f;
            try
            {
                var p = Player.m_localPlayer;
                if (p != null)
                {
                    var soul = SoulState.Ensure(p);
                    if (soul != null) shield = DdBuffs.Get(soul, StatusStat.ShieldHP);
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("ShieldBarOverlay debug read failed: " + e.Message);
            }
            bool visible = s_holder != null && s_holder.activeSelf;
            float width = visible && s_fill != null ? s_fill.rect.width : 0f;
            string text = s_text != null ? s_text.text : "";
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "barVisible={0} barWidth={1:0.0} barText={2} shield={3:0.0}",
                visible, width, text, shield);
        }

        // ---------- dd_uiprobe 面板级只读探针（B2，静态宿主；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe 面板级探针：holder 是否已创建（静态类无 Instance，规格 §2.4 落点块）。</summary>
        public static bool ProbePresent { get { return s_holder != null; } }

        /// <summary>dd_uiprobe 面板级探针：已绑定 Hud 且 holder 存在。</summary>
        public static bool ProbeBuilt { get { return s_boundHud != null && s_holder != null; } }

        /// <summary>dd_uiprobe 面板级探针：holder 是否激活（与 DebugInfo 同源）。</summary>
        public static bool ProbeShown { get { return s_holder != null && s_holder.activeSelf; } }

        /// <summary>dd_uiprobe 面板级探针：金盾填充宽度像素（隐藏态回退 0，与 DebugInfo 的 barWidth 同口径）。</summary>
        public static float ProbeWidth
        {
            get { return s_holder != null && s_holder.activeSelf && s_fill != null ? s_fill.rect.width : 0f; }
        }

        /// <summary>dd_uiprobe 面板级探针：盾值文本（未建返回空串）。</summary>
        public static string ProbeText { get { return s_text != null ? s_text.text : ""; } }

        /// <summary>dd_uiprobe 面板级探针：宿主根节点（holder GO；未建返回 null）。</summary>
        public static GameObject ProbeRoot { get { return s_holder; } }

        /// <summary>dd_uiprobe 面板级探针：无自建 Canvas（层序 inherited，规格 §2.4 行 17）⇒ 恒 null。</summary>
        public static Canvas ProbeCanvas { get { return null; } }

        private static void Rebuild(Hud hud)
        {
            s_boundHud = null;
            s_holder = null;
            s_holderRect = null;
            s_fill = null;
            s_text = null;
            s_sheenFlow = null;
            s_lastShield = 0f;

            RectTransform bar = hud.m_healthBarFast.m_bar;
            RectTransform parent = bar.parent as RectTransform;
            if (parent == null) return;

            // holder：纯 RectTransform 容器（无 Image、不绘制任何东西），尺寸 = 盾宽 × 原版血条填充条高；
            // 沿用填充条的锚点/枢轴保证像素级对齐，anchoredPosition 必须归零（否则整层被静默位移）
            var go = new GameObject("DouluoDalu_ShieldOverlay");
            go.transform.SetParent(parent, false);
            go.layer = parent.gameObject.layer;

            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = bar.anchorMin;
            rt.anchorMax = bar.anchorMax;
            rt.pivot = bar.pivot;
            rt.anchoredPosition = Vector2.zero;
            // 高度来源防御退路：反编译证原版 GuiBar 只写横向 m_bar.sizeDelta.x，纵向 sizeDelta 可能为 0
            // （实际高度由 prefab 拉伸锚点给定）。裸读 sizeDelta.y 会得到 0 → 薄纱/金框整层高 0 看不见。
            // 只有 sizeDelta.y 是有效正值才采信，否则回退已布局 rect.height。
            float height = bar.sizeDelta.y > 0.5f ? bar.sizeDelta.y : bar.rect.height;
            rt.sizeDelta = new Vector2(0f, height);

            // 1) 盾值数字：最先创建 = 渲染垫底，压在薄纱与金框之下
            //    （UGUI 居中铁律：anchor 与 pivot 必须同步改成 0.5，只改其中一处会居中偏左；
            //      竖向同理——数字贴金色区上沿，故 anchor/pivot 同步取顶中 (0.5,1)，偏移为负=往下内缩）；
            //    尺寸不在建层期决定——Tick 里 LayoutTextUpright 按轨道/金色区双世界包围盒覆盖，故此处先给 0
            var text = DdUiKit.NewText(
                rt,
                "DouluoDalu_ShieldText",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -ShieldTextTopOffset),
                Vector2.zero,
                ShieldTextFontSize,
                ShieldTextColor,
                TextAnchor.UpperCenter,
                HorizontalWrapMode.Overflow,
                VerticalWrapMode.Overflow,
                false);
            DdUiKit.AddOutline(text, 0.85f);
            AddShadow(text);
            text.gameObject.layer = go.layer; // 子节点层拷贝：防原版 HUD 画布走相机层掩码时被剔除

            // 2) 中间高透明金色薄纱：左缘起锚、宽度随盾量，圆角与金框同半径（能透出下层原版血条）
            var fill = DdUiKit.NewImage(
                rt,
                "DouluoDalu_ShieldFill",
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                Vector2.zero,
                new Vector2(0f, height),
                ShieldFillColor,
                DdUiKit.RoundSprite(ShieldCornerRadius),
                Image.Type.Sliced,
                false);
            fill.gameObject.layer = go.layer;

            // 2b) 条内鎏金流光 v3：halo/mid/core 三层视差斜掠光，皆在薄纱之上、金框之下（RawImage + 程序斜光带贴图 + uvRect 滚动）
            //     创建序即绘制序：halo 垫底、core 最上；三层都拉伸铺满 holder，随盾量伸缩自动跟随；
            //     贴图沿 U 是无缝周期斜光带（峰值两侧不同指数 = 非对称、slope 沿 V 平移 = 斜向，含整数倍细条纹），
            //     uvRect 宽取 1 → 一条光带横跨整条护盾条；纵向管状衰减让上下边缘全透明，顺带盖掉矩形层在圆角处的直角溢出。
            var halo = CreateSheenLayer(rt, "DouluoDalu_ShieldSheenHalo", ShieldSheenHaloColor,
                SheenHaloLeadExponent, SheenHaloTrailExponent, SheenHaloStreak, SheenHaloSlope);
            var mid = CreateSheenLayer(rt, "DouluoDalu_ShieldSheenMid", ShieldSheenMidColor,
                SheenMidLeadExponent, SheenMidTrailExponent, SheenMidStreak, SheenMidSlope);
            var core = CreateSheenLayer(rt, "DouluoDalu_ShieldSheenCore", ShieldSheenCoreColor,
                SheenCoreLeadExponent, SheenCoreTrailExponent, SheenCoreStreak, SheenCoreSlope);
            // 三层共用一个驱动组件，挂在 holder 本体：holder 隐藏时 Update 自然停，不用另判显隐
            var sheenFlow = go.AddComponent<ShieldSheenFlow>();
            // 方向建层时一次算定：血条子树在 prefab 里带 Z 轴旋转（本机原版血条竖放 → 局部 +X = 屏幕上方），
            // 取投影的原始分量再进 Core 换算符号（Mathf.Sign 会丢掉幅值，让 |·|<0.1 的横放死区失效）；
            // 符号推导见 ShieldSheenRules.UvScrollSign：uvRect.x 递增 = 光带朝局部 -X 移动。
            float localRightScreenY = rt.TransformDirection(Vector3.right).y;
            float sheenScrollSign = ShieldSheenRules.UvScrollSign(localRightScreenY, SheenAxisDeadZone);
            sheenFlow.Bind(ShieldSheenFlow.SlotHalo, halo, SheenHaloPeriod, SheenHaloPhaseOffset, sheenScrollSign);
            sheenFlow.Bind(ShieldSheenFlow.SlotMid, mid, SheenMidPeriod, SheenMidPhaseOffset, sheenScrollSign);
            sheenFlow.Bind(ShieldSheenFlow.SlotCore, core, SheenCorePeriod, SheenCorePhaseOffset, sheenScrollSign);
            s_sheenFlow = sheenFlow;

            // 3) 外圈空心金框（最上层）：程序生成的中心透明九宫格贴图，Sliced 拉伸时边框像素厚度不变形
            var border = DdUiKit.NewHollowImage(
                rt,
                "DouluoDalu_ShieldBorder",
                new Vector2(0f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                Vector2.zero,
                ShieldBorderColor,
                ShieldCornerRadius,
                ShieldBorderThickness,
                false);
            border.gameObject.layer = go.layer;

            s_boundHud = hud;
            s_holder = go;
            s_holderRect = rt;
            s_fill = fill.rectTransform;
            s_text = text;
            go.SetActive(false);
        }

        /// <summary>
        /// 建一层流光 RawImage（三层共用本工厂，差异只在名字 / 颜色 / 贴图四参）：
        ///   - 拉伸铺满 holder：anchor (0,0)-(1,1) + 锚点偏移与尺寸全零 → 随盾量伸缩自动跟随；
        ///   - 贴图走 DdUiKit.SheenTexture(前缘指数, 后缘指数, 条纹强度, 斜向) 的参数化缓存（同一参数组只生成一张，绝不每帧新建）；
        ///   - uvRect 初始 (0,0,1,1)：宽取 1 = 一条光带横跨整条护盾条；
        ///   - 继承 holder 层：防原版 HUD 画布走相机层掩码时子节点被剔除；
        ///   - raycastTarget 由工厂默认 false（流光绝不抢鼠标）。
        /// </summary>
        private static RawImage CreateSheenLayer(
            RectTransform parent, string name, Color color,
            float leadExponent, float trailExponent, float streakAmount, float slope)
        {
            RawImage layer = DdUiKit.NewRawImage(
                parent,
                name,
                new Vector2(0f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                Vector2.zero,
                color);
            layer.texture = DdUiKit.SheenTexture(leadExponent, trailExponent, streakAmount, slope);
            layer.uvRect = new Rect(0f, 0f, 1f, 1f);
            layer.gameObject.layer = parent.gameObject.layer;
            return layer;
        }

        /// <summary>盾值数字加深色投影（仿原版血量数字：亮色字 + 深描边 + 深投影），颜色同走 K() 线性化口径。</summary>
        private static void AddShadow(Text t)
        {
            if (t == null) return;
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = DdUiKit.K(ShieldTextShadowColor);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
        }
    }
}
