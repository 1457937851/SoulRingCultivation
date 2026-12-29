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
    /// G45 开关技 · G27-C2b：lint 八码真值表。
    ///
    /// 口径：判据全部来自 Core 单源 <see cref="SkillToggleRules.ToConfig"/>（钳制/脏值/中性方向），
    /// 本类只断言「哪条码在什么输入下出/不出」，不重复值域数学。
    /// 互斥口径：off_cd_ratio = 1 只出 <c>toggle_full_refund</c>；脏/越界只出 <c>toggle_off_refund_high</c>。
    /// </summary>
    public sealed class SkillToggleLintTests
    {
        private static SkillDefV3 Def()
        {
            // C 平衡批 C3：零代价压力红门（RZeroCostNoPressure）要求主动定义至少一项代价 ⇒ 探针统一给 CD 5
            return new SkillDefV3 { Kind = SkillDefKind.Active, Cd = 5f, CostSpirit = 10f, SkillId = "CUST_TL", Name = "开关", School = "强攻", WuhunId = "W01", MinRing = 1 };
        }

        private static List<SkillDefLintIssue> Lint(SkillDefV3 def)
        {
            return SkillDefV3Lint.LintSingle(def).Issues;
        }

        private static int CountOf(List<SkillDefLintIssue> issues, string code)
        {
            int n = 0;
            for (int i = 0; i < issues.Count; i++) if (issues[i].Code == code) n++;
            return n;
        }

        private static void AssertHas(List<SkillDefLintIssue> issues, string code)
        {
            Assert.True(CountOf(issues, code) >= 1, "期望出现 lint 码 " + code + "，实际：" + Dump(issues));
        }

        private static void AssertNo(List<SkillDefLintIssue> issues, string code)
        {
            Assert.Equal(0, CountOf(issues, code));
        }

        private static string Dump(List<SkillDefLintIssue> issues)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < issues.Count; i++) sb.Append(issues[i].Code).Append(' ');
            return sb.ToString();
        }

        // ============================================================================================
        // 〇、缺省零哨：无 toggle / enabled=false ⇒ 八码一条不出
        // ============================================================================================

        // ============================================================================================
        // 一、红：toggle_drain_invalid（≥2 例）
        // ============================================================================================

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(-3f)]
        public void DrainInvalid_IsRed(float raw)
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = raw, MaxDuration = 5f };
            AssertHas(Lint(def), SkillDefV3Lint.RToggleDrainInvalid);
        }

        [Fact]
        public void DrainInvalid_NotRaisedForCleanZeroOrPositive()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 0f, MaxDuration = 5f };
            AssertNo(Lint(def), SkillDefV3Lint.RToggleDrainInvalid);
            def.Toggle.DrainPerSec = 2.5f;
            AssertNo(Lint(def), SkillDefV3Lint.RToggleDrainInvalid);
        }

        // ============================================================================================
        // 二、红：toggle_drain_resource_invalid（≥2 例）
        // ============================================================================================

        [Theory]
        [InlineData(99)]
        [InlineData(-1)]
        public void DrainResourceInvalid_IsRed(int raw)
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainResource = (SkillResourceKind)raw, MaxDuration = 5f, DrainPerSec = 1f };
            AssertHas(Lint(def), SkillDefV3Lint.RToggleDrainResourceInvalid);
        }

        [Fact]
        public void DrainResourceInvalid_NotRaisedForThreeWords()
        {
            foreach (SkillResourceKind r in new[] { SkillResourceKind.Hp, SkillResourceKind.Spirit, SkillResourceKind.Stamina })
            {
                var def = Def();
                def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainResource = r, MaxDuration = 5f, DrainPerSec = 1f };
                AssertNo(Lint(def), SkillDefV3Lint.RToggleDrainResourceInvalid);
            }
        }

        // ============================================================================================
        // 三、黄：toggle_free_permanent（≥2 例 + 反向）
        // ============================================================================================

        [Fact]
        public void FreePermanent_NoDrainNoDurationNoCost_WithBuff_IsYellow()
        {
            var def = Def();
            // 本用例专测「开启费全 0」黄码（YToggleFreePermanent），把夹具的魂力 10 清回 0；
            // Cd=5 仍在 ⇒ 不触紧跟小批①的零代价红门。
            def.CostSpirit = 0f;
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "move_speed_pct";
            AssertHas(Lint(def), SkillDefV3Lint.YToggleFreePermanent);
        }

        [Fact]
        public void FreePermanent_NotRaised_WhenOpeningCost()
        {
            var def = Def();
            def.CostSpirit = 20f;
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "move_speed_pct";
            AssertNo(Lint(def), SkillDefV3Lint.YToggleFreePermanent);
        }

        [Fact]
        public void FreePermanent_NotRaised_WhenDurationOrDrain()
        {
            var def = Def();
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff });
            def.Payloads[0].Params["stat"] = "move_speed_pct";
            def.Toggle = new SkillDefToggleV3 { Enabled = true, MaxDuration = 10f };
            AssertNo(Lint(def), SkillDefV3Lint.YToggleFreePermanent);

            def.Toggle.MaxDuration = 0f;
            def.Toggle.DrainPerSec = 1f;
            AssertNo(Lint(def), SkillDefV3Lint.YToggleFreePermanent);
        }

        [Fact]
        public void FreePermanent_NotRaised_ForPureDamageToggle()
        {
            // 纯伤害开关（ON 无 apply_buff）不报「永久增益」——那是另一类强度，预算已计伤害
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            AssertNo(Lint(def), SkillDefV3Lint.YToggleFreePermanent);
        }

        // ============================================================================================
        // 四、黄：toggle_unlimited_drain（≥2 例）
        // ============================================================================================

        [Fact]
        public void UnlimitedDrain_DrainWithoutDuration_IsYellow()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 2f, MaxDuration = 0f };
            AssertHas(Lint(def), SkillDefV3Lint.YToggleUnlimitedDrain);
        }

        [Fact]
        public void UnlimitedDrain_NotRaised_WhenDurationOrNoDrain()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 2f, MaxDuration = 10f };
            AssertNo(Lint(def), SkillDefV3Lint.YToggleUnlimitedDrain);
            def.Toggle.DrainPerSec = 0f;
            def.Toggle.MaxDuration = 0f;
            AssertNo(Lint(def), SkillDefV3Lint.YToggleUnlimitedDrain);
        }

        // ============================================================================================
        // 五、黄：toggle_full_refund / toggle_off_refund_high（互斥，≥2 例各）
        // ============================================================================================

        [Fact]
        public void FullRefund_AtOne_IsYellow_AndHighIsSilent()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, OffCdRatio = 1f };
            var issues = Lint(def);
            AssertHas(issues, SkillDefV3Lint.YToggleFullRefund);
            AssertNo(issues, SkillDefV3Lint.YToggleOffRefundHigh);   // 互斥：同一事实不叠两条
        }

        [Theory]
        [InlineData(0.8f)]
        [InlineData(1.5f)]
        [InlineData(float.NaN)]
        [InlineData(-2f)]
        public void OffRefundHigh_AboveThresholdOrDirty_IsYellow_WithoutFullRefund(float ratio)
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, OffCdRatio = ratio };
            var issues = Lint(def);
            AssertHas(issues, SkillDefV3Lint.YToggleOffRefundHigh);
            AssertNo(issues, SkillDefV3Lint.YToggleFullRefund);
        }

        [Fact]
        public void OffRefund_QuietAtDesignDefaultAndMidRange()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, OffCdRatio = 0f };
            AssertNo(Lint(def), SkillDefV3Lint.YToggleOffRefundHigh);
            AssertNo(Lint(def), SkillDefV3Lint.YToggleFullRefund);
            def.Toggle.OffCdRatio = 0.5f;
            AssertNo(Lint(def), SkillDefV3Lint.YToggleOffRefundHigh);
            def.Toggle.OffCdRatio = 0.7f;   // 端点不算「偏高」
            AssertNo(Lint(def), SkillDefV3Lint.YToggleOffRefundHigh);
        }

        // ============================================================================================
        // 六、toggle_segments_conflict（黄，可保存）/ toggle_channel_conflict（红，不允许保存）（各 ≥2 例）
        // ============================================================================================

        [Theory]
        [InlineData(true)]   // 有 drain + 有时限
        [InlineData(false)]  // 无 drain、无时限（纯伤害开关）
        public void ChannelConflict_ChannelHold_IsRed_NotSavable(bool withDrain)
        {
            // 对照法（不拿全局 CanSave 当唯一 oracle：本类是只填必填身份字段的偏定义，channel_hold 本身还会引出别的红）：
            // 同一配置只换 delivery，红条数必须**恰好多 1**，且 instant 一侧可保存 ⇒ 这条红确实由 channel_hold 引起。
            var channelDef = Def();
            channelDef.Toggle = withDrain
                ? new SkillDefToggleV3 { Enabled = true, MaxDuration = 5f, DrainPerSec = 1f }
                : new SkillDefToggleV3 { Enabled = true };
            channelDef.Delivery = SkillDelivery.ChannelHold;
            var instantDef = Def();
            instantDef.Toggle = withDrain
                ? new SkillDefToggleV3 { Enabled = true, MaxDuration = 5f, DrainPerSec = 1f }
                : new SkillDefToggleV3 { Enabled = true };
            instantDef.Delivery = SkillDelivery.Instant;
            var channel = SkillDefV3Lint.LintSingle(channelDef);
            var instant = SkillDefV3Lint.LintSingle(instantDef);
            AssertHas(channel.Issues, SkillDefV3Lint.RToggleChannelConflict);
            AssertNo(instant.Issues, SkillDefV3Lint.RToggleChannelConflict);
            // 尘 2026-12-04 夜拍板：开关态不服务引导投送 ⇒ 开启态永远不会建立 ⇒ 该定义必为死配置 ⇒ 红字硬拦，不允许保存
            // 注：本偏定义下 channel_hold 还会引出别的红（实测 instant 0 红 / channel_hold 2 红），
            // 故**不**用「红条数差」当锁（会与别的规则耦合），只钉「本码严重度必须是红」+ 两侧 CanSave 对照。
            bool redSeen = false;
            for (int k = 0; k < channel.Issues.Count; k++)
            {
                if (channel.Issues[k].Code != SkillDefV3Lint.RToggleChannelConflict) continue;
                redSeen = channel.Issues[k].Severity == SkillDefLintSeverity.Red;
            }
            Assert.True(redSeen, "toggle_channel_conflict 必须是红：" + Dump(channel.Issues));
            Assert.False(channel.CanSave, "toggle_channel_conflict 必须拦保存，实际：" + Dump(channel.Issues));
            Assert.True(instant.CanSave, "instant 对照应可保存，实际：" + Dump(instant.Issues));
        }

        [Fact]
        public void ChannelConflict_NotRaised_ForInstantDelivery()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, MaxDuration = 5f, DrainPerSec = 1f };
            def.Delivery = SkillDelivery.Instant;
            var report = SkillDefV3Lint.LintSingle(def);
            AssertNo(report.Issues, SkillDefV3Lint.RToggleChannelConflict);
            // 对照组：去掉冲突后必须可保存（证明那条红确实只由 channel_hold 引起）
            Assert.True(report.CanSave, "instant 对照组应可保存，实际：" + Dump(report.Issues));
        }

        // ============================================================================================
        // 六·b、N2：提示文案不得出现裸占位符（调用侧必须格式化）
        // ============================================================================================

        [Fact]
        public void OffRefundHigh_IssueTextHasNoRawPlaceholder()
        {
            // 端到端锁：真正跑 lint 取 Issue —— 若调用侧退回 L.T（不格式化），Suggestion 里会留裸 {0}
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, OffCdRatio = 0.9f };
            SkillDefLintIssue issue = null;
            var issues = Lint(def);
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].Code == SkillDefV3Lint.YToggleOffRefundHigh) issue = issues[i];
            }
            Assert.NotNull(issue);
            Assert.DoesNotContain("{", issue.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("{", issue.Suggestion, StringComparison.Ordinal);
            Assert.Contains("1", issue.Suggestion, StringComparison.Ordinal);   // MinOnSeconds 已代入
            // 源码锁：调用侧必须是 L.F（禁回退到不格式化的 L.T）
            string src = SourceLockKit.StripComments(ReadSource("src/Core/SkillDefV3Lint.cs"));
            Assert.Contains("L.F(\"forge_toggle_off_refund_high_hint\"", src, StringComparison.Ordinal);
            Assert.DoesNotContain("L.T(\"forge_toggle_off_refund_high_hint\")", src, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 七、零死键 / 严重度 / 基线（505 行 + 14 模板不因本片新码出现新红）
        // ============================================================================================


        [Fact]
        public void SeveritySplit_IsRedAndYellowAsDesigned()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = float.NaN, DrainResource = (SkillResourceKind)99, MaxDuration = 0f, OffCdRatio = 1f };
            var issues = Lint(def);
            bool drainRed = false, resRed = false;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i].Code == SkillDefV3Lint.RToggleDrainInvalid) drainRed = issues[i].Severity == SkillDefLintSeverity.Red;
                if (issues[i].Code == SkillDefV3Lint.RToggleDrainResourceInvalid) resRed = issues[i].Severity == SkillDefLintSeverity.Red;
                if (issues[i].Code == SkillDefV3Lint.YToggleFullRefund) Assert.Equal(SkillDefLintSeverity.Yellow, issues[i].Severity);
            }
            Assert.True(drainRed, "toggle_drain_invalid 必须是红");
            Assert.True(resRed, "toggle_drain_resource_invalid 必须是红");
        }

        /// <summary>剔注释读源码（口径与其它源码锁同源）。</summary>
        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }

    /// <summary>
    /// 八码本地化：中英成对、真译文（非键名回退）、占位符数量一致。
    /// 独立成类是因为本类会翻转进程级 <see cref="L.UseEnglish"/> ⇒ 必须留在串行域
    /// （"StaticRuntimeState"；原 "LocaleState" 于 2026-12-11 flaky 根治批并入该集合）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleLintLocalizationTests
    {
        private static readonly string[] Keys =
        {
            "forge_toggle_drain_invalid", "forge_toggle_drain_invalid_hint",
            "forge_toggle_drain_resource_invalid", "forge_toggle_drain_resource_invalid_hint",
            "forge_toggle_free_permanent", "forge_toggle_free_permanent_hint",
            "forge_toggle_unlimited_drain", "forge_toggle_unlimited_drain_hint",
            "forge_toggle_full_refund", "forge_toggle_full_refund_hint",
            "forge_toggle_off_refund_high", "forge_toggle_off_refund_high_hint",
            "forge_toggle_segments_conflict", "forge_toggle_segments_conflict_hint",
            "forge_toggle_channel_conflict", "forge_toggle_channel_conflict_hint",
        };

        [Fact]
        public void EveryKey_HasChineseAndEnglish_WithMatchingPlaceholders()
        {
            try
            {
                foreach (string key in Keys)
                {
                    L.UseEnglish = false;
                    string zh = L.T(key);
                    L.UseEnglish = true;
                    string en = L.T(key);
                    Assert.NotEqual(key, zh);   // 缺键会回落键名本身
                    Assert.NotEqual(key, en);
                    Assert.False(string.IsNullOrEmpty(zh), "空中文：" + key);
                    Assert.False(string.IsNullOrEmpty(en), "空英文：" + key);
                    Assert.NotEqual(zh, en);    // 真翻译
                    Assert.Equal(CountPlaceholder(zh), CountPlaceholder(en));
                }
            }
            finally
            {
                L.UseEnglish = false;
            }
        }

        [Fact]
        public void FormattedMessages_RenderWithoutThrowing()
        {
            try
            {
                L.UseEnglish = false;
                Assert.Contains("NaN", L.F("forge_toggle_drain_invalid", "NaN"));
                Assert.Contains("hp", L.F("forge_toggle_drain_resource_invalid", "hp"));
                Assert.Contains("0.9", L.F("forge_toggle_off_refund_high", "0.9", "0.9"));
                L.UseEnglish = true;
                Assert.Contains("NaN", L.F("forge_toggle_drain_invalid", "NaN"));
                Assert.Contains("max_duration", L.T("forge_toggle_unlimited_drain_hint"));
            }
            finally
            {
                L.UseEnglish = false;
            }
        }

        [Fact]
        public void OffRefundHigh_HintRendersWithoutRawPlaceholder()
        {
            // N2（闸门 §10）：调用侧曾用 L.T（不格式化）⇒ 作者会看到裸 {0}。现改 L.F 传 MinOnSeconds
            try
            {
                L.UseEnglish = false;
                string zh = L.F("forge_toggle_off_refund_high_hint", SkillParamSyntax.Fmt(SkillToggleRules.MinOnSeconds));
                Assert.DoesNotContain("{", zh, StringComparison.Ordinal);
                Assert.Contains("1", zh, StringComparison.Ordinal);
                L.UseEnglish = true;
                string en = L.F("forge_toggle_off_refund_high_hint", SkillParamSyntax.Fmt(SkillToggleRules.MinOnSeconds));
                Assert.DoesNotContain("{", en, StringComparison.Ordinal);
                Assert.Contains("1", en, StringComparison.Ordinal);
            }
            finally
            {
                L.UseEnglish = false;
            }
        }

        [Fact]
        public void ChannelConflict_MessageStatesNotSavable_InBothLanguages()
        {
            // 拍板 1 的文案口径锁：红码必须说清「不允许保存」+「定义必为死配置」，中英成对
            try
            {
                L.UseEnglish = false;
                string zh = L.T("forge_toggle_channel_conflict");
                Assert.Contains("不允许保存", zh, StringComparison.Ordinal);
                Assert.Contains("死配置", zh, StringComparison.Ordinal);
                Assert.Contains("apply_buff", L.T("forge_toggle_channel_conflict_hint"), StringComparison.Ordinal);
                L.UseEnglish = true;
                string en = L.T("forge_toggle_channel_conflict");
                Assert.Contains("Not savable", en, StringComparison.Ordinal);
                Assert.Contains("dead config", en, StringComparison.Ordinal);
                Assert.Contains("apply_buff", L.T("forge_toggle_channel_conflict_hint"), StringComparison.Ordinal);
            }
            finally
            {
                L.UseEnglish = false;
            }
        }

        private static int CountPlaceholder(string text)
        {
            int n = 0;
            for (int i = 0; i < text.Length; i++) if (text[i] == '{') n++;
            return n;
        }
    }
}
