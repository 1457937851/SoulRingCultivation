using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 缺陷 2（联机视觉）：武魂真身「真身攻击模板」路径（P2，22 只兽用怪物原版招）远端施法动作同步。
    /// 判定单源在 Core（TrueFormAttackAnimRules），本类锁两件事：
    ///   ① Core 守卫规则真值表（动画名白名单 / 发送守卫四布尔）；
    ///   ② 宿主接线：新 RPC DdTrueFormAttackAnim 注册恰 1 处、发送端只在 TryExecute 成功之后恰 1 处、
    ///      接收端走 TriggerForRemoteCast 成对入口且守卫按序 + catch 有直接 LogWarning；
    ///      旧的 SendTrueBodyCastVisual 红线（TrueBodyInput 恰 2 处、Tick 无）保持原样。
    /// </summary>
    public sealed class TrueFormAttackAnimDefect2Tests
    {
        private const string Coop = "src/CoopSyncManager.cs";
        private const string Input = "src/TrueBodyInput.cs";
        private const string Runtime = "src/BeastAttackRuntime.cs";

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
        // ① Core：动画名白名单
        // ============================================================================================

        [Fact]
        public void Core_IsValidAnimName_AcceptsRealAttackTriggerNames()
        {
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName("spawn"));
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName("attack_claw_left"));
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName("attack_chain_slamL_double"));
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName("attack_slash4"));
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName("Attack_A1"));
            // 恰好等于长度上限仍合法
            Assert.True(TrueFormAttackAnimRules.IsValidAnimName(new string('a', TrueFormAttackAnimRules.MaxAnimNameLength)));
            Assert.Equal(64, TrueFormAttackAnimRules.MaxAnimNameLength);
        }

        [Fact]
        public void Core_IsValidAnimName_RejectsEmptyOverlongAndIllegalChars()
        {
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName(null));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName(""));
            // 超长 1 字符即拒
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName(new string('a', TrueFormAttackAnimRules.MaxAnimNameLength + 1)));
            // 空白 / 标点 / 路径分隔符 / 非 ASCII 一律拒
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack claw"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack-claw"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack/claw"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack.claw"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack\"claw"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("攻击"));
            Assert.False(TrueFormAttackAnimRules.IsValidAnimName("attack\nclaw"));
        }

        // ============================================================================================
        // ② Core：发送守卫四布尔真值表
        // ============================================================================================

        [Fact]
        public void Core_ShouldSend_RequiresAllFourConditions()
        {
            Assert.True(TrueFormAttackAnimRules.ShouldSend("attack_claw_left", true, true, true));
            // 动画名不合法
            Assert.False(TrueFormAttackAnimRules.ShouldSend("", true, true, true));
            Assert.False(TrueFormAttackAnimRules.ShouldSend(null, true, true, true));
            Assert.False(TrueFormAttackAnimRules.ShouldSend(new string('a', 65), true, true, true));
            Assert.False(TrueFormAttackAnimRules.ShouldSend("attack claw", true, true, true));
            // 非本地玩家
            Assert.False(TrueFormAttackAnimRules.ShouldSend("attack_claw_left", false, true, true));
            // 单机无 peer
            Assert.False(TrueFormAttackAnimRules.ShouldSend("attack_claw_left", true, false, true));
            // ZDOID 无效
            Assert.False(TrueFormAttackAnimRules.ShouldSend("attack_claw_left", true, true, false));
        }

        [Fact]
        public void CoreRulesFile_IsZeroUnity()
        {
            string core = SourceLockKit.StripComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "TrueFormAttackAnimRules.cs")));
            Assert.DoesNotContain("UnityEngine", core);
            Assert.DoesNotContain("using Unity", core);
            Assert.DoesNotContain("\"dd_", core);
            Assert.DoesNotContain("ZDO", core);
            Assert.DoesNotContain("Register<", core);
            Assert.DoesNotContain("new ZPackage()", core);
        }

        // ============================================================================================
        // ③ 宿主：新 RPC 常量与注册恰 1 处
        // ============================================================================================

        [Fact]
        public void Host_RpcConstantAndRegistration_ExactlyOnce()
        {
            string coop = Read(Coop);
            Assert.Contains("public const string RpcTrueFormAttackAnim = \"DdTrueFormAttackAnim\";", coop);
            Assert.Equal(1, CountOf(coop, "Register<ZDOID, string>(RpcTrueFormAttackAnim, RPC_TrueFormAttackAnim)"));
            string ensure = MethodBody(Coop, "public static void EnsureWorldRpcs()");
            Assert.NotEmpty(ensure);
            Assert.Equal(1, CountOf(ensure, "Register<ZDOID, string>(RpcTrueFormAttackAnim, RPC_TrueFormAttackAnim)"));
        }

        // ============================================================================================
        // ④ 发送端：走 Core 守卫，只在 TryExecute 成功后恰 1 处
        // ============================================================================================

        [Fact]
        public void Host_Sender_UsesCoreGuardAndSingleInvoke()
        {
            string send = MethodBody(Coop, "public static void SendTrueFormAttackAnim(Player caster, string anim)");
            Assert.NotEmpty(send);

            Assert.Contains("TrueFormAttackAnimRules.ShouldSend(", send);
            Assert.Equal(1, CountOf(send, "InvokeRoutedRPC(ZRoutedRpc.Everybody, RpcTrueFormAttackAnim, caster.GetZDOID(), anim)"));
            // 不得借道 C2 / Ex 包
            Assert.DoesNotContain("DdSkillCastVisual", send);
            Assert.DoesNotContain("SendSkillCastVisualEx", send);
            Assert.DoesNotContain("new ZPackage()", send);
            // Gate b：catch 体内必须有直接的 LogWarning
            Assert.Contains("DouluoPlugin.Log.LogWarning(", send);
        }

        [Fact]
        public void Host_TemplateCallSite_SendsExactlyOnceAfterTryExecuteSuccess()
        {
            string body = MethodBody(Input,
                "private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)");
            Assert.NotEmpty(body);

            Assert.Equal(1, CountOf(body, "SendTrueFormAttackAnim"));
            int execAt = body.IndexOf("if (!BeastAttackRuntime.TryExecute(player, soul.SoulId, slotIndex, out string animTrigger)) return false;", StringComparison.Ordinal);
            int sendAt = body.IndexOf("SendTrueFormAttackAnim", StringComparison.Ordinal);
            int retTrueAt = body.IndexOf("return true;", StringComparison.Ordinal);
            Assert.True(execAt > 0, "TryExecute 成功判定必须存在且带 out 动画名");
            Assert.True(retTrueAt > execAt, "成功 return true 必须在 TryExecute 之后");
            Assert.True(sendAt > execAt, "发送点必须在 TryExecute 成功判定之后（失败早退分支不发）");
            Assert.True(sendAt < retTrueAt, "发送点必须在成功 return true 之前");

            // 整文件恰 1 处；Tick 里不得出现（与 C2 红线同口径）
            string all = Read(Input);
            Assert.Equal(1, CountOf(all, "SendTrueFormAttackAnim"));
            string tick = MethodBody(Input, "public static void Tick(Player player, SoulState soul)");
            Assert.DoesNotContain("SendTrueFormAttackAnim", tick);

            // 旧 C2 通道红线保持原样：SendTrueBodyCastVisual 仍恰 2 处且 Tick 无
            Assert.Equal(2, CountOf(all, "SendTrueBodyCastVisual"));
            Assert.DoesNotContain("SendTrueBodyCastVisual", tick);
        }

        [Fact]
        public void Host_TryExecute_ExposesActualAnimNameOnlyOnSuccess()
        {
            string runtime = Read(Runtime);
            Assert.Contains("public static bool TryExecute(Player player, string soulId, int slotIndex, out string animTrigger)", runtime);
            string body = MethodBody(Runtime, "public static bool TryExecute(Player player, string soulId, int slotIndex, out string animTrigger)");
            Assert.NotEmpty(body);
            // 开头先置空串（所有失败早退恒返回空串）
            int headAt = body.IndexOf("animTrigger = \"\";", StringComparison.Ordinal);
            int firstReturn = body.IndexOf("return false;", StringComparison.Ordinal);
            Assert.True(headAt >= 0 && firstReturn > headAt, "方法开头必须先置空串，失败分支才恒为空");
            // 只在排上后的 return true 之前赋值实际动画名
            int assignAt = body.IndexOf("animTrigger = anim;", StringComparison.Ordinal);
            int retTrueAt = body.IndexOf("return true;", StringComparison.Ordinal);
            Assert.True(assignAt > 0, "必须在成功前把实际动画名交给调用方");
            Assert.True(retTrueAt > assignAt, "动画名赋值必须在 return true 之前");
            Assert.Equal(1, CountOf(body, "animTrigger = anim;"));
        }

        // ============================================================================================
        // ⑤ 接收端：守卫按序 + 走 TriggerForRemoteCast 成对入口 + catch 直接 LogWarning
        // ============================================================================================

        [Fact]
        public void Host_Receiver_GuardsInOrderAndUsesPairedRemoteEntry()
        {
            string rpc = MethodBody(Coop, "private static void RPC_TrueFormAttackAnim(long sender, ZDOID casterId, string anim)");
            Assert.NotEmpty(rpc);

            int sceneAt = rpc.IndexOf("ZNetScene.instance == null || casterId.IsNone()", StringComparison.Ordinal);
            int findAt = rpc.IndexOf("ZNetScene.instance.FindInstance(casterId)", StringComparison.Ordinal);
            int deadAt = rpc.IndexOf("caster == null || caster.IsDead()", StringComparison.Ordinal);
            int selfAt = rpc.IndexOf("caster == Player.m_localPlayer", StringComparison.Ordinal);
            int validAt = rpc.IndexOf("TrueFormAttackAnimRules.IsValidAnimName(anim)", StringComparison.Ordinal);
            int playAt = rpc.IndexOf("DdTrueFormAnimDriver.TriggerForRemoteCast(caster, anim)", StringComparison.Ordinal);

            Assert.True(sceneAt > 0, "缺 ZNetScene/casterId 守卫");
            Assert.True(findAt > sceneAt, "FindInstance 必须在空场景/None 守卫之后");
            Assert.True(deadAt > findAt, "取 Player + 死亡守卫必须在 FindInstance 之后");
            Assert.True(selfAt > deadAt, "本地玩家跳过必须在死亡守卫之后");
            Assert.True(validAt > selfAt, "动画名校验必须在自我跳过之后（避免为自收包白校验）");
            Assert.True(playAt > validAt, "TriggerForRemoteCast 必须在数据校验之后");

            // 实例找不到要 LogInfo 后 return（照既有风格）
            Assert.Contains("DouluoPlugin.Log.LogInfo(", rpc);
            // 合法静默路径只进 Debug
            Assert.Contains("DouluoPlugin.Log.LogDebug(", rpc);
            // 必须走成对入口；不得自己拼 TryPlayCastTrigger + SuppressRotation，也不得用本地源入口
            Assert.Equal(1, CountOf(rpc, "DdTrueFormAnimDriver.TriggerForRemoteCast(caster, anim)"));
            Assert.DoesNotContain("TryPlayCastTrigger", rpc);
            Assert.DoesNotContain(".SuppressRotation(", rpc);
            Assert.DoesNotContain("TriggerForSource(", rpc);
            Assert.DoesNotContain("TrueFormCastRuntime", rpc);
            // Gate b：catch 体内必须有直接的 LogWarning
            Assert.Contains("DouluoPlugin.Log.LogWarning(\"[Coop] RPC_TrueFormAttackAnim failed: \"", rpc);
        }
    }
}
