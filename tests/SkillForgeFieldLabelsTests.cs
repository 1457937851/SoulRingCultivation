using DouluoDalu;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-19：中文标签单一真源 xUnit 契约（G13 全字段 / 枚举 wire / 参数键 / 占位提示 / Select 显示值路由）。
    /// </summary>
    public sealed class SkillForgeFieldLabelsTests
    {
        [Fact]
        public void Field_CoversAllTopLevelFields_WithChinese()
        {
            // G13 全字段覆盖：TopLevelFieldNames 逐键必须有中文标签（非空且非 ASCII 原样回退）
            for (int i = 0; i < SkillDefFieldMetaTable.TopLevelFieldNames.Count; i++)
            {
                string f = SkillDefFieldMetaTable.TopLevelFieldNames[i];
                string label = SkillForgeFieldLabels.Field(f);
                Assert.False(string.IsNullOrEmpty(label), "字段「" + f + "」中文标签为空");
                Assert.NotEqual(f, label); // 不得原样回退 ASCII 字段名
            }
        }

        [Fact]
        public void Field_KnownKeys_ReturnExpectedChinese()
        {
            // 基础卡文案批（2026-12-21 尘拍板 · FINAL-copy-spec §1）：20 项标签改名 → 按新口径同步断言，不是放宽
            Assert.Equal("怎么获得", SkillForgeFieldLabels.Field("acquire_mode"));
            Assert.Equal("施放动作", SkillForgeFieldLabels.Field("anim_spec"));
            Assert.Equal("作者", SkillForgeFieldLabels.Field("author"));
            Assert.Equal("冷却", SkillForgeFieldLabels.Field("cd"));
            Assert.Equal("可连放几次", SkillForgeFieldLabels.Field("charges"));
            Assert.Equal("武魂", SkillForgeFieldLabels.Field("wuhun_id"));
            Assert.Equal("伤害倍率", SkillForgeFieldLabels.Field("dmg_scale"));
            // 批 2 S1 两新键（机制补齐波）：互斥组名 / 共享给哪些武魂（新口径同步）
            Assert.Equal("互斥组名", SkillForgeFieldLabels.Field("variant_group"));
            Assert.Equal("共享给哪些武魂", SkillForgeFieldLabels.Field("shared_for"));
            // 基础卡文案批：其余改名项逐条钉住（防其中一项漏改回旧名）
            Assert.Equal("技能说明", SkillForgeFieldLabels.Field("display_desc"));
            Assert.Equal("指定第几环进随机池", SkillForgeFieldLabels.Field("min_ring"));
            Assert.Equal("指定第几环必得", SkillForgeFieldLabels.Field("fixed_ring"));
            Assert.Equal("必得位魂环下限", SkillForgeFieldLabels.Field("min_year"));
            Assert.Equal("抽中概率", SkillForgeFieldLabels.Field("weight"));
            Assert.Equal("额外强化项", SkillForgeFieldLabels.Field("boost_kind"));
            Assert.Equal("投入积分数", SkillForgeFieldLabels.Field("boost_points"));
            Assert.Equal("超限年份", SkillForgeFieldLabels.Field("over_absorb_year"));
            Assert.Equal("限定武器", SkillForgeFieldLabels.Field("weapon_filter"));
            Assert.Equal("用途分类", SkillForgeFieldLabels.Field("scope_tag"));
            Assert.Equal("音调高低", SkillForgeFieldLabels.Field("pitch"));
            Assert.Equal("特效大小", SkillForgeFieldLabels.Field("vfx_scale"));
            Assert.Equal("每次扣血", SkillForgeFieldLabels.Field("cost_hp"));
            Assert.Equal("共冷却组名", SkillForgeFieldLabels.Field("cooldown_group"));
            Assert.Equal("预设魂环年限", SkillForgeFieldLabels.Field("slot"));
        }

        [Fact]
        public void Field_Unknown_FallsBackToRaw()
        {
            Assert.Equal("brand_new_field", SkillForgeFieldLabels.Field("brand_new_field"));
            Assert.Equal("", SkillForgeFieldLabels.Field(null));
        }

        [Fact]
        public void Targeting_EnumWire_ToChinese()
        {
            Assert.Equal("自身", SkillForgeFieldLabels.Targeting("self"));
            Assert.Equal("敌方直线", SkillForgeFieldLabels.Targeting("enemy_line"));
            Assert.Equal("敌方锥形", SkillForgeFieldLabels.Targeting("enemy_cone"));
            Assert.Equal("地形范围", SkillForgeFieldLabels.Targeting("world_terrain"));
        }

        [Fact]
        public void Delivery_EnumWire_ToChinese()
        {
            Assert.Equal("瞬发", SkillForgeFieldLabels.Delivery("instant"));
            Assert.Equal("投射物", SkillForgeFieldLabels.Delivery("projectile"));
            Assert.Equal("引导施放", SkillForgeFieldLabels.Delivery("channel_hold"));
        }

        [Fact]
        public void PayloadKind_EnumWire_ToChinese()
        {
            Assert.Equal("伤害", SkillForgeFieldLabels.PayloadKind("damage"));
            Assert.Equal("持续伤害", SkillForgeFieldLabels.PayloadKind("dot"));
            Assert.Equal("增益", SkillForgeFieldLabels.PayloadKind("apply_buff"));
        }

        [Fact]
        public void SpecialHandler_EnumWire_ToChinese()
        {
            Assert.Equal("无", SkillForgeFieldLabels.SpecialHandler(""));
            Assert.Equal("无", SkillForgeFieldLabels.SpecialHandler("none"));
            // 模块组装化批 B6 文案收口翻面：`special_traversal` 标签已随战斗 4 值硬退役摘除 ⇒
            // 存量旧数据读到该 wire 时走 default 原样回退（软回落，不崩不吞信息），不再给中文名。
            Assert.Equal("special_traversal", SkillForgeFieldLabels.SpecialHandler("special_traversal"));
        }

        [Fact]
        public void ParamKey_ToChinese()
        {
            Assert.Equal("半径", SkillForgeFieldLabels.ParamKey("radius"));
            Assert.Equal("长度", SkillForgeFieldLabels.ParamKey("length"));
            Assert.Equal("宽度", SkillForgeFieldLabels.ParamKey("width"));
            Assert.Equal("倍率", SkillForgeFieldLabels.ParamKey("scale"));
            Assert.Equal("suffix_key", SkillForgeFieldLabels.ParamKey("suffix_key")); // 未知原样回退
        }

        [Fact]
        public void ParamRangeHint_Radius_GivesRadiusHint()
        {
            Assert.Equal("半径范围", SkillForgeFieldLabels.ParamRangeHint("radius"));
            Assert.Equal("角度(度)", SkillForgeFieldLabels.ParamRangeHint("angle"));
            Assert.Equal("数值", SkillForgeFieldLabels.ParamRangeHint("unknown"));
        }

        [Fact]
        public void FieldRangeHint_KnownFields_HumanHint()
        {
            Assert.Equal("倍率(≥0)", SkillForgeFieldLabels.FieldRangeHint("dmg_scale"));
            Assert.Equal("秒(≥0)", SkillForgeFieldLabels.FieldRangeHint("cd"));
            Assert.Null(SkillForgeFieldLabels.FieldRangeHint("unknown"));
        }

        [Fact]
        public void DamageType_MapsToChinese()
        {
            Assert.Equal("斩击", SkillForgeFieldLabels.DamageType("slash"));
            Assert.Equal("钝击", SkillForgeFieldLabels.DamageType("blunt"));
            Assert.Equal("穿刺", SkillForgeFieldLabels.DamageType("pierce"));
            Assert.Equal("火焰", SkillForgeFieldLabels.DamageType("fire"));
            Assert.Equal("雷电", SkillForgeFieldLabels.DamageType("lightning"));
            Assert.Equal("斩击", SkillForgeFieldLabels.DamageType("SLASH")); // 大小写不敏感
            Assert.Equal("chaos", SkillForgeFieldLabels.DamageType("chaos")); // 未知原样回退
        }

        [Fact]
        public void ProjectilePattern_MapsToChinese()
        {
            Assert.Equal("直线", SkillForgeFieldLabels.ProjectilePattern("linear"));
            Assert.Equal("散射", SkillForgeFieldLabels.ProjectilePattern("spread"));
            Assert.Equal("穿透", SkillForgeFieldLabels.ProjectilePattern("pierce"));
            Assert.Equal("溅射", SkillForgeFieldLabels.ProjectilePattern("splash"));
            Assert.Equal("月牙", SkillForgeFieldLabels.ProjectilePattern("crescent"));
            Assert.Equal("weird", SkillForgeFieldLabels.ProjectilePattern("weird"));
        }

        [Fact]
        public void ParamValue_RoutesDamageTypeAndPattern()
        {
            Assert.Equal("斩击", SkillForgeFieldLabels.ParamValue("type", "slash"));
            Assert.Equal("月牙", SkillForgeFieldLabels.ParamValue("pattern", "crescent"));
            Assert.Equal("减速", SkillForgeFieldLabels.ParamValue("stat", "slow"));
            Assert.Equal("伤害加成", SkillForgeFieldLabels.ParamValue("stat", "damage_pct"));
            Assert.Equal("生命", SkillForgeFieldLabels.ParamValue("resource", "hp"));
            Assert.Equal("幽影闪袭", SkillForgeFieldLabels.ParamValue("mode", "shadow_dash"));
            Assert.Equal("my_flag", SkillForgeFieldLabels.ParamValue("flag", "my_flag")); // flag 用户自定义，原样
            Assert.Equal("1.5", SkillForgeFieldLabels.ParamValue("scale", "1.5")); // 非词表键原样
            Assert.Equal("", SkillForgeFieldLabels.ParamValue("type", null));
        }

        /// <summary>
        /// 参数值全集 xUnit 契约（种子驱动）：扫 14 个原型种子真实在用的符号型参数值
        /// （type/secondary_type/pattern/stat/resource/mode），断言 ParamValue 一律不 ASCII 原样回退
        /// （对齐 ParamKey 全集契约的“说人话”铁律；flag 为用户自定义符号不在词表内，不在此列）。
        /// </summary>
        [Fact]
        public void ParamValue_CoversAllSeedSymbolicValues_NoAsciiFallback()
        {
            var symbolic = new HashSet<string>(System.StringComparer.Ordinal)
            {
                "type", "pattern", "stat", "resource", "mode"
            };
            var seen = new List<System.Collections.Generic.KeyValuePair<string, string>>();
            foreach (var t in SkillDefV3TemplateSeeds.BuildArchetypes())
            {
                var def = t.Definition;
                if (def == null) continue;
                CollectSymbolicValues(seen, def.DeliveryParams, symbolic);
                if (def.Payloads != null)
                {
                    for (int i = 0; i < def.Payloads.Count; i++)
                    {
                        var p = def.Payloads[i];
                        if (p != null) CollectSymbolicValues(seen, p.Params, symbolic);
                    }
                }
                if (def.Empower != null && def.Empower.AttackPayload != null)
                    CollectSymbolicValues(seen, def.Empower.AttackPayload.Params, symbolic);
            }

            Assert.True(seen.Count > 0, "种子应至少存在一个符号型参数值");
            foreach (var kv in seen)
            {
                string label = SkillForgeFieldLabels.ParamValue(kv.Key, kv.Value);
                Assert.False(string.IsNullOrEmpty(label), "参数「" + kv.Key + "」值「" + kv.Value + "」中文为空");
                Assert.NotEqual(kv.Value, label); // 不得 ASCII 原样回退
            }
        }

        [Fact]
        public void EnumValue_RoutesByField()
        {
            Assert.Equal("敌方直线", SkillForgeFieldLabels.EnumValue("targeting", "enemy_line"));
            Assert.Equal("投射物", SkillForgeFieldLabels.EnumValue("delivery", "projectile"));
            Assert.Equal("主动", SkillForgeFieldLabels.EnumValue("type", "active"));
            Assert.Equal("随机", SkillForgeFieldLabels.EnumValue("acquire_mode", "random"));
            Assert.Equal("强攻", SkillForgeFieldLabels.EnumValue("school", "强攻")); // school 已中文，原样
            Assert.Equal("剑", SkillForgeFieldLabels.EnumValue("wuhun_id", "W01")); // N19：武魂 ID 转中文名（wire 值不变）
        }

        // 基础卡文案批（FINAL-copy-spec §5.6）：特效预设 24 个英文 wire 名 → 中文显示名（wire 不动）
        [Fact]
        public void EnumValue_VfxPreset_All24_MappedToChinese()
        {
            IReadOnlyList<string> names = PresentationResourceCatalog.VfxPresetNames;
            Assert.Equal(24, names.Count);
            for (int i = 0; i < names.Count; i++)
            {
                string label = SkillForgeFieldLabels.EnumValue("vfx_preset", names[i]);
                Assert.False(string.IsNullOrEmpty(label), "特效预设「" + names[i] + "」中文为空");
                Assert.NotEqual(names[i], label); // 不得英文原样回退
            }
            Assert.Equal("法阵", SkillForgeFieldLabels.EnumValue("vfx_preset", "seal"));
            Assert.Equal("陨石", SkillForgeFieldLabels.EnumValue("vfx_preset", "meteor"));
            Assert.Equal("辅助", SkillForgeFieldLabels.EnumValue("vfx_preset", "support"));
            Assert.Equal("bogus", SkillForgeFieldLabels.EnumValue("vfx_preset", "bogus")); // 未知原样回退
            Assert.Equal("", SkillForgeFieldLabels.EnumValue("vfx_preset", null));
        }

        // ============================================================================================
        // M8-19 修复：参数键全集种子驱动契约 + 嵌套 Select 枚举全覆盖契约
        // ============================================================================================

        /// <summary>
        /// 参数键全集 xUnit 契约（种子驱动）：扫 SkillDefV3TemplateSeeds 14 个原型种子真实在用参数键，
        /// 断言 ParamKey 一律不 ASCII 原样回退（对齐 Field 60 键锁定的“说人话”铁律）。
        /// </summary>
        [Fact]
        public void ParamKey_CoversAllSeedParamKeys_NoAsciiFallback()
        {
            var keys = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var t in SkillDefV3TemplateSeeds.BuildArchetypes())
            {
                var def = t.Definition;
                if (def == null) continue;
                CollectDictKeys(keys, def.TargetParams);
                CollectDictKeys(keys, def.DeliveryParams);
                if (def.Payloads != null)
                {
                    for (int i = 0; i < def.Payloads.Count; i++)
                    {
                        var p = def.Payloads[i];
                        if (p != null) CollectDictKeys(keys, p.Params);
                    }
                }
                if (def.Empower != null && def.Empower.AttackPayload != null)
                    CollectDictKeys(keys, def.Empower.AttackPayload.Params);
            }

            Assert.True(keys.Count > 0, "种子应至少存在一个真实在用参数键");
            foreach (var k in keys)
            {
                string label = SkillForgeFieldLabels.ParamKey(k);
                Assert.False(string.IsNullOrEmpty(label), "参数键「" + k + "」中文标签为空");
                Assert.NotEqual(k, label); // 不得 ASCII 原样回退
            }
        }

        /// <summary>
        /// 嵌套 Select 枚举全覆盖契约：遍历字段元数据表所有 Select 控件且带枚举白名单的字段，
        /// 断言每个枚举 wire 的显示值中文化（school 值已是中文例外；wuhun_id/icon/sound 无白名单不在此列）。
        /// </summary>
        [Fact]
        public void EnumValue_CoversAllSelectEnumFields_NoAsciiFallback()
        {
            int covered = 0;
            foreach (var meta in SkillDefFieldMetaTable.All)
            {
                if (meta == null || meta.ControlKind != SkillDefControlKind.Select) continue;
                var allowed = meta.RangeSpec != null ? meta.RangeSpec.Allowed : null;
                if (allowed == null || allowed.Count == 0) continue;
                if (meta.Field == "school") continue; // school 取值已是中文（六系流派）
                if (meta.Field == "min_year") continue; // v3.2 第 4 步：六档线名已是中文（十年/百年/…/百万年，同 school 口径）
                foreach (var wire in allowed)
                {
                    string label = SkillForgeFieldLabels.EnumValue(meta.Field, wire);
                    Assert.False(string.IsNullOrEmpty(label), "字段「" + meta.Field + "」枚举「" + wire + "」中文为空");
                    Assert.NotEqual(wire, label); // 不得 ASCII 原样回退
                    covered++;
                }
            }
            Assert.True(covered > 0, "应至少覆盖一个 Select 枚举字段");
        }

        // ============================================================================================
        // N19：武魂名中文化 + 参数键缺词条补全（尘目检：工坊武魂下拉显 wire 名、键标签显原始键）
        // ============================================================================================

        [Fact]
        public void Wuhun_WireId_ToChineseName_FromWuhunTable()
        {
            // 真源：wuhun.csv 的 wuhun_name（经 WuhunData 已加载表，不新增 CSV 读取依赖）
            Assert.Equal("锤", SkillForgeFieldLabels.Wuhun("W03"));
            Assert.Equal("双手剑", SkillForgeFieldLabels.Wuhun("W19"));
            Assert.Equal("疾风狼", SkillForgeFieldLabels.Wuhun("B01"));
            Assert.Equal("赤血灵鹿", SkillForgeFieldLabels.Wuhun("S01"));
        }

        [Fact]
        public void Wuhun_UnknownOrEmpty_FallsBackToWire()
        {
            // ID 不在册（旧存档/外来包/拼错）→ 原样回退，绝不崩、绝不空
            Assert.Equal("BlueSilverGrass", SkillForgeFieldLabels.Wuhun("BlueSilverGrass"));
            Assert.Equal("", SkillForgeFieldLabels.Wuhun(null));
            Assert.Equal("", SkillForgeFieldLabels.Wuhun(""));
            Assert.Equal("W99", WuhunData.NameOf("W99"));
        }

        [Fact]
        public void Wuhun_SharedSentinel_ShowsChineseNameWhileValueStaysWire()
        {
            // 批 B · 件 2：共享哨兵 wuhun_id="shared" 的显示名 =「共享」（此前原样回退英文 "shared"）
            Assert.Equal("共享", SkillForgeFieldLabels.Wuhun(SkillDefV3Wire.SharedWuhunId));
            Assert.Equal("共享", SkillForgeFieldLabels.EnumValue("wuhun_id", SkillDefV3Wire.SharedWuhunId));
            // 值不变（wire 口径不动）：下拉选项仍是哨兵原值，末项位置不变
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("wuhun_id", out meta));
            var control = SkillForgeFieldControls.BuildControl(meta, SkillDefV3Wire.SharedWuhunId);
            Assert.Equal(SkillDefV3Wire.SharedWuhunId, control.CurrentValue);
            Assert.Contains(SkillDefV3Wire.SharedWuhunId, control.Options);
            // 其余未知 id 仍原样回退（哨兵分支不得污染回退口径）
            Assert.Equal("W99", SkillForgeFieldLabels.Wuhun("W99"));
        }

        [Fact]
        public void EnumValue_WuhunId_ShowsChineseWhileValueStaysWire()
        {
            Assert.Equal("锤", SkillForgeFieldLabels.EnumValue("wuhun_id", "W03"));
            // 值不变（wire 口径不动）：编辑器控件选项仍是 Id
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("wuhun_id", out meta));
            var control = SkillForgeFieldControls.BuildControl(meta, "W03");
            Assert.Contains("W03", control.Options);
            Assert.Equal("W03", control.CurrentValue);
        }

        [Fact]
        public void ParamKey_CoversAllWhitelistKeys_WithChinese()
        {
            // N19：SkillParamRules 白名单全量必须有中文标签（否则参数面板左列直接显 wire）
            AssertWhitelistChinese(SkillParamRules.TargetParamKeys, "target_params");
            AssertWhitelistChinese(SkillParamRules.DeliveryParamKeys, "delivery_params");
            AssertWhitelistChinese(SkillParamRules.PayloadParamKeys, "payloads[].params");
            AssertWhitelistChinese(SkillParamRules.ConditionKeys, "condition");
            AssertWhitelistChinese(SkillParamRules.EffectKeys, "effects");
        }

        [Fact]
        public void ParamKey_ReportedRawKeys_NowChinese()
        {
            // 尘目检点名的两个原始键（旧/缩短名别名）
            Assert.Equal("背刺", SkillForgeFieldLabels.ParamKey("backstab"));
            Assert.Equal("暴击", SkillForgeFieldLabels.ParamKey("crit"));
            // 上轮记债键
            Assert.Equal("最大层数", SkillForgeFieldLabels.ParamKey("max_stacks"));
            Assert.Equal("地形伤害倍率", SkillForgeFieldLabels.ParamKey("mult"));
            Assert.Equal("占比", SkillForgeFieldLabels.ParamKey("ratio"));
            Assert.Equal("未知键", SkillForgeFieldLabels.ParamKey("未知键")); // 非 ASCII 原样
            Assert.Equal("totally_new_key", SkillForgeFieldLabels.ParamKey("totally_new_key"));
        }

        [Fact]
        public void Stat_CoversAllBuffVocabulary_WithChinese()
        {
            // 增益词表 44 名全量中文（此前 10 名缺词条→下拉显 wire）
            for (int i = 0; i < SkillBuffVocabulary.Names.Count; i++)
            {
                string wire = SkillBuffVocabulary.Names[i];
                string label = SkillForgeFieldLabels.Stat(wire);
                Assert.False(string.IsNullOrEmpty(label), "属性「" + wire + "」中文为空");
                Assert.NotEqual(wire, label);
            }
        }

        [Fact]
        public void ParamKeyWithWire_ShowsLabelPlusWire_AndRawForUnknown()
        {
            Assert.Equal("半径（radius）", SkillForgeFieldLabels.ParamKeyWithWire("radius"));
            Assert.Equal("suffix_key", SkillForgeFieldLabels.ParamKeyWithWire("suffix_key"));
            Assert.Equal("", SkillForgeFieldLabels.ParamKeyWithWire(null));
        }

        private static void AssertWhitelistChinese(IReadOnlyList<string> keys, string scope)
        {
            Assert.NotNull(keys);
            Assert.True(keys.Count > 0, scope + " 白名单为空，断言无意义");
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                string label = SkillForgeFieldLabels.ParamKey(key);
                Assert.False(string.IsNullOrEmpty(label), scope + " 键「" + key + "」中文为空");
                Assert.NotEqual(key, label); // 不得 ASCII 原样回退
            }
        }

        private static void CollectDictKeys(HashSet<string> keys, Dictionary<string, string> map)
        {
            if (map == null) return;
            foreach (var kv in map) keys.Add(kv.Key);
        }

        private static void CollectSymbolicValues(List<System.Collections.Generic.KeyValuePair<string, string>> seen, Dictionary<string, string> map, HashSet<string> symbolic)
        {
            if (map == null) return;
            foreach (var kv in map)
            {
                if (symbolic.Contains(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                    seen.Add(new System.Collections.Generic.KeyValuePair<string, string>(kv.Key, kv.Value));
            }
        }
    }
}
