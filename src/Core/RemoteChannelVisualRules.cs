namespace DouluoDalu
{
    // ============================================================================================
    // 联机表现 C · Wave 1（#33 引导圆心跟随 + cone/line 引导远端重建）的纯规则单源。
    // 纯核心层：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // 协议零改动（FieldCount 仍 33、RPC 仍 37、ZDO 键/cfg/数据表零新增）：
    //   ① **圆心跟随**：远端域注册条目已知 `caster`；「锚点是否 = 施法者」由本文件按选敌形态判
    //      （自体型选敌 = 锚点在施法者身上 ⇒ 远端引导宿主每帧跟到施法者位置）；
    //      AimPoint 锚点（准星落点）保持钉点（本地也不跟人）。
    //   ② **cone/line 引导**：引导（zoneKind=2）的锥/线形状**借用既有余留形状段**
    //      （LingerShape / LingerA / LingerB / LingerPos + YawDeg 复用）携带 —— 引导单源
    //      `RangeVfxBudgetRules.ShouldSpawnLinger(isChannel=true)` 恒 false ⇒ 引导施放**不会**产生
    //      常规余留圈，余留形状段对 zoneKind=2 的包本来恒为空，借用零冲突、零新段。
    //      接收侧据此谓词「抑制余留圈重放 + 交给远端域线框重建」（<see cref="IsChannelShapeCarrier"/>）。
    //   局限（已知并接受，见 .scratch/mp-remote-visual-c/audit.md §2 #33）：载荷不带 targeting 的
    //   Center 模式（Self/Point/Target），EnemyCirclePoint 一律按「钉点不跟人」处理（近似）。
    // ============================================================================================

    /// <summary>远端引导（zoneKind=2）表现重建的纯判据（联机表现 C · Wave 1）。</summary>
    public static class RemoteChannelVisualRules
    {
        /// <summary>
        /// 引导 cone/line 形状借用余留形状段时的「占位秒数」（去 = <see cref="RangeVfxBudgetRules.LingerSeconds"/>）。
        /// 用途仅为过 <see cref="SkillCastRangeRules.Sanitize"/> 的 HasLinger「秒数 &gt; 0」门槛；
        /// 接收侧按 <see cref="IsChannelShapeCarrier"/> 把它当形状载体（**不作时长消费**）。
        /// </summary>
        public const float ChannelShapeCarrierSeconds = RangeVfxBudgetRules.LingerSeconds;

        /// <summary>
        /// 本包是不是「引导 cone/line 形状载体」：HasZone + zoneKind=2（引导）+ HasLinger + 形状为 Cone/Line。
        /// true ⇒ 接收侧**不**走常规余留圈重放（<c>DdRangeLingerVfx.SpawnRemote</c>），改由远端引导域线框重建。
        /// 引导施放的常规 linger 恒不写（ShouldSpawnLinger(isChannel) 恒 false）⇒ 该组合只可能来自形状载体。
        /// </summary>
        public static bool IsChannelShapeCarrier(SkillCastRangePayload range)
        {
            if (range == null) return false;
            if (!range.HasZone || !range.HasLinger) return false;
            if (SkillCastRangeRules.NormalizeZoneKind(range.ZoneKind) != SkillCastRangeRules.ZoneKindChannel) return false;
            return range.LingerShape == AimShapeKind.Cone || range.LingerShape == AimShapeKind.Line;
        }

        /// <summary>
        /// 选敌形态的投影锚点是否在施法者身上（对应 <c>AimFeedbackRules.ShapeOf</c> 的 <c>AimAnchorKind.Caster</c>）：
        /// 自体型圆域（Self / EnemyCircleSelf / AlliesRadius）+ 锥/线（EnemyCone / EnemyFrontSingle / EnemyLine
        /// —— ConeSpec/LineSpec 锚点恒为 Caster）。
        /// EnemyCirclePoint / WorldTerrain（准星落点，默认锚点 AimPoint）与 None 返回 false。
        /// </summary>
        public static bool ChannelAnchorFollowsCaster(SkillTargeting targeting)
        {
            switch (targeting)
            {
                case SkillTargeting.Self:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCone:
                case SkillTargeting.EnemyFrontSingle:
                case SkillTargeting.EnemyLine:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 远端引导宿主是否应每帧跟随施法者：仅「引导（zoneKind=2）+ HasZone + 自体型选敌」。
        /// 领域/陷阱（0/1）恒 false（保持既有钉点口径，不受 targeting 影响）。
        /// </summary>
        public static bool ShouldFollowCaster(SkillCastRangePayload range, SkillTargeting targeting)
        {
            if (range == null || !range.HasZone) return false;
            if (SkillCastRangeRules.NormalizeZoneKind(range.ZoneKind) != SkillCastRangeRules.ZoneKindChannel) return false;
            return ChannelAnchorFollowsCaster(targeting);
        }
    }
}
