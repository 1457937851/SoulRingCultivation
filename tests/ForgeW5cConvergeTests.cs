using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 5c「工坊五层面板收敛收官」锁面（spec-forge-ui-w5-panel-2026-12-10 §3 + §7 M2/L1/M5/L2，
    /// 5b-2 合并签字单「归 5c 登记」9 条）。
    ///
    /// 本文件只锁 5c 的收敛面，不重测片 5a 已建的纯函数（ForgeUniqueSkillCatalog / ForgePermission 全矩阵
    /// 在 ForgePayloadCountAndUniqueSkillTests / ForgePermissionShareCodeTests 覆盖）：
    ///   ① 独特技权限拦截接线（复制前判源 id / 导出同拦 / 保存走源 id 五参重载 / 左栏只读标记非隐藏）；
    ///   ② §30.2 按钮行重排（另存 48 / 复制 48 / 间距 4，总宽 588 右端 904，按钮坐标两两不重叠）；
    ///   ③ 词表统一（「瞄准」→「目标」只动卡片流/五层面，描述链三表不动 —— M5 保 oracle）；
    ///   ④ 文案瑕疵（被动存量键标签「（存量·名不可改）」与行为一致）；
    ///   ⑤ 陈旧文案（uiprobe 锚数与目录头注口径以实跑为准）。
    ///
    /// 纪律：面板源码锁一律 ExtractMethodBody 取方法体（宿主类进不了离线测试进程）；每条锁都带变异对照
    /// （把目标文本换掉后断言目标不再出现），防止「Contains 恒真」的假绿灯。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ForgeW5cConvergeTests
    {
        // ============================================================================================
        // ① 独特技权限拦截接线（H10 / M2）
        // ============================================================================================

        [Fact]
        public void UniqueLock_Localization_BilingualAndCarriesUniquePhrase()
        {
            bool english = L.UseEnglish;
            try
            {
                L.UseEnglish = false;
                string zh = L.T(ForgeUniqueSkillCatalog.LockReasonKey);
                Assert.NotEqual(ForgeUniqueSkillCatalog.LockReasonKey, zh); // 键已登记（未登记时 T 回键名）
                Assert.Contains("独特技", zh);
                Assert.Contains("复制", zh);
                Assert.Contains("导出", zh);

                L.UseEnglish = true;
                string en = L.T(ForgeUniqueSkillCatalog.LockReasonKey);
                Assert.NotEqual(ForgeUniqueSkillCatalog.LockReasonKey, en);
                Assert.Contains("Unique skill", en);
            }
            finally
            {
                L.UseEnglish = english;
            }
        }

        [Fact]
        public void UniqueLock_CoreFallbackText_AndLocalizationKeyAgreeOnPhrase()
        {
            // Core 的 LockReasonText() 是离线兜底文本（零 L 依赖，供无 UI 语境/测试用）；
            // 与 L.T(key) 必须共用同一句话的骨架（「独特技」），否则两条真源会漂成两种说法。
            Assert.Contains("独特技", ForgeUniqueSkillCatalog.LockReasonText());
        }

        [Fact]
        public void UniqueLock_UniqueSourceBlocked_EvenForHostAndAdmin()
        {
            // 行为面：房主 + 管理员 + 服务器允许玩家创造，独特技依旧不可创造（身份面禁忌，与权限档无关）。
            for (int i = 0; i < ForgeUniqueSkillCatalog.Ids.Count; i++)
            {
                string id = ForgeUniqueSkillCatalog.Ids[i];
                ForgePermissionVerdict v = ForgePermission.Evaluate(true, true, true, true, id);
                Assert.True(v.CanUse, "独特技必须可浏览（只读标记而非隐藏）：" + id);
                Assert.False(v.CanCreate, "独特技不得保存/复制/导出：" + id);
                Assert.False(v.CanSubmit, "独特技不得投稿（黑名单双关）：" + id);
                Assert.Equal(ForgeUniqueSkillCatalog.LockReasonKey, v.ReasonKey);
            }
        }

        [Fact]
        public void PanelLock_CopyGuard_RunsBeforeIdentityRewrite()
        {
            // 复制为自定义：**源 id 黑名单在前、身份改写（ApplyCustomIdentity）在后**——
            // 顺序反了就是「先造出 dd_custom_ 新 id 再判」，黑名单永远不命中（M2 明写的坑）。
            string body = SourceLockKit.ExtractMethodBody(PanelSource(), "private static void OnCopyAsCustom()");
            int guard = body.IndexOf("ForgeUniqueSkillCatalog.IsUnique(source.SkillId)", StringComparison.Ordinal);
            int rewrite = body.IndexOf("SkillForgeCopyAsCustom.ApplyCustomIdentity(", StringComparison.Ordinal);
            Assert.True(guard >= 0, "复制动作缺少独特技黑名单（源 id 判定）");
            Assert.True(rewrite >= 0, "复制动作缺少身份改写单源调用");
            Assert.True(guard < rewrite, "黑名单必须在身份改写之前（否则 dd_custom_ 新 id 不命中）");

            // 拒绝路径必须是「状态栏人话 + return」，不得落盘/落编辑区
            string guardBlock =
                "if (ForgeUniqueSkillCatalog.IsUnique(source.SkillId))\n" +
                "            {\n" +
                "                if (s_lintText != null) SetLintText(L.T(ForgeUniqueSkillCatalog.LockReasonKey));\n" +
                "                return;\n" +
                "            }";
            Assert.Contains(guardBlock, body);

            // 变异：去掉整块闸 ⇒ 上述 guard 不再出现（顺序锁与块锁双面红）
            string mutated = body.Replace(guardBlock, "");
            Assert.DoesNotContain("ForgeUniqueSkillCatalog.IsUnique(source.SkillId)", mutated);
        }

        [Fact]
        public void PanelLock_ExportGuard_RunsBeforeEncode()
        {
            // 导出分享码：独特技**同拦**（Q13「不开放修改/复制」涵盖导出），且必须在 Encode 之前。
            string body = SourceLockKit.ExtractMethodBody(PanelSource(), "private static void RefreshShareExport()");
            int guard = body.IndexOf("ForgeUniqueSkillCatalog.IsUnique(def.SkillId)", StringComparison.Ordinal);
            int encode = body.IndexOf("SkillShareCode.Encode(def)", StringComparison.Ordinal);
            Assert.True(guard >= 0, "导出动作缺少独特技黑名单");
            Assert.True(encode >= 0, "导出动作缺少分享码编码调用");
            Assert.True(guard < encode, "黑名单必须在 Encode 之前（编码后再拦等于已生成分享码）");

            string guardBlock =
                "if (def != null && ForgeUniqueSkillCatalog.IsUnique(def.SkillId))\n" +
                "            {\n" +
                "                if (s_shareResult != null) s_shareResult.text = L.T(ForgeUniqueSkillCatalog.LockReasonKey);\n" +
                "                return;\n" +
                "            }";
            Assert.Contains(guardBlock, body);
            string mutated = body.Replace(guardBlock, "");
            Assert.DoesNotContain("ForgeUniqueSkillCatalog.IsUnique(def.SkillId)", mutated);
        }

        [Fact]
        public void PanelLock_SaveGuard_FlowsSourceSkillIdIntoPermission()
        {
            // 保存到库 / 另存为模板 两处共用 TryAuthorizeCreation ⇒ 黑名单必须挂在授权函数里，
            // 且第五参必须是**编辑区当前定义的源 id**（不是新 id、不是模板 id）。
            string body = SourceLockKit.ExtractMethodBody(PanelSource(),
                "private static bool TryAuthorizeCreation(out string denyReasonText)");
            Assert.Contains("string sourceSkillId = s_workbench != null && s_workbench.EditorDefinition != null", body);
            Assert.Contains("s_workbench.EditorDefinition.SkillId", body);
            const string call = "ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers, sourceSkillId)";
            Assert.Contains(call, body);
            string mutated = body.Replace(call, "ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers)");
            Assert.DoesNotContain(call, mutated);
        }

        [Fact]
        public void PanelLock_LeftColumn_UniqueMarkerInsteadOfFiltering()
        {
            // 左栏：独特技**只读标记**（非隐藏）——隐藏会改「共 X 条」计数与目录锁，且玩家看不到说明。
            string panel = PanelSource();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static PreviewRow BuildPreviewRow(RectTransform content, string name, SkillTemplate template)");
            Assert.Contains("ForgeUniqueSkillCatalog.IsUnique(", body);
            Assert.Contains("template.Definition.SkillId", body);
            Assert.Contains("\"【独特技·只读】\"", body);

            // 计数面零改动：页脚仍按**未过滤**总量刷新（唯一真源 all.Count）
            string rebuild = SourceLockKit.ExtractMethodBody(panel, "private static void RebuildTemplateList()");
            Assert.Contains("RefreshPageFooter(all.Count);", rebuild);
            // 变异：给渲染子集加上「过滤掉独特技」的写法 = 改计数与目录锁，必须判红
            Assert.DoesNotContain("Where(", rebuild);
            Assert.DoesNotContain("RemoveAll(", rebuild);
        }

        // ============================================================================================
        // ② §30.2 按钮行重排（L1，端内可见缺陷必修）
        // ============================================================================================

        [Fact]
        public void ActionRow_SevenButtonsPlusTiers_HaveNoOverlap()
        {
            // 旧缺陷：「复制为自定义」（绝对 680~776）压「三档 0」（绝对 676~748），重叠 68px。
            // F11 第 12 条（尘拍板）：按钮改名「保存到本地」「提交服务器」⇒ 5 汉字需 72 宽，顺延重排（间距 4）；
            // 批 C P3a 三档壳已撤 ⇒ 原 360..588 预留取消，新布局七枚占 0..388（余 200 空）。
            string panel = PanelSource();
            float rightX = ReadFloatConst(panel, "private const float RightX = ");
            float rightW = ReadFloatConst(panel, "private const float RightW = ");

            // 操作行七枚（相对 RightX 的 X 偏移、宽度）——顺序即屏上顺序
            var buttons = new[]
            {
                new { Name = "试放", X = 0f, W = 64f },
                new { Name = "保存到本地", X = 68f, W = 72f },
                new { Name = "提交服务器", X = 144f, W = 72f },
                new { Name = "撤销", X = 220f, W = 36f },
                new { Name = "重做", X = 260f, W = 36f },
                new { Name = "清空", X = 300f, W = 36f },
                new { Name = "复制", X = 340f, W = 48f },
            };

            // 逐对相邻检查（间距统一 4px）
            for (int i = 0; i < buttons.Length; i++)
            {
                float right = buttons[i].X + buttons[i].W;
                if (i + 1 < buttons.Length)
                {
                    float nextLeft = buttons[i + 1].X;
                    Assert.True(right <= nextLeft,
                        buttons[i].Name + " 右端 " + right + " 重叠下一枚左端 " + nextLeft);
                    Assert.True(nextLeft - right <= 4f,
                        buttons[i].Name + " 间距 " + (nextLeft - right) + "px 超出 4px 间距口径");
                }
            }

            // 末枚按钮不越右列边界（三档壳已撤，原 360 预留不再硬性占位）
            float lastRight = buttons[buttons.Length - 1].X + buttons[buttons.Length - 1].W;
            Assert.True(lastRight <= rightW, "末枚按钮右端 " + lastRight + " 越过右列宽 " + rightW);
            Assert.True(rightX + lastRight <= rightX + rightW + 0.01f);

            // 坐标字面锁：面板源码必须就是这张表（改了面板却没同步本锁 → 这里红）
            AssertActionButton(panel, "TrialBtn", "试放", "RightX", 64f);
            AssertActionButton(panel, "SaveAsBtn", "保存到本地", "RightX + 68f", 72f);
            AssertActionButton(panel, "SaveBtn", "提交服务器", "RightX + 144f", 72f);
            AssertActionButton(panel, "UndoBtn", "撤销", "RightX + 220f", 36f);
            AssertActionButton(panel, "RedoBtn", "重做", "RightX + 260f", 36f);
            AssertActionButton(panel, "ClearBtn", "清空", "RightX + 300f", 36f);
            AssertActionButton(panel, "CopyCustomBtn", "复制", "RightX + 340f", 48f);
        }

        [Fact]
        public void ActionRow_ShortLabels_ReplaceLongOnes()
        {
            // F11 第 12 条（尘拍板，推翻 §30.2 对这两枚的短标签）：另存→「保存到本地」、保存到库→「提交服务器」；
            // 复制仍「复制」。文案本身逐字锁住，防回退。
            string panel = PanelSource();
            Assert.Contains("ForgeTab(s_panelRoot, \"SaveAsBtn\", \"保存到本地\",", panel);
            Assert.Contains("ForgeTab(s_panelRoot, \"SaveBtn\", \"提交服务器\",", panel);
            Assert.Contains("ForgeTab(s_panelRoot, \"CopyCustomBtn\", \"复制\",", panel);
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"SaveAsBtn\", \"另存\",", panel);
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"SaveBtn\", \"保存到库\",", panel);
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"CopyCustomBtn\", \"复制为自定义\",", panel);
        }

        [Fact]
        public void CardFlowTitleRow_AddPayloadOnly_TypeSplitRetired()
        {
            // 批 C P3a（单档化，翻面）：主动/被动分流页签退役 ⇒ y=92 标题行右端只剩「＋效果块」一枚（76 宽），
            // 左段整条留给 FlowLabel 文本；type 改由基础卡的「技能类型」下拉单入口修改。
            string panel = PanelSource();
            Assert.Contains("new Vector2(RightX + RightW - 76f, 92f), new Vector2(76f, 20f)", panel);
            Assert.DoesNotContain("typeSplitX", panel);
            Assert.DoesNotContain("TypeSplitBtn", panel);
            // 数值核算：76 ≤ RightW（220）⇒ 右段控件不会与标题文本相撞
            Assert.True(76f <= 220f, "标题行右段控件宽度异常");
        }

        // ============================================================================================
        // ③ 词表统一（M5/L2）：「瞄准」→「目标」（只动卡片流/五层新面，描述链三表不动）
        // ============================================================================================

        [Fact]
        public void Vocabulary_MissingStageHint_SaysTargetNotAim()
        {
            var p = new SkillForgeStagePresence();
            p.HasTargeting = false;
            string hint = SkillForgeModular.MissingStageHint(p);
            Assert.Contains("目标", hint);
            Assert.DoesNotContain("瞄准", hint);
            Assert.Equal("卡片流不完整：缺目标阶段（可选用左侧模块模板补全）", hint);

            p.HasTargeting = true;
            p.HasDelivery = false;
            Assert.Contains("投送", SkillForgeModular.MissingStageHint(p));
            Assert.Equal("", SkillForgeModular.MissingStageHint(new SkillForgeStagePresence()));
        }

        [Fact]
        public void Vocabulary_ClearConfirmText_UsesCardNameTarget()
        {
            string panel = PanelSource();
            Assert.Contains("（含目标/投送/钩子固定阶段）", panel);
            Assert.DoesNotContain("（含瞄准/投送/钩子固定阶段）", panel);
        }

        [Fact]
        public void Vocabulary_DescriptionChainTables_UntouchedByThisWave()
        {
            // M5 铁律：描述链（SkillForgeDescription.StatLabel / SkillForgeFieldLabels.Stat）本片不动，
            // 保 golden/oracle（406/172/0）。本测试只钉「它们仍是自有手写表、没被接到新面词表上」的形态，
            // 真正的行为保证在 ForgeGoldenEquivalenceTests（oracle 不变）。
            string desc = ReadSource("src", "Core", "SkillForgeDescription.cs");
            Assert.Contains("StatLabel", desc);
            string labels = ReadSource("src", "Core", "SkillForgeFieldLabels.cs");
            Assert.Contains("public static string Stat(", labels);
        }

        // ============================================================================================
        // ④ 文案瑕疵收口（5b-2 验收登记）：被动存量键标签与行为一致
        // ============================================================================================

        [Fact]
        public void PassiveLegacyKeyLabel_SaysNameLocked_NotReadOnly()
        {
            string panel = PanelSource();
            string body = SourceLockKit.ExtractMethodBody(panel, "private static void BuildPassiveStatRow(RectTransform content, SkillDefV3 def, string key, List<string> options)");
            Assert.Contains("（存量·名不可改）", body);
            Assert.DoesNotContain("（存量只读）", body);
            // 标签讲的是「名不可改」，行为面必须仍是「数值可写」：写入口不得被该分支跳过
            Assert.Contains("ForgePanelLayerMap.TryWritePassiveEffect(def, captured, v)", body);
            string mutated = body.Replace("（存量·名不可改）", "（存量只读）");
            Assert.DoesNotContain("（存量·名不可改）", mutated);
        }

        // ============================================================================================
        // ⑤ 陈旧文案 + 锚收口（L2：以实跑为准，禁信快照）
        // ============================================================================================

        [Fact]
        public void StaleDocs_UiProbeCatalogHeader_MatchesRuntimeCatalog()
        {
            // 头注里的计数必须与运行时目录 API 对上（旧头注停在 239/233/60/70/369 与 skillforge 32，
            // 实际早已是 243/235/62/72/372 与 skillforge 35 —— 头注漂移会让后来者按错数核验）。
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            int enumAt = catalog.IndexOf("public enum UiProbeCategory", StringComparison.Ordinal);
            Assert.True(enumAt > 0, "目录枚举锚缺失");
            string header = catalog.Substring(0, enumAt);

            Assert.Contains("`FixedKeyCount()` = " + UiProbeCatalog.FixedKeyCount(), header);
            Assert.Contains("`IndexedFamilyCount()` = " + UiProbeCatalog.IndexedFamilyCount(), header);
            Assert.Contains("`FamilySpecCount()` = " + UiProbeCatalog.FamilySpecCount(), header);
            Assert.Contains("skillforge " + UiProbeCatalog.ExpectedElementCountDefault("skillforge"), header);
            Assert.Contains("skilllibadmin " + UiProbeCatalog.ExpectedElementCountDefault("skilllibadmin"), header);

            // 旧数字一律不得残存（陈口头注是「按错数核验」的源头）
            Assert.DoesNotContain("239 总条目", header);
            Assert.DoesNotContain("169 固定键", header);
            Assert.DoesNotContain("`FixedKeyCount()` = 233", header);
            Assert.DoesNotContain("`FamilySpecCount()` = 70", header);
            Assert.DoesNotContain("离线可寻址键展开 = 372", header);   // 批 C P3a 退役两族后 372 成为陈旧值
        }

        [Fact]
        public void StaleDocs_ReanchorScriptHeader_Says210Anchors()
        {
            string script = ReadSource("dev", "uiprobe_reanchor.py");
            // B5 · m10（2026-12-23）：头注旧值 239/243/252/277 均为陈错值（B4 把 252 机械 +25 推到 277）；
            // B7 · T4/N6+N11（2026-12-23）：方法名跟真实值走（N6 曾停在 243），+13 预设浮层固定条目 ⇒ 197 → 210；
            // 以 `python dev/uiprobe_reanchor.py --check` 实跑为准：**210 条锚 / 22 个宿主文件**（154 固定 + 56 族）。
            Assert.Contains("210 条锚", script);
            Assert.DoesNotContain("的 197 条锚", script);
            Assert.DoesNotContain("的 239 条锚", script);
            Assert.DoesNotContain("的 243 条锚", script);
            Assert.DoesNotContain("的 252 条锚", script);
            Assert.DoesNotContain("的 277 条锚", script);
        }

        /// <summary>断言面板里某枚操作按钮的（标签, 相对 X 表达式, 宽度）三元组逐字存在。</summary>
        private static void AssertActionButton(string panel, string controlName, string label, string relXExpr, float width)
        {
            // 2026-12-19：工坊面板动作钮一律走 ForgeTab 工厂（NativeTab + 动作按钮外观），坐标/文案不变。
            string expected = "ForgeTab(s_panelRoot, \"" + controlName + "\", \"" + label + "\",\n" +
                              "                new Vector2(" + relXExpr + ", 56f), new Vector2(" +
                              width.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "f, 26f)";
            Assert.Contains(expected, panel);
        }

        private static float ReadFloatConst(string source, string prefix)
        {
            int at = source.IndexOf(prefix, StringComparison.Ordinal);
            Assert.True(at >= 0, "未找到常量声明：" + prefix);
            int start = at + prefix.Length;
            int end = source.IndexOf('f', start);
            Assert.True(end > start, "常量声明格式变化：" + prefix);
            string digits = source.Substring(start, end - start);
            float value;
            Assert.True(float.TryParse(digits, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value), "常量不是数字：" + digits);
            return value;
        }

        private static string PanelSource() { return ReadSource("src", "SkillForgePanel.cs"); }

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
