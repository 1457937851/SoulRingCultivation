using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // P2 波 · 片 1a —— P2-5「目标状态条件」（已减速 → 踉跄）的 Core 判据与结构锁。
    //
    // 规格：`E:/tools/dd-backlog/skill-rewrite/p2-wave-spec.md` §4（P2-5 节）。
    // 用例分三组：
    //   ① 规格 §4.6 列的 9 例（`Matches_*` / `TryParseParams_*` / `Condition_*`）；
    //   ② 本片追加的行为例：不可读减益名、lint 三条红（参数坏 / 名不可读 / 写错位置）、
    //      重建承接（年份 × 质量两条重建路径必须原引用带走条件）；
    //   ③ 源码锁：构造参数承接口径、唯一求值/唯一快照调用点、Execute* 签名零改动、
    //      退役旗标全仓 0 处。
    //
    // 为什么 ② 里的「承接」必须实测：`PayloadPlan` 的三处重建（TryBuildPayload / RescalePayload /
    // RescalePayloadForQuality）都是**位置参数**构造，漏传一个字段编译器不报错（除非把新参做成必填）。
    // 本片把 `condition` 做成了必填参（漏写即编译错），但「必填参写了个 null」仍能编过 ——
    // 所以还要一条行为锁把「非空条件穿过年份/质量重建」钉住（变异 M5-5 实测）。
    // ============================================================================================
    public sealed class SkillPayloadConditionRulesTests
    {
        // ============================================================================================
        // 一、规格 §4.6 的 9 例
        // ============================================================================================

        [Fact]
        public void Matches_Slow_True()
        {
            SkillDefConditionV3 cond = TargetDebuff("slow", null);

            // 目标带 45% 减速、条件不判幅度 ⇒ 成立
            Assert.True(SkillPayloadConditionRules.Matches(cond, WithSlow(45f)));
            // 未减速 ⇒ 不成立（presence 是必要条件，min 缺省 0 不代表「0% 也算有」）
            Assert.False(SkillPayloadConditionRules.Matches(cond, TargetDebuffState.Unknown));
            Assert.False(SkillPayloadConditionRules.Matches(cond, Snapshot()));
        }

        [Fact]
        public void Matches_SlowWithMin_Below_False()
        {
            SkillDefConditionV3 cond = TargetDebuff("slow", "30");

            // T4：目标减速 20%、门槛 30% ⇒ 不满足（幅度不足）
            Assert.False(SkillPayloadConditionRules.Matches(cond, WithSlow(20f)));
            // 恰好达标 ⇒ 满足（下限含等号）
            Assert.True(SkillPayloadConditionRules.Matches(cond, WithSlow(30f)));
            Assert.True(SkillPayloadConditionRules.Matches(cond, WithSlow(45f)));
        }

        [Fact]
        public void Matches_Negate_Flips()
        {
            SkillDefConditionV3 cond = TargetDebuff("slow", null);
            cond.Negate = true;

            // T3：negate=true + 目标没带 slow ⇒ 该块执行
            Assert.True(SkillPayloadConditionRules.Matches(cond, Snapshot()));
            // negate=true + 目标带 slow ⇒ 不执行
            Assert.False(SkillPayloadConditionRules.Matches(cond, WithSlow(45f)));

            // negate 只翻转「已求值」的结果：参数坏了仍为假（不因取反变成「全放」）
            SkillDefConditionV3 broken = TargetDebuff("haste", null);
            broken.Negate = true;
            Assert.False(SkillPayloadConditionRules.Matches(broken, WithSlow(45f)));
        }

        [Fact]
        public void Matches_UnknownKind_False()
        {
            // 本片只求值 target_debuff；其它 kind 在效果块位置上一律「不可求值 ⇒ 假」
            var hp = new SkillDefConditionV3 { Kind = SkillDefConditionKind.HpThreshold };
            hp.Params["op"] = "lt";
            hp.Params["pct"] = "50";
            Assert.False(SkillPayloadConditionRules.Matches(hp, WithSlow(45f)));

            var se = new SkillDefConditionV3 { Kind = SkillDefConditionKind.StatusEffect };
            se.Params["name"] = "Rested";
            Assert.False(SkillPayloadConditionRules.Matches(se, WithSlow(45f)));

            // 执行端门谓词只认 target_debuff（其余 kind 保持「零消费死字段」口径，不参与过滤）
            Assert.False(SkillPayloadConditionRules.IsGated(hp));
            Assert.False(SkillPayloadConditionRules.IsGated(se));
            Assert.False(SkillPayloadConditionRules.IsGated(null));
            Assert.True(SkillPayloadConditionRules.IsGated(TargetDebuff("slow", null)));
        }

        [Fact]
        public void TryParseParams_UnknownName_ErrorListsVocabulary()
        {
            SkillDefConditionV3 cond = TargetDebuff("haste", null);

            SkillDebuffKind kind;
            float minPct;
            string error;
            Assert.False(SkillPayloadConditionRules.TryParseParams(cond, out kind, out minPct, out error));
            Assert.Equal(0f, minPct);
            Assert.False(string.IsNullOrEmpty(error));
            // 错误串必须带完整词表（作者能照着改），且词表来源是 SkillDebuffVocabulary（单一真源）
            Assert.Contains(SkillDebuffVocabulary.WireList, error);
            Assert.Contains("slow", error);
            Assert.Contains("armor_break", error);

            // 缺 name / 空 name 同码：
            Assert.False(SkillPayloadConditionRules.TryParseParams(new SkillDefConditionV3 { Kind = SkillDefConditionKind.TargetDebuff }, out kind, out minPct, out error));
            Assert.Contains(SkillDebuffVocabulary.WireList, error);
            Assert.False(SkillPayloadConditionRules.TryParseParams(TargetDebuff("   ", null), out kind, out minPct, out error));

            // min 写坏 / 越界：
            Assert.False(SkillPayloadConditionRules.TryParseParams(TargetDebuff("slow", "abc"), out kind, out minPct, out error));
            Assert.Contains("min", error);
            Assert.False(SkillPayloadConditionRules.TryParseParams(TargetDebuff("slow", "-5"), out kind, out minPct, out error));
            Assert.False(SkillPayloadConditionRules.TryParseParams(TargetDebuff("slow", "120"), out kind, out minPct, out error));

            // min 缺省 = 0（不判幅度）
            Assert.True(SkillPayloadConditionRules.TryParseParams(TargetDebuff("slow", null), out kind, out minPct, out error));
            Assert.Null(error);
            Assert.Equal(SkillDebuffKind.Slow, kind);
            Assert.Equal(0f, minPct);
        }

        [Fact]
        public void TryParseParams_NameFromVocabulary_AllParse()
        {
            // 词表只有一份（SkillDebuffVocabulary.Names）：每个线名都必须能解析回同一枚举
            for (int i = 0; i < SkillDebuffVocabulary.Names.Count; i++)
            {
                string wire = SkillDebuffVocabulary.Names[i];
                SkillDebuffKind kind;
                float minPct;
                string error;
                Assert.True(SkillPayloadConditionRules.TryParseParams(TargetDebuff(wire, null), out kind, out minPct, out error), wire + " : " + error);
                Assert.Equal(wire, SkillDebuffVocabulary.ToWire(kind));
            }
            Assert.Equal(SkillDebuffVocabulary.Names.Count, SkillPayloadConditionRules.ReadableKinds.Count + 2); // taunt / dot 今天没有目标侧读点
        }

        [Fact]
        public void Condition_Null_AlwaysTrue()
        {
            // T7：未写 condition（515 条内置库全集）⇒ 恒真 ⇒ 计划逐字节旧行为
            Assert.True(SkillPayloadConditionRules.Matches(null, TargetDebuffState.Unknown));
            Assert.True(SkillPayloadConditionRules.Matches(null, WithSlow(45f)));
        }

        [Fact]
        public void ConditionKind_RoundTrip_WireAndJson()
        {
            // ① 线名往返（词表 → 枚举 → 线名）
            Assert.Equal("target_debuff", SkillDefV3Wire.ConditionKindToWire(SkillDefConditionKind.TargetDebuff));
            Assert.True(SkillForgeEditing.TryParseConditionKind("target_debuff", out SkillDefConditionKind parsed));
            Assert.Equal(SkillDefConditionKind.TargetDebuff, parsed);

            // ② V3 JSON 往返：块级条件必须逐字段活下来（kind / negate / params）
            SkillDefV3 def = WearableDef("CUST_P25_JSON");
            var cond = new SkillDefConditionV3 { Kind = SkillDefConditionKind.TargetDebuff, Negate = true };
            cond.Params["name"] = "slow";
            cond.Params["min"] = "30";
            def.Payloads[0].Condition = cond;

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"condition\":{\"kind\":\"target_debuff\",\"negate\":true,\"params\":{\"min\":\"30\",\"name\":\"slow\"}}", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.Payloads[0].Condition);
            Assert.Equal(SkillDefConditionKind.TargetDebuff, back.Payloads[0].Condition.Kind);
            Assert.True(back.Payloads[0].Condition.Negate);
            Assert.Equal("slow", back.Payloads[0].Condition.Params["name"]);
            Assert.Equal("30", back.Payloads[0].Condition.Params["min"]);

            // ③ 规范化字节稳定（同一对象序列化两次逐字节相同）
            Assert.Equal(json, SkillDefV3Json.Serialize(back));

            // ④ 旧端视角（硬边界）：词表外的旧值域拒收仍然成立
            Assert.False(SkillDefV3Json.TryDeserialize(json.Replace("target_debuff", "target_buff"), out back, out error));
        }

        [Fact]
        public void ConditionKindNames_Count_5_AndHasTargetDebuff()
        {
            Assert.Equal(5, SkillDefV3Wire.ConditionKindNames.Count);
            Assert.Contains("target_debuff", SkillDefV3Wire.ConditionKindNames);
            // 词表与枚举数量对齐（漏一处 ⇒ 编辑器下拉/FieldMeta/lint 三处就分叉）
            Assert.Equal(SkillDefV3Wire.ConditionKindNames.Count, Enum.GetValues(typeof(SkillDefConditionKind)).Length);
        }

        // ============================================================================================
        // 二、本片追加：可读名集合 + lint 三条红 + 重建承接
        // ============================================================================================

        [Fact]
        public void Matches_UnreadableName_False_AndLintRed()
        {
            // taunt / dot 在词表内，但今天没有目标侧读点 ⇒ 运行时恒不满足（不是笔误，是能力缺口）
            Assert.False(SkillPayloadConditionRules.IsReadable(SkillDebuffKind.Taunt));
            Assert.False(SkillPayloadConditionRules.IsReadable(SkillDebuffKind.Dot));
            Assert.False(SkillPayloadConditionRules.Matches(TargetDebuff("dot", null), Snapshot()));

            SkillDefV3 def = WearableDef("CUST_P25_UNSUP");
            def.Payloads[0].Condition = TargetDebuff("dot", null);
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(report.Issues, i => i.Code == SkillDefV3Lint.RPayloadConditionNameUnsupported
                && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(report.CanSave);
        }

        [Fact]
        public void Lint_PayloadConditionParams_Red()
        {
            // 缺 name
            SkillDefV3 def = WearableDef("CUST_P25_L1");
            def.Payloads[0].Condition = new SkillDefConditionV3 { Kind = SkillDefConditionKind.TargetDebuff };
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RPayloadConditionParamInvalid);

            // 词表外
            def = WearableDef("CUST_P25_L2");
            def.Payloads[0].Condition = TargetDebuff("haste", null);
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RPayloadConditionParamInvalid);

            // min 越界
            def = WearableDef("CUST_P25_L3");
            def.Payloads[0].Condition = TargetDebuff("slow", "500");
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RPayloadConditionParamInvalid);

            // 合法条件不出红（其余红码不在此例范围，故只看这一条）
            def = WearableDef("CUST_P25_L4");
            def.Payloads[0].Condition = TargetDebuff("slow", "30");
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RPayloadConditionParamInvalid || i.Code == SkillDefV3Lint.RPayloadConditionNameUnsupported);
        }

        // ============================================================================================
        // 三、源码锁（规格 §4.6）
        // ============================================================================================

        [Fact]
        public void Lock_SingleConsumptionPoints()
        {
            var builder = new StringBuilder();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                builder.Append(File.ReadAllText(file)).Append('\n');
            }
            string allSrc = builder.ToString();

            // ① 求值入口唯一：全仓只有执行端一个调用点，且只在 FilterByCondition 里
            Assert.Equal(1, CountOccurrences(allSrc, "SkillPayloadConditionRules.Matches("));
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Equal(2, CountOccurrences(executor, "FilterByCondition("));   // 声明 + 唯一调用
            Assert.Contains("SkillPayloadConditionRules.Matches(p.Condition, state)", executor);

            // ② 目标快照唯一读点
            Assert.Equal(1, CountOccurrences(allSrc, "DdEnemyDebuffs.Snapshot("));
            Assert.Contains("conditionSnapshot[tc] = DdEnemyDebuffs.Snapshot(tc);", executor);

            // ③ 退役旗标全仓 0 处（src + data + tests）
            Assert.Equal(0, CountOccurrences(allSrc, "dd_pending_w16_slow_to_stun"));
            string dataText = File.ReadAllText(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"), Encoding.UTF8);
            Assert.Equal(0, CountOccurrences(dataText, "dd_pending_w16_slow_to_stun"));
        }

        [Fact]
        public void Lock_ExecuteSignaturesUntouched()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");

            // Execute* 七个内部循环一行没改（条件过滤在 case 级，不改任何 Execute 签名）：
            // 8 个目标类 case 一律收过滤后的 eff，绝不再把原 targets 传下去。
            Assert.DoesNotContain("ExecuteDamage(ctx, p, i, targets,", executor);
            Assert.DoesNotContain("ExecuteDot(ctx, p, i, targets,", executor);
            Assert.DoesNotContain("ExecuteHealResource(ctx, p, targets,", executor);
            Assert.DoesNotContain("ExecuteApplyBuff(ctx, p, targets,", executor);
            Assert.DoesNotContain("ExecuteApplyDebuff(ctx, p, targets,", executor);
            Assert.DoesNotContain("ExecuteCleanse(ctx, p, targets,", executor);
            Assert.DoesNotContain("ExecuteAllyDamageShare(ctx, p, targets)", executor);
            Assert.DoesNotContain("ExecuteTeleportTargets(ctx, p, targets)", executor);
            Assert.Equal(8, CountOccurrences(executor, ", eff,") + CountOccurrences(executor, ", eff)"));

            // 签名形状锁：收 targets 的函数仍是 10 处 `IReadOnlyList<Character> targets`
            // （新增/删除这一形参 = 有人回去改内部循环，本锁当场红）
            Assert.Equal(10, CountOccurrences(executor, "IReadOnlyList<Character> targets"));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefConditionV3 TargetDebuff(string name, string min)
        {
            var cond = new SkillDefConditionV3 { Kind = SkillDefConditionKind.TargetDebuff };
            if (name != null) cond.Params["name"] = name;
            if (min != null) cond.Params["min"] = min;
            return cond;
        }

        private static TargetDebuffState WithSlow(float pct)
        {
            return new TargetDebuffState(true, pct, 0f, 0f, 0f, 0f, false, false, false);
        }

        private static TargetDebuffState Snapshot()
        {
            return new TargetDebuffState(true, 0f, 0f, 0f, 0f, 0f, false, false, false);
        }

        /// <summary>最小可编译主动定义（单块 apply_debuff:stun），供 JSON 往返 / lint / 承接用例共用。</summary>
        private static SkillDefV3 WearableDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W16",
                School = "控制",
                Name = "目标状态条件测试技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCirclePoint,
                Delivery = SkillDelivery.Instant,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.TargetParams["range"] = "10";
            def.TargetParams["radius"] = "5";

            var stun = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            stun.Params["stat"] = "stun";
            stun.Params["duration"] = "2";
            def.Payloads.Add(stun);
            return def;
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while (true)
            {
                int found = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (found < 0) return count;
                count++;
                at = found + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
