using System;
using System.Collections.Generic;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // anim_spec 动作名白名单门禁（M4 工单 05）：覆盖 Core 纯校验 token 提取与四表跨表校验两条路径。
    public sealed class AnimTriggerWhitelistTests
    {
        // ---------------- 纯函数：SkillActionParser.ExtractTriggerTokens ----------------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("none")]
        [InlineData("无动作")]
        [InlineData("不播放动作")]
        [InlineData("-")]
        [InlineData("无")]
        public void ExtractTriggerTokens_NoneAndChineseAliases_AreExempt(string spec)
        {
            Assert.Empty(SkillActionParser.ExtractTriggerTokens(spec));
        }

        [Theory]
        [InlineData("dash:6")]
        [InlineData("back:3")]
        [InlineData("block:0.7")]
        [InlineData("delay:0.25")]
        [InlineData("hold:0.95")]
        [InlineData("hold")]
        [InlineData("seg:0.2,0.8")]
        [InlineData("spin")]
        [InlineData("blocking")]
        [InlineData("block")]
        public void ExtractTriggerTokens_SyntaxKeywords_AreExempt(string spec)
        {
            Assert.Empty(SkillActionParser.ExtractTriggerTokens(spec));
        }

        [Fact]
        public void ExtractTriggerTokens_PlusMultiSegment_ExpandsAll()
        {
            Assert.Equal(new[] { "swing_longsword0", "swing_longsword2" },
                SkillActionParser.ExtractTriggerTokens("swing_longsword0+swing_longsword2"));
        }

        [Theory]
        [InlineData("swing_longsword0 和 swing_longsword2")]
        [InlineData("swing_longsword0 与 swing_longsword2")]
        [InlineData("swing_longsword0、swing_longsword2")]
        [InlineData("swing_longsword0，swing_longsword2")]
        [InlineData("swing_longsword0,swing_longsword2")]
        public void ExtractTriggerTokens_ChineseConnectors_AreSplit(string spec)
        {
            Assert.Equal(new[] { "swing_longsword0", "swing_longsword2" },
                SkillActionParser.ExtractTriggerTokens(spec));
        }

        [Fact]
        public void ExtractTriggerTokens_MixedKeywordsAndTriggers_KeepsOnlyTriggers()
        {
            Assert.Equal(new[] { "swing_longsword0", "swing_longsword2" },
                SkillActionParser.ExtractTriggerTokens("swing_longsword0; delay:0.25; dash:6; swing_longsword2; block:0.7"));
        }

        [Fact]
        public void ExtractTriggerTokens_TrimsSurroundingSpaces()
        {
            Assert.Equal(new[] { "swing_longsword0", "swing_longsword2" },
                SkillActionParser.ExtractTriggerTokens("  swing_longsword0 + swing_longsword2  "));
        }

        [Fact]
        public void ExtractTriggerTokens_PreservesCase_ForCaseSensitiveBaseline()
        {
            Assert.Equal(new[] { "Swing_Longsword0" },
                SkillActionParser.ExtractTriggerTokens("Swing_Longsword0"));
        }

        // ---------------- 四表跨表校验：委托注入 ----------------

        private static FourCsvSourceData Legal()
        {
            return FourCsvSourceData.FromTexts(
                SkillV2Fixture.WuhunCsv(),
                SkillV2Fixture.ActiveCsv(),
                SkillV2Fixture.PassiveCsv(),
                SkillV2Fixture.PresentationCsv());
        }

        private static FourCsvValidatorOptions FullWithAnim(Func<string, bool> animTriggerExists)
        {
            return new FourCsvValidatorOptions
            {
                FullDataset = true,
                AvailableWavKeys = SkillV2Fixture.WavKeys(),
                AnimTriggerExists = animTriggerExists
            };
        }

        // 把 skill_presentation.csv 中某一行（按 skillId）的 anim_spec 列改成指定值
        private static string SetPresentationAnimSpec(string csv, string skillId, string animSpec)
        {
            var lines = csv.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith(skillId + "|", StringComparison.Ordinal)) continue;
                var cols = lines[i].Split('|');
                cols[1] = animSpec;
                lines[i] = string.Join("|", cols);
                return string.Join("\n", lines);
            }
            throw new InvalidOperationException("no presentation row: " + skillId);
        }

        // 被动表现行全 none 的夹具（对齐真实 data/skill_presentation.csv：504 被动行全 none）
        private static string PresentationCsvPassiveNone()
        {
            var sb = new StringBuilder();
            sb.Append(SkillV2Fixture.PresentationHeader).Append('\n');
            foreach (var row in SkillV2Fixture.PresentationRows())
            {
                var cols = row.Split('|');
                if (cols[0].IndexOf("_P", StringComparison.Ordinal) > 0) cols[1] = "none";
                sb.Append(string.Join("|", cols)).Append('\n');
            }
            return sb.ToString();
        }

        [Fact]
        public void Validate_KnownTriggerName_Passes()
        {
            var report = FourCsvValidator.Validate(Legal(), FullWithAnim(name => name == "swing_longsword0"));
            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(1009, report.AnimTriggerKnownCount);
            Assert.Equal(0, report.AnimTriggerUnknownCount);
        }

        [Fact]
        public void Validate_UnknownTriggerName_FailsWithSkillIdAndToken()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01", "swing_longsword0+bogus_trigger_xyz");

            var report = FourCsvValidator.Validate(data, FullWithAnim(name => name == "swing_longsword0"));

            Assert.False(report.IsValid);
            Assert.Contains(report.Errors, e => e.IndexOf("W01_A01", StringComparison.Ordinal) >= 0
                && e.IndexOf("bogus_trigger_xyz", StringComparison.Ordinal) >= 0);
            Assert.True(report.AnimTriggerUnknownCount >= 1);
        }

        [Fact]
        public void Validate_NullAnimTriggerDelegate_SkipsCheck()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01", "swing_longsword0+bogus_trigger_xyz");

            var options = new FourCsvValidatorOptions
            {
                FullDataset = true,
                AvailableWavKeys = SkillV2Fixture.WavKeys(),
                AnimTriggerExists = null // bootstrap 态：基线未采集，跳过动作名白名单校验
            };
            var report = FourCsvValidator.Validate(data, options);

            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_NoneAndChineseAliases_AreExemptFromWhitelist()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01", "无动作");
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A02", "none");
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A03", "-");

            // 委托只承认夹具默认的 swing_longsword0：若 none/中文别名未被豁免，其它行会报错，这里也会报错
            var report = FourCsvValidator.Validate(data, FullWithAnim(name => name == "swing_longsword0"));

            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_SyntaxKeywords_AreExempt()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01",
                "swing_longsword0;dash:6;hold:0.95;seg:0.2,0.8;block:0.7;delay:0.25;spin;blocking");

            var report = FourCsvValidator.Validate(data, FullWithAnim(name => name == "swing_longsword0"));

            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_ChineseConnectorAndPlusMultiSegment_AreKnown()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01",
                "swing_longsword0 和 swing_longsword2");

            var known = new HashSet<string>(StringComparer.Ordinal) { "swing_longsword0", "swing_longsword2" };
            var report = FourCsvValidator.Validate(data, FullWithAnim(name => known.Contains(name)));

            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void Validate_WrongCase_Fails()
        {
            var data = Legal();
            data.PresentationText = SetPresentationAnimSpec(data.PresentationText, "W01_A01", "Swing_Longsword0");

            var report = FourCsvValidator.Validate(data, FullWithAnim(name => name == "swing_longsword0"));

            Assert.False(report.IsValid);
            Assert.Contains(report.Errors, e => e.IndexOf("Swing_Longsword0", StringComparison.Ordinal) >= 0);
        }

        [Fact]
        public void Validate_PassiveAllNone_DoesNotFalsePositive()
        {
            var data = FourCsvSourceData.FromTexts(
                SkillV2Fixture.WuhunCsv(),
                SkillV2Fixture.ActiveCsv(),
                SkillV2Fixture.PassiveCsv(),
                PresentationCsvPassiveNone());

            // 只承认主动技夹具用的 swing_longsword0；被动行全 none 必须被豁免，不得误伤
            var report = FourCsvValidator.Validate(data, FullWithAnim(name => name == "swing_longsword0"));

            Assert.True(report.IsValid, report.ToReport());
            Assert.Equal(505, report.AnimTriggerKnownCount);
            Assert.Equal(0, report.AnimTriggerUnknownCount);
        }
    }
}
