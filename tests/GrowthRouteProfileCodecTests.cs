using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 可视化成长路线 · B1（2026-12-23）：世界档案 growth 子对象（spec §2.3 / §8.1 GrowthRouteProfileCodecTests）。
    public sealed class GrowthRouteProfileCodecTests
    {
        private static WorldProfileEntry Entry(string pid = "100", string token = "steam:111")
        {
            return WorldProfileDocument.CreateEmptyProfile(
                WorldIdentityRules.ComposeProfileKey(token, pid), token, true, pid, "Tester", 1000);
        }

        private static WorldProfileDocument DocWith(params WorldProfileEntry[] entries)
        {
            var doc = new WorldProfileDocument();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null) doc.Profiles.Add(entries[i]);
            }
            return doc;
        }

        // ---------------- 键集 / 建空档 ----------------

        [Fact]
        public void GrowthKeys_ExactSevenKeys_NotInS1PlayerKeys()
        {
            Assert.Equal("growth_route", WorldProfileGrowthKeys.KeyRoute);
            Assert.Equal("growth_preset_", WorldProfileGrowthKeys.PresetKeyPrefix);
            var expected = new[]
            {
                "growth_route", "growth_preset_1", "growth_preset_2", "growth_preset_3",
                "growth_preset_4", "growth_preset_5", "growth_preset_6"
            };
            Assert.Equal(expected, WorldProfileGrowthKeys.FixedKeys);
            for (int i = 1; i <= 6; i++) Assert.Equal("growth_preset_" + i, WorldProfileGrowthKeys.PresetKey(i));

            // 不并入 S1 15 键（P6-a1 拍板）
            Assert.Equal(15, SoulSaveCodec.S1PlayerKeys.Length);
            foreach (string key in WorldProfileGrowthKeys.FixedKeys)
            {
                Assert.DoesNotContain(key, SoulSaveCodec.S1PlayerKeys);
            }
        }

        [Fact]
        public void CreateEmptyProfile_PresetsSevenEmptyGrowthKeys()
        {
            WorldProfileEntry e = WorldProfileDocument.CreateEmptyProfile("k#1", "k", false, "1", "N", 5L);
            Assert.NotNull(e.Growth);
            Assert.Equal(7, e.Growth.Count);
            foreach (string key in WorldProfileGrowthKeys.FixedKeys)
            {
                Assert.True(e.Growth.ContainsKey(key), "缺键：" + key);
                Assert.Equal("", e.Growth[key]);
            }
            Assert.Equal(15, e.Data.Count);
            Assert.Equal(4, e.Food.Count);
        }

        [Fact]
        public void FormatVersion_StaysOne_ProfileSchemaStaysThree()
        {
            Assert.Equal(1, WorldProfileDocumentCodec.CurrentFormatVersion);
            Assert.Equal(3, SoulSaveCodec.CurrentSchemaVersion);
            Assert.Equal(3, new WorldProfileDocument().ProfileSchema);
        }

        // ---------------- 序列化 / 解析 ----------------

        [Fact]
        public void Serialize_IncludesGrowthObject_AndRoundTrips()
        {
            WorldProfileEntry e = Entry();
            e.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a;3=W01_A06a";
            e.Growth[WorldProfileGrowthKeys.PresetKey(2)] = "W01|2=W01_A02a";
            WorldProfileDocument doc = DocWith(e);

            string json = WorldProfileDocumentCodec.Serialize(doc);
            Assert.Contains("\"growth\":{", json);
            Assert.Equal(json, WorldProfileDocumentCodec.Serialize(doc));   // 确定性

            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Single(parsed.Profiles);
            Dictionary<string, string> g = parsed.Profiles[0].Growth;
            Assert.NotNull(g);
            Assert.Equal(7, g.Count);
            Assert.Equal("W01|1=W01_A01a;3=W01_A06a", g[WorldProfileGrowthKeys.KeyRoute]);
            Assert.Equal("W01|2=W01_A02a", g[WorldProfileGrowthKeys.PresetKey(2)]);
            Assert.Equal("", g[WorldProfileGrowthKeys.PresetKey(6)]);
            // data / food 不受影响
            Assert.Equal(15, parsed.Profiles[0].Data.Count);
            Assert.Equal(4, parsed.Profiles[0].Food.Count);
        }

        [Fact]
        public void Serialize_GrowthKeysOrderedDeterministically()
        {
            WorldProfileEntry e = Entry();
            e.Growth["growth_preset_3"] = "x";
            e.Growth["growth_route"] = "y";
            e.Growth["growth_preset_1"] = "z";
            string json = WorldProfileDocumentCodec.Serialize(DocWith(e));
            int p1 = json.IndexOf("\"growth_preset_1\"", StringComparison.Ordinal);
            int p3 = json.IndexOf("\"growth_preset_3\"", StringComparison.Ordinal);
            int rt = json.IndexOf("\"growth_route\"", StringComparison.Ordinal);
            Assert.True(p1 > 0 && p3 > p1 && rt > p3, "growth 字典键需按 Ordinal 升序输出");
        }

        [Fact]
        public void TryParse_OldFileWithoutGrowth_DefaultsToEmptyDict()
        {
            string json = "{\"format_version\":1,\"profile_schema\":3,\"updated_unix\":0,\"profiles\":[{\"key\":\"k#1\",\"token\":\"steam:1\"}]}";
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Single(parsed.Profiles);
            Assert.NotNull(parsed.Profiles[0].Growth);
            Assert.Empty(parsed.Profiles[0].Growth);
        }

        [Fact]
        public void TryParse_UnknownKeysInsideGrowth_ArePreservedAsOpaqueValues()
        {
            string json = "{\"profiles\":[{\"key\":\"k#1\",\"growth\":{\"growth_route\":\"W01|1=W01_A01a\",\"growth_future\":\"v2\"},\"entry_future\":[1,2]}]}";
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(json, out parsed, out error), error ?? "");
            Assert.Equal("W01|1=W01_A01a", parsed.Profiles[0].Growth["growth_route"]);
            Assert.Equal("v2", parsed.Profiles[0].Growth["growth_future"]);
        }

        [Fact]
        public void TryParse_NonObjectGrowth_FailsCleanly()
        {
            WorldProfileDocument parsed;
            string error;
            Assert.False(WorldProfileDocumentCodec.TryParse(
                "{\"profiles\":[{\"key\":\"k#1\",\"growth\":[1,2]}]}", out parsed, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void RoundTrip_WeirdGrowthValues_EscapedLikeOtherDicts()
        {
            WorldProfileEntry e = Entry();
            string weird = "名" + ((char)34) + "字" + ((char)92) + "\\n";
            e.Growth[WorldProfileGrowthKeys.KeyRoute] = weird;
            WorldProfileDocument parsed;
            string error;
            Assert.True(WorldProfileDocumentCodec.TryParse(
                WorldProfileDocumentCodec.Serialize(DocWith(e)), out parsed, out error), error ?? "");
            Assert.Equal(weird, parsed.Profiles[0].Growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        // ---------------- IsEmptyProfile 计入 Growth ----------------

        [Fact]
        public void IsEmptyProfile_CreateEmpty_IsTrue_AndAnyGrowthValueMakesItFalse()
        {
            WorldProfileEntry e = Entry();
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(e));

            e.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a";
            Assert.False(WorldProfileAdminRules.IsEmptyProfile(e));

            WorldProfileEntry presetOnly = Entry();
            presetOnly.Growth[WorldProfileGrowthKeys.PresetKey(1)] = "W01|1=W01_A01a";
            Assert.False(WorldProfileAdminRules.IsEmptyProfile(presetOnly));

            WorldProfileEntry whitespace = Entry();
            whitespace.Growth[WorldProfileGrowthKeys.KeyRoute] = "   ";
            Assert.True(WorldProfileAdminRules.IsEmptyProfile(whitespace));
        }

        // ---------------- ApplyRebind 迁移 Growth ----------------

        [Fact]
        public void ApplyRebind_MovesGrowth_AndCountsMovedGrowthKeys()
        {
            WorldProfileEntry from = Entry("100", "steam:111");
            from.Data[SoulSaveCodec.KeyLevel] = "13";
            from.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a";
            from.Growth[WorldProfileGrowthKeys.PresetKey(1)] = "W01|2=W01_A02a";
            WorldProfileEntry to = Entry("200", "local:222");
            Dictionary<string, string> fromGrowth = new Dictionary<string, string>(from.Growth, StringComparer.Ordinal);
            WorldProfileDocument doc = DocWith(from, to);

            RebindOutcome o = WorldProfileAdminRules.ApplyRebind(doc, null, "100", "200", 5555);
            Assert.True(o.Ok, o.ReasonZh);
            Assert.Equal(fromGrowth.Count, o.MovedGrowthKeys);
            Assert.Equal(7, o.MovedGrowthKeys);
            foreach (KeyValuePair<string, string> kv in fromGrowth) Assert.Equal(kv.Value, to.Growth[kv.Key]);
            Assert.Equal("W01|1=W01_A01a", to.Growth[WorldProfileGrowthKeys.KeyRoute]);
            Assert.NotSame(from.Growth, to.Growth);
            Assert.Null(doc.Find(WorldIdentityRules.ComposeProfileKey("steam:111", "100")));
            Assert.Single(doc.Profiles);
            Assert.Equal(5555, to.UpdatedUnix);
        }

        [Fact]
        public void ApplyRebind_TargetNonEmpty_ZeroSideEffectsIncludingGrowth()
        {
            WorldProfileEntry from = Entry("100", "steam:111");
            from.Growth[WorldProfileGrowthKeys.KeyRoute] = "W01|1=W01_A01a";
            WorldProfileEntry to = Entry("200", "local:222");
            to.Data[SoulSaveCodec.KeyLevel] = "5";
            WorldProfileDocument doc = DocWith(from, to);
            string before = WorldProfileDocumentCodec.Serialize(doc);

            RebindOutcome bad = WorldProfileAdminRules.ApplyRebind(doc, null, "100", "200", 9999);
            Assert.False(bad.Ok);
            Assert.Equal(0, bad.MovedGrowthKeys);
            Assert.Equal(before, WorldProfileDocumentCodec.Serialize(doc));
            Assert.Equal("", to.Growth[WorldProfileGrowthKeys.KeyRoute]);
        }

        // ---------------- 宿主 / 规则接线锁 ----------------

        [Fact]
        public void SourceLock_AdminRulesIsEmptyProfileChecksGrowth_AndHostAuditListsGrowthKeys()
        {
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "WorldProfileAdminRules.cs"));
            string empty = SourceLockKit.ExtractMethodBody(rules, "public static bool IsEmptyProfile(WorldProfileEntry e)");
            Assert.Contains("e.Growth", empty);
            Assert.Contains("MovedGrowthKeys", rules);
            string rebind = SourceLockKit.ExtractMethodBody(rules,
                "public static RebindOutcome ApplyRebind(WorldProfileDocument doc, WorldBindingsDocument bdoc,");
            Assert.Contains("to.Growth", rebind);
            Assert.Contains("from.Growth", rebind);

            string host = SourceLockKit.StripComments(ReadSource("src", "WorldProfileAdminHost.cs"));
            string hostRebind = SourceLockKit.ExtractMethodBody(host,
                "public static string Rebind(string fromPlayerId, string toPlayerId, string actor)");
            Assert.Contains("\" growthKeys=\" + o.MovedGrowthKeys", hostRebind);

            string codec = SourceLockKit.StripComments(ReadSource("src", "Core", "WorldProfileDocumentCodec.cs"));
            Assert.Contains("\\\"growth\\\"", codec);
            Assert.Contains("key == \"growth\"", codec);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
