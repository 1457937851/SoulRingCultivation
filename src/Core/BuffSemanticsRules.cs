using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-11 增益/减益语义层纯核心规则（标记引爆 G23）。零 Unity / BepInEx 引用，xUnit 直断。
    //
    // legacy 退役批 R3a2（2026-12-12）：`stack_mode` / `immune_window` / `cleanse_tag` /
    // `first_tick_delay` / `reaction` 五键（v4/v3/CSV 三源零数据）机制已整删——
    // 叠加三规则 / 免疫窗口 / 驱散标签解析 / DoT 首跳延迟 / 状态反应表 G19 全部随键消失，
    // 缺省即旧行为（叠加到上限、无窗口、无标签、首跳 = interval、无反应乘区）。**禁以任何形式补回**。
    //
    // 余下 payload 内联键（本文件 PayloadSemanticsKeys 封口）：
    //   max_stacks=<n>    叠层上限 / 标记引爆阈值（已有数值键）
    //   mark=<标记名>      标记层数 + 阈值引爆（G23，阈值走 max_stacks）
    //
    // 缺省契约：Mark 为 null 时 PayloadSemantics.IsDefault 为 true，消费端必须走旧路径。
    // ============================================================================================

    /// <summary>标记层数 + 阈值引爆（G23）的参数。</summary>
    public sealed class MarkRuleSpec
    {
        /// <summary>标记名（同一目标上不同名标记互不干扰）。</summary>
        public string Name = "";

        /// <summary>引爆阈值（层数达到即引爆；0 = 只累积不引爆）。</summary>
        public int Threshold;

        /// <summary>每次施加累积的层数（缺省 1）。</summary>
        public int StacksPerHit = 1;

        /// <summary>
        /// 引爆固伤（>0 生效）。来源：<c>mark_blast_flat</c>（专用键，优先）；未写时回落到旧键
        /// <c>value</c>（M8-R4-d/C16 前的唯一写法，与「减益幅度」共用同一个键 ⇒ 存量定义行为零变化）。
        /// </summary>
        public float BlastFlat;

        /// <summary>
        /// 引爆倍率（走 <c>CombatDamageApplier.ComputeSkillDamage</c> 的系数，>0 生效）。来源：
        /// <c>mark_blast_scale</c>（专用键，优先）；未写时回落到旧键 <c>scale</c>。
        /// </summary>
        public float BlastScale;

        public MarkRuleSpec Clone()
        {
            return new MarkRuleSpec
            {
                Name = Name,
                Threshold = Threshold,
                StacksPerHit = StacksPerHit,
                BlastFlat = BlastFlat,
                BlastScale = BlastScale
            };
        }
    }

    /// <summary>
    /// 一个 payload 效果块上的 M8-11 语义参数集合（由 <see cref="TryParse"/> 从
    /// <see cref="SkillParamMap"/> 一次性解析，运行期不再碰字符串）。
    /// </summary>
    public sealed class PayloadSemantics
    {
        /// <summary>全缺省实例（= 旧行为基线），运行期可直接复用。</summary>
        public static readonly PayloadSemantics Default = new PayloadSemantics();

        /// <summary>`max_stacks`：叠层上限 / 标记引爆阈值；0 = 未声明。</summary>
        public int MaxStacks;

        /// <summary>`mark`：标记层数 + 阈值引爆；null = 未声明。</summary>
        public MarkRuleSpec Mark;

        /// <summary>是否为「缺省 = 旧行为」态（全部键未声明）。</summary>
        public bool IsDefault
        {
            get
            {
                if (Mark != null) return false;
                return true;
            }
        }

        /// <summary>
        /// 解析一个 payload 的 `SkillParamMap`。键彼此独立：任何一个非法值都返回 false + 可读错误
        /// （调用端记日志并退回 <see cref="Default"/>，绝不静默改语义）。
        /// </summary>
        public static bool TryParse(SkillParamMap map, out PayloadSemantics semantics, out string error)
        {
            semantics = Default;
            error = null;
            if (map == null || map.IsEmpty) return true;

            var parsed = new PayloadSemantics();

            if (map.Has("max_stacks"))
            {
                float raw;
                if (!map.TryGetFloat("max_stacks", out raw))
                {
                    error = "max_stacks 取值不是数字";
                    return false;
                }
                int stacks = (int)Math.Round(raw);
                if (stacks < 0) stacks = 0;
                if (stacks > MarkRules.MaxThreshold) stacks = MarkRules.MaxThreshold;
                parsed.MaxStacks = stacks;
            }

            string markRaw = map.GetRaw("mark");
            if (!string.IsNullOrEmpty(markRaw))
            {
                MarkRuleSpec spec;
                if (!TryParseMark(markRaw, map, out spec, out error)) return false;
                parsed.Mark = spec;
            }

            semantics = parsed;
            return true;
        }

        private static bool TryParseMark(string raw, SkillParamMap map, out MarkRuleSpec spec, out string error)
        {
            spec = null;
            error = null;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                error = "mark 取值不能为空（合法形式：单个小写标识符标记名）";
                return false;
            }
            if (!SkillParamSyntax.IsIdentifier(trimmed))
            {
                error = "mark '" + raw + "' 不是合法标记名（只允许小写标识符 a-z0-9_；阈值请写在 max_stacks）";
                return false;
            }

            // 阈值复用 max_stacks（payload 取值语法不允许 `名字:阈值` 子参数）；
            // 换算（先>0 再四舍五入、最后封顶 99）单源 MarkRules.ComputeThreshold（本次 R2-D2a-r2 抽出，行为零变）
            int threshold = 0;
            if (map != null)
            {
                threshold = MarkRules.ComputeThreshold(map.GetFloat("max_stacks", 0f));
            }

            int stacksPerHit = 1;
            if (map != null && map.Has("amount"))
            {
                float amount = map.GetFloat("amount", 1f);
                if (amount >= 1f) stacksPerHit = (int)Math.Round(amount);
            }

            // M8-R4-d/C16：引爆伤害双义拆分。旧口径 `value`（固伤）/`scale`（倍率）与减益自身的数值
            // 共用同一个键 —— 想单独调「减多少」就顺带改了「爆多少」。新增两个专用键，
            // **新键显式优先、旧键缺席即回落**（既要能分别调，也要让存量定义零变化）。
            spec = new MarkRuleSpec
            {
                Name = MarkRules.NormalizeName(trimmed),
                Threshold = threshold,
                StacksPerHit = Math.Max(1, stacksPerHit),
                BlastFlat = ResolveBlast(map, PayloadSemanticsKeys.MarkBlastFlat, "value"),
                BlastScale = ResolveBlast(map, PayloadSemanticsKeys.MarkBlastScale, "scale")
            };
            return true;
        }

        /// <summary>
        /// 引爆数值的取键单源：专用键 <paramref name="dedicatedKey"/> 在场即用它（显式写 0 = 关掉引爆），
        /// 否则回落旧键 <paramref name="legacyKey"/>（C16 前的唯一写法）。负值一律按 0（与旧实现
        /// <c>Math.Max(0f, …)</c> 同口径）。
        /// </summary>
        private static float ResolveBlast(SkillParamMap map, string dedicatedKey, string legacyKey)
        {
            if (map == null) return 0f;
            string key = map.Has(dedicatedKey) ? dedicatedKey : legacyKey;
            return Math.Max(0f, map.GetFloat(key, 0f));
        }

        /// <summary>按需克隆（运行期缓存共享默认实例时防止调用端污染）。</summary>
        public PayloadSemantics Clone()
        {
            return new PayloadSemantics
            {
                MaxStacks = MaxStacks,
                Mark = Mark != null ? Mark.Clone() : null
            };
        }
    }

    /// <summary>
    /// 驱散标签（`cleanse_tag`）的解析与匹配。施加端把标签打在状态条目上，驱散端用过滤串挑条目。
    /// 匹配规则：大小写不敏感；通配只有**一个**合法写法 `all`（DSL 取值只收小写标识符，
    /// `*` 进不了语法层 —— 代码里的 <see cref="Wildcard"/> 只是内部归一表示，不是可写取值）；
    /// 未打标签的条目两边都跳过（具名与通配都扫不到空标签）。
    /// </summary>
    public static class CleanseTagRules
    {
        /// <summary>
        /// 多标签分隔符。`cleanse_tag` 已由语法层豁免（<see cref="SkillParamSyntax.AllowsPlusAlias"/>，
        /// 键集 <see cref="SkillParamSyntax.PlusAliasValueKeys"/>），`burn+slow` 能原样进字典；
        /// 段形状由 <see cref="SkillParamSyntax.IsPlusAliasText"/> 逐段校验，
        /// 去重与小写归一化在 <see cref="Parse"/>。
        /// **段数没有上限**（`burn+slow+poison+…` 写多少段收多少段，只按去重后条数生效）——
        /// 多写只会让驱散面变宽，不会红；需要收窄请在配置侧控制。
        /// </summary>
        public const char Separator = '+';

        /// <summary>通配词（payload 语法允许的小写标识符写法）。</summary>
        public const string WildcardToken = "all";

        /// <summary>
        /// 通配的**内部**表示（非可写取值）：DSL 侧只认 <see cref="WildcardToken"/>（`all`），
        /// 语法层不会收 `*`；本常量仅供解析结果与匹配逻辑内部比较。
        /// </summary>
        public const string Wildcard = "*";

        public static string Normalize(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            string t = tag.Trim().ToLowerInvariant();
            return t == WildcardToken ? Wildcard : t;
        }

        /// <summary>解析单个标签/通配词；空串返回空集合。</summary>
        public static List<string> Parse(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(raw)) return list;
            string[] parts = raw.Split(Separator);
            for (int i = 0; i < parts.Length; i++)
            {
                string tag = Normalize(parts[i]);
                if (tag.Length == 0) continue;
                if (!list.Contains(tag)) list.Add(tag);
            }
            return list;
        }

        /// <summary>过滤串是否命中某条目的标签。</summary>
        public static bool Matches(IReadOnlyList<string> filter, string entryTag)
        {
            if (filter == null || filter.Count == 0) return false;
            string tag = Normalize(entryTag);
            for (int i = 0; i < filter.Count; i++)
            {
                string f = filter[i];
                if (f == Wildcard)
                {
                    if (tag.Length > 0) return true;
                    continue;
                }
                if (tag.Length > 0 && string.Equals(f, tag, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    /// <summary>标记层数累积与阈值引爆（G23）的纯判定。</summary>
    public static class MarkRules
    {
        /// <summary>阈值上限（与 `max_stacks` 的整数上限同一口径）。</summary>
        public const int MaxThreshold = 99;

        public static string NormalizeName(string raw)
        {
            return string.IsNullOrEmpty(raw) ? "" : raw.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// 阈值换算单源：`max_stacks` 原值 → 引爆阈值 —— 先判 &gt;0、再四舍五入、最后按
        /// <see cref="MaxThreshold"/> 封顶；非数字/非正数/圆整归零一律得 0（= 只累积不引爆）。
        /// 运行期解析（`PayloadSemantics.TryParseMark`）与「为什么阈值没生效」的解释
        /// （<see cref="DescribeThresholdProblem"/>）共用本函数，防「运行期算一遍、文案再猜一遍」。
        /// </summary>
        public static int ComputeThreshold(float rawMaxStacks)
        {
            if (!(rawMaxStacks > 0f)) return 0;
            int threshold = (int)Math.Round(rawMaxStacks);
            return threshold > MaxThreshold ? MaxThreshold : threshold;
        }

        /// <summary>
        /// 阈值不可用原因的兜底文案：<see cref="DescribeThresholdProblem"/> 判为「可用」时不该被调用，
        /// 留一句兜底防调用方拿到 null 拼出半个括号。
        /// </summary>
        public const string ThresholdProblemUnknown = "max_stacks 取值不可用";

        /// <summary>
        /// 标记阈值不可用的**人话原因**（O-4 回显单源）：自动描述与 lint 黄字都调这里，
        /// 保「玩家填了什么、为什么阈值没生效」全仓只有一处口径（此前两处各写一套 TryGetValue/ContainsKey，已漂移）。
        /// 返回**不含括号**的原因短语，调用方自行套容器；阈值可用（<see cref="ComputeThreshold"/> ≥1）返回 null。
        /// 四种落空写法分开说，因为它们不是同一件事：
        ///   ① 没写键 → 「未写 max_stacks」
        ///   ② 写了但不是数字（`abc`） → 「取值无效（不是数字）」——说「未写」是失真（玩家确实填了）；
        ///     主路径走不到（`PayloadSemantics.TryParse` 的数值键守卫会先整体失败，由值域红报因），本函数自身仍答得准
        ///   ③ 写了 0/负数 → 「阈值需为正数」
        ///   ④ 写了正数但圆整归零（`0.4`） → 「圆整后为 0（阈值需 ≥1 层）」——填的是正数，说「需为正数」是失真
        /// </summary>
        public static string DescribeThresholdProblem(string rawMaxStacks)
        {
            if (string.IsNullOrWhiteSpace(rawMaxStacks)) return "未写 max_stacks";

            float raw;
            if (!SkillParamSyntax.TryParseNumber(rawMaxStacks, out raw))
            {
                // 写了但不是数字（`abc`）：别说「未写」（玩家确实填了）。
                // 实路径备注：`PayloadSemantics.TryParse` 对非数字 `max_stacks` 会先返回 false（它自带的数值键守卫），
                // ⇒ 描述/lint 根本走不到阈值分支（只报值域红 param_value_not_number）；本分支是单源 API 的自洽兜底。
                return "max_stacks=" + rawMaxStacks.Trim() + "，取值无效（不是数字）";
            }

            string echo = "max_stacks=" + SkillParamSyntax.Fmt(raw);
            if (!(raw > 0f)) return echo + "，阈值需为正数";
            if (ComputeThreshold(raw) <= 0) return echo + "，圆整后为 0（阈值需 ≥1 层）";
            return null;
        }

        /// <summary>
        /// 累积层数：达到阈值则本次引爆并把层数清零（返回值 <paramref name="newStacks"/> = 0）。
        /// 阈值 &lt;= 0 表示只累积不引爆（层数封顶在 <see cref="MaxThreshold"/>）。
        /// </summary>
        public static bool TryAccumulate(int currentStacks, int addStacks, int threshold, out int newStacks, out bool detonate)
        {
            detonate = false;
            int add = addStacks > 0 ? addStacks : 1;
            int before = currentStacks > 0 ? currentStacks : 0;
            int after = before + add;

            if (threshold <= 0)
            {
                newStacks = after > MaxThreshold ? MaxThreshold : after;
                return true;
            }

            if (after >= threshold)
            {
                detonate = true;
                int overflow = after - threshold;
                newStacks = overflow > 0 ? (overflow > MaxThreshold ? MaxThreshold : overflow) : 0;
                return true;
            }

            newStacks = after > MaxThreshold ? MaxThreshold : after;
            return true;
        }

        /// <summary>
        /// 标记是否已过期（过期则下次施加前必须清零重新累积）。
        /// <paramref name="expireAt"/> &lt;= 0 表示尚未建立存活期，视为未过期。
        /// </summary>
        public static bool IsExpired(float expireAt, float now)
        {
            return expireAt > 0f && now >= expireAt;
        }
    }

    /// <summary>
    /// 光环（<c>AllyAura</c> / 真身光环）脉中与远端合并的纯规则（M8-11 光环补参）。
    /// 硬编码点原为 <c>PassiveRuntime</c> 里的 <c>next = now + 0.5f</c> 与「无条件覆盖写」。
    /// </summary>
    public static class AuraPulseRules
    {
        /// <summary>默认脉中周期（秒）= M8 之前的旧硬编码行为（基线）。</summary>
        public const float DefaultPulseSeconds = 0.5f;

        /// <summary>脉中周期下限（秒）：0.2s 以下视为配置错误，按下限钳制（性能护栏）。</summary>
        public const float MinPulseSeconds = 0.2f;

        /// <summary>脉中周期上限（秒）：高于 5s 时光环续期跟不上 1.5s 的条目 TTL，故封顶。</summary>
        public const float MaxPulseSeconds = 5f;

        /// <summary>
        /// 从声明值集合解出光环脉中周期：取**最小正值**（多行时以最快节拍为准），
        /// 无正值时回退 <see cref="DefaultPulseSeconds"/>（基线零变化），最后钳到 [Min, Max]。
        /// </summary>
        public static float ResolvePulsePeriod(IReadOnlyList<float> declaredDurations)
        {
            float period = 0f;
            if (declaredDurations != null)
            {
                for (int i = 0; i < declaredDurations.Count; i++)
                {
                    float d = declaredDurations[i];
                    if (d <= 0f || float.IsNaN(d) || float.IsInfinity(d)) continue;
                    if (period <= 0f || d < period) period = d;
                }
            }
            if (period <= 0f) return DefaultPulseSeconds;
            if (period < MinPulseSeconds) return MinPulseSeconds;
            if (period > MaxPulseSeconds) return MaxPulseSeconds;
            return period;
        }

        /// <summary>
        /// 远端光环重写取值：<paramref name="takeStrongest"/> = true 时取最强（同源不叠加取最强），
        /// false 时直接采用本次值（= 旧「先删前缀再覆盖写」行为，联机基线零变化）。
        /// </summary>
        public static float MergeRemoteValue(float existingValue, float incomingValue, bool takeStrongest)
        {
            if (!takeStrongest) return incomingValue;
            return existingValue > incomingValue ? existingValue : incomingValue;
        }

        /// <summary>
        /// M8-11/C33：光环「是否含自身」的键名（被动 <c>condition</c> 域；白名单登记在
        /// <c>SkillParamRules.ConditionKeys</c>，取键规则在本类 <see cref="ResolveIncludeSelf"/>）。
        /// </summary>
        public const string IncludeSelfKey = "include_self";

        /// <summary>
        /// 光环作用集合是否把**施法者自身**算进去：缺省 <c>true</c>（含自身 = 旧行为）。
        /// 口径：自身那一份是「所有 <c>ally_aura</c> 行合成一整包」（<c>PassiveLedgerBridge.SyncAggregate</c>
        /// 单前缀挂账），无法逐行排除自己 ⇒ 取「**任一行显式写 0 即排除**」（0 优先），
        /// 免得写成「某行开关写了却静默无效」。
        /// </summary>
        /// <param name="declaredToggles">
        /// 每项 = 该行的原始取值：<c>&lt;0</c> / NaN / 无穷 = 未声明（缺省 = 含自身）；<c>0</c> = 不含；
        /// <c>&gt;0</c> = 含。（非 0/1 的误填在 <c>SkillParamRules.TryParseCondition</c> 已硬拒，到不了这里。）
        /// </param>
        public static bool ResolveIncludeSelf(IReadOnlyList<float> declaredToggles)
        {
            if (declaredToggles == null) return true;
            for (int i = 0; i < declaredToggles.Count; i++)
            {
                float v = declaredToggles[i];
                if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) continue;   // 未声明 → 缺省（含自身）
                if (v <= 0f) return false;                                       // 任一行写 0 → 排除自身
            }
            return true;
        }
    }

    /// <summary>
    /// M8-11 六个语义参数键的**值域单一真源**（四链共用）：
    /// lint（错值红 + 人话）、编辑器真下拉选项（<c>ParamEnumOptions</c>）、枚举值中文（<c>SkillForgeFieldLabels.ParamValue</c>）、
    /// 运行期解析（<see cref="PayloadSemantics.TryParse"/>）全部从这里取口径，不各自维护一份词表。
    /// </summary>
    public static class PayloadSemanticsKeys
    {
        public const string Mark = "mark";

        /// <summary>
        /// M8-R4-d/C16：标记引爆固伤的**专用键**（旧写法 <c>value</c> 仍兼容，新键显式优先）。
        /// 与 <c>max_stacks</c>/<c>amount</c> 同层：都是「通用/专用数值子键」，不是顶层语义开关键。
        /// </summary>
        public const string MarkBlastFlat = "mark_blast_flat";

        /// <summary>M8-R4-d/C16：标记引爆倍率的**专用键**（旧写法 <c>scale</c> 仍兼容，新键显式优先）。</summary>
        public const string MarkBlastScale = "mark_blast_scale";

        // ---------------- 机制补齐波批 3 · S2（载荷域新键片）----------------
        // **载荷域专用数值键**：与上面的 MarkBlast* 同层（缺省 = 不启用，正确种子是「不落键」），
        // 不是顶层语义开关 ⇒ **不进** <see cref="All"/> / <see cref="Symbolic"/>（与 max_stacks/amount 同层）。
        //
        // legacy 退役批·R3b：`flat` / `crowd_scale_pct` / `crowd_max_pct` 三键的**机制已删**
        // （解析字段 / 消费段 / 规则类 / 面板 verbatim 全摘，v4 零行、不计价）——三个常量此后只作
        // **语法白名单留口**存在：v3 冻结件（golden 对照组）与旧用户库仍写着它们，语法层必须继续放行
        // （写了静默无效，而不是整条定义编译失败）；真删归 R4 CSV 改写批。

        /// <summary>legacy 退役批·R3b：`damage`/`dot` 的 `flat`（定值伤害）——**机制已删**，常量仅为语法留口。</summary>
        public const string Flat = "flat";

        /// <summary>
        /// 批 3 · P1-9：`damage` 的**削韧定值**（点数；值域 [0, 1000]，单源
        /// <see cref="SkillParamRules.MaxStaggerFlatPoints"/>）。与既有 `stagger`（倍率，写进
        /// `HitData.m_staggerMultiplier`）**严格区分、禁复用**：本键走原版
        /// `Character.AddStaggerDamage` 累积器（`DdStaggerRuntime.AddPoints`），达阈值由原版触发硬直。
        /// **不放行 dot**：DoT 逐跳只 `WriteDamage`，放行即静默无效。
        /// </summary>
        public const string StaggerFlat = "stagger_flat";

        /// <summary>legacy 退役批·R3b：`apply_buff` 的 `crowd_scale_pct`——**机制已删**，常量仅为语法留口。</summary>
        public const string CrowdScalePct = "crowd_scale_pct";

        /// <summary>legacy 退役批·R3b：`apply_buff` 的 `crowd_max_pct`——**机制已删**，常量仅为语法留口。</summary>
        public const string CrowdMaxPct = "crowd_max_pct";

        /// <summary>
        /// 语义键的固定清单（编辑器/lint/自检矩阵逐键遍历）。
        /// **不含** <see cref="MarkBlastFlat"/>/<see cref="MarkBlastScale"/>/<see cref="StaggerFlat"/> 等数值子键：
        /// 它们与 <c>max_stacks</c>/<c>amount</c> 同层（缺省=不启用），而本清单只列「顶层语义开关」。
        /// R3a2 起只剩 <see cref="Mark"/>（mark 族归 R3b）。
        /// </summary>
        public static readonly IReadOnlyList<string> All = new[]
        {
            Mark
        };

        /// <summary>符号键（取值不是数字，走词表/标识符校验）：mark。</summary>
        public static readonly IReadOnlyList<string> Symbolic = new[]
        {
            Mark
        };

        public static bool IsSemanticKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static bool IsSymbolicKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < Symbolic.Count; i++)
            {
                if (string.Equals(Symbolic[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 符号键取值校验（lint 红用）：<paramref name="error"/> 是人话错误，<paramref name="hint"/> 是修正建议。
        /// 非符号键返回 true（不归本函数管）。
        /// </summary>
        public static bool TryValidateSymbolicValue(string key, string value, out string error, out string hint)
        {
            error = null;
            hint = null;
            if (!IsSymbolicKey(key)) return true;
            string v = value == null ? "" : value.Trim();
            if (v.Length == 0)
            {
                error = "「" + key + "」的值为空";
                hint = "填写一个合法值，或删除该参数键";
                return false;
            }

            // mark：单个小写标识符标记名（阈值写 max_stacks）
            if (!SkillParamSyntax.IsIdentifier(v))
            {
                error = "标记名「" + v + "」不是合法名字";
                hint = "改为小写标识符（a-z0-9_），引爆阈值请写在 max_stacks";
                return false;
            }
            return true;
        }

    }
}
