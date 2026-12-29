using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G41 层 2（12 单 d 片）接线源码锁：
    /// 插点 B 位于 hasPlan 之后、冷却门之前（schema §2.3 三否决）/ 层 2 代码零 TrueBodyInput.IsActive 引用
    /// （双口径防错用，schema §1.4/§10 R3）/ 变体 schema 零新 def JSON 字段（零换包，schema §9.2）/
    /// 13c 已合（CoopSyncManager 改走 SkillTrueBodyState.IsActive + SkillSlotRebindRuntime.TryResolve，正向锁）/
    /// vfx 通路三处接活（S8）/ 基线 2 参 TryCompile 路径不变（G41 对基线零影响）/ 定义库加载点挂变体注册与清空。
    /// </summary>
    // 测试隔离（同上）：本类只读源码文本，不碰注册表状态，但仍归同一 Collection——
    // 记债板口径是“消费 SkillTrueBodyVariantRegistry. 的测试类统一串行”，避免后人给本类加状态用例时又踩。
    [Collection("TrueBodyVariantRegistry")]
    public sealed class SkillTrueBodyVariantWiringTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        [Fact]
        public void CastSkill_VariantSelect_BetweenPlanResolutionAndCooldownGate()
        {
            string cast = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string body = MethodBody(cast,
                "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)",
                "private static int CountCostItem(Player player, SkillCostBundle costs)");
            Assert.NotEmpty(body);

            int hasPlan = body.IndexOf("if (hasPlan)", StringComparison.Ordinal);
            int select = body.IndexOf("v2Plan = SkillTrueBodyVariantRegistry.Select(v2Plan, SkillTrueBodyState.IsActive(soul));", StringComparison.Ordinal);
            int cooldownGate = body.IndexOf("soul.GetCooldown(skill.Order)", StringComparison.Ordinal);
            int channelBranch = body.IndexOf("v2Plan.Delivery.Kind == SkillDelivery.ChannelHold", StringComparison.Ordinal);

            Assert.True(hasPlan >= 0 && select > hasPlan, "插点 B 必须在 plan 解析（hasPlan）之后");
            Assert.True(cooldownGate >= 0 && select < cooldownGate, "插点 B 必须在冷却门之前（变体若改投送参数，晚了三分支已定型）");
            Assert.True(channelBranch >= 0 && select < channelBranch, "插点 B 必须在 ChannelHold 分支选择之前");
            // P2-2：插点走 SkillTrueBodyState.IsActive（冻结面单一口径源，13 单同函数）——不允许内联 Time.time 实参直调浮点重载
            Assert.Contains("SkillTrueBodyState.IsActive(soul)", body);
            Assert.DoesNotContain("Select(v2Plan, Time.time, soul.TrueBodyUntil)", body);
            // 口径锁：插点 B 用唯一真源口径（TrueBodyUntil），绝不用第 0 层输入接管口径
            Assert.DoesNotContain("TrueBodyInput.IsActive", CodeOnly(body));
        }

        [Fact]
        public void LayerTwo_Code_ReadsNoTrueBodyInput()
        {
            // 双口径铁律（schema §1.4）：G41 层 2 用「真身态口径」（TrueBodyUntil），
            // TrueBodyInput.IsActive 是第 0 层专用（真身窗口 ∧ 有怪物技映射，器/辅助恒 false）。
            // 层 2 任何文件出现 TrueBodyInput 都是口径错用（结构锁防误抄）。
            Assert.DoesNotContain("TrueBodyInput", CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillTrueBodyVariantRules.cs"))));
            Assert.DoesNotContain("TrueBodyInput", CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillPrimitivePlan.cs"))));
            Assert.DoesNotContain("TrueBodyInput", CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPrimitiveRunner.cs"))));
            Assert.DoesNotContain("TrueBodyInput", CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "SoulSkillFx.cs"))));

            // SkillSystem.cs 整文件含第 0 层（TrueBodyInput 接管）——只锁 SkillTrueBodyState 类体
            string system = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string stateBody = Slice(system, "public static class SkillTrueBodyState", "}");   // 类体到第一个 }
            Assert.NotEmpty(stateBody);
            Assert.DoesNotContain("TrueBodyInput", CodeOnly(stateBody));
            // 真身态口径实现锁：唯一真源（Time.time < soul.TrueBodyUntil）
            Assert.Contains("Time.time", stateBody);
            Assert.Contains("TrueBodyUntil", stateBody);
        }

        [Fact]
        public void VariantSchema_HasNoNewDefJsonFields()
        {
            string v3 = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillDefV3.cs"));
            int classStart = v3.IndexOf("public sealed class SkillDefTrueBodyVariantV3", StringComparison.Ordinal);
            Assert.True(classStart >= 0);
            int classEnd = v3.IndexOf("}", classStart, StringComparison.Ordinal);
            string body = v3.Substring(classStart, classEnd - classStart);
            // 零换包（schema §9.2）：04 单预留的 5 字段原样，不得新增（加字段 = 朋友端旧包 hash 对不上）
            Assert.Contains("public bool Enabled", body);
            Assert.Contains("public List<SkillDefPayloadV3> Payloads", body);
            Assert.Contains("public Dictionary<string, string> DeliveryParams", body);
            Assert.Contains("public Dictionary<string, string> TargetParams", body);
            Assert.Contains("public string VfxPreset", body);
            Assert.DoesNotContain("cost", body);
            Assert.DoesNotContain("Cd", body);
        }

        [Fact]
        public void CoopSyncManager_13c_TrueBodyFlagViaSkillTrueBodyState_AndSkillIdViaTryResolve()
        {
            // 13c 口径修正正向锁（撤销 12 侧「远端一行不动」反向锁，schema §7.3 / §8.9 第 9 条）。
            // 修正一：ResolveCastSkillId 方法体内 SkillSlotRebindRuntime.TryResolve（替身优先）必须位于
            //   ParseLearned 双匹配回落之前（索引先后锁——防「学习表优先」回退成 13b2 旧口径：替身槽会因
            //   (Order,Slot) 对不上而发空 skill_id，远端无 Ex 演出）；
            // 修正二：trueBody 标志在 SendSkillCastVisualEx 方法体内改走 SkillTrueBodyState.IsActive（真身态口径，器/辅助也成立）。
            // 方法体切片而非整文件 Contains（防 TryResolve/标志被搬到别的方法仍侥幸命中）；
            // 第 0 层输入接管口径 TrueBodyInput.IsActive 不得再用于远端变体标志（CodeOnly 只认代码区，注释引用不计）。
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));
            string code = CodeOnly(coop);

            string resolveBody = MethodBody(coop, "private static string ResolveCastSkillId(", "private static void RPC_SkillCastVisual(");
            Assert.NotEmpty(resolveBody);
            int tryResolve = resolveBody.IndexOf("SkillSlotRebindRuntime.TryResolve(soul, slot, out identity)", StringComparison.Ordinal);
            int fallback = resolveBody.IndexOf("s.Order != order || s.Slot != slot", StringComparison.Ordinal);
            Assert.True(tryResolve >= 0 && fallback >= 0, "TryResolve 调用与 (Order,Slot) 回落链都必须存在于 ResolveCastSkillId 方法体内");
            Assert.True(tryResolve < fallback, "替身优先（TryResolve）必须位于学习表双匹配回落之前（索引先后）");

            string exBody = MethodBody(coop, "private static void SendSkillCastVisualEx(", "private static string ResolveCastSkillId(");
            Assert.NotEmpty(exBody);
            Assert.Contains("SkillTrueBodyState.IsActive(soul)", exBody);

            Assert.DoesNotContain("TrueBodyInput.IsActive", code);
        }

        [Fact]
        public void PresVfxOverride_WiredThroughPlanToSpawn()
        {
            string plan = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillPrimitivePlan.cs"));
            string runner = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPrimitiveRunner.cs"));
            string fx = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SoulSkillFx.cs"));

            // S8 通路三段：plan 透传位 → ctx 字段 → SpawnPresentationVfx 优先取
            Assert.Contains("public string VfxPreset = \"\";", plan);
            Assert.Contains("public string PresVfxOverride = \"\";", runner);
            Assert.Contains("PresVfxOverride = plan.VfxPreset ?? \"\"", runner);
            Assert.Contains("ctx.PresVfxOverride", fx);
        }

        [Fact]
        public void Baseline_TwoArgTryCompile_PathIntact()
        {
            // 基线 505 行仍走 2 参 TryCompile（extras=null）——G41 对基线零影响（schema §1.7 缺口 3）
            string plan = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillPrimitivePlan.cs"));
            Assert.Contains("public static bool TryCompile(ActiveSkillRowV2 row, out SkillPrimitivePlan plan, out string error)", plan);
            Assert.Contains("return TryCompile(row, null, out plan, out error);", plan);
        }

        [Fact]
        public void VariantRegistry_RegisteredAtDefinitionLoadPoint_AndClearedOnEmptyAndFailure()
        {
            string system = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            // 加载期全量重建（schema §2.4）：同一批 defs 注册；空库/异常两条回落路径清旁表（R5：不残留旧变体）
            // P2-3：注册面 = 池接受面（built.Plans 的 SkillId 重建集合传入），旁表只装 Build 8 道门之后的 id
            Assert.Contains("SkillTrueBodyVariantRegistry.Register(defs, built.Diagnostics, acceptedSkillIds);", system);
            Assert.Contains("acceptedSkillIds.Add(p.SkillId)", system);
            int clears = CountOf(system, "SkillTrueBodyVariantRegistry.Clear();");
            Assert.True(clears >= 2, "Clear 必须至少 2 处调用点（定义库空 + 入池失败回落），禁止残留上一轮变体");
        }

        [Fact]
        public void BuildTrueBodyVariant_PureFunction_ExistsInCoreMigrator()
        {
            string migrator = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillDefV3Migrator.cs"));
            Assert.Contains("public static bool BuildTrueBodyVariant(SkillDefV3 def, out SkillDefV3 variant, out string error)", migrator);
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

        /// <summary>取某个方法的源码切片（从签名到下一个标记之前），源码锁锚定方法体而非全文件。</summary>
        private static string MethodBody(string text, string signature, string nextMarker)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return "";
            int end = text.IndexOf(nextMarker, start + signature.Length, StringComparison.Ordinal);
            if (end < 0) end = text.Length;
            return text.Substring(start, end - start);
        }

        /// <summary>从 startMarker 起截到 endMarker 第一次出现。</summary>
        private static string Slice(string text, string startMarker, string endMarker)
        {
            int start = text.IndexOf(startMarker, StringComparison.Ordinal);
            if (start < 0) return "";
            int end = text.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            if (end < 0) return "";
            return text.Substring(start, end - start);
        }

        /// <summary>去掉 // 注释后的代码行（源码锁只认代码，不认文档注释）。</summary>
        private static string CodeOnly(string text)
        {
            var sb = new System.Text.StringBuilder();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int at = line.IndexOf("//", StringComparison.Ordinal);
                if (at >= 0) line = line.Substring(0, at);
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
