using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14 S05「咆哮」演出对齐 · 门控真值表与资产名单锁（零 Unity）。
    //
    // **合并协调（m14 S05 合入 main 时）**：原独立表类 BossTauntFxRules 已整表并入通用咆哮表
    // BossRoarRules（CSV 技能行键轴 RoarSfxFor），本文件随之改名迁移（原 BossTauntFxRulesTests，
    // 14 例语义逐条不变，只换靶类）——同语义禁两处各写，全仓咆哮资产名单只有 BossRoarRules 一份。
    //
    // 锁面：
    //   ① 常量：门控 soulId / 承担咆哮语义的 CSV 行 / 原版音效 prefab 名 / 存活秒数 / 抬高量；
    //   ② 真值表：只认「施法者 soulId == S05 且 skillId == S05_A07」；空/大小写不同/别家技能一律空串。
    //      重点是**按 soulId 而不是 wuhun_id 门控**（借行场景：S08 冰吐息借 S04_A04 的同款坑）；
    //   ③ 数据锁：S05_A07 确实在 active 表、且其 anim_spec 是 emote_roar（把「咆哮」挂在它身上的依据）。
    public sealed class BossRoarSkillRowRulesTests
    {
        [Fact]
        public void Constants_KeepVanillaFidelityValues()
        {
            Assert.Equal("S05", BossRoarRules.YagluthSoulId);
            Assert.Equal("S05_A08a", BossRoarRules.YagluthTauntSkillId);   // S 系落库波：#7 empower 避开，改绑 #8
            Assert.Equal("sfx_goblinking_taunt", BossRoarRules.YagluthTauntSfxPrefab);
            Assert.Equal(4f, BossRoarRules.TauntSfxLifetimeSeconds, 4);
            Assert.Equal(1.4f, BossRoarRules.TauntSfxUpMeters, 4);
        }

        [Fact]
        public void RoarSfxFor_YagluthRoarRow_ReturnsVanillaSfx()
        {
            Assert.Equal(BossRoarRules.YagluthTauntSfxPrefab,
                BossRoarRules.RoarSfxFor(BossRoarRules.YagluthSoulId, BossRoarRules.YagluthTauntSkillId, true));
        }

        [Theory]
        [InlineData("", "S05_A08a")]
        [InlineData(null, "S05_A08a")]
        [InlineData("S05", "")]
        [InlineData("S05", null)]
        [InlineData("S05", "S05_A02")]   // 左键火焰重击：不是咆哮
        [InlineData("S05", "S05_A06")]   // 槽1 借用行（火灵熔爆）：不是咆哮
        [InlineData("S04", "S04_A04")]   // 别家的吐息：本表零覆盖（借行误伤防线）
        [InlineData("S08", "S04_A04")]   // 借行场景：wuhun_id 是 S04、soulId 是 S08 ⇒ 仍然不播
        [InlineData("s05", "S05_A08a")]   // 大小写不同 ⇒ 不算命中（Ordinal 口径）
        [InlineData("S05", "s05_a07")]
        public void RoarSfxFor_OtherRows_ReturnEmpty(string soulId, string skillId)
        {
            Assert.Equal("", BossRoarRules.RoarSfxFor(soulId, skillId, true));
        }

        [Fact]
        public void RoarSfxFor_NotInTrueBody_ReturnsEmpty()
        {
            // 真身态是 Core 谓词的一部分（唯一门控入口）：出真身时即使是 S05 的咆哮行也不播。
            Assert.Equal("", BossRoarRules.RoarSfxFor(
                BossRoarRules.YagluthSoulId, BossRoarRules.YagluthTauntSkillId, false));
        }

        [Fact]
        public void YagluthTauntSkillId_IsLibraryRow_OwnedByS05()
        {
            // 【S 系落库波 2026-12-07】咆哮行从旧 `S05_A07`（#7 亚格碎骨 empower，怪物侧无效）改绑新库
            // `S05_A08a`（#8 亚格焰息，fire 线形伤害）。旧「CSV 行 anim_spec=emote_roar」的形态锁随
            // S 系 CSV 退役失效 —— 新库行无 anim_spec，咆哮**动画**由 `TrueFormCastAnimRules` 的
            // `S05|S05_A08a|taunt` 一行承担（码侧单源），不再依赖表现 CSV。
            string text = BorrowedRowProbe.Text(BossRoarRules.YagluthTauntSkillId);
            Assert.StartsWith("S05_A08a|S05|", text);

            // 动画轴（码侧）：该行必须登记 taunt，否则真身右键放技时没有咆哮动作。
            var triggers = TrueFormCastAnimRules.TriggersFor("S05", BossRoarRules.YagluthTauntSkillId);
            Assert.Equal(new[] { "taunt" }, System.Linq.Enumerable.ToArray(triggers));
        }

        private static string ReadData(string fileName)
        {
            string path = RepoRoot();
            path = System.IO.Path.Combine(path, "data", fileName);
            return System.IO.File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
        }
    }
}