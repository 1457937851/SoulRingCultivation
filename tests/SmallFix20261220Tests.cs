using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 小修批（2026-12-20）：F-25 弓弩回显与扣费同源 / F-26 schemacheck 文案 / F-26 worldpurge 回显掩码。
    public sealed class SmallFix20261220Tests
    {
        [Fact]
        public void F25_ShotRate_And_WeaponInfo_UseSameSourceCostHelper()
        {
            string console = Strip(ReadSource("src", "ConsoleCommands.cs"));
            string shot = SourceLockKit.ExtractMethodBody(console,
                "private static void DdShotRate(Terminal.ConsoleEventArgs args)");
            string weapon = SourceLockKit.ExtractMethodBody(console,
                "private static void DdWeaponInfo(Terminal.ConsoleEventArgs args)");
            Assert.Contains("PerShotSpiritCost(s)", shot);
            Assert.Contains("PerShotSpiritCost(s)", weapon);
            Assert.DoesNotContain("CfgBowSpiritCost", shot);
            Assert.DoesNotContain("CfgBowSpiritCost", weapon);
            Assert.DoesNotContain("CfgCrossbowSpiritCost", shot);
            Assert.DoesNotContain("CfgCrossbowSpiritCost", weapon);

            Assert.Equal(1, CountOf(console, "private static float PerShotSpiritCost("));
            string helper = SourceLockKit.ExtractMethodBody(console,
                "private static float PerShotSpiritCost(SoulState soul)");
            Assert.Contains("soul != null && soul.SoulId == \"W08\"", helper);
            Assert.Contains("DouluoPlugin.CfgCrossbowSpiritCost != null", helper);
            Assert.Contains("WeaponSpiritCostRules.DefaultCrossbowCost", helper);
            Assert.Contains("DouluoPlugin.CfgBowSpiritCost != null", helper);
            Assert.Contains("WeaponSpiritCostRules.DefaultBowCost", helper);

            // 实际扣费侧（SkillSystem PatchBowSpirit）仍同口径：W08 读弩键 + null 回退默认
            string ss = Strip(ReadSource("src", "SkillSystem.cs"));
            Assert.Contains("soul.SoulId == \"W08\"", ss);
            Assert.Contains("DouluoPlugin.CfgCrossbowSpiritCost != null", ss);
            Assert.Contains("WeaponSpiritCostRules.DefaultCrossbowCost", ss);
        }

        [Fact]
        public void F26_SchemaCheckDescription_UpdatedToWorldProfileSemantics()
        {
            string console = Strip(ReadSource("src", "ConsoleCommands.cs"));
            Assert.DoesNotContain("只读内存校验 v1 存档契约、旧档重置与高版本只读弹窗保护", console);
            Assert.Contains("只读校验世界档案 live 状态并自检 purge/initProfile/corruptReadOnly", console);
        }

        [Fact]
        public void F26_WorldPurge_MasksTokenInReply_AndMaskSingleSourcedInCore()
        {
            string core = Strip(ReadSource("src", "Core", "WorldAdminManageRules.cs"));
            string purge = SourceLockKit.ExtractMethodBody(core,
                "public static string FormatPurgeResult(bool byToken, string value, int removedProfiles, int removedBindings)");
            Assert.Contains("TokenSelectorPrefix + MaskToken(value)", purge);
            Assert.DoesNotContain("TokenSelectorPrefix + (value", purge);

            Assert.Equal(1, CountOf(core, "public static string MaskToken(string token)"));
            string mask = SourceLockKit.ExtractMethodBody(core, "public static string MaskToken(string token)");
            Assert.Contains("if (string.IsNullOrEmpty(token)) return \"\";", mask);
            Assert.Contains("if (token.Length <= 4) return new string('*', token.Length);", mask);
            Assert.Contains("return new string('*', token.Length - 4) + token.Substring(token.Length - 4);", mask);

            // 宿主只转发 Core 单源（不保留第二份掩码实现）
            string host = Strip(ReadSource("src", "WorldIdentityHost.cs"));
            string hostMask = SourceLockKit.ExtractMethodBody(host, "public static string MaskToken(string token)");
            Assert.Contains("return WorldAdminManageRules.MaskToken(token);", hostMask);
            Assert.DoesNotContain("new string('*'", hostMask);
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
