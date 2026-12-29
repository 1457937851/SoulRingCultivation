using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 瞄准落点「水平定位」纯核心规则（零 Unity / BepInEx 引用；宿主 SkillProjectiles.AimPoint 只取数）。
    //
    // 背景（2026-12-20 尘拍板）：旧 AimPoint 直接返回相机射线 `Physics.Raycast(ray, out hit, 80f)`
    // 的命中点（打地面、坡面、石头、台阶、敌人 collider 都算命中）。凹凸地形上鼠标射线先被近处凸起
    // 截住 ⇒ 落点钉在近处坡面，鼠标继续移动也不动，越过凸起顶部才突跳（体感＝被地形卡住）。
    //
    // 新口径（预览与结算同读 AimPoint，禁第二条定位逻辑）：
    //   1) 水平坐标 = 相机射线与「水平参考面」的交点水平坐标（参考面高度 = 施法者脚下高度）。
    //      与任何 collider 无关 ⇒ 不再被地形/物件遮挡卡住，鼠标动一点落点就跟着动一点。
    //   2) 高度 = 在水平落点上向下采样贴地（物理射线 → 高度图 → 参考高度 三档回落）。
    //   3) 准星悬停活体角色（非施法者本人）时，水平坐标改取该角色的水平坐标（「点谁打谁」语义保住：
    //      纯平面投影会把落在敌人胸口的射线继续推到脚下参考面，落点被甩到敌人身后地面，
    //      且敌人越远/射线越平偏得越多）；**高度不贴地，取敌人身上射线命中点高度**（2026-12-20 尘二次拍板 B 案：
    //      贴地会把落点降到敌人脚下地面 ⇒ 飞剑/投射物从胸口朝地面俯冲，约 6~11m 外先撞地打空）。
    //   4) 既有 fallback 原值保留：UI 打开/打字 ⇒ 施法者正前方 15m + 抬 1.15m（宿主处理）；
    //      射线朝天/近水平/交点超出 80m ⇒ 旧口径 `ray.origin + ray.direction * 25f`。
    // ============================================================================================

    /// <summary>AimPoint 水平定位走了哪一支（诊断 + 规则真值表；宿主两支都要走同一条贴地采样）。</summary>
    public enum AimPointBranch
    {
        /// <summary>相机射线与参考水平面在 80m 内相交：取交点水平坐标（再向下采样贴地）。</summary>
        HorizontalPlane = 0,

        /// <summary>射线朝天 / 近平 / 交点超距或落在相机身后：原样返回旧的 25m 射线回退点（不贴地）。</summary>
        RayFallback = 1,
    }

    /// <summary>AimPoint 水平定位解算结果（<see cref="AimPointRules.Solve"/> 的产物）。</summary>
    public readonly struct AimPointSolution
    {
        public AimPointSolution(AimPointBranch branch, DdVec3 point)
        {
            Branch = branch;
            Point = point;
        }

        /// <summary>走的分支。</summary>
        public AimPointBranch Branch { get; }

        /// <summary>HorizontalPlane ⇒ 参考平面上的交点（Y 恒 = 参考面高度，宿主仍需向下采样贴地）；RayFallback ⇒ 旧 25m 回退点。</summary>
        public DdVec3 Point { get; }

        /// <summary>该分支的落点是否还需要宿主向下采样贴地。</summary>
        public bool NeedsGroundSnap { get { return Branch == AimPointBranch.HorizontalPlane; } }
    }

    /// <summary>贴地高度最终取自哪一档（三档回落的优先级单源）。</summary>
    public enum AimGroundSource
    {
        /// <summary>物理向下射线命中（terrain / static_solid / piece / Default 四层）⇒ 取命中点高度。</summary>
        Raycast = 0,

        /// <summary>物理射线未命中 ⇒ 取 ZoneSystem 高度图高度（地形本身就是高度图，斜坡高处靠它兜住）。</summary>
        ZoneHeightmap = 1,

        /// <summary>两档都拿不到（区块未加载/高度图无效）⇒ 保留调用方给的兜底高度，不硬钳。</summary>
        Fallback = 2,
    }

    /// <summary>AimPoint 水平定位与贴地回落的纯规则（单源；宿主只喂 ray / 事实，不自己写判据）。</summary>
    public static class AimPointRules
    {
        /// <summary>相机射线最远距离（与旧 `Physics.Raycast(ray, out hit, 80f)` 同界）。</summary>
        public const float MaxRayDistance = 80f;

        /// <summary>无交点回退时沿射线前进的距离（与旧 `ray.origin + ray.direction * 25f` 同值）。</summary>
        public const float RayFallbackDistance = 25f;

        /// <summary>UI 打开/打字时回退：施法者正前方 15m（与旧口径同值）。</summary>
        public const float ModalForwardDistance = 15f;

        /// <summary>UI 打开/打字时回退：再上抬 1.15m（与旧口径同值）。</summary>
        public const float ModalUpOffset = 1.15f;

        /// <summary>贴地探测射线的起点 = 参考高度 + 本值（取 2m：不越过头顶的屋顶/楼层，屋内瞄准仍打在本层地面）。</summary>
        public const float GroundProbeUpMeters = 2f;

        /// <summary>贴地探测射线的总长度（自起点向下 26m = 上抬 2m + 下探 24m，下探量与全仓 SnapToGround 的 24m 同口径）。</summary>
        public const float GroundProbeDownMeters = 24f;

        /// <summary>贴地探测射线总长（起点到终点的距离）。</summary>
        public const float GroundProbeLengthMeters = GroundProbeUpMeters + GroundProbeDownMeters;

        /// <summary>射线向下分量阈值：|dir.y| 小于它视为「近平/朝天」不自求交点（防除零与超远点）。</summary>
        public const float MinDownwardSlope = 1e-4f;

        /// <summary>
        /// 相机射线 × 水平参考面求交（水平定位的唯一投影公式）。
        /// 条件：射线向下分量 &lt;= -<see cref="MinDownwardSlope"/>，且交点参数 t ∈ [0, <see cref="MaxRayDistance"/>]。
        /// 返回 true ⇒ <paramref name="atPlane"/> = 交点的水平坐标（Y 恒 = <paramref name="planeY"/>）。
        /// </summary>
        public static bool TryProjectToHorizontalPlane(
            DdVec3 rayOrigin, DdVec3 rayDir, float planeY, float maxRayDistance, out DdVec3 atPlane)
        {
            atPlane = DdVec3.Zero;
            float dy = rayDir.Y;
            if (float.IsNaN(dy) || float.IsInfinity(dy)) return false;   // 脏值直接回落（-Infinity 会算出 t=0 假命中）
            if (!(dy <= -MinDownwardSlope)) return false;      // NaN / 朝天 / 近平 一律拒
            float t = (planeY - rayOrigin.Y) / dy;
            if (!(t >= 0f) || t > maxRayDistance) return false; // NaN / 交点在相机身后 / 超距
            float x = rayOrigin.X + rayDir.X * t;
            float z = rayOrigin.Z + rayDir.Z * t;
            if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(z) || float.IsInfinity(z)) return false;
            atPlane = new DdVec3(x, planeY, z);
            return true;
        }

        /// <summary>
        /// 解算相机射线的水平落点（宿主 AimPoint 的主干）：
        /// ① 与参考平面（施法者脚下高度）相交 ⇒ <see cref="AimPointBranch.HorizontalPlane"/>（宿主再向下采样贴地）；
        /// ② 否则 ⇒ <see cref="AimPointBranch.RayFallback"/>，值 = ray.origin + ray.direction × 25（旧口径原值）。
        /// </summary>
        public static AimPointSolution Solve(DdVec3 rayOrigin, DdVec3 rayDir, float planeY)
        {
            DdVec3 atPlane;
            if (TryProjectToHorizontalPlane(rayOrigin, rayDir, planeY, MaxRayDistance, out atPlane))
            {
                return new AimPointSolution(AimPointBranch.HorizontalPlane, atPlane);
            }
            return new AimPointSolution(AimPointBranch.RayFallback,
                new DdVec3(
                    rayOrigin.X + rayDir.X * RayFallbackDistance,
                    rayOrigin.Y + rayDir.Y * RayFallbackDistance,
                    rayOrigin.Z + rayDir.Z * RayFallbackDistance));
        }

        /// <summary>贴地探测射线的起点高度（参考高度 + <see cref="GroundProbeUpMeters"/>）。</summary>
        public static float GroundProbeStartY(float referenceY)
        {
            return referenceY + GroundProbeUpMeters;
        }

        /// <summary>
        /// 贴地高度三档回落（优先级：物理射线命中 → 高度图 → 参考兜底）。
        /// </summary>
        /// <param name="rayHit">向下物理射线是否命中。</param>
        /// <param name="hitY">命中的世界高度（未命中时忽略）。</param>
        /// <param name="hasZoneHeight">ZoneSystem 高度图是否给出有效高度。</param>
        /// <param name="zoneY">高度图高度（未给出时忽略）。</param>
        /// <param name="fallbackY">两档都拿不到时保留的兜底高度（平面分支 = 参考面高度；悬停角色分支不走贴地、不进本方法）。</param>
        /// <param name="source">最终取自哪一档。</param>
        public static float ResolveGroundY(
            bool rayHit, float hitY, bool hasZoneHeight, float zoneY, float fallbackY, out AimGroundSource source)
        {
            if (rayHit && !float.IsNaN(hitY) && !float.IsInfinity(hitY))
            {
                source = AimGroundSource.Raycast;
                return hitY;
            }
            if (hasZoneHeight && !float.IsNaN(zoneY) && !float.IsInfinity(zoneY))
            {
                source = AimGroundSource.ZoneHeightmap;
                return zoneY;
            }
            source = AimGroundSource.Fallback;
            return fallbackY;
        }

        /// <summary>
        /// 准星悬停的角色能否作为水平锚点：必须是活体角色且不是施法者本人
        /// （自己的胶囊体挡在相机前面正是旧实现「落点钉在脚下不动」的另一种现场）。
        /// </summary>
        public static bool ShouldAnchorToCharacter(bool hitCharacter, bool isCasterSelf, bool isDead)
        {
            return hitCharacter && !isCasterSelf && !isDead;
        }

        /// <summary>
        /// 悬停活体角色分支的落点（2026-12-20 尘二次拍板 B 案，<see cref="AimPointBranch"/> 之外的第三支、不走贴地）：
        /// 水平坐标取<b>角色位置</b>的 X/Z（保住「点谁打谁」，不把落点甩到敌人身后地面）；
        /// 高度取<b>敌人身上射线命中点</b>的 Y（旧行为 ≈ 身体表面 1.0~1.4m，不贴地到脚下地面）。
        /// 原因：贴地后落点降为敌人脚下地面 ⇒ 飞剑/通用投射物从施法者胸口朝地面俯冲，约 6~11m 外先撞地打空。
        /// 命中点高度为脏值（NaN/±Infinity）时退角色自身 Y，不产出 NaN 落点。
        /// </summary>
        public static DdVec3 SolveCharacterAnchor(DdVec3 characterPosition, DdVec3 hitPoint)
        {
            float y = (float.IsNaN(hitPoint.Y) || float.IsInfinity(hitPoint.Y)) ? characterPosition.Y : hitPoint.Y;
            return new DdVec3(characterPosition.X, y, characterPosition.Z);
        }
    }
}
