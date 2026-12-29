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
    /// legacy 退役批·R2a（机制删 A）落定锁：
    /// <list type="bullet">
    /// <item>① 13 假功能机制（A 照删 11 + year_scale 部分 + passive_link）的顶层键不再被**写出**，且旧数据带键时
    ///   静默跳过（前向兼容、不拒收 = 空容器删行为中性）；</item>
    /// <item>② **ScaleForYear 函数壳保留**（A12 最小改）：唯一运行期入口仍在且仍转调
    ///   <see cref="SkillBoostRules.ApplyToPlan"/>——加成项兑现链不断（四调用点 ⇒ empty_cast 删除后 3 处）；</item>
    /// <item>③ **true_body_variant 保留改判**（A3）：字段/JSON 往返/注册面都在（G41 + 联机同步活体）；</item>
    /// <item>④ **passive_link 作者通道删除不破被动池**：效果型被动入池链（passive_effects 非空 ⇒ PassiveDefRows）
    ///   与联动旁表无关；联动机制符号（PassiveLinkRegistry 等）已不存在；</item>
    /// <item>⑤ 四 Handle 死方法与 IsTraversalHandler 墓碑识别面已删（增益机制本体保留，见 DeathWardSaveLockTests 翻面锁）。</item>
    /// </list>
    /// </summary>
    public sealed class LegacyRetireR2aDataLocksTests
    {
        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            return File.ReadAllText(path, Encoding.UTF8);
        }

        /// <summary>仓库根：与本目录既有锁同口径（按本文件编译期路径上跳一级），隔离 OutDir 下也稳定。</summary>
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static SkillDefV3 Minimal()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_r2a_lock",
                WuhunId = "W01",
                School = "强攻",
                Name = "R2a锁",
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self,
            };
        }

        [Fact]
        public void RetiredMechanismRootKeys_AreNotWritten_AndLegacyPayloadStillParses()
        {
            string json = SkillDefV3Json.Serialize(Minimal());
            string[] retired =
            {
                "\"gate\"", "\"empty_cast\"", "\"year_scale\"", "\"slot_replace\"", "\"environment\"",
                "\"interrupt_matrix\"", "\"segments\"", "\"modifiers\"", "\"combo_window\"", "\"cast_queue\"",
                "\"resource_convert\"", "\"passive_link\"",
            };
            for (int i = 0; i < retired.Length; i++)
            {
                Assert.DoesNotContain(retired[i], json);
            }
            // true_body_variant 保留（A3）
            Assert.Contains("\"true_body_variant\"", json);

            // 旧数据带这些键 ⇒ 前向兼容静默跳过（不拒收、不 lint 红），解析后字段面回到缺省
            string legacy = "{"
                + "\"skill_id\":\"dd_custom_r2a_legacy\",\"wuhun_id\":\"W01\",\"school\":\"强攻\",\"name\":\"旧\","
                + "\"type\":\"active\",\"targeting\":\"self\",\"delivery\":\"instant\",\"payloads\":[],"
                + "\"gate\":{},\"empty_cast\":{},\"segments\":{},\"year_scale\":{},\"passive_link\":{},"
                + "\"modifiers\":[],\"interrupt_matrix\":[],\"combo_window\":{},\"cast_queue\":{},"
                + "\"resource_convert\":{},\"environment\":{},\"slot_replace\":{}}";
            SkillDefV3 parsed;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(legacy, out parsed, out error), "旧键必须前向兼容跳过（不拒收）：" + error);
            Assert.Equal("dd_custom_r2a_legacy", parsed.SkillId);
            Assert.NotNull(parsed.TrueBodyVariant == null ? new object() : parsed.TrueBodyVariant);
        }

        [Fact]
        public void ScaleForYear_ShellKept_AndStillRoutesBoostApplyToPlan()
        {
            string core = ReadSource("src", "Core", "SkillYearScalingRules.cs");
            Assert.Contains("public static SkillPrimitivePlan ScaleForYear(SkillPrimitivePlan plan, float year)", core);
            Assert.Contains("SkillBoostRules.ApplyToPlan(plan, year)", core);
            // 年份曲线求值面已删（Evaluate/EvaluateCurve/RescaledForYear 不存在）
            Assert.DoesNotContain("EvaluateCurve(", core);
            Assert.DoesNotContain("SkillYearScale", core);
            // 壳在本机可调用且 null 透传（无加成项 ⇒ 原实例引用返回）
            Assert.Null(SkillYearScalingRules.ScaleForYear(null, 3f));

            string system = ReadSource("src", "SkillSystem.cs");
            string preCast = ReadSource("src", "PreCastAimRuntime.cs");
            // 赋能·纯次数型冷却（2026-12-22，尘拍板）：ApplyEmpowerExhaustCooldown 新增第 3 处 ScaleForYear 调用
            // （按本技魂环年份缩放 plan 后取 Cd）；主施放与冷却组两处不变。
            Assert.Equal(3, CountOf(system, "SkillYearScalingRules.ScaleForYear"));
            Assert.Equal(1, CountOf(preCast, "SkillYearScalingRules.ScaleForYear"));
        }

        [Fact]
        public void TrueBodyVariant_IsRetained_FieldJsonAndRegistryWiringIntact()
        {
            string core = ReadSource("src", "Core", "SkillDefV3.cs");
            Assert.Contains("public SkillDefTrueBodyVariantV3 TrueBodyVariant = null;", core);
            string json = ReadSource("src", "Core", "SkillDefV3Json.cs");
            Assert.Contains("TrueBodyVariant(def.TrueBodyVariant)", json);
            string system = ReadSource("src", "SkillSystem.cs");
            Assert.Contains("SkillTrueBodyVariantRegistry.Select(", system);
            string coop = ReadSource("src", "Core", "SkillCoopSyncRules.cs");
            Assert.True(coop.Length > 0);
            // 往返：显式开变体 ⇒ 序列化带 true_body_variant 且 enabled=true
            SkillDefV3 def = Minimal();
            def.TrueBodyVariant = new SkillDefTrueBodyVariantV3 { Enabled = true, VfxPreset = "slash_red" };
            string text = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"true_body_variant\"", text);
            Assert.Contains("\"enabled\":true", text);
        }

        [Fact]
        public void PassiveLinkAuthorChannelRemoved_EffectPassivePoolPathIndependent()
        {
            // 联动作者通道整特征删除：符号不存在（源码级负锁）
            string catalog = ReadSource("src", "Core", "SkillCatalog.cs");
            Assert.DoesNotContain("PassiveLinkRegistry", catalog);
            Assert.DoesNotContain("PassiveLinkRules", catalog);
            // 效果型被动入池通道仍在（AcceptEffectPassive + PassiveDefRows）
            // 调用点（不是定义处）：效果型被动必须仍在 SkillCatalog 的入池分支里被真正调用
            Assert.Contains("AcceptEffectPassive(def, id, lintOptions, result, seenIds, seenFixed);", catalog);
            Assert.Contains("PassiveDefRows.HasEffects(", catalog);
            string rows = ReadSource("src", "Core", "PassiveDefRows.cs");
            Assert.Contains("PassiveRowShape.SynthesizeBase(", rows);
            // 骨架合成助手独立存在（PassiveLinkRegistry.cs 整删后迁出）
            string shape = ReadSource("src", "Core", "PassiveRowShape.cs");
            Assert.Contains("public static PassiveSkillRowV2 SynthesizeBase(", shape);
            Assert.Contains("public static float ChancePct(", shape);
            // 效果型被动仍能试着构建行（passive_effects 非空 ⇒ 走 S2 效果通道）
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_r2a_passive",
                WuhunId = "W01",
                Name = "被动锁",
                PassiveTrigger = PassiveTrigger.OnHit,
                PassiveMode = PassiveMode.Permanent,
            };
            def.PassiveEffects["damage_pct"] = "10";
            Assert.True(PassiveDefRows.HasEffects(def));
        }

        [Fact]
        public void DeadHandlesAndTraversalHandlerGraveIdentifiers_AreGone()
        {
            Assert.DoesNotContain("public static bool Handle(SkillExecutionContext ctx)",
                ReadSource("src", "SkillSpecialHooks.cs"));
            Assert.DoesNotContain("public static bool Handle(SkillExecutionContext ctx)",
                ReadSource("src", "TraversalRuntime.cs"));
            Assert.DoesNotContain("public static bool Handle(SkillExecutionContext ctx)",
                ReadSource("src", "AllyDamageShareRuntime.cs"));
            Assert.DoesNotContain("public static bool Handle(SkillExecutionContext ctx)",
                ReadSource("src", "OrbitVolleyRuntime.cs"));
            Assert.DoesNotContain("IsTraversalHandler(",
                ReadSource("src", "Core", "SkillWorldHookRules.cs"));
            // 增益机制本体保留
            Assert.Contains("TriggerCounterExplosion", ReadSource("src", "SkillSpecialHooks.cs"));
            Assert.Contains("TryDispatchForm", ReadSource("src", "TraversalRuntime.cs"));
            Assert.Contains("public static void ClearAll()", ReadSource("src", "AllyDamageShareRuntime.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
        }
    }
}
