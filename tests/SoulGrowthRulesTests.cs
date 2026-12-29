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
    // M8「武魂加值点数池」波（m8-vitalgrowth，2026-12-01 尘拍板）：
    //   点数池 = 基础点数 × (1 + 成长率 × max(0, 等级))          // 只随等级，环数不进公式
    //   某维实发 = 点数池 × (该维比例 ÷ 该模板比例总和) × 该维兑换率  // 比例归一化
    //
    // 本文件把施工简报第三节点稿表（比例）、第二节兑换率表与第四节验收锚点逐格钉死，
    // 并锁住「比例归一化 / 非法串回退 / 移速不成长 / 兽血量定值单源 / 剩余时长重算 / 先清后写 /
    // HasSoulbound 门禁 / 格挡通道 / 缺陷①门禁」这些语义契约。
    public sealed class SoulGrowthRulesTests
    {
        // 出厂默认参数快照（= 简报第二节 + 第三节定稿值）
        private static SoulGrowthConfig Defaults()
        {
            return new SoulGrowthConfig();
        }

        // Lv100 默认成长率 0.02 下：器/兽池 30、Boss 池 36

        // ---------- 1. 第四节锚点：Lv100 全模板逐格（口径：22 行×9 维=198 格，m8-vitalguard 护栏波订正，
        // 旧注释误写「24 格」——那是把模板数 24 误当了行数；实测 InlineData 行 = 22）。
        // m8-flatmitigation：固定减伤维单列一个 Theory（Anchor_FlatMitigation_*）逐模板锁，本表仍只管 9 个旧维，
        // 因为新维只在甲类/盾三个模板有值、其余恒 0，混进本表会把「零值维」写成 19 行噪声。----------

        [Theory]
        // 器武魂（池 30）
        [InlineData("W01", "weapon", 0f, 126f, 0f, 0f, 0f, 0f, 90f, 0f, 0f)]      // 近战 7:3
        [InlineData("W20", "weapon", 0f, 126f, 0f, 0f, 0f, 0f, 90f, 0f, 0f)]      // 近战（双手同模板）
        [InlineData("W07", "weapon", 0f, 81f, 54f, 0f, 0f, 0f, 0f, 30f, 0f)]      // 弓弩 9:9:2
        [InlineData("W08", "weapon", 0f, 81f, 54f, 0f, 0f, 0f, 0f, 30f, 0f)]      // 弩同模板
        [InlineData("W10", "weapon", 0f, 0f, 84f, 0f, 0f, 0f, 0f, 90f, 0f)]       // 法杖 7:3
        // m8-flatmitigation：甲类改 5:3:1:1（和 10）：血 30×0.5×10=150 / 甲 30×0.1×5=15 / 血回 30×0.1×10=30
        [InlineData("W11", "weapon", 150f, 0f, 0f, 15f, 0f, 0f, 0f, 0f, 30f)]     // 甲 5:3:1:1（减伤维见 Anchor_FlatMitigation）
        [InlineData("W12", "weapon", 150f, 0f, 0f, 15f, 0f, 0f, 0f, 0f, 30f)]     // 胸甲同 WeaponArmor 模板（生命维不变）
        // W13 裤腿改走 WeaponArmorLegs：体力 30×5/10×6=90（生命维 → 体力维）、甲 15、血回 30（减伤 18 见 Anchor_FlatMitigation）
        [InlineData("W13", "weapon", 0f, 90f, 0f, 15f, 0f, 0f, 0f, 0f, 30f)]      // 甲·裤腿 5:3:1:1（体力版，不加生命）
        // m8-flatmitigation：盾无底座信息 ⇒ 无弹反老口径 5:4:2:2（和 13）：
        //   血 30×5/13×10=115.38 / 甲 30×2/13×5=23.08 / 格挡 30×2/13×40=184.62
        [InlineData("W18", "weapon", 115.3846f, 0f, 0f, 23.0769f, 0f, 184.6154f, 0f, 0f, 0f)]    // 盾 5:4:2:2（减伤维见 Anchor_FlatMitigation）
        [InlineData("W15", "weapon", 0f, 36f, 60f, 0f, 0f, 0f, 0f, 90f, 0f)]      // 辅助 5:3:2
        [InlineData("W22", "weapon", 0f, 36f, 60f, 0f, 0f, 0f, 0f, 90f, 0f)]      // 灵肴鼎同模板
        // 兽（池 30）
        [InlineData("B01", "beast", 60f, 54f, 0f, 0f, 45f, 0f, 60f, 0f, 0f)]      // 敏攻 3:3:2:2
        [InlineData("B02", "beast", 150f, 18f, 0f, 45f, 15f, 0f, 0f, 0f, 0f)]     // 坦克 5:3:1:1
        [InlineData("B08", "beast", 150f, 18f, 0f, 75f, 15f, 0f, 0f, 0f, 0f)]     // 坦克·大型：甲 45+30
        [InlineData("B09", "beast", 30f, 0f, 48f, 0f, 45f, 0f, 0f, 60f, 0f)]      // 法伤 4:2:3:1
        [InlineData("B06", "beast", 90f, 0f, 24f, 30f, 45f, 0f, 0f, 0f, 0f)]      // 毒虫 3:3:2:2
        [InlineData("B13", "beast", 60f, 72f, 0f, 0f, 45f, 0f, 30f, 0f, 0f)]      // 飞行 4:3:2:1
        [InlineData("B04", "beast", 90f, 72f, 0f, 0f, 30f, 0f, 30f, 0f, 0f)]      // 机动 4:3:2:1（伤害 30）
        [InlineData("B05", "beast", 30f, 54f, 36f, 0f, 45f, 0f, 0f, 0f, 0f)]      // B05 微调 3:3:3:1
        [InlineData("B20", "beast", 90f, 0f, 36f, 30f, 30f, 0f, 0f, 0f, 0f)]      // B20 微调 3:2:2:3
        // Boss（池 36）
        [InlineData("S01", "boss", 60f, 72f, 0f, 0f, 60f, 0f, 60f, 0f, 0f)]       // Boss敏攻 4:4:2:2
        [InlineData("S02", "boss", 180f, 18f, 0f, 60f, 15f, 0f, 0f, 0f, 0f)]      // Boss坦克 6:4:1:1
        [InlineData("S04", "boss", 60f, 90f, 0f, 0f, 60f, 0f, 30f, 0f, 0f)]       // Boss飞行 5:4:2:1
        [InlineData("S05", "boss", 30f, 0f, 60f, 0f, 45f, 0f, 0f, 90f, 0f)]       // Boss法伤 5:3:3:1
        public void Anchor_Lv100_MatchesTheDesignTableCellByCell(
            string soulId, string category,
            float hp, float stamina, float spirit, float armor, float damage, float block,
            float staminaRegen, float spiritRegen, float hpRegen)
        {
            SoulGrowthBonus b = SoulGrowthRules.Compute(soulId, category, 100, Defaults());

            Assert.Equal(hp, b.MaxHpFlat, 3);
            Assert.Equal(stamina, b.StaminaMax, 3);
            Assert.Equal(spirit, b.SpiritMaxFlat, 3);
            Assert.Equal(armor, b.ArmorFlat, 3);
            Assert.Equal(damage, b.DamagePct, 3);
            Assert.Equal(block, b.BlockValueFlat, 3);
            Assert.Equal(staminaRegen, b.StaminaRegenPct, 3);
            Assert.Equal(spiritRegen, b.SpiritRegenPct, 3);
            Assert.Equal(hpRegen, b.HpRegenPct, 3);
            Assert.Equal("", b.FallbackNote);
        }

        // ---------- 1b. 固定减伤维锚点（m8-flatmitigation，2026-12-02 尘拍板）----------
        // 口径 = 份额 × 池 × 兑换率（每点 2 点减伤）：甲类 5:3:1:1（和 10）、弹反盾 5:2:2:3（和 12）、无弹反盾 5:4:2:2（和 13）。

        [Theory]
        [InlineData(SoulGrowthTemplate.WeaponArmor, 100, 18f)]          // 30 × 3/10 × 2
        [InlineData(SoulGrowthTemplate.WeaponArmor, 1, 6.12f)]          // 10.2 × 0.3 × 2
        // W13 裤腿模板（WeaponArmorLegs）：与 WeaponArmor 同 5:3:1:1 同减伤份额 3/10 ⇒ 减伤数值不变
        [InlineData(SoulGrowthTemplate.WeaponArmorLegs, 100, 18f)]      // 30 × 3/10 × 2
        [InlineData(SoulGrowthTemplate.WeaponArmorLegs, 1, 6.12f)]      // 10.2 × 0.3 × 2
        [InlineData(SoulGrowthTemplate.WeaponShieldParry, 100, 10f)]    // 30 × 2/12 × 2
        [InlineData(SoulGrowthTemplate.WeaponShieldParry, 1, 3.4f)]     // 10.2 × 1/6 × 2
        [InlineData(SoulGrowthTemplate.WeaponShield, 100, 18.4615f)]    // 30 × 4/13 × 2
        [InlineData(SoulGrowthTemplate.WeaponShield, 1, 6.2769f)]       // 10.2 × 4/13 × 2
        public void Anchor_FlatMitigation_MatchesShareTimesPoolTimesTwo(SoulGrowthTemplate template, int level, float expected)
        {
            SoulGrowthBonus b = SoulGrowthRules.ComputeForTemplate(template, level, Defaults());
            Assert.Equal(expected, b.DamageTakenFlat, 3);
        }

        [Fact]
        public void ApplyBonusToLedger_ArmorAndShieldsWriteTheFlatMitigationEntry()
        {
            // 字面量行为锁（不从 WriteSpecs 推导）：甲类 Lv100 必须往账本写 18 点固定减伤，弹反盾 10、无弹反盾 18.46；
            // 且条目落在 form:weapon:dmg_taken_flat。变异「WriteSpecs 漏产新维」或「IsLedgerDim 误剔本维」在此均红。
            var cases = new[]
            {
                new { SoulId = "W11", Template = SoulGrowthTemplate.WeaponArmor, Tier = 0, Expected = 18f },
                new { SoulId = "W13", Template = SoulGrowthTemplate.WeaponArmorLegs, Tier = 0, Expected = 18f },
                new { SoulId = "W18", Template = SoulGrowthTemplate.WeaponShieldParry, Tier = 0, Expected = 10f },
                new { SoulId = "W18", Template = SoulGrowthTemplate.WeaponShield, Tier = 3, Expected = 18.4615f }
            };
            foreach (var c in cases)
            {
                SoulGrowthBonus bonus = SoulGrowthRules.Compute(c.SoulId, "weapon", 100, c.Tier, Defaults());
                Assert.Equal(c.Template, bonus.Template);

                var specs = SoulGrowthRules.WriteSpecs(c.Template);
                int flatSpec = 0;
                foreach (SoulGrowthWriteSpec spec in specs)
                {
                    if (spec.Dim != SoulGrowthDim.DamageTakenFlat) continue;
                    flatSpec++;
                    Assert.Equal(StatusStat.DamageTakenFlat, spec.Stat);
                    Assert.Equal("form:weapon:dmg_taken_flat", spec.SourceKey);
                    Assert.False(string.IsNullOrEmpty(spec.DisplayName));
                }
                Assert.Equal(1, flatSpec);

                var ledger = new StatusLedger();
                SoulGrowthRules.ApplyBonusToLedger(ledger, bonus, ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, "甲", 1f);
                Assert.Equal(c.Expected, ledger.GetStat(StatusStat.DamageTakenFlat, 2f), 3);
                Assert.Equal(c.Expected, ledger.GetStatBySourcePrefix(StatusStat.DamageTakenFlat, ArchetypeRules.WeaponSourcePrefix, 2f), 3);
                // 器侧条目永久：跳十亿秒依旧是同一值（不因时间过期）
                Assert.Equal(c.Expected, ledger.GetStat(StatusStat.DamageTakenFlat, 2f + 1e9f), 3);
            }
            // 对照：兽模板绝不写本维（源键 fail-loud）——兽/Boss 附体时账本不得出现固定减伤
            var beastLedger = new StatusLedger();
            SoulGrowthRules.ApplyBonusToLedger(beastLedger, SoulGrowthRules.Compute("B02", "beast", 100, Defaults()),
                BeastFormRules.SourcePrefix, float.PositiveInfinity, "石甲熊", 1f);
            Assert.Equal(0f, beastLedger.GetStat(StatusStat.DamageTakenFlat, 2f), 4);
        }

        [Fact]
        public void Anchor_FlatMitigation_OnlyTheThreeArmorAndShieldTemplatesCarryIt()
        {
            // 其余 17 个模板恒 0：新维不得因为「DimsFor 忘了剔」而给兽/Boss/器侧其余模板白送减伤。
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                var template = (SoulGrowthTemplate)i;
                bool expected = template == SoulGrowthTemplate.WeaponArmor
                    || template == SoulGrowthTemplate.WeaponArmorLegs
                    || template == SoulGrowthTemplate.WeaponShield
                    || template == SoulGrowthTemplate.WeaponShieldParry;
                SoulGrowthBonus b = SoulGrowthRules.ComputeForTemplate(template, 100, Defaults());
                Assert.Equal(expected, b.DamageTakenFlat > 0f);
            }
        }

        [Fact]
        public void Anchor_W13Legs_SwapsHpForStaminaAtLv100AndLv1()
        {
            // 尘拍板：W13 裤腿改走 WeaponArmorLegs（体力:固定减伤:护甲:生命回复 = 5:3:1:1），其余三维与比例不变。
            Assert.Equal(SoulGrowthTemplate.WeaponArmorLegs, SoulGrowthRules.TemplateFor("W13", "weapon"));
            Assert.Equal(new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen },
                SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal("5:3:1:1", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal("比例·甲·裤腿", SoulGrowthRules.CfgKeyFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.True(SoulGrowthRules.IsWeaponTemplate(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.False(SoulGrowthRules.IsBossTemplate(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal(0f, SoulGrowthRules.MoveSpeedPctFor(SoulGrowthTemplate.WeaponArmorLegs), 4);

            // W11 头盔 / W12 胸甲维持 WeaponArmor（生命版）不变
            Assert.Equal(SoulGrowthTemplate.WeaponArmor, SoulGrowthRules.TemplateFor("W11", "weapon"));
            Assert.Equal(SoulGrowthTemplate.WeaponArmor, SoulGrowthRules.TemplateFor("W12", "weapon"));
            Assert.Equal(new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen },
                SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponArmor));
            Assert.Equal("5:3:1:1", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmor));

            // W13 Lv100（池 30）：体 30×5/10×6=90 / 减伤 30×3/10×2=18 / 甲 30×1/10×5=15 / 血回 30×1/10×10=30；不再加生命
            SoulGrowthBonus lv100 = SoulGrowthRules.Compute("W13", "weapon", 100, Defaults());
            Assert.Equal(SoulGrowthTemplate.WeaponArmorLegs, lv100.Template);
            Assert.Equal(90f, lv100.StaminaMax, 3);
            Assert.Equal(18f, lv100.DamageTakenFlat, 3);
            Assert.Equal(15f, lv100.ArmorFlat, 3);
            Assert.Equal(30f, lv100.HpRegenPct, 3);
            Assert.Equal(0f, lv100.MaxHpFlat, 3);
            Assert.Equal("", lv100.FallbackNote);

            // W13 Lv1（池 10.2）：体 10.2×0.5×6=30.6 / 减伤 10.2×0.3×2=6.12 / 甲 10.2×0.1×5=5.1 / 血回 10.2×0.1×10=10.2
            SoulGrowthBonus lv1 = SoulGrowthRules.Compute("W13", "weapon", 1, Defaults());
            Assert.Equal(30.6f, lv1.StaminaMax, 3);
            Assert.Equal(6.12f, lv1.DamageTakenFlat, 3);
            Assert.Equal(5.1f, lv1.ArmorFlat, 3);
            Assert.Equal(10.2f, lv1.HpRegenPct, 3);
            Assert.Equal(0f, lv1.MaxHpFlat, 3);

            // 账本侧：W13 写体力上限条目、不写生命上限条目（源键落在 form:weapon: 前缀内）
            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(ledger, lv100, ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, "裤腿", 1f);
            Assert.Equal(4, written);
            Assert.Equal(90f, ledger.GetStat(StatusStat.StaminaMax, 2f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, 2f), 3);
            Assert.Equal(18f, ledger.GetStat(StatusStat.DamageTakenFlat, 2f), 3);
        }

        [Fact]
        public void Config_W13LegsRatioKeyRoundTripsAndIsolatesFromArmorKey()
        {
            // 新 cfg 键（比例·甲·裤腿）只作用于 W13；W11/W12 继续听 比例·甲
            var cfg = Defaults();
            Assert.Equal("5:3:1:1", cfg.RatioWeaponArmorLegs);
            Assert.Equal(SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs),
                SoulGrowthRules.RatiosFromConfig(cfg, SoulGrowthTemplate.WeaponArmorLegs));

            var legsTweaked = new SoulGrowthConfig { RatioWeaponArmorLegs = "0:0:0:10" };
            Assert.Equal("5:3:1:1", SoulGrowthRules.RatiosFromConfig(legsTweaked, SoulGrowthTemplate.WeaponArmor));
            Assert.Equal("0:0:0:10", SoulGrowthRules.RatiosFromConfig(legsTweaked, SoulGrowthTemplate.WeaponArmorLegs));
            SoulGrowthBonus w13 = SoulGrowthRules.Compute("W13", "weapon", 100, legsTweaked);
            Assert.Equal("", w13.FallbackNote);
            Assert.Equal(0f, w13.StaminaMax, 3);
            Assert.Equal(300f, w13.HpRegenPct, 3);   // 30 × 1.0 × 10
            SoulGrowthBonus w11 = SoulGrowthRules.Compute("W11", "weapon", 100, legsTweaked);
            Assert.Equal(150f, w11.MaxHpFlat, 3);     // 旧键默认未受影响
            Assert.Equal(30f, w11.HpRegenPct, 3);

            var bothTweaked = new SoulGrowthConfig { RatioWeaponArmor = "10:0:0:0", RatioWeaponArmorLegs = "10:0:0:0" };
            Assert.Equal(300f, SoulGrowthRules.Compute("W11", "weapon", 100, bothTweaked).MaxHpFlat, 3);
            SoulGrowthBonus w13Full = SoulGrowthRules.Compute("W13", "weapon", 100, bothTweaked);
            Assert.Equal(180f, w13Full.StaminaMax, 3);   // 30 × 1.0 × 6
            Assert.Equal(0f, w13Full.MaxHpFlat, 3);

            // 非法串（维数不符 / 空串）对整个模板整串回退默认 + 带原因，绝不半格生效
            foreach (string bad in new[] { "7:2:1", "" })
            {
                var broken = new SoulGrowthConfig { RatioWeaponArmorLegs = bad };
                SoulGrowthBonus b = SoulGrowthRules.Compute("W13", "weapon", 100, broken);
                Assert.NotEqual("", b.FallbackNote);
                Assert.Equal(90f, b.StaminaMax, 3);
                Assert.Equal(18f, b.DamageTakenFlat, 3);
                Assert.Equal(15f, b.ArmorFlat, 3);
                Assert.Equal(30f, b.HpRegenPct, 3);
                Assert.Equal(0f, b.MaxHpFlat, 3);
            }
        }

        [Fact]
        public void Anchor_FlatMitigation_IsLinearInTheExchangeRate()
        {
            // 兑换率是唯一点检数字源（每点 2 点减伤）：改 3 ⇒ 甲类 Lv100 = 30×0.3×3 = 27
            var cfg = Defaults();
            cfg.DamageReductionPerPoint = 3f;
            Assert.Equal(27f, SoulGrowthRules.ComputeForTemplate(SoulGrowthTemplate.WeaponArmor, 100, cfg).DamageTakenFlat, 3);
            // 兑换率 0 ⇒ 归零（开关还在但值为 0，宿主不写账本 ⇒ 受击管道零影响）
            cfg.DamageReductionPerPoint = 0f;
            Assert.Equal(0f, SoulGrowthRules.ComputeForTemplate(SoulGrowthTemplate.WeaponArmor, 100, cfg).DamageTakenFlat, 3);
            Assert.Equal(SoulGrowthRules.DefaultDamageReductionPerPoint, Defaults().DamageReductionPerPoint, 6);
            Assert.Equal(2f, SoulGrowthRules.DefaultDamageReductionPerPoint, 6);
        }

        [Fact]
        public void Anchor_PoolValues_AreThirtyForWeaponAndBeastAndThirtySixForBoss()
        {
            Assert.Equal(30f, SoulGrowthRules.Compute("W01", "weapon", 100, Defaults()).Pool, 3);
            Assert.Equal(30f, SoulGrowthRules.Compute("B01", "beast", 100, Defaults()).Pool, 3);
            Assert.Equal(36f, SoulGrowthRules.Compute("S01", "boss", 100, Defaults()).Pool, 3);
        }

        [Theory]
        [InlineData(0, 10f)]      // Lv0 也按 max(0, 等级) 处理 = 基础池
        [InlineData(1, 10.2f)]
        [InlineData(50, 20f)]
        [InlineData(100, 30f)]
        public void Anchor_LevelCurve_IsBaseTimesOneplusGrowthTimesLevel(int level, float expectedPool)
        {
            Assert.Equal(expectedPool, SoulGrowthRules.Compute("W01", "weapon", level, Defaults()).Pool, 4);
        }

        [Fact]
        public void Anchor_Lv1AndLv50_SpotCheckMeleeAndBossTank()
        {
            // Lv1 池 10.2：体力 10.2×0.7×6 = 42.84；体力回复 10.2×0.3×10 = 30.6
            SoulGrowthBonus lv1 = SoulGrowthRules.Compute("W01", "weapon", 1, Defaults());
            Assert.Equal(42.84f, lv1.StaminaMax, 3);
            Assert.Equal(30.6f, lv1.StaminaRegenPct, 3);

            // Lv50 池 20：体力 84 / 体力回复 60
            SoulGrowthBonus lv50 = SoulGrowthRules.Compute("W01", "weapon", 50, Defaults());
            Assert.Equal(84f, lv50.StaminaMax, 3);
            Assert.Equal(60f, lv50.StaminaRegenPct, 3);

            // Boss 坦克 Lv50：池 24 → 生命 24×0.5×10 = 120
            SoulGrowthBonus boss50 = SoulGrowthRules.Compute("S02", "boss", 50, Defaults());
            Assert.Equal(24f, boss50.Pool, 3);
            Assert.Equal(120f, boss50.MaxHpFlat, 3);
        }

        [Fact]
        public void Anchor_GrowthRateZero_DegeneratesToFlatBasePool()
        {
            var cfg = Defaults();
            cfg.GrowthPerLevel = 0f;

            // 任意等级都等于 Lv1 基础池
            foreach (int level in new[] { 0, 1, 37, 100 })
            {
                SoulGrowthBonus w = SoulGrowthRules.Compute("W01", "weapon", level, cfg);
                Assert.Equal(10f, w.Pool, 4);
                Assert.Equal(42f, w.StaminaMax, 4);      // 10 × 0.7 × 6
                Assert.Equal(30f, w.StaminaRegenPct, 4); // 10 × 0.3 × 10
            }
        }

        [Fact]
        public void LargeBeast_ExtraArmorScalesWithLevelAndCollapsesWhenGrowthIsZero()
        {
            // Lv1（池 10.2）：坦克甲 = 10.2 × 3/10 × 5 = 15.3；额外甲 = 2 × 1.02 × 5 = 10.2 ⇒ 合计 25.5
            SoulGrowthBonus lv1 = SoulGrowthRules.Compute("B08", "beast", 1, Defaults());
            Assert.Equal(25.5f, lv1.ArmorFlat, 3);
            // Lv1 的小体型对照：常规坦克只有 15.3，等价条件只多出额外那 10.2
            SoulGrowthBonus lv1Tank = SoulGrowthRules.Compute("B02", "beast", 1, Defaults());
            Assert.Equal(15.3f, lv1Tank.ArmorFlat, 3);
            Assert.Equal(10.2f, lv1.ArmorFlat - lv1Tank.ArmorFlat, 3);

            // 成长率 = 0：坦克甲 = 10 × 0.3 × 5 = 15；额外甲 = 2 × 5 = 10 ⇒ 合计 25
            var flat = Defaults();
            flat.GrowthPerLevel = 0f;
            SoulGrowthBonus leveled = SoulGrowthRules.Compute("B08", "beast", 100, flat);
            Assert.Equal(25f, leveled.ArmorFlat, 4);
            Assert.Equal(2f, SoulGrowthRules.LargeBeastExtraPoolFor(SoulGrowthTemplate.BeastTank, 100, flat), 4);

            // 额外池本身是个「点数」量（需乘护甲兑换率才是甲）：默认 Lv100 = 2 × 3 = 6 点；非坦克模板恒 0
            Assert.Equal(6f, SoulGrowthRules.LargeBeastExtraPoolFor(SoulGrowthTemplate.BeastTank, 100, Defaults()), 4);
            Assert.Equal(0f, SoulGrowthRules.LargeBeastExtraPoolFor(SoulGrowthTemplate.BeastAgile, 100, Defaults()), 4);
        }

        [Fact]
        public void Anchor_LowCapBounds_GrowthRateIsClampedToZeroThroughFiveHundredths()
        {
            var tooHigh = Defaults();
            tooHigh.GrowthPerLevel = 0.5f;
            Assert.Equal(SoulGrowthRules.MaxGrowthPerLevel, tooHigh.Sanitized().GrowthPerLevel, 6);

            var negative = Defaults();
            negative.GrowthPerLevel = -3f;
            Assert.Equal(0f, negative.Sanitized().GrowthPerLevel, 6);

            var nan = Defaults();
            nan.GrowthPerLevel = float.NaN;
            Assert.Equal(SoulGrowthRules.DefaultGrowthPerLevel, nan.Sanitized().GrowthPerLevel, 6);
        }

        // ---------- 2. 归一化：比例同乘常数结果不变；比例和不必是 10 ----------

        [Theory]
        [InlineData("9:9:2")]
        [InlineData("4.5:4.5:1")]
        [InlineData("18:18:4")]
        public void Normalization_ScalingEveryRatioByTheSameFactorKeepsResults(string ratio)
        {
            var cfg = Defaults();
            cfg.RatioWeaponBow = ratio;
            SoulGrowthBonus b = SoulGrowthRules.Compute("W07", "weapon", 100, cfg);
            Assert.Equal(81f, b.StaminaMax, 3);
            Assert.Equal(54f, b.SpiritMaxFlat, 3);
            Assert.Equal(30f, b.SpiritRegenPct, 3);
        }

        [Fact]
        public void Normalization_RatioSumNeedNotBeTen()
        {
            var cfg = Defaults();
            cfg.RatioWeaponMelee = "1:1";   // 和 = 2：体力 15×6=90 / 体力回复 15×10=150
            SoulGrowthBonus b = SoulGrowthRules.Compute("W01", "weapon", 100, cfg);
            Assert.Equal(90f, b.StaminaMax, 3);
            Assert.Equal(150f, b.StaminaRegenPct, 3);
        }

        [Fact]
        public void Normalization_ZeroRatioDimensionContributesNothingButKeepsOtherDimensions()
        {
            var cfg = Defaults();
            cfg.RatioWeaponMelee = "10:0";   // 全给体力：30×6=180，回复 0（0 值维度宿主不写账本）
            SoulGrowthBonus b = SoulGrowthRules.Compute("W01", "weapon", 100, cfg);
            Assert.Equal(180f, b.StaminaMax, 3);
            Assert.Equal(0f, b.StaminaRegenPct, 3);
        }

        // ---------- 3. 比例串解析：非法即整串回退默认 + 带原因，绝不半格生效 ----------

        [Theory]
        [InlineData("", "空比例串")]
        [InlineData("   ", "空比例串")]
        [InlineData(null, "空比例串")]
        [InlineData("7", "维数不符")]
        [InlineData("7:3:1", "维数不符")]
        [InlineData("-7:17", "负值")]
        [InlineData("7:-3", "负值")]
        [InlineData("7:-0.5", "负值")]     // 负小数同样不许半格生效
        [InlineData("abc:def", "非数字")]
        [InlineData("0:0", "总和为 0")]
        public void Parse_IllegalRatioFallsBackToDefaultWithReason(string raw, string reasonFragment)
        {
            SoulRatioParseResult result = SoulGrowthRules.ParseRatios(raw, SoulGrowthTemplate.WeaponMelee);

            Assert.True(result.UsedFallback, "非法串必须整串回退默认：'" + raw + "'");
            Assert.Contains(reasonFragment, result.Reason);
            Assert.Equal(new[] { 7f, 3f }, result.Ratios);
        }

        [Fact]
        public void Parse_IllegalConfigRatioNeverThrowsAndKeepsDefaultStrength()
        {
            var cfg = Defaults();
            cfg.RatioWeaponMelee = "oops:3";   // 维数对得上、第二项非数字 ⇒ 必须整串回退
            SoulGrowthBonus b = SoulGrowthRules.Compute("W01", "weapon", 100, cfg);

            Assert.Equal(126f, b.StaminaMax, 3);   // 回退 7:3 的锚点值
            Assert.Equal(90f, b.StaminaRegenPct, 3);
            Assert.Contains("非数字", b.FallbackNote);
        }

        [Theory]
        [InlineData("7:3")]
        [InlineData("7：3")]        // 全角冒号
        [InlineData(" 7 : 3 ")]    // 前后空白
        [InlineData("7,3")]        // 逗号
        [InlineData("7，3")]       // 全角逗号
        [InlineData(":7:3:")]      // 首尾多余分隔符（手改常见）→ 修剪后仍然是 7:3
        [InlineData("：7：3：")]    // 全角版同样修剪
        public void Parse_AcceptsCommonHandEditedSeparators(string raw)
        {
            SoulRatioParseResult r = SoulGrowthRules.ParseRatios(raw, SoulGrowthTemplate.WeaponMelee);
            Assert.False(r.UsedFallback);
            Assert.Equal(new[] { 7f, 3f }, r.Ratios);
        }

        [Fact]
        public void Parse_MiddleEmptyItemIsNotForgiven()
        {
            // 「7::3」不在宽松范围内（首尾修剪不适用于中间空项），必须整串回退+告警
            SoulRatioParseResult r = SoulGrowthRules.ParseRatios("7::3", SoulGrowthTemplate.WeaponBow);
            Assert.True(r.UsedFallback);
            Assert.Equal(new[] { 9f, 9f, 2f }, r.Ratios);
            Assert.Contains("非数字", r.Reason);
        }

        // ---------- 3.1 单源锁：出厂默认表 / 配置初值 / 兑换率三处口径必须归一 ----------

        [Fact]
        public void Defaults_ConfigFieldsAreDerivedFromTheCoreSingleSource()
        {
            var cfg = new SoulGrowthConfig();

            // 20 个比例字段的初值必须就是 DefaultRatiosFor（不是另行抄的串）
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                var template = (SoulGrowthTemplate)i;
                Assert.Equal(SoulGrowthRules.DefaultRatiosFor(template), SoulGrowthRules.RatiosFromConfig(cfg, template));
            }

            // 池/兑换率默认值与 Core 常量逐格相等
            Assert.Equal(SoulGrowthRules.DefaultWeaponBasePoints, cfg.WeaponBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultBeastBasePoints, cfg.BeastBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultBossBasePoints, cfg.BossBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultLargeBeastExtraPoints, cfg.LargeBeastExtraPoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultGrowthPerLevel, cfg.GrowthPerLevel, 6);
            Assert.Equal(SoulGrowthRules.DefaultHpPerPoint, cfg.HpPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultStaminaPerPoint, cfg.StaminaPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultSpiritPerPoint, cfg.SpiritPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultArmorPerPoint, cfg.ArmorPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultDamagePerPoint, cfg.DamagePerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultBlockPerPoint, cfg.BlockPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultStaminaRegenPerPoint, cfg.StaminaRegenPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultSpiritRegenPerPoint, cfg.SpiritRegenPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultHpRegenPerPoint, cfg.HpRegenPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultParryPerPoint, cfg.ParryPerPoint, 6);
            // m8-flatmitigation：固定减伤兑换率默认值同样与 Core 常量逐格相等
            Assert.Equal(SoulGrowthRules.DefaultDamageReductionPerPoint, cfg.DamageReductionPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultNoParryBlockMultiplier, cfg.NoParryBlockMultiplier, 6);

            // NaN/Inf 兜底也回到同一组常量（不是另一组字面量）
            var broken = new SoulGrowthConfig { HpPerPoint = float.NaN, BlockPerPoint = float.PositiveInfinity };
            SoulGrowthConfig fixedUp = broken.Sanitized();
            Assert.Equal(SoulGrowthRules.DefaultHpPerPoint, fixedUp.HpPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultBlockPerPoint, fixedUp.BlockPerPoint, 6);
        }

        [Fact]
        public void Defaults_EveryTemplateDefaultRatioMatchesItsDimensionArity()
        {
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                var template = (SoulGrowthTemplate)i;
                SoulGrowthDim[] dims = SoulGrowthRules.DimsFor(template);
                string defaults = SoulGrowthRules.DefaultRatiosFor(template);

                Assert.NotEmpty(dims);
                Assert.False(string.IsNullOrEmpty(defaults), "出厂比例表缺模板：" + template);
                Assert.Equal(dims.Length, defaults.Split(':').Length);

                // 出厂表自身必须能合法解析（否则 ParseRatios 会走新开的「出厂表损坏」分支）
                SoulRatioParseResult parsed = SoulGrowthRules.ParseRatios(defaults, template);
                Assert.False(parsed.UsedFallback, "出厂默认比例串自身非法：" + template);
                Assert.Equal("", parsed.Reason);
                Assert.True(Sum(parsed.Ratios) > 0f);
            }
        }

        [Fact]
        public void EnumOrder_IsPinnedForDimAndTemplate()
        {
            // SoulGrowthConfig.CfgSgExchangeRate / CfgSgRatios 按下标存 cfg 条目：中途插入会静默错位，
            // 因此新维度/新模板只能追加到末尾（改这里的数字＝同时改映射表与下游下标）。
            Assert.Equal(0, (int)SoulGrowthDim.Hp);
            Assert.Equal(1, (int)SoulGrowthDim.StaminaMax);
            Assert.Equal(2, (int)SoulGrowthDim.SpiritMax);
            Assert.Equal(3, (int)SoulGrowthDim.Armor);
            Assert.Equal(4, (int)SoulGrowthDim.DamagePct);
            Assert.Equal(5, (int)SoulGrowthDim.BlockValue);
            Assert.Equal(6, (int)SoulGrowthDim.StaminaRegen);
            Assert.Equal(7, (int)SoulGrowthDim.SpiritRegen);
            Assert.Equal(8, (int)SoulGrowthDim.HpRegen);
            // m8-shieldparry：弹反维**只能追加在末尾**（兑换率数组下标 = 枚举值）
            Assert.Equal(9, (int)SoulGrowthDim.Parry);
            // m8-flatmitigation：固定减伤维**只能追加在弹反维之后**（再加维只能继续往后接）
            Assert.Equal(10, (int)SoulGrowthDim.DamageTakenFlat);

            Assert.Equal(0, (int)SoulGrowthTemplate.WeaponMelee);
            Assert.Equal(1, (int)SoulGrowthTemplate.WeaponBow);
            Assert.Equal(2, (int)SoulGrowthTemplate.WeaponStaff);
            Assert.Equal(3, (int)SoulGrowthTemplate.WeaponArmor);
            Assert.Equal(4, (int)SoulGrowthTemplate.WeaponShield);
            Assert.Equal(5, (int)SoulGrowthTemplate.WeaponSupport);
            Assert.Equal(6, (int)SoulGrowthTemplate.BeastAgile);
            Assert.Equal(7, (int)SoulGrowthTemplate.BeastTank);
            Assert.Equal(8, (int)SoulGrowthTemplate.BeastCaster);
            Assert.Equal(9, (int)SoulGrowthTemplate.BeastVenom);
            Assert.Equal(10, (int)SoulGrowthTemplate.BeastFlyer);
            Assert.Equal(11, (int)SoulGrowthTemplate.BeastMobile);
            Assert.Equal(12, (int)SoulGrowthTemplate.BeastFrostDragon);
            Assert.Equal(13, (int)SoulGrowthTemplate.BeastGjall);
            Assert.Equal(14, (int)SoulGrowthTemplate.BossAgile);
            Assert.Equal(15, (int)SoulGrowthTemplate.BossTank);
            Assert.Equal(16, (int)SoulGrowthTemplate.BossFlyer);
            Assert.Equal(17, (int)SoulGrowthTemplate.BossCaster);
            // m8-shieldparry：盾·弹反底座模板**只能追加在末尾**（比例数组下标 = 枚举值）；
            // 插在 WeaponShield 后面会把其后 13 个兽/Boss 比例键静默错位。
            Assert.Equal(18, (int)SoulGrowthTemplate.WeaponShieldParry);
            // W13 裤腿专用模板（生命维→体力维）**只能追加在末尾**：插在 WeaponShieldParry 之前会错位。
            Assert.Equal(19, (int)SoulGrowthTemplate.WeaponArmorLegs);
            Assert.Equal(20, SoulGrowthRules.TemplateCount);
            // 11 维 = 10 账本维（9 旧 + 固定减伤）+ 弹反维
            Assert.Equal(11, SoulGrowthRules.DimCount);
        }

        [Fact]
        public void NoWeaponTemplateUsesDamageDim_SoTheKeyStaysReserved()
        {
            // ArchetypeRules.WeaponSourceDamage（form:weapon:dmg）当前为**预留键**：
            // 定稿表里器武魂 6 个模板无一含伤害维。若将来给某个器模板加了 DamagePct，本用例会红，
            // 提醒你把 ArchetypeRules 那条常量注释从「预留」改成正式说明。
            for (int i = 0; i <= (int)SoulGrowthTemplate.WeaponSupport; i++)
            {
                var template = (SoulGrowthTemplate)i;
                Assert.DoesNotContain(SoulGrowthDim.DamagePct, SoulGrowthRules.DimsFor(template));
            }
            // 追加在末尾的 WeaponArmorLegs 同样不得含伤害维（本循环上界只到 WeaponSupport，故单列）
            Assert.DoesNotContain(SoulGrowthDim.DamagePct, SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal("form:weapon:dmg", ArchetypeRules.WeaponSourceDamage);
        }

        // ---------- 4. 移速例外：恒 10%（兽/Boss），不进池不成长 ----------

        [Fact]
        public void MoveSpeed_IsTenPercentForBeastAndBossAndZeroForWeapon_AtEveryLevel()
        {
            Assert.Equal(10f, SoulGrowthRules.MoveSpeedPctFor(SoulGrowthTemplate.BeastAgile), 4);
            Assert.Equal(10f, SoulGrowthRules.MoveSpeedPctFor(SoulGrowthTemplate.BossTank), 4);
            Assert.Equal(0f, SoulGrowthRules.MoveSpeedPctFor(SoulGrowthTemplate.WeaponMelee), 4);

            // 等级/成长率怎么变，移速都不变（不读 level、不受池影响）
            var huge = Defaults();
            huge.GrowthPerLevel = SoulGrowthRules.MaxGrowthPerLevel;
            foreach (int level in new[] { 1, 50, 100 })
            {
                SoulGrowthBonus b = SoulGrowthRules.Compute("B01", "beast", level, huge);
                Assert.Equal(10f, SoulGrowthRules.MoveSpeedPctFor(b.Template), 4);
                Assert.True(b.Pool > 10f, "池应随等级成长");
            }
        }

        // ---------- 5. 36 兽/Boss 逐魂模板归属枚举锁 ----------

        [Theory]
        // 敏攻：敏攻 / 敏攻冲锋 / 敏攻穿刺 / 火冲锋
        [InlineData("B01", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B03", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B10", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B12", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B16", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B18", SoulGrowthTemplate.BeastAgile)]
        [InlineData("B19", SoulGrowthTemplate.BeastAgile)]
        // 坦克
        [InlineData("B02", SoulGrowthTemplate.BeastTank)]
        [InlineData("B07", SoulGrowthTemplate.BeastTank)]
        [InlineData("B24", SoulGrowthTemplate.BeastTank)]
        [InlineData("B25", SoulGrowthTemplate.BeastTank)]
        [InlineData("B28", SoulGrowthTemplate.BeastTank)]
        // 坦克·大型（同坦克模板 + 额外甲）
        [InlineData("B08", SoulGrowthTemplate.BeastTank)]
        [InlineData("B11", SoulGrowthTemplate.BeastTank)]
        [InlineData("B17", SoulGrowthTemplate.BeastTank)]
        [InlineData("B27", SoulGrowthTemplate.BeastTank)]
        // 法伤
        [InlineData("B09", SoulGrowthTemplate.BeastCaster)]
        [InlineData("B14", SoulGrowthTemplate.BeastCaster)]
        [InlineData("B22", SoulGrowthTemplate.BeastCaster)]
        // 毒虫
        [InlineData("B06", SoulGrowthTemplate.BeastVenom)]
        [InlineData("B15", SoulGrowthTemplate.BeastVenom)]
        [InlineData("B21", SoulGrowthTemplate.BeastVenom)]
        [InlineData("B23", SoulGrowthTemplate.BeastVenom)]
        // 飞行 / 机动
        [InlineData("B13", SoulGrowthTemplate.BeastFlyer)]
        [InlineData("B26", SoulGrowthTemplate.BeastFlyer)]
        [InlineData("B04", SoulGrowthTemplate.BeastMobile)]
        // 显式微调
        [InlineData("B05", SoulGrowthTemplate.BeastFrostDragon)]
        [InlineData("B20", SoulGrowthTemplate.BeastGjall)]
        // Boss
        [InlineData("S01", SoulGrowthTemplate.BossAgile)]
        [InlineData("S06", SoulGrowthTemplate.BossAgile)]
        [InlineData("S02", SoulGrowthTemplate.BossTank)]
        [InlineData("S03", SoulGrowthTemplate.BossTank)]
        [InlineData("S08", SoulGrowthTemplate.BossTank)]
        [InlineData("S04", SoulGrowthTemplate.BossFlyer)]
        [InlineData("S05", SoulGrowthTemplate.BossCaster)]
        [InlineData("S07", SoulGrowthTemplate.BossCaster)]
        public void Template_EveryBeastAndBossSoulMapsToTheDesignedTemplate(string soulId, SoulGrowthTemplate expected)
        {
            string category = soulId.StartsWith("S", StringComparison.Ordinal) ? "boss" : "beast";
            Assert.Equal(expected, SoulGrowthRules.TemplateFor(soulId, category));
            // 与 CSV profile 列显式传入的结果必须一致（profile 是分配真源，ID 只是兜底）
            string profile = WuhunData.ById(soulId) != null ? WuhunData.ById(soulId).Profile : "";
            Assert.Equal(expected, SoulGrowthRules.TemplateFor(soulId, category, profile));
        }

        [Theory]
        [InlineData("W01", SoulGrowthTemplate.WeaponMelee)]
        [InlineData("W06", SoulGrowthTemplate.WeaponMelee)]
        [InlineData("W19", SoulGrowthTemplate.WeaponMelee)]
        [InlineData("W20", SoulGrowthTemplate.WeaponMelee)]
        [InlineData("W21", SoulGrowthTemplate.WeaponMelee)]
        [InlineData("W07", SoulGrowthTemplate.WeaponBow)]
        [InlineData("W08", SoulGrowthTemplate.WeaponBow)]
        [InlineData("W10", SoulGrowthTemplate.WeaponStaff)]
        [InlineData("W11", SoulGrowthTemplate.WeaponArmor)]
        [InlineData("W12", SoulGrowthTemplate.WeaponArmor)]
        // 尘拍板：W13 裤腿改走 WeaponArmorLegs（生命维→体力维），不再走 WeaponArmor
        [InlineData("W13", SoulGrowthTemplate.WeaponArmorLegs)]
        [InlineData("W18", SoulGrowthTemplate.WeaponShield)]
        [InlineData("W15", SoulGrowthTemplate.WeaponSupport)]
        [InlineData("W16", SoulGrowthTemplate.WeaponSupport)]
        [InlineData("W17", SoulGrowthTemplate.WeaponSupport)]
        [InlineData("W22", SoulGrowthTemplate.WeaponSupport)]
        public void Template_EveryWeaponSoulMapsToTheDesignedTemplate(string soulId, SoulGrowthTemplate expected)
        {
            Assert.Equal(expected, SoulGrowthRules.TemplateFor(soulId, "weapon"));
        }

        [Fact]
        public void Template_LargeBeastsAreExactlyTheFourBigOnes()
        {
            var large = new List<string>();
            for (int i = 1; i <= 28; i++)
            {
                string id = "B" + i.ToString("00");
                if (SoulGrowthRules.IsLargeBeast(id)) large.Add(id);
            }
            Assert.Equal(new[] { "B08", "B11", "B17", "B27" }, large.ToArray());
            // 与 BeastFormRules 的大体型判定同源（体形增幅与额外甲共用一份名单）
            foreach (string id in large) Assert.True(BeastFormRules.IsLargeBeast(id), id);
            Assert.False(BeastFormRules.IsLargeBeast("B02"));
        }

        [Fact]
        public void Template_MissingProfileFallsBackToIdTableAndUnknownIdsFallBackByCategory()
        {
            // profile 传空 = 走 ID 兜底表
            Assert.Equal(SoulGrowthTemplate.BeastAgile, SoulGrowthRules.TemplateFor("B16", "beast", ""));
            Assert.Equal(SoulGrowthTemplate.BeastTank, SoulGrowthRules.TemplateFor("B27", "beast", ""));
            Assert.Equal(SoulGrowthTemplate.BeastVenom, SoulGrowthRules.TemplateFor("B21", "beast", ""));
            Assert.Equal(SoulGrowthTemplate.BossFlyer, SoulGrowthRules.TemplateFor("S04", "boss", ""));
            // profile 写坏 + 未知 ID：按 category 兜底，绝不抛异常
            Assert.Equal(SoulGrowthTemplate.BeastAgile, SoulGrowthRules.TemplateFor("B99", "beast", "乱写"));
            Assert.Equal(SoulGrowthTemplate.BossAgile, SoulGrowthRules.TemplateFor("S99", "boss", "乱写"));
            // 器武魂未知 ID 按近战兜底（与 ClassicClassify 的口径一致）
            Assert.Equal(SoulGrowthTemplate.WeaponMelee, SoulGrowthRules.TemplateFor("W99", "weapon"));
        }

        // ---------- 6. 写入口径：维度集 / 源键 / 通道 / 显示名 ----------

        [Fact]
        public void WriteSpecs_WeaponKeysAllLiveInTheWeaponPrefixAndBeastKeysInTheBeastPrefix()
        {
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                var template = (SoulGrowthTemplate)i;
                IReadOnlyList<SoulGrowthWriteSpec> specs = SoulGrowthRules.WriteSpecs(template);
                Assert.NotEmpty(specs);

                string expectedPrefix = SoulGrowthRules.IsWeaponTemplate(template)
                    ? ArchetypeRules.WeaponSourcePrefix
                    : BeastFormRules.SourcePrefix;

                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (SoulGrowthWriteSpec spec in specs)
                {
                    Assert.StartsWith(expectedPrefix, spec.SourceKey);
                    Assert.True(seenKeys.Add(spec.SourceKey), template + " 维度源键重复：" + spec.SourceKey);
                    Assert.False(string.IsNullOrEmpty(spec.DisplayName), template + " 维度缺显示名");
                    Assert.Equal(SoulGrowthRules.StatFor(spec.Dim), spec.Stat);
                }
            }
        }

        [Fact]
        public void WriteSpecs_TenLedgerDimensionsMapToTheTenDesignedStats()
        {
            Assert.Equal(StatusStat.MaxHpFlat, SoulGrowthRules.StatFor(SoulGrowthDim.Hp));
            Assert.Equal(StatusStat.StaminaMax, SoulGrowthRules.StatFor(SoulGrowthDim.StaminaMax));
            Assert.Equal(StatusStat.SpiritMaxFlat, SoulGrowthRules.StatFor(SoulGrowthDim.SpiritMax));
            Assert.Equal(StatusStat.ArmorFlat, SoulGrowthRules.StatFor(SoulGrowthDim.Armor));
            Assert.Equal(StatusStat.DamagePct, SoulGrowthRules.StatFor(SoulGrowthDim.DamagePct));
            Assert.Equal(StatusStat.BlockValueFlat, SoulGrowthRules.StatFor(SoulGrowthDim.BlockValue));
            // 工单 07 红线延续：体力回复复用既有 StaminaRegen 乘率通道，绝不新建 StaminaRegenPct
            Assert.Equal(StatusStat.StaminaRegen, SoulGrowthRules.StatFor(SoulGrowthDim.StaminaRegen));
            Assert.Equal(StatusStat.SpiritRegenPct, SoulGrowthRules.StatFor(SoulGrowthDim.SpiritRegen));
            Assert.Equal(StatusStat.HpRegenPct, SoulGrowthRules.StatFor(SoulGrowthDim.HpRegen));
            // m8-flatmitigation：固定减伤维进账本，消费在受击管道步骤 1（不是武器字段通道）
            Assert.Equal(StatusStat.DamageTakenFlat, SoulGrowthRules.StatFor(SoulGrowthDim.DamageTakenFlat));
            Assert.True(SoulGrowthRules.IsLedgerDim(SoulGrowthDim.DamageTakenFlat));
        }

        [Fact]
        public void WriteSpecs_WeaponTemplatesNeverWriteSpiritRegenForBowAndNeverWriteStaminaForStaff()
        {
            // 弓弩的回复维 = 魂力回复：不得再出现体力回复键
            var bowDims = SoulGrowthRules.WriteSpecs(SoulGrowthTemplate.WeaponBow).Select(s => s.Dim).ToArray();
            Assert.Contains(SoulGrowthDim.SpiritRegen, bowDims);
            Assert.DoesNotContain(SoulGrowthDim.StaminaRegen, bowDims);

            // 法杖不写体力键（体力上限/体力回复都不该出现）
            var staffDims = SoulGrowthRules.WriteSpecs(SoulGrowthTemplate.WeaponStaff).Select(s => s.Dim).ToArray();
            Assert.DoesNotContain(SoulGrowthDim.StaminaMax, staffDims);
            Assert.DoesNotContain(SoulGrowthDim.StaminaRegen, staffDims);
            Assert.Contains(SoulGrowthDim.SpiritMax, staffDims);
            Assert.Contains(SoulGrowthDim.SpiritRegen, staffDims);

            // 盾必须写格挡维度（本波唯一使用 BlockValueFlat 的模板）
            var shieldDims = SoulGrowthRules.WriteSpecs(SoulGrowthTemplate.WeaponShield).Select(s => s.Dim).ToArray();
            Assert.Contains(SoulGrowthDim.BlockValue, shieldDims);
        }

        [Fact]
        public void WriteSpecs_DisplayNamesAreUniqueWithinEachSide()
        {
            var weaponNames = new HashSet<string>(StringComparer.Ordinal);
            var beastNames = new HashSet<string>(StringComparer.Ordinal);
            for (int d = 0; d < SoulGrowthRules.DimCount; d++)
            {
                var dim = (SoulGrowthDim)d;
                Assert.True(weaponNames.Add(ArchetypeRules.WeaponDisplayNameFor(dim)), "器武魂显示名重复：" + dim);
                Assert.True(beastNames.Add(BeastFormRules.BeastDisplayNameFor(dim)), "兽/Boss 显示名重复：" + dim);
            }
            // 10 维 + 弹反维（弹反维不进账本，但显示名仍须唯一，防默认分支碰撞）
            Assert.Equal(SoulGrowthRules.DimCount, weaponNames.Count);
            Assert.Equal(SoulGrowthRules.DimCount, beastNames.Count);
        }

        [Fact]
        public void WriteSpecs_SourceKeysAreDisjointFromClawAndTrueBodyPrefixes()
        {
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                foreach (SoulGrowthWriteSpec spec in SoulGrowthRules.WriteSpecs((SoulGrowthTemplate)i))
                {
                    Assert.False(spec.SourceKey.StartsWith(BeastFormRules.ClawSourcePrefix, StringComparison.Ordinal), spec.SourceKey);
                    Assert.False(spec.SourceKey.StartsWith(BeastFormRules.TrueBodySourcePrefix, StringComparison.Ordinal), spec.SourceKey);
                }
            }
        }

        [Fact]
        public void WriteSpecs_WeaponKeysMatchTheDocumentedNames()
        {
            // 简报 5.1 明确点名的四个新键（改名/换通道必须在源码锁下）
            Assert.Equal("form:weapon:spirit_max", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.SpiritMax));
            Assert.Equal("form:weapon:armor", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.Armor));
            Assert.Equal("form:weapon:hp", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.Hp));
            Assert.Equal("form:weapon:block", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.BlockValue));
            // m8-flatmitigation：固定减伤维的器侧源键（落在 form:weapon: 前缀内，按前缀整体撤销）
            Assert.Equal("form:weapon:dmg_taken_flat", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.DamageTakenFlat));
            Assert.Equal("form:weapon:dmg_taken_flat", ArchetypeRules.WeaponSourceDamageTakenFlat);
            // 兽侧永不使用本维 ⇒ 空串 fail-loud（ApplyBonusToLedger 整次拒写，不会写出「前缀本体」脏条目）
            Assert.Equal("", BeastFormRules.SourceKeyFor(SoulGrowthDim.DamageTakenFlat));
            // 兽/Boss 侧新键落在 form:beast: 前缀内
            Assert.Equal("form:beast:spirit", BeastFormRules.SourceKeyFor(SoulGrowthDim.SpiritMax));
            Assert.Equal("form:beast:hp", BeastFormRules.SourceKeyFor(SoulGrowthDim.Hp));
        }

        // ---------- 7. cfg 签名与 reconciler 守卫 ----------

        [Fact]
        public void Signature_ChangesWhenAnyPoolExchangeOrRatioValueChanges()
        {
            string baseSig = SoulGrowthRules.Signature(Defaults());
            Assert.False(string.IsNullOrEmpty(baseSig));

            var cases = new List<SoulGrowthConfig>
            {
                Mut(c => c.WeaponBasePoints = 11f),
                Mut(c => c.BeastBasePoints = 11f),
                Mut(c => c.BossBasePoints = 13f),
                Mut(c => c.LargeBeastExtraPoints = 3f),
                Mut(c => c.GrowthPerLevel = 0.03f),
                Mut(c => c.HpPerPoint = 11f),
                Mut(c => c.StaminaPerPoint = 7f),
                Mut(c => c.SpiritPerPoint = 5f),
                Mut(c => c.ArmorPerPoint = 6f),
                Mut(c => c.DamagePerPoint = 6f),
                Mut(c => c.BlockPerPoint = 9f),
                Mut(c => c.StaminaRegenPerPoint = 11f),
                Mut(c => c.SpiritRegenPerPoint = 11f),
                Mut(c => c.HpRegenPerPoint = 11f),
                Mut(c => c.ParryPerPoint = 0.06f),
                // m8-flatmitigation：固定减伤兑换率也必须进签名（漏了 ⇒ 改 cfg 不重算，端内「改了没反应」）
                Mut(c => c.DamageReductionPerPoint = 3f),
                Mut(c => c.NoParryBlockMultiplier = 1.6f),
                Mut(c => c.RatioWeaponMelee = "6:4"),
                Mut(c => c.RatioWeaponBow = "8:10:2"),
                Mut(c => c.RatioWeaponStaff = "6:4"),
                Mut(c => c.RatioWeaponArmor = "6:2:1:1"),
                Mut(c => c.RatioWeaponArmorLegs = "6:2:1:1"),
                Mut(c => c.RatioWeaponShield = "4:4:2:3"),
                Mut(c => c.RatioWeaponShieldParry = "4:2:2:4"),
                Mut(c => c.RatioWeaponSupport = "6:2:2"),
                Mut(c => c.RatioBeastAgile = "4:2:2:2"),
                Mut(c => c.RatioBeastTank = "4:4:1:1"),
                Mut(c => c.RatioBeastCaster = "5:1:3:1"),
                Mut(c => c.RatioBeastVenom = "4:2:2:2"),
                Mut(c => c.RatioBeastFlyer = "3:4:2:1"),
                Mut(c => c.RatioBeastMobile = "3:4:2:1"),
                Mut(c => c.RatioBeastFrostDragon = "4:2:3:1"),
                Mut(c => c.RatioBeastGjall = "3:3:2:2"),
                Mut(c => c.RatioBossAgile = "5:3:2:2"),
                Mut(c => c.RatioBossTank = "5:5:1:1"),
                Mut(c => c.RatioBossFlyer = "4:5:2:1"),
                Mut(c => c.RatioBossCaster = "4:4:3:1")
            };

            int index = 0;
            foreach (SoulGrowthConfig cfg in cases)
            {
                Assert.NotEqual(baseSig, SoulGrowthRules.Signature(cfg));
                index++;
            }
            // 37 键全部覆盖（5 池 + 11 兑换率 + 20 比例 + 1 盾底座格挡系数）
            Assert.Equal(37, index);
        }

        [Theory]
        // hasLast, lastLevel, lastRings, lastTier, lastSig, level, rings, tier, sig → expected
        [InlineData(false, 0, 0, 0, "", 5, 0, 0, "A", true)]        // 首次必算
        [InlineData(true, 10, 2, 3, "A", 10, 2, 3, "A", false)]     // 四输入全同：不重算
        [InlineData(true, 10, 2, 3, "A", 11, 2, 3, "A", true)]      // 升级
        [InlineData(true, 10, 2, 3, "A", 10, 3, 3, "A", true)]      // 吸环
        [InlineData(true, 10, 2, 3, "A", 10, 2, 3, "B", true)]      // cfg 变更
        // 底座变更（m8-shieldparry / Standards M3）：塔盾(3) ↔ 圆盾(0) 互换，等级/环数/cfg 全未变
        [InlineData(true, 10, 2, 3, "A", 10, 2, 0, "A", true)]      // 底座变更必须重算
        [InlineData(true, 10, 2, 0, "A", 10, 2, 12, "A", true)]     // 弹反底座内部换档也必须重算（prefab 换件）
        public void ShouldRecompute_OnlyFiresWhenAnInputActuallyChanged(
            bool hasLast, int lastLevel, int lastRings, int lastTier, string lastSig,
            int level, int rings, int tier, string sig, bool expected)
        {
            Assert.Equal(expected, SoulGrowthRules.ShouldRecompute(hasLast, lastLevel, lastRings, lastTier, lastSig, level, rings, tier, sig));
        }

        private static SoulGrowthConfig Mut(Action<SoulGrowthConfig> mutate)
        {
            var cfg = new SoulGrowthConfig();
            mutate(cfg);
            return cfg;
        }

        // ---------- 8. 格挡通道（简报 5.2 核实义务）----------

        [Fact]
        public void BlockValueFlat_ReducesIncomingDamageOnlyWhileBlocking()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = ArchetypeRules.WeaponSourceBlock,
                DisplayName = "开武魂·格挡",
                Stat = StatusStat.BlockValueFlat,
                Value = 240f,                      // 格挡值量级取百位（m8-flatmitigation 后实际弹反盾 200 / 无弹反盾 184.6；本用例只验通道线性）
                Duration = float.PositiveInfinity
            }, 0f);

            var packet = new IncomingDamagePacket { Blunt = 100f };
            var profile = new PlayerDefenseProfile();

            bool parried;
            float counter;
            IncomingDamagePacket blocking = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, profile, isBlocking: true, now: 1f, out parried, out counter);
            IncomingDamagePacket notBlocking = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                packet, ledger, profile, isBlocking: false, now: 1f, out parried, out counter);

            float expectedCut = 240f / (240f + 1000f);   // ≈ 0.19355
            Assert.Equal(100f * (1f - expectedCut), blocking.TotalDamage, 3);
            Assert.Equal(100f, notBlocking.TotalDamage, 3);
        }

        [Fact]
        public void BlockValueFlat_IsASeparateChannelFromTheSoulboundShieldBlockPower()
        {
            // 核实结论（如实登记）：form:weapon:block / form:beast:block 走的是 StatusLedger 的
            // BlockValueFlat 通道，由 CombatPipeline 步骤 4「格挡时减伤」消费；
            // **不写入**武魂盾的 sd.m_blockPower（那条仍由 ArchetypeRules.ShieldBlockPower 单价给值）。
            // 两条通道在受击链上先后相乘、互不重复计数，所以本波不新增 m_blockPower 消费点（见交付报告 advisory）。
            //
            // m8-shieldparry 补充：m_blockPower 现在还要再乘一道**底座系数**（无弹反底座 ×cfg 1.5 / 弹反底座 ×1.0），
            // 然后才是真身因子；本锁改成逐段断序，防「把底座系数乘到真身因子之后」这类顺序缺陷。
            string skillSystem = ReadSource("src", "SkillSystem.cs");
            Assert.Contains("sd.m_blockPower = ArchetypeRules.ShieldBlockPower(soul.Level, soul.RingsAbsorbed)", skillSystem);
            Assert.Contains("* SoulGrowthRules.ShieldBlockMultiplierFor(tierIndex, shieldConfig.NoParryBlockMultiplier)", skillSystem);
            Assert.Contains("* s_trueBodyWeaponFactor.BlockPowerMultiplier;", skillSystem);
            // 顺序锁：底座系数必须**先**乘、真身因子**后**乘（仅 Contains 拦不住两者对调，故比位置）。
            // 位置比较限定在 ApplySoulStats 的方法体内（Standards m5）：拿整份文件 IndexOf 会在
            // 该文件出现第二处同形片段（如注释/其它方法）时给出假绿或假红。
            string shieldBody = ExtractMethodBody(skillSystem, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)");
            int baseMulAt = shieldBody.IndexOf("* SoulGrowthRules.ShieldBlockMultiplierFor(tierIndex, shieldConfig.NoParryBlockMultiplier)", StringComparison.Ordinal);
            int trueBodyAt = shieldBody.IndexOf("* s_trueBodyWeaponFactor.BlockPowerMultiplier;", StringComparison.Ordinal);
            Assert.True(baseMulAt >= 0 && trueBodyAt > baseMulAt,
                "顺序错：真身因子必须在底座系数之后叠加（底座系数 @" + baseMulAt + " / 真身 @" + trueBodyAt + "）");
            // 底座系数不得写成加算（旧口径的“+ 真身”变体复活即红）
            Assert.DoesNotContain("m_blockPower = ArchetypeRules.ShieldBlockPower(soul.Level, soul.RingsAbsorbed) +", skillSystem);

            string pipeline = ReadSource("src", "Core", "CombatPipeline.cs");
            Assert.Contains("float blockVal = ledger.GetStat(StatusStat.BlockValueFlat, now, caps);", pipeline);
            Assert.Contains("float cut = Math.Clamp(blockVal / (blockVal + 1000f), 0f, 0.9f);", pipeline);
        }

        // ---------- 9. 缺陷①：SetMaxHealth 门禁 ----------

        [Theory]
        [InlineData(true, false, 0f, 0f, true)]     // 真身期
        [InlineData(false, true, 0f, 0f, true)]     // 兽附体期
        [InlineData(false, false, 25f, 0f, true)]   // 只有账本 MaxHpPct（真身/其它来源）
        [InlineData(false, false, 0f, 210f, true)]  // 只有账本 MaxHpFlat（器武魂甲/盾模板的定值血）
        [InlineData(false, false, 0f, 0f, false)]   // 什么都没加：不保护（保持原版行为）
        public void ShouldGuardSetMaxHealth_CoversWeaponFlatHpNotOnlyForms(
            bool trueBody, bool beastForm, float maxHpPct, float maxHpFlat, bool expected)
        {
            Assert.Equal(expected, CombatPipeline.ShouldGuardSetMaxHealth(trueBody, beastForm, maxHpPct, maxHpFlat));
        }

        [Fact]
        public void SourceLock_SetMaxHealthPatchUsesTheCoreGate()
        {
            string source = ReadSource("src", "MonsterYear.cs");
            string body = ExtractMethodBody(source, "static void Prefix(Character __instance, ref float __state)");
            Assert.Contains("CombatPipeline.ShouldGuardSetMaxHealth(", body);
            // 旧门禁形态（只看形态）不得复活
            Assert.DoesNotContain("soul.TrueBodyUntil <= Time.time && !BeastForm.Active", source);
        }

        // ---------- 10. 宿主源码锁：先清后写 / 剩余时长 / 定值血 / HasSoulbound / 三挂点 ----------

        [Fact]
        public void SourceLock_WeaponBonusClearsPrefixBeforeWritingAnything()
        {
            string source = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(source, "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)");

            // M8 护栏波（m8-vitalguard）：逐维循环已上提到 Core 单源 helper，宿主的「写」= 这一次调用；
            // 先清后写的顺序红线依旧：RemoveBySourcePrefix 必须排在 ApplyBonusToLedger 之前。
            int clear = body.IndexOf("soul.Ledger.RemoveBySourcePrefix(ArchetypeRules.WeaponSourcePrefix)", StringComparison.Ordinal);
            int firstWrite = body.IndexOf("SoulGrowthRules.ApplyBonusToLedger(", StringComparison.Ordinal);
            Assert.True(clear >= 0, "器武魂加值必须先按前缀清场");
            Assert.True(firstWrite > clear, "顺序红线：先清后写（否则切魂会残留旧维度条目）");
            // 定值血红线：器武魂侧不得再写 MaxHpPct
            Assert.DoesNotContain("StatusStat.MaxHpPct", body);
        }

        [Fact]
        public void SourceLock_BeastBonusWritesFlatHpAndNeverPercentageHp()
        {
            string source = ReadSource("src", "BeastForm.cs");
            string body = ExtractMethodBody(source, "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)");

            // M8 护栏波：逐维口径 + 写入门禁整体收进 Core 单源 helper（宿主不再自写 WriteSpecs 循环）
            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", body);
            Assert.Contains("BeastFormRules.BonusFor(", body);
            // 兽血量单一真源：form:beast:hp 必须走定值 MaxHpFlat，MaxHpPct 只在真身层
            Assert.DoesNotContain("StatusStat.MaxHpPct", body);
            Assert.DoesNotContain("ArchetypeVitalBonus", body);
        }

        [Fact]
        public void SourceLock_BeastRecomputePassesRemainingDurationNotFullDuration()
        {
            string source = ReadSource("src", "BeastForm.cs");
            string body = ExtractMethodBody(source, "public static void ReapplyBonus(Player player, SoulState soul, SoulGrowthConfig config)");

            int clear = body.IndexOf("RemoveBySourcePrefix(BeastFormRules.SourcePrefix)", StringComparison.Ordinal);
            int apply = body.IndexOf("ApplyBonus(player, soul, duration, config)", StringComparison.Ordinal);
            Assert.True(clear >= 0 && apply > clear, "重算必须先清 form:beast: 再写");

            // 剩余时长契约（M8 点数池清尾波升级）：实现**单源在 Core** `BeastFormRules.RemainingDuration`，
            // 宿主只允许留调用点。旧版只靠文本锁（Contains "EndsAt - Time.time"/"Math.Max(0f"）——找茬实证
            // 「表达式尾 +5f」这种变异仍含被锁子串 ⇒ 锁全绿而行为已错。现在禁内联表达式残留，数值由下面
            // RemainingDuration_* 直接断言。
            Assert.Contains("BeastFormRules.RemainingDuration(EndsAt, Time.time)", body);
            Assert.DoesNotContain("EndsAt - Time.time", body);
            Assert.DoesNotContain("Math.Max(0f", body);
            Assert.DoesNotContain("float.PositiveInfinity", body);
            Assert.DoesNotContain("CfgBeastFormSeconds", body);
        }

        // ---------- 10.1 剩余时长 Core 纯函数数值断言（找茬 A 变异的靶子）----------

        [Fact]
        public void RemainingDuration_ReturnsRemainingSecondsForTimedForm()
        {
            // 附体 20 秒，第 10 秒重算 ⇒ 剩余 10 秒（不是 20，不是 15）
            Assert.Equal(10f, BeastFormRules.RemainingDuration(20f, 10f), 4);
        }

        [Fact]
        public void RemainingDuration_PermanentFormMapsToPositiveInfinity()
        {
            Assert.True(float.IsPositiveInfinity(BeastFormRules.RemainingDuration(float.MaxValue, 10f)));
            // 开关式附体（cfg 持续=0）宿主就写 EndsAt = float.MaxValue；保证不会因时间推移变 0
            Assert.True(float.IsPositiveInfinity(BeastFormRules.RemainingDuration(float.MaxValue, 1e9f)));
        }

        [Fact]
        public void RemainingDuration_AlreadyExpiredClampsToZeroNeverNegative()
        {
            Assert.Equal(0f, BeastFormRules.RemainingDuration(5f, 10f), 4);
            Assert.Equal(0f, BeastFormRules.RemainingDuration(10f, 10f), 4);
        }

        [Fact]
        public void RemainingDuration_IsExactAndMonotoneAcrossTheWindow()
        {
            // 全程恒等：remaining(t) == endsAt - now（不允许任何附加偏移）
            for (float now = 0f; now <= 20f; now += 2.5f)
            {
                Assert.Equal(20f - now, BeastFormRules.RemainingDuration(20f, now), 4);
            }
            // 单调递减：now 越大剩余越少
            Assert.True(BeastFormRules.RemainingDuration(20f, 1f) > BeastFormRules.RemainingDuration(20f, 9f));
        }

        [Fact]
        public void SourceLock_RemainingDurationRecomputeDoesNotPushBackExpiry()
        {
            // 行为锁（不只是文本锁）：附体 20 秒时在 t=10 重算，到期时间必须仍是 20，而不是 30。
            const float start = 0f;
            const float endsAt = 20f;
            var ledger = new StatusLedger();
            var request = new StatusRequest
            {
                SourceKey = BeastFormRules.SourceHp,
                Stat = StatusStat.MaxHpFlat,
                Value = 60f
            };

            request.Duration = endsAt - start;
            ledger.Apply(request, start);

            const float now = 10f;
            float remaining = Math.Max(0f, endsAt - now);
            ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
            request.Duration = remaining;
            ledger.Apply(request, now);

            Assert.Equal(60f, ledger.GetStat(StatusStat.MaxHpFlat, 19.9f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, endsAt + 0.01f), 3);

            // 反证：若重算时错传「满时长」，条目会被推到 30 秒（本波明确禁止的回归）
            var wrong = new StatusLedger();
            request.Duration = endsAt - start;
            wrong.Apply(request, start);
            wrong.RemoveBySourcePrefix(BeastFormRules.SourcePrefix);
            request.Duration = endsAt - start;      // 错：满时长
            wrong.Apply(request, now);
            Assert.Equal(60f, wrong.GetStat(StatusStat.MaxHpFlat, endsAt + 0.01f), 3);
        }

        [Fact]
        public void SourceLock_RefreshKeepsHasSoulboundGateAndRecomputesClaws()
        {
            string source = ReadSource("src", "SkillSystem.cs");
            string body = ExtractMethodBody(source, "public static bool RefreshArchetypeVitals(SoulState soul, Player player, SoulGrowthConfig config)");

            Assert.Contains("if (HasSoulbound(player))", body);
            Assert.Contains("BeastForm.ReapplyBonus(player, soul, lockedConfig)", body);
            Assert.Contains("ApplyClawShared(soul, player, false)", body);
        }

        [Fact]
        public void SourceLock_ThreeHooksAreWiredAndReconcilerUsesItsOwnFields()
        {
            string root = ReadSource("src", "DouluoDalu.cs");
            string ring = ReadSource("src", "SoulRing.cs");
            string skill = ReadSource("src", "SkillSystem.cs");
            string passive = ReadSource("src", "PassiveRuntime.cs");

            // 挂点① 升级
            Assert.Contains("SkillSystem.RefreshArchetypeVitals(this, player)", root);
            // 挂点② 吸环
            Assert.Contains("SkillSystem.RefreshArchetypeVitals(soul, p)", ring);
            // 挂点③ 60 帧 reconciler
            Assert.Contains("SkillSystem.ReconcileArchetypeVitals(soul, player)", root);
            Assert.Contains("Time.frameCount % 60 == 0", root);

            // 守卫字段必须是一组新字段，禁复用体力被动通道的 LastAppliedStaminaBonus
            Assert.Contains("LastSoulGrowthSignature", passive);
            // m8-shieldparry / Standards M3：底座也进守卫（独立字段，禁复用其它守卫字段）
            Assert.Contains("LastSoulGrowthTier", passive);
            string reconciler = ExtractMethodBody(skill, "public static void ReconcileArchetypeVitals(SoulState soul, Player player)");
            Assert.Contains("SoulGrowthRules.ShouldRecompute(", reconciler);
            Assert.Contains("LastSoulGrowthSignature", reconciler);
            Assert.Contains("LastSoulGrowthTier", reconciler);
            // 实参：tier 必须真传进 ShouldRecompute（不是只取了变量不用）
            Assert.Contains("st.LastSoulGrowthTier", reconciler);
            Assert.Contains("int tier = SoulModels.EffectiveTier(soul)", reconciler);
            Assert.DoesNotContain("LastAppliedStaminaBonus", reconciler);
        }

        // ---------- 10.2 Duration 语义锁（找茬 B/C 变异的靶子）----------

        [Fact]
        public void SourceLock_WeaponEntriesArePermanentAndBeastEntriesUseRemainingDuration()
        {
            // 器侧：写账本只能走 Core 单源 helper，且器侧第 4 实参必须 float.PositiveInfinity（调用点锁）。
            string weapon = ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)");
            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", weapon);
            // 针串带闭括号钉死器侧实参（永久）：防「把 60f 填到同一位置」类变异绕过子串锁
            Assert.Contains(", float.PositiveInfinity, soul.SoulName, Time.time)", weapon);
            Assert.DoesNotContain("Duration = duration", weapon);
            // 写循环不得在宿主复活（复活 = 绕过 helper 的行为锁）
            Assert.DoesNotContain("soul.Ledger.Apply(", weapon);
            Assert.DoesNotContain("new StatusRequest", weapon);
            Assert.DoesNotContain("60f", weapon);

            // 兽侧：时长只能透传形参（= RemainingDuration 的产物），自身绝不硬编永久/硬编秒数
            string beast = ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)");
            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", beast);
            // 钉死第 4 实参就是形参 duration（不是字面量）
            Assert.Contains(", duration, soul.SoulName, Time.time)", beast);
            // 池内写入已全部进 helper ⇒ 体内剩下的唯一 StatusRequest 是移速例外条（恒 1 条），
            // 且它的 Duration 也只能透传形参；出现第二条就地红（防绕过 helper 的旁路写复活）。
            Assert.Equal(1, CountOf(beast, "new StatusRequest"));
            Assert.Equal(1, CountOf(beast, "Duration = duration"));
            Assert.DoesNotContain("float.PositiveInfinity", beast);
            // 硬编秒数不得复活（找茬 C 的形态：器侧写 60f）
            Assert.DoesNotContain("60f", beast);
        }

        // ---------- 10.3 账本写入门禁：0 / NaN / Inf 一律不写（找茬 D 变异的靶子）----------

        [Theory]
        [InlineData(0f, false)]
        [InlineData(-1f, false)]
        [InlineData(float.NaN, false)]
        [InlineData(float.PositiveInfinity, false)]
        [InlineData(float.NegativeInfinity, false)]
        [InlineData(0.0001f, true)]
        [InlineData(210f, true)]
        public void ShouldWriteDimension_RejectsZeroNanAndInfinity(float value, bool expected)
        {
            Assert.Equal(expected, SoulGrowthRules.ShouldWriteDimension(value));
        }

        [Fact]
        public void SourceLock_BothHostsUseTheSingleWriteGate()
        {
            // M8 护栏波升级：逐维写入门禁已整体收进 Core 单源 helper（SoulGrowthRules.ApplyBonusToLedger），
            // 宿主两侧只允许调 helper，不得再自行内联比较（N1 就是宿主内联 `value <= 0f` 放 NaN 进账本）；
            // helper 自身的门禁行为由下面 ApplyBonusToLedger_* 接生产代码直接断言。
            string weapon = StripLineComments(ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)"));
            string beast = StripLineComments(ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)"));

            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", weapon);
            Assert.Contains("SoulGrowthRules.ApplyBonusToLedger(", beast);
            // 宿主两侧不再持有池内写循环 ⇒ 不得复活内联跳过判据 / 不得旁路直写（剔注释后断，
            // 防「旧的 value <= 0f 写法挡不住 NaN」这类历史说明注释凑绿或假红）
            Assert.DoesNotContain("ShouldWriteDimension(value)", weapon);
            Assert.DoesNotContain("ShouldWriteDimension(value)", beast);
            Assert.DoesNotContain("value <= 0f", weapon);
            Assert.DoesNotContain("value < 0f", weapon);
            Assert.DoesNotContain("value <= 0f", beast);
            Assert.DoesNotContain("value < 0f", beast);
            Assert.DoesNotContain("WriteSpecs(", weapon);
            Assert.DoesNotContain("WriteSpecs(", beast);
        }

        [Fact]
        public void SourceLock_BothHostsReportHelperRejectionInsteadOfStayingSilent()
        {
            // helper 拒收（返回 -1）属于「账本零条目但玩法不报错」的静默失败形态，本仓教训：
            // 解析≠消费 / 写了没人调。两侧宿主必须接住返回值并留一条 LogError。
            string weapon = ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)");
            string beast = ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)");

            Assert.Contains("int written = SoulGrowthRules.ApplyBonusToLedger(", weapon);
            Assert.Contains("if (written < 0)", weapon);
            Assert.Contains("DouluoPlugin.Log.LogError", weapon);
            Assert.Contains("int written = SoulGrowthRules.ApplyBonusToLedger(", beast);
            Assert.Contains("if (written < 0)", beast);
            Assert.Contains("DouluoPlugin.Log.LogError", beast);
        }

        // ---------- 10.3.1 生产 helper 行为锁（m8-vitalguard：直接调 Core 的 ApplyBonusToLedger）----------
        // 旧版 Ledger_OnlyFinitePositiveDimensionsAreWritten 在测试里**复刻**宿主循环，复刻体跟生产代码各写各的
        // ⇒ 变异 D（跳过判据放宽）仅靠源码文本锁拦截。现在下列测试直接调生产 helper（宿主两侧也只剩这一次调用），
        // 变异 D / 变异 C 的红因均落在行为断言上。

        private static SoulGrowthBonus DirtyBonus(SoulGrowthTemplate template)
        {
            return new SoulGrowthBonus(
                maxHpFlat: 210f,            // 写
                staminaMax: 0f,             // 不写
                spiritMaxFlat: float.NaN,   // 不写（N1：NaN<=0 为 false，旧写法会写进去）
                armorFlat: float.PositiveInfinity, // 不写
                damagePct: 45f,             // 写
                blockValueFlat: float.NegativeInfinity,
                staminaRegenPct: 30f,
                spiritRegenPct: -1f,        // 不写（负向减益不得由点数池产生）
                hpRegenPct: 0f,
                parryBonus: float.NaN,     // 不写（弹反维本就不进账本，见 IsLedgerDim）
                damageTakenFlat: 0f,       // 不写（甲类/盾以外模板无本维）
                pool: 30f, template: template, level: 100, fallbackNote: "");
        }

        [Fact]
        public void Ledger_OnlyFinitePositiveDimensionsAreWritten()
        {
            // 行为锁（接生产 helper）：拿一个「故意脏」的 SoulGrowthBonus 走一遍 Core 写入入口，
            // 账本里必须只剩下有限正值那几条（0 / NaN / ±Inf 一律不写）。
            // 敏攻模板维度：伤害 / 体力上限 / 体力回复 / 生命 ⇒ 只看这四维（脏值分布见 DirtyBonus）。
            SoulGrowthBonus dirty = DirtyBonus(SoulGrowthTemplate.BeastAgile);
            Assert.Equal(45f, dirty.DamagePct, 3);

            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, dirty, BeastFormRules.SourcePrefix, float.PositiveInfinity, "测试武魂", 0f);

            Assert.Equal(3, written);   // 四维中只有伤害 45 / 体力回复 30 / 生命 210 写了；体力上限 0 跳过
            Assert.Equal(210f, ledger.GetStat(StatusStat.MaxHpFlat, 1f), 3);
            Assert.Equal(45f, ledger.GetStat(StatusStat.DamagePct, 1f), 3);
            Assert.Equal(30f, ledger.GetStat(StatusStat.StaminaRegen, 1f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.StaminaMax, 1f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.SpiritMaxFlat, 1f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ArmorFlat, 1f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.BlockValueFlat, 1f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.HpRegenPct, 1f), 3);
        }

        [Fact]
        public void ApplyBonusToLedger_WeaponSideEntriesArePermanent()
        {
            // 器侧行为锁：duration = PositiveInfinity ⇒ 条目必须永久（IsPermanent），不随时间过期。
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = SoulGrowthRules.Compute("W11", "weapon", 100, Defaults());
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, bonus, ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, "昊天锤", 1000f);

            Assert.True(written > 0, "器侧永久写入必须产生条目");
            // m8-flatmitigation：甲类模板改 5:3:1:1 ⇒ Lv100 生命维由 +210 变 +150（份额 5/10）
            Assert.Equal(150f, ledger.GetStat(StatusStat.MaxHpFlat, 1e6f), 3);      // 跳百万秒仍在 = 永久
            List<StatusHudEntry> hud = ledger.GetHudEntries(1001f);
            Assert.Equal(written, hud.Count);
            foreach (StatusHudEntry e in hud)
            {
                Assert.True(e.IsPermanent, "器侧条目不得限时：" + e.SourceKey);
                Assert.True(float.IsPositiveInfinity(e.RemainingSeconds), "器侧条目剩余时长必须 +∞");
                Assert.StartsWith(ArchetypeRules.WeaponSourcePrefix, e.SourceKey);
                Assert.Equal("昊天锤", e.SourceLabel);
            }
        }

        [Fact]
        public void ApplyBonusToLedger_WeaponSideRejectsFiniteDurationAndWritesNothing()
        {
            // 「器侧有限时长」必须整次拒写（变异 C 的行为靶子：宿主器侧实参改 60f / helper 永久保证被拆）。
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = SoulGrowthRules.Compute("W11", "weapon", 100, Defaults());
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, bonus, ArchetypeRules.WeaponSourcePrefix, 60f, "昊天锤", 1000f);

            Assert.Equal(-1, written);
            Assert.Empty(ledger.GetHudEntries(1001f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, 1001f), 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        [InlineData(float.NegativeInfinity)]
        public void ApplyBonusToLedger_WeaponSideRejectsEveryNonPermanentDuration(float duration)
        {
            // 器侧只认 +∞：任何非永久时长（包括 0 / 负 / NaN）一律整次拒写，不写半条。
            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, SoulGrowthRules.Compute("W01", "weapon", 100, Defaults()),
                ArchetypeRules.WeaponSourcePrefix, duration, "昊天锤", 10f);

            Assert.Equal(-1, written);
            Assert.Empty(ledger.GetHudEntries(11f));
        }

        [Fact]
        public void ApplyBonusToLedger_BeastSideEntriesExpireAtRemainingDuration()
        {
            // 兽侧行为锁：duration = 剩余时长 ⇒ 条目 ExpiresAt = now + 剩余，到期自动消失（不得变永久）。
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = SoulGrowthRules.Compute("B01", "beast", 100, Defaults());
            // 附体 20 秒、第 10 秒重算 ⇒ 剩余 10 秒（RemainingDuration 口径，这里直接传它的产物）
            float remaining = BeastFormRules.RemainingDuration(20f, 10f);
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, bonus, BeastFormRules.SourcePrefix, remaining, "风狼", 10f);

            Assert.True(written > 0, "兽侧写入必须产生条目");
            Assert.Equal(60f, ledger.GetStat(StatusStat.MaxHpFlat, 19.9f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, 20.01f), 3);
            foreach (StatusHudEntry e in ledger.GetHudEntries(11f))
            {
                Assert.False(e.IsPermanent, "兽侧限时条目不得被写成永久：" + e.SourceKey);
                Assert.Equal(9f, e.RemainingSeconds, 3);
                Assert.StartsWith(BeastFormRules.SourcePrefix, e.SourceKey);
            }
        }

        [Fact]
        public void ApplyBonusToLedger_BeastSidePermanentFormStaysPermanent()
        {
            // 开关式附体（cfg 持续 = 0）⇒ RemainingDuration 产出 +∞，条目依旧永久（零行为变化，只是把口径说明白）。
            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, SoulGrowthRules.Compute("B02", "beast", 100, Defaults()),
                BeastFormRules.SourcePrefix, BeastFormRules.RemainingDuration(float.MaxValue, 10f), "石甲熊", 10f);

            Assert.True(written > 0);
            Assert.Equal(150f, ledger.GetStat(StatusStat.MaxHpFlat, 1e6f), 3);
            foreach (StatusHudEntry e in ledger.GetHudEntries(1e5f))
            {
                Assert.True(e.IsPermanent, "永久附体条目必须 IsPermanent：" + e.SourceKey);
            }
        }

        [Fact]
        public void ApplyBonusToLedger_WritesEveryPositiveDimensionOfTheTemplate()
        {
            // 逐维完整性（新变异靶：helper 漏写某维）：20 模板 × 出厂 cfg 全部正值维必须一条不少地入库，
            // 且写入条数 = WriteSpecs 条数（器/兽两套前缀各验一遍）。
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                SoulGrowthTemplate template = (SoulGrowthTemplate)i;
                bool weapon = SoulGrowthRules.IsWeaponTemplate(template);
                string soulId = FirstSoulIdForTemplate(template);
                string category = weapon ? "weapon" : (SoulGrowthRules.IsBossTemplate(template) ? "boss" : "beast");
                SoulGrowthBonus bonus = SoulGrowthRules.Compute(soulId, category, 100, TemplateTier(template), Defaults());
                Assert.Equal(template, bonus.Template);   // 取样板确认（模板不同 ⇒ 条数期望不可比）

                IReadOnlyList<SoulGrowthWriteSpec> specs = SoulGrowthRules.WriteSpecs(template);
                int expected = 0;
                foreach (SoulGrowthWriteSpec spec in specs)
                {
                    if (SoulGrowthRules.ShouldWriteDimension(bonus.Value(spec.Dim))) expected++;
                }
                Assert.True(expected > 0, "模板 " + template + " 出厂 cfg 下应有正值维");

                var ledger = new StatusLedger();
                int written = SoulGrowthRules.ApplyBonusToLedger(
                    ledger, bonus,
                    weapon ? ArchetypeRules.WeaponSourcePrefix : BeastFormRules.SourcePrefix,
                    float.PositiveInfinity, soulId, 5f);

                Assert.Equal(expected, written);   // 漏写任何正值维 ⇒ 本行红
                // 出厂 cfg 下每个 spec 都应是正值维。m8-flatmitigation 前弹反盾有一个故意 0 比例的甲维要减掉；
                // 现在弹反盾模板已改 5:2:2:3（甲维下线、固定减伤维入），四个维全正值 ⇒ 不再有 0 比例维。
                // 仍保留显式减数形式（当前恒 0），一旦某个模板再出现故意 0 比例维，在这里加回。
                int zeroRatioSpecs = 0;
                Assert.Equal(specs.Count - zeroRatioSpecs, written);
                Assert.Equal(written, ledger.GetHudEntries(6f).Count);
            }
        }

        [Fact]
        public void ApplyBonusToLedger_RejectsForeignSourcePrefixAndWritesNothing()
        {
            // 前缀/模板串档（如器模板配 form:beast: 前缀）：条目会逃出宿主「按前缀整体撤销」，
            // 退形态后残留 ⇒ 整次拒写并返回 -1（绝不静默少写）。
            var weaponIntoBeastPrefix = new StatusLedger();
            int a = SoulGrowthRules.ApplyBonusToLedger(
                weaponIntoBeastPrefix, SoulGrowthRules.Compute("W11", "weapon", 100, Defaults()),
                BeastFormRules.SourcePrefix, float.PositiveInfinity, "昊天锤", 1f);
            Assert.Equal(-1, a);
            Assert.Empty(weaponIntoBeastPrefix.GetHudEntries(2f));

            var beastIntoWeaponPrefix = new StatusLedger();
            int b = SoulGrowthRules.ApplyBonusToLedger(
                beastIntoWeaponPrefix, SoulGrowthRules.Compute("B02", "beast", 100, Defaults()),
                ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, "石甲熊", 1f);
            Assert.Equal(-1, b);
            Assert.Empty(beastIntoWeaponPrefix.GetHudEntries(2f));

            // 非点数池前缀（真身/爪击/被动）也不得走本入口
            var other = new StatusLedger();
            Assert.Equal(-1, SoulGrowthRules.ApplyBonusToLedger(
                other, SoulGrowthRules.Compute("B02", "beast", 100, Defaults()),
                BeastFormRules.TrueBodySourcePrefix, float.PositiveInfinity, "石甲熊", 1f));
            Assert.Equal(-1, SoulGrowthRules.ApplyBonusToLedger(
                other, SoulGrowthRules.Compute("B02", "beast", 100, Defaults()),
                "", float.PositiveInfinity, "石甲熊", 1f));
            Assert.Empty(other.GetHudEntries(2f));
        }

        [Fact]
        public void ApplyBonusToLedger_NeverTouchesMoveSpeedOrForeignPrefixes()
        {
            // helper 不管移速（恒 10% 的写入留在宿主）也不得误伤其它前缀：
            // 真身/爪击/移速条目在 helper 调用前后必须原样存在。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.SourceMove, Stat = StatusStat.MoveSpeedPct, Value = 10f, Duration = float.PositiveInfinity }, 0f);
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.TrueBodySourceDamage, Stat = StatusStat.DamagePct, Value = 50f, Duration = float.PositiveInfinity }, 0f);
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.ClawSourceDamage, Stat = StatusStat.DamagePct, Value = 30f, Duration = 30f }, 0f);

            SoulGrowthRules.ApplyBonusToLedger(
                ledger, SoulGrowthRules.Compute("B01", "beast", 100, Defaults()),
                BeastFormRules.SourcePrefix, float.PositiveInfinity, "风狼", 1f);

            Assert.Equal(10f, ledger.GetStat(StatusStat.MoveSpeedPct, 2f), 3);   // 不是 helper 写的
            Assert.Equal(125f, ledger.GetStat(StatusStat.DamagePct, 2f), 3);     // 池伤 45 + 真身 50 + 爪 30（真身/爪未被改）
            string keys = string.Join("|", ledger.GetHudEntries(2f).Select(e => e.SourceKey));
            Assert.Equal(1, CountOf(keys, BeastFormRules.TrueBodySourceDamage));
            Assert.Equal(1, CountOf(keys, BeastFormRules.ClawSourceDamage));
            Assert.Equal(1, CountOf(keys, BeastFormRules.SourceMove));           // 移速仍只有宿主写的这一条
        }

        [Fact]
        public void ApplyBonusToLedger_AllNineDimensionsDirty_WritesNothingForEveryTemplate()
        {
            // 比 10.3.1 单模板脏值更严：把 11 维整排全部改成脏值（0/NaN/±Inf/负轮换），
            // 对 20 个模板逐个跑 ⇒ helper 必须一条不写（0），不得出现 +0 格或非有限值入库。
            // 变异 D 类（判据放宽）在任何模板下都会立刻红。
            float[] dirtyCycle = new float[]
            {
                0f, float.NaN, float.PositiveInfinity, -1f, 0f, float.NegativeInfinity, float.NaN, 0f, -0.5f, float.NaN,
                0f   // 第 11 项 = 固定减伤维（m8-flatmitigation）
            };
            for (int t = 0; t < SoulGrowthRules.TemplateCount; t++)
            {
                SoulGrowthTemplate template = (SoulGrowthTemplate)t;
                var allDirty = new SoulGrowthBonus(
                    maxHpFlat: dirtyCycle[0], staminaMax: dirtyCycle[1], spiritMaxFlat: dirtyCycle[2],
                    armorFlat: dirtyCycle[3], damagePct: dirtyCycle[4], blockValueFlat: dirtyCycle[5],
                    staminaRegenPct: dirtyCycle[6], spiritRegenPct: dirtyCycle[7], hpRegenPct: dirtyCycle[8],
                    parryBonus: dirtyCycle[9], damageTakenFlat: dirtyCycle[10],
                    pool: 30f, template: template, level: 100, fallbackNote: "");

                bool weapon = SoulGrowthRules.IsWeaponTemplate(template);
                var ledger = new StatusLedger();
                int written = SoulGrowthRules.ApplyBonusToLedger(
                    ledger, allDirty,
                    weapon ? ArchetypeRules.WeaponSourcePrefix : BeastFormRules.SourcePrefix,
                    float.PositiveInfinity, "脏值测试", 0f);

                Assert.Equal(0, written);   // 模板 " + template + " 下任一维被写入 ⇒ 门禁被放宽
                Assert.Empty(ledger.GetHudEntries(1f));
            }
        }

        // 每个模板取一个代取表代代表魂 ID（走 Compute 真实路径，不手拼 bonus）
        private static string FirstSoulIdForTemplate(SoulGrowthTemplate template)
        {
            // 盾的两个模板同属 W18，分派只看**底座**：因此代表魂都是 W18，靠 TemplateTier 区分模板。
            if (template == SoulGrowthTemplate.WeaponShield || template == SoulGrowthTemplate.WeaponShieldParry)
                return SoulGrowthRules.ShieldSoulId;

            string[] ids = new[]
            {
                "W01", "W07", "W10", "W11", "W13", "W18", "W15",
                "B01", "B02", "B09", "B06", "B13", "B04", "B05", "B20",
                "S01", "S02", "S04", "S05"
            };
            foreach (string id in ids)
            {
                if (SoulGrowthRules.TemplateFor(id, id.StartsWith("W") ? "weapon" : (id.StartsWith("S") ? "boss" : "beast")) == template)
                    return id;
            }
            Assert.Fail("找不到模板 " + template + " 的代表魂 ID（模板表新增时需同步本表）");
            return "";
        }

        // 与 FirstSoulIdForTemplate 配套：盾要拿特定底座才能命中特定模板。
        //   WeaponShieldParry ⇒ 0 档（ShieldWood，弹反底座）；WeaponShield ⇒ 3 档（ShieldBoneTower 骨塔盾，无弹反底座）。
        //   其余模板底座无关，恒 0。
        private static int TemplateTier(SoulGrowthTemplate template)
        {
            if (template == SoulGrowthTemplate.WeaponShieldParry) return 0;
            if (template == SoulGrowthTemplate.WeaponShield) return 3;
            return 0;
        }

        // ---------- 10.3.2 宿主调用点参数接入生产 helper 的行为锁（变异 C 的「行为红」入口）----------

        [Fact]
        public void HostWeaponCallSiteDurationStillWritesPermanentEntriesThroughProductionHelper()
        {
            // 从宿主源码里取出真实传入的 duration 实参，再把这个值**真的喂给生产 helper**，
            // 先验行为（有条目 + 全永久），再验口径。器侧实参改成 60f（变异 C）⇒ 行为断言先红。
            string weapon = StripLineComments(ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)"));
            float hostDuration = ParseLedgerCallDuration(weapon, "器武魂 ApplyArchetypeWeaponBonus");
            string hostPrefix = ParseLedgerCallArg(weapon, 2, "器武魂 ApplyArchetypeWeaponBonus");

            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, SoulGrowthRules.Compute("W11", "weapon", 100, Defaults()),
                ArchetypeRules.WeaponSourcePrefix, hostDuration, "昊天锤", 100f);

            // 行为断言（变异 C 的红因就落在本行）：宿主实参真喂进去必须写得出条目
            Assert.True(written > 0, "器侧调用点传入的 duration 得不出永久加值（helper 拒收）：written=" + written);
            Assert.NotEmpty(ledger.GetHudEntries(101f));
            foreach (StatusHudEntry e in ledger.GetHudEntries(1e7f))
            {
                Assert.True(e.IsPermanent, "器侧条目变限时（宿主实参不再是永久）：" + e.SourceKey);
            }
            Assert.Equal(150f, ledger.GetStat(StatusStat.MaxHpFlat, 1e7f), 3);

            // 口径断言（与上面行为锁同义，仅为了让失败原因可读）
            Assert.Equal(float.PositiveInfinity, hostDuration);
            Assert.Equal("ArchetypeRules.WeaponSourcePrefix", hostPrefix);
        }

        [Fact]
        public void HostBeastCallSiteDurationStillWritesRemainingBoundedEntriesThroughProductionHelper()
        {
            // 兽侧：调用点只能透传形参 duration（= RemainingDuration 产物）；把它当作「剩余 10 秒」真喂进
            // 生产 helper，断言条目按时到期（改永久或改成硬编秒数都会在此红）。
            string beast = StripLineComments(ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)"));
            string durationArg = ParseLedgerCallArg(beast, 3, "附体 ApplyBonus");
            string hostPrefix = ParseLedgerCallArg(beast, 2, "附体 ApplyBonus");

            Assert.Equal("duration", durationArg);                          // 必须是形参，不得是字面量
            Assert.Equal("BeastFormRules.SourcePrefix", hostPrefix);

            var ledger = new StatusLedger();
            int written = SoulGrowthRules.ApplyBonusToLedger(
                ledger, SoulGrowthRules.Compute("B01", "beast", 100, Defaults()),
                BeastFormRules.SourcePrefix, BeastFormRules.RemainingDuration(20f, 10f), "风狼", 10f);

            Assert.True(written > 0);
            Assert.Equal(60f, ledger.GetStat(StatusStat.MaxHpFlat, 19.9f), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, 20.01f), 3);   // 若宿主改传永久，本行红
        }

        [Fact]
        public void SourceLock_ConfigBindsEverySoulGrowthKeyUnderItsOwnSection()
        {
            string root = ReadSource("src", "DouluoDalu.cs");
            int bindMethod = root.IndexOf("private void BindSoulGrowthConfig()", StringComparison.Ordinal);
            Assert.True(bindMethod >= 0, "缺少 [武魂成长] 绑定方法");
            string body = ExtractMethodBody(root, "private void BindSoulGrowthConfig()");

            // 节名必须逐条写字符串字面量：两张 ConfigLocalizationRules 源码锁（正向「每条 Bind 被映射覆盖」/
            // 反向「映射每条被 Bind」）都只认字面量，用 const 变量传节名会把 36 条 Bind 全变成锁的盲区。
            Assert.DoesNotContain("const string Section", body);
            Assert.Equal(37, CountOf(body, "BindRule(\"武魂成长\", \"") );

            // 5 个池键 + 11 个兑换率/底座系数键（逐条字面量；11 = 10 维 + 弹反，底座系数单列）
            foreach (string key in new[]
            {
                "器武魂基础点数", "兽基础点数", "Boss基础点数", "大型兽额外点数", "每级成长率",
                "生命兑换率", "体力兑换率", "魂力兑换率", "护甲兑换率", "伤害兑换率", "格挡兑换率",
                "体力回复兑换率", "魂力回复兑换率", "生命回复兑换率",
                "弹反兑换率", "无弹反底座格挡系数",
                // m8-flatmitigation：固定减伤兑换率（新键）
                "减伤兑换率"
            })
            {
                Assert.Contains("BindRule(\"武魂成长\", \"" + key + "\"", body);
            }

            // 20 个比例键：字面量键名 + 默认值来自 Core 单源（防宿主再抄一份比例串）；
            // 循环上界用 SoulGrowthRules.TemplateCount（单源）而不是硬编码 —— 模板追加时本锁自动跟上。
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                var template = (SoulGrowthTemplate)i;
                string key = SoulGrowthRules.CfgKeyFor(template);
                Assert.Contains("BindRule(\"武魂成长\", \"" + key + "\", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate."
                    + template + ")", body);
            }

            // 池/兑换率默认值也全部来自 Core 常量（不写第二份数字）
            foreach (string constant in new[]
            {
                "SoulGrowthRules.DefaultWeaponBasePoints", "SoulGrowthRules.DefaultBeastBasePoints",
                "SoulGrowthRules.DefaultBossBasePoints", "SoulGrowthRules.DefaultLargeBeastExtraPoints",
                "SoulGrowthRules.DefaultGrowthPerLevel", "SoulGrowthRules.DefaultHpPerPoint",
                "SoulGrowthRules.DefaultStaminaPerPoint", "SoulGrowthRules.DefaultSpiritPerPoint",
                "SoulGrowthRules.DefaultArmorPerPoint", "SoulGrowthRules.DefaultDamagePerPoint",
                "SoulGrowthRules.DefaultBlockPerPoint", "SoulGrowthRules.DefaultStaminaRegenPerPoint",
                "SoulGrowthRules.DefaultSpiritRegenPerPoint", "SoulGrowthRules.DefaultHpRegenPerPoint",
                "SoulGrowthRules.DefaultParryPerPoint", "SoulGrowthRules.DefaultNoParryBlockMultiplier",
                // m8-flatmitigation
                "SoulGrowthRules.DefaultDamageReductionPerPoint"
            })
            {
                Assert.Contains(constant, body);
            }

            // 旧「两份默认值」形态不得复活：宿主不再 new SoulGrowthConfig() 当默认值源
            Assert.DoesNotContain("new SoulGrowthConfig()", body);
            // 不塞进 [武魂武器] 节（简报 5.4 红线）
            Assert.DoesNotContain("\"武魂武器\", \"比例", body);
        }

        [Fact]
        public void SourceLock_RatioReadPassesRawStringToCoreInsteadOfSilentDefault()
        {
            string root = ReadSource("src", "DouluoDalu.cs");
            string body = ExtractMethodBody(root, "private static string ReadStringEntry(SoulGrowthTemplate template)");

            // 空串/非法串必须原样交给 Core（ParseRatios 走「整串回退+告警」），宿主不得再静默回落默认
            Assert.Contains("entry.Value ?? \"\"", body);
            Assert.DoesNotContain("fallback", body);
        }

        [Fact]
        public void SourceLock_TemplateForDoesNotSwallowExceptions()
        {
            string source = ReadSource("src", "Core", "SoulGrowthRules.cs");
            string body = StripLineComments(ExtractMethodBody(source, "public static SoulGrowthTemplate TemplateFor(string soulId, string category)"));
            // 与仓内另三处 Core 调 WuhunData.ById 同口径：Core 不得堆吞异常的口子（dev Gate b 也会棘轮）。
            // 先剔注释再断：方法注释里会写「不包 try/catch」这句话，直接 Contains("catch") 会误命中注释。
            Assert.DoesNotContain("catch", body);
            Assert.Contains("WuhunData.ById", body);
        }

        [Fact]
        public void SourceLock_SoulGrowthGroupNeverWritesRealNumbersInHost()
        {
            // M8 护栏波升级（简报第 5 项）：旧版黑名单只抽样 5 个锚点实数（126f/210f/0.02f/150f），
            // 换个未抽样的数字就能绕过 ⇒ 改为**正向扫描**：宿主写入方法体内不得出现任何 float 字面量，
            // 白名单仅 0f / 1f 与 Math.Max(0f（哨兵/钳零用途）。先剔注释再扫：方法注释里引用
            // 「float.PositiveInfinity」「value <= 0f」等历史说明不得凑绿/假红（PositiveInfinity 不是
            // 字面量，正则不命中）。
            AssertNoForeignFloatLiterals(
                ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                    "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)"),
                "SkillSystem.ApplyArchetypeWeaponBonus");
            AssertNoForeignFloatLiterals(
                ExtractMethodBody(ReadSource("src", "BeastForm.cs"),
                    "private static void ApplyBonus(Player player, SoulState soul, float duration, SoulGrowthConfig config)"),
                "BeastForm.ApplyBonus");
        }

        // 正向扫描：剔注释后抓出方法体内全部 float 字面量（后缀 f / F，含 1e30f 类指数形），
        // 白名单之外一律红（报告携带违规串，失败原因可读）。
        private static void AssertNoForeignFloatLiterals(string methodBody, string label)
        {
            string code = StripLineComments(methodBody);
            // 前置 (?<![0-9A-Za-z_.]) 避免命中标识符尾部（如 dd_icon2f / xxx1f）；后缀同理。
            var matches = Regex.Matches(code, @"(?<![0-9A-Za-z_.])(\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)f(?![0-9A-Za-z_.])");
            var offenders = new List<string>();
            foreach (Match m in matches)
            {
                string literal = m.Groups[1].Value + "f";
                if (literal == "0f" || literal == "1f") continue;                    // 白名单：哨兵/单位元
                int before = code.LastIndexOf("Math.Max(", m.Index, StringComparison.Ordinal);
                if (before >= 0 && before + "Math.Max(".Length == m.Index) continue;  // 白名单：Math.Max(0f 钳零
                offenders.Add(literal + " @" + m.Index);
            }
            Assert.True(offenders.Count == 0,
                label + " 宿主方法体内出现白名单（0f/1f/Math.Max(0f）之外的 float 字面量："
                + string.Join(", ", offenders) + " —— 点数池实数单源在 Core，宿主散写必漂移");
        }

        // ---------- 10.4 N1：NaN / 溢出不得静默入库（比例解析 + 宿主跳过判据）----------

        [Fact]
        public void Parse_RatioSumOverflowFallsBackWithReason()
        {
            // "3.4e38:3.4e38"：单项各自有限（3.4e38 < float.MaxValue），但总和 6.8e38 = +Inf。
            // 旧实现会带着 Inf 总和去归一化 ⇒ 各维 = 0×Inf = NaN 静默写账本。
            SoulRatioParseResult r = SoulGrowthRules.ParseRatios("3.4e38:3.4e38", SoulGrowthTemplate.WeaponMelee);
            Assert.True(r.UsedFallback, "总和溢出必须整串回退默认（禁静默失败）");
            Assert.Contains("总和溢出", r.Reason);
            Assert.Equal(new[] { 7f, 3f }, r.Ratios);
        }

        [Fact]
        public void Compute_OverflowRatioNeverProducesNanOrInfinity()
        {
            var cfg = Defaults();
            cfg.RatioWeaponMelee = "3.4e38:3.4e38";
            SoulGrowthBonus b = SoulGrowthRules.Compute("W01", "weapon", 100, cfg);

            Assert.Contains("总和溢出", b.FallbackNote);
            // 回退到 7:3 后锚点值原样
            Assert.Equal(126f, b.StaminaMax, 3);
            Assert.Equal(90f, b.StaminaRegenPct, 3);
            foreach (SoulGrowthDim dim in Enum.GetValues(typeof(SoulGrowthDim)))
            {
                float v = b.Value(dim);
                Assert.False(float.IsNaN(v), "维度 " + dim + " 输出 NaN");
                Assert.False(float.IsInfinity(v), "维度 " + dim + " 输出无穷");
            }
        }

        [Fact]
        public void Compute_ExtremePoolAndRatesStayFiniteAfterClamping()
        {
            // 手改 3.4e38 的点数与兑换率：上钳 1000 后输出必须全是有限值（账本不得收到 Inf）
            var cfg = Defaults();
            cfg.WeaponBasePoints = 3.4e38f;
            cfg.HpPerPoint = 3.4e38f;
            cfg.StaminaPerPoint = 1e30f;
            SoulGrowthBonus b = SoulGrowthRules.Compute("W11", "weapon", 100, cfg);

            Assert.False(float.IsInfinity(b.MaxHpFlat));
            Assert.False(float.IsInfinity(b.ArmorFlat));
            Assert.False(float.IsNaN(b.MaxHpFlat));
            Assert.True(b.MaxHpFlat > 0f);
        }

        [Fact]
        public void ShouldGuardSetMaxHealth_TreatsNanAsNoBonus()
        {
            // NaN>0 天然为 false（不是有加成）——补断言钉住，防将来改成 <0 判据时把 NaN 当加成
            Assert.False(CombatPipeline.ShouldGuardSetMaxHealth(false, false, float.NaN, float.NaN));
            Assert.False(CombatPipeline.ShouldGuardSetMaxHealth(false, false, float.NaN, 0f));
        }

        // ---------- 10.5 N2：点池/兑换率上钳 [0, 1000] ----------

        [Theory]
        [InlineData(3.4e38f, 1000f)]
        [InlineData(1e30f, 1000f)]
        [InlineData(1001f, 1000f)]
        [InlineData(1000f, 1000f)]
        [InlineData(-5f, 0f)]
        [InlineData(0f, 0f)]
        public void Sanitize_ClampsBasePointsAndExchangeRatesIntoZeroToThousand(float raw, float expected)
        {
            var cfg = new SoulGrowthConfig();
            cfg.WeaponBasePoints = raw;
            cfg.HpPerPoint = raw;
            cfg.LargeBeastExtraPoints = raw;

            SoulGrowthConfig s = cfg.Sanitized();
            Assert.Equal(expected, s.WeaponBasePoints, 4);
            Assert.Equal(expected, s.HpPerPoint, 4);
            Assert.Equal(expected, s.LargeBeastExtraPoints, 4);
        }

        [Fact]
        public void Sanitize_NanAndInfinityFallBackToFactoryDefaults()
        {
            var cfg = new SoulGrowthConfig
            {
                WeaponBasePoints = float.NaN,
                BeastBasePoints = float.PositiveInfinity,
                BossBasePoints = float.NaN,
                StaminaPerPoint = float.PositiveInfinity
            };
            SoulGrowthConfig s = cfg.Sanitized();
            Assert.Equal(SoulGrowthRules.DefaultWeaponBasePoints, s.WeaponBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultBeastBasePoints, s.BeastBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultBossBasePoints, s.BossBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultStaminaPerPoint, s.StaminaPerPoint, 6);
        }

        [Fact]
        public void Sanitize_UpperClampLeavesFactoryDefaultsUntouched()
        {
            // 上钳不得误伤出厂值（10/12/0.02 全在 [0,1000] 内）——这是「22 行×9 维=198 格锚点零回归」的护栏
            SoulGrowthConfig s = new SoulGrowthConfig().Sanitized();
            Assert.Equal(SoulGrowthRules.DefaultWeaponBasePoints, s.WeaponBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultBossBasePoints, s.BossBasePoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultLargeBeastExtraPoints, s.LargeBeastExtraPoints, 6);
            Assert.Equal(SoulGrowthRules.DefaultHpPerPoint, s.HpPerPoint, 6);
            Assert.Equal(SoulGrowthRules.DefaultHpRegenPerPoint, s.HpRegenPerPoint, 6);
            Assert.True(SoulGrowthRules.MaxConfigMagnitude >= SoulGrowthRules.DefaultLargeBeastExtraPoints);
        }

        // ---------- 10.6 N5：退世界复位清单必须盖住 reconciler 四个守卫快照 ----------

        [Fact]
        public void SourceLock_ResetOnExitWorldClearsSoulGrowthGuardSnapshot()
        {
            string body = ExtractMethodBody(ReadSource("src", "PassiveRuntime.cs"), "public static void ResetOnExitWorld()");

            // 漏清 HasSoulGrowthSignature 的后果：换世界后同等级同 cfg ⇒ 签名不变 ⇒ 永不重算
            Assert.Contains("st.HasSoulGrowthSignature = false", body);
            Assert.Contains("st.LastSoulGrowthLevel = 0", body);
            Assert.Contains("st.LastSoulGrowthRings = 0", body);
            Assert.Contains("st.LastSoulGrowthTier = 0", body);     // m8-shieldparry / Standards M3
            Assert.Contains("st.LastSoulGrowthSignature = \"\"", body);
        }

        // ---------- 10b. 盾弹反分化波（m8-shieldparry，2026-12-02 尘拍板）----------
        // 底座 = 觉醒时随机定死（SoulModels.ModelTier），不随等级变 ⇒ 弹反能力终生固定。
        // 下列测试逐档锁 14 档分组与 prefab 名的对应关系，两边（分类名单 / 档位表）漂移任一边立红。

        [Fact]
        public void ShieldBase_SplitsTheFourteenTiersIntoParryTenAndNoParryFour()
        {
            string[] tiers = SoulWeaponTiers.WeaponFor("W18");
            Assert.NotNull(tiers);
            Assert.Equal(14, tiers.Length);

            // **全表锁（Standards M4）**：W18 十四档 prefab 名逐格写死，并要求与 SoulWeaponTiers 完全相等。
            // 换档 / 换序 / 加档都必须同时改这里（人工两处），不可能静默漂移。
            string[] expectedTiers =
            {
                "ShieldWood",            // 0
                "ShieldBanded",          // 1
                "ShieldBronzeBuckler",   // 2  buckler 2.5
                "ShieldBoneTower",       // 3  骨塔盾（无弹反；2026-12-02 由铁方盾换入）
                "ShieldIronBuckler",     // 4  buckler 2.5
                "ShieldIronTower",       // 5  铁塔盾（无弹反）
                "ShieldSilver",          // 6
                "ShieldBlackmetal",      // 7
                "ShieldBlackmetalTower", // 8  黑金属塔盾（无弹反）
                "ShieldSerpentscale",    // 9  蛇鳞盾（无弹反）
                "ShieldCarapace",        // 10
                "ShieldCarapaceBuckler", // 11 buckler 2.5
                "ShieldFlametal",        // 12
                "ShieldGold"             // 13
            };
            Assert.Equal(expectedTiers, tiers);

            // 逐档分类布尔：**白名单 fail-closed** 口径 —— 只有 10 个可弹反 prefab 为 true。
            bool[] expectedParry =
            {
                true,  // 0 ShieldWood
                true,  // 1 ShieldBanded
                true,  // 2 ShieldBronzeBuckler
                false, // 3 ShieldBoneTower   ← 骨塔盾（无弹反）
                true,  // 4 ShieldIronBuckler
                false, // 5 ShieldIronTower   ← 塔盾（无弹反）
                true,  // 6 ShieldSilver
                true,  // 7 ShieldBlackmetal
                false, // 8 ShieldBlackmetalTower（无弹反）
                false, // 9 ShieldSerpentscale   （无弹反）
                true,  // 10 ShieldCarapace
                true,  // 11 ShieldCarapaceBuckler
                true,  // 12 ShieldFlametal
                true   // 13 ShieldGold
            };
            Assert.Equal(tiers.Length, expectedParry.Length);

            int parry = 0, noParry = 0;
            for (int i = 0; i < tiers.Length; i++)
            {
                Assert.Equal(expectedParry[i], SoulGrowthRules.ShieldBaseIsParry(i));
                if (expectedParry[i]) parry++; else noParry++;
            }
            Assert.Equal(10, parry);
            Assert.Equal(4, noParry);
        }

        [Fact]
        public void ShieldBase_UnknownOrOutOfRangeTierFallsBackToNoParry()
        {
            // 保守方向：不知道底座 / 越界 ⇒ 当无弹反底座（宁可少给弹反，绝不把塔盾静默变成弹反盾）
            Assert.False(SoulGrowthRules.ShieldBaseIsParry(SoulGrowthRules.UnknownTierIndex));
            Assert.False(SoulGrowthRules.ShieldBaseIsParry(-7));
            Assert.False(SoulGrowthRules.ShieldBaseIsParry(14));
            Assert.False(SoulGrowthRules.ShieldBaseIsParry(9999));
        }

        [Fact]
        public void ShieldTemplate_SplitsByBaseCategory()
        {
            // 弹反底座 ⇒ 4 维 5:2:2:3（甲维下线、固定减伤维入、弹反维保留）
            Assert.Equal(SoulGrowthTemplate.WeaponShieldParry, SoulGrowthRules.ShieldTemplateFor(0));
            SoulGrowthDim[] parryDims = SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponShieldParry);
            Assert.Equal(new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.BlockValue, SoulGrowthDim.Parry }, parryDims);
            Assert.Equal("5:2:2:3", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShieldParry));

            // 无弹反底座 ⇒ 4 维 5:4:2:2（新增固定减伤维，位置 2）
            Assert.Equal(SoulGrowthTemplate.WeaponShield, SoulGrowthRules.ShieldTemplateFor(3));
            SoulGrowthDim[] noParryDims = SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponShield);
            Assert.Equal(new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.BlockValue }, noParryDims);
            Assert.Equal("5:4:2:2", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponShield));

            // 甲类 W11/W12（WeaponArmor）：血:减伤:甲:血回 = 5:3:1:1（维持原样）
            Assert.Equal(new[] { SoulGrowthDim.Hp, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen },
                SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponArmor));
            Assert.Equal("5:3:1:1", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmor));
            // 甲类 W13（WeaponArmorLegs）：体:减伤:甲:血回 = 5:3:1:1（生命维→体力维）
            Assert.Equal(new[] { SoulGrowthDim.StaminaMax, SoulGrowthDim.DamageTakenFlat, SoulGrowthDim.Armor, SoulGrowthDim.HpRegen },
                SoulGrowthRules.DimsFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal("5:3:1:1", SoulGrowthRules.DefaultRatiosFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.Equal("比例·甲·裤腿", SoulGrowthRules.CfgKeyFor(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.True(SoulGrowthRules.IsWeaponTemplate(SoulGrowthTemplate.WeaponArmorLegs));
            Assert.False(SoulGrowthRules.IsBossTemplate(SoulGrowthTemplate.WeaponArmorLegs));

            // cfg 键名（配置说明/本地化映射表按这个拼音对齐）
            Assert.Equal("比例·盾·弹反", SoulGrowthRules.CfgKeyFor(SoulGrowthTemplate.WeaponShieldParry));
            Assert.Equal("比例·盾", SoulGrowthRules.CfgKeyFor(SoulGrowthTemplate.WeaponShield));

            // 新模板仍是「器武魂模板」：不能落到兽/Boss 分支（否则拿错基础点数 + 错账本前缀）
            Assert.True(SoulGrowthRules.IsWeaponTemplate(SoulGrowthTemplate.WeaponShieldParry));
            Assert.False(SoulGrowthRules.IsBossTemplate(SoulGrowthTemplate.WeaponShieldParry));
            Assert.False(SoulGrowthRules.IsWeaponTemplate(SoulGrowthTemplate.BossCaster));
            Assert.False(SoulGrowthRules.IsBossTemplate(SoulGrowthTemplate.BeastGjall));
        }

        [Fact]
        public void ShieldAnchor_Lv100_ParryBaseGetsHpBlockParryAndFlatMitigation()
        {
            // 弹反底座 Lv100（池 30，5:2:2:3 总比例 12）：
            //   血 30×5/12×10 = 125；减伤 30×2/12×2 = 10；格挡 30×2/12×40 = 200；弹反 30×3/12×0.05 = 0.375x
            SoulGrowthBonus b = SoulGrowthRules.Compute("W18", "weapon", 100, 0, Defaults());
            Assert.Equal(SoulGrowthTemplate.WeaponShieldParry, b.Template);
            Assert.Equal(125f, b.MaxHpFlat, 3);
            Assert.Equal(10f, b.DamageTakenFlat, 3);
            Assert.Equal(0f, b.ArmorFlat, 3);       // 甲维已从模板维度表下线（旧串里的 0 档一并退役）
            Assert.Equal(200f, b.BlockValueFlat, 3);
            Assert.Equal(0.375f, b.ParryBonus, 4);
            Assert.Equal("", b.FallbackNote);

            // Lv1（池 10.2）：弹反 10.2×0.25×0.05 = 0.1275x；减伤 10.2×1/6×2 = 3.4
            SoulGrowthBonus lv1 = SoulGrowthRules.Compute("W18", "weapon", 1, 0, Defaults());
            Assert.Equal(0.1275f, lv1.ParryBonus, 4);
            Assert.Equal(3.4f, lv1.DamageTakenFlat, 3);
        }

        [Fact]
        public void ShieldAnchor_Lv100_NoParryBaseKeepsHpArmorBlockPlusFlatMitigation()
        {
            // 无弹反底座 Lv100（池 30，5:4:2:2 / 总比例 13）：
            //   血 115.38 / 减伤 18.46 / 甲 23.08 / 格挡 184.62，弹反维恒 0
            SoulGrowthBonus b = SoulGrowthRules.Compute("W18", "weapon", 100, 3, Defaults());
            Assert.Equal(SoulGrowthTemplate.WeaponShield, b.Template);
            Assert.Equal(115.3846f, b.MaxHpFlat, 3);
            Assert.Equal(18.4615f, b.DamageTakenFlat, 3);
            Assert.Equal(23.0769f, b.ArmorFlat, 3);
            Assert.Equal(184.6154f, b.BlockValueFlat, 3);
            Assert.Equal(0f, b.ParryBonus, 6);
        }

        [Fact]
        public void ShieldAnchor_UnknownTierFallsBackToTheNoParryTemplate()
        {
            // 旧 4 参 Compute（不传底座）仍走无弹反模板 5:4:2:2：老调用点/旧测试不会因为本波而静默换口径
            SoulGrowthBonus b = SoulGrowthRules.Compute("W18", "weapon", 100, Defaults());
            Assert.Equal(SoulGrowthTemplate.WeaponShield, b.Template);
            Assert.Equal(23.0769f, b.ArmorFlat, 3);
            Assert.Equal(18.4615f, b.DamageTakenFlat, 3);
            Assert.Equal(0f, b.ParryBonus, 6);
            Assert.Equal(SoulGrowthRules.UnknownTierIndex, -1);
        }

        [Fact]
        public void ShieldBase_BlockMultiplierAndMoveModifierFollowTheBaseCategory()
        {
            // 格挡系数：无弹反底座 ×cfg（默认 1.5）、弹反底座 ×1.0
            Assert.Equal(1.5f, SoulGrowthRules.ShieldBlockMultiplierFor(3, 1.5f), 4);
            Assert.Equal(1f, SoulGrowthRules.ShieldBlockMultiplierFor(0, 1.5f), 4);
            Assert.Equal(SoulGrowthRules.ParryBaseBlockMultiplier, SoulGrowthRules.ShieldBlockMultiplierFor(0, 3f), 4);
            // 两族必须真的不同向：把两档系数写反（塔盾 1.0 / 弹反 1.5）时上面两行必红
            Assert.NotEqual(
                SoulGrowthRules.ShieldBlockMultiplierFor(3, 1.5f),
                SoulGrowthRules.ShieldBlockMultiplierFor(0, 1.5f));

            // cfg 钳 [1,3]：NaN/Inf 回默认、越界夹边
            Assert.Equal(1.5f, SoulGrowthRules.ClampNoParryBlockMultiplier(float.NaN), 4);
            Assert.Equal(1.5f, SoulGrowthRules.ClampNoParryBlockMultiplier(float.PositiveInfinity), 4);
            Assert.Equal(1f, SoulGrowthRules.ClampNoParryBlockMultiplier(0.2f), 4);
            Assert.Equal(3f, SoulGrowthRules.ClampNoParryBlockMultiplier(99f), 4);
            Assert.Equal(1.5f, SoulGrowthRules.ClampNoParryBlockMultiplier(1.5f), 4);

            // 移速归一常量（禁 cfg）：无弹反 -10% / 弹反 -5%
            Assert.Equal(-0.10f, SoulGrowthRules.ShieldMoveModifierFor(3), 4);
            Assert.Equal(-0.05f, SoulGrowthRules.ShieldMoveModifierFor(0), 4);
            Assert.Equal(-0.10f, SoulGrowthRules.MoveModNoParryBase, 4);
            Assert.Equal(-0.05f, SoulGrowthRules.MoveModParryBase, 4);

            // 组合锚点：Lv100/9 环 = 20+60+45 = 125；无弹反底座 ×1.5 = 187.5；再×真身 1.5 = 281.25
            float raw = ArchetypeRules.ShieldBlockPower(100, 9);
            Assert.Equal(125f, raw, 4);
            Assert.Equal(281.25f, raw * SoulGrowthRules.ShieldBlockMultiplierFor(3, 1.5f) * 1.5f, 4);
            // 弹反底座同一套参数：125 × 1.0 × 1.5 = 187.5（与塔盾差 1.5 倍，弹反能力在另一维）
            Assert.Equal(187.5f, raw * SoulGrowthRules.ShieldBlockMultiplierFor(0, 1.5f) * 1.5f, 4);
        }

        [Fact]
        public void ShieldParry_NeverEntersTheLedger_EvenWithInsaneConfig()
        {
            // 弹反维是「武器字段通道」：IsLedgerDim 恒 false，WriteSpecs 不产条目，
            // 所以哪怕把弹反兑换率调到上钳上限，账本也不会多出一条 StatusStat.Parry（那是充能窗口语义）。
            Assert.False(SoulGrowthRules.IsLedgerDim(SoulGrowthDim.Parry));
            Assert.True(SoulGrowthRules.IsLedgerDim(SoulGrowthDim.BlockValue));

            foreach (SoulGrowthWriteSpec spec in SoulGrowthRules.WriteSpecs(SoulGrowthTemplate.WeaponShieldParry))
                Assert.NotEqual(SoulGrowthDim.Parry, spec.Dim);

            var cfg = new SoulGrowthConfig();
            cfg.ParryPerPoint = SoulGrowthRules.MaxConfigMagnitude;   // 1000/点：极端值
            SoulGrowthBonus b = SoulGrowthRules.Compute("W18", "weapon", 100, 0, cfg);
            Assert.True(b.ParryBonus > 100f);   // 池值真的很大（证明测试不是“刚好很小”）

            var ledger = new StatusLedger();
            SoulGrowthRules.ApplyBonusToLedger(ledger, b, ArchetypeRules.WeaponSourcePrefix, float.PositiveInfinity, "盾", 0f);
            foreach (StatusHudEntry e in ledger.GetHudEntries(1f))
                Assert.NotEqual(StatusStat.Parry, e.Stat);
            Assert.False(ledger.HasActiveCharge(StatusStat.Parry, 1f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.Parry, 1f), 6);
        }

        [Fact]
        public void ParryDimensionHasNoLedgerSourceKeySoTheWriteEntryRejectsItLoudly()
        {
            // m2（Standards）：弹反维没有账本源键，**返回空串**而不是前缀本体。
            // 前缀本体（"form:weapon:"）看起来合法、会被 helper 当正常键写进账本；
            // 空串则会撞上 ApplyBonusToLedger 的前缀校验 ⇒ 整次拒写（return -1）+ 宿主 LogError，属 fail-loud。
            Assert.Equal("", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.Parry));
            Assert.Equal("", BeastFormRules.SourceKeyFor(SoulGrowthDim.Parry));
            // 守卫本身在 Core：空键 → -1（本锁防"把 IsNullOrEmpty 判据优化掉"）
            string core = ReadSource("src", "Core", "SoulGrowthRules.cs");
            string body = Oneline(StripLineComments(ExtractMethodBody(core,
                "public static int ApplyBonusToLedger(StatusLedger ledger, SoulGrowthBonus bonus,")));
            Assert.Contains("if (string.IsNullOrEmpty(key) || !key.StartsWith(prefix, StringComparison.Ordinal)) return -1;", body);
            // 对照：其余十维（含固定减伤）仍是有名字的键（防空串化被"一刀切"到所有维度）；
            // 固定减伤只属器侧模板 ⇒ 兽侧与弹反维同口径空串 fail-loud，故它单列在循环外。
            foreach (SoulGrowthDim dim in new[]
            {
                SoulGrowthDim.Hp, SoulGrowthDim.StaminaMax, SoulGrowthDim.SpiritMax, SoulGrowthDim.Armor,
                SoulGrowthDim.DamagePct, SoulGrowthDim.BlockValue, SoulGrowthDim.StaminaRegen,
                SoulGrowthDim.SpiritRegen, SoulGrowthDim.HpRegen
            })
            {
                Assert.False(string.IsNullOrEmpty(ArchetypeRules.WeaponSourceKeyFor(dim)), dim + " 缺器武魂源键");
                Assert.False(string.IsNullOrEmpty(BeastFormRules.SourceKeyFor(dim)), dim + " 缺兽侧源键");
            }
            // m8-flatmitigation：固定减伤维——器侧必须有键（否则账本写不进去、减伤静默失效），兽侧刻意空串
            Assert.Equal("form:weapon:dmg_taken_flat", ArchetypeRules.WeaponSourceKeyFor(SoulGrowthDim.DamageTakenFlat));
            Assert.Equal("", BeastFormRules.SourceKeyFor(SoulGrowthDim.DamageTakenFlat));
        }

        [Fact]
        public void ShieldParry_HostWritesTimedBlockBonusOnlyForParryBase()
        {
            string skillSystem = ReadSource("src", "SkillSystem.cs");
            string body = StripLineComments(ExtractMethodBody(skillSystem, "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)"));

            // ① 只在弹反底座写 m_timedBlockBonus，且值 = 底座原值（src）+ 池弹反值（绝对赋值，不是累加）
            Assert.Contains("if (SoulGrowthRules.ShieldBaseIsParry(tierIndex))", body);
            Assert.Contains("sd.m_timedBlockBonus = src.m_timedBlockBonus", body);
            Assert.Contains(".ParryBonus;", body);
            Assert.DoesNotContain("sd.m_timedBlockBonus +=", body);
            // ② 无弹反底座整段不写 ⇒ 保持克隆出来的原版值（源码层面：不得有 else 分支把它清成非原值）
            Assert.DoesNotContain("else sd.m_timedBlockBonus", body);
            // ③ 移速归一与格挡系数都走 Core 单源，不在宿主散写数值
            Assert.Contains("sd.m_movementModifier = SoulGrowthRules.ShieldMoveModifierFor(tierIndex)", body);
            Assert.Contains("SoulGrowthRules.ShieldBlockMultiplierFor(tierIndex, shieldConfig.NoParryBlockMultiplier)", body);
        }

        [Fact]
        public void OldCfg_LegacyRatioStringsFallBackToTheNewDefaultsWithReason()
        {
            // 老 cfg 兼容口径（m8-flatmitigation 起）：甲/盾两条既有比例键的**维数变了**（3 → 4），
            // 因此老串（7:2:1 / 5:3:2）维数不符 ⇒ ParseRatios 整串回退出厂新默认 + 带原因（玩家不可见）；
            // 弹反盾那条旧串恰好也是 4 项 ⇒ 不回退（见下方单独说明，属唯一「老串静默改义」点）。
            // 结论：老 cfg 里 比例·甲/比例·盾 的自定义值**失效**（重启后按新默认分配）；
            // 比例·盾·弹反 旧串会保留并被重释（减伤维 = 0）——要新分配需删行重写或手改新串。文档（配置说明/手册/ADR）已写明。
            var oldCfg = new SoulGrowthConfig
            {
                RatioWeaponArmor = "7:2:1",
                RatioWeaponShield = "5:3:2",
                RatioWeaponShieldParry = "5:0:2:3"
            };

            SoulGrowthBonus armor = SoulGrowthRules.Compute("W11", "weapon", 100, oldCfg);
            Assert.Contains("维数不符", armor.FallbackNote);
            Assert.Equal(18f, armor.DamageTakenFlat, 3);          // 回退到新默认 5:3:1:1
            Assert.Equal(150f, armor.MaxHpFlat, 3);

            SoulGrowthBonus noParry = SoulGrowthRules.Compute("W18", "weapon", 100, 3, oldCfg);
            Assert.Contains("维数不符", noParry.FallbackNote);
            Assert.Equal(18.4615f, noParry.DamageTakenFlat, 3);   // 回退到新默认 5:4:2:2
            Assert.Equal(0f, noParry.ParryBonus, 6);

            SoulGrowthBonus parry = SoulGrowthRules.Compute("W18", "weapon", 100, 0, oldCfg);
            // 唯一的「老串静默改义」点：比例·盾·弹反旧串 "5:0:2:3" 是 4 项 ⇒ **维数仍匹配**（新维度表也是 4 项），
            // 既不回退、也不告警、**也不被 BepInEx 重写**（已存在的键只读文件值）；它按新位序被读成
            // 血5:减伤0:格挡2:弹反3 ⇒ 该盾拿不到固定减伤，其余维回到旧口径数值。
            // 要新分配必须删掉该行让 BepInEx 写新默认 5:2:2:3，或手改新串后重启。
            Assert.Equal("", parry.FallbackNote);
            Assert.Equal(0f, parry.DamageTakenFlat, 3);
            Assert.Equal(150f, parry.MaxHpFlat, 3);
            Assert.Equal(240f, parry.BlockValueFlat, 3);
            Assert.Equal(0.45f, parry.ParryBonus, 4);

            // 出厂新默认串自身合法（FallbackNote 为空）——否则上面的「回退」只是把坏串换成另一个坏串
            Assert.Equal("", SoulGrowthRules.Compute("W18", "weapon", 100, 0, Defaults()).FallbackNote);
            Assert.Equal("", SoulGrowthRules.Compute("W18", "weapon", 100, 3, Defaults()).FallbackNote);
            Assert.Equal("", SoulGrowthRules.Compute("W11", "weapon", 100, Defaults()).FallbackNote);

            // 维数对得上的自定义串仍然生效（不是「一切串都回退」）：甲类 10:0:0:0 ⇒ 全给生命
            var tweaked = new SoulGrowthConfig { RatioWeaponArmor = "10:0:0:0" };
            SoulGrowthBonus hpOnly = SoulGrowthRules.Compute("W11", "weapon", 100, tweaked);
            Assert.Equal("", hpOnly.FallbackNote);
            Assert.Equal(300f, hpOnly.MaxHpFlat, 3);              // 30 × 1.0 × 10
            Assert.Equal(0f, hpOnly.DamageTakenFlat, 3);
        }

        // ---------- 10c. 装配点锁（Standards M2 / Spec G1·G2·G3：四个「接好了但漏一个实参」的静默失效点）----------
        // 共同手法：先剔行注释、再把连续空白压成单空格 ⇒ 只锁**标记序列**，不被缩进/换行改动刷红。
        // 每个锁对应一处「删掉/回退一个实参就整条机制静默失效」的装配点。

        private static string Oneline(string text)
        {
            return Regex.Replace(text ?? "", @"\s+", " ");
        }

        [Fact]
        public void SourceLock_LedgerSidePassesTheBaseTierIntoThePoolComputation()
        {
            // G1：账本侧（ApplyArchetypeWeaponBonus）必须是**五参** VitalBonusFor，把底座传下去。
            // 回退成四参 ⇒ 落到 UnknownTierIndex = 无弹反老模板 ⇒ 弹反底座的 W18 白得 +45 甲、丢掉弹反维，
            // 而日志与其它测试全绿（等级/环数都没错）——正是「装配点漏一个实参」的静默失效。
            string body = Oneline(StripLineComments(ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "private static void ApplyArchetypeWeaponBonus(SoulState soul, Player player, SoulGrowthConfig config = null)")));
            Assert.Contains("ArchetypeRules.VitalBonusFor( soul.SoulId, soul.SoulCategory, soul.Level, SoulModels.EffectiveTier(soul), lockedConfig)", body);
        }

        [Fact]
        public void SourceLock_WeaponFieldSidePassesTheBaseTierIntoThePoolComputation()
        {
            // G2：武器字段侧（ApplySoulStats 的盾分支）取 ParryBonus 时同样必须带 tierIndex。
            // 丢 tierIndex（回退四参）⇒ ParryBonus 恒 0（未知底座走无弹反模板）⇒ 弹反机制整条失效，
            // 而 m_timedBlockBonus 仍等于底座原值，端内看起来"只是没涨"，极难定位。
            string body = Oneline(StripLineComments(ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "public static void ApplySoulStats(ItemDrop.ItemData item, SoulState soul)")));
            Assert.Contains("ArchetypeRules.VitalBonusFor(soul.SoulId, soul.SoulCategory, soul.Level, tierIndex, shieldConfig).ParryBonus", body);
        }

        [Fact]
        public void SourceLock_RecomputeAlsoRefreshesTheWeaponFields()
        {
            // G3：RefreshArchetypeVitals 的器武魂分支在写账本后必须补一次武器字段刷新。
            // 删掉这行 ⇒ 纯 cfg 变化（不升级不吸环）时 EnsureSoulGear 因 dd_stats 未变直接跳过 ⇒
            // F1 改弹反兑换率/底座格挡系数在端内"静默无效"，直到重登或重开武魂。
            string body = Oneline(StripLineComments(ExtractMethodBody(ReadSource("src", "SkillSystem.cs"),
                "public static bool RefreshArchetypeVitals(SoulState soul, Player player, SoulGrowthConfig config)")));
            Assert.Contains("RefreshSoulWeapon(soul, player, false, false)", body);
        }

        [Fact]
        public void SourceLock_BuildSoulGrowthConfigReadsBackTheThreeShieldParryKeys()
        {
            // G1 续：cfg 读回侧三键必须真被读进快照。漏读 = 恒默认值 + 签名照旧 ⇒ 改 cfg 完全无效，
            // 而签名比对、reconciler、账本写入全都"正常"，没有任何红灯。
            string body = Oneline(StripLineComments(ExtractMethodBody(ReadSource("src", "DouluoDalu.cs"),
                "public static SoulGrowthConfig BuildSoulGrowthConfig()")));
            Assert.Contains("c.ParryPerPoint = ReadFloatEntry(AtIndex(CfgSgExchangeRate, (int)SoulGrowthDim.Parry), c.ParryPerPoint)", body);
            Assert.Contains("c.NoParryBlockMultiplier = ReadFloatEntry(CfgSgNoParryBlockMultiplier, c.NoParryBlockMultiplier)", body);
            Assert.Contains("c.RatioWeaponShieldParry = ReadStringEntry(SoulGrowthTemplate.WeaponShieldParry)", body);
        }

        [Fact]
        public void SourceLock_SoulGearMarkerCarriesTheBaseTierAndHasOneConstructionPoint()
        {
            // M3：dd_stats 标记必须含底座，且五处（护甲/武器 x 复用/新建 + EnsureSoulGear 基准）只能走同一构造点。
            // 漏 Tier ⇒ 只换底座（塔盾↔圆盾）不改等级/环数时 EnsureSoulGear 判定"标记未变"直接跳过，
            // 玩家会一直用旧底座的格挡系数/弹反倍率。
            string skill = ReadSource("src", "SkillSystem.cs");
            string marker = ExtractMethodBody(skill, "private static string SoulGearStatsMarker(SoulState soul)");
            Assert.Contains("soul.SoulId + \":\" + soul.Level + \":\" + soul.RingsAbsorbed + \":\" + SoulModels.EffectiveTier(soul)", marker);
            // 唯一构造点：本方法体外不得再出现同形的内联拼串
            string outsideMarker = skill.Replace(marker, "");
            Assert.Equal(0, CountOf(outsideMarker, "soul.SoulId + \":\" + soul.Level + \":\" + soul.RingsAbsorbed"));
            // 引用次数：护甲×2 / 武器×2 / EnsureSoulGear 基准×1 = 5
            Assert.Equal(5, CountOf(skill, "SoulGearStatsMarker(soul)"));
        }

        [Fact]
        public void SourceLock_ReconcilerGuardCarriesTheBaseTier()
        {
            // M3 续：底座进 reconciler 守卫（RuntimeState 新字段 LastSoulGrowthTier，禁复用既有字段）。
            string skill = ReadSource("src", "SkillSystem.cs");
            string reconciler = Oneline(ExtractMethodBody(skill,
                "public static void ReconcileArchetypeVitals(SoulState soul, Player player)"));
            Assert.Contains("int tier = SoulModels.EffectiveTier(soul)", reconciler);
            Assert.Contains("st.LastSoulGrowthTier", reconciler);
            Assert.Contains("soul.RingsAbsorbed, tier, signature", reconciler);
            Assert.Contains("public int LastSoulGrowthTier;", ReadSource("src", "PassiveRuntime.cs"));
        }

        // ---------- 11. 文档同步锁（配置说明 / 手册 / ADR）----------

        [Fact]
        public void Docs_ConfigGuideRegistersEverySoulGrowthKey()
        {
            string config = ReadDoc("配置说明.md");
            Assert.Contains("### [武魂成长]", config);
            foreach (string key in new[]
            {
                "器武魂基础点数", "兽基础点数", "Boss基础点数", "大型兽额外点数", "每级成长率",
                "生命兑换率", "体力兑换率", "魂力兑换率", "护甲兑换率", "伤害兑换率", "格挡兑换率",
                "体力回复兑换率", "魂力回复兑换率", "生命回复兑换率",
                "弹反兑换率", "无弹反底座格挡系数",
                // m8-flatmitigation：固定减伤维
                "减伤兑换率"
            })
            {
                Assert.Contains(key, config);
            }
            for (int i = 0; i < SoulGrowthRules.TemplateCount; i++)
            {
                Assert.Contains(SoulGrowthRules.CfgKeyFor((SoulGrowthTemplate)i), config);
            }
        }

        [Fact]
        public void Docs_ConfigGuideStatesHostAuthoritativeSyncNotPerClientLedger()
        {
            // N4：旧句「联机其它客户端以各自本地账本为准」是错口径（本节键全是 admin-only，走 Jotunn 同步下发）
            string config = ReadDoc("配置说明.md");
            Assert.Contains("SynchronizationManager", config);
            Assert.Contains("同步下发", config);
            Assert.DoesNotContain("各自本地账本为准", config);
            // N2：钳位上界必须登记（否则玩家手改 1e30 时会以为没上限）
            Assert.Contains("1000", config);
        }

        [Fact]
        public void Docs_ConfigGuideSeparatesScalarClampFromRatioWholeStringValidation()
        {
            // 配置说明 4（Bounded 口径）：上钳 [0,1000] 只适用 15 个标量键（4 池 + 11 兑换率），
            // 20 比例串走整串校验（不逐值钳）——两者不得在文档里写糊（防有人照旧口径去调比例）。
            // m8-shieldparry 补充：无弹反底座格挡系数是**第三个钳位族**（[1,3]），必须在文档里单独写清，
            // 否则玩家会以为它跟着 [0,1000] 走（手改 0.5 时“为何没生效”会变成售后问题）。
            // m8-flatmitigation：新增「减伤兑换率」也是标量键 ⇒ 14 → 15。
            string config = ReadDoc("配置说明.md");
            Assert.Contains("15 个标量键", config);
            Assert.Contains("20 个比例串", config);
            Assert.Contains("整串校验", config);
            Assert.Contains("不做逐值", config);
            Assert.Contains("[0,1000]", config);
            Assert.Contains("[1,3]", config);
            Assert.Contains("无弹反底座格挡系数", config);
        }

        [Fact]
        public void SourceLock_ConsoleCommandsBeastRemainingIsDisplayOnlyAndStillInline()
        {
            // 配置说明 2：dd_beastform 的剩余时长内联式是显示专用（不改逻辑），旁边必须留“重算走
            // BeastFormRules.RemainingDuration”的口径注释；同时证明本波没动这条逻辑。
            string console = ReadSource("src", "ConsoleCommands.cs");
            // 针串取「代码专用形」（带 Mathf.Max 调用）：注释里引用的是带反引号的裸表达式，两者不混。
            const string displayNeedle = "Mathf.Max(0f, BeastForm.EndsAt - Time.time).ToString(\"0.0\")";
            string body = ExtractMethodBody(console, "private static void DdBeastForm(Terminal.ConsoleEventArgs args)");
            Assert.Equal(1, CountOf(StripLineComments(body), displayNeedle));   // 逻辑本波零改动（也没多出第二处）

            int at = console.IndexOf(displayNeedle, StringComparison.Ordinal);
            Assert.True(at >= 0, "dd_beastform 显示式不应被改动/删除");
            string before = console.Substring(Math.Max(0, at - 1600), Math.Min(1600, at));
            Assert.Contains("显示专用", before);   // 注释体本身必须存在（本波交付项，故允许在注释里命中）
            Assert.Contains("BeastFormRules.RemainingDuration", before);
            Assert.Contains("勿抄去用于加值重算", before);
        }

        [Fact]
        public void Docs_ParameterContractRegistersCloseoutDebtAndA3downgrade()
        {
            string contract = ReadDoc("参数契约.md");
            // N6①：HasSoulbound = 持有而非装备（点数池定值血放大其收益）
            Assert.Contains("HasSoulbound", contract);
            Assert.Contains("**持有**", contract);
            Assert.Contains("而非", contract);
            // N6②：A3 降级注记（换魂残留上限 1 帧、器侧未破、潜伏型）
            Assert.Contains("1 帧", contract);
            Assert.Contains("潜伏", contract);
        }

        [Fact]
        public void Docs_ManualAndAdrDescribeThePoolContract()
        {
            string manual = ReadDoc("玩家手册.md");
            Assert.Contains("点数池", manual);
            Assert.Contains("武魂成长点数池", manual);
            Assert.Contains("3 倍", manual);        // Lv100 池 = 3 倍

            string adr = ReadDoc(Path.Combine("adr", "0007-balance-archetypes-progression-and-food-soul.md"));
            Assert.Contains("点数池", adr);
            Assert.Contains("MaxHpFlat", adr);
            Assert.Contains("移速", adr);
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static float Sum(float[] values)
        {
            float sum = 0f;
            if (values != null)
            {
                for (int i = 0; i < values.Length; i++) sum += values[i];
            }
            return sum;
        }

        // 剔掉 // 行注释后再做 Contains 断言：源码里「解释为什么不用 catch」的注释不能让锁变假绿/假红。
        private static string StripLineComments(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int idx = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (idx >= 0) lines[i] = lines[i].Substring(0, idx);
            }
            return string.Join("\n", lines);
        }

        // 取宿主方法体内 SoulGrowthRules.ApplyBonusToLedger(...) 的第 n 个实参串（已 Trim，
        // 嵌套括号/字符串内的逗号不切分）。调用点行为锁靠它把「真实实参」接回生产 helper。
        private static string ParseLedgerCallArg(string code, int argIndex, string label)
        {
            int at = code.IndexOf("SoulGrowthRules.ApplyBonusToLedger(", StringComparison.Ordinal);
            Assert.True(at >= 0, label + " 未调用 Core 单源 helper SoulGrowthRules.ApplyBonusToLedger");
            int open = at + "SoulGrowthRules.ApplyBonusToLedger(".Length;
            int depth = 1;
            int quote = -1;
            var args = new List<string>();
            int start = open;
            for (int i = open; i < code.Length; i++)
            {
                char ch = code[i];
                if (quote >= 0)
                {
                    if (ch == '\\') { i++; continue; }
                    if (ch == '"') quote = -1;
                    continue;
                }
                if (ch == '"' || ch == '\'') { quote = ch; continue; }
                if (ch == '(' || ch == '[') depth++;
                else if (ch == ')')
                {
                    depth--;
                    if (depth == 0) { args.Add(code.Substring(start, i - start)); break; }
                }
                else if (ch == ',' && depth == 1)
                {
                    args.Add(code.Substring(start, i - start));
                    start = i + 1;
                }
                Assert.True(i < code.Length - 1, label + " helper 调用括号不闭合");
            }
            Assert.True(args.Count == 6, label + " ApplyBonusToLedger 实参数应为 6（ledger/bonus/prefix/duration/sourceLabel/now），实测 " + args.Count);
            Assert.True(argIndex >= 0 && argIndex < args.Count, label + " 取不到第 " + (argIndex + 1) + " 个实参");
            return args[argIndex].Trim();
        }

        // 把调用点 duration 实参解析成真实数值：仅接受永久字面量与 float 字面量（宿主禁散写实数，
        // 出现其它形态直接 Fail——那本身就说明调用点被改出了第三种时长来源）。
        private static float ParseLedgerCallDuration(string code, string label)
        {
            string arg = ParseLedgerCallArg(code, 3, label);
            if (arg == "float.PositiveInfinity") return float.PositiveInfinity;
            if (arg.EndsWith("f", StringComparison.Ordinal))
            {
                float v;
                if (float.TryParse(arg.Substring(0, arg.Length - 1), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out v)) return v;
            }
            Assert.Fail(label + " 的 duration 实参不是可识别的时长字面量（实测 '" + arg + "'）");
            return float.NaN;
        }

        private static string ReadDoc(string relative)
        {
            string path = Path.Combine(RepoRoot(), "docs", relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "文档不存在：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "源码不存在：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // 取方法体（含花括号）：源码锁统一用「签名 + 花括号配对」，避免直接 Contains 命中文档注释。
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }
    }
}
