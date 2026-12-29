using System;

namespace DouluoDalu
{
    // ================================================================================================
    // M8 武魂装备纪律波（m8-equipdiscipline，尘 2026-12-01 拍板）—— 纯核心规则（Core 层，离线可测）。
    // 纯 netstandard2.1：不引用 UnityEngine / assembly_valheim / BepInEx / Harmony / Jotunn。
    //
    // 两条裁决在本文件的落点（原 ①「武器切换自动收起」已由 D 片删除，改由技能粒度施法门
    // SkillCastCapabilityRules.ShouldDenyUnarmedCast 接手：留包即可，不删件、不自动收起）：
    //   ② 甲三件禁卸：DenyManualUnequip（手动卸到背包）/ DenyEquipOver（同槽换装顶替）
    //      + ClassifyFrame/MergeOrigin（区分「手动」与「系统/撤销」发起方，撤销路径永不拦）
    //      + ShouldMonitorArmorSoul（甲系判定，禁误伤盾）。
    //   ③ 盾（Shield=5）既不在甲表也不在手持表内 ⇒ 自由卸（尘明确裁决）；甲禁卸只认 W11~W13，
    //      W22 / 兽 / Boss 天生不在 ShouldMonitorArmorSoul 的命中集内。
    //   ④ 兽/Boss 武魂**真身**期禁持械（truebody-unequip，尘 2026-12-07 拍板「真身期间加锁不让装备武器」）：
    //      真身窗口内手槽件一律禁装（含盾/火把/工具），开身当场把手上已装备的收回背包，退出不自动装回。
    //      器/辅助真身不在管辖内——它们真身期必须持械（武魂覆刃 + WeaponGlowFx 光膜贴在刀身上）。
    //
    // HasSoulbound 的「持有」语义本身**不改**（裁决③ / §8.5 清尾波 N6 落档）：纪律只由 ②（甲禁卸）与丢地防绕过执行。
    // 提示文案唯一真源在 L 本地化键（soul_armor_locked），Core 不存副本
    // （既有教训：Core 默认值禁两份；文案一致性由 tests 对 L 源文件断言）。
    //
    // ItemType 整数值（取证 E:/tools/dd-backlog/m6-07-ilspy/ItemDrop.cs:11 的
    // `ItemDrop.ItemData.ItemType` 枚举，Valheim 1.0.21；与 src/Core/EquipInventoryRules.cs 同源口径）：
    //   OneHandedWeapon=3 Bow=4 Shield=5 Helmet=6 Chest=7 Legs=11 TwoHandedWeapon=14 Torch=15
    //   Tool=19 TwoHandedWeaponLeft=22
    // 两条取证要点（禁凭印象，均已在反编译源码里核对）：
    //   - 弩（CrossbowArbalest/CrossbowRipper）的 ItemType 是 **Bow**（原版把弩归 Bow 类），
    //     长矛/长柄是 OneHandedWeapon ⇒ 都落在 s_heldWeaponTypes 内，无需单列；
    //   - 工具（镐/锤/锄，W15~W17）的 ItemType 是 **Tool=19**，而原版 `ItemData.IsWeapon()` **不含 Tool**
    //     （IsWeapon 只认 3/4/14/22/15，ItemDrop.cs:585）⇒ 手持定位必须把 Tool 计进来，
    //     否则工具武魂召唤当帧（手持 Tool）就被误判「非魂绑」瞬收。
    // ================================================================================================

    /// <summary>卸下/装备替换发起方的分类结果（<see cref="EquipDisciplineRules.ClassifyFrame"/> 的返回值）。</summary>
    public enum EquipCallOrigin
    {
        /// <summary>无法判定（栈里没有已登记的宿主帧，含第三方 Mod 直调）—— 宿主保守放行，绝不用「猜」去拦合法操作。</summary>
        Unknown = 0,
        /// <summary>系统/撤销路径：读档复位、死亡墓碑、退世界、换魂洗练、dd 测试命令、武魂自身装备/卸下。</summary>
        SystemDriven = 1,
        /// <summary>手动路径：背包右键卸下、拖拽换装、装备列点击卸下、快捷栏数字键换手持、原版长按装备动作队列。</summary>
        Manual = 2,
    }

