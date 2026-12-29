using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-07 xUnit：投射物弹道参数包（G7 垂直下落 / G8 武器尺寸）+ 原版投射物 prefab 白名单。
    /// 锁三件事：① 八键缺省与旧行为逐字段等价（基线零变化）；② 越界一律钳制、hit_radius=0 是「未设」哨兵；
    /// ③ 白名单只认取证过的 prefab 名/中文别名，脏值必须被拒（运行时据此回退自造造型）。
    /// </summary>
    public sealed class SkillProjectileParamsTests
    {
        // 编辑器 projectile 卡种子的原文（SkillForgeEditing.SeedParamDefaults 的八键默认值）
        private const string BaselineParams =
            "speed=25;pattern=linear;count=1;spawn_height=0;fall=0;gravity=0;homing=0;bounce=0;lifetime=0;hit_radius=0;weapon_scale=1";

        // ============================================================================================
        // 1. 缺省 = 旧行为（基线零变化）
        // ============================================================================================

        [Fact]
        public void Parse_EmptyOrNull_ReturnsDefault()
        {
            Assert.True(ReferenceEquals(SkillProjectileExtras.Default, SkillProjectileExtras.Parse(null)));
            Assert.True(ReferenceEquals(SkillProjectileExtras.Default, SkillProjectileExtras.Parse("")));
            Assert.True(ReferenceEquals(SkillProjectileExtras.Default, SkillProjectileExtras.Parse("   ")));
        }

        [Fact]
        public void Parse_BaselineSeedParams_IsDefaultAndZeroChange()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse(BaselineParams);

            Assert.True(e.IsDefault);
            Assert.Equal(0f, e.SpawnHeight);
            Assert.False(e.Fall);
            Assert.Equal(0f, e.EffectiveSpawnHeight);
            Assert.False(e.HasHitRadiusOverride);          // hit_radius=0 = 未设哨兵，回退旧默认命中半径
            Assert.Equal(1f, e.WeaponScale);
            Assert.False(e.HasPrefab);
            Assert.False(e.HasRejectedPrefab);
        }

        [Fact]
        public void Parse_NoNewKeysAtAll_IsDefault()
        {
            // 基线 CSV 行（505 行）里根本没有这八个键：解析结果必须与缺省态等价
            SkillProjectileExtras e = SkillProjectileExtras.Parse("speed=25;pattern=linear;count=1");

            Assert.True(e.IsDefault);
            Assert.Equal(1f, e.WeaponScale);
            Assert.Equal(0f, e.EffectiveSpawnHeight);
        }

        [Fact]
        public void Default_FieldsMatchOldBehavior()
        {
            Assert.Equal(1f, SkillProjectileExtras.Default.WeaponScale);
            Assert.Equal(0f, SkillProjectileExtras.Default.HitRadius);
            Assert.Equal("", SkillProjectileExtras.Default.Prefab);
            Assert.True(SkillProjectileExtras.Default.IsDefault);
        }

        // ============================================================================================
        // 2. 逐键生效
        // ============================================================================================

        [Fact]
        public void Parse_EachSurvivingKeyTakesEffect()
        {
            // 退役批 R3a：gravity / homing / bounce / 数值 lifetime 四键机制已删（含 HasDynamics）。
            SkillProjectileExtras e = SkillProjectileExtras.Parse(
                "spawn_height=6;fall=1;hit_radius=1.5;weapon_scale=1.5");

            Assert.False(e.IsDefault);
            Assert.Equal(6f, e.SpawnHeight);
            Assert.True(e.Fall);
            Assert.Equal(6f, e.EffectiveSpawnHeight);
            Assert.True(e.HasHitRadiusOverride);
            Assert.Equal(1.5f, e.HitRadius);
            Assert.Equal(1.5f, e.WeaponScale);
        }

        [Fact]
        public void Parse_RetiredDynamicsKeys_LeaveExtrasDefault()
        {
            // 四键已删：只有它们时整包仍是缺省态（写上去不再有任何运行期效果）。
            Assert.True(SkillProjectileExtras.Parse("gravity=4").IsDefault);
            Assert.True(SkillProjectileExtras.Parse("homing=30").IsDefault);
            Assert.True(SkillProjectileExtras.Parse("bounce=2").IsDefault);
            Assert.True(SkillProjectileExtras.Parse("lifetime=4").IsDefault);
        }

        // ============================================================================================
        // 3. G7 垂直下落：spawn_height 哨兵 + fall 组合语义
        // ============================================================================================

        [Fact]
        public void Parse_FallWithoutSpawnHeight_UsesDefaultFallHeight()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse("fall=1");

            Assert.True(e.Fall);
            Assert.Equal(0f, e.SpawnHeight);                              // 原始值仍是「未设」
            Assert.Equal(SkillProjectileExtras.DefaultFallHeight, e.EffectiveSpawnHeight);
        }

        [Fact]
        public void Parse_SpawnHeightWithoutFall_KeepsHeightButNoFallMode()
        {
            // spawn_height 单独用 = 抬出生点（配 gravity 即抛物线），不属于 G7 垂直下落
            SkillProjectileExtras e = SkillProjectileExtras.Parse("spawn_height=8");

            Assert.False(e.Fall);
            Assert.Equal(8f, e.EffectiveSpawnHeight);
        }

        [Fact]
        public void Parse_FallAnyNonZeroValue_TurnsModeOn()
        {
            Assert.True(SkillProjectileExtras.Parse("fall=1").Fall);
            Assert.True(SkillProjectileExtras.Parse("fall=2").Fall);
            Assert.False(SkillProjectileExtras.Parse("fall=0").Fall);
        }

        // ============================================================================================
        // 4. 钳制（越界压边界，不报错）
        // ============================================================================================

        [Fact]
        public void Parse_ClampsOutOfRangeValues()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse(
                "spawn_height=999;hit_radius=999;weapon_scale=9");

            Assert.Equal(SkillProjectileExtras.MaxSpawnHeight, e.SpawnHeight);
            Assert.Equal(SkillProjectileExtras.MaxHitRadius, e.HitRadius);
            Assert.Equal(SkillProjectileExtras.MaxWeaponScale, e.WeaponScale);
        }

        [Fact]
        public void Parse_ClampsNegativeValuesToOff()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse(
                "spawn_height=-5;hit_radius=-1");

            Assert.Equal(0f, e.SpawnHeight);
            Assert.False(e.HasHitRadiusOverride);
        }

        [Fact]
        public void Parse_WeaponScale_ZeroOrBelowFallsBackToOne()
        {
            Assert.Equal(1f, SkillProjectileExtras.Parse("weapon_scale=0").WeaponScale);
            Assert.Equal(1f, SkillProjectileExtras.Parse("weapon_scale=-2").WeaponScale);
            Assert.Equal(SkillProjectileExtras.MinWeaponScale, SkillProjectileExtras.Parse("weapon_scale=0.01").WeaponScale);
        }

        [Fact]
        public void Parse_MalformedValues_FallBackToDefault()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse("spawn_height=abc;weapon_scale=oops");

            Assert.Equal(0f, e.SpawnHeight);
            Assert.Equal(1f, e.WeaponScale);      // weapon_scale 非数字 → GetFloat 回落 1
            Assert.True(e.IsDefault);
        }

        // ============================================================================================
        // 5. 原版 prefab 白名单：只认取证名的名字/别名，脏值必须被拒
        // ============================================================================================

        [Fact]
        public void Catalog_AllEntries_AreBackedByEvidencePaths()
        {
            Assert.Equal(44, SkillVanillaProjectileCatalog.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var seenLower = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillVanillaProjectileEntry e in SkillVanillaProjectileCatalog.Entries)
            {
                Assert.False(string.IsNullOrEmpty(e.Prefab));
                Assert.True(seen.Add(e.Prefab), "重复条目：" + e.Prefab);
                Assert.False(string.IsNullOrEmpty(e.Alias));
                Assert.False(string.IsNullOrEmpty(e.Category));
                // 取证来源必须能对上 prefab 名（资产文件名 = prefab 名，禁猜名）
                Assert.StartsWith("Assets/", e.Source);
                Assert.EndsWith("/" + e.Prefab + ".prefab", e.Source);
                // 大小写不敏感也不能重复（否则小写输入会歧义）
                Assert.True(seenLower.Add(e.Prefab.ToLowerInvariant()), "大小写碰撞：" + e.Prefab);
            }
        }

        [Fact]
        public void Catalog_WhitelistLookup()
        {
            Assert.True(SkillVanillaProjectileCatalog.IsWhitelisted("bow_projectile_iron"));
            Assert.True(SkillVanillaProjectileCatalog.IsWhitelisted("staff_fireball_projectile"));
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted("bow_projectile_IRON"));      // 大小写敏感
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted("not_a_prefab"));
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted(""));
            Assert.False(SkillVanillaProjectileCatalog.IsWhitelisted(null));
        }

        [Fact]
        public void Catalog_NormalizeAcceptsWireNameAndChineseAlias()
        {
            string name;
            Assert.True(SkillVanillaProjectileCatalog.TryNormalize("bow_projectile_iron", out name));
            Assert.Equal("bow_projectile_iron", name);

            Assert.True(SkillVanillaProjectileCatalog.TryNormalize("  铁箭 ", out name));
            Assert.Equal("bow_projectile_iron", name);

            Assert.False(SkillVanillaProjectileCatalog.TryNormalize("arrow", out name));
            Assert.Equal("", name);
            Assert.False(SkillVanillaProjectileCatalog.TryNormalize(null, out name));
        }

        [Fact]
        public void Catalog_AliasAndSourceRoundTrip()
        {
            Assert.Equal("火球术造型", SkillVanillaProjectileCatalog.AliasOf("staff_fireball_projectile"));
            Assert.Equal("", SkillVanillaProjectileCatalog.AliasOf("nope"));
            Assert.Contains("staffs/staff_fireball_projectile.prefab",
                SkillVanillaProjectileCatalog.SourceOf("staff_fireball_projectile"));
            Assert.Contains("不在原版投射物白名单内", SkillVanillaProjectileCatalog.RejectMessage("nope"));
            Assert.Equal(44, SkillVanillaProjectileCatalog.PrefabNames.Count);
        }

        [Fact]
        public void Parse_WhitelistedPrefab_IsAccepted()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse("prefab=staff_fireball_projectile;weapon_scale=2");

            Assert.True(e.HasPrefab);
            Assert.False(e.HasRejectedPrefab);
            Assert.Equal("staff_fireball_projectile", e.Prefab);
            Assert.Equal(2f, e.WeaponScale);
            Assert.False(e.IsDefault);
        }

        [Fact]
        public void Parse_LowercasePrefabName_ResolvesToCanonicalCase()
        {
            // delivery_params 语法层只收小写标识符，所以带大写的原版名必须写全小形式，由查表还原精确名
            SkillProjectileExtras e = SkillProjectileExtras.Parse("prefab=imp_fireball_projectile");

            Assert.True(e.HasPrefab);
            Assert.Equal("Imp_fireball_projectile", e.Prefab);
        }

        [Fact]
        public void Parse_ChineseAliasInParams_IsRejectedBySyntaxLayer()
        {
            // 中文别名不在 delivery_params 语法层允许的取值形状内：整串解析失败 → 回退缺省（旧行为），
            // 中文别名只在编辑器下拉/外放 schema 里可用（TryNormalize 直调）。
            SkillProjectileExtras e = SkillProjectileExtras.Parse("prefab=铁箭");

            Assert.True(e.IsDefault);
            Assert.False(e.HasPrefab);

            string name;
            Assert.True(SkillVanillaProjectileCatalog.TryNormalize("铁箭", out name));
            Assert.Equal("bow_projectile_iron", name);
        }

        [Fact]
        public void Parse_UnknownPrefab_IsRejectedAndFallsBackToSelfMade()
        {
            SkillProjectileExtras e = SkillProjectileExtras.Parse("prefab=my_own_fireball");

            Assert.False(e.HasPrefab);
            Assert.True(e.HasRejectedPrefab);
            Assert.Equal("", e.Prefab);
            Assert.Equal("my_own_fireball", e.PrefabRaw);
        }

        // ============================================================================================
        // 6. refine#2 P0/P1：缩放单源 + 只应用一次（源码级锁，防平方倍率回归）
        // ============================================================================================

        [Fact]
        public void ResolveWeaponScale_SingleSource_NormalizesNaNAndClamps()
        {
            // NaN / 非正 → 1（未设 = 原尺寸）；越界钳到 0.5~3
            Assert.Equal(1f, SkillProjectileExtras.ResolveWeaponScale(float.NaN));
            Assert.Equal(1f, SkillProjectileExtras.ResolveWeaponScale(0f));
            Assert.Equal(1f, SkillProjectileExtras.ResolveWeaponScale(-3f));
            Assert.Equal(1f, SkillProjectileExtras.ResolveWeaponScale(1f));
            Assert.Equal(SkillProjectileExtras.MinWeaponScale, SkillProjectileExtras.ResolveWeaponScale(0.01f));
            Assert.Equal(SkillProjectileExtras.MaxWeaponScale, SkillProjectileExtras.ResolveWeaponScale(9f));
        }

        [Fact]
        public void ResolveWeaponScale_IsIdempotent_SoTwoPassesCannotSquashTheValue()
        {
            var samples = new[] { float.NaN, 0f, -2f, 0.6f, 1f, 2.5f, 9f };
            foreach (float v in samples)
            {
                float once = SkillProjectileExtras.ResolveWeaponScale(v);
                Assert.Equal(once, SkillProjectileExtras.ResolveWeaponScale(once));
            }
        }

        [Fact]
        public void Parse_WeaponScale_AgreesWithSingleSource()
        {
            Assert.Equal(SkillProjectileExtras.ResolveWeaponScale(1.5f), SkillProjectileExtras.Parse("weapon_scale=1.5").WeaponScale);
            Assert.Equal(SkillProjectileExtras.ResolveWeaponScale(0f), SkillProjectileExtras.Parse("weapon_scale=0").WeaponScale);
            // delivery_params 里的 nan 在语法层就被拒（非数字非标识符）→ 整串回落缺省，口径也是 1
            Assert.Equal(1f, SkillProjectileExtras.Parse("weapon_scale=nan").WeaponScale);
        }

        [Fact]
        public void VanillaVisualHolderName_IsSingleSourceConstant()
        {
            Assert.Equal("vanilla_visual", SkillProjectileExtras.VanillaVisualHolderName);

            // 三处（建节点/找节点/测试）已经收敛到常量，运行层不得再留字面量
            string projectiles = ReadSource("src", "SkillProjectiles.cs");
            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.DoesNotContain("\"vanilla_visual\"", projectiles);
            Assert.DoesNotContain("\"vanilla_visual\"", components);
        }

        [Fact]
        public void VanillaVisual_DoesNotScaleItself_ScaleAppliedOnceOnProjectileRoot()
        {
            string projectiles = ReadSource("src", "SkillProjectiles.cs");
            string helperBody = ExtractMethodBody(projectiles, "public static bool AttachVanillaProjectileVisual");

            // P0：原版造型内部绝不能再设缩放（否则与根节点叠乘 = 平方倍率）
            Assert.DoesNotContain("localScale", helperBody);
            Assert.DoesNotContain("ResolveWeaponScale", helperBody);

            // 根节点只应用一次尺寸（弹道根 = _hitRadius 同级的那个 go）
            // 随动记录（联机表现 C · Wave 2 批 B）：造型段抽到单源 SkillProjectileVisualBuilder（root = 弹道根节点）。
            string components = ReadSource("src", "SkillProjectileVisualBuilder.cs");
            Assert.Equal(1, CountOccurrences(components,
                "root.transform.localScale = Vector3.one * SkillProjectileExtras.ResolveWeaponScale(spec.WeaponScale)"));

            // P1：钳制只有一个实现处（SkillProjectiles 里不得再有第二套）
            Assert.DoesNotContain("private static float ResolveWeaponScale", projectiles);
        }

        // ============================================================================================
        // 7. refine#3 G1：prefab 键入白名单 + 符号键族 + lint 红 + 中文/选项单源
        // ============================================================================================

        [Fact]
        public void Prefab_IsRegisteredAsSymbolicDeliveryKey_AndNotNumericFlagOrEnum()
        {
            Assert.Contains(SkillVanillaProjectileCatalog.ParamKey, SkillParamRules.DeliveryParamKeys);
            Assert.True(SkillParamRules.IsSymbolicDeliveryKey("prefab"));
            Assert.False(SkillParamRules.IsSymbolicDeliveryKey("gravity"));
            Assert.False(SkillParamRules.IsNumericParamKey("prefab"));
            Assert.False(SkillParamRules.IsFlagParamKey("prefab"));
            Assert.False(SkillParamRules.IsEnumParamKey("prefab"));
        }

        [Fact]
        public void Prefab_ParseChain_AcceptsWritableWhitelistedValue()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;prefab=staff_fireball_projectile", out map, out error));
            Assert.Null(error);
            Assert.Equal("staff_fireball_projectile", map.GetRaw("prefab"));

            // 运行时同口径：解析出的 extras 能命中白名单
            Assert.True(SkillProjectileExtras.Parse("speed=25;prefab=staff_fireball_projectile").HasPrefab);
        }

        [Fact]
        public void Prefab_ParseChain_UppercaseFormRejectedWithLowercaseSuggestion()
        {
            string symError;
            string symHint;
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue("prefab", "Imp_fireball_projectile", out symError, out symHint));
            Assert.Contains("全小写", symError);
            Assert.Contains("imp_fireball_projectile", symHint);
        }

        [Fact]
        public void Prefab_ParseChain_UnknownValueRejectedWithHumanTextAndExamples()
        {
            string symError;
            string symHint;
            Assert.False(SkillParamRules.TryParseSymbolicDeliveryValue("prefab", "my_own_fireball", out symError, out symHint));
            Assert.Contains("不在原版投射物白名单内", symError);
            Assert.Contains("从原版造型下拉里选一个", symHint);
            Assert.Contains("staff_fireball_projectile", symHint);
        }

        [Fact]
        public void Prefab_ParseChain_EmptyValueIsUnsetNotError()
        {
            // refine#4 P0：空值 = 未设（落种会写 prefab=），照 hit_radius=0 哨兵范式，不红不报
            string symError;
            string symHint;
            Assert.True(SkillParamRules.TryParseSymbolicDeliveryValue("prefab", "  ", out symError, out symHint));
            Assert.Null(symError);
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset("prefab"));
            Assert.False(SkillParamRules.AllowsEmptyValueAsUnset("gravity"));
        }

        [Fact]
        public void Prefab_SeedParamDefaults_SeedsEmptySentinel()
        {
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            Assert.True(seeds.ContainsKey("prefab"));
            Assert.Equal("", seeds["prefab"]);   // 空 = 未设 = 自制造型（旧行为）
        }

        [Fact]
        public void Prefab_ReselectDeliveryEnum_KeySurvivesNoSilentDelete()
        {
            var def = new SkillDefV3 { Delivery = SkillDelivery.Projectile };
            def.DeliveryParams["speed"] = "25";
            def.DeliveryParams["prefab"] = "staff_fireball_projectile";

            Assert.True(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile"));
            Assert.True(def.DeliveryParams.ContainsKey("prefab"));
            Assert.Equal("staff_fireball_projectile", def.DeliveryParams["prefab"]);
        }

        [Fact]
        public void Parse_EmptyPrefabValue_DoesNotWipeOtherKeys()
        {
            // 关键回归：落种写出的 `prefab=` 曾让严格解析把整串判非法 → 八个键全部静默回默认
            // 退役批 R3a：改用未退役的同串邻居（spawn_height）证「空值键不拖垮整串」
            SkillProjectileExtras e = SkillProjectileExtras.Parse("spawn_height=9.8;prefab=");

            Assert.Equal(9.8f, e.SpawnHeight, 3);
            Assert.False(e.HasPrefab);
            Assert.False(e.HasRejectedPrefab);   // 空 = 未设，不是坏值（不该打回退日志）
            Assert.False(e.IsDefault);
        }

        [Fact]
        public void Lint_PrefabEmptyValue_IsGreenUnset()
        {
            var def = DefForLint(SkillDelivery.Projectile, "speed", "25", "prefab", "");
            var report = SkillDefV3Lint.LintSingle(def);

            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueEmpty);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey);
        }

        [Fact]
        public void Validate_EmptyPrefabValue_Accepted()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(SkillDelivery.Projectile,
                "speed=25;prefab=", out map, out error));
            Assert.Equal("", map.GetRaw("prefab"));
        }

        [Fact]
        public void Parse_NonWritablePrefabForm_RejectedConsistentlyWithValidation()
        {
            // 运行期与校验层同口径：中文别名/带大写名都不算「可写入形」，不会偷看白名单放过
            SkillProjectileExtras alias = SkillProjectileExtras.Parse("prefab=铁箭");
            Assert.False(alias.HasPrefab);
            Assert.True(alias.HasRejectedPrefab);

            SkillProjectileExtras upper = SkillProjectileExtras.Parse("prefab=Imp_fireball_projectile");
            Assert.False(upper.HasPrefab);
            Assert.True(upper.HasRejectedPrefab);
        }

        [Fact]
        public void ParamKeyFamilies_SelfCheck_NoOverlap()
        {
            Assert.Empty(SkillParamRules.SelfCheck());
            Assert.False(SkillParamRules.IsNumericParamKey("prefab"));
            Assert.False(SkillParamRules.IsFlagParamKey("prefab"));
            Assert.False(SkillParamRules.IsEnumParamKey("prefab"));
            Assert.True(SkillParamRules.IsSymbolicDeliveryKey("prefab"));
        }

        [Fact]
        public void Prefab_Lint_BadValueIsRedWithHumanText()
        {
            var def = DefForLint(SkillDelivery.Projectile,
                "speed", "25", "prefab", "my_own_fireball");
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.RParamValueSymbol);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("原版造型", issue.Message);
            Assert.Contains("不在原版投射物白名单内", issue.Message);
            Assert.Contains("从原版造型下拉里选一个", issue.Suggestion);   // 带示例的建议
        }

        [Fact]
        public void Prefab_Lint_GoodValueHasNoRed()
        {
            var def = DefForLint(SkillDelivery.Projectile,
                "speed", "25", "prefab", "staff_fireball_projectile");
            var report = SkillDefV3Lint.LintSingle(def);

            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YUnknownParamKey);
        }

        [Fact]
        public void Prefab_ParamOptions_SingleSourceMatchesWhitelist()
        {
            IReadOnlyList<string> options = SkillVanillaProjectileCatalog.ParamOptions;
            // 首项 = 未设哨兵（空串 = 自制造型），其余 44 条与白名单一一对应
            Assert.Equal(SkillVanillaProjectileCatalog.Count + 1, options.Count);
            Assert.Equal(SkillVanillaProjectileCatalog.UnsetOption, options[0]);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string opt in options)
            {
                Assert.True(seen.Add(opt), "重复选项：" + opt);
                if (opt.Length == 0) continue; // 未设哨兵（空串），不是标识符，豁免
                Assert.True(SkillParamSyntax.IsIdentifier(opt), "选项必须可直接写进 delivery_params：" + opt);
                string canonical;
                Assert.True(SkillVanillaProjectileCatalog.TryNormalize(opt, out canonical));
                Assert.True(SkillVanillaProjectileCatalog.IsWhitelisted(canonical));
                Assert.Equal(canonical.ToLowerInvariant(), opt);
            }
        }

        [Fact]
        public void Prefab_UnsetOption_LabelsSelfMade()
        {
            // P3-3：下拉首项「自制造型（未设）」选中即写空串，走自制造型路径（照空哨兵口径）
            Assert.Equal("自制造型（未设）", SkillForgeFieldLabels.ParamValue("prefab", SkillVanillaProjectileCatalog.UnsetOption));
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset(SkillVanillaProjectileCatalog.ParamKey));
            Assert.False(SkillVanillaProjectileCatalog.TryNormalize(SkillVanillaProjectileCatalog.UnsetOption, out string _));
        }

        [Fact]
        public void Prefab_FieldLabels_ChineseKeyAndAliasValue()
        {
            Assert.Equal("原版造型", SkillForgeFieldLabels.ParamKey("prefab"));
            Assert.Equal("火球术造型", SkillForgeFieldLabels.ParamValue("prefab", "staff_fireball_projectile"));
            Assert.Equal("火妖火球", SkillForgeFieldLabels.ParamValue("prefab", "imp_fireball_projectile"));
            Assert.Equal("unknown_thing", SkillForgeFieldLabels.ParamValue("prefab", "unknown_thing"));
        }

        [Fact]
        public void PrefabDropDown_NowWired()
        {
            // 收口片：prefab 真下拉已接通（ParamEnumOptions 走资源白名单选项单源），哨兵断言由 Null 改为非空。
            Assert.NotNull(SkillForgeEditing.ParamEnumOptions("prefab"));
            Assert.Equal(SkillVanillaProjectileCatalog.ParamOptions, SkillForgeEditing.ParamEnumOptions("prefab"));
        }

        // ============================================================================================
        // 8. refine#3 G2：07 键形态归属（闸门：此前默认 true → channel_hold+gravity 静默失效且不黄）
        // ============================================================================================

        [Fact]
        public void Shape_Projectile_ConsumesAllSevenPlusPrefab()
        {
            var def = DefForLint(SkillDelivery.Projectile,
                "speed", "25", "spawn_height", "6", "fall", "1", "gravity", "9.8", "homing", "180",
                "bounce", "2", "lifetime", "4", "hit_radius", "1.5", "weapon_scale", "2",
                "prefab", "staff_fireball_projectile");
            var report = SkillDefV3Lint.LintSingle(def);

            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
        }

        [Fact]
        public void Shape_ChannelHoldWithGravity_IsYellowWithHumanText()
        {
            // 反断言（闸门原话）：channel_hold + gravity 必黄
            var def = DefForLint(SkillDelivery.ChannelHold,
                "duration", "4", "gravity", "1");
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains("重力", issue.Message);
            Assert.Contains("引导施放", issue.Message);       // 当前形态人话
            Assert.Contains("忽略", issue.Message);
            Assert.Contains("删掉", issue.Suggestion);          // 建议移除
        }

        [Fact]
        public void Shape_ChannelHoldWeaponScale_IsNotWarned_CrossShapeByDesign()
        {
            // weapon_scale 是唯一跨形态的 07 键：channel_hold 的飞剑模型也认它（W01_A02 = channel_hold + orbit）
            var def = DefForLint(SkillDelivery.ChannelHold,
                "duration", "4", "weapon_scale", "2");
            var report = SkillDefV3Lint.LintSingle(def);

            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
            Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.ChannelHold, "weapon_scale"));
            Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(SkillDelivery.DashMove, "weapon_scale"));
        }

        [Fact]
        public void Shape_DashMoveWithSpawnHeight_IsYellow()
        {
            var def = DefForLint(SkillDelivery.DashMove,
                "distance", "12", "spawn_height", "6");
            var report = SkillDefV3Lint.LintSingle(def);

            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
        }

        [Fact]
        public void Shape_Table_SharedKeysAlwaysConsumed()
        {
            foreach (SkillDelivery d in new[] { SkillDelivery.Instant, SkillDelivery.ChainJump,
                                                SkillDelivery.DashMove, SkillDelivery.PersistentZone,
                                                SkillDelivery.ChannelHold, SkillDelivery.ReactiveWindow })
            {
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "count"));
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "radius"));
                Assert.True(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "lock_move"));
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "prefab"));
                Assert.False(SkillParamRules.IsDeliveryKeyConsumedByShape(d, "homing"));
                Assert.Equal("", SkillParamRules.DeliveryKeyConsumedShapeLabel("count"));
                Assert.Equal("投射物", SkillParamRules.DeliveryKeyConsumedShapeLabel("homing"));
                Assert.Equal("投射物 / 引导施放", SkillParamRules.DeliveryKeyConsumedShapeLabel("weapon_scale"));
            }
        }

        [Fact]
        public void Shape_BaselineCsv505_No07KeyOnWrongShape()
        {
            // 缺省零变化：基线 505 行里不能有 07 键写在非消费形态上（现在是 0 条，永不能回退）
            string csv = ReadSource("data", "active_skill_defs.csv");
            string[] lines = csv.Replace("\r\n", "\n").Split('\n');
            Assert.True(lines.Length > 100);

            string[] header = lines[0].Split('|');
            int iDelivery = Array.IndexOf(header, "delivery");
            int iParams = Array.IndexOf(header, "delivery_params");
            Assert.True(iDelivery >= 0 && iParams >= 0);

            var offenders = new List<string>();
            for (int n = 1; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line.Length == 0) continue;
                string[] cells = line.Split('|');
                if (cells.Length <= iParams) continue;
                SkillDelivery delivery;
                if (!SkillV2Enums.TryParseDelivery(cells[iDelivery], out delivery)) continue;

                SkillParamMap map;
                string error;
                if (!SkillParamSyntax.TryParseParamMap(cells[iParams], out map, out error)) continue;
                foreach (string key in map.Keys)
                {
                    if (SkillParamRules.IsDeliveryKeyConsumedByShape(delivery, key)) continue;
                    offenders.Add(cells[0] + ":" + cells[iDelivery] + ":" + key);
                }
            }

            Assert.True(offenders.Count == 0, "基线 CSV 出现形态不消费的参数键：" + string.Join(", ", offenders));
        }

        private static SkillDefV3 DefForLint(SkillDelivery delivery, params string[] keyValues)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_07_LINT",
                WuhunId = "W01",
                Name = "弹道校验",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = delivery,
            };
            def.TargetParams["radius"] = "5";
            for (int i = 0; i + 1 < keyValues.Length; i += 2) def.DeliveryParams[keyValues[i]] = keyValues[i + 1];
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            def.Payloads.Add(payload);
            return def;
        }

        // ============================================================================================
        // 9. refine#4 P1：编辑器符号键回弹 + 离线四表校验
        // ============================================================================================

        // 批 C P3c（撤专家 raw）：原 Panel_SymbolicRebound_WiredToSingleSource **退役**——
        // 符号键回弹（IsSymbolicDeliveryKey / TryParseSymbolicDeliveryValue）住在投送参数字典行的 onEndEdit 里，
        // 该编辑器（BuildDictParamRow）已随专家 raw 删除。符号键（gradient/float）现在由 meta 行
        // （ForgeControlKind.Select/Slider）承接，面板不再有「手打自由文本再回弹」这条路。
        // 留下的守卫：单源判定函数必须仍在 Core（退役批删它时，下面的锁会先红一次）。
        [Fact]
        public void Panel_SymbolicRebound_Withdrawn_SingleSourceApiStillPresent()
        {
            // SkillParamRules 是 SkillV2Enums.cs 里的类（本仓单文件多类惯例）⇒ 读真源文件本体
            Assert.Contains("IsSymbolicDeliveryKey", ReadSource("src", "Core", "SkillV2Enums.cs"));
            Assert.Contains("TryParseSymbolicDeliveryValue", ReadSource("src", "Core", "SkillV2Enums.cs"));
            // 面板侧不得再出现第二套手写符号判定
            Assert.DoesNotContain("IsSymbolicDeliveryKey", ReadSource("src", "SkillForgePanel.cs"));
        }

        [Fact]
        public void Csv_FourCsvValidator_BaselineDeliveryParamsAllValid()
        {
            // 基线 4 表接上严格 delivery_params 校验后必须零命中（否则 check.ps1 会红）
            FourCsvValidationReport report = FourCsvValidator.Validate(RealData(),
                FourCsvValidatorOptions.Partial(SkillV2Fixture.WavKeys()));
            Assert.DoesNotContain(report.Errors, e => e.Contains("delivery_params 非法"));
        }

        [Fact]
        public void Csv_FourCsvValidator_FlagsBadPrefabOffline()
        {
            string active = ReadSource("data", "active_skill_defs.csv");
            string[] lines = active.Replace("\r\n", "\n").Split('\n');
            string[] header = lines[0].Split('|');
            int iDelivery = Array.IndexOf(header, "delivery");
            int iParams = Array.IndexOf(header, "delivery_params");

            string patchedRow = null;
            string rowId = null;
            for (int n = 1; n < lines.Length; n++)
            {
                if (lines[n].Trim().Length == 0) continue;
                string[] cells = lines[n].Split('|');
                if (cells.Length <= iParams || cells[iDelivery] != "projectile") continue;
                rowId = cells[0];
                cells[iParams] = (cells[iParams].Length == 0 ? "" : cells[iParams] + ";") + "prefab=bogus_prefab";
                patchedRow = string.Join("|", cells);
                lines[n] = patchedRow;
                break;
            }
            Assert.NotNull(patchedRow);   // 基线里必须有 projectile 行

            var data = FourCsvSourceData.FromTexts(
                ReadSource("data", "wuhun.csv"),
                string.Join("\n", lines),
                ReadSource("data", "passive_skill_defs.csv"),
                ReadSource("data", "skill_presentation.csv"));
            var report = FourCsvValidator.Validate(data, FourCsvValidatorOptions.Partial(SkillV2Fixture.WavKeys()));

            Assert.Contains(report.Errors, e => e.Contains("delivery_params 非法") && e.Contains("bogus_prefab"));
            Assert.Contains(report.Errors, e => e.Contains(rowId));
        }

        /// <summary>真四表原文（离线校验用；只读，不落盘）。</summary>
        private static FourCsvSourceData RealData()
        {
            return FourCsvSourceData.FromTexts(
                ReadSource("data", "wuhun.csv"),
                ReadSource("data", "active_skill_defs.csv"),
                ReadSource("data", "passive_skill_defs.csv"),
                ReadSource("data", "skill_presentation.csv"));
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
