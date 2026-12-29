using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{    // 双轨「魂肴」（W22 灵肴鼎）的纯核心规则。
    // 轨道 A = 常规主食：占用原版 3 格食物栏，数值随等级与吸收魂环年份阶梯成长；
    // 轨道 B = 高阶特饮：不占食物栏，瞬回或短效爆发，带独立冷却且不得与原版蜜酒互相绕过冷却。
    // 这些规则零 Unity 依赖，宿主层（切片 B）只把它们翻译成 SharedData / CanEat / CanConsumeItem。
    public sealed class SoulFoodRulesTests
    {
        // ---------------- 目录：双轨各有自己的品种 ----------------

        [Fact]
        public void RecipeCatalogue_MealsOccupyFoodSlots_ElixirsDoNot()
        {
            var meals = new List<SoulFoodRecipe>();
            var elixirs = new List<SoulFoodRecipe>();
            foreach (var recipe in SoulFoodRules.Recipes)
            {
                if (recipe.Track == SoulFoodTrack.Meal) meals.Add(recipe);
                else elixirs.Add(recipe);
            }

            Assert.Equal(3, meals.Count);
            Assert.Equal(2, elixirs.Count);

            // 三条主食：高血肉肠 / 高耐甜点 / 回魂抗性炖菜，全部占用原版食物栏
            Assert.Equal("blood_sausage", meals[0].Id);
            Assert.Equal("DdFood_BloodSausage", meals[0].Prefab);
            Assert.Equal("高血肉肠", meals[0].DisplayName);
            Assert.Equal("stamina_pastry", meals[1].Id);
            Assert.Equal("DdFood_StaminaPastry", meals[1].Prefab);
            Assert.Equal("高耐甜点", meals[1].DisplayName);
            Assert.Equal("spirit_stew", meals[2].Id);
            Assert.Equal("DdFood_SpiritStew", meals[2].Prefab);
            Assert.Equal("回魂抗性炖菜", meals[2].DisplayName);

            // 两条特饮：瞬回特饮 / 爆发战饮，一律不占食物栏、无食物栏数值
            Assert.Equal("burst_elixir", elixirs[0].Id);
            Assert.Equal("DdFood_BurstElixir", elixirs[0].Prefab);
            Assert.Equal("fury_drink", elixirs[1].Id);
            Assert.Equal("DdFood_FuryDrink", elixirs[1].Prefab);

            foreach (var meal in meals)
            {
                Assert.True(SoulFoodRules.ComputeStats(meal.Id, 1, 10f).OccupiesFoodSlot, meal.Id + " 必须占用食物栏");
                Assert.Equal(SoulFoodRules.MealShelfLifeSeconds, meal.ShelfLifeSeconds, 3);
                Assert.Equal(0f, meal.IndependentCooldownSeconds, 3);
            }

            foreach (var elixir in elixirs)
            {
                Assert.False(SoulFoodRules.ComputeStats(elixir.Id, 1, 10f).OccupiesFoodSlot, elixir.Id + " 不得占用食物栏");
                Assert.Equal(0f, SoulFoodRules.ComputeStats(elixir.Id, 1, 10f).FoodHp, 3);
                Assert.Equal(0f, SoulFoodRules.ComputeStats(elixir.Id, 1, 10f).BurnTimeSeconds, 3);
                Assert.Equal(SoulFoodRules.ElixirShelfLifeSeconds, elixir.ShelfLifeSeconds, 3);
                Assert.True(elixir.IndependentCooldownSeconds > 0f, elixir.Id + " 必须带独立冷却");
            }
        }

        [Fact]
        public void RecipeCatalogue_DisplayNamesAreAllDistinct()
        {
            // 原版食物去重键 = 显示名（m_shared.m_name），重名会静默并格，永久防住
            var seen = new HashSet<string>();
            foreach (var recipe in SoulFoodRules.Recipes)
            {
                Assert.False(string.IsNullOrWhiteSpace(recipe.DisplayName), recipe.Id + " 显示名不得为空");
                Assert.True(seen.Add(recipe.DisplayName), "显示名重复：" + recipe.DisplayName);
            }
        }

        [Fact]
        public void RecipeLookup_AcceptsIdAndPrefabName_AndRejectsUnknownTokens()
        {
            Assert.Equal("spirit_stew", SoulFoodRules.Recipe("spirit_stew").Id);
            Assert.Equal("spirit_stew", SoulFoodRules.Recipe("DdFood_SpiritStew").Id);
            Assert.Equal("burst_elixir", SoulFoodRules.Recipe(" DdFood_BurstElixir ").Id);
            Assert.Null(SoulFoodRules.Recipe("dd_food_dragon_meat"));
            Assert.Null(SoulFoodRules.Recipe(""));
            Assert.Null(SoulFoodRules.Recipe(null));

            SoulFoodRecipe resolved;
            Assert.True(SoulFoodRules.TryResolveRecipe("fury_drink", out resolved));
            Assert.Equal(SoulFoodTrack.Elixir, resolved.Track);
            Assert.False(SoulFoodRules.TryResolveRecipe("mead_of_poems", out resolved));
            Assert.Null(resolved);
        }

        // ---------------- 主食：等级 + 魂环年份阶梯 ----------------

        [Fact]
        public void MealStats_AtLevelOneAndBaselineYear_EqualTheTableValues()
        {
            var sausage = SoulFoodRules.ComputeStats("blood_sausage", 1, 10f);
            Assert.Equal(SoulFoodTrack.Meal, sausage.Track);
            Assert.Equal(55f, sausage.FoodHp, 1);
            Assert.Equal(20f, sausage.FoodStamina, 1);
            Assert.Equal(0f, sausage.FoodEitrOrSpirit, 1);
            Assert.Equal(2.0f, sausage.RegenPerTick, 1);
            Assert.Equal(1800f, sausage.BurnTimeSeconds, 0);
        }

        [Fact]
        public void MealStats_ScaleToTimesTwoAndAHalfAtLevelNinetyNine()
        {
            var top = SoulFoodRules.ComputeStats("blood_sausage", 99, 10f);
            Assert.Equal(137.5f, top.FoodHp, 1);          // 55  × 2.50
            Assert.Equal(50f, top.FoodStamina, 1);        // 20  × 2.50
            Assert.Equal(5.0f, top.RegenPerTick, 1);      // 2.0 × 2.50
            Assert.Equal(1800f, top.BurnTimeSeconds, 0);  // 燃烧时长固定 1800，不随等级/年份放大

            Assert.Equal(2.5f, SoulFoodRules.LevelMultiplier(99), 3);
            Assert.Equal(1f, SoulFoodRules.LevelMultiplier(1), 3);
            Assert.Equal(1.75f, SoulFoodRules.LevelMultiplier(50), 3); // 1 级 → 99 级线性爬升的中点
        }

        [Fact]
        public void MealStats_RingYearMultiplierIsFifteenPercentPerDecade_CappedAtTimesOnePointSix()
        {
            // 每 ×10 年份 +15%，封顶 +60%（与 ArchetypeRules.RingYearMultiplier 同一口径）
            Assert.Equal(1.00f, SoulFoodRules.YearMultiplier(10f), 3);
            Assert.Equal(1.15f, SoulFoodRules.YearMultiplier(100f), 3);
            Assert.Equal(1.30f, SoulFoodRules.YearMultiplier(1000f), 3);
            Assert.Equal(1.45f, SoulFoodRules.YearMultiplier(10000f), 3);
            Assert.Equal(1.60f, SoulFoodRules.YearMultiplier(100000f), 3);
            Assert.Equal(1.60f, SoulFoodRules.YearMultiplier(1000000000f), 3); // 封顶后不再上涨

            var ancient = SoulFoodRules.ComputeStats("blood_sausage", 1, 100000f);
            Assert.Equal(88f, ancient.FoodHp, 1);          // 55  × 1.60
            Assert.Equal(32f, ancient.FoodStamina, 1);     // 20  × 1.60
            Assert.Equal(3.2f, ancient.RegenPerTick, 1);   // 2.0 × 1.60
            Assert.Equal(1800f, ancient.BurnTimeSeconds, 0);
        }

        [Fact]
        public void MealStats_LevelAndYearMultiplyTogether_AndOutOfRangeInputsClamp()
        {
            // 双满：99 级 × 10 万年 = 2.50 × 1.60 = ×4.00
            var both = SoulFoodRules.ComputeStats("blood_sausage", 99, 100000f);
            Assert.Equal(220f, both.FoodHp, 1);
            Assert.Equal(80f, both.FoodStamina, 1);
            Assert.Equal(8.0f, both.RegenPerTick, 1);
            Assert.Equal(1800f, both.BurnTimeSeconds, 0);

            // 越界输入一律钳制，不外溢成负值或天文数字
            Assert.Equal(55f, SoulFoodRules.ComputeStats("blood_sausage", 0, 1f).FoodHp, 1);
            Assert.Equal(55f, SoulFoodRules.ComputeStats("blood_sausage", -20, -5f).FoodHp, 1);
            Assert.Equal(220f, SoulFoodRules.ComputeStats("blood_sausage", 999, 1000000000f).FoodHp, 1);
        }

        [Fact]
        public void MealStats_AreMonotonicAcrossTheWholeLevelLadder()
        {
            foreach (var recipe in SoulFoodRules.Recipes)
            {
                if (recipe.Track != SoulFoodTrack.Meal) continue;

                float prevHp = -1f;
                for (int level = 1; level <= 99; level++)
                {
                    var stats = SoulFoodRules.ComputeStats(recipe.Id, level, 10f);
                    Assert.True(stats.FoodHp >= prevHp, recipe.Id + " 生命值必须随等级单调不减（等级 " + level + "）");
                    Assert.Equal(1800f, stats.BurnTimeSeconds, 0);
                    prevHp = stats.FoodHp;
                }

                Assert.True(prevHp > 0f, recipe.Id + " 99 级必须仍为正数");
            }
        }

        [Fact]
        public void MealStats_EachStapleKeepsItsOwnFocus()
        {
            // 血肠堆生命、甜点堆耐力、炖菜堆魂力与抗性
            Assert.True(SoulFoodRules.ComputeStats("blood_sausage", 1, 10f).FoodHp
                        > SoulFoodRules.ComputeStats("stamina_pastry", 1, 10f).FoodHp);
            Assert.True(SoulFoodRules.ComputeStats("stamina_pastry", 1, 10f).FoodStamina
                        > SoulFoodRules.ComputeStats("blood_sausage", 1, 10f).FoodStamina);
            Assert.Equal(40f, SoulFoodRules.ComputeStats("spirit_stew", 1, 10f).FoodEitrOrSpirit, 1);
            Assert.Equal(0f, SoulFoodRules.ComputeStats("blood_sausage", 1, 10f).FoodEitrOrSpirit, 1);
            Assert.Equal(20f, SoulFoodRules.Recipe("spirit_stew").ResistBonusPct, 3);
            Assert.Equal(0f, SoulFoodRules.Recipe("blood_sausage").ResistBonusPct, 3);
        }

        // ---------------- 特饮：不占格、瞬发、独立冷却 ----------------

        [Fact]
        public void ElixirStats_RestoreInstantly_AndScaleWithLevelAndYear()
        {
            var baseElixir = SoulFoodRules.ComputeElixirStats("burst_elixir", 1, 10f);
            Assert.Equal(SoulFoodTrack.Elixir, baseElixir.Track);
            Assert.False(baseElixir.OccupiesFoodSlot);
            Assert.Equal(60f, baseElixir.InstantHeal, 1);
            Assert.Equal(40f, baseElixir.InstantSpirit, 1);
            Assert.Equal(0f, baseElixir.BurstDamagePct, 1);
            Assert.Equal(20f, baseElixir.IndependentCooldownSeconds, 3);

            // 瞬回量跟等级/年份走，但独立冷却不变
            var top = SoulFoodRules.ComputeElixirStats("burst_elixir", 99, 10f);
            Assert.Equal(150f, top.InstantHeal, 1);   // 60 × 2.50
            Assert.Equal(100f, top.InstantSpirit, 1); // 40 × 2.50
            Assert.Equal(20f, top.IndependentCooldownSeconds, 3);

            var ancient = SoulFoodRules.ComputeElixirStats("burst_elixir", 1, 100000f);
            Assert.Equal(96f, ancient.InstantHeal, 1);  // 60 × 1.60
            Assert.Equal(64f, ancient.InstantSpirit, 1); // 40 × 1.60

            // 爆发战饮：攻击加成属平衡锚点，不随等级/年份放大
            var fury = SoulFoodRules.ComputeElixirStats("fury_drink", 99, 10000000f);
            Assert.Equal(25f, fury.BurstDamagePct, 1);
            Assert.Equal(12f, fury.BurstDurationSeconds, 1);
            Assert.Equal(0f, fury.InstantHeal, 1);
            Assert.Equal(30f, fury.IndependentCooldownSeconds, 3);

            // 主食走 ComputeElixirStats 拿到的是全 0（两条轨道数值互不混用）
            var mealThroughElixirApi = SoulFoodRules.ComputeElixirStats("blood_sausage", 99, 100000f);
            Assert.Equal(0f, mealThroughElixirApi.InstantHeal, 1);
            Assert.Equal(0f, mealThroughElixirApi.InstantSpirit, 1);
            Assert.Equal(0f, mealThroughElixirApi.IndependentCooldownSeconds, 3);
        }

        [Fact]
        public void ElixirDrink_IsBlockedWhileItsOwnCooldownRuns()
        {
            var cooling = SoulFoodRules.EvalElixirDrink(1000f, 1030f, 0f);
            Assert.False(cooling.Allowed);
            Assert.Equal(SoulFoodRules.ReasonElixirCooldown, cooling.ReasonKey);
            Assert.Equal(30f, cooling.ElixirRemainingSeconds, 3);
            Assert.Equal(0f, cooling.MeadWindowRemainingSeconds, 3);

            var ready = SoulFoodRules.EvalElixirDrink(1030f, 1030f, 0f);
            Assert.True(ready.Allowed);
            Assert.Equal("", ready.ReasonKey);
            Assert.Equal(0f, ready.ElixirRemainingSeconds, 3);
        }

        [Fact]
        public void ElixirDrink_IsBlockedInsideTheMeadMutualExclusionWindow()
        {
            // 特饮自身冷却已好（readyAt 已过），但刚灌过蜜酒 → 仍在互斥窗口内
            var blocked = SoulFoodRules.EvalElixirDrink(1010f, 1000f, 1030f);
            Assert.False(blocked.Allowed);
            Assert.Equal(SoulFoodRules.ReasonMeadWindow, blocked.ReasonKey);
            Assert.Equal(20f, blocked.MeadWindowRemainingSeconds, 3);

            // 两者同时生效时，报自己的冷却（更长的那个权威值）
            var both = SoulFoodRules.EvalElixirDrink(1010f, 1030f, 1020f);
            Assert.Equal(SoulFoodRules.ReasonElixirCooldown, both.ReasonKey);
            Assert.Equal(20f, both.ElixirRemainingSeconds, 3);
            Assert.Equal(10f, both.MeadWindowRemainingSeconds, 3);

            // 互斥窗口结束即放行
            Assert.True(SoulFoodRules.EvalElixirDrink(1030f, 1000f, 1030f).Allowed);
        }

        [Fact]
        public void ElixirAndMead_CannotLoopEachOther_CooldownIsNeverShortened()
        {
            // 喝特饮：同时开启自己的独立冷却 + 蜜酒互斥窗口
            var afterBurst = SoulFoodRules.AfterElixirDrink(SoulFoodRules.Recipe("burst_elixir"), 2000f);
            Assert.Equal(2020f, afterBurst.ElixirReadyAtSeconds, 3);
            Assert.Equal(2020f, afterBurst.MeadWindowEndsAtSeconds, 3);

            var afterFury = SoulFoodRules.AfterElixirDrink(SoulFoodRules.Recipe("fury_drink"), 2000f);
            Assert.Equal(2030f, afterFury.ElixirReadyAtSeconds, 3); // 30s 独立冷却
            Assert.Equal(2020f, afterFury.MeadWindowEndsAtSeconds, 3);

            // 喝原版蜜酒：只推开互斥窗口，绝不会把特饮冷却变短
            var afterMead = SoulFoodRules.AfterMeadDrink(2005f, afterFury.ElixirReadyAtSeconds);
            Assert.Equal(2030f, afterMead.ElixirReadyAtSeconds, 3);
            Assert.Equal(2025f, afterMead.MeadWindowEndsAtSeconds, 3);

            // 蜜酒窗口内灌特饮一定被拦，不可能绕出自己的 30s 冷却
            var verdict = SoulFoodRules.EvalElixirDrink(2010f, afterMead.ElixirReadyAtSeconds, afterMead.MeadWindowEndsAtSeconds);
            Assert.False(verdict.Allowed);
            Assert.Equal(SoulFoodRules.ReasonElixirCooldown, verdict.ReasonKey);
        }

        [Fact]
        public void ElixirStatusEffectNames_AreNamespacedApartFromVanillaMead()
        {
            string burst = SoulFoodRules.ElixirStatusEffectName("burst_elixir");
            string fury = SoulFoodRules.ElixirStatusEffectName("fury_drink");

            Assert.Equal("SE_DdFood_burst_elixir", burst);
            Assert.Equal("SE_DdFood_fury_drink", fury);
            Assert.NotEqual(burst, fury);
            Assert.True(SoulFoodRules.IsElixirEffectName(burst));
            Assert.True(SoulFoodRules.IsElixirEffectName(fury));

            // 原版蜜酒的 SE 一律 Potion*：两条特饮都不得占用这个名字空间
            Assert.True(SoulFoodRules.IsVanillaMeadEffectName("PotionHealth"));
            Assert.True(SoulFoodRules.IsVanillaMeadEffectName("PotionEitrMinor"));
            Assert.False(SoulFoodRules.IsVanillaMeadEffectName(burst));
            Assert.False(SoulFoodRules.IsElixirEffectName("PotionHealth"));
            Assert.False(SoulFoodRules.IsElixirEffectName(""));

            // 未知配方不得凭空造出 SE 名
            Assert.Equal("", SoulFoodRules.ElixirStatusEffectName("mead_of_poems"));
        }

        // ---------------- 防刷铁律：堆叠 / 价值 / 拆解 / 共享 ----------------

        [Fact]
        public void FoodItems_AreLockedToOneStackZeroValueNoDisassemblyAndShareable()
        {
            Assert.Equal(1, SoulFoodRules.MaxStackSize);
            Assert.Equal(0, SoulFoodRules.SellValue);
            Assert.False(SoulFoodRules.CanDisassemble);
            Assert.True(SoulFoodRules.AllowDropAndChestShare);

            // 单格堆叠：空格才能装，哪怕已有一个也叠不进去
            Assert.True(SoulFoodRules.CanStackOnto(0));
            Assert.False(SoulFoodRules.CanStackOnto(1));
            Assert.False(SoulFoodRules.CanStackOnto(9));

            // 价值 0 = 原版商人拒收；对照：带价物品仍可卖
            Assert.False(SoulFoodRules.CanBeSold(SoulFoodRules.SellValue));
            Assert.False(SoulFoodRules.CanBeSold(-5));
            Assert.True(SoulFoodRules.CanBeSold(10));

            // 丢地 / 存箱都是合法的队友救济通道
            Assert.True(SoulFoodRules.CanBeSharedOverWorld(true, false));
            Assert.True(SoulFoodRules.CanBeSharedOverWorld(false, true));
            Assert.False(SoulFoodRules.CanBeSharedOverWorld(false, false));

            // 每条配方都自带同一条铁律（不存在“某一道菜能堆叠”的例外）
            foreach (var recipe in SoulFoodRules.Recipes)
            {
                Assert.Equal(SoulFoodRules.MaxStackSize, recipe.MaxStackSize);
                Assert.Equal(SoulFoodRules.SellValue, recipe.SellValue);
                Assert.False(recipe.CanDisassemble);
                Assert.True(recipe.AllowDropAndChestShare);
            }
        }

        // ---------------- 制造技门禁：20~30s 冷却 + 较高耗魂 ----------------

        [Fact]
        public void ConjureCast_RejectsCooldownsOutsideTwentyToThirtySeconds()
        {
            var ok = SoulFoodRules.ValidateConjureCast(25f, 30f, 100f);
            Assert.True(ok.Allowed);
            Assert.Equal("", ok.ReasonKey);
            Assert.Equal(25f, ok.CooldownSeconds, 3);

            // 闭区间：[20, 30] 合法，越界一律拒
            Assert.True(SoulFoodRules.ValidateConjureCast(SoulFoodRules.ConjureCooldownMin, 30f, 100f).Allowed);
            Assert.True(SoulFoodRules.ValidateConjureCast(SoulFoodRules.ConjureCooldownMax, 30f, 100f).Allowed);
            Assert.Equal(SoulFoodRules.ReasonConjureCooldown, SoulFoodRules.ValidateConjureCast(19.9f, 30f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureCooldown, SoulFoodRules.ValidateConjureCast(30.1f, 30f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureCooldown, SoulFoodRules.ValidateConjureCast(0f, 30f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureCooldown, SoulFoodRules.ValidateConjureCast(float.NaN, 30f, 100f).ReasonKey);
        }

        [Fact]
        public void ConjureCast_RejectsCheapSpiritCosts_SoFoodCannotBeSpammedForFree()
        {
            Assert.Equal(20f, SoulFoodRules.MinConjureSpiritCost, 3);

            Assert.Equal(SoulFoodRules.ReasonConjureSpiritTooLow, SoulFoodRules.ValidateConjureCast(25f, 5f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureSpiritTooLow, SoulFoodRules.ValidateConjureCast(25f, 0f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureSpiritTooLow, SoulFoodRules.ValidateConjureCast(25f, 19.9f, 100f).ReasonKey);
            Assert.Equal(SoulFoodRules.ReasonConjureSpiritTooLow, SoulFoodRules.ValidateConjureCast(25f, float.NaN, 100f).ReasonKey);

            // 高耗魂是硬要求：正好等于下限才放行
            Assert.True(SoulFoodRules.ValidateConjureCast(25f, SoulFoodRules.MinConjureSpiritCost, 100f).Allowed);
        }

        [Fact]
        public void ConjureCast_RequiresEnoughSpirit_AndReportsTheShortfall()
        {
            var poor = SoulFoodRules.ValidateConjureCast(25f, 45f, 20f);
            Assert.False(poor.Allowed);
            Assert.Equal(SoulFoodRules.ReasonSpiritInsufficient, poor.ReasonKey);
            Assert.Equal(25f, poor.SpiritShortfall, 3);

            // 恰好够也能放行（不吃回头回蓝）
            Assert.True(SoulFoodRules.ValidateConjureCast(25f, 45f, 45f).Allowed);
        }

        [Fact]
        public void EveryRecipe_CarriesLegalConjureCooldownAndElixirCooldown()
        {
            foreach (var recipe in SoulFoodRules.Recipes)
            {
                Assert.InRange(recipe.ConjureCooldownSeconds, SoulFoodRules.ConjureCooldownMin, SoulFoodRules.ConjureCooldownMax);
                Assert.True(
                    SoulFoodRules.ValidateConjureCast(recipe.ConjureCooldownSeconds, SoulFoodRules.MinConjureSpiritCost, 100f).Allowed,
                    recipe.Id + " 的制造技冷却必须落在 20~30 秒");

                if (recipe.Track == SoulFoodTrack.Elixir)
                {
                    Assert.InRange(recipe.IndependentCooldownSeconds, SoulFoodRules.ConjureCooldownMin, SoulFoodRules.ConjureCooldownMax);
                }
            }
        }

        // ---------------- 世界时间保质期 ----------------

        [Fact]
        public void ShelfLife_CountsDownOnWorldTimeSeconds_AndExpiresAtTheBoundary()
        {
            const float created = 5000f;

            // 主食 1800s：到点即过期（半开区间判过期，避免“永远差 1 秒”的擦边循环）
            Assert.False(SoulFoodRules.IsExpired(created, SoulFoodRules.MealShelfLifeSeconds, 5001f));
            Assert.False(SoulFoodRules.IsExpired(created, SoulFoodRules.MealShelfLifeSeconds, 6799f));
            Assert.True(SoulFoodRules.IsExpired(created, SoulFoodRules.MealShelfLifeSeconds, 6800f));
            Assert.True(SoulFoodRules.IsExpired(created, SoulFoodRules.MealShelfLifeSeconds, 99999f));

            Assert.Equal(1799f, SoulFoodRules.RemainingShelfLifeSeconds(created, SoulFoodRules.MealShelfLifeSeconds, 5001f), 3);
            Assert.Equal(0f, SoulFoodRules.RemainingShelfLifeSeconds(created, SoulFoodRules.MealShelfLifeSeconds, 7000f), 3);

            // 特饮 900s：更短
            Assert.False(SoulFoodRules.IsExpired(created, SoulFoodRules.ElixirShelfLifeSeconds, 5899f));
            Assert.True(SoulFoodRules.IsExpired(created, SoulFoodRules.ElixirShelfLifeSeconds, 5900f));
        }

        [Fact]
        public void ShelfLife_EachTrackHasItsOwnShelfWindow()
        {
            Assert.Equal(1800f, SoulFoodRules.MealShelfLifeSeconds, 3);
            Assert.Equal(900f, SoulFoodRules.ElixirShelfLifeSeconds, 3);

            foreach (var recipe in SoulFoodRules.Recipes)
            {
                float expected = recipe.Track == SoulFoodTrack.Meal
                    ? SoulFoodRules.MealShelfLifeSeconds
                    : SoulFoodRules.ElixirShelfLifeSeconds;
                Assert.Equal(expected, recipe.ShelfLifeSeconds, 3);

                // 同一时刻、同一世界时间：主食还能吃的时候，特饮已经坏了
                const float born = 1000f;
                float now = 1000f + SoulFoodRules.ElixirShelfLifeSeconds;
                Assert.True(SoulFoodRules.IsExpired(born, recipe.ShelfLifeSeconds, now) == (recipe.Track == SoulFoodTrack.Elixir));
            }
        }

        [Fact]
        public void ShelfLife_DegenerateInputsNeverProduceImmortalFood()
        {
            // 保质期为 0 / 负数 = 一生成就坏（配置写错绝不等于“永不过期”）
            Assert.True(SoulFoodRules.IsExpired(1000f, 0f, 1000f));
            Assert.True(SoulFoodRules.IsExpired(1000f, -1f, 1000f));
            Assert.True(SoulFoodRules.IsExpired(1000f, float.NaN, 1000f));

            // NaN 时间戳一律按已过期处理（保守）
            Assert.True(SoulFoodRules.IsExpired(float.NaN, 1800f, 2000f));
            Assert.True(SoulFoodRules.IsExpired(1000f, 1800f, float.NaN));

            // 世界时间回拨（now < created）：不判过期，但剩余秒数绝不得超过原本的保质期
            Assert.False(SoulFoodRules.IsExpired(1000f, 1800f, 500f));
            Assert.Equal(1800f, SoulFoodRules.RemainingShelfLifeSeconds(1000f, 1800f, 500f), 3);
            Assert.Equal(0f, SoulFoodRules.RemainingShelfLifeSeconds(1000f, 1800f, 9999f), 3);
            Assert.Equal(0f, SoulFoodRules.RemainingShelfLifeSeconds(1000f, -50f, 1000f), 3);
        }

        // ---------------- `conjure_food` 原语计划 → 魂肴规格 ----------------

        private static string ActiveRow(
            string skillId,
            string cd,
            string spiritCost,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler)
        {
            return string.Join("|", new[]
            {
                skillId, "W22", "3", "辅助", "灵肴", "测试魂肴", "tpl_support",
                cd, spiritCost, "0", "0", "self", "", delivery, deliveryParams, payloads, handler
            });
        }

        private static SkillPrimitivePlan CompilePlan(
            string skillId,
            string cd,
            string spiritCost,
            string delivery,
            string deliveryParams,
            string payloads,
            string handler)
        {
            var errors = new List<string>();
            string text = SkillV2Fixture.ActiveHeader + "\n" + ActiveRow(skillId, cd, spiritCost, delivery, deliveryParams, payloads, handler) + "\n";
            var rows = SkillCsvV2Parser.ParseActiveCsv(text, "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(rows[0], out plan, out error), error);
            Assert.NotNull(plan);
            return plan;
        }

        [Fact]
        public void ParseConjureFoodSpec_ReadsRecipeTierBatchAndCooldownFromThePrimitivePlan()
        {
            // `flag` 点名魂肴品种、`value` 是品阶、`cooldown` 是制造技冷却，
            // `delivery_params.count` 是本批产出数（conjure 技如需多份产出，用 chain_jump 承载份数；
            // R4a 起 multi_hit 形态已真删，改由 chain_jump 取证同一条读 count 的口径），
            // `spirit_cost` 照抄技能行
            var plan = CompilePlan(
                "W22_A01", "25", "40", "chain_jump", "count=2",
                "set_cooldown_or_flag:flag=spirit_stew,cooldown=25,value=3", "conjure_food");

            SoulFoodRecipeSpec spec;
            Assert.True(SoulFoodRules.TryParseConjureFoodSpec(plan, out spec));
            Assert.NotNull(spec);
            Assert.Equal("W22_A01", spec.SkillId);
            Assert.Equal("spirit_stew", spec.RecipeId);
            Assert.Equal(SoulFoodTrack.Meal, spec.Track);
            Assert.Equal("DdFood_SpiritStew", spec.Prefab);
            Assert.Equal(3, spec.Tier);
            Assert.Equal(2, spec.BatchCount);
            Assert.Equal(25f, spec.CooldownSeconds, 3);
            Assert.Equal(40f, spec.SpiritCost, 3);
            Assert.Equal(SoulFoodRules.MealShelfLifeSeconds, spec.ShelfLifeSeconds, 3);
            Assert.True(spec.OccupiesFoodSlot);
        }

        [Fact]
        public void ParseConjureFoodSpec_RecognisesElixirTrackByRecipeToken()
        {
            var plan = CompilePlan(
                "W22_A05", "30", "45", "instant", "",
                "set_cooldown_or_flag:flag=burst_elixir,cooldown=30,value=0", "conjure_food");

            SoulFoodRecipeSpec spec;
            Assert.True(SoulFoodRules.TryParseConjureFoodSpec(plan, out spec));
            Assert.Equal(SoulFoodTrack.Elixir, spec.Track);
            Assert.Equal("DdFood_BurstElixir", spec.Prefab);
            Assert.False(spec.OccupiesFoodSlot);
            Assert.Equal(1, spec.BatchCount);                 // 未声明 count 时默认一批只出一份
            Assert.Equal(20f, spec.IndependentCooldownSeconds, 3);
            Assert.Equal(SoulFoodRules.ElixirShelfLifeSeconds, spec.ShelfLifeSeconds, 3);
        }

        [Fact]
        public void ParseConjureFoodSpec_FallsBackToSkillCdAndThenToRecipeCooldown()
        {
            // payload 没写 cooldown → 用技能行 cd
            var bySkillCd = CompilePlan(
                "W22_A01", "22", "40", "instant", "",
                "set_cooldown_or_flag:flag=blood_sausage,value=1", "conjure_food");
            SoulFoodRecipeSpec spec;
            Assert.True(SoulFoodRules.TryParseConjureFoodSpec(bySkillCd, out spec));
            Assert.Equal(22f, spec.CooldownSeconds, 3);

            // payload 与技能行都没写 → 用配方的制造技冷却
            var byRecipe = CompilePlan(
                "W22_A02", "0", "40", "instant", "",
                "set_cooldown_or_flag:flag=stamina_pastry", "conjure_food");
            Assert.True(SoulFoodRules.TryParseConjureFoodSpec(byRecipe, out spec));
            Assert.Equal(SoulFoodRules.Recipe("stamina_pastry").ConjureCooldownSeconds, spec.CooldownSeconds, 3);
            Assert.Equal(0, spec.Tier);
        }

        [Fact]
        public void ParseConjureFoodSpec_ClampsBatchAndTierToSafeBounds()
        {
            var plan = CompilePlan(
                "W22_A03", "25", "40", "chain_jump", "count=9",
                "set_cooldown_or_flag:flag=fury_drink,cooldown=25,value=99", "conjure_food");

            SoulFoodRecipeSpec spec;
            Assert.True(SoulFoodRules.TryParseConjureFoodSpec(plan, out spec));
            Assert.Equal(SoulFoodRules.MaxBatchCount, spec.BatchCount);
            Assert.Equal(SoulFoodRules.MaxTier, spec.Tier);
        }

        [Fact]
        public void ParseConjureFoodSpec_RejectsPlansThatAreNotFoodHooksOrNameUnknownFood()
        {
            SoulFoodRecipeSpec spec;

            // 1) 没有 special_handler
            var plain = CompilePlan(
                "W22_A01", "25", "40", "instant", "",
                "heal_resource:resource=hp,amount=50", "");
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(plain, out spec));
            Assert.Null(spec);

            // 2) 钩子不是 conjure_food
            var otherHook = CompilePlan(
                "B10_A01", "25", "40", "instant", "",
                "set_cooldown_or_flag:flag=blood_sausage,cooldown=25,value=1", "spawn_obstacle");
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(otherHook, out spec));

            // 3) 钩子对但没有任何 set_cooldown_or_flag 负载 → 无法得知要做哪一道菜
            var noFlagPayload = CompilePlan(
                "W22_A01", "25", "40", "instant", "",
                "heal_resource:resource=hp,amount=50", "conjure_food");
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(noFlagPayload, out spec));

            // 4) flag 点了一个目录里不存在的魂肴
            var unknownFood = CompilePlan(
                "W22_A01", "25", "40", "instant", "",
                "set_cooldown_or_flag:flag=dd_food_dragon_meat,cooldown=25,value=1", "conjure_food");
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(unknownFood, out spec));

            // 5) null 计划不得抛异常
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(null, out spec));
            Assert.Null(spec);
        }

        [Fact]
        public void ParseConjureFoodSpec_RejectsCooldownOutsideTheTwentyToThirtySecondWindow()
        {
            var tooLong = CompilePlan(
                "W22_A01", "45", "40", "instant", "",
                "set_cooldown_or_flag:flag=blood_sausage,cooldown=45,value=1", "conjure_food");
            SoulFoodRecipeSpec spec;
            Assert.False(SoulFoodRules.TryParseConjureFoodSpec(tooLong, out spec));
            Assert.Null(spec);
        }
        [Fact]
        public void ShelfLife_CustomDataContract_RecordsBornAtShelfAndExpiry()
        {
            // 宿主（切片 B）把这五个键写进 `ItemData.m_customData`，随物品走
            Assert.Equal("dd_food_kind", SoulFoodRules.KeyFoodKind);
            Assert.Equal("dd_food_recipe", SoulFoodRules.KeyFoodRecipe);
            Assert.Equal("dd_food_born", SoulFoodRules.KeyCreatedAt);
            Assert.Equal("dd_food_shelf", SoulFoodRules.KeyShelfLife);
            Assert.Equal("dd_food_expire", SoulFoodRules.KeyExpiresAt);
            Assert.Equal("dd_food_cd_until", SoulFoodRules.KeyElixirReadyAt);
            Assert.Equal("dd_food_mead_until", SoulFoodRules.KeyMeadWindowEndsAt);

            // 到期时间戳与 IsExpired 必须同口径：到期那一卡就是过期那一刻
            const float born = 12345f;
            float expires = SoulFoodRules.ExpiresAtSeconds(born, SoulFoodRules.MealShelfLifeSeconds);
            Assert.Equal(14145f, expires, 3);
            Assert.False(SoulFoodRules.IsExpired(born, SoulFoodRules.MealShelfLifeSeconds, expires - 0.01f));
            Assert.True(SoulFoodRules.IsExpired(born, SoulFoodRules.MealShelfLifeSeconds, expires));

            // 退化保质期 → 到期时间就是出生时刻（一生成就坏）
            Assert.Equal(born, SoulFoodRules.ExpiresAtSeconds(born, 0f), 3);
            Assert.Equal(born, SoulFoodRules.ExpiresAtSeconds(born, -1f), 3);
        }

        // ---------------- W22 觉醒池与包激活施法权限 ----------------

        [Fact]
        public void FoodSoul_IsInTheAwakeningPools_AndCanCastStraightFromTheBackpack()
        {
            // 觉醒池：第 56 武魂属 weapon 类，器武魂定向觉醒能直接抽到它
            var def = WuhunData.ById("W22");
            Assert.NotNull(def);
            Assert.Equal("weapon", def.Category);
            Assert.Equal("灵肴鼎", def.Name);

            var rolled = WuhunData.Roll("weapon", () => 0f, count => count - 1);
            Assert.Equal("W22", rolled.Id);

            // 包激活：零平砍的非战斗饮具，留在背包即可施法
            var inBag = new SoulActivationInput
            {
                IsAwakened = true,
                SoulId = "W22",
                SoulCategory = "weapon",
                HasSoulboundInInventory = true
            };
            var allowed = SoulActivationRules.Evaluate(inBag);
            Assert.True(allowed.Allowed);
            Assert.Equal(SoulActivationClass.InventoryUtility, allowed.Class);
            Assert.Equal("", allowed.DenyReasonKey);

            // 连背包都不留就拒绝，而且不能靠「手持酒杯」蒙混过关
            var notInBag = new SoulActivationInput
            {
                IsAwakened = true,
                SoulId = "W22",
                SoulCategory = "weapon",
                HasSoulboundInInventory = false,
                IsHoldingSoulboundWeapon = true
            };
            var denied = SoulActivationRules.Evaluate(notInBag);
            Assert.False(denied.Allowed);
            Assert.Equal(SoulActivationRules.ReasonNeedSoul, denied.DenyReasonKey);

            // 与战斗器武魂仍分属不同档（2026-12-06 留包波后「留包」对两者都成立，差别只剩「没手持时伤害/赋能位被拒」）：
            //   W01 = HeldCombatWeapon（留包即生效，但没手持武魂武器时伤害/赋能类魂技由技能粒度门拒放）
            //   W22 = InventoryUtility（从不装备，留包即可施放）
            Assert.Equal(SoulActivationClass.HeldCombatWeapon, SoulActivationRules.Classify("W01", "weapon"));
            Assert.Equal(SoulActivationClass.InventoryUtility, SoulActivationRules.Classify("W22", "weapon"));

            // 未觉醒时无论背包如何都不放行
            var notAwakened = new SoulActivationInput { SoulId = "W22", SoulCategory = "weapon", HasSoulboundInInventory = true };
            Assert.False(SoulActivationRules.Evaluate(notAwakened).Allowed);
        }

        // ---------------- 切片 B：customData 编解码、保质期与蜜酒双向互斥 ----------------

        [Fact]
        public void Codec_RoundTripsItemMetadataAndEvaluatesWorldTimeExpiry()
        {
            var data = new Dictionary<string, string>();
            var stew = SoulFoodRules.Recipe("spirit_stew");
            SoulFoodCodec.WriteItemMetadata(data, stew, tier: 4, crafterLevel: 65, crafterRingYear: 10000f, bornAtSeconds: 1200f);

            Assert.Equal("meal", data[SoulFoodRules.KeyFoodKind]);
            Assert.Equal("spirit_stew", data[SoulFoodRules.KeyFoodRecipe]);
            Assert.Equal("4", data[SoulFoodRules.KeyFoodTier]);
            Assert.Equal("65", data[SoulFoodCodec.KeyCrafterLevel]);
            Assert.Equal("10000", data[SoulFoodCodec.KeyCrafterRingYear]);

            SoulFoodItemSnapshot snap;
            Assert.True(SoulFoodCodec.TryReadItemMetadata(data, "", out snap));
            Assert.Equal("spirit_stew", snap.RecipeId);
            Assert.Equal(SoulFoodTrack.Meal, snap.Track);
            Assert.Equal(4, snap.Tier);
            Assert.Equal(65, snap.CrafterLevel);
            Assert.Equal(10000f, snap.CrafterRingYear, 1);
            Assert.False(snap.HasCorruptTimestamp);

            // 未过期：剩余 1500 秒
            bool expired;
            float remain;
            SoulFoodCodec.EvaluateExpiry(snap, 1500f, out expired, out remain);
            Assert.False(expired);
            Assert.Equal(1500f, remain, 1);

            // 恰好到期：判定过期
            SoulFoodCodec.EvaluateExpiry(snap, 3000f, out expired, out remain);
            Assert.True(expired);
            Assert.Equal(0f, remain, 1);
        }

        [Fact]
        public void Codec_TreatsCorruptOrMissingOrNanTimestampsConservatively()
        {
            var corrupt = new Dictionary<string, string>
            {
                { SoulFoodRules.KeyFoodRecipe, "burst_elixir" },
                { SoulFoodRules.KeyCreatedAt, "not-a-number" },
                { SoulFoodRules.KeyExpiresAt, "99999" }
            };
            SoulFoodItemSnapshot snap;
            Assert.True(SoulFoodCodec.TryReadItemMetadata(corrupt, "", out snap));
            Assert.True(snap.HasCorruptTimestamp);

            bool expired;
            float remain;
            SoulFoodCodec.EvaluateExpiry(snap, 100f, out expired, out remain);
            Assert.True(expired);
            Assert.Equal(0f, remain, 1);

            // 只改小 dd_food_expire 也会立刻生效判定过期
            var expiredOnly = new Dictionary<string, string>
            {
                { SoulFoodRules.KeyFoodRecipe, "blood_sausage" },
                { SoulFoodRules.KeyCreatedAt, "100" },
                { SoulFoodRules.KeyShelfLife, "1800" },
                { SoulFoodRules.KeyExpiresAt, "250" }
            };
            Assert.True(SoulFoodCodec.TryReadItemMetadata(expiredOnly, "", out snap));
            SoulFoodCodec.EvaluateExpiry(snap, 260f, out expired, out remain);
            Assert.True(expired);

            // 已识别为魂肴（dd_food_recipe）却缺失任何时间戳：保守判为已过期，绝不补写续命
            var noTimestamp = new Dictionary<string, string>
            {
                { SoulFoodRules.KeyFoodRecipe, "spirit_stew" },
                { SoulFoodRules.KeyFoodTier, "3" }
            };
            Assert.True(SoulFoodCodec.TryReadItemMetadata(noTimestamp, "", out snap));
            Assert.False(snap.HasTimestampMetadata);
            Assert.False(snap.HasCorruptTimestamp);
            SoulFoodCodec.EvaluateExpiry(snap, 100f, out expired, out remain);
            Assert.True(expired, "缺失 dd_food_expire/出生时间的魂肴必须保守判过期");
            Assert.Equal(0f, remain, 1);
        }

        [Fact]
        public void ComputeConjureCooldownAfterCdr_NeverBreaksTwentySecondFloor()
        {
            // 无论 CDR 把冷却压到多低，造食技冷却都不得低于 20 秒防刷门槛
            Assert.Equal(20f, SoulFoodRules.ComputeConjureCooldownAfterCdr(20f, 50f), 3);   // 10 → 钳到 20
            Assert.Equal(20f, SoulFoodRules.ComputeConjureCooldownAfterCdr(30f, 75f), 3);   // CDR 封顶 50% → 15 → 钳到 20
            Assert.Equal(30f, SoulFoodRules.ComputeConjureCooldownAfterCdr(30f, 0f), 3);    // 无 CDR 原值
            Assert.Equal(24f, SoulFoodRules.ComputeConjureCooldownAfterCdr(30f, 20f), 3);   // 20% CDR → 24
            Assert.Equal(20f, SoulFoodRules.ComputeConjureCooldownAfterCdr(-5f, 50f), 3);   // 退化配方 → 下限
            Assert.Equal(20f, SoulFoodRules.ComputeConjureCooldownAfterCdr(25f, float.NaN), 3); // 退化 CDR → 下限
        }

        [Fact]
        public void Codec_SupportsTierFallbackAndBuildsDualTrackTooltip()
        {
            // 仅有 dd_food_tier 时也能映射到阶梯成长并解析 prefab 回退
            var data = new Dictionary<string, string>
            {
                { SoulFoodRules.KeyFoodTier, "4" },
                { SoulFoodRules.KeyCreatedAt, "500" },
                { SoulFoodRules.KeyShelfLife, "900" },
                { SoulFoodRules.KeyExpiresAt, "1400" }
            };
            SoulFoodItemSnapshot snap;
            Assert.True(SoulFoodCodec.TryReadItemMetadata(data, "DdFood_BurstElixir", out snap));
            Assert.Equal("burst_elixir", snap.RecipeId);
            Assert.True(snap.CrafterLevel > 1);
            Assert.True(snap.CrafterRingYear >= 100f);

            string tipFresh = SoulFoodCodec.BuildTooltipBody(snap, 800f);
            Assert.Contains("品阶：4 阶", tipFresh);
            Assert.Contains("高阶魂肴特饮", tipFresh);
            Assert.Contains("剩余保质期：10分钟", tipFresh);
            Assert.Contains("单格堆叠上限 1", tipFresh);

            string tipExpired = SoulFoodCodec.BuildTooltipBody(snap, 1400f);
            Assert.Contains("已过期变质", tipExpired);
        }

        [Fact]
        public void Codec_BidirectionalMeadExclusionAndActiveMealRoundTrip()
        {
            // 喝完特饮后，20s 互斥期内禁止喝原版蜜酒
            float rem;
            Assert.False(SoulFoodCodec.CanDrinkVanillaMead(1005f, 1020f, out rem));
            Assert.Equal(15f, rem, 1);
            Assert.True(SoulFoodCodec.CanDrinkVanillaMead(1020f, 1020f, out rem));
            Assert.Equal(0f, rem, 1);

            // 跨重登主食档案编解码：保留制作者等级与年份，绝不回退 Lv.1
            var encoded = SoulFoodCodec.EncodeActiveMeals(new[]
            {
                new ActiveSoulMealRecord { Prefab = "DdFood_BloodSausage", CrafterLevel = 80, CrafterRingYear = 50000f, Tier = 5 },
                new ActiveSoulMealRecord { Prefab = "DdFood_SpiritStew", CrafterLevel = 99, CrafterRingYear = 100000f, Tier = 8 }
            });
            var decoded = SoulFoodCodec.DecodeActiveMeals(encoded);
            Assert.Equal(2, decoded.Count);
            Assert.Equal("DdFood_BloodSausage", decoded[0].Prefab);
            Assert.Equal(80, decoded[0].CrafterLevel);
            Assert.Equal(50000f, decoded[0].CrafterRingYear, 1);
            Assert.Equal("DdFood_SpiritStew", decoded[1].Prefab);
            Assert.Equal(99, decoded[1].CrafterLevel);
            Assert.Equal(100000f, decoded[1].CrafterRingYear, 1);
        }

        // ---------------- 拍板1：W22 A02/A03 占食物栏（真源 CSV flag → 配方 → 轨道全链路锁死） ----------------

        [Fact]
        public void W22ConjureFoodSkills_LockFoodSlotTracksAgainstTheRealCsv()
        {
            // 尘拍板1：W22 A02/A03 必须占食物栏（stamina_pastry / spirit_stew 均为主食轨道）；
            // A04/A05（burst_elixir / fury_drink）为高阶特饮不占食物栏。直接读真实 active_skill_defs.csv，
            // 锁定「CSV 行的 conjure_food flag → 配方 → Track / OccupiesFoodSlot」全链路，防未来误改。
            var rows = ParseRealActiveRows();

            SoulFoodRecipeSpec spec;
            Assert.True(TryCompileRealConjureFood(rows, "W22_A02", out spec), "W22_A02 无法解析为 conjure_food 计划");
            Assert.Equal("stamina_pastry", spec.RecipeId);
            Assert.Equal(SoulFoodTrack.Meal, spec.Track);
            Assert.True(spec.OccupiesFoodSlot, "W22_A02 必须占食物栏");

            Assert.True(TryCompileRealConjureFood(rows, "W22_A03", out spec), "W22_A03 无法解析为 conjure_food 计划");
            Assert.Equal("spirit_stew", spec.RecipeId);
            Assert.Equal(SoulFoodTrack.Meal, spec.Track);
            Assert.True(spec.OccupiesFoodSlot, "W22_A03 必须占食物栏");

            Assert.True(TryCompileRealConjureFood(rows, "W22_A04", out spec), "W22_A04 无法解析为 conjure_food 计划");
            Assert.Equal("burst_elixir", spec.RecipeId);
            Assert.Equal(SoulFoodTrack.Elixir, spec.Track);
            Assert.False(spec.OccupiesFoodSlot, "W22_A04 特饮不得占食物栏");

            Assert.True(TryCompileRealConjureFood(rows, "W22_A05", out spec), "W22_A05 无法解析为 conjure_food 计划");
            Assert.Equal("fury_drink", spec.RecipeId);
            Assert.Equal(SoulFoodTrack.Elixir, spec.Track);
            Assert.False(spec.OccupiesFoodSlot, "W22_A05 特饮不得占食物栏");
        }

        // ---------------- 随包数据锁：conjure_food 技能必须满足造食门禁（2026-12-26 回归防再犯） ----------------

        [Fact]
        public void ShippedV4_ConjureFoodSkills_SatisfyCastGate_CooldownAndSpirit()
        {
            // [2026-12-26 conjure_food 数据回归修复锁] 组合拳批 A「Step1 降代价」曾把 5 条 W22 造食技的
            // cd 与 cost_spirit 一起压成 1，撞破 SoulFoodRules.ValidateConjureCast（cd 20~30 秒、魂力 ≥20）
            // ⇒ 造食全被拒（1.6.0 端内回归 51 条 FAIL）。本锁读随包 v4：**所有** special_handler=conjure_food 的技能
            // 必须 cd∈[ConjureCooldownMin, ConjureCooldownMax] 且 cost_spirit≥MinConjureSpiritCost 且门禁放行；
            // 防未来降代价批再把它们压爆。
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "缺少随包内置库：" + path);
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(path);
            Assert.True(loaded.Ok, "内置库载入失败：" + loaded.Error);

            int checkedCount = 0;
            var violations = new List<string>();
            for (int i = 0; i < loaded.Defs.Count; i++)
            {
                SkillDefV3 def = loaded.Defs[i];
                if (def == null || def.SpecialHandler != SkillSpecialHandler.ConjureFood) continue;
                checkedCount++;
                string cd = def.Cd.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                string spirit = def.CostSpirit.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                if (float.IsNaN(def.Cd) || def.Cd < SoulFoodRules.ConjureCooldownMin || def.Cd > SoulFoodRules.ConjureCooldownMax)
                    violations.Add(def.SkillId + "：cd=" + cd + " 不在 [" + SoulFoodRules.ConjureCooldownMin + "," + SoulFoodRules.ConjureCooldownMax + "]");
                if (float.IsNaN(def.CostSpirit) || def.CostSpirit < SoulFoodRules.MinConjureSpiritCost)
                    violations.Add(def.SkillId + "：cost_spirit=" + spirit + " < " + SoulFoodRules.MinConjureSpiritCost);
                SoulFoodCastCheck gate = SoulFoodRules.ValidateConjureCast(def.Cd, def.CostSpirit, 1000f);
                if (!gate.Allowed)
                    violations.Add(def.SkillId + "：ValidateConjureCast 拒绝（魂力充足，reason=" + gate.ReasonKey + "）");
            }
            Assert.Equal(5, checkedCount);   // 随包 W22 造食五式（A01a~A05a）
            Assert.True(violations.Count == 0,
                "conjure_food 技能违反造食门禁（cd 20~30s / 魂力 ≥20）：" + string.Join("；", violations));
        }

        private static bool TryCompileRealConjureFood(List<ActiveSkillRowV2> rows, string skillId, out SoulFoodRecipeSpec spec)
        {
            spec = null;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].SkillId != skillId) continue;
                SkillPrimitivePlan plan;
                string error;
                if (!SkillPrimitivePlan.TryCompile(rows[i], out plan, out error)) return false;
                return SoulFoodRules.TryParseConjureFoodSpec(plan, out spec);
            }
            return false;
        }

        private static List<ActiveSkillRowV2> ParseRealActiveRows()
        {
            string path = Path.Combine(RepoRoot(), "data", "active_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(
                new UTF8Encoding(false).GetString(File.ReadAllBytes(path)), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            return rows;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
