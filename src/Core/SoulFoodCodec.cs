using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// 魂肴物品 `ItemData.m_customData` 的结构化快照（零 Unity / Valheim 引用）。
    /// </summary>
    public sealed class SoulFoodItemSnapshot
    {
        public string RecipeId = "";
        public SoulFoodTrack Track;
        public int Tier;
        public int CrafterLevel = SoulFoodRules.MinPlayerLevel;
        public float CrafterRingYear = 10f;
        public float CreatedAtSeconds;
        public float ShelfLifeSeconds;
        public float ExpiresAtSeconds;
        public bool HasBornKey;
        public bool HasShelfKey;
        public bool HasExpireKey;
        public bool HasCorruptTimestamp;
        public float ItemElixirReadyAtSeconds;
        public float ItemMeadWindowEndsAtSeconds;

        public bool HasTimestampMetadata
        {
            get { return HasBornKey || HasShelfKey || HasExpireKey; }
        }
    }

    public sealed class ActiveSoulMealRecord
    {
        public string Prefab = "";
        public int CrafterLevel = SoulFoodRules.MinPlayerLevel;
        public float CrafterRingYear = 10f;
        public int Tier;
    }

    /// <summary>
    /// 工单 06 切片 B 纯核心编解码与规则适配：
    /// 负责 `dd_food_*` 自定义数据读写、保守保质期校验、蜜酒双向互斥判定、
    /// 动态 Tooltip 文案构造与跨重登主食档案编解码（零 Unity 依赖，可离线 xUnit 覆盖）。
    /// </summary>
    public static class SoulFoodCodec
    {
        public const string KeyCrafterLevel = "dd_food_lv";
        public const string KeyCrafterRingYear = "dd_food_year";
        public const string KeyActiveFoods = "dd_active_foods";
        public const string KeyElixirCdPrefix = "dd_food_cd_until:";

        public static void WriteItemMetadata(
            IDictionary<string, string> customData,
            SoulFoodRecipe recipe,
            int tier,
            int crafterLevel,
            float crafterRingYear,
            float bornAtSeconds)
        {
            if (customData == null || recipe == null) return;

            int clampedTier = Math.Clamp(tier, 0, SoulFoodRules.MaxTier);
            int clampedLv = Math.Clamp(crafterLevel, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
            float safeYear = (float.IsNaN(crafterRingYear) || float.IsInfinity(crafterRingYear) || crafterRingYear < 10f)
                ? 10f
                : crafterRingYear;
            float safeBorn = (float.IsNaN(bornAtSeconds) || float.IsInfinity(bornAtSeconds)) ? 0f : bornAtSeconds;
            float shelf = recipe.ShelfLifeSeconds;
            float expiresAt = SoulFoodRules.ExpiresAtSeconds(safeBorn, shelf);

            customData[SoulFoodRules.KeyFoodKind] = recipe.Track == SoulFoodTrack.Meal ? "meal" : "elixir";
            customData[SoulFoodRules.KeyFoodRecipe] = recipe.Id;
            customData[SoulFoodRules.KeyFoodTier] = clampedTier.ToString(CultureInfo.InvariantCulture);
            customData[KeyCrafterLevel] = clampedLv.ToString(CultureInfo.InvariantCulture);
            customData[KeyCrafterRingYear] = Math.Round(safeYear, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
            customData[SoulFoodRules.KeyCreatedAt] = safeBorn.ToString("R", CultureInfo.InvariantCulture);
            customData[SoulFoodRules.KeyShelfLife] = shelf.ToString("R", CultureInfo.InvariantCulture);
            customData[SoulFoodRules.KeyExpiresAt] = expiresAt.ToString("R", CultureInfo.InvariantCulture);
        }

        public static bool TryReadItemMetadata(
            IDictionary<string, string> customData,
            string fallbackPrefabName,
            out SoulFoodItemSnapshot snapshot)
        {
            snapshot = null;

            string recipeToken = null;
            if (customData != null)
            {
                customData.TryGetValue(SoulFoodRules.KeyFoodRecipe, out recipeToken);
            }

            SoulFoodRecipe recipe;
            if (!SoulFoodRules.TryResolveRecipe(recipeToken, out recipe)
                && !SoulFoodRules.TryResolveRecipe(fallbackPrefabName, out recipe))
            {
                return false;
            }

            int tier = 0;
            bool hasLevel = false;
            int lv = SoulFoodRules.MinPlayerLevel;
            bool hasYear = false;
            float ringYear = 10f;

            if (customData != null)
            {
                string tierRaw;
                if (customData.TryGetValue(SoulFoodRules.KeyFoodTier, out tierRaw) && !string.IsNullOrEmpty(tierRaw))
                {
                    if (tierRaw.IndexOf(':') >= 0)
                    {
                        string[] parts = tierRaw.Split(':');
                        int parsedTier;
                        if (parts.Length > 0 && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedTier))
                        {
                            tier = Math.Clamp(parsedTier, 0, SoulFoodRules.MaxTier);
                        }
                        int parsedLv;
                        if (parts.Length > 1 && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLv))
                        {
                            lv = Math.Clamp(parsedLv, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
                            hasLevel = true;
                        }
                        float parsedYear;
                        if (parts.Length > 2 && float.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsedYear)
                            && !float.IsNaN(parsedYear) && !float.IsInfinity(parsedYear) && parsedYear > 0f)
                        {
                            ringYear = parsedYear;
                            hasYear = true;
                        }
                    }
                    else
                    {
                        int parsedTier;
                        if (int.TryParse(tierRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedTier))
                        {
                            tier = Math.Clamp(parsedTier, 0, SoulFoodRules.MaxTier);
                        }
                    }
                }

                string lvRaw;
                if (customData.TryGetValue(KeyCrafterLevel, out lvRaw) && !string.IsNullOrEmpty(lvRaw))
                {
                    int parsedLv;
                    if (int.TryParse(lvRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLv))
                    {
                        lv = Math.Clamp(parsedLv, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
                        hasLevel = true;
                    }
                }

                string yearRaw;
                if (customData.TryGetValue(KeyCrafterRingYear, out yearRaw) && !string.IsNullOrEmpty(yearRaw))
                {
                    float parsedYear;
                    if (float.TryParse(yearRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsedYear)
                        && !float.IsNaN(parsedYear) && !float.IsInfinity(parsedYear) && parsedYear > 0f)
                    {
                        ringYear = parsedYear;
                        hasYear = true;
                    }
                }
            }

            // 兜底：若仅写了 dd_food_tier 而未写 lv/year（例如控制台构造测试物），按品阶映射阶梯
            if (!hasLevel && tier > 0)
            {
                lv = Math.Clamp(1 + tier * 12, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
            }
            if (!hasYear && tier > 0)
            {
                int decades = Math.Clamp((tier + 1) / 2, 0, 4);
                ringYear = (float)Math.Pow(10d, 1 + decades);
            }

            var s = new SoulFoodItemSnapshot
            {
                RecipeId = recipe.Id,
                Track = recipe.Track,
                Tier = tier,
                CrafterLevel = lv,
                CrafterRingYear = ringYear,
                ShelfLifeSeconds = recipe.ShelfLifeSeconds
            };

            if (customData != null)
            {
                string raw;
                if (customData.TryGetValue(SoulFoodRules.KeyCreatedAt, out raw))
                {
                    s.HasBornKey = true;
                    float v;
                    if (!TryParseFiniteFloat(raw, out v)) s.HasCorruptTimestamp = true;
                    else s.CreatedAtSeconds = v;
                }
                if (customData.TryGetValue(SoulFoodRules.KeyShelfLife, out raw))
                {
                    s.HasShelfKey = true;
                    float v;
                    if (!TryParseFiniteFloat(raw, out v) || v <= 0f) s.HasCorruptTimestamp = true;
                    else s.ShelfLifeSeconds = v;
                }
                if (customData.TryGetValue(SoulFoodRules.KeyExpiresAt, out raw))
                {
                    s.HasExpireKey = true;
                    float v;
                    if (!TryParseFiniteFloat(raw, out v)) s.HasCorruptTimestamp = true;
                    else s.ExpiresAtSeconds = v;
                }
                if (customData.TryGetValue(SoulFoodRules.KeyElixirReadyAt, out raw))
                {
                    float v;
                    if (TryParseFiniteFloat(raw, out v)) s.ItemElixirReadyAtSeconds = v;
                }
                if (customData.TryGetValue(SoulFoodRules.KeyMeadWindowEndsAt, out raw))
                {
                    float v;
                    if (TryParseFiniteFloat(raw, out v)) s.ItemMeadWindowEndsAtSeconds = v;
                }
            }

            snapshot = s;
            return true;
        }

        public static void EvaluateExpiry(
            SoulFoodItemSnapshot snapshot,
            float nowSeconds,
            out bool expired,
            out float remainingSeconds)
        {
            expired = true;
            remainingSeconds = 0f;

            if (snapshot == null || snapshot.HasCorruptTimestamp
                || float.IsNaN(nowSeconds) || float.IsInfinity(nowSeconds))
            {
                return;
            }

            SoulFoodRecipe recipe = SoulFoodRules.Recipe(snapshot.RecipeId);
            if (recipe == null) return;

            float effectiveShelf = snapshot.HasShelfKey ? snapshot.ShelfLifeSeconds : recipe.ShelfLifeSeconds;
            if (float.IsNaN(effectiveShelf) || float.IsInfinity(effectiveShelf) || effectiveShelf <= 0f)
            {
                return;
            }

            if (snapshot.HasExpireKey)
            {
                if (nowSeconds >= snapshot.ExpiresAtSeconds)
                {
                    expired = true;
                    remainingSeconds = 0f;
                    return;
                }

                float remByExpire = Math.Min(effectiveShelf, Math.Max(0f, snapshot.ExpiresAtSeconds - nowSeconds));
                if (snapshot.HasBornKey)
                {
                    if (SoulFoodRules.IsExpired(snapshot.CreatedAtSeconds, effectiveShelf, nowSeconds))
                    {
                        expired = true;
                        remainingSeconds = 0f;
                        return;
                    }
                    float remByBorn = SoulFoodRules.RemainingShelfLifeSeconds(snapshot.CreatedAtSeconds, effectiveShelf, nowSeconds);
                    remainingSeconds = Math.Min(remByExpire, remByBorn);
                    expired = remainingSeconds <= 0f;
                    return;
                }

                remainingSeconds = remByExpire;
                expired = remainingSeconds <= 0f;
                return;
            }

            if (snapshot.HasBornKey)
            {
                expired = SoulFoodRules.IsExpired(snapshot.CreatedAtSeconds, effectiveShelf, nowSeconds);
                remainingSeconds = SoulFoodRules.RemainingShelfLifeSeconds(snapshot.CreatedAtSeconds, effectiveShelf, nowSeconds);
                return;
            }

            // 已识别为魂肴（dd_food_*）却缺失任何时间戳元数据：保守判为已过期。
            // 绝不在消费/tooltip 现场补写当前时间续命；合法时间戳只在 conjure_food 制造产出
            // 与调试/测试构造时写入（SoulFoodCodec.WriteItemMetadata）。
            expired = true;
            remainingSeconds = 0f;
        }

        public static bool CanDrinkVanillaMead(float nowSeconds, float meadWindowEndsAtSeconds, out float remainingSeconds)
        {
            if (float.IsNaN(nowSeconds) || float.IsInfinity(nowSeconds)
                || float.IsNaN(meadWindowEndsAtSeconds) || float.IsInfinity(meadWindowEndsAtSeconds))
            {
                remainingSeconds = 0f;
                return true;
            }

            if (nowSeconds < meadWindowEndsAtSeconds)
            {
                remainingSeconds = meadWindowEndsAtSeconds - nowSeconds;
                return false;
            }

            remainingSeconds = 0f;
            return true;
        }

        public static string FormatDurationZh(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f) return "0秒";
            int total = (int)Math.Ceiling(seconds);
            int mins = total / 60;
            int secs = total % 60;
            if (mins > 0)
            {
                return secs > 0
                    ? mins.ToString(CultureInfo.InvariantCulture) + "分" + secs.ToString(CultureInfo.InvariantCulture) + "秒"
                    : mins.ToString(CultureInfo.InvariantCulture) + "分钟";
            }
            return secs.ToString(CultureInfo.InvariantCulture) + "秒";
        }

        public static string FormatRingYearZh(float ringYear)
        {
            int y = (int)Math.Round(Math.Max(10f, ringYear), MidpointRounding.AwayFromZero);
            if (y >= 100000) return (y / 10000).ToString(CultureInfo.InvariantCulture) + "万年";
            if (y >= 10000) return (y / 10000f).ToString("0.#", CultureInfo.InvariantCulture) + "万年";
            return y.ToString(CultureInfo.InvariantCulture) + "年";
        }

        public static string BuildTooltipBody(SoulFoodItemSnapshot snapshot, float nowSeconds)
        {
            if (snapshot == null) return "";
            SoulFoodRecipe recipe = SoulFoodRules.Recipe(snapshot.RecipeId);
            if (recipe == null) return "";

            bool expired;
            float remainSec;
            EvaluateExpiry(snapshot, nowSeconds, out expired, out remainSec);

            var sb = new StringBuilder();
            sb.Append("\n<color=#FFD966>品阶：").Append(snapshot.Tier.ToString(CultureInfo.InvariantCulture))
              .Append(" 阶（制作 Lv.").Append(snapshot.CrafterLevel.ToString(CultureInfo.InvariantCulture))
              .Append(" · ").Append(FormatRingYearZh(snapshot.CrafterRingYear)).Append("魂环）</color>");

            if (recipe.Track == SoulFoodTrack.Meal)
            {
                SoulFoodStats stats = SoulFoodRules.ComputeStats(recipe.Id, snapshot.CrafterLevel, snapshot.CrafterRingYear);
                sb.Append("\n<color=#8CE88C>轨道：常规魂肴主食（占用原版 3 格食物栏）</color>");
                sb.Append("\n<color=#8CE88C>增益：生命+").Append(stats.FoodHp.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(" · 耐力+").Append(stats.FoodStamina.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append(" · 回血 ").Append(stats.RegenPerTick.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append("/跳 · 持续 ").Append(FormatDurationZh(stats.BurnTimeSeconds)).Append("</color>");
                if (stats.FoodEitrOrSpirit > 0f || stats.ResistBonusPct > 0f)
                {
                    sb.Append("\n<color=#9BE7FF>回魂抗性：魂力上限+").Append(stats.FoodEitrOrSpirit.ToString("0.#", CultureInfo.InvariantCulture))
                      .Append("（食用即回魂力）· 全抗+").Append(stats.ResistBonusPct.ToString("0.#", CultureInfo.InvariantCulture)).Append("%</color>");
                }
            }
            else
            {
                SoulElixirStats estats = SoulFoodRules.ComputeElixirStats(recipe.Id, snapshot.CrafterLevel, snapshot.CrafterRingYear);
                sb.Append("\n<color=#FFB86C>轨道：高阶魂肴特饮（不占食物栏 · 独立冷却 ")
                  .Append(estats.IndependentCooldownSeconds.ToString("0", CultureInfo.InvariantCulture))
                  .Append("s · 蜜酒互斥 ")
                  .Append(SoulFoodRules.MeadExclusionSeconds.ToString("0", CultureInfo.InvariantCulture))
                  .Append("s）</color>");
                if (estats.InstantHeal > 0f || estats.InstantSpirit > 0f)
                {
                    sb.Append("\n<color=#9BE7FF>瞬回效果：生命+").Append(estats.InstantHeal.ToString("0.#", CultureInfo.InvariantCulture))
                      .Append(" · 魂力+").Append(estats.InstantSpirit.ToString("0.#", CultureInfo.InvariantCulture)).Append("</color>");
                }
                if (estats.BurstDamagePct > 0f)
                {
                    sb.Append("\n<color=#FF9999>爆发增益：攻击伤害+").Append(estats.BurstDamagePct.ToString("0.#", CultureInfo.InvariantCulture))
                      .Append("%（持续 ").Append(estats.BurstDurationSeconds.ToString("0", CultureInfo.InvariantCulture)).Append(" 秒）</color>");
                }
            }

            if (expired)
            {
                sb.Append("\n<color=#FF5555>保质期：已过期变质（禁止食用，请丢弃清理）</color>");
            }
            else
            {
                sb.Append("\n<color=#E6E6AA>剩余保质期：").Append(FormatDurationZh(remainSec)).Append("</color>");
            }

            sb.Append("\n<color=#8C939B>防刷共享：单格堆叠上限 1 · 禁卖/禁拆解 · 可丢地/存箱/过门共享队友</color>");
            return sb.ToString();
        }

        public static string EncodeActiveMeals(IReadOnlyList<ActiveSoulMealRecord> records)
        {
            if (records == null || records.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < records.Count; i++)
            {
                ActiveSoulMealRecord r = records[i];
                if (r == null || string.IsNullOrEmpty(r.Prefab)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(r.Prefab)
                  .Append('=')
                  .Append(Math.Clamp(r.CrafterLevel, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel).ToString(CultureInfo.InvariantCulture))
                  .Append(':')
                  .Append(Math.Round(Math.Max(10f, r.CrafterRingYear), MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture))
                  .Append(':')
                  .Append(Math.Clamp(r.Tier, 0, SoulFoodRules.MaxTier).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static List<ActiveSoulMealRecord> DecodeActiveMeals(string raw)
        {
            var list = new List<ActiveSoulMealRecord>();
            if (string.IsNullOrEmpty(raw)) return list;
            string[] items = raw.Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0) continue;
                int eq = item.IndexOf('=');
                if (eq <= 0) continue;
                string prefab = item.Substring(0, eq).Trim();
                SoulFoodRecipe recipe = SoulFoodRules.Recipe(prefab);
                if (recipe == null || recipe.Track != SoulFoodTrack.Meal) continue;
                string[] nums = item.Substring(eq + 1).Split(':');
                int lv = SoulFoodRules.MinPlayerLevel;
                float year = 10f;
                int tier = 0;
                if (nums.Length > 0 && int.TryParse(nums[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLv))
                    lv = Math.Clamp(parsedLv, SoulFoodRules.MinPlayerLevel, SoulFoodRules.MaxPlayerLevel);
                if (nums.Length > 1 && float.TryParse(nums[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedYear)
                    && !float.IsNaN(parsedYear) && !float.IsInfinity(parsedYear) && parsedYear > 0f)
                    year = parsedYear;
                if (nums.Length > 2 && int.TryParse(nums[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTier))
                    tier = Math.Clamp(parsedTier, 0, SoulFoodRules.MaxTier);

                list.Add(new ActiveSoulMealRecord
                {
                    Prefab = recipe.Prefab,
                    CrafterLevel = lv,
                    CrafterRingYear = year,
                    Tier = tier
                });
            }
            return list;
        }

        private static bool TryParseFiniteFloat(string raw, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(raw)) return false;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
