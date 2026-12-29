using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 小修批（2026-12-20）F-17：W16 天工锤 / W17 丰饶耙 / W22 灵肴鼎「武魂留包即可施放全部类型魂技」。
    //   · 判据单源 = SkillCastCapabilityRules.BagCastExemptSoulIds / IsBagCastExempt；
    //   · 施放门 = ShouldDenyUnarmedCast 七参重载（宿主 CastSkill 调，传 soul.SoulId）；
    //   · HUD 灰锁 = HudLockRules.ShouldLockForUnarmed 八参重载（宿主 HudSlotInputBuilder 调，传 soul.SoulId）；
    //   · 不放宽「背包有没有件」：无件仍由激活门 SoulActivationRules（InventoryUtility 档）拒。
    public sealed class BagCastExemptTests
    {
        private static readonly string[] ExemptIds = { "W16", "W17", "W22" };
        private static readonly string[] NonExemptIds =
        {
            "W01", "W06", "W07", "W08", "W10", "W11", "W15", "W18", "W19", "W21"
        };

        [Fact]
        public void Whitelist_IsExactlyW16W17W22_InOrder_AndCaseSensitive()
        {
            Assert.Equal(3, SkillCastCapabilityRules.BagCastExemptCount);
            Assert.Equal(3, SkillCastCapabilityRules.BagCastExemptSoulIds.Count);
            Assert.Equal("W16", SkillCastCapabilityRules.BagCastExemptSoulIds[0]);
            Assert.Equal("W17", SkillCastCapabilityRules.BagCastExemptSoulIds[1]);
            Assert.Equal("W22", SkillCastCapabilityRules.BagCastExemptSoulIds[2]);
            foreach (string id in ExemptIds)
            {
                Assert.True(SkillCastCapabilityRules.IsBagCastExempt(id));
            }
            foreach (string id in new[] { "W01", "W07", "W15", "W18", "W21", "W23", "w16", "W16_A01a", "W22_A01a", "", null })
            {
                Assert.False(SkillCastCapabilityRules.IsBagCastExempt(id));
            }
        }

        [Fact]
        public void CastGate_ExemptSouls_BagOnlyAllowed_OtherSoulsUnaffected()
        {
            // 六参布尔全枚举（64 组）：豁免三只恒 false（不因没手持被拒）；
            // 非豁免武魂逐位等于旧六参判定（其它武魂不受影响，不是放宽整个门）。
            for (int mask = 0; mask < 64; mask++)
            {
                bool isWeaponSoul = (mask & 32) != 0;
                bool hasSoulbound = (mask & 16) != 0;
                bool holding = (mask & 8) != 0;
                bool blocks = (mask & 4) != 0;
                bool isShieldSoul = (mask & 2) != 0;
                bool equipped = (mask & 1) != 0;
                foreach (string id in ExemptIds)
                {
                    Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                        isWeaponSoul, hasSoulbound, holding, blocks, isShieldSoul, equipped, id));
                }
                foreach (string id in NonExemptIds)
                {
                    Assert.Equal(
                        SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                            isWeaponSoul, hasSoulbound, holding, blocks, isShieldSoul, equipped),
                        SkillCastCapabilityRules.ShouldDenyUnarmedCast(
                            isWeaponSoul, hasSoulbound, holding, blocks, isShieldSoul, equipped, id));
                }
            }

            // 具名正反例：三只豁免 = 有件 + 没手持 + 伤害/赋能位 ⇒ 放行；其它武魂同条件照旧拒。
            foreach (string id in ExemptIds)
            {
                Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, false, false, id));
                Assert.False(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, true, false, id));
            }
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, false, false, "W01"));
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, false, false, "W18"));
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, false, false, null));
            Assert.True(SkillCastCapabilityRules.ShouldDenyUnarmedCast(true, true, false, true, false, false, ""));
        }

        [Fact]
        public void HudLock_ExemptSouls_NotGray_OtherSoulsUnaffected()
        {
            for (int mask = 0; mask < 64; mask++)
            {
                bool isWeaponSoul = (mask & 32) != 0;
                bool hasSoulbound = (mask & 16) != 0;
                bool holding = (mask & 8) != 0;
                bool blocks = (mask & 4) != 0;
                bool isShieldSoul = (mask & 2) != 0;
                bool equipped = (mask & 1) != 0;
                foreach (string id in ExemptIds)
                {
                    Assert.False(HudLockRules.ShouldLockForUnarmed(
                        isWeaponSoul, hasSoulbound, holding, blocks, false, isShieldSoul, equipped, id));
                }
                foreach (string id in NonExemptIds)
                {
                    Assert.Equal(
                        HudLockRules.ShouldLockForUnarmed(
                            isWeaponSoul, hasSoulbound, holding, blocks, false, isShieldSoul, equipped),
                        HudLockRules.ShouldLockForUnarmed(
                            isWeaponSoul, hasSoulbound, holding, blocks, false, isShieldSoul, equipped, id));
                }
            }

            foreach (string id in ExemptIds)
            {
                Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, true, false, false, false, id));
                Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, true, true, false, false, id));
            }
            Assert.True(HudLockRules.ShouldLockForUnarmed(true, true, false, true, false, false, false, "W01"));
            Assert.False(HudLockRules.ShouldLockForUnarmed(true, true, false, true, true, false, false, "W01"));
        }

        [Fact]
        public void ActivationGate_StillRequiresSoulboundInBag_AndAllowsBagOnlyForExempt()
        {
            foreach (string id in ExemptIds)
            {
                var bagOnly = new SoulActivationInput
                {
                    IsAwakened = true, SoulId = id, SoulCategory = "weapon",
                    HasSoulboundInInventory = true, IsHoldingSoulboundWeapon = false
                };
                SoulActivationResult ok = SoulActivationRules.Evaluate(bagOnly);
                Assert.True(ok.Allowed, id + " 留包应允许激活");
                Assert.Equal(SoulActivationClass.InventoryUtility, ok.Class);

                // 没有件（只拿着别的东西）⇒ 激活门照拒：背包有件这条没有被放宽
                var noItem = new SoulActivationInput
                {
                    IsAwakened = true, SoulId = id, SoulCategory = "weapon",
                    HasSoulboundInInventory = false, IsHoldingSoulboundWeapon = true
                };
                SoulActivationResult denied = SoulActivationRules.Evaluate(noItem);
                Assert.False(denied.Allowed, id + " 无件必须仍被激活门拒");
                Assert.Equal(SoulActivationRules.ReasonNeedSoul, denied.DenyReasonKey);
            }
        }

        [Fact]
        public void SourceLock_SingleWhitelist_WiredIntoBothCastGateAndHud()
        {
            string rules = Strip(ReadSource("src", "Core", "SkillCastCapabilityRules.cs"));
            Assert.Contains("private static readonly string[] s_bagCastExemptSoulIds = { \"W16\", \"W17\", \"W22\" };", rules);
            Assert.Equal(1, CountOf(rules, "s_bagCastExemptSoulIds ="));
            Assert.Equal(1, CountOf(rules, "public static bool IsBagCastExempt("));
            string overload7 = SourceLockKit.ExtractMethodBody(rules,
                "bool isWeaponSoul,\n            bool hasSoulboundInInventory,\n            bool holdingSoulboundHand,\n            bool blocksWhenUnarmed,\n            bool isShieldSoul,\n            bool equippedSoulboundShield,\n            string soulId)");
            Assert.Contains("if (IsBagCastExempt(soulId)) return false;", overload7);
            Assert.Contains("ShouldDenyUnarmedCast(", overload7);

            string hud = Strip(ReadSource("src", "Core", "HudLockRules.cs"));
            Assert.DoesNotContain("IsBagCastExempt", hud);
            string hud8 = SourceLockKit.ExtractMethodBody(hud,
                "bool isWeaponSoul,\n            bool hasSoulboundInInventory,\n            bool holdingSoulboundHand,\n            bool blocksWhenUnarmed,\n            bool toggleActive,\n            bool isShieldSoul,\n            bool equippedSoulboundShield,\n            string soulId)");
            Assert.Contains("ShouldDenyUnarmedCast(", hud8);
            Assert.Contains("isShieldSoul, equippedSoulboundShield, soulId", hud8);

            string ss = Strip(ReadSource("src", "SkillSystem.cs"));
            string cast = SourceLockKit.ExtractMethodBody(ss,
                "public static bool CastSkill(SoulState soul, Player player, LearnedSkill skill)");
            int gateAt = cast.IndexOf("SkillCastCapabilityRules.ShouldDenyUnarmedCast(", StringComparison.Ordinal);
            Assert.True(gateAt >= 0, "CastSkill 缺少技能粒度施法门");
            string gateCall = cast.Substring(gateAt, Math.Min(700, cast.Length - gateAt));
            Assert.Contains("soul.SoulId", gateCall);
            Assert.Contains("isShieldSoul && IsEquippedSoulboundShield(player),", gateCall);

            string builder = Strip(ReadSource("src", "HudSlotInputBuilder.cs"));
            string helper = SourceLockKit.ExtractMethodBody(builder,
                "private static bool LockedForUnarmedHand(SoulState soul, LearnedSkill found)");
            Assert.Contains("HudLockRules.ShouldLockForUnarmed(", helper);
            Assert.Contains("soul.SoulId", helper);
            Assert.DoesNotContain("IsBagCastExempt", helper);
        }

        private static string Strip(string text)
        {
            return SourceLockKit.StripComments(text);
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

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                if (count > 10000) return count;
                at += needle.Length;
            }
        }
    }
}
