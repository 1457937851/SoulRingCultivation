using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// truebody-forceform（尘 2026-12-07 拍板）：「真身本来就是武魂强化态，怎么能因为不开武魂就只有真身效果」。
    /// 语义 = 真身依附于武魂（附体）：
    ///   ① 开真身时未附体 ⇒ 先强制开启（且在写 soul.TrueBodyUntil **之前**，否则被「真身期禁附体开启」的门挡回）；
    ///   ② 真身结束后武魂保持开启（EndTrueBody 不清附体）；
    ///   ③ BeastForm.cs 的两道「真身期」门仍在——它们仍管玩家手动切换/开启，本单不改。
    /// 「需不需要强制开启」的判定是 Core 纯函数 BeastFormRules.ShouldForceFormOnTrueBody，
    /// 本文件前四个用例断言判定本身（零 Unity 依赖），后半部分用源码锁钉死宿主接线。
    /// </summary>
    public sealed class TrueBodyForceFormRulesTests
    {
        [Fact]
        public void ShouldForceForm_BeastLikeAndNotActive_True()
        {
            // 兽/Boss 武魂 + 当前未附体 = 正是本单要处理的那一种
            Assert.True(BeastFormRules.ShouldForceFormOnTrueBody(false, true));
        }

        [Fact]
        public void ShouldForceForm_AlreadyActive_NeverReopens()
        {
            // 已附体 ⇒ 绝不再 Enter 一次：重复 Enter 会重采样体型基准、重复写账本、重复播开魂特效
            Assert.False(BeastFormRules.ShouldForceFormOnTrueBody(true, true));
            Assert.False(BeastFormRules.ShouldForceFormOnTrueBody(true, false));
        }

        [Fact]
        public void ShouldForceForm_VesselSoul_NoFormState()
        {
            // 器/辅助武魂没有附体态（走召唤武器 / 光膜）：连调用都不进，
            // 否则每个器魂真身都会走一次空 Enter 并刷一条「强制附体未生效」warning
            Assert.False(BeastFormRules.ShouldForceFormOnTrueBody(false, false));
        }

        [Fact]
        public void ShouldForceForm_UsesIsBeastLikeSingleSource()
        {
            // 宿主必须把 IsBeastLike 的产物喂进来（禁在宿主另写一套 category 判断）
            Assert.True(BeastFormRules.ShouldForceFormOnTrueBody(false, BeastFormRules.IsBeastLike(BeastFormRules.CategoryBeast)));
            Assert.True(BeastFormRules.ShouldForceFormOnTrueBody(false, BeastFormRules.IsBeastLike(BeastFormRules.CategoryBoss)));
            Assert.False(BeastFormRules.ShouldForceFormOnTrueBody(false, BeastFormRules.IsBeastLike("vessel")));
        }

        // ---------- truebody-forceform ②：真身期不因附体时限到期而退出 ----------

        [Fact]
        public void ShouldExpireForm_FiniteDeadlineReached_True()
        {
            Assert.True(BeastFormRules.ShouldExpireForm(60f, 60f, false));
            Assert.True(BeastFormRules.ShouldExpireForm(61f, 60f, false));
        }

        [Fact]
        public void ShouldExpireForm_DuringTrueBody_NeverExpires()
        {
            // 命门（尘 2026-12-07）：真身就是武魂强化态——附体不得在真身中途因自己的时限掉
            Assert.False(BeastFormRules.ShouldExpireForm(60f, 60f, true));
            Assert.False(BeastFormRules.ShouldExpireForm(300f, 60f, true));
        }

        [Fact]
        public void ShouldExpireForm_PermanentOrUnsetNeverExpires()
        {
            // 默认配置：附体持续秒数 = 0 ⇒ EndsAt = float.MaxValue（开关式），永不判定到期
            Assert.False(BeastFormRules.ShouldExpireForm(1000f, float.MaxValue, false));
            Assert.False(BeastFormRules.ShouldExpireForm(1000f, 0f, false));
            Assert.False(BeastFormRules.ShouldExpireForm(1000f, -1f, false));
            Assert.False(BeastFormRules.ShouldExpireForm(float.NaN, float.NaN, false));
        }

        [Fact]
        public void ShouldExpireForm_BoundaryIsInclusive()
        {
            // 与历史内联表达式 now >= endsAt 逐字一致（含等于），改口径会改变「时间到」的触发帧
            Assert.False(BeastFormRules.ShouldExpireForm(59.999f, 60f, false));
            Assert.True(BeastFormRules.ShouldExpireForm(60f, 60f, false));
        }

        [Fact]
        public void ShouldExpireForm_TrueBodyEndsThenExpiresAtOnce()
        {
            // 收尾契约（尘 2026-12-07）：**不顺延 EndsAt** ⇒ 真身一结束（trueBodyActive 变 false）
            // 同一个已超时的 EndsAt 立刻判 true，下一帧就退出；绝不变成永久、也不会多活一段
            const float endsAt = 60f;
            Assert.False(BeastFormRules.ShouldExpireForm(120f, endsAt, true));
            Assert.True(BeastFormRules.ShouldExpireForm(120f, endsAt, false));
        }
    }

    /// <summary>宿主接线源码锁（见文件头 ①②③）。</summary>
    public sealed class TrueBodyForceFormWiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(string rel)
        {
            string path = Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
            return SourceLockKit.StripComments(File.ReadAllText(path)).Replace("\r\n", "\n");
        }

        private static string MethodBody(string rel, string signature)
        {
            return SourceLockKit.ExtractMethodBody(Read(rel), signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        // ============================================================================================
        // ① 强制开启必须发生在写 TrueBodyUntil 之前（且必须过了四道早退门）
        // ============================================================================================

        [Fact]
        public void SourceLock_ForceFormRunsBeforeTrueBodyWindowWrite()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            int force = body.IndexOf("ForceBeastFormForTrueBody(soul, player);", StringComparison.Ordinal);
            int writeUntil = body.IndexOf("soul.TrueBodyUntil = Time.time + durationSeconds;", StringComparison.Ordinal);

            Assert.True(force >= 0, "真身开启必须先强制开启附体（truebody-forceform 命门）");
            Assert.True(writeUntil > force,
                "强制开启必须在写 TrueBodyUntil 之前：窗口一旦写入，BeastForm.Enter 会被「真身期禁附体开启」的门挡回");
            // 单点：多处调用会让失败/回滚分支里再开一次附体
            Assert.Equal(1, CountOf(body, "ForceBeastFormForTrueBody("));
        }

        [Fact]
        public void SourceLock_ForceFormRunsAfterEarlyReturnGates()
        {
            // 反例（本锁存在就是为了防它）：把强制开启挪到等级/冷却门之前 ⇒ 真身在冷却中也会白开一次附体，
            // 玩家点了没反应却已经被附体（还吃掉了收放冷却 ReadyAt）
            string body = MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");
            int levelGate = body.IndexOf("if (soul.Level < 70)", StringComparison.Ordinal);
            int activeGate = body.IndexOf("if (Time.time < soul.TrueBodyUntil)", StringComparison.Ordinal);
            int cooldownGate = body.IndexOf("if (Time.time < soul.TrueBodyReady)", StringComparison.Ordinal);
            int force = body.IndexOf("ForceBeastFormForTrueBody(soul, player);", StringComparison.Ordinal);

            Assert.True(levelGate >= 0 && activeGate > levelGate && cooldownGate > activeGate, "四道早退门顺序被改动，本锁需重审");
            Assert.True(force > cooldownGate, "强制开启必须在全部早退门之后：真身不开就不该改附体状态");
        }

        // ============================================================================================
        // ② 禁用「自己置 Active」绕过 Enter 的拒绝逻辑
        // ============================================================================================

        [Fact]
        public void SourceLock_HelperDelegatesToEnterAndLogsFailureInCatch()
        {
            string body = MethodBody("src/SkillSystem.cs",
                "private static void ForceBeastFormForTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            // 委派：唯一的开启动作是 Enter（它自己会拒非兽武魂/死亡，本单不许绕过）；
            // 且必须传 silent: true（truebody-forceform ①：避开与真身提示叠队）
            Assert.Contains("BeastForm.Enter(player, soul, silent: true);", body);
            Assert.Equal(1, CountOf(body, "BeastForm.Enter("));
            // 不得自己置 Active / 抄 Enter 的内部逻辑（= 器武魂也能被「附体」，且绕开 IsBeastLike 拒绝）
            Assert.DoesNotContain("BeastForm.Active =", body);
            Assert.DoesNotContain("BeastForm.EndsAt =", body);
            // 失败判定走 Active 复读（Enter 返回 void）
            Assert.Contains("if (!BeastForm.Active)", body);
            Assert.Contains("DouluoPlugin.Log.LogWarning(", body);

            // 新增 catch 体内必须有直接 LogWarning（Gate b 的 HasLoggingInvocation 只认直接调用）
            string catchBlock = SourceLockKit.ExtractBracedBlockAfter(body, "catch (Exception e)", "强制附体 catch 块");
            Assert.Contains("DouluoPlugin.Log.LogWarning(", catchBlock);
        }

        // ============================================================================================
        // ③ 真身结束不清附体（武魂保持开启）
        // ============================================================================================

        [Fact]
        public void SourceLock_EndTrueBodyNeverClearsBeastForm()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            // 命门：真身收尾只归真身那一层，绝不关附体（尘 2026-12-07：真身结束后武魂保持开启）
            Assert.DoesNotContain("BeastForm.Exit", body);
            Assert.DoesNotContain("ClearPartial", body);
            // 正向锚点：收尾仍是「真身倍率归 1 + 重刷体型」，重刷时 Active 仍为 true ⇒ 保持「原始体型 × 附体增幅」
            Assert.Contains("BeastForm.TrueBodyScale = 1f;", body);
            Assert.Contains("BeastForm.RefreshScale(player);", body);
        }

        // ============================================================================================
        // ④ 两道「真身期」门仍在（仍管玩家手动切换/开启）
        // ============================================================================================

        [Fact]
        public void SourceLock_BeastFormTrueBodyDoorsStillGuardManualActions()
        {
            string src = Read("src/BeastForm.cs");

            string toggle = SourceLockKit.ExtractMethodBody(src, "public static void Toggle(Player player, SoulState soul)");
            Assert.NotEmpty(toggle);
            Assert.Contains("if (Time.time < soul.TrueBodyUntil)", toggle);
            Assert.Contains("真身期无法切换附体", toggle);

            string enter = SourceLockKit.ExtractMethodBody(src, "public static void Enter(Player player, SoulState soul, bool silent = false)");
            Assert.NotEmpty(enter);
            Assert.Contains("if (Time.time < soul.TrueBodyUntil)", enter);
            Assert.Contains("真身期无法开启附体", enter);
        }

        // ============================================================================================
        // ⑤ 附体提示静默（silent 可选参数，默认 false）
        // ============================================================================================

        [Fact]
        public void SourceLock_EnterSilentFlagSilencesMessageOnly()
        {
            string enter = MethodBody("src/BeastForm.cs",
                "public static void Enter(Player player, SoulState soul, bool silent = false)");
            Assert.NotEmpty(enter);

            // 提示必须在 if (!silent) 守卫里（守卫块内只有那一条 ShowMsg）
            string guarded = SourceLockKit.ExtractBracedBlockAfter(enter, "if (!silent)", "静默守卫");
            Assert.Contains("DouluoPlugin.ShowMsg(\"兽武魂附体：", guarded);
            // 尘只要求静默提示：特效/吼叫/爪一律不得被一起静默
            Assert.DoesNotContain("DdNovaRing", guarded);
            Assert.DoesNotContain("SpiritPhantom", guarded);
            Assert.DoesNotContain("ActivateFormClaws", guarded);
            // 反向锚点：这三样仍在方法体里（没被「静默」误删）
            Assert.Contains("DdNovaRing.Spawn(", enter);
            Assert.Contains("SpiritPhantom.Show(soul.SoulId);", enter);
            Assert.Contains("SkillSystem.ActivateFormClaws(soul, player);", enter);
        }

        [Fact]
        public void SourceLock_ManualToggleStillSpeaks()
        {
            // 手动开附体走 Toggle → Enter(player, soul)：不得传 silent，否则玩家永远看不到附体提示
            string toggle = MethodBody("src/BeastForm.cs", "public static void Toggle(Player player, SoulState soul)");
            Assert.NotEmpty(toggle);
            Assert.Contains("Enter(player, soul);", toggle);
            Assert.DoesNotContain("silent", toggle);
        }

        // ============================================================================================
        // ⑥ 真身期不因附体时限到期退出（真身一结束立刻到期）
        // ============================================================================================

        [Fact]
        public void SourceLock_TickDefersExpiryThroughCoreRule()
        {
            string tick = MethodBody("src/BeastForm.cs", "public static void Tick(Player player, SoulState soul)");
            Assert.NotEmpty(tick);

            // 判定必须走 Core 单源（禁在宿主重新内联 EndsAt 比较，否则又回到「真身中期掉附体」）
            Assert.Contains("BeastFormRules.ShouldExpireForm(Time.time, EndsAt, SkillTrueBodyState.IsActive(soul))", tick);
            Assert.DoesNotContain("EndsAt < float.MaxValue", tick);
            // 到期退出点只允许一处
            Assert.Equal(1, CountOf(tick, "Exit(player, \"时间到\")"));
            // 不顺延 EndsAt：不得在 Tick 里写 EndsAt（写就是把 «超时就退» 变成「多活一段」或永久）
            Assert.DoesNotContain("EndsAt =", tick);
        }
    }
}
