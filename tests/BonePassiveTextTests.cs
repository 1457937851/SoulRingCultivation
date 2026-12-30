using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 魂骨派生被动 / 同源套装的 UI 文案锁（2026-12-30 第二批，样图真源 .scratch/mp-bone-passive-ui/）。
    /// 纯 Core（BonePassiveText），零 Unity；写 L.UseEnglish ⇒ 挂 StaticRuntimeState 集合用完还原。
    /// 字形口径：勾号用 ✓（U+2713，仓内既有习惯）；✗（U+2717）由 D20 字形锁禁。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class BonePassiveTextTests : IDisposable
    {
        private readonly bool _origEnglish;

        public BonePassiveTextTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static PassiveSkillRowV2 Row(string skillId, string wuhunId, string effects,
            PassiveMode mode = PassiveMode.Permanent, string scopeTag = "")
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(effects))
            {
                foreach (string kv in effects.Split(';'))
                {
                    int eq = kv.IndexOf('=');
                    if (eq > 0) dict[kv.Substring(0, eq).Trim()] = kv.Substring(eq + 1).Trim();
                }
            }
            return new PassiveSkillRowV2
            {
                SkillId = skillId,
                WuhunId = wuhunId,
                Slot = 1,
                NameBase = skillId,
                Mode = mode,
                Trigger = PassiveTrigger.None,
                ScopeTag = scopeTag,
                Effects = SkillParamMap.FromDictionary(dict, effects ?? "")
            };
        }

        private static BoneEntry Bone(string slot, int year, string source = "", string passive = "")
        {
            return new BoneEntry { Slot = slot, Year = year, Affix = "", Source = source, Passive = passive };
        }

        private static PassiveContext Ctx()
        {
            return new PassiveContext { SoulId = "B01", ValueScale = 1f };
        }

        [Fact]
        public void SourceDisplayName_UsesLocalizedName_ElseStripsDollar()
        {
            Assert.Equal("", BonePassiveText.SourceDisplayName(null, t => t));
            Assert.Equal("", BonePassiveText.SourceDisplayName("   ", t => t));
            Assert.Equal("\u7070\u70EC\u602A", BonePassiveText.SourceDisplayName("$enemy_greyling", t => "\u7070\u70EC\u602A"));
            // 拿不到本地化名（null / 原样回 token / 空 / 仍带 $）⇒ 去掉 $ 的 token
            Assert.Equal("enemy_greyling", BonePassiveText.SourceDisplayName("$enemy_greyling", null));
            Assert.Equal("enemy_greyling", BonePassiveText.SourceDisplayName("$enemy_greyling", t => t));
            Assert.Equal("enemy_greyling", BonePassiveText.SourceDisplayName("$enemy_greyling", t => ""));
            Assert.Equal("enemy_greyling", BonePassiveText.SourceDisplayName("$enemy_greyling", t => "$enemy_greyling"));
            Assert.Equal("plain", BonePassiveText.SourceDisplayName("plain", t => t));
        }

        [Fact]
        public void SourceDisplayName_LocalizeThrows_ReportsThroughWarningSink()
        {
            // Gate b：catch 内必须记日志（Core 零 BepInEx 依赖 ⇒ WarningSink 回调范式，同 Affix.WarningSink）
            var logged = new List<string>();
            Action<string> prev = BonePassiveText.WarningSink;
            try
            {
                BonePassiveText.WarningSink = delegate (string message) { logged.Add(message); };
                Assert.Equal("enemy_greyling", BonePassiveText.SourceDisplayName("$enemy_greyling",
                    t => { throw new InvalidOperationException("boom"); }));
                Assert.Single(logged);
                Assert.Contains("boom", logged[0]);
            }
            finally
            {
                BonePassiveText.WarningSink = prev;
            }
        }

        [Fact]
        public void BandAndTooltip_ThreePlusThree_NormalState()
        {
            var poolA = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=5"),
                Row("A_P02", "A", "damage_pct=6"),
            }, "A");
            var poolB = BonePassiveRules.EligiblePool(new[]
            {
                Row("B_P01", "B", "crit_chance_pct=5"),
                Row("B_P02", "B", "armor_pct=6"),
            }, "B");
            var all = new List<PassiveSkillRowV2>(poolA);
            all.AddRange(poolB);
            var bones = new List<BoneEntry>
            {
                Bone("head", 1000, "$enemy_a"), Bone("torso", 2000, "$enemy_a"), Bone("armL", 3000, "$enemy_a"),
                Bone("armR", 4000, "$enemy_b"), Bone("legL", 5000, "$enemy_b"), Bone("legR", 6000, "$enemy_b"),
            };
            var groups = BonePassiveRules.EvaluateSameSource(bones, all,
                t => t == "$enemy_a" ? poolA : (t == "$enemy_b" ? poolB : null));
            var ctx = Ctx();
            Func<string, string> nameOf = t => t == "$enemy_a" ? "\u7070\u70EC\u602A" : (t == "$enemy_b" ? "\u51B0\u971C\u5DE8\u9B54" : t);

            Assert.Equal("\u540C\u6E90 2 \u7EC4", BonePassiveText.BandHeader(groups));
            Assert.Equal("", BonePassiveText.BandBadge(groups));
            string picks = BonePassiveText.BandPicks(groups, nameOf, ctx);
            Assert.Contains(BonePassiveText.Check + " \u7070\u70EC\u602A 3/3 \u2192 ", picks);
            Assert.Contains(BonePassiveText.Check + " \u51B0\u971C\u5DE8\u9B54 3/3 \u2192 ", picks);
            Assert.DoesNotContain(BonePassiveText.CheckDouble, picks);

            // tooltip：未成形 2/3 → 3/3 已触发
            BoneSynergyTooltipKind kind;
            Assert.Equal("\u540C\u6E90 3 \u4EF6\u5957\uFF1A2/3\uFF08\u8FD8\u5DEE 1 \u5757\uFF09",
                BonePassiveText.TooltipSynergy("$enemy_a", 2, groups, ctx, out kind));
            Assert.Equal(BoneSynergyTooltipKind.Progress, kind);
            string active = BonePassiveText.TooltipSynergy("$enemy_a", 3, groups, ctx, out kind);
            Assert.StartsWith("\u540C\u6E90 3 \u4EF6\u5957 3/3 \u2713 \u2192 ", active);
            Assert.Contains("A_P", active);
            Assert.Equal(BoneSynergyTooltipKind.Active, kind);
            // 不在装备里的 token ⇒ 无同源行
            Assert.Equal("", BonePassiveText.TooltipSynergy("$enemy_x", 3, groups, ctx, out kind));
            Assert.Equal(BoneSynergyTooltipKind.None, kind);
            Assert.Equal("", BonePassiveText.TooltipSynergy("", 3, groups, ctx, out kind));
        }

        [Fact]
        public void BandAndTooltip_SixSame_EnhancedState()
        {
            var pool = BonePassiveRules.EligiblePool(new[]
            {
                Row("A_P01", "A", "hp_max_pct=10"),
                Row("A_P02", "A", "damage_pct=10"),
                Row("A_P03", "A", "armor_pct=10"),
            }, "A");
            string token = "$enemy_a";
            var bones = new List<BoneEntry>
            {
                Bone("head", 10, token), Bone("torso", 10, token), Bone("armL", 10, token),
                Bone("armR", 10, token), Bone("legL", 10, token), Bone("legR", 10, token),
            };
            var groups = BonePassiveRules.EvaluateSameSource(bones, pool, t => pool);
            var ctx = Ctx();
            Func<string, string> nameOf = t => "\u7070\u70EC\u602A";

            Assert.Equal("\u540C\u6E90 6/3\uFF08\u8D85\u989D\uFF09\u2192 2 \u6761 \u00B7 \u5F3A\u5316 \u00D71.5", BonePassiveText.BandHeader(groups));
            Assert.Equal("\u5F3A\u5316 \u00D71.5", BonePassiveText.BandBadge(groups));
            string picks = BonePassiveText.BandPicks(groups, nameOf, ctx);
            // 两条都是 ✓✓ 前缀（强化态），且数值已 ×1.5（10 × 1.5 = 15.0）
            int doubleCount = (picks.Length - picks.Replace(BonePassiveText.CheckDouble, "").Length) / BonePassiveText.CheckDouble.Length;
            Assert.Equal(2, doubleCount);
            Assert.DoesNotContain(BonePassiveText.Check + " ", picks.Replace(BonePassiveText.CheckDouble + " ", ""));
            Assert.Contains("15.0", picks);

            BoneSynergyTooltipKind kind;
            string over = BonePassiveText.TooltipSynergy(token, 6, groups, ctx, out kind);
            Assert.StartsWith("\u540C\u6E90 6/3 \u2713\u2713 \u5F3A\u5316 \u00D71.5 \u2192 ", over);
            Assert.Contains(L.T("bone_syn_pair_sep"), over);
            Assert.Contains("15.0", over);
            Assert.Equal(BoneSynergyTooltipKind.Enhanced, kind);

            // 4~5 块：不强化、仍只 1 条（kind=Active）
            var five = new List<BoneEntry>(bones);
            five.RemoveAt(5);
            var groups5 = BonePassiveRules.EvaluateSameSource(five, pool, t => pool);
            string fiveLine = BonePassiveText.TooltipSynergy(token, 5, groups5, ctx, out kind);
            Assert.StartsWith("\u540C\u6E90 3 \u4EF6\u5957 5/3 \u2713 \u2192 ", fiveLine);
            Assert.Equal(BoneSynergyTooltipKind.Active, kind);
            Assert.DoesNotContain("\u5F3A\u5316", fiveLine);
        }

        [Fact]
        public void EmptyGroups_AndCardLines()
        {
            var ctx = Ctx();
            var none = new List<BoneSourceGroup>();
            Assert.Equal(L.T("bone_syn_hint"), BonePassiveText.BandHeader(none));
            Assert.Equal("", BonePassiveText.BandBadge(none));
            Assert.Equal("", BonePassiveText.BandPicks(none, t => t, ctx));
            Assert.Null(BonePassiveText.EnhancedGroup(none));

            Assert.Equal("\u540C\u6E90\u00B7\u7070\u70EC\u602A", BonePassiveText.CardSourceBadge("$enemy_a", t => "\u7070\u70EC\u602A"));
            Assert.Equal("", BonePassiveText.CardSourceBadge("", t => t));

            var row = Row("A_P01", "A", "hp_max_pct=5");
            Assert.StartsWith("\u81EA\u5E26\u88AB\u52A8\uFF1A", BonePassiveText.SelfPassiveTooltip(row, 10f, ctx));
            Assert.Contains("\uFF08", BonePassiveText.SelfPassiveTooltip(row, 10f, ctx));
            Assert.StartsWith("\u88AB\u52A8\uFF1A", BonePassiveText.CardPassiveLine(row, 10f, ctx));
            Assert.Equal("", BonePassiveText.CardPassiveLine(null, 10f, ctx));

            // 字形：只用 ✓ / ✓✓（U+2713），绝不出现被禁的 ✗（U+2717）
            Assert.Equal("\u2713", BonePassiveText.Check);
            Assert.Equal("\u2713\u2713", BonePassiveText.CheckDouble);
        }

        [Fact]
        public void EnglishKeys_AreBilingual()
        {
            L.UseEnglish = true;
            Assert.Equal("Same-source groups: 2", L.F("bone_syn_groups", 2));
            Assert.Equal("Boost \u00D71.5", L.T("bone_syn_over_badge"));
            Assert.StartsWith("Same-source 3-piece: 2/3", L.F("bone_tip_syn_progress", 2, 1));
            Assert.Contains("\u2713", L.F("bone_tip_syn_active", 3, "X"));
            Assert.Contains("\u2713\u2713", L.F("bone_tip_syn_over", 6, "X"));
            Assert.StartsWith("Innate passive: ", L.F("bone_tip_passive", "X"));
        }

        // ---------- 宿主接线源码锁（Core 文案写了没人调 = 没实装） ----------

        [Fact]
        public void SourceLock_UiWiring_AppearanceViewAndTooltip()
        {
            string root = RepoRoot();
            string appr = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "CraftingTabAppearanceView.cs"));
            Assert.Contains("BonePassiveRuntime.EvaluateEquippedSameSource(soul)", appr);
            Assert.Contains("BonePassiveText.BandHeader(", appr);
            Assert.Contains("BonePassiveText.BandBadge(", appr);
            Assert.Contains("BonePassiveText.BandPicks(", appr);
            Assert.Contains("BonePassiveText.CardSourceBadge(", appr);
            Assert.Contains("BonePassiveText.CardPassiveLine(", appr);
            Assert.Contains("BonePassiveRuntime.ResolveSourceDisplayName", appr);

            string tip = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "BoneUIPatches.cs"));
            Assert.Contains("SoulBone.ItemPassive(__instance)", tip);
            Assert.Contains("BonePassiveText.SelfPassiveTooltip(", tip);
            Assert.Contains("BonePassiveText.TooltipSynergy(", tip);
            Assert.Contains("BonePassiveRuntime.EvaluateEquippedSameSource(tipSoul)", tip);
            Assert.Contains("BonePassiveRules.CountSource(", tip);

            string soulBone = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "SoulBone.cs"));
            Assert.Contains("public static string ItemPassive(ItemDrop.ItemData it)", soulBone);
            Assert.Contains("boneData.Passive", soulBone);

            // Gate b：3 处旧静默 catch 已改带日志（Core 走 WarningSink、宿主直接 LogWarning）+ 宿主注入
            string textCore = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "Core", "BonePassiveText.cs"));
            Assert.Contains("public static Action<string> WarningSink;", textCore);
            Assert.Contains("catch (Exception e)", textCore);
            Assert.Contains("LogWarning(", textCore);
            string host = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "BonePassiveRuntime.cs"));
            Assert.Contains("resolve source display name failed", host);
            Assert.Contains("prefab lookup failed prefab=", host);
            string soul = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "DouluoDalu.cs"));
            Assert.Contains("BonePassiveText.WarningSink = delegate (string message)", soul);
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}
