using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // C 平衡批 C3 · 模板自检（spec-c-balance v2.1 §3.3.5，范围按 R-6 写死）
    //   + 紧跟小批①（2026-12-14）：判据换严·双必须红门（红 ⇔ NOT(cd>0 AND 有代价)）后同步复核。
    //
    // 自检范围 = 空白模板 1 张 + Archetype() 主动产出（原型 + 展示）——
    //   **明确排除**模块模板 3 张（SkillForgeModular.ModuleIds，SkillId="" 永不整存，只 ApplyModule 摘阶段字段）
    //   与被动模板 5 张（Kind=Passive，无 cd/cost 概念）。
    //
    // 判据 = 红码 SkillDefV3Lint.IsZeroCostNoPressure 的**否定**（Cd>0 且 有代价）
    //   —— 直接复用它（不另写一份谓词），防「种子注入谓词」与「lint 判据」静默分叉。
    //
    // 为何必须有这把锁：C3 的目的就是「新建技能出厂即带冷却与代价」；谁把工厂注入删掉/改坏，
    // 新建技能会重新变成白嫖件，而这条路径没有任何数据门禁能看见（模板不是 CSV 行）。
    // ============================================================================================
    public sealed class SkillZeroCostTemplateSelfCheckTests
    {
        private static List<SkillTemplate> ActiveTemplatesInScope()
        {
            var list = new List<SkillTemplate>();
            list.Add(SkillDefV3TemplateSeeds.BuildFromScratchTemplate());
            list.AddRange(SkillDefV3TemplateSeeds.BuildArchetypes());
            list.AddRange(SkillDefV3TemplateSeeds.BuildShowcaseTemplates());
            return list.FindAll(t =>
                t != null && t.Definition != null
                && t.Definition.Kind == SkillDefKind.Active
                && !SkillForgeModular.IsModuleTemplateId(t.Id));
        }

        [Fact]
        public void ActiveTemplates_NoneIsZeroCostNoPressure()
        {
            List<SkillTemplate> templates = ActiveTemplatesInScope();

            // 1 张空白模板 + 28 张主动 Archetype() 产出 ⇒ 29（Archetype() 共 33 处调用，其中 5 张
            // showcase_passive_* 的 configure 把 Kind 改成 Passive ⇒ 被自身 Kind 过滤排除；
            // 模块 3 张走 ModuleTemplate 工厂、按 ModuleIds 显式排除）。与 spec §3.3.5「排除模块 3 张 + 被动 5 张」对齐。
            Assert.Equal(29, templates.Count);

            var offenders = new List<string>();
            foreach (SkillTemplate t in templates)
            {
                SkillDefV3 def = t.Definition;
                // 严·双必须：cd>0 且 有代价（一次性 / 持续扣 / 物品），缺一即红
                bool both = def.Cd > 0f && SkillCostPressureRules.HasAnyCost(def);
                if (!both) offenders.Add(t.Id);
                Assert.False(SkillDefV3Lint.IsZeroCostNoPressure(def),
                    t.Id + " 命中零代价压力红码（种子注入失效或被绕过）");
            }
            Assert.True(offenders.Count == 0, "以下模板缺「冷却或有代价」：" + string.Join(", ", offenders));
        }

        [Fact]
        public void BlankTemplate_ShipsWithCooldownFiveAndSpiritTen()
        {
            SkillDefV3 def = SkillDefV3TemplateSeeds.BuildFromScratchTemplate().Definition;
            Assert.Equal(5f, def.Cd, 3);
            Assert.Equal(10f, def.CostSpirit, 3);
        }

        [Fact]
        public void ArchetypeFactory_InjectsDefaults_ButKeepsAuthorValues()
        {
            var all = new List<SkillTemplate>();
            all.AddRange(SkillDefV3TemplateSeeds.BuildArchetypes());
            all.AddRange(SkillDefV3TemplateSeeds.BuildShowcaseTemplates());

            // 工厂注入（紧跟小批①起 = 只补缺的那一半）：
            //   28 主动产出 = 24 张两样都缺 ⇒ 补成 5/10；2 张显式 Cd(8/6) ⇒ 只补魂力 10；
            //   1 张 item 成本（showcase_reagent_throw）⇒ 只补 Cd=5；1 张引导持续扣（showcase_drain_channel）⇒ 只补 Cd=5。
            int bothInjected = 0, cdOnlyInjected = 0, spiritOnlyInjected = 0, explicitCd = 0, reagent = 0, drainTpl = 0;
            foreach (SkillTemplate t in all)
            {
                SkillDefV3 def = t.Definition;
                if (def.Kind != SkillDefKind.Active) continue;
                bool hasCost = SkillCostPressureRules.HasAnyCost(def);
                if (def.Cd == 5f && def.CostSpirit == 10f && !SkillCostPressureRules.HasOngoingCost(def)) bothInjected++;
                if (def.Cd == 5f && def.CostSpirit == 0f && SkillCostPressureRules.HasCostItem(def)) cdOnlyInjected++;
                if (def.Cd == 5f && def.CostSpirit == 0f && SkillCostPressureRules.HasOngoingCost(def)) spiritOnlyInjected++;
                if (def.Cd == 8f || def.Cd == 6f)
                {
                    explicitCd++;
                    // 作者显式 Cd 原值保留；紧跟小批①起为满足双必须只补魂力 10（不再保持 0）
                    Assert.Equal(10f, def.CostSpirit, 3);
                    Assert.True(hasCost);
                }
                if (SkillCostPressureRules.HasCostItem(def))
                {
                    reagent++;
                    Assert.Equal(5f, def.Cd, 3);        // 只有物品成本 ⇒ 补 Cd=5（双必须）
                    Assert.Equal(0f, def.CostSpirit, 3); // 代价已有 ⇒ 不再加魂力
                }
                if (def.SpiritDrainPerSec > 0f)
                {
                    drainTpl++;
                    Assert.Equal(5f, def.Cd, 3);        // 只有持续扣 ⇒ 补 Cd=5
                    Assert.Equal(0f, def.CostSpirit, 3); // 代价已有 ⇒ 不再加魂力
                }
            }
            Assert.Equal(24, bothInjected);
            Assert.Equal(1, cdOnlyInjected);
            Assert.Equal(1, spiritOnlyInjected);
            Assert.Equal(2, explicitCd);
            Assert.Equal(1, reagent);
            Assert.Equal(1, drainTpl);
        }

        // ============================================================================================
        // 红码判据本身的行为锁（紧跟小批① · 严·双必须真值表）
        // ============================================================================================

        private static SkillDefV3 MinimalActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_ZERO_PROBE",
                WuhunId = "W01",
                School = "强攻",
                Name = "零代价探针"
            };
        }

        private static bool HasZeroCostRed(SkillDefV3 def)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave, "零代价主动技必须拦保存（红）");
            return report.Issues.Exists(i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
        }

        [Fact]
        public void ZeroCostActive_IsRed_AndEachCostClearsIt()
        {
            // ① 三资源全 0 + cd 0 ⇒ 红
            Assert.True(HasZeroCostRed(MinimalActive()));

            // ② 只给 cd、不给代价 ⇒ **仍红**（严·双必须：0 耗 10s CD 白嫖）
            SkillDefV3 cdOnly = MinimalActive();
            cdOnly.Cd = 10f;
            Assert.True(HasZeroCostRed(cdOnly));

            // ③ 只给代价、不给 cd ⇒ **仍红**（紧跟小批①补堵的洞：10 魂力 0 CD 低耗速射）
            SkillDefV3 costOnly = MinimalActive();
            costOnly.CostSpirit = 10f;
            Assert.True(HasZeroCostRed(costOnly));

            // ④ cd + 任一代价 ⇒ 放行（魂力 / 体力 / 血 / 物品 / 持续扣）
            foreach (string kind in new[] { "spirit", "stamina", "hp", "item", "drain" })
            {
                SkillDefV3 ok = MinimalActive();
                ok.Cd = 5f;
                if (kind == "spirit") ok.CostSpirit = 10f;
                else if (kind == "stamina") ok.CostStamina = 1f;
                else if (kind == "hp") ok.CostHp = 1f;
                else if (kind == "item") ok.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 1 };
                else ok.DeliveryParams["drain_hp_pct"] = "5";
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues, i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
            }

            // ⑤ 半截 cost_item（只有 prefab 没数量 / 只有数量没 prefab）⇒ 不算代价 ⇒ 红（即使有 cd）
            SkillDefV3 halfItem = MinimalActive();
            halfItem.Cd = 5f;
            halfItem.CostItem = new SkillDefCostItemV3 { Prefab = "Wood", Count = 0 };
            Assert.True(HasZeroCostRed(halfItem));
            SkillDefV3 countOnly = MinimalActive();
            countOnly.Cd = 5f;
            countOnly.CostItem = new SkillDefCostItemV3 { Prefab = "", Count = 3 };
            Assert.True(HasZeroCostRed(countOnly));

            // ⑥ 开关技不豁免（尘拍：ON 路径照样过冷却门与扣费）
            SkillDefV3 toggle = MinimalActive();
            toggle.Toggle = new SkillDefToggleV3 { MinOnSeconds = 1f };
            Assert.True(HasZeroCostRed(toggle));

            // ⑦ 被动无 cd/cost 概念 ⇒ 不报
            var passive = new SkillDefV3 { Kind = SkillDefKind.Passive, SkillId = "W04_P06a", WuhunId = "W04", School = "强攻", Name = "反击强化" };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(passive).Issues, i => i.Code == SkillDefV3Lint.RZeroCostNoPressure);
        }
    }
}
