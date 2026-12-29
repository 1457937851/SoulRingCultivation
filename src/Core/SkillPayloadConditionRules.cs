using System;
using System.Collections.Generic;
using System.Text;

namespace DouluoDalu
{
    /// <summary>
    /// P2 波 · P2-5（目标状态条件）的**目标侧减益快照**：一次施放里对每个目标只读一次，随后所有效果块共用同一份。
    /// <para>
    /// 为什么是「快照」而不是每块现读（规格 §4.3-5 / T5）：同一发里若既有 <c>apply_debuff:slow</c> 又有
    /// 带 <c>condition{target_debuff}</c> 的块，现读会让本发自己刚挂上的减速把它自己的条件满足掉
    /// （顺序依赖的伪行为）。快照在**循环入口**取，条件判据全部对着快照做 ⇒ 本发内的施加顺序不影响判定。
    /// </para>
    /// <para>
    /// 字段口径（数值单位统一为**百分比**，与 <c>apply_debuff:value=</c> 同域）：
    /// <see cref="SlowPct"/> / <see cref="AttackSlowPct"/> = 本地组件或 SE 优先 → ZDO 兜底取大
    /// （键名单源 <c>EnemyDebuffSyncRules</c>，owner 写入；联机同步修复批 G-4/G-5）；
    /// <see cref="VulnerablePct"/> / <see cref="RootPct"/> / <see cref="ArmorBreakPct"/> = 转调
    /// <c>DdEnemyDebuffs.VulnerabilityOf / RootOf / ArmorBreakOf</c>（组件优先→ZDO 兜底，禁第二读点）；
    /// <see cref="Stunned"/> / <see cref="Staggered"/> / <see cref="Elite"/> = 转调
    /// <c>SkillModifierRuntime.CaptureTargetTags</c>（既有目标标签单源）。
    /// </para>
    /// <para>
    /// 纯数据 + 零 Unity 依赖，因此本文件进 xUnit（宿主读点在 <c>DdBuffs.DdEnemyDebuffs.Snapshot</c>，
    /// 那条只能端内验）。
    /// </para>
    /// </summary>
    public readonly struct TargetDebuffState
    {
        /// <summary>是否真的读到了目标（false = 目标为 null 或读取异常 ⇒ 一切判据恒不满足，**不**fail-open）。</summary>
        public readonly bool Known;

        /// <summary>原版减速幅度（%，0 = 未减速）。</summary>
        public readonly float SlowPct;
        /// <summary>仅攻速降低幅度（%，0 = 无；组件优先 → ZDO 兜底）。</summary>
        public readonly float AttackSlowPct;
        /// <summary>易伤幅度（%）。</summary>
        public readonly float VulnerablePct;
        /// <summary>束缚幅度（%）。</summary>
        public readonly float RootPct;
        /// <summary>破甲幅度（%）。</summary>
        public readonly float ArmorBreakPct;
        /// <summary>被 mod 硬控眩晕（<c>DdEnemyStun</c>；跨端读，组件优先 → ZDO 兜底）。</summary>
        public readonly bool Stunned;
        /// <summary>原版硬直（<c>Character.IsStaggering()</c>）。</summary>
        public readonly bool Staggered;
        /// <summary>精英（<c>DdMonsterInfo.Elite</c>）。</summary>
        public readonly bool Elite;

        public TargetDebuffState(
            bool known,
            float slowPct,
            float attackSlowPct,
            float vulnerablePct,
            float rootPct,
            float armorBreakPct,
            bool stunned,
            bool staggered,
            bool elite)
        {
            Known = known;
            SlowPct = slowPct;
            AttackSlowPct = attackSlowPct;
            VulnerablePct = vulnerablePct;
            RootPct = rootPct;
            ArmorBreakPct = armorBreakPct;
            Stunned = stunned;
            Staggered = staggered;
            Elite = elite;
        }

        /// <summary>读不到目标时的中性态（<see cref="Known"/> = false）。</summary>
        public static TargetDebuffState Unknown { get { return default(TargetDebuffState); } }

        /// <summary>是否处于减速中（语义别名，与 <see cref="SlowPct"/> 同源）。</summary>
        public bool Slow { get { return SlowPct > 0f; } }
        /// <summary>是否处于攻速降低中。</summary>
        public bool AttackSlow { get { return AttackSlowPct > 0f; } }
        /// <summary>是否处于易伤中。</summary>
        public bool Vulnerable { get { return VulnerablePct > 0f; } }
        /// <summary>是否处于束缚中。</summary>
        public bool Root { get { return RootPct > 0f; } }
        /// <summary>是否处于破甲中。</summary>
        public bool ArmorBreak { get { return ArmorBreakPct > 0f; } }
    }

