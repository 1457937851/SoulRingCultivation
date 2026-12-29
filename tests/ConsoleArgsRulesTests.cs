using Xunit;

namespace DouluoDalu.Tests
{
    // M7-06 卫生债⑫：控制台 quoted 整名解析纯函数（dd_shaderprobe 单查含空格名）。
    public sealed class ConsoleArgsRulesTests
    {
        [Theory]
        [InlineData("\"Standard (Specular setup)\"", "Standard (Specular setup)")]
        [InlineData("'Standard (Specular setup)'", "Standard (Specular setup)")]
        [InlineData("Standard", "Standard")]
        [InlineData("Legacy Shaders/Transparent/Diffuse", "Legacy Shaders/Transparent/Diffuse")]
        [InlineData("  Standard  ", "Standard")]
        [InlineData("", "")]
        public void Unquote_StripsOuterMatchingQuotes(string input, string expected)
        {
            Assert.Equal(expected, ConsoleArgsRules.Unquote(input));
        }

        [Fact]
        public void Unquote_NullReturnsEmpty()
        {
            Assert.Equal("", ConsoleArgsRules.Unquote(null));
        }

        [Fact]
        public void Unquote_MismatchedQuotesKeptAsIs()
        {
            // 首尾不成对引号不是合法 quoted 形式，原样返回（trim 后）。
            Assert.Equal("\"Standard", ConsoleArgsRules.Unquote("\"Standard"));
            Assert.Equal("Standard\"", ConsoleArgsRules.Unquote("Standard\""));
        }

        [Fact]
        public void Unquote_SingleCharQuotesKeptAsIs()
        {
            // 长度 <2 的引号字符不是成对引号，原样返回。
            Assert.Equal("\"", ConsoleArgsRules.Unquote("\""));
        }
    }
}
