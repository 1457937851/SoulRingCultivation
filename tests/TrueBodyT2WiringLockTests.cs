using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 需求 truebody-v1 T2（A3：真身期碰撞体不随模型膨胀）宿主接线源码锁。
    /// 数值判定在 Core（TrueBodyColliderRules / TrueBodyStuckEscapeRules，已由各自的 RulesTests 覆盖），
    /// 本类只锁「宿主真的按 Core 的口径执行了，而且四条退出路径都覆盖到了」。
    /// </summary>
    public sealed class TrueBodyT2WiringLockTests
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

        // ============================================================================================
        // 反除：唯一缩放收口点 + 开身前的原值采样
        // ============================================================================================

        [Fact]
        public void RefreshScale_SyncsColliderAfterWritingRootScale()
        {
            string body = MethodBody("src/BeastForm.cs", "public static void RefreshScale(Player player)");
            Assert.NotEmpty(body);

            int writeScale = body.IndexOf("player.transform.localScale = new Vector3(", StringComparison.Ordinal);
            int sync = body.IndexOf("TrueBodyCollider.Sync(player);", StringComparison.Ordinal);
            Assert.True(writeScale >= 0, "RefreshScale 必须先写玩家根 localScale");
            Assert.True(sync > writeScale, "反除必须在写完 localScale 之后（要读最新的 lossyScale）");
            // 单点收口：RefreshScale 是**本地**玩家根缩放的唯一写点（远端玩家根由 BeastMorph.cs:672/680 写，归 C6），
            // 重复调用会让账本/逃生窗口语义打架
            Assert.Equal(1, CountOf(body, "TrueBodyCollider.Sync(player);"));
        }

        [Fact]
        public void TrueBody_RecordsColliderOriginalBeforeScaleStep()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static bool TrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);

            int prepare = body.IndexOf("TrueBodyCollider.Prepare(player);", StringComparison.Ordinal);
            int scaleWrite = body.IndexOf("BeastForm.TrueBodyScale = BeastScaleRules.TrueBodyVisualScaleFor(", StringComparison.Ordinal);
            Assert.True(prepare >= 0, "开身必须先采样碰撞体本体值（真身活跃期 TrueBodyCollider 拒绝新建账本）");
            Assert.True(scaleWrite > prepare, "采样必须先于 TrueBodyScale 写入（顺序反了就会把缩小后的值当原值记下来）");
        }

        [Fact]
        public void TrueBodyColliderHost_UsesLossyScaleNeverLocalScale()
        {
            // 命门：CapsuleCollider 的世界尺寸随 lossyScale 伸缩（父级缩放也算），
            // 用 localScale 在「玩家被挂到带缩放的父节点」时会算错
            string host = Read("src/TrueBodyCollider.cs");
            Assert.Contains("player.transform.lossyScale", host);
            Assert.DoesNotContain("localScale", host);
            Assert.Contains("TrueBodyColliderRules.ReverseDivide(", host);
            Assert.Contains("TrueBodyColliderRules.ShrinkForEscape(", host);
            Assert.Contains("TrueBodyStuckEscapeRules.Step(", host);
        }

        [Fact]
        public void TrueBodyColliderHost_NeverRecordsWhileTrueBodyActive()
        {
            // 真身活跃期读到的碰撞体可能已被我们缩小 ⇒ 绝不许把它当原值记下来（永久缩水的唯一入口）
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "private static bool EnsureRecorded(Player player)");
            Assert.NotEmpty(body);

            int guard = body.IndexOf("if (IsTrueBodyScaleActive())", StringComparison.Ordinal);
            int record = body.IndexOf("s_original = Read(collider);", StringComparison.Ordinal);
            Assert.True(guard >= 0, "缺少「真身活跃期拒绝新建账本」的守卫");
            Assert.True(record > guard, "记录原值必须排在守卫之后");
            Assert.Contains("return false;", body.Substring(guard, record - guard));
        }

        [Fact]
        public void TrueBodyColliderHost_RestoreWritesRecordedOriginalWithoutDivision()
        {
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "public static void Restore(Player player)");
            Assert.NotEmpty(body);
            // 还原口径：逐字段写回记录值，绝不「除以当前缩放」反算（浮点漂移会随开关累积）
            Assert.Contains("WriteOriginalValue();", body);
            Assert.DoesNotContain("lossyScale", body);
            Assert.DoesNotContain("ReverseDivide", body);

            string helper = SourceLockKit.ExtractMethodBody(file, "private static void WriteOriginalValue()");
            Assert.Contains("Write(s_collider, s_original);", helper);
        }

        [Fact]
        public void TrueBodyColliderHost_EveryCatchHasDirectLogCall()
        {
            // Gate b 的棘轮只认 Log/LogWarning/… 的直接调用（T1 R2 踩过：只调辅助方法会被判静默）
            string host = Read("src/TrueBodyCollider.cs");
            int at = 0;
            int catches = 0;
            while (true)
            {
                int hit = host.IndexOf("catch (Exception e)", at, StringComparison.Ordinal);
                if (hit < 0) break;
                catches++;
                string window = host.Substring(hit, Math.Min(260, host.Length - hit));
                Assert.Contains("DouluoPlugin.Log.Log", window);
                at = hit + 1;
            }
            Assert.True(catches >= 5, "新增宿主文件的每个失败面都应显式 catch + 直接日志（实际 " + catches + " 处）");
        }

        [Fact]
        public void ResetOnExitWorld_KeepsLedgerWhenWriteFails()
        {
            // R1-2：写回失败绝不清账。清账 ⇒ 胶囊停在缩小态，下次非活跃期 EnsureRecorded 会把缩小值当原值重记 ⇒ 永久缩水
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "public static void ResetOnExitWorld()");
            Assert.NotEmpty(body);

            int flag = body.IndexOf("bool restored = true;", StringComparison.Ordinal);
            int conditional = body.IndexOf("if (restored)", StringComparison.Ordinal);
            int clear = body.IndexOf("ClearRecord();", StringComparison.Ordinal);
            Assert.True(flag >= 0, "必须有「写回是否成功」的局部标记");
            Assert.True(conditional > flag, "必须按写回成败分支");
            Assert.True(clear > conditional, "ClearRecord 只能出现在 if (restored) 分支内（失败时保留账本）");

            // catch 里必须显式置 restored = false，否则写回失败也会走过去清账
            int catchAt = body.IndexOf("catch (Exception e)", StringComparison.Ordinal);
            Assert.True(catchAt > 0, "写回必须有 catch");
            Assert.Contains("restored = false;", body.Substring(catchAt, conditional - catchAt));
        }

        [Fact]
        public void EnsureRecorded_RefusesShrunkenRerecordWithoutClearingLedger()
        {
            // R1-2 第二道闸 + R2-1：重记前必须用 IsPlausibleOriginal 校验读数；且拒绝分支**不得清账本**。
            // 清账会让下一次调用跳过整段闸门、把刚拒绝的脏读数无条件记成原值（闸门一次性失效）。
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "private static bool EnsureRecorded(Player player)");
            Assert.NotEmpty(body);

            int gate = body.IndexOf("TrueBodyColliderRules.IsPlausibleOriginal(", StringComparison.Ordinal);
            int record = body.IndexOf("s_original = Read(collider);", StringComparison.Ordinal);
            Assert.True(gate >= 0, "重记前必须有合理性校验（第二道闸）");
            Assert.True(record > gate, "校验必须排在记账之前");

            // 拒绝分支 = 从闸门到记账之间的那段代码
            string rejectBranch = body.Substring(gate, record - gate);
            Assert.Contains("return false;", rejectBranch);
            Assert.DoesNotContain("ClearRecord();", rejectBranch);
            Assert.Contains("LogWarning", rejectBranch);
            // 反面锁：整个 EnsureRecorded 一律不许清账（换对象路径也不需要——所有字段会被直接覆盖）；
            // 一旦出现 ClearRecord，下一次调用就会跳过闸门、把脏读数无条件记成原值。
            Assert.DoesNotContain("ClearRecord();", body);
        }

        [Fact]
        public void RestoreBlocked_TreatsBufferOverflowAsBlocked()
        {
            // R2-2：命中数打满缓冲 ⇒ 可能还有真实几何没被看到（前 N 个全被排除时第 N+1 个才是墙），
            // 必须保守判阻塞，不能静默放行回弹。
            string host = Read("src/TrueBodyCollider.cs");
            string probe = SourceLockKit.ExtractMethodBody(host, "private static bool RestoreBlocked(Player player)");
            Assert.NotEmpty(probe);
            Assert.Contains("int hits = Physics.OverlapCapsuleNonAlloc(", probe);

            int overflow = probe.IndexOf("if (!blocked && hits >= s_probeHits.Length)", StringComparison.Ordinal);
            Assert.True(overflow > 0, "缺「缓冲打满 ⇒ 保守判阻塞」分支");
            string tail = probe.Substring(overflow);
            Assert.Contains("blocked = true;", tail);
            Assert.Contains("LogWarning", tail);
        }

        [Fact]
        public void EndTrueBody_ProbesBeforeScalingBack()
        {
            // R2-3：探针必须在「缩放归 1 + RefreshScale」**之前**——否则 RefreshScale→Sync 已经把胶囊
            // 掳回本体尺寸，去穿透推力已经发生了，再探也没用。
            string body = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);
            int prepare = body.IndexOf("TrueBodyCollider.PrepareRestore(player);", StringComparison.Ordinal);
            int scaleReset = body.IndexOf("BeastForm.TrueBodyScale = 1f;", StringComparison.Ordinal);
            int refresh = body.IndexOf("BeastForm.RefreshScale(player);", StringComparison.Ordinal);
            Assert.True(prepare >= 0, "EndTrueBody 必须先做回弹探针（R2-3）");
            Assert.True(scaleReset > prepare && refresh > prepare,
                "探针必须排在「缩放归 1 + RefreshScale」之前，否则世界胶囊已经掳回去了");
        }

        [Fact]
        public void TickTrueBody_PollsPendingRestoreBeforeAnyTrueBodyStateRead()
        {
            // R2-3：真身已结束时 soul.TrueBodyUntil 已过期，hasState 也可能早退 ⇒
            // 待还原轮询必须排在这些判定之前，且自身不读任何真身状态
            string body = MethodBody("src/SkillSystem.cs", "public static void TickTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);
            int tick = body.IndexOf("TrueBodyCollider.TickPendingRestore(player);", StringComparison.Ordinal);
            int dead = body.IndexOf("bool dead = player.IsDead();", StringComparison.Ordinal);
            Assert.True(tick >= 0, "必须有独立于真身态的待还原轮询（R2-3）");
            Assert.True(dead > tick, "待还原轮询必须排在 dead/expired/hasState 任何真身态判定之前");
        }

        [Fact]
        public void RestoreAndApplyCurrent_RespectPendingRestore()
        {
            string host = Read("src/TrueBodyCollider.cs");

            string restore = SourceLockKit.ExtractMethodBody(host, "public static void Restore(Player player)");
            Assert.Contains("s_pending.Pending", restore);
            Assert.Contains("ShrunkLocal()", restore);

            string apply = SourceLockKit.ExtractMethodBody(host, "private static void ApplyCurrent(Player player)");
            Assert.Contains("s_pending.Pending", apply);
            Assert.Contains("TrueBodyRestorePendingRules.Cancel();", apply);
            // 缩着的判据必须是状态位（窗口刚到期、探针还没结论时也要继续缩）；
            // 拿「窗口还没过」当判据会在到期那一瞬把胶囊提前掳回去（去穿透推力）。
            Assert.Contains("s_escape.Escaping", apply);
            Assert.DoesNotContain("IsEscapingAt(s_escape", apply);

            string tick = SourceLockKit.ExtractMethodBody(host, "public static void TickPendingRestore(Player player)");
            Assert.NotEmpty(tick);
            Assert.Contains("TrueBodyRestorePendingRules.Step(", tick);
            Assert.Contains("RestorePendingAction.Restore", tick);
            Assert.Contains("RestorePendingAction.ForceRestore", tick);
            Assert.Contains("LogWarning", tick);
        }

        [Fact]
        public void GiveUpShrunk_NotifiesPlayer()
        {
            // R2-4：缩着可能持续到真身结束（最长约 297s），不提示会被当成「真身变弱」的 bug 报上来
            string host = Read("src/TrueBodyCollider.cs");
            string apply = SourceLockKit.ExtractMethodBody(host, "private static void ApplyTryRestore(Player player)");
            int giveUp = apply.IndexOf("StuckEscapeAction.GiveUpShrunk", StringComparison.Ordinal);
            Assert.True(giveUp > 0, "缺 GiveUpShrunk 分支");
            Assert.Contains("DouluoPlugin.ShowMsg(TrueBodyStuckEscapeRules.GiveUpMessage);", apply.Substring(giveUp));
        }

        // ============================================================================================
        // 四条退出路径
        // ============================================================================================

        [Fact]
        public void EndTrueBody_RestoresCollider()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static void EndTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);
            Assert.Contains("TrueBodyCollider.Restore(player);", body);
            // 还原必须排在体型归 1 之后（RefreshScale 会先按新缩放重算一次胶囊）
            int resetScale = body.IndexOf("BeastForm.TrueBodyScale = 1f;", StringComparison.Ordinal);
            int restore = body.IndexOf("TrueBodyCollider.Restore(player);", StringComparison.Ordinal);
            Assert.True(resetScale >= 0 && restore > resetScale, "碰撞体还原必须排在体型归 1 之后");
        }

        [Fact]
        public void ResetOnExitWorld_ClearsColliderLedger()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static void ResetOnExitWorld(Player player)");
            Assert.NotEmpty(body);
            Assert.Contains("TrueBodyCollider.ResetOnExitWorld();", body);
        }

        [Fact]
        public void RollbackTrueBody_RestoreColliderCaseCallsHostRestore()
        {
            string body = MethodBody("src/SkillSystem.cs",
                "private static void RollbackTrueBody(SoulState soul, Player player, TrueBodyOpenStage failedAt,");
            Assert.NotEmpty(body);

            int catchAt = body.IndexOf("catch (Exception e)", StringComparison.Ordinal);
            string switchText = catchAt > 0 ? body.Substring(0, catchAt) : body;
            string label = "case TrueBodyRollbackStep.RestoreCollider:";
            int start = switchText.IndexOf(label, StringComparison.Ordinal);
            Assert.True(start >= 0, "回滚 switch 必须接 RestoreCollider（T1 的枚举遍历锁会要求它，漏接会红——这是好事）");
            int from = start + label.Length;
            int next = switchText.IndexOf("case TrueBodyRollbackStep.", from, StringComparison.Ordinal);
            string caseBody = next >= 0 ? switchText.Substring(from, next - from) : switchText.Substring(from);
            Assert.Contains("TrueBodyCollider.Restore(player);", caseBody);
        }

        [Fact]
        public void TickEscape_RestoresOnlyAfterOverlapProbe()
        {
            // R1-3：窗口到期必须先探针（需求 §A3：回弹前必须重叠检测），且判定/几何构造在 Core
            string host = Read("src/TrueBodyCollider.cs");
            string tick = SourceLockKit.ExtractMethodBody(host, "public static void TickEscape(Player player, SoulState soul)");
            Assert.Contains("StuckEscapeAction.TryRestore", tick);
            Assert.Contains("ApplyTryRestore(player);", tick);

            string apply = SourceLockKit.ExtractMethodBody(host, "private static void ApplyTryRestore(Player player)");
            Assert.NotEmpty(apply);
            Assert.Contains("RestoreBlocked(player)", apply);
            Assert.Contains("TrueBodyStuckEscapeRules.ExtendAfterBlocked(", apply);
            Assert.Contains("TrueBodyStuckEscapeRules.ConfirmRestore(", apply);
            Assert.Contains("StuckEscapeAction.GiveUpShrunk", apply);
            // 探针说重叠时绝不许直接写回本体值：只能 ApplyCurrent（它按 IsEscapingAt 决定写缩小的胶囊）
            Assert.DoesNotContain("Write(s_collider, s_original)", apply);

            string probe = SourceLockKit.ExtractMethodBody(host, "private static bool RestoreBlocked(Player player)");
            Assert.NotEmpty(probe);
            Assert.Contains("TrueBodyColliderRules.TryWorldProbe(", probe);
            // 必须用 NonAlloc 版本：CheckCapsule 只回 bool，无法排除「玩家自己/怪物/船」⇒ 永远报重叠
            Assert.Contains("Physics.OverlapCapsuleNonAlloc(", probe);
            Assert.Contains("hit == s_collider", probe);
            Assert.Contains("attachedRigidbody", probe);
            Assert.Contains("QueryTriggerInteraction.Ignore", probe);
        }

        // ============================================================================================
        // 卡住逃生 tick
        // ============================================================================================

        [Fact]
        public void TickTrueBody_TicksStuckEscapeOncePerFrame()
        {
            string body = MethodBody("src/SkillSystem.cs", "public static void TickTrueBody(SoulState soul, Player player)");
            Assert.NotEmpty(body);
            Assert.Equal(1, CountOf(body, "TrueBodyCollider.TickEscape(player, soul);"));
            // 必须落在「已有真身态」的早退之后：无真身态时不该去读玩家输入/位移
            int earlyReturn = body.IndexOf("if (!hasState)", StringComparison.Ordinal);
            int tick = body.IndexOf("TrueBodyCollider.TickEscape(player, soul);", StringComparison.Ordinal);
            Assert.True(earlyReturn >= 0 && tick > earlyReturn, "逃生 tick 必须排在 hasState 早退之后");
        }

        [Fact]
        public void TickEscape_SkipsFlightSwimmingAndAttachedTransforms()
        {
            // 悬停/划水/乘船时「按住方向键原地不动」不是卡住，误判会把胶囊乱缩。
            // 挂接判据必须是 Character.IsAttached()：Valheim 挂接不改父节点（Player.UpdateAttach 只拄 position/rotation，
            // 全文件无 SetParent），所以旧的 transform.parent == null 恒真 = 死代码（R1-1）。
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "public static void TickEscape(Player player, SoulState soul)");
            Assert.NotEmpty(body);
            Assert.Contains("TrueBodyFlight.IsFlying(player)", body);
            Assert.Contains("player.IsSwimming()", body);
            Assert.Contains("!player.IsAttached()", body);
            Assert.DoesNotContain("transform.parent", body);
            Assert.Contains("Time.time < soul.TrueBodyUntil", body);
        }

        [Fact]
        public void TickEscape_ShowsChineseMessageOnceOnBegin()
        {
            string file = Read("src/TrueBodyCollider.cs");
            string body = SourceLockKit.ExtractMethodBody(file, "public static void TickEscape(Player player, SoulState soul)");
            Assert.Contains("StuckEscapeAction.BeginEscape", body);
            Assert.Contains("DouluoPlugin.ShowMsg(TrueBodyStuckEscapeRules.PlayerMessage);", body);
            // 提示只许在 BeginEscape 分支出现（EndEscape 分支刷提示会变成每轮两条）
            Assert.Equal(1, CountOf(body, "DouluoPlugin.ShowMsg("));
        }
    }
}
