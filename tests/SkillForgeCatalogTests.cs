using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 05a 片：魂技工坊纯核心层（目录筛选/搜索/选用复制/预览卡数据/卡片流/三档壳）xUnit 契约。
    /// </summary>
    public sealed class SkillForgeCatalogTests
    {
        private static SkillForgeWorkbench NewBench()
        {
            return SkillForgeWorkbench.FromArchetypes();
        }

        // ============================================================================================
        // 目录索引
        // ============================================================================================

        [Fact]
        public void Catalog_FromArchetypes_HasFourteenTemplates()
        {
            var wb = NewBench();
            Assert.Equal(14, wb.CountAll);
        }

        [Fact]
        public void Catalog_CategoryIndex_CountsSumToTotal()
        {
            var wb = NewBench();
            int sum = 0;
            for (int i = 0; i < SkillForgeCategoryLabels.All.Length; i++)
            {
                sum += wb.CountInCategory(SkillForgeCategoryLabels.All[i]);
            }
            Assert.Equal(wb.CountAll, sum);
        }

        [Fact]
        public void Catalog_ArchetypeOnly_NonZeroCategories_AreDeterministic()
        {
            var wb = NewBench();
            // 14 个原型种子只落 5 类；其余三类（范围/创造/被动）在 05a 骨架目录中计数为 0，
            // 八类索引按钮仍须全量呈现（基线 505 适配后由另存为/适配填充）。
            Assert.True(wb.CountInCategory(SkillTemplateCategory.Damage) > 0);
            Assert.True(wb.CountInCategory(SkillTemplateCategory.Buff) > 0);
            Assert.True(wb.CountInCategory(SkillTemplateCategory.Debuff) > 0);
            Assert.True(wb.CountInCategory(SkillTemplateCategory.Displacement) > 0);
            Assert.True(wb.CountInCategory(SkillTemplateCategory.Combo) > 0);
            Assert.Equal(0, wb.CountInCategory(SkillTemplateCategory.Area));
            Assert.Equal(0, wb.CountInCategory(SkillTemplateCategory.Creation));
            Assert.Equal(0, wb.CountInCategory(SkillTemplateCategory.Passive));
        }

        // ============================================================================================
        // 筛选 / 搜索
        // ============================================================================================

        [Fact]
        public void Query_FilterByCategory_OnlyReturnsThatCategory()
        {
            var wb = NewBench();
            foreach (var cat in SkillForgeCategoryLabels.All)
            {
                var list = wb.Query(cat, "");
                Assert.Equal(wb.CountInCategory(cat), list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    Assert.Equal(cat, list[i].Meta.Category);
                }
            }
        }

        [Fact]
        public void Query_AllCategory_ReturnsEveryTemplate()
        {
            var wb = NewBench();
            Assert.Equal(wb.CountAll, wb.Query(null, "").Count);
        }

        [Fact]
        public void Query_SearchByName_IsCaseSensitiveOrdinal()
        {
            var wb = NewBench();
            var hit = wb.Query(null, "武器陨石");
            Assert.Single(hit);
            Assert.Equal("TMPL_weapon_meteor", hit[0].Id);

            // 大小写敏感：中文无大小写，但英文 id 前缀须精确匹配
            Assert.Empty(wb.Query(null, "WEAPON_METEOR"));
        }

        [Fact]
        public void Query_SearchByTag_Matches()
        {
            var wb = NewBench();
            // 种子#14 连锁雷链 tag=雷/连锁
            var hits = wb.Query(null, "连锁");
            Assert.Contains(hits, t => t.Id == "TMPL_chain_lightning");
        }

        [Fact]
        public void Query_SearchByPreview_Matches()
        {
            var wb = NewBench();
            var hits = wb.Query(null, "眩晕前方单体");
            Assert.Contains(hits, t => t.Id == "TMPL_single_control");
        }

        [Fact]
        public void Query_CombinedCategoryAndText_Intersects()
        {
            var wb = NewBench();
            var hits = wb.Query(SkillTemplateCategory.Damage, "陨石");
            Assert.Single(hits);
            Assert.Equal(SkillTemplateCategory.Damage, hits[0].Meta.Category);
        }

        [Fact]
        public void SearchText_StatefulQuery_FiltersAndClears()
        {
            // C 搜索不过滤：OnSearchChanged 写 SearchText 后走 Query()（状态化路径）；输入即过滤、清空即回全量。
            var wb = NewBench();
            wb.SearchText = "武器陨石";
            var filtered = wb.Query();
            Assert.Single(filtered);
            Assert.Equal("TMPL_weapon_meteor", filtered[0].Id);

            wb.SearchText = "";
            Assert.Equal(wb.CountAll, wb.Query().Count);
        }

        // ============================================================================================
        // 选用复制
        // ============================================================================================

        [Fact]
        public void Select_CopiesDefinition_NotSharedReference()
        {
            var wb = NewBench();
            var def = wb.Select("TMPL_weapon_meteor");

            Assert.NotNull(def);
            Assert.Equal("TMPL_weapon_meteor", wb.SelectedId);
            Assert.True(wb.HasSelection);
            Assert.NotNull(wb.Selected);
            Assert.NotSame(wb.Selected.Definition, def); // 深拷贝，非同一引用
        }

        [Fact]
        public void Select_MutatingClone_DoesNotPolluteCatalog()
        {
            var wb = NewBench();
            var def = wb.Select("TMPL_single_nuke");
            def.Name = "被改过的名字";

            var pristine = wb.Selected.Definition;
            Assert.Equal("单体爆发", pristine.Name);
            Assert.Equal("被改过的名字", wb.EditorDefinition.Name);
        }

        [Fact]
        public void Select_UnknownId_ReturnsNull_AndKeepsSelection()
        {
            var wb = NewBench();
            wb.Select("TMPL_weapon_meteor");

            var none = wb.Select("TMPL_does_not_exist");
            Assert.Null(none);
            Assert.Equal("TMPL_weapon_meteor", wb.SelectedId);
        }

        [Fact]
        public void Select_DefinitionWithNaN_ReturnsNull_AndKeepsSelection()
        {
            // 定义含 NaN 浮点值时 SkillDefV3Json.Serialize 抛 ArgumentException（Fmt 拒绝 NaN/Inf），
            // Select 应捕获并按「克隆失败返 null」契约返回 null，且不改变当前选择。
            var nanTemplate = new SkillTemplate
            {
                Id = "TMPL_nan_probe",
                Definition = new SkillDefV3 { Weight = float.NaN },
                Meta = new SkillTemplateMeta(),
            };
            var wb = new SkillForgeWorkbench(new[] { nanTemplate });

            Assert.Null(wb.Select("TMPL_nan_probe"));
            Assert.False(wb.HasSelection);
            Assert.Equal("", wb.SelectedId);
            Assert.Null(wb.EditorDefinition);
        }

        // ============================================================================================
        // 已存自定义目录条目更新（再保存非跳过，更新定义非留旧）
        // ============================================================================================

        [Fact]
        public void UpdateCustomBySkillId_ReplacesAndDoesNotDuplicate()
        {
            var wb = NewBench();
            var def1 = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_A", Name = "旧", School = "强攻" };
            def1.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def1.Payloads[0].Params["scale"] = "1";
            var tpl1 = new SkillTemplate
            {
                Id = "TMPL_A",
                Definition = def1,
                Meta = new SkillTemplateMeta { School = "强攻", Preview = "旧预览", Budget = 1f, Category = SkillTemplateCategory.Damage },
                Source = SkillTemplateSource.SaveAs,
            };
            Assert.True(wb.AddTemplate(tpl1));

            var def2 = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_A", Name = "新", School = "强攻" };
            def2.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def2.Payloads[0].Params["scale"] = "2";
            var fresh = new SkillTemplate
            {
                Id = "TMPL_A_2",
                Definition = def2,
                Meta = new SkillTemplateMeta { School = "强攻", Preview = "新预览", Budget = 20f, Category = SkillTemplateCategory.Damage },
                Source = SkillTemplateSource.SaveAs,
            };

            Assert.True(wb.UpdateCustomBySkillId("CUST_A", fresh));
            Assert.Equal(15, wb.CountAll); // 14 原型 + 1 已存，更新非新增
            var hit = wb.Query(null, "新");
            Assert.Single(hit);
            Assert.Equal("TMPL_A", hit[0].Id); // Id 不变，不漂 _2 后缀
            Assert.Equal("新", hit[0].Definition.Name);
            Assert.Equal(20f, hit[0].Meta.Budget);
        }

        [Fact]
        public void UpdateCustomBySkillId_Unknown_ReturnsFalse()
        {
            var wb = NewBench();
            var fresh = new SkillTemplate { Id = "TMPL_X", Definition = new SkillDefV3 { SkillId = "CUST_X" } };
            Assert.False(wb.UpdateCustomBySkillId("CUST_X", fresh));
        }

        // ============================================================================================
        // 预览卡数据
        // ============================================================================================

        [Fact]
        public void PreviewCard_CarriesMetadata()
        {
            var wb = NewBench();
            var card = SkillForgeWorkbench.BuildPreview(wb.Selected ?? wb.Query(null, "武器陨石")[0]);

            Assert.Equal("TMPL_weapon_meteor", card.Id);
            Assert.Equal("武器陨石", card.Name);
            Assert.Equal(SkillTemplateCategory.Damage, card.Category);
            Assert.Equal("强攻", card.School);
            Assert.Equal(22f, card.Budget);
            // R4-b/C29：武器陨石改陨石形态（天降三柄巨武器），文案已随之改写
            Assert.Contains("砸落", card.Preview);
            Assert.Contains("齐射", card.Tags);
        }

        [Fact]
        public void PreviewCard_NullTemplate_ReturnsEmpty()
        {
            var card = SkillForgeWorkbench.BuildPreview(null);
            Assert.Equal("", card.Id);
            Assert.Equal("", card.Name);
        }

        // ============================================================================================
        // 卡片流（线性只读结构）
        // ============================================================================================

        [Fact]
        public void CardFlow_StartsWithCommonCard_ThenTargetingTriggerDelivery()
        {
            var wb = NewBench();
            var def = wb.Select("TMPL_single_nuke");
            var cards = SkillForgeWorkbench.BuildCardFlow(def);

            // 批 C P3a（单档化）：基础卡恒在**最左**（active/passive 都有），其后才是五层导航。
            Assert.Equal(SkillForgeCardKind.Common, cards[0].Kind);
            Assert.Equal(SkillForgeCardKind.Targeting, cards[1].Kind);
            Assert.Equal(SkillForgeCardKind.Trigger, cards[2].Kind);
            Assert.Equal(SkillForgeCardKind.Delivery, cards[3].Kind);
            Assert.Equal("敌方单体", cards[1].Title);   // Fix 6：标题中文化（原 enemy_front_single）
            Assert.Equal("按下立即", cards[2].Title);   // 触发层中文取 meta 枚举（instant）
            Assert.Equal("投射物", cards[3].Title);     // 片 5b-1：投送标题取 meta 中文名
        }

        [Fact]
        public void CardFlow_PassiveDef_StillHasCommonCardAtHead()
        {
            // 基础卡「主动被动都加」：被动技没有目标/投送/效果块卡，但 common/身份/演出照样要能改。
            var def = new SkillDefV3 { SkillId = "CUST_P", Name = "被动卡序", Kind = SkillDefKind.Passive };
            var cards = SkillForgeWorkbench.BuildCardFlow(def);
            Assert.NotEmpty(cards);
            Assert.Equal(SkillForgeCardKind.Common, cards[0].Kind);
            Assert.Equal(SkillForgeCardKind.Passive, cards[1].Kind);
        }

        [Fact]
        public void CardFlow_OnePayloadCardPerPayload()
        {
            var wb = NewBench();
            var def = wb.Select("TMPL_domain_execution"); // 两个 payload：apply_debuff + damage
            var cards = SkillForgeWorkbench.BuildCardFlow(def);

            int payloadCount = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Kind == SkillForgeCardKind.Payload) payloadCount++;
            }
            Assert.Equal(2, payloadCount);
        }

        [Fact]
        public void CardFlow_HandlerCard_OnlyWhenSpecialHandlerPresent()
        {
            var wb = NewBench();

            // R4-b/C29：武器陨石已改成陨石形态（无 special_handler）⇒ 取仍带钩子的模板做正例。
            // 模块组装化批 B5b：展示模板里原有钩子的三张（传送箭/位移冲刺/死志护印）挂的全是已硬退役的战斗值，
            // 那些钩子已从模板数据里摘除 ⇒ 正例改为「显式挂一个留存钩子」（卡片流判据本身与具体钩子无关）。
            var withHandlerDef = wb.Select("TMPL_dash_charge");
            withHandlerDef.SpecialHandler = SkillSpecialHandler.SpawnObstacle;
            var withHandler = SkillForgeWorkbench.BuildCardFlow(withHandlerDef);
            Assert.Contains(withHandler, c => c.Kind == SkillForgeCardKind.Handler);

            // 反例：陨石模板与单发爆发都没钩子
            Assert.DoesNotContain(SkillForgeWorkbench.BuildCardFlow(wb.Select("TMPL_weapon_meteor")),
                c => c.Kind == SkillForgeCardKind.Handler);

            var withoutHandler = SkillForgeWorkbench.BuildCardFlow(wb.Select("TMPL_single_nuke"));
            Assert.DoesNotContain(withoutHandler, c => c.Kind == SkillForgeCardKind.Handler);
        }

        [Fact]
        public void CardFlow_NeverEmitsPhaseCard_EvenWithHooks()
        {
            // 2026-12-08 清账：phase_hooks 零运行时消费（改了不生效）⇒ 相位卡从卡片流彻底摸除。
            // 存量相位值静默忽略（数据层不动），卡片流也不再因它多出一张死卡。
            var wb = NewBench();
            var def = wb.Select("TMPL_single_nuke");
            Assert.DoesNotContain(SkillForgeWorkbench.BuildCardFlow(def), c => c.Kind == SkillForgeCardKind.Phase);

            def.PhaseHooks.Add(new SkillDefPhaseHookV3 { Phase = "impact", Delay = 0.2f, TickInterval = 0.5f });
            Assert.Single(def.PhaseHooks); // 数据层：相位挂载自己还在
            Assert.DoesNotContain(SkillForgeWorkbench.BuildCardFlow(def), c => c.Kind == SkillForgeCardKind.Phase);

            // 存在标记两参形也走同一口径（不因阶段存在而复活相位卡）
            var presence = SkillForgeStagePresence.FromDef(def);
            Assert.DoesNotContain(SkillForgeWorkbench.BuildCardFlow(def, presence), c => c.Kind == SkillForgeCardKind.Phase);
            // 钩子卡/效果块卡不受影响（只撤相位，不误杀其他卡）
            Assert.Contains(SkillForgeWorkbench.BuildCardFlow(def), c => c.Kind == SkillForgeCardKind.Payload);
        }

        [Fact]
        public void CardFlow_NullDefinition_ReturnsEmpty()
        {
            Assert.Empty(SkillForgeWorkbench.BuildCardFlow(null));
        }

        // ============================================================================================
        // 三档披露壳 + 基础档预览
        // ============================================================================================

        // 批 C P3a（2026-12-11 单档化）：三档切换壳（CycleTier / SetTier / Tier 状态 / 档位标签）整段退役。
        // 退役批·R2b：连 vestigial 的档位类型（SkillForgeTier / SingleTier）也一并清尽，
        // 「切档」这件事在类型面都不再存在。
        [Fact]
        public void NoTierSwitchStateOnWorkbench_NorTierTypeInCore()
        {
            // 反向锁：workbench 上**不得**再出现档位状态（防有人把三档切换壳加回来）。
            Assert.Null(typeof(SkillForgeWorkbench).GetProperty("Tier"));
            Assert.Null(typeof(SkillForgeWorkbench).GetMethod("CycleTier"));
            Assert.Null(typeof(SkillForgeWorkbench).GetMethod("SetTier"));
            // 类型面：档位枚举与单档常量都不在了（vestigial 清尽的翻面锁，防复活）
            Assert.Null(typeof(SkillForgeFieldLayering).Assembly.GetType("DouluoDalu.SkillForgeTier"));
            Assert.Null(typeof(SkillForgeFieldLayering).GetField("SingleTier"));
            Assert.Null(typeof(SkillForgeFieldLayering).GetMethod("TierOf"));
            Assert.Null(typeof(SkillForgeFieldLayering).GetMethod("IsVisibleIn"));
            Assert.Null(typeof(SkillForgeFieldLayering).GetField("BasicFields"));
            Assert.Null(typeof(SkillForgeFieldLayering).GetField("ExpertFields"));
            Assert.Null(typeof(SkillForgeControl).GetField("Tier"));
        }

        [Fact]
        public void BasicKnobs_FiveKnobs_WithExpectedLabels()
        {
            var wb = NewBench();
            var knobs = SkillForgeWorkbench.BuildBasicKnobs(wb.Selected ?? wb.Query(null, "武器陨石")[0]);

            Assert.Equal(5, knobs.Count);
            Assert.Equal("模板", knobs[0].Label);
            Assert.Equal("大小", knobs[1].Label);
            Assert.Equal("伤害", knobs[2].Label);
            Assert.Equal("冷却", knobs[3].Label);
            Assert.Equal("目标", knobs[4].Label);
            Assert.Equal("enemy_circle_point", knobs[4].Value);
        }

        // ============================================================================================
        // C1 目录排序：从头设计 > 原型 > 成品基线 > 自定义
        // ============================================================================================

        [Fact]
        public void DisplayOrderKey_FromScratch_ThenModule_ThenArchetype_ThenBaseline_ThenSaveAs()
        {
            var scratch = new SkillTemplate { Id = SkillForgeWorkbench.FromScratchTemplateId, Source = SkillTemplateSource.Archetype };
            var module = new SkillTemplate { Id = SkillForgeModular.ModuleTargetingId, Source = SkillTemplateSource.Archetype };
            var arche = new SkillTemplate { Id = "TMPL_a", Source = SkillTemplateSource.Archetype };
            var baseline = new SkillTemplate { Id = "TMPL_b", Source = SkillTemplateSource.Baseline };
            var saveAs = new SkillTemplate { Id = "TMPL_c", Source = SkillTemplateSource.SaveAs };

            Assert.Equal(0, SkillForgeWorkbench.DisplayOrderKey(scratch));
            Assert.Equal(1, SkillForgeWorkbench.DisplayOrderKey(module));
            Assert.Equal(2, SkillForgeWorkbench.DisplayOrderKey(arche));
            Assert.Equal(3, SkillForgeWorkbench.DisplayOrderKey(baseline));
            Assert.Equal(4, SkillForgeWorkbench.DisplayOrderKey(saveAs));
        }

        [Fact]
        public void FromAllTemplates_FromScratchFirst_ArchetypesBeforeBaseline()
        {
            var baselineRow = new ActiveSkillRowV2
            {
                SkillId = "W01_1_1",
                WuhunId = "W01",
                Slot = 1,
                School = "强攻",
                NameBase = "基线测试技",
                DisplayDesc = "基线测试",
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
            };
            var wb = SkillForgeWorkbench.FromAllTemplates(new[] { baselineRow });
            var all = wb.Query(null, "");

            Assert.True(all.Count >= 16); // 1 从头设计 + 14 原型 + ≥1 基线
            Assert.Equal(SkillForgeWorkbench.FromScratchTemplateId, all[0].Id);

            int firstBaseline = -1;
            int lastArchetype = -1;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Source == SkillTemplateSource.Baseline && firstBaseline < 0) firstBaseline = i;
                if (all[i].Source == SkillTemplateSource.Archetype) lastArchetype = i;
            }
            Assert.True(firstBaseline > 0, "应存在成品基线模板");
            Assert.True(lastArchetype < firstBaseline, "原型/基础前置应排在成品基线前");
        }

        [Fact]
        public void Query_FromScratchVisible_UnderAnyCategoryFilter()
        {
            var baselineRow = new ActiveSkillRowV2
            {
                SkillId = "W01_1_1",
                WuhunId = "W01",
                Slot = 1,
                School = "强攻",
                NameBase = "基线测试技",
                DisplayDesc = "基线测试",
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
            };
            var wb = SkillForgeWorkbench.FromAllTemplates(new[] { baselineRow });

            // 从头设计 Category=Combo，但选「伤害」类别时仍置顶可见（类别豁免）
            var damageHits = wb.Query(SkillTemplateCategory.Damage, "");
            Assert.True(damageHits.Count > 0);
            Assert.Equal(SkillForgeWorkbench.FromScratchTemplateId, damageHits[0].Id);

            // 搜索不匹配从头设计时，不硬插（文本过滤仍生效）
            var searched = wb.Query(SkillTemplateCategory.Damage, "武器陨石");
            Assert.DoesNotContain(searched, t => t.Id == SkillForgeWorkbench.FromScratchTemplateId);
        }
    }
}
