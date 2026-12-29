using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 施工单 1 · BiomeYearHudRules 离线锁：
    //   - 生态准入（九大通过；None/All/Land/未知不通过）；
    //   - 生态来源参数化（脚下 vs 光标；光标未探索 ⇒ 不显示）；
    //   - 显隐判据逐条件单变量反例 + 12 布尔位全穷举（4096 组合）；
    //   - 消抖穷举（含 B3 三条补强：首次也走驻留、forceReset 三触发、不受支持生态立即隐藏清态）；
    //   - 文案精确串（「九成 ≤」，不含生态名、不含「精英」、不含「常见」）；
    //   - 字号常量关系（大地图 10 < 常驻 13）；
    //   - 源码锁（零 catch、零 Unity 依赖、无禁触字面量、如实性注释在位）。
    public sealed class BiomeYearHudRulesTests
    {
        private static readonly string[] NineBiomes =
        {
            "Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "Ashlands", "DeepNorth", "Ocean"
        };

        private static readonly BiomeYearHoldState EmptyHold = default(BiomeYearHoldState);

        // ---------- 生态准入 ----------

        [Fact]
        public void IsSupportedBiomeKey_OnlyNineRealBiomes()
        {
            Assert.Equal(9, MonsterScalingRules.DefaultBiomeRanges.Count);
            foreach (string key in NineBiomes) Assert.True(BiomeYearHudRules.IsSupportedBiomeKey(key), key);
            // oracle 同源：受支持集合 == DefaultBiomeRanges 键集合（不另写第二张表）。
            foreach (string key in MonsterScalingRules.DefaultBiomeRanges.Keys)
                Assert.True(BiomeYearHudRules.IsSupportedBiomeKey(key), key);

            // 哨兵/组合/未知/大小写漂移/空一律拒绝。
            string[] rejected = { null, "", " ", "None", "All", "Land", "Bog", "meadows", "Meadows|BlackForest", "AshLands", "Unknown" };
            foreach (string key in rejected)
                Assert.False(BiomeYearHudRules.IsSupportedBiomeKey(key), key ?? "<null>");
        }

        // ---------- 生态来源参数化（脚下 / 光标） ----------

        [Fact]
        public void ResolveSampleBiome_PlayerFoot_Vs_MapCursor_UnexploredHides()
        {
            // 常驻态：取玩家脚下生态（不受光标与探索态影响）。
            Assert.Equal("Meadows", BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.PlayerFoot, "Meadows", "Swamp", false));
            Assert.Equal("Meadows", BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.PlayerFoot, "Meadows", "None", true));
            Assert.Null(BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.PlayerFoot, "None", "Swamp", true));
            Assert.Null(BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.PlayerFoot, null, "Swamp", true));

            // 大地图态：取鼠标光标处生态（与原版大地图地区名同源同刻），必须已探索。
            Assert.Equal("Swamp", BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.MapCursor, "Meadows", "Swamp", true));
            Assert.Null(BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.MapCursor, "Meadows", "Swamp", false)); // 未探索 ⇒ 不显示
            Assert.Null(BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.MapCursor, "Meadows", "None", true));
            Assert.Null(BiomeYearHudRules.ResolveSampleBiome(BiomeYearHudSampleSource.MapCursor, "Meadows", null, true));

            // 两态 → 来源：常驻跟脚下、大地图跟光标。
            Assert.Equal(BiomeYearHudSampleSource.PlayerFoot, BiomeYearHudRules.SampleSourceFor(BiomeYearHudMode.Small));
            Assert.Equal(BiomeYearHudSampleSource.MapCursor, BiomeYearHudRules.SampleSourceFor(BiomeYearHudMode.Large));
        }

        // ---------- 显隐判据 ----------

        private static BiomeYearHudFacts VisibleFacts(bool smallRoot, bool largeRoot)
        {
            return new BiomeYearHudFacts
            {
                ConfigEnabled = true,
                HasPlayer = true,
                PlayerDead = false,
                InCutscene = false,
                HudUserHidden = false,
                HudVisible = true,
                MenuActive = false,
                NoMap = false,
                MinimapExists = true,
                SmallRootActive = smallRoot,
                LargeRootActive = largeRoot,
                BiomeSupported = true,
            };
        }

        [Fact]
        public void ResolveMode_BasicModes_SmallLargeBothNeither()
        {
            Assert.Equal(BiomeYearHudMode.Small, BiomeYearHudRules.ResolveMode(VisibleFacts(true, false)));
            Assert.Equal(BiomeYearHudMode.Large, BiomeYearHudRules.ResolveMode(VisibleFacts(false, true)));
            // 理论双开（原版不会发生）⇒ 固定取 Small（钉住）。
            Assert.Equal(BiomeYearHudMode.Small, BiomeYearHudRules.ResolveMode(VisibleFacts(true, true)));
            // 两根都未激活（原版 Awake 先关两根 / SetMapMode None）⇒ Hidden。
            Assert.Equal(BiomeYearHudMode.Hidden, BiomeYearHudRules.ResolveMode(VisibleFacts(false, false)));
        }

        [Fact]
        public void ResolveMode_EveryHardCondition_SingleVariableFalse_YieldsHidden()
        {
            // 逐条件单变量反例（Small 与 Large 两态各一轮）：每个条件单独为假都必须 Hidden。
            // 覆盖：开关关 / 无玩家 / 死 / 过场 / Hud.IsUserHidden / Hud.IsVisible / Menu.IsActive / noMap /
            //       Minimap 实例空 / 生态不受支持。
            var cases = new (string Name, Func<BiomeYearHudFacts, BiomeYearHudFacts> Mutate)[]
            {
                ("ConfigEnabled=false", f => { f.ConfigEnabled = false; return f; }),
                ("HasPlayer=false", f => { f.HasPlayer = false; return f; }),
                ("PlayerDead=true", f => { f.PlayerDead = true; return f; }),
                ("InCutscene=true", f => { f.InCutscene = true; return f; }),
                ("HudUserHidden=true", f => { f.HudUserHidden = true; return f; }),
                ("HudVisible=false", f => { f.HudVisible = false; return f; }),
                ("MenuActive=true", f => { f.MenuActive = true; return f; }),
                ("NoMap=true", f => { f.NoMap = true; return f; }),
                ("MinimapExists=false", f => { f.MinimapExists = false; return f; }),
                ("BiomeSupported=false", f => { f.BiomeSupported = false; return f; }),
            };
            foreach (var c in cases)
            {
                Assert.Equal(BiomeYearHudMode.Hidden, BiomeYearHudRules.ResolveMode(c.Mutate(VisibleFacts(true, false))));
                Assert.Equal(BiomeYearHudMode.Hidden, BiomeYearHudRules.ResolveMode(c.Mutate(VisibleFacts(false, true))));
            }
        }

        [Fact]
        public void ResolveMode_CtrlF3HiddenHud_CaughtByHudVisible_RootStaysActiveInHierarchy()
        {
            // 原版 Ctrl+F3 隐藏 HUD 只把 Hud 根位置搬到屏幕外（不失活地图根）⇒ 该态下地图根仍 activeInHierarchy=true。
            // 规则层靠 HudVisible=false（Hud.instance.IsVisible() 位置判据）判 Hidden——这是唯一手段，不是双保险。
            var facts = VisibleFacts(true, false);
            Assert.True(facts.SmallRootActive, "模拟：地图根仍激活");
            facts.HudVisible = false;
            Assert.Equal(BiomeYearHudMode.Hidden, BiomeYearHudRules.ResolveMode(facts));
        }

        [Fact]
        public void ResolveMode_Exhaustive_All4096BoolCombinations()
        {
            // 12 个布尔位全穷举（2^12 = 4096）：显隐判据 ≡ (全部硬条件真 && (小根∨大根))，两态 Small 优先于 Large。
            for (int mask = 0; mask < 4096; mask++)
            {
                var f = new BiomeYearHudFacts
                {
                    ConfigEnabled = Bit(mask, 0),
                    HasPlayer = Bit(mask, 1),
                    PlayerDead = Bit(mask, 2),
                    InCutscene = Bit(mask, 3),
                    HudUserHidden = Bit(mask, 4),
                    HudVisible = Bit(mask, 5),
                    MenuActive = Bit(mask, 6),
                    NoMap = Bit(mask, 7),
                    MinimapExists = Bit(mask, 8),
                    SmallRootActive = Bit(mask, 9),
                    LargeRootActive = Bit(mask, 10),
                    BiomeSupported = Bit(mask, 11),
                };
                bool hard = f.ConfigEnabled && f.HasPlayer && !f.PlayerDead && !f.InCutscene
                    && !f.HudUserHidden && f.HudVisible && !f.MenuActive && !f.NoMap
                    && f.MinimapExists && f.BiomeSupported;
                BiomeYearHudMode expected = !hard
                    ? BiomeYearHudMode.Hidden
                    : (f.SmallRootActive ? BiomeYearHudMode.Small
                        : (f.LargeRootActive ? BiomeYearHudMode.Large : BiomeYearHudMode.Hidden));
                Assert.Equal(expected, BiomeYearHudRules.ResolveMode(f));
            }
        }

        private static bool Bit(int mask, int index)
        {
            return ((mask >> index) & 1) != 0;
        }

        // ---------- 消抖（含审察 B3 三条补强） ----------

        [Fact]
        public void Debounce_FirstCommitAlsoRequiresFullHold_NoFirstFrameShow()
        {
            // B3 补强②：首次提交也走驻留确认（治世界加载早期假草原/假黑森林值立刻上屏）。
            var a = BiomeYearHudRules.StepBiomeHold(EmptyHold, "Meadows", 0f, false, BiomeYearHudRules.DefaultHoldSeconds);
            Assert.Equal(BiomeYearHoldDecision.Wait, a.Decision);
            Assert.Null(a.Next.DisplayedKey);
            Assert.Equal("Meadows", a.Next.CandidateKey);
            Assert.Equal(0f, a.Next.CandidateSince);

            var b = BiomeYearHudRules.StepBiomeHold(a.Next, "Meadows", 1.49f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, b.Decision);
            Assert.Null(b.Next.DisplayedKey);

            var c = BiomeYearHudRules.StepBiomeHold(b.Next, "Meadows", 1.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, c.Decision);
            Assert.Equal("Meadows", c.Next.DisplayedKey);
            Assert.Null(c.Next.CandidateKey);
            Assert.Equal(0f, c.Next.CandidateSince);
        }

        [Fact]
        public void Debounce_FakeEarlyBiome_DoesNotGetDisplayed_BeforeTrueBiomeHolds()
        {
            // 世界加载早期假草原只出现 0.5s，随后真黑森林驻留满 1.5s 才上屏。
            var s = BiomeYearHudRules.StepBiomeHold(EmptyHold, "Meadows", 0f, false, 1.5f).Next;
            var switched = BiomeYearHudRules.StepBiomeHold(s, "BlackForest", 0.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, switched.Decision);
            Assert.Null(switched.Next.DisplayedKey);
            Assert.Equal("BlackForest", switched.Next.CandidateKey);
            Assert.Equal(0.5f, switched.Next.CandidateSince);

            var mid = BiomeYearHudRules.StepBiomeHold(switched.Next, "BlackForest", 1.75f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, mid.Decision);
            Assert.Null(mid.Next.DisplayedKey);

            var done = BiomeYearHudRules.StepBiomeHold(mid.Next, "BlackForest", 2.0f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, done.Decision);
            Assert.Equal("BlackForest", done.Next.DisplayedKey);
        }

        [Fact]
        public void Debounce_SwitchNeedsFullHold_AndReturnToDisplayedCancelsPendingCandidate()
        {
            var displayed = new BiomeYearHoldState { DisplayedKey = "Meadows", CandidateKey = null, CandidateSince = 0f };

            // A -> B：开始计时，未满不切。
            var s1 = BiomeYearHudRules.StepBiomeHold(displayed, "BlackForest", 10f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, s1.Decision);
            Assert.Equal("Meadows", s1.Next.DisplayedKey);
            Assert.Equal("BlackForest", s1.Next.CandidateKey);
            Assert.Equal(10f, s1.Next.CandidateSince);

            // 驻留 1.25s 仍 Wait。
            var s2 = BiomeYearHudRules.StepBiomeHold(s1.Next, "BlackForest", 11.25f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, s2.Decision);
            Assert.Equal("Meadows", s2.Next.DisplayedKey);

            // 中途回到 A：Keep 并取消挂起候选。
            var back = BiomeYearHudRules.StepBiomeHold(s2.Next, "Meadows", 11.4f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Keep, back.Decision);
            Assert.Equal("Meadows", back.Next.DisplayedKey);
            Assert.Null(back.Next.CandidateKey);

            // 再次 A -> B：必须重新满 1.5s（不续用旧计时）。
            var s3 = BiomeYearHudRules.StepBiomeHold(back.Next, "BlackForest", 20f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, s3.Decision);
            Assert.Equal(20f, s3.Next.CandidateSince);
            var s4 = BiomeYearHudRules.StepBiomeHold(s3.Next, "BlackForest", 21.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, s4.Decision);
            Assert.Equal("BlackForest", s4.Next.DisplayedKey);
            Assert.Null(s4.Next.CandidateKey);

            // 切到 B 后，B -> A 同样需要满窗（不能立刻切回）。
            var backToA1 = BiomeYearHudRules.StepBiomeHold(s4.Next, "Meadows", 22f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, backToA1.Decision);
            Assert.Equal("BlackForest", backToA1.Next.DisplayedKey);
            var backToA2 = BiomeYearHudRules.StepBiomeHold(backToA1.Next, "Meadows", 23.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, backToA2.Decision);
            Assert.Equal("Meadows", backToA2.Next.DisplayedKey);
        }

        [Fact]
        public void Debounce_ThirdBiomeMidHold_RestartsTimer()
        {
            var displayed = new BiomeYearHoldState { DisplayedKey = "Meadows" };
            var s1 = BiomeYearHudRules.StepBiomeHold(displayed, "BlackForest", 20f, false, 1.5f);
            // 0.5s 后改成第三个候选 Swamp ⇒ 从 20.5 重新计时。
            var s2 = BiomeYearHudRules.StepBiomeHold(s1.Next, "Swamp", 20.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, s2.Decision);
            Assert.Equal("Meadows", s2.Next.DisplayedKey);
            Assert.Equal("Swamp", s2.Next.CandidateKey);
            Assert.Equal(20.5f, s2.Next.CandidateSince);
            // 21.75（0.5 + 1.25）仍 Wait。
            var s3 = BiomeYearHudRules.StepBiomeHold(s2.Next, "Swamp", 21.75f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, s3.Decision);
            // 22.0 = 20.5 + 1.5 ⇒ Commit Swamp。
            var s4 = BiomeYearHudRules.StepBiomeHold(s3.Next, "Swamp", 22.0f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, s4.Decision);
            Assert.Equal("Swamp", s4.Next.DisplayedKey);
        }

        [Fact]
        public void Debounce_UnsupportedCandidate_HidesAndClearsImmediately()
        {
            // B3 补强④：候选变成不受支持生态（含 null）⇒ 立即隐藏 + 清态（不留挂起候选）。
            var displayed = new BiomeYearHoldState
            {
                DisplayedKey = "Meadows",
                CandidateKey = "BlackForest",
                CandidateSince = 5f,
            };
            string[] unsupported = { null, "", "None", "All", "Land", "Bog" };
            foreach (string bad in unsupported)
            {
                var step = BiomeYearHudRules.StepBiomeHold(displayed, bad, 5.5f, false, 1.5f);
                Assert.Equal(BiomeYearHoldDecision.Hide, step.Decision);
                Assert.Null(step.Next.DisplayedKey);
                Assert.Null(step.Next.CandidateKey);
                Assert.Equal(0f, step.Next.CandidateSince);
            }
            // 清态后再给受支持候选 ⇒ 按首次规则重走 1.5s 驻留。
            var cleared = BiomeYearHudRules.StepBiomeHold(displayed, "None", 6f, false, 1.5f).Next;
            var first = BiomeYearHudRules.StepBiomeHold(cleared, "Swamp", 10f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, first.Decision);
            Assert.Null(first.Next.DisplayedKey);
            var done = BiomeYearHudRules.StepBiomeHold(first.Next, "Swamp", 11.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, done.Decision);
            Assert.Equal("Swamp", done.Next.DisplayedKey);
        }

        [Fact]
        public void Debounce_ForceReset_ClearsStateAndRequiresHoldAgain()
        {
            // B3 补强③：显示中 Meadows + 候选 BlackForest 计到一半；forceReset（如传送落地）⇒ 立即清态、重走驻留。
            var state = new BiomeYearHoldState
            {
                DisplayedKey = "Meadows",
                CandidateKey = "BlackForest",
                CandidateSince = 0f,
            };
            var reset = BiomeYearHudRules.StepBiomeHold(state, "BlackForest", 1.0f, true, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, reset.Decision);
            Assert.Null(reset.Next.DisplayedKey);
            Assert.Equal("BlackForest", reset.Next.CandidateKey);
            Assert.Equal(1.0f, reset.Next.CandidateSince);

            var stillWait = BiomeYearHudRules.StepBiomeHold(reset.Next, "BlackForest", 2.0f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, stillWait.Decision);
            Assert.Null(stillWait.Next.DisplayedKey);

            var commit = BiomeYearHudRules.StepBiomeHold(stillWait.Next, "BlackForest", 2.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, commit.Decision);
            Assert.Equal("BlackForest", commit.Next.DisplayedKey);
        }

        [Fact]
        public void Debounce_ForceReset_WithSameBiome_DoesNotImmediatelyShow()
        {
            // 玩家实例变（死亡重生）后哪怕新生态仍是 Meadows：清态 ⇒ 重新走 1.5s 驻留（防死前旧区残留）。
            var state = new BiomeYearHoldState { DisplayedKey = "Meadows", CandidateKey = null, CandidateSince = 0f };
            var reset = BiomeYearHudRules.StepBiomeHold(state, "Meadows", 100f, true, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Wait, reset.Decision);
            Assert.Null(reset.Next.DisplayedKey);
            var commit = BiomeYearHudRules.StepBiomeHold(reset.Next, "Meadows", 101.5f, false, 1.5f);
            Assert.Equal(BiomeYearHoldDecision.Commit, commit.Decision);
            Assert.Equal("Meadows", commit.Next.DisplayedKey);
        }

        [Fact]
        public void ForceReset_ThreeTriggers_Thresholds()
        {
            Assert.True(BiomeYearHudRules.ShouldForceReset(true, false, 0f));     // 玩家实例变（含死亡重生）
            Assert.True(BiomeYearHudRules.ShouldForceReset(false, true, 0f));     // 传送落地
            Assert.False(BiomeYearHudRules.ShouldForceReset(false, false, 25f));  // 恰好 25m 不触发（严格 > 25）
            Assert.True(BiomeYearHudRules.ShouldForceReset(false, false, 25.01f)); // 单拍位移 > 25m
            Assert.False(BiomeYearHudRules.ShouldForceReset(false, false, 24.99f));
            Assert.False(BiomeYearHudRules.ShouldForceReset(false, false, float.NaN));
            Assert.False(BiomeYearHudRules.ShouldForceReset(false, false, float.PositiveInfinity));
            Assert.Equal(25f, BiomeYearHudRules.ForceResetDistanceMeters);
        }

        [Fact]
        public void Debounce_HoldZeroOrNegative_DegeneratesToImmediate()
        {
            var a = BiomeYearHudRules.StepBiomeHold(EmptyHold, "Meadows", 3f, false, 0f);
            Assert.Equal(BiomeYearHoldDecision.Commit, a.Decision);
            Assert.Equal("Meadows", a.Next.DisplayedKey);

            var b = BiomeYearHudRules.StepBiomeHold(a.Next, "BlackForest", 3f, false, 0f);
            Assert.Equal(BiomeYearHoldDecision.Commit, b.Decision);
            Assert.Equal("BlackForest", b.Next.DisplayedKey);

            var c = BiomeYearHudRules.StepBiomeHold(b.Next, "Swamp", 4f, false, -1f);
            Assert.Equal(BiomeYearHoldDecision.Commit, c.Decision);
            Assert.Equal("Swamp", c.Next.DisplayedKey);
        }

        // ---------- 常量与文案 ----------

        [Fact]
        public void Constants_AreLocked()
        {
            Assert.Equal(0.90f, BiomeYearHudRules.CommonUpperPercentile);
            Assert.True(BiomeYearHudRules.CommonUpperPercentile > 0f && BiomeYearHudRules.CommonUpperPercentile < 1f);
            Assert.Equal(1.5f, BiomeYearHudRules.DefaultHoldSeconds);
            Assert.Equal(25f, BiomeYearHudRules.ForceResetDistanceMeters);
            Assert.Equal(0.2f, BiomeYearHudRules.TickSeconds);
            Assert.Equal(13, BiomeYearHudRules.SmallFontSize);
            Assert.Equal(10, BiomeYearHudRules.LargeFontSize);
            Assert.True(BiomeYearHudRules.LargeFontSize < BiomeYearHudRules.SmallFontSize,
                "大地图字号必须小于常驻字号（尘硬要求「大地图里面字不能太大」）");
            Assert.True(BiomeYearHudRules.SmallFontSize > 0 && BiomeYearHudRules.LargeFontSize > 0);
            Assert.True(BiomeYearHudRules.DefaultEnabled);
        }

        [Fact]
        public void FormatLine_ExactChineseString_NoBiomeName_NoElite_NoCommonWording()
        {
            Assert.Equal("当前地区年份 10 - 400 年（九成 ≤294 年）", BiomeYearHudRules.FormatLine(10, 400, 294));
            Assert.Equal("当前地区年份 400 - 1200 年（九成 ≤983 年）", BiomeYearHudRules.FormatLine(400, 1200, 983));
            Assert.Equal("当前地区年份 300000 - 450000 年（九成 ≤409350 年）", BiomeYearHudRules.FormatLine(300000, 450000, 409350));
            Assert.Equal("当前地区年份 {0} - {1} 年（九成 ≤{2} 年）", BiomeYearHudRules.LineFormat);

            // 端到端：生态默认区间 → CommonUpper（P90）→ FormatLine。
            int min, max, emin, emax;
            Assert.True(MonsterScalingRules.TryGetDefaultBiomeRange("Meadows", out min, out max, out emin, out emax));
            int common = BiomeYearHudRules.CommonUpper(min, max, MonsterScalingRules.DefaultYearSkew);
            Assert.Equal(294, common);
            Assert.Equal("当前地区年份 10 - 400 年（九成 ≤294 年）", BiomeYearHudRules.FormatLine(min, max, common));

            // 尘拍板：不加地区名、不显精英、用「九成」不用「常见」。
            string line = BiomeYearHudRules.FormatLine(10, 400, 294);
            string[] forbiddenBiomeNames = { "青青草原", "黑森林", "沼泽", "高山", "平原", "迷雾之地", "灰烬之地", "极北之地", "海洋" };
            foreach (string name in forbiddenBiomeNames) Assert.DoesNotContain(name, line);
            Assert.DoesNotContain("精英", line);
            Assert.DoesNotContain("常见", line);
            Assert.Contains("九成 ≤", line);
        }

        // ---------- 源码锁 ----------

        [Fact]
        public void SourceLock_BiomeYearHudRules_NoCatch_NoUnity_NoForbiddenWhitelistLiterals()
        {
            string path = Path.Combine(RepoRoot(), "src", "Core", "BiomeYearHudRules.cs");
            Assert.True(File.Exists(path), "BiomeYearHudRules.cs 缺失");
            string raw = File.ReadAllText(path);
            string code = SourceLockKit.StripComments(raw);

            // 审察 B5：新文件不在 catch 基线里 ⇒ 上限 {empty:0, silent:0}。纯规则层零 catch。
            Assert.DoesNotContain("catch", code);

            // 纯规则零 Unity 依赖（可离线直测）。
            Assert.DoesNotContain("UnityEngine", code);
            Assert.DoesNotContain("MonoBehaviour", code);

            // 审察 B5 全仓白名单锁的禁触字面量（本文件不得出现；含联机面标识符）。
            string[] forbidden =
            {
                "MathF.Pow", "Math.Pow", "MathF.Log10(",
                "dd_quality", ".QualityMult = ",
                "GetStatExcludingSourcePrefix", "bypassThrottle: true",
                "SkillChannelCurveRules.Evaluate(",
                "SkillHealZoneRules", "HealZoneParams", "SpawnHealZone", "TryResolveZone", "BuildZonePlan",
                "SetLevel", "m_level", "m_isEvent",
                "InBlockedGroup(", "LintLibrary(",
                "PurgeYearForDebugDummy(", "dd_summon_kind",
                "BiomeKey(biome)", "new KeyValuePair<Heightmap.Biome, string>(",
                "ZRoutedRpc", "ZDO", "GetZDO", "RPC_",
            };
            foreach (string token in forbidden)
                Assert.DoesNotContain(token, code);

            // 审察 B2：如实性说明必须留在文件头（地区级近似＋两条分歧），禁写错前提。
            Assert.Contains("地区级近似", raw);
            Assert.Contains("BiomeLock", raw);
            Assert.Contains("52 条", raw);
            Assert.Contains("Heightmap.FindBiome", raw);
            Assert.DoesNotContain("单一入口", raw);
            // 审察核实：Ctrl+F3 隐藏 HUD 靠 Hud.instance.IsVisible() 唯一手段（activeInHierarchy 抓不住）。
            Assert.Contains("IsVisible()", raw);
            Assert.Contains("唯一手段", raw);
        }

        [Fact]
        public void SourceLock_MonsterScalingRules_NewMethods_NoCatch_NoVanillaStarLevel()
        {
            string path = Path.Combine(RepoRoot(), "src", "Core", "MonsterScalingRules.cs");
            string code = SourceLockKit.StripComments(File.ReadAllText(path));
            string norm = SourceLockKit.ExtractMethodBody(code, "public static float NormalizeSkew(");
            string quant = SourceLockKit.ExtractMethodBody(code, "public static int YearQuantile(");
            foreach (string body in new[] { norm, quant })
            {
                Assert.DoesNotContain("catch", body);
                Assert.DoesNotContain("SetLevel", body);
                Assert.DoesNotContain("m_level", body);
                Assert.DoesNotContain("m_isEvent", body);
                Assert.DoesNotContain("MathF.Log10(", body);
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
