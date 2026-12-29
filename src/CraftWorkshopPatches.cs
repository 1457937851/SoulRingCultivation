using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // [D-wave S1] 制作系统波 D · 「制作工坊」补丁族（三件套里的 ③）——本文件是 **D 波唯一的 Harmony 面**。
    //
    // 骨架（S1）只交付「钩子值域 + 纯规则 + 能力账本 + 装填/清场」；D1-D7 的具体能力补丁（下表 P1-P13）
    // 连同各自的 Core 判定公式一起，在后续切片落地并各自配锁与变异。理由：补丁是全波风险最高的面
    // （P1 改的是**全局**站点判定），必须与它的真值表用例、源码锁、端内验收项同片交付。
    //
    // ---- 补丁归属表（单源；规格 §1.3 / §2.3 / §3.3 / §4.3 / §5.3 / §6.3）----
    //   ✅ 片 S2（D1 免工作台）：
    //      P1  Player.RequiredCraftingStation Prefix —— 免工作台造**新物件**（qualityLevel<=1），
    //          判据单源 = Core <see cref="CraftAutomationRules.CanCraftWithoutStation"/>；
    //      P2  InventoryGui.UpdateRecipe Postfix —— 只把 m_craftButton.interactable 翻成 true 一个布尔，
    //          前置复核仍走原版 player.HaveRequirements（材料 / DLC 门槛**原样**生效）。
    //   ✅ 片 S3（算术族）：D2 天工造物（P3/P4/P5）+ D3 省材建造（P6/P7/P8）
    //      P3  InventoryGui.DoCrafting Prefix/Finalizer —— 制作作用域标记（P4 写标记 / P8 让位读它）
    //      P4  Inventory.AddItem Postfix —— D2 耐久标记（dd_dur_x2）+ 出厂即满（唯一成品出口）
    //      P5  ItemDrop.ItemData.GetMaxDurability Postfix —— 读标记放大上限（Count==0 快路径）
    //      P6  Piece.Requirement.GetAmount Postfix —— D3 制作省材（唯一算术点；建造侧仍归 w16_build）
    //      P7  InventoryGui.UpdateRecipe/DoCrafting Prefix/Finalizer —— 只维护 s_activeRecipe 引用（嵌套配对还原）
    //      P8  W16BuildRuntime.BeginConsume 一行让位 —— 防建造折扣与制作折扣叠乘（G6）
    //   ✅ 片 S4（本片 · 制作门禁族余项）：D4 夺天巧技（P9）+ D5 超限锻造（P10/P11/P12）
    //      P9   InventoryGui.UpdateRecipe Prefix(First)/Postfix(__runOriginal)/Finalizer —— D4 四个时长字段
    //           瞬态置零 + 必还原（落点就是全类唯一读这四个字段的方法；见类头注的方法名订正）
    //      P10  SharedQualityScope —— 共享 prefab 字段 m_maxQuality 的**唯一写点**（Enter/Exit/ForceRestoreAll）
    //      P11  InventoryGui.UpdateRecipe / DoCrafting / UpdateRecipeList Prefix/Postfix/Finalizer —— 进出 P10
    //           （三个窗口：按钮与 tooltip / 实扣与产出 / 升级列表的「已到上限就隐藏」过滤）
    //      P12  Player.RequiredCraftingStation Postfix —— **与 P1 同一补丁类**的 D5 段（站等级按 bonus 放宽；
    //           站点判定仍只有这一个改点）
    //   ✅ 片 S5′（本片 · 品质族）：P13 五个 Postfix 同一类 + 同一重入闸（D6 穿自制装备按最高级结算）
    //
    // 纪律（三条，审察按这三条咬）：
    //   ① 本文件是 D 波**唯一** Harmony 面，禁在别处再改同一个原版判定；
    //   ② 每个补丁类带 `// [D-wave Sx]` 头注便于跨片冲突定位；
    //   ③ 判据一律读 Core（<see cref="CraftAutomationRules"/> / <see cref="CraftWorkshopLedger"/>），
    //      补丁体内禁写第二份算术或第二份旗标名单。
    //      材料门槛：D1（P1/P2）一个字不碰；D3 只在 `Piece.Requirement.GetAmount` 这一个**算术点**折算，
    //      且只**读** `Recipe.m_resources` 做引用身份，绝不写共享 prefab 的 `m_amount`（锁 L16/L17/L21）。
    //      建造门槛（2026-12-27 尘拍板升级 D1「无台制作」建造侧）：本文件只补「站点判定那一点」——
    //      `Player.HaveRequirements(Piece, RequirementMode)` 的 CanBuild 分支 + `Player.CheckCanRemovePiece`，
    //      用「开关开 + 本机时瞬态置空 `Piece.m_craftingStation` 再还原」跳过站范围检查；不补 `Piece` 本体、
    //      不补 `Player.ConsumeResources`、不碰材料 / DLC / 已学门槛（IsKnown/CanAlmostBuild 走 m_knownStations 不动）。
    //      P8 仅在 `W16BuildRuntime.BeginConsume` 内加一行让位（唯一改既有 W16 代码的地方）。
    // ============================================================================================

    /// <summary>
    /// D 波「制作工坊」补丁族的宿主门面（P1-P13 的落点集中声明；具体补丁类各自带 `[D-wave Sx]` 头注）。
    /// </summary>
    public static class CraftWorkshopPatches
    {

        // ---- D 波 S3：制作作用域 与「当前配方」引用（P3/P6/P7 的唯一状态面；退世界走 ResetCraftScope）----
        // 为什么状态放在这里而不是各补丁类里：两个补丁类（P3 与 P7）要写、三个补丁类（P4/P6/P8）要读，
        // 状态若散在类里就得互相引用。集中一处 + 一个清场口，是「唯一 Harmony 面」应得的形态。
        private static bool s_inCraftScope;
        private static Recipe s_activeRecipe;

        /// <summary>是否正处在一次制作动作内（P3 维护；P4 写标记、P8 让位读它）。</summary>
        internal static bool IsCraftScope { get { return s_inCraftScope; } }

        /// <summary>当前正在计算的配方（P7 维护；P6 用它做引用身份判定）。不在制作 UI 计算内时为 null。</summary>
        internal static Recipe ActiveRecipe { get { return s_activeRecipe; } }

        internal static void SetCraftScope(bool value) { s_inCraftScope = value; }
        internal static void SetActiveRecipe(Recipe recipe) { s_activeRecipe = recipe; }

        /// <summary>
        /// 退世界 / 定义库卸载：D4 的四个时长字段与 D5 的共享品质上限**强还原**（规格 §4.8 R1 / §5.8 R1）。
        /// <para>两个都属「原版对象的字段被瞬态改过」——正常路径每帧都会还原（Postfix + Finalizer 双挂），
        /// 这里是第三道保险：万一有什么把方法体吞了（异常吞、反射失效、别人 return false 跳过 Postfix），
        /// 下一局绝不能继承「制作瞬时」或「品质上限 +1」。</para>
        /// </summary>
        public static void ForceRestoreCraftFieldScopes()
        {
            PatchCraftInstantDuration.ForceRestoreDurations();
            SharedQualityScope.ForceRestoreAll();
        }

        /// <summary>
        /// 退世界 / 定义库卸载清场（挂 <see cref="SkillSpecialHooks.ResetOnExitWorld"/>，与能力账本同一清场口）：
        /// 制作作用域与当前配方引用都是**纯本地静态态**，不清就会让下一局捡到上一局的折扣；
        /// P13（D6）的重入闸同理归零（`s_resolving` 只在同步调用期内为真、finally 必复位，这里是第三道保险）。
        /// </summary>
        public static void ResetCraftScope()
        {
            s_inCraftScope = false;
            s_activeRecipe = null;
            PatchCraftSelfGearMax.ForceReset();
        }

        // ---------- 反射面（私有成员只读；取不到就停用本补丁族的接线，绝不抛）----------
        private static readonly FieldInfo s_selectedRecipeField = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
        private static readonly FieldInfo s_craftRecipeField = AccessTools.Field(typeof(InventoryGui), "m_craftRecipe");
        private static readonly FieldInfo s_craftUpgradeItemField = AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem");
        private static PropertyInfo s_pairRecipeProp;
        private static PropertyInfo s_pairItemProp;
        private static bool s_reflectionBroken;

        /// <summary>
        /// 读「当前选中的配方 / 升级目标」。读不到一律返回 false（= 不接管），而不是抛。
        /// <para>调用前已有几道便宜闸（本机 / 开关开 / 无站 / 制作作用域），故每帧最多发生一次装箱，
        /// 只在玩家真的在制作页时才走这里。</para>
        /// </summary>
        internal static bool TryReadSelectedRecipe(InventoryGui gui, out Recipe recipe, out ItemDrop.ItemData itemData)
        {
            recipe = null;
            itemData = null;
            if (gui == null || s_reflectionBroken) return false;
            if (s_selectedRecipeField == null) { s_reflectionBroken = true; return false; }

            if (s_pairRecipeProp == null || s_pairItemProp == null)
            {
                Type pairType = s_selectedRecipeField.FieldType;
                s_pairRecipeProp = pairType.GetProperty("Recipe", BindingFlags.Public | BindingFlags.Instance);
                s_pairItemProp = pairType.GetProperty("ItemData", BindingFlags.Public | BindingFlags.Instance);
                if (s_pairRecipeProp == null || s_pairItemProp == null)
                {
                    s_reflectionBroken = true;
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] RecipeDataPair 属性缺失，制作页接线停用");
                    return false;
                }
            }

            object pair = s_selectedRecipeField.GetValue(gui);
            if (pair == null) return false;
            recipe = s_pairRecipeProp.GetValue(pair, null) as Recipe;
            itemData = s_pairItemProp.GetValue(pair, null) as ItemDrop.ItemData;
            return recipe != null;
        }

        /// <summary>读 `InventoryGui.m_craftRecipe`（DoCrafting 正在结算的那条配方）。读不到返回 null（= 不接管）。</summary>
        internal static Recipe ReadCraftRecipe(InventoryGui gui)
        {
            if (gui == null || s_craftRecipeField == null) return null;
            return s_craftRecipeField.GetValue(gui) as Recipe;
        }

        /// <summary>
        /// 读 `InventoryGui.m_craftUpgradeItem` 的当前品质（**0 = 没有升级目标**，原版此时品质档 = 1）。
        /// <para>D5 的「只抬升级、不给新物件白送等级」（G6）靠这个字段判定：原版 `DoCrafting` 里
        /// `num = (m_craftUpgradeItem == null) ? 1 : (m_craftUpgradeItem.m_quality + 1)` 是同一口径。</para>
        /// </summary>
        internal static int ReadCraftUpgradeQuality(InventoryGui gui)
        {
            if (gui == null || s_craftUpgradeItemField == null) return 0;
            ItemDrop.ItemData item = s_craftUpgradeItemField.GetValue(gui) as ItemDrop.ItemData;
            return item == null ? 0 : item.m_quality;
        }

        /// <summary>
        /// D5：进入「共享品质上限瞬态提高」窗口并返回 token（0 = 没进）。判据四道，缺一条都算过宽：
        /// ① 有配方、② 正在升级（品质档 &gt;= <see cref="CraftAutomationRules.MinUpgradeQualityLevel"/>，G6）、
        /// ③ 本机玩家开着 UpgradeCap 开关（六条失效白拿）、④ 加成 &gt; 0（bonus=0 与原版逐字节同构）。
        /// <para>**只抬这一条配方的 `m_shared`**（不是全库）：共享 prefab 字段的写窗口必须尽量短（规格 §5.5）。</para>
        /// </summary>
        internal static int EnterUpgradeCap(Recipe recipe, int qualityLevel)
        {
            if (recipe == null) return 0;
            if (qualityLevel < CraftAutomationRules.MinUpgradeQualityLevel) return 0;
            ItemDrop.ItemData recipeItem = recipe.m_item != null ? recipe.m_item.m_itemData : null;
            if (recipeItem == null || recipeItem.m_shared == null) return 0;
            return EnterUpgradeCap(recipeItem.m_shared);
        }

        /// <summary>D5 窗口的**共享**入点（`UpdateRecipeList` 手里只有 `m_shared`，没有当前品质档）。</summary>
        internal static int EnterUpgradeCap(ItemDrop.ItemData.SharedData shared)
        {
            if (shared == null) return 0;
            Player local = Player.m_localPlayer;
            if (local == null) return 0;                       // 远端玩家永不受我的开关影响（规格 §0.6）
            float value;
            if (!CraftWorkshopRuntime.TryGet(local, CraftFeature.UpgradeCap, out value)) return 0;
            int bonus = CraftAutomationRules.ToUpgradeBonus(value);
            if (bonus <= 0) return 0;                          // G4：加成 0 = 不接管（原版逐字节）
            return SharedQualityScope.Enter(shared, bonus);
        }

        /// <summary>D5：离开窗口（token 不对 = 已经还原过 ⇒ 幂等，Postfix 与 Finalizer 可双挂）。</summary>
        internal static void ExitUpgradeCap(int token)
        {
            if (token > 0) SharedQualityScope.Exit(token);
        }

        /// <summary>
        /// 该玩家此刻是否该由 D1 接管站点判定（本机 + 开关开 + 总开关开）。
        /// <para>P1/P2 共用同一个入口 ⇒ 「只在自己身上生效」（规格 §0.7 第 4 条）只有一处实现。</para>
        /// </summary>
        internal static bool ShouldBypassStation(Player player)
        {
            if (player == null) return false;
            if (player != Player.m_localPlayer) return false;       // 远端玩家永不受我的开关影响（规格 §0.6）
            return CraftWorkshopRuntime.IsOn(player, CraftFeature.NoStation);
        }

        /// <summary>
        /// 配方所需 DLC 是否已安装（**不放宽** DLC 门槛的事实来源，与原版 `HaveRequirements` 同口径）。
        /// <para>`m_dlc` 为空 = 不吃 DLC；`DLCMan.instance` 不可用时一律按「未安装」保守拦截（宁可不生效，
        /// 也不给未安装玩家造出 DLC 物件的机会）。</para>
        /// </summary>
        internal static bool IsRecipeDlcInstalled(ItemDrop.ItemData recipeItem)
        {
            if (recipeItem == null || recipeItem.m_shared == null) return true;   // 丢掉信息不构成「放宽」：交给原版自会拦
            string dlc = recipeItem.m_shared.m_dlc;
            if (string.IsNullOrEmpty(dlc)) return true;
            return DLCMan.instance != null && DLCMan.instance.IsDLCInstalled(dlc);
        }
    }

    // ============================================================================================
    // [D-wave S2] P1：D1 免工作台 —— `Player.RequiredCraftingStation` Prefix（**全仓唯一**站点判定改点）
    //
    // 原版（Valheim 1.0.21，内容锚 RequiredCraftingStation）三条分支：
    //   ① m_currentStation.m_upgrader ⇒ true；② 站名/等级不匹配 ⇒ false；
    //   ③ requiredStation == null && 站在「不显示通用配方」的专用站 ⇒ false。
    // 本补丁只在「**确实有一道站门槛**要绕」时才接管（第 0 步的 requiresStation），其余一律 return true 跑原版。
    //
    // 放行的边界（与 Core 真值表一一对应，缺一条都算过宽）：
    //   · 只放行 `qualityLevel <= 1`（造新物件）；升级（>=2）仍需站 —— G6；
    //   · 只在本机施法者自己身上生效（`player == Player.m_localPlayer`）—— §0.6；
    //   · 只在 D1 开关（craft_workshop 账本 NoStation）开着时生效 —— G5；
    //   · DLC 未安装一律拒绝 —— G4；
    //   · 配方没学会一律拒绝 —— 原版列表里本来就不该有它。
    // **材料门槛不在本补丁的射程内**：`Player.HaveRequirements(Recipe,...)` 在站点判定之后会独立跑
    // `HaveRequirementItems`，本补丁不放宽它、也不补丁它 —— G3。
    // ============================================================================================
    [HarmonyPatch(typeof(Player), "RequiredCraftingStation", new Type[] { typeof(Recipe), typeof(int), typeof(bool) })]
    public static class PatchCraftRequiredStation
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, Recipe recipe, int qualityLevel, ref bool __result)
        {
            try
            {
                if (recipe == null || __instance == null) return true;

                // ---- 第 0 步：便宜判据先挡（还原版 = 零成本，这也是热路径：GetAvailableRecipes 会对每条配方各调一次）----
                if (qualityLevel > CraftAutomationRules.NoStationMaxQualityLevel) return true;  // G6：升级照旧要站
                if (!CraftWorkshopPatches.ShouldBypassStation(__instance)) return true;         // G5：开关关 / 非本机 = 逐字节原版
                bool requiresStation = recipe.GetRequiredStation(qualityLevel) != null;
                if (!requiresStation) return true;                                              // 没有门槛要绕 ⇒ 交还原版

                ItemDrop.ItemData recipeItem = recipe.m_item != null ? recipe.m_item.m_itemData : null;
                if (recipeItem == null || recipeItem.m_shared == null) return true;
                bool recipeKnown = __instance.IsRecipeKnown(recipeItem.m_shared.m_name);
                bool dlcInstalled = CraftWorkshopPatches.IsRecipeDlcInstalled(recipeItem);

                if (!CraftAutomationRules.CanCraftWithoutStation(true, qualityLevel, requiresStation, dlcInstalled, recipeKnown))
                {
                    return true;   // 真值表拒 ⇒ 逐字节原版（原版的 false 才是正确结论）
                }

                __result = true;   // 「站门槛已满足」：配方进列表（G1）、按钮可算（G2）、DoCrafting 不再静默退出
                return false;      // 跳过原版
            }
            catch (Exception e)
            {
                // 失败方向保守：交还原版 = 免台不生效（绝不因为异常而放行）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P1 RequiredCraftingStation prefix failed: " + e.Message);
                return true;
            }
        }

        // ----------------------------------------------------------------------------------------
        // [D-wave S4] P12：D5 超限锻造 —— 站等级按 bonus 放宽（与 P1 **同一补丁类**、同一站点改点）
        //
        // 为什么必须是 Postfix 而不是第二个 Prefix：站点判定全仓只允许一个 Prefix（锁 L13），而 P1 的 Prefix
        // 在升级（qualityLevel >= 2）时**必须**交还原版（D1 不接管升级）。所以 D5 只能在原版算完之后「把
        // false 翻成 true」——这恰好也是 D5 的语义边界：**只放宽，绝不新增放行**（原版说 true 就不碰）。
        //
        // 为什么 D5 需要放宽站等级（而不是只抬 m_maxQuality）：原版 `Recipe.GetRequiredStationLevel(q)`
        // = `Max(1,m_minStationLevel) + (q-1)`，而站等级 = `1 + 扩展数`（实践上限约 5）⇒ 品质 5 要站 5、
        // 品质 6 要站 6；不放开这一条，玩家把上限抬到 5 也升不上去（G2）。
        //
        // false 的原因必须**逐条排除到只剩等级**，否则一律不碰（宁可不生效，绝不误放行）：
        //   ① 原版已 true ⇒ 不改；② 本次调用没查等级（checkLevel=false）⇒ false 不是等级造成的；
        //   ③ 不是本机玩家 / 不是升级档（G6）；④ 没站、或站名不匹配 ⇒ false 不是等级造成的；
        //   ⑤ 开关没开 / 加成 0 ⇒ 不动；⑥ 用 Core `StationLevelAllows` 判（bonus=0 时与原版逐字节同构）。
        // ----------------------------------------------------------------------------------------
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Player __instance, Recipe recipe, int qualityLevel, bool checkLevel, ref bool __result)
        {
            try
            {
                if (__result) return;                                                   // ①
                if (!checkLevel) return;                                                // ②
                if (recipe == null || __instance == null) return;
                if (qualityLevel < CraftAutomationRules.MinUpgradeQualityLevel) return; // ③ G6：升级之外不接管
                if (__instance != Player.m_localPlayer) return;                         // ③ 远端玩家不受影响

                CraftingStation current = __instance.GetCurrentCraftingStation();
                if (current == null) return;                                            // ④ D1 的「无站放行」不靠这里
                CraftingStation required = recipe.GetRequiredStation(qualityLevel);
                if (required == null) return;                                           // ④
                if (required.m_name != current.m_name) return;                          // ④ 站不一样 ⇒ 不是等级问题

                float value;
                if (!CraftWorkshopRuntime.TryGet(__instance, CraftFeature.UpgradeCap, out value)) return;  // ⑤
                int bonus = CraftAutomationRules.ToUpgradeBonus(value);
                int requiredLevel = recipe.GetRequiredStationLevel(qualityLevel);
                if (!CraftAutomationRules.StationLevelAllows(current.GetLevel(), requiredLevel, bonus)) return;  // ⑥

                __result = true;   // 原版唯一失败原因就是「站等级不够」⇒ 按 D5 放宽
            }
            catch (Exception e)
            {
                // 失败方向保守：不动 __result = 玩家看到的就是原版（升级被拒）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P12 RequiredCraftingStation postfix failed: " + e.Message);
            }
        }
    }

    // ============================================================================================
    // [D-wave S2] P1′：D1 无台制作 · 建造侧 —— 放置不需站（`Player.HaveRequirements(Piece)` CanBuild 分支）
    //
    // 背景（2026-12-27 尘拍板「无台制作逻辑升级」）：D1 无台制作开关期内，放置/拆除需要工作台的建筑也
    // 不需要工作台（任意类型）。原版 `Player.HaveRequirements(Piece, RequirementMode)` 的 CanBuild 分支
    // （反编译 :2849）用 `CraftingStation.HaveBuildStationInRange(...)` 判站是否在范围内；本补丁不改那条
    // 判定本身（避免影响 Hud 的 ShowAreaMarker 与其它调用方），而是「开关开 + 本机 + CanBuild」时瞬态置空
    // `Piece.m_craftingStation`——原版开头 `if ((bool)piece.m_craftingStation)` 整体跳过 ⇒ 站范围检查不执行，
    // 材料 / DLC / FreeBuildKey 检查**照常**（它们不读 m_craftingStation）。
    //
    // 边界（缺一条都算过宽）：
    //   · 只本机（`ShouldBypassStation` 内含 player == m_localPlayer）——§0.6；
    //   · 只在 D1 开关开（`ShouldBypassStation` 内含 NoStation 账本 IsOn）——G5；
    //   · 只 CanBuild（IsKnown/CanAlmostBuild 走 m_knownStations，是「已学」门槛，不动）；
    //   · 只当 piece.m_craftingStation 非空（不需要站的建筑本就不查站，不碰）；
    //   · 升级（制作侧 RequiredCraftingStation 的 G6）不受本补丁影响——本补丁只看建造侧 Piece。
    // 材料 / DLC / 已学门槛一个字不碰（CanBuild 材料检查照常，DLC 检查照常，m_knownStations 分支因
    // IsKnown/CanAlmostBuild 不置空而不受影响）。
    //
    // 为什么用「瞬态置空 + 三重还原」而不是 patch `HaveBuildStationInRange`：后者是全局静态查询，
    // Hud 会拿返回的站对象调 `ShowAreaMarker()`（显示范围圈）⇒ 返回假站会有视觉副作用；置空只影响
    // 本次 HaveRequirements 调用，最精确。为什么必须 Priority.First：Harmony 按优先级数值升序执行
    // （First &lt; Normal &lt; Last），`W16BuildPatches.PatchW16HaveRequirements`（省材折扣，Priority.Normal）
    // 在本补丁**之后**执行，其 `TryEvaluateDiscountedRequirements` 会先查「与原版等价的站门槛」；若本补丁
    // 不是 First，省材折扣会先看到非空的 m_craftingStation 而把「站不在范围」当成拦截结论。置空必须先发生。
    // ============================================================================================
    [HarmonyPatch(typeof(Player), "HaveRequirements", new Type[] { typeof(Piece), typeof(Player.RequirementMode) })]
    public static class PatchCraftBuildStation_HaveRequirements
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(Player __instance, Piece piece, Player.RequirementMode mode, out CraftingStation __state)
        {
            __state = null;
            try
            {
                if (piece == null || __instance == null) return;
                if (mode != Player.RequirementMode.CanBuild) return;          // IsKnown/CanAlmostBuild 走 m_knownStations，不动
                if (!CraftWorkshopPatches.ShouldBypassStation(__instance)) return;
                if (piece.m_craftingStation == null) return;                  // 不需要站的建筑本就不查站

                __state = piece.m_craftingStation;
                piece.m_craftingStation = null;                               // 跳过原版 CanBuild 分支的站范围检查
            }
            catch (Exception e)
            {
                // 失败方向保守：不置空 = 玩家看到的就是原版（站门槛照旧）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] build-station HaveRequirements prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Last)]
        static void Postfix(Piece piece, CraftingStation __state)
        {
            RestoreStationField(piece, __state);
        }

        [HarmonyPriority(Priority.Last)]
        static Exception Finalizer(Exception __exception, Piece piece, CraftingStation __state)
        {
            RestoreStationField(piece, __state);
            return __exception;
        }

        private static void RestoreStationField(Piece piece, CraftingStation __state)
        {
            if (__state != null && piece != null) piece.m_craftingStation = __state;
        }
    }

    // ============================================================================================
    // [D-wave S2] P1″：D1 无台制作 · 建造侧 —— 拆除不需站（`Player.CheckCanRemovePiece`）
    //
    // 原版 `Player.CheckCanRemovePiece(Piece)`（反编译 :2928-2931，private）唯一 false 出口是「站不在范围」
    // （`piece.m_craftingStation != null && !HaveBuildStationInRange(...)`）。与 P1′ 同法：开关开 + 本机时
    // 瞬态置空 `piece.m_craftingStation`，原版那个 if 整体跳过 ⇒ 不弹「缺站」提示、直接放行拆除。
    // Priority.First 是防御性的（本方法目前只有本补丁一处，无优先级竞争）：万一将来有人也在
    // CheckCanRemovePiece 上加补丁，本置空仍保证发生在最前，不因插入他人补丁而失效。
    // ============================================================================================
    [HarmonyPatch(typeof(Player), "CheckCanRemovePiece", new Type[] { typeof(Piece) })]
    public static class PatchCraftBuildStation_CheckCanRemovePiece
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(Player __instance, Piece piece, out CraftingStation __state)
        {
            __state = null;
            try
            {
                if (piece == null || __instance == null) return;
                if (!CraftWorkshopPatches.ShouldBypassStation(__instance)) return;
                if (piece.m_craftingStation == null) return;

                __state = piece.m_craftingStation;
                piece.m_craftingStation = null;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] build-station CheckCanRemovePiece prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Last)]
        static void Postfix(Piece piece, CraftingStation __state)
        {
            if (__state != null && piece != null) piece.m_craftingStation = __state;
        }

        [HarmonyPriority(Priority.Last)]
        static Exception Finalizer(Exception __exception, Piece piece, CraftingStation __state)
        {
            if (__state != null && piece != null) piece.m_craftingStation = __state;
            return __exception;
        }
    }

    // ============================================================================================
    // [D-wave S2] P2：D1 免工作台 —— `InventoryGui.UpdateRecipe` Postfix（**只翻一个布尔**）
    //
    // 为什么还需要 P2：P1 让 `HaveRequirements` 回 true（→ 原版 flag4 亮），但原版按钮还有第二道
    //   `bool flag6 = !requiredStation || (currentCraftingStation && currentCraftingStation.CheckUsable(...));`
    // 无站时 requiredStation 非空 ⇒ flag6 恒 false ⇒ 按钮**永久灰**。P2 在「无站 + 开关开 + 这条配方确实
    // 可造」时把 `m_craftButton.interactable` 翻成 true；其它任何字段（文案 / 站名 / 品质上限 / 材料格）都不碰。
    //
    // 复核顺序（**材料 / DLC 门槛原样生效**，本补丁只是把「站」这一项补上）：
    //   ① 本机 + 开关开；② 当前确实无站（有站 = 原版自己会点亮，不接管）；③ 造新物件（qualityLevel<=1）；
    //   ④ Core 真值表放行；⑤ 原版 `player.HaveRequirements(...)` 复核（材料 / DLC 由它拦）；
    //   ⑥ 原版品质守卫（qualityLevel <= m_maxQuality）。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe", new Type[] { typeof(Player), typeof(float) })]
    public static class PatchCraftUpdateRecipeButton
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(InventoryGui __instance, Player player)
        {
            try
            {
                if (__instance == null || player == null) return;
                if (__instance.m_craftButton == null) return;
                if (!CraftWorkshopPatches.ShouldBypassStation(player)) return;

                // 有站 ⇒ 原版 flag6 自己会成立，不接管（避免在站内改掉原版的等级/可用性判定）
                if (player.GetCurrentCraftingStation() != null) return;

                Recipe recipe;
                ItemDrop.ItemData upgradeItem;
                if (!CraftWorkshopPatches.TryReadSelectedRecipe(__instance, out recipe, out upgradeItem)) return;
                if (recipe == null) return;

                int qualityLevel = upgradeItem == null ? 1 : upgradeItem.m_quality + 1;
                if (qualityLevel > CraftAutomationRules.NoStationMaxQualityLevel) return;   // G6：升级页不接管

                ItemDrop.ItemData recipeItem = recipe.m_item != null ? recipe.m_item.m_itemData : null;
                if (recipeItem == null || recipeItem.m_shared == null) return;
                bool requiresStation = recipe.GetRequiredStation(qualityLevel) != null;
                if (!requiresStation) return;   // 没有门槛要绕 ⇒ 原版本来就是亮的
                bool recipeKnown = player.IsRecipeKnown(recipeItem.m_shared.m_name);
                bool dlcInstalled = CraftWorkshopPatches.IsRecipeDlcInstalled(recipeItem);
                if (!CraftAutomationRules.CanCraftWithoutStation(true, qualityLevel, requiresStation, dlcInstalled, recipeKnown)) return;

                // 材料 / DLC / 配方门槛的**唯一**权威仍是原版：这里只是问一句「除站之外你够不够」
                int amount = ResolveCraftAmount(__instance);
                if (!player.HaveRequirements(recipe, false, qualityLevel, amount)) return;
                if (qualityLevel > recipeItem.m_shared.m_maxQuality) return;   // 原版 flag2

                __instance.m_craftButton.interactable = true;
            }
            catch (Exception e)
            {
                // 失败方向保守：不动按钮 = 玩家看到的就是原版（灰）
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P2 UpdateRecipe postfix failed: " + e.Message);
            }
        }

        /// <summary>
        /// 复刻原版 UpdateRecipe 的「本次要不要多造」口径（AltPlace / JoyLStick / 触屏多造）。
        /// <para>多造时 `HaveRequirements` 的 amount 必须是 `m_multiCraftAmount`，否则会把「只够一件」误判成够。</para>
        /// </summary>
        private static int ResolveCraftAmount(InventoryGui gui)
        {
            bool multi = ZInput.GetButton("AltPlace") || ZInput.GetButton("JoyLStick") || TouchMultiCrafting(gui);
            return multi ? Math.Max(1, gui.m_multiCraftAmount) : 1;
        }

        // `m_touchMultiCrafting` 只有 P2 用（多造口径），反射面留在本类，不污染补丁族的公共面。
        private static readonly FieldInfo s_touchMultiField = AccessTools.Field(typeof(InventoryGui), "m_touchMultiCrafting");

        private static bool TouchMultiCrafting(InventoryGui gui)
        {
            if (s_touchMultiField == null) return false;
            object raw = s_touchMultiField.GetValue(gui);
            return raw is bool && (bool)raw;
        }

    }

    // ============================================================================================
    // [D-wave S3] P3：制作作用域标记 —— `InventoryGui.DoCrafting` Prefix + Finalizer（`s_inCraftScope`）
    //
    // 作用域 = 「此刻正在执行一次制作动作」。两道消费者：
    //   ① P4：只有作用域内的 `Inventory.AddItem` 成品才写耐久标记（拾取 / 升级破碎返还 / 管理员造物天然排除）；
    //   ② P8：`W16BuildRuntime.BeginConsume` 在作用域内让位，防「建造折扣」与「制作折扣」在同一次
    //      `Player.ConsumeResources` 上叠乘（规格 §3.2 G6 / §3.3-4）。
    // 进方法先存旧值、出方法（含异常）还原：DoCrafting 内部会嵌套调用 `UpdateCraftingPanel`，
    // 深度配对不能用裸 true/false，否则内层一结束就把外层的状态抹掉。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "DoCrafting", new Type[] { typeof(Player) })]
    public static class PatchCraftScope_DoCrafting
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(out bool __state)
        {
            __state = CraftWorkshopPatches.IsCraftScope;
            CraftWorkshopPatches.SetCraftScope(true);
        }

        [HarmonyPriority(Priority.Last)]
        static Exception Finalizer(Exception __exception, bool __state)
        {
            CraftWorkshopPatches.SetCraftScope(__state);
            return __exception;
        }
    }

    // ============================================================================================
    // [D-wave S3] P4：D2 天工造物 —— `Inventory.AddItem` Postfix 写耐久标记 + 出厂即满
    //
    // 成品出来只有这一条路：`InventoryGui.DoCrafting` → `Inventory.AddItem(name, stack, quality, …)`
    // （内容锚：`component2.SetQuality(quality); … m_durability = component2.m_itemData.GetMaxDurability();`）。
    // 本补丁只做两件事，且都在「制作作用域 + 有耐久 + 开关在」三闸之后：
    //   ① 往 `m_customData` 写 `dd_dur_x2 = 倍率`（值 = **造出来那一刻**的 cfg 倍率，之后永久跟随这件物品）；
    //   ② 把 `m_durability` 刷成 `GetMaxDurability()` —— 出厂即满这条铁律让「上限变了但物品是残血」永不出现。
    // 倍率 1× 不写标记（等同关闭，少一个存档键）。异常方向保守：不写标记 = 逐字节原版。
    // ============================================================================================
    [HarmonyPatch(typeof(Inventory), "AddItem", new Type[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool) })]
    public static class PatchCraftDurabilityMark_AddItem
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(ItemDrop.ItemData __result)
        {
            try
            {
                if (!CraftWorkshopPatches.IsCraftScope) return;
                if (__result == null || __result.m_shared == null) return;
                if (!CraftAutomationRules.IsDurabilityEligible(__result.m_shared.m_useDurability, __result.m_shared.m_maxDurability)) return;

                Player local = Player.m_localPlayer;
                if (local == null) return;

                float multiplier;
                if (!CraftWorkshopRuntime.TryGet(local, CraftFeature.DurabilityX2, out multiplier)) return;   // 六条失效白拿
                if (multiplier <= CraftAutomationRules.MinDurabilityMultiplier) return;                       // 1× = 等同关闭

                if (__result.m_customData == null) __result.m_customData = new Dictionary<string, string>();
                __result.m_customData[CraftAutomationRules.DurabilityMarkerKey] = CraftAutomationRules.FormatDurabilityMarker(multiplier);
                __result.m_durability = __result.GetMaxDurability();   // 出厂即满：跟随（已被 P5 放大过的）上限
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P4 AddItem postfix failed: " + e.Message);
            }
        }
    }

    // ============================================================================================
    // [D-wave S3] P5：D2 天工造物 —— `ItemDrop.ItemData.GetMaxDurability(int)` Postfix（耐久上限**唯一**读点）
    //
    // 为什么只改这一个 getter：原版所有「上限」语义都转调它（无参重载 `GetMaxDurability()`、tooltip、
    // 修理回满 `RepairOneItem`、出厂耐久 `AddItem`）⇒ 一处放大，四处同步（G1/G3）。
    // 快路径：`m_customData.Count == 0` 直接 return（tooltip 热路径，绝大多数物品没有任何自定义键）。
    // 失败方向：解析不出 / 脏值 / 异常 ⇒ 1×（**绝不放大**，规格 §2.8 R1）。
    // 顺序：本补丁 `Priority.Low` —— S5′ 的 D6（品质替换）先算，本倍率后乘（规格 §2.8 R3）。
    // ============================================================================================
    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetMaxDurability", new Type[] { typeof(int) })]
    public static class PatchCraftDurabilityRead_GetMaxDurability
    {
        private static bool s_disabled;

        [HarmonyPriority(Priority.Low)]
        static void Postfix(ItemDrop.ItemData __instance, ref float __result)
        {
            if (s_disabled) return;
            try
            {
                if (__instance == null) return;
                Dictionary<string, string> customData = __instance.m_customData;
                if (customData == null || customData.Count == 0) return;   // 快路径：热路径零字典查找

                float multiplier;
                if (!CraftAutomationRules.TryReadDurabilityMarker(customData, out multiplier)) return;
                __result *= multiplier;
            }
            catch (Exception e)
            {
                // 热路径保守：出错就当没有标记（1×，绝不放大），并自停用本补丁 —— 告警只刷一次
                s_disabled = true;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P5 GetMaxDurability postfix disabled: " + e.Message);
            }
        }
    }

    // ============================================================================================
    // [D-wave S3] P6：D3 省材建造 —— `Piece.Requirement.GetAmount(int)` Postfix（**唯一**算术点）
    //
    // 原版三条路全部经它算数（材料格显示 / 按钮门槛 HaveRequirements / 实扣 ConsumeResources）
    // ⇒ 一处折算，「显示 = 判定 = 实扣」，不会出现「显示减半、实扣全价」（规格 §3.8 R2）。
    // 四道门（缺一条都算过宽）：
    //   ① 在制作 UI 计算内（`s_activeRecipe` 非空 = 正处在 UpdateRecipe / DoCrafting 里，P7 维护）；
    //   ② 这枚 requirement **就是**当前配方的（引用身份 `Array.IndexOf`，不按名字/索引匹配 —— 建造件、
    //      怪物掉落、其它配方的同型 requirement 天然不命中，所以不需要任何 scope 栈）；
    //   ③ 该玩家此刻开着 D3 开关（账本 CraftCostScale 有值，六条失效白拿）；
    //   ④ 不在 upgrader 站（G4：那条路径是原版 RNG 升级与破碎，不参与）。
    // 明确不做：不改 `m_amount`（共享 prefab 字段，改了会污染全服其它配方）、不补丁扣料本体。
    // ============================================================================================
    [HarmonyPatch(typeof(Piece.Requirement), "GetAmount", new Type[] { typeof(int) })]
    public static class PatchCraftCostAmount_GetAmount
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Piece.Requirement __instance, ref int __result)
        {
            try
            {
                if (__result <= 0) return;
                Recipe active = CraftWorkshopPatches.ActiveRecipe;
                if (active == null || active.m_resources == null) return;
                if (Array.IndexOf(active.m_resources, __instance) < 0) return;   // ②引用身份（唯一判据）

                Player local = Player.m_localPlayer;
                if (local == null) return;
                CraftingStation station = local.GetCurrentCraftingStation();
                bool isUpgraderStation = station != null && station.m_upgrader;

                float scale;
                if (!CraftWorkshopRuntime.TryGet(local, CraftFeature.CraftCostScale, out scale)) return;   // ③

                string prefabName = __instance.m_resItem != null ? __instance.m_resItem.gameObject.name : null;
                __result = CraftAutomationRules.ResolveCraftAmount(prefabName, __result, scale, true, isUpgraderStation);   // ①已由 active 非空证明
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P6 GetAmount postfix failed: " + e.Message);
            }
        }
    }

    // ============================================================================================
    // [D-wave S3] P7：D3 的「当前配方」引用 —— `UpdateRecipe` / `DoCrafting` Prefix + Finalizer
    //
    // 只存引用、不存状态；进方法存旧值、出方法（含异常）还原 ⇒ 嵌套调用天然配对，也不会出现
    // 「关掉界面后上一个配方的引用还挂着」的悬空折扣（规格 §3.8 R1）。退世界另有一道 `ResetCraftScope()`。
    //   · UpdateRecipe：材料格显示与按钮门槛都在这个方法里算（`SetupRequirementList` + `HaveRequirements`）
    //     ⇒ 必须在这里就让 P6 看到配方，否则会「显示半价、点进去全价」；
    //   · DoCrafting：实际扣料发生在它体内（`Recipe.GetAmount` / `HaveRequirements` / `ConsumeResources`）。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe", new Type[] { typeof(Player), typeof(float) })]
    public static class PatchCraftActiveRecipe_UpdateRecipe
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(InventoryGui __instance, out Recipe __state)
        {
            __state = CraftWorkshopPatches.ActiveRecipe;
            try
            {
                Recipe recipe;
                ItemDrop.ItemData upgradeItem;
                CraftWorkshopPatches.SetActiveRecipe(
                    CraftWorkshopPatches.TryReadSelectedRecipe(__instance, out recipe, out upgradeItem) ? recipe : null);
            }
            catch (Exception e)
            {
                CraftWorkshopPatches.SetActiveRecipe(null);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P7 UpdateRecipe prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Last)]
        static Exception Finalizer(Exception __exception, Recipe __state)
        {
            CraftWorkshopPatches.SetActiveRecipe(__state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(InventoryGui), "DoCrafting", new Type[] { typeof(Player) })]
    public static class PatchCraftActiveRecipe_DoCrafting
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(InventoryGui __instance, out Recipe __state)
        {
            __state = CraftWorkshopPatches.ActiveRecipe;
            try { CraftWorkshopPatches.SetActiveRecipe(CraftWorkshopPatches.ReadCraftRecipe(__instance)); }
            catch (Exception e)
            {
                CraftWorkshopPatches.SetActiveRecipe(null);
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P7 DoCrafting prefix failed: " + e.Message);
            }
        }

        [HarmonyPriority(Priority.Last)]
        static Exception Finalizer(Exception __exception, Recipe __state)
        {
            CraftWorkshopPatches.SetActiveRecipe(__state);
            return __exception;
        }
    }

    // ============================================================================================
    // [D-wave S4] P9：D4 夺天巧技 —— 制作瞬间完成（四个时长字段瞬态置零 + 必还原）
    //
    // 落点：`InventoryGui.UpdateRecipe(Player,float)` 尾段（内容锚 `float num6 = flag ? (m_upgraderDuration
    //   + (float)num * m_upgraderDurationPerLevel) : (m_multiCrafting ? m_multiCraftDuration : m_craftDuration);`）
    //   —— 这是全类**唯一**读这四个字段的表达式，也是 `m_craftTimer >= num6` 的唯一判定处。
    //   ⚠ 规格 §4.1/§4.3 把这处写成 `UpdateCraftingPanel`，与源码不符（后者只重排页签 + 重建配方列表，
    //     内无任何时长表达式）⇒ 按**内容锚**落地在本方法，偏差登记在施工报告 §3.1。
    //
    // 为什么不需要改「按下按钮」：`OnCraftPressed` 只把 `m_craftTimer = 0f`，下一次 `UpdateRecipe` 里
    //   `num6 = 0` ⇒ `m_craftTimer += dt` 后立即 `DoCrafting`（G1）；多造 / upgrader 走同一表达式（G2/G3）。
    //
    // 三重还原（规格 §4.8 R1）：① Postfix；② Finalizer（异常）；③ `ForceRestoreDurations()` 挂退世界清场口。
    //   Postfix 与 Finalizer 双挂是**幂等**的（还原后 `s_patched=false`，第二次直接 return）。
    //   `__runOriginal` 入签名是因为「原版被其它 Prefix 抑制时也必须还原」（G5）：抑制者不会跑原版，
    //   但本类的 Prefix 已经把四个字段置零了 —— 漏这条就是角色页残留 0 秒，回制作页闪瞬成。
    //   当前补丁面里没有任何 Prefix 抑制 `UpdateRecipe`（`CraftingTabHost` 抑制的是 `UpdateCraftingPanel`），
    //   故 `__runOriginal` 实际恒 true；保留它是给第三方补丁的防御面，并计入诊断计数。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe", new Type[] { typeof(Player), typeof(float) })]
    public static class PatchCraftInstantDuration
    {
        // 字段清单在 Core（`CraftAutomationRules.CraftDurationFieldNames`）—— 本类不写第二个字段名单，
        // 拿不到就直接停用本补丁（宁可不生效，也绝不猜字段）。
        private static FieldInfo[] s_fields;
        private static bool s_fieldsBroken;
        private static InventoryGui s_owner;
        private static float[] s_saved;
        private static bool s_patched;
        private static int s_suppressedCount;

        /// <summary>原版被其它 Prefix 抑制（`__runOriginal == false`）的次数（诊断；当前恒 0）。</summary>
        internal static int SuppressedCount { get { return s_suppressedCount; } }

        [HarmonyPriority(Priority.First)]
        static void Prefix(InventoryGui __instance)
        {
            try
            {
                if (s_patched) RestoreDurations();   // 上一轮没还原（理论上不可能）⇒ 先还原，绝不叠乘
                if (__instance == null) return;

                Player local = Player.m_localPlayer;
                if (local == null) return;
                float value;
                if (!CraftWorkshopRuntime.TryGet(local, CraftFeature.InstantCraft, out value)) return;  // 六条失效白拿
                float scale = CraftAutomationRules.InstantCraftScale(true);
                if (scale >= 1f) return;             // 恒等（理论上走不到：无参能力登记值恒 1）
                if (!EnsureFields()) return;

                float[] saved = new float[s_fields.Length];
                for (int i = 0; i < s_fields.Length; i++) saved[i] = (float)s_fields[i].GetValue(__instance);
                float[] scaled = (float[])saved.Clone();
                CraftAutomationRules.ApplyCraftDurationScale(scaled, scale);

                // 先登记还原信息再写字段：写一半抛异常也能在 catch/Finalizer 里还原回原值
                s_owner = __instance;
                s_saved = saved;
                s_patched = true;
                for (int i = 0; i < s_fields.Length; i++) s_fields[i].SetValue(__instance, scaled[i]);
            }
            catch (Exception e)
            {
                RestoreDurations();
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P9 UpdateRecipe prefix failed: " + e.Message);
            }
        }

        static void Postfix(InventoryGui __instance, bool __runOriginal)
        {
            if (!__runOriginal) s_suppressedCount++;   // 抑制也必还原（见类头注）；计数仅供诊断
            RestoreDurations();
        }

        static Exception Finalizer(Exception __exception)
        {
            RestoreDurations();
            return __exception;
        }

        /// <summary>退世界强还原（挂 `CraftWorkshopPatches.ForceRestoreCraftFieldScopes()`）。</summary>
        internal static void ForceRestoreDurations()
        {
            RestoreDurations();
        }

        /// <summary>还原四字段（幂等；Postfix / Finalizer / Prefix 自保三处共用）。</summary>
        private static void RestoreDurations()
        {
            if (!s_patched) return;
            InventoryGui owner = s_owner;
            float[] saved = s_saved;
            s_patched = false;
            s_owner = null;
            s_saved = null;
            if (owner == null || saved == null) return;   // 场景已卸载：对象本身没了，无可还原
            if (!EnsureFields()) return;
            try
            {
                for (int i = 0; i < s_fields.Length && i < saved.Length; i++) s_fields[i].SetValue(owner, saved[i]);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P9 时长字段还原失败: " + e.Message);
            }
        }

        private static bool EnsureFields()
        {
            if (s_fields != null) return true;
            if (s_fieldsBroken) return false;
            var fields = new FieldInfo[CraftAutomationRules.CraftDurationFieldNames.Count];
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i] = AccessTools.Field(typeof(InventoryGui), CraftAutomationRules.CraftDurationFieldNames[i]);
                if (fields[i] == null)
                {
                    s_fieldsBroken = true;
                    if (DouluoPlugin.Log != null)
                        DouluoPlugin.Log.LogWarning("[CraftWorkshop] P9 时长字段缺失："
                            + CraftAutomationRules.CraftDurationFieldNames[i] + "，夺天巧技停用");
                    return false;
                }
            }
            s_fields = fields;
            return true;
        }
    }

    // ============================================================================================
    // [D-wave S4] P10：D5 超限锻造 —— 共享 prefab 字段 `m_maxQuality` 的**瞬态改写窗口**
    //
    // 为什么必须瞬态：`ItemDrop.ItemData.SharedData.m_maxQuality` 是**共享 prefab 资产**（同名物品共用一份），
    //   写它等于改全服所有该物品的上限 —— 窗口必须极短（规格 §5.5）且**必还原**（§5.8 R1：不还原 = 全服
    //   所有该物品永久 +1 品质上限，甚至跳档）。
    //
    // 形态：栈式快照（与 P3/P7 的嵌套配对同款）。每个帧存「本层写入前的值 + 最外层原值 + token」：
    //   · 最外层原值 `Baseline` 用来算**幂等目标值** `EffectiveMaxQuality(baseline, bonus)` ⇒ 同一 prefab 在嵌套
    //     窗口里不会被抬两次（`UpdateRecipe` 里的 `DoCrafting` 就是嵌套，`UpdateRecipeList` 一次性抬多条配方）；
    //     目标值 = 当前值 ⇒ 一次都不写（幂等）。
    //   · token 使 `Exit` 幂等：Postfix 与 Finalizer 都调 `Exit` 也只会还一次。
    //   · 跨帧未还原 ⇒ `ForceRestoreAll()` + WARN（同帧配对检查，规格 §5.3-2）。
    //
    // 写点唯一：`Apply`（`Enter` 与 `ForceRestoreAll` 都经它）—— 全仓 `.m_maxQuality =` 只此一处（锁 L27）。
    // ============================================================================================
    internal static class SharedQualityScope
    {
        private struct Frame
        {
            public ItemDrop.ItemData.SharedData Shared;
            public int Previous;     // 本层写入前的值（Exit 还原到它）
            public int Baseline;     // 最外层原值（算幂等目标值用）
            public bool Applied;     // 本层是否真的写过（没写过就不还原）
            public int Token;
        }

        private static readonly List<Frame> s_frames = new List<Frame>(4);
        private static int s_nextToken = 1;
        private static int s_lastEnterFrame = -1;

        /// <summary>当前窗口深度（探针/审计；正常运行时恒为 0）。</summary>
        internal static int Depth { get { return s_frames.Count; } }

        /// <summary>进入窗口；返回 token（0 = 没进，调用方不必退还）。</summary>
        internal static int Enter(ItemDrop.ItemData.SharedData shared, int bonus)
        {
            if (shared == null) return 0;

            // 同帧配对检查：上一帧进了却没还原 ⇒ 强还原再进（宁可重抬一次，也不能叠乘 / 漏还原）
            if (s_frames.Count > 0 && s_lastEnterFrame != Time.frameCount)
            {
                int restored = ForceRestoreAll();
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[CraftWorkshop] SharedQualityScope 跨帧未还原，强制还原 " + restored + " 帧");
            }
            s_lastEnterFrame = Time.frameCount;

            int previous = shared.m_maxQuality;
            int baseline = previous;
            for (int i = 0; i < s_frames.Count; i++)
            {
                if (ReferenceEquals(s_frames[i].Shared, shared)) { baseline = s_frames[i].Baseline; break; }
            }

            int target = CraftAutomationRules.EffectiveMaxQuality(baseline, bonus);
            bool applied = target != previous;
            if (applied) Apply(shared, target);

            int token = s_nextToken++;
            if (s_nextToken <= 0) s_nextToken = 1;   // 回绕保护（token 只用于配对，不用于身份）
            s_frames.Add(new Frame
            {
                Shared = shared,
                Previous = previous,
                Baseline = baseline,
                Applied = applied,
                Token = token,
            });
            return token;
        }

        /// <summary>退出窗口（token 不匹配 = 已经还过 ⇒ 幂等返回 false）。</summary>
        internal static bool Exit(int token)
        {
            if (token <= 0 || s_frames.Count == 0) return false;
            int last = s_frames.Count - 1;
            Frame frame = s_frames[last];
            if (frame.Token != token) return false;
            s_frames.RemoveAt(last);
            if (frame.Applied) Apply(frame.Shared, frame.Previous);
            return true;
        }

        /// <summary>把栈里所有窗口还回去（退世界 / 跨帧兜底；返回还原的层数）。</summary>
        internal static int ForceRestoreAll()
        {
            int n = s_frames.Count;
            for (int i = n - 1; i >= 0; i--)
            {
                Frame frame = s_frames[i];
                if (frame.Applied) Apply(frame.Shared, frame.Previous);
            }
            s_frames.Clear();
            return n;
        }

        /// <summary>
        /// **全仓唯一**写点（锁 L27）：`m_maxQuality` 只在这里被赋值。
        /// 传 null（prefab 已卸载）时静默跳过：不抛 —— 这个函数在每帧 UI 热路径上。
        /// </summary>
        private static void Apply(ItemDrop.ItemData.SharedData shared, int value)
        {
            if (shared == null) return;
            shared.m_maxQuality = value;
        }
    }

    // ============================================================================================
    // [D-wave S4] P11a：D5 —— `InventoryGui.UpdateRecipe` 的品质上限窗口（按钮 / tooltip / 材料格）
    //
    // 原版读 `m_maxQuality` 的两个直接位置都在这里：`flag2`（`num <= maxQuality`）与 `itemData.m_quality
    // >= m_maxQuality` 的「已达最高品质」文案 ⇒ 抬上限后按钮才可点、文案才不误报 G3。
    // 进存 token、出还原（Postfix + Finalizer 双挂，token 幂等）。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "UpdateRecipe", new Type[] { typeof(Player), typeof(float) })]
    public static class PatchCraftUpgradeCap_UpdateRecipe
    {
        static void Prefix(InventoryGui __instance, out int __state)
        {
            __state = 0;
            try
            {
                if (__instance == null) return;
                Recipe recipe;
                ItemDrop.ItemData upgradeItem;
                if (!CraftWorkshopPatches.TryReadSelectedRecipe(__instance, out recipe, out upgradeItem)) return;
                int qualityLevel = upgradeItem == null ? 1 : upgradeItem.m_quality + 1;
                __state = CraftWorkshopPatches.EnterUpgradeCap(recipe, qualityLevel);
            }
            catch (Exception e)
            {
                __state = 0;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P11 UpdateRecipe prefix failed: " + e.Message);
            }
        }

        static void Postfix(int __state)
        {
            CraftWorkshopPatches.ExitUpgradeCap(__state);
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            CraftWorkshopPatches.ExitUpgradeCap(__state);
            return __exception;
        }
    }

    // ============================================================================================
    // [D-wave S4] P11b：D5 —— `InventoryGui.DoCrafting` 的品质上限窗口（实扣与产出的守卫）
    //
    // 原版守卫：`if (num > m_craftRecipe.m_item.m_itemData.m_shared.m_maxQuality && !flag) return;`
    //   ⇒ 不抬上限则 DoCrafting 直接静默 return（这正是「按了没反应」的另一种形态）。
    // 嵌套：本方法通常由 `UpdateRecipe` 的计时块调用 ⇒ 与 P11a 的窗口嵌套；P10 的 Baseline 保证**只抬一次**。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "DoCrafting", new Type[] { typeof(Player) })]
    public static class PatchCraftUpgradeCap_DoCrafting
    {
        static void Prefix(InventoryGui __instance, out int __state)
        {
            __state = 0;
            try
            {
                if (__instance == null) return;
                Recipe recipe = CraftWorkshopPatches.ReadCraftRecipe(__instance);
                if (recipe == null) return;
                int qualityLevel = CraftWorkshopPatches.ReadCraftUpgradeQuality(__instance) + 1;   // 0 + 1 = 造新物件
                __state = CraftWorkshopPatches.EnterUpgradeCap(recipe, qualityLevel);
            }
            catch (Exception e)
            {
                __state = 0;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P11 DoCrafting prefix failed: " + e.Message);
            }
        }

        static void Postfix(int __state)
        {
            CraftWorkshopPatches.ExitUpgradeCap(__state);
        }

        static Exception Finalizer(Exception __exception, int __state)
        {
            CraftWorkshopPatches.ExitUpgradeCap(__state);
            return __exception;
        }
    }

    // ============================================================================================
    // [D-wave S4] P11c：D5 —— `InventoryGui.UpdateRecipeList` 的品质上限窗口（**升级列表入口本身**）
    //
    // 为什么这条窗口不可省（规格 §5.1 列了这处守卫，但 §5.3 的 P11 只写了两个方法 —— 施工期实读发现缺口）：
    //   升级页签里原版有一行 `else if (tempItem.m_quality >= tempItem.m_shared.m_maxQuality) continue;`
    //   ⇒ 已到原版上限的物品**根本不会出现在列表里**，玩家连条目都选不到、按不到按钮 ⇒ 只抬
    //   `UpdateRecipe`/`DoCrafting` 的窗口会让 D5 在端内完全不可用（V8 必红）。
    // 范围刻意收窄：**只抬本来就是可升级装备的那些 prefab**（`m_maxQuality >= 2`）。不碰 maxQuality == 1 的
    //   材料/食物/箭矢 —— 否则它们会突然出现在升级列表里（那是“所有东西都能升级”，远超 D5 的语义）。
    // 列表刷新是事件驱动（开背包 / 切页签 / 造完刷新），不是每帧，故窗口次数可忽略；每条窗口仍由 P10 的栈配对。
    // ============================================================================================
    [HarmonyPatch(typeof(InventoryGui), "UpdateRecipeList", new Type[] { typeof(List<Recipe>) })]
    public static class PatchCraftUpgradeCap_UpdateRecipeList
    {
        static void Prefix(List<Recipe> recipes, out List<int> __state)
        {
            __state = null;
            try
            {
                if (recipes == null) return;
                for (int i = 0; i < recipes.Count; i++)
                {
                    Recipe recipe = recipes[i];
                    if (recipe == null || recipe.m_item == null || recipe.m_item.m_itemData == null) continue;
                    ItemDrop.ItemData.SharedData shared = recipe.m_item.m_itemData.m_shared;
                    if (shared == null || shared.m_maxQuality < 2) continue;   // 只要本来就能升级的装备
                    int token = CraftWorkshopPatches.EnterUpgradeCap(shared);
                    if (token <= 0) continue;
                    if (__state == null) __state = new List<int>(4);
                    __state.Add(token);
                }
            }
            catch (Exception e)
            {
                ExitAll(__state);
                __state = null;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P11 UpdateRecipeList prefix failed: " + e.Message);
            }
        }

        static void Postfix(List<int> __state)
        {
            ExitAll(__state);
        }

        static Exception Finalizer(Exception __exception, List<int> __state)
        {
            ExitAll(__state);
            return __exception;
        }

        /// <summary>倒序退还（栈语义）；同一份 token 表被 Postfix 与 Finalizer 依次调用也安全（`Exit` 幂等）。</summary>
        private static void ExitAll(List<int> tokens)
        {
            if (tokens == null) return;
            for (int i = tokens.Count - 1; i >= 0; i--) CraftWorkshopPatches.ExitUpgradeCap(tokens[i]);
        }
    }

    // ============================================================================================
    // [D-wave S5′] P13：D6 匠神附体 —— 五个品质派生便利入口的 Postfix 族（同一个类、同一个重入闸）
    //
    // 品质派生入口只有这五个（它们把 `m_quality` 喂给带参重载；内容锚 `return GetArmor(m_quality, m_worldLevel);` 等）：
    //   GetArmor() / GetDamage() / GetMaxDurability() / GetBaseBlockPower() / GetBlockPower(float)。
    // 真实消费者（规格 §6.1 已逐点取证）：护甲 `Player.GetBodyArmor`（m_chestItem.GetArmor() 等 4 行）、
    //   伤害 `Attack`（hitData.m_damage.Add(m_weapon.GetDamage())）、格挡 `Humanoid`（currentBlocker.GetBlockPower(skillFactor)）、
    //   耐久 `ItemData.GetDurabilityPercentage` / 修理 / tooltip。
    //
    // 绝不能写 `m_quality`：它进存档（Save 位 4 + WriteUShort）⇒ 开关期内赶上存盘就把「临时最高级」
    //   永久写进玩家档，脱下也无法复原（G6）。所以每个 Postfix 只做一件事：经 TryMaxQ 判定后
    //   `__result = __instance.GetXxx(q, …)` 重调**带参**重载 —— 物品字段零写入（本能力零存档写入）。
    //
    // 重入闸 `s_resolving`（规格 §6.3 / §6.8 R1）：五个 Postfix 共享同一把锁，进入判定先查它、
    //   重调带参重载前置 true、finally 必复位 —— 防「重调带参重载」再进本类其它 postfix 造成递归
    //   （若带参重载内部再调无参 getter，闸拦住后按原品质算，方向保守且绝不栈溢出）。
    //   退世界另有 ForceReset()（挂 ResetCraftScope；s_resolving 同步期外恒 false，纯第三道保险）。
    //
    // 联机口径（§0.6 / A9）：只在本机结算 —— 判据硬锁 localPlayer 的当前装备，远端玩家与
    //   怪物/建筑/投射物对同一 getter 的调用一律不接管；别人看你的装备仍是原品质（登记为可接受分歧）。
    // ============================================================================================
    public static class PatchCraftSelfGearMax
    {
        // Humanoid 六个 protected 装备槽（Player 继承 Humanoid；与 CraftingTabEquipmentView 同口径反射读取）
        private static readonly FieldInfo s_rightField = AccessTools.Field(typeof(Humanoid), "m_rightItem");
        private static readonly FieldInfo s_leftField = AccessTools.Field(typeof(Humanoid), "m_leftItem");
        private static readonly FieldInfo s_chestField = AccessTools.Field(typeof(Humanoid), "m_chestItem");
        private static readonly FieldInfo s_legField = AccessTools.Field(typeof(Humanoid), "m_legItem");
        private static readonly FieldInfo s_helmetField = AccessTools.Field(typeof(Humanoid), "m_helmetItem");
        private static readonly FieldInfo s_shoulderField = AccessTools.Field(typeof(Humanoid), "m_shoulderItem");

        /// <summary>重入闸（规格 §6.3 的 `s_resolving`）：五个 Postfix 共享同一把锁。</summary>
        private static bool s_resolving;

        /// <summary>退世界强还原（挂 <see cref="CraftWorkshopPatches.ResetCraftScope"/>）。</summary>
        internal static void ForceReset()
        {
            s_resolving = false;
        }

        /// <summary>
        /// 五个 Postfix 的**唯一**入口：判据 + 重入闸 + 目标品质。判据全读 Core（不写第二份算术）：
        ///   ① 重入闸未锁；② 本机玩家在（远端玩家永不受我的开关影响，§0.6）；③ 引用比较 = 该物品就是
        ///   localPlayer 此刻身上的装备件（`m_equipped` 是物品字段，快捷栏/背包切换有短暂窗口，
        ///   引用比较直接问「玩家此刻身上的是不是它」，零误判 —— G7）；④ Core `IsSelfGearActive`
        ///   （开关开 + 已装备 + 制作者是本人，两个 0 都拒 —— G4）；⑤ Core `EffectiveQuality` 算目标值，
        ///   只抬不降（相等 = 无需重调 —— G5）。反射面缺失（字段拿不到）一律 false（= 不接管），不抛。
        /// </summary>
        private static bool TryMaxQ(ItemDrop.ItemData item, out int quality)
        {
            quality = item != null ? item.m_quality : 1;
            if (s_resolving) return false;
            if (item == null || item.m_shared == null) return false;
            Player local = Player.m_localPlayer;
            if (local == null) return false;
            if (!IsEquippedOn(local, item)) return false;
            bool selfGearActive = CraftAutomationRules.IsSelfGearActive(true, item.m_crafterID, local.GetPlayerID(),
                CraftWorkshopRuntime.IsOn(local, CraftFeature.SelfGearMax));
            int effective = CraftAutomationRules.EffectiveQuality(item.m_quality, item.m_shared.m_maxQuality, selfGearActive);
            if (effective <= item.m_quality) return false;
            quality = effective;
            return true;
        }

        /// <summary>引用比较：该物品就是本机玩家此刻身上的装备件（六个槽逐一比对，反射读值）。</summary>
        private static bool IsEquippedOn(Player local, ItemDrop.ItemData item)
        {
            if (s_rightField == null || s_leftField == null || s_chestField == null
                || s_legField == null || s_helmetField == null || s_shoulderField == null) return false;
            return ReferenceEquals(item, s_rightField.GetValue(local))
                || ReferenceEquals(item, s_leftField.GetValue(local))
                || ReferenceEquals(item, s_chestField.GetValue(local))
                || ReferenceEquals(item, s_legField.GetValue(local))
                || ReferenceEquals(item, s_helmetField.GetValue(local))
                || ReferenceEquals(item, s_shoulderField.GetValue(local));
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), "GetArmor", new Type[0])]
        public static class GetArmor
        {
            [HarmonyPriority(Priority.Low)]
            static void Postfix(ItemDrop.ItemData __instance, ref float __result)
            {
                if (s_resolving) return;
                try
                {
                    int q;
                    if (!TryMaxQ(__instance, out q)) return;
                    s_resolving = true;
                    try
                    {
                        __result = __instance.GetArmor(q, __instance.m_worldLevel);
                    }
                    finally
                    {
                        s_resolving = false;
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P13 GetArmor postfix failed: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), "GetDamage", new Type[0])]
        public static class GetDamage
        {
            [HarmonyPriority(Priority.Low)]
            static void Postfix(ItemDrop.ItemData __instance, ref HitData.DamageTypes __result)
            {
                if (s_resolving) return;
                try
                {
                    int q;
                    if (!TryMaxQ(__instance, out q)) return;
                    s_resolving = true;
                    try
                    {
                        __result = __instance.GetDamage(q, __instance.m_worldLevel);
                    }
                    finally
                    {
                        s_resolving = false;
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P13 GetDamage postfix failed: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), "GetMaxDurability", new Type[0])]
        public static class GetMaxDurability
        {
            [HarmonyPriority(Priority.Low)]
            static void Postfix(ItemDrop.ItemData __instance, ref float __result)
            {
                if (s_resolving) return;
                try
                {
                    int q;
                    if (!TryMaxQ(__instance, out q)) return;
                    s_resolving = true;
                    try
                    {
                        __result = __instance.GetMaxDurability(q);
                    }
                    finally
                    {
                        s_resolving = false;
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P13 GetMaxDurability postfix failed: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), "GetBaseBlockPower", new Type[0])]
        public static class GetBaseBlockPower
        {
            [HarmonyPriority(Priority.Low)]
            static void Postfix(ItemDrop.ItemData __instance, ref float __result)
            {
                if (s_resolving) return;
                try
                {
                    int q;
                    if (!TryMaxQ(__instance, out q)) return;
                    s_resolving = true;
                    try
                    {
                        __result = __instance.GetBaseBlockPower(q);
                    }
                    finally
                    {
                        s_resolving = false;
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P13 GetBaseBlockPower postfix failed: " + e.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), "GetBlockPower", new Type[] { typeof(float) })]
        public static class GetBlockPower
        {
            [HarmonyPriority(Priority.Low)]
            static void Postfix(ItemDrop.ItemData __instance, float skillFactor, ref float __result)
            {
                if (s_resolving) return;
                try
                {
                    int q;
                    if (!TryMaxQ(__instance, out q)) return;
                    s_resolving = true;
                    try
                    {
                        __result = __instance.GetBlockPower(q, skillFactor);
                    }
                    finally
                    {
                        s_resolving = false;
                    }
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[CraftWorkshop] P13 GetBlockPower postfix failed: " + e.Message);
                }
            }
        }
    }
}
