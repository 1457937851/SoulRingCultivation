using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillVanillaWeaponCatalog：原版**武器** prefab 白名单（M8-R4-b 补片 C28，G8 配套）。
    // 纯核心层：零 Unity / BepInEx / Harmony 引用，只做「名字 → 白名单命中」的纯表查询，
    // 供运行时（武器造型接入 / 武魂兜底造型）、编辑器下拉、04 lint 与 18 外放 schema 共用。
    //
    // 与 <see cref="SkillVanillaProjectileCatalog"/>（`prefab` 键，44 条**投射物**）分工：
    // 那张表选「弹道造型」，本表选「武器模型」——两者语义不同、值域不同，绝不合并。
    //
    // 取证口径（禁猜名，两条独立证据链）：
    //   ① **名字真源 = 本仓库既有两张已锁表**：`SoulWeaponTiers.WeaponTierMap`（器武魂档位 → 原版
    //      prefab 名，运行期真的拿它举例化武器，`SkillSystem.TierPrefab` → `ZNetScene.GetPrefab`）
    //      × `SoulModels.ZhNames`（同下标中文名，`tests/SoulWeaponTiersTests.cs` 锁死两张表下标一致）。
    //      本表**不另抄一份名字**，全部派生——所以不存在「白名单与武魂表漂移」这种第二真源。
    //   ② **存在性 = 本机 Valheim 1.0.21 随包资产清单**：
    //      E:\steam\steamapps\common\Valheim\valheim_Data\StreamingAssets\SoftRef\manifest_extended
    //      收录的 78 条全部命中形如 `path in bundle: Assets/GameElements/Items/weapons/<名字>.prefab`
    //      的真实条目（78/78，0 缺项）。改版本后用同一条命令复核：
    //      grep -o "Assets/GameElements/Items/weapons/[A-Za-z0-9_]*\.prefab" manifest_extended \
    //        | sed 's|.*/||; s|\.prefab$||' | sort -u        # 当前版本 → 208 条武器 prefab
    //      运行期仍会再走 `ZNetScene.GetPrefab(name)` 做一次存在性取证（该 API 走稳定哈希、区分大小写，
    //      所以必须用原版资产文件的精确大小写），取不到就回退自造轮廓并打说人话日志。
    //
    // **为什么不收清单里全部 208 条**：只收「器武魂真的在用的近战/远程武器」（12 个武魂族），
    //   排除——护甲 W11/W12/W13（不是武器）、工具 W15/W16/W17（镐/锤/耙，造型语感不对）、
    //   盾 W18（副手，不是「天降武器」）、酒杯 W22（非战斗饮具）、以及金系 `*Uncooked` 半成品、
    //   `*Cheat` 作弊件、`*_BloodLightning`/`*_FrostFire`/`*_Nature` 精英词缀变体、
    //   弹道类（箭/弩矢/炸弹/炮塔弹，那些归 `prefab` 那张投射物表）。
    //
    // **输入形式约束（与投射物表同坑）**：`delivery_params` 的语法层（SkillParamSyntax.TryParsePairs）
    //   只接受「有限数字或小写标识符 a-z0-9_」，所以 CamelCase 的原版名 `SwordIron` **不能直接写**，
    //   正确写法是蛇形小写 `sword_iron`（本表 <see cref="ParamOptions"/> 给的就是这个可写入形式）；
    //   <see cref="TryNormalize"/> 大小写/下划线不敏感地还原成 Unity 要求的精确名。
    // ============================================================================================

    /// <summary>原版武器 prefab 白名单的一项：prefab 名 + 中文别名 + 武魂族 + 取证资产路径。</summary>
    public sealed class SkillVanillaWeaponEntry
    {
        /// <summary>ZNetScene 里的 prefab 名（原版资产文件的精确大小写，禁手改）。</summary>
        public readonly string Prefab;
        /// <summary>中文别名（编辑器下拉/自动描述用，允许作为输入被反查）。</summary>
        public readonly string Alias;
        /// <summary>武器族中文名（剑/斧/锤/…，仅用于展示分组）。</summary>
        public readonly string Category;
        /// <summary>所属器武魂 id（W01…；白名单按武魂族派生，故每条必有归属）。</summary>
        public readonly string SoulId;
        /// <summary>取证来源：原版资产包内的 prefab 路径（防「猜名」返工）。</summary>
        public readonly string Source;

        public SkillVanillaWeaponEntry(string prefab, string alias, string category, string soulId, string source)
        {
            Prefab = prefab ?? "";
            Alias = alias ?? "";
            Category = category ?? "";
            SoulId = soulId ?? "";
            Source = source ?? "";
        }
    }

    /// <summary>原版武器 prefab 白名单（纯表；无状态查询）。</summary>
    public static class SkillVanillaWeaponCatalog
    {
        /// <summary>
        /// 选择原版**武器造型**的投送参数字典键名。
        /// **登记状态**：已进 `SkillParamRules.DeliveryParamKeys`，并归符号键族
        /// （<see cref="SkillParamRules.IsSymbolicDeliveryKey"/>：非数值/非 0-1 开关/非枚举词表），
        /// 值域校验单源在 `SkillParamRules.TryParseSymbolicDeliveryValue`（本表就是值域）。
        /// 消费形态与 `weapon_scale` 同一对：`projectile`（天降武器/武器陨石）与 `channel_hold`（引导飞剑）。
        /// </summary>
        public const string ParamKey = "weapon_prefab";

        /// <summary>原版武器 prefab 的资产目录（取证来源路径前缀；208 条武器 prefab 全在此目录下）。</summary>
        private const string AssetFolder = "Assets/GameElements/Items/weapons/";

        /// <summary>未设哨兵（空串 = 不指定武器造型，按「手持武器 → 武魂兜底 → 程序化轮廓」旧链路）。</summary>
        public const string UnsetOption = "";

        /// <summary>最后兜底的剑（旧实现 `FallbackWeaponPrefab` 的收尾就取它；白名单内，故在此单源）。</summary>
        public const string LastResortPrefab = "SwordIron";

        /// <summary>
        /// 收录的武魂族（顺序即编辑器下拉顺序）。只收「器武魂真的在用的近战/远程武器」12 族；
        /// 排除项与理由见文件头（护甲/工具/盾/酒杯/半成品/作弊件/精英变体/弹道件）。
        /// </summary>
        private static readonly string[] s_families =
        {
            "W01", "W02", "W03", "W04", "W05", "W06", "W07", "W08", "W10", "W19", "W20", "W21"
        };

        /// <summary>武魂族 → 武器中文族名（下拉分组/别名前缀用；不参与判据）。</summary>
        private static readonly Dictionary<string, string> s_familyLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "W01", "剑" }, { "W02", "斧" }, { "W03", "锤" }, { "W04", "矛" },
            { "W05", "长戟" }, { "W06", "匕首" }, { "W07", "弓" }, { "W08", "弩" },
            { "W10", "法杖" }, { "W19", "双手剑" }, { "W20", "战斧" }, { "W21", "巨锤" },
        };

        /// <summary>
        /// 白名单本体：从 <see cref="SoulWeaponTiers.Weapon"/> × <see cref="SoulModels.Names"/> **派生**
        /// （两张表已由 `SoulWeaponTiersTests` 锁死下标一致，故这里不可能出现「名字/中文」错配）。
        /// 顺序 = 武魂族顺序 → 该族档位顺序（即下拉顺序：先低档后高档）。
        /// </summary>
        public static readonly IReadOnlyList<SkillVanillaWeaponEntry> Entries = BuildEntries();

        private static IReadOnlyList<SkillVanillaWeaponEntry> BuildEntries()
        {
            var list = new List<SkillVanillaWeaponEntry>();
            for (int f = 0; f < s_families.Length; f++)
            {
                string soulId = s_families[f];
                string[] prefabs = SoulWeaponTiers.WeaponFor(soulId);
                if (prefabs == null) continue;                      // 该族没武器档位（当前无此情形）
                string[] aliases = SoulModels.Names(soulId);
                string category;
                if (!s_familyLabels.TryGetValue(soulId, out category)) category = "";

                for (int i = 0; i < prefabs.Length; i++)
                {
                    string prefab = prefabs[i];
                    if (string.IsNullOrEmpty(prefab)) continue;
                    // 中文名缺失时退化成 prefab 名本身（不编造名字）；正常路径恒命中（下标对齐由既有测试锁死）
                    string alias = aliases != null && i < aliases.Length ? aliases[i] : prefab;
                    list.Add(new SkillVanillaWeaponEntry(prefab, alias, category, soulId, AssetFolder + prefab + ".prefab"));
                }
            }
            return list;
        }

        private static readonly Dictionary<string, SkillVanillaWeaponEntry> s_byPrefab =
            BuildIndex(true, StringComparer.Ordinal);

        /// <summary>大小写不敏感索引（供 TryNormalize 还原 Unity 精确名）。</summary>
        private static readonly Dictionary<string, SkillVanillaWeaponEntry> s_byPrefabLoose =
            BuildIndex(true, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, SkillVanillaWeaponEntry> s_byAlias =
            BuildIndex(false, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 「抹平写法差异」索引：小写并去掉所有下划线（`sword_iron`/`swordiron`/`SwordIron` 全落到同一个键）。
        /// 之所以不只做小写：可写入形式是蛇形（`axe_black_metal`），而为它写一份反查表就等于再来一份真源。
        /// </summary>
        private static readonly Dictionary<string, SkillVanillaWeaponEntry> s_bySquash = BuildSquashIndex();

        private static Dictionary<string, SkillVanillaWeaponEntry> BuildIndex(bool byPrefab, StringComparer comparer)
        {
            var map = new Dictionary<string, SkillVanillaWeaponEntry>(Entries.Count, comparer);
            for (int i = 0; i < Entries.Count; i++)
            {
                SkillVanillaWeaponEntry e = Entries[i];
                string key = byPrefab ? e.Prefab : e.Alias;
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key)) continue;   // 别名重复不反查（当前无重复）
                map.Add(key, e);
            }
            return map;
        }

        private static Dictionary<string, SkillVanillaWeaponEntry> BuildSquashIndex()
        {
            var map = new Dictionary<string, SkillVanillaWeaponEntry>(Entries.Count, StringComparer.Ordinal);
            for (int i = 0; i < Entries.Count; i++)
            {
                string key = Squash(Entries[i].Prefab);
                if (key.Length == 0 || map.ContainsKey(key)) continue;
                map.Add(key, Entries[i]);
            }
            return map;
        }

        private static string Squash(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var buf = new char[s.Length];
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '_' || c == '-' || c == ' ') continue;
                buf[n++] = c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
            }
            return new string(buf, 0, n);
        }

        /// <summary>白名单条目数（当前 78）。</summary>
        public static int Count { get { return Entries.Count; } }

        /// <summary>白名单 prefab 名（有序；编辑器下拉/外放 schema 共用）。</summary>
        public static IReadOnlyList<string> PrefabNames
        {
            get
            {
                var list = new List<string>(Entries.Count);
                for (int i = 0; i < Entries.Count; i++) list.Add(Entries[i].Prefab);
                return list;
            }
        }

        /// <summary>是否精确命中白名单（区分大小写：这是「取证过的 Unity 规范名」判据，输入请先走 TryNormalize）。</summary>
        public static bool IsWhitelisted(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.ContainsKey(prefabName);
        }

        /// <summary>
        /// 把用户输入（可写入形式 `sword_iron`、原版名 `SwordIron`、或中文别名「铁剑」，允许首尾空白）
        /// 收敛成白名单里的**规范写法** prefab 名。未命中返回 false —— 调用方必须按「回退旧链路 + 说人话
        /// 日志」处理，禁止拿脏值去 GetPrefab。
        /// </summary>
        public static bool TryNormalize(string raw, out string prefabName)
        {
            prefabName = "";
            if (string.IsNullOrEmpty(raw)) return false;
            string key = raw.Trim();
            if (key.Length == 0) return false;

            SkillVanillaWeaponEntry e;
            if (s_byPrefab.TryGetValue(key, out e)) { prefabName = e.Prefab; return true; }
            if (s_byPrefabLoose.TryGetValue(key, out e)) { prefabName = e.Prefab; return true; }
            if (s_byAlias.TryGetValue(key, out e)) { prefabName = e.Prefab; return true; }
            if (s_bySquash.TryGetValue(Squash(key), out e)) { prefabName = e.Prefab; return true; }
            return false;
        }

        /// <summary>中文别名（不在白名单返回空串）。</summary>
        public static string AliasOf(string prefabName)
        {
            SkillVanillaWeaponEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Alias : "";
        }

        /// <summary>武器族中文名（不在白名单返回空串）。</summary>
        public static string CategoryOf(string prefabName)
        {
            SkillVanillaWeaponEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Category : "";
        }

        /// <summary>所属武魂 id（不在白名单返回空串）。</summary>
        public static string SoulIdOf(string prefabName)
        {
            SkillVanillaWeaponEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.SoulId : "";
        }

        /// <summary>取证资产路径（不在白名单返回空串；改版本复核用）。</summary>
        public static string SourceOf(string prefabName)
        {
            SkillVanillaWeaponEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Source : "";
        }

        /// <summary>
        /// 可写入形式（蛇形小写，直接可写进 `delivery_params`）：`SwordIron` → `sword_iron`；
        /// 不在白名单返回空串。规则单源在本函数（`ParamOptions`/lint 建议文案/编辑器提示共用）。
        /// 拆词规则：大写字母前断开，但「连续大写 + 后接小写」视为缩写整体（`THSwordKrom` → `th_sword_krom`）。
        /// </summary>
        public static string WritableOf(string prefabName)
        {
            return IsWhitelisted(prefabName) ? ToWritableForm(prefabName) : "";
        }

        private static string ToWritableForm(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return "";
            var buf = new System.Text.StringBuilder(prefabName.Length + 4);
            for (int i = 0; i < prefabName.Length; i++)
            {
                char c = prefabName[i];
                bool upper = c >= 'A' && c <= 'Z';
                if (upper && i > 0)
                {
                    char prev = prefabName[i - 1];
                    bool prevLower = (prev >= 'a' && prev <= 'z') || (prev >= '0' && prev <= '9');
                    bool prevUpper = prev >= 'A' && prev <= 'Z';
                    bool nextLower = i + 1 < prefabName.Length && prefabName[i + 1] >= 'a' && prefabName[i + 1] <= 'z';
                    if (prevLower || (prevUpper && nextLower)) buf.Append('_');
                }
                buf.Append(upper ? (char)(c + 32) : c);
            }
            return buf.ToString();
        }

        /// <summary>
        /// 白名单的**可写入形式**（蛇形小写；缺省顺序 = 白名单顺序）。
        /// 供编辑器真下拉与外放 schema 用：`delivery_params` 的语法层只收小写标识符，
        /// 所以 CamelCase 的原版名在选项里一律降为蛇形小写，运行时再由 TryNormalize 还原精确名。
        /// 首项是 <see cref="UnsetOption"/>（空串 = 未设 = 旧链路，照空哨兵口径）。
        /// </summary>
        public static IReadOnlyList<string> ParamOptions
        {
            get
            {
                var list = new List<string>(Entries.Count + 1) { UnsetOption };
                for (int i = 0; i < Entries.Count; i++) list.Add(ToWritableForm(Entries[i].Prefab));
                return list;
            }
        }

        /// <summary>白名单示例提示（lint 红字/编辑器提示共用一句，防两处口径漂移）。</summary>
        public static string ExamplesHint
        {
            get
            {
                return "从原版武器造型下拉里选一个（共 " + Entries.Count + " 种，取值全小写），例如 "
                       + ToWritableForm(Entries[0].Prefab) + "（" + Entries[0].Alias + "）、"
                       + ToWritableForm(Entries[8].Prefab) + "（" + Entries[8].Alias + "）";
            }
        }

        /// <summary>被拒的**原因**（lint 红字用；不带「已回退」口吻，因为校验阶段什么都没发生）。</summary>
        public static string RejectReason(string raw)
        {
            return "原版武器造型「" + (raw == null ? "" : raw.Trim()) + "」不在原版武器白名单内";
        }

        /// <summary>被拒时的「说人话」提示（运行时日志用，带「已回退旧造型链路」的后果交代）。</summary>
        public static string RejectMessage(string raw)
        {
            return RejectReason(raw) + "（可选 " + Entries.Count + " 种，例如 "
                   + Entries[0].Alias + "/" + Entries[0].Prefab + "），已回退自造弹道造型";
        }

        // ============================================================================================
        // 武魂兜底造型的**候选偏好顺序**（表现层策略表，不是值域表）：
        // `weapon_prefab` 未设时，手里也没拿武器，就按这个顺序挑第一个「存在且白名单内」的模型。
        // 为什么放在本文件：候选名必须落在白名单值域里（`SkillVanillaWeaponCatalogTests` 锁死），
        // 以前这份名单硬编码在 `SkillProjectiles.FallbackWeaponPrefab`，成为白名单之外的第二真源。
        // 顺序口径 = 历史行为逐条等价（含两处**历史死字面量**的剔除，见下方注释），不是新策展。
        // ============================================================================================

        /// <summary>未知武魂（或空 id）时的兜底候选（= 剑系，历史行为）。</summary>
        private static readonly string[] s_defaultFallback = { "SwordIron", "SwordBronze", "SwordSilver" };

        private static readonly Dictionary<string, string[]> s_fallbackPreference =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // 历史首项是 `AxeBlackMetal`（原版真名如此，Metal 大写 M），保留
            { "W02", new[] { "AxeBlackMetal", "AxeIron", "AxeStone" } },
            { "W03", new[] { "SledgeIron", "SledgeStagbreaker" } },
            { "W04", new[] { "SpearBronze", "SpearFlint" } },
            { "W05", new[] { "AtgeirIron", "AtgeirBronze" } },
            // 历史首项之后还有 `KnifeIron`——原版**没有**这把刀（清单只有 Flint/Copper/Silver/BlackMetal/
            // SkollAndHati/Chitin/Gold/Wood），GetPrefab 永远返回 null，等于历史行为「直接落到 KnifeFlint」。
            // 本表剔除该死字面量，行为逐条不变（白名单外名不进候选 = 硬约束）。
            { "W06", new[] { "KnifeBlackMetal", "KnifeFlint" } },
        };

        /// <summary>
        /// 武魂兜底候选模型名（有序；调用方按序取第一个 `ZNetScene.GetPrefab` 命中的）。
        /// 候选全在白名单内（xUnit 锁）。历史 W01 分支首项 `SwordBlackMetal` 是**错大小写死字面量**
        /// （原版真名 `SwordBlackmetal`，`ZNetScene.GetPrefab` 走稳定哈希区分大小写 ⇒ 永远取不到），
        /// 历史行为等价于从 `SwordIron` 开始；本表照此剔除，行为不变（要不要让 W01 兜底用上黑金属剑
        /// 属表现层调优，留端内裁决，不在本补片改）。
        /// </summary>
        public static IReadOnlyList<string> FallbackPreferenceFor(string soulId)
        {
            string[] arr;
            if (!string.IsNullOrEmpty(soulId) && s_fallbackPreference.TryGetValue(soulId, out arr)) return arr;
            return s_defaultFallback;
        }

        // ============================================================================================
        // 武魂剪影（G6c）用哪一把原版武器模型：
        // 范围可视化波次 G6c 把「器武魂剪影」从自拼几何换成原版武器模型克隆（禁令区：3D 实体禁自拼几何），
        // 消费现成入口 `SkillProjectiles.CreateSwordVisual(parent, color, weaponScale, weaponPrefab)`。
        // 选择规则**派生**，不另抄一份名字：
        //   · 器武魂族（本白名单覆盖的 12 族）⇒ 该族**首个**条目 = 该族最低档武器（`Entries` 顺序
        //     = 武魂族顺序 → 档位顺序，见 BuildEntries）；剪影只借「族形」，档位高低不影响轮廓识别度，
        //     取首项是最省解释成本的确定性规则（端内要换成更高档 ⇒ 只改这一处取项策略）。
        //   · 非器武魂族 ⇒ false：护甲 W11-W13 / 工具 W15-W17 / 盾 W18 / 灵肴鼎 W22 都没有「武器」对应物
        //     （白名单建表时就按此排除，见文件头），B*/S* 兽与 Boss 武魂同理 —— 它们的剪影**继续走自拼分支**
        //     （G6d 另片），不静默半改。
        //   · 空/非 W 开头的未知 id ⇒ true + <see cref="LastResortPrefab"/>（默认剑，= 旧 else 分支的口径）。
        // ============================================================================================

        /// <summary>
        /// 武魂剪影（G6c）该用哪一把原版武器模型。返回 <c>false</c> = 该武魂没有武器对应物，
        /// 剪影保持自拼分支（兽/Boss/鼎/护甲/盾）。返回 <c>true</c> 时 <paramref name="prefab"/> 保证在白名单内。
        /// 输入大小写/首尾空白不敏感（与 <see cref="TryNormalize"/> 同宽容度）。
        /// </summary>
        public static bool TryPhantomWeaponFor(string soulId, out string prefab)
        {
            prefab = "";
            string id = string.IsNullOrEmpty(soulId) ? "" : soulId.Trim().ToUpperInvariant();
            if (id.Length == 0)
            {
                prefab = LastResortPrefab;      // 空 id = 通用剪影 ⇒ 默认剑（历史 else 分支口径）
                return true;
            }
            if (id[0] == 'B' || id[0] == 'S') return false;   // 兽/Boss 武魂：无武器对应物（G6d）
            if (id[0] != 'W')
            {
                prefab = LastResortPrefab;      // 非标准 id ⇒ 默认剑（同旧 else 分支，行为零变化）
                return true;
            }
            for (int i = 0; i < Entries.Count; i++)
            {
                SkillVanillaWeaponEntry e = Entries[i];
                if (string.Equals(e.SoulId, id, StringComparison.Ordinal))
                {
                    prefab = e.Prefab;
                    return true;
                }
            }
            return false;   // W 族但白名单未覆盖：护甲/工具/盾/鼎 ⇒ 自拼分支原样保留
        }
    }
}
