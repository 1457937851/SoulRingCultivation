using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // B1（2026-12-18，mp-world-store spec §2.2 / P6-a1）：世界侧玩家档案与身份绑定表的文档模型。
    // 纯数据 + 纯辅助，零 Unity/BepInEx 依赖。编解码见 WorldProfileDocumentCodec。
    //
    // 两级版本号刻意分开（spec §2.2）：
    //   · format_version = 文件信封格式版本（WorldProfileDocumentCodec.CurrentFormatVersion）；
    //   · profile_schema = 玩家档键架构版本（复用 SoulSaveCodec.CurrentSchemaVersion = 3，不新造）。
    // data 恒为 S1PlayerKeys 那 15 键（P6-a1 拍板：不扩键）；魂肴族另立 food 子对象（WorldProfileFoodKeys）。
    // ============================================================================================

    /// <summary>
    /// 世界档案 <c>food</c> 子对象的键集（P6-a1：与 <see cref="SoulSaveCodec.S1PlayerKeys"/> 分两族）。
    /// 语义：魂肴生效态 / 冷却时间戳，原在角色侧 <c>player.m_customData</c>，搬世界侧后天然属于本世界。
    /// </summary>
    public static class WorldProfileFoodKeys
    {
        /// <summary>魂肴生效态（原 <see cref="SoulFoodCodec.KeyActiveFoods"/>）。</summary>
        public const string KeyActiveFoods = SoulFoodCodec.KeyActiveFoods;

        /// <summary>特饮下一个可饮时刻（原 <see cref="SoulFoodRules.KeyElixirReadyAt"/>）。</summary>
        public const string KeyElixirReadyAt = SoulFoodRules.KeyElixirReadyAt;

        /// <summary>按配方的冷却前缀族（<c>dd_food_cd_until:&lt;recipeId&gt;</c>，原 <see cref="SoulFoodCodec.KeyElixirCdPrefix"/>）。</summary>
        public const string KeyElixirCdPrefix = SoulFoodCodec.KeyElixirCdPrefix;

        /// <summary>与原版蜜酒共享的互斥窗口结束时刻（原 <see cref="SoulFoodRules.KeyMeadWindowEndsAt"/>）。</summary>
        public const string KeyMeadWindowEndsAt = SoulFoodRules.KeyMeadWindowEndsAt;

        /// <summary>
        /// <c>dd_food_cd_world</c>：搬进世界档案后「跨世界判定」恒真 ⇒ 仅作调试留痕保留（spec §5.5 定案）。
        /// 注：宿主侧 <c>SoulFoodRuntime.KeyCdWorldUid</c> 当前是 private const，B6 批统一转调本常量单源。
        /// </summary>
        public const string KeyCdWorldUid = "dd_food_cd_world";

        /// <summary>固定单值键（不含前缀族）：建空档时预置 4 个空值键。</summary>
        public static readonly string[] FixedKeys =
        {
            KeyActiveFoods,
            KeyElixirReadyAt,
            KeyMeadWindowEndsAt,
            KeyCdWorldUid
        };
    }

    /// <summary>
    /// 世界档案 <c>growth</c> 子对象的键集（成长路线批 B1 · 2026-12-23，spec §2.3）：
    /// 与 <see cref="SoulSaveCodec.S1PlayerKeys"/>（15 键）和 <see cref="WorldProfileFoodKeys"/> 分三族（不并入 S1 15 键）。
    /// 值 = <see cref="GrowthRouteCodec"/> 的线形串（<c>growth_route</c> 当前路线；<c>growth_preset_1..6</c> 预设 1..6）。
    /// 空字符串 = 无路线 / 该预设位未占用。
    /// </summary>
    public static class WorldProfileGrowthKeys
    {
        /// <summary>当前路线（值 = GrowthRouteCodec 路线串；空 = 无路线）。</summary>
        public const string KeyRoute = "growth_route";

        /// <summary>预设键前缀（后接 1..6，如 <c>growth_preset_1</c>）。</summary>
        public const string PresetKeyPrefix = "growth_preset_";

        /// <summary>预设第 <paramref name="indexOneBased"/> 位（1..6）的键名。</summary>
        public static string PresetKey(int indexOneBased)
        {
            return PresetKeyPrefix + indexOneBased.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>固定键（不含前缀族）：建空档时预置这 7 个空值键（<c>growth_route</c> + 6 个预设位）。</summary>
        public static readonly string[] FixedKeys = BuildFixedKeys();

        private static string[] BuildFixedKeys()
        {
            var keys = new string[GrowthRouteRules.MaxPresets + 1];
            keys[0] = KeyRoute;
            for (int i = 0; i < GrowthRouteRules.MaxPresets; i++) keys[i + 1] = PresetKey(i + 1);
            return keys;
        }
    }

    /// <summary>一名玩家在一个世界里的魂档案条目（spec §2.2 的 <c>profiles[i]</c>）。</summary>
    public sealed class WorldProfileEntry
    {
        /// <summary>规范化令牌 + '#' + playerID（D12 复合键，单源 <see cref="WorldIdentityRules.ComposeProfileKey"/>）。</summary>
        public string Key = "";

        /// <summary>归属证明令牌（<c>steam:</c> / <c>pf:</c> / <c>local:</c> / <c>peer:</c>）。</summary>
        public string Token = "";

        /// <summary>true = Steamworks 后端可信令牌；false = 非 Steam/离线退化档。</summary>
        public bool Trusted;

        /// <summary>playerID（字符串存，避免 JSON 大整数精度问题）。</summary>
        public string PlayerId = "";

        /// <summary>仅显示与审计，绝不入键。</summary>
        public string DisplayName = "";

        public long CreatedUnix;
        public long UpdatedUnix;

        /// <summary>魂数据 15 键——字符串字典与 <see cref="SoulSaveCodec.Encode"/>/<see cref="SoulSaveCodec.Decode"/> 逐字对齐。</summary>
        public Dictionary<string, string> Data = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>魂肴族键集（见 <see cref="WorldProfileFoodKeys"/>）。</summary>
        public Dictionary<string, string> Food = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// 成长路线族键集（见 <see cref="WorldProfileGrowthKeys"/> · 成长路线批 B1 2026-12-23）。
        /// 缺键（旧文件）⇒ 空字典 = 无路线；未知条目键照旧 SkipValue。
        /// </summary>
        public Dictionary<string, string> Growth = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}

namespace DouluoDalu
{
    /// <summary><c>world_profiles.json</c> 顶层文档（spec §2.2）。</summary>
    public sealed class WorldProfileDocument
    {
        public int FormatVersion = WorldProfileDocumentCodec.CurrentFormatVersion;

        /// <summary>= <see cref="SoulSaveCodec.CurrentSchemaVersion"/>（沿用不新造）。</summary>
        public int ProfileSchema = SoulSaveCodec.CurrentSchemaVersion;

        public long UpdatedUnix;

        public List<WorldProfileEntry> Profiles = new List<WorldProfileEntry>();

        /// <summary>按复合键精确查档（未命中返回 null）。</summary>
        public WorldProfileEntry Find(string key)
        {
            if (string.IsNullOrEmpty(key) || Profiles == null) return null;
            for (int i = 0; i < Profiles.Count; i++)
            {
                WorldProfileEntry e = Profiles[i];
                if (e != null && string.Equals(e.Key, key, StringComparison.Ordinal)) return e;
            }
            return null;
        }

        /// <summary>
        /// 建一份「初始未觉醒态」空档（D8：纯世界数据、从零开始、不播种）。
        /// data 由 <see cref="SoulSaveCodec.Encode"/> 写满 15 键（默认 SoulSaveData：Lv1 / 魂力 50 / 未觉醒）；
        /// food 预置 4 个固定键为空串（前缀族本来就不存在条目）；
        /// growth（成长路线批 B1 · 2026-12-23）预置 7 个固定键为空串（当前路线 + 预设 1..6）。
        /// </summary>
        public static WorldProfileEntry CreateEmptyProfile(string profileKey, string token, bool trusted,
                                                         string playerId, string displayName, long unix)
        {
            var entry = new WorldProfileEntry
            {
                Key = profileKey ?? "",
                Token = token ?? "",
                Trusted = trusted,
                PlayerId = playerId ?? "",
                DisplayName = displayName ?? "",
                CreatedUnix = unix,
                UpdatedUnix = unix
            };
            SoulSaveCodec.Encode(new SoulSaveData(), entry.Data, false);
            for (int i = 0; i < WorldProfileFoodKeys.FixedKeys.Length; i++)
            {
                entry.Food[WorldProfileFoodKeys.FixedKeys[i]] = "";
            }
            // 成长路线族（成长路线批 B1 · 2026-12-23）：预置 7 个空键（同 Food 预置 4 键先例）
            for (int i = 0; i < WorldProfileGrowthKeys.FixedKeys.Length; i++)
            {
                entry.Growth[WorldProfileGrowthKeys.FixedKeys[i]] = "";
            }
            return entry;
        }
    }
}

namespace DouluoDalu
{
    /// <summary>绑定表里的一次冲突记录（<c>bindings[i].conflicts[]</c>）。</summary>
    public sealed class WorldBindingConflict
    {
        public long Unix;
        public string OtherToken = "";
        /// <summary>处置动作词：<c>rejected</c>（fail-closed：不改档案）。</summary>
        public string Action = WorldIdentityRules.ConflictActionRejected;
    }

    /// <summary>身份绑定条目：playerID → token（多对一允许；一个 playerID 只能绑一个 token）。</summary>
    public sealed class WorldBinding
    {
        public string PlayerId = "";
        public string Token = "";
        public bool Trusted;
        public long FirstSeenUnix;
        public long LastSeenUnix;
        public string DisplayName = "";
        public List<WorldBindingConflict> Conflicts = new List<WorldBindingConflict>();
    }

    /// <summary>房主解绑留痕条目（<c>unbound[]</c>，spec §3.5）。</summary>
    public sealed class WorldUnboundRecord
    {
        public string PlayerId = "";
        public string Reason = "";
        public long Unix;
    }

    /// <summary><c>world_bindings.json</c> 顶层文档（spec §2.2）。</summary>
    public sealed class WorldBindingsDocument
    {
        public int FormatVersion = WorldProfileDocumentCodec.CurrentFormatVersion;
        public long UpdatedUnix;
        public List<WorldBinding> Bindings = new List<WorldBinding>();
        public List<WorldUnboundRecord> Unbound = new List<WorldUnboundRecord>();

        /// <summary>按 playerID 精确查绑定（未命中返回 null）。</summary>
        public WorldBinding Find(string playerId)
        {
            if (string.IsNullOrEmpty(playerId) || Bindings == null) return null;
            for (int i = 0; i < Bindings.Count; i++)
            {
                WorldBinding b = Bindings[i];
                if (b != null && string.Equals(b.PlayerId, playerId, StringComparison.Ordinal)) return b;
            }
            return null;
        }
    }
}
