using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 工单「攻速基线」：零合成值直通（方案 C1）。
    /// 背景：Mod 的 CharacterAnimEvent.CustomFixedUpdate Postfix 曾每个 fixed 步无条件写本地玩家的
    /// Animator.speed，无攻速加成时把它钉回 1.00，抹平原版攻击剪辑经 AnimationEvent 调
    /// CharacterAnimEvent.Speed(float) 自己提速的效果 → 不开武魂时攻击比原版慢。
    /// 修法：合成值为零（无攻速增益、无临时变速、无攻速减益）时不写，完全交还原版；
    /// 有增益/负增益/变速/减益时仍由 Mod 统一合成写入。
    /// </summary>
    public sealed class AnimatorSpeedPassThroughTests
    {
        // ---------- 1. 纯函数：这一帧到底该不该写 Animator.speed ----------

        [Theory]
        [InlineData(0f, 1f, 0f, false)]      // 完全零合成值 → 直通（核心修复点）
        [InlineData(6f, 1f, 0f, true)]       // 有攻速增益 → 必须写
        [InlineData(0f, 1f, 25f, true)]      // 有攻速减益 → 必须写
        [InlineData(0f, 0.55f, 0f, true)]    // 临时动作变速（如 W03 tempo 0.55）→ 必须写
        [InlineData(-15f, 1f, 0f, true)]     // 负攻速（真身退出虚弱 -15）→ 必须写
        [InlineData(-20f, 1f, 0f, true)]     // 真身退出虚弱 -20
        [InlineData(-35f, 1f, 0f, true)]     // 真身退出虚弱 -35
        [InlineData(-0.05f, 1f, 0f, true)]   // 极小负值也越过噪声阈值 → 写（虚弱不能被吞掉）
        [InlineData(0f, 1.4f, 0f, true)]     // 变速加速方向同样要写
        [InlineData(0f, 1f, 95f, true)]      // 极限减益
        [InlineData(6f, 0.55f, 25f, true)]   // 三者同时存在
        public void ShouldWriteAnimatorSpeed_ZeroSynthesisOnlyPassesThroughToVanilla(
            float atkSpeedPct, float tempoMul, float attackSlowPct, bool expected)
        {
            Assert.Equal(expected, CombatPipeline.ShouldWriteAnimatorSpeed(atkSpeedPct, tempoMul, attackSlowPct));
        }

        [Theory]
        [InlineData(0f, 1f, 0f, false)]        // 噪声阈值内（|0| ≤ 0.01）→ 直通
        [InlineData(0.005f, 1f, 0f, false)]    // 噪声阈值内 → 直通
        [InlineData(0.01f, 1f, 0f, false)]     // 恰好等于阈值（> 才写）→ 直通
        [InlineData(0.02f, 1f, 0f, true)]      // 越过阈值 → 写
        [InlineData(0f, 1.0005f, 0f, false)]   // tempo 偏差在 0.001 内视作无效 → 直通
        [InlineData(0f, 1.002f, 0f, true)]     // tempo 偏差越过阈值 → 写
        [InlineData(0f, 1f, 0.005f, false)]    // 减益在 0.01 内视作无效 → 直通
        [InlineData(0f, 1f, 0.02f, true)]      // 减益越过阈值 → 写
        public void ShouldWriteAnimatorSpeed_UsesNoiseThresholdsToStayOffVanillaBaseline(
            float atkSpeedPct, float tempoMul, float attackSlowPct, bool expected)
        {
            // 阈值必须是「严格大于」：等于阈值仍视作零合成值，避免浮点噪声让 Mod 重新开始每帧抢占原版
            Assert.Equal(expected, CombatPipeline.ShouldWriteAnimatorSpeed(atkSpeedPct, tempoMul, attackSlowPct));
        }

        // ---------- 2. 非有限值防御口径（锁现状行为，不改产品码） ----------

        [Fact]
        public void ShouldWriteAnimatorSpeed_NaNOnAnyInput_PassesThroughBecauseAllComparisonsAreFalse()
        {
            // 口径（参数契约 §8.5 攻速波 GAP-3，拍板 = 锁现状行为）：
            // Math.Abs(NaN) > 0.01f 与 NaN > 0.01f 恒为 false ⇒ 三条件全 false ⇒ 直通不写。
            // **NaN 直通是刻意防御**：仓内无 NaN 产出路径（攻速来自 Ledger.GetStat 的加/乘组合，tempo 是
            // 常量/配置，slowPct 来自 localisation 编码值），但一旦 NaN 漏进写路径就会把 Animator.speed 写成 NaN，
            // 而 Math.Clamp 对 NaN 原样返回（不会帮忙洗成 1.0）——直通相当于把这个后果挡在门外。
            // 若未来引入 NaN 产出通道，必须**先拍板**「NaN 该直通还是该归一到 1.0」并同步改本用例。
            Assert.False(CombatPipeline.ShouldWriteAnimatorSpeed(float.NaN, 1f, 0f));
            Assert.False(CombatPipeline.ShouldWriteAnimatorSpeed(0f, float.NaN, 0f));
            Assert.False(CombatPipeline.ShouldWriteAnimatorSpeed(0f, 1f, float.NaN));
            Assert.False(CombatPipeline.ShouldWriteAnimatorSpeed(float.NaN, float.NaN, float.NaN));
        }

        [Theory]
        [InlineData(float.PositiveInfinity, 1f, 0f)]
        [InlineData(0f, float.PositiveInfinity, 0f)]
        [InlineData(0f, 1f, float.PositiveInfinity)]
        public void ShouldWriteAnimatorSpeed_PositiveInfinity_RequestsWrite(float atkSpeedPct, float tempoMul, float attackSlowPct)
        {
            // 与 NaN 相反：+Inf 的比较结果恒 true ⇒ 越过阈值 ⇒ 仍然要写（交由合成公式钳制）。
            Assert.True(CombatPipeline.ShouldWriteAnimatorSpeed(atkSpeedPct, tempoMul, attackSlowPct));
        }

        [Fact]
        public void ComputeAnimatorSpeed_PositiveInfinity_FollowsFormulaAndIsClampedToFiniteBounds()
        {
            // +Inf 进了公式也不会写出 Inf：cappedAtkPct = min(+Inf, cap=100) = 100 ⇒ atkMul = 2.0
            // ⇒ clamp[0.2, 4.0] = 2.0（攻速 100% 的上限档）。
            Assert.Equal(2.0f, CombatPipeline.ComputeAnimatorSpeed(float.PositiveInfinity, 100f, 1f), 3);
            // 负无穷被下限 clamps 到 atkMul 的 0.3 地板（1 + (-100)/100 = 0，被 Math.Max(0.3f, ·) 抬起）。
            Assert.Equal(0.3f, CombatPipeline.ComputeAnimatorSpeed(float.NegativeInfinity, 100f, 1f), 3);
        }

        // ---------- 3. 源码锁：防后续重构把直通判定删掉/挪到写之后 ----------

        [Fact]
        public void SourceLock_CoreExposesPassThroughPredicate()
        {
            string core = ReadSource("src", "Core", "CombatPipeline.cs");

            Assert.Contains(
                "public static bool ShouldWriteAnimatorSpeed(float atkSpeedPct, float tempoMul, float attackSlowPct)",
                core);
            // 纯函数：不得反向依赖宿主状态（否则测试与宿主时序耦合，直通判定无法离线验证）
            string body = ExtractMethodBody(core, "public static bool ShouldWriteAnimatorSpeed(");
            Assert.DoesNotContain("Time.", body);
            Assert.DoesNotContain("Player.", body);
        }

        [Fact]
        public void SourceLock_PlayerBranchGatesTheWriteBehindPassThroughCheck()
        {
            string body = SyncAnimatorSpeedBody();

            int idxAtkRead = body.IndexOf("float atkPct = s.Ledger.GetStat(StatusStat.AttackSpeedPct", StringComparison.Ordinal);
            int idxGate = body.IndexOf("if (!CombatPipeline.ShouldWriteAnimatorSpeed(atkPct, tempo, slowPct)) return;", StringComparison.Ordinal);
            int idxWrite = body.IndexOf("anim.speed = CombatPipeline.ComputeAnimatorSpeed(atkPct,", StringComparison.Ordinal);

            Assert.True(idxAtkRead >= 0, "玩家分支不再读取 AttackSpeedPct，源码锁失效，需同步更新本测试");
            Assert.True(idxGate >= 0, "玩家分支缺少零合成值直通判定（ShouldWriteAnimatorSpeed 守卫被删）");
            Assert.True(idxWrite >= 0, "玩家分支不再写 anim.speed，源码锁失效，需同步更新本测试");
            Assert.True(idxAtkRead < idxGate, "直通判定必须在算出 atkPct 之后");
            Assert.True(idxGate < idxWrite, "直通判定必须在写 anim.speed 之前（否则等于没直通）");
        }

        [Fact]
        public void SourceLock_NonPlayerBranchReturnsWhenNoAttackSlowOrSwiftBonus()
        {
            string body = SyncAnimatorSpeedBody();

            // 2026-12-23 词缀批（spec §3.7）：非玩家分支新增 swift 怪物攻速（+20%）。
            // 锁的语义不变且更严：零合成值（无攻速减益 **且** 无 swift 攻速增益）仍直通交还原版；
            // 有任一项才由 CombatPipeline.ComputeAnimatorSpeed 统一合成写入（禁止在宿主手搓乘法）。
            int idxSwiftRead = body.IndexOf("monsterInfo.AffixCsv.Contains(\"swift\")", StringComparison.Ordinal);
            int idxSlowGuard = body.IndexOf("if (slowPct <= 0.01f && monsterAtkPct <= 0.01f) return;", StringComparison.Ordinal);
            int idxNonPlayerWrite = body.IndexOf("anim.speed = CombatPipeline.ComputeAnimatorSpeed(monsterAtkPct, 100f, 1f, slowPct)", StringComparison.Ordinal);

            Assert.True(idxSwiftRead >= 0, "非玩家分支缺少 swift 攻速读取（怪物攻速 +20% 未接入）");
            Assert.True(idxSlowGuard >= 0, "非玩家分支缺少「无攻速减益且无 swift 增益则直通」守卫（怪物无加成时也会被钉回 1.00）");
            Assert.True(idxNonPlayerWrite >= 0, "非玩家分支不再写 anim.speed，源码锁失效，需同步更新本测试");
            Assert.True(idxSwiftRead < idxSlowGuard, "swift 攻速读取必须在直通守卫之前（否则 swift 被守卫提前 return 吞掉）");
            Assert.True(idxSlowGuard < idxNonPlayerWrite, "非玩家分支守卫必须在写 anim.speed 之前");
        }

        [Fact]
        public void SourceLock_SyncMethodKeepsBothWritesAndTheFreezeFrameGuard()
        {
            string body = SyncAnimatorSpeedBody();

            // 全方法体只允许两处写 anim.speed（玩家分支、非玩家分支）；
            // 新增第三处直写＝绕过统一合成入口，必须失败。
            Assert.Equal(2, CountOf(body, "anim.speed ="));
            // 顿帧/冻结尊重 guard 不得被顺手删掉：原版 0f 冻结与 FreezeFrame 的极小速度必须原样放过
            Assert.Contains("if (anim.speed >= 0f && anim.speed < 0.005f) return;", body);
            // 合成公式本身不改：仍走 CombatPipeline.ComputeAnimatorSpeed（禁止在宿主内手搓乘法）
            Assert.Equal(2, CountOf(body, "CombatPipeline.ComputeAnimatorSpeed("));
        }

        // ---------- 4. D20 方案 A：攻击剪辑速度乘率（Speed 事件 × 合成乘率，而非平写覆盖）----------

        [Theory]
        [InlineData(2.0f, 0f, 100f, 1f, 0f, 2.0f)]      // 零攻速直通：徒手三连剪辑基线 2.0 原样
        [InlineData(1.0f, 0f, 100f, 1f, 0f, 1.0f)]      // 零攻速直通：基线 1.0 原样
        [InlineData(2.0f, 9f, 100f, 1f, 0f, 2.18f)]     // 攻速 +9%：2.0 × 1.09（不再被平写成 1.09）
        [InlineData(1.5f, 6f, 100f, 1f, 0f, 1.59f)]     // 斧剪辑 1.5 × 1.06
        [InlineData(0.5f, 20f, 100f, 1f, 0f, 0.6f)]     // 慢段 0.5 也等比例 ×1.2
        [InlineData(2.0f, -15f, 100f, 1f, 0f, 1.7f)]    // 负攻速（真身退出虚弱）按比例压低剪辑速度
        [InlineData(1.0f, 0f, 100f, 0.55f, 0f, 0.55f)]  // tempo 变速同样乘进剪辑速度
        [InlineData(2.0f, 9f, 100f, 1f, 50f, 1.09f)]    // 攻速 +9% × 减速 50%
        [InlineData(2.0f, 200f, 100f, 1f, 0f, 4.0f)]    // 攻速帽 100% ⇒ 乘率 2.0
        public void ScaleClipSpeed_MultipliesClipSpeedBySynthesizedMultiplier(
            float clipSpeed, float atkPct, float cap, float tempo, float slowPct, float expected)
        {
            Assert.Equal(expected, CombatPipeline.ScaleClipSpeed(clipSpeed, atkPct, cap, tempo, slowPct), 3);
        }

        [Fact]
        public void ScaleClipSpeed_NaNInputs_PassThroughClipValueUnchanged()
        {
            // 与 ShouldWriteAnimatorSpeed 的 NaN 直通口径单源一致：不得把剪辑速度乘成 NaN
            Assert.Equal(2.0f, CombatPipeline.ScaleClipSpeed(2.0f, float.NaN, 100f, 1f, 0f));
            Assert.Equal(2.0f, CombatPipeline.ScaleClipSpeed(2.0f, 0f, 100f, float.NaN, 0f));
            Assert.Equal(2.0f, CombatPipeline.ScaleClipSpeed(2.0f, 0f, 100f, 1f, float.NaN));
        }

        [Fact]
        public void SourceLock_PlayerBranchReturnsEarlyDuringAttack()
        {
            string body = SyncAnimatorSpeedBody();

            int idxPlayer = body.IndexOf("character == localPlayer", StringComparison.Ordinal);
            int idxAttack = body.IndexOf("if (localPlayer.InAttack()) return;", StringComparison.Ordinal);
            int idxAtkRead = body.IndexOf("float atkPct = s.Ledger.GetStat(StatusStat.AttackSpeedPct", StringComparison.Ordinal);
            int idxWrite = body.IndexOf("anim.speed = CombatPipeline.ComputeAnimatorSpeed(atkPct,", StringComparison.Ordinal);

            Assert.True(idxAttack >= 0, "本地玩家分支缺少 InAttack() 早退（攻击剪辑期间不得平写 Animator.speed）");
            Assert.True(idxPlayer >= 0 && idxPlayer < idxAttack, "InAttack() 早退必须在本地玩家分支内");
            Assert.True(idxAtkRead >= 0 && idxAttack < idxAtkRead, "InAttack() 早退必须在读账本/平写之前");
            Assert.True(idxWrite >= 0 && idxAttack < idxWrite, "InAttack() 早退必须在写 anim.speed 之前");
        }

        [Fact]
        public void SourceLock_SpeedEventHasMultiplicativePostfixOnLocalPlayer()
        {
            string source = ReadSource("src", "DdBuffs.cs");
            Assert.Contains("[HarmonyLib.HarmonyPatch(typeof(CharacterAnimEvent), \"Speed\")]", source);

            string body = ExtractMethodBody(source, "static void Postfix(CharacterAnimEvent __instance, ref float speedScale)");
            Assert.Contains("if (ch != localPlayer) return;", body);
            Assert.Contains("speedScale = CombatPipeline.ScaleClipSpeed(speedScale, atkPct, caps.AttackSpeedCapPct, tempo, slowPct);", body);
            int idxGuard = body.IndexOf("if (ch != localPlayer) return;", StringComparison.Ordinal);
            int idxScale = body.IndexOf("CombatPipeline.ScaleClipSpeed(", StringComparison.Ordinal);
            Assert.True(idxGuard < idxScale, "本地玩家过滤必须在乘法之前（不得改怪物剪辑速度）");
            Assert.DoesNotContain("catch", body);
        }

        // ---------- helpers ----------

        private static string SyncAnimatorSpeedBody()
        {
            string source = ReadSource("src", "DdBuffs.cs");
            // 必须定位到方法体内断言，不能只全文 Contains：全文命中可能落在注释或别的方法里
            return ExtractMethodBody(source, "public static void SyncCharacterAnimatorSpeed(");
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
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
    }
}
