using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 授予池切 v3 库 · 投影判据层（2026-12-08，本单新增）
    //
    // 背景：运行时授予池 `SkillSystem.Pool` 原由四表 CSV（`active_skill_defs.csv` /
    // `passive_skill_defs.csv`，id 无变体后缀如 `W01_A01`）装配；而运行时定义回查走 v3 内置库
    // （随包内置库，文件名唯一真源 = `CoreTableCatalog.BuiltinLibraryFiles`，1082 条，id 带变体后缀
    // 如 `W01_A01a`）。两边 id 不同族 ⇒
    // 池里取出的旧 id 在 v3 库里查不到 ⇒ `SkillDefinitionLookup.Find` 返回 null ⇒ 环系数
    // （`ArchetypeRules.RingYearCoefficient`）与精调（`TuneInvestmentRules`）纷纷 fail-open 成 ×1。
    //
    // 分工（本片刻意只做这一层判据，不动授予规则）：
    //   · 本类 = `SkillDefV3` → 池条目的**判据**（Type 列与 EffectId 列怎么算），纯函数、零副作用、
    //     零 IO、零静态可变状态、零 Unity 依赖 ⇒ 可被 xUnit 直接单测。
    //   · 宿主 `SkillSystem.ToSkillDef` = 11 个字段的**机械搬运**（含本类两处判据的结果），
    //     因为池条目类型 `SkillDef` 属宿主侧（`src/SkillSystem.cs`，不进纯核心）。
    //
    // 为什么 Type / EffectId 的判据要放这一层而不是写在宿主：宿主方法在 Unity 程序集里，xUnit
    // （tests 工程只引用 `src/Core`）拿不到 ⇒ 「映射对不对」只能靠源码文本锁。判据落到 Core 后
    // 就是**真实执行**验证，源码锁只负责守「字段有没有漏搬」。
    // ============================================================================================

    /// <summary>
    /// v3 内置定义 → 授予池条目的判据层（纯函数）。唯一消费点 = 宿主
    /// <c>SkillSystem.ToSkillDef</c>（禁在别处再写一份池投影判据）。
    /// </summary>
    public static class SkillGrantPoolProjection
    {
        /// <summary>
        /// 池条目 <c>EffectId</c> 的缺省值。**不另写 "damage" 字面量**：直接引用
        /// <see cref="SkillCatalog.FallbackEffectId"/>（旧链路的同一缺省），本类只做转调。
        /// </summary>
        public const string DefaultEffectId = SkillCatalog.FallbackEffectId;

        /// <summary>
        /// 池条目的 <c>Type</c> 列：v3 <see cref="SkillDefKind.Passive"/> → <see cref="SkillIdFormat.TypePassive"/>，
        /// 其余（含 <see cref="SkillDefKind.Active"/> 与脏枚举值）→ <see cref="SkillIdFormat.TypeActive"/>。
        /// <para>
        /// 为什么脏值兜成 active 而不是空串：池条目的 Type 参与授予期的「主动/被动」二分
        /// （<c>SkillGrantRules.BuildRandomCandidates</c> 的 wantType 过滤），空串会让该条在任何一路都选不中
        /// （静默消失 = 玩家侧「这个武魂少了一个技能」，无日志无提示）。兜成 active 至少还在主动面可见可查。
        /// 类型串单源仍只有 <see cref="SkillIdFormat"/> 一套常量（禁在此写字面量）。
        /// </para>
        /// </summary>
        public static string TypeOf(SkillDefV3 def)
        {
            if (def == null) return "";
            return def.Kind == SkillDefKind.Passive ? SkillIdFormat.TypePassive : SkillIdFormat.TypeActive;
        }

        /// <summary>
        /// 池条目的 <c>EffectId</c> 列（旧链路的展示标签，运行时派发不靠它选分支；消费点仅
        /// `dd_skills` / `dd: skill` 两处命令输出）。
        /// <para>推导顺序（单源，三档）：</para>
        /// <list type="number">
        /// <item><c>payloads[0]</c> 的 kind 线序列名（最常见；v3 一个技能可有多个载荷，首载荷即主效果）；</item>
        /// <item>无载荷但有 <c>empower.attack_payload</c> ⇒ 取它的 kind（赋能态的伤害全在该载荷上，
        /// 例如 `W01_A01a` 剑气斩 = 空 payloads + attack_payload=launch_projectile）；</item>
        /// <item>都没有 ⇒ <see cref="DefaultEffectId"/>（旧缺省，与 CSV 旧路径「无 damage/dot 记 support」
        /// 的语义差异止于展示标签，不影响任何玩法数值）。</item>
        /// </list>
        /// 空/缺省一律 fail-open 到 <see cref="DefaultEffectId"/>，绝不返回空串（旧链路的 ResolvedSkill
        /// 对空 EffectId 也会回落到同一缺省，这里提前对齐，避免池条目与解析结果两处不一致）。
        /// </summary>
        public static string EffectIdOf(SkillDefV3 def)
        {
            if (def == null) return DefaultEffectId;
            // ① 首个载荷（v3 载荷顺序 = 主→辅；只取 index 0，不做「找第一个有 kind 的」这类第二套判据）
            if (def.Payloads != null && def.Payloads.Count > 0)
            {
                string wire;
                if (TryPayloadKindWire(def.Payloads[0], out wire)) return wire;
            }
            // ② 赋能态的攻击载荷（delivery=empower 的技能把主效果挂在这里，payloads 常为空）
            if (def.Empower != null && def.Empower.AttackPayload != null)
            {
                string wire;
                if (TryPayloadKindWire(def.Empower.AttackPayload, out wire)) return wire;
            }
            // ③ 旧缺省
            return DefaultEffectId;
        }

        /// <summary>
        /// 载荷 kind → 线序列名（<see cref="SkillV2Enums.ToWire(SkillPayloadKind)"/> 的**带界守卫**转调）。
        /// <para>
        /// 为什么要守卫：那个 ToWire 对未登记枚举值 `throw ArgumentOutOfRangeException`。本类是装配期
        /// （<c>EnsureLoaded</c>）的代码，一次抛就会把整张授予池打空（外层 catch 只留一行 load failed），
        /// 代价远大于「这条 EffectId 退回缺省」。界 = <see cref="SkillV2Enums.PayloadKindNames"/> 的项数
        /// （枚举与线序名表同序同长，越界即脏值），越界不猜、直接判失败。
        /// 禁在本函数里另写一份 kind→wire 字符串表（那是第二套判据）。
        /// </para>
        /// </summary>
        private static bool TryPayloadKindWire(SkillDefPayloadV3 payload, out string wire)
        {
            wire = "";
            if (payload == null) return false;
            int raw = (int)payload.Kind;
            if (raw < 0 || raw >= SkillV2Enums.PayloadKindNames.Count) return false;
            wire = SkillV2Enums.ToWire(payload.Kind);
            return !string.IsNullOrEmpty(wire);
        }
    }
}
