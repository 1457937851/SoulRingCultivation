namespace DouluoDalu
{
    // ============================================================================================
    // 机制补齐波 · 批 3 · P1-16：天降武器（`projectile` + `delivery_params:fall=1`）的**落点跟踪规则**
    // （纯核心层，零 Unity / BepInEx / ZDO / RPC 引用）。
    //
    // 背景（规格 §2.6）：`SpawnVolley` 的 falling 分支在**出生帧**把落点冻结为
    // `SnapToGroundBelow(ctx.AimPoint)`；实读 5 条 `fall=1` 定义的落体时长 1.0-1.3s
    // （spawn_height 20-24m / speed 18-20）⇒ 移动中的怪必然脱靶。
    //
    // 本文件只给两条纯函数（判据与落点），宿主 `DdPrimitiveProjectile.TrackFallLanding` 是唯一调用方：
    //   · 跟踪只改**水平 x/z**，y 恒取地面吸附（禁逐帧重力扫掠，防抖）；
    //   · 目标死亡 / 无目标 / 走出锁定半径 ⇒ **冻结最后有效落点**（不追尸体、不追出图）；
    //   · `maxLock <= 0` = 不限（沿用 targeting.range 的 0 哨兵语义）。
    //
    // **禁**把跟踪塞进 `SkillProjectiles.AimPoint`：那是全技能瞄准单源，改它会把「跟目标」
    // 泄漏到所有 `enemy_circle_point` 技能（源码锁见 tests/SkillFallLandingRulesTests.cs）。
    // ============================================================================================
    public static class SkillFallLandingRules
    {
        /// <summary>
        /// 本帧是否继续跟随：无目标 / 目标已死 / 超出锁定半径 ⇒ false（调用方随即冻结当前落点）。
        /// <paramref name="distance"/> = 目标相对**施放瞬间位置**的水平位移（跟踪预算，不是到施法者的距离）；
        /// <paramref name="maxLock"/> ≤ 0 = 不限（与 targeting.range 的 0 哨兵同义）。
        /// </summary>
        public static bool ShouldFollow(bool hasTarget, bool targetAlive, float distance, float maxLock)
        {
            if (!hasTarget || !targetAlive) return false;
            if (maxLock > 0f && distance > maxLock) return false;
            return true;
        }

        /// <summary>
        /// 解算本帧落点：<paramref name="follow"/>=false ⇒ 原样返回 <paramref name="aimGround"/>（冻结）；
        /// true ⇒ 取目标的水平位置 + <paramref name="aimGround"/> 的地面高度（**y 不吃目标高度**：
        /// 飞行/跳跃中的怪不会把落点抬到天上，竖直口径仍归宿主 SnapToGroundBelow）。
        /// </summary>
        public static DdVec3 Resolve(DdVec3 aimGround, DdVec3 targetPos, bool follow)
        {
            if (!follow) return aimGround;
            return new DdVec3(targetPos.X, aimGround.Y, targetPos.Z);
        }
    }
}
