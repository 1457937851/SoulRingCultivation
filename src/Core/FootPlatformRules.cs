using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// C 波 · S6 · C6（脚下平台：空中漫步 / 水上行走）的**模式词表**（wire 单源）。
    /// <para>`platform_mode=air` = 空中漫步（板跟着脚底走）；`water` = 水上行走（板钉在水面 +0.02）。
    /// 未写 / 脏值 ⇒ <see cref="Air"/>（缺省=旧行为：没有载荷就不会走到这里，写错键也不会变成「水板」）。</para>
    /// </summary>
    public enum FootPlatformMode
    {
        /// <summary>空中漫步：锚点 = 脚底 − 板厚。</summary>
        Air = 0,
        /// <summary>水上行走：锚点 = 水面 + <see cref="FootPlatformRules.WaterSurfaceOffsetMeters"/>。</summary>
        Water = 1,
    }

    /// <summary>
    /// C 波 · S6 · C6（脚下平台）**纯规则单源**：键名/值域/锚点解算/让位判定/下降门/跟随门。
    ///
    /// <para><b>为什么这些判定必须先落 Core</b>：宿主 <c>FootPlatformRuntime</c> 只做三件 Unity 才做得了的事
    /// （建本地 GameObject、每 FixedUpdate 写 transform、读 Crouch 输入）；「板放多高」「什么时候让位给地形」
    /// 「蹲按住算不算下降」全部是零 Unity 依赖的算术 —— 放 Core 才能被 xUnit 直测，否则只能靠端内目检，
    /// 而「板把玩家顶穿地形」「水上模式跟去地心」恰恰是肉眼最难稳定复现的两类错。</para>
    ///
    /// <para><b>键族（R2 已定：参数走载荷块 params，不写 delivery_params）</b>：
    /// <c>platform_mode</c>（air|water，缺省 air）/ <c>platform_thickness</c>（米，缺省 0.25，钳 0.1~0.5）/
    /// <c>descend_speed</c>（米/秒，缺省 3.0，钳 0.5~8）。三键只服务 <c>payload=foot_platform</c>
    /// （语法层由 per-kind 白名单把别的 kind 挡在外面）。</para>
    ///
    /// <para><b>为什么板底 = 锚点而不是板顶</b>：<c>ResolveAnchorY</c> 返回的是**板底**的 Y；
    /// 碰撞盒以 <c>+thickness/2</c> 为圆心 ⇒ 顶面 = 锚点 + 板厚。空中的锚点取 `脚底 − 板厚`，
    /// 于是顶面正好落在脚底（人不会先掉 0.25 米再被接住）。</para>
    /// </summary>
    public static class FootPlatformRules
    {
        // ---------------- 键名（禁裸字面量第二源；词表/lint/测试一律引用本组常量） ----------------

        /// <summary>`platform_mode`：`air`（空中漫步）/`water`（水上行走）。</summary>
        public const string ModeKey = "platform_mode";

        /// <summary>`platform_thickness`：板厚（米）。</summary>
        public const string ThicknessKey = "platform_thickness";

        /// <summary>`descend_speed`：按住蹲键时的下降速度（米/秒）。</summary>
        public const string DescendKey = "descend_speed";

        // ---------------- 模式词表（wire 单源） ----------------

        /// <summary>空中漫步的 wire 名。</summary>
        public const string AirWire = "air";

        /// <summary>水上行走的 wire 名。</summary>
        public const string WaterWire = "water";

        /// <summary>两个合法取值（顺序即文档/报错文案顺序）。</summary>
        public static readonly IReadOnlyList<string> ModeWireNames = new[] { AirWire, WaterWire };

        /// <summary>合法值文案（lint 红 / 语法层报错共用）。</summary>
        public static string ModeWireList { get { return string.Join(", ", ModeWireNames); } }

        // ---------------- 缺省与值域 ----------------

        /// <summary>板厚缺省（米）：0.25 = 一块薄石板，既看得见又不会让脚下出现台阶感。</summary>
        public const float DefaultThickness = 0.25f;

        /// <summary>板厚下界（米）：0.1 以下碰撞盒太薄，原版接触判定会时有时无（人一抖就掉）。</summary>
        public const float MinThickness = 0.1f;

        /// <summary>板厚上界（米）：0.5 已是半个大方块，再厚就会在斜坡上把玩家顶起来（G3 反例）。</summary>
        public const float MaxThickness = 0.5f;

        /// <summary>下降速度缺省（米/秒）：3.0 ≈ 慢速下潜，比自由落体慢一档，按着蹲键能看清高度。</summary>
        public const float DefaultDescendSpeed = 3f;

        /// <summary>下降速度下界（米/秒）：0.5 以下等于「按了没反应」。</summary>
        public const float MinDescendSpeed = 0.5f;

        /// <summary>下降速度上界（米/秒）：8 已接近自由落体观感，再快就失去「控制下降」的意义。</summary>
        public const float MaxDescendSpeed = 8f;

        /// <summary>水面模式的水面抬升（米）：板底抬 0.02 防止与原版水面 z-fighting，顶面自然高出水面一个板厚。</summary>
        public const float WaterSurfaceOffsetMeters = 0.02f;

        /// <summary>
        /// 抬升阈值（米）：水上模式施放瞬间「把玩家抬到板顶」的判定容差 —— 脚底必须**低于**板顶减本值才抬。
        /// <para>为什么留 0.05：抬上去后脚底就贴在板顶（差值 0），重施/刷新时若没有容差，浮点噪声会把
        /// 「已经在板上」判成「还差一点」而反复抬（每帧抖动 + 摔伤基准反复钉）；0.05 = 只吃掉浮点噪声，
        /// 与 <see cref="TerrainYieldToleranceMeters"/> 同量级。</para>
        /// </summary>
        public const float LiftEpsilonMeters = 0.05f;

        /// <summary>板的边长（米）：1.2 比玩家胶囊直径（约 0.7）宽一档，站着不踩空、也不像方块牢笼。</summary>
        public const float PlateWidthMeters = 1.2f;

        /// <summary>
        /// 让位容差（米）：地形顶面只要**够到**板顶减去这个容差，就判定「板被地形占了位置」⇒ 让位（关碰撞体）。
        /// 取 0.05 = 只吃掉浮点噪声，不替玩家做「差一点点也算」的判断。
        /// </summary>
        public const float TerrainYieldToleranceMeters = 0.05f;

        /// <summary>
        /// 「站在真实地形上」的容差（米）：脚底与地面高度差 ≤ 本值 ⇒ 认为脚下是真实地形而不是板。
        /// 判据用途：站在地形上时板贴地并让位（不顶人）；站在板上时地面射线打到的是远处河床/地面，
        /// 高度差远大于本值 ⇒ 不会被误判成「已落地」而把板收起来。
        /// </summary>
        public const float RealGroundToleranceMeters = 0.5f;

        /// <summary>
        /// 水平跟随速度（米/秒）：板用 MoveTowards 追脚底（规格 R1：禁每帧瞬移，否则原版贴地判定会一直「不在地面」）。
        /// 16 高于原版奔跑（约 10）一档，正常跑动时板不会掉队。
        /// </summary>
        public const float FollowSpeedMetersPerSecond = 16f;

        /// <summary>
        /// 跟随瞬移阈值（米）：水平落后超过本值 ⇒ 直接吸附（冲刺/瞬移/被击飞后重新落位）。
        /// 只有超过阈值才瞬移，日常行走永远走 MoveTowards 平滑跟随。
        /// </summary>
        public const float SnapFollowDistanceMeters = 2.5f;

        /// <summary>视觉小环间隔（秒）：规格 §6.3-4 的 0.5s。</summary>
        public const float RingIntervalSeconds = 0.5f;

        /// <summary>视觉小环半径（米）：板宽的一半略收，看起来是「板在呼吸」而不是爆炸。</summary>
        public const float RingRadiusMeters = 0.6f;

        /// <summary>视觉小环存活（秒）：必须小于 <see cref="RingIntervalSeconds"/>，否则两圈叠着看不清。</summary>
        public const float RingDurationSeconds = 0.35f;

        /// <summary>
        /// 「无水」哨兵（米）：与 <see cref="SkillDashPhysicsRules.NoWaterLevel"/> **同一个值同一个来源**
        /// （原版 `Floating.GetLiquidLevel` 无水体命中时返回 -10000，低于本值一律当「这里没水」）。
        /// 此处只做转发，禁另立一份数值。
        /// </summary>
        public static float NoWaterLevel { get { return SkillDashPhysicsRules.NoWaterLevel; } }

        // ---------------- 词表解析 ----------------

        /// <summary>
        /// 严格解析 `platform_mode`（大小写不敏感、两端空白忽略）：只认 <see cref="AirWire"/> / <see cref="WaterWire"/>。
        /// 空串/null 也返回 false —— 需要「缺省=air」的调用方请用 <see cref="ResolveMode"/>（两个口径刻意分开：
        /// 语法层/lint 要能对**写错的非空值**报红，运行时要能对**没写**给缺省）。
        /// </summary>
        public static bool TryParseMode(string raw, out FootPlatformMode mode)
        {
            mode = FootPlatformMode.Air;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            if (string.Equals(v, AirWire, StringComparison.OrdinalIgnoreCase)) { mode = FootPlatformMode.Air; return true; }
            if (string.Equals(v, WaterWire, StringComparison.OrdinalIgnoreCase)) { mode = FootPlatformMode.Water; return true; }
            return false;
        }

        /// <summary>宽容解析（运行时用）：未写 / 脏值 ⇒ <see cref="FootPlatformMode.Air"/>（缺省 = 空中漫步）。</summary>
        public static FootPlatformMode ResolveMode(string raw)
        {
            FootPlatformMode mode;
            return TryParseMode(raw, out mode) ? mode : FootPlatformMode.Air;
        }

        /// <summary>模式 → wire 名（词表反查；非法枚举值回落 air）。</summary>
        public static string ToWire(FootPlatformMode mode)
        {
            return mode == FootPlatformMode.Water ? WaterWire : AirWire;
        }

        // ---------------- 钳制 ----------------

        /// <summary>
        /// 板厚钳制：NaN/±Inf ⇒ 缺省；越界 ⇒ 钳到 [<see cref="MinThickness"/>, <see cref="MaxThickness"/>]。
        /// 语法层已用 `CheckPositive` 拒掉 ≤0（整条定义编译失败），本函数只兜「手改账本 / 编辑器直构 / 旧定义」的脏值。
        /// </summary>
        public static float ClampThickness(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultThickness;
            if (raw < MinThickness) return MinThickness;
            if (raw > MaxThickness) return MaxThickness;
            return raw;
        }

        /// <summary>下降速度钳制：NaN/±Inf ⇒ 缺省；越界 ⇒ 钳到 [<see cref="MinDescendSpeed"/>, <see cref="MaxDescendSpeed"/>]。</summary>
        public static float ClampDescendSpeed(float raw)
        {
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return DefaultDescendSpeed;
            if (raw < MinDescendSpeed) return MinDescendSpeed;
            if (raw > MaxDescendSpeed) return MaxDescendSpeed;
            return raw;
        }

        // ---------------- 锚点 / 让位 / 门 ----------------

        /// <summary>水体读数是否可用（`Floating.GetLiquidLevel` 无水时给 -10000）。</summary>
        public static bool HasValidWater(float liquidLevel)
        {
            return !float.IsNaN(liquidLevel) && liquidLevel > NoWaterLevel;
        }

        /// <summary>
        /// 静水面读数（纯算术单源）：宿主把命中的 `WaterVolume` 基准面（`transform.position.y`）
        /// 与 `m_surfaceOffset` 传进来，合成「静水面高度」（不含波浪）。
        /// <para><b>为什么必须用静水面而不是 `Floating.GetLiquidLevel(p, 0f)`</b>：原版 `WaterVolume.GetWaterSurface`
        /// 只把 `waveFactor` 乘到 4 组小浪上，6 组大浪乘的是 `waveFactorBig = 1 − DeepNorthWaveFade ≈ 1`
        /// （反编译 `WaterVolume.CalcWave`）⇒ 传 0 只压掉小浪，板仍会被大浪带着上下漂。</para>
        /// <para>没命中 `WaterVolume`（焦油 `LiquidSurface` 或无水体）⇒ 回落宿主旧的 `Floating.GetLiquidLevel(p, 0f)`
        /// 读数；仍无效（-10000 等）⇒ 返回 <see cref="NoWaterLevel"/>，于是 <see cref="ResolveAnchorY"/> 的
        /// 「water 无水体回落 air」语义原样保留。</para>
        /// <para>脏入参：<paramref name="volumeBaseY"/> 非有限（命中却没有可用基准）⇒ 也走回落；
        /// <paramref name="surfaceOffset"/> 非有限 ⇒ 按 0 处理（只取基准面）。</para>
        /// </summary>
        public static float ResolveStaticWaterLevel(
            bool hasWaterVolume,
            float volumeBaseY,
            float surfaceOffset,
            float fallbackLiquidLevel)
        {
            if (hasWaterVolume && Finite(volumeBaseY))
            {
                return volumeBaseY + (Finite(surfaceOffset) ? surfaceOffset : 0f);
            }
            return HasValidWater(fallbackLiquidLevel) ? fallbackLiquidLevel : NoWaterLevel;
        }

        /// <summary>板顶面 Y（板底 + 板厚）。</summary>
        public static float PlateTopY(float anchorY, float thickness)
        {
            return anchorY + ClampThickness(thickness);
        }

        /// <summary>
        /// 施放瞬间「把游泳/涉水中的玩家抬到板顶」的单源判据（bug-footplatform-water：尘拍板「释放后浮上水面」）。
        /// <para>背景：水上模式的板顶 = 静水面 + 0.02 + 板厚（≈ 水面 + 0.27），而游泳时眼位只在水面上方约 0.31m
        /// ⇒ 板正好卡在眼位附近，`GameCamera` 的遮挡射线把镜头拉到第一人称（视野缩到最小）。把人抬到板顶上后
        /// 眼位离板 ~1.8m，遮挡自然消失。</para>
        /// <para>四个条件全部成立才抬：① 模式 = water；② 静水面有效（<see cref="HasValidWater"/>）；
        /// ③ 玩家在液体里/游泳中（宿主传 `InLiquid() || IsSwimming()` 口径）；④ 脚底低于板顶减
        /// <see cref="LiftEpsilonMeters"/>。</para>
        /// <para>边界：岸上/高处（不在液体里）⇒ 不抬；无水体（静面无效）⇒ 不抬且板回落 air；
        /// 已在板顶附近（脚底 ≥ 板顶 − 阈值）⇒ 不抬（重施刷新不反复传送、不向下拉）；air 模式 ⇒ 不抬。
        /// 脏入参（NaN/±Inf）⇒ false（保守方向：不动玩家）。</para>
        /// </summary>
        public static bool ShouldLiftOntoPlate(
            FootPlatformMode mode,
            bool hasValidWater,
            bool inLiquid,
            float footY,
            float plateTopY)
        {
            if (mode != FootPlatformMode.Water) return false;
            if (!hasValidWater || !inLiquid) return false;
            if (!Finite(footY) || !Finite(plateTopY)) return false;
            return footY < plateTopY - LiftEpsilonMeters;
        }

        /// <summary>
        /// 板中心 Y（宿主 <c>transform.position.y</c> 必须写的值）：板底锚点 + 钳后板厚的一半。
        /// <para><b>为什么必须走本函数</b>：Cube 的 BoxCollider 以 transform 为中心，而
        /// <see cref="ResolveAnchorY"/> 返回的是**板底**（<see cref="PlateTopY"/> 才是顶面）。
        /// 宿主曾把板底裸值直接写进 <c>transform.position.y</c>，真实顶面因此比脚底低半个板厚，
        /// 逐帧重锚又把这条缝永远重置 ⇒ 玩家永远踩不到板（空中漫步看起来像没开）。</para>
        /// <para>板厚走 <see cref="ClampThickness"/>（NaN/±Inf ⇒ 缺省、越界 ⇒ 钳到
        /// [<see cref="MinThickness"/>, <see cref="MaxThickness"/>]），与 <see cref="PlateTopY"/> 同口径。</para>
        /// <para>脏入参：<paramref name="anchorY"/> 非有限（NaN/±Inf）⇒ 原样返回（与
        /// <see cref="ResolveAnchorY"/> 同口径：调用方据此不写 transform，绝不产生有限假坐标）。</para>
        /// </summary>
        public static float PlateCenterY(float anchorY, float thickness)
        {
            if (!Finite(anchorY)) return anchorY;
            return anchorY + ClampThickness(thickness) * 0.5f;
        }

        /// <summary>
        /// 解算板的**板底** Y（G1 / G2 / G3 的算术单源）。
        /// <list type="bullet">
        /// <item>air：`footY − thickness`（顶面落在脚底，人不会先掉一截）；</item>
        /// <item>water 且液体有效：`liquidLevel + 0.02`（钉在水面）；</item>
        /// <item>water 但液体无效（-10000）：**回落 air**（规格 §6.8 R3：否则板跟着人一路沉到地心）；</item>
        /// <item>任何模式下若**地面高于解算结果**（斜坡/贴墙），取地面高度 —— 板让位贴地，
        ///   不把玩家顶起来（G3；是否关碰撞体由 <see cref="ShouldYieldToTerrain"/> 决定）。</item>
        /// </list>
        /// <para>脏入参：`footY` 非有限 ⇒ 返回 `footY`（调用方本帧跳过位移，绝不产生 NaN 坐标）。</para>
        /// </summary>
        /// <param name="hasGround">地面射线是否命中（false ⇒ 不参与让位，也不可能产生「地面比脚高」的钳制）。</param>
        public static float ResolveAnchorY(
            FootPlatformMode mode,
            float footY,
            float liquidLevel,
            float groundY,
            float thickness,
            bool hasGround)
        {
            if (!Finite(footY)) return footY;
            float t = ClampThickness(thickness);

            float anchor;
            if (mode == FootPlatformMode.Water && HasValidWater(liquidLevel))
            {
                anchor = liquidLevel + WaterSurfaceOffsetMeters;
            }
            else
            {
                anchor = footY - t;
            }

            if (hasGround && Finite(groundY) && groundY > anchor)
            {
                anchor = groundY;
            }
            return anchor;
        }

        /// <summary>
        /// 让位判定（G3）：地形顶面够到板顶（减容差）⇒ 板让位（宿主关掉碰撞体，玩家继续站地形）。
        /// <para>两种典型命中：① 站在真实地形上（板顶 ≈ 地面）；② 斜坡/贴墙（地面高过脚底）。
        /// 判据只看两个高度，不碰 transform —— 端内「不被顶飞」由此保证。</para>
        /// </summary>
        public static bool ShouldYieldToTerrain(float plateTopY, float groundY, float tolerance)
        {
            if (!Finite(plateTopY) || !Finite(groundY)) return true; // 判不了 ⇒ 让位（保守方向：不顶人）
            float tol = tolerance > 0f ? tolerance : 0f;
            return groundY >= plateTopY - tol;
        }

        /// <summary>
        /// 是否站在**真实地形**上（而不是站在板上）：地面射线命中，且脚底与命中点高度差 ≤ 容差。
        /// <para>反例（必须返回 false）：站在板上时地面射线打到的是远处地面/河床，高度差远大于容差。</para>
        /// </summary>
        public static bool IsOnRealGround(bool hasGround, float footY, float groundY)
        {
            if (!hasGround || !Finite(footY) || !Finite(groundY)) return false;
            return footY - groundY <= RealGroundToleranceMeters;
        }

        /// <summary>
        /// 下降门（G4 / A6）：**蹲键按住且不是站在真实地形上**才下降。
        /// <para>为什么要在真实地形上禁降：站在地上还让板往下跑，松手时板已在脚下很深处，
        /// 一走开悬崖边就会「凭空掉到旧板高度」——那是比「蹲着不动」严重得多的观感 bug。</para>
        /// </summary>
        public static bool ShouldDescend(bool crouchHeld, bool onRealGround)
        {
            return crouchHeld && !onRealGround;
        }

        /// <summary>水平落后超过阈值 ⇒ 吸附（只有这一种情况允许瞬移，其余一律 MoveTowards）。</summary>
        public static bool ShouldSnapFollow(float horizontalDistance)
        {
            if (!Finite(horizontalDistance)) return true;
            return horizontalDistance > SnapFollowDistanceMeters;
        }

        /// <summary>本帧锚点是否可写（非有限值 ⇒ 跳过本帧位移，防 NaN 污染 transform）。</summary>
        public static bool IsWritableAnchor(float anchorY)
        {
            return Finite(anchorY);
        }

        private static bool Finite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }

    /// <summary>
    /// 一次施放的平台规格（归一化后；**唯一构造口 = <see cref="FootPlatformRules.ResolveSpec"/>**）。
    /// 宿主只读这三个字段，禁在宿主里再解析一次键（那会是第二份口径）。
    /// </summary>
    public sealed class FootPlatformSpec
    {
        /// <summary>空中漫步 / 水上行走。</summary>
        public FootPlatformMode Mode = FootPlatformMode.Air;

        /// <summary>板厚（米，已钳）。</summary>
        public float Thickness = FootPlatformRules.DefaultThickness;

        /// <summary>下降速度（米/秒，已钳）。</summary>
        public float DescendSpeed = FootPlatformRules.DefaultDescendSpeed;

        /// <summary>原始 `platform_mode` 原文（诊断/日志用；未写时为 null）。</summary>
        public string ModeRaw;
    }

    /// <summary>
    /// 平台规格的**载荷读取单源**：从计划里挑出 `foot_platform` 载荷并解析三键。
    /// 与 <c>AllyDamageShareRuntime.FindSharePayload</c> 同范式（效果块参数从载荷块读，不从 delivery_params 读）。
    /// </summary>
    public static class FootPlatformPayload
    {
        /// <summary>在计划里找第一个 `foot_platform` 效果块（找不到 ⇒ false）。</summary>
        public static bool TryFind(SkillPrimitivePlan plan, out PayloadPlan payload)
        {
            payload = null;
            if (plan == null || plan.Payloads == null) return false;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.FootPlatform) { payload = p; return true; }
            }
            return false;
        }

        /// <summary>
        /// 解析三键（全键有缺省：不写 = air / 0.25 / 3.0）。
        /// `RawParams` 为 null 也安全（老计划/直构计划）。
        /// </summary>
        public static FootPlatformSpec Resolve(PayloadPlan payload)
        {
            var spec = new FootPlatformSpec();
            SkillParamMap map = payload != null ? (payload.RawParams ?? SkillParamMap.Empty) : SkillParamMap.Empty;
            spec.ModeRaw = map.GetRaw(FootPlatformRules.ModeKey);
            spec.Mode = FootPlatformRules.ResolveMode(spec.ModeRaw);
            spec.Thickness = FootPlatformRules.ClampThickness(
                map.GetFloat(FootPlatformRules.ThicknessKey, FootPlatformRules.DefaultThickness));
            spec.DescendSpeed = FootPlatformRules.ClampDescendSpeed(
                map.GetFloat(FootPlatformRules.DescendKey, FootPlatformRules.DefaultDescendSpeed));
            return spec;
        }

        /// <summary>计划 → 规格（找不到载荷 ⇒ 全缺省规格；调用方据此仍可跑，但 lint 黄会先提醒作者）。</summary>
        public static FootPlatformSpec ResolveFromPlan(SkillPrimitivePlan plan)
        {
            PayloadPlan payload;
            return TryFind(plan, out payload) ? Resolve(payload) : new FootPlatformSpec();
        }
    }
}
