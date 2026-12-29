using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// F5（2026-12-17）「体力 NaN 永久粘住」健壮性缺陷护栏锁：
    /// ① 三处有限性收口（StatusLedger.Apply / RPC_ApplyAllyBuff / PassiveRuntime+CombatPipeline 乘率）；
    /// ② NaN 复位兜底（仅 IsNaN 才复位、正常值绝不碰）；
    /// ③ 正常有限值逐位不变、同族 Hp/Spirit 乘率覆盖。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class NanGuardTests
    {
        // ============================================================================================
        // 一、纯规则护栏（有限性）
        // ============================================================================================

        [Fact]
        public void StatusLedger_RejectsNonFiniteValues_AndKeepsEntriesIntact()
        {
            Action<string> originalSink = StatusLedger.WarningSink;
            var warnings = new List<string>();
            StatusLedger.WarningSink = m => warnings.Add(m);
            try
            {
                var ledger = new StatusLedger();
                // 正常值照收（行为不变）
                var normal = ledger.Apply(new StatusRequest
                {
                    SourceKey = "skill:ok",
                    Stat = StatusStat.StaminaRegen,
                    Value = 15f,
                    Duration = 10f
                }, 1f);
                Assert.NotNull(normal);
                Assert.Equal(15f, normal.Value);
                Assert.Equal(15f, ledger.GetStat(StatusStat.StaminaRegen, 1f));

                // NaN / +Inf / -Inf 全部拒收，不入账本、不污染求和
                foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                {
                    var rejected = ledger.Apply(new StatusRequest
                    {
                        SourceKey = "skill:bad:" + bad,
                        Stat = StatusStat.StaminaRegen,
                        Value = bad,
                        Duration = 10f
                    }, 1f);
                    Assert.Null(rejected);
                }
                Assert.Equal(15f, ledger.GetStat(StatusStat.StaminaRegen, 1f));
                Assert.False(float.IsNaN(ledger.GetStat(StatusStat.StaminaRegen, 1f)));

                // 同源已有条目：非有限刷新不得覆盖原值
                ledger.Apply(new StatusRequest
                {
                    SourceKey = "skill:ok",
                    Stat = StatusStat.StaminaRegen,
                    Value = float.NaN,
                    Duration = 10f
                }, 1f);
                Assert.Equal(15f, ledger.GetStat(StatusStat.StaminaRegen, 1f));

                // 一次 warning（本账本实例只告警一次）
                Assert.Single(warnings);
                Assert.Contains("StatusLedger", warnings[0]);
                Assert.Contains("NaN", warnings[0]);
            }
            finally
            {
                StatusLedger.WarningSink = originalSink;
            }
        }

        [Fact]
        public void StatusLedger_ShieldWithNaN_IsRejectedToo()
        {
            var ledger = new StatusLedger();
            var r = ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:shieldbad",
                Stat = StatusStat.ShieldHP,
                Value = float.NaN,
                Duration = 10f
            }, 1f);
            Assert.Null(r);
            Assert.Equal(0f, ledger.GetStat(StatusStat.ShieldHP, 1f));
        }

        [Fact]
        public void FiniteGuardRules_OnlySanitizesNonFinite_NormalValuesBitIdentical()
        {
            Assert.True(FiniteGuardRules.IsFinite(0f));
            Assert.True(FiniteGuardRules.IsFinite(-12.5f));
            Assert.False(FiniteGuardRules.IsFinite(float.NaN));
            Assert.False(FiniteGuardRules.IsFinite(float.PositiveInfinity));
            Assert.False(FiniteGuardRules.IsFinite(float.NegativeInfinity));

            // 正常有限值逐位原样
            Assert.Equal(BitOf(15.25f), BitOf(FiniteGuardRules.FiniteOrZero(15.25f)));
            Assert.Equal(BitOf(-0.0001f), BitOf(FiniteGuardRules.FiniteOrZero(-0.0001f)));
            Assert.Equal(BitOf(15.25f), BitOf(FiniteGuardRules.FiniteOr(15.25f, 99f)));
            // 非有限收敛
            Assert.Equal(0f, FiniteGuardRules.FiniteOrZero(float.NaN));
            Assert.Equal(0f, FiniteGuardRules.FiniteOrZero(float.PositiveInfinity));
            Assert.Equal(0f, FiniteGuardRules.FiniteOrZero(float.NegativeInfinity));
            Assert.Equal(99f, FiniteGuardRules.FiniteOr(float.NaN, 99f));
            Assert.Equal(99f, FiniteGuardRules.FiniteOr(float.NegativeInfinity, 99f));
        }

        [Fact]
        public void RegenMultipliers_NonFiniteFallsBackToOne_NormalValuesBitIdentical()
        {
            float[] bad = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float b in bad)
            {
                Assert.Equal(1f, CombatPipeline.ComputeStaminaRegenMultiplier(b, 30f));
                Assert.Equal(1f, CombatPipeline.ComputeStaminaRegenMultiplier(1f, b));
                Assert.Equal(1f, CombatPipeline.ComputeHpRegenMultiplier(b, 30f));
                Assert.Equal(1f, CombatPipeline.ComputeHpRegenMultiplier(1f, b));
                Assert.Equal(1f, CombatPipeline.ComputeSpiritRegenMultiplier(b, 30f));
                Assert.Equal(1f, CombatPipeline.ComputeSpiritRegenMultiplier(1f, b));
            }

            // 正常值逐位等于旧公式（Math.Max(0.1, base + pct / 100)）
            foreach (float baseMult in new[] { 0.5f, 1f, 1.5f, 2.25f, 0f })
            {
                foreach (float pct in new[] { -1000f, -90f, -50f, 0f, 15f, 35f, 130f })
                {
                    float expected = Math.Max(0.1f, baseMult + pct / 100f);
                    Assert.Equal(BitOf(expected), BitOf(CombatPipeline.ComputeStaminaRegenMultiplier(baseMult, pct)));
                    Assert.Equal(BitOf(expected), BitOf(CombatPipeline.ComputeHpRegenMultiplier(baseMult, pct)));
                    Assert.Equal(BitOf(expected), BitOf(CombatPipeline.ComputeSpiritRegenMultiplier(baseMult, pct)));
                }
            }

            // 溢出产生 ±Inf 也收敛为 1
            Assert.Equal(1f, CombatPipeline.ComputeStaminaRegenMultiplier(float.MaxValue, float.MaxValue));
        }

        [Fact]
        public void NanStatResetRules_OnlyNaNIsReset_FiniteValuesUntouchedBitIdentical()
        {
            // 只有 NaN 才算待复位；0 / 负 / ±Inf 均不碰
            Assert.True(NanStatResetRules.NeedsReset(float.NaN));
            Assert.False(NanStatResetRules.NeedsReset(0f));
            Assert.False(NanStatResetRules.NeedsReset(-3f));
            Assert.False(NanStatResetRules.NeedsReset(float.PositiveInfinity));
            Assert.False(NanStatResetRules.NeedsReset(float.NegativeInfinity));

            foreach (float v in new[] { 0f, -3f, 50f, float.PositiveInfinity, float.NegativeInfinity })
            {
                Assert.Equal(BitOf(v), BitOf(NanStatResetRules.ResetStaminaIfNaN(v, 50f)));
                Assert.Equal(BitOf(v), BitOf(NanStatResetRules.ResetHealthIfNaN(v, 100f)));
                Assert.Equal(BitOf(v), BitOf(NanStatResetRules.ResetMaxStaminaIfNaN(v)));
                Assert.Equal(BitOf(v), BitOf(NanStatResetRules.ResetMaxHealthIfNaN(v)));
            }

            // NaN 复位
            Assert.Equal(57.68f, NanStatResetRules.ResetStaminaIfNaN(float.NaN, 57.68f));
            Assert.Equal(25f, NanStatResetRules.ResetStaminaIfNaN(float.NaN, float.NaN));
            Assert.Equal(25f, NanStatResetRules.ResetStaminaIfNaN(float.NaN, 0f));
            Assert.Equal(101.8f, NanStatResetRules.ResetHealthIfNaN(float.NaN, 101.8f));
            Assert.Equal(25f, NanStatResetRules.ResetHealthIfNaN(float.NaN, float.NaN));
            Assert.Equal(25f, NanStatResetRules.ResetMaxStaminaIfNaN(float.NaN));
            Assert.Equal(25f, NanStatResetRules.ResetMaxHealthIfNaN(float.NaN));
        }

        // ============================================================================================
        // 二、源码锁：三处有限性收口均存在，同族 Hp/Spirit 乘率一并覆盖
        // ============================================================================================

        [Fact]
        public void SourceLock_ThreeGuardSites_Exist()
        {
            string ledger = ReadSource("src", "Core", "StatusLedger.cs");
            string applyBody = SourceLockKit.ExtractMethodBody(ledger, "public StatusEntry Apply(StatusRequest request, float now)");
            Assert.Contains("FiniteGuardRules.IsFinite(request.Value)", applyBody);
            Assert.Contains("WarnNonFiniteOnce(request);", applyBody);
            Assert.Contains("return null;", applyBody);
            // 拒收必须先于 Shield/普通条目落地
            Assert.True(applyBody.IndexOf("FiniteGuardRules.IsFinite(request.Value)", StringComparison.Ordinal)
                < applyBody.IndexOf("ApplyShield(request", StringComparison.Ordinal));
            Assert.True(applyBody.IndexOf("FiniteGuardRules.IsFinite(request.Value)", StringComparison.Ordinal)
                < applyBody.IndexOf("_entries.Add(created)", StringComparison.Ordinal));

            string coop = ReadSource("src", "CoopSyncManager.cs");
            string rpcBody = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_ApplyAllyBuff(");
            Assert.Contains("FiniteGuardRules.IsFinite(value)", rpcBody);
            int guardAt = rpcBody.IndexOf("FiniteGuardRules.IsFinite(value)", StringComparison.Ordinal);
            int shieldAt = rpcBody.IndexOf("DdBuffs.ApplyShield(", StringComparison.Ordinal);
            int ledgerApplyAt = rpcBody.IndexOf("soul.Ledger.Apply(", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && shieldAt > guardAt && ledgerApplyAt > guardAt, "非有限拒收必须早于任何账本/护盾落地");

            string passive = ReadSource("src", "PassiveRuntime.cs");
            string maxStaminaBody = SourceLockKit.ExtractMethodBody(passive, "static void Prefix(Player __instance, ref float stamina)", passive.IndexOf("class PatchPassiveMaxStamina", StringComparison.Ordinal));
            Assert.Contains("FiniteGuardRules.FiniteOrZero(DdBuffs.Get(soul, StatusStat.StaminaMax))", maxStaminaBody);

            string syncBody = SourceLockKit.ExtractMethodBody(passive, "private static void SyncDynamicPlayerAdapters(");
            Assert.Contains("FiniteGuardRules.FiniteOrZero(DdBuffs.Get(soul, StatusStat.StaminaMax))", syncBody);
            Assert.Contains("FiniteGuardRules.FiniteOrZero(staminaBonus - lastAppliedStaminaBonus)", syncBody);

            string staminaRegenBody = SourceLockKit.ExtractMethodBody(passive, "static void Postfix(SEMan __instance, ref float staminaMultiplier)");
            Assert.Contains("FiniteGuardRules.IsFinite(regenPct)", staminaRegenBody);
            Assert.Contains("ComputeStaminaRegenMultiplier", staminaRegenBody);

            string hpRegenBody = SourceLockKit.ExtractMethodBody(passive, "static void Postfix(SEMan __instance, ref float regenMultiplier)");
            Assert.Contains("FiniteGuardRules.IsFinite(regenPct)", hpRegenBody);
            Assert.Contains("ComputeHpRegenMultiplier", hpRegenBody);
        }

        [Fact]
        public void SourceLock_CombatPipeline_FamilyRegenMultipliers_UseSanitizer()
        {
            string src = ReadSource("src", "Core", "CombatPipeline.cs");
            string stamina = SourceLockKit.ExtractMethodBody(src, "public static float ComputeStaminaRegenMultiplier(");
            string hp = SourceLockKit.ExtractMethodBody(src, "public static float ComputeHpRegenMultiplier(");
            string spirit = SourceLockKit.ExtractMethodBody(src, "public static float ComputeSpiritRegenMultiplier(");
            Assert.Contains("FiniteGuardRules.SanitizeRegenMultiplier", stamina);
            Assert.Contains("FiniteGuardRules.SanitizeRegenMultiplier", hp);
            Assert.Contains("FiniteGuardRules.SanitizeRegenMultiplier", spirit);
        }

        // ============================================================================================
        // 三、源码锁：NaN 复位兜底（仅 IsNaN 才复位、正常不碰、零新增 catch）
        // ============================================================================================

        [Fact]
        public void SourceLock_ResetFallback_OnlyResetsNaN_AndIsWired()
        {
            string reset = ReadSource("src", "PlayerStatNanReset.cs");
            // 零 catch（Gate b 双棘轮：剔注释后查）
            Assert.DoesNotContain("catch", SourceLockKit.StripComments(reset));
            // 复位判据只走 NeedsReset（单源 float.IsNaN），不在宿主各写一份
            Assert.Contains("NanStatResetRules.NeedsReset(", reset);
            Assert.DoesNotContain("float.IsInfinity", reset);
            Assert.DoesNotContain("float.IsNaN", reset);
            // 每个复位写点都在 NeedsReset 分支内
            string body = SourceLockKit.ExtractMethodBody(reset, "public static bool ResetIfNaN(Player player)");
            Assert.True(body.IndexOf("if (NanStatResetRules.NeedsReset(maxHealth))", StringComparison.Ordinal)
                < body.IndexOf("player.SetMaxHealth(", StringComparison.Ordinal));
            Assert.True(body.IndexOf("if (NanStatResetRules.NeedsReset(health))", StringComparison.Ordinal)
                < body.IndexOf("player.SetHealth(", StringComparison.Ordinal));
            Assert.True(body.IndexOf("if (NanStatResetRules.NeedsReset(maxStamina))", StringComparison.Ordinal)
                < body.IndexOf("player.SetMaxStamina(", StringComparison.Ordinal));
            Assert.True(body.IndexOf("if (NanStatResetRules.NeedsReset(stamina))", StringComparison.Ordinal)
                < body.IndexOf("s_staminaField.SetValue(", StringComparison.Ordinal));
            // Harmony Load Postfix
            Assert.Contains("[HarmonyPatch(typeof(Player), \"Load\")]", reset);
            Assert.Contains("PlayerStatNanResetRuntime.ResetIfNaN(__instance);", reset);

            string rules = ReadSource("src", "Core", "NanStatResetRules.cs");
            // NeedsReset 本体只认 float.IsNaN
            string needs = SourceLockKit.ExtractMethodBody(rules, "public static bool NeedsReset(float value)");
            Assert.Contains("float.IsNaN(value)", needs);
            Assert.DoesNotContain("IsInfinity", needs);

            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("PlayerStatNanResetRuntime.Tick(player, Time.time);", plugin);
            Assert.Contains("StatusLedger.WarningSink", plugin);
        }

        // --------------------------------------------------------------------------------------------
        // 辅助
        // --------------------------------------------------------------------------------------------

        private static int BitOf(float v)
        {
            return BitConverter.ToInt32(BitConverter.GetBytes(v), 0);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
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
