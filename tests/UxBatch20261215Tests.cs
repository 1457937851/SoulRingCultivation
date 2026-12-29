using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UX 族批（2026-12-15 spec-ux-batch-2026-12-15.md v2）回归锁族。
    /// 覆盖：D-21 卡级提示补刷 / D-22 zone 费率注记 / D-24+D-32 布局 / D-36 被动禁加效果块 /
    /// D-37 关态被动诚实提示 / D-42 拒收红行三子自适应 / D-44 暂锁行 Error 槽避让 /
    /// D-20 缺字形 ASCII / P2 target.range when / sort_by「命中方式」/ cosmetic 2 项（已在原文件改注释）。
    /// 测试程序集不引用插件程序集 ⇒ 面板/宿主侧用「剥离注释的源码锁」；Core 侧（表/文案/评估器）用行为断言。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class UxBatch20261215Tests : IDisposable
    {
        private readonly bool _origEnglish;

        public UxBatch20261215Tests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string PanelCode()
        {
            return SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static SkillDefV3 ActiveDef()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_ux_probe",
                WuhunId = "W01",
                School = "强攻",
                Name = "UX探针",
                Targeting = SkillTargeting.EnemyCone,
                Delivery = SkillDelivery.Instant,
                DeliveryParams = new Dictionary<string, string>(StringComparer.Ordinal),
                TargetParams = new Dictionary<string, string>(StringComparer.Ordinal),
                Payloads = new List<SkillDefPayloadV3>()
            };
        }

        // ---------------- sort_by 改名「命中方式」 ----------------

        [Fact]
        public void SortBy_Label_IsHitMode_InBothSingleSources_AndGeneratedArtifacts()
        {
            ForgeFieldMeta meta = ForgeFieldMetaTable.All.First(m => m.Layer == "target" && m.Field == "sort_by");
            Assert.Equal("命中方式", meta.Label);
            Assert.Equal(4, meta.EnumValues.Length);
            Assert.Equal("命中方式", SkillForgeFieldLabels.ParamKey("sort_by"));

            string docs = Src("docs", "工坊参数表.md");
            string vocab = Src("dev", "ai-schema-pack", "vocabulary.md");
            string schema = Src("dev", "ai-schema-pack", "forge-schema.json");
            Assert.Contains("命中方式", docs);
            Assert.Contains("命中方式", vocab);
            Assert.Contains("命中方式", schema);
            Assert.DoesNotContain("排序方式", docs);
            Assert.DoesNotContain("排序方式", vocab);
            Assert.DoesNotContain("排序方式", schema);
        }

        // ---------------- P2 target.range when 扩 circle_point ----------------

        [Fact]
        public void TargetRange_When_ExtendsToCirclePoint_NotWorldTerrain()
        {
            ForgeFieldMeta range = ForgeFieldMetaTable.All.First(m => m.Layer == "target" && m.Field == "range");
            Assert.Equal("kind in [enemy_front_single,enemy_cone,enemy_line,enemy_circle_point]", range.VisibleWhen);

            SkillDefV3 cp = ActiveDef();
            cp.Targeting = SkillTargeting.EnemyCirclePoint;
            Assert.Contains("range", Names(ForgePanelLayerNav.FieldsOf(cp, ForgeFieldMetaTable.LayerTarget)));

            SkillDefV3 cone = ActiveDef();
            cone.Targeting = SkillTargeting.EnemyCone;
            Assert.Contains("range", Names(ForgePanelLayerNav.FieldsOf(cone, ForgeFieldMetaTable.LayerTarget)));

            SkillDefV3 self = ActiveDef();
            self.Targeting = SkillTargeting.Self;
            Assert.DoesNotContain("range", Names(ForgePanelLayerNav.FieldsOf(self, ForgeFieldMetaTable.LayerTarget)));

            // world_terrain 只读 legacy（不消费 range）⇒ 不得扩 when
            SkillDefV3 wt = ActiveDef();
            wt.Targeting = SkillTargeting.WorldTerrain;
            Assert.DoesNotContain("range", Names(ForgePanelLayerNav.FieldsOf(wt, ForgeFieldMetaTable.LayerTarget)));

            // 零积分变化：circle_point 的 range 早已在 C4 计价面，when 只是显性化
            // 区域跟随恢复批（zone-follow）：新增 follow_caster 的 when 表达式 ⇒ distinct 29 → 30。
            // 被动条件细化批（passive-condition-tiering）：passive.include_self 新 when `trigger = ally_aura` ⇒ 30 → 31。
            Assert.Equal(31, ForgeVisibleWhenEvaluator.DistinctExpressions().Count);
        }

        private static List<string> Names(List<ForgeFieldMeta> list)
        {
            var names = new List<string>();
            for (int i = 0; i < list.Count; i++) names.Add(list[i].Field);
            return names;
        }

        // ---------------- D-36 被动禁加效果块（单源） ----------------

        [Fact]
        public void D36_Passive_EffectBlockAddBlocked_SingleSource()
        {
            Assert.Equal("被动技能没有效果块", ForgePanelLayerNav.PassiveNoEffectBlockReason);

            var passive = new SkillDefV3 { Kind = SkillDefKind.Passive };
            Assert.Equal(ForgePanelLayerNav.PassiveNoEffectBlockReason, ForgePanelLayerNav.EffectBlockAddBlockReason(passive));

            // 主动不受牵连（空块可加）
            Assert.Null(ForgePanelLayerNav.EffectBlockAddBlockReason(ActiveDef()));

            // 面板不得写第二份字面（单源只在 Core）
            string panel = PanelCode();
            Assert.DoesNotContain("被动技能没有效果块", panel);
            Assert.Contains("ForgePanelLayerNav.PassiveNoEffectBlockReason", panel);
        }

        // ---------------- D-37 关态被动诚实提示 ----------------

        [Fact]
        public void D37_DisabledPassive_HonestHint_WiredIntoIncompleteText()
        {
            L.UseEnglish = false;
            string zh = L.T("forge_passive_disabled_no_validation");
            L.UseEnglish = true;
            string en = L.T("forge_passive_disabled_no_validation");
            Assert.NotEqual("forge_passive_disabled_no_validation", zh);
            Assert.NotEqual("forge_passive_disabled_no_validation", en);
            Assert.False(string.IsNullOrWhiteSpace(zh));
            Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.NotEqual(zh, en);
            Assert.Contains("启用=关 时不校验被动效果", zh);
            Assert.Contains("可保存", zh);

            string panel = PanelCode();
            Assert.Contains("forge_passive_disabled_no_validation", panel);
            string rebuild = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RebuildLint()");
            Assert.Contains("def.Kind == SkillDefKind.Passive && !def.Enabled", rebuild);
            Assert.Contains("passiveOffHint", rebuild);
            // 设计保留：lint 层关态闸不得被本项改动（关态仍零被动容器码）
            string lint = SourceLockKit.StripComments(Src("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("if (def == null || !def.Enabled) return;", lint);
        }

        // ---------------- D-20 缺字形：代码态零 ▾/▸/✗（剥注释口径） ----------------

        [Fact]
        public void D20_NoRenderableMissingGlyph_Literals_InCode()
        {
            string srcRoot = Path.Combine(RepoRoot(), "src");
            string[] files = Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories);
            Assert.True(files.Length > 100, "src 文件枚举异常：" + files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                string code = SourceLockKit.StripComments(File.ReadAllText(files[i]).Replace("\r\n", "\n"));
                Assert.DoesNotContain("\u25BE", code); // ▾
                Assert.DoesNotContain("\u25B8", code); // ▸
                Assert.DoesNotContain("\u2717", code); // ✗
            }
            // 注释态 3 处（ForgeStatVocabulary）不计入锁——显式登记其仍可存在（锁剥注释，不误红）
            string vocabRaw = Src("src", "Core", "ForgeStatVocabulary.cs");
            Assert.Equal(3, CountOf(vocabRaw, "\u2717"));

            // 代码态替换为 ASCII/已证字形
            string trial = Src("src", "Core", "SkillForgeTrial.cs");
            Assert.Contains("× 试放执行失败（无本地玩家）", trial);
            Assert.Contains("× 试放执行失败（该投送形态暂不支持真机试放）", trial);
            Assert.Contains("× 试放执行失败（玩家或魂状态未就绪）", trial);
            string panel = PanelCode();
            Assert.Contains("\"× \" + result.Error", panel);
            Assert.Contains("(open ? \"v \" : \"> \")", panel);
            string balance = SourceLockKit.StripComments(Src("src", "IntegralBalanceView.cs"));
            Assert.Contains("\"> \" + SkillIntegralBalanceRules.GroupLabel(group)", balance);
            Assert.Contains("(s_groupExpanded[g] ? \"v \" : \"> \")", balance);
        }

        // ---------------- D-21 卡级「缺：X」补刷 ----------------

        [Fact]
        public void D21_CardHintRows_AlwaysBuilt_Registered_AndRefreshedFromCache()
        {
            string panel = PanelCode();
            Assert.Contains("private static readonly List<CardHintEntry> s_requiredCardHints = new List<CardHintEntry>();", panel);
            Assert.Contains("s_requiredCardHints.Clear();", panel);
            // 登记表清空与 s_controlRows 同批（销毁同拍）
            int rowsClear = panel.IndexOf("s_controlRows.Clear();", StringComparison.Ordinal);
            int hintClear = panel.IndexOf("s_requiredCardHints.Clear();", StringComparison.Ordinal);
            Assert.True(rowsClear > 0 && hintClear > rowsClear, "s_requiredCardHints 必须与 s_controlRows 同批清空");

            string build = SourceLockKit.ExtractMethodBodyCode(panel, "private static void BuildRequiredHintRow(RectTransform content, SkillForgeCardKind kind, int payloadIndex)");
            Assert.DoesNotContain("if (text.Length == 0) return;", build); // 旧早退已撤
            Assert.Contains("s_requiredCardHints.Add(", build);
            Assert.Contains("SetActive(false)", build);

            string refresh = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RefreshRequiredRowHints()");
            Assert.Contains("s_requiredCardHints", refresh);
            Assert.Contains("SkillForgeRequiredHints.CardHintText(CachedLintReportForEditor(), entry.Kind, entry.PayloadIndex)", refresh);
            Assert.Contains("SetActive(t.Length > 0)", refresh);
            // 既有锁兼容：不重算 lint、不重建控件
            Assert.DoesNotContain("RebuildLint(", refresh);
            Assert.DoesNotContain("LintForEdit(", refresh);
            Assert.DoesNotContain("RebuildParamPanel(", refresh);
            Assert.DoesNotContain("NativeText(", refresh);
            // 调用点仍恰 4 处
            Assert.Equal(4, CountOf(panel, "BuildRequiredHintRow(content, SkillForgeCardKind."));
        }

        // ---------------- D-42 拒收红行三子自适应 ----------------

        [Fact]
        public void D42_RejectRow_SyncNativeTabVisuals_HelperAndCallSite()
        {
            string kit = SourceLockKit.StripComments(Src("src", "DdUiKit.cs"));
            string helper = SourceLockKit.ExtractMethodBody(kit, "public static void SyncNativeTabVisuals(Button tab, float width, float height)");
            Assert.Contains("Find(\"FrameOuter\")", helper);
            Assert.Contains("Find(\"Bg\")", helper);
            Assert.Contains("Find(\"FrameInner\")", helper);
            Assert.Contains("new Vector2(width + 2f, height + 2f)", helper);
            Assert.Contains("new Vector2(width, height)", helper);
            Assert.Contains("new Vector2(0f, height * 0.5f - 1.5f)", helper);
            Assert.Contains("new Vector2(width - 4f, 1f)", helper);
            // 助手必须落在第二重载之后（R-6：避免触碰 NativeTab token 断言区）
            int first = kit.IndexOf("public static Button NativeTab(", StringComparison.Ordinal);
            int second = kit.IndexOf("public static Button NativeTab(", first + 1, StringComparison.Ordinal);
            int sync = kit.IndexOf("public static void SyncNativeTabVisuals(", StringComparison.Ordinal);
            Assert.True(second > first && sync > second, "SyncNativeTabVisuals 必须定义在第二个 NativeTab 重载之后");

            string panel = PanelCode();
            string refresh = SourceLockKit.ExtractMethodBodyCode(panel, "private static void RefreshLibraryRejectRow()");
            int resize = refresh.IndexOf("btnRt.sizeDelta = new Vector2(LeftW, redH);", StringComparison.Ordinal);
            int call = refresh.IndexOf("DdUiKit.SyncNativeTabVisuals(s_libraryRejectBtn, LeftW, redH);", StringComparison.Ordinal);
            Assert.True(resize > 0 && call > resize, "SyncNativeTabVisuals 必须在设置红行新尺寸之后调用");
        }

        // ---------------- D-44 暂锁行 Error 槽避让 × ----------------

        [Fact]
        public void D44_LockedRow_ErrorSlotAvoidsDeleteButton()
        {
            string panel = PanelCode();
            string body = SourceLockKit.ExtractMethodBodyCode(panel, "private static void BuildPassiveStatRow(RectTransform content, SkillDefV3 def, string key, List<string> options)");
            Assert.Contains("new Vector2(366f, 4f), new Vector2(201f, 18f)", body);
            Assert.DoesNotContain("new Vector2(340f, 4f), new Vector2(236f, 18f)", body);
            // 删除键仍 x340 宽 22（右界 362 ≤ Error 起点 366）
            Assert.Contains("new Vector2(340f, 2f), new Vector2(22f, 22f)", body);
            // 366 + 201 = 567 = ContentWidthFor(RightW)
            Assert.Equal(567f, SkillForgeHintRowLayout.ContentWidthFor(588f), 3);
        }

        // ---------------- D-24 / D-32 布局常量与预算行换行 ----------------

        [Fact]
        public void D24_D32_Layout_Constants_And_BudgetWrapping()
        {
            string panel = PanelCode();
            Assert.Contains("private const float PanelH = 772f;", panel);
            Assert.Contains("private const float LintScrollViewportHeight = 64f;", panel);
            Assert.Contains("DdUiKit.NativeScrollBox(s_panelRoot, \"LintScroll\", new Vector2(RightX, 506f), new Vector2(RightW, 72f)", panel);
            Assert.Contains("s_trialResult = DdUiKit.NativeText(s_panelRoot, \"TrialResult\", new Vector2(RightX, 578f), new Vector2(RightW, 72f)", panel);
            // 预算行：Normal 换行 + Overflow + 最坏 3 行 54f（R-3 必做，不是 2 行 36f）
            Assert.Contains("s_budgetText = DdUiKit.NativeText(s_panelRoot, \"BudgetText\", new Vector2(RightX, 654f), new Vector2(RightW, 54f)", panel);
            Assert.Contains("s_budgetText.textWrappingMode = TextWrappingModes.Normal;", panel);
            Assert.Contains("s_budgetText.overflowMode = TextOverflowModes.Overflow;", panel);
            Assert.DoesNotContain("s_budgetText.textWrappingMode = TextWrappingModes.NoWrap;", panel);
            Assert.DoesNotContain("s_budgetText.overflowMode = TextOverflowModes.Ellipsis;", panel);
            // 下栈坐标（DescAuto / 导出码 / 导入码 712、DescPreview 734）
            Assert.Contains("new Vector2(RightX, 712f), new Vector2(96f, 20f)", panel);
            Assert.Contains("new Vector2(RightX + RightW - 124f, 712f), new Vector2(60f, 20f)", panel);
            Assert.Contains("new Vector2(RightX + RightW - 60f, 712f), new Vector2(60f, 20f)", panel);
            Assert.Contains("s_descPreview = DdUiKit.NativeText(s_panelRoot, \"DescPreview\", new Vector2(RightX, 734f), new Vector2(RightW, 34f)", panel);
        }

        // ---------------- D-22 zone 费率诚实注记行 ----------------

        [Fact]
        public void D22_ZoneRateNote_UsesCoreSingleSource_NoSecondLiteral()
        {
            Assert.Equal("；开关技：持续时间不计加成（按 1 秒计）", SkillIntegralRates.ZoneToggleDurationNote);
            string panel = PanelCode();
            string extras = SourceLockKit.ExtractMethodBody(panel, "private static void BuildMetaDeliveryExtras(RectTransform content, SkillDefV3 def, ForgeVisibleContext ctx)");
            Assert.Contains("SkillIntegralRates.ZoneToggleDurationNote", extras);
            Assert.Contains("MetaZoneRateNote", extras);
            Assert.DoesNotContain("持续时间不计加成", panel); // 面板禁第二份字面（注释已剥离）
        }
    }
}
