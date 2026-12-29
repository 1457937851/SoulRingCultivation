using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 片 4b（2026-12-08）：值域「零官方范例」标注（纯核心层，零 Unity）。
    //
    // 要解决的问题：有些枚举取值 schema 认、运行时会走，但**内置 1082 条里一条范例都没有**。
    // 作者在下拉里看到它，会以为「这是常规选项」，配出来发现没人见过实际效果、也没法对照调参。
    //
    // 三条实现红线（规格 §8 P0-5）：
    //   ① **只挂下拉渲染层**：本谓词只在「展开的选项列表」里追加后缀；**闭框值绝不带后缀**
    //      （SkillForgeDropdownText.ClosedBoxValue 有透传锁，且闭框值还被卡片标题消费）。
    //   ② **禁改** SkillForgeFieldLabels.EnumValue / ParamKey 等 Core 标签函数——它们被源码字面锁钉死
    //      （PassiveTriggerEventIcdTests / SkillEntityParamsTests），改了会同时把后缀泄进卡片标题与自动描述。
    //   ③ 不改值域定义（RangeSpec.Allowed / 运行时枚举一字不动）：这只是显示层的一句实话。
    // 唯一消费漏斗：SkillForgePanel.OpenEnumDropdown 的可选 context 参数（默认 null ⇒ 其余调用点零改动）。
    // ============================================================================================

    /// <summary>「（内置库无范例，看展示模板）」后缀与逐字段零范例集合（单一真源，UI 只读）。</summary>
    public static class SkillForgeZeroExampleRules
    {
        /// <summary>
        /// 后缀文案（UI 诚实度批 2026-12-08）。
        /// <para><b>为何改口径</b>：旧文案「（无官方范例）」在玩家面上已部分过时——展示模板已扩到 33 条，
        /// 其中 11 对（enemy_cone/chain_jump/swing_launch/on_kill/on_block/on_dodge/scope_tag=projectile、
        /// scope_tag=channel/summon/teleport_targets/death_ward_seal）已有工坊范例。但**内置 1082 条里确实零范例**，
        /// 所以判据与 13 对登记全部保留（R4a 摘 multi_hit 一对），只把后缀改成不再误导的说法，并指路展示模板。</para>
        /// <para>宽度：选项控件宽 232px @ 11 号字，最长选项（名字 4 字 + 后缀 14 字 ≈ 198px）放得下；
        /// 即算略超也只走选项控件自身的 Ellipsis，不新增换行、不改布局。</para>
        /// </summary>
        public const string Suffix = "（内置库无范例，看展示模板）";

        // 上下文键（= 面板传进 OpenEnumDropdown 的 context；顶层 Select 直接传 row.Control.Field）
        public const string SpecialHandlerField = "special_handler";
        public const string PayloadKindField = "payload_kind";
        public const string TriggerField = "trigger";
        public const string TargetingField = "targeting";
        public const string DeliveryField = "delivery";
        public const string ScopeTagField = "scope_tag";
        public const string PassiveEffectsField = "passive_effects";

        /// <summary>七张零范例字段表（顺序 = 规格 §4.3 表序，测试按数锁）。</summary>
        public static readonly IReadOnlyList<string> AllFields = new[]
        {
            SpecialHandlerField, PayloadKindField, TriggerField, TargetingField,
            DeliveryField, ScopeTagField, PassiveEffectsField
        };

        /// <summary>
        /// 该字段的这个取值是否「无官方范例」。field 为 null/空 ⇒ 一律 false（未指定上下文不加标注）。
        /// 说明：<c>passive_effects</c> 在面板是 k=v 文本行（没有下拉），此处的登记是**表完整性**——
        /// 一旦日后给它做下拉，同一个谓词自动生效；可见的等价提示由警告 #5（attack_pct 别名）承担。
        /// </summary>
        public static bool IsZeroExample(string field, string wire)
        {
            if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(wire)) return false;
            switch (field)
            {
                case SpecialHandlerField:
                    return wire == "death_ward_seal";
                case PayloadKindField:
                    return wire == "summon" || wire == "teleport_targets";
                case TriggerField:
                    return wire == "on_kill" || wire == "on_block" || wire == "on_dodge";
                case TargetingField:
                    return wire == "enemy_cone" || wire == "none";
                case DeliveryField:
                    return wire == "chain_jump" || wire == "swing_launch";
                case ScopeTagField:
                    return wire == "projectile" || wire == "channel";
                case PassiveEffectsField:
                    return wire == "attack_pct";
                default:
                    return false;
            }
        }

        /// <summary>
        /// 选项显示文本：零范例 ⇒ 追加 <see cref="Suffix"/>，否则原样返回。
        /// 只在**展开列表**里用；闭框值走 SkillForgeDropdownText.ClosedBoxValue(toLabel(wire))，不带后缀。
        /// </summary>
        public static string OptionLabel(string label, string field, string wire)
        {
            return IsZeroExample(field, wire) ? (label ?? "") + Suffix : label;
        }
    }
}
