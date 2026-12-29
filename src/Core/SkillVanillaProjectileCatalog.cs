using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillVanillaProjectileCatalog：原版投射物 prefab 白名单（M8-07 单，G7/G8 配套）。
    // 纯核心层：零 Unity / BepInEx / Harmony 引用，只做「名字 → 白名单命中」的纯表查询，
    // 供运行时（SkillPrimitiveComponents 原版造型接入）、编辑器下拉、04 lint 与 18 外放 schema 共用。
    //
    // 取证口径（禁猜名）：条目全部取自本机 Valheim 1.0.21 实际随包资产的清单文件
    //   E:\steam\steamapps\common\Valheim\valheim_Data\StreamingAssets\SoftRef\manifest_extended
    // 中形如 `path in bundle: Assets/.../<名字>.prefab` 的真实路径，逐条核对存在（44/44 命中，0 缺项）。
    // 每条 Entry 的 Source 保留原始资产路径，改版本后用同一条 grep 复核：
    //   grep -o "Assets/.*\.prefab" manifest_extended | grep -i projectile | sort -u
    // prefab 名 = 资产文件名去扩展名（Unity 预制体根物体名与文件名同源）；运行时仍会再走
    // ZNetScene.GetPrefab(name) 做一次存在性取证，取不到就回退自造弹道造型并打说人话日志。
    //
    // **输入形式约束（刷单坑）**：`delivery_params` 的语法层（SkillParamSyntax.TryParsePairs）只接受
    // 「有限数字或小写标识符 a-z0-9_」作为取值，所以带大写（如 Imp_fireball_projectile）或中文别名的
    // 原版名**无法直接写进** delivery_params；正确写法是全小形式 `imp_fireball_projectile`，
    // TryNormalize 会大小写不敏感地还原成 Unity 要求的精确名。中文别名只供编辑器下拉/外放 schema 用。
    //
    // 当前版本实测（去重）：`grep -o "Assets/.*\.prefab" manifest_extended | grep -i projectile | sort -u | wc -l`
    // → **136 条**（refine#2 修正：原注释误写 152）。
    //
    // 为什么不收清单里的全部 136 条：只收「能被玩家/服主当弹道造型用」的投射物（法杖/弓/投掷/长矛/
    // 常见怪物弹道），fx_*/sfx_*/vfx_* 命中特效与 Boss 专属不可控弹道不收（造型接上后会被本 mod 的
    // payload 接管结算，收进来只会让人挑到一堆看不出效果的项）。
    // ============================================================================================

    /// <summary>原版投射物 prefab 白名单的一项：wire 名 + 中文别名 + 归类 + 取证资产路径。</summary>
    public sealed class SkillVanillaProjectileEntry
    {
        /// <summary>ZNetScene 里的 prefab 名（原版资产文件名，禁手改大小写）。</summary>
        public readonly string Prefab;
        /// <summary>中文别名（编辑器下拉/自动描述用，允许作为输入被反查）。</summary>
        public readonly string Alias;
        /// <summary>归类（法杖/弓/投掷/长矛/怪物/首领），仅用于展示分组。</summary>
        public readonly string Category;
        /// <summary>取证来源：原版资产包内的 prefab 路径（防「猜名」返工）。</summary>
        public readonly string Source;

        public SkillVanillaProjectileEntry(string prefab, string alias, string category, string source)
        {
            Prefab = prefab ?? "";
            Alias = alias ?? "";
            Category = category ?? "";
            Source = source ?? "";
        }
    }

    /// <summary>原版投射物 prefab 白名单（纯表；无状态查询）。</summary>
    public static class SkillVanillaProjectileCatalog
    {
        /// <summary>
        /// 选择原版造型的投送参数字典键名。
        /// **登记状态（07 refine#3 已闭合）**：已进 `SkillParamRules.DeliveryParamKeys`，并归入符号键族
        /// （<see cref="SkillParamRules.IsSymbolicDeliveryKey"/>：非数值/非 0-1 开关/非枚举词表），
        /// 值域校验单源在 `SkillParamRules.TryParseSymbolicDeliveryValue`（本表就是值域）。
        /// </summary>
        public const string ParamKey = "prefab";

        private const string Root = "Assets/";

        /// <summary>白名单本体（顺序即编辑器下拉顺序：玩家可用→怪物可用）。</summary>
        public static readonly IReadOnlyList<SkillVanillaProjectileEntry> Entries = new[]
        {
            // ---------------- 法杖（玩家 eitr 法杖投射物） ----------------
            new SkillVanillaProjectileEntry("staff_fireball_projectile", "火球术造型", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_fireball_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_iceshard_projectile", "冰锥", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_iceshard_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_FrostOrbs_projectile", "冰霜球", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_FrostOrbs_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_lightning_projectile", "闪电束", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_lightning_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_greenroots_projectile", "青根藤蔓", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_greenroots_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_skeleton_projectile", "骷髅箭", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_skeleton_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_clusterbombstaff_projectile", "集束炸弹", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_clusterbombstaff_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_thunderblood_projectile", "雷鸣血球", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_thunderblood_projectile.prefab"),
            new SkillVanillaProjectileEntry("staff_OrbofAhri_projectile", "阿赫里法球", "法杖",
                Root + "GameElements/Items/weapons/_res/staffs/staff_OrbofAhri_projectile.prefab"),

            // ---------------- 弓（玩家箭矢） ----------------
            new SkillVanillaProjectileEntry("bow_projectile", "木箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_flint", "燧石箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_flint.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_bronze", "青铜箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_bronze.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_iron", "铁箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_iron.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_silver", "银箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_silver.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_obsidian", "黑曜石箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_obsidian.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_needle", "毒针箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_needle.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_frost", "霜箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_frost.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_fire", "火箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_fire.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_poison", "毒箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_poison.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_carapace", "甲壳箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_carapace.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_charred", "焦黑箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_charred.prefab"),
            new SkillVanillaProjectileEntry("bow_projectile_bloodgold", "血金箭", "弓",
                Root + "GameElements/Items/weapons/_res/bow/bow_projectile_bloodgold.prefab"),

            // ---------------- 投掷（炸弹类投射物） ----------------
            new SkillVanillaProjectileEntry("bombdynamite_projectile", "炸药包", "投掷",
                Root + "GameElements/Items/weapons/_res/BombDynamite/bombdynamite_projectile.prefab"),
            new SkillVanillaProjectileEntry("oozebomb_projectile", "软泥炸弹", "投掷",
                Root + "GameElements/Items/weapons/_res/bombooze/oozebomb_projectile.prefab"),
            new SkillVanillaProjectileEntry("bilebomb_projectile", "胆汁炸弹", "投掷",
                Root + "GameElements/Items/weapons/_res/bombooze/bilebomb_projectile.prefab"),
            new SkillVanillaProjectileEntry("smokebomb_projectile", "烟幕弹", "投掷",
                Root + "GameElements/Items/weapons/_res/BombSmoke/smokebomb_projectile.prefab"),
            new SkillVanillaProjectileEntry("lavabomb_projectile", "熔岩炸弹", "投掷",
                Root + "GameElements/Items/weapons/_res/BombLava/lavabomb_projectile.prefab"),
            new SkillVanillaProjectileEntry("siegebomb_projectile", "攻城炸弹", "投掷",
                Root + "GameElements/Items/weapons/_res/BombSiege/siegebomb_projectile.prefab"),

            // ---------------- 长矛/弩/特殊（玩家武器投射物） ----------------
            new SkillVanillaProjectileEntry("flintspear_projectile", "燧石投矛", "长矛",
                Root + "GameElements/Items/weapons/_res/spear/flintspear_projectile.prefab"),
            new SkillVanillaProjectileEntry("bronzespear_projectile", "青铜投矛", "长矛",
                Root + "GameElements/Items/weapons/_res/BronzeSpear/bronzespear_projectile.prefab"),
            new SkillVanillaProjectileEntry("projectile_chitinharpoon", "甲壳鱼叉", "长矛",
                Root + "GameElements/Items/weapons/_res/ChitinHarpoon/projectile_chitinharpoon.prefab"),
            new SkillVanillaProjectileEntry("projectile_wolffang", "狼牙", "长矛",
                Root + "GameElements/Items/weapons/_res/wolffang/projectile_wolffang.prefab"),
            new SkillVanillaProjectileEntry("arbalest_projectile_iron", "铁弩矢", "长矛",
                Root + "GameElements/Items/weapons/_res/Arbalest/arbalest_projectile_iron.prefab"),
            new SkillVanillaProjectileEntry("arbalest_projectile_carapace", "甲壳弩矢", "长矛",
                Root + "GameElements/Items/weapons/_res/Arbalest/arbalest_projectile_carapace.prefab"),
            new SkillVanillaProjectileEntry("projectile_splitner", "裂魂者", "长矛",
                Root + "GameElements/Items/weapons/_res/Splitner/projectile_splitner.prefab"),

            // ---------------- 怪物/首领（服主造技可用） ----------------
            new SkillVanillaProjectileEntry("Imp_fireball_projectile", "火妖火球", "怪物",
                Root + "Characters/Surtling/misc/Imp_fireball_projectile.prefab"),
            new SkillVanillaProjectileEntry("Greydwarf_throw_projectile", "灰矮人投石", "怪物",
                Root + "Characters/GreyDwarf/misc/Greydwarf_throw_projectile.prefab"),
            new SkillVanillaProjectileEntry("troll_throw_projectile", "巨魔投石", "怪物",
                Root + "Characters/Troll/misc/troll_throw_projectile.prefab"),
            new SkillVanillaProjectileEntry("GoblinSpear_projectile", "地精长矛", "怪物",
                Root + "Characters/Goblin/misc/GoblinSpear_projectile.prefab"),
            new SkillVanillaProjectileEntry("hatchling_cold_projectile", "幼龙寒冰", "怪物",
                Root + "Characters/Hatchling/attacks/hatchling_cold_projectile.prefab"),
            new SkillVanillaProjectileEntry("gjall_spit_projectile", "加尔毒液", "怪物",
                Root + "Characters/Gjall/attacks/gjall_spit_projectile.prefab"),
            new SkillVanillaProjectileEntry("frysling_snowball_projectile", "雪球", "怪物",
                Root + "Characters/Frysling/attacks/frysling_snowball_projectile.prefab"),
            new SkillVanillaProjectileEntry("dragon_ice_projectile", "龙霜吐息", "首领",
                Root + "Characters/Dragon/attacks/misc/dragon_ice_projectile.prefab"),
            new SkillVanillaProjectileEntry("projectile_meteor", "陨石", "首领",
                Root + "Characters/GoblinKing/attacks/projectile_meteor.prefab")
        };

        private static readonly Dictionary<string, SkillVanillaProjectileEntry> s_byPrefab =
            BuildIndex(true, StringComparer.Ordinal);

        private static readonly Dictionary<string, SkillVanillaProjectileEntry> s_byPrefabLoose =
            BuildIndex(true, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, SkillVanillaProjectileEntry> s_byAlias =
            BuildIndex(false, StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, SkillVanillaProjectileEntry> BuildIndex(bool byPrefab, StringComparer comparer)
        {
            var map = new Dictionary<string, SkillVanillaProjectileEntry>(Entries.Count, comparer);
            for (int i = 0; i < Entries.Count; i++)
            {
                SkillVanillaProjectileEntry e = Entries[i];
                string key = byPrefab ? e.Prefab : e.Alias;
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key)) continue;
                map.Add(key, e);
            }
            return map;
        }

        /// <summary>白名单条目数。</summary>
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
        /// 把用户输入（wire 名或中文别名，允许首尾空白）收敛成白名单里的**规范写法** prefab 名。
        /// 未命中返回 false —— 调用方必须按「回退自造造型 + 说人话日志」处理，禁止拿脏值去 GetPrefab。
        ///
        /// 为什么名字查询大小写宽松：`delivery_params` 的语法层（SkillParamSyntax.TryParsePairs）只接受
        /// 「有限数字或小写标识符（a-z0-9_）」，所以 `Imp_fireball_projectile` 这种带大写的原版名只能写成
        /// 全小形式，这里再用大小写不敏感查表还原成 Unity 要求的精确名字（GetPrefab 区分大小写）。
        /// </summary>
        public static bool TryNormalize(string raw, out string prefabName)
        {
            prefabName = "";
            if (string.IsNullOrEmpty(raw)) return false;
            string key = raw.Trim();
            if (key.Length == 0) return false;

            SkillVanillaProjectileEntry e;
            if (s_byPrefabLoose.TryGetValue(key, out e))
            {
                prefabName = e.Prefab;
                return true;
            }
            if (s_byAlias.TryGetValue(key, out e))
            {
                prefabName = e.Prefab;
                return true;
            }
            return false;
        }

        /// <summary>中文别名（不在白名单返回空串）。</summary>
        public static string AliasOf(string prefabName)
        {
            SkillVanillaProjectileEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Alias : "";
        }

        /// <summary>取证资产路径（不在白名单返回空串；改版本复核用）。</summary>
        public static string SourceOf(string prefabName)
        {
            SkillVanillaProjectileEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Source : "";
        }

        /// <summary>未设哨兵（`prefab=` 空串 = 自制造型）。作为下拉首选项「自制造型（未设）」，选中即写空串。</summary>
        public const string UnsetOption = "";

        /// <summary>
        /// 白名单的**可写入形式**（全小写，直接可写进 `delivery_params`；缺省顺序 = 白名单顺序）。
        /// 供编辑器真下拉与外放 schema 用：`delivery_params` 的语法层只收小写标识符，
        /// 所以带大写的 prefab 名在选项里一律降为小写形，运行时再由 TryNormalize 还原精确名。
        /// 首项是 <see cref="UnsetOption"/>（空串 = 未设 = 自制造型，照空哨兵口径）。
        /// </summary>
        public static IReadOnlyList<string> ParamOptions
        {
            get
            {
                var list = new List<string>(Entries.Count + 1) { UnsetOption };
                for (int i = 0; i < Entries.Count; i++) list.Add(Entries[i].Prefab.ToLowerInvariant());
                return list;
            }
        }

        /// <summary>可写入形式（全小写）：`Imp_fireball_projectile` → `imp_fireball_projectile`；不在白名单返回空串。</summary>
        public static string WritableOf(string prefabName)
        {
            return IsWhitelisted(prefabName) ? prefabName.ToLowerInvariant() : "";
        }

        /// <summary>白名单示例提示（lint 红字/编辑器提示共用一句，防两处口径漂移）。</summary>
        public static string ExamplesHint
        {
            get
            {
                return "从原版造型下拉里选一个（共 " + Entries.Count + " 种，取值全小写），例如 "
                       + Entries[0].Prefab.ToLowerInvariant() + "（" + Entries[0].Alias + "）、"
                       + Entries[9].Prefab.ToLowerInvariant() + "（" + Entries[9].Alias + "）";
            }
        }

        /// <summary>
        /// 被拒的**原因**（lint 红字用；不带「已回退」口吻，因为校验阶段什么都没发生）。
        /// </summary>
        public static string RejectReason(string raw)
        {
            return "原版造型「" + (raw == null ? "" : raw.Trim()) + "」不在原版投射物白名单内";
        }

        /// <summary>
        /// 被拒时的「说人话」提示（运行时日志用，带「已回退自造造型」的后果交代）。
        /// </summary>
        public static string RejectMessage(string raw)
        {
            return RejectReason(raw) + "（可选 " + Entries.Count + " 种，例如 "
                   + Entries[0].Alias + "/" + Entries[0].Prefab + "），已回退自造弹道造型";
        }
    }
}
