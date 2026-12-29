using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// BA0（K-B14 召唤平衡 + K-B15 同角色全局一批）离线锁：OB-21~25。
    /// <para>真源：`.scratch/mp-boss-truebody/spec-boss-truebody-v1.2.md` §S1~S3
    /// ＋`decision-supplement-n1n2.md` K-B14/K-B15＋T-B10~12。</para>
    /// <para>诚实边界：本文件只锁**规则层数值/真值表**与**源码接线形状**；真单位生成/销毁/观感/联机
    /// 只能端内验（G-B18~23，归 BA10），本文件不冒充已验。</para>
    /// </summary>
    public sealed class BossSummonBalanceBa0Tests
    {
        // ============================================================================================
        // OB-21 PerCast＝cap（K-B14「每次施放直接召满上限」）
        // ============================================================================================

        [Fact]
        public void O21_PerCastEqualsCap_ForFiveSummonKeys()
        {
            // 常量单源：S03 3 / S06 5 / 混召 4（MixedSummonPerCast = MixedSummonCap）
            Assert.Equal(3, BossMechanicRules.S03SummonCap);
            Assert.Equal(5, BossMechanicRules.S06SummonCap);
            Assert.Equal(4, BossMechanicRules.MixedSummonCap);
            Assert.Equal(BossMechanicRules.MixedSummonCap, BossMechanicRules.MixedSummonPerCast);

            var expected = new[]
            {
                (Soul: "S02", Key: BossMechanicRules.SummonMechanicKeyElderRoots, PerCast: 15),
                (Soul: "S03", Key: "S03_summon", PerCast: 3),
                (Soul: "S03", Key: "S03_mixsummon", PerCast: 4),
                (Soul: "S06", Key: "S06_summon", PerCast: 5),
                (Soul: "S08", Key: BossMechanicRules.SummonMechanicKeyFrozenKingTendrils, PerCast: 9),
            };
            foreach (var e in expected)
            {
                BossMechanicSpec spec;
                Assert.True(BossMechanicRules.TryGetSpec(e.Soul, e.Key, out spec), e.Key + " 必须在机制表内");
                Assert.Equal(BossMechanicKind.Summon, spec.Kind);
                // PerCast == 同源 cap（机制表 SummonCap）且 == 同屏上限函数结果
                Assert.Equal(e.PerCast, spec.SummonCap);
                Assert.Equal(e.PerCast, BossMechanicRules.SummonUnitPerCastFor(e.Key));
                Assert.Equal(e.PerCast, BossMechanicRules.SummonUnitCapFor(e.Key, spec.SummonCap));
            }
        }

        [Theory]
        [InlineData("S02_obstacle")]
        [InlineData("S02_volley")]
        [InlineData("S03_zone")]
        [InlineData("S07_obstacle")]
        [InlineData("S06_teleport")]
        [InlineData("")]
        [InlineData(null)]
        public void O21_NonSummonKeys_FallBackToOne_AndZeroSpread(string key)
        {
            // 旧行为零变化：非召唤键 / 空键 PerCast 回落 1、无散布
            Assert.Equal(1, BossMechanicRules.SummonUnitPerCastFor(key));
            Assert.Equal(0f, BossMechanicRules.SummonUnitSpreadRadiusFor(key), 3);
        }

        [Fact]
        public void O21_SourceLock_PerCastTiedToCapConstants_AndMutationsCaught()
        {
            string rules = ReadSource("src", "Core", "BossMechanicRules.cs");
            Assert.True(PerCastTiedToCapInvariant(rules),
                "PerCast 必须与 cap 常量单源（BuildMechanics 与 SummonUnitPerCastFor 同源，禁字面量脱钩）");

            // 变异①：PerCast 与 cap 脱钩（写死旧 2）⇒ 红
            string mut1 = rules.Replace("public const int MixedSummonPerCast = MixedSummonCap;",
                "public const int MixedSummonPerCast = 2;");
            Assert.NotEqual(rules, mut1);
            Assert.False(PerCastTiedToCapInvariant(mut1), "变异（MixedSummonPerCast=2 旧值）必须判红");

            // 变异②：S03 PerCast 写死旧 1 ⇒ 红
            string mut2 = rules.Replace("new SummonPerCastSpec(S03SummonCap,", "new SummonPerCastSpec(1,");
            Assert.NotEqual(rules, mut2);
            Assert.False(PerCastTiedToCapInvariant(mut2), "变异（S03 软泥 PerCast=1 旧值）必须判红");

            // 变异③：机制表 cap 写回裸字面量（与常量脱钩）⇒ 红
            string mut3 = rules.Replace("S(\"S06_summon\", S06SummonCap)", "S(\"S06_summon\", 5)");
            Assert.NotEqual(rules, mut3);
            Assert.False(PerCastTiedToCapInvariant(mut3), "变异（S06 机制表 cap 写裸字面量）必须判红");
        }

        private static bool PerCastTiedToCapInvariant(string rulesSrc)
        {
            string src = SourceLockKit.StripComments(rulesSrc);
            return src.Contains("public const int MixedSummonPerCast = MixedSummonCap;")
                && src.Contains("S(\"S03_summon\", S03SummonCap)")
                && src.Contains("S(\"S06_summon\", S06SummonCap)")
                && src.Contains("new SummonPerCastSpec(S03SummonCap,")
                && src.Contains("new SummonPerCastSpec(MixedSummonPerCast,")
                && src.Contains("new SummonPerCastSpec(S06SummonCap,")
                && !src.Contains("S(\"S03_summon\", 3)")
                && !src.Contains("S(\"S06_summon\", 5)")
                && !src.Contains("MixedSummonPerCast = 2;");
        }

        // ============================================================================================
        // OB-22 TTL Boss 真单位域 30s（K-B14＋T-B12 分域）
        // ============================================================================================

        [Fact]
        public void O22_ClampBossRealSummonTtl_TruthTable()
        {
            // K-B14：Boss 召唤 TTL 7s→30s；下限共用 MinSummonTtlSeconds=6（禁第二份 6）
            Assert.Equal(30f, BossMechanicRules.MaxBossRealSummonTtlSeconds, 3);
            Assert.Equal(30f, BossMechanicRules.DefaultBossRealSummonTtlSeconds, 3);
            Assert.Equal(6f, BossMechanicRules.MinSummonTtlSeconds, 3);

            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(45f), 3);      // 超上限 → 30
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(30f), 3);      // 恰上限
            Assert.Equal(15f, BossMechanicRules.ClampBossRealSummonTtl(15f), 3);      // 域内透传
            Assert.Equal(6f, BossMechanicRules.ClampBossRealSummonTtl(6f), 3);        // 恰下限（= MinSummonTtlSeconds）
            Assert.Equal(6f, BossMechanicRules.ClampBossRealSummonTtl(1f), 3);        // 低于下限 → 6
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(0f), 3);       // 0 = 未声明 → 默认 30
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(-5f), 3);
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(float.NaN), 3);
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(float.PositiveInfinity), 3);
            Assert.Equal(30f, BossMechanicRules.ClampBossRealSummonTtl(float.NegativeInfinity), 3);
        }

        [Fact]
        public void O22_DomainGuard_OldClampAndWorkshopFallbackUntouched()
        {
            // ★分域守卫（工坊零波及反向锁）：旧 6~8 常量/ClampSummonTtl/工坊回落一律原值不变
            Assert.Equal(8f, BossMechanicRules.MaxSummonTtlSeconds, 3);
            Assert.Equal(7f, BossMechanicRules.DefaultSummonTtlSeconds, 3);
            Assert.Equal(6f, BossMechanicRules.MinSummonTtlSeconds, 3);
            Assert.Equal(8f, BossMechanicRules.ClampSummonTtl(30f), 3);
            Assert.Equal(7f, BossMechanicRules.ClampSummonTtl(float.NaN), 3);
            Assert.Equal(30f, BossMechanicRules.ClampSummonTtlWorkshop(60f), 3);
            Assert.Equal(7f, BossMechanicRules.ClampSummonTtlWorkshop(float.NaN), 3);

            // 工坊参数出口回落仍 7s（SkillEntityParams:384）与幻影出口仍 6~8（:374）
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(SkillParamMap.Empty, out p, out error), error);
            Assert.Equal(7f, p.EffectiveLifetimeWorkshop, 3);
            Assert.Equal(7f, p.EffectiveLifetime, 3);
            Assert.True(SummonParams.TryParse(Map("duration", "20"), out p, out error), error);
            Assert.Equal(20f, p.EffectiveLifetimeWorkshop, 3);   // 工坊 6~30 内透传
            Assert.Equal(8f, p.EffectiveLifetime, 3);             // 幻影域仍被旧钳压到 8
        }

        [Fact]
        public void O22_SourceLock_DomainWiringAndOldClampMutationIsCaught()
        {
            string rules = ReadSource("src", "Core", "BossMechanicRules.cs");
            string adapter = ReadSource("src", "BossSummonUnitRuntime.cs");
            string runtime = ReadSource("src", "SummonUnitRuntime.cs");
            Assert.True(TtlDomainWiringInvariant(rules, adapter, runtime), "Boss 真单位 TTL 域接线必须完整且旧钳不动");

            // 变异①：顺手改旧钳（MaxSummonTtlSeconds 8→30）⇒ 红（工坊/幻影波及）
            string mut1 = rules.Replace("public const float MaxSummonTtlSeconds = 8f;",
                "public const float MaxSummonTtlSeconds = 30f;");
            Assert.NotEqual(rules, mut1);
            Assert.False(TtlDomainWiringInvariant(mut1, adapter, runtime), "变异（改旧钳上限 8→30）必须判红");

            // 变异②：旧默认 7→30 ⇒ 红（工坊回落变 30）
            string mut2 = rules.Replace("public const float DefaultSummonTtlSeconds = 7f;",
                "public const float DefaultSummonTtlSeconds = 30f;");
            Assert.NotEqual(rules, mut2);
            Assert.False(TtlDomainWiringInvariant(mut2, adapter, runtime), "变异（改旧默认 7→30）必须判红");

            // 变异③：Configure 的 bind=true 分支退回旧 6~8 钳 ⇒ 红（Boss 真单位只活 8s）
            string mut3 = runtime.Replace("? BossMechanicRules.ClampBossRealSummonTtl(ttlSeconds)",
                "? BossMechanicRules.ClampSummonTtl(ttlSeconds)");
            Assert.NotEqual(runtime, mut3);
            Assert.False(TtlDomainWiringInvariant(rules, adapter, mut3), "变异（bind=true 退回旧钳）必须判红");
        }

        private static bool TtlDomainWiringInvariant(string rulesSrc, string adapterSrc, string runtimeSrc)
        {
            string rules = SourceLockKit.StripComments(rulesSrc);
            string adapter = SourceLockKit.StripComments(adapterSrc);
            string runtime = SourceLockKit.StripComments(runtimeSrc);

            // 旧常量/旧钳一字不动
            bool oldDomain = rules.Contains("public const float MaxSummonTtlSeconds = 8f;")
                && rules.Contains("public const float DefaultSummonTtlSeconds = 7f;")
                && rules.Contains("return Math.Clamp(requested, MinSummonTtlSeconds, MaxSummonTtlSeconds);")
                && rules.Contains("return Math.Clamp(requested, MinSummonTtlSeconds, MaxSummonTtlWorkshopSeconds);");
            // 新域常量/钳
            bool newDomain = rules.Contains("public const float MaxBossRealSummonTtlSeconds = 30f;")
                && rules.Contains("public const float DefaultBossRealSummonTtlSeconds = 30f;")
                && rules.Contains("return Math.Clamp(requested, MinSummonTtlSeconds, MaxBossRealSummonTtlSeconds);");
            // BossSummonUnitRuntime 三个 ttl 点换新域（SpawnFor/SpawnMeteorAshlands/SpawnMixedFor），旧钳零命中
            bool adapterWired = CountOf(adapter, "BossMechanicRules.ClampBossRealSummonTtl(BossMechanicRules.DefaultBossRealSummonTtlSeconds)") == 3
                && !adapter.Contains("ClampSummonTtl(");
            // Configure 的 bind=true 分支换新域，工坊分支不动
            bool configureWired = runtime.Contains("? BossMechanicRules.ClampBossRealSummonTtl(ttlSeconds)")
                && runtime.Contains(": BossMechanicRules.ClampSummonTtlWorkshop(ttlSeconds);");
            return oldDomain && newDomain && adapterWired && configureWired;
        }

        // ============================================================================================
        // OB-23 CD 召唤键统一 60s（K-B14：覆盖表先于缩放，独立于上限 30）
        // ============================================================================================

        [Fact]
        public void O23_SummonKeysCdIsSixty_IndependentOfDurationAndScale()
        {
            Assert.Equal(60f, BossMechanicRules.SummonMechanicCdSeconds, 3);
            Assert.Equal(30f, BossMechanicRules.MaxScaledMechanicCdSeconds, 3); // 上限 30 不变，60 不靠改上限

            var summonKeys = new[]
            {
                (Soul: "S02", Key: BossMechanicRules.SummonMechanicKeyElderRoots),
                (Soul: "S03", Key: "S03_summon"),
                (Soul: "S03", Key: "S03_mixsummon"),
                (Soul: "S06", Key: "S06_summon"),
                (Soul: "S08", Key: BossMechanicRules.SummonMechanicKeyFrozenKingTendrils),
            };
            float[] durations = { 1f, 25f, 60f, 120f, 300f, 600f, 3600f };
            foreach (var k in summonKeys)
            {
                foreach (float d in durations)
                {
                    Assert.Equal(60f, BossMechanicRules.ResolveMechanicCdSecondsForKey(k.Soul, k.Key, d), 3);
                }
            }

            // 对照：非召唤键仍走旧口径（缩放/特殊覆盖不动）
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", "S03_zone", 25f), 3);
            Assert.Equal(30f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", "S03_zone", 300f), 3);
            Assert.Equal(VanillaAoeCloudRules.MechanicCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", VanillaAoeCloudRules.MechanicKey, 25f), 3);
            Assert.Equal(FrozenKingSkillRules.SweepMechanicCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S08", FrozenKingSkillRules.SweepMechanicKey, 25f), 3);
            Assert.Equal(MeteorDescentRules.MeteorDescentCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "S07_meteor", 25f), 3);
        }

        [Fact]
        public void O23_SourceLock_OverrideTableFiveSummonKeys_AndMutationsCaught()
        {
            string rules = ReadSource("src", "Core", "BossMechanicRules.cs");
            Assert.True(CdOverrideInvariant(rules), "CD 覆盖表必须登记 5 个召唤键=SummonMechanicCdSeconds，且覆盖表先于缩放");

            // 变异①：少登一个召唤键（S03_summon 掉表 ⇒ 回落缩放 6s）⇒ 红
            string mut1 = rules.Replace("l[\"S03_summon\"] = SummonMechanicCdSeconds;",
                "// [变异] S03_summon 掉表");
            Assert.NotEqual(rules, mut1);
            Assert.False(CdOverrideInvariant(mut1), "变异（S03_summon 掉表）必须判红");

            // 变异②：CD60 误进缩放档（把缩放上限 30 改成 60）⇒ 红（非召唤键缩放上限被改）
            string mut2 = rules.Replace("public const float MaxScaledMechanicCdSeconds = 30f;",
                "public const float MaxScaledMechanicCdSeconds = 60f;");
            Assert.NotEqual(rules, mut2);
            Assert.False(CdOverrideInvariant(mut2), "变异（60 写进缩放上限）必须判红");

            // 变异③：覆盖表不再先于缩放（删掉 TryGetValue 早退分支）⇒ 红
            string mut3 = rules.Replace("if (!string.IsNullOrEmpty(mechanicKey) && s_mechanicCdOverrides.TryGetValue(mechanicKey, out overridden))",
                "if (false && s_mechanicCdOverrides.TryGetValue(mechanicKey, out overridden))");
            Assert.NotEqual(rules, mut3);
            Assert.False(CdOverrideInvariant(mut3), "变异（覆盖表不再优先）必须判红");
        }

        private static bool CdOverrideInvariant(string rulesSrc)
        {
            string src = SourceLockKit.StripComments(rulesSrc);
            string body = SourceLockKit.ExtractMethodBody(src, "private static Dictionary<string, float> BuildMechanicCdOverrides()");
            string resolver = SourceLockKit.ExtractMethodBody(src, "public static float ResolveMechanicCdSecondsForKey(");
            bool consts = src.Contains("public const float SummonMechanicCdSeconds = 60f;")
                && src.Contains("public const float MaxScaledMechanicCdSeconds = 30f;");
            bool fiveSummon = CountOf(body, "= SummonMechanicCdSeconds;") == 5
                && body.Contains("l[SummonMechanicKeyElderRoots] = SummonMechanicCdSeconds;")
                && body.Contains("l[\"S03_summon\"] = SummonMechanicCdSeconds;")
                && body.Contains("l[\"S03_mixsummon\"] = SummonMechanicCdSeconds;")
                && body.Contains("l[\"S06_summon\"] = SummonMechanicCdSeconds;")
                && body.Contains("l[SummonMechanicKeyFrozenKingTendrils] = SummonMechanicCdSeconds;")
                && CountOf(body, "l[") == 7; // 2 旧（毒云/横扫）＋5 新（召唤）
            int tryIdx = resolver.IndexOf("s_mechanicCdOverrides.TryGetValue", StringComparison.Ordinal);
            int specIdx = resolver.IndexOf("TryGetSpec(soulId, mechanicKey, out spec)", StringComparison.Ordinal);
            int scaledIdx = resolver.IndexOf("ResolveScaledMechanicCdSeconds(trueBodyDurationSeconds)", StringComparison.Ordinal);
            bool order = tryIdx >= 0 && specIdx > tryIdx && scaledIdx > tryIdx
                && !resolver.Contains("if (false &&");
            return consts && fiveSummon && order;
        }

        // ============================================================================================
        // OB-24 跨键清场（K-B15 / T-B10：同角色全局一批，施放级一次，bind=true 过滤）
        // ============================================================================================

        [Fact]
        public void O24_Wiring_EvictAllBossUnitsFor_PlacementAndFilter()
        {
            string adapter = ReadSource("src", "BossSummonUnitRuntime.cs");
            string runtime = ReadSource("src", "SummonUnitRuntime.cs");
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.True(EvictionWiringInvariant(adapter, runtime, executor), "跨键清场接线/过滤/调用层不符 T-B10");

            // 变异①：清场放 Spawn 体内（逐只调用 ⇒ 自残本批新单位，阻断级）⇒ 红
            string mutSpawnBody = runtime.Replace("PruneDestroyed(list);",
                "PruneDestroyed(list);\n            EvictAllBossUnitsFor(caster);");
            Assert.NotEqual(runtime, mutSpawnBody);
            Assert.False(EvictionWiringInvariant(adapter, mutSpawnBody, executor), "变异（清场放 Spawn 体内）必须判红");

            // 变异②：施放级调用缺失（SpawnFor/SpawnMixedFor 不调清场）⇒ 红
            string mutNoCall = adapter.Replace("SummonUnitRuntime.EvictAllBossUnitsFor(caster);", "// [变异] 清场删去");
            Assert.NotEqual(adapter, mutNoCall);
            Assert.False(EvictionWiringInvariant(mutNoCall, runtime, executor), "变异（施放级清场缺失）必须判红");

            // 变异③：不过滤 bind（清到工坊单位）⇒ 红
            string mutNoBindFilter = runtime.Replace("if (u == null || !u.BindsTrueBodyWindow) continue;",
                "if (u == null) continue;");
            Assert.NotEqual(runtime, mutNoBindFilter);
            Assert.False(EvictionWiringInvariant(adapter, mutNoBindFilter, executor), "变异（不过滤 bind=true）必须判红");

            // 变异④：清场误入工坊路径（SkillPayloadExecutor 调清场）⇒ 红
            string mutWorkshop = executor.Replace("if (summon.HasUnit)",
                "SummonUnitRuntime.EvictAllBossUnitsFor(caster);\n            if (summon.HasUnit)");
            Assert.NotEqual(executor, mutWorkshop);
            Assert.False(EvictionWiringInvariant(adapter, runtime, mutWorkshop), "变异（清场进工坊路径）必须判红");
        }

        private static bool EvictionWiringInvariant(string adapterSrc, string runtimeSrc, string executorSrc)
        {
            string adapter = SourceLockKit.StripComments(adapterSrc);
            string runtime = SourceLockKit.StripComments(runtimeSrc);
            string executor = SourceLockKit.StripComments(executorSrc);

            string spawnFor = SourceLockKit.ExtractMethodBody(adapter, "public static bool SpawnFor(");
            string spawnMixed = SourceLockKit.ExtractMethodBody(adapter, "public static int SpawnMixedFor(");
            string spawnAsh = SourceLockKit.ExtractMethodBody(adapter, "public static int SpawnMeteorAshlands(");
            string spawn = SourceLockKit.ExtractMethodBody(runtime, "public static DdBossSummonUnit Spawn(");
            string evictAll = SourceLockKit.ExtractMethodBody(runtime, "internal static int EvictAllBossUnitsFor(");
            string evictSame = SourceLockKit.ExtractMethodBody(runtime, "private static int EvictSameSource(");

            // 两入口施放级各调一次，且在生成循环之前
            bool spawnForOk = CountOf(spawnFor, "SummonUnitRuntime.EvictAllBossUnitsFor(caster);") == 1
                && spawnFor.IndexOf("SummonUnitRuntime.EvictAllBossUnitsFor(caster);", StringComparison.Ordinal)
                    < spawnFor.IndexOf("for (int i = 0;", StringComparison.Ordinal);
            bool spawnMixedOk = CountOf(spawnMixed, "SummonUnitRuntime.EvictAllBossUnitsFor(caster);") == 1
                && spawnMixed.IndexOf("SummonUnitRuntime.EvictAllBossUnitsFor(caster);", StringComparison.Ordinal)
                    < spawnMixed.IndexOf("for (int i = 0;", StringComparison.Ordinal);
            // 灰烬与通用 Spawn 零清场（禁放 Spawn 体内自残新批）
            bool spawnZero = CountOf(spawn, "EvictAllBossUnitsFor") == 0;
            bool ashZero = CountOf(spawnAsh, "EvictAllBossUnitsFor") == 0;
            // 工坊路径零改动零调用
            bool workshopUntouched = executor.Contains("bindTrueBodyWindow: false")
                && executor.Contains("registerInLedger: true")
                && executor.Contains("SummonUnitRuntime.Spawn(")
                && !executor.Contains("EvictAllBossUnitsFor");

            // 清场本体：caster 维度（s_units[caster]）／不过滤 sourceKey／bind=true 过滤／倒序 RemoveAt+ForceDestroy
            int guard = evictAll.IndexOf("if (u == null || !u.BindsTrueBodyWindow) continue;", StringComparison.Ordinal);
            int removeAt = evictAll.IndexOf("list.RemoveAt(i);", StringComparison.Ordinal);
            int destroy = evictAll.IndexOf("u.ForceDestroy();", StringComparison.Ordinal);
            bool bodyOk = evictAll.Contains("s_units.TryGetValue(caster, out list)")
                && !evictAll.Contains("SourceKey")
                && evictAll.Contains("for (int i = list.Count - 1; i >= 0; i--)")
                && guard > 0 && removeAt > guard && destroy > removeAt;
            // 访问器 + EvictSameSource 零改动
            bool accessor = runtime.Contains("internal bool BindsTrueBodyWindow { get { return _bindTrueBodyWindow; } }");
            bool sameSourceUntouched = evictSame.Contains("SkillSummonRoster.SelectEvictionsForCap(")
                && !evictSame.Contains("EvictAllBossUnitsFor")
                && !evictSame.Contains("BindsTrueBodyWindow");

            return spawnForOk && spawnMixedOk && spawnZero && ashZero && workshopUntouched
                && bodyOk && accessor && sameSourceUntouched;
        }

        // ============================================================================================
        // OB-25（OB-20 新形态）保留机制位「允许改动面」守卫：清单外冻结（禁放宽）
        // ============================================================================================

        [Fact]
        public void O25_AllowedChangeFace_FrozenFaceIntact_AndMutationsCaught()
        {
            // 机制表结构/计数锚不变：机制 29 条（S01 1/S02 3/S03 4/S04 4/S05 3/S06 5/S07 2/S08 7）
            Assert.Single(BossMechanicRules.MechanicFor("S01"));
            Assert.Equal(3, BossMechanicRules.MechanicFor("S02").Count);
            Assert.Equal(4, BossMechanicRules.MechanicFor("S03").Count);
            Assert.Equal(4, BossMechanicRules.MechanicFor("S04").Count);
            Assert.Equal(3, BossMechanicRules.MechanicFor("S05").Count);
            Assert.Equal(5, BossMechanicRules.MechanicFor("S06").Count);
            Assert.Equal(2, BossMechanicRules.MechanicFor("S07").Count);
            Assert.Equal(7, BossMechanicRules.MechanicFor("S08").Count);

            string rules = ReadSource("src", "Core", "BossMechanicRules.cs");
            string adapter = ReadSource("src", "BossSummonUnitRuntime.cs");
            string runtime = ReadSource("src", "SummonUnitRuntime.cs");
            string bossRuntime = ReadSource("src", "BossMechanicRuntime.cs");
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.True(AllowedChangeFaceInvariant(rules, adapter, runtime, bossRuntime, executor),
                "保留机制位冻结面（分派/绑定 cap/窗口判据/工坊路径）被改");

            // 变异①：动 cap 值（S06 5→4）⇒ 红
            string mutCap = rules.Replace("public const int S06SummonCap = 5;", "public const int S06SummonCap = 4;");
            Assert.NotEqual(rules, mutCap);
            Assert.False(AllowedChangeFaceInvariant(mutCap, adapter, runtime, bossRuntime, executor),
                "变异（动 cap 值）必须判红");

            // 变异②：动窗口收尾判据（去掉 _hadWindowAtSpawn 门）⇒ 红
            string mutWindow = runtime.Replace("if (_bindTrueBodyWindow && _hadWindowAtSpawn)",
                "if (_bindTrueBodyWindow)");
            Assert.NotEqual(runtime, mutWindow);
            Assert.False(AllowedChangeFaceInvariant(rules, adapter, mutWindow, bossRuntime, executor),
                "变异（动窗口判据）必须判红");

            // 变异③：动机制分派（混合召分支挪后）⇒ 红
            string mutDispatch = bossRuntime.Replace("if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))",
                "if (false && BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))");
            Assert.NotEqual(bossRuntime, mutDispatch);
            Assert.False(AllowedChangeFaceInvariant(rules, adapter, runtime, mutDispatch, executor),
                "变异（动机制分派）必须判红");
        }

        private static bool AllowedChangeFaceInvariant(string rulesSrc, string adapterSrc, string runtimeSrc,
            string bossRuntimeSrc, string executorSrc)
        {
            string rules = SourceLockKit.StripComments(rulesSrc);
            string adapter = SourceLockKit.StripComments(adapterSrc);
            string runtime = SourceLockKit.StripComments(runtimeSrc);
            string bossRuntime = SourceLockKit.StripComments(bossRuntimeSrc);
            string executor = SourceLockKit.StripComments(executorSrc);

            // 冻结面 A：BuildMechanics 绑定与 cap 值（S02 15 / S03 3 / S03 混召 4 / S06 5 / S08 9，常量单源）
            bool caps = rules.Contains("public const int S03SummonCap = 3;")
                && rules.Contains("public const int S06SummonCap = 5;")
                && rules.Contains("S(\"S02_summon\", ElderRootSpawnPerCastCount)")
                && rules.Contains("S(\"S03_summon\", S03SummonCap)")
                && rules.Contains("S(\"S03_mixsummon\", MixedSummonCap)")
                && rules.Contains("S(\"S06_summon\", S06SummonCap)")
                && rules.Contains("S(FrozenKingSkillRules.SummonTendrilMechanicKey, FrozenKingTendrilSpawnPerCastCount)");
            // 冻结面 B：机制分派（混合召分支先于单 prefab 分支，路由到两入口）
            string dispatch = SourceLockKit.ExtractMethodBody(bossRuntime, "public static bool DispatchSummon(");
            int mixedIdx = dispatch.IndexOf("if (BossMechanicRules.MixedSummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            int singleIdx = dispatch.IndexOf("if (BossMechanicRules.SummonUsesRealUnits(spec.Key))", StringComparison.Ordinal);
            bool dispatchOk = mixedIdx >= 0 && singleIdx > mixedIdx
                && !dispatch.Contains("if (false &&")
                && dispatch.Contains("BossSummonUnitRuntime.SpawnMixedFor(caster, soul, spec)")
                && dispatch.Contains("BossSummonUnitRuntime.SpawnFor(caster, soul, spec)");
            // 冻结面 C：真身窗口收尾判据
            string update = SourceLockKit.ExtractMethodBody(runtime, "void Update()");
            string configure = SourceLockKit.ExtractMethodBody(runtime, "public void Configure(");
            bool windowOk = update.Contains("if (_bindTrueBodyWindow && _hadWindowAtSpawn)")
                && update.Contains("|| Time.time >= local.TrueBodyUntil")
                && update.Contains("|| windowEnded)")
                && configure.Contains("_windowSoulId = bindTrueBodyWindow && soul != null ? soul.SoulId : \"\";")
                && configure.Contains("_hadWindowAtSpawn = bindTrueBodyWindow && soul != null && soul.TrueBodyUntil > Time.time;");
            // 冻结面 D：工坊路径（bind=false/ledger=true/工坊 TTL 出口）不动
            bool workshopOk = executor.Contains("float ttl = summon.EffectiveLifetimeWorkshop;")
                && executor.Contains("bindTrueBodyWindow: false")
                && executor.Contains("registerInLedger: true");
            // 允许改动面：Boss 适配层仍薄转发（窗口开/账本关，无第二份生成实现）
            bool allowedAdapterOk = adapter.Contains("SummonUnitRuntime.Spawn(")
                && adapter.Contains("bindTrueBodyWindow: true")
                && adapter.Contains("registerInLedger: false")
                && !adapter.Contains("registerInLedger: true")
                && !adapter.Contains("MakeTame()")
                && !adapter.Contains("SetDropsEnabled(false)")
                && !adapter.Contains("NeutralizeYear");
            return caps && dispatchOk && windowOk && workshopOk && allowedAdapterOk;
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string p in parts) path = Path.Combine(path, p);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += needle.Length;
            }
            return count;
        }

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var raw = new List<string>(pairs.Length);
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                dict[pairs[i]] = pairs[i + 1];
                raw.Add(pairs[i] + "=" + pairs[i + 1]);
            }
            return SkillParamMap.FromDictionary(dict, string.Join("&", raw));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
