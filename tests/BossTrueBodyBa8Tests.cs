using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// BA8 · HUD 第三形态／探针回显／叫法延伸／端内断言重写 离线锁（规格 v1.1 §2.4＋§6.1 OB-16~19）。
    /// <para>真源：`spec-boss-truebody-v1.1.md` §2.4.1~2.4.4／`decision-supplement-n1n2.md` K-B13（保留清单）
    /// ＋T-B07（HUD 第三形态）＋T-B08（dd_bossmechanic 保留＋退役标记）＋Q6乙（cast 调试旁路）。</para>
    /// <para>OB-16 Boss HUD 第三形态＋BossRetainedSlotFilter＋锁③字面量保留；OB-17 探针字面量（零新增
    /// catch／命令数 160 不变／禁令表 15 不变）＋dd_bossmechanic 退役标记＋dd_truebody/dd_atkflags 核实 Boss 纳入；
    /// OB-18 叫法延伸（Boss 左键新叫法／保留槽仍叫「槽N」／中键退役；兽与 Boss 文案拆两条）；
    /// OB-19 regression f30/f32 新口径同步（兽侧 B01 反向守卫不变）。</para>
    /// </summary>
    public sealed class BossTrueBodyBa8Tests
    {
        private static readonly string[] SBosses = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };

        /// <summary>K-B13 定稿保留槽（测试侧期望字面量快照；与 BossRetainedMechanicKeys 独立列）。</summary>
        private static readonly (string soul, int[] slots)[] RetainedSnapshots =
        {
            ("S01", new int[0]),
            ("S02", new[] { 1 }),
            ("S03", new[] { 1, 2 }),
            ("S04", new int[0]),
            ("S05", new int[0]),
            ("S06", new[] { 2, 3 }),
            ("S07", new[] { 1, 3 }),
            ("S08", new[] { 3 }),
        };

        // ============================================================================================
        // OB-16 · Boss HUD 第三形态＋BossRetainedSlotFilter＋锁③字面量保留
        // ============================================================================================

        [Fact]
        public void OB16_BossRetainedSlotFilter_TruthTable_AndVisibleSlotCounts()
        {
            // 逐只逐槽真值表：K-B13 保留清单为真，其余（含缺口/CSV/退役机制位）为假
            foreach (var r in RetainedSnapshots)
            {
                int visible = 0;
                for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                {
                    bool expected = Array.IndexOf(r.slots, slot) >= 0;
                    Assert.Equal(expected, HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(r.soul, slot));
                    Assert.Equal(expected, BossRetainedMechanicKeys.IsRetained(r.soul, slot));
                    if (expected) visible++;
                }
                Assert.Equal(r.slots.Length, visible);
            }

            // S01/S04/S05 无保留槽 ⇒ 六槽环全隐藏（0）；S02 显 1／S03 显 2／S06 显 2／S07 显 2／S08 显 1
            Assert.Equal(0, VisibleSlots("S01"));
            Assert.Equal(1, VisibleSlots("S02"));
            Assert.Equal(2, VisibleSlots("S03"));
            Assert.Equal(0, VisibleSlots("S04"));
            Assert.Equal(0, VisibleSlots("S05"));
            Assert.Equal(2, VisibleSlots("S06"));
            Assert.Equal(2, VisibleSlots("S07"));
            Assert.Equal(1, VisibleSlots("S08"));

            // 负例：兽/器/空/大小写/越界槽一律 false
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("B01", 1));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("W01", 1));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("", 1));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(null, 1));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("s08", 3));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("S08", 0));
            Assert.False(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("S08", 7));

            // 变异反例：保留槽被隐藏（filter 恒 false）⇒ 可见数 0，与快照不符必红
            Func<string, int, bool> mutantHideRetained = (soul, slot) => false;
            Assert.NotEqual(HudTrueBodyAttackSlotRules.BossRetainedSlotFilter("S08", 3),
                mutantHideRetained("S08", 3));
        }

        [Fact]
        public void OB16_IsBossThirdForm_BossOnly_AndRequiresPoolShown()
        {
            foreach (string soul in SBosses)
                Assert.True(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, soul), soul + " 池门命中时应走 Boss 第三形态");
            foreach (string soul in SBosses)
                Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(false, soul), soul + " 池门未命中（回退/池空）不得走第三形态");
            Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, "B01"));
            Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, "W01"));
            Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, ""));
            Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, null));
            Assert.False(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, "s08")); // 大小写敏感同 AppliesTo

            // 门与执行侧同源：三重门命中 ⇔ Boss 进池门（AppliesTo=true ∧ 池非空 ∧ 回退开关）
            Assert.True(MonsterAttackTemplateRules.AppliesTo("S08"));
            Assert.True(HudTrueBodyAttackSlotRules.ShowsPoolName(true, true, 7));
            Assert.True(HudTrueBodyAttackSlotRules.IsBossThirdForm(true, "S08"));
        }

        [Fact]
        public void OB16_HudSourceLock_BossThirdForm_CarouselLinePlusRetainedSlotsOnly()
        {
            string hud = SourceLockKit.StripComments(ReadRaw("src/DouluoHud.cs"));
            Assert.True(BossHudThirdFormInvariant(hud),
                "BA8/T-B07：Boss 第三形态＝左键轮播行（复用 HudBeastCarouselRules）＋六槽环只显示保留槽（BossRetainedSlotFilter）");

            // 兽侧既有字面量逐字保留（B9/T-04 反向守卫）
            Assert.Contains("bool beastCarousel = TrueBodyInput.IsActive && carouselPool != null;", hud, StringComparison.Ordinal);
            Assert.Contains("HudBeastCarouselRules.FormatLine(TrueBodyInput.ComboNextIndex, carouselPool.Count)", hud, StringComparison.Ordinal);
            Assert.Contains("i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length", hud, StringComparison.Ordinal);
            // 锁③（不问池）：`applies ? Get : null` 原句保留
            Assert.Contains("BeastAttackPoolSet pool = applies ? BeastAttackPool.Get(soul.SoulId) : null;", hud, StringComparison.Ordinal);

            // 变异反例 A：保留槽被隐藏（删掉 continue 过滤 → 六槽全隐藏）⇒ 判红
            string mutRetainedHidden = hud.Replace(
                "if (bossCarousel && HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soul.SoulId, i + 1)) continue;",
                "");
            Assert.NotEqual(hud, mutRetainedHidden);
            Assert.False(BossHudThirdFormInvariant(mutRetainedHidden), "变异 A：保留槽被隐藏 ⇒ 必须抓出");

            // 变异反例 B：退役键误显示（过滤反转 → 隐藏保留槽、显示退役槽）⇒ 判红
            string mutRetiredShown = hud.Replace(
                "if (bossCarousel && HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soul.SoulId, i + 1)) continue;",
                "if (bossCarousel && !HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soul.SoulId, i + 1)) continue;");
            Assert.NotEqual(hud, mutRetiredShown);
            Assert.False(BossHudThirdFormInvariant(mutRetiredShown), "变异 B：退役键误显示 ⇒ 必须抓出");
        }

        private static bool BossHudThirdFormInvariant(string hud)
        {
            return hud.Contains("bool bossCarousel = beastCarousel && HudTrueBodyAttackSlotRules.IsBossThirdForm(beastCarousel, soul.SoulId);", StringComparison.Ordinal)
                && hud.Contains("if (bossCarousel && HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soul.SoulId, i + 1)) continue;", StringComparison.Ordinal)
                && hud.Contains("i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length", StringComparison.Ordinal)
                && hud.Contains("HudBeastCarouselRules.FormatLine(TrueBodyInput.ComboNextIndex, carouselPool.Count)", StringComparison.Ordinal)
                && hud.Contains("beastCarouselLine.gameObject.SetActive(true);", StringComparison.Ordinal);
        }

        private static int VisibleSlots(string soulId)
        {
            int n = 0;
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
                if (HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soulId, slot)) n++;
            return n;
        }

        // ============================================================================================
        // OB-17 · 探针字面量（零新增 catch／命令数 160／禁令表 15）＋dd_bossmechanic 退役标记
        //   ＋dd_truebody atkpool/dd_atkflags 核实（Boss 也进）
        // ============================================================================================

        [Fact]
        public void OB17_RetiredMarks_CoreTruth_All29MechanicKeysMarked()
        {
            // 标记文案单源（「已退役」字样硬要求：漏了必红）
            Assert.Equal("保留", BossTrueBodyProbeRules.RetainMark);
            Assert.Contains("已退役", BossTrueBodyProbeRules.RetiredMark, StringComparison.Ordinal);
            Assert.Contains("已退役键，仅调试", BossTrueBodyProbeRules.RetiredCastMark, StringComparison.Ordinal);
            Assert.Contains("中键", BossTrueBodyProbeRules.MiddleKeyRetiredText, StringComparison.Ordinal);
            Assert.Contains("已退役", BossTrueBodyProbeRules.MiddleKeyRetiredText, StringComparison.Ordinal);

            // KeyStatusMark 逐键：保留键 ⇒ 保留；退役键 ⇒ 已退役
            Assert.Equal("保留", BossTrueBodyProbeRules.KeyStatusMark("S08", "S08_summon"));
            Assert.Equal("已退役", BossTrueBodyProbeRules.KeyStatusMark("S08", "S08_sweep"));
            Assert.Equal("已退役", BossTrueBodyProbeRules.KeyStatusMark("S01", "S01_volley"));
            Assert.Equal("保留", BossTrueBodyProbeRules.KeyStatusMark("S07", "S07_meteor"));
            Assert.Equal("已退役", BossTrueBodyProbeRules.KeyStatusMark("S07", "S07_obstacle_unknown")); // 未知键防御 = 已退役

            // IsRetiredMechanicKey（cast 旁路回显用）：机制表内 ∧ 非保留键 ⇒ true；保留键/未知键/空 ⇒ false
            Assert.True(BossTrueBodyProbeRules.IsRetiredMechanicKey("S01", "S01_volley"));
            Assert.True(BossTrueBodyProbeRules.IsRetiredMechanicKey("S02", "S02_obstacle"));
            Assert.False(BossTrueBodyProbeRules.IsRetiredMechanicKey("S08", "S08_summon"));
            Assert.False(BossTrueBodyProbeRules.IsRetiredMechanicKey("S07", "S07_meteor"));
            Assert.False(BossTrueBodyProbeRules.IsRetiredMechanicKey("S08", "S08_unknown"));
            Assert.False(BossTrueBodyProbeRules.IsRetiredMechanicKey("", "S08_summon"));
            Assert.False(BossTrueBodyProbeRules.IsRetiredMechanicKey("S08", null));

            // 退役键计数（槽 1-6 里 RetiresKey=true 的个数＋中键 1）
            Assert.Equal(7, BossTrueBodyProbeRules.RetiredKeyCount("S01"));
            Assert.Equal(6, BossTrueBodyProbeRules.RetiredKeyCount("S02"));
            Assert.Equal(5, BossTrueBodyProbeRules.RetiredKeyCount("S03"));
            Assert.Equal(7, BossTrueBodyProbeRules.RetiredKeyCount("S04"));
            Assert.Equal(7, BossTrueBodyProbeRules.RetiredKeyCount("S05"));
            Assert.Equal(5, BossTrueBodyProbeRules.RetiredKeyCount("S06"));
            Assert.Equal(5, BossTrueBodyProbeRules.RetiredKeyCount("S07"));
            Assert.Equal(6, BossTrueBodyProbeRules.RetiredKeyCount("S08"));

            // 29 条机制键逐条有标记（保留 8＋已退役 21，条数独立复算）
            int total = 0, kept = 0, retired = 0;
            foreach (string soul in SBosses)
            {
                IReadOnlyList<BossMechanicSpec> specs = BossMechanicRules.MechanicFor(soul);
                for (int i = 0; i < specs.Count; i++)
                {
                    total++;
                    string mark = BossTrueBodyProbeRules.KeyStatusMark(soul, specs[i].Key);
                    Assert.True(mark == BossTrueBodyProbeRules.RetainMark || mark == BossTrueBodyProbeRules.RetiredMark,
                        specs[i].Key + " 必须有 保留/已退役 标记");
                    if (mark == BossTrueBodyProbeRules.RetainMark) kept++; else retired++;
                }
            }
            Assert.Equal(29, total);
            Assert.Equal(8, kept);
            Assert.Equal(21, retired);
        }

        [Fact]
        public void OB17_ProbeSourceLock_RetiredMarks_NoNewCatch_CommandCount165_BanTable15()
        {
            string cmd = SourceLockKit.StripComments(ReadRaw("src/ConsoleCommands.cs"));

            // ① dd_bossmechanic 退役标记：无参逐条 KeyStatusMark＋cast 旁路 IsRetiredMechanicKey→RetiredCastMark
            string bossMech = SourceLockKit.ExtractMethodBody(cmd,
                "private static void DdBossMechanic(Terminal.ConsoleEventArgs args)");
            Assert.True(BossMechanicRetireInvariant(bossMech),
                "dd_bossmechanic 必须逐条标 保留/已退役 且 cast 退役键回显「已退役键，仅调试」（Q6乙 禁静默）");

            // 变异反例：cast 回显漏「已退役」（去掉 RetiredCastMark 用法）⇒ 判红
            string mutNoCastMark = bossMech.Replace("BossTrueBodyProbeRules.RetiredCastMark", "\"\"");
            Assert.NotEqual(bossMech, mutNoCastMark);
            Assert.False(BossMechanicRetireInvariant(mutNoCastMark), "变异：cast 回显漏「已退役键，仅调试」⇒ 必须抓出");

            // 变异反例：无参回显漏逐条标记（去掉 KeyStatusMark 用法）⇒ 判红
            string mutNoStatusMark = bossMech.Replace("BossTrueBodyProbeRules.KeyStatusMark(", "String.Concat(");
            Assert.NotEqual(bossMech, mutNoStatusMark);
            Assert.False(BossMechanicRetireInvariant(mutNoStatusMark), "变异：无参回显漏逐条标记 ⇒ 必须抓出");

            // 漏「已退役」字样本身（Core 常量被改短）⇒ 判红（字面守卫）
            string mutCoreMark = BossTrueBodyProbeRules.RetiredMark.Replace("已退役", "退役");
            Assert.DoesNotContain("已退役", mutCoreMark, StringComparison.Ordinal);
            Assert.Contains("已退役", BossTrueBodyProbeRules.RetiredMark, StringComparison.Ordinal);

            // ② 零新增 catch：本单动到的三个方法体内不得出现 catch
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd,
                "private static void DdTrueBody(Terminal.ConsoleEventArgs args)"), StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", SourceLockKit.ExtractMethodBody(cmd,
                "private static void DdTrueInput(Terminal.ConsoleEventArgs args)"), StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", bossMech, StringComparison.Ordinal);

            // ③ 命令数 165（68 只读 + 97 管理）（2026-12-27 回归起点稳健化 B +1 管理 dd_tp；2026-12-28 forge-audit +2 只读 +2 管理）；dd_bossmechanic 仍 AdminCheat（注册行类型不变）
            var ro = new HashSet<string>(StringComparer.Ordinal);
            var ad = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(cmd, "RegisterReadOnly\\(\"(dd_[A-Za-z0-9_]+)\"")) ro.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(cmd, "RegisterAdminCheat\\(\"(dd_[A-Za-z0-9_]+)\"")) ad.Add(m.Groups[1].Value);
            Assert.Equal(68, ro.Count);
            Assert.Equal(97, ad.Count);
            Assert.Equal(165, ro.Count + ad.Count);
            Assert.Empty(ro.Intersect(ad));
            Assert.Contains("dd_bossmechanic", ad);
            Assert.DoesNotContain("dd_bossmechanic", ro);
            Assert.Contains("dd_trueinput", ro);
            Assert.Contains("dd_truebody", ad);

            // ④ 退役命令禁令表 15 条不变（regression.ps1 原句逐字在）
            string s = ReadRaw("dev/regression.ps1");
            Assert.Contains("foreach ($deadCmd in @('dd_verify', 'dd_eat3', 'dd_animhold', 'dd_animseg', 'dd_hudrects', 'dd_archetypes', 'dd_archetype', 'dd_bonepanel', 'dd_cleanup', 'dd_animholdat', 'dd_archetypereload', 'dd_archexport', 'dd_attackfact', 'dd_castqueue', 'dd_swinglaunch')) {", s, StringComparison.Ordinal);
            Assert.DoesNotContain("'dd_bossmechanic'", s.Substring(s.IndexOf("foreach ($deadCmd in @('", StringComparison.Ordinal), 400), StringComparison.Ordinal);
        }

        private static bool BossMechanicRetireInvariant(string bossMechBody)
        {
            return bossMechBody.Contains("BossTrueBodyProbeRules.KeyStatusMark(", StringComparison.Ordinal)
                && bossMechBody.Contains("BossTrueBodyProbeRules.IsRetiredMechanicKey(", StringComparison.Ordinal)
                && bossMechBody.Contains("BossTrueBodyProbeRules.RetiredCastMark", StringComparison.Ordinal)
                && bossMechBody.Contains("退役标记", StringComparison.Ordinal);
        }

        [Fact]
        public void OB17_ddTruebodyAtkpool_And_ddAtkflags_IncludeBoss_ViaAppliesTo()
        {
            // dd_atkflags all：经 AppliesTo 过滤 ⇒ 30 只（22 兽＋8 Boss；独立计数）
            int souls = 0;
            foreach (string id in PhantomRules.KnownSoulIds)
                if (MonsterAttackTemplateRules.AppliesTo(id)) souls++;
            Assert.Equal(30, souls);
            foreach (string boss in SBosses)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(boss));

            string probe = SourceLockKit.StripComments(ReadRaw("src/BeastAttackFlagsProbe.cs"));
            Assert.Contains("if (!MonsterAttackTemplateRules.AppliesTo(soulId)) continue;", probe, StringComparison.Ordinal);

            // dd_truebody atkpool：Boss 经 AppliesTo 自动打开（零新代码核实：只认这两个已有调用）
            string cmd = SourceLockKit.StripComments(ReadRaw("src/ConsoleCommands.cs"));
            string ddTrueBody = SourceLockKit.ExtractMethodBody(cmd,
                "private static void DdTrueBody(Terminal.ConsoleEventArgs args)");
            Assert.Contains("if (TrueBodyInput.UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s.SoulId))", ddTrueBody, StringComparison.Ordinal);
            Assert.Contains("var pool = BeastAttackPool.Get(s.SoulId);", ddTrueBody, StringComparison.Ordinal);
            Assert.Contains("PoolCarouselText(pool)", ddTrueBody, StringComparison.Ordinal);

            // 变异反例：把 atkpool 段改回「Boss 排除」（Classify==Beast）⇒ 不变量判红
            string mut = ddTrueBody.Replace(
                "if (TrueBodyInput.UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s.SoulId))",
                "if (TrueBodyInput.UseTemplateAttacks && ArchetypeRules.Classify(s.SoulId, null) == WuhunArchetype.Beast)");
            Assert.False(TrueBodyAtkpoolIncludesBossInvariant(mut), "变异：atkpool 段排除 Boss ⇒ 必须抓出");
        }

        private static bool TrueBodyAtkpoolIncludesBossInvariant(string body)
        {
            return body.Contains("if (TrueBodyInput.UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s.SoulId))", StringComparison.Ordinal)
                && body.Contains("var pool = BeastAttackPool.Get(s.SoulId);", StringComparison.Ordinal)
                && body.Contains("PoolCarouselText(pool)", StringComparison.Ordinal);
        }

        // ============================================================================================
        // OB-18 · 叫法延伸（Boss 左键新叫法／保留槽旧叫法「槽N」／中键退役；兽与 Boss 文案拆两条）
        // ============================================================================================

        [Fact]
        public void OB18_KeyNaming_BossLeftNewLabel_RetainedSlotOldLabel_MiddleRetired()
        {
            // Boss 左键新叫法（与兽侧同文本）＋兽/Boss 文案拆两条常量（各自单源）
            Assert.Equal("普攻键（鼠标左键，轮播整池）", MonsterAttackTimingRules.BeastAttackKeyLabel);
            Assert.Equal("普攻键（鼠标左键，轮播整池）", MonsterAttackTimingRules.BossAttackKeyLabel);
            Assert.Equal(MonsterAttackTimingRules.BeastAttackKeyLabel, MonsterAttackTimingRules.BossAttackKeyLabel);
            string timing = SourceLockKit.StripComments(ReadRaw("src/Core/MonsterAttackTiming.cs"));
            Assert.Contains("public const string BeastAttackKeyLabel", timing, StringComparison.Ordinal);
            Assert.Contains("public const string BossAttackKeyLabel", timing, StringComparison.Ordinal);

            // 保留槽仍叫「槽N」（K-B13 单源：S08 槽3 保留；槽1/2/4/5/6 退役）
            Assert.True(BossRetainedMechanicKeys.IsRetained("S08", 3));
            Assert.Equal("S08_summon", BossRetainedMechanicKeys.MechanicKeyFor("S08", 3));
            Assert.False(BossRetainedMechanicKeys.IsRetained("S08", 2));
            // 中键退役（RetiresKey 恒 true）
            Assert.True(MonsterAttackTemplateRules.RetiresKey("S08", MonsterAttackTimingRules.HeavyKey));
            Assert.False(MonsterAttackTemplateRules.RetiresKey("S08", MonsterAttackTimingRules.LeftKey));

            // 宿主 Boss 回显源码锁
            string cmd = SourceLockKit.StripComments(ReadRaw("src/ConsoleCommands.cs"));
            string ddTrueInput = SourceLockKit.ExtractMethodBody(cmd,
                "private static void DdTrueInput(Terminal.ConsoleEventArgs args)");
            Assert.True(BossTrueInputEchoInvariant(ddTrueInput),
                "Boss 回显＝BossAttackKeyLabel 轮播（游标/CD）＋保留槽「槽N」＋退役键(no-op)＋中键退役；不得出现「重击键」");

            // 变异反例：一刀切改 Boss 槽叫法（把「槽N」也换成普攻键叫法）⇒ 判红
            string mutBlanket = ddTrueInput.Replace(
                "string slotText = \"槽\" + slot + \"=\" + (b.IsMechanic ? MechanicBindText(b) : TrueInputBindingText(b));",
                "string slotText = MonsterAttackTimingRules.BossAttackKeyLabel + \"=\" + (b.IsMechanic ? MechanicBindText(b) : TrueInputBindingText(b));");
            Assert.NotEqual(ddTrueInput, mutBlanket);
            Assert.False(BossTrueInputEchoInvariant(mutBlanket), "变异：一刀切改 Boss 槽叫法 ⇒ 必须抓出");

            // 变异反例：漏掉中键退役标记 ⇒ 判红
            string mutNoMiddle = ddTrueInput.Replace("BossTrueBodyProbeRules.MiddleKeyRetiredText", "\"\"");
            Assert.NotEqual(ddTrueInput, mutNoMiddle);
            Assert.False(BossTrueInputEchoInvariant(mutNoMiddle), "变异：漏中键退役 ⇒ 必须抓出");
        }

        private static bool BossTrueInputEchoInvariant(string body)
        {
            return body.Contains("MonsterAttackTimingRules.BossAttackKeyLabel", StringComparison.Ordinal)
                && body.Contains("保留槽 ", StringComparison.Ordinal)
                && body.Contains("退役键=", StringComparison.Ordinal)
                && body.Contains("string slotText = \"槽\" + slot + \"=\" + (b.IsMechanic ? MechanicBindText(b) : TrueInputBindingText(b));", StringComparison.Ordinal)
                && body.Contains("\"(no-op)\"", StringComparison.Ordinal)
                && body.Contains("BossTrueBodyProbeRules.MiddleKeyRetiredText", StringComparison.Ordinal)
                && body.Contains("HudTrueBodyAttackSlotRules.BossRetainedSlotFilter(soulId, slot)", StringComparison.Ordinal)
                && !body.Contains("重击键", StringComparison.Ordinal);
        }

        // ============================================================================================
        // OB-19 · regression f30/f32 Boss 断言同步（tests 读 regression.ps1）
        // ============================================================================================

        [Fact]
        public void OB19_RegressionScript_F30S08_And_F32_RewrittenToNewBossScope_BeastSideKept()
        {
            string s = ReadRaw("dev/regression.ps1");
            Assert.True(F30S08NewInvariant(s), "f30 S08 必须改判：左键轮播 7＋槽3 保留＋槽1/2/4/5/6 退役 no-op＋中键 no-op＋退役键=6（旧缺口=无退场）");
            Assert.True(F32BossNewInvariant(s), "f32 必须改判：保留键 dd_cast＋退役键 dd_bossmechanic cast「已退役键，仅调试」＋无参退役标记＋B01 对照保留（旧口径退场）");

            // f30 兽侧（:3711-3728）禁改反向守卫：B9 六行逐字在
            Assert.Contains("Assert 'f30 trueinput B01 beast key label' $f30Input '普攻键（鼠标左键，轮播整池）'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput B01 cursor 1/3' $f30Input '游标=1/3'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput B01 carousel 1' $f30Input '轮播[0]=Wolf_Attack1(攻击一)'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput B01 carousel 2' $f30Input '轮播[1]=Wolf_Attack2(攻击二)'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput B01 carousel 3' $f30Input '轮播[2]=Wolf_Attack3(攻击三)'", s, StringComparison.Ordinal);
            Assert.Contains("Assert 'f30 trueinput B01 left cd 0.0' $f30Input 'cd 普攻键（鼠标左键，轮播整池）=0.0'", s, StringComparison.Ordinal);

            // 变异反例 A：f30 S08 旧口径回潮（加回 缺口=无）⇒ 判红
            string mutF30 = s.Replace(
                "Assert 'f30 trueinput S08 retired count' $f30S8 '退役键=6'",
                "Assert 'f30 trueinput S08 no gap' $f30S8 '缺口=无'");
            Assert.NotEqual(s, mutF30);
            Assert.False(F30S08NewInvariant(mutF30), "变异：f30 S08 旧口径回潮 ⇒ 必须抓出");

            // 变异反例 B：f32 Boss 断言回退旧口径（保留旧 槽2=… 绑定断言、删新退役标记断言）⇒ 判红
            string mutF32 = s.Replace(
                "Assert 'f32 S08 slot2 spikerain retired mark' $f32S08 'S08_spikerain=已退役'",
                "Assert 'f32 S08 slot2 spikerain binding' $f32S08 '槽2=S08_spikerain:冰刺雨'");
            Assert.NotEqual(s, mutF32);
            Assert.False(F32BossNewInvariant(mutF32), "变异：f32 旧口径回潮 ⇒ 必须抓出");
        }

        private static bool F30S08NewInvariant(string s)
        {
            return s.Contains("Assert 'f30 trueinput S08 boss carousel key label' $f30S8 '普攻键（鼠标左键，轮播整池） 游标='", StringComparison.Ordinal)
                && s.Contains("AssertRegex 'f30 trueinput S08 boss carousel pool 7' $f30S8 '游标=[1-7]/7'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retained slot3 summon' $f30S8 '保留槽 槽3=S08_summon:召触手'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retired count' $f30S8 '退役键=6'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retired middle' $f30S8 '中键=已退役(no-op)'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retired slot1 whirl' $f30S8 '槽1=S08_whirl:锁链旋风(no-op)'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retired slot2 spikerain' $f30S8 '槽2=S08_spikerain:冰刺雨(no-op)'", StringComparison.Ordinal)
                && s.Contains("Assert 'f30 trueinput S08 retired slot6 rush' $f30S8 '槽6=S08_rush:锁链冲撞(no-op)'", StringComparison.Ordinal)
                && !s.Contains("Assert 'f30 trueinput S08 no gap' $f30S8 '缺口=无'", StringComparison.Ordinal);
        }

        private static bool F32BossNewInvariant(string s)
        {
            return s.Contains("Assert 'f32 S01 retired slot1 dd_cast no-op' (RunCmd 'dd_cast 1') 'ok=False'", StringComparison.Ordinal)
                && s.Contains("$f32S01Cast = RunCmd 'dd_bossmechanic cast S01_volley'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S01 retired cast marked debug' $f32S01Cast '已退役键，仅调试'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S03 retire mark summon retained' $f32S03 'S03_summon=保留'", StringComparison.Ordinal)
                && s.Contains("AssertRegex 'f32 S03 summon unit alive' $f32S03Live 'unit=[1-9]\\d*'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S03 summon unit cleaned' $f32S03Clean 'unit=0'", StringComparison.Ordinal)
                && s.Contains("$f32S02Cast = RunCmd 'dd_bossmechanic cast S02_obstacle'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S02 retired cast marked debug' $f32S02Cast '已退役键，仅调试'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S08 slot3 summon retained mark' $f32S08 'S08_summon=保留'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S08 slot2 spikerain retired mark' $f32S08 'S08_spikerain=已退役'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 S08 retained slot3 dd_cast ok' (RunCmd 'dd_cast 3') 'ok=True'", StringComparison.Ordinal)
                && s.Contains("Assert 'f32 B01 no monopoly' $f32B01 'monopoly=False'", StringComparison.Ordinal)
                && !s.Contains("Assert 'f32 S01 cast slot1 volley' (RunCmd 'dd_cast 1') 'ok=True'", StringComparison.Ordinal)
                && !s.Contains("AssertRegex 'f32 S03 phantom alive'", StringComparison.Ordinal)
                && !s.Contains("Assert 'f32 S08 slot2 spikerain binding' $f32S08 '槽2=S08_spikerain:冰刺雨'", StringComparison.Ordinal);
        }

        // ---------- 辅助 ----------

        private static string ReadRaw(string relPath)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
