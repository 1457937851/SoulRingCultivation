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
    /// M8-11 refine#3 缺口回补 xUnit（闸门 16801/17688）：
    ///  G1 mask 两断（per-kind 白名单 + 执行端真传参）+ 缺省 All 基线零变化；
    ///  G2 六键四链（白名单→解析→消费→种子/UI）逐键断链断言 + lint 值域红 + 下拉词表单源 + 中文值 + 种子缺省。
    /// </summary>
    public sealed class BuffSemanticsChainTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        // ============================================================================================
        // G1① mask 解析链：per-kind 白名单不再拒写，且真的落进 PayloadPlan
        // ============================================================================================

        [Fact]
        public void Mask_BreakTerrain_AcceptedByPerKindWhitelist()
        {
            // 此前 mask 只在全局 PayloadParamKeys，per-kind 缺失 → 写了必被 CheckWhitelist 拒
            var spec = Payload("break_terrain:radius=5,mask=tree");
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(spec, out error), error);
        }

        [Fact]
        public void Mask_BreakTerrain_ParsedIntoPlan()
        {
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5",
                SkillDelivery.Instant, "",
                "break_terrain:radius=5,mask=tree");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            PayloadPlan p = FindPayload(plan, SkillPayloadKind.BreakTerrain);
            Assert.True(p.HasTerrainMask);
            Assert.Equal(SkillTerrainMask.Tree, p.TerrainMask);
        }

        [Fact]
        public void Mask_Absent_DefaultsToAll_LegacyZeroChange()
        {
            // 缺省 = All = 旧行为（球内树/石/矿全吃）：Plan 层必须 HasTerrainMask=false 且值仍为 All
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5",
                SkillDelivery.Instant, "",
                "break_terrain:radius=5");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            PayloadPlan p = FindPayload(plan, SkillPayloadKind.BreakTerrain);
            Assert.False(p.HasTerrainMask);
            Assert.Equal(SkillTerrainMask.All, p.TerrainMask);
            Assert.Equal(1f, p.TerrainMult);       // mult 缺省 1 也不变
        }

        [Fact]
        public void Mask_InvalidValue_Rejected()
        {
            var spec = Payload("break_terrain:radius=5,mask=volcano");
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(spec, out error));
            Assert.Contains("mask", error);
        }

        // ============================================================================================
        // G1② 调用点断言（解析≠消费防复发）：源码级确认 DamageTerrain 真的收到了 p.TerrainMask
        // ============================================================================================

        [Fact]
        public void Executor_PassesTerrainMaskToDamageTerrain()
        {
            string src = ReadSource("src/SkillPayloadExecutor.cs");
            int method = src.IndexOf("private static int ExecuteBreakTerrain(", StringComparison.Ordinal);
            Assert.True(method >= 0, "找不到 ExecuteBreakTerrain");

            int call = src.IndexOf("SkillTargetProvider.DamageTerrain(", method, StringComparison.Ordinal);
            Assert.True(call > method, "ExecuteBreakTerrain 里找不到 DamageTerrain 调用点");

            // 1) 掩码从 payload 计划取（解析≠消费防复发）：赋值表达式必须读 p.TerrainMask 且保留 All 缺省
            string body = src.Substring(method, call - method);
            Assert.Contains("SkillTerrainMask mask = ", body);
            Assert.Contains("p.HasTerrainMask", body);
            Assert.Contains("p.TerrainMask", body);
            Assert.Contains("SkillTerrainMask.All", body);

            // 2) 该局部变量真的进了调用实参（不是算完就丢）
            int end = src.IndexOf(';', call);
            Assert.True(end > call);
            string callText = src.Substring(call, end - call);
            Assert.Contains("mask", callText);
            Assert.Contains("p.TypeRaw", callText);
        }

        // ============================================================================================
        // G2 链② 解析：六个语义键在对应 payload 种类上通过 per-kind 白名单
        // ============================================================================================

        // ============================================================================================
        // G2① lint 值域：错值红 + 人话（词表单源 PayloadSemanticsKeys）
        // ============================================================================================

        [Fact]
        public void Lint_Mark_NonIdentifier_Red()
        {
            var report = SkillDefV3Lint.LintSingle(DefWithPayloadParams("mark", "lei:3"));
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        // ============================================================================================
        // G2② 真下拉：值域单源（编辑器下拉 == lint 词表 == 运行期解析词表）
        // ============================================================================================

        // ============================================================================================
        // G2④ 枚举值中文（FieldLabels）
        // ============================================================================================

        // ============================================================================================
        // G2③ 种子：R3a2 后语义键只剩 mark，其正确种子是「不落键」（空表）
        // ============================================================================================

        [Fact]
        public void Seeds_LegacyDefaultsMatchRuntimeDefaults()
        {
            var seeds = SkillForgeEditing.SeedPayloadSemanticDefaults();
            // 五键（stack_mode/immune_window/cleanse_tag/first_tick_delay/reaction）机制已删；
            // 唯一存活键 mark 的缺省就是「未启用」⇒ 整张种子表为空。
            Assert.Empty(seeds);

            var keys = SkillForgeEditing.SeedPayloadSemanticKeys();
            Assert.Equal(PayloadSemanticsKeys.All.OrderBy(k => k, StringComparer.Ordinal), keys);
            Assert.Equal(new[] { "mark" }, keys);
        }

        [Fact]
        public void Seeds_PayloadParamsSurviveTargetingRebuild()
        {
            // RebuildParamDictFor 只重建 target/delivery 两字典：payload 语义键不存在被静默删的路径
            var def = new SkillDefV3
            {
                SkillId = "CUST_REBUILD",
                WuhunId = "W01",
                Name = "重建",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["mark"] = "leiyin";
            def.Payloads[0].Params["scale"] = "1.5";
            def.TargetParams["radius"] = "5";

            bool changed = SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, "enemy_circle_self");
            Assert.True(changed);
            Assert.Equal("leiyin", def.Payloads[0].Params["mark"]);
            Assert.Equal("1.5", def.Payloads[0].Params["scale"]);
        }

        // ============================================================================================
        // G3 四链自检矩阵：白名单 → 解析 → 消费 → 种子/UI 逐键 grep（断链即红）
        // ============================================================================================

        [Theory]
        [InlineData("mark")]
        [InlineData("mask")]
        public void FourChain_EveryKeyHasAllFourLinks(string key)
        {
            // 链① 白名单：全局 + per-kind（至少一个种类放行）
            Assert.Contains(key, SkillParamRules.PayloadParamKeys);
            Assert.True(AllowedBySomeKind(key), key + " 未被任何 payload 种类的 per-kind 白名单放行（解析链断）");

            // 链② 解析：键进语义层/lint 口径（符号键走值域单源；数值键走数值键单源）
            bool symbolic = PayloadSemanticsKeys.IsSymbolicKey(key) || key == "mask";
            bool numeric = SkillParamRules.IsNumericParamKey(key);
            Assert.True(symbolic || numeric, key + " 既不在符号键集也不在数值键集（lint 无法校验）");

            // 链③ 消费：运行期有读取点（源码级）
            Assert.True(ConsumedAtRuntime(key), key + " 找不到运行期消费点（解析≠消费）");

            // 链④ 种子/UI：语义键有缺省定义或中文标签；下拉键有词表
            if (PayloadSemanticsKeys.IsSemanticKey(key))
            {
                Assert.False(string.IsNullOrEmpty(SkillForgeFieldLabels.ParamKey(key)));
                // R3a2：语义键只剩 mark，其缺省 = 不落键 ⇒ 无「旧行为字面量」可验
                Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue(key));
            }
            else
            {
                Assert.NotNull(SkillForgeEditing.ParamEnumOptions(key)); // mask 是枚举式 → 必须有下拉
                Assert.False(string.IsNullOrEmpty(SkillForgeFieldLabels.ParamKey(key)));
            }
        }

        // ============================================================================================
        // 28 单 C22 · 键完备性守卫：per-kind 放行矩阵逐格断言（真源不手写第二份放行表）
        //   真源 = src/Core/SkillV2Enums.cs 里 SkillParamRules.AllowedPayloadKeys，对外两个出口：
        //     ① 声明：SkillParamRules.IsPayloadKeyConsumedByKind(kind,key)；
        //     ② 行为：SkillParamRules.TryValidatePayload → CheckWhitelist（拒红句式固定）。
        //   本组逐格拿 ② 对 ①（660 格 = 55 键 × 12 kind），再钉 3 个总数与 R1b 语义锚点：
        //   任一键在任一 kind 被增删，总数/锚点必红，逼施工者显式登记期望（此前 AnyPerKindAllows
        //   是「错误文案不含键名就算放行」的启发式，新键漏登记照样全绿）。
        // ============================================================================================

        [Fact]
        public void PayloadKeyMatrix_EveryGlobalKeyIsAllowedByAtLeastOneKind()
        {
            // 键域 = 全局 payload 白名单（新键必须先登记进这里，才谈得上 per-kind 放行）
            var keys = new List<string>(SkillParamRules.PayloadParamKeys);
            // 46 键（M8-R3-c/D6 新增 `destination_mode`；M8-R4-d/C16 新增 `mark_blast_flat`/`mark_blast_scale`）；
            // 47 键（v3.2 第 2 步新增 `base` 属性源）；48 键（m13 新增 `unit` 召唤真单位）；
            // 55 键（melee-empower-qi S1 新增 launch_projectile 的 direction/min_distance/speed/distance/
            //   pierce/pattern/prefab 七枚）；
            // 56 键（机制补齐波批 1 · M5-part0 新增载荷域 `attack_charges` 核销次数；
            //   与投送域 `charges` 同名不同义，只被 apply_buff 放行）；
            // 61 键（机制补齐波批 3 · S2 新增 flat / stagger_flat / shield_max_cap /
            //   crowd_scale_pct / crowd_max_pct；`type` 是既有键的新 per-kind 放行，不增计数）；
            // 63 键（C 波 S3 · C8 新增 blink_distance / blink_pierce；只归 apply_buff 里的 hit_immune 块）；
            // 66 键（C 波 S2 · C1 新增 on_lethal_heal_pct / on_lethal_cleanse / on_lethal_cd_s；只归 apply_buff）
            // 68 键（C 波 S4 · C3 新增 redirect_mode / self_take_pct；只归 damage_redirect）
            // 74 键（C 波 S6 · C6/C7 新增 platform_mode / platform_thickness / descend_speed /
            //   air_jump_count / air_jump_spirit / air_jump_up_speed；归 foot_platform / air_jump）
            // 74 → 75（治疗箭持续领域片 · spec ③ 新增 `zone_duration`，只归 heal_resource）
            // 75 → 77（片 4a-2 · A2 新增 `hp_threshold` / `multiplier`，只归 execute）
            // 77 → 75（片 4a-1R：execute 载荷 kind 退役 ⇒ 这两枚键不再是 v3 payload 键；
            //   处决属性住 v4 damage 块，由适配器出料前剥掉，v3 语法面保持原样）
            // 75 → 64（legacy 退役批 R3a2：payload16 十一枚死键摘出全局表——
            //   cleanse_tag/first_tick_delay/immune_window/reaction/stack_mode/falloff/field_tag/
            //   field_finisher/overflow/shatter/shatter_radius；secondary_*/suppress_vanilla_ms/tempo_*
            //   五枚因 active CSV 各 1 行仍留口，故只减 11）
            // 本行变动 = 有新键登记 → 必须同时复核下面矩阵与 per-kind 键数表
            // 64 → **59**（legacy 退役批 R4a：secondary_type / secondary_ratio / suppress_vanilla_ms /
            //   tempo_scale / tempo_duration 五枚 CSV 留口键随 CSV 改写（12 行）与白名单摘除**真删**）
            Assert.Equal(59, keys.Count);
            Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());

            var orphans = new List<string>();
            foreach (string key in keys)
            {
                if (!AllowedBySomeKind(key)) orphans.Add(key);
            }
            Assert.True(orphans.Count == 0,
                "这些全局 payload 键没有被任何效果块 per-kind 放行（登记了但写了必被拒 = 死键）："
                + string.Join(", ", orphans));
        }

        [Fact]
        public void PayloadKeyMatrix_PerKindKeyCounts_AreRegistered()
        {
            // 每个 kind 的放行键数（= 登记完备性锁）：任何 kind 里增/删一键，这里必红。
            // 期望值是「计数」而非「第二份放行表」——具体哪些键逐格由下一条 484 格矩阵对真源验。
            var expected = new Dictionary<SkillPayloadKind, int>
            {
                // v3.2 第 2 步：damage/dot 各 +1（`base` 属性源键）
                // 批 3 · S2：damage 16 → 18（+flat/+stagger_flat）、dot 17 → 18（+flat）
                // R3a2：damage 18 → 14（−reaction/−falloff/−field_tag/−field_finisher；
                //   secondary_* / suppress_vanilla_ms / tempo_* 五枚**留口仍在表内**，故只减 4）
                // R4a：damage 14 → 9（−secondary_type/−secondary_ratio/−suppress_vanilla_ms/−tempo_scale/−tempo_duration）
                { SkillPayloadKind.Damage, 9 },
                // R3a2：dot 18 → 13（−first_tick_delay/−reaction/−falloff/−field_tag/−field_finisher）
                // R4a：dot 13 → 8（同 damage 五枚真删）
                { SkillPayloadKind.Dot, 8 },
                // 治疗箭持续领域片：7 → 8（+zone_duration）；R3a2：8 → 5（−overflow/−refresh/−duration）
                { SkillPayloadKind.HealResource, 5 },
                // M5-part0：`attack_charges` 只归 apply_buff（15 → 16）
                // 批 3 · S2：apply_buff 16 → 19（+shield_max_cap/+crowd_scale_pct/+crowd_max_pct）
                // C 波 S3 · C8：apply_buff 19 → 21（+blink_distance/+blink_pierce）
                // C 波 S2 · C1：apply_buff 21 → 24（+on_lethal_heal_pct/+on_lethal_cleanse/+on_lethal_cd_s）
                // R3a2：apply_buff 24 → 17（−stack_mode/−immune_window/−cleanse_tag/−shatter/−shatter_radius/−field_tag/−field_finisher）
                { SkillPayloadKind.ApplyBuff, 17 },
                // 批 3 · S2：apply_debuff 10 → 11（既有键 `type` 的新 per-kind 放行）
                // 片 4a-2：11 → 12（Q15 `scale` 解析放行；dot 幅度消费归 4c-1）
                // R3a2：apply_debuff 12 → 9（−immune_window/−field_tag/−field_finisher）
                { SkillPayloadKind.ApplyDebuff, 9 },
                // R3a2：cleanse 4 → 3（−cleanse_tag）
                { SkillPayloadKind.Cleanse, 3 },
                { SkillPayloadKind.BreakTerrain, 4 },
                // B 波 D 片：`duration` 进 set_cooldown_or_flag（世界钩子/障碍窗时长载体；6 → 7）
                { SkillPayloadKind.SetCooldownOrFlag, 7 },
                { SkillPayloadKind.AllyDamageShare, 3 },
                // m13：`unit` 只被 summon 消费（5 → 6）
                { SkillPayloadKind.Summon, 6 },
                // M8-R3-c/D6：传送目标 = destination_mode / radius / count（他人目标执行归 13/14）
                { SkillPayloadKind.TeleportTargets, 3 },
                // melee-empower-qi S1：发射投射物 = 16 枚（direction/speed/distance/min_distance/radius/count/
                // pierce/pattern/prefab + scale/ratio/type/secondary_type/secondary_ratio/stagger/knockback）
                // R4a：launch 16 → 14（−secondary_type/−secondary_ratio）
                { SkillPayloadKind.LaunchProjectile, 14 },
                // C 波 · S4 · C3：伤害重定向 = redirect_mode / ratio / radius / count / self_take_pct（5 枚，R3 已撤 per_target_cap）
                { SkillPayloadKind.DamageRedirect, 5 },
                // C 波 · S6（C6/C7）：脚下平台 / 多段跳各 3 枚（全键有缺省 ⇒ 无不写就拒的必需键）
                { SkillPayloadKind.FootPlatform, 3 },
                { SkillPayloadKind.AirJump, 3 },
            };
            Assert.Equal(15, expected.Count);

            int total = 0;
            foreach (var kv in expected)
            {
                int actual = 0;
                foreach (string key in SkillParamRules.PayloadParamKeys)
                {
                    if (IsPerKindAllowed(kv.Key, key)) actual++;
                }
                Assert.True(kv.Value == actual,
                    kv.Key + " 的 per-kind 放行键数期望 " + kv.Value + "、实际 " + actual
                    + "（键被增删但没登记期望：请改本表并复核 R1b 锚点）");
                total += actual;
            }
            // 108 → 115（批 3 · S2：damage +2 / dot +1 / apply_buff +3 / apply_debuff +1）
            // 115 → 117（C 波 S3 · C8：apply_buff 两枚闪烁键）→ 118（main B-D：set_cooldown_or_flag +duration）
            // → 121（C 波 S2 · C1：apply_buff 三枚 on_lethal_* 键）
            // → 126（C 波 S4 · C3：damage_redirect 五枚键）
            // → 132（C 波 S6 · C6/C7：foot_platform 3 + air_jump 3）
            // → 133（治疗箭持续领域片：heal_resource +zone_duration）
            // → 134（片 4a-2：apply_debuff +scale）
            // → 111（R3a2 payload16 独立复算：damage 14 / dot 13 / heal 5 / apply_buff 17 / apply_debuff 9 /
            //   cleanse 3 / break_terrain 4 / set_cooldown_or_flag 7 / ally 3 / summon 6 / teleport 3 /
            //   launch 16 / redirect 5 / foot 3 / air 3 = 111；134 − 23）
            // 111 → **99**（legacy 退役批 R4a 独立复算：damage 14→9 / dot 13→8 / launch 16→14，
            //   五枚 CSV 留口键真删共 −5−5−2 = −12）
            Assert.Equal(99, total);
        }

        [Fact]
        public void PayloadKeyMatrix_EveryKindEveryKey_ValidationAgreesWithDeclaredTable()
        {
            var kinds = new List<SkillPayloadKind>();
            foreach (SkillPayloadKind k in Enum.GetValues(typeof(SkillPayloadKind))) kinds.Add(k);
            Assert.Equal(15, kinds.Count);   // 片 4a-1R：第 16 种载荷 execute 退役
            var keys = new List<string>(SkillParamRules.PayloadParamKeys);

            var bad = new StringBuilder();
            int cells = 0;
            int allowedCells = 0;
            foreach (SkillPayloadKind kind in kinds)
            {
                foreach (string key in keys)
                {
                    cells++;
                    bool declared = IsPerKindAllowed(kind, key);
                    bool rejected = ValidationRejectsKey(kind, key);
                    if (declared) allowedCells++;
                    if (declared == rejected)
                    {
                        bad.Append(kind).Append('+').Append(key).Append("，声明=")
                           .Append(declared ? "放行" : "拒绝").Append(" 但校验=")
                           .Append(rejected ? "拒红" : "不拒").Append("；");
                    }
                }
            }

            Assert.Equal(885, cells);          // 59 键 × 15 kind（R4a：全局键 64 → 59）
            Assert.Equal(99, allowedCells);    // R3a2 复算 111 − R4a 12（damage 5 + dot 5 + launch 2）
            Assert.True(bad.Length == 0, "per-kind 声明与校验链实际行为不一致：" + bad);
        }

        [Fact]
        public void PayloadKeyMatrix_R1bAnchors()
        {
            // R1b（C12/C13/C14）三项关键修正的语义锚点：不看表也知道该是什么，
            // 防「表被误删/误改后矩阵跟着追认」（矩阵对真源，真源自己写错时靠这组钉住）。
            Assert.True(IsPerKindAllowed(SkillPayloadKind.ApplyBuff, "radius"),
                "apply_buff 必须放行 radius（ExecuteApplyBuff → ResolveFriendlyPlayers 群增益）");
            Assert.True(IsPerKindAllowed(SkillPayloadKind.Cleanse, "radius"),
                "cleanse 必须放行 radius（ExecuteCleanse 按半径选友方）");
            Assert.True(IsPerKindAllowed(SkillPayloadKind.AllyDamageShare, "duration"),
                "ally 必须放行 duration（AllyDamageShareRuntime 的 delivery.Duration 优先→payload 兜底）");
            // 故意拒：DoT 逐跳只 WriteDamage，削韧/击退写了也是静默无效 → 真拒红
            Assert.False(IsPerKindAllowed(SkillPayloadKind.Dot, "stagger"), "dot 不得放行 stagger");
            Assert.False(IsPerKindAllowed(SkillPayloadKind.Dot, "knockback"), "dot 不得放行 knockback");
            Assert.True(ValidationRejectsKey(SkillPayloadKind.Dot, "stagger"), "dot+stagger 必须走拒红，而不是静默忽略");
            Assert.True(ValidationRejectsKey(SkillPayloadKind.Dot, "knockback"), "dot+knockback 必须走拒红");
            // R3a2：cleanse_tag 键机制已删 ⇒ 任何 kind 都不再放行它（全表摘除，不再是「debuff 单独拒」）
            Assert.False(IsPerKindAllowed(SkillPayloadKind.ApplyDebuff, "cleanse_tag"), "debuff 不得放行 cleanse_tag");
            Assert.False(IsPerKindAllowed(SkillPayloadKind.Cleanse, "cleanse_tag"), "cleanse 也不再放行 cleanse_tag");
            // v3.2 第 2 步：`base` 属性源只在 damage/dot 放行（运行时消费点 ExecuteDamage/ExecuteDot/反击）
            Assert.True(IsPerKindAllowed(SkillPayloadKind.Damage, "base"), "damage 必须放行 base");
            Assert.True(IsPerKindAllowed(SkillPayloadKind.Dot, "base"), "dot 必须放行 base");
            Assert.False(IsPerKindAllowed(SkillPayloadKind.ApplyBuff, "base"), "apply_buff 不得放行 base");
        }

        // ============================================================================================
        // 基线零变化：505 行既有数据不因为本次白名单扩容而改变语义
        // ============================================================================================

        [Fact]
        public void Baseline_AllRows_StillCompile_AndNoSemanticKeysPresent()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            int compiled = 0;
            foreach (var row in rows)
            {
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), row.SkillId + ": " + error);
                compiled++;

                foreach (var spec in row.Payloads)
                {
                    for (int i = 0; i < PayloadSemanticsKeys.All.Count; i++)
                    {
                        Assert.False(spec.Params.Has(PayloadSemanticsKeys.All[i]),
                            row.SkillId + " 的基线数据不应带语义键 " + PayloadSemanticsKeys.All[i]);
                    }
                    Assert.False(spec.Params.Has("mask"),
                        row.SkillId + " 的基线数据不应带 mask（缺省 All 是旧行为）");
                }
            }
            Assert.Equal(505, compiled);
        }

        // ============================================================================================
        // M8-R4-d/C16 · 标记引爆双义拆分：新增 mark_blast_flat / mark_blast_scale 两个专用键，
        //   旧 value（固伤）/scale（倍率）写法保持兼容（新键显式优先，存量定义行为零变化）。
        // ============================================================================================

        [Fact]
        public void C16_MarkBlastKeys_RegisteredInFourChains()
        {
            string[] keys = { PayloadSemanticsKeys.MarkBlastFlat, PayloadSemanticsKeys.MarkBlastScale };
            foreach (string key in keys)
            {
                // 链① 白名单：全局登记 + per-kind 只归 apply_debuff（mark 只在该 kind 被消费）
                Assert.Contains(key, SkillParamRules.PayloadParamKeys);
                Assert.True(IsPerKindAllowed(SkillPayloadKind.ApplyDebuff, key), key + " 未被减益效果块放行");
                Assert.False(IsPerKindAllowed(SkillPayloadKind.ApplyBuff, key), key + " 不该被增益效果块放行");

                // 链② 解析：数值键（lint「非数字」红 + 编辑器数值回弹同一单源）
                Assert.True(SkillParamRules.IsNumericParamKey(key), key + " 未登记为数值键（lint 会当符号键误判）");
                Assert.False(SkillParamRules.IsFlagParamKey(key), key + " 误入 0/1 flag 键集");

                // 链④ 种子/UI：中文标签不得回落 wire（白名单全量中文守卫的另一半）
                Assert.NotEqual(key, SkillForgeFieldLabels.ParamKey(key));
                // 本类键的正确种子是「不落键」（缺省=不启用），故不进六键语义清单（与 max_stacks/amount 同层）
                Assert.False(PayloadSemanticsKeys.IsSemanticKey(key));
            }

            // 链③ 消费：运行期语义层真的读这两个键（单源 PayloadSemantics.TryParseMark → MarkRuleSpec）
            string rules = ReadSource("src/Core/BuffSemanticsRules.cs");
            Assert.Contains("PayloadSemanticsKeys.MarkBlastFlat", rules);
            Assert.Contains("PayloadSemanticsKeys.MarkBlastScale", rules);
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("spec.BlastFlat", executor);
            Assert.Contains("spec.BlastScale", executor);
        }

        [Fact]
        public void C16_MarkBlastKeysAndScale_PassSyntaxLayer()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "stat", "vuln" }, { "mark", "burn" }, { "max_stacks", "3" },
                { PayloadSemanticsKeys.MarkBlastFlat, "50" },
                { PayloadSemanticsKeys.MarkBlastScale, "2" }
            };
            var spec = new SkillPayloadSpec(SkillPayloadKind.ApplyDebuff,
                SkillParamMap.FromDictionary(dict, "apply_debuff:..."), "apply_debuff:...");
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(spec, out error), "新键应过语法层：" + error);

            dict[PayloadSemanticsKeys.MarkBlastFlat] = "abc";
            var bad = new SkillPayloadSpec(SkillPayloadKind.ApplyDebuff,
                SkillParamMap.FromDictionary(dict, "apply_debuff:..."), "apply_debuff:...");
            Assert.False(SkillParamRules.TryValidatePayload(bad, out error));
            Assert.Contains("不是数字", error);

            // 【片 4a-2 翻面】`scale` 现在**放行**（Q15：dot 折算统一走 scale；引爆倍率仍走专用键 mark_blast_scale）。
            // 旧口径「故意不补 scale」被片 4a-1 的数据折算证伪：不放行会让零刃 W06_A03a 的 dot 块整条编译失败。
            // 执行端「减益幅度读 scale」的消费点归 4c-1（本节只锁语法层放行）。
            var withScale = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "stat", "vuln" }, { "mark", "burn" }, { "max_stacks", "3" }, { "scale", "2" }
            };
            var scaleSpec = new SkillPayloadSpec(SkillPayloadKind.ApplyDebuff,
                SkillParamMap.FromDictionary(withScale, "apply_debuff:..."), "apply_debuff:...");
            Assert.True(SkillParamRules.TryValidatePayload(scaleSpec, out error), "scale 应过语法层：" + error);
        }

        // ============================================================================================
        // M8-R4-d/C33 · 光环 include_self（被动 condition 域；缺省 1 = 含自身 = 旧行为）
        // ============================================================================================

        [Fact]
        public void C33_IncludeSelf_RegisteredInFourChains()
        {
            // 链① 白名单：只在被动 condition 域，不进 payload 域（同键两域不串味）+ 中文标签
            Assert.Contains(AuraPulseRules.IncludeSelfKey, SkillParamRules.ConditionKeys);
            Assert.DoesNotContain(AuraPulseRules.IncludeSelfKey, SkillParamRules.PayloadParamKeys);
            Assert.Equal("包含自身", SkillForgeFieldLabels.ParamKey(AuraPulseRules.IncludeSelfKey));

            // 链② 解析：0/1 放行，其它值硬拒（不静默当「开」）
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, "radius=12;include_self=0", out map, out error), error);
            Assert.Equal(0f, map.GetFloat(AuraPulseRules.IncludeSelfKey, -1f));
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, "include_self=1", out map, out error), error);
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, "include_self=2", out map, out error));
            Assert.Contains("只认 0/1", error);

            // 链③ 消费：PassiveRuntime 真的按开关决定「自身那份挂不挂账」（源码锁，Unity 侧不可 xUnit 直调）
            string runtime = ReadSource("src/PassiveRuntime.cs");
            Assert.Contains("AuraPulseRules.ResolveIncludeSelf(declared)", runtime);
            Assert.Contains("bool includeSelf = ResolveAuraIncludeSelf(entries);", runtime);
            Assert.Contains("if (includeSelf)", runtime);
            Assert.Contains("soul.Ledger.RemoveBySourcePrefix(AllyAuraSelfPrefix);", runtime);

            // 链④ 缺省=旧行为：未写 / 写 1 → 含自身；任一行写 0 → 排除（多行时 0 优先）
            Assert.True(AuraPulseRules.ResolveIncludeSelf(null));
            Assert.True(AuraPulseRules.ResolveIncludeSelf(new[] { -1f, 1f }));
            Assert.False(AuraPulseRules.ResolveIncludeSelf(new[] { 1f, 0f }));
        }

        [Fact]
        public void C33_BaselinePassiveCsv_HasNoIncludeSelf()
        {
            // 基线零变化的前提：四张 CSV 一笔 include_self 都没有 ⇒ 存量光环行为逐字节不变
            string csv = ReadDataText("passive_skill_defs.csv");
            Assert.Equal(-1, csv.IndexOf(AuraPulseRules.IncludeSelfKey, StringComparison.Ordinal));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        // 声明侧真源：公开单源出口 IsPayloadKeyConsumedByKind（内部即 AllowedPayloadKeys）
        private static bool IsPerKindAllowed(SkillPayloadKind kind, string key)
        {
            return SkillParamRules.IsPayloadKeyConsumedByKind(kind, key);
        }

        // 行为侧：该 (kind,key) 单键 payload 是否被 per-kind 白名单拒红。
        // 不猜文案：CheckWhitelist 两个分支（带/不带 ownerHint）都以「不接受参数 '<key>'」封口。
        private static bool ValidationRejectsKey(SkillPayloadKind kind, string key)
        {
            // 片 4a-2：必需键可多枚（execute 两枚）⇒ 探针先把本 kind 的必需键按缺省补齐，
            // 否则「缺必需键」的报错会遮住「白名单拒键」这条本矩阵要测的口径。
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var required = PayloadRequiredKeys.ForKind(kind);
            for (int i = 0; i < required.Count; i++) dict[required[i].Key] = required[i].DefaultValue;
            dict[key] = "1";
            var probe = new SkillPayloadSpec(kind, SkillParamMap.FromDictionary(dict, key + "=1"), key + "=1");
            string error;
            SkillParamRules.TryValidatePayload(probe, out error);
            return error != null && error.IndexOf("不接受参数 '" + key + "'", StringComparison.Ordinal) >= 0;
        }

        private static bool AllowedBySomeKind(string key)
        {
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                if (IsPerKindAllowed(kind, key)) return true;
            }
            return false;
        }

        private static bool ConsumedAtRuntime(string key)
        {
            // mark → Executor 语义层（R3a2 后语义键只剩 mark）
            if (PayloadSemanticsKeys.IsSemanticKey(key))
            {
                string executor = ReadSource("src/SkillPayloadExecutor.cs");
                Assert.Contains("PayloadSemanticsCache.Get(", executor);
                Assert.Contains("PayloadSemantics.", executor);
                string rules = ReadSource("src/Core/BuffSemanticsRules.cs");
                Assert.Contains("\"" + key + "\"", rules);
                if (key == "mark") Assert.Contains("AccumulateMark(", executor);
                return true;
            }
            // mask → ExecuteBreakTerrain 传参
            Assert.Contains("p.TerrainMask", ReadSource("src/SkillPayloadExecutor.cs"));
            return true;
        }

        private static PayloadPlan FindPayload(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i].Kind == kind) return plan.Payloads[i];
            }
            Assert.Fail("计划里找不到 payload 种类 " + kind);
            return null;
        }

        private static SkillPayloadSpec Payload(string raw)
        {
            List<SkillPayloadSpec> list;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(raw, out list, out error), raw + " → " + error);
            Assert.Single(list);
            return list[0];
        }

        private static SkillParamMap Map(string key, string value)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            dict[key] = value;
            return SkillParamMap.FromDictionary(dict, key + "=" + value);
        }

        private static ActiveSkillRowV2 Row(
            SkillTargeting targeting,
            string targetParams,
            SkillDelivery delivery,
            string deliveryParams,
            string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            SkillParamMap tp;
            SkillParamMap dp;
            Assert.True(SkillParamSyntax.TryParseParamMap(targetParams, out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap(deliveryParams, out dp, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_CHAIN",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "链路",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = payloads
            };
        }

        private static SkillDefV3 DefWithPayloadParams(params string[] keyValues)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_LINT",
                WuhunId = "W01",
                Name = "链校验",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                payload.Params[keyValues[i]] = keyValues[i + 1];
            }
            def.Payloads.Add(payload);
            return def;
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
