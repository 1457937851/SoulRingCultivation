using System;

namespace DouluoDalu
{
    // ================================================================================================
    // m18 真身相机抬高规则（纯数据，**禁 UnityEngine**——放 Core 才能离线单测边界/NaN/封顶）。
    //
    // 一句话：真身克隆体（龙/巨兽）比玩家高得多时，原版相机轴心仍在「玩家眼位」⇒ 第三人称默认视距
    // 下相机整段埋在模型里（m8 以来反复挂账的已知缺陷）。本规则给出「把相机轴心沿世界 +Y 抬高 lift、
    // 再沿视线反方向后撤 back」的两个米数，由宿主层（PatchCameraLiftEyePos，文件 CameraLiftPatches.cs）只改
    // GameCamera 的返回值。
    //
    // 尘四裁决（2026-12-04）：
    //   ① lift ≈ 0.55H − 1.2、back ≈ 0.85H − 2.0（H = 克隆体世界高，封顶 9m / 14m）；
    //   ② 第一人称（m_distance <= 0）用同一位移技巧强制最小后撤 ~1.2m，否则相机在眼位=龙头内部；
    //      G1（2026-12-04 尘拍板）：这是**严格下限** `max(back, 1.2)`，不是「在公式 back 之上再叠加 1.2」
    //      ——叠加会让 FPS 态突破 14m 后撤封顶（S03 实测 14.05m），与裁决 ① 的封顶自相矛盾；
    //   ③ 端内可用 dd_camtune <lift> <back> 临时覆盖调参（非 cfg，退世界自动清）；
    //   ④ 统一公式（S03 17.47m 抬 8.4m 照算，不按 soulId 单独降档）。
    //
    // 为什么「抬 up + 后撤」而不是只抬：只抬会让镜头几乎垂直俯视自己（视角被压扁）；沿视轴后撤把
    // 相机拉出模型体积，保持原有俯仰观感，也不改原版任何相机字段（目标归零即平滑回原机位，无残留）。
    // ================================================================================================
    /// <summary>
    /// 相机抬升的两个位移分量（米）：规则函数的复合返回值（禁在宿主层二次拼装公式）。
    /// </summary>
    public readonly struct CameraLiftOffset
    {
        /// <summary>沿世界 +Y 的抬高量（米，≥ 0）。</summary>
        public readonly float Lift;

        /// <summary>沿眼位视轴反方向的后撤量（米，≥ 0）。</summary>
        public readonly float Back;

        public CameraLiftOffset(float lift, float back)
        {
            Lift = lift;
            Back = back;
        }
    }

    public static class CameraLiftRules
    {
        // ---------- 公式与封顶（唯一真源：宿主层禁再写第二份数字） ----------

        /// <summary>抬高斜率：lift = LiftPerHeight × H − LiftBaseMeters。</summary>
        public const float LiftPerHeight = 0.55f;

        /// <summary>抬高截距（米）：H 越低抬高越少，H ≤ LiftBaseMeters / LiftPerHeight（≈2.18m）时抬高 0。</summary>
        public const float LiftBaseMeters = 1.2f;

        /// <summary>后撤斜率：back = BackPerHeight × H − BackBaseMeters。</summary>
        public const float BackPerHeight = 0.85f;

        /// <summary>后撤截距（米）：H ≤ BackBaseMeters / BackPerHeight（≈2.35m）时后撤 0。</summary>
        public const float BackBaseMeters = 2.0f;

        /// <summary>抬高封顶（尘裁决 ①）：S03 17.47m 抬 8.4085m，低于此帽；再高的 Boss 也不无限抬。</summary>
        public const float LiftCapMeters = 9f;

        /// <summary>后撤封顶（尘裁决 ①）。</summary>
        public const float BackCapMeters = 14f;

        /// <summary>第一人称强制最小后撤（尘裁决 ②）：m_distance ≤ 0 时相机在眼位（龙头内部）。</summary>
        public const float MinFpsBackMeters = 1.2f;

        /// <summary>第一人称判据：原版 m_distance ≤ 0 即「相机贴在眼位」。</summary>
        public const float FpsDistanceThreshold = 0f;

