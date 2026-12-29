using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 魂肴高阶特饮独立状态效果基类（命名固定以 `SE_DdFood_` 开头，与原版 `Potion*` 蜜酒彻底隔离）。
    /// </summary>
    public class SE_DdFoodElixir : SE_Stats
    {
    }

    /// <summary>
    /// 工单 06 切片 B：第 56 武魂「灵肴鼎 (`W22`)」双轨魂肴宿主运行时。
    /// 职责：
    ///   1) 注册 5 种 `DdFood_*` 魂肴物品 prefab 与 2 个独立 `SE_DdFood_*` 状态效果；
    ///   2) 实现 <see cref="SkillSpecialHandler.ConjureFood"/> 处理器 <see cref="HandleConjureFood"/>：
    ///      校验 20–30s 冷却与高耗魂，生成带世界时间保质期与制作者等级/环年份的魂肴（入包或落脚边）；
    ///   3) Harmony 挂接 `Player.CanEat` / `Player.EatFood` / `Player.CanConsumeItem` / `Player.ConsumeItem` /
    ///      `Player.ClearFood` / `Player.Load` / `StoreGui.SellItem` / `ItemDrop.ItemData.GetValue` / `GetTooltip`：
    ///      - 按世界时间校验保质期，过期禁止食用并提示清理；
    ///      - 按 `ItemData` 实例私有克隆 `m_shared`（绝不突变 prefab 共享 `m_shared` 防串号）；
    ///      - 特饮独立冷却 + 与原版 `Potion*` 蜜酒双向互斥，绝不无限叠层；
    ///      - 回魂抗性炖菜兑现魂力上限/即回与全抗增益，随胃中食物时长同步。
    /// </summary>
    public static class SoulFoodRuntime
    {
        public const string StewSpiritSourceKey = "food:spirit_stew:spirit_max";
        public const string StewResistSourceKey = "food:spirit_stew:res";
        public const string ElixirBuffSourcePrefix = "food:elixir:";

        private const float MaxPersistedCooldownHorizonSeconds = 60f;
        // B6（spec §5.5 / P6-a1）：单源转调世界档案 food 族常量（值 "dd_food_cd_world" 不变）；键保留仅作调试留痕。
        private const string KeyCdWorldUid = WorldProfileFoodKeys.KeyCdWorldUid;

        private static readonly Dictionary<string, GameObject> s_foodPrefabs =
            new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, StatusEffect> s_elixirEffects =
            new Dictionary<string, StatusEffect>(StringComparer.Ordinal);

        private static readonly ConditionalWeakTable<ItemDrop.ItemData, ItemDrop.ItemData.SharedData> s_privateShared =
            new ConditionalWeakTable<ItemDrop.ItemData, ItemDrop.ItemData.SharedData>();

        private static readonly ConditionalWeakTable<ItemDrop.ItemData, string> s_appliedSignatures =
            new ConditionalWeakTable<ItemDrop.ItemData, string>();

        private static readonly Dictionary<string, float> s_elixirReadyAtByRecipe =
            new Dictionary<string, float>(StringComparer.Ordinal);

        private static float s_meadWindowEndsAt;
        private static bool s_effectsRegistered;
        private static int s_prePaidCastDepth;
        private static float s_lastDeniedMsgTime = -99f;

        private static readonly MethodInfo s_playerUpdateFoodMethod =
            AccessTools.Method(typeof(Player), "UpdateFood", new Type[] { typeof(float), typeof(bool) });

        public static bool IsInPrePaidCast
        {
            get { return s_prePaidCastDepth > 0; }
        }

        public static IDisposable EnterPrePaidCast()
        {
            s_prePaidCastDepth++;
            return new PrePaidCastScope();
        }

        private sealed class PrePaidCastScope : IDisposable
        {
            private bool _disposed;
            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (s_prePaidCastDepth > 0) s_prePaidCastDepth--;
            }
        }

        public static bool AllPrefabsAndEffectsReady
        {
            get
            {
                if (!s_effectsRegistered || ObjectDB.instance == null) return false;
                var recipes = SoulFoodRules.Recipes;
                for (int i = 0; i < recipes.Count; i++)
                {
                    SoulFoodRecipe r = recipes[i];
                    GameObject go;
                    if (!s_foodPrefabs.TryGetValue(r.Prefab, out go) || go == null)
                    {
                        return false;
                    }
                    if (ObjectDB.instance.GetItemPrefab(r.Prefab) == null)
                    {
                        return false;
                    }
                    if (r.Track == SoulFoodTrack.Elixir)
                    {
                        string seName = SoulFoodRules.ElixirStatusEffectName(r.Id);
                        if (string.IsNullOrEmpty(seName) || ObjectDB.instance.GetStatusEffect(seName.GetStableHashCode()) == null)
                        {
                            return false;
                        }
                    }
                }
                return true;
            }
        }

        public static float WorldNowSeconds()
        {
            if (ZNet.instance != null) return (float)ZNet.instance.GetTimeSeconds();
            return Time.realtimeSinceStartup;
        }

        public static void ClearAll()
        {
            s_elixirReadyAtByRecipe.Clear();
            s_meadWindowEndsAt = 0f;
            s_prePaidCastDepth = 0;
            s_lastDeniedMsgTime = -99f;
        }

        // ---------------- 独立 SE 与 5 种魂肴物品注册 ----------------

        public static void EnsurePrefabsAndEffects(PrefabManager pmOverride = null)
        {
            if (ObjectDB.instance == null) return;
            EnsureStatusEffects();
            var pm = pmOverride ?? PrefabManager.Instance;
            if (pm == null) return;

            var recipes = SoulFoodRules.Recipes;
            for (int i = 0; i < recipes.Count; i++)
            {
                SoulFoodRecipe recipe = recipes[i];
                GameObject existing = ObjectDB.instance.GetItemPrefab(recipe.Prefab);
                if (existing != null)
                {
                    GameObject cachedExisting;
                    if (!s_foodPrefabs.TryGetValue(recipe.Prefab, out cachedExisting) || cachedExisting != existing)
                    {
                        ConfigureFoodPrefabShared(existing, recipe);
                        s_foodPrefabs[recipe.Prefab] = existing;
                    }
                    // 幂等补登：提前注册（ObjectDB.Awake）时 ZNetScene 往往还没建，地面 ZDO 解析靠这里补
                    JotunnItems.RegisterPrefabManually(existing);
                    continue;
                }

                if (s_foodPrefabs.TryGetValue(recipe.Prefab, out GameObject cached) && cached != null)
                {
                    ConfigureFoodPrefabShared(cached, recipe);
                    JotunnItems.RegisterPrefabManually(cached);
                    continue;
                }

                GameObject built = BuildFoodPrefab(pm, recipe);
                if (built != null)
                {
                    s_foodPrefabs[recipe.Prefab] = built;
                }
            }
        }

        /// <summary>
        /// 不依赖 Jotunn PrefabManager 的提前注册（选项4 主修魂肴半边）：与 <see cref="BuildFoodPrefab"/> 共用
        /// <see cref="ConfigureFoodPrefabShared"/> 单源配置，只是换成 <c>Object.Instantiate</c> + 手动登记。
        /// 幂等：已在 ObjectDB 里就只重配 + 补登，绝不另建第二个同名 prefab。
        /// </summary>
        public static void RegisterBarePrefabs(string reason)
        {
            if (ObjectDB.instance == null) return;
            var recipes = SoulFoodRules.Recipes;
            for (int i = 0; i < recipes.Count; i++)
            {
                SoulFoodRecipe recipe = recipes[i];
                if (recipe == null || string.IsNullOrEmpty(recipe.Prefab)) continue;
                try
                {
                    GameObject existing = ObjectDB.instance.GetItemPrefab(recipe.Prefab);
                    if (existing != null)
                    {
                        ConfigureFoodPrefabShared(existing, recipe);
                        s_foodPrefabs[recipe.Prefab] = existing;
                        JotunnItems.RegisterPrefabManually(existing);
                        continue;
                    }

                    GameObject source = FindTemplatePrefabForRecipe(recipe);
                    if (source == null)
                    {
                        DouluoPlugin.Log.LogError("[SoulFood] bare register aborted prefab=" + recipe.Prefab + " reason=" + reason + ": no template prefab");
                        continue;
                    }
                    GameObject clone = UnityEngine.Object.Instantiate(source, JotunnItems.PrefabContainer());   // 非活动父节点：ZNetView.Awake 不跑，不建脏 ZDO
                    clone.name = recipe.Prefab;                        // 存档身份 = 名字哈希，登记前必须改名
                    ConfigureFoodPrefabShared(clone, recipe);
                    JotunnItems.RegisterPrefabManually(clone);
                    s_foodPrefabs[recipe.Prefab] = clone;
                    DouluoPlugin.Log.LogInfo("[SoulFood] bare register prefab=" + recipe.Prefab + " hash=" + recipe.Prefab.GetStableHashCode()
                        + " source=" + source.name + " reason=" + reason);
                }
                catch (Exception e)
                {
                    DouluoPlugin.Log.LogError("[SoulFood] bare register crashed prefab=" + recipe.Prefab + " : " + e.Message);
                }
            }
        }

        /// <summary>
        /// 换代复位（新 ObjectDB 实例）：持有的是上一个 DB 里的 prefab/SE 引用，不清会让新 DB 误以为已就绪。
        /// </summary>
        public static void ResetPrefabCache(string reason)
        {
            s_foodPrefabs.Clear();
            s_elixirEffects.Clear();
            s_effectsRegistered = false;
            if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogInfo("[SoulFood] prefab cache reset reason=" + reason);
        }

        public static GameObject GetFoodPrefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;
            EnsurePrefabsAndEffects();
            GameObject go;
            if (s_foodPrefabs.TryGetValue(prefabName, out go) && go != null) return go;
            return ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(prefabName) : null;
        }

        public static void EnsureStatusEffects()
        {
            if (ObjectDB.instance == null) return;
            try
            {
                var tmpl = DdBuffs.StatsTemplate();
                var recipes = SoulFoodRules.Recipes;
                bool allOk = true;

                for (int i = 0; i < recipes.Count; i++)
                {
                    SoulFoodRecipe recipe = recipes[i];
                    if (recipe.Track != SoulFoodTrack.Elixir) continue;

                    string seName = SoulFoodRules.ElixirStatusEffectName(recipe.Id);
                    if (string.IsNullOrEmpty(seName) || !SoulFoodRules.IsElixirEffectName(seName))
                    {
                        allOk = false;
                        continue;
                    }

                    int hash = seName.GetStableHashCode();
                    StatusEffect existing = ObjectDB.instance.GetStatusEffect(hash);
                    if (existing != null)
                    {
                        s_elixirEffects[recipe.Id] = existing;
                        continue;
                    }

                    var se = ScriptableObject.CreateInstance<SE_DdFoodElixir>();
                    se.name = seName;
                    se.m_name = "魂肴·" + recipe.DisplayName;
                    se.m_category = "dd_food_" + recipe.Id;
                    se.m_ttl = recipe.BurstDurationSeconds > 0f ? recipe.BurstDurationSeconds : 2f;
                    se.m_tooltip = recipe.BurstDamagePct > 0f
                        ? ("魂肴特饮增益：攻击伤害+" + recipe.BurstDamagePct.ToString("0", CultureInfo.InvariantCulture) + "%")
                        : "魂肴特饮生效：生命与魂力恢复";
                    se.m_startMessage = "";
                    se.m_stopMessage = "";
                    se.m_repeatMessage = "";
                    try
                    {
                        se.m_icon = ProcAssets.CreateFoodIcon(SoulFoodTrack.Elixir, recipe.Id);
                    }
                    catch (Exception ie)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[SoulFood] CreateFoodIcon for SE failed: " + ie.Message);
                        }
                        if (tmpl != null) se.m_icon = tmpl.m_icon;
                    }

                    if (ItemManager.Instance != null)
                    {
                        ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(se, false));
                    }
                    if (ObjectDB.instance.GetStatusEffect(hash) == null && ObjectDB.instance.m_StatusEffects != null)
                    {
                        ObjectDB.instance.m_StatusEffects.Add(se);
                    }

                    StatusEffect registered = ObjectDB.instance.GetStatusEffect(hash) ?? se;
                    s_elixirEffects[recipe.Id] = registered;
                    if (ObjectDB.instance.GetStatusEffect(hash) == null) allOk = false;
                }

                s_effectsRegistered = allOk;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] EnsureStatusEffects failed: " + e.Message);
                }
            }
        }

        private static GameObject BuildFoodPrefab(PrefabManager pm, SoulFoodRecipe recipe)
        {
            try
            {
                GameObject source = FindTemplatePrefabForRecipe(recipe);
                if (source == null) return null;

                GameObject clone = pm.CreateClonedPrefab(recipe.Prefab, source);
                if (clone == null) return null;

                clone.name = recipe.Prefab;
                ConfigureFoodPrefabShared(clone, recipe);

                pm.AddPrefab(clone);
                try
                {
                    pm.RegisterToZNetScene(clone);
                }
                catch (Exception ze)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[SoulFood] RegisterToZNetScene failed for " + recipe.Prefab + ": " + ze.Message);
                    }
                }
                JotunnItems.RegisterPrefabManually(clone);

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[SoulFood] registered item prefab=" + recipe.Prefab
                        + " track=" + recipe.Track + " source=" + source.name);
                }
                return clone;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] BuildFoodPrefab failed for " + recipe.Prefab + ": " + e.Message);
                }
                return null;
            }
        }

        private static GameObject FindTemplatePrefabForRecipe(SoulFoodRecipe recipe)
        {
            if (ObjectDB.instance == null || recipe == null) return null;
            string[] candidates;
            switch (recipe.Id)
            {
                case "blood_sausage":
                    candidates = new[] { "Sausages", "CookedMeat", "Amber" };
                    break;
                case "stamina_pastry":
                    candidates = new[] { "QueensJam", "CookedMeat", "Amber" };
                    break;
                case "spirit_stew":
                    candidates = new[] { "TurnipStew", "DeerStew", "CarrotSoup", "CookedMeat", "Amber" };
                    break;
                case "burst_elixir":
                    candidates = new[] { "MeadHealthMinor", "MeadTasty", "Amber" };
                    break;
                case "fury_drink":
                    candidates = new[] { "MeadTasty", "MeadStaminaMinor", "MeadHealthMinor", "Amber" };
                    break;
                default:
                    candidates = new[] { "Amber" };
                    break;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                GameObject go = ObjectDB.instance.GetItemPrefab(candidates[i]);
                if (go != null) return go;
            }
            return null;
        }

        private static void ConfigureFoodPrefabShared(GameObject prefab, SoulFoodRecipe recipe)
        {
            if (prefab == null || recipe == null) return;
            var drop = prefab.GetComponent<ItemDrop>();
            if (drop == null || drop.m_itemData == null || drop.m_itemData.m_shared == null) return;

            drop.m_autoPickup = true;
            var sd = SkillSystem.CloneByFields(drop.m_itemData.m_shared);
            ApplyRecipeSharedFields(sd, recipe, SoulFoodRules.MinPlayerLevel, 10f);
            try
            {
                sd.m_icons = new Sprite[] { ProcAssets.Resolve(IconKeyRules.FoodIconKey(recipe.Track.ToString(), recipe.Id), () => ProcAssets.CreateFoodIcon(recipe.Track, recipe.Id)) };
            }
            catch (Exception ie)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] CreateFoodIcon failed: " + ie.Message);
                }
            }
            drop.m_itemData.m_shared = sd;
            drop.m_itemData.m_dropPrefab = prefab;
            if (drop.m_itemData.m_customData != null) drop.m_itemData.m_customData.Clear();
        }

        private static void ApplyRecipeSharedFields(
            ItemDrop.ItemData.SharedData sd,
            SoulFoodRecipe recipe,
            int crafterLevel,
            float crafterRingYear)
        {
            if (sd == null || recipe == null) return;

            sd.m_name = recipe.DisplayName;
            sd.m_subtitle = recipe.Track == SoulFoodTrack.Meal ? "魂肴·常规主食" : "魂肴·高阶特饮";
            sd.m_description = recipe.Track == SoulFoodTrack.Meal
                ? "灵肴鼎凝制主食：占用原版食物栏，数值随制作等级与魂环年份阶梯提升，可共享队友。"
                : "灵肴鼎凝制特饮：不占食物栏，独立冷却且与蜜酒互斥，可共享队友。";
            sd.m_dlc = "";
            sd.m_itemType = ItemDrop.ItemData.ItemType.Consumable;
            sd.m_maxStackSize = SoulFoodRules.MaxStackSize; // 强制 1
            sd.m_autoStack = false;
            sd.m_maxQuality = 1;
            sd.m_weight = 0.2f;
            sd.m_value = SoulFoodRules.SellValue; // 强制 0（禁卖）
            sd.m_teleportable = true;             // 允许过门/丢地/存箱共享
            sd.m_questItem = false;
            sd.m_useDurability = false;
            sd.m_equipStatusEffect = null;
            sd.m_setStatusEffect = null;
            sd.m_setName = "";
            sd.m_setSize = 0;
            sd.m_appendToolTip = null;
            sd.m_attack = null;
            sd.m_secondaryAttack = null;
            sd.m_damageModifiers = new List<HitData.DamageModPair>();

            if (recipe.Track == SoulFoodTrack.Meal)
            {
                SoulFoodStats stats = SoulFoodRules.ComputeStats(recipe.Id, crafterLevel, crafterRingYear);
                sd.m_isDrink = false;
                sd.m_consumeStatusEffect = null;
                sd.m_food = stats.FoodHp;
                sd.m_foodStamina = stats.FoodStamina;
                sd.m_foodEitr = 0f; // 魂力/抗性通过 DouluoDalu 魂力与 StatusLedger 兑现，避免误触发原版迷雾 Eitr 栏
                sd.m_foodBurnTime = stats.BurnTimeSeconds;
                sd.m_foodRegen = stats.RegenPerTick;
                if (sd.m_foodEatAnimTime <= 0f) sd.m_foodEatAnimTime = 0.8f;
            }
            else
            {
                EnsureStatusEffects();
                StatusEffect elixirSe = null;
                s_elixirEffects.TryGetValue(recipe.Id, out elixirSe);
                if (elixirSe == null && ObjectDB.instance != null)
                {
                    string seName = SoulFoodRules.ElixirStatusEffectName(recipe.Id);
                    if (!string.IsNullOrEmpty(seName))
                    {
                        elixirSe = ObjectDB.instance.GetStatusEffect(seName.GetStableHashCode());
                    }
                }
                sd.m_isDrink = true;
                sd.m_food = 0f;
                sd.m_foodStamina = 0f;
                sd.m_foodEitr = 0f;
                sd.m_foodBurnTime = 0f;
                sd.m_foodRegen = 0f;
                sd.m_consumeStatusEffect = elixirSe;
                if (sd.m_foodEatAnimTime <= 0f) sd.m_foodEatAnimTime = 0.5f;
            }
        }

        // ---------------- 实例级私有 SharedData（严禁突变共享 prefab m_shared） ----------------

        public static bool IsSoulFoodItem(ItemDrop.ItemData item)
        {
            SoulFoodRecipe ignored;
            return TryGetSoulFoodRecipe(item, out ignored);
        }

        public static bool TryGetSoulFoodRecipe(ItemDrop.ItemData item, out SoulFoodRecipe recipe)
        {
            recipe = null;
            if (item == null) return false;
            string recipeToken = null;
            if (item.m_customData != null)
            {
                item.m_customData.TryGetValue(SoulFoodRules.KeyFoodRecipe, out recipeToken);
            }
            string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
            if (SoulFoodRules.TryResolveRecipe(recipeToken, out recipe)) return true;
            if (SoulFoodRules.TryResolveRecipe(prefabName, out recipe)) return true;
            return false;
        }

        public static bool PrepareSoulFoodInstance(ItemDrop.ItemData item, bool stampMissingTimestamp = false, bool stampWorldUid = false)
        {
            if (item == null) return false;
            string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : "";
            SoulFoodItemSnapshot snap;
            if (!SoulFoodCodec.TryReadItemMetadata(item.m_customData, prefabName, out snap)) return false;

            SoulFoodRecipe recipe = SoulFoodRules.Recipe(snap.RecipeId);
            if (recipe == null) return false;

            if (item.m_customData == null)
            {
                item.m_customData = new Dictionary<string, string>();
            }
            // B6（spec §5.2 / P2-a）：出生证只给「本世界新建的魂肴」盖章（创建点 HandleConjureFood 传 stampWorldUid: true）。
            // 严禁在此无条件盖章：本方法还会被 tooltip / CanEat / EatFood / CanConsumeItem / 快捷栏等「碰一下」路径调用，
            // 无条件写会把外来/无标记魂肴洗白成本世界（P2-a 明令禁一次性洗白）。
            if (stampWorldUid) ItemWorldStampRules.Stamp(item.m_customData);
            // 默认绝不在消费/tooltip 现场补写时间戳续命：缺失时间戳的魂肴由 EvaluateExpiry 保守判过期；
            // 只有调试/测试构造（ConsoleCommands）显式传 stampMissingTimestamp: true 才会补写合法时间戳。
            if (stampMissingTimestamp && !snap.HasTimestampMetadata)
            {
                SoulFoodCodec.WriteItemMetadata(
                    item.m_customData,
                    recipe,
                    snap.Tier,
                    snap.CrafterLevel,
                    snap.CrafterRingYear,
                    WorldNowSeconds());
                // B6（spec §5.2）：调试/测试构造（全新元数据）同样打出生证。
                ItemWorldStampRules.Stamp(item.m_customData);
                SoulFoodCodec.TryReadItemMetadata(item.m_customData, prefabName, out snap);
            }

            string sig = recipe.Id + ":" + snap.CrafterLevel + ":" + Mathf.RoundToInt(snap.CrafterRingYear) + ":" + snap.Tier;
            ItemDrop.ItemData.SharedData ownedShared;
            string prevSig;
            bool hasOwned = s_privateShared.TryGetValue(item, out ownedShared)
                && ownedShared != null
                && ReferenceEquals(item.m_shared, ownedShared);
            bool sameSig = s_appliedSignatures.TryGetValue(item, out prevSig)
                && string.Equals(prevSig, sig, StringComparison.Ordinal);

            if (hasOwned && sameSig) return true;

            ItemDrop.ItemData.SharedData baseShared = GetPrefabShared(recipe.Prefab) ?? item.m_shared;
            if (baseShared == null) return false;

            ItemDrop.ItemData.SharedData cloned = SkillSystem.CloneByFields(baseShared);
            ApplyRecipeSharedFields(cloned, recipe, snap.CrafterLevel, snap.CrafterRingYear);

            s_privateShared.Remove(item);
            s_privateShared.Add(item, cloned);
            s_appliedSignatures.Remove(item);
            s_appliedSignatures.Add(item, sig);

            item.m_shared = cloned;
            item.m_quality = 1;
            if (item.m_stack > SoulFoodRules.MaxStackSize) item.m_stack = SoulFoodRules.MaxStackSize;
            return true;
        }

        private static ItemDrop.ItemData.SharedData GetPrefabShared(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName) || ObjectDB.instance == null) return null;
            GameObject prefab = ObjectDB.instance.GetItemPrefab(prefabName);
            if (prefab == null) return null;
            var drop = prefab.GetComponent<ItemDrop>();
            return drop != null && drop.m_itemData != null ? drop.m_itemData.m_shared : null;
        }

        // ---------------- SkillSpecialHandler.ConjureFood 处理器 ----------------

        public static bool TryPrepareConjureCast(
            SkillPrimitivePlan plan,
            SoulState soul,
            string displayName,
            out SoulFoodRecipeSpec spec)
        {
            spec = null;
            if (plan == null || soul == null) return false;

            if (!SoulFoodRules.TryParseConjureFoodSpec(plan, out spec))
            {
                DouluoPlugin.ShowMsg((string.IsNullOrEmpty(displayName) ? "魂肴制造" : displayName) + "：魂肴配方或冷却配置无效");
                return false;
            }

            SoulFoodCastCheck check = SoulFoodRules.ValidateConjureCast(spec.CooldownSeconds, spec.SpiritCost, soul.Spirit);
            if (!check.Allowed)
            {
                ShowConjureDenyMessage(displayName, check);
                return false;
            }

            return true;
        }

        public static bool HandleConjureFood(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;

            SoulFoodRecipeSpec spec;
            if (!SoulFoodRules.TryParseConjureFoodSpec(ctx.Plan, out spec))
            {
                DouluoPlugin.ShowMsg((string.IsNullOrEmpty(ctx.DisplayName) ? "魂肴制造" : ctx.DisplayName) + "：魂肴配方参数无效");
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] TryParseConjureFoodSpec failed for skill=" + ctx.Plan.SkillId);
                }
                return true;
            }

            if (IsInPrePaidCast)
            {
                // CastSkill 已核验当前魂力并扣除资源/启动冷却，这里仍校验冷却范围与最低魂力消耗下限（防配置篡改）
                SoulFoodCastCheck cfgCheck = SoulFoodRules.ValidateConjureCast(
                    spec.CooldownSeconds, spec.SpiritCost, Math.Max(spec.SpiritCost, SoulFoodRules.MinConjureSpiritCost));
                if (!cfgCheck.Allowed)
                {
                    ShowConjureDenyMessage(ctx.DisplayName, cfgCheck);
                    return true;
                }
            }
            else
            {
                SoulFoodCastCheck check = SoulFoodRules.ValidateConjureCast(spec.CooldownSeconds, spec.SpiritCost, ctx.Soul.Spirit);
                if (!check.Allowed)
                {
                    ShowConjureDenyMessage(ctx.DisplayName, check);
                    return true;
                }
            }

            SoulFoodRecipe recipe = SoulFoodRules.Recipe(spec.RecipeId);
            if (recipe == null) return false;

            EnsurePrefabsAndEffects();
            GameObject prefab = GetFoodPrefab(spec.Prefab);
            if (prefab == null)
            {
                DouluoPlugin.ShowMsg("魂肴物品 prefab 尚未就绪：" + spec.Prefab);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] missing prefab: " + spec.Prefab);
                }
                return true;
            }

            var dropTmpl = prefab.GetComponent<ItemDrop>();
            if (dropTmpl == null || dropTmpl.m_itemData == null)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] prefab has no ItemDrop.m_itemData: " + spec.Prefab);
                }
                return true;
            }

            if (!IsInPrePaidCast)
            {
                ctx.Soul.Spirit = Mathf.Max(0f, ctx.Soul.Spirit - spec.SpiritCost);
                if (ctx.Skill != null)
                {
                    ctx.Soul.SetCooldown(ctx.Skill.Order, spec.CooldownSeconds);
                }
                ctx.Soul.Save();
            }

            SkillPrimitiveRunner.PlayPresentation(ctx);

            int crafterLevel = Mathf.Clamp(ctx.Soul.Level, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
            float crafterRingYear = ResolveCrafterRingYear(ctx.Soul, ctx.Skill);
            float bornAt = WorldNowSeconds();
            long crafterId = ctx.Caster.GetPlayerID();
            string crafterName = ctx.Caster.GetPlayerName() ?? "";

            Inventory inv = ctx.Caster.GetInventory();
            int addedToBag = 0;
            int droppedOnGround = 0;

            for (int i = 0; i < spec.BatchCount; i++)
            {
                ItemDrop.ItemData item = dropTmpl.m_itemData.Clone();
                item.m_dropPrefab = prefab;
                item.m_stack = 1;
                item.m_quality = 1;
                item.m_worldLevel = Game.m_worldLevel;
                item.m_cheated = false;
                item.m_crafterID = crafterId;
                item.m_crafterName = crafterName;
                if (item.m_customData == null) item.m_customData = new Dictionary<string, string>();

                SoulFoodCodec.WriteItemMetadata(item.m_customData, recipe, spec.Tier, crafterLevel, crafterRingYear, bornAt);
                // B6（spec §5.2）：魂肴创建点⇒传 stampWorldUid: true（唯一盖章处，写点在 PrepareSoulFoodInstance 内）。
                PrepareSoulFoodInstance(item, stampMissingTimestamp: false, stampWorldUid: true);

                bool added = false;
                if (inv != null && inv.CanAddItem(item, 1))
                {
                    item.m_pickedUp = true;
                    added = inv.AddItem(item);
                }

                if (added)
                {
                    addedToBag++;
                }
                else
                {
                    item.m_pickedUp = false;
                    Vector3 scatter = new Vector3((i - (spec.BatchCount - 1) * 0.5f) * 0.35f, 0.45f, 0f);
                    Vector3 dropPos = ctx.Caster.transform.position + ctx.Caster.transform.forward * 0.9f + scatter;
                    ItemDrop dropped = ItemDrop.DropItem(item, 1, dropPos, Quaternion.identity);
                    if (dropped != null) dropped.m_autoPickup = true;
                    droppedOnGround++;
                }
            }

            Color novaColor = recipe.Track == SoulFoodTrack.Meal
                ? new Color(0.95f, 0.78f, 0.32f, 1f)
                : new Color(0.45f, 0.95f, 0.65f, 1f);
            SkillSystem.SpawnVfx("vfx_Potion_health_medium", ctx.Caster.transform.position + Vector3.up * 1.0f);
            DdNovaRing.Spawn(ctx.Caster.transform.position, novaColor, 2.8f, 0.4f);
            // 联机表现 C · Wave 3（#32）：灵魅鸎凝成的远端重建（fxKind 11 PotionRing）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, ctx.Plan != null ? ctx.Plan.SkillId : "",
                SkillFxEventFxKind.PotionRing,
                ctx.Caster.transform.position, ctx.Caster.transform.position + Vector3.up * 1.0f,
                2.8f, 0.4f, novaColor, 0f);

            string where = droppedOnGround == 0
                ? ("放入背包 ×" + addedToBag)
                : (addedToBag > 0
                    ? ("入包 ×" + addedToBag + "，背包满掉落脚边 ×" + droppedOnGround)
                    : ("背包已满，掉落在脚边 ×" + droppedOnGround));
            DouluoPlugin.ShowMsg("灵肴鼎凝成「" + recipe.DisplayName + "」（" + where + "）");

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[SoulFood] conjure recipe=" + recipe.Id + " tier=" + spec.Tier
                    + " batch=" + spec.BatchCount + " bag=" + addedToBag + " ground=" + droppedOnGround
                    + " lv=" + crafterLevel + " year=" + crafterRingYear.ToString("0", CultureInfo.InvariantCulture)
                    + " cd=" + spec.CooldownSeconds.ToString("0.#", CultureInfo.InvariantCulture)
                    + " spirit=" + spec.SpiritCost.ToString("0.#", CultureInfo.InvariantCulture));
            }
            return true;
        }

        private static float ResolveCrafterRingYear(SoulState soul, LearnedSkill skill)
        {
            if (skill != null)
            {
                int y = SkillSystem.EffectiveRingYear(soul, skill);
                if (y > 0) return y;
            }
            if (soul != null && soul.Rings != null && soul.Rings.Count > 0)
            {
                int best = 10;
                for (int i = 0; i < soul.Rings.Count; i++)
                {
                    if (soul.Rings[i] != null && soul.Rings[i].Year > best) best = soul.Rings[i].Year;
                }
                return best;
            }
            return 10f;
        }

        private static void ShowConjureDenyMessage(string displayName, SoulFoodCastCheck check)
        {
            string prefix = string.IsNullOrEmpty(displayName) ? "魂肴制造" : displayName;
            switch (check.ReasonKey)
            {
                case SoulFoodRules.ReasonConjureCooldown:
                    DouluoPlugin.ShowMsg(prefix + "：制造冷却不在 20–30 秒范围（当前 " + check.CooldownSeconds.ToString("0.#") + "s）");
                    break;
                case SoulFoodRules.ReasonConjureSpiritTooLow:
                    DouluoPlugin.ShowMsg(prefix + "：魂力消耗低于防刷下限 " + SoulFoodRules.MinConjureSpiritCost.ToString("0"));
                    break;
                case SoulFoodRules.ReasonSpiritInsufficient:
                    DouluoPlugin.ShowMsg(prefix + "：魂力不足（还差 " + check.SpiritShortfall.ToString("0") + "）");
                    break;
                default:
                    DouluoPlugin.ShowMsg(prefix + "：无法释放");
                    break;
            }
        }

        // ---------------- 冷却 / 蜜酒互斥 / 炖菜状态同步 ----------------

        public static bool IsVanillaMeadItem(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return false;
            if (IsSoulFoodItem(item)) return false;
            if (item.m_shared.m_consumeStatusEffect != null
                && SoulFoodRules.IsVanillaMeadEffectName(item.m_shared.m_consumeStatusEffect.name))
            {
                return true;
            }
            return item.m_shared.m_isDrink;
        }

        private static long CurrentWorldUid()
        {
            // B6（spec §5.5 单源统一）：全仓世界 uid 取值口径唯一 ItemWorldStampRules.CurrentWorldUid()
            // （宿主 DouluoPlugin.Awake 注入 () => ZNet.instance != null ? ZNet.instance.GetWorldUID() : 0L）。
            // 只统一「取 uid 的单源」，键各自独立：dd_food_cd_world 是玩家侧冷却归属标记，dd_world_uid 是物品侧出生证。
            return ItemWorldStampRules.CurrentWorldUid();
        }

        private static float ReadPlayerCooldownReadyAt(Player player, string key, float now)
        {
            if (player == null || player.m_customData == null) return 0f;
            long worldUid = CurrentWorldUid();
            string savedWorldRaw;
            if (player.m_customData.TryGetValue(KeyCdWorldUid, out savedWorldRaw))
            {
                if (long.TryParse(savedWorldRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long savedWorld)
                    && worldUid != 0L && savedWorld != 0L && savedWorld != worldUid)
                {
                    return 0f;
                }
            }

            string raw;
            if (!player.m_customData.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return 0f;
            float stored;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out stored)) return 0f;
            if (float.IsNaN(stored) || float.IsInfinity(stored)) return 0f;
            if (stored - now > MaxPersistedCooldownHorizonSeconds) return 0f;
            return stored;
        }

        private static void WritePlayerCooldownTimestamp(Player player, string key, float timestamp)
        {
            if (player == null) return;
            if (player.m_customData == null) player.m_customData = new Dictionary<string, string>();
            long worldUid = CurrentWorldUid();
            if (worldUid != 0L)
            {
                player.m_customData[KeyCdWorldUid] = worldUid.ToString(CultureInfo.InvariantCulture);
            }
            player.m_customData[key] = timestamp.ToString("R", CultureInfo.InvariantCulture);
        }

        public static float GetElixirReadyAt(Player player, string recipeId, ItemDrop.ItemData item, float now)
        {
            float readyAt = 0f;
            if (!string.IsNullOrEmpty(recipeId) && s_elixirReadyAtByRecipe.TryGetValue(recipeId, out float memReady))
            {
                readyAt = Mathf.Max(readyAt, memReady);
            }
            if (player != null && !string.IsNullOrEmpty(recipeId))
            {
                readyAt = Mathf.Max(readyAt, ReadPlayerCooldownReadyAt(player, SoulFoodCodec.KeyElixirCdPrefix + recipeId, now));
            }
            if (item != null && SoulFoodCodec.TryReadItemMetadata(item.m_customData, "", out var snap))
            {
                readyAt = Mathf.Max(readyAt, snap.ItemElixirReadyAtSeconds);
            }
            return readyAt;
        }

        public static float GetMeadWindowEndsAt(Player player, ItemDrop.ItemData item, float now)
        {
            float windowEnd = s_meadWindowEndsAt;
            if (player != null)
            {
                windowEnd = Mathf.Max(windowEnd, ReadPlayerCooldownReadyAt(player, SoulFoodRules.KeyMeadWindowEndsAt, now));
            }
            if (item != null && SoulFoodCodec.TryReadItemMetadata(item.m_customData, "", out var snap))
            {
                windowEnd = Mathf.Max(windowEnd, snap.ItemMeadWindowEndsAtSeconds);
            }
            return windowEnd;
        }

        public static void OnElixirConsumed(Player player, ItemDrop.ItemData item, SoulFoodRecipe recipe)
        {
            if (player == null || recipe == null || recipe.Track != SoulFoodTrack.Elixir) return;

            float now = WorldNowSeconds();
            SoulFoodDrinkWindow win = SoulFoodRules.AfterElixirDrink(recipe, now);

            s_elixirReadyAtByRecipe[recipe.Id] = win.ElixirReadyAtSeconds;
            if (win.MeadWindowEndsAtSeconds > s_meadWindowEndsAt) s_meadWindowEndsAt = win.MeadWindowEndsAtSeconds;

            WritePlayerCooldownTimestamp(player, SoulFoodCodec.KeyElixirCdPrefix + recipe.Id, win.ElixirReadyAtSeconds);
            WritePlayerCooldownTimestamp(player, SoulFoodRules.KeyElixirReadyAt, win.ElixirReadyAtSeconds);
            WritePlayerCooldownTimestamp(player, SoulFoodRules.KeyMeadWindowEndsAt, s_meadWindowEndsAt);

            if (item != null)
            {
                if (item.m_customData == null) item.m_customData = new Dictionary<string, string>();
                item.m_customData[SoulFoodRules.KeyElixirReadyAt] = win.ElixirReadyAtSeconds.ToString("R", CultureInfo.InvariantCulture);
                item.m_customData[SoulFoodRules.KeyMeadWindowEndsAt] = s_meadWindowEndsAt.ToString("R", CultureInfo.InvariantCulture);
            }

            int crafterLevel = SoulFoodRules.MinPlayerLevel;
            float crafterRingYear = 10f;
            if (item != null && SoulFoodCodec.TryReadItemMetadata(item.m_customData, recipe.Prefab, out var snap))
            {
                crafterLevel = snap.CrafterLevel;
                crafterRingYear = snap.CrafterRingYear;
            }

            SoulElixirStats stats = SoulFoodRules.ComputeElixirStats(recipe.Id, crafterLevel, crafterRingYear);
            var soul = SoulState.Local ?? SoulState.Ensure(player);

            if (stats.InstantHeal > 0f)
            {
                player.Heal(stats.InstantHeal, true);
            }
            if (stats.InstantSpirit > 0f && soul != null)
            {
                soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + stats.InstantSpirit);
                soul.Save();
            }
            if (stats.BurstDamagePct > 0f && stats.BurstDurationSeconds > 0f && soul != null)
            {
                string srcKey = ElixirBuffSourcePrefix + recipe.Id;
                soul.Ledger.RemoveBySource(srcKey);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = srcKey,
                    DisplayName = recipe.DisplayName,
                    SourceLabel = "魂肴特饮",
                    Stat = StatusStat.DamagePct,
                    Value = stats.BurstDamagePct,
                    MaxStacks = 1,
                    Duration = stats.BurstDurationSeconds
                }, Time.time);
            }

            if (stats.BurstDamagePct > 0f)
            {
                DouluoPlugin.ShowMsg("饮用" + recipe.DisplayName + "：攻击伤害 +" + stats.BurstDamagePct.ToString("0") + "%（"
                    + stats.BurstDurationSeconds.ToString("0") + " 秒，独立冷却 " + stats.IndependentCooldownSeconds.ToString("0") + "s）");
            }
            else
            {
                DouluoPlugin.ShowMsg("饮用" + recipe.DisplayName + "：恢复 " + stats.InstantHeal.ToString("0")
                    + " 生命、" + stats.InstantSpirit.ToString("0") + " 魂力（独立冷却 " + stats.IndependentCooldownSeconds.ToString("0") + "s）");
            }

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[SoulFood] elixir consumed id=" + recipe.Id + " heal=" + stats.InstantHeal
                    + " spirit=" + stats.InstantSpirit + " burstPct=" + stats.BurstDamagePct
                    + " readyAt=" + win.ElixirReadyAtSeconds.ToString("0.0") + " meadUntil=" + s_meadWindowEndsAt.ToString("0.0"));
            }
        }

        public static void OnVanillaMeadConsumed(Player player)
        {
            if (player == null) return;
            float now = WorldNowSeconds();

            // 喝原版蜜酒：对所有特饮均调 AfterMeadDrink，绝不缩短任何一条特饮的独立冷却，只推开互斥窗口
            float maxWindowEnd = s_meadWindowEndsAt;
            var recipes = SoulFoodRules.Recipes;
            for (int i = 0; i < recipes.Count; i++)
            {
                SoulFoodRecipe r = recipes[i];
                if (r.Track != SoulFoodTrack.Elixir) continue;
                float curReady = GetElixirReadyAt(player, r.Id, null, now);
                SoulFoodDrinkWindow win = SoulFoodRules.AfterMeadDrink(now, curReady);
                s_elixirReadyAtByRecipe[r.Id] = win.ElixirReadyAtSeconds;
                WritePlayerCooldownTimestamp(player, SoulFoodCodec.KeyElixirCdPrefix + r.Id, win.ElixirReadyAtSeconds);
                if (win.MeadWindowEndsAtSeconds > maxWindowEnd) maxWindowEnd = win.MeadWindowEndsAtSeconds;
            }

            s_meadWindowEndsAt = maxWindowEnd;
            WritePlayerCooldownTimestamp(player, SoulFoodRules.KeyMeadWindowEndsAt, s_meadWindowEndsAt);

            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[SoulFood] vanilla mead consumed -> meadExclusionUntil=" + s_meadWindowEndsAt.ToString("0.0"));
            }
        }

        public static void OnMealEaten(Player player, ItemDrop.ItemData item, SoulFoodRecipe recipe)
        {
            if (player == null || item == null || recipe == null || recipe.Track != SoulFoodTrack.Meal) return;

            var foods = player.GetFoods();
            if (foods != null)
            {
                for (int i = 0; i < foods.Count; i++)
                {
                    Player.Food f = foods[i];
                    if (f == null || f.m_item == null || f.m_item.m_shared == null) continue;
                    bool samePrefab = item.m_dropPrefab != null && string.Equals(f.m_name, item.m_dropPrefab.name, StringComparison.Ordinal);
                    bool sameName = string.Equals(f.m_item.m_shared.m_name, item.m_shared.m_name, StringComparison.Ordinal);
                    if (samePrefab || sameName)
                    {
                        f.m_item = item;
                        f.m_time = item.m_shared.m_foodBurnTime;
                        f.m_health = item.m_shared.m_food;
                        f.m_stamina = item.m_shared.m_foodStamina;
                        break;
                    }
                }
            }

            SaveActiveMealsToPlayer(player);

            var soul = SoulState.Local ?? SoulState.Ensure(player);
            if (recipe.Id == "spirit_stew" && soul != null)
            {
                SoulFoodItemSnapshot snap;
                int lv = SoulFoodRules.MinPlayerLevel;
                float yr = 10f;
                if (SoulFoodCodec.TryReadItemMetadata(item.m_customData, recipe.Prefab, out snap))
                {
                    lv = snap.CrafterLevel;
                    yr = snap.CrafterRingYear;
                }
                SoulFoodStats stats = SoulFoodRules.ComputeStats(recipe.Id, lv, yr);
                ApplySpiritStewBuffs(soul, stats, stats.BurnTimeSeconds, restoreInstantSpirit: true);
            }

            try
            {
                if (s_playerUpdateFoodMethod != null)
                {
                    s_playerUpdateFoodMethod.Invoke(player, new object[] { 0f, true });
                }
            }
            catch (Exception ue)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] UpdateFood refresh failed: " + ue.Message);
                }
            }
        }

        private static void ApplySpiritStewBuffs(SoulState soul, SoulFoodStats stats, float remainingTimeSeconds, bool restoreInstantSpirit)
        {
            if (soul == null || stats.RecipeId != "spirit_stew") return;
            float dur = Mathf.Max(2f, remainingTimeSeconds);
            if (stats.FoodEitrOrSpirit > 0f)
            {
                soul.Ledger.RemoveBySource(StewSpiritSourceKey);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = StewSpiritSourceKey,
                    DisplayName = "魂肴·回魂炖",
                    SourceLabel = "回魂抗性炖菜",
                    Stat = StatusStat.SpiritMaxFlat,
                    Value = stats.FoodEitrOrSpirit,
                    MaxStacks = 1,
                    Duration = dur
                }, Time.time);

                if (restoreInstantSpirit)
                {
                    soul.Spirit = Mathf.Min(soul.SpiritMax, soul.Spirit + stats.FoodEitrOrSpirit);
                    soul.Save();
                }
            }

            if (stats.ResistBonusPct > 0f)
            {
                soul.Ledger.RemoveBySource(StewResistSourceKey);
                soul.Ledger.Apply(new StatusRequest
                {
                    SourceKey = StewResistSourceKey,
                    DisplayName = "魂肴·炖菜抗性",
                    SourceLabel = "回魂抗性炖菜",
                    Stat = StatusStat.ResAllPct,
                    Value = stats.ResistBonusPct,
                    MaxStacks = 1,
                    Duration = dur
                }, Time.time);
            }
        }

        public static void Tick(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            SyncActiveMealBuffs(player, soul);
        }

        public static void SyncActiveMealBuffs(Player player, SoulState soul)
        {
            if (player == null || soul == null) return;
            try
            {
                var foods = player.GetFoods();
                Player.Food stewFood = null;
                if (foods != null)
                {
                    for (int i = 0; i < foods.Count; i++)
                    {
                        var f = foods[i];
                        if (f == null || f.m_item == null) continue;
                        if (TryGetSoulFoodRecipe(f.m_item, out var rec) && rec.Id == "spirit_stew")
                        {
                            stewFood = f;
                            break;
                        }
                    }
                }

                if (stewFood == null || stewFood.m_time <= 0f)
                {
                    soul.Ledger.RemoveBySource(StewSpiritSourceKey);
                    soul.Ledger.RemoveBySource(StewResistSourceKey);
                    return;
                }

                int lv = SoulFoodRules.MinPlayerLevel;
                float yr = 10f;
                if (SoulFoodCodec.TryReadItemMetadata(stewFood.m_item.m_customData, "DdFood_SpiritStew", out var snap))
                {
                    lv = snap.CrafterLevel;
                    yr = snap.CrafterRingYear;
                }
                SoulFoodStats stats = SoulFoodRules.ComputeStats("spirit_stew", lv, yr);
                ApplySpiritStewBuffs(soul, stats, stewFood.m_time, restoreInstantSpirit: false);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] SyncActiveMealBuffs failed: " + e.Message);
                }
            }
        }

        public static void ClearActiveMealBuffs(Player player)
        {
            if (player != null && player.m_customData != null)
            {
                player.m_customData.Remove(SoulFoodCodec.KeyActiveFoods);
            }
            var soul = SoulState.Local;
            if (soul != null)
            {
                soul.Ledger.RemoveBySource(StewSpiritSourceKey);
                soul.Ledger.RemoveBySource(StewResistSourceKey);
            }
        }

        public static void SaveActiveMealsToPlayer(Player player)
        {
            if (player == null) return;
            var foods = player.GetFoods();
            var records = new List<ActiveSoulMealRecord>();
            if (foods != null)
            {
                for (int i = 0; i < foods.Count; i++)
                {
                    var f = foods[i];
                    if (f == null || f.m_item == null) continue;
                    if (!TryGetSoulFoodRecipe(f.m_item, out var rec) || rec.Track != SoulFoodTrack.Meal) continue;
                    int lv = SoulFoodRules.MinPlayerLevel;
                    float yr = 10f;
                    int tier = 0;
                    if (SoulFoodCodec.TryReadItemMetadata(f.m_item.m_customData, rec.Prefab, out var snap))
                    {
                        lv = snap.CrafterLevel;
                        yr = snap.CrafterRingYear;
                        tier = snap.Tier;
                    }
                    records.Add(new ActiveSoulMealRecord
                    {
                        Prefab = rec.Prefab,
                        CrafterLevel = lv,
                        CrafterRingYear = yr,
                        Tier = tier
                    });
                }
            }

            if (player.m_customData == null) player.m_customData = new Dictionary<string, string>();
            string encoded = SoulFoodCodec.EncodeActiveMeals(records);
            if (string.IsNullOrEmpty(encoded)) player.m_customData.Remove(SoulFoodCodec.KeyActiveFoods);
            else player.m_customData[SoulFoodCodec.KeyActiveFoods] = encoded;
        }

        public static void RestoreActiveMealsOnLoad(Player player)
        {
            if (player == null || player.m_customData == null) return;
            string raw;
            if (!player.m_customData.TryGetValue(SoulFoodCodec.KeyActiveFoods, out raw) || string.IsNullOrEmpty(raw)) return;
            List<ActiveSoulMealRecord> records = SoulFoodCodec.DecodeActiveMeals(raw);
            if (records.Count == 0) return;

            var foods = player.GetFoods();
            if (foods == null || foods.Count == 0) return;

            var recByPrefab = new Dictionary<string, ActiveSoulMealRecord>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < records.Count; i++)
            {
                recByPrefab[records[i].Prefab] = records[i];
            }

            bool updated = false;
            for (int i = 0; i < foods.Count; i++)
            {
                Player.Food f = foods[i];
                if (f == null || string.IsNullOrEmpty(f.m_name)) continue;
                ActiveSoulMealRecord rec;
                if (!recByPrefab.TryGetValue(f.m_name, out rec)) continue;
                SoulFoodRecipe recipe = SoulFoodRules.Recipe(rec.Prefab);
                if (recipe == null || recipe.Track != SoulFoodTrack.Meal) continue;
                if (f.m_item == null) continue;

                // 绝不突变 prefab 共享 m_itemData：先克隆再写入私有 m_customData 与私有 m_shared
                ItemDrop.ItemData privateItem = f.m_item.Clone();
                if (privateItem.m_customData == null) privateItem.m_customData = new Dictionary<string, string>();
                SoulFoodCodec.WriteItemMetadata(
                    privateItem.m_customData,
                    recipe,
                    rec.Tier,
                    rec.CrafterLevel,
                    rec.CrafterRingYear,
                    WorldNowSeconds());
                PrepareSoulFoodInstance(privateItem, stampMissingTimestamp: false);
                f.m_item = privateItem;
                updated = true;
            }

            if (updated)
            {
                try
                {
                    if (s_playerUpdateFoodMethod != null)
                    {
                        s_playerUpdateFoodMethod.Invoke(player, new object[] { 0f, true });
                    }
                }
                catch (Exception ue)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[SoulFood] RestoreActiveMeals UpdateFood failed: " + ue.Message);
                    }
                }
                var soul = SoulState.Local ?? SoulState.Ensure(player);
                if (soul != null) SyncActiveMealBuffs(player, soul);
            }
        }

        public static void ShowThrottledDenyMsg(string msg)
        {
            if (Time.unscaledTime - s_lastDeniedMsgTime < 0.6f) return;
            s_lastDeniedMsgTime = Time.unscaledTime;
            DouluoPlugin.ShowMsg(msg);
        }

        /// <summary>
        /// B6（spec §5.3/§5.4）：魂肴食用出生证门（CanEat / EatFood / CanConsumeItem 三个既有闸门补丁共用）。
        /// Mismatch / Unstamped 一律硬拒（P2-a）＋人话节流提示＋日志＋审计（WorldStampHost 单源）；原版物品直接放行。
        /// </summary>
        public static bool AllowConsumeWorldStamp(ItemDrop.ItemData item, SoulFoodRecipe recipe, bool notify = true)
        {
            string label = recipe != null && !string.IsNullOrEmpty(recipe.DisplayName)
                ? recipe.DisplayName
                : (item != null && item.m_dropPrefab != null ? item.m_dropPrefab.name : "food");
            return WorldStampHost.AllowUse(item != null ? item.m_customData : null, "food", label, notify);
        }

        /// <summary>
        /// 立即重算食物上限（M5-11 切片 C：真身开始/结束触发）。复用官方入口 UpdateFood(0f, true)——
        /// forceUpdate=true 跳过回血段，只把 GetTotalFoodValue → SetMaxHealth/Stamina/Eitr 走一遍；
        /// 真身态在 PatchTrueBodyFoodValue 的 postfix 内按 scope 应用/撤销 +25%。
        /// </summary>
        public static void RefreshFoodValues(Player player)
        {
            if (player == null) return;
            try
            {
                if (s_playerUpdateFoodMethod != null)
                {
                    s_playerUpdateFoodMethod.Invoke(player, new object[] { 0f, true });
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] TrueBody food refresh failed: " + e.Message);
                }
            }
        }
    }

    // ---------------- Harmony 补丁：Tooltip / 防卖 / 世界时间保质期 / 双轨消耗 / 蜜酒互斥 ----------------

    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetTooltip", new Type[] { typeof(int) })]
    public static class PatchSoulFoodTooltip
    {
        [HarmonyPriority(Priority.Normal)]
        static void Prefix(ItemDrop.ItemData __instance)
        {
            try
            {
                if (__instance == null) return;
                if (SoulFoodRuntime.IsSoulFoodItem(__instance))
                {
                    SoulFoodRuntime.PrepareSoulFoodInstance(__instance, stampMissingTimestamp: false);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] GetTooltip prefix failed: " + e.Message);
                }
            }
        }

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(ItemDrop.ItemData __instance, ref string __result)
        {
            try
            {
                if (__instance == null) return;
                string prefabName = __instance.m_dropPrefab != null ? __instance.m_dropPrefab.name : "";
                SoulFoodItemSnapshot snap;
                if (!SoulFoodCodec.TryReadItemMetadata(__instance.m_customData, prefabName, out snap)) return;

                string body = SoulFoodCodec.BuildTooltipBody(snap, SoulFoodRuntime.WorldNowSeconds());
                if (!string.IsNullOrEmpty(body))
                {
                    __result = (__result ?? "") + body;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] GetTooltip postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(ItemDrop.ItemData), "GetValue")]
    public static class PatchSoulFoodGetValue
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(ItemDrop.ItemData __instance, ref int __result)
        {
            try
            {
                if (__instance != null && SoulFoodRuntime.IsSoulFoodItem(__instance))
                {
                    __result = SoulFoodRules.SellValue;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] GetValue postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(StoreGui), "SellItem")]
    public static class PatchSoulFoodStoreSellItem
    {
        private static readonly MethodInfo GetSellableMethod =
            AccessTools.Method(typeof(StoreGui), "GetSellableItem");

        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(StoreGui __instance)
        {
            try
            {
                if (__instance == null || GetSellableMethod == null) return true;
                var sellable = GetSellableMethod.Invoke(__instance, null) as ItemDrop.ItemData;
                if (sellable != null && SoulFoodRuntime.IsSoulFoodItem(sellable))
                {
                    DouluoPlugin.ShowMsg(L.T("food_no_sell_msg"));
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] StoreGui.SellItem prefix failed: " + e.Message);
                }
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Player), "CanEat")]
    public static class PatchSoulFoodCanEat
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, ItemDrop.ItemData item, bool showMessages, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || item == null) return true;
                string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : "";
                SoulFoodItemSnapshot snap;
                if (!SoulFoodCodec.TryReadItemMetadata(item.m_customData, prefabName, out snap)) return true;

                SoulFoodRuntime.PrepareSoulFoodInstance(item, stampMissingTimestamp: false);
                SoulFoodRecipe recipe = SoulFoodRules.Recipe(snap.RecipeId);
                if (recipe == null) return true;

                // B6（spec §5.3/§5.4）：出生证硬拒（Mismatch/Unstamped，P2-a）——位在食用之前。
                if (!SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe, showMessages))
                {
                    __result = false;
                    return false;
                }

                if (recipe.Track == SoulFoodTrack.Elixir)
                {
                    __result = false;
                    return false;
                }

                bool expired;
                float unusedRemain;
                SoulFoodCodec.EvaluateExpiry(snap, SoulFoodRuntime.WorldNowSeconds(), out expired, out unusedRemain);
                if (expired)
                {
                    if (showMessages)
                    {
                        SoulFoodRuntime.ShowThrottledDenyMsg(L.F("food_expired_msg", recipe.DisplayName));
                    }
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.CanEat prefix failed: " + e.Message);
                }
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Player), "EatFood")]
    public static class PatchSoulFoodEatFood
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, ItemDrop.ItemData item, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || item == null) return true;
                string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : "";
                SoulFoodItemSnapshot snap;
                if (!SoulFoodCodec.TryReadItemMetadata(item.m_customData, prefabName, out snap)) return true;

                SoulFoodRuntime.PrepareSoulFoodInstance(item, stampMissingTimestamp: false);
                SoulFoodRecipe recipe = SoulFoodRules.Recipe(snap.RecipeId);
                if (recipe == null || recipe.Track == SoulFoodTrack.Elixir)
                {
                    __result = false;
                    return false;
                }

                // B6（spec §5.3/§5.4）：出生证硬拒（Mismatch/Unstamped，P2-a）——位在 EatFood 之前。
                if (!SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe))
                {
                    __result = false;
                    return false;
                }

                bool expired;
                float unusedRemain;
                SoulFoodCodec.EvaluateExpiry(snap, SoulFoodRuntime.WorldNowSeconds(), out expired, out unusedRemain);
                if (expired)
                {
                    SoulFoodRuntime.ShowThrottledDenyMsg(L.F("food_expired_msg", recipe.DisplayName));
                    __result = false;
                    return false;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.EatFood prefix failed: " + e.Message);
                }
            }
            return true;
        }

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance, ItemDrop.ItemData item, bool __result)
        {
            try
            {
                if (!__result || __instance == null || __instance != Player.m_localPlayer || item == null) return;
                SoulFoodRecipe recipe;
                if (!SoulFoodRuntime.TryGetSoulFoodRecipe(item, out recipe)) return;
                SoulFoodRuntime.OnMealEaten(__instance, item, recipe);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.EatFood postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Player), "CanConsumeItem")]
    public static class PatchSoulFoodCanConsumeItem
    {
        [HarmonyPriority(Priority.Normal)]
        static bool Prefix(Player __instance, ItemDrop.ItemData item, ref bool __result)
        {
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || item == null) return true;
                float now = SoulFoodRuntime.WorldNowSeconds();

                string prefabName = item.m_dropPrefab != null ? item.m_dropPrefab.name : "";
                SoulFoodItemSnapshot snap;
                if (SoulFoodCodec.TryReadItemMetadata(item.m_customData, prefabName, out snap))
                {
                    SoulFoodRuntime.PrepareSoulFoodInstance(item, stampMissingTimestamp: false);
                    SoulFoodRecipe recipe = SoulFoodRules.Recipe(snap.RecipeId);
                    if (recipe == null) return true;

                    // B6（spec §5.3/§5.4）：出生证硬拒（Mismatch/Unstamped，P2-a）——位在 ConsumeItem 之前。
                    if (!SoulFoodRuntime.AllowConsumeWorldStamp(item, recipe))
                    {
                        __result = false;
                        return false;
                    }

                    bool expired;
                    float unusedRemain;
                    SoulFoodCodec.EvaluateExpiry(snap, now, out expired, out unusedRemain);
                    if (expired)
                    {
                        SoulFoodRuntime.ShowThrottledDenyMsg(L.F("food_expired_msg", recipe.DisplayName));
                        __result = false;
                        return false;
                    }

                    if (recipe.Track == SoulFoodTrack.Elixir)
                    {
                        float readyAt = SoulFoodRuntime.GetElixirReadyAt(__instance, recipe.Id, item, now);
                        float meadUntil = SoulFoodRuntime.GetMeadWindowEndsAt(__instance, item, now);
                        SoulFoodDrinkVerdict verdict = SoulFoodRules.EvalElixirDrink(now, readyAt, meadUntil);
                        if (!verdict.Allowed)
                        {
                            if (verdict.ReasonKey == SoulFoodRules.ReasonElixirCooldown)
                            {
                                SoulFoodRuntime.ShowThrottledDenyMsg(L.F(
                                    "food_elixir_cd_msg",
                                    recipe.DisplayName,
                                    Mathf.CeilToInt(verdict.ElixirRemainingSeconds)));
                            }
                            else
                            {
                                SoulFoodRuntime.ShowThrottledDenyMsg(L.F(
                                    "food_mead_win_msg",
                                    Mathf.CeilToInt(verdict.MeadWindowRemainingSeconds)));
                            }
                            __result = false;
                            return false;
                        }
                    }
                    return true;
                }

                // 原版蜜酒（Potion*）：检查是否处于魂肴特饮开启的互斥窗口内
                if (SoulFoodRuntime.IsVanillaMeadItem(item))
                {
                    float meadUntil = SoulFoodRuntime.GetMeadWindowEndsAt(__instance, null, now);
                    float remain;
                    if (!SoulFoodCodec.CanDrinkVanillaMead(now, meadUntil, out remain))
                    {
                        SoulFoodRuntime.ShowThrottledDenyMsg(L.F("food_to_mead_win_msg", Mathf.CeilToInt(remain)));
                        __result = false;
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.CanConsumeItem prefix failed: " + e.Message);
                }
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Player), "ConsumeItem")]
    public static class PatchSoulFoodConsumeItem
    {
        public struct ConsumeState
        {
            public bool IsLocal;
            public SoulFoodRecipe Recipe;
            public bool IsVanillaMead;
            public ItemDrop.ItemData Item;
        }

        [HarmonyPriority(Priority.Normal)]
        static void Prefix(Player __instance, ItemDrop.ItemData item, out ConsumeState __state)
        {
            __state = default(ConsumeState);
            try
            {
                if (__instance == null || __instance != Player.m_localPlayer || item == null) return;
                __state.IsLocal = true;
                __state.Item = item;
                if (SoulFoodRuntime.TryGetSoulFoodRecipe(item, out var recipe))
                {
                    SoulFoodRuntime.PrepareSoulFoodInstance(item, stampMissingTimestamp: false);
                    __state.Recipe = recipe;
                }
                else if (SoulFoodRuntime.IsVanillaMeadItem(item))
                {
                    __state.IsVanillaMead = true;
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.ConsumeItem prefix failed: " + e.Message);
                }
            }
        }

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance, bool __result, ConsumeState __state)
        {
            try
            {
                if (!__result || !__state.IsLocal || __instance == null) return;
                if (__state.Recipe != null && __state.Recipe.Track == SoulFoodTrack.Elixir)
                {
                    SoulFoodRuntime.OnElixirConsumed(__instance, __state.Item, __state.Recipe);
                }
                else if (__state.IsVanillaMead)
                {
                    SoulFoodRuntime.OnVanillaMeadConsumed(__instance);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.ConsumeItem postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Player), "ClearFood")]
    public static class PatchSoulFoodClearFood
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance)
        {
            try
            {
                if (__instance != null && __instance == Player.m_localPlayer)
                {
                    SoulFoodRuntime.ClearActiveMealBuffs(__instance);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.ClearFood postfix failed: " + e.Message);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Player), "Load")]
    public static class PatchSoulFoodPlayerLoad
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance)
        {
            try
            {
                if (__instance != null && __instance == Player.m_localPlayer)
                {
                    SoulFoodRuntime.RestoreActiveMealsOnLoad(__instance);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] Player.Load postfix failed: " + e.Message);
                }
            }
        }
    }

    // ---------------- M5-11 切片 C：真身期食物上限 +25%（P2：只放大 hp/stamina/eitr 食物贡献，不含 regen） ----------------

    [HarmonyPatch(typeof(Player), "GetTotalFoodValue")]
    public static class PatchTrueBodyFoodValue
    {
        // 基值字段（probe D1）：m_baseHP / m_baseStamina；eitr 基值恒 0
        private static readonly System.Reflection.FieldInfo s_baseHpField =
            AccessTools.Field(typeof(Player), "m_baseHP");
        private static readonly System.Reflection.FieldInfo s_baseStaminaField =
            AccessTools.Field(typeof(Player), "m_baseStamina");
        private static bool s_baseFieldMissingWarned;

        [HarmonyPriority(Priority.Normal)]
        static void Postfix(Player __instance, ref float hp, ref float stamina, ref float eitr)
        {
            try
            {
                // —— scope 红线（P2）：仅「本地玩家 + 真身激活 + SupportFood 档（W22）」三者同时成立才放大 ——
                bool isLocal = __instance != null && __instance == Player.m_localPlayer;
                var soul = SoulState.Local;
                bool trueBodyActive = soul != null && soul.TrueBodyUntil > 0f && Time.time < soul.TrueBodyUntil;
                bool isSupportFood = soul != null && TrueBodyRules.FoodSpecFor(soul.SoulId, soul.SoulCategory).HasValue;
                if (!TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(isLocal, trueBodyActive, isSupportFood)) return;

                // 基值字段缺失：宁可放弃放大，也不能把基值一并 ×1.25（安全回落，仅告警一次）
                if (s_baseHpField == null || s_baseStaminaField == null)
                {
                    if (!s_baseFieldMissingWarned)
                    {
                        s_baseFieldMissingWarned = true;
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[SoulFood] GetTotalFoodValue base field missing; truebody food boost disabled");
                        }
                    }
                    return;
                }

                float baseHp = (float)s_baseHpField.GetValue(__instance);
                float baseStamina = (float)s_baseStaminaField.GetValue(__instance);

                // 只放大食物贡献（总值 − 基值），基值保留；eitr 基值 0 → 等价直接乘（probe P2，regen 独立通道不进本补丁）
                hp = TrueBodyProjectileRules.ApplyFoodContribution(baseHp, hp);
                stamina = TrueBodyProjectileRules.ApplyFoodContribution(baseStamina, stamina);
                eitr = TrueBodyProjectileRules.ApplyFoodContribution(0f, eitr);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] GetTotalFoodValue postfix failed: " + e.Message);
                }
            }
        }
    }

    // 真身开始：立即重算食物上限（面板无 1s 延迟；+25% 在 PatchTrueBodyFoodValue postfix 内按 scope 生效）
    [HarmonyPatch(typeof(SkillSystem), "TrueBody")]
    public static class PatchTrueBodyFoodRefreshOnStart
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SoulState soul, Player player)
        {
            try
            {
                SoulFoodRuntime.RefreshFoodValues(player);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] TrueBody start food refresh failed: " + e.Message);
                }
            }
        }
    }

    // 真身结束（到期/死亡/切魂共用 EndTrueBody 统一入口）：立即重算食物上限（撤销 +25%）
    [HarmonyPatch(typeof(SkillSystem), "EndTrueBody")]
    public static class PatchTrueBodyFoodRefreshOnEnd
    {
        [HarmonyPriority(Priority.Normal)]
        static void Postfix(SoulState soul, Player player)
        {
            try
            {
                SoulFoodRuntime.RefreshFoodValues(player);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[SoulFood] TrueBody end food refresh failed: " + e.Message);
                }
            }
        }
    }
}
