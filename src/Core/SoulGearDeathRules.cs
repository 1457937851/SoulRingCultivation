using System;

namespace DouluoDalu
{
    // m8-souldeath「器武魂死亡彻底消失」的纯规则真源（零 UnityEngine/BepInEx 依赖，离线可测）。
    //
    // 尘 2026-12-01 拍板原话：
    //   「器武魂在角色死亡后该彻底消失，直到角色再次召唤，不允许被任何人获取。」
    //
    // 三段语义，本类只负责判定，宿主（SkillSystem / 补丁类）只调用不重写：
    //   ① 死亡即销毁：本机玩家死亡瞬间，背包内全部 dd_soulbound 物品无条件销毁
    //      （世界全局键 DeathKeepInventory / DeathKeepEquip 不得豁免——由源码锁钉销毁方法体不得出现
    //        ZoneSystem/GlobalKeys 字样，而不是靠一个恒真常量自证）。
    //   ② 死亡期间零重生成：死亡态下 RefreshSoulWeapon 的「背包找不到就新建」分支整段不可达。
    //   ③ 禁取（R1 返工）：武魂装备不得跨背包搬运——存进容器拦、从容器/坟墓/地面取出拦，
    //      同背包内部整理放行，容器↔容器整包搬运放行。
    //
    // R1 返工的根因写在 EvaluateGearMove 上方：判据必须是「来源 + 目标」，绝不能是
    // 「调用瞬间物品是否已在目标背包里」——原版有两条 remove-first / 新建克隆路径会让后者恒假，
    // 于是在读档（Inventory.Load）与背包内占用格交换（InventoryGrid.DropItem）上凭空销毁装备。
    //
    // 范围：兽 / Boss 武魂无物品载体，本单零改动；归属 ID 绑定体系不在本单（禁取已满足「不允许任何人获取」）。
    public static class SoulGearDeathRules
    {
        /// <summary>武魂装备跨背包搬运的裁决结果（宿主据此决定放行/拦截 + 用哪条本地化文案）。</summary>
        public enum GearMoveVerdict
        {
            /// <summary>放行：非武魂装备、同背包内部整理、或与玩家背包无关的整包搬运。</summary>
            Allow = 0,
            /// <summary>拦：把武魂装备放进容器/物品架/交给其他玩家（沿用既有 soulbound_no_move 语义）。</summary>
            DenyIntoContainer = 1,
            /// <summary>拦：从容器（含坟墓）/ 地面把武魂装备收进任何玩家背包（含本人，本单新语义）。</summary>
            DenyIntake = 2
        }

        /// <summary>
        /// G1：该物品要不要在死亡瞬间销毁。入参即「是不是 dd_soulbound 武魂装备」；
        /// 普通物品零影响（死亡掉落逻辑保持原版）。
        /// </summary>
        public static bool ShouldPurgeOnDeath(bool isSoulboundItem)
        {
            return isSoulboundItem;
        }

        /// <summary>
        /// G2：死亡态下是否禁止召唤 / 重生成武魂装备。复活后 IsDead 转 false，召唤键恢复可用（G4）。
        /// </summary>
        public static bool ShouldBlockSummonWhileDead(bool isDead)
        {
            return isDead;
        }

        /// <summary>
        /// G3 唯一判定（源感知）。四个入参全部来自调用点的真实上下文，没有任何一条需要
        /// 「去目标背包里找物品」这种在 remove-first / 新建克隆路径上恒假的探测：
        ///   isSoulboundItem        —— 物品是否携带 dd_soulbound；
        ///   sameInventory          —— 源与目标是同一个 Inventory（背包内换格/分栈/整理）；
        ///   sourceIsPlayerInventory—— 源是玩家背包（真=随身携带，假=容器/坟墓/地面）；
        ///   destIsPlayerInventory  —— 目标是玩家背包。
        ///
        /// 裁决表（每条都有端外反编译证据与 xUnit 矩阵用例）：
        ///   非武魂装备                                   → Allow（无论怎么搬）
        ///   同背包（含占用格交换、空格搬运、分栈）         → Allow（随身携带，不是搬运）
        ///   玩家背包 → 容器/物品架                        → DenyIntoContainer（既有 no_move 语义，M3 统一）
        ///   容器/坟墓/地面 → 玩家背包                     → DenyIntake（含本人，破除「取回即拥有」）
        ///   容器 → 容器                                   → Allow（原版销毁箱子 Container.DropAllItems
        ///                                                  用 `while (NrOfItems>0) MoveAll` 转战利品袋，
        ///                                                  拦这里会变成死循环；且无玩家获得）
        /// </summary>
        public static GearMoveVerdict EvaluateGearMove(bool isSoulboundItem, bool sameInventory,
                                                       bool sourceIsPlayerInventory, bool destIsPlayerInventory)
        {
            if (!isSoulboundItem) return GearMoveVerdict.Allow;
            if (sameInventory) return GearMoveVerdict.Allow;
            if (destIsPlayerInventory) return GearMoveVerdict.DenyIntake;
            if (sourceIsPlayerInventory) return GearMoveVerdict.DenyIntoContainer;
            return GearMoveVerdict.Allow;
        }

        /// <summary>该裁决是否拦下（宿主 Prefix 直接 `return !blocks`）。</summary>
        public static bool Blocks(GearMoveVerdict verdict)
        {
            return verdict != GearMoveVerdict.Allow;
        }

        /// <summary>
        /// G3 拖放裁决（R2 N1 修复）：InventoryGrid.DropItem 的交换分支是**两件物品同时动手**的，
        /// 单看被拖件不够。反编译 InventoryGrid.cs:572-587：
        ///   :581 fromInventory.RemoveItem(item)                       ← 先把被拖件从来源删掉
        ///   :582 fromInventory.MoveItemToThis(m_inventory, itemAt,…)  ← 再把占位件搬回被拖件的原格（方向：dest → from）
        ///   :583 m_inventory.MoveItemToThis(fromInventory, item,…)    ← 最后把被拖件放进目标格
        /// 所以只要**任一件**该拦，就必须整体拦（且必须赶在 :581 之前），否则会出现
        /// 「被拖件已删、占位件留原地、被拖件入格又被拒 ⇒ 普通物品凭空销毁」。
        ///
        /// 入参：draggedIsSoulbound / occupantIsSoulbound（仅在交换分支有意义）、sameInventory（源=目标）、
        /// sourceIsPlayerInventory / destIsPlayerInventory（true=玩家背包），swapBranch=原版 :579 条件成立。
        /// 同包交换（sameInventory）永远放行：那是随身整理，且本单 B2 修复依赖它。
        /// </summary>
        public static GearMoveVerdict EvaluateDragDrop(bool draggedIsSoulbound, bool occupantIsSoulbound,
                                                       bool sameInventory, bool sourceIsPlayerInventory,
                                                       bool destIsPlayerInventory, bool swapBranch)
        {
            var dragged = EvaluateGearMove(draggedIsSoulbound, sameInventory, sourceIsPlayerInventory, destIsPlayerInventory);
            if (Blocks(dragged)) return dragged;
            if (!swapBranch || sameInventory) return GearMoveVerdict.Allow;
            // 占位件的搬运方向是 dest → from（InventoryGrid.cs:582 在 fromInventory 上以 m_inventory 为源调用），
            // 故把两个背包身份对调再裁一次。
            return EvaluateGearMove(occupantIsSoulbound, false, destIsPlayerInventory, sourceIsPlayerInventory);
        }
    }
}
