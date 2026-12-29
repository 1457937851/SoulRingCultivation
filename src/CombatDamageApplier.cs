using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace DouluoDalu
{
    // 唯一魂技算伤器插件端适配器：保留 100% 主体伤害 + 20% 元素变异添头 + 原版异常状态
    public static class CombatDamageApplier
    {
        public static SkillDamageResult ComputeSkillDamage(SoulState soul, LearnedSkill skill, float skillCoeff = 1f, string primaryType = "damage")
        {
            return ComputeSkillDamage(soul, skill, null, skillCoeff, primaryType);
        }

        public static SkillDamageResult ComputeSkillDamage(SoulState soul, LearnedSkill skill, SkillPrimitivePlan plan, float skillCoeff = 1f, string primaryType = "damage")
        {
            return ComputeSkillDamage(soul, skill, plan, skillCoeff, primaryType);
        }

        public static SkillDamageResult ComputeSkillDamage(
            SoulState soul,
            LearnedSkill skill,
            SkillPrimitivePlan plan,
            float skillCoeff,
            string primaryType,
            int payloadIndex = -1)
        {
            if (soul == null) throw new ArgumentNullException("soul");
            if (skill == null && plan == null) throw new ArgumentNullException("skill");
            IReadOnlyList<PayloadPlan> planPayloads = plan != null ? plan.Payloads : null;

            var resolved = skill != null ? SkillSystem.Resolve(skill) : null;
            float dmgScale = plan != null ? plan.DmgScale : resolved.DmgScale;
            // 数值配置批 a2（spec §20 E1）：**dmg_scale 单点钳制**（覆盖 empower/受击/dot/投射物/召唤全形态——
            // 它们最终都走本算伤器）。钳的是 wire/plan 基础值，不钳 boost 倍率（E3）；内置极值 7.36 < 缺省 10 ⇒ 逐位不变。
            dmgScale = SkillGovernanceRuntimeClamp.DmgScale(dmgScale, SkillGovernanceRules.RuntimeLimits);
            float yearMult = skill != null ? SkillSystem.SkillYearMultiplier(soul, skill) : 1f;
            // 单 C2 精调（魂力投入）：环系数算完**再乘**一道投入伤害倍率（+0.5%/点）。
            // 未投入 / 被动 / 真身 ⇒ 恰好 1f（逐位旧行为）；乘法在唯一「技能来源倍率」入口上做，
            // 不另开乘区：下面组成切段（calc.MapPartsAndElement）与整份缩放（calc.Scale）都只吃本变量的派生值。
            yearMult *= TuneInvestmentRuntime.DamageMultiplier(soul, skill);
            string element = skill != null ? (skill.Element ?? "") : "";
            float elemBonusPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;

            var input = new SkillDamageInput
            {
                PlayerLevel = soul.Level,
                RingsAbsorbed = soul.RingsAbsorbed,
                DmgScale = dmgScale,
                YearMultiplier = yearMult,
                MasteryPct = soul.MasteryPct,
                ArchetypeMultiplier = ArchetypeRules.SkillDamageMultiplier(soul.SoulId, soul.SoulCategory),
                WuhunDmgMultiplier = 1f,
                SkillCoeff = skillCoeff,
                PrimaryDamageType = primaryType,
                // R3a2：`secondary_type` / `secondary_ratio` 键机制已删 ⇒ 不再喂复合伤害副类型；
                // SkillDamageInput 的 Secondary* 字段保留（SkillDamageCalculator 的多段算伤能力与
                // G10 composition 的「前两段镜像」共用，属共享面，不在本批删）。
                Element = element,
                ElementBonusPct = elemBonusPct
            };
            // G10：damage 效果块声明了 composition ⇒ 按组成切段；未声明 ⇒ 逐字节旧二分口径。
            // refine#4 P1-2：`payloadIndex` 由执行端传（自己的效果块下标）；未传（-1）= 技能级，
            // 多 damage 块配方不同时不猜（返回 null ⇒ 旧口径）。Executor 传下标那一行归收口片，见交付清单。
            SkillDamageComposition composition = SkillDamageCalculator.DamageCompositionOf(planPayloads, payloadIndex);
            var calc = composition != null
                ? SkillDamageCalculator.Calculate(input, composition)
                : SkillDamageCalculator.Calculate(input);
            var scopeMod = plan != null
                ? PassiveRuntime.EvaluateScopeModifier(soul, plan, skill, primaryType)
                : PassiveRuntime.EvaluateScopeModifier(soul, skill, resolved, primaryType);
            // M5-03 S6 审查中A：真身期怪物技伤害吃账本 DamagePct——改「来源级」（CastMonsterSkill 执行期间
            // 置来源标记 IsMonsterSkillCastActive），仅怪物技伤害消费乘区；进身前 DoT tick/反击/残留弹
            // （标记为 false）不再吃乘区。非怪物技来源恒 1，零行为变化。
            float trueBodyMonsterMult = TrueBodyInput.IsMonsterSkillCastActive
                ? TrueBodyRules.MonsterSkillDamageMultiplier(DdBuffs.Get(soul, StatusStat.DamagePct))
                : 1f;
            // 数值配置批 a2（spec §20 E4/E13）：**全局主倍率单点注入**——所有魂技伤害（含 Boss 怪物技）都吃，
            // 乘在「被动/真身 scope 乘区」之后、同一 Floor 守卫下（Floor 同口径：Mathf.Max(0.1f) 包住整个积）。
            // 漏口登记不吃：领域脉冲 / 反伤 incoming / ally_share·redirect / 原版 SE DoT / 处决致死额 HP×50 /
            // 控制台诊断（诊断已单点同喂，见 ConsoleCommands.DdSkillCalc）。引擎不计积分（只付设计强度）。
            float globalSkillMul = SkillGovernanceRuntimeClamp.MainSkillDamageMultiplier(SkillGovernanceRules.RuntimeLimits);
            float dmgMult = Mathf.Max(0.1f, scopeMod.DamageMult * trueBodyMonsterMult * globalSkillMul);

            // refine#6 P0-#1②：组成结果**逐段**吃被动乘区——每段按自己类型的标签重新评估 scope 修正。
            // 语义边界（据实）：
            //   · 段标签只含**本段伤害类型**（pickaxe→blunt 与 CollectTags 同一张映射表），
            //     所以「blunt 系被动」不会再按同一倍率加成到火段上；
            //   · 技能级元素亲和（skill.Element）仍进每一段的标签——整发技能带同一元素烙印，属正确语义；
            //   · 元素添头按技能级 scalar（归属不变）；无组成 ⇒ 走下面的旧整份 Scale，逐字节不变。
            // 热路径成本：按**去重后的段类型**评估（同一类型只算一次，≤10 次/效果块，原版 HitData 就 10 个伤害槽）；
            //   每次评估走 PassiveRuntime.EvaluateScopeModifier → 内部 BuildContext（玩家/真身态/时间），
            //   但被动条目集合本身有缓存，所以典型 2~3 段组成 = 2~3 次评估；单段组成 = 1 次。
            if (calc.HasParts && plan != null)
            {
                var arch = ArchetypeRules.Classify(soul.SoulId, soul.SoulCategory);
                string partElement = element;
                string rawSchool = !string.IsNullOrEmpty(plan.School)
                    ? plan.School
                    : (skill != null ? SkillSystem.Resolve(skill).School : "");
                string partSchool = SkillScopeTagRules.MapSchoolToScope(rawSchool);
                var multByType = new Dictionary<string, float>(StringComparer.Ordinal);
                Func<string, float> partMultiplier = type =>
                {
                    string key = type ?? "";
                    float cached;
                    if (multByType.TryGetValue(key, out cached)) return cached;
                    var partTags = SkillScopeTagRules.CollectTagsForDamageType(plan, partElement, key, arch);
                    var partMod = PassiveRuntime.EvaluateScopeModifier(soul, partSchool, partTags);
                    // 同上：组成段每段同样吃主倍率（乘一次，与整份 Scale 路径互斥，不会双乘）。
                    float mul = Mathf.Max(0.1f, partMod.DamageMult * trueBodyMonsterMult * globalSkillMul);
                    multByType[key] = mul;
                    return mul;
                };
                return calc.MapPartsAndElement(partMultiplier, dmgMult);
            }

            if (!Mathf.Approximately(dmgMult, 1f))
            {
                // 无组成：整份结果同一 scalar（旧路径，逐字节不变）
                return calc.Scale(dmgMult);
            }
            return calc;
        }

        public static void WriteDamage(HitData hit, SkillDamageResult dmg)
        {
            WriteDamage(hit, dmg, 1f);
        }

        /// <summary>
        /// G3：带衰减倍率的写入（中心满 / 边缘半）。<paramref name="falloff"/> == 1 ⇒ 与旧
        /// <see cref="WriteDamage(HitData, SkillDamageResult)"/> 逐字段一致（基线零变化）；
        /// 非 1 时先整体缩放再落 HitData（G10 的多段组成同样被缩放）。
        /// 调用点：执行端逐目标按需传因子（R3a2 起 `falloff` 键机制已删，载荷路径恒传 1f）。
        /// </summary>
        public static void WriteDamage(HitData hit, SkillDamageResult dmg, float falloff)
        {
            if (hit == null) return;
            float m = falloff;
            if (float.IsNaN(m) || m < 0f) m = 0f;
            if (!Mathf.Approximately(m, 1f)) dmg = dmg.Scale(m);

            if (dmg.HasParts)
            {
                for (int i = 0; i < dmg.Parts.Count; i++)
                {
                    WritePrimary(hit, dmg.Parts[i].Damage, dmg.Parts[i].Type);
                }
            }
            else
            {
                WritePrimary(hit, dmg.PrimaryDamage, dmg.PrimaryDamageType);
                if (dmg.SecondaryDamage > 0f && !string.IsNullOrEmpty(dmg.SecondaryDamageType))
                {
                    WritePrimary(hit, dmg.SecondaryDamage, dmg.SecondaryDamageType);
                }
            }
            if (dmg.ElementBonusDamage > 0f)
            {
                AddElemental(hit, dmg.ElementBonusDamage, dmg.ElementType);
            }
        }

        public static void WriteRawDamage(HitData hit, float primaryDamage, string primaryType, string elementAffix)
        {
            if (hit == null) return;
            string normPrimary = SkillDamageCalculator.NormalizePrimaryType(primaryType);
            string normElem = SkillDamageCalculator.NormalizeElementAffix(elementAffix);
            float elemBonusPct = DouluoPlugin.CfgElementBonusPct != null ? Mathf.Max(0f, DouluoPlugin.CfgElementBonusPct.Value) : 20f;
            float primary = Mathf.Max(0f, primaryDamage);
            WritePrimary(hit, primary, normPrimary);
            if (normElem.Length > 0 && elemBonusPct > 0f && primary > 0f)
            {
                AddElemental(hit, primary * (elemBonusPct / 100f), normElem);
            }
        }

        public static void ApplyElementStatus(Character target, string element)
        {
            if (target == null || target.IsDead()) return;
            string elem = SkillDamageCalculator.NormalizeElementAffix(element);
            if (elem.Length == 0 || ObjectDB.instance == null) return;

            try
            {
                string[] candidates;
                if (elem == "fire") candidates = new[] { "Burning", "SE_Burning" };
                else if (elem == "frost") candidates = new[] { "Frost", "SE_Frost" };
                else if (elem == "poison") candidates = new[] { "Poison", "SE_Poison" };
                else return; // lightning 无原版持久异常状态

                var seman = target.GetSEMan();
                if (seman == null) return;
                for (int i = 0; i < candidates.Length; i++)
                {
                    int hash = candidates[i].GetStableHashCode();
                    var se = ObjectDB.instance.GetStatusEffect(hash);
                    if (se != null)
                    {
                        seman.AddStatusEffect(hash, true);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[DamageApplier] ApplyElementStatus failed: " + e.Message);
            }
        }

        private static void WritePrimary(HitData hit, float amount, string type)
        {
            if (amount <= 0f) return;
            if (TryAddElementalDamage(hit, amount, type)) return;
            switch (type)
            {
                case "slash": hit.m_damage.m_slash += amount; break;
                case "blunt": hit.m_damage.m_blunt += amount; break;
                case "pierce": hit.m_damage.m_pierce += amount; break;
                case "chop": hit.m_damage.m_chop += amount; break;
                case "pickaxe": hit.m_damage.m_pickaxe += amount; break;
                case "spirit": hit.m_damage.m_spirit += amount; break;
                default: hit.m_damage.m_damage += amount; break;
            }
        }

        private static void AddElemental(HitData hit, float amount, string elem)
        {
            TryAddElementalDamage(hit, amount, elem);
        }

        private static bool TryAddElementalDamage(HitData hit, float amount, string elem)
        {
            if (amount <= 0f) return false;
            switch (elem)
            {
                case "fire": hit.m_damage.m_fire += amount; return true;
                case "frost": hit.m_damage.m_frost += amount; return true;
                case "lightning": hit.m_damage.m_lightning += amount; return true;
                case "poison": hit.m_damage.m_poison += amount; return true;
                default: return false;
            }
        }
    }
}
