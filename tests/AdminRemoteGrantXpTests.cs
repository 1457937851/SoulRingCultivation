using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // A06-e（服主远程管理加第 8 个操作「给经验」grant_xp）离线测试：
    //   ① 协议 op8 往返 / 参数域 fail-closed（0、负数、超上限、段数不符、非整数）；
    //   ② 规则层：操作码表/审计词/不可逆分类（给经验不需确认）/权限真值表含 op8/目标端收包门/审计七列；
    //   ③ 纯规则：SoulProgression.ApplyXp 升级与 LevelCap 钳制（9 环上限 100、出厂上限 99）；
    //   ④ 源码锁：AdminOps.GrantXp 复用 SoulState.AddExp 单源（与 dd_xp 同一规则层）、运行时目标端分派、
    //      面板给经验行接线/等待态禁用/uiprobe 目录与锚；
    //   ⑤ 负锁：RPC 仍 29（同一条 DdAdminRemoteOp）/ op7 仍在白名单外 / 客机仍不能发起 / 确认分类未动。
    [Collection("StaticRuntimeState")]
    public sealed class AdminRemoteGrantXpTests
    {
        // ============================================================================================
        // ① 协议 op8（kind 50 指令请求 ddaop1 第 5 段＝经验值）
        // ============================================================================================

        [Fact]
        public void Request_RoundTrip_GrantXp()
        {
            foreach (int xp in new[] { 1, 5000, AdminPanelRules.MaxGrantXp })
            {
                foreach (bool confirmed in new[] { false, true })
                {
                    AdminRemoteOpRequest req = AdminRemoteOpRequest.ForGrantXp(31L, xp, confirmed);
                    Assert.True(AdminRemoteProtocol.TrySerializeRequest(req, out string payload, out string error), error);
                    Assert.Equal("ddaop1\t31\t8\t" + (confirmed ? "1" : "0") + "\t" + xp, payload);
                    Assert.True(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string perr), perr);
                    Assert.Equal(AdminRemoteErrorCode.None, code);
                    Assert.Equal(31L, parsed.RequestId);
                    Assert.Equal(AdminRemoteOps.OpGrantXp, parsed.OpCode);
                    Assert.Equal(confirmed, parsed.Confirmed);
                    Assert.Equal(xp, parsed.XpAmount);
                }
            }
        }

        [Fact]
        public void Request_GrantXp_InvalidAmounts_FailClosed()
        {
            foreach (int bad in new[] { 0, -1, -5000, AdminPanelRules.MaxGrantXp + 1 })
            {
                var req = AdminRemoteOpRequest.ForGrantXp(1L, bad, false);
                Assert.False(AdminRemoteProtocol.ValidateRequest(req, out AdminRemoteErrorCode code, out string error), "xp=" + bad);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
                Assert.Contains("给经验数值超出域", error);
                Assert.False(AdminRemoteProtocol.TrySerializeRequest(req, out _, out _), "xp=" + bad);
                // 手工拼一个越界载荷：解析侧同样拒（fail-closed，不产出默认合法值）
                string crafted = "ddaop1\t1\t8\t0\t" + bad;
                Assert.False(AdminRemoteProtocol.TryParseRequest(crafted, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode pcode, out string perr), "crafted xp=" + bad);
                Assert.Null(parsed);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, pcode);
                Assert.Contains("给经验数值超出域", perr);
            }
        }

        [Fact]
        public void Request_GrantXp_MalformedPayloads_FailClosed()
        {
            // 段数不符（少一段 / 多一段）、非整数、请求 id 非法
            string[] badPayloads =
            {
                "ddaop1\t1\t8\t0",
                "ddaop1\t1\t8\t0\t100\textra",
                "ddaop1\t1\t8\t0\tabc",
                "ddaop1\t1\t8\t0\t1.5",
                "ddaop1\t0\t8\t0\t100",
                "ddaop1\t-1\t8\t0\t100",
                "ddaop1\t1\t8\t2\t100",
            };
            foreach (string payload in badPayloads)
            {
                Assert.False(AdminRemoteProtocol.TryParseRequest(payload, out AdminRemoteOpRequest parsed, out AdminRemoteErrorCode code, out string error), payload);
                Assert.Null(parsed);
                Assert.Equal(AdminRemoteErrorCode.InvalidParam, code);
                Assert.False(string.IsNullOrEmpty(error));
            }
            Assert.True(AdminRemoteProtocol.TrySerializeRequest(
                new AdminRemoteOpRequest { RequestId = 0, OpCode = AdminRemoteOps.OpGrantXp, XpAmount = 100 }, out _, out _) == false);
        }

        // ============================================================================================
        // ② 操作码表 / 确认分类 / 权限门 / 目标端收包门 / 审计
        // ============================================================================================

        [Fact]
        public void Ops_GrantXp_TableAndAuditMapping()
        {
            Assert.True(AdminRemoteOps.IsKnown(AdminRemoteOps.OpGrantXp));
            Assert.True(AdminRemoteOps.IsRemoteAllowed(AdminRemoteOps.OpGrantXp));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpGrantXp));   // 只增不减 ⇒ 不需确认
            Assert.Equal(AdminAuditRules.OpGrantXp, AdminRemoteOps.AuditOpOf(AdminRemoteOps.OpGrantXp));
            Assert.Equal("grant_xp", AdminAuditRules.OpGrantXp);
            Assert.Contains("给经验", AdminRemoteOps.Describe(AdminRemoteOps.OpGrantXp));
            // 确认分类未动（仍仅 1/5/6 不可逆）
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpSwitchSoul));
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpClearSkillsAll));
            Assert.True(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpClearSkillOne));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpAddRing));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpLearnSkillsRandom));
            Assert.False(AdminRemoteOps.IsIrreversible(AdminRemoteOps.OpLearnSkillsByName));
        }

        private static AdminRemoteGateInput HostTo(string target, int opCode, bool confirmed)
        {
            return new AdminRemoteGateInput
            {
                SenderIsServerPeer = true,
                ActorIsHost = true,
                TargetOnline = true,
                TargetName = target,
                LocalPlayerName = "尘",
                OpCode = opCode,
                ParamValid = true,
                Confirmed = confirmed,
                Now = 1f
            };
        }

        [Fact]
        public void Gate_GrantXp_NoConfirmationRequired_TruthTable()
        {
            // 给经验 Confirmed=false 也放行（增项）
            AdminRemoteAdmission ok = AdminRemoteRules.AdmitRequest(HostTo("朋友A", AdminRemoteOps.OpGrantXp, false));
            Assert.True(ok.Allowed);
            Assert.Equal(AdminRemoteRoute.Remote, ok.Route);
            Assert.Equal(AdminRemoteErrorCode.None, ok.Error);
            // 不可逆三操作缺确认仍被 ConfirmationMissing 拦（分类未动）
            foreach (int irreversibleOp in new[] { AdminRemoteOps.OpSwitchSoul, AdminRemoteOps.OpClearSkillsAll, AdminRemoteOps.OpClearSkillOne })
            {
                AdminRemoteAdmission denied = AdminRemoteRules.AdmitRequest(HostTo("朋友A", irreversibleOp, false));
                Assert.Equal(AdminRemoteRoute.Reject, denied.Route);
                Assert.Equal(AdminRemoteErrorCode.ConfirmationMissing, denied.Error);
            }
            // 权限/在线/参数真值项仍按原顺序生效
            AdminRemoteGateInput client = HostTo("朋友A", AdminRemoteOps.OpGrantXp, false);
            client.ActorIsHost = false;
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, AdminRemoteRules.AdmitRequest(client).Error);
            AdminRemoteGateInput notServer = HostTo("朋友A", AdminRemoteOps.OpGrantXp, false);
            notServer.SenderIsServerPeer = false;
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, AdminRemoteRules.AdmitRequest(notServer).Error);
            AdminRemoteGateInput offline = HostTo("朋友A", AdminRemoteOps.OpGrantXp, false);
            offline.TargetOnline = false;
            Assert.Equal(AdminRemoteErrorCode.TargetOffline, AdminRemoteRules.AdmitRequest(offline).Error);
            AdminRemoteGateInput badParam = HostTo("朋友A", AdminRemoteOps.OpGrantXp, false);
            badParam.ParamValid = false;
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, AdminRemoteRules.AdmitRequest(badParam).Error);
        }

        [Fact]
        public void TargetGate_GrantXp_PassesWithoutConfirmation()
        {
            string detail;
            Assert.Equal(AdminRemoteErrorCode.None, AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpGrantXp, true, false, out detail));
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, AdminRemoteRules.CheckIncomingOnTarget(false, true, AdminRemoteOps.OpGrantXp, true, false, out detail));
            Assert.Equal(AdminRemoteErrorCode.TargetPlayerMissing, AdminRemoteRules.CheckIncomingOnTarget(true, false, AdminRemoteOps.OpGrantXp, true, false, out detail));
            Assert.Equal(AdminRemoteErrorCode.InvalidParam, AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpGrantXp, false, false, out detail));
            // 不可逆三操作仍须 confirmed
            Assert.Equal(AdminRemoteErrorCode.ConfirmationMissing, AdminRemoteRules.CheckIncomingOnTarget(true, true, AdminRemoteOps.OpSwitchSoul, true, false, out detail));
        }

        [Fact]
        public void Audit_GrantXp_SevenColumns_RemoteTargetAndReceiptSummary()
        {
            var receipt = AdminRemoteOpReceipt.Success(9L, 3, 18, "W18", true, "已加经验 5000：Lv.10 -> Lv.18（当前经验 12.5，等级上限 Lv.30）");
            string line = AdminRemoteAudit.FormatReceipt(100d, AdminRemoteOps.OpGrantXp, "尘", "朋友A", "尘", "5000", receipt);
            string[] cols = line.Split(new[] { GovernanceAuditRules.FieldSeparator }, StringSplitOptions.None);
            Assert.Equal(7, cols.Length);
            Assert.Equal("grant_xp", cols[1]);
            Assert.Equal("remote:朋友A", cols[3]);
            Assert.Equal("5000", cols[4]);
            Assert.Equal(AdminAuditRules.ResultOk, cols[5]);
            Assert.Contains("目标端回执：成功", cols[6]);
            Assert.Contains("saved=true", cols[6]);
            Assert.Contains("Lv.10 -> Lv.18", cols[6]);
            Assert.Contains("当前经验", cols[6]);

            string denied = AdminRemoteAudit.FormatDenied(101d, AdminRemoteOps.OpGrantXp, "尘", "朋友A", "尘", "0",
                AdminRemoteErrorCode.InvalidParam, "给经验数值超出域");
            string[] dcols = denied.Split(new[] { GovernanceAuditRules.FieldSeparator }, StringSplitOptions.None);
            Assert.Equal(7, dcols.Length);
            Assert.Equal("grant_xp", dcols[1]);
            Assert.Equal("remote:朋友A", dcols[3]);
            Assert.Equal(AdminAuditRules.ResultDenied, dcols[5]);
            Assert.Contains("InvalidParam", dcols[6]);
        }

        // ============================================================================================
        // ③ 纯规则：加经验 → 升级 → LevelCap 钳制（SoulProgression.ApplyXp 单源）
        // ============================================================================================

        [Fact]
        public void Progression_LevelCap_AndApplyXp_ClampsAtRingCapAndMaxLevel()
        {
            Assert.Equal(10, SoulProgression.LevelCap(0, 99));
            Assert.Equal(99, SoulProgression.LevelCap(9, 99));    // 9 环本应 100，被出厂等级上限 99 封顶
            Assert.Equal(100, SoulProgression.LevelCap(9, 100));  // 9 环上限 100

            // 0 环 + 一次性加 1000 万经验：等级停在环上限 10，溢出经验被钳到当级需求量
            int level = 1;
            float exp = 10000000f;
            int levelUps = 0;
            SoulProgression.ApplyXp(99, 0, ref level, ref exp, _ => { levelUps++; });
            Assert.Equal(10, level);
            Assert.Equal(9, levelUps);
            Assert.Equal(SoulProgression.Need(10), exp, 3);

            // 9 环 + 足够升到出厂上限的经验：升到 99（出厂上限封顶）并钳经验
            level = 1; exp = 2000000f; levelUps = 0;
            SoulProgression.ApplyXp(99, 9, ref level, ref exp, _ => { levelUps++; });
            Assert.Equal(99, level);
            Assert.Equal(98, levelUps);
            Assert.True(exp <= SoulProgression.Need(99) + 0.01f);

            // 9 环 + 上限 100：升到 100 级
            level = 1; exp = 2000000f; levelUps = 0;
            SoulProgression.ApplyXp(100, 9, ref level, ref exp, _ => { levelUps++; });
            Assert.Equal(100, level);
            Assert.Equal(99, levelUps);

            // 上限以小值验证：3 环 → cap 40，加巨额经验也不能越级
            level = 1; exp = 5000000f;
            SoulProgression.ApplyXp(99, 3, ref level, ref exp, null);
            Assert.Equal(40, level);
            Assert.Equal(SoulProgression.Need(40), exp, 3);
        }

        [Fact]
        public void PanelRules_TryParseXpAmount_DomainAndFailClosed()
        {
            Assert.True(AdminPanelRules.TryParseXpAmount("1", out int v1, out _));
            Assert.Equal(1, v1);
            Assert.True(AdminPanelRules.TryParseXpAmount(" 5000 ", out int v2, out _));
            Assert.Equal(5000, v2);
            Assert.True(AdminPanelRules.TryParseXpAmount(AdminPanelRules.MaxGrantXp.ToString(), out int v3, out _));
            Assert.Equal(AdminPanelRules.MaxGrantXp, v3);

            foreach (string bad in new[] { null, "", "   ", "0", "-1", "1.5", "abc", (AdminPanelRules.MaxGrantXp + 1).ToString() })
            {
                Assert.False(AdminPanelRules.TryParseXpAmount(bad, out int amount, out string error), "raw=" + bad);
                Assert.Equal(0, amount);
                Assert.False(string.IsNullOrEmpty(error));
            }
        }

        // ============================================================================================
        // ④ 源码锁：规则层复用 / 运行时执行 / 面板与 uiprobe 接线
        // ============================================================================================

        [Fact]
        public void Source_AdminOps_GrantXp_ReusesSoulStateAddExp_SameAsDdXp()
        {
            string ops = SourceLockKit.StripComments(ReadSource("src", "AdminOps.cs"));
            string body = SourceLockKit.ExtractMethodBody(ops, "public static bool GrantXp(SoulState soul, int amount, out string detail)");
            Assert.Contains("soul.AddExp(amount);", body);
            Assert.Contains("soul.IsReadOnly", body);
            Assert.Contains("AdminPanelRules.MinGrantXp", body);
            Assert.Contains("AdminPanelRules.MaxGrantXp", body);
            Assert.Contains("soul.Level", body);
            Assert.Contains("soul.Exp", body);
            // 不复制 dd_xp/升级公式：经验累加与升级钳级由 SoulState.AddExp/SoulProgression.ApplyXp 承担
            Assert.DoesNotContain("CheckLevelUp", body);
            Assert.DoesNotContain("ApplyXp", body);
            Assert.DoesNotContain("soul.Exp +=", body);
            // 同一条规则层：dd_xp 仍调用 s.AddExp(amount)（ConsoleCommands 只读实核，本单不改）
            string console = SourceLockKit.StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string ddXp = SourceLockKit.ExtractMethodBody(console, "private static void DdXp(Terminal.ConsoleEventArgs args)");
            Assert.Contains("s.AddExp(amount);", ddXp);
        }

        [Fact]
        public void Source_Runtime_TargetExecutesGrantXp_AndReceiptCarriesNewLevelAndXp()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "AdminRemoteRuntime.cs"));
            string op = SourceLockKit.ExtractMethodBody(runtime, "private static void HandleOpRequest(long sender, string payload)");
            Assert.Contains("case AdminRemoteOps.OpGrantXp:", op);
            Assert.Contains("AdminOps.GrantXp(soul, request.XpAmount, out detail)", op);
            // 回执新等级：level 在 switch 之后从 soul 现读（与 op8 的 AddExp 结果一致），成功回执带 level + detail(含新经验)
            int switchEnd = op.IndexOf("int ringsAbsorbed = soul != null", StringComparison.Ordinal);
            int levelAt = op.IndexOf("int level = soul != null && soul.Level >= 1 ? soul.Level : 1;", StringComparison.Ordinal);
            Assert.True(switchEnd > 0 && levelAt > switchEnd, "level 必须在目标端执行（switch）之后现读");
            Assert.Contains("AdminRemoteOpReceipt.Success(request.RequestId, ringsAbsorbed, level, wuhunId, saved, fullDetail)", op);
            // 成功立刻落盘仍走同一口
            string save = SourceLockKit.ExtractMethodBody(runtime, "private static bool TrySavePlayerProfile(out string error)");
            Assert.Contains("Game.instance.SavePlayerProfile(false);", save);
            // AdminOps.GrantXp 的 detail 带新等级与新经验（回执 detail 直接带出）
            string ops = SourceLockKit.StripComments(ReadSource("src", "AdminOps.cs"));
            string body = SourceLockKit.ExtractMethodBody(ops, "public static bool GrantXp(SoulState soul, int amount, out string detail)");
            Assert.Contains("Lv.\" + levelBefore + \" -> Lv.\" + soul.Level", body);
            Assert.Contains("当前经验", body);
        }

        [Fact]
        public void Source_Panel_GrantXpRow_Wired_AndUiprobeCatalog()
        {
            string panelRaw = ReadSource("src", "AdminPanel.cs");
            string panel = SourceLockKit.StripComments(panelRaw);
            Assert.Contains("xpBtn.onClick.AddListener(OnGrantXp);", panel);
            Assert.Contains("s_grantXpBtn = xpBtn;", panel);
            Assert.Contains("case \"admin.grantxp\": return s_grantXpBtn;", panel);
            string handler = SourceLockKit.ExtractMethodBody(panel, "private static void OnGrantXp()");
            Assert.Contains("AdminAuditRules.OpGrantXp", handler);
            Assert.Contains("AdminPanelRules.TryParseXpAmount(raw, out int amount, out string err)", handler);
            Assert.Contains("AdminOps.GrantXp(soul, amount, out string detail)", handler);
            Assert.Contains("AdminRemoteOpRequest.ForGrantXp(0L, remoteAmount, false)", handler);
            Assert.Contains("ExecuteAdminOp(AdminAuditRules.OpGrantXp, param,", handler);
            string waitUi = SourceLockKit.ExtractMethodBody(panel, "private static void ApplyOpWaitUi(bool disabled)");
            Assert.Contains("s_grantXpBtn.interactable = !disabled", waitUi);

            // 计数：onClick 27（world-profiles-ui +9；TotalWiring 148，见 UiProbeWiringLockTests）/ 裸 Button 仍 2
            // [规格同步 · 2026-12-27 forge-audit] +1 onClick（s_tabAudit|ShowTab(TabAudit)，审核页签钮）⇒ 27 + 1 = 28。
            Assert.Equal(28, CountOf(panelRaw, "onClick.AddListener"));
            Assert.Equal(2, CountOf(panelRaw, "AddComponent<Button>()"));
            // uiprobe 目录新增固定条目 admin.grantxp，锚落在 NativeTab 创建行
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains("\"admin.grantxp\"", catalog);
            Assert.Contains("AddFixed(list, \"admin.grantxp\", \"admin\", UiProbeCategory.RealButton, \"A\", ExpectEnabled, \"src/AdminPanel.cs:", catalog);
        }

        // ============================================================================================
        // ⑤ 负锁：RPC 仍 29 / op7 仍白名单外 / 客机不能发起 / 确认分类未动 / 文档同步
        // ============================================================================================

        [Fact]
        public void NegativeLock_RpcStill29_SameSingleAdminRpc()
        {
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
            // 协议 kind 四类不变（op8 复用同一条 kind 50，不新增 kind）
            Assert.Equal(50, AdminRemoteProtocol.KindOpRequest);
            Assert.Equal(51, AdminRemoteProtocol.KindOpReceipt);
            Assert.Equal(52, AdminRemoteProtocol.KindQueryRequest);
            Assert.Equal(53, AdminRemoteProtocol.KindQuerySnapshot);
        }

        [Fact]
        public void NegativeLock_Op7StillNotRemote_ClientCannotInitiate()
        {
            Assert.True(AdminRemoteOps.IsKnown(AdminRemoteOps.OpSaveAsTemplate));
            Assert.False(AdminRemoteOps.IsRemoteAllowed(AdminRemoteOps.OpSaveAsTemplate));
            AdminRemoteGateInput op7 = HostTo("朋友A", AdminRemoteOps.OpSaveAsTemplate, true);
            AdminRemoteAdmission denied = AdminRemoteRules.AdmitRequest(op7);
            Assert.Equal(AdminRemoteRoute.Reject, denied.Route);
            Assert.Equal(AdminRemoteErrorCode.OpNotAllowed, denied.Error);

            AdminRemoteGateInput client = HostTo("朋友A", AdminRemoteOps.OpGrantXp, false);
            client.ActorIsHost = false;
            AdminRemoteAdmission clientDenied = AdminRemoteRules.AdmitRequest(client);
            Assert.Equal(AdminRemoteRoute.Reject, clientDenied.Route);
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied, clientDenied.Error);
            // 目标端门 1：非服务器 peer 发的给经验包被拒
            string detail;
            Assert.Equal(AdminRemoteErrorCode.PermissionDenied,
                AdminRemoteRules.CheckIncomingOnTarget(false, true, AdminRemoteOps.OpGrantXp, true, false, out detail));
        }

        [Fact]
        public void Docs_GrantXp_ContractManualCountsSynced()
        {
            string contract = ReadSource("docs", "参数契约.md");
            int start = contract.IndexOf("## 22. 服主远程管理", StringComparison.Ordinal);
            Assert.True(start > 0);
            int end = contract.IndexOf("\n## 23.", start, StringComparison.Ordinal);
            string sec22 = end > start ? contract.Substring(start, end - start) : contract.Substring(start);
            Assert.Contains("8 给经验", sec22);
            Assert.Contains("grant_xp", sec22);
            Assert.Contains("MaxGrantXp", sec22);
            Assert.Contains("10000000", sec22);
            Assert.Contains("SoulState.AddExp", sec22);

            string manual = ReadSource("docs", "玩家手册.md");
            int mstart = manual.IndexOf("### 3.12 服主远程管理", StringComparison.Ordinal);
            Assert.True(mstart > 0);
            int mend = manual.IndexOf("\n---", mstart, StringComparison.Ordinal);
            string sec312 = mend > mstart ? manual.Substring(mstart, mend - mstart) : manual.Substring(mstart);
            Assert.Contains("给经验", sec312);
            Assert.Contains("≥70 级", sec312);
            Assert.Contains("第 7 魂技位", sec312);
            Assert.Contains("给经验只解决等级", sec312);
            Assert.Contains("按名加技", sec312);

            string handoff = ReadSource("docs", "项目交接.md");
            Assert.Contains("uiprobe 元素 215（FixedKey 186", handoff);
            Assert.Contains("`src` 锚 215 条 23 宿主", handoff);
            Assert.Contains("离线展开 304", handoff);
            Assert.Contains("接线条目 TotalWiring 149／", handoff);   // world-profiles-ui +9（139→148；同批把文档旧值 137 统一到实值）
        }

        // ---------- helpers ----------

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