    public static class EquipDisciplineRules
    {
        // 手持「武器 + 工具」类 ItemType（= 原版 IsWeapon() 集合 {3,4,14,22,15} ∪ Tool{19}）。
        // 用途：定位魂绑「手持件」（技能粒度施法门与 HUD 的手持判据）。盾（Shield=5）**故意不在**表内：盾不禁卸。
        private static readonly int[] s_heldWeaponTypes = { 3, 4, 14, 15, 19, 22 };

        // 甲三件槽位 ItemType：头/胸/腿（与 SkillSystem 的护甲扫描、CraftingTabEquipmentView 同口径）。
        private static readonly int[] s_armorTypes = { 6, 7, 11 };

        /// <summary>手持切换提示/拒绝提示的去抖窗口（秒）：MessageHud 是队列，连发会刷屏；宿主与测试读此单源。</summary>
        public const float MessageDebounceSeconds = 1.2f;

        /// <summary>是否手持「武器或工具」类物品（盾 / 护甲 / 弹药 / 饰品 / 消耗品均不算）。</summary>
        public static bool IsHeldWeaponType(int itemType)
        {
            for (int i = 0; i < s_heldWeaponTypes.Length; i++)
            {
                if (s_heldWeaponTypes[i] == itemType) return true;
            }
            return false;
        }

        /// <summary>是否甲三件槽位（头/胸/腿）。盾恒 false —— 盾不禁卸是裁决原文，误拦盾即违令。</summary>
        public static bool IsArmorSlotType(int itemType)
        {
            for (int i = 0; i < s_armorTypes.Length; i++)
            {
                if (s_armorTypes[i] == itemType) return true;
            }
            return false;
        }

        /// <summary>
        /// 是否「甲系武魂」（W11/W12/W13，DefenseArmor 档）—— B 两条拦截共用的甲系判定单源。
        /// 盾 W18（DefenseShield）恒 false：误拦盾即违令（测试锁）。未知 ID 回落 OffenseMelee ⇒ false。
        /// </summary>
        public static bool ShouldMonitorArmorSoul(string soulId)
        {
            return ArchetypeRules.Classify(soulId, ArchetypeRules.CategoryWeapon) == WuhunArchetype.DefenseArmor;
        }

        // ---------- 裁决②：甲三件开启期间禁手动卸 / 禁同槽顶替 ----------

        /// <summary>
        /// ①手动卸甲拦截：甲系武魂开启期间，卸下魂绑护甲（头/胸/腿）→ 拦。
        /// origin≠Manual（系统/撤销 / 判定不了）恒放行：U 收起、死亡墓碑、退世界、换魂、dd 命令、读档复位
        /// 一行不动（裁决「撤销路径不受拦截影响」；Unknown 保守放行，避免误伤未登记宿主与第三方 Mod）。
        /// 非魂绑件恒放行（持有语义外的自由件不受限）；盾 / 武器 / 其他物品恒放行（甲表只含头/胸/腿）。
        /// </summary>
        public static bool DenyManualUnequip(bool armorSoulActive, EquipCallOrigin origin, bool isSoulboundItem, int itemType)
        {
            if (!armorSoulActive) return false;
            if (origin != EquipCallOrigin.Manual) return false;
            if (!isSoulboundItem) return false;
            return IsArmorSlotType(itemType);
        }

        /// <summary>
        /// ②换装顶替拦截：甲系武魂开启期间，往魂绑护甲**正占着的槽位**再塞一件护甲 → 拦（槽位锁定，须先 U 收起）。
        /// slotCurrentSoulboundArmor=false（该槽当前不是魂绑护甲，含槽位为空）时放行 ——
        /// 允许玩家往魂绑护甲没占的槽位正常加甲（如只召了胸甲时仍可穿普通头盔）。
        /// 盾 / 武器 / 非护甲目标恒放行（IsArmorSlotType=false）。
        /// </summary>
        public static bool DenyEquipOver(bool armorSoulActive, EquipCallOrigin origin, bool slotCurrentSoulboundArmor, int targetType)
        {
            if (!armorSoulActive) return false;
            if (origin != EquipCallOrigin.Manual) return false;
            if (!slotCurrentSoulboundArmor) return false;
            return IsArmorSlotType(targetType);
        }

