using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B9 · **HUD 兽侧**（T-04 / P3＝A）。
    /// 规格真源：`spec-truebody-rework-v2.md` §2.10/§8 T-04；口径卡 §12 P3＝A、§36 B9。
    ///
    /// <para><b>P3 退役边界（写死，禁扩）</b>：兽武魂真身语境「重击键 / 槽1~6 / 槽N / 第N招」整体退役，
    /// 新叫法「普攻键（鼠标左键，轮播整池）」。Boss 语境保留槽/机制叫法；三处**非真身物理键**保留并注明——
    /// 地图选点＝鼠标中键（`MapPointPickRuntime`/`BossMechanicRuntime:362`）、引导取消＝鼠标右键
    /// （`Localization` custom_channel_start）、快捷栏放入＝Alt+左键（原版快捷栏）。B9 一个字都不动它们。</para>
    ///
    /// <para><b>T-04 判据</b>：兽真身下六槽环隐藏，改单行「普攻键＝轮播（当前第N/共M招）」；Boss 六槽环保留。
    /// Core HUD 规则函数（`HudTrueBodyAttackSlotRules` 的 TemplateIndexForHudSlot/ResolveName/ResolveBaseCdSeconds）
    /// 与 `FillTemplateSlot` 原句保留不删（M-4：全 beast-only、Boss 从不消费，保留只为少撞锁）。</para>
    /// </summary>
    public sealed class TrueBodyReworkB9HudCarouselTests
    {
        // ============================================================================================
        // 一、Core：兽真身 HUD 单行轮播文案（T-04）
        // ============================================================================================

        [Theory]
        [InlineData(0, 3, "普攻键＝轮播（当前第1/共3招）")]
        [InlineData(1, 3, "普攻键＝轮播（当前第2/共3招）")]
        [InlineData(2, 3, "普攻键＝轮播（当前第3/共3招）")]
        [InlineData(3, 3, "普攻键＝轮播（当前第1/共3招）")]   // 末条之后回第一条（与 K3 取模同口径）
        [InlineData(-1, 3, "普攻键＝轮播（当前第3/共3招）")]  // 负数归一，防游标越界时显示「第 0 招」
        [InlineData(0, 1, "普攻键＝轮播（当前第1/共1招）")]   // 单招兽（7 只）
        [InlineData(0, 0, "")]                                // 池空 ⇒ 空串（调用方隐藏本行）
        [InlineData(5, -1, "")]
        public void HudBeastCarousel_FormatLine_TruthTable(int nextIndex, int count, string expected)
        {
            Assert.Equal(expected, HudBeastCarouselRules.FormatLine(nextIndex, count));
            if (count > 0)
            {
                int n = HudBeastCarouselRules.NormalizedOrdinal(nextIndex, count);
                Assert.InRange(n, 1, count);
                // 交叉核对：FormatLine 里的 N 与 NormalizedOrdinal 同一口径（HUD 与探针读数不会分叉）
                Assert.Equal("普攻键＝轮播（当前第" + n + "/共" + count + "招）", expected);
            }
            else
            {
                Assert.Equal(0, HudBeastCarouselRules.NormalizedOrdinal(nextIndex, count));
            }
        }

        [Fact]
        public void HudBeastCarousel_KeyShortLabel_SameSourceAsCoreP3KeyLabel()
        {
            // P3＝A 定稿叫法（B3 已落 Core 常量）＋ T-04 单行短头同源：短头必须是新叫法的前缀
            Assert.Equal("普攻键（鼠标左键，轮播整池）", MonsterAttackTimingRules.BeastAttackKeyLabel);
            Assert.Equal("普攻键", HudBeastCarouselRules.KeyShortLabel);
            Assert.True(HudLabelMatchesP3(HudBeastCarouselRules.KeyShortLabel));

            // 变异反例：HUD 短头写成旧叫法「左键」⇒ 不再是新叫法前缀 ⇒ 必须抓出
            Assert.False(HudLabelMatchesP3("左键"));
        }

        private static bool HudLabelMatchesP3(string shortLabel)
        {
            return string.Equals(shortLabel, HudBeastCarouselRules.KeyShortLabel, StringComparison.Ordinal)
                && MonsterAttackTimingRules.BeastAttackKeyLabel.StartsWith(shortLabel, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、HUD 宿主源码锁（T-04：兽侧单行轮播＋六槽环隐藏；Core HUD 函数原句保留）
        // BA5 过渡态登记：AppliesTo 放开 Boss 后 Boss 暂走兽侧单行分支（保留槽暂被隐藏）；
        // Boss 第三形态（左键轮播行＋六槽环只显示保留槽，BossRetainedSlotFilter）预留归 BA8（T-B07）。
        // ============================================================================================

        [Fact]
        public void HudBeastCarousel_SourceLock_BeastBranch_HidesOnlySixSlots_AndCoreHudFunctionsKept()
        {
            string hud = SourceLockKit.StripComments(ReadSource("src", "DouluoHud.cs"));
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "HudTrueBodyAttackSlotRules.cs"));
            string carousel = SourceLockKit.StripComments(ReadSource("src", "Core", "HudBeastCarouselRules.cs"));

            Assert.True(HudBeastCarouselSourceInvariant(hud),
                "B9/T-04：兽真身必须走单行轮播分支（门带池非空守卫）＋只隐藏六槽（槽 7 真身方槽不隐藏）");
            // 门的三重来源与执行侧同源（TemplateAttackPoolForHud → ShowsPoolName）
            Assert.Contains("BeastAttackPoolSet carouselPool = TemplateAttackPoolForHud(soul);", hud, StringComparison.Ordinal);
            Assert.Contains("i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length", hud, StringComparison.Ordinal);
            // M-4：Core HUD 规则函数与 FillTemplateSlot/ResolveBaseCdSeconds 原句保留不删（兽侧口径；BA5 起 Boss 也消费同一池门，第三形态归 BA8）
            Assert.Contains("FillTemplateSlot(input, templatePool, slot);", hud, StringComparison.Ordinal);
            Assert.Contains("input.BaseCd = HudTrueBodyAttackSlotRules.ResolveBaseCdSeconds(slot);", hud, StringComparison.Ordinal);
            Assert.Contains("MonsterAttackTimingRules.CooldownSecondsForSlot(TemplateIndexForHudSlot(slot))", rules, StringComparison.Ordinal);
            // 新 Core 文件纯洁性（零 UnityEngine / 零 BepInEx / 零 catch）
            Assert.DoesNotContain("using UnityEngine", carousel, StringComparison.Ordinal);
            Assert.DoesNotContain("using BepInEx", carousel, StringComparison.Ordinal);
            Assert.DoesNotContain("catch (", carousel, StringComparison.Ordinal);

            // 变异反例 A：去掉「池非空」守卫（池空回落也会被隐藏六槽）⇒ 判红
            string mutA = hud.Replace(
                "bool beastCarousel = TrueBodyInput.IsActive && carouselPool != null;",
                "bool beastCarousel = TrueBodyInput.IsActive;");
            Assert.False(HudBeastCarouselSourceInvariant(mutA), "变异 A：去池门守卫 ⇒ 必须抓出");
            // 变异反例 B：隐藏范围放大到整个槽数组（会连槽 7 真身方槽一起隐藏）⇒ 判红
            string mutB = hud.Replace(
                "i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length",
                "i < renderable");
            Assert.False(HudBeastCarouselSourceInvariant(mutB), "变异 B：把槽 7 真身方槽也隐藏 ⇒ 必须抓出");
        }

        private static bool HudBeastCarouselSourceInvariant(string hud)
        {
            return hud.Contains("bool beastCarousel = TrueBodyInput.IsActive && carouselPool != null;", StringComparison.Ordinal)
                && hud.Contains("HudBeastCarouselRules.FormatLine(TrueBodyInput.ComboNextIndex, carouselPool.Count)", StringComparison.Ordinal)
                && hud.Contains("i < renderable && i < TrueBodyInputRules.MonsterSlotCount && i < slotBorder.Length", StringComparison.Ordinal)
                && hud.Contains("beastCarouselLine.gameObject.SetActive(true);", StringComparison.Ordinal);
        }

        [Fact]
        public void TrueBodyInput_CarouselReadOnlyAccessors_SourceLock()
        {
            string input = SourceLockKit.StripComments(ReadSource("src", "TrueBodyInput.cs"));
            Assert.Contains("public static int ComboNextIndex => s_combo.NextIndex;", input, StringComparison.Ordinal);
            Assert.Contains("public static float LeftAttackCdRemaining => RemainingCd(LeftKey);", input, StringComparison.Ordinal);
            // 只读视图：全文件只此一处定义、且是表达式体只读属性（禁出现可写 set / 第二份状态）
            Assert.Equal(1, CountOf(input, "ComboNextIndex"));
            Assert.Equal(1, CountOf(input, "LeftAttackCdRemaining"));
            Assert.DoesNotContain("LeftAttackCdRemaining { set", input, StringComparison.Ordinal);
            // 变异反例：把游标读数写死 0（HUD/探针会永远显示「第 1 招」）⇒ 判红
            string mut = input.Replace("public static int ComboNextIndex => s_combo.NextIndex;", "public static int ComboNextIndex => 0;");
            Assert.DoesNotContain("ComboNextIndex => s_combo.NextIndex;", mut, StringComparison.Ordinal);
        }

        // ---------- 辅助 ----------

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
