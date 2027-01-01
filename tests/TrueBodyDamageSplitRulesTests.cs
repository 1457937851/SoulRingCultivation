using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B6 · 元素多分量还原（K7，规格 v2.2 §2.6 / §6.1 O-09、O-10）离线锁。
    ///
    /// <para>Core 纯规则 `TrueBodyDamageSplitRules`：按怪物资产 8 战斗分量比例分配我方总量、
    /// 全 0 回落单类型、浮点余数归最大分量、主伤类型取数值最大分量（单源 `SoulWeaponRules.MainDamageType`）。</para>
    /// <para>数据事实来自 UnityPy 第一手提取（`E:/tools/dd-tmp/a13-forensics/summary_final.json`，
    /// 与 `.scratch/mp-a13-keys/forensics-clean-audit.tsv` 一致）：B23#0 / B27 五招 / B20#0 / 对照招 B05/B15。</para>
    /// <para>变异反例（「只取最大分量」必红／「固定优先序判主伤」必红）既在内存替身里断言，
    /// 也在 build-report-b6.md 里附真改源码实跑记录。</para>
    /// </summary>
    public sealed class TrueBodyDamageSplitRulesTests
    {
        private const string CoreRel = "src/Core/TrueBodyDamageSplitRules.cs";

        // 便利构造（字段顺序与 TrueBodyDamageVector 构造器一致：damage, blunt, slash, pierce, chop, pickaxe,
        // fire, frost, lightning, poison, spirit, nonPlayer）
        private static TrueBodyDamageVector V(
            float blunt = 0f, float slash = 0f, float pierce = 0f, float fire = 0f, float frost = 0f,
            float poison = 0f, float lightning = 0f, float spirit = 0f, float chop = 0f, float pickaxe = 0f,
            float damage = 0f, float nonPlayer = 0f)
        {
            return new TrueBodyDamageVector(damage, blunt, slash, pierce, chop, pickaxe, fire, frost, lightning,
                poison, spirit, nonPlayer);
        }

        // ============================================================================================
        // 一、O-09 分配真值表
        // ============================================================================================

        [Fact]
        public void O09_SingleComponent_AssetProportionKeepsThatComponent()
        {
            // B01 狼 slash=70 / B23#2 bite slash=140 这类单分量资产：比例 100% 归该分量
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(V(blunt: 70f), 182.4f, "blunt");
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("blunt", s.MainType);
            Assert.Equal(182.4f, s.Damage.Blunt, 4);
            Assert.Equal(0f, s.Damage.Slash);
            Assert.Equal(0f, s.Damage.Fire);
            Assert.Equal(182.4, s.Damage.SumAll(), 3);

            TrueBodyDamageSplit bite = TrueBodyDamageSplitRules.Resolve(V(slash: 140f), 200f, "slash");
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, bite.Kind);
            Assert.Equal("slash", bite.MainType);
            Assert.Equal(200f, bite.Damage.Slash, 4);
            Assert.Equal(0f, bite.Damage.Blunt);
        }

        [Fact]
        public void O09_B23_Spit_ThreeComponents_DistributedExactly()
        {
            // B23#0 BonemawSerpent_spit：m_damages = blunt=40 + fire=20 + poison=20（今天只剩钝，火/毒全丢）
            var asset = V(blunt: 40f, fire: 20f, poison: 20f);
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(in asset, 100f, "poison");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("blunt", s.MainType);
            Assert.Equal(50f, s.Damage.Blunt, 4);
            Assert.Equal(25f, s.Damage.Fire, 4);
            Assert.Equal(25f, s.Damage.Poison, 4);
            Assert.Equal(100.0, s.Damage.SumAll(), 4);
            // 单一类型以外的分量一个都没有被错填
            Assert.Equal(0f, s.Damage.Slash);
            Assert.Equal(0f, s.Damage.Pierce);
            Assert.Equal(0f, s.Damage.Frost);
            Assert.Equal(0f, s.Damage.Lightning);
            Assert.Equal(0f, s.Damage.Spirit);
        }

        [Fact]
        public void O09_B20_Spit_TwoComponents_BluntAndFireBothKept()
        {
            // B20#0 gjall_attack_spit：m_damages = blunt=50 + fire=80（今天只剩火，钝50 丢）
            var asset = V(blunt: 50f, fire: 80f);
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(in asset, 100f, "poison");

            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal("fire", s.MainType);   // 主伤=取最大分量（火 80 > 钝 50），不是固定优先序
            Assert.Equal(100f * 50f / 130f, s.Damage.Blunt, 3);
            Assert.Equal(100f * 80f / 130f, s.Damage.Fire, 3);
            Assert.InRange(s.Damage.SumAll(), 100.0 - 1e-3, 100.0 + 1e-3);
        }

        [Fact]
        public void O09_B27_FiveAttacks_FrostRestored_ToolComponentsExcludedInB6Mode()
        {
            // B27 灰巨人五招第一手资产（chop/pickaxe 是工具分量：B6 口径不参与比例、输出恒 0）
            var cases = new[]
            {
                new { Name = "HeavySwing", MainType = "blunt", Blunt = 160f, Pierce = 0f, Frost = 100f, Chop = 60f, Pickaxe = 30f },
                new { Name = "SlamDrive", MainType = "blunt", Blunt = 180f, Pierce = 0f, Frost = 100f, Chop = 50f, Pickaxe = 25f },
                // WhipFlurry：钝100 == 冰100 平手 ⇒ Q25 元素优先于物理 ⇒ frost（改前 blunt）
                new { Name = "WhipFlurry", MainType = "frost", Blunt = 100f, Pierce = 0f, Frost = 100f, Chop = 25f, Pickaxe = 10f },
                new { Name = "WhipSlam", MainType = "blunt", Blunt = 100f, Pierce = 100f, Frost = 40f, Chop = 50f, Pickaxe = 30f },
                new { Name = "Backslam", MainType = "blunt", Blunt = 190f, Pierce = 0f, Frost = 80f, Chop = 40f, Pickaxe = 0f },
            };
            const float total = 87.4f;
            foreach (var c in cases)
            {
                var asset = V(blunt: c.Blunt, pierce: c.Pierce, frost: c.Frost, chop: c.Chop, pickaxe: c.Pickaxe);
                TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(in asset, total, "blunt");

                Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
                // 主伤 = 最大分量；平手按 Q25「元素优先于物理」（WhipFlurry 钝==冰 ⇒ frost；其余四招钝严格最大）
                Assert.Equal(c.MainType, s.MainType);
                Assert.True(s.Damage.Frost > 0f, c.Name + "：冰分量必须被还原（今天全丢）");
                Assert.True(s.Damage.Blunt > 0f, c.Name + "：钝分量保留");
                // 工具分量在 B6（兽模板招）不参与比例 ⇒ 输出恒 0
                Assert.Equal(0f, s.Damage.Chop);
                Assert.Equal(0f, s.Damage.Pickaxe);
                // 比例 = 各自 / 8 战斗分量之和（只按战斗分量分）
                float combatSum = c.Blunt + c.Pierce + c.Frost;
                Assert.Equal(total * c.Frost / combatSum, s.Damage.Frost, 2);
                Assert.Equal(total * c.Blunt / combatSum, s.Damage.Blunt, 2);
                if (c.Pierce > 0f) Assert.Equal(total * c.Pierce / combatSum, s.Damage.Pierce, 2);
                Assert.InRange(s.Damage.SumAll(), total - 1e-3, total + 1e-3);
            }
        }

        [Fact]
        public void O09_UnalteredControls_SingleElementSouls_KeepBehavior()
        {
            // 霜龙 B05#0 冰90 / B15 毒90：本来就单分量（主伤类型即该元素）⇒ 行为不变
            TrueBodyDamageSplit frost = TrueBodyDamageSplitRules.Resolve(V(frost: 90f), 150f, "frost");
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, frost.Kind);
            Assert.Equal("frost", frost.MainType);
            Assert.Equal(150f, frost.Damage.Frost, 4);
            Assert.Equal(150.0, frost.Damage.SumAll(), 4);

            TrueBodyDamageSplit poison = TrueBodyDamageSplitRules.Resolve(V(poison: 90f), 150f, "poison");
            Assert.Equal("poison", poison.MainType);
            Assert.Equal(150f, poison.Damage.Poison, 4);
        }

        [Fact]
        public void O09_AllZeroAsset_FallsBackToSingleType()
        {
            // 资产 8 战斗分量全 0（如 B20#1 egg：今天也走回落 ⇒ 该兽爪击类型 poison）⇒ 保留今天行为
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 123.4f, "poison");
            Assert.Equal(TrueBodyDamageSplitKind.FallbackSingleType, s.Kind);
            Assert.Equal("poison", s.MainType);
            Assert.Equal(123.4f, s.Damage.Poison, 4);
            Assert.Equal(123.4, s.Damage.SumAll(), 3);

            // 回落目标只写进 fallbackType 对应那一个分量
            TrueBodyDamageSplit frost = TrueBodyDamageSplitRules.Resolve(V(chop: 30f, pickaxe: 10f), 50f, "frost");
            Assert.Equal(TrueBodyDamageSplitKind.FallbackSingleType, frost.Kind);   // 只有工具分量不算战斗分量 ⇒ 回落
            Assert.Equal("frost", frost.MainType);
            Assert.Equal(50f, frost.Damage.Frost, 4);
            Assert.Equal(0f, frost.Damage.Chop);
            Assert.Equal(0f, frost.Damage.Pickaxe);

            // fallbackType 不可识别（None/空/null）⇒ 全 0（与旧 ToDamageTypes 未知类型行为一致）
            Assert.Equal(TrueBodyDamageSplitKind.Zero,
                TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 50f, "").Kind);
            Assert.Equal(TrueBodyDamageSplitKind.Zero,
                TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 50f, null).Kind);
            Assert.Equal(0.0, TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 50f, "bogus").Damage.SumAll(), 6);
        }

        [Fact]
        public void O09_FloatRemainderGoesToLargest_SumEqualsTotal()
        {
            // 非整除比例：blunt=160 + frost=100，总量 87.43（B27 端内实测同量级）
            var asset = V(blunt: 160f, frost: 100f);
            const float total = 87.43f;
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(in asset, total, "blunt");

            Assert.True(s.Damage.Blunt > s.Damage.Frost);
            // 余数归最大分量：最大分量份额恰 = 总量 − 其余分量已分配之和
            float expectedMain = (float)((double)total - s.Damage.Frost);
            Assert.Equal(expectedMain, s.Damage.Blunt);
            // 比例和恰等于总量（float 精度内）
            Assert.InRange(s.Damage.SumAll(), total - 1e-4, total + 1e-4);

            // 三分量同样：总量 87.4、资产 160+100+30（不规则比例）
            var three = V(blunt: 160f, frost: 100f, spirit: 30f);
            TrueBodyDamageSplit t = TrueBodyDamageSplitRules.Resolve(in three, 87.4f, "blunt");
            Assert.Equal((float)((double)87.4f - t.Damage.Frost - t.Damage.Spirit), t.Damage.Blunt);
            Assert.InRange(t.Damage.SumAll(), 87.4 - 1e-3, 87.4 + 1e-3);
        }

        [Fact]
        public void O09_Sanitization_NonFiniteAndNegativeInputs()
        {
            // 资产分量 NaN/Infinity/负数按 0（不参与比例、不倒扣）
            var dirty = V(blunt: float.NaN, slash: 50f, fire: float.PositiveInfinity, frost: -100f, poison: 50f);
            TrueBodyDamageSplit s = TrueBodyDamageSplitRules.Resolve(in dirty, 100f, "slash");
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, s.Kind);
            Assert.Equal(50f, s.Damage.Slash, 4);
            Assert.Equal(50f, s.Damage.Poison, 4);
            Assert.Equal(0f, s.Damage.Blunt);
            Assert.Equal(0f, s.Damage.Fire);
            Assert.Equal(0f, s.Damage.Frost);
            Assert.Equal(100.0, s.Damage.SumAll(), 4);

            // 总伤害 ≤ 0 / 非有限 ⇒ Zero 全 0（不产生负伤害/NaN）
            var asset = V(blunt: 40f, fire: 20f);
            float[] badTotals = { 0f, -10f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            for (int i = 0; i < badTotals.Length; i++)
            {
                TrueBodyDamageSplit z = TrueBodyDamageSplitRules.Resolve(in asset, badTotals[i], "blunt");
                Assert.Equal(TrueBodyDamageSplitKind.Zero, z.Kind);
                Assert.Equal(0.0, z.Damage.SumAll(), 6);
                Assert.Equal(SoulWeaponRules.None, z.MainType);
            }
        }

        [Fact]
        public void O09_IncludeToolComponents_B2GroundslamReuse_KeepsChopPickaxe()
        {
            // B6 默认（includeToolComponents:false）：chop/pickaxe 不参与比例、输出 0
            var groundslam = V(blunt: 50f, chop: 50f, pickaxe: 30f);   // 砸地 Aoe 资产 50 钝 / 50 劈 / 30 镐
            TrueBodyDamageSplit b6 = TrueBodyDamageSplitRules.Resolve(in groundslam, 130f, "blunt", false);
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, b6.Kind);
            Assert.Equal(130f, b6.Damage.Blunt, 4);
            Assert.Equal(0f, b6.Damage.Chop);
            Assert.Equal(0f, b6.Damage.Pickaxe);

            // B2 复用（includeToolComponents:true，T-10）：劈/镐一并参与比例 ⇒ 砍树/挖矿分量保留
            TrueBodyDamageSplit b2 = TrueBodyDamageSplitRules.Resolve(in groundslam, 130f, "blunt", true);
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, b2.Kind);
            Assert.Equal("blunt", b2.MainType);   // 50/50 同值按主类型顺序取钝（先战斗后工具）
            Assert.Equal(50f, b2.Damage.Blunt, 3);
            Assert.Equal(50f, b2.Damage.Chop, 3);
            Assert.Equal(30f, b2.Damage.Pickaxe, 3);
            Assert.Equal(130.0, b2.Damage.SumAll(), 3);

            // 只有工具分量的资产：B6 默认回落单类型；B2 复用按工具比例分
            var toolOnly = V(chop: 40f, pickaxe: 20f);
            TrueBodyDamageSplit fallback = TrueBodyDamageSplitRules.Resolve(in toolOnly, 60f, "slash", false);
            Assert.Equal(TrueBodyDamageSplitKind.FallbackSingleType, fallback.Kind);
            Assert.Equal(60f, fallback.Damage.Slash, 4);
            TrueBodyDamageSplit tools = TrueBodyDamageSplitRules.Resolve(in toolOnly, 60f, "slash", true);
            Assert.Equal(TrueBodyDamageSplitKind.Proportional, tools.Kind);
            Assert.Equal(40f, tools.Damage.Chop, 3);
            Assert.Equal(20f, tools.Damage.Pickaxe, 3);
            Assert.Equal("chop", tools.MainType);
            Assert.InRange(tools.Damage.SumAll(), 60.0 - 1e-3, 60.0 + 1e-3);
        }

        // ============================================================================================
        // 二、O-10 主伤类型 = 取数值最大分量（回落保留 MainDamageType 语义）
        // ============================================================================================

        [Fact]
        public void O10_MainType_LargestValue_NotFixedPriority()
        {
            // 核心反例：壁虱后 B20#0 钝50+火80 ⇒ 火是主伤（固定优先序「先钝」会判错）
            Assert.Equal("fire", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 50f, fire: 80f)));
            Assert.Equal("blunt", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 160f, frost: 100f)));
            Assert.Equal("frost", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 20f, frost: 100f)));
            Assert.Equal("slash", TrueBodyDamageSplitRules.MainDamageType(V(slash: 140f)));
            Assert.Equal("spirit", TrueBodyDamageSplitRules.MainDamageType(V(lightning: 1f, spirit: 5f)));
            Assert.Equal(SoulWeaponRules.None, TrueBodyDamageSplitRules.MainDamageType(TrueBodyDamageVector.Zero));
            // 工具分量不参与主伤类型判定（与 SoulWeaponRules.MainDamageType 8 口径一致）
            Assert.Equal("blunt", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 50f, chop: 999f, pickaxe: 999f)));

            // 同值并列：元素内部 fire→frost→poison→lightning→spirit、物理内部 blunt→slash→pierce；
            // 并列为元素优先于物理（Q25；与 SoulWeaponRules.MainDamageType 逐条同口径）
            Assert.Equal("blunt", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 50f, slash: 50f)));
            Assert.Equal("slash", TrueBodyDamageSplitRules.MainDamageType(V(slash: 50f, pierce: 50f)));
            Assert.Equal("fire", TrueBodyDamageSplitRules.MainDamageType(V(fire: 50f, frost: 50f)));
            Assert.Equal("poison", TrueBodyDamageSplitRules.MainDamageType(V(poison: 30f, lightning: 30f)));
            Assert.Equal("lightning", TrueBodyDamageSplitRules.MainDamageType(V(lightning: 30f, spirit: 30f)));
            // Q25 物理-元素平手：元素胜出（blunt==poison ⇒ poison；blunt==frost ⇒ frost）
            Assert.Equal("poison", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 40f, poison: 40f)));
            Assert.Equal("frost", TrueBodyDamageSplitRules.MainDamageType(V(blunt: 100f, frost: 100f)));

            // 委托单源核对：与 SoulWeaponRules.MainDamageType 逐例相等
            var vectors = new[]
            {
                V(blunt: 50f, fire: 80f), V(blunt: 160f, frost: 100f), V(slash: 140f),
                V(blunt: 50f, slash: 50f), V(fire: 50f, frost: 50f), V(spirit: 5f)
            };
            foreach (var v in vectors)
            {
                string expected = SoulWeaponRules.MainDamageType(new SoulWeaponRules.DamageVector(
                    v.Blunt, v.Slash, v.Pierce, v.Fire, v.Frost, v.Poison, v.Lightning, v.Spirit));
                Assert.Equal(expected, TrueBodyDamageSplitRules.MainDamageType(in v));
            }
        }

        [Fact]
        public void O10_SplitMainType_MatchesLargestComponent_AndFallbackKeepsResolvedType()
        {
            // 有分量：split.MainType == 最大分量
            Assert.Equal("fire",
                TrueBodyDamageSplitRules.Resolve(V(blunt: 50f, fire: 80f), 100f, "poison").MainType);
            Assert.Equal("blunt",
                TrueBodyDamageSplitRules.Resolve(V(blunt: 40f, fire: 20f, poison: 20f), 100f, "poison").MainType);
            // 全 0：split.MainType == 传入的回落类型（宿主传 TrueBodyAttackDamageRules.ResolveDamageType 结果）
            Assert.Equal("blunt",
                TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 100f, "blunt").MainType);
            Assert.Equal("slash",
                TrueBodyDamageSplitRules.Resolve(TrueBodyDamageVector.Zero, 100f, "slash").MainType);

            // Q25 物理-元素平手资产：主伤标签改落元素（blunt==frost ⇒ frost），份额仍各半、总量守恒
            TrueBodyDamageSplit tieSplit = TrueBodyDamageSplitRules.Resolve(V(blunt: 100f, frost: 100f), 150.01f, "blunt");
            Assert.Equal("frost", tieSplit.MainType);
            Assert.Equal(75.005f, tieSplit.Damage.Blunt, 3);
            Assert.InRange(tieSplit.Damage.SumAll(), 150.01 - 1e-3, 150.01 + 1e-3);
        }

        // ============================================================================================
        // 三、变异反例（内存替身）＋源码锁
        // ============================================================================================

        [Fact]
        public void Mutant_OnlyLargestComponent_IsCaughtByTruthTable()
        {
            // 变异①：「只取最大分量」＝旧单类型塌缩缺陷的复刻（把总量全塞给 MainDamageType）
            static TrueBodyDamageVector OnlyLargest(in TrueBodyDamageVector asset, float total, string fallback)
            {
                string type = TrueBodyDamageSplitRules.MainDamageType(in asset);
                if (string.IsNullOrEmpty(type)) type = fallback;
                switch (type)
                {
                    case SoulWeaponRules.Blunt: return V(blunt: total);
                    case SoulWeaponRules.Slash: return V(slash: total);
                    case SoulWeaponRules.Pierce: return V(pierce: total);
                    case SoulWeaponRules.Fire: return V(fire: total);
                    case SoulWeaponRules.Frost: return V(frost: total);
                    case SoulWeaponRules.Poison: return V(poison: total);
                    case SoulWeaponRules.Lightning: return V(lightning: total);
                    case SoulWeaponRules.Spirit: return V(spirit: total);
                    default: return TrueBodyDamageVector.Zero;
                }
            }

            // 真值表的不变式：B23#0 三成分必须同时 >0；B27#0 冰必须 >0；B20#0 钝火必须同时 >0
            static bool B23ThreeComponents(in TrueBodyDamageVector v)
                => v.Blunt > 0f && v.Fire > 0f && v.Poison > 0f;
            static bool B27FrostKept(in TrueBodyDamageVector v) => v.Frost > 0f && v.Blunt > 0f;
            static bool B20BothKept(in TrueBodyDamageVector v) => v.Blunt > 0f && v.Fire > 0f;

            var b23 = V(blunt: 40f, fire: 20f, poison: 20f);
            var b27 = V(blunt: 160f, chop: 60f, pickaxe: 30f, frost: 100f);
            var b20 = V(blunt: 50f, fire: 80f);

            // 正例（真规则）全过
            TrueBodyDamageVector r23 = TrueBodyDamageSplitRules.Resolve(in b23, 100f, "blunt").Damage;
            TrueBodyDamageVector r27 = TrueBodyDamageSplitRules.Resolve(in b27, 87.4f, "blunt").Damage;
            TrueBodyDamageVector r20 = TrueBodyDamageSplitRules.Resolve(in b20, 100f, "poison").Damage;
            Assert.True(B23ThreeComponents(in r23));
            Assert.True(B27FrostKept(in r27));
            Assert.True(B20BothKept(in r20));

            // 变异体（只取最大分量）全部被真值表抓出 ⇒ 必红
            TrueBodyDamageVector m23 = OnlyLargest(in b23, 100f, "blunt");
            TrueBodyDamageVector m27 = OnlyLargest(in b27, 87.4f, "blunt");
            TrueBodyDamageVector m20 = OnlyLargest(in b20, 100f, "poison");
            Assert.False(B23ThreeComponents(in m23),
                "只取最大分量变异：B23 火/毒丢 ⇒ 真值表必须抓出");
            Assert.False(B27FrostKept(in m27),
                "只取最大分量变异：B27 冰丢 ⇒ 真值表必须抓出");
            Assert.False(B20BothKept(in m20),
                "只取最大分量变异：B20 钝丢 ⇒ 真值表必须抓出");

            // 变异②：「固定优先序判主伤」（永远先钝/先第一个正值）⇒ B20#0 钝50+火80 会被判钝
            static string FixedPriorityMutant(in TrueBodyDamageVector asset)
            {
                if (asset.Blunt > 0f) return SoulWeaponRules.Blunt;
                if (asset.Slash > 0f) return SoulWeaponRules.Slash;
                if (asset.Pierce > 0f) return SoulWeaponRules.Pierce;
                if (asset.Fire > 0f) return SoulWeaponRules.Fire;
                if (asset.Frost > 0f) return SoulWeaponRules.Frost;
                if (asset.Poison > 0f) return SoulWeaponRules.Poison;
                if (asset.Lightning > 0f) return SoulWeaponRules.Lightning;
                if (asset.Spirit > 0f) return SoulWeaponRules.Spirit;
                return SoulWeaponRules.None;
            }
            Assert.Equal("blunt", FixedPriorityMutant(in b20));   // 变异体判错
            Assert.NotEqual(FixedPriorityMutant(in b20), TrueBodyDamageSplitRules.MainDamageType(in b20));
            Assert.Equal("fire", TrueBodyDamageSplitRules.MainDamageType(in b20));
        }

        [Fact]
        public void SourceLock_CoreDelegatesMainTypeToSoulWeaponRules_AndHasNoCatch()
        {
            string core = SourceLockKit.StripComments(ReadFile(CoreRel));
            // 主伤类型判据单源委托 SoulWeaponRules.MainDamageType（禁在本文件另抄一份判据）
            Assert.Equal(1, CountOf(core, "SoulWeaponRules.MainDamageType("));
            Assert.DoesNotContain("if (d.BluntValue > best)", core, StringComparison.Ordinal);
            // 回落类型合法性别另造：走 SoulWeaponRules.IsKnownDamageType
            Assert.Contains("SoulWeaponRules.IsKnownDamageType(fallbackType)", core, StringComparison.Ordinal);
            // 纯 Core：零 Unity/Mathf/零 try-catch
            Assert.DoesNotContain("Mathf.", core, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", core, StringComparison.Ordinal);
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadFile(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + needle.Length;
            }
        }
    }
}
