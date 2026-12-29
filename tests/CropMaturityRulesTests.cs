using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B 波 · B5：**丰收领域「一次全熟」**的 xUnit 契约（规格 b-wave-spec.md §4 R2 + 拍板项 §9-6）。
    ///
    /// 本片四件事：
    ///   ① 新 Core 单源 <see cref="CropMaturityRules"/>：<see cref="CropAdvance.Ripen"/> 逐位等于旧口径、
    ///      <see cref="CropAdvance.Mature"/> 直接推满且**不被 accel 二次放大**；
    ///   ② 宿主 `ApplyPlantAccelerationOnOwner` 加末位 mode（缺省 Ripen）+ 两个调用点显式传值；
    ///   ③ 客机路径扩 `DdFertilizePlant` 载荷（`ZDOID,float,int`，0=Ripen/1=Mature），owner 端按同一档位结算；
    ///   ④ 数据 / 文案：`W17_A03a` 的 <c>display_desc</c> 与**描述生成器**都改口径为「一次全熟」。
    ///
    /// **为什么整套断言都落在 Core 上**：「一次全熟」的观感来自 `<c>Plant.Grow()</c>`，而它需要真实 Unity 场景
    /// （Physics.OverlapSphere / ZNetView / ZDO）。所以此处锁的是**输入→推进量→判熟**这条纯算术链
    /// （M2 那次数错就发生在这里），端内只剩「作物真的熟了」这一条观感项（规格 §4.7）。
    ///
    /// 数值面：Ripen 档零变化；Mature 档只在 accel&lt;2 时改变结果（≥2 今天已满，见 <see cref="GwtT3b_..."/>）。
    /// </summary>
    public sealed class CropMaturityRulesTests
    {
        /// <summary>测试用生长时间（秒）。取 100 让百分比断言无浮点噪声。</summary>
        private const float Grow = 100f;

        // ============================================================================================
        // 一、Mature 档：一次全熟（规格 §4.2 T1 / §4.6 用例 1）
        // ============================================================================================

        [Fact]
        public void Mature_AdvancesExactlyGrowTime_ForEveryAccel()
        {
            // 「一次全熟」= 推进量与等级/环数**完全无关**。表里每个 accel 都必须给出同一结果，
            // 包括 accel=1（0 级 0 环，最坏情况）与 accel=4（上限）。
            float[] accels = { 1f, 1.1f, 1.3f, 1.5f, 1.8f, 2f, 3f, 4f };
            for (int i = 0; i < accels.Length; i++)
            {
                float accel = accels[i];
                Assert.Equal(Grow, CropMaturityRules.AdvanceSeconds(CropAdvance.Mature, Grow, accel), 4);
                Assert.Equal((double)Grow, CropMaturityRules.NominalElapsedSeconds(CropAdvance.Mature, Grow, accel), 9);
                Assert.True(CropMaturityRules.ReachesMaturity(CropAdvance.Mature, Grow, accel),
                    "Mature 档在 accel=" + accel.ToString("0.0") + " 必须判熟（低环保底就是这一条）");
            }
        }

        [Fact]
        public void Mature_ElapsedIsNotMultipliedByAccel_NoDoubleAmplification()
        {
            // 变异 M-B5-3 的靶心：旧实现「回拨 0.25·accel 之后再乘一次 accel」。若 Mature 沿用那条路，
            // accel=3 时已生长时间会变成 3×growTime —— 判熟结果碰巧不变，但交给 Plant.UpdateHealth 的时间是伪造的。
            // 因此这里断言的是**精确值**，不是「≥ growTime」。
            Assert.Equal(Grow, (float)CropMaturityRules.ScaleElapsedSeconds(CropAdvance.Mature, Grow, 3f), 4);
            Assert.Equal(1d, CropMaturityRules.ElapsedScale(CropAdvance.Mature, 3f), 9);

            // 对照：Ripen 档必须保留旧行为（乘一次 accel），否则老档手感被静默改掉。
            Assert.Equal(3d, CropMaturityRules.ElapsedScale(CropAdvance.Ripen, 3f), 9);
        }

        [Fact]
        public void Mature_DoesNotDependOnLevelOrRings_OnlyOnFlag()
        {
            // 语义确定：同一发技能在 10 级 0 环与 90 级 4 环给同一结果（这正是「一次全熟」相对「按等级推进」的唯一差别）。
            double low = CropMaturityRules.NominalElapsedSeconds(CropAdvance.Mature, Grow, 1.1f);
            double high = CropMaturityRules.NominalElapsedSeconds(CropAdvance.Mature, Grow, 1.4f);
            Assert.Equal(low, high, 9);
        }

        // ============================================================================================
        // 二、Ripen 档：逐位旧的温和催熟（规格 §4.2 T3 / §4.6 用例 2、5）
        // ============================================================================================

        [Fact]
        public void Ripen_MatchesLegacyFormula_AtThreeSteps()
        {
            // 旧公式 advance = growTime · clamp01(0.25·accel)：accel=1 → 25%、2 → 50%、4 → 100%（clamp01 在此恰好不裁）
            Assert.Equal(25f, CropMaturityRules.RipenAdvanceSeconds(Grow, 1f), 4);
            Assert.Equal(50f, CropMaturityRules.RipenAdvanceSeconds(Grow, 2f), 4);
            Assert.Equal(100f, CropMaturityRules.RipenAdvanceSeconds(Grow, 4f), 4);
            // 推进后的净已生长时间 = advance · accel（accel=2 恰好 100 = 熟；accel=4 是 400，判熟时按 growTime 截断）
            Assert.Equal(25d, CropMaturityRules.NominalElapsedSeconds(CropAdvance.Ripen, Grow, 1f), 9);
            Assert.Equal(100d, CropMaturityRules.NominalElapsedSeconds(CropAdvance.Ripen, Grow, 2f), 9);
        }

        [Fact]
        public void Ripen_AtAccelOne_AdvancesExactlyQuarter_AndDoesNotMature()
        {
            // §4.6 用例 5：accel=1 时只推 25%，**不熟**。这条是 M-B5-2（把缺省改成 Mature）的兜底靶。
            Assert.Equal(25f, CropMaturityRules.RipenAdvanceSeconds(Grow, 1f), 4);
            Assert.False(CropMaturityRules.ReachesMaturity(CropAdvance.Ripen, Grow, 1f));
        }

        [Fact]
        public void Ripen_LowRing_OnlyAdvancesThirtyPercent_SoHarvestWasUselessForNewPlayers()
        {
            // 规格 §4.1 低环保底论据：10 级 0 环 accel=1.1 ⇒ 只推 30.25%。
            // B5 之前的丰收领域对这类角色**收不了成**——这条测试是「本项到底修了什么」的可执行说明。
            Assert.Equal(1.1f, WorldHookRules.ComputeGrowAcceleration(10, 0), 4);
            double nominal = CropMaturityRules.NominalElapsedSeconds(CropAdvance.Ripen, Grow, 1.1f);
            Assert.Equal(Grow * 0.3025f, (float)nominal, 3);
            Assert.False(CropMaturityRules.ReachesMaturity(CropAdvance.Ripen, Grow, 1.1f));

            // 同一角色换丰收领域（Mature）=> 100%，这就是本波的全部收益。
            Assert.True(CropMaturityRules.ReachesMaturity(CropAdvance.Mature, Grow, 1.1f));
        }

        [Fact]
        public void GwtT3b_HighRingAlreadyMaturesToday_AndB5KeepsIt()
        {
            // 规格 §4.2 T3b（审察 M2 订正）：accel≥2 时**旧口径就已一次成熟**，本项不改变高环行为。
            // 锁两件事：① 旧算式的净推进比例在 2.0 恰好等于 1；② Ripen 档今天仍推满（不被 B5 顺手"降级"）。
            Assert.Equal(1f, CropMaturityRules.LegacyEffectiveProgressRatio(2f), 4);
            Assert.True(CropMaturityRules.ReachesMaturity(CropAdvance.Ripen, Grow, 2f));
            Assert.Equal((double)Grow, CropMaturityRules.NominalElapsedSeconds(CropAdvance.Ripen, Grow, 2f), 9);

            // 边界：1.99 还不熟（0.25·1.99² = 0.990025）——证明「≥2」不是「差不多就行」。
            Assert.False(CropMaturityRules.ReachesMaturity(CropAdvance.Ripen, Grow, 1.99f));
        }

        // ============================================================================================
        // 三、边界收口（规格 §4.6 用例 3、4）
        // ============================================================================================

        [Fact]
        public void GrowTime_Sanitize_NonPositiveOrNaN_FallsBackToFloor()
        {
            // 逐位对齐旧宿主：`Mathf.Max(10f, m_growTimeMax > 0 ? m_growTimeMax : m_growTime)`
            Assert.Equal(10f, CropMaturityRules.SanitizeGrowTime(0f, 0f), 4);
            Assert.Equal(50f, CropMaturityRules.SanitizeGrowTime(0f, 50f), 4);   // max 未配置 ⇒ 用 m_growTime
            Assert.Equal(45f, CropMaturityRules.SanitizeGrowTime(float.NaN, 45f), 4);
            Assert.Equal(10f, CropMaturityRules.SanitizeGrowTime(-5f, -5f), 4);
            Assert.Equal(2000f, CropMaturityRules.SanitizeGrowTime(2000f, 10f), 4); // 取上界 = 对任意 m_seed 都成立
            Assert.Equal(10f, CropMaturityRules.MinGrowTime, 4);
        }

        [Fact]
        public void Accel_Clamped_ToUnitAndCap()
        {
            // 界唯一真源在 WorldHookRules（禁在本类另写一份 4f）
            Assert.Equal(WorldHookRules.MinGrowAcceleration, CropMaturityRules.ClampAccel(0.5f), 4);
            Assert.Equal(WorldHookRules.MaxGrowAcceleration, CropMaturityRules.ClampAccel(9f), 4);
            Assert.Equal(WorldHookRules.MinGrowAcceleration, CropMaturityRules.ClampAccel(float.NaN), 4);
            Assert.Equal(1.5f, CropMaturityRules.ClampAccel(1.5f), 4);
            Assert.True(CropMaturityRules.ClampAccel(-100f) >= 1f);
        }

        // ============================================================================================
        // 四、旧算式数学锁（规格 §4.6 用例 6，防审察 M2 复发）
        // ============================================================================================

        [Fact]
        public void LegacyProgressRatio_MatchesM2Table()
        {
            // 这张表就是 M2 的结论：净推进 = 0.25·accel² ⇒ **accel≥2 即熟**（不是 R1 写的 ≥4）。
            // 谁要改回「看等级推进」的旧口径，必须先改这里的数字——然后本用例立刻红。
            Assert.Equal(0.25f, CropMaturityRules.LegacyEffectiveProgressRatio(1f), 4);
            Assert.Equal(0.3025f, CropMaturityRules.LegacyEffectiveProgressRatio(1.1f), 4);
            Assert.Equal(0.4225f, CropMaturityRules.LegacyEffectiveProgressRatio(1.3f), 4);
            Assert.Equal(0.5625f, CropMaturityRules.LegacyEffectiveProgressRatio(1.5f), 4);
            Assert.Equal(0.81f, CropMaturityRules.LegacyEffectiveProgressRatio(1.8f), 4);
            Assert.Equal(1f, CropMaturityRules.LegacyEffectiveProgressRatio(2f), 4);
            Assert.Equal(2.25f, CropMaturityRules.LegacyEffectiveProgressRatio(3f), 4); // 超额未 clamp（判熟时截断）
        }

        [Fact]
        public void LegacyProgress_AggreesWithRipenRuntimePath()
        {
            // 文档函数必须与运行时路径同口径（否则文档会再骗一次人）：两边都从 0.25·accel 出发。
            float[] accels = { 1f, 1.1f, 1.5f, 2f, 3f };
            for (int i = 0; i < accels.Length; i++)
            {
                float accel = accels[i];
                float docSeconds = CropMaturityRules.LegacyEffectiveProgress(Grow, accel);
                double runtimeSeconds = CropMaturityRules.NominalElapsedSeconds(CropAdvance.Ripen, Grow, accel);
                Assert.Equal(docSeconds, (float)runtimeSeconds, 3); // 差在 float/double 的乘算顺序，末位可忽略
            }
        }

        [Fact]
        public void LegacyProgress_GrowTimeIsFloored_NotZero()
        {
            Assert.Equal(2.5f, CropMaturityRules.LegacyEffectiveProgress(0f, 1f), 4);
            Assert.Equal(25f, CropMaturityRules.LegacyEffectiveProgress(100f, 1f), 4);
        }

        // ============================================================================================
        // 五、线上值（RPC 载荷位）与缺省语义
        // ============================================================================================

        [Fact]
        public void Wire_RoundTrips_AndUnknownFallsBackToRipen()
        {
            Assert.Equal(0, CropMaturityRules.ToWire(CropAdvance.Ripen));
            Assert.Equal(1, CropMaturityRules.ToWire(CropAdvance.Mature));
            Assert.Equal(CropAdvance.Ripen, CropMaturityRules.ParseWire(0));
            Assert.Equal(CropAdvance.Mature, CropMaturityRules.ParseWire(1));

            // 未知/脏值一律回落 Ripen：多给一档全熟 = 送资源漏洞，少给一档只是手感差一点。
            Assert.Equal(CropAdvance.Ripen, CropMaturityRules.ParseWire(2));
            Assert.Equal(CropAdvance.Ripen, CropMaturityRules.ParseWire(-1));
            Assert.Equal(CropAdvance.Ripen, CropMaturityRules.ParseWire(int.MaxValue));

            // 线上值必须与带默认参的 C# 缺省一致（0 = Ripen），否则「旧端缺位」会被读成 Mature。
            Assert.Equal(CropMaturityRules.WireRipen, (int)CropAdvance.Ripen);
            Assert.Equal(CropMaturityRules.WireMature, (int)CropAdvance.Mature);
        }

        // ============================================================================================
        // 六、宿主与 RPC 源码锁（变异 M-B5-2 / M-B5-3 / M-B5-5 的靶）
        // ============================================================================================

        [Fact]
        public void Lock_HostDefaultModeIsRipen()
        {
            // 缺省必须是 Ripen：任何漏传 mode 的旧调用点（含将来新加的）都不能被误升级成「一次全熟」。
            string host = ReadSource("src/WorldHookRuntime.cs");
            Assert.Contains("CropAdvance mode = CropAdvance.Ripen", host);
        }

        [Fact]
        public void Lock_PlantPipeline_GoesThroughCoreSingleSource()
        {
            // §4.6 源码锁②③：宿主不得再有 0.25f 推进公式，也不得把已生长时间再乘一次 accel。
            string body = PlantPipelineBody(ReadSource("src/WorldHookRuntime.cs"));

            Assert.DoesNotContain("0.25f", body);
            Assert.DoesNotContain("Clamp01", body);
            Assert.DoesNotContain("Mathf.Max(10f", body);   // growTime 收口也搬进 Core 了，禁第二份
            Assert.DoesNotContain("* clampedAccel", body);  // M-B5-3 的直接指纹

            // 两段搬运必须都调 Core（Mature 分支一旦绕过 Core 就等于绕过整份数学锁）
            Assert.Contains("CropMaturityRules.AdvanceSeconds(mode, growTime, clampedAccel)", body);
            Assert.Contains("CropMaturityRules.ScaleElapsedSeconds(", body);

            // 0.25f 在全仓只许出现在单源文件里（宿主 0 处）
            Assert.DoesNotContain("0.25f", ReadSource("src/WorldHookRuntime.cs"));
            Assert.Equal(2, CountOf(ReadSource("src/Core/CropMaturityRules.cs"), "0.25f *"));
        }

        [Fact]
        public void Lock_TwoCallSites_PassModeExplicitly()
        {
            // §4.6 源码锁①：两个调用点（单机 HandleW17 / 客机 RPC 接收）都必须显式传档位；
            // 变异「mode 未透传」在这里必红（含 RPC 侧只发 accel 的写法）。
            string host = ReadSource("src/WorldHookRuntime.cs");
            Assert.Equal(2, CountOf(host, "ApplyPlantAccelerationOnOwner(")); // 声明 1 + 调用 1
            Assert.Contains("out matured, advanceMode)", host);
            // 旗标 → 档位的唯一分叉：harvest ⇒ Mature，其余 ⇒ Ripen
            Assert.Contains("wantsHarvest ? CropAdvance.Mature : CropAdvance.Ripen", host);

            string coop = ReadSource("src/CoopSyncManager.cs");
            Assert.Equal(1, CountOf(coop, "ApplyPlantAccelerationOnOwner("));
            Assert.Contains("CropMaturityRules.ParseWire(mode)", coop);
        }

        [Fact]
        public void Lock_RpcCarriesModeInt()
        {
            // §4.4 换包边界：注册签名 + 发送 + 接收三处必须同时加 int mode（少一处就是「客机静默退化成 Ripen」）。
            string coop = ReadSource("src/CoopSyncManager.cs");
            Assert.Contains("Register<ZDOID, float, int>(\"DdFertilizePlant\", RPC_FertilizePlant)", coop);
            Assert.Contains("CropMaturityRules.ToWire(mode)", coop);
            Assert.Contains("RPC_FertilizePlant(long sender, ZDOID plantId, float accel, int mode)", coop);
            Assert.DoesNotContain("Register<ZDOID, float>(\"DdFertilizePlant\"", coop);
        }

        // ============================================================================================
        // 七、数据与文案口径（规格 §4.4 / §4.5：库内唯一使用者 = W17_A03a）
        // ============================================================================================

        [Fact]
        public void Data_W17A03a_IsTheSingleLiveHarvestDomain()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();

            int harvestUsers = 0;
            SkillDefV3 target = null;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.Payloads == null) continue;
                for (int j = 0; j < def.Payloads.Count; j++)
                {
                    SkillDefPayloadV3 p = def.Payloads[j];
                    if (p == null || p.Kind != SkillPayloadKind.SetCooldownOrFlag) continue;
                    string flag;
                    if (!p.Params.TryGetValue("flag", out flag) || flag != "w17_harvest") continue;
                    harvestUsers++;
                    target = def;
                }
            }
            // 换语义的爆炸半径 = 这一个旗标的使用者数。变成 2 条就有第二个人被静默加强，必须重新拍板。
            Assert.Equal(1, harvestUsers);
            Assert.NotNull(target);
            Assert.Equal("W17_A03a", target.SkillId);

            // [规格同步 · 2026-12-26 击杀节奏重设] cd 1→10 / cost_spirit 1→15（utility 回填；半径 30 未动）
            Assert.Equal(10f, target.Cd, 4);
            Assert.Equal(15f, target.CostSpirit, 4);
            Assert.Equal(SkillTargeting.WorldTerrain, target.Targeting);
            string radius;
            Assert.True(target.TargetParams.TryGetValue("radius", out radius));
            Assert.Equal("30", radius);

            // 半径内的全部作物一次全熟 ⇒ 不加「每次 N 株」运行时帽（规格 §4.3 平衡闸口径）
            Assert.Contains("一次全熟", target.DisplayDesc);
        }

        [Fact]
        public void Description_HarvestFlag_TellsOnceMature_NotRawFlag()
        {
            // 关键：W17_A03a 的 desc_auto=true ⇒ 玩家看到的是生成串，不是 display_desc。
            // 所以「描述口径改一次全熟」必须落在生成器上，否则改了等于没改（本用例就是那条锁）。
            string harvest = SkillForgeDescription.Generate(FlagDef("w17_harvest", "25"));
            Assert.Contains("一次全熟", harvest);
            Assert.Contains("25 秒", harvest);
            Assert.DoesNotContain("w17_harvest", harvest);   // 讲结果不讲实现
            Assert.DoesNotContain("设置标记", harvest);

            // 温和档不得自称「一次全熟」（两条旗标的语义必须在文案里也分得开）
            string ripen = SkillForgeDescription.Generate(FlagDef("w17_ripen", "25"));
            Assert.Contains("加速成熟", ripen);
            Assert.DoesNotContain("一次全熟", ripen);

            // 未写 duration 时不能凭空造一个秒数（“秒”字还会出现在冷却行，所以这里盯“采集增产”整句）
            string noDuration = SkillForgeDescription.Generate(FlagDef("w17_harvest", null));
            Assert.Contains("半径内作物一次全熟", noDuration);
            Assert.DoesNotContain("采集增产", noDuration);
        }

        [Fact]
        public void Description_FreeFormFlag_StillEchoesRawName()
        {
            // 本片只翻译四条世界钩子旗标；自定义开关名必须继续原样回显（不吞信息、不硬塞语义）。
            string desc = SkillForgeDescription.Generate(FlagDef("my_w17_lookalike", "25"));
            Assert.Contains("设置标记「my_w17_lookalike」", desc);
            Assert.DoesNotContain("一次全熟", desc);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>截 <c>ApplyPlantAccelerationOnOwner</c> 的方法体（到下一个方法声明前），锁只作用于这段。</summary>
        private static string PlantPipelineBody(string hostSource)
        {
            const string start = "internal static bool ApplyPlantAccelerationOnOwner(";
            const string end = "internal static bool ApplyPickableBonusOnOwner(";
            int from = hostSource.IndexOf(start, StringComparison.Ordinal);
            Assert.True(from >= 0, "宿主里找不到 ApplyPlantAccelerationOnOwner 声明");
            int to = hostSource.IndexOf(end, from, StringComparison.Ordinal);
            Assert.True(to > from, "找不到方法体结束锚点 ApplyPickableBonusOnOwner");
            return hostSource.Substring(from, to - from);
        }

        /// <summary>最小可存定义（只测文案，不夹带别的红）。</summary>
        private static SkillDefV3 FlagDef(string flag, string duration)
        {
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.SetCooldownOrFlag };
            payload.Params["flag"] = flag;
            if (duration != null) payload.Params["duration"] = duration;
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_B5_DESC",
                WuhunId = "W17",
                School = "辅助",
                Name = "丰收领域",
                Targeting = SkillTargeting.WorldTerrain,
                Delivery = SkillDelivery.Instant,
                MinRing = 1,
                FixedRing = 0,
                Cd = 120f,
                CostSpirit = 45,
                Payloads = new List<SkillDefPayloadV3> { payload }
            };
            return def;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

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

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
