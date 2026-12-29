using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 常驻领域 / 陷阱 / 引导 · 旋转法阵特效 的纯核心规则层（Slice 1）。
    // 纯核心：零 Unity / BepInEx / Harmony / Jotunn 引用，netstandard2.1 兼容，xUnit 直接编译断言。
    //
    // 本文件只放**常量真源 + 纯函数**：
    //   ① 类型 → 骨架键；② 元素 → 徽章键；③ 粒子配额；④ 引导进度 → 缩放；
    //   ⑤ 层参数常量（转速 / 自转 / 公转 / 月相网格段数 / 淡出 / 粒子上限）；
    //   ⑥ 外圈魂环年份色解析（单源 = MonsterYearColorRules.RingBodyRgb，万年档走提亮下限）。
    //
    // ⚠ 元素色表**不在这里新建**：元素 tint 色仍由 Unity 侧唯一单源 `SkillProjectiles.ElementColor` 提供；
    //   本类只做「元素名 → 徽章键 / 元素词」映射，不复制第二份色表。
    // ============================================================================================

    /// <summary>
    /// 旋转法阵的视觉常量与纯规则（领域 / 陷阱 / 引导）。全部为视觉/只读口径：
    /// 改这里不影响任何伤害、时长、扣魂或选敌行为。
    /// </summary>
    public static class ZoneCircleRules
    {
        // ---------------- ① 类型 → 骨架键（3 族：领域 / 陷阱 / 引导；Slice 13 加瞬时 3 入口） ----------------

        public const string SkeletonZoneKey = "skeleton_zone";
        public const string SkeletonTrapKey = "skeleton_trap";
        public const string SkeletonChannelKey = "skeleton_channel";
        public const string SkeletonLineKey = "skeleton_line";
        public const string SkeletonConeKey = "skeleton_cone";
        /// <summary>自身法阵骨架键（2026-12-22 尘拍板：support 预设 → 自身法阵，八瓣莲花阵图）。</summary>
        public const string SkeletonSelfKey = "skeleton_self";

        /// <summary>
        /// 宿主类型 → 骨架键：zone→skeleton_zone / trap→skeleton_trap / channel→skeleton_channel。
        /// Slice 13 瞬时范围：instant→skeleton_zone（复用领域骨架）/ line→skeleton_line / cone→skeleton_cone。
        /// 2026-12-22 自身法阵：self→skeleton_self（仅本地自己视角、support 预设专用）。
        /// 未知或 null 返回 null（调用侧决定不画骨架，不静默冒充某族）。
        /// </summary>
        public static string SkeletonKey(string kind)
        {
            if (kind == null) return null;
            switch (kind)
            {
                case "zone": return SkeletonZoneKey;
                case "trap": return SkeletonTrapKey;
                case "channel": return SkeletonChannelKey;
                case "instant": return SkeletonZoneKey;
                case "line": return SkeletonLineKey;
                case "cone": return SkeletonConeKey;
                case "self": return SkeletonSelfKey;
            }
            return null;
        }

        /// <summary>
        /// Slice 13：瞬时范围形状 → 法阵 kind（单一真源，渲染层不另写 switch）：
        /// Circle→"instant"（复用领域骨架，无日月层）/ Line→"line" / Cone→"cone"；None 或越界返回 null（不画）。
        /// </summary>
        public static string InstantSkeletonKind(AimShapeKind shape)
        {
            switch (shape)
            {
                case AimShapeKind.Circle: return "instant";
                case AimShapeKind.Line: return "line";
                case AimShapeKind.Cone: return "cone";
            }
            return null;
        }

        // ---------------- ② 元素 → 徽章键（4 元素 + 1 中性兜底） ----------------

        public const string EmblemFireKey = "emblem_fire";
        public const string EmblemFrostKey = "emblem_frost";
        public const string EmblemLightningKey = "emblem_lightning";
        public const string EmblemPoisonKey = "emblem_poison";
        public const string EmblemNeutralKey = "emblem_neutral";

        /// <summary>
        /// 元素名 → 元素徽章键：fire/frost/lightning/poison 各归其图；其余（含空值、非四元素物理类、
        /// 未知词）一律回退中性兜底 emblem_neutral（与 SkillProjectiles.ElementColor 的缺省口径一致）。
        /// </summary>
        public static string ElementBadgeKey(string element)
        {
            switch (element)
            {
                case "fire": return EmblemFireKey;
                case "frost": return EmblemFrostKey;
                case "lightning": return EmblemLightningKey;
                case "poison": return EmblemPoisonKey;
            }
            return EmblemNeutralKey;
        }

        // ---------------- ②b 元素纹层（本地自己视角叠加纹样；四元素之外无纹层） ----------------

        public const string ElementOverlayFireKey = "element_fire";
        public const string ElementOverlayFrostKey = "element_frost";
        public const string ElementOverlayLightningKey = "element_lightning";
        public const string ElementOverlayPoisonKey = "element_poison";

        /// <summary>元素纹层基准 alpha（叠在骨架层之上、日月/徽章之下；元素色 tint）。</summary>
        public const float ElementOverlayAlpha = 0.9f;

        /// <summary>元素纹层自转速度（度/秒）；渲染侧取负，与骨架外层（+10°/s）反向转。</summary>
        public const float ElementOverlayDegPerSecond = 8f;

        /// <summary>
        /// 元素名 → 元素纹层键：fire/frost/lightning/poison 各归其图；空/中性/未知 → null（不叠纹层）。
        /// 仅本地自己视角使用；远端队友简化样式不叠元素纹层。
        /// </summary>
        public static string ElementOverlayKey(string element)
        {
            switch (element)
            {
                case "fire": return ElementOverlayFireKey;
                case "frost": return ElementOverlayFrostKey;
                case "lightning": return ElementOverlayLightningKey;
                case "poison": return ElementOverlayPoisonKey;
            }
            return null;
        }

        // ---------------- ②c 远端（队友端）青蓝简化样式（2026-12-20 尘拍板） ----------------

        /// <summary>远端（队友端）法阵/外圈统一青蓝色 R 通道（青蓝简化版：只骨架双层反向转 + 外圈环带，无纹层/徽章/日月）。</summary>
        public const float TeammateColorR = 0.44f;

        /// <summary>远端（队友端）青蓝色 G 通道。</summary>
        public const float TeammateColorG = 0.85f;

        /// <summary>远端（队友端）青蓝色 B 通道。</summary>
        public const float TeammateColorB = 1.0f;

        // ---------------- ③ 飘落粒子配额（帽优先；单帽 = 全场 60、每域先 20） ----------------

        /// <summary>全场粒子总上限（哨兵：活动域 ≤ 3 时每域 20；>3 时按域数摊薄）。</summary>
        public const int ParticleCapTotal = 60;

        /// <summary>每域粒子基准数（单域 / 少域时封顶值）。</summary>
        public const int ParticlesPerZone = 20;

        /// <summary>每域保底（activeZoneCount &gt; 60 时总帽允许被破，每域仍保 1 颗，不归零）。</summary>
        public const int ParticleMinPerZone = 1;

        /// <summary>
        /// 每域粒子配额 = clamp(floor(60 / max(1, activeZoneCount)), 1, 20)。
        /// 帽优先：n=4→15、n=15→4、n=60→1；n&gt;60 时 floor 为 0 ⇒ 钳到 1 颗保底
        /// （极端情形总帽被破，属既定裁定：不因拥挤让领域完全没有粒子）。
        /// 计数主体 = 粒子层自己的活动账本（只计「领域」，不给陷阱/引导）。
        /// </summary>
        public static int PerZoneParticleCount(int activeZoneCount)
        {
            int n = activeZoneCount < 1 ? 1 : activeZoneCount;
            int raw = ParticleCapTotal / n;
            if (raw < ParticleMinPerZone) return ParticleMinPerZone;
            if (raw > ParticlesPerZone) return ParticlesPerZone;
            return raw;
        }

        // ---------------- ④ 引导进度 → 法阵缩放（单一真源 ChannelProgress01，钳 [0,1]） ----------------

        /// <summary>
        /// 引导型法阵缩放系数 = Clamp01(progress01)：直接复用 <see cref="ChannelRangeRules.Clamp01"/>，
        /// 不写第二份钳制/判据（进度异常兜底：NaN→0，负→0，超 1→1）。
        /// progress = 1 时法阵直径 = 外圈真实最大范围（不缩尺寸、不造假象）。
        /// </summary>
        public static float ScaleForProgress(float progress01)
        {
            return ChannelRangeRules.Clamp01(progress01);
        }

        // ---------------- ⑤ 层参数常量（数值初值见 design.md §6，全部可调） ----------------

        /// <summary>外骨架层转速（度/秒，顺时针，正方向由渲染侧约定）。</summary>
        public const float OuterSkeletonDegPerSecond = 10f;

        /// <summary>
        /// 外圈边界环带（本地/远端 DdZoneBoundaryVfx + 引导 Circle 外圈环带）自转速度（度/秒）。
        /// 符号在渲染侧取负（与骨架外层 OuterSkeletonDegPerSecond 正向相反；与内层反向同向即可）——
        /// 尘要求「最外圈魂环与内部特效反着转」。
        /// </summary>
        public const float BoundaryRingDegPerSecond = 10f;

        /// <summary>内骨架层转速（度/秒，逆时针；与外层反向旋转）。</summary>
        public const float InnerSkeletonDegPerSecond = 18f;

        /// <summary>太阳自转周期（秒/圈；固定居中自转，仅领域）。</summary>
        public const float SunSpinPeriodSeconds = 25f;

        /// <summary>月亮公转周期（秒/圈；绕太阳圆轨道，仅领域）。</summary>
        public const float MoonOrbitPeriodSeconds = 10f;

        /// <summary>
        /// 实时月相网格每弧段数（Slice 12：弃贴图帧轮播改连续动态网格）：椭圆弧与右半圆弧各 N 段，
        /// 顶点数 = 1 + 2×(N+1)（含中心占位）；每帧只改顶点 u = k·√(1-v²)，连续平滑无帧率。
        /// </summary>
        public const int MoonMeshSegments = 24;

        /// <summary>实时月相暗底满圆剪影 alpha 系数（旧贴图 0.08 底盘的等价物：新月时仍留淡剪影）。</summary>
        public const float MoonShadowAlpha = 0.08f;

        /// <summary>结束淡出时长（秒；唯一允许的「脱离宿主的离场尾」，实现放新文件 ZoneCircleVfx.cs）。</summary>
        public const float FadeOutSeconds = 0.5f;

        // ---------------- ⑤b 法阵层几何 / 透明度常量（Slice 2 渲染组件单源，全部可调） ----------------

        /// <summary>贴地微抬（米）：叠在 RangeVfxBudgetRules.GroundGapMeters 之上，防与边界 torus 管体相交 z-fighting。</summary>
        public const float CircleGroundLiftMeters = 0.02f;

        /// <summary>内骨架层相对外层的缩放（单位圆盘 ±1 语义：外层 = 真实半径，直径 2r；内层反向旋转）。</summary>
        public const float SkeletonInnerScale = 0.68f;

        /// <summary>太阳盘半径 / 宿主真实半径（仅领域；0.20 较初值 0.18 略放大，中心留空后日轮环带内缘 0.54×0.20=0.108R 正好包住徽章）。</summary>
        public const float SunScale = 0.20f;

        /// <summary>月亮公转轨道半径 / 宿主真实半径（仅领域）。</summary>
        public const float MoonOrbitRadiusFactor = 0.50f;

        /// <summary>月亮盘半径 / 宿主真实半径（仅领域；0.13 较初值 0.085 放大约 1.5×，仍小于太阳盘 SunScale 0.20）。</summary>
        public const float MoonScale = 0.13f;

        /// <summary>领域：元素徽章半径 / 宿主真实半径（叠在太阳中心，约太阳内圈；0.13 较初值 0.11 放大，火焰更清楚）。</summary>
        public const float BadgeZoneScale = 0.13f;

        /// <summary>陷阱 / 引导：元素徽章半径 / 宿主真实半径（居中）。</summary>
        public const float BadgeCenteredScale = 0.30f;

        /// <summary>骨架层基准 alpha（元素色 tint 的 alpha）。</summary>
        public const float SkeletonAlpha = 0.85f;

        /// <summary>元素徽章基准 alpha。</summary>
        public const float BadgeAlpha = 0.95f;

        /// <summary>太阳层基准 alpha。</summary>
        public const float SunAlpha = 0.90f;

        /// <summary>月亮层基准 alpha。</summary>
        public const float MoonAlpha = 0.80f;

        // ---------------- ⑤c 飘落粒子常量（Slice 4a，全部可调） ----------------

        /// <summary>粒子出生高度下界（米，相对领域中心贴地面）。</summary>
        public const float ParticleSpawnHeightMinMeters = 4.0f;

        /// <summary>粒子出生高度上界（米）。</summary>
        public const float ParticleSpawnHeightMaxMeters = 6.0f;

        /// <summary>粒子下落速度下界（米/秒，慢速像下雪）。</summary>
        public const float ParticleFallSpeedMinMetersPerSecond = 0.6f;

        /// <summary>粒子下落速度上界（米/秒）。</summary>
        public const float ParticleFallSpeedMaxMetersPerSecond = 1.2f;

        /// <summary>粒子左右摆动的幅度（米）。</summary>
        public const float ParticleSwayAmplitudeMeters = 0.12f;

        /// <summary>粒子左右摆动的频率（Hz）。</summary>
        public const float ParticleSwayHz = 0.35f;

        /// <summary>粒子光点盘直径尺度（米；单位圆盘 ±1 ⇒ localScale=半径）。</summary>
        public const float ParticleDotScaleMeters = 0.10f;

        /// <summary>粒子水平出生半径因子（相对真实半径，留边保证摆动后也不越界）。</summary>
        public const float ParticleInnerRadiusFactor = 0.92f;

        /// <summary>引导圆法阵进度 0 时的起步 alpha（轻微淡入：alpha = min + (1-min)×progress）。</summary>
        public const float ChannelCircleFadeInMinAlpha = 0.25f;

        /// <summary>引导圆法阵径向软边揭幕：同心环数（ringCount × seg 网格，顶点色 alpha 环带渐变）。</summary>
        public const int ChannelRevealRings = 16;

        /// <summary>引导圆法阵径向软边揭幕：扇分段数（每环 seg 顶点；顶点/颜色预分配，零分配）。</summary>
        public const int ChannelRevealSegments = 48;

        /// <summary>引导圆法阵径向软边揭幕：软边宽度（r 归一化 0..1 上的渐变带宽度；无亮白前环）。</summary>
        public const float ChannelRevealSoftness = 0.22f;

        /// <summary>引导法阵徽章揭示起点（外层扫到本比例后徽章才开始淡入）。</summary>
        public const float ChannelBadgeRevealStart = 0.7f;

        /// <summary>
        /// 引导法阵径向顶点 alpha：alpha(r) = clip((p - r) / soft, 0, 1)，p 走 ScaleForProgress，
        /// r ∈ [0,1] 归一化半径；软边渐变无亮白前环。
        /// </summary>
        public static float ChannelRevealVertexAlpha(float reveal01, float radius01)
        {
            float p = ScaleForProgress(reveal01);
            float r = ChannelRangeRules.Clamp01(radius01);
            return ChannelRangeRules.Clamp01((p - r) / ChannelRevealSoftness);
        }

        /// <summary>
        /// 引导徽章揭示 alpha 系数：p≤0.7 为 0；p∈(0.7,1] 按 (p-0.7)/(1-0.7) 钳到 [0,1]；
        /// 单源 Clamp01 复用 ChannelRangeRules。
        /// </summary>
        public static float ChannelBadgeRevealAlpha(float reveal01)
        {
            float p = ScaleForProgress(reveal01);
            if (p <= ChannelBadgeRevealStart) return 0f;
            return ChannelRangeRules.Clamp01((p - ChannelBadgeRevealStart) / (1f - ChannelBadgeRevealStart));
        }

        // ---------------- ⑤d 法阵超载爆炸演出（Slice 11，陷阱引爆；全部可调，总 ~0.6s） ----------------

        /// <summary>阶段 1 蓄闪时长（秒）：亮度快速闪烁 + tint 向白色渐混 + 轻微缩放脉动。</summary>
        public const float OverloadBurstChargeSeconds = 0.28f;

        /// <summary>蓄闪方波频率（Hz；24Hz ≈ 半周期 0.5/24 ≈ 21ms）。</summary>
        public const float OverloadBurstFlickerHz = 24f;

        /// <summary>蓄闪闪暗时 alpha 下限（闪亮时 1.0，形成 1.0↔下限的方波）。</summary>
        public const float OverloadBurstFlickerMinAlpha = 0.35f;

        /// <summary>蓄闪结束时 tint 向纯白混入比例（0→本值）。</summary>
        public const float OverloadBurstWhiteningMax = 0.6f;

        /// <summary>蓄闪期轻微缩放脉动幅度（±比例）。</summary>
        public const float OverloadBurstChargeScalePulse = 0.03f;

        /// <summary>阶段 2 过曝白闪时长（秒）：tint 纯白、alpha=1、scale 1.0→1.10；本段起点触发爆炸演出。</summary>
        public const float OverloadBurstFlashSeconds = 0.12f;

        /// <summary>过曝白闪结束时的缩放倍率。</summary>
        public const float OverloadBurstFlashScale = 1.10f;

        /// <summary>阶段 3 爆散时长（秒）：alpha 1→0、scale →1.35，结束后自毁。</summary>
        public const float OverloadBurstScatterSeconds = 0.22f;

        /// <summary>爆散结束时的缩放倍率。</summary>
        public const float OverloadBurstScatterScale = 1.35f;

        /// <summary>闪白时刻外放冲击波（DdNovaRing）时长（秒）。</summary>
        public const float OverloadBurstShockwaveSeconds = 0.45f;

        // ---------------- ⑤e 瞬时范围「法阵即闪」动画常量（Slice 13；2026-12-22 停顿 0.10→1.0s，总 1.7s/1.65s） ----------------

        /// <summary>瞬时圆/扇展开时长（秒）：scale 0.15→1、alpha 0.5→1。</summary>
        public const float InstantFlashInSeconds = 0.20f;

        /// <summary>
        /// 瞬时范围展开后停留时长（秒；2026-12-22 尘拍板 0.10 → 1.0）；之后进 0.5s 淡出（复用 FadeOutSeconds）。
        /// 总时长：圆/扇 = 0.20 展开 + 1.0 停留 + 0.5 淡出 = 1.7s；线 = 0.15 + 1.0 + 0.5 = 1.65s。
        /// </summary>
        public const float InstantFlashHoldSeconds = 1.0f;

        /// <summary>瞬时圆/扇起始缩放倍率（展开起点）。</summary>
        public const float InstantFlashStartScale = 0.15f;

        /// <summary>瞬时范围起始 alpha 倍率（展开起点）。</summary>
        public const float InstantFlashStartAlpha = 0.5f;

        /// <summary>瞬时长条沿施法方向展开时长（秒）：长度 scale 0→1。</summary>
        public const float InstantLineExpandSeconds = 0.15f;

        /// <summary>
        /// 外圈边界环 / 引导圆外圈的地面窄槽花纹选桶（Slice 6 单一真源）：ringIndex 6 ⇒
        /// SoulRingGroundBandRules.BucketOf(6) == 桶 3（最窄桶 HalfWidth=0.02850）。
        /// 固定取该桶、不走 Pick*（不随玩家 cfg 显示风格漂移）。
        /// </summary>
        public const int BoundaryRingBucketIndex = 6;

        // ---------------- ⑤f 立体范围特效（2.2m 元素幕，仅本地瞬时圆/线/扇；全部可调） ----------------

        /// <summary>立体元素幕高度（米，纯可视；命中判定无高度限制）。</summary>
        public const float RangeVolumeHeight = 2.2f;

        /// <summary>起手涨开/推出时长（秒）。</summary>
        public const float RangeVolumeGrowSeconds = 0.18f;

        /// <summary>满幅保持滚动时长（秒；保持 = 淡出时长（尘拍板））。</summary>
        public const float RangeVolumeHoldSeconds = 0.50f;

        /// <summary>主幕淡出时长（秒）。</summary>
        public const float RangeVolumeFadeSeconds = 0.5f;

        /// <summary>地面余焰渐隐时长（秒；从主幕淡出起点开始计时）。</summary>
        public const float RangeVolumeEmberSeconds = 0.7f;

        /// <summary>拖尾残影相对主线的不透明度倍率（同网格、滞留一档相位）。</summary>
        public const float RangeVolumeTrailAlpha = 0.32f;

        /// <summary>拖尾相对主线的滞后时长（秒）。</summary>
        public const float RangeVolumeTrailLagSeconds = 0.10f;

        /// <summary>四元素主幕基准 alpha。</summary>
        public const float RangeVolumeBaseAlpha = 0.85f;

        /// <summary>无元素/中性兜底「通用微光幕」基准 alpha（低调用淡色）。</summary>
        public const float RangeVolumeNeutralAlpha = 0.5f;

        /// <summary>地面余焰基准 alpha 系数（乘在主幕基准 alpha 上）。</summary>
        public const float RangeVolumeEmberAlpha = 0.28f;

        /// <summary>元素环纹贴图 UV 半径带内缘（归一化半径，0=贴图中心、1=贴图边缘；实测环纹内容在 0.60~1.00）。</summary>
        public const float RangeVolumeUvRadiusMin = 0.60f;

        /// <summary>元素环纹贴图 UV 半径带外缘（对应幕墙顶部）。</summary>
        public const float RangeVolumeUvRadiusMax = 1.00f;

        /// <summary>直线墙宽度方向映射到环纹的一段角度弧总张角（度，±RangeVolumeLineArcDeg/2）。</summary>
        public const float RangeVolumeLineArcDeg = 120f;

        /// <summary>
        /// 远端立体范围特效直线宽度兵底（米）：远端载荷只带 Length/Radius/Angle 不带线宽，
        /// 正常由余留形状段 LingerB（与本地 Shape.Width 同源）携带；缺余留段（旧包/cfg 关余留）时回退本常量（仅视觉，不影响结算）。
        /// </summary>
        public const float RangeVolumeRemoteFallbackLineWidth = 1.0f;

        /// <summary>幕墙上下边缘羽化比例（高度归一化 0..1；底/顶行顶点色 alpha=0，内部两行=1）。</summary>
        public const float RangeVolumeEdgeFeather01 = 0.18f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 火：主层纹样竖向滚动速度（UV 单位/秒）。
        /// 整图 UV 偏移（SetTextureOffset）会把极坐标环带采样点移出半径带 0.30~0.50 ⇒ 圆/扇看不见；现改绕本地 Y 轴旋转（RangeVolumeSpinFireDegPerSec），本常量禁再消费。</summary>
        public const float RangeVolumeScrollFire = 1.8f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 火：第二层（拖尾层）错相较慢滚动速度（UV 单位/秒）；拖尾改角度/相位错开（RangeVolumeTrailAngleOffsetDeg）。</summary>
        public const float RangeVolumeScrollFireSecond = 1.1f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 冰：纹样横向慢流动速度（UV 单位/秒）；现改绕轴慢转（RangeVolumeSpinFrostDegPerSec）。</summary>
        public const float RangeVolumeScrollFrost = 0.22f;

        /// <summary>冰：低频呼吸明暗频率（Hz）。</summary>
        public const float RangeVolumeFrostBreathHz = 1.2f;

        /// <summary>冰：低频呼吸明暗深度（亮度 ±比例）。</summary>
        public const float RangeVolumeFrostBreathDepth = 0.25f;

        /// <summary>雷：随机跳相位（旋转角/摆动角）最短间隔（秒）。</summary>
        public const float RangeVolumeLightningJumpMinSeconds = 0.06f;

        /// <summary>雷：随机跳相位（旋转角/摆动角）最长间隔（秒）。</summary>
        public const float RangeVolumeLightningJumpMaxSeconds = 0.1f;

        /// <summary>雷：电弧触发最短间隔（秒）。</summary>
        public const float RangeVolumeLightningArcMinSeconds = 0.15f;

        /// <summary>雷：电弧触发最长间隔（秒）。</summary>
        public const float RangeVolumeLightningArcMaxSeconds = 0.4f;

        /// <summary>雷：电弧存活时长（秒）。</summary>
        public const float RangeVolumeLightningArcLifeSeconds = 0.07f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 毒：纹样竖向慢滚动速度（UV 单位/秒）；现改绕轴慢转（RangeVolumeSpinPoisonDegPerSec）。</summary>
        public const float RangeVolumeScrollPoison = 0.28f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 毒：纹样横向慢漂移幅度（UV 单位）；现改绕轴慢转（RangeVolumeSpinPoisonDegPerSec）。</summary>
        public const float RangeVolumePoisonDrift = 0.12f;

        /// <summary>[已退场 2026-12-22 · 仅留数值锚，已无消费点] 无元素/中性兜底「通用微光幕」慢滚动速度（UV 单位/秒）；现改绕轴慢转（RangeVolumeSpinNeutralDegPerSec）。</summary>
        public const float RangeVolumeScrollNeutral = 0.35f;

        /// <summary>圆幕绕本地 Y 轴旋转角速度（度/秒）：火（稍快）/冰/毒/中性；雷走随机跳角（RangeVolumeConeSwingLightningDeg）。
        /// 旋转不改动 UV，极坐标环带采样点始终留在贴图环带内（取代整图 UV 偏移）。</summary>
        public const float RangeVolumeSpinFireDegPerSec = 48f;

        /// <summary>圆幕旋转角速度（度/秒）· 冰。</summary>
        public const float RangeVolumeSpinFrostDegPerSec = 26f;

        /// <summary>圆幕旋转角速度（度/秒）· 毒。</summary>
        public const float RangeVolumeSpinPoisonDegPerSec = 20f;

        /// <summary>圆幕旋转角速度（度/秒）· 中性兜底通用微光幕。</summary>
        public const float RangeVolumeSpinNeutralDegPerSec = 16f;

        /// <summary>拖尾层相对主幕的固定角度错开（度；圆幕旋转相位错开，替代原 _uvTrail 偏移；低 alpha 与进度滞后另在别处）。</summary>
        public const float RangeVolumeTrailAngleOffsetDeg = 14f;

        /// <summary>扇面弧幕小幅摆动幅度（度）· 火（不整体慢转，避免弧幕偏离实际瞄准扇形）。</summary>
        public const float RangeVolumeConeSwingFireDeg = 4.5f;

        /// <summary>扇面弧幕摆动频率（Hz）· 火。</summary>
        public const float RangeVolumeConeSwingFireHz = 3.0f;

        /// <summary>扇面弧幕小幅摆动幅度（度）· 冰。</summary>
        public const float RangeVolumeConeSwingFrostDeg = 2.5f;

        /// <summary>扇面弧幕摆动频率（Hz）· 冰。</summary>
        public const float RangeVolumeConeSwingFrostHz = 0.9f;

        /// <summary>扇面弧幕小幅摆动幅度（度）· 毒。</summary>
        public const float RangeVolumeConeSwingPoisonDeg = 3.0f;

        /// <summary>扇面弧幕摆动频率（Hz）· 毒。</summary>
        public const float RangeVolumeConeSwingPoisonHz = 1.5f;

        /// <summary>扇面弧幕小幅摆动幅度（度）· 中性兜底通用微光幕。</summary>
        public const float RangeVolumeConeSwingNeutralDeg = 2.0f;

        /// <summary>扇面弧幕摆动频率（Hz）· 中性兜底通用微光幕。</summary>
        public const float RangeVolumeConeSwingNeutralHz = 0.8f;

        /// <summary>扇面（雷）：随机短促跳角幅度（度，±RangeVolumeConeSwingLightningDeg）。</summary>
        public const float RangeVolumeConeSwingLightningDeg = 5f;

        /// <summary>起手瞬间的起始 alpha 倍率（涨开期从本值升到 1）。</summary>
        public const float RangeVolumeGrowStartAlpha = 0.35f;

        /// <summary>幕墙水平分段数（圆=环向段数；直线=跨宽列数-1；扇=跨角段数）。</summary>
        public const int RangeVolumeSegments = 24;

        /// <summary>幕墙高度行数（底羽化 / 内下 / 内上 / 顶羽化 = 4 行，顶点色 alpha 渐变）。</summary>
        public const int RangeVolumeRows = 4;

        /// <summary>火：每帧亮度抖动下界（随机 0.7~1.3 倍闪烁）。</summary>
        public const float RangeVolumeFlickerFireMin = 0.7f;

        /// <summary>火：每帧亮度抖动上界。</summary>
        public const float RangeVolumeFlickerFireMax = 1.3f;

        /// <summary>雷：每帧强频闪亮度下界（随机 0.4~1.3）。</summary>
        public const float RangeVolumeFlickerLightningMin = 0.4f;

        /// <summary>雷：每帧强频闪亮度上界。</summary>
        public const float RangeVolumeFlickerLightningMax = 1.3f;

        /// <summary>火：火星小光点数量（8~12 个 quad 手推）。</summary>
        public const int RangeVolumeSparkCount = 10;

        /// <summary>冰：雪屑亮点数量。</summary>
        public const int RangeVolumeFrostMoteCount = 6;

        /// <summary>毒：毒泡数量。</summary>
        public const int RangeVolumePoisonBubbleCount = 7;

        /// <summary>小光点基础尺度（米；单位圆盘 ±1 乘 localScale）。</summary>
        public const float RangeVolumeSparkScaleMeters = 0.09f;

        /// <summary>小光点寿命下界（秒）。</summary>
        public const float RangeVolumeSparkLifeMinSeconds = 0.35f;

        /// <summary>小光点寿命上界（秒，1 秒内消失）。</summary>
        public const float RangeVolumeSparkLifeMaxSeconds = 0.9f;

        /// <summary>雷：锯齿电弧折线段数（每段一片细 quad）。</summary>
        public const int RangeVolumeArcSegments = 3;

        /// <summary>雷：电弧细条宽度（米）。</summary>
        public const float RangeVolumeArcThicknessMeters = 0.05f;

        /// <summary>火元素动法标识。</summary>
        public const string RangeVolumeMotionFire = "fire";
        /// <summary>冰元素动法标识。</summary>
        public const string RangeVolumeMotionFrost = "frost";
        /// <summary>雷元素动法标识。</summary>
        public const string RangeVolumeMotionLightning = "lightning";
        /// <summary>毒元素动法标识。</summary>
        public const string RangeVolumeMotionPoison = "poison";
        /// <summary>无元素/中性兜底「通用微光幕」动法标识。</summary>
        public const string RangeVolumeMotionNeutral = "neutral";

        /// <summary>
        /// 元素词 → 立体范围特效动法标识：fire/frost/lightning/poison 各归其动法；
        /// 空/中性/未知一律回退 neutral（通用微光幕）。
        /// </summary>
        public static string RangeVolumeMotion(string element)
        {
            switch (element)
            {
                case "fire": return RangeVolumeMotionFire;
                case "frost": return RangeVolumeMotionFrost;
                case "lightning": return RangeVolumeMotionLightning;
                case "poison": return RangeVolumeMotionPoison;
            }
            return RangeVolumeMotionNeutral;
        }

        /// <summary>
        /// 立体范围特效贴图键：四元素 → 元素纹层贴图（element_*）；无元素/中性/未知 → 回退该形状骨架贴图
        /// （Circle→skeleton_zone / Line→skeleton_line / Cone→skeleton_cone）；越界形状返回 null（不画）。
        /// </summary>
        public static string RangeVolumeTextureKey(string element, AimShapeKind shape)
        {
            switch (shape)
            {
                case AimShapeKind.Circle:
                case AimShapeKind.Line:
                case AimShapeKind.Cone:
                    break;
                default:
                    return null;
            }
            string overlay = ElementOverlayKey(element);
            if (overlay != null) return overlay;
            switch (shape)
            {
                case AimShapeKind.Circle: return SkeletonZoneKey;
                case AimShapeKind.Line: return SkeletonLineKey;
                case AimShapeKind.Cone: return SkeletonConeKey;
            }
            return null;
        }

        /// <summary>主幕基准 alpha：四元素 = RangeVolumeBaseAlpha；中性兜底 = 低调用 RangeVolumeNeutralAlpha。</summary>
        public static float RangeVolumeBaseAlphaFor(string element)
        {
            return RangeVolumeMotion(element) == RangeVolumeMotionNeutral ? RangeVolumeNeutralAlpha : RangeVolumeBaseAlpha;
        }

        /// <summary>该元素的小光点数量：火=RangeVolumeSparkCount / 冰=RangeVolumeFrostMoteCount / 毒=RangeVolumePoisonBubbleCount / 其余 0。</summary>
        public static int RangeVolumeSparkCountFor(string element)
        {
            switch (RangeVolumeMotion(element))
            {
                case RangeVolumeMotionFire: return RangeVolumeSparkCount;
                case RangeVolumeMotionFrost: return RangeVolumeFrostMoteCount;
                case RangeVolumeMotionPoison: return RangeVolumePoisonBubbleCount;
            }
            return 0;
        }

        /// <summary>立体范围特效总寿命（秒）= 起手 + 保持 + max(淡出, 余焰)；当前常量下 = 0.18+0.50+0.70 = 1.38s。</summary>
        public static float RangeVolumeTotalSeconds()
        {
            float tail = RangeVolumeEmberSeconds > RangeVolumeFadeSeconds ? RangeVolumeEmberSeconds : RangeVolumeFadeSeconds;
            return RangeVolumeGrowSeconds + RangeVolumeHoldSeconds + tail;
        }

        /// <summary>
        /// 元素环纹贴图极坐标 UV：角度（度）→ 环纹角度方向；height01（0=幕底、1=幕顶）→
        /// 环纹半径带 RangeVolumeUvRadiusMin..Max（归一化半径 × 0.5 转为贴图 UV 半径，贴图中心 0.5,0.5）。
        /// 零 Unity 依赖纯函数，供渲染侧建网格与离线规则测试共用。
        /// </summary>
        public static void RangeVolumeRingUv(float angleDeg, float height01, out float u, out float v)
        {
            float h = ChannelRangeRules.Clamp01(height01);
            float radius = (RangeVolumeUvRadiusMin + (RangeVolumeUvRadiusMax - RangeVolumeUvRadiusMin) * h) * 0.5f;
            double rad = angleDeg * (Math.PI / 180.0);
            u = 0.5f + (float)Math.Cos(rad) * radius;
            v = 0.5f + (float)Math.Sin(rad) * radius;
        }

        // ---------------- ⑥ 外圈魂环年份色（D14 + Q6）：单源 MonsterYearColorRules ----------------

        /// <summary>万年档的 RingTierIndex（MonsterScalingRules.RingTierIndex：10000 ≤ year &lt; 100000）。</summary>
        public const int FortuneTierIndex = 3;

        /// <summary>
        /// 万年档外圈提亮下限（Q6 尘拍：万年本体墨黑不可读，外圈专用提亮暗紫灰）。
        /// 仅用于「外圈真实边界环」；其余五档原样用 RingBodyRgb。数值待端内目检可调（只增不减口径见 TryOuterRingColor）。
        /// </summary>
        public const float FortuneOuterFloorR = 0.36f;
        public const float FortuneOuterFloorG = 0.28f;
        public const float FortuneOuterFloorB = 0.50f;

        /// <summary>
        /// 解析外圈颜色：year &gt; 0 时走 <see cref="MonsterYearColorRules.RingBodyRgb"/>（六档魂环本体色单源，
        /// 不复制色表）；万年档（tier 3）按 Q6 走提亮下限（每通道取 max(本体色, 下限)）；其余五档逐位等于本体色。
        /// year &lt;= 0（未关联魂环 / 未知）返回 <c>false</c> 且 r=g=b=0（「无魂环色」信号，调用方回退表现色 _vfxColor）。
        /// </summary>
        public static bool TryOuterRingColor(int year, out float r, out float g, out float b)
        {
            if (year <= 0)
            {
                r = 0f;
                g = 0f;
                b = 0f;
                return false;
            }
            MonsterYearColorRules.RingBodyRgb(year, out r, out g, out b);
            if (MonsterScalingRules.RingTierIndex(year) == FortuneTierIndex)
            {
                if (r < FortuneOuterFloorR) r = FortuneOuterFloorR;
                if (g < FortuneOuterFloorG) g = FortuneOuterFloorG;
                if (b < FortuneOuterFloorB) b = FortuneOuterFloorB;
            }
            return true;
        }

        // ---------------- ⑦ 自身脚下法阵半径（2026-12-22 尘拍板：support 预设 → SelfCircle 脚下法阵缩到约 2 米） ----------------

        /// <summary>尘拍板：自身脚下法阵基础半径 2 米（只作用于自身法阵，不动通用圆闪 PresetCircleRadius）。</summary>
        public const float SelfCircleRadiusBase = 2.0f;

        /// <summary>
        /// 自身脚下法阵半径（米）= SelfCircleRadiusBase × (0.85 + 0.15 × s)：
        /// 与通用圆闪 PresetCircleRadius 同一缩放口径（s 由调用侧 Clamp(scale,0.5,2.5)，本函数不二次钳制），
        /// 区别只在基础半径：不吃技能 radius（通用圆 Clamp(radius,2.4,10)），固定 2.0 米 ⇒ s=0.5→1.85 / 1.0→2.0 / 2.5→2.45。
        /// </summary>
        public static float SelfCircleRadius(float s)
        {
            return SelfCircleRadiusBase * (0.85f + 0.15f * s);
        }
    }
}
