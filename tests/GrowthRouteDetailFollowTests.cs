using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 可视化成长路线 · B16（2026-12-23 尘拍板）：
    //   ① 详情（悬浮框 + 底部固定详情栏）在完整描述之后追加「本槽生效数值（上限 X 年）：…」行，
    //      数值必须直接取 GrowthRoutePreviewRules.BuildSkillPreview(...).TargetText（与选技行预览同源同格式、逐字一致）；
    //   ② 悬浮框跟随鼠标（Input.mousePosition + ScreenPointToLocalPointInRectangle + Mathf.Clamp，+16px 右下防盖光标）；
    //   ③ 选技层底部固定详情栏（当前选中行常驻显示：技能名·类别徽章 + 完整描述 + 本槽生效数值行；移走鼠标仍保留）；
    //   ④ 底部重排后各控件 y 区间零重叠（源码锁钉住常量几何）。
    //
    // B24（2026-12-26）：B16 的单独拼装函数 `BuildSlotEffectiveLine` 已删（B20 起无面板调用）——
    //   本文件原先 4 条直接测它的用例改为测**现役路径** `BuildSlotDetailText` 的段①（同一串单源断言保留）。
    // ============================================================================================
    public sealed class GrowthRouteDetailFollowTests
    {
        private const string PanelFile = "GrowthRoutePanel.cs";
        private const string CoreFile = "GrowthRoutePreviewRules.cs";

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static float ReadFloatConst(string source, string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(source,
                @"private const float " + System.Text.RegularExpressions.Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)f;");
            Assert.True(m.Success, "找不到常量 " + name);
            return float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static SkillDefV3 ShippedDef(string skillId)
        {
            SkillBaselineLoadResult loaded = SkillBaselineFile.Load(Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json"));
            foreach (SkillDefV3 def in loaded.Defs)
            {
                if (def != null && string.Equals(def.SkillId, skillId, StringComparison.Ordinal)) return def;
            }
            return null;
        }

        // ---------------- 1. Core：段① 本槽生效数值行（与行内预览同源） ----------------

        [Fact]
        public void SlotDetailSectionOne_W01P02a_At802_MatchesPreviewTargetTextExactly()
        {
            SkillDefV3 def = ShippedDef("W01_P02a");
            Assert.NotNull(def);
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 802f, 802f);
            Assert.Equal(2, items.Count);

            // 期望段① 直接由 BuildSkillPreview 的 Label + TargetText 拼出（单源锁：UI 里不得出现第二份缩放公式）
            string expected = GrowthRoutePreviewRules.SlotEffectivePrefixZh + "802 年）：" + items[0].Label + " " + items[0].TargetText
                + "、" + items[1].Label + " " + items[1].TargetText;
            string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 802f, 802f);
            Assert.StartsWith(expected, detail, StringComparison.Ordinal);

            // 真值抽查：锋锐在第 2 档（802 年）的实际生效值（不是描述里的基础 6/10）
            // [规格同步 · 2026-12-25 组合拳批] 被动 W01_P02a crit 6→11.232 / crit_damage 10→18.72 ⇒ 802 年档 14.4% / 24.1%
            Assert.Contains("暴击率 +14.4%", detail);
            Assert.Contains("暴击伤害 +24.1%", detail);
            Assert.DoesNotContain("+6%", detail);
            Assert.DoesNotContain("+10%", detail);
        }

        [Fact]
        public void SlotDetailSectionOne_UsesTargetText_NotPresetText()
        {
            var def = new SkillDefV3 { SkillId = "P", WuhunId = "W01", Name = "测", Slot = 1 };
            def.PassiveEffects["crit_chance_pct"] = "6";
            List<GrowthPreviewItem> items = GrowthRoutePreviewRules.BuildSkillPreview(def, 444f, 802f);
            GrowthPreviewItem it = Assert.Single(items);
            Assert.Equal("+7.7%", it.TargetText);
            string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 444f, 802f);
            // 段① = 前缀 + Label + 空格 + TargetText；预设档 < 本槽 ⇒ 带 ↑（方向箭头不影响数值取 TargetText）
            Assert.StartsWith(GrowthRoutePreviewRules.SlotEffectivePrefixZh + "802 年）：" + it.Label + " " + it.TargetText, detail, StringComparison.Ordinal);
            Assert.Contains("↑", detail, StringComparison.Ordinal);
        }

        [Fact]
        public void SlotDetail_EmptyItems_OrNullDef_ReturnsEmpty()
        {
            Assert.Equal("", GrowthRoutePreviewRules.BuildSlotDetailText(null, 802f, 802f));
            var bare = new SkillDefV3 { SkillId = "X", WuhunId = "W01", Name = "空", Slot = 1, DmgScale = 0f };
            Assert.Equal("", GrowthRoutePreviewRules.BuildSlotDetailText(bare, 802f, 802f));
        }

        [Fact]
        public void SlotDetail_QualityDisabled_ReflectsUnscaledValues()
        {
            var def = new SkillDefV3 { SkillId = "P", WuhunId = "W01", Name = "测", Slot = 1 };
            def.PassiveEffects["crit_chance_pct"] = "6";
            string detail = GrowthRoutePreviewRules.BuildSlotDetailText(def, 802f, 802f,
                ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct, false);
            Assert.Equal("本槽生效数值（上限 802 年）：暴击率 +6%", detail);
        }

        // ---------------- 2. 面板源码锁：详情生效数值行 ----------------

        [Fact]
        public void SourceLock_DetailEffectiveLine_CallsCoreBuilder_NoOwnScalingFormula()
        {
            // B20（2026-12-23 尘改口径）：选技详情只放「类型徽章（标题里）+ 数值明细」，**不再放介绍文案**。
            // 面板 BuildPickerDetailBody(def, presetBonusYear, targetBonusYear) 只转调 Core 单源 BuildSlotDetailText；
            // B16 的 AppendSlotEffectiveLine / B18 的 BuildSlotDescription / B19 的手写小字标注 均已撤/不再引用。
            string code = StripComments(ReadSource("src", PanelFile));
            string body = SourceLockKit.ExtractMethodBody(code,
                "private static string BuildPickerDetailBody(SkillDefV3 def, int presetBonusYear, int targetBonusYear)");
            Assert.Contains("GrowthRoutePreviewRules.BuildSlotDetailText(def, presetBonusYear, targetBonusYear,", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityStepPct", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityCapPct", body, StringComparison.Ordinal);
            Assert.Contains("SkillSystem.SkillQualityYearEnabled", body, StringComparison.Ordinal);
            // 不得自写缩放公式（面板侧只转调）
            foreach (string marker in new[] { "ValueMultiplier(", "RangeMultiplier(", "Math.Log10", "Math.Pow", "RingYearCoefficient(" })
                Assert.DoesNotContain(marker, body, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", body, StringComparison.Ordinal);
            // B20 反转：介绍文案/手写标注全部不再出现
            Assert.DoesNotContain("HandwrittenNote", code, StringComparison.Ordinal);
            Assert.DoesNotContain("GrowthRouteAutoDescRules", code, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeDescription", code, StringComparison.Ordinal);
            Assert.DoesNotContain("AppendSlotEffectiveLine", code, StringComparison.Ordinal);

            // 悬浮框与底部固定详情栏走同一拼装点（悬停回调里现算）
            string row = SourceLockKit.ExtractMethodBody(code,
                "private void BuildPickerRow(SkillSystem.GrantPoolViewEntry v, GrowthRoutePickStatus status, int tier,");
            Assert.Contains("ShowPickerTooltip(rt, tipTitle, BuildPickerDetailBody(hoverDef, hoverPresetYear, hoverTargetYear))", row, StringComparison.Ordinal);
            string detail = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerDetail(string skillId, int targetBonus)");
            Assert.Contains("BuildPickerDetailBody(def, presetBonus, targetBonus)", detail, StringComparison.Ordinal);

            // Core 单源：BuildSlotDetailText 用 BuildSkillPreview（preset → target，带方向）+ BuildDetailUnscaledItems；
            // 不写第二份缩放公式
            string core = StripComments(ReadSource("src", "Core", CoreFile));
            string detailCore = SourceLockKit.ExtractMethodBody(core, "public static string BuildSlotDetailText(");
            Assert.Contains("BuildSkillPreview(def, presetCapYear, targetCapYear, stepPct, capPct, qualityEnabled)", detailCore, StringComparison.Ordinal);
            Assert.Contains("it.TargetText", detailCore, StringComparison.Ordinal);
            Assert.Contains("BuildDetailUnscaledItems(def)", detailCore, StringComparison.Ordinal);
            Assert.Contains("GrowthDirection.Up", detailCore, StringComparison.Ordinal);
            Assert.Contains("GrowthDirection.Down", detailCore, StringComparison.Ordinal);
            Assert.DoesNotContain("…等 ", detailCore, StringComparison.Ordinal);   // 不截断
            Assert.DoesNotContain("ValueMultiplier(", detailCore, StringComparison.Ordinal);
            Assert.DoesNotContain("RingYearCoefficient(", detailCore, StringComparison.Ordinal);
            // 旧单函数 BuildSlotEffectiveLine 已删（B24；防回潮：现役文件不得再出现该标识符）
            Assert.DoesNotContain("BuildSlotEffectiveLine", core, StringComparison.Ordinal);
        }

        // ---------------- 3. 面板源码锁：悬浮框跟随鼠标 ----------------

        [Fact]
        public void SourceLock_TooltipFollowsMouse_EveryFrame_ClampedInsideCanvas()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string follow = SourceLockKit.ExtractMethodBody(code, "private void UpdatePickerTooltipFollow()");
            Assert.Contains("Input.mousePosition", follow, StringComparison.Ordinal);
            Assert.Contains("ScreenPointToLocalPointInRectangle(canvasRect, mouseScreen, cam, out local)", follow, StringComparison.Ordinal);
            Assert.Contains("Mathf.Clamp(x, minX, maxX)", follow, StringComparison.Ordinal);
            Assert.Contains("Mathf.Clamp(y, minY, maxY)", follow, StringComparison.Ordinal);
            Assert.Contains("PickerTooltipMouseOffset", follow, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipRoot.anchoredPosition = new Vector2(x, y);", follow, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", follow, StringComparison.Ordinal);

            // 每帧驱动：tooltip 节点挂小 MonoBehaviour，Update 回调 Follow；Follow 接 UpdatePickerTooltipFollow
            string build = SourceLockKit.ExtractMethodBody(code, "private void BuildPickerTooltip(Transform parent)");
            Assert.Contains("go.AddComponent<GrowthPickerTooltipFollower>()", build, StringComparison.Ordinal);
            Assert.Contains("follower.Follow = UpdatePickerTooltipFollow;", build, StringComparison.Ordinal);
            string follower = SourceLockKit.ExtractBracedBlockAfter(code,
                "public sealed class GrowthPickerTooltipFollower : MonoBehaviour",
                "GrowthPickerTooltipFollower 类体");
            Assert.Contains("void Update()", follower, StringComparison.Ordinal);
            Assert.Contains("Follow", follower, StringComparison.Ordinal);
            Assert.DoesNotContain("catch", follower, StringComparison.Ordinal);

            // 显示时立刻贴位（首帧就在鼠标旁，不先落行侧）
            string show = SourceLockKit.ExtractMethodBody(code,
                "private void ShowPickerTooltip(RectTransform rowRt, string title, string body)");
            Assert.Contains("UpdatePickerTooltipFollow();", show, StringComparison.Ordinal);
            // 只在显示时置顶一次（不每帧 SetAsLastSibling：跟随方法/Update 里不出现置顶）
            int count = 0;
            int idx = 0;
            while ((idx = code.IndexOf("pickerTooltipRoot.SetAsLastSibling()", idx, StringComparison.Ordinal)) >= 0) { count++; idx += 1; }
            Assert.Equal(1, count);
            Assert.DoesNotContain("SetAsLastSibling", follow, StringComparison.Ordinal);
            Assert.DoesNotContain("SetAsLastSibling", follower, StringComparison.Ordinal);
            Assert.Contains("pickerTooltipRoot.SetAsLastSibling();", show, StringComparison.Ordinal);
        }

        // ---------------- 4. 面板源码锁：底部固定详情栏 ----------------

        [Fact]
        public void SourceLock_BottomDetailBar_BuiltRefreshedReset_AndNonBlocking()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string canvas = SourceLockKit.ExtractMethodBody(code, "private void BuildPickerCanvas()");
            Assert.Contains("\"PickerDetailBox\"", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailBg.color = DdUiKit.K(ColCard);", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailBg.raycastTarget = false;", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailTitle = DdUiKit.NewText(pickerDetailBox, \"Title\"", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailTitle.raycastTarget = false;", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailBody = DdUiKit.NewText(pickerDetailBox, \"Body\"", canvas, StringComparison.Ordinal);
            Assert.Contains("pickerDetailBody.raycastTarget = false;", canvas, StringComparison.Ordinal);
            Assert.Contains("HorizontalWrapMode.Wrap, VerticalWrapMode.Truncate, false);", canvas, StringComparison.Ordinal);
            // 无 raw new Color（底部详情栏这一段；整文件已有 B11/B15 调色板锁）
            int start = canvas.IndexOf("PickerDetailBox", StringComparison.Ordinal);
            Assert.True(start >= 0);
            string detailBuild = canvas.Substring(start, Math.Min(2600, canvas.Length - start));
            Assert.DoesNotContain("new Color(", detailBuild, StringComparison.Ordinal);

            // 刷新接在 RefreshPickerFooter（选中行变化 / 打开选技层 / 关闭重置都经它）
            string footer = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerFooter()");
            Assert.Contains("RefreshPickerDetail(pickerSelectedId, targetBonus);", footer, StringComparison.Ordinal);
            string detail = SourceLockKit.ExtractMethodBody(code, "private void RefreshPickerDetail(string skillId, int targetBonus)");
            Assert.Contains("PickerNoneSelectedText", detail, StringComparison.Ordinal);
            Assert.Contains("PickerTypeBadgeZh(view.Type, def)", detail, StringComparison.Ordinal);
            Assert.Contains("pickerDetailTitle.text", detail, StringComparison.Ordinal);
            Assert.Contains("pickerDetailBody.text", detail, StringComparison.Ordinal);

            // 关闭重置（保持 hover 移走后底部保留、关闭回落占位）
            string closeQuiet = SourceLockKit.ExtractMethodBody(code, "private void ClosePickerQuiet()");
            Assert.Contains("pickerSelectedId = \"\";", closeQuiet, StringComparison.Ordinal);
            Assert.Contains("RefreshPickerFooter();", closeQuiet, StringComparison.Ordinal);
            // 鼠标移走只收悬浮框，不动底部详情栏
            string hideTip = SourceLockKit.ExtractMethodBody(code, "private void HidePickerTooltip()");
            Assert.DoesNotContain("pickerDetail", hideTip, StringComparison.Ordinal);
            Assert.DoesNotContain("RefreshPickerDetail", hideTip, StringComparison.Ordinal);

            // 真变异：Footer 不刷新详情 ⇒ 判据判红
            string m = footer.Replace("RefreshPickerDetail(pickerSelectedId, targetBonus);", "");
            Assert.NotEqual(footer, m);
            Assert.DoesNotContain("RefreshPickerDetail(pickerSelectedId, targetBonus);", m, StringComparison.Ordinal);
        }

        // ---------------- 5. 面板源码锁：底部重排几何零重叠 ----------------

        [Fact]
        public void SourceLock_PickerBottomLayout_NoOverlap()
        {
            string raw = ReadSource("src", PanelFile);
            float panelH = ReadFloatConst(raw, "PickerH");
            float panelW = ReadFloatConst(raw, "PickerW");
            float scrollTop = ReadFloatConst(raw, "PickerScrollTopY");
            float scrollH = ReadFloatConst(raw, "PickerScrollH");
            float selectedY = ReadFloatConst(raw, "PickerSelectedY");
            float noteY = ReadFloatConst(raw, "PickerSelectedNoteY");
            float detailY = ReadFloatConst(raw, "PickerDetailY");
            float detailH = ReadFloatConst(raw, "PickerDetailH");
            // B20（2026-12-23 尘改口径）：详情只放徽章 + 数值明细（最长 3 行）⇒ 面板回 720、详情栏 116、按钮回 -644（B13 原位）
            Assert.Equal(720f, panelH);
            Assert.Equal(1000f, panelW);
            Assert.Equal(116f, detailH);

            // y 区间（tl 锚，向下为负；每个区间 [top, top - height]）
            float scrollTopY = scrollTop, scrollBotY = scrollTop - scrollH;
            float selectedTopY = selectedY, selectedBotY = selectedY - 20f;
            float noteTopY = noteY, noteBotY = noteY - 18f;
            float detailTopY = detailY, detailBotY = detailY - detailH;
            // 底部两钮（B20：面板回 720 ⇒ 回 B13 原位 y -644，高 30）
            const float btnTopY = -644f, btnBotY = -674f;
            Assert.Contains("new Vector2(-206f, -644f)", StripComments(raw), StringComparison.Ordinal);
            Assert.Contains("new Vector2(-64f, -644f)", StripComments(raw), StringComparison.Ordinal);

            Assert.True(NoOverlap(scrollBotY, scrollTopY, selectedTopY, selectedBotY), "滚动区与已选行重叠");
            Assert.True(NoOverlap(selectedBotY, selectedTopY, noteTopY, noteBotY), "已选行与已选提示重叠");
            Assert.True(NoOverlap(noteBotY, noteTopY, detailTopY, detailBotY), "已选提示与详情栏重叠");
            Assert.True(NoOverlap(detailBotY, detailTopY, btnTopY, btnBotY), "详情栏与底部按钮重叠");
            Assert.True(-panelH <= btnBotY, "底部按钮超出面板");
            // B20 采样量（v4 全 1082 条 BuildSlotDetailText(764→423) 在 944 宽 / 11px 下估算）：行数分布 1 行 528 / 2 行 553 / 3 行 1；
            // 最长 3 行 = SHARED_WARCRY（本槽行段 2 行 + 不缩放段 1 行）。详情栏正文可视高 = detailH - 34 = 82 canvas；
            // 11px 正文行高实测 ≈ 14.36 canvas（真机截图 28px / 1.9503 scale）⇒ 82 / 14.36 ≈ 5.7 行 ⇒ 3 行最坏值全收下（零截断）。
            Assert.True(detailH - 34f >= 3f * 14.36f, "详情栏正文可视高必须能容下全库最长 3 行（SHARED_WARCRY）");
            // 横向：详情栏在面板内（x 16 起，宽 PickerW-32）
            Assert.True(16f + (panelW - 32f) <= panelW);
            // 面板不能超画布（1920×1080 参考分辨率下画布高 1080）
            Assert.True(panelH <= 1080f - 2f * 40f, "选技面板不得超出参考画布（需留边距）");

            // 真变异：滚动区改回旧高 470 ⇒ 与已选行重叠 ⇒ 判据判红
            float mScrollH = 470f;
            float mScrollBot = scrollTop - mScrollH;
            Assert.True(Overlaps(mScrollBot, scrollTop, selectedTopY, selectedBotY));
        }

        private static bool NoOverlap(float aBot, float aTop, float bTop, float bBot)
        {
            // 两区间 [aBot, aTop]（a 在上）与 [bBot, bTop]：无重叠 ⇔ a 的下缘不低于 b 的上缘
            return aBot >= bTop || bBot >= aTop;
        }

        private static bool Overlaps(float aBot, float aTop, float bTop, float bBot)
        {
            return aBot < bTop && aTop > bBot;
        }
    }
}
