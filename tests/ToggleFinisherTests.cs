using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P2 小机制片 B ② · 斩马（W05_A02a）：**开关期处决窗口**（toggle × finisher_window）。
    ///
    /// 规格一句话：「finisher execute 与 toggle 结合（开关期常驻斩杀，关停）」。
    /// 落地口径（一条通用规则，不是给某个 id 打补丁）：
    ///   `toggle.enabled` ∧ `finisher_window.enabled` ⇒ 该处决窗口只在**开关态期间**生效；
    ///   开关关掉 / 魂力打空 / 死亡 / 换魂 / 退世界（既有 G45 六条失效路径）⇒ 窗口同步失效。
    ///   非开关技的 finisher_window 逐位保持 P2-3 的施放期口径（本层零消费）。
    ///
    /// 行为后果（怪真的被一刀打死、Boss 只吃倍率）归端内回归单；本文件证明「Core 决策真值 + 编译门 +
    /// 数据形状 + 零额外清场代码」。
    ///
    /// 为什么进 `StaticRuntimeState` 集合：开关账本是**进程级静态表**（与 SkillToggle* 同族测试互踩）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ToggleFinisherTests : IDisposable
    {
        public void Dispose()
        {
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
            SkillToggleFinisherRegistry.Clear();
        }

        // ============================================================================================
        // 一、旁表：只收「开关 + 处决窗口都启用」的定义
        // ============================================================================================

        [Fact]
        public void Registry_CollectsOnlyToggleAndFinisherEnabled()
        {
            var defs = new List<SkillDefV3>
            {
                Def("CUST_TF_OK", toggle: true, finisher: true, execute: true),      // 收
                Def("CUST_TF_TOGGLE_ONLY", toggle: true, finisher: false, execute: true),
                Def("CUST_TF_FINISHER_ONLY", toggle: false, finisher: true, execute: true),
                Def("CUST_TF_FINISHER_DISABLED", toggle: true, finisher: false, execute: false)
            };

            var diag = new List<string>();
            Assert.Equal(1, SkillToggleFinisherRegistry.Register(defs, diag));
            Assert.Equal(1, SkillToggleFinisherRegistry.Count);

            SkillToggleFinisherWindow win;
            Assert.True(SkillToggleFinisherRegistry.TryGet("CUST_TF_OK", out win));
            Assert.True(win.Execute);
            Assert.Equal(SkillFinisherTrigger.LowHp, win.Config.Trigger);
            Assert.Equal(0.3f, win.Config.HpThreshold);
            Assert.Equal(2f, win.Config.Multiplier);
            Assert.False(SkillToggleFinisherRegistry.TryGet("CUST_TF_TOGGLE_ONLY", out win));
            Assert.False(SkillToggleFinisherRegistry.TryGet("CUST_TF_FINISHER_ONLY", out win));
        }

        [Fact]
        public void Registry_RespectsAcceptedSkillIds()
        {
            var defs = new List<SkillDefV3>
            {
                Def("CUST_TF_A", toggle: true, finisher: true, execute: true),
                Def("CUST_TF_B", toggle: true, finisher: true, execute: true)
            };
            var accepted = new HashSet<string>(StringComparer.Ordinal) { "CUST_TF_B" };
            Assert.Equal(1, SkillToggleFinisherRegistry.Register(defs, null, accepted));
            SkillToggleFinisherWindow win;
            Assert.False(SkillToggleFinisherRegistry.TryGet("CUST_TF_A", out win));
            Assert.True(SkillToggleFinisherRegistry.TryGet("CUST_TF_B", out win));
        }

        // ============================================================================================
        // 二、决策：开关态是硬闸（关着零消费 / 开着才斩）
        // ============================================================================================

        [Fact]
        public void Evaluate_ToggleOff_NoExecute()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_OFF", toggle: true, finisher: true, execute: true)
            }, null);

            // 没 Enter ⇒ 开关关着 ⇒ 什么都不发生（哪怕目标 1 血）
            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(
                7001, 0f, 1f, 100f, false);
            Assert.False(hit.Active);
            Assert.False(hit.Execute);
            Assert.Equal(1f, hit.Factor);
        }

        [Fact]
        public void Evaluate_ToggleOn_LowHp_Executes()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_ON", toggle: true, finisher: true, execute: true)
            }, null);
            Assert.True(SkillToggleRuntime.Enter(7002, "CUST_TF_ON", 2, "W05", 0f));

            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(
                7002, 1f, 20f, 100f, false);
            Assert.True(hit.Active);
            Assert.True(hit.Execute);
            Assert.Equal(2f, hit.Factor);
            Assert.Equal("CUST_TF_ON", hit.SkillId);
        }

        [Fact]
        public void Evaluate_AfterToggleExit_NoExecute()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_EXIT", toggle: true, finisher: true, execute: true)
            }, null);
            Assert.True(SkillToggleRuntime.Enter(7003, "CUST_TF_EXIT", 2, "W05", 0f));
            Assert.True(SkillToggleFinisherRules.EvaluateForOwner(7003, 1f, 20f, 100f, false).Execute);

            // 手动关 / 魂力打空 / 死亡 / 换魂 / 退世界 全部走同一条 Exit ⇒ 斩杀立即停
            Assert.True(SkillToggleRuntime.Exit(7003, "CUST_TF_EXIT"));
            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(
                7003, 2f, 20f, 100f, false);
            Assert.False(hit.Active);
            Assert.False(hit.Execute);
        }

        [Fact]
        public void Evaluate_AboveThreshold_NoTrigger()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_HIGH", toggle: true, finisher: true, execute: true)
            }, null);
            Assert.True(SkillToggleRuntime.Enter(7004, "CUST_TF_HIGH", 2, "W05", 0f));

            // 阈值是**严格小于**：30/100 不触发（0.3 = 30%）
            Assert.False(SkillToggleFinisherRules.EvaluateForOwner(7004, 1f, 30f, 100f, false).Active);
            Assert.True(SkillToggleFinisherRules.EvaluateForOwner(7004, 1f, 29.9f, 100f, false).Execute);
        }

        [Fact]
        public void Evaluate_ExecuteNotDeclared_MultiplierOnly()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_MULT", toggle: true, finisher: true, execute: false)
            }, null);
            Assert.True(SkillToggleRuntime.Enter(7005, "CUST_TF_MULT", 2, "W05", 0f));

            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(
                7005, 1f, 10f, 100f, false);
            Assert.True(hit.Active);
            Assert.False(hit.Execute);      // 只吃倍率，不即死
            Assert.Equal(2f, hit.Factor);
        }

        [Fact]
        public void Evaluate_MultipleActiveTakesHighestFactor()
        {
            SkillToggleFinisherRegistry.Register(new[]
            {
                Def("CUST_TF_LOW", toggle: true, finisher: true, execute: true, multiplier: 1.5f),
                Def("CUST_TF_HIGH", toggle: true, finisher: true, execute: true, multiplier: 2.5f)
            }, null);
            Assert.True(SkillToggleRuntime.Enter(7006, "CUST_TF_LOW", 1, "W05", 0f));
            Assert.True(SkillToggleRuntime.Enter(7006, "CUST_TF_HIGH", 2, "W05", 0f));

            SkillToggleFinisherHit hit = SkillToggleFinisherRules.EvaluateForOwner(
                7006, 1f, 10f, 100f, false);
            Assert.Equal(2.5f, hit.Factor);        // 不叠乘：取最强一档
            Assert.Equal("CUST_TF_HIGH", hit.SkillId);
        }

        [Fact]
        public void Evaluate_StaggeredTrigger_IgnoresHp()
        {
            var def = Def("CUST_TF_STAG", toggle: true, finisher: true, execute: true);
            def.FinisherWindow.Trigger = SkillFinisherTrigger.Staggered;
            SkillToggleFinisherRegistry.Register(new[] { def }, null);
            Assert.True(SkillToggleRuntime.Enter(7007, "CUST_TF_STAG", 2, "W05", 0f));

            Assert.True(SkillToggleFinisherRules.EvaluateForOwner(7007, 1f, 90f, 100f, true).Execute);
            Assert.False(SkillToggleFinisherRules.EvaluateForOwner(7007, 1f, 90f, 100f, false).Active);
        }

        // ============================================================================================
        // 三、编译门：开关 + 处决窗口是「零主载荷」的第三条放行面（且只放行这一种形状）
        // ============================================================================================

        [Fact]
        public void CompileGate_ToggleFinisherEmptyPayloads_Compiles()
        {
            SkillDefV3 def = Def("CUST_TF_EMPTY", toggle: true, finisher: true, execute: true);
            def.School = "强攻";
            def.Name = "斩马·开关型";

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error), "开关期处决定义编译失败：" + error);
            Assert.NotNull(plan);
            Assert.Empty(plan.Payloads);
            Assert.NotNull(plan.Extras);
            Assert.NotNull(plan.Extras.FinisherWindow);
            Assert.True(plan.Extras.FinisherWindow.Execute);
        }

        [Fact]
        public void CompileGate_InstantEmptyPayloadsWithoutFinisher_StillRejected()
        {
            SkillDefV3 def = Def("CUST_TF_NOFIN", toggle: true, finisher: false, execute: false);
            def.School = "强攻";
            def.Name = "只有开关";

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Downcast.TryCompile(def, out plan, out error));
            Assert.Contains("payloads 不能为空", error);
        }

        [Fact]
        public void CompileGate_FinisherWithoutToggle_StillRejected()
        {
            // 处决窗口但**不是**开关技：零主载荷不是自然写法（一次性施放没东西可放）⇒ 旧门逐字不变
            SkillDefV3 def = Def("CUST_TF_NO_TOGGLE", toggle: false, finisher: true, execute: true);
            def.School = "强攻";
            def.Name = "一次性处决";

            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Downcast.TryCompile(def, out plan, out error));
            Assert.Contains("payloads 不能为空", error);
        }

        // ============================================================================================
        // 四、数据形状锁：W05_A02a 已经是「真开关 + 真斩杀」
        // ============================================================================================

        [Fact]
        public void Data_W05A02a_IsToggleExecuteWindow()
        {
            SkillDefV3 def = FindBuiltin("W05_A02a");
            Assert.NotNull(def);

            // 片 4a-2 搬库：v4 无 toggle 块 ⇒ 开关期承载搬到 zone 层（B15 过渡，域活性账本 4c-3 接回）。
            // 本锁原意「开关 + 扣租都必须在」在 zone 层等价成立：toggle_origin=1 + drain_spirit_pct>0。
            Assert.Null(def.Toggle);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W05_A02a 缺 toggle_origin=1（斩马的开关期身份丢了）");
            // [规格同步 · 2026-12-26 恢复持续扣魂] 恢复 toggle.drain_per_sec=0.5 ⇒ 落 drain_spirit_pct=0.2
            Assert.Equal("0.2", def.DeliveryParams["drain_spirit_pct"]);

            Assert.NotNull(def.FinisherWindow);
            Assert.True(def.FinisherWindow.Enabled);
            Assert.True(def.FinisherWindow.Execute, "必须声明 execute（只吃倍率 = 没斩杀）");
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
            // 标准分批 a（conform）：0.3 → 0.1（群体治理帽，运行期原本就钳成 0.1 ⇒ 行为不变）。
            Assert.Equal(0.1f, def.FinisherWindow.HpThreshold);
            Assert.Equal(2f, def.FinisherWindow.Multiplier);
            Assert.True(def.FinisherWindow.Cost >= SkillFinisherRules.ExecuteMinCost,
                "即死地板：" + def.FinisherWindow.Cost + " < " + SkillFinisherRules.ExecuteMinCost);

            // 片 4a-1R（尘裁决二）：处决不设独立块 —— v4 的 damage 块属性 execute=1 经适配器后留下一块
            // **中性化**的 damage 载荷（scale 钉 "1"、execute/hp_threshold 剥掉），窗口经 Extras 单源求值。
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[0].Kind);
            Assert.Equal("1", def.Payloads[0].Params["scale"]);
            Assert.False(def.Payloads[0].Params.ContainsKey("execute"));
            Assert.False(def.Payloads[0].Params.ContainsKey("hp_threshold"));
            Assert.False(def.DescAuto);
            Assert.DoesNotContain("缺口占位", def.DisplayDesc ?? "");
            Assert.Contains("斩杀", def.DisplayDesc ?? "");

            // 同一份数据在 lint 下零红（execute 地板、阈值比例、倍率值域全部达标）
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Equal(0, report.RedCount);
        }

        [Fact]
        public void Data_BuiltinExecuteDeclarers_AreExactlyThree()
        {
            // W05_A02b / W06_A07a（P2-3 一次施放型）+ W05_A02a（本片开关型）
            var withExecute = new List<string>();
            foreach (SkillDefV3 def in LoadBuiltin())
            {
                if (def.FinisherWindow != null && def.FinisherWindow.Enabled && def.FinisherWindow.Execute)
                    withExecute.Add(def.SkillId);
            }
            withExecute.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "W05_A02a", "W05_A02b", "W06_A07a" }, withExecute);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static SkillDefV3 Def(string id, bool toggle, bool finisher, bool execute, float multiplier = 2f)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = id,
                WuhunId = "W05",
                Name = "斩马",
                School = "强攻",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Payloads = new List<SkillDefPayloadV3>()
            };
            if (toggle)
            {
                def.Toggle = new SkillDefToggleV3
                {
                    Enabled = true,
                    DrainPerSec = 0.5f,
                    DrainResource = SkillResourceKind.Spirit
                };
            }
            if (finisher)
            {
                def.FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    HpThreshold = 0.3f,
                    Multiplier = multiplier,
                    Cost = SkillFinisherRules.ExecuteMinCost,
                    Execute = execute
                };
            }
            return def;
        }

        private static IReadOnlyList<SkillDefV3> LoadBuiltin()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：" + result.Error);
            return result.Defs;
        }

        private static SkillDefV3 FindBuiltin(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadBuiltin();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            return null;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
