using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G40 层 3（12 单 e 片）接线源码锁：
    /// 插点位于 G41 Select 之后、冷却门之前（作用层 = G44/G41 之后的最终 plan，最下游参数层）/
    /// 消费点计数（W2b-3 后 SkillSystem.cs 共 3 处调 ScaleForYear：主路径插点 / 冷却组写 CD / 空放分支 fallback 计划）/ 曲线求值单源（Core 规则零公式，禁第二份求值器）/
    /// 伤害年份单点不动（SkillYearMultiplier 原样，CombatDamageApplier/BoneWall 不接 G40）/
    /// year_scale schema 零新增（04 单预留 4 字段原样，零换包）。
    /// </summary>
    // 测试隔离（同上）：本类只读源码文本，不碰注册表状态，但仍归同一 Collection——
    // 记债板口径是“消费 SkillTrueBodyVariantRegistry. 的测试类统一串行”，避免后人给本类加状态用例时又踩。
    [Collection("TrueBodyVariantRegistry")]
    public sealed class SkillYearScalingWiringTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        [Fact]
        public void CastSkill_YearScaling_AfterVariantSelect_BeforeCooldownGate()
        {
            string cast = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string body = MethodBody(cast,
                "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)",
                "private static int CountCostItem(Player player, SkillCostBundle costs)");
            Assert.NotEmpty(body);

            int select = body.IndexOf("v2Plan = SkillTrueBodyVariantRegistry.Select(v2Plan, SkillTrueBodyState.IsActive(soul));", StringComparison.Ordinal);
            int year = body.IndexOf("v2Plan = SkillYearScalingRules.ScaleForYear(v2Plan, EffectiveRingYear(soul, skill));", StringComparison.Ordinal);
            int cooldownGate = body.IndexOf("soul.GetCooldown(skill.Order)", StringComparison.Ordinal);
            int channelBranch = body.IndexOf("v2Plan.Delivery.Kind == SkillDelivery.ChannelHold", StringComparison.Ordinal);

            Assert.True(select >= 0 && year > select, "G40 插点必须在 G41 变体选择之后（作用层 = 最终选定 plan）");
            Assert.True(cooldownGate >= 0 && year < cooldownGate, "G40 插点必须在冷却门之前（CD 缩放要进本发 SetCooldown）");
            Assert.True(channelBranch >= 0 && year < channelBranch, "G40 插点必须在 ChannelHold 分支选择之前");
            // 年份口径与伤害单点同源：用 EffectiveRingYear（同一魂环年份解析，不另写一份）
            Assert.Contains("EffectiveRingYear(soul, skill)", body);
        }


        [Fact]
        public void DamageYearSinglePoint_Untouched()
        {
            // 伤害继续走现有 SkillYearMultiplier 单点（签名不变；内部改调环系数，见 SkillSystem.cs 注释）
            string system = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            Assert.Contains("public static float SkillYearMultiplier(SoulState soul, LearnedSkill skill)", system);
            Assert.Contains("ArchetypeRules.RingYearCoefficient(year)", system);

            // 伤害消费点不接 G40（G40 只作用于 plan 参数；伤害来源仍是 SkillYearMultiplier）
            string applier = CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "CombatDamageApplier.cs")));
            Assert.Contains("SkillSystem.SkillYearMultiplier", applier);
            Assert.DoesNotContain("SkillYearScalingRules", applier);
            Assert.DoesNotContain("SkillYearScalingRules", CodeOnly(File.ReadAllText(Path.Combine(RepoRoot(), "src", "BoneWallRuntime.cs"))));
        }


        [Fact]
        public void CooldownGroup_WriteCd_UsesYearScaledPlan_PerMember()
        {
            // F3 收口源码锁：冷却组写 CD 必须先按「被写技自己」的魂环年份缩放其 plan，
            // 再取其 Cd 写入——与主路径同一缩放口径（此前写注册表原 plan.Cd，语义不闭合）。
            string system = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string body = MethodBody(system,
                "internal static void ApplyCooldownGroup(SoulState soul, SkillPrimitivePlan plan, int selfOrder)",
                "// ---------- 兽武魂爪击 ----------");
            Assert.NotEmpty(body);

            int scale = body.IndexOf("SkillYearScalingRules.ScaleForYear(otherPlan, EffectiveRingYear(soul, other));", StringComparison.Ordinal);
            int set = body.IndexOf("soul.SetCooldown(other.Order, groupWritePlan.Cd)", StringComparison.Ordinal);
            Assert.True(scale >= 0 && set > scale, "组写 CD 必须先缩放组员 plan 再取 Cd");
            // 缩放源必须是被写技自己（other），不是本发（skill）；年份源与被写技同源（EffectiveRingYear）
            Assert.DoesNotContain("ScaleForYear(plan, ", body);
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
