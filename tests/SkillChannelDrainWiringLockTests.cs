using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// W2b-1（B7）`channel.drain` 运行时**接线**源码锁。
    ///
    /// 为什么需要源码锁：两个扣魂点在 `MonoBehaviour.Update` 里（Unity 宿主层），而 tests 工程只引用
    /// Core（`tests/DouluoDalu.Tests.csproj` 无 Unity 引用）⇒ 离线无法实例化这两个组件，只能锁
    /// 「源码里必须出现/必须不出现什么」。纪律：先 `StripComments` 再匹配（注释里同名串会假绿）。
    /// 数值契约（真值表 / 位级基线 / 预算上下界 / 退费口径 / 曲线真生效）在 `SkillChannelDrainCurveTests`。
    ///
    /// 闸门 B-1（判决「处置方案 2」）后的口径：
    ///   点① 主脉冲 = `SpiritDrainPerSec × Evaluate(Extras.Channel.Drain, tick.Elapsed) × max(0.1, interval)`；
    ///   点② 飞剑   = `Mathf.Max(5, spirit_cost) × Evaluate(专用曲线三键, Time.time - StartedAt)`
    ///              —— 基准是生产现值（不乘 interval），曲线走**专用字段快照**，因为本类 `Init()` 会把
    ///              `_v2Ctx` 清空 ⇒ 读 `_v2Ctx` 的曲线在生产上永不生效（B-1 根因）。
    ///
    /// 锁的七件事：
    ///   ① 两扣魂点都走**同一个**求值器 `SkillChannelCurveRules.Evaluate`（各恰 1 处）；
    ///   ② 横轴 = 已引导秒数（`tick.Elapsed` / `Time.time - StartedAt`），**不是** duration 峰值；
    ///   ③ 曲线倍数真的进了被扣除的那个乘积，且点②的基准是 `Mathf.Max(5, spirit)`（不是 `spirit_drain_per_sec`）；
    ///   ④ 点②的曲线三键来自 `InitFromContext` 的专用字段快照（不依赖已死的 `_v2Ctx`），`Init()` 回中性；
    ///   ⑤ 账本记的是那个实扣变量（退费自然含缩放额），施放首扣不吃曲线；
    ///   ⑥ 预算侧仍用同一 `Evaluate` 且横轴仍是末刻峰值（B7 §6.3「保守不双算」的对侧）；
    ///   ⑦ 历史路径（`DdWhirlwindChannel` 的猜词逐 pulse 扣费）明确不在本片范围。
    /// </summary>
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**不读**进程级静态注入面——全部是源码文本锁（StripComments 后比对）
    /// + 读 SkillIntegralRates 常量（进程启动构一次的只读表）⇒ 不挂 [Collection]。
    /// </summary>
    public sealed class SkillChannelDrainWiringLockTests
    {
        private const string PrimitiveFile = "DdPrimitiveChannel.cs";
        private const string ProjectilesFile = "SkillProjectiles.cs";
        private const string BudgetFile = "SkillForgeBudget.cs";

        // ============================================================================================
        // ① 两扣魂点同接曲线单源（计数锁 + 全 src 扫描）
        // ============================================================================================

        [Fact]
        public void BothDrainSites_CallTheSameCurveEvaluator_WithChannelDrain()
        {
            string prim = PrimitiveUpdate();
            string swords = SwordsUpdate();

            // 主脉冲（channel_hold）：Evaluate 恰 1 次，读 Extras.Channel.Drain，横轴 tick.Elapsed
            Assert.Equal(1, CountOf(prim, "SkillChannelCurveRules.Evaluate("));
            Assert.Contains("SkillChannelCurveRules.Evaluate(_ctx.Plan.Extras?.Channel?.Drain, tick.Elapsed)", prim);

            // 万剑归宗（orbit_weapon_volley）：Evaluate 恰 1 次，读专用三键快照，横轴 Time.time - StartedAt
            Assert.Equal(1, CountOf(swords, "SkillChannelCurveRules.Evaluate("));
            Assert.Contains("SkillChannelCurveRules.Evaluate(_drainCurveKind, _drainRate, _drainCap, Time.time - StartedAt)", swords);
        }

        [Fact]
        public void CurveEvaluatorCallCount_IsExactlyOnePerRuntimeFile()
        {
            // 口径（N-1 订正）：本条锁扫 **src/** 下所有非 Core 文件**，断言含该调用的运行时文件集合恰为这两份、
            // 且每份恰 1 处。原版名叫「AcrossRuntimeFiles」但实际只数两份文件，第三个运行时文件塞一处会静默放行。
            // **天花板如实**：Core 内合法的 3 处调用（SkillChannelMatrix.cs 通道秒数 / SkillForgeBudget.cs 预算峰值 /
            // SkillYearScalingRules.cs 年份）不在本锁范围，故「全仓恰 2 处」只在运行时段成立。
            var hits = new List<string>();
            string root = RepoRoot();
            string[] files = Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string path in files)
            {
                string rel = path.Substring(root.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("src/Core/", StringComparison.Ordinal)) continue;
                int n = CountOf(SourceLockKit.StripComments(File.ReadAllText(path).Replace("\r\n", "\n")),
                    "SkillChannelCurveRules.Evaluate(");
                if (n > 0) hits.Add(rel + "#" + n);
            }
            Assert.Equal(new[] { "src/DdPrimitiveChannel.cs#1", "src/SkillProjectiles.cs#1" }, hits);
        }

        [Fact]
        public void RuntimeFiles_DoNotReimplementTheCurveFormula()
        {
            // 曲线三类数学（linear/exponential/step + cap）只在 Core `SkillChannelMatrix.cs` 一处；
            // 运行时文件一旦出现 kind 分支或幂运算，就是第二份公式。
            foreach (string file in new[] { PrimitiveFile, ProjectilesFile })
            {
                string code = Code("src", file);
                Assert.DoesNotContain("SkillDefCurveKind." + "Exponential", code);   // 枚举值只许 Core 里出现一次
                Assert.DoesNotContain("SkillDefCurveKind." + "Step", code);
                Assert.DoesNotContain("Math.Pow", code);
            }

            // 单源求值器本体的三类数学仍在 Core（他人文件只读锁：改口径会同时影响预算/年份两路）
            string core = Code("src", "Core", "SkillChannelMatrix.cs");
            Assert.Contains("v = (float)Math.Pow(1.0 + rate, x);", core);
            Assert.Contains("v = 1f + rate * (float)Math.Floor(x);", core);
            Assert.Contains("v = 1f + rate * x;", core);
        }

        // ============================================================================================
        // ②③ 横轴与乘法：曲线倍数必须进被扣的那个乘积，基准必须保持生产现值
        // ============================================================================================

        [Fact]
        public void PrimitivePulseCost_MultipliesDrainByElapsedAxisMultiplier()
        {
            string prim = PrimitiveUpdate();
            // 乘积形状：drain(标量) × drainMul(曲线) × max(0.1, interval)
            Assert.Contains("float pulseCost = SkillSystem.SpendSpirit(soul, _sm.SpiritDrainPerSec * drainMul * Mathf.Max(0.1f, _sm.TickInterval));", prim);
            // 横轴必须是已引导秒数，不许拿 duration/峰值当横轴（否则与预算同轴 = 双算）
            Assert.DoesNotContain("SkillChannelCurveRules.Evaluate(_ctx.Plan.Extras?.Channel?.Drain, _sm.MaxDuration)", prim);
            Assert.Equal(2, CountOf(prim, "drainMul"));   // 声明一次 + 乘积里用一次
        }

        [Fact]
        public void ChargedSwordsCost_MultipliesProductionBaseByElapsedAxisMultiplier()
        {
            string swords = SwordsUpdate();
            // 闸门 B-1 方案 2：基准 = 生产现值 Mathf.Max(5, spirit)（W01_A02 = 15/把 × 12 = 180），**不乘 interval**
            Assert.Contains("float drain = Mathf.Max(5f, resolvedSkill.Spirit) * drainMul;", swords);
            Assert.Equal(2, CountOf(swords, "drainMul"));   // 声明一次 + 乘积里用一次
            // 基准不许被换成 spirit_drain_per_sec（那是预算侧/主脉冲的基准，换了就是平衡变更）
            Assert.DoesNotContain("SpiritDrainPerSec", swords);
            // 也不许再乘间隔（乘 0.5 会把生产基准砍半）
            Assert.DoesNotContain("Mathf.Max(5f, resolvedSkill.Spirit) * drainMul * interval", swords);
        }

        // ============================================================================================
        // ④ B-1 根因锁：曲线走专用字段快照，不依赖已死的 _v2Ctx
        // ============================================================================================

        [Fact]
        public void DrainCurveSnapshot_IsTakenFromPlanExtras_NotFromDeadV2Ctx()
        {
            string code = Code("src", ProjectilesFile);

            // 字段：专用三键 + 中性初值（kind=Linear / rate=0 / cap=0 ⇒ 求值恰 1.0f）
            Assert.Contains("private SkillDefCurveKind _drainCurveKind = SkillDefCurveKind.Linear;", code);
            Assert.Contains("private float _drainRate;", code);
            Assert.Contains("private float _drainCap;", code);

            // InitFromContext：从形参 ctx 的计划里快照（不是从 _v2Ctx 读）
            string fromCtx = MethodBody(ProjectilesFile, "public void InitFromContext(SkillExecutionContext ctx)");
            Assert.Contains("SkillDefCurveV3 drainCurve = ctx.Plan.Extras?.Channel?.Drain;", fromCtx);
            Assert.Contains("_drainCurveKind = drainCurve != null ? drainCurve.Kind : SkillDefCurveKind.Linear;", fromCtx);
            Assert.Contains("_drainRate = drainCurve != null ? drainCurve.Rate : 0f;", fromCtx);
            Assert.Contains("_drainCap = drainCurve != null ? drainCurve.Cap : 0f;", fromCtx);
            Assert.DoesNotContain("_v2Ctx.Plan.Extras", fromCtx);   // 快照不许挂回死路径

            // Init（旧链路也会走）：三键回中性，且不在这里读 Extras
            string init = MethodBody(ProjectilesFile, "public override void Init(SoulState soul, Player player, LearnedSkill skill)");
            Assert.Contains("_drainCurveKind = SkillDefCurveKind.Linear;", init);
            Assert.Contains("_drainRate = 0f;", init);
            Assert.Contains("_drainCap = 0f;", init);
            Assert.DoesNotContain("Extras", init);
            // _v2Ctx 的既有自清行为不许被顺手改掉（那是 m8 裁决的平衡承重，改它需尘单独拍板）
            Assert.Contains("_v2Ctx = null;", init);
        }

        // ============================================================================================
        // ⑤ 退费 = 实扣累计（含缩放额）；首扣不吃曲线
        // ============================================================================================

        [Fact]
        public void RefundLedger_RecordsTheCurveScaledActualDeduction()
        {
            string prim = PrimitiveUpdate();
            // 扣 f(pulseCost) 与记 TrackSpent/AddSpentSpirit 必须是**同一个变量**
            Assert.Contains("soul.Spirit -= pulseCost;", prim);
            Assert.Contains("TrackSpent(pulseCost);", prim);
            Assert.Contains("_sm.AddSpentSpirit(pulseCost);", prim);
            // 禁「标量 × 时长」估算入账（B7 退费口径 = 实际累计）
            Assert.DoesNotContain("TrackSpent(_sm.SpiritDrainPerSec", prim);
            Assert.DoesNotContain("AddSpentSpirit(_sm.SpiritDrainPerSec", prim);

            string swords = SwordsUpdate();
            Assert.Contains("float drainCost = SkillSystem.SpendSpirit(soul, drain);", swords);
            Assert.Contains("soul.Spirit -= drainCost;", swords);
            Assert.Contains("TrackSpent(drainCost);", swords);
        }

        [Fact]
        public void CastSpiritSpent_IsNotScaledByDrainCurve()
        {
            // 施放首扣（cast_spirit）是技能造价，不是引导耗魂 ⇒ 不吃 drain 曲线。
            // 一旦被乘上 drainMul，退费基数与旧行为都会漂移。
            string init = MethodBody(PrimitiveFile, "public void InitFromPlan(SkillExecutionContext ctx)");
            Assert.Contains("TrackSpent(ctx.CastSpiritSpent);", init);
            Assert.Contains("_sm.AddSpentSpirit(ctx.CastSpiritSpent);", init);
            Assert.DoesNotContain("drainMul", init);
            Assert.DoesNotContain("SkillChannelCurveRules.Evaluate(", init);
        }

        // ============================================================================================
        // ⑥ 预算侧对侧口径未漂移（同 Evaluate / 末刻峰值横轴 / 2.0 + 1 秒地板）
        // ============================================================================================

        [Fact]
        public void BudgetSide_KeepsSameEvaluator_OnPeakAxis()
        {
            string budget = Code("src", "Core", BudgetFile);
            // 积分片 a：门面不再持 drain 曲线求值；引导产分单源搬进引擎。
            Assert.DoesNotContain("SkillChannelCurveRules", budget);
            string engine = Code("src", "Core", "SkillForgeIntegralRules.cs");
            Assert.Contains("DrainRateCredits", engine);
            Assert.Contains("SkillIntegralRates.DrainSpiritPerPoint", engine);
            Assert.Contains("ChannelAmplifier", engine);
            // 引擎是纯 Core 静态文件：不得引入运行时时间轴
            Assert.DoesNotContain("Time.time", engine);
        }

        // ============================================================================================
        // ⑦ 范围边界：历史猜词路径不接曲线（如实登记，不假称全覆盖）
        // ============================================================================================

        [Fact]
        public void LegacyWhirlwindChannel_DrainPathIsOutOfScope()
        {
            // DdWhirlwindChannel（无原语计划的历史路径）每 pulse 扣 Max(3, Spirit×0.15)，
            // 不读 spirit_drain_per_sec（也无 Extras 可读）⇒ B7 只覆盖两个计划驱动扣魂点。
            string src = ReadSource("src", ProjectilesFile);
            int classIdx = src.IndexOf("public class DdWhirlwindChannel", StringComparison.Ordinal);
            Assert.True(classIdx > 0, "找不到 DdWhirlwindChannel（类名漂移会让本锁假绿）");
            string whirl = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(src, "void Update()", classIdx));
            Assert.Contains("Mathf.Max(3f, resolvedSkill.Spirit * 0.15f)", whirl);
            Assert.DoesNotContain("SpiritDrainPerSec", whirl);
            Assert.DoesNotContain("SkillChannelCurveRules.Evaluate(", whirl);
        }

        // ============================================================================================
        // 工具（RepoRoot + SourceLockKit 全仓统一口径）
        // ============================================================================================

        /// <summary>`DdPrimitiveChannel.Update` 方法体（剔注释后）。</summary>
        private static string PrimitiveUpdate()
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", PrimitiveFile), "void Update()"));
        }

        /// <summary>`SkillProjectiles.DdChargedSwords.Update` 方法体（同文件 4 个 Update 中的第 2 个，按类锚定）。</summary>
        private static string SwordsUpdate()
        {
            string src = ReadSource("src", ProjectilesFile);
            int classIdx = src.IndexOf("public class DdChargedSwords", StringComparison.Ordinal);
            Assert.True(classIdx > 0, "找不到 DdChargedSwords（类名漂移会让本锁假绿）");
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(src, "void Update()", classIdx));
        }

        /// <summary>取某文件的指定方法体（剔注释后）。</summary>
        private static string MethodBody(string file, string signature)
        {
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(ReadSource("src", file), signature));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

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
