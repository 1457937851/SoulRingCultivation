using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 第 56 武魂「灵肴鼎 (W22)」的双轨「魂肴」纯核心规则（零 Unity / BepInEx / Harmony / Jotunn 引用）：
    //   * 轨道 A（Meal，常规主食）：占用原版 3 格食物栏，数值随玩家等级与吸收魂环年份阶梯成长；
    //   * 轨道 B（Elixir，高阶特饮）：不占食物栏，瞬回生命/魂力或短效爆发，带独立冷却，
    //     且必须与原版蜜酒互斥（不许互相绕冷却、不许同名 SE 无限刷新叠层）。
    // 两条轨道共享同一套防刷铁律：单格堆叠上限 1、价值 0（禁卖）、禁拆解、允许丢地/存箱共享、
    // 带世界时间保质期，制造技冷却 20~30 秒并伴随较高魂力消耗。
    // 本文件只描述规则；物品 prefab / Harmony 补丁 / SE 注册属于宿主层（切片 B）。
    // ============================================================================================

    /// <summary>魂肴轨道：主食占用原版食物栏，特饮不占栏但带独立冷却。</summary>
    public enum SoulFoodTrack
    {
        /// <summary>常规魂肴主食（高血肉肠 / 高耐甜点 / 回魂抗性炖菜）：吃满原版 3 格食物栏。</summary>
        Meal,
        /// <summary>高阶特饮（瞬回特饮 / 爆发战饮）：不占食物栏，走消耗品路径。</summary>
        Elixir
    }

    /// <summary>
    /// 一条魂肴配方（`conjure_food` 可产出的品种）。
    /// 主食读 <see cref="BaseHp"/> 一族的食物栏数值；特饮读 <see cref="InstantHeal"/> 一族的瞬发数值，
    /// 两条轨道的字段互不混用（未使用的一侧全为 0）。
    /// </summary>
    public sealed class SoulFoodRecipe
    {
        public SoulFoodRecipe(
            string id,
            string displayName,
            SoulFoodTrack track,
            string prefab,
            float baseHp,
            float baseStamina,
            float baseEitrOrSpirit,
            float regenPerTick,
            float baseBurnTimeSeconds,
            float resistBonusPct,
            float shelfLifeSeconds,
            float conjureCooldownSeconds,
            float independentCooldownSeconds,
            float instantHeal,
            float instantSpirit,
            float burstDamagePct,
            float burstDurationSeconds)
        {
            Id = id;
            DisplayName = displayName;
            Track = track;
            Prefab = prefab;
            BaseHp = baseHp;
            BaseStamina = baseStamina;
            BaseEitrOrSpirit = baseEitrOrSpirit;
            RegenPerTick = regenPerTick;
            BaseBurnTimeSeconds = baseBurnTimeSeconds;
            ResistBonusPct = resistBonusPct;
            ShelfLifeSeconds = shelfLifeSeconds;
            ConjureCooldownSeconds = conjureCooldownSeconds;
            IndependentCooldownSeconds = independentCooldownSeconds;
            InstantHeal = instantHeal;
            InstantSpirit = instantSpirit;
            BurstDamagePct = burstDamagePct;
            BurstDurationSeconds = burstDurationSeconds;
        }

        /// <summary>配方键（`conjure_food` 的 `flag` 用它点名要搓哪一道）。</summary>
        public string Id { get; }

        /// <summary>中文显示名（进物品名 / 提示）。</summary>
        public string DisplayName { get; }

        /// <summary>轨道。</summary>
        public SoulFoodTrack Track { get; }

        /// <summary>物品 prefab 名（宿主 `ObjectDB.instance.GetItemPrefab` 直接取）。</summary>
        public string Prefab { get; }

        // ---- 轨道 A（食物栏数值，1 级/10 年的基础值；等级与年份会整体放大）----
        public float BaseHp { get; }
        public float BaseStamina { get; }
        public float BaseEitrOrSpirit { get; }
        public float RegenPerTick { get; }
        public float BaseBurnTimeSeconds { get; }
        /// <summary>附带抗性百分比（只有「回魂抗性炖菜」带，且不随等级/年份放大）。</summary>
        public float ResistBonusPct { get; }

        // ---- 防刷与共享 ----
        /// <summary>保质期（世界时间秒）：主食 1800s、特饮 900s。</summary>
        public float ShelfLifeSeconds { get; }
        /// <summary>制造技冷却（必须落在 20~30 秒）。</summary>
        public float ConjureCooldownSeconds { get; }
        /// <summary>饮品侧独立冷却（主食为 0 —— 主食由食物栏自身的保质时长约束）。</summary>
        public float IndependentCooldownSeconds { get; }

        // ---- 轨道 B（瞬发数值，1 级/10 年的基础值）----
        public float InstantHeal { get; }
        public float InstantSpirit { get; }
        /// <summary>爆发增益：攻击加成百分比（不随等级/年份放大，属平衡锚点）。</summary>
        public float BurstDamagePct { get; }
        /// <summary>爆发增益持续秒数。</summary>
        public float BurstDurationSeconds { get; }

        /// <summary>是否占用原版食物栏。</summary>
        public bool OccupiesFoodSlot { get { return Track == SoulFoodTrack.Meal; } }

        /// <summary>单格堆叠上限（恒为 1）。</summary>
        public int MaxStackSize { get { return SoulFoodRules.MaxStackSize; } }

        /// <summary>卖价（恒为 0，即禁卖）。</summary>
        public int SellValue { get { return SoulFoodRules.SellValue; } }

        /// <summary>是否可拆解（恒为 false，且不入任何配方材料位）。</summary>
        public bool CanDisassemble { get { return SoulFoodRules.CanDisassemble; } }

        /// <summary>是否允许丢地 / 存箱共享（恒为 true）。</summary>
        public bool AllowDropAndChestShare { get { return SoulFoodRules.AllowDropAndChestShare; } }
    }

    /// <summary>某一等级 / 魂环年份下的食物栏数值快照（特饮侧全部为 0，且不占食物栏）。</summary>
    public readonly struct SoulFoodStats
    {
        public SoulFoodStats(
            string recipeId,
            SoulFoodTrack track,
            float foodHp,
            float foodStamina,
            float foodEitrOrSpirit,
            float burnTimeSeconds,
            float regenPerTick,
            float resistBonusPct)
        {
            RecipeId = recipeId;
            Track = track;
            FoodHp = foodHp;
            FoodStamina = foodStamina;
            FoodEitrOrSpirit = foodEitrOrSpirit;
            BurnTimeSeconds = burnTimeSeconds;
            RegenPerTick = regenPerTick;
            ResistBonusPct = resistBonusPct;
        }

        public string RecipeId { get; }
        public SoulFoodTrack Track { get; }
        public float FoodHp { get; }
        public float FoodStamina { get; }
        public float FoodEitrOrSpirit { get; }
        public float BurnTimeSeconds { get; }
        public float RegenPerTick { get; }
        public float ResistBonusPct { get; }

        /// <summary>只有主食占食物栏；特饮一律 false。</summary>
        public bool OccupiesFoodSlot { get { return Track == SoulFoodTrack.Meal; } }
    }

    /// <summary>某一等级 / 魂环年份下的特饮数值快照（主食侧全部为 0，且不占食物栏）。</summary>
    public readonly struct SoulElixirStats
    {
        public SoulElixirStats(
            string recipeId,
            SoulFoodTrack track,
            float instantHeal,
            float instantSpirit,
            float burstDamagePct,
            float burstDurationSeconds,
            float independentCooldownSeconds)
        {
            RecipeId = recipeId;
            Track = track;
            InstantHeal = instantHeal;
            InstantSpirit = instantSpirit;
            BurstDamagePct = burstDamagePct;
            BurstDurationSeconds = burstDurationSeconds;
            IndependentCooldownSeconds = independentCooldownSeconds;
        }

        public string RecipeId { get; }
        public SoulFoodTrack Track { get; }

        /// <summary>瞬间恢复的生命。</summary>
        public float InstantHeal { get; }

        /// <summary>瞬间恢复的魂力。</summary>
        public float InstantSpirit { get; }

        /// <summary>短效爆发：攻击加成百分比（0 = 不提供爆发）。</summary>
        public float BurstDamagePct { get; }

        /// <summary>短效爆发持续秒数。</summary>
        public float BurstDurationSeconds { get; }

        /// <summary>独立冷却（不与被饮食的其他饮品共享，也不走原版蜜酒冷却）。</summary>
        public float IndependentCooldownSeconds { get; }

        /// <summary>特饮恒不占食物栏。</summary>
        public bool OccupiesFoodSlot { get { return false; } }
    }

    /// <summary>一次特饮饮用判定的结果。</summary>
    public readonly struct SoulFoodDrinkVerdict
    {
        public SoulFoodDrinkVerdict(bool allowed, string reasonKey, float elixirRemainingSeconds, float meadWindowRemainingSeconds)
        {
            Allowed = allowed;
            ReasonKey = reasonKey ?? "";
            ElixirRemainingSeconds = elixirRemainingSeconds;
            MeadWindowRemainingSeconds = meadWindowRemainingSeconds;
        }

        /// <summary>是否可饮。</summary>
        public bool Allowed { get; }

        /// <summary>拒绝原因键（直接进本地化）：`food_elixir_cooldown` / `food_mead_window`；放行时为空串。</summary>
        public string ReasonKey { get; }

        /// <summary>特饮自身冷却剩余秒数（0 = 已就绪）。</summary>
        public float ElixirRemainingSeconds { get; }

        /// <summary>蜜酒互斥窗口剩余秒数（0 = 不在窗口内）。</summary>
        public float MeadWindowRemainingSeconds { get; }
    }

    /// <summary>特饮冷却的两个时间戳快照（宿主原样写进 `ItemData.m_customData`，随物品走，天然防刷）。</summary>
    public readonly struct SoulFoodDrinkWindow
    {
        public SoulFoodDrinkWindow(float elixirReadyAtSeconds, float meadWindowEndsAtSeconds)
        {
            ElixirReadyAtSeconds = elixirReadyAtSeconds;
            MeadWindowEndsAtSeconds = meadWindowEndsAtSeconds;
        }

        /// <summary>该物品下一个可饮用时刻（世界时间秒）。</summary>
        public float ElixirReadyAtSeconds { get; }

        /// <summary>与原版蜜酒共享的互斥窗口结束时刻（世界时间秒）。</summary>
        public float MeadWindowEndsAtSeconds { get; }
    }

    /// <summary>
    /// 一次 `conjure_food` 施法要搓出来的魂肴规格：由 <see cref="SkillPrimitivePlan"/> 一次性解析出来，
    /// 宿主层（切片 B）只读本结构，不再回查 CSV 行或参数字符串。
    /// </summary>
    public sealed class SoulFoodRecipeSpec
    {
        public SoulFoodRecipeSpec(
            string skillId,
            string recipeId,
            SoulFoodTrack track,
            string prefab,
            int tier,
            int batchCount,
            float cooldownSeconds,
            float spiritCost,
            float shelfLifeSeconds,
            float independentCooldownSeconds)
        {
            SkillId = skillId ?? "";
            RecipeId = recipeId ?? "";
            Track = track;
            Prefab = prefab ?? "";
            Tier = tier;
            BatchCount = batchCount;
            CooldownSeconds = cooldownSeconds;
            SpiritCost = spiritCost;
            ShelfLifeSeconds = shelfLifeSeconds;
            IndependentCooldownSeconds = independentCooldownSeconds;
        }

        /// <summary>来源主动魂技 ID。</summary>
        public string SkillId { get; }

        /// <summary>魂肴配方键。</summary>
        public string RecipeId { get; }

        /// <summary>轨道（主食 / 特饮）。</summary>
        public SoulFoodTrack Track { get; }

        /// <summary>物品 prefab 名。</summary>
        public string Prefab { get; }

        /// <summary>品阶（`set_cooldown_or_flag.value`，钳到 0~<see cref="SoulFoodRules.MaxTier"/>）。</summary>
        public int Tier { get; }

        /// <summary>本批产出份数（`delivery_params.count`，钳到 1~<see cref="SoulFoodRules.MaxBatchCount"/>）。</summary>
        public int BatchCount { get; }

        /// <summary>制造技冷却（必落在 20~30 秒）。</summary>
        public float CooldownSeconds { get; }

        /// <summary>技能行声明的魂力消耗。</summary>
        public float SpiritCost { get; }

        /// <summary>本配方的世界时间保质期。</summary>
        public float ShelfLifeSeconds { get; }

        /// <summary>饮品侧独立冷却（主食为 0）。</summary>
        public float IndependentCooldownSeconds { get; }

        /// <summary>是否占用原版食物栏。</summary>
        public bool OccupiesFoodSlot { get { return Track == SoulFoodTrack.Meal; } }
    }

    /// <summary>一次 `conjure_food` 施法门禁的判定结果。</summary>
    public readonly struct SoulFoodCastCheck
    {
        public SoulFoodCastCheck(bool allowed, string reasonKey, float cooldownSeconds, float spiritShortfall)
        {
            Allowed = allowed;
            ReasonKey = reasonKey ?? "";
            CooldownSeconds = cooldownSeconds;
            SpiritShortfall = spiritShortfall;
        }

        /// <summary>是否可施放。</summary>
        public bool Allowed { get; }

        /// <summary>拒绝原因键（放行时为空串）。</summary>
        public string ReasonKey { get; }

        /// <summary>本次施放采用的制造技冷却（秒）。</summary>
        public float CooldownSeconds { get; }

        /// <summary>魂力缺口（0 = 够用）。</summary>
        public float SpiritShortfall { get; }
    }

    /// <summary>魂肴双轨、防刷铁律与制造技门禁的纯规则层。</summary>
    public static class SoulFoodRules
    {
        // ---------------- 共享铁律常量 ----------------

        /// <summary>单格堆叠上限：魂肴强制为 1（不可叠加存放，防刷与防囤积）。</summary>
        public const int MaxStackSize = 1;

        /// <summary>特饮被自己冷却拦下时的提示键。</summary>
        public const string ReasonElixirCooldown = "food_elixir_cooldown";

        /// <summary>特饮被蜜酒互斥窗口拦下时的提示键。</summary>
        public const string ReasonMeadWindow = "food_mead_window";

        /// <summary>制造技冷却不在 20~30 秒区间时的提示键。</summary>
        public const string ReasonConjureCooldown = "food_cd_out_of_range";

        /// <summary>制造技魂力消耗低于下限（白搓防刷）时的提示键。</summary>
        public const string ReasonConjureSpiritTooLow = "food_spirit_cost_too_low";

        /// <summary>当前魂力不足时的提示键。</summary>
        public const string ReasonSpiritInsufficient = "food_spirit_insufficient";

        /// <summary>卖价：恒为 0（原版商人 `m_value` 即卖价，0 即不可卖出）。</summary>
        public const int SellValue = 0;

        /// <summary>是否可拆解：恒为 false（原版无拆解入口，且魂肴也绝不入任何配方材料位）。</summary>
        public const bool CanDisassemble = false;

        /// <summary>是否允许丢地 / 存箱共享：恒为 true（朋友联机互相救济的核心体验）。</summary>
        public const bool AllowDropAndChestShare = true;

        /// <summary>制造技冷却下限（秒）。</summary>
        public const float ConjureCooldownMin = 20f;

        /// <summary>制造技冷却上限（秒）。</summary>
        public const float ConjureCooldownMax = 30f;

        /// <summary>制造技最低魂力消耗：低于它的「白搓」配置一律拒绝（防刷的关键一半）。</summary>
        public const float MinConjureSpiritCost = 20f;

        /// <summary>原版 3 格食物栏（`Player.m_maxFoods` 为 private static，规则层只做只读口径）。</summary>
        public const int MealFoodSlotCount = 3;

        /// <summary>主食保质期（世界时间秒）。</summary>
        public const float MealShelfLifeSeconds = 1800f;

        /// <summary>特饮保质期（世界时间秒）。</summary>
        public const float ElixirShelfLifeSeconds = 900f;

        /// <summary>与原版蜜酒共用的互斥窗口（秒）：喝完任一方的饮品后，另一方在此窗口内都灌不进去。</summary>
        public const float MeadExclusionSeconds = 20f;

        /// <summary>特饮 SE 名固定前缀：与蜜酒的 `Potion*` 命名空间彻底隔离，杜绝同名 SE 被 resetTime 无限刷新。</summary>
        public const string ElixirEffectPrefix = "SE_DdFood_";

        /// <summary>原版蜜酒 SE 的命名前缀（Valheim 的蜜酒一律 `Potion*`，如 `PotionHealth` / `PotionEitrMinor`）。</summary>
        public const string VanillaMeadEffectPrefix = "Potion";

        /// <summary>一次 `conjure_food` 最多批量产出的数量（`delivery_params.count` 的上限）。</summary>
        public const int MaxBatchCount = 3;

        /// <summary>魂肴品阶上限（与 9 环 / 8 档口径对齐，超界视为脏数据钳到边界）。</summary>
        public const int MaxTier = 8;

        /// <summary>等级 1 级时的成长倍率。</summary>
        public const float MinLevelMultiplier = 1f;

        /// <summary>等级 99 级时的成长倍率。</summary>
        public const float MaxLevelMultiplier = 2.5f;

        /// <summary>等级区间端点。</summary>
        public const int MinPlayerLevel = 1;

        /// <summary>等级区间端点（99 级封顶）。</summary>
        public const int MaxPlayerLevel = 99;

        // ---------------- 宿主 customData 键（切片 B 写入 `ItemData.m_customData`，随物品走） ----------------

        /// <summary>轨道标记：`meal` / `elixir`。</summary>
        public const string KeyFoodKind = "dd_food_kind";

        /// <summary>配方键（如 `blood_sausage`）。</summary>
        public const string KeyFoodRecipe = "dd_food_recipe";

        /// <summary>品阶（0~8）。</summary>
        public const string KeyFoodTier = "dd_food_tier";

        /// <summary>出生时刻（统一世界时间秒）。</summary>
        public const string KeyCreatedAt = "dd_food_born";

        /// <summary>保质期秒数（主食 1800 / 特饮 900）。</summary>
        public const string KeyShelfLife = "dd_food_shelf";

        /// <summary>到期时刻（= 出生 + 保质期，便于宿主快筛）。</summary>
        public const string KeyExpiresAt = "dd_food_expire";

        /// <summary>特饮下一个可饮时刻（独立冷却）。</summary>
        public const string KeyElixirReadyAt = "dd_food_cd_until";

        /// <summary>与原版蜜酒共享的互斥窗口结束时刻。</summary>
        public const string KeyMeadWindowEndsAt = "dd_food_mead_until";

        // ---------------- 配方目录 ----------------

        private static readonly SoulFoodRecipe[] s_recipes = new SoulFoodRecipe[]
        {
            // 轨道 A：高血肉肠（生命尖峰）
            new SoulFoodRecipe(
                "blood_sausage", "高血肉肠", SoulFoodTrack.Meal, "DdFood_BloodSausage",
                55f, 20f, 0f, 2.0f, MealShelfLifeSeconds, 0f,
                MealShelfLifeSeconds, ConjureCooldownMax, 0f,
                0f, 0f, 0f, 0f),
            // 轨道 A：高耐甜点（耐力尖峰）
            new SoulFoodRecipe(
                "stamina_pastry", "高耐甜点", SoulFoodTrack.Meal, "DdFood_StaminaPastry",
                20f, 65f, 0f, 1.5f, MealShelfLifeSeconds, 0f,
                MealShelfLifeSeconds, ConjureCooldownMax, 0f,
                0f, 0f, 0f, 0f),
            // 轨道 A：回魂抗性炖菜（魂力 + 单系抗性，抗性不随成长放大）
            new SoulFoodRecipe(
                "spirit_stew", "回魂抗性炖菜", SoulFoodTrack.Meal, "DdFood_SpiritStew",
                25f, 15f, 40f, 2.5f, MealShelfLifeSeconds, 20f,
                MealShelfLifeSeconds, ConjureCooldownMax, 0f,
                0f, 0f, 0f, 0f),
            // 轨道 B：瞬回特饮（瞬回生命 + 魂力，独立冷却 20s）
            new SoulFoodRecipe(
                "burst_elixir", "瞬回特饮", SoulFoodTrack.Elixir, "DdFood_BurstElixir",
                0f, 0f, 0f, 0f, 0f, 0f,
                ElixirShelfLifeSeconds, ConjureCooldownMin, 20f,
                60f, 40f, 0f, 0f),
            // 轨道 B：爆发战饮（短效攻击增益，独立冷却 30s）
            new SoulFoodRecipe(
                "fury_drink", "爆发战饮", SoulFoodTrack.Elixir, "DdFood_FuryDrink",
                0f, 0f, 0f, 0f, 0f, 0f,
                ElixirShelfLifeSeconds, ConjureCooldownMax, 30f,
                0f, 0f, 25f, 12f),
        };

        /// <summary>全部魂肴配方（顺序固定：3 条主食在前、2 条特饮在后）。</summary>
        public static IReadOnlyList<SoulFoodRecipe> Recipes { get { return s_recipes; } }

        /// <summary>按配方键或 prefab 名查配方；空串 / 未知一律返回 null（不做静默兜底）。</summary>
        public static SoulFoodRecipe Recipe(string idOrPrefab)
        {
            SoulFoodRecipe recipe;
            return TryResolveRecipe(idOrPrefab, out recipe) ? recipe : null;
        }

        /// <summary>按配方键或 prefab 名解析配方。</summary>
        public static bool TryResolveRecipe(string idOrPrefab, out SoulFoodRecipe recipe)
        {
            recipe = null;
            string key = NormalizeToken(idOrPrefab);
            if (key.Length == 0) return false;
            for (int i = 0; i < s_recipes.Length; i++)
            {
                SoulFoodRecipe candidate = s_recipes[i];
                if (NormalizeToken(candidate.Id) == key || NormalizeToken(candidate.Prefab) == key)
                {
                    recipe = candidate;
                    return true;
                }
            }
            return false;
        }

        // ---------------- 成长阶梯 ----------------

        /// <summary>等级倍率：1 级 ×1.00 线性爬到 99 级 ×2.50，越界钳制。</summary>
        public static float LevelMultiplier(int playerLevel)
        {
            int level = Math.Clamp(playerLevel, MinPlayerLevel, MaxPlayerLevel);
            float span = MaxLevelMultiplier - MinLevelMultiplier;
            return MinLevelMultiplier + span * (level - MinPlayerLevel) / (MaxPlayerLevel - MinPlayerLevel);
        }

        /// <summary>魂环年份倍率：每 ×10 年份 +15%，封顶 ×1.60（与 <see cref="ArchetypeRules.RingYearMultiplier"/> 同一口径）。</summary>
        public static float YearMultiplier(float ringYear)
        {
            return ArchetypeRules.RingYearMultiplier(ringYear);
        }

        /// <summary>
        /// 计算某配方在指定等级 / 魂环年份下的食物栏数值。
        /// 主食 = 基础值 × 等级倍率 × 年份倍率（抗性百分比与食物栏燃烧时长不放大）；特饮 = 全 0 且不占食物栏。
        /// 未知配方返回默认值（`RecipeId` 为空串、不占食物栏），宿主必须先解析配方再取数。
        /// </summary>
        public static SoulFoodStats ComputeStats(string recipeId, int playerLevel, float ringYear)
        {
            SoulFoodRecipe recipe = Recipe(recipeId);
            if (recipe == null || recipe.Track != SoulFoodTrack.Meal)
            {
                return new SoulFoodStats("", SoulFoodTrack.Elixir, 0f, 0f, 0f, 0f, 0f, 0f);
            }

            float mul = LevelMultiplier(playerLevel) * YearMultiplier(ringYear);
            return new SoulFoodStats(
                recipe.Id,
                recipe.Track,
                Round1(recipe.BaseHp * mul),
                Round1(recipe.BaseStamina * mul),
                Round1(recipe.BaseEitrOrSpirit * mul),
                // 食物栏燃烧时长 BurnTimeSeconds 固定取 BaseBurnTimeSeconds（主食 1800），不随等级/年份放大。
                // 勿与保质期 ShelfLifeSeconds（世界时间秒，另常量 MealShelfLifeSeconds）混淆：前者约束食物栏 SE 持续时长，后者约束物品可食用窗口。
                (float)Math.Round(recipe.BaseBurnTimeSeconds, MidpointRounding.AwayFromZero),
                Round1(recipe.RegenPerTick * mul),
                recipe.ResistBonusPct);
        }

        private static float Round1(float value)
        {
            return (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);
        }

        // ---------------- 特饮（轨道 B） ----------------

        /// <summary>
        /// 计算某配方在指定等级 / 魂环年份下的瞬发数值。
        /// 特饮 = 瞬回量 × 等级倍率 × 年份倍率（爆发百分比与持续秒数不放大）；主食走本方法拿到全 0。
        /// </summary>
        public static SoulElixirStats ComputeElixirStats(string recipeId, int playerLevel, float ringYear)
        {
            SoulFoodRecipe recipe = Recipe(recipeId);
            if (recipe == null || recipe.Track != SoulFoodTrack.Elixir)
            {
                return new SoulElixirStats("", SoulFoodTrack.Meal, 0f, 0f, 0f, 0f, 0f);
            }

            float mul = LevelMultiplier(playerLevel) * YearMultiplier(ringYear);
            return new SoulElixirStats(
                recipe.Id,
                recipe.Track,
                Round1(recipe.InstantHeal * mul),
                Round1(recipe.InstantSpirit * mul),
                recipe.BurstDamagePct,
                recipe.BurstDurationSeconds,
                recipe.IndependentCooldownSeconds);
        }

        /// <summary>
        /// 特饮饮用门禁：先看自己的独立冷却，再看与原版蜜酒共用的互斥窗口。
        /// 铁律：**两个冷却都不允许被对方的饮用动作缩短或清除**，因此蜜酒永远绕不出特饮冷却。
        /// </summary>
        public static SoulFoodDrinkVerdict EvalElixirDrink(float nowSeconds, float elixirReadyAtSeconds, float meadWindowEndsAtSeconds)
        {
            float elixirRemaining = Math.Max(0f, elixirReadyAtSeconds - nowSeconds);
            float meadRemaining = Math.Max(0f, meadWindowEndsAtSeconds - nowSeconds);

            if (elixirRemaining > 0f)
            {
                return new SoulFoodDrinkVerdict(false, ReasonElixirCooldown, elixirRemaining, meadRemaining);
            }
            if (meadRemaining > 0f)
            {
                return new SoulFoodDrinkVerdict(false, ReasonMeadWindow, elixirRemaining, meadRemaining);
            }
            return new SoulFoodDrinkVerdict(true, "", 0f, 0f);
        }

        /// <summary>喝下特饮后：开启自己的独立冷却，同时推开与原版蜜酒共用的互斥窗口。</summary>
        public static SoulFoodDrinkWindow AfterElixirDrink(SoulFoodRecipe recipe, float nowSeconds)
        {
            if (recipe == null) throw new ArgumentNullException(nameof(recipe));
            float cooldown = recipe.IndependentCooldownSeconds > 0f
                ? recipe.IndependentCooldownSeconds
                : MeadExclusionSeconds;
            return new SoulFoodDrinkWindow(nowSeconds + cooldown, nowSeconds + MeadExclusionSeconds);
        }

        /// <summary>
        /// 喝下原版蜜酒后：只推开互斥窗口，**绝不触碰特饮冷却**（`elixirReadyAtSeconds` 原样透传）。
        /// 这是「严禁与原版蜜酒无限叠层或互相绕过冷却」的纯规则落点。
        /// </summary>
        public static SoulFoodDrinkWindow AfterMeadDrink(float nowSeconds, float elixirReadyAtSeconds)
        {
            return new SoulFoodDrinkWindow(elixirReadyAtSeconds, nowSeconds + MeadExclusionSeconds);
        }

        /// <summary>特饮的状态效果名（固定 `SE_DdFood_` 前缀）：与原版蜜酒的 `Potion*` 命名空间彻底隔离。</summary>
        public static string ElixirStatusEffectName(string recipeId)
        {
            SoulFoodRecipe recipe = Recipe(recipeId);
            if (recipe == null || recipe.Track != SoulFoodTrack.Elixir) return "";
            return ElixirEffectPrefix + recipe.Id;
        }

        /// <summary>该 SE 名是否属于原版蜜酒（`Potion*`）。</summary>
        public static bool IsVanillaMeadEffectName(string effectName)
        {
            if (string.IsNullOrEmpty(effectName)) return false;
            return effectName.Trim().StartsWith(VanillaMeadEffectPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>该 SE 名是否属于魂肴特饮（`SE_DdFood_*`）。</summary>
        public static bool IsElixirEffectName(string effectName)
        {
            if (string.IsNullOrEmpty(effectName)) return false;
            string trimmed = effectName.Trim();
            if (IsVanillaMeadEffectName(trimmed)) return false;
            return trimmed.StartsWith(ElixirEffectPrefix, StringComparison.Ordinal);
        }

        // ---------------- 防刷铁律（堆叠 / 卖价 / 拆解 / 共享） ----------------

        /// <summary>该格已有 <paramref name="existingStack"/> 个时能否再叠一个：魂肴单格上限恒为 1，只有空格能装。</summary>
        public static bool CanStackOnto(int existingStack)
        {
            return Math.Max(0, existingStack) < MaxStackSize;
        }

        /// <summary>能否卖给商人：价值 > 0 才可卖，魂肴价值恒为 0，所以永远卖不掉。</summary>
        public static bool CanBeSold(int sellValue)
        {
            return sellValue > 0;
        }

        /// <summary>能否把魂肴交出去共享（丢地 / 存箱）：两者任一都算合法通道。</summary>
        public static bool CanBeSharedOverWorld(bool droppedOnGround, bool storedInChest)
        {
            return AllowDropAndChestShare && (droppedOnGround || storedInChest);
        }

        // ---------------- 制造技门禁 ----------------

        /// <summary>
        /// 造食技冷却在应用 CDR 之后的结算值：无论堆多少冷却缩减（CDR），成品冷却都不得压破 20 秒防刷门槛。
        /// 纯核心计算，供 <c>SoulState.SetCooldownAfterCdr</c> 直接落盘（退化输入按 20 秒保守处理）。
        /// </summary>
        public static float ComputeConjureCooldownAfterCdr(float recipeCooldownSeconds, float cdrPct)
        {
            float reduced = CombatPipeline.ComputeCooldownWithCdr(recipeCooldownSeconds, cdrPct);
            if (float.IsNaN(reduced)) return ConjureCooldownMin;
            return Math.Max(ConjureCooldownMin, reduced);
        }

        /// <summary>
        /// `conjure_food` 施法门禁：制造技冷却必须落在 20~30 秒、魂力消耗不得低于 20（防白搓刷菜），
        /// 且当前魂力必须够付。三道关全部只做判定，不做静默兜底或自动补偿。
        /// </summary>
        public static SoulFoodCastCheck ValidateConjureCast(float cooldownSeconds, float spiritCost, float currentSpirit)
        {
            if (float.IsNaN(cooldownSeconds) || cooldownSeconds < ConjureCooldownMin || cooldownSeconds > ConjureCooldownMax)
            {
                return new SoulFoodCastCheck(false, ReasonConjureCooldown, cooldownSeconds, 0f);
            }
            if (float.IsNaN(spiritCost) || spiritCost < MinConjureSpiritCost)
            {
                return new SoulFoodCastCheck(false, ReasonConjureSpiritTooLow, cooldownSeconds, 0f);
            }
            if (float.IsNaN(currentSpirit) || currentSpirit < spiritCost)
            {
                float shortfall = float.IsNaN(currentSpirit) ? spiritCost : spiritCost - currentSpirit;
                return new SoulFoodCastCheck(false, ReasonSpiritInsufficient, cooldownSeconds, (float)Math.Round(shortfall, 1, MidpointRounding.AwayFromZero));
            }
            return new SoulFoodCastCheck(true, "", cooldownSeconds, 0f);
        }

        // ---------------- 世界时间保质期 ----------------

        /// <summary>
        /// 是否已过期。时间基准是**统一世界时间秒**（宿主传 `ZNet.GetTimeSeconds()`），因此离线也会随时间腐烂。
        /// 退化输入一律按「已过期」保守处理：保质期 ≤ 0 或任一时间戳为 NaN，绝不会造出永不过期的魂肴。
        /// </summary>
        public static bool IsExpired(float createdAtSec, float shelfLifeSeconds, float nowSeconds)
        {
            if (float.IsNaN(createdAtSec) || float.IsNaN(nowSeconds) || float.IsNaN(shelfLifeSeconds)) return true;
            if (shelfLifeSeconds <= 0f) return true;
            return nowSeconds - createdAtSec >= shelfLifeSeconds;
        }

        /// <summary>剩余保质期秒数：钳在 [0, shelfLife] 区间；已过期或退化输入返回 0。</summary>
        public static float RemainingShelfLifeSeconds(float createdAtSec, float shelfLifeSeconds, float nowSeconds)
        {
            if (float.IsNaN(createdAtSec) || float.IsNaN(nowSeconds) || float.IsNaN(shelfLifeSeconds)) return 0f;
            if (shelfLifeSeconds <= 0f) return 0f;

            float remaining = createdAtSec + shelfLifeSeconds - nowSeconds;
            if (remaining <= 0f) return 0f;
            return remaining > shelfLifeSeconds ? shelfLifeSeconds : remaining;
        }

        /// <summary>到期时刻（世界时间秒）= 出生 + 保质期；保质期 ≤ 0 时就是出生时刻（一生成就坏）。</summary>
        public static float ExpiresAtSeconds(float createdAtSec, float shelfLifeSeconds)
        {
            if (float.IsNaN(createdAtSec) || float.IsNaN(shelfLifeSeconds)) return createdAtSec;
            if (shelfLifeSeconds <= 0f) return createdAtSec;
            return createdAtSec + shelfLifeSeconds;
        }

        // ---------------- `conjure_food` 参数解析 ----------------

        /// <summary>
        /// 从已编译的 <see cref="SkillPrimitivePlan"/> 解析出要搓的魂肴规格：
        /// <list type="bullet">
        /// <item>`special_handler` 必须是 `conjure_food`；</item>
        /// <item>`payloads` 里的 `set_cooldown_or_flag` 给出品种（`flag`）、品阶（`value`）与冷却（`cooldown`）；</item>
        /// <item>`delivery_params.count`（计划里的 <see cref="DeliveryPlan.Count"/>）给出本批份数；</item>
        /// <item>冷却三级回退：payload `cooldown` → 技能行 `cd` → 配方自带的制造技冷却，最终必须落在 20~30 秒。</item>
        /// </list>
        /// 任何一步无法确定（钩子不对 / 无 `set_cooldown_or_flag` / 品种不在目录 / 冷却越界）都直接返回 false，
        /// 不做静默兜底——脏数据必须在编译期或首次施法前就暴露。
        /// </summary>
        public static bool TryParseConjureFoodSpec(SkillPrimitivePlan plan, out SoulFoodRecipeSpec spec)
        {
            spec = null;
            if (plan == null) return false;
            if (plan.SpecialHandler != SkillSpecialHandler.ConjureFood) return false;

            PayloadPlan flagPayload = null;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan payload = plan.Payloads[i];
                if (payload != null && payload.Kind == SkillPayloadKind.SetCooldownOrFlag)
                {
                    flagPayload = payload;
                }
            }
            if (flagPayload == null) return false;

            SoulFoodRecipe recipe;
            if (!TryResolveRecipe(flagPayload.FlagRaw, out recipe)) return false;

            int tier = Math.Clamp((int)Math.Round(flagPayload.Value, MidpointRounding.AwayFromZero), 0, MaxTier);
            int batch = plan.Delivery == null ? 1 : plan.Delivery.Count;
            if (batch < 1) batch = 1;
            if (batch > MaxBatchCount) batch = MaxBatchCount;

            float cooldown = flagPayload.Cooldown > 0f
                ? flagPayload.Cooldown
                : (plan.Cd > 0f ? plan.Cd : recipe.ConjureCooldownSeconds);
            if (float.IsNaN(cooldown) || cooldown < ConjureCooldownMin || cooldown > ConjureCooldownMax) return false;

            spec = new SoulFoodRecipeSpec(
                plan.SkillId,
                recipe.Id,
                recipe.Track,
                recipe.Prefab,
                tier,
                batch,
                cooldown,
                plan.SpiritCost,
                recipe.ShelfLifeSeconds,
                recipe.IndependentCooldownSeconds);
            return true;
        }

        // ---------------- 小工具 ----------------

        // 归一化：剥掉所有非字母数字字符并转小写，于是 `DdFood_SpiritStew` / ` ddfoodspiritstew ` 等价
        private static string NormalizeToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var chars = new char[raw.Length];
            int n = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c)) chars[n++] = char.ToLowerInvariant(c);
            }
            return new string(chars, 0, n);
        }
    }
}
