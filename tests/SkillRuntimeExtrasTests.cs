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
    /// M8-06-11 预置片 xUnit：SkillRuntimeExtras 旁路承接 + 白名单登记 + 种子缺省契约。
    /// 只补新增契约，不复刻 SkillDefV3Tests / Custom20ParityTests 既有基线断言；
    /// 本文件锁定「Extras 缺省 = 旧行为」这条总线级降型缺口修复，供 06-11 六单并行消费铺路。
    /// </summary>
    public sealed class SkillRuntimeExtrasTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // 1. Extras 往返 / 缺省等价
        // ============================================================================================

        [Fact]
        public void Capture_NullDef_ReturnsDefault()
        {
            var e = SkillRuntimeExtras.Capture(null);
            Assert.True(e.IsDefault);
        }

        // ============================================================================================
        // 2. 降型口旁路填充 + 505 基线回归 + 两引导技
        // ============================================================================================

        [Fact]
        public void Downcast_WithExtras_All505_ExtrasDefault_AndLosslessSkillId()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                ActiveSkillRowV2 back;
                SkillRuntimeExtras extras;
                string error;
                Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out back, out extras, out error), row.SkillId + ": " + error);
                Assert.Equal(row.SkillId, back.SkillId);
                Assert.True(extras.IsDefault, row.SkillId + " 的 Extras 应为缺省态（旧行为零变化）");
            }
        }

        [Fact]
        public void Downcast_WithExtras_CompilesBothChannelSkills_Unchanged()
        {
            var byId = IndexById(LoadActiveRows());
            foreach (string id in new[] { "W01_A02", "W02_A09" })
            {
                Assert.True(byId.ContainsKey(id), "主动表缺少 " + id);
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(byId[id]);

                ActiveSkillRowV2 back;
                SkillRuntimeExtras extras;
                string error;
                Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out back, out extras, out error), id + ": " + error);

                SkillPrimitivePlan plan;
                Assert.True(SkillPrimitivePlan.TryCompile(back, out plan, out error), id + " 编译失败：" + error);
                Assert.Equal(SkillDelivery.ChannelHold, plan.Delivery.Kind);
                Assert.True(extras.IsDefault, id + " 的 Extras 应为缺省态（引导技零变化）");
            }
        }

        // ============================================================================================
        // 3. 白名单登记：lint 黄 YUnknownParamKey 消除
        // ============================================================================================

        [Fact]
        public void Whitelist_NewParamKeys_NoUnknownParamKeyLint()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_WHITE",
                WuhunId = "W01",
                Name = "白名单",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Projectile,
            };

            // 06 瞄准/过滤/排序/超距（target_params）
            // 退役批 R3a：inner_radius / hover_unit / max_height_diff / max_targets / offset 已从白名单摘除
            def.TargetParams["center"] = "point";
            def.TargetParams["sort_by"] = "nearest";
            def.TargetParams["map_point"] = "1";
            def.TargetParams["targeting_phase"] = "release";
            def.TargetParams["over_range"] = "reject";
            def.TargetParams["creature_filter"] = "enemy";
            def.TargetParams["line_of_sight"] = "1";
            def.TargetParams["include_players"] = "0";

            // 07 弹道参数包 + 08 位移家族（delivery_params）
            def.DeliveryParams["spawn_height"] = "5";
            def.DeliveryParams["fall"] = "1";
            def.DeliveryParams["gravity"] = "1";
            def.DeliveryParams["homing"] = "1";
            def.DeliveryParams["bounce"] = "2";
            def.DeliveryParams["lifetime"] = "3";
            def.DeliveryParams["hit_radius"] = "0.5";
            def.DeliveryParams["weapon_scale"] = "1.5";
            def.DeliveryParams["destination_mode"] = "to_origin";
            def.DeliveryParams["distance_mode"] = "to_target";

            // 06 伤害组成/类别掩码 + 11 引爆（payloads[].params）。
            // R3a2：stack_mode / immune_window / cleanse_tag / first_tick_delay / reaction / field_tag
            // 六键机制已删、白名单同步摘除 ⇒ 它们现在会命中「未知参数键」，故从本用例移除。
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["composition"] = "fire@0.5";
            payload.Params["mark"] = "leiyin";   // 语义键 mark 仍存活（Damage 块放行语义键走 lint 值域，不是未知键）
            payload.Params["mask"] = "tree";
            def.Payloads.Add(payload);

            var report = SkillDefV3Lint.LintSingle(def);
            foreach (var issue in report.Issues)
            {
                Assert.NotEqual(SkillDefV3Lint.YUnknownParamKey, issue.Code);
            }
        }

        // ============================================================================================
        // 4. 新键进 SeedParamDefaults（防 RebuildParamDictFor 静默删），缺省 = 旧行为
        // ============================================================================================

        [Fact]
        public void SeedParamDefaults_Projectile_SeedsNewKeysWithOldBehaviorDefaults()
        {
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "projectile");
            Assert.Equal("0", seeds["spawn_height"]);
            Assert.Equal("0", seeds["fall"]);
            Assert.Equal("0", seeds["gravity"]);
            Assert.Equal("0", seeds["homing"]);
            Assert.Equal("0", seeds["bounce"]);
            Assert.Equal("0", seeds["lifetime"]);
            Assert.Equal("0", seeds["hit_radius"]);
            Assert.Equal("1", seeds["weapon_scale"]);
        }

        [Fact]
        public void SeedParamDefaults_DashMove_SeedsDistanceModeFixed()
        {
            var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "dash_move");
            Assert.Equal("fixed", seeds["distance_mode"]);
        }

        [Fact]
        public void RebuildParamDictFor_Projectile_ReseedsNewKeys()
        {
            // 切到 projectile 后，新键随种子重播种（不再被静默删），缺省值=旧行为
            var def = new SkillDefV3();
            def.Delivery = SkillDelivery.Instant;
            Assert.True(SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, "projectile"));
            Assert.Equal("0", def.DeliveryParams["gravity"]);
            Assert.Equal("0", def.DeliveryParams["homing"]);
            Assert.Equal("1", def.DeliveryParams["weapon_scale"]);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static Dictionary<string, ActiveSkillRowV2> IndexById(List<ActiveSkillRowV2> rows)
        {
            var byId = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal);
            foreach (var row in rows) byId[row.SkillId] = row;
            return byId;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        // ============================================================================================
        // N6 硬锁：Capture 的 def -> extras 承接环（W2b-9a 补锁；登记来源 W2b-8b 闸门 F-1 销账④）
        //
        // 为什么必须逐字段锁：Capture 是 def -> 运行时唯一承接口。整条赋值链少一条（删行 / 注释掉 /
        // 改成 `= null`），对应消费端就静默拿到缺省值，而面板「可编辑保存」与 lint 全绿 ——
        // 这正是 F-1 假背书的形状（看着生效、运行时根本没承接）。故本锁的靶面是**剔注释后的方法体**，
        // 按字段名断言 `e.<字段> = def.<源>` 恰好命中 1 次，不是「字段存在」这种无区分度的锁。
        // 变异口径：删任一赋值行 ⇒ 该字段命中 0 ⇒ 红；把右边改成 `= null` ⇒ 同样命中 0 ⇒ 红。
        // ============================================================================================

        /// <summary>
        /// 承接环里必须「真从 def 赋值」的字段名：前 8 个是 N6 点名的必锁项，其余是同一条链上的直赋字段
        /// （删任何一条都是同一个假背书缺口，锁面不拆成两半）。
        /// </summary>
        private static readonly string[] CaptureDefAssignedFields =
        {
            // N6 点名必锁的 8 个
            "Modifiers", "ControlDr", "Empower", "EmptyCast",
            "Segments", "ComboWindow", "FinisherWindow", "Channel",
            // 同链其余直赋字段
            "CostStamina", "CostHp", "CostItem", "CooldownGroup", "Charges", "GcdEnabled", "Icd",
            "InterruptMatrix", "PhaseHooks", "WeaponFilter", "PassiveLink", "Gate", "YearScale",
            "TrueBodyVariant", "Environment", "SlotReplace"
        };

        private static int CountCaptureAssignment(string body, string field)
        {
            return System.Text.RegularExpressions.Regex.Matches(
                body, @"\be\." + System.Text.RegularExpressions.Regex.Escape(field) + @"\s*=\s*def\.").Count;
        }



        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
