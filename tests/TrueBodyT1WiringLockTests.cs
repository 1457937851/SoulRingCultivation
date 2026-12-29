using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 T1（A1 + A2）宿主接线源码锁。
    /// 判定本身在 Core（TrueBodyRollbackRules / TrueBodyVisualLedgerRules，已由各自的 RulesTests 覆盖），
    /// 本类只锁「宿主真的按 Core 的判定执行了，而且没有偷偷退回旧的吞异常/一次性账本」。
    /// </summary>
    public sealed class TrueBodyT1WiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Read(string rel)
        {
            return SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar))))
                .Replace("\r\n", "\n");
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

        private static string TrueBodyBody() => MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");

        private static string RollbackBody() =>
            MethodBody("src/SkillSystem.cs", "private static void RollbackTrueBody(SoulState soul, Player player, TrueBodyOpenStage failedAt,");

        // ============================================================================================
        // A1：开身失败必须回滚窗口
        // ============================================================================================

        [Fact]
        public void TrueBody_SnapshotsWindowValuesBeforeOverwriting()
        {
            string body = TrueBodyBody();
            Assert.NotEmpty(body);

            int readUntil = body.IndexOf("float prevUntil = soul.TrueBodyUntil;", StringComparison.Ordinal);
            int readReady = body.IndexOf("float prevReady = soul.TrueBodyReady;", StringComparison.Ordinal);
            int writeUntil = body.IndexOf("soul.TrueBodyUntil = Time.time + durationSeconds;", StringComparison.Ordinal);
            int writeReady = body.IndexOf("soul.TrueBodyReady = Time.time + cooldownSeconds;", StringComparison.Ordinal);

            Assert.True(readUntil >= 0 && readReady >= 0, "必须在写窗口之前采样原值（否则回滚无从还原）");
            Assert.True(writeUntil > readUntil, "TrueBodyUntil 原值采样必须先于写入");
            // 命门：冷却（TrueBodyReady）先读后写，否则开身失败会白吃一次冷却
            Assert.True(writeReady > readReady, "TrueBodyReady 原值采样必须先于写入（乱序 = 失败会白吃一次冷却）");
        }

        [Fact]
        public void TrueBody_TracksStageAndRollsBackInSingleEnvelopeCatch()
        {
            string body = TrueBodyBody();
            Assert.Contains("TrueBodyOpenStage stage = TrueBodyOpenStage.None;", body);
            Assert.Contains("float prevHealth = player.GetHealth();", body);
            // 目前只剩两个 catch：① 统一失败回滚信封（致命步骤）② 光膜降级支（纯表现步骤，需求总则 4-b）。
            // 关键的语义锁：全方法只有**一处**调 RollbackTrueBody（降级支绝不得回滚），降级支只有一处。
            Assert.Equal(2, CountOf(body, "catch (Exception e)"));
            Assert.Equal(1, CountOf(body, "RollbackTrueBody(soul, player, stage, prevUntil, prevReady, prevHealth, healthSampled);"));
            Assert.Equal(1, CountOf(body, "LogTrueBodyDegrade(stage, e)"));
            // 降级支不得吞异常后重新抛（即不得走回滚）；也不得反过来把回滚支改降级
            Assert.DoesNotContain("throw;", body);
            Assert.Contains("RollbackTrueBody(soul, player, stage, prevUntil, prevReady, prevHealth, healthSampled);", body);
            Assert.Contains("DouluoPlugin.ShowMsg(TrueBodyRollbackRules.PlayerMessage(stage));", body);
            Assert.Contains("DouluoPlugin.Log.LogWarning(", body);
        }

        [Fact]
        public void TrueBody_GlowFailureDegradesInsteadOfAborting()
        {
            // R1-2（需求总则 4-b）：WeaponGlowFx.Apply 全文件无 try/catch，是开身序列唯一的纯表现 fail-fast 点。
            // 锁：调用必须被 try/catch 包住（否则器档真身会被一层光膜否决），且该 catch 只走降级日志。
            string body = TrueBodyBody();
            string guard = SourceLockKit.ExtractBracedBlockAfter(
                body, "if (BeastScaleRules.IsVesselArchetype(soul.SoulId, soul.SoulCategory))", "光膜守卫");
            Assert.Contains("try { WeaponGlowFx.Apply(player, soul.SoulId); }", guard);
            // R2：降级 catch 必须含有**白名单内的直接日志调用**（Gate b 的 HasLoggingInvocation 不认辅助方法，
            // 光靠 LogTrueBodyDegrade 会被 AST 判为静默、吃掉 catch 棘轮余量），同时保留统一的降级入口。
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[TrueBody] 武器光膜降级（真身继续开启）：\" + e);", guard);
            Assert.Contains("LogTrueBodyDegrade(stage, e);", guard);
            // 反向锁：光膜失败绝不进回滚（除信封外全方法不得再有 RollbackTrueBody 调用）
            Assert.DoesNotContain("RollbackTrueBody", guard);
            // Core 口径可单测：光膜属于可降级步骤
            Assert.True(TrueBodyRollbackRules.IsDegradable(TrueBodyOpenStage.Glow));
        }

        [Fact]
        public void TrueBody_OldSwallowSitesAreGone()
        {
            // 四个就地吞异常点（scale / fx / morph / weapon glow）的日志串不得再作为「吞掉」的证据存在：
            // A1 要求任何一步失败都走统一回滚 + 明确提示，而不是记一条 warning 就当没事发生。
            string body = TrueBodyBody();
            Assert.DoesNotContain("TrueBody scale failed", body);
            Assert.DoesNotContain("TrueBody fx failed", body);
            Assert.DoesNotContain("TrueBody morph failed", body);
            Assert.DoesNotContain("TrueBody weapon glow failed", body);
        }

        [Fact]
        public void TrueBody_StageSequenceMatchesJudgeableOrder()
        {
            string body = TrueBodyBody();
            int ledger = body.IndexOf("stage = TrueBodyOpenStage.Ledger;", StringComparison.Ordinal);
            int health = body.IndexOf("stage = TrueBodyOpenStage.Health;", StringComparison.Ordinal);
            int weapon = body.IndexOf("stage = TrueBodyOpenStage.Weapon;", StringComparison.Ordinal);
            int scale = body.IndexOf("stage = TrueBodyOpenStage.Scale;", StringComparison.Ordinal);
            int morph = body.IndexOf("stage = TrueBodyOpenStage.Morph;", StringComparison.Ordinal);
            int flight = body.IndexOf("stage = TrueBodyOpenStage.Flight;", StringComparison.Ordinal);
            int notify = body.IndexOf("stage = TrueBodyOpenStage.Notify;", StringComparison.Ordinal);

            Assert.True(ledger >= 0 && health > ledger, "位点必须按真实执行顺序推进：账本 → 血量");
            Assert.True(weapon > health && scale > weapon, "位点顺序：血量 → 武器通道 → 体型");
            Assert.True(morph > scale && flight > morph, "位点顺序：体型 → 换模型 → 飞行挂载");
            Assert.True(notify > flight, "成功提示是最后一步（Notify 位点必须压在挂载之后）");
            // 满血标记必须在 SetHealth 之前置位（否则回滚不知道血量被动过）
            int sampled = body.IndexOf("healthSampled = true;", StringComparison.Ordinal);
            int setHealth = body.IndexOf("player.SetHealth(player.GetMaxHealth());", StringComparison.Ordinal);
            Assert.True(sampled >= 0 && setHealth > sampled, "healthSampled 必须先于 SetHealth 置位");
        }

        [Fact]
        public void RollbackTrueBody_IsDrivenByCorePlan()
        {
            string body = RollbackBody();
            Assert.NotEmpty(body);
            Assert.Contains("TrueBodyRollbackRules.PlanFor(failedAt)", body);
            // 每步单独 try/catch（一步坏掉不许拖死整轮回滚），且 catch 必须记日志（Gate b 棘轮）
            Assert.Contains("DouluoPlugin.Log.LogWarning(", body);
            // 窗口还原不可省：回滚后 TrueBodyUntil/Ready 必须回到进身前原值（Until 走 Core 归一化，防过期值反手罚虚弱）
            Assert.Contains("soul.TrueBodyUntil = TrueBodyRollbackRules.NormalizeUntilForRestore(prevUntil, Time.time);", body);
            Assert.Contains("soul.TrueBodyReady = prevReady;", body);
        }

        [Fact]
        public void RollbackTrueBody_CoversEveryRollbackStepValue()
        {
            string body = RollbackBody();
            foreach (string name in Enum.GetNames(typeof(TrueBodyRollbackStep)))
            {
                Assert.Contains("case TrueBodyRollbackStep." + name + ":", body);
            }
        }

        /// <summary>
        /// 单个 case 的执行体（从 `case TrueBodyRollbackStep.X:` 后到下一个 case 前）。
        /// 先截到 switch 结束（catch 之前）：否则最后一个 case 会把 catch 体一起吃进来，空壳也能假绿。
        /// </summary>
        private static string CaseBody(string rollbackBody, string stepName)
        {
            int catchAt = rollbackBody.IndexOf("catch (Exception e)", StringComparison.Ordinal);
            string switchText = catchAt > 0 ? rollbackBody.Substring(0, catchAt) : rollbackBody;
            string label = "case TrueBodyRollbackStep." + stepName + ":";
            int start = switchText.IndexOf(label, StringComparison.Ordinal);
            Assert.True(start >= 0, "缺少 case 标签：" + stepName);
            int from = start + label.Length;
            int next = switchText.IndexOf("case TrueBodyRollbackStep.", from, StringComparison.Ordinal);
            int end = next >= 0 ? next : switchText.Length;
            return switchText.Substring(from, end - from);
        }

        [Fact]
        public void RollbackTrueBody_EveryCaseBodyHasRealStatement_NotEmptyShell()
        {
            // R1-4：只验 case 标签存在的话，`case X: break;` 空壳也能过。这里剥掉 `break;` 与尾随收尾括号后，
            // 要求每个 case 体里还剩至少一条语句（调用/赋值），即「真的干了活」。
            string body = RollbackBody();
            foreach (string name in Enum.GetNames(typeof(TrueBodyRollbackStep)))
            {
                string caseBody = CaseBody(body, name);
                // 最后一个 case 会带上 switch/try 的收尾括号，从两端削掉（括号不是语句）
                string code = caseBody.Replace("break;", "").Trim(' ', '\t', '\r', '\n', '}');
                Assert.False(string.IsNullOrWhiteSpace(code), "case " + name + " 是空壳（只剩 break;）——回滚会静默跳过该步");
                Assert.Contains(";", code);
            }
        }

        [Theory]
        [InlineData("RestoreWindow", "soul.TrueBodyReady = prevReady;")]
        [InlineData("ResetInput", "TrueBodyInput.Reset();")]
        [InlineData("UnmountGlide", "TrueBodyGlide.Unmount(player);")]
        [InlineData("UnmountFlight", "TrueBodyFlight.Unmount(player);")]
        // R1-3：回滚路径必须走静默重刷（silent=true），不得弹「武魂开启」提示
        [InlineData("ResetWeaponFactor", "RefreshSoulWeapon(soul, player, false, false, true);")]
        [InlineData("RemoveLedger", "soul.Ledger.RemoveBySourcePrefix(BeastFormRules.TrueBodySourcePrefix);")]
        [InlineData("RestoreHealth", "player.SetHealth(Mathf.Min(prevHealth, player.GetMaxHealth()));")]
        [InlineData("EndPassive", "PassiveRuntime.OnTrueBodyEnded(soul);")]
        [InlineData("ClearWeaknessSnapshot", "TrueBodyWeakness.Reset();")]
        [InlineData("ClearMorph", "BeastMorph.ClearTrueForm(player);")]
        [InlineData("ClearSpirit", "ClearSpirit();")]
        [InlineData("ClearWeaponGlow", "WeaponGlowFx.Clear();")]
        [InlineData("ResetScale", "BeastForm.TrueBodyScale = 1f;")]
        public void RollbackTrueBody_CaseBodyExecutesExpectedHostCall(string stepName, string expectedCall)
        {
            // 比「空壳」更强的一层：每个 case 必须调到**对应**的宿主 API（防把 ClearScale 接成 ClearWeaponGlow 这类串线）
            Assert.Contains(expectedCall, CaseBody(RollbackBody(), stepName));
        }

        [Fact]
        public void RollbackTrueBody_ClearsWeaknessSnapshotWithoutPunishingPlayer()
        {
            string body = RollbackBody();
            // 开身失败绝不能施加结束虚弱：走 Reset 清快照，绝不调 OnEnded
            Assert.Contains("TrueBodyWeakness.Reset();", body);
            Assert.DoesNotContain("TrueBodyWeakness.OnEnded", body);
            // 正常收尾路径必须保持原样（虚弱只在内身真正用掉之后才罚）
            string end = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.Contains("TrueBodyWeakness.OnEnded(soul, player);", end);
        }

        // ============================================================================================
        // A2：真身期换/拔/收武器不露浮空武器
        // ============================================================================================

        [Fact]
        public void RestorePlayerVisuals_OnlyRestoresLedgerEntriesAndDropsKey()
        {
            string body = MethodBody("src/BeastMorph.cs", "private static void RestorePlayerVisuals(Player p)");
            Assert.NotEmpty(body);
            // 只点亮账本里记着的那些（= 我们关掉的），绝不误开本来关着的 Renderer
            Assert.Contains("if (list[i] != null) list[i].enabled = true;", body);
            Assert.DoesNotContain("enabled = true;\n                else", body);
            // 账本键 = 「本体正被我们隐藏」的唯一事实源：恢复后必须摘键（否则残空表 + 扫描把恢复的又关掉）
            Assert.Contains("s_hidden.Remove(id);", body);
        }

        [Fact]
        public void HidePlayerVisuals_StillOnlyTracksEnabledRenderers()
        {
            string body = MethodBody("src/BeastMorph.cs", "private static void HidePlayerVisuals(Player p)");
            Assert.NotEmpty(body);
            Assert.Contains("if (r == null || !r.enabled) continue;", body);
            Assert.Contains("r.enabled = false;", body);
            Assert.Contains("list.Add(r);", body);
        }

        [Fact]
        public void RefreshHiddenVisuals_AppendsViaCoreRuleAndNeverEnables()
        {
            string body = MethodBody("src/BeastMorph.cs", "public static int RefreshHiddenVisuals(Player p)");
            Assert.NotEmpty(body);
            // 只在「本体正被我们隐藏」（账本键存在）时动手
            Assert.Contains("if (!s_hidden.TryGetValue(id, out list)) return 0;", body);
            // 「哪类入账 / 死引用怎么清」一律交 Core 判定
            Assert.Contains("TrueBodyVisualLedgerRules.Decide(", body);
            Assert.Contains("TrueBodyVisualLedgerRules.KeepEntry(", body);
            // 反正向锁：刷新函数只许关，绝不许点亮（点亮是 RestorePlayerVisuals 的独占权）
            Assert.DoesNotContain("enabled = true", body);
            Assert.Contains("r.enabled = false;", body);
            Assert.Contains("list.Add(r);", body);
            // 已登记的不许重复登记（否则账本随扫描膨胀）
            Assert.Contains("VisualLedgerAction.Reapply", body);
        }

        [Fact]
        public void TickTrueBody_RefreshesLedgerOnLowFrequencyThrottle()
        {
            string tick = MethodBody("src/SkillSystem.cs", "public static void TickTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(tick);
            // 节流必须走 Core 的 ShouldScan（禁止在宿主散写 if (Time.time - last >= 0.1f)）
            Assert.Contains("TrueBodyVisualLedgerRules.ShouldScan(Time.time, s_visualLedgerScanAt, TrueBodyVisualLedgerRules.ScanIntervalSeconds)", tick);
            Assert.Equal(1, CountOf(tick, "BeastMorph.RefreshHiddenVisuals(player)"));
            int scanGate = tick.IndexOf("TrueBodyVisualLedgerRules.ShouldScan(", StringComparison.Ordinal);
            int refresh = tick.IndexOf("BeastMorph.RefreshHiddenVisuals(player)", StringComparison.Ordinal);
            Assert.True(scanGate >= 0 && refresh > scanGate, "增量刷新必须落在节流守卫之后");
            // 只在真身窗口内扫（到期后账本已摘键，扫了也是空转，但语义上不许越窗）
            Assert.Contains("Time.time < soul.TrueBodyUntil", tick);
        }

        [Fact]
        public void EndTrueBody_ResetsVisualLedgerScanClock()
        {
            string end = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(end);
            Assert.Contains("s_visualLedgerScanAt = 0f;", end);
            // 既有收尾口径不得回退（本单不改正常退出路径）
            Assert.Contains("soul.Ledger.RemoveBySourcePrefix(BeastFormRules.TrueBodySourcePrefix);", end);
            Assert.Contains("try { BeastMorph.ClearTrueForm(player); }", end);
        }
    }
}
