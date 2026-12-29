using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // P2 波 · 片 3 · P2-3「低于阈值即死（execute）」——Core 7 例（p2-wave-spec §2.6）。
    // 判据单源 = SkillFinisherRules（ShouldExecute / IsExecuteImmune / LethalDamage / ExecuteMinCost）；
    // 宿主落点（SkillPayloadExecutor.ExecuteDamage）与 lint 地板由本文件内的源码锁钉住。
    public sealed class SkillFinisherExecuteTests
    {
        // ---------------- 行为用例 ----------------

        [Fact]
        public void ShouldExecute_OnlyWhenTriggerMatched()
        {
            // 只有「声明了 execute」+「本次求值命中触发条件」才走斩杀（T2：35% 血不斩，只吃 ×2.0）
            Assert.True(SkillFinisherRules.ShouldExecute(true, true));
            Assert.False(SkillFinisherRules.ShouldExecute(true, false));
            Assert.False(SkillFinisherRules.ShouldExecute(false, true));
            Assert.False(SkillFinisherRules.ShouldExecute(false, false));

            // 单源表达式锁（变异 M3-2：忽略 triggerMatched ⇒ 满血秒杀）
            string rules = ReadSource("src", "Core", "SkillFinisherRules.cs");
            Assert.Contains("return executeFlag && triggerMatched;", rules);
            // 规则文件禁「1500f / 1e9」类魔数（致死只认 LethalDamageFactor）
            Assert.DoesNotContain("1500f", rules);
            Assert.DoesNotContain("1e9", rules);
        }

        [Fact]
        public void ShouldExecute_FalseWhenFlagOff()
        {
            // T7：79 条空 finisher_window 容器 + 505 基线读不到 execute ⇒ Execute=false ⇒ 旧行为（逐字节）
            var plain = new SkillDefFinisherWindowV3();
            Assert.False(plain.Execute);
            Assert.False(SkillFinisherRules.ShouldExecute(plain.Execute, true));
            // 编译器默认值兜底：未配置（null 容器）在宿主侧同样折成 false
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("return window != null && window.Execute;", executor);

            // 数据面负控：内置库 execute=true 只允许点名的三条（P2-3 两条 + P2 小机制片 B 的开关型 W05_A02a），
            // 其余 1079 条必须零消费
            // 片 4a-2 搬库后语义重写：不再直读 v3 的 `finisher_window.enabled`，而读**随包库本体**
            // （v4 的 damage 块属性 execute=1 经适配器合成 FinisherWindow，片 4a-1R 起不设独立块）
            // —— 断言「同一批三条在运行期仍是 execute」。
            int executeCount = 0;
            var defs = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0])).Defs;
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].FinisherWindow != null && defs[i].FinisherWindow.Execute) executeCount++;
            }
            Assert.Equal(3, executeCount);
        }

        [Fact]
        public void IsExecuteImmune_Boss()
        {
            // T3：Boss 不斩（回落乘率）
            Assert.True(SkillFinisherRules.IsExecuteImmune(true, false, false));
            string rules = ReadSource("src", "Core", "SkillFinisherRules.cs");
            Assert.Contains("return isBoss || isElite || isPlayer;", rules);
        }

        [Fact]
        public void IsExecuteImmune_Player()
        {
            // T5：玩家不斩 ⇒ 玩家侧 death_ward 永不被斩杀绕过（口径登记在规格 §2.5）
            Assert.True(SkillFinisherRules.IsExecuteImmune(false, false, true));
            Assert.False(SkillFinisherRules.IsExecuteImmune(false, false, false));
            // 宿主判据串在同一处（Boss/精英/玩家三参齐喂）
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("SkillFinisherRules.IsExecuteImmune(c.IsBoss(), IsEliteTarget(c), c is Player)", executor);
        }


        [Fact]
        public void ExecuteMinCost_Floor()
        {
            // 地板常量单源（lint 与预算注释共用，宿主禁另写 15）
            Assert.Equal(15f, SkillFinisherRules.ExecuteMinCost);

            // T6：execute=true 但 cost < 地板 ⇒ 红 finisher_execute_cost_low（不拒存 = 仍可保存）
            var low = Def();
            low.FinisherWindow = Window(trigger: SkillFinisherTrigger.LowHp, threshold: 0.3f, multiplier: 2f,
                cost: SkillFinisherRules.ExecuteMinCost - 0.01f, execute: true);
            var lowReport = SkillDefV3Lint.LintSingle(low);
            Assert.Contains(lowReport.Issues, i => i.Code == SkillDefV3Lint.RFinisherExecuteCostLow
                && i.Field == "finisher_window.cost" && i.Severity == SkillDefLintSeverity.Red);
            Assert.False(lowReport.CanSave);   // 红字 ⇒ 工坊拒存（「不拒存」指的是 schema/JSON 读入不拒收）
            // 不拒存口径：同一条定义仍可序列化→反序列化（旧端/加载器不会整条拒收，只当没开）
            SkillDefV3 back;
            string parseError;
            Assert.True(SkillDefV3Json.TryDeserialize(SkillDefV3Json.Serialize(low), out back, out parseError), parseError);
            Assert.True(back.FinisherWindow.Execute);

            // 地板达标 ⇒ 该码不出现（其余既有黄字允许：cost>0 时 finisher_cost_zero 自然消失）
            var ok = Def();
            ok.FinisherWindow = Window(SkillFinisherTrigger.LowHp, 0.3f, 2f, SkillFinisherRules.ExecuteMinCost, true);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues, i => i.Code == SkillDefV3Lint.RFinisherExecuteCostLow);

            // 未声明 execute ⇒ 永远不判（T7：0 代价也不报）
            var off = Def();
            off.FinisherWindow = Window(SkillFinisherTrigger.LowHp, 0.3f, 2f, 0f, false);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(off).Issues, i => i.Code == SkillDefV3Lint.RFinisherExecuteCostLow);

            // 单源：lint 引常量而不是字面量 15
            string lint = ReadSource("src", "Core", "SkillDefV3Lint.cs");
            Assert.Contains("window.Execute && window.Cost < SkillFinisherRules.ExecuteMinCost", lint);
            Assert.Contains("public const string RFinisherExecuteCostLow = \"finisher_execute_cost_low\";", lint);
        }

        // ---------------- 助手 ----------------

        private static SkillDefV3 Def()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_EXEC_LINT",
                WuhunId = "W01",
                School = "强攻",
                Name = "斩杀测试"
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            return def;
        }

        private static SkillDefFinisherWindowV3 Window(
            SkillFinisherTrigger trigger, float threshold, float multiplier, float cost, bool execute)
        {
            return new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = trigger,
                HpThreshold = threshold,
                Multiplier = multiplier,
                Cost = cost,
                Execute = execute
            };
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
