using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // MeleeQiMapRules：**动作 → 剑气方向码映射表**（melee-empower-qi S3 片；纯核心层，
    // 零 Unity / BepInEx / Harmony 引用）。spec §3.2.2 / §3.2.4 / §3.2.6 / §3.2.7 / §4.2 逐条落地。
    //
    // 为什么要有这一层：方向码原本只能靠作者显式写 `direction=h/v/d/u/t/r/x`；`auto`（编辑器新建效果块
    // 的落种值）要「跟随玩家实际挥出的那一刀」，就必须把「原版播了什么动作」翻译成方向码。
    // 翻译表只许有**一份**（本文件）：编辑器/文档/测试/运行时全部引用这里，禁各自再写一张字母表。
    //
    // 两张表的职责切分（判据 = 原版 Attack.Start 的两条互斥分支，反编译实读 Attack.cs:411-430）：
    //   * 表 A（全名 trigger → 码）：`m_attackChainLevels > 1` 的武器，原版发 `m_attackAnimation + 段号`
    //     （段号 0-based）；中键恒发 `*_secondary`；拳套/长枪是单发裸名或随机变体。
    //   * 表 B（单动画名 → 逐段码）：动画基线里**只有裸名**的连击武器（`swing_hammer` / `swing_sledge`，
    //     dev/baselines/anim_triggers_baseline.json 实读 110 个 Trigger 的实证）。它们的段号只能来自
    //     连击计数 `m_currentAttackCainLevel + 1`（1-based）。
    //
    // 唯一解析入口 = <see cref="Resolve(string,int,int,int,string)"/>：两条读取路径在内部按
    // chainLevels / 基名分派，宿主只喂事实（主源字段 + 捕获 trigger 名），不算任何方向。
    //
    // 端内取证缺口（spec §9-R1，如实登记）：锤类 `m_attackChainLevels` 的实际值**未取证**。
    // 本表两条路径都铺好了（编号名查表 + 基名查段表），运行时按事实自适应；取证探针 = `dd_attackfact`。
    // **不许**为了「让锤能出三段」在这里造一份 mod 侧连击计数（spec §10.6：新机制须尘拍板）。
    //
    // `X`（交叉）已拍板入闭集（spec §9-R2，含 12-05 晚修正「一道剑气 = 单弹体双网格」），本表正常返回 `X`，
    // **没有** pending 降级分支（spec §4.2 草案里的 PendingCode 已被拍板取代）。
    // ============================================================================================

    /// <summary>表 A 的一行：全名 trigger（原版 `m_attackAnimation` 的完整写法）→ 方向码。</summary>
    public sealed class MeleeQiTriggerRow
    {
        /// <summary>全名 trigger（原版动画参数名，大小写敏感，禁缩写成裸基名）。</summary>
        public readonly string Trigger;

        /// <summary>方向码（闭集 <see cref="SkillQiGeometryRules.Codes"/> 之一，大写单字母）。</summary>
        public readonly string Code;

        public MeleeQiTriggerRow(string trigger, string code)
        {
            Trigger = trigger ?? "";
            Code = code ?? "";
        }
    }

    /// <summary>表 B 的一行：单动画名连击武器 → 逐段码（下标 0 = 第 1 段，1-based 段号对外）。</summary>
    public sealed class MeleeQiChainRow
    {
        /// <summary>动作基名（裸名：原版 `m_attackAnimation` 的值，动画基线里**只有这一个名字**）。</summary>
        public readonly string Base;

        /// <summary>逐段方向码（段号 1-based；数组下标 = 段号 − 1）。</summary>
        public readonly string[] SegmentCodes;

        public MeleeQiChainRow(string triggerBase, params string[] segmentCodes)
        {
            Base = triggerBase ?? "";
            SegmentCodes = segmentCodes ?? Array.Empty<string>();
        }

        /// <summary>段数（= 连击上限；越界段号 CLAMP 到本值）。</summary>
        public int SegmentCount { get { return SegmentCodes.Length; } }
    }

    /// <summary>动作 → 方向码的**单一真源**（表 + 分派规则 + 捕获时效窗）；纯查表，无状态。</summary>
    public static class MeleeQiMapRules
    {
        // ---------------- 常量（改值 = 改锁 = 显式拍板） ----------------

        /// <summary>
        /// 兜底方向码（spec §3.2.6：未知名/空名/主源读空 ⇒ H 水平前飞，**不拒发射**）。
        /// 取 <see cref="SkillQiGeometryRules.CodeH"/> 而非再写一个字面量"H"（禁第二份字母表）。
        /// </summary>
        public const string FallbackCode = SkillQiGeometryRules.CodeH;

        /// <summary>
        /// 捕获 trigger 的**可信时效窗**（秒；spec §9-R9 定稿值 1.5，仿 TrueFormCastAnimRules 锁窗口径）。
        /// 超窗 ⇒ 捕获名当「无捕获」处理（防止 jump/emote 等非攻击 trigger 顶掉槽后长期污染解析）。
        /// </summary>
        public const float CaptureWindowSeconds = 1.5f;

        /// <summary>解析来源：捕获 trigger 名直接命中表 A（地面真值，优先级最高）。</summary>
        public const string SourceCapture = "capture";

        /// <summary>
        /// 解析来源：路径 A —— 主源字段重建出来的 trigger 名命中表 A（两种形态：路径 A0 的**裸基名**、
        /// 路径 A 的 `基名 + 段号` **编号名**；两者都是「表 A 里确实登记着的名字」，与捕获无关）。
        /// </summary>
        public const string SourceChainNamed = "chain";

        /// <summary>解析来源：路径 B —— 基名命中表 B，段号 = `cainLevel + 1`（越界 CLAMP）。</summary>
        public const string SourceChainTable = "chainTable";

        /// <summary>解析来源：兜底 <see cref="FallbackCode"/>（未知名/空名/无捕获，含超窗后无可用信息）。</summary>
        public const string SourceFallback = "fallback";

        // ---------------- 表 A：全名 trigger → 方向码（spec §3.2.4 定稿逐字收录；唯一例外 = 下方 greatsword0，
        //                  2026-12-05 端内实测订正，尘拍板） ----------------

        /// <summary>
        /// 全名 trigger → 方向码（顺序即文档/测试对账顺序）。每行都必须是原版动画基线里**真实存在**的
        /// Trigger 名（xUnit 存在性锁直查 dev/baselines/anim_triggers_baseline.json，禁凭推导名乱填）。
        /// </summary>
        public static readonly IReadOnlyList<MeleeQiTriggerRow> TriggerRows = new[]
        {
            // ---- 剑（一段平斩 / 二段平斩 / 三段竖劈 / 中键直刺）----
            new MeleeQiTriggerRow("swing_longsword0", SkillQiGeometryRules.CodeH),
            new MeleeQiTriggerRow("swing_longsword1", SkillQiGeometryRules.CodeH),
            new MeleeQiTriggerRow("swing_longsword2", SkillQiGeometryRules.CodeV),
            new MeleeQiTriggerRow("sword_secondary", SkillQiGeometryRules.CodeT),

            // ---- 斧（两段斜下 / 三段斜上 / 中键竖劈）----
            new MeleeQiTriggerRow("swing_axe0", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("swing_axe1", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("swing_axe2", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("axe_secondary", SkillQiGeometryRules.CodeV),

            // ---- 战戟（三段直刺 / 中键环形扩散）----
            new MeleeQiTriggerRow("atgeir_attack0", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("atgeir_attack1", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("atgeir_attack2", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("atgeir_secondary", SkillQiGeometryRules.CodeR),

            // ---- 匕首（两段横斩 / 三段直刺 / 中键直刺）----
            new MeleeQiTriggerRow("knife_stab0", SkillQiGeometryRules.CodeH),
            new MeleeQiTriggerRow("knife_stab1", SkillQiGeometryRules.CodeH),
            new MeleeQiTriggerRow("knife_stab2", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("knife_secondary", SkillQiGeometryRules.CodeT),

            // ---- 双手剑（斜下 / 斜上 / 斜下 / 中键直刺）----
            // 第 1 段 = `D`（**spec 定稿写 `U`，2026-12-05 端内实测订正**，尘拍板）：端内看刀痕，第 1 段是
            // 「从右肩斜劈到腰」，痕迹从右上划到左下 = `\` = D；U 是 `/`（自左下向右上挑），与本段动作相反。
            // 第 2 段仍是 `U`（自左下向右上挑），第 3 段仍是 `D`（竖劈下落方向）。
            new MeleeQiTriggerRow("greatsword0", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("greatsword1", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("greatsword2", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("greatsword_secondary", SkillQiGeometryRules.CodeT),

            // ---- 双手斧（横斩 / 斜上 / 竖劈 / 中键直刺）----
            new MeleeQiTriggerRow("battleaxe_attack0", SkillQiGeometryRules.CodeH),
            new MeleeQiTriggerRow("battleaxe_attack1", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("battleaxe_attack2", SkillQiGeometryRules.CodeV),
            new MeleeQiTriggerRow("battleaxe_secondary", SkillQiGeometryRules.CodeT),

            // ---- 双持斧（四段交替斜 / 中键横斩；位移攻击命中即发射）----
            new MeleeQiTriggerRow("dualaxes0", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("dualaxes1", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("dualaxes2", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("dualaxes3", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("dualaxes_secondary", SkillQiGeometryRules.CodeH),

            // ---- 双持匕首（两段斜 + 直刺 / 中键交叉 X；跳跃落地后发出）----
            new MeleeQiTriggerRow("dual_knives0", SkillQiGeometryRules.CodeU),
            new MeleeQiTriggerRow("dual_knives1", SkillQiGeometryRules.CodeD),
            new MeleeQiTriggerRow("dual_knives2", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("dual_knives_secondary", SkillQiGeometryRules.CodeX),

            // ---- 长枪（戳刺直刺）----
            new MeleeQiTriggerRow("spear_poke", SkillQiGeometryRules.CodeT),

            // ---- 拳套（三条裸名/编号名都是直刺；当前武器过滤下可达性为零，spec §9-R3 已拍板保留死行）----
            new MeleeQiTriggerRow("unarmed_attack0", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("unarmed_attack1", SkillQiGeometryRules.CodeT),
            new MeleeQiTriggerRow("unarmed_kick", SkillQiGeometryRules.CodeT),

            // ---- 锤中键（竖劈；双手锤无中键，故表内无 swing_sledge 中键行）----
            new MeleeQiTriggerRow("mace_secondary", SkillQiGeometryRules.CodeV)
        };

        // ---------------- 表 B：单动画名连击武器 → 逐段码（1-based 段号；spec §3.2.4 定稿） ----------------

        /// <summary>
        /// 动画基线里**只有裸名**的连击武器（锤：三段 / 双手锤：单段）。段号来自连击计数
        /// `m_currentAttackCainLevel + 1`（原版 `Attack.m_nextAttackChainLevel` 链，反编译实读 Attack.cs:543-546）。
        /// </summary>
        public static readonly IReadOnlyList<MeleeQiChainRow> ChainRows = new[]
        {
            new MeleeQiChainRow("swing_hammer",
                SkillQiGeometryRules.CodeH, SkillQiGeometryRules.CodeH, SkillQiGeometryRules.CodeV),
            new MeleeQiChainRow("swing_sledge",
                SkillQiGeometryRules.CodeV)
        };

        // ---------------- 显式「无码」行（已评估、确实没有方向码；不是漏登记） ----------------

        /// <summary>
        /// 已评估但**确实没有方向码**的 trigger（spec §3.2.4 落地注记 / §3.2.5）：
        /// `spear_throw` 是投掷矛的**投射物命中**，运行时另有 `hit.m_ranged` 远程闸挡住发射（双保险，单意图）；
        /// 本行登记在这里是为了让「表里没有它」成为**显式声明**而不是看起来像漏填（仿 TrueFormCastAnimRules
        /// 空行登记语义）。它不参与 <see cref="Resolve"/>（解析不到 ⇒ 兜底 H，但远程闸先一步挡住）。
        /// </summary>
        public static readonly IReadOnlyList<string> NoCodeTriggerNames = new[]
        {
            "spear_throw"
        };

        // ---------------- 索引（Ordinal：原版 trigger 名区分大小写） ----------------

        private static readonly Dictionary<string, string> s_byTrigger = BuildTriggerIndex();
        private static readonly Dictionary<string, string[]> s_byChain = BuildChainIndex();

        private static Dictionary<string, string> BuildTriggerIndex()
        {
            var map = new Dictionary<string, string>(TriggerRows.Count, StringComparer.Ordinal);
            for (int i = 0; i < TriggerRows.Count; i++)
            {
                MeleeQiTriggerRow row = TriggerRows[i];
                if (string.IsNullOrEmpty(row.Trigger) || map.ContainsKey(row.Trigger)) continue;
                map.Add(row.Trigger, row.Code);
            }
            return map;
        }

        private static Dictionary<string, string[]> BuildChainIndex()
        {
            var map = new Dictionary<string, string[]>(ChainRows.Count, StringComparer.Ordinal);
            for (int i = 0; i < ChainRows.Count; i++)
            {
                MeleeQiChainRow row = ChainRows[i];
                if (string.IsNullOrEmpty(row.Base) || map.ContainsKey(row.Base)) continue;
                map.Add(row.Base, row.SegmentCodes);
            }
            return map;
        }

        /// <summary>表 A 的**行数**（含任何重复行；xUnit 用它和索引条目数对账 ⇒ 重复行会当场暴露）。</summary>
        public static int TriggerRowCount { get { return TriggerRows.Count; } }

        /// <summary>表 A 索引里的**唯一键数**（≠ <see cref="TriggerRowCount"/> 说明表里有重复行）。</summary>
        public static int TriggerIndexCount { get { return s_byTrigger.Count; } }

        /// <summary>表 B 的行数。</summary>
        public static int ChainRowCount { get { return ChainRows.Count; } }

        /// <summary>查表 A（全名 trigger → 码）。空名/未知名 ⇒ false（调用方按兜底处理）。</summary>
        public static bool TryGetTriggerCode(string triggerName, out string code)
        {
            code = null;
            if (string.IsNullOrEmpty(triggerName)) return false;
            return s_byTrigger.TryGetValue(triggerName, out code);
        }

        /// <summary>查表 B（基名 → 逐段码数组；只读引用，禁改）。未知名 ⇒ false。</summary>
        /// <remarks>返回值是表内数组本体（只读消费；禁在调用方改写元素）。</remarks>
        public static bool TryGetChainCodes(string triggerBase, out string[] segmentCodes)
        {
            segmentCodes = null;
            if (string.IsNullOrEmpty(triggerBase)) return false;
            return s_byChain.TryGetValue(triggerBase, out segmentCodes);
        }

        /// <summary>是否登记为「无码」行（<see cref="NoCodeTriggerNames"/>）。</summary>
        public static bool IsNoCodeTrigger(string triggerName)
        {
            if (string.IsNullOrEmpty(triggerName)) return false;
            for (int i = 0; i < NoCodeTriggerNames.Count; i++)
            {
                if (string.Equals(NoCodeTriggerNames[i], triggerName, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ---------------- 唯一解析入口 ----------------

        /// <summary>
        /// 动作 → 方向码（spec §3.2.2 两条读取路径；返回码恒在闭集 <see cref="SkillQiGeometryRules.Codes"/> 内）。
        /// <para>
        /// 分派优先级（逐条对应 spec §3.2.2，**顺序即语义**）：
        /// <list type="number">
        /// <item>捕获名非空且命中表 A ⇒ 直接用（捕获 = 「实际播了什么」的地面真值，与计数不一致时以它为准）；</item>
        /// <item>裸基名直接命中表 A ⇒ 路径 A0（无编号武器：中键 `*_secondary` / 长枪 `spear_poke` 等；
        /// `chainLevels ≤ 1` 时原版只发裸名，捕获超窗后靠它重建）；</item>
        /// <item>`chainLevels &gt; 1` 且 `基名 + cainLevel0Based` 拼出的编号名命中表 A ⇒ 路径 A；</item>
        /// <item>基名命中表 B ⇒ 路径 B，段号 = `cainLevel0Based + 1`（越界 CLAMP 到表长）；</item>
        /// <item>其余（未知名 / 空名 / 脏值）⇒ <see cref="FallbackCode"/>（H，不拒发射 + 调用方一次性日志）。</item>
        /// </list>
        /// </para>
        /// <para>
        /// <b>randomAnims 不参与分派</b>：原版 `m_attackChainLevels &gt; 1`（chain 分支）与
        /// `m_attackRandomAnimations &gt;= 2`（random 分支）是 **else-if 互斥**且 chain 优先（反编译实读
        /// Attack.cs:411-429）⇒ 随机动画武器的精确变体名只可能来自捕获账本（路径 1），不需要第二个分派条件。
        /// 参数保留是为了让探针/日志能回显事实，且后续片不必改签名。
        /// </para>
        /// </summary>
        /// <param name="triggerBase">主源 `Attack.m_attackAnimation` 原值（`swing_longsword` / `swing_hammer` …；可空）。</param>
        /// <param name="chainLevels">主源 `Attack.m_attackChainLevels`（≤1 = 原版不发编号名）。</param>
        /// <param name="randomAnims">主源 `Attack.m_attackRandomAnimations`（只回显，不参与分派）。</param>
        /// <param name="cainLevel0Based">主源 `Attack.m_currentAttackCainLevel`（**0-based**；负值 = 未知）。</param>
        /// <param name="capturedTriggerName">辅源捕获账本里的 trigger 全名（空/null = 无捕获；时效窗由调用方用
        /// <see cref="ResolveWithCapture"/> 或 <see cref="IsCaptureFresh"/> 施加）。</param>
        public static string Resolve(
            string triggerBase, int chainLevels, int randomAnims, int cainLevel0Based, string capturedTriggerName)
        {
            string source;
            return Resolve(triggerBase, chainLevels, randomAnims, cainLevel0Based, capturedTriggerName, out source);
        }

        /// <summary>
        /// 同 <see cref="Resolve(string,int,int,int,string)"/>，另给出解析来源（<see cref="SourceCapture"/> /
        /// <see cref="SourceChainNamed"/> / <see cref="SourceChainTable"/> / <see cref="SourceFallback"/>）——
        /// 供运行时一次性日志、`dd_attackfact` 探针与对账测试区分「表命中」与「兜底」。
        /// </summary>
        public static string Resolve(
            string triggerBase, int chainLevels, int randomAnims, int cainLevel0Based,
            string capturedTriggerName, out string source)
        {
            // ① 捕获名优先（地面真值）：只有「非空 + 命中表 A」才生效；未知名不阻断后续路径重建
            string captured = Normalize(capturedTriggerName);
            string code;
            if (captured.Length > 0 && s_byTrigger.TryGetValue(captured, out code))
            {
                source = SourceCapture;
                return code;
            }

            string baseName = Normalize(triggerBase);
            if (baseName.Length == 0)
            {
                source = SourceFallback;
                return FallbackCode;
            }

            // ② 路径 A0：裸基名直接查表 A —— 无编号武器（中键 `sword_secondary` / `dual_knives_secondary` /
            //    长枪 `spear_poke` 等）在 `chainLevels <= 1` 时原版只发**裸名**（Attack.cs:411-430 第三支 :430），
            //    而表 A 里这些裸名行本来就登记着。端内实测（12-05 晚）：中键攻击动画时长 > 1.5s 捕获窗 ⇒ Stop 时
            //    捕获已超窗（fresh=0）、计数又绝不会拼出编号名（下一条要求 chainLevels>1）⇒ 缺这一步就必然掉到
            //    兜底 H（`sword_secondary` 突刺 / `dual_knives_secondary` 跳跃交叉斩方向全错）。
            //    安全性：连击武器的裸基名（`swing_longsword` / `swing_axe` / `greatsword` …）**不在**表 A
            //    （表 A 只登记带段号后缀的全名行；锁 = MeleeQiMapRulesTests 的裸名冲突扫描），`swing_hammer` /
            //    `swing_sledge` 也不在表 A（在表 B）⇒ 本支不会抢走路径 A 的编号名解析与路径 B 的段表解析。
            if (s_byTrigger.TryGetValue(baseName, out code))
            {
                source = SourceChainNamed;
                return code;
            }

            // ③ 路径 A：编号 trigger（`基名 + 段号`，段号 0-based，与 Attack.Start:421 拼接规则逐字一致）
            if (chainLevels > 1 && cainLevel0Based >= 0)
            {
                string named = baseName + cainLevel0Based.ToString(CultureInfo.InvariantCulture);
                if (s_byTrigger.TryGetValue(named, out code))
                {
                    source = SourceChainNamed;
                    return code;
                }
            }

            // ④ 路径 B：单动画名连击武器按连击计数取段（1-based），越界 CLAMP 到表长
            string[] segments;
            if (s_byChain.TryGetValue(baseName, out segments) && segments != null && segments.Length > 0)
            {
                int segment = cainLevel0Based + 1;
                if (segment < 1) segment = 1;
                if (segment > segments.Length) segment = segments.Length;
                source = SourceChainTable;
                return segments[segment - 1];
            }

            // ⑤ 兜底：未知名（镐/锄/mod 自定义动画）/ 主源读空 ⇒ H（不拒发射，调用方一次性日志）
            source = SourceFallback;
            return FallbackCode;
        }

        /// <summary>
        /// 带**捕获时效窗**的解析入口（宿主唯一调用点，防某条路径忘了判时效）：
        /// 捕获名只在 `0 ≤ capturedAge ≤ <see cref="CaptureWindowSeconds"/>` 内参与解析，超窗/脏值 ⇒
        /// 当「无捕获」处理，退回主源字段重建 / 表 B / 兜底。
        /// </summary>
        public static string ResolveWithCapture(
            string triggerBase, int chainLevels, int randomAnims, int cainLevel0Based,
            string capturedTriggerName, float capturedAge, out string source)
        {
            string captured = IsCaptureFresh(capturedAge) ? capturedTriggerName : null;
            return Resolve(triggerBase, chainLevels, randomAnims, cainLevel0Based, captured, out source);
        }

        /// <summary>
        /// 捕获是否还在可信窗内（`0 ≤ age ≤ 1.5s`）。NaN/±Inf/负值 ⇒ false（脏值一律当无捕获）。
        /// 边界取**闭区间**（恰 1.5s 仍可信），与"≤1.5s"的字面口径一致。
        /// </summary>
        public static bool IsCaptureFresh(float capturedAge)
        {
            if (float.IsNaN(capturedAge) || float.IsInfinity(capturedAge)) return false;
            return capturedAge >= 0f && capturedAge <= CaptureWindowSeconds;
        }

        /// <summary>
        /// 捕获名与「计数拼名」是否**分歧**（spec §3.2.2 对账规则）：用于运行时一次性日志登记
        /// 「原版实际发的名字和 `基名+段号` 对不上」（锤类 §9-R1 取证的关键观测点）。
        /// <para>
        /// **只在 `chainLevels &gt; 1` 时对账**：`chainLevels ≤ 1` 的武器原版根本不发编号名（Attack.cs:411-430
        /// 第三支直发裸名：中键 = `*_secondary`、长枪 = `spear_poke`、拳套 = `unarmed_attack`），也就不存在
        /// 「计数拼名」可比 ⇒ 无条件拼名会让这类武器**每一次**都报假分歧（端内实测噪声：捕获
        /// `sword_secondary` ≠ 拼名 `sword_secondary0`，对诊断毫无信息量，还淹没锤类的真分歧）。
        /// </para>
        /// 任一侧缺失（无捕获 / 无基名 / 段号未知）⇒ false（无从对账，不制造噪声）。
        /// </summary>
        /// <param name="chainLevels">主源 `Attack.m_attackChainLevels`（≤1 ⇒ 无编号名，直接 false）。</param>
        public static bool CaptureDisagreesWithChain(
            string triggerBase, int chainLevels, int cainLevel0Based, string capturedTriggerName)
        {
            if (chainLevels <= 1) return false;   // 无编号武器没有「计数拼名」⇒ 对账无意义（不许省这道门）
            string captured = Normalize(capturedTriggerName);
            string baseName = Normalize(triggerBase);
            if (captured.Length == 0 || baseName.Length == 0 || cainLevel0Based < 0) return false;
            string named = baseName + cainLevel0Based.ToString(CultureInfo.InvariantCulture);
            return !string.Equals(captured, named, StringComparison.Ordinal);
        }

        /// <summary>解析来源是否为兜底（运行时据此打「按兜底 H 发射」的一次性日志）。</summary>
        public static bool IsFallbackSource(string source)
        {
            return string.IsNullOrEmpty(source) || string.Equals(source, SourceFallback, StringComparison.Ordinal);
        }

        // ---------------- 远程命中闸（spec §3.2.5：判据单源） ----------------

        /// <summary>
        /// launch 块是否必须**静默跳过**：<paramref name="hitWasRanged"/> = 本次命中的逐击真值
        /// `HitData.m_ranged`（原版一切投射物命中写 true：Projectile.cs:510/649；一切近战命中默认 false）。
        /// <para>
        /// 为什么判据是 m_ranged 而不是武器名/动画名猜测：投掷矛（spear_throw）、弓、弩、法杖命中的共同点就是
        /// 它们是**投射物命中**；`m_ranged` 进网络序列化（HitData.cs:682/886），是逐击地面真值。
        /// 本闸只挡 launch 块，附伤等其它 kind 不受影响（武器过滤与它是正交两件事，spec §3.2.5 末段）。
        /// </para>
        /// <para>
        /// 非赋能语境（无命中事实）恒 false ⇒ 不闸（发射语义由技能自身 targeting 决定，既有路径逐位不变）。
        /// </para>
        /// </summary>
        public static bool IsRangedHitExcluded(bool hitWasRanged)
        {
            return hitWasRanged;
        }

        // ---------------- 内部 ----------------

        /// <summary>输入归一：null ⇒ 空串；首尾空白裁掉（trigger 名本身区分大小写，**不**做大小写折叠）。</summary>
        private static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Trim();
        }
    }
}
