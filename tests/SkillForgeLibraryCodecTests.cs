using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>05c2 片：定义库 JSON 编解码 xUnit 契约（往返 / 空库 / 版本闸 / 非法输入）。</summary>
    public sealed class SkillForgeLibraryCodecTests
    {
        private static SkillDefV3 Def(string id, string name)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, WuhunId = "W01", Name = name, School = "强攻", Cd = 5f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "2";
            return def;
        }

        [Fact]
        public void RoundTrip_TwoDefs_PreservesFields()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A", "甲"), Def("CUST_B", "乙") };
            string json = SkillForgeLibraryCodec.Serialize(defs);

            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out parsed, out error));
            Assert.Null(error);
            Assert.Equal(2, parsed.Count);
            Assert.Equal("CUST_A", parsed[0].SkillId);
            Assert.Equal("甲", parsed[0].Name);
            Assert.Equal(5f, parsed[0].Cd);
            Assert.Equal("CUST_B", parsed[1].SkillId);
            Assert.Equal("2", parsed[1].Payloads[0].Params["scale"]);
        }

        [Fact]
        public void RoundTrip_EmptyLibrary_YieldsEmptyList()
        {
            string json = SkillForgeLibraryCodec.Serialize(new List<SkillDefV3>());
            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out parsed, out error));
            Assert.Empty(parsed);
        }

        [Fact]
        public void Serialize_SkipsNullElements()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A", "甲"), null };
            string json = SkillForgeLibraryCodec.Serialize(defs);

            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out parsed, out error));
            Assert.Single(parsed);
        }

        [Fact]
        public void RoundTrip_IsCanonical_Deterministic()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A", "甲") };
            string a = SkillForgeLibraryCodec.Serialize(defs);
            string b = SkillForgeLibraryCodec.Serialize(defs);
            Assert.Equal(a, b);
        }

        [Fact]
        public void TryParse_Garbage_ReturnsFalse()
        {
            List<SkillDefV3> parsed;
            string error;
            Assert.False(SkillForgeLibraryCodec.TryParse("not json", out parsed, out error));
            Assert.NotNull(error);
            Assert.Null(parsed);
        }

        [Fact]
        public void TryParse_VersionTooHigh_Rejects()
        {
            string json = "{\"skills\":[],\"version\":99}";
            List<SkillDefV3> parsed;
            string error;
            Assert.False(SkillForgeLibraryCodec.TryParse(json, out parsed, out error));
            Assert.Contains("版本", error);
        }

        [Fact]
        public void TryParse_MissingSkills_DefaultEmpty()
        {
            string json = "{\"version\":1}";
            List<SkillDefV3> parsed;
            string error;
            Assert.True(SkillForgeLibraryCodec.TryParse(json, out parsed, out error));
            Assert.Empty(parsed);
        }
    }
}
