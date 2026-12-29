using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    // B8（mp-world-store spec §3.5 / P4-b）：3 条新管理命令（dd_worldprofiles/dd_worldunbind/dd_worldpurge）纯规则直测。
    public sealed class WorldAdminManageRulesTests
    {
        private static WorldProfileDocument BuildProfiles()
        {
            var doc = new WorldProfileDocument();
            doc.Profiles.Add(new WorldProfileEntry { Key = "steam:111#100", Token = "steam:111", PlayerId = "100", Trusted = true, UpdatedUnix = 1700 });
            doc.Profiles.Add(new WorldProfileEntry { Key = "steam:111#101", Token = "steam:111", PlayerId = "101", Trusted = true, UpdatedUnix = 1800 });
            doc.Profiles.Add(new WorldProfileEntry { Key = "local:200#200", Token = "local:200", PlayerId = "200", Trusted = false, UpdatedUnix = 1900 });
            return doc;
        }

        private static WorldBindingsDocument BuildBindings()
        {
            var doc = new WorldBindingsDocument();
            var b1 = new WorldBinding { PlayerId = "100", Token = "steam:111", Trusted = true };
            b1.Conflicts.Add(new WorldBindingConflict { Unix = 1, OtherToken = "steam:999", Action = WorldIdentityRules.ConflictActionRejected });
            b1.Conflicts.Add(new WorldBindingConflict { Unix = 2, OtherToken = "steam:998", Action = WorldIdentityRules.ConflictActionRejected });
            doc.Bindings.Add(b1);
            doc.Bindings.Add(new WorldBinding { PlayerId = "200", Token = "local:200", Trusted = false });
            return doc;
        }

        [Fact]
        public void TryParsePurgeTarget_PlayerId_Vs_TokenBatch()
        {
            bool byToken;
            string value;
            Assert.True(WorldAdminManageRules.TryParsePurgeTarget("12345", out byToken, out value));
            Assert.False(byToken);
            Assert.Equal("12345", value);

            Assert.True(WorldAdminManageRules.TryParsePurgeTarget("token:steam:76561198012345678", out byToken, out value));
            Assert.True(byToken);
            Assert.Equal("steam:76561198012345678", value);

            Assert.True(WorldAdminManageRules.TryParsePurgeTarget("  token:local:200  ", out byToken, out value));
            Assert.True(byToken);
            Assert.Equal("local:200", value);

            // token: 后为空 ⇒ false（宿主回显 BatchTokenUsageZh），但 byToken=true 让调用方能分辨
            Assert.False(WorldAdminManageRules.TryParsePurgeTarget("token:", out byToken, out value));
            Assert.True(byToken);
            Assert.Equal("", value);

            Assert.False(WorldAdminManageRules.TryParsePurgeTarget("", out byToken, out value));
            Assert.False(byToken);
            Assert.False(WorldAdminManageRules.TryParsePurgeTarget("   ", out byToken, out value));
            Assert.False(WorldAdminManageRules.TryParsePurgeTarget(null, out byToken, out value));
        }

        [Fact]
        public void IsConfirmToken_RequiresExplicitConfirmWord()
        {
            Assert.True(WorldAdminManageRules.IsConfirmToken("confirm"));
            Assert.True(WorldAdminManageRules.IsConfirmToken("CONFIRM"));
            Assert.True(WorldAdminManageRules.IsConfirmToken("  Confirm "));
            Assert.False(WorldAdminManageRules.IsConfirmToken("yes"));
            Assert.False(WorldAdminManageRules.IsConfirmToken(""));
            Assert.False(WorldAdminManageRules.IsConfirmToken(null));
            Assert.False(WorldAdminManageRules.IsConfirmToken("confirm2"));
        }

        [Fact]
        public void CollectByPlayerId_And_Token_AndBindings_SortedAndExact()
        {
            WorldProfileDocument doc = BuildProfiles();
            WorldBindingsDocument bdoc = BuildBindings();

            List<string> p100 = WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, "100");
            Assert.Single(p100);
            Assert.Equal("steam:111#100", p100[0]);
            Assert.Empty(WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, "999"));
            Assert.Empty(WorldAdminManageRules.CollectProfileKeysByPlayerId(doc, ""));
            Assert.Empty(WorldAdminManageRules.CollectProfileKeysByPlayerId(null, "100"));

            List<string> byToken = WorldAdminManageRules.CollectProfileKeysByToken(doc, "steam:111");
            Assert.Equal(2, byToken.Count);
            Assert.Equal("steam:111#100", byToken[0]);
            Assert.Equal("steam:111#101", byToken[1]);
            Assert.Empty(WorldAdminManageRules.CollectProfileKeysByToken(doc, "steam:11"));

            List<string> bid = WorldAdminManageRules.CollectBindingPlayerIdsByToken(bdoc, "steam:111");
            Assert.Single(bid);
            Assert.Equal("100", bid[0]);

            Assert.Equal(2, WorldAdminManageRules.CountConflicts(bdoc, "100"));
            Assert.Equal(0, WorldAdminManageRules.CountConflicts(bdoc, "200"));
            Assert.Equal(0, WorldAdminManageRules.CountConflicts(bdoc, "999"));
            Assert.Equal(0, WorldAdminManageRules.CountConflicts(null, "100"));
        }

        [Fact]
        public void FormatProfiles_Header_Empty_Line_AndDegradedLabel()
        {
            Assert.Equal("dd: worldprofiles n=2 readonly=False", WorldAdminManageRules.FormatProfilesHeader(2, false));
            Assert.Equal("dd: worldprofiles n=0 readonly=True", WorldAdminManageRules.FormatProfilesHeader(0, true));
            Assert.Equal("dd: wp none", WorldAdminManageRules.FormatProfilesEmpty());

            string trustedLine = WorldAdminManageRules.FormatProfileLine(
                1, "steam:111#100", "****111", true, 10, 2, "1000,5000", "head:2000,torso:3000", 1766000000L, 0, true);
            Assert.Equal("dd: wp #1 key=steam:111#100 token=****111 trusted=True level=10 rings=2 ringYears=1000,5000 boneYears=head:2000,torso:3000 last=1766000000 conflict=0 bind=1", trustedLine);
            Assert.DoesNotContain("无平台归属证明", trustedLine);

            // 退化档（trusted=false）必须显眼标注 UntrustedProfileLabelZh（spec §3.4 第 3 步原文单源）
            string degradedLine = WorldAdminManageRules.FormatProfileLine(
                2, "local:200#200", "****200", false, 1, 0, "", "", 1766000001L, 3, false);
            Assert.Contains("trusted=False", degradedLine);
            Assert.Contains("ringYears=-", degradedLine);
            Assert.Contains("boneYears=-", degradedLine);
            Assert.Contains("conflict=3", degradedLine);
            Assert.Contains("bind=0", degradedLine);
            Assert.Contains("label=" + WorldIdentityRules.UntrustedProfileLabelZh, degradedLine);
            Assert.Equal("该玩家档案无平台归属证明", WorldIdentityRules.UntrustedProfileLabelZh);
        }

        [Fact]
        public void FormatUnbind_And_Purge_Results()
        {
            Assert.Equal("dd: worldunbind player=123 ok=True", WorldAdminManageRules.FormatUnbindResult("123", true));
            Assert.Equal("dd: worldunbind player=123 ok=False", WorldAdminManageRules.FormatUnbindResult("123", false));

            Assert.Equal("dd: worldpurge target=player:123 removedProfiles=1 removedBindings=1",
                WorldAdminManageRules.FormatPurgeResult(false, "123", 1, 1));
            Assert.Equal("dd: worldpurge target=token:*****:111 removedProfiles=2 removedBindings=1",
                WorldAdminManageRules.FormatPurgeResult(true, "steam:111", 2, 1));
            Assert.Equal("dd: worldpurge target=player:123 removedProfiles=0 removedBindings=1",
                WorldAdminManageRules.FormatPurgeResult(false, "123", 0, 1));
        }

        [Fact]
        public void Messages_AreSingleSourcedNonEmpty_AndAuditOpPinned()
        {
            Assert.False(string.IsNullOrEmpty(WorldAdminManageRules.UsageProfilesZh));
            Assert.False(string.IsNullOrEmpty(WorldAdminManageRules.UsageUnbindZh));
            Assert.False(string.IsNullOrEmpty(WorldAdminManageRules.UsagePurgeZh));
            Assert.Contains("confirm", WorldAdminManageRules.ConfirmRequiredZh);
            Assert.Contains("不可逆", WorldAdminManageRules.ConfirmRequiredZh);
            Assert.Contains("confirm", WorldAdminManageRules.UsagePurgeZh);
            Assert.Contains("token:", WorldAdminManageRules.UsagePurgeZh);
            // 2026-12-21 端内测试入口批：dd_worldrebind 用法与二次确认提示（风格同 purge）
            Assert.Contains("dd_worldrebind <fromPlayerID> <toPlayerID> confirm", WorldAdminManageRules.UsageRebindZh);
            Assert.Contains("dd_worldrebind", WorldAdminManageRules.ConfirmRebindRequiredZh);
            Assert.Contains("不可逆", WorldAdminManageRules.ConfirmRebindRequiredZh);
            Assert.Contains("confirm", WorldAdminManageRules.ConfirmRebindRequiredZh);
            Assert.Equal("world_purge", WorldIdentityRules.AuditOpPurge);
            Assert.Equal("dd_worldunbind", WorldAdminManageRules.UnbindReasonDd);
            Assert.Equal("world_purge", WorldAdminManageRules.PurgeReasonDd);
        }

        [Fact]
        public void MaskToken_SingleSource_ShowsOnlyLastFour()
        {
            Assert.Equal("", WorldAdminManageRules.MaskToken(null));
            Assert.Equal("", WorldAdminManageRules.MaskToken(""));
            Assert.Equal("*", WorldAdminManageRules.MaskToken("a"));
            Assert.Equal("****", WorldAdminManageRules.MaskToken("abcd"));
            Assert.Equal("*****:111", WorldAdminManageRules.MaskToken("steam:111"));
            Assert.Equal("********5678", WorldAdminManageRules.MaskToken("980000005678"));
            // FormatPurgeResult 的 token 回显必须走掩码（不露完整 token），playerID 目标原样
            string masked = WorldAdminManageRules.FormatPurgeResult(true, "steam:76561198012345678", 1, 0);
            Assert.Equal("dd: worldpurge target=token:" + new string('*', 19) + "5678 removedProfiles=1 removedBindings=0", masked);
            Assert.DoesNotContain("76561198012345678", masked);
            Assert.Contains("player:76561198012345678", WorldAdminManageRules.FormatPurgeResult(false, "76561198012345678", 1, 0));
        }

        [Fact]
        public void FormatBoneYears_EmptyAndOrdered()
        {
            Assert.Equal("", WorldAdminManageRules.FormatBoneYears(null));
            Assert.Equal("", WorldAdminManageRules.FormatBoneYears(new List<BoneEntry>()));
            Assert.Equal("head:2000,torso:3000", WorldAdminManageRules.FormatBoneYears(new List<BoneEntry>
            {
                new BoneEntry { Slot = "head", Year = 2000 },
                new BoneEntry { Slot = "torso", Year = 3000 }
            }));
            Assert.Equal("head:100", WorldAdminManageRules.FormatBoneYears(new List<BoneEntry>
            {
                new BoneEntry { Slot = "head", Year = 100 },
                new BoneEntry { Slot = "", Year = 999 }
            }));
        }
    }
}
