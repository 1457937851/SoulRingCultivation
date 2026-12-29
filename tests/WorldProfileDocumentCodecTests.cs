using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §2.2 / §2.3）：世界档案与绑定表信封编解码。
    public sealed class WorldProfileDocumentCodecTests
    {
        private static WorldProfileDocument SampleDoc()
        {
            var doc = new WorldProfileDocument
            {
                FormatVersion = WorldProfileDocumentCodec.CurrentFormatVersion,
                ProfileSchema = SoulSaveCodec.CurrentSchemaVersion,
                UpdatedUnix = 1781234567L
            };
            var e = new WorldProfileEntry
            {
                Key = "steam:76561198012345678#1234567890123456789",
                Token = "steam:76561198012345678",
                Trusted = true,
                PlayerId = "1234567890123456789",
                DisplayName = "Tester",
                CreatedUnix = 1781200000L,
                UpdatedUnix = 1781234567L
            };
            SoulSaveCodec.Encode(new SoulSaveData { Level = 10, Spirit = 50f, SoulId = "W01", SoulCategory = "weapon" }, e.Data, false);
            e.Data[SoulSaveCodec.KeyRings] = "1|1000|stout";
            e.Data[SoulSaveCodec.KeyTune] = "W01_A01a:5:2";
            e.Food[WorldProfileFoodKeys.KeyActiveFoods] = "a=1";
            e.Food[WorldProfileFoodKeys.KeyElixirCdPrefix + "blood_sausage"] = "999";
            doc.Profiles.Add(e);
            return doc;
        }

        [Fact]
        public void RoundTrip_PreservesAllFieldsAndDataDicts()
        {
            WorldProfileDocument original = SampleDoc();
            string json = WorldProfileDocumentCodec.Serialize(original);
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Equal(WorldProfileDocumentCodec.CurrentFormatVersion, parsed.FormatVersion);
            Assert.Equal(SoulSaveCodec.CurrentSchemaVersion, parsed.ProfileSchema);
            Assert.Equal(1781234567L, parsed.UpdatedUnix);
            Assert.Single(parsed.Profiles);
            WorldProfileEntry e = parsed.Profiles[0];
            Assert.Equal(original.Profiles[0].Key, e.Key);
            Assert.Equal(original.Profiles[0].Token, e.Token);
            Assert.True(e.Trusted);
            Assert.Equal(original.Profiles[0].PlayerId, e.PlayerId);
            Assert.Equal("Tester", e.DisplayName);
            Assert.Equal(1781200000L, e.CreatedUnix);
            Assert.Equal(1781234567L, e.UpdatedUnix);
            foreach (KeyValuePair<string, string> kv in original.Profiles[0].Data)
                Assert.Equal(kv.Value, e.Data[kv.Key]);
            foreach (KeyValuePair<string, string> kv in original.Profiles[0].Food)
                Assert.Equal(kv.Value, e.Food[kv.Key]);
            // [规格同步 · 2026-12-23 成长路线B1] growth 子对象往返逐键等值
            Assert.NotNull(e.Growth);
            Assert.Empty(e.Growth);
            Assert.Equal(15, e.Data.Count);
        }

        [Fact]
        public void Serialize_IncludesEnvelopeKeys_AndIsDeterministic()
        {
            WorldProfileDocument doc = SampleDoc();
            string a = WorldProfileDocumentCodec.Serialize(doc);
            string b = WorldProfileDocumentCodec.Serialize(doc);
            Assert.Equal(a, b);
            Assert.Contains("\"format_version\":1", a);
            Assert.Contains("\"profile_schema\":" + SoulSaveCodec.CurrentSchemaVersion, a);
            Assert.Contains("\"profiles\":[", a);
            Assert.Contains("\"data\":{", a);
            Assert.Contains("\"food\":{", a);
        }

        [Fact]
        public void Serialize_EmptyDocument_RoundTrips()
        {
            var doc = new WorldProfileDocument();
            string json = WorldProfileDocumentCodec.Serialize(doc);
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.NotNull(parsed);
            Assert.Empty(parsed.Profiles);
            Assert.Equal(WorldProfileDocumentCodec.CurrentFormatVersion, parsed.FormatVersion);
        }

        [Fact]
        public void Serialize_NullDocument_DoesNotThrow()
        {
            string json = WorldProfileDocumentCodec.Serialize(null);
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Empty(parsed.Profiles);
        }

        [Fact]
        public void CreateEmptyProfile_IsUnawakenedWith15KeysAndFoodDefaults()
        {
            WorldProfileEntry e = WorldProfileDocument.CreateEmptyProfile(
                "steam:1#2", "steam:1", true, "2", "Newbie", 1781200000L);
            Assert.Equal("steam:1#2", e.Key);
            Assert.Equal(1781200000L, e.CreatedUnix);
            Assert.Equal(1781200000L, e.UpdatedUnix);
            Assert.Equal(15, e.Data.Count);
            for (int i = 0; i < SoulSaveCodec.S1PlayerKeys.Length; i++)
                Assert.True(e.Data.ContainsKey(SoulSaveCodec.S1PlayerKeys[i]), "缺键：" + SoulSaveCodec.S1PlayerKeys[i]);
            Assert.Equal("1", e.Data[SoulSaveCodec.KeyLevel]);
            Assert.Equal("", e.Data[SoulSaveCodec.KeySoulId]);
            Assert.Equal(SoulSaveCodec.CurrentSchemaVersion.ToString(), e.Data[SoulSaveCodec.KeySchemaVersion]);
            Assert.Equal("", e.Food[WorldProfileFoodKeys.KeyActiveFoods]);
            Assert.Equal("", e.Food[WorldProfileFoodKeys.KeyCdWorldUid]);
            Assert.Equal(4, e.Food.Count);
            // [规格同步 · 2026-12-23 成长路线B1] CreateEmptyProfile 预置 growth 7 键（当前路线 + 预设 1..6，空值）
            Assert.Equal(7, e.Growth.Count);
            foreach (string key in WorldProfileGrowthKeys.FixedKeys) Assert.Equal("", e.Growth[key]);
        }

        [Fact]
        public void CreateEmptyProfile_RoundTripsThroughCodec()
        {
            var doc = new WorldProfileDocument();
            doc.Profiles.Add(WorldProfileDocument.CreateEmptyProfile("k#1", "k", false, "1", "N", 5L));
            string json = WorldProfileDocumentCodec.Serialize(doc);
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Equal("k#1", parsed.Profiles[0].Key);
            Assert.False(parsed.Profiles[0].Trusted);
            Assert.Equal(15, parsed.Profiles[0].Data.Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{")]
        [InlineData("{\"profiles\":[}")]
        [InlineData("{\"format_version\":1} trailing")]
        public void TryParse_CorruptInput_FailsWithError(string json)
        {
            WorldProfileDocument doc;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParse(json, out doc, out error));
            Assert.Null(doc);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void TryParse_RejectsFutureFormatVersion()
        {
            string json = "{\"format_version\":2,\"profiles\":[]}";
            WorldProfileDocument doc;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParse(json, out doc, out error));
            Assert.Contains("版本", error);
        }

        [Fact]
        public void TryParse_RejectsFutureProfileSchema()
        {
            string json = "{\"format_version\":1,\"profile_schema\":4,\"profiles\":[]}";
            WorldProfileDocument doc;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParse(json, out doc, out error));
            Assert.Contains("版本", error);
        }

        [Fact]
        public void TryParse_SkipsUnknownTopLevelAndEntryKeys()
        {
            string json = "{\"format_version\":1,\"future_top\":{\"a\":[1,2,{\"b\":true}]},"
                        + "\"profiles\":[{\"key\":\"k#1\",\"future_entry\":[\"x\"],\"token\":\"steam:1\"}]}";
            WorldProfileDocument doc;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out doc, out error), error ?? "");
            Assert.Single(doc.Profiles);
            Assert.Equal("k#1", doc.Profiles[0].Key);
            Assert.Equal("steam:1", doc.Profiles[0].Token);
        }

        [Fact]
        public void TryParse_MissingOptionalFields_UsesDefaults()
        {
            string json = "{\"profiles\":[{\"key\":\"k\"}]}";
            WorldProfileDocument doc;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out doc, out error), error ?? "");
            WorldProfileEntry e = doc.Profiles[0];
            Assert.Equal("k", e.Key);
            Assert.Equal("", e.Token);
            Assert.False(e.Trusted);
            Assert.Equal("", e.PlayerId);
            Assert.NotNull(e.Data);
            Assert.Empty(e.Data);
            Assert.NotNull(e.Food);
            Assert.Empty(e.Food);
        }

        [Fact]
        public void TryParse_ProfilesNotArray_Fails()
        {
            WorldProfileDocument doc;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParse("{\"profiles\":{}}", out doc, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void RoundTrip_EscapesQuotesBackslashNewlineAndUnicode()
        {
            string display = "名" + ((char)34) + "字" + ((char)92) + "换" + ((char)10) + "行";
            var doc = new WorldProfileDocument();
            var e = new WorldProfileEntry { Key = "k#1", Token = "steam:1", DisplayName = display };
            e.Data["dd_x"] = "a" + ((char)34) + "b";
            doc.Profiles.Add(e);
            string json = WorldProfileDocumentCodec.Serialize(doc);
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Equal(display, parsed.Profiles[0].DisplayName);
            Assert.Equal("a" + ((char)34) + "b", parsed.Profiles[0].Data["dd_x"]);
        }

        // ---------------- 绑定表 ----------------

        private static WorldBindingsDocument SampleBindings()
        {
            var doc = new WorldBindingsDocument { UpdatedUnix = 1781234567L };
            var b = new WorldBinding
            {
                PlayerId = "123", Token = "steam:76561198012345678", Trusted = true,
                FirstSeenUnix = 1781200000L, LastSeenUnix = 1781234567L, DisplayName = "Tester"
            };
            b.Conflicts.Add(new WorldBindingConflict { Unix = 1781234000L, OtherToken = "steam:999", Action = "rejected" });
            doc.Bindings.Add(b);
            doc.Unbound.Add(new WorldUnboundRecord { PlayerId = "456", Reason = "host_unbind", Unix = 1781234500L });
            return doc;
        }

        [Fact]
        public void Bindings_RoundTrip_PreservesConflictsAndUnbound()
        {
            WorldBindingsDocument original = SampleBindings();
            string json = WorldProfileDocumentCodec.SerializeBindings(original);
            WorldBindingsDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParseBindings(json, out parsed, out error), error ?? "");
            Assert.Equal(1781234567L, parsed.UpdatedUnix);
            Assert.Single(parsed.Bindings);
            WorldBinding b = parsed.Bindings[0];
            Assert.Equal("123", b.PlayerId);
            Assert.Equal("steam:76561198012345678", b.Token);
            Assert.True(b.Trusted);
            Assert.Equal(1781200000L, b.FirstSeenUnix);
            Assert.Equal("Tester", b.DisplayName);
            Assert.Single(b.Conflicts);
            Assert.Equal("steam:999", b.Conflicts[0].OtherToken);
            Assert.Equal("rejected", b.Conflicts[0].Action);
            Assert.Single(parsed.Unbound);
            Assert.Equal("456", parsed.Unbound[0].PlayerId);
            Assert.Equal("host_unbind", parsed.Unbound[0].Reason);
            Assert.Equal(1781234500L, parsed.Unbound[0].Unix);
        }

        [Fact]
        public void Bindings_EmptyDoc_RoundTrips()
        {
            string json = WorldProfileDocumentCodec.SerializeBindings(new WorldBindingsDocument());
            WorldBindingsDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParseBindings(json, out parsed, out error), error ?? "");
            Assert.Empty(parsed.Bindings);
            Assert.Empty(parsed.Unbound);
        }

        [Fact]
        public void Bindings_FutureVersionAndUnknownKeys()
        {
            WorldBindingsDocument parsed;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParseBindings("{\"format_version\":9,\"bindings\":[]}", out parsed, out error));
            Assert.Contains("版本", error);
            string json = "{\"format_version\":1,\"future\":{\"x\":[1]},\"bindings\":[{\"player_id\":\"1\",\"extra\":true}]}";
            Assert.True(WorldProfileDocumentCodec.TryParseBindings(json, out parsed, out error), error ?? "");
            Assert.Single(parsed.Bindings);
            Assert.Equal("1", parsed.Bindings[0].PlayerId);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{")]
        [InlineData("{\"bindings\":5}")]
        public void Bindings_Corrupt_Rejected(string json)
        {
            WorldBindingsDocument parsed;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParseBindings(json, out parsed, out error));
            Assert.Null(parsed);
            Assert.False(string.IsNullOrEmpty(error));
        }
    }
}
