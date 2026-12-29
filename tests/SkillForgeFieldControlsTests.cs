using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 05b1：参数→控件映射（G13）与三档渐进披露字段分层 xUnit 契约。
    /// </summary>
    public sealed class SkillForgeFieldControlsTests
    {
        // ============================================================================================
        // 控件映射：04 字段元数据 → 控件种（type/default/range/control_kind 逐字段）
        // ============================================================================================

        [Fact]
        public void BuildControl_Toggle_FromBoolMeta()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("enabled", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "true");
            Assert.Equal(SkillDefControlKind.Toggle, c.ControlKind);
            Assert.Equal(SkillDefValueType.Bool, c.ValueType);
            Assert.Equal("true", c.CurrentValue);
            Assert.Equal("true", c.DefaultValue);
        }

        [Fact]
        public void BuildControl_Select_FromEnumMeta_CarriesOptions()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("targeting", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "enemy_cone");
            Assert.Equal(SkillDefControlKind.Select, c.ControlKind);
            Assert.Equal(SkillDefValueType.Enum, c.ValueType);
            Assert.Equal("enemy_cone", c.CurrentValue);
            Assert.Contains("self", c.Options);
            Assert.Contains("world_terrain", c.Options);
        }

        [Fact]
        public void BuildControl_Slider_ConsumesRangeSpec_MinMaxStep()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("min_ring", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "3");
            Assert.Equal(SkillDefControlKind.Slider, c.ControlKind);
            Assert.True(c.HasNumericBounds);
            Assert.Equal(1f, c.Min);
            Assert.Equal(9f, c.Max);
            Assert.Equal(1f, c.Step);
        }

        [Fact]
        public void BuildControl_Number_FromFloatMeta()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("cd", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "3.5");
            Assert.Equal(SkillDefControlKind.Number, c.ControlKind);
            Assert.Equal(SkillDefValueType.Float, c.ValueType);
            Assert.True(c.HasNumericBounds); // MinOnly(0)
            Assert.Equal(0f, c.Min);
        }

        [Fact]
        public void BuildControl_Group_FromObjectMeta()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("channel", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "");
            Assert.Equal(SkillDefControlKind.Group, c.ControlKind);
            Assert.Equal(SkillDefValueType.Object, c.ValueType);
        }

        [Fact]
        public void BuildControl_NullMeta_ReturnsEmpty()
        {
            var c = SkillForgeFieldControls.BuildControl(null, "x");
            Assert.Equal("", c.Field);
            Assert.Equal("", c.CurrentValue);
        }

        // ============================================================================================
        // 批 C P3a 单档化 + 退役批·R2b：原「基础档 BasicFields / 专家档 ExpertFields / TierOf / IsVisibleIn」
        // 五测随 vestigial SkillForgeTier 类型一起删除（三档切换器早已撤，档位分层不再有任何生产读者）；
        // 字段归属语义与其名单（BasicFields/ExpertFields）随之整表退役，剩下的名单各是一道独立闸。
        // ============================================================================================

        // ============================================================================================
        // 收集器：按档过滤顶层字段（确定性，与元数据 TopLevelFieldNames 顺序一致）
        // ============================================================================================

        // ============================================================================================
        // 收集器（退役批·R2b 翻面）：收集层**没有档位形参**——单档化后只剩「全字段」一种视图，
        // CollectTopLevel(def, currentValues) 就是面板等价路径（隐藏/只读/默认值隐藏仍是独立闸）。
        // ============================================================================================

        [Fact]
        public void CollectTopLevel_ShowsAllNonHidden_AndFiltersByKind()
        {
            var def = new SkillDefV3 { SkillId = "CUST_X", Name = "测" };
            var single = SkillForgeFieldControls.CollectTopLevel(def, null);

            var fields = new List<string>();
            for (int i = 0; i < single.Count; i++) fields.Add(single[i].Field);

            // P2 type 过滤（收集层）：主动技不渲被动侧专属键，反向亦然
            Assert.Contains("targeting", fields);
            Assert.DoesNotContain("passive_effects", fields);
            Assert.DoesNotContain("passive_condition", fields);
            Assert.DoesNotContain("scope_tag", fields);

            var passiveDef = new SkillDefV3 { SkillId = "CUST_P", Name = "被动测", Kind = SkillDefKind.Passive };
            var passiveList = SkillForgeFieldControls.CollectTopLevel(passiveDef, null);
            var passiveFields = new List<string>();
            for (int i = 0; i < passiveList.Count; i++) passiveFields.Add(passiveList[i].Field);
            Assert.Contains("passive_effects", passiveFields);
            Assert.DoesNotContain("targeting", passiveFields);
            Assert.DoesNotContain("delivery", passiveFields);
            Assert.DoesNotContain("payloads", passiveFields);
            Assert.DoesNotContain("special_handler", passiveFields);
        }

        [Fact]
        public void CollectTopLevel_ExcludesPersistentWuhunId()
        {
            // C1：武魂常驻参数面板顶部，顶层字段列表排除 wuhun_id（避免无卡选中时武魂下拉重复渲染）
            Assert.True(SkillForgeFieldLayering.IsPersistentTopLevel("wuhun_id"));
            Assert.False(SkillForgeFieldLayering.IsPersistentTopLevel("school"));
            Assert.False(SkillForgeFieldLayering.IsPersistentTopLevel("targeting"));

            var def = new SkillDefV3 { SkillId = "CUST_X", Name = "测" };
            var collected = SkillForgeFieldControls.CollectTopLevel(def, null);

            var collectedFields = new List<string>();
            for (int i = 0; i < collected.Count; i++) collectedFields.Add(collected[i].Field);

            Assert.DoesNotContain("wuhun_id", collectedFields);
        }

        // 批 C P3a：原 CollectBasicKnobs 两测（6 旋钮取值 / 控件种 / SetValue 往返）整段退役——
        // 基础档 6 旋钮这条路径已删（name/cd 归基础卡、radius 归目标卡、targeting/delivery 归各自卡）。
        // SetValue 往返覆盖改由顶层收集列表承担（同一批键，仍走 SkillForgeFieldAccess 单源）。
        [Fact]
        public void CollectTopLevel_SetValueMutates_SourceOfTruth()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_X",
                Name = "旋钮技",
                Cd = 3.5f,
                DmgScale = 2f,
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Projectile,
            };
            def.TargetParams["radius"] = "5";

            var list = SkillForgeFieldControls.CollectTopLevel(def, null);
            var fields = new List<string>();
            for (int i = 0; i < list.Count; i++) fields.Add(list[i].Field);
            Assert.Contains("name", fields);
            Assert.Contains("cd", fields);
            Assert.Contains("dmg_scale", fields);
            Assert.Contains("targeting", fields);
            Assert.Contains("delivery", fields);

            // SetValue 真改定义成功（非只改标签/现值）
            Assert.True(SkillForgeFieldAccess.SetValue(def, "dmg_scale", "2.5"));
            Assert.Equal(2.5f, def.DmgScale);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "cd", "4"));
            Assert.Equal(4f, def.Cd);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "targeting", "enemy_cone"));
            Assert.Equal(SkillTargeting.EnemyCone, def.Targeting);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "delivery", "projectile"));
            Assert.Equal(SkillDelivery.Projectile, def.Delivery);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "target_params.radius", "7"));
            Assert.Equal("7", def.TargetParams["radius"]);
        }

        [Fact]
        public void BuildControl_WuhunId_Select_Carries56Options()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("wuhun_id", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "");
            Assert.Equal(SkillDefControlKind.Select, c.ControlKind);
            // 56 武魂 + 共享哨兵（批 2 S1：shared_for 的哨兵 wuhun_id 必须在下拉里可选项，否则编辑器保存会把哨兵值洗掉）
            Assert.Equal(WuhunData.Embedded.Length + 1, c.Options.Count);
            Assert.Contains("W01", c.Options);
            Assert.Contains("B01", c.Options);
            Assert.Contains("S08", c.Options);
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, c.Options[c.Options.Count - 1]);
            // 批 B · 件 2：哨兵显示名 = 「共享」（此前不在 wuhun.csv 在册表 ⇒ NameOf 原样回退英文 "shared"）
            Assert.Equal(WuhunData.SharedSentinelDisplayName, WuhunData.NameOf(SkillDefV3Wire.SharedWuhunId));
            Assert.Equal("共享", WuhunData.NameOf(SkillDefV3Wire.SharedWuhunId));
        }

        // ============================================================================================
        // 积分片 c · C4（2026-12-10 尘拍）：根层 dmg_scale 主旋钮**默认 1.0 隐藏不显示调整行**
        //   · 缺省（=1）⇒ 两条收集路径都不出这一行（伤害纯块内配置）；
        //   · 存量 legacy ≠1 ⇒ 行照旧出来（面板给只读诚实提示，引擎按 R1 照旧计费）。
        // ============================================================================================

        [Fact]
        public void CollectTopLevel_DmgScaleThreeStates_HiddenReadOnlyEditable()
        {
            var def = new SkillDefV3 { SkillId = "CUST_H", Name = "三态", Cd = 1f };
            // 态 1：缺省（=1.0）⇒ 整行收起
            Assert.True(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", ""));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", ""));
            var hidden = SkillForgeFieldControls.CollectTopLevel(def, null);
            var hiddenFields = new List<string>();
            for (int i = 0; i < hidden.Count; i++) hiddenFields.Add(hidden[i].Field);
            Assert.DoesNotContain("dmg_scale", hiddenFields);

            // 态 2：= 0 ⇒ 行要露，但只读（根层倍率已停用；316 条 v4 技能的墓碑值）
            def.DmgScale = 0f;
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "0"));
            Assert.True(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "0"));
            Assert.True(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "0.0"));
            var zero = SkillForgeFieldControls.CollectTopLevel(def, null);
            var zeroFields = new List<string>();
            for (int i = 0; i < zero.Count; i++) zeroFields.Add(zero[i].Field);
            Assert.Contains("dmg_scale", zeroFields);

            // 态 3：>1（存量 legacy）⇒ 可改
            def.DmgScale = 2f;
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "2"));
            Assert.False(SkillForgeFieldLayering.IsReadOnlyAtCurrentValue("dmg_scale", "2"));
            var legacy = SkillForgeFieldControls.CollectTopLevel(def, null);
            var legacyFields = new List<string>();
            for (int i = 0; i < legacy.Count; i++) legacyFields.Add(legacy[i].Field);
            Assert.Contains("dmg_scale", legacyFields);
        }

        [Fact]
        public void CollectTopLevel_DmgScaleHiddenAtDefault_VisibleForLegacyValue()
        {
            var def = new SkillDefV3 { SkillId = "CUST_H2", Name = "默认值隐藏", Cd = 1f };
            var collected = SkillForgeFieldControls.CollectTopLevel(def, null);
            var fields = new List<string>();
            for (int i = 0; i < collected.Count; i++) fields.Add(collected[i].Field);
            Assert.DoesNotContain("dmg_scale", fields);

            def.DmgScale = 7.36f;
            var legacy = SkillForgeFieldControls.CollectTopLevel(def, null);
            var legacyFields = new List<string>();
            for (int i = 0; i < legacy.Count; i++) legacyFields.Add(legacy[i].Field);
            Assert.Contains("dmg_scale", legacyFields);
        }

        [Fact]
        public void CollectTopLevel_RootSectionFields_NoLongerSkipped_SingleEntryPerView()
        {
            // 批 C P3a（A1 修，翻面）：根层四键**不再**从顶层列表跳过——它们已搬进基础卡的根层区段；
            // 「未选卡（顶层列表）」与「选中基础卡」两个视图互斥，永不同屏 ⇒ 不会出现同一 wire 两个入口。
            Assert.True(SkillForgeFieldLayering.IsHandledByRootSection("slot"));
            Assert.True(SkillForgeFieldLayering.IsHandledByRootSection("over_absorb_year"));
            Assert.True(SkillForgeFieldLayering.IsHandledByRootSection("boost_kind"));
            Assert.True(SkillForgeFieldLayering.IsHandledByRootSection("boost_points"));
            Assert.False(SkillForgeFieldLayering.IsHandledByRootSection("cd"));

            var def = new SkillDefV3 { SkillId = "CUST_ROOT", Name = "根层接管", Cd = 1f };
            var list = SkillForgeFieldControls.CollectTopLevel(def, null);
            var fields = new List<string>();
            for (int i = 0; i < list.Count; i++) fields.Add(list[i].Field);
            Assert.Contains("slot", fields);
            Assert.Contains("over_absorb_year", fields);
            Assert.Contains("boost_kind", fields);
            Assert.Contains("boost_points", fields);
        }

        [Fact]
        public void IsHiddenAtCurrentValue_DmgScaleToleranceAndNonMembers()
        {
            Assert.True(SkillForgeFieldLayering.IsDefaultValueHidden("dmg_scale"));
            Assert.False(SkillForgeFieldLayering.IsDefaultValueHidden("cd"));
            Assert.True(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", ""));
            Assert.True(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "1"));
            Assert.True(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "1.0"));
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "1.01"));
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("dmg_scale", "2"));
            // 非成员字段永不被默认值闸吃掉（哪怕值恰好等于 1）
            Assert.False(SkillForgeFieldLayering.IsHiddenAtCurrentValue("cd", "1"));
            // 与永久隐藏名单互不污染（两名单语义不同）
            Assert.False(SkillForgeFieldLayering.IsHiddenInUi("dmg_scale"));
            Assert.False(SkillForgeFieldLayering.IsDefaultValueHidden("clamp_profile"));
        }

        [Fact]
        public void TryValidateNumeric_RespectsRangeBounds()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("min_ring", out meta));
            var c = SkillForgeFieldControls.BuildControl(meta, "3");
            string error;
            Assert.True(SkillForgeFieldControls.TryValidateNumeric(c, "5", out error));
            Assert.False(SkillForgeFieldControls.TryValidateNumeric(c, "12", out error));
            Assert.NotNull(error);
            Assert.False(SkillForgeFieldControls.TryValidateNumeric(c, "abc", out error));
        }
    }
}
