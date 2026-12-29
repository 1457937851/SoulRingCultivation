using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// T4-a（需求 truebody-v1 §B1/E1/E1-b/E2/E5/E9/E10）：真身时长 300s + 机制 CD 缩放 + 虚弱公式
    /// 三处联动的纯数学真值表与形状锁。
    /// <list type="bullet">
    /// <item><b>机制 CD</b>：clamp(本次时长 × 0.10, 6, 30)；25→6（零回归）/ 60→6 / 120→12 / 300→30。</item>
    /// <item><b>E1-b 反向锁</b>：毒云 28 / S08 横扫 3 / 陨石 300 **不参与缩放**。</item>
    /// <item><b>E5 快照</b>：机制记账点与 HUD 环分母读同一个 <c>TrueBodyInput.DurationSeconds</c>，禁每拍现读 cfg。</item>
    /// <item><b>E9</b>：兜底剪影寿命跟随本次真身窗口（旧硬编码 25s）。</item>
    /// <item><b>E10</b>：<c>WeaknessControl</c> 的 elapsed 分母必须是实际施加的虚弱窗长，不是剖面常量。</item>
    /// </list>
    /// </summary>
    public sealed class TrueBodyT4DurationRulesTests
    {
        // ============================================================================================
        // ① 机制 CD 缩放真值表
        // ============================================================================================

        [Theory]
        [InlineData(25f, 6f)]      // 改前旧默认：25×0.10 = 2.5 被下限抬到 6 ⇒ **与 T4-a 之前逐位一致**
        [InlineData(60f, 6f)]      // 6.0 恰在下限
        [InlineData(120f, 12f)]
        [InlineData(300f, 30f)]    // 新默认：300×0.10 = 30 恰在上限
        [InlineData(600f, 30f)]    // 超过上限钳住
        [InlineData(0f, 6f)]       // 下限帧（BalanceClampRules 实际不会放 0 进来，但 Core 必须自洽）
        [InlineData(1f, 6f)]
        [InlineData(59.9f, 6f)]
        [InlineData(299.9f, 29.99f)]
        public void ScaledMechanicCd_IsClampOfTenPercent(float duration, float expected)
        {
            Assert.Equal(expected, BossMechanicRules.ResolveScaledMechanicCdSeconds(duration), 3);
        }

        [Fact]
        public void ScaledMechanicCd_NonFiniteFallsBackToTheFloor()
        {
            // NaN 一旦流进 Time.time + cd 会让「冷却中」判定恒假/恒真 ⇒ 宁可按最短 CD 算（对玩家最无害）
            Assert.Equal(BossMechanicRules.MechanicCdSeconds, BossMechanicRules.ResolveScaledMechanicCdSeconds(float.NaN), 3);
            Assert.Equal(BossMechanicRules.MechanicCdSeconds, BossMechanicRules.ResolveScaledMechanicCdSeconds(float.PositiveInfinity), 3);
            Assert.Equal(BossMechanicRules.MechanicCdSeconds, BossMechanicRules.ResolveScaledMechanicCdSeconds(float.NegativeInfinity), 3);
            // 缩放下限就是基准常量本身（单一真源，禁另写一份 6f）
            Assert.Equal(BossMechanicRules.MechanicCdSeconds, BossMechanicRules.ResolveScaledMechanicCdSeconds(-999f), 3);
            Assert.Equal(0.10f, BossMechanicRules.MechanicCdScaleRatio, 4);
            Assert.Equal(30f, BossMechanicRules.MaxScaledMechanicCdSeconds, 3);
        }

        // ============================================================================================
        // ② E1-b 反向锁：特殊机制 CD 不参与缩放
        // ============================================================================================

        [Fact]
        public void SpecialMechanics_NeverScaleWithTrueBodyDuration()
        {
            float[] durations = { 1f, 25f, 60f, 120f, 300f, 600f, 3600f };
            foreach (float duration in durations)
            {
                // S03 毒云：按键覆盖表 28s（VanillaAoeCloudRules.MechanicCdSeconds）
                Assert.Equal(VanillaAoeCloudRules.MechanicCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", VanillaAoeCloudRules.MechanicKey, duration), 3);
                // S08 右键双横扫：按键覆盖表 3s（FrozenKingSkillRules.SweepMechanicCdSeconds）
                Assert.Equal(FrozenKingSkillRules.SweepMechanicCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S08", FrozenKingSkillRules.SweepMechanicKey, duration), 3);
                // S07 陨石天降：kind 分支 300s（MeteorDescentRules.MeteorDescentCdSeconds）
                Assert.Equal(MeteorDescentRules.MeteorDescentCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.MeteorDescent, duration), 3);
                Assert.Equal(MeteorDescentRules.MeteorDescentCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "S07_meteor", duration), 3);
            }
            // 对照：同一入参下默认档确实在缩（否则上面那组断言可能只是「什么都没动」）
            Assert.Equal(30f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Volley, 300f), 3);
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSeconds(BossMechanicKind.Volley, 25f), 3);
        }

        [Fact]
        public void UnknownKeyFallback_AlsoScales()
        {
            // 未知键 = 默认机制档，必须与已知默认档同口径缩放（不然「错键」会比「对键」更省 CD）
            Assert.Equal(6f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "不存在的键", 25f), 3);
            Assert.Equal(30f, BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "不存在的键", 300f), 3);
            Assert.Equal(30f, BossMechanicRules.ResolveMechanicCdSecondsForKey(null, null, 300f), 3);
        }

        // ============================================================================================
        // ③ E5：记账点与 HUD 环分母同一个值的形状锁
        // ============================================================================================

        [Fact]
        public void SourceLock_DurationSnapshotIsTheOnlySourceForMechanicCd()
        {
            string input = StripComments(ReadSource("src", "TrueBodyInput.cs"));
            string hud = StripComments(ReadSource("src", "DouluoHud.cs"));
            string skillSystem = StripComments(ReadSource("src", "SkillSystem.cs"));

            // 快照字段 + 只读 getter + 开身时写入（Begin 三参），Reset 清点
            Assert.Contains("private static float s_durationSeconds = 0f;", input);
            Assert.Contains("public static float DurationSeconds => s_durationSeconds;", input);
            Assert.Contains("public static void Begin(string soulId, float activeUntil, float durationSeconds)", input);
            Assert.Contains("s_durationSeconds = durationSeconds;", input);
            Assert.Contains("s_durationSeconds = 0f;", input);

            // 记账点与 HUD 都走同一个快照值（同一 Core 入口 + 同一快照），不读 cfg
            Assert.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.MechanicKey, DurationSeconds)", input);
            Assert.Contains("BossMechanicRules.ResolveMechanicCdSecondsForKey(soul.SoulId, binding.Value.MechanicKey, TrueBodyInput.DurationSeconds)", hud);
            Assert.DoesNotContain("CfgTrueBodySeconds", input);
            Assert.DoesNotContain("CfgTrueBodySeconds", hud);

            // 宿主开身处必须把本次解析出来的 durationSeconds 传进快照（否则快照恒 0 ⇒ CD 恒 6s）
            Assert.Contains("TrueBodyInput.Begin(soul.SoulId, soul.TrueBodyUntil, durationSeconds);", skillSystem);
        }

        [Fact]
        public void SourceLock_WeaknessSnapshotSurvivesInputReset()
        {
            string input = StripComments(ReadSource("src", "TrueBodyInput.cs"));
            string skillSystem = StripComments(ReadSource("src", "SkillSystem.cs"));

            // EndTrueBody 开头就是 TrueBodyInput.Reset() ⇒ 虚弱公式的时长必须由 BeginSnapshot 自己拍一份
            Assert.Contains("public static void BeginSnapshot(string soulId, float durationSeconds)", input);
            Assert.Contains("TrueBodyWeakness.BeginSnapshot(soul.SoulId, durationSeconds);", skillSystem);
            Assert.Contains("TrueBodyWeaknessRules.WeaknessFor(def.WeaknessProfile, def.Profile, def.Category, snapshotDuration)", input);
            // 实际施加的窗长必须落成 WeaknessControl 的唯一分母
            Assert.Contains("public static float WeaknessDurationSeconds => s_weaknessDurationSeconds;", input);
            Assert.Contains("s_weaknessDurationSeconds = spec.Value.DurationSeconds;", input);
        }

        // ============================================================================================
        // ④ E9：兜底剪影寿命跟随本次真身窗口
        // ============================================================================================

        [Fact]
        public void SourceLock_SpiritSilhouetteLifetimeFollowsTheTrueBodyWindow()
        {
            string skillSystem = StripComments(ReadSource("src", "SkillSystem.cs"));
            Assert.DoesNotContain("Destroy(go, 25f)", skillSystem);
            Assert.Contains("float spiritLifeSeconds = Mathf.Max(1f, soul.TrueBodyUntil - Time.time);", skillSystem);
            Assert.Contains("UnityEngine.Object.Destroy(go, spiritLifeSeconds);", skillSystem);
        }

        // ============================================================================================
        // ⑤ E10：WeaknessControl 分母防回归（源码锁）+ 旧剖面时长常量已删除
        // ============================================================================================

        [Fact]
        public void SourceLock_WeaknessControlUsesTheAppliedWindowNotAProfileConstant()
        {
            string control = StripComments(ReadSource("src", "WeaknessControl.cs"));
            Assert.Contains("TrueBodyWeakness.WeaknessDurationSeconds - TrueBodyWeakness.RemainingSeconds", control);
            // 旧的 `VenomDurationSeconds(6) - RemainingSeconds` 一旦回来，19s 窗会算出 -13 ⇒ 整段持续锁输入。
            // 用不带前缀的 `VenomDuration` 一次覆盖「裸常量名」与「TrueBodyWeaknessRules.VenomDuration*」两种写法
            // （原先两条断言里 `VenomDurationSeconds` 已被 `TrueBodyWeaknessRules.VenomDuration` 完全涵盖，合并成一条）。
            Assert.DoesNotContain("VenomDuration", control);
        }

        [Fact]
        public void SourceLock_ProfileDurationConstantsAreGone()
        {
            // 旧「每剖面一个秒数」常量已删除：名字就叫 DurationSeconds，留着一定会有人再当窗长读（E10 的病根）
            string rules = StripComments(ReadSource("src", "Core", "TrueBodyWeaknessRules.cs"));
            Assert.DoesNotContain("AgileDurationSeconds", rules);
            Assert.DoesNotContain("TankDurationSeconds", rules);
            Assert.DoesNotContain("FlightDurationSeconds", rules);
            Assert.DoesNotContain("VenomDurationSeconds", rules);
            Assert.DoesNotContain("CasterDurationSeconds", rules);
            Assert.DoesNotContain("SpecialMoveLockSeconds", rules);
            Assert.DoesNotContain("SpecialWaterStaminaSeconds", rules);
            Assert.DoesNotContain("UniversalLightDurationSeconds", rules);
            // 唯一公式在
            Assert.Contains("public static float WeaknessDurationSecondsFor(float trueBodyDurationSeconds)", rules);
            Assert.Equal(10f, TrueBodyWeaknessRules.WeaknessBaseSeconds, 3);
            Assert.Equal(3f, TrueBodyWeaknessRules.WeaknessDurationPct, 3);
        }

        // ============================================================================================

        /// <summary>去掉 // 行注释（含 ///）：本类只锁**代码形状**，注释里提到旧常量是允许的（反而是有意保留的史训）。</summary>
        private static string StripComments(string text)
        {
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int idx = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (idx >= 0) lines[i] = lines[i].Substring(0, idx);
            }
            return string.Join("\n", lines);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
