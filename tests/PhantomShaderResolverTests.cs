using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M7-05 切片十a：透明 shader 选型 resolver 纯函数测试。
    // 覆盖：优先级（Standard > Legacy Bumped Diffuse > Legacy Diffuse > Unlit/Transparent）、
    //       四要件门槛（_SrcBlend/_DstBlend/_ZWrite/_Color 缺一不可）、
    //       全 null / 全不满足的诚实结论、rim 候选识别与去重。
    public sealed class PhantomShaderResolverTests
    {
        private static ShaderProbeRecord Rec(string name,
            bool src = false, bool dst = false, bool zwrite = false, bool color = false,
            bool fresnel = false, bool edgeGlow = false, bool glowColor = false)
        {
            return new ShaderProbeRecord
            {
                Name = name,
                HasSrcBlend = src,
                HasDstBlend = dst,
                HasZWrite = zwrite,
                HasColor = color,
                HasFresnelFade = fresnel,
                HasEdgeGlow = edgeGlow,
                HasGlowColor = glowColor,
            };
        }

        private static ShaderProbeRecord FullBody(string name)
        {
            return Rec(name, src: true, dst: true, zwrite: true, color: true);
        }

        // ---------- 优先级 ----------

        [Fact]
        public void Resolve_StandardWinsWhenEligible()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                FullBody("Standard"),
                FullBody("Legacy Shaders/Transparent/Bumped Diffuse"),
                FullBody("Legacy Shaders/Transparent/Diffuse"),
                FullBody("Unlit/Transparent"),
            });

            Assert.Equal("Standard", sel.RecommendedBodyShader);
            Assert.True(sel.HasUsableTransparentShader);
        }

        [Fact]
        public void Resolve_BumpedDiffuseWinsWhenStandardMissingZWrite()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Standard", src: true, dst: true, zwrite: false, color: true),
                FullBody("Legacy Shaders/Transparent/Bumped Diffuse"),
                FullBody("Legacy Shaders/Transparent/Diffuse"),
            });

            Assert.Equal("Legacy Shaders/Transparent/Bumped Diffuse", sel.RecommendedBodyShader);
        }

        [Fact]
        public void Resolve_DiffuseWinsWhenEarlierCandidatesIneligible()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Standard", src: true, dst: true, zwrite: true, color: false),
                Rec("Legacy Shaders/Transparent/Bumped Diffuse", src: true, dst: true, zwrite: false, color: true),
                FullBody("Legacy Shaders/Transparent/Diffuse"),
            });

            Assert.Equal("Legacy Shaders/Transparent/Diffuse", sel.RecommendedBodyShader);
        }

        [Fact]
        public void Resolve_UnlitTransparentWinsWhenLegacyAllIneligible()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Standard", src: false, dst: true, zwrite: true, color: true),
                Rec("Legacy Shaders/Transparent/Bumped Diffuse", src: true, dst: true, zwrite: true, color: false),
                Rec("Legacy Shaders/Transparent/Diffuse", src: true, dst: false, zwrite: true, color: true),
                FullBody("Unlit/Transparent"),
            });

            Assert.Equal("Unlit/Transparent", sel.RecommendedBodyShader);
        }

        // ---------- 四要件门槛 ----------

        [Theory]
        [InlineData("Standard", true, true, true, false)]       // 缺 _Color
        [InlineData("Standard", true, true, false, true)]       // 缺 _ZWrite
        [InlineData("Standard", true, false, true, true)]       // 缺 _DstBlend
        [InlineData("Standard", false, true, true, true)]       // 缺 _SrcBlend
        public void Resolve_MissingAnyRequiredProperty_NotEligible(string name, bool src, bool dst, bool zwrite, bool color)
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec(name, src: src, dst: dst, zwrite: zwrite, color: color),
            });

            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
        }

        // ---------- 全 null / 全不满足诚实结论 ----------

        [Fact]
        public void Resolve_EmptyRecords_HonestFallback()
        {
            var sel = PhantomShaderResolver.Resolve(new ShaderProbeRecord[0]);

            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
            Assert.Empty(sel.RimCandidates);
        }

        [Fact]
        public void Resolve_NullRecords_HonestFallback()
        {
            var sel = PhantomShaderResolver.Resolve(null);

            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
            Assert.Empty(sel.RimCandidates);
        }

        [Fact]
        public void Resolve_AllCandidatesPresentButIneligible_HonestFallback()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Standard", src: true, dst: true, zwrite: true, color: false),
                Rec("Legacy Shaders/Transparent/Bumped Diffuse", src: true, dst: true, zwrite: false, color: true),
                Rec("Legacy Shaders/Transparent/Diffuse", src: true, dst: false, zwrite: true, color: true),
                Rec("Unlit/Transparent", src: false, dst: true, zwrite: true, color: true),
            });

            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
        }

        [Fact]
        public void Resolve_OnlyIrrelevantNamesPresent_HonestFallback()
        {
            // 探针全 null 的等价表达：记录里只有候选表之外的 shader，四优先名一个都没有。
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                FullBody("Custom/Creature"),
                FullBody("Sprites/Default"),
            });

            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
        }

        // ---------- rim 识别 ----------

        [Fact]
        public void Resolve_RimCandidates_AnyOfThreeProps()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                FullBody("Standard"),
                Rec("Custom/SomeFresnel", fresnel: true),
                Rec("Custom/SomeEdge", edgeGlow: true),
                Rec("Custom/SomeGlow", glowColor: true),
                Rec("Custom/None", src: true, dst: true, zwrite: true, color: true),
            });

            Assert.Contains("Custom/SomeFresnel", sel.RimCandidates);
            Assert.Contains("Custom/SomeEdge", sel.RimCandidates);
            Assert.Contains("Custom/SomeGlow", sel.RimCandidates);
            Assert.DoesNotContain("Custom/None", sel.RimCandidates);
            Assert.DoesNotContain("Standard", sel.RimCandidates);
        }

        [Fact]
        public void Resolve_RimCandidates_Deduplicated()
        {
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Custom/Rim", fresnel: true, edgeGlow: true, glowColor: true),
                Rec("Custom/Rim", fresnel: true),
            });

            Assert.Single(sel.RimCandidates);
            Assert.Equal("Custom/Rim", sel.RimCandidates[0]);
        }

        [Fact]
        public void Resolve_RimCandidateCanBeNonBodyShader()
        {
            // rim shader 即使不满足透明主体四要件，也应进入 rim 清单；且不影响主体诚实结论。
            var sel = PhantomShaderResolver.Resolve(new[]
            {
                Rec("Custom/RimOnly", fresnel: true),
            });

            Assert.Single(sel.RimCandidates);
            Assert.Equal("Custom/RimOnly", sel.RimCandidates[0]);
            Assert.False(sel.HasUsableTransparentShader);
            Assert.Null(sel.RecommendedBodyShader);
        }

        [Fact]
        public void Resolve_NullRecordEntries_Skipped()
        {
            var sel = PhantomShaderResolver.Resolve(new ShaderProbeRecord[] { null, FullBody("Standard") });

            Assert.Equal("Standard", sel.RecommendedBodyShader);
            Assert.True(sel.HasUsableTransparentShader);
        }
    }
}
