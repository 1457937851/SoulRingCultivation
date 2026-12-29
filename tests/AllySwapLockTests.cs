using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S5 · C4（王车易位）**源码锁**：宿主几何与 RPC 链路离线不可测，只能钉住「代码必须长这样」。
    ///
    /// 规格 §4.6 明列的四条锁：
    /// <list type="number">
    /// <item>`MoveTargetSafely` 的 `target is Player` 守卫仍在 —— 远端玩家位置不归本客户端权威（13/14 单纪律），
    ///   放开成本地直写 ⇒ 联机必回弹（附录 A 已否决）。</item>
    /// <item>`ExecuteSwap` 内 `RequestTargetMove(` 必须**早于** `MoveCharacterSafely(caster` —— 先发包再动本体。</item>
    /// <item>`swap_caster` 只活在 `SkillTeleportRules`，**不出现在** `SkillDisplacementRules`（M5 泄漏锁）。</item>
    /// <item>目标端复检的调用点**恰 1 处**且带 mode 实参（两处调用 = 两套容差口径）。</item>
    /// </list>
    /// 另加两条本片自证锁：对敌路径仍走 `MoveTargetSafely`（没被友军分支顺手改写）、
    /// 「补一次敌对球查」只用 provider 一个入口（不自造选敌）。
    /// </summary>
    public sealed class AllySwapLockTests
    {
        [Fact]
        public void MoveTargetSafely_StillRefusesLocalWriteToPlayerTargets()
        {
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool MoveTargetSafely(");

            // 守卫本体（P1-1）：对 Player 目标一律拒绝本地写
            Assert.Contains("if (target is Player)", body);
            Assert.Contains("skip player-target displacement", body);
            // 且该分支必须**先** return false，再谈移动（不许出现「玩家也走 MoveCharacterSafely」）
            int guard = body.IndexOf("if (target is Player)", StringComparison.Ordinal);
            int move = body.IndexOf("SkillDashSweep.MoveCharacterSafely(target, dest)", StringComparison.Ordinal);
            Assert.True(guard >= 0 && move > guard, "玩家守卫必须在目标位移之前");
        }

        [Fact]
        public void ExecuteSwap_SendsTheAllyRequestBeforeMovingTheCaster()
        {
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteSwap(");

            int request = body.IndexOf("SkillTeleportRuntime.RequestTargetMove(", StringComparison.Ordinal);
            int moveCaster = body.IndexOf("MoveCharacterSafely(caster, casterDest)", StringComparison.Ordinal);

            Assert.True(request >= 0, "友军换位必须经 RequestTargetMove 发包（不得在 TraversalRuntime 里自己拼包）");
            Assert.True(moveCaster >= 0, "友军换位必须真的动本体");
            Assert.True(request < moveCaster, "顺序是命门：先发包再动本体（反过来 = 目标拒绝时本体已单边位移）");
        }

        [Fact]
        public void SwapCasterWire_LivesInTeleportRulesOnly_NotInDisplacementRules()
        {
            string teleportRules = ReadSource("src", "Core", "SkillTeleportRules.cs");
            Assert.Contains("public const string SwapDeliverMode = \"swap_caster\";", teleportRules);
            Assert.Equal(1, CountOf(teleportRules, "\"swap_caster\""));
            Assert.Contains("SwapCasterDriftToleranceMeters", teleportRules);

            // M5 泄漏锁：作者可见的位移值域文件里不许出现这个线名（一旦出现就会漏进编辑器/teleport 四态）
            string displacement = ReadSource("src", "Core", "SkillDisplacementRules.cs");
            Assert.DoesNotContain("swap_caster", displacement);
        }

        [Fact]
        public void LocalRecheckPasses_HasSingleCallSiteCarryingTheModeWire()
        {
            string src = ReadSource("src", "SkillTeleportRuntime.cs");

            // 唯一调用点（定义行不计）：带 mode 实参，否则换位包的 2.5m 容差永远读不到
            Assert.Equal(1, CountOf(src, "LocalRecheckPasses(target, dest, data.Mode, out safeDest)"));
            // 三参旧形态（无 mode）不得残留
            Assert.DoesNotContain("LocalRecheckPasses(target, dest, out safeDest)", src);
            // 定义只有一个
            Assert.Equal(1, CountOf(src, "private static bool LocalRecheckPasses("));
        }

        [Fact]
        public void EnemySwapPath_StillGoesThroughMoveTargetSafely()
        {
            // 友军分支不许顺手把对敌分支改写成本地直写：对敌路径仍必须走既有 MoveTargetSafely
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteEnemySwap(");

            Assert.Contains("MoveTargetSafely(caster, target, targetDest, out targetSuppressed)", body);
            Assert.DoesNotContain("RequestTargetMove(", body);
        }

        [Fact]
        public void SinglePlayerFallback_UsesTheSingleProviderEntryOnce()
        {
            // A4 的「补一次敌对球查」必须复用 SkillTargetProvider.QuerySphereCharacters（禁自造选敌）
            string src = ReadSource("src", "TraversalRuntime.cs");

            string body = SourceLockKit.ExtractMethodBody(src, "private static Character QueryNearestHostile(");
            Assert.Equal(1, CountOf(body, "SkillTargetProvider.QuerySphereCharacters("));
            Assert.Contains("c is Player", body);   // 不对玩家换位（阶段1 纪律）
            Assert.Contains("c.IsTamed()", body);   // 驯服生物不是敌人

            // 入口只在「没友军」时才走：友军优先是 A4/R3 的口径（有队友时不该花球查）
            string swap = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteSwap(");
            int allyPick = swap.IndexOf("PrimaryAlly(ctx)", StringComparison.Ordinal);
            int query = swap.IndexOf("QueryNearestHostile(ctx)", StringComparison.Ordinal);
            int gate = swap.IndexOf("if (ally == null && enemy == null)", StringComparison.Ordinal);
            Assert.True(allyPick >= 0 && gate > allyPick && query > gate);
        }

        [Fact]
        public void SwapTargetKindDecidesBeforeAnyMovement()
        {
            // 三态 None 必须早退在位移之前（不空放特效；旧 NoTarget 口径保留）
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteSwap(");

            int kind = body.IndexOf("TraversalRules.ResolveSwapTargetKind(", StringComparison.Ordinal);
            int noTarget = body.IndexOf("SkillCastFailure.NoTarget", StringComparison.Ordinal);
            int firstMove = body.IndexOf("MoveCharacterSafely(caster", StringComparison.Ordinal);
            Assert.True(kind >= 0 && noTarget > kind && firstMove > noTarget,
                "目标三态必须在「报 NoTarget / 动本体」之前算完");
        }

        [Fact]
        public void SinglePlayerFallback_IsNotAnEarlyNoTarget()
        {
            // A4 的反向锁：单人（无友军）**不得**早退 NoTarget —— 必须先补一次敌对球查，再判三态。
            // 变异「ally == null ⇒ NoTarget 早退」会多出第二个 NoTarget 站点（或把它提到敌情判断之前）→ 本用例红。
            string src = ReadSource("src", "TraversalRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(src, "private static bool ExecuteSwap(");

            // 只数「裸 NoTarget 早退」那一个站点（`目标不可位移` 分支的 NoTarget 带详情文字，是另一条失败路径）
            const string earlyNoTarget = "SkillCastFailureFeedback.Report(ctx.DisplayName, SkillCastFailure.NoTarget, null)";
            Assert.Equal(1, CountOf(body, earlyNoTarget));

            int query = body.IndexOf("QueryNearestHostile(ctx)", StringComparison.Ordinal);
            int kind = body.IndexOf("TraversalRules.ResolveSwapTargetKind(", StringComparison.Ordinal);
            int noTarget = body.IndexOf(earlyNoTarget, StringComparison.Ordinal);

            Assert.True(query >= 0, "单人回落必须补一次敌对球查（A4）");
            Assert.True(kind > query, "三态判定必须在敌情已知之后（否则无友军时永远走不到 Enemy）");
            Assert.True(noTarget > kind, "唯一的 NoTarget 只能出现在三态判完之后");
        }

        // --------------------------------------------------------------------------------------------
        // 辅助
        // --------------------------------------------------------------------------------------------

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
