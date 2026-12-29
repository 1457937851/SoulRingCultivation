using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 制作系统波 D · S1（共享骨架）——「制作工坊」的纯规则与能力账本。
    // 零 Unity / 零 IO / 零 ZDO / 零 RPC / 零存档 ⇒ 全部可离线 xUnit 钉住（tests 只引用 Core）。
    //
    // 背景（d-wave-spec §0.3 裁决，三件套里的 ①）：
    //   W16 天工锤 7 条制作系技能（D1-D7）需要「开关期内一直生效」的宿主能力，而既有
    //   `set_cooldown_or_flag` 旗标是**一次性消费**（SkillPrimitiveRunner.TryConsumeFlag 读完即 map.Remove），
    //   承载不了持续态。本波新增 `special_handler = craft_workshop`（第 10 个真实钩子），能力状态**挂在开关态上**
    //   —— `SkillToggleRuntime.IsActive`（开关账本）已经把「手动关 / 魂力耗尽 / 死亡 / 换魂 / 退世界 /
    //   定义卸载」六条失效路径做完（G45 / 批 3）⇒ 本波白拿六条清理，不另写一份消耗账（这是本波最大的复用点）。
    //
    // 三件套分工：
    //   ① 本文件 = 能力枚举 + 旗标→能力单源映射 + cfg 值域钳制 + 能力账本（纯规则，可离线测）；
    //   ② src/CraftWorkshopRuntime.cs = 宿主薄壳（Player → instanceID / cfg 读值 / 表现 / 人话提示）；
    //   ③ src/CraftWorkshopPatches.cs = 补丁族骨架（P1-P13 由后续片落地，本片刻意为零）。
    //
    // 公式的落地进度（一片一公式，与宿主补丁**同片**交付，避免「公式先落地、补丁还没来」的中间态
    // 被误当成已实装）：
    //   ✅ S2：D1 `CanCraftWithoutStation`（无台制作的唯一真值表，宿主 P1/P2 只递事实）；
    //   ✅ S3：D2 `IsDurabilityEligible` + 标记读写三点（宿主 P3/P4/P5）；D3 `ResolveCraftAmount` + `CraftDiscountAllowsAny`（宿主 P6/P7/P8，唯一算术点 = GetAmount）；
    //   ✅ S4：D4 `InstantCraftScale` + 四字段清单 `CraftDurationFieldNames`（宿主 P9 按清单逐个置零）；
    //         D5 `EffectiveMaxQuality` / `StationLevelAllows` / `ToUpgradeBonus`（宿主 P10/P11/P12）；
    //   ✅ S5′：D6 `EffectiveQuality` / `IsSelfGearActive`（宿主 P13 五个 getter 最高品质结算）。
    // ============================================================================================

    /// <summary>
    /// 制作工坊的六种能力（规格 §0.4 单源表）。
    /// <para>前四项归新增钩子 `craft_workshop`（D1 / D4 / D5 / D6）；后两项归既有 `valheim_world_hook`
    /// 的 `HandleW16`（D2 耐久倍率 / D3 制作省材系数），**不得**由 `craft_workshop` 登记
    /// （判据单源 <see cref="CraftAutomationRules.IsCraftWorkshopFeature"/>，lint 与宿主同读一份）。</para>
    /// </summary>
    public enum CraftFeature
    {
        /// <summary>哨兵：未声明 / 不认识的旗标。永不生效。</summary>
        None = 0,
        /// <summary>D1 无台制作：免工作台造新物件（不放宽材料 / DLC / 升级 / 建造门槛）。</summary>
        NoStation,
        /// <summary>D4 夺天巧技：制作瞬间完成。</summary>
        InstantCraft,
        /// <summary>D5 超限锻造：装备升级上限 +X（值 = cfg「天工锤升级上限」，钳 0..3）。</summary>
        UpgradeCap,
        /// <summary>D6 匠神附体：穿自制装备按最高级结算（只在本机结算，联机观感分歧已登记）。</summary>
        SelfGearMax,
        /// <summary>D2 天工造物：制造物耐久倍率（值 = cfg「天工锤耐久倍率」，钳 1..3）。归世界钩子族。</summary>
        DurabilityX2,
        /// <summary>D3 省材建造：制作材料折算系数（值 = cfg「天工锤制作省材系数」，钳 0.1..1）。归世界钩子族。</summary>
        CraftCostScale
    }

    /// <summary>
    /// 制作工坊纯规则（零 Unity）。宿主与 lint 只许读这里的常量/映射，禁各写一份 case 表。
    /// </summary>
    public static class CraftAutomationRules
    {
        // ---------------- 旗标线名（数据侧 `set_cooldown_or_flag.params.flag` 逐字书写） ----------------
        // 七个 `dd_pending_w16_*` 占位旗标在本波退役改名（规格 §0.4 / §8）；旗标是自由文本，
        // 改名字不破旧端解析（旧端只是不认识、不消费），所以这里没有「换包边界」。
        public const string FlagNoStation = "w16_no_bench";
        public const string FlagInstantCraft = "w16_instant_craft";
        public const string FlagUpgradeCap = "w16_upgrade_cap";
        public const string FlagSelfGearMax = "w16_selfgear_max";
        /// <summary>D2 耐久倍率：由 <c>WorldHookRuntime.HandleW16</c> 消费（`valheim_world_hook` 族）。</summary>
        public const string FlagDurabilityX2 = "w16_durability_x2";
        /// <summary>D3 制作省材：由 <c>WorldHookRuntime.HandleW16</c> 消费（`valheim_world_hook` 族）。</summary>
        public const string FlagCraftCostScale = "w16_craft_discount";

        /// <summary>`craft_workshop` 钩子负责登记的四条旗标（顺序 = 枚举顺序，供 lint/文档稳定引用）。</summary>
        public static readonly IReadOnlyList<string> CraftWorkshopFlagNames = new[]
        {
            FlagNoStation, FlagInstantCraft, FlagUpgradeCap, FlagSelfGearMax
        };

        /// <summary>归既有世界钩子族（`valheim_world_hook`）的两条旗标：写在 `craft_workshop` 上不会被本钩子消费。</summary>
        public static readonly IReadOnlyList<string> WorldHookFlagNames = new[]
        {
            FlagDurabilityX2, FlagCraftCostScale
        };

        /// <summary>`craft_workshop` 负责登记的四种能力。</summary>
        public static readonly IReadOnlyList<CraftFeature> CraftWorkshopFeatures = new[]
        {
            CraftFeature.NoStation, CraftFeature.InstantCraft, CraftFeature.UpgradeCap, CraftFeature.SelfGearMax
        };

        // ---------------- cfg 值域（单源：cfg 绑定、钳制、lint 文案同读这几对常量） ----------------
        /// <summary>D5 升级上限加成的默认值（A6 拍板：固定 +1，不随等级/环数成长）。</summary>
        public const int DefaultUpgradeBonus = 1;
        public const int MinUpgradeBonus = 0;
        public const int MaxUpgradeBonus = 3;

        /// <summary>D2 耐久倍率的默认值（A5 拍板：2×、永久——造出来那一刻决定）。</summary>
        public const float DefaultDurabilityMultiplier = 2f;
        public const float MinDurabilityMultiplier = 1f;
        public const float MaxDurabilityMultiplier = 3f;

        /// <summary>D3 制作省材系数的默认值（A4 拍板：金属也减半）。</summary>
        public const float DefaultCostScale = 0.5f;
        public const float MinCostScale = 0.1f;
        public const float MaxCostScale = 1f;

        /// <summary>
        /// 旗标 → 能力（**唯一**映射口；宿主登记、lint 判据、探针展示全部读它）。
        /// 大小写敏感 + 去首尾空白（与 `set_cooldown_or_flag` 的旗标原文同口径：旗标是自由文本，
        /// 词表外的旗标照样放行，只是不映射到任何能力）。
        /// </summary>
        public static bool TryParseFlag(string flag, out CraftFeature feature)
        {
            feature = CraftFeature.None;
            if (string.IsNullOrEmpty(flag)) return false;
            string key = flag.Trim();
            if (key.Length == 0) return false;

            switch (key)
            {
                case FlagNoStation: feature = CraftFeature.NoStation; return true;
                case FlagInstantCraft: feature = CraftFeature.InstantCraft; return true;
                case FlagUpgradeCap: feature = CraftFeature.UpgradeCap; return true;
                case FlagSelfGearMax: feature = CraftFeature.SelfGearMax; return true;
                case FlagDurabilityX2: feature = CraftFeature.DurabilityX2; return true;
                case FlagCraftCostScale: feature = CraftFeature.CraftCostScale; return true;
                default: return false;
            }
        }

        /// <summary>
        /// 该能力是否归 `craft_workshop` 钩子登记（false = 归 `valheim_world_hook` 的 `HandleW16`）。
        /// 单源判据：宿主登记时据此跳过世界钩子族的两条，lint 据此对「挂错族」出黄。
        /// </summary>
        public static bool IsCraftWorkshopFeature(CraftFeature feature)
        {
            switch (feature)
            {
                case CraftFeature.NoStation:
                case CraftFeature.InstantCraft:
                case CraftFeature.UpgradeCap:
                case CraftFeature.SelfGearMax:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>能力 → 旗标线名（日志/提示/探针展示用；未知值回空串，不抛）。</summary>
        public static string FlagOf(CraftFeature feature)
        {
            switch (feature)
            {
                case CraftFeature.NoStation: return FlagNoStation;
                case CraftFeature.InstantCraft: return FlagInstantCraft;
                case CraftFeature.UpgradeCap: return FlagUpgradeCap;
                case CraftFeature.SelfGearMax: return FlagSelfGearMax;
                case CraftFeature.DurabilityX2: return FlagDurabilityX2;
                case CraftFeature.CraftCostScale: return FlagCraftCostScale;
                default: return "";
            }
        }

        /// <summary>能力 → 人话名（施放提示用；与 <see cref="SkillForgeFieldLabels"/> 的字段标签同口径，不改 wire 值）。</summary>
        public static string DisplayNameOf(CraftFeature feature)
        {
            switch (feature)
            {
                case CraftFeature.NoStation: return "无台制作";
                case CraftFeature.InstantCraft: return "夺天巧技";
                case CraftFeature.UpgradeCap: return "超限锻造";
                case CraftFeature.SelfGearMax: return "匠神附体";
                case CraftFeature.DurabilityX2: return "天工造物";
                case CraftFeature.CraftCostScale: return "省材建造";
                default: return "";
            }
        }

        // ---------------- cfg 值钳制（脏配置不抛：NaN/越界一律落回默认，方向保守） ----------------

        /// <summary>升级上限加成钳制：非数/越界 → 默认 1；范围 0..3（<see cref="MinUpgradeBonus"/>..<see cref="MaxUpgradeBonus"/>）。</summary>
        public static int ClampUpgradeBonus(int value)
        {
            if (value < MinUpgradeBonus) return MinUpgradeBonus;
            if (value > MaxUpgradeBonus) return MaxUpgradeBonus;
            return value;
        }

        /// <summary>耐久倍率钳制：NaN/Inf/越界 → 默认 2；范围 1..3（绝不小于 1 ⇒ 永不削弱既有装备）。</summary>
        public static float ClampDurabilityMultiplier(float value)
        {
            if (!SkillToggleRules.Finite(value)) return DefaultDurabilityMultiplier;
            if (value < MinDurabilityMultiplier) return MinDurabilityMultiplier;
            if (value > MaxDurabilityMultiplier) return MaxDurabilityMultiplier;
            return value;
        }

        /// <summary>制作省材系数钳制：NaN/Inf/越界 → 默认 0.5；范围 0.1..1（1 = 原价，绝不加价）。</summary>
        public static float ClampCostScale(float value)
        {
            if (!SkillToggleRules.Finite(value)) return DefaultCostScale;
            if (value < MinCostScale) return MinCostScale;
            if (value > MaxCostScale) return MaxCostScale;
            return value;
        }

        // ============================================================================================
        // D 波 · S2：D1 无台制作的**唯一**真值表（规格 §1.3-1 / §0.7 裁决 A1）
        //   宿主 P1（`Player.RequiredCraftingStation` Prefix）只把四个事实递进来，自己**不写**第二份判断；
        //   P2（`InventoryGui.UpdateRecipe` Postfix）复用同一份判断再翻一个布尔。
        //   ⚠ 本判定**没有任何材料参数**：材料门槛在 `Player.HaveRequirements` 内、排在站点判定**之后**单独执行，
        //     本函数既无法也不得表达「材料够不够」⇒「不放宽材料」是**签名层面**的机械事实（锁 L16 咬这一口）。
        //   ⚠ 同理没有 DLC 放行参数：`dlcInstalled` 是「装没装」的**事实**，不是「放不放」的开关；
        //     `DLCMan` 不可用时调用方必须递 false（保守拦），本函数对 false 一律拒绝（G4）。
        // ============================================================================================

        /// <summary>D1 只放行「造新物件」的品质档：`qualityLevel &lt;= 1`（&gt;= 2 = 升级，升级永远要站，G6）。</summary>
        public const int NoStationMaxQualityLevel = 1;

        /// <summary>
        /// D1 无台制作：这一条配方现在能不能**不看工作台**造出来（G1/G2 放行，G3/G4/G5/G6 一律拒绝）。
        /// <para><b>为什么 P1 的判据必须落在这里而不是补丁体内</b>：`Player.RequiredCraftingStation` 是**全局**站点判定，
        /// 原版至少三条路径（`GetAvailableRecipes` / `HaveRequirements(Recipe,...)` / 升级路径）都会过它；
        /// 判据散在补丁里就等于给「过宽」留了后门。补丁只允许拆包递事实。</para>
        /// <para><b>与规格 §1.3 的一处「更窄」落地（已知偏差，已在施工报告登记）</b>：规格原文把
        /// <paramref name="requiresStation"/> 定为「只作日志维」；但实读原版还有第三条分支——
        /// <c>else if (m_currentStation != null &amp;&amp; !m_currentStation.m_showBasicRecipies) return false;</c>
        /// （站在锻造台时**隐藏**通用配方）。若无条件放行，D1 会顺带把这条分支也改掉（专用站突然多出通用配方），
        /// 那不是「免工作台造新物件」的语义。故这里把 <paramref name="requiresStation"/> 当作「有没有门槛要绕」的
        /// 前置条件：没有站门槛 ⇒ 不接管 ⇒ 逐字节回原版（对无站场景与原版结果**完全等价**，G1-G7 一项不少）。</para>
        /// </summary>
        /// <param name="featureOn">该玩家此刻是否开着 D1 开关（<c>craft_workshop</c> 账本 NoStation 为真）。</param>
        /// <param name="qualityLevel">原版传进来的品质档：造新物件 = 1，升级 = 物品当前品质 + 1。</param>
        /// <param name="requiresStation">该配方在该品质档下是否真的要站（<c>Recipe.GetRequiredStation(qualityLevel) != null</c>）。</param>
        /// <param name="dlcInstalled">配方所需 DLC 是否已安装；<c>DLCMan</c> 不可用时调用方必须递 false。</param>
        /// <param name="recipeKnown">该玩家是否已学会这条配方（<c>Player.IsRecipeKnown</c>）。</param>
        public static bool CanCraftWithoutStation(bool featureOn, int qualityLevel, bool requiresStation, bool dlcInstalled, bool recipeKnown)
        {
            // 顺序 = 从「最不该放行」到「最该放行」；任一条不成立都交还原版（Prefix 直接 return true，零改动）。
            if (!recipeKnown) return false;                       // 没学会：原版列表里本来就不该有它
            if (!dlcInstalled) return false;                      // G4：DLC 门槛不放宽（不可用时按未安装保守拦）
            if (!featureOn) return false;                         // G5：开关关 = 逐字节原版
            if (qualityLevel > NoStationMaxQualityLevel) return false; // G6：升级（>=2）仍需站
            if (!requiresStation) return false;                   // 没有站门槛 ⇒ 没有可放行的东西（见上方偏差说明）
            return true;
        }

        // ============================================================================================
        // D 波 · S3：D2 天工造物（制造物耐久倍率）——逐件标记通道 + 唯一判据
        //   通道 = `ItemDrop.ItemData.m_customData`（随物品存档 / 物品 ZDO 走；零新 ZDO 键、零 RPC、零新定义键）。
        //   标记只在**制作作用域**内写入（宿主 P4），值 = 造出来那一刻的 cfg 倍率 ⇒ 关掉开关后仍保持（A5：2×、永久）。
        //   读端唯一 = 宿主 P5（`GetMaxDurability(int)` Postfix）；脏值一律按「不放大」处理（解析失败 = 1×）。
        // ============================================================================================

        /// <summary>D2 逐件标记键（`m_customData`）。写端 P4 / 读端 P5 都只引用本常量，**禁再写字面量**（锁 L20）。</summary>
        public const string DurabilityMarkerKey = "dd_dur_x2";

        /// <summary>
        /// D2「这件东西该不该带耐久倍率」的唯一判据：**有耐久语义 + 耐久上限为正**。
        /// <para>食物 / 材料 / 装饰的 `m_useDurability` 为 false（或上限 0）⇒ 天然排除，绝不写标记（G2）。</para>
        /// <para>这条判据同时挡住 `Inventory.AddItem` 的其它调用面（拾取 / 升级破碎返还 / 管理员造物）里
        /// 那些本来就没耐久的物品，是「只标制作成品」的第二道门（第一道 = 制作作用域）。</para>
        /// </summary>
        public static bool IsDurabilityEligible(bool useDurability, float sharedMaxDurability)
        {
            if (!useDurability) return false;
            if (!SkillToggleRules.Finite(sharedMaxDurability)) return false;
            return sharedMaxDurability > 0f;
        }

        /// <summary>D2 标记值的书写形态（不随系统语言变：小数点是 `.`，与 `m_customData` 的其它数值键同口径）。</summary>
        public static string FormatDurabilityMarker(float multiplier)
        {
            return ClampDurabilityMultiplier(multiplier).ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// D2 标记值解析：解析失败 / 非有限值 ⇒ false（读端按 1× = 不放大，规格 §2.8 R1「宁可不翻倍，绝不放大」）。
        /// 解析成功但越界 ⇒ 钳到 [1,3]（<see cref="ClampDurabilityMultiplier"/>），脏配置不会把耐久放大到无穷。
        /// </summary>
        public static bool TryParseDurabilityMarker(string raw, out float multiplier)
        {
            multiplier = 1f;
            if (string.IsNullOrEmpty(raw)) return false;
            float parsed;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return false;
            if (!SkillToggleRules.Finite(parsed)) return false;
            multiplier = ClampDurabilityMultiplier(parsed);
            return true;
        }

        /// <summary>D2 读端便捷形态：没有键 / 键值为垃圾 ⇒ false（调用方按中性 1× 处理）。</summary>
        public static bool TryReadDurabilityMarker(Dictionary<string, string> customData, out float multiplier)
        {
            multiplier = 1f;
            if (customData == null) return false;
            string raw;
            if (!customData.TryGetValue(DurabilityMarkerKey, out raw)) return false;
            return TryParseDurabilityMarker(raw, out multiplier);
        }

        // ============================================================================================
        // D 波 · S3：D3 省材建造（制作侧材料折算）——唯一算术点 = `Piece.Requirement.GetAmount(int)`
        //   为什么是 GetAmount：原版「材料格显示（SetupRequirementList）/ 按钮门槛（HaveRequirements）/
        //   实扣（ConsumeResources）」三条路全部经它算数 ⇒ 改一处，显示 = 判定 = 实扣（规格 §3.1 / §3.3）。
        //   ⚠ 与建造侧的 `W16BuildAccounting.IsWoodOrStoneMaterial` 是**两张表**：本表允许任意材料（A4 拍板：
        //     金属也减半），建造侧白名单与铁律一个字都不动。禁在 Core 里调用建造侧谓词（锁 L23 咬这一口）。
        // ============================================================================================

        /// <summary>
        /// D3 材料白名单：**任意材料**（A4 拍板：金属减半是技能卖点）。空 / 空白名 = 认不出材料 ⇒ 不折（保守）。
        /// <para>刻意与建造侧的 `IsWoodOrStoneMaterial` 分开：两张表若合并，铁律「建造不折金属」会被顺手破坏。</para>
        /// </summary>
        public static bool CraftDiscountAllowsAny(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName);
        }

        /// <summary>
        /// D3 唯一算术：某条材料在**制作作用域**内的实际数量。
        /// <para>恒等条件（原样返回）：原值为 0（这条需求不参与）/ 不在制作作用域 / 正在 upgrader 站
        /// （G4：那条路径是原版 RNG 升级与破碎，不参与）/ 材料名认不出。</para>
        /// <para>折算公式 = <c>Max(1, Floor(原值 × 系数))</c>：下限 1 ⇒ 永不出现「零材料白嫖」（G7）；
        /// 系数走 <see cref="ClampCostScale"/>（1 = 原价，绝不加价）。</para>
        /// </summary>
        public static int ResolveCraftAmount(string prefabName, int originalAmount, float craftScale, bool inCraftScope, bool isUpgraderStation)
        {
            if (originalAmount <= 0) return 0;                       // 0 = 这条需求不参与（绝不抬成 1）
            if (!inCraftScope) return originalAmount;                 // 建造 / 其它界面：逐字节原版
            if (isUpgraderStation) return originalAmount;             // G4
            if (!CraftDiscountAllowsAny(prefabName)) return originalAmount;

            float scale = ClampCostScale(craftScale);
            int scaled = (int)Math.Floor(originalAmount * (double)scale);
            return scaled < 1 ? 1 : scaled;                           // G7：下限 1
        }

        // ============================================================================================
        // D 波 · S4：D4 夺天巧技（制作瞬间完成）—— 四个时长字段的**唯一**口径
        //   实读事实（`E:/tools/dd-reflect-dwave/InventoryGui.cs`，内容锚 `float num6 = flag ?`）：
        //   四个公有字段 `m_craftDuration` / `m_multiCraftDuration` / `m_upgraderDuration` /
        //   `m_upgraderDurationPerLevel` 在全类**只被 `UpdateRecipe(Player,float)` 尾段的那一处表达式读**
        //   ⇒ 一处瞬态置零就能覆盖「普通制作 / 多造 / upgrader 升级」三条时长路径（G1/G2/G3）。
        //   ⚠ 规格 §4.1/§4.3 把这一处写成 `UpdateCraftingPanel`，与源码不符（`UpdateCraftingPanel` 内
        //     没有任何时长表达式，它只重排页签 + 重建配方列表）；按**内容锚**落地在 `UpdateRecipe`，
        //     偏差已登记在 `dwave-s4-build-report.md` §3.1。
        // ============================================================================================

        /// <summary>
        /// D4 时长缩放系数的**唯一**判据：开关开 ⇒ 0（瞬时完成），开关关 ⇒ 1（逐字节原版）。
        /// <para>禁在宿主里散写 `= 0f`：D4-1 变异（去掉判据直接置零）正是靠「所有置零都经本函数」被抓住。</para>
        /// </summary>
        public static float InstantCraftScale(bool featureOn)
        {
            return featureOn ? 0f : 1f;
        }

        /// <summary>
        /// D4 要缩放的四个时长字段名（**单源清单**）。宿主 P9 按这张表用反射逐字段读写 ⇒
        /// 「漏一个字段」在结构上不可能发生（少一条 = 某一路制作仍然有进度条：漏 perLevel 则升级仍要 8+num 秒）。
        /// </summary>
        public static readonly IReadOnlyList<string> CraftDurationFieldNames = new[]
        {
            "m_craftDuration", "m_multiCraftDuration", "m_upgraderDuration", "m_upgraderDurationPerLevel"
        };

        /// <summary>
        /// D4 唯一的「整组时长缩放」纯函数（宿主把四个字段的值读进数组 → 调它 → 写回）。
        /// <para>非有限系数一律按 1（恒等）—— 脏配置绝不把制作变成瞬时；负系数钳 0（与 0 同义）。</para>
        /// <para>空数组 / null 直接返回（不抛：这个函数在每帧的 UI 热路径上）。</para>
        /// </summary>
        public static void ApplyCraftDurationScale(float[] durations, float scale)
        {
            if (durations == null) return;
            float factor = SkillToggleRules.Finite(scale) ? (scale < 0f ? 0f : scale) : 1f;
            for (int i = 0; i < durations.Length; i++) durations[i] = durations[i] * factor;
        }

        // ============================================================================================
        // D 波 · S4：D5 超限锻造（升级上限 +X）—— 品质上限与站等级的两个纯公式
        //   为什么 D5 必须同时放宽站等级（规格 §5.1）：`Recipe.GetRequiredStationLevel(q) = Max(1,m_minStationLevel)+(q-1)`，
        //   而 `CraftingStation.GetLevel() = 1 + 扩展数`（实践上限约 5）⇒ 光抬 `m_maxQuality` 到 5/6，
        //   品质 5 要站 5、品质 6 要站 6，玩家仍然升不上去（G2 就是这一条）。
        //   A6 拍板：加成固定读 cfg（默认 +1，钳 0..3），不随等级/环数成长。
        // ============================================================================================

        /// <summary>D5 只在**升级**（品质档 &gt;= 2）时生效：造新物件的品质仍从 1 起（G6，宿主 P11/P12 共用本常量）。</summary>
        public const int MinUpgradeQualityLevel = 2;

        /// <summary>
        /// D5 有效品质上限 = <c>Max(1, sharedMax + Clamp(bonus, 0, 3))</c>（规格 §5.3-1）。
        /// <para>下限 1 是原版合法值域（`m_maxQuality` 默认 1，没有品质 0 的物品）；上限钳 +3 防脏配置把
        /// 共享 prefab 抬到天上（抬到 6 已经够用：品质 6 需要站 6，而站等级是另一条公式的事）。</para>
        /// </summary>
        public static int EffectiveMaxQuality(int sharedMax, int bonus)
        {
            int value = sharedMax + ClampUpgradeBonus(bonus);
            return value < 1 ? 1 : value;
        }

        /// <summary>
        /// D5 站等级放宽：<c>stationLevel &gt;= Max(1, requiredLevel - bonus)</c>（规格 §5.3-1，G2）。
        /// <para>bonus = 0 时与原版逐字节同构（`stationLevel &gt;= Max(1, requiredLevel)` 就是原版比较）⇒ G4 的
        /// 「开关关 = 原版」不靠宿主的 if，而是靠这条公式本身恒等。</para>
        /// </summary>
        public static bool StationLevelAllows(int stationLevel, int requiredLevel, int bonus)
        {
            int relaxed = requiredLevel - ClampUpgradeBonus(bonus);
            if (relaxed < 1) relaxed = 1;
            return stationLevel >= relaxed;
        }

        /// <summary>
        /// 账本里的 float 数值 → D5 加成整数（四舍五入后钳 0..3）。
        /// <para>数值来自 `ResolveFeatureValue(UpgradeCap, ...)`（已经是钳过的整数），这里只是把 float 通道收敛成 int，
        /// 防有人把 2.999f 之类的脏值塞进账本后在补丁里被 `(int)` 截成 2。</para>
        /// </summary>
        public static int ToUpgradeBonus(float value)
        {
            if (!SkillToggleRules.Finite(value)) return 0;
            return ClampUpgradeBonus((int)Math.Round(value, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// 能力 → 生效数值（单源：宿主只把 cfg 原始值原样递进来，钳制与「哪个键驱动哪个能力」都在这里）。
        /// 无参能力（NoStation / InstantCraft / SelfGearMax）恒 1；未知能力恒 0。
        /// </summary>
        public static float ResolveFeatureValue(CraftFeature feature, int upgradeBonusCfg, float durabilityCfg, float costScaleCfg)
        {
            switch (feature)
            {
                case CraftFeature.NoStation:
                case CraftFeature.InstantCraft:
                case CraftFeature.SelfGearMax:
                    return 1f;
                case CraftFeature.UpgradeCap:
                    return ClampUpgradeBonus(upgradeBonusCfg);
                case CraftFeature.DurabilityX2:
                    return ClampDurabilityMultiplier(durabilityCfg);
                case CraftFeature.CraftCostScale:
                    return ClampCostScale(costScaleCfg);
                default:
                    return 0f;
            }
        }

        // ============================================================================================
        // D 波 · S5′：D6 匠神附体（穿自制装备按最高级结算）—— 两个纯公式
        //   为什么绝不能写 `m_quality`：它进存档（`Save` 位 4 + `WriteUShort`）⇒ 开关期内赶上存盘就把
        //   「临时最高级」永久写进玩家档，且脱下无法复原（G6）。所以本能力的唯一形态是「在五个无参
        //   getter 上以最高品质**重调带参重载**」，物品字段一个都不碰（宿主 P13；零存档写入）。
        //   A9 叠加口径（规格 §11）：D5 的升级上限只是**瞬态**抬 `m_maxQuality`（制作窗口内），不持久；
        //   本公式直接读传入的 `sharedMax`（宿主递的是共享 prefab 的**当前**值，战斗中即原始值），
        //   **不再加任何 bonus** ⇒ D5×D6 不叠乘、也不互相依赖。
        // ============================================================================================

        /// <summary>
        /// D6 有效结算品质 = 开关生效时 <c>Max(itemQuality, Max(1, sharedMax))</c>，否则原样（只抬不降）。
        /// <para>下限 <c>Max(1, sharedMax)</c> 是原版合法值域（`m_maxQuality` 默认 1，没有品质 0 的物品）；
        /// G5：已满级（itemQuality &gt;= sharedMax）⇒ 数值不变；G3：开关/穿戴任一不成立 ⇒ 恒等。</para>
        /// </summary>
        public static int EffectiveQuality(int itemQuality, int sharedMax, bool selfGearActive)
        {
            if (!selfGearActive) return itemQuality;
            int floor = sharedMax < 1 ? 1 : sharedMax;
            return itemQuality > floor ? itemQuality : floor;
        }

        /// <summary>
        /// D6 判据：开关开 + 已装备 + 制作者是本人（G4 别人造/掉落不生效）。
        /// <para><b>两个 0 都拒</b>：<c>crafterId == 0</c> 的掉落/任务物没有制作者；<c>myId == 0</c> 说明
        /// 玩家身份还没就绪（防把「两个未知」误判成相等）。</para>
        /// </summary>
        public static bool IsSelfGearActive(bool equipped, long crafterId, long myId, bool featureOn)
        {
            return featureOn && equipped && crafterId != 0 && crafterId == myId && myId != 0;
        }
    }

    /// <summary>
    /// 制作工坊能力账本：(玩家 instance id, <see cref="CraftFeature"/>) → (技能 id, 数值)。
    /// <para><b>活性判据 = 开关态</b>（片 4c-3 起 = 双源门面的「开着」：v3 真 toggle 账本 ∨ v4 域活性账本）：
    /// 条目「在账」不等于「生效」——<see cref="IsOn"/> 每次都要 <see cref="SkillToggleRuntime.IsActive"/> 为真
    /// 才放行。于是关开关/关域/到期/魂力耗尽/死亡/换魂/退世界/定义卸载八条失效路径全部由账本白送，
    /// 本类不另写一份消耗账（片 4c-3 尘拍 §6① 甲案：flag 保留 + 活性读域存续 + 关域清 flag）。</para>
    /// <para>键用 instance id（与 <see cref="SkillToggleRuntime"/>、赋能账本、远端状态表同一口径）⇒ 远端玩家
    /// 的制作完全不受我的开关影响（规格 §0.6 联机口径）。</para>
    /// <para><b>零存档</b>：纯内存，退世界清场（<see cref="ClearAll"/>）。容量三闸与开关账本同形
    /// （宁可不生效也不悄悄淘汰活跃态）：每玩家 8 / 全表 128 / 陈旧 600s。</para>
    /// </summary>
    public static class CraftWorkshopLedger
    {
        /// <summary>单玩家在册条目上限（现实最多 6 种能力；防脏 instance id 撑爆）。</summary>
        public const int MaxFeaturesPerOwner = 8;

        /// <summary>全表硬上限（一条约 60B ⇒ 满表约 8KB，可忽略）。</summary>
        public const int MaxEntries = 128;

        /// <summary>陈旧判定（秒）：距上次被写入/读到的时长超过此值可在超帽时回收。</summary>
        public const float MaxIdleSeconds = 600f;

        private sealed class Entry
        {
            public string SkillId = "";
            public float Value;
            public float LastSeenAt;
        }

        private readonly struct Key : IEquatable<Key>
        {
            public readonly int Owner;
            public readonly CraftFeature Feature;

            public Key(int owner, CraftFeature feature)
            {
                Owner = owner;
                Feature = feature;
            }

            public bool Equals(Key other)
            {
                return Owner == other.Owner && Feature == other.Feature;
            }

            public override bool Equals(object obj)
            {
                return obj is Key && Equals((Key)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (Owner * 397) ^ (int)Feature;
                }
            }
        }

        private static readonly Dictionary<Key, Entry> s_entries = new Dictionary<Key, Entry>();

        /// <summary>在册条目总数（审计/测试；含尚未回收的陈旧条目）。</summary>
        public static int Count { get { return s_entries.Count; } }

        /// <summary>该玩家在册条目数（容量闸判据；测试用）。</summary>
        public static int CountForOwner(int ownerId)
        {
            int n = 0;
            foreach (KeyValuePair<Key, Entry> kv in s_entries)
            {
                if (kv.Key.Owner == ownerId) n++;
            }
            return n;
        }

        /// <summary>
        /// 唯一写点：登记（或刷新）一条能力。返回 false 的情形（都不写任何旧态）：
        /// 能力为哨兵 / 技能 id 为空 / 时钟脏 / 单玩家超帽 / 全表超帽（先回收陈旧再拒）。
        /// </summary>
        public static bool Register(int ownerId, CraftFeature feature, string skillId, float value, float now)
        {
            if (feature == CraftFeature.None) return false;
            if (string.IsNullOrEmpty(skillId)) return false;
            if (!SkillToggleRules.Finite(now)) return false;

            var key = new Key(ownerId, feature);
            if (!s_entries.ContainsKey(key))
            {
                PruneOwner(ownerId, now);
                if (CountForOwner(ownerId) >= MaxFeaturesPerOwner) return false;
                if (s_entries.Count >= MaxEntries)
                {
                    PruneIdle(now);
                    if (s_entries.Count >= MaxEntries) return false;
                }
            }

            s_entries[key] = new Entry
            {
                SkillId = skillId,
                Value = SkillToggleRules.Finite(value) ? value : 0f,
                LastSeenAt = now,
            };
            return true;
        }

        /// <summary>
        /// 能力是否**正在生效**：账本有条目 **且** 该条目对应的技能仍挂在开关账本上
        /// （六条失效路径全部表现为 `SkillToggleRuntime.IsActive` 转假）。
        /// </summary>
        public static bool IsOn(int ownerId, CraftFeature feature, float now)
        {
            float value;
            string skillId;
            return TryGet(ownerId, feature, now, out value, out skillId);
        }

        /// <summary>
        /// 读能力数值（<see cref="IsOn"/> 的完整形态）。不在账 / 开关已失效 ⇒ false 且 value=0。
        /// 读侧只刷新 LastSeenAt（陈旧回收只看「还在被读的」条目），不改任何判定结果。
        /// </summary>
        public static bool TryGet(int ownerId, CraftFeature feature, float now, out float value, out string skillId)
        {
            value = 0f;
            skillId = "";
            if (feature == CraftFeature.None) return false;

            Entry entry;
            if (!s_entries.TryGetValue(new Key(ownerId, feature), out entry) || entry == null) return false;
            if (!SkillToggleRuntime.IsActive(ownerId, entry.SkillId)) return false;

            if (SkillToggleRules.Finite(now)) entry.LastSeenAt = now;
            value = entry.Value;
            skillId = entry.SkillId;
            return true;
        }

        /// <summary>
        /// 该玩家的陈旧条目回收（超过 <see cref="MaxIdleSeconds"/> 未被读写 ⇒ 移除）。返回条数。
        /// <para>同一能力被两条技能登记时**后登记者生效**（键只按能力分；最后施放的那条技能管着活性），
        /// 这是刻意的：玩家「刚开的那个开关」才是他此刻的意图，不叠乘（规格 §0.4 单源表的落地形态）。</para>
        /// </summary>
        public static int PruneOwner(int ownerId, float now)
        {
            return Prune(ownerId, now, true);
        }

        /// <summary>全表陈旧回收（仅超帽时调用；返回条数）。</summary>
        public static int PruneIdle(float now)
        {
            return Prune(0, now, false);
        }

        private static int Prune(int ownerId, float now, bool ownerScoped)
        {
            if (!SkillToggleRules.Finite(now)) return 0;
            List<Key> stale = null;
            foreach (KeyValuePair<Key, Entry> kv in s_entries)
            {
                if (ownerScoped && kv.Key.Owner != ownerId) continue;
                if (now - kv.Value.LastSeenAt <= MaxIdleSeconds) continue;
                if (stale == null) stale = new List<Key>(4);
                stale.Add(kv.Key);
            }
            if (stale == null) return 0;
            for (int i = 0; i < stale.Count; i++) s_entries.Remove(stale[i]);
            return stale.Count;
        }

        /// <summary>清该玩家（换魂 / 单个玩家离场；返回条数）。</summary>
        public static int ClearOwner(int ownerId)
        {
            List<Key> keys = null;
            foreach (KeyValuePair<Key, Entry> kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (keys == null) keys = new List<Key>(4);
                keys.Add(kv.Key);
            }
            if (keys == null) return 0;
            for (int i = 0; i < keys.Count; i++) s_entries.Remove(keys[i]);
            return keys.Count;
        }

        /// <summary>
        /// 按技能逐条移除（片 4c-3 / C 级七审④）：域结束 / 钩子条目结束的清理链用**逐技口径**，
        /// 否则同玩家另一条工坊技能的能力会被误摘（<see cref="ClearOwner"/> 是换魂全清口径）。
        /// 键只按 owner+feature 分 ⇒ 这里按条目持有的 SkillId 扫描匹配。返回移除条数。
        /// </summary>
        public static int RemoveBySkill(int ownerId, string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return 0;
            List<Key> keys = null;
            foreach (KeyValuePair<Key, Entry> kv in s_entries)
            {
                if (kv.Key.Owner != ownerId) continue;
                if (!string.Equals(kv.Value.SkillId, skillId, StringComparison.Ordinal)) continue;
                if (keys == null) keys = new List<Key>(4);
                keys.Add(kv.Key);
            }
            if (keys == null) return 0;
            for (int i = 0; i < keys.Count; i++) s_entries.Remove(keys[i]);
            return keys.Count;
        }

        /// <summary>整表清空（退世界 / 定义库卸载；返回条数）。</summary>
        public static int ClearAll()
        {
            int n = s_entries.Count;
            s_entries.Clear();
            return n;
        }
    }
}
