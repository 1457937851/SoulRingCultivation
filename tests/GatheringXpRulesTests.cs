using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「采集也给斗罗等级经验」纯规则单测（spec v2 §4.5 用例表 26 条 + 常量锁 + 守恒性质）。
    /// </summary>
    public sealed class GatheringXpRulesTests
    {
        // ---------- 常量锁 ----------

        [Fact]
        public void Constants_MatchApprovedDefaults()
        {
            Assert.Equal(15f, GatheringXpRules.DefaultTreeXp);
            Assert.Equal(10f, GatheringXpRules.DefaultStoneXp);
            Assert.Equal(300f, GatheringXpRules.DefaultVeinXp);
            Assert.Equal(3f, GatheringXpRules.DefaultPickXp);
            Assert.Equal((byte)15, GatheringXpRules.HitTypeStructural);
            Assert.Equal((byte)20, GatheringXpRules.HitTypeCinderFire);
        }

        // ---------- §4.5 用例表 1~26 ----------

        [Fact]
        public void Case01_TreeFirstHit()
        {
            Assert.Equal(6.0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, 40f, 15f), 4);
        }

        [Fact]
        public void Case02_TreeComboConservation()
        {
            float a = GatheringXpRules.XpForEffectiveHit(100f, 100f, 40f, 15f);
            float b = GatheringXpRules.XpForEffectiveHit(100f, 60f, 30f, 15f);
            float c = GatheringXpRules.XpForEffectiveHit(100f, 30f, 30f, 15f);
            Assert.Equal(6.0f, a, 4);
            Assert.Equal(4.5f, b, 4);
            Assert.Equal(4.5f, c, 4);
            Assert.Equal(15.0f, a + b + c, 4);
        }

        [Fact]
        public void Case03_OverkillClampedToPreHealth()
        {
            // applied = min(effective, pre) = 10；不是 50/100×15 = 7.5
            Assert.Equal(1.5f, GatheringXpRules.XpForEffectiveHit(100f, 10f, 50f, 15f), 4);
        }

        [Fact]
        public void Case04_ZeroDamage()
        {
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, 0f, 15f), 4);
        }

        [Fact]
        public void Case05_AlreadyEmptyTarget()
        {
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 0f, 50f, 15f), 4);
        }

        [Fact]
        public void Case06_InvalidFullPool()
        {
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(0f, 100f, 10f, 15f), 4);
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(-10f, 100f, 10f, 15f), 4);
        }

        [Theory]
        [InlineData(-2f)]
        [InlineData(0f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void Case07_BadCfg_AllZero(float badCfg)
        {
            Assert.Equal(0f, GatheringXpRules.SanitizePoolXp(badCfg), 4);
            Assert.Equal(0f, GatheringXpRules.XpForHealthDelta(100f, 100f, 60f, badCfg), 4);
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, 40f, badCfg), 4);
        }

        [Fact]
        public void Case08_NaNOrInfDamage_AllZero()
        {
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, float.NaN, 15f), 4);
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, float.PositiveInfinity, 15f), 4);
            Assert.Equal(0f, GatheringXpRules.XpForEffectiveHit(100f, 100f, float.NegativeInfinity, 15f), 4);
        }

        [Fact]
        public void Case09_DeltaAndDamageApisAreSameSource()
        {
            Assert.Equal(6.0f, GatheringXpRules.XpForHealthDelta(100f, 60f, 20f, 15f), 4);
            Assert.Equal(
                GatheringXpRules.XpForEffectiveHit(100f, 60f, 40f, 15f),
                GatheringXpRules.XpForHealthDelta(100f, 60f, 20f, 15f),
                4);
        }

        [Fact]
        public void Case10_NegativePostHealthOnKillingBlow()
        {
            Assert.Equal(1.5f, GatheringXpRules.XpForHealthDelta(100f, 10f, -30f, 15f), 4);
            Assert.Equal(1.5f, GatheringXpRules.XpForEffectiveHit(100f, 10f, 40f, 15f), 4);
        }

        [Fact]
        public void Case11_TwoAttackersShareOnePool()
        {
            float a = GatheringXpRules.XpForHealthDelta(100f, 100f, 40f, 15f);
            float b = GatheringXpRules.XpForHealthDelta(100f, 40f, 0f, 15f);
            Assert.Equal(9.0f, a, 4);
            Assert.Equal(6.0f, b, 4);
            Assert.Equal(15.0f, a + b, 4);
        }

        [Fact]
        public void Case12_PreHealthAboveFullPool_StillUsesFullPoolDenominator()
        {
            Assert.Equal(1.5f, GatheringXpRules.XpForEffectiveHit(100f, 150f, 10f, 15f), 4);
        }

        [Fact]
        public void Case13_OverdosedHit_NeverExceedsTotal()
        {
            Assert.Equal(15.0f, GatheringXpRules.XpForEffectiveHit(100f, 150f, 500f, 15f), 4);
        }

        [Fact]
        public void Case14_VeinWholeObjectPool()
        {
            float fullPool = GatheringXpRules.ComputeVeinFullPool(3, 40f);
            Assert.Equal(120f, fullPool, 4);
            Assert.Equal(50.0f, GatheringXpRules.XpForEffectiveHit(fullPool, 40f, 20f, 300f), 4);
            // 三块各自打空合计恰 300
            float total = 0f;
            for (int i = 0; i < 3; i++) total += GatheringXpRules.XpForEffectiveHit(fullPool, 40f, 40f, 300f);
            Assert.Equal(300f, total, 3);
        }

        [Fact]
        public void Case15_VeinSingleBlockOverkill()
        {
            Assert.Equal(25.0f, GatheringXpRules.XpForEffectiveHit(120f, 10f, 100f, 300f), 4);
        }

        [Fact]
        public void Case16_VeinSingleBlockNegativePost()
        {
            Assert.Equal(25.0f, GatheringXpRules.XpForHealthDelta(120f, 10f, -30f, 300f), 4);
        }

        [Theory]
        [InlineData(60f, 20f, 40f)]
        [InlineData(10f, -30f, 10f)]
        [InlineData(10f, 0f, 10f)]
        [InlineData(60f, 80f, 0f)]
        [InlineData(0f, 0f, 0f)]
        [InlineData(float.NaN, 0f, 0f)]
        [InlineData(60f, float.NaN, 0f)]
        [InlineData(60f, float.PositiveInfinity, 0f)]
        public void Case17_EffectiveDamageTruthTable(float pre, float post, float expected)
        {
            Assert.Equal(expected, GatheringXpRules.EffectiveDamage(pre, post), 4);
        }

        [Theory]
        [InlineData((byte)15)]
        [InlineData((byte)20)]
        public void Case18_AttackerGate_ExcludesStructuralAndCinderFire(byte hitType)
        {
            Assert.False(GatheringXpRules.CanAttributeToPlayer(true, hitType));
        }

        [Fact]
        public void Case19_AttackerGate_ExcludesNonPlayer()
        {
            Assert.False(GatheringXpRules.CanAttributeToPlayer(false, (byte)2));
        }

        [Fact]
        public void Case20_AttackerGate_AllowsPlayerHit()
        {
            Assert.True(GatheringXpRules.CanAttributeToPlayer(true, (byte)2));
        }

        [Fact]
        public void Case21_ToolTierGateLivesInHost_RulesHaveNoToolTierInput()
        {
            // 规则层不吃 toolTier 事实（宿主源码锁钉住 CheckToolTier 门在 postfix 里，见 SourceLock 类）。
            foreach (MethodInfoLite m in RuleApiMethods())
            {
                Assert.DoesNotContain("ToolTier", m.Name);
            }
            // 正常玩家命中（PlayerHit）在规则层恒可归属 —— tool tier 由宿主再拒一次
            Assert.True(GatheringXpRules.CanAttributeToPlayer(true, (byte)2));
        }

        [Fact]
        public void Case22_PickFixedAmount_IndependentOfBonus()
        {
            // 采摘经验是固定额（宿主直接把 cfg 传给 TryGrant），不经过血量池、不受产量/bonus 影响
            Assert.Equal(3f, GatheringXpRules.DefaultPickXp);
            Assert.Equal(3f, GatheringXpRules.SanitizePoolXp(GatheringXpRules.DefaultPickXp), 4);
            Assert.Equal(0f, GatheringXpRules.SanitizePoolXp(0f), 4);
        }

        [Theory]
        [InlineData(40f, 0, 2f, 40f)]
        [InlineData(40f, 1, 2f, 120f)]
        [InlineData(40f, 2, 2f, 200f)]
        [InlineData(-1f, 0, 2f, 0f)]
        [InlineData(float.NaN, 0, 2f, 0f)]
        [InlineData(40f, -3, 2f, 40f)]
        [InlineData(40f, 1, float.NaN, 0f)]
        [InlineData(40f, 1, -2f, 0f)]
        public void Case23_VeinPerAreaWorldLevelFormula(float baseHp, int worldLevel, float mult, float expected)
        {
            Assert.Equal(expected, GatheringXpRules.ComputeVeinPerAreaHealth(baseHp, worldLevel, mult), 4);
        }

        [Theory]
        [InlineData(3, 40f, 120f)]
        [InlineData(3, 120f, 360f)]
        [InlineData(0, 40f, 0f)]
        [InlineData(-1, 40f, 0f)]
        [InlineData(3, float.NaN, 0f)]
        [InlineData(3, 0f, 0f)]
        public void Case24_VeinFullPool(int areaCount, float perArea, float expected)
        {
            Assert.Equal(expected, GatheringXpRules.ComputeVeinFullPool(areaCount, perArea), 4);
        }

        [Fact]
        public void Case25_ResolveAreaPreHealth()
        {
            Assert.Equal(40f, GatheringXpRules.ResolveAreaPreHealth(null, 0, 40f), 4);
            Assert.Equal(30f, GatheringXpRules.ResolveAreaPreHealth(new[] { 20f, 30f }, 1, 40f), 4);
            Assert.Equal(40f, GatheringXpRules.ResolveAreaPreHealth(new[] { 20f, 30f }, 5, 40f), 4);
            Assert.Equal(0f, GatheringXpRules.ResolveAreaPreHealth(new[] { 0f }, 0, 40f), 4);
            Assert.Equal(0f, GatheringXpRules.ResolveAreaPreHealth(new[] { float.NaN }, 0, 40f), 4);
            Assert.Equal(40f, GatheringXpRules.ResolveAreaPreHealth(new[] { 20f, 30f }, -1, 40f), 4);
            // 非有限/非正 fallback 也归 0（fail-closed）
            Assert.Equal(0f, GatheringXpRules.ResolveAreaPreHealth(null, 0, float.NaN), 4);
            Assert.Equal(0f, GatheringXpRules.ResolveAreaPreHealth(null, 0, -5f), 4);
        }

        [Fact]
        public void Case26_ConservationSimulation_Tree()
        {
            var rng = new Random(20261220);
            float pre = 100f;
            float sum = 0f;
            for (int i = 0; i < 100 && pre > 0f; i++)
            {
                // 含普通击、溢杀、0 伤害
                float dmg = i % 9 == 0 ? 0f : (i % 13 == 0 ? 60f : (float)(rng.NextDouble() * 30.0));
                float xp = GatheringXpRules.XpForEffectiveHit(100f, pre, dmg, 15f);
                Assert.True(xp >= 0f && !float.IsNaN(xp));
                sum += xp;
                Assert.True(sum <= 15f + 1e-4f, "累计发放超发：" + sum);
                pre = Math.Max(0f, pre - dmg);
            }
            Assert.Equal(15f, sum, 3);
        }

        [Fact]
        public void Case26_ConservationSimulation_Vein()
        {
            var rng = new Random(20261221);
            float fullPool = GatheringXpRules.ComputeVeinFullPool(5, 30f);
            Assert.Equal(150f, fullPool, 4);
            float sum = 0f;
            for (int area = 0; area < 5; area++)
            {
                float pre = 30f;
                for (int i = 0; i < 100 && pre > 0f; i++)
                {
                    float dmg = i % 11 == 0 ? 60f : (float)(rng.NextDouble() * 20.0);
                    float post = pre - dmg; // 原版扣血不钳 0，可为负
                    float xp = GatheringXpRules.XpForHealthDelta(fullPool, pre, post, 300f);
                    Assert.True(xp >= 0f && !float.IsNaN(xp));
                    sum += xp;
                    Assert.True(sum <= 300f + 1e-4f, "累计发放超发：" + sum);
                    pre = Math.Max(0f, post);
                }
            }
            Assert.Equal(300f, sum, 2);
        }

        private struct MethodInfoLite
        {
            public string Name;
        }

        private static List<MethodInfoLite> RuleApiMethods()
        {
            var list = new List<MethodInfoLite>();
            foreach (System.Reflection.MethodInfo m in typeof(GatheringXpRules).GetMethods(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                list.Add(new MethodInfoLite { Name = m.Name });
            }
            return list;
        }
    }

    /// <summary>
    /// 「采集也给斗罗等级经验」宿主源码锁（spec v2 §9.2 全 11 条；先 StripComments）。
    /// tests 工程不引用插件程序集 ⇒ Unity 侧接线只能源码锁（端内验收归最后窗口/专项窗口）。
    /// </summary>
    public sealed class GatheringXpSourceLockTests
    {
        // §9.2-1：新文件恰含 4 个 [HarmonyPatch] 目标且逐字；不含 Pickable.Interact
        [Fact]
        public void SourceLock01_PatchTargets_ExactlyFour()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            Assert.Equal(4, CountOf(patch, "[HarmonyPatch("));
            Assert.Contains("[HarmonyPatch(typeof(TreeBase), \"RPC_Damage\")]", patch);
            Assert.Contains("[HarmonyPatch(typeof(MineRock), \"RPC_Hit\")]", patch);
            Assert.Contains("[HarmonyPatch(typeof(MineRock5), \"DamageArea\")]", patch);
            Assert.Contains("[HarmonyPatch(typeof(Pickable), \"RPC_Pick\")]", patch);
            Assert.DoesNotContain("typeof(Pickable), \"Interact\"", patch);
            // 4 个独立补丁类 + 统一 host 类
            Assert.Equal(4, CountOf(patch, "[HarmonyPriority(Priority.Normal)]") / 2);
        }

        // §9.2-2：零新增 RPC；仅一处发送既有 DdShareKillXp（mastery 传 0f）
        [Fact]
        public void SourceLock02_NoNewRpc_ReusesShareKillXp()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            Assert.DoesNotContain("ZRoutedRpc.instance.Register", patch);
            Assert.Equal(1, CountOf(patch, "\"DdShareKillXp\""));
            Assert.Contains("ZRoutedRpc.instance.InvokeRoutedRPC(peer, \"DdShareKillXp\", xp, 0f, label)", patch);
            Assert.Equal(1, CountOf(patch, ", 0f,"));
            Assert.DoesNotContain("AddMastery", patch);
        }

        // §9.2-3：只读不改写；大写 Health（MineRock）/ 小写 health（TreeBase）/ ZDOVars.s_health（MineRock5）
        [Fact]
        public void SourceLock03_ReadOnly_NoZdoWrites_KeyCasings()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            Assert.DoesNotContain("zdo.Set(", patch);
            Assert.DoesNotContain(".Set(", patch);
            Assert.DoesNotContain("AddMastery(", patch);
            Assert.DoesNotContain("RaiseSkill(", patch);
            Assert.Contains("\"Health\" + hitAreaIndex", patch);
            Assert.Contains("zdo.GetFloat(\"health\", fullPool)", patch);
            Assert.Contains("ZDOVars.s_health", patch);
        }

        // §9.2-4：发奖门槛顺序（本地分支 IsAwakened 在 AddExp 之前；IsDead；m_localPlayer；远端 PeerIdOf + InvokeRoutedRPC）
        [Fact]
        public void SourceLock04_TryGrant_GateAndBranches()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            string grant = SourceLockKit.ExtractMethodBody(patch,
                "internal static void TryGrant(Player attacker, float xp, string label)");
            int dead = grant.IndexOf("attacker.IsDead()", StringComparison.Ordinal);
            int local = grant.IndexOf("attacker == Player.m_localPlayer", StringComparison.Ordinal);
            int awakened = grant.IndexOf("soul.IsAwakened", StringComparison.Ordinal);
            int added = grant.IndexOf("soul.AddExp(", StringComparison.Ordinal);
            int peer = grant.IndexOf("CoopSyncManager.PeerIdOf(attacker)", StringComparison.Ordinal);
            int rpc = grant.IndexOf("ZRoutedRpc.instance.InvokeRoutedRPC(", StringComparison.Ordinal);
            Assert.True(dead >= 0, "缺 attacker.IsDead() 门");
            Assert.True(local >= 0, "缺 attacker == Player.m_localPlayer 分支");
            Assert.True(awakened >= 0, "缺 soul.IsAwakened 门");
            Assert.True(added >= 0, "缺 soul.AddExp(");
            Assert.True(peer >= 0, "缺 CoopSyncManager.PeerIdOf(attacker)");
            Assert.True(rpc >= 0, "缺 ZRoutedRpc.instance.InvokeRoutedRPC(");
            Assert.True(dead < added && local < added, "IsDead / local 分支判定必须在 AddExp 之前");
            Assert.True(awakened < added, "soul.IsAwakened 判定必须在 soul.AddExp( 之前");
            Assert.True(local < added && added < peer, "本地直发分支应在远端发包分支之前");
        }

        // §9.2-5：拾取路径（FindPlayerByPeer(sender) / IsBotanicalPickable / GetPicked prefix 早退）
        [Fact]
        public void SourceLock05_PickablePath()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            Assert.Contains("CoopSyncManager.FindPlayerByPeer(sender)", patch);
            Assert.Contains("WorldHookRuntime.IsBotanicalPickable(", patch);
            Assert.Contains("__instance.GetPicked()", patch);
        }

        // §9.2-6：主机规则门（树/石 postfix 四件套；矿脉 XpForHealthDelta；prefix 含 IsOwner）
        [Fact]
        public void SourceLock06_HostGates_TreeStoneVein()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            string treePost = SourceLockKit.ExtractMethodBody(patch,
                "private static void Postfix(HitData hit, TreeState __state)");
            string stonePost = SourceLockKit.ExtractMethodBody(patch,
                "private static void Postfix(HitData hit, MineRockState __state)");
            foreach (string post in new[] { treePost, stonePost })
            {
                Assert.Contains("hit.GetAttacker() as Player", post);
                Assert.Contains("GatheringXpRules.CanAttributeToPlayer(", post);
                Assert.Contains("CheckToolTier(", post);
                Assert.Contains("GatheringXpRules.XpForEffectiveHit(", post);
            }
            Assert.Contains("CheckToolTier(__state.MinToolTier, true)", treePost);
            Assert.Contains("CheckToolTier(__state.MinToolTier)", stonePost);

            string treePre = SourceLockKit.ExtractMethodBody(patch,
                "private static void Prefix(TreeBase __instance, out TreeState __state)");
            string stonePre = SourceLockKit.ExtractMethodBody(patch,
                "private static void Prefix(MineRock __instance, int hitAreaIndex, out MineRockState __state)");
            string veinPre = SourceLockKit.ExtractMethodBody(patch,
                "private static void Prefix(MineRock5 __instance, int hitAreaIndex, out VeinState __state)");
            string veinPost = SourceLockKit.ExtractMethodBody(patch,
                "private static void Postfix(MineRock5 __instance, int hitAreaIndex, HitData hit, VeinState __state)");
            Assert.Contains("IsOwner()", treePre);
            Assert.Contains("IsOwner()", stonePre);
            Assert.Contains("IsOwner()", veinPre);
            Assert.Contains("hit.GetAttacker() as Player", veinPost);
            Assert.Contains("GatheringXpRules.CanAttributeToPlayer(", veinPost);
            Assert.Contains("GatheringXpRules.XpForHealthDelta(", veinPost);
        }

        // §9.2-7：P1-1 blob 锁 + 反射失败 fail-closed（不得回落 1 块）
        [Fact]
        public void SourceLock07_VeinPrefixDecodesZdoBlob_NotMemoryHealth_FailClosed()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            string veinPre = SourceLockKit.ExtractMethodBody(patch,
                "private static void Prefix(MineRock5 __instance, int hitAreaIndex, out VeinState __state)");
            Assert.True(veinPre.Contains("FromBase64String") || veinPre.Contains("new ZPackage("),
                "前缀必须解码 ZDO health blob");
            Assert.Contains("new ZPackage(", veinPre);
            Assert.Contains("Convert.FromBase64String(", veinPre);
            Assert.Contains("GatheringXpRules.ResolveAreaPreHealth(", veinPre);
            Assert.Contains("GatheringXpRules.ComputeVeinFullPool(", veinPre);
            Assert.DoesNotContain("ReadHitAreaHealth(", veinPre);
            Assert.DoesNotContain("m_hitAreas", veinPre);

            string veinPost = SourceLockKit.ExtractMethodBody(patch,
                "private static void Postfix(MineRock5 __instance, int hitAreaIndex, HitData hit, VeinState __state)");
            Assert.Contains("ReadHitAreaHealth(", veinPost);

            // 反射读口失败一律 fail-closed（返回 0 / false），绝无「回落 1 块」式写法
            Assert.DoesNotContain("?? 1", patch);
            Assert.DoesNotContain("> 1 ?", patch);
            string rockCount = SourceLockKit.ExtractMethodBody(patch, "internal static int ReadHitAreaCount(MineRock rock)");
            string veinCount = SourceLockKit.ExtractMethodBody(patch, "internal static int ReadHitAreaCount(MineRock5 vein)");
            Assert.Contains("catch (Exception e)", rockCount);
            Assert.Contains("LogWarning(", rockCount);
            Assert.Contains("return 0;", rockCount);
            Assert.Contains("catch (Exception e)", veinCount);
            Assert.Contains("LogWarning(", veinCount);
            Assert.Contains("return 0;", veinCount);
            Assert.Contains("areaCount <= 0", veinPre);
            Assert.Contains("areaCount <= 0",
                SourceLockKit.ExtractMethodBody(patch, "private static void Prefix(MineRock __instance, int hitAreaIndex, out MineRockState __state)"));
            // blob 解码失败路径 fail-closed（return 不给经验）
            Assert.Contains("catch (Exception e)", veinPre);
        }

        // §9.2-8：cfg 绑定（字面量节/键 + Core 单源默认值 + BindRule 非 BindLocal + 插入点）
        [Fact]
        public void SourceLock08_CfgBindings_BetweenXpEarlyMultAndSpiritBase()
        {
            string plugin = Strip(ReadSource("src", "DouluoDalu.cs"));
            Assert.Contains("BindRule(\"成长\", \"砍树经验\", GatheringXpRules.DefaultTreeXp", plugin);
            Assert.Contains("BindRule(\"成长\", \"采石经验\", GatheringXpRules.DefaultStoneXp", plugin);
            Assert.Contains("BindRule(\"成长\", \"矿脉经验\", GatheringXpRules.DefaultVeinXp", plugin);
            Assert.Contains("BindRule(\"成长\", \"采摘经验\", GatheringXpRules.DefaultPickXp", plugin);
            Assert.DoesNotContain("BindLocal(\"成长\", \"砍树经验\"", plugin);
            Assert.DoesNotContain("BindLocal(\"成长\", \"采石经验\"", plugin);
            Assert.DoesNotContain("BindLocal(\"成长\", \"矿脉经验\"", plugin);
            Assert.DoesNotContain("BindLocal(\"成长\", \"采摘经验\"", plugin);
            // 默认值必须来自 Core 常量（禁宿主写数字字面量）
            Assert.DoesNotContain("\"砍树经验\", 15f", plugin);
            Assert.DoesNotContain("\"采石经验\", 10f", plugin);
            Assert.DoesNotContain("\"矿脉经验\", 300f", plugin);
            Assert.DoesNotContain("\"采摘经验\", 3f", plugin);

            int early = plugin.IndexOf("CfgXpEarlyMult = BindRule(", StringComparison.Ordinal);
            int spirit = plugin.IndexOf("CfgSpiritBase = BindRule(", StringComparison.Ordinal);
            int tree = plugin.IndexOf("CfgXpGatherTree = BindRule(\"成长\", \"砍树经验\"", StringComparison.Ordinal);
            int stone = plugin.IndexOf("CfgXpGatherStone = BindRule(\"成长\", \"采石经验\"", StringComparison.Ordinal);
            int vein = plugin.IndexOf("CfgXpGatherVein = BindRule(\"成长\", \"矿脉经验\"", StringComparison.Ordinal);
            int pick = plugin.IndexOf("CfgXpGatherPick = BindRule(\"成长\", \"采摘经验\"", StringComparison.Ordinal);
            Assert.True(early >= 0 && spirit > early && tree > early && stone > tree && vein > stone && pick > vein && spirit > pick,
                "4 个新 [成长] 绑定必须插在 CfgXpEarlyMult 之后、CfgSpiritBase 之前");
        }

        // §9.2-9：Core 洁癖
        [Fact]
        public void SourceLock09_CoreFile_IsPure()
        {
            string core = Strip(ReadSource("src", "Core", "GatheringXpRules.cs"));
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("BepInEx", core);
            Assert.DoesNotContain("HarmonyLib", core);
            Assert.DoesNotContain("ZNetView", core);
            Assert.DoesNotContain("HitData", core);
            Assert.False(Regex.IsMatch(core, @"\bPlayer\b"), "Core 规则层不得引用 Player 类型");
        }

        // §9.2-10：新文件每个 catch 块内含 LogWarning(
        [Fact]
        public void SourceLock10_EveryCatchHasLogWarning()
        {
            string patch = Strip(ReadSource("src", "GatheringXpPatch.cs"));
            List<string> blocks = ExtractCatchBlocks(patch);
            Assert.True(blocks.Count > 0, "未识别到任何 catch 块（解析口径失效）");
            foreach (string block in blocks)
            {
                Assert.Contains("LogWarning(", block);
            }
        }

        // §9.2-11：反向锁 —— 本批零新增 RPC；计数随 forge-audit §4.3 新增 DdSkillRegistryAudit 升为 39 / 泛型 38（非本批变更，按预留口子同步）
        [Fact]
        public void SourceLock11_CoopRpcRegistrationCountsUnchanged()
        {
            string coop = Strip(ReadSource("src", "CoopSyncManager.cs"));
            // forge-audit §4.3：新增 DdSkillRegistryAudit（1 条 ZPackage RPC），注册数 38 → 39 / 泛型 37 → 38。
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            Assert.Equal(38, CountOf(coop, "Register<"));
        }

        // ---------- helpers ----------

        private static List<string> ExtractCatchBlocks(string code)
        {
            var blocks = new List<string>();
            foreach (Match m in Regex.Matches(code, @"\bcatch\s*(\([^)]*\))?\s*\{"))
            {
                int open = m.Index + m.Length - 1;
                int end = SourceLockKit.FindMatchingBrace(code, open);
                Assert.True(end > open, "catch 块花括号不配平");
                blocks.Add(code.Substring(m.Index, end - m.Index + 1));
            }
            return blocks;
        }

        private static string Strip(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
