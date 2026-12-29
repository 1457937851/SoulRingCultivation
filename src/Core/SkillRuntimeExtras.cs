using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillRuntimeExtras：V3 定义在 ActiveSkillRowV2 17 列之外的顶层运行时承接对象（M8-06-11 预置片）。
    // 纯核心层，零 Unity / BepInEx / Harmony 引用。
    //
    // 背景：SkillDefV3Downcast.ToActiveRowV2 是 V3→运行时唯一降型口，只映射 17 列线语法；其余顶层字段
    // （消耗冷却/引导矩阵/赋能/环境/前置门/改造槽/多段/武器过滤/年份曲线/相位挂载等）此前在运行时零可达。
    // 本对象在降型口旁路承接这些字段，不改 ActiveSkillRowV2 17 列结构，随 def 一起传递到运行时可达处，
    // 供 06-11 六单并行消费（每单只加纯消费逻辑，不再改降型口）。
    //
    // 缺省契约：所有字段的初始值 = 旧行为（基线 505 行 + 两引导技 W01_A02/W02_A09 零变化）。
    // 从基线 V2 行迁移来的 def（SkillDefV3Migrator.FromActiveRowV2 不写语义扩展字段）捕获出的 Extras
    // 必与 new SkillRuntimeExtras() 逐字段等价，由 xUnit 锁定。
    // ============================================================================================

    public sealed class SkillRuntimeExtras
    {
        // ---------------- 消耗冷却（17 列之外；cost_spirit/cd 已在 17 列，不在此） ----------------
        /// <summary>体力消耗（0 = 不耗，旧行为）。</summary>
        public float CostStamina = 0f;
        /// <summary>生命消耗（0 = 不耗，旧行为）。</summary>
        public float CostHp = 0f;
        /// <summary>物品消耗（空 = 不耗，旧行为）。</summary>
        public SkillDefCostItemV3 CostItem = new SkillDefCostItemV3();
        /// <summary>冷却组（空 = 无共享 CD，旧行为）。</summary>
        public string CooldownGroup = "";
        /// <summary>充能层数（1 = 单层，旧行为）。</summary>
        public int Charges = 1;
        /// <summary>公共冷却 GCD（false = 关，旧行为；候选默认关）。</summary>
        public bool GcdEnabled = false;
        /// <summary>触发间隔 ICD（0 = 无 ICD，旧行为）。</summary>
        public float Icd = 0f;

        // ---------------- 引导 ----------------
        /// <summary>引导矩阵骨架（缺省 = locked 锁定档 + on_release 松手结算，旧行为）。</summary>
        public SkillDefChannelV3 Channel = new SkillDefChannelV3();
        /// <summary>打断源矩阵（空 = 不打断，旧行为）。</summary>

        // ---------------- 效果块级曲线（M8-10 消费：scaleByChannel） ----------------
        /// <summary>
        /// 与 <see cref="SkillDefV3.Payloads"/> **同序**的效果块级曲线表（索引 = 效果块序号）。
        /// 降型口只映射 payload 文本，曲线这类结构化子字段只能旁路承接；运行时按效果块序号取值，
        /// 未捕获（CSV 基线行 / 定义无 payloads）为空表 ⇒ 曲线倍数恒 1 ⇒ 旧行为。
        /// </summary>
        public List<SkillDefCurveV3> PayloadCurves = new List<SkillDefCurveV3>();

        /// <summary>取第 <paramref name="index"/> 个效果块的曲线；越界/未配置返回 null。</summary>
        public SkillDefCurveV3 PayloadCurveAt(int index)
        {
            if (PayloadCurves == null || index < 0 || index >= PayloadCurves.Count) return null;
            return PayloadCurves[index];
        }

        // ---------------- 时序 ----------------
        /// <summary>相位挂载（空 = 无挂载，旧行为）。</summary>
        public List<SkillDefPhaseHookV3> PhaseHooks = new List<SkillDefPhaseHookV3>();

        // ---------------- M8-04c 语义扩展（顶层对象；null = 未配置 = 旧行为） ----------------
        /// <summary>G30 攻击事件触发源武器过滤。</summary>
        public SkillDefWeaponFilterV3 WeaponFilter = null;
        /// <summary>G29 赋能状态机（delivery=empower 时生效）。</summary>
        public SkillDefEmpowerV3 Empower = null;

        // ---------------- 积分片 b（I2 甲 / C5 / R2 乙）：加成项 + 设计年份 ----------------
        /// <summary>加成项 6 选 1（缺省 None = 无加成、零耗分；内置 1082 条全缺省）。</summary>
        public SkillBoostKind BoostKind = SkillBoostKind.None;
        /// <summary>加成项分配量（积分点；0 = 未分配）。</summary>
        public float BoostPoints = 0f;
        /// <summary>技能设计年份（0 = 缺省 = 槽原始上限，R8）。</summary>
        public int OverAbsorbYear = 0;
        /// <summary>G41 技能态变体（真身态覆盖）。</summary>
        public SkillDefTrueBodyVariantV3 TrueBodyVariant = null;
        /// <summary>
        /// C32 控制递减（W2b-2 运行时接线；null = 未配置/未启用 = 旧行为）。引用承接（def 是唯一真源）。
        /// **消费端读取口径**：<c>extras.ControlDr</c> → <see cref="SkillControlDrRules.ConfigOf"/>
        /// → <see cref="SkillControlDrRules.Apply"/>（禁宿主手抄四参 / 禁另写第二份递减数学）。
        /// 账本见 <see cref="SkillControlDrRuntime"/>；只吃 Stun/Taunt/Slow/AttackSlow 四控制种类。
        /// </summary>
        public SkillDefControlDrV3 ControlDr = null;
        /// <summary>
        /// G21 削韧处决窗口（null = 未配置/`{}` = 旧行为）。引用承接（def 是唯一真源）；
        /// 消费端读取口径：<c>extras.FinisherWindow</c> → <c>new SkillFinisherConfig(w.Enabled, w.Trigger, w.HpThreshold, w.Multiplier)</c>
        /// → <c>SkillFinisherRules.ResolveFactor/Evaluate</c>（禁另写第二份评估）。
        /// 注意 <c>SkillDefFinisherWindowV3.Cost</c> 只用于预算（C3-4），运行时零消费。
        /// </summary>
        public SkillDefFinisherWindowV3 FinisherWindow = null;


        /// <summary>
        /// G45 通用 toggle 框架（null = 未配置 / <c>{}</c> = 旧行为）。引用承接（def 是唯一真源）。
        /// **消费端读取口径（C1 运行时片）**：<c>extras.Toggle</c> 判开关态；ON 效果走 <c>def.Payloads</c>
        /// （既有 ExecutePayloads 管线），OFF 效果走 <c>Toggle.OffPayloads</c>，关闭退剩余 CD 用
        /// <c>Toggle.OffCdRatio</c> 且只服务**手动关闭**（自然到期/死亡/换魂不退）。
        /// 钳制/公式单源在 <c>SkillToggleRules</c>，本对象不复制数学。
        /// </summary>
        public SkillDefToggleV3 Toggle = null;


        /// <summary>
        /// P2 波 · 片 2 · P2-7：作者选择的演出预设名（<c>def.vfx_preset</c>，已 trim+小写）。
        /// <para>
        /// 为何落在 extras 而不是 <c>ActiveSkillRowV2</c>：17 列线语法里**没有**这一列（`active_skill_defs.csv`
        /// 17 列已满），而 extras 的既定职责就是「17 列之外的顶层字段承接对象」——vfx_preset 正是这类字段。
        /// 于是 CSV 基线行（extras == null）自然保持「不消费」的旧行为，V3 定义（extras 非 null）自动带上作者值。
        /// </para>
        /// <para>
        /// **不参与 <see cref="IsDefault"/>**：那个判据服务「扩展字段是否全默认 ⇒ 走旧路径」的兼容分支，
        /// 纯表现字段不参与任何旧路径判定；并进去只会让 34 条带作者值的定义在既有 IsDefault 断言上翻牌，收益为零。
        /// </para>
        /// </summary>
        public string VfxPreset = "";

        /// <summary>
        /// 表现表修复波 · S2：作者逐技能色调（<c>def.vfx_color</c>，<c>#RRGGBB</c>，空串 = 未配置）。
        /// 与 <see cref="VfxPreset"/> 同形同理由（17 列线语法无此列，走 extras 承接）：
        /// 颜色四档判据的第 ② 档（抽签元素 → **def** → 表现行 → 兜底），判据单源在
        /// <see cref="SkillPresentationResolveRules.DecideVfxColor"/>。不参与 <see cref="IsDefault"/>。
        /// </summary>
        public string VfxColor = "";

        /// <summary>
        /// 表现表修复波 · S2：作者逐技能缩放（<c>def.vfx_scale</c>，原值直递）。
        /// <para>
        /// ⚠ 「中性值 = 未配置」：<c>SkillDefV3.VfxScale</c> 的缺省值就是 1f，且序列化无条件写该字段
        /// （<c>SkillDefV3Json.cs:98</c>）⇒ 解析层分不出「作者写 1.0」与「作者没写」。故判据
        /// <see cref="SkillPresentationResolveRules.ResolveVfxScale"/> 把 ≤0 与中性 1.0 一律视为「未配置」
        /// （<see cref="SkillPresentationResolveRules.IsAuthoredScale"/>），让位给表现行的 0.77~1.05；
        /// 否则 506 条 def 恒 1f 会把行值永久压死（正是本波要修的失效面）。
        /// 想压住行值就写 0.5~2.5 里任一非 1.0 的值。不参与 <see cref="IsDefault"/>。
        /// </para>
        /// </summary>
        public float VfxScale;

        /// <summary>
        /// 从 V3 定义捕获 17 列之外的顶层字段。引用型字段走引用承接（def 是唯一真源，
        /// 本对象只负责把字段递到运行时可达处，不复制深层结构）；值型字段值拷贝。
        /// </summary>
        public static SkillRuntimeExtras Capture(SkillDefV3 def)
        {
            var e = new SkillRuntimeExtras();
            if (def == null) return e;

            e.CostStamina = def.CostStamina;
            e.CostHp = def.CostHp;
            e.CostItem = def.CostItem ?? new SkillDefCostItemV3();
            e.CooldownGroup = def.CooldownGroup ?? "";
            e.Charges = def.Charges;
            e.GcdEnabled = def.GcdEnabled;
            e.Icd = def.PassiveIcd;
            e.Channel = def.Channel ?? new SkillDefChannelV3();
            e.PayloadCurves = new List<SkillDefCurveV3>();
            if (def.Payloads != null)
            {
                for (int i = 0; i < def.Payloads.Count; i++)
                {
                    SkillDefPayloadV3 p = def.Payloads[i];
                    e.PayloadCurves.Add(p != null ? p.ScaleByChannel : null);
                }
            }
            e.PhaseHooks = def.PhaseHooks ?? new List<SkillDefPhaseHookV3>();
            e.WeaponFilter = def.WeaponFilter;
            e.Empower = def.Empower;
            // 积分片 b：加成项三键随 extras 递进主计划（缺省值 ⇒ 运行期判据短路，零行为变化）
            e.BoostKind = def.BoostKind;
            e.BoostPoints = def.BoostPoints;
            e.OverAbsorbYear = def.OverAbsorbYear;
            e.TrueBodyVariant = def.TrueBodyVariant;
            e.ControlDr = def.ControlDr;
            e.FinisherWindow = def.FinisherWindow;
            e.Toggle = def.Toggle;
            // P2-7：演出预设名随 extras 递进主计划（空串/未配置 = 旧行为：本地走 InferPresetFromPlan）
            e.VfxPreset = string.IsNullOrEmpty(def.VfxPreset) ? "" : def.VfxPreset.Trim().ToLowerInvariant();
            // S2：def 侧承接 color/scale（与 VfxPreset 同一批演出字段）。纯 def 值直递：
            // 「中性 1.0 = 未配置」的归一由判据 SkillPresentationResolveRules.IsAuthoredScale 负责，
            // 本环不自造值（SkillRuntimeExtrasTests.Capture_SourceLock_NoAssignmentBypassesDef 的反向锁）。
            e.VfxColor = def.VfxColor;
            e.VfxScale = def.VfxScale;
            return e;
        }

        /// <summary>
        /// 是否为「缺省 = 旧行为」态：所有字段都在初始值（等价于基线 V2 行迁移出的空语义定义）。
        /// 供消费端快速判断「无扩展字段可消费 → 直接走旧路径」。
        /// </summary>
        public bool IsDefault
        {
            get
            {
                if (CostStamina != 0f) return false;
                if (CostHp != 0f) return false;
                if (CostItem != null && (CostItem.Prefab != "" || CostItem.Count != 0)) return false;
                if (!string.IsNullOrEmpty(CooldownGroup)) return false;
                if (Charges != 1) return false;
                if (GcdEnabled) return false;
                if (Icd != 0f) return false;
                if (Channel != null && !IsDefaultChannel(Channel)) return false;
                if (PayloadCurves != null && PayloadCurves.Count != 0)
                {
                    for (int i = 0; i < PayloadCurves.Count; i++)
                    {
                        SkillDefCurveV3 c = PayloadCurves[i];
                        if (c != null && (c.Kind != SkillDefCurveKind.Linear || c.Rate != 0f || c.Cap != 0f)) return false;
                    }
                }
                if (PhaseHooks != null && PhaseHooks.Count != 0) return false;
                if (WeaponFilter != null) return false;
                if (Empower != null) return false;
                if (TrueBodyVariant != null) return false;
                // C32 控制递减：键存在即视为扩展字段（同 FinisherWindow/ComboWindow 口径）；
                // 语义中性（enabled=false）由 SkillControlDrRules.ConfigOf 判 null 旁路，此处不伪装成「未声明」。
                if (ControlDr != null) return false;
                // G21 处决窗口：键存在即视为扩展字段（同 Gate/Environment 口径）。
                // 语义中性（enabled=false / multiplier=1）由 SkillFinisherRules 判：因子位级 1.0f，
                // 故消费端即使不短路也零漂移；此处不把「已声明但关闭」伪装成「未声明」（否则掩盖 lint 面）。
                if (FinisherWindow != null) return false;
                // G24 连招窗口：键存在即视为扩展字段（同 FinisherWindow / Gate 口径）。语义中性
                // （enabled=false / window≤0）由 SkillComboRules.IsActive 判，本处不把「已声明但关闭」伪装成「未声明」。
                // G27 施法队列/预输入：键存在即视为扩展字段（同 ComboWindow / FinisherWindow 口径）。
                // 语义中性（enabled=false / 窗≤0）由 SkillCastQueueRules.ShouldQueue 判恒假，
                // 本处不把「已声明但关闭」伪装成「未声明」（否则掩盖后续 lint 面）。
                // G45 开关技：键存在即视为扩展字段（同 FinisherWindow / ComboWindow 口径）。语义中性
                // （enabled=false）的短路由运行时读 extras.Toggle?.Enabled 判，本处不把「已声明但关闭」
                // 伪装成「未声明」（否则掩盖后续 lint 面）。
                if (Toggle != null) return false;
                // G26 资源互换：键存在即视为扩展字段（同 Toggle / ComboWindow 口径）。语义中性（enabled=false）
                // 由 <c>SkillResourceConvertRules</c> 首行判（未启用 ⇒ 原账单原样），本处不把「已声明但关闭」
                // 伪装成「未声明」（否则掩盖后续 lint 面）。
                return true;
            }
        }

        /// <summary>
        /// 引导矩阵 <see cref="SkillDefChannelV3"/> 是否「语义全缺省」（= 未声明：等价于 new SkillDefChannelV3() 的初始值）。
        /// **缺省判定唯一真源**：本类 <see cref="IsDefault"/> 与 <see cref="SkillChannelMatrix.FromV3"/>（→ Legacy 单例回落）
        /// 共用本判据，宿主不得另写一份（夜间批·B1 `wjz no root` A1）。null 等价缺省。
        /// </summary>
        public static bool IsDefaultChannel(SkillDefChannelV3 c)
        {
            if (c == null) return true;
            if (c.Duration != 0f) return false;
            if (c.Min != 0f) return false;
            if (c.MovePolicy != "locked") return false;
            if (c.MoveSlowMult != 0f) return false;
            if (c.TurnPolicy != "none") return false;
            if (c.ReleaseMode != "on_release") return false;
            if (c.ReleaseOnInterrupt) return false;
            if (c.Drain != null && (c.Drain.Kind != SkillDefCurveKind.Linear || c.Drain.Rate != 0f || c.Drain.Cap != 0f)) return false;
            return true;
        }
    }
}
