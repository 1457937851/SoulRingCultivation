using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// S20 / A14 收尾（2026-12-17 尘拍板：「没涉及能让玩家无限丢技能无限蓝影响体验的就本地」）：
    /// D13 的 cfg 三分类里「现为 BindRule/AdminOnly 但属本机显示/调试/性能/弃用」共 13 键，逐个复核消费点后：
    ///   - 11 个纯本机显示/调试/性能/弃用死键 ⇒ 改本地不同步（DouluoDalu.cs 7 键 BindRule→BindLocal；
    ///     SkillGovernanceConfig.cs 4 键 IsAdminOnly true→false）；
    ///   - 2 个真身键（真身持续秒数 / 真身冷却秒数）消费点在 SkillSystem/CoopSyncManager 的真身时长/冷却 =
    ///     战斗与冷却类 ⇒ **不改**（保持 BindRule 跟房主同步；D13 分类表也注明该两键「语义属 A」）。
    /// 本锁钉住：① 11 键本地；② 代表战斗/消耗键仍 BindRule/AdminOnly；③ DouluoDalu.cs Bind 分列计数 140+53=193（F13 后）。
    /// 说明（预留口子）：若将来尘拍板把真身两键也改为本地，须按新口径同步本锁（并把它们移入本地清单）。
    /// </summary>
    public sealed class ConfigSyncLocalKeysLockTests
    {
        private static readonly string[] DouluoLocalKeyFragments =
        {
            "CfgRingLabels = BindLocal(\"魂环\", \"头顶年份标签\", true,",
            "CfgHudScale = BindLocal(\"魂环\", \"血条缩放\", 1.15f,",
            "CfgHudBarWidth = BindLocal(\"魂环\", \"血条加宽\", 1.6f,",
            "CfgHudNameLift = BindLocal(\"魂环\", \"名字上移像素\", 14f,",
            "CfgHudIconLift = BindLocal(\"魂环\", \"图标上移像素\", 40f,",
            "CfgHudForceShow = BindLocal(\"调试\", \"强制显示血条\", false,",
            "CfgFootPlatformVfx = BindLocal(\"魂技\", \"脚下平台小环\", true,",
        };

        private static readonly (string Section, string Key)[] DouluoLocalKeys =
        {
            ("魂环", "头顶年份标签"),
            ("魂环", "血条缩放"),
            ("魂环", "血条加宽"),
            ("魂环", "名字上移像素"),
            ("魂环", "图标上移像素"),
            ("调试", "强制显示血条"),
            ("魂技", "脚下平台小环"),
        };

        private static readonly (string Section, string Key)[] GovernanceLocalKeys =
        {
            ("治理-性能预算", "预算阈值"),
            ("治理-性能预算", "VFX节流秒"),
            ("治理-成长预算", "基础额度"),
            ("治理-成长预算", "额度闸开关"),
        };

        private static readonly (string Section, string Key)[] DouluoCombatKeysStayRule =
        {
            ("武魂", "真身持续秒数"),
            ("武魂", "真身冷却秒数"),
            ("魂环", "精英怪概率"),
            ("武魂武器", "火球杖施法魂耗"),
        };

        [Fact]
        public void DouluoDalu_SevenLocalDisplayDebugKeys_AreBindLocal_NotBindRule()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            foreach (string fragment in DouluoLocalKeyFragments)
            {
                Assert.Contains(fragment, code);
            }
            foreach (var (section, key) in DouluoLocalKeys)
            {
                string needle = "\"" + section + "\", \"" + key + "\"";
                Assert.Equal(0, CountOf(code, "BindRule(" + needle));
                Assert.Equal(1, CountOf(code, "BindLocal(" + needle));
            }
        }

        [Fact]
        public void Governance_FourLocalOrDeprecatedKeys_AreNotAdminOnly()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "SkillGovernanceConfig.cs"));
            foreach (var (section, key) in GovernanceLocalKeys)
            {
                string block = BindBlock(code, section, key);
                Assert.Contains("IsAdminOnly = false", block);
                Assert.DoesNotContain("IsAdminOnly = true", block);
            }
            // 同节其它仍参与玩法结算/治理判据的键不得被误改成本地（例：每玩家实体合计 = 施放预算门，仍 AdminOnly）
            string adminBlock = BindBlock(code, "治理-性能预算", "每玩家实体合计");
            Assert.Contains("IsAdminOnly = true", adminBlock);
            Assert.DoesNotContain("IsAdminOnly = false", adminBlock);
        }

        [Fact]
        public void CombatAndCostKeys_StayBindRule_NotLocal()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            foreach (var (section, key) in DouluoCombatKeysStayRule)
            {
                string needle = "\"" + section + "\", \"" + key + "\"";
                Assert.Equal(1, CountOf(code, "BindRule(" + needle));
                Assert.Equal(0, CountOf(code, "BindLocal(" + needle));
            }
        }

        [Fact]
        public void DouluoDalu_BindSplitCounts_147Rule_54Local_201()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            int rule = Regex.Matches(code, @"(?<![\w.])BindRule\s*\(").Count;
            int local = Regex.Matches(code, @"(?<![\w.])BindLocal\s*\(").Count;
            // 2026-12-17 S20/A14：7 个本机显示/调试键 BindRule→BindLocal ⇒ 147+44 → 140+51（总 191）。
            // 2026-12-17 旋转法阵 Slice 4a：+1 BindLocal（[范围可视化] 领域法阵粒子，每人自选默认开）
            // ⇒ 140+52 = 192（展开 204 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            // 2026-12-17 F13 伤害数字分色：+1 BindLocal（[战斗界面] 伤害数字分色，每人自选默认开）
            // ⇒ 140+53 = 193（展开 205 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            // 2026-12-18 小地图年份显示：+1 BindLocal（[战斗界面] 小地图年份显示，纯本机视觉默认开，默认值取 BiomeYearHudRules.DefaultEnabled）
            // ⇒ 140+54 = 194（展开 206 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            // 2026-12-19 前期升级经验折扣：+2 BindRule（[成长] 前期等级阈值 / 前期经验倍率，房主规则锁）
            // ⇒ 142+54 = 196（展开 208 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            // 2026-12-20 采集也给斗罗等级经验：+4 BindRule（[成长] 砍树经验 / 采石经验 / 矿脉经验 / 采摘经验，房主规则锁，默认值取 Core 单源 GatheringXpRules）
            // ⇒ 146+54 = 200（展开 212 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            // W13 裤腿体力模板：+1 BindRule（[武魂成长] 比例·甲·裤腿，房主规则锁，默认值取 SoulGrowthRules.DefaultRatiosFor(WeaponArmorLegs)）
            // ⇒ 147+54 = 201（展开 213 由 ConfigLocalizationRulesTests 的同数断言盯住）。
            //   ⚠ 按预留口子同步的预期增长，不是为过关放宽。
            Assert.Equal(147, rule);
            Assert.Equal(54, local);
            Assert.Equal(201, rule + local);
        }

        [Fact]
        public void DouluoDalu_DamageNumberColorKey_IsBindLocal_Literal()
        {
            // F13：伤害数字分色是纯本机视觉（不广播不落 ZDO、不改结算）⇒ 必须是 BindLocal 且节/键写字面量。
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string needle = "\"战斗界面\", \"伤害数字分色\"";
            Assert.Equal(0, CountOf(code, "BindRule(" + needle));
            Assert.Equal(1, CountOf(code, "BindLocal(" + needle));
        }

        [Fact]
        public void DouluoDalu_BiomeYearHudKey_IsBindLocal_Literal()
        {
            // 小地图年份显示是纯本机视觉开关（不广播、不进房主同步通道；BindRule 会被 Jotunn 当作 IsAdminOnly 同步键）
            // ⇒ 必须是 BindLocal 且节/键写字面量；默认值取 Core 单源（禁写字面量 true）。
            string code = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            string needle = "\"战斗界面\", \"小地图年份显示\"";
            Assert.Equal(0, CountOf(code, "BindRule(" + needle));
            Assert.Equal(1, CountOf(code, "BindLocal(" + needle));
            Assert.Equal(1, CountOf(code, "BindLocal(\"战斗界面\", \"小地图年份显示\", BiomeYearHudRules.DefaultEnabled,"));
        }

        [Fact]
        public void GovernanceConfig_AdminOnlySplitCounts_24True_5False()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "SkillGovernanceConfig.cs"));
            // 28 true + 1 false（联机.被传送同意）→ 4 个本机/弃用键改本地后 24 true + 5 false。
            Assert.Equal(24, CountOf(code, "IsAdminOnly = true"));
            Assert.Equal(5, CountOf(code, "IsAdminOnly = false"));
        }

        private static string BindBlock(string code, string section, string key)
        {
            string needle = "\"" + section + "\", \"" + key + "\"";
            int at = code.IndexOf(needle, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到绑定：" + needle);
            int end = code.IndexOf(';', at);
            Assert.True(end > at, "绑定块未正常结束：" + needle);
            return code.Substring(at, end - at + 1);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
