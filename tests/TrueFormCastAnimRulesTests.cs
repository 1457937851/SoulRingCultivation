using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m15 片 1：真身施法动作映射表（<see cref="TrueFormCastAnimRules"/>）的纯契约锁。
    ///
    /// <para>
    /// 锁面：① 命中/未登记/登记空行三种语义；② 候选序稳定（= 表写序，运行时按序试）；③ 锁窗秒数结算
    /// （读数可用 / 读数坏 → 回落 / 上限 1.5s 兜底）；④ **交叉锁**：表里每个键必须真实存在于
    /// <see cref="TrueBodyInputRules"/> 的绑定面（防「写了没人调」）；⑤ **实证锁**：表里每个 trigger 名必须
    /// 落在该 Boss 的端内实测名单里（防凭推导名乱填，见 boss-trueanim-trigger-inventory.md）；
    /// ⑥ 格式锁（三段、无重复键、只覆盖 8 Boss）。
    /// </para>
    ///
    /// <para>
    /// 每条断言都是「谓词 + 变异真红」：判据写成可直接复跑的函数，正本与变异本共用同一判据。
    /// </para>
    /// </summary>
    public sealed class TrueFormCastAnimRulesTests
    {
        // ============================================================================================
        // 端内实测名单（boss-trueanim-trigger-inventory.md §一 + §二，2026-12-03 dd_trueanim 实测原文）
        // 口径 = 克隆体 Animator 上**真实存在**的 Trigger 参数名（含被攻击白名单排除的 taunt），
        // 不含「原版有但 mod 克隆体没有」的推导名（如 S06 attack_slash0 / S08 icebreath）。
        // ============================================================================================
        private static readonly Dictionary<string, string[]> MeasuredPools = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // S01 Eikthyr：attack=4 [attack1,attack2,attack_stomp,attack_flegs]
            { "S01", new[] { "attack1", "attack2", "attack_stomp", "attack_flegs" } },
            // S02 gd_king：attack=6 [spawn,scream,shoot,stomp0,stomp1,punch]
            { "S02", new[] { "spawn", "scream", "shoot", "stomp0", "stomp1", "punch" } },
            // S03 Bonemass：attack=4 [aoe,punch0,punch1,spawn]
            { "S03", new[] { "aoe", "punch0", "punch1", "spawn" } },
            // S04 Dragon：attack=5 [attack_bite,attack_claw_left,attack_claw_right,attack_iceball,attack_breath]
            // + attack_taunt（真实存在，咆哮轴已占用）
            { "S04", new[] { "attack_bite", "attack_claw_left", "attack_claw_right", "attack_iceball", "attack_breath", "attack_taunt" } },
            // S05 GoblinKing：attack=7 [beam,cast1,nova,punch,throw,swing_logv,swing_logh] + taunt（白名单外但真实）
            { "S05", new[] { "beam", "cast1", "nova", "punch", "throw", "swing_logv", "swing_logh", "taunt" } },
            // S06 SeekerQueen：attack=10 [attack_teleport,attack_rush,attack_bite,attack_call,attack_spit,
            //                              attack_slash1..4,attack_pierce]
            { "S06", new[] { "attack_teleport", "attack_rush", "attack_bite", "attack_call", "attack_spit",
                "attack_slash1", "attack_slash2", "attack_slash3", "attack_slash4", "attack_pierce" } },
            // S07 Fader：attack=8 [attack_Fissure,attack_bite,attack_ClawL,attack_ClawR,attack_Spin,
            //                       attack_flamebreath,attack_roar,attack_WallOfFire] + taunt（Meteors 的 anim）
            { "S07", new[] { "attack_Fissure", "attack_bite", "attack_ClawL", "attack_ClawR", "attack_Spin",
                "attack_flamebreath", "attack_roar", "attack_WallOfFire", "taunt" } },
            // S08 FrozenKing_p3（m16 立项重取：frozenking-forensics.md §gap-2，18 个真实 Trigger；白名单 14）
            // 旧「JotunWarrior 14 个」池已随对象更换整体退役；注意：触手召唤的真实 anim = **spawn**
            // （`attack_tendrilspawn` 不存在），且全武器 randAnim=0 ⇒ 无编号名问题。
            { "S08", new[] { "jump", "wakeup", "stagger", "attack_taunt",
                "attack_chain_whirl", "attack_jump", "attack_punch_aoe",
                "attack_chain_slamL", "attack_chain_slamR",
                "attack_chain_slamL_double", "attack_chain_slamR_double",
                "attack_chain_sweepL", "attack_chain_sweepR",
                "attack_spike_rain", "attack_rush", "attack_chain_flurry", "attack_double_sweep", "spawn" } },
        };

        // ============================================================================================
        // ① 命中 / 未登记 / 登记空行
        // ============================================================================================

        [Fact]
        public void TriggersFor_RegisteredKey_ReturnsCandidatesInTableOrder()
        {
            Assert.Equal(new[] { "attack_breath" }, TrueFormCastAnimRules.TriggersFor("S04", "S04_A04a"));
            // 候选序 = 表写序（运行时按序试，先命中的赢）
            Assert.Equal(new[] { "stomp0", "stomp1" }, TrueFormCastAnimRules.TriggersFor("S02", "S02_obstacle"));
            Assert.Equal(new[] { "attack_claw_left", "attack_claw_right" },
                TrueFormCastAnimRules.TriggersFor("S04", "S04_A06a"));
            Assert.Equal(new[] { "attack_slash1", "attack_slash2", "attack_slash3", "attack_slash4" },
                TrueFormCastAnimRules.TriggersFor("S06", "S06_A06a"));
            Assert.Equal(new[] { "attack_ClawL", "attack_ClawR", "attack_bite" },
                TrueFormCastAnimRules.TriggersFor("S07", "S07_A04a"));
        }

        [Fact]
        public void TriggersFor_UnregisteredKey_ReturnsEmpty_NeverFallsBackToGuessedMove()
        {
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("B01", "B01_A01"));   // 兽 22 只本波不铺
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("S01", "S01_A02"));   // 该 Boss 存在但无此绑定
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("S99", "S99_A01"));
            Assert.Empty(TrueFormCastAnimRules.TriggersFor(null, "S01_A01"));
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("S01", null));
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("", ""));
            Assert.False(TrueFormCastAnimRules.IsRegistered("B01", "B01_A01"));
        }

        [Fact]
        public void RegisteredEmptyRow_MeansEvaluatedNoMove_AndStillShortCircuits()
        {
            // 「已评估、原版确实没有对应动作」（Q4=a 回落轮换）——登记但候选为空
            Assert.True(TrueFormCastAnimRules.IsRegistered("S01", "S01_volley"));
            Assert.True(TrueFormCastAnimRules.IsRegistered("S04", "S04_obstacle"));
            Assert.True(TrueFormCastAnimRules.IsRegistered("S07", "S07_meteor"));
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("S01", "S01_volley"));
        }

        [Fact]
        public void RoarKey_IsDeliberatelyNotRegistered_BecauseBossRoarAxisOwnsIt()
        {
            // S04 龙吼的动画已由 BossRoarRuntime 打 attack_taunt（m14 落地）；本表再登记 = 同一次施法双打。
            Assert.False(TrueFormCastAnimRules.IsRegistered("S04", "S04_roar"));
            Assert.Empty(TrueFormCastAnimRules.TriggersFor("S04", "S04_roar"));
        }

        // ============================================================================================
        // ② 锁窗秒数结算（Q2=B：运行时读数优先，坏读数回落，上限兜底）
        // ============================================================================================

        [Fact]
        public void ResolveLockSeconds_UsesMeasuredLength_WhenSane()
        {
            Assert.Equal(1.07f, TrueFormCastAnimRules.ResolveLockSeconds(1.07f, TrueFormCastAnimRules.MechanicFallbackSeconds));
            Assert.Equal(0.62f, TrueFormCastAnimRules.ResolveLockSeconds(0.62f, TrueFormCastAnimRules.LeftFallbackSeconds));
        }

        [Fact]
        public void ResolveLockSeconds_FallsBack_OnBrokenReading()
        {
            float fallback = TrueFormCastAnimRules.HeavyFallbackSeconds;
            Assert.Equal(fallback, TrueFormCastAnimRules.ResolveLockSeconds(0f, fallback));
            Assert.Equal(fallback, TrueFormCastAnimRules.ResolveLockSeconds(-3f, fallback));
            Assert.Equal(fallback, TrueFormCastAnimRules.ResolveLockSeconds(float.NaN, fallback));
            Assert.Equal(fallback, TrueFormCastAnimRules.ResolveLockSeconds(float.PositiveInfinity, fallback));
            Assert.Equal(fallback, TrueFormCastAnimRules.ResolveLockSeconds(float.NegativeInfinity, fallback));
        }

        [Fact]
        public void ResolveLockSeconds_OverHardCap_FallsBack_NeverClampsToCap()
        {
            // B4/K5 防护②（N-01 同步新口径；B23 阈值修复·§45：上限 8.0→10.0）：超上限判坏值走回落（不再判 Clamped 钳到上限）
            int quality;
            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(10.5f, 0.45f, out quality));
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, quality);
            Assert.True(TrueFormCastAnimRules.ResolveLockSeconds(10.5f, 0.45f) < 2f, "超上限坏读值不得锁死");
            Assert.Equal(10.0f, TrueFormCastAnimRules.MaxLockSeconds);
            // 新上限内（含旧 1.5s 上限以上）的合法长招照常按实测锁：1.5001s / 最长 clip 6.333s / B23 吐息 8.571s / 边界 10.0s
            Assert.Equal(1.5001f, TrueFormCastAnimRules.ResolveLockSeconds(1.5001f, 0.45f));
            Assert.Equal(6.333f, TrueFormCastAnimRules.ResolveLockSeconds(6.333f, 0.45f));
            Assert.Equal(6.0f / 0.7f, TrueFormCastAnimRules.ResolveLockSeconds(6.0f / 0.7f, 0.45f), 4);
            Assert.Equal(TrueFormCastAnimRules.MaxLockSeconds, TrueFormCastAnimRules.ResolveLockSeconds(10.0f, 0.45f));
            // 下限：读到异常偏小（过渡期空状态）时不至于锁成 0
            Assert.Equal(TrueFormCastAnimRules.MinLockSeconds, TrueFormCastAnimRules.ResolveLockSeconds(0.001f, 0.45f));
        }

        [Fact]
        public void LockNumerics_ArePinnedAsContract_NotJustOrdered()
        {
            // 三审 G6 + B4/K5/P10：六个数字写成硬约定（改值必须改测试与文档）
            Assert.Equal(0.45f, TrueFormCastAnimRules.LeftFallbackSeconds);
            Assert.Equal(0.75f, TrueFormCastAnimRules.HeavyFallbackSeconds);
            Assert.Equal(0.9f, TrueFormCastAnimRules.MechanicFallbackSeconds);
            Assert.Equal(0.05f, TrueFormCastAnimRules.MinLockSeconds);
            Assert.Equal(10.0f, TrueFormCastAnimRules.MaxLockSeconds);              // B23 修（§45）：8.0→10.0（计状态倍率）
            Assert.Equal(0.05f, TrueFormCastAnimRules.MinTrustedAnimatorSpeed);     // K5 防护①速度门
            // 轮换抑制窗与锁窗上限解耦：仍固定 1.5f（禁随 MaxLockSeconds 抬到上限）
            Assert.Equal(1.5f, TrueFormCastAnimRules.RotationSuppressSeconds);
            Assert.NotEqual(TrueFormCastAnimRules.MaxLockSeconds, TrueFormCastAnimRules.RotationSuppressSeconds);
        }

        [Fact]
        public void ResolveLockQuality_OverCapIsFallback_NotClamped()
        {
            // 三审 G5/S2＋B4/K5 防护②（N-03 同步新口径）：超上限判坏值走回落，不再判 Clamped 钳到上限
            int quality;
            Assert.Equal(1.07f, TrueFormCastAnimRules.ResolveLockSeconds(1.07f, 0.45f, out quality));
            Assert.Equal(TrueFormCastAnimRules.LockQualityRuntime, quality);
            Assert.Equal("runtime", TrueFormCastAnimRules.LockQualityName(quality));

            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(10.5f, 0.45f, out quality));
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, quality);
            Assert.NotEqual(TrueFormCastAnimRules.LockQualityClamped, quality);
            Assert.Equal("fallback", TrueFormCastAnimRules.LockQualityName(quality));

            Assert.Equal(0.45f, TrueFormCastAnimRules.ResolveLockSeconds(float.NaN, 0.45f, out quality));
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, quality);
            Assert.Equal("fallback", TrueFormCastAnimRules.LockQualityName(quality));

            Assert.Equal(0.75f, TrueFormCastAnimRules.ResolveLockSeconds(0f, 0.75f, out quality));
            Assert.Equal(TrueFormCastAnimRules.LockQualityFallback, quality);
        }

        [Fact]
        public void ResolveLockQuality_NeverReportsFallbackForSaneReadings()
        {
            // 反向锁：任何合法读数都不得被报成 fallback（防「一律 fallback」式谎报）
            float[] sane = { 0.01f, 0.3f, 0.62f, 1.07f, 1.5f, 6.333f, 6.0f / 0.7f, 10.0f };
            for (int i = 0; i < sane.Length; i++)
            {
                int quality;
                TrueFormCastAnimRules.ResolveLockSeconds(sane[i], 0.45f, out quality);
                Assert.NotEqual(TrueFormCastAnimRules.LockQualityFallback, quality);
            }
        }

        [Fact]
        public void ResolveRotationSuppressSeconds_FollowsCastWindow_AndStaysWithinCoreCap()
        {
            // 三审中低-3：短动画施法后的抑制窗 = 锁窗本身（消 1.5s 死区）
            Assert.Equal(0.3f, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(0.3f));
            Assert.Equal(0.62f, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(0.62f));
            // 长锁窗不得把抑制窗推过 Core 单列值（min）
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds,
                TrueFormCastAnimRules.ResolveRotationSuppressSeconds(9f));
            // 入参非法 → 退化为单列值（宁长不短，防双打优先）
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(0f));
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(float.NaN));
            Assert.Equal(TrueFormCastAnimRules.RotationSuppressSeconds, TrueFormCastAnimRules.ResolveRotationSuppressSeconds(-1f));
        }

        [Fact]
        public void RotationSuppressWindow_IsNeverLongerThanTheLockItCameFrom()
        {
            // 结构性锁：抑制窗从来不是「另一个固定值」——它必须可以比锁窗短（小于 MaxLock 的锁窗都拿自身）
            for (float lockSeconds = 0.05f; lockSeconds < TrueFormCastAnimRules.MaxLockSeconds; lockSeconds += 0.05f)
            {
                Assert.True(TrueFormCastAnimRules.ResolveRotationSuppressSeconds(lockSeconds) <= lockSeconds + 0.0001f,
                    "抑制窗不得超过本次锁窗：" + lockSeconds);
            }
        }

        [Fact]
        public void SanitizeFallback_RejectsIllegalFallbacks()
        {
            Assert.Equal(TrueFormCastAnimRules.MechanicFallbackSeconds, TrueFormCastAnimRules.SanitizeFallback(0f));
            Assert.Equal(TrueFormCastAnimRules.MechanicFallbackSeconds, TrueFormCastAnimRules.SanitizeFallback(float.NaN));
            Assert.Equal(TrueFormCastAnimRules.MechanicFallbackSeconds, TrueFormCastAnimRules.SanitizeFallback(-1f));
            Assert.Equal(TrueFormCastAnimRules.MaxLockSeconds, TrueFormCastAnimRules.SanitizeFallback(12f));
            Assert.Equal(0.45f, TrueFormCastAnimRules.SanitizeFallback(0.45f));
        }

        [Fact]
        public void FallbackTiers_AreOrderedLeftHeavyMechanic_AndAllUnderCap()
        {
            // 分档语义：轻击最快、重击居中、机制最慢；三档都必须在 1.5s 硬上限内（否则回落值自己就卡死）
            Assert.True(TrueFormCastAnimRules.LeftFallbackSeconds < TrueFormCastAnimRules.HeavyFallbackSeconds);
            Assert.True(TrueFormCastAnimRules.HeavyFallbackSeconds < TrueFormCastAnimRules.MechanicFallbackSeconds);
            Assert.True(TrueFormCastAnimRules.MechanicFallbackSeconds <= TrueFormCastAnimRules.MaxLockSeconds);
        }

        [Fact]
        public void FallbackSecondsForAction_SplitsByButton_NotByGuessing()
        {
            // 宿主只传两个布尔（左/右键身份），分档判据单源在这里
            Assert.Equal(TrueFormCastAnimRules.LeftFallbackSeconds,
                TrueFormCastAnimRules.FallbackSecondsForAction(true, false));
            Assert.Equal(TrueFormCastAnimRules.HeavyFallbackSeconds,
                TrueFormCastAnimRules.FallbackSecondsForAction(false, true));
            Assert.Equal(TrueFormCastAnimRules.MechanicFallbackSeconds,
                TrueFormCastAnimRules.FallbackSecondsForAction(false, false));      // 槽技
            // 两个都是 true 属于调用方错误（左键与右键不可能同时）；左键优先，不得报错丢帧
            Assert.Equal(TrueFormCastAnimRules.LeftFallbackSeconds,
                TrueFormCastAnimRules.FallbackSecondsForAction(true, true));
        }
        // ============================================================================================
        // ③ 交叉锁：表里的键必须真实存在于真身输入绑定面（防「写了没人调」）
        // ============================================================================================

        private static bool KeyExistsInBindings(string soulId, string key)
        {
            var map = TrueBodyInputRules.MappingFor(soulId);
            if (map == null) return false;
            if (BindingMatches(map.Left, key)) return true;
            if (BindingMatches(map.Right, key)) return true;
            for (int i = 0; i < map.Slots.Length; i++)
            {
                if (BindingMatches(map.Slots[i], key)) return true;
            }
            return false;
        }

        private static bool BindingMatches(TrueBodyInputBinding binding, string key)
        {
            return string.Equals(binding.SkillId, key, StringComparison.Ordinal)
                || string.Equals(binding.MechanicKey, key, StringComparison.Ordinal);
        }

        [Fact]
        public void EveryRegisteredKey_ExistsInTrueBodyInputBindings()
        {
            var missing = new List<string>();
            foreach (string composed in TrueFormCastAnimRules.RegisteredKeys)
            {
                int bar = composed.IndexOf('|');
                Assert.True(bar > 0, "组合键格式非法：" + composed);
                string soulId = composed.Substring(0, bar);
                string key = composed.Substring(bar + 1);
                if (!KeyExistsInBindings(soulId, key)) missing.Add(composed);
            }
            Assert.True(missing.Count == 0,
                "表里这些键在 TrueBodyInputRules 里找不到对应绑定（写了但永远不会被施法链调用）："
                + string.Join(",", missing));
        }

        [Fact]
        public void CrossLockMutation_DetectsKeysThatBindingsNeverProduce()
        {
            // 变异自证：把 S06 的机制键从真实绑定键 S06_volley 改成语义名 S06_spit（= 回填简报里的写法），
            // 交叉锁必须判红 —— 这条断言就是「按语义名写会打不出」的刹车。
            Assert.True(KeyExistsInBindings("S06", "S06_volley"));
            Assert.False(KeyExistsInBindings("S06", "S06_spit"));
            // S04 龙吼确实挂在槽 4 绑定上，但本表**故意**不登记它（BossRoarRules 的咆哮轴独占）——
            // 两条锁一起说明「能登记不等于该登记」。
            Assert.True(KeyExistsInBindings("S04", BossRoarRules.DragonRoarKey));
            Assert.False(TrueFormCastAnimRules.IsRegistered("S04", BossRoarRules.DragonRoarKey));
        }

        // ============================================================================================
        // ④ 实证锁：每个 trigger 名必须落在该 Boss 的端内实测名单里
        // ============================================================================================

        private static bool IsInMeasuredPool(string soulId, string trigger)
        {
            string[] pool;
            if (!MeasuredPools.TryGetValue(soulId, out pool)) return false;
            for (int i = 0; i < pool.Length; i++)
            {
                if (string.Equals(pool[i], trigger, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        [Fact]
        public void EveryTrigger_ComesFromTheMeasuredInventory_NoGuessedNames()
        {
            var unknown = new List<string>();
            foreach (string composed in TrueFormCastAnimRules.RegisteredKeys)
            {
                int bar = composed.IndexOf('|');
                string soulId = composed.Substring(0, bar);
                string key = composed.Substring(bar + 1);
                string[] triggers = TrueFormCastAnimRules.TriggersFor(soulId, key);
                for (int i = 0; i < triggers.Length; i++)
                {
                    if (!IsInMeasuredPool(soulId, triggers[i])) unknown.Add(composed + " -> " + triggers[i]);
                }
            }
            Assert.True(unknown.Count == 0,
                "这些 trigger 名不在端内实测名单里（推导名/拼写漂移会静默打不出）：" + string.Join(",", unknown));
        }

        [Fact]
        public void MeasuredInventory_RejectsKnockOffNames()
        {
            // 变异自证：实测档案明确记「不存在」的推导名，必须一票否决
            Assert.False(IsInMeasuredPool("S06", "attack_slash0"));   // 实测不存在（1-based）
            Assert.False(IsInMeasuredPool("S06", "attack_slash"));    // 裸名不存在（randAnim=4）
            Assert.False(IsInMeasuredPool("S02", "stomp"));           // 裸名不存在（randAnim=2）
            Assert.False(IsInMeasuredPool("S03", "punch"));           // 裸名不存在（randAnim=2）
            Assert.False(IsInMeasuredPool("S08", "icebreath"));       // FrozenKing 也无此参数
            Assert.False(IsInMeasuredPool("S08", "attack_tendrilspawn")); // 触手召唤真实 anim 是 spawn（实测）
            Assert.False(IsInMeasuredPool("S01", "attack"));          // 六 Boss 均无裸 attack/attack0
            // 正例（同一判据的正向面）
            Assert.True(IsInMeasuredPool("S06", "attack_slash4"));
            Assert.True(IsInMeasuredPool("S05", "taunt"));
        }

        // ============================================================================================
        // ⑤ 格式锁 / 覆盖范围锁
        // ============================================================================================

        [Fact]
        public void EveryRow_HasThreeFields_AndNoMalformedRowWasSilentlyDropped()
        {
            Assert.False(TrueFormCastAnimRules.HasMalformedRows,
                "存在格式非法的表行（已丢 " + TrueFormCastAnimRules.MalformedRowCount + " 行）");
            Assert.Equal(0, TrueFormCastAnimRules.MalformedRowCount);
            for (int i = 0; i < TrueFormCastAnimRules.Rows.Count; i++)
            {
                Assert.True(TrueFormCastAnimRules.IsRowWellFormed(TrueFormCastAnimRules.Rows[i]),
                    "表行格式非法：" + TrueFormCastAnimRules.Rows[i]);
            }
        }

        [Fact]
        public void NoDuplicateRowKeys()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int rows = TrueFormCastAnimRules.Rows.Count;
            for (int i = 0; i < rows; i++)
            {
                string[] parts = TrueFormCastAnimRules.Rows[i].Split('|');
                string composed = TrueFormCastAnimRules.ComposeKey(parts[0].Trim(), parts[1].Trim());
                Assert.True(seen.Add(composed), "重复表行键（后行会静默覆盖前行）：" + composed);
            }
            Assert.Equal(rows, TrueFormCastAnimRules.RegisteredKeys.Count);
        }

        [Fact]
        public void TableCoversExactlyBossesS01ToS08_NoBeastRowsThisWave()
        {
            // 尘裁决 Q1=a：本波只铺 8 只 Boss；兽 22 只留后续（表结构支持，但不许顺手加行）
            var souls = new HashSet<string>(StringComparer.Ordinal);
            foreach (string composed in TrueFormCastAnimRules.RegisteredKeys)
            {
                souls.Add(composed.Substring(0, composed.IndexOf('|')));
            }
            Assert.Equal(8, souls.Count);
            for (int i = 1; i <= 8; i++)
            {
                Assert.Contains("S0" + i, souls);
            }
            Assert.DoesNotContain("B01", souls);
        }

        [Fact]
        public void EveryBossHasAtLeastOnePlayableRow_OtherwiseTheWaveWouldBeANoOp()
        {
            int playable = 0;
            int registered = 0;
            foreach (string composed in TrueFormCastAnimRules.RegisteredKeys)
            {
                registered++;
                int bar = composed.IndexOf('|');
                string[] triggers = TrueFormCastAnimRules.TriggersFor(
                    composed.Substring(0, bar), composed.Substring(bar + 1));
                if (triggers.Length > 0) playable++;
            }
            // 8 Boss 共 43 条绑定面里，本波实证可对齐 39 条（其余 4 条登记空行 = 回落现有轮换：
            // S01_volley / S02_A06 / S04_obstacle / S07_meteor）。m16 S08 对象换 FrozenKing_p3 后由 5 行变 8 行、
            // 全部可对齐（旧的 3 条空行「冰吐息/冰柱/寒域」随真身槽重排退役）。
            Assert.Equal(43, registered);
            Assert.Equal(39, playable);
        }

        [Fact]
        public void IsRowWellFormed_PredicateItself_RejectsBadShapes()
        {
            Assert.True(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_A01|attack2"));
            Assert.True(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_volley|"));
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_A01"));            // 缺第三段
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_A01|attack2|x"));  // 四段
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01|S02_A01|attack2"));    // soul 与 key 不匹配
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01||attack2"));           // key 空
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("|S01_A01|attack2"));       // soul 空
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_A01|attack2,"));   // trigger 段有空项
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed("S01|S01_A01|attack2,,attack1"));
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed(""));
            Assert.False(TrueFormCastAnimRules.IsRowWellFormed(null));
        }

        [Fact]
        public void ComposeKey_IsOrdinalAndStable()
        {
            Assert.Equal("S01|S01_A01", TrueFormCastAnimRules.ComposeKey("S01", "S01_A01"));
            Assert.Equal("|", TrueFormCastAnimRules.ComposeKey(null, null));
        }
    }
}
