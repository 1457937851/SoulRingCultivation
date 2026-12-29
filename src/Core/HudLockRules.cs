using System;

namespace DouluoDalu
{
    // ============================================================================================
    // 器武魂「留包即可」波 · G 片 —— HUD 技能槽「未手持」灰锁的**唯一判据**（纯 Core，零 Unity）。
    //
    // 为什么不把两个布尔在宿主里直接用 && 拼起来（那样也能跑，但会分叉）：
    //   · **门与槽必须同源**。拒放判据在 C 片已经单源到 `SkillCastCapabilityRules.ShouldDenyUnarmedCast`
    //     （四个入参 = 器武魂位 / 背包有件位 / 手持位 / 该技该不该拦位），HUD 若自己再写一遍（`IsLocked |= ...`），
    //     两边任一改动就会出现「槽是灰的，按下去却放得出来」或「槽正常，按下去被拒」——规格 A2 要堵的就是这个坑。
    //     因此本类**不重写**任何一条能力位判据：能力位仍由 `BlocksWhenUnarmed` 算，四道闸仍由
    //     `ShouldDenyUnarmedCast` 算，这里只加规格 A2 的第三条。
    //   · **toggle 已开启的槽不变灰**（规格 A2 原文）。理由是功能性的，不是美观：开关技在无手持时
    //     「关不掉」才是 bug（C 片把门放在 `TryHandleToggleOff` **之后**就是为了开关关得掉）。
    //     槽一旦灰掉，玩家会读成「已经锁死、按了也没用」，于是不敢按第二下 —— 而第二下正是关闭。
    //
    // 判据（逐字对应规格 A2）：
    //   lock = !toggleActive && ShouldDenyUnarmedCast(isWeaponSoul, hasSoulbound, holding, blocksWhenUnarmed)
    // ============================================================================================

    /// <summary>HUD 技能槽「未手持武魂武器」灰锁判据（规格 cast-gate-spec-draft.md §0 A2 / §5-1）。</summary>
    public static class HudLockRules
    {
        /// <summary>
        /// 该槽是否要因为「背包有件但没拿在手上」而变灰。
        /// <para>
        /// 五个入参的语义与顺序与施法门一一对应（后四个直接转发给
        /// <see cref="SkillCastCapabilityRules.ShouldDenyUnarmedCast"/>，一个都不改语义）：
        /// <paramref name="isWeaponSoul"/> 器武魂位 / <paramref name="hasSoulboundInInventory"/> 背包有件位 /
        /// <paramref name="holdingSoulboundHand"/> 手持位（**含隐藏槽**，宿主必须用那一对助手）/ 
        /// <paramref name="blocksWhenUnarmed"/> 能力位（一律由 <see cref="SkillCastCapabilityRules.BlocksWhenUnarmed(SkillPrimitivePlan)"/> 算）。
        /// </para>
        /// <para>
        /// 唯一的第五入参是本片新增的 <paramref name="toggleActive"/>：该技当前是否处于开关态（ON）。
        /// ON ⇒ 恒 false（不变灰）——不看其余四个，因为「开着的开关技必须还能被关掉」优先于灰锁提示。
        /// </para>
        /// 纯函数：零状态、零分配、零 Unity 引用；真值表在 `UnarmedHudLockTests` 逐行锁死。
        /// </summary>
        public static bool ShouldLockForUnarmed(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed,
            bool toggleActive)
        {
            // 开关态先行短路：ON 的槽永不变灰（本片唯一新增语义，其余一律复用施法门那道唯一判据）。
            if (toggleActive) return false;
            return SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed);
        }

        /// <summary>
        /// 方案2 重载（尘 2026-12-17 拍板；HUD 灰锁唯一调用形状）：多传两个布尔
        /// 「是否盾牌武魂（W18）」与「魂绑盾是否实际装备在副手」，其余逐字转发给
        /// <see cref="SkillCastCapabilityRules.ShouldDenyUnarmedCast(bool,bool,bool,bool,bool,bool)"/>。
        /// 「满足手持要求」的判据单源在 <see cref="SkillCastCapabilityRules.IsSoulboundHoldSatisfied"/>：
        /// 装副手 ⇒ 槽不变灰（与施放门放行一致）；只在包里没装 ⇒ 照旧变灰（方案2）。
        /// </summary>
        public static bool ShouldLockForUnarmed(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed,
            bool toggleActive,
            bool isShieldSoul,
            bool equippedSoulboundShield)
        {
            if (toggleActive) return false;
            return SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed,
                isShieldSoul, equippedSoulboundShield);
        }

        /// <summary>
        /// 背包施法豁免重载（尘 2026-12-20 拍板；HUD 灰锁唯一调用形状）：多传武魂 id，逐字转发
        /// <see cref="SkillCastCapabilityRules.ShouldDenyUnarmedCast(bool,bool,bool,bool,bool,bool,string)"/>。
        /// W16/W17/W22 三只有件在背包即不置灰（与施放门同源豁免）；其它武魂/开关态语义不变。
        /// </summary>
        public static bool ShouldLockForUnarmed(
            bool isWeaponSoul,
            bool hasSoulboundInInventory,
            bool holdingSoulboundHand,
            bool blocksWhenUnarmed,
            bool toggleActive,
            bool isShieldSoul,
            bool equippedSoulboundShield,
            string soulId)
        {
            if (toggleActive) return false;
            return SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                isWeaponSoul, hasSoulboundInInventory, holdingSoulboundHand, blocksWhenUnarmed,
                isShieldSoul, equippedSoulboundShield, soulId);
        }
    }
}
