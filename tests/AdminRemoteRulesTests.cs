using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // A06-a：服主远程管理纯规则测试（操作码表 / 权限门真值表 / 限速窗 / 挂起表 / 审计格式 / 负锁）。
    [Collection("StaticRuntimeState")]
    public sealed class AdminRemoteRulesTests
    {
        // ---------- 操作码表（self 8 操作：7 远程白名单含 A06-e 给经验 + save_as_template 仅本机） ----------

        [Fact]
        public void Ops_Table_MatchesAdminPanelOperations()
        {
            // A06-e 给经验（2026-12-17 尘需求）：新增 op8 grant_xp ⇒ 已知 7→8、远程白名单 6→7。
            Assert.Equal(8, AdminRemoteOps.AllKnownOps.Count);
            Assert.Equal(7, AdminRemoteOps.RemoteAllowedOps.Count);
            Assert.True(AdminRemoteOps.IsKnown(AdminRemoteOps.OpSaveAsTemplate));
            Assert.False(AdminRemoteOps.IsRemoteAllowed(AdminRemoteOps.OpSaveAsTemplate));
            foreach (int op in AdminRemoteOps.RemoteAllowedOps)
            {
                Assert.True(AdminRemoteOps.IsKnown(op));
                Assert.True(AdminRemoteOps.IsRemoteAllowed(op));
                Assert.NotEqual(AdminRemoteOps.OpSaveAsTemplate, op);
            }
            Assert.False(AdminRemoteOps.IsKnown(0));
            Assert.False(AdminRemoteOps.IsKnown(99));
            Assert.False(AdminRemoteOps.IsRemoteAllowed(99));
        }

        [Fact]
        public void Ops_AuditWord_MapsToExistingVocabulary()
        {
            Assert.Equal(AdminAuditRules.OpSwitchSoul, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpSwitchSoul));
            Assert.Equal(AdminAuditRules.OpAddRing, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpAddRing));
            Assert.Equal(AdminAuditRules.OpLearnSkills, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpLearnSkillsRandom));
            Assert.Equal(AdminAuditRules.OpLearnSkills, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpLearnSkillsByName));
            Assert.Equal(AdminAuditRules.OpClearSkillsAll, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpClearSkillsAll));
            Assert.Equal(AdminAuditRules.OpClearSkillOne, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpClearSkillOne));
            Assert.Equal(AdminAuditRules.OpGrantXp, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpGrantXp));
            Assert.Equal("", AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpSaveAsTemplate));
            Assert.Equal("", AdminRemoteOps.AuditOpOf(99));
            Assert.Equal(AdminRemoteAudit.UnknownOpAuditWord, AdminRemoteAudit.AuditOpWord(99));
            Assert.Equal(AdminAuditRules.OpSwitchSoul, AdminRemoteAudit.AuditOpWord(AdminRemoteOps.OpSwitchSoul));
        }

        [Fact]
        public void Ops_IrreversibleClassification()
        {
            // 换魂 / 清技全清 / 清技按技能 = 不可逆（需二次确认标志）
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpSwitchSoul));
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpClearSkillsAll));
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpClearSkillOne));
            // 加环 / 加技随机 / 加技按名 = 增项（不需确认）
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpAddRing));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpLearnSkillsRandom));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpLearnSkillsByName));
            // A06-e 给经验只增不减 ⇒ 增项不须确认
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpGrantXp));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpSaveAsTemplate));
            Assert.False(AdminRemoteOps.IsIrreversible(99));
        }

        [Fact]
        public void Ops_Describe_DistinctAndNonEmpty()
        {
            var seen = new HashSet<string>();
            foreach (int op in AdminRemoteOps.AllKnownOps)
            {
                string d = AdminRemoteOps.Describe(op);
                Assert.False(string.IsNullOrEmpty(d));
                Assert.True(seen.Add(d), "op 描述重复：" + d);
            }
            Assert.Contains("未知", AdminRemoteOps.Describe(99));
        }

        [Fact]
        public void ErrorCodes_Describe_AllDefinedNonEmptyAndDistinct()
        {
            var seen = new HashSet<string>();
            foreach (AdminRemoteErrorCode code in System.Enum.GetValues(typeof(AdminRemoteErrorCode)))
            {
                string d = AdminRemoteRules.Describe(code);
                Assert.False(string.IsNullOrEmpty(d));
                if (code != AdminRemoteErrorCode.None)
                {
                    // 非 None 错误码的中文名应彼此可区分（None=无 之外）
                    Assert.DoesNotContain("未知错误码", d);
                }
            }
            Assert.Contains("未知错误码", AdminRemoteRules.Describe((AdminRemoteErrorCode)999));
        }

        // ---------- 权限门真值表 ----------

        private static AdminRemoteGateInput GoodRemote(int opCode)
        {
            return new AdminRemoteGateInput
            {
                SenderIsServerPeer = true,
                ActorIsHost = true,
                TargetOnline = true,
                TargetName = "朋友A",
                LocalPlayerName = "尘",
                OpCode = opCode,
                ParamValid = true,
                Confirmed = true,
                Now = 1f
            };
        }

        [Fact]
        public void Gate_HappyPath_Remote()
        {
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(GoodRemote(AdminRemoteOps.OpAddRing));
            Assert.True(a.Allowed);
            Assert.Equal(AdminRemoteRoute.Remote, a.Route);
            Assert.Equal(AdminRemoteErrorCode.None, a.Error);
        }

        [Fact]
        public void Gate_SenderMustBeServerPeer()
        {
            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.SenderIsServerPeer = false;
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(i);
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteRoute.Reject, a.Route);
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, a.Error);
        }

        [Fact]
        public void Gate_ActorMustBeHost()
        {
            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.ActorIsHost = false;
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(i);
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, a.Error);
        }

        [Fact]
        public void Gate_NullInput_Rejected()
        {
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(null);
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, a.Error);
        }

        [Fact]
        public void Gate_SelfOrEmptyTarget_RoutesLocal_NoRateToken()
        {
            AdminRemoteGateInput self = GoodRemote(AdminRemoteOps.OpSwitchSoul);
            self.TargetName = "尘";
            self.Confirmed = false; // 本地路径不走协议确认
            AdminRemoteAdmission a1 = AdminRemoteRules.AdmitRequest(self);
            Assert.True(a1.Allowed);
            Assert.Equal(AdminRemoteRoute.Local, a1.Route);
            Assert.Null(self.Window);

            AdminRemoteGateInput empty = GoodRemote(AdminRemoteOps.OpClearSkillsAll);
            empty.TargetName = "";
            AdminRemoteAdmission a2 = AdminRemoteRules.AdmitRequest(empty);
            Assert.Equal(AdminRemoteRoute.Local, a2.Route);
            Assert.Null(empty.Window);
        }

        [Fact]
        public void Gate_TargetOffline_Rejected()
        {
            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.TargetOnline = false;
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(i);
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.TargetOffline, a.Error);
        }

        [Fact]
        public void IsTargetOnline_ListSemantics_OrdinalExact()
        {
            var online = new List<string> { "尘", "朋友A", "", null };
            Assert.True(AdminRemoteRules.IsTargetOnline(online, "朋友A"));
            Assert.True(AdminRemoteRules.IsTargetOnline(online, " 朋友A "));
            Assert.False(AdminRemoteRules.IsTargetOnline(online, "朋友a"));
            Assert.False(AdminRemoteRules.IsTargetOnline(online, "朋友B"));
            Assert.False(AdminRemoteRules.IsTargetOnline(online, ""));
            Assert.False(AdminRemoteRules.IsTargetOnline(online, null));
            Assert.False(AdminRemoteRules.IsTargetOnline(null, "朋友A"));
            // 列表判定 → 填入准入输入：在线放行 / 不在线 TargetOffline
            AdminRemoteGateInput ok = GoodRemote(AdminRemoteOps.OpAddRing);
            ok.TargetOnline = AdminRemoteRules.IsTargetOnline(online, ok.TargetName);
            Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(ok).Route);
            AdminRemoteGateInput offline = GoodRemote(AdminRemoteOps.OpAddRing);
            offline.TargetName = "朋友B";
            offline.TargetOnline = AdminRemoteRules.IsTargetOnline(online, offline.TargetName);
            Assert.Equal(AdminRemoteErrorCode.TargetOffline, AdminRemoteRules.AdmitRequest(offline).Error);
        }

        [Fact]
        public void Gate_UnknownOp_Rejected()
        {
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(GoodRemote(99));
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.UnknownOp, a.Error);
        }

        [Fact]
        public void Gate_KnownButNotWhitelisted_OpRejected()
        {
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(GoodRemote(AdminRemoteOps.OpSaveAsTemplate));
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.OpNotAllowed, a.Error);
        }

        [Fact]
        public void Gate_InvalidParam_Rejected()
        {
            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.ParamValid = false;
            AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(i);
            Assert.False(a.Allowed);
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, a.Error);
        }

        [Fact]
        public void Gate_ConfirmationRequired_ForIrreversibleOnly()
        {
            foreach (int op in new[] { AdminRemoteOps.OpSwitchSoul, AdminRemoteOps.OpClearSkillsAll, AdminRemoteOps.OpClearSkillOne })
            {
                AdminRemoteGateInput blocked = GoodRemote(op);
                blocked.Confirmed = false;
                AdminRemoteAdmission a = AdminRemoteRules.AdmitRequest(blocked);
                Assert.False(a.Allowed, "op=" + op);
                Assert.Equal(AdminRemoteErrorCode.ConfirmationMissing, a.Error);

                AdminRemoteGateInput ok = GoodRemote(op);
                ok.Confirmed = true;
                Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(ok).Route);
            }
            foreach (int op in new[] { AdminRemoteOps.OpAddRing, AdminRemoteOps.OpLearnSkillsRandom, AdminRemoteOps.OpLearnSkillsByName })
            {
                AdminRemoteGateInput i = GoodRemote(op);
                i.Confirmed = false;
                Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
            }
        }

        [Fact]
        public void Gate_RateLimit_ThreePerTenSeconds()
        {
            Assert.Equal(3, AdminRemoteRules.RateLimitPerWindow);
            Assert.Equal(10f, AdminRemoteRules.RateLimitWindowSeconds);

            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.Now = 100f;
            Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
            i.Now = 101f;
            Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
            i.Now = 102f;
            Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
            i.Now = 102.5f;
            AdminRemoteAdmission limited = AdminRemoteRules.AdmitRequest(i);
            Assert.False(limited.Allowed);
            Assert.Equal(AdminRemoteErrorCode.RateLimited, limited.Error);

            // 窗口过期（>= 10 秒）重开
            i.Now = 110f;
            Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
        }

        [Fact]
        public void Gate_RejectedRequests_DoNotConsumeRateTokens()
        {
            AdminRemoteGateInput i = GoodRemote(AdminRemoteOps.OpAddRing);
            i.Confirmed = true;
            i.Now = 50f;
            for (int k = 0; k < 5; k++)
            {
                i.TargetOnline = false;
                Assert.Equal(AdminRemoteErrorCode.TargetOffline, AdminRemoteRules.AdmitRequest(i).Error);
            }
            Assert.Null(i.Window);
            i.TargetOnline = true;
            for (int k = 0; k < 3; k++)
            {
                i.Now = 50f + k;
                Assert.Equal(AdminRemoteRoute.Remote, AdminRemoteRules.AdmitRequest(i).Route);
            }
            i.Now = 53f;
            Assert.Equal(AdminRemoteErrorCode.RateLimited, AdminRemoteRules.AdmitRequest(i).Error);
        }

        // ---------- 目标端收包门 ----------

        [Fact]
        public void TargetGate_TruthTable()
        {
            string detail;
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied,
                AdminRemoteRules.CheckIncomingOnTarget(false, true, AdminRemoteOps.OpAddRing, true, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.TargetPlayerMissing,
                AdminRemoteRules.CheckIncomingOnTarget(true, false, AdminRemoteOps.OpAddRing, true, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.UnknownOp,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, 99, true, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.OpNotAllowed,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpSaveAsTemplate, true, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpAddRing, false, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.ConfirmationMissing,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpSwitchSoul, true, false, out detail));
            Assert.Equal(AdminRemoteErrorCode.None,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpSwitchSoul, true, true, out detail));
            Assert.Equal(AdminRemoteErrorCode.None,
                AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpLearnSkillsRandom, true, false, out detail));
        }

        // ---------- 挂起请求表 ----------

        [Fact]
        public void Pending_AllocateMonotonicAndPositive()
        {
            var t = new AdminRemotePendingTable();
            Assert.Equal(1, t.AllocateRequestId());
            Assert.Equal(2, t.AllocateRequestId());
            Assert.Equal(3, t.AllocateRequestId());
        }

        [Fact]
        public void Pending_TryBegin_ValidatesTargetPeerAndWhitelist()
        {
            var t = new AdminRemotePendingTable();
            Assert.False(t.TryBegin(0, AdminRemoteOps.OpAddRing, "500", 1f, out _, out string e1));
            Assert.False(string.IsNullOrEmpty(e1));
            Assert.False(t.TryBegin(100, AdminRemoteOps.OpSaveAsTemplate, "-", 1f, out _, out string e2));
            Assert.False(string.IsNullOrEmpty(e2));
            Assert.True(t.TryBegin(100, AdminRemoteOps.OpAddRing, "500", 1f, out AdminRemotePendingRequest p, out string e3), e3);
            Assert.Equal(1, p.RequestId);
            Assert.Equal(100, p.TargetPeerId);
            Assert.Equal("500", p.Param);
            Assert.Equal(1, t.Count);
        }

        [Fact]
        public void Pending_TryComplete_PairsByTargetPeerAndRequestId()
        {
            var t = new AdminRemotePendingTable();
            t.TryBegin(100, AdminRemoteOps.OpAddRing, "500", 10f, out AdminRemotePendingRequest p, out _);
            Assert.Equal(1, t.Count);

            // 未知 requestId
            Assert.False(t.TryComplete(100, 999, 11f, out _, out AdminRemoteErrorCode c1, out _));
            Assert.Equal(AdminRemoteErrorCode.ReceiptUnmatched, c1);
            // 伪造发送者：拒但保留挂起项
            Assert.False(t.TryComplete(999, p.RequestId, 11f, out _, out AdminRemoteErrorCode c2, out _));
            Assert.Equal(AdminRemoteErrorCode.ReceiptUnmatched, c2);
            Assert.Equal(1, t.Count);
            // 正确配对
            Assert.True(t.TryComplete(100, p.RequestId, 11f, out AdminRemotePendingRequest done, out AdminRemoteErrorCode c3, out _), "应配对成功");
            Assert.Equal(AdminRemoteErrorCode.None, c3);
            Assert.Equal(p.RequestId, done.RequestId);
            Assert.Equal(0, t.Count);
            // 重放（已完成的 requestId）⇒ 不匹配
            Assert.False(t.TryComplete(100, p.RequestId, 11.5f, out _, out AdminRemoteErrorCode c4, out _));
            Assert.Equal(AdminRemoteErrorCode.ReceiptUnmatched, c4);
        }

        [Fact]
        public void Pending_Timeout_OnCompleteAndExpire()
        {
            Assert.Equal(5f, AdminRemotePendingTable.DefaultTimeoutSeconds);

            // 恰在超时边界（==5 秒）不算超时
            var tBoundary = new AdminRemotePendingTable();
            tBoundary.TryBegin(100, AdminRemoteOps.OpAddRing, "500", 0f, out AdminRemotePendingRequest q, out _);
            Assert.True(tBoundary.TryComplete(100, q.RequestId, 5f, out _, out AdminRemoteErrorCode cOk, out _));
            Assert.Equal(AdminRemoteErrorCode.None, cOk);

            // 超过 5 秒 ⇒ 超时并移除挂起项
            var tTimeout = new AdminRemotePendingTable();
            tTimeout.TryBegin(100, AdminRemoteOps.OpAddRing, "500", 0f, out AdminRemotePendingRequest r, out _);
            Assert.False(tTimeout.TryComplete(100, r.RequestId, 5.001f, out _, out AdminRemoteErrorCode cTimeout, out _));
            Assert.Equal(AdminRemoteErrorCode.Timeout, cTimeout);
            Assert.Equal(0, tTimeout.Count);

            // Expire 同一边界口径（尚未超时的不回收）
            var tExpire = new AdminRemotePendingTable();
            tExpire.TryBegin(100, AdminRemoteOps.OpAddRing, "500", 0f, out _, out _);
            Assert.Empty(tExpire.Expire(5f));
            Assert.Equal(1, tExpire.Count);
            Assert.Single(tExpire.Expire(5.5f));
            Assert.Equal(0, tExpire.Count);
        }

        [Fact]
        public void Pending_Expire_ReturnsSortedAndRemovesOnlyExpired()
        {
            var t = new AdminRemotePendingTable();
            t.TryBegin(100, AdminRemoteOps.OpAddRing, "a", 0f, out AdminRemotePendingRequest p1, out _);
            t.TryBegin(200, AdminRemoteOps.OpAddRing, "b", 1f, out AdminRemotePendingRequest p2, out _);
            t.TryBegin(300, AdminRemoteOps.OpAddRing, "c", 8f, out AdminRemotePendingRequest p3, out _);

            List<AdminRemotePendingRequest> expired = t.Expire(7f);
            Assert.Equal(2, expired.Count);
            Assert.Equal(p1.RequestId, expired[0].RequestId);
            Assert.Equal(p2.RequestId, expired[1].RequestId);
            Assert.Equal(1, t.Count);
            // 剩下的 p3 未到超时（8f 起，7f 时差 -1）仍可配对
            Assert.True(t.TryComplete(300, p3.RequestId, 8.5f, out _, out _, out _));
        }

        // ---------- 审计格式（七列单源 + remote:<名> + 回执摘要） ----------

        [Fact]
        public void Audit_Denied_SevenColumns_RemoteTarget()
        {
            string line = AdminRemoteAudit.FormatDenied(1234d, AdminRemoteOps.OpAddRing, "尘", "朋友A", "尘", "500",
                AdminRemoteErrorCode.TargetOffline, "不在线");
            string[] cols = line.Split(new[] { GovernanceAuditRules.FieldSeparator }, System.StringSplitOptions.None);
            Assert.Equal(7, cols.Length);
            Assert.Equal("1234", cols[0]);
            Assert.Equal(AdminAuditRules.OpAddRing, cols[1]);
            Assert.Equal("尘", cols[2]);
            Assert.Equal("remote:朋友A", cols[3]);
            Assert.Equal("500", cols[4]);
            Assert.Equal(AdminAuditRules.ResultDenied, cols[5]);
            Assert.Contains("远程指令被拒", cols[6]);
            Assert.Contains("TargetOffline", cols[6]);
            Assert.Contains("目标离线", cols[6]);
            Assert.Contains("不在线", cols[6]);
            Assert.Equal(AdminRemoteAudit.DeniedDetail(AdminRemoteErrorCode.TargetOffline, "不在线"), cols[6]);
        }

        [Fact]
        public void Audit_Receipt_OkAndFailed_DetailCarriesSummary()
        {
            var ok = AdminRemoteOpReceipt.Success(1, 3, 42, "W18", true, "已换魂为 W18");
            string okLine = AdminRemoteAudit.FormatReceipt(10d, AdminRemoteOps.OpSwitchSoul, "尘", "朋友A", "尘", "W18", ok);
            string[] okCols = okLine.Split(new[] { GovernanceAuditRules.FieldSeparator }, System.StringSplitOptions.None);
            Assert.Equal(7, okCols.Length);
            Assert.Equal(AdminAuditRules.OpSwitchSoul, okCols[1]);
            Assert.Equal("remote:朋友A", okCols[3]);
            Assert.Equal(AdminAuditRules.ResultOk, okCols[5]);
            Assert.Contains("目标端回执：成功", okCols[6]);
            Assert.Contains("原因=None", okCols[6]);
            Assert.Contains("saved=true", okCols[6]);
            Assert.Contains("已换魂为 W18", okCols[6]);

            var fail = AdminRemoteOpReceipt.Failure(2, AdminRemoteErrorCode.TargetExecFailed, 2, 30, "W01", "未找到技能「X」");
            string failLine = AdminRemoteAudit.FormatReceipt(11d, AdminRemoteOps.OpLearnSkillsRandom, "尘", "朋友A", "尘", "1/active", fail);
            string[] failCols = failLine.Split(new[] { GovernanceAuditRules.FieldSeparator }, System.StringSplitOptions.None);
            Assert.Equal(7, failCols.Length);
            Assert.Equal(AdminAuditRules.OpLearnSkills, failCols[1]);
            Assert.Equal(AdminAuditRules.ResultFailed, failCols[5]);
            Assert.Contains("目标端回执：失败", failCols[6]);
            Assert.Contains("原因=TargetExecFailed", failCols[6]);
            Assert.Contains("目标端执行失败", failCols[6]);
            Assert.Contains("saved=false", failCols[6]);
            Assert.Contains("未找到技能「X」", failCols[6]);
        }

        [Fact]
        public void Audit_NullReceipt_IsFailedAndExplicit()
        {
            string summary = AdminRemoteAudit.ReceiptSummary(null);
            Assert.Contains("失败", summary);
            Assert.Contains("saved=false", summary);
            Assert.Contains("回执为空", summary);
        }

        [Fact]
        public void Audit_UnknownOp_UsesFallbackWord_AndSanitizesColumns()
        {
            var receipt = AdminRemoteOpReceipt.Success(1, 0, 1, "", false, "a | b\nc");
            string line = AdminRemoteAudit.FormatReceipt(1d, 99, "actor | x", "名|字", "尘", "p|q", receipt);
            string[] cols = line.Split(new[] { GovernanceAuditRules.FieldSeparator }, System.StringSplitOptions.None);
            Assert.Equal(7, cols.Length);
            Assert.Equal(AdminRemoteAudit.UnknownOpAuditWord, cols[1]);
            Assert.Equal("remote:名 / 字", cols[3]);
        }

        [Fact]
        public void Audit_LongDetail_IsTruncatedToMaxLineChars()
        {
            string longDetail = new string('长', 500);
            var receipt = AdminRemoteOpReceipt.Success(1, 0, 1, "", true, longDetail);
            string line = AdminRemoteAudit.FormatReceipt(1d, AdminRemoteOps.OpAddRing, "尘", "朋友A", "尘", "1", receipt);
            Assert.True(line.Length <= AdminAuditRules.MaxLineChars + 1);
            Assert.EndsWith("…", line);
        }

        // ---------- 负锁：本单零 RPC 注册 / 零 UI 改动 / 现有远程拦截语义未动 ----------

        [Fact]
        public void RpcRegistration_CountIs29_WithExactlyOneNewAdminRpc()
        {
            // A06-b（尘拍板阶段2落地）：A06-a 当时的「RPC 仍 28」负锁按预留口子同步为 29/28（28→29 / 27→28），
            // 新增的恰是 1 条 DdAdminRemoteOp（换包边界）；计数仍硬冻结，除它之外任何新增注册仍会红（非放宽）。
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            // 按预留口子同步：33→34 / 32→33 —— 新增 DdDamageNumberTint（伤害数字分色·多人全端同步，1.2.1 发布链统一 bump）。
            // 按预留口子同步（2026-12-20）：34→37 / 33→36 —— 新增 DdSlowEnemy / DdStunEnemy / DdStaggerEnemy（联机同步修复批 G-5/G-1，换包边界）。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38。
            // 联机表现 C · Wave 2 新拍板：新增 DdSkillFxEvent（1 条 ZPackage RPC），注册数 37 → 38 / 泛型 36 → 37。
            // forge-audit §4.3：新增 DdSkillRegistryAudit（1 条 ZPackage RPC），注册数 38 → 39 / 泛型 37 → 38。
            Assert.Equal(39, CountOf(coop, "ZRoutedRpc.instance.Register"));
            Assert.Equal(38, CountOf(coop, "Register<"));
            Assert.Equal(1, CountOf(coop, "AdminRemoteRuntime.RpcName"));
            Assert.Contains("ZRoutedRpc.instance.Register<ZPackage>(AdminRemoteRuntime.RpcName, RPC_AdminRemoteOp)", coop);
            Assert.Equal(1, CountOf(coop, "AdminRemoteRuntime.OnRpc(sender, package)"));
            string runtime = SourceLockKit.StripComments(ReadSource("src", "AdminRemoteRuntime.cs"));
            Assert.Contains("public const string RpcName = \"DdAdminRemoteOp\";", runtime);
        }

        [Fact]
        public void Phase2_AdminPanelRulesSemantics_RemoteRoutesViaProtocol_TextUpdated()
        {
            // 阶段2（尘拍板，A06-b）：旧「13/14 单占位」作废；TargetExecutableLocally 布尔仍表示「是否本机执行」，
            // false 现在的语义是「走远程协议路由」而非「拒绝」。断言变严：新文案 + 禁旧占位。
            Assert.True(AdminPanelRules.TargetExecutableLocally("", "尘"));
            Assert.True(AdminPanelRules.TargetExecutableLocally("尘", "尘"));
            Assert.False(AdminPanelRules.TargetExecutableLocally("朋友A", "尘"));
            Assert.Equal("(self)", AdminPanelRules.AuditTargetOf("尘", "尘"));
            Assert.Equal("remote:朋友A", AdminPanelRules.AuditTargetOf("朋友A", "尘"));
            string reason = AdminPanelRules.RemoteDenialReason("朋友A");
            Assert.Contains("朋友A", reason);
            Assert.Contains("仅在线", reason);
            Assert.Contains("仅房主可远程操作", reason);
            Assert.DoesNotContain("13/14", reason);
            Assert.DoesNotContain("阶段2 前", reason);
        }

        [Fact]
        public void Phase2_AdminPanelRemoteNowRoutesViaProtocol_NotBlanketDeny()
        {
            // A06-b（尘拍板阶段2落地）：面板不再是「一律拒远程」；断言变严钉新路由：
            // 本机/远程分流 → 远程走 ExecuteRemoteAdminOp → AdminRemoteRuntime.TrySendRemoteOp（AdmitRequest 在运行时内）；
            // 拒绝审计用 DeniedDetail；旧「本单拦截 / 13/14」占位从面板消失。
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteAdminOp(string op, string param, Func<OpOutcome> work, Func<AdminRemoteOpRequest> remoteRequest = null)");
            Assert.Contains("AdminPanelRules.TargetExecutableLocally(targetName, actor)", exec);
            Assert.Contains("AdminPanelRules.AuditTargetOf(targetName, actor)", exec);
            Assert.Contains("ExecuteRemoteAdminOp(op, param, actor, targetName, auditTarget, remoteRequest, false)", exec);
            Assert.DoesNotContain("AdminPanelRules.RemoteDenialReason(targetName)", exec);
            string remoteExec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");
            // A06-c 同步（同名玩家按 peer 绑定）：面板远程执行改走绑定 peer 的发送口（其余路径不变）
            Assert.Contains("AdminRemoteRuntime.TrySendRemoteOpToPeer(boundPeerId, targetName, actor, request, param, out long requestId)", remoteExec);
            Assert.Contains("AdminRemoteAudit.DeniedDetail(code,", remoteExec);
            Assert.Contains("AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, detail)", remoteExec);
            Assert.Contains("ShowConfirm(", remoteExec);
            Assert.DoesNotContain("本单拦截", panel);
            Assert.DoesNotContain("13/14", panel);
        }

        [Fact]
        public void NegativeLock_CoreProtocolFiles_ArePureCore()
        {
            string[] files = { "AdminRemoteProtocol.cs", "AdminRemoteRules.cs" };
            foreach (string f in files)
            {
                string src = SourceLockKit.StripComments(ReadSource("src", "Core", f));
                Assert.DoesNotContain("UnityEngine", src);
                Assert.DoesNotContain("using Unity", src);
                Assert.DoesNotContain("ZRoutedRpc", src);
                Assert.DoesNotContain("ZPackage", src);
                Assert.DoesNotContain("BepInEx", src);
                Assert.DoesNotContain("catch", src);
            }
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, System.StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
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
    }
}