    /// <summary>
    /// P2 波 · P2-5：效果块级条件的**唯一求值器**（纯函数，零 Unity）。
    /// <para>
    /// 判据形状（JSON）：<c>"condition":{"kind":"target_debuff","negate":false,"params":{"name":"slow","min":"30"}}</c>
    /// —— <c>name</c> 词表只有一份：<see cref="SkillDebuffVocabulary.Names"/>（禁第二套）；
    /// <c>min</c> 缺省 0 = 不判幅度（写 30 = 目标减速幅度须 ≥30%）。
    /// </para>
    /// <para>
    /// 求值口径的三条硬约定：
    /// ① <b>无条件 = 恒真</b>（<c>condition</c> 为 null / <c>{}</c>，515 条内置库今天全是这种，逐字节旧行为）；
    /// ② <b>不可求值 = 假</b>（别的 kind、参数坏、目标读不到）：宁可不动该目标，也不误放；
    /// ③ <b>negate 只翻转「已求值」的结果</b>：参数坏了即使 negate=true 也仍是假（防「写错了反而全放」）。
    /// </para>
    /// <para>
    /// 执行端**唯一**过滤点 = <c>SkillPayloadExecutor.FilterByCondition</c>，且只对
    /// <see cref="SkillDefConditionKind.TargetDebuff"/> 生效（<see cref="IsGated"/>）：其余 kind 今天仍是
    /// 零消费的死字段，保持旧行为（载荷照常执行），不因本片引入静默改行为。
    /// </para>
    /// </summary>
    public static class SkillPayloadConditionRules
    {
        /// <summary>参数键：目标减益线名（词表 <see cref="SkillDebuffVocabulary.Names"/>）。</summary>
        public const string NameKey = "name";
        /// <summary>参数键：幅度下限（百分比，缺省 0 = 不判幅度）。</summary>
        public const string MinKey = "min";

        // 本片**能读到目标态**的减益种类（单一放行表；词表仍是 SkillDebuffVocabulary.Names，
        // 这里只是「其中哪些今天有目标侧读点」）。
        // 未列入的两个（taunt / dot）今天没有目标侧读点：taunt 是 MonsterAI 侧目标注入（组件私有）、
        // dot 是账本 tick（无目标侧状态位）⇒ 条件写在它们上面恒不可满足，lint 出红
        // （SkillDefV3Lint.RPayloadConditionNameUnsupported），不静默放行。
        private static readonly SkillDebuffKind[] s_readableKinds =
        {
            SkillDebuffKind.Slow,
            SkillDebuffKind.AttackSlow,
            SkillDebuffKind.Vulnerable,
            SkillDebuffKind.Root,
            SkillDebuffKind.ArmorBreak,
            SkillDebuffKind.Stun
        };

        /// <summary>本片可读目标态的减益种类（与 <see cref="IsReadable"/> 同一张表）。</summary>
        public static IReadOnlyList<SkillDebuffKind> ReadableKinds { get { return s_readableKinds; } }

        /// <summary>可读减益的线名串（`slow/attack_slow/vuln/root/armor_break/stun`；lint 红字与编辑器提示共用）。</summary>
        public static string ReadableWireList
        {
            get
            {
                var sb = new StringBuilder();
                for (int i = 0; i < s_readableKinds.Length; i++)
                {
                    if (i > 0) sb.Append('/');
                    sb.Append(SkillDebuffVocabulary.ToWire(s_readableKinds[i]));
                }
                return sb.ToString();
            }
        }

        /// <summary>该减益种类今天有没有目标侧读点（false ⇒ 条件恒不可满足，lint 红）。</summary>
        public static bool IsReadable(SkillDebuffKind kind)
        {
            for (int i = 0; i < s_readableKinds.Length; i++)
            {
                if (s_readableKinds[i] == kind) return true;
            }
            return false;
        }

