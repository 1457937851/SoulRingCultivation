using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    /// <summary>
    /// 被动入池波 · S2：V3 被动定义 → <see cref="PassiveSkillRowV2"/> 的**唯一翻译层**
    /// （规格 passive-pool-spec §0.4「一条消费链铁律」/ §2.3 B）。
    ///
    /// 本类只做字段搬运 + `chance` 单位换算，**不做任何乘率算术**：
    /// 数值链仍然只有一条 —— <see cref="PassiveSkillRowV2"/> → <see cref="PassiveEngine"/>（34 槽 + 年份 ×
    /// 类型衰减 × 词缀衰减 × valueScale）→ <see cref="PassiveAggregateResult"/> → 宿主账本。
    /// 判据（效果键白名单 / 非数字 / 写 0 / 条件与 trigger 的组合 / 流派标签 18 词）**一条都不重写**：
    /// 全部复用 S1 的单源谓词 <see cref="PassiveDefParamRules"/>（它自己也只是折叠后喂既有的
    /// <see cref="SkillParamRules.TryParseEffects"/> / <see cref="SkillParamRules.TryParseCondition"/>）。
    ///
    /// 身份/条件骨架与效果型被动行共用 <see cref="PassiveRowShape.SynthesizeBase"/>（禁复制粘贴）：
    /// 两处只有「Effects 恒空 / 是否有条件容器」的差异，其余字段逐字节同源。
    /// </summary>
    public static class PassiveDefRows
    {
        /// <summary>
        /// 该定义是否带「可生效的效果载荷」（= 走本通道的唯一凭据）。
        /// 只认 `passive_effects` 非空：只有 `passive_condition` / `scope_tag` 的定义没有任何数值可落槽
        /// （`scope_tag` 修饰的三个槽位 `damage_pct`/`stagger_pct`/`knockback_pct` 本身也在 `passive_effects` 里），
        /// 收进来就是「占一个魂技位、什么都不发生」的静默死定义 ⇒ 入池门按「无效果」拒收（规格 §2.2 E3）。
        /// </summary>
        public static bool HasEffects(SkillDefV3 def)
        {
            return def != null && def.PassiveEffects != null && def.PassiveEffects.Count > 0;
        }

        /// <summary>
        /// 定义 → 被动行。失败返回 false + 人话原因（调用方 <see cref="SkillCustomGrantRegistry"/> 组进诊断，
        /// 禁静默丢弃）。失败面只有三类：不是被动 / 没有效果载荷 / 效果或条件值域不过（复用 S1 谓词）。
        /// </summary>
        public static bool TryBuild(SkillDefV3 def, out PassiveSkillRowV2 row, out string error)
        {
            row = null;
            error = null;
            if (def == null)
            {
                error = "定义对象为空";
                return false;
            }
            if (def.Kind != SkillDefKind.Passive)
            {
                error = "不是被动定义（kind=" + def.Kind + "）：主动技走 ActiveSkillRowV2 降型链路";
                return false;
            }
            if (!HasEffects(def))
            {
                error = "passive_effects 为空：没有可落 34 槽的数值，被动行建了也不会生效";
                return false;
            }

            string why;
            if (!PassiveDefParamRules.TryValidateEffects(def.PassiveEffects, out why))
            {
                error = "passive_effects 值域不过：" + (why ?? "");
                return false;
            }
            if (!PassiveDefParamRules.TryValidateCondition(def.PassiveTrigger, def.PassiveCondition, out why))
            {
                error = "passive_condition 值域不过：" + (why ?? "");
                return false;
            }

            // 骨架（身份 + mode/trigger + chance/icd + 条件容器）与壳行同源；壳行传 null 条件容器。
            PassiveSkillRowV2 built = PassiveRowShape.SynthesizeBase(
                def, PassiveRowShape.ChancePct(def.PassiveChance), def.PassiveCondition);
            if (built == null)
            {
                error = "被动行骨架生成失败";
                return false;
            }

            // 效果容器：键 Ordinal 升序折叠成 `k=v;k=v`（与 CSV `effects` 列同一线语法，确定性 ⇒ 同数据同 Raw）
            built.Effects = SkillDefV3ParamCodec.ToParamMap(def.PassiveEffects);
            // 流派标签：归一口径与 <see cref="PassiveEngine.EvaluateScopeModifier"/> 同一谓词（S1 已收紧到 18 词）
            built.ScopeTag = PassiveScopeTags.Normalize(def.ScopeTag);

            row = built;
            return true;
        }
    }
}
