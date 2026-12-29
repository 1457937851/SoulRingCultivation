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
    /// R2-0（对抗找茬 F1 + F2）：**投送必需键**域的 xUnit 契约。
    ///
    /// 背景（`E:/tools/dd-backlog/m8-retro-audit/adversarial-r1.md`）：
    ///  1. **F1**：R1c 给 `multi_hit` 落的种子是 `hits=3; interval=0.2`。`hits` 不是零使用键 ——
    ///     `SkillPrimitivePlan:1047` → `DeliveryPlan.Hits` → `DdPrimitiveMultiHit:25 _subHits` →
    ///     `:70` 每波循环 `ExecutePayloads` 共 `_subHits` 次 ⇒ 新建的 multi_hit 技能**每波 3 倍伤害**，
    ///     直接违「缺省=旧行为」（基线 505 行零处写 `hits=`，真实写法是 `count=3;interval=0.3`）；
    ///     同一处还缺校验必需的 `count` ⇒ 纯种子直接编译失败。
    ///  2. **F2**：C21 的「必需键 lint 红」只落在 payload 域，delivery 域的 7 条 RequireKey 没有 lint 对应，
    ///     保存链 `LintForEdit` 也不验 ⇒ 坏 delivery 定义能存进库、进游戏只写一条 LogWarning、技能静默消失
    ///     （唯一能暴露的通道 = 试放，被 cfg `TrialCastVisible=false` 默认隐藏）。
    ///
    /// 本文件锁五件事：
    ///  ① multi_hit 种子 = `count=3; interval=0.3`（基线众数）且**不落 hits**；所有形态的种子都能过语法层校验；
    ///  ② 反断言：把旧 `hits=3` 种子摆出来，用生产解析 + 生产公式复现 3 倍结算，证明这条修复真拦住了；
    ///  ③ lint 红：逐形态缺任一必需键 → 红（人话 + 建议值），补上即绿；
    ///  ④ 单源双向锁：`DeliveryRequiredKeys` 表 ↔ `SkillParamRules.TryValidateDeliveryParams`（行为 + 源码）；
    ///  ⑤ 基线零变化：505 行 CSV + 14 模板不因新规则出现新红。
    /// </summary>
    public sealed class SkillDeliveryRequiredKeysTests
    {
        private const string ActiveFile = "active_skill_defs.csv";

        /// <summary>有必需键的六种投送形态（instant/empower/none 不接受任何投送参数；R4a 起 multi_hit 已真删）。</summary>
        private static readonly SkillDelivery[] s_shapesWithRequiredKeys =
        {
            SkillDelivery.Projectile, SkillDelivery.ChainJump,
            SkillDelivery.DashMove, SkillDelivery.PersistentZone, SkillDelivery.ChannelHold,
            SkillDelivery.ReactiveWindow,
        };

        // ============================================================================================
        // ① F1：multi_hit 种子 = 基线真实写法；所有形态种子都过校验
        // ============================================================================================

        [Fact]
        public void F1_MultiHit_IsGoneAndLeavesNoSeedOrCarryOver()
        {
            // legacy 退役批 R4a：multi_hit 投送形态真删（枚举成员 + wire 名 + CSV 7 行改写）⇒
            // 负锁：既解析不出，也不许残留任何种子/保留键（防有人加回 wire 名却忘了落种面）。
            SkillDelivery parsed;
            Assert.False(SkillV2Enums.TryParseDelivery("multi_hit", out parsed));
            Assert.DoesNotContain("multi_hit", SkillV2Enums.DeliveryNames);
            Assert.Empty(SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, "multi_hit"));
            Assert.Empty(SkillForgeEditing.SeedCarryOverKeys(SkillForgeCardKind.Delivery, "multi_hit"));
        }

        [Fact]
        public void F1_AllDeliverySeeds_PassSyntaxValidation()
        {
            // 落种义务：种子本身必须能过语法层（能把定义直接写红/编译失败的种子 = 比不落更糟）
            foreach (string wire in SkillV2Enums.DeliveryNames)
            {
                SkillDelivery shape;
                if (!SkillV2Enums.TryParseDelivery(wire, out shape)) continue;
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire);
                if (seeds.Count == 0) continue;
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in seeds) dict[kv.Key] = kv.Value;
                Assert.True(SkillParamRules.TryValidateDeliveryParams(shape, MapOf(dict), out string error),
                    wire + " 的种子过不了语法层校验：" + error);
            }
        }

        [Fact]
        public void F1_EveryShapeSeed_CoversItsRequiredKeys_WithTableValues()
        {
            // 「种子 ⊇ 表」逐形态锁：表与落种任一边漂移即红（C21 同款）
            foreach (SkillDelivery shape in s_shapesWithRequiredKeys)
            {
                string wire = SkillV2Enums.ToWire(shape);
                var seeds = SkillForgeEditing.SeedParamDefaults(SkillForgeCardKind.Delivery, wire);
                foreach (var r in DeliveryRequiredKeys.ForShape(shape))
                {
                    Assert.True(seeds.ContainsKey(r.Key), wire + " 的落种缺必需键「" + r.Key + "」");
                    Assert.Equal(r.DefaultValue, seeds[r.Key]);
                }
            }
        }

        // ============================================================================================
        // ② 反断言：旧 hits=3 种子 = 每波 3 倍结算（真的复现出来，证明修复真拦）
        // ============================================================================================

        [Fact]
        public void F1_BaselineCsv_HasNoMultiHitAndNoRetiredKeys()
        {
            // 基线取证（R4a 后）：505 行零处 delivery=multi_hit（原 7 行已改 instant + delivery_params 清空）；
            // 零处写 spread_deg（原 3 行）与 secondary_*/tempo_*/suppress_vanilla_ms（原 2 行）。
            // 负锁防回流：真有人把某行改回退役键，这里先红，而不是等解析层少见地报错。
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            Assert.DoesNotContain(rows, r => string.Equals(SkillV2Enums.ToWire(r.Delivery), "multi_hit", StringComparison.Ordinal));
            Assert.DoesNotContain(rows, r => r.DeliveryParams.Has("spread_deg"));
            Assert.DoesNotContain(rows, r => r.DeliveryParams.Has("hits"));
        }

        // ============================================================================================
        // ③ F2：lint 红 —— 缺必需键（人话 + 建议值），补上即绿
        // ============================================================================================

        [Fact]
        public void F2_Lint_MissingRequiredKey_Red_WithHumanSuggestion()
        {
            var def = ValidActive();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "";           // 写了空白 = 没写（projectile 的唯一必需键）

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.False(report.CanSave);
            var issue = Single(report, SkillDefV3Lint.RDeliveryRequiredKeyMissing);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Equal("delivery_params.speed", issue.Field);   // fix 批 4 · D-09 伴修：issue.Field 带具体键（行级「缺：X」靠它定位行）
            Assert.Contains("缺少必需参数", issue.Message);
            Assert.Contains("speed", issue.Message);
            Assert.Contains("speed=25", issue.Suggestion);   // 建议值来自单源表，不是解析器腔

            // 反断言：补上就绿（同一份定义只差这一个键）
            def.DeliveryParams["speed"] = "25";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
        }

        [Fact]
        public void F2_Lint_EmptyRequiredValue_AlsoRed()
        {
            var def = ValidActive();
            def.Delivery = SkillDelivery.Projectile;
            def.DeliveryParams["speed"] = "   ";        // 写了空白 = 没写
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
        }

        [Fact]
        public void F2_Lint_EveryShapeReportsItsOwnRequiredKeys_OneRedPerKey()
        {
            foreach (SkillDelivery shape in s_shapesWithRequiredKeys)
            {
                var required = DeliveryRequiredKeys.ForShape(shape);
                Assert.NotEmpty(required);
                var def = ValidActive();
                def.Delivery = shape;
                var issues = SkillDefV3Lint.LintSingle(def).Issues
                    .Where(i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing).ToList();
                Assert.Equal(required.Count, issues.Count);
            }
        }

        [Fact]
        public void F2_ShapesWithoutRequiredKeys_ReportNoRed()
        {
            foreach (SkillDelivery shape in new[] { SkillDelivery.Instant, SkillDelivery.Empower, SkillDelivery.None })
            {
                Assert.Empty(DeliveryRequiredKeys.ForShape(shape));
                var def = ValidActive();
                def.Delivery = shape;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
            }
        }

        [Fact]
        public void F2_SaveChain_LintForEdit_BlocksBrokenDelivery()
        {
            // 保存链实证：编辑器保存走 SkillForgeEditing.LintForEdit（= LintSingle + LintSet）。
            // 修复前它完全不碰 TryValidateDeliveryParams ⇒ 坏定义能存库、进游戏静默消失。
            var def = ValidActive();
            def.SkillId = "CUST_R20_SAVE";
            def.Delivery = SkillDelivery.ChannelHold;   // 缺 duration
            Assert.Empty(def.DeliveryParams);

            var report = SkillForgeEditing.LintForEdit(def);
            Assert.False(report.CanSave);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
            string message = SkillForgeEditing.InterceptionMessage(report);
            Assert.Contains("保存被拦截", message);

            // 同时与语法层对齐：lint 红 ⇔ 运行时编译失败（两边都拦，不再「绿着存进去、进去就没了」）
            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.ChannelHold,
                MapOf(def.DeliveryParams), out string compileError));
            Assert.Contains("duration", compileError);
        }

        // ============================================================================================
        // ④ 单源双向锁：表 ↔ 语法层 per-shape RequireKey
        // ============================================================================================

        [Fact]
        public void F2_RequiredKeyTable_MatchesRuntimeValidator_Behaviorally()
        {
            // 行为锁：整表齐了必过；缺任一键必拒（且报错里点名那个键）
            foreach (SkillDelivery shape in s_shapesWithRequiredKeys)
            {
                var required = DeliveryRequiredKeys.ForShape(shape);
                var full = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var r in required) full[r.Key] = r.DefaultValue;
                Assert.True(SkillParamRules.TryValidateDeliveryParams(shape, MapOf(full), out string okError),
                    shape + " 的整表被判拒：" + okError);

                foreach (var r in required)
                {
                    var missing = new Dictionary<string, string>(full, StringComparer.Ordinal);
                    missing.Remove(r.Key);
                    Assert.False(SkillParamRules.TryValidateDeliveryParams(shape, MapOf(missing), out string missError),
                        shape + " 缺「" + r.Key + "」竟被判通过");
                    Assert.Contains(r.Key, missError);
                }
            }
        }

        [Fact]
        public void F2_RequiredKeyTable_MatchesRuntimeValidator_Source()
        {
            // 源码锁：直接读 SkillParamRules.TryValidateDeliveryParams 的 per-shape switch，
            // 逐形态比对必需键集合（并锁总数）——「表」因此是那张 switch 的可枚举视图，不是第二份手工名单。
            var fromSource = ParseRequiredKeysFromDeliverySource();
            var expectedShapes = s_shapesWithRequiredKeys.OrderBy(s => s.ToString(), StringComparer.Ordinal).ToArray();
            Assert.Equal(expectedShapes,
                fromSource.Keys.OrderBy(s => s.ToString(), StringComparer.Ordinal).ToArray());

            int total = 0;
            foreach (SkillDelivery shape in s_shapesWithRequiredKeys)
            {
                var expected = fromSource[shape].OrderBy(k => k, StringComparer.Ordinal).ToArray();
                var actual = DeliveryRequiredKeys.ForShape(shape).Select(r => r.Key)
                    .OrderBy(k => k, StringComparer.Ordinal).ToArray();
                Assert.Equal(expected, actual);
                total += actual.Length;
            }
            Assert.Equal(6, total);   // 6 形态 6 键（R4a：multi_hit 的两键随形态真删，8 → 6）
        }

        [Fact]
        public void F2_SeedAndLint_ShareOneTable_NoSecondHandwrittenList()
        {
            // 单源纪律的机读锁之一：落种侧不许再手写形态必需键字面量。
            // 反例（修复前）：SkillForgeEditing 的 delivery switch 里 `map["hits"]="3"; map["interval"]="0.2";`
            // 与语法层各写一份 ⇒ 表、校验、文档三方漂移，F1 就是这么落错的。
            string editing = ReadSource("src", "Core", "SkillForgeEditing.cs");
            int at = editing.IndexOf("else if (kind == SkillForgeCardKind.Delivery)", StringComparison.Ordinal);
            Assert.True(at > 0, "SkillForgeEditing 里找不到 Delivery 落种分支");
            int end = editing.IndexOf("SeedCarryOverKeys", at, StringComparison.Ordinal);
            Assert.True(end > at, "落种分支的边界定位失败");
            string branch = editing.Substring(at, end - at);

            Assert.DoesNotContain("map[\"hits\"]", branch);            // F1 的元凶
            Assert.Contains("DeliveryRequiredKeys.ForShape", branch); // 必需键必须走单源表
        }

        // ============================================================================================
        // ⑤ 基线零变化：505 行 CSV + 14 模板
        // ============================================================================================

        [Fact]
        public void F2_Baseline_505Rows_NoDeliveryRequiredKeyRed()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                var report = SkillDefV3Lint.LintSingle(def);
                Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
                Assert.True(report.CanSave, row.SkillId);
            }
        }

        [Fact]
        public void F2_Templates_NoDeliveryRequiredKeyRed()
        {
            var archetypes = SkillDefV3TemplateSeeds.BuildArchetypes();
            // R2-C/O3：模板库数量钉死（原文只 NotEmpty ⇒ 模板被删到 1 个这把锁也不会响；
            // 505 行那边早就钉了 505，模板库同理钉 14）。
            Assert.Equal(14, archetypes.Count);
            foreach (var template in archetypes)
            {
                var def = template.Definition;
                if (def == null) continue;
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RDeliveryRequiredKeyMissing);
            }
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static ActiveSkillRowV2 Row(SkillDelivery delivery, SkillParamMap deliveryParams)
        {
            return new ActiveSkillRowV2
            {
                SkillId = "CUST_R20_PLAN",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "投送计划",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                TargetParams = MapOf(new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "5" } }),
                Delivery = delivery,
                DeliveryParams = deliveryParams,
                Payloads = new List<SkillPayloadSpec>
                {
                    new SkillPayloadSpec(SkillPayloadKind.Damage,
                        MapOf(new Dictionary<string, string>(StringComparer.Ordinal) { { "scale", "1" } }), "")
                }
            };
        }

        private static SkillDefV3 ValidActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_R20",
                WuhunId = "W01",
                School = "强攻",
                Name = "必需键",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0
            };
        }

        private static SkillDefLintIssue Single(SkillDefLintReport report, string code)
        {
            var hits = report.Issues.Where(i => i.Code == code).ToList();
            Assert.Single(hits);
            return hits[0];
        }

        private static SkillParamMap MapOf(Dictionary<string, string> dict)
        {
            return SkillParamMap.FromDictionary(new Dictionary<string, string>(dict, StringComparer.Ordinal), "");
        }

        /// <summary>从 SkillParamRules.TryValidateDeliveryParams 的 per-shape switch 里抽「形态 → 必需键」（源码锁）。</summary>
        private static Dictionary<SkillDelivery, List<string>> ParseRequiredKeysFromDeliverySource()
        {
            string[] lines = ReadSource("src", "Core", "SkillV2Enums.cs").Split('\n');

            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("public static bool TryValidateDeliveryParams")) { start = i; break; }
            }
            Assert.True(start >= 0, "SkillV2Enums 里找不到 TryValidateDeliveryParams");

            int switchAt = -1;
            for (int i = start; i < lines.Length; i++)
            {
                if (lines[i].Contains("switch (delivery)")) { switchAt = i; break; }
            }
            Assert.True(switchAt >= 0, "TryValidateDeliveryParams 里找不到 switch (delivery)");

            var result = new Dictionary<SkillDelivery, List<string>>();
            var pending = new List<SkillDelivery>();
            int depth = 0;   // 只认 switch 直接子层（depth==1）：Instant 分支内部还有一层花括号，不能当边界
            for (int i = switchAt + 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                bool atTop = depth == 1;
                if (atTop)
                {
                    if (line.StartsWith("case SkillDelivery.", StringComparison.Ordinal))
                    {
                        string name = line.Substring("case SkillDelivery.".Length).TrimEnd(':', ' ', '{', '}');
                        SkillDelivery shape;
                        if (Enum.TryParse(name, out shape))
                        {
                            pending.Clear();   // 上一个 case 若没 RequireKey 就到此为止（Instant/None 即空集）
                            pending.Add(shape);
                            if (!result.ContainsKey(shape)) result[shape] = new List<string>();
                        }
                    }
                    else if (line.StartsWith("default:", StringComparison.Ordinal))
                    {
                        pending.Clear();
                    }
                    else if (line.Contains("RequireKey(map, \"", StringComparison.Ordinal))
                    {
                        // 同一行可能有两个 RequireKey（multi_hit 的 count + interval 就是一行里的 &&）
                        int at = 0;
                        while (true)
                        {
                            int hit = line.IndexOf("RequireKey(map, \"", at, StringComparison.Ordinal);
                            if (hit < 0) break;
                            at = hit + "RequireKey(map, \"".Length;
                            int close = line.IndexOf('"', at);
                            if (close <= at) break;
                            string key = line.Substring(at, close - at);
                            for (int p = 0; p < pending.Count; p++) result[pending[p]].Add(key);
                        }
                        pending.Clear();
                    }
                }

                depth += CountOf(line, "{") - CountOf(line, "}");
                if (depth < 0 || (depth == 0 && i > switchAt + 1)) break;   // switch 块结束
            }

            // 只保留真有必需键的形态（Instant / Empower / None 在表里属空集；Empower 自 W2b-5a 起已有
            // 源码 case 分支，但它只接受空参数、不产生任何必需键，与 Instant/None 同为空集口径）
            return result.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", ActiveFile);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray());
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        /// <summary>不重叠计数（源码锁用：同一字面量出现次数）。</summary>
        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
