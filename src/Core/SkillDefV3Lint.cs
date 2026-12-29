using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillDefV3 校验 lint（M8-04b；纯核心层，零 Unity / BepInEx / Harmony 引用）
    // 见 .scratch/m8-custom-soul-skill-platform/spec.md §2 拍板④⑤⑦ / §5.1 / §10 D5，issues/04 b 片。
    //
    // 三色严重度（UX 铁律④）：
    //   绿 = 可存，无标注；黄 = 可存 + 「可能过强 / 提示」标注；红 = 拦截（必须人话 + 建议值）。
    // 每条消息都用「人话」写清「哪里不对 + 建议改成什么」，不暴露解析器异常腔。
    //
    // 校验分两层：
    //   LintSingle  —— 单定义规则（必填/范围/流派/fixed_ring 等），编辑器逐条保存时调用。
    //   LintSet     —— 跨定义规则（skill_id 重复 / 撞基线 / 同武魂同环 ≥2 必定技），
    //                  只对「自定义库」跑；基线 505 由 LintSingle 逐条校验，不参与撞基线自指。
    // ============================================================================================

    /// <summary>lint 三色严重度：绿可存 / 黄可存+标注 / 红拦截。</summary>
    public enum SkillDefLintSeverity
    {
        Green,
        Yellow,
        Red
    }

    /// <summary>单条 lint 结论：规则码 + 严重度 + 关联字段 + 人话消息 + 建议值。</summary>
    public sealed class SkillDefLintIssue
    {
        public readonly string Code;
        public readonly SkillDefLintSeverity Severity;
        public readonly string Field;
        public readonly string Message;
        public readonly string Suggestion;

        public SkillDefLintIssue(string code, SkillDefLintSeverity severity, string field, string message, string suggestion)
        {
            Code = code;
            Severity = severity;
            Field = field == null ? "" : field;
            Message = message == null ? "" : message;
            Suggestion = suggestion == null ? "" : suggestion;
        }
    }

    /// <summary>lint 结果集：无红即可存；Worst 取最高严重度。</summary>
    public sealed class SkillDefLintReport
    {
        public readonly List<SkillDefLintIssue> Issues = new List<SkillDefLintIssue>();

        public bool CanSave { get { return RedCount == 0; } }

        public int RedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Issues.Count; i++) if (Issues[i].Severity == SkillDefLintSeverity.Red) n++;
                return n;
            }
        }

        public int YellowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Issues.Count; i++) if (Issues[i].Severity == SkillDefLintSeverity.Yellow) n++;
                return n;
            }
        }

        public SkillDefLintSeverity Worst
        {
            get
            {
                if (RedCount > 0) return SkillDefLintSeverity.Red;
                if (YellowCount > 0) return SkillDefLintSeverity.Yellow;
                return SkillDefLintSeverity.Green;
            }
        }
    }

    /// <summary>
    /// 库级 lint 结论（机制补齐波批 2 · B2 修复）：**跨定义**判据的结果形状。
    /// 为何不直接用 <see cref="SkillDefLintIssue"/>：库级判据天然多一维「是哪条定义」——
    /// 红码的拒收对象就是它（<see cref="SkillCustomGrantRegistry.Build"/> 按 SkillId 出池），
    /// 单条码不需要这一维。两者共用 <see cref="SkillDefLintSeverity"/> 与码常量表。
    /// <see cref="Suggestion"/> 是规格形状的**超集**：三色铁律要求红必须带建议值（人话 + 怎么改），
    /// 而 LintSet 并入报告时要把库级条转成 SkillDefLintIssue（它有建议列），单源存一份文本比两处拼更稳。
    /// </summary>
    public sealed class SkillLibraryIssue
    {
        public readonly string SkillId;
        public readonly string Code;
        public readonly SkillDefLintSeverity Severity;
        public readonly string Message;
        public readonly string Suggestion;

        public SkillLibraryIssue(string skillId, string code, SkillDefLintSeverity severity, string message, string suggestion = null)
        {
            SkillId = skillId == null ? "" : skillId;
            Code = code == null ? "" : code;
            Severity = severity;
            Message = message == null ? "" : message;
            Suggestion = suggestion == null ? "" : suggestion;
        }
    }

    /// <summary>
    /// lint 可选参数（可能过强阈值与 G28 派生预算接口）。默认值对齐 §7.2 默认提案，待 14 单定稿。
    /// BudgetThreshold &lt;= 0 或未接 BudgetEstimator = 预算闸关闭（04b 只留接口，预算实现归 05 单）。
    /// </summary>
    public sealed class SkillDefLintOptions
    {
        /// <summary>伤害倍率黄线（可能过强）。</summary>
        public float MaxDmgScale = 10f;
        /// <summary>范围半径黄线（米）。</summary>
        public float MaxRadius = 30f;

        /// <summary>
        /// 治理上限快照引用（数值配置批 a2 · spec §20 E6）：需要「整张 limits」的判定（处决线两档帽）走本字段，
        /// 而不是再摊一份数字——null ⇒ Core 缺省（与既有单值字段同口径）。
        /// <para>由 <see cref="SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues)"/> 从同一个实例填，
        /// 与写门/编辑器/实时红字同源同值。</para>
        /// </summary>
        public SkillGovernanceLimitValues Limits;
        /// <summary>派生预算阈值（&lt;=0 关闭）。</summary>
        public float BudgetThreshold = 0f;
        /// <summary>派生预算估值器（G28 接口，null=未接线）。</summary>
        public Func<SkillDefV3, float?> BudgetEstimator;
        /// <summary>
        /// 12b2：是否把「基线形态 skill_id」判红（<c>W01_A03</c> 这类会被 <see cref="SkillIdFormat.Normalize"/> 归一化的写法）。
        /// 为何缺省 false：基线定义本身就用这种 id（<c>LintSingle</c> 对 505 基线恒绿是既有契约）；
        /// 只在校验「自定义定义库」时打开（注册表门 / 工坊保存 / 已存定义加载），
        /// 防自定义定义与基线撞形后被归一化，从而在降型配对时静默丢掉（gate-12a 观察 O-1 的根因）。
        /// </summary>
        public bool RequireCustomSkillIdShape;

        /// <summary>
        /// 2026-12-07 片 1′（规格 §8 P0-1）：是否把「剥掉变体后缀后落基线形态」的 skill_id 判红
        /// （<c>W01_A01a</c> 这类 v3 变体写法——<see cref="SkillIdFormat.StripVariantSuffix"/> 剥后缀后命中基线 id）。
        /// <para><b>为何单独一个旗标而不是并进 <see cref="RequireCustomSkillIdShape"/></b>：v3 内置库 1082 条 id
        /// **全部**是带后缀形态（<c>W01_A01a</c> / <c>S04_xxx</c>…）。若把剥后缀判据补进基线形态红的本体，
        /// <c>SkillCustomGrantRegistry.Build</c>（缺省 <c>requireCustomSkillIdShape:true</c>，吃的是「内置 + 用户库」合并池）
        /// 会把 1082 条内置 id 逐条判红 → **整个运行时技能池清空**（灾难级）。今日内置 id 能过，恰恰因为该规则
        /// 认不出带后缀写法（<c>NormalizeStrict(&quot;W01_A01a&quot;)</c> 返回空串）。</para>
        /// <para><b>缺省 false</b>：只有**用户库入口**显式打开——单参
        /// <see cref="SkillGovernanceRules.LintOptions(SkillGovernanceLimitValues)"/>（面板保存/导入/已存定义加载口径）
        /// 与 <see cref="SkillGovernanceRules.Evaluate"/>（治理写门，<c>requireCustomSkillIdShape=true</c> 时）。
        /// <c>Build</c> / <see cref="SkillDefV3Lint.PackagingGateOptions"/> / <c>SkillBaselineLibrary.ApplyLintAdmission</c>
        /// 三处**不得**开（前两者置 false，后者本就传 false 走双参重载）。</para>
        /// <para><b>为何要在合并前拦</b>：合并层是「同名用户胜」，用户写一条 <c>W01_A01a</c> 的自定义会顶掉内置同 id；
        /// 靠「给 Build 传内置 id 豁免集」会连冒牌货一起豁免 ⇒ 判据必须在用户库入口、合并之前生效。</para>
        /// </summary>
        public bool RejectBaselineVariantShape;

        /// <summary>
        /// 随包资产口径：未被任何投送/效果块消费的参数键（<see cref="SkillDefV3Lint.YUnknownParamKey"/>）由**黄升红**。
        /// <para><b>为什么需要这一档（教训来源）</b>：C 波数据批变异 M5 实测「漏改一条定义」在全量 xUnit 下**零红**
        /// —— 当时唯一的信号就是黄码计数变化，而黄码没有基线（报告 `cwave-data-build-report.md` §8.2 缺口 2）。
        /// 数据批改了一半（键名拼错 <c>block_stunn</c>、该闭合的旧键没删）在作者面只值一句黄字，
        /// 对**随包 json** 却是「这条定义带着一个谁都不读的参数发出去了」——打包期必须拦。</para>
        /// <para><b>为何缺省 false（作者库保持黄）</b>：作者面（工坊编辑器 / 写门 / 入池门）里未知参数键是
        /// 「尚未实装的提示」，可能是作者先写好等实装，**不该拦保存**；随包资产才是「必须逐键有消费端」的那一侧。
        /// 打开点唯一：<see cref="SkillDefV3Lint.PackagingGateOptions"/>（随包资产的打包期门禁口径）。</para>
        /// <para><b>执行面</b>：<see cref="SkillDefV3Lint.CheckUnknownParamKeys"/> 是唯一发声点（四个字段面共用），
        /// 本标志只在那里换严重度，**不复制判据**（禁在测试或门禁里另写一份「键在白名单里吗」）。</para>
        /// </summary>
        public bool UnknownParamKeyIsRed;

        /// <summary>
        /// W2b-8a：既有状态效果（SE）名集合，null = 本选项对象没带名单（此时回落 <see cref="HostStatusEffectNames"/>）。
        /// 为何需要注入：真实的「撞真实 buff」判据要查 Unity 侧的 ObjectDB，而本类属纯核心层（零 Unity 引用）⇒
        /// 由宿主（面板/注册表门）把已知名单喂进来（Core 零 Unity 引用，拿不到 ObjectDB）。
        /// **W2b-9b-1 现状（接线完成，禁再写「宿主注入点仍未接」）**：消费端 `CheckPassiveLinkEffect` 取
        /// `(options?.KnownStatusEffectNames) ?? HostStatusEffectNames`（两文件方案：Core 静态兜底槽 + 宿主枚举）。
        /// 优先级：本选项的非 null 名单（含**空集**，空集＝「我确实没有已知名」，不是「回落」）> 静态兜底槽 > 都没有。
        /// 未接线时只看本仓自己读写的三个真实 SE 名（`PassiveLinkMarkerNameCollisions`），不误报也不假绿。
        /// 用途：原 `passive_link_buff_collision` 黄字（媒介名撞名 ⇒ 运行时拒绝接管，联动静默失效；该码随 R2 联动机制删）。
        /// </summary>
        public ISet<string> KnownStatusEffectNames;

        /// <summary>
        /// W2b-9b-1：宿主侧全局兜底槽 —— ObjectDB 里的既有 SE 名（`StatusEffect.name`，运行期查表键）。
        /// 宿主在 ObjectDB 就绪时枚举一次并整体赋值（`src/JotunnItems.cs` 的 ObjectDB.Awake postfix ⇒
        /// <see cref="SetHostStatusEffectNames"/>）；null = 从未注入（只看本仓三个真实名）。
        /// 为什么是「整体赋一个新集合」而不是「清空后逐条 Add」：读侧（lint，可能在面板线程）会并发读这块全局，
        /// 逐条 Add 期间读到的是半张表 ⇒ 要么漏报要么把「正在建」当成权威名单。整赋后读侧永远看到完整快照。
        /// 语义边界（登记在案）：只覆盖 **ObjectDB.Awake 那一刻**已在册的 SE；此后别家 mod 追加的、本 mod 自己的
        /// 联动媒介 SE 都不在快照里（本仓三个真实名另有硬编码兜底，见 `PassiveLinkMarkerNameCollisions`）。
        /// 枚举写法先例（路径大小写已核）：`src/DdBuffs.cs:366` / `src/SkillSystem.cs:4300` 同型遍历。
        /// 串行域：全局可变静态 ⇒ 消费它的测试类必须挂 `[Collection("StaticRuntimeState")]` 并在 Dispose 复位。
        /// **封装面（闸门 Nit-9，W2b-9b-1 微修轮）**：对外只暴露 `IReadOnlyCollection` 视图 —— 早先公开 `ISet<string>`
        /// 字段，外部一句 `Add`/`Clear` 就能绕过「整赋快照」不变式（读侧又会看到半张表）。写入唯一入口 =
        /// <see cref="SetHostStatusEffectNames"/>；Core 内部需要集合语义处走 `HostStatusEffectNamesSet`（internal）。
        /// 视图类型选 `IReadOnlyCollection` 而非 `IReadOnlySet`：netstandard2.1 没有后者。
        /// </summary>
        public static IReadOnlyCollection<string> HostStatusEffectNames
        {
            get { return s_hostStatusEffectNames; }
        }

        /// <summary>Core 内部集合视图（写入唯一入口仍是 <see cref="SetHostStatusEffectNames"/>；禁在别处 Add/Clear）。</summary>
        internal static ISet<string> HostStatusEffectNamesSet
        {
            get { return s_hostStatusEffectNames; }
        }

        // 字段类型用 HashSet 而非 ISet：接口 ISet<T> 不继承 IReadOnlyCollection<T>（netstandard2.1 亦无 IReadOnlySet），
        // 只有具体类型才同时满足「对外只读视图」与「内部集合语义」两个访问器。
        private static HashSet<string> s_hostStatusEffectNames;

        /// <summary>
        /// W2b-9b-1：宿主把 ObjectDB 名册整体写入兜底槽（<paramref name="names"/> 为 null ⇒ 回到「未接线」）。
        /// 该名字集**只做精确比较**：运行时判据是 `db.GetStatusEffect(name.GetStableHashCode())`，而
        /// `GetStableHashCode` 逐字符取原码（不做大小写归一）⇒ 大小写变体在运行时确实是两个名字，这里也照实分开。
        /// 建集合（去空/去重）放 Core 而非宿主：宿主只负责投影 `StatusEffect.name`，判据语义留纯核心层可测。
        /// </summary>
        public static void SetHostStatusEffectNames(IEnumerable<string> names)
        {
            if (names == null)
            {
                s_hostStatusEffectNames = null;
                return;
            }
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string n in names)
            {
                if (n == null) continue;
                string t = n.Trim();
                if (t.Length > 0) set.Add(t);
            }
            s_hostStatusEffectNames = set;   // 整赋快照：读侧永不见半张表（唯一写点，外部拿不到可变引用）
        }

        public static readonly SkillDefLintOptions Default = new SkillDefLintOptions();
        // 自定义库口径单源已收口到 SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits)
        // （P1-4 销账：曾在此处的 CustomLibrary 常量已删——写门/入池门/编辑器三处同源，防各造一份阈值漂移）。
        // 随包资产打包期口径单源 = SkillDefV3Lint.PackagingGateOptions()（本片新增；为何不在此处：它是 lint 判据侧的方言，
        // 不是作者面的阈值集合——预算/形态红都不进它）。
    }

    /// <summary>
    /// payload 必需键的一条（R1c/C21）：键名 + 新建块落种值 + lint「怎么改」建议。
    /// 人话中文名不在这里重复：文案层统一走 <see cref="SkillForgeFieldLabels.ParamKey"/>（标签单源）。
    /// </summary>
    public sealed class PayloadRequiredParam
    {
        /// <summary>参数键名（与 `SkillParamRules` 的 per-kind 放行表同一个键）。</summary>
        public readonly string Key;

        /// <summary>
        /// 新建 / 切 kind 时的落种值（= 既有数据典型值，禁发明数值；来源逐条写在 <see cref="PayloadRequiredKeys"/> 注释里）。
        /// </summary>
        public readonly string DefaultValue;

        /// <summary>lint 红规则的「怎么改」建议（人话 + 具体建议值）。</summary>
        public readonly string Suggestion;

        public PayloadRequiredParam(string key, string defaultValue, string suggestion)
        {
            Key = key;
            DefaultValue = defaultValue;
            Suggestion = suggestion;
        }
    }

    /// <summary>
    /// **payload 必需键的唯一一张表**（R1c/C21 单源）：
    /// <list type="bullet">
    /// <item>lint 红规则 <see cref="SkillDefV3Lint.RPayloadRequiredKeyMissing"/>（缺键 → 红 + 建议值）；</item>
    /// <item>编辑器落种：`SkillForgeEditing.AddPayload` / `SetPayloadKind` 新建或切 kind 时按本表补键；</item>
    /// <item>xUnit：`tests/SkillForgeSeedRequiredKeysTests.cs` 把本表与 `SkillParamRules.TryValidatePayload`
    ///   的 per-kind 硬校验双向锁（行为锁 + 源码 grep 锁），任一边漂移即红。</item>
    /// </list>
    /// 为什么表在这里：语法层的真源是 `SkillV2Enums.SkillParamRules.TryValidatePayload` 里的 per-kind switch，
    /// 它只能答「缺没缺」，不能给出「缺了怎么填」（人话/建议值）与「新建时先填什么」。本表只补这一层，
    /// 键集本身由 xUnit 与那边的 switch 对账——所以它不是第二份名单，而是那张 switch 的可枚举视图；
    /// 将来改必需键，改一边测试就会把另一边拉回来。
    /// </summary>
    public static class PayloadRequiredKeys
    {
        private static readonly PayloadRequiredParam[] s_none = new PayloadRequiredParam[0];

        /// <summary>
        /// dot→duration：基线 `data/active_skill_defs.csv` 共 45 处 dot 块：duration=5 有 36 处、=4 有 8 处、
        /// =6 有 1 处（S05_A06）。5 是众数，但**不是「全为 4 或 5」**（R1c-r3/G4 全量实测订正）。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_dot =
        {
            new PayloadRequiredParam("duration", "5",
                "填 duration=5（持续伤害的持续秒数，与 interval 配合定跳数；基线 45 处中 44 处为 4~5 秒）")
        };

        /// <summary>heal_resource→resource：基线 heal 块全部 `resource=hp`；词表首项同源 `SkillResourceVocabulary`。</summary>
        private static readonly PayloadRequiredParam[] s_healResource =
        {
            new PayloadRequiredParam("resource", SkillResourceVocabulary.Names[0],
                "填 resource=hp（可选：" + SkillResourceVocabulary.WireList + "）")
        };

        /// <summary>
        /// apply_buff→stat：词表首项同源 `SkillBuffVocabulary`（`Names[0]` = `damage_pct`），**不是基线众数**。
        /// 基线 `data/active_skill_defs.csv` 全量实测（R1c-r4 订正）：共 149 处 apply_buff 块、19 种 stat，
        /// **并非「均为百分比类属性」**——带 `_pct` 后缀占 115 处（phys_res_pct 46 / damage_pct 23 /
        /// move_speed_pct 14 / lifesteal_pct 13 / poison_res_pct 6 / frost_res_pct 3 / build_cost_scale_pct 3 /
        /// fire_res_pct 3 / attack_speed_pct 2 / res_all_pct 1 / crit_chance_pct 1），
        /// 另 34 处是**绝对值/旗标类**：hp_regen 12、stamina_regen 8、counter_attack 4、death_ward 4、
        /// spirit_regen 3、block_value 1、carry_weight 1、shield_hp 1。
        /// 种子取 `damage_pct` 的理由 = 词表首项 + 基线第 2 多（23 处），作为增益槽位示例合法可编译；
        /// 基线的众数其实是 `phys_res_pct`（46 处），本处只求「合法且不误导」。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_applyBuff =
        {
            new PayloadRequiredParam("stat", SkillBuffVocabulary.Names[0],
                "填 stat=damage_pct（增益槽位，如 move_speed_pct / crit_chance_pct）")
        };

        /// <summary>apply_debuff→stat：词表首项同源 `SkillDebuffVocabulary`；基线减益块以 slow 最多。</summary>
        private static readonly PayloadRequiredParam[] s_applyDebuff =
        {
            new PayloadRequiredParam("stat", SkillDebuffVocabulary.Names[0],
                "填 stat=slow（减益类型，可选：" + SkillDebuffVocabulary.WireList + "）")
        };

        /// <summary>
        /// break_terrain→radius：基线 10 处 break_terrain 块半径取 2/4/6/7/8，其中 **2 最多**（4 处）、6 有 3 处；
        /// 种子取 6 = 既有合法值（非基线众数），R1c-r3/G4 全量实测订正。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_breakTerrain =
        {
            new PayloadRequiredParam("radius", "6",
                "填 radius=6（碎地球半径，米；基线现有 2/4/6/7/8，按需调）")
        };

        /// <summary>
        /// set_cooldown_or_flag→flag：取冷却族字面量首成员 `set_cd`（消费点 `SkillPayloadExecutor.ExecuteSetCooldownOrFlag`，
        /// 口径见 `docs/参数契约.md` §8.3：`set_cd` 隐含 `cd_op=set`）。world hook 旗标（如 `w15_ore_bonus`）由各自系统消费，玩家可自行替换。
        /// **本种子不来自基线**：基线 15 处 set_cooldown_or_flag 全是世界钩子旗标（w15_/w16_/w17_/食物），无一条 `set_cd`；
        /// 之所以取它：它是唯一有文档口径（§8.3）的冷却字面量（R1c-r3/G4 订正）。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_setCooldownOrFlag =
        {
            // R2-D1/C19：缺省值直接取词表（SkillCooldownFlagVocabulary.ToWire(SetCd)），不再手写线名字面量——
            // 种子 / lint 值域 / 编辑器下拉 / 运行时判定必须是同一张表。
            new PayloadRequiredParam("flag", SkillCooldownFlagVocabulary.ToWire(SkillCooldownFlag.SetCd),
                "填 flag=" + SkillCooldownFlagVocabulary.ToWire(SkillCooldownFlag.SetCd)
                + "（改冷却，配合 cooldown=秒数）；或填你的世界钩子旗标名（如 w15_ore_bonus）")
        };

        /// <summary>ally_damage_share→ratio：基线共 10 处 ally_damage_share 块，5 处 `ratio=0.3`（另 0.35×3、0.5×1、0.4×1）——0.3 为众数（0~1 分担比例）。</summary>
        private static readonly PayloadRequiredParam[] s_allyDamageShare =
        {
            new PayloadRequiredParam("ratio", "0.3",
                "填 ratio=0.3（队友分担伤害比例，0~1 之间）")
        };

        /// <summary>
        /// teleport_targets→destination_mode（M8-R3-c/D6）：本 kind **无基线数据**（基线 505 行零命中），
        /// 种子不来自基线而是选四态里语义最明确的一个：`to_caster` = 「把目标拉到自己身边」。
        /// <para>注：片 4c-2 曾误以为 C18 要求全局撤本值而改种 `to_aim_point`；尘 2026-12-09 裁决推翻
        /// （`to_caster` 全保留，它就是「拉人」这个能力的唯一载体），种子已恢复为 `to_caster`。</para>
        /// 种子值同时是语法层行为锁的入参（tests/SkillForgeSeedRequiredKeysTests 要求种子单键必过校验），
        /// 所以它必须是四态成员（不能用 `none`——`none` 被 <see cref="SkillDisplacementRules.TryResolveTeleportDestinationMode"/> 拒收）。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_teleportTargets =
        {
            new PayloadRequiredParam(SkillDisplacementRules.DestinationModeKey,
                SkillDisplacementRules.ToWire(SkillDestinationMode.ToCaster),
                "填 destination_mode=" + SkillDisplacementRules.ToWire(SkillDestinationMode.ToCaster)
                + "（把目标拉到自己身边）；四态可选：" + SkillDisplacementRules.TeleportDestinationWireList
                + "（none 不收：没有目的地就没有传送）")
        };

        /// <summary>
        /// damage_redirect→redirect_mode（C 波 S4/C3）：本 kind **无基线数据**（基线 505 行零命中），
        /// 种子选两值里「主玩法」的那个：`to_enemies`（荆棘领域 = 你受伤时周围怪掉血）。
        /// 为什么不选 `to_buildings`：它是 W16 天工锤的变体（数据归 D 波，A2 已裁），
        /// 而新建块最常见的意图是荆棘领域；且拆家变体有 `self_take_pct` 等额外旋钮，落种它会把新手直接带进拆家。
        /// 种子值同时是语法层行为锁的入参（<c>tests/DamageRedirectRulesTests</c> 要求种子单键必过校验）。
        /// </summary>
        private static readonly PayloadRequiredParam[] s_damageRedirect =
        {
            new PayloadRequiredParam(DamageRedirectRules.RedirectModeKey,
                DamageRedirectRules.ToEnemiesWire,
                "填 redirect_mode=" + DamageRedirectRules.ToEnemiesWire
                + "（你受伤时把伤害分给周围的怪）或 " + DamageRedirectRules.ToBuildingsWire
                + "（转给附近的己方建筑）；其余四键 ratio / radius / count / self_take_pct 有缺省，不写也能跑")
        };

        /// <summary>该效果块 kind 的必需键（无必需键的 kind 返回空集）。</summary>
        public static IReadOnlyList<PayloadRequiredParam> ForKind(SkillPayloadKind kind)
        {
            switch (kind)
            {
                case SkillPayloadKind.Dot: return s_dot;
                case SkillPayloadKind.HealResource: return s_healResource;
                case SkillPayloadKind.ApplyBuff: return s_applyBuff;
                case SkillPayloadKind.ApplyDebuff: return s_applyDebuff;
                case SkillPayloadKind.BreakTerrain: return s_breakTerrain;
                case SkillPayloadKind.SetCooldownOrFlag: return s_setCooldownOrFlag;
                case SkillPayloadKind.AllyDamageShare: return s_allyDamageShare;
                case SkillPayloadKind.TeleportTargets: return s_teleportTargets;
                case SkillPayloadKind.DamageRedirect: return s_damageRedirect;
                default: return s_none;
            }
        }
    }

    /// <summary>
    /// 投送必需键的一条（R2-0/F2）：镜像 <see cref="PayloadRequiredParam"/> —— 键名 + 新建落种值 + lint「怎么改」建议。
    /// 人话中文名不在这里重复：文案层统一走 <see cref="SkillForgeFieldLabels.ParamKey"/>（标签单源）。
    /// </summary>
    public sealed class DeliveryRequiredParam
    {
        /// <summary>参数键名（与 `SkillParamRules.TryValidateDeliveryParams` 里 per-shape 的 RequireKey 同一个键）。</summary>
        public readonly string Key;

        /// <summary>新建 / 切形态时的落种值（= 基线典型值或既有种子值；来源逐条写在下表注释里）。</summary>
        public readonly string DefaultValue;

        /// <summary>lint 红规则的「怎么改」建议（人话 + 具体建议值）。</summary>
        public readonly string Suggestion;

        public DeliveryRequiredParam(string key, string defaultValue, string suggestion)
        {
            Key = key;
            DefaultValue = defaultValue;
            Suggestion = suggestion;
        }
    }

    /// <summary>
    /// **投送必需键的唯一一张表**（R2-0/F2 单源，镜像 C21 的 <see cref="PayloadRequiredKeys"/>）：
    /// <list type="bullet">
    /// <item>lint 红规则 <see cref="SkillDefV3Lint.RDeliveryRequiredKeyMissing"/>（缺键 → 红 + 建议值）；</item>
    /// <item>编辑器落种：`SkillForgeEditing.SeedParamDefaults` 的 Delivery 分支按本表补必需键；</item>
    /// <item>xUnit：`tests/SkillDeliveryRequiredKeysTests.cs` 把本表与 `SkillParamRules.TryValidateDeliveryParams`
    ///   的 per-shape 硬校验双向锁（行为锁 + 源码 grep 锁），任一边漂移即红。</item>
    /// </list>
    /// 与 payload 域同源同理由：语法层真源是 `TryValidateDeliveryParams` 的 per-shape switch，它只答「缺没缺」，
    /// 不能给出「缺了怎么填」（人话/建议值）与「新建时先填什么」。本表只补这一层，键集由 xUnit 与那边对账——
    /// 所以它不是第二份名单，而是那张 switch 的可枚举视图。
    /// </summary>
    public static class DeliveryRequiredKeys
    {
        private static readonly DeliveryRequiredParam[] s_none = new DeliveryRequiredParam[0];

        /// <summary>
        /// projectile→speed：基线 21 行 projectile 的 speed 分布 24(12)/20(6)/18(2)/22(1)
        /// （R2-C/O1 实测订正：原文写「35 行」是行首总数笔误，四项合计正好 21；
        /// 技能名实对齐波单1 将 W11_A04 精神屏障由投射改为自身护盾，projectile 22→21）。
        /// **种子沿用既有编辑器值 25**（R2-0 未改其数值，只把它从 `SkillForgeEditing` 的手写字面量搬进本表；
        /// 该值自 R1c 前就在种子里，改它会动已发出去的手感，故不在本单范围内）。
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_projectile =
        {
            new DeliveryRequiredParam("speed", "25", "填 speed=25（弹速，米/秒；基线现有 18/20/22/24）")
        };

        /// <summary>
        /// chain_jump→count：基线 4 行 chain_jump，count 分别 5/5/4/3；种子沿用既有编辑器值 3（= 基线既有取值之一）。
        /// （技能名实对齐波单1 把 S01_A05 闪电链改为 chain_jump count=5，3 行→4 行）
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_chainJump =
        {
            new DeliveryRequiredParam("count", "3", "填 count=3（弹跳次数；基线现有 3/4/5）")
        };

        /// <summary>
        /// dash_move→distance：基线 39 行 dash_move 的 distance 分布 6(33)/8(2)/7(1)/5/10/60(1)。
        /// （技能名实对齐波单1 补 dash_move distance=6 共 6 行：W18_A06/W11_A02/B04_A01/B07_A02/S01_A01/W12_A05，32 行→38 行；
        ///   M9 Boss 追平波 P0-1 把 S06_A08 俯冲 delivery 改 dash_move distance=6，38 行→39 行；
        ///   他窗 S07 重定位波片 2 把 S07_A03「青焰腾跃」整行替换为「陨石天降」（distance 7→60 +
        ///   destination_mode=to_marked_point），行数仍 39 ⇒ 7 由 2 行减为 1 行、新增 60 一行）
        /// 种子沿用既有编辑器值 12（R2-0 未改数值，只搬进本表）。
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_dashMove =
        {
            new DeliveryRequiredParam("distance", "12", "填 distance=12（位移距离，米；基线现有 5/6/7/8/10）")
        };

        /// <summary>
        /// persistent_zone→duration：基线 38 行持续区域 duration 分布 8(29)/6(3)/20(2)/5(2)/15/30
        /// （R2-C/O2 实测订正：原文写「37 行」少算一行，六项合计 38）。
        /// 种子沿用既有编辑器值 6（= 基线既有取值之一，非众数；不改）。
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_persistentZone =
        {
            new DeliveryRequiredParam("duration", "6", "填 duration=6（领域存续秒数；基线现有 5/6/8/15/20/30）")
        };

        /// <summary>
        /// channel_hold→duration：基线仅 2 行引导（duration 6 / 15）。
        /// 种子沿用既有编辑器值 4（R2-0 未改数值；基线两行都更长，但改它会动已发出去的手感）。
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_channelHold =
        {
            new DeliveryRequiredParam("duration", "4", "填 duration=4（引导最长秒数；基线示例为 6/15）")
        };

        /// <summary>
        /// reactive_window→window：基线 4 行全部 `window=5`；种子沿用既有编辑器值 1.5（R2-0 未改数值）。
        /// </summary>
        private static readonly DeliveryRequiredParam[] s_reactiveWindow =
        {
            new DeliveryRequiredParam("window", "1.5", "填 window=1.5（反制窗口秒数；基线示例为 5）")
        };

        /// <summary>
        /// 该投送形态的必需键（无必需键的形态返回空集）：instant / empower / none 不接受任何投送参数，故为空。
        /// 键集与 `SkillParamRules.TryValidateDeliveryParams` 的 per-shape RequireKey 逐条对应（xUnit 双向锁）。
        /// </summary>
        public static IReadOnlyList<DeliveryRequiredParam> ForShape(SkillDelivery shape)
        {
            switch (shape)
            {
                case SkillDelivery.Projectile: return s_projectile;
                case SkillDelivery.ChainJump: return s_chainJump;
                case SkillDelivery.DashMove: return s_dashMove;
                case SkillDelivery.PersistentZone: return s_persistentZone;
                case SkillDelivery.ChannelHold: return s_channelHold;
                case SkillDelivery.ReactiveWindow: return s_reactiveWindow;
                default: return s_none;
            }
        }
    }

    public static class SkillDefV3Lint
    {
        // ---- 规则码（供测试与 UI 稳定引用） ----
        public const string RRequiredSkillId = "required_skill_id";
        /// <summary>12b2：自定义定义写了基线形态 skill_id（会被 <see cref="SkillIdFormat.Normalize"/> 归一化后与基线撞名）。</summary>
        public const string RSkillIdBaselineShape = "skill_id_baseline_shape";
        /// <summary>
        /// 2026-12-07 片 1′：自定义定义写了「基线 + 变体后缀」形态（<c>W01_A01a</c>）——独立码，**不得**复用
        /// <see cref="RSkillIdBaselineShape"/>（后者今日对 1082 条内置 id 恒绿，合并后才不会误杀；用途与发声面都不一样）。
        /// 执行面唯一：<see cref="LintSingle"/> 在 <see cref="SkillDefLintOptions.RejectBaselineVariantShape"/> 开启时。
        /// </summary>
        public const string RSkillIdBaselineVariantShape = "skill_id_baseline_variant_shape";
        public const string RRequiredWuhunId = "required_wuhun_id";
        public const string RRequiredName = "required_name";
        public const string RActiveSchoolRequired = "active_school_required";
        public const string RSchoolInvalid = "school_invalid";
        public const string RFixedRing7 = "fixed_ring_7";
        public const string RMinRingRange = "min_ring_range";
        public const string RFixedRingRange = "fixed_ring_range";
        public const string RRangeViolation = "range_violation";
        /// <summary>
        /// C 平衡批 C3 + 紧跟小批①（2026-12-14，O-9 命名沿用）：**零代价压力**——严·双必须红门：
        /// 红 ⇔ NOT( cd &gt; 0 AND 有代价 )（缺一即红）。判据单源 = <see cref="SkillCostPressureRules.IsZeroCostNoPressure"/>。
        /// <list type="bullet">
        /// <item>只给 CD 不给代价（0 耗 10s CD 白嫖）⇒ 红；</item>
        /// <item>只给代价不给 CD（10 魂力 0 CD 低耗速射）⇒ 红（紧跟小批补堵的洞）；</item>
        /// <item>「有代价」= 一次性三资源任一 &gt;0 或 持续扣（drain，含 zone 三键 pct / 引导扣量 / 开关 upkeep）或 cost_item。</item>
        /// </list>
        /// <para>三面同源（判据在 <see cref="LintSingle"/>）：入池 / 治理写门 / 注册表同步自动生效；
        /// 注册表既有例外：空 id 与 Enabled=false 直接放行（<c>SkillRegistrySync.RejectLintRed</c>，非本批引入）。</para>
        /// <para>文案单源：Localization <c>forge_zero_cost_no_pressure</c> / <c>_hint</c>（紧跟小批把
        /// 「lint 硬编码 vs L 键」两处同义变体归一为 L 键一处）。</para>
        /// </summary>
        public const string RZeroCostNoPressure = "zero_cost_no_pressure";
        /// <summary>
        /// 紧跟小批 F-2（2026-12-15）：根 <c>spirit_drain_per_sec &gt; 0</c> 只允许引导载体（<see cref="SkillChannelCarrierRules.IsChannelRow"/>）承载。
        /// <para>镜像内置 CSV 校验器 <c>FourCsvValidator</c> 的同口径硬拦（非引导投送写 spirit_drain_per_sec ⇒ Fail）：
        /// 运行期只有引导载体才消费根 drain（<c>DdPrimitiveChannel</c>），非引导投送写 drain 纯属惰性假代价——
        /// 手写 v3 JSON / 分享码可借它骗过零代价压力红门而运行期零扣费。红（不可存），与 CSV 校验器同档。</para>
        /// </summary>
        public const string RNonChannelSpiritDrain = "non_channel_spirit_drain";
        public const string RDuplicateSkillId = "duplicate_skill_id";
        public const string RSkillIdCollision = "skill_id_collision";
        public const string RDuplicateFixed = "duplicate_fixed";
        public const string YDmgScaleHigh = "dmg_scale_high";
        public const string YRadiusHigh = "radius_high";
        /// <summary>
        /// 余额不足（剩余积分 &lt; 0）。【2026-12-23 尘拍板 · 积分硬上限】原为**黄**，现升**红**：
        /// 保存（工坊 CanSave）/ 投稿（治理闸 ② lint）/ 分享码导入（编辑器双闸预检）三处一律拦截；
        /// **施放不拦**（SkillSystem 只算分不拒绝，见该处「禁止在此加新拒绝逻辑」注释）。
        /// 码名保留 `budget_over` 与常量名（既有锁 / 审计沿用，不新开第二码防双码）。
        /// </summary>
        public const string YBudgetOver = "budget_over";

        // ---- G21 削韧处决窗口（finisher_window）消费端 lint（C3-4）：判定材料全部来自 Core 单源，本处只做
        // 「计数 → 三色」映射。红 = 配了不生效/脏定义；黄 = 会被钳/未付代价。总帽不在此重算（单源 G18）。----
        /// <summary>trigger 越出闭集（staggered/low_hp/either）——运行时按缺省 staggered 处理 ⇒ 配了不生效（红）。</summary>
        public const string RFinisherTriggerInvalid = "finisher_trigger_invalid";
        /// <summary>multiplier 脏值（NaN/±Inf/≤0）——运行时回落中性 1.0f（红，绝不产 0/NaN 伤害）。</summary>
        public const string RFinisherMultiplierDirty = "finisher_multiplier_dirty";
        /// <summary>hp_threshold 脏值（NaN/±Inf/负值）——残血分支恒不成立 = 配了不触发（红）。</summary>
        public const string RFinisherThresholdDirty = "finisher_threshold_dirty";
        /// <summary>finisher_window.cost 非有限（NaN/±Inf）——预算会忽略它 = 威力白送（红）。</summary>
        public const string RFinisherCostDirty = "finisher_cost_dirty";
        /// <summary>P2-3：execute=true 但声明代价低于地板——即死威力未付够预算代价（红，挡住「白送即死」）。</summary>
        public const string RFinisherExecuteCostLow = "finisher_execute_cost_low";
        /// <summary>multiplier 有限正值但越出 [0.5,3.0] —— 运行时硬钳到端点，advisory 可保存（黄）。</summary>
        public const string YFinisherMultiplierClamped = "finisher_multiplier_clamped";
        /// <summary>multiplier&gt;1 且 cost=0 —— 处决威力未付预算代价（黄，仿 G18 modifier_cost_zero）。</summary>
        public const string YFinisherCostZero = "finisher_cost_zero";
        /// <summary>
        /// 处决线 hp_threshold 超**群体/单体差异化治理帽**（积分片 b · I4/C3；群体 0.1 / 单体 0.3）。
        /// <para>**只在非自定义方言发声**（打包 / 入池；<see cref="SkillDefLintOptions.RequireCustomSkillIdShape"/> = false）：
        /// 内置 1082 条是历史数据，绝不拒载——超帽行（今天唯一成员 = W05_A02a self+zone 0.3）只给黄字诊断，
        /// 实际调整归标准分统一批；自定义定义侧由写门 <see cref="SkillGovernanceRules.CheckLimits"/> 红拒。</para>
        /// </summary>
        public const string YFinisherThresholdGroupCap = "finisher_threshold_group_cap";
        // ---- G45 开关技（C2-2，设计 §2.5 八码）----
        /// <summary>黄：零成本永久开关增益（无 drain / 无时限 / 开启费 0，且 ON 含 apply_buff）。</summary>
        public const string YToggleFreePermanent = "toggle_free_permanent";
        /// <summary>黄：无限持续但有 drain（预算只计 1s 消耗，诚实披露低估）。</summary>
        public const string YToggleUnlimitedDrain = "toggle_unlimited_drain";
        /// <summary>黄：关闭即清 CD（off_cd_ratio = 1，配合零成本可高频开关）。</summary>
        public const string YToggleFullRefund = "toggle_full_refund";
        /// <summary>黄：关闭退 CD 比偏高 / 越界（&gt;0.7 或将被钳到 1）；与 full_refund 互斥不叠报。</summary>
        public const string YToggleOffRefundHigh = "toggle_off_refund_high";
        /// <summary>红：开关态不服务引导投送（channel_hold 分支在 ON 之前 return）⇒ 开启态永远不会建立、定义必为死配置（不允许保存）。</summary>
        public const string RToggleChannelConflict = "toggle_channel_conflict";
        /// <summary>红：drain_per_sec 脏值（NaN / ±Inf / 负）——运行时按 0 回落，配置等于白写。</summary>
        public const string RToggleDrainInvalid = "toggle_drain_invalid";
        /// <summary>红：drain_resource 越出 hp/spirit/stamina 三词闭集（纵深防御：JSON 读侧已拒收）。</summary>
        public const string RToggleDrainResourceInvalid = "toggle_drain_resource_invalid";
        /// <summary>黄（批 3 · P1-5）：min_on &gt; max_duration（且 max_duration&gt;0）——最短维持比最长还长 ⇒ 永远关不掉、只能等自然到期。</summary>
        public const string YToggleMinOnExceedsMax = "toggle_min_on_exceeds_max";
        /// <summary>黄（批 3 · P1-3）：`apply_buff:stat=attack_interval_pct` 没写 `attack_charges`——常驻状态下永久免弩间隔（强度后门）。</summary>
        public const string YAttackIntervalWithoutCharges = "attack_interval_without_charges";
        /// <summary>黄（批 3 · P1-4）：`apply_debuff:stat=root` 的 value ≠ 100——不足 100 会退化为减速同通道、超出 100 会被钳回 100。</summary>
        public const string YRootValueNotFull = "root_value_not_full";

        /// <summary>
        /// 红（2026-12-09 片 3a，待办 #19 覆盖 m13「空串=幻影」的工坊侧口径）：`summon` 效果块的 `unit` 缺键或空串。
        /// <para>**为什么是红**：工坊已经不再提供「无 unit = 幻影」这条路（下拉排空串哨兵，见
        /// <see cref="SkillForgeEditing.ParamEnumOptions"/> 的 Summon 分域）——写一个没有真单位名的召唤块 = 作者以为召了东西、
        /// 实际只能落到旧幻影通道（且那通道只服务 Boss）。官方基线 summon 零使用（1082 条全库实测 0 处），零回归。</para>
        /// <para>扫描面：走 <see cref="SkillGovernanceRules.EnumerateAllPayloads"/>（与写门同容器清单），
        /// 禁只扫 <c>def.Payloads</c>（empower/empty_cast/toggle/真身 里的召唤块同样是真配置）。</para>
        /// </summary>
        public const string RSummonUnitRequired = "summon_unit_required";

        /// <summary>
        /// 黄（2026-12-09 片 3a，Q9 拍板 stun 5 / root 5 / taunt 15 秒）：控制型减益的 `duration` 写超硬控帽。
        /// <para>**黄不红**：定义能存能跑，但运行期 <see cref="SkillControlDurationCaps"/> 会把时长钳到帽
        ///（组件 Apply 唯一钳点）——作者写的秒数不会原样生效，属「写了等于没写」的静默降级，必须当场说清。
        /// 上限三值单源 <see cref="SkillControlDurationCaps"/>，禁在本文件写第二个数。</para>
        /// <para>判据边界：`root` 只判 value ≥ 100 的满值路径（value &lt; 100 走 ApplySlow 同通道、不经
        /// <see cref="DdEnemyRoot"/> 组件，钳不到——那种写法归 <see cref="YRootValueNotFull"/>）。</para>
        /// <para>扫描面：同样走容器枚举器（与 <see cref="RSummonUnitRequired"/> 同一纪律）。</para>
        /// </summary>
        public const string YControlDurationOverCap = "control_duration_over_cap";


        public const string YNameTooLong = "name_too_long";
        public const string REnumInvalid = "enum_invalid";
        // ---- v3.2 第 4 步：min_year 软黄（错失不可逆，警示醒目；非硬拒） ----
        /// <summary>min_year 门槛警示（fixed_ring≥1）：要求第 N 环 ≥ X 年份，年份不足 = A 严格错过。</summary>
        public const string YMinYearGateMiss = "min_year_gate_miss";
        /// <summary>min_year&gt;0 但 fixed_ring=0（非必定技）：年份门槛只对必定技生效，此设置不会被读取。</summary>
        public const string YMinYearRequiresFixed = "min_year_requires_fixed";
        public const string RInternalError = "internal_error";
        public const string YUnknownParamKey = "unknown_param_key";
        // ---- B4 赋能命中钩子 / B3 武器过滤（W2b-5b 消费端 lint）：判定材料全部来自 Core 单源
        // （SkillEmpowerRules.Resolve / IsKnownWeaponFilter）；enabled=false 一条不出（关着 = 死配置，不冤枉人）。----
        /// <summary>delivery=empower 但 empower/attack_payload 缺一 —— 施放只上状态、没有载荷可携带（红）。</summary>
        public const string REmpowerNoPayload = "empower_no_payload";
        /// <summary>双不限窗口（window_time=0 且 window_count=0）—— 武装后永不自然到期，靠重施/出世界结束（黄）。</summary>
        public const string YEmpowerUnlimitedWindow = "empower_unlimited_window";
        /// <summary>window_count 超过 advisory 上限 —— 一次赋能窗口能携带的发数过多（黄）。</summary>
        public const string YEmpowerCountHigh = "empower_count_high";
        /// <summary>
        /// S5b（2026-12-17）：trigger_point=on_swing_end 时窗口既不限时也不限次（红）。
        /// 老 swing_launch 的「禁止双不限」语义延续：挥砍窗口没有主动关闭手段，双不限 = 永久效果（请用开关技）。
        /// </summary>
        public const string RSwingTriggerBothUnlimited = "swing_trigger_both_unlimited";
        /// <summary>
        /// S5b：trigger_point=on_swing_end 时载荷不是 launch_projectile（红）。
        /// Attack.Stop 时刻没有命中目标，只有发射投射物能就地结算（老 swing_launch 的载荷白名单语义）。
        /// </summary>
        public const string RSwingTriggerRequiresLaunchPayload = "swing_trigger_requires_launch_payload";
        /// <summary>声明了 weapon_filter 但投送不是 empower —— 武器过滤只被赋能命中钩子消费（黄）。</summary>
        public const string YWeaponFilterNotConsumed = "weapon_filter_not_consumed";
        /// <summary>批 3 · P1-13：filter 与 skill_types 交集恒空（红）：已声明词至少一个过不了 kind 门
        /// （melee_only ∧ {bows,crossbows,unarmed}、bow_only ∧ 非弓弩词、以及任何 kind 配 None——None 不可声明）。
        /// 判据单源 = <see cref="SkillWeaponFilterRules.KindAllows"/>。</summary>
        public const string RWeaponFilterContradiction = "weapon_filter_contradiction";
        /// <summary>批 3 · P1-13：hands 写了且 skill_types 恰好 1 个词 —— 单双手+单种类交集过窄，技能容易「怎么打都不触发」（黄）。</summary>
        public const string YWeaponFilterTooNarrow = "weapon_filter_too_narrow";
        /// <summary>
        /// empower 窗口次数的 lint 专属 advisory 上限（<see cref="YEmpowerCountHigh"/>）：
        /// 不是运行时钳制值、也不进治理表（设计 §3.5 只要求「建议 ≤20」，零 cfg/schema 变动）；
        /// 运行时窗口本身不设上限（次数只受玩家实际攻击次数约束），这里只提醒「发数太多 ⇒ 等效强度高」。
        /// </summary>
        public const int EmpowerCountAdvisoryMax = 20;
        public const string RNestedDepth = "nested_depth";
        public const string RNestedCycle = "nested_cycle";
        public const string RNestedRefMissing = "nested_ref_missing";
        public const string RParamValueEmpty = "param_value_empty";
        public const string RParamValueNotNumber = "param_value_not_number";
        public const string RParamValueFlag = "param_value_flag";
        /// <summary>
        /// 11 refine#3：符号/枚举键取值不在值域内。词表逐族单源（本处不列名单）：
        /// PayloadSemanticsKeys（stack_mode/cleanse_tag/reaction/mark）、SkillEntityParamKeys（formation/refresh/field_tag）、
        /// SkillVanillaProjectileCatalog（prefab）。R2-C 接入同一码值的三族：
        /// C15 `stat`/`stat2`（SkillBuffVocabulary / SkillDebuffVocabulary，按效果块 kind 分供）、
        /// C23 六个目标枚举键（SkillTargetVocabulary 六个 TryParse*）、
        /// C25 `resource`/`mask`/`falloff`/`cd_scope`/`cd_op`/`cd_scope_value`。
        /// R2-D1 接入同一码值的两族：C19 `flag`（SkillCooldownFlagVocabulary）、
        /// C18 + C25 `type`（按 kind 分供：SkillBreakTerrainTypeVocabulary / SkillCleanseVocabulary / SkillDamageTypeVocabulary）。
        /// </summary>
        public const string RParamValueSymbol = "param_value_symbol";
        /// <summary>
        /// R2-D1/C20：`apply_debuff:mark=` 写了标记名但没写引爆阈值（`max_stacks`）——层数会一直累积不引爆。
        /// 标记的三个子语义键都是通用数值键换义（阈值=max_stacks / 每击层数=amount / 引爆=scale 或 value），
        /// 玩家靠猜基本猜不到；这条黄字就是把「你以为在叠上限、实际在填阈值」提前说出来。
        /// </summary>
        public const string YMarkWithoutThreshold = "mark_without_threshold";
        /// <summary>
        /// R2-D1/C20：`mark` 有阈值但既没写引爆倍率也没写引爆固伤 —— 引爆时不会造成任何伤害
        /// （消费点 DetonateMark：两者都没配就直接 return，只做层数计数）。
        /// M8-R4-d/C16：专用键是 `mark_blast_scale` / `mark_blast_flat`（旧 `value` 仍被当固伤回头兼容）。
        /// </summary>
        public const string YMarkWithoutBlast = "mark_without_blast";
        /// <summary>
        /// M8-R4-d/C16：`mark` 块上的引爆固伤仍借用减益数值键 `value`（同一个键既是减益幅度又是引爆固伤，
        /// 想单独调幅度就会顺带改爆炸强度）。**黄不红**：旧写法运行时完全合法（存量定义零变化），
        /// 只是提醒可以换成专用键分别调；已经写了任一个专用键就不再说（问题已解）。
        /// </summary>
        public const string YMarkValueDualMeaning = "mark_value_dual_meaning";
        /// <summary>
        /// 片 4c-1（Q15/D6）：`apply_debuff:stat=dot` 写了 `value` 而没写 `scale` —— dot 幅度现**统一读 scale**
        /// （与 `kind=dot` 同口径，未写 scale 回退 <see cref="SkillPayloadScaleRules.DefaultDotTickScale"/>），
        /// `value` 在 dot 上已零消费点。
        /// <para>黄不红：定义合法能存能跑（旧写法退到 0.35 缺省倍率），只是作者以为在调幅度、实际没生效。
        /// 不写 value 也不写 scale ⇒ 不报（那时作者本意就是“缺省”，与 dot 块同一口径）。</para>
        /// </summary>
        public const string YDotValueNotScale = "dot_value_not_scale";
        /// <summary>11 refine#4：语义秒数键（immune_window/first_tick_delay）超出 0..上限（单源 PayloadSemanticsKeys）。</summary>
        public const string RParamValueRange = "param_value_range";
        /// <summary>
        /// v3.2 第 2 步：`base` 属性源取值不在七词词表内（damage/dot 效果块）。
        /// 语法层已硬拒（<see cref="SkillParamRules.CheckStatBase"/>）——本红服务编辑器直构定义
        /// （不经语法层）也能当场见红。判据单源 <see cref="StatSourceVocabulary.TryParse"/>（与
        /// 语法/描述/预算/运行时同一张表，禁散写第二份）。
        /// </summary>
        public const string RParamValueInvalid = "param_value_invalid";
        /// <summary>
        /// 机制补齐波 M5-part0（P0-7）：`apply_buff:attack_charges=`（核销次数）不是合法次数——
        /// 非整数 / &lt;1 / &gt;<see cref="SkillParamRules.MaxAttackCharges"/>。
        /// **为什么不静默钳制**：次数是作者语义，写 200 次的本意几乎都是「恒效」而不是「200 次」，
        /// 默默当 99 会让他永远看不出自己写错了；也不允许显式写 0（0 只做「未声明」哨兵，写了就是无操作）。
        /// 语法层已硬拒（`SkillParamRules.TryValidatePayload` 的 CheckInteger + CheckRange）——
        /// 本红服务编辑器直构定义（不经语法层）也能当场见红；两层同读一个上限常量，禁各写一份。
        /// 黄字`charges_without_consumer`（无消费点）/ `ally_charges_unsupported`（仅自身）与红色值域同片（M5 消费语义片）：
        /// 判据单源 Core <see cref="SkillChargeRules.HasConsumer"/>（与宿主五个核销点同一张触发维表）。
        /// </summary>
        public const string RAttackChargesInvalid = "attack_charges_invalid";
        /// <summary>
        /// 机制补齐波 M5（P0-7）：`apply_buff` 写了 `attack_charges`，但该块的 `stat`（或 `stat2`）**没有消费点**
        /// —— 次数永远不会被扣，条目只能等到期（作者以为配了「3 次」，实际只是个限时 buff）。
        /// 判据单源：Core <see cref="SkillChargeRules.HasConsumer"/>（与宿主消费点同一张触发维表，禁第二份名单）。
        /// 黄不红：定义合法（能存能跑），只是作者意图没生效，必须当面说清。
        /// </summary>
        public const string YChargesWithoutConsumer = "charges_without_consumer";
        /// <summary>
        /// 机制补齐波 M5（P0-7，B6 已拍板「本批仅自身」）：次数 buff 对**远端队友**不生效——
        /// `DdApplyAllyBuff` 的 RPC 签名不带 `Charges`（扩 RPC = 换包边界，归后续单），队友侧条目退化为按时长。
        /// 黄不红：自己用起来完全正常，只是联机给队友时弱化（运行时另有一次 WARN 同口径提示）。
        /// </summary>
        public const string YAllyChargesUnsupported = "ally_charges_unsupported";
        /// <summary>07 refine#3（闸门 16801）：07 弹道参数写在不消费它的投送形态上（人被静默忽略）。</summary>
        public const string YParamNotConsumedByShape = "param_not_consumed_by_shape";

        /// <summary>
        /// C 波 S1（C10）：`reactive_window` 的 `block_stun`（盾反眩晕秒数）超过硬控上限
        /// <see cref="SkillReactiveRules.MaxBlockStunSeconds"/>。
        /// <para>黄不红：定义合法能存能跑（运行时 <see cref="SkillReactiveRules.EffectiveBlockStunSeconds"/> 会钳到上限），
        /// 但作者写的秒数**从来不会真的生效**（弹反是高频事件，超过上限会把怪物 AI 的反击窗口压死）——
        /// 这类「写了等于没写」的静默降级必须当场说清（与 `armor_break_overkill` 同范式）。</para>
        /// <para>**为什么不设红码 `block_stun_without_window`**（C 波规格 m26）：`block_stun` 已登记为
        /// `reactive_window` 的形态专属键（`s_deliveryExclusiveOwners`），写到其它投送形态在语法层就整条编译失败，
        /// 红码与归属硬拒冗余。本码只判**值**，不判形态（形态归属走单源 `IsDeliveryKeyConsumedByShape`）。</para>
        /// </summary>
        public const string YBlockStunOverCap = "block_stun_over_cap";

        // ============================================================================================
        // 片 B6-c（乙案收官）：legacy 受击面退役引导（三条黄）
        //   为什么必须是**显式特判**而不是白拿形态归属黄：`block_stun` 已在 B6-a 摘出专属表
        //   ⇒ `IsDeliveryKeyConsumedByShape` 对它恒 true，`param_not_consumed_by_shape` 再也不会报它；
        //   与 `inverse_target_scale` 先例（摘表后零黄——R4c 才补上 `legacy_key_deprecated` 黄码）不同，
        //   本片必须**主动**告诉作者新写法。
        // ============================================================================================

        /// <summary>
        /// 片 B6-c：`delivery_params.block_stun` 是 **legacy 弹反眩晕口径**（手写键）。
        /// <para>黄不红：旧用户库的 reactive_window 行仍能编译、**受击窗口上仍真生效**（ApplyReactiveWindow 读
        /// <c>DeliveryPlan.BlockStun</c> → 账本 → 弹反分支消费），新卡则统一由载荷 `apply_debuff{stat=stun}` 表达
        /// （内置 4 行的迁移器早就算成载荷了）。两条口径同时存在才是风险：一张卡两处写眩晕就是两份叠控。</para>
        /// <para>为什么需要本码：`block_stun` 已摘出形态专属表（B6-a 18→16）⇒「写错形态」不再有硬拒也不会有
        /// `param_not_consumed_by_shape`（恒 consumed=true），这条键就从所有自动提示里消失了——只能显式特判。</para>
        /// </summary>
        public const string YBlockStunDeprecated = "block_stun_deprecated";

        /// <summary>
        /// legacy 退役批·R4c（尘拍 2026-12-12 乙：永久留口 + 全标已废弃）：写了「已删机制的留口键」⇒ 黄码说清「写了不生效」。
        /// <para>黄不红：留口键在语法白名单里仍然合法（v3 冻结件与旧用户库必须能编译），但运行期**零消费**——
        /// `pattern` 散开角自动 (数量−1)×12°、反比缩放恒 1.0、跟随施法者 / 领域存续 / 固定伤害 / 每敌增幅全删。
        /// 不提示的话作者会以为还能配（与 <see cref="YBlockStunDeprecated"/> 同一范式：摘表后自动黄消失，只能显式特判）。</para>
        /// <para>负锁：`mark` / `refresh` / `max_stacks` / `scale` 是 R3 刻意保留的**活机制**（尘拍 a 案保留活机制不标废弃），
        /// 本码绝不覆盖它们——误把活键列进来 ⇒ `LegacyRetireR4cDeprecationTests` 直接红。</para>
        /// </summary>
        public const string YLegacyKeyDeprecated = "legacy_key_deprecated";

        /// <summary>
        /// 片 B6-c：`apply_buff{stat=counter_attack}`（旧反击值载体）已**不再产生反击伤害**。
        /// <para>黄不红：定义合法能存能跑，但值是死的 —— B6-b 起 <c>ApplyReactiveWindow</c> 的 counterDamage 位固定 0f
        /// （账本不写 CounterAttack），弹反分支也不再消费它（host 侧 discard）；受击投送又把 counter_attack 当账本机制载体
        /// 豁免进不了任何一批。反击已改由 `damage` 载荷在受击投送里结算。</para>
        /// <para>为什么需要本码：旧用户库最常见的写法就是「reactive_window + apply_buff{counter_attack,120}」（内置 W01/W19
        /// 改造前正是如此），端内表现从「弹反打 120」变成「弹反啥也不打」且无任何报错。</para>
        /// </summary>
        public const string YCounterAttackBuffRetired = "counter_attack_buff_retired";

        /// <summary>
        /// 片 B6-c（规格 g9）：`reactive_window=1` 配了**不支持**的载体（dash_move / channel_hold / chain / …）。
        /// <para>黄不红：语法上完全合法（修饰键跨载体共用），但受击那一刻没有引导上下文/位移意图 ⇒ 实际行为是
        /// 「瞬发执行载荷」（载体分支只认 projectile / persistent_zone）。作者以为配了冲撞/引导，端内却是原地反击。</para>
        /// <para>与适配器 chain 硬拒（m5）口径统一：工坊出料那一侧直接拒（不静默回落），手写 v3 库这一侧用黄码说清。</para>
        /// </summary>
        public const string YReactiveCarrierUnsupported = "reactive_carrier_unsupported";

        /// <summary>
        /// C 波 S3（C8）：`apply_buff:stat=hit_immune`（一次性受击免伤层）没写 `attack_charges`。
        /// <para>黄不红：定义合法能存能跑，但**那一层永远不会生效** —— 本 stat 不进
        /// <see cref="SkillChargeRules.IsLegacyChargeStat"/> 的旧三闭集（规格 §8.3-1 明文：新 stat 必须显式写
        /// `attack_charges`），没写 `attack_charges` ⇒ 条目不是次数型（Charges = 0）⇒ `HasActiveCharge` 恒 false
        /// ⇒ **既不免疫也不闪**（规格 G3：两件事同一条件）。</para>
        /// <para>与 `charges_without_consumer` 的分工：那条管「写了次数但没消费点」，本条管
        /// 「有消费点却没写次数」，两条不重叠且都只对 apply_buff 生效。</para>
        /// <para>**为什么不设红码 `blink_keys_without_hit_immune`**（规格 m27）：两个闪烁键已在语法层被
        /// <c>SkillParamRules.CheckPayloadExtensions</c> 硬拒（非 hit_immune 的 buff 写了它直接编译失败），
        /// 红码与硬拒冗余。</para>
        /// </summary>
        public const string YHitImmuneWithoutCharges = "hit_immune_without_charges";
        /// <summary>
        /// C 波 S2（C1）：`apply_buff` 块写了 `on_lethal_*`，但同一块的 `stat`/`stat2` 都不是 `death_ward`。
        /// <para>红不黄：拦截面只认账本 <see cref="StatusStat.DeathWard"/> 条目（唯一拦截点在
        /// <c>CombatPatches.PatchCombatApplyDamage.Prefix</c>），写别的属性上 ⇒ 三个键**永远不会被读**。
        /// 这与 `refresh/shatter` 写在非盾块上同族，但**不另开语法层硬拒**（规格 §1.3-5 的裁决）：
        /// 同一块只能写一对 stat/stat2，而这里「写错」是一个块级事实，红码能同时报出全部存在问题的块
        /// （硬拒只能报第一个），作者在一个回合里就能改完六条定义。</para>
        /// <para>**与 `param_not_consumed_by_kind` 的分工**：那条管「键根本不归这个 kind」，本条管
        /// 「键归 apply_buff、但本块的属性不是护印」，两条不重叠。</para>
        /// </summary>
        public const string ROnLethalKeysWithoutDeathWard = "on_lethal_keys_without_death_ward";
        /// <summary>
        /// C 波 S2（C1）：`apply_buff:stat=death_ward` 写了，但一个 `on_lethal_*` 都没写。
        /// <para>黄不红：定义完全合法且**行为与今天逐字节相同**（保底 1 血 + 既有反爆），但作者应该知道
        /// 「这条护印没有回血/清负面/冷却三件套」——库内 W11_A09a / W06_A09a 现状就是这一档（数据批才补键）。</para>
        /// </summary>
        public const string YDeathWardWithoutLethalKeys = "death_ward_without_lethal_keys";
        /// <summary>
        /// C 波 S4（C3）：`damage_redirect` 块的 `ratio ≥ 0.9` 且 `self_take_pct`（未写即 0）没留自留 ——
        /// 近乎白免伤（两变体都适用）。
        /// <para>黄不红：定义合法能存能跑（运行时按 <see cref="DamageRedirectRules.MaxRatio"/> 钳到 0.9），
        /// 但作者写的数**从来不会真的生效**，且玩法后果极大（坦克强度直接翻倍）。
        /// 这类「写了等于没写 + 强到破坏体验」的组合必须当面说清（与 `block_stun_over_cap` 同范式：只判值不判形态）。</para>
        /// <para>**为什么不设红码 `redirect_to_buildings_without_cap`**（R3 已删）：它检查的 `per_target_cap`
        /// 键已随 A3「吃满」裁决撤销；而 `redirect_key_without_kind` 也不必设——`redirect_mode` 已登记为
        /// 本 kind 的必需键，写错 kind 由 per-kind 白名单直接拒红（规格 §3.3-7 / m27 同一裁决）。</para>
        /// </summary>
        public const string YRedirectRatioExtreme = "redirect_ratio_extreme";
        /// <summary>
        /// C 波 S5（C4）：`mode=swap`（王车易位）却没写可按解的 <see cref="TraversalRules.DistanceParamKey"/>。
        /// <para>红不黄：运行时 `ResolveMaxDistance(未写/非法)` = 默认 12 米 ⇒ 作者写的「3 米内才能换」
        /// 与「30 米外才换不了」两种意图会被静默成同一个 12，而且双向落点校验也按这个数算。
        /// 这类「写了相当于没写」在联机里会表现成「离老远也能换」/「贴胶了却不换」，很难归因。</para>
        /// <para>**不双报**：`delivery=dash_move` 的缺 distance 已由 <see cref="RDeliveryRequiredKeyMissing"/>（与语法层）
        /// 红过一遍，本条只在**其余投送形态**上出——例如 `persistent_zone` / `channel_hold` + `mode=swap`：
        /// 语法层放行（那个形态不要求 distance）、运行时却真会跑 swap 分支，是最容易静默的一格。</para>
        /// </summary>
        public const string RSwapTraversalMissingDistance = "swap_traversal_missing_distance";
        /// <summary>
        /// 片 4c-2（B7）：纯地图传送（`destination_mode=to_marked_point_plain`）没配强制引导 ——
        /// 必须是 `channel_hold` + `duration ≥ 10` + 锁移动（`lock_move=1` 或 `move_policy=locked`）。
        /// <para>红不黄（设计 §17.4「保存时红码」）：plain 无轨迹、必达、零风险，−20 的定价靠 10 秒站桩当抵押；
        /// 能边跑边传或只引导 2 秒就是把定价凭空打折，且**运行时无法自报**（技能照常能放、表现也正常）。</para>
        /// <para>判据单源 = <see cref="SkillDisplacementRules.SatisfiesPlainForcedChannel"/>（与写侧自动切同一函数）。</para>
        /// </summary>
        public const string RPlainTeleportForcedChannel = "plain_teleport_forced_channel";
        /// <summary>
        /// C 波 S5（C4）：写了换位（`mode=swap`）却 `targeting=self` —— 选区永远选不到友军，
        /// 「与队友换位」这条路不可达。
        /// <para>黄不红（R3 文案订正）：定义合法能存能跑，且**不再是「永远无人可换」** —— A4 裁决后单人也会
        /// 落到「与最近敌换位」，玩法仍在；只是作者配了团队技却配了个选不到人的形态，成团时打不出来，
        /// 必须当面说清。（R2 的旧文案「永远 SelfOnly」已随 A4 失效，见规格 §4.3-7。）</para>
        /// </summary>
        public const string YSwapTargetingSelf = "swap_targeting_self";
        /// <summary>
        /// 语义荒谬收紧批 · S1（+S4 的 `apply_debuff` 半）：目标形态是「自身」、**有效立即投送**（无任何重定向逃逸）、
        /// 效果块却是敌对方向（`damage` / `dot` / `apply_debuff`）—— 效果会落在**施法者自己**身上（自伤）。
        /// <para>黄不红：自伤/自爆/以自身为代价的玩法在理论上说得通（本仓另有 cost_hp 代价机制，不冲突），
        /// 提醒比硬拦合适；且窄判据实扫内置 1082 条零命中。</para>
        /// <para>**窄判据（照 pro 设计）**：只看「有效立即投送」（<see cref="SkillTargetEffectDirectionRules.IsImmediateDelivery"/>）；
        /// empower / 受击 / dash / zone / 引导全是重定向（打被攻击者 / 打回攻击者 / 打落点 / 打进入者），一律不报 ——
        /// 内置 130 条「self × 敌对方向」都靠这条逃逸闸门放过。</para>
        /// </summary>
        public const string YSelfTargetHostileEffect = "self_target_hostile_effect";
        /// <summary>
        /// 语义荒谬收紧批 · S2（+S4 的 `apply_debuff` 半）：目标形态是「友方范围内」（`allies_radius`）、
        /// **有效立即投送**、效果块却是敌对方向（`damage` / `dot` / `apply_debuff`）—— 效果会打**队友**。
        /// <para>**红不黄（尘拍板）**：`allies_radius` 语义即「只选友方」，本仓没有任何友方伤害机制 ⇒
        /// 保存下来的结果只剩「打队友」，属必然误配，直接拦保存。</para>
        /// <para>第 2 轮尘拍板补口（同一个码）：<b>敌选区 × 生物过滤∈{友方, 全部, 驯服}也能选到友军</b>，
        /// 此时带**真伤害 / 持续伤害（damage/dot，**不含** `apply_debuff`）** 同样是把队友当敌人打 ⇒ 同判红；
        /// 为什么不含 `apply_debuff`：内置合法换位技「王车易位」（`SHARED_CASTLE`，`enemy_circle_self` +
        /// `creature_filter=friendly` + `apply_debuff taunt`）会因此被误红。</para>
        /// </summary>
        public const string RAlliesTargetHostileEffect = "allies_target_hostile_effect";
        /// <summary>
        /// 区域跟随恢复批（zone-follow §4.5，2026-12-20 尘拍板）：烟幕遮蔽域禁开「跟随施法者」—— 红不黄；
        /// 判据单源 <see cref="SkillConcealRules.IsSmokeZoneFollowForbidden"/>（工坊写侧与运行期兜底共用同一函数）。
        /// </summary>
        public const string RSmokeZoneFollowForbidden = "smoke_zone_follow_forbidden";
        /// <summary>
        /// 区域跟随恢复批（zone-follow §4.6，2026-12-20 尘拍板）：目标方式为远程选点（enemy_circle_point）时
        /// 禁止开「跟随施法者」—— 红不黄；判据单源 <see cref="ZoneFollowRules.IsRemotePointFollowForbidden"/>。
        /// </summary>
        public const string RRemotePointFollowForbidden = "remote_point_follow_forbidden";
        /// <summary>
        /// 语义荒谬收紧批 · S3：目标筛的是敌人（五种 `enemy_*` 选区 + `creature_filter` 不是 friendly/all/tamed）、
        /// **有效立即投送**、效果块是**纯友方方向**（`apply_buff` / `heal_resource` / `cleanse` 且无任何敌对方向载荷）——
        /// 效果会**给敌人加血/上增益/净化**。
        /// <para>黄不红：大概率误配，但「给敌人净化掉自己的减速」这类反直觉玩法理论上仍能自圆其说。</para>
        /// <para>**两道守卫必须写全**（否则退化成朴素谓词，会误伤内置 57 条）：
        /// ① `target_params.creature_filter ∈ {friendly, all, tamed}` 旁路（内置 40 条「enemy_circle_self + friendly」友军光环）；
        /// ② <see cref="SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload"/>（排除「减益敌人 + 增益友军」的混合战吼）。</para>
        /// </summary>
        public const string YEnemyTargetFriendlyEffect = "enemy_target_friendly_effect";
        /// <summary>
        /// 语义荒谬收紧批 · S9：同一条定义里两个效果块**完全相同**（同类型 + 同参数 + 同块级时机 + 同曲线）
        /// —— 重复添加了同一个效果。
        /// <para>黄不红：只是冗余，不是错误（能存能跑）；「同种块不同参数」合法（不同伤害类型 / 不同增益属性），
        /// 只有「完全相同块」才报（判据单源 <see cref="SkillTargetEffectDirectionRules.IsSamePayloadBlock"/>）。</para>
        /// </summary>
        public const string YDuplicatePayloadBlock = "duplicate_payload_block";
        /// <summary>
        /// C 波 S6（C6）：`foot_platform` 块的 `platform_mode` 不是 `air` / `water`。
        /// <para>红不黄：运行时 <see cref="FootPlatformRules.ResolveMode"/> 会把写错的值容错落成 `air` ——
        /// 作者以为配了水上行走，实际开了空中漫步，而且这个错误**永不自报**（能存能跑、只是行为不同）。</para>
        /// <para>语法层已用同一张词表硬拒（<c>SkillParamRules.CheckPayloadExtensions</c> 调同一个
        /// <see cref="FootPlatformRules.TryParseMode"/>）——本红服务编辑器直构定义也能当场见红，
        /// 两层共读一份词表，禁任一侧另写 case 表（与 `attack_charges_invalid` 同一造法）。</para>
        /// </summary>
        public const string RPlatformModeInvalid = "platform_mode_invalid";
        /// <summary>
        /// C 波 S6（C6）：配了 `foot_platform` 载荷，但本条定义**没开开关**（`toggle.enabled=false`）。
        /// <para>黄不红：定义合法能存能跑，但语义是「施放后凭空多一块永久跟着你的板」——
        /// 关不掉（没有开关态可退）、也不会随魂力耗尽而消失，几乎必是作者忘了配 toggle（规格 §6.3-6）。</para>
        /// </summary>
        public const string YPlatformWithoutToggle = "platform_without_toggle";
        /// <summary>
        /// C 波 S6（C7）：`air_jump_count` 不是合法段数——非整数 / &lt;1 / &gt;<see cref="AirJumpRules.MaxCount"/>。
        /// <para>红不黄（与 `attack_charges_invalid` 同口径）：段数是作者语义，写 9 段的本意是「飞行」而不是 5 段，
        /// 静默钳成 5 会让他永远看不出自己写错了。语法层已硬拒（CheckInteger 下限 1 + CheckRange 上限 5，
        /// 同一对常量）——本红服务编辑器直构定义也能当场见红。</para>
        /// </summary>
        public const string RAirJumpBadCount = "air_jump_bad_count";
        /// <summary>
        /// C 波 S6（C7）：配了 `air_jump` 载荷，但本条定义**不是开关技**。
        /// <para>黄不红：一次性技能的空中跳次数用完就永久失效（没有「关→开」把次数回满的路径，
        /// 只能靠退世界/重生），作者应知。运行时行为仍诚实：次数用完即拒（<see cref="AirJumpDenyReason.NoCharges"/>）。</para>
        /// </summary>
        public const string YAirJumpWithoutToggle = "air_jump_without_toggle";
        /// <summary>
        /// D 波 · S1：`special_handler=craft_workshop` 的定义里出现了 **非** `set_cooldown_or_flag` 的载荷。
        /// <para>红不黄：本钩子的 `Handle` 语义是「钩子独占、不跑标准载荷」（返回 true 后
        /// `SkillPrimitiveRunner.Execute` 直接早退）——所以 `damage` / `apply_buff` / `summon` 这类载荷
        /// **一个都不会执行**，作者以为配了伤害/增益，实际只是放出一句提示。这种「定义在说谎」的错误
        /// 永不自报，必须当场红。</para>
        /// </summary>
        public const string RCraftWorkshopDeadPayload = "craft_workshop_dead_payload";
        /// <summary>
        /// D 波 · S1：`special_handler=craft_workshop` 的定叉里**没有任何可识别的制作能力旗标**
        /// （单源：<see cref="CraftAutomationRules.CraftWorkshopFlagNames"/>）⇒ 施放什么都不登记。
        /// <para>黄不红：定义合法能存能跑（只出一句提示），但作者意图落空；常见成因是漏了载荷
        /// 或还在用已退役的 `dd_pending_w16_*` 旧旗标名。</para>
        /// </summary>
        public const string YCraftWorkshopNoFeature = "craft_workshop_no_feature";
        /// <summary>
        /// D 波 · S1：`special_handler=craft_workshop` 挂了**世界钩子族**的两条旗标
        /// （`w16_durability_x2` / `w16_craft_discount`）——那两条只由 `WorldHookRuntime.HandleW16` 消费，
        /// 写在 `craft_workshop` 上会被静默跳过（D2/D3 的 `special_handler` 必须是 `valheim_world_hook`）。
        /// <para>黄不红：定义合法，但两个钩子的分工被写反了，本技不会生效。</para>
        /// </summary>
        public const string YCraftWorkshopWrongFamily = "craft_workshop_wrong_family";
        /// <summary>
        /// D 波 · S1：`special_handler=craft_workshop` 但本条定义**没开开关**（`toggle.enabled=false`）。
        /// <para>黄不红：能力的活性判据是 `SkillToggleRuntime.IsActive`（关 / 魂尽 / 死亡 / 换魂 / 退世界 /
        /// 定义卸载六条白送），**不是开关技就永远不活跃** ⇒ 施放只出一句提示。与
        /// `platform_without_toggle` / `air_jump_without_toggle` 同一造法。</para>
        /// </summary>
        public const string YCraftWorkshopWithoutToggle = "craft_workshop_without_toggle";
        /// <summary>
        /// C36（28 单，F3 方案 A；R2-E1-r2/O-1 扩判据集）：`delivery_params.count` 写在 `channel_hold` 且
        /// `special_handler` 不在「读 count 的钩子」集合里 —— **键在、没人读**。
        /// 判据刻意落在 **special_handler 维度**而非投送形态维度（实测：通用引导 `DdPrimitiveChannel` 全文件不读
        /// `Delivery.Count`，读它的是钩子分支；注意通用引导是**每 tick 全周期结算**，不读 `count` 的真因是没有
        /// 载体派发器，不是「引导只结算一次」这句已被证伪的旧说法 —— 模块组装化批 B1 校正）：
        /// 若按形态判，每张新建 `channel_hold` 都会因为带 `count` 出厂即黄，与「缺省 = 旧行为」正面打架。
        /// 单源判据 = <see cref="SkillParamRules.IsDeliveryCountConsumedBy"/>（与编辑器保留键同一函数；
        /// 钩子全集以它为准，本注释不重复列名单）。
        /// </summary>
        public const string YChannelCountNotConsumed = "channel_count_not_consumed";
        public const string YParamNotConsumedByKind = "param_not_consumed_by_kind";
        /// <summary>
        /// B 波 D 片：同一技里**多个** `set_cooldown_or_flag` 块都写了 `duration`（窗口时长）。
        /// 运行时只取**第一个**带 duration 的块（单源 <see cref="HookDurationRules.FirstDeclaredPayloadDuration"/>，
        /// 确定性），后面的写了也不会生效——这是作者看得见的「写了没效果」，必须黄字说清楚。
        /// 为什么不是红：单块写法完全合法且是常态（四条内置技都是一块）；多块是真歧义，不是配错。
        /// </summary>
        public const string YHookDurationMultiFlag = "hook_duration_multi_flag";
        /// <summary>
        /// m13：`summon` 写了 `unit`（召真单位）又写 `scale` —— 真单位**不吃** `scale`（缩放原版怪会破碰撞体与动画，
        /// 与 m8 真身尺寸波同款坑），运行时会忽略它。黄字提示「删掉 scale 或改用幻影」。
        /// </summary>
        public const string YSummonScaleIgnored = "summon_scale_ignored";
        public const string YCompositionNormalized = "composition_normalized";
        public const string YCompositionMixedRecipes = "composition_mixed_recipes";
        public const string RCompositionInvalid = "composition_invalid";
        /// <summary>
        /// refine#6 P0-#1③：写了伤害组成但没写 `type`。组成各段会按自己的类型结算被动增伤（已生效），
        /// 但「技能主类型」相关的自动描述/范围类被动仍按无属性处理 —— 提示显式写 type。
        /// </summary>
        public const string YCompositionWithoutType = "composition_without_type";
        /// <summary>
        /// refine#6 P1-#3：`targeting_phase` 写在不消费它的投送形态上（一次性选目标的形态写 release/channel_start 零差异）。
        /// 形态单源：<see cref="TargetingPlan.ConsumesTargetingPhase"/>。
        /// </summary>
        public const string YTargetingPhaseNotConsumedByShape = "targeting_phase_not_consumed_by_shape";
        /// <summary>
        /// 机制补齐波 M2（P0-4 破甲）：`apply_debuff:stat=armor_break` 的 `value`（破甲幅度）不在 (0, 90] 内。
        /// **为什么不静默钳制**：运行时确实钳到 [0,90]（单源 <see cref="ArmorBreakRules.ClampPct"/>），但写 100 或 -10
        /// 的作者本意永远看不到修正后的数；且 0 在运行期等于「无效果」，必须当场说清。
        /// 区间上下限直接引用 <see cref="ArmorBreakRules"/> 常量（禁在此重抄 0/90）。
        /// </summary>
        public const string RArmorBreakPctInvalid = "armor_break_pct_invalid";
        /// <summary>机制补齐波 M2：破甲幅度顶格 = 90%（运行时钳制上限），再高无效 —— 黄提示而非红（合法但无意义）。</summary>
        public const string YArmorBreakOverkill = "armor_break_overkill";
        /// <summary>
        /// 机制补齐波 M2：破甲在**无甲目标**上转为易伤，且只作用物理四类（`blunt/slash/pierce/chop`）。
        /// 这是作者最容易漏的一层语义（默认世界 `Game.m_worldLevel = 0` ⇒ 原版根本不调 `ApplyArmor`，破甲只能走转易伤）。
        /// 文案与描述层共用 <see cref="ArmorBreakRules.ConvertsToVulnNote"/>（禁两处各写一份）。
        /// </summary>
        public const string YArmorBreakConvertsToVuln = "armor_break_converts_to_vuln";

        /// <summary>
        /// R1c/C21：效果块缺**必需键**（dot→duration、break_terrain→radius、heal_resource→resource、
        /// apply_buff/apply_debuff→stat、set_cooldown_or_flag→flag、ally_damage_share→ratio）。
        /// 语法层（`SkillParamRules.TryValidatePayload`）对这些键是硬校验，缺了整条技能编译失败、运行时加载不出；
        /// 此前 lint 无此规则 ⇒ 编辑器绿着让玩家存下一份跑不起来的定义。
        /// 键集单源 <see cref="PayloadRequiredKeys"/>（编辑器落种 + 本规则 + xUnit 三方同一张表）。
        /// </summary>
        public const string RPayloadRequiredKeyMissing = "payload_required_key_missing";

        /// <summary>
        /// 片 4a-2（A2）：效果块 `timing` 取值/适用面非法。闭集 = `on_cast` / `per_tick` / `on_end`；
        /// **`per_tick` 只允许「持续区域投送 + damage/heal_resource 块」**（每跳结算才有意义）——
        /// 写在 buff/flag 块上会每跳续杯/重放（4c-1 的三时机分派按本规则守门）。
        /// 缺键**不报**：缺键 = 运行期旧行为「每跳全量」（与显式 `on_cast` 不同语义，B-new-1）。
        /// </summary>
        public const string RPayloadTimingInvalid = "payload_timing_invalid";

        /// <summary>
        /// 片 5a/M1：效果块数量超过上限（&gt; <see cref="ForgeFieldMetaTable.MaxEffectBlocks"/>）。
        /// 上限**单源 = ForgeFieldMetaTable.MaxEffectBlocks**（= 设计 §36.1 尘拍板，schema 导出 max_effect_blocks 同源），
        /// 本规则与迁移器都不另存第二份字面量。为什么升红而不是黄：第 9 块起运行时没有语义（块数上限是体系常量），
        /// 存进库只会变成「作者看得见、玩家跑不出来」的静默失效。
        /// </summary>
        public const string RPayloadCountExceeded = "payload_count_exceeded";

        /// <summary>
        /// P2 波 · P2-5：效果块条件 <c>payloads[].condition{kind:target_debuff}</c> 的参数不可用。
        /// <para>
        /// 判据全部委托单源 <see cref="SkillPayloadConditionRules.TryParseParams"/>（与运行时同一个函数）：
        /// 缺 <c>name</c> / 词表外 / <c>min</c> 非数字或越界 ⇒ 运行时恒不满足（该块**永远不执行**）。
        /// 为何升红而不是黄：「条件写错 = 整块静默不生效」与 C21 的缺必需键同症状（作者看不到任何反馈，
        /// 只能靠端内试放看效果少了什么）。
        /// </para>
        /// </summary>
        public const string RPayloadConditionParamInvalid = "payload_condition_param_invalid";

        /// <summary>
        /// P2 波 · P2-5：<c>payloads[].condition</c> 的 <c>name</c> 在减益词表内、但今天**没有目标侧读点**
        /// （taunt / dot）。这类条件恒不可满足，不是作者笔误而是能力缺口 ⇒ 当場红字说清楚，不静默放行。
        /// 单一放行表 = <see cref="SkillPayloadConditionRules.ReadableKinds"/>（与运行时 <c>Matches</c> 同源）。
        /// </summary>
        public const string RPayloadConditionNameUnsupported = "payload_condition_name_unsupported";

        /// <summary>
        /// R2-0/F2：投送缺少**必需键**（projectile→speed、chain_jump→count、
        /// dash_move→distance、persistent_zone→duration、channel_hold→duration、reactive_window→window）。
        /// 与 C21 的 payload 域同症状：语法层（`SkillParamRules.TryValidateDeliveryParams`）硬校验，缺了整条技能
        /// 编译失败、运行时只写一条 LogWarning 后技能**静默消失**；而唯一能当场看到编译错的通道（试放）
        /// 由 cfg `显示试放按钮=false` 默认隐藏 ⇒ 编辑器一片绿就存进库了。
        /// 键集单源 <see cref="DeliveryRequiredKeys"/>（编辑器落种 + 本规则 + xUnit 三方同一张表）。
        /// </summary>
        public const string RDeliveryRequiredKeyMissing = "delivery_required_key_missing";

        /// <summary>
        /// 投送形态在语法层**要求空参数**（instant / empower），却写了 `delivery_params` —— 红。
        /// 为什么必须有这一条：语法层 `SkillParamRules.TryValidateDeliveryParams` 对这两个形态要求空字典，
        /// 写了任何键就整条技能编译失败、运行时加载不出（玩家只看到技能消失）；而在此之前 lint 全绿
        /// （C36 那条只查「必需键缺没缺」）。生产上真出过：W11-W18 落库波的
        /// `W15_A07a` / `W17_A02a` / `W17_A03a` / `W17_A09a` 四条 `instant + duration` 一路绿灯，
        /// 直到内置库快照锁编译才现形。
        /// 判据**单源转调** <see cref="SkillParamRules.AcceptsNoDeliveryParams"/>（本类不写第二份形态清单）。
        /// </summary>
        public const string RDeliveryParamsRejectedByShape = "delivery_params_rejected_by_shape";

        /// <summary>
        /// 模块组装化批 B2：引导载体修饰键（`delivery_params.channel_hold="1"`）写在**没有派发器**的载体上 —— 红。
        /// <para>为什么是红：「引导×载体」这条新组合的伤害/投送完全靠运行期逐 tick 派发器（当前只实装 projectile）；
        /// 写在区域/连锁/位移上 = 配置合法但端内按「无载体引导」直接结算，作者以为配了区域，实际拿到另一个技能
        /// （典型死配置）。语法层与适配器已在解析时拒收，本条是**绕过语法层的路**（编辑器直构 / JSON 手写 / 模板种子）
        /// 的安全网，三处同口径。</para>
        /// <para>判据单源 = <see cref="SkillChannelCarrierRules.IsChannelCarrierSupported"/>（与运行期白名单同一个函数）。</para>
        /// </summary>
        public const string RChannelCarrierNotDispatched = "channel_carrier_not_dispatched";

        /// <summary>
        /// M8-10：引导矩阵（channel.* / interrupt_matrix / 效果块 scaleByChannel）写在**非引导投送**的技能上。
        /// 语法与 schema 都合法，但运行时不读（引导矩阵只在 channel_hold 路径消费），属静默失效。
        /// 单源判据 = <see cref="SkillChannelMatrix.IsLegacy"/> + <see cref="TargetingPlan.ConsumesTargetingPhase"/> 同族形态判定。
        /// </summary>
        public const string YChannelMatrixNotConsumedByShape = "channel_matrix_not_consumed_by_shape";

        /// <summary>
        /// M8-10：`move_policy`（引导矩阵）与 `delivery_params.lock_move` 同时声明 —— 移动门单源规则取矩阵为准，
        /// `lock_move` 会被忽略（两把旋钮打架），提示改一处。
        /// </summary>
        public const string YChannelMoveGateConflict = "channel_move_gate_conflict";

        /// <summary>
        /// M8-10：`gcd`（公共冷却）已由尘拍板（2026-11-27）作为候选默认关、本阶段不实装 —— 写 true 不生效。
        /// </summary>
        public const string YGcdNotWired = "gcd_not_wired";

        // ---- 机制补齐波批 3 · S1（零新键片）：两条黄（执行面 = LintSingle，编辑器 + 入池门都跑）----
        /// <summary>
        /// 批 3 · P1-7：纯位移（`dash_move`）且无任何效果块 —— 编译已放行（<see cref="SkillPrimitivePlan.EmptyPayloadDeliveries"/>），
        /// 但作者应知道“这条技只位移、零伤害零效果”（预算伤害 0；不是漏配载荷就可能是本意）。
        /// 开关技不报（`toggle != null` 另有增益/消耗语义，空载荷不是“纯位移”）。
        /// </summary>
        public const string YPureDisplacement = "pure_displacement";

        /// <summary>
        /// 批 3 · P1-14：`apply_buff:stat=stamina_cost_pct` 的 `value ≤ -90` —— 已到系统下限（乘率钳 0.1）。
        /// 写 -100/-180 也**不会免费**（见 <see cref="CombatPipeline.StaminaCostMinMultiplier"/>）；黄不红：行为合法，只是作者的预期可能落空。
        /// </summary>
        public const string YStaminaCostFloorClamped = "stamina_cost_floor_clamped";

        /// <summary>
        /// 批 3 · S2 · P1-8：`apply_debuff` 写了 `type` 却**没写** `mark` —— `type` 在减益块上只被
        /// **mark 引爆**消费（第 4 语境）；没有 mark 就没有引爆，本键静默无效。
        /// 黄不红：减益本身照常生效（`stat/value` 正常），只是作者以为「引爆带毒伤」的预期落空。
        /// 判据单源 = 键在自己所在的 payload 参数里（`type` 是否合法已由语法层词表硬拒）。
        /// </summary>
        public const string YDebuffTypeWithoutMark = "debuff_type_without_mark";

        /// <summary>
        /// 2026-12（M8-13c G3）：`teleport_targets`（传送目标）效果块的权威执行已实装——
        /// 执行器已接 <see cref="SkillPayloadExecutor"/> 的 TeleportTargets 分支（服务器校验 → 目标 owner 客户端执行），
        /// 原「未实装」黄字（<c>teleport_targets_not_wired</c>）已于 13c 撤销；此常量不再存在（防后人复用它出新黄）。
        /// </summary>

        /// <summary>
        /// C32 控制递减（`control_dr`）**消费端 lint**（W2b-2 实装后口径）：原「未实装」黄 `control_dr_not_wired`
        /// 已随本片删除（常量不复存在，防后人复用旧文案出新黄——同 `teleport_targets_not_wired` 销账口径）。
        /// 四条新码的判据全部来自 Core 单源 <see cref="SkillControlDrRules"/>（消毒/递减/免疫零第二份）：
        /// ① <see cref="RControlDrRatioNotFinite"/> 红：ratio NaN/±Inf（`SkillDefFieldRange.Contains` 对 NaN 恒真，
        ///    既有 CheckRange 漏判；运行时回落 0 = 不递减，作者以为配了递减其实没有）；
        /// ② <see cref="RControlDrWindowNotFinite"/> 红：window NaN/±Inf（同型漏判，回落 0 = 不重置）；
        /// ③ <see cref="YControlDrNoEffect"/> 黄：enabled=true 但有效 ratio=0 且 immune_at≤0（开了等于关）；
        /// ④ <see cref="YControlDrRatioFullBlock"/> 黄：ratio=1 且 immune_at≤0（第 2 次起时长 0 = 软免控，
        ///    想吃「硬免控（连计数/免疫窗都不进）」应用 immune_at，而不是 ratio=1）。
        /// 越界（ratio&gt;1 / window&lt;0 / immune_at&lt;0）仍由既有 `CheckRange` 嵌套值域红负责（不叠第二条）。
        /// </summary>
        public const string RControlDrRatioNotFinite = "control_dr_ratio_not_finite";

        /// <summary>window NaN/±Inf（见上）。</summary>
        public const string RControlDrWindowNotFinite = "control_dr_window_not_finite";

        /// <summary>开了但无递减配置（ratio=0 且 immune_at=0）= 等价关。</summary>
        public const string YControlDrNoEffect = "control_dr_no_effect";

        /// <summary>ratio=1（第 2 次起时长 0）与 immune_at 硬免控语义重叠，提示作者拆开选一个。</summary>
        public const string YControlDrRatioFullBlock = "control_dr_ratio_full_block";

        // ---- W2b-8a：`lifetime` 是唯一的「数值或枚举」混合键（W2b-7/B9，值域单源 SkillParamRules.TryParseEnumParamValue）----
        /// <summary>红：lifetime 取值既不是数字也不是词表 token（语法层与 lint 共用同一个解析函数）。</summary>
        public const string RLifetimeValueInvalid = "lifetime_value_invalid";

        /// <summary>黄：数值 lifetime 写在持续性区域/位移投送上 —— 这两形态的运行时只读 `whileChanneling` token，数值没人读。</summary>
        public const string YLifetimeNumericIgnored = "lifetime_numeric_ignored";

        // ---- 被动入池波 · S3：被动效果容器三键的 lint 判据（passive-pool-spec §4；红黄分档 = 拍板⑤）----
        // 红：必然无感（L1）/ 效果值域 / mode×trigger 组合 / 条件值域 / 未知 scope_tag / def_version 与容器不匹配 / chance 永不动。
        // 黄：字段放错（active 带被动键）/ 白写（condition 键不被该 trigger 消费、零消费键、scope_tag 无修饰槽）/ 超上限（抗性）/ 机会率白给（含状态型 trigger 写顶层 icd）。
        // 判据全部委托 PassiveDefParamRules / PassiveSlotKeys / PassiveRowShape.ChancePct /
        // SkillV2Enums.IsPassiveTriggerAllowed 单源，禁在 lint 里另写白名单 / 值域 / 消费表（另写一份 = 「翻译层拒收而 lint 全绿」假背书）。
        /// <summary>红：被动定义 `passive_effects` 为空且无 `passive_link` ⇒ 两条通道都进不去，入池必然无感。</summary>
        public const string RPassiveEffectsRequired = "passive_effects_required";

        /// <summary>红：`passive_effects` 的键不在 35 效果键白名单里（判据源 = <see cref="PassiveDefParamRules.TryValidateEffects"/>）。</summary>
        public const string RPassiveEffectUnknownKey = "passive_effect_unknown_key";

        /// <summary>红：`passive_effects` 的值不是有限数字、写成 0，或超过该槽位的写侧声明值帽（判据源 = <see cref="PassiveDefParamRules.TryValidateEffects"/>）。</summary>
        public const string RPassiveEffectValueInvalid = "passive_effect_value_invalid";

        /// <summary>
        /// 红：`passive_effects` 的属性行数超过 <see cref="SkillParamRules.MaxPassiveEffects"/>（键数上限）。
        /// 独立码而非并进 <see cref="RPassiveEffectValueInvalid"/>：键数超限不是「某个值写错」，玩家该做的是删行，
        /// 混进值域文案会把人往「改数值」的错方向赶（与 payload 侧 <c>payload_count_exceeded</c> 同档同范式）。
        /// </summary>
        public const string RPassiveEffectCountExceeded = "passive_effect_count_exceeded";

        /// <summary>红：mode×trigger 组合不在 <see cref="SkillV2Enums.IsPassiveTriggerAllowed"/> 的允许表里（引擎按 mode 分派后等不到该 trigger）。</summary>
        public const string RPassiveModeTriggerMismatch = "passive_mode_trigger_mismatch";

        /// <summary>红：`passive_condition` 写了已顶层化的 `chance`/`icd`（判据源 = <see cref="PassiveDefParamRules.TryValidateCondition"/>）。</summary>
        public const string RPassiveConditionDuplicateSource = "passive_condition_duplicate_source";

        /// <summary>红：`passive_condition` 的键不在条件键域里（判据源 = <see cref="PassiveDefParamRules.TryValidateCondition"/>）。</summary>
        public const string RPassiveConditionUnknownKey = "passive_condition_unknown_key";

        /// <summary>红：`passive_condition` 其余值域不过（trigger=none 不收条件 / 键值域 / 标识符形态；判据源 = <see cref="PassiveDefParamRules.TryValidateCondition"/>）。</summary>
        public const string RPassiveConditionValueInvalid = "passive_condition_value_invalid";

        /// <summary>红：`scope_tag` 不在 <see cref="PassiveScopeTags"/> 18 词内（判据源 = <see cref="PassiveDefParamRules.TryValidateScopeTag"/>）。</summary>
        public const string RScopeTagUnknown = "scope_tag_unknown";

        /// <summary>红：写了被动容器但 `def_version` 低于 <see cref="PassiveDefParamRules.ContainerDefVersion"/>（老端读不出「这条需要新端」）。</summary>
        public const string RPassiveDefVersionTooLow = "passive_def_version_too_low";

        /// <summary>黄：主动定义写了被动容器三键之一（字段只对被动词条生效，运行时忽略）。</summary>
        public const string YPassiveEffectsOnActive = "passive_effects_on_active";

        /// <summary>
        /// 黄（批 C P3a，P2 并入）：**反向**——被动定义写了主动侧专属键（效果块/特殊机制/目标/投送/引导）。
        /// <para>与 <see cref="YPassiveEffectsOnActive"/> 成对：那一头查「主动写被动键」，本码查「被动写主动键」。
        /// 两侧都是「配了不生效」的诱饵，而面板现在按 type 隐掉对应行（<c>SkillForgeFieldLayering.IsVisibleForKind</c>）——
        /// 若 lint 不在另一侧提醒，作者拿着旧 JSON 改了没反应会找不到原因。</para>
        /// <para>判据只认**真的写了值**（默认值不算写）：payloads 非空 / special_handler ≠ None /
        /// targeting ≠ Self / delivery ≠ Instant / target_params、delivery_params 非空 / channel 容器非缺省。</para>
        /// </summary>
        public const string YActiveFieldsOnPassive = "active_fields_on_passive";

        /// <summary>黄：`scope_tag` 非空但效果里没有修饰槽四键之一（scope 修饰器权重恒 0 ⇒ 标签白写）。</summary>
        public const string YScopeTagWithoutModifierSlot = "scope_tag_without_modifier_slot";

        /// <summary>黄：`passive_condition` 写了当前 trigger 不消费的键（单源 <see cref="PassiveDefParamRules.IsConditionKeyConsumed"/>）。</summary>
        public const string YPassiveConditionIgnored = "passive_condition_ignored";

        /// <summary>黄：`passive_condition` 写了今日引擎零消费的键（单源 <see cref="PassiveDefParamRules.ZeroConsumedConditionKeys"/>）。</summary>
        public const string YPassiveConditionKeyNotConsumed = "passive_condition_key_not_consumed";

        /// <summary>黄：抗性槽位效果值超过当前武魂的上限（单源 <see cref="PassiveEngineRules.ResolveResistCapPct"/>，ApplyCaps 会削）。</summary>
        public const string YPassiveResistOverCap = "passive_resist_over_cap";

        // 【2026-12-25 尘拍板「撤」】旧黄码 YPassiveEffectOverBuiltinMax（"passive_effect_over_builtin_max"）已整体删除：
        // 新口径下百分比类帽放开到 100%、定值类 ×10，且超过内置最大改为**分段累进计价**（PassiveEffectRates.ProgressiveCost）
        // ⇒ 「超过内置最大」不再是错、也不必提示。此处保留墓碑注释防后人照旧设计抄回。

        /// <summary>黄：chance 写在引擎不掷点的路径上（单源 <see cref="PassiveDefParamRules.IsChanceConsumed"/>）。</summary>
        public const string YPassiveChanceUnused = "passive_chance_unused";

        /// <summary>红：chance 归一后 0%（<see cref="PassiveRowShape.ChancePct"/> 单源）
        public const string RPassiveChanceZero = "passive_chance_zero";

        /// <summary>黄：状态型 trigger 写了顶层 `icd`（单源 <see cref="PassiveEventGateRules.SupportsIcd"/>）⇒ 静默不消费。</summary>
        public const string YPassiveIcdTriggerUnsupported = "passive_icd_trigger_unsupported";

        /// <summary>
        /// MVP-0（2026-12-15 尘拍 AC-0.2）：事件型被动写 next_attack_pct —— 事件通道已不再写入该槽
        /// （ApplyEventBuffPackage 跳过），该键在事件型里目前不会产生加成。黄=提醒不禁存。
        /// 内置零命中（v4/CSV 双源扫描 0 行 ⇒ BuiltinYellowCount 132 不变）。
        /// </summary>
        public const string YPassiveEventNextAttackInactive = "passive_event_next_attack_inactive";

        // ---- W2b-8a：R-K8（F3）赋能投送与扩展机制钩子互斥 ----
        /// <summary>
        /// 红：`delivery=empower` 同时配了 `special_handler`。
        /// 因果链（实读 SkillPrimitiveRunner）：6 扩展钩子分发在投送分支**之前**（B5b 战斗 4 值硬退役后注册表只剩 6 个），钩子接管即 `return true`，
        /// 于是后面的 `case SkillDelivery.Empower` 永不执行 ⇒ 账本不 Arm（施放「上状态」的语义整条消失）。
        /// 主载荷仍会照发、预算仍按 attack_payload 折入（预算 &gt; 运行时 = 安全方向），故不是强度漏洞而是静默不一致 ⇒ 红。
        /// </summary>
        public const string REmpowerSpecialHandlerConflict = "empower_special_handler_conflict";

        // ---- melee-empower-qi：第 12 种载荷 `launch_projectile` 的四条组合语义（S1 schema 片 + S2 运行时片）。
        // 值域（speed/distance/min_distance/radius/count/pierce/direction/pattern/prefab）**不在这里**：
        // 那一层是语法层硬拒（SkillParamRules.CheckLaunchProjectileExtensions，判据单源 SkillLaunchProjectileRules），
        // 本处只补语法层答不了的「跨字段/跨定义」判据（spec §3.1.9）。
        // S2 已接执行端分支 ⇒ 临时黄 `launch_projectile_not_wired` 已全删（常量/调用/实现/文案四块，
        // 先例 = `teleport_targets_not_wired`；撤黄后基线零命中 ⇒ 零迁移）。----



        // ---- 机制补齐波批 2 · B2-1：变体组（variant_group）四码 ----
        // 强度口径：组是「同组只授一条」的授予期约束，不是保存路障。所以只有真正会让机制失真的一条是红，
        // 其余三条是黄（作者组合提示）。执行面分工（B2 教训：禁出永不触发的码）：
        //   fixed_member   = 单条（LintSingle，编辑器 + 入池门都会跑）；
        //   type_mismatch  = 库级（LintLibrary，注册表 Build 必跑）；
        //   single_member  = 库级（只在 defs.Count > 1 的整库视图判 ⇒ 无恒假黄）；
        //   cross_wuhun    = 库级（组作用域是单武魂池，跨武魂同名不同组，易误读）。

        /// <summary>
        /// 红（库级）：同一武魂池内同名变体组成员的 <see cref="SkillDefV3.Kind"/> 不一致。
        /// 为何是红：「抽主动/被动的某个变体」会被另一类型的同组成员锁死——玩家抽到前者后，后者永不发，
        /// 而两者根本不是替代关系。处置口径：**保留库内首个成员、拒收后续**（确定性，禁静默）。
        /// 若作者本意是两个不同系别的同组技，请用不同组名（文案写清，供风险⑤实施者看）。
        /// </summary>
        public const string RVariantGroupTypeMismatch = "variant_group_type_mismatch";

        /// <summary>
        /// 黄（库级）：本武魂池内同组只有 1 条定义（多半是漏挂同组兄弟 / 改名后组名写错）。
        /// **只在整库视图判**（`defs.Count > 1`）：单条视图里「组里只有我一条」必然成立，判了就是恒假黄（R1 审察 B2）。
        /// </summary>
        public const string YVariantGroupSingleMember = "variant_group_single_member";

        /// <summary>
        /// 黄（单条）：本定义 `fixed_ring ≥ 1` 且组非空。必定技**不受**组互斥（作者显式直授，被组挡 = 静默违约），
        /// 但它会占组、把同组招牌/随机变体搞没——所以只提示作者“这是有意组合吗？”，不拦授予也不拦保存。
        /// </summary>
        public const string YVariantGroupFixedMember = "variant_group_fixed_member";

        /// <summary>
        /// 黄（库级）：同一个组名出现在两个以上武魂定义上。组作用域 = 单武魂池
        /// （<see cref="SkillGrantRules.BlockedGroupsOf"/> 只在传入的那个池里比较），所以跨武魂同名**不会**互相锁死；
        /// 但作者看到同名组很容易误以为全局一组 ⇒ 提示一下（不拦）。真要跨魂共享请用共享定义（shared_for）。
        /// </summary>
        public const string YVariantGroupCrossWuhun = "variant_group_cross_wuhun";

        // ---- 机制补齐波批 2 · B2-2：共享定义（哨兵 wuhun_id + shared_for）九码 ----
        // 口径（规格 R2 §2.4 / §2.6）：**7 红 2 黄**；执行面逐码如下（禁出永不触发的码）：
        //   单条（LintSingle，编辑器 + 入池门都跑）：7 红中的 6 条 + 1 黄 single_reference；
        //   仅编辑器：requires_active（link 壳在 Build 的 LintSingle 门之前早退，入池路径到不了它 ⇒
        //            该路径的不变量原由 PassiveLinkRegistry.SharedWuhunCode 门承担；该门随 R2 联动机制删，现只剩入池面单门）；
        //   库级（LintLibrary，注册表 Build 必跑）：1 黄 local_copy。

        /// <summary>
        /// 红（单条）：`wuhun_id` = 哨兵但 <c>shared_for` 为空（或全是空白项）。
        /// 哨兵定义不进任何魂的池，没引用列表就永远抽不到（也就是今天的死定义）。
        /// </summary>
        public const string RSharedForRequired = "shared_for_required";

        /// <summary>
        /// 红（单条）：`wuhun_id` 不是哨兵但写了 <c>shared_for`。两神写法表达同一件事（本地定义 + 引用列表）必然分叉：
        /// 要么作者搞错了哨兵，要么该删本地副本改引用。
        /// </summary>
        public const string RSharedForForbidden = "shared_for_forbidden";

        /// <summary>
        /// 红（单条）：`shared_for` 里有不在册的武魂 id。**哨兵自引用也落本码**（`shared` 不在 <see cref="WuhunData.ById"/> 里）：
        /// 两码覆盖三情形（R2 审察 m4）；重复项另走 <see cref="RSharedForDuplicate"/>。
        /// </summary>
        public const string RSharedForUnknownWuhun = "shared_for_unknown_wuhun";

        /// <summary>红（单条）：`shared_for` 内同一 id 出现 ≥ 2 次（展开层会去重，但作者应知道写重了）。</summary>
        public const string RSharedForDuplicate = "shared_for_duplicate";

        /// <summary>
        /// 红（单条）：共享定义配了 `acquire_mode=fixed/manual` 或 `fixed_ring≥1`。
        /// 必定/仅直授是「每武魂」语义（哪一环、哪个魂直授），一个共享定义无法承载多个武魂的不同环序。
        /// </summary>
        public const string RSharedAcquireUnsupported = "shared_acquire_unsupported";

        /// <summary>红（单条）：共享定义 `slot != 0`。共享技不占固定槽（落槽走 <see cref="SkillSlotRules.FirstFreeNormalSlot"/>）。</summary>
        public const string RSharedSlotMustBeZero = "shared_slot_must_be_zero";

        /// <summary>
        /// 红（单条，**仅编辑器**）：`wuhun_id` = 哨兵但 `type != active`。
        /// 入池路径到不了本码：link-only 壳在 <see cref="SkillCustomGrantRegistry.Build"/> 的 LintSingle 门**之前**就早退，
        /// 普通被动在更早的 Kind 门就被拒 ⇒ 该不变量在入池面只剩单门（原第二装配点 PassiveLinkRegistry.SharedWuhunCode 随 R2 联动机制删）。
        /// </summary>
        public const string RSharedWuhunRequiresActive = "shared_wuhun_requires_active";

        /// <summary>
        /// 黄（单条）：`shared_for` 只有 1 个武魂。“共享”只服务一个魂 = 普通本地定义更直白；
        /// 但也可能是作者先试水 ⇒ 只提示，不拦（m10：本质单条判定，不进库级）。
        /// </summary>
        public const string YSharedForSingleReference = "shared_for_single_reference";

        /// <summary>
        /// 黄（库级）：某引用武魂的**展开池内**，共享定义与本地定义同名（今天 W02 的「战吼」双份）。
        /// 后果：可双授、HUD 两行同名。只提示不拦（库级判定：要看到引用魂的本地定义才判得了）。
        /// </summary>
        public const string YSharedReferenceWithLocalCopy = "shared_reference_with_local_copy";

        /// <summary>
        /// LintSingle 机读数值校验的顶层字段清单（与元数据 RangeSpec.HasNumericBounds 对齐，
        /// 由 <see cref="SelfCheck"/> 断言无缺漏/无写错，防 lint 与 schema 漂移漏校验）。
        /// min_ring / fixed_ring 由专用规则覆盖，不在本清单。
        /// </summary>
        public static readonly IReadOnlyList<string> CheckedRangeFields = new[]
        {
            "weight", "cd", "cost_spirit", "cost_stamina", "cost_hp", "charges",
            "volume", "pitch", "vfx_scale", "chance", "icd", "def_version",
            "slot", "spirit_drain_per_sec", "dmg_scale", "boost_points", "over_absorb_year"
        };

        /// <summary>由专用规则（而非 CheckRange）覆盖的顶层数值字段。</summary>
        private static readonly string[] DedicatedRuleFields = { "min_ring", "fixed_ring" };

        // ============================================================================================
        // 单定义校验
        // ============================================================================================

        /// <summary>
        /// <b>随包资产打包期门禁口径</b>（2026-12-07 门禁增强片新增，唯一工厂）：凡「检验将要发给朋友的这份 json」的调用方
        /// （`SkillBaselineGateTests` 的 F2/F6、以及以后任何内置库门禁）都必须取此函数，禁在测试里
        /// 手写 `new SkillDefLintOptions{…}`（两份手写口径一旦漂移，门禁就变成假背书）。
        /// <para><b>与作者面口径（<see cref="SkillGovernanceRules.LintOptions"/>）的三处差别，每处都写理由</b>：</para>
        /// <list type="number">
        /// <item><see cref="SkillDefLintOptions.RequireCustomSkillIdShape"/> = false：内置 id **今天**就允许基线形态
        /// （禁基线形态是 F4 的职责，不靠 lint——规格 §9.1 F4 / §9.2 L6 的分工，别在这里顺手打开）。</item>
        /// <item><see cref="SkillDefLintOptions.UnknownParamKeyIsRed"/> = true：随包资产里「谁都不读的参数键」
        /// = 数据批没改完/键名拼错，必须红（作者面保持黄，理由见该选项注释）。</item>
        /// <item>**不注入 `BudgetEstimator`/`BudgetThreshold`**：预算是 cfg 派生量（`RuntimeLimits`），
        /// 同一份数据在服主改 cfg 后黄码数会变 ⇒ 做不了「漂移即红」的基线。实测：注入预算后
        /// 515 条库黄码 143 → 221（多 78 条 `budget_over`）；本口径取 143 作登记值（F6）。
        /// **不是**说内置库不该看预算——那是服主侧运行时诊断（治理档口径）的事，不是打包期判据。</item>
        /// </list>
        /// </summary>
        public static SkillDefLintOptions PackagingGateOptions()
        {
            return new SkillDefLintOptions
            {
                RequireCustomSkillIdShape = false,
                UnknownParamKeyIsRed = true,
            };
        }

        public static SkillDefLintReport LintSingle(SkillDefV3 def, SkillDefLintOptions options = null)
        {
            var report = new SkillDefLintReport();
            if (def == null)
            {
                report.Issues.Add(new SkillDefLintIssue(RRequiredSkillId, SkillDefLintSeverity.Red, "skill_id",
                    "定义对象为空，无法校验", "传入有效的 SkillDefV3 定义"));
                return report;
            }
            options = options ?? SkillDefLintOptions.Default;

            // ---- 必填身份字段 ----
            if (string.IsNullOrEmpty(def.SkillId))
            {
                // UX 批 D-27（2026-12-15 尘拍原话）：空白态红字改指路——skill_id 只读不可手填，
                // 唯一出路是点「复制」生成 dd_custom_* 自定义 ID；旧建议句退役为空串。
                report.Issues.Add(Red(RRequiredSkillId, "skill_id",
                    "技能 ID 缺失，如果想要保存技能请点击复制",
                    ""));
            }
            // 12b2（gate-12a 观察 O-1 根因）：自定义定义写基线形态 id ⇒ 降型/归一化后与基线同形，
            // 配对会失配而静默丢定义。只在自定义库口径下判红（基线定义本来就是这个形态）。
            // 12b2-r2（gate-12b2 O-1）：判据从「已是规范形态」（IsCanonical）放宽到「能被归一化」
            // （NormalizeStrict 认得出来）——旧写法 w01_active_1 同样会被 Normalize 改写成基线 id，
            // 只认规范形态会放行它：定义一删，读档归一化就把存档里这条技改写成同槽基线技（G2 类错放）。
            else
            {
                string normalizedId = options.RequireCustomSkillIdShape
                    ? SkillIdFormat.NormalizeStrict(def.SkillId)
                    : "";
                if (normalizedId.Length > 0)
                {
                    report.Issues.Add(Red(RSkillIdBaselineShape, "skill_id",
                        "技能 ID「" + def.SkillId + "」是基线形态（{武魂}_{A|P}{两位槽位}；旧写法 {武魂}_{active|passive}_{槽位} 同属此列），"
                            + "归一化后是「" + normalizedId + "」，自定义定义这样写会与基线撞名",
                        "改成不会被归一化的自定义形态，如 dd_custom_my_skill（不要写成 w01_a03 这类基线写法）"));
                }
                // 2026-12-07 片 1′（§8 P0-1）：基线 + 变体后缀（W01_A01a）形态红——**只在用户库入口开**（旗标缺省 false）。
                // 为何不能并到上面那条：v3 内置库 1082 条 id 全部是带后缀形态，Build 吃合并池会逐条拒载 → 池清空。
                if (options.RejectBaselineVariantShape)
                {
                    // 剥后缀实现单源：算法只在 SkillIdFormat.TryStripVariantSuffix（此处只是取它的结果）。
                    string baselineId = SkillIdFormat.StripVariantSuffix(def.SkillId);
                    if (baselineId.Length > 0)
                    {
                        report.Issues.Add(Red(RSkillIdBaselineVariantShape, "skill_id",
                            "技能 ID「" + def.SkillId + "」是基线变体形态（基线 id「" + baselineId + "」+ 变体后缀字母），"
                                + "与随包内置技能同族；自定义定义这样写会被合并层当成同名而顶掉内置技能，"
                                + "且在工坊目录里会改写内置模板",
                            "改成 CUST_/dd_ 前缀的自定义形态，如 dd_custom_my_skill（不要写在 W01_A01a 这类内置 id 上）"));
                    }
                }
            }
            if (string.IsNullOrEmpty(def.WuhunId))
            {
                report.Issues.Add(Red(RRequiredWuhunId, "wuhun_id",
                    "未指定归属武魂，魂技无法挂到魂环池",
                    "建议从武魂下拉选择归属武魂"));
            }
            // ---- 机制补齐波批 2 · B2-2：共享定义（哨兵 wuhun_id + shared_for）单条八码 ----
            CheckSharedFor(def, report);
            if (string.IsNullOrEmpty(def.Name))
            {
                report.Issues.Add(Red(RRequiredName, "name",
                    "技能名缺失，玩家列表与 HUD 无法显示",
                    "建议起一个 4 字以内的名字"));
            }

            // ---- 流派（主动必填，六系） ----
            if (def.Kind == SkillDefKind.Active && string.IsNullOrEmpty(def.School))
            {
                report.Issues.Add(Red(RActiveSchoolRequired, "school",
                    "主动技必须选择流派（六系），否则无法进授予加权池",
                    "建议选择 强攻 / 敏攻 / 控制 / 防御 / 辅助 / 治疗"));
            }
            if (!string.IsNullOrEmpty(def.School))
            {
                SkillDefFieldMeta schoolMeta;
                if (SkillDefFieldMetaTable.TryGet("school", out schoolMeta) &&
                    !schoolMeta.RangeSpec.Allows(def.School))
                {
                    report.Issues.Add(Red(RSchoolInvalid, "school",
                        "流派「" + def.School + "」不在六系内",
                        "建议改为 强攻 / 敏攻 / 控制 / 防御 / 辅助 / 治疗 之一"));
                }
            }

            // ---- 枚举白名单（消费 RangeSpec.Allowed；非法取值红，与 UI 下拉同源） ----
            CheckEnumValue("type", SkillDefV3Wire.KindToWire(def.Kind), report);
            CheckEnumValue("acquire_mode", SkillDefV3Wire.AcquireToWire(def.AcquireMode), report);
            CheckEnumValue("targeting", SkillV2Enums.ToWire(def.Targeting), report);
            CheckEnumValue("delivery", SkillV2Enums.ToWire(def.Delivery), report);
            CheckEnumValue("special_handler", SkillV2Enums.ToWire(def.SpecialHandler), report);
            CheckEnumValue("mode", SkillV2Enums.ToWire(def.PassiveMode), report);
            CheckEnumValue("trigger", SkillV2Enums.ToWire(def.PassiveTrigger), report);
            if (def.Channel != null)
            {
                CheckEnumValue("channel.move_policy", def.Channel.MovePolicy, report);
                CheckEnumValue("channel.turn_policy", def.Channel.TurnPolicy, report);
                CheckEnumValue("channel.release_mode", def.Channel.ReleaseMode, report);
                if (def.Channel.Drain != null)
                {
                    CheckEnumValue("channel.drain.kind", SkillDefV3Wire.CurveToWire(def.Channel.Drain.Kind), report);
                }
            }
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null) continue;
                    CheckEnumValue("payloads[].kind", SkillV2Enums.ToWire(p.Kind), report);
                    if (p.ScaleByChannel != null)
                    {
                        CheckEnumValue("payloads[].scale_by_channel.kind", SkillDefV3Wire.CurveToWire(p.ScaleByChannel.Kind), report);
                    }
                    // P2-5：块级条件类别也过枚举白名单（词表 = SkillDefV3Wire.ConditionKindNames，与门位同一份）。
                    // 先问 Enum.IsDefined：手改 JSON 进不来非法枚举（TryEnumFrom 闭集拒收），但程序化构造可以，
                    // 而 ConditionKindToWire 对越界枚举会 throw（不能把 lint 炸穿）。
                    if (p.Condition != null && Enum.IsDefined(typeof(SkillDefConditionKind), p.Condition.Kind))
                    {
                        CheckEnumValue("payloads[].condition.kind", SkillDefV3Wire.ConditionKindToWire(p.Condition.Kind), report);
                    }
                    CheckPayloadCondition(p.Condition, i, report);
                }
            }
            if (def.PhaseHooks != null)
            {
                for (int i = 0; i < def.PhaseHooks.Count; i++)
                {
                    var h = def.PhaseHooks[i];
                    if (h == null) continue;
                    CheckEnumValue("phase_hooks[].phase", h.Phase, report);
                }
            }

            // ---- M8-04c 语义扩展字段枚举白名单（消费 RangeSpec.Allowed；非法取值红） ----
            // 武器过滤（B3/W2b-5b）：`WeaponFilterToWire` 对越界枚举**抛异常**（序列化不静默降级）⇒
            // 先问 Core 闭集再转 wire 名；越界值的红由 CheckWeaponFilterEffect 出（带 enabled 门）。
            if (def.WeaponFilter != null && SkillEmpowerRules.IsKnownWeaponFilter(def.WeaponFilter.Filter))
            {
                CheckEnumValue("weapon_filter.filter", SkillDefV3Wire.WeaponFilterToWire(def.WeaponFilter.Filter), report);
            }
            if (def.Empower != null)
            {
                CheckEnumValue("empower.window_type", SkillDefV3Wire.WindowTypeToWire(def.Empower.WindowType), report);
                CheckEnumValue("empower.repeat", SkillDefV3Wire.RepeatModeToWire(def.Empower.Repeat), report);
            }
            // ---- G21 削韧处决窗口（C3-4）：trigger 词表 / 倍率脏值·越界 / 阈值脏值·越界 / 代价脏值·零 / 未付威力 ----
            CheckFinisherWindow(def, report, !options.RequireCustomSkillIdShape, options.Limits);
            // ---- 机制补齐波批 3 · S1（零新键）：纯位移空载荷黄（P1-7）/ 体耗下限黄（P1-14）----
            CheckPureDisplacement(def, report);
            CheckStaminaCostFloor(def, report);
            // ---- 黄：批 3 · S2 · P1-8 —— apply_debuff:type 只被 mark 引爆消费，没有 mark 就是静默无效 ----
            CheckDebuffTypeWithoutMark(def, report);
            CheckToggleEffect(def, report);
            // ---- 区域跟随恢复批（zone-follow §4.5/§4.6）：烟幕域禁跟随 / 远程选点禁跟随（红不黄） ----
            CheckSmokeZoneFollow(def, report);
            CheckRemotePointFollow(def, report);

            // ---- 获取（min_ring / fixed_ring / min_year；环界从元数据 Ints(1,9)/Ints(0,9) 读，不另抄字面值） ----
            int minFloor, maxCap;
            if (!TryReadRingBounds("min_ring", out minFloor, out maxCap))
            {
                AddInternalError(report, "min_ring");
            }
            else if (def.MinRing < minFloor || def.MinRing > maxCap)
            {
                report.Issues.Add(Red(RMinRingRange, "min_ring",
                    "min_ring 取值 " + def.MinRing + " 越界（仅支持 " + minFloor + ".." + maxCap + "）",
                    "建议设为 " + minFloor + ".." + maxCap + "，第 N 环起进随机池"));
            }

            int fixedMin, fixedMax;
            if (!TryReadRingBounds("fixed_ring", out fixedMin, out fixedMax))
            {
                AddInternalError(report, "fixed_ring");
            }
            else if (def.FixedRing < fixedMin || def.FixedRing > fixedMax)
            {
                report.Issues.Add(Red(RFixedRingRange, "fixed_ring",
                    "fixed_ring 取值 " + def.FixedRing + " 越界（仅支持 " + fixedMin + ".." + fixedMax + "，0=非必定哨兵）",
                    "建议设为 " + fixedMin + ".." + fixedMax + ""));
            }
            // fixed_ring=0 是非必定哨兵（§5.1 真实环 1..9 之外），AcquireMode 口径一致：0 不计入同武魂同环必定技
            if (def.FixedRing == SkillSlotRules.TrueBodySlot)
            {
                report.Issues.Add(Red(RFixedRing7, "fixed_ring",
                    "第 " + SkillSlotRules.TrueBodySlot + " 环保留给武魂真身（零随机），必定技不能占用",
                    "建议改到 1-" + (SkillSlotRules.TrueBodySlot - 1) + " 或 " + (SkillSlotRules.TrueBodySlot + 1) + "-" + SkillSlotRules.MaxSlots + "，或设 0 取消必定"));
            }

            // ---- v3.2 第 4 步：min_year 年份门槛 ----
            // 值域（词表六档）走 CheckEnumValue 消费元数据 RangeSpec.Allowed（与 UI 下拉同源）；
            // MinYearToWire 对越界 tier 返回数字串 → 判 REnumInvalid（红）。
            CheckEnumValue("min_year", SkillDefV3Wire.MinYearToWire(def.MinYear), report);
            if (def.MinYear > 0)
            {
                string yearName = SkillDefV3Wire.MinYearToWire(def.MinYear);
                if (def.FixedRing >= 1)
                {
                    // 错失不可逆（魂环年份不可逆，v3.1 拍板 A 严格错过）：软黄提醒玩家规划吸环
                    report.Issues.Add(Yellow(YMinYearGateMiss, "min_year",
                        "此技能要求第 " + def.FixedRing + " 环 ≥ " + yearName + " 年份，请确保吸收对应年份的魂环（年份不足 = 该环严格错过，魂环年份不可逆）",
                        "吸环前确认目标环位的年份 ≥ " + yearName));
                }
                else
                {
                    // 「写了没人调」断环警示：min_year 只在必定技命中（fixed_ring≥1）时消费
                    report.Issues.Add(Yellow(YMinYearRequiresFixed, "min_year",
                        "min_year=" + yearName + " 但 fixed_ring=0（非必定技）——年份门槛只对必定技生效，此设置不会被读取",
                        "把 fixed_ring 设为 1-9 中的目标环序，或把 min_year 改回十年"));
                }
                // 与额度咬合（设计稿 §4.3 低优先级，本步不做）：min_year ≥ 万年但技能分 < 30 时
                // 提示「低强度配高年份门槛，浪费加成」——需接 SkillForgeBudget 估值，观察后决定。
            }

            // ---- C 平衡批 C3 + 紧跟小批①：零代价压力红门（RZeroCostNoPressure，2026-12-14）----
            // 判据单源 = SkillCostPressureRules.IsZeroCostNoPressure（**严·双必须**：红 ⇔ NOT(cd>0 AND 有代价)）；
            // 开关技不豁免（尘拍：ON 路径照样过冷却门与扣费）；被动不适用（判据先判 Active）；
            // 文案单源 = Localization 两键（紧跟小批归一：不再在 lint 里硬编码第二份同义文案）。
            if (IsZeroCostNoPressure(def))
            {
                report.Issues.Add(Red(RZeroCostNoPressure, "cd",
                    L.T("forge_zero_cost_no_pressure"),
                    L.T("forge_zero_cost_no_pressure_hint")));
            }

            // ---- 紧跟小批 F-2（2026-12-15）：根 spirit_drain_per_sec>0 须引导载体（RNonChannelSpiritDrain）----
            // 镜像 FourCsvValidator 对内置 active CSV 的同口径校验（非引导投送写 drain 直接 Fail）；
            // 运行期根 drain 只在引导载体（SkillChannelCarrierRules.IsChannelRow）上被消费——非引导投送写 drain
            // 是惰性假代价：手写 v3 JSON / 分享码可借它骗过零代价红门而运行期零扣费。红（不可存）。
            if (def.SpiritDrainPerSec > 0f && !SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams))
            {
                report.Issues.Add(Red(RNonChannelSpiritDrain, "spirit_drain_per_sec",
                    L.T("forge_spirit_drain_non_channel"),
                    L.T("forge_spirit_drain_non_channel_hint")));
            }

            // ---- 机读 range 数值校验（卫生债⑤：消费 SkillDefFieldMeta.RangeSpec） ----
            CheckRange("weight", def.Weight, report);
            CheckRange("cd", def.Cd, report);
            CheckRange("cost_spirit", def.CostSpirit, report);
            CheckRange("cost_stamina", def.CostStamina, report);
            CheckRange("cost_hp", def.CostHp, report);
            CheckRange("charges", def.Charges, report);
            CheckRange("volume", def.Volume, report);
            CheckRange("pitch", def.Pitch, report);
            CheckRange("vfx_scale", def.VfxScale, report);
            CheckRange("chance", def.PassiveChance, report);
            CheckRange("icd", def.PassiveIcd, report);
            CheckRange("def_version", def.DefVersion, report);
            CheckRange("slot", def.Slot, report);
            CheckRange("spirit_drain_per_sec", def.SpiritDrainPerSec, report);
            // 积分片 b（I2 甲/C6/R8）：加成项分配量 + 设计年份（MinOnly(0)；脏值统一走 CheckRange 红）
            CheckRange("boost_points", def.BoostPoints, report);
            CheckRange("over_absorb_year", def.OverAbsorbYear, report);
            // 加成项 6 选 1 词表（词表外红，与面板下拉同源 SkillBoostRules.WireNames）
            CheckEnumValue("boost_kind", SkillBoostRules.ToWire(def.BoostKind), report);
            CheckRange("dmg_scale", def.DmgScale, report);

            if (def.CostItem != null) CheckRange("cost_item.count", def.CostItem.Count, report);
            if (def.Channel != null)
            {
                CheckRange("channel.duration", def.Channel.Duration, report);
                CheckRange("channel.min", def.Channel.Min, report);
                CheckRange("channel.move_slow_mult", def.Channel.MoveSlowMult, report);
                if (def.Channel.Drain != null)
                {
                    CheckRange("channel.drain.rate", def.Channel.Drain.Rate, report);
                    CheckRange("channel.drain.cap", def.Channel.Drain.Cap, report);
                }
            }
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.ScaleByChannel == null) continue;
                    CheckRange("payloads[].scale_by_channel.rate", p.ScaleByChannel.Rate, report);
                    CheckRange("payloads[].scale_by_channel.cap", p.ScaleByChannel.Cap, report);
                }
            }
            if (def.PhaseHooks != null)
            {
                for (int i = 0; i < def.PhaseHooks.Count; i++)
                {
                    var h = def.PhaseHooks[i];
                    if (h == null) continue;
                    CheckRange("phase_hooks[].delay", h.Delay, report);
                    CheckRange("phase_hooks[].tick_interval", h.TickInterval, report);
                }
            }
            if (def.Empower != null)
            {
                CheckRange("empower.window_time", def.Empower.WindowTime, report);
                CheckRange("empower.window_count", def.Empower.WindowCount, report);
                // M4（P0-6）：载荷命中半径值域 [0, SkillEmpowerRules.HitRadiusMax]（元数据同源）。
                // 复用既有 RRangeViolation 红（CheckRange），**不新增码**：超界不会被静默吞掉，
                // 运行时另按 Resolve 钳制兜底（钳制不置脏 = 窗口照常可用）。
                CheckRange("empower.hit_radius", def.Empower.HitRadius, report);
                // 弹射链：名数值域 [0, SkillBounceRules.BounceCountMax]、半径值域 [0, SkillBounceRules.BounceRadiusMax]
                // （元数据、求值层钳制、本处三处同源常量）。同样复用 range_violation，不新增码。
                CheckRange("empower.bounce_count", def.Empower.BounceCount, report);
                CheckRange("empower.bounce_radius", def.Empower.BounceRadius, report);
                // B 波 B1：矿/石特攻倍率值域 [TerrainBonusRules.MinTerrainMult, MaxTerrainMult]。
                // 同样复用 range_violation（元数据与 <see cref="TerrainBonusRules"/> 常量同源），不新增码；
                // 运行时按 Sanitize 钳制兜底（钳制不置脏）。
                CheckRange("empower.terrain_mult", def.Empower.TerrainMult, report);
            }

            // ---- M8-R4-c-r2/G1：control_dr 三数值键值域（元数据声明 Unit/MinOnly 但嵌套键不在 SelfCheck 覆盖内；
            // 工坊面板对该组只画禁用的「专用编辑器」占位按钮、无子键输入行 ⇒ 手改 JSON 时 lint 是唯一防线） ----
            if (def.ControlDr != null)
            {
                CheckRange("control_dr.ratio", def.ControlDr.Ratio, report);
                CheckRange("control_dr.window", def.ControlDr.Window, report);
                CheckRange("control_dr.immune_at", def.ControlDr.ImmuneAt, report);
            }

            // ---- G17 嵌套子技能：递归深度 ≤2 + 禁环（直接自指/链回本定义） ----
            CheckNestedSemantics(def, report);

            // ---- 黄（随包资产口径下为红）：未消费参数键（不在白名单 = 无消费端，待实装/可能拼错；06-11 单逐项消费后转绿） ----
            CheckUnknownParamKeys("target_params", def.TargetParams, SkillParamRules.TargetParamKeys, report, options);
            CheckUnknownParamKeys("delivery_params", def.DeliveryParams, SkillParamRules.DeliveryParamKeys, report, options);
            // ---- 黄：07 弹道参数写在不会消费它的投送形态上（闸门 16801：此前静默忽略） ----
            CheckDeliveryShapeConsumption(def, report);
            // ---- 黄：C36（28 单/F3）—— channel_hold 的 count 只在配「读 count 的钩子」时有用（判据落 special_handler 维度，全集见 IsDeliveryCountConsumedBy） ----
            CheckChannelCountConsumption(def, report);
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Params == null) continue;
                    CheckUnknownParamKeys("payloads[].params", p.Params, SkillParamRules.PayloadParamKeys, report, options);
                }
            }
            // ---- 黄：G1 收口片 —— payload 参数写在不会消费它的效果块 kind 上（per-kind 放行单源） ----
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Params == null) continue;
                    CheckPayloadKindConsumption(p, report);
                    CheckSummonUnitScaleIgnored(p, report);
                }
            }
            // ---- 黄：B 波 D 片 —— 同一技多个「冷却/标记」块都写窗口时长（只取首个，确定性） ----
            CheckHookDurationMultiFlag(def, report);
            // ---- 黄：收口片 —— 伤害组成归一化提示 + 多块异配方提示 ----
            CheckCompositionHints(def, report);
            CheckCompositionWithoutType(def, report);
            CheckTargetingPhaseShapeConsumption(def, report);
            // ---- 红/黄：M2（P0-4 破甲）幅度值域 + 无甲转易伤语义提示（判据单源 ArmorBreakRules） ----
            CheckArmorBreakSemantics(def, report);
            // ---- 黄：M5（P0-7 次数核销）无消费点属性 / 次数仅自身（判据单源 SkillChargeRules） ----
            CheckAttackChargesSemantics(def, report);
            // ---- 黄：批 3 · P1-3 弩间隔豁免无次数（常驻免间隔后门提示） ----
            CheckAttackIntervalSemantics(def, report);
            // ---- 黄：批 3 · P1-4 root 幅度非满值（退化为减速/被钳提示） ----
            CheckRootSemantics(def, report);
            // ---- 红：片 3a 待办#19 —— summon 必须写 unit（工坊不再有「不写=幻影」这条路；容器全扫） ----
            CheckSummonUnitRequired(def, report);
            // ---- 黄：片 3a Q9 —— 控制型减益时长超硬控帽（同源 SkillControlDurationCaps，运行期钳最终值） ----
            CheckControlDurationOverCap(def, report);
            // ---- 黄：R2-D1/C20 —— mark 的子语义（阈值=max_stacks / 引爆=scale·value）缺一半就提醒 ----
            CheckMarkSemantics(def, report);
            // ---- 黄：片 4c-1（Q15）—— apply_debuff:stat=dot 写了 value 没写 scale（dot 幅度统一读 scale） ----
            CheckDotScaleSemantics(def, report);
            // ---- 黄：M8-10 —— 引导矩阵只被持续引导投送消费；move_policy 与 lock_move 冲突；gcd 后置未实装 ----
            CheckChannelMatrixShapeConsumption(def, report);
            CheckChannelMoveGateConflict(def, report);
            // ---- 红/黄：C 波 S5（C4）—— 换位缺 distance / 换位配 targeting=self ----
            CheckSwapSemantics(def, report);
            // ---- 黄/红：语义荒谬收紧批（S1/S2/S3/S4）—— 目标阵营 × 效果方向（仅「有效立即投送」；判据单源 SkillTargetEffectDirectionRules）----
            CheckTargetEffectDirection(def, report);
            // ---- 黄：语义荒谬收紧批（S9）—— 完全相同效果块重复 ----
            CheckDuplicatePayloadBlock(def, report);
            // ---- 红：片 4c-2（B7）—— 纯地图传送必须配强制引导 10 秒且不能移动 ----
            CheckPlainTeleportForcedChannel(def, report);
            CheckGcdNotWired(def, report);
            // ---- C32 控制递减（control_dr）消费端 lint（W2b-2）：enabled=false 一条不出，判据全来自 SkillControlDrRules ----
            CheckControlDrEffect(def, report);
            // ---- B4 赋能（empower）消费端 lint（W2b-5b）：命中钩子已实装（delivery=empower 不再“空操作”） ----
            CheckEmpowerEffect(def, report);
            // ---- B3 武器过滤（weapon_filter）消费端 lint（W2b-5b）：唯一消费域 = empower 命中钩子 ----
            CheckWeaponFilterEffect(def, report);
            // ---- 被动入池波 S3：passive_effects/passive_condition/scope_tag 三键判据（判据全委托 PassiveDefParamRules 单源）----
            CheckPassiveContainer(def, report);
            CheckLifetimeNumericIgnored(def, report);
            // ---- 红：M8-R3-c/D6 —— teleport_targets 的 destination_mode 不能是 none（四态单源） ----
            CheckTeleportTargetDestination(def, report);

            // ---- 红：参数值非数字/空值/不在值域（27i：净态 single_nuke 添加 range 不填值→试放不再「必须是数字」）
            // R2-C：值域三片同一入口 —— C15 stat 按效果块 kind 分词表 / C23 六个目标枚举键 / C25 符号键逐键值域。
            CheckParamValues("target_params", def.TargetParams, report);
            CheckParamValues("delivery_params", def.DeliveryParams, report);
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Params == null) continue;
                    CheckParamValues("payloads[].params", p.Params, report, p.Kind);
                    CheckCdScopeValue("payloads[].params", p.Params, report);
                }
            }
            // ---- 红：R1c/C21 —— 效果块缺必需键（语法层硬校验，缺了技能直接编译失败） ----
            CheckPayloadRequiredKeys(def, report);

            // ---- 红：片 4a-2（A2）—— 效果块 timing 取值/适用面（缺键不报） ----
            CheckPayloadTiming(def, report);

            // ---- 红：片 5a/M1 —— 效果块数量上限（引 ForgeFieldMetaTable.MaxEffectBlocks 单源） ----
            CheckPayloadCount(def, report);

            // ---- 红：R2-0/F2 —— 投送缺必需键（同一个症状的 delivery 域）：坏定义不再能静默存库 ----
            CheckDeliveryRequiredKeys(def, report);

            // ---- 红：形态「要求空参数」却写了参数（同一个症状的镜像面）：单源判据 AcceptsNoDeliveryParams ----
            CheckDeliveryParamsRejectedByShape(def, report);

            // ---- 红（模块组装化批 B2）：引导载体修饰键 + 无派发器载体 = 死配置（防「配得进、端内当无事发生」）----
            CheckChannelCarrierDispatchable(def, report);

            // ---- 黄：C 波 S1（C10）盾反眩晕秒数超硬控上限（运行时钳制，值与上限同源 SkillReactiveRules）----
            CheckBlockStunOverCap(def, report);

            // ---- 黄：片 B6-c —— legacy 受击面退役引导（block_stun 手写键 / counter_attack 反击块 / 不支持载体 g9）----
            CheckReactiveLegacySurfaces(def, report);

            // ---- 黄：legacy 退役批·R4c —— 已删机制的留口键（pattern/反比/跟随/领域存续/固定伤害/每敌增幅）写了不生效 ----
            CheckDeprecatedLegacyKeys(def, report);

            // ---- 黄：C 波 S3（C8）免伤层没写次数（那层永远不会生效；判据与 SkillChargeRules 同源）----
            CheckHitImmuneWithoutCharges(def, report);

            // ---- 红：C 波 S2（C1）on_lethal_* 写在非护印块上（那三键永远不会被读）----
            CheckOnLethalKeysHaveDeathWard(def, report);

            // ---- 黄：C 波 S2（C1）护印没写任何 on_lethal_*（只有 1 血保护 + 反爆，与今天一致）----
            CheckDeathWardWithoutLethalKeys(def, report);

            // ---- 黄：C 波 S4（C3）重定向比例近乎白免伤（运行时钳到 0.9；判据与钳制同源 DamageRedirectRules）----
            CheckRedirectRatioExtreme(def, report);

            // ---- 红：C 波 S6（C6）platform_mode 值域（运行时容错成 air，写错永不自报）----
            CheckPlatformModeValid(def, report);

            // ---- 黄：C 波 S6（C6）配了平台但没开开关（永久板）----
            CheckPlatformWithoutToggle(def, report);

            // ---- 红：C 波 S6（C7）air_jump_count 越界/非整（不静默钳制）----
            CheckAirJumpCountValid(def, report);

            // ---- 黄：C 波 S6（C7）配了多段跳但不是开关技（次数用完即永久失效）----
            CheckAirJumpWithoutToggle(def, report);

            // ---- D 波 · S1：制作工坊四码（红：静默丢弃载荷；黄：无能力旗标 / 挂错族 / 非开关技）----
            // 判据与宿主同源 CraftAutomationRules（旗标名单、族归属全从 Core 读，本文件不另写 case 表）。
            CheckCraftWorkshop(def, report);

            // ---- 黄：可能过强 / 提示 ----
            // UI 诚实度批（2026-12-08）：旧文案「偏大，可能过强 / 建议不超过 10」把**硬拒**说成了建议，
            // 而这四项上限在写门 SkillGovernanceRules.CheckLimits 里是**拒绝保存**的硬闸 ⇒ 文案必须说清「会被拒」。
            // 上限值单源：options.MaxDmgScale（= SkillGovernanceRules.RuntimeLimits / 治理 cfg），本文件不得出现 10/30 字面量。
            if (def.DmgScale > options.MaxDmgScale)
            {
                report.Issues.Add(Yellow(YDmgScaleHigh, "dmg_scale",
                    "伤害倍率 " + SkillParamSyntax.Fmt(def.DmgScale) + " 超过治理上限 " + SkillParamSyntax.Fmt(options.MaxDmgScale)
                    + "，保存将被拒绝（请降到上限以内）",
                    null));
            }
            // ---- 机制补齐波批 2 · B2-1：变体组单条黄 ----
            // 判据只需本定义（组名非空 + 本定义是必定技）⇒ 进 LintSingle（编辑器与入池门都跑）。
            // 不拦保存也不拦授予：必定 = 作者显式直授（与 min_ring 同款口径，见 SkillGrantRules.FindFixed 注释）。
            string variantGroup = (def.VariantGroup ?? "").Trim();
            if (variantGroup.Length > 0 && def.FixedRing >= 1)
            {
                report.Issues.Add(Yellow(YVariantGroupFixedMember, "variant_group",
                    "变体组「" + variantGroup + "」的成员同时是必定技（fixed_ring=" + def.FixedRing + "）",
                    "必定技不受组互斥限制（照常直授）但会占组；若本意是「必定一条 + 随机变体二选一」，请把随机变体的组名换掉，否则同组随机变体永不会发"));
            }

            CheckRadiusHigh(def, options, report);

            // 积分制判据（H3，2026-12-10 尘拍板 I1 乙）：G28「budget 超阈值」翻成「剩余积分 < 0」。
            // 阈值概念已退役（警告线恒 0），所以不再用 BudgetThreshold > 0 做开关——只要注入了估值器就判。
            // 【2026-12-23 尘拍板 · 积分硬上限】原「黄：仅参考，不影响保存与施放」作废 ⇒ 现为**红**：
            // 剩余积分 < 0 不可保存（CanSave=false）⇒ 工坊保存 / 投稿（治理闸 ② lint 红）/ 分享码导入
            // 三处同源拦下（编辑器/写门/入池门都注入同一个估值器 SkillForgeBudget.Score）。
            // 施放不拦（SkillSystem 只算分不拒绝；见该处注释）；存量旧负分不做迁移/豁免。
            if (options.BudgetEstimator != null)
            {
                float? budget = options.BudgetEstimator(def);
                if (budget.HasValue && budget.Value < 0f)
                {
                    // 文案锁（tests/SkillDefV3LintTests.cs，[规格同步 · 2026-12-23 积分硬上限]）：
                    // 必含 ——「剩余积分」「须 ≥ 0 才能保存」；必不含 ——「仅参考」「不影响施放」「复杂度」「超阈值」「派生预算」。
                    report.Issues.Add(Red(YBudgetOver, "budget",
                        "余额不足：剩余积分 " + SkillParamSyntax.Fmt(budget.Value) + "（须 ≥ 0 才能保存）",
                        "想留住这份强度：加 CD / 魂力或体力消耗（产分）、缩射程或张角、或降伤害倍率（耗分）"));
                }
            }

            if (!string.IsNullOrEmpty(def.Name) && def.Name.Length > HudViewModel.SkillNameMaxChars)
            {
                report.Issues.Add(Yellow(YNameTooLong, "name",
                    "名称超过 " + HudViewModel.SkillNameMaxChars + " 字，HUD 会截断显示",
                    "建议精简到 " + HudViewModel.SkillNameMaxChars + " 字以内"));
            }

            return report;
        }

        // ============================================================================================
        // 跨定义校验（自定义库；基线由调用方用 LintSingle 单独校验）
        // ============================================================================================

        // ---- 机制补齐波批 2（B2 修复）：库级判据的唯一单源 ----

        /// <summary>
        /// 库级（跨定义）判据的单源入口：入参 = 自定义定义整库，返回逐条 {SkillId, Code, Severity, Message, Suggestion}。
        /// 两个执行面（两者共用本函数，**禁**在别处再写一份跨定义判据）：
        /// <list type="number">
        /// <item><see cref="SkillCustomGrantRegistry.Build"/>：入池门，**必跑**。红 ⇒ 该 SkillId 出池 + 人话诊断；
        /// 黄 ⇒ YellowCount + 诊断（不拦）。</item>
        /// <item><see cref="LintSet"/>：`defs.Count > 1` 时并入报告（整库视图的编辑器/测试面）。</item>
        /// </list>
        /// 闸门：`enabled=false` 的定义不参与（它们根本不进池；算进来只会造出“停用一条就多一条 single_member 假黄”）。
        /// </summary>
        public static List<SkillLibraryIssue> LintLibrary(IReadOnlyList<SkillDefV3> library)
        {
            var issues = new List<SkillLibraryIssue>();
            if (library == null) return issues;
            CheckVariantGroupLibrary(library, issues);
            CheckSharedLibrary(library, issues);
            return issues;
        }

        /// <summary>
        /// 共享定义（`wuhun_id` = 哨兵 + `shared_for`）的单条判据（8 码：6 红 + 1 红**仅编辑器** + 1 黄）。
        /// 值域单源：编辑器写完不判，一律交给本函数（禁在写入口做第二份判据，否则拼错会被静默吞掉）。
        /// 执行面：<see cref="LintSingle"/> ⇒ 编辑器（LintForEdit）+ 入池门（Build）；
        /// 唯一例外是 <see cref="RSharedWuhunRequiresActive"/>：入池链上**只有 link-only 壳**在 LintSingle 之前就早退
        /// （S2 后效果型被动走 <see cref="SkillCustomGrantRegistry.AcceptEffectPassive"/>，照跑 LintSingle 单条门），
        /// 壳那条路径原由 PassiveLinkRegistry.SharedWuhunCode 在第二装配点守住；该门随 R2 联动机制删（先例 = fixed_ring=7）。
        /// </summary>
        private static void CheckSharedFor(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || report == null) return;
            string wuhunId = (def.WuhunId ?? "").Trim();
            bool isShared = string.Equals(wuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal);
            List<string> sharedFor = def.SharedFor;

            // 归一：去空白后的非空项（值域判定用归一值，报错文案保留原词 ⇒ 作者能对上自己写的那一行）。
            // 中文逗号不是分隔符（编辑器只认英文逗号）⇒ 它会成为一个完整项 ⇒ 因为不在册而报 unknown，而不是被默默吞掉。
            var items = new List<string>();
            if (sharedFor != null)
            {
                for (int i = 0; i < sharedFor.Count; i++)
                {
                    string trimmed = (sharedFor[i] ?? "").Trim();
                    if (trimmed.Length > 0) items.Add(trimmed);
                }
            }

            if (isShared && items.Count == 0)
            {
                report.Issues.Add(Red(RSharedForRequired, "shared_for",
                    "wuhun_id 是共享哨兵（" + SkillDefV3Wire.SharedWuhunId + "）但 shared_for 为空：本定义永远不会进任何魂的抽签池",
                    "请列出引用它的武魂 id（英文逗号分隔，如 W02,W05）；若本意是给单个武魂写技，请改回具体 wuhun_id 并清空 shared_for"));
            }
            if (!isShared && sharedFor != null && sharedFor.Count > 0)
            {
                report.Issues.Add(Red(RSharedForForbidden, "shared_for",
                    "wuhun_id 已固定到具体武魂（" + wuhunId + "）却配了 shared_for：本地定义与共享引用是两种互斥写法",
                    "若要跨武魂共享，请把 wuhun_id 改成共享哨兵（" + SkillDefV3Wire.SharedWuhunId
                        + "）；否则清空 shared_for（本地定义只归本武魂）"));
            }

            // 未知 id（含哨兵自引用：shared 不在 WuhunData.ById 里，两码覆盖三情形）+ 重复项
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reportedUnknown = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < items.Count; i++)
            {
                string item = items[i];
                if (WuhunData.ById(item) == null && reportedUnknown.Add(item))
                {
                    string why = string.Equals(item, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)
                        ? "（哨兵自引用：共享定义不能再引用共享哨兵）" : "";
                    report.Issues.Add(Red(RSharedForUnknownWuhun, "shared_for",
                        "shared_for 里的「" + item + "」不是已知武魂 id" + why,
                        "请改用 data/wuhun.csv 里的武魂 id（如 W01/W02…）；拼写错误会让这个引用直接失效"));
                }
                if (!seen.Add(item))
                {
                    report.Issues.Add(Red(RSharedForDuplicate, "shared_for",
                        "shared_for 里的「" + item + "」重复出现",
                        "去掉重复项（展开层会按 skill_id 去重，但重复项会让人误判引用数）"));
                }
            }

            if (!isShared) return;

            // 必定 / 仅直授是「每武魂」语义（哪一环、哪个魂直授），一个共享定义无力承载多个武魂的不同环序。
            if (def.AcquireMode == SkillDefAcquireMode.Fixed || def.AcquireMode == SkillDefAcquireMode.Manual || def.FixedRing >= 1)
            {
                report.Issues.Add(Red(RSharedAcquireUnsupported, "acquire_mode",
                    "共享定义配了必定/仅直授（acquire_mode=" + def.AcquireMode + " / fixed_ring=" + def.FixedRing + "）",
                    "共享技只能走随机抽取（acquire_mode=random 且 fixed_ring=0）；若某武魂需要必定环，请在它自己的本地定义里写"));
            }
            if (def.Slot != 0)
            {
                report.Issues.Add(Red(RSharedSlotMustBeZero, "slot",
                    "共享定义的 slot=" + def.Slot + "（必须为 0）",
                    "共享技不占固定槽：落槽由授予时的 FirstFreeNormalSlot 动态决定，把 slot 改成 0 即可"));
            }
            if (def.Kind != SkillDefKind.Active)
            {
                report.Issues.Add(Red(RSharedWuhunRequiresActive, "type",
                    "共享哨兵只支持主动技（本定义是 " + KindText(def.Kind) + "）",
                    "被动壳/普通被动请改用具体武魂 id；共享定义的展开只在主动抽签池生效"));
            }
            if (items.Count == 1)
            {
                report.Issues.Add(Yellow(YSharedForSingleReference, "shared_for",
                    "shared_for 只列了 1 个武魂（" + items[0] + "）：共享只服务一个魂时，本地定义更直白",
                    "若确实只给一个武魂，建议改回本地定义（wuhun_id=" + items[0] + "）；若后续会增加引用魂，忽略本提示"));
            }
        }

        /// <summary>
        /// 共享定义的库级黄（1 码）：某引用武魂的**展开池内**，共享定义与本地定义同名（今天 W02 的「战吼」双份）。
        /// 为何库级：要看到「引用魂自己的本地定义」才判得了。只提示不拦（可双授 + HUD 两行同名是语义重复，不是路障）。
        /// </summary>
        private static void CheckSharedLibrary(IReadOnlyList<SkillDefV3> defs, List<SkillLibraryIssue> issues)
        {
            if (defs == null || issues == null) return;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 shared = defs[i];
                if (shared == null || !shared.Enabled) continue;
                if (!string.Equals((shared.WuhunId ?? "").Trim(), SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal)) continue;
                if (shared.SharedFor == null || shared.SharedFor.Count == 0) continue;
                string sharedName = (shared.Name ?? "").Trim();
                if (sharedName.Length == 0) continue;   // 无名字判不了“同名”；缺名字由 RRequiredName 单独报
                var reportedWuhuns = new HashSet<string>(StringComparer.Ordinal);
                for (int k = 0; k < shared.SharedFor.Count; k++)
                {
                    string wuhun = (shared.SharedFor[k] ?? "").Trim();
                    if (wuhun.Length == 0 || !reportedWuhuns.Add(wuhun)) continue;
                    for (int j = 0; j < defs.Count; j++)
                    {
                        SkillDefV3 local = defs[j];
                        if (local == null || ReferenceEquals(local, shared) || !local.Enabled) continue;
                        if (!string.Equals((local.WuhunId ?? "").Trim(), wuhun, StringComparison.Ordinal)) continue;
                        if (!string.Equals((local.Name ?? "").Trim(), sharedName, StringComparison.Ordinal)) continue;
                        issues.Add(new SkillLibraryIssue(shared.SkillId, YSharedReferenceWithLocalCopy, SkillDefLintSeverity.Yellow,
                            "武魂「" + wuhun + "」的展开池内，共享定义「" + sharedName + "」与本地定义「"
                                + (local.SkillId ?? "") + "」同名",
                            "两条同名技会各占一个技能位且可双授（HUD 两行同名）：建议删掉本地副本改引用共享定义，或把 shared_for 收窄到其他武魂"));
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// 变体组的库级三码（作用域 = 单武魂池，与 <see cref="SkillGrantRules.BlockedGroupsOf"/> 同口径）：
        /// - <see cref="RVariantGroupTypeMismatch"/>（红）：同池同组内 Kind 不一致 ⇒ 记在**后出现的成员**上
        ///   （入池门按 SkillId 拒收它 = 「保留首个、拒收后续」）；
        /// - <see cref="YVariantGroupSingleMember"/>（黄）：同池同组只有 1 条；
        /// - <see cref="YVariantGroupCrossWuhun"/>（黄）：同组名跨两个以上武魂（每个组名报一条）。
        /// 确定性：遍历顺序与定义库同序，不依赖字典哈希。
        /// </summary>
        private static void CheckVariantGroupLibrary(IReadOnlyList<SkillDefV3> defs, List<SkillLibraryIssue> issues)
        {
            if (defs == null || issues == null) return;
            string[] keyOrder = new string[defs.Count];
            int keyCount = 0;
            var byPool = new Dictionary<string, List<SkillDefV3>>(StringComparer.Ordinal);
            var groupsInOrder = new List<string>();
            var wuhunsByGroup = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var firstIdByGroup = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || !def.Enabled) continue;
                string group = (def.VariantGroup ?? "").Trim();
                if (group.Length == 0) continue;
                string wuhun = (def.WuhunId ?? "").Trim();
                string key = wuhun + "\u0001" + group;   // 不可见分隔符：防 wuhun/group 自身的字符拼出假键
                List<SkillDefV3> bucket;
                if (!byPool.TryGetValue(key, out bucket))
                {
                    bucket = new List<SkillDefV3>();
                    byPool[key] = bucket;
                    keyOrder[keyCount++] = key;
                }
                bucket.Add(def);

                List<string> wuhuns;
                if (!wuhunsByGroup.TryGetValue(group, out wuhuns))
                {
                    wuhuns = new List<string>();
                    wuhunsByGroup[group] = wuhuns;
                    groupsInOrder.Add(group);
                }
                if (!wuhuns.Contains(wuhun)) wuhuns.Add(wuhun);
                if (!firstIdByGroup.ContainsKey(group)) firstIdByGroup[group] = def.SkillId ?? "";
            }

            for (int k = 0; k < keyCount; k++)
            {
                string key = keyOrder[k];
                List<SkillDefV3> bucket = byPool[key];
                int sep = key.IndexOf('\u0001');
                string wuhun = sep >= 0 ? key.Substring(0, sep) : key;
                string group = sep >= 0 ? key.Substring(sep + 1) : "";

                if (bucket.Count == 1)
                {
                    SkillDefV3 only = bucket[0];
                    issues.Add(new SkillLibraryIssue(only.SkillId, YVariantGroupSingleMember, SkillDefLintSeverity.Yellow,
                        "武魂「" + wuhun + "」的变体组「" + group + "」只有 1 条定义（同组只授一条，单条等于不分组）",
                        "若本意是「同组变体二选一」，请把同组兄弟的 variant_group 写成同一个名字；若就是单条，把 variant_group 清空以免误读"));
                    continue;
                }

                SkillDefKind firstKind = bucket[0].Kind;
                string firstId = bucket[0].SkillId ?? "";
                for (int j = 1; j < bucket.Count; j++)
                {
                    SkillDefV3 member = bucket[j];
                    if (member.Kind == firstKind) continue;
                    issues.Add(new SkillLibraryIssue(member.SkillId, RVariantGroupTypeMismatch, SkillDefLintSeverity.Red,
                        "武魂「" + wuhun + "」的变体组「" + group + "」成员类型不一致（「" + firstId + "」是 " + KindText(firstKind)
                            + "，「" + (member.SkillId ?? "") + "」是 " + KindText(member.Kind) + "）",
                        "同组只允许一种类型：请把「" + (member.SkillId ?? "") + "」改到另一个组名或改成同一类型（同组只授一条，混合类型会让另一种类型的变体永不发）"));
                }
            }

            for (int i = 0; i < groupsInOrder.Count; i++)
            {
                string group = groupsInOrder[i];
                List<string> wuhuns = wuhunsByGroup[group];
                if (wuhuns.Count < 2) continue;
                string firstId;
                if (!firstIdByGroup.TryGetValue(group, out firstId)) firstId = "";
                issues.Add(new SkillLibraryIssue(firstId, YVariantGroupCrossWuhun, SkillDefLintSeverity.Yellow,
                    "变体组名「" + group + "」出现在 " + wuhuns.Count + " 个武魂上（" + string.Join("/", wuhuns.ToArray()) + "）",
                    "组的作用域是**单个武魂池**（跨魂同名不会互相锁），但同名容易误读；若确实想跨魂共享同一技，请用共享定义（shared_for）"));
            }
        }

        private static string KindText(SkillDefKind kind)
        {
            return kind == SkillDefKind.Active ? "主动" : "被动";
        }

        public static SkillDefLintReport LintSet(IEnumerable<SkillDefV3> customDefs, ISet<string> baselineSkillIds = null, SkillDefLintOptions options = null)
        {
            var report = new SkillDefLintReport();
            if (customDefs == null) return report;

            // 一次性枚举器物化：IEnumerable 可能只可枚举一遍，二次遍历会空而漏 baseline 撞名
            var defs = new List<SkillDefV3>(customDefs);

            int minRing, maxRing;
            bool hasRingBounds = TryReadRingBounds("min_ring", out minRing, out maxRing);
            if (!hasRingBounds) AddInternalError(report, "min_ring");

            // 身份冲突两码（`duplicate_skill_id` / `duplicate_fixed`）：批 2 · 件 1 起判据与**归属**都单源在
            // LintIdentityConflicts 里（批 B 挂账 ① 销账：这两码过去是报告级、无归属 ⇒ 编辑器单条视图看不到）。
            // 本处只做 SkillLibraryIssue → SkillDefLintIssue 的并入，字段名走 FieldOfLibraryCode 单源。
            var identityIssues = LintIdentityConflicts(defs);
            for (int i = 0; i < identityIssues.Count; i++)
            {
                var issue = identityIssues[i];
                if (issue == null) continue;
                report.Issues.Add(new SkillDefLintIssue(issue.Code, issue.Severity,
                    FieldOfLibraryCode(issue.Code), issue.Message, issue.Suggestion));
            }

            if (baselineSkillIds != null)
            {
                var reportedCollision = new HashSet<string>(StringComparer.Ordinal);
                foreach (var def in defs)
                {
                    if (def == null) continue;
                    string id = def.SkillId ?? "";
                    if (string.IsNullOrEmpty(id)) continue;
                    if (baselineSkillIds.Contains(id) && reportedCollision.Add(id))
                    {
                        report.Issues.Add(Red(RSkillIdCollision, "skill_id",
                            "技能 ID「" + id + "」与基线技能撞名",
                            "自定义技能请使用 dd_custom_ 前缀命名，避免覆盖基线"));
                    }
                }
            }

            // ---- 机制补齐波批 2（B2 修复）：库级判据并入整库视图 ----
            // 闸门：defs.Count < 2 ⇒ 不判。编辑器保存路径只传本定义一份（LintForEdit 的 siblingDefs=null 分支），
            // 那时「组里只有我一条」必然成立 ⇒ 判了就全是 single_member 恒假黄（R1 审察 B2 的根因）。
            if (defs.Count > 1)
            {
                var libraryIssues = LintLibrary(defs);
                for (int i = 0; i < libraryIssues.Count; i++)
                {
                    var issue = libraryIssues[i];
                    if (issue == null) continue;
                    report.Issues.Add(new SkillDefLintIssue(issue.Code, issue.Severity,
                        FieldOfLibraryCode(issue.Code), issue.Message, issue.Suggestion));
                }
            }

            return report;
        }

        // ---- 批 2 · 件 1：身份冲突两码的带归属单源（批 B 挂账 ① 销账）----

        /// <summary>
        /// 身份冲突两码（`duplicate_skill_id` / `duplicate_fixed`）的**带归属**版本：逐条返回
        /// {SkillId, Code, Severity, Message, Suggestion}，与 <see cref="LintLibrary"/> 同形，可直接进编辑器整库视图。
        /// <para>**为何不并进 <see cref="LintLibrary"/>**：那是入池门（<c>SkillCatalog.ApplyLibraryLint</c> 与基线库整库门）
        /// 的消费口，往里加码就是改入池裁决；本件只买「编辑器看得见」。两码的闸门口径也不同——旧 <see cref="LintSet"/>
        /// 对 `enabled=false` 的定义照样判，而 <see cref="LintLibrary"/> 一律跳过停用定义。故：判据与归属单源在本函数，
        /// <see cref="LintSet"/> 与 <see cref="LibraryIssuesOf"/> 只取这一份，禁另写一份数学。</para>
        /// <para>归属口径：`duplicate_skill_id` 记在**撞车的 id 本身**（同 id 的每一份都看得到）；`duplicate_fixed`
        /// 记在**后出现的成员**（库内首个 = 保留者，多余的那几条各自可见，与 variant_group 类型冲突同范式）。
        /// 遍历顺序与定义库同序，不依赖字典哈希（确定性，测试可断言「哪一条被点名」）。</para>
        /// </summary>
        public static List<SkillLibraryIssue> LintIdentityConflicts(IReadOnlyList<SkillDefV3> defs)
        {
            var issues = new List<SkillLibraryIssue>();
            if (defs == null) return issues;

            // ---- ① skill_id 重复：按首次出现的序枚举（空 id 不冒充：那条另有必填红）----
            var idOrder = new List<string>();
            var idCount = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null) continue;
                string id = def.SkillId ?? "";
                if (id.Length == 0) continue;
                int c;
                if (idCount.TryGetValue(id, out c)) idCount[id] = c + 1;
                else { idCount[id] = 1; idOrder.Add(id); }
            }
            for (int i = 0; i < idOrder.Count; i++)
            {
                string id = idOrder[i];
                if (idCount[id] < 2) continue;
                issues.Add(new SkillLibraryIssue(id, RDuplicateSkillId, SkillDefLintSeverity.Red,
                    "技能 ID「" + id + "」重复定义",
                    "每个技能 ID 必须唯一，建议换个 dd_custom_ 前缀的新名字"));
            }

            // ---- ② 同武魂同环 ≥2 必定技（AcquireMode=Fixed 且 fixed_ring 落在真实环界；0 = 非必定哨兵不计）----
            int minRing, maxRing;
            // 元数据缺时只跳过②：internal_error 由 LintSet 统一报（本函数不造第二份诊断口径）
            if (!TryReadRingBounds("min_ring", out minRing, out maxRing)) return issues;
            var slotOrder = new List<string>();
            var slotMembers = new Dictionary<string, List<SkillDefV3>>(StringComparer.Ordinal);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.AcquireMode != SkillDefAcquireMode.Fixed) continue;
                if (def.FixedRing < minRing || def.FixedRing > maxRing) continue;
                // D26：同环必定技唯一键按 owner 分域（与 SkillCatalog.TryReserveFixedRing 同口径；空 owner 前缀仍为 "" ⇒ 老定义零变化）。
                string key = (def.OwnerId ?? "") + "|" + (def.WuhunId ?? "") + "|" + def.FixedRing.ToString(System.Globalization.CultureInfo.InvariantCulture);
                List<SkillDefV3> bucket;
                if (!slotMembers.TryGetValue(key, out bucket))
                {
                    bucket = new List<SkillDefV3>();
                    slotMembers[key] = bucket;
                    slotOrder.Add(key);
                }
                bucket.Add(def);
            }
            for (int i = 0; i < slotOrder.Count; i++)
            {
                List<SkillDefV3> bucket = slotMembers[slotOrder[i]];
                if (bucket.Count < 2) continue;
                string wuhun = bucket[0].WuhunId ?? "";
                string ring = bucket[0].FixedRing.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string message = "武魂「" + wuhun + "」第 " + ring + " 环配置了 " + bucket.Count + " 个必定技";
                // j = 0 是库内保留者（入池门「首个保留、拒收后续」同口径），j >= 1 各自带归属
                for (int j = 1; j < bucket.Count; j++)
                {
                    issues.Add(new SkillLibraryIssue(bucket[j].SkillId, RDuplicateFixed, SkillDefLintSeverity.Red,
                        message, "同武魂同环最多 1 个必定技，建议把其中多余的改为随机或换环"));
                }
            }
            return issues;
        }

        /// <summary>
        /// 库级判据按**归属**取用（批 B · 件 1：编辑器整库视图）：只返回记在 <paramref name="skillId"/> 名下的库级红黄。
        /// <para>为何要这层过滤：<see cref="LintLibrary"/> 的每条都带归属 <see cref="SkillLibraryIssue.SkillId"/>
        /// （变体组冲突记在**后出现的成员**上、共享同名黄记在共享定义上），而编辑器报告是**单条定义的视图**——
        /// 把整库条目一股脑并进来，会让「别人的组配错了」拦死「我这条」的保存（CanSave 会被别的定义污染）。</para>
        /// <para>字段名仍走 <see cref="FieldOfLibraryCode"/> 单源（variant_group / shared_for / skill_id / fixed_ring），与 LintSet 并入口径一致。</para>
        /// <para>批 2 · 件 1 起另含身份冲突两码（<see cref="RDuplicateSkillId"/> / <see cref="RDuplicateFixed"/>，单源
        /// <see cref="LintIdentityConflicts"/>）：批 B 挂账 ① 的两码终于带归属，编辑器保存/预览可见。
        /// **入池裁决一字未动**：两码不进 <see cref="LintLibrary"/>，重复 id（池内只收首份）与同环必定技
        /// （<c>TryReserveFixedRing</c> 占位冲突）仍由 Build 阶段的既存门拒收。</para>
        /// </summary>
        public static List<SkillDefLintIssue> LibraryIssuesOf(string skillId, IReadOnlyList<SkillDefV3> library)
        {
            var mine = new List<SkillDefLintIssue>();
            var all = LintLibrary(library);
            // 批 2 · 件 1：身份冲突两码按同一份归属过滤并入（批 B 挂账 ① 销账口）。
            all.AddRange(LintIdentityConflicts(library));
            string id = skillId ?? "";
            for (int i = 0; i < all.Count; i++)
            {
                var issue = all[i];
                if (issue == null) continue;
                if (!string.Equals(issue.SkillId ?? "", id, StringComparison.Ordinal)) continue;
                mine.Add(new SkillDefLintIssue(issue.Code, issue.Severity, FieldOfLibraryCode(issue.Code),
                    issue.Message, issue.Suggestion));
            }
            return mine;
        }

        /// <summary>库级码 → 关联字段名（LintSet 并入报告时用；批 2 的库级码挂在 variant_group / shared_for 上）。</summary>
        private static string FieldOfLibraryCode(string code)
        {
            if (code == RDuplicateSkillId) return "skill_id";
            if (code == RDuplicateFixed) return "fixed_ring";
            if (code == YVariantGroupSingleMember || code == RVariantGroupTypeMismatch || code == YVariantGroupCrossWuhun)
                return "variant_group";
            if (code == YSharedReferenceWithLocalCopy) return "shared_for";
            return "";
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>
        /// G21 削韧处决窗口（finisher_window）消费端 lint（C3-4）。判定材料**全部来自 Core 单源**：
        /// 消毒/钳制/诊断位 <see cref="SkillFinisherRules.Evaluate"/>、trigger 闭集
        /// <see cref="SkillFinisherRules.IsKnownTrigger"/>、代价合计 <see cref="SkillForgeBudget.FinisherCost"/>、
        /// 值域由元数据 RangeSpec 承担（hp_threshold Unit() = [0,1]、cost MinOnly(0)），本处**不重写值域判断**。
        /// <b>也不在本方法里重算总帽</b>：处决因子折入后与改造槽共用同一个 G18 目标池与同一个总帽
        /// （单源 = G18 改造槽总帽，机制已随 R2 退役），lint 再算一遍就是第二条帽线（旧 modifier_capped 黄字同已删）。
        /// 三色口径：
        ///   红 = 配了不生效 / 脏定义（trigger 越界、倍率脏、阈值脏、阈值 &gt;1、代价非有限）；
        ///   黄 = 可保存但会被钳或未付代价（倍率越界、cost=0 而倍率 &gt;1）。
        /// enabled=false（或键缺失）⇒ **一条都不报**：关着的组是旧行为（因子位级 1.0f、预算代价 0），不哨人。
        /// F12（D27 item11）：execute=false 同样一条都不报——开关关掉后（Enabled 亦拨 false）以及 F12 前旧残留
        /// （Enabled=true、Execute=false）都不再报黄/红。处决线只对 Enabled && Execute 的即死窗口生效。
        /// 阈值&gt;1 判红的口径：本字段声明为**比例**（元数据 [0,1]）；运行时 HpMatches 会把 &gt;1 当百分比理解
        /// （1.5 ⇒ 1.5%、30 ⇒ 30%），写 30 能跑但写 1.5 就是个陷阱 ⇒ 一律按声明值域红拦，建议改回 0.3 这种比例写法。
        /// </summary>
        private static void CheckFinisherWindow(SkillDefV3 def, SkillDefLintReport report, bool builtinDialect,
            SkillGovernanceLimitValues limits = null)
        {
            SkillDefFinisherWindowV3 window = def != null ? def.FinisherWindow : null;
            if (window == null || !window.Enabled || !window.Execute) return;

            // ① trigger：合法则交给通用枚举校验（消费元数据 RangeSpec.Allowed，与其它枚举同一条路）；
            //    越界枚举先挡下——FinisherTriggerToWire 对越界值直接 throw，手改/程序构造会把 LintSingle 炸穿
            //    （同 G18 modifiers[].op 的 KnownOp 守卫）。
            if (SkillFinisherRules.IsKnownTrigger(window.Trigger))
            {
                CheckEnumValue("finisher_window.trigger", SkillDefV3Wire.FinisherTriggerToWire(window.Trigger), report);
            }
            else
            {
                report.Issues.Add(Red(RFinisherTriggerInvalid, "finisher_window.trigger",
                    L.F("forge_finisher_trigger_invalid", window.Trigger.ToString()),
                    L.F("forge_finisher_trigger_invalid_hint", string.Join("/", SkillFinisherRules.TriggerNames))));
            }

            // ② 诊断位：只用 Evaluate 的计数位（目标态不参与：硬直传 false、血量 0/0 由有效值守卫判不成立，
            //    既不产生 HpMatches 调用也不影响脏值计数）。求值入口单源，禁在 lint 里另写一份消毒。
            SkillFinisherEvaluation eval = SkillFinisherRules.Evaluate(
                new SkillFinisherConfig(window.Enabled, window.Trigger, window.HpThreshold, window.Multiplier),
                false, 0f, 0f);

            if (eval.DirtyMultiplier)
            {
                report.Issues.Add(Red(RFinisherMultiplierDirty, "finisher_window.multiplier",
                    L.F("forge_finisher_multiplier_dirty", SkillParamSyntax.Fmt(window.Multiplier)),
                    L.T("forge_finisher_multiplier_dirty_hint")));
            }
            else if (eval.MultiplierClamped)
            {
                report.Issues.Add(Yellow(YFinisherMultiplierClamped, "finisher_window.multiplier",
                    L.F("forge_finisher_multiplier_clamped", SkillParamSyntax.Fmt(window.Multiplier),
                        SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMin),
                        SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMax)),
                    L.F("forge_finisher_multiplier_clamped_hint",
                        SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMin),
                        SkillParamSyntax.Fmt(SkillFinisherRules.MultiplierMax))));
            }

            // ③ 阈值：脏值红（NaN/±Inf/负值 —— 元数据 RangeSpec 对 NaN/±Inf 会静默放行，故先判脏）；
            //    干净值再走元数据 [0,1]（>1 红，理由见方法头）。
            if (eval.DirtyThreshold)
            {
                report.Issues.Add(Red(RFinisherThresholdDirty, "finisher_window.hp_threshold",
                    L.F("forge_finisher_threshold_dirty", SkillParamSyntax.Fmt(window.HpThreshold)),
                    L.T("forge_finisher_threshold_dirty_hint")));
            }
            else
            {
                CheckRange("finisher_window.hp_threshold", window.HpThreshold, report);
            }

            // ④ 代价：非有限 ⇒ 红（预算按 0 计 = 威力白送，见 SkillForgeBudget.FinisherCost）；
            //    负值走元数据 MinOnly(0) 红；clean 的 0 值另行判「未付威力」黄（仿 G18 modifier_cost_zero）。
            if (float.IsNaN(window.Cost) || float.IsInfinity(window.Cost))
            {
                report.Issues.Add(Red(RFinisherCostDirty, "finisher_window.cost",
                    L.F("forge_finisher_cost_dirty", SkillParamSyntax.Fmt(window.Cost)),
                    L.T("forge_finisher_cost_dirty_hint")));
            }
            else
            {
                CheckRange("finisher_window.cost", window.Cost, report);
                if (eval.EffectiveMultiplier > 1f && SkillForgeBudget.FinisherCost(window) <= 0f)
                {
                    report.Issues.Add(Yellow(YFinisherCostZero, "finisher_window.cost",
                        L.T("forge_finisher_cost_zero"), L.T("forge_finisher_cost_zero_hint")));
                }
            }

            // ⑤ P2-3 即死地板：execute=true 必须付够 SkillFinisherRules.ExecuteMinCost。
            //    不下推公式（即死没上界），也不看 enabled（方法入口已早退 disabled）——NaN 代价走④，不重复报。
            if (window.Execute && window.Cost < SkillFinisherRules.ExecuteMinCost)
            {
                report.Issues.Add(Red(RFinisherExecuteCostLow, "finisher_window.cost",
                    L.F("forge_finisher_execute_cost_low", SkillParamSyntax.Fmt(window.Cost),
                        SkillParamSyntax.Fmt(SkillFinisherRules.ExecuteMinCost)),
                    L.F("forge_finisher_execute_cost_low_hint",
                        SkillParamSyntax.Fmt(SkillFinisherRules.ExecuteMinCost))));
            }

            // ⑥ 2026-12-10 积分片 b（I4/C3）：处决线超群体/单体差异化治理帽——**只在非自定义方言发声**（打包/入池）。
            //    分类单源 = SkillFinisherGovernanceRules.Classify（H10 闭集，与写门/实时红字/引擎计价帽共用）。
            //    内置历史行绝不拒载：黄字只是诊断；自定义侧由写门 CheckLimits 红拒。
            //    数值配置批 a2（spec §20 E6）：帽**随 cfg**（options.Limits，与写门/编辑器同源）——服主把群体帽抬到 0.3，
            //    W05_A02a 这类内置行黄码自动消失（诊断不撒谎：运行期钳制用的是同一张帽）。
            if (builtinDialect)
            {
                float cap;
                if (SkillFinisherGovernanceRules.Exceeds(def, window.HpThreshold, limits, out cap))
                {
                    string kindName = SkillFinisherGovernanceRules.ClassName(SkillFinisherGovernanceRules.Classify(def));
                    report.Issues.Add(Yellow(YFinisherThresholdGroupCap, "finisher_window.hp_threshold",
                        L.F("forge_finisher_threshold_group_cap", SkillParamSyntax.Fmt(window.HpThreshold),
                            SkillParamSyntax.Fmt(cap), kindName),
                        L.F("forge_finisher_threshold_group_cap_hint", SkillParamSyntax.Fmt(cap), kindName)));
                }
            }
        }

        /// <summary>关闭退 CD 比的「偏高」提示线（advisory 阈值，非运行时数学；运行时只钳 [0,1]）。</summary>
        private const float ToggleHighRefundRatio = 0.7f;

        /// <summary>
        /// 批 3 · P1-14：体耗减幅的黄字阈值（-90 = 乘率 0.1 的下限位置）。
        /// 与 <see cref="CombatPipeline.StaminaCostMinMultiplier"/> 保持同源关系：-90 ⇒ 1 + (-90)/100 = 0.1。
        /// 单写常量而不是从乘率反算，是因为黄字要说「写到这个减幅就已经到底」，阈值是作者面语义。
        /// </summary>
        private const float StaminaCostFloorLintPct = -90f;

        /// <summary>
        /// 批 3 · P1-7：`dash_move` 空载荷（纯位移）黄。判据只对本定义：投送 = dash_move、无 toggle、载荷空。
        /// 放行本身已在编译门（<see cref="SkillPrimitivePlan.EmptyPayloadDeliveries"/>）；本条只负责提示「零效果」。
        /// 不报 empower：它也是空载荷承载形态，但“载荷在旁表”已有 empower_no_payload 红负责，不叠第二条。
        /// </summary>
        private static void CheckPureDisplacement(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Delivery != SkillDelivery.DashMove) return;
            if (def.Toggle != null) return;
            if (def.Payloads != null && def.Payloads.Count > 0) return;
            report.Issues.Add(Yellow(YPureDisplacement, "payloads",
                L.T("forge_pure_displacement"), L.T("forge_pure_displacement_hint")));
        }

        /// <summary>
        /// 批 3 · P1-14：`apply_buff:stat=stamina_cost_pct` 且 `value ≤ -90` ⇒ 黄（已到 10% 下限，写更低不会免费）。
        /// 判据单源：伤害/增益词表 <see cref="SkillBuffVocabulary.TryParse"/>，乘率下限 <see cref="CombatPipeline.StaminaCostMinMultiplier"/>；
        /// 禁在这里手写“10%”以外的第二份换算（文案取常量换算后百分比）。
        ///
        /// <para><b>缺口清账波 3 扩扫</b>：<see cref="StatusStat.AttackStaminaCostPct"/> 与 `stamina_cost_pct` 走**同一个**
        /// `CombatPipeline.ComputeStaminaCost` 钳制（宿主把两条先求和再钳一次），所以下限判据完全同源，一并扫。
        /// 两条分开扫而不是把「是否在本扫内」做成清单：留一份清单就会在下次新增折扣 stat 时静默漏报。</para>
        /// </summary>
        private static void CheckStaminaCostFloor(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.ApplyBuff || p.Params == null) continue;

                string statRaw;
                if (!p.Params.TryGetValue("stat", out statRaw)) continue;
                StatusStat stat;
                if (!SkillBuffVocabulary.TryParse(statRaw, out stat)) continue;
                if (stat != StatusStat.StaminaCostPct && stat != StatusStat.AttackStaminaCostPct) continue;

                string valueRaw;
                float value;
                if (!p.Params.TryGetValue("value", out valueRaw)) continue;
                if (!SkillParamSyntax.TryParseNumber(valueRaw, out value)) continue;
                if (value > StaminaCostFloorLintPct) continue;

                float floorPct = CombatPipeline.StaminaCostMinMultiplier * 100f;
                float savedPct = 100f - floorPct;
                report.Issues.Add(Yellow(YStaminaCostFloorClamped, "payloads[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].value",
                    L.F("forge_stamina_cost_floor_clamped", SkillParamSyntax.Fmt(value), SkillParamSyntax.Fmt(floorPct), SkillParamSyntax.Fmt(savedPct)),
                    L.F("forge_stamina_cost_floor_clamped_hint", SkillParamSyntax.Fmt(savedPct))));
            }
        }

        /// <summary>
        /// 批 3 · S2 · P1-8：`apply_debuff:type` 没有 `mark` 同行的黄（判据见 <see cref="YDebuffTypeWithoutMark"/>）。
        /// </summary>
        private static void CheckDebuffTypeWithoutMark(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            CheckDebuffTypeWithoutMarkIn(def.Payloads, report, "payloads[].params");
        }

        /// <summary>
        /// 单载荷集合判据（主载荷与 `empty_cast.fallback` 共用；`field` 只是路径标签）。
        /// 只认 `apply_debuff`：`type` 在别的 kind 上是别的语境（cleanse=净化范围 / break_terrain=地形类型 /
        /// damage·dot=伤害类型），那些语境不需要 mark，谈不上「误用」。
        /// </summary>
        private static void CheckDebuffTypeWithoutMarkIn(IList<SkillDefPayloadV3> payloads, SkillDefLintReport report, string field)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                var p = payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyDebuff) continue;
                if (!p.Params.ContainsKey("type")) continue;
                if (p.Params.ContainsKey("mark")) continue;   // 空值 mark 由 RParamValueEmpty 负责，这里只管「有没有」
                report.Issues.Add(Yellow(YDebuffTypeWithoutMark, field,
                    L.T("forge_debuff_type_without_mark"),
                    L.T("forge_debuff_type_without_mark_hint")));
            }
        }

        /// <summary>
        /// G45 开关技（C2-2）：toggle 八码。判据材料全部来自 Core 单源 <see cref="SkillToggleRules.ToConfig"/>
        /// / <see cref="SkillToggleRules.ClampOffCdRatio"/>（钳制 / 脏值 / 中性方向），本处**零第二份值域数学**：
        ///   · 无 toggle / enabled=false ⇒ 一条不出（缺省零哨）；
        ///   · drain 非有限或负 ⇒ 红 toggle_drain_invalid；
        ///   · drain_resource 越出 hp/spirit/stamina 三词闭集 ⇒ 红 toggle_drain_resource_invalid
        ///     （JSON 读侧已拒收；此处为纵深防御，覆盖程序构造 / 手工 setter / 将来扩枚举时的手改对象）；
        ///   · 无 drain 且无 max_duration 且开启费（魂/体/血）全 0 且 ON 载荷含 apply_buff ⇒ 黄 toggle_free_permanent；
        ///   · 有 drain 但无 max_duration ⇒ 黄 toggle_unlimited_drain（预算只计 1s，如实披露低估）；
        ///   · off_cd_ratio：=1 ⇒ 黄 toggle_full_refund；脏值/越界或 0.7&lt;ratio&lt;1 ⇒ 黄 toggle_off_refund_high。
        ///     **两码互斥**（同一事实不叠两条）：=1 只报 full_refund，脏/越界只报 off_refund_high；
        ///   · segments.count&gt;1 ⇒ 黄 toggle_segments_conflict（语义冲突，诊断性提示）；
        ///   · delivery=channel_hold ⇒ **红** toggle_channel_conflict（开关态不服务引导投送 ⇒ 开启态永远不会建立、
        ///     该定义必为死配置；不允许保存。改法见 hint：delivery 改 instant + apply_buff/max_duration 表达持续效果）。
        /// 刻意**不**消费 <see cref="SkillTogglePayloadRegistry.PlanOf"/>：lint 跑在编辑中的未保存定义上，
        /// 旁表此时本就为空（加载期才注册）⇒ 用它判会全量误报；off_payloads 的编译诊断归加载期 built.Diagnostics。
        /// </summary>
        private static void CheckToggleEffect(SkillDefV3 def, SkillDefLintReport report)
        {
            SkillDefToggleV3 toggle = def != null ? def.Toggle : null;
            if (toggle == null || !toggle.Enabled) return;

            SkillToggleSpec spec = SkillToggleRules.ToConfig(toggle);
            if (spec == null || !spec.Openable) return;

            // ① drain 脏值（红）：NaN / ±Inf / 负。运行时按 0 回落 ⇒ 作者的「持续消耗」白写。
            if (spec.DrainDirty)
            {
                report.Issues.Add(Red(RToggleDrainInvalid, "toggle.drain_per_sec",
                    L.F("forge_toggle_drain_invalid", SkillParamSyntax.Fmt(toggle.DrainPerSec)),
                    L.T("forge_toggle_drain_invalid_hint")));
            }

            // ② 资源维越界（红）：三词闭集之外的枚举值。
            if (!IsKnownToggleResource(toggle.DrainResource))
            {
                report.Issues.Add(Red(RToggleDrainResourceInvalid, "toggle.drain_resource",
                    L.F("forge_toggle_drain_resource_invalid", toggle.DrainResource.ToString()),
                    L.F("forge_toggle_drain_resource_invalid_hint", string.Join("/", SkillResourceVocabulary.Names))));
            }

            // ③ 零成本永久增益（黄）：无消耗 + 无时限 + 开启费全 0 + ON 真的给增益（纯伤害开关不报）。
            if (!spec.HasDrain && !spec.HasMaxDuration && OpeningCostIsZero(def) && HasApplyBuffPayload(def))
            {
                report.Issues.Add(Yellow(YToggleFreePermanent, "toggle",
                    L.T("forge_toggle_free_permanent"), L.T("forge_toggle_free_permanent_hint")));
            }

            // ④ 无限持续（黄）：有 drain 却无 max_duration ⇒ 预算只计 1s，系统性低估。
            if (spec.HasDrain && !spec.HasMaxDuration)
            {
                report.Issues.Add(Yellow(YToggleUnlimitedDrain, "toggle.max_duration",
                    L.T("forge_toggle_unlimited_drain"), L.T("forge_toggle_unlimited_drain_hint")));
            }

            // ⑤ 退 CD 比：=1 与「偏高/越界」两码互斥（同一事实不叠两条）。
            if (!spec.OffCdRatioDirty && spec.OffCdRatio >= SkillToggleRules.OffCdRatioMax)
            {
                report.Issues.Add(Yellow(YToggleFullRefund, "toggle.off_cd_ratio",
                    L.T("forge_toggle_full_refund"), L.T("forge_toggle_full_refund_hint")));
            }
            else if (spec.OffCdRatioDirty || spec.OffCdRatio > ToggleHighRefundRatio)
            {
                report.Issues.Add(Yellow(YToggleOffRefundHigh, "toggle.off_cd_ratio",
                    L.F("forge_toggle_off_refund_high", SkillParamSyntax.Fmt(toggle.OffCdRatio),
                        SkillParamSyntax.Fmt(spec.OffCdRatio)),
                    L.F("forge_toggle_off_refund_high_hint", SkillParamSyntax.Fmt(SkillToggleRules.MinOnSeconds))));
            }

            // ⑥（段互斥黄）随 G42 segments 机制退役一并删除（legacy 退役批·R2）。

            // ⑦ 与引导投送互斥（红＝不允许保存；尘 2026-12-04 夜拍板）：channel_hold 分支在 Enter 之前 return
            //    ⇒ 开关态永远开不起来，该定义必为死配置（开关态不服务引导投送，开启态永远不会建立）。
            //    模块组装化批 B2：引导修饰键（`delivery_params.channel_hold=1`，载体可以是 projectile）同属引导
            //    ⇒ 同一条红码（否则新编码的引导×开关能一路绿灯存库 = 死配置漏网）。
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams))
            {
                report.Issues.Add(Red(RToggleChannelConflict, "toggle",
                    L.T("forge_toggle_channel_conflict"), L.T("forge_toggle_channel_conflict_hint")));
            }

            // ⑧ 最短维持超过最长维持（黄，批 3 · P1-5）：min_on &gt; max_duration（且 max_duration&gt;0）
            //    ⇒ 永远关不掉（只能在 max_duration 自然到期时退出），作者大概率把两个字段写反了。
            if (spec.MinOnSeconds > 0f && spec.HasMaxDuration && spec.MinOnSeconds > spec.MaxDuration)
            {
                report.Issues.Add(Yellow(YToggleMinOnExceedsMax, "toggle.min_on",
                    L.F("forge_toggle_min_on_exceeds_max",
                        SkillParamSyntax.Fmt(toggle.MinOnSeconds), SkillParamSyntax.Fmt(toggle.MaxDuration)),
                    L.T("forge_toggle_min_on_exceeds_max_hint")));
            }
        }

        // ⑨ 终局收口（2026-12-15 尘拍板）：已删除死代码 `ResourceBudgetWeight(SkillResourceKind)`。
        // 该函数原本是 resource_convert_cheap 黄码的「权重向积分引擎问」单源探针；该黄码已随 R2 资源互换
        // 机制退役（2026-12-10 H2），函数全仓零调用者；计价缺口批（2026-12-15 P1=(c)）后一次性魂/体/血改产分型
        // ⇒ 探针 margin 恒负、钳位恒返回 0（已失去意义）。删除不涉及任何 lint 码常量（它是函数不是码）。

        /// <summary>三词闭集判定（零第二份词表：问枚举自身是否定义了该成员）。</summary>
        private static bool IsKnownToggleResource(SkillResourceKind resource)
        {
            return Enum.IsDefined(typeof(SkillResourceKind), resource);
        }

        /// <summary>开启费（魂/体/血）是否全 0（零成本判据之一）。</summary>
        private static bool OpeningCostIsZero(SkillDefV3 def)
        {
            if (def == null) return true;
            return def.CostSpirit <= 0f && def.CostStamina <= 0f && def.CostHp <= 0f;
        }

        /// <summary>
        /// 零代价压力判据（红码 <see cref="RZeroCostNoPressure"/> 的公开入口）——
        /// **实现单源已迁至 <see cref="SkillCostPressureRules.IsZeroCostNoPressure"/>**（严·双必须谓词 +
        /// 持续扣 drain 面 + 一次性/物品）。本方法只转调，保留既有调用面（模板种子 / xUnit / 回归锁）。
        /// </summary>
        public static bool IsZeroCostNoPressure(SkillDefV3 def)
        {
            return SkillCostPressureRules.IsZeroCostNoPressure(def);
        }

        /// <summary>cost_item 是否算「有代价」（prefab 非空且数量 &gt; 0）——转调单源 <see cref="SkillCostPressureRules.HasCostItem"/>。</summary>
        public static bool HasCostItem(SkillDefV3 def)
        {
            return SkillCostPressureRules.HasCostItem(def);
        }

        /// <summary>ON 载荷（= 技能本体 payloads）是否含 apply_buff（纯增益开关的判据）。</summary>
        private static bool HasApplyBuffPayload(SkillDefV3 def)
        {
            if (def == null || def.Payloads == null) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p != null && p.Kind == SkillPayloadKind.ApplyBuff) return true;
            }
            return false;
        }

        private static SkillDefLintIssue Red(string code, string field, string message, string suggestion)
        {
            return Issue(code, SkillDefLintSeverity.Red, field, message, suggestion);
        }

        private static SkillDefLintIssue Yellow(string code, string field, string message, string suggestion)
        {
            return Issue(code, SkillDefLintSeverity.Yellow, field, message, suggestion);
        }

        /// <summary>
        /// 严重度可变的唯一构造点（本片新增）：<see cref="YUnknownParamKey"/> 在内置库口径下要升红，
        /// 而判据（白名单查表）与文案必须仍是同一份 ⇒ 只把「严重度」抽成参数，禁另写一条红码分支。
        /// </summary>
        private static SkillDefLintIssue Issue(string code, SkillDefLintSeverity severity, string field, string message, string suggestion)
        {
            return new SkillDefLintIssue(code, severity, field, message, suggestion);
        }

        /// <summary>机读 range 数值校验：字段取值越界 → 红，建议值取自元数据 Range 展示串。字段名写错不再静默，记内部错误。</summary>
        private static void CheckRange(string field, float value, SkillDefLintReport report)
        {
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta) || !meta.RangeSpec.HasNumericBounds)
            {
                AddInternalError(report, field);
                return;
            }
            if (meta.RangeSpec.Contains(value)) return;
            report.Issues.Add(Red(RRangeViolation, field,
                "「" + field + "」取值 " + SkillParamSyntax.Fmt(value) + " 超出允许范围",
                "建议设为 " + meta.Range));
        }

        /// <summary>枚举白名单校验：消费元数据 RangeSpec.Allowed，非法取值红；空值 = 未设置，不判。</summary>
        private static void CheckEnumValue(string field, string wireValue, SkillDefLintReport report)
        {
            if (string.IsNullOrEmpty(wireValue)) return;
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta))
            {
                AddInternalError(report, field);
                return;
            }
            if (meta.RangeSpec.Allowed.Count == 0) return; // 自由文本，无白名单
            if (meta.RangeSpec.Allows(wireValue)) return;
            report.Issues.Add(Red(REnumInvalid, field,
                "字段「" + field + "」取值「" + wireValue + "」不在允许值内",
                "建议设为 " + meta.Range));
        }

        /// <summary>
        /// P2 波 · P2-5：效果块级条件 <c>payloads[i].condition{kind:target_debuff}</c> 的参数校验。
        /// <para>
        /// 判据全部委托运行时单源 <see cref="SkillPayloadConditionRules.TryParseParams"/>（同一函数，禁第二套词表）：
        /// 参数坏 ⇒ 运行时恒不满足（整块静默不生效）⇒ 红；参数合法但 name 无目标侧读点
        /// （taunt / dot）⇒ 同样恒不满足 ⇒ 另一条红（能力缺口而非笔误，文案分开说）。
        /// </para>
        /// <para>非 <c>target_debuff</c> 的块级条件今天仍是零消费的遗留字段，本片不判（不改变它们的存在语义）。</para>
        /// <para>
        /// 本检查只跑**主载荷表** <c>def.Payloads</c>：<c>empower.attack_payload</c> / <c>empty_cast.fallback</c> /
        /// <c>toggle.off_payloads</c> 三份旁表里的条件同样会被运行时消费（承接已同片打通），
        /// 但它们的参数校验归后续片（与 C8 <c>CheckHitImmuneWithoutCharges</c> 的「本波不扩」同惯例）。
        /// </para>
        /// </summary>
        private static void CheckPayloadCondition(SkillDefConditionV3 cond, int index, SkillDefLintReport report)
        {
            if (cond == null || cond.Kind != SkillDefConditionKind.TargetDebuff) return;
            string field = "payloads[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].condition.params";

            SkillDebuffKind kind;
            float minPct;
            string error;
            if (!SkillPayloadConditionRules.TryParseParams(cond, out kind, out minPct, out error))
            {
                report.Issues.Add(Red(RPayloadConditionParamInvalid, field, error,
                    "按 name=减益名[,min=幅度百分比] 填写（name 合法值：" + SkillDebuffVocabulary.WireList + "）"));
                return;
            }

            if (!SkillPayloadConditionRules.IsReadable(kind))
            {
                report.Issues.Add(Red(RPayloadConditionNameUnsupported, field,
                    "目标减益「" + SkillDebuffVocabulary.ToWire(kind) + "」今天没有目标侧读点（可读："
                    + SkillPayloadConditionRules.ReadableWireList + "）⇒ 该条件恒不满足，这个效果块永远不会执行",
                    "改用可读的减益名（" + SkillPayloadConditionRules.ReadableWireList + "），或删掉这条条件"));
            }
        }

        private static bool HasGateParam(SkillDefConditionV3 c, string key)
        {
            if (c == null || c.Params == null || key == null) return false;
            string v;
            return c.Params.TryGetValue(key, out v) && v != null && v.Trim().Length > 0;
        }

        /// <summary>未消费参数键黄警告：不在对应白名单里的键 = 无消费端（待实装/可能拼错）。</summary>
        /// <summary>
        /// 07 refine#3（闸门 16801）：投送参数写在**不会消费它**的投送形态上 —— 语法合法、计划也能编译，
        /// 但运行时根本不会读（例如 `channel_hold` 上写 `gravity=1`），以前既不报也不黄，属于静默失效。
        /// 形状归属单源在 <see cref="SkillParamRules.IsDeliveryKeyConsumedByShape"/>（与运行期消费同一张表）。
        /// </summary>
        private static void CheckDeliveryShapeConsumption(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;
            foreach (var kv in def.DeliveryParams)
            {
                if (SkillParamRules.IsDeliveryKeyConsumedByShape(def.Delivery, kv.Key)) continue;
                string consumer = SkillParamRules.DeliveryKeyConsumedShapeLabel(kv.Key);
                report.Issues.Add(Yellow(YParamNotConsumedByShape, "delivery_params",
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」只在「" + consumer
                    + "」投送里生效，当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                    + "」，写在这里运行时会忽略它",
                    "删掉该参数键，或把投送形态换成「" + consumer + "」"));
            }
        }

        /// <summary>
        /// C 波 S3（C8）：`apply_buff:stat=hit_immune`（或 stat2）没写 `attack_charges` ⇒ 黄
        /// <see cref="YHitImmuneWithoutCharges"/>。
        /// <para>判据刻意**只看次数有没有真实值**（与 `CheckAttackIntervalSemantics` 同一口径：写了但 &lt;1 的无效值等
        /// 于没写），并不重复判值域——非整数/越界已由红 `attack_charges_invalid` 与语法层拒收接管。</para>
        /// <para>只判主载荷表：`empty_cast.fallback` 与主载荷同一套运行时口径，本波不扩（与 M2/M5 同惯例）。</para>
        /// </summary>
        private static void CheckHitImmuneWithoutCharges(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                if (!HasHitImmuneStat(p.Params, "stat") && !HasHitImmuneStat(p.Params, "stat2")) continue;

                string rawCharges;
                float charges;
                bool hasCharges = p.Params.TryGetValue(SkillParamRules.AttackChargesKey, out rawCharges)
                    && SkillParamSyntax.TryParseNumber(rawCharges ?? "", out charges) && charges >= 1f;
                if (hasCharges) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Yellow(YHitImmuneWithoutCharges, field,
                    blockLabel + "授了「" + SkillForgeFieldLabels.Stat(BlinkOnHitRules.HitImmuneWireName)
                    + "」但没写「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                    + "」：这一层永远不会生效（不免伤也不闪）",
                    "加上 " + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                    + "（层数 = 次数，典型 1~2）"));
            }
        }

        /// <summary>该块的 stat/stat2 里有没有 hit_immune（线上名判定，词表单源）。</summary>
        private static bool HasHitImmuneStat(Dictionary<string, string> parameters, string key)
        {
            string raw;
            if (!parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            StatusStat stat;
            if (!SkillBuffVocabulary.TryParse(raw, out stat)) return false;
            return stat == StatusStat.HitImmune;
        }

        /// <summary>该块的 stat/stat2 里有没有 death_ward（线上名判定，词表单源）。</summary>
        private static bool HasDeathWardStat(Dictionary<string, string> parameters, string key)
        {
            string raw;
            if (!parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            StatusStat stat;
            if (!SkillBuffVocabulary.TryParse(raw, out stat)) return false;
            return stat == StatusStat.DeathWard;
        }

        /// <summary>
        /// C 波 S2（C1）：`apply_buff` 写了 `on_lethal_*` 但本块两个属性都不是 `death_ward` ⇒ 红
        /// <see cref="ROnLethalKeysWithoutDeathWard"/>。
        /// <para>判据与运行时同一维：只有护印条目会被拦截面读到（<c>PatchCombatApplyDamage.Prefix</c> 先问
        /// <c>HasActiveCharge(StatusStat.DeathWard)</c>），而 profile 的写入点只在 `stat=death_ward` 分支——
        /// 写在别的 stat 上不是「弱一点」，是完全没有消费者。</para>
        /// <para>只判主载荷表（与 `CheckHitImmuneWithoutCharges` 同惯例：`empty_cast.fallback` 不扩判）。</para>
        /// </summary>
        private static void CheckOnLethalKeysHaveDeathWard(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                if (!HasOnLethalKey(p.Params)) continue;
                if (HasDeathWardStat(p.Params, "stat") || HasDeathWardStat(p.Params, "stat2")) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Red(ROnLethalKeysWithoutDeathWard, field,
                    blockLabel + "写了免死触发键「"
                    + SkillForgeFieldLabels.ParamKeyWithWire(DeathWardSaveRules.OnLethalHealPctKey) + "」族，"
                    + "但本块的属性不是「"
                    + SkillForgeFieldLabels.Stat(SkillBuffVocabulary.ToWire(StatusStat.DeathWard)) + "」：这三个键只由护印落账那一条分支登记",
                    "把本块改成 stat=" + SkillBuffVocabulary.ToWire(StatusStat.DeathWard)
                    + "（或把 on_lethal_* 三键移到护印块上）"));
            }
        }

        /// <summary>
        /// C 波 S2（C1）：`apply_buff:stat=death_ward` 一个 `on_lethal_*` 都没写 ⇒ 黄
        /// <see cref="YDeathWardWithoutLethalKeys"/>。
        /// <para>黄不红：这就是今天的库内现状（W11_A09a / W06_A09a），行为完全合法且逐字节旧行为；
        /// 但作者应该知道这条护印只有「1 血 + 反爆」，没有回血/清负面/冷却。</para>
        /// </summary>
        private static void CheckDeathWardWithoutLethalKeys(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                if (!HasDeathWardStat(p.Params, "stat") && !HasDeathWardStat(p.Params, "stat2")) continue;
                if (HasOnLethalKey(p.Params)) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Yellow(YDeathWardWithoutLethalKeys, field,
                    blockLabel + "授了「" + SkillForgeFieldLabels.Stat(SkillBuffVocabulary.ToWire(StatusStat.DeathWard))
                    + "」但没写任何「" + SkillForgeFieldLabels.ParamKeyWithWire(DeathWardSaveRules.OnLethalHealPctKey)
                    + "」族键：触发时只有保底 1 血 + 反爆，不回血、不清负面、不进冷却",
                    "想补三件套就写 " + DeathWardSaveRules.OnLethalHealPctKey + " / "
                    + DeathWardSaveRules.OnLethalCleanseKey + " / " + DeathWardSaveRules.OnLethalCooldownKey));
            }
        }

        /// <summary>三个免死触发键里写了任意一个。</summary>
        private static bool HasOnLethalKey(Dictionary<string, string> parameters)
        {
            return parameters.ContainsKey(DeathWardSaveRules.OnLethalHealPctKey)
                || parameters.ContainsKey(DeathWardSaveRules.OnLethalCleanseKey)
                || parameters.ContainsKey(DeathWardSaveRules.OnLethalCooldownKey);
        }

        /// <summary>
        /// C 波 S4（C3）：`damage_redirect` 的 `ratio ≥ 0.9` 且没留自留（`self_take_pct` 缺省 0）⇒ 黄 `redirect_ratio_extreme`。
        /// <para>**只判值不判形态**（同 `block_stun_over_cap` 口径）：两变体都适用——怪变体是「0.9 转出去 + 自己只吃 10%」，
        /// 建筑变体是「1.0 转出去 + 自己 0」，两者在玩家观感上是同一件事（几乎不掉血），所以共用一条提示。</para>
        /// <para>区间判据单源 <see cref="DamageRedirectRules.MaxRatio"/>（与运行时钳制同一个常量）：
        /// 本码触发 = 「运行时会把你的数改小」的那一批定义，所以文案必须说「会被钳」而不是「非法」。
        /// 非数字/缺键在语法层与运行时分头拒（`CheckPayloadExtensions` / 效果块编译），本码解析不出就静默跳过。</para>
        /// </summary>
        private static void CheckRedirectRatioExtreme(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null || def.Payloads.Count == 0) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.DamageRedirect || p.Params == null) continue;

                string ratioRaw;
                if (!p.Params.TryGetValue(DamageRedirectRules.RatioKey, out ratioRaw)) continue;
                float ratio;
                if (!SkillParamSyntax.TryParseNumber(ratioRaw ?? "", out ratio)) continue;
                if (ratio < DamageRedirectRules.MaxRatio) continue;

                float selfTake;
                string selfTakeRaw;
                if (p.Params.TryGetValue(DamageRedirectRules.SelfTakePctKey, out selfTakeRaw))
                {
                    if (!SkillParamSyntax.TryParseNumber(selfTakeRaw ?? "", out selfTake)) continue;   // 非数字归语法层红
                }
                else
                {
                    selfTake = DamageRedirectRules.MinSelfTakePct;   // 未写 = 0 = 全额转出去
                }
                if (selfTake > DamageRedirectRules.MinSelfTakePct) continue;   // 留了自留 ⇒ 不是白免伤，不提示

                string subject = "第 " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个效果块";
                report.Issues.Add(Yellow(YRedirectRatioExtreme, "payloads[].params",
                    subject + "的「" + SkillForgeFieldLabels.ParamKeyWithWire(DamageRedirectRules.RatioKey) + "」写了 "
                    + SkillParamSyntax.Fmt(ratio) + "，且没给自己留伤害（"
                    + SkillForgeFieldLabels.ParamKeyWithWire(DamageRedirectRules.SelfTakePctKey) + " 未写 = 0）",
                    "运行时会把转移比例钳到 " + SkillParamSyntax.Fmt(DamageRedirectRules.MaxRatio)
                    + "（写更大的数不会更免伤）；想保留强度请降低 ratio（如 0.6），或给建筑变体留一点自留（self_take_pct>0）"));
            }
        }

        /// <summary>
        /// C 波 · S6 · C6：`foot_platform` 块的 `platform_mode` 写了但不在 {air, water} 词表 ⇒ 红
        /// <see cref="RPlatformModeInvalid"/>。
        /// <para>为什么红：运行时 <see cref="FootPlatformRules.ResolveMode"/> 会把写错的值静默容错成 air——
        /// 作者以为配了水上行走，实际开了空中漫步，且这个错误**永不自报**（能存能跑、只是行为不同）。</para>
        /// <para>语法层已用同一张词表硬拒（CheckPayloadExtensions 调同一个 <see cref="FootPlatformRules.TryParseMode"/>），
        /// 本码服务编辑器直构定义（直构不走语法层）也能当场见红；两层共读一份词表，禁任一侧另写 case 表。</para>
        /// </summary>
        private static void CheckPlatformModeValid(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.FootPlatform) continue;
                if (!p.Params.ContainsKey(FootPlatformRules.ModeKey)) continue;

                string raw = p.Params[FootPlatformRules.ModeKey];
                FootPlatformMode mode;
                if (FootPlatformRules.TryParseMode(raw, out mode)) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Red(RPlatformModeInvalid, field,
                    blockLabel + "的「" + SkillForgeFieldLabels.ParamKeyWithWire(FootPlatformRules.ModeKey)
                    + "」写了 '" + raw + "'，不在词表里：运行时会把写错的值静默当成「air」——"
                    + "你以为是水上行走，实际开的是空中漫步，而且永不自报",
                    "改成 " + FootPlatformRules.ModeWireList + " 之一（不写 = 缺省 air）"));
            }
        }

        /// <summary>
        /// C 波 · S6 · C6：配了 `foot_platform` 载荷，但本条定义**没开开关**（`toggle.enabled=false`）⇒ 黄
        /// <see cref="YPlatformWithoutToggle"/>。
        /// <para>黄不红：定义合法能存能跑，但语义是「施放后凭空多一块永久跟着你的板」——
        /// 关不掉（没有开关态可退）、也不会随魂力耗尽而消失，几乎必是作者忘了配 toggle（规格 §6.3-6）。</para>
        /// </summary>
        private static void CheckPlatformWithoutToggle(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            if (def.Toggle != null && def.Toggle.Enabled) return;

            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.FootPlatform) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Yellow(YPlatformWithoutToggle, field,
                    blockLabel + "配了平台载荷但本条定义没开开关（toggle.enabled=false）："
                    + "施放后会生成一块永久跟着你的板，关不掉也不会随魂力耗尽消失",
                    "给本条定义开 toggle（开关开启期间有板，关闭即坠落）"));
            }
        }

        /// <summary>
        /// C 波 · S6 · C7：`air_jump_count` 不是合法段数——非整数 / &lt;1 / &gt;<see cref="AirJumpRules.MaxCount"/> ⇒ 红
        /// <see cref="RAirJumpBadCount"/>（与 `attack_charges_invalid` 同口径）。
        /// <para>为什么红：段数是作者语义，写 9 段的本意是「飞行」而不是 5 段，静默钳成 5 会让他永远看不出自己写错了。
        /// 语法层已硬拒（CheckInteger 下限 1 + CheckRange 上限 5，同一对常量）——本码服务编辑器直构定义。</para>
        /// </summary>
        private static void CheckAirJumpCountValid(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.AirJump) continue;
                if (!p.Params.ContainsKey(AirJumpRules.CountKey)) continue;

                string raw = p.Params[AirJumpRules.CountKey];
                int count;
                if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
                    && count >= AirJumpRules.MinCount && count <= AirJumpRules.MaxCount) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Red(RAirJumpBadCount, field,
                    blockLabel + "的「" + SkillForgeFieldLabels.ParamKeyWithWire(AirJumpRules.CountKey)
                    + "」写了 '" + raw + "'，不是 " + AirJumpRules.MinCount + "~" + AirJumpRules.MaxCount
                    + " 的整数：段数是作者语义，运行时不会静默改你的数",
                    "改成 " + AirJumpRules.MinCount + "~" + AirJumpRules.MaxCount + " 的整数（不写 = 缺省 "
                    + AirJumpRules.DefaultCount + " 段）"));
            }
        }

        /// <summary>
        /// C 波 · S6 · C7：配了 `air_jump` 载荷，但本条定义**不是开关技** ⇒ 黄
        /// <see cref="YAirJumpWithoutToggle"/>。
        /// <para>黄不红：一次性技能的空中跳次数用完就永久失效（没有「关→开」把次数回满的路径，
        /// 只能靠退世界/重生），作者应知。运行时行为仍诚实：次数用完即拒
        /// （<see cref="AirJumpDenyReason.NoCharges"/> + 浮字提示）。</para>
        /// </summary>
        private static void CheckAirJumpWithoutToggle(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            if (def.Toggle != null && def.Toggle.Enabled) return;

            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.AirJump) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Yellow(YAirJumpWithoutToggle, field,
                    blockLabel + "配了多段跳载荷但本条定义不是开关技：空中跳次数用完就永久失效"
                    + "（没有「关→开」回满的路径，只能退世界/重生）",
                    "给本条定义开 toggle（关闭即清空次数，重开按 air_jump_count 回满）"));
            }
        }

        /// <summary>
        /// D 波 · S1：制作工坊（`special_handler=craft_workshop`）的四道判据，一次循环全扫完：
        /// <list type="bullet">
        /// <item>红 <see cref="RCraftWorkshopDeadPayload"/>：非 `set_cooldown_or_flag` 的载荷永远不执行
        /// （Handle 返回 true 后 `SkillPrimitiveRunner.Execute` 直接早退）；</item>
        /// <item>黄 <see cref="YCraftWorkshopWrongFamily"/>：挂了世界钩子族的两条旗标（那两条只由 HandleW16 消费）；</item>
        /// <item>黄 <see cref="YCraftWorkshopNoFeature"/>：一条可识别的制作能力旗标都没有；</item>
        /// <item>黄 <see cref="YCraftWorkshopWithoutToggle"/>：没开 toggle ⇒ 活性判据永远为假。</item>
        /// </list>
        /// <para>旗标名单与族归属**全部**从 <see cref="CraftAutomationRules"/> 读（与宿主同一张表，
        /// 本文件不列任何旗标字面量）；词表外的自由旗标静默放行（`flag` 是自由文本，见
        /// `TryGetFlagValueError` 的同一口径）——但那样本条就会因为「没有可识别旗标」而落黄，不会被漏报。</para>
        /// </summary>
        private static void CheckCraftWorkshop(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.SpecialHandler != SkillSpecialHandler.CraftWorkshop) return;

            bool hasFeature = false;
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null) continue;
                    string field = "payloads[" + i + "]";
                    string blockLabel = "第 " + (i + 1) + " 个效果块「"
                        + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";

                    if (p.Kind != SkillPayloadKind.SetCooldownOrFlag)
                    {
                        report.Issues.Add(Red(RCraftWorkshopDeadPayload, field,
                            blockLabel + "不会被制作工坊执行：`special_handler=craft_workshop` 的钩子是独占的"
                            + "（处理后不再跑标准载荷），本块一个字都不会生效",
                            "删掉本块，或把技能改成不挂 craft_workshop（需要伤害/增益就另建一条普通技能）"));
                        continue;
                    }

                    string rawFlag = null;
                    if (p.Params != null) p.Params.TryGetValue("flag", out rawFlag);

                    CraftFeature feature;
                    if (!CraftAutomationRules.TryParseFlag(rawFlag, out feature)) continue;   // 自由旗标：放行（下面的「无能力」黄码兜底）

                    if (!CraftAutomationRules.IsCraftWorkshopFeature(feature))
                    {
                        report.Issues.Add(Yellow(YCraftWorkshopWrongFamily, field + ".params",
                            blockLabel + "的旗标「" + CraftAutomationRules.FlagOf(feature) + "」归世界钩子族："
                            + "它只由 `special_handler=valheim_world_hook` 的 HandleW16 消费，挂在 craft_workshop 上会被静默跳过",
                            "D2（耐久倍率）/ D3（制作省材）的 special_handler 请保持 valheim_world_hook；"
                            + "craft_workshop 只认：" + string.Join("、", ToArray(CraftAutomationRules.CraftWorkshopFlagNames))));
                        continue;
                    }

                    hasFeature = true;
                }
            }

            if (!hasFeature)
            {
                report.Issues.Add(Yellow(YCraftWorkshopNoFeature, "payloads",
                    "本条挂了 craft_workshop 但没有任何可识别的制作能力旗标：施放只会出一句提示，什么都不登记"
                    + "（常见成因：漏了载荷，或还在用已退役的 dd_pending_w16_* 旧旗标名）",
                    "加一条 `set_cooldown_or_flag` 载荷，flag 取："
                    + string.Join("、", ToArray(CraftAutomationRules.CraftWorkshopFlagNames))));
            }

            if (def.Toggle == null || !def.Toggle.Enabled)
            {
                report.Issues.Add(Yellow(YCraftWorkshopWithoutToggle, "toggle",
                    "本条挂了 craft_workshop 但不是开关技（toggle.enabled=false）：制作能力的活性判据是开关态，"
                    + "非开关技永远不活跃——施放只出一句提示",
                    "给本条定义开 toggle（关闭开关 / 魂力耗尽 / 死亡 / 换魂 / 退世界即失效）"));
            }
        }

        /// <summary>把只读名单拍成数组（`string.Join` 走 `IEnumerable&lt;string&gt;` 重载；此处也方便旧编译器）。</summary>
        private static string[] ToArray(IReadOnlyList<string> names)
        {
            if (names == null) return new string[0];
            var result = new string[names.Count];
            for (int i = 0; i < names.Count; i++) result[i] = names[i];
            return result;
        }

        /// <summary>
        /// C 波 S1（C10）：`block_stun`（盾反眩晕秒数）超过硬控上限 ⇒ 黄 `block_stun_over_cap`。
        /// <para>**只判值不判形态**：形态归属走单源 <see cref="SkillParamRules.IsDeliveryKeyConsumedByShape"/>
        /// （写错形态由语法层红 + `param_not_consumed_by_shape` 黄覆盖，本码不双报）；
        /// 非数字/负值也归语法层红（`CheckBlockStunRange`），本码解析不出就静默跳过。</para>
        /// <para>上限单源 = <see cref="SkillReactiveRules.MaxBlockStunSeconds"/>（与运行时钳制同一个常量）：
        /// 本码触发 = 「运行时会把你的数改小」的那一批定义，所以文案必须说「会被钳」而不是「非法」。</para>
        /// </summary>
        private static void CheckBlockStunOverCap(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;
            // 片 B6-c：形态门改「真·受击行」（legacy `Delivery=reactive_window` **或** 新形状 `reactive_window=1`）；
            // 旧字面（只认 Kind）会漏掉全部新形状行 —— 而 block_stun 在新形状上也真会被 ApplyReactiveWindow 读。
            // 非受击行仍不出本码（脏值/错形态由别处报，禁双报）。
            if (!SkillReactiveRules.IsReactiveRow(def.Delivery, def.DeliveryParams)) return;
            string raw;
            if (!def.DeliveryParams.TryGetValue(SkillReactiveRules.BlockStunKey, out raw)) return;
            float seconds;
            if (!SkillParamSyntax.TryParseNumber(raw ?? "", out seconds)) return;
            if (seconds <= SkillReactiveRules.MaxBlockStunSeconds) return;
            report.Issues.Add(Yellow(YBlockStunOverCap, "delivery_params",
                "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillReactiveRules.BlockStunKey) + "」写了 "
                + SkillParamSyntax.Fmt(seconds) + " 秒，超过硬控上限 "
                + SkillParamSyntax.Fmt(SkillReactiveRules.MaxBlockStunSeconds) + " 秒",
                "运行时会钳到 " + SkillParamSyntax.Fmt(SkillReactiveRules.MaxBlockStunSeconds)
                + " 秒（写更大的数不会更久）；想更强请加次数或加反击伤害"));
        }

        /// <summary>
        /// 片 B6-c：legacy 受击面退役引导（三条黄，码见 <see cref="YBlockStunDeprecated"/> /
        /// <see cref="YCounterAttackBuffRetired"/> / <see cref="YReactiveCarrierUnsupported"/>）。
        /// <para>三条都不是红（定义合法、能存、大多能跑）：它们说的是「你现在这样写，效果与你以为的不同」。
        /// 红码会让旧用户库整条编译失败（B6-a 双轨保留枚举的同一精神），而这几条的后果是「弱/无效」而非「坏库」。</para>
        /// <para>闸门：未启用 ⇒ 一条不出（关着的定义是死配置，不哨人）。</para>
        /// </summary>
        private static void CheckReactiveLegacySurfaces(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;

            bool reactiveRow = SkillReactiveRules.IsReactiveRow(def.Delivery, def.DeliveryParams);

            // ① `delivery_params.block_stun` —— legacy 手写键（受击窗口上仍生效，但新写法是载荷）
            if (def.DeliveryParams != null && def.DeliveryParams.ContainsKey(SkillReactiveRules.BlockStunKey))
            {
                report.Issues.Add(Yellow(YBlockStunDeprecated, "delivery_params",
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillReactiveRules.BlockStunKey) + "」是 legacy 弹反眩晕写法："
                    + (reactiveRow ? "受击窗口上仍生效（弹反时定住攻击者）" : "本行不是受击窗口，运行时不读它")
                    + "；新卡请改用载荷「apply_debuff（眩晕）」，眩晕的投送与时机统一由受击投送链承载",
                    "把「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillReactiveRules.BlockStunKey)
                    + "=秒数」改写成" + "一个 apply_debuff 块：stat=stun, duration=秒数（同一张卡两处写眩晕 = 两份叠控）"));
            }

            // ② `apply_buff{stat/stat2=counter_attack}` —— 反击值已不再被消费（B6-b 账本解耦 + 投送接管）
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    SkillDefPayloadV3 p = def.Payloads[i];
                    if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                    if (!IsCounterAttackStat(p.Params, "stat") && !IsCounterAttackStat(p.Params, "stat2")) continue;

                    report.Issues.Add(Yellow(YCounterAttackBuffRetired, "payloads[" + i + "].params",
                        "第 " + (i + 1) + " 个效果块「"
                        + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind))
                        + "」的属性是「格挡反击（counter_attack）」：自片 B6-b 起账本不再写反击值、弹反分支也不再消费它，"
                        + "这个块**不产生任何反击伤害**（受击投送又把 counter_attack 当账本载体豁免）",
                        "反击改用 damage 载荷：比如 damage{scale=1; type=你的武器类型}，配合 reactive_window=1 修饰键；"
                        + "数值随技能强度缩放（不再是一个固定点数）"));
                }
            }

            // ③ 受击行 + 不支持载体（g9：与适配器 chain 硬拒同口径，手写库这一侧用黄说清）
            if (reactiveRow
                && def.Delivery != SkillDelivery.Empower
                && !SkillReactiveRules.IsReactiveCarrierSupported(def.Delivery))
            {
                report.Issues.Add(Yellow(YReactiveCarrierUnsupported, "delivery_params",
                    "受击窗口（reactive_window=1）配了「"
                    + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                    + "」载体：受击那一刻没有引导上下文/位移意图，运行时只会瞬发执行载荷"
                    + "（载体分支只认 instant / projectile / persistent_zone），你以为的冲撞/引导不会发生",
                    "把投送改成 instant（受击反击本质是瞬发），或改成 projectile / persistent_zone；"
                    + "想保留冲撞/引导就把受击语义去掉（删 reactive_window 键）"));
            }
        }

        // ============================================================================================
        /// <summary>
        /// 区域跟随恢复批（zone-follow §4.5，2026-12-20 尘拍板）：烟幕遮蔽域禁开「跟随施法者」—— 红不黄，硬拦保存
        ///（CanSave = RedCount == 0）。判据单源 <see cref="SkillConcealRules.IsSmokeZoneFollowForbidden"/>；
        /// 不看 Enabled（同 CheckTargetEffectDirection / CheckSwapSemantics 先例）；只判主定义 def.Payloads，
        /// 不递归 empty_cast.fallback（同 M2/M5 惯例）。文案中文内联（不走 L.T ⇒ Localization 键数不变）。
        /// </summary>
        private static void CheckSmokeZoneFollow(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            if (!SkillConcealRules.IsSmokeZoneFollowForbidden(def.Delivery, def.DeliveryParams, def.Payloads)) return;
            report.Issues.Add(Red(RSmokeZoneFollowForbidden, "delivery_params",
                "烟幕遮蔽域不允许开「跟随施法者」：烟幕的隐蔽判定用登记时的固定圆心（DdPersistentZone.SetSmokeRegistered），"
                + "域跟人走会让幕心与域心错位",
                "关掉跟随（删 delivery_params.follow_caster 键，域固定原地）"));
        }

        /// <summary>
        /// 区域跟随恢复批（zone-follow §4.6，2026-12-20 尘拍板）：目标方式是远程选点（enemy_circle_point）时
        /// 禁止开「跟随施法者」—— 红不黄，硬拦保存。判据单源 <see cref="ZoneFollowRules.IsRemotePointFollowForbidden"/>；
        /// 不看 Enabled（同 CheckTargetEffectDirection 先例）；只判主定义；文案中文内联（不走 L.T）。
        /// </summary>
        private static void CheckRemotePointFollow(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            if (!ZoneFollowRules.IsRemotePointFollowForbidden(def.Delivery, def.DeliveryParams, def.Targeting)) return;
            report.Issues.Add(Red(RRemotePointFollowForbidden, "delivery_params",
                "目标方式是远程选点（enemy_circle_point）时不允许开「跟随施法者」：域心是鼠标落点/锁定目标点"
                + "（Spawn 用 ctx.AimPoint 并贴地），跟施法者走会和瞄准矛盾",
                "关掉跟随（删键），或把目标改成「圆形·自己」"));
        }

        // legacy 退役批·R4c（乙：留口键标已废弃）—— 键名单源与文案
        //   投送域两键：pattern / inverse_target_scale（运行期零消费，见各处 R3a/4c-1 注释；
        //   区域跟随恢复批 zone-follow 起 follow_caster 恢复现役，已从本表摘除）
        //   载荷域四键：flat / crowd_scale_pct / crowd_max_pct / zone_duration（R3b/R3c 整删）
        //   `mark` / `refresh` / `max_stacks` / `scale` **不在此表**（R3 保留活机制，尘拍 a）
        //   `pattern` 在载荷域只属于 launch_projectile（kind 级已单独黄），故本表只在投送域列它——
        //   两域理由不同，禁一刀切（标签侧同口径见 SkillForgeFieldLabels.PayloadParamKey）。
        // ============================================================================================

        private static readonly string[] s_deprecatedDeliveryKeys =
        {
            RetiredLegacyDeliveryKeys.Pattern, RetiredLegacyDeliveryKeys.InverseTargetScale
        };

        private static readonly string[] s_deprecatedPayloadKeys =
        {
            PayloadSemanticsKeys.Flat, PayloadSemanticsKeys.CrowdScalePct, PayloadSemanticsKeys.CrowdMaxPct,
            SkillEntityParamKeys.ZoneDuration
        };

        /// <summary>
        /// legacy 退役批·R4c：留口键被写 ⇒ 黄码。闸门沿用 <see cref="CheckReactiveLegacySurfaces"/>（未启用的定义是死配置，不哨人）。
        /// </summary>
        private static void CheckDeprecatedLegacyKeys(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;

            if (def.DeliveryParams != null && def.DeliveryParams.Count > 0)
            {
                for (int i = 0; i < s_deprecatedDeliveryKeys.Length; i++)
                {
                    string key = s_deprecatedDeliveryKeys[i];
                    if (!def.DeliveryParams.ContainsKey(key)) continue;
                    string message;
                    string suggestion;
                    DeprecatedDeliveryKeyText(key, out message, out suggestion);
                    report.Issues.Add(Yellow(YLegacyKeyDeprecated, "delivery_params", message, suggestion));
                }
            }

            AddDeprecatedPayloadKeyIssues(def.Payloads, "payloads", report);
            // empower 技的效果块挂在根 empower.attack_payload（payloads 数组恒空），同一份判据照样扫
            if (def.Empower != null && def.Empower.AttackPayload != null)
            {
                AddDeprecatedPayloadKeyIssues(new[] { def.Empower.AttackPayload }, "empower.attack_payload", report);
            }
        }

        private static void AddDeprecatedPayloadKeyIssues(IReadOnlyList<SkillDefPayloadV3> payloads, string fieldPrefix, SkillDefLintReport report)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                SkillDefPayloadV3 payload = payloads[i];
                if (payload == null) continue;
                bool listForm = string.Equals(fieldPrefix, "payloads", StringComparison.Ordinal);
                string field = listForm ? "payloads[" + i + "].params" : fieldPrefix + ".params";

                // kind 级不开黄：`launch_projectile` 的废弃信号走**标签/文档**（PayloadKind → 「发射投射物（已废弃）」），
                // 不在这里发黄。理由：内置库 v4 有 4 条 enable 剑气行（W01_A01a/b、W19_A01a/b）的
                // empower.attack_payload.kind 就是它，发黄会把随包内置库的黄码登记簿（F6）一次推高 4 条——
                // 那是「数据要不要下线 launch 行」的裁决，不属 R4c 标废弃小批（标废弃只动标签/文档）。

                if (payload.Params == null) continue;
                for (int k = 0; k < s_deprecatedPayloadKeys.Length; k++)
                {
                    string key = s_deprecatedPayloadKeys[k];
                    if (!payload.Params.ContainsKey(key)) continue;
                    string message;
                    string suggestion;
                    DeprecatedPayloadKeyText(key, out message, out suggestion);
                    report.Issues.Add(Yellow(YLegacyKeyDeprecated, field, message, suggestion));
                }
            }
        }

        private static void DeprecatedDeliveryKeyText(string key, out string message, out string suggestion)
        {
            string label = SkillForgeFieldLabels.ParamKeyWithWire(key);
            switch (key)
            {
                case RetiredLegacyDeliveryKeys.Pattern:
                    message = "参数键「" + label + "」是已废弃的 legacy 留口键：投送弹道机制已整删（R3a），"
                        + "运行期按数量自动散开（(数量−1)×12°），写在库里不会改变端内弹道";
                    suggestion = "删掉该键；要散射就调 count（散射角由系统自动算），要命中半径写 radius";
                    return;
                default:
                    message = "参数键「" + label + "」是已废弃的 legacy 留口键：反比缩放机制已整删（片 4c-1），"
                        + "运行期恒 1.0，写了不生效";
                    suggestion = "删掉该键；不要用「目标越多伤害越低」的旧写法，强度请直接写进倍率";
                    return;
            }
        }

        private static void DeprecatedPayloadKeyText(string key, out string message, out string suggestion)
        {
            string label = SkillForgeFieldLabels.ParamKeyWithWire(key);
            if (string.Equals(key, PayloadSemanticsKeys.Flat, StringComparison.Ordinal))
            {
                message = "参数键「" + label + "」是已废弃的 legacy 留口键：固定伤害机制已整删（R3b），运行期不读它";
                suggestion = "改用 damage 块的 scale（倍率）/ type（伤害类型）表达，数值随技能强度缩放";
                return;
            }
            if (string.Equals(key, SkillEntityParamKeys.ZoneDuration, StringComparison.Ordinal))
            {
                message = "参数键「" + label + "」是已废弃的 legacy 留口键：「命中落点持续回复领域」机制已整删（R3c），运行期不读它";
                suggestion = "持续回复改用 persistent_zone 投送 + tick_interval 周期结算";
                return;
            }
            message = "参数键「" + label + "」是已废弃的 legacy 留口键：敌数缩放机制已整删（R3b），运行期不读它";
            suggestion = "删掉该键；想按人数给量请改用固定值（value），敌数缩放不会再生效";
        }

        /// <summary>块参数里某个 stat 键是否就是 `counter_attack`（解析失败/无值 ⇒ false，值域错归别处红码）。</summary>
        private static bool IsCounterAttackStat(Dictionary<string, string> parameters, string key)
        {
            string raw;
            if (parameters == null || !parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            StatusStat stat;
            return SkillBuffVocabulary.TryParse(raw, out stat) && stat == StatusStat.CounterAttack;
        }

        /// <summary>
        /// C36（28 单/F3 方案 A；R2-E1-r2/O-1）：`channel_hold` 里的 `count` 只有配「读 count 的钩子」才有用 ——
        /// 通用引导不读 `<see cref="DeliveryPlan.Count"/>`，写了就是「键在、没人读」。
        /// 与上一条的区别（刻意不合并）：上面的判据维度是**投送形态**（`hits`/位移两键/07 家族走那里），
        /// 本条的判据维度是**钩子**（`count` 在别的形态上真有读者，只在「引导 + 非读 count 钩子」时才是孤儿）。
        /// 钩子名单不在本注释列举，以 <see cref="SkillParamRules.IsDeliveryCountConsumedBy"/> 为唯一真源；
        /// 两侧同源：编辑器落种（<see cref="SkillForgeEditing.SeedCarryOverKeys"/>）调的是同一个函数。
        /// </summary>
        private static void CheckChannelCountConsumption(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;
            if (!def.DeliveryParams.ContainsKey("count")) return;
            if (SkillParamRules.IsDeliveryCountConsumedBy(def.Delivery, def.SpecialHandler)) return;
            string consumers = CountConsumingHandlerLabels();
            report.Issues.Add(Yellow(YChannelCountNotConsumed, "delivery_params",
                "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("count") + "」写在「"
                + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                + "」里，但引导施放的通用路径还没有载体派发器、不读它（引导本身是每 tick 全周期结算的，"
                + "只是每个脉冲按单体结算，不按 count 连发）—— 只有特殊机制是 "
                + consumers + " 之一时才会消费它（发数 / 目标数 / 产量），当前特殊机制是「"
                + SkillForgeFieldLabels.SpecialHandler(SkillV2Enums.ToWire(def.SpecialHandler))
                + "」，写在这里运行时会忽略它",
                // 模块组装化批 B5b：环绕齐射/位移跨越两臂已随枚举硬退役 ⇒ 出路文案不再提它们
                // （原句还引用了 OrbitVolleyRules.MaxVolleyCount，那是退役钩子的死代码常量）。
                "删掉 count，或把特殊机制改成 " + consumers + " 之一"));
        }

        /// <summary>
        /// 「读 `count` 的钩子」玩家文案名单：逐一试 <see cref="SkillSpecialHandler"/> 全枚举、判据调
        /// <see cref="SkillParamRules.IsDeliveryCountConsumedBy"/> 算出——**文案不自带一份名单**：
        /// 加第四钩子只改判据函数体一处，这条黄文案自动跟随（R2-E1-r3/M-3，J3 的收敛口径）。
        /// </summary>
        private static string CountConsumingHandlerLabels()
        {
            var labels = new List<string>(4);
            foreach (SkillSpecialHandler handler in Enum.GetValues(typeof(SkillSpecialHandler)))
            {
                if (handler == SkillSpecialHandler.None) continue;
                if (!SkillParamRules.IsDeliveryCountConsumedBy(SkillDelivery.ChannelHold, handler)) continue;
                labels.Add("「" + SkillForgeFieldLabels.SpecialHandler(SkillV2Enums.ToWire(handler)) + "」");
            }
            return string.Join(" / ", labels);
        }

        /// <summary>
        /// R2-C/B3：payload 域与 delivery 域的「必需键缺失」红规则**同形**（一张表 + 一个主语文案 + 键 + 建议值），
        /// 判定与话术骨架只写这一份，两域各自只提供「表」和「主语」（「第 2 个效果块「增益」」/「投送「弹道」」）。
        /// 两表分别单源于 <see cref="PayloadRequiredKeys"/> / <see cref="DeliveryRequiredKeys"/>，
        /// 键集仍由 xUnit 与语法层 switch 双向锁——“同语义两处各写”是 M8 三大断环根因之一。
        /// </summary>
        private static void AddMissingRequiredKeys<T>(
            SkillDefLintReport report, string code, string field, string subject,
            Dictionary<string, string> dict, IReadOnlyList<T> table, Func<T, string> keyOf, Func<T, string> suggestionOf)
        {
            if (table == null || table.Count == 0) return;
            for (int k = 0; k < table.Count; k++)
            {
                T entry = table[k];
                string key = keyOf(entry);
                string raw;
                bool hasValue = dict != null && dict.TryGetValue(key, out raw) && raw != null && raw.Trim().Length > 0;
                if (hasValue) continue;
                // fix 批 4 · D-09 伴修：issue.Field **带具体键**（`delivery_params.speed` / `payloads[0].params.duration`）——
                // 行级「缺：X」靠它把红接到具体那一行；Message / Suggestion / 严重度 / 条数全部逐字不动
                //（键名本来就在 Message 里），因此卡级提示与 lint 文本一字不变，也不进编译计划。
                report.Issues.Add(Red(code, field + "." + key,
                    subject + "缺少必需参数「" + SkillForgeFieldLabels.ParamKeyWithWire(key)
                    + "」，技能会编译失败、运行时加载不出",
                    suggestionOf(entry)));
            }
        }

        /// <summary>
        /// 模块组装化批 B2：引导载体修饰键 + **无派发器载体** = 死配置 —— 红。
        /// <para>当前只实装 projectile 载体（逐 tick SpawnVolley）；instant 走 legacy 无载体语义；
        /// 其余载体（区域/连锁/位移）在引导里没有逐 tick 派发语义（都有瞬发等价替代）。判据单源 =
        /// <see cref="SkillChannelCarrierRules.IsChannelCarrierSupported"/>（与运行期白名单同一个函数）。</para>
        /// </summary>
        private static void CheckChannelCarrierDispatchable(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;
            if (!SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams)) return;
            if (SkillChannelCarrierRules.IsChannelCarrierSupported(def.Delivery)) return;

            report.Issues.Add(Red(RChannelCarrierNotDispatched, "delivery_params",
                "写了引导标记「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillChannelCarrierRules.ChannelHoldParamKey)
                + "」，但当前投送「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                + "」还没有引导内的逐 tick 派发器：端内会按无载体引导直接结算，你配的载体不会生效",
                "把投送改成「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.Projectile))
                + "」（引导齐射），或者删掉引导标记改用瞬发投送（区域/连锁都有瞬发等价替代）"));
        }

        /// <summary>
        /// R2-0/F2：投送缺**必需键**——红。
        /// 权威判据是语法层 `SkillParamRules.TryValidateDeliveryParams`（per-shape switch 里的 RequireKey），
        /// 它会让**整条技能**编译失败（运行时 `SkillPrimitiveRunner.RegisterDefinitions` 只写一条 LogWarning，
        /// 玩家只看到技能没了）；而试放（能当场暴露编译错）的入口被 cfg `显示试放按钮=false` 默认隐藏。
        /// 本规则只补「编辑器能看见」这一层（人话 + 建议值），键集单源 <see cref="DeliveryRequiredKeys"/>。
        /// 只查「必需键缺没缺」，不查 instant 不接受参数 / delivery=none 等其它分支（那些由编译期与其它规则负责）。
        /// </summary>
        private static void CheckDeliveryRequiredKeys(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            AddMissingRequiredKeys(report, RDeliveryRequiredKeyMissing, "delivery_params",
                "投送「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery)) + "」",
                def.DeliveryParams, DeliveryRequiredKeys.ForShape(def.Delivery),
                r => r.Key, r => r.Suggestion);
            // 模块组装化批 B2：引导×投射物（`delivery=projectile` + channel_hold="1"）额外要求 duration ——
            // 形态表 ForShape(Projectile) 里没有它（因为普通投射物技不需要），但引导时长是总弹数的分母，
            // 缺了运行时按 0 秒算（施放即结）。与语法层 TryValidateDeliveryParams 的 Projectile 分支同口径。
            if (def.Delivery == SkillDelivery.Projectile
                && SkillChannelCarrierRules.IsChannelModifierOn(def.DeliveryParams))
            {
                IReadOnlyList<DeliveryRequiredParam> channelRequired = DeliveryRequiredKeys.ForShape(SkillDelivery.ChannelHold);
                AddMissingRequiredKeys(report, RDeliveryRequiredKeyMissing, "delivery_params",
                    "引导×投射物（触发=按住引导）",
                    def.DeliveryParams, channelRequired, r => r.Key, r => r.Suggestion);
            }
        }

        /// <summary>
        /// 投送形态「要求空参数」（instant / empower）却写了 `delivery_params` —— 红。
        /// 症状与 <see cref="CheckDeliveryRequiredKeys"/> 相反但后果相同：整条技能编译失败、运行时静默消失。
        /// 判据**单源转调** <see cref="SkillParamRules.AcceptsNoDeliveryParams"/>：本类不写 instant/empower 字面量，
        /// 「谁收空参」只有那一个函数说了算（改口径只需改它，lint 自动跟随）。
        /// </summary>
        private static void CheckDeliveryParamsRejectedByShape(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;
            if (!SkillParamRules.AcceptsNoDeliveryParams(def.Delivery)) return;
            // 片 B6-a（乙案）C1/M-A：受击修饰键唯一例外与语法层**同一个助手**（单源，禁第二份键名清单）。
            // 命中 ⇒ 不报红（这 4 条内置行正是 instant + reactive_window=1 + hit_timing/window/charges）。
            // 注意：本方法体内**不得**出现 SkillDelivery 字面量（R6 锁：形态清单只在谓词里）。
            SkillParamMap modifierMap = SkillParamMap.FromDictionary(def.DeliveryParams, "");
            if (SkillParamRules.IsReactiveModifierOnlySet(def.Delivery, modifierMap)) return;

            var keys = new List<string>(def.DeliveryParams.Count);
            foreach (var kv in def.DeliveryParams) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            report.Issues.Add(Red(RDeliveryParamsRejectedByShape, "delivery_params",
                "投送「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                + "」不接受任何投送参数，却写了 " + keys.Count + " 个（" + string.Join(" / ", keys.ToArray())
                + "）：语法层会拒收，整条技能编译失败、运行时加载不出",
                "删掉这些投送参数；要表达持续时长请写进效果块（apply_buff / apply_debuff 的 duration），"
                + "或改用 persistent_zone 这类收 duration 的投送形态"));
        }

        /// <summary>
        /// B 波 D 片：`set_cooldown_or_flag{duration}` 只在**首个**带该键的块上生效（单源
        /// <see cref="HookDurationRules.FirstDeclaredPayloadDuration"/>）。第二个及以后的块写了也不会被读——
        /// 同技两块各写一个秒数时，作者看到的行为一定是“其中一个赢了”，不提示就会变成看不懂的玄学。
        /// 值域不在这里重复报：非数字由 `CheckParamValues` 出红；0 / 负值由语法层 `CheckPositive`
        /// 让**整条定义编译失败**（比黄字更重，故不双报）。
        /// </summary>
        private static void CheckHookDurationMultiFlag(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null || def.Payloads.Count == 0) return;
            int declared = 0;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag || p.Params == null) continue;
                string raw;
                if (!p.Params.TryGetValue("duration", out raw)) continue;
                float seconds;
                if (!SkillParamSyntax.TryParseNumber(raw == null ? "" : raw.Trim(), out seconds) || seconds <= 0f) continue;

                declared++;
                if (declared == 1) continue;
                report.Issues.Add(Yellow(YHookDurationMultiFlag, "payloads[" + i + "].params",
                    "第 " + (i + 1) + " 个效果块又写了一个窗口时长（duration=" + raw.Trim()
                    + "）：同一技多个「冷却/标记」块都带 duration 时，运行时只认**第一个**，这个值不会生效",
                    "只在一个「冷却/标记」块上写 duration，或把多个旗标合到同一个效果块"));
            }
        }
        /// <summary>
        /// R1c/C21：效果块缺**必需键**——红。
        /// 权威判据是语法层 `SkillParamRules.TryValidatePayload`（per-kind switch 里 RequireKey/RequireSymbol），
        /// 它会让**整条技能**编译失败（运行时加载不出，玩家只看到技能没了）；在此之前 lint 不给任何提示，
        /// 编辑器一片绿——典型的「看着能存、进去就没」。本规则只补这一层（人话 + 建议值），
        /// 键集单源 <see cref="PayloadRequiredKeys"/>（与编辑器落种同一张表）。
        /// </summary>
        private static void CheckPayloadRequiredKeys(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            if (def.Payloads != null && def.Payloads.Count > 0)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    var p = def.Payloads[i];
                    if (p == null || p.Params == null) continue;
                    AddMissingRequiredKeys(report, RPayloadRequiredKeyMissing, "payloads[" + i + "].params",
                        "第 " + (i + 1) + " 个效果块「" + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」",
                        p.Params, PayloadRequiredKeys.ForKind(p.Kind),
                        r => r.Key, r => r.Suggestion);
                    // ① apply_buff 副属性成对：stat2 与 value2 缺一会被语法层 TryValidatePayload 硬拒
                    // （「stat2 与 value2 必须成对出现」），此前 lint 无规则 ⇒ 保存门放行、编译才炸。
                    // 复用既有红码 RPayloadRequiredKeyMissing（不新增 code 种类）；内置库 1082 条零命中（115 对全成对）。
                    if (p.Kind == SkillPayloadKind.ApplyBuff)
                    {
                        string rawStat2;
                        string rawValue2;
                        bool hasStat2 = p.Params.TryGetValue("stat2", out rawStat2) && !string.IsNullOrEmpty(rawStat2);
                        bool hasValue2 = p.Params.TryGetValue("value2", out rawValue2) && !string.IsNullOrEmpty(rawValue2);
                        if (hasStat2 != hasValue2)
                        {
                            string missing = hasStat2 ? "value2" : "stat2";
                            string present = hasStat2 ? "stat2" : "value2";
                            report.Issues.Add(Red(RPayloadRequiredKeyMissing, "payloads[" + i + "].params." + missing,
                                "第 " + (i + 1) + " 个效果块「" + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind))
                                + "」写了 " + present + " 却缺少配套的「" + missing + "」（副属性要给名字与数值）」，技能会编译失败、运行时加载不出",
                                missing == "value2"
                                    ? "补填 value2（副属性数值，如 10）；或删掉 stat2 只用主属性"
                                    : "补填 stat2（副属性名，从下拉选）；或删掉 value2"));
                        }
                        // ①（补）：stat 与 stat2 是同一个属性会被计划编译硬拒（SkillPrimitivePlan.TryBuildPayload）——
                        // 此前 lint 无规则 ⇒ 保存门放行、编译才炸（被 ①「stat2 缺 value2」错误遮住，① 修完才显形）。
                        // 复用既有红码 RParamValueSymbol（不新增 code 种类）；内置库 1082 条零命中（0 行同属性）。
                        string statMainRaw;
                        string statSecondRaw;
                        if (p.Params.TryGetValue("stat", out statMainRaw) && p.Params.TryGetValue("stat2", out statSecondRaw)
                            && SkillBuffVocabulary.AreSameStat(statMainRaw, statSecondRaw))
                        {
                            report.Issues.Add(Red(RParamValueSymbol, "payloads[" + i + "].params.stat2",
                                "参数键「stat2（第二属性）」：取值「" + (statSecondRaw ?? "").Trim()
                                + "」与主属性 stat 是同一个属性（一条 buff 里重复声明没有意义），技能会编译失败、运行时加载不出",
                                "换一个副属性，或清空 stat2（副属性）只用主属性"));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 片 5a/M1：效果块数量上限拦截（&gt; MaxEffectBlocks ⇒ 红）。
        /// 上限常量**只许引用** <see cref="ForgeFieldMetaTable.MaxEffectBlocks"/>（schema 导出与面板第 9 块拦截同一值）。
        /// </summary>
        private static void CheckPayloadCount(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            int limit = ForgeFieldMetaTable.MaxEffectBlocks;
            if (def.Payloads.Count <= limit) return;
            report.Issues.Add(Red(RPayloadCountExceeded, "payloads",
                "效果块有 " + def.Payloads.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " 个，超过上限 " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "（第 " + limit + " 块之后运行时没有语义，多出来的块不会生效）",
                "删减到 " + limit + " 块以内：能合并的合并（同一效果多时机 = 拆块，但总量仍以 " + limit + " 为限）"));
        }

        /// <summary>
        /// 片 4a-2（A2）：`timing` 闭集 + `per_tick` 适用面（交付面：主载荷 + 空放 fallback 载荷）。
        /// 缺键（null）= 旧行为，不报；值非法 = 红；per_tick 用在非「持续区域 × damage/heal」= 红。
        /// </summary>
        private static void CheckPayloadTiming(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    CheckOnePayloadTiming(def, def.Payloads[i], "payloads[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "].timing", report);
                }
            }
        }

        private static void CheckOnePayloadTiming(SkillDefV3 def, SkillDefPayloadV3 p, string field, SkillDefLintReport report)
        {
            if (p == null || p.Timing == null) return;
            string timing = p.Timing;
            bool known = string.Equals(timing, "on_cast", System.StringComparison.Ordinal)
                         || string.Equals(timing, "per_tick", System.StringComparison.Ordinal)
                         || string.Equals(timing, "on_end", System.StringComparison.Ordinal);
            if (!known)
            {
                report.Issues.Add(Red(RPayloadTimingInvalid, field,
                    "效果块时机「" + timing + "」不是合法值（只认 on_cast / per_tick / on_end）",
                    "改成 on_cast（施放时结算一次）、per_tick（持续区域每跳结算；只对伤害/治疗块有效）或 on_end（区域结束时结算）"));
                return;
            }
            if (!string.Equals(timing, "per_tick", System.StringComparison.Ordinal)) return;
            bool areaDelivery = def.Delivery == SkillDelivery.PersistentZone;
            bool perTickKind = SkillZoneTimingRules.IsPerTickKindAllowed(p.Kind);
            if (areaDelivery && perTickKind) return;
            report.Issues.Add(Red(RPayloadTimingInvalid, field,
                "效果块时机 per_tick 只允许用在「持续区域投送 + 伤害/治疗」块上（当前 "
                + SkillV2Enums.ToWire(def.Delivery) + " / " + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "）",
                "持续区域外的块请用 on_cast（施放一次）；持续区域里的增益/标记块也请用 on_cast（防每跳续杯/重放）"));
        }

        /// <summary>
        /// G1 收口片：payload 参数写在不会消费它的效果块 kind 上（语法合法、计划也能编译，但运行时根本不会读，
        /// 例如 `apply_buff` 上写 `first_tick_delay`），以前既不报也不黄，属于静默失效。
        /// per-kind 放行单源在 <see cref="SkillParamRules.IsPayloadKeyConsumedByKind"/>。
        /// </summary>
        private static void CheckPayloadKindConsumption(SkillDefPayloadV3 p, SkillDefLintReport report, string field = "payloads[].params")
        {
            if (p == null || p.Params == null || p.Params.Count == 0) return;
            foreach (var kv in p.Params)
            {
                if (SkillParamRules.IsPayloadKeyConsumedByKind(p.Kind, kv.Key)) continue;
                string consumers = SkillParamRules.PayloadKeyConsumedKindsWire(kv.Key);
                report.Issues.Add(Yellow(YParamNotConsumedByKind, field,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」不被「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind))
                    + "」效果块消费（只在 " + (consumers.Length > 0 ? consumers : "其它效果块") + " 上生效），写在这里运行时会忽略它",
                    "删掉该参数键，或把它移到会消费它的效果块上"));
            }
        }

        /// <summary>
        /// m13：召真单位（`summon:unit=` 命中怪池）时 `scale` 不再生效——真单位是原版生物实例，
        /// 缩放会破坏碰撞体与动画（m8 真身尺寸波刚踩完同类坑），所以运行时**不消费** `scale`。
        /// 与 `YParamNotConsumedByKind` 同范式：语法合法、能存、但写了没效果 ⇒ 必须黄字说清楚。
        /// 判据单源：`SkillSummonUnitCatalog.TryNormalize`（非法 unit 由 RParamValueSymbol 红，不在此重复报）。
        /// </summary>
        private static void CheckSummonUnitScaleIgnored(SkillDefPayloadV3 p, SkillDefLintReport report, string field = "payloads[].params")
        {
            if (p == null || p.Kind != SkillPayloadKind.Summon || p.Params == null) return;
            string unitRaw;
            if (!p.Params.TryGetValue(SkillEntityParamKeys.Unit, out unitRaw)) return;
            string prefabName;
            if (string.IsNullOrEmpty(unitRaw) || !SkillSummonUnitCatalog.TryNormalize(unitRaw, out prefabName)) return;
            string scaleRaw;
            if (!p.Params.TryGetValue("scale", out scaleRaw) || string.IsNullOrEmpty(scaleRaw)) return;
            report.Issues.Add(Yellow(YSummonScaleIgnored, field,
                "本效果块召的是真单位「" + SkillSummonUnitCatalog.AliasOf(prefabName) + "」，"
                + "真单位是原版生物实例，运行时忽略「" + SkillForgeFieldLabels.ParamKeyWithWire("scale") + "」，写了也不会缩放",
                "删掉 scale（真单位按原版体型出场），或把 unit 留空改用幻影（幻影支持 scale）"));
        }

        /// <summary>
        /// refine#6 P0-#1③ / refine#9：组成存在但 `type` 未声明 → 黄。
        /// 覆盖 `damage` 与 `dot` 两种块（refine#8 起 dot 块写组成也会逐跳按段结算，
        /// 不写 type 时同样会出现「主类型未指定」的退化，故同一口径提示）。
        /// 人话讲清楚「什么还能用、什么会退化」，并给可操作建议（写 type 或确认按段类型生效）。
        /// </summary>
        private static void CheckCompositionWithoutType(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            CheckCompositionWithoutTypeIn(def.Payloads, report, "payloads[].params");
        }

        /// <summary>W2b-9a 抽出的单载荷集合判据（空放 fallback 同吃；`field` 只换路径标签）。</summary>
        private static void CheckCompositionWithoutTypeIn(IList<SkillDefPayloadV3> payloads, SkillDefLintReport report, string field)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                var p = payloads[i];
                if (p == null || p.Params == null) continue;
                if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.Dot) continue;
                string comp;
                if (!p.Params.TryGetValue("composition", out comp) || string.IsNullOrWhiteSpace(comp)) continue;
                string type;
                if (p.Params.TryGetValue("type", out type) && !string.IsNullOrWhiteSpace(type)) continue;
                // damage 分支的说明句**逐字**沿用基线（41c0bca 原文，不得改词序——
                // refine#9 曾把「各段伤害会按自己的类型结算」重排成「伤害会按各段自己的类型结算」，
                // 与「文案未变」的宣称不符；refine#10 按基线原文恢复，并由逐字断言锁死）。
                string message = p.Kind == SkillPayloadKind.Dot
                    ? "这个持续伤害效果块写了伤害组成但没写「伤害类型（type）」：每一跳伤害会按各段自己的类型结算，"
                      + "火/冰这类按类型加伤的被动已能按段生效；但技能的「主伤害类型」仍是未指定，"
                      + "自动描述与其他按主类型筛选的效果会按无属性处理"
                    : "这个效果块写了伤害组成但没写「伤害类型（type）」：各段伤害会按自己的类型结算，"
                      + "火/冰这类按类型加伤的被动已能按段生效；但技能的「主伤害类型」仍是未指定，"
                      + "自动描述与其他按主类型筛选的效果会按无属性处理";
                report.Issues.Add(Yellow(YCompositionWithoutType, field,
                    message,
                    "建议补一个 type（例如 type=fire 标明主伤害），或确认就是要按各段类型各自生效"));
            }
        }

        /// <summary>
        /// refine#6 P1-#3：`targeting_phase` 只对持续引导（channel_hold）有意义——引导期每 tick 重查目标时，
        /// 「施放快照 / 引导开始 / 释放重查」才有差异；其它投送形态一次性选目标，写 release/channel_start 零差异。
        /// 形态单源 <see cref="TargetingPlan.ConsumesTargetingPhase"/>（与将来接线共用一张表）。
        /// </summary>
        private static void CheckTargetingPhaseShapeConsumption(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.TargetParams == null) return;
            if (!def.TargetParams.ContainsKey("targeting_phase")) return;
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)) return;
            if (TargetingPlan.ConsumesTargetingPhase(def.Delivery)) return;
            report.Issues.Add(Yellow(YTargetingPhaseNotConsumedByShape, "target_params",
                "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("targeting_phase") + "」只在「持续引导」投送里生效，当前投送形态是「"
                + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery)) + "」，写在这里不会改变任何选目标行为",
                "删掉该参数键，或把投送形态换成「持续引导」"));
        }

        /// <summary>
        /// M8-10：引导矩阵（`channel.*` / `interrupt_matrix[]` / 效果块 `scale_by_channel`）只在「持续引导」投送里被消费。
        /// 写在别的投送形态上 = 运行时不读（此前既不报也不黄，属静默失效，与 YParamNotConsumedByShape 同范式）。
        /// </summary>
        private static void CheckChannelMatrixShapeConsumption(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            // 模块组装化批 B2：引导修饰键（载体可非 ChannelHold）同样是真引导 ⇒ 不报黄。
            if (SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams)) return;

            bool hasChannel = !SkillChannelMatrix.FromV3(def.Channel).IsLegacy;
            bool hasCurve = false;
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    SkillDefPayloadV3 p = def.Payloads[i];
                    if (p == null || p.ScaleByChannel == null) continue;
                    SkillDefCurveV3 c = p.ScaleByChannel;
                    if (c.Rate > 0f || c.Cap > 0f || c.Kind != SkillDefCurveKind.Linear) hasCurve = true;
                }
            }
            if (!hasChannel && !hasCurve) return;

            report.Issues.Add(Yellow(YChannelMatrixNotConsumedByShape, "channel",
                "引导矩阵（" + (hasChannel ? "channel / interrupt_matrix" : "") + (hasChannel && hasCurve ? " + " : "")
                + (hasCurve ? "效果块 scale_by_channel" : "") + "）只在「持续引导」投送里生效，当前投送形态是「"
                + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery)) + "」，写在这里运行时会忽略它",
                "删掉这些引导参数，或把投送形态换成「持续引导」"));
        }

        /// <summary>
        /// M8-10：`move_policy` 与 `lock_move` 同时声明时，移动门单源规则取矩阵为准（见
        /// <see cref="SkillChannelMatrixRules.ResolveMoveGate"/>）——旧的 `lock_move` 会被忽略，提示只留一处。
        /// </summary>
        private static void CheckChannelMoveGateConflict(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Channel == null || def.DeliveryParams == null) return;
            if (!def.DeliveryParams.ContainsKey("lock_move")) return;
            string policy = def.Channel.MovePolicy == null ? "" : def.Channel.MovePolicy.Trim().ToLowerInvariant();
            if (policy.Length == 0 || policy == "locked") return;   // 与 lock_move=1 一致，不算冲突
            report.Issues.Add(Yellow(YChannelMoveGateConflict, "channel.move_policy",
                "同时写了引导移动策略「" + SkillForgeFieldLabels.ChannelMovePolicy(policy) + "」和投送参数 lock_move，"
                + "运行时以引导移动策略为准，lock_move 会被忽略",
                "删掉 lock_move，只保留引导移动策略（引导矩阵）"));
        }

        // 退役批·R2b：原 C37「mode 与别名 traversal_mode 双写异值」黄码（YModeAliasConflict /
        // CheckModeAliasConflict）整段删除——别名键已从语法白名单摘除（写不出来），判据无对象。

        /// <summary>
        /// 片 4c-2（B7）：`destination_mode=to_marked_point_plain` 的强制引导门（红）。
        /// <para>判据材料全从定义层现取：投送形态（<see cref="SkillDelivery.ChannelHold"/>）、
        /// `delivery_params.duration`、锁移动（`lock_move` 旧旋钮 / `move_policy` 新旋钮，哪个到都算 ——
        /// 适配器两者都会落成 `lock_move`，所以这里不需要区分新旧模型）。</para>
        /// <para>值与键名单源在 <see cref="SkillDisplacementRules"/>（<see cref="SkillDisplacementRules.SatisfiesPlainForcedChannel"/>）；
        /// 本函数只负责「取数 → 判 → 说清楚」，写侧自动切读的是同一个判据。</para>
        /// </summary>
        private static void CheckPlainTeleportForcedChannel(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.DeliveryParams == null || def.DeliveryParams.Count == 0) return;

            string rawMode;
            if (!def.DeliveryParams.TryGetValue(SkillDisplacementRules.DestinationModeKey, out rawMode)) return;
            SkillDestinationMode mode;
            // 词表外值已由 CheckParamValues 红过，本处不双报
            if (!SkillDisplacementRules.TryParseDestinationMode(rawMode, out mode)) return;
            if (!SkillDisplacementRules.RequiresPlainForcedChannel(mode)) return;

            float duration = 0f;
            string rawDuration;
            if (def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelDurationKey, out rawDuration))
            {
                SkillParamSyntax.TryParseNumber(rawDuration ?? "", out duration);
            }

            bool moveLocked = false;
            string rawLock;
            if (def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelLockMoveKey, out rawLock))
            {
                moveLocked = string.Equals((rawLock ?? "").Trim(), "1", StringComparison.Ordinal)
                             || string.Equals((rawLock ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
            string rawPolicy;
            if (def.DeliveryParams.TryGetValue(SkillDisplacementRules.PlainChannelMovePolicyKey, out rawPolicy)
                && string.Equals((rawPolicy ?? "").Trim(), SkillDisplacementRules.PlainChannelMovePolicyLocked, StringComparison.Ordinal))
            {
                moveLocked = true;
            }

            // 模块组装化批 B2：引导 = 触发层 ⇒ 判据走 SkillChannelCarrierRules（legacy channel_hold 与
            // 「载体 + channel_hold=1」两形都算引导）；否则引导×投射物的纯地图传送会被误报红。
            bool isChannelHold = SkillChannelCarrierRules.IsChannelRow(def.Delivery, def.DeliveryParams);
            if (SkillDisplacementRules.SatisfiesPlainForcedChannel(isChannelHold, duration, moveLocked)) return;

            string seconds = SkillParamSyntax.Fmt(SkillDisplacementRules.PlainForcedChannelSeconds);
            report.Issues.Add(Red(RPlainTeleportForcedChannel, "delivery_params",
                "「" + SkillForgeFieldLabels.ParamValue(SkillDisplacementRules.DestinationModeKey,
                    SkillDisplacementRules.ToWire(SkillDestinationMode.ToMarkedPointPlain))
                + "」（纯地图传送）必须配强制引导：" + seconds + " 秒且不能移动"
                + (isChannelHold ? "" : "（当前投送形态不是「按住引导」）")
                + (moveLocked ? "" : "（当前未锁移动）")
                + (duration + 1e-4f >= SkillDisplacementRules.PlainForcedChannelSeconds ? "" : "（当前引导时长不足）"),
                "把投送形态改成「按住引导」、引导时长填 " + seconds + "、移动限制选「不能移动」"
                + "（在工坊里选中该目的地会自动补上这三件）；否则这一发就是无风险必达的免费位移"));
        }

        /// <summary>
        /// C 波 · S5 · C4（王车易位）的两条作者侧诊断（码定义见 <see cref="RSwapTraversalMissingDistance"/> /
        /// <see cref="YSwapTargetingSelf"/>）。
        /// <para>**门槛刻意两道**：① 本发真的是位移形态载体（投送是 `dash_move`——模块组装化批 B4 后换位形态
        /// 只在 `dash_move` 轨分派；不再看 `special_handler`：若仍看钩子，B5b 摘掉 `special_traversal` 后
        /// 这两条诊断会连技能一起失效）；
        /// ② 解析出的模式确实是 `swap`。解析单源 = <see cref="TraversalRules.TryResolveModeFromParams"/>（与运行时同表）。</para>
        /// <para>只判主定义，不递归去看 `empty_cast.fallback`（与 M2/M5 同惯例）。</para>
        /// </summary>
        private static void CheckSwapSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Delivery != SkillDelivery.DashMove) return;

            SpecialTraversalMode mode;
            if (!TraversalRules.TryResolveModeFromParams(def.DeliveryParams, out mode)) return;
            if (mode != SpecialTraversalMode.Swap) return;

            string rawDistance;
            float distance = 0f;
            bool hasDistance = def.DeliveryParams != null
                && def.DeliveryParams.TryGetValue(TraversalRules.DistanceParamKey, out rawDistance)
                && SkillParamSyntax.TryParseNumber(rawDistance ?? "", out distance)
                && distance > 0f;

            // ① 红：缺 distance（dash_move 已由 delivery_required_key_missing 红过，不双报）。
            // B4 登记：形态搬运后本红**实际零触发**——判据形状恒为 dash_move，而 dash_move 的必需键就是 distance
            // （DeliveryRequiredKeys.s_dashMove），缺它必先被 delivery_required_key_missing 红；非 dash_move 已不进本函数。
            // 分支与码值保留（公开码不删；B5b 之后若再出别的位移形态可直接复用这条判据），**不**据此删测试。
            if (!hasDistance && def.Delivery != SkillDelivery.DashMove)
            {
                report.Issues.Add(Red(RSwapTraversalMissingDistance, "delivery_params",
                    "位移模式是「" + SkillForgeFieldLabels.ParamValue("mode", TraversalRules.ToWire(mode))
                    + "」（换位）却没写「" + SkillForgeFieldLabels.ParamKeyWithWire(TraversalRules.DistanceParamKey)
                    + "」：运行时静默按默认 12 米换位，作者写的距离从未生效",
                    "补上 " + TraversalRules.DistanceParamKey + "=（换位最大距离，米；典型 12）"));
            }

            // ② 黄：targeting=self ⇒ 友军路径不可达
            if (def.Targeting == SkillTargeting.Self)
            {
                report.Issues.Add(Yellow(YSwapTargetingSelf, "targeting",
                    "选了「" + SkillForgeFieldLabels.ParamValue("mode", TraversalRules.ToWire(mode))
                    + "」（换位）但目标形态是「自身」：选区里永远没有友军，「与队友换位」这条路不可达"
                    + "（单人时会落到「与最近敌换位」）",
                    "把目标形态改成「友方范围内」（allies_radius），友军优先、无友军才回落最近敌"));
            }
        }

        /// <summary>
        /// 语义荒谬收紧批（S1 / S2 / S3，含 S4 的 `apply_debuff` 半）：目标阵营 × 效果方向。
        /// <para>**只判「有效立即投送」**（<see cref="SkillTargetEffectDirectionRules.IsImmediateDelivery"/>）：
        /// 带任何重定向逃逸（empower / 受击修饰键 / dash / 持续区域 / 引导修饰键 / 非 instant 枚举）一律不判 ——
        /// 那时效果打的是被攻击者 / 攻击者 / 落点 / 进入者，而不是选区里的那个对象。</para>
        /// <para>三档（尘拍板严重度）：`allies_radius × 敌对方向` = 红（第 2 轮补口：敌选区 + 友向过滤 × **仅 damage/dot** 也走同一个红码）；
        /// `self × 敌对方向` = 黄；`敌方选区（非 friendly/all/tamed 过滤）× 纯友方方向` = 黄。判据材料全走单源
        /// <see cref="SkillTargetEffectDirectionRules"/>（本方法不另写一份方向表）。</para>
        /// </summary>
        private static void CheckTargetEffectDirection(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            if (!SkillTargetEffectDirectionRules.IsImmediateDelivery(def)) return;

            if (def.Targeting == SkillTargeting.AlliesRadius)
            {
                if (!SkillTargetEffectDirectionRules.HasHostilePayload(def.Payloads)) return;
                report.Issues.Add(Red(RAlliesTargetHostileEffect, "targeting",
                    "目标形态是「友方范围内」、投送是「立即」，但效果块是「伤害/持续伤害/减益」：这会对**你的队友**造成伤害",
                    "把目标形态改成敌方形态；或把效果块换成增益/治疗类"));
                return;
            }

            if (def.Targeting == SkillTargeting.Self)
            {
                if (!SkillTargetEffectDirectionRules.HasHostilePayload(def.Payloads)) return;
                report.Issues.Add(Yellow(YSelfTargetHostileEffect, "targeting",
                    "目标形态是「自身」且投送是「立即」，但效果块是「伤害/持续伤害/减益」：这会对**你自己**造成负面效果（自伤）",
                    "若想做「命中敌人的技能」，把目标形态改成敌方形态；若确实要做自伤/自爆，忽略本提示"));
                return;
            }

            if (SkillTargetEffectDirectionRules.IsEnemyTargeting(def.Targeting))
            {
                if (SkillTargetEffectDirectionRules.IsFriendlyFacingCreatureFilter(def.TargetParams))
                {
                    // 第 2 轮尘拍板补口（收窄口径）：敌选区 + 生物过滤翻成友方（friendly/all/tamed）语义就是「只选友军」，
                    // 此时带真伤害/持续伤害 = 换一种写法打队友 ⇒ 与 allies_radius 同判红（复用同一个码）。
                    // **刻意只看 damage/dot、不含 apply_debuff**：内置换位技「王车易位」就是
                    // enemy_circle_self + creature_filter=friendly + apply_debuff(taunt)，算敌对会误红合法技能。
                    if (!SkillTargetEffectDirectionRules.HasDamageOrDotPayload(def.Payloads)) return;
                    report.Issues.Add(Red(RAlliesTargetHostileEffect, "target_params",
                        "目标筛的是友方（生物过滤选了「友方 / 全部 / 驯服」）、投送是「立即」，但效果块里有「伤害 / 持续伤害」：这会对**你的队友**造成伤害",
                        "把「生物过滤」改回「敌方」或「自动」；或把效果块换成增益/治疗类"));
                    return;
                }
                if (!SkillTargetEffectDirectionRules.HasOnlyFriendlyPayload(def.Payloads)) return;
                report.Issues.Add(Yellow(YEnemyTargetFriendlyEffect, "target_params",
                    "目标筛的是敌人，但效果块是「增益/治疗/净化」：这会**给敌人加血加增益**（大概率误配）",
                    "若要给友军增益，把目标形态改成「友方范围内」；或在目标层把「生物过滤」设为「友方」"));
            }
        }

        /// <summary>
        /// 语义荒谬收紧批（S9）：同一条定义里两个效果块**完全相同**（同类型 + 同参数 + 同块级时机 + 同曲线）
        /// ⇒ 黄 <see cref="YDuplicatePayloadBlock"/>。
        /// <para>「同种块不同参数」合法（不同伤害类型 / 不同增益属性），不报；带块级条件或嵌套子技能的块
        /// 不参与比较（判据单源 <see cref="SkillTargetEffectDirectionRules.IsSamePayloadBlock"/>）。</para>
        /// </summary>
        private static void CheckDuplicatePayloadBlock(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null || def.Payloads.Count < 2) return;
            // 每个「多出来」的重复块报一次（3 块全同 ⇒ 2 条，不是 3 条）：j 只跟它前面第一个与它相同的块配对。
            for (int j = 1; j < def.Payloads.Count; j++)
            {
                for (int i = 0; i < j; i++)
                {
                    if (!SkillTargetEffectDirectionRules.IsSamePayloadBlock(def.Payloads[i], def.Payloads[j])) continue;
                    report.Issues.Add(Yellow(YDuplicatePayloadBlock, "payloads[" + j + "].kind",
                        "第 " + (j + 1) + " 个效果块与第 " + (i + 1) + " 个效果块完全相同（同类型同参数）：重复添加了同一个效果",
                        "删掉其中一个；想叠加效果请调大该块的数值，或换一个不同的类型/属性"));
                    break;
                }
            }
        }

        /// <summary>
        /// M8-10：`gcd` 已拍板后置（2026-11-27），本阶段运行时不消费 —— 写 true 不生效，明确提示而不是静默。
        /// </summary>
        private static void CheckGcdNotWired(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.GcdEnabled) return;
            report.Issues.Add(Yellow(YGcdNotWired, "gcd",
                "公共冷却（GCD）按拍板（2026-11-27）作为候选默认关，本阶段运行时不生效",
                "把 gcd 关掉，或等 GCD 实装后再打开"));
        }

        /// <summary>
        /// C32 控制递减（control_dr）消费端 lint（W2b-2 实装口径，替代原「未实装」黄）。
        /// 判据材料全部来自 Core 单源 <see cref="SkillControlDrRules"/> 的消毒位（本处**零第二份值域数学**）：
        ///   · enabled=false ⇒ 本规则一条不出（缺省关零哨人；嵌套数值键的既有 CheckRange 红仍在原轨）；
        ///   · ratio/window NaN/±Inf ⇒ 红（NaN 能绕过 `SkillDefFieldRange.Contains`，而运行时回落中性）；
        ///   · 有效 ratio=0 且 immune_at≤0 ⇒ 黄（开了等于关）；
        ///   · ratio=1 且 immune_at≤0 ⇒ 黄（第 2 次起时长 0；想要硬免控应配 immune_at）。
        /// 越界值（ratio&gt;1 / window&lt;0 / immune_at&lt;0）已由 CheckRange 红拦，本规则不叠第二条。
        /// </summary>
        private static void CheckControlDrEffect(SkillDefV3 def, SkillDefLintReport report)
        {
            SkillDefControlDrV3 c = def != null ? def.ControlDr : null;
            if (c == null || !c.Enabled) return;

            bool ratioNotFinite = float.IsNaN(c.Ratio) || float.IsInfinity(c.Ratio);
            bool windowNotFinite = float.IsNaN(c.Window) || float.IsInfinity(c.Window);
            bool ratioDirty, ratioClamped;
            float ratio = SkillControlDrRules.SanitizeRatio(c.Ratio, out ratioDirty, out ratioClamped);
            bool windowDirty;
            SkillControlDrRules.SanitizeWindow(c.Window, out windowDirty);
            bool immuneAtDirty;
            int immuneAt = SkillControlDrRules.SanitizeImmuneAt(c.ImmuneAt, out immuneAtDirty);

            if (ratioNotFinite)
            {
                report.Issues.Add(Red(RControlDrRatioNotFinite, "control_dr.ratio",
                    L.F("forge_control_dr_ratio_not_finite", SkillParamSyntax.Fmt(c.Ratio)),
                    L.T("forge_control_dr_ratio_not_finite_hint")));
            }
            if (windowNotFinite)
            {
                report.Issues.Add(Red(RControlDrWindowNotFinite, "control_dr.window",
                    L.F("forge_control_dr_window_not_finite", SkillParamSyntax.Fmt(c.Window)),
                    L.T("forge_control_dr_window_not_finite_hint")));
            }

            // 越界值（ratio>1 / window<0 / immune_at<0）走 CheckRange 红，本规则不叠第二条
            if (ratioNotFinite || windowNotFinite || ratioClamped) return;

            if (ratio <= 0f && immuneAt <= 0)
            {
                report.Issues.Add(Yellow(YControlDrNoEffect, "control_dr.enabled",
                    L.T("forge_control_dr_no_effect"), L.T("forge_control_dr_no_effect_hint")));
                return;
            }

            if (ratio >= 1f && immuneAt <= 0)
            {
                report.Issues.Add(Yellow(YControlDrRatioFullBlock, "control_dr.ratio",
                    L.F("forge_control_dr_ratio_full_block", SkillParamSyntax.Fmt(ratio)),
                    L.T("forge_control_dr_ratio_full_block_hint")));
            }
        }

        /// <summary>
        /// M4（P0-6）载荷命中半径的 wire 键名（单源：reader/writer 用同一字面量；lint 的跨形态黄也用它）。
        /// 注意与**投送/载荷域**既有的 `hit_radius`（投射物命中判定球半径，SkillProjectileExtras）同名不同义：
        /// 本键在这些位置是 `empower.hit_radius`（empower 块的结构字段），从不进 params 字典，两条消费链互不相交。
        /// </summary>
        private const string EmpowerHitRadiusKey = "hit_radius";

        /// <summary>
        /// B 波 B1：矿/石特攻倍率的 wire 键名（单源：reader/writer/lint 同一字面量）。
        /// 与 <see cref="EmpowerHitRadiusKey"/> 同层（empower 块结构字段，从不进 params 字典）。
        /// </summary>
        private const string EmpowerTerrainMultKey = "terrain_mult";

        /// <summary>
        /// 弹射链两个 wire 键名（单源：reader/writer/lint 同一字面量）。
        /// 与 <see cref="EmpowerHitRadiusKey"/> 同层（empower 块结构字段，从不进 params 字典）；
        /// 与投送/载荷域的 `bounce`（投射物弹壁次数，SkillProjectileExtras）**同名不同义**，两条消费链不相交。
        /// </summary>
        private const string EmpowerBounceCountKey = "bounce_count";

        /// <summary>`empower.bounce_radius` 的 wire 键名（同 <see cref="EmpowerBounceCountKey"/>）。</summary>
        private const string EmpowerBounceRadiusKey = "bounce_radius";

        /// <summary>`empower.homing` 的 wire 键名（同 <see cref="EmpowerBounceCountKey"/>；瞄准型赋能的追踪速率）。</summary>
        private const string EmpowerHomingKey = "homing";

        /// <summary>
        /// B4 赋能（empower）消费端 lint（W2b-5b，命中钩子已实装后的口径）：
        /// ① <see cref="REmpowerNoPayload"/>（红）：delivery=empower 但 empower 块/attack_payload 缺一 ——
        ///    施放只会进入赋能态而不发射任何载荷（旁表也不注册），保存就是“空放”；
        /// ② <see cref="YEmpowerUnlimitedWindow"/>（黄）：Resolve 后 TimeLimited=CountLimited=false（双不限）——
        ///    武装后永不自然到期，只能靠重施或出世界结束（设计 §3.5）；
        /// ③ <see cref="YEmpowerCountHigh"/>（黄）：计数窗次数 > <see cref="EmpowerCountAdvisoryMax"/>（仅 advisory）。
        /// 闸门：<c>!def.Enabled</c> / 非 empower 投送 ⇒ 一条不出；窗口判据全来自 <see cref="SkillEmpowerRules.Resolve"/>，
        /// 禁在 lint 里另写一份「T=0 且 N=0」比较（否则与运行时求值分叉）。
        /// </summary>
        private static void CheckEmpowerEffect(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;

            // M4（P0-6）：`hit_radius` 的**唯一消费点**是 empower 投送（命中钩子补选目标）。
            // 写在别的投送形态的 empower 块里 = 运行时不读（静默失效）⇒ 复用既有黄
            // param_not_consumed_by_shape（与 07 refine#3 投送参数同码，**不新增码**）。
            // 闸门同 weapon_filter：定义未启用 ⇒ 一条不出（关着 = 死配置，不哨人）。
            if (def.Delivery != SkillDelivery.Empower
                && def.Empower != null
                && SkillEmpowerTargetRules.IsSplashActive(def.Empower.HitRadius))
            {
                report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + EmpowerHitRadiusKey,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerHitRadiusKey) + "」只在「empower」投送里生效，"
                    + "当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                    + "」，写在这里运行时会忽略它",
                    "删掉该键，或把投送形态换成「empower」"));
            }

            // 瞄准型赋能的追踪速率：`homing` 的唯一消费点也是 empower 投送（`Projectile.Setup` 补丁查账本）。
            // 写在别的投送形态的 empower 块里 = 运行时不读（静默失效）⇒ 复用同一黄码，**不新增码**。
            // 基准口径：值 ≤ 0（未声明）不报；NaN 也不报（比较恒假）——运行时消毒成 0，方向保守。
            if (def.Delivery != SkillDelivery.Empower
                && def.Empower != null
                && def.Empower.Homing > 0f)
            {
                report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + EmpowerHomingKey,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerHomingKey) + "」只在「empower」投送里生效，"
                    + "当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                    + "」，写在这里运行时会忽略它",
                    "删掉该键，或把投送形态换成「empower」"));
            }

            // B 波 B1：`terrain_mult` 的**唯一消费点**是地形伤害前缀（只认 empower 窗口快照）。
            // 写在别的投送形态的 empower 块里 = 运行时不读（静默失效）⇒ 复用同一黄码，**不新增码**。
            // 闸门同上：定义未启用 ⇒ 一条不出（关着 = 死配置，不哨人）。
            // 基准口径：值 = 1（未声明）不报；NaN 也不报（比较恒假）——运行时消毒成 1，方向保守。
            if (def.Delivery != SkillDelivery.Empower
                && def.Empower != null
                && def.Empower.TerrainMult > TerrainBonusRules.MinTerrainMult)
            {
                report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + EmpowerTerrainMultKey,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerTerrainMultKey) + "」只在「empower」投送里生效，"
                    + "当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                    + "」，写在这里运行时会忽略它",
                    "删掉该键，或把投送形态换成「empower」"));
            }

            // 弹射链（empower.bounce_count / bounce_radius）两条黄，闸门同 hit_radius/terrain_mult（未启用 ⇒ 一条不出）：
            // ① 跨形态：写在非 empower 投送的 empower 块里 = 运行时不读（静默失效）⇒ 复用同一黄码 param_not_consumed_by_shape，
            //    **不新增码**；逐键报（只报了非 0 的那个，两个都写了就两条 —— 作者要一次看全）。
            // ② 半成品：empower 投送里「名数 > 0 但半径 = 0」或反之 ⇒ 运行时按未声明处理（不弹射）= 写了等于没写。
            //    这不是红：单个键合法、保存不阻，运行时方向保守（不弹射 = 旧行为）；但它极难自己发现，所以必须有一条黄点名
            //    缺的是哪个键（`bounce_count=4` 而 `bounce_radius` 空 = 玩家眼里「弹射箭不弹射」）。
            SkillDefEmpowerV3 emp = def.Empower;
            if (emp != null)
            {
                bool bothUnset = emp.BounceCount == SkillBounceRules.BounceCountUnset
                    && emp.BounceRadius == SkillBounceRules.BounceRadiusUnset;
                if (def.Delivery != SkillDelivery.Empower)
                {
                    if (emp.BounceCount != SkillBounceRules.BounceCountUnset)
                    {
                        report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + EmpowerBounceCountKey,
                            "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerBounceCountKey) + "」只在「empower」投送里生效，"
                            + "当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                            + "」，写在这里运行时会忽略它",
                            "删掉该键，或把投送形态换成「empower」"));
                    }
                    if (emp.BounceRadius != SkillBounceRules.BounceRadiusUnset)
                    {
                        report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + EmpowerBounceRadiusKey,
                            "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerBounceRadiusKey) + "」只在「empower」投送里生效，"
                            + "当前投送形态是「" + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery))
                            + "」，写在这里运行时会忽略它",
                            "删掉该键，或把投送形态换成「empower」"));
                    }
                }
                else if (!bothUnset && !SkillBounceRules.IsBounceActive(emp.BounceCount, emp.BounceRadius))
                {
                    string missingKey = SkillBounceRules.SanitizeCount(emp.BounceCount) > 0
                        ? EmpowerBounceRadiusKey : EmpowerBounceCountKey;
                    report.Issues.Add(Yellow(YParamNotConsumedByShape, "empower." + missingKey,
                        "弹射链配置不完整：「" + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerBounceCountKey) + "」与「"
                        + SkillForgeFieldLabels.ParamKeyWithWire(EmpowerBounceRadiusKey) + "」必须同时 > 0 才会弹射，"
                        + "缺的那一项现在是 0（= 未声明）⇒ 运行时按不弹射处理",
                        "补上「" + SkillForgeFieldLabels.ParamKeyWithWire(missingKey) + "」，或把另一个也改回 0（= 不弹射）"));
                }
            }

            if (def.Delivery != SkillDelivery.Empower) return;

            // W2b-8a / R-K8（F3）：赋能投送与扩展机制钩子互斥。
            // 实读 SkillPrimitiveRunner：6 扩展钩子分发在投送分支**之前**（B5b 战斗 4 值硬退役后注册表只剩 6 个），“已注册且接管”即 `return true`，
            // 于是后面的 empower 分支永不执行 ⇒ 账本不 Arm（就是“施放上状态”整条静默失效）。
            // （钩子未注册时仍会走到 empower 分支；但“注册没注册”不属于定义自身属性，作者无法从 JSON 看出来 ⇒ 一律报红。）
            // 现网零 empower 定义 ⇒ 落地零迁移。归为红而非黄：这不是“可能过强”，而是“配了必然不按预期工作”。
            if (def.SpecialHandler != SkillSpecialHandler.None)
            {
                report.Issues.Add(Red(REmpowerSpecialHandlerConflict, "special_handler",
                    L.F("forge_empower_special_handler_conflict", SkillV2Enums.ToWire(def.SpecialHandler)),
                    L.T("forge_empower_special_handler_conflict_hint")));
            }

            SkillDefEmpowerV3 empower = def.Empower;
            if (empower == null)
            {
                report.Issues.Add(Red(REmpowerNoPayload, "empower.attack_payload",
                    L.T("forge_empower_no_payload"), L.T("forge_empower_no_payload_hint")));
                return;   // 空赋能：后面的窗口建议无意义（先修载荷）
            }
            // S5b（2026-12-17）：trigger_point 线值闭集（单源 SkillSwingTriggerRules）。空 = 缺省 on_hit 合法。
            if (!string.IsNullOrEmpty(empower.TriggerPoint) && !SkillSwingTriggerRules.IsKnownTriggerPoint(empower.TriggerPoint))
            {
                report.Issues.Add(Red(REnumInvalid, "empower.trigger_point",
                    "触发时机（empower.trigger_point）取值「" + empower.TriggerPoint + "」不在允许值内（只认 on_hit / on_swing_end）",
                    "改成 on_hit（命中时）或 on_swing_end（挥砍时）"));
            }
            // P2 小机制片 B：窗口的携带物有两种 —— `attack_payload`（命中附伤）或 `homing`（弹道追踪，瞄准型写法）。
            // 两者都无 = 真空赋能 ⇒ 仍然红（判据单源 = <see cref="SkillEmpowerSpec.HasCarrier"/> + 计划非空）。
            if (empower.AttackPayload == null && !SkillEmpowerRules.Resolve(empower).HasCarrier)
            {
                report.Issues.Add(Red(REmpowerNoPayload, "empower.attack_payload",
                    L.T("forge_empower_no_payload"), L.T("forge_empower_no_payload_hint")));
                return;   // 空赋能：后面的窗口建议无意义（先修载荷）
            }

            bool swingTrigger = SkillSwingTriggerRules.IsSwingTrigger(empower);
            if (swingTrigger && !SkillSwingTriggerRules.HasLaunchPayload(empower))
            {
                report.Issues.Add(Red(RSwingTriggerRequiresLaunchPayload, "empower.attack_payload",
                    "触发时机是「挥砍时」时，效果块只能是发射投射物（launch_projectile）：挥砍结束那一刻没有命中目标，"
                    + "其它效果块无法结算（合法载荷：" + SkillSwingTriggerRules.AllowedPayloadKindWireList + "）",
                    "把效果块换成发射投射物（工坊里选「攻击时附带」+ 投送「投射物」+ 一个伤害块），或把触发时机改回「命中时」"));
            }

            SkillEmpowerSpec spec = SkillEmpowerRules.Resolve(empower);
            if (!spec.Openable) return;   // 脏值拒绝武装由运行时口径单独处理；本轮不出与本规则无关的红黄

            if (spec.UnlimitedWindow)
            {
                if (swingTrigger)
                {
                    report.Issues.Add(Red(RSwingTriggerBothUnlimited, "empower.window_time",
                        "「挥砍时」窗口既不限时（window_time=0）也不限次（window_count=0）：武装后永不自然到期，"
                        + "玩家没有关闭手段（永久效果请用开关技）",
                        "至少声明窗口时长或窗口次数之一（例如 5 秒 / 3 次）"));
                }
                else
                {
                    report.Issues.Add(Yellow(YEmpowerUnlimitedWindow, "empower.window_time",
                        L.T("forge_empower_unlimited_window"), L.T("forge_empower_unlimited_window_hint")));
                }
            }
            if (spec.CountLimited && spec.WindowCount > EmpowerCountAdvisoryMax)
            {
                report.Issues.Add(Yellow(YEmpowerCountHigh, "empower.window_count",
                    L.F("forge_empower_count_high", spec.WindowCount, EmpowerCountAdvisoryMax),
                    L.F("forge_empower_count_high_hint", EmpowerCountAdvisoryMax)));
            }
        }

        /// <summary>
        /// B3 武器过滤（weapon_filter）消费端 lint（W2b-5b）：
        /// ① 值域红：枚举越界（Reader 闭集只有 any/bow_only/melee_only）—— 运行时按「不过滤」处理，
        ///    但配置的作者意图已丢失，能存不能赌；用通用 <see cref="REnumInvalid"/>（与其它枚举同码）。
        /// ② <see cref="YWeaponFilterNotConsumed"/>（黄）：声明了过滤但投送不是 empower —— 命中钩子是唯一消费点，
        ///    “配了不生效”提前说出来（面板置灰已于 W2b-8a 解除：运行时已消费 ⇒ 表面改回正常可编辑，不再是 TopLevelRow）。
        /// 闸门：<c>!def.Enabled</c> ⇒ 一条不出（关着 = 死配置，与 control_dr/empty_cast 同口径）。
        /// </summary>
        private static void CheckWeaponFilterEffect(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;
            SkillDefWeaponFilterV3 filter = def.WeaponFilter;
            if (filter == null) return;

            if (!SkillEmpowerRules.IsKnownWeaponFilter(filter.Filter))
            {
                report.Issues.Add(Red(REnumInvalid, "weapon_filter.filter",
                    "字段「weapon_filter.filter」取值越界（闭集只有 any / bow_only / melee_only），运行时按「不过滤」处理",
                    "改成 any / bow_only / melee_only 之一"));
                return;
            }

            if (def.Delivery != SkillDelivery.Empower)
            {
                report.Issues.Add(Yellow(YWeaponFilterNotConsumed, "weapon_filter.filter",
                    L.F("forge_weapon_filter_not_consumed",
                        SkillDefV3Wire.WeaponFilterToWire(filter.Filter)),
                    L.T("forge_weapon_filter_not_consumed_hint")));
            }

            // 批 3 · P1-13 / 兽武魂小片：① 红 weapon_filter_contradiction —— filter 与 skill_types 交集恒空
            // （已声明的词至少有一个过不了 kind 门 ⇒ 配置永远不触发）；
            // ② 黄 weapon_filter_too_narrow —— hands 写了且 skill_types 恰好 1 词（窄交集容易「技能像失效」）。
            // 词到技能的映射单源 = SkillWeaponFilterRules.TryMapSkillType；kind 门单源 = SkillWeaponFilterRules.KindAllows
            // （禁在此另写第二份 10 词表 / 第二份「melee_only 排谁」规则）：
            //   · melee_only ∧ {bows,crossbows} ⇒ 红（既有）；
            //   · bow_only ∧ 任一非弓弩词 ⇒ 红（既有，含新词 unarmed）；
            //   · **新** melee_only ∧ unarmed ⇒ 红（本轮新增词暴露的第三个组合：徒手不是近战武器技能）；
            //   · any ∧ unarmed ⇒ 绿（KindAllows 的显式徒手例外，兽武魂赋能的正解写法）。
            int mask = 0;
            string typeError;
            if (filter.SkillTypes != null && SkillWeaponFilterRules.TryParseSkillTypes(filter.SkillTypes, out mask, out typeError) && mask != 0)
            {
                bool contradicted = false;
                foreach (string word in SkillWeaponFilterRules.SkillTypeNames)
                {
                    int skillType;
                    if (!SkillWeaponFilterRules.TryMapSkillType(word, out skillType)) continue;
                    if ((mask & (1 << skillType)) == 0) continue;
                    if (SkillWeaponFilterRules.KindAllows(filter.Filter, mask, skillType)) continue;
                    contradicted = true;
                    break;
                }
                if (contradicted)
                {
                    report.Issues.Add(Red(RWeaponFilterContradiction, "weapon_filter.skill_types",
                        L.T("forge_weapon_filter_contradiction"), L.T("forge_weapon_filter_contradiction_hint")));
                }
            }

            if (filter.Hands != SkillWeaponHands.Any && CountSkillTypeWords(mask) == 1)
            {
                report.Issues.Add(Yellow(YWeaponFilterTooNarrow, "weapon_filter.skill_types",
                    L.T("forge_weapon_filter_too_narrow"), L.T("forge_weapon_filter_too_narrow_hint")));
            }
        }

        /// <summary>skill_types 掩码里的词数（weapon_filter_too_narrow 判据）。</summary>
        private static int CountSkillTypeWords(int mask)
        {
            int count = 0;
            int m = mask;
            while (m != 0)
            {
                count += m & 1;
                m >>= 1;
            }
            return count;
        }

        /// <summary>
        /// 该参数键在**本定义现有效果块 kind 并集**里的第一个消费者；一个都没有 ⇒ false。
        /// 单源 <see cref="SkillParamRules.IsPayloadKeyConsumedByKind"/>（与运行时 per-kind 放行表同一张）。
        /// </summary>
        private static bool TryGetPayloadKindConsumer(SkillDefV3 def, string key, out SkillPayloadKind kind)
        {
            kind = default(SkillPayloadKind);
            if (def == null || def.Payloads == null || string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p == null) continue;
                if (!SkillParamRules.IsPayloadKeyConsumedByKind(p.Kind, key)) continue;
                kind = p.Kind;
                return true;
            }
            return false;
        }

        /// <summary>
        /// W2b-8a / W2b-7 N1：数值 `lifetime` 写在**持续性区域 / 位移**投送上 ⇒ 黄。
        /// 为何是“软诊断退化”修法：W2b-7 把 `lifetime` 扩到三形态消费时，`IsDeliveryKeyConsumedByShape`
        /// 只能回答“这个键在这个形态上有没有人读”，**看不到值**；于是 zone/dash 上写数值 lifetime 时
        /// 原来那条「写了没人读」的黄字消失了，而运行时（`TraversalRuntime` 传送门取 duration；区域不读 lifetime）
        /// 其实完全不读这个数值 —— 属于静默失效。本规则只补“值”这味信息，**不改**那个四处共用的判据签名。
        /// 另外两味：词表外/脏值（`lifetime=abc`）归红 <see cref="RLifetimeValueInvalid"/>（在 CheckParamValues 里），
        /// 此处只管合法数字（`whileChanneling` token 合法，不报）。
        /// </summary>
        private static void CheckLifetimeNumericIgnored(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;
            if (def.DeliveryParams == null) return;
            string raw;
            if (!def.DeliveryParams.TryGetValue(SkillProjectileExtras.KeyLifetime, out raw)) return;
            string v = raw == null ? "" : raw.Trim();
            if (v.Length == 0) return;
            float numeric;
            if (!SkillParamSyntax.TryParseNumber(v, out numeric)) return;   // token 合法；坏值归红字
            if (def.Delivery == SkillDelivery.Projectile) return;          // 弹道是数值 lifetime 的唯一消费者
            if (def.Delivery != SkillDelivery.PersistentZone && def.Delivery != SkillDelivery.DashMove) return;
            // 其余形态（instant / 引导 / 多段 …）由既有 CheckDeliveryShapeConsumption 的「写了没人读」黄负责，禁双报。
            report.Issues.Add(Yellow(YLifetimeNumericIgnored, "delivery_params",
                L.F("forge_lifetime_numeric_ignored",
                    SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(def.Delivery)),
                    SkillProjectileExtras.WhileChannelingToken),
                L.T("forge_lifetime_numeric_ignored_hint")));
        }

        /// <summary>
        /// 本仓自己读写的状态效果名（撞名必然被宿主拒绝接管）。
        /// 出处：`src/DdBuffs.cs:365`（"Rested" 取图标/模板）、`src/DdBuffs.cs:769`（"Burning"/"SE_Burning" 火焰候选）。
        /// **不是**原版 SE 全集（那要查 ObjectDB）——全集走 <see cref="SkillDefLintOptions.KnownStatusEffectNames"/> 注入。
        /// </summary>
        private static readonly string[] PassiveLinkMarkerNameCollisions = { "Rested", "Burning", "SE_Burning" };

        /// </summary>
        /// <summary>
        /// 批 C P3a（P2 并入反局面）：被动定义上是否**真写了**主动侧专属键（默认值不算写）；
        /// 返回首个命中的键名，无则 null。判据全部读默认值对比，不另写白名单。
        /// </summary>
        private static string ActiveFieldWrittenOnPassive(SkillDefV3 def)
        {
            if (def == null) return null;
            if (def.Payloads != null && def.Payloads.Count > 0) return "payloads";
            if (def.SpecialHandler != SkillSpecialHandler.None) return "special_handler";
            if (def.Targeting != SkillTargeting.Self) return "targeting";
            if (def.Delivery != SkillDelivery.Instant) return "delivery";
            if (def.TargetParams != null && def.TargetParams.Count > 0) return "target_params";
            if (def.DeliveryParams != null && def.DeliveryParams.Count > 0) return "delivery_params";
            SkillDefChannelV3 ch = def.Channel;
            if (ch != null
                && (ch.Duration > 0f || ch.Min > 0f || ch.MoveSlowMult != 0f
                    || !string.Equals(ch.MovePolicy, "locked", StringComparison.Ordinal)
                    || !string.Equals(ch.TurnPolicy, "none", StringComparison.Ordinal)
                    || !string.Equals(ch.ReleaseMode, "on_release", StringComparison.Ordinal)
                    || ch.ReleaseOnInterrupt))
            {
                return "channel";
            }
            return null;
        }

        private static void CheckPassiveContainer(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || !def.Enabled) return;
            string skillId = (def.SkillId ?? "").Trim();
            bool hasEffects = PassiveDefRows.HasEffects(def);
            bool hasCondition = def.PassiveCondition != null && def.PassiveCondition.Count > 0;
            bool hasScope = !string.IsNullOrEmpty(PassiveScopeTags.Normalize(def.ScopeTag));
            bool hasContainer = hasEffects || hasCondition || hasScope;

            if (def.Kind != SkillDefKind.Passive)
            {
                // 字段放错：主动定义写了被动容器三键之一（运行时忽略）⇒ 黄（与 passive_link_on_active 同档）
                if (hasContainer)
                {
                    string field = hasEffects ? "passive_effects" : (hasCondition ? "passive_condition" : "scope_tag");
                    report.Issues.Add(Yellow(YPassiveEffectsOnActive, field,
                        L.F("forge_passive_effects_on_active", skillId, field),
                        L.T("forge_passive_effects_on_active_hint")));
                }
                return;
            }

            bool hasLink = false;

            // 批 C P3a（P2 并入反局面）：被动定义写了主动侧专属键 ⇒ 黄。
            // 与上面「主动写被动键」对称：运行期一律不读这些键，面板也已按 type 隐行，不提醒就是静默失效。
            string strayActiveField = ActiveFieldWrittenOnPassive(def);
            if (strayActiveField != null)
            {
                report.Issues.Add(Yellow(YActiveFieldsOnPassive, strayActiveField,
                    L.F("forge_active_fields_on_passive", skillId, strayActiveField),
                    L.T("forge_active_fields_on_passive_hint")));
            }

            // L1：无效果载荷且无联动声明 ⇒ 两条通道都进不去，入池必然无感（只写条件/标签也算无载荷：
            // 没有 passive_effects 就没有任何数值可落槽，规格 §2.2 E3 同判据）。不 return：条件/标签的值域面照判，给完整清单。
            if (!hasEffects && !hasLink)
            {
                report.Issues.Add(Red(RPassiveEffectsRequired, "passive_effects",
                    L.F("forge_passive_effects_required", skillId),
                    L.T("forge_passive_effects_required_hint")));
            }

            // L2/L3：效果值域（折叠后走 S1 单源值域谓词；分码 = 同一函数结论 + 三判据，避免文案匹配）
            bool effectsValid = true;
            string why;
            if (hasEffects && !PassiveDefParamRules.TryValidateEffects(def.PassiveEffects, out why))
            {
                effectsValid = false;
                string code = RPassiveEffectValueInvalid;
                var keys = new List<string>(def.PassiveEffects.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    PassiveSlot slot;
                    if (!PassiveSlotKeys.TryResolve(keys[i], out slot))
                    {
                        code = RPassiveEffectUnknownKey; // 白名单外
                        break;
                    }
                    float v;
                    if (!SkillParamSyntax.TryParseNumber(def.PassiveEffects[keys[i]], out v) || v == 0f) break; // 值域（value_invalid）
                }
                string msg;
                string hint;
                if (code == RPassiveEffectUnknownKey)
                {
                    msg = L.F("forge_passive_effect_unknown_key", skillId, why ?? "");
                    hint = L.T("forge_passive_effect_unknown_key_hint");
                }
                else
                {
                    msg = L.F("forge_passive_effect_value_invalid", skillId, why ?? "");
                    hint = L.T("forge_passive_effect_value_invalid_hint");
                }
                report.Issues.Add(Red(code, "passive_effects", msg, hint));
            }

            // L2b：键数上限（单源 SkillParamRules.MaxPassiveEffects）——独立红码，不并进 value_invalid（见码注释）。
            // 与 L2/L3 并列判定（不是 else）：键数超限时值域面照样报，玩家一次看到全部要改的点。
            if (hasEffects && def.PassiveEffects.Count > SkillParamRules.MaxPassiveEffects)
            {
                report.Issues.Add(Red(RPassiveEffectCountExceeded, "passive_effects",
                    L.F("forge_passive_effect_count_exceeded", skillId,
                        def.PassiveEffects.Count.ToString(CultureInfo.InvariantCulture),
                        SkillParamRules.MaxPassiveEffects.ToString(CultureInfo.InvariantCulture)),
                    L.T("forge_passive_effect_count_exceeded_hint")));
            }

            // L5/L6/条件值域：走 S1 单源条件谓词（chance/icd 顶层化拒收 + 五条既有判据）
            bool conditionValid = true;
            if (hasCondition && !PassiveDefParamRules.TryValidateCondition(def.PassiveTrigger, def.PassiveCondition, out why))
            {
                conditionValid = false;
                string code;
                if (def.PassiveCondition.ContainsKey(SkillParamRules.ChanceKey)
                    || def.PassiveCondition.ContainsKey(SkillParamRules.IcdKey))
                {
                    code = RPassiveConditionDuplicateSource;
                }
                else
                {
                    code = RPassiveConditionValueInvalid;
                    foreach (string key in def.PassiveCondition.Keys)
                    {
                        bool known = false;
                        for (int i = 0; i < PassiveDefParamRules.ConditionKeyList.Count; i++)
                        {
                            if (string.Equals(PassiveDefParamRules.ConditionKeyList[i], key, StringComparison.Ordinal)) { known = true; break; }
                        }
                        if (!known) { code = RPassiveConditionUnknownKey; break; }
                    }
                }
                string cMsg;
                string cHint;
                switch (code)
                {
                    case RPassiveConditionDuplicateSource:
                        cMsg = L.F("forge_passive_condition_duplicate_source", skillId, why ?? "");
                        cHint = L.T("forge_passive_condition_duplicate_source_hint");
                        break;
                    case RPassiveConditionUnknownKey:
                        cMsg = L.F("forge_passive_condition_unknown_key", skillId, why ?? "");
                        cHint = L.T("forge_passive_condition_unknown_key_hint");
                        break;
                    default:
                        cMsg = L.F("forge_passive_condition_value_invalid", skillId, why ?? "");
                        cHint = L.T("forge_passive_condition_value_invalid_hint");
                        break;
                }
                report.Issues.Add(Red(code, "passive_condition", cMsg, cHint));
            }

            // L4：mode×trigger 组合（CSV 侧解析期的判据搬到 V3 侧；link-only 壳的 trigger 闭集由 CheckPassiveLinkShell 判）
            if (!hasLink && !SkillV2Enums.IsPassiveTriggerAllowed(def.PassiveMode, def.PassiveTrigger))
            {
                report.Issues.Add(Red(RPassiveModeTriggerMismatch, "mode",
                    L.F("forge_passive_mode_trigger_mismatch", skillId,
                        SkillV2Enums.ToWire(def.PassiveMode), SkillV2Enums.ToWire(def.PassiveTrigger),
                        SkillV2Enums.DescribeAllowedTriggers(def.PassiveMode)),
                    L.T("forge_passive_mode_trigger_mismatch_hint")));
            }

            // L7：scope_tag 值域（18 词；与运行时 EvaluateScopeModifier 同一归一谓词）
            bool scopeValid = true;
            if (hasScope && !PassiveDefParamRules.TryValidateScopeTag(def.ScopeTag, out why))
            {
                scopeValid = false;
                report.Issues.Add(Red(RScopeTagUnknown, "scope_tag",
                    L.F("forge_scope_tag_unknown", why ?? ""),
                    L.T("forge_scope_tag_unknown_hint")));
            }

            // def_version 与容器匹配（S1 写入侧谓词接 lint，S2 挂账 #4）
            if (!PassiveDefParamRules.TryValidateDefVersion(def, out why))
            {
                report.Issues.Add(Red(RPassiveDefVersionTooLow, "def_version",
                    L.F("forge_passive_def_version_too_low", skillId, why ?? ""),
                    L.T("forge_passive_def_version_too_low_hint")));
            }

            // ---- 消费面（黄/红：只判效果通道定义；L1 已红的无载荷定义不叠这些） ----
            if (hasEffects && !hasLink)
            {
                // chance 归一（单源 ChancePct）：会掷点的路径上 0% ⇒ 红（永不触发）；不掷点的路径上写非全中值 ⇒ 黄（白给）
                float chancePct = PassiveRowShape.ChancePct(def.PassiveChance);
                if (PassiveDefParamRules.IsChanceConsumed(def.PassiveMode, def.PassiveTrigger))
                {
                    if (chancePct <= 0f)
                    {
                        report.Issues.Add(Red(RPassiveChanceZero, "chance",
                            L.F("forge_passive_chance_zero", skillId, SkillParamSyntax.Fmt(def.PassiveChance)),
                            L.T("forge_passive_chance_zero_hint")));
                    }
                }
                else if (chancePct < 100f)
                {
                    report.Issues.Add(Yellow(YPassiveChanceUnused, "chance",
                        L.F("forge_passive_chance_unused", skillId, SkillParamSyntax.Fmt(def.PassiveChance),
                            SkillV2Enums.ToWire(def.PassiveMode)),
                        L.T("forge_passive_chance_unused_hint")));
                }

                // 顶层 icd 写在状态型 trigger 上：引擎静默不消费（单源 SupportsIcd）
                if (def.PassiveIcd > 0f && !PassiveEventGateRules.SupportsIcd(def.PassiveTrigger))
                {
                    report.Issues.Add(Yellow(YPassiveIcdTriggerUnsupported, "icd",
                        L.F("forge_passive_icd_trigger_unsupported", skillId, SkillV2Enums.ToWire(def.PassiveTrigger)),
                        L.T("forge_passive_icd_trigger_unsupported_hint")));
                }

                // MVP-0（2026-12-15 尘拍 AC-0.2）：事件型被动写 next_attack_pct —— 事件通道不再写入该槽
                //（现役「4 秒每击 +18%」白嫖洞已堵）⇒ 该键在事件型里目前不会产生加成：黄字诚实提示，不拦保存。
                if (def.PassiveMode == PassiveMode.Event)
                {
                    string nextKey = PassiveSlotKeys.WireName(PassiveSlot.NextAttackPct);
                    string nextRaw;
                    if (def.PassiveEffects != null && def.PassiveEffects.TryGetValue(nextKey, out nextRaw))
                    {
                        float nextVal;
                        if (SkillParamSyntax.TryParseNumber(nextRaw, out nextVal) && nextVal != 0f)
                        {
                            report.Issues.Add(Yellow(YPassiveEventNextAttackInactive, "passive_effects." + nextKey,
                                L.F("forge_passive_event_next_attack_inactive", skillId, nextKey, SkillParamSyntax.Fmt(nextVal)),
                                L.T("forge_passive_event_next_attack_inactive_hint")));
                        }
                    }
                }
            }

            if (hasEffects && effectsValid && !hasLink)
            {
                // L9：scope_tag 白写（修饰槽四键全缺 ⇒ scope 修饰器权重恒 0）
                if (scopeValid && hasScope && !PassiveDefParamRules.HasScopeModifierSlot(def.PassiveEffects))
                {
                    report.Issues.Add(Yellow(YScopeTagWithoutModifierSlot, "scope_tag",
                        L.F("forge_scope_tag_without_modifier_slot", skillId, PassiveScopeTags.Normalize(def.ScopeTag)),
                        L.T("forge_scope_tag_without_modifier_slot_hint")));
                }

                // L11：抗性超上限（ApplyCaps 会削到 cap；上限单源 ResolveResistCapPct，按武魂取 60/70）
                float resistCap = PassiveEngineRules.ResolveResistCapPct(def.WuhunId);
                var rKeys = new List<string>(def.PassiveEffects.Keys);
                rKeys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < rKeys.Count; i++)
                {
                    PassiveSlot slot;
                    if (!PassiveSlotKeys.TryResolve(rKeys[i], out slot) || !PassiveSlotKeys.IsResistSlot(slot)) continue;
                    float v;
                    if (!SkillParamSyntax.TryParseNumber(def.PassiveEffects[rKeys[i]], out v)) continue;
                    if (v > resistCap)
                    {
                        report.Issues.Add(Yellow(YPassiveResistOverCap, "passive_effects",
                            L.F("forge_passive_resist_over_cap", skillId, rKeys[i],
                                SkillParamSyntax.Fmt(v), SkillParamSyntax.Fmt(resistCap)),
                            L.T("forge_passive_resist_over_cap_hint")));
                    }
                }

                // （旧 L11b「超过该槽位内置最大值」黄码已 2026-12-25 尘拍板撤除：新口径下超额靠分段累进计价，不再出黄）
            }

            // L8：条件键不被当前 trigger 消费（白写黄）；stack/distance 归零消费黄（单独码）
            if (hasCondition && conditionValid && hasEffects && !hasLink)
            {
                foreach (string key in def.PassiveCondition.Keys)
                {
                    bool zero = false;
                    for (int i = 0; i < PassiveDefParamRules.ZeroConsumedConditionKeys.Count; i++)
                    {
                        if (string.Equals(PassiveDefParamRules.ZeroConsumedConditionKeys[i], key, StringComparison.Ordinal)) { zero = true; break; }
                    }
                    if (zero)
                    {
                        report.Issues.Add(Yellow(YPassiveConditionKeyNotConsumed, "passive_condition",
                            L.F("forge_passive_condition_key_not_consumed", skillId, key),
                            L.T("forge_passive_condition_key_not_consumed_hint")));
                        continue;
                    }
                    if (!PassiveDefParamRules.IsConditionKeyConsumed(def.PassiveTrigger, key))
                    {
                        report.Issues.Add(Yellow(YPassiveConditionIgnored, "passive_condition",
                            L.F("forge_passive_condition_ignored", skillId, key, SkillV2Enums.ToWire(def.PassiveTrigger)),
                            L.T("forge_passive_condition_ignored_hint")));
                    }
                }
            }
        }

        /// <summary>
        /// <summary>
        /// M8-R3-c/D6：`teleport_targets` 的 `destination_mode` 值域红（`none` 不收）。
        /// 判据单源 <see cref="SkillDisplacementRules.TryResolveTeleportDestinationMode"/> ——
        /// 与语法层 `SkillParamRules.TryValidatePayload` 调**同一个函数**（防“语法层拒但 lint 放”的断环）。
        /// 空值 / 缺键不在这里判（分别归 <see cref="RParamValueEmpty"/> 与 <see cref="RPayloadRequiredKeyMissing"/>）。
        /// 权威执行已由 13c 实装（执行器接 TeleportTargets 分支），本 kind 不再出「未实装」黄字。
        /// </summary>
        private static void CheckTeleportTargetDestination(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Kind != SkillPayloadKind.TeleportTargets || p.Params == null) continue;
                string raw;
                if (!p.Params.TryGetValue(SkillDisplacementRules.DestinationModeKey, out raw)) continue;
                string value = raw == null ? "" : raw.Trim();
                if (value.Length == 0) continue;

                SkillDestinationMode mode;
                string reason;
                if (SkillDisplacementRules.TryResolveTeleportDestinationMode(value, out mode, out reason)) continue;
                if (!SkillDisplacementRules.TryParseDestinationMode(value, out mode)) continue;   // 词表外的值由 CheckParamValues 的 destination_mode 分支负责（M8-R3-c-r3/G1；本处只承担「词表内但不合传送语义」= none）

                report.Issues.Add(Red(RParamValueSymbol, "payloads[" + i + "].params",
                    "第 " + (i + 1) + " 个效果块「" + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind))
                    + "」的参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillDisplacementRules.DestinationModeKey)
                    + "」：" + reason,
                    "改成四态之一：" + SkillDisplacementRules.TeleportDestinationWireList));
            }
        }

        /// </summary>

        /// <summary>
        /// refine#6 P1-附：`heal_resource` 的 `duration` 只用于「过量治疗转护盾」的护盾存续，
        /// 没开 `overflow=1` 时写了也不会被读（护盾存续另有缺省秒数）。键名单源 <see cref="SkillEntityParamKeys"/>。
        /// </summary>
        /// <summary>
        /// M5（P0-7 次数型核销通道）两个黄码，判据与宿主核销点共用 Core 单源 <see cref="SkillChargeRules"/>：
        ///   黄 <see cref="YChargesWithoutConsumer"/>：`apply_buff` 写了 `attack_charges`，但 `stat`/`stat2` 不在触发维表里
        ///     ⇒ 次数永远不会被扣（条目只能限时到期）。多个无消费点 stat 合成**一条**说清楚，不逐 stat 刷屏。
        ///   黄 <see cref="YAllyChargesUnsupported"/>：只要写了 `attack_charges` 就提示「仅自身」（B6：RPC 不带次数，
        ///     队友侧退化为按时长）。本批不扩 RPC，所以这条对任何带本键的定义都成立。
        /// 值域非法（非整数 / &lt;1 / &gt;99）已由红 <see cref="RAttackChargesInvalid"/> 与语法层拒收接管，此处**不重复报**。
        /// 只判主载荷表：`empty_cast.fallback` 的次数语义与主载荷同一套运行时判据，本波不扩（与 M2 同口径）。
        /// </summary>
        private static void CheckAttackChargesSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;
                string rawCharges;
                if (!p.Params.TryGetValue(SkillParamRules.AttackChargesKey, out rawCharges)) continue;
                float charges;
                if (!SkillParamSyntax.TryParseNumber(rawCharges, out charges) || charges < 1f) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";

                // ① 无消费点的 stat：次数不会被扣（单源 SkillChargeRules.HasConsumer）
                var consumerless = new List<string>();
                AppendConsumerlessStat(p.Params, "stat", consumerless);
                AppendConsumerlessStat(p.Params, "stat2", consumerless);
                if (consumerless.Count > 0)
                {
                    report.Issues.Add(Yellow(YChargesWithoutConsumer, field,
                        blockLabel + "写了「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                        + "」，但「" + string.Join("、", consumerless) + "」没有核销点：次数永远不会被扣，条目只能等到期",
                        "换成有核销点的属性（下次攻击/暴击率/攻速/增伤/减伤/体力消耗/魂力消耗/格挡反击/护印），"
                        + "或删掉 " + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey) + " 当普通限时 buff 用"));
                }

                // ② 盟友不生效（B6 已拍板：本批仅自身）。
                // C 波 · S5（C5）收窄：**charge-only stat 不再告警** —— 收端 `RPC_ApplyAllyBuff` 已用包内
                // `maxStacks` 派生 `Charges`（不改包布局、不加 RPC），队友侧那一层**真会生效**；再报「退化为按时长」
                // 就是「明明生效了却刷警告」（规格 §5.3-4 副产品）。判据单源 = SkillChargeRules.IsChargeOnlyStat。
                if (!HasChargeOnlyStat(p.Params, "stat") && !HasChargeOnlyStat(p.Params, "stat2"))
                {
                    report.Issues.Add(Yellow(YAllyChargesUnsupported, field,
                        blockLabel + "的「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                        + "」只对自身生效：给队友时次数会丢，退化为按时长",
                        "次数 buff 目前仅自身可用（扩联机 RPC 是换包边界，归后续单）；要给队友就只依时长"));
                }
            }
        }

        /// <summary>把一个 stat 键里的「无消费点」属性名（线上名）追加进列表；解析失败/无值/有消费点都不追加。</summary>
        private static void AppendConsumerlessStat(Dictionary<string, string> parameters, string key, List<string> sink)
        {
            string raw;
            if (!parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return;
            StatusStat stat;
            if (!SkillBuffVocabulary.TryParse(raw, out stat)) return;
            if (SkillChargeRules.HasConsumer(stat)) return;
            sink.Add(SkillBuffVocabulary.ToWire(stat));
        }

        /// <summary>
        /// 该块的 `stat`/`stat2` 里有没有 **charge-only stat**（C 波 · S5 · C5 收窄 `ally_charges_unsupported` 的判据）。
        /// 解析失败/无值 ⇒ false（值域错由别处的红码报，本处不叠）。
        /// </summary>
        private static bool HasChargeOnlyStat(Dictionary<string, string> parameters, string key)
        {
            string raw;
            if (parameters == null || !parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            StatusStat stat;
            if (!SkillBuffVocabulary.TryParse(raw, out stat)) return false;
            return SkillChargeRules.IsChargeOnlyStat(stat);
        }

        /// <summary>
        /// 批 3 · P1-3：`apply_buff:stat=attack_interval_pct` 没写 `attack_charges` ⇒ 黄（常驻态永久免弩间隔）。
        /// 判据：stat/stat2 命中本维且无 attack_charges 键（含写了但 &lt;1 的无效值）。
        /// </summary>
        private static void CheckAttackIntervalSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyBuff) continue;

                bool isInterval = HasIntervalStat(p.Params, "stat") || HasIntervalStat(p.Params, "stat2");
                if (!isInterval) continue;

                string rawCharges;
                float charges;
                bool hasCharges = p.Params.TryGetValue(SkillParamRules.AttackChargesKey, out rawCharges)
                    && SkillParamSyntax.TryParseNumber(rawCharges ?? "", out charges) && charges >= 1f;
                if (hasCharges) continue;

                string field = "payloads[" + i + "].params";
                string blockLabel = "第 " + (i + 1) + " 个效果块「"
                    + SkillForgeFieldLabels.PayloadKind(SkillV2Enums.ToWire(p.Kind)) + "」";
                report.Issues.Add(Yellow(YAttackIntervalWithoutCharges, field,
                    blockLabel + "写了「弩射击间隔」但没写「"
                    + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                    + "」：常驻状态下弩会永久免间隔",
                    "加上 " + SkillForgeFieldLabels.ParamKeyWithWire(SkillParamRules.AttackChargesKey)
                    + " 限定发数，或接受这是常驻强度"));
            }
        }

        /// <summary>该块的 stat/stat2 里有没有 attack_interval_pct（线上名判定，词表单源）。</summary>
        private static bool HasIntervalStat(Dictionary<string, string> parameters, string key)
        {
            string raw;
            if (!parameters.TryGetValue(key, out raw) || string.IsNullOrEmpty(raw)) return false;
            StatusStat stat;
            if (!SkillBuffVocabulary.TryParse(raw, out stat)) return false;
            return stat == StatusStat.AttackIntervalPct;
        }

        /// <summary>
        /// 批 3 · P1-4：`apply_debuff:stat=root` 的 value ≠ 100 ⇒ 黄 root_value_not_full：
        /// 不足 100 会退化为减速同通道（不是「新组件按比例缩放」）；超出 100 会被钳回 100。
        /// 不写 value = 用缺省满值（100）⇒ 不报。只判主载荷表（与破甲同口径）。
        /// </summary>
        private static void CheckRootSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyDebuff) continue;
                string rawStat;
                if (!p.Params.TryGetValue("stat", out rawStat)) continue;
                SkillDebuffKind kind;
                if (!SkillDebuffVocabulary.TryParse(rawStat, out kind) || kind != SkillDebuffKind.Root) continue;

                string rawValue;
                float pct;
                if (!p.Params.TryGetValue("value", out rawValue)) continue;
                if (!SkillParamSyntax.TryParseNumber(rawValue ?? "", out pct)) continue;
                if (pct == SkillRootRules.FullRootPct) continue;

                report.Issues.Add(Yellow(YRootValueNotFull, "payloads[].params",
                    "束缚幅度「" + rawValue + "」不是满值 100：不足 100 会退化为减速同通道（只减移速不清零），"
                    + "超出 100 会被钳回 100",
                    "要真定身写 value=100（或不写 value 用缺省满值）；只想要减速直接用 stat=slow"));
            }
        }

        /// <summary>
        /// 2026-12-09 片 3a（待办 #19）：`summon` 效果块必须写 `unit`（红 <see cref="RSummonUnitRequired"/>）。
        /// <para>扫描面走 <see cref="SkillGovernanceRules.EnumerateAllPayloads"/>（赋能/空放/关闭/真身/段覆盖 + 真身两档字典），
        /// 与写门/面板同一条容器清单：**不继承** <see cref="CheckRootSemantics"/> 的「只扫 def.Payloads」旧缺陷——
        /// empower.attack_payload 里的召唤块同样是真配置（`SkillPayloadGovernanceSitesTests` 已实证 summon 可进赋能容器）。</para>
        /// <para>缺键与空串同判（旧哨兵）：两者在运行期都只能落到 Boss 专用的旧幻影通道。</para>
        /// </summary>
        private static void CheckSummonUnitRequired(SkillDefV3 def, SkillDefLintReport report)
        {
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Kind != SkillPayloadKind.Summon) continue;
                string raw;
                string unit = site.Params != null && site.Params.TryGetValue(SkillEntityParamKeys.Unit, out raw)
                    ? (raw ?? "").Trim()
                    : "";
                if (unit.Length > 0) continue;
                report.Issues.Add(Red(RSummonUnitRequired, ControlFieldOf(site),
                    "召唤块没写「" + SkillForgeFieldLabels.ParamKeyWithWire(SkillEntityParamKeys.Unit) + "」：工坊不再提供「不写 = 幻影」这条路，"
                    + "运行时只会落到 Boss 专用的旧幻影通道（玩家自定义技召不出任何东西）",
                    "从「" + SkillForgeFieldLabels.ParamKey(SkillEntityParamKeys.Unit) + "」下拉里选一种真单位（"
                    + SkillSummonUnitCatalog.ExamplesHint + "）"));
            }
        }

        /// <summary>
        /// 2026-12-09 片 3a（Q9 拍板 stun 5 / root 5 / taunt 15 秒）：控制型减益 `duration` 超硬控帽 ⇒ 黄
        /// <see cref="YControlDurationOverCap"/>。上限三值单源 <see cref="SkillControlDurationCaps"/>（与组件 Apply 的
        /// 运行期钳制同一个常量）——所以文案只能说「会被钳」，不能说「非法」。
        /// <para>2026-12-17 D27 item10 扩同码：slow / vuln / armor_break 各 10 秒（<see cref="SkillControlDurationCaps.MaxSlowSeconds"/> /
        /// <see cref="SkillControlDurationCaps.MaxVulnSeconds"/> / <see cref="SkillControlDurationCaps.MaxArmorBreakSeconds"/>）；
        /// 仍为黄码不做红码（防 RejectLintRed 剔除老自定义技）；attack_slow 不在本码范围。</para>
        /// <para>边界：`root` 只判 value ≥ 100 的满值路径（value &lt; 100 走 ApplySlow 同通道）——
        /// 那一路归 <see cref="YRootValueNotFull"/>；value 缺省 = 满值 100，照判。</para>
        /// <para>扫描面同 <see cref="CheckSummonUnitRequired"/>：容器枚举器全扫，禁只扫 def.Payloads。</para>
        /// </summary>
        private static void CheckControlDurationOverCap(SkillDefV3 def, SkillDefLintReport report)
        {
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Kind != SkillPayloadKind.ApplyDebuff || site.Params == null) continue;
                string rawStat;
                if (!site.Params.TryGetValue("stat", out rawStat)) continue;
                SkillDebuffKind kind;
                if (!SkillDebuffVocabulary.TryParse(rawStat, out kind)) continue;
                float cap = ControlCapOf(kind);
                if (cap <= 0f) continue;
                if (kind == SkillDebuffKind.Root && !IsFullRootValue(site.Params)) continue;
                string rawDur;
                float seconds;
                if (!site.Params.TryGetValue("duration", out rawDur)) continue;
                if (!SkillParamSyntax.TryParseNumber(rawDur ?? "", out seconds)) continue;
                if (seconds <= cap) continue;
                report.Issues.Add(Yellow(YControlDurationOverCap, ControlFieldOf(site),
                    "减益时长「" + rawDur + " 秒」超过上限 " + SkillParamSyntax.Fmt(cap) + " 秒",
                    "运行时会钳到 " + SkillParamSyntax.Fmt(cap) + " 秒（写更大的数不会更久）；要更强请加大数值或加范围"));
            }
        }

        /// <summary>减益的时长帽（无帽类 ⇒ 0 = 本码不管）。单源 <see cref="SkillControlDurationCaps"/>。</summary>
        private static float ControlCapOf(SkillDebuffKind kind)
        {
            switch (kind)
            {
                case SkillDebuffKind.Stun: return SkillControlDurationCaps.MaxStunSeconds;
                case SkillDebuffKind.Root: return SkillControlDurationCaps.MaxRootSeconds;
                case SkillDebuffKind.Taunt: return SkillControlDurationCaps.MaxTauntSeconds;
                // D27 item10（2026-12-17）：slow / vuln / armor_break 硬帽 10 秒（黄码同源；runtime 同步钳）。
                case SkillDebuffKind.Slow: return SkillControlDurationCaps.MaxSlowSeconds;
                case SkillDebuffKind.Vulnerable: return SkillControlDurationCaps.MaxVulnSeconds;
                case SkillDebuffKind.ArmorBreak: return SkillControlDurationCaps.MaxArmorBreakSeconds;
                default: return 0f;
            }
        }

        /// <summary>root 是否走满值组件路径（value 缺省 = 满值；写了解析不出 ⇒ 不归本码判）。</summary>
        private static bool IsFullRootValue(Dictionary<string, string> parameters)
        {
            string raw;
            if (!parameters.TryGetValue("value", out raw)) return true;
            float pct;
            if (!SkillParamSyntax.TryParseNumber(raw ?? "", out pct)) return false;
            return pct >= SkillRootRules.FullRootPct;
        }

        /// <summary>载荷位的字段标注（主载荷保持历史的「payloads[].params」；其余带确定性路径，与写门 ReasonOf 同形）。</summary>
        private static string ControlFieldOf(SkillGovernancePayloadSite site)
        {
            return site.IsMain ? "payloads[].params" : site.Path + ".params";
        }

        /// <summary>
        /// M2（P0-4 破甲，`apply_debuff:stat=armor_break`）三码，判据与描述层共用 <see cref="ArmorBreakRules"/> 单源常量：
        ///   红 <see cref="RArmorBreakPctInvalid"/>：写了 `value` 且 ≤0 或 &gt;90（运行时会被钳制，作者看不出修正）；
        ///   黄 <see cref="YArmorBreakOverkill"/>：`value` 恰为 90（钳制上限，再高无效）；
        ///   黄 <see cref="YArmorBreakConvertsToVuln"/>：默认世界（无甲）破甲按易伤结算、只作用物理四类 —— 对每个
        ///   破甲块各提示一次（这层语义运行时静默成立，不提示就等于没写进作者脑子里）。
        /// 只判主载荷表：`empty_cast.fallback` 里的破甲块与主载荷同一套运行时判据，值域红由计划编译期拦（本波不扩）。
        /// </summary>
        private static void CheckArmorBreakSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyDebuff) continue;
                string rawStat;
                if (!p.Params.TryGetValue("stat", out rawStat)) continue;
                SkillDebuffKind kind;
                if (!SkillDebuffVocabulary.TryParse(rawStat, out kind) || kind != SkillDebuffKind.ArmorBreak) continue;

                string rawValue;
                float pct;
                if (p.Params.TryGetValue("value", out rawValue)
                    && SkillParamSyntax.TryParseNumber(rawValue ?? "", out pct))
                {
                    if (pct <= ArmorBreakRules.MinPct || pct > ArmorBreakRules.MaxPct)
                    {
                        report.Issues.Add(Red(RArmorBreakPctInvalid, "payloads[].params",
                            "破甲幅度「" + rawValue + "」超出合法区间（大于 "
                            + SkillParamSyntax.Fmt(ArmorBreakRules.MinPct) + "、最多 "
                            + SkillParamSyntax.Fmt(ArmorBreakRules.MaxPct) + "）：运行时会钳制后再用，"
                            + "你写下的数不会原样生效",
                            "改为 0.1 到 " + SkillParamSyntax.Fmt(ArmorBreakRules.MaxPct)
                            + " 之间的百分比（不写 value = 用缺省幅度）"));
                    }
                    else if (pct >= ArmorBreakRules.MaxPct)
                    {
                        report.Issues.Add(Yellow(YArmorBreakOverkill, "payloads[].params",
                            "破甲幅度已顶到钳制上限 " + SkillParamSyntax.Fmt(ArmorBreakRules.MaxPct) + "%：再高也不会更破",
                            "除非就是要顶格，写成 50~70 更好读"));
                    }
                }

                report.Issues.Add(Yellow(YArmorBreakConvertsToVuln, "payloads[].params",
                    "破甲在无甲目标上转为易伤（" + ArmorBreakRules.ConvertsToVulnNote + "）："
                    + "默认世界的怪物没有护甲，破甲只让钝/斩/刺/劈四类伤害变高",
                    "想要元素/毒/精神也变高要另配 stat=vuln；破甲对它们无效"));
            }
        }

        /// <summary>
        /// 收口片：伤害组成软提示。① 占比之和 ≠ 1 会被自动归一化（黄）；② 多个 damage/dot 块声明不同配方（黄）。
        /// 值域错误（词表外/非正数/段数超限）由计划编译红拦截，这里不重复判。
        /// </summary>
        private static void CheckCompositionHints(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null || def.Payloads == null) return;
            SkillDamageComposition first = null;
            bool mixedRecipes = false;
            var normalizedBlocks = new List<int>();
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Params == null) continue;
                if (p.Kind != SkillPayloadKind.Damage && p.Kind != SkillPayloadKind.Dot) continue;
                string raw;
                if (!p.Params.TryGetValue("composition", out raw) || string.IsNullOrWhiteSpace(raw)) continue;
                SkillDamageComposition comp;
                string err;
                if (!SkillDamageComposition.TryParse(raw, out comp, out err))
                {
                    // lint 值校验（编辑器回弹）：非法组成直接红，与计划编译期拒绝同口径
                    report.Issues.Add(Red(RCompositionInvalid, "payloads[].params",
                        "伤害组成取值非法：" + err,
                        "改成 fire@0.5+slash@0.5 这种 type@ratio 形式（段间 +、段内 @）"));
                    continue;
                }
                if (comp.WasNormalized) normalizedBlocks.Add(i + 1);   // 1-based 与卡片 UI 下标一致
                if (first == null) first = comp;
                else if (!first.HasSameRecipe(comp)) mixedRecipes = true;
            }
            // P3-4：同块多 composition 逐块重复 → 合并成一条归一黄（列效果块下标）
            if (normalizedBlocks.Count > 0)
            {
                report.Issues.Add(Yellow(YCompositionNormalized, "payloads[].params",
                    "第 " + string.Join("、", normalizedBlocks.ConvertAll(x => x.ToString())) + " 个效果块的伤害组成占比之和不为 1，会自动归一化",
                    "把各段占比改成和为 1，例如 fire@0.5+slash@0.5"));
            }
            if (mixedRecipes)
            {
                report.Issues.Add(Yellow(YCompositionMixedRecipes, "payloads[].params",
                    "多个效果块声明了不同的伤害组成配方，每个效果块按各自配方结算",
                    "确认这正是想要的效果；不需要多个配方时统一成同一组组成"));
            }
        }

        private static void CheckUnknownParamKeys(string field, Dictionary<string, string> dict, IReadOnlyList<string> knownKeys, SkillDefLintReport report, SkillDefLintOptions options)
        {
            if (dict == null || dict.Count == 0) return;
            // 严重度单源：作者面（缺省）= 黄（“尚未实装的提示”）；随包资产口径（<see cref="SkillDefLintOptions.UnknownParamKeyIsRed"/>）= 红。
            // 带一个键都没有消费端的参数发出去了，对随包 json 就是数据批没闭合，必须拦（C 波数据批 M5 零红缺口）。
            SkillDefLintSeverity severity = (options != null && options.UnknownParamKeyIsRed)
                ? SkillDefLintSeverity.Red
                : SkillDefLintSeverity.Yellow;
            var known = new HashSet<string>(knownKeys, StringComparer.Ordinal);
            foreach (var kv in dict)
            {
                if (known.Contains(kv.Key)) continue;
                report.Issues.Add(Issue(YUnknownParamKey, severity, field,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」未被任何投送/效果块消费，可能是拼写错误或尚未实装",
                    "检查拼写；确需新增参数请先在 SkillParamRules 白名单登记"));
            }
        }

        /// <summary>
        /// 参数值红校验：空值一律红（任何键的空串都无法解析）；数值键非数字红；符号键/枚举键不在值域红。
        /// 数值键判定与编辑器数值回弹共用 <see cref="SkillParamRules.IsNumericParamKey"/> 单一真源。
        /// R2-C 新增值域三片（缺一不可，都是「存得进去、试放才炸/静默无效」的断环）：
        ///   C15 `<paramref name="payloadKind"/>` 决定 stat/stat2 用增益还是减益词表；
        ///   C23 六个目标枚举键（center/sort_by/targeting_phase/over_range/creature_filter/include_players）；
        ///   C25 符号键 resource/mask/falloff/cd_scope/cd_op。
        /// M8-R3-c-r3/G1 再补一片：`destination_mode` 的词表外值（08 位移语义 + D6 传送目标都写这个键）。
        /// `<paramref name="payloadKind"/>` 缺省（null）= 目标/投送字典，不参与按 kind 分岐的判定。
        /// </summary>
        private static void CheckParamValues(string field, Dictionary<string, string> dict, SkillDefLintReport report, SkillPayloadKind? payloadKind = null)
        {
            if (dict == null || dict.Count == 0) return;
            foreach (var kv in dict)
            {
                string v = kv.Value == null ? "" : kv.Value.Trim();
                if (v.Length == 0)
                {
                    // 07 refine#4 P0：符号键空值 = 未设（照 hit_radius=0 哨兵范式），不红
                    if (SkillParamRules.AllowsEmptyValueAsUnset(kv.Key)) continue;
                    report.Issues.Add(Red(RParamValueEmpty, field,
                        "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」的值为空，无法按数值/词表解析",
                        "填写一个有效值，或删除该参数键"));
                    continue;
                }
                if (SkillParamRules.IsNumericParamKey(kv.Key) && !SkillParamSyntax.TryParseNumber(v, out float _))
                {
                    report.Issues.Add(Red(RParamValueNotNumber, field,
                        "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」的取值「" + v + "」不是数字",
                        "改为数字，例如 5"));
                }
                else if (string.Equals(kv.Key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal)
                         && !SkillParamRules.TryParseEnumParamValue(kv.Key, v, out string lifetimeAllowed))
                {
                    // W2b-8a：`lifetime` 是唯一的「数值或枚举」混合键（W2b-7/B9 已把它移出数值键集）——
                    // 旧的「数值键非数字」分支再也管不到它，而词表外的值（如 `lifetime=abc`）
                    // 以前在 lint 里一条都不报（闸门 W2b-7 探针实测红码集合为空），运行时会静默当成未设。
                    // 判据单源：SkillParamRules.TryParseEnumParamValue（语法层与 lint 共用同一个函数，禁另写一份 token 判定）；
                    // 合法值文案也取它的 allowedWireList（含驼峰 token 的写法由那张表负责）。
                    string allowed = lifetimeAllowed ?? "";
                    report.Issues.Add(Red(RLifetimeValueInvalid, field,
                        L.F("forge_lifetime_value_invalid",
                            SkillForgeFieldLabels.ParamKeyWithWire(kv.Key), v, allowed),
                        L.F("forge_lifetime_value_invalid_hint", allowed)));
                }
                else if (string.Equals(kv.Key, SkillParamRules.AttackChargesKey, StringComparison.Ordinal)
                         && payloadKind == SkillPayloadKind.ApplyBuff
                         && SkillParamSyntax.TryParseNumber(v, out float attackChargesNum)
                         && (attackChargesNum != Math.Floor(attackChargesNum)
                             || attackChargesNum < 1f
                             || attackChargesNum > SkillParamRules.MaxAttackCharges))
                {
                    // M5-part0（P0-7）：核销次数的值域红（整数 1..MaxAttackCharges）。
                    // 只在增益块上判：其它 kind 写本键已由 per-kind 白名单拒红 / lint 黄 param_not_consumed_by_kind，
                    // 再报一条值域红就是双报（同一个错就说一次）。非数字已由上面的 RParamValueNotNumber 先接管。
                    report.Issues.Add(Red(RAttackChargesInvalid, field,
                        "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」的取值「" + v + "」不是合法核销次数",
                        "改为 1 到 " + SkillParamRules.MaxAttackCharges.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " 之间的整数（1 = 下一次触发后就失效；不写 = 按旧口径，不计次数）"));
                }
                else if (SkillParamRules.IsFlagParamKey(kv.Key) && !SkillParamRules.IsFlagValue(v))
                {
                    // 27i refine：flag 键（lock_move/pierce/…）只能是 0/1，试放前拦截「只能 0 或 1」
                    report.Issues.Add(Red(RParamValueFlag, field,
                        "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」只能是 0 或 1（实际「" + v + "」）",
                        "改为 0 或 1"));
                }
                else if (string.Equals(kv.Key, DeathWardSaveRules.OnLethalCleanseKey, StringComparison.Ordinal)
                         && !DeathWardSaveRules.TryParseCleanse(v, out bool _, out SkillCleanseScope _))
                {
                    // 修复工坊组合摸底 ②：on_lethal_cleanse 词表是四词（none/all/custom/vanilla），语法层硬拒其它值；
                    // 旧面板 Toggle 写出的 0/1 曾一路绿到 TryCompile 才炸 ⇒ 值域红兜底（复用既有 param_value_symbol，
                    // 不新增 code 种类；内置库 1082 条零命中：仅 2 行 all）。
                    AddSymbolRed(report, field, kv.Key,
                        "取值「" + v + "」不在四词词表内（只认 none / all / custom / vanilla）",
                        "从下拉里选一个：" + DeathWardSaveRules.CleanseWireList);
                }
                else if (string.Equals(kv.Key, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal)
                         && !SkillDisplacementRules.TryParseDestinationMode(v, out SkillDestinationMode destinationMode))
                {
                    // M8-R3-c-r3/G1：`destination_mode` 的**词表外**值此前无人负责 ——
                    // 本函数的各值域分支都不覆盖它，而 `CheckTeleportTargetDestination` 在
                    // `TryParseDestinationMode` 失败时直接 continue（旧注释谎称「已由值域红负责」）。
                    // 判据单源：`TryParseDestinationMode` 就是语法层 `SkillV2Enums.TryParseEnumParamValue`
                    // （delivery 层）用的那个函数；错误话术取 `TryResolveTeleportDestinationMode`
                    // （语法层 teleport_targets 层与 lint 红共用的那个），保证「不在四态内」只写一次。
                    // 只在「词表外」红：`none` 在 delivery 层合法（`SkillDisplacementRules.TryResolve` 收它），
                    // teleport_targets 拒 `none` 的语义红仍归 `CheckTeleportTargetDestination`（带效果块前缀，禁双报）。
                    string destinationError;
                    SkillDisplacementRules.TryResolveTeleportDestinationMode(v, out destinationMode, out destinationError);
                    AddSymbolRed(report, field, kv.Key, destinationError,
                        "改成四态之一：" + SkillDisplacementRules.TeleportDestinationWireList);
                }
                else if (SkillParamRules.IsSymbolicDeliveryKey(kv.Key))
                {
                    // 07 refine#3：prefab 取值走原版造型白名单（单源 SkillVanillaProjectileCatalog，
                    // 与运行期 SkillProjectileExtras.Parse、编辑器真下拉用同一张表）
                    string symError;
                    string symHint;
                    if (!SkillParamRules.TryParseSymbolicDeliveryValue(kv.Key, v, out symError, out symHint))
                    {
                        AddSymbolRed(report, field, kv.Key, symError, symHint);
                    }
                }
                else if (PayloadSemanticsKeys.IsSymbolicKey(kv.Key))
                {
                    // 11 refine#3：六个语义键里的符号键走值域校验（词表/标识符单源于 PayloadSemanticsKeys，
                    // 与编辑器真下拉 ParamEnumOptions、运行期 PayloadSemantics.TryParse 同一口径）
                    string symError;
                    string symHint;
                    if (!PayloadSemanticsKeys.TryValidateSymbolicValue(kv.Key, v, out symError, out symHint))
                    {
                        AddSymbolRed(report, field, kv.Key, symError, symHint);
                    }
                }
                else if (SkillEntityParamKeys.IsSymbolicKey(kv.Key))
                {
                    // 09 实体面：formation/refresh/field_tag 的值域校验（单源 SkillEntityParamKeys，
                    // 与编辑器真下拉 ParamEnumOptions、运行期 SummonParams/ShieldParams/FieldParams 同一口径）
                    string symError;
                    string symHint;
                    if (!SkillEntityParamKeys.TryValidateSymbolicValue(kv.Key, v, out symError, out symHint))
                    {
                        AddSymbolRed(report, field, kv.Key, symError, symHint);
                    }
                }
                else if (TryGetStatValueError(kv.Key, v, payloadKind, out string statError, out string statHint))
                {
                    // R2-C/C15：stat/stat2 按效果块 kind 分供词表（增益块只认增益、减益块只认减益），
                    // 单源 SkillBuffVocabulary / SkillDebuffVocabulary 的 TryParse（与计划编译期、编辑器真下拉同一张表）
                    AddSymbolRed(report, field, kv.Key, statError, statHint);
                }
                else if (TryGetTargetEnumValueError(kv.Key, v, out string tgtError, out string tgtHint))
                {
                    // R2-C/C23：target_params 六个枚举键的值域红（单源 SkillTargetVocabulary 的六个 TryParse*，
                    // 与计划编译期 SkillPrimitivePlan.TryBuildTargeting、编辑器真下拉 ParamEnumOptions 同一张表）
                    AddSymbolRed(report, field, kv.Key, tgtError, tgtHint);
                }
                else if (TryGetPayloadVocabularyError(kv.Key, v, out string vocError, out string vocHint))
                {
                    // R2-C/C25：resource/mask/falloff/cd_scope/cd_op 的值域红（逐键复用既有词表源，不新造第二套）
                    AddSymbolRed(report, field, kv.Key, vocError, vocHint);
                }
                else if (TryGetFlagValueError(kv.Key, v, payloadKind, out string flagError, out string flagHint))
                {
                    // R2-D1/C19：flag 的冷却四字面量值域（单源 SkillCooldownFlagVocabulary）。
                    // 自由世界钩子标记名照旧放行（基线 15 行零命中），只有「形似拼错的冷却 flag」才红。
                    AddSymbolRed(report, field, kv.Key, flagError, flagHint);
                }
                else if (TryGetTypeValueError(kv.Key, v, payloadKind, out string typeError, out string typeHint))
                {
                    // R2-D1/C18 + C25：`type` 按效果块 kind 分供词表（break_terrain 四值 / cleanse 三值 /
                    // damage·dot 十值），与计划编译期、编辑器真下拉同一张表。
                    AddSymbolRed(report, field, kv.Key, typeError, typeHint);
                }
                else if (string.Equals(kv.Key, StatSourceVocabulary.ParamKey, StringComparison.Ordinal)
                         && !StatSourceVocabulary.TryParse(v, out StatSourceKind statSourceKind))
                {
                    // v3.2 第 2 步：`base` 属性源值域红。判据与语法层 CheckStatBase 同一张词表
                    // （StatSourceVocabulary.TryParse）；说人话 + 合法值建议（Choices 从词表推导）。
                    report.Issues.Add(Red(RParamValueInvalid, field,
                        "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(kv.Key) + "」的取值「" + v + "」不是合法属性源",
                        "改为属性源之一：" + StatSourceVocabulary.Choices()));
                }
            }
        }

        /// <summary>
        /// R2-D2b/H3：符号键值域红的话术单源。八个分支（投送符号键 / 六个语义键 / 实体面 / stat / 两类枚举 /
        /// 载荷词表 / flag / type）以前各写一遍同一句话术：（R3-c-r3/G1 又接入 `destination_mode`，共九类调用方）
        /// `参数键「键（线名）」：<该词表自己的错误>` + 建议值。
        /// 现在只写在这里一份（话术逐字不变）—— 收口的理由跟 docs §5.3 的 `AddMissingRequiredKeys&lt;T&gt;` 一样：
        /// 「参数键…：」这个前缀改了却漏改分支，就会出现两条口径不一的红。
        /// </summary>
        private static void AddSymbolRed(SkillDefLintReport report, string field, string key, string error, string hint)
        {
            report.Issues.Add(Red(RParamValueSymbol, field,
                "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire(key) + "」：" + error,
                hint));
        }

        /// <summary>
        /// R2-C/C15：`stat` / `stat2` 的值域红——**按效果块 kind 分供词表**：
        /// `apply_buff` 只认 <see cref="SkillBuffVocabulary"/>（44 维增益）、`apply_debuff` 只认
        /// <see cref="SkillDebuffVocabulary"/>（slow/attack_slow/vuln/stun/taunt/dot）。
        /// 单源就是这两个词表自己的 `TryParse`（与计划编译期 `SkillPrimitivePlan.TryBuildPayload`、
        /// 编辑器真下拉 `SkillForgeEditing.StatEnumOptionsFor` 同一张表，本处不另列名单）。
        /// 此前 lint 全无 `SkillBuffVocabulary` 引用 ⇒ 增益块选到减益词、减益块选到 44 维增益都能存档，
        /// 直到试放才报「不在词表内」。
        /// kind 缺省（null）或非增益/减益块 ⇒ 不判（缺省=旧行为；其它 kind 写 stat 由 per-kind 白名单先拒）。
        /// 返回 true = 有错（error/hint 已填），返回 false = 通过或本键不归本规则。
        /// </summary>
        private static bool TryGetStatValueError(string key, string v, SkillPayloadKind? payloadKind, out string error, out string hint)
        {
            error = null;
            hint = null;
            if (payloadKind == SkillPayloadKind.ApplyBuff)
            {
                StatusStat buffStat;
                if (key == "stat" || key == "stat2")
                {
                    if (SkillBuffVocabulary.TryParse(v, out buffStat)) return false;
                    error = "取值「" + v + "」不在增益词表内";
                    hint = "从下拉里选一个增益槽位：" + SkillBuffVocabulary.WireList;
                    return true;
                }
                return false;
            }
            if (payloadKind == SkillPayloadKind.ApplyDebuff && key == "stat")
            {
                SkillDebuffKind debuffKind;
                if (SkillDebuffVocabulary.TryParse(v, out debuffKind)) return false;
                error = "取值「" + v + "」不在减益词表内（增益属性不能当减益用）";
                hint = "从下拉里选一个减益类型：" + SkillDebuffVocabulary.WireList;
                return true;
            }
            return false;
        }

        /// <summary>
        /// R2-C/C23：`target_params` 六个枚举键的值域红——`center` / `sort_by` / `targeting_phase` /
        /// `over_range` / `creature_filter` / `include_players`。
        /// 单源 = <see cref="SkillTargetVocabulary"/> 自己的六个 `TryParse*`（含别名：aim=point、on_cast=cast、
        /// pvp=auto、always/on=1 …）与它自己的 choices 文案，不在这里另列词表；
        /// 与计划编译期 `SkillPrimitivePlan.TryBuildTargeting`、编辑器真下拉 `ParamEnumOptions` 同一口径。
        /// `include_players` 的**第三态归位**：它既不是 0/1 开关键（`SkillParamRules.IsFlagParamKey` 不收它），
        /// 也不是数值键，而是与其它五个同类的**枚举键**（auto/1/0 + 别名）—— 就在本分支统一判，不另建一套。
        /// </summary>
        private static bool TryGetTargetEnumValueError(string key, string v, out string error, out string hint)
        {
            error = null;
            hint = null;
            switch (key)
            {
                case "center":
                {
                    SkillTargetCenterMode center;
                    if (SkillTargetVocabulary.TryParseCenter(v, out center)) return false;
                    error = "取值「" + v + "」不在中心点词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.CenterChoices();
                    return true;
                }
                case "sort_by":
                {
                    SkillTargetSort sort;
                    if (SkillTargetVocabulary.TryParseSortBy(v, out sort)) return false;
                    error = "取值「" + v + "」不在排序策略词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.WireList(SkillTargetVocabulary.SortByNames);
                    return true;
                }
                case "over_range":
                {
                    SkillOverRangeMode overRange;
                    if (SkillTargetVocabulary.TryParseOverRange(v, out overRange)) return false;
                    error = "取值「" + v + "」不在超距行为词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.WireList(SkillTargetVocabulary.OverRangeNames);
                    return true;
                }
                case "targeting_phase":
                {
                    SkillTargetingPhase phase;
                    if (SkillTargetVocabulary.TryParseTargetingPhase(v, out phase)) return false;
                    error = "取值「" + v + "」不在选目标时机词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.TargetingPhaseChoices();
                    return true;
                }
                case "creature_filter":
                {
                    SkillTargetFilter filter;
                    if (SkillTargetVocabulary.TryParseCreatureFilter(v, out filter)) return false;
                    error = "取值「" + v + "」不在生物过滤词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.WireList(SkillTargetVocabulary.CreatureFilterNames);
                    return true;
                }
                case "include_players":
                {
                    SkillPlayerFilter players;
                    if (SkillTargetVocabulary.TryParseIncludePlayers(v, out players)) return false;
                    error = "取值「" + v + "」不在含玩家词表内";
                    hint = "从下拉里选一个：" + SkillTargetVocabulary.IncludePlayersChoices();
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// R2-C/C25：payload 符号键逐键值域红 —— `resource` / `mask` / `cd_scope` / `cd_op`
        /// （R3a2：`falloff` 机制已删，不再有值域红）。
        /// 每键直接调**既有词表自己的**解析器（`SkillResourceVocabulary.TryParse` / `SkillTerrainMaskRules.TryParse` /
        /// `SkillCostRules.TryParseScope` / `TryParseOp`），
        /// 与计划编译期 `SkillPrimitivePlan.TryBuildPayload` + `CheckPayloadExtensions`、编辑器真下拉
        /// `ParamEnumOptions` 同一口径——本函数**不新增任何白名单**。
        /// 不在本批的两个键：`stat` 归 C15（要按 kind 分词表，见 <see cref="TryGetStatValueError"/>）；
        /// `flag` / `type` 已在 R2-D1 归位（见 <see cref="TryGetFlagValueError"/> / <see cref="TryGetTypeValueError"/>）。
        /// `composition` 已有值域红（<see cref="RCompositionInvalid"/>，在 `CheckCompositionHints` 里判），
        /// 本处**故意不重复判**，否则同一个坏值会出两条红。
        /// `cd_scope_value` 的值域依赖同块 `cd_scope`，单独在 <see cref="CheckCdScopeValue"/> 里判。
        /// R2-D2b/H1：`cd_scope` / `cd_op` 的 hint 文案从 <see cref="SkillCostRules.ScopeChoices"/> /
        /// <see cref="SkillCostRules.OpChoices"/>（线名 <c>Names</c> + 别名括注）派生，本函数**不再持有第二份散文**；
        /// 词表扩容时提示自动跟着变，不靠人记得改文案。
        /// </summary>
        private static bool TryGetPayloadVocabularyError(string key, string v, out string error, out string hint)
        {
            error = null;
            hint = null;
            switch (key)
            {
                case "resource":
                {
                    SkillResourceKind resource;
                    if (SkillResourceVocabulary.TryParse(v, out resource)) return false;
                    error = "取值「" + v + "」不在资源词表内";
                    hint = "从下拉里选一个：" + SkillResourceVocabulary.WireList + "（heal_resource 只回这几种资源）";
                    return true;
                }
                case "mask":
                {
                    SkillTerrainMask mask;
                    if (SkillTerrainMaskRules.TryParse(v, out mask)) return false;
                    error = "取值「" + v + "」不在类别掩码词表内";
                    hint = "从下拉里选一个：" + SkillVocabularyFormat.Join(SkillTerrainMaskRules.Names) + "（也可写 0..31 的位掩码）";
                    return true;
                }
                case "cd_scope":
                {
                    SkillCostRules.CdScope scope;
                    if (SkillCostRules.TryParseScope(v, out scope)) return false;
                    error = "取值「" + v + "」不在冷却作用域词表内";
                    // R2-D2b/H1：hint 从词表 Names 派生（以前是手抄散文「self / slot / …」——
                    // 词表扩容时文案不会跟着变，玩家按提示写仍然报错；docs §5.4「lint 不持有词表副本」）
                    hint = "合法值：" + SkillCostRules.ScopeChoices;
                    return true;
                }
                case "cd_op":
                {
                    SkillCostRules.CdOp op;
                    if (SkillCostRules.TryParseOp(v, out op)) return false;
                    error = "取值「" + v + "」不在冷却动作词表内";
                    // 同上：`add` 的别名 `shift` 也由词表给出（以前靠手抄括号补，容易漏）
                    hint = "合法值：" + SkillCostRules.OpChoices;
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// R2-D1/C19：`set_cooldown_or_flag:flag=` 的**冷却语义**值域红。
        /// 单源 = <see cref="SkillCooldownFlagVocabulary"/>（四个线名 + 解析 + 判定，与运行时
        /// `SkillPayloadExecutor.ExecuteSetCooldownOrFlag`、描述层 `SkillForgeDescription.ResolveCdOp`
        /// 同一张表）——本函数**不列任何线名**。其中「同一张表」的正确含义（R2-D2a 订正）：词表供
        /// lint / 描述 / 中文标签三处共用；`flag` 的**值行是自由文本输入、没有下拉**
        /// （R2-D1-r2 起 `SkillForgeEditing.ParamEnumOptions("flag")` 返 null，面板渲染 InputField），
        /// 所以下面 hint 说「填以下之一」而不是「从下拉里选一个」。
        ///
        /// 为什么不能直接「不在词表就红」：`flag` 同时是自由的世界钩子标记名（基线 15 行全是
        /// `w15_ore_bonus`/`w16_repair`/`w17_harvest`/食物名，由各自系统消费）——直接封闭会拦下存量。
        /// 所以只对「形似拼错的冷却 flag」（<see cref="SkillCooldownFlagVocabulary.LooksLikeCooldownAttempt"/>）报红：
        /// 这些值运行期是**精确字符串比较**，拼错 = 存了个没人读的标记，既不报错也不生效。
        /// 返回 true = 有错；false = 通过 / 自由标记名 / 不是本键或不是冷却块。
        /// </summary>
        private static bool TryGetFlagValueError(string key, string v, SkillPayloadKind? payloadKind, out string error, out string hint)
        {
            error = null;
            hint = null;
            if (!string.Equals(key, "flag", StringComparison.Ordinal)) return false;
            // flag 只被 set_cooldown_or_flag 消费（per-kind 放行表单源 SkillV2Enums.AllowedPayloadKeys）；
            // 其它 kind 写 flag 已由白名单拒红，这里不叠第二条。
            if (payloadKind != SkillPayloadKind.SetCooldownOrFlag) return false;

            SkillCooldownFlag cdFlag;
            if (SkillCooldownFlagVocabulary.TryParse(v, out cdFlag)) return false;
            if (!SkillCooldownFlagVocabulary.LooksLikeCooldownAttempt(v)) return false;   // 自由世界钩子标记名（旧行为）

            error = "取值「" + v + "」形似冷却 flag 但不在词表内（运行期按固定字面量精确比较，拼错等于存了个没人读的标记）";
            hint = "填以下之一：" + SkillCooldownFlagVocabulary.WireList
                   + "；若确实要自定义世界钩子标记名，请换成不含 cd/cooldown 字样的名字";
            return true;
        }

        /// <summary>
        /// R2-D1/C18 + C25：`type` 键的值域红，**按效果块 kind 分供词表**（同一把 kind 同时管计划编译期
        /// `SkillPrimitivePlan.TryBuildPayload` 与编辑器真下拉 `SkillForgeEditing.TypeEnumOptionsFor`）：
        ///   break_terrain → <see cref="SkillBreakTerrainTypeVocabulary"/>（只 4 项；其余伤害类型静默落钝击）；
        ///   cleanse       → <see cref="SkillCleanseVocabulary"/>（all/custom/vanilla）；
        ///   damage / dot  → <see cref="SkillDamageTypeVocabulary"/>（10 项）。
        /// 其余 kind（或 kind 缺省）= 不判：语法层白名单已经只给这四种 kind 放 `type`，
        /// 多判一步反而会造出「同一个值两处判」的第二套口径。
        /// </summary>
        private static bool TryGetTypeValueError(string key, string v, SkillPayloadKind? payloadKind, out string error, out string hint)
        {
            error = null;
            hint = null;
            if (!string.Equals(key, "type", StringComparison.Ordinal)) return false;
            switch (payloadKind)
            {
                case SkillPayloadKind.BreakTerrain:
                {
                    SkillDamageType terrainType;
                    if (SkillBreakTerrainTypeVocabulary.TryParse(v, out terrainType)) return false;
                    error = "取值「" + v + "」不在破土类型词表内（不是任意伤害类型都能作用在地形上）";
                    hint = "从下拉里选一个：" + SkillBreakTerrainTypeVocabulary.WireList
                           + "；其余伤害类型（" + SkillBreakTerrainTypeVocabulary.RejectedWireList + "）会被消费端当成钝击";
                    return true;
                }
                case SkillPayloadKind.Cleanse:
                {
                    SkillCleanseScope scope;
                    if (SkillCleanseVocabulary.TryParse(v, out scope)) return false;
                    error = "取值「" + v + "」不在净化词表内";
                    hint = "从下拉里选一个：" + SkillCleanseVocabulary.WireList;
                    return true;
                }
                case SkillPayloadKind.Damage:
                case SkillPayloadKind.Dot:
                {
                    SkillDamageType damageType;
                    if (SkillDamageTypeVocabulary.TryParse(v, out damageType)) return false;
                    error = "取值「" + v + "」不在伤害类型词表内";
                    hint = "从下拉里选一个：" + SkillDamageTypeVocabulary.WireList;
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// R2-D1/C20 + R2-D2a：`mark` 的子语义提示（黄）—— 阈值读 `max_stacks`、每击层数读 `amount`、
        /// 引爆伤害读 `mark_blast_scale`（武器伤害倍率，优先）或 `mark_blast_flat`（固定值）；
        /// M8-R4-d/C16 前引爆固伤只能借用减益数值键 `value`（与减益幅度同键），旧写法**只有 `value` 真兼容**
        /// （新键缺席即回落）；倍率键 `scale` 从未进过 `apply_debuff` 的 per-kind 放行表（写了必红），倍率一律写 `mark_blast_scale`。
        /// 这三个都是**通用/专用数值键在标记上换了含义**，玩家基本猜不到。本检查只提示「写了 mark 但另一半天缺」的两种情况（都不红：运行时合法，只是预期落空）：
        /// ① 无阈值（`max_stacks` 缺失/≤0）⇒ 只累积不引爆；② 阈值有但引爆伤害没有（`mark_blast_scale`/`mark_blast_flat` 都没写且旧 `value` 也没写）⇒ 引爆不掉血。
        ///
        /// R2-D2a 单源收敛：阈值/层数/引爆三口径**一律不在这里重算**，直接吃运行期公开入口
        /// <see cref="PayloadSemantics.TryParse"/> 已解析好的 <see cref="MarkRuleSpec"/>（含
        /// <see cref="MarkRules.MaxThreshold"/> 封顶）—— 以前本函数与描述层、与运行期三方各算一遍。
        /// O-4：黄② 加阈值前置守卫——阈值 ≤0 时引爆永远不会发生，再说「引爆不掉血」是重复唠叨（且与 docs §7.3
        /// 「mark_without_blast（阈值有、mark_blast_scale/mark_blast_flat 都没写且旧 value 也没写）」措辞对齐）。
        /// </summary>
        private static void CheckMarkSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def == null) return;
            CheckMarkSemanticsIn(def.Payloads, report, "payloads[].params");
        }

        /// <summary>
        /// W2b-9a 抽出的单载荷集合判据（空放 fallback 同吃同一套阈值/引爆/双义判据；
        /// `field` 只是路径标签，判据与文案零改动——`continue` 语义在循环内原样保留，不改成 `return`）。
        /// </summary>
        private static void CheckMarkSemanticsIn(IList<SkillDefPayloadV3> payloads, SkillDefLintReport report, string field)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                var p = payloads[i];
                // mark 只被 apply_debuff 消费（per-kind 放行表单源 SkillV2Enums.AllowedPayloadKeys），其它 kind 已白名单拒红
                if (p == null || p.Params == null || p.Kind != SkillPayloadKind.ApplyDebuff) continue;
                string rawMark;
                if (!p.Params.TryGetValue("mark", out rawMark)) continue;
                if (rawMark == null || rawMark.Trim().Length == 0) continue;   // 空值由 RParamValueEmpty 负责

                PayloadSemantics sem;
                string parseError;
                if (!PayloadSemantics.TryParse(SkillParamMap.FromDictionary(p.Params, ""), out sem, out parseError)) continue;
                // 解析失败（mark 标识符非法 → RParamValueSymbol；`max_stacks` 非数字 → RParamValueNotNumber）
                // 已有红字，不在这里叠第二条；sem.Mark == null 理论上不可达（上面已确认 mark 键非空），留作守卫。
                // 实测（R2-D2a-r2，推翻原假设）：`max_stacks=abc` 确实会让 TryParse 返回 false —— TryParse
                // 开头有显式数值守卫（TryGetFloat 失败 ⇒ "max_stacks 取值不是数字"），走到不 `TryParseMark` 的 fallback。
                // 所以非数字阈值只会发红、**不发黄**，描述层也不解释阈值。
                MarkRuleSpec spec = sem.Mark;
                if (spec == null) continue;

                if (spec.Threshold <= 0)
                {
                    // O-4 回显单源：原因与回显原值都来自 MarkRules.DescribeThresholdProblem（与描述层同一份口径）。
                    // 这里只负责取原始串（判据在单源里）；取不到就是真的没写这个键。
                    string rawThreshold;
                    string rawMaxStacks = p.Params.TryGetValue("max_stacks", out rawThreshold) ? rawThreshold : null;
                    string why = MarkRules.DescribeThresholdProblem(rawMaxStacks) ?? MarkRules.ThresholdProblemUnknown;
                    report.Issues.Add(Yellow(YMarkWithoutThreshold, field,
                        "标记「" + spec.Name + "」没有引爆阈值：" + why
                        + " ⇒ 层数只会累积、永远不会引爆"
                        + "（标记上的 max_stacks 不是叠加上限，而是引爆阈值）",
                        "写 max_stacks=5（叠到 5 层引爆）；只想用层数做条件、不引爆，就不必写"));
                    continue;   // O-4：阈值都没有就不谈引爆伤害，不双黄齐发
                }

                if (spec.BlastScale <= 0f && spec.BlastFlat <= 0f)
                {
                    report.Issues.Add(Yellow(YMarkWithoutBlast, field,
                        "标记「" + spec.Name + "」引爆时不会造成任何伤害：mark_blast_scale（武器伤害倍率）与 mark_blast_flat（固定伤害）都没写",
                        "写 mark_blast_scale=2（按武器伤害倍数引爆）或 mark_blast_flat=50（固定伤害引爆）；"
                        + "旧写法 value 也认（但它是与减益幅度共用的键）"));
                }

                // M8-R4-d/C16：`value` 双义提示。写了任一个专用键就不再靠双义，故只在「纯旧写法」时提示；
                // 放在阈值黄之后 = 阈值都没写时不叠第二条（那时引爆永远不会发生，说了也是噪音）。
                bool hasDedicatedBlast = p.Params.ContainsKey(PayloadSemanticsKeys.MarkBlastFlat)
                                        || p.Params.ContainsKey(PayloadSemanticsKeys.MarkBlastScale);
                if (!hasDedicatedBlast && p.Params.ContainsKey("value"))
                {
                    report.Issues.Add(Yellow(YMarkValueDualMeaning, field,
                        "标记「" + spec.Name + "」的引爆固伤现在借用减益数值键 value（同一个键既是减益幅度又是引爆伤害）："
                        + "想单独调幅度会顺带改爆炸强度",
                        "写 mark_blast_flat=50（引爆固定伤害）把 value 只留给减益幅度；旧写法仍兼容，不改也行"));
                }
            }
        }

        /// <summary>
        /// 片 4c-1（Q15/D6）：`apply_debuff:stat=dot` 的幅度**统一读 `scale`**（与 `kind=dot` 同口径：
        /// <see cref="SkillPayloadScaleRules.ComputePayloadCoeff"/> + <see cref="SkillPayloadScaleRules.DefaultDotTickScale"/> 兜底）。
        /// 写了 `value` 却没写 `scale` ⇒ 黄 <see cref="YDotValueNotScale"/>：`value` 在 dot 上已零消费点，作者以为在调幅度、实际没生效。
        /// <para>黄不红：旧定义能存能跑（落 0.35 缺省倍率），只是双义键失效；两边都没写 = 缺省语义，不报。</para>
        /// <para>扫描面与 <see cref="CheckControlDurationOverCap"/> 同：容器枚举器全扫（empower/empty_cast 等容器里的 dot 块同样是真配置）。</para>
        /// </summary>
        private static void CheckDotScaleSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Kind != SkillPayloadKind.ApplyDebuff || site.Params == null) continue;
                string rawStat;
                if (!site.Params.TryGetValue("stat", out rawStat)) continue;
                SkillDebuffKind kind;
                if (!SkillDebuffVocabulary.TryParse(rawStat, out kind) || kind != SkillDebuffKind.Dot) continue;
                if (!site.Params.ContainsKey("value")) continue;          // 没写 value 就不管
                if (site.Params.ContainsKey("scale")) continue;          // 已经写了 scale ⇒ 问题已解
                report.Issues.Add(Yellow(YDotValueNotScale, ControlFieldOf(site),
                    "dot 减益的幅度现在统一读 scale（与 kind=dot 同口径）；写了 value 但没写 scale ⇒ value 不会被消费，"
                    + "每跳只能落缺省倍率 " + SkillParamSyntax.Fmt(SkillPayloadScaleRules.DefaultDotTickScale),
                    "把幅度改写 scale=（例如 scale=0.5 即 0.5 倍；不写则缺省 "
                    + SkillParamSyntax.Fmt(SkillPayloadScaleRules.DefaultDotTickScale) + "）"));
            }
        }

        /// <summary>
        /// R2-C/C25：`cd_scope_value` 的值域**随 `cd_scope` 走**（它不是一份独立词表，而是作用域的参数）：
        /// `slot` → 槽位号（正整数）；`school` → 六系流派；`tag` → 冷却组标签（自由命名，不判词表）；
        /// `self`/`all` → 不消费（不判值）。
        /// 单源：作用域口径用 <see cref="SkillCostRules.TryParseScope"/>，六系名单用 <see cref="SkillDefV3Wire.Schools"/>。
        /// 为什么需要：`SkillCostRules.ScopeMatches` 对 school 是逐字节字符串比较 ⇒ 流派名写错一个字，
        /// 运行期永远匹配不到任何技能（静默改了 0 个技能），以前 lint 全绿。
        /// </summary>
        private static void CheckCdScopeValue(string field, Dictionary<string, string> dict, SkillDefLintReport report)
        {
            if (dict == null || dict.Count == 0) return;
            string rawValue;
            if (!dict.TryGetValue("cd_scope_value", out rawValue)) return;
            string value = rawValue == null ? "" : rawValue.Trim();
            if (value.Length == 0) return;   // 空值已由 CheckParamValues 的 RParamValueEmpty 负责，不重复判

            SkillCostRules.CdScope scope = SkillCostRules.CdScope.Self;
            string rawScope;
            if (dict.TryGetValue("cd_scope", out rawScope) && rawScope != null && rawScope.Trim().Length > 0)
            {
                // 非法 cd_scope 已由值域红处理，这里不叠第二条
                if (!SkillCostRules.TryParseScope(rawScope, out scope)) return;
            }

            if (scope == SkillCostRules.CdScope.Slot)
            {
                float slotNum;
                if (SkillParamSyntax.TryParseNumber(value, out slotNum)
                    && slotNum >= 1f
                    && Math.Abs(slotNum - (float)Math.Floor(slotNum)) < 0.0001f) return;
                report.Issues.Add(Red(RParamValueSymbol, field,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("cd_scope_value") + "」：取值「" + value
                    + "」不是槽位号（cd_scope=slot 时要写正整数槽位号）",
                    "改成要改冷却的那个技能槽位号，例如 cd_scope_value=2"));
                return;
            }

            if (scope == SkillCostRules.CdScope.School)
            {
                IReadOnlyList<string> schools = SkillDefV3Wire.Schools;
                for (int i = 0; i < schools.Count; i++)
                {
                    if (string.Equals(schools[i], value, StringComparison.Ordinal)) return;
                }
                report.Issues.Add(Red(RParamValueSymbol, field,
                    "参数键「" + SkillForgeFieldLabels.ParamKeyWithWire("cd_scope_value") + "」：流派「" + value
                    + "」不在六系内，运行时一个技能也匹配不到（cd_scope=school 时写错字 = 改了 0 个技能）",
                    "改成六系之一：" + SkillVocabularyFormat.Join(schools)));
            }
        }

        /// <summary>从元数据读环界（min_ring=Ints(1,9) / fixed_ring=Ints(0,9)），单一真源，防 lint 与授予/编辑器分叉。</summary>
        private static bool TryReadRingBounds(string field, out int min, out int max)
        {
            min = 0; max = 0;
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta)) return false;
            if (!meta.RangeSpec.Min.HasValue || !meta.RangeSpec.Max.HasValue) return false;
            min = (int)meta.RangeSpec.Min.Value;
            max = (int)meta.RangeSpec.Max.Value;
            return true;
        }

        /// <summary>从元数据读数值上限（如 payloads[].nested.max_depth=Ints(0,2)），单一真源，消双源。</summary>
        private static bool TryReadIntMax(string field, out int max)
        {
            max = 0;
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta)) return false;
            if (!meta.RangeSpec.Max.HasValue) return false;
            max = (int)meta.RangeSpec.Max.Value;
            return true;
        }

        /// <summary>内部错误（字段名拼写/元数据遗漏）：红拦截，绝不静默吞掉漏校验。</summary>
        private static void AddInternalError(SkillDefLintReport report, string field)
        {
            report.Issues.Add(new SkillDefLintIssue(RInternalError, SkillDefLintSeverity.Red, field,
                "内部错误：字段「" + field + "」缺少 range 元数据，无法完成校验",
                "这是程序缺陷（字段名拼写或元数据遗漏），请报告给作者"));
        }

        /// <summary>G17 递归深度/禁环校验：payload 嵌套链深度（含自身）不得超过元数据上限；引用不得回到本定义。</summary>
        private static void CheckNestedSemantics(SkillDefV3 def, SkillDefLintReport report)
        {
            if (def.Payloads == null) return;
            string selfId = def.SkillId ?? "";

            // 嵌套深度上限从元数据 Ints(0,2) 读（对齐环界从元数据读约定，消双源）
            int nestedDepthMax;
            bool hasDepthMax = TryReadIntMax("payloads[].nested.max_depth", out nestedDepthMax);
            if (!hasDepthMax) AddInternalError(report, "payloads[].nested.max_depth");

            for (int i = 0; i < def.Payloads.Count; i++)
            {
                var p = def.Payloads[i];
                if (p == null || p.Nested == null) continue;
                var nested = p.Nested;

                // 引用子技能时 skill_id 不能为空
                if (string.IsNullOrEmpty(nested.SkillId))
                {
                    report.Issues.Add(Red(RNestedRefMissing, "payloads[].nested.skill_id",
                        "嵌套子技能引用缺少 skill_id，无法解析",
                        "填写被嵌套触发的技能定义 ID，或清空 nested 块"));
                    continue;
                }

                // 递归深度上限（schema 预留 max_depth 字段，真实嵌套链深/间接环校验归 07/10；此处校声明值）
                if (hasDepthMax && nested.MaxDepth > nestedDepthMax)
                {
                    report.Issues.Add(Red(RNestedDepth, "payloads[].nested.max_depth",
                        "嵌套子技能递归深度 " + nested.MaxDepth + " 超过上限 " + nestedDepthMax,
                        "建议设为 ≤" + nestedDepthMax + "，或把子技能拆成独立技"));
                }

                // 禁环：直接自指（本定义引用自身触发）
                if (nested.DisallowCycles && !string.IsNullOrEmpty(selfId) &&
                    string.Equals(nested.SkillId, selfId, StringComparison.Ordinal))
                {
                    report.Issues.Add(Red(RNestedCycle, "payloads[].nested.skill_id",
                        "嵌套子技能引用了本定义自身，形成环",
                        "改为引用其它技能定义，或取消该嵌套块"));
                }
            }
        }

        /// <summary>
        /// 字段清单自检：CheckedRangeFields 每个字段都必须真实存在、带数值范围且是顶层字段；
        /// 与 DedicatedRuleFields 合起来须恰好覆盖 schema 顶层所有带数值范围的字段。
        /// 返回问题清单（空 = 通过）；xUnit 断言锁定，漏字段/写错名都会红。
        /// </summary>
        public static IReadOnlyList<string> SelfCheck()
        {
            var problems = new List<string>();
            var topLevel = new HashSet<string>(SkillDefFieldMetaTable.TopLevelFieldNames, StringComparer.Ordinal);
            var covered = new HashSet<string>(CheckedRangeFields, StringComparer.Ordinal);
            foreach (var f in DedicatedRuleFields) covered.Add(f);

            foreach (var field in CheckedRangeFields)
            {
                if (!topLevel.Contains(field))
                {
                    problems.Add("CheckedRangeFields 字段「" + field + "」不是顶层字段");
                    continue;
                }
                SkillDefFieldMeta meta;
                if (!SkillDefFieldMetaTable.TryGet(field, out meta) || !meta.RangeSpec.HasNumericBounds)
                {
                    problems.Add("CheckedRangeFields 字段「" + field + "」缺元数据或无数值范围");
                }
            }

            foreach (var field in SkillDefFieldMetaTable.TopLevelFieldNames)
            {
                SkillDefFieldMeta meta;
                if (!SkillDefFieldMetaTable.TryGet(field, out meta)) continue;
                if (!meta.RangeSpec.HasNumericBounds) continue;
                if (!covered.Contains(field))
                {
                    problems.Add("顶层字段「" + field + "」带数值范围但未被 lint 校验清单覆盖");
                }
            }

            return problems;
        }

        /// <summary>
        /// 半径极值「可能过强」：扫 target/delivery/payload 参数里的 radius / splash_radius 数值。
        /// <para>2026-12-08 容器扩扫（spec-forge-reskin-payloadgate）：载荷位不再只扫 <c>def.Payloads</c>，
        /// 而是跑 <see cref="SkillGovernanceRules.EnumerateAllPayloads"/>（赋能/空放/关闭/真身/段覆盖 + 真身两档字典），
        /// 与写门 <c>CheckLimits</c> 同一张容器清单——否则「写门拒、lint 不黄」就是三面不同源。
        /// 首中单黄与文案不变（枚举序 Main 先 ⇒ 主载荷先中序与历史一致）。</para>
        /// </summary>
        private static void CheckRadiusHigh(SkillDefV3 def, SkillDefLintOptions options, SkillDefLintReport report)
        {
            if (def.TargetParams != null && TryMaxRadius(def.TargetParams, "radius", out float t))
            {
                if (t > options.MaxRadius) { AddRadiusHigh("radius", t, options, report); return; }
            }
            if (def.DeliveryParams != null)
            {
                if (TryMaxRadius(def.DeliveryParams, "radius", out float d) && d > options.MaxRadius)
                {
                    AddRadiusHigh("radius", d, options, report); return;
                }
                // splash_radius 是 projectile 专属溅射半径，与 radius 同样纳入「可能过强」黄线
                if (TryMaxRadius(def.DeliveryParams, "splash_radius", out float s) && s > options.MaxRadius)
                {
                    AddRadiusHigh("splash_radius", s, options, report); return;
                }
            }
            // 载荷位（全容器；Main 先、embedded 后——与写门 CheckLimits 同一条枚举）
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (!TryMaxRadius(site.Params, "radius", out float r)) continue;
                if (r <= options.MaxRadius) continue;
                AddRadiusHigh("radius", r, options, report);
                return;
            }
            // 真身变体 delivery_params.splash_radius：与主字典 splash 同键同表（2026-12-08 补判）。
            // 与写门 CheckLimits 同一条成对补判（主字典 splash 在枚举器外单独判，这里与之配对），
            // 放在 radius 趟之后 ⇒ 主载荷 / embedded 的首中单黄顺序不变。
            foreach (SkillGovernancePayloadSite site in SkillGovernanceRules.EnumerateAllPayloads(def))
            {
                if (site.Container != SkillPayloadContainer.TrueBodyDeliveryParams) continue;
                if (!TryMaxRadius(site.Params, "splash_radius", out float variantSplash)) continue;
                if (variantSplash <= options.MaxRadius) continue;
                AddRadiusHigh("splash_radius", variantSplash, options, report);
                return;
            }
        }

        private static bool TryMaxRadius(Dictionary<string, string> d, string key, out float value)
        {
            value = 0f;
            if (d == null) return false;
            string raw;
            if (!d.TryGetValue(key, out raw)) return false;
            return SkillParamSyntax.TryParseNumber(raw, out value);
        }

        private static void AddRadiusHigh(string field, float value, SkillDefLintOptions options, SkillDefLintReport report)
        {
            // UI 诚实度批（2026-12-08）：radius / splash_radius 在写门 CheckLimits 里是**硬拒保存**的，
            // 旧文案「偏大，可能过强 / 建议不超过 30 米」把硬门说成建议 ⇒ 改为「保存将被拒绝」。
            // 上限值单源：options.MaxRadius（= SkillGovernanceRules.RuntimeLimits 的 MaxRadiusMeters），本文件不写 30 字面量。
            report.Issues.Add(Yellow(YRadiusHigh, field,
                "半径 " + SkillParamSyntax.Fmt(value) + " 米超过治理上限 " + SkillParamSyntax.Fmt(options.MaxRadius)
                + "，保存将被拒绝（请降到上限以内）",
                null));
        }
    }
}
