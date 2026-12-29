using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillSummonUnitCatalog：工坊 `summon` 效果块可选真单位怪池（m13「召唤抽象 + 工坊并入」）。
    // 纯核心层：零 Unity / BepInEx / Harmony 引用，只做「名字 → 白名单命中」的纯表查询，
    // 供运行时（SummonUnitRuntime 生成前置校验）、编辑器真下拉、04 lint 值域红与 18 外放 schema 共用。
    //
    // 取证口径（禁猜名）：条目全部取自本机 Valheim 1.0.21 实机 prefab 名清单
    //   E:\tools\dd-backlog\char-top-prefabs.txt（307 行，形如 `<目录>/<prefab 名>`），逐条核对行号：
    //   Blob/Blob :14、Seeker/Seeker :189、TheCharred/Charred_Archer_Fader :233、TheCharred/Charred_Melee_Fader :237。
    //   改版本后同一条命令即可复核：`grep -n "Charred_Melee_Fader\|^Seeker/Seeker$\|^Blob/Blob$" char-top-prefabs.txt`。
    //   prefab 名 = 清单第二段（Unity 预制体根物体名，与资产文件名同源）；运行时仍会再走
    //   ZNetScene.GetPrefab(name) 做一次存在性取证，取不到就带日志拒绝生成（不静默、不猜）。
    //
    // **输入形式约束（刷单坑）**：payload 的语法层（SkillParamSyntax.TryParsePairs）只接受
    // 「有限数字或小写标识符 a-z0-9_」作为取值，所以带大写（如 Charred_Melee_Fader）的原版名
    // **无法直接写进**效果块参数；正确写法是全小形式 `charred_melee_fader`，TryNormalize 会大小写
    // 不敏感地还原成 Unity 要求的精确名。中文别名只供编辑器下拉/自动描述/外放 schema 用，永不进 wire。
    //
    // 为什么起手只收 4 只（m13 裁决：怪池先 4 只，扩大另立单）——m14 S03 波按「另立单」口径扩到 5 只（+Skeleton）：
    //   ① 就是 Boss 真单位召唤的现行口径（`BossMechanicRules.SummonUnitPrefabFor` 的 S03→Blob、
    //      S06→Seeker，S07 灰烬 → 两种 _Fader），m9 已端内实证「友方化 + 自主索敌 + 无崩溃」；
    //   ② 每多一只 = 多一次「该 prefab 是否真有 Character/MonsterAI/CharacterDrop」的隐式假设验证
    //      （无 Character 会被生成函数带日志销毁；无 MonsterAI 只退化成 SetTamed，行为不可预测）；
    //   ③ 起手 4 只都是高层怪（软泥/追寻者/灰烬战士），不属于低阶刷子带；m14 扩入的 Skeleton 是低阶亡灵，
    //      但**真单位召唤一律零掉落双链**（SummonUnitRuntime：关掉落开关 + 清空掉落表）⇒ 「刷素材」收益恒为 0，
    //      这条筛选口径由零掉落取代，不再靠「只收高层怪」维持。
    //
    // 为什么独立于 `BossMechanicRules.SummonUnitPrefabWhitelist` 另立一张表：
    //   那张是 `HashSet<string>`（**迭代顺序不保证**）且无私服别名——直接拿来当编辑器下拉会让选项
    //   顺序随机抖动（测试与目检都会抖）。分工是：本表 = 可选池 + 归一化 + 中文别名 + 值域校验单源；
    //   `BossMechanicRules` 的白名单 = 运行时安全锁（防机制键被改后实例化任意 prefab），
    //   且它的集合**由本表 entries 生成**（单源派生，不手抄第二份名字表）。
    // ============================================================================================

    /// <summary>召唤真单位池的一项：prefab 名 + 中文别名 + 归类 + 取证来源。</summary>
    public sealed class SkillSummonUnitEntry
    {
        /// <summary>ZNetScene 里的 prefab 名（原版资产名，禁手改大小写）。</summary>
        public readonly string Prefab;
        /// <summary>中文别名（编辑器下拉/自动描述用，也允许作为输入被反查）。</summary>
        public readonly string Alias;
        /// <summary>归类（仅用于展示分组；当前 5 只同属「原版召唤物」）。</summary>
        public readonly string Category;
        /// <summary>取证来源：prefab 名清单文件的行号 + 目录（防「猜名」返工）。</summary>
        public readonly string Source;

        public SkillSummonUnitEntry(string prefab, string alias, string category, string source)
        {
            Prefab = prefab ?? "";
            Alias = alias ?? "";
            Category = category ?? "";
            Source = source ?? "";
        }
    }

    /// <summary>工坊召唤真单位怪池（纯表；无状态查询）。</summary>
    public static class SkillSummonUnitCatalog
    {
        /// <summary>
        /// 工坊 `summon` 效果块选真单位的参数键名（第 8 个实体面键）。
        /// 登记状态：已在 `SkillEntityParamKeys.All/Symbolic` + `SkillParamRules.PayloadParamKeys`
        /// + `AllowedPayloadKeys(Summon)` 三层白名单同批登记；值域校验单源 =
        /// `SkillEntityParamKeys.TryValidateSymbolicValue` 的 `unit` 分支（本表就是值域）。
        /// **键字面量单源**：本常量转发 <see cref="SkillEntityParamKeys.Unit"/>（不写第二份 "unit" 字面量）。
        /// </summary>
        public const string ParamKey = SkillEntityParamKeys.Unit;

        /// <summary>
        /// 未设哨兵（`unit=` 空串 = 不召真单位，走原幻影路径）。
        /// 下拉首项显示它（= 幻影）：<b>新添加行选它 = 不落键</b>（添加行空值仍被 27i 拒，空串只对**已有行**可切回）；
        /// 存量技能从未写过本键，天然就是幻影（零回归）。
        /// </summary>
        public const string UnsetOption = "";

        // ---- 五个 prefab 名的**唯一字面量源**：BossMechanicRules 的五个 public 常量从这里派生 ----
        public const string PrefabBlob = "Blob";
        public const string PrefabSeeker = "Seeker";
        public const string PrefabCharredMeleeFader = "Charred_Melee_Fader";
        public const string PrefabCharredArcherFader = "Charred_Archer_Fader";

        /// <summary>
        /// 骷髅（m14 S03 波扩池第 5 只）：原版 Bonemass 投掷召怪链 `bonemass_spawn` 的两个 spawnPrefab 之一
        /// （另一只 = <see cref="PrefabBlob"/>），取证见 `E:/tools/dd-backlog/boss-carrier-forensics.md` §三「Skeleton」
        /// （Character/MonsterAI/CharacterDrop 齐备、randomWeapon 80% 剑 20% 弓、drops=2）。
        /// </summary>
        public const string PrefabSkeleton = "Skeleton";

        private const string CategoryVanilla = "原版召唤物";

        /// <summary>怪池本体（顺序即编辑器下拉顺序；与 Boss 真单位召唤的现行 5 只口径一致）。</summary>
        public static readonly IReadOnlyList<SkillSummonUnitEntry> Entries = new[]
        {
            new SkillSummonUnitEntry(PrefabBlob, "软泥", CategoryVanilla,
                "char-top-prefabs.txt:14（Blob/Blob）"),
            new SkillSummonUnitEntry(PrefabSeeker, "追寻者", CategoryVanilla,
                "char-top-prefabs.txt:189（Seeker/Seeker）"),
            new SkillSummonUnitEntry(PrefabCharredMeleeFader, "灰烬战士", CategoryVanilla,
                "char-top-prefabs.txt:237（TheCharred/Charred_Melee_Fader）"),
            new SkillSummonUnitEntry(PrefabCharredArcherFader, "灰烬弓手", CategoryVanilla,
                "char-top-prefabs.txt:233（TheCharred/Charred_Archer_Fader）"),
            // m14 S03 波扩池：原版 Bonemass 投掷召怪的骷髅（低阶亡灵，但真单位同样是零掉落双链 ⇒ 无刷素材收益）
            new SkillSummonUnitEntry(PrefabSkeleton, "骷髅", CategoryVanilla,
                "char-top-prefabs.txt:200（Skeleton/Skeleton）")
        };

        private static readonly Dictionary<string, SkillSummonUnitEntry> s_byPrefab =
            BuildIndex(true, StringComparer.Ordinal);

        private static readonly Dictionary<string, SkillSummonUnitEntry> s_byPrefabLoose =
            BuildIndex(true, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, SkillSummonUnitEntry> s_byAlias =
            BuildIndex(false, StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, SkillSummonUnitEntry> BuildIndex(bool byPrefab, StringComparer comparer)
        {
            var map = new Dictionary<string, SkillSummonUnitEntry>(Entries.Count, comparer);
            for (int i = 0; i < Entries.Count; i++)
            {
                SkillSummonUnitEntry e = Entries[i];
                string key = byPrefab ? e.Prefab : e.Alias;
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key)) continue;
                map.Add(key, e);
            }
            return map;
        }

        /// <summary>怪池条目数。</summary>
        public static int Count { get { return Entries.Count; } }

        /// <summary>怪池 prefab 名（有序；外放 schema 的 summon_unit 枚举源用）。</summary>
        public static IReadOnlyList<string> PrefabNames
        {
            get
            {
                var list = new List<string>(Entries.Count);
                for (int i = 0; i < Entries.Count; i++) list.Add(Entries[i].Prefab);
                return list;
            }
        }

        /// <summary>是否精确命中怪池（区分大小写：判据是「取证过的 Unity 规范名」，输入请先走 TryNormalize）。</summary>
        public static bool IsWhitelisted(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.ContainsKey(prefabName);
        }

        /// <summary>
        /// 把用户输入（wire 名或中文别名，允许首尾空白）收敛成怪池里的**规范写法** prefab 名。
        /// 未命中返回 false —— 调用方必须按「打警告 + 明确回落幻影」处理，禁止拿脏值去 GetPrefab。
        ///
        /// 为什么名字查询大小写宽松：payload 参数值语法层只接受小写标识符（a-z0-9_），所以
        /// `Charred_Melee_Fader` 只能写成 `charred_melee_fader`，这里再用大小写不敏感查表还原成
        /// Unity 要求的精确名字（GetPrefab 区分大小写）。
        /// </summary>
        public static bool TryNormalize(string raw, out string prefabName)
        {
            prefabName = "";
            if (string.IsNullOrEmpty(raw)) return false;
            string key = raw.Trim();
            if (key.Length == 0) return false;

            SkillSummonUnitEntry e;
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

        /// <summary>中文别名（不在怪池返回空串）。</summary>
        public static string AliasOf(string prefabName)
        {
            SkillSummonUnitEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Alias : "";
        }

        /// <summary>取证来源（不在怪池返回空串；改版本复核用）。</summary>
        public static string SourceOf(string prefabName)
        {
            SkillSummonUnitEntry e;
            return !string.IsNullOrEmpty(prefabName) && s_byPrefab.TryGetValue(prefabName, out e) ? e.Source : "";
        }

        /// <summary>
        /// 怪池的**可写入形式**（全小写，直接可写进效果块参数；缺省顺序 = 怪池顺序）。
        /// 首项是 <see cref="UnsetOption"/>（空串 = 不召真单位 = 幻影，照空哨兵口径）。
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

        /// <summary>
        /// 工坊下拉的**选项表**（2026-12-09 片 3a 待办#19）：工坊不再提供「不写 = 幻影」这条路，
        /// 所以首项 <see cref="UnsetOption"/> 不进工坊视图（与红码 <c>summon_unit_required</c> 同一口径）。
        /// <para><see cref="ParamOptions"/> 继续保留空串首项：它是**数据层可写入形式**（旧 SkillSchemaExporter 外部 schema 包、
        /// 解析层空串 = HasUnit=false 的旧语义都靠它）；工坊视图只负责“不给选”。两份都由本表派生，禁第三份列表。</para>
        /// </summary>
        public static IReadOnlyList<string> WorkshopParamOptions
        {
            get
            {
                var list = new List<string>(Entries.Count);
                for (int i = 0; i < Entries.Count; i++) list.Add(Entries[i].Prefab.ToLowerInvariant());
                return list;
            }
        }

        /// <summary>可写入形式（全小写）：`Charred_Melee_Fader` → `charred_melee_fader`；不在怪池返回空串。</summary>
        public static string WritableOf(string prefabName)
        {
            return IsWhitelisted(prefabName) ? prefabName.ToLowerInvariant() : "";
        }

        /// <summary>怪池示例提示（lint 红字/编辑器提示共用一句，防两处口径漂移）。
        /// 示例只取前两条且**循环取用**（缩池到 0/1 条时自动降级，绝不 IndexOutOfRange）。</summary>
        public static string ExamplesHint
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append("从召唤单位下拉里选一个（共 ").Append(Entries.Count).Append(" 种，取值全小写；留空 = 幻影）");
                for (int i = 0; i < Entries.Count && i < 2; i++)
                {
                    sb.Append(i == 0 ? "，例如 " : "、");
                    sb.Append(Entries[i].Prefab.ToLowerInvariant()).Append("（").Append(Entries[i].Alias).Append("）");
                }
                return sb.ToString();
            }
        }

        /// <summary>被拒的**原因**（lint 红字用；不带「已回落」口吻，因为校验阶段什么都没发生）。</summary>
        public static string RejectReason(string raw)
        {
            return "召唤单位「" + (raw == null ? "" : raw.Trim()) + "」不在真单位怪池内";
        }

        /// <summary>被拒时的「说人话」提示（运行时日志用，带「已回落幻影」的后果交代）。
        /// 示例同样**循环取用**（缩池安全）。</summary>
        public static string RejectMessage(string raw)
        {
            var sb = new StringBuilder();
            sb.Append(RejectReason(raw)).Append("（可选 ").Append(Count).Append(" 种");
            for (int i = 0; i < Entries.Count && i < 2; i++)
            {
                sb.Append(i == 0 ? "，例如 " : "/");
                sb.Append(Entries[i].Alias).Append('/').Append(Entries[i].Prefab.ToLowerInvariant());
            }
            sb.Append("），已回落幻影召唤");
            return sb.ToString();
        }

        /// <summary>
        /// 符号键取值校验（lint 红 + 编辑器回弹共用）：
        /// 空串 = 未设（合法，走幻影）→ true；命中怪池（大小写不敏感/中文别名）→ true；
        /// 否则 <paramref name="error"/> 给人话原因、<paramref name="hint"/> 给可选值清单。
        /// </summary>
        public static bool TryValidate(string raw, out string error, out string hint)
        {
            error = null;
            hint = null;
            string v = raw == null ? "" : raw.Trim();
            if (v.Length == 0) return true;
            string ignored;
            if (TryNormalize(v, out ignored)) return true;
            error = RejectReason(v);
            hint = ExamplesHint;
            return false;
        }
    }
}
