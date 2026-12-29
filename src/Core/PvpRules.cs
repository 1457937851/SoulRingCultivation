using System;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-14d 魂技友伤总开关（纯核心层，零 Unity）。
    //
    // 诚实口径（提案 §5.1/§5.2 方案 A）：
    //   · 原版 Valheim **没有世界级 PvP 开关**——PvP 是每玩家 ZDO 布尔（Player.IsPVPEnabled），
    //     本开关只管「魂技视角」的玩家敌我判定，**不改原版武器/近战/箭的 PvP 判定**。
    //   · 关（默认）= 所有玩家在魂技眼里互为友军（朋友局不会被队友 AOE 打死）；
    //     开 = 沿用原版每玩家 PvP 双开关矩阵（**逐位一致**，含「单开 PvP = 既非敌亦非友」的第三态）。
    //   · include_players=1 是「无视总开关」的**显式出口**（定义作者自己声明「仍会打队友」），保留不吞。
    //   · 伤害分担层（AllyDamageShareRuntime）本单不接入（尘拍板 P6：先只管技能目标层，分担另立小单）。
    // ============================================================================================

    public static class PvpRules
    {
        /// <summary>
        /// 魂技视角的玩家敌对判定：总开关关 ⇒ 恒非敌对（全员友军）；
        /// 开 ⇒ 双开 PvP 才敌对（原版矩阵同口径）。
        /// </summary>
        public static bool AreHostile(bool casterPvp, bool targetPvp, bool friendlyFire)
        {
            if (!friendlyFire) return false;
            return casterPvp && targetPvp;
        }

        /// <summary>
        /// 魂技视角的玩家友军判定：总开关关 ⇒ 恒友军；
        /// 开 ⇒ 双关才友（**非** AreHostile 的简单取反——原版矩阵里「单开 PvP」是既非敌亦非友的
        /// 第三态，06 单 TargetAdmission 依赖这一态把单开玩家排除出候选，取反会改变基线行为）。
        /// </summary>
        public static bool AreFriendly(bool casterPvp, bool targetPvp, bool friendlyFire)
        {
            if (!friendlyFire) return true;
            return !casterPvp && !targetPvp;
        }
    }
}
