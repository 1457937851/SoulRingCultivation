namespace DouluoDalu
{
    // ============================================================================================
    // 立体范围特效 · 远端（队友端）形状推导纯规则（零 Unity，xUnit 直测）。
    //
    // 背景：瞬时范围技能的立体元素幕（2.2m 元素环幕/弧幕/幕墙，RangeVolumeVfx）原本只在本地玩家播；
    // 远端接收端只有扩展载荷（SkillCastRangePayload，第 34 段 Element + 几何字段）与按 skill_id 回查定义得到的
    // 快照 Targeting（RemoteCastVisualSpec.Targeting）。本文件把「载荷几何 + 快照 Targeting」还原成与本地
    // InstantRangeVfx 同一口径的 AimShapeSpec（形状映射镜像 AimFeedbackRules.ShapeOf，尺寸逐字段吃载荷、不重算不钳制）。
    //
    // 独立成文件（而非塞进 SkillCastRangePayload.cs）：后者有源码负锁「载荷文件不得出现 Targeting」，
    // 不把选敌形状字段塞进线上载荷（本文件只读载荷 + 快照，不改载荷布局语义）。
    // ============================================================================================

    /// <summary>远端立体范围特效形状推导（纯函数、零状态）。</summary>
    public static class RangeVolumeRemoteRules
    {
        /// <summary>
        /// 从扩展载荷几何字段 + 远端快照 targeting 还原与本地 InstantRangeVfx 同口径的 AimShapeSpec：
        ///   圆系（AlliesRadius/EnemyCircleSelf/EnemyCirclePoint/WorldTerrain）→ Circle，Radius = 载荷 Radius；
        ///   EnemyCone / EnemyFrontSingle → Cone，张角 = 载荷 Angle、半径 = 载荷 Length；
        ///   EnemyLine → Line，长 = 载荷 Length、宽 = 载荷 LingerB（仅当 HasLinger 且 LingerShape==Line 时，
        ///     与本地 Shape.Width 同源）；缺余留形状段（旧包/cfg 关余留）⇒ 回退 RangeVolumeRemoteFallbackLineWidth 常量。
        /// 返回 false = 不可画（无 CastGeometry / 非圆线锥 / 尺寸非法退化）。
        /// </summary>
        public static bool TryBuildShape(SkillCastRangePayload p, SkillTargeting targeting, out AimShapeSpec shape)
        {
            shape = AimShapeSpec.None;
            if (p == null || !p.HasCastGeometry) return false;
            switch (targeting)
            {
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.WorldTerrain:
                    if (!(p.Radius > 0f) || !SkillCastRangeRules.IsFinite(p.Radius)) return false;
                    shape = new AimShapeSpec(AimShapeKind.Circle, AimAnchorKind.AimPoint, p.Radius, 0f, 0f, 0f, 0f, true);
                    return true;
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyFrontSingle:
                    if (!(p.Angle > 0f) || !SkillCastRangeRules.IsFinite(p.Angle)
                        || !(p.Length > 0f) || !SkillCastRangeRules.IsFinite(p.Length)) return false;
                    shape = new AimShapeSpec(AimShapeKind.Cone, AimAnchorKind.Caster, 0f, p.Angle, 0f, 0f, p.Length, true);
                    return true;
                case SkillTargeting.EnemyLine:
                    if (!(p.Length > 0f) || !SkillCastRangeRules.IsFinite(p.Length)) return false;
                    float width = p.HasLinger && p.LingerShape == AimShapeKind.Line
                        && p.LingerB > 0f && SkillCastRangeRules.IsFinite(p.LingerB)
                        ? p.LingerB
                        : ZoneCircleRules.RangeVolumeRemoteFallbackLineWidth;
                    shape = new AimShapeSpec(AimShapeKind.Line, AimAnchorKind.Caster, 0f, 0f, p.Length, width, 0f, true);
                    return true;
            }
            return false;
        }
    }
}