        // ---------- 裁决④：兽/Boss 武魂真身期禁持械（truebody-unequip，尘 2026-12-07 拍板） ----------

        // 「手槽」ItemType：能落到 Humanoid.m_rightItem / m_leftItem 的全部类型。取证 assembly_valheim 1.0.21
        // 反编译 Humanoid.EquipItem 的类型分派（Humanoid.cs:1055-1255）：
        //   Tool=19 → m_rightItem；Torch=15 → 右/左手；OneHandedWeapon=3 → 右/左手；Shield=5 → m_leftItem；
        //   Bow=4 → m_leftItem；TwoHandedWeapon=14 → 右手；TwoHandedWeaponLeft=22 → 左手。
        // 其余 Equipment 类型均不进手槽：Helmet=6/Chest=7/Legs=11（甲三件）、Shoulder=17（披风）、
        //   Utility=18（腰带）、Ammo=9/23（箭槽）、Trinket=24（饰品槽）—— 真身期不拦。
        // 故意与本文件的 s_heldWeaponTypes（魂绑手持 {3,4,14,15,19,22}，盾不在内）**分开两套**：
        //   那套是「魂绑手持件」口径（施法门 / HUD BLOCK 槽），盾按裁决③自由卸；本套是「手槽占用」口径，
        //   真身期要的是手上一件不留（含盾）。语义不同，禁合并——合并任一侧都会误伤另一侧的裁决。
        private static readonly int[] s_handSlotTypes = { 3, 4, 5, 14, 15, 19, 22 };

        /// <summary>是否手槽类型（武器 / 盾 / 火把 / 工具；甲三件、弹药、披风、腰带、饰品均不是）。</summary>
        public static bool IsHandSlotType(int itemType)
        {
            for (int i = 0; i < s_handSlotTypes.Length; i++)
            {
                if (s_handSlotTypes[i] == itemType) return true;
            }
            return false;
        }

        /// <summary>
        /// ④真身期禁持械：兽/Boss 真身窗口内，任何手槽件一律不可装（开身时已把手上那几件收回背包，
        /// 退出真身不自动装回——玩家自行重装）。
        /// <para>为什么只锁兽/Boss：器/辅助真身是「武魂覆刃」形态，真身期必须持械（光膜就贴在刀身上）；
        /// 「哪些魂属真身禁械档」由宿主用 BeastFormRules.IsBeastLike 判，本函数只吃结果真值。</para>
        /// <para>origin 口径与裁决②一致：只有 Manual（玩家手动）拦；SystemDriven（读档回装 / 换魂重装 /
        /// 武魂自身装备 / U 收起 / dd 命令）与 Unknown（第三方 Mod 直调 / 原版 Humanoid.ShowHandItems
        /// 回装隐藏件）一律放行——拦系统路径会让真身态与装备状态机互锁，拦 Unknown 会误伤未登记宿主。</para>
        /// </summary>
        public static bool DenyEquipDuringTrueBody(bool trueBodyHandLockActive, EquipCallOrigin origin, int targetType)
        {
            if (!trueBodyHandLockActive) return false;
            if (origin != EquipCallOrigin.Manual) return false;
            return IsHandSlotType(targetType);
        }

        // ---------- 发起方分类（宿主遍历调用栈，把每层帧喂进来；表在这里单源） ----------

        // 系统/撤销帧（取证：原版 Valheim 类型全在**全局命名空间**，DeclaringType.Name 无命名空间前缀。
        //   Humanoid.UnequipAllItems —— Player.CreateTombStone（墓碑）/ Player.Load（读档复位）都经它；
        //   Player.Load / Player.EquipInventoryItems —— 读档回装链：魂绑护甲 m_equipped 随存档序列化
        //     （Inventory.Save 写 equipped 位 / Load 的 AddItem 还原），回装若被禁卸拦住 → 重登裸身，必须放行；
        //   Player.CreateTombStone / Player.UnequipDeathDropItems —— 死亡掉落链（撤销路径，不得被拦）。
        //   取证行号：Player.cs:4786/5036（Load→UnequipAllItems / EquipInventoryItems）、:3265（UnequipDeathDropItems）、
        //                Humanoid.cs:1381（UnequipAllItems）。
        private const string FrameHumanoidUnequipAllItems = "Humanoid.UnequipAllItems";
        private const string FramePlayerUnequipDeathDropItems = "Player.UnequipDeathDropItems";
        private const string FramePlayerCreateTombStone = "Player.CreateTombStone";
        private const string FramePlayerLoad = "Player.Load";
        private const string FramePlayerEquipInventoryItems = "Player.EquipInventoryItems";

