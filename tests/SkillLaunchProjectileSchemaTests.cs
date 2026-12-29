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
    /// melee-empower-qi **S1 片**：第 12 种载荷 `launch_projectile`（发射投射物）的 schema 面。
    ///
    /// 口径切分（spec §8-S1，2026-12-05）：
    ///  - 本片只交 **schema**：枚举/wire 名、全局+per-kind 键白名单、语法层值域、符号键族、中文标签、
    ///    真下拉、落种、预算折入、lint 组合语义四条 + 临时「未接线」黄、文档登记节；
    ///  - S2 接线后执行端已有分支（本文件含正向接线锁）；S5a（2026-12-17）恢复 launch 运行期后从
    ///    4c8d08fa^ 取回本文件并适配当代 API：只恢复仍属现役面的用例（schema/值域/编辑器/预算/可编译/
    ///    参数包）；旧 per-kind 键集快照（后批扩键已漂）与四条已删 combo lint 码用例不复原（登记待后续单）。
    ///
    /// 本文件按「参数四链」（白名单 → 解析 → 消费 → 种子/UI）逐环锁，外加预算折入与「schema 全链可编译」。
    /// </summary>
    public sealed class SkillLaunchProjectileSchemaTests
    {
        private const string WireName = "launch_projectile";

        // ============================================================================================
        // ① 枚举与 wire 名：第 12 项、既有序数/线名零漂移（spec §6#1）
        // ============================================================================================

        [Fact]
        public void S1_PayloadKind_IsTwelfth_AndFirstElevenOrdinalsAndWireNamesAreUnchanged()
        {
            // C 波 S4（C3）起第 13 种载荷（damage_redirect）、C 波 S6（C6/C7）第 14/15 种（foot_platform / air_jump）均已在尾部追加，总数 15；
            // 本用例仍只钉「前 11 项序数/wire 不动 + 本片自己那一位」，不随尾部追加而改口径。
            // 片 4a-2：第 16 种载荷 execute 追加在尾部，总数 15 → 16；片 4a-1R execute 退役 ⇒ 回 **15**。
            Assert.Equal(15, Enum.GetValues(typeof(SkillPayloadKind)).Length);
            Assert.Equal(15, SkillV2Enums.PayloadKindNames.Count);

            // 前 11 项：序数 + wire 名逐一钉死（M8-09 summon / M8-R3-c teleport_targets 一字不动）
            string[] first11 =
            {
                "damage", "dot", "heal_resource", "apply_buff", "apply_debuff", "cleanse",
                "break_terrain", "set_cooldown_or_flag", "ally_damage_share", "summon", "teleport_targets"
            };
            for (int i = 0; i < first11.Length; i++)
            {
                Assert.Equal(first11[i], SkillV2Enums.PayloadKindNames[i]);
                var kind = (SkillPayloadKind)i;
                Assert.Equal(i, (int)kind);
                Assert.Equal(first11[i], SkillV2Enums.ToWire(kind));
                SkillPayloadKind parsed;
                Assert.True(SkillV2Enums.TryParsePayloadKind(first11[i], out parsed));
                Assert.Equal(kind, parsed);
            }

            // 第 12 项（追加在尾部；JSON/CSV 全走 wire 名 ⇒ 无整数持久化风险）
            Assert.Equal(WireName, SkillV2Enums.PayloadKindNames[11]);
            Assert.Equal(11, (int)SkillPayloadKind.LaunchProjectile);
            Assert.Equal(WireName, SkillV2Enums.ToWire(SkillPayloadKind.LaunchProjectile));
            SkillPayloadKind roundTrip;
            Assert.True(SkillV2Enums.TryParsePayloadKind(WireName, out roundTrip));
            Assert.Equal(SkillPayloadKind.LaunchProjectile, roundTrip);
            // 大小写/空白口径：解析器 trim，大小写敏感（与其它 wire 名同口径）
            Assert.False(SkillV2Enums.TryParsePayloadKind("Launch_Projectile", out roundTrip));

            // C 波 · S6：第 14/15 项追加在尾部（foot_platform / air_jump；S456 合并后 damage_redirect 占第 13 项），且旧 13 项一字未动
            Assert.Equal("damage_redirect", SkillV2Enums.PayloadKindNames[12]);
            Assert.Equal("foot_platform", SkillV2Enums.PayloadKindNames[13]);
            Assert.Equal("air_jump", SkillV2Enums.PayloadKindNames[14]);
            Assert.Equal(13, (int)SkillPayloadKind.FootPlatform);
            Assert.Equal(14, (int)SkillPayloadKind.AirJump);

            // 片 4a-1R（尘裁决二 / B4）：第 16 项 execute 载荷 **退役**（处决并入 damage 块属性）
            Assert.Equal(15, SkillV2Enums.PayloadKindNames.Count);
            SkillPayloadKind executeRoundTrip;
            Assert.False(SkillV2Enums.TryParsePayloadKind("execute", out executeRoundTrip));
        }

        // ============================================================================================
        // ② per-kind 白名单快照：新 kind 精确 16 枚；既有 11 kind 键集一字不动（spec §6#3）
        //    合并订正：main 机制补齐波 M5-part0 给 apply_buff 加了 attack_charges ⇒ 该格按并集更新，
        //    其余 10 kind 键集仍一字不动（launch 的 16 枚不含 attack_charges，两波零串味）。
        // ============================================================================================
        [Fact]
        public void S1_ForbiddenKeys_AreRejectedByPerKindWhitelist()
        {
            // spec §3.1.2「禁写键」：写了由 per-kind 白名单直接拒红（零新 lint 码）
            string[] forbidden =
            {
                "suppress_vanilla_ms", "tempo_scale", "tempo_duration", "fall", "gravity", "homing",
                "bounce", "lifetime", "spawn_height", "splash_radius", "spread_deg", "field_finisher"
            };
            foreach (string key in forbidden)
            {
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.LaunchProjectile, key),
                    key + " 不应被 launch_projectile 消费（禁写键）");
                if (Contains(SkillParamRules.PayloadParamKeys, key))
                {
                    // 全局白名单里已登记（delivery/damage 域用）⇒ 语法层必须报「不接受参数」
                    string error;
                    Assert.False(SkillParamRules.TryValidatePayload(Spec(key, "1"), out error), key + " 应被拒");
                    Assert.Contains("不接受参数 '" + key + "'", error);
                }
            }
        }

        [Fact]
        public void S1_GlobalKeyRegistry_HasNoFourWayOverlap()
        {
            // 数值/开关/枚举/符号四口径互斥（direction/pattern/prefab 与投送域同名键共用名不共用口径）
            Assert.Empty(SkillParamRules.SelfCheck());
            Assert.True(SkillParamRules.IsNumericParamKey(SkillLaunchParams.MinDistanceKey));
            Assert.True(SkillParamRules.IsNumericParamKey("speed"));
            Assert.True(SkillParamRules.IsNumericParamKey("distance"));
            Assert.True(SkillParamRules.IsFlagParamKey("pierce"));
            Assert.False(SkillParamRules.IsNumericParamKey("pierce"));
            Assert.False(SkillParamRules.IsNumericParamKey(SkillLaunchParams.DirectionKey));
            Assert.False(SkillParamRules.IsFlagParamKey(SkillLaunchParams.DirectionKey));
            foreach (string key in new[]
                     {
                         SkillLaunchParams.DirectionKey, SkillLaunchParams.MinDistanceKey, "speed", "distance",
                         "pierce", "pattern", "prefab"
                     })
            {
                Assert.Contains(key, SkillParamRules.PayloadParamKeys);
            }
        }

        // ============================================================================================
        // ③ 语法层值域：每条款至少一红一绿（判据单源 SkillLaunchProjectileRules 的常量/闭集）
        // ============================================================================================

        [Theory]
        [InlineData("direction", "auto")]
        [InlineData("direction", "h")]
        [InlineData("direction", "v")]
        [InlineData("direction", "d")]
        [InlineData("direction", "u")]
        [InlineData("direction", "t")]
        [InlineData("direction", "r")]
        [InlineData("direction", "x")]
        [InlineData("speed", "1")]
        [InlineData("speed", "20")]
        [InlineData("speed", "60")]
        [InlineData("distance", "0.1")]
        [InlineData("distance", "12")]
        [InlineData("distance", "40")]
        [InlineData("min_distance", "0")]
        [InlineData("min_distance", "1.5")]
        [InlineData("min_distance", "5")]
        [InlineData("radius", "0.1")]
        [InlineData("radius", "1.2")]
        [InlineData("radius", "12")]
        [InlineData("count", "1")]
        [InlineData("count", "8")]
        [InlineData("count", "16")]
        [InlineData("pierce", "0")]
        [InlineData("pierce", "1")]
        [InlineData("pattern", "crescent")]
        [InlineData("pattern", "lance")]
        [InlineData("prefab", "staff_fireball_projectile")]
        public void S1_ValueDomain_GreenSamples(string key, string value)
        {
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(Spec(key, value), out error), key + "=" + value + " 应放行：" + error);
        }

        [Theory]
        [InlineData("direction", "H")]          // 闭集大小写敏感（大写不是合法码）
        [InlineData("direction", "z")]          // 闭集外
        [InlineData("direction", "horizontal")] // 闭集外
        [InlineData("speed", "0")]              // [1,60] 下限外（0 = 原地不动）
        [InlineData("speed", "0.5")]
        [InlineData("speed", "61")]
        [InlineData("distance", "0")]           // (0,40] 下限开区间
        [InlineData("distance", "41")]
        [InlineData("min_distance", "-0.1")]
        [InlineData("min_distance", "6")]
        [InlineData("radius", "0")]
        [InlineData("radius", "12.5")]
        [InlineData("count", "0")]
        [InlineData("count", "17")]
        [InlineData("count", "2.5")]            // 整数键
        [InlineData("pierce", "2")]             // 只认 0/1
        [InlineData("pierce", "true")]
        [InlineData("pattern", "linear")]       // 那是投送域五值，载荷域只认 crescent/lance
        [InlineData("pattern", "Crescent")]     // 闭集大小写敏感
        [InlineData("prefab", "not_a_vanilla_projectile")]
        public void S1_ValueDomain_RedSamples(string key, string value)
        {
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(Spec(key, value), out error), key + "=" + value + " 应被拒");
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void S1_ValueDomain_ChoicesAreFromTheSingleSource()
        {
            // 合法值清单文案单源（lint/语法层报错都用它）；词表本身在 SkillLaunchProjectileRules
            Assert.Equal(8, SkillLaunchProjectileRules.DirectionWireNames.Count);
            Assert.Equal("auto, h, v, d, u, t, r, x", SkillLaunchProjectileRules.DirectionWireList);
            Assert.Equal(2, SkillLaunchProjectileRules.PatternWireNames.Count);
            Assert.Equal("crescent, lance", SkillLaunchProjectileRules.PatternWireList);

            string error;
            Assert.False(SkillParamRules.TryValidatePayload(Spec("direction", "z"), out error));
            Assert.Contains(SkillLaunchProjectileRules.DirectionWireList, error);
            Assert.False(SkillParamRules.TryValidatePayload(Spec("pattern", "linear"), out error));
            Assert.Contains(SkillLaunchProjectileRules.PatternWireList, error);
            // prefab 值域复用投送域同一张表（报错文案里带白名单建议）
            Assert.False(SkillParamRules.TryValidatePayload(Spec("prefab", "nope_not_here"), out error));
            Assert.Contains("prefab", error);
        }

        [Fact]
        public void S1_SyntaxLayer_ParsesTheWholePayloadList()
        {
            // 端到端：`kind:k=v,k=v` 列表解析（含方向码/造型/造型引用），且写 uppercase 会被语法层先拒
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamRules.TryParsePayloads(
                "damage:scale=1;launch_projectile:direction=r,count=6,speed=24,pattern=lance",
                out payloads, out error), error);
            Assert.Equal(2, payloads.Count);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, payloads[1].Kind);

            Assert.False(SkillParamRules.TryParsePayloads("launch_projectile:direction=H", out payloads, out error));
            Assert.False(SkillParamRules.TryParsePayloads("launch_projectile:direction=z", out payloads, out error));
            Assert.Contains("direction", error);
        }

        // ============================================================================================
        // ④ lint 组合语义四码：红绿对（每码至少一红一绿）+ S2 撤黄的负向验
        // ============================================================================================

        [Fact]
        public void S2_Lint_NotWiredYellowIsGone_AndExecutorHasTheBranch()
        {
            // S2 撤黄验：出现该 kind **不再**出任何「未接线」告警（先例 = teleport_targets）
            var withLaunch = DefWithLaunch(new Dictionary<string, string> { { "direction", "h" } });
            var report = SkillDefV3Lint.LintSingle(withLaunch);
            Assert.DoesNotContain(report.Issues, i => i.Code == "launch_projectile_not_wired");
            Assert.DoesNotContain(report.Issues, i => i.Code == "teleport_targets_not_wired");

            // 执行端**已接**分支（S1 的负向锁已反转为正向接线断言，防「撤黄但没接」的假绿）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("case SkillPayloadKind.LaunchProjectile:", executor);
            Assert.Contains("SkillLaunchProjectileRuntime.Execute(ctx, p);", executor);

            // 常量/实现/文案三块**不留尸体**（与 teleport_targets 撤黄同口径：源码标识符 + 本地化键）
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.DoesNotContain("YLaunchProjectileNotWired", lint);
            Assert.DoesNotContain("CheckLaunchProjectileNotWired", lint);
            string localization = ReadSource("src", "Core", "Localization.cs");
            Assert.DoesNotContain("forge_launch_projectile_not_wired", localization);
        }
        // ============================================================================================
        // ⑤ 预算折入：launch 单发 = 同参 damage；只有 r 按 count 倍；其它方向（含 x）恒 1 发（spec §6#11 / §9-R11）
        // ============================================================================================

        [Fact]
        public void S1_Budget_LaunchSingleShotEqualsSameParamsDamage()
        {
            var damageDef = DefWithLaunch(null);
            damageDef.Payloads.Clear();
            damageDef.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            damageDef.Payloads[0].Params["scale"] = "2";

            var launchDef = DefWithLaunch(new Dictionary<string, string> { { "direction", "h" }, { "scale", "2" } });

            float damage = SkillForgeBudget.Estimate(damageDef).Damage;
            float launch = SkillForgeBudget.Estimate(launchDef).Damage;
            Assert.Equal(damage, launch);
            Assert.True(launch > 0f);
        }

        [Fact]
        public void S1_Budget_OnlyRingFoldsByCount_CrossAndOtherDirectionsStaySingle()
        {
            var single = DefWithLaunch(new Dictionary<string, string> { { "direction", "h" }, { "scale", "1" } });
            var ring = DefWithLaunch(new Dictionary<string, string>
                { { "direction", "r" }, { "count", "4" }, { "scale", "1" } });
            var cross = DefWithLaunch(new Dictionary<string, string>
                { { "direction", "x" }, { "count", "2" }, { "scale", "1" } });

            float one = SkillForgeBudget.Estimate(single).Damage;
            // 2026-12-22 伤害当量池：launch D = scale×shots 并入统一当量池（共享一次免费档，不再每发各吃一次免费档）。
            // ring：scale 1 × count 4 = 4 当量 ⇒ (4−1)×4 = 12 分（旧口径 one(0)×4 = 0 不再成立）。
            float ringCost = SkillForgeBudget.Estimate(ring).Damage;
            Assert.Equal(SkillForgeIntegralRules.DamageEquivalentCost(4f), ringCost, 3);
            Assert.Equal(12f, ringCost, 3);
            Assert.NotEqual(one * 4f, ringCost, 3);
            // X = 一道剑气（单弹体双网格，命中只判一次）⇒ 预算恒按 1 发计（spec §9-R11；写了 count 也不乘）
            Assert.Equal(one, SkillForgeBudget.Estimate(cross).Damage);

            // 非 r 写了 count 也不按倍数折入（运行时不消费；lint 另有红）
            var ignored = DefWithLaunch(new Dictionary<string, string>
                { { "direction", "v" }, { "count", "4" }, { "scale", "1" } });
            Assert.Equal(one, SkillForgeBudget.Estimate(ignored).Damage);
        }

        [Fact]
        public void S1_Budget_BaselineRowsHaveNoLaunch_AndTheirScoresAreUntouched()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                foreach (var spec in row.Payloads)
                {
                    Assert.NotEqual(SkillPayloadKind.LaunchProjectile, spec.Kind);
                    Assert.False(spec.Params.Has(SkillLaunchParams.DirectionKey),
                        row.SkillId + " 的基线 payload 不应带 direction（该键在 payload 域是 0 存量）");
                    Assert.False(spec.Params.Has(SkillLaunchParams.MinDistanceKey),
                        row.SkillId + " 的基线 payload 不应带 min_distance（该键在 payload 域是 0 存量）");
                }
                // 预算链对基线行照常算得出分（新分支对无 launch 的定义是构造性 no-op）
                Assert.True(SkillForgeBudget.Score(SkillDefV3Migrator.FromActiveRowV2(row)).HasValue);
            }
        }

        // ============================================================================================
        // ⑥ 落种 / 标签 / 真下拉 / 外放 schema（编辑器与文档登记面）
        // ============================================================================================

        [Fact]
        public void S1_Editor_SeedsDirectionAuto_OnAddAndOnKindSwitch()
        {
            // 新建效果块：launch 无必需键，但落一枚语义种子 direction=auto
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.LaunchProjectile));
            Assert.Equal(SkillLaunchParams.DirectionAuto,
                def.Payloads[0].Params[SkillLaunchParams.DirectionKey]);
            Assert.Empty(PayloadRequiredKeys.ForKind(SkillPayloadKind.LaunchProjectile));

            // 落种后的定义可直接过语法层（不会「新建就编译失败」）
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.LaunchProjectile, MapOf(def.Payloads[0].Params), ""), out error), error);

            // 切 kind：从 damage 换成 launch ⇒ 新 kind 不消费的旧键（suppress_vanilla_ms）被清、
            // 共享伤害键（scale）保留、direction 种上
            var def2 = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def2, SkillPayloadKind.Damage));
            def2.Payloads[0].Params["scale"] = "2";
            def2.Payloads[0].Params["suppress_vanilla_ms"] = "200";
            System.Collections.Generic.IList<string> removed;
            Assert.True(SkillForgeEditing.SetPayloadKind(def2, 0, SkillPayloadKind.LaunchProjectile, out removed));
            Assert.Contains("suppress_vanilla_ms", removed);
            Assert.False(def2.Payloads[0].Params.ContainsKey("suppress_vanilla_ms"));
            Assert.Equal("2", def2.Payloads[0].Params["scale"]);   // scale 是 launch 放行的共享伤害键，必须保留
            Assert.Equal(SkillLaunchParams.DirectionAuto, def2.Payloads[0].Params[SkillLaunchParams.DirectionKey]);

            // 添加行预填与落种同源（钮上显示 = 提交值，防「看 A 得 B」）
            Assert.Equal(SkillLaunchParams.DirectionAuto,
                SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.LaunchProjectile, SkillLaunchParams.DirectionKey));
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Damage, SkillLaunchParams.DirectionKey));

            // 非本 kind 的键仍被硬拒（per-kind 放行单源）
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.NotConsumedByKind,
                SkillForgeEditing.TryAddPayloadParam(def2, 0, "fall", "1"));
        }

        [Fact]
        public void S1_Editor_LabelsAndDropdowns()
        {
            // 种类中文
            Assert.Equal("发射投射物", SkillForgeFieldLabels.PayloadKind(WireName));
            // 参数键中文（N19 全量中文锁对本 kind 新键同样成立）
            Assert.Equal("方向", SkillForgeFieldLabels.ParamKey(SkillLaunchParams.DirectionKey));
            Assert.Equal("贴脸免判距离", SkillForgeFieldLabels.ParamKey(SkillLaunchParams.MinDistanceKey));
            Assert.NotEqual(SkillLaunchParams.DirectionKey, SkillForgeFieldLabels.ParamKey(SkillLaunchParams.DirectionKey));

            // 方向码中文（spec §3.1.10 定稿词表）
            Assert.Equal("跟随动作", SkillForgeFieldLabels.LaunchDirection("auto"));
            Assert.Equal("水平横斩", SkillForgeFieldLabels.LaunchDirection("h"));
            Assert.Equal("垂直竖劈", SkillForgeFieldLabels.LaunchDirection("v"));
            Assert.Equal("斜（\\）", SkillForgeFieldLabels.LaunchDirection("d"));
            Assert.Equal("斜（/）", SkillForgeFieldLabels.LaunchDirection("u"));
            Assert.Equal("直刺", SkillForgeFieldLabels.LaunchDirection("t"));
            Assert.Equal("环形扩散", SkillForgeFieldLabels.LaunchDirection("r"));
            Assert.Equal("交叉双发", SkillForgeFieldLabels.LaunchDirection("x"));
            // 词表外原样回退（显示层不崩不吞信息，与 ProjectilePattern 同口径）
            Assert.Equal("zz", SkillForgeFieldLabels.LaunchDirection("zz"));

            // 造型中文：载荷域两值；投送域五值口径不变（同一个 pattern 键按 kind 分供）
            Assert.Equal("枪尖", SkillForgeFieldLabels.ParamValue("pattern", "lance"));
            Assert.Equal("月牙", SkillForgeFieldLabels.ParamValue("pattern", "crescent"));
            Assert.Equal("直线", SkillForgeFieldLabels.ParamValue("pattern", "linear"));

            // 真下拉：direction 恒八值；pattern 按 kind 分供
            var directions = SkillForgeEditing.ParamEnumOptions(SkillLaunchParams.DirectionKey);
            Assert.NotNull(directions);
            Assert.Equal(SkillLaunchProjectileRules.DirectionWireNames.ToArray(), directions.ToArray());
            var launchPatterns = SkillForgeEditing.ParamEnumOptions("pattern", SkillPayloadKind.LaunchProjectile);
            Assert.Equal(new[] { "crescent", "lance" }, launchPatterns.ToArray());
            var deliveryPatterns = SkillForgeEditing.ParamEnumOptions("pattern");
            Assert.Equal(SkillV2Enums.ProjectilePatternNames.ToArray(), deliveryPatterns.ToArray());

            // 参数行候选：只给本 kind 放行的键（S5a 适配：R4a 删 secondary_type/secondary_ratio 后 16 → 14 枚）
            var candidates = SkillForgeEditing.PayloadParamKeyCandidates(SkillPayloadKind.LaunchProjectile);
            Assert.Equal(14, candidates.Count);
            Assert.Contains(SkillLaunchParams.DirectionKey, candidates);
            Assert.Contains(SkillLaunchParams.MinDistanceKey, candidates);
            Assert.DoesNotContain("suppress_vanilla_ms", candidates);
            Assert.DoesNotContain("fall", candidates);
        }

        [Fact]
        public void S1_ExternalSchema_ContainsTheNewValue()
        {
            string json = SkillSchemaExporter.BuildSchemaJson();
            Assert.Contains("launch_projectile", json);

            // 字段元数据的 kind 枚举同源（payloads[].kind 用 PayloadKindNames 生成）
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("payloads[].kind", out meta));
            var control = SkillForgeFieldControls.BuildControl(meta, "damage");
            Assert.Contains(WireName, control.Options);
            // C 波 S4（C3）：第 13 项 damage_redirect 也进同一张枚举表（选项数 = 载荷种类数）
            // 片 4a-1R：第 16 项 execute 退役（16 → 15）
            Assert.Equal(15, control.Options.Count);
            // C 波 · S6：新两值也在同一张下拉表里
            Assert.Contains("foot_platform", control.Options);
            Assert.Contains("air_jump", control.Options);
            Assert.DoesNotContain("execute", control.Options);
        }

        // ============================================================================================
        // ⑦ 全链可编译 + JSON 往返（schema 先行片的「可进池」验收）
        // ============================================================================================

        [Fact]
        public void S1_DefinitionCompilesThroughRuntimePlan()
        {
            var def = DefWithLaunch(new Dictionary<string, string>
            {
                { "direction", "r" }, { "count", "6" }, { "speed", "24" }, { "distance", "10" },
                { "min_distance", "1" }, { "radius", "1.2" }, { "pierce", "1" },
                { "pattern", "crescent" }, { "prefab", "staff_fireball_projectile" },
                { "scale", "1.5" }, { "type", "slash" }
            });

            ActiveSkillRowV2 row;
            SkillRuntimeExtras extras;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out extras, out error), error);

            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            var launchPlan = plan.Payloads.Single(p => p.Kind == SkillPayloadKind.LaunchProjectile);
            Assert.Equal(6, launchPlan.Count);
            Assert.Equal(1.2f, launchPlan.Radius, 3);
        }

        [Fact]
        public void S1_DefinitionEntersThePool_AndLintsWithoutAnyNotWiredYellow()
        {
            // 进池口径（Core 侧可得的最强证据链）：序列化 → 投稿载荷校验（注册表入口）→ 解析回定义 → lint 可保存
            var def = DefWithLaunch(new Dictionary<string, string>
            {
                { "direction", "auto" }, { "scale", "1.2" }, { "type", "slash" }
            });
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillRegistrySubmitRules.TryValidatePayload(json, out back, out error), error);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, back.Payloads[0].Kind);

            var report = SkillDefV3Lint.LintSingle(back);
            Assert.True(report.CanSave);                  // 黄字不拦保存（绿=可存/黄=可存+标注/红=拦截）
            Assert.Equal(0, report.RedCount);
            // S2：执行端已接 ⇒ 旧临时黄永久退场。
            // S5a 适配：四条 launch 组合 lint 码在同批 4c8d08fa 一起被删（不属本次运行期恢复范围）⇒
            // 不再断言 YLaunchAnyFilterRangedNote。
            Assert.DoesNotContain(report.Issues, i => i.Code == "launch_projectile_not_wired");
        }

        [Fact]
        public void S1_JsonRoundTrip_KeepsKindAndParams()
        {
            var def = DefWithLaunch(new Dictionary<string, string>
            {
                { "direction", "r" }, { "count", "2" }, { "min_distance", "0.5" }, { "pattern", "lance" }
            });
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains(WireName, json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(SkillPayloadKind.LaunchProjectile, back.Payloads[0].Kind);
            Assert.Equal("r", back.Payloads[0].Params[SkillLaunchParams.DirectionKey]);
            Assert.Equal("2", back.Payloads[0].Params["count"]);
            Assert.Equal("0.5", back.Payloads[0].Params[SkillLaunchParams.MinDistanceKey]);
            Assert.Equal("lance", back.Payloads[0].Params["pattern"]);
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(back.Payloads[0].Kind, MapOf(back.Payloads[0].Params), ""), out error), error);
        }

        // ============================================================================================
        // ⑧ 参数包：缺省 / 钳制 / 脏值 / 常量（S2 运行时的入参契约）
        // ============================================================================================

        [Fact]
        public void S1_Params_DefaultsMatchTheContract()
        {
            SkillLaunchParams p = SkillLaunchParams.Parse(new Dictionary<string, string>());
            Assert.True(p.IsDefault);
            Assert.False(p.Dirty);
            Assert.Equal("auto", p.Direction);
            Assert.Equal(SkillLaunchParams.DefaultSpeed, p.Speed);
            Assert.Equal(SkillLaunchParams.DefaultDistance, p.Distance);
            Assert.Equal(SkillLaunchParams.DefaultMinDistance, p.MinDistance);
            Assert.Equal(SkillLaunchParams.DefaultRadius, p.Radius);
            Assert.Equal(SkillLaunchParams.DefaultRingCount, p.Count);
            Assert.True(p.Pierce);
            Assert.Equal("", p.Pattern);
            Assert.Equal("", p.Prefab);
            Assert.Equal("", p.PrefabRaw);

            // spec §3.1.2 缺省值逐数字锁（改值 = 改锁 = 显式拍板）
            Assert.Equal(20f, SkillLaunchParams.DefaultSpeed);
            Assert.Equal(60f, SkillLaunchParams.MaxSpeed);
            Assert.Equal(1f, SkillLaunchParams.MinSpeed);
            Assert.Equal(12f, SkillLaunchParams.DefaultDistance);
            Assert.Equal(40f, SkillLaunchParams.MaxDistance);
            Assert.Equal(1.5f, SkillLaunchParams.DefaultMinDistance);
            Assert.Equal(5f, SkillLaunchParams.MaxMinDistance);
            Assert.Equal(1.2f, SkillLaunchParams.DefaultRadius);
            Assert.Equal(SkillProjectileExtras.MaxHitRadius, SkillLaunchParams.MaxRadius);
            Assert.Equal(8, SkillLaunchParams.DefaultRingCount);
            Assert.Equal(16, SkillLaunchParams.MaxRingCount);
            Assert.Equal(4, SkillLaunchParams.MaxLaunchesPerHit);
            Assert.Equal("h", SkillLaunchProjectileRules.FallbackDirection);
        }

        [Fact]
        public void S1_Params_ClampAndDirtyDirection()
        {
            // 正向越界 ⇒ 钳到边界
            var clamped = SkillLaunchParams.Parse(Map("speed", "999", "distance", "999", "min_distance", "99", "radius", "99", "count", "99"));
            Assert.False(clamped.Dirty);
            Assert.Equal(SkillLaunchParams.MaxSpeed, clamped.Speed);
            Assert.Equal(SkillLaunchParams.MaxDistance, clamped.Distance);
            Assert.Equal(SkillLaunchParams.MaxMinDistance, clamped.MinDistance);
            Assert.Equal(SkillLaunchParams.MaxRadius, clamped.Radius);
            Assert.Equal(SkillLaunchParams.MaxRingCount, clamped.Count);

            // 负值 / 0 射程 / 0 半径 / 非数字 / 闭集外 / 非 0-1 pierce / 非整数 count ⇒ 脏值（运行时拒发射）
            Assert.True(SkillLaunchParams.Parse(Map("speed", "-1")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("distance", "0")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("radius", "0")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("speed", "abc")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("direction", "z")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("pattern", "linear")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("pierce", "2")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("count", "2.5")).Dirty);
            Assert.True(SkillLaunchParams.Parse(Map("count", "0")).Dirty);

            // min_distance=0 是合法「关闭」，不算脏值
            Assert.False(SkillLaunchParams.Parse(Map("min_distance", "0")).Dirty);
            // prefab 白名单外**不算脏值**（运行时回退程序化造型 + 日志，不拒发射）
            var badPrefab = SkillLaunchParams.Parse(Map("prefab", "nope_not_here"));
            Assert.False(badPrefab.Dirty);
            Assert.True(badPrefab.HasRejectedPrefab);
            Assert.Equal("nope_not_here", badPrefab.PrefabRaw);
            Assert.Equal("", badPrefab.Prefab);
        }

        [Fact]
        public void S1_Params_CountConsumptionAndBudgetShotCount()
        {
            var ring = SkillLaunchParams.Parse(Map("direction", "r", "count", "3"));
            Assert.True(ring.ConsumesCount);
            Assert.Equal(3, ring.BudgetShotCount);

            var horizontal = SkillLaunchParams.Parse(Map("direction", "h", "count", "3"));
            Assert.False(horizontal.ConsumesCount);
            Assert.Equal(1, horizontal.BudgetShotCount);

            // X = 一道剑气（单弹体双网格、命中只判一次）⇒ 不消费 count，预算恒 1 发（spec §9-R11）
            var cross = SkillLaunchParams.Parse(Map("direction", "x", "count", "3"));
            Assert.False(cross.ConsumesCount);
            Assert.Equal(1, cross.BudgetShotCount);
            Assert.Equal(1, SkillLaunchProjectileRules.BudgetShotCount(Map("direction", "x", "count", "3")));

            // 脏值的预算弹数按 1 发（运行时也不发射，不虚高）
            Assert.Equal(1, SkillLaunchProjectileRules.BudgetShotCount(Map("direction", "r", "count", "abc")));

            Assert.True(SkillLaunchProjectileRules.IsCountConsumingDirection("r"));
            Assert.False(SkillLaunchProjectileRules.IsCountConsumingDirection("x"));   // X 不消费 count（12-05 晚修正）
            Assert.False(SkillLaunchProjectileRules.IsCountConsumingDirection("auto"));
        }

        [Fact]
        public void S1_Params_KeyConstantsAreTheWireNames()
        {
            Assert.Equal("direction", SkillLaunchParams.DirectionKey);
            Assert.Equal("speed", SkillLaunchParams.SpeedKey);
            Assert.Equal("distance", SkillLaunchParams.DistanceKey);
            Assert.Equal("min_distance", SkillLaunchParams.MinDistanceKey);
            Assert.Equal("radius", SkillLaunchParams.RadiusKey);
            Assert.Equal("count", SkillLaunchParams.CountKey);
            Assert.Equal("pierce", SkillLaunchParams.PierceKey);
            Assert.Equal("pattern", SkillLaunchParams.PatternKey);
            // prefab 与投送域同一个键名（同一张值域表，禁第二份词表）
            Assert.Equal(SkillVanillaProjectileCatalog.ParamKey, SkillLaunchParams.PrefabKey);
            Assert.Equal("prefab", SkillLaunchParams.PrefabKey);

            string normalized;
            Assert.True(SkillLaunchProjectileRules.TryParseDirection("auto", out normalized));
            Assert.Equal("auto", normalized);
            Assert.False(SkillLaunchProjectileRules.TryParseDirection("Auto", out normalized));
            Assert.False(SkillLaunchProjectileRules.TryParseDirection("", out normalized));
            Assert.True(SkillLaunchProjectileRules.TryParsePattern("lance", out normalized));
            Assert.Equal("lance", normalized);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static bool Contains(IReadOnlyList<string> list, string key)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) dict[pairs[i]] = pairs[i + 1];
            return SkillParamMap.FromDictionary(dict, "");
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return SkillParamMap.FromDictionary(dict, sb.ToString());
        }

        private static SkillPayloadSpec Spec(string key, string value)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal) { { key, value } };
            return new SkillPayloadSpec(SkillPayloadKind.LaunchProjectile, Map(dict), key + "=" + value);
        }

        private static SkillParamMap Map(Dictionary<string, string> dict)
        {
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return SkillParamMap.FromDictionary(dict, sb.ToString());
        }

        /// <summary>一份能过 LintSingle 的最小主动技（Instant + 单 launch 块；params 可空 = 全缺省）。</summary>
        private static SkillDefV3 DefWithLaunch(Dictionary<string, string> launchParams)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_MELEE_QI_LAUNCH",
                WuhunId = "W01",
                Name = "剑气发射",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                // S5a 适配：当代语法有「严·双必须红门」（cd>0 且 有代价）⇒ 探针补 CD 5 + 魂力 10
                Cd = 5f,
                CostSpirit = 10f,
            };
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.LaunchProjectile };
            if (launchParams != null)
            {
                foreach (var kv in launchParams) payload.Params[kv.Key] = kv.Value;
            }
            def.Payloads.Add(payload);
            return def;
        }

        /// <summary>赋能定义：delivery=empower + attack_payload 指定 kind + weapon_filter 指定档。</summary>
        private static SkillDefV3 EmpowerDef(SkillDefWeaponFilter filter, SkillPayloadKind attackKind)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_MELEE_QI_EMPOWER",
                WuhunId = "W01",
                Name = "剑气赋能",
                School = "强攻",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Empower,
            };
            def.WeaponFilter = new SkillDefWeaponFilterV3 { Filter = filter };
            var attack = new SkillDefPayloadV3 { Kind = attackKind };
            if (attackKind == SkillPayloadKind.LaunchProjectile)
            {
                attack.Params[SkillLaunchParams.DirectionKey] = "h";
            }
            else
            {
                attack.Params["scale"] = "1";
            }
            def.Empower = new SkillDefEmpowerV3 { WindowTime = 5f, AttackPayload = attack };
            // 主载荷给一个干净的 damage 块（赋能的主载荷施放时照发；与 attack_payload 互不干扰）
            var main = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            main.Params["scale"] = "1";
            def.Payloads.Add(main);
            return def;
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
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