        /// <summary>过渡平滑时间（R3 抖动缓解）：真身开关/身高变化都走 SmoothDamp，不做二值跳变。</summary>
        public const float SmoothTimeSeconds = 0.35f;

        /// <summary>顶棚球投半径（米，R1）：与相机近裁剪/原版相机球投同量级，避免细缝里抬穿。</summary>
        public const float HeadroomProbeRadiusMeters = 0.3f;

        /// <summary>顶棚净空余量（米）：命中距离再留这么多，防止相机球体贴着顶棚。</summary>
        public const float HeadroomPaddingMeters = 0.15f;

        /// <summary>SmoothDamp 收敛钉零阈值（米）：亚毫米级残差直接钉 0，真身结束才严格回原机位。</summary>
        public const float SnapEpsilonMeters = 1e-4f;

        /// <summary>
        /// 调用间隔守卫（秒）：Postfix 超过这么久没被调用（读档、窗口冻结、长暂停）就认为上一段平滑状态
        /// 已失效，归零重来，绝不把上一场景的抬升带进新场景。
        /// </summary>
        public const float StaleCallGuardSeconds = 1f;

        /// <summary>dd_camtune 端内调参允许的最大值（米，两侧同帽）；只防手滑，不做设计封顶。</summary>
        public const float MaxTuneMeters = 50f;

        // ---------- 高度清洗 ----------

        /// <summary>
        /// 世界高清洗：NaN / ±Inf / 负值 / 0 一律当「量不到」，返回 0；正有限值原样返回。
        /// 为什么不让调用方各自判：真身世界高来自包围盒测量，异常值必须统一收敛到「不抬升」，
        /// 否则会算出 NaN 偏移写进相机轴心（相机整帧废掉）。
        /// </summary>
        public static float SanitizeHeight(float height)
        {
            if (float.IsNaN(height) || float.IsInfinity(height)) return 0f;
            return height > 0f ? height : 0f;
        }

        // ---------- 两个位移分量 ----------

        /// <summary>抬高米数：0.55H − 1.2，负值收敛到 0，封顶 9m（H 非法 ⇒ 0）。</summary>
        public static float LiftMeters(float worldHeight)
        {
            float h = SanitizeHeight(worldHeight);
            if (h <= 0f) return 0f;
            float raw = LiftPerHeight * h - LiftBaseMeters;
            if (raw <= 0f) return 0f;
            return raw < LiftCapMeters ? raw : LiftCapMeters;
        }

        /// <summary>后撤米数：0.85H − 2.0，负值收敛到 0，封顶 14m（H 非法 ⇒ 0）。</summary>
        public static float BackMeters(float worldHeight)
        {
            float h = SanitizeHeight(worldHeight);
            if (h <= 0f) return 0f;
            float raw = BackPerHeight * h - BackBaseMeters;
            if (raw <= 0f) return 0f;
            return raw < BackCapMeters ? raw : BackCapMeters;
        }

        // ---------- R2 第一人称门 ----------

        /// <summary>
        /// 第一人称最小后撤下限：原版 m_distance ≤ 0 时相机在眼位（龙头内部），返回下限 1.2m；
        /// 第三人称返回 0（无下限）。NaN/±Inf 视为第三人称 0（宿主另有有限性门）。
        /// </summary>
        public static float DistanceGate(float cameraDistance)
        {
            if (float.IsNaN(cameraDistance) || float.IsInfinity(cameraDistance)) return 0f;
            return cameraDistance <= FpsDistanceThreshold ? MinFpsBackMeters : 0f;
        }

        /// <summary>
        /// 实际使用的后撤量（G1 严格下限，2026-12-04 尘拍板）：<c>max(back, fpsGate)</c>。
        /// <para>
        /// 语义边界（改这里之前先读）：公式 back 已经 ≥ 1.2m 时**原样不动**（大龙第三人称/第一人称同值），
        /// 只有公式后撤不足 1.2m（小兽 H ≤ 3.76m 或高度量不到）才补到 1.2m。
        /// 因此 14m 封顶恒成立——旧口径「back + 1.2 叠加」会给出 15.2m，与裁决 ①/② 的封顶冲突。
        /// </para>
        /// </summary>
        public static float ComposedBackMeters(float worldHeight, float cameraDistance)
        {
            float back = BackMeters(worldHeight);
            float gate = DistanceGate(cameraDistance);
            return back < gate ? gate : back;
        }

