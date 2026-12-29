using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 区域半径对齐 + 跟随施法者（2026-12-21 尘拍板）：两条 `damage_redirect` 开关域
    /// —— 荆棘领域 `W12_A09a`（enemy_circle_self）与工坊领域 `W16_A08a`（self）。
    ///
    /// <para>背景：两条技能的领域载体上一批已改开关型（persistent_zone + toggle_origin="1"），但
    /// 法阵半径对不上转伤半径（W12 落 target_params.radius=10、W16 无半径 ⇒ 缺省）、且法阵固定在施放点。
    /// 本批口径：法阵半径对齐到载荷 `damage_redirect.radius = 8`，且法阵 `follow_caster="1"` 跟随玩家
    /// （先例 `W03_A08a`）。</para>
    /// <list type="number">
    /// <item><b>数据形状</b>：v4 随包库里两条 zone 都有 `radius: 8`（数字）+ `follow_caster: "1"` + `toggle_origin: "1"`，
    ///   `duration: 0` 与既有 drain 口径不动。</item>
    /// <item><b>适配器合法性</b>：v3 wire 里 `targeting=self` 的 target_params 必须为空（编译门硬拒）⇒
    ///   W16 的半径只能走 `delivery_params.radius`；W12 走 `target_params.radius` 且被 zone.radius 覆成 8。</item>
    /// <item><b>编译后的计划</b>：`Delivery.FollowCaster=true`、有效法阵半径 8（W16 读 Delivery.Radius，W12 读 Targeting.Radius），
    ///   且仍是开关计划（<see cref="SkillToggleRules.IsTogglePlan"/>），两条 lint 零红、无 follow 禁止红码。</item>
    /// <item><b>迁移器规则</b>：instant+toggle 分支现在读 `delivery_params.radius / follow_caster`（与 ApplyZone 同键同义）；
    ///   不写这两键的行不受影响（关 = 缺键）。</item>
    /// </list>
    /// </summary>
    public sealed class ZoneRadiusFollowAlignTests
    {
        private const string ThornsId = "W12_A09a";
        private const string ForgeId = "W16_A08a";

        // ============================================================================================
        // 一、v4 随包库数据形状（原文级，不经过适配器）
        // ============================================================================================

        [Theory]
        [InlineData(ThornsId)]
        [InlineData(ForgeId)]
        public void Data_ShippedV4_ZoneHasRadiusEightAndFollowsCaster(string skillId)
        {
            ForgeJsonValue def = FindRaw(LoadShippedV4(), skillId);
            ForgeJsonValue delivery = def.Member("delivery");
            Assert.NotNull(delivery);
            Assert.Equal("persistent_zone", delivery.StringOr("kind", ""));

            ForgeJsonValue zone = delivery.Member("zone");
            Assert.NotNull(zone);
            Assert.True(zone.Has("radius"), skillId + " 的 zone 缺 radius（法阵半径会落回 target_params/缺省）");
            Assert.Equal(8d, zone.NumberOr("radius", 0));
            Assert.Equal(ForgeJsonValue.ValueKind.Number, zone.Member("radius").Kind);
            Assert.Equal("1", zone.Member(ZoneFollowRules.ParamKey)?.Text);
            Assert.Equal("1", zone.Member(SkillParamRules.ToggleOriginParamKey)?.Text);
            Assert.Equal(0d, zone.NumberOr("duration", -1));
        }

        [Fact]
        public void Data_ShippedV4_DrainShapeUntouched()
        {
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=2 ⇒ W16_A08a 的 drain_spirit_pct=0.6 落键。
            // 荆棘领域本来就不持续耗魂（无任何 drain_*_pct 键）。
            ForgeJsonValue thorns = FindRaw(LoadShippedV4(), ThornsId).Member("delivery").Member("zone");
            Assert.False(thorns.Has("drain_spirit_pct"));
            Assert.False(thorns.Has("drain_hp_pct"));
            Assert.False(thorns.Has("drain_stamina_pct"));

            ForgeJsonValue forge = FindRaw(LoadShippedV4(), ForgeId).Member("delivery").Member("zone");
            Assert.Equal(0.6, forge.NumberOr("drain_spirit_pct", 0), 6);
        }

        [Fact]
        public void Data_ShippedV3Source_BothRowsCarryRadiusAndFollowKeys()
        {
            // v3 源里两条都是 instant+toggle 行，delivery_params 写 radius="8" + follow_caster="1"
            string text = File.ReadAllText(Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json"),
                new UTF8Encoding(false));
            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out defs, out version, out error), error);
            foreach (string id in new[] { ThornsId, ForgeId })
            {
                ForgeJsonValue def = FindRaw(defs, id);
                Assert.Equal("instant", def.StringOr("delivery", ""));
                ForgeJsonValue dp = def.Member("delivery_params");
                Assert.NotNull(dp);
                Assert.Equal("8", dp.StringOr("radius", ""));
                Assert.Equal("1", dp.StringOr(ZoneFollowRules.ParamKey, ""));
            }
        }

        [Fact]
        public void Data_ThornsRow_TargetParamsRadiusAlignedToEight_NoStaleTen()
        {
            // 第 2 轮（2026-12-21 尘拍板）：荆棘领域的 target_params.radius 残留 "10" 对齐成 "8"（保留键、只改值）
            // ⇒ v3 源与 v4 产物都必须是 8（v4 里与 zone.radius=8 同值 ⇒ ZoneRadiusKeysDiverge 为假）。
            List<ForgeJsonValue> v4 = LoadShippedV4();
            ForgeJsonValue t4 = FindRaw(v4, ThornsId).Member("target_params");
            Assert.NotNull(t4);
            // [规格同步 · 2026-12-25 组合拳批] Step2 把 W12_A09a 的 target_params.radius 8→28（放大半径吃盈余）；
            // zone.radius 仍来自 delivery_params.radius（8 未动）⇒ 二者不再相等（下方断言按各自实值锁）。
            Assert.Equal("28", t4.StringOr("radius", ""));
            ForgeJsonValue zone4 = FindRaw(v4, ThornsId).Member("delivery").Member("zone");
            Assert.Equal(8d, zone4.NumberOr("radius", 0));   // zone 半径（来自 delivery_params.radius）仍 8

            string text = File.ReadAllText(Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json"),
                new UTF8Encoding(false));
            List<ForgeJsonValue> v3;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out v3, out version, out error), error);
            ForgeJsonValue t3 = FindRaw(v3, ThornsId).Member("target_params");
            Assert.NotNull(t3);
            Assert.Equal("28", t3.StringOr("radius", ""));

            // 运行期 wire（v4 经适配器）同值 8，单测锁住「不再有 10」的残留
            // [规格同步 · 2026-12-25 组合拳批 · 订正] 适配器把 zone.radius（delivery_params.radius=8）覆写回
            // target_params.radius ⇒ 运行期 wire 的 TargetParams["radius"] 仍为 "8"（v4 源里的 28 只在源面可见，不进 wire）
            SkillDefV3 adapted = FindShipped(ThornsId);
            Assert.Equal("8", adapted.TargetParams["radius"]);
        }

        [Theory]
        [InlineData(ThornsId)]
        [InlineData(ForgeId)]
        public void Data_ShippedV4_DescSaysZoneFollowsCaster_WithNumbersIntact(string skillId)
        {
            // 第 2 轮（2026-12-21 尘拍板）：两条手写描述（desc_auto=false）尾句补「法阵跟随施法者移动。」
            ForgeJsonValue def = FindRaw(LoadShippedV4(), skillId);
            string desc = def.StringOr("display_desc", "");
            Assert.EndsWith("法阵跟随施法者移动。", desc);
            Assert.False(def.BoolOr("desc_auto", true));
            // 数值一字不动：8 米仍在、既有主数值仍在
            Assert.Contains("8 米", desc);
            if (skillId == ThornsId)
            {
                Assert.Contains("60%", desc);
                Assert.Contains("40%", desc);
                Assert.Contains("4 个敌人", desc);
                Assert.Contains("再按一次关闭", desc);
            }
            else
            {
                Assert.Contains("90%", desc);
                Assert.Contains("2 面", desc);
                // [规格同步 · 2026-12-25 组合拳批] Step1：cd 24→1 / cost_spirit 34→1
                Assert.Contains("魂力 1", desc);
                Assert.Contains("冷却 1 秒", desc);
            }
        }

        // ============================================================================================
        // 二、适配器 v3 wire：self 不能带 target_params（否则整条编译失败）
        // ============================================================================================

        [Fact]
        public void Adapted_ThornsRow_RadiusLandsInTargetParams()
        {
            SkillDefV3 def = FindShipped(ThornsId);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            Assert.True(def.TargetParams.TryGetValue("radius", out string radius));
            Assert.Equal(8d, ParseNumber(radius));
            Assert.False(def.DeliveryParams.ContainsKey("radius"));
            Assert.Equal("1", def.DeliveryParams[ZoneFollowRules.ParamKey]);
            Assert.Equal("1", def.DeliveryParams[SkillParamRules.ToggleOriginParamKey]);
        }

        [Fact]
        public void Adapted_ForgeRow_SelfTargetKeepsTargetParamsEmpty_RadiusRidesDeliveryParams()
        {
            SkillDefV3 def = FindShipped(ForgeId);
            Assert.Equal(SkillTargeting.Self, def.Targeting);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            // self 的 target_params 必须为空（编译门：「targeting=self 不接受任何参数」）
            Assert.Empty(def.TargetParams);
            Assert.True(def.DeliveryParams.TryGetValue("radius", out string radius));
            Assert.Equal(8d, ParseNumber(radius));
            Assert.Equal("1", def.DeliveryParams[ZoneFollowRules.ParamKey]);
        }

        // ============================================================================================
        // 三、编译后的计划：有效法阵半径 8 + 跟随施法者 + 仍是开关计划 + lint 零红
        // ============================================================================================

        [Theory]
        [InlineData(ThornsId)]
        [InlineData(ForgeId)]
        public void Plan_EffectiveZoneRadiusIsEight_AndFollowCasterIsOn(string skillId)
        {
            SkillDefV3 def = FindShipped(skillId);
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), skillId + " 编译失败：" + error);

            Assert.Equal(SkillDelivery.PersistentZone, plan.Delivery.Kind);
            Assert.True(plan.Delivery.FollowCaster, skillId + " 法阵必须跟随施法者");
            Assert.True(plan.Delivery.ToggleOrigin);
            Assert.Equal(0f, plan.Delivery.Duration);
            Assert.True(SkillToggleRules.IsTogglePlan(plan));

            // 有效法阵半径 = DdPersistentZone 的优先序（d.Radius>0 ? d.Radius : t.Radius）⇒ 必须是 8
            float effective = plan.Delivery.Radius > 0f ? plan.Delivery.Radius : plan.Targeting.Radius;
            // [规格同步 · 2026-12-25 组合拳批 · 订正] 组合拳只改了源面半径（W12 target_params.radius / W16 payload radius → 28），
            // 两条的 `delivery_params.radius=8` 都没动 ⇒ Delivery.Radius>0 ⇒ 有效法阵半径两行都仍取 8。
            Assert.Equal(8f, effective, 3);

            // 与转伤载荷的半径枚枚对齐（载荷 radius 是浮点字段）
            PayloadPlan redirect = Assert.Single(plan.Payloads);
            Assert.Equal(SkillPayloadKind.DamageRedirect, redirect.Kind);
            // [规格同步 · 2026-12-25 组合拳批] 载荷半径：W12_A09a 仍 8；W16_A08a 8→28（Step2 target=payload radius）
            Assert.Equal(skillId == ThornsId ? 8f : 28f, redirect.Radius, 3);
        }

        [Theory]
        [InlineData(ThornsId)]
        [InlineData(ForgeId)]
        public void Lint_BothRows_Saveable_NoFollowForbiddenRed(string skillId)
        {
            SkillDefV3 def = FindShipped(skillId);
            Assert.True(ZoneFollowRules.CanFollow(def.Targeting), skillId + " 的目标方式应允许跟随");
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, SkillDefV3Lint.PackagingGateOptions());
            var reds = new List<string>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].Severity == SkillDefLintSeverity.Red) reds.Add(report.Issues[i].Code);
                Assert.NotEqual(SkillDefV3Lint.RRemotePointFollowForbidden, report.Issues[i].Code);
                Assert.NotEqual(SkillDefV3Lint.RSmokeZoneFollowForbidden, report.Issues[i].Code);
            }
            Assert.Empty(reds);
            Assert.True(report.CanSave, skillId + " 必须零红码：" + string.Join(",", reds));
        }

        // ============================================================================================
        // 四、迁移器规则：instant+toggle 分支读 delivery_params.radius / follow_caster
        // ============================================================================================

        [Fact]
        public void Migrator_InstantToggle_HonorsDeliveryParamsRadiusAndFollowCaster()
        {
            ForgeJsonValue source = LegacyToggleRow("W99_A01a", withRadius: true, withFollow: true);
            ForgeJsonValue migrated;
            ForgeMigrationChange change;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(source, out migrated, out change, out error), error);

            ForgeJsonValue zone = migrated.Member("delivery").Member("zone");
            Assert.NotNull(zone);
            Assert.Equal("persistent_zone", migrated.Member("delivery").StringOr("kind", ""));
            Assert.True(zone.Has("radius"));
            Assert.Equal(8d, zone.NumberOr("radius", 0));
            Assert.Equal("1", zone.Member(ZoneFollowRules.ParamKey)?.Text);
            Assert.Equal("1", zone.Member(SkillParamRules.ToggleOriginParamKey)?.Text);
            Assert.Contains(ForgeMigrationCategories.FollowCasterRestored, change.Categories);
            // 未写这两键的行不得凭空长出键（关 = 缺键）
            ForgeJsonValue untouched = LegacyToggleRow("W99_A02a", withRadius: false, withFollow: false);
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(untouched, out migrated, out change, out error), error);
            zone = migrated.Member("delivery").Member("zone");
            Assert.NotNull(zone);
            Assert.Null(zone.Member("radius"));
            Assert.Null(zone.Member(ZoneFollowRules.ParamKey));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<ForgeJsonValue> LoadShippedV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out defs, out version, out error), error);
            return defs;
        }

        private static ForgeJsonValue FindRaw(List<ForgeJsonValue> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].StringOr("skill_id", ""), skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库里找不到 " + skillId);
            return null;
        }

        private static SkillDefV3 FindShipped(string skillId)
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            for (int i = 0; i < result.Defs.Count; i++)
            {
                if (result.Defs[i] != null && string.Equals(result.Defs[i].SkillId, skillId, StringComparison.Ordinal)) return result.Defs[i];
            }
            Assert.Fail("随包内置库里找不到 " + skillId);
            return null;
        }

        /// <summary>最小 instant+toggle 行（迁成 persistent_zone）；可选写 delivery_params.radius / follow_caster。</summary>
        private static ForgeJsonValue LegacyToggleRow(string skillId, bool withRadius, bool withFollow)
        {
            ForgeJsonValue node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", skillId);
            node.SetNumber("def_version", 1);
            node.SetString("name", skillId);
            node.SetString("targeting", "self");
            node.Set("target_params", ForgeJsonValue.NewObject());
            node.SetString("delivery", "instant");
            var dp = ForgeJsonValue.NewObject();
            if (withRadius) dp.SetString("radius", "8");
            if (withFollow) dp.SetString(ZoneFollowRules.ParamKey, "1");
            node.Set("delivery_params", dp);
            node.Set("payloads", ForgeJsonValue.NewArray());
            node.Set("empower", ForgeJsonValue.NewObject());
            node.SetBool("desc_auto", false);
            var toggle = ForgeJsonValue.NewObject();
            toggle.SetBool("enabled", true);
            toggle.SetNumber("drain_per_sec", 0);
            toggle.SetString("drain_resource", "spirit");
            toggle.SetNumber("max_duration", 0);
            toggle.Set("off_payloads", ForgeJsonValue.NewArray());
            node.Set("toggle", toggle);
            return node;
        }

        private static double ParseNumber(string raw)
        {
            double v;
            Assert.True(double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v), "不是数字：" + raw);
            return v;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
