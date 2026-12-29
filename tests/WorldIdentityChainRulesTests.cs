using Xunit;

namespace DouluoDalu.Tests
{
    // B3（mp-world-store spec §3.4 退化链 5 步 + §3.2 前缀陷阱）：ResolveIdentityToken 纯判据离线穷举。
    // 宿主 src/WorldIdentityHost.cs 只负责把原版取值（ZNet/peer/UserInfo）喂进本函数，判据本体在 Core。
    public sealed class WorldIdentityChainRulesTests
    {
        private const string Steam64 = "76561198012345678";
        private const string Pid = "123456789";

        [Fact]
        public void Step1_ZNetNotReady_IsUnresolved_NoProfileNoWrite()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(false, "steamworks", true, false, Steam64, Steam64, Pid);
            Assert.False(r.Resolved);
            Assert.Null(r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.Unresolved, r.Kind);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void PlayerIdMissing_IsUnresolved_EvenOnSteam(string pid)
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, Steam64, pid);
            Assert.False(r.Resolved);
            Assert.Null(r.Token);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.Unresolved, r.Kind);
        }

        [Fact]
        public void Step2_SteamworksLocal_BareUserId_IsTrustedSteamToken()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, Steam64, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("steam:" + Steam64, r.Token);
            Assert.True(r.Trusted);
            Assert.Equal(Pid, r.PlayerId);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.SteamTrusted, r.Kind);
        }

        [Fact]
        public void Step2_SteamworksPeer_ZSteamSocketHostName_IsTrustedSteamToken()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, true, Steam64, null, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("steam:" + Steam64, r.Token);
            Assert.True(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.SteamTrusted, r.Kind);
        }

        [Fact]
        public void PrefixTrap_HostWithVPrefixedUserId_EqualsPeerBareSocketName()
        {
            // ★spec §3.2（已订正）：PlatformUserID.ToString() 实际给 "Steam_"+SteamID64（平台前缀 "Steam_"），
            // socket GetHostName() 给裸串；NormalizeToken 剥可选单字符前缀是防御性口径（本用例钉单字符前缀收敛）；
            // 两条路必须收敛到同一个 steam: 令牌，否则房主自己的档案在以客机身份进同一世界时认不出来（档案分裂）。
            var host = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, "V" + Steam64, Pid);
            var peer = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, true, Steam64, null, Pid);
            Assert.Equal(peer.Token, host.Token);
            Assert.Equal("steam:" + Steam64, host.Token);
            Assert.Equal(WorldIdentityRules.ComposeProfileKey(peer.Token, Pid),
                         WorldIdentityRules.ComposeProfileKey(host.Token, Pid));
        }

        [Fact]
        public void Step2_SteamworksPeer_NotSteamSocket_DoesNotTrustHostName()
        {
            // 客机只有 ZSteamSocket 的 GetHostName 才是传输层给出（客户端改不了）；别的 socket 一律不信。
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, false, Steam64, null, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("peer:" + Pid, r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.DegradedPeer, r.Kind);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-steamid")]
        [InlineData("7656119801234567x")]
        public void Step3_SteamworksLocal_BadUserId_FallsToDegradedLocal(string raw)
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, raw, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("local:" + Pid, r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.DegradedLocal, r.Kind);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("76561abc")]
        public void Step3_SteamworksPeer_BadHostName_FallsToDegradedPeer(string raw)
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, true, raw, null, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("peer:" + Pid, r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.DegradedPeer, r.Kind);
        }

        [Fact]
        public void Step4_PlayFabPeer_KeepsRawPrefix_AndIsNeverTrusted()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "playfab", false, false, "V9F2A1B", null, Pid);
            Assert.True(r.Resolved);
            Assert.Equal("pf:V9F2A1B", r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.PlayFabUntrusted, r.Kind);
        }

        [Fact]
        public void Step4_PlayFabLocal_UsesPlatformUserId_AsUntrustedPf()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "playfab", true, false, null, "PF_LOCAL_1", Pid);
            Assert.Equal("pf:PF_LOCAL_1", r.Token);
            Assert.False(r.Trusted);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.PlayFabUntrusted, r.Kind);
        }

        [Fact]
        public void Step4_PlayFab_NoId_FallsToDegraded()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "playfab", false, false, "", null, Pid);
            Assert.Equal("peer:" + Pid, r.Token);
            Assert.Equal(WorldIdentityRules.WorldIdentityTokenKind.DegradedPeer, r.Kind);
        }

        [Fact]
        public void CrossBackend_NamespacesDoNotMix()
        {
            var steam = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, true, Steam64, null, Pid);
            var pf = WorldIdentityRules.ResolveIdentityToken(true, "playfab", false, false, Steam64, null, Pid);
            Assert.NotEqual(steam.Token, pf.Token);
            Assert.NotEqual(WorldIdentityRules.ComposeProfileKey(steam.Token, Pid),
                            WorldIdentityRules.ComposeProfileKey(pf.Token, Pid));
        }

        [Theory]
        [InlineData("eos")]
        [InlineData("customsocket")]
        [InlineData("none")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("Steamworks")]
        public void UnknownOrOtherBackend_FallsToDegraded(string backend)
        {
            var local = WorldIdentityRules.ResolveIdentityToken(true, backend, true, false, null, Steam64, Pid);
            Assert.Equal("local:" + Pid, local.Token);
            Assert.False(local.Trusted);
            var peer = WorldIdentityRules.ResolveIdentityToken(true, backend, false, true, Steam64, null, Pid);
            Assert.Equal("peer:" + Pid, peer.Token);
            Assert.False(peer.Trusted);
        }

        [Fact]
        public void Step5_PerPlayerGranularity_LocalAndPeerJudgedSeparately()
        {
            // 同一后端同一帧：本机取不到 Steam 身份（退化 local:）而客机是可信 steam: —— 各自判可用性。
            var local = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, null, "1001");
            var peer = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", false, true, Steam64, null, "2002");
            Assert.Equal("local:1001", local.Token);
            Assert.False(local.Trusted);
            Assert.Equal("steam:" + Steam64, peer.Token);
            Assert.True(peer.Trusted);
        }

        [Fact]
        public void PlayerIdIsTrimmed()
        {
            var r = WorldIdentityRules.ResolveIdentityToken(true, "steamworks", true, false, null, Steam64, " 42 ");
            Assert.Equal("42", r.PlayerId);
            Assert.Equal(WorldIdentityRules.ComposeProfileKey("steam:" + Steam64, "42"),
                         WorldIdentityRules.ComposeProfileKey(r.Token, r.PlayerId));
        }

        [Fact]
        public void AuditOps_AndHints_ArePinnedLiterals()
        {
            Assert.Equal("world_bind_first", WorldIdentityRules.AuditOpBindFirst);
            Assert.Equal("world_bind_conflict", WorldIdentityRules.AuditOpBindConflict);
            Assert.Equal("world_profile_create", WorldIdentityRules.AuditOpProfileCreate);
            Assert.Equal("world_unbind", WorldIdentityRules.AuditOpUnbind);
            Assert.Equal("该玩家档案无平台归属证明", WorldIdentityRules.UntrustedProfileLabelZh);
            Assert.Contains("当前会话无法取得 Steam 归属证明（离线/跨平台后端）", WorldIdentityRules.DegradedHintZh);
        }
    }
}
