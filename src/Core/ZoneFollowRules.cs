using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）的纯规则单源。
    // 纯核心层：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接断言。
    //
    // 键面契约（wire = delivery_params.follow_caster；v4 存放 = delivery.zone.follow_caster）：
    //   · "1" = 开；关 = 删键（不留 "0" 死值，同 toggle_origin 先例）；值域属 flag 族（IsFlagValue 只收 0/1）；
    //   · 全仓引用本文件 ParamKey 常量，禁再写第二份字面量。
    //
    // 三条拍板口径（spec-zone-follow.md §2 / §4.5 / §4.6）：
    //   ① 只有「以施法者为释放中心」的目标方式允许跟随 —— 远程选点（enemy_circle_point）不显示开关、
    //      切目标自动删键、lint 红码 remote_point_follow_forbidden、运行期计划层归一为不跟随；
    //      判据转调远端引导圆心单源 RemoteChannelVisualRules.ChannelAnchorFollowsCaster（同一件事，禁另写 switch）。
    //   ② 烟幕遮蔽域禁开跟随 —— 判据单源在 SkillConcealRules.IsSmokeZoneFollowForbidden。
    //   ③ 跟随免费（计价不加费率行）。
    // ============================================================================================

    /// <summary>「持续区域跟随施法者」的键名单源与可跟随判据（区域跟随恢复批）。</summary>
    public static class ZoneFollowRules
    {
        /// <summary>
        /// wire 键名（`delivery_params.follow_caster`）与 v4 存放键名（`delivery.zone.follow_caster`）同一拼写。
        /// 全仓唯一字面量出处。
        /// </summary>
        public const string ParamKey = "follow_caster";

        /// <summary>
        /// 该目标方式的选区锚点是否在施法者身上（= 该目标方式下允许「跟随施法者」）。
        /// 直接转调远端引导圆心单源 <see cref="RemoteChannelVisualRules.ChannelAnchorFollowsCaster"/>：
        /// Self / EnemyCircleSelf / AlliesRadius / EnemyCone / EnemyFrontSingle / EnemyLine = true；
        /// EnemyCirclePoint / WorldTerrain / None = false（域心在准星落点，跟人走会和瞄准矛盾）。
        /// </summary>
        public static bool CanFollow(SkillTargeting targeting)
        {
            return RemoteChannelVisualRules.ChannelAnchorFollowsCaster(targeting);
        }

        /// <summary>投送参数字典里 `follow_caster` 是否读作开（只认去空白后字面 "1"；缺键 / "0" / 脏值 = 关）。</summary>
        public static bool IsFollowOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(ParamKey, out raw)) return false;
            return string.Equals(raw == null ? "" : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 远程选点禁跟随（lint 红码 `remote_point_follow_forbidden` 的判据单源）：
        /// 投送 = persistent_zone ∧ follow_caster 开 ∧ 目标 = 远程选点（enemy_circle_point）。
        /// </summary>
        public static bool IsRemotePointFollowForbidden(SkillDelivery delivery, IDictionary<string, string> deliveryParams,
            SkillTargeting targeting)
        {
            return delivery == SkillDelivery.PersistentZone
                   && IsFollowOn(deliveryParams)
                   && targeting == SkillTargeting.EnemyCirclePoint;
        }

        /// <summary>
        /// 切换到不允许跟随的目标方式时自动删键（幂等；缺键 / 允许的目标 = 合法无操作）。
        /// 入口：ForgePanelLayerMap.TryWriteTargetKind（卡片内 target.kind 下拉）+ SkillForgeEditing.RebuildParamDictFor（顶层 Select 路）。
        /// </summary>
        public static bool ClearIfNotAllowed(SkillDefV3 def)
        {
            if (def == null) return false;
            return ClearIfNotAllowed(def, def.Targeting);
        }

        /// <summary>同上，按调用方解析出的目标方式判定（RebuildParamDictFor 拿 enumWire 时用）。</summary>
        public static bool ClearIfNotAllowed(SkillDefV3 def, SkillTargeting targeting)
        {
            if (def == null || def.DeliveryParams == null) return false;
            if (CanFollow(targeting)) return false;
            return def.DeliveryParams.Remove(ParamKey);
        }
    }
}
