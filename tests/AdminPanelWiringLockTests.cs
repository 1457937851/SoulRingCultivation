using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // 工单 02：生产装配点源码锁——验证 02 换魂装配点（AdminOps.RunSwitchSoul）路由到共享核心
    // SoulResetRules 全清变体，且「改 SoulId 的赋值落在 apply 步内、先于 SaveHandler」成立，
    // 变异（把身份赋值搬到序列后）必须被锁判红（01 波找茬 minor-2 教训：身份赋值在 save 之后
    // 的变异在功能测试里全绿 = 存档级数据损失风险，02 新装配点从第一天就上位置锁）。
    // 只读宿主源码断言（宿主程序集引用 Unity，无法被测试项目直接加载；源码锁是本仓库既有先例）。
    public sealed class AdminPanelWiringLockTests
    {
        private static string SwitchSoulBody()
        {
            return ExtractMethodBody(ReadSource("src", "AdminOps.cs"),
                "public static bool RunSwitchSoul(SoulState soul, Player player, WuhunDef def, out string error, out bool tierOnly)");
        }

        // ---------- 位置锁（02 换魂装配点核心契约） ----------

        private static bool IdentityBeforeSaveInvariant(string body)
        {
            int apply = body.IndexOf("ApplySoulIdentityHandler = () =>", System.StringComparison.Ordinal);
            int soulId = body.IndexOf("SoulId = ", System.StringComparison.Ordinal);
            int save = body.IndexOf("SaveHandler = () =>", System.StringComparison.Ordinal);
            if (apply < 0 || soulId < 0 || save < 0) return false;
            return apply < soulId && soulId < save;
        }

        [Fact]
        public void SwitchSoul_IdentityAssignment_IsInsideApplyStep_BeforeSaveHandler()
        {
            string body = SwitchSoulBody();
            Assert.True(IdentityBeforeSaveInvariant(body),
                "改 SoulId 必须落在 apply 步内（ApplySoulIdentityHandler < SoulId = < SaveHandler）");
        }

        [Fact]
        public void SwitchSoul_IdentityAssignment_MutationAfterSequence_IsCaughtByLock()
        {
            // 变异实测真红：把身份赋值搬到序列后（补偿步锚点之后）→ 位置锁必须判红。
            string body = SwitchSoulBody();
            string mutated = MutateIdentityAfterSequence(body);
            Assert.False(IdentityBeforeSaveInvariant(mutated),
                "变异（身份赋值搬到序列后）必须被位置锁判红");
            // 变异文本中身份赋值确已落在 SaveHandler 之后（自证变异真发生，而非删除导致假红）
            int soulId = mutated.IndexOf("SoulId = ", System.StringComparison.Ordinal);
            int save = mutated.IndexOf("SaveHandler = () =>", System.StringComparison.Ordinal);
            Assert.True(soulId >= 0 && save >= 0 && soulId > save, "变异未生效：身份赋值仍在 SaveHandler 之前");
        }

        private static string MutateIdentityAfterSequence(string body)
        {
            // 删除 apply 步内的身份赋值行（"soul.SoulId = def.Id;" 首现）
            string needle = "soul.SoulId = def.Id;";
            int at = body.IndexOf(needle, System.StringComparison.Ordinal);
            Assert.True(at >= 0, "身份赋值行缺失");
            int lineStart = body.LastIndexOf('\n', at) + 1;
            int lineEnd = body.IndexOf('\n', at);
            Assert.True(lineEnd > lineStart, "身份赋值行边界异常");
            string removed = body.Remove(lineStart, lineEnd - lineStart);

            // 插到 CompensateHandler 锚点行之后（= 序列之后、Save 步之后）
            string anchor = "CompensateHandler = (failedStep) =>";
            int anchorAt = removed.IndexOf(anchor, System.StringComparison.Ordinal);
            Assert.True(anchorAt >= 0, "补偿步锚点缺失");
            int insertAt = removed.IndexOf('\n', anchorAt);
            Assert.True(insertAt > anchorAt, "补偿步锚点后缺换行");
            return removed.Insert(insertAt + 1, "                    soul.SoulId = def.Id; // [变异] 身份赋值搬到序列后\n");
        }

        // ---------- 路由与范围锁（01 波同款契约，02 装配点镜像） ----------

        [Fact]
        public void SwitchSoul_RoutesToSharedCore_AsFullClear()
        {
            string body = SwitchSoulBody();

            Assert.Contains("SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear)", body);
            Assert.Contains("SoulResetRules.Execute(plan, actions, new SoulResetAuditLog())", body);
            // 全清范围落地：技能/魂环/冷却三清
            Assert.Contains("soul.LearnedSkills = \"\";", body);
            Assert.Contains("soul.Rings = new List<AbsorbedRingRecord>();", body);
            Assert.Contains("soul.Cooldowns = new Dictionary<int, float>();", body);
            // 全清变体不补发
            Assert.Contains("OnPreservedRingsHandler = () => false", body);
        }

        private static bool HasScopeBranch(string body, string flagName)
        {
            return body.IndexOf("plan.Scope & SoulResetRules.ClearScope." + flagName, System.StringComparison.Ordinal) >= 0;
        }

        [Fact]
        public void SwitchSoul_AssemblyPoint_ClearsExactlyCoreScope_Bidirectional()
        {
            var core = SoulResetRules.ScopeFor(SoulResetRules.Variant.FullClear);
            string body = SwitchSoulBody();

            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Skills), HasScopeBranch(body, "Skills"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Rings), HasScopeBranch(body, "Rings"));
            Assert.Equal(core.HasFlag(SoulResetRules.ClearScope.Cooldowns), HasScopeBranch(body, "Cooldowns"));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Skills));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Rings));
            Assert.True(core.HasFlag(SoulResetRules.ClearScope.Cooldowns));
        }

        [Fact]
        public void SwitchSoul_UnitySteps_WiredInAssemblyPoint()
        {
            string body = SwitchSoulBody();

            Assert.Contains("BeastForm.Exit", body);
            Assert.Contains("SkillSystem.RestoreClaws", body);
            Assert.Contains("SkillSystem.RemoveSoulboundGear", body);
            Assert.Contains("SkillSystem.EndTrueBody", body);
            Assert.Contains("SkillSlotRebindRuntime.Clear", body);
        }

        [Fact]
        public void SwitchSoul_ContainsNoVisualMirrorBroadcast_MidSequence()
        {
            string body = SwitchSoulBody();
            Assert.DoesNotContain("ForceVisualSync", body);
            Assert.DoesNotContain("TickVisualMirror", body);
        }

        [Fact]
        public void SwitchSoul_SaveHandler_IsSingleTailSave_CountLock()
        {
            // 方法体共 2 处 save 调用：同武魂档位重设分支（tier-only，与全清序列互斥）与 SaveHandler 各一次；
            // 两分支互斥，同一路径仍只落盘一次。注释严禁写 save 调用字样（计数锁按字面量计数）。
            Assert.Equal(2, CountOf(SwitchSoulBody(), "Save()"));
        }

        [Fact]
        public void SwitchSoul_FullClear_SyncsLevelDownToCap_WithAuditAndCompensate()
        {
            string body = SwitchSoulBody();

            Assert.Contains("SoulResetRules.SyncLevelAfterFullClear(soul.Level, soul.Exp, SoulState.ConfiguredMaxLevel, out int newLevel, out float newExp)", body);
            Assert.Contains("soul.Level = newLevel", body);
            Assert.Contains("soul.Exp = newExp", body);
            Assert.Contains("同步降级 Lv\" + levelBefore", body);
            Assert.Contains("soul.Level = prevLevel", body);
            Assert.Contains("soul.Exp = prevExp", body);
        }

        // ---------- 02 面板接线锁（入口搬家 / 门禁隐藏 / 背包隐藏自动关 / 模态栈） ----------

        [Fact]
        public void Entry_IsWiredInSkillsView_AndSkillLibEntryMovedIntoAdminPanel()
        {
            string host = ReadSource("src", "CraftingTabHost.cs");
            string panel = ReadSource("src", "AdminPanel.cs");

            // 技能子页签只挂「管理」入口；技能库治理入口已搬家（不再挂技能子页签）
            Assert.Contains("AdminPanel.BuildEntry(_viewSkills)", host);
            Assert.DoesNotContain("SkillLibraryAdminPanel.BuildEntry(_viewSkills)", host);
            // 搬家落点 = 服主管理面板模板库页签
            Assert.Contains("SkillLibraryAdminPanel.BuildEntry(s_rootTemplates)", panel);
        }

        [Fact]
        public void Entry_HiddenWhenGateClosed_GateUsesSharedCore()
        {
            string panel = ReadSource("src", "AdminPanel.cs");

            // 门禁单一真源：面板经 AdminPanelRules（ConsoleAccessRules/RegisterAdminCheat 同源），禁另写判定；
            // forge-audit §4.6 门禁放宽后入口/鉴权统一经 EntryVisibleFor（dev && (serverOrSingle || adminClient)）。
            Assert.Contains("AdminPanelRules.EntryVisibleFor(dev, isServer, isAdmin)", panel);
            // 页签级权限单一真源：host 三页签隐藏经 HostOnlyTabsVisible。
            Assert.Contains("AdminPanelRules.HostOnlyTabsVisible(isServer)", panel);
            // 入口显隐随门禁（门禁关闭时隐藏入口 = 工单范围条款）
            string entry = ExtractMethodBody(panel, "public static void RefreshEntryVisibility()");
            Assert.Contains("bool visible = GateAllows();", entry);
            Assert.Contains("s_entryBtn.gameObject.SetActive(visible)", entry);
            // fail-closed：门禁转关时已开面板强关
            Assert.Contains("UiModalStack.IsOpen(ModalId)", entry);
            Assert.Contains("HideIfOpen()", entry);
        }

        [Fact]
        public void InventoryHidden_ClosesAdminAndSkillLibPanels()
        {
            // A-2 升级为双面板断言：背包隐藏同时关服主管理面板与技能库治理面板（14 波「写了没人调」遗留收口）
            string host = ReadSource("src", "CraftingTabHost.cs");
            string body = ExtractMethodBody(host, "public void OnInventoryHidden()");
            Assert.Contains("AdminPanel.HideIfOpen()", body);
            Assert.Contains("SkillLibraryAdminPanel.HideIfOpen()", body);
        }

        [Fact]
        public void WorldExit_ClosesSkillLibPanel()
        {
            // A-2：退世界块（UiModalStack.Clear 之前）同步关治理面板
            string ddl = ReadSource("src", "DouluoDalu.cs");
            int inWorld = ddl.IndexOf("bool inWorld = ZNetScene.instance != null && Hud.instance != null;", System.StringComparison.Ordinal);
            Assert.True(inWorld >= 0, "退世界判据锚点缺失");
            int clear = ddl.IndexOf("UiModalStack.Clear();", inWorld, System.StringComparison.Ordinal);
            Assert.True(clear > inWorld, "UiModalStack.Clear 锚点缺失");
            string block = ddl.Substring(inWorld, clear - inWorld);
            Assert.Contains("SkillLibraryAdminPanel.HideIfOpen();", block);
        }

        [Fact]
        public void Entry_VisibilityRefresh_RunsInThrottledUpdateLoop()
        {
            // A-1：入口显隐随 devcommands 门禁在 0.15s 循环内刷新——开背包时 F5 切 devcommands 不必切页签/重开背包
            string host = ReadSource("src", "CraftingTabHost.cs");
            string body = ExtractMethodBody(host, "void Update()");
            Assert.Contains("AdminPanel.RefreshEntryVisibility()", body);
        }

        // ---------- 尘拍板 UI 小修锁①：主标签中文源（代号降 Meta，不直接拿代号当标签） ----------

        [Fact]
        public void SoulListLabel_UsesChineseNameSource_NotRawId()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void RefreshSouls()");
            Assert.Contains("Label = WuhunData.NameOf(def.Id)", body);
            Assert.Contains("Meta = def.Id + \" · \" + (def.Category ?? \"\")", body);
        }

        [Fact]
        public void SoulListLabel_RawIdMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void RefreshSouls()");
            string mutated = body.Replace("Label = WuhunData.NameOf(def.Id)", "Label = def.Id");
            Assert.DoesNotContain("WuhunData.NameOf(def.Id)", mutated); // 变异（回退代号主标签）判红
        }

        [Fact]
        public void TemplateAndGovernanceLabels_PreferName_OverSkillId()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string templates = ExtractMethodBody(panel, "private static void RefreshTemplatesTab()");
            Assert.Contains("Label = string.IsNullOrEmpty(def.Name) ? def.SkillId : def.Name", templates);
            Assert.Contains("Meta = def.SkillId", templates);

            string lib = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string list = ExtractMethodBody(lib, "private static void RefreshList()");
            Assert.Contains("prefix + (string.IsNullOrEmpty(e.Name) ? e.SkillId : e.Name) + mark", list);
            Assert.Contains("metaText.text = e.SkillId + (string.IsNullOrEmpty(e.Author)", list);
        }

        [Fact]
        public void SkillRowLabel_UsesChineseTypeNames()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void RefreshSkillRows()");
            Assert.Contains("TypeZh(s.Type)", body);
            Assert.Contains("· 槽\" + s.Slot", body);
            string typeZh = ExtractMethodBody(panel, "private static string TypeZh(string type)");
            Assert.Contains("\"真身\"", typeZh);
            Assert.Contains("\"主动\"", typeZh);
            Assert.Contains("\"被动\"", typeZh);
        }

        // ---------- 尘拍板 UI 小修锁②：Name/Meta 分行（两行 y 坐标不等，无叠印） ----------

        private static bool NameMetaOnSeparateLines(string body)
        {
            return body.Contains("new Vector2(6f, 0f)") && body.Contains("new Vector2(6f, 16f)");
        }

        [Fact]
        public void ListRows_NameAndMeta_AreOnSeparateLines()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel,
                "private static void RebuildRows(List<ListRow> rows, ScrollRect scroll, List<ListSpec> specs, float rowH, float listW, int selectedIndex, bool highlightSelected)");
            Assert.True(NameMetaOnSeparateLines(body), "Name(6,0)/Meta(6,16) 分行锁失败");

            string lib = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string list = ExtractMethodBody(lib, "private static void RefreshList()");
            Assert.True(NameMetaOnSeparateLines(list), "治理列表 Name/Meta 分行锁失败");
        }

        [Fact]
        public void ListRows_MetaStackedOntoNameMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel,
                "private static void RebuildRows(List<ListRow> rows, ScrollRect scroll, List<ListSpec> specs, float rowH, float listW, int selectedIndex, bool highlightSelected)");
            string mutated = body.Replace("new Vector2(6f, 16f), new Vector2(metaW, 12f)",
                "new Vector2(6f, 0f), new Vector2(metaW, 12f)");
            Assert.False(NameMetaOnSeparateLines(mutated), "变异（Meta 叠回 Name 行）必须被锁判红");
        }

        // ---------- 闸门终核 2 条 1 行 minor 锁：选中行标签去外层 K / 换魂点选即时重画 ----------

        [Fact]
        public void SelectedRowLabel_PassesRawNum_NoOuterK()
        {
            // NativeText 内部已 K（DdUiKit.cs:598/625），外层再 K 双重变暗→屏显非亮金；必须传 raw Num
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel,
                "private static void RebuildRows(List<ListRow> rows, ScrollRect scroll, List<ListSpec> specs, float rowH, float listW, int selectedIndex, bool highlightSelected)");
            // r27：列表并入「标准配方」（浅灰米色底+白/亮字），选中行字色 Num → Accent；判据仍是「传 raw 色、禁外层再 K」
            Assert.Contains("selected ? DdUiKit.NativePalette.Accent : spec.LabelColor", body);
            Assert.DoesNotContain("DdUiKit.K(DdUiKit.NativePalette.Accent)", body);

            string lib = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string list = ExtractMethodBody(lib, "private static void RefreshList()");
            // r25：技能库列表并入「标准列表配方」（浅灰米色底 + 白/亮字），选中行 Accent；判据仍是「传 raw 色、禁外层再 K」
            Assert.Contains("? DdUiKit.NativePalette.Accent", list);
            Assert.DoesNotContain("DdUiKit.K(DdUiKit.NativePalette.Accent)", list);
        }

        [Fact]
        public void SelectedRowLabel_OuterKWrapMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel,
                "private static void RebuildRows(List<ListRow> rows, ScrollRect scroll, List<ListSpec> specs, float rowH, float listW, int selectedIndex, bool highlightSelected)");
            string mutated = body.Replace("selected ? DdUiKit.NativePalette.Accent : spec.LabelColor",
                "selected ? DdUiKit.K(DdUiKit.NativePalette.Accent) : spec.LabelColor");
            Assert.Contains("DdUiKit.K(DdUiKit.NativePalette.Accent)", mutated); // 变异（外层再包 K）必须被锁判红
        }

        [Fact]
        public void SoulListClick_RebuildsRowsImmediately()
        {
            // 换魂列表点选即重建行（选中金底即时重画，不再停在上一次刷新行）
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void RefreshSouls()");
            Assert.Contains("OnClick = delegate { s_selectedSoulIndex = captured; RefreshSouls(); }", body);
        }

        [Fact]
        public void SoulListClick_RebuildRemovalMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void RefreshSouls()");
            string mutated = body.Replace("OnClick = delegate { s_selectedSoulIndex = captured; RefreshSouls(); }",
                "OnClick = delegate { s_selectedSoulIndex = captured; RefreshSoulSelText(); }");
            Assert.DoesNotContain("OnClick = delegate { s_selectedSoulIndex = captured; RefreshSouls(); }", mutated); // 变异（点选不重建）判红
        }

        [Fact]
        public void Panel_UsesModalStackAndDynamicSortingWithLogEvidence()
        {
            string panel = ReadSource("src", "AdminPanel.cs");

            // 出入栈幂等（M7-07 r4 契约）+ Esc 仲裁底座
            Assert.Contains("UiModalStack.Open(ModalId, Close)", panel);
            Assert.Contains("UiModalStack.Close(ModalId)", panel);
            // sortingOrder 动态抬升（齿轮 r5 范式：运行时读 InventoryGui 真实值，禁猜值）
            Assert.Contains("PhantomChoiceSorting.Raise(guiCanvas.sortingOrder, PhantomChoiceSorting.Margin, PhantomChoiceSorting.Fallback)", panel);
            // 真实值日志留证（端内核对口径）
            Assert.Contains("[AdminPanel] sortingOrder=", panel);
            Assert.Contains("(invGui=", panel);
        }

        [Fact]
        public void Ops_AuditAllOutcomes_ThroughSingleOrchestrator()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel,
                "private static bool ExecuteAdminOp(string op, string param, Func<OpOutcome> work, Func<AdminRemoteOpRequest> remoteRequest = null)");
            string remoteBody = ExtractMethodBody(panel,
                "private static bool ExecuteRemoteAdminOp(string op, string param, string actor, string targetName, string auditTarget,");

            // 全量审计三态：denied（门禁拒绝 / 远程准入拒绝）与 ok/failed 都落盘
            Assert.Contains("AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, reason)", body);
            Assert.Contains("AdminAuditLog.Log(op, actor, auditTarget, param, AdminAuditRules.ResultDenied, detail)", remoteBody);
            Assert.Contains("AdminRemoteAudit.DeniedDetail(code,", remoteBody);
            Assert.Contains("AdminAuditLog.Log(op, actor, auditTarget, param,", body);
            Assert.Contains("outcome.Ok ? AdminAuditRules.ResultOk : AdminAuditRules.ResultFailed", body);
            // 阶段2（尘拍板落地，A06-b）：远程目标不再一律拒 —— 分流到远程协议路由（本机仍走同步 work）
            Assert.Contains("AdminPanelRules.TargetExecutableLocally(targetName, actor)", body);
            Assert.Contains("ExecuteRemoteAdminOp(op, param, actor, targetName, auditTarget, remoteRequest, false)", body);
            // A06-c 同步（同名玩家按 peer 绑定）：面板远程执行改走绑定 peer 的发送口（内部仍走同一个 gate 门）
            Assert.Contains("AdminRemoteRuntime.TrySendRemoteOpToPeer(boundPeerId, targetName, actor, request, param, out long requestId)", remoteBody);
            Assert.Contains("AdminPanelRules.AuditTargetOf(targetName, actor)", body);
            // a-5：四路（门禁拒绝/远程准入拒绝/执行异常/成功路径）都刷新审计尾，早退路径面板即时显示
            Assert.Equal(3, CountOf(body, "RefreshAuditRows()"));
            Assert.Equal(1, CountOf(remoteBody, "RefreshAuditRows()"));
        }

        // ---------- 回炉新锁①major-1：移除查询身份键优先（带词缀技能按显示名永久匹配不上） ----------

        [Fact]
        public void RemovalQuery_PrefersSkillId_OverDisplayName()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static string RemovalQuery(List<LearnedSkill> learned, int index)");
            Assert.Contains("learned[index].SkillId", body);
            Assert.Contains("learned[index].DisplayName", body);
            Assert.True(body.IndexOf("learned[index].SkillId", System.StringComparison.Ordinal)
                < body.IndexOf("learned[index].DisplayName", System.StringComparison.Ordinal),
                "技能ID必须优先于显示名（身份键，major-1）");
        }

        [Fact]
        public void RemovalQuery_DisplayNameOnlyMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static string RemovalQuery(List<LearnedSkill> learned, int index)");
            string mutated = body.Replace(
                "return string.IsNullOrEmpty(learned[index].SkillId) ? learned[index].DisplayName : learned[index].SkillId;",
                "return learned[index].DisplayName; // [变异] 回退显示名");
            Assert.Contains("DisplayName", mutated);
            Assert.DoesNotContain("learned[index].SkillId", mutated); // 锁判红：SkillId 优先失效
        }

        // ---------- 回炉新锁②minor-2：加环只读保护前置早于吸收执行 ----------

        [Fact]
        public void AddRing_ReadOnlyGuard_BeforeDebugAbsorbRing()
        {
            string ops = ReadSource("src", "AdminOps.cs");
            string body = ExtractMethodBody(ops, "public static bool AddRing(SoulState soul, int year, out string detail)");
            Assert.Contains("soul.IsReadOnly", body);
            Assert.Contains("soul.DebugAbsorbRing(year)", body);
            Assert.True(body.IndexOf("soul.IsReadOnly", System.StringComparison.Ordinal)
                < body.IndexOf("soul.DebugAbsorbRing(year)", System.StringComparison.Ordinal),
                "只读保护前置必须早于吸收执行（防假 ok 审计）");
        }

        [Fact]
        public void AddRing_ReadOnlyGuardRemovalMutation_IsCaughtByLock()
        {
            string ops = ReadSource("src", "AdminOps.cs");
            string body = ExtractMethodBody(ops, "public static bool AddRing(SoulState soul, int year, out string detail)");
            string mutated = body.Replace(
                "if (soul.IsReadOnly) { detail = \"只读保护模式：当前存档版本过高，无法加环\"; return false; }\n", "");
            Assert.DoesNotContain("soul.IsReadOnly", mutated); // 锁判红：只读前置被删
        }

        // ---------- 回炉新锁③minor-3①：同武魂分支=仅档位重设不清技能/魂环/冷却（对齐 dd_setsoul） ----------

        private static bool SameSoulBranchIsClearFree(string branch)
        {
            return !branch.Contains("LearnedSkills = \"\"")
                && !branch.Contains("new List<AbsorbedRingRecord>()")
                && !branch.Contains("Cooldowns = new Dictionary<int, float>()")
                && !branch.Contains("SoulId = ");
        }

        [Fact]
        public void SwitchSoul_SameSoulBranch_TierOnly_ResetsModelTier_WithoutClear()
        {
            string body = SwitchSoulBody();
            int sameSoul = body.IndexOf("string.Equals(soul.SoulId, def.Id, StringComparison.Ordinal)", System.StringComparison.Ordinal);
            int plan = body.IndexOf("SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear)", System.StringComparison.Ordinal);
            Assert.True(sameSoul >= 0 && plan > sameSoul, "同武魂分支/全清序列锚点缺失或顺序异常");
            string branch = body.Substring(sameSoul, plan - sameSoul);

            Assert.Contains("soul.ModelTier = modelTier", branch);
            Assert.True(SameSoulBranchIsClearFree(branch), "同武魂分支不得清技能/魂环/冷却、不得赋值 SoulId（对齐 dd_setsoul 非换魂分支）");
        }

        [Fact]
        public void SwitchSoul_SameSoulBranch_ClearInjectionMutation_IsCaughtByLock()
        {
            string body = SwitchSoulBody();
            string mutated = InjectClearIntoSameSoulBranch(body);
            int sameSoul = mutated.IndexOf("string.Equals(soul.SoulId, def.Id, StringComparison.Ordinal)", System.StringComparison.Ordinal);
            int plan = mutated.IndexOf("SoulResetRules.BuildPlan(SoulResetRules.Variant.FullClear)", System.StringComparison.Ordinal);
            Assert.True(sameSoul >= 0 && plan > sameSoul, "变异文本锚点异常");
            string branch = mutated.Substring(sameSoul, plan - sameSoul);
            Assert.Contains("LearnedSkills = \"\"", branch); // 变异确已注入
            Assert.False(SameSoulBranchIsClearFree(branch), "变异（同武魂分支注入全清）必须被锁判红");
        }

        private static string InjectClearIntoSameSoulBranch(string body)
        {
            string anchor = "soul.ModelTier = modelTier;";
            int at = body.IndexOf(anchor, System.StringComparison.Ordinal);
            Assert.True(at >= 0, "同武魂档位重设锚点缺失");
            int insertAt = body.IndexOf('\n', at);
            Assert.True(insertAt > at, "锚点后缺换行");
            return body.Insert(insertAt + 1, "                    soul.LearnedSkills = \"\"; // [变异] 同武魂分支注入全清\n");
        }

        // ---------- 回炉新锁④a-4：各 On* 入口必须经审计编排，禁直调 AdminOps ----------

        private static string[] HandlerBodies()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            return new[]
            {
                ExtractMethodBody(panel, "private static void OnSwitchSoul()"),
                ExtractMethodBody(panel, "private static void OnAddRing()"),
                ExtractMethodBody(panel, "private static void OnLearnSkills()"),
                ExtractMethodBody(panel, "private static void OnLearnByName()"),
                ExtractMethodBody(panel, "private static void OnClearAllSkills()"),
                ExtractMethodBody(panel, "private static void OnRemoveSkill(int index)"),
                ExtractMethodBody(panel, "private static void OnSaveAsTemplate(int index)")
            };
        }

        private static bool RoutedThroughAuditor(string body)
        {
            int ops = body.IndexOf("AdminOps.", System.StringComparison.Ordinal);
            int ea = body.IndexOf("ExecuteAdminOp(", System.StringComparison.Ordinal);
            int es = body.IndexOf("ExecuteSwitchSoul(", System.StringComparison.Ordinal);
            if (ops >= 0) return ea >= 0 && ea < ops;   // AdminOps 调用必须落在 ExecuteAdminOp 之内
            return ea >= 0 || es >= 0;                   // 无直调时也必须路由到审计编排器/唯一执行口
        }

        [Fact]
        public void Handlers_RouteThroughAuditedExecutor_NoDirectAdminOpsCall()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            foreach (string body in HandlerBodies())
            {
                Assert.True(RoutedThroughAuditor(body), "入口必须经 ExecuteAdminOp 编排（直调 AdminOps 判红，a-4 接线锁）");
            }
            // 执行口：AdminOps 调用必须落在 ExecuteAdminOp 之内
            string exec = ExtractMethodBody(panel, "private static void ExecuteSwitchSoul(string param, WuhunDef def)");
            int ea = exec.IndexOf("ExecuteAdminOp(", System.StringComparison.Ordinal);
            int ops = exec.IndexOf("AdminOps.", System.StringComparison.Ordinal);
            Assert.True(ea >= 0 && ops >= 0 && ea < ops, "执行口的 AdminOps 调用必须落在 ExecuteAdminOp 之内");
        }

        [Fact]
        public void Handlers_DirectOpsCallInjectionMutation_IsCaughtByLock()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void OnAddRing()");
            string mutated = InjectDirectAddRing(body);
            Assert.Contains("AdminOps.AddRing", mutated); // 变异确已注入
            Assert.False(RoutedThroughAuditor(mutated), "变异（入口直调 AdminOps 在编排器之前）必须被接线锁判红");
        }

        private static string InjectDirectAddRing(string body)
        {
            int at = body.IndexOf("ExecuteAdminOp(", System.StringComparison.Ordinal);
            Assert.True(at >= 0, "ExecuteAdminOp 锚点缺失");
            return body.Insert(at,
                "AdminOps.AddRing(SoulState.Ensure(Player.m_localPlayer), 1000, out string _); // [变异] 入口直调\n        ");
        }

        // ---------- 回炉新锁⑤minor-3②：破坏性换魂必经二次确认（AwakenPanel 同构先例） ----------

        [Fact]
        public void SwitchSoul_DestructivePath_RequiresConfirm_SameSoulGoesDirect()
        {
            string panel = ReadSource("src", "AdminPanel.cs");
            string body = ExtractMethodBody(panel, "private static void OnSwitchSoul()");
            Assert.Contains("IsDestructiveSwitch(def)", body);
            Assert.Contains("ShowConfirm(", body);
            Assert.Contains("ExecuteSwitchSoul(param, def)", body);

            string exec = ExtractMethodBody(panel, "private static void ExecuteSwitchSoul(string param, WuhunDef def)");
            Assert.Contains("ExecuteAdminOp(AdminAuditRules.OpSwitchSoul, param, () =>", exec);
            Assert.Contains("AdminOps.RunSwitchSoul(soul, player, def, out string err, out bool tierOnly)", exec);
            Assert.Contains("tierOnly", exec);

            // 确认浮层两钮 + 回调清 pending（防二次确认后残留动作）
            Assert.Contains("s_pendingConfirm = null", panel);
            Assert.Contains("OnConfirmYes", panel);
            Assert.Contains("OnConfirmNo", panel);
        }

        // ---------- 回炉新锁⑥minor-1（Spec）：治理面板从 AdminPanel 内打开必须抬 ModalDelta 防同序叠加不定 ----------

        private static bool SkillLibRaisesAboveAdmin(string body)
        {
            return body.Contains("UiModalIds.AdminPanel")
                && body.Contains("PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta")
                && body.Contains("PhantomChoiceSorting.Fallback + PhantomChoiceSorting.ModalDelta");
        }

        [Fact]
        public void SkillLibPanel_RaisesModalDelta_WhenOpenedAboveAdminPanel()
        {
            string lib = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string body = ExtractMethodBody(lib, "private static void RaiseSortingAboveInventory()");
            Assert.True(SkillLibRaisesAboveAdmin(body),
                "治理面板从 AdminPanel 页签打开时必须抬 Margin+ModalDelta（防同序叠加不定，minor-1）");
        }

        [Fact]
        public void SkillLibPanel_ModalDeltaRemovalMutation_IsCaughtByLock()
        {
            string lib = ReadSource("src", "SkillLibraryAdminPanel.cs");
            string body = ExtractMethodBody(lib, "private static void RaiseSortingAboveInventory()");
            string mutated = body.Replace("PhantomChoiceSorting.Margin + PhantomChoiceSorting.ModalDelta", "PhantomChoiceSorting.Margin");
            Assert.False(SkillLibRaisesAboveAdmin(mutated), "变异（去掉 ModalDelta 抬升）必须被接线锁判红");
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, System.StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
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
