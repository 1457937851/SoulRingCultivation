using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // Ticket 07 项 ①（Bug #3 掉爪 / Bug #4 缩水）与 Boss 武魂 S01~S08 附体+真身的纯核心规则测试。
    // 只验证最高层公开契约：分类放行、体型合成、爪击所有权、账本前缀隔离与 prefab 映射。
    public sealed class BeastFormRulesTests
    {
        // ---------- 分类放行：beast 与 boss 必须同权 ----------

        [Theory]
        [InlineData("beast", true)]
        [InlineData("boss", true)]
        [InlineData("weapon", false)]
        [InlineData("random", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsBeastLike_AllowsBeastAndBossOnly(string category, bool expected)
        {
            Assert.Equal(expected, BeastFormRules.IsBeastLike(category));
        }

        [Theory]
        [InlineData("S01", true)]
        [InlineData("S08", true)]
        [InlineData("B29", false)]
        [InlineData("B01", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsBossSoul_RecognisesBossIdsOnly(string soulId, bool expected)
        {
            Assert.Equal(expected, BeastFormRules.IsBossSoul(soulId));
        }

        // ---------- 附体体型 / 爪击倍率 / 配色 ----------

        [Theory]
        [InlineData("S01")]
        [InlineData("S02")]
        [InlineData("S03")]
        [InlineData("S04")]
        [InlineData("S05")]
        [InlineData("S06")]
        [InlineData("S07")]
        [InlineData("S08")]
        public void FormScale_BossSoulsUseBossScale(string soulId)
        {
            Assert.Equal(1.42f, BeastFormRules.FormScale(soulId), 3);
        }

        [Theory]
        [InlineData("B01", 1.15f)]
        [InlineData("B08", 1.30f)]
        [InlineData("B11", 1.30f)]
        [InlineData("B17", 1.30f)]
        [InlineData("B27", 1.30f)]
        public void FormScale_BeastSoulsKeepExistingTiers(string soulId, float expected)
        {
            Assert.Equal(expected, BeastFormRules.FormScale(soulId), 3);
        }

        [Theory]
        [InlineData("S01")]
        [InlineData("S02")]
        [InlineData("S03")]
        [InlineData("S04")]
        [InlineData("S05")]
        [InlineData("S06")]
        [InlineData("S07")]
        [InlineData("S08")]
        public void ClawDamageMultiplier_BossSoulsUseBossMultiplier(string soulId)
        {
            Assert.Equal(1.15f, BeastFormRules.ClawDamageMultiplier(soulId), 3);
        }

        [Theory]
        [InlineData("B01")]
        [InlineData("B08")]
        [InlineData("B11")]
        [InlineData("B18")]
        [InlineData("B27")]
        public void ClawDamageMultiplier_BeastSoulsShareTheFlatPointNineFiveBaseline(string soulId)
        {
            // ADR-0007 取消了 v0.81.1 的 1.3 / 1.4 / 1.5 逐武魂爪伤阶梯：
            // 体型差异改由固定护甲 15~25 与附体体型体现，爪伤统一 0.95×
            Assert.Equal(0.95f, BeastFormRules.ClawDamageMultiplier(soulId), 3);
            Assert.Equal(BeastFormRules.DefaultClawDamageMultiplier, BeastFormRules.ClawDamageMultiplier(soulId), 3);
        }

        // 36 只 beast/boss 元素全覆盖：代码真源 ClawDamageType 逐只锁死，B05=frost 由 M5-01 元素同步落定。
        // 防未来漂移：任何一只元素再被误改都会在此红。
        [Theory]
        [InlineData("B01", "slash")]
        [InlineData("B02", "slash")]
        [InlineData("B03", "pierce")]
        [InlineData("B04", "pierce")]
        [InlineData("B05", "frost")]
        [InlineData("B06", "poison")]
        [InlineData("B07", "blunt")]
        [InlineData("B08", "blunt")]
        [InlineData("B09", "blunt")]
        [InlineData("B10", "slash")]
        [InlineData("B11", "blunt")]
        [InlineData("B12", "pierce")]
        [InlineData("B13", "slash")]
        [InlineData("B14", "frost")]
        [InlineData("B15", "poison")]
        [InlineData("B16", "pierce")]
        [InlineData("B17", "frost")]
        [InlineData("B18", "slash")]
        [InlineData("B19", "fire")]
        [InlineData("B20", "poison")]
        [InlineData("B21", "pierce")]
        [InlineData("B22", "blunt")]
        [InlineData("B23", "poison")]
        [InlineData("B24", "frost")]
        [InlineData("B25", "fire")]
        [InlineData("B26", "fire")]
        [InlineData("B27", "blunt")]
        [InlineData("B28", "fire")]
        [InlineData("S01", "lightning")]
        [InlineData("S02", "blunt")]
        [InlineData("S03", "blunt")]
        [InlineData("S04", "frost")]
        [InlineData("S05", "fire")]
        [InlineData("S06", "pierce")]
        [InlineData("S07", "fire")]
        [InlineData("S08", "frost")]
        public void ClawDamageType_All36BeastBossSoulsMapToElementalChannels(string soulId, string expected)
        {
            Assert.Equal(expected, BeastFormRules.ClawDamageType(soulId));
        }

        [Fact]
        public void ClawDamageType_UnknownSoulFallsBackToSlash()
        {
            Assert.Equal("slash", BeastFormRules.ClawDamageType("X99"));
            Assert.Equal("slash", BeastFormRules.ClawDamageType(""));
            Assert.Equal("slash", BeastFormRules.ClawDamageType(null));
        }

        [Fact]
        public void TintFor_BossSoulsHaveDistinctOpaqueColours()
        {
            string[] ids = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int i = 0; i < ids.Length; i++)
            {
                BeastTint t = BeastFormRules.TintFor(ids[i]);
                Assert.Equal(1f, t.A, 3);
                Assert.True(t.R > 0f && t.G > 0f && t.B > 0f, ids[i] + " 配色不能为纯黑");
                Assert.True(seen.Add(t.R.ToString("0.00") + "/" + t.G.ToString("0.00") + "/" + t.B.ToString("0.00")),
                    ids[i] + " 配色必须与其他 Boss 武魂区分");
            }
        }

        [Fact]
        public void TintFor_FrostBossesLeanBlueAndFireBossesLeanWarm()
        {
            BeastTint frost = BeastFormRules.TintFor("S04");
            Assert.True(frost.B > frost.R, "冰霜龙母应为冷蓝");

            BeastTint fire = BeastFormRules.TintFor("S05");
            Assert.True(fire.R > fire.B, "亚格鲁斯应为暖金");
        }

        [Fact]
        public void TintFor_UnknownSoulFallsBackToDefaultTint()
        {
            BeastTint fallback = BeastFormRules.TintFor("X99");
            BeastTint explicitFallback = BeastFormRules.TintFor("");
            Assert.Equal(fallback.R, explicitFallback.R, 3);
            Assert.Equal(fallback.G, explicitFallback.G, 3);
            Assert.Equal(fallback.B, explicitFallback.B, 3);
        }

        // ---------- M4 工单 02 切片 A2：外观配色唯一真源 = wuhun.csv/WuhunData ----------

        // 金表 13 色逐一锁死：36 只 beast/boss（28 兽 + 8 Boss）的 ToHexRgb 必须与原硬编码
        // switch 金表逐一分毫不差。原 switch 已删除，本表钉死「读表结果 == 历史视觉成品」。
        [Theory]
        [InlineData("B01", "#F28C73")]
        [InlineData("B02", "#F28C73")]
        [InlineData("B03", "#F28C73")]
        [InlineData("B04", "#F28C73")]
        [InlineData("B05", "#8CD9FF")]
        [InlineData("B06", "#80FF80")]
        [InlineData("B07", "#CCB89E")]
        [InlineData("B08", "#CCB89E")]
        [InlineData("B09", "#F28C73")]
        [InlineData("B10", "#F28C73")]
        [InlineData("B11", "#CCB89E")]
        [InlineData("B12", "#F28C73")]
        [InlineData("B13", "#F28C73")]
        [InlineData("B14", "#8CD9FF")]
        [InlineData("B15", "#80FF80")]
        [InlineData("B16", "#F28C73")]
        [InlineData("B17", "#8CD9FF")]
        [InlineData("B18", "#F28C73")]
        [InlineData("B19", "#FF8C40")]
        [InlineData("B20", "#80FF80")]
        [InlineData("B21", "#F28C73")]
        [InlineData("B22", "#F28C73")]
        [InlineData("B23", "#80FF80")]
        [InlineData("B24", "#8CD9FF")]
        [InlineData("B25", "#FF8C40")]
        [InlineData("B26", "#FF8C40")]
        [InlineData("B27", "#CCB89E")]
        [InlineData("B28", "#FF8C40")]
        [InlineData("S01", "#FF5952")]
        [InlineData("S02", "#8CD973")]
        [InlineData("S03", "#73F28C")]
        [InlineData("S04", "#99D9FF")]
        [InlineData("S05", "#FF9933")]
        [InlineData("S06", "#8CFFD9")]
        [InlineData("S07", "#73BFFF")]
        [InlineData("S08", "#D9EBFF")]
        public void TintFor_GoldenTable36Souls_MatchLegacySwitchExactly(string soulId, string expectedHex)
        {
            Assert.Equal(expectedHex, BeastFormRules.TintFor(soulId).ToHexRgb());
        }

        [Fact]
        public void TintFor_All36BeastBossSoulsStayInsideTheGolden13Palette()
        {
            var expected = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal)
            {
                "#F28C73", "#FF8C40", "#80FF80", "#CCB89E", "#8CD9FF",
                "#FF5952", "#8CD973", "#73F28C", "#99D9FF", "#FF9933",
                "#8CFFD9", "#73BFFF", "#D9EBFF"
            };
            int count = 0;
            foreach (var def in WuhunData.Embedded)
            {
                if (!BeastFormRules.IsBeastLike(def.Category)) continue;
                count++;
                string hex = BeastFormRules.TintFor(def.Id).ToHexRgb();
                Assert.True(expected.Contains(hex), def.Id + " 的配色 " + hex + " 不在 13 色金表内");
            }
            Assert.Equal(36, count); // B01~B28 + S01~S08 全部覆盖
        }

        [Fact]
        public void TintFor_IsTableDriven_EveryEmbeddedSoulMatchesItsTintRgb()
        {
            // 单真源证明：TintFor 的输出必须逐魂等于 WuhunData 表内 tint_rgb 的解析值；
            // 表内为空（未补色的新增武魂）回落默认暖沙色 #F28C73。
            // truebody-glow 波起全 56 行（含 20 个器武魂）都应有色，但本断言不断言非空（空=合法的回落口径）。
            WuhunData.EnsureLoaded();
            foreach (var def in WuhunData.Embedded)
            {
                BeastTint tint = BeastFormRules.TintFor(def.Id);
                if (!string.IsNullOrEmpty(def.TintRgb))
                {
                    BeastTint parsed;
                    Assert.True(BeastTint.TryParseHex(def.TintRgb, out parsed), def.Id + " 的 tint_rgb 必须可解析");
                    Assert.Equal(parsed.R, tint.R, 6);
                    Assert.Equal(parsed.G, tint.G, 6);
                    Assert.Equal(parsed.B, tint.B, 6);
                    Assert.Equal(1f, tint.A, 3);
                }
                else
                {
                    Assert.Equal("#F28C73", tint.ToHexRgb());
                }
            }
        }

        [Fact]
        public void TintFor_UnknownIdsFallBackToDefaultTint()
        {
            // 默认暖沙色（0.95/0.55/0.45）的 24-bit 打包 = #F28C73
            Assert.Equal("#F28C73", BeastFormRules.TintFor("X99").ToHexRgb());
            Assert.Equal("#F28C73", BeastFormRules.TintFor("").ToHexRgb());
            Assert.Equal("#F28C73", BeastFormRules.TintFor(null).ToHexRgb());
        }

        [Theory]
        [InlineData("#FF8C40", 255, 140, 64)]
        [InlineData("FF8C40", 255, 140, 64)]
        [InlineData("#ff8c40", 255, 140, 64)]
        [InlineData("#fF8C40", 255, 140, 64)]
        [InlineData("  #FF8C40  ", 255, 140, 64)]
        [InlineData("#000000", 0, 0, 0)]
        [InlineData("#FFFFFF", 255, 255, 255)]
        public void TryParseHex_AcceptsSharpOrBareSixDigitHex(string hex, int r, int g, int b)
        {
            BeastTint tint;
            Assert.True(BeastTint.TryParseHex(hex, out tint));
            Assert.Equal(r / 255f, tint.R, 6);
            Assert.Equal(g / 255f, tint.G, 6);
            Assert.Equal(b / 255f, tint.B, 6);
            Assert.Equal(1f, tint.A, 3);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("#FFF")]      // 3 位缩写不支持
        [InlineData("#FF8C4")]    // 5 位 hex
        [InlineData("FFFFFFF")]   // 7 位无 #
        [InlineData("#FFFFFFF")]  // 7 位带 #
        [InlineData("#GGGGGG")]   // 非十六进制字符
        [InlineData("ZZZZZZ")]
        [InlineData("#FF8C4G")]
        [InlineData("#FF 8C40")]  // 内部空格
        public void TryParseHex_RejectsMalformedInput(string hex)
        {
            BeastTint tint;
            Assert.False(BeastTint.TryParseHex(hex, out tint));
            Assert.Equal(default(BeastTint).R, tint.R);
        }

        // ---------- 附体属性增益 ----------

        [Fact]
        public void BonusFor_BossSoulsUseTheBossPoolOfThirtySix()
        {
            // M8 点数池波：Boss 池 36（12 × 3），敏攻模板 4:4:2:2 → 伤 60 / 体 72 / 体回 60 / 血 60
            SoulGrowthBonus bonus = BeastFormRules.BonusFor(BeastFormRules.CategoryBoss, "S01", 100, new SoulGrowthConfig());
            Assert.Equal(60f, bonus.DamagePct, 3);
            Assert.Equal(72f, bonus.StaminaMax, 3);
            Assert.Equal(60f, bonus.StaminaRegenPct, 3);
            Assert.Equal(60f, bonus.MaxHpFlat, 3);
            // 移速不进池：恒 +10%（器武魂才为 0）
            Assert.Equal(10f, SoulGrowthRules.MoveSpeedPctFor(bonus.Template), 3);
            Assert.Equal(36f, bonus.Pool, 3);
        }

        [Theory]
        [InlineData("B01", 54f, 45f)]        // 敏攻：体 54 / 伤 45
        [InlineData("B02", 18f, 15f)]        // 坦克：体 18 / 伤 15
        [InlineData("B08", 18f, 15f)]        // 大型坦克：同坦克（额外甲走 ArmorFlat）
        [InlineData("B09", 0f, 45f)]         // 法伤：无体力维 / 伤 45
        [InlineData("B13", 72f, 45f)]        // 飞行：体 72 / 伤 45
        [InlineData("B04", 72f, 30f)]        // 机动：体 72 / 伤 30
        [InlineData("B05", 54f, 45f)]        // B05 微调：体 54 / 伤 45
        [InlineData("B20", 0f, 30f)]         // B20 微调：无体力维 / 伤 30
        public void BonusFor_BeastSoulsUseTheirOwnTemplateProfile(string soulId, float expectedStamina, float expectedDamage)
        {
            SoulGrowthBonus bonus = BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, soulId, 100, new SoulGrowthConfig());
            Assert.Equal(expectedStamina, bonus.StaminaMax, 3);
            Assert.Equal(expectedDamage, bonus.DamagePct, 3);
            Assert.Equal(30f, bonus.Pool, 3);
            Assert.Equal(10f, SoulGrowthRules.MoveSpeedPctFor(bonus.Template), 3);
        }

        [Fact]
        public void BonusFor_LargeBeastsAddExtraArmorOnTopOfTheTankTemplate()
        {
            var cfg = new SoulGrowthConfig();
            SoulGrowthBonus tank = BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, "B02", 100, cfg);
            SoulGrowthBonus large = BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, "B08", 100, cfg);

            Assert.Equal(45f, tank.ArmorFlat, 3);     // 坦克 3/10 × 30 × 5
            Assert.Equal(75f, large.ArmorFlat, 3);    // + 额外 2 点池 × 3 × 5 = +30
            Assert.Equal(tank.MaxHpFlat, large.MaxHpFlat, 3);
            Assert.Equal(tank.DamagePct, large.DamagePct, 3);
        }

        [Fact]
        public void BonusFor_BossSoulIdWinsEvenIfCategoryIsStale()
        {
            var cfg = new SoulGrowthConfig();
            SoulGrowthBonus bonus = BeastFormRules.BonusFor(BeastFormRules.CategoryBeast, "S08", 100, cfg);   // Boss 坦克 6:4:1:1
            Assert.Equal(60f, bonus.ArmorFlat, 3);
            Assert.Equal(180f, bonus.MaxHpFlat, 3);
            Assert.Equal(15f, bonus.DamagePct, 3);
        }

        // ---------- 爪击武器名标识（防止把爪击克隆当原始数据快照） ----------

        [Fact]
        public void ClawName_RoundTripsThroughIsClawName()
        {
            string name = BeastFormRules.ClawNameFor("赤血灵鹿");
            Assert.Equal("武魂·赤血灵鹿爪", name);
            Assert.True(BeastFormRules.IsClawName(name));
            Assert.False(BeastFormRules.IsClawName("无武装"));
            Assert.False(BeastFormRules.IsClawName(""));
            Assert.False(BeastFormRules.IsClawName(null));
        }

        // ---------- prefab 映射：武魂 ID 与 CSV alias 都要归一到真实 prefab ----------

        [Theory]
        [InlineData("S01", "Eikthyr")]
        [InlineData("S02", "gd_king")]
        [InlineData("S03", "Bonemass")]
        [InlineData("S04", "Dragon")]
        [InlineData("S05", "GoblinKing")]
        [InlineData("S06", "SeekerQueen")]
        [InlineData("S07", "Fader")]
        [InlineData("S08", "FrozenKing_p3")]
        public void SpiritPrefab_BossSoulIdsMapToRealPrefabs(string soulId, string expectedPrefab)
        {
            Assert.Equal(expectedPrefab, BeastFormRules.SpiritPrefab(soulId));
        }

        [Theory]
        [InlineData("Eikthyr", "Eikthyr")]
        [InlineData("The Elder", "gd_king")]
        [InlineData("Bonemass", "Bonemass")]
        [InlineData("Moder", "Dragon")]
        [InlineData("Yagluth", "GoblinKing")]
        [InlineData("SeekerQueen", "SeekerQueen")]
        [InlineData("Fader", "Fader")]
        [InlineData("Jotnar", "FrozenKing_p3")]
        // 历史 prefab 名直通（S08 已不映射 JotunWarrior，但它仍是一个合法 prefab 名）
        [InlineData("JotunWarrior", "JotunWarrior")]
        public void SpiritPrefab_BossCsvAliasesMapToRealPrefabs(string alias, string expectedPrefab)
        {
            Assert.Equal(expectedPrefab, BeastFormRules.SpiritPrefab(alias));
        }

        [Theory]
        [InlineData("B01", "Wolf")]
        [InlineData("B08", "Troll")]
        [InlineData("B17", "TrollFrost")]
        [InlineData("B27", "Barka")]
        [InlineData("B28", "Charred_Melee")]
        [InlineData("Fenring", "Fenring")]
        [InlineData("Charred", "Charred_Melee")]
        [InlineData("Barka", "Barka")]
        public void SpiritPrefab_BeastSoulsAndAliasesStillMap(string soulIdOrAlias, string expectedPrefab)
        {
            Assert.Equal(expectedPrefab, BeastFormRules.SpiritPrefab(soulIdOrAlias));
        }

        [Fact]
        public void SpiritPrefab_B17FrostTrollAndB08TrollNoLongerSharePrefab()
        {
            // F-23（2026-12-20）：原版冰霜巨魔是独立 prefab TrollFrost（HP 3000，极北刷怪），
            // 山岳巨魔是 Troll（HP 600，黑森林）——两只武魂各自映射、不得再共用同一 prefab。
            Assert.Equal("Troll", BeastFormRules.SpiritPrefab("B08"));
            Assert.Equal("TrollFrost", BeastFormRules.SpiritPrefab("B17"));
            Assert.NotEqual(BeastFormRules.SpiritPrefab("B08"), BeastFormRules.SpiritPrefab("B17"));
        }

        [Theory]
        [InlineData("B29")]
        [InlineData("B36")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("   ")]
        public void SpiritPrefab_RetiredOrUnknownIdReturnsNull(string soulIdOrAlias)
        {
            Assert.Null(BeastFormRules.SpiritPrefab(soulIdOrAlias));
        }

        // ---------- 体型基准采样与合成 ----------

        [Fact]
        public void ShouldSampleOrigin_OnlyInNaturalState()
        {
            Assert.True(BeastScaleRules.ShouldSampleOrigin(false, false));
            Assert.False(BeastScaleRules.ShouldSampleOrigin(true, false));
            Assert.False(BeastScaleRules.ShouldSampleOrigin(false, true));
            Assert.False(BeastScaleRules.ShouldSampleOrigin(true, true));
        }

        [Fact]
        public void SanitizeOrigin_FallsBackToOneWhenUnsampledOrUnusable()
        {
            Assert.Equal(1f, BeastScaleRules.SanitizeOrigin(new Scale3(0f, 0f, 0f), true).Y, 3);
            Assert.Equal(1f, BeastScaleRules.SanitizeOrigin(new Scale3(-2f, 1f, 1f), true).Y, 3);
            Assert.Equal(1f, BeastScaleRules.SanitizeOrigin(new Scale3(float.NaN, 1f, 1f), true).Y, 3);
            Assert.Equal(1f, BeastScaleRules.SanitizeOrigin(new Scale3(float.PositiveInfinity, 1f, 1f), true).Y, 3);
            // 未采样时即便传入看似正常的数值也必须回落 1 倍
            Assert.Equal(1f, BeastScaleRules.SanitizeOrigin(new Scale3(1.5f, 1.5f, 1.5f), false).Y, 3);
            // 已采样且可用时原样采用
            Assert.Equal(1.5f, BeastScaleRules.SanitizeOrigin(new Scale3(1.5f, 1.5f, 1.5f), true).Y, 3);
        }

        [Fact]
        public void Compose_FormOnly_AppliesFormScale()
        {
            Scale3 result = BeastScaleRules.Compose(Scale3.One, 1.42f, 1f, true);
            Assert.Equal(1.42f, result.X, 3);
            Assert.Equal(1.42f, result.Y, 3);
            Assert.Equal(1.42f, result.Z, 3);
        }

        [Fact]
        public void Compose_TrueBodyEndingWhileStillInForm_DoesNotShrinkBackToOne()
        {
            Scale3 origin = Scale3.One;

            Scale3 formOnly = BeastScaleRules.Compose(origin, 1.42f, 1f, true);
            Assert.Equal(1.42f, formOnly.Y, 3);

            Scale3 formPlusTrueBody = BeastScaleRules.Compose(origin, 1.42f, 1.3f, true);
            Assert.Equal(1.42f * 1.3f, formPlusTrueBody.Y, 3);

            // 真身结束（trueBodyScale 归 1）但仍在附体中：必须保持附体体型，绝不缩回 1 倍
            Scale3 afterTrueBody = BeastScaleRules.Compose(origin, 1.42f, 1f, true);
            Assert.Equal(1.42f, afterTrueBody.Y, 3);
            Assert.NotEqual(1f, afterTrueBody.Y);
        }

        [Fact]
        public void Compose_FormExitWhileTrueBodyActive_KeepsTrueBodyScale()
        {
            Scale3 result = BeastScaleRules.Compose(Scale3.One, 1f, 1.3f, false);
            Assert.Equal(1.3f, result.Y, 3);
        }

        [Fact]
        public void Compose_BothEnded_RestoresOriginalScale()
        {
            Scale3 origin = new Scale3(1.2f, 1.2f, 1.2f);
            Scale3 result = BeastScaleRules.Compose(origin, 1f, 1f, false);
            Assert.Equal(1.2f, result.X, 3);
            Assert.Equal(1.2f, result.Y, 3);
            Assert.Equal(1.2f, result.Z, 3);
        }

        [Fact]
        public void Compose_RepeatedFormEntry_DoesNotInflate()
        {
            Scale3 origin = Scale3.One;
            float form = BeastFormRules.FormScale("S01");

            Scale3 first = BeastScaleRules.Compose(origin, form, 1f, true);

            // 第二次按 U（已在附体中）不得重新采样基准
            Assert.False(BeastScaleRules.ShouldSampleOrigin(true, false));
            Scale3 second = BeastScaleRules.Compose(origin, form, 1f, true);
            Assert.Equal(first.Y, second.Y, 3);

            // 反例：若错误地把已放大的体型当成新基准，体型会膨胀成 1.42^2
            Scale3 wrong = BeastScaleRules.Compose(first, form, 1f, true);
            Assert.True(wrong.Y > second.Y + 0.4f, "重入膨胀必须被规则排除");
        }

        [Fact]
        public void Compose_UnusableOriginFallsBackToOne()
        {
            Scale3 result = BeastScaleRules.Compose(new Scale3(0f, 0f, 0f), 1.42f, 1f, true);
            Assert.Equal(1.42f, result.Y, 3);
        }

        [Fact]
        public void TrueFormChildCompensation_KeepsWorldScaleInvariantAcrossFormToggle()
        {
            // 在玩家已处于附体×真身（1.42 * 1.3 = 1.846）状态下进入真身：
            // 1) 从带父级缩放的包围盒高度反推未缩放自然高度，不得把 1.846× 吃进 k
            // 注：这里 3.0m 是为补偿链验证选定的**合成值**，恰好落在 TrueFormNativeLargeThreshold 上沿；
            // S01 端内实测原始包围盒高是 7.66m（同为 >= 3.0m 的大兽档，k=1）。
            float parentCombined = 1.42f * 1.3f;
            float unscaledH = BeastScaleRules.UnscaledHeight(3.0f * parentCombined, parentCombined);
            Assert.Equal(3.0f, unscaledH, 3);

            float k = BeastFormRules.TrueFormScaleFactor(unscaledH, "S01");
            var desiredWorld = new Scale3(k, k, k);
            // 新规则：h >= 3.0m ⇒ k=1，真身视觉高度恒等于原始包围盒高（旧「硬上限压高」机制已退役）
            Assert.Equal(1f, k, 3);
            Assert.Equal(unscaledH, unscaledH * desiredWorld.Y, 3);

            // 2) 真身期间玩家根从 1.846 退出附体变回 1.3（或从 1.3 开启附体变成 1.846）：
            // 经 CompensateChildScale 补偿后，真身视觉的世界缩放始终等于 desiredWorld（不缩水 1/1.42，也不突破 MaxHeight）
            Scale3 childAtCombined = BeastScaleRules.CompensateChildScale(desiredWorld, new Scale3(parentCombined, parentCombined, parentCombined));
            Assert.Equal(desiredWorld.Y, parentCombined * childAtCombined.Y, 3);

            float parentTrueBodyOnly = 1.3f;
            Scale3 childAtTrueOnly = BeastScaleRules.CompensateChildScale(desiredWorld, new Scale3(parentTrueBodyOnly, parentTrueBodyOnly, parentTrueBodyOnly));
            Assert.Equal(desiredWorld.Y, parentTrueBodyOnly * childAtTrueOnly.Y, 3);
        }

        // ---------- 真身包围盒缩放（m8-trueform-native-size：大兽保原大 / 小兽放大两倍） ----------

        [Theory]
        [InlineData(3.0f, 1f)]      // 阈值本体：恰好 3.0m ⇒ 保持原大
        [InlineData(2.999f, 2f)]    // 阈值下沿：差 1mm 即进入小兽档（规则本性不连续，尘已知悉）
        [InlineData(0.21f, 2f)]     // 可测下沿：刚高过最小可测高 ⇒ 小兽档
        [InlineData(1f, 2f)]
        [InlineData(2.6f, 2f)]      // 旧硬上限值本身现在是「小兽」输入，不再是上限
        [InlineData(7.66f, 1f)]     // S01 端内实测原始高
        [InlineData(15.20f, 1f)]    // S04 冰霜龙母实测原始高（翼展 38.09）
        [InlineData(20f, 1f)]       // 巨人级超高包围盒不再被硬上限压低
        public void TrueFormScaleFactor_LargeKeepsOneSmallDoubles(float boundsHeight, float expected)
        {
            Assert.Equal(expected, BeastFormRules.TrueFormScaleFactor(boundsHeight, "B01"), 3);
        }

        [Theory]
        [InlineData("S01")]
        [InlineData("S04")]
        [InlineData("S08")]
        [InlineData("B01")]
        [InlineData("B21")]
        public void TrueFormScaleFactor_IgnoresSoulId_AllFollowBoundsHeight(string soulId)
        {
            // 新规则不按武魂分档：同一高度下任意 soulId（含曾经的 S08 特判与 Boss 档）结果一致
            Assert.Equal(1f, BeastFormRules.TrueFormScaleFactor(5f, soulId), 3);
            Assert.Equal(2f, BeastFormRules.TrueFormScaleFactor(1f, soulId), 3);
        }

        [Fact]
        public void TrueFormScaleFactor_S08NoLongerSpecialCased()
        {
            // 旧机制：S08 目标高 2.4 / 硬上限 3.0 ⇒ 20m 被压成 3.0m；
            // 新机制按原大处理：20m 就是 20m（巨人不再被缩小，也不存在任何硬上限）
            float k = BeastFormRules.TrueFormScaleFactor(20f, "S08");
            Assert.Equal(1f, k, 3);
            Assert.Equal(20f, 20f * k, 3);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.05f)]
        [InlineData(0.2f)]                    // 边界：恰等于最小可测高 ⇒ 不可测回落
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void TrueFormScaleFactor_UnmeasurableBoundsKeepsScaleOne(float boundsHeight)
        {
            Assert.Equal(1f, BeastFormRules.TrueFormScaleFactor(boundsHeight, "S08"), 3);
        }

        // ---------- 爪击所有权：附体爪与限时爪互不踩踏 ----------

        [Fact]
        public void ClawOwnership_RepeatedBeginForm_DoesNotReSnapshot()
        {
            var claws = new ClawOwnership();
            Assert.True(claws.BeginForm());
            Assert.False(claws.BeginForm());
            Assert.True(claws.Active);
        }

        [Fact]
        public void ClawOwnership_FormExitDoesNotClearStillValidTimedClaw()
        {
            var claws = new ClawOwnership();
            claws.BeginTimed(100f, 30f);
            claws.BeginForm();

            // 附体结束（t=105，限时爪仍在 130 前有效）：不得恢复徒手
            Assert.False(claws.EndForm(105f));
            Assert.True(claws.Active);
            Assert.False(claws.Tick(110f, false, true));

            // 限时爪到期后才真正释放
            Assert.True(claws.Tick(130.5f, false, true));
            Assert.False(claws.Active);
        }

        [Fact]
        public void ClawOwnership_TrueBodyStyleTimedEndDoesNotClearFormClaw()
        {
            var claws = new ClawOwnership();
            claws.BeginForm();
            claws.BeginTimed(100f, 30f);

            // 限时爪提前结束（如真身切换清理限时窗口）：附体爪必须继续存在
            Assert.False(claws.EndTimed(101f));
            Assert.True(claws.Active);
            Assert.False(claws.Tick(9999f, true, true));
            Assert.True(claws.Active);

            // 只有附体结束才释放
            Assert.True(claws.EndForm(10000f));
            Assert.False(claws.Active);
        }

        [Fact]
        public void ClawOwnership_CategorySwitchReleasesFormClaw()
        {
            var claws = new ClawOwnership();
            claws.BeginForm();
            Assert.True(claws.Tick(10f, true, false));
            Assert.False(claws.Active);
        }

        [Fact]
        public void ClawOwnership_FormEndedExternallyReleasesFormClaw()
        {
            var claws = new ClawOwnership();
            claws.BeginForm();
            Assert.True(claws.Tick(10f, false, true));
            Assert.False(claws.Active);
        }

        [Fact]
        public void ClawOwnership_RepeatedBeginTimed_DoesNotStackDuration()
        {
            var claws = new ClawOwnership();
            Assert.True(claws.BeginTimed(0f, 30f));
            Assert.False(claws.BeginTimed(10f, 30f));
            Assert.Equal(40f, claws.TimedUntil, 3);
        }

        [Fact]
        public void ClawOwnership_ResetDropsAllOwnership()
        {
            var claws = new ClawOwnership();
            claws.BeginForm();
            claws.BeginTimed(0f, 30f);
            claws.Reset();
            Assert.False(claws.Active);
            Assert.False(claws.FormHeld);
            Assert.False(claws.TimedHeld);
        }

        // ---------- StatusLedger 解耦：附体账本与爪击/真身账本前缀隔离 ----------

        [Fact]
        public void StatusLedgerBeastForm_RemovingFormPrefixKeepsClawsAndTrueBody()
        {
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = BeastFormRules.BonusFor(BeastFormRules.CategoryBoss, "S01", 100, new SoulGrowthConfig());

            // 附体：按点数池 WriteSpecs 逐维写入（维度集随模板）+ 移速固定 10%
            int beastWrites = 0;
            foreach (SoulGrowthWriteSpec spec in SoulGrowthRules.WriteSpecs(bonus.Template))
            {
                float value = bonus.Value(spec.Dim);
                if (value <= 0f) continue;
                ledger.Apply(new StatusRequest { SourceKey = spec.SourceKey, Stat = spec.Stat, Value = value, Duration = 20f }, 100f);
                beastWrites++;
            }
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.SourceMove, Stat = StatusStat.MoveSpeedPct, Value = 10f, Duration = 20f }, 100f);
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.ClawSourceDamage, Stat = StatusStat.DamagePct, Value = 30f, Duration = 30f }, 100f);

            // 真身多键（Boss 真身写 dmg/hp/move/kbimm 四条，全部落 form:truebody: 前缀，25s 到期）
            foreach (var spec in TrueBodyRules.TrueBodyStatsFor("S01", BeastFormRules.CategoryBoss))
            {
                ledger.Apply(new StatusRequest { SourceKey = spec.SourceKey, Stat = spec.Stat, Value = spec.Value, Duration = 25f }, 100f);
            }

            // 附体（伤 60 / 体 72 / 体回 60 / 血 60）+ 爪 30 + 真身 60 = 150
            Assert.Equal(150f, ledger.GetStat(StatusStat.DamagePct, 101f, StatusCaps.Default), 3);
            Assert.Equal(72f, ledger.GetStat(StatusStat.StaminaMax, 101f, StatusCaps.Default), 3);
            Assert.Equal(60f, ledger.GetStat(StatusStat.StaminaRegen, 101f, StatusCaps.Default), 3);
            // 兽/Boss 生命走定值 MaxHpFlat；MaxHpPct 只留真身那 50
            Assert.Equal(60f, ledger.GetStat(StatusStat.MaxHpFlat, 101f, StatusCaps.Default), 3);
            Assert.Equal(50f, ledger.GetStat(StatusStat.MaxHpPct, 101f, StatusCaps.Default), 3);
            Assert.Equal(40f, ledger.GetStat(StatusStat.MoveSpeedPct, 101f, StatusCaps.Default), 3);
            Assert.Equal(1f, ledger.GetStat(StatusStat.KnockbackImmune, 101f, StatusCaps.Default), 3);

            // 附体结束：只撤销 form:beast: 的 5 条（S01 敏攻模板 4 维 + 移速），爪击与真身多键必须原样保留
            Assert.Equal(4, beastWrites);   // 伤/体/体回/血（每维 > 0）
            Assert.Equal(5, ledger.RemoveBySourcePrefix(BeastFormRules.SourcePrefix));
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpFlat, 101f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.StaminaMax, 101f, StatusCaps.Default), 3);
            Assert.Equal(50f, ledger.GetStat(StatusStat.MaxHpPct, 101f, StatusCaps.Default), 3);
            Assert.Equal(30f, ledger.GetStat(StatusStat.MoveSpeedPct, 101f, StatusCaps.Default), 3);
            Assert.Equal(1f, ledger.GetStat(StatusStat.KnockbackImmune, 101f, StatusCaps.Default), 3);
            Assert.Equal(90f, ledger.GetStat(StatusStat.DamagePct, 101f, StatusCaps.Default), 3);

            // 真身 25 秒先到期（多键一并清），限时爪 30 秒后到期
            Assert.Equal(30f, ledger.GetStat(StatusStat.DamagePct, 126f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MaxHpPct, 126f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.MoveSpeedPct, 126f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.KnockbackImmune, 126f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamagePct, 131f, StatusCaps.Default), 3);
        }

        [Fact]
        public void StatusLedgerBeastForm_ReEnterRefreshesInsteadOfStacking()
        {
            var ledger = new StatusLedger();
            SoulGrowthBonus bonus = BeastFormRules.BonusFor(BeastFormRules.CategoryBoss, "S08", 100, new SoulGrowthConfig());

            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.SourceDamage, Stat = StatusStat.DamagePct, Value = bonus.DamagePct, Duration = 20f }, 100f);
            ledger.Apply(new StatusRequest { SourceKey = BeastFormRules.SourceDamage, Stat = StatusStat.DamagePct, Value = bonus.DamagePct, Duration = 20f }, 110f);

            // 同源刷新到期时间而不是叠加数值（杜绝「账本 + 旧静态字段」双算）：S08 Boss 坦克伤害维 = 15
            Assert.Equal(15f, ledger.GetStat(StatusStat.DamagePct, 115f, StatusCaps.Default), 3);
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamagePct, 131f, StatusCaps.Default), 3);
        }

        [Fact]
        public void StatusLedgerBeastForm_SourcePrefixesAreDisjoint()
        {
            Assert.StartsWith(BeastFormRules.SourcePrefix, BeastFormRules.SourceDamage);
            Assert.StartsWith(BeastFormRules.SourcePrefix, BeastFormRules.SourceArmor);
            Assert.StartsWith(BeastFormRules.SourcePrefix, BeastFormRules.SourceHp);
            Assert.False(BeastFormRules.ClawSourceDamage.StartsWith(BeastFormRules.SourcePrefix, System.StringComparison.Ordinal));
            Assert.False(BeastFormRules.TrueBodySourceDamage.StartsWith(BeastFormRules.SourcePrefix, System.StringComparison.Ordinal));
        }

        // ---------- M4 工单 01 切片 A：染色哨兵、缩量量化与远端视觉规划 ----------

        [Fact]
        public void TintFor_AllBeastLikeSoulsPackNonZero_SentinelNeverCollidesWithDefault()
        {
            // 哨兵：dd_vis_tint 的 0 = 缺省。任何 beast/boss 武魂的 TintFor 打包值必须 > 0，
            // 否则显式染色会撞上缺省哨兵被当成「未染色」静默失效。
            int count = 0;
            foreach (var def in WuhunData.Embedded)
            {
                if (!BeastFormRules.IsBeastLike(def.Category)) continue;
                count++;
                int packed = BeastFormRules.TintFor(def.Id).ToColor24();
                Assert.True(packed > 0, def.Id + " 染色 24-bit 包不得为 0（撞 dd_vis_tint 缺省哨兵）");
            }
            Assert.Equal(36, count); // B01~B28 + S01~S08 全部覆盖
        }

        [Fact]
        public void QuantizeScale_ComposedS01TrueBody_RoundsToOnePointEightFive()
        {
            float composed = 1.42f * 1.3f; // 附体×真身复合倍率 1.846
            int q = BeastScaleRules.QuantizeScale(composed);
            Assert.Equal(216, q);
            float back = BeastScaleRules.DequantizeScale(q);
            Assert.Equal("1.85", back.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        [Fact]
        public void PlanRemoteVisual_DeadPlayerForcesFullClear()
        {
            var state = new PlayerVisualState(1f, true, "S01", 2, new[] { 100000 }, 216, 0xFF0000);
            RemoteVisualPlan plan = BeastScaleRules.PlanRemoteVisual(state, true, Scale3.One);

            Assert.True(plan.ClearOnly);
            Assert.Equal(0, plan.MorphMode);
            Assert.Equal("", plan.SoulId);
            Assert.Equal(1f, plan.WorldScale, 6); // 形态倍率归 1，宿主层再与远端原始基准合成复原
            Assert.False(plan.HasTint);
            Assert.Equal(BeastScaleRules.PlanSignatureClear, plan.Signature);
        }

        [Fact]
        public void PlanRemoteVisual_NoMorphOrNoSoulOrNullStateClears()
        {
            var noMorph = new PlayerVisualState(1f, true, "S01", 0, new[] { 100000 }, 200, 0x00FF00);
            Assert.True(BeastScaleRules.PlanRemoteVisual(noMorph, false, Scale3.One).ClearOnly);

            var emptySoul = new PlayerVisualState(1f, true, "", 1, new[] { 100000 }, 200, 0x00FF00);
            Assert.True(BeastScaleRules.PlanRemoteVisual(emptySoul, false, Scale3.One).ClearOnly);

            var nullSoul = new PlayerVisualState(1f, true, null, 1, new[] { 100000 }, 200, 0x00FF00);
            Assert.True(BeastScaleRules.PlanRemoteVisual(nullSoul, false, Scale3.One).ClearOnly);

            Assert.True(BeastScaleRules.PlanRemoteVisual(null, false, Scale3.One).ClearOnly);
        }

        [Fact]
        public void PlanRemoteVisual_MorphModeNormalizedToOneOrTwo()
        {
            var m1 = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0xFF0000);
            RemoteVisualPlan p1 = BeastScaleRules.PlanRemoteVisual(m1, false, Scale3.One);
            Assert.False(p1.ClearOnly);
            Assert.Equal(1, p1.MorphMode);
            Assert.Equal("S01", p1.SoulId);
            Assert.True(p1.HasTint);

            var m2 = new PlayerVisualState(1f, true, "S01", 2, System.Array.Empty<int>(), 107, 0xFF0000);
            Assert.Equal(2, BeastScaleRules.PlanRemoteVisual(m2, false, Scale3.One).MorphMode);

            // 未知高位模式位归一为 2，绝不让异常值穿透到远端
            var m9 = new PlayerVisualState(1f, true, "S01", 9, System.Array.Empty<int>(), 107, 0xFF0000);
            Assert.Equal(2, BeastScaleRules.PlanRemoteVisual(m9, false, Scale3.One).MorphMode);
        }

        [Fact]
        public void PlanRemoteVisual_ScaleBytePresent_WinsOverComposedFallback()
        {
            var state = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0xFF0000);
            RemoteVisualPlan plan = BeastScaleRules.PlanRemoteVisual(state, false, Scale3.One);

            Assert.Equal(BeastScaleRules.DequantizeScale(107), plan.WorldScale, 6);
            Assert.Equal(1f + 107f / 255f, plan.WorldScale, 6);
        }

        [Fact]
        public void PlanRemoteVisual_ScaleByteMissing_FallsBackToCompose()
        {
            var s01m1 = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 0, 0);
            RemoteVisualPlan form = BeastScaleRules.PlanRemoteVisual(s01m1, false, Scale3.One);
            Assert.Equal(1.42f, form.WorldScale, 3); // Boss 附体 FormScale

            var s01m2 = new PlayerVisualState(1f, true, "S01", 2, System.Array.Empty<int>(), 0, 0);
            RemoteVisualPlan trueBody = BeastScaleRules.PlanRemoteVisual(s01m2, false, Scale3.One);
            Assert.Equal(1.42f * 1.3f, trueBody.WorldScale, 3); // 真身额外 ×1.3

            // 非 1 的原始基准同样参与合成，体型基准漂移不得被吞
            var origin = new Scale3(1.2f, 1.2f, 1.2f);
            RemoteVisualPlan withOrigin = BeastScaleRules.PlanRemoteVisual(s01m1, false, origin);
            Assert.Equal(1.2f * 1.42f, withOrigin.WorldScale, 3);

            // 不可用基准回落 1 倍
            var broken = new Scale3(0f, float.NaN, -1f);
            RemoteVisualPlan sanitized = BeastScaleRules.PlanRemoteVisual(s01m1, false, broken);
            Assert.Equal(1.42f, sanitized.WorldScale, 3);
        }

        [Fact]
        public void PlanRemoteVisual_TintPackedPresentWins_AndMissingFallsBackToTintFor()
        {
            var explicitTint = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0xFF8C40);
            RemoteVisualPlan plan = BeastScaleRules.PlanRemoteVisual(explicitTint, false, Scale3.One);
            Assert.True(plan.HasTint);
            BeastTint expected = BeastTint.FromColor24(0xFF8C40);
            Assert.Equal(expected.R, plan.Tint.R, 6);
            Assert.Equal(expected.G, plan.Tint.G, 6);
            Assert.Equal(expected.B, plan.Tint.B, 6);
            Assert.Equal(1f, plan.Tint.A, 6);

            var fallbackTint = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0);
            RemoteVisualPlan fb = BeastScaleRules.PlanRemoteVisual(fallbackTint, false, Scale3.One);
            Assert.True(fb.HasTint);
            BeastTint tintFor = BeastFormRules.TintFor("S01");
            Assert.Equal(tintFor.R, fb.Tint.R, 6);
            Assert.Equal(tintFor.G, fb.Tint.G, 6);
            Assert.Equal(tintFor.B, fb.Tint.B, 6);
        }

        [Fact]
        public void PlanRemoteVisual_SignatureUsesSoulMorphScaleByteTintPackedFormat()
        {
            var state = new PlayerVisualState(1f, true, "S01", 2, System.Array.Empty<int>(), 216, 0xFF8C40);
            string sig = BeastScaleRules.PlanRemoteVisual(state, false, Scale3.One).Signature;
            Assert.Equal("S01:2:216:16747584", sig); // 0xFF8C40 = 16747584
        }

        [Fact]
        public void PlanRemoteVisual_SignatureChangesWithEveryVisualDimension()
        {
            var baseState = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0xFF0000);
            string sig = BeastScaleRules.PlanRemoteVisual(baseState, false, Scale3.One).Signature;

            // SoulId 变化
            var otherSoul = new PlayerVisualState(1f, true, "S02", 1, System.Array.Empty<int>(), 107, 0xFF0000);
            Assert.NotEqual(sig, BeastScaleRules.PlanRemoteVisual(otherSoul, false, Scale3.One).Signature);

            // MorphMode 变化
            var m2 = new PlayerVisualState(1f, true, "S01", 2, System.Array.Empty<int>(), 107, 0xFF0000);
            Assert.NotEqual(sig, BeastScaleRules.PlanRemoteVisual(m2, false, Scale3.One).Signature);

            // 缩放字节变化
            var scaleChanged = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 108, 0xFF0000);
            Assert.NotEqual(sig, BeastScaleRules.PlanRemoteVisual(scaleChanged, false, Scale3.One).Signature);

            // 染色包变化
            var tintChanged = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 107, 0x00FF00);
            Assert.NotEqual(sig, BeastScaleRules.PlanRemoteVisual(tintChanged, false, Scale3.One).Signature);

            // 降级路径下原始基准漂移（体型变化）同样改变签名，不被缓存闸门吞掉
            var originDrift = new PlayerVisualState(1f, true, "S01", 1, System.Array.Empty<int>(), 0, 0xFF0000);
            string fbSig = BeastScaleRules.PlanRemoteVisual(originDrift, false, Scale3.One).Signature;
            Assert.NotEqual(fbSig, BeastScaleRules.PlanRemoteVisual(originDrift, false, new Scale3(1.2f, 1.2f, 1.2f)).Signature);

            // 清场签名与任何激活签名都不同（防止缓存闸门把清场误判为无变化）
            Assert.NotEqual(sig, BeastScaleRules.PlanRemoteVisual(baseState, true, Scale3.One).Signature);
            Assert.NotEqual(fbSig, BeastScaleRules.PlanRemoteVisual(originDrift, true, Scale3.One).Signature);
        }
    }

    /// <summary>
    /// 器武魂留包波 F1（兽武魂放开武器）· 宿主源码锁：兽武魂附体不再禁持械。
    /// 原「附体期间禁止装备/使用其它武器」三件套（EquipItem 拦截补丁 / 规则函数 / cfg 诊断开关）已整片删除，
    /// 这里只锁「不许回来」：BeastForm.cs 的可执行代码面一旦重新出现禁装备判定或强制卸装调用，
    /// 等于把「附体只能用爪」重新装回游戏，本锁立刻红。注释不进靶面（为登记历史而写注释不该误红）。
    /// </summary>
    public sealed class BeastFormNoEquipBanSourceLockTests
    {
        [Fact]
        public void SourceLock_BeastFormHostNeverBlocksOrForceUnequipsGear()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "BeastForm.cs"));
            Assert.DoesNotContain("IsItemTypeBlockedInBeastForm", code);
            Assert.DoesNotContain("UnequipItem(", code);
        }

        [Fact]
        public void SourceLock_CoreRulesTableAlsoGone()
        {
            // 单删宿主不够：规则函数若还留在 Core，下一个人一行就能把禁令接回去。
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "BeastFormRules.cs"));
            Assert.DoesNotContain("IsItemTypeBlockedInBeastForm", code);
            Assert.DoesNotContain("s_blockedItemTypes", code);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            // 仓库 src 文件是 CRLF，File.ReadAllText 不归一化换行
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
