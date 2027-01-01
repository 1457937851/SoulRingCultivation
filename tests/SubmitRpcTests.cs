using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// v3.2 第 6 步（投稿 RPC + 自动入池 + 房主下架）契约测试。
    /// 覆盖：投稿载荷往返与尺寸护栏 / 空册·快照禁施放禁获取判定（SkillRegistryPlayRules）/
    ///       下架移除纯函数（TryRemove + def_version++）/ RegistryMissing 失败码尾追加 /
    ///       宿主源码锁（投稿治理链顺序、下架链路、快照重建点、RPC 注册链末位、施放/获取门禁接线）。
    /// 传输层（ZRoutedRpc 收发）离线不可测的部分走源码锁（13a 同范式）。
    /// </summary>
    public sealed class SubmitRpcTests
    {
        private static readonly Encoding s_utf8 = new UTF8Encoding(false);

        // ============================================================================================
        // 定义构造助手
        // ============================================================================================

        private static SkillDefV3 Def(string id, string name = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, Name = name ?? id };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1";
            return def;
        }

        // ============================================================================================
        // A. 投稿载荷往返（SkillRegistrySubmitRules）
        // ============================================================================================

        [Fact]
        public void SubmitPayload_SerializeThenValidate_RoundTrips()
        {
            var def = Def("CUST_SUB_A", "投稿往返");
            def.Author = "尘";
            string json = SkillDefV3Json.Serialize(def);

            SkillDefV3 parsed;
            string error;
            Assert.True(SkillRegistrySubmitRules.TryValidatePayload(json, out parsed, out error), "合法载荷必须通过：" + (error ?? ""));
            Assert.Equal("CUST_SUB_A", parsed.SkillId);
            Assert.Equal("投稿往返", parsed.Name);
            Assert.Equal("尘", parsed.Author);
            Assert.Single(parsed.Payloads);
        }

        [Fact]
        public void SubmitPayload_RejectsEmptyOrBadJson()
        {
            SkillDefV3 parsed;
            string error;
            Assert.False(SkillRegistrySubmitRules.TryValidatePayload(null, out parsed, out error));
            Assert.False(SkillRegistrySubmitRules.TryValidatePayload("", out parsed, out error));
            Assert.False(SkillRegistrySubmitRules.TryValidatePayload("{not json", out parsed, out error));
            Assert.False(string.IsNullOrEmpty(error), "解析失败必须带人话错误");
        }

        [Fact]
        public void SubmitPayload_RejectsOversizedJson()
        {
            var def = Def("CUST_SUB_BIG");
            def.DisplayDesc = new string('说', 6000); // 中文 3 字节/字 → 远超 16KB
            string json = SkillDefV3Json.Serialize(def);

            SkillDefV3 parsed;
            string error;
            Assert.False(SkillRegistrySubmitRules.TryValidatePayload(json, out parsed, out error),
                "超 16KB 载荷必须拒（与 13a 定义拉取同一上限）");
            Assert.Contains("超上限", error);
        }

        [Fact]
        public void SubmitPayload_RejectsMissingSkillId()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "" };
            string json = SkillDefV3Json.Serialize(def);

            SkillDefV3 parsed;
            string error;
            Assert.False(SkillRegistrySubmitRules.TryValidatePayload(json, out parsed, out error));
            Assert.Contains("skill_id", error);
        }

        [Fact]
        public void SubmitKinds_AreDistinct()
        {
            Assert.NotEqual(SkillRegistrySubmitRules.KindSubmitRequest, SkillRegistrySubmitRules.KindSubmitAccepted);
            Assert.NotEqual(SkillRegistrySubmitRules.KindSubmitRequest, SkillRegistrySubmitRules.KindSubmitRejected);
            Assert.NotEqual(SkillRegistrySubmitRules.KindSubmitAccepted, SkillRegistrySubmitRules.KindSubmitRejected);
        }

        // ============================================================================================
        // B. 空册/快照禁施放禁获取判定（SkillRegistryPlayRules，§7.1）
        // ============================================================================================

        [Fact]
        public void PlayRules_NullSnapshot_AllowsAll()
        {
            // 快照 null = 单机/联机首同步完成前 → 本地定义库权威，一律放行（现状零回归）
            Assert.True(SkillRegistryPlayRules.IsPlayable("CUST_X", null));
            Assert.True(SkillRegistryPlayRules.IsPlayable("", null));

            var defs = new List<SkillDefV3> { Def("CUST_A"), Def("CUST_B") };
            var filtered = SkillRegistryPlayRules.FilterDefsBySnapshot(defs, null);
            Assert.Equal(2, filtered.Count);
        }

        [Fact]
        public void PlayRules_EmptySnapshot_ForbidsAll()
        {
            // 服务器空册 = 空集合（≠null）→ 自定义技能不可施放/不参与获取（本地作品保留只读）
            var empty = new HashSet<string>(StringComparer.Ordinal);
            Assert.False(SkillRegistryPlayRules.IsPlayable("CUST_X", empty));

            var defs = new List<SkillDefV3> { Def("CUST_A"), Def("CUST_B") };
            var filtered = SkillRegistryPlayRules.FilterDefsBySnapshot(defs, empty);
            Assert.Empty(filtered);
        }

        [Fact]
        public void PlayRules_SnapshotMembership_GatesPlayAndFilter()
        {
            var snapshot = new HashSet<string>(StringComparer.Ordinal) { "CUST_A", "CUST_C" };
            Assert.True(SkillRegistryPlayRules.IsPlayable("CUST_A", snapshot));
            Assert.False(SkillRegistryPlayRules.IsPlayable("CUST_B", snapshot)); // 本地私有/已下架

            var defs = new List<SkillDefV3> { Def("CUST_A"), Def("CUST_B"), Def("CUST_C"), null };
            var filtered = SkillRegistryPlayRules.FilterDefsBySnapshot(defs, snapshot);
            Assert.Equal(2, filtered.Count);
            Assert.Equal("CUST_A", filtered[0].SkillId);
            Assert.Equal("CUST_C", filtered[1].SkillId);
            // 过滤不改输入集合
            Assert.Equal(4, defs.Count);
        }

        // ============================================================================================
        // C. 房主下架移除（SkillRegistryWriteRules.TryRemove）
        // ============================================================================================

        [Fact]
        public void TryRemove_RemovesAndBumpsVersion()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A", "旧"), Def("CUST_B") };
            int version = 3;

            var status = SkillRegistryWriteRules.TryRemove(defs, "CUST_A", ref version);
            Assert.Equal(SkillRegistryRemoveStatus.Removed, status);
            Assert.Single(defs);
            Assert.Equal("CUST_B", defs[0].SkillId);
            Assert.Equal(4, version);
        }

        [Fact]
        public void TryRemove_MissingOrInvalid_NoBump()
        {
            var defs = new List<SkillDefV3> { Def("CUST_A") };
            int version = 5;

            Assert.Equal(SkillRegistryRemoveStatus.NotFound, SkillRegistryWriteRules.TryRemove(defs, "CUST_ZZZ", ref version));
            Assert.Equal(SkillRegistryRemoveStatus.Invalid, SkillRegistryWriteRules.TryRemove(defs, "", ref version));
            Assert.Equal(SkillRegistryRemoveStatus.Invalid, SkillRegistryWriteRules.TryRemove(null, "CUST_A", ref version));
            Assert.Equal(5, version); // 未变不 bump
            Assert.Single(defs);
        }

        // ============================================================================================
        // D. 失败码：RegistryMissing 尾追加（不改旧值，SoulBudget=22 口径先例）
        // ============================================================================================

        [Fact]
        public void FailureCode_RegistryMissing_TailAppendedAndDescriptive()
        {
            // 尾追加契约：新码必须紧接 SoulBudget 之后（枚举身份零变化，非换包面）
            Assert.Equal((int)SkillCastFailure.SoulBudget + 1, (int)SkillCastFailure.RegistryMissing);
            Assert.Contains("注册表", SkillCastFailureRules.Describe(SkillCastFailure.RegistryMissing, null));
            Assert.False(SkillCastFailureRules.WantsSound(SkillCastFailure.RegistryMissing), "信息性拒绝不响");
        }

        [Fact]
        public void FailureCode_P2P4_StillDescriptive()
        {
            // P2-4 三码人话不因注释更新漂移（消费点口径见宿主源码锁）
            Assert.Contains("频繁", SkillCastFailureRules.Describe(SkillCastFailure.RateLimited, null));
            Assert.Contains("拒绝", SkillCastFailureRules.Describe(SkillCastFailure.ConsentDeclined, null));
            Assert.Contains("拒绝", SkillCastFailureRules.Describe(SkillCastFailure.RegistryRejected, null));
        }

        // ============================================================================================
        // E. 宿主源码锁（传输层离线不可测面，13a 同范式）
        // ============================================================================================

        [Fact]
        public void Runtime_SubmitHandler_ChainOrderAndP2P4Codes()
        {
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int start = runtime.IndexOf("private static void HandleSubmitRequest", StringComparison.Ordinal);
            Assert.True(start >= 0, "HandleSubmitRequest 不见了");
            int end = runtime.IndexOf("private static void SendSubmitRejected", start, StringComparison.Ordinal);
            Assert.True(end > start, "HandleSubmitRequest 边界定位失败");
            string body = runtime.Substring(start, end - start);

            // 来源校验：sender 必须是已连接 peer + 服务器侧署名
            Assert.Contains("ZNet.instance.GetPeer(sender)", body);
            Assert.Contains("def.Author = playerName", body);

            // R1（写门单源）：载荷解析后即委托写门核心管线（限速/治理闸/入册不在投稿链再写一份）
            int payload = body.IndexOf("TryValidatePayload", StringComparison.Ordinal);
            int pipeline = body.IndexOf("SkillRegistryWriteService.TryWriteThroughGovernance", StringComparison.Ordinal);
            Assert.True(payload >= 0 && pipeline > payload, "投稿链必须：载荷解析 → 委托写门核心管线");
            Assert.DoesNotContain("SkillRateLimitRules.Admit", body);
            Assert.DoesNotContain("SkillGovernanceRules.Evaluate", body);
            Assert.DoesNotContain("ComposeRejectMessage", body);
            Assert.DoesNotContain("CommitServerWrite(def)", body);

            // P2-4 消费点：限速与治理拒绝的审计 result 字段 = 枚举名（可机读）
            Assert.Contains("SkillCastFailure.RateLimited.ToString()", body);
            Assert.Contains("SkillCastFailure.RegistryRejected.ToString()", body);
        }

        [Fact]
        public void Runtime_WriteService_SinglePipelineSource()
        {
            // R1：写门核心管线单源（SkillRegistryWriteService 内恰一份限速/治理/入册/本地库写回；投稿链只能委托）
            string write = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistryWriteService.cs"));
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));

            Assert.Equal(1, CountOf(write, "SkillRateLimitRules.Admit"));
            Assert.Equal(1, CountOf(write, "SkillGovernanceRules.Evaluate("));
            Assert.Equal(1, CountOf(write, "SkillGovernanceRules.ComposeRejectMessage"));
            Assert.Equal(1, CountOf(write, "CommitServerWrite(def)"));
            Assert.Equal(1, CountOf(write, "public static void ApplyLocalLibraryChange"));
            Assert.Equal(1, CountOf(write, "ApplyLocalLibraryChange(\"写回本地定义库\""));

            // 管线内顺序：限速 → 治理闸 → 入册 → 本地库写回（防先入册后审）
            int admit = write.IndexOf("SkillRateLimitRules.Admit", StringComparison.Ordinal);
            int evaluate = write.IndexOf("SkillGovernanceRules.Evaluate(", StringComparison.Ordinal);
            int commit = write.IndexOf("CommitServerWrite(def)", StringComparison.Ordinal);
            int apply = write.IndexOf("ApplyLocalLibraryChange(\"写回本地定义库\"", StringComparison.Ordinal);
            Assert.True(admit >= 0 && evaluate > admit && commit > evaluate && apply > commit,
                "写门管线顺序必须：限速 → 治理闸 → 入册 → 本地库写回");

            // 收口函数内部顺序：mutate → Reload → ReloadCustomDefinitions
            int helperStart = write.IndexOf("public static void ApplyLocalLibraryChange", StringComparison.Ordinal);
            int helperEnd = write.IndexOf("public static bool TryWriteDefinition", helperStart, StringComparison.Ordinal);
            Assert.True(helperEnd > helperStart, "ApplyLocalLibraryChange 边界定位失败");
            string helper = write.Substring(helperStart, helperEnd - helperStart);
            int mutate = helper.IndexOf("mutate();", StringComparison.Ordinal);
            int reload = helper.IndexOf("SkillForgeLibraryStore.Reload();", StringComparison.Ordinal);
            int consumers = helper.IndexOf("SkillSystem.ReloadCustomDefinitions();", StringComparison.Ordinal);
            Assert.True(mutate >= 0 && reload > mutate && consumers > reload,
                "本地库变更收口必须：mutate → Reload → ReloadCustomDefinitions");

            // 宿主侧零再分叉：投稿链/下架链不再各自重写治理闸/入册/本地库三连
            Assert.DoesNotContain("SkillGovernanceRules.Evaluate", runtime);
            Assert.DoesNotContain("ComposeRejectMessage", runtime);
            Assert.DoesNotContain("SkillRateLimitRules.Admit", runtime);
        }

        [Fact]
        public void Runtime_CommitServerRemove_ChainOrder()
        {
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            int start = runtime.IndexOf("public static bool CommitServerRemove", StringComparison.Ordinal);
            Assert.True(start >= 0, "CommitServerRemove 不见了");
            int end = runtime.IndexOf("// 路径 / 客户端戳 / 退出世界重置", start, StringComparison.Ordinal);
            Assert.True(end > start, "CommitServerRemove 边界定位失败");
            string body = runtime.Substring(start, end - start);

            int remove = body.IndexOf("TryRemove", StringComparison.Ordinal);
            int manifest = body.IndexOf("SkillRegistryManifestRules.Build(s_server.Definitions, s_server.DefVersion)", StringComparison.Ordinal);
            int write = body.IndexOf("AtomicWrite", StringComparison.Ordinal);
            int delete = body.IndexOf("SkillForgeLibraryStore.Delete(skillId)", StringComparison.Ordinal);
            int apply = body.IndexOf("SkillRegistryWriteService.ApplyLocalLibraryChange", StringComparison.Ordinal);
            Assert.True(remove >= 0 && manifest > remove && write > manifest,
                "下架顺序必须：TryRemove → 重建清单 → 落盘");
            Assert.True(delete > apply && apply > write,
                "下架后本地库删除与消费面重建必须走写服务同一收口（防三连各写一份）");

            // R2：下架全程审计（与写门同口径：操作人/目标 skill_id/结果机读码），受理审计晚于落盘
            Assert.Contains("DdGovernanceAudit.Log(\"remove_rejected\"", body);
            int auditAccepted = body.IndexOf("DdGovernanceAudit.Log(\"remove_accepted\"", StringComparison.Ordinal);
            Assert.True(auditAccepted > write, "remove_accepted 审计必须在落盘之后（审计与内存态同真）");
            Assert.Contains("SkillRegistryRemoveStatus.Removed.ToString()", body);
        }

        [Fact]
        public void Runtime_SnapshotRebuiltAtManifestAndRegistryChanges()
        {
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));

            // 客户端快照随清单到达重建（晚于 OnManifestReply 状态推进）
            int manifestReply = runtime.IndexOf("s_session.OnManifestReply(manifest, Time.time);", StringComparison.Ordinal);
            int rebuildClient = runtime.IndexOf("RebuildClientSnapshot();", StringComparison.Ordinal);
            Assert.True(manifestReply >= 0 && rebuildClient > manifestReply, "清单到达后必须重建客户端快照");

            // 服务器快照三处维护点：建册 / 写回 / 下架（漏一处即「池与注册表不同步」）
            Assert.Equal(3, CountOf(runtime, "RebuildServerSnapshot();"));

            // 首同步未完成 = 快照 null（本地库权威，启动窗口零回归）
            Assert.Contains("s_playableSnapshot = null; // 首同步未完成", runtime);

            // 播放快照入口存在且客户端/服务器双口径
            Assert.Contains("public static ISet<string> PlayableSnapshot", runtime);
            Assert.Contains("ZNet.instance.IsServer() ? s_serverSnapshot : s_playableSnapshot", runtime);
        }

        [Fact]
        public void Runtime_FailedRecovery_WiredAndFailClosed()
        {
            // R5（§7.1）：首同步 Failed 不再是终态——快照=空集 fail-closed（非本地库权威），周期重拉/主动重拉可恢复
            string runtime = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillRegistrySyncRuntime.cs"));
            string core = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillRegistrySync.cs"));

            // 宿主：Failed 分支把快照置空集（fail-closed），且在 switch 的 Failed case 内
            int failedCase = runtime.IndexOf("case SkillRegistryTickAction.Failed:", StringComparison.Ordinal);
            Assert.True(failedCase >= 0, "Failed case 不见了");
            int failClose = runtime.IndexOf("s_playableSnapshot = new HashSet<string>(StringComparer.Ordinal);", failedCase, StringComparison.Ordinal);
            Assert.True(failClose > failedCase, "Failed 分支必须把快照置空集 fail-closed（不自作主张用本地库）");

            // 宿主：周期重拉接受 Failed（s_failedAt 计时重试）
            Assert.Contains("(s_session.Stage == SkillRegistrySyncStage.Failed", runtime);
            // [规格同步 · mp-client-restrict-relax R6] Failed 重拉改用拆出的 FailedResyncIntervalSeconds（15s；稳态 60s 不动）
            Assert.Contains("&& s_failedAt >= 0f && now - s_failedAt >= FailedResyncIntervalSeconds", runtime);
            // 宿主：主动重拉接受 Failed（投稿受理后即可恢复）
            Assert.Contains("s_session.Stage != SkillRegistrySyncStage.Completed && s_session.Stage != SkillRegistrySyncStage.Failed", runtime);
            // Core：RequestResync 接受 Failed（进行中仍拒）
            Assert.Contains("Stage != SkillRegistrySyncStage.Completed && Stage != SkillRegistrySyncStage.Failed", core);

            // 禁施放链：空快照 → SkillRegistryPlayRules 全部拒绝（空册同语义）
            var empty = new HashSet<string>(StringComparer.Ordinal);
            Assert.False(SkillRegistryPlayRules.IsPlayable("CUST_X", empty));
        }

        [Fact]
        public void Session_Failed_ResyncRestartsAndInProgressProtected()
        {
            // R5：首同步 Failed 可恢复（重开=重新请求清单→清单到达→Completed 重建 ServerManifest）；进行中仍拒半路重置
            var local = new SkillRegistryManifest();
            var session = new SkillRegistrySyncSession(local, 0);
            SkillRegistryPullRequest request;

            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(0f, out request));
            for (int i = 0; i < SkillRegistryLimits.MaxRetriesPerItem + 1; i++) session.OnTransportFailure(1f);
            Assert.Equal(SkillRegistryTickAction.Failed, session.Tick(2f, out request));
            Assert.Equal(SkillRegistrySyncStage.Failed, session.Stage);
            Assert.Equal(SkillRegistryTickAction.Failed, session.Tick(3f, out request)); // 保持 Failed 直至重开

            // 恢复：Failed 可 RequestResync → Idle → 重新请求清单 → 空清单到达 → Completed
            Assert.True(session.RequestResync(local, 0), "Failed 态必须可重开（首同步失败不再整会话终态）");
            Assert.Equal(SkillRegistrySyncStage.Idle, session.Stage);
            Assert.Equal(SkillRegistryTickAction.RequestManifest, session.Tick(4f, out request));
            session.OnManifestReply(new SkillRegistryManifest(), 5f);
            Assert.Equal(SkillRegistrySyncStage.Completed, session.Stage);
            Assert.NotNull(session.ServerManifest);

            // 进行中保护：ManifestPending/Pulling 不允许半路重置
            var s2 = new SkillRegistrySyncSession(local, 0);
            Assert.Equal(SkillRegistryTickAction.RequestManifest, s2.Tick(0f, out request));
            Assert.False(s2.RequestResync(local, 0), "ManifestPending 不得半路重置");
            var server = new SkillRegistryManifest { DefVersion = 1 };
            server.Add(new SkillRegistryEntry("CUST_X", SkillRegistryHash.ComputeDefinitionHash(Def("CUST_X"))));
            s2.OnManifestReply(server, 1f);
            Assert.Equal(SkillRegistrySyncStage.Pulling, s2.Stage);
            Assert.False(s2.RequestResync(local, 0), "Pulling 不得半路重置");
        }

        [Fact]
        public void Coop_SubmitRpcRegisteredAtChainTailAndForwarded()
        {
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));

            // 投稿 RPC 必须经 CoopSyncManager 注册（与既有名单同处，防「注册在别处各写一份」），且链末位追加
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(SkillRegistrySyncRuntime.RpcSubmitName"));
            int submitReg = coop.IndexOf("Register<ZPackage>(SkillRegistrySyncRuntime.RpcSubmitName", StringComparison.Ordinal);
            int stateBitReg = coop.IndexOf("Register<ZPackage>(RpcSkillStateBit", StringComparison.Ordinal);
            Assert.True(submitReg > stateBitReg, "投稿 RPC 必须登记在既有链末位之后（换包边界登记口径）");

            // 回调壳转发（宿主层不直接碰 ZRoutedRpc 签名）
            Assert.Contains("private static void RPC_SkillRegistrySubmit", coop);
            Assert.Contains("SkillRegistrySyncRuntime.OnRpcSubmit(sender, package);", coop);

            // R7：kind 41 保留注记（跳号说明随注册注释与 Core 常量同写，防后人误占）
            Assert.Contains("41 保留", coop);
        }

        [Fact]
        public void SkillSystem_CastGateBeforePlanLookupAndPoolFilterWired()
        {
            string skills = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));

            // 施放门禁：快照判定必须先于执行计划查找（否则落进「数据缺失」错报路径）
            int gate = skills.IndexOf("SkillRegistryPlayRules.IsPlayable(skill.SkillId, registrySnapshot)", StringComparison.Ordinal);
            int plan = skills.IndexOf("SkillPrimitiveRunner.TryGetPlan(skill.SkillId, out v2Plan)", StringComparison.Ordinal);
            Assert.True(gate >= 0 && plan > gate, "施放快照门禁必须先于执行计划查找");
            Assert.Contains("SkillCastFailure.RegistryMissing", skills);

            // 获取门禁：定义库加载后、空库清理分支前接快照过滤。
            // 波 0 · S2 起变量名 = `userDefs`：快照**只作用于用户库**，内置基库在过滤之后才合并（规格 §4.1 顺序铁律）。
            // 「过滤行号 < 合并行号」的更强断言（与「内置永不被快照抹掉」的行为用例）见
            // SkillBaselineWiringLockTests.Lock_MergeSinglePoint_AndOrder / SkillBaselineMergeTests.Merge_SnapshotFiltersUserOnly_BuiltinNeverFiltered。
            // B7（D10）：userDefs 取源改为角色分支（客机只读缓存 / 服务器·单机读本地库）⇒ 锚点改为分流声明行；
            // 判据不变：取源早于快照过滤（快照只滤用户库）。
            int load = skills.IndexOf("var userDefs = clientRole", StringComparison.Ordinal);
            int filter = skills.IndexOf("SkillRegistryPlayRules.FilterDefsBySnapshot(userDefs, SkillRegistrySyncRuntime.PlayableSnapshot)", StringComparison.Ordinal);
            Assert.True(load >= 0 && filter > load, "获取池构建必须先接快照过滤（只滤用户库）");
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
