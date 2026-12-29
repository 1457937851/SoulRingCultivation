using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // S9a（B08/B09，2026-12-17）：器武魂工具伤害分量（chop / pickaxe）纯规则锁
    //
    // 依据（D14 原版资产实测，仓外 E:/tools/dd-tmp/d14-resist/）：
    //   · 原版斧 prefab = slash + chop（石斧 15+20 … 金斧 176+90）；
    //     原版镐 prefab = pierce + pickaxe（石镐 15+15 … 黑金属镐 49+49）。
    //   · 所有普通生物与全部世界 Boss 对 chop/pickaxe 的抗性 = 4 Ignore（乘 0）；
    //     只有 4 个例外生物吃工具分量：StoneGolem(pickaxe=6 VeryWeak)、TrollFrost 本体(pickaxe=2 Weak)/
    //     弱点头(pickaxe=6 VeryWeak)、Barka(chop=0 Normal)、BogWitchKvastur(chop=2 Weak)。
    //   · 树只吃 chop（其余全 Immune）、矿只吃 pickaxe（其余全 Immune）。
    // 方案 B（监工依 D14 裁定）：原 8 口径主伤 = 配置伤害 D 不动，源 prefab 带 chop/pickaxe 就等值追加一份。
    //   ⇒ 对 Ignore 目标的「有效伤害」逐点不变；砍树/挖矿恢复满额；4 个例外生物按原版机制加伤。
    // ============================================================================================
    public sealed class SoulWeaponToolDamageTests
    {
        private const float D = 137.5f;

        // 原版 HitData.DamageModifier 枚举整数值（反编译 HitData.cs:67-79）
        private const int Normal = 0;
        private const int Resistant = 1;
        private const int Weak = 2;
        private const int Immune = 3;
        private const int Ignore = 4;
        private const int VeryResistant = 5;
        private const int VeryWeak = 6;
        private const int SlightlyResistant = 7;
        private const int SlightlyWeak = 8;

        private static float ModMult(int mod)
        {
            switch (mod)
            {
                case Resistant: return 0.5f;
                case Weak: return 1.5f;
                case Immune: return 0f;
                case Ignore: return 0f;
                case VeryResistant: return 0.25f;
                case VeryWeak: return 2f;
                case SlightlyResistant: return 0.75f;
                case SlightlyWeak: return 1.25f;
                default: return 1f; // Normal
            }
        }

        // 复刻原版 HitData.ApplyResistance 的逐分量抗性乘区（不含护甲：原版 ApplyArmor 只缩放 8 口径 + nonPlayer，
        // 不吃 chop/pickaxe，见反编译 HitData.cs:424-438）。
        private static float Effective(SoulWeaponRules.DamageVector v, int blunt, int slash, int pierce, int chop, int pickaxe)
        {
            return v.BluntValue * ModMult(blunt) + v.SlashValue * ModMult(slash) + v.PierceValue * ModMult(pierce)
                 + v.ChopValue * ModMult(chop) + v.PickaxeValue * ModMult(pickaxe);
        }

        private static float FieldOf(SoulWeaponRules.DamageVector v, string type)
        {
            switch (type)
            {
                case SoulWeaponRules.Blunt: return v.BluntValue;
                case SoulWeaponRules.Slash: return v.SlashValue;
                case SoulWeaponRules.Pierce: return v.PierceValue;
                case SoulWeaponRules.Fire: return v.FireValue;
                case SoulWeaponRules.Frost: return v.FrostValue;
                case SoulWeaponRules.Poison: return v.PoisonValue;
                case SoulWeaponRules.Lightning: return v.LightningValue;
                case SoulWeaponRules.Spirit: return v.SpiritValue;
                default: return 0f;
            }
        }

        [Fact]
        public void SourcePrefabWithChop_AddsEqualChop_AndKeepsMainSlashUnchanged()
        {
            // 石斧 prefab：slash 15 + chop 20（主伤 slash，带 chop）
            var oldVec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D);
            var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, 20f, 0f);

            // 原 8 口径分量（主伤 slash = 配置伤害 D）逐字不变
            Assert.Equal(D, vec.SlashValue, 3);
            Assert.Equal(oldVec.BluntValue, vec.BluntValue, 3);
            Assert.Equal(oldVec.SlashValue, vec.SlashValue, 3);
            Assert.Equal(oldVec.PierceValue, vec.PierceValue, 3);
            Assert.Equal(oldVec.FireValue, vec.FireValue, 3);
            Assert.Equal(oldVec.FrostValue, vec.FrostValue, 3);
            Assert.Equal(oldVec.PoisonValue, vec.PoisonValue, 3);
            Assert.Equal(oldVec.LightningValue, vec.LightningValue, 3);
            Assert.Equal(oldVec.SpiritValue, vec.SpiritValue, 3);
            // 额外加一份等值 chop；不得凭空出现 pickaxe
            Assert.Equal(D, vec.ChopValue, 3);
            Assert.Equal(0f, vec.PickaxeValue, 3);
            // Total 仍是 8 口径合计（既有语义不动）；工具分量走独立通道
            Assert.Equal(D, vec.Total, 3);
            Assert.Equal(D, vec.ToolTotal, 3);
            // 老 4 参调用（未传源工具分量）产出工具分量恒 0
            Assert.Equal(0f, oldVec.ChopValue);
            Assert.Equal(0f, oldVec.PickaxeValue);
            Assert.Equal(0f, oldVec.ToolTotal, 3);
            // 主伤类型判据不受工具分量影响
            Assert.Equal(SoulWeaponRules.Slash, SoulWeaponRules.MainDamageType(vec));
        }

        [Fact]
        public void SourcePrefabWithPickaxe_AddsEqualPickaxe_AndKeepsMainPierceUnchanged()
        {
            // 石镐 prefab：pierce 15 + pickaxe 15（主伤 pierce，带 pickaxe）
            var oldVec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D);
            var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D, 0f, 15f);

            Assert.Equal(D, vec.PierceValue, 3);
            Assert.Equal(oldVec.PierceValue, vec.PierceValue, 3);
            Assert.Equal(oldVec.SlashValue, vec.SlashValue, 3);
            Assert.Equal(oldVec.BluntValue, vec.BluntValue, 3);
            Assert.Equal(D, vec.PickaxeValue, 3);
            Assert.Equal(0f, vec.ChopValue, 3);
            Assert.Equal(D, vec.Total, 3);
            Assert.Equal(D, vec.ToolTotal, 3);
            Assert.Equal(0f, oldVec.PickaxeValue);
            Assert.Equal(SoulWeaponRules.Pierce, SoulWeaponRules.MainDamageType(vec));
        }

        [Fact]
        public void SourcePrefabWithBothToolComponents_KeepsBoth()
        {
            // 当前映射表无此类 prefab；纯规则层锁住「两者都带 ⇒ 两者都保留」不让未来数据漏掉
            var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, 20f, 15f);
            Assert.Equal(D, vec.SlashValue, 3);
            Assert.Equal(D, vec.ChopValue, 3);
            Assert.Equal(D, vec.PickaxeValue, 3);
            Assert.Equal(D, vec.Total, 3);
            Assert.Equal(2f * D, vec.ToolTotal, 3);
            Assert.Equal(SoulWeaponRules.Slash, SoulWeaponRules.MainDamageType(vec));
        }

        [Fact]
        public void SourcePrefabWithoutToolComponents_ProducesZeroToolComponent()
        {
            // 源两值都 0 ⇒ 不凭空造工具分量（即使武魂是 W02 斧，也只看源 prefab 值）
            var w02NoSource = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, 0f, 0f);
            Assert.Equal(0f, w02NoSource.ChopValue);
            Assert.Equal(0f, w02NoSource.PickaxeValue);
            Assert.Equal(0f, w02NoSource.ToolTotal, 3);
            Assert.Equal(D, w02NoSource.SlashValue, 3);

            var w15NoSource = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D, 0f, 0f);
            Assert.Equal(0f, w15NoSource.ChopValue);
            Assert.Equal(0f, w15NoSource.PickaxeValue);
            Assert.Equal(D, w15NoSource.PierceValue, 3);

            // 负值同样视为「不带」（不产生负伤害分量）
            var negative = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, -5f, -5f);
            Assert.Equal(0f, negative.ChopValue);
            Assert.Equal(0f, negative.PickaxeValue);

            // 配置伤害 <= 0 ⇒ 整份 Empty（工具分量也不产生）
            var zeroDmg = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, 0f, 20f, 20f);
            Assert.Equal(0f, zeroDmg.Total, 3);
            Assert.Equal(0f, zeroDmg.ToolTotal, 3);
            Assert.Equal(0f, zeroDmg.ChopValue);
            Assert.Equal(0f, zeroDmg.PickaxeValue);
        }

        [Fact]
        public void MainDamageType_IgnoresToolComponents_AndIsIdenticalToBefore()
        {
            // 工具分量即使远大于 8 口径，也不参与主伤类型判定（判据语义不动）
            Assert.Equal(SoulWeaponRules.Slash, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 10f, 0f, 0f, 0f, 0f, 0f, 0f, 999f, 999f)));
            // 8 口径全 0 + 只有工具分量 ⇒ 仍是 None（不是 chop / pickaxe）
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 500f, 500f)));
            // 平手顺序与既有口径一致
            Assert.Equal(SoulWeaponRules.Slash, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(0f, 10f, 10f, 0f, 0f, 0f, 0f, 0f, 500f, 500f)));
            Assert.Equal(SoulWeaponRules.Blunt, SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(3f, 3f, 3f, 3f, 3f, 3f, 3f, 3f, 999f, 999f)));

            // 逐组回归保护：给既有测试覆盖的 8 口径向量加上任意工具分量，MainDamageType 必须逐组相同
            var groups = new[]
            {
                new SoulWeaponRules.DamageVector(30f, 0f, 0f, 0f, 0f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 20f, 0f, 0f, 0f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 0f, 9f, 0f, 0f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 12f, 0f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 12f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 40f, 0f, 0f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 10f, 10f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 7f),
                new SoulWeaponRules.DamageVector(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f),
                new SoulWeaponRules.DamageVector(-5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f),
            };
            foreach (var v in groups)
            {
                string before = SoulWeaponRules.MainDamageType(v);
                string after = SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(
                    v.BluntValue, v.SlashValue, v.PierceValue, v.FireValue, v.FrostValue, v.PoisonValue,
                    v.LightningValue, v.SpiritValue, 1234f, 5678f));
                Assert.Equal(before, after);
            }
        }

        [Fact]
        public void EightArgConstructor_KeepsOldSemantics_WithZeroToolComponents()
        {
            var v = new SoulWeaponRules.DamageVector(1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f);
            Assert.Equal(0f, v.ChopValue);
            Assert.Equal(0f, v.PickaxeValue);
            Assert.Equal(0f, v.ToolTotal);
            Assert.Equal(36f, v.Total, 3);
            Assert.Equal(SoulWeaponRules.Spirit, SoulWeaponRules.MainDamageType(v));

            var empty = SoulWeaponRules.DamageVector.Empty;
            Assert.Equal(0f, empty.Total, 3);
            Assert.Equal(0f, empty.ToolTotal, 3);
            Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.MainDamageType(empty));

            var slash = SoulWeaponRules.ToVector(SoulWeaponRules.Slash, 42f);
            Assert.Equal(42f, slash.SlashValue, 3);
            Assert.Equal(0f, slash.ChopValue);
            Assert.Equal(0f, slash.PickaxeValue);
            Assert.Equal(42f, slash.Total, 3);
            Assert.Equal(0f, slash.ToolTotal, 3);
        }

        // ⑦ 参数化：D14 原版实测的全部 20 个带工具分量的映射 prefab（W02 斧 9 档 / W15 镐 5 档 / W20 战斧 6 档）
        [Theory]
        [InlineData("AxeStone", "W02", 0, SoulWeaponRules.Slash, 15f, 20f, 0f)]
        [InlineData("AxeWood", "W02", 1, SoulWeaponRules.Slash, 1f, 1f, 0f)]
        [InlineData("AxeFlint", "W02", 2, SoulWeaponRules.Slash, 20f, 30f, 0f)]
        [InlineData("AxeBronze", "W02", 3, SoulWeaponRules.Slash, 40f, 40f, 0f)]
        [InlineData("AxeIron", "W02", 4, SoulWeaponRules.Slash, 60f, 50f, 0f)]
        [InlineData("AxeBlackMetal", "W02", 5, SoulWeaponRules.Slash, 100f, 60f, 0f)]
        [InlineData("AxeJotunBane", "W02", 6, SoulWeaponRules.Slash, 80f, 70f, 0f)]
        [InlineData("AxeBerzerkr", "W02", 7, SoulWeaponRules.Slash, 140f, 80f, 0f)]
        [InlineData("AxeGold", "W02", 8, SoulWeaponRules.Slash, 176f, 90f, 0f)]
        [InlineData("PickaxeStone", "W15", 0, SoulWeaponRules.Pierce, 15f, 0f, 15f)]
        [InlineData("PickaxeAntler", "W15", 1, SoulWeaponRules.Pierce, 18f, 0f, 18f)]
        [InlineData("PickaxeBronze", "W15", 2, SoulWeaponRules.Pierce, 25f, 0f, 25f)]
        [InlineData("PickaxeIron", "W15", 3, SoulWeaponRules.Pierce, 33f, 0f, 33f)]
        [InlineData("PickaxeBlackMetal", "W15", 4, SoulWeaponRules.Pierce, 49f, 0f, 49f)]
        [InlineData("BattleaxeWood", "W20", 0, SoulWeaponRules.Slash, 1f, 1f, 0f)]
        [InlineData("Battleaxe", "W20", 1, SoulWeaponRules.Slash, 70f, 40f, 0f)]
        [InlineData("BattleaxeCrystal", "W20", 2, SoulWeaponRules.Slash, 90f, 50f, 0f)]
        [InlineData("BattleaxeBlackmetal", "W20", 3, SoulWeaponRules.Slash, 110f, 60f, 0f)]
        [InlineData("BattleaxeSkullSplittur", "W20", 4, SoulWeaponRules.Slash, 130f, 70f, 0f)]
        [InlineData("BattleaxeGold", "W20", 5, SoulWeaponRules.Slash, 188f, 90f, 0f)]
        public void VanillaToolPrefab_MainTypeAndToolChannel_MatchPrefabData(
            string prefab, string soulId, int tier, string mainType, float srcMain, float srcChop, float srcPickaxe)
        {
            // 原版 prefab 的 8+2 分量（只放主伤 + 工具分量；JotunBane 的 poison / Crystal 的 spirit 不在本锁范围）
            var vanilla = new SoulWeaponRules.DamageVector(
                mainType == SoulWeaponRules.Blunt ? srcMain : 0f,
                mainType == SoulWeaponRules.Slash ? srcMain : 0f,
                mainType == SoulWeaponRules.Pierce ? srcMain : 0f,
                0f, 0f, 0f, 0f, 0f, srcChop, srcPickaxe);

            // 原版主伤类型（只看 8 口径）与 D14 / D2 实测一致；工具分量归属与实测一致
            Assert.Equal(mainType, SoulWeaponRules.MainDamageType(vanilla));
            Assert.Equal(soulId == "W15", srcPickaxe > 0f);
            Assert.Equal(soulId != "W15", srcChop > 0f);
            Assert.True((srcChop > 0f) ^ (srcPickaxe > 0f), prefab + " 当前原版数据只带一种工具分量");

            // mod 输出：主伤 = 配置伤害 D（不变），额外等值工具分量
            var vec = SoulWeaponRules.BuildWeaponDamageVector(mainType, soulId, tier, D, srcChop, srcPickaxe);
            Assert.Equal(D, FieldOf(vec, mainType), 3);
            Assert.Equal(srcChop > 0f ? D : 0f, vec.ChopValue, 3);
            Assert.Equal(srcPickaxe > 0f ? D : 0f, vec.PickaxeValue, 3);
            Assert.Equal(D, vec.Total, 3);
            Assert.Equal(D, vec.ToolTotal, 3);
            Assert.Equal(mainType, SoulWeaponRules.MainDamageType(vec));
        }

        // ⑦ 附带：有原版伤害但不带工具分量的映射 prefab（全量扫描确认 0 个 chop/pickaxe）
        [Theory]
        [InlineData("SwordBronze", "W01", 1, SoulWeaponRules.Slash)]
        [InlineData("MaceBronze", "W03", 1, SoulWeaponRules.Blunt)]
        [InlineData("SpearBronze", "W04", 1, SoulWeaponRules.Pierce)]
        [InlineData("AtgeirBronze", "W05", 1, SoulWeaponRules.Pierce)]
        [InlineData("KnifeFlint", "W06", 0, SoulWeaponRules.Slash)]
        [InlineData("BowHuntsman", "W07", 3, SoulWeaponRules.Pierce)]
        [InlineData("CrossbowArbalest", "W08", 0, SoulWeaponRules.Pierce)]
        [InlineData("StaffFireball", "W10", 0, SoulWeaponRules.Blunt)]
        [InlineData("ShieldBanded", "W18", 2, SoulWeaponRules.Blunt)]
        [InlineData("THSwordKrom", "W19", 1, SoulWeaponRules.Slash)]
        [InlineData("SledgeDemolisher", "W21", 3, SoulWeaponRules.Blunt)]
        public void VanillaNonToolPrefabs_GetNoToolComponent(string prefab, string soulId, int tier, string mainType)
        {
            var vec = SoulWeaponRules.BuildWeaponDamageVector(mainType, soulId, tier, D, 0f, 0f);
            var old = SoulWeaponRules.BuildWeaponDamageVector(mainType, soulId, tier, D);
            Assert.True(vec.ChopValue == 0f && vec.PickaxeValue == 0f, prefab + " 不带工具分量，不得凭空产生");
            Assert.Equal(0f, vec.ChopValue);
            Assert.Equal(0f, vec.PickaxeValue);
            Assert.Equal(0f, vec.ToolTotal, 3);
            Assert.Equal(D, FieldOf(vec, mainType), 3);
            Assert.Equal(D, vec.Total, 3);
            Assert.Equal(old.BluntValue, vec.BluntValue, 3);
            Assert.Equal(old.SlashValue, vec.SlashValue, 3);
            Assert.Equal(old.PierceValue, vec.PierceValue, 3);
            Assert.Equal(old.FireValue, vec.FireValue, 3);
            Assert.Equal(old.FrostValue, vec.FrostValue, 3);
            Assert.Equal(old.PoisonValue, vec.PoisonValue, 3);
            Assert.Equal(old.LightningValue, vec.LightningValue, 3);
            Assert.Equal(old.SpiritValue, vec.SpiritValue, 3);
        }

        [Fact]
        public void HammerAndCultivator_ZeroSource_StayZero_ToolChannelDoesNotRescueThem()
        {
            // D17 发现：W16 天工锤(Hammer) / W17 丰饶耙(Cultivator) 原版 prefab m_damages 全 0、也无 chop/pickaxe，
            // 且 FallbackDamageType 返回 None ⇒ 本单的工具分量通道救不活它们（源工具分量 = 0 ⇒ 输出 0）。
            foreach (var soul in new[] { "W16", "W17" })
            {
                var vec = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.None, soul, 0, D, 0f, 0f);
                Assert.Equal(0f, vec.Total, 3);
                Assert.Equal(0f, vec.ToolTotal, 3);
                Assert.Equal(0f, vec.ChopValue);
                Assert.Equal(0f, vec.PickaxeValue);
                Assert.Equal(SoulWeaponRules.None, SoulWeaponRules.MainDamageType(vec));
            }
            // W22 灵肴鼎（Tankard）同样保持零伤害
            var tankard = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Blunt, "W22", 0, D, 0f, 0f);
            Assert.Equal(0f, tankard.Total, 3);
            Assert.Equal(0f, tankard.ToolTotal, 3);
        }

        // ★ 数值回归保护（本单最重要的安全网）：对 chop/pickaxe = Ignore 的目标，有效伤害前后逐点相同
        [Fact]
        public void IgnoreTarget_EffectiveDamage_IsPointwiseIdentical_BeforeAndAfter()
        {
            // 全部 20 个带工具分量的映射 prefab（主伤类型 / 武魂 / 档位 / 源 chop / 源 pickaxe）
            var tools = new[]
            {
                ("slash", "W02", 0, 20f, 0f), ("slash", "W02", 1, 1f, 0f), ("slash", "W02", 2, 30f, 0f),
                ("slash", "W02", 3, 40f, 0f), ("slash", "W02", 4, 50f, 0f), ("slash", "W02", 5, 60f, 0f),
                ("slash", "W02", 6, 70f, 0f), ("slash", "W02", 7, 80f, 0f), ("slash", "W02", 8, 90f, 0f),
                ("pierce", "W15", 0, 0f, 15f), ("pierce", "W15", 1, 0f, 18f), ("pierce", "W15", 2, 0f, 25f),
                ("pierce", "W15", 3, 0f, 33f), ("pierce", "W15", 4, 0f, 49f),
                ("slash", "W20", 0, 1f, 0f), ("slash", "W20", 1, 40f, 0f), ("slash", "W20", 2, 50f, 0f),
                ("slash", "W20", 3, 60f, 0f), ("slash", "W20", 4, 70f, 0f), ("slash", "W20", 5, 90f, 0f),
            };

            // D14 实读原版抗性（钝 / 斩 / 刺；chop 与 pickaxe 全部 = 4 Ignore，含全部 7 个世界 Boss 与 8 号 Boss 三阶段）
            var targets = new[]
            {
                ("Deer", 0, 0, 0), ("Greyling", 0, 0, 0), ("Greydwarf_Elite", 0, 0, 0), ("Wolf", 0, 0, 0),
                ("Troll", 1, 0, 2), ("Lox", 1, 1, 0), ("Skeleton", 2, 0, 1), ("Draugr", 0, 0, 0),
                ("Abomination", 1, 0, 5), ("Seeker", 1, 1, 1), ("SeekerBrute", 1, 1, 1),
                ("Goblin", 0, 0, 0), ("GoblinBrute", 0, 0, 0),
                ("Eikthyr", 0, 0, 0), ("gd_king", 0, 0, 0), ("Bonemass", 2, 1, 5), ("Dragon", 0, 0, 0),
                ("GoblinKing", 0, 0, 5), ("SeekerQueen", 0, 0, 1), ("Fader", 0, 0, 1),
                ("FrozenKing", 0, 0, 1), ("FrozenKing_p3", 0, 0, 1),
            };

            foreach (var t in tools)
            {
                var oldVec = SoulWeaponRules.BuildWeaponDamageVector(t.Item1, t.Item2, t.Item3, D);
                var newVec = SoulWeaponRules.BuildWeaponDamageVector(t.Item1, t.Item2, t.Item3, D, t.Item4, t.Item5);
                // 非空转：新向量确实带了工具分量（否则这条保护没有意义）
                Assert.True(newVec.ToolTotal > 0f, t.Item2 + " 档" + t.Item3 + " 应带工具分量");
                foreach (var g in targets)
                {
                    float before = Effective(oldVec, g.Item2, g.Item3, g.Item4, Ignore, Ignore);
                    float after = Effective(newVec, g.Item2, g.Item3, g.Item4, Ignore, Ignore);
                    Assert.Equal(before, after, 4);
                }
            }
        }

        // 例外/相关 prefab 走方案 B 后的实际数值（用 D14 raw_dump 的原始抗性枚举值逐一实算）
        [Fact]
        public void FourExceptionCreatures_MatchD14ResistTable()
        {
            var axeOld = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D);
            var axeNew = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, 20f, 0f);
            var pickOld = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D);
            var pickNew = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D, 0f, 15f);

            // StoneGolem（B11 石魔哥伦）：钝0 斩1 刺1 砍Ignore 镐VeryWeak(6)
            Assert.Equal(0.5f * D, Effective(axeOld, 0, 1, 1, Ignore, VeryWeak), 4);
            Assert.Equal(0.5f * D, Effective(axeNew, 0, 1, 1, Ignore, VeryWeak), 4); // 斧打石魔不变
            Assert.Equal(0.5f * D, Effective(pickOld, 0, 1, 1, Ignore, VeryWeak), 4);
            Assert.Equal(2.5f * D, Effective(pickNew, 0, 1, 1, Ignore, VeryWeak), 4); // 0.5D + 2D ⇒ ×5

            // TrollFrost 本体：钝1 斩1 刺1 砍Ignore 镐Weak(2)
            Assert.Equal(0.5f * D, Effective(pickOld, 1, 1, 1, Ignore, Weak), 4);
            Assert.Equal(2.0f * D, Effective(pickNew, 1, 1, 1, Ignore, Weak), 4); // 0.5D + 1.5D ⇒ ×4
            Assert.Equal(0.5f * D, Effective(axeNew, 1, 1, 1, Ignore, Weak), 4);

            // TrollFrost 弱点头 WEAKSPOT_HEAD：钝0 斩0 刺0 砍Ignore 镐VeryWeak(6)
            // （命中弱点时原版整张表换成弱点的 m_damageModifiers ⇒ 旧值 = 1.0D，新值 = 1.0D + 2.0D = 3.0D ⇒ ×3）
            Assert.Equal(1.0f * D, Effective(pickOld, 0, 0, 0, Ignore, VeryWeak), 4);
            Assert.Equal(3.0f * D, Effective(pickNew, 0, 0, 0, Ignore, VeryWeak), 4);

            // Barka：钝1 斩1 刺1 砍Normal(0) 镐Ignore
            Assert.Equal(0.5f * D, Effective(axeOld, 1, 1, 1, Normal, Ignore), 4);
            Assert.Equal(1.5f * D, Effective(axeNew, 1, 1, 1, Normal, Ignore), 4); // 0.5D + 1.0D ⇒ ×3（实算）
            Assert.Equal(0.5f * D, Effective(pickNew, 1, 1, 1, Normal, Ignore), 4); // 镐打 Barka 不变

            // BogWitchKvastur：钝0 斩0 刺0 砍Weak(2) 镐Ignore
            Assert.Equal(1.0f * D, Effective(axeOld, 0, 0, 0, Weak, Ignore), 4);
            Assert.Equal(2.5f * D, Effective(axeNew, 0, 0, 0, Weak, Ignore), 4); // 1.0D + 1.5D ⇒ ×2.5
            Assert.Equal(1.0f * D, Effective(pickNew, 0, 0, 0, Weak, Ignore), 4); // 镐打女巫不变
        }

        [Fact]
        public void PlayerAndTrainingDummies_ToolResistBehavior()
        {
            var axeOld = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D);
            var axeNew = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Slash, "W02", 0, D, 20f, 0f);
            var pickOld = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D);
            var pickNew = SoulWeaponRules.BuildWeaponDamageVector(SoulWeaponRules.Pierce, "W15", 0, D, 0f, 15f);

            // Player / TrainingDummy：砍 Immune(3) 镐 Immune(3) ⇒ 前后都是 0 工具贡献，逐点不变
            Assert.Equal(Effective(axeOld, 0, 0, 0, Immune, Immune), Effective(axeNew, 0, 0, 0, Immune, Immune), 4);
            Assert.Equal(Effective(pickOld, 0, 0, 0, Immune, Immune), Effective(pickNew, 0, 0, 0, Immune, Immune), 4);
            // piece_TrainingDummy（可建造假人）：砍 Normal(0) 镐 Normal(0) ⇒ 同样变成 2D（测试家具，非生物）
            Assert.Equal(1.0f * D, Effective(axeOld, 0, 0, 0, Normal, Normal), 4);
            Assert.Equal(2.0f * D, Effective(axeNew, 0, 0, 0, Normal, Normal), 4);
            Assert.Equal(1.0f * D, Effective(pickOld, 0, 0, 0, Normal, Normal), 4);
            Assert.Equal(2.0f * D, Effective(pickNew, 0, 0, 0, Normal, Normal), 4);
        }
    }
}
