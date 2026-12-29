using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // Bug #12：背包属性面板 4 项缺陷
    //  1) 「路」乱码 → 统一「·」；
    //  2) 真身解锁条件与 SkillSystem.TrueBody 一致：只看 70 级（不看魂环数）；
    //  3) 词缀行补齐 4 系物理抗性，与被动行一样完整展示 8 系；
    //  4) 提示文案不再出现「路」。
    [Collection("StaticRuntimeState")]
    public sealed class CharSheetRulesTests : IDisposable
    {
        private readonly bool _origEnglish;

        public CharSheetRulesTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static ResistTotals AllEight()
        {
            return new ResistTotals
            {
                Blunt = 11.5f,
                Slash = 12.5f,
                Pierce = 13.5f,
                Chop = 14.5f,
                Fire = 21.5f,
                Frost = 22.5f,
                Lightning = 23.5f,
                Poison = 24.5f,
            };
        }

        // ---------- 真身 70 级门禁 ----------

        [Fact]
        public void TrueBody_Level69_IsLocked_EvenWithSevenOrNineRings()
        {
            // 门禁只吃等级：69 级无论吸了 7 环还是 9 环都不该解锁
            Assert.False(CharSheetRules.IsTrueBodyUnlocked(69));
            Assert.Equal(TrueBodyHint.Locked, CharSheetRules.HintFor(69, false, false));
            Assert.Equal("hud_truebody_wait", CharSheetRules.HintKey(TrueBodyHint.Locked));
        }

        [Fact]
        public void TrueBody_Level70_WithSixRings_IsUnlocked()
        {
            // 6 环 => 等级上限 70，此时真身必须就绪（旧版按 7 环判定会误报未解锁）
            Assert.True(CharSheetRules.IsTrueBodyUnlocked(70));
            Assert.Equal(TrueBodyHint.Ready, CharSheetRules.HintFor(70, false, false));
            Assert.Equal("hud_truebody_ok", CharSheetRules.HintKey(TrueBodyHint.Ready));
        }

        [Fact]
        public void TrueBody_HintText_FollowsStateOrder()
        {
            Assert.Equal(L.T("hud_truebody_wait"), CharSheetRules.HintText(69, true, true, 25f, 600f));
            Assert.Equal("真身 25s", CharSheetRules.HintText(70, true, true, 25f, 600f));
            Assert.Equal("真身冷却 600s", CharSheetRules.HintText(70, false, true, 0f, 600f));
            Assert.Equal(L.T("hud_truebody_ok"), CharSheetRules.HintText(70, false, false, 0f, 0f));
            // 负的剩余时间必须收敛成 0，不能显示「真身 -3s」
            Assert.Equal("真身 0s", CharSheetRules.HintText(70, true, false, -3f, 0f));
        }

        // ---------- 分隔符：只允许「·」，禁止「路」 ----------

        [Fact]
        public void ElementEffect_UsesMiddleDot_AndNeverTheMojibakePlaceholder()
        {
            string text = CharSheetRules.ElementEffect("烈焰", "穿透");
            Assert.Equal("烈焰·穿透", text);
            Assert.Contains(CharSheetRules.Sep, text);
            Assert.DoesNotContain("路", text);
        }

        [Fact]
        public void ElementEffect_EmptySide_DoesNotEmitDanglingSeparator()
        {
            Assert.Equal("穿透", CharSheetRules.ElementEffect("", "穿透"));
            Assert.Equal("烈焰", CharSheetRules.ElementEffect("烈焰", null));
            Assert.Equal("", CharSheetRules.ElementEffect(null, ""));
        }

        // ---------- 8 系抗性：词缀行 ----------

        [Fact]
        public void CompactAffix_ShowsAllEightResists_IncludingPhysical()
        {
            var a = new AffixTotals { HpPct = 45f, DmgPct = 25f, PhysiqueBonus = 0.1f, Res = AllEight() };
            string line = CharSheetRules.CompactAffix(a);

            Assert.StartsWith("词缀 ", line);
            Assert.Contains("生命+45%", line);
            Assert.Contains("伤害+25%", line);
            Assert.Contains("体质+10%", line);

            // 4 物理
            Assert.Contains(L.T("res_blunt") + "+11.5%", line);
            Assert.Contains(L.T("res_slash") + "+12.5%", line);
            Assert.Contains(L.T("res_pierce") + "+13.5%", line);
            Assert.Contains(L.T("res_chop") + "+14.5%", line);
            // 4 元素
            Assert.Contains(L.T("elem_fire") + L.T("res_suffix") + "+21.5%", line);
            Assert.Contains(L.T("elem_frost") + L.T("res_suffix") + "+22.5%", line);
            Assert.Contains(L.T("elem_lightning") + L.T("res_suffix") + "+23.5%", line);
            Assert.Contains(L.T("elem_poison") + L.T("res_suffix") + "+24.5%", line);

            Assert.DoesNotContain("路", line);
        }

        [Fact]
        public void CompactAffix_OnlyPhysicalResists_StillRenders()
        {
            // 旧版「has」判断只看 4 元素，纯物理词缀会被整行吞掉
            var a = new AffixTotals();
            a.Res.Blunt = 9f;
            string line = CharSheetRules.CompactAffix(a);
            Assert.NotEqual("", line);
            Assert.Contains(L.T("res_blunt") + "+9.0%", line);
            Assert.Contains(L.T("res") + " ", line);
        }

        [Fact]
        public void CompactAffix_EmptyTotals_ReturnsEmptyString()
        {
            Assert.Equal("", CharSheetRules.CompactAffix(new AffixTotals()));
        }

        // ---------- 8 系抗性：被动行 ----------

        [Fact]
        public void CompactPassive_ShowsAllEightResists_WithDotSeparator()
        {
            var p = new PassiveTotals { HpPct = 8f, DmgPct = 6f, ResAll = 3f, Spirit = 12f, Res = AllEight() };
            string line = CharSheetRules.CompactPassive(p);

            Assert.StartsWith("被动 ", line);
            Assert.Contains(L.T("res_blunt") + "+11.5%", line);
            Assert.Contains(L.T("res_chop") + "+14.5%", line);
            Assert.Contains(L.T("elem_poison") + L.T("res_suffix") + "+24.5%", line);
            Assert.Contains(L.T("res") + "+3.0%", line);
            Assert.Contains(L.T("hud_spirit") + "+12", line);
            Assert.DoesNotContain("路", line);

            // 8 个抗性项之间全部用「·」连接
            Assert.Equal(7, CountSeparators(line, CharSheetRules.SepSpaced));
        }

        [Fact]
        public void CompactPassive_EmptyTotals_ReturnsEmptyString()
        {
            Assert.Equal("", CharSheetRules.CompactPassive(new PassiveTotals()));
        }

        // ---------- 词缀行与被动行一致性 ----------

        [Fact]
        public void AffixLine_And_PassiveLine_UseIdenticalResistLabelsAndOrder()
        {
            var a = new AffixTotals { Res = AllEight() };
            var p = new PassiveTotals { Res = AllEight() };
            Assert.Equal(CharSheetRules.ResistCluster(a.Res), CharSheetRules.ResistCluster(p.Res));

            string[] expectedOrder =
            {
                L.T("res_blunt"), L.T("res_slash"), L.T("res_pierce"), L.T("res_chop"),
                L.T("elem_fire") + L.T("res_suffix"), L.T("elem_frost") + L.T("res_suffix"),
                L.T("elem_lightning") + L.T("res_suffix"), L.T("elem_poison") + L.T("res_suffix"),
            };
            int cursor = -1;
            foreach (string label in expectedOrder)
            {
                int at = CharSheetRules.ResistCluster(a.Res).IndexOf(label, StringComparison.Ordinal);
                Assert.True(at > cursor, "8 系抗性顺序错位：" + label);
                cursor = at;
            }
        }

        [Fact]
        public void ResistCluster_SkipsZeroValues_ButKeepsDotJoinsTight()
        {
            var r = new ResistTotals { Blunt = 5f, Poison = 7f };
            string cluster = CharSheetRules.ResistCluster(r);
            Assert.Equal(L.T("res_blunt") + "+5.0%" + CharSheetRules.SepSpaced + L.T("elem_poison") + L.T("res_suffix") + "+7.0%", cluster);
            Assert.DoesNotContain(CharSheetRules.SepSpaced + CharSheetRules.SepSpaced, cluster);
        }

        [Fact]
        public void EnglishLocale_AlsoKeepsDotSeparatorAndNoMojibake()
        {
            L.UseEnglish = true;
            try
            {
                string line = CharSheetRules.CompactAffix(new AffixTotals { Res = AllEight() });
                Assert.DoesNotContain("路", line);
                Assert.Contains(CharSheetRules.Sep, line);
                Assert.Contains("Blunt res+11.5%", line);
                Assert.Equal("Flame·burst", CharSheetRules.ElementEffect("Flame", "burst"));
            }
            finally
            {
                L.UseEnglish = false;
            }
        }

        // ---------- 8 系抗性对照表（工单 04：全部列出 当前总值% / 上限%，0% 不跳过） ----------

        [Fact]
        public void ResistTable_ListsAllEightRows_InFixedOrder_IncludingZeroEntries()
        {
            var r = new ResistTotals { Blunt = 12.34f };
            var rows = CharSheetRules.ResistTable(r, 60f);
            Assert.Equal(8, rows.Length);

            string[] expectedLabels =
            {
                L.T("res_blunt"), L.T("res_slash"), L.T("res_pierce"), L.T("res_chop"),
                L.T("elem_fire") + L.T("res_suffix"), L.T("elem_frost") + L.T("res_suffix"),
                L.T("elem_lightning") + L.T("res_suffix"), L.T("elem_poison") + L.T("res_suffix"),
            };
            for (int i = 0; i < 8; i++)
            {
                Assert.Equal(expectedLabels[i], rows[i].Label);
            }

            // 首行：12.34 → 一位小数 12.3%；上限 60%
            Assert.Equal("12.3%", rows[0].CurrentText);
            Assert.Equal("60%", rows[0].CapText);
            Assert.Contains("12.3% / 60%", rows[0].LineText);
            // 其余 7 行为 0 也必须完整列出，绝无缺行
            for (int i = 1; i < 8; i++)
            {
                Assert.Equal("0.0%", rows[i].CurrentText);
                Assert.Equal("60%", rows[i].CapText);
                Assert.Contains("0.0% / 60%", rows[i].LineText);
            }
        }

        [Fact]
        public void ResistTable_CapComesFromCaller_AndNegativeCapClampsToZero()
        {
            var r = new ResistTotals { Fire = 55f, Poison = 71.5f };
            var rows = CharSheetRules.ResistTable(r, 70f);
            Assert.Equal("70%", rows[4].CapText);
            Assert.Contains("55.0% / 70%", rows[4].LineText);
            Assert.Contains("71.5% / 70%", rows[7].LineText);

            var clamped = CharSheetRules.ResistTable(r, -10f);
            Assert.Equal("0%", clamped[4].CapText);
        }

        [Fact]
        public void ResistTableText_JoinsAllEightLines_WithNewlines()
        {
            var text = CharSheetRules.ResistTableText(new ResistTotals(), 60f);
            string[] lines = text.Split('\n');
            Assert.Equal(8, lines.Length);
            foreach (string line in lines)
            {
                Assert.Contains("0.0% / 60%", line);
            }
            Assert.DoesNotContain("路", text);
        }

        // ---------- 魂技槽位悬停详尽说明（工单 04：CDR 折算真实冷却 / 耗魂 / 元素 +20% 添头） ----------

        [Fact]
        public void SkillTooltipBody_UsesCdrFoldedRealCooldown()
        {
            // 基础冷却 10s + 20% CDR → 真实冷却 = 10 × (1 - 20/100) = 8.0s
            string body = CharSheetRules.SkillTooltipBody("强攻", "对目标造成伤害", 10f, 20f, 25f, "", 0f);
            Assert.Contains("冷却：8.0s", body);
            Assert.DoesNotContain("10.0s", body);
            Assert.Contains("流派：强攻", body);
            Assert.Contains("效果：对目标造成伤害", body);
            Assert.Contains("耗魂：25", body);
            Assert.Contains("CDR 20%", body);
        }

        [Fact]
        public void SkillTooltipBody_CdrIsClampedToHardCap()
        {
            // 90% CDR 会被钳到 50% 硬上限 → 真实冷却 = 10 × 0.5 = 5.0s
            string body = CharSheetRules.SkillTooltipBody("", "", 10f, 90f, 0f, "", 0f);
            Assert.Contains("冷却：5.0s", body);
            Assert.Contains("CDR 50%", body);
        }

        [Fact]
        public void SkillTooltipBody_ElementBonusLine_UsesMiddleDotAndNeverMojibake()
        {
            string body = CharSheetRules.SkillTooltipBody("", "", 0f, 0f, 0f, "烈焰", 20f);
            Assert.Contains("烈焰·额外 20% 元素伤害", body);
            Assert.DoesNotContain("路", body);
        }

        [Fact]
        public void SkillTooltipBody_OmitsEmptySections()
        {
            string body = CharSheetRules.SkillTooltipBody("", "", 5f, 0f, 10f, "", 0f);
            Assert.Contains("冷却：5.0s", body);
            Assert.Contains("耗魂：10", body);
            Assert.DoesNotContain("流派", body);
            Assert.DoesNotContain("效果", body);
            Assert.DoesNotContain("元素", body);
            Assert.DoesNotContain("CDR", body);
        }

        private static int CountSeparators(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while (true)
            {
                int found = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (found < 0) break;
                n++;
                at = found + needle.Length;
            }
            return n;
        }
    }
}
