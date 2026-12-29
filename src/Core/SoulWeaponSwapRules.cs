namespace DouluoDalu
{
    // ================================================================================================
    // F2（换档位静默丢手持 · 产品侧方案 A）：RefreshSoulWeapon 换预制体分支的纯规则（Core 层，离线可测）。
    // 背景：dd_setsoul 同武魂重掷档位 / 管理面同武魂换档 / 任何持械期间改 ModelTier 的入口，都会经 60 帧
    // reconciler → RefreshArchetypeVitals → RefreshSoulWeapon(soul, player, force=false, equip=false) 换预制体。
    // 旧行为：equip=false 只造新件进背包，却把原本手持的旧件卸下并删掉 ⇒ 手持槽变空（NeedHeldWeapon）。
    // 修法：换预制体前记 wasHeld（右/左/隐藏右/隐藏左四槽引用等于旧件，与施放门 IsHoldingSoulboundHandItem 同尺），
    //       equip || wasHeld 就装备新件；删旧前 old.m_equipped || wasHeld 走原版 UnequipItem（顺带清隐藏槽引用）。
    // 同预制体刷新数值分支不消费本规则；equip=true 调用点行为一字不变。
    // ================================================================================================
    public static class SoulWeaponSwapRules
    {
        /// <summary>
        /// 旧魂绑件是否正被玩家拿在手上：右手/左手/隐藏右手/隐藏左手任一槽引用等于旧件即算。
        /// 隐藏槽＝原版 Humanoid.HideHandItems（工作台/床/游泳/进食）临时收起的件，玩家并未换装，同样算手持。
        /// </summary>
        public static bool IsOldItemHeld(bool rightIsOld, bool leftIsOld, bool hiddenRightIsOld, bool hiddenLeftIsOld)
        {
            return rightIsOld || leftIsOld || hiddenRightIsOld || hiddenLeftIsOld;
        }

        /// <summary>
        /// 换预制体时是否把新件装到手上：显式请求装备（equip=true，如 U 召唤/ActivateSoulWeapon）
        /// 或旧件原本就手持（wasHeld=true，方案 A 主路径）⇒ 装；否则（空手/背包里没装备/兽真身已收手）不装。
        /// </summary>
        public static bool ShouldEquipReplacement(bool equipRequested, bool oldWasHeld)
        {
            return equipRequested || oldWasHeld;
        }

        /// <summary>
        /// 删旧件前是否先走原版 UnequipItem：正常手持（m_equipped=true）或 wasHeld（含隐藏槽——
        /// 隐藏态下原版 HideHandItems 已先 UnequipItem，m_equipped=false 但槽里仍有引用，需 UnequipItem 清引用防悬空）。
        /// </summary>
        public static bool ShouldUnequipOldBeforeRemove(bool oldEquipped, bool oldWasHeld)
        {
            return oldEquipped || oldWasHeld;
        }
    }
}
