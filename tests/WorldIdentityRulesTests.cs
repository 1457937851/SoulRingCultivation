using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // B1（mp-world-store spec §3.2~§3.4 / D12）：身份令牌规范化 + 绑定判据 + 冲突判定。
    public sealed class WorldIdentityRulesTests
    {
        private const string Steam64 = "76561198012345678";

        [Fact]
        public void NormalizeToken_Steamworks_BareSteamId()
        {
            Assert.Equal("steam:" + Steam64, WorldIdentityRules.NormalizeToken("steamworks", Steam64));
        }

        [Theory]
        [InlineData("V" + Steam64, Steam64)]
        [InlineData("S12345", "12345")]
        [InlineData("X999", "999")]
        [InlineData("N42", "42")]
        [InlineData("A7", "7")]
        public void NormalizeToken_Steamworks_StripsSinglePlatformPrefix(string raw, string digits)
        {
            // ★前缀陷阱（spec §3.2）：PlatformUserID.ToString() 带 V/S/X/N/A 前缀，socket GetHostName 是裸值
            Assert.Equal("steam:" + digits, WorldIdentityRules.NormalizeToken("steamworks", raw));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("76a")]
        [InlineData("V")]
        [InlineData("VV123")]
        [InlineData("VX123")]
        [InlineData("Steam_76561198012345678")]
        [InlineData("-76561198012345678")]
        [InlineData(" 123")]
        [InlineData("123 ")]
        [InlineData("123456789012345678901")]   // 21 位 > MaxSteamIdDigits(20)
        public void NormalizeToken_Steamworks_Invalid_ReturnsNull(string raw)
        {
            Assert.Null(WorldIdentityRules.NormalizeToken("steamworks", raw));
        }

        [Fact]
        public void NormalizeToken_Steamworks_TwentyDigitsAccepted()
        {
            string twenty = "12345678901234567890";
            Assert.Equal("steam:" + twenty, WorldIdentityRules.NormalizeToken("steamworks", twenty));
        }

        [Fact]
        public void NormalizeToken_PlayFab_KeepsRaw_AndIsUntrusted()
        {
            string token = WorldIdentityRules.NormalizeToken("playfab", "X9A2B3C4");
            Assert.Equal("pf:X9A2B3C4", token);
            Assert.False(WorldIdentityRules.TokenTrusted(token));
            Assert.Null(WorldIdentityRules.NormalizeToken("playfab", null));
            Assert.Null(WorldIdentityRules.NormalizeToken("playfab", ""));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Steam")]
        [InlineData("steam")]
        [InlineData("steamworks ")]
        [InlineData("playfab2")]
        public void NormalizeToken_UnknownOrMismatchedBackend_ReturnsNull(string backend)
        {
            Assert.Null(WorldIdentityRules.NormalizeToken(backend, Steam64));
        }

        [Theory]
        [InlineData("steam:76561198012345678", true)]
        [InlineData("pf:X9A2B3C4", false)]
        [InlineData("local:123", false)]
        [InlineData("peer:123", false)]
        [InlineData("steam:", true)]
        [InlineData("Steam:1", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void TokenTrusted_OnlySteamPrefixIsTrue(string token, bool expected)
        {
            Assert.Equal(expected, WorldIdentityRules.TokenTrusted(token));
        }

        [Fact]
        public void DegradedToken_LocalAndPeer_AreUntrusted()
        {
            string local = WorldIdentityRules.DegradedToken(true, "123456789");
            string peer = WorldIdentityRules.DegradedToken(false, "123456789");
            Assert.Equal("local:123456789", local);
            Assert.Equal("peer:123456789", peer);
            Assert.False(WorldIdentityRules.TokenTrusted(local));
            Assert.False(WorldIdentityRules.TokenTrusted(peer));
            Assert.Null(WorldIdentityRules.DegradedToken(true, null));
            Assert.Null(WorldIdentityRules.DegradedToken(false, ""));
            Assert.Null(WorldIdentityRules.DegradedToken(true, "   "));
            Assert.Equal("local:7", WorldIdentityRules.DegradedToken(true, " 7 "));
        }

        [Fact]
        public void ComposeAndSplitProfileKey_RoundTrips()
        {
            string key = WorldIdentityRules.ComposeProfileKey("steam:" + Steam64, "123456789");
            Assert.Equal("steam:" + Steam64 + "#123456789", key);
            string token;
            string playerId;
            Assert.True(WorldIdentityRules.TrySplitProfileKey(key, out token, out playerId));
            Assert.Equal("steam:" + Steam64, token);
            Assert.Equal("123456789", playerId);
            Assert.Null(WorldIdentityRules.ComposeProfileKey("", "1"));
            Assert.Null(WorldIdentityRules.ComposeProfileKey("steam:1", ""));
            Assert.Null(WorldIdentityRules.ComposeProfileKey(null, null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("no-hash")]
        [InlineData("#123")]
        [InlineData("steam:1#")]
        [InlineData("#")]
        public void TrySplitProfileKey_Malformed_ReturnsFalse(string key)
        {
            string token;
            string playerId;
            Assert.False(WorldIdentityRules.TrySplitProfileKey(key, out token, out playerId));
            Assert.Null(token);
            Assert.Null(playerId);
        }

        [Fact]
        public void EvaluateBinding_Matrix()
        {
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Invalid,
                WorldIdentityRules.EvaluateBinding(false, null, null));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Invalid,
                WorldIdentityRules.EvaluateBinding(true, "steam:1", ""));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.FirstBind,
                WorldIdentityRules.EvaluateBinding(false, null, "steam:1"));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.SameToken,
                WorldIdentityRules.EvaluateBinding(true, "steam:1", "steam:1"));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Conflict,
                WorldIdentityRules.EvaluateBinding(true, "steam:1", "steam:2"));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Conflict,
                WorldIdentityRules.EvaluateBinding(true, "", "steam:1"));
        }

        [Fact]
        public void ApplyBinding_FirstBind_ThenSameToken_Refreshes()
        {
            var doc = new WorldBindingsDocument();
            Assert.Equal(WorldIdentityRules.WorldBindDecision.FirstBind,
                WorldIdentityRules.ApplyBinding(doc, "100", "steam:1", true, "A", 10L));
            Assert.Single(doc.Bindings);
            Assert.True(doc.Bindings[0].Trusted);
            Assert.Equal(10L, doc.Bindings[0].FirstSeenUnix);
            Assert.Equal(10L, doc.Bindings[0].LastSeenUnix);
            Assert.Equal(10L, doc.UpdatedUnix);

            Assert.Equal(WorldIdentityRules.WorldBindDecision.SameToken,
                WorldIdentityRules.ApplyBinding(doc, "100", "steam:1", true, "B", 20L));
            Assert.Single(doc.Bindings);
            Assert.Equal("B", doc.Bindings[0].DisplayName);
            Assert.Equal(10L, doc.Bindings[0].FirstSeenUnix);
            Assert.Equal(20L, doc.Bindings[0].LastSeenUnix);
            Assert.Empty(doc.Bindings[0].Conflicts);
        }

        [Fact]
        public void ApplyBinding_Conflict_RecordsHistory_AndDoesNotRebind()
        {
            var doc = new WorldBindingsDocument();
            WorldIdentityRules.ApplyBinding(doc, "100", "steam:1", true, "A", 10L);
            WorldIdentityRules.ApplyBinding(doc, "100", "steam:2", true, "Hacker", 30L);
            WorldBinding b = doc.Find("100");
            Assert.Equal("steam:1", b.Token);
            Assert.Equal("A", b.DisplayName);
            Assert.Single(b.Conflicts);
            Assert.Equal("steam:2", b.Conflicts[0].OtherToken);
            Assert.Equal("rejected", b.Conflicts[0].Action);
            Assert.Equal(30L, b.Conflicts[0].Unix);
        }

        [Fact]
        public void ApplyBinding_SameTokenNewPlayerId_IsAllowedAppend()
        {
            var doc = new WorldBindingsDocument();
            Assert.Equal(WorldIdentityRules.WorldBindDecision.FirstBind,
                WorldIdentityRules.ApplyBinding(doc, "100", "steam:1", true, "A", 10L));
            // 反向情形：token 相同、playerID 未在表内 ⇒ 允许追加绑定（同账号新角色）
            Assert.Equal(WorldIdentityRules.WorldBindDecision.FirstBind,
                WorldIdentityRules.ApplyBinding(doc, "200", "steam:1", true, "A2", 20L));
            Assert.Equal(2, doc.Bindings.Count);
        }

        [Fact]
        public void ApplyBinding_InvalidInputs_AreNoOps()
        {
            var doc = new WorldBindingsDocument();
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Invalid,
                WorldIdentityRules.ApplyBinding(doc, "100", "", true, "A", 10L));
            Assert.Empty(doc.Bindings);
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Invalid,
                WorldIdentityRules.ApplyBinding(null, "100", "steam:1", true, "A", 10L));
            Assert.Equal(WorldIdentityRules.WorldBindDecision.Invalid,
                WorldIdentityRules.ApplyBinding(doc, "", "steam:1", true, "A", 10L));
        }

        [Fact]
        public void TryUnbind_RemovesBinding_AndLeavesUnboundTrace()
        {
            var doc = new WorldBindingsDocument();
            WorldIdentityRules.ApplyBinding(doc, "100", "steam:1", true, "A", 10L);
            Assert.True(WorldIdentityRules.TryUnbind(doc, "100", "host_unbind", 50L));
            Assert.Empty(doc.Bindings);
            Assert.Single(doc.Unbound);
            Assert.Equal("100", doc.Unbound[0].PlayerId);
            Assert.Equal("host_unbind", doc.Unbound[0].Reason);
            Assert.Equal(50L, doc.Unbound[0].Unix);
            Assert.Equal(50L, doc.UpdatedUnix);
            Assert.False(WorldIdentityRules.TryUnbind(doc, "100", "host_unbind", 60L));
            Assert.False(WorldIdentityRules.TryUnbind(null, "100", "x", 1L));
            Assert.False(WorldIdentityRules.TryUnbind(doc, "", "x", 1L));
        }
    }
}
