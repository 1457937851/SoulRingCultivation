using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    public sealed class SkillActionParserTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Parse_EmptyOrWhitespace_ReturnsEmptySpec(string raw)
        {
            var spec = SkillActionParser.Parse(raw);
            Assert.False(spec.HasAny);
            Assert.False(spec.ExplicitNone);
            Assert.Null(spec.Trigger1);
        }

        [Theory]
        [InlineData("无动作")]
        [InlineData("不播放动作")]
        [InlineData("none")]
        [InlineData("-")]
        [InlineData("无")]
        [InlineData("_none_")]
        public void Parse_ExplicitNoneTokens_SetsExplicitNone(string raw)
        {
            var spec = SkillActionParser.Parse(raw);
            Assert.True(spec.ExplicitNone);
            Assert.True(spec.HasAny);
        }

        [Fact]
        public void Parse_TwoTriggersAndModifiers_ParsesAllFields()
        {
            var spec = SkillActionParser.Parse("swing_longsword0+swing_longsword2; dash:1.2; back:0.5; block:1.5; delay:0.25");

            Assert.Equal("swing_longsword0", spec.Trigger1);
            Assert.Equal("swing_longsword2", spec.Trigger2);
            Assert.Equal(1.2f, spec.Dash, 3);
            Assert.Equal(0.5f, spec.Back, 3);
            Assert.True(spec.Blocking);
            Assert.Equal(1.5f, spec.BlockSeconds, 3);
            Assert.Equal(0.25f, spec.Delay, 3);
        }

        [Fact]
        public void Parse_SegmentWithComma_PreservesStartAndEndWithoutLeakingSecondTrigger()
        {
            var spec = SkillActionParser.Parse("atgeir_secondary,seg:0.2,0.8,dash:1.5");

            Assert.Equal("atgeir_secondary", spec.Trigger1);
            Assert.Null(spec.Trigger2);
            Assert.True(spec.Segment);
            Assert.Equal(0.2f, spec.SegStart, 3);
            Assert.Equal(0.8f, spec.SegEnd, 3);
            Assert.Equal(1.5f, spec.Dash, 3);
        }

        [Fact]
        public void Parse_SegmentWithInvertedRange_ClampsEndAtLeastStartPlusPointTwo()
        {
            var spec = SkillActionParser.Parse("seg:0.85,0.2");

            Assert.True(spec.Segment);
            Assert.Equal(0.85f, spec.SegStart, 3);
            Assert.Equal(1.0f, spec.SegEnd, 3);
        }

        [Fact]
        public void Parse_HoldAndChineseDelimiters_WorkAsExpected()
        {
            var spec = SkillActionParser.Parse("swing_sledge，hold:0.45 和 blocking");

            Assert.Equal("swing_sledge", spec.Trigger1);
            Assert.True(spec.Hold);
            Assert.Equal(0.45f, spec.HoldNorm, 3);
            Assert.True(spec.Blocking);
            Assert.Equal(0.8f, spec.BlockSeconds, 3);
        }
    }
}
