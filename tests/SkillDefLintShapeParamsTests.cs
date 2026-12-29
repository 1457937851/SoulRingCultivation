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
    /// W11-W18 落库波 · 裁决 ②（2026-12-07）：投送形态「要求空参数」的 **lint 红**。
    ///
    /// 背景（真实事故，不是假想）：W11-W18 落库波有 4 条定义写成 `delivery=instant` + `delivery_params{duration}`，
    /// 而语法层 `SkillParamRules.TryValidateDeliveryParams` 对 instant/empower 要求**空字典** ⇒ 这 4 条整条
    /// 编译失败、运行时加载不出。当时 **F2 单条 lint 全绿**（它只查「必需键缺没缺」），一路放到内置库快照锁
    /// 编译才现形 —— 这条红码就是补那个缺口。
    ///
    /// 本文件锁四件事：
    ///  ① 两个「要求空参数」形态写了参数 ⇒ 红码 `delivery_params_rejected_by_shape`（人话 + 建议都带）；
    ///  ② 空参数仍绿、其它形态写自己的合法键仍绿（防把「缺键」与「多键」两类错因搅在一起）；
    ///  ③ 判据**单源**：`SkillParamRules.AcceptsNoDeliveryParams` 是唯一形态清单，lint 与语法层都转调它，
    ///     且两者结论逐形态一致（本文件用双向断言锁住，禁「lint 一套、编译一套」）；
    ///  ④ 源码锁：`SkillDefV3Lint` 的新方法体内不出现形态字面量、`SkillV2Enums` 的 switch 不再写 case 清单
    ///     （删掉转调 ⇒ ③④ 同时红，这就是本条红码的变异自检）。
    /// </summary>
    public sealed class SkillDefLintShapeParamsTests
    {
        // ============================================================================================
        // 一、两个「要求空参数」形态：写参数即红
        // ============================================================================================

        [Fact]
        public void R1_InstantWithParams_IsRed()
        {
            SkillDefV3 def = Def(SkillDelivery.Instant, "duration", "15");
            SkillDefLintIssue issue = SingleWithCode(SkillDefV3Lint.LintSingle(def));

            Assert.Equal("delivery_params", issue.Field);                 // 字段锚：面板能定位到那一行
            Assert.Contains("duration", issue.Message);                   // 人话里必须点名写了哪个键
            Assert.Contains("不接受任何投送参数", issue.Message);
            Assert.False(string.IsNullOrWhiteSpace(issue.Suggestion));    // 建议非空（否则作者只知道错、不知道怎么改）
            Assert.Contains("apply_buff", issue.Suggestion);              // 建议指向合法载体（效果块 duration / persistent_zone）
            Assert.False(SkillDefV3Lint.LintSingle(def).CanSave);          // 红 ⇒ 不可存（编辑器保存门同源）
        }

        [Fact]
        public void R2_EmpowerWithParams_IsRed()
        {
            // empower 与 instant 同属「要求空参数」：窗口与载荷全在 empower 块里，投送阶段无键可收
            SkillDefV3 def = Def(SkillDelivery.Empower, "window_time", "6");
            SkillDefLintIssue issue = SingleWithCode(SkillDefV3Lint.LintSingle(def));

            Assert.Equal("delivery_params", issue.Field);
            Assert.Contains("window_time", issue.Message);
            Assert.False(SkillDefV3Lint.LintSingle(def).CanSave);
        }

        // ============================================================================================
        // 二、反例（防空转 / 防过宽）：空参数绿、其它形态绿
        // ============================================================================================

        [Fact]
        public void R3_EmptyParams_AreGreen_AndCompileAccepts()
        {
            foreach (SkillDelivery shape in new[] { SkillDelivery.Instant, SkillDelivery.Empower })
            {
                SkillDefV3 def = Def(shape);
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape);

                // 语法层同结论：空字典合法（这条防「lint 绿、编译却拒」的断环）
                string error;
                Assert.True(SkillParamRules.TryValidateDeliveryParams(shape, SkillParamMap.Empty, out error),
                    "语法层拒绝了空参数的 " + shape + "：" + error);
            }
        }

        [Fact]
        public void R4_OtherShapes_WithTheirOwnParams_AreGreen()
        {
            // 每个形态用自己的**合法**键（不是「任何参数都红」）：红码必须只对 instant/empower 生效
            var cases = new Dictionary<SkillDelivery, string[]>
            {
                { SkillDelivery.PersistentZone, new[] { "duration", "8" } },
                { SkillDelivery.DashMove, new[] { "distance", "6" } },
                { SkillDelivery.Projectile, new[] { "speed", "20" } },
                { SkillDelivery.ReactiveWindow, new[] { "window", "5" } },
            };
            foreach (var kv in cases)
            {
                SkillDefV3 def = Def(kv.Key, kv.Value);
                Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                    i => i.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape);

                // 语法层也接受（证明这些键是真合法，反例才站得住）
                string error;
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i + 1 < kv.Value.Length; i += 2) dict[kv.Value[i]] = kv.Value[i + 1];
                Assert.True(SkillParamRules.TryValidateDeliveryParams(
                    kv.Key, SkillParamMap.FromDictionary(dict, ""), out error),
                    "语法层拒绝了 " + kv.Key + " 的合法参数：" + error);
            }
        }

        // ============================================================================================
        // 三、判据单源：谓词==唯一清单；lint 结论与语法层逐形态一致
        // ============================================================================================

        [Fact]
        public void R5_PredicateIsTheOnlyShapeList_AndLintAgreesWithCompile()
        {
            // ① 谓词就是那张清单本身：全枚举扫一遍，为真的**恰好** Instant + Empower（多一个/少一个都红）
            var noParamShapes = new List<SkillDelivery>();
            foreach (SkillDelivery shape in Enum.GetValues(typeof(SkillDelivery)))
            {
                if (SkillParamRules.AcceptsNoDeliveryParams(shape)) noParamShapes.Add(shape);
            }
            Assert.Equal(new[] { SkillDelivery.Instant, SkillDelivery.Empower }, noParamShapes);

            // ② 双向一致：非空参数 ⇒ lint 红 ∧ 语法层拒；空参数 ⇒ lint 不红 ∧ 语法层收
            foreach (SkillDelivery shape in noParamShapes)
            {
                var dict = new Dictionary<string, string>(StringComparer.Ordinal) { { "duration", "5" } };
                bool compileOk = SkillParamRules.TryValidateDeliveryParams(
                    shape, SkillParamMap.FromDictionary(dict, ""), out _);
                bool lintRed = HasCode(SkillDefV3Lint.LintSingle(Def(shape, "duration", "5")));

                Assert.False(compileOk, "语法层居然接受了 " + shape + " 的投送参数");
                Assert.True(lintRed, "语法层拒了 " + shape + "，lint 却没出红码 —— 断环（正是本片要补的缺口）");
            }
        }

        // ============================================================================================
        // 三-b、片 B6-a（乙案）C1/M-A：受击修饰键的**唯一例外**
        // ============================================================================================

        [Fact]
        public void R7_InstantWithReactiveModifierOnlySet_IsGreen_BothLayers()
        {
            // 乙案 4 条内置行的出料形状：delivery=instant + 只有受击修饰键组。
            // 例外是**唯一**放行口：谓词 AcceptsNoDeliveryParams 本身仍为 true（R5 锁不动）。
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillReactiveRules.ReactiveWindowParamKey, "1" },
                { SkillReactiveRules.HitTimingParamKey, SkillReactiveRules.HitTimingOnBlock },
                { "window", "5" },
                { "charges", "1" },
            };
            var map = SkillParamMap.FromDictionary(dict, "");

            // 助手自证：修饰键组只有这些键
            Assert.True(SkillParamRules.IsReactiveModifierOnlySet(SkillDelivery.Instant, map));
            Assert.True(SkillParamRules.AcceptsNoDeliveryParams(SkillDelivery.Instant));   // 谓词不动

            // 语法层：例外命中 ⇒ 收
            string error;
            Assert.True(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Instant, map, out error), error);

            // lint 与语法层**同结论**（同一个助手；漏转调 ⇒ 这行红）
            SkillDefV3 def = Def(SkillDelivery.Instant);
            foreach (var kv in dict) def.DeliveryParams[kv.Key] = kv.Value;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape);
        }

        [Fact]
        public void R8_InstantWithMarkerPlusCarrierParam_IsStillRed()
        {
            // 混入载体参数（duration）⇒ 例外不成立（"修饰键组"以外一律不是受击语义）
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillReactiveRules.ReactiveWindowParamKey, "1" },
                { "duration", "5" },
            };
            var map = SkillParamMap.FromDictionary(dict, "");
            Assert.False(SkillParamRules.IsReactiveModifierOnlySet(SkillDelivery.Instant, map));

            string error;
            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Instant, map, out error));
            Assert.Contains("duration", error);

            SkillDefV3 def = Def(SkillDelivery.Instant);
            foreach (var kv in dict) def.DeliveryParams[kv.Key] = kv.Value;
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape);
        }

        [Fact]
        public void R9_ModifierWithoutReactiveMarker_IsStillRed()
        {
            // 没写 reactive_window=1 的 hit_timing ⇒ 例外门槛不成立，仍是 instant 不吃参数
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillReactiveRules.HitTimingParamKey, SkillReactiveRules.HitTimingOnDamage },
            };
            var map = SkillParamMap.FromDictionary(dict, "");
            Assert.False(SkillParamRules.IsReactiveModifierOnlySet(SkillDelivery.Instant, map));

            string error;
            Assert.False(SkillParamRules.TryValidateDeliveryParams(SkillDelivery.Instant, map, out error));
        }

        [Fact]
        public void R10_ReactiveModifierValues_AreValidatedByDomainTables()
        {
            // 值域不在例外助手里重校，但**必须**被上游三道循环校掉（flag 族 0/1 / 枚举词表 / 数值正数）
            string error;
            var badFlag = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillReactiveRules.ReactiveWindowParamKey, "true" },
            };
            Assert.False(SkillParamRules.TryValidateDeliveryParams(
                SkillDelivery.Instant, SkillParamMap.FromDictionary(badFlag, ""), out error));

            var badTiming = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { SkillReactiveRules.ReactiveWindowParamKey, "1" },
                { SkillReactiveRules.HitTimingParamKey, "on_parry" },
            };
            Assert.False(SkillParamRules.TryValidateDeliveryParams(
                SkillDelivery.Instant, SkillParamMap.FromDictionary(badTiming, ""), out error));
            Assert.Contains(SkillReactiveRules.HitTimingOnBlock, error);
        }

        // ============================================================================================
        // 四、源码锁：删掉转调（= 又写第二份清单）必须被抓住
        // ============================================================================================

        [Fact]
        public void R6_SourceLock_LintAndCompileDelegateToSinglePredicate()
        {
            string lint = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillDefV3Lint.cs"));
            string enums = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillV2Enums.cs"));

            // ① lint 侧：必须转调单源谓词，且**新方法体内**不得再写形态字面量
            Assert.Contains("SkillParamRules.AcceptsNoDeliveryParams", lint);
            string lintBody = Slice(lint, "private static void CheckDeliveryParamsRejectedByShape(", "private static void CheckPayloadRequiredKeys(");
            Assert.DoesNotContain("SkillDelivery.", lintBody);
            Assert.Contains("AcceptsNoDeliveryParams(def.Delivery)", lintBody);

            // ② 语法层：instant/empower 的 case 清单已收口到谓词（switch 里不许再出现这两个 case）
            string validate = Slice(enums, "public static bool TryValidateDeliveryParams(", "private static bool CheckBlockStunRange(");
            Assert.Contains("if (AcceptsNoDeliveryParams(delivery))", validate);
            Assert.DoesNotContain("case SkillDelivery.Instant:", validate);
            Assert.DoesNotContain("case SkillDelivery.Empower:", validate);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 Def(SkillDelivery delivery, params string[] kv)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_shape_probe_a1",
                WuhunId = "W01",
                Name = "形状探针",
                Delivery = delivery,
            };
            if (kv != null)
            {
                for (int i = 0; i + 1 < kv.Length; i += 2) def.DeliveryParams[kv[i]] = kv[i + 1];
            }
            return def;
        }

        private static bool HasCode(SkillDefLintReport report)
        {
            return WithCode(report) != null;
        }

        private static SkillDefLintIssue WithCode(SkillDefLintReport report)
        {
            var hits = new List<SkillDefLintIssue>();
            foreach (SkillDefLintIssue issue in report.Issues)
            {
                if (issue.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape) hits.Add(issue);
            }
            return hits.Count == 0 ? null : hits[0];
        }

        private static SkillDefLintIssue SingleWithCode(SkillDefLintReport report)
        {
            var hits = new List<SkillDefLintIssue>();
            foreach (SkillDefLintIssue issue in report.Issues)
            {
                if (issue.Code == SkillDefV3Lint.RDeliveryParamsRejectedByShape) hits.Add(issue);
            }
            Assert.True(hits.Count == 1, "期望恰好 1 条 " + SkillDefV3Lint.RDeliveryParamsRejectedByShape
                + " 红，实际 " + hits.Count + " 条");
            return hits[0];
        }

        /// <summary>从 <paramref name="startMarker"/> 起、到下一个 <paramref name="endMarker"/> 之前的一段源码。</summary>
        private static string Slice(string text, string startMarker, string endMarker)
        {
            int start = text.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.True(start >= 0, "源码里找不到锚点：" + startMarker);
            int end = text.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            Assert.True(end > start, "源码里找不到结束锚点：" + endMarker);
            return text.Substring(start, end - start);
        }

        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