        // 手动帧（原版侧）：
        //   InventoryGrid —— 背包/容器格子（拖拽落格 DropItem、右键 m_onRightClick、选中 m_onSelected 回调宿主；
        //                    整类都是玩家操作 ⇒ 只登记类型名）；
        //   InventoryGui —— 上述事件的订阅者（OnSelectedItem / OnReleasedItem / OnRightClickItem；整类登记）；
        //   Humanoid.UseItem —— 右键使用/快捷栏数字键（Player.UseHotbarItem 也汇到它，Humanoid.cs:889）；
        //   Humanoid.DropItem —— 原版「丢出手上装备」（:814）：**必须记为系统帧**。
        //     因为它先调 UnequipItem（返回 void，:835）再无条件 `inventory.RemoveItem(item)`（:848），
        //     完全不关心卸下成不成：本闸若拦住它的卸下步骤，物品会被踢出背包而 Humanoid 槽字段
        //     仍指着它 → 脏引用（比放行更坑）。地面丢弃拦截自有同宿主 PatchSoulDrop（ItemDrop.DropItem）
        //     负责（它拦的是生成掉落物那一步），两道机制各管一层、不互踩。
        //   Humanoid.ToggleEquipped / Player.ToggleEquipped —— 卸/装切换（Player 重写版 :7274 才是真实执行体，
        //     两道都登记防虚分发估计错）；
        //   Player.UpdateActionQueue —— 原版长按装备/卸下的动作队列出队执行（:7411-7414 调 EquipItem/UnequipItem）。
        //     （订正：该方法不叫 ProcessMinorActions；名字已在 _tmp_player.cs 里逐行核对）
        private const string FrameTypeInventoryGrid = "InventoryGrid";
        private const string FrameTypeInventoryGui = "InventoryGui";
        private const string FrameHumanoidUseItem = "Humanoid.UseItem";
        private const string FrameHumanoidToggleEquipped = "Humanoid.ToggleEquipped";
        private const string FramePlayerToggleEquipped = "Player.ToggleEquipped";
        private const string FramePlayerUpdateActionQueue = "Player.UpdateActionQueue";

        // 本 Mod 程序集内的「手动 UI」类型（整类登记）：魂师属性面板装备列点击卸下（CraftingTabEquipmentView.OnSlotClicked）。
        // 其余 Mod 侧装备/卸下调用（SkillSystem.RemoveSoulboundGear / EquipSoulItem / ForceEquipSoulItem /
        // RefreshSoulWeapon / BeastForm 附体收武 / ConsoleCommands dd_equip·dd_unequip / PassiveRuntime 死亡补撤）
        // 全是系统/撤销或武魂自身重建路径 ⇒ Mod 帧默认 SystemDriven 放行。
        // ⚠ 将来 Mod 新增「玩家可点击卸装」的 UI 类型时，必须登记进本表，否则纪律对它失效（源码锁测试提醒）。
        private const string ModTypeCraftingTabEquipmentView = "CraftingTabEquipmentView";

