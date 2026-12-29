using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 制作系统波 D · S1（共享骨架）——**宿主面源码锁**。
    //
    // 为什么需要：tests 只引用 Core，宿主（src/CraftWorkshopRuntime.cs / SkillSpecialHooks.cs /
    // DouluoDalu.cs）一个字都进不了 xUnit 进程 ⇒ 接线是否真的接上、有没有第二份旗标表、
    // 有没有偷偷改原版方法，只能靠文本断言钉住。锚点一律用方法名/字面量，**不用行号**。
    //
    // 锁的分工（与 d-wave-spec §0.3 / §0.7 / §9 一一对应）：
    //   L1-L3 注册与清场：钩子登记唯一 + 日志口径 + 退世界清场；
    //   L5-L7 宿主纪律：钩子独占不跑标准载荷、不写第二份旗标表、零 ZDO/RPC；
    //   L8    单源：六条旗标字面量全仓只许在 Core 出现一次；
    //   L9-L10 cfg：四个键真的绑上并进了中文化映射表、总开关双向门；
    //   L11-L12 六条失效的宿主事实：那六个清账点仍在（Core 侧行为见 CraftAutomationRulesTests）；
    //   L13-L14 **S2 新锁**：D1 站点判定只有一个改点，且判据只看 Core 真值表；
    //   L15-L17 **S2 三条铁律细锁**（A1 裁决的落地形态）：不放宽 DLC / 不放宽材料 / 不放宽建造；
    //   L19-L22 **S3 算术族四条单点锁**：D2 读端（P5）/ D2 写端（P4）/ D3 唯一算术点（P6）/ D3 让位与清场（P8 + 退世界）；
    //   L23 **S3 世界钩子登记口**：D2/D3 两条旗标各消费一次、都经 RegisterFromCast 进同一份账本；
    //   L24-L26 **S4 · D4 三条锁**：落点与优先级 / 四字段名单源 / 「被抑制也还原 + 退世界强还原」；
    //   L27-L30 **S4 · D5 四条锁**：`m_maxQuality` 唯一写点 / 每条退出路径都还原 / 站等级放宽窄面 / 只抬升级；
    //   L31-L34 **S5′ · D6 四条锁**：零 `m_quality` 写 / 五 getter 各 1 处 + 同一重入闸 / 判据单源 + 引用比较 / 退世界复位；
    //   L18 铁律措辞收窄（从「任何钩子」→「任何**世界钩子**」）+ 证明 WorldHookGate 只归世界钩子族问。
    //
    // 【S1 遗留锁的退休】S1 的 `Lock04_SkeletonHasNoHarmonyPatch`（骨架必须零补丁）已在 S2 删除——
    // 本片正是落地第一个补丁（P1）的那一片，那条锁的使命就是让「这里还是一片空白」可证伪；
    // 它换成同位置的 L13/L14（站点改点唯一 + 判据单源），不是消失，是升级。
    // ============================================================================================
    public sealed class CraftWorkshopLockTests
    {
        private const string RuntimeFile = "CraftWorkshopRuntime.cs";
        private const string PatchesFile = "CraftWorkshopPatches.cs";
        private const string CoreFile = "CraftAutomationRules.cs";

        // ============================================================================================
        // 一、注册与清场（L1-L3）
        // ============================================================================================

        /// <summary>L1：`RegisterSpecialHandler(SkillSpecialHandler.CraftWorkshop` 全仓恰 1 处，且在 SkillSpecialHooks.cs。</summary>
        [Fact]
        public void Lock01_HandlerRegisteredExactlyOnce()
        {
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "RegisterSpecialHandler(SkillSpecialHandler.CraftWorkshop");
            }
            Assert.Equal(1, hits);

            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "RegisterSpecialHandler(SkillSpecialHandler.CraftWorkshop, CraftWorkshopRuntime.Handle);"));
        }

        /// <summary>L2：注册日志必须点名人话数量 10 与本钩子（日志是装包后唯一的「到底注册了几个」证据）。</summary>
        [Fact]
        public void Lock02_RegistrationLogNamesTenAndCraftWorkshop()
        {
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            // 数量随词表走（下一次扩词表不用改本锁）；点名的钩子必须包含本片新增的那个
            Assert.Contains("registered " + SkillV2Enums.SpecialHandlerNames.Count + " M2 special handlers", hooks, StringComparison.Ordinal);
            Assert.Contains("air_jump, craft_workshop)", hooks, StringComparison.Ordinal);
        }

        /// <summary>L3：退世界清场挂在统一清场口 ResetOnExitWorld 内（且只有一处）。</summary>
        [Fact]
        public void Lock03_ExitWorldClearsCraftLedger()
        {
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "CraftWorkshopRuntime.ClearAll();"));

            int resetAt = hooks.IndexOf("public static void ResetOnExitWorld", StringComparison.Ordinal);
            int clearAt = hooks.IndexOf("CraftWorkshopRuntime.ClearAll();", StringComparison.Ordinal);
            Assert.True(resetAt >= 0, "找不到 ResetOnExitWorld");
            Assert.True(clearAt > resetAt, "ClearAll 必须在 ResetOnExitWorld 体内（退世界清场口）");
        }

        // ============================================================================================
        // 二、骨架边界 → S2 升级为「站点判定改点唯一 + 判据单源」（L13-L14）
        // ============================================================================================

        /// <summary>
        /// L13：`Player.RequiredCraftingStation` 的 Harmony Prefix **全仓恰好 1 处**，且就在补丁族文件里。
        /// <para>为什么是硬锁：这个方法是**全局**站点判定（`GetAvailableRecipes` / `HaveRequirements(Recipe,...)` /
        /// 升级路径都过它）。开第二个改点 = 给「过宽」留后门，也是本波风险最高的面（规格 §1.8 R1）。</para>
        /// </summary>
        [Fact]
        public void Lock13_StationGateHasExactlyOnePatchPoint()
        {
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "[HarmonyPatch(typeof(Player), \"RequiredCraftingStation\"");
            }
            Assert.Equal(1, hits);

            string patches = ReadSource("src", PatchesFile);
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(Player), \"RequiredCraftingStation\""));
            // 同一条补丁里只能有一个 Prefix（多一个就是「谁先跑谁说了算」的隐患）
            Assert.Equal(1, CountOf(Canvas(patches), "static bool Prefix("));
        }

        /// <summary>
        /// L14：P1 的判据必须落在 Core 真值表（`CanCraftWithoutStation`），且三条硬边界在补丁体内可见：
        /// ① `qualityLevel > NoStationMaxQualityLevel` 早退（G6，升级不接管）；② 本机 `Player.m_localPlayer`；
        /// ③ 只在真值表放行后才 `__result = true` 并 `return false` 跳过原版。
        /// </summary>
        [Fact]
        public void Lock14_NoStationPrefixDelegatesToCoreTruthTable()
        {
            string body = PrefixBody();
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.CanCraftWithoutStation("));
            Assert.Contains("qualityLevel > CraftAutomationRules.NoStationMaxQualityLevel", body, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(body, "__result = true;"));
            Assert.Equal(1, CountOf(body, "return false;"));

            // 「只在本机施法者自己身上生效」的唯一实现：P1/P2 同读 ShouldBypassStation（该函数体内才是 m_localPlayer）
            Assert.Equal(1, CountOf(body, "CraftWorkshopPatches.ShouldBypassStation("));
            string guard = SliceBlock(Canvas(ReadSource("src", PatchesFile)), "internal static bool ShouldBypassStation(");
            Assert.Contains("player != Player.m_localPlayer", guard, StringComparison.Ordinal);
            Assert.Contains("CraftFeature.NoStation", guard, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二·续、A1 裁决的三条细锁（不放宽 DLC / 材料 / 建造）—— 铁律收窄后的落地形态（L15-L17）
        // ============================================================================================

        /// <summary>
        /// L15（**不放宽 DLC**）：补丁族里对 DLC 的读取只能是「装没装」的**事实**，而且只允许一处、
        /// 且必须在 `DLCMan.instance != null` 之后（`DLCMan` 不可用时按未安装保守拦，与 W16 建造侧同口径）。
        /// </summary>
        [Fact]
        public void Lock15_NoDlcLoosening()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(1, CountOf(patches, "IsDLCInstalled("));

            int guardAt = patches.IndexOf("DLCMan.instance != null &&", StringComparison.Ordinal);
            int callAt = patches.IndexOf("IsDLCInstalled(", StringComparison.Ordinal);
            Assert.True(guardAt >= 0, "DLC 读取必须有 DLCMan.instance != null 守卫（不可用按未安装保守拦）");
            Assert.True(callAt > guardAt, "IsDLCInstalled 必须在守卫之后");

            // 真值表侧：dlcInstalled 是必拒项（Core 用例 NoStation_DlcMissing_Blocks 咬行为，这里咬接线不让它变成常量 true）
            string body = PrefixBody();
            Assert.Contains("IsRecipeDlcInstalled(recipeItem)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("dlcInstalled = true", body, StringComparison.Ordinal);
        }

        /// <summary>
        /// L16（**不放宽材料**）：D1 的补丁（P1/P1′/P2）不碰任何材料判定，只向原版**查询**一次。
        /// P1′（建造侧 `HaveRequirements(Piece)`）是「放宽站判定」不是「放宽材料」——它只瞬态置空
        /// `m_craftingStation` 跳过站范围检查，材料 / DLC / 已学门槛一律不动。
        /// <para>S3 起本文件多了 P6（D3 在 `Piece.Requirement.GetAmount` 上的**唯一算术点**，那是「制作省材」
        /// 的正当落点，不是放宽材料门槛）⇒ 这组断言收窄到 D1 的方法体，而不是整份文件：
        /// 门禁的语义是「D1 不许碰材料」，不是「全文件不许出现 materials 字样」。</para>
        /// </summary>
        [Fact]
        public void Lock16_NoMaterialGateLoosening()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string[] d1Bodies = { PrefixBody(), P2Body() };
            foreach (string body in d1Bodies)
            {
                Assert.Equal(0, CountOf(body, "HaveRequirementItems"));
                Assert.Equal(0, CountOf(body, "ConsumeResources"));
                Assert.Equal(0, CountOf(body, "m_resources"));
                Assert.Equal(0, CountOf(body, "Piece.Requirement"));
                Assert.Equal(0, CountOf(body, "[HarmonyPatch"));
            }

            // [规格同步 · 2026-12-27 无台制作建造侧] P1′ 补 `Player.HaveRequirements(Piece)`（仅站判定，非材料）⇒ 本文件 0 → 1
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(Player), \"HaveRequirements\""));
            // 只允许「问一句」：player.HaveRequirements(recipe, false, qualityLevel, amount) 恰 1 处（P2）
            Assert.Equal(1, CountOf(patches, "player.HaveRequirements("));
            Assert.Equal(1, CountOf(patches, "HaveRequirements("));

            // 全仓 HaveRequirements 补丁 = 2（W16 省材折扣 + 本文件 P1′ 建造侧站判定）
            int patchHits = 0;
            foreach (string file in SourceFiles())
            {
                patchHits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "[HarmonyPatch(typeof(Player), \"HaveRequirements\"");
            }
            Assert.Equal(2, patchHits);
            string w16 = ReadSource("src", "W16BuildPatches.cs");
            Assert.Equal(1, CountOf(w16, "[HarmonyPatch(typeof(Player), \"HaveRequirements\", new Type[] { typeof(Piece)"));
        }

        /// <summary>
        /// L17（**只放宽站点判定那一点，不补建造扣料 / Piece 本体**）：2026-12-27 尘拍板升级 D1「无台制作」建造侧——
        /// 开关期内放置 / 拆除需要工作台的建筑不需站。补丁族允许补「站点判定」两处（`Player.HaveRequirements(Piece)`
        /// 的 CanBuild 分支 + `Player.CheckCanRemovePiece`），用「瞬态置空 `m_craftingStation`」绕过站范围检查；
        /// 仍禁止补 `Piece` 本体、补 `Player.ConsumeResources`、引用建造门槛规则 / 折扣运行时——材料 / DLC / 已学照旧。
        /// <para>S3 的 P6 只补 `Piece.Requirement.GetAmount` 这一个**算术点**（且靠引用身份只对当前配方生效），
        /// 不补 `Piece` 本体、不补扣料——所以下面按「方法级」断言，而不是按「字面量 Piece 一律禁」。</para>
        /// </summary>
        [Fact]
        public void Lock17_NoBuildGateLoosening()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            // 站点判定两处（放置 CanBuild + 拆除）的入参类型都是 Piece（建造侧）
            Assert.Equal(2, CountOf(patches, "typeof(Piece)"));
            Assert.Equal(3, CountOf(patches, "RequirementMode"));
            // 仍不引用世界钩子门槛规则与建造折扣运行时（D1 建造侧走自己的 ShouldBypassStation，不碰世界钩子 gate）
            Assert.Equal(0, CountOf(patches, "WorldHookBuildGateRules"));
            Assert.Equal(0, CountOf(patches, "W16BuildRuntime"));
            // 站点判定用「瞬态置空 m_craftingStation」实现（精确、不返回假站、不碰 Hud ShowAreaMarker）
            Assert.Equal(9, CountOf(patches, "m_craftingStation"));
            // 仍不补 Piece 本体、不补扣料
            Assert.Equal(0, CountOf(patches, "[HarmonyPatch(typeof(Piece), \""));
            Assert.Equal(0, CountOf(patches, "[HarmonyPatch(typeof(Player), \"ConsumeResources\""));
            // 站点判定补丁点恰两处：HaveRequirements(Piece) + CheckCanRemovePiece
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(Player), \"HaveRequirements\""));
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(Player), \"CheckCanRemovePiece\""));

            // 制作侧站点判定（P1）的入参类型仍是 Recipe（升级 G6 不受影响）
            Assert.Equal(1, CountOf(patches, "new Type[] { typeof(Recipe), typeof(int), typeof(bool) }"));
            // 唯一的 Piece.Requirement 补丁点必须是 GetAmount（算术），不是任何门槛/扣料方法
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(Piece.Requirement), \"GetAmount\", new Type[] { typeof(int) })]"));
        }

        /// <summary>
        /// L17b（无台制作建造侧的门控）：P1′/P1″ 两个补丁都必须复用现成 `ShouldBypassStation` 判据
        /// （本机 + NoStation 开关开）、且都用「瞬态置空 m_craftingStation」+「三重还原」实现——
        /// 开关关 / 非本机时早退（逐字节原版），置空后 Postfix 与 Finalizer 必还原。
        /// </summary>
        [Fact]
        public void Lock17b_BuildStationPatchGating()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));

            // P1′（放置）：HaveRequirements(Piece, RequirementMode)
            string hreqBody = SliceBlock(patches, "static void Prefix(Player __instance, Piece piece, Player.RequirementMode mode, out CraftingStation __state)");
            Assert.Equal(1, CountOf(hreqBody, "CraftWorkshopPatches.ShouldBypassStation("));  // 门控复用现成判据（本机 + 开关开）
            Assert.Equal(1, CountOf(hreqBody, "mode != Player.RequirementMode.CanBuild"));       // 只 CanBuild（IsKnown/CanAlmostBuild 走 m_knownStations 不动）
            Assert.Equal(1, CountOf(hreqBody, "piece.m_craftingStation = null;"));               // 置空跳过站范围检查
            Assert.Equal(1, CountOf(hreqBody, "__state = piece.m_craftingStation;"));            // 置空前存旧值

            // P1′ 的还原：Postfix + Finalizer 双挂（都调 RestoreStationField 还原 m_craftingStation）
            string hreqClass = SliceBlock(patches, "public static class PatchCraftBuildStation_HaveRequirements");
            Assert.True(CountOf(hreqClass, "piece.m_craftingStation = __state") >= 1, "P1′ 还原（RestoreStationField）缺失");
            Assert.True(CountOf(hreqClass, "RestoreStationField(piece, __state)") >= 2, "P1′ Postfix+Finalizer 未双挂还原");
            Assert.Equal(1, CountOf(hreqClass, "static Exception Finalizer("));

            // P1″（拆除）：CheckCanRemovePiece(Piece)
            string removeBody = SliceBlock(patches, "static void Prefix(Player __instance, Piece piece, out CraftingStation __state)");
            Assert.Equal(1, CountOf(removeBody, "CraftWorkshopPatches.ShouldBypassStation("));  // 门控复用现成判据
            Assert.Equal(1, CountOf(removeBody, "piece.m_craftingStation = null;"));            // 置空跳过拆除站检查
            Assert.Equal(1, CountOf(removeBody, "__state = piece.m_craftingStation;"));

            string removeClass = SliceBlock(patches, "public static class PatchCraftBuildStation_CheckCanRemovePiece");
            Assert.True(CountOf(removeClass, "piece.m_craftingStation = __state") >= 2, "P1″ 还原（Postfix+Finalizer）不完整");
            Assert.Equal(1, CountOf(removeClass, "static Exception Finalizer("));
        }

        // ============================================================================================
        // 二·再续、铁律措辞收窄（L18）：从「任何钩子」→「任何**世界钩子**」
        // ============================================================================================

        /// <summary>
        /// L18：铁律的适用范围必须与代码一致（A1 裁决）。
        /// <list type="bullet">
        /// <item>`src/` 全仓不得再出现不加限定的「任何钩子都不得绕过」；</item>
        /// <item>`SkillWorldHookRules` 的两处门槛文档必须写「世界钩子」；</item>
        /// <item>`WorldHookRules.GateOf` 在 `src/` 全仓**零调用**（只有测试枚举它）⇒「世界钩子不得绕门槛」
        /// 对世界钩子族仍然为真，而 craft 族根本不查询这个 gate（不是靠把它藏起来）。</item>
        /// </list>
        /// </summary>
        [Fact]
        public void Lock18_IronLawWordingNarrowedToWorldHooks()
        {
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                Assert.DoesNotContain("任何钩子都不得绕过", text, StringComparison.Ordinal);
                Assert.Equal(0, CountOf(text, "WorldHookRules.GateOf("));
            }

            string worldHook = ReadSource("src", "Core", "SkillWorldHookRules.cs");
            Assert.Contains("**任何**世界钩子都不得绕过金属/矿物与工作台门槛", worldHook, StringComparison.Ordinal);
            Assert.Contains("**任何**世界钩子都不得绕过工作台/锻造台门槛", worldHook, StringComparison.Ordinal);
            Assert.Contains("问「该**世界钩子**能绕过哪些原版门槛」", worldHook, StringComparison.Ordinal);

            // craft 族不许偷偷问世界钩子的门槛（问了就等于把两套语义搅在一起）
            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(0, CountOf(patches, "WorldHookGate"));
        }

        // ============================================================================================
        // 二·三续、S3（算术族）的四条单点锁：D2 读/写、D3 唯一算术点、D3 让位与清场
        // ============================================================================================

        /// <summary>
        /// L19（D2 读端）：`GetMaxDurability(int)` 的 Postfix 全仓恰 1 处（S5′ 的 P13 增了无参重载的补丁，
        /// 同名方法全仓共 2 处，但 **int 版**仍然只有本处）；`m_customData.Count == 0` 快路径必须在
        /// （tooltip 热路径）；标记解析只经 Core（禁在补丁里自己 `float.Parse`）。
        /// </summary>
        [Fact]
        public void Lock19_DurabilityReadHasSinglePatchAndFastPath()
        {
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetMaxDurability\"");
            }
            Assert.Equal(2, hits);   // P5（int 重载，D2）+ P13（无参重载，D6）—— 同名两处，各盯一个重载

            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(1, CountOf(patches, "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetMaxDurability\", new Type[] { typeof(int) })]"));
            string body = SliceBlock(patches, "static void Postfix(ItemDrop.ItemData __instance, ref float __result)");
            Assert.Contains("customData.Count == 0", body, StringComparison.Ordinal);   // 快路径（先取一次字段，再判空+零长度）
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.TryReadDurabilityMarker("));
            Assert.Contains("__result *= multiplier;", body, StringComparison.Ordinal);
            Assert.Equal(0, CountOf(body, "float.Parse"));
            Assert.Equal(0, CountOf(body, "TryParse("));
        }

        /// <summary>
        /// L20（D2 写端）：`Inventory.AddItem` 的 Postfix 全仓恰 1 处；三闸（作用域 / 有耐久 / 开关在）
        /// 一个都不能少；出厂即满那一行必须在；标记键字面量全仓只在 Core 出现一次（写读都引用常量）。
        /// </summary>
        [Fact]
        public void Lock20_DurabilityMarkIsGatedAndSingleSourced()
        {
            string signature = "[HarmonyPatch(typeof(Inventory), \"AddItem\", new Type[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(long), typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool) })]";
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file), signature);
            }
            Assert.Equal(1, hits);   // 全仓只许这一处盯「10 参公有成品出口」（读档重放补丁盯的是 14 参私有重载，不冲突）
            Assert.Equal(1, CountOf(Canvas(ReadSource("src", PatchesFile)), "[HarmonyPatch(typeof(Inventory), \"AddItem\""));

            string patches = Canvas(ReadSource("src", PatchesFile));
            string body = SliceBlock(patches, "static void Postfix(ItemDrop.ItemData __result)");
            Assert.Contains("if (!CraftWorkshopPatches.IsCraftScope) return;", body, StringComparison.Ordinal);
            Assert.Contains("CraftAutomationRules.IsDurabilityEligible(", body, StringComparison.Ordinal);
            Assert.Contains("CraftWorkshopRuntime.TryGet(local, CraftFeature.DurabilityX2, out multiplier)", body, StringComparison.Ordinal);
            Assert.Contains("CraftAutomationRules.DurabilityMarkerKey", body, StringComparison.Ordinal);
            Assert.Contains("m_durability = __result.GetMaxDurability();", body, StringComparison.Ordinal);
            Assert.Equal(0, CountOf(body, "dd_dur_x2"));      // 禁第二处字面量（D2 的单一来源）

            int literalHits = 0;
            foreach (string file in SourceFiles())
            {
                literalHits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "\"dd_dur_x2\"");
            }
            Assert.Equal(1, literalHits);
            Assert.Equal(1, CountOf(ReadSource("src", "Core", CoreFile), "\"dd_dur_x2\""));
        }

        /// <summary>
        /// L21（D3 唯一算术点）：`Piece.Requirement.GetAmount` 的 Postfix 全仓恰 1 处；判据必须是**引用身份**
        /// （`Array.IndexOf` 当前配方的 `m_resources`），不是名字/索引匹配；只读不改 `m_amount`
        /// （共享 prefab 字段，改了会污染全服其它配方）——后两条正是变异 D3-1/D3-3 的落点。
        /// </summary>
        [Fact]
        public void Lock21_CraftCostHasOneArithmeticPoint()
        {
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                hits += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), "[HarmonyPatch(typeof(Piece.Requirement), \"GetAmount\"");
            }
            Assert.Equal(1, hits);

            string patches = Canvas(ReadSource("src", PatchesFile));
            string body = SliceBlock(patches, "static void Postfix(Piece.Requirement __instance, ref int __result)");
            Assert.Equal(1, CountOf(body, "Array.IndexOf(active.m_resources, __instance)"));
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.ResolveCraftAmount("));
            Assert.Contains("CraftWorkshopRuntime.TryGet(local, CraftFeature.CraftCostScale, out scale)", body, StringComparison.Ordinal);
            Assert.Contains("station.m_upgrader", body, StringComparison.Ordinal);
            Assert.Equal(0, CountOf(body, "m_amount"));                          // 禁改共享 prefab 字段
            Assert.Equal(0, CountOf(body, "m_itemData.m_shared.m_name"));         // 禁按名字匹配（引用身份才是判据）

            // 两张表分离：Core 里不得出现建造侧白名单谓词（合并那一刻铁律就破了）
            Assert.Equal(0, CountOf(ReadSource("src", "Core", CoreFile), "IsWoodOrStoneMaterial("));
        }

        /// <summary>
        /// L22（D3 让位与清场）：P8 的唯一一行在 `BeginConsume` 内且排在「清脏快照」之后；
        /// `IsCraftScope` 只有一个定义（补丁族）+ 一个转发（宿主）；退世界清场口必须调 `ResetCraftScope()`；
        /// P7 两个方法各一对 Prefix/Finalizer（进存旧值、出还原，嵌套天然配对）。
        /// </summary>
        [Fact]
        public void Lock22_CraftScopeLetWayAndReset()
        {
            string w16 = Canvas(ReadSource("src", "W16BuildPatches.cs"));
            Assert.Equal(1, CountOf(w16, "if (CraftWorkshopRuntime.IsCraftScope) return;"));
            string begin = SliceBlock(w16, "public static void BeginConsume(Piece.Requirement[] requirements, int qualityLevel)");
            Assert.Contains("if (CraftWorkshopRuntime.IsCraftScope) return;", begin, StringComparison.Ordinal);
            int cleanup = begin.IndexOf("ResetConsumeSnapshotState();", StringComparison.Ordinal);
            int letWay = begin.IndexOf("if (CraftWorkshopRuntime.IsCraftScope) return;", StringComparison.Ordinal);
            Assert.True(cleanup >= 0 && letWay > cleanup, "让位必须在清脏快照之后（否则上一轮快照会被带进来）");

            // 状态与读口：补丁族定义一次，宿主只转发一次
            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(1, CountOf(patches, "internal static bool IsCraftScope"));
            Assert.Equal(1, CountOf(patches, "CraftWorkshopPatches.SetCraftScope(true);"));
            Assert.Equal(1, CountOf(patches, "internal static Recipe ActiveRecipe"));
            string runtime = Canvas(ReadSource("src", RuntimeFile));
            Assert.Equal(1, CountOf(runtime, "CraftWorkshopPatches.IsCraftScope"));

            // 退世界清场：能力账本 + 作用域/配方引用同一口
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "CraftWorkshopPatches.ResetCraftScope();"));
            string reset = SliceBlock(patches, "public static void ResetCraftScope()");
            Assert.Contains("s_inCraftScope = false;", reset, StringComparison.Ordinal);
            Assert.Contains("s_activeRecipe = null;", reset, StringComparison.Ordinal);

            // P7：UpdateRecipe + DoCrafting 各一对，且都是「存旧值 → 还原」
            Assert.Equal(2, CountOf(patches, "out Recipe __state"));
            Assert.Equal(2, CountOf(patches, "Exception Finalizer(Exception __exception, Recipe __state)"));
            Assert.Equal(2, CountOf(patches, "CraftWorkshopPatches.SetActiveRecipe(__state);"));
        }

        /// <summary>
        /// L23（D2/D3 的登记口）：两条世界钩子族旗标各只被消费一次，且都经 `CraftWorkshopRuntime.RegisterFromCast`
        /// 登记同一份能力账本；登记口只收世界钩子族（craft_workshop 的四条必须走自己的 `Handle`），
        /// 并且受总开关的登记侧门约束。
        /// <para>为什么不能只靠行为测：能力是否真的记进账本，取决于世界钩子里那两行是否还在；
        /// tests 只引用 Core，读不到宿主接线 ⇒ 只能靠源码锁。</para>
        /// </summary>
        [Fact]
        public void Lock23_WorldHookRegistersDurabilityAndCostOnlyOnce()
        {
            int durHits = 0, costHits = 0, registerHits = 0;
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                durHits += CountOf(text, "TryConsumeFlag(ctx.Soul, CraftAutomationRules.FlagDurabilityX2");
                costHits += CountOf(text, "TryConsumeFlag(ctx.Soul, CraftAutomationRules.FlagCraftCostScale");
                registerHits += CountOf(text, "CraftWorkshopRuntime.RegisterFromCast(");
            }
            Assert.Equal(1, durHits);
            Assert.Equal(1, costHits);
            Assert.Equal(2, registerHits);

            string worldHook = Canvas(ReadSource("src", "WorldHookRuntime.cs"));
            Assert.Equal(1, CountOf(worldHook, "CraftWorkshopRuntime.RegisterFromCast(ctx, CraftFeature.DurabilityX2)"));
            Assert.Equal(1, CountOf(worldHook, "CraftWorkshopRuntime.RegisterFromCast(ctx, CraftFeature.CraftCostScale)"));

            string runtime = Canvas(ReadSource("src", RuntimeFile));
            string register = SliceBlock(runtime, "public static bool RegisterFromCast(SkillExecutionContext ctx, CraftFeature feature)");
            Assert.Contains("CraftAutomationRules.IsCraftWorkshopFeature(feature)", register, StringComparison.Ordinal);
            Assert.Contains("if (!MasterEnabled) return false;", register, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(register, "CraftWorkshopLedger.Register("));
        }

        // ============================================================================================
        // 三、宿主纪律（L5-L7）
        // ============================================================================================

        /// <summary>
        /// L5：钩子**独占**语义 —— `Handle` 只播表现 + 登记账本，绝不自己执行标准载荷
        /// （第二处 ExecutePayloads = 载荷被跑两遍，与 `return true` 的独占契约正面冲突）。
        /// </summary>
        [Fact]
        public void Lock05_HandleIsExclusive()
        {
            string text = ReadSource("src", RuntimeFile);
            Assert.Equal(0, CountOf(text, "ExecutePayloads("));
            Assert.Equal(1, CountOf(text, "SkillPrimitiveRunner.PlayPresentation(ctx);"));
            Assert.Contains("return true;", text, StringComparison.Ordinal);
        }

        /// <summary>L6：宿主不得出现旗标字面量（旗标→能力的映射单源在 Core；第二份表 = 迟早分叉）。</summary>
        [Fact]
        public void Lock06_HostHasNoFlagLiterals()
        {
            string text = ReadSource("src", RuntimeFile);
            Assert.Equal(0, CountOf(text, "\"w16_"));
        }

        /// <summary>L7：零 ZDO / 零 RPC（规格 §0.6：制作是纯本地系统，整波不新增同步通道）。</summary>
        [Fact]
        public void Lock07_HostHasNoZdoOrRpc()
        {
            string text = ReadSource("src", RuntimeFile);
            Assert.Equal(0, CountOf(text, "ZNetView"));
            Assert.Equal(0, CountOf(text, "m_nview"));
            Assert.Equal(0, CountOf(text, "InvokeRPC"));
            Assert.Equal(0, CountOf(text, "ZDOID"));      // 注释里写「零 ZDO/RPC」是允许的，代码上的 ZDO 身份才禁
        }

        // ============================================================================================
        // 四、单源（L8）
        // ============================================================================================

        /// <summary>L8：六条旗标字面量全仓（src/）只许出现一次，且必须在 Core CraftAutomationRules.cs。</summary>
        [Fact]
        public void Lock08_FlagLiteralsSingleSourced()
        {
            string[] flags =
            {
                "w16_no_bench", "w16_instant_craft", "w16_upgrade_cap",
                "w16_selfgear_max", "w16_durability_x2", "w16_craft_discount"
            };

            foreach (string flag in flags)
            {
                string literal = "\"" + flag + "\"";
                int total = 0;
                foreach (string file in SourceFiles())
                {
                    total += CountOf(File.ReadAllText(file).Replace("\r\n", "\n"), literal);
                }
                Assert.Equal(1, total);

                string core = ReadSource("src", "Core", CoreFile);
                Assert.Equal(1, CountOf(core, literal));
            }
        }

        // ============================================================================================
        // 五、cfg 四键（L9-L10）
        // ============================================================================================

        /// <summary>L9：四个 cfg 键真的绑上（DouluoDalu.cs）并进了中文化映射表（ConfigLocalizationRules.cs）。</summary>
        [Fact]
        public void Lock09_CfgKeysBoundAndLocalized()
        {
            string host = ReadSource("src", "DouluoDalu.cs");
            string loc = ReadSource("src", "Core", "ConfigLocalizationRules.cs");

            string[] keys = { "天工锤制作总开关", "天工锤升级上限", "天工锤耐久倍率", "天工锤制作省材系数" };
            foreach (string key in keys)
            {
                Assert.Equal(1, CountOf(host, "BindRule(\"武魂武器\", \"" + key + "\""));
                Assert.Equal(1, CountOf(loc, "\"武魂武器\", \"" + key + "\""));
                // 静态字段也得在（宿主读值走 DouluoPlugin.Cfg*；漏声明 = 编译期就红，这里只是把名字钉住）
            }

            Assert.Contains("CfgCraftMasterSwitch", host, StringComparison.Ordinal);
            Assert.Contains("CfgCraftUpgradeBonus", host, StringComparison.Ordinal);
            Assert.Contains("CfgCraftDurabilityMultiplier", host, StringComparison.Ordinal);
            Assert.Contains("CfgCraftCostScale", host, StringComparison.Ordinal);
        }

        /// <summary>
        /// L10：总开关双向门 —— 两条**登记**路径（`craft_workshop` 的 Handle、世界钩子族的 RegisterFromCast）
        /// 与一条**读**路径（TryGet）各一处；缺任一侧就会出现「关掉总开关后已登记的旧能力仍在生效」的窗口。
        /// <para>S3 增加了 RegisterFromCast 这个第二登记口（D2/D3 归世界钩子族），所以计数从 2 变 3：
        /// 这不是放宽，而是把「新开的门也必须装同一把锁」钉进锁里。</para>
        /// </summary>
        [Fact]
        public void Lock10_MasterSwitchGatesBothSides()
        {
            string text = ReadSource("src", RuntimeFile);
            Assert.Equal(3, CountOf(text, "if (!MasterEnabled)"));
        }

        // ============================================================================================
        // 六、六条失效的宿主事实（L11-L12；行为面见 CraftAutomationRulesTests 的六条用例）
        // ============================================================================================

        /// <summary>
        /// L11：能力活性挂在开关账本上 ⇒ 宿主那六个清账点必须还在（Core 用例证明「一摘就失效」，
        /// 本锁证明这些宿主路径存在：一行被删了，六条里就有一条断掉）。
        /// </summary>
        [Fact]
        public void Lock11_ToggleClearSitesIntact()
        {
            string system = ReadSource("src", "SkillSystem.cs");

            Assert.Contains("SkillToggleRuntime.Exit(ownerId, skillId);", system, StringComparison.Ordinal);        // 手动关
            Assert.Contains("ForceExitToggles(player, soul, SkillToggleExitReason.Death);", system, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.SoulChanged", system, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.DefinitionGone", system, StringComparison.Ordinal);
            Assert.Contains("SkillToggleExitReason.WorldExit", system, StringComparison.Ordinal);
            Assert.Contains("SkillToggleRuntime.ClearAll();", system, StringComparison.Ordinal);

            // 「魂力耗尽」的判定单源仍在 Core（ticker 经 ResolveTick 拿 verdict，再走同一个 ForceExitToggle）
            string rules = ReadSource("src", "Core", "SkillToggleRules.cs");
            Assert.Contains("SkillToggleExitReason.Exhausted", rules, StringComparison.Ordinal);
            Assert.Contains("ForceExitToggle(player, soul, snap.SkillId, verdict);", system, StringComparison.Ordinal);
        }

        /// <summary>
        /// L12：能力账本的活性判据只许有一个来源 —— `SkillToggleRuntime.IsActive`。
        /// 第二份「自己算开关是不是还开着」的判据 = 六条失效里迟早漏一条。
        /// </summary>
        [Fact]
        public void Lock12_LivenessComesFromToggleLedgerOnly()
        {
            string core = ReadSource("src", "Core", CoreFile);
            string runtime = ReadSource("src", RuntimeFile);
            // Core 里只有一行真正求值（带参数调用的形态），宿主侧一次都不许自己算
            Assert.Equal(1, CountOf(core, "SkillToggleRuntime.IsActive(ownerId"));
            Assert.Equal(0, CountOf(runtime, "SkillToggleRuntime."));
        }

        // ============================================================================================
        // 七、S4（制作门禁族余项）：D4 夺天巧技三条锁
        // ============================================================================================

        /// <summary>
        /// L24（D4 落点与优先级）：D4 的补丁类只盯 `InventoryGui.UpdateRecipe`（全类**唯一**读四个时长字段的方法），
        /// Prefix 带 `Priority.First`，且字段名**一个都不在补丁里**（全经 Core 清单反射）。
        /// <para>为何咬「不在补丁里写字段名」：清单漏字段是零编译期信号的结构性遗漏（漏 `m_upgraderDurationPerLevel`
        /// 就是升级仍有 8+num 秒进度条），只有「补丁里零字面量 + Core 清单长度 4」才能机械防住。</para>
        /// </summary>
        [Fact]
        public void Lock24_InstantCraftZeroesAtTheOnlyDurationReadPoint()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            const string classAnchor = "public static class PatchCraftInstantDuration";

            // ① 落点：紧挨类声明的 HarmonyPatch 必须指向 UpdateRecipe（不是规格误写的 UpdateCraftingPanel）
            string attr = AttributesBefore(patches, classAnchor);
            Assert.Contains("[HarmonyPatch(typeof(InventoryGui), \"UpdateRecipe\"", attr, StringComparison.Ordinal);
            Assert.DoesNotContain("UpdateCraftingPanel", attr, StringComparison.Ordinal);

            string body = SliceBlock(patches, classAnchor);

            // ② 优先级：必须早于任何可能抑制原版的 Prefix
            Assert.Equal(1, CountOf(body, "[HarmonyPriority(Priority.First)]"));
            Assert.Equal(1, CountOf(body, "static void Prefix(InventoryGui __instance)"));

            // ③ 四字段单源：名字只在 Core，补丁按清单反射（清单先用 Count 定长，再逐个反射取值）
            Assert.Equal(1, CountOf(body, "new FieldInfo[CraftAutomationRules.CraftDurationFieldNames.Count]"));
            Assert.Contains("AccessTools.Field(typeof(InventoryGui), CraftAutomationRules.CraftDurationFieldNames[i])", body, StringComparison.Ordinal);
            Assert.Equal(0, CountOf(body, "\"m_craftDuration\""));
            Assert.Equal(0, CountOf(body, "\"m_multiCraftDuration\""));
            Assert.Equal(0, CountOf(body, "\"m_upgraderDuration\""));
            Assert.Equal(0, CountOf(body, "\"m_upgraderDurationPerLevel\""));

            // ④ 置零/缩放经 Core 单源（禁在补丁里散写 0f）
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.InstantCraftScale("));
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.ApplyCraftDurationScale("));
            Assert.Equal(1, CountOf(body, "CraftWorkshopRuntime.TryGet(local, CraftFeature.InstantCraft, out value)"));
        }

        /// <summary>
        /// L25（D4 还原三条路）：① Postfix 签名字带 `__runOriginal`（G5：原版被抑制时也还原）；
        /// ② Finalizer 也还原（异常）；③ 退世界清场口经门面 `ForceRestoreCraftFieldScopes()` 强还原。
        /// <para>“被抑制也还原”不能写成 `if (!__runOriginal) return;`——那就是“只在原版跑过时还原”，
        /// 恰好是角色页残留 0 秒的成因，所以这里反向咬一条 `DoesNotContain`。</para>
        /// </summary>
        [Fact]
        public void Lock25_InstantCraftRestoresEvenWhenOriginalSkipped()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string body = SliceBlock(patches, "public static class PatchCraftInstantDuration");

            string postfixAnchor = "static void Postfix(InventoryGui __instance, bool __runOriginal)";
            Assert.Equal(1, CountOf(body, postfixAnchor));
            string postfix = SliceBlock(body, postfixAnchor);
            Assert.Contains("RestoreDurations();", postfix, StringComparison.Ordinal);
            Assert.DoesNotContain("return;", postfix.Substring(postfix.IndexOf("RestoreDurations();", StringComparison.Ordinal)), StringComparison.Ordinal);
            Assert.DoesNotContain("if (!__runOriginal) return;", postfix, StringComparison.Ordinal);

            string finalizer = SliceBlock(body, "static Exception Finalizer(Exception __exception)");
            Assert.Contains("RestoreDurations();", finalizer, StringComparison.Ordinal);
            Assert.Contains("return __exception;", finalizer, StringComparison.Ordinal);

            // 退世界第三道保险：门面 → 两个强还原入口
            string facade = SliceBlock(patches, "public static void ForceRestoreCraftFieldScopes()");
            Assert.Contains("PatchCraftInstantDuration.ForceRestoreDurations();", facade, StringComparison.Ordinal);
            Assert.Contains("SharedQualityScope.ForceRestoreAll();", facade, StringComparison.Ordinal);

            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "CraftWorkshopPatches.ForceRestoreCraftFieldScopes();"));
            int resetAt = hooks.IndexOf("public static void ResetOnExitWorld", StringComparison.Ordinal);
            int callAt = hooks.IndexOf("CraftWorkshopPatches.ForceRestoreCraftFieldScopes();", StringComparison.Ordinal);
            Assert.True(resetAt >= 0, "找不到 ResetOnExitWorld");
            Assert.True(callAt > resetAt, "ForceRestoreCraftFieldScopes 必须在 ResetOnExitWorld 体内");
        }

        /// <summary>
        /// L26（D4 字段清单绝对单源）：四个字段名的字符串字面量全仓（剥注释后）各恰 1 处，且就在 Core。
        /// <para>「剥注释」很重要：补丁类头注里为了让人看懂，写了原版表达式（含这四个名字），那不算第二个来源。</para>
        /// </summary>
        [Fact]
        public void Lock26_DurationFieldNamesLiveOnlyInCore()
        {
            string[] names = { "m_craftDuration", "m_multiCraftDuration", "m_upgraderDuration", "m_upgraderDurationPerLevel" };
            string core = Canvas(ReadSource("src", "Core", CoreFile));
            foreach (string name in names)
            {
                string literal = "\"" + name + "\"";
                int total = 0;
                foreach (string file in SourceFiles())
                {
                    total += CountOf(Canvas(File.ReadAllText(file).Replace("\r\n", "\n")), literal);
                }
                Assert.Equal(1, total);
                Assert.Equal(1, CountOf(core, literal));
            }
        }

        // ============================================================================================
        // 八、S4（制作门禁族余项）：D5 超限锻造四条锁
        // ============================================================================================

        /// <summary>
        /// L27（D5 写点唯一）：`CraftWorkshopPatches.cs` 里 `.m_maxQuality =` **恰 1 处**，且就在
        /// `SharedQualityScope.Apply`（Enter 与 ForceRestoreAll 都经它 ⇒ 抬与还走同一个写点）。
        /// <para>另半边：全仓其它文件的写点**只有极有那一处**（`SkillSystem.cs` 的武魂武器/盾私有副本写等级品质
        /// `quality`（2026-12-20 品质随等级；2026-12-20 「护甲和盾都套上」后 W18 盾与 W11~W13 护甲同吃等级品质，
        /// 仅 W22 灵肴鼎经 `WeaponQualityApplies` 恒 1）＋ `ApplySoulArmorStats` 护甲副本也写等级品质 `quality`），
        /// 本片不得新增 —— 共享 prefab 资产的写点每多一个，漏还原的面就多一个（规格 §5.8 R1）。</para>
        /// </summary>
        [Fact]
        public void Lock27_MaxQualityHasOneWritePointInTheWave()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(1, CountOf(patches, ".m_maxQuality ="));
            string apply = SliceBlock(patches, "private static void Apply(ItemDrop.ItemData.SharedData shared, int value)");
            Assert.Contains("shared.m_maxQuality = value;", apply, StringComparison.Ordinal);

            int outside = 0;
            foreach (string file in SourceFiles())
            {
                if (file.EndsWith(PatchesFile, StringComparison.Ordinal)) continue;
                outside += CountOf(Canvas(File.ReadAllText(file).Replace("\r\n", "\n")), ".m_maxQuality =");
            }
            // 极有写点共 3 处，均与本波无关且都是「私有拷贝」的同一形态：
            //   SkillSystem.cs ×2（ApplySoulStats 武魂武器/盾副本写等级品质 `quality`——2026-12-20 品质随等级，
            //     2026-12-20 「护甲和盾都套上」：盾 W18 同吃品质，仅 W22 灵肴鼎恒 1；
            //     ApplySoulArmorStats 护甲副本也写等级品质 `quality`）
            //   + SoulFoodRuntime.cs ×1（固定 1）
            Assert.Equal(3, outside);
            Assert.Equal(0, CountOf(Canvas(ReadSource("src", "SkillSystem.cs")), "sd.m_maxQuality = 1;"));
            Assert.Equal(2, CountOf(Canvas(ReadSource("src", "SkillSystem.cs")), "sd.m_maxQuality = quality;"));
            Assert.Equal(1, CountOf(Canvas(ReadSource("src", "SoulFoodRuntime.cs")), "sd.m_maxQuality = 1;"));
            // 任何“写品质上限”的新面都不允许出现在 D 波文件之外
            Assert.Equal(0, CountOf(Canvas(ReadSource("src", "CraftWorkshopRuntime.cs")), "m_maxQuality"));
        }

        /// <summary>
        /// L28（D5 每条退出路径都还原）：三个窗口（UpdateRecipe / DoCrafting / UpdateRecipeList）各自
        /// Postfix + Finalizer 双还原；窗口本身有 token 幂等 + 同帧配对检查 + ForceRestoreAll 强还原。
        /// <para>为何必须双挂：Postfix 在正常返回时跑，Finalizer 在异常时跑；只挂一边就有一半路径会
        /// 把共享 prefab 的 `m_maxQuality` 永久抬着（= 全服该物品永久 +1）。</para>
        /// </summary>
        [Fact]
        public void Lock28_QualityScopeRestoresOnEveryExitPath()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string scope = SliceBlock(patches, "internal static class SharedQualityScope");
            Assert.Contains("internal static int ForceRestoreAll()", scope, StringComparison.Ordinal);
            Assert.Contains("s_lastEnterFrame != Time.frameCount", scope, StringComparison.Ordinal);       // 同帧配对检查
            Assert.Contains("if (frame.Token != token) return false;", scope, StringComparison.Ordinal);  // token 幂等
            // 真还原必须在两个出口里：Exit（正常退还）与 ForceRestoreAll（退世界/跨帧兜底）
            Assert.Contains("if (frame.Applied) Apply(frame.Shared, frame.Previous);",
                SliceBlock(scope, "internal static bool Exit(int token)"), StringComparison.Ordinal);
            Assert.Contains("if (frame.Applied) Apply(frame.Shared, frame.Previous);",
                SliceBlock(scope, "internal static int ForceRestoreAll()"), StringComparison.Ordinal);
            string enter = SliceBlock(scope, "internal static int Enter(ItemDrop.ItemData.SharedData shared, int bonus)");
            Assert.Equal(1, CountOf(enter, "CraftAutomationRules.EffectiveMaxQuality("));               // 目标值只经 Core

            string recipe = SliceBlock(patches, "public static class PatchCraftUpgradeCap_UpdateRecipe");
            Assert.Equal(2, CountOf(recipe, "ExitUpgradeCap(__state);"));
            Assert.Contains("static Exception Finalizer(Exception __exception, int __state)", recipe, StringComparison.Ordinal);

            string doCraft = SliceBlock(patches, "public static class PatchCraftUpgradeCap_DoCrafting");
            Assert.Equal(2, CountOf(doCraft, "ExitUpgradeCap(__state);"));
            Assert.Contains("static Exception Finalizer(Exception __exception, int __state)", doCraft, StringComparison.Ordinal);
            Assert.Contains("ReadCraftUpgradeQuality(__instance) + 1", doCraft, StringComparison.Ordinal);

            string list = SliceBlock(patches, "public static class PatchCraftUpgradeCap_UpdateRecipeList");
            // 三处退还：Prefix 的 catch 自保（抬一半抛了也要还）+ Postfix + Finalizer
            Assert.Equal(3, CountOf(list, "ExitAll(__state);"));
            Assert.Contains("static Exception Finalizer(Exception __exception, List<int> __state)", list, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(list, "CraftWorkshopPatches.ExitUpgradeCap(tokens[i]);"));
        }

        /// <summary>
        /// L29（D5 站等级放宽的窄面）：D5 的段是 **Postfix**（§5.3-4：与 D1 同一个类、同一个站点改点），
        /// 且把「false 的原因逐条排除到只剩等级」的六道闸全部写在体内；翻 true 只此一处；
        /// 它不碰品质上限、不碰材料/扣料。
        /// </summary>
        [Fact]
        public void Lock29_StationLevelRelaxationIsNarrow()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string body = SliceBlock(patches, "static void Postfix(Player __instance, Recipe recipe, int qualityLevel, bool checkLevel, ref bool __result)");

            Assert.Contains("if (__result) return;", body, StringComparison.Ordinal);
            Assert.Contains("if (!checkLevel) return;", body, StringComparison.Ordinal);
            Assert.Contains("qualityLevel < CraftAutomationRules.MinUpgradeQualityLevel", body, StringComparison.Ordinal);
            Assert.Contains("__instance != Player.m_localPlayer", body, StringComparison.Ordinal);
            Assert.Contains("required.m_name != current.m_name", body, StringComparison.Ordinal);
            Assert.Contains("current == null", body, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(body, "CraftAutomationRules.StationLevelAllows("));
            Assert.Equal(1, CountOf(body, "__result = true;"));
            Assert.Equal(0, CountOf(body, "m_maxQuality"));
            Assert.Equal(0, CountOf(body, "HaveRequirements"));
            Assert.Equal(0, CountOf(body, "ConsumeResources"));

            // 站点判定全仓仍然只有一个 Prefix（D5 不新增放行口）—— 与 L13 同一事实，换个角度再咬一次
            Assert.Equal(1, CountOf(patches, "static bool Prefix("));
        }

        /// <summary>
        /// L30（D5 只抬升级）：两个入点都经 `MinUpgradeQualityLevel`（品质档 &gt;= 2）才进窗口；
        /// 升级列表窗口额外只抬「本来就是可升级装备」的 prefab（`m_maxQuality >= 2`），
        /// 材料/食物/箭矢（上限 1）不会被抬成可升级；P2 的「造新物件」复核仍读原版品质上限（G6）。
        /// </summary>
        [Fact]
        public void Lock30_UpgradeCapOnlyOnUpgrades()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string enter = SliceBlock(patches, "internal static int EnterUpgradeCap(Recipe recipe, int qualityLevel)");
            Assert.Contains("qualityLevel < CraftAutomationRules.MinUpgradeQualityLevel", enter, StringComparison.Ordinal);
            Assert.Equal(1, CountOf(enter, "EnterUpgradeCap(recipeItem.m_shared)"));

            string list = SliceBlock(patches, "public static class PatchCraftUpgradeCap_UpdateRecipeList");
            Assert.Contains("shared.m_maxQuality < 2", list, StringComparison.Ordinal);

            // G6：造新物件（品质档 1）不在任何 D5 窗口里，且 P2 仍用原版品质上限复核
            Assert.Contains("if (qualityLevel > recipeItem.m_shared.m_maxQuality) return;", P2Body(), StringComparison.Ordinal);
            Assert.Equal(1, CountOf(patches, ".m_maxQuality ="));   // 写点仍只有一个（与 L27 同一事实）
        }

        // ============================================================================================
        // 九、S5′（品质族）：D6 匠神附体四条锁
        // ============================================================================================

        /// <summary>
        /// L31（D6 零存档写入）：补丁族里 `m_quality =` **零处**（P13 只读 `item.m_quality`，重调带参重载，
        /// 绝不写回物品字段）；全仓 `ItemData` 品质写点仍是既有 6 处（零新增）。
        /// <para>为什么是硬锁：`m_quality` 进存档（Save 位 4）⇒ 开关期内赶上存盘就把「临时最高级」永久写进
        /// 玩家档（规格 §6.8 R1 / 变异 D6-3）。P13 整类体内连 `m_quality =` 都不能出现。</para>
        /// </summary>
        [Fact]
        public void Lock31_SelfGearWritesNoQuality()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            Assert.Equal(0, CountOf(patches, "m_quality ="));
            string p13 = SliceBlock(patches, "public static class PatchCraftSelfGearMax");
            Assert.Equal(0, CountOf(p13, "m_quality ="));

            int total = 0;
            foreach (string file in SourceFiles())
            {
                total += CountOf(Canvas(File.ReadAllText(file).Replace("\r\n", "\n")), ".m_quality =");
            }
            Assert.Equal(6, total);   // 既有 6 处：FoodQuickbarRuntime / SkillSystem×2 / SoulBone / SoulFoodRuntime×2
        }

        /// <summary>
        /// L32（D6 五个改点各 1 处 + 同一重入闸）：五个品质派生便利入口（GetArmor / GetDamage /
        /// GetMaxDurability / GetBaseBlockPower / GetBlockPower(float)）的 HarmonyPatch **全仓各恰 1 处**且就在
        /// 补丁族；五个 Postfix 的进入判定都查 `s_resolving`、重调前置 true、finally 复位，且都经唯一入口 TryMaxQ。
        /// <para>反向咬：无参 getter 的补丁特性**必须**带 `new Type[0]`——不带 Type[] 的写法会打到该方法的
        /// **全部**重载（含带参重载），立即造成真递归栈溢出（变异 D6-1 的成因面之一）。</para>
        /// </summary>
        [Fact]
        public void Lock32_SelfGearFiveGettersEachOnceWithReentryGate()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string p13 = SliceBlock(patches, "public static class PatchCraftSelfGearMax");

            string[] attrs = new[]
            {
                "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetArmor\", new Type[0])]",
                "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetDamage\", new Type[0])]",
                "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetMaxDurability\", new Type[0])]",
                "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetBaseBlockPower\", new Type[0])]",
                "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetBlockPower\", new Type[] { typeof(float) })]",
            };
            foreach (string attr in attrs)
            {
                int total = 0;
                foreach (string file in SourceFiles())
                {
                    total += CountOf(Canvas(File.ReadAllText(file).Replace("\r\n", "\n")), attr);
                }
                Assert.Equal(1, total);
                Assert.Equal(1, CountOf(p13, attr));
            }

            // 同一重入闸（规格 §6.3 的 s_resolving）：五个 Postfix 同锁、同唯一入口
            Assert.Equal(5, CountOf(p13, "static void Postfix("));
            Assert.Equal(5, CountOf(p13, "if (s_resolving) return;"));
            Assert.Equal(5, CountOf(p13, "TryMaxQ(__instance, out q)"));
            Assert.Equal(5, CountOf(p13, "s_resolving = true;"));
            Assert.Equal(6, CountOf(p13, "s_resolving = false;"));   // 5 个 finally 各 1 处 + ForceReset 退世界复位 1 处
            Assert.Equal(5, CountOf(p13, "[HarmonyPriority(Priority.Low)]"));

            // 反向咬：不写 Type[] 的裸方法名补丁（会打到全部重载）在本类内零处
            Assert.Equal(0, CountOf(p13, "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetArmor\")]"));
            Assert.Equal(0, CountOf(p13, "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetDamage\")]"));
            Assert.Equal(0, CountOf(p13, "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetMaxDurability\")]"));
            Assert.Equal(0, CountOf(p13, "[HarmonyPatch(typeof(ItemDrop.ItemData), \"GetBaseBlockPower\")]"));
        }

        /// <summary>
        /// L33（D6 判据单源 + 引用比较）：TryMaxQ 只递事实，判定全读 Core（`IsSelfGearActive` / `EffectiveQuality`
        /// 各 1 处、开关判据 `CraftWorkshopRuntime.IsOn(local, CraftFeature.SelfGearMax)` 1 处、`Player.m_localPlayer` 在）；
        /// 装备判定用**六个槽逐一 ReferenceEquals**（文本锚 `m_chestItem`），且整类**不得**读物品字段 `m_equipped`
        /// （快捷栏/背包切换有短暂窗口，引用比较零误判 —— 变异 D6-2 落点）；五个重调都走**带参**重载
        /// （不调无参自身 ⇒ 结构上不递归，配合 L32 的重入闸双保险）。
        /// </summary>
        [Fact]
        public void Lock33_SelfGearJudgeDelegatesToCoreWithReferenceCompare()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string p13 = SliceBlock(patches, "public static class PatchCraftSelfGearMax");

            string tryMaxQ = SliceBlock(p13, "private static bool TryMaxQ(ItemDrop.ItemData item, out int quality)");
            Assert.Contains("if (s_resolving) return false;", tryMaxQ, StringComparison.Ordinal);   // 重入闸在唯一入口里也有一道（D6-1 变异落点）
            Assert.Equal(1, CountOf(tryMaxQ, "CraftAutomationRules.IsSelfGearActive("));
            Assert.Equal(1, CountOf(tryMaxQ, "CraftAutomationRules.EffectiveQuality("));
            Assert.Equal(1, CountOf(tryMaxQ, "CraftWorkshopRuntime.IsOn(local, CraftFeature.SelfGearMax)"));
            Assert.Contains("Player.m_localPlayer", tryMaxQ, StringComparison.Ordinal);
            Assert.Contains("item.m_crafterID", tryMaxQ, StringComparison.Ordinal);
            Assert.Contains("local.GetPlayerID()", tryMaxQ, StringComparison.Ordinal);

            string equipped = SliceBlock(p13, "private static bool IsEquippedOn(Player local, ItemDrop.ItemData item)");
            Assert.Equal(6, CountOf(equipped, "ReferenceEquals(item, s_"));
            Assert.Contains("s_chestField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.Contains("s_legField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.Contains("s_helmetField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.Contains("s_shoulderField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.Contains("s_rightField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.Contains("s_leftField.GetValue(local)", equipped, StringComparison.Ordinal);
            Assert.DoesNotContain("m_equipped", p13, StringComparison.Ordinal);   // 判据改 m_equipped 的变异直接红

            // 五个重调都走带参重载
            Assert.Equal(1, CountOf(p13, "__result = __instance.GetArmor(q, __instance.m_worldLevel);"));
            Assert.Equal(1, CountOf(p13, "__result = __instance.GetDamage(q, __instance.m_worldLevel);"));
            Assert.Equal(1, CountOf(p13, "__result = __instance.GetMaxDurability(q);"));
            Assert.Equal(1, CountOf(p13, "__result = __instance.GetBaseBlockPower(q);"));
            Assert.Equal(1, CountOf(p13, "__result = __instance.GetBlockPower(q, skillFactor);"));
        }

        /// <summary>
        /// L34（D6 退世界复位）：P13 的重入闸 `s_resolving` 有退世界强还原（`ForceReset` 挂在
        /// `ResetCraftScope` 内，随统一清场口 `ResetOnExitWorld` 走）。
        /// <para>s_resolving 只在同步调用期内为真、finally 必复位（L32），这里是第三道保险：重入闸永不带入下一局。</para>
        /// </summary>
        [Fact]
        public void Lock34_SelfGearResetsOnExitWorld()
        {
            string patches = Canvas(ReadSource("src", PatchesFile));
            string reset = SliceBlock(patches, "public static void ResetCraftScope()");
            Assert.Equal(1, CountOf(reset, "PatchCraftSelfGearMax.ForceReset();"));

            string force = SliceBlock(patches, "internal static void ForceReset()");
            Assert.Contains("s_resolving = false;", force, StringComparison.Ordinal);

            // 统一清场口确实调用 ResetCraftScope（P13 的复位随它走；ResetOnExitWorld 是退世界唯一清场口）
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Equal(1, CountOf(hooks, "CraftWorkshopPatches.ResetCraftScope();"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        // ---------- 源码切片工具：先剥注释再断言（锁只看**代码**，注释里写什么不构成证据）----------

        /// <summary>剥掉 `//` 与 `/* */` 注释（字符串/字符字面量内的 `//` 保留）。</summary>
        private static string Canvas(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';

                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    sb.Append(c);
                    i++;
                    while (i < text.Length)
                    {
                        char d = text[i];
                        sb.Append(d);
                        if (d == '\\' && i + 1 < text.Length)
                        {
                            sb.Append(text[i + 1]);
                            i += 2;
                            continue;
                        }
                        i++;
                        if (d == quote) break;
                    }
                    continue;
                }

                if (c == '/' && next == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
                if (c == '/' && next == '*') { i += 2; while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/')) i++; i += 2; continue; }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>从锚点后的第一个 `{` 开始截到与之配对的 `}`（包含两端）。</summary>
        private static string SliceBlock(string text, string anchor)
        {
            int at = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到锚点：" + anchor);
            int open = text.IndexOf('{', at);
            Assert.True(open > at, "锚点后没有代码块：" + anchor);
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(open, i - open + 1);
                }
            }
            Assert.Fail("代码块未闭合：" + anchor);
            return "";
        }

        /// <summary>P1（站点判定 Prefix）的方法体——D1 的所有硬边界都要在这段文本里可见。</summary>
        private static string PrefixBody()
        {
            return SliceBlock(Canvas(ReadSource("src", PatchesFile)), "static bool Prefix(Player __instance, Recipe recipe, int qualityLevel");
        }

        /// <summary>P2（按钮布尔）的方法体——D1 的材料 / DLC / 建造边界也要在这段文本里可见。</summary>
        private static string P2Body()
        {
            return SliceBlock(Canvas(ReadSource("src", PatchesFile)), "static void Postfix(InventoryGui __instance, Player player)");
        }

        /// <summary>
        /// 取「紧挨某个类声明之前的 Harmony 特性块」（从最后一个 `[HarmonyPatch(` 到类声明）。
        /// <para>用于验证「这个类到底打的是哪个方法」——特性在类体外，`SliceBlock` 的类体取不到它。</para>
        /// </summary>
        private static string AttributesBefore(string canvas, string classAnchor)
        {
            int classAt = canvas.IndexOf(classAnchor, StringComparison.Ordinal);
            Assert.True(classAt > 0, "找不到类声明：" + classAnchor);
            int attrAt = canvas.LastIndexOf("[HarmonyPatch(", classAt, StringComparison.Ordinal);
            Assert.True(attrAt >= 0, "类声明前没有 HarmonyPatch 特性：" + classAnchor);
            return canvas.Substring(attrAt, classAt - attrAt);
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
        }
    }
}
