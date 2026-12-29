using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 1 · M2（P0-4 破甲 debuff）xUnit 契约。
    ///
    /// 本片交付面（规格 R4 §2.2-§2.8）：
    ///   ① 词表七项（`armor_break`）；② Core 纯规则 <see cref="ArmorBreakRules"/>（钳制/降甲/路径判定/取强/乘区/合并）；
    ///   ③ 宿主有甲路径（`HitData.ApplyArmor` 只改 `ac` 入参）+ 无甲转易伤（物理四类分量乘区）；
    ///   ④ 联机（新 RPC `DdArmorBreakEnemy` + ZDO 对 `dd_debuff_break[_until]`）；⑤ lint 三码 + 描述附注。
    ///
    /// **测试边界（规格 §0.4）**：tests 只引用 Core、不引用宿主工程 ⇒ 宿主行为一律以**源码锁**表达，
    /// 禁止把宿主行为写成 Core 假绿断言；端内验收（双人破甲/默认世界伤害数字）归 W4 回归单，不在本片。
    /// </summary>
    public sealed class ArmorBreakRulesTests
    {
        // ============================================================================================
        // 一、钳制：pct ∈ [0, 90]，NaN/±Inf ⇒ 0（规格 §2.3-2）
        // ============================================================================================

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(30f, 30f)]
        [InlineData(89.5f, 89.5f)]
        [InlineData(90f, 90f)]
        [InlineData(90.5f, 90f)]
        [InlineData(100f, 90f)]
        [InlineData(1000f, 90f)]
        [InlineData(-0.001f, 0f)]
        [InlineData(-1f, 0f)]
        [InlineData(-90f, 0f)]
        public void ClampPct_Bounds(float input, float expected)
        {
            Assert.Equal(expected, ArmorBreakRules.ClampPct(input));
        }

        [Fact]
        public void ClampPct_NonFinite_IsZero()
        {
            // 脏值不放大、也不降甲：方向保守（规格 §2.3-2「NaN/±Inf→0」）
            Assert.Equal(0f, ArmorBreakRules.ClampPct(float.NaN));
            Assert.Equal(0f, ArmorBreakRules.ClampPct(float.PositiveInfinity));
            Assert.Equal(0f, ArmorBreakRules.ClampPct(float.NegativeInfinity));
        }

        [Fact]
        public void ClampPct_Constants_AreTheContract()
        {
            // 上下限常量本身是契约（lint/描述/运行时三处只认这两个值，禁各处重抄 0/90）
            Assert.Equal(0f, ArmorBreakRules.MinPct);
            Assert.Equal(90f, ArmorBreakRules.MaxPct);
        }

        // ============================================================================================
        // 二、线性降甲：ac * (1 - pct/100)（规格 §2.2 T1/T2，附录 A 原版公式不吃第二份）
        // ============================================================================================

        [Theory]
        [InlineData(100f, 30f, 70f)]
        [InlineData(100f, 50f, 50f)]
        [InlineData(100f, 90f, 10f)]
        [InlineData(1000f, 30f, 700f)]
        [InlineData(400f, 25f, 300f)]
        [InlineData(37.5f, 20f, 30f)]
        public void ReduceArmor_IsLinear(float ac, float pct, float expected)
        {
            Assert.Equal(expected, ArmorBreakRules.ReduceArmor(ac, pct), 4);
        }

        [Fact]
        public void ReduceArmor_ZeroOrNegativePct_KeepsAcExactly()
        {
            // 逐位恒等（不做 ac * 1.0f 的近似往返）：brk==0 时必须与未施加破甲完全同值
            Assert.True(100f == ArmorBreakRules.ReduceArmor(100f, 0f));
            Assert.True(100f == ArmorBreakRules.ReduceArmor(100f, -30f));
            Assert.True(100f == ArmorBreakRules.ReduceArmor(100f, float.NaN));
        }

        [Fact]
        public void ReduceArmor_ClampsPctFirst_SoOverkillCannotGoBelowTenth()
        {
            // pct=100 钳到 90 ⇒ ac 只剩 10%（不会削成 0 或负数；原版 ac<=0 会整个短路不减免）
            Assert.Equal(10f, ArmorBreakRules.ReduceArmor(100f, 100f), 4);
            Assert.Equal(10f, ArmorBreakRules.ReduceArmor(100f, 5000f), 4);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-10f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void ReduceArmor_NoArmor_IsReturnedAsIs(float ac)
        {
            // ac<=0（含脏值）= 无甲目标：本函数不接这一路径（归无甲转易伤），且绝不「负负得正」加甲
            float got = ArmorBreakRules.ReduceArmor(ac, 50f);
            Assert.True(ac.Equals(got), "ac=" + ac + " got=" + got);
        }

        // ============================================================================================
        // 三、路径判定：UsesArmorPath(worldLevel) 与 vanilla 分支同条件（规格 §2.3-2）
        // ============================================================================================

        [Theory]
        [InlineData(0, false)]     // 默认世界：Game.m_worldLevel 静态默认 0 ⇒ 原版根本不调 ApplyArmor
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(5, true)]
        [InlineData(100, true)]
        [InlineData(-1, false)]
        [InlineData(int.MinValue, false)]
        public void UsesArmorPath_MatchesVanillaCondition(int worldLevel, bool expected)
        {
            Assert.Equal(expected, ArmorBreakRules.UsesArmorPath(worldLevel));
        }

        // ============================================================================================
        // 四、取强不叠：EffectiveVulnPct（规格 §2.2 T3/T12/T13，唯一裁决点）
        // ============================================================================================

        [Theory]
        [InlineData(0f, 0f, 0f)]
        [InlineData(40f, 30f, 40f)]     // vuln 强 ⇒ 40（不是 70、也不是 1.4×1.3）
        [InlineData(30f, 40f, 40f)]     // 破甲强 ⇒ 40
        [InlineData(40f, 40f, 40f)]     // 等值不叠
        [InlineData(40f, 0f, 40f)]      // 只有易伤
        [InlineData(0f, 30f, 30f)]      // 只有破甲（无甲世界）
        [InlineData(-5f, -3f, 0f)]
        [InlineData(-5f, 30f, 30f)]
        [InlineData(30f, -5f, 30f)]
        [InlineData(300f, 250f, 300f)]
        public void EffectiveVulnPct_TakesMax_FloorsAtZero(float vuln, float brk, float expected)
        {
            Assert.Equal(expected, ArmorBreakRules.EffectiveVulnPct(vuln, brk));
        }

        [Fact]
        public void EffectiveVulnPct_NonFinite_TreatedAsZero()
        {
            Assert.Equal(20f, ArmorBreakRules.EffectiveVulnPct(float.NaN, 20f));
            Assert.Equal(20f, ArmorBreakRules.EffectiveVulnPct(20f, float.NaN));
            Assert.Equal(0f, ArmorBreakRules.EffectiveVulnPct(float.PositiveInfinity, 0f));
            Assert.Equal(0f, ArmorBreakRules.EffectiveVulnPct(0f, float.NegativeInfinity));
        }

        [Fact]
        public void EffectiveVulnPct_IsNotMultiplicative_RegressionForM2_8()
        {
            // 变异 M2-8（改成相加/连乘）必须让本断言红：40% 易伤 + 30% 破甲 = 40%，不是 70% 也不是 52%
            float merged = ArmorBreakRules.EffectiveVulnPct(40f, 30f);
            Assert.Equal(40f, merged);
            Assert.NotEqual(70f, merged);
            Assert.NotEqual(40f * 1.3f, merged);
        }

        // ============================================================================================
        // 五、乘区：ComponentMultiplier（+200% 封顶，与旧 vuln 公式逐位同值）
        // ============================================================================================

        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(20f, 1.2f)]
        [InlineData(50f, 1.5f)]
        [InlineData(90f, 1.9f)]
        [InlineData(200f, 3f)]
        [InlineData(300f, 3f)]      // 封顶
        [InlineData(9999f, 3f)]
        [InlineData(-10f, 1f)]
        public void ComponentMultiplier_IsOnePlusCappedPct(float pct, float expected)
        {
            Assert.Equal(expected, ArmorBreakRules.ComponentMultiplier(pct), 5);
        }

        [Fact]
        public void ComponentMultiplier_NonFinite_IsNeutral()
        {
            Assert.Equal(1f, ArmorBreakRules.ComponentMultiplier(float.NaN));
            Assert.Equal(1f, ArmorBreakRules.ComponentMultiplier(float.PositiveInfinity));
        }

        /// <summary>
        /// **无甲转易伤逐位等价**（规格 §2.3-4c）：brk==0 时两段乘数都等于旧口径 `1 + min(2, vuln/100)`
        /// ⇒ 每个分量只乘一次、数值逐位同今天（基线 505 无 armor_break ⇒ 恒 brk==0）。
        /// </summary>
        [Theory]
        [InlineData(0f)]
        [InlineData(0.5f)]
        [InlineData(20f)]
        [InlineData(30f)]
        [InlineData(40f)]
        [InlineData(55.5f)]
        [InlineData(99.9f)]
        [InlineData(100f)]
        [InlineData(199.9f)]
        [InlineData(200f)]
        [InlineData(250f)]
        [InlineData(1000f)]
        public void NoArmorPath_BitwiseEqualsLegacyVulnFormula(float vuln)
        {
            float legacy = vuln > 0f ? 1f + Math.Min(2f, vuln / 100f) : 1f;
            float physVuln = ArmorBreakRules.EffectiveVulnPct(vuln, 0f);
            float rest = ArmorBreakRules.ComponentMultiplier(ArmorBreakRules.EffectiveVulnPct(vuln, 0f));
            float phys = ArmorBreakRules.ComponentMultiplier(physVuln);
            Assert.True(legacy == rest, "rest: legacy=" + legacy.ToString("R") + " got=" + rest.ToString("R"));
            Assert.True(legacy == phys, "phys: legacy=" + legacy.ToString("R") + " got=" + phys.ToString("R"));
        }

        [Fact]
        public void NoArmorPath_BreakRaisesPhysicalOnlyMultiplier()
        {
            // 无甲世界：破甲 30 ⇒ 物理乘区 1.3、其余（vuln=0）恒 1
            float physVuln = ArmorBreakRules.EffectiveVulnPct(0f, 30f);
            Assert.Equal(1.3f, ArmorBreakRules.ComponentMultiplier(physVuln), 5);
            Assert.Equal(1f, ArmorBreakRules.ComponentMultiplier(0f));
        }

        // ============================================================================================
        // 六、合并取强：MergePct 转调既有单源（T3）
        // ============================================================================================

        [Fact]
        public void MergePct_TakesStrongerPct_AndLaterExpiry()
        {
            float until;
            // 幅度取强、到期取晚：105（旧）> 103（新）⇒ 到期仍是 105，幅度取 50
            Assert.Equal(50f, ArmorBreakRules.MergePct(30f, 105f, 50f, 3f, 100f, out until));
            Assert.Equal(105f, until);

            // 弱值不覆盖强值，但到期取晚（与 CombatPipeline 单源一致）
            Assert.Equal(50f, ArmorBreakRules.MergePct(50f, 106f, 30f, 3f, 100f, out until));
            Assert.Equal(106f, until);
        }

        [Fact]
        public void MergePct_ExpiredExisting_DropsToIncoming()
        {
            float until;
            Assert.Equal(30f, ArmorBreakRules.MergePct(90f, 90f, 30f, 2f, 100f, out until));
            Assert.Equal(102f, until);
        }

        // ============================================================================================
        // 七、词表七项 + 不是控制（规格 §2.3-1/§2.2 T9）
        // ============================================================================================

        [Fact]
        public void Vocabulary_EightKinds_AppendedArmorBreakAndRoot()
        {
            Assert.Equal(new[] { "slow", "attack_slow", "vuln", "stun", "taunt", "dot", "armor_break", "root" },
                SkillDebuffVocabulary.Names);
            Assert.Equal(8, SkillDebuffVocabulary.Names.Count);
        }

        [Fact]
        public void Vocabulary_BidirectionalParse_AllSeven()
        {
            foreach (string wire in SkillDebuffVocabulary.Names)
            {
                SkillDebuffKind kind;
                Assert.True(SkillDebuffVocabulary.TryParse(wire, out kind), "解析失败：" + wire);
                Assert.Equal(wire, SkillDebuffVocabulary.ToWire(kind));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => SkillDebuffVocabulary.ToWire((SkillDebuffKind)99));
        }

        [Fact]
        public void Vocabulary_OldSixKinds_StillParse_AndForeignWordsStillRejected()
        {
            SkillDebuffKind kind;
            Assert.True(SkillDebuffVocabulary.TryParse("slow", out kind));
            Assert.Equal(SkillDebuffKind.Slow, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("attack_slow", out kind));
            Assert.Equal(SkillDebuffKind.AttackSlow, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("vuln", out kind));
            Assert.Equal(SkillDebuffKind.Vulnerable, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("stun", out kind));
            Assert.Equal(SkillDebuffKind.Stun, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("taunt", out kind));
            Assert.Equal(SkillDebuffKind.Taunt, kind);
            Assert.True(SkillDebuffVocabulary.TryParse("dot", out kind));
            Assert.Equal(SkillDebuffKind.Dot, kind);

            Assert.True(SkillDebuffVocabulary.TryParse("armor_break", out kind));
            Assert.Equal(SkillDebuffKind.ArmorBreak, kind);
            // 大小写/近义词不做容错（与既有六词同口径）
            Assert.False(SkillDebuffVocabulary.TryParse("Armor_Break", out kind));
            Assert.False(SkillDebuffVocabulary.TryParse("armorbreak", out kind));
            Assert.False(SkillDebuffVocabulary.TryParse("sunder", out kind));
            Assert.False(SkillDebuffVocabulary.TryParse("vulnerability", out kind));
            Assert.False(SkillDebuffVocabulary.TryParse(null, out kind));
        }

        [Fact]
        public void ArmorBreak_IsNotControlKind_SoControlDrNeverApplies()
        {
            // 规格 §2.2 T9：破甲不是控制 ⇒ 不吃 DR 递减（变异 M2-5：加进 IsControlKind 会让本断言红）
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.ArmorBreak));
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.Vulnerable));
            Assert.False(SkillControlDrRules.IsControlKind(SkillDebuffKind.Dot));
            Assert.True(SkillControlDrRules.IsControlKind(SkillDebuffKind.Stun));

            // 闭集幂等回写：每个词都过一遍（新增词若被误纳入控制会在这里翻红）
            foreach (string wire in SkillDebuffVocabulary.Names)
            {
                SkillDebuffKind kind;
                Assert.True(SkillDebuffVocabulary.TryParse(wire, out kind));
                bool expectControl = wire == "slow" || wire == "attack_slow" || wire == "stun" || wire == "taunt" || wire == "root";
                Assert.Equal(expectControl, SkillControlDrRules.IsControlKind(kind));
            }
        }

        // ============================================================================================
        // 八、描述层：破甲标签 + 「无甲目标转为易伤」自动附注（规格 §2.3-8）
        // ============================================================================================

        [Fact]
        public void Description_ArmorBreak_AppendsConvertsToVulnNote()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = "armor_break";
            debuff.Params["value"] = "30";
            debuff.Params["duration"] = "6";
            def.Payloads.Add(debuff);

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("破甲", desc);
            Assert.Contains("30", desc);
            Assert.Contains(ArmorBreakRules.ConvertsToVulnNote, desc);
            // 描述必须是人话（不泄露 wire 名）
            Assert.DoesNotContain("armor_break", desc);
        }

        [Fact]
        public void Description_Vuln_DoesNotGetTheArmorBreakNote()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = "vuln";
            debuff.Params["value"] = "40";
            def.Payloads.Add(debuff);

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("易伤", desc);
            Assert.DoesNotContain(ArmorBreakRules.ConvertsToVulnNote, desc);
        }

        // ============================================================================================
        // 九、lint 三码（规格 §2.3-8）
        // ============================================================================================

        [Theory]
        [InlineData("30", false)]
        [InlineData("1", false)]
        [InlineData("89.9", false)]
        [InlineData("90", false)]      // 顶格合法，出黄不出红
        [InlineData("0", true)]
        [InlineData("-1", true)]
        [InlineData("90.1", true)]
        [InlineData("100", true)]
        public void Lint_ArmorBreakPctInvalid_OnlyForOutOfDomain(string raw, bool expectRed)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_LINT", "armor_break", raw));
            SkillDefLintIssue issue = FindCode(report, SkillDefV3Lint.RArmorBreakPctInvalid);
            Assert.Equal(expectRed, issue != null);
            if (!expectRed) return;
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("破甲", issue.Message);
            Assert.Contains("90", issue.Suggestion);
        }

        [Fact]
        public void Lint_ArmorBreakOverkill_YellowOnlyAtCap()
        {
            SkillDefLintIssue atCap = FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_CAP", "armor_break", "90")),
                SkillDefV3Lint.YArmorBreakOverkill);
            Assert.NotNull(atCap);
            Assert.Equal(SkillDefLintSeverity.Yellow, atCap.Severity);

            Assert.Null(FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_70", "armor_break", "70")),
                SkillDefV3Lint.YArmorBreakOverkill));
            // 越界（>90）由红码说一次，黄码不重复说
            Assert.Null(FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_120", "armor_break", "120")),
                SkillDefV3Lint.YArmorBreakOverkill));
        }

        [Fact]
        public void Lint_ConvertsToVuln_Yellow_AlwaysForArmorBreakOnly()
        {
            SkillDefLintIssue issue = FindCode(
                SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_NOTE", "armor_break", "30")),
                SkillDefV3Lint.YArmorBreakConvertsToVuln);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Contains(ArmorBreakRules.ConvertsToVulnNote, issue.Message);

            // 其它减益不出本码（vuln 是易伤本身，不走转易伤）
            SkillDefLintReport vulnReport = SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_VULN", "vuln", "40"));
            Assert.Null(FindCode(vulnReport, SkillDefV3Lint.YArmorBreakConvertsToVuln));
            Assert.Null(FindCode(vulnReport, SkillDefV3Lint.RArmorBreakPctInvalid));
            Assert.Null(FindCode(vulnReport, SkillDefV3Lint.YArmorBreakOverkill));
        }

        [Fact]
        public void Lint_ArmorBreakCodes_SilentOnNonNumericValue()
        {
            // 非数字由既有 RParamValueNotNumber 单源接管（值域红不抢活）
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(DebuffDef("CUST_AB_NAN", "armor_break", "abc"));
            Assert.Null(FindCode(report, SkillDefV3Lint.RArmorBreakPctInvalid));
            Assert.NotNull(FindCode(report, SkillDefV3Lint.RParamValueNotNumber));
            // 「无甲转易伤」是块级语义，与数值是否合法无关 ⇒ 仍提示一次
            Assert.NotNull(FindCode(report, SkillDefV3Lint.YArmorBreakConvertsToVuln));
        }

        // ============================================================================================
        // 十、源码锁（宿主行为只能这样钉：规格 §2.6 锁①-⑨ + 本片补充）
        // ============================================================================================

        [Fact]
        public void Lock01_HitDataApplyArmor_HasExactlyOnePatchTarget_InWholeRepo()
        {
            int hits = 0;
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file);
                hits += CountOf(text, "[HarmonyPatch(typeof(HitData), \"ApplyArmor\"");
            }
            Assert.Equal(1, hits);
        }

        [Fact]
        public void Lock01b_DamageTypesApplyArmor_IsNeverPatched_BlockPathUntouched()
        {
            // 真锁而不是靠同一性：格挡走 hit.m_damage.Clone().ApplyArmor(timedBlockBonus)（DamageTypes 版本），
            // 全仓禁止对它下补丁 —— 这样即便将来同一性判据被改坏，格挡也不会被误削。
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                Assert.DoesNotContain("HarmonyPatch(typeof(HitData.DamageTypes)", text);
                Assert.DoesNotContain("typeof(DamageTypes), \"ApplyArmor\"", text);
            }
        }

        [Fact]
        public void Lock02_ReduceArmor_ConsumedOnlyByTheArmorBreakPrefix()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string body = MethodBody(combat, "static void Prefix(HitData __instance, ref float ac)");
            Assert.Equal(1, CountOf(body, "ArmorBreakRules.ReduceArmor("));

            int total = 0;
            foreach (string file in SourceFiles())
            {
                total += CountOf(File.ReadAllText(file), "ArmorBreakRules.ReduceArmor(");
            }
            Assert.Equal(1, total);
        }

        [Fact]
        public void Lock03_InstanceIdentity_IsComparedAgainstCapturedHit_AndClearedInPostfix()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string capturePrefix = MethodBody(combat, "static void Prefix(Character __instance, HitData hit)");
            Assert.Contains("s_currentHit = hit;", capturePrefix);
            Assert.Contains("s_currentVictim = __instance;", capturePrefix);

            string armorPrefix = MethodBody(combat, "static void Prefix(HitData __instance, ref float ac)");
            Assert.Contains("ReferenceEquals(__instance, PatchCombatArmorBreakCapture.s_currentHit)", armorPrefix);

            string postfix = MethodBody(combat, "static void Postfix()");
            Assert.Contains("s_currentHit = null;", postfix);
            Assert.Contains("s_currentVictim = null;", postfix);
            // 嵌套用计数（防嵌套 RPC_Damage 把外层捕获提前清掉）
            Assert.Contains("s_depth--", postfix);
        }

        [Fact]
        public void Lock03b_PatchAltersAcOnly_NeverReimplementsArmorFormula()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string body = MethodBody(combat, "static void Prefix(HitData __instance, ref float ac)");
            // 禁第二份护甲公式：不出现 Clamp01、不出现 4f 除数、不直接乘除 ac
            Assert.DoesNotContain("Clamp01", body);
            Assert.DoesNotContain("4f", body);
            Assert.DoesNotContain("ac *", body);
            Assert.DoesNotContain("/ ac", body);
            Assert.Contains("ac = ArmorBreakRules.ReduceArmor(ac, pct);", body);
        }

        [Fact]
        public void Lock04_RpcHandler_HasIsDeadEarlyOut()
        {
            string coop = ReadSource("src", "CoopSyncManager.cs");
            string body = MethodBody(coop, "private static void RPC_ArmorBreakEnemy(long sender, ZDOID targetId, float pct, float sec)");
            Assert.Contains("ch.IsDead()", body);
            Assert.Contains("ZNetScene.instance.FindInstance(targetId)", body);
            Assert.Contains("AddComponent<DdArmorBreak>()", body);
            Assert.Contains("WriteArmorBreakZdo(", body);
            Assert.Contains("ch.IsOwner()", body);
        }

        [Fact]
        public void Lock05_IsControlKind_DoesNotContainArmorBreak()
        {
            string core = ReadSource("src", "Core", "SkillControlDrRules.cs");
            string body = MethodBody(core, "public static bool IsControlKind(SkillDebuffKind kind)");
            Assert.DoesNotContain("ArmorBreak", body);
        }

        [Fact]
        public void Lock06_DdArmorBreak_ConstructedExactlyTwice_ApplyAndRpcHandler()
        {
            int total = 0;
            foreach (string file in SourceFiles())
            {
                total += CountOf(File.ReadAllText(file), "AddComponent<DdArmorBreak>()");
            }
            Assert.Equal(2, total);

            string buffs = ReadSource("src", "DdBuffs.cs");
            Assert.Equal(1, CountOf(MethodBody(buffs, "public static void ApplyArmorBreak(Character c, float pct, float seconds)"),
                "AddComponent<DdArmorBreak>()"));
            string coop = ReadSource("src", "CoopSyncManager.cs");
            Assert.Equal(1, CountOf(MethodBody(coop, "private static void RPC_ArmorBreakEnemy(long sender, ZDOID targetId, float pct, float sec)"),
                "AddComponent<DdArmorBreak>()"));
        }

        [Fact]
        public void Lock07_ZdoKeys_WrittenOnce_ReadOnce()
        {
            string coop = ReadSource("src", "CoopSyncManager.cs");
            string buffs = ReadSource("src", "DdBuffs.cs");

            // 写：唯一写点 WriteArmorBreakZdo（两个键各 Set 一次，全仓合计各 1）
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_break\","));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_break_until\","));
            int setPct = 0, setUntil = 0;
            foreach (string file in SourceFiles())
            {
                string t = File.ReadAllText(file);
                setPct += CountOf(t, "Set(\"dd_debuff_break\",");
                setUntil += CountOf(t, "Set(\"dd_debuff_break_until\",");
            }
            Assert.Equal(1, setPct);
            Assert.Equal(1, setUntil);

            // 读：消费读唯一（攻击方伤害前缀那条链），合并读唯一（写路径照 WriteVulnZdo 先例）
            Assert.Equal(1, CountOf(buffs, "GetFloat(\"dd_debuff_break\","));
            Assert.Equal(1, CountOf(buffs, "GetFloat(\"dd_debuff_break_until\","));
            Assert.Equal(1, CountOf(coop, "GetFloat(\"dd_debuff_break\","));
            Assert.Equal(1, CountOf(coop, "GetFloat(\"dd_debuff_break_until\","));
            int readPct = 0;
            foreach (string file in SourceFiles())
            {
                readPct += CountOf(File.ReadAllText(file), "GetFloat(\"dd_debuff_break\",");
            }
            Assert.Equal(2, readPct);
            // 读方必须真参与取大（只写不读 = 死键）
            Assert.Contains("zdoBreak > local", MethodBody(buffs, "public static float ArmorBreakOf(Character c)"));
        }

        [Fact]
        public void Lock08_ScaleHitPhysicalAndRest_DefinedOnce_ConsumedOnce()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Equal(1, CountOf(combat, "internal static void ScaleHitPhysical(HitData hit, float m)"));
            Assert.Equal(1, CountOf(combat, "internal static void ScaleHitRest(HitData hit, float m)"));
            Assert.Equal(1, CountOf(combat, "ScaleHitPhysical(hit,"));
            Assert.Equal(1, CountOf(combat, "ScaleHitRest(hit,"));
        }

        [Fact]
        public void Lock08b_ScaleHitSplit_CoversSameElevenFields_AndDisjointly()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            var all = DamageFields(MethodBody(combat, "internal static void ScaleHit(HitData hit, float m)"));
            var phys = DamageFields(MethodBody(combat, "internal static void ScaleHitPhysical(HitData hit, float m)"));
            var rest = DamageFields(MethodBody(combat, "internal static void ScaleHitRest(HitData hit, float m)"));

            // 物理四类口径（规格 §2.3-4c）：blunt/slash/pierce/chop；元素/毒/精神/无类型/pickaxe 都不在里面
            Assert.Equal(new[] { "blunt", "chop", "pierce", "slash" }, phys.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.DoesNotContain("fire", phys);
            Assert.DoesNotContain("frost", phys);
            Assert.DoesNotContain("lightning", phys);
            Assert.DoesNotContain("poison", phys);
            Assert.DoesNotContain("spirit", phys);
            Assert.DoesNotContain("pickaxe", phys);
            Assert.DoesNotContain("damage", phys);

            // 分量不相交，并集 = 原 ScaleHit 的全部 11 个字段（拆了没漏、没重）
            Assert.Empty(phys.Intersect(rest));
            Assert.Equal(all.OrderBy(x => x, StringComparer.Ordinal), phys.Union(rest).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(11, all.Count);
        }

        [Fact]
        public void Lock08c_ConsumptionPoint_UsesEffectiveVulnPctOnce_AndRoutesBreakThroughUsesArmorPath()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            int total = 0;
            foreach (string file in SourceFiles())
            {
                total += CountOf(File.ReadAllText(file), "ArmorBreakRules.EffectiveVulnPct(");
            }
            Assert.Equal(1, total);   // 唯一裁决点

            string scalePrefix = MethodBody(combat, "static void Prefix(Character __instance, HitData hit, bool __runOriginal)");
            Assert.Contains("ArmorBreakRules.UsesArmorPath(Game.m_worldLevel)", scalePrefix);
            Assert.Contains("DdEnemyDebuffs.ArmorBreakOf(__instance)", scalePrefix);
            Assert.Contains("ScaleHitRest(hit, ArmorBreakRules.ComponentMultiplier(vuln))", scalePrefix);
            Assert.Contains("ScaleHitPhysical(hit, ArmorBreakRules.ComponentMultiplier(physVuln))", scalePrefix);
            // 旧单段写法必须绝迹（否则「取强不叠」会被旧路径绕过）
            Assert.DoesNotContain("if (vuln > 0f) ScaleHit(hit, 1f + Mathf.Min(2f, vuln / 100f));", combat);
        }

        [Fact]
        public void Lock09_RouteMirrorsRouteEnemyDebuff_AndRpcNameRegisteredOnceSentOnce()
        {
            string coop = ReadSource("src", "CoopSyncManager.cs");
            string route = MethodBody(coop, "public static void RouteEnemyArmorBreak(Character c, float pct, float sec)");
            string debuffRoute = MethodBody(coop, "public static void RouteEnemyDebuff(Character c, float atkSlowPct, float atkSlowSec, float vulnPct, float vulnSec)");

            foreach (string snippet in new[] { "!nv.IsOwner()", "InvokeRoutedRPC(owner,", "nv.GetZDO().GetOwner()", "nv.IsOwner()" })
            {
                Assert.Contains(snippet, route);
                Assert.Contains(snippet, debuffRoute);
            }
            Assert.Contains("WriteArmorBreakZdo(nv.GetZDO(), pct, sec)", route);

            // RPC 名：注册 1 次 + 发送 1 次（发不注册 = 旧端静默丢；注册不发 = 死注册）
            int names = 0;
            foreach (string file in SourceFiles())
            {
                names += CountOf(File.ReadAllText(file), "\"DdArmorBreakEnemy\"");
            }
            Assert.Equal(2, names);
            Assert.Contains("Register<ZDOID, float, float>(\"DdArmorBreakEnemy\", RPC_ArmorBreakEnemy)", coop);
            // 不扩既有 DdDebuffEnemy 签名（老端序列化会错位）
            Assert.Contains("Register<ZDOID, float, float, float, float>(\"DdDebuffEnemy\", RPC_DebuffEnemy)", coop);
        }

        [Fact]
        public void Lock10_ExecutorDebuffSwitch_HasArmorBreakCase_AfterHostileAndImmuneGates()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            string body = MethodBody(executor, "private static int ExecuteApplyDebuff(");
            Assert.Contains("case SkillDebuffKind.ArmorBreak:", body);
            Assert.Contains("DdEnemyDebuffs.ApplyArmorBreak(c, pct, dur);", body);

            // 顺序锁（规格 M2-7）：敌对门 → 破甲施加。
            // R3a2：`immune_window` 机制已删（免疫窗口闩整段消失）⇒ 中间那道不再存在。
            int hostile = body.IndexOf("SkillTargetSnapshot.IsHostileEnemy(ctx.Caster, c)", StringComparison.Ordinal);
            int apply = body.IndexOf("DdEnemyDebuffs.ApplyArmorBreak(c, pct, dur);", StringComparison.Ordinal);
            Assert.True(hostile > 0, "找不到敌对门");
            Assert.True(apply > hostile, "破甲施加必须在敌对门之后");
            Assert.DoesNotContain("TryEnterImmuneWindow(", body);
        }

        [Fact]
        public void Lock11_VocabularyIsTheOnlySourceOfTheWireName()
        {
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            // 线名只出现在 Names / TryParse / ToWire 三处（禁第四处手抄）
            Assert.Equal(3, CountOf(enums, "\"armor_break\""));
            // schema 外放包直接吃 Names（新词自动随动，不禁第二份清单）
            Assert.Contains("new EnumSource(\"debuff_kind\", () => SkillDebuffVocabulary.Names)",
                ReadSource("src", "Core", "SkillSchemaExporter.cs"));
        }

        [Fact]
        public void Lock12_CoreRulesStayUnityFree()
        {
            string core = ReadSource("src", "Core", "ArmorBreakRules.cs");
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("MonoBehaviour", core);
            Assert.DoesNotContain("Mathf.", core);
            Assert.DoesNotContain("using UnityEngine", core);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 DebuffDef(string skillId, string stat, string value)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "破甲测试技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = stat;
            debuff.Params["value"] = value;
            debuff.Params["duration"] = "6";
            def.Payloads.Add(debuff);
            return def;
        }

        private static SkillDefLintIssue FindCode(SkillDefLintReport report, string code)
        {
            Assert.NotNull(report);
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i] != null && report.Issues[i].Code == code) return report.Issues[i];
            }
            return null;
        }

        private static List<string> DamageFields(string body)
        {
            var list = new List<string>();
            foreach (Match m in Regex.Matches(body, @"d\.m_([a-z]+) \*= m;"))
            {
                string name = m.Groups[1].Value;
                if (!list.Contains(name)) list.Add(name);
            }
            return list;
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string MethodBody(string text, string signature)
        {
            return SourceLockKit.ExtractMethodBody(text.Replace("\r\n", "\n"), signature);
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            Assert.True(Directory.Exists(root), "找不到 src 目录：" + root);
            return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(p => p.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0)
                .Where(p => p.IndexOf(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0)
                .OrderBy(p => p, StringComparer.Ordinal);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
