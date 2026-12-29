using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // M5-11 切片 A：器真身弹道 & 辅助食物 纯数学规则锁（TrueBodyProjectileRules + TrueBodyRules 规格分配）。
    // 权威 = m5-proposal-tables.md §H + 监工拍板 P1~P5 + m5-11-probe.md。
    public sealed class TrueBodyProjectileRulesTests
    {
        // ---------- 五项数值锁（§H 定稿） ----------

        [Theory]
        [InlineData(10f, 12f)]
        [InlineData(0f, 0f)]
        [InlineData(25f, 30f)]
        public void ApplyVelocity_MultipliesBy1_2(float baseVel, float expected)
        {
            Assert.Equal(expected, TrueBodyProjectileRules.ApplyVelocity(baseVel), 3);
        }

        [Theory]
        [InlineData(4f, 4.6f)]
        [InlineData(0f, 0f)]
        [InlineData(10f, 11.5f)]
        public void ApplyTtl_MultipliesBy1_15(float baseTtl, float expected)
        {
            Assert.Equal(expected, TrueBodyProjectileRules.ApplyTtl(baseTtl), 3);
        }

        [Fact]
        public void PierceTargetCount_IsFourTotal()
        {
            Assert.Equal(4, TrueBodyProjectileRules.PierceTargetCount);
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(3, 4)]
        [InlineData(0, 1)]
        public void ApplyProjectileCount_AddsOne(int baseCount, int expected)
        {
            Assert.Equal(expected, TrueBodyProjectileRules.ApplyProjectileCount(baseCount));
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(3, 4)]
        [InlineData(0, 1)]
        public void ApplyProjectileCount_AbsoluteAssignment_IdempotentFromStableBase(int baseProjectiles, int expected)
        {
            // 切片 F：绝对赋值幂等。宿主每次从 BaseShared 原版 prefab 读稳定 base（不是上一版 +1 结果），
            // 连续两次 Apply 结果一致；若误把上一版结果当 base 再 Apply 会累加（这正是要防的重复累加）。
            int first = TrueBodyProjectileRules.ApplyProjectileCount(baseProjectiles);
            int second = TrueBodyProjectileRules.ApplyProjectileCount(baseProjectiles);
            Assert.Equal(expected, first);
            Assert.Equal(first, second);                                      // 幂等：同一稳定 base 两次结果一致
            Assert.Equal(expected + 1, TrueBodyProjectileRules.ApplyProjectileCount(first)); // 反模式：把结果再 Apply 会累加
        }

        [Theory]
        [InlineData(100f, 125f)]
        [InlineData(0f, 0f)]
        [InlineData(80f, 100f)]
        public void ApplyFoodValue_MultipliesBy1_25(float baseValue, float expected)
        {
            Assert.Equal(expected, TrueBodyProjectileRules.ApplyFoodValue(baseValue), 3);
        }

        // ---------- archetype 分流 ----------

        [Theory]
        [InlineData("W07")] // 弓
        [InlineData("W08")] // 弩
        public void ProjectileSpecFor_BowCrossbow_SpeedAndPierceOnly(string soulId)
        {
            var spec = TrueBodyRules.ProjectileSpecFor(soulId, "weapon");
            Assert.NotNull(spec);
            Assert.Equal(1.2f, spec.Value.SpeedMultiplier, 3);
            Assert.Equal(1f, spec.Value.TtlMultiplier, 3);   // 弓弩无射程加成（§H 射程属法杖）
            Assert.Equal(4, spec.Value.PierceTargetCount);
        }

        [Fact]
        public void ProjectileSpecFor_Staff_RangeOnly()
        {
            var spec = TrueBodyRules.ProjectileSpecFor("W10", "weapon");
            Assert.NotNull(spec);
            Assert.Equal(1f, spec.Value.SpeedMultiplier, 3); // 法杖无弹速加成（§H 弹速属弓弩）
            Assert.Equal(1.15f, spec.Value.TtlMultiplier, 3);
            Assert.Equal(0, spec.Value.PierceTargetCount);   // 法杖无穿透
        }

        [Theory]
        [InlineData("W01", "weapon")] // 近战
        [InlineData("W18", "weapon")] // 盾
        [InlineData("W15", "weapon")] // 辅助工具
        [InlineData("W22", "weapon")] // 辅助食物
        [InlineData("B01", "beast")]  // 兽
        [InlineData("S01", "boss")]   // Boss
        public void ProjectileSpecFor_NoProjectileArchetypes_Null(string soulId, string category)
        {
            Assert.Null(TrueBodyRules.ProjectileSpecFor(soulId, category));
        }

        [Fact]
        public void FoodSpecFor_OnlySupportFood()
        {
            var spec = TrueBodyRules.FoodSpecFor("W22", "weapon");
            Assert.NotNull(spec);
            Assert.Equal(1.25f, spec.Value.FoodValueMultiplier, 3);

            Assert.Null(TrueBodyRules.FoodSpecFor("W15", "weapon")); // 工具不食物
            Assert.Null(TrueBodyRules.FoodSpecFor("W07", "weapon")); // 弓
            Assert.Null(TrueBodyRules.FoodSpecFor("B01", "beast"));
        }

        [Fact]
        public void WeaponFactorsFor_StaffHasProjectileBonusAndDestroyFalse()
        {
            var staff = TrueBodyRules.WeaponFactorsFor("W10", "weapon");
            Assert.Equal(1, staff.ProjectilesExtra);
            Assert.True(staff.ForceDestroyPreviousProjectileFalse);

            // 弓弩/盾/近战/兽：无弹数加成、不强制毁前弹
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W07", "weapon").ProjectilesExtra);
            Assert.False(TrueBodyRules.WeaponFactorsFor("W07", "weapon").ForceDestroyPreviousProjectileFalse);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W18", "weapon").ProjectilesExtra);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("W01", "weapon").ProjectilesExtra);
            Assert.Equal(0, TrueBodyRules.WeaponFactorsFor("B01", "beast").ProjectilesExtra);
        }

        // ---------- scope 纯函数正负例（P4 红线） ----------

        [Fact]
        public void IsLocalPlayerTrueBodyWeaponAttack_OnlyAllThreeTrue()
        {
            Assert.True(TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(true, true, true));

            // 任一缺位即 false
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(false, true, true)); // 远端玩家
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(true, false, true)); // 非真身期
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(true, true, false)); // 魂技弹道（非武器普攻）
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodyWeaponAttack(false, false, false));
        }

        // ---------- 食物 scope 纯函数（切片 C：本地 + 真身 + W22 辅助食物档） ----------

        [Fact]
        public void IsLocalPlayerTrueBodySupportFood_OnlyAllThreeTrue()
        {
            Assert.True(TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(true, true, true));

            // 任一缺位即 false
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(false, true, true)); // 远端玩家
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(true, false, true)); // 非真身期
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(true, true, false)); // 非辅助食物档（W22 以外）
            Assert.False(TrueBodyProjectileRules.IsLocalPlayerTrueBodySupportFood(false, false, false));
        }

        // ---------- 穿透计数纯数学（P1：共 4 目标 / R3：去重，切片 B） ----------

        [Fact]
        public void ConsumePierceTarget_FourNewTargets_StopsOnFourth()
        {
            int remaining = TrueBodyProjectileRules.PierceTargetCount; // 4
            // 前 3 个新目标不停止，第 4 个停止（共 4 目标，P1）
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(3, remaining);
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(2, remaining);
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(1, remaining);
            Assert.True(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(0, remaining);
        }

        [Fact]
        public void ConsumePierceTarget_DuplicateTarget_DoesNotConsume()
        {
            int remaining = 4;
            // 同一角色多 collider 二次命中：不消耗额度、不停止（R3）
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, false));
            Assert.Equal(4, remaining);
        }

        [Fact]
        public void ConsumePierceTarget_AtZeroOrNegative_NoFurtherConsume()
        {
            int remaining = 0;
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(0, remaining);

            remaining = -1;
            Assert.False(TrueBodyProjectileRules.ConsumePierceTarget(ref remaining, true));
            Assert.Equal(-1, remaining);
        }

        // ---------- 食物不含 regen（P2） ----------

        [Fact]
        public void ApplyFoodContribution_ScalesFoodPortionOnly_NotBaseOrRegen()
        {
            // P2：只放大食物贡献（总值 − 基值）；基值保留，m_foodRegen 走独立通道不进本函数
            float baseHp = 25f;
            float totalHp = 100f; // 25 基值 + 75 食物
            Assert.Equal(25f + 75f * 1.25f, TrueBodyProjectileRules.ApplyFoodContribution(baseHp, totalHp), 3);

            // 无食物贡献（total == base）→ 原样返回：不放大基值（也不触碰 regen）
            Assert.Equal(baseHp, TrueBodyProjectileRules.ApplyFoodContribution(baseHp, baseHp), 3);

            // eitr 基值 = 0 → 等价直接乘
            Assert.Equal(40f * 1.25f, TrueBodyProjectileRules.ApplyFoodContribution(0f, 40f), 3);
        }
    }
}
