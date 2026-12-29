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
    /// M8-R3-c / D6：`teleport_targets`（传送目标）效果块 **schema 定义**。
    ///
    /// 口径切分（尘 2026-11-29 拍板，issue 08 Comments 已登记）：
    ///  - 本单只做 **schema**：payload kind 登记 + `destination_mode` 四态 + per-kind 键集 + 中文标签 + 解析 + lint 值域；
    ///  - **他人变体权威 RPC 归 13/14 单**（服务器权威账本 / 目标归属校验 / 落点合法），本文件一行执行端都没有。
    ///
    /// 本文件按 delivery-gate 的「参数四链」逐环锁：
    ///  ① 白名单：全局 `PayloadParamKeys` + per-kind 放行集（`AllowedPayloadKeys`，经 `IsPayloadKeyConsumedByKind` 出口）；
    ///  ② 解析：`TryParsePayloadKind` / `ToWire` 往返 + 语法层 `TryValidatePayload` 值域（四态收、`none` 拒）；
    ///  ③ 声明不假绿：执行端**已接**分支 ⇒ lint **不再**出黄 `teleport_targets_not_wired`（13c 实装后反转）；
    ///  ④ 种子/UI：`PayloadRequiredKeys` 落种 + 中文标签 + 按 kind 分供的下拉（`ParamEnumOptions`）。
    /// 外加 04 侧 JSON 往返与「schema 全链可编译」（V3 → JSON → V2 行 → 计划编译）。
    /// </summary>
    public sealed class SkillTeleportTargetsSchemaTests
    {
        private const string WireName = "teleport_targets";

        // ============================================================================================
        // ① 白名单：kind 与键都真的登记了（不是只改了个枚举）
        // ============================================================================================

        [Fact]
        public void D6_KindIsRegisteredInVocabulary_AndRoundTrips()
        {
            Assert.Contains(WireName, SkillV2Enums.PayloadKindNames);
            // melee-empower-qi S1 起第 12 种载荷（launch_projectile）已在尾部追加；
            // C 波 S4（C3）再追加第 13 种（damage_redirect）、C 波 S6（C6/C7）再尾加 foot_platform / air_jump ⇒ 15；
            // 片 4a-2 追加第 16 种 execute ⇒ 总数 16（前 15 项序数/wire 一字不动）
            Assert.Equal(15, Enum.GetValues(typeof(SkillPayloadKind)).Length);   // 片 4a-1R：execute 载荷退役（16 → 15）

            SkillPayloadKind kind;
            Assert.True(SkillV2Enums.TryParsePayloadKind(WireName, out kind));
            Assert.Equal(SkillPayloadKind.TeleportTargets, kind);
            Assert.Equal(WireName, SkillV2Enums.ToWire(kind));
            // 枚举值追加在尾部（旧 kind 的整数值不动，存档/JSON 口径不漂）
            Assert.Equal(10, (int)kind);
        }

        [Fact]
        public void D6_PerKindWhitelist_IsExactlyDestinationRadiusCount()
        {
            // 全局白名单（44 → 46：M8-R4-d/C16 新增 `mark_blast_flat`/`mark_blast_scale` 两个引爆专用键；
            // 46 → 47：v3.2 第 2 步新增 `base` 属性源键；47 → 48：m13 新增 `unit` 召唤真单位键；
            // 48 → 55：melee-empower-qi S1 新增 launch_projectile 的 7 枚自有键
            //   direction / min_distance / speed / distance / pierce / pattern / prefab；
            // 55 → 56：机制补齐波批 1 · M5-part0 新增载荷域 `attack_charges`，只归 apply_buff；
            // 56 → 61：机制补齐波批 3 · S2 五项新键（flat / stagger_flat / shield_max_cap /
            //   crowd_scale_pct / crowd_max_pct，见 mechanism-wave-batch3-spec.md §3）；
            // 61 → 63：C 波 S3 · C8 两枚闪烁键（blink_distance / blink_pierce，只归 apply_buff）；
            // 63 → 66：C 波 S2 · C1 三枚免死触发键（on_lethal_heal_pct / on_lethal_cleanse / on_lethal_cd_s）；
            // 66 → 68：C 波 S4 · C3 两枚重定向键（redirect_mode / self_take_pct，只归 damage_redirect）；
            // 68 → 74：C 波 · S6（C6/C7）六枚新键（platform_mode / platform_thickness / descend_speed /
            //   air_jump_count / air_jump_spirit / air_jump_up_speed）
            // 74 → 75：治疗箭持续领域片（spec ③）新增 `zone_duration`，只归 heal_resource
            Assert.Contains(SkillDisplacementRules.DestinationModeKey, SkillParamRules.PayloadParamKeys);
            // 75 → 77：片 4a-2（A2）新增 `hp_threshold` / `multiplier`（只归 execute）；
            // 77 → **75**：片 4a-1R execute 载荷 kind 退役，两键退出 v3 全局键表；
            // 75 → **64**：legacy 退役批 R3a2 payload16 十一枚死键摘出全局表（五枚 CSV 留口键仍在）
            // 64 → **59**（legacy 退役批 R4a：五枚 CSV 留口键随改写真删）
            Assert.Equal(59, new List<string>(SkillParamRules.PayloadParamKeys)
                .Distinct(StringComparer.Ordinal).Count());

            // per-kind 放行集：目的地 + 选目标半径 + 选目标上限（选谁归 targeting 层，本 kind 不造过滤键）
            var allowed = new List<string>();
            foreach (string key in SkillParamRules.PayloadParamKeys)
            {
                if (SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.TeleportTargets, key)) allowed.Add(key);
            }
            Assert.Equal(new[] { "count", "destination_mode", "radius" }, allowed.OrderBy(k => k, StringComparer.Ordinal).ToArray());

            // 反向：`destination_mode` 不被任何别的 kind 读（同键两域不串味）
            foreach (SkillPayloadKind other in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                if (other == SkillPayloadKind.TeleportTargets) continue;
                Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(other, SkillDisplacementRules.DestinationModeKey),
                    other + " 不该消费 destination_mode");
            }
        }

        [Fact]
        public void D6_DestinationModeKeyLiteral_MatchesTheConstantUsedByTheSyntaxLayer()
        {
            // 语法层为了让 tests/SkillForgeSeedRequiredKeysTests 的源码锁能认出必需键，写的是字面量
            // "destination_mode"；这里钉住「字面量 == 常量」，任一侧改名即红（防两处各写一份悄悄漂移）。
            Assert.Equal("destination_mode", SkillDisplacementRules.DestinationModeKey);
            Assert.Contains("RequireSymbol(spec.Params, \"destination_mode\"", ReadSource("src", "Core", "SkillV2Enums.cs"));
        }

        // ============================================================================================
        // ② 解析：四态收、none 拒、词表单源
        // ============================================================================================

        [Fact]
        public void D6_FourStateList_IsDerivedFromTheSingleSource()
        {
            // 四态 = 自身位移目的地表去掉 none / to_throw_mark / behind_target / to_marked_point_plain（派生，不是第二份手写清单）
            // 八态：none / to_aim_point / to_origin / to_caster / to_marked_point / to_marked_point_plain（片 4c-2）+ to_throw_mark（B 波 T）+ behind_target（P2-4）
            // 尘 2026-12-09 推翻 C18：`to_caster` 全保留 ⇒ teleport_targets 回四态
            Assert.Equal(8, SkillDisplacementRules.DestinationModeWireNames.Count);
            Assert.Equal(4, SkillDisplacementRules.TeleportDestinationWireNames.Count);
            Assert.DoesNotContain("none", SkillDisplacementRules.TeleportDestinationWireNames);
            Assert.DoesNotContain("to_throw_mark", SkillDisplacementRules.TeleportDestinationWireNames);
            Assert.DoesNotContain("behind_target", SkillDisplacementRules.TeleportDestinationWireNames);
            foreach (string state in SkillDisplacementRules.TeleportDestinationWireNames)
            {
                Assert.Contains(state, SkillDisplacementRules.DestinationModeWireNames);
            }
        }

        [Theory]
        [InlineData("to_aim_point")]
        [InlineData("to_origin")]
        [InlineData("to_caster")]
        [InlineData("to_marked_point")]
        // 四态全放行（to_caster 保留：拉人能力本体，尘 2026-12-09 推翻 C18）
        public void D6_FourStates_AreAcceptedBySyntaxLayer(string wire)
        {
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(
                Spec(wire), out error), wire + " 应被放行：" + error);
        }

        [Theory]
        [InlineData("none")]          // 没有目的地就没有传送
        [InlineData("to_moon")]       // 词表外
        [InlineData("to_throw_mark")] // 词表内、但不是「传送目标」四态（B 波 T：自身位移的落点）
        public void D6_NoneAndGarbage_AreRejectedBySyntaxLayer(string wire)
        {
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(Spec(wire), out error));
            Assert.Contains("destination_mode", error);
        }

        [Fact]
        public void D6_MissingDestinationMode_IsAHardError()
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var spec = new SkillPayloadSpec(SkillPayloadKind.TeleportTargets, SkillParamMap.FromDictionary(dict, ""), "");
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(spec, out error));
            Assert.Contains("缺少必需参数", error);
            Assert.Contains("destination_mode", error);
        }

        [Fact]
        public void D6_ValueDomain_HasOneJudgeForBothSides()
        {
            // 判据单源：lint 红与语法层调同一个函数——对五态逐值比对，两边结论必须一致
            foreach (string wire in SkillDisplacementRules.DestinationModeWireNames)
            {
                SkillDestinationMode mode;
                string reason;
                bool ruleOk = SkillDisplacementRules.TryResolveTeleportDestinationMode(wire, out mode, out reason);

                string syntaxError;
                bool syntaxOk = SkillParamRules.TryValidatePayload(Spec(wire), out syntaxError);

                Assert.Equal(ruleOk, syntaxOk);
                if (!ruleOk)
                {
                    Assert.False(string.IsNullOrEmpty(reason));
                    // 被拒的一律是「不是四态成员」（none / 词表外 / to_throw_mark 三类），话术都提到四态
                    Assert.Contains("四态", reason);
                }
            }
        }

        // ============================================================================================
        // ③ 执行端已实装（13c G3）：不再出「未实装」黄字；否则执行器没接就是假绿
        // ============================================================================================

        [Fact]
        public void D6_ExecutorHasTeleportBranch_SoLintMustNotWarnNotWired()
        {
            // 执行端确实接上了（若哪天有人把分支删了，这条会红，提醒同步恢复黄字防假绿）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("case SkillPayloadKind.TeleportTargets:", executor);

            var def = DefWithTeleport("to_caster");
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == "teleport_targets_not_wired");
            // 黄字常量本身也已撤销（防后人复用旧常量出新黄）
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.DoesNotContain("YTeleportTargetsNotWired", lint);
            Assert.DoesNotContain("CheckTeleportTargetsNotWired", lint);
        }

        [Fact]
        public void D6_None_IsRedInLintToo_SameJudgeAsSyntaxLayer()
        {
            var def = DefWithTeleport("none");
            var report = SkillDefV3Lint.LintSingle(def);
            var issue = report.Issues.Single(i => i.Code == SkillDefV3Lint.RParamValueSymbol && i.Field == "payloads[0].params");
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("目的地模式", issue.Message);
            Assert.Contains("none", issue.Message);
            Assert.Contains("to_caster", issue.Suggestion);     // 四态建议值

            // 反断言：换成四态之一就绿（同一份定义只差这一个值）
            var ok = DefWithTeleport("to_caster");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol && i.Field == "payloads[0].params");
        }

        // ============================================================================================
        // ④ 种子 / UI：落种 + 中文标签 + 按 kind 分供的下拉
        // ============================================================================================

        [Fact]
        public void D6_RequiredKeyTable_SeedsToCaster_AndPassesValidation()
        {
            var required = PayloadRequiredKeys.ForKind(SkillPayloadKind.TeleportTargets);
            Assert.Single(required);
            Assert.Equal(SkillDisplacementRules.DestinationModeKey, required[0].Key);
            Assert.Equal("to_caster", required[0].DefaultValue);

            string error;
            Assert.True(SkillParamRules.TryValidatePayload(Spec(required[0].DefaultValue), out error), "种子必过校验：" + error);
        }

        [Fact]
        public void D6_Labels_AreChinese_AndDropdownIsPerKind()
        {
            Assert.Equal("传送目标", SkillForgeFieldLabels.PayloadKind(WireName));
            Assert.Equal("传送到施法者", SkillForgeFieldLabels.ParamValue(SkillDisplacementRules.DestinationModeKey, "to_caster"));

            // 效果块域只给四态（none 选得中就会存不进）；delivery 域（dash_move）仍是八态 —— 缺省=旧行为
            // 八态：none / to_aim_point / to_origin / to_caster / to_marked_point / to_marked_point_plain（片 4c-2）+ to_throw_mark（B 波 T）+ behind_target（P2-4）
            var payloadOptions = SkillForgeEditing.ParamEnumOptions(SkillDisplacementRules.DestinationModeKey, SkillPayloadKind.TeleportTargets);
            Assert.Equal(4, payloadOptions.Count);
            Assert.DoesNotContain("none", payloadOptions);
            Assert.DoesNotContain("to_throw_mark", payloadOptions);
            Assert.DoesNotContain("behind_target", payloadOptions);
            Assert.DoesNotContain("to_marked_point_plain", payloadOptions);
            Assert.Contains("to_caster", payloadOptions);
            Assert.Equal(8, SkillForgeEditing.ParamEnumOptions(SkillDisplacementRules.DestinationModeKey).Count);

            // 编辑器候选键随 kind 走（destination_mode 只在该 kind 下出现）
            var def = DefWithTeleport("to_caster");
            var keys = SkillForgeEditing.GetPayloadParamKeys(def, 0);
            Assert.Contains(SkillDisplacementRules.DestinationModeKey, keys);
        }

        [Fact]
        public void D6_EditorSeedsDestinationMode_OnAddAndOnKindSwitch()
        {
            // 新建效果块：落种单源 PayloadRequiredKeys（表驱动，不加分支）
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def, SkillPayloadKind.TeleportTargets));
            Assert.Equal("to_caster", def.Payloads[0].Params[SkillDisplacementRules.DestinationModeKey]);

            // 切 kind：从 damage 换成传送目标 ⇒ 旧键被清、新键种上（且不重复种）
            var def2 = new SkillDefV3();
            Assert.True(SkillForgeEditing.AddPayload(def2, SkillPayloadKind.Damage));
            def2.Payloads[0].Params["scale"] = "2";
            System.Collections.Generic.IList<string> removed;
            Assert.True(SkillForgeEditing.SetPayloadKind(def2, 0, SkillPayloadKind.TeleportTargets, out removed));
            Assert.Contains("scale", removed);
            Assert.False(def2.Payloads[0].Params.ContainsKey("scale"));
            Assert.Equal("to_caster", def2.Payloads[0].Params[SkillDisplacementRules.DestinationModeKey]);

            // 落种后的定义可直接过语法层（不会“新建就编译失败”）
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(SkillPayloadKind.TeleportTargets, MapOf(def.Payloads[0].Params), ""), out error), error);
        }

        // ============================================================================================
        // ⑤ JSON 往返 + schema 全链可编译（V3 → JSON → V2 行 → 计划编译）
        // ============================================================================================

        [Fact]
        public void D6_JsonRoundTrip_KeepsKindAndParams()
        {
            var def = DefWithTeleport("to_aim_point");
            def.Payloads[0].Params["radius"] = "6";
            def.Payloads[0].Params["count"] = "3";

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("teleport_targets", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(SkillPayloadKind.TeleportTargets, back.Payloads[0].Kind);
            Assert.Equal("to_aim_point", back.Payloads[0].Params[SkillDisplacementRules.DestinationModeKey]);
            Assert.Equal("6", back.Payloads[0].Params["radius"]);
            Assert.Equal("3", back.Payloads[0].Params["count"]);

            // 反序列化后仍过 per-kind 校验（CSV 之外的第二条真源路径）
            Assert.True(SkillParamRules.TryValidatePayload(
                new SkillPayloadSpec(back.Payloads[0].Kind, MapOf(back.Payloads[0].Params), ""), out error), error);
        }

        [Fact]
        public void D6_SchemaCompilesThroughRuntimePlan()
        {
            // 位深全链：V3 定义 → V2 CSV 行 → 计划编译（不执行；执行端归 13/14）
            var def = DefWithTeleport("to_aim_point");
            ActiveSkillRowV2 row;
            SkillRuntimeExtras extras;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out extras, out error), error);

            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);
            Assert.Contains(plan.Payloads, p => p.Kind == SkillPayloadKind.TeleportTargets);
        }

        // ============================================================================================
        // ⑥ 缺省 = 旧行为：基线零使用（新 kind 无存量使用者 → 指纹/平衡零影响）
        // ============================================================================================

        [Fact]
        public void D6_BaselineRows_NeverUseTheNewKind()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                foreach (var spec in row.Payloads)
                {
                    Assert.NotEqual(SkillPayloadKind.TeleportTargets, spec.Kind);
                    Assert.False(spec.Params.Has(SkillDisplacementRules.DestinationModeKey),
                        row.SkillId + " 的基线 payload 不应带 destination_mode（该键在 payload 域是 0 存量）");
                }
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillPayloadSpec Spec(string destinationMode)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            dict[SkillDisplacementRules.DestinationModeKey] = destinationMode;
            string raw = SkillDisplacementRules.DestinationModeKey + "=" + destinationMode;
            return new SkillPayloadSpec(SkillPayloadKind.TeleportTargets, SkillParamMap.FromDictionary(dict, raw), raw);
        }

        private static SkillDefV3 DefWithTeleport(string destinationMode)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_R3C_TELEPORT",
                WuhunId = "W01",
                Name = "传送目标校验",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.TeleportTargets };
            payload.Params[SkillDisplacementRules.DestinationModeKey] = destinationMode;
            def.Payloads.Add(payload);
            return def;
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (sb.Length > 0) sb.Append('|');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return SkillParamMap.FromDictionary(dict, sb.ToString());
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
