using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14「S03 邪骨恶灵真身剩余技能原版对齐」片 4：原版近战演出登记表（BossMeleeSfxRules）单源锁。
    //
    // 锁面：
    //   ① 登记内容 = 原版取证（S03 左键骨刺 → sfx_Bonemass_punch_start）；
    //   ② 查询口径 Ordinal 精确 + 去空白，不对大小写折叠（不误伤借行武魂）；
    //   ③ 未登记组合恒空串（宿主据此跳过，不静默放别名）；
    //   ④ 数据锁：登记的 skillId 必须真在 active 表里，且属于同一 wu hun（防手滑写错 id）。
    public sealed class BossMeleeSfxRulesTests
    {
        private static string RepoRoot([CallerFilePath] string thisFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile), ".."));
        }

        // ---------- ① 登记内容 ----------

        [Fact]
        public void Entry_S03Punch_IsTheVanillaStartSfx()
        {
            Assert.Equal("sfx_Bonemass_punch_start", BossMeleeSfxRules.CastSfxPrefabFor("S03", "S03_A03a"));
            Assert.True(BossMeleeSfxRules.HasEntry("S03", "S03_A03a"));
            Assert.Single(BossMeleeSfxRules.Entries);
            Assert.Equal(1, BossMeleeSfxRules.Count);
            BossMeleeSfxEntry e = BossMeleeSfxRules.Entries[0];
            Assert.Equal("S03", e.SoulId);
            Assert.Equal("S03_A03a", e.SkillId);
            Assert.Equal("sfx_Bonemass_punch_start", e.CastSfxPrefab);
            Assert.Contains("sharedFx.start", e.Source);
        }

        [Fact]
        public void SfxLifetime_IsFourSeconds()
        {
            // 与 SkillSounds.PlayPrefab 的 4s 同口径（到期由 ZNetDestroyUtil.ScheduleDestroy 收尾）
            Assert.Equal(4f, BossMeleeSfxRules.SfxLifetimeSeconds);
        }

        // ---------- ② 查询口径 ----------

        [Fact]
        public void Lookup_TrimsWhitespace_ButIsCaseSensitive()
        {
            Assert.Equal("sfx_Bonemass_punch_start", BossMeleeSfxRules.CastSfxPrefabFor(" S03 ", " S03_A03a "));
            Assert.Equal("", BossMeleeSfxRules.CastSfxPrefabFor("s03", "S03_A03"));
            Assert.Equal("", BossMeleeSfxRules.CastSfxPrefabFor("S03", "s03_a03"));
        }

        // ---------- ③ 未登记组合 ----------

        [Theory]
        [InlineData("S03", "S03_A01")]     // 同行其它技能不沾重拳音
        [InlineData("S03", "S03_A02")]     // 毒雾（现机制位）不吃近战演出
        [InlineData("S01", "S03_A03a")]    // 借行武魂不吃
        [InlineData("S04", "S04_A04")]
        [InlineData("", "S03_A03a")]
        [InlineData("S03", "")]
        [InlineData(null, null)]
        public void UnregisteredPairs_ReturnEmpty(string soulId, string skillId)
        {
            Assert.Equal("", BossMeleeSfxRules.CastSfxPrefabFor(soulId, skillId));
            Assert.False(BossMeleeSfxRules.HasEntry(soulId, skillId));
        }

        // ---------- ④ 数据锁：登记的技能真在 CSV 里且同武魂 ----------

        [Fact]
        public void RegisteredSkill_ExistsInPlanSource_AndBelongsToSameSoul()
        {
            // 【S 系落库波 2026-12-07】登记行已改指内置库新 id（`S03_A03a`；CSV 旧行运行时退役）⇒
            // 真值源 = CSV ∪ 内置库（BorrowedRowProbe）。行必须存在且 wuhun_id 与登记武魂一致。
            foreach (BossMeleeSfxEntry e in BossMeleeSfxRules.Entries)
            {
                string[] cells = BorrowedRowProbe.Columns(e.SkillId);
                Assert.Equal(e.SoulId, cells[BorrowedRowProbe.ColumnIndex("wuhun_id")]);
            }
        }
    }
}
