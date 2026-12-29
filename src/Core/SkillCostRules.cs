using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-10 消耗 / 冷却经济纯核心（spec §6.6）：零 Unity / BepInEx 引用，xUnit 可直测。
    //
    // 覆盖范围：
    //   ① 四类消耗的**统一判定单源**（魂力 / 体力 / 生命 / 物品弹药）——不足即拒绝，人话文案单源在
    //      SkillCastFailureRules（本文件只给「缺哪个」）；
    //   ② 充能层数（`charges` 基底）：一次施放消耗 1 层，层数未尽不进冷却，耗尽才进完整冷却并回满；
    //   ③ 冷却组（`cooldown_group`）：同组技能共享 CD（同组其它技一起进冷却）；
    //   ④ 跨技冷却作用域（G37）：按自身 / 指定槽位 / 流派 / 标签 / 全部，重置或延长他技 CD；
    //   ⑤ 施法前置门 + 空放分支（G39）与同技多段（G42）的纯规则（消费端在 _SkillSystem_ 侧）。
    //
    // 缺省契约：extras == null（CSV 基线行）⇒ 所有方法返回「无消耗/单层/无组/不改他技」⇒ 旧行为。
    // ============================================================================================

    /// <summary>消耗种类（判定顺序与文案单源顺序一致：魂力 → 体力 → 生命 → 物品）。</summary>
    public enum SkillCostKind
    {
        None = 0,
        Spirit = 1,
        Stamina = 2,
        Hp = 3,
        Item = 4
    }

    /// <summary>
    /// 一次施放的完整消耗账单（不可变）。魂力来自 17 列 `spirit_cost`，其余三类来自 `SkillRuntimeExtras`。
    /// </summary>
    public readonly struct SkillCostBundle
    {
        public readonly float Spirit;
        public readonly float Stamina;
        public readonly float Hp;
        /// <summary>物品消耗的 prefab 名（空 = 不耗物品）。</summary>
        public readonly string ItemPrefab;
        public readonly int ItemCount;

        public SkillCostBundle(float spirit, float stamina, float hp, string itemPrefab, int itemCount)
        {
            Spirit = spirit > 0f ? spirit : 0f;
            Stamina = stamina > 0f ? stamina : 0f;
            Hp = hp > 0f ? hp : 0f;
            ItemPrefab = itemPrefab ?? "";
            ItemCount = itemCount > 0 ? itemCount : 0;
        }

        public bool ConsumesItem { get { return ItemPrefab.Length > 0 && ItemCount > 0; } }

        /// <summary>是否完全无消耗（旧行为判定，用于快路径）。</summary>
        public bool IsFree { get { return Spirit <= 0f && Stamina <= 0f && Hp <= 0f && !ConsumesItem; } }

        public static readonly SkillCostBundle Free = new SkillCostBundle(0f, 0f, 0f, "", 0);
    }

    /// <summary>消耗/冷却经济的纯规则集合。</summary>
    public static class SkillCostRules
    {
        /// <summary>生命消耗的安全底线：扣到剩这么点就拒绝（绝不用技能把自己扣死）。</summary>
        public const float MinHpRemain = 1f;

        /// <summary>充能层数上限（防编辑器填天文数字）。</summary>
        public const int MaxCharges = 99;

        /// <summary>
        /// 解析一次施放的消耗账单。<paramref name="extras"/> 为空 ⇒ 只剩魂力（旧行为）。
        /// </summary>
        public static SkillCostBundle Resolve(SkillRuntimeExtras extras, float spiritCost)
        {
            if (extras == null) return new SkillCostBundle(spiritCost, 0f, 0f, "", 0);
            SkillDefCostItemV3 item = extras.CostItem;
            string prefab = item != null ? (item.Prefab ?? "") : "";
            int count = item != null ? item.Count : 0;
            if (prefab.Length == 0) count = 0;   // prefab 空 = 不耗物品（半配置不生效，不半扣）
            return new SkillCostBundle(spiritCost, extras.CostStamina, extras.CostHp, prefab, count);
        }

        /// <summary>
        /// 判定能否付得起这份账单（**顺序即拒绝优先级**，与文案单源同序）：
        /// 魂力 → 体力 → 生命（须留 <see cref="MinHpRemain"/>）→ 物品（数量够）。
        /// 返回 <see cref="SkillCostKind.None"/> 表示全部付得起。
        /// </summary>
        public static SkillCostKind Missing(
            SkillCostBundle cost,
            float spirit,
            float stamina,
            float hp,
            int itemCount)
        {
            if (cost.Spirit > 0f && spirit + 1e-4f < cost.Spirit) return SkillCostKind.Spirit;
            if (cost.Stamina > 0f && stamina + 1e-4f < cost.Stamina) return SkillCostKind.Stamina;
            if (cost.Hp > 0f && hp - cost.Hp < MinHpRemain - 1e-4f) return SkillCostKind.Hp;
            if (cost.ConsumesItem && itemCount < cost.ItemCount) return SkillCostKind.Item;
            return SkillCostKind.None;
        }

        // ---------------- 充能层数（charges） ----------------

        /// <summary>本次施放可用的最大层数（extras 缺省 ⇒ 1）。</summary>
        public static int MaxChargesOf(SkillRuntimeExtras extras)
        {
            int n = extras != null ? extras.Charges : 1;
            if (n < 1) n = 1;
            if (n > MaxCharges) n = MaxCharges;
            return n;
        }

        /// <summary>
        /// 一次施放后的层数：满层第一次施放后 = max-1。返回 ≥0。
        /// </summary>
        public static int ConsumeCharge(int current, int max)
        {
            if (max < 1) max = 1;
            int c = current <= 0 ? max : current;   // 0 = 未初始化 ⇒ 视为满层
            c -= 1;
            return c < 0 ? 0 : c;
        }

        /// <summary>层数耗尽时才进完整冷却（未耗尽 = 只剩层数限制，冷却不启动）。</summary>
        public static bool ShouldStartCooldown(int remainingCharges)
        {
            return remainingCharges <= 0;
        }

        /// <summary>冷却结束时回满层数。</summary>
        public static int RefillCharges(int max)
        {
            return max < 1 ? 1 : max;
        }

        /// <summary>
        /// 充能门（**纯规则单源**，运行时 <c>SkillCastStateRuntime.ChargesAvailable</c> 直接委托本函数）：
        /// CD 已到期（remaining ≤ 0）⇒ 层数回满；CD 未到期 ⇒ 返回当前剩余。
        /// 用来堵「层数用尽 → 写 CD → CD 到期后仍因层数 = 0 被拒」的死锁（P0-1）。
        /// </summary>
        public static int ChargesAvailable(int remaining, int max, float cooldownRemaining)
        {
            if (max < 1) max = 1;
            if (max == 1) return 1;                        // 单层技（旧行为）：没有充能概念，门恒放行
            if (cooldownRemaining <= 0f) return max;      // CD 到期 = 充能周期结束 ⇒ 回满
            // 这里 0 就是「真的用完了」（未初始化的满层由调用端的账本查询负责返回 max），必须如实返回 0 才能拒放
            if (remaining < 0) remaining = 0;
            return remaining > max ? max : remaining;
        }

        /// <summary>
        /// 结算点扣层裁决（P0-2：只在「施放/引导真正成功结算」时扣层，打断/取消失败不扣）：
        /// 返回 true = 本发耗尽层数、应当进完整冷却；<paramref name="remaining"/> 输出扣后剩余。
        /// </summary>
        public static bool SettleCharge(int currentRemaining, int max, bool consumed, out int remaining)
        {
            if (max < 1) max = 1;
            // 同上：0 = 真的耗尽（未初始化满层由账本查询保证），不能在这里当成满层，否则「耗尽」永远判不出来
            int cur = currentRemaining < 0 ? 0 : (currentRemaining > max ? max : currentRemaining);
            if (!consumed)
            {
                // 未成功结算（打断/取消）：不扣层；只有本来就空着才按「耗尽」口径进 CD
                remaining = cur;
                return cur <= 0;
            }
            remaining = cur - 1;
            if (remaining < 0) remaining = 0;
            return ShouldStartCooldown(remaining);
        }

        // ---------------- 冷却组（cooldown_group） ----------------

        /// <summary>归一化冷却组名（去空白、小写；空 = 无组）。</summary>
        public static string NormalizeGroup(string group)
        {
            if (string.IsNullOrEmpty(group)) return "";
            return group.Trim().ToLowerInvariant();
        }

        /// <summary>两个冷却组名是否同组（空组永远不同组 —— 未配置不共享）。</summary>
        public static bool SharesGroup(string a, string b)
        {
            string na = NormalizeGroup(a);
            string nb = NormalizeGroup(b);
            return na.Length > 0 && na == nb;
        }

        // ---------------- 跨技冷却作用域（G37） ----------------

        /// <summary>跨技冷却作用域：改哪些技能的 CD。</summary>
        public enum CdScope
        {
            /// <summary>只改自己（缺省 = 旧行为）。</summary>
            Self = 0,
            /// <summary>按槽位（`cd_scope_value` = 槽位号）。</summary>
            Slot = 1,
            /// <summary>按流派（`cd_scope_value` = 六系之一）。</summary>
            School = 2,
            /// <summary>按冷却组标签（`cd_scope_value` = 冷却组名）。</summary>
            Tag = 3,
            /// <summary>该魂师身上全部主动技。</summary>
            All = 4
        }

        /// <summary>跨技冷却动作：写 CD / 清 CD / 在剩余上增减。</summary>
        public enum CdOp
        {
            /// <summary>直接写（`set_cd` 旧口径）。</summary>
            Set = 0,
            /// <summary>清掉（`reset_cd` 旧口径）。</summary>
            Reset = 1,
            /// <summary>在剩余 CD 上加减秒数（`value` 为负 = 减）。</summary>
            Shift = 2
        }

        public static bool TryParseScope(string wire, out CdScope scope)
        {
            switch (Norm(wire))
            {
                case "":
                case "self": scope = CdScope.Self; return true;
                case "slot": scope = CdScope.Slot; return true;
                case "school": scope = CdScope.School; return true;
                case "tag":
                case "group": scope = CdScope.Tag; return true;
                case "all": scope = CdScope.All; return true;
                default: scope = CdScope.Self; return false;
            }
        }

        public static string ToWire(CdScope scope)
        {
            switch (scope)
            {
                case CdScope.Slot: return "slot";
                case CdScope.School: return "school";
                case CdScope.Tag: return "tag";
                case CdScope.All: return "all";
                case CdScope.Self:
                default: return "self";
            }
        }

        public static bool TryParseOp(string wire, out CdOp op)
        {
            switch (Norm(wire))
            {
                case "":
                case "set": op = CdOp.Set; return true;
                case "reset": op = CdOp.Reset; return true;
                case "add":
                case "shift": op = CdOp.Shift; return true;
                default: op = CdOp.Set; return false;
            }
        }

        public static string ToWire(CdOp op)
        {
            switch (op)
            {
                case CdOp.Reset: return "reset";
                case CdOp.Shift: return "add";
                case CdOp.Set:
                default: return "set";
            }
        }

        // --------------------------------------------------------------------------------------------
        // R2-D2b/H1：`cd_scope` / `cd_op` 的**线名单源**（此前只有 ToWire，没有 Names，于是 lint hint 与
        // 计划编译期报错各自手抄一份散文「合法值：self/slot/school/tag/all」——按 docs §5.4「lint 不持有
        // 词表副本」，散文即第二套表：将来词表扩容，文案静默漂移，玩家按提示写仍然报错）。
        //
        // 边界：这里**只增披露**。解析仍走既有 TryParseScope / TryParseOp（switch 一字未动），运行时行为零变化；
        // Names 与解析器由 xUnit 双向锁（<c>SkillVocabHintSingleSourceTests</c>）：
        //   · Names 每项必须能被 TryParse 吃下、且 ToWire 回得来同名 → 加进 Names 却漏改解析必红；
        //   · lint hint / 计划报错文案必须逐字等于 ScopeChoices / OpChoices → 有人再手抄散文必红。
        // --------------------------------------------------------------------------------------------

        /// <summary>
        /// `cd_scope` 线名单一真源（顺序与 <see cref="CdScope"/> 成员一一对应）。
        /// 只作披露/文案来源；解析真源仍是 <see cref="TryParseScope"/>。
        /// </summary>
        public static readonly IReadOnlyList<string> ScopeNames = new[]
        {
            "self", "slot", "school", "tag", "all"
        };

        /// <summary>
        /// `cd_scope` 兼容别名（线名之外的写法）：`group` = `tag`。
        /// 与 <see cref="TryParseScope"/> 的 `case "group"` 同源声明，增删必须两处同步（测试逐值锁）。
        /// </summary>
        public static readonly IReadOnlyList<string> ScopeAliasNames = new[] { "group" };

        /// <summary>
        /// `cd_op` 线名单一真源（顺序与 <see cref="CdOp"/> 成员一一对应）。
        /// 注意 <see cref="CdOp.Shift"/> 的**规范线名是 `add`**（<see cref="ToWire"/>），`shift` 是别名。
        /// </summary>
        public static readonly IReadOnlyList<string> OpNames = new[]
        {
            "set", "reset", "add"
        };

        /// <summary>`cd_op` 兼容别名：`shift` = `add`。</summary>
        public static readonly IReadOnlyList<string> OpAliasNames = new[] { "shift" };

        private static readonly string s_scopeChoices = BuildChoiceText(ScopeNames, ScopeAliasNames, ScopeCanonicalOf);
        private static readonly string s_opChoices = BuildChoiceText(OpNames, OpAliasNames, OpCanonicalOf);

        /// <summary>
        /// `cd_scope` 可填值文案（规范线名用 ` / ` 连接、别名以括注追加）——**lint hint 与计划报错唯一的
        /// 文案来源**。取值清单不在此复述：单源是 <see cref="ScopeNames"/> + <see cref="ScopeAliasNames"/>，
        /// 由 <see cref="BuildChoiceText"/> 派生（注释里再抄一份，词表扩容时会静默变假且没有锁抓得到）。
        /// </summary>
        public static string ScopeChoices { get { return s_scopeChoices; } }

        /// <summary>`cd_op` 可填值文案：同上，由 <see cref="OpNames"/> + <see cref="OpAliasNames"/> 派生。</summary>
        public static string OpChoices { get { return s_opChoices; } }

        /// <summary>别名 → 规范线名（走既有解析器 + ToWire，不另立第三张表；解析不出来就原样回显）。</summary>
        private static string ScopeCanonicalOf(string alias)
        {
            CdScope scope;
            return TryParseScope(alias, out scope) ? ToWire(scope) : alias;
        }

        /// <summary>别名 → 规范线名（同上）。</summary>
        private static string OpCanonicalOf(string alias)
        {
            CdOp op;
            return TryParseOp(alias, out op) ? ToWire(op) : alias;
        }

        /// <summary>线名清单文案：`a / b / c（规范 也可写 别名；…）`。</summary>
        private static string BuildChoiceText(IReadOnlyList<string> names, IReadOnlyList<string> aliases, Func<string, string> canonicalOf)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(" / ");
                sb.Append(names[i]);
            }
            for (int i = 0; i < aliases.Count; i++)
            {
                sb.Append(i == 0 ? "（" : "；");
                sb.Append(canonicalOf(aliases[i])).Append(" 也可写 ").Append(aliases[i]);
            }
            if (aliases.Count > 0) sb.Append("）");
            return sb.ToString();
        }

        /// <summary>作用域是否命中某个候选技能（纯判定；调用方负责把候选技的槽位/流派/冷却组喂进来）。</summary>
        public static bool ScopeMatches(CdScope scope, string scopeValue, int casterSlot, int candidateSlot, string candidateSchool, string candidateGroup)
        {
            switch (scope)
            {
                case CdScope.Self:
                    return candidateSlot == casterSlot;
                case CdScope.Slot:
                    int slot;
                    if (!int.TryParse(scopeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) return false;
                    return candidateSlot == slot;
                case CdScope.School:
                    return candidateSchool != null
                        && string.Equals(candidateSchool.Trim(), (scopeValue ?? "").Trim(), StringComparison.Ordinal);
                case CdScope.Tag:
                    return SharesGroup(scopeValue, candidateGroup);
                case CdScope.All:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 命中后该技的新 CD 秒数（返回值 &lt;0 表示「清掉冷却」）：
        /// Set ⇒ value；Reset ⇒ -1；Shift ⇒ 当前剩余 + value（夹到 ≥0）。
        /// </summary>
        public static float ApplyCdOp(CdOp op, float value, float currentRemaining)
        {
            switch (op)
            {
                case CdOp.Reset:
                    return -1f;
                case CdOp.Shift:
                {
                    float v = currentRemaining + value;
                    return v < 0f ? 0f : v;
                }
                case CdOp.Set:
                default:
                    return value < 0f ? 0f : value;
            }
        }

        private static string Norm(string s)
        {
            return s == null ? "" : s.Trim().ToLowerInvariant();
        }
    }

    // ============================================================================================
    // G42 同技多段（段数 / 段窗口 / 超时重置）纯规则：段推进不碰 Unity，进度由运行时按技保存在
    // <see cref="SkillSegmentRuntime"/> 里（跨端同步归 13 单）。
    // ============================================================================================


    // ============================================================================================
    // G39 施放前置门 + 空放分支纯规则：条件求值走「调用方喂进来的布尔判定结果」，
    // 本层只负责「条件集合 + 匹配模式 → 是否放行」，零 Unity 依赖。
    // ============================================================================================

    public static class SkillGateRules
    {

        /// <summary>
        /// 血量门判定（`params: op=lt/gt, pct`）：op 缺省 lt。pct 允许写 0..1 或 0..100（&gt;1 按百分比理解）。
        /// </summary>
        public static bool HpMatches(string op, float pct, float current, float max)
        {
            if (max <= 0f) return true;
            float ratio = current / max;
            float threshold = pct > 1f ? pct / 100f : pct;
            bool lt = op == null || op.Trim().Length == 0 || string.Equals(op.Trim(), "lt", StringComparison.OrdinalIgnoreCase);
            return lt ? ratio < threshold : ratio > threshold;
        }






        private static string Norm(string s)
        {
            return s == null ? "" : s.Trim().ToLowerInvariant();
        }

    }
}
