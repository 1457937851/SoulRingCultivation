using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 C P1（2026-12-11）· 面板「死字段清理」锁面（spec-panel-single-tier-2026-12-11 R2 §5 / §10）。
    ///
    /// 本片口径：**只撤编辑面，不动数据**（撤编辑是代码；三载体 md5 不变，删除动作归退役批）。
    ///   · <c>inverse_target_scale</c>：撤编辑参数行 + 不进加行候选 + 不算「额外参数」；键仍留语法白名单（旧定义照样编译）。
    ///   · <c>template_ref</c> / <c>cost_item</c>：并入 UI 隐藏名单（数据层保留）。
    ///   · <c>def_version</c>：隐藏 + **写被动容器自动抬 2**（只抬不降），防「面板没入口改 ⇒ 写容器 ⇒ lint 红拦保存」死锁。
    ///   · <c>author</c>：改只读展示（服务器保存时自动署名，面板手改必被覆盖）。
    ///   · <c>counter_attack</c>：主动属性下拉摘除（值死，B6-c），词表/计价/黄码 <c>counter_attack_buff_retired</c> 全保留。
    ///   · <c>phase_hooks</c>：死代码编辑器连其失效探针载体一并删（见 SkillForgeHiddenFieldTests）。
    /// 🔴 LegacyNotice 禁区（审察 B4）：本批新代码不得回潮四个旧「去游戏外改文件」串，也不得把退役注记写成 UI 提示行。
    /// </summary>
    public sealed class PanelDeadFieldRetireTests
    {
        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                SkillId = "dd_custom_p1_probe",
                WuhunId = "W01",
                Name = "P1 死字段探针",
                Kind = SkillDefKind.Passive,
            };
        }

        // ============================================================================================
        // 一、def_version：隐藏 + 写被动容器自动抬 2（只抬不降）
        // ============================================================================================

        [Fact]
        public void DefVersion_AutoBump_OnPassiveContainerWrite()
        {
            var def = Def();
            Assert.Equal(1, def.DefVersion); // 裸定义缺省 1（meta Default 同值）

            // ① 整字典：passive_effects
            Assert.True(SkillForgeFieldAccess.SetValue(def, "passive_effects", "hp_regen=2"));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, def.DefVersion);

            // ② 只抬不降：已是 3 就不动；清空容器也不降
            def.DefVersion = 3;
            Assert.True(SkillForgeFieldAccess.SetValue(def, "passive_effects", "hp_regen=3"));
            Assert.Equal(3, def.DefVersion);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "passive_effects", ""));
            Assert.Equal(3, def.DefVersion);

            // ③ 整字典：passive_condition
            var condDef = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(condDef, "passive_condition", "radius=8"));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, condDef.DefVersion);

            // ④ scope_tag（归一后非空才算容器非空）
            var tagDef = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(tagDef, "scope_tag", PassiveScopeTags.AllTags[1]));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, tagDef.DefVersion);

            // ⑤ 子键写（paramKey 路径）——否则面板子行写完仍被 lint 红拦保存
            var childDef = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(childDef, "passive_effects", "2", "hp_regen"));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, childDef.DefVersion);

            // ⑥ 前缀子键路径（passive_effects.xxx / passive_condition.xxx）
            var prefixDef = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(prefixDef, "passive_effects.hp_regen", "2"));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, prefixDef.DefVersion);
            var prefixCondDef = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(prefixCondDef, "passive_condition.radius", "8"));
            Assert.Equal(PassiveDefParamRules.ContainerDefVersion, prefixCondDef.DefVersion);

            // ⑦ 非容器写一律不动版本
            var plain = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(plain, "cd", "5"));
            Assert.True(SkillForgeFieldAccess.SetValue(plain, "delivery_params.radius", "6"));
            Assert.Equal(1, plain.DefVersion);

            // ⑧ 静态助手幂等：空容器不抬、null 不抛
            var emptyDef = Def();
            PassiveDefParamRules.EnsureContainerDefVersion(emptyDef);
            Assert.Equal(1, emptyDef.DefVersion);
            PassiveDefParamRules.EnsureContainerDefVersion(null);

            // ⑨ 与写入侧校验同口径（写容器后 lint 红不再咬住：TryValidateDefVersion 同源常量）
            string error;
            Assert.True(PassiveDefParamRules.TryValidateDefVersion(def, out error), error);
        }

        [Fact]
        public void DefVersion_Hidden_ButAccessorAndSerializationIntact()
        {
            Assert.True(SkillForgeFieldLayering.IsHiddenInUi("def_version"));
            var controls = SkillForgeFieldControls.CollectTopLevel(Def(), null);
            for (int i = 0; i < controls.Count; i++)
            {
                Assert.NotEqual("def_version", controls[i].Field);
            }

            // 数据层（迁移/JSON 往返/lint 走访问器，隐藏只动渲染面）
            var def = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(def, "def_version", "2"));
            Assert.Equal("2", SkillForgeFieldAccess.GetValue(def, "def_version"));
            Assert.Contains("\"def_version\"", SkillDefV3Json.Serialize(def));
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("def_version", out meta));
        }

        // ============================================================================================
        // 二、author：改只读展示（不撤数据、不撤访问器）
        // ============================================================================================

        [Fact]
        public void Author_ReadOnlyDisplay_NoEditableRow()
        {
            Assert.True(SkillForgeFieldLayering.IsReadOnlyDisplay("author"));
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi("author")); // 只读 ≠ 隐藏：要能被看见
            Assert.Single(SkillForgeFieldLayering.ReadOnlyDisplayFields);
            Assert.False(SkillForgeFieldLayering.IsReadOnlyDisplay("cd"));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyDisplay(null));

            // 顶层列表不再给可编辑控件（author 改由面板只读展示行渲染）
            var controls = SkillForgeFieldControls.CollectTopLevel(Def(), null);
            for (int i = 0; i < controls.Count; i++)
            {
                Assert.NotEqual("author", controls[i].Field);
            }

            // 面板有只读展示行（真源 = def.Author）
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            Assert.Contains("AuthorReadOnlyRow", panel);
            // 且没有任何把 author 绑回可编辑控件的写路径
            Assert.DoesNotContain("SkillForgeFieldAccess.SetValue(def, \"author\"", panel);

            // 数据层：访问器仍可读写 + 服务器自动署名写入口仍在（改只读只动 UI）
            var def = Def();
            Assert.True(SkillForgeFieldAccess.SetValue(def, "author", "forge-bot"));
            Assert.Equal("forge-bot", SkillForgeFieldAccess.GetValue(def, "author"));
            Assert.Contains("def.Author = actorName", Src("src", "SkillRegistryWriteService.cs"));
        }

        // ============================================================================================
        // 三、inverse_target_scale：撤编辑面（数据 + 语法白名单留口）
        // ============================================================================================

        // ============================================================================================
        // 四、counter_attack：主动下拉摘除，黄码/词表/计价保留
        // ============================================================================================

        [Fact]
        public void CounterAttack_DropdownRetired_YellowCodeAndVocabularyKept()
        {
            Assert.True(ForgeFieldMetaTable.IsStatDropdownRetired("counter_attack"));
            Assert.False(ForgeFieldMetaTable.IsStatDropdownRetired("damage_pct"));
            Assert.False(ForgeFieldMetaTable.IsStatDropdownRetired(null));
            Assert.Single(ForgeFieldMetaTable.RetiredStatDropdownWires);

            // 下拉面：apply_buff.stat / stat2 都不再有它
            ForgeFieldMeta stat = Field("effect.apply_buff", "stat");
            ForgeFieldMeta stat2 = Field("effect.apply_buff", "stat2");
            Assert.DoesNotContain(stat.EnumValues, o => o.Wire == "counter_attack");
            Assert.DoesNotContain(stat2.EnumValues, o => o.Wire == "counter_attack");
            Assert.Equal(34, stat.EnumValues.Length);
            Assert.Equal(34, stat2.EnumValues.Length);

            // 词表面：仍合法、仍计价、仍在总表（摘的是下拉不是键）
            Assert.Contains(ForgeStatVocabulary.All, e => e.Wire == "counter_attack");
            Assert.Contains(ForgeStatVocabulary.ActiveOptions(), e => e.Wire == "counter_attack");
            Assert.False(string.IsNullOrEmpty(ForgeStatVocabulary.LabelOf("counter_attack")));

            // 黄码保留：旧库已写下的 apply_buff{stat=counter_attack} 照样编译 + 报黄说明「值已死」
            Assert.Equal("counter_attack_buff_retired", SkillDefV3Lint.YCounterAttackBuffRetired);
        }

        // ============================================================================================
        // 五、LegacyNotice 禁区负控（审察 B4：本批新代码不得回潮四串）
        // ============================================================================================

        [Fact]
        public void LegacyNotice_ForbiddenStrings_NotReintroduced()
        {
            string[] forbidden = { "HiddenFieldLegacyNotice", "HasLegacyValue", "DefinitionLibraryRelativePath", "在游戏外编辑定义库文件" };
            string[] files =
            {
                "SkillForgeFieldControls.cs", "SkillForgeEditing.cs", "PassiveDefParamRules.cs",
                "ForgePanelLayerNav.cs", "ForgeFieldMetaTable.cs"
            };
            for (int f = 0; f < files.Length; f++)
            {
                string code = SourceLockKit.StripComments(Src("src", "Core", files[f]));
                for (int i = 0; i < forbidden.Length; i++)
                {
                    Assert.DoesNotContain(forbidden[i], code);
                }
            }

            // 面板：退役/隐藏注记只能写在注释里，不得渲成提示行
            string panel = SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], panel);
            }
            Assert.DoesNotContain("LegacyNotice", panel);
            Assert.DoesNotContain("退役留口", panel); // 注记留 Core 文档层，不进 UI 文案
        }

        // ============================================================================================
        // 基础设施
        // ============================================================================================

        private static ForgeFieldMeta Field(string layer, string field)
        {
            List<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            throw new InvalidOperationException("meta 行不存在：" + layer + "/" + field);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }
    }
}
