using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B01/B02 回归修复 · 冷却门**接线源码锁**（对症 D1 漏检根因：纯规则层测不到「门有没有接线」）。
    ///
    /// <para>为什么必须有这把锁：`CastSkill` 在 Unity 宿主层，tests 只引用 Core 项目（不引用插件程序集）
    /// ⇒ 行为用例（`SkillCooldownGateRulesTests`）只能测纯规则。历史回归 `27e6a59f` 删连招/预输入时把
    /// 同括号里的 `Report(OnCooldown) + return false` 一起删了，而且把当时锁施法门的测试文件也清空了 ——
    /// 三个已发布版本都没人发现。本文件把「施放闸门里存在 CD 拒绝 + Report(OnCooldown) + return false」与
    /// 「同槽引导再按豁免位于冷却门之前」两件事钉在源码文本上。</para>
    ///
    /// <para>惯例：先 `SourceLockKit.StripComments` 再匹配（注释改动通常安全；字符串/花括号由 kit 状态机处理）。</para>
    /// </summary>
    public sealed class SkillCooldownGateWiringTests
    {
        private const string CastSkillSignature = "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)";

        // ============================================================================================
        // 一、CD 拒绝接线：门内确有「Report(OnCooldown) + return false」，且在引爆窗口之后
        // ============================================================================================

        [Fact]
        public void Lock_CooldownGate_HasOnCooldownReportAndReturnFalse()
        {
            string body = CastSkillBody();

            const string recastAnchor = "if (DdEntityHandleRuntime.TryConsumeRecastWindow(";
            string gateBlock = SourceLockKit.ExtractBracedBlockAfter(body, "if (cooldownRemaining > 0f)", "冷却门");

            int recastAt = gateBlock.IndexOf(recastAnchor, StringComparison.Ordinal);
            int rejectAt = gateBlock.IndexOf("if (SkillCooldownGateRules.ShouldRejectOnCooldown(", StringComparison.Ordinal);
            Assert.True(recastAt >= 0, "冷却门里找不到引爆/重施窗口（TryConsumeRecastWindow）—— 既有优先语义被删？");
            Assert.True(rejectAt >= 0, "冷却门里找不到 CD 拒绝调用（ShouldRejectOnCooldown）—— B01 回归又回来了");
            Assert.True(recastAt < rejectAt, "引爆/重施窗口必须先于 CD 拒绝（先消费窗口，再拒绝普通冷却中施放）");

            const string rejectAnchor = "if (SkillCooldownGateRules.ShouldRejectOnCooldown(";
            string rejectBlock = SourceLockKit.ExtractBracedBlockAfter(body, rejectAnchor, "CD 拒绝块");
            int rejectAnchorAt = body.IndexOf(rejectAnchor, StringComparison.Ordinal);
            int rejectBlockStart = body.IndexOf(rejectBlock, StringComparison.Ordinal);
            Assert.True(rejectAnchorAt >= 0 && rejectBlockStart > rejectAnchorAt, "找不到 CD 拒绝块的起点");
            string rejectCond = body.Substring(rejectAnchorAt, rejectBlockStart - rejectAnchorAt);

            int reportAt = rejectBlock.IndexOf("SkillCastFailureFeedback.Report(v2Name, SkillCastFailure.OnCooldown, null);", StringComparison.Ordinal);
            int retAt = rejectBlock.IndexOf("return false;", StringComparison.Ordinal);
            Assert.True(reportAt >= 0, "CD 拒绝块缺少 Report(OnCooldown)（玩家收不到「技能还在冷却中」）");
            Assert.True(retAt >= 0, "CD 拒绝块缺少 return false（门不拦就失效了）");
            Assert.True(reportAt < retAt, "先报错再 return false");

            // 多充能技语义：拒绝判据必须按 MaxChargesOf 走，不能无脑拒绝所有 CD 中的技
            Assert.Contains("cooldownRemaining", rejectCond);
            Assert.Contains("SkillCostRules.MaxChargesOf(v2Plan.Extras)", rejectCond);
            // 拒绝块零副作用（不扣费/不写 CD/不扣层）
            foreach (string forbidden in new[] { "Spend", "SetCooldown", "Save(", "DdEntityBudgetRuntime", "ChargesAvailable", "ConsumeCharge" })
            {
                Assert.DoesNotContain(forbidden, rejectBlock);
            }
        }

        // ============================================================================================
        // 二、引导同槽再按豁免：位于 CD 门之前、直接 TryPressChannel 并 return true
        // ============================================================================================

        [Fact]
        public void Lock_ChannelRepress_Exemption_SitsBeforeCooldownGate_AndReturnsTrue()
        {
            string body = CastSkillBody();

            const string repressAnchor = "if (SkillCooldownGateRules.IsChannelRepress(";
            int repressAt = body.IndexOf(repressAnchor, StringComparison.Ordinal);
            int gateAt = body.IndexOf("if (cooldownRemaining > 0f)", StringComparison.Ordinal);
            int toggleOffAt = body.IndexOf("TryHandleToggleOff(", StringComparison.Ordinal);

            Assert.True(repressAt >= 0, "CastSkill 缺少引导同槽再按豁免（IsChannelRepress）—— v4 新编码引导再按会被 CD 门拦");
            Assert.True(gateAt >= 0, "CastSkill 找不到冷却门锚点");
            Assert.True(repressAt < gateAt, "引导同槽再按豁免必须在冷却门之前（否则再按先撞 OnCooldown 被拒）");
            Assert.True(toggleOffAt >= 0 && toggleOffAt < repressAt, "toggle 关闭必须仍早于引导再按豁免（已开启 toggle 不能被挡）");

            string repressBlock = SourceLockKit.ExtractBracedBlockAfter(body, repressAnchor, "引导再按豁免");
            // 条件文本在起始花括号之前：取 repressAt 到块起点（块包含 { ... }，其起点 IndexOf 在 body 里）
            int blockStart = body.IndexOf(repressBlock, StringComparison.Ordinal);
            Assert.True(blockStart > repressAt, "找不到引导再按豁免块的位置");
            string repressCond = body.Substring(repressAt, blockStart - repressAt);

            // 判据三要素（引导计划 ∧ 正在引导 ∧ 同槽），缺一条就会把「所有技能 CD 中」或「异槽引导」误豁免/误拦
            Assert.Contains("v2Plan.Delivery.IsChannel", repressCond);
            Assert.Contains("SkillProjectiles.IsCharging", repressCond);
            Assert.Contains("SkillProjectiles.CurrentSlot", repressCond);
            Assert.Contains("skill.Slot", repressCond);

            // 命中即走引导流程并返回成功（ok=True → 端内 regression 的 wjz guard press / post-window repress 保持绿）
            Assert.Contains("SkillProjectiles.TryPressChannel(soul, player, skill.Slot)", repressCond);
            Assert.Contains("soul.Save();", repressBlock);
            Assert.Contains("return true;", repressBlock);
            Assert.DoesNotContain("return false", repressBlock);
        }

        // ============================================================================================
        // 三、重复扣魂力 / 重复结算层数 / 重复写 CD 消失 —— 源码级证明再按早于所有副作用
        // ============================================================================================

        [Fact]
        public void Lock_ChannelRepress_EarlyReturn_PrecedesCostChargeAndCooldownWrite()
        {
            // 现状（B01 修前）新编码引导再按会走一遍普通路径：再扣一次魂力、再扣一次层、再写一次 CD。
            // 本豁免放在最前面直接 return true ⇒ 这些副作用全部跳过。宿主在 Unity 侧，离线只能这样钉住。
            string body = CastSkillBody();
            int repressAt = body.IndexOf("if (SkillCooldownGateRules.IsChannelRepress(", StringComparison.Ordinal);
            Assert.True(repressAt >= 0);

            int resolveCost = body.IndexOf("SkillCostRules.Resolve(", StringComparison.Ordinal);
            int spiritDeduct = body.IndexOf("soul.Spirit -= castCost;", StringComparison.Ordinal);
            int chargesGate = body.IndexOf("SkillCastStateRuntime.ChargesAvailable(", StringComparison.Ordinal);
            int consumeCharge = body.IndexOf("SkillCastStateRuntime.ConsumeCharge(", StringComparison.Ordinal);
            int setCooldown = body.IndexOf("soul.SetCooldown(skill.Order", StringComparison.Ordinal);

            Assert.True(resolveCost > repressAt, "引导再按豁免必须早于成本账单解析（否则再按仍会重算/重现扣费路径）");
            Assert.True(spiritDeduct > repressAt, "引导再按豁免必须早于魂力扣减（否则再按重复扣魂力）");
            Assert.True(chargesGate > repressAt, "引导再按豁免必须早于充能门（否则再按重复结算层数）");
            Assert.True(consumeCharge > repressAt, "引导再按豁免必须早于扣层（重复结算层数）");
            Assert.True(setCooldown > repressAt, "引导再按豁免必须早于写 CD（重复写/刷新 CD）");
        }

        // ============================================================================================
        // 四、既有锚点不被挪动
        // ============================================================================================

        [Fact]
        public void Lock_ExistingAnchors_StaySingleAndOrdered()
        {
            string body = CastSkillBody();

            // 冷却读取行文本与唯一性（SkillTrueBodyVariantWiringTests / SkillYearScalingWiringTests 用它当锚）
            Assert.Equal(1, CountOccurrences(body, "float cooldownRemaining = soul.GetCooldown(skill.Order);"));

            // 非手持施法门仍在冷却门之前（既有相对关系契约，禁因本轮插点挪动）
            int unarmed = body.IndexOf("SkillCastCapabilityRules.ShouldDenyUnarmedCast(", StringComparison.Ordinal);
            int cooldownRead = body.IndexOf("float cooldownRemaining = soul.GetCooldown(skill.Order);", StringComparison.Ordinal);
            int cooldownGate = body.IndexOf("if (cooldownRemaining > 0f)", StringComparison.Ordinal);
            int charges = body.IndexOf("SkillCastStateRuntime.ChargesAvailable(", StringComparison.Ordinal);
            Assert.True(unarmed >= 0 && unarmed < cooldownGate, "非手持施法门必须仍在冷却门之前");
            Assert.True(cooldownRead >= 0 && cooldownRead < cooldownGate, "冷却读取在冷却门之前");
            Assert.True(cooldownGate < charges, "冷却门必须在充能门之前（CD 拒绝先于充能判定）");
        }

        // ---------------- 帮助器 ----------------

        private static string CastSkillBody()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(code, CastSkillSignature);
            Assert.NotEmpty(body);
            return body;
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] relativeParts)
        {
            string relative = string.Join("/", relativeParts);
            string path = Path.Combine(RepoRoot(), relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
