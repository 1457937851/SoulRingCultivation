using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    [Collection("StaticRuntimeState")]
    public sealed class LocalizationTests : IDisposable
    {
        private readonly bool _origEnglish;

        public LocalizationTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        [Fact]
        public void T_ReturnsChineseByDefault_AndEnglishWhenEnabled()
        {
            L.UseEnglish = false;
            Assert.Equal("武魂觉醒仪式", L.T("awaken_title"));

            L.UseEnglish = true;
            Assert.Equal("Martial Soul Awakening", L.T("awaken_title"));
        }

        [Fact]
        public void T_ReturnsKeyItself_WhenKeyIsUnknown()
        {
            Assert.Equal("non_existent_key_123", L.T("non_existent_key_123"));
        }

        [Fact]
        public void F_FormatsArguments_AndFallsBackSafelyOnBadFormatArgs()
        {
            L.UseEnglish = false;
            // 洗练成本已从铜锭切换为固定木材×10 + 石头×10；多余参数被安全忽略
            Assert.Equal("消耗：木材×10 + 石头×10", L.F("reroll_cost", 10));

            L.UseEnglish = true;
            Assert.Equal("Cost: Wood x10 + Stone x10", L.F("reroll_cost", 10));
        }

        [Fact]
        public void PoolCardBodies_RenderWithPoolSpecificPlaceholders()
        {
            L.UseEnglish = false;

            // 三卡正文占位符互不相同：random 4 占位、beast 1 占位（纯兽池不含 Boss）、weapon 1 占位。
            // beast 卡单占位（{0}=Total），与器卡同构；本处锁定正确渲染结果。
            Assert.Equal(
                "从全部 49 种武魂随机觉醒：器武魂 47% · 兽武魂 47% · Boss 武魂 6%\n器武魂外观档位在觉醒时一次性随机确定，此后不再随等级变化",
                L.F("awaken_pool_random_body",
                    AwakenRerollRules.AwakenPoolSpecs.RandomPoolTotal,
                    AwakenRerollRules.AwakenPoolSpecs.RandomWeaponPct,
                    AwakenRerollRules.AwakenPoolSpecs.RandomBeastPct,
                    AwakenRerollRules.AwakenPoolSpecs.RandomBossPct));

            Assert.Equal(
                "兽武魂 21 种定向觉醒\nBoss 武魂仅在随机觉醒/洗练中出现",
                L.F("awaken_pool_beast_body", AwakenRerollRules.AwakenPoolSpecs.BeastPoolTotal));

            Assert.Equal(
                "器武魂 20 种定向觉醒\n器武魂外观档位在觉醒时一次性随机确定，此后不再随等级变化",
                L.F("awaken_pool_weapon_body", AwakenRerollRules.AwakenPoolSpecs.WeaponPoolTotal));
        }

        [Fact]
        public void AwakenConfirmKeys_AreBilingualAndInterpolateCategoryName()
        {
            // 奖池卡整卡可点的二次确认浮层文案：zh/en 双语均有，正文含类别名插值
            Assert.Equal("确认觉醒", L.T("awaken_confirm_title"));
            Assert.Equal("确认觉醒", L.T("awaken_confirm_yes"));
            string zh = L.F("awaken_confirm_body", "定向器武魂（20 种）");
            Assert.Contains("定向器武魂（20 种）", zh);
            Assert.Contains("不可撤销", zh);

            L.UseEnglish = true;
            Assert.Equal("Confirm Awakening", L.T("awaken_confirm_title"));
            Assert.Equal("Awaken", L.T("awaken_confirm_yes"));
            string en = L.F("awaken_confirm_body", "Weapon souls (20)");
            Assert.Contains("Weapon souls (20)", en);
            Assert.Contains("cannot be undone", en);
        }

        [Fact]
        public void AwakenChooseHint_MentionsClickAndDigits()
        {
            // 整卡可点后提示行必须告知「点击卡片」（同时保留 1/2/3 键盘通道）
            string zh = L.T("awaken_choose_hint");
            Assert.Contains("点击卡片", zh);
            Assert.Contains("1 / 2 / 3", zh);

            L.UseEnglish = true;
            string en = L.T("awaken_choose_hint");
            Assert.Contains("Click a card", en);
            Assert.Contains("1 / 2 / 3", en);
        }

        [Theory]
        [InlineData("weapon", false, "器武魂")]
        [InlineData("beast", false, "兽武魂")]
        [InlineData("boss", false, "Boss 兽武魂")]
        [InlineData("weapon", true, "Weapon Soul")]
        [InlineData("beast", true, "Beast Soul")]
        [InlineData("boss", true, "Boss Beast Soul")]
        [InlineData("custom", false, "custom")]
        public void SoulCategoryName_TranslatesKnownCategories_AndPassesThroughUnknown(
            string category, bool useEnglish, string expected)
        {
            L.UseEnglish = useEnglish;
            Assert.Equal(expected, L.SoulCategoryName(category));
        }
    }
}