        // ---------- R1 顶棚/洞穴钳制 ----------

        /// <summary>
        /// 用一条球投的净空钳单个位移分量：max(0, min(meters, clearance − 0.15))。
        /// 参数名是通用的 <paramref name="meters"/>/<paramref name="clearance"/>::G3 起同一份口径既钳
        /// 垂直抬高量，也钳「沿后撤方向自身球投」得到的后撤量（两处语义相同，禁各写一份）。
        /// <para>
        /// 「退化不钳制到有值」是本方法的硬语义：meters ≤ 0 / 非有限、clearance ≤ 0 / 非有限（含球投起点
        /// 已在碰撞体内 ⇒ 命中距离 0）一律返回 0——宁可位移归零，也绝不把相机顶穿天花板/岩体或算出 NaN。
        /// </para>
        /// </summary>
        public static float ClampByHeadroom(float meters, float clearance)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters) || meters <= 0f) return 0f;
            if (float.IsNaN(clearance) || float.IsInfinity(clearance) || clearance <= 0f) return 0f;
            float max = clearance - HeadroomPaddingMeters;
            if (max <= 0f) return 0f;
            return meters < max ? meters : max;
        }

        /// <summary>
        /// 合成位移的**总上升量**（米）= lift + max(0, 后撤方向向上分量) × back（G3）。
        /// 低头时后撤方向（-m_eye.forward）带向上分量，只钳 lift 会让「lift + 后撤上升」顶穿天花板。
        /// </summary>
        public static float RiseMeters(float liftMeters, float backMeters, float backDirectionUpY)
        {
            float lift = SanitizeMeters(liftMeters);
            float back = SanitizeMeters(backMeters);
            float upY = SanitizeMeters(backDirectionUpY);
            if (upY > 1f) upY = 1f;
            return lift + upY * back;
        }

        /// <summary>
        /// R1 垂直净空预算（G3）：把「抬高 + 后撤的向上分量」当成一笔总上升量，按头顶净空预算钳制。
        /// <para>
        /// 分支口径：
        /// ① 后撤无向上分量（平视/仰视，<paramref name="backDirectionUpY"/> ≤ 0）⇒ 与 G3 之前的既有口径
        ///    **逐字相同**：只钳 lift，back 不动（回归风险最小，既有端内观感不变）；
        /// ② 后撤带向上分量（低头）⇒ 两个分量按同一比例 scale 收缩（保持合成位移方向不变），
        ///    使 <c>lift + upY×back</c> 正好落在净空预算内。比例收缩而不是「先满足 lift 再给 back 剩下的」，
        ///    是因为后者在「净空只够 lift」时会把 back 压成 0，相机反而贴回轴心（更容易埋进龙身）。
        /// </para>
        /// <para>
        /// 退化口径：净空 ≤ 0 / 非有限（含球投起点已在碰撞体内）⇒ 预算 0 ⇒ 分支 ① 只把 lift 归零、
        /// back 原样（保 m8 以来「不抬也保持默认后撤」的既有降级）；分支 ② 两分量归零（几何上没有任何空间，
        /// 宁可不位移也不顶穿）。零 catch、不打日志。
        /// </para>
        /// </summary>
        public static CameraLiftOffset ClampRiseByHeadroom(float liftMeters, float backMeters,
            float backDirectionUpY, float headroomMeters)
        {
            float lift = SanitizeMeters(liftMeters);
            float back = SanitizeMeters(backMeters);
            float upY = SanitizeMeters(backDirectionUpY);
            if (upY > 1f) upY = 1f;
            if (upY <= 0f) return new CameraLiftOffset(ClampByHeadroom(lift, headroomMeters), back);

            float rise = lift + upY * back;
            if (!(rise > 0f)) return new CameraLiftOffset(0f, 0f);
            float allowed = ClampByHeadroom(rise, headroomMeters);
            float scale = allowed / rise;
            return new CameraLiftOffset(lift * scale, back * scale);
        }

        /// <summary>米数清洗：NaN / ±Inf / 负值一律 0（规则函数的统一入参口径）。</summary>
        private static float SanitizeMeters(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters)) return 0f;
            return meters > 0f ? meters : 0f;
        }

        // ---------- R11 双条件门 ----------

        /// <summary>
        /// 是否值得抬升：**有克隆体 + 世界高有效 + 至少一个分量 &gt; 0** 三条同时成立。
        /// 器武魂/附体没有克隆体（<paramref name="hasTrueFormClone"/>=false）天然排除；
        /// 小兽世界高 ≤ 3m 时位移很小（H=3 ⇒ lift 0.45 / back 0.55），观感≈不抬，不需要特判。
        /// </summary>
        public static bool ShouldLift(bool hasTrueFormClone, float worldHeight)
        {
            if (!hasTrueFormClone) return false;
            if (SanitizeHeight(worldHeight) <= 0f) return false;
            return LiftMeters(worldHeight) > 0f || BackMeters(worldHeight) > 0f;
        }

        // ---------- dd_camtune 端内调参状态（非 cfg；退世界由 ResetOnExitWorld 自动清） ----------

        private static bool s_tuneActive;
        private static float s_tuneLift;
        private static float s_tuneBack;

        /// <summary>端内是否处于 dd_camtune 覆盖态（仅真身期生效；退世界自动清）。</summary>
        public static bool TuneActive { get { return s_tuneActive; } }

        /// <summary>覆盖态抬高米数。</summary>
        public static float TuneLift { get { return s_tuneLift; } }

        /// <summary>覆盖态后撤米数。</summary>
        public static float TuneBack { get { return s_tuneBack; } }

        /// <summary>
        /// 设置端内覆盖值：只接受 [0, MaxTuneMeters] 的有限数（任一侧 NaN/±Inf/负值/超帽 ⇒ false 且不改状态）。
        /// 为什么要上限：这是调试旁路，值手滑成 1e9 会把相机甩到天外，比拒绝更难排查。
        /// </summary>
        public static bool TrySetTune(float lift, float back)
        {
            if (float.IsNaN(lift) || float.IsInfinity(lift) || lift < 0f || lift > MaxTuneMeters) return false;
            if (float.IsNaN(back) || float.IsInfinity(back) || back < 0f || back > MaxTuneMeters) return false;
            s_tuneActive = true;
            s_tuneLift = lift;
            s_tuneBack = back;
            return true;
        }

        /// <summary>清除端内覆盖（回默认公式）。</summary>
        public static void ClearTune()
        {
            s_tuneActive = false;
            s_tuneLift = 0f;
            s_tuneBack = 0f;
        }

        // ---------- R6 陨石演出压制（计数入口） ----------

        private static int s_suppressCount;

        /// <summary>是否处于「禁止抬升」窗口（陨石天降演出必须压制，否则第一人称变高空看流星）。</summary>
        public static bool Suppressed { get { return s_suppressCount > 0; } }

        /// <summary>当前压制层数（只读探针用；正常成对调用后应为 0）。</summary>
        public static int SuppressedCount { get { return s_suppressCount; } }

        /// <summary>进入压制窗口（计数 +1，返回新层数）。与 <see cref="Release"/> 必须成对。</summary>
        public static int Suppress()
        {
            if (s_suppressCount < int.MaxValue) s_suppressCount++;
            return s_suppressCount;
        }

        /// <summary>退出压制窗口（计数 −1，已为 0 时保持 0，返回新层数）。幂等下限 0 防「多释放一次」变负数。</summary>
        public static int Release()
        {
            if (s_suppressCount > 0) s_suppressCount--;
            return s_suppressCount;
        }

        /// <summary>
        /// 退世界/回主菜单兜底：压制计数与端内覆盖全部归零（静态状态不随场景卸载，必须显式清理，
        /// 否则跨档残留会让新世界的真身相机永久不抬或带着旧调参值）。
        /// 命名对齐仓库退世界复位惯例（`AwakenAltar`/`BossMechanicRuntime`/`SkillSystem` 等同名同义）；
        /// 调用点必须落在**不受 CfgEnabled 总开关门控**的清理链上（m18-V5）。
        /// </summary>
        public static void ResetOnExitWorld()
        {
            s_suppressCount = 0;
            ClearTune();
        }
    }
}
