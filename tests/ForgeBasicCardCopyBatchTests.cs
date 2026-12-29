using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 基础卡文案批（2026-12-21 · FINAL-copy-spec §5 / §8.1）六处缺陷修复 + 必得位魂环下限显示条件的锁。
    /// 面板私有逻辑（组头计数 / min_year 显隐）进不了 xUnit ⇒ 口径锁用面板源码字面锁；
    /// 能进 Core 的（random_variant 读写、cfg 槽上限）走行为直测。
    /// </summary>
    public sealed class ForgeBasicCardCopyBatchTests
    {
        // ---------------- §5.1 random_variant 死开关 ----------------

        [Fact]
        public void RandomVariant_GetSet_Roundtrip()
        {
            var def = new SkillDefV3();
            // 缺省 false → 面板显示「关」
            Assert.False(def.RandomVariant);
            Assert.Equal("false", SkillForgeFieldAccess.GetValue(def, "random_variant"));

            // 点开关（Toggle 循环写 "true"）→ 真写入（旧实现返回 false ⇒ 静默无反应）
            Assert.True(SkillForgeFieldAccess.SetValue(def, "random_variant", "true"));
            Assert.True(def.RandomVariant);
            Assert.Equal("true", SkillForgeFieldAccess.GetValue(def, "random_variant"));

            // 再点一次 → 关
            Assert.True(SkillForgeFieldAccess.SetValue(def, "random_variant", "false"));
            Assert.False(def.RandomVariant);
            Assert.Equal("false", SkillForgeFieldAccess.GetValue(def, "random_variant"));

            // 读侧也要认「已开着」的定义（内置 8 条真开着 random_variant=true 的面板必须显示开）
            var on = new SkillDefV3 { RandomVariant = true };
            Assert.Equal("true", SkillForgeFieldAccess.GetValue(on, "random_variant"));
        }

        // ---------------- §5.2 被动技隐藏根层三键 ----------------

        [Fact]
        public void Panel_Passive_HidesRootYearBoostThreeKeys()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            string body = MethodBody(panel, "private static void BuildRootYearBoostSection(");
            Assert.Contains("bool yearBoost = def.Kind == SkillDefKind.Active;", body);
            Assert.Contains("if (yearBoost)", body);
            // 三键的 meta 行必须在 yearBoost 守卫之内（守卫出现位置早于三处 BuildRefreshableRootMetaRow）
            int guard = body.IndexOf("if (yearBoost)", StringComparison.Ordinal);
            int over = body.IndexOf("BuildRefreshableRootMetaRow(content, def, \"over_absorb_year\")", StringComparison.Ordinal);
            int kind = body.IndexOf("BuildRefreshableRootMetaRow(content, def, \"boost_kind\")", StringComparison.Ordinal);
            int points = body.IndexOf("BuildRefreshableRootMetaRow(content, def, \"boost_points\")", StringComparison.Ordinal);
            Assert.True(guard > 0 && over > guard && kind > guard && points > guard,
                "根层三键必须在 yearBoost 守卫之内（被动技不渲染）");
            // 魂技位仍在守卫之外（被动也占魂技位）
            Assert.True(body.IndexOf("\"RootSlotRow\"", StringComparison.Ordinal) < guard);
        }

        // ---------------- §5.3 组头计数 = 实渲行数 ----------------

        [Fact]
        public void Panel_GroupHeader_UsesRenderedRowCount_NotRosterLength()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("CountRenderedGroupFields(fields, def)", panel);
            Assert.DoesNotContain("fields.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + \" 项）\"", panel);
            string countBody = MethodBody(panel, "private static int CountRenderedGroupFields(");
            // 与渲染循环同一套过滤：type 过滤 / author / owner_id / §8.1 min_year / meta 缺失
            Assert.Contains("SkillForgeFieldLayering.IsVisibleForKind(field, def.Kind)", countBody);
            Assert.Contains("string.Equals(field, \"author\", StringComparison.Ordinal)", countBody);
            Assert.Contains("string.Equals(field, \"owner_id\", StringComparison.Ordinal)", countBody);
            Assert.Contains("IsHiddenMinYearRow(field, def)", countBody);
            Assert.Contains("SkillDefFieldMetaTable.TryGet(field, out meta)", countBody);
        }

        // ---------------- §5.4 空白新建技的技能 id 只读文案 ----------------

        [Fact]
        public void Panel_BlankDraft_SkillIdText_PointsToCopyAsCustom()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            Assert.Contains("（还没生成 id：先点「复制为自定义」）", panel);
            Assert.Contains("SkillIsEmptyBlankDraft(def)", panel);
            Assert.Contains("技能 id（只读）", panel); // 旧标签字面锁（PanelP3aSingleTierTests）仍在
            string body = MethodBody(panel, "private static bool SkillIsEmptyBlankDraft(");
            Assert.Contains("if (!string.IsNullOrEmpty(def.SkillId)) return false;", body);
            Assert.Contains("string.IsNullOrEmpty(def.TemplateRef)", body);
        }

        // ---------------- §5.5 面板不得再自读出厂槽上限表（统一走 SlotCap） ----------------

        [Fact]
        public void YearPreview_Core_NoFactoryCapIndexing()
        {
            string core = SourceLockKit.StripComments(Src("src", "Core", "SkillForgeYearPreviewRules.cs"));
            // 出厂表只允许取「环数长度」，不得再拿它下标取环容量
            Assert.DoesNotContain("DefaultRingCaps[", core);
            Assert.Contains("SkillForgeIntegralRules.SlotCap(", core);
        }

        // ---------------- §8.1 必得位魂环下限（min_year）只在 fixed_ring ≥ 1 时显示 ----------------

        [Fact]
        public void Panel_MinYearRow_HiddenUnlessFixedRingSet()
        {
            string panel = Src("src", "SkillForgePanel.cs");
            string body = MethodBody(panel, "private static bool IsHiddenMinYearRow(");
            Assert.Contains("string.Equals(field, \"min_year\", StringComparison.Ordinal)", body);
            Assert.Contains("def.FixedRing < 1", body);
            // 渲染循环里确实调用了该判据（防只定义不用）
            string loop = MethodBody(panel, "private static void BuildCollapsibleFieldGroup(");
            Assert.Contains("if (IsHiddenMinYearRow(field, def)) continue;", loop);
            // fixed_ring 提交后整区重渲（否则改了必得环，min_year 行不会即时出现/消失）
            string commit = MethodBody(panel, "private static void OnControlCommit(");
            Assert.Contains("if (string.Equals(row.Field, \"fixed_ring\", StringComparison.Ordinal)) RebuildParamPanel();", commit);
            // 字段本体与 lint 黄码不动：min_year_requires_fixed 仍存在
            string lint = SourceLockKit.StripComments(Src("src", "Core", "SkillDefV3Lint.cs"));
            Assert.Contains("min_year_requires_fixed", lint);
        }

        // ---------------- helpers ----------------

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string MethodBody(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法签名：" + signature);
            int next = text.IndexOf("\n        private static", start + signature.Length, StringComparison.Ordinal);
            int alt = text.IndexOf("\n        public static", start + signature.Length, StringComparison.Ordinal);
            if (alt >= 0 && (next < 0 || alt < next)) next = alt;
            if (next < 0) next = text.Length;
            return text.Substring(start, next - start);
        }
    }
}
