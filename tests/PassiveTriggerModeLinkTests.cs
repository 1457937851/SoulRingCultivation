using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// P2 · mode-trigger 甲案联动（规格 §2.2 / §7 / 裁决⑨）：
    /// <list type="bullet">
    /// <item><see cref="SkillV2Enums.ModeForTrigger"/> 必须是 <see cref="SkillV2Enums.AllowedTriggers"/> 的**精确反查**
    /// （从完全划分派生，禁手写第二份 switch）；</item>
    /// <item>工坊被动层改 trigger ⇒ mode 同步，`passive_mode_trigger_mismatch` 不再必红；</item>
    /// <item>N1 登记的残留：顶层/专家档 trigger Select（<see cref="SkillForgeFieldAccess.SetValue"/>）**不联动**，
    /// 本批刻意不动，用锁把「当前行为」钉住，将来要联动必须连本条一起改。</item>
    /// </list>
    /// </summary>
    public sealed class PassiveTriggerModeLinkTests
    {
        // ---------------- 夹具 ----------------

        private static SkillDefV3 PassiveDef(PassiveMode mode, PassiveTrigger trigger)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_linktest",
                WuhunId = "W01",
                Name = "联动测试",
                PassiveMode = mode,
                PassiveTrigger = trigger,
            };
            def.PassiveEffects["damage_pct"] = "5";
            return def;
        }

        private static List<SkillDefLintIssue> WithCode(SkillDefLintReport report, string code)
        {
            var hits = new List<SkillDefLintIssue>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) hits.Add(report.Issues[i]);
            }
            return hits;
        }

        // ============================================================================================
        // 1. 派生单源：ModeForTrigger 是 AllowedTriggers 的精确反查（禁第二份 switch）
        // ============================================================================================

        // 反向锁：对每个 mode 的每个允许 trigger，反查必须回到该 mode。
        // 若有人另写一份 mode↔trigger switch 并与之漂移（或把两处映射写成不同口径），本条立即红。
        [Fact]
        public void ModeForTrigger_IsExactInverseOfAllowedTriggers()
        {
            int pairs = 0;
            foreach (PassiveMode mode in (PassiveMode[])Enum.GetValues(typeof(PassiveMode)))
            {
                IReadOnlyList<PassiveTrigger> allowed = SkillV2Enums.AllowedTriggers(mode);
                for (int i = 0; i < allowed.Count; i++)
                {
                    Assert.Equal(mode, SkillV2Enums.ModeForTrigger(allowed[i]));
                    pairs++;
                }
            }
            Assert.Equal(11, pairs);   // 完全划分：11 个 trigger 恰好各属一个 mode（无遗漏、无重复）
        }

        // 正向锁：wire 表里的 11 个 trigger 逐一能反查，且反查出来的组合自洽（IsPassiveTriggerAllowed 为真）。
        [Fact]
        public void ModeForTrigger_CoversAllElevenWireTriggers()
        {
            IReadOnlyList<string> wires = SkillV2Enums.PassiveTriggerNames;
            Assert.Equal(11, wires.Count);
            var seenModes = new HashSet<PassiveMode>();
            for (int i = 0; i < wires.Count; i++)
            {
                PassiveTrigger trigger;
                Assert.True(SkillV2Enums.TryParsePassiveTrigger(wires[i], out trigger), "未知 trigger wire：" + wires[i]);
                PassiveMode mode;
                Assert.True(SkillV2Enums.TryModeForTrigger(trigger, out mode), "反查失败：" + wires[i]);
                Assert.True(SkillV2Enums.IsPassiveTriggerAllowed(mode, trigger), "反查结果不自洽：" + wires[i]);
                seenModes.Add(mode);
            }
            Assert.Equal(5, seenModes.Count);   // 5 个 mode 全被覆盖（完全划分的另一面）
        }

        // ============================================================================================
        // 2. 工坊被动层联动：改 trigger ⇒ mode 同步 ⇒ lint 不再报 mismatch
        // ============================================================================================

        [Theory]
        [InlineData("none", "permanent")]
        [InlineData("hp_below", "conditional")]
        [InlineData("backstab", "conditional")]
        [InlineData("out_of_combat", "conditional")]
        [InlineData("on_hit", "event")]
        [InlineData("on_hit_taken", "event")]
        [InlineData("on_kill", "event")]
        [InlineData("on_block", "event")]
        [InlineData("on_dodge", "event")]
        [InlineData("ally_aura", "aura")]
        [InlineData("true_body_active", "true_body_link")]
        public void LayerMap_ChangeTrigger_SyncsMode_AndLintStaysClean(string wire, string expectedModeWire)
        {
            PassiveMode expected;
            Assert.True(SkillV2Enums.TryParsePassiveMode(expectedModeWire, out expected), "未知 mode wire：" + expectedModeWire);
            // 起点故意取一个**非法组合**（aura + on_hit 以外的任意错配）以证明联动自己把组合拉正
            SkillDefV3 def = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None);
            if (string.Equals(wire, "none", StringComparison.Ordinal))
            {
                def.PassiveMode = PassiveMode.Event;      // event + none ⇒ 表外
                def.PassiveTrigger = PassiveTrigger.OnHit;
            }

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerPassive, "trigger", wire), "写 trigger 失败：" + wire);
            Assert.Equal(expected, def.PassiveMode);
            Assert.Empty(WithCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveModeTriggerMismatch));
        }

        // 反证：不联动的话必然红（直接构造非法组合 ⇒ 现役 lint 判据仍然有效，联动只是把修改路径拉正）
        [Fact]
        public void MismatchJugement_StillRed_WhenWrittenOutOfBand()
        {
            SkillDefV3 def = PassiveDef(PassiveMode.Aura, PassiveTrigger.OnHit);
            Assert.Single(WithCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveModeTriggerMismatch));
        }

        // ============================================================================================
        // 3. N1 残留登记：顶层/专家档 trigger Select 不联动（本批刻意不动）
        // ============================================================================================

        // 顶层 wrote-through 通道（SkillForgeFieldAccess.SetValue）只写 trigger、保留原 mode ⇒ 改 trigger 仍会红。
        // 这不是遗漏而是 N1 登记的残留：该面 mode 同屏可编辑（玩家可自解），要联动须同时改该写点 + 本条锁。
        [Fact]
        public void TopLevelEditingWrite_DoesNotLinkMode_RegisteredResidue()
        {
            SkillDefV3 def = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None);
            Assert.True(SkillForgeFieldAccess.SetValue(def, "trigger", "on_hit"));
            Assert.Equal(PassiveTrigger.OnHit, def.PassiveTrigger);
            Assert.Equal(PassiveMode.Permanent, def.PassiveMode);   // 顶层不联动（N1 残留）
            Assert.Single(WithCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.RPassiveModeTriggerMismatch));
        }
    }
}
