using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 剑气斩飞行月牙 · 弹道高度与方向单源（visual4 补 · 端内缺陷「月牙从脚底飞出去」）
    //
    // 端内症状：月牙应当在腰部高度起手并**保持该高度平飞**，实测却贴着地面、读作「从脚底飞出」。
    //
    // 根因（逐处，均不是「出生点算错」，出生 y 两条路径本来就等于 脚底 + MeleeFxHeight）：
    //   ① 飞行方向从未被约束为水平。通用弹道分支原本是 `(AimPoint - spawnPos).normalized`，
    //      而 `AimPoint` 是相机射线打到的**世界落点**（`SkillProjectiles.AimPoint`：地面/地形/敌人身上），
    //      天生带向下分量 ⇒ 月牙从腰部出发却一路往下扎。
    //   ② 月牙几何是**竖直弦 1.4m**（`CrescentWaveRules.ChordMeters`，枢轴在弧带中心）。
    //      枢轴放在腰部（脚底 +1.0m）时，弧带下缘只有 0.25m —— 只要方向有一点点下倾，
    //      整条弧带的可见部分就压到脚踝/地面，正是「从脚底飞出」的观感。
    //   ③ 出生之后没有任何一处把 y 钉住：`DdPrimitiveProjectile.Update` 的位移推进、
    //      撞墙弹射回退都把 y 一起改写；`DdCrescentProjectile` 更是直接沿 `transform.forward` 推进，
    //      而 legacy 摆位用的是 `player.transform.forward`（瞄准时带俯仰）——出生点 1.2m 前移与飞行方向
    //      会同时被俯仰拉低。
    //
    // 本类给出三条纯规则（零 Unity 依赖，xUnit 直接断言）：
    //   ① 起手高度 = 施法者脚底 + <see cref="LaunchHeightMeters"/>（= MeleeFxRules.MeleeFxHeight = 1.0m 腰部）
    //   ② 方向强制水平：y 分量置 0 后归一；水平分量过小（方向几乎垂直）则回退「施法者 forward 的水平化」，
    //      再退化才用 +Z —— 全程不允许 y 分量进入飞行方向
    //   ③ 每帧位置 = 水平推进 + y 恒等于起手高度（**禁地形贴合 / 禁 SnapToGround / 禁任何 y 改写**）
    //
    // 与宿主层 `DdHorizontalAim.Flatten` 的关系（避免「两边各写一套」的口径冲突）：
    //   · 宿主层要 Unity `Vector3` 时仍走既有单源 `DdHorizontalAim.Flatten`（拍平 → 退化回落 → +Z → 归一）；
    //   · 本类因 Core 零 Unity 依赖只能自带同义纯函数，**阈值与之逐位一致**（1e-4f），
    //     语义逐条对齐，不新增第三种口径（锁见 tests/RangeVfxCrescentFlightTests）。
    // ============================================================================================

    /// <summary>
    /// 剑气斩飞行月牙的起手高度与飞行方向单源：腰部起手 + 全程水平定高平飞。
    /// </summary>
    public static class CrescentFlightRules
    {
        // ------------------------------------------------------------------------------------------
        // 常量（改值 = 改端内观感，须尘拍板；区间/单源锁见 tests/RangeVfxCrescentFlightTests）
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 起手高度（米，相对施法者**脚底**）。与近战演出同一单源 ⇒ 腰部 1.0m。
        /// 单独留一个常量是为了将来只调月牙（例如抬到 1.15m）而不动横扫/弧光/枪尖的演出高度。
        /// </summary>
        public const float LaunchHeightMeters = MeleeFxRules.MeleeFxHeight;

        /// <summary>起手高度允许区间下界（米）：与近战演出同一带 [0.9, 1.1]。</summary>
        public const float LaunchHeightMinMeters = MeleeFxRules.MeleeFxHeightMin;

        /// <summary>起手高度允许区间上界（米）。</summary>
        public const float LaunchHeightMaxMeters = MeleeFxRules.MeleeFxHeightMax;

        /// <summary>
        /// 水平分量退化阈值（长度**平方**）：与宿主层 <c>DdHorizontalAim.MinSqrMagnitude</c>（1e-4f）同值，
        /// 低于此值视为「方向几乎竖直」⇒ 回退施法者 forward 的水平化。
        /// </summary>
        public const float MinHorizontalSqrMagnitude = 1e-4f;

        /// <summary>判定「方向已水平」的 y 容差（用来给每帧位置做断言，不影响运行期计算）。</summary>
        public const float HorizontalEpsilon = 1e-5f;

        /// <summary>
        /// legacy `SpawnCrescent` 的起手前移量（米）：只沿**水平化后的** forward 前移，不吃俯仰。
        /// 数值沿用改造前的 1.2m（端内已习惯的出刀距离），现由 Core 收口便于对账/锁定。
        /// </summary>
        public const float LegacyForwardOffsetMeters = 1.2f;

        /// <summary>
        /// 月牙是否允许被地形吸附 / 贴合高度：恒 <c>false</c>（语义常量）。
        /// 月牙是「腰部平飞的弧带」，贴地会当场退化成「从脚底飞出的地面特效」——锁用它做负向判据。
        /// </summary>
        public const bool AllowsGroundSnapping = false;

        /// <summary>月牙的 y 是否每帧钉在起手高度：恒 <c>true</c>（语义常量，锁用）。</summary>
        public const bool PinsHeightEveryFrame = true;

        // ------------------------------------------------------------------------------------------
        // 规则 ①：起手高度
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 起手世界 y = 施法者脚底 y + <see cref="LaunchHeightMeters"/>。
        /// 脚底 y 非法（NaN/Inf）时退化为纯高度，绝不把 NaN 传进 transform。
        /// </summary>
        public static float LaunchHeightWorld(float casterFeetY)
        {
            if (float.IsNaN(casterFeetY) || float.IsInfinity(casterFeetY)) return LaunchHeightMeters;
            return casterFeetY + LaunchHeightMeters;
        }

        /// <summary>起手高度是否落在拍板区间内（端内改常量后的自检）。</summary>
        public static bool IsLaunchHeightInBand()
        {
            return LaunchHeightMeters >= LaunchHeightMinMeters && LaunchHeightMeters <= LaunchHeightMaxMeters;
        }

        /// <summary>
        /// 起手世界点：脚底水平前移 <paramref name="forwardOffsetMeters"/>（方向先水平化）+ y 取起手高度。
        /// 两条月牙路径（legacy `SpawnCrescent` / 通用原语 `SpawnSingle`）共用同一条摆位算术。
        /// </summary>
        public static DdVec3 LaunchPosition(DdVec3 casterFeet, DdVec3 forward, float forwardOffsetMeters)
        {
            DdVec3 flat = Horizontalize(forward, forward);
            return new DdVec3(
                casterFeet.X + flat.X * forwardOffsetMeters,
                LaunchHeightWorld(casterFeet.Y),
                casterFeet.Z + flat.Z * forwardOffsetMeters);
        }

        // ------------------------------------------------------------------------------------------
        // 规则 ②：方向强制水平
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 把方向压成**水平单位向量**：y 分量直接置 0（丢弃，不是缩放）→ XZ 归一；
        /// 水平分量退化（几乎竖直）则改用 <paramref name="fallbackForward"/> 的水平化；
        /// 仍退化才回落 +Z。返回值的 Y 恒为 0。
        /// </summary>
        public static DdVec3 Horizontalize(DdVec3 dir, DdVec3 fallbackForward)
        {
            float x = dir.X;
            float z = dir.Z;
            float sq = x * x + z * z;
            if (sq < MinHorizontalSqrMagnitude)
            {
                x = fallbackForward.X;
                z = fallbackForward.Z;
                sq = x * x + z * z;
            }
            if (sq < MinHorizontalSqrMagnitude) return new DdVec3(0f, 0f, 1f);
            float len = (float)Math.Sqrt(sq);
            return new DdVec3(x / len, 0f, z / len);
        }

        /// <summary>方向是否已水平（|y| ≤ <see cref="HorizontalEpsilon"/>）。</summary>
        public static bool IsHorizontal(DdVec3 dir)
        {
            return IsHorizontal(dir, HorizontalEpsilon);
        }

        /// <summary>方向是否已水平（自定义容差）。</summary>
        public static bool IsHorizontal(DdVec3 dir, float epsilon)
        {
            return Math.Abs(dir.Y) <= epsilon;
        }

        // ------------------------------------------------------------------------------------------
        // 规则 ③：每帧定高推进
        // ------------------------------------------------------------------------------------------

        /// <summary>
        /// 每帧推进：水平方向 × 步长改写 X/Z，**Y 恒等于起手高度**（<see cref="PinsHeightEveryFrame"/>）。
        /// 传入的方向即使带垂直分量也只取水平部分（再归一），步长非法（NaN/Inf/负）按 0 处理。
        /// 本函数不含任何地形查询 —— 月牙不做贴地。
        /// </summary>
        public static DdVec3 Advance(DdVec3 current, DdVec3 dir, float step, float launchHeightY)
        {
            DdVec3 flat = Horizontalize(dir, dir);
            if (float.IsNaN(step) || float.IsInfinity(step) || step < 0f) step = 0f;
            float y = (float.IsNaN(launchHeightY) || float.IsInfinity(launchHeightY)) ? 0f : launchHeightY;
            return new DdVec3(current.X + flat.X * step, y, current.Z + flat.Z * step);
        }
    }
}