        /// <summary>
        /// 把一层调用栈帧（类型名 + 方法名 + 是否本 Mod 程序集）归类为系统 / 手动 / 未知。
        ///   - 本 Mod 帧：只有 `ModTypeCraftingTabEquipmentView`（魂师属性面板装备列点击）→ Manual，其余 → SystemDriven（Mod 内部调用默认视为系统/撤销）；
        ///   - 原版/第三方帧：先查系统表（精确「类型.方法」），再查手动表（允许只写类型名做整类登记），
        ///     都不命中 → Unknown（宿主保守放行）；
        ///   - 空类型名 → Unknown。
        /// 系统表优先于手动表（当前两表无交集；优先级只为防将来误登记把撤销链拦死）。
        /// </summary>
        public static EquipCallOrigin ClassifyFrame(string typeName, string methodName, bool isModFrame)
        {
            string type = (typeName ?? string.Empty).Trim();
            if (type.Length == 0) return EquipCallOrigin.Unknown;

            if (isModFrame)
            {
                return string.Equals(type, ModTypeCraftingTabEquipmentView, StringComparison.Ordinal)
                    ? EquipCallOrigin.Manual
                    : EquipCallOrigin.SystemDriven;
            }

            string method = (methodName ?? string.Empty).Trim();
            string full = method.Length == 0 ? type : type + "." + method;

            if (full == FrameHumanoidUnequipAllItems || full == FramePlayerUnequipDeathDropItems
                || full == FramePlayerCreateTombStone || full == FramePlayerLoad
                || full == FramePlayerEquipInventoryItems || full == "Humanoid.DropItem")
            {
                return EquipCallOrigin.SystemDriven;
            }
            if (type == FrameTypeInventoryGrid || type == FrameTypeInventoryGui
                || full == FrameHumanoidUseItem
                || full == FrameHumanoidToggleEquipped
                || full == FramePlayerToggleEquipped || full == FramePlayerUpdateActionQueue)
            {
                return EquipCallOrigin.Manual;
            }
            return EquipCallOrigin.Unknown;
        }

        /// <summary>
        /// 「整链强制系统」帧判定（宿主 ClassifyOrigin 整栈预扫用）：命中即整条调用链归 SystemDriven，
        /// **不参与手动优先归并**。目前只有 `Humanoid.DropItem`：它先 `UnequipItem`（返回 void）再**无条件**
        /// `RemoveItem`，拦下卸下步会让物品出包而槽字段仍指向它（脏引用，比放行更坑）。
        /// 注：`ClassifyFrame` 虽然也把 DropItem 列在系统表里，但 `MergeOrigin` 是手动优先——
        /// 拖拽丢地的栈里同时有 `InventoryGrid`/`InventoryGui` 手动帧，光靠分类表仍会被判 Manual，
        /// 故宿主必须先整栈预扫本判据（源码锁 `SourceLock_DropItemChainForcesSystemDriven`）。
        /// </summary>
        public static bool IsSystemOverrideFrame(string typeName, string methodName)
        {
            return string.Equals(typeName, "Humanoid", StringComparison.Ordinal)
                && string.Equals(methodName, "DropItem", StringComparison.Ordinal);
        }

        /// <summary>
        /// 多帧归并：手动优先（任一帧 Manual 即拦），其次系统帧（任一 SystemDriven 即放行），否则 Unknown。
        /// 手动优先的理由：拖拽/右键的栈里可能同帧出现原版窗口管理类帧，真正的玩家操作帧一旦命中即拦；
        /// 反之撤销链（Load/墓碑/收起）不会包含 InventoryGrid/Gui/UseItem 帧，两不互踩。
        /// </summary>
        public static EquipCallOrigin MergeOrigin(EquipCallOrigin accumulated, EquipCallOrigin frame)
        {
            if (accumulated == EquipCallOrigin.Manual || frame == EquipCallOrigin.Manual) return EquipCallOrigin.Manual;
            if (accumulated == EquipCallOrigin.SystemDriven || frame == EquipCallOrigin.SystemDriven) return EquipCallOrigin.SystemDriven;
            return EquipCallOrigin.Unknown;
        }

        // ---------- 提示去抖 ----------

        /// <summary>提示是否该发（MessageHud 是队列，连点会刷屏）。now/last 必须同一时钟（宿主 Time.unscaledTime）。</summary>
        public static bool ShouldShowMessage(float now, float lastShown, float minIntervalSeconds)
        {
            if (minIntervalSeconds <= 0f) return true;
            return now - lastShown >= minIntervalSeconds;
        }

        // D 片注：原 ① 的 category 前置门（ShouldMonitorHand）已删，本助手暂无消费者；
        // 按「不顺手删测试未覆盖的东西」的口径保留，清理单裁定后再删。
        private static bool IsWeaponCategory(string category)
        {
            return string.Equals((category ?? string.Empty).Trim(), ArchetypeRules.CategoryWeapon, StringComparison.OrdinalIgnoreCase);
        }
    }
}
