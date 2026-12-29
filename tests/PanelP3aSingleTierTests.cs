using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 批 C P3a（2026-12-11 面板单档化）结构锁。
    //
    // 本片把「面板结构」重新装配了一遍，最怕的不是编译错，而是**参数面静默消失**与**同一 wire 两个入口**：
    //   ① 75 个顶层键必须每个都有且只有一个家（SkillForgeFieldHomes 单源，A2 无孤儿）；
    //   ② 基础卡恒在卡片流最左，且 ParamGroupOf(Common) 有独立分派组（禁复用 None）；
    //   ③ 根层区段（A1）必须搬进基础卡体内——旧位置在卡片 switch 各 case early-return 之后，
    //      只要选中任何卡就永远走不到（四键曾经彻底不可编辑）；
    //   ④ 身份/演出折叠组承接撤顶层后的根层键，且组内不再重复渲 author（常驻只读行已有一份）；
    //   ⑤ type 只剩一个入口（基础卡 common.type 下拉），顶部主动/被动页签与 forge.split 族一并退役；
    //   ⑥ dmg_scale 三态：空/1 收起、0 只读墓碑、>1 可改（316 条 v4 技能是 0，摆成旋钮一拉就归零）。
    // ============================================================================================
    public sealed class PanelP3aSingleTierTests
    {
        // ---------------- ① 字段归属：75 键无孤儿、无重家 ----------------

        [Fact]
        public void Homes_EveryTopLevelFieldHasExactlyOneHome()
        {
            List<string> orphans = SkillForgeFieldHomes.UnassignedOf(SkillDefFieldMetaTable.TopLevelFieldNames);
            Assert.Empty(orphans);

            // 家唯一：同一键不得同时出现在两张渲染面的名单里（否则同屏两个入口写同一 wire）
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            var renderLists = new[]
            {
                SkillForgeFieldHomes.CommonCard,
                SkillForgeFieldHomes.RootSection,
                SkillForgeFieldHomes.Identity,
                SkillForgeFieldHomes.Presentation,
                SkillForgeFieldHomes.TopLevelEditors,
                SkillForgeFieldHomes.HiddenOrRetired,
            };
            foreach (IReadOnlyList<string> list in renderLists)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Assert.False(seen.ContainsKey(list[i]), "字段有两处家：" + list[i]);
                    seen[list[i]] = list[i];
                }
            }
        }

        [Fact]
        public void Homes_IdentityAndPresentationCoverRetiredTopLevelKeys()
        {
            // A2 阻塞的静态判据：身份/演出组必须承接「撤顶层后会没家」的那批键（逐键点名，禁只核个数）
            string[] identityNeeded =
            {
                "name", "school", "display_desc", "desc_auto", "acquire_mode", "min_ring", "fixed_ring",
                "min_year", "weight", "variant_group", "random_variant", "shared_for", "weapon_filter", "scope_tag"
            };
            for (int i = 0; i < identityNeeded.Length; i++)
                Assert.Equal(SkillForgeFieldHome.IdentityGroup, SkillForgeFieldHomes.HomeOf(identityNeeded[i]));

            string[] presentationNeeded = { "anim_spec", "sound_key", "vfx_color", "vfx_preset", "vfx_scale", "volume", "pitch" };
            for (int i = 0; i < presentationNeeded.Length; i++)
                Assert.Equal(SkillForgeFieldHome.PresentationGroup, SkillForgeFieldHomes.HomeOf(presentationNeeded[i]));

            // 常驻行 / 根层区段 / 隐藏三类的归属也逐类钉死
            Assert.Equal(SkillForgeFieldHome.ConstantRow, SkillForgeFieldHomes.HomeOf("wuhun_id"));
            Assert.Equal(SkillForgeFieldHome.RootSection, SkillForgeFieldHomes.HomeOf("slot"));
            Assert.Equal(SkillForgeFieldHome.RootSection, SkillForgeFieldHomes.HomeOf("over_absorb_year"));
            Assert.Equal(SkillForgeFieldHome.HiddenRetired, SkillForgeFieldHomes.HomeOf("cost_item"));
            Assert.Equal(SkillForgeFieldHome.HiddenRetired, SkillForgeFieldHomes.HomeOf("phase_hooks"));
        }

        [Fact]
        public void Homes_RootSectionListIsSingleSourceWithLayeringList()
        {
            // 根层四键两处名单必须逐字一致（SkillForgeFieldLayering.RootSectionFields 是渲染闸的真源）
            var a = SkillForgeFieldHomes.RootSection;
            var b = SkillForgeFieldLayering.RootSectionFields;
            Assert.Equal(b.Count, a.Count);
            for (int i = 0; i < b.Count; i++)
            {
                Assert.Contains(a[i], b);
                Assert.True(SkillForgeFieldLayering.IsHandledByRootSection(a[i]));
            }
        }

        // ---------------- ② 基础卡：最左 + 独立分派组 ----------------

        [Fact]
        public void CommonCard_IsHeadOfFlow_ForActiveAndPassive()
        {
            var active = new SkillDefV3 { SkillId = "CUST_A", Name = "主动测" };
            var passive = new SkillDefV3 { SkillId = "CUST_P", Name = "被动测", Kind = SkillDefKind.Passive };

            List<SkillForgeCardNode> a = SkillForgeWorkbench.BuildCardFlow(active);
            List<SkillForgeCardNode> p = SkillForgeWorkbench.BuildCardFlow(passive);
            Assert.NotEmpty(a);
            Assert.NotEmpty(p);
            Assert.Equal(SkillForgeCardKind.Common, a[0].Kind);
            Assert.Equal(SkillForgeCardKind.Common, p[0].Kind);
            // 只追加不改号：Common=7，Phase 死槽仍是 4
            Assert.Equal(7, (int)SkillForgeCardKind.Common);
            Assert.Equal(4, (int)SkillForgeCardKind.Phase);
        }

        [Fact]
        public void ParamGroupOf_CommonIsOwnGroup_NotNone()
        {
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.CommonLayer,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Common));
            // 禁复用 None（None = 「未选卡 → 顶层字段列表」，P3c 之前仍活着）
            Assert.NotEqual(SkillForgeEditing.SkillForgeParamGroup.None,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Common));
            Assert.Equal(SkillForgeEditing.SkillForgeParamGroup.PassiveLayer,
                SkillForgeEditing.ParamGroupOf(SkillForgeCardKind.Passive));
        }

        // ---------------- ③ 根层区段搬家（A1） ----------------

        [Fact]
        public void RootSection_SectionRendersOnlyInsideCommonCard_Body()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            // 调用点恰一处，且落在基础卡渲染器体内
            Assert.Equal(1, CountOf(panel, "BuildRootYearBoostSection(content, def);"));
            int rendererAt = panel.IndexOf("private static void BuildCommonCardEditor(", StringComparison.Ordinal);
            int callAt = panel.IndexOf("BuildRootYearBoostSection(content, def);", StringComparison.Ordinal);
            Assert.True(rendererAt >= 0 && callAt > rendererAt && callAt - rendererAt < 2000,
                "根层区段调用不在基础卡渲染器体内");
            // 旧的「卡片 early-return 之后」独立调用与档位闸必须消失（A1 的两个病灶）
            Assert.DoesNotContain("s_workbench.Tier", panel);
            // 退役批·R2b 翻面：档位类型已从 Core 删除 ⇒ 面板源码里连类型名都不该出现
            Assert.DoesNotContain("SkillForgeTier", panel);
            // 四键的可编辑控件仍全部走元数据渲染器（禁面板直写 wire 的第二条路径）
            Assert.Contains("BuildRefreshableRootMetaRow(content, def, \"over_absorb_year\")", panel);
            Assert.Contains("BuildRefreshableRootMetaRow(content, def, \"boost_kind\")", panel);
            Assert.Contains("BuildRefreshableRootMetaRow(content, def, \"boost_points\")", panel);
            Assert.Contains("def.Slot = SkillForgeDesignYearRules.ClampSlot(", panel);
        }

        [Fact]
        public void RootSection_NotDuplicatedByCommonMetaEditor()
        {
            // 同一张基础卡里，common meta 行必须跳过根层区段接管的四键（否则 slot/设计年份/加成项各有两个入口）
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("if (SkillForgeFieldLayering.IsHandledByRootSection(fields[i].Field)) continue;", panel);
        }

        // ---------------- ④ 身份 / 演出折叠组 ----------------

        [Fact]
        public void Groups_RenderedFromSingleSource_AndAuthorNotDuplicated()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            // 组渲染读 Core 名单单源（禁面板另抄一份键表）
            Assert.Contains("SkillForgeFieldHomes.Identity", panel);
            Assert.Contains("SkillForgeFieldHomes.Presentation", panel);
            // author 已有常驻只读行（P1），组内必须跳过（同屏两行「署名」= 玩家以为其中一个是编辑器）
            Assert.Contains("if (string.Equals(field, \"author\", StringComparison.Ordinal)) continue;", panel);
            // skill_id 只读（防撞基线形态的机械键，不给输入框）
            Assert.Contains("技能 id（只读）", panel);
        }

        // ---------------- ⑤ type 单入口 ----------------

        [Fact]
        public void Type_SingleEntry_TopTabsAndSplitFamilyRetired()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.DoesNotContain("TypeSplitBtn", panel);
            Assert.DoesNotContain("OnKindSplitClicked", panel);
            // 基础卡渲 common 层（type 下拉在其中），且写 type 后要复位卡片选中（卡集合随 type 变）
            Assert.Contains("BuildMetaLayerEditor(content, def, ForgeFieldMetaTable.LayerCommon)", panel);
            // 批 C P3c（翻面）：撤回「写 type 后退回无卡态」——撤顶层后**没有无卡态**，退回点一律是基础卡。
            Assert.DoesNotContain("s_selectedCard = null;", panel);
            Assert.Contains("s_selectedCard = SkillForgeCardKind.Common;", panel);
            // uiprobe 侧：tier/split 双族已从目录退役
            string catalog = Src("src", "Core", "UiProbeCatalog.cs");
            Assert.DoesNotContain("\"forge.tier{i}\"", catalog);
            Assert.DoesNotContain("\"forge.split{i}\"", catalog);
        }

        // ---------------- ⑥ dmg_scale 三态 ----------------

        [Fact]
        public void DmgScale_ThreeStates_PanelHostAndReadOnlyTombstone()
        {
            // 口径层（单源）
            Assert.True(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", ""));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", ""));
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "0"));
            Assert.True(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "0"));
            Assert.True(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "0.0"));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "2.24"));
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "2.24"));
            // 非成员不受影响（口径只对 dmg_scale 生效）
            Assert.False(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("cd", "0"));

            // 面板宿主：基础卡里有三态宿主 + 只读墓碑行（不给输入框）
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("BuildCommonDmgScaleRow(content, def);", panel);
            Assert.Contains("根层倍率", panel);
            Assert.Contains("已停用（伤害在效果块内）", panel);
        }

        [Fact]
        public void DmgScale_ZeroMeansRetired_RealDataSaysSo()
        {
            // 数据面证据锁：v4 库 316 条 = 0（171×"0.0" + 145×"0"）、9 条 >1、253 条 = 1、504 条为被动无此键。
            // 这里只锁「0 确实大量存在」这个前提——若数据批把 0 全部清理，本锁会红，提醒同步删掉三态第二态。
            string json = Src("data", "skill_baseline_v4.json");
            Assert.Equal(171, CountOf(json, "\"dmg_scale\":0.0"));   // 序列化形：数字直写，无引号
            Assert.Equal(145, CountOf(json, "\"dmg_scale\":0,"));
            Assert.Equal(253, CountOf(json, "\"dmg_scale\":1,"));
            Assert.Equal(578, CountOf(json, "\"dmg_scale\":"));       // 578 主动行带此键；504 被动不带（无根层倍率）
        }

        // ---------------- type 过滤（P2 并入） ----------------

        [Fact]
        public void KindFilter_SingleSource_ListsAreDisjoint()
        {
            var passiveHidden = SkillForgeFieldLayering.PassiveHiddenTopLevel;
            var activeHidden = SkillForgeFieldLayering.ActiveHiddenTopLevel;
            // 两侧名单不得交叉（交叉 = 某键两侧都藏，参数面直接消失）
            for (int i = 0; i < passiveHidden.Count; i++)
                Assert.DoesNotContain(passiveHidden[i], activeHidden);
            // 主动侧三条最要紧的目标/投送/效果块
            Assert.Contains("targeting", passiveHidden);
            Assert.Contains("delivery", passiveHidden);
            Assert.Contains("payloads", passiveHidden);
            // 被动侧四项
            Assert.Contains("passive_effects", activeHidden);
            Assert.Contains("passive_link", activeHidden);
            Assert.Contains("scope_tag", activeHidden);
            // 空/未知键不拦
            Assert.True(SkillForgeFieldLayering.IsVisibleForKind("cd", SkillDefKind.Passive));
            Assert.True(SkillForgeFieldLayering.IsVisibleForKind(null, SkillDefKind.Active));
        }

        // ---------------- 撤档残迹：面板不得再有档位状态 ----------------

        [Fact]
        public void Tier_NoResidualStateOrUi_InPanel()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.DoesNotContain("s_workbench.Tier", panel);
            Assert.DoesNotContain("SkillForgeTierRules", panel);
            Assert.DoesNotContain("OnTierClicked", panel);
            Assert.DoesNotContain("CollectBasicKnobs", panel);
            // 批 C P3c + 退役批·R2b（翻面）：档位常量与类型都已从 Core 删除，面板源码不得出现任何档位符号。
            Assert.DoesNotContain("SkillForgeFieldLayering.SingleTier", panel);
            Assert.DoesNotContain("SkillForgeTier", panel);
        }

        // ---------------- helper ----------------

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
