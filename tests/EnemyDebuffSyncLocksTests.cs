using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 联机同步修复批（G-4 attack_slow / G-5 slow / G-1 stun+stagger_flat）· 源码锁（规格 §5.1 第 12-19 条）。
    ///
    /// 锁面：
    ///   12. 新 RPC 注册/发送单源（各名字恰 2 处 = 注册 1 + 发送 1），追加在 RpcDamageNumberTint 之后、置标志之前；
    ///   13. ZDO 写点唯一（5 个键各 1 处 zdo.Set，且都在各自 Write*Zdo 方法体内）；
    ///   14. ZDO 读点唯一 + 必须走 Core（ReadActivePct / IsActive）；
    ///   15. ApplySlow 分流形制（Route / ApplySlowLocal / ApplyAttackSlow / ClampSlow；兜底带一次性 LogWarning；ApplySlowLocal 不再路由）；
    ///   16. stun 形制（localSim 门住 Stagger、RouteEnemyStun、Snapshot 换跨端读点、WriteStunZdo 恰 2 处）；
    ///   17. stagger 形制（方案 S-2：executor 只留 RouteEnemyStagger 一处；RPC 调 InvokeLocal 防环）；
    ///   18. 防字面 0L 发包 / 新 catch 一律带 LogWarning（Gate b 非静默）；
    ///   19. 旧件未动（DdDebuffEnemy 签名、既有 vuln/break/root 键写点）。
    /// </summary>
    public sealed class EnemyDebuffSyncLocksTests
    {
        private const string CoopFile = "src/CoopSyncManager.cs";
        private const string BuffsFile = "src/DdBuffs.cs";
        private const string TauntFile = "src/DdEnemyTaunt.cs";
        private const string StaggerFile = "src/DdStaggerRuntime.cs";
        private const string ExecutorFile = "src/SkillPayloadExecutor.cs";

        // ============================================================================================
        // ⑫ RPC 注册/发送单源 + 追加位次
        // ============================================================================================

        [Fact]
        public void Lock12_NewRpcs_RegisterAndSendOnce_AppendedAtTail()
        {
            string coop = Code(CoopFile);

            Assert.Equal(1, CountOf(coop, "Register<ZDOID, float, float>(\"DdSlowEnemy\", RPC_SlowEnemy)"));
            Assert.Equal(1, CountOf(coop, "Register<ZDOID, Vector3, float>(\"DdStunEnemy\", RPC_StunEnemy)"));
            Assert.Equal(1, CountOf(coop, "Register<ZDOID, float, Vector3>(\"DdStaggerEnemy\", RPC_StaggerEnemy)"));
            Assert.Equal(1, CountOf(coop, "private static void RPC_SlowEnemy("));
            Assert.Equal(1, CountOf(coop, "private static void RPC_StunEnemy("));
            Assert.Equal(1, CountOf(coop, "private static void RPC_StaggerEnemy("));

            // 名字字面量恰 2 处（注册 1 + 发送 1）
            Assert.Equal(2, CountOf(coop, "\"DdSlowEnemy\""));
            Assert.Equal(2, CountOf(coop, "\"DdStunEnemy\""));
            Assert.Equal(2, CountOf(coop, "\"DdStaggerEnemy\""));

            // 追加位次：RpcDamageNumberTint 之后、s_worldRpcsRegistered = true 之前
            string ensure = SourceLockKit.ExtractMethodBody(coop, "public static void EnsureWorldRpcs()");
            int tint = ensure.IndexOf("Register<int, int, Vector3, string>(RpcDamageNumberTint, RPC_DamageNumberTint)", StringComparison.Ordinal);
            int slow = ensure.IndexOf("(\"DdSlowEnemy\", RPC_SlowEnemy)", StringComparison.Ordinal);
            int stun = ensure.IndexOf("(\"DdStunEnemy\", RPC_StunEnemy)", StringComparison.Ordinal);
            int stagger = ensure.IndexOf("(\"DdStaggerEnemy\", RPC_StaggerEnemy)", StringComparison.Ordinal);
            int done = ensure.IndexOf("s_worldRpcsRegistered = true;", StringComparison.Ordinal);
            Assert.True(tint > 0 && slow > tint && stun > slow && stagger > stun && done > stagger,
                "3 条新 RPC 必须追加在 RpcDamageNumberTint 之后、置标志之前，不打乱既有行序");
        }

        // ============================================================================================
        // ⑬ ZDO 写点唯一（都在各自 Write*Zdo 方法体内）
        // ============================================================================================

        [Fact]
        public void Lock13_ZdoWritePoints_AreUnique_PerWriteMethod()
        {
            string coop = Code(CoopFile);

            Assert.Equal(1, CountOf(coop, "zdo.Set(EnemyDebuffSyncRules.SlowPctKey,"));
            Assert.Equal(1, CountOf(coop, "zdo.Set(EnemyDebuffSyncRules.SlowUntilKey,"));
            Assert.Equal(1, CountOf(coop, "zdo.Set(EnemyDebuffSyncRules.AttackSlowPctKey,"));
            Assert.Equal(1, CountOf(coop, "zdo.Set(EnemyDebuffSyncRules.AttackSlowUntilKey,"));
            Assert.Equal(1, CountOf(coop, "zdo.Set(EnemyDebuffSyncRules.StunUntilKey,"));

            string slowZdo = SourceLockKit.ExtractMethodBody(coop, "private static void WriteSlowZdo(");
            Assert.Contains("zdo.Set(EnemyDebuffSyncRules.SlowPctKey,", slowZdo);
            Assert.Contains("zdo.Set(EnemyDebuffSyncRules.SlowUntilKey,", slowZdo);

            string atSlowZdo = SourceLockKit.ExtractMethodBody(coop, "private static void WriteAttackSlowZdo(");
            Assert.Contains("zdo.Set(EnemyDebuffSyncRules.AttackSlowPctKey,", atSlowZdo);
            Assert.Contains("zdo.Set(EnemyDebuffSyncRules.AttackSlowUntilKey,", atSlowZdo);

            string stunZdo = SourceLockKit.ExtractMethodBody(coop, "private static void WriteStunZdo(");
            Assert.Contains("zdo.Set(EnemyDebuffSyncRules.StunUntilKey,", stunZdo);

            // G-4：WriteAttackSlowZdo 的调用点恰 2 处（RPC_DebuffEnemy 体 1 + RouteEnemyDebuff 体 1）
            string rpcDebuff = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_DebuffEnemy(");
            string routeDebuff = SourceLockKit.ExtractMethodBody(coop, "public static void RouteEnemyDebuff(");
            Assert.Equal(1, CountOf(rpcDebuff, "WriteAttackSlowZdo("));
            Assert.Equal(1, CountOf(routeDebuff, "WriteAttackSlowZdo("));
        }

        // ============================================================================================
        // ⑭ ZDO 读点唯一 + 必须走 Core 单源
        // ============================================================================================

        [Fact]
        public void Lock14_ZdoReadPoints_AreUnique_AndGoThroughCoreRules()
        {
            string buffs = Code(BuffsFile);
            Assert.Equal(1, CountOf(buffs, "GetFloat(EnemyDebuffSyncRules.SlowPctKey,"));
            Assert.Equal(1, CountOf(buffs, "GetFloat(EnemyDebuffSyncRules.SlowUntilKey,"));
            Assert.Equal(1, CountOf(buffs, "GetFloat(EnemyDebuffSyncRules.AttackSlowPctKey,"));
            Assert.Equal(1, CountOf(buffs, "GetFloat(EnemyDebuffSyncRules.AttackSlowUntilKey,"));

            string slowPctOf = SourceLockKit.ExtractMethodBody(buffs, "public static float SlowPctOf(Character c)");
            Assert.Contains("EnemyDebuffSyncRules.ReadActivePct(", slowPctOf);
            Assert.Contains("GetFloat(EnemyDebuffSyncRules.SlowPctKey,", slowPctOf);
            Assert.Contains("GetFloat(EnemyDebuffSyncRules.SlowUntilKey,", slowPctOf);
            // 不得保留 sem == null 早退（否则 ZDO 兜底读不到）
            Assert.DoesNotContain("if (sem == null) return 0f;", slowPctOf);

            string atSlowPct = SourceLockKit.ExtractMethodBody(buffs, "public static float GetActiveSlowPct(Character c)");
            Assert.Contains("EnemyDebuffSyncRules.ReadActivePct(", atSlowPct);
            Assert.Contains("GetFloat(EnemyDebuffSyncRules.AttackSlowPctKey,", atSlowPct);
            Assert.Contains("GetFloat(EnemyDebuffSyncRules.AttackSlowUntilKey,", atSlowPct);

            string taunt = Code(TauntFile);
            Assert.Equal(1, CountOf(taunt, "GetFloat(EnemyDebuffSyncRules.StunUntilKey,"));
            string crossEnd = SourceLockKit.ExtractMethodBody(taunt, "public static bool IsStunnedCrossEnd(Character target)");
            Assert.Contains("EnemyDebuffSyncRules.IsActive(", crossEnd);
            Assert.Contains("GetFloat(EnemyDebuffSyncRules.StunUntilKey,", crossEnd);
        }

        // ============================================================================================
        // ⑮ ApplySlow 分流形制（G-5）
        // ============================================================================================

        [Fact]
        public void Lock15_ApplySlow_SplitsByOwnership_AndFallbackWarns()
        {
            string buffs = Code(BuffsFile);
            string apply = SourceLockKit.ExtractMethodBody(buffs, "public static void ApplySlow(Character c, float slowPct, float seconds)");
            Assert.Contains("CoopSyncManager.RouteEnemySlow(", apply);
            Assert.Contains("ApplySlowLocal(", apply);
            Assert.Contains("ApplyAttackSlow(", apply);
            Assert.Contains("SkillControlDurationCaps.ClampSlow(", apply);
            Assert.Contains("nv.IsOwner()", apply);

            string local = SourceLockKit.ExtractMethodBody(buffs, "internal static void ApplySlowLocal(");
            Assert.Contains("sem.AddStatusEffect(hash, true, encodedLevel, dur, 0)", local);
            Assert.Contains("WarnSlowSeUnregisteredOnce()", local);
            // 防递归/防环：ApplySlowLocal 不得再路由
            Assert.DoesNotContain("RouteEnemySlow(", local);

            string warn = SourceLockKit.ExtractMethodBody(buffs, "private static void WarnSlowSeUnregisteredOnce()");
            Assert.Contains("DouluoPlugin.Log.LogWarning(", warn);

            // RPC 处理器只调 ApplySlowLocal（不回头调 ApplySlow 递归）
            string coop = Code(CoopFile);
            string rpcSlow = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_SlowEnemy(");
            Assert.Contains("DdEnemyDebuffs.ApplySlowLocal(", rpcSlow);
            Assert.DoesNotContain("DdEnemyDebuffs.ApplySlow(", rpcSlow);
        }

        // ============================================================================================
        // ⑯ stun 形制（G-1）
        // ============================================================================================

        [Fact]
        public void Lock16_Stun_LocalSimGate_Route_SnapshotRead_CleanWritePoint()
        {
            string taunt = Code(TauntFile);
            string apply = SourceLockKit.ExtractMethodBody(taunt, "public static bool Apply(Character target, Vector3 staggerDir, float durationSeconds)");
            Assert.Contains("CoopSyncManager.RouteEnemyStun(", apply);
            Assert.Contains("IsOwner()", apply);
            Assert.Equal(1, CountOf(taunt, "target.Stagger(staggerDir)"));

            string buffs = Code(BuffsFile);
            string snapshot = SourceLockKit.ExtractMethodBody(buffs, "public static TargetDebuffState Snapshot(Character c)");
            Assert.Contains("DdEnemyStun.IsStunnedCrossEnd(c)", snapshot);
            Assert.DoesNotContain("DdEnemyStun.IsStunned(", snapshot);

            // WriteStunZdo 恰 2 处（定义 + RouteEnemyStun 内 1 次调用）——防处理器里再写一份
            string coop = Code(CoopFile);
            Assert.Equal(2, CountOf(coop, "WriteStunZdo("));
            string routeStun = SourceLockKit.ExtractMethodBody(coop, "public static void RouteEnemyStun(");
            Assert.Equal(1, CountOf(routeStun, "WriteStunZdo("));
            string rpcStun = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_StunEnemy(");
            Assert.DoesNotContain("WriteStunZdo(", rpcStun);
            Assert.Contains("DdEnemyStun.Apply(", rpcStun);
        }

        // ============================================================================================
        // ⑰ stagger_flat 形制（G-1 · 方案 S-2）
        // ============================================================================================

        [Fact]
        public void Lock17_StaggerFlat_S2_RoutesAtExecutor_AndRpcInvokesLocalOnly()
        {
            string executor = Code(ExecutorFile);
            Assert.Equal(0, CountOf(executor, "DdStaggerRuntime.AddPoints("));
            Assert.Equal(1, CountOf(executor, "CoopSyncManager.RouteEnemyStagger("));

            string coop = Code(CoopFile);
            string route = SourceLockKit.ExtractMethodBody(coop, "public static void RouteEnemyStagger(");
            Assert.Contains("\"DdStaggerEnemy\"", route);
            Assert.Contains("DdStaggerRuntime.AddPoints(", route);

            string rpc = SourceLockKit.ExtractMethodBody(coop, "private static void RPC_StaggerEnemy(");
            Assert.Contains("DdStaggerRuntime.InvokeLocal(", rpc);
            Assert.DoesNotContain("DdStaggerRuntime.AddPoints(", rpc);
            Assert.Contains("SkillParamRules.MaxStaggerFlatPoints", rpc);

            string stagger = Code(StaggerFile);
            string addPoints = SourceLockKit.ExtractMethodBody(stagger, "public static bool AddPoints(Character target, float points, Vector3 dir)");
            Assert.Contains("return InvokeLocal(", addPoints);
            string invokeLocal = SourceLockKit.ExtractMethodBody(stagger, "public static bool InvokeLocal(Character target, float points, Vector3 dir)");
            Assert.Contains("AddStaggerDamageMethod.Invoke(", invokeLocal);
            // 反射单源仍在本文件恰 1 次
            Assert.Equal(1, CountOf(stagger, "AddStaggerDamageMethod.Invoke("));
        }

        // ============================================================================================
        // ⑱ 防字面 0L 发包 + 新 catch 一律带 LogWarning
        // ============================================================================================

        [Fact]
        public void Lock18_NoLiteral0LInvoke_AndEveryNewCatchLogsWarning()
        {
            string coop = Code(CoopFile);
            Assert.DoesNotContain("InvokeRoutedRPC(0L", coop);

            string[] loggingBodies =
            {
                "private static void RPC_SlowEnemy(",
                "private static void RPC_StunEnemy(",
                "private static void RPC_StaggerEnemy(",
                "public static bool RouteEnemySlow(",
                "public static void RouteEnemyStun(",
                "public static void RouteEnemyStagger("
            };
            foreach (string sig in loggingBodies)
            {
                string body = SourceLockKit.ExtractMethodBody(coop, sig);
                Assert.DoesNotContain("InvokeRoutedRPC(0L", body);
                Assert.Contains("catch (Exception e)", body);
                Assert.Contains("DouluoPlugin.Log.LogWarning(", body);
            }
        }

        // ============================================================================================
        // ⑲ 旧件未动
        // ============================================================================================

        [Fact]
        public void Lock19_ExistingRpcsAndZdoKeysUntouched()
        {
            string coop = Code(CoopFile);
            Assert.Equal(1, CountOf(coop, "Register<ZDOID, float, float, float, float>(\"DdDebuffEnemy\", RPC_DebuffEnemy)"));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_vuln\","));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_vuln_until\","));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_break\","));
            Assert.Equal(1, CountOf(coop, "zdo.Set(\"dd_debuff_root\","));
            // RouteEnemyDebuff 的 Lock09 四片段仍在（ArmorBreakRulesTests.Lock09 同判，这里独立复核一次）
            string routeDebuff = SourceLockKit.ExtractMethodBody(coop, "public static void RouteEnemyDebuff(");
            foreach (string snippet in new[] { "!nv.IsOwner()", "InvokeRoutedRPC(owner,", "nv.GetZDO().GetOwner()", "nv.IsOwner()" })
            {
                Assert.Contains(snippet, routeDebuff);
            }
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        private static string Code(string relPath)
        {
            return SourceLockKit.StripComments(Read(relPath));
        }

        private static string Read(string path, [CallerFilePath] string testFile = "")
        {
            string dir = System.IO.Path.GetDirectoryName(testFile);
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir ?? ".", ".."));
            string full = System.IO.Path.Combine(root, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Assert.True(System.IO.File.Exists(full), "找不到源码：" + full);
            return System.IO.File.ReadAllText(full);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }
    }
}
