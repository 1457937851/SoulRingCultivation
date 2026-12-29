using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DouluoDalu;
using Xunit;
using Xunit.Abstractions;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 5（片 A 17 条主动形态 + 片 B 16 条特殊/获取/被动/独特 = 33 条）：魂技工坊「展示模板」契约（2026-12-08）。
    /// <para><b>为什么要有这张表</b>：内置 v3 库 1082 条里有一整批机制「运行时已实装、lint 已校验、专用编辑器已做完，
    /// 但一条范例都没有」（<c>multi_hit</c> / <c>chain_jump</c> / <c>swing_launch</c> 在库里零命中）。玩家在工坊看到
    /// 的是一排永远空的字段，既学不到怎么用，也不知道配出来什么效果。展示模板就是给这些机制各补一条可看可抄的范例，
    /// 顺便让它们被 lint 真跑一遍。</para>
    /// <para><b>本文件锁什么</b>：① 数量与 id 形态（<c>TMPL_showcase_*</c> / <c>CUST_showcase_*</c>）；② 与原型表零交集；
    /// ③ 元数据齐全（照抄 <see cref="SkillDefV3TemplatesTests"/> 的断言集）；④ <c>Meta.Budget</c> 与 G28 真公式逐条一致
    /// （审察修正案 §9 P0-7）；⑤ 逐条 <c>LintSingle</c> 红码白名单只有 <c>required_wuhun_id</c>（黄码只统计不拦截）；
    /// ⑥ 覆盖点逐点断言（40 点：片 A 20 + 片 B 20，输出未覆盖清单）；⑦ <c>true_body_variant</c> 的编译面（该字段零 lint，写错会静默回落主计划）；
    /// ⑧ 「蓄势引爆 ⇄ 引爆」成对锁（联动主动 id + linked_buff 消费槽，删任一端即红）。</para>
    /// </summary>
    public sealed class SkillForgeShowcaseTemplatesTests
    {
        /// <summary>展示模板总条数（片 A 17 + 片 B 16）：数量断言是分片施工的护栏，也防「模板静默丢失」。</summary>
        // legacy 退役批·R2：13 条机制展示模板（segments/combo/cast_queue/modifiers/gate/environment/year_scale/
        // empty_cast/resource_convert/slot_replace/interrupt/passive_link/link_consume）随机制删除 ⇒ 34 条。
        private const int ShowcaseCount = 19;

        /// <summary>片 B 的 6 条被动 slug（<c>Kind=Passive</c>）：其余 17 条片 A + 10 条片 B 都是主动。</summary>
        private static readonly string[] PassiveSlugs =
        {
            "showcase_passive_on_kill",
            "showcase_passive_on_block",
            "showcase_passive_on_dodge",
            "showcase_passive_projectile",
            "showcase_passive_channel"
        };

        /// <summary>
        /// 唯一填了真实 <c>wuhun_id</c> 的模板（<c>showcase_passive_link</c> 的联动壳按武魂入池，§9.3 专项）。
        /// 它同时是唯一**期望零红**的一条：其余 32 条都留空 wuhun_id ⇒ 恰好一条 <c>required_wuhun_id</c>。
        /// </summary>
        // legacy 退役批·R2：唯一挂真实武魂的联动壳模板已随 passive_link 删除 ⇒ 本批后**无**挂武魂模板，
        // 该常量保留为不匹配哨兵（两条按 slug 分支的判据随之退化为「全部留空武魂 / 各 1 条 required_wuhun_id」）。
        private const string WuhunBoundSlug = "__none_after_legacy_retire_r2__";

        /// <summary>允许的红码白名单：32 条留空 <c>wuhun_id</c>，与 14 条原型同口径（归属武魂由「复制为自定义」时绑）。</summary>
        private static readonly string[] RedWhitelist = { SkillDefV3Lint.RRequiredWuhunId };

        private readonly ITestOutputHelper _out;

        public SkillForgeShowcaseTemplatesTests(ITestOutputHelper output)
        {
            _out = output;
        }

        // ============================================================================================
        // 一、数量与 id 形态
        // ============================================================================================

        [Fact]
        public void Showcase_Count_IsDefinedRoster()
        {
            // 33 = 片 A 17 条主动形态 + 片 B 16 条（10 主动 + 6 被动）。
            // 数量断言是护栏：任何一条被误删、或被误并进原型表/模块表，都会在这里先红。
            List<SkillTemplate> list = BuildShowcaseTemplates();
            Assert.Equal(ShowcaseCount, list.Count);

            int passiveCount = 0;
            foreach (SkillTemplate t in list)
            {
                if (t.Definition.Kind == SkillDefKind.Passive) passiveCount++;
            }
            Assert.Equal(PassiveSlugs.Length, passiveCount);
            Assert.Equal(ShowcaseCount - PassiveSlugs.Length, list.Count - passiveCount);
        }

        [Fact]
        public void Showcase_Ids_ArePrefixed_Unique_And_NotBaselineShaped()
        {
            List<SkillTemplate> list = BuildShowcaseTemplates();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var skillIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (SkillTemplate t in list)
            {
                Assert.NotNull(t);
                Assert.NotNull(t.Definition);

                // 模板 id：TMPL_showcase_ 前缀 + 两两唯一（唯一性由目录 Add 的防撞契约担保，这里提前锁）
                Assert.True(t.Id.StartsWith(SkillTemplateRules.Prefix + "showcase_", StringComparison.Ordinal), t.Id);
                Assert.True(SkillTemplateRules.IsValidTemplateId(t.Id), t.Id);
                Assert.True(ids.Add(t.Id), "模板 ID 重复：" + t.Id);

                // 定义 id：CUST_showcase_ 前缀 + 两两唯一（派生自 slug，不得形如 W01_A01 —— 那会与基线派生 id 撞名）
                Assert.True(t.Definition.SkillId.StartsWith(SkillTemplateRules.CustPrefix + "showcase_", StringComparison.Ordinal),
                    t.Definition.SkillId);
                Assert.True(skillIds.Add(t.Definition.SkillId), "定义 skill_id 重复：" + t.Definition.SkillId);
            }
        }

        [Fact]
        public void Showcase_Ids_DoNotCollideWithArchetypes()
        {
            var archetypeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillTemplate t in BuildArchetypes()) archetypeIds.Add(t.Id);

            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                Assert.False(archetypeIds.Contains(t.Id), "展示模板与原型模板撞 id：" + t.Id);
            }
        }

        // ============================================================================================
        // 二、元数据齐全（断言集照抄 tests/SkillDefV3TemplatesTests.cs 的 Archetype_Templates_HaveCompleteMetadata）
        // ============================================================================================

        [Fact]
        public void Showcase_Templates_HaveCompleteMetadata()
        {
            List<SkillTemplate> list = BuildShowcaseTemplates();

            foreach (SkillTemplate t in list)
            {
                Assert.True(SkillTemplateRules.IsValidTemplateId(t.Id), t.Id);
                Assert.NotNull(t.Definition);
                // 片 A 17 条 + 片 B 10 条是主动，片 B 6 条是被动（按 slug 分支，**不**放宽成「两种都行」）
                SkillDefKind expectedKind = IsPassiveSlug(SlugOf(t)) ? SkillDefKind.Passive : SkillDefKind.Active;
                Assert.Equal(expectedKind, t.Definition.Kind);
                Assert.False(string.IsNullOrEmpty(t.Definition.School), t.Id + " 缺流派");
                Assert.False(string.IsNullOrEmpty(t.Meta.School), t.Id + " 元数据缺流派");
                Assert.False(string.IsNullOrEmpty(t.Definition.Name), t.Id + " 缺技能名");
                Assert.True(Enum.IsDefined(typeof(SkillTemplateCategory), t.Meta.Category), t.Id + " 类别非法");
                Assert.True(t.Meta.Tags.Count > 0, t.Id + " 缺标签");
                Assert.False(string.IsNullOrEmpty(t.Meta.Preview), t.Id + " 缺预览描述");
                // 积分片 a（D4）：Meta.Budget = 剩余积分，契约**可负**（余额不足仅参考）——旧锁 ≥0 与可负契约冲突，
                // 改锁有限值（NaN/±Inf 才是真缺陷）。
                Assert.True(float.IsFinite(t.Meta.Budget), t.Id + " 预算分非有限值");
                Assert.True(Enum.IsDefined(typeof(SkillTemplateAimFeedback), t.Interaction.AimFeedback));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateDistanceMode), t.Interaction.DistanceMode));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateCastMode), t.Interaction.CastMode));
                Assert.True(Enum.IsDefined(typeof(SkillTemplateFailFeedback), t.Interaction.FailFeedback));
                Assert.True(SkillTemplateRules.HasConsistentSchool(t), t.Id + " Meta.School 与 Definition.School 漂移");
            }
        }

        [Fact]
        public void Showcase_Templates_AreEnabled_And_NamesFitHud()
        {
            // §9.4：enabled 必须保持 true——置 false 会静默跳过 segments/passive/weapon_filter 等一批 lint 闸，
            // 范例就失去「被校验过一遍」的意义；名字 ≤4 字是 HUD 截断口径（HudViewModel.SkillNameMaxChars）。
            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                Assert.True(t.Definition.Enabled, t.Id + " 被关停了（范例会跳过大量 lint 闸）");
                Assert.True(t.Definition.Name.Length <= HudViewModel.SkillNameMaxChars,
                    t.Id + " 名称超过 " + HudViewModel.SkillNameMaxChars + " 字：" + t.Definition.Name);

                // 除 passive_link 的联动壳（必挂真实武魂）外，全部留空 wuhun_id（归属武魂由「复制为自定义」时绑）。
                // 按 slug 分支：刻意**不**放宽成「空或非空都行」，否则填错武魂的模板会静默溜过。
                if (string.Equals(SlugOf(t), WuhunBoundSlug, StringComparison.Ordinal))
                {
                    Assert.False(string.IsNullOrEmpty(t.Definition.WuhunId), t.Id + " 的联动壳必须挂真实武魂");
                }
                else
                {
                    Assert.Equal("", t.Definition.WuhunId);
                }
            }
        }

        [Fact]
        public void Showcase_Templates_CarryShowcaseTag()
        {
            // §P1-10：首标签固定「展示」，玩家据此在目录里一键筛出这批范例。
            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                Assert.Contains("展示", t.Meta.Tags);
            }
        }

        // ============================================================================================
        // 三、预算一致性（§9 P0-7：逐条覆写成积分引擎真公式，共享 Archetype 工厂的手写字面量一字不动）
        // ============================================================================================

        [Fact]
        public void Showcase_Budget_MatchesIntegralEstimate()
        {
            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                float expected = SkillForgeBudget.Estimate(t.Definition).Total;
                Assert.Equal(expected, t.Meta.Budget);
            }
        }

        // ============================================================================================
        // 四、lint：红码白名单只有 required_wuhun_id（黄码只统计打印，不拦截）
        // ============================================================================================

        [Fact]
        public void Showcase_Lint_RedsStayInsideWuhunWhitelist()
        {
            var whitelist = new HashSet<string>(RedWhitelist, StringComparer.Ordinal);
            var violations = new List<string>();
            var yellowTally = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var perItem = new StringBuilder();
            int yellowTotal = 0;

            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                string slug = SlugOf(t);
                int expectedReds = ExpectedRedCount(slug);
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(t.Definition);
                var reds = new List<string>();
                var yellows = new List<string>();
                foreach (SkillDefLintIssue issue in report.Issues)
                {
                    if (issue.Severity == SkillDefLintSeverity.Red)
                    {
                        reds.Add(issue.Code);
                        if (!whitelist.Contains(issue.Code))
                        {
                            violations.Add(t.Id + " → 红 " + issue.Code + "（" + issue.Field + "）：" + issue.Message);
                        }
                        continue;
                    }
                    yellows.Add(issue.Code);
                    yellowTotal++;
                    int seen;
                    yellowTally.TryGetValue(issue.Code, out seen);
                    yellowTally[issue.Code] = seen + 1;
                }

                // 白名单只放行 required_wuhun_id 一个码，所以下面的「恰好 N 条」同时挡住了「混进第二条别的红却被放行」。
                // （只是恰好被白名单放行的话，白名单就成了遮羞布）。例外是 passive_link：它的联动壳必须挂真实武魂，
                // 其余 32 条留空 wuhun_id（期望 1 红），它填了真实武魂（期望 0 红）。
                // 逐条红/黄清单打印：验收时能一眼看出「哪条多了一个码」，不用再捞 LintSingle 内部。
                perItem.Append(t.Id)
                    .Append(" → 红[").Append(reds.Count == 0 ? "-" : string.Join(",", reds.ToArray())).Append("]")
                    .Append(" 黄[").Append(yellows.Count == 0 ? "-" : string.Join(",", yellows.ToArray())).Append("]")
                    .AppendLine();

                // 按 slug 分支判定（禁全局放宽），不做「红数 ≥ 0 就算过」的宽放。
                Assert.True(reds.Count == expectedReds,
                    t.Id + " 期望 " + expectedReds.ToString(CultureInfo.InvariantCulture) + " 条红，实际 "
                    + reds.Count.ToString(CultureInfo.InvariantCulture) + " 条：" + string.Join(",", reds.ToArray()));
            }

            _out.WriteLine(perItem.ToString());

            // 黄码单独统计打印（不作为失败依据：黄 = 可保存但会被钳/无效果，作者面合法）。
            var sb = new StringBuilder();
            sb.Append("展示模板黄码统计（不拦截）：共 ").Append(yellowTotal.ToString(CultureInfo.InvariantCulture)).Append(" 条");
            foreach (var kv in yellowTally)
            {
                sb.Append("；").Append(kv.Key).Append("×").Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            _out.WriteLine(sb.ToString());

            Assert.True(violations.Count == 0, "白名单外的 lint 红：\n" + string.Join("\n", violations.ToArray()));
        }

        // ============================================================================================
        // 五、覆盖点逐点断言（40 点 = 片 A 20 + 片 B 20；每个点 = 「至少一条模板满足」，未满足的列进未覆盖清单）
        // ============================================================================================

        // ============================================================================================
        // 六、true_body_variant 编译面（§9.4 / P1-6）
        // 该字段**零 lint 覆盖**（CheckRange 家族不碰它）⇒ 结构写错不会有任何红黄，运行时会静默回落主计划。
        // 唯一能提前发现的闸门 = 走运行期同一条链路：先 BuildTrueBodyVariant 合成变体定义，再 TryCompile。
        // ============================================================================================

        [Fact]
        public void Showcase_TrueBodyVariant_CompilesThroughMigrationChain()
        {
            SkillTemplate target = null;
            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                if (string.Equals(t.Id, "TMPL_showcase_truebody_form", StringComparison.Ordinal)) { target = t; break; }
            }
            Assert.NotNull(target);
            Assert.NotNull(target.Definition.TrueBodyVariant);
            Assert.True(target.Definition.TrueBodyVariant.Enabled);

            // ① 主计划可编译（变体是在主定义上「浅拷贝 + 覆盖」出来的，主定义本身跑不起来就没意义）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(target.Definition, out plan, out error), error);
            Assert.NotNull(plan);

            // ② 变体合成 + 变体计划可编译（这条才是「写错会静默回落」的真正防线）
            SkillDefV3 variant;
            Assert.True(SkillDefV3Migrator.BuildTrueBodyVariant(target.Definition, out variant, out error), error);
            Assert.NotNull(variant);
            Assert.Null(variant.TrueBodyVariant);   // 防递归：变体定义自身不再携变体
            Assert.True(variant.Payloads.Count == target.Definition.TrueBodyVariant.Payloads.Count,
                "变体载荷未整体覆盖主定义");

            SkillPrimitivePlan variantPlan;
            Assert.True(SkillDefV3Migrator.TryCompile(variant, out variantPlan, out error), error);
            Assert.NotNull(variantPlan);
        }

        // ============================================================================================
        // 六-b、运行时通道面：27 条主动必须过 <see cref="SkillDefV3Migrator.TryCompile"/>；
        //       6 条被动走 passive_effects / passive_link 两条通道之一（被动**不走**原语计划：它没有 payloads）
        // ============================================================================================

        // ============================================================================================
        // 六-c、「蓄势引爆 ⇄ 引爆」成对锁（把「半哑」钉成回归锁）
        // 半哑成因：媒介的消耗判据是 <see cref="PassiveLinkRules.ShouldConsume"/>（armed 快照 + 本发成功），
        // **完全不看 modifiers** ⇒ 删掉主动的 linked_buff 槽后媒介照样被摘走、增伤却归零（比「没反应」更像 bug）。
        // 所以这条锁必须同时盯两端：
        //   ① 被动 passive_link.active_skill_id 指着主动的 skill_id（改任一端 ⇒ 红）
        //   ② 主动恰好一个 linked_buff × multiply 1.5 且付了代价（删槽 / 改 tag / 改 op / 改值 / 抹掉代价 ⇒ 红）
        // 只锁①挡不住「媒介被白吃」——那正是本条存在的理由。
        // ============================================================================================

        // ============================================================================================
        // 七、接线：只插在新 def 重载里，旧 row 重载一字不动
        // ============================================================================================


        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>模板 id → slug（去掉 <see cref="SkillTemplateRules.Prefix"/> 前缀，如 <c>showcase_passive_link</c>）。</summary>
        private static string SlugOf(SkillTemplate t)
        {
            string id = t == null ? "" : (t.Id ?? "");
            return id.StartsWith(SkillTemplateRules.Prefix, StringComparison.Ordinal)
                ? id.Substring(SkillTemplateRules.Prefix.Length)
                : id;
        }

        private static bool IsPassiveSlug(string slug)
        {
            for (int i = 0; i < PassiveSlugs.Length; i++)
            {
                if (string.Equals(PassiveSlugs[i], slug, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>该 slug 期望的 lint 红码条数（按 slug 分支，不做全局放宽）。</summary>
        private static int ExpectedRedCount(string slug)
        {
            return string.Equals(slug, WuhunBoundSlug, StringComparison.Ordinal) ? 0 : 1;
        }

        private static List<SkillTemplate> BuildShowcaseTemplates()
        {
            return SkillDefV3TemplateSeeds.BuildShowcaseTemplates();
        }

        private static List<SkillTemplate> BuildArchetypes()
        {
            return SkillDefV3TemplateSeeds.BuildArchetypes();
        }

        /// <summary>按 slug 取展示模板（找不到返回 null；调用方自行断言）。</summary>
        private static SkillTemplate FindBySlug(string slug)
        {
            foreach (SkillTemplate t in BuildShowcaseTemplates())
            {
                if (string.Equals(SlugOf(t), slug, StringComparison.Ordinal)) return t;
            }
            return null;
        }

        private static KeyValuePair<string, Func<SkillDefV3, bool>> Point(string name, Func<SkillDefV3, bool> predicate)
        {
            return new KeyValuePair<string, Func<SkillDefV3, bool>>(name, predicate);
        }

        private static bool HasParam(Dictionary<string, string> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key)) return false;
            string raw;
            return dict.TryGetValue(key, out raw) && raw != null && raw.Trim().Length > 0;
        }

        private static float ParseFloat(Dictionary<string, string> dict, string key)
        {
            float value;
            if (dict != null && key != null && dict.TryGetValue(key, out string raw)
                && SkillParamSyntax.TryParseNumber(raw == null ? "" : raw.Trim(), out value))
            {
                return value;
            }
            return 0f;
        }

        /// <summary>被动效果容器里存在该键且取值非空（用于覆盖点：要求「确实写了一个有值的槽」）。</summary>
        private static bool HasEffect(Dictionary<string, string> dict, string key)
        {
            return HasParam(dict, key);
        }

        /// <summary>参数键取值等于给定线名（忽略空白与大小写）。</summary>
        private static bool HasEffectValue(Dictionary<string, string> dict, string key, string expected)
        {
            if (dict == null || string.IsNullOrEmpty(key) || expected == null) return false;
            string raw;
            if (!dict.TryGetValue(key, out raw) || raw == null) return false;
            return string.Equals(raw.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool AnyPayload(SkillDefV3 def, Func<SkillDefPayloadV3, bool> predicate)
        {
            if (def == null || def.Payloads == null) return false;
            for (int i = 0; i < def.Payloads.Count; i++)
            {
                SkillDefPayloadV3 p = def.Payloads[i];
                if (p != null && predicate(p)) return true;
            }
            return false;
        }

        /// <summary>`unit=` 的值能归一化回 <see cref="SkillSummonUnitCatalog"/> 的 5 只池内 prefab。</summary>
        private static bool SummonUnitKnown(Dictionary<string, string> parameters)
        {
            string raw, prefabName;
            if (parameters == null || !parameters.TryGetValue(SkillEntityParamKeys.Unit, out raw)) return false;
            return !string.IsNullOrEmpty(raw) && SkillSummonUnitCatalog.TryNormalize(raw, out prefabName);
        }

        /// <summary>传送目的地能解成四态之一（`none` 被规则层拒收 ⇒ 这里自然为 false）。</summary>
        private static bool TeleportDestinationResolves(Dictionary<string, string> parameters)
        {
            string raw;
            if (parameters == null || !parameters.TryGetValue(SkillDisplacementRules.DestinationModeKey, out raw)) return false;
            SkillDestinationMode mode;
            string error;
            return SkillDisplacementRules.TryResolveTeleportDestinationMode(raw, out mode, out error);
        }

    }
}
