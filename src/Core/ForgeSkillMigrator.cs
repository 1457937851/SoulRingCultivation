using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeMigrationCategories：staged 迁移的逐类计数标签（报告与测试共用的单源；禁调用方另写字符串）。
    // ============================================================================================
    public static class ForgeMigrationCategories
    {
        // 目标层
        public const string TargetAlliesRadius = "target.allies_radius";
        public const string TargetWorldTerrain = "target.world_terrain_hidden";
        public const string TargetUnchanged = "target.unchanged";

        // 触发层 / 投送层分流
        public const string TriggerInstant = "trigger.instant";
        public const string TriggerEmpower = "trigger.empower";
        public const string TriggerChannelHold = "trigger.channel_hold";
        public const string TriggerReactiveWindow = "trigger.reactive_window";
        public const string DeliveryInstant = "delivery.instant";
        public const string DeliveryProjectile = "delivery.projectile_shape";
        public const string DeliveryZone = "delivery.zone";
        public const string DeliveryDashBlock = "delivery.dash_block";
        public const string DeliveryLaunch = "delivery.launch_projectile";

        // toggle 分流（Q12 拍板）
        public const string ToggleToZone = "toggle.to_zone";
        public const string ToggleToWindowTime = "toggle.to_window_time";
        public const string ToggleToWindowCount = "toggle.to_window_count";
        public const string ToggleMergedIntoZone = "toggle.merged_into_zone";
        public const string ToggleDrainFolded = "toggle.drain_folded";

        /// <summary>片 4a-1（A-new-2 方案 a）：44 条有 zone 层的 toggle 迁移行写隐藏标记键 toggle_origin="1"（35 Spawn + 9 钩子）。</summary>
        public const string ToggleOriginMarked = "toggle.origin_marked";

        // 效果层
        public const string EffectTimingPerTick = "effect.timing_per_tick";
        public const string EffectTimingTrapOnce = "effect.timing_trap_once";

        /// <summary>片 4a-1（A6-R）：41 迁移行的 49 个非 damage/heal ON 块强制写 JSON 键 timing="on_cast"（行级记账）。</summary>
        public const string EffectTimingOnCast = "effect.timing_on_cast";
        public const string PassiveVerbatim = "passive.verbatim";

        // 片 4a-1：处决块（finisher_window → effect.execute）
        public const string FinisherToExecute = "finisher.to_execute";
        public const string RemovedFinisherWindowEmpty = "removed.finisher_window_empty";

        /// <summary>片 4a-1（Q15）：毒刃 W06_A03a apply_debuff stat=dot value 6 → scale 0.5 折算。</summary>
        public const string FixW06A03aDotScale = "fix.w06a03a_dot_scale";

        /// <summary>
        /// 片 B6-a（乙案 §15 定稿）：受击反击折算 —— `apply_buff{counter_attack,120,5}` → `damage{scale:1,type:slash}`
        /// + `dmg_scale` 0 → 2.88（尘拍「随技能强度缩放」）。两行：W01_A06a / W19_A06a。
        /// </summary>
        public const string ReactiveCounterToDamage = "reactive.counter_to_damage";

        // 删除键 / 字段
        public const string RemovedGcd = "removed.gcd";
        public const string RemovedChannelBlock = "removed.channel_block";
        public const string RemovedRepeat = "removed.repeat";
        public const string RemovedDotInterval = "removed.dot_interval";
        public const string RemovedRefresh = "removed.refresh";
        public const string RemovedToggleRatios = "removed.toggle_ratios";
        public const string RemovedActiveModeTrigger = "removed.active_mode_trigger";
        /// <summary>
        /// 区域跟随恢复批（zone-follow，2026-12-20）：v3 `delivery_params.follow_caster=1` 恢复现役 →
        /// v4 `delivery.zone.follow_caster="1"`（10 条内置域技能；原「removed.follow_caster」类目随 R3b 删键退役，
        /// 本批改名为 restored.follow_caster 并改语义；不写 "0" 死值 —— 关 = 缺键）。
        /// </summary>
        public const string FollowCasterRestored = "restored.follow_caster";

        // 官方修正 / 隐藏保留
        public const string FixW15A02aKnockback = "fix.w15a02a_knockback";
        public const string VersionOnly = "version.def_version_to_4";
    }

    /// <summary>单条定义的迁移变更（报告「逐条变更清单」一行）。</summary>
    public sealed class ForgeMigrationChange
    {
        public ForgeMigrationChange(string skillId)
        {
            SkillId = skillId ?? "";
            Categories = new List<string>();
            Notes = new List<string>();
        }

        public string SkillId { get; private set; }

        /// <summary>命中的迁移类别（去重、保持首次出现序）。</summary>
        public List<string> Categories { get; private set; }

        /// <summary>人话说明（报告「说明」列）。</summary>
        public List<string> Notes { get; private set; }

        /// <summary>手写文案疑似失效（desc_auto=false 且机制被改）——片 4 desc 同步批的候选清单。</summary>
        public bool DescAffected;

        public void Mark(string category)
        {
            for (int i = 0; i < Categories.Count; i++)
            {
                if (string.Equals(Categories[i], category, StringComparison.Ordinal)) return;
            }
            Categories.Add(category);
        }

        public void Note(string note)
        {
            if (string.IsNullOrEmpty(note)) return;
            for (int i = 0; i < Notes.Count; i++)
            {
                if (string.Equals(Notes[i], note, StringComparison.Ordinal)) return;
            }
            Notes.Add(note);
        }
    }

    /// <summary>迁移报告（确定性：无时间戳、无环境信息，可由 --check 逐字节复现）。</summary>
    public sealed class ForgeMigrationReport
    {
        private static readonly List<string> s_textSensitiveCategories = new List<string>
        {
            ForgeMigrationCategories.ToggleToZone,
            ForgeMigrationCategories.ToggleToWindowTime,
            ForgeMigrationCategories.ToggleToWindowCount,
            ForgeMigrationCategories.ToggleMergedIntoZone,
            ForgeMigrationCategories.ToggleDrainFolded,
            ForgeMigrationCategories.TriggerChannelHold,
            ForgeMigrationCategories.DeliveryZone,
            ForgeMigrationCategories.DeliveryDashBlock,
            ForgeMigrationCategories.DeliveryLaunch,
            ForgeMigrationCategories.TriggerReactiveWindow,
            ForgeMigrationCategories.RemovedRepeat,
            ForgeMigrationCategories.RemovedRefresh,
            ForgeMigrationCategories.RemovedChannelBlock,
            ForgeMigrationCategories.RemovedToggleRatios,
            ForgeMigrationCategories.FixW15A02aKnockback,
            ForgeMigrationCategories.FinisherToExecute,
            ForgeMigrationCategories.FixW06A03aDotScale,
            // 片 B6-a（乙案）：counter_attack 固定值改成随强度缩放的 damage 块 ⇒ 手写文案（W19）也必须重写
            ForgeMigrationCategories.ReactiveCounterToDamage
        };

        public ForgeMigrationReport()
        {
            CategoryCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            AuthorBatches = new SortedDictionary<string, int>(StringComparer.Ordinal);
            Changes = new List<ForgeMigrationChange>();
        }

        public int TotalDefs;
        public int ActiveDefs;
        public int PassiveDefs;

        /// <summary>只抬 def_version（被动分支 504 条；逐条变更清单不重复列，见报告 §2）。</summary>
        public int VersionOnlyDefs;

        /// <summary>已是新模型（幂等重放时全部命中）。</summary>
        public int UnchangedDefs;

        /// <summary>逐类计数（键 = ForgeMigrationCategories 常量）。</summary>
        public SortedDictionary<string, int> CategoryCounts { get; private set; }

        /// <summary>批次溯源：author 原样保留（E22），此处只记账。</summary>
        public SortedDictionary<string, int> AuthorBatches { get; private set; }

        /// <summary>逐条变更清单（本次实际改动的定义；已是 v4 的幂等重放不进表）。</summary>
        public List<ForgeMigrationChange> Changes { get; private set; }

        public void Count(string category)
        {
            int current;
            CategoryCounts.TryGetValue(category, out current);
            CategoryCounts[category] = current + 1;
        }

        public int CountOf(string category)
        {
            int value;
            return CategoryCounts.TryGetValue(category, out value) ? value : 0;
        }

        public void CountAuthor(string author)
        {
            string key = string.IsNullOrEmpty(author) ? "(空)" : author;
            int current;
            AuthorBatches.TryGetValue(key, out current);
            AuthorBatches[key] = current + 1;
        }

        /// <summary>只累加类别计数，不进逐条清单（仅抬 def_version 的行）。</summary>
        public void CountCategories(ForgeMigrationChange change)
        {
            if (change == null) return;
            for (int i = 0; i < change.Categories.Count; i++) Count(change.Categories[i]);
        }

        public void Add(ForgeMigrationChange change)
        {
            if (change == null) return;
            Changes.Add(change);
            for (int i = 0; i < change.Categories.Count; i++) Count(change.Categories[i]);
        }

        /// <summary>该变更是否应计入 desc 影响列（手写文案失效候选）。</summary>
        public static bool IsDescAffected(ForgeMigrationChange change)
        {
            if (change == null) return false;
            for (int i = 0; i < change.Categories.Count; i++)
            {
                if (s_textSensitiveCategories.Contains(change.Categories[i])) return true;
            }
            return false;
        }

        /// <summary>脚本生成报告正文（确定性；禁手写、禁时间戳）。</summary>
        public string BuildMarkdown()
        {
            var sb = new StringBuilder(8192);
            sb.Append("# 魂技工坊 · v4 库迁移报告（片 3b + 片 4a-1 + 4a-2 搬库，自动生成，禁手改）\n\n");
            sb.Append("> 生成：`GateTool migrate-forge-library <repoRoot> <coreDll>`（`--check` 只比对 json 字节，不重写本报告）\n");
            sb.Append("> 源：`").Append(ForgeSkillMigrator.SourceRelativePath).Append("`（已搬库归档的原随包库，version 1，def_version 1/2）")
                      .Append(" → 产物：`").Append(ForgeSkillMigrator.StagedRelativePath).Append("`（五层模型库，version 2，def_version 4）\n");
            sb.Append("> 产物**就是**随包内置库本体：进 zip、进进房指纹（文件名由 `CoreTableCatalog.BuiltinLibraryFiles` 单源给出）。\n\n");

            sb.Append("## 1. 总量\n\n");
            sb.Append("| 项 | 条数 |\n|---|---:|\n");
            sb.Append("| 定义总数 | ").Append(TotalDefs.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            sb.Append("| 主动（active） | ").Append(ActiveDefs.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            sb.Append("| 被动（passive） | ").Append(PassiveDefs.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            sb.Append("| 本次实质改动（逐条清单条数） | ").Append(Changes.Count.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            sb.Append("| 仅抬 def_version（被动 504 条） | ").Append(VersionOnlyDefs.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            sb.Append("| 已是新模型（幂等跳过） | ").Append(UnchangedDefs.ToString(CultureInfo.InvariantCulture)).Append(" |\n\n");

            sb.Append("## 2. 逐类计数\n\n");
            sb.Append("| 类别 | 条数 |\n|---|---:|\n");
            foreach (var pair in CategoryCounts)
            {
                sb.Append("| `").Append(pair.Key).Append("` | ")
                  .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            }
            sb.Append('\n');

            sb.Append("## 3. 批次溯源（author 原样保留，E22）\n\n");
            sb.Append("| author | 条数 |\n|---|---:|\n");
            foreach (var pair in AuthorBatches)
            {
                sb.Append("| `").Append(pair.Key).Append("` | ")
                  .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append(" |\n");
            }
            sb.Append('\n');

            int descRows = 0;
            for (int i = 0; i < Changes.Count; i++) if (Changes[i].DescAffected) descRows++;

            sb.Append("## 4. 逐条变更清单\n\n");
            sb.Append("「desc 影响」列 = `desc_auto=false`（手写文案）且本行机制被迁移改动 ⇒ 文案可能仍在描述已删机制，");
            sb.Append("列入片 4 的 desc 同步批（规格 §6⑧）。本批共 **")
              .Append(descRows.ToString(CultureInfo.InvariantCulture)).Append("** 条。\n\n");
            sb.Append("| skill_id | 类别 | 说明 | desc 影响 |\n|---|---|---|---|\n");
            for (int i = 0; i < Changes.Count; i++)
            {
                ForgeMigrationChange change = Changes[i];
                sb.Append("| `").Append(change.SkillId).Append("` | ");
                for (int k = 0; k < change.Categories.Count; k++)
                {
                    if (k > 0) sb.Append(' ');
                    sb.Append('`').Append(change.Categories[k]).Append('`');
                }
                sb.Append(" | ");
                for (int k = 0; k < change.Notes.Count; k++)
                {
                    if (k > 0) sb.Append("；");
                    sb.Append(change.Notes[k]);
                }
                sb.Append(" | ").Append(change.DescAffected ? "是" : "否").Append(" |\n");
            }
            sb.Append('\n');

            sb.Append("## 5. 已登记的迁移残留（本批不修）\n\n");
            sb.Append("- launch_projectile 4 条的**飞行距离**（老缺省 12 米）在新模型无参数：片 4 裁决承载（target.range 或隐藏键，禁静默丢）。\n");
            sb.Append("- `finisher_window` 3 条 -> **damage 块属性** `execute=1` + `hp_threshold`（处决线）+ `scale`（承载处决倍率；适配器出料钉 1 中性还原位级等价，A1 乙案）；`trigger=low_hp` / `cost` 固定项不入块，过渡期 cost=15 由适配器合成（B14），预算与积分批同批重算。\n");
            sb.Append("- `toggle_origin`（44 条有 zone 层的 toggle 迁移行）= 隐藏标记键，值钉 \"1\"；运行期域活性账本判别依据归 4c-3，键的 `DeliveryParamKeys` 注册面归 4a-2（本批只落 JSON，不触 v3 编译门）。\n");
            sb.Append("- 41 迁移行的 49 个非 damage/heal ON 块**显式写键** `timing=on_cast`（防 buff 每跳续杯 / flag 每跳重放）；全局缺省契约（未声明 timing ⇒ 每跳全量旧行为）只留给原 zone 6 行 7 块与宿主合成域。\n");
            sb.Append("- `world_terrain` 7 条走隐藏 verbatim 通道（targeting 与原 target_params 均不动），不进 7 值枚举（M-C）。\n");
            sb.Append("- toggle 删除带来的姿态扣魂行为消失（Q12：empower 8 条改窗口）——行为变化项由片 4 兑现，本批只落数据。\n");
            sb.Append("- 源库 toggle **空块 58 条**（`toggle:{}` / `enabled` 非 true）同批一并删除：全链 inert（运行期 `SkillToggleRules` 只对 `enabled=true` 注册），删键零行为。\n");
            return sb.ToString();
        }
    }

    // ============================================================================================
    // ForgeSkillMigrator：V3 定义库 → 五层模型（片 3b 规格 §2）
    //
    // 四契约照 SchemaMigrator（片 3b 规格 §1 第 3 项；规格点名「幂等/克隆步进/校验后提交/失败回退」）：
    //   1) 幂等：def_version ≥ 4 的定义逐字节原样通过（二次运行输出不变）；
    //   2) 克隆步进：全部改动在 Clone 出来的树上做，源树一棵不动；
    //   3) 校验后提交：整库全部迁移完 + 逐条 TryFromJson 与不变量校验通过，才拼装输出文本；
    //   4) 失败回退：任一条失败 ⇒ 返回 false、stagedText=null，输出**不落盘**（调用方原定义不动）。
    //
    // 源版本受理：def_version ∈ [1,3]（1=全库 active、2=全部 passive 容器、3=模板种子口径）；
    //   未知（≤0 或 4 以上但非法区间）明确拒绝，禁猜。
    // 零 catch（Gate b 棘轮）：全部失败走 out error。
    // ============================================================================================
    public static class ForgeSkillMigrator
    {
        /// <summary>五层模型的定义版本号（staged 全库 = 4；`CurrentDefVersion=3` 与旧库种子 3 一律不动——C9）。</summary>
        public const int TargetDefVersion = 4;

        /// <summary>
        /// 库文件顶层版本号（= `SkillForgeLibraryCodec.CurrentVersion`，片 4a-2 已抬到 2）。
        /// M7/C9 只翻库版本：**def_version 不抬 4、种子留 3、CurrentDefVersion 不动**（防伪新模型过门）。
        /// </summary>
        public const int StagedLibraryVersion = 2;

        public const int MinAcceptedDefVersion = 1;
        public const int MaxAcceptedDefVersion = 3;

        /// <summary>
        /// 迁移**源**（老 v3 内置库）的归档相对路径（片 4a-2 / A3）：搬库后 `data/` 只留 v4 成品，
        /// v3 原件移进 `dev/migration/` 留作可重放源。**不进 DataPaths、不进指纹、不进 zip**（只服务工具链）。
        /// </summary>
        public const string SourceRelativePath = "dev/migration/skill_baseline_v3.json";

        /// <summary>
        /// staged 产物相对路径（片 4a-2 搬库后 = 随包内置库本体，进 data/、进 zip、进指纹）。
        /// **文件名不另写一份字面量**：从 <see cref="CoreTableCatalog.BuiltinLibraryFiles"/> 派生（源码锁 L1：
        /// 内置库文件名字面量全 src 恰 1 处，就在该清单）。
        /// </summary>
        public static readonly string StagedRelativePath = "data/" + CoreTableCatalog.BuiltinLibraryFiles[0];
        public const string ReportRelativePath = "dev/migration/迁移报告.md";

        /// <summary>魂力池满值（E19 单源 SpiritRules:18：Lv.99 327.5）—— 魂 pct 折算的分母。</summary>
        private const double SpiritPoolForPct = 327.5;

        /// <summary>Q14 拍板：drain_resource=hp 的唯一行（W05_A03a）直接取 5%/秒，不做魂折算。</summary>
        private const double DrainHpPctFixed = 5;

        /// <summary>效果块数上限：**转调 meta 表常量**（M1 单源；本处不另存字面量）。</summary>
        private const int MaxEffectBlocks = ForgeFieldMetaTable.MaxEffectBlocks;

        /// <summary>Q12 已拍的 8 条 empower+toggle：断筋 → 按时间 20 秒。</summary>
        private static readonly string[] s_windowTimeRows = { "W02_A05a", "W20_A05a" };

        /// <summary>Q12 已拍的 8 条 empower+toggle：闷响/破盾/贯穿/缴械 → 按次数 20 次。</summary>
        private static readonly string[] s_windowCountRows = { "W03_A01a", "W21_A01a", "W03_A03a", "W21_A03a", "W04_A03a", "W05_A05a" };

        /// <summary>Q12 窗口统一值（尘确认）。</summary>
        private const double Q12WindowValue = 20;

        /// <summary>m9：toggle→zone 非 self 3 行里唯一需要把 radius 搬到 zone 的（world_terrain 2 条整块 verbatim）。</summary>
        private const string RadiusToZoneRow = "W11_A03b";

        /// <summary>官方修正（尘裁决）：W15_A02a 重击 knockback 6 → 1。</summary>
        private const string KnockbackFixRow = "W15_A02a";
        private const double KnockbackFixValue = 1;

        /// <summary>Q15（片 4a-1）：毒刃 dot 块由 value 读改 scale 读的折算值（尘：不求精确保绝对量，平衡交积分批）。</summary>
        private const string DotFoldRow = "W06_A03a";
        private const double DotFoldScale = 0.5;

        /// <summary>片 4a-1（B-2）：toggle 迁移行的隐藏标记键（wire 值钉 "1"，IsFlagOn 只认字面 "1"）。</summary>
        private const string ToggleOriginKey = SkillParamRules.ToggleOriginParamKey;
        private const string ToggleOriginValue = "1";

        /// <summary>
        /// 整库迁移。`sourceText` = 内置库原文；成功时 `stagedText` = 单行 staged 库（version 2）。
        /// 失败时 `stagedText=null` 且 `report=null`（回退：调用方原定义不动）。
        /// </summary>
        public static bool TryMigrateLibrary(string sourceText, out string stagedText, out ForgeMigrationReport report, out string error)
        {
            stagedText = null;
            report = null;
            error = null;

            List<ForgeJsonValue> defs;
            int version;
            if (!ForgeSkillJson.TryParseLibrary(sourceText, out defs, out version, out error)) return false;
            if (version > StagedLibraryVersion)
            {
                error = "源库 version=" + version.ToString(CultureInfo.InvariantCulture)
                        + " 高于本片受理上限 " + StagedLibraryVersion.ToString(CultureInfo.InvariantCulture);
                return false;
            }

            var migrated = new List<ForgeJsonValue>(defs.Count);
            var built = new ForgeMigrationReport();

            for (int i = 0; i < defs.Count; i++)
            {
                ForgeJsonValue node;
                ForgeMigrationChange change;
                string defError;
                if (!TryMigrateDefinition(defs[i], out node, out change, out defError))
                {
                    error = "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 条定义迁移失败：" + defError;
                    return false;
                }
                migrated.Add(node);
                built.TotalDefs++;
                if (string.Equals(node.StringOr("type", "active"), "passive", StringComparison.Ordinal)) built.PassiveDefs++;
                else built.ActiveDefs++;
                built.CountAuthor(node.StringOr("author", ""));
                if (change == null) built.UnchangedDefs++;
                else if (HasSubstantiveChange(change)) built.Add(change);
                else
                {
                    // 只抬版本的被动行：类别计数要算（passive.verbatim = 504），但不进逐条清单
                    built.CountCategories(change);
                    built.VersionOnlyDefs++;
                }
            }

            // 校验后提交：整库逐条再读一遍（防写出侧与读入侧口径漂移）
            for (int i = 0; i < migrated.Count; i++)
            {
                string verifyError;
                if (!ValidateMigrated(migrated[i], out verifyError))
                {
                    error = "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 条定义校验失败：" + verifyError;
                    return false;
                }
            }

            stagedText = ForgeSkillJson.SerializeLibrary(migrated, StagedLibraryVersion);
            report = built;
            return true;
        }

        /// <summary>
        /// 单条迁移（克隆步进：源节点不被修改）。已是新模型（def_version ≥ 4）⇒ 原样克隆、
        /// `change=null`（幂等）。失败时 `migrated=null` 且不改源。
        /// </summary>
        public static bool TryMigrateDefinition(ForgeJsonValue source, out ForgeJsonValue migrated, out ForgeMigrationChange change, out string error)
        {
            migrated = null;
            change = null;
            error = null;
            if (source == null || source.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义节点不是对象";
                return false;
            }

            string skillId = source.StringOr("skill_id", "");
            if (string.IsNullOrEmpty(skillId))
            {
                error = "定义缺少 skill_id";
                return false;
            }

            int sourceVersion = source.IntOr("def_version", 0);
            if (sourceVersion >= TargetDefVersion)
            {
                migrated = source.Clone();
                return true;
            }
            if (sourceVersion < MinAcceptedDefVersion || sourceVersion > MaxAcceptedDefVersion)
            {
                error = "定义 `" + skillId + "` 的源 def_version=" + sourceVersion.ToString(CultureInfo.InvariantCulture)
                        + " 不在受理区间 [" + MinAcceptedDefVersion.ToString(CultureInfo.InvariantCulture)
                        + "," + MaxAcceptedDefVersion.ToString(CultureInfo.InvariantCulture) + "]";
                return false;
            }

            string typeWire = source.StringOr("type", "active");
            var changed = new ForgeMigrationChange(skillId);
            ForgeSkillDefinition def;

            if (string.Equals(typeWire, "passive", StringComparison.Ordinal))
            {
                if (!MigratePassive(source, changed, out def, out error)) return false;
            }
            else if (string.Equals(typeWire, "active", StringComparison.Ordinal))
            {
                if (!MigrateActive(source, changed, out def, out error)) return false;
            }
            else
            {
                error = "定义 `" + skillId + "` 的种类 `type`=" + typeWire + " 未定义";
                return false;
            }

            changed.Mark(ForgeMigrationCategories.VersionOnly);
            bool descAuto = source.BoolOr("desc_auto", true);
            changed.DescAffected = !descAuto && ForgeMigrationReport.IsDescAffected(changed);

            migrated = def.ToJson();
            change = changed;
            return true;
        }

        // ============================================================================================
        // 被动分支：键值一律 verbatim，只抬 def_version（§2.3）
        // ============================================================================================

        private static bool MigratePassive(ForgeJsonValue source, ForgeMigrationChange change, out ForgeSkillDefinition def, out string error)
        {
            def = null;
            error = null;

            var result = new ForgeSkillDefinition();
            result.Kind = ForgeSkillKind.Passive;
            result.DefVersion = TargetDefVersion;
            for (int i = 0; i < source.Members.Count; i++)
            {
                result.Root.Items.Add(new KeyValuePair<string, ForgeJsonValue>(source.Members[i].Key, source.Members[i].Value));
            }
            result.Passive = new ForgePassiveLayer(result.Root);

            change.Mark(ForgeMigrationCategories.PassiveVerbatim);
            change.Note("passive 键值 verbatim（mode/passive_condition/scope_tag 隐藏保留），仅 def_version 2→4");
            def = result;
            return true;
        }

        // ============================================================================================
        // 主动分支：五层重建
        // ============================================================================================

        private static bool MigrateActive(ForgeJsonValue source, ForgeMigrationChange change, out ForgeSkillDefinition def, out string error)
        {
            def = null;
            error = null;
            string skillId = source.StringOr("skill_id", "");

            var result = new ForgeSkillDefinition();
            result.Kind = ForgeSkillKind.Active;
            result.DefVersion = TargetDefVersion;

            // ---- 根层：层拥有键与待删键之外全部 verbatim ----
            bool hadModeOrTrigger = false;
            bool hadGcd = false;
            bool hadChannelBlock = false;
            for (int i = 0; i < source.Members.Count; i++)
            {
                string key = source.Members[i].Key;
                if (ForgeModelVocabulary.IsActiveLayerKey(key)) continue;
                if (string.Equals(key, "channel", StringComparison.Ordinal)) hadChannelBlock = true;
                if (string.Equals(key, "gcd", StringComparison.Ordinal)) hadGcd = true;
                if (IsRemovedActiveRootKey(key)) { hadModeOrTrigger = true; continue; }
                result.Root.Items.Add(new KeyValuePair<string, ForgeJsonValue>(key, source.Members[i].Value));
            }
            if (hadModeOrTrigger) change.Mark(ForgeMigrationCategories.RemovedActiveModeTrigger);
            if (hadGcd)
            {
                result.Root.Remove("gcd");
                change.Mark(ForgeMigrationCategories.RemovedGcd);
            }
            if (hadChannelBlock)
            {
                result.Root.Remove("channel");
                change.Mark(ForgeMigrationCategories.RemovedChannelBlock);
                change.Note("W22 全缺省 channel 块删除（10 条）");
            }

            // ---- 处决窗口 finisher_window → damage 块属性 execute/hp_threshold（片 4a-1R · 尘裁决二）----
            // 尘：「处决是伤害的条件效果修饰，不该新写一个块叫处决块」⇒ 不设独立 execute 块，三件套挂 damage 块：
            //   ① execute=1（即死开关）；② hp_threshold（处决线）；③ scale := multiplier（处决倍率披 scale 外衣，
            //   适配器出料钉 "1" 中性还原位级等价，A1 乙案）。
            // 3 条 enabled（W05_A02a/b/W06_A07a）**逐行保值**（W06_A07a hp 0.15 / mult 3.0，禁归一到 meta 默认）；
            // 76 条空块 {} 无损删除；trigger=low_hp/cost 为固定项不入块（cost 过渡由适配器合成 15，B14）。
            ForgeJsonValue finisherNode = source.Member("finisher_window");
            bool finisherExecute = false;
            double finisherHp = SkillFinisherRules.DefaultHpThreshold;
            double finisherMultiplier = 1;
            if (finisherNode != null && finisherNode.Kind == ForgeJsonValue.ValueKind.Object)
            {
                result.Root.Remove("finisher_window");
                if (finisherNode.BoolOr("enabled", false))
                {
                    if (!finisherNode.BoolOr("execute", false))
                    {
                        error = "定义 `" + skillId + "` 的 finisher_window.enabled=true 但 execute!=true（处决块只能表达即死型）";
                        return false;
                    }
                    string finisherTrigger = finisherNode.StringOr("trigger", "low_hp");
                    if (!string.Equals(finisherTrigger, "low_hp", StringComparison.Ordinal))
                    {
                        error = "定义 `" + skillId + "` 的 finisher_window.trigger=" + finisherTrigger
                                + " 不被处决块受理（工坊固定 low_hp，C20）";
                        return false;
                    }
                    finisherHp = finisherNode.NumberOr("hp_threshold", SkillFinisherRules.DefaultHpThreshold);
                    finisherMultiplier = finisherNode.NumberOr("multiplier", 1);
                    if (finisherHp <= 0 || finisherHp > SkillFinisherRules.DefaultHpThreshold)
                    {
                        error = "定义 `" + skillId + "` 的 finisher_window.hp_threshold="
                                + ForgeJsonValue.FormatNumber(finisherHp) + " 超出处决块受理区间 (0,0.3]";
                        return false;
                    }
                    if (finisherMultiplier < SkillFinisherRules.MultiplierMin || finisherMultiplier > SkillFinisherRules.MultiplierMax)
                    {
                        error = "定义 `" + skillId + "` 的 finisher_window.multiplier="
                                + ForgeJsonValue.FormatNumber(finisherMultiplier) + " 超出处决块受理区间 [0.5,3.0]";
                        return false;
                    }
                    finisherExecute = true;
                    change.Mark(ForgeMigrationCategories.FinisherToExecute);
                    change.Note("finisher_window → damage 块属性{execute=1,hp_threshold=" + ForgeJsonValue.FormatNumber(finisherHp)
                                + ",scale=" + ForgeJsonValue.FormatNumber(finisherMultiplier)
                                + "}（逐行保值；trigger=low_hp/cost 固定项不入块）");
                }
                else
                {
                    change.Mark(ForgeMigrationCategories.RemovedFinisherWindowEmpty);
                }
            }

            // ---- 目标层 ----
            var target = new ForgeTargetLayer();
            string oldTargeting = source.StringOr("targeting", null);
            if (string.IsNullOrEmpty(oldTargeting))
            {
                error = "定义 `" + skillId + "` 缺少 targeting";
                return false;
            }
            ForgeTargeting targetKind;
            if (ForgeModelVocabulary.TryParseTargeting(oldTargeting, out targetKind))
            {
                target.Kind = targetKind;
                // allies_radius 已重定义（下面单独打标），不计入「五种原值不动」
                if (!string.Equals(oldTargeting, "allies_radius", StringComparison.Ordinal))
                {
                    change.Mark(ForgeMigrationCategories.TargetUnchanged);
                }
            }
            else if (ForgeModelVocabulary.IsHiddenTargeting(oldTargeting))
            {
                target.HiddenKindWire = oldTargeting;
                change.Mark(ForgeMigrationCategories.TargetWorldTerrain);
                change.Note("world_terrain 内部值保留（Q13：独特技不开放修改），不进 7 值枚举");
            }
            else
            {
                error = "定义 `" + skillId + "` 的 targeting=" + oldTargeting + " 既不在 7 值闭集，也不是内部保留值";
                return false;
            }
            target.Params = ForgeFieldBag.FromJsonObject(source.Member("target_params"));
            if (string.Equals(oldTargeting, "allies_radius", StringComparison.Ordinal))
            {
                // §2.1：allies_radius 语义重定义 ⇒ enemy_circle_self + creature_filter=friendly
                target.Kind = ForgeTargeting.EnemyCircleSelf;
                target.Params.SetString("creature_filter", "friendly");
                change.Mark(ForgeMigrationCategories.TargetAlliesRadius);
                change.Note("allies_radius → enemy_circle_self + creature_filter=friendly（语义重定义）");
            }
            result.Target = target;

            // ---- 触发/投送层：按旧 delivery 分流 ----
            string oldDelivery = source.StringOr("delivery", null);
            if (string.IsNullOrEmpty(oldDelivery))
            {
                error = "定义 `" + skillId + "` 缺少 delivery";
                return false;
            }

            var trigger = new ForgeTriggerLayer();
            var delivery = new ForgeDeliveryLayer();
            var effects = ForgeEffectBlock.FromJsonArray(source.Member("payloads"));
            ForgeJsonValue empowerNode = source.Member("empower");
            ForgeJsonValue deliveryParams = source.Member("delivery_params");
            ForgeJsonValue toggleNode = source.Member("toggle");

            bool isTrap = false;

            if (string.Equals(oldDelivery, "instant", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.Instant;
                delivery.Kind = ForgeDelivery.Instant;
                change.Mark(ForgeMigrationCategories.TriggerInstant);
            }
            else if (string.Equals(oldDelivery, "empower", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.Empower;
                delivery.Kind = ForgeDelivery.Instant;
                if (!ApplyEmpower(empowerNode, skillId, trigger, delivery, effects, change, out error)) return false;
            }
            else if (string.Equals(oldDelivery, "channel_hold", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.ChannelHold;
                delivery.Kind = ForgeDelivery.Instant;
                if (!ApplyChannelHold(source, deliveryParams, skillId, trigger, result, change, out error)) return false;
            }
            else if (IsFlagOnNode(deliveryParams, SkillChannelCarrierRules.ChannelHoldParamKey))
            {
                // 模块组装化批 B2：引导载体 = 触发层（与片 B6-a 受击同构）。
                // v3 线：`delivery` = 作者载体 + `delivery_params.channel_hold="1"` + duration/lock_move 共享键。
                // 这里把它拆回五层模型的 trigger.kind=ChannelHold + delivery.kind=作者载体。
                // 只开 instant / projectile 两个载体（zone / chain 在引导里没有逐 tick 派发语义，语法层已拒）；
                // 其余值显式拒收，禁静默回落（回落就是“作者选了载体、出料变成另一个形态”）。
                trigger.Kind = ForgeTrigger.ChannelHold;
                if (string.Equals(oldDelivery, "projectile", StringComparison.Ordinal))
                {
                    delivery.Kind = ForgeDelivery.Projectile;
                    if (!ApplyProjectile(deliveryParams, skillId, delivery, change, out error)) return false;
                }
                else if (string.Equals(oldDelivery, "instant", StringComparison.Ordinal))
                {
                    // 容错面：手写/旧工具产出的 `instant + channel_hold=1` 按无载体引导受理（与 legacy 同义）。
                    delivery.Kind = ForgeDelivery.Instant;
                }
                else
                {
                    error = "定义 `" + skillId + "` 的引导标记（channel_hold=1）暂只支持 "
                            + SkillChannelCarrierRules.SupportedCarrierWireList + " 载体（delivery=" + oldDelivery + "）";
                    return false;
                }
                if (!ApplyChannelHold(source, deliveryParams, skillId, trigger, result, change, out error)) return false;
            }
            else if (string.Equals(oldDelivery, "reactive_window", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.ReactiveWindow;
                delivery.Kind = ForgeDelivery.Instant;
                if (!ApplyReactiveWindow(deliveryParams, trigger, effects, change, out error)) return false;
                // 片 B6-a（乙案 §15）：反击由固定值改成「随技能强度缩放」的 damage 块（W18 两行载荷不动）
                if (!ApplyReactiveCounterFold(skillId, deliveryParams, effects, result.Root, change, out error)) return false;
            }
            else if (string.Equals(oldDelivery, "dash_move", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.Instant;
                delivery.Kind = ForgeDelivery.Instant;
                if (!ApplyDash(deliveryParams, skillId, effects, change, out error)) return false;
            }
            else if (string.Equals(oldDelivery, "persistent_zone", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.Instant;
                delivery.Kind = ForgeDelivery.PersistentZone;
                if (!ApplyZone(deliveryParams, target, skillId, delivery, effects, change, out isTrap, out error)) return false;
            }
            else if (string.Equals(oldDelivery, "projectile", StringComparison.Ordinal))
            {
                trigger.Kind = ForgeTrigger.Instant;
                delivery.Kind = ForgeDelivery.Projectile;
                if (!ApplyProjectile(deliveryParams, skillId, delivery, change, out error)) return false;
            }
            else
            {
                error = "定义 `" + skillId + "` 的 delivery=" + oldDelivery + " 不受理（枚举已删除：multi_hit/swing_launch/none）";
                return false;
            }

            // ---- toggle 分流（Q12 拍板；52 条真配置）----
            if (toggleNode != null && toggleNode.Kind == ForgeJsonValue.ValueKind.Object
                && toggleNode.BoolOr("enabled", false))
            {
                if (!ApplyToggle(skillId, oldDelivery, toggleNode, deliveryParams, trigger, delivery, result, change, out error)) return false;
            }

            // 投送最终形态计数（toggle 分流之后才落定；projectile 的两个来源各自打标，不在此重复计）
            if (delivery.Kind == ForgeDelivery.Instant) change.Mark(ForgeMigrationCategories.DeliveryInstant);
            else if (delivery.Kind == ForgeDelivery.PersistentZone) change.Mark(ForgeMigrationCategories.DeliveryZone);

            // ---- 效果层：逐块清理（dot interval / refresh）与区块级 timing ----
            bool zoneDelivery = delivery.Kind == ForgeDelivery.PersistentZone;
            // 片 4a-1（A6 / A6-R）：本行是「instant+toggle 41 条」迁移行（→ zone）时，非 damage/heal ON 块
            // 必须**显式写键** timing="on_cast"（Node.SetString 绕开 SetTiming 的默认删键）；
            // 缺省契约（未声明 timing ⇒ 旧行为每跳全量）只留给原 zone 行与宿主合成域。
            bool toggleMigratedZone = zoneDelivery
                && string.Equals(oldDelivery, "instant", StringComparison.Ordinal)
                && toggleNode != null && toggleNode.Kind == ForgeJsonValue.ValueKind.Object
                && toggleNode.BoolOr("enabled", false);
            bool wroteExplicitOnCast = false;
            for (int i = 0; i < effects.Count; i++)
            {
                ForgeEffectBlock block = effects[i];
                ForgeJsonValue prms = block.Params;
                if (prms != null && prms.Kind == ForgeJsonValue.ValueKind.Object)
                {
                    if (string.Equals(block.Kind, "dot", StringComparison.Ordinal) && prms.Has("interval"))
                    {
                        prms.Remove("interval");
                        change.Mark(ForgeMigrationCategories.RemovedDotInterval);
                    }
                    if (prms.Has("refresh"))
                    {
                        prms.Remove("refresh");
                        change.Mark(ForgeMigrationCategories.RemovedRefresh);
                        change.Note("refresh 键删除（设计固定叠加，规格 §2.8 E9 实为 2 条）");
                    }
                    if (string.Equals(skillId, KnockbackFixRow, StringComparison.Ordinal)
                        && string.Equals(block.Kind, "damage", StringComparison.Ordinal)
                        && prms.Has("knockback"))
                    {
                        double knockback = prms.NumberOr("knockback", 0);
                        prms.SetString("knockback", ForgeJsonValue.FormatNumber(KnockbackFixValue));
                        change.Mark(ForgeMigrationCategories.FixW15A02aKnockback);
                        change.Note("重击 knockback " + ForgeJsonValue.FormatNumber(knockback) + " → "
                                    + ForgeJsonValue.FormatNumber(KnockbackFixValue) + "（官方修正，尘裁决）");
                    }
                    // 片 4a-1（Q15）：dot 统一读 scale —— 毒刃 apply_debuff{stat=dot, value 6} 折算为 scale 0.5
                    if (string.Equals(skillId, DotFoldRow, StringComparison.Ordinal)
                        && string.Equals(block.Kind, "apply_debuff", StringComparison.Ordinal)
                        && string.Equals(prms.StringOr("stat", ""), "dot", StringComparison.Ordinal)
                        && prms.Has("value"))
                    {
                        double oldValue = prms.NumberOr("value", 0);
                        prms.Remove("value");
                        prms.SetString("scale", ForgeJsonValue.FormatNumber(DotFoldScale));
                        change.Mark(ForgeMigrationCategories.FixW06A03aDotScale);
                        change.Note("毒刃 dot 块 value=" + ForgeJsonValue.FormatNumber(oldValue) + " → scale="
                                    + ForgeJsonValue.FormatNumber(DotFoldScale) + "（Q15 折算，平衡交积分批）");
                    }
                }

                if (!zoneDelivery) continue;
                bool damageOrHeal = string.Equals(block.Kind, "damage", StringComparison.Ordinal)
                                    || string.Equals(block.Kind, "heal_resource", StringComparison.Ordinal);
                if (isTrap)
                {
                    // trap 行（W07_A07a）全块显式 on_cast：A6-R 修正后报告/产物一致（C-new-1）
                    block.SetTimingExplicit(ForgeModelDefaults.EffectTiming);
                    wroteExplicitOnCast = true;
                    if (damageOrHeal) change.Mark(ForgeMigrationCategories.EffectTimingTrapOnce);
                }
                else if (damageOrHeal)
                {
                    block.SetTiming("per_tick");
                    change.Mark(ForgeMigrationCategories.EffectTimingPerTick);
                }
                else if (toggleMigratedZone)
                {
                    // 49 个非 damage/heal ON 块（40 行）：防 buff 每跳续杯 / flag 每跳重放
                    block.SetTimingExplicit(ForgeModelDefaults.EffectTiming);
                    wroteExplicitOnCast = true;
                }
            }
            if (wroteExplicitOnCast && !isTrap) change.Mark(ForgeMigrationCategories.EffectTimingOnCast);

            // 片 4a-1R（尘裁决二 / B2）：处决 = damage 块属性 —— 在**效果与时机循环之后**落盘，避免被
            // zone 时机分派（damage ⇒ per_tick）误标：宿主 damage 块**并入现有块**（W05_A02b / W06_A07a，
            // scale := multiplier 覆盖 1→2/3），无 damage 块则**新建 marker 块**（W05_A02a：scale 2 / hp 0.3 /
            // type slash / timing 显式 on_cast，B7）。
            if (finisherExecute)
            {
                ForgeEffectBlock damageBlock = null;
                for (int i = 0; i < effects.Count; i++)
                {
                    if (!string.Equals(effects[i].Kind, "damage", StringComparison.Ordinal)) continue;
                    damageBlock = effects[i];
                    break;
                }
                if (damageBlock != null)
                {
                    double oldScale = damageBlock.Params == null ? 1 : damageBlock.Params.NumberOr("scale", 1);
                    change.Note("damage.scale " + ForgeJsonValue.FormatNumber(oldScale) + " → "
                                + ForgeJsonValue.FormatNumber(finisherMultiplier) + "（承载处决倍率，适配器出料钉 1 中性）");
                }
                else
                {
                    var markerNode = ForgeJsonValue.NewObject();
                    markerNode.SetString("kind", "damage");
                    var markerParams = ForgeJsonValue.NewObject();
                    markerParams.SetString("type", "slash");
                    markerParams.SortMembers();
                    markerNode.Set("params", markerParams);
                    // B7：marker 块时机**显式写键** on_cast（不走 SetTiming 的默认删键；非 damage/heal 缺省契约不适用）
                    markerNode.SetString("timing", ForgeModelDefaults.EffectTiming);
                    markerNode.SortMembers();
                    damageBlock = new ForgeEffectBlock(markerNode);
                    effects.Add(damageBlock);
                    change.Note("新建 damage marker 块（原地无伤害块：targeting=self + timing=on_cast ⇒ 施放期不结算）承载处决属性");
                }
                damageBlock.SetParamString("execute", "1");
                damageBlock.SetParamString("hp_threshold", ForgeJsonValue.FormatNumber(finisherHp));
                damageBlock.SetParamString("scale", ForgeJsonValue.FormatNumber(finisherMultiplier));
            }

            result.Trigger = trigger;
            result.Delivery = delivery;
            result.Effects = effects;
            def = result;
            return true;
        }

        // ---- empower（含 Q12 窗口与 launch_projectile 4 条） ----

        private static bool ApplyEmpower(
            ForgeJsonValue empowerNode,
            string skillId,
            ForgeTriggerLayer trigger,
            ForgeDeliveryLayer delivery,
            List<ForgeEffectBlock> effects,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            change.Mark(ForgeMigrationCategories.TriggerEmpower);

            string windowType = ForgeModelDefaults.TriggerWindowType;
            double windowTime = 0;
            double windowCount = 0;

            if (empowerNode != null && empowerNode.Kind == ForgeJsonValue.ValueKind.Object && empowerNode.Count > 0)
            {
                windowType = empowerNode.StringOr("window_type", ForgeModelDefaults.TriggerWindowType);
                windowTime = empowerNode.NumberOr("window_time", 0);
                windowCount = empowerNode.NumberOr("window_count", 0);

                trigger.Params.SetNumberIfNotDefault("hit_radius", empowerNode.NumberOr("hit_radius", ForgeModelDefaults.TriggerHitRadius), ForgeModelDefaults.TriggerHitRadius);
                trigger.Params.SetNumberIfNotDefault("bounce_count", empowerNode.NumberOr("bounce_count", ForgeModelDefaults.TriggerBounceCount), ForgeModelDefaults.TriggerBounceCount);
                trigger.Params.SetNumberIfNotDefault("bounce_radius", empowerNode.NumberOr("bounce_radius", ForgeModelDefaults.TriggerBounceRadius), ForgeModelDefaults.TriggerBounceRadius);
                trigger.Params.SetNumberIfNotDefault("terrain_mult", empowerNode.NumberOr("terrain_mult", ForgeModelDefaults.TriggerTerrainMult), ForgeModelDefaults.TriggerTerrainMult);
                trigger.Params.SetNumberIfNotDefault("homing", empowerNode.NumberOr("homing", ForgeModelDefaults.TriggerHoming), ForgeModelDefaults.TriggerHoming);
                // S5b（2026-12-17）：empower.trigger_point → 五层 trigger.trigger_point（稀疏写：on_hit 缺省不写键）。
                string triggerPoint = empowerNode.StringOr(SkillSwingTriggerRules.TriggerPointKey, "");
                if (!string.IsNullOrEmpty(triggerPoint) && !SkillSwingTriggerRules.IsKnownTriggerPoint(triggerPoint))
                {
                    error = "定义 `" + skillId + "` 的 empower.trigger_point=" + triggerPoint + " 不合法（只认 on_hit / on_swing_end）";
                    return false;
                }
                if (string.Equals(SkillSwingTriggerRules.NormalizeTriggerPoint(triggerPoint), SkillSwingTriggerRules.TriggerPointOnSwingEnd, StringComparison.Ordinal))
                    trigger.Params.SetString(SkillSwingTriggerRules.TriggerPointKey, SkillSwingTriggerRules.TriggerPointOnSwingEnd);

                if (empowerNode.Has("repeat"))
                {
                    change.Mark(ForgeMigrationCategories.RemovedRepeat);
                }

                ForgeJsonValue attackPayload = empowerNode.Member("attack_payload");
                if (attackPayload != null && attackPayload.Kind == ForgeJsonValue.ValueKind.Object)
                {
                    string payloadKind = attackPayload.StringOr("kind", "");
                    if (string.Equals(payloadKind, "launch_projectile", StringComparison.Ordinal))
                    {
                        if (!ApplyLaunch(attackPayload, skillId, delivery, effects, change, out error)) return false;
                    }
                    else
                    {
                        effects.Add(new ForgeEffectBlock(attackPayload.Clone()));
                    }
                }
            }

            // ---- 窗口模式 ----
            if (string.Equals(windowType, "either", StringComparison.Ordinal))
            {
                // Q12 已拍：断筋两族按时间 20 秒；闷响/破盾/贯穿/缴械按次数 20 次；名单外必须停手
                if (Contains(s_windowTimeRows, skillId))
                {
                    trigger.Params.SetString("window_type", "time");
                    trigger.Params.SetNumber("window_time", Q12WindowValue);
                    change.Mark(ForgeMigrationCategories.ToggleToWindowTime);
                    change.Note("Q12：either → window_type=time / window_time=20（姿态扣魂行为消失，片 4 兑现）");
                }
                else if (Contains(s_windowCountRows, skillId))
                {
                    trigger.Params.SetString("window_type", "count");
                    trigger.Params.SetNumber("window_count", Q12WindowValue);
                    change.Mark(ForgeMigrationCategories.ToggleToWindowCount);
                    change.Note("Q12：either → window_type=count / window_count=20（姿态扣魂行为消失，片 4 兑现）");
                }
                else
                {
                    error = "定义 `" + skillId + "` 的 empower.window_type=either 不在 Q12 已拍名单内（8 条）";
                    return false;
                }
            }
            else if (string.Equals(windowType, "count", StringComparison.Ordinal))
            {
                trigger.Params.SetString("window_type", "count");
                trigger.Params.SetNumberIfNotDefault("window_count", windowCount, ForgeModelDefaults.TriggerWindowCount);
            }
            else if (string.Equals(windowType, "time", StringComparison.Ordinal))
            {
                // time 是缺省 ⇒ 省键；窗口时长按稀疏写
                trigger.Params.SetNumberIfNotDefault("window_time", windowTime, ForgeModelDefaults.TriggerWindowTime);
            }
            else
            {
                error = "定义 `" + skillId + "` 的 empower.window_type=" + windowType + " 未定义";
                return false;
            }

            return true;
        }

        // ---- launch_projectile 4 条：投送改 projectile + 伤害块（§2.6） ----

        private static bool ApplyLaunch(
            ForgeJsonValue attackPayload,
            string skillId,
            ForgeDeliveryLayer delivery,
            List<ForgeEffectBlock> effects,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            delivery.Kind = ForgeDelivery.Projectile;
            change.Mark(ForgeMigrationCategories.DeliveryLaunch);

            ForgeJsonValue prms = attackPayload.Member("params");
            string damageType = prms == null ? "slash" : prms.StringOr("type", "slash");
            double scale = prms == null ? 1 : prms.NumberOr("scale", 1);

            // 老缺省显式补齐（E11；SkillLaunchProjectileRules:22-23）：pierce=1 / hit_radius=1.2 / speed=20。
            // 新 projectile 缺省 pierce=0 / hit 1.3 会丢贯穿并让判定漂移，所以这里必须**写出来**。
            delivery.Projectile.SetBool("pierce", true);
            delivery.Projectile.SetNumber("hit_radius", 1.2);
            delivery.Projectile.SetNumber("speed", 20);

            ForgeJsonValue block = ForgeJsonValue.NewObject();
            block.SetString("kind", "damage");
            var blockParams = ForgeJsonValue.NewObject();
            blockParams.SetString("scale", ForgeJsonValue.FormatNumber(scale));
            blockParams.SetString("type", damageType);
            block.SortMembers();
            blockParams.SortMembers();
            block.Set("params", blockParams);
            effects.Add(new ForgeEffectBlock(block));

            change.Note("launch_projectile → trigger=empower + delivery=projectile + damage{scale 1, slash}；"
                        + "补老缺省 pierce=1/hit_radius=1.2/speed=20；飞行距离（老缺省 12 米）片 4 裁决承载");
            return true;
        }

        // ---- channel_hold 2 条（§2.2） ----

        /// <summary>
        /// 模块组装化批 B2：从投送参数节点读一个 **flag 族**键是否开着（只认字面 "1"）。
        /// <para>为何不转成字典：本层手里只有 <see cref="ForgeJsonValue"/>（v3 原文节点），逐键转字典会造一份
        /// 临时集合且口径与 <see cref="SkillParamRules.ReadsFlagToken"/> 可能分叉；这里只答「是不是字面 1」。
        /// 语法层与运行期已各自把关值域，本处只肖定编码形式。</para>
        /// </summary>
        private static bool IsFlagOnNode(ForgeJsonValue node, string key)
        {
            if (node == null || node.Kind != ForgeJsonValue.ValueKind.Object) return false;
            string raw = node.StringOr(key, null);
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        private static bool ApplyChannelHold(
            ForgeJsonValue source,
            ForgeJsonValue deliveryParams,
            string skillId,
            ForgeTriggerLayer trigger,
            ForgeSkillDefinition def,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            change.Mark(ForgeMigrationCategories.TriggerChannelHold);

            double duration = 0;
            double lockMove = 1;
            if (deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object)
            {
                duration = deliveryParams.NumberOr("duration", 0);
                lockMove = deliveryParams.NumberOr("lock_move", 1);
                // 退役批·R2b：原 `inverse_target_scale` 退役支（片 4a-1 / Q19 乙）已随**数据键面退役**一起删除——
                // R1b 源改写后全库零行带该键，分支恒不命中（纯死代码）；键面零残留由
                // ForgeSkillMigratorTests.M10 的「源 + 产物双侧零残留」锁 + LegacyRetireR1bDataLocksTests 数据锁承担。
            }
            trigger.Params.SetNumberIfNotDefault("duration", duration, ForgeModelDefaults.TriggerDuration);
            trigger.Params.SetStringIfNotDefault("move_policy", lockMove == 0 ? "free" : "locked", ForgeModelDefaults.TriggerMovePolicy);

            double drain = source.NumberOr("spirit_drain_per_sec", 0);
            if (drain > 0)
            {
                // E5：映射进触发层（不是保留），根键删除
                trigger.Params.SetNumber("drain_per_sec", drain);
                trigger.Params.SetStringIfNotDefault("drain_resource", "spirit", ForgeModelDefaults.TriggerDrainResource);
                def.Root.Remove("spirit_drain_per_sec");
                change.Note("spirit_drain_per_sec=" + ForgeJsonValue.FormatNumber(drain) + " 映射到 trigger.drain_per_sec");
            }
            return true;
        }

        // ---- reactive_window 4 条（§2.2） ----

        private static bool ApplyReactiveWindow(
            ForgeJsonValue deliveryParams,
            ForgeTriggerLayer trigger,
            List<ForgeEffectBlock> effects,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            change.Mark(ForgeMigrationCategories.TriggerReactiveWindow);

            double window = ForgeModelDefaults.TriggerWindow;
            double charges = ForgeModelDefaults.TriggerCharges;
            double blockStun = 0;
            if (deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object)
            {
                window = deliveryParams.NumberOr("window", ForgeModelDefaults.TriggerWindow);
                charges = deliveryParams.NumberOr("charges", ForgeModelDefaults.TriggerCharges);
                blockStun = deliveryParams.NumberOr(SkillReactiveRules.BlockStunKey, 0);
            }
            trigger.Params.SetString("hit_timing", "on_block");
            trigger.Params.SetNumberIfNotDefault("window", window, ForgeModelDefaults.TriggerWindow);
            trigger.Params.SetNumberIfNotDefault("charges", charges, ForgeModelDefaults.TriggerCharges);

            if (blockStun > 0)
            {
                ForgeJsonValue block = ForgeJsonValue.NewObject();
                block.SetString("kind", "apply_debuff");
                var prms = ForgeJsonValue.NewObject();
                prms.SetString("stat", "stun");
                prms.SetString("duration", ForgeJsonValue.FormatNumber(blockStun));
                prms.SortMembers();
                block.Set("params", prms);
                block.SortMembers();
                effects.Add(new ForgeEffectBlock(block));
                change.Note(SkillReactiveRules.BlockStunKey + " " + ForgeJsonValue.FormatNumber(blockStun) + " → 新增 apply_debuff{stun} 块");
            }
            change.Note("reactive_window → trigger.reactive_window(hit_timing=on_block)");
            return true;
        }

        // ---- 片 B6-a（乙案）：受击反击折算 counter_attack → damage（§15 定稿，确定性产出 g1） ----

        /// <summary>
        /// 折算倍率 D（§15 定稿）= **2.88** = W18_A01a 净反击倍率（3.84 × 0.75 盾系流派系数）：
        /// W01/W19 同流派 1.00 ⇒ 与已定档盾反反击等值（Lv99/9 环/150 万年 power250.2×2.88=720.6）。
        /// 库内 260 条非零 dmg_scale 中位 2.88（普通强度一击）；旧 120 在 Lv30~33/第 3 环自然落点 113~135。
        /// </summary>
        private const double ReactiveCounterDamageScale = 2.88;

        /// <summary>W19_A06a 的手写文案前缀（「双手·」；W01_A06a 无前缀）——两行是同一套数值的孪生副本。</summary>
        private const string ReactiveCounterRowW19 = "W19_A06a";

        /// <summary>
        /// 反击折叠（片 B6-a / 尘拍 §15）：
        ///   ① 删 `apply_buff{stat:counter_attack}` 块（ApplyReactiveWindow 取首命中即 break，留着只会短路 damage 块；
        ///      该块本就被 skipDirectDamageForReactive 跳过，删除零损失）；
        ///   ② 加 `damage{scale:"1",type:"slash"}`（剑族惯例；类型修对归 B6-b 投送落点）；
        ///   ③ `dmg_scale` 0 → 2.88（走 ComputeSkillDamage 吃环系数/年份/精调，随强度缩放）；
        ///   ④ 文案确定性产出：desc_auto → false + 手写随强度缩放口径（W19 原手写文案里的「不变」已不成立）。
        /// W18 两行无 counter_attack 块 ⇒ 直接返回（载荷一字不动）。
        /// </summary>
        private static bool ApplyReactiveCounterFold(
            string skillId,
            ForgeJsonValue deliveryParams,
            List<ForgeEffectBlock> effects,
            ForgeFieldBag root,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            ForgeEffectBlock counterBlock = null;
            for (int i = 0; i < effects.Count; i++)
            {
                ForgeEffectBlock block = effects[i];
                if (!string.Equals(block.Kind, "apply_buff", StringComparison.Ordinal)) continue;
                ForgeJsonValue prms = block.Params;
                if (prms == null) continue;
                if (!string.Equals(prms.StringOr("stat", ""), "counter_attack", StringComparison.Ordinal)) continue;
                counterBlock = block;
                break;
            }
            if (counterBlock == null) return true;

            double oldValue = counterBlock.Params.NumberOr("value", 0);
            double oldDuration = counterBlock.Params.NumberOr("duration", 0);
            effects.Remove(counterBlock);

            // 新建 damage 块（与 finisher marker 块同一个「new object + SortMembers」口径，禁手搓 JSON 文本）
            var damageNode = ForgeJsonValue.NewObject();
            damageNode.SetString("kind", "damage");
            var damageParams = ForgeJsonValue.NewObject();
            damageParams.SetString("scale", "1");
            damageParams.SetString("type", "slash");
            damageParams.SortMembers();
            damageNode.Set("params", damageParams);
            damageNode.SortMembers();
            effects.Add(new ForgeEffectBlock(damageNode));

            root.SetNumber("dmg_scale", ReactiveCounterDamageScale);
            root.SetBool("desc_auto", false);

            double window = deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object
                ? deliveryParams.NumberOr("window", ForgeModelDefaults.TriggerWindow)
                : ForgeModelDefaults.TriggerWindow;
            string prefix = string.Equals(skillId, ReactiveCounterRowW19, StringComparison.Ordinal) ? "双手·" : "";
            root.SetString("display_desc", prefix + ForgeJsonValue.FormatNumber(window)
                + " 秒内下一次格挡视为弹反；成功格挡后追加一次反击伤害，随魂师等级/魂环/年份/精调缩放（斩击，单体命中攻击者）。");

            change.Mark(ForgeMigrationCategories.ReactiveCounterToDamage);
            change.Note("apply_buff{counter_attack," + ForgeJsonValue.FormatNumber(oldValue)
                        + "," + ForgeJsonValue.FormatNumber(oldDuration) + "} → damage{scale:1,type:slash} + dmg_scale="
                        + ForgeJsonValue.FormatNumber(ReactiveCounterDamageScale)
                        + "（尘拍：随技能强度缩放；净分 10×D−成本 = 15.3 < 阈值 30）");
            change.Note("desc_auto → false（手写反击文案：反击伤害随魂师等级/魂环/年份/精调缩放，斩击）");
            return true;
        }

        // ---- dash_move 17 条（§2.4） ----

        private static bool ApplyDash(
            ForgeJsonValue deliveryParams,
            string skillId,
            List<ForgeEffectBlock> effects,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            change.Mark(ForgeMigrationCategories.DeliveryDashBlock);

            double distance = ForgeModelDefaults.DashDistance;
            string distanceMode = null;
            string destinationMode = null;
            string specialForm = "";
            double speed = -1;
            if (deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object)
            {
                distance = deliveryParams.NumberOr("distance", ForgeModelDefaults.DashDistance);
                distanceMode = deliveryParams.StringOr("distance_mode", null);
                destinationMode = deliveryParams.StringOr("destination_mode", null);
                specialForm = deliveryParams.StringOr("mode", "");
                if (deliveryParams.Has("speed")) speed = deliveryParams.NumberOr("speed", 0);
            }
            ForgeJsonValue block = ForgeJsonValue.NewObject();
            block.SetString("kind", "dash");
            var prms = ForgeJsonValue.NewObject();
            prms.SetNumber("distance", distance);
            if (speed >= 0)
            {
                // 有 speed ⇒ 逐步冲刺（mode 缺省 step 省键）；速度按稀疏写
                prms.SetNumberIfNotDefault("speed", speed, ForgeModelDefaults.DashSpeed);
            }
            else
            {
                prms.SetString("mode", "instant");
            }
            // R3 定锚：distance_mode 缺 6 条显式写 fixed（现役缺省 Fixed；禁依赖新默认 aim_point）
            prms.SetString("distance_mode", string.IsNullOrEmpty(distanceMode) ? "fixed" : distanceMode);
            if (!string.IsNullOrEmpty(destinationMode))
            {
                prms.SetStringIfNotDefault("destination_mode", destinationMode, ForgeModelDefaults.DashDestinationMode);
            }
            if (!string.IsNullOrEmpty(specialForm))
            {
                // 旧 mode（特殊形态）→ 新 form（新 mode 语义全新，禁旧值直搬）
                prms.SetStringIfNotDefault("form", specialForm, ForgeModelDefaults.DashForm);
                change.Note("旧 delivery_params.mode=" + specialForm + " → effect.dash.form");
            }
            prms.SortMembers();
            block.Set("params", prms);
            block.SortMembers();
            // 顺序语义：dash 块在前，原 payloads 原样在后
            effects.Insert(0, new ForgeEffectBlock(block));
            return true;
        }

        // ---- persistent_zone 16 条（§2.5） ----

        private static bool ApplyZone(
            ForgeJsonValue deliveryParams,
            ForgeTargetLayer target,
            string skillId,
            ForgeDeliveryLayer delivery,
            List<ForgeEffectBlock> effects,
            ForgeMigrationChange change,
            out bool isTrap,
            out string error)
        {
            error = null;
            isTrap = false;
            change.Mark(ForgeMigrationCategories.DeliveryZone);

            double duration = ForgeModelDefaults.ZoneDuration;
            double tick = ForgeModelDefaults.ZoneTickInterval;
            double radius = -1;
            double drainPerSec = 0;
            bool followCaster = false;
            if (deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object)
            {
                duration = deliveryParams.NumberOr("duration", ForgeModelDefaults.ZoneDuration);
                tick = deliveryParams.NumberOr("tick_interval", ForgeModelDefaults.ZoneTickInterval);
                if (deliveryParams.Has("radius")) radius = deliveryParams.NumberOr("radius", 0);
                drainPerSec = deliveryParams.NumberOr("drain_per_sec", 0);
                followCaster = deliveryParams.NumberOr(ZoneFollowRules.ParamKey, 0) != 0;
                isTrap = string.Equals(deliveryParams.StringOr("trigger_on_enter", "0"), "1", StringComparison.Ordinal);
            }

            delivery.Zone.SetNumber("duration", duration);
            delivery.Zone.SetNumberIfNotDefault("tick_interval", tick, ForgeModelDefaults.ZoneTickInterval);
            if (isTrap)
            {
                delivery.Zone.SetString("trigger_on_enter", "trap");
            }
            if (drainPerSec != 0)
            {
                delivery.Zone.SetNumber("drain_spirit_pct", FoldDrainPct(drainPerSec, "spirit"));
                change.Mark(ForgeMigrationCategories.ToggleDrainFolded);
                change.Note("zone drain_per_sec=" + ForgeJsonValue.FormatNumber(drainPerSec)
                            + " → drain_spirit_pct=" + ForgeJsonValue.FormatNumber(FoldDrainPct(drainPerSec, "spirit")));
            }

            // radius 单归宿 = delivery.zone.radius（双现取 delivery 值；target_params.radius 删除）
            if (radius >= 0 || target.Params.Has("radius"))
            {
                double zoneRadius = radius >= 0 ? radius : target.Params.NumberOr("radius", ForgeModelDefaults.ZoneRadius);
                delivery.Zone.SetNumberIfNotDefault("radius", zoneRadius, ForgeModelDefaults.ZoneRadius);
                target.Params.Remove("radius");
            }
            // 区域跟随恢复批（zone-follow §3）：v3 follow_caster=1 → v4 delivery.zone.follow_caster="1"
            //（不写 "0"：关 = 缺键；v4 成员按字母序排序由 SortMembers 负责）。
            if (followCaster)
            {
                delivery.Zone.SetString(ZoneFollowRules.ParamKey, "1");
                change.Mark(ForgeMigrationCategories.FollowCasterRestored);
                change.Note("follow_caster=1 → delivery.zone.follow_caster=\"1\"（区域跟随恢复：域每帧贴施法者）");
            }
            return true;
        }

        // ---- projectile 14 条造型合并（§2.7） ----

        private static bool ApplyProjectile(
            ForgeJsonValue deliveryParams,
            string skillId,
            ForgeDeliveryLayer delivery,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;
            change.Mark(ForgeMigrationCategories.DeliveryProjectile);

            if (deliveryParams == null || deliveryParams.Kind != ForgeJsonValue.ValueKind.Object)
            {
                error = "定义 `" + skillId + "` 的 delivery=projectile 缺 delivery_params";
                return false;
            }

            ForgeFieldBag bag = delivery.Projectile;
            bag.SetNumberIfNotDefault("speed", deliveryParams.NumberOr("speed", ForgeModelDefaults.ProjectileSpeed), ForgeModelDefaults.ProjectileSpeed);
            bag.SetNumberIfNotDefault("hit_radius", deliveryParams.NumberOr("hit_radius", ForgeModelDefaults.ProjectileHitRadius), ForgeModelDefaults.ProjectileHitRadius);
            bag.SetNumberIfNotDefault("count", deliveryParams.NumberOr("count", ForgeModelDefaults.ProjectileCount), ForgeModelDefaults.ProjectileCount);
            // 模块组装化批 B2：`interval`（引导×投射物的**逐 tick 间隔**）必须搬进 projectile 袋，否则
            // v3 写了 interval=0.5 会在 v4 丢失（运行期回落缺省 0.5 —— 偶合上；但作者写 0.2 就会被静默吃掉）。
            // 缺省 0 = 不写（基库 v3 投影行 projectile 带 interval 的实测 = **0 行** ⇒ 本行对现库产出零字节变化）。
            bag.SetNumberIfNotDefault("interval", deliveryParams.NumberOr("interval", 0), 0);
            bag.SetNumberIfNotDefault("spawn_height", deliveryParams.NumberOr("spawn_height", ForgeModelDefaults.ProjectileSpawnHeight), ForgeModelDefaults.ProjectileSpawnHeight);
            bag.SetNumberIfNotDefault("splash_radius", deliveryParams.NumberOr("splash_radius", ForgeModelDefaults.ProjectileSplashRadius), ForgeModelDefaults.ProjectileSplashRadius);
            if (deliveryParams.BoolOr("fall", false) || deliveryParams.NumberOr("fall", 0) != 0)
            {
                bag.SetBool("fall", true);
            }
            if (deliveryParams.BoolOr("pierce", false) || deliveryParams.NumberOr("pierce", 0) != 0)
            {
                bag.SetBool("pierce", true);
            }

            // 造型：weapon_prefab+weapon_scale → shape/scale；prefab → vanilla（Wire 单源取两目录 WritableOf）
            string shapeKind;
            string shapeWire;
            if (deliveryParams.Has("weapon_prefab"))
            {
                string prefab = deliveryParams.StringOr("weapon_prefab", "");
                if (!TryResolveShape(prefab, true, out shapeKind, out shapeWire))
                {
                    error = "定义 `" + skillId + "` 的 weapon_prefab=" + prefab + " 不在武器造型目录内（禁写出未知造型）";
                    return false;
                }
                bag.SetString("shape_kind", shapeKind);
                bag.SetStringIfNotDefault("shape", shapeWire, ForgeModelDefaults.ProjectileShape);
                bag.SetNumberIfNotDefault("scale", deliveryParams.NumberOr("weapon_scale", ForgeModelDefaults.ProjectileScale), ForgeModelDefaults.ProjectileScale);
            }
            else if (deliveryParams.Has("prefab"))
            {
                string prefab = deliveryParams.StringOr("prefab", "");
                if (!TryResolveShape(prefab, false, out shapeKind, out shapeWire))
                {
                    error = "定义 `" + skillId + "` 的 prefab=" + prefab + " 不在原版投射物造型目录内（禁写出未知造型）";
                    return false;
                }
                bag.SetString("shape_kind", shapeKind);
                bag.SetStringIfNotDefault("shape", shapeWire, ForgeModelDefaults.ProjectileShape);
            }

            // 模块组装化批 B3：引导环绕两键（键序放在 projectile 袋末尾，与 meta 行序一致，
            // 免得以后有人写行时看到「环绕参数跑在最前面」的怪顺序）。
            // 为什么必须搬：不搬则 v3 写了 guide_orbit=1 在 v4 丢掉，面板切一次载体就把作者的环绕视觉静默吃掉。
            // 基库 v3 投影行带 guide_orbit/orbit_facing 的实测 = **0 行** ⇒ 本段对现库产出零字节变化。
            // guide_orbit 是 flag 族（只认字面 "1"）；orbit_facing 是枚举族（缺省 down ⇒ 稀疏省键）。
            if (IsFlagOnNode(deliveryParams, SkillChannelCarrierRules.GuideOrbitParamKey))
            {
                bag.SetBool(SkillChannelCarrierRules.GuideOrbitParamKey, true);
            }
            string facingCanonical;
            bag.SetStringIfNotDefault(SkillChannelCarrierRules.OrbitFacingParamKey,
                SkillChannelCarrierRules.TryParseOrbitFacing(
                    deliveryParams.StringOr(SkillChannelCarrierRules.OrbitFacingParamKey, null), out facingCanonical)
                    ? facingCanonical
                    : ForgeModelDefaults.ProjectileOrbitFacing,
                ForgeModelDefaults.ProjectileOrbitFacing);

            // D22/F10：蓄力齐放标记（flag 族只认字面 "1"；未写不落键 ⇒ 单条投射物行零字节变化）。
            // 不搬则 v3 写了 charge_release=1 在 v4 丢掉，面板存一次就静默退回「逐拍发弹」。
            if (IsFlagOnNode(deliveryParams, SkillChannelCarrierRules.ChargeReleaseParamKey))
            {
                bag.SetBool(SkillChannelCarrierRules.ChargeReleaseParamKey, true);
            }

            // pattern（linear 5 条）删除；spread 缺省 = spread 省略不写（E16）
            if (deliveryParams.Has("pattern"))
            {
                change.Note("pattern=" + deliveryParams.StringOr("pattern", "") + " 删除（散开角自动 (count−1)×12°）");
            }
            return true;
        }

        /// <summary>造型解析：prefab wire → (shape_kind, shape wire)；单源取片 2 两目录，禁手抄名单。</summary>
        private static bool TryResolveShape(string prefabWire, bool weapon, out string shapeKind, out string shapeWire)
        {
            shapeKind = null;
            shapeWire = null;
            string canonical;
            if (weapon)
            {
                if (!SkillVanillaWeaponCatalog.TryNormalize(prefabWire, out canonical)) return false;
                shapeWire = SkillVanillaWeaponCatalog.WritableOf(canonical);
                shapeKind = ForgeShapeCatalog.KindWeapon;
            }
            else
            {
                if (!SkillVanillaProjectileCatalog.TryNormalize(prefabWire, out canonical)) return false;
                shapeWire = SkillVanillaProjectileCatalog.WritableOf(canonical);
                shapeKind = ForgeShapeCatalog.KindVanilla;
            }
            if (string.IsNullOrEmpty(shapeWire)) return false;
            return ShapeCatalogContains(shapeKind, shapeWire);
        }

        private static bool ShapeCatalogContains(string kind, string wire)
        {
            var entries = ForgeShapeCatalog.OfKind(kind);
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Wire, wire, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ---- toggle 52 条分流（Q12 拍板：instant 41 → zone；empower 8 → 窗口；zone 3 → 合并） ----

        private static bool ApplyToggle(
            string skillId,
            string oldDelivery,
            ForgeJsonValue toggleNode,
            ForgeJsonValue deliveryParams,
            ForgeTriggerLayer trigger,
            ForgeDeliveryLayer delivery,
            ForgeSkillDefinition def,
            ForgeMigrationChange change,
            out string error)
        {
            error = null;

            double drainPerSec = toggleNode.NumberOr("drain_per_sec", 0);
            string drainResource = toggleNode.StringOr("drain_resource", ForgeModelDefaults.TriggerDrainResource);
            double maxDuration = toggleNode.NumberOr("max_duration", 0);

            if (toggleNode.Has("min_on") || toggleNode.Has("off_cd_ratio"))
            {
                change.Mark(ForgeMigrationCategories.RemovedToggleRatios);
                change.Note("min_on / off_cd_ratio 删除（Q10b 拍板，行为变化登记）");
            }

            if (string.Equals(oldDelivery, "empower", StringComparison.Ordinal))
            {
                // 8 条：toggle 删除、改两族窗口（窗口值在 ApplyEmpower 的 either 分支落定）
                change.Note("empower+toggle：toggle 块删除，改窗口（Q12）");
                return true;
            }

            double pct = FoldDrainPct(drainPerSec, drainResource);
            string pctKey = DrainPctKey(drainResource);

            if (string.Equals(oldDelivery, "persistent_zone", StringComparison.Ordinal))
            {
                // 3 条：toggle drain/max_duration 与 zone 冲突时 zone duration 优先，drain 折算并入
                if (pct != 0)
                {
                    delivery.Zone.SetNumber(pctKey, pct);
                    change.Mark(ForgeMigrationCategories.ToggleDrainFolded);
                    change.Note("toggle drain " + ForgeJsonValue.FormatNumber(drainPerSec) + "/秒（" + drainResource
                                + "）→ " + pctKey + "=" + ForgeJsonValue.FormatNumber(pct));
                }
                MarkToggleOrigin(delivery, change);
                change.Mark(ForgeMigrationCategories.ToggleMergedIntoZone);
                change.Note("toggle 并入既有 zone（duration 取 zone 值优先，toggle 块删除）");
                return true;
            }

            // 41 条 instant+toggle → 持续区域
            delivery.Kind = ForgeDelivery.PersistentZone;
            change.Mark(ForgeMigrationCategories.ToggleToZone);
            change.Note("instant+toggle → delivery=persistent_zone（duration 取 toggle.max_duration="
                        + ForgeJsonValue.FormatNumber(maxDuration) + "）");
            delivery.Zone.SetNumber("duration", maxDuration);
            if (pct != 0)
            {
                delivery.Zone.SetNumber(pctKey, pct);
                change.Mark(ForgeMigrationCategories.ToggleDrainFolded);
                change.Note("toggle drain " + ForgeJsonValue.FormatNumber(drainPerSec) + "/秒（" + drainResource
                            + "）→ " + pctKey + "=" + ForgeJsonValue.FormatNumber(pct));
            }
            MarkToggleOrigin(delivery, change);

            // 区域半径 / 跟随施法者（v3 写法与 ApplyZone 同键同义）：instant+toggle 行在 v3 也可以写
            // `delivery_params.radius` / `delivery_params.follow_caster` —— 转成 zone 后它们就是
            // `delivery.zone.radius` / `delivery.zone.follow_caster`。内置库实写这两键的 instant+toggle 行
            // 只有 W12_A09a / W16_A08a 两条（其余 instant+toggle 行 delivery_params 均为空 ⇒ 零影响）。
            if (deliveryParams != null && deliveryParams.Kind == ForgeJsonValue.ValueKind.Object)
            {
                if (deliveryParams.Has("radius"))
                {
                    delivery.Zone.SetNumberIfNotDefault("radius", deliveryParams.NumberOr("radius", 0), ForgeModelDefaults.ZoneRadius);
                    change.Note("delivery_params.radius → delivery.zone.radius");
                }
                if (deliveryParams.NumberOr(ZoneFollowRules.ParamKey, 0) != 0)
                {
                    delivery.Zone.SetString(ZoneFollowRules.ParamKey, "1");
                    change.Mark(ForgeMigrationCategories.FollowCasterRestored);
                    change.Note("follow_caster=1 → delivery.zone.follow_caster=\"1\"（区域跟随恢复：域每帧贴施法者）");
                }
            }

            // m9：非 self 3 行的 radius 归宿
            if (string.Equals(skillId, RadiusToZoneRow, StringComparison.Ordinal))
            {
                if (def.Target.Params.Has("radius"))
                {
                    delivery.Zone.SetNumberIfNotDefault("radius", def.Target.Params.NumberOr("radius", ForgeModelDefaults.ZoneRadius), ForgeModelDefaults.ZoneRadius);
                    def.Target.Params.Remove("radius");
                    change.Note("radius 移 delivery.zone.radius（单归宿 E18），range 留 target 层");
                }
            }
            else if (def.Target.IsHidden)
            {
                change.Note("world_terrain 独特技：target_params 整块 verbatim 保留（handler 消费）");
            }
            return true;
        }

        /// <summary>
        /// 片 4a-1（A-new-2 方案 a / B-1）：44 条有 zone 层的 toggle 迁移行写隐藏标记键 toggle_origin="1"
        /// （35 条 Spawn 域 + 9 条钩子行；8 条 empower 行无 zone 层不写 —— 登记无域活性）。
        /// 运行期 Spawn/钩子按此键喂域活性账本（4c-3）；键注册面（DeliveryParamKeys）属 4a-2。
        /// </summary>
        private static void MarkToggleOrigin(ForgeDeliveryLayer delivery, ForgeMigrationChange change)
        {
            delivery.Zone.SetString(ToggleOriginKey, ToggleOriginValue);
            change.Mark(ForgeMigrationCategories.ToggleOriginMarked);
            change.Note("zone 层加隐藏标记键 " + ToggleOriginKey + "=\"" + ToggleOriginValue
                        + "\"（A-new-2 方案 a：运行期域活性账本判别的唯一依据）");
        }

        /// <summary>扣量百分比键（三者独立勾选；缺省 spirit，E20）。</summary>
        private static string DrainPctKey(string resource)
        {
            if (string.Equals(resource, "hp", StringComparison.Ordinal)) return "drain_hp_pct";
            if (string.Equals(resource, "stamina", StringComparison.Ordinal)) return "drain_stamina_pct";
            return "drain_spirit_pct";
        }

        /// <summary>
        /// 每秒扣量 → 百分比（Q10a 甲）：魂按 327.5 满值折算（E19 单源）后四舍五入到 0.1；
        /// hp 行（唯一 W05_A03a）按 Q14 拍板固定 5%/秒。
        /// </summary>
        private static double FoldDrainPct(double perSec, string resource)
        {
            if (perSec <= 0) return 0;
            if (string.Equals(resource, "hp", StringComparison.Ordinal)) return DrainHpPctFixed;
            return Math.Round(perSec / SpiritPoolForPct * 100.0, 1, MidpointRounding.AwayFromZero);
        }

        private static bool IsRemovedActiveRootKey(string key)
        {
            return string.Equals(key, "mode", StringComparison.Ordinal)
                   || string.Equals(key, "trigger", StringComparison.Ordinal)
                   || string.Equals(key, "delivery_params", StringComparison.Ordinal)
                   || string.Equals(key, "toggle", StringComparison.Ordinal)
                   || string.Equals(key, "empower", StringComparison.Ordinal)
                   || string.Equals(key, "channel", StringComparison.Ordinal);
        }

        /// <summary>是否有「抬版本/被动 verbatim」之外的实质改动（决定是否进逐条清单）。</summary>
        private static bool HasSubstantiveChange(ForgeMigrationChange change)
        {
            for (int i = 0; i < change.Categories.Count; i++)
            {
                string category = change.Categories[i];
                if (string.Equals(category, ForgeMigrationCategories.VersionOnly, StringComparison.Ordinal)) continue;
                if (string.Equals(category, ForgeMigrationCategories.PassiveVerbatim, StringComparison.Ordinal)) continue;
                return true;
            }
            return false;
        }

        private static bool Contains(string[] list, string value)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ============================================================================================
        // 校验（校验后提交的「校验」一步；失败 ⇒ 整库回退，不出文本）
        // ============================================================================================

        private static bool ValidateMigrated(ForgeJsonValue node, out string error)
        {
            error = null;

            ForgeSkillDefinition def;
            if (!ForgeSkillDefinition.TryFromJson(node, out def, out error)) return false;
            if (def.DefVersion != TargetDefVersion)
            {
                error = "定义 `" + def.SkillId + "` 的 def_version 不是 " + TargetDefVersion.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (def.IsPassive) return true;

            // 旧键禁回潮（层接管后根层不得再持有）
            // 片 4a-1R：finisher_window 已由 damage 块属性 execute/hp_threshold 取代，根层残留 = 回潮
            string[] forbidden = { "mode", "trigger", "toggle", "empower", "channel", "delivery_params", "finisher_window" };
            for (int i = 0; i < forbidden.Length; i++)
            {
                if (def.Root.Has(forbidden[i]))
                {
                    error = "定义 `" + def.SkillId + "` 根层残留旧键 `" + forbidden[i] + "`";
                    return false;
                }
            }

            // M9②：count 型窗口不得出现 window_count=0（Q12 后库内不限窗口行 == 0）
            if (def.Trigger.Kind == ForgeTrigger.Empower)
            {
                string windowType = def.Trigger.Params.StringOr("window_type", ForgeModelDefaults.TriggerWindowType);
                if (string.Equals(windowType, "count", StringComparison.Ordinal))
                {
                    double count = def.Trigger.Params.NumberOr("window_count", ForgeModelDefaults.TriggerWindowCount);
                    if (count <= 0)
                    {
                        error = "定义 `" + def.SkillId + "` 的 empower 窗口 window_type=count 但 window_count="
                                + ForgeJsonValue.FormatNumber(count) + "（M9：库内不得有不限窗口行）";
                        return false;
                    }
                }
            }

            // 效果块：数量上限 + per_tick 只许 damage/heal_resource + execute 块逐 kind 白名单/必需键
            // （预算延后积分引擎片，B22；本步只做形状与值域的迁移侧硬校验，不碰 SkillDefV3Lint）
            if (def.Effects.Count > MaxEffectBlocks)
            {
                error = "定义 `" + def.SkillId + "` 的效果块 " + def.Effects.Count.ToString(CultureInfo.InvariantCulture)
                        + " 超过上限 " + MaxEffectBlocks.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            for (int i = 0; i < def.Effects.Count; i++)
            {
                ForgeEffectBlock block = def.Effects[i];
                if (!string.Equals(block.Timing, "per_tick", StringComparison.Ordinal)) continue;
                if (def.Delivery.Kind != ForgeDelivery.PersistentZone)
                {
                    error = "定义 `" + def.SkillId + "` 的非区域投送出现 per_tick 效果块";
                    return false;
                }
                if (!string.Equals(block.Kind, "damage", StringComparison.Ordinal)
                    && !string.Equals(block.Kind, "heal_resource", StringComparison.Ordinal))
                {
                    error = "定义 `" + def.SkillId + "` 的 " + block.Kind + " 块不得用 per_tick（防刷新叠层）";
                    return false;
                }
            }

            // 片 4a-1R（尘裁决二 / B8）：**damage.execute 属性形状锁**（旧 execute 块形状锁退役）——
            //   ① execute 块种类禁回潮（kind 闭集 11 值）；
            //   ② execute / hp_threshold 只许挂在 damage 块上；
            //   ③ execute ∈ {0,1}；execute=0 禁带 hp_threshold；
            //   ④ execute=1 ⇒ hp_threshold ∈ (0,0.3]（帽 = SkillFinisherRules.DefaultHpThreshold 单源）
            //      且 scale（= 处决倍率）∈ [0.5,3.0]（SkillFinisherRules.MultiplierMin/Max 单源，B5 写侧守卫）；
            //   ⑤ 至多 1 个 execute=1 damage 块/技（B6：合成窗口是技能级生效，含 empower 攻击载荷，B9）。
            int executeDamageBlocks = 0;
            for (int i = 0; i < def.Effects.Count; i++)
            {
                ForgeEffectBlock block = def.Effects[i];
                if (string.Equals(block.Kind, "execute", StringComparison.Ordinal))
                {
                    error = "定义 `" + def.SkillId + "` 出现 execute 块（处决不设独立块：改挂 damage 块属性 execute=1 + hp_threshold，尘裁决二）";
                    return false;
                }
                ForgeJsonValue prms = block.Params;
                if (prms == null || prms.Kind != ForgeJsonValue.ValueKind.Object) continue;
                bool hasExecute = prms.Has("execute");
                bool hasHp = prms.Has("hp_threshold");
                if (!hasExecute && !hasHp) continue;
                if (!string.Equals(block.Kind, "damage", StringComparison.Ordinal))
                {
                    error = "定义 `" + def.SkillId + "` 的 " + block.Kind + " 块带 execute/hp_threshold（只许挂 damage 块）";
                    return false;
                }
                double executeFlag = prms.NumberOr("execute", 0);
                if (executeFlag != 0 && executeFlag != 1)
                {
                    error = "定义 `" + def.SkillId + "` 的 damage.execute="
                            + ForgeJsonValue.FormatNumber(executeFlag) + "（只接受 0/1）";
                    return false;
                }
                if (executeFlag == 0)
                {
                    if (hasHp)
                    {
                        error = "定义 `" + def.SkillId + "` 的 damage 块 execute=0 却带 hp_threshold（处决线只在 execute=1 时有意义）";
                        return false;
                    }
                    continue;
                }
                executeDamageBlocks++;
                double hpThreshold = prms.NumberOr("hp_threshold", SkillFinisherRules.DefaultHpThreshold);
                if (hpThreshold <= 0 || hpThreshold > SkillFinisherRules.DefaultHpThreshold)
                {
                    error = "定义 `" + def.SkillId + "` 的 damage.hp_threshold="
                            + ForgeJsonValue.FormatNumber(hpThreshold) + " 超出受理区间 (0,"
                            + ForgeJsonValue.FormatNumber(SkillFinisherRules.DefaultHpThreshold) + "]";
                    return false;
                }
                double executeScale = prms.NumberOr("scale", 1);
                if (executeScale < SkillFinisherRules.MultiplierMin || executeScale > SkillFinisherRules.MultiplierMax)
                {
                    error = "定义 `" + def.SkillId + "` 的处决倍率（damage.scale）="
                            + ForgeJsonValue.FormatNumber(executeScale) + " 超出受理区间 ["
                            + ForgeJsonValue.FormatNumber(SkillFinisherRules.MultiplierMin) + ","
                            + ForgeJsonValue.FormatNumber(SkillFinisherRules.MultiplierMax) + "]";
                    return false;
                }
            }
            if (executeDamageBlocks > 1)
            {
                error = "定义 `" + def.SkillId + "` 有 " + executeDamageBlocks.ToString(CultureInfo.InvariantCulture)
                        + " 个 execute=1 的 damage 块（至多 1 个：合成窗口技能级生效）";
                return false;
            }
            return true;
        }
    }
}
