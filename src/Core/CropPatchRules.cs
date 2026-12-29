using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 作物健康状态（B 波 · B4）：**与 Valheim 1.0.21 原版 `Plant.Status` 逐位同值**的纯核心镜像。
    ///
    /// <para><b>为什么要在 Core 里复制一份枚举</b>：<see cref="CropPatchRules.ShouldForceHealthy"/> 是「作物能不能在
    /// 光环里长」的唯一判据，必须能被离线 xUnit 直测；而 Core 层禁止引用 UnityEngine/Valheim 程序集
    /// （`src/Core/DouluoDalu.Core.csproj` 里那条「严格禁止」注释），所以宿主只能做一次
    /// <c>Plant.Status → CropPlantStatus</c> 的**逐值搬运**，判据本身留在本层。
    ///
    /// <para><b>八值来源（反编译实读，`Plant.cs`）</b>：<c>Healthy / NoSun / NoSpace / WrongBiome / NotCultivated /
    /// NoAttachPiece / TooHot / TooCold</c> —— 顺序与数值都照抄原版枚举（`Healthy = 0` 是「健康」的**枚举值**，
    /// 与 <c>Plant.Grow()</c> 里那句 <c>if (m_status != 0) return null</c> 是同一个 0）。</para>
    ///
    /// <para><b>禁用「与枚举顺序对齐」这类伪约束</b>：本枚举是**逐态具名**的，判据写在
    /// <see cref="CropPatchRules.ShouldForceHealthy"/> 的 switch 里；将来原版若加第 9 个状态，
    /// 枚举值会落在默认分支 ⇒ **默认不放行**（宁可少放行一态，也不静默放宽）。</para>
    /// </summary>
    public enum CropPlantStatus
    {
        /// <summary>健康（`Plant.Grow()` 只认这一态）。</summary>
        Healthy = 0,

        /// <summary>屋顶遮光。**不放行**：屋顶下能种菜会让「室内农场」变成免基建产能（登记边界）。</summary>
        NoSun = 1,

        /// <summary>间距不足。**放行**：这正是「密集生长」要解决的那一态（原版 <c>HaveGrowSpace</c> 的邻居球判定）。</summary>
        NoSpace = 2,

        /// <summary>群系不符。**放行**：光环内的作物无视地区限制。</summary>
        WrongBiome = 3,

        /// <summary>未耕地。**放行**：配合「简易种植」自动整地，货真价实的目标态。</summary>
        NotCultivated = 4,

        /// <summary>贴墙藤无附着面。**不放行**：藤蔓墙有独立机制（B-V），让藤在空气里长等于第二种玩法。</summary>
        NoAttachPiece = 5,

        /// <summary>过热（灰烬之地）。**放行**。</summary>
        TooHot = 6,

        /// <summary>过冷（雪山/深北）。**放行**。</summary>
        TooCold = 7,
    }

    /// <summary>单个格点的放置判定（B4 · T2「格点落在岩石里/水面/无地面 ⇒ 跳过」）。</summary>
    public enum CropCellVerdict
    {
        /// <summary>可种。</summary>
        Plant = 0,

        /// <summary>打不到地面（水面之外、悬空、洞外）：跳过且**不扣种子**。</summary>
        NoGround = 1,

        /// <summary>地面打到了但 0.35m 净空里已有实体（石头/树/建筑/别人）：跳过且**不扣种子**。</summary>
        Occupied = 2,
    }

    /// <summary>
    /// 一整发「批量种植」**在动手之前**就被判死的三种情形（B4 · T3）。与 <see cref="CropCellVerdict"/> 严格区分：
    /// 格点级失败只跳过那一格，本枚举是**整条施放**失败。
    /// </summary>
    public enum CropPlantReject
    {
        /// <summary>可以动手。</summary>
        None = 0,

        /// <summary>没选中任何建造件（空手/没开建造菜单）。</summary>
        NoSelection = 1,

        /// <summary>选中的是建筑件（没有 `Plant` 组件）——种不出来的东西不能白扣种子。</summary>
        NotAPlant = 2,

        /// <summary>背包里一颗对应种子都没有。</summary>
        NoSeeds = 3,
    }

    /// <summary>
    /// B 波 · B4：**作物系统 patch 的纯规则单源**（范围种植 / 自动整地网格 / 生长门放行表）。
    ///
    /// <para><b>本类为什么存在</b>：B4 的四件事里，三件的**判别部分**都能离线算——网格该有几格、步长下限是多少、
    /// 哪一态该放行、吸附到哪一点。真正碰 Unity 的只有「射线打地面 / 放置 / 扣种子」三段搬运。
    /// 把判别抽到 Core 后：① 端内回归只看搬运是否接通；② 变异（改步长下限、删 MaxCells、放行 NoSun）
    /// 一律在 xUnit 立刻红，不依赖拉起客户端。</para>
    ///
    /// <para><b>本类不做什么</b>：不查世界、不碰 <c>Physics</c>、不持有任何状态（全 <c>static</c> 纯函数）。
    /// 「哪一株作物属于哪一次施放」这类账本属于宿主（<c>CropPatchRuntime</c>），本类一格都不存。</para>
    /// </summary>
    public static class CropPatchRules
    {
        /// <summary>
        /// **技术下限**（米）：只防「步长 0/NaN ⇒ 网格退化成一格或死循环」，**不是玩法下限**。
        /// 玩法下限是 <see cref="MinStepMeters"/>（1.0，常规）与 <see cref="DenseMinStepMeters"/>（0.8，密集），
        /// 由 <see cref="ResolveStep"/> 单独负责。两者必须分开：密集档的 0.8 **小于** 1.0，
        /// 若把玩法下限写进 <see cref="ClampStep"/>，密集档会被默默抬回 1.0 = 密集生长形同虚设。
        /// </summary>
        public const float AbsoluteMinStepMeters = 0.1f;

        /// <summary>
        /// 一次施放最多铺多少格（**防一施千株**）：144 = 12×12，也是「半径 8m、步长 1m」（≈200 格）的上限闸。
        /// 超过就按「离施法者最近优先」截断（<see cref="BuildGrid"/> 的排序保证）。
        /// 为什么是 144 而不是更大：每格落地都是一个 `Plant` 实体 + 一次放置事件，144 已是单发可接受的上限；
        /// 真的需要更大的田，走多次施放（每次都有 CD 与魂力代价）。
        /// </summary>
        public const int MaxCells = 144;

        /// <summary>
        /// 常规步长下限（米）：<c>max(1.0, growRadius·2)</c> 里的那个 1.0。
        /// 为什么是 1.0：原版 <c>HaveGrowSpace</c> 用 <c>OverlapSphereNonAlloc(pos, m_growRadius)</c> 找邻居，
        /// 两个格点相距 <c>2·growRadius</c> 时球面恰好相切 ⇒ 不重叠 ⇒ 判 Healthy。取 1.0 是给
        /// <c>m_growRadius ≤ 0.5</c> 的作物（胡萝卜/洋葱一类）留的通用兜底；`growRadius` 更大的作物按 2 倍取。
        /// </summary>
        public const float MinStepMeters = 1.0f;

        /// <summary>
        /// 密集步长下限（米）：光环内种植用 <c>max(0.8, growRadius)</c>。
        /// 0.8 &lt; 2·growRadius（growRadius=0.5 时）⇒ 原版一定会判 <see cref="CropPlantStatus.NoSpace"/>，
        /// **这正是「密集生长」的意义**：密到原版不许长，靠 <see cref="ShouldForceHealthy"/> 放行。
        /// 没有光环时用这个步长 = 种下一片永远长不熟的田，所以宿主只在光环覆盖时才传 dense。
        /// </summary>
        public const float DenseMinStepMeters = 0.8f;

        /// <summary>
        /// 自动整地的格距（米）：原版 <c>cultivate</c> piece 铺地的3m 网格（规格 §3.3 固定值）。
        /// ⚠ 唯一手感旋钮：若端内看到整地后仍有「没变色的缝」，改这一个常数即可（<c>cultivate</c> 的
        /// <c>TerrainModifier.m_paintRadius</c> 实取值决定它，规格把它列为待端内确认项）。
        /// </summary>
        public const float TileStepMeters = 3.0f;

        /// <summary>种植吸附网格（米）：简易种植开启的「对齐窗口」内，手动种植的落点吸到 1.5m 格。</summary>
        public const float AlignStepMeters = 1.5f;

        /// <summary>对齐窗口秒数（B4 · T4：30s）。窗口过期即恢复逐位旧行为（不吸附）。</summary>
        public const float AlignWindowSeconds = 30.0f;

        /// <summary>
        /// 格点净空半径（米）：放置前 <c>Physics.CheckSphere(pos, 0.35f)</c> 的球半径。
        /// 为什么 0.35：作物本身碰撞很小，0.35 足以挡住「石头里/树干里/墙里」，又不会因为贴着地面自己撞自己。
        /// </summary>
        public const float CellClearanceMeters = 0.35f;

        /// <summary>地面探测起点抬高（米）：从格点上方 6m 往下打，避开作物/小物件自身的碰撞体。</summary>
        public const float GroundProbeUpMeters = 6.0f;

        /// <summary>地面探测最大下探（米）：6m 起点 + 8m 下探 = 覆盖 ±8m 的地形起伏，再陡的坡也不种。</summary>
        public const float GroundProbeDownMeters = 8.0f;

        /// <summary>
        /// 网格半轴格数上限（防脏参数把双重循环撑爆）：<c>half = min(ceil(radius/step), 64)</c>。
        /// 64 格 × 步长 1m = 半径 64m，远超任何技能半径；它只是让「半径传成 1e9」这种脏数据不卡死主线程。
        /// </summary>
        public const int MaxGridHalfCells = 64;

        // ============================================================================================
        // 一、网格与步长
        // ============================================================================================

        /// <summary>
        /// 步长单源：<c>dense ? max(0.8, growRadius) : max(1.0, growRadius·2)</c>。
        /// 非密集：两株间距 = 2·growRadius ⇒ 原版邻居球相切 ⇒ 不判 NoSpace（**不依赖光环就能长**）。
        /// 密集：间距 &lt; 2·growRadius ⇒ 原版判 NoSpace ⇒ **只有光环里才长**（光环一撤就停，登记为设计边界）。
        /// 脏值（NaN/≤0）一律回落 <see cref="MinStepMeters"/>：步长 0 会让网格退化成 1 格。
        /// </summary>
        /// <param name="growRadius">`Plant.m_growRadius`（原版邻居球半径，米）。</param>
        /// <param name="dense">是否密集模式（光环覆盖施法点时为真）。</param>
        public static float ResolveStep(float growRadius, bool dense)
        {
            if (float.IsNaN(growRadius) || growRadius < 0f) growRadius = 0f;
            float floor = dense ? DenseMinStepMeters : MinStepMeters;
            float wanted = dense ? growRadius : growRadius * 2f;
            return wanted > floor ? wanted : floor;
        }

        /// <summary>步长技术收口（NaN/≤0.1m 一律夹到 <see cref="AbsoluteMinStepMeters"/>）；玩法下限见 <see cref="ResolveStep"/>。</summary>
        public static float ClampStep(float stepMeters)
        {
            if (float.IsNaN(stepMeters) || stepMeters < AbsoluteMinStepMeters) return AbsoluteMinStepMeters;
            return stepMeters;
        }

        /// <summary>
        /// 在水平圆内生成**旋转对齐的正方网格**格点（B4 · T1 的候选落点）。
        ///
        /// <para><b>为什么是「旋转的正方网格」而不是同心圆</b>：作物是按行种的人眼熟悉形态，按格排看起来才像田；
        /// 同心圆会得到一圈圈歪斜的株距，且原版邻居球判定对斜向间距更敏感。</para>
        ///
        /// <para><b>排序 = 离中心近的优先</b>：<see cref="MaxCells"/> 截断时必须保住「身边那几格」，
        /// 否则一次施放会把 50m 外的格点种满而脚下一格不种（<c>BuildGrid</c> 的排序就是这条契约）。
        /// 同距离时按局部格索引 (i, j) 升序 ⇒ **完全确定性**（同样的输入永远同样的顺序，测试与端内可复现）。</para>
        ///
        /// <para><b>半径口径</b>：水平距离（XZ 平面，与仓库全局口径一致）；Y 取中心点 Y（宿主打地面后覆盖）。
        /// 圆心本身**不含**在结果里（起点格 = (0,0) 也含，若半径 ≥ 0）。</para>
        /// </summary>
        /// <param name="center">圆心（施法点）。</param>
        /// <param name="yawDeg">网格朝向（度，绕 Y 轴；宿主传施法者朝向 <c>transform.eulerAngles.y</c>）。</param>
        /// <param name="radius">水平半径（米）；≤0 或 NaN ⇒ 空网格。</param>
        /// <param name="stepMeters">格距（米）；脏值经 <see cref="ClampStep"/> 收口。</param>
        /// <param name="maxCells">最多返回多少格（≤0 ⇒ 空网格；调用方通常传 <see cref="MaxCells"/>）。</param>
        public static List<DdVec3> BuildGrid(DdVec3 center, float yawDeg, float radius, float stepMeters, int maxCells)
        {
            var result = new List<DdVec3>();
            if (maxCells <= 0 || float.IsNaN(radius) || radius <= 0f) return result;

            float step = ClampStep(stepMeters);
            int half = (int)Math.Ceiling(radius / step);
            if (half > MaxGridHalfCells) half = MaxGridHalfCells;
            if (half < 0) half = 0;

            float radiusSq = radius * radius;
            var picked = new List<GridCell>();
            for (int i = -half; i <= half; i++)
            {
                for (int j = -half; j <= half; j++)
                {
                    float lx = i * step;
                    float lz = j * step;
                    float distSq = lx * lx + lz * lz;
                    // 「含边界」：格点恰好落在圆上算在内（distSq == radiusSq 用 ≤ 判定，不用 <）
                    if (distSq > radiusSq) continue;
                    picked.Add(new GridCell { I = i, J = j, DistSq = distSq, Local = new DdVec3(lx, 0f, lz) });
                }
            }

            picked.Sort(CompareCells);
            int take = picked.Count < maxCells ? picked.Count : maxCells;
            for (int k = 0; k < take; k++)
            {
                DdVec3 world = RotateYaw(picked[k].Local, yawDeg);
                result.Add(new DdVec3(center.X + world.X, center.Y, center.Z + world.Z));
            }
            return result;
        }

        /// <summary>绕 Y 轴旋转（Unity 口径：<c>Quaternion.Euler(0, yaw, 0)</c> 的解析形式）。</summary>
        /// <remarks>
        /// Unity 是左手系、yaw 顺时针为正：局部 (x, z) → 世界
        /// <c>(x·cosθ + z·sinθ, −x·sinθ + z·cosθ)</c>。宿主那边用 <c>Quaternion.Euler(0, yaw, 0)</c>，
        /// 两边必须是同一个公式（否则吸附网格与施法者朝向差一个镜像，端内看到「田是斜的」）。
        /// </remarks>
        public static DdVec3 RotateYaw(DdVec3 local, float yawDeg)
        {
            if (float.IsNaN(yawDeg)) yawDeg = 0f;
            double rad = yawDeg * Math.PI / 180d;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            float x = (float)(local.X * cos + local.Z * sin);
            float z = (float)(-local.X * sin + local.Z * cos);
            return new DdVec3(x, local.Y, z);
        }

        /// <summary>
        /// 把世界点吸附到「以 <paramref name="origin"/> 为原点、按 <paramref name="yawDeg"/> 旋转」的
        /// <paramref name="stepMeters"/> 网格上（B4 · T4 一键对齐）。**只吸 XZ，保留传入的 Y**。
        /// 为什么保 Y：Y 是宿主射线打到的地面高度，吸 Y 会把作物吸到半空或埋进土里。
        /// </summary>
        public static DdVec3 SnapToGrid(DdVec3 point, DdVec3 origin, float yawDeg, float stepMeters)
        {
            float step = ClampStep(stepMeters);
            var offset = new DdVec3(point.X - origin.X, 0f, point.Z - origin.Z);
            var local = RotateYawInverse(offset, yawDeg);
            float sx = (float)Math.Round(local.X / step, MidpointRounding.AwayFromZero) * step;
            float sz = (float)Math.Round(local.Z / step, MidpointRounding.AwayFromZero) * step;
            var rotated = RotateYaw(new DdVec3(sx, 0f, sz), yawDeg);
            return new DdVec3(origin.X + rotated.X, point.Y, origin.Z + rotated.Z);
        }

        /// <summary>绕 Y 轴反向旋转（<see cref="RotateYaw"/> 的逆运算，用于把世界点送进局部格坐标系）。</summary>
        public static DdVec3 RotateYawInverse(DdVec3 world, float yawDeg)
        {
            return RotateYaw(world, -yawDeg);
        }

        // ============================================================================================
        // 二、生长门（B4 · T5/T6 的唯一判据）
        // ============================================================================================

        /// <summary>
        /// 该不该把这一株强制判成 <see cref="CropPlantStatus.Healthy"/>（B4 · T5）。
        ///
        /// <para><b>五放行两不放行</b>：<see cref="CropPlantStatus.WrongBiome"/> /
        /// <see cref="CropPlantStatus.NotCultivated"/> / <see cref="CropPlantStatus.TooHot"/> /
        /// <see cref="CropPlantStatus.TooCold"/> / <see cref="CropPlantStatus.NoSpace"/> 放行；
        /// <see cref="CropPlantStatus.NoSun"/>（屋顶）与 <see cref="CropPlantStatus.NoAttachPiece"/>（贴墙藤）**不放行**
        /// —— 前者会让「室内农场」变成免基建产线，后者是 B-V 藤蔓墙的独立玩法面。</para>
        ///
        /// <para><b>Healthy 不写</b>：已经在 Healthy 的作物不需要任何干预 ⇒ 返回 false，宿主一次字段写都不做
        /// （写回同一个值看似无害，但它会掩盖「谁在写 m_status」的调用链）。</para>
        ///
        /// <para><b>默认拒绝</b>：任何未列进白名单的枚举值（含将来新增的第 9 态）一律 false。
        /// 这是「新枚举值默认不放行」的落点，也是变异 M-B4-2（把 NoSun 加进白名单）必红的靶心。</para>
        /// </summary>
        /// <param name="status">本帧 `Plant.UpdateHealth` 算出的状态。</param>
        /// <param name="inAura">该株是否落在有效光环内（<see cref="AuraCovers"/> 的结论）。</param>
        public static bool ShouldForceHealthy(CropPlantStatus status, bool inAura)
        {
            if (!inAura) return false;
            switch (status)
            {
                case CropPlantStatus.WrongBiome:
                case CropPlantStatus.NotCultivated:
                case CropPlantStatus.TooHot:
                case CropPlantStatus.TooCold:
                case CropPlantStatus.NoSpace:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 原版 `Plant.Status` 的整数值 → 核心枚举（宿主 <c>(int)plant.GetStatus()</c> 的搬运口）。
        /// 只认 0–7 这八个值；其余（脏数据/未来新态）返回 false ⇒ 调用方**不写**（默认不放行）。
        /// </summary>
        public static bool TryParseStatus(int rawStatus, out CropPlantStatus status)
        {
            switch (rawStatus)
            {
                case 0: status = CropPlantStatus.Healthy; return true;
                case 1: status = CropPlantStatus.NoSun; return true;
                case 2: status = CropPlantStatus.NoSpace; return true;
                case 3: status = CropPlantStatus.WrongBiome; return true;
                case 4: status = CropPlantStatus.NotCultivated; return true;
                case 5: status = CropPlantStatus.NoAttachPiece; return true;
                case 6: status = CropPlantStatus.TooHot; return true;
                case 7: status = CropPlantStatus.TooCold; return true;
                default: status = CropPlantStatus.Healthy; return false;
            }
        }

        /// <summary>
        /// 光环覆盖判定（B4 · T5/T6）：<c>直到期 &amp;&amp; 距离 ≤ 半径</c>。
        ///
        /// <para><b>几何口径 = 三维球</b>（不是仓库通用的水平距离）：这里的半径是在复刻
        /// **既有** <c>WorldHookRuntime.GetPlantAcceleration</c> 的光环（它用的是
        /// <c>Vector3.Distance</c>），生长加速与生长豁免必须对同一片几何成立。若本函数改用 XZ 距离，
        /// 就会出现「斜坡上加速了但不豁免（或反之）」的第二套口径。</para>
        ///
        /// <para><b>边界</b>：距离恰等于半径**算在光环内**（≤）；过期判据是 <c>now &lt; until</c>（到期即假，
        /// 不留 1 帧余量）。<paramref name="untilNet"/> ≤ 0 表示「从没开过光环」⇒ 恒假。</para>
        /// </summary>
        public static bool AuraCovers(DdVec3 center, float radius, DdVec3 point, double nowNet, double untilNet)
        {
            if (untilNet <= 0d) return false;
            if (double.IsNaN(nowNet) || nowNet >= untilNet) return false;
            if (float.IsNaN(radius) || radius <= 0f) return false;
            float dx = point.X - center.X;
            float dy = point.Y - center.Y;
            float dz = point.Z - center.Z;
            double distSq = (double)dx * dx + (double)dy * dy + (double)dz * dz;
            return distSq <= (double)radius * radius;
        }

        // ============================================================================================
        // 三、落点与前置判定
        // ============================================================================================

        /// <summary>
        /// 单格判定（B4 · T2）：先有地面、再有净空。<paramref name="hasGround"/> 为假时**不看净空**
        /// （没地面就没有「净空」可言，顺序固定 ⇒ 跳过原因永远可解释）。
        /// </summary>
        public static CropCellVerdict ClassifyCell(bool hasGround, bool cellFree)
        {
            if (!hasGround) return CropCellVerdict.NoGround;
            return cellFree ? CropCellVerdict.Plant : CropCellVerdict.Occupied;
        }

        /// <summary>
        /// 整条施放的前置判定（B4 · T3）：「有没有选中件」→「选中的是不是作物」→「有没有种子」，三级短路。
        /// **顺序不能换**：没选中时若先去查种子，提示会变成「没有种子」——玩家其实只是没拿铲子。
        /// </summary>
        /// <param name="hasSelectedPiece">`player.GetSelectedPiece() != null`。</param>
        /// <param name="selectedIsPlant">该 piece 预制体上取到了 `Plant` 组件。</param>
        /// <param name="canAffordSeed">`HaveRequirements(piece, CanBuild)`（含种子数量与工作台门槛）。</param>
        public static CropPlantReject ClassifyReject(bool hasSelectedPiece, bool selectedIsPlant, bool canAffordSeed)
        {
            if (!hasSelectedPiece) return CropPlantReject.NoSelection;
            if (!selectedIsPlant) return CropPlantReject.NotAPlant;
            if (!canAffordSeed) return CropPlantReject.NoSeeds;
            return CropPlantReject.None;
        }

        /// <summary>
        /// 背包里那一种材料还能支撑多少格（B4 · T1「种子耗尽即停」的算术）：<c>owned / requiredPerCell</c>。
        /// <list type="bullet">
        /// <item><description><paramref name="requiredPerCell"/> ≤ 0（该作物不要材料/创造模式）⇒ <see cref="int.MaxValue"/>：无限可种；</description></item>
        /// <item><description>颗数不够一格 ⇒ 0（保证「一颗种子都不扣」而不是扣到负数）。</description></item>
        /// </list>
        /// 为什么返回「格数」而不是「颗数」：一件作物可能要多颗种子（自定义件），宿主那里逐需求求最紧值，
        /// 统一成格数后只需一句 <see cref="CanPlantMore"/> 就能判。
        /// </summary>
        /// <param name="ownedSeeds">背包里该材料的颗数（&lt;0 视为 0）。</param>
        /// <param name="requiredPerCell">该作物每格消耗的颗数。</param>
        public static int AffordableCells(int ownedSeeds, int requiredPerCell)
        {
            if (requiredPerCell <= 0) return int.MaxValue;
            if (ownedSeeds <= 0) return 0;
            return ownedSeeds / requiredPerCell;
        }

        /// <summary>
        /// 还能不能再种一格：可负担格数 ≥ 1。宿主在每一格放置**之前**问一次，返回 false 立刻停手
        /// ⇒ 后面的格既不种也不扣（T1 的「即停」语义）。
        /// </summary>
        public static bool CanPlantMore(int affordableCells)
        {
            return affordableCells >= 1;
        }

        /// <summary>
        /// 该不该把这次 `Player.PlacePiece` 的落点吸附到对齐网格（B4 · T4）。
        /// 三个条件必须同时成立，缺一即「逐位旧行为」：
        /// <list type="number">
        /// <item><description><paramref name="windowActive"/>：对齐窗口在 30s 内且已开启；</description></item>
        /// <item><description><paramref name="pieceIsPlant"/>：放的是作物（放墙放地板不该被吸）；</description></item>
        /// <item><description><paramref name="internalPlacement"/> 为假：**本模组自己的批量种植/自动整地不走吸附**——
        /// 那两条路径的落点已经由 <see cref="BuildGrid"/> 算好，再吸一次 1.5m 会把 1.0m 的密集格网整个打乱
        /// （该参数为真 = 「这次放置是我自己发起的」，宿主在调用 <c>PlacePiece</c> 前后用一层抑制计数标记）。</description></item>
        /// </list>
        /// </summary>
        public static bool ShouldAlign(bool windowActive, bool pieceIsPlant, bool internalPlacement)
        {
            return windowActive && pieceIsPlant && !internalPlacement;
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>网格候选（排序用；<see cref="BuildGrid"/> 内部结构）。</summary>
        private struct GridCell
        {
            public int I;
            public int J;
            public float DistSq;
            public DdVec3 Local;
        }

        private static int CompareCells(GridCell a, GridCell b)
        {
            int byDistance = a.DistSq.CompareTo(b.DistSq);
            if (byDistance != 0) return byDistance;
            int byI = a.I.CompareTo(b.I);
            if (byI != 0) return byI;
            return a.J.CompareTo(b.J);
        }
    }
}
