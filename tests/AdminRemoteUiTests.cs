using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // A06-c（服主远程管理 · 第三单 · 面板 UI 收口）离线测试：
    //   ① 纯规则：同名消歧/绑定表、查询节流窗、等待态状态机（发出→禁用→回执/超时→恢复）、
    //      确认文案（立即保存+不可撤销+具体后果）、快照只读行格式化；
    //   ② 面板源码锁：快照渲染接只读快照接口、确认文案、等待态禁用接挂起表、审计尾刷新触发、
    //      查询节流、不新增可交互控件/onClick；
    //   ③ 负锁：协议/执行核心零改动（门/落盘/审计方法与关键行仍在）、RPC 仍 29、客机仍不能发起。
    [Collection("StaticRuntimeState")]
    public sealed class AdminRemoteUiTests
    {
        // ============================================================================================
        // ① 纯规则：同名消歧 / 绑定表
        // ============================================================================================

        [Fact]
        public void Binding_UniqueNames_KeepOriginalLabelsAndOrder()
        {
            var entries = new List<AdminTargetEntry>
            {
                new AdminTargetEntry { PlayerName = "尘", PeerId = 100L, IsLocal = true },
                new AdminTargetEntry { PlayerName = "朋友A", PeerId = 200L, IsLocal = false }
            };
            List<AdminTargetBinding> bindings = AdminTargetBindingRules.BuildBindings(entries);
            Assert.Equal(2, bindings.Count);
            Assert.Equal("尘", bindings[0].DisplayLabel);
            Assert.Equal("朋友A", bindings[1].DisplayLabel);
            Assert.True(bindings[0].IsLocal);
            Assert.False(bindings[1].IsLocal);
            Assert.False(bindings[0].DuplicateName);
            Assert.Equal(100L, bindings[0].PeerId);
        }

        [Fact]
        public void Binding_DuplicateNames_GetStableNumberedSuffixByPeerId()
        {
            var entries = new List<AdminTargetEntry>
            {
                new AdminTargetEntry { PlayerName = "朋友", PeerId = 300L, IsLocal = false },
                new AdminTargetEntry { PlayerName = "尘", PeerId = 100L, IsLocal = true },
                new AdminTargetEntry { PlayerName = "朋友", PeerId = 200L, IsLocal = false }
            };
            List<AdminTargetBinding> bindings = AdminTargetBindingRules.BuildBindings(entries);
            Assert.Equal(3, bindings.Count);
            // 保留输入顺序（面板本机置顶），但同名组内按 peerId 升序编号：200→(1)、300→(2)
            Assert.Equal("朋友 (2)", bindings[0].DisplayLabel);
            Assert.Equal(300L, bindings[0].PeerId);
            Assert.Equal("尘", bindings[1].DisplayLabel);
            Assert.Equal("朋友 (1)", bindings[2].DisplayLabel);
            Assert.Equal(200L, bindings[2].PeerId);
            Assert.True(bindings[0].DuplicateName);
            Assert.True(bindings[2].DuplicateName);
            // 真实名保持原名（发送/审计/快照查询用原名，不把后缀当名字）
            Assert.Equal("朋友", bindings[0].PlayerName);
            Assert.Equal("朋友", bindings[2].PlayerName);
        }

        [Fact]
        public void Binding_DuplicateWithZeroPeer_SortsLastWithinGroup()
        {
            var entries = new List<AdminTargetEntry>
            {
                new AdminTargetEntry { PlayerName = "同名", PeerId = 0L, IsLocal = false },
                new AdminTargetEntry { PlayerName = "同名", PeerId = 50L, IsLocal = false }
            };
            List<AdminTargetBinding> bindings = AdminTargetBindingRules.BuildBindings(entries);
            Assert.Equal("同名 (2)", bindings[0].DisplayLabel);   // peerId=0 排最后
            Assert.Equal("同名 (1)", bindings[1].DisplayLabel);
        }

        [Fact]
        public void Binding_IndexOfPeer_RestoresSamePlayer_NotFirstNameMatch()
        {
            var entries = new List<AdminTargetEntry>
            {
                new AdminTargetEntry { PlayerName = "朋友", PeerId = 300L, IsLocal = false },
                new AdminTargetEntry { PlayerName = "朋友", PeerId = 200L, IsLocal = false }
            };
            List<AdminTargetBinding> bindings = AdminTargetBindingRules.BuildBindings(entries);
            Assert.Equal(0, AdminTargetBindingRules.IndexOfPeer(bindings, 300L));
            Assert.Equal(1, AdminTargetBindingRules.IndexOfPeer(bindings, 200L));
            Assert.Equal(-1, AdminTargetBindingRules.IndexOfPeer(bindings, 999L));
            Assert.Equal(-1, AdminTargetBindingRules.IndexOfPeer(bindings, 0L));
            Assert.Equal(-1, AdminTargetBindingRules.IndexOfPeer(null, 300L));
        }

        [Fact]
        public void Binding_TrimsAndSkipsBlankEntries()
        {
            var entries = new List<AdminTargetEntry>
            {
                new AdminTargetEntry { PlayerName = "  小明  ", PeerId = 7L },
                new AdminTargetEntry { PlayerName = "   ", PeerId = 8L },
                new AdminTargetEntry { PlayerName = null, PeerId = 9L }
            };
            List<AdminTargetBinding> bindings = AdminTargetBindingRules.BuildBindings(entries);
            Assert.Single(bindings);
            Assert.Equal("小明", bindings[0].PlayerName);
            Assert.Equal("小明", bindings[0].DisplayLabel);
            Assert.Equal(7L, bindings[0].PeerId);
        }

        // ============================================================================================
        // ① 纯规则：查询节流窗
        // ============================================================================================

        [Fact]
        public void Throttle_SamePeer_BlocksWithinOneSecondWindow_AllowsAfter()
        {
            Assert.Equal(1f, AdminSnapshotQueryThrottle.MinIntervalSeconds);
            var throttle = new AdminSnapshotQueryThrottle();
            Assert.True(throttle.TryAcquire(200L, 10f));
            Assert.False(throttle.TryAcquire(200L, 10.5f));
            Assert.False(throttle.TryAcquire(200L, 10.999f));
            Assert.True(throttle.TryAcquire(200L, 11f));
            Assert.False(throttle.TryAcquire(200L, 11.2f));
        }

        [Fact]
        public void Throttle_DifferentPeers_AreIndependent_AndZeroPeerRejected()
        {
            var throttle = new AdminSnapshotQueryThrottle();
            Assert.False(throttle.TryAcquire(0L, 1f));
            Assert.True(throttle.TryAcquire(200L, 1f));
            Assert.True(throttle.TryAcquire(300L, 1f));    // 同名不同 peer 互不串
            Assert.False(throttle.TryAcquire(200L, 1.1f));
        }

        [Fact]
        public void Throttle_TimeReset_AllowsAndResetClears()
        {
            var throttle = new AdminSnapshotQueryThrottle();
            Assert.True(throttle.TryAcquire(200L, 100f));
            Assert.True(throttle.TryAcquire(200L, 5f));    // now < last（时间源重置）放行
            Assert.False(throttle.TryAcquire(200L, 5.2f));
            throttle.Reset();
            Assert.True(throttle.TryAcquire(200L, 5.3f));
            throttle.Forget(200L);
            Assert.True(throttle.TryAcquire(200L, 5.4f));   // Forget 后立即可查（op 完成后强制重查）
            Assert.True(AdminSnapshotQueryThrottle.WindowAllows(10f, 11f));
            Assert.False(AdminSnapshotQueryThrottle.WindowAllows(10f, 10.99f));
        }

        // ============================================================================================
        // ① 纯规则：等待态状态机（发出→禁用→回执/超时→恢复）
        // ============================================================================================

        [Fact]
        public void WaitState_BeginThenPoll_StaysWaitingUntilPendingCleared()
        {
            var state = new AdminRemoteWaitState();
            Assert.False(state.Begin(0L, 1f));           // peerId 0 无效
            Assert.False(state.Waiting);
            Assert.Equal(AdminWaitTransition.None, state.Poll(0, 1f));

            Assert.True(state.Begin(200L, 1f));
            Assert.True(state.Waiting);
            Assert.Equal(200L, state.PeerId);
            Assert.Equal(AdminWaitTransition.StillWaiting, state.Poll(1, 1.5f));
            Assert.True(state.Waiting);
            // 回执到达 ⇒ 运行时挂起数归零 ⇒ Settled（恢复）
            Assert.Equal(AdminWaitTransition.Settled, state.Poll(0, 2f));
            Assert.False(state.Waiting);
            Assert.Equal(AdminWaitTransition.None, state.Poll(0, 3f));
        }

        [Fact]
        public void WaitState_TimeoutFallback_SettlesAfterPendingTableTimeout()
        {
            var state = new AdminRemoteWaitState();
            Assert.True(state.Begin(200L, 10f));
            float timeout = AdminRemotePendingTable.DefaultTimeoutSeconds;
            Assert.Equal(AdminWaitTransition.StillWaiting, state.Poll(1, 10f + timeout - 0.01f));
            Assert.Equal(AdminWaitTransition.Settled, state.Poll(1, 10f + timeout + 0.01f));
            Assert.False(state.Waiting);
        }

        [Fact]
        public void WaitState_Reset_ClearsToIdle()
        {
            var state = new AdminRemoteWaitState();
            Assert.True(state.Begin(300L, 5f));
            state.Reset();
            Assert.False(state.Waiting);
            Assert.Equal(0L, state.PeerId);
            Assert.Equal(AdminWaitTransition.None, state.Poll(0, 6f));
        }

        // ============================================================================================
        // ① 纯规则：确认浮层文案（不可逆 op 才需要）
        // ============================================================================================

        [Fact]
        public void ConfirmBody_IrreversibleOps_ContainSaveIrreversibleAndConsequences()
        {
            string soul = AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpSwitchSoul, "朋友A", "W05");
            Assert.Contains("将修改队友", soul);
            Assert.Contains("朋友A", soul);
            Assert.Contains("立即保存", soul);
            Assert.Contains("不可撤销", soul);
            Assert.Contains("武魂、魂环与全部已学魂技将被清空", soul);
            Assert.Contains("W05", soul);

            string all = AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpClearSkillsAll, "朋友A", "all");
            Assert.Contains("朋友A", all);
            Assert.Contains("立即保存", all);
            Assert.Contains("不可撤销", all);
            Assert.Contains("全部已学魂技将被清空", all);

            string one = AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpClearSkillOne, "朋友B", "W05_A01a");
            Assert.Contains("朋友B", one);
            Assert.Contains("立即保存", one);
            Assert.Contains("不可撤销", one);
            Assert.Contains("W05_A01a", one);
            Assert.Contains("失去魂技", one);
        }

        [Fact]
        public void ConfirmBody_NonIrreversibleOps_ReturnEmpty()
        {
            Assert.Equal("", AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpAddRing, "朋友A", "1000"));
            Assert.Equal("", AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpLearnSkillsRandom, "朋友A", "1/"));
            Assert.Equal("", AdminRemoteConfirmRules.BuildBody(AdminRemoteOps.OpLearnSkillsByName, "朋友A", "剑气斩"));
            // 不可逆单源：与 AdminRemoteOps.IsIrreversible 逐项一致
            foreach (int op in new[] { 1, 2, 3, 4, 5, 6, 7 })
            {
                bool expected = AdminRemoteOps.IsIrreversible(op);
                Assert.Equal(expected, AdminRemoteConfirmRules.BuildBody(op, "朋友A", "x").Length > 0);
            }
        }

        // ============================================================================================
        // ① 纯规则：快照只读行格式化
        // ============================================================================================

        private static AdminRemoteSnapshot SampleSnapshot()
        {
            var records = new List<SkillRefRecord>
            {
                new SkillRefRecord
                {
                    WuhunId = "W05", SkillId = "W05_A01a", Name = "剑气斩", Prefix = "烈焰·",
                    Type = "active", Slot = 1, RingYear = 5000
                },
                new SkillRefRecord
                {
                    WuhunId = "W05", SkillId = "W05_A02a", Name = "铁壁", Prefix = "",
                    Type = "passive", Slot = 2, RingYear = 600
                }
            };
            return new AdminRemoteSnapshot
            {
                RequestId = 42L,
                WuhunId = "W05",
                Level = 42,
                RingYearsCsv = "1200,5000",
                SkillsCsv = SoulSaveCodec.EncodeSkills(records),
                CooldownSummary = "2:12.5,5:3.0"
            };
        }

        [Fact]
        public void SnapshotFormatter_BuildsReadOnlyRows_MatchingSelfSkillRowFormat()
        {
            AdminRemoteSnapshot snap = SampleSnapshot();
            List<AdminRemoteSnapshotFormatter.Row> rows = AdminRemoteSnapshotFormatter.BuildRows(snap);
            // 行序：武魂+等级 / 魂环 / 2 条魂技 / 冷却
            Assert.Equal(5, rows.Count);
            Assert.Contains("武魂：", rows[0].Label);
            Assert.Contains(WuhunData.NameOf("W05"), rows[0].Label);
            Assert.Contains("（W05）", rows[0].Label);
            Assert.Contains("等级 42", rows[0].Label);
            Assert.Equal("魂环（2）：1200、5000", rows[1].Label);
            // 与面板 self 态 RefreshSkillRows 标签口径一致：显示名（类型 · 槽N） + Meta 技能ID · 环年份
            Assert.Equal("烈焰·剑气斩（主动 · 槽1）", rows[2].Label);
            Assert.Equal("W05_A01a · 环5000", rows[2].Meta);
            Assert.Equal("铁壁（被动 · 槽2）", rows[3].Label);
            Assert.Equal("W05_A02a · 环600", rows[3].Meta);
            Assert.Equal("冷却：槽2 剩 12.5 秒；槽5 剩 3.0 秒", rows[4].Label);
        }

        [Fact]
        public void SnapshotFormatter_EmptySnapshot_ShowsExplicitNoneLines()
        {
            var snap = new AdminRemoteSnapshot { RequestId = 1L, WuhunId = "", Level = 1, RingYearsCsv = "", SkillsCsv = "", CooldownSummary = "" };
            List<AdminRemoteSnapshotFormatter.Row> rows = AdminRemoteSnapshotFormatter.BuildRows(snap);
            Assert.Contains("未觉醒/无", rows[0].Label);
            Assert.Contains("等级 1", rows[0].Label);
            Assert.Equal("魂环：无", rows[1].Label);
            Assert.Equal("魂技：无", rows[2].Label);
            Assert.Equal("冷却：无", rows[3].Label);
        }

        [Fact]
        public void SnapshotFormatter_DecodesSkillsCsvViaSingleSource_AndHandlesUnknownFields()
        {
            var snap = new AdminRemoteSnapshot
            {
                RequestId = 2L, WuhunId = "UNKNOWN_ID", Level = 1,
                RingYearsCsv = "", SkillsCsv = "garbage-not-a-csv", CooldownSummary = "bad-entry"
            };
            List<AdminRemoteSnapshotFormatter.Row> rows = AdminRemoteSnapshotFormatter.BuildRows(snap);
            Assert.Contains("UNKNOWN_ID", rows[0].Label);          // 未在册武魂原样回退 id
            Assert.Equal("魂技：无", rows[1 + 1].Label);            // DecodeSkills 非法 csv 返回空表
            Assert.Equal("冷却：bad-entry", rows[rows.Count - 1].Label); // 不识别的冷却片段原样保留
            Assert.Equal("无", AdminRemoteSnapshotFormatter.FormatCooldownHuman(""));
            Assert.Equal("无", AdminRemoteSnapshotFormatter.FormatCooldownHuman(null));
            Assert.Equal("", AdminRemoteSnapshotFormatter.TypeZh(null) ?? "");
            Assert.Equal("真身", AdminRemoteSnapshotFormatter.TypeZh("truebody"));
            Assert.Equal("主动", AdminRemoteSnapshotFormatter.TypeZh("active"));
            Assert.Equal("被动", AdminRemoteSnapshotFormatter.TypeZh("passive"));
            Assert.Equal("custom", AdminRemoteSnapshotFormatter.TypeZh("custom"));
            Assert.Empty(AdminRemoteSnapshotFormatter.BuildRows(null));
        }

        // ============================================================================================
        // ② 面板源码锁
        // ============================================================================================

        [Fact]
        public void Source_PanelRemoteSnapshot_RendersViaReadOnlySnapshotApi_WithPlaceholders()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string view = SourceLockKit.ExtractMethodBody(panel, "private static void RefreshRemoteSnapshotView()");
            // 快照渲染：按绑定 peer 取只读缓存（TryGetRemoteSnapshot 同族，同名不串）→ 格式化只读行
            Assert.Contains("AdminRemoteRuntime.TryGetRemoteSnapshotByPeer(binding.PeerId, out snapshot)", view);
            Assert.Contains("AdminRemoteSnapshotFormatter.BuildRows(snapshot)", view);
            Assert.Contains("RebuildRows(s_snapshotRows, s_snapshotScroll, specs, 30f, LeftW, -1, false)", view);
            // 未到/超时占位走 Core 单源文案
            Assert.Contains("AdminRemoteSnapshotFormatter.QueryWaitingText", view);
            Assert.Contains("AdminRemoteSnapshotFormatter.QueryFailedText", view);
            Assert.Contains("AdminRemoteSnapshotFormatter.LocalTargetText", view);
            // 只读行：不加可交互控件（无 OnClick / 无 RightLabel / 无 Button 创建）
            Assert.DoesNotContain("OnClick", view);
            Assert.DoesNotContain("RightLabel", view);
            Assert.DoesNotContain("RightClick", view);
            // 快照格式化解码走 SoulSaveCodec 单源（AdminRemoteSnapshot.DecodeSkills）
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteUiRules.cs"));
            Assert.Contains("snapshot.DecodeSkills()", core);
            string proto = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteProtocol.cs"));
            Assert.Contains("return SoulSaveCodec.DecodeSkills(SkillsCsv ?? \"\");", proto);
        }

        [Fact]
        public void Source_PanelTargetBinding_UsesPlayerIdentityAndPeer_NotNameString()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string players = SourceLockKit.ExtractMethodBody(panel, "private static void RefreshPlayers()");
            Assert.Contains("CoopSyncManager.PeerIdOf(p)", players);
            Assert.Contains("ReferenceEquals(p, localPlayer)", players);
            Assert.Contains("AdminTargetBindingRules.BuildBindings(entries)", players);
            Assert.Contains("AdminTargetBindingRules.IndexOfPeer(s_playerBindings, s_selectedPlayerPeerId)", players);
            Assert.DoesNotContain("s_playerNames.Contains(name)", players);   // 不再按名字去重
            // 发送/查询都按绑定 peer
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");
            Assert.Contains("SelectedTargetPeerId()", exec);
            Assert.Contains("AdminRemoteRuntime.TrySendRemoteOpToPeer(boundPeerId, targetName, actor, request, param, out long requestId)", exec);
            string query = SourceLockKit.ExtractMethodBody(panel, "private static void EnsureRemoteSnapshotQuery(AdminTargetBinding binding)");
            Assert.Contains("AdminRemoteRuntime.RequestSnapshotToPeer(binding.PeerId, binding.PlayerName, LocalPlayerName())", query);
            Assert.Contains("s_snapshotThrottle.TryAcquire(binding.PeerId, Time.time)", query);
        }

        [Fact]
        public void Source_PanelConfirm_UsesImmediateSaveIrreversibleWording()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");
            Assert.Contains("ShowConfirm(AdminRemoteConfirmRules.ConfirmTitle,", exec);
            Assert.Contains("AdminRemoteConfirmRules.BuildBody(request.OpCode, SelectedTargetLabel(), param)", exec);
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteUiRules.cs"));
            Assert.Contains("立即保存", core);
            Assert.Contains("不可撤销", core);
            Assert.Contains("将修改队友", core);
            Assert.Contains("AdminRemoteOps.IsIrreversible(opCode)", core);
        }

        [Fact]
        public void Source_PanelWaitState_DisablesButtonsUntilPendingCleared_ThenRefreshesAudit()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");
            Assert.Contains("s_waitState.Begin(", exec);
            Assert.Contains("ApplyOpWaitUi(true)", exec);
            // 等待态解除在 Tick（不在 ExecuteAdminOp/ExecuteRemoteAdminOp，保住 b 的 3+1 审计刷新计数锁）
            string tick = SourceLockKit.ExtractMethodBody(panel, "public static void Tick()");
            Assert.Contains("s_waitState.Poll(AdminRemoteRuntime.PendingOpCount, Time.time)", tick);
            Assert.Contains("AdminWaitTransition.Settled", tick);
            Assert.Contains("ApplyOpWaitUi(false)", tick);
            Assert.Contains("RefreshAuditRows()", tick);
            // 禁用对象 = 6 个操作按钮（A06-e 加给经验）+ 已学魂技行右钮
            string ui = SourceLockKit.ExtractMethodBody(panel, "private static void ApplyOpWaitUi(bool disabled)");
            Assert.Contains("s_switchSoulBtn.interactable = !disabled", ui);
            Assert.Contains("s_addRingBtn.interactable = !disabled", ui);
            Assert.Contains("s_learnBtn.interactable = !disabled", ui);
            Assert.Contains("s_learnByNameBtn.interactable = !disabled", ui);
            Assert.Contains("s_grantXpBtn.interactable = !disabled", ui);
            Assert.Contains("s_clearAllBtn.interactable = !disabled", ui);
            Assert.Contains("row.RightButton.interactable = !disabled", ui);
            // 主循环接线：AdminRemoteRuntime.Tick 之后跑面板拍子
            string dd = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));
            int rt = dd.IndexOf("AdminRemoteRuntime.Tick();", StringComparison.Ordinal);
            int panelTick = dd.IndexOf("AdminPanel.Tick();", rt, StringComparison.Ordinal);
            Assert.True(rt > 0 && panelTick > rt, "AdminPanel.Tick 必须挂在 AdminRemoteRuntime.Tick 之后");
        }

        [Fact]
        public void Source_PanelQueryThrottle_ConstantNamed_AndNoNewInteractiveControls()
        {
            string core = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteUiRules.cs"));
            Assert.Contains("public const float MinIntervalSeconds = 1f;", core);
            // A06-e 给经验（2026-12-17 尘需求）：面板 +1 onClick（xpBtn|OnGrantXp）⇒ 17 + 1 = 18；
            // TotalWiring 133→134；技能行/快照行仍复用既有 RebuildRows。
            // world-profiles-ui：第 3 页签「世界档案」+9 onClick ⇒ 18 + 9 = 27（快照区仍只读行无按钮）。
            // [规格同步 · 2026-12-27 forge-audit] +1 onClick（s_tabAudit，第 4 页签「审核」钮）⇒ 27 + 1 = 28。
            string panel = ReadSource("src", "AdminPanel.cs");
            Assert.Equal(28, CountOf(panel, "onClick.AddListener"));
            // 快照区只读行无按钮：不出现 AddComponent<Button> 新增（基线仍 2）
            Assert.Equal(2, CountOf(panel, "AddComponent<Button>()"));
        }

        // ============================================================================================
        // ③ 负锁：协议/执行核心零改动（门/落盘/审计关键行与方法体仍在）、RPC 仍 29、客机不能发起
        // ============================================================================================

        [Fact]
        public void NegativeLock_ProtocolAndRulesCore_KeyGatesIntact()
        {
            // 协议/规则两文件（A06-c 零改动）：关键门序与确认/白名单/限速判定仍在
            string protocol = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteProtocol.cs"));
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "AdminRemoteRules.cs"));
            Assert.DoesNotContain("UnityEngine", protocol);
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("catch", protocol);
            Assert.DoesNotContain("catch", rules);

            string admit = SourceLockKit.ExtractMethodBody(rules, "public static AdminRemoteAdmission AdmitRequest(AdminRemoteGateInput input)");
            int sender = admit.IndexOf("if (!input.SenderIsServerPeer)", StringComparison.Ordinal);
            int host = admit.IndexOf("if (!input.ActorIsHost)", StringComparison.Ordinal);
            int online = admit.IndexOf("if (!input.TargetOnline)", StringComparison.Ordinal);
            int allowed = admit.IndexOf("if (!AdminRemoteOps.IsRemoteAllowed(input.OpCode))", StringComparison.Ordinal);
            int confirm = admit.IndexOf("if (AdminRemoteOps.IsIrreversible(input.OpCode) && !input.Confirmed)", StringComparison.Ordinal);
            int rate = admit.IndexOf("if (!AdmitRate(ref input.Window, input.Now))", StringComparison.Ordinal);
            Assert.True(sender > 0 && sender < host && host < online && online < allowed && allowed < confirm && confirm < rate,
                "AdmitRequest 门序（发送方→房主→在线→白名单→确认→限速）必须保持");

            string incoming = SourceLockKit.ExtractMethodBody(rules,
                "public static AdminRemoteErrorCode CheckIncomingOnTarget(");
            int g1 = incoming.IndexOf("if (!senderIsServerPeer)", StringComparison.Ordinal);
            int local = incoming.IndexOf("if (!hasLocalPlayer)", StringComparison.Ordinal);
            int allow = incoming.IndexOf("if (!AdminRemoteOps.IsRemoteAllowed(opCode))", StringComparison.Ordinal);
            Assert.True(g1 > 0 && g1 < local && local < allow, "目标端收包门序必须保持");

            // 协议报文头与 kind 常量未改（换包边界未新增）
            Assert.Contains("KindOpRequest", protocol);
            Assert.Contains("KindOpReceipt", protocol);
            Assert.Contains("KindQueryRequest", protocol);
            Assert.Contains("KindQuerySnapshot", protocol);
        }

        [Fact]
        public void NegativeLock_ProtocolRulesFiles_Md5UnchangedByA06c()
        {
            // 协议核心两文件（规范化 LF 后 md5 基线；未来协议变更必须显式同步本锁并留依据）。
            // A06-e 给经验（2026-12-17 尘需求）：op8 grant_xp 扩协议/规则两文件 ⇒ md5 显式同步
            // （128592b0… → 2426d2b3… / 0bcf22f8… → 56dd55f9…），只加 op8 分支不改既有门序/限速/确认分类。
            Assert.Equal("2426d2b36e78e458d644c8ce537b396e", Md5Of(ReadSource("src", "Core", "AdminRemoteProtocol.cs")));
            Assert.Equal("56dd55f9ff0ee1823e3734ad61841549", Md5Of(ReadSource("src", "Core", "AdminRemoteRules.cs")));
        }

        [Fact]
        public void NegativeLock_RuntimeGateSaveAuditLogicIntact()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "AdminRemoteRuntime.cs"));

            // 目标端门 1 早于解析/执行（原文逐字仍在）
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            Assert.Contains("ZNetPeer serverPeer = ZNet.instance.GetServerPeer();", op);
            Assert.Contains("if (serverPeer == null || sender != serverPeer.m_uid) return;", op);
            Assert.True(op.IndexOf("sender != serverPeer.m_uid", StringComparison.Ordinal)
                < op.IndexOf("TryParseRequest(", StringComparison.Ordinal), "门 1 必须仍早于解析");
            Assert.Contains("AdminOps.RunSwitchSoul(soul, local, def, out err, out tierOnly)", op);
            Assert.Contains("AdminOps.AddRing(soul, request.Year, out detail)", op);
            Assert.Contains("AdminOps.LearnSkills(soul, request.Count, request.ForceType, null, out detail)", op);
            Assert.Contains("AdminOps.LearnSkills(soul, 1, null, request.SkillName, out detail)", op);
            Assert.Contains("AdminOps.ClearAllSkills(soul, out detail)", op);
            Assert.Contains("AdminOps.RemoveSkillOne(soul, request.SkillQuery, out removed, out detail)", op);
            Assert.Contains("bool saved = TrySavePlayerProfile(out saveError);", op);

            // 落盘：仍 SavePlayerProfile(false)
            string save = SourceLockKit.ExtractMethodBody(runtime, "private static bool TrySavePlayerProfile(out string error)");
            Assert.Contains("Game.instance.SavePlayerProfile(false);", save);
            Assert.DoesNotContain("SavePlayerProfile(true)", save);

            // 回执/超时/审计两路 + 伪造防护仍在
            string receipt = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpReceipt(long sender, string payload)");
            Assert.Contains("s_pending.TryComplete(sender, receipt.RequestId, now, out completed, out completeCode, out completeError)", receipt);
            Assert.Contains("WriteReceiptAudit(context, completed, receipt)", receipt);
            string tick = SourceLockKit.ExtractMethodBody(runtime, "public static void Tick()");
            Assert.Contains("if (s_pending.Count == 0 && s_pendingQueries.Count == 0) return;", tick);
            Assert.Contains("s_pending.Expire(now)", tick);
            Assert.Contains("WriteTimeoutAudit(context, item.RequestId)", tick);
            string audit = SourceLockKit.ExtractMethodBody(runtime,
                "private static void WriteReceiptAudit(PendingContext context, AdminRemotePendingRequest completed, AdminRemoteOpReceipt receipt)");
            Assert.Contains("AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed", audit);
            Assert.Contains("AdminRemoteAudit.ReceiptSummary(receipt)", audit);
            string snapIn = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleQuerySnapshot(long sender, string payload)");
            Assert.Contains("if (sender != query.TargetPeerId)", snapIn);
            Assert.True(snapIn.IndexOf("if (sender != query.TargetPeerId)", StringComparison.Ordinal)
                < snapIn.IndexOf("s_snapshotsByName[query.TargetName] = snapshot;", StringComparison.Ordinal),
                "快照来源校验必须仍早于缓存覆写");

            // 房主发送顺序：准入→挂起→序列化→发包（仍同序）
            string send = SourceLockKit.ExtractMethodBody(runtime,
                "public static AdminRemoteAdmission TrySendRemoteOp(string targetName, string actorName, AdminRemoteOpRequest request, string auditParam, out long requestId)");
            int admitAt = send.IndexOf("AdminRemoteRules.AdmitRequest(input)", StringComparison.Ordinal);
            int beginAt = send.IndexOf("s_pending.TryBegin(", StringComparison.Ordinal);
            int serAt = send.IndexOf("AdminRemoteProtocol.TrySerializeRequest(", StringComparison.Ordinal);
            int pkgAt = send.IndexOf("SendPackage(targetPeerId, AdminRemoteProtocol.KindOpRequest", StringComparison.Ordinal);
            Assert.True(admitAt > 0 && admitAt < beginAt && beginAt < serAt && serAt < pkgAt, "发送顺序锁必须保持");

            // 新增面仅为 UI 只读访问器/按 peer 绑定发送薄壳：无新增 RPC、无新增 catch（仍 3 处登录型）
            string coop = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            Assert.Equal(1, CountOf(coop, "AdminRemoteRuntime.RpcName"));
            Assert.Equal(3, CountOf(runtime, "catch (Exception"));
            string rawRuntime = ReadSource("src", "AdminRemoteRuntime.cs");
            Assert.Equal(3, CountOf(rawRuntime, "catch ("));
        }

        [Fact]
        public void NegativeLock_ClientCannotInitiate_StillHolds()
        {
            // 客机不能发起：面板门禁在前（GateAllows 早于远程分流）+ 运行时 ActorIsHost/SenderIsServerPeer + 快照仅房主
            string panel = SourceLockKit.StripComments(ReadSource("src", "AdminPanel.cs"));
            string exec = SourceLockKit.ExtractMethodBody(panel,
                "private static bool ExecuteAdminOp(string op, string param, Func<OpOutcome> work, Func<AdminRemoteOpRequest> remoteRequest = null)");
            int gateAt = exec.IndexOf("GateAllows(out string reason)", StringComparison.Ordinal);
            int routeAt = exec.IndexOf("TargetExecutableLocally(targetName, actor)", StringComparison.Ordinal);
            int remoteAt = exec.IndexOf("ExecuteRemoteAdminOp(", StringComparison.Ordinal);
            Assert.True(gateAt > 0 && gateAt < routeAt && routeAt < remoteAt, "门禁必须仍早于远程分流");
            string runtime = ReadSource("src", "AdminRemoteRuntime.cs");
            string send = SourceLockKit.ExtractMethodBody(runtime,
                "public static AdminRemoteAdmission TrySendRemoteOp(string targetName, string actorName, AdminRemoteOpRequest request, string auditParam, out long requestId)");
            Assert.Contains("bool isHost = ZNet.instance == null || ZNet.instance.IsServer();", send);
            Assert.Contains("ActorIsHost = isHost,", send);
            string snapshot = SourceLockKit.ExtractMethodBody(runtime, "public static bool RequestSnapshot(string targetName, string actorName)");
            Assert.Contains("if (ZNet.instance != null && !ZNet.instance.IsServer()) return false;", snapshot);
            // 绑定 peer 发送口只是作用域覆盖（try/finally 复位），不改门
            string toPeer = SourceLockKit.ExtractMethodBody(runtime,
                "public static AdminRemoteAdmission TrySendRemoteOpToPeer(long boundTargetPeerId, string targetName, string actorName,");
            Assert.Contains("try { return TrySendRemoteOp(targetName, actorName, request, auditParam, out requestId); }", toPeer);
            Assert.Contains("finally { s_boundTargetPeerId = previous; }", toPeer);
        }

        // ---------- helpers ----------

        private static string Md5Of(string text)
        {
            using (var md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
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
