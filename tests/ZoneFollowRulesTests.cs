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
    // ============================================================================================
    // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）离线锁
    //   A 组：Core 单源 ZoneFollowRules（CanFollow 转调远端引导圆心单源 / 清键幂等 / 计划层归一）
    //   B 组：SkillPrimitivePlan（FollowCaster 读侧 + RescaleDelivery 透传 + 远程选点归一 + 语法归属）
    //   C 组：描述生成器（跟随句 + 锚点句；非跟随行逐字不变）
    //   D 组：编辑器（meta 行 / 绑定 / 写侧值域 / 烟幕拒写 / 可见性 / 切目标自动清键两层入口）
    //   E 组：迁移器（v3 follow_caster=1 → v4 zone.follow_caster="1"；0/缺键不落键）
    //   F 组：数据锁（v4 10 条 zone.follow_caster="1"；W06_A06a 无键；v3 源 10 条）
    //   G 组：源码锁（DdPersistentZone 字段/贴位/烟幕兜底；计划层归一；RescaleDelivery 透传）
    // 本类只读静态表 + 自建定义，不挂 [Collection]（无进程级静态账本消费）。
    // ============================================================================================
    public sealed class ZoneFollowRulesTests
    {
        private const string ParamKey = "follow_caster";
        private static readonly string[] RestoredIds =
        {
            "W01_A05a", "W03_A08a", "W05_A03a", "W10_A05a", "W10_A05b", "W10_A05c",
            "W10_A05d", "W11_A04a", "W19_A05a", "W21_A08a",
            // 区域半径对齐 + 跟随施法者（2026-12-21）：两条 damage_redirect 开关域也跟随施法者
            "W12_A09a", "W16_A08a"
        };

        // ============================================================ A 组：Core 单源

        [Fact]
        public void Core_CanFollow_MatchesRemoteChannelSingleSource_AllTargetings()
        {
            foreach (SkillTargeting t in Enum.GetValues(typeof(SkillTargeting)))
            {
                Assert.Equal(RemoteChannelVisualRules.ChannelAnchorFollowsCaster(t), ZoneFollowRules.CanFollow(t));
            }
            // 拍板口径：『以玩家自己为释放中心』的 4 种可显示目标全部可跟随
            Assert.True(ZoneFollowRules.CanFollow(SkillTargeting.Self));
            Assert.True(ZoneFollowRules.CanFollow(SkillTargeting.EnemyFrontSingle));
            Assert.True(ZoneFollowRules.CanFollow(SkillTargeting.EnemyCircleSelf));
            Assert.True(ZoneFollowRules.CanFollow(SkillTargeting.AlliesRadius));
            // 远程选点不可跟随
            Assert.False(ZoneFollowRules.CanFollow(SkillTargeting.EnemyCirclePoint));
        }

        [Fact]
        public void Core_IsRemotePointFollowForbidden_Cases()
        {
            var on = new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "1" } };
            var off = new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "0" } };
            var none = new Dictionary<string, string>();
            Assert.True(ZoneFollowRules.IsRemotePointFollowForbidden(
                SkillDelivery.PersistentZone, on, SkillTargeting.EnemyCirclePoint));
            Assert.False(ZoneFollowRules.IsRemotePointFollowForbidden(
                SkillDelivery.PersistentZone, on, SkillTargeting.EnemyCircleSelf));
            Assert.False(ZoneFollowRules.IsRemotePointFollowForbidden(
                SkillDelivery.PersistentZone, off, SkillTargeting.EnemyCirclePoint));
            Assert.False(ZoneFollowRules.IsRemotePointFollowForbidden(
                SkillDelivery.PersistentZone, none, SkillTargeting.EnemyCirclePoint));
            Assert.False(ZoneFollowRules.IsRemotePointFollowForbidden(
                SkillDelivery.Instant, on, SkillTargeting.EnemyCirclePoint));
        }

        [Fact]
        public void Core_ClearIfNotAllowed_Idempotent()
        {
            var def = new SkillDefV3 { Delivery = SkillDelivery.PersistentZone, Targeting = SkillTargeting.EnemyCircleSelf };
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.False(ZoneFollowRules.ClearIfNotAllowed(def));       // 允许的目标：不动
            Assert.Equal("1", def.DeliveryParams[ZoneFollowRules.ParamKey]);

            def.Targeting = SkillTargeting.EnemyCirclePoint;
            Assert.True(ZoneFollowRules.ClearIfNotAllowed(def));        // 远程选点：删键
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
            Assert.False(ZoneFollowRules.ClearIfNotAllowed(def));       // 幂等
            Assert.False(ZoneFollowRules.ClearIfNotAllowed(null));

            // 按显式 targeting 判定（RebuildParamDictFor 用）
            var def2 = new SkillDefV3 { Delivery = SkillDelivery.PersistentZone, Targeting = SkillTargeting.EnemyCircleSelf };
            def2.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(ZoneFollowRules.ClearIfNotAllowed(def2, SkillTargeting.EnemyCirclePoint));
            Assert.False(def2.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
        }

        [Fact]
        public void Core_IsFollowOn_TrimsAndOnlyLiteralOne()
        {
            Assert.True(ZoneFollowRules.IsFollowOn(new Dictionary<string, string> { { ZoneFollowRules.ParamKey, " 1 " } }));
            Assert.True(ZoneFollowRules.IsFollowOn(new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "1" } }));
            Assert.False(ZoneFollowRules.IsFollowOn(new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "0" } }));
            Assert.False(ZoneFollowRules.IsFollowOn(new Dictionary<string, string> { { ZoneFollowRules.ParamKey, "true" } }));
            Assert.False(ZoneFollowRules.IsFollowOn(new Dictionary<string, string>()));
            Assert.False(ZoneFollowRules.IsFollowOn(null));
        }

        // ============================================================ B 组：SkillPrimitivePlan

        [Fact]
        public void Plan_FollowCaster_OnOff_AndRescalePassthrough()
        {
            SkillDefV3 on = ZoneDef(SkillTargeting.EnemyCircleSelf);
            on.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            SkillPrimitivePlan planOn = Compile(on);
            Assert.True(planOn.Delivery.FollowCaster);

            SkillDefV3 none = ZoneDef(SkillTargeting.EnemyCircleSelf);
            Assert.False(Compile(none).Delivery.FollowCaster);

            SkillDefV3 zero = ZoneDef(SkillTargeting.EnemyCircleSelf);
            zero.DeliveryParams[ZoneFollowRules.ParamKey] = "0";
            Assert.False(Compile(zero).Delivery.FollowCaster);

            // RescaleDelivery 透传：范围加成重建计划后 FollowCaster 不丢（漏传会被曲线吃掉）
            // （zone 行半径住 target_params ⇒ 看 Targeting.Radius 确实被范围加成放大，证 RescaleDelivery 真的重建过计划）
            SkillPrimitivePlan boosted = planOn.Boosted(SkillBoostKind.Radius, 2f, 0);
            Assert.True(boosted.Delivery.FollowCaster);
            Assert.True(boosted.Targeting.Radius > planOn.Targeting.Radius);
            // 治理钳制同一条 RescaleDelivery 承接串
            Assert.True(boosted.ClampedForGovernance(SkillGovernanceLimitValues.Defaults).Delivery.FollowCaster);
        }

        [Fact]
        public void Plan_RemotePointFollow_IsNormalizedToFalse()
        {
            // 旧分享码/手改存档带入「远程选点 + follow=1」⇒ 计划层归一为不跟随（§4.6）
            SkillDefV3 point = ZoneDef(SkillTargeting.EnemyCirclePoint);
            point.TargetParams["range"] = "12";
            point.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.False(Compile(point).Delivery.FollowCaster);

            // 可显示的 4 种目标 + cone/line 都保留 true
            foreach (SkillTargeting t in new[]
                     {
                         SkillTargeting.Self, SkillTargeting.EnemyFrontSingle,
                         SkillTargeting.EnemyCircleSelf, SkillTargeting.AlliesRadius
                     })
            {
                SkillDefV3 d = ZoneDef(t);
                d.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
                Assert.True(Compile(d).Delivery.FollowCaster, t + " 应允许跟随");
            }
        }

        [Fact]
        public void Plan_FollowCaster_OnlyAllowedOnPersistentZone_SyntaxLayer()
        {
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.PersistentZone, "duration=6;follow_caster=1", out map, out error), error);
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.Instant, "follow_caster=1", out map, out error));
            Assert.Contains(ParamKey, error);
            Assert.False(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.PersistentZone, "duration=6;follow_caster=true", out map, out error));
        }

        // ============================================================ C 组：描述生成器

        [Fact]
        public void Description_FollowSentence_OrderAndAnchor_NonFollowUnchanged()
        {
            // 跟随 + toggle：句序 = 锚点 → 生成持续区域（半径）→ duration → 跟随施法者移动 → 再按一次立即解散
            SkillDefV3 follow = ZoneDef(SkillTargeting.EnemyCircleSelf);
            follow.DeliveryParams["radius"] = "8";
            follow.DeliveryParams["tick_interval"] = "1";
            follow.DeliveryParams["toggle_origin"] = "1";
            follow.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            string fdesc = SkillForgeDescription.Generate(follow);
            Assert.Contains("以施法者为中心生成持续区域（半径 8 米），持续 6 秒，跟随施法者移动，再按一次立即解散", fdesc);
            Assert.True(fdesc.IndexOf("跟随施法者移动", StringComparison.Ordinal)
                        < fdesc.IndexOf("再按一次立即解散", StringComparison.Ordinal));

            // 非跟随同定义：区域句与旧版逐字一致（无「跟随施法者移动」、锚点仍「以自身为中心」）
            SkillDefV3 plain = ZoneDef(SkillTargeting.EnemyCircleSelf);
            plain.DeliveryParams["radius"] = "8";
            plain.DeliveryParams["tick_interval"] = "1";
            plain.DeliveryParams["toggle_origin"] = "1";
            string pdesc = SkillForgeDescription.Generate(plain);
            Assert.Contains("以自身为中心生成持续区域（半径 8 米），持续 6 秒，再按一次立即解散", pdesc);
            Assert.DoesNotContain("跟随施法者移动", pdesc);

            // follow 覆盖 enemy_circle_point 的锚点句（运行期跟随忽略瞄准点）
            SkillDefV3 pointFollow = ZoneDef(SkillTargeting.EnemyCirclePoint);
            pointFollow.TargetParams["range"] = "12";
            pointFollow.DeliveryParams["radius"] = "8";
            pointFollow.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            string pfdesc = SkillForgeDescription.Generate(pointFollow);
            Assert.Contains("以施法者为中心生成持续区域（半径 8 米），持续 6 秒，跟随施法者移动", pfdesc);
            Assert.Contains("跟随施法者移动", pfdesc);
        }

        // ============================================================ D 组：编辑器

        private const string ZoneLayer = "delivery.zone";

        [Fact]
        public void Editor_MetaRow_Definition()
        {
            ForgeFieldMeta meta = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryZone)
                .Single(m => m.Field == ZoneFollowRules.ParamKey);
            Assert.Equal(ForgeControlKind.Toggle, meta.Control);
            Assert.Equal("0", meta.Default);
            Assert.Equal("跟随施法者", meta.Label);
            Assert.Equal("delivery.common.kind = persistent_zone && target.kind != enemy_circle_point", meta.VisibleWhen);
            Assert.Contains("免费", meta.ScoreRule);
            string error;
            Assert.True(ForgeVisibleWhenEvaluator.CheckSyntax(ForgeFieldMetaTable.LayerDeliveryZone, meta.VisibleWhen, out error), error);
            // 第 9 行：追加在 toggle_origin 之后
            var zone = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerDeliveryZone);
            Assert.Equal(9, zone.Count);
            Assert.Equal("toggle_origin", zone[zone.Count - 2].Field);
            Assert.Equal(ZoneFollowRules.ParamKey, zone[zone.Count - 1].Field);

            // 绑定面：DeliveryParam 写 delivery_params.follow_caster
            ForgeLayerBinding b = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerDeliveryZone, ZoneFollowRules.ParamKey);
            Assert.NotNull(b);
            Assert.Equal(ForgeV3Slot.DeliveryParam, b.Slot);
            Assert.Equal(ZoneFollowRules.ParamKey, b.Key);
        }

        [Fact]
        public void Editor_WriteRead_ValueDomain()
        {
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            Assert.True(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "1"));
            Assert.Equal("1", def.DeliveryParams[ZoneFollowRules.ParamKey]);
            string read;
            Assert.True(ForgePanelLayerMap.TryRead(def, ZoneLayer, ZoneFollowRules.ParamKey, out read));
            Assert.Equal("1", read);

            // 其它值拒写（不改原值）
            Assert.False(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "7.5"));
            Assert.Equal("1", def.DeliveryParams[ZoneFollowRules.ParamKey]);

            // "0" ⇒ 删键（不留 "0" 死值）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "0"));
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
            Assert.False(ForgePanelLayerMap.TryRead(def, ZoneLayer, ZoneFollowRules.ParamKey, out read));

            // "" ⇒ 删键（幂等：无键再删仍 true）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, ""));
            Assert.False(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "true"));
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
        }

        [Fact]
        public void Editor_SmokeZone_CannotTurnOn_ButCanTurnOff()
        {
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            var smoke = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            smoke.Params["flag"] = SkillConcealRules.FlagSmokeConceal;
            def.Payloads.Add(smoke);

            // 开 ⇒ 拒写且不落键
            Assert.False(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "1"));
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));

            // 已有值的烟幕行仍可关（"0" / "" 无条件删键）
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, "0"));
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ZoneLayer, ZoneFollowRules.ParamKey, ""));

            // 非烟幕域：开 = 写 "1"
            SkillDefV3 clean = ZoneDef(SkillTargeting.EnemyCircleSelf);
            Assert.True(ForgePanelLayerMap.TryWrite(clean, ZoneLayer, ZoneFollowRules.ParamKey, "1"));
            Assert.Equal("1", clean.DeliveryParams[ZoneFollowRules.ParamKey]);
        }

        [Fact]
        public void Editor_Visibility_RemotePointHidesRow()
        {
            // 远程选点：行不显示
            SkillDefV3 point = ZoneDef(SkillTargeting.EnemyCirclePoint);
            Assert.DoesNotContain(ZoneFollowRules.ParamKey,
                ForgePanelLayerNav.FieldsOf(point, ForgeFieldMetaTable.LayerDeliveryZone).Select(m => m.Field));

            // 可显示的 4 种目标：显示
            foreach (SkillTargeting t in new[]
                     {
                         SkillTargeting.Self, SkillTargeting.EnemyFrontSingle,
                         SkillTargeting.EnemyCircleSelf, SkillTargeting.AlliesRadius
                     })
            {
                SkillDefV3 d = ZoneDef(t);
                Assert.Contains(ZoneFollowRules.ParamKey,
                    ForgePanelLayerNav.FieldsOf(d, ForgeFieldMetaTable.LayerDeliveryZone).Select(m => m.Field));
            }

            // 非 persistent_zone 不显示（即时投送）
            var instant = new SkillDefV3 { Delivery = SkillDelivery.Instant, Targeting = SkillTargeting.Self };
            Assert.DoesNotContain(ZoneFollowRules.ParamKey,
                ForgePanelLayerNav.FieldsOf(instant, ForgeFieldMetaTable.LayerDeliveryZone).Select(m => m.Field));
        }

        [Fact]
        public void Editor_TargetKindSwitch_AutoClearsKey_Entry1()
        {
            // 入口①：卡片内 target.kind 下拉（TryWriteTargetKind）
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerTarget, "kind", "enemy_circle_point"));
            Assert.Equal(SkillTargeting.EnemyCirclePoint, def.Targeting);
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));

            // 切到允许目标不删键
            SkillDefV3 keep = ZoneDef(SkillTargeting.EnemyCircleSelf);
            keep.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(ForgePanelLayerMap.TryWrite(keep, ForgeFieldMetaTable.LayerTarget, "kind", "allies_radius"));
            Assert.Equal("1", keep.DeliveryParams[ZoneFollowRules.ParamKey]);
            Assert.True(ForgePanelLayerMap.TryWrite(keep, ForgeFieldMetaTable.LayerTarget, "kind", "enemy_circle_point"));
            Assert.False(keep.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));

            // 写侧不按 targeting 拒写（远程选点也可写 "1" ⇒ 由行隐藏/清键/lint/运行期四道把守）
            SkillDefV3 point = ZoneDef(SkillTargeting.EnemyCirclePoint);
            Assert.True(ForgePanelLayerMap.TryWrite(point, ZoneLayer, ZoneFollowRules.ParamKey, "1"));
            Assert.Equal("1", point.DeliveryParams[ZoneFollowRules.ParamKey]);
        }

        [Fact]
        public void Editor_TopLevelTargetingSwitch_AutoClearsKey_Entry2()
        {
            // 入口②：顶层 Select 路（SetValue + RebuildParamDictFor）
            SkillDefV3 def = ZoneDef(SkillTargeting.EnemyCircleSelf);
            def.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(SkillForgeFieldAccess.SetValue(def, "targeting", "enemy_circle_point"));
            SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_circle_point");
            Assert.False(def.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));

            // 无键时幂等不抛
            SkillDefV3 empty = ZoneDef(SkillTargeting.EnemyCircleSelf);
            Assert.True(SkillForgeFieldAccess.SetValue(empty, "targeting", "enemy_circle_point"));
            SkillForgeEditing.RebuildParamDictFor(empty, SkillForgeCardKind.Targeting, "enemy_circle_point");
            Assert.False(empty.DeliveryParams.ContainsKey(ZoneFollowRules.ParamKey));

            // 允许目标不删
            SkillDefV3 keep = ZoneDef(SkillTargeting.EnemyCircleSelf);
            keep.DeliveryParams[ZoneFollowRules.ParamKey] = "1";
            Assert.True(SkillForgeFieldAccess.SetValue(keep, "targeting", "enemy_circle_self"));
            SkillForgeEditing.RebuildParamDictFor(keep, SkillForgeCardKind.Targeting, "enemy_circle_self");
            Assert.Equal("1", keep.DeliveryParams[ZoneFollowRules.ParamKey]);
        }

        // ============================================================ E 组：迁移器

        [Fact]
        public void Migrator_FollowCaster_RestoresZoneMember_OrOmitsOnOff()
        {
            // =1 ⇒ delivery.zone.follow_caster = "1" + 类别标记 FollowCasterRestored
            ForgeJsonValue on = LegacyZone("W98_A01a", "1");
            ForgeJsonValue migrated;
            ForgeMigrationChange change;
            string error;
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(on, out migrated, out change, out error), error);
            ForgeJsonValue zone = migrated.Member("delivery").Member("zone");
            Assert.NotNull(zone);
            ForgeJsonValue f = zone.Member(ZoneFollowRules.ParamKey);
            Assert.NotNull(f);
            Assert.Equal("1", f.Text);
            Assert.Contains(ForgeMigrationCategories.FollowCasterRestored, change.Categories);

            // ="0" ⇒ 不落键（关 = 缺键）
            ForgeJsonValue off = LegacyZone("W98_A02a", "0");
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(off, out migrated, out change, out error), error);
            zone = migrated.Member("delivery").Member("zone");
            Assert.NotNull(zone);
            Assert.Null(zone.Member(ZoneFollowRules.ParamKey));

            // 缺键 ⇒ 不落键
            ForgeJsonValue none = LegacyZone("W98_A03a", null);
            Assert.True(ForgeSkillMigrator.TryMigrateDefinition(none, out migrated, out change, out error), error);
            zone = migrated.Member("delivery").Member("zone");
            Assert.NotNull(zone);
            Assert.Null(zone.Member(ZoneFollowRules.ParamKey));
        }

        // ============================================================ F 组：数据锁

        [Fact]
        public void Data_V4_ExactlyTwelveZoneFollowRows_NoSmokeFollow()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            List<ForgeJsonValue> defs;
            int version;
            string error;
            Assert.True(ForgeSkillJson.TryParseLibrary(text, out defs, out version, out error), error);
            Assert.Equal(1562, defs.Count);

            int followed = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ForgeJsonValue d in defs)
            {
                string id = d.StringOr("skill_id", "");
                ForgeJsonValue delivery = d.Member("delivery");
                ForgeJsonValue zone = delivery != null ? delivery.Member("zone") : null;
                ForgeJsonValue f = zone != null ? zone.Member(ZoneFollowRules.ParamKey) : null;
                if (RestoredIds.Contains(id))
                {
                    Assert.NotNull(f);
                    Assert.Equal("1", f.Text);
                    seen.Add(id);
                    followed++;
                }
                else
                {
                    Assert.Null(f);
                }
            }
            Assert.Equal(12, followed);
            Assert.Equal(RestoredIds.Length, seen.Count);
            // W06_A06a 烟雾：拍板不恢复（无键）
            Assert.DoesNotContain("W06_A06a", seen);
            // 原文级：v4 全文恰 12 处 follow_caster 键（无 "0" 死值）
            Assert.Equal(12, CountOccurrences(text, "\"follow_caster\""));
        }

        [Fact]
        public void Data_V3Source_TwelveRowsCarryFollowCasterOne()
        {
            string path = Path.Combine(RepoRoot(), "dev", "migration", "skill_baseline_v3.json");
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            Assert.Equal(12, CountOccurrences(text, "\"follow_caster\""));
            Assert.Equal(12, CountOccurrences(text, "\"follow_caster\":\"1\""));
        }

        // ============================================================ G 组：源码锁

        [Fact]
        public void SourceLock_Components_FieldInitSpawnGuardAndUpdatePlace()
        {
            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.Contains("private bool _followCaster;", components);
            Assert.Contains("_followCaster = followCaster && !HasSmokeConcealPayload();", components);
            Assert.Contains("[ZoneFollow] 烟幕域禁止跟随（smoke_zone_follow_forbidden）；已忽略 follow_caster=1", components);
            Assert.Contains("if (!d.FollowCaster && t.Kind == SkillTargeting.EnemyCirclePoint)", components);
            Assert.Contains("transform.position = _ctx.Caster.transform.position;", components);
            Assert.Contains("public bool ProbeFollowCaster { get { return _followCaster; } }", components);

            // 贴位顺序：ShouldDespawn 早退之后、ShouldSuspend 挂起之前
            int despawn = components.IndexOf("DdEntityLifecycleRules.ShouldDespawn(", StringComparison.Ordinal);
            int place = components.IndexOf("transform.position = _ctx.Caster.transform.position;", StringComparison.Ordinal);
            int suspend = components.IndexOf("bool suspended = DdEntityLifecycleRules.ShouldSuspend(CasterDistanceMeters());", StringComparison.Ordinal);
            Assert.True(despawn >= 0 && place > despawn && suspend > place);

            // dd_fields 探针列（只读）
            string console = ReadSource("src", "ConsoleCommands.cs");
            Assert.Contains("+ \" follow=\" + ProbeFormatRules.BoolToken(z.ProbeFollowCaster)", console);
        }

        [Fact]
        public void SourceLock_Plan_NormalizationAndRescalePassThrough()
        {
            string plan = ReadSource("src", "Core", "SkillPrimitivePlan.cs");
            Assert.Contains("public readonly bool FollowCaster;", plan);
            Assert.Contains("IsFlagOn(map, ZoneFollowRules.ParamKey) && ZoneFollowRules.CanFollow(targeting)", plan);
            Assert.Contains("d.FollowCaster);", plan);
            Assert.Contains("TryBuildDelivery(row.Delivery, deliveryParams, targeting.Kind, out delivery, out error)", plan);
            // 语义单源：C35 禁 lint 字面量（另见 DeliveryExclusiveOwnershipTests）
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.DoesNotContain("\"" + ParamKey + "\"", lint);
        }

        // ============================================================ 辅助

        private static SkillDefV3 ZoneDef(SkillTargeting targeting)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_ZONE_FOLLOW",
                WuhunId = "W01",
                Name = "区域跟随探针",
                School = "强攻",
                Enabled = true,
                Targeting = targeting,
                Delivery = SkillDelivery.PersistentZone,
                Cd = 5f,
                CostSpirit = 10f,
            };
            // 各目标形态的最小合法参数集（self 不接受任何 target_params）
            if (targeting == SkillTargeting.Self)
            {
                def.DeliveryParams["radius"] = "5";
            }
            else if (targeting == SkillTargeting.EnemyFrontSingle)
            {
                def.TargetParams["angle"] = "45";
                def.TargetParams["range"] = "8";
            }
            else
            {
                def.TargetParams["radius"] = "5";
                if (targeting == SkillTargeting.EnemyCirclePoint) def.TargetParams["range"] = "12";
            }
            def.DeliveryParams["duration"] = "6";
            def.DeliveryParams["tick_interval"] = "1";
            var dmg = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            dmg.Params["scale"] = "1";
            dmg.Params["type"] = "slash";
            def.Payloads.Add(dmg);
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), def.SkillId + " 编译失败：" + error);
            return plan;
        }

        private static ForgeJsonValue LegacyZone(string skillId, string followCaster)
        {
            ForgeJsonValue node = ForgeJsonValue.NewObject();
            node.SetString("type", "active");
            node.SetString("skill_id", skillId);
            node.SetNumber("def_version", 1);
            node.SetString("name", skillId);
            node.SetString("targeting", "enemy_circle_self");
            var tp = ForgeJsonValue.NewObject();
            tp.SetString("radius", "5");
            node.Set("target_params", tp);
            node.SetString("delivery", "persistent_zone");
            var dp = ForgeJsonValue.NewObject();
            dp.SetString("duration", "6");
            if (followCaster != null) dp.SetString(ZoneFollowRules.ParamKey, followCaster);
            node.Set("delivery_params", dp);
            node.Set("payloads", ForgeJsonValue.NewArray());
            node.Set("empower", ForgeJsonValue.NewObject());
            node.SetBool("desc_auto", false);
            return node;
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