        /// <summary>
        /// 执行端唯一门谓词：这条条件今天参不参与「逐目标过滤」。
        /// 只有 <see cref="SkillDefConditionKind.TargetDebuff"/> 参与；其余 kind 保持「零消费死字段」的旧行为
        /// （载荷照常对全部目标执行），避免本片把作者手写的其它 kind 变成「静默不执行」。
        /// </summary>
        public static bool IsGated(SkillDefConditionV3 cond)
        {
            return cond != null && cond.Kind == SkillDefConditionKind.TargetDebuff;
        }

        /// <summary>
        /// 解析 <c>condition.params</c>：<c>name</c>（必填，词表 <see cref="SkillDebuffVocabulary.Names"/>）
        /// 与 <c>min</c>（可选，[0,100] 百分比）。失败时 <paramref name="error"/> 带完整词表，可直接进 lint 红字。
        /// </summary>
        public static bool TryParseParams(
            SkillDefConditionV3 cond,
            out SkillDebuffKind kind,
            out float minPct,
            out string error)
        {
            kind = SkillDebuffKind.Slow;
            minPct = 0f;
            error = null;

            if (cond == null)
            {
                error = "条件对象为空";
                return false;
            }

            string rawName = null;
            if (cond.Params != null) cond.Params.TryGetValue(NameKey, out rawName);
            if (string.IsNullOrEmpty(rawName) || rawName.Trim().Length == 0)
            {
                error = "缺少参数 name（目标减益名，合法值：" + SkillDebuffVocabulary.WireList + "）";
                return false;
            }

            if (!SkillDebuffVocabulary.TryParse(rawName, out kind))
            {
                error = "参数 name '" + rawName + "' 不在减益词表内（合法值：" + SkillDebuffVocabulary.WireList + "）";
                return false;
            }

            string rawMin = null;
            if (cond.Params != null) cond.Params.TryGetValue(MinKey, out rawMin);
            if (rawMin == null || rawMin.Trim().Length == 0)
            {
                minPct = 0f;   // 缺省 = 不判幅度
                return true;
            }

            float parsed;
            if (!SkillParamSyntax.TryParseNumber(rawMin, out parsed))
            {
                error = "参数 min '" + rawMin + "' 不是数字（幅度下限，百分比 0..100，可省略）";
                return false;
            }
            if (parsed < 0f || parsed > 100f)
            {
                error = "参数 min " + SkillParamSyntax.Fmt(parsed) + " 超出范围（百分比 0..100）";
                return false;
            }

            minPct = parsed;
            return true;
        }

        /// <summary>
        /// 唯一判定入口（<c>negate</c> 在此收口）。口径见类注释的三条硬约定。
        /// </summary>
        public static bool Matches(SkillDefConditionV3 cond, TargetDebuffState state)
        {
            if (cond == null) return true;                       // ① 无条件 = 恒真
            if (cond.Kind != SkillDefConditionKind.TargetDebuff) return false;   // ② 不可求值 = 假

            SkillDebuffKind kind;
            float minPct;
            string error;
            if (!TryParseParams(cond, out kind, out minPct, out error)) return false;   // ③ 参数坏 = 假（negate 也不翻）
            if (!IsReadable(kind)) return false;
            if (!state.Known) return false;

            bool matched;
            switch (kind)
            {
                case SkillDebuffKind.Slow:
                    matched = state.SlowPct > 0f && state.SlowPct >= minPct;
                    break;
                case SkillDebuffKind.AttackSlow:
                    matched = state.AttackSlowPct > 0f && state.AttackSlowPct >= minPct;
                    break;
                case SkillDebuffKind.Vulnerable:
                    matched = state.VulnerablePct > 0f && state.VulnerablePct >= minPct;
                    break;
                case SkillDebuffKind.Root:
                    matched = state.RootPct > 0f && state.RootPct >= minPct;
                    break;
                case SkillDebuffKind.ArmorBreak:
                    matched = state.ArmorBreakPct > 0f && state.ArmorBreakPct >= minPct;
                    break;
                case SkillDebuffKind.Stun:
                    // 二元态：min 不参与（眩晕没有「幅度」，写 min 当没写即可，不报错也不改判定）
                    matched = state.Stunned;
                    break;
                default:
                    return false;
            }

            return cond.Negate ? !matched : matched;
        }
    }
}
