using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // 21 工坊瞄准反馈预览（05d 片）：纯核心状态机（形状派生/有效射程/深度钳制/目标判定/越界×距离呈现）
    // + 装配点源码锁（编辑器与运行时共用同一渲染通路入口 / G16 PreCast 挂接点 / C27 判定接口消费点 /
    // raycastTarget 铁律 / 零件生命周期 / once 闩 / 判定原点同口径 / 缺省张角单源）+ 变异自证逐条实测真红。
    // 源码锁口径：宿主程序集引用 Unity，测试项目只编 Core，故读宿主源码文本断言（本仓库既有先例
    // AdminPanelWiringLockTests 同款 ReadSource/ExtractMethodBody 助手）。
    // 回修轮 S1 口径：所有锁断言前先 StripComments 剔注释（注释满足锁 = 假绿）；装配锁锚定到具体方法体；
    // 变异自证必须删真实调用点/清空方法体/改真实代码制造红，禁止以插入注释文本制造红。
    public sealed class AimFeedbackRulesTests
    {
        // ============================================================================================
        // 纯函数：形状派生（TargetingPlan → AimShapeSpec）
        // ============================================================================================

        private static TargetingPlan T(SkillTargeting kind, float radius = 0f, float angle = 0f, bool hasAngle = false,
            float range = 0f, float length = 0f, float width = 0f,
            TargetingOptions options = null)
        {
            return new TargetingPlan(kind, radius, angle, hasAngle, range, length, width, options);
        }

        [Fact]
        public void ShapeOf_NullPlan_IsNone()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(null);
            Assert.Equal(AimShapeKind.None, s.Kind);
        }

        [Fact]
        public void ShapeOf_AlliesRadius_IsCasterCircle()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.AlliesRadius, radius: 6f));
            Assert.Equal(AimShapeKind.Circle, s.Kind);
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
            Assert.Equal(6f, s.Radius);
            Assert.True(s.IsValid);
        }

        [Fact]
        public void ShapeOf_EnemyCircleSelf_IsCasterCircle()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCircleSelf, radius: 4f));
            Assert.Equal(AimShapeKind.Circle, s.Kind);
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
            Assert.Equal(4f, s.Radius);
        }

        [Fact]
        public void ShapeOf_EnemyCirclePoint_IsAimPointCircle()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCirclePoint, radius: 8f, range: 20f));
            Assert.Equal(AimShapeKind.Circle, s.Kind);
            Assert.Equal(AimAnchorKind.AimPoint, s.Anchor);
            Assert.Equal(20f, s.Range);
        }

        [Fact]
        public void ShapeOf_WorldTerrain_LegacyAnchor_IsCaster()
        {
            // 与 SkillTargetQuery.ResolveCenter 旧口径一致：world_terrain 球心一直在自身锚点
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.WorldTerrain, radius: 5f));
            Assert.Equal(AimShapeKind.Circle, s.Kind);
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
        }

        [Fact]
        public void ShapeOf_CenterPoint_OverridesLegacySelfAnchor()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(
                T(SkillTargeting.EnemyCircleSelf, radius: 4f, options: new TargetingOptions(center: SkillTargetCenterMode.Point)));
            Assert.Equal(AimAnchorKind.AimPoint, s.Anchor);
        }

        [Fact]
        public void ShapeOf_CenterSelf_OverridesLegacyPointAnchor()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(
                T(SkillTargeting.EnemyCirclePoint, radius: 4f, options: new TargetingOptions(center: SkillTargetCenterMode.Self)));
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
        }

        [Fact]
        public void ShapeOf_CenterTarget_UsesTargetAnchor()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(
                T(SkillTargeting.EnemyCirclePoint, radius: 4f, options: new TargetingOptions(center: SkillTargetCenterMode.Target)));
            Assert.Equal(AimAnchorKind.Target, s.Anchor);
        }

        [Fact]
        public void ShapeOf_EnemyCone_UsesAngleAndRange()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 60f, hasAngle: true, range: 10f));
            Assert.Equal(AimShapeKind.Cone, s.Kind);
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
            Assert.Equal(60f, s.AngleDeg);
            Assert.Equal(10f, s.Range);
            Assert.True(s.IsValid);
        }

        [Fact]
        public void ShapeOf_EnemyFrontSingle_WithoutAngle_DefaultsTo180()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyFrontSingle, range: 6f));
            Assert.Equal(AimShapeKind.Cone, s.Kind);
            Assert.Equal(AimFeedbackRules.FrontSingleDefaultAngleDeg, s.AngleDeg);
        }

        [Fact]
        public void ShapeOf_EnemyFrontSingle_WithAngle_UsesDeclaredAngle()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyFrontSingle, angle: 40f, hasAngle: true));
            Assert.Equal(AimShapeKind.Cone, s.Kind);
            Assert.Equal(40f, s.AngleDeg);
        }

        [Fact]
        public void ShapeOf_EnemyLine_UsesLengthAndWidth()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyLine, length: 12f, width: 3f));
            Assert.Equal(AimShapeKind.Line, s.Kind);
            Assert.Equal(AimAnchorKind.Caster, s.Anchor);
            Assert.Equal(12f, s.Length);
            Assert.Equal(3f, s.Width);
            Assert.True(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Self_IsNone()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.Self));
            Assert.Equal(AimShapeKind.None, s.Kind);
        }

        [Fact]
        public void ShapeOf_None_IsNone()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.None));
            Assert.Equal(AimShapeKind.None, s.Kind);
        }

        [Fact]
        public void ShapeOf_Circle_ZeroRadius_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCircleSelf, radius: 0f));
            Assert.Equal(AimShapeKind.Circle, s.Kind);
            Assert.False(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Circle_NaNRadius_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCircleSelf, radius: float.NaN));
            Assert.False(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Cone_ZeroAngle_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 0f, hasAngle: true));
            Assert.Equal(AimShapeKind.Cone, s.Kind);
            Assert.False(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Cone_AngleOver360_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 400f, hasAngle: true));
            Assert.False(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Line_ZeroLength_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyLine, length: 0f, width: 2.6f));
            Assert.False(s.IsValid);
        }

        [Fact]
        public void ShapeOf_Line_NaNWidth_IsInvalid()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyLine, length: 8f, width: float.NaN));
            Assert.False(s.IsValid);
        }

        // ============================================================================================
        // 纯函数：有效射程 / 投影深度
        // ============================================================================================

        private static AimShapeSpec CircleSpec(float radius, float range = 0f)
        {
            return AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCirclePoint, radius: radius, range: range));
        }

        [Fact]
        public void EffectiveRange_Circle_IgnoresDeclaredRange_ReturnsRadius()
        {
            // 真实圆域结算（SkillTargetQuery.SelectByDistance）从圆心量距离且从不消费 range
            // （Range 只被锥 SelectCone 与 G11 SelectHover 消费；预览高亮对齐形状结算口径）
            AimShapeSpec s = CircleSpec(5f, 20f);
            Assert.Equal(5f, AimFeedbackRules.EffectiveRangeOf(s));
        }

        [Fact]
        public void EffectiveRange_CircleFallsBackToRadius()
        {
            Assert.Equal(5f, AimFeedbackRules.EffectiveRangeOf(CircleSpec(5f)));
        }

        [Fact]
        public void EffectiveRange_Cone_UsesDeclaredRange()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 60f, hasAngle: true, range: 10f));
            Assert.Equal(10f, AimFeedbackRules.EffectiveRangeOf(s));
        }

        [Fact]
        public void EffectiveRange_LineFallsBackToLength()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyLine, length: 12f, width: 2.6f));
            Assert.Equal(12f, AimFeedbackRules.EffectiveRangeOf(s));
        }

        [Fact]
        public void EffectiveRange_ConeWithoutRange_IsZeroUnlimited()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 60f, hasAngle: true));
            Assert.Equal(0f, AimFeedbackRules.EffectiveRangeOf(s));
        }

        [Fact]
        public void EffectiveRange_InvalidShape_IsZero()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCircleSelf, radius: 0f));
            Assert.Equal(0f, AimFeedbackRules.EffectiveRangeOf(s));
        }

        [Fact]
        public void ProjectionDepth_Circle_IsRadius()
        {
            Assert.Equal(8f, AimFeedbackRules.ProjectionDepthOf(CircleSpec(8f), 100f));
        }

        [Fact]
        public void ProjectionDepth_Line_IsLength()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyLine, length: 12f, width: 2.6f));
            Assert.Equal(12f, AimFeedbackRules.ProjectionDepthOf(s, 100f));
        }

        [Fact]
        public void ProjectionDepth_ConeWithRange_UsesRange()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 60f, hasAngle: true, range: 10f));
            Assert.Equal(10f, AimFeedbackRules.ProjectionDepthOf(s, 100f));
        }

        [Fact]
        public void ProjectionDepth_ConeUnlimited_UsesClampedAimDistance()
        {
            AimShapeSpec s = AimFeedbackRules.ShapeOf(T(SkillTargeting.EnemyCone, angle: 60f, hasAngle: true));
            Assert.Equal(18f, AimFeedbackRules.ProjectionDepthOf(s, 18f));
        }

        [Fact]
        public void ClampAimDepth_NaN_ReturnsMin()
        {
            Assert.Equal(AimFeedbackRules.PreviewDepthMin, AimFeedbackRules.ClampAimDepth(float.NaN));
        }

        [Fact]
        public void ClampAimDepth_ZeroOrNegative_ReturnsMin()
        {
            Assert.Equal(AimFeedbackRules.PreviewDepthMin, AimFeedbackRules.ClampAimDepth(0f));
            Assert.Equal(AimFeedbackRules.PreviewDepthMin, AimFeedbackRules.ClampAimDepth(-3f));
        }

        [Fact]
        public void ClampAimDepth_ClampsBothBounds()
        {
            Assert.Equal(AimFeedbackRules.PreviewDepthMin, AimFeedbackRules.ClampAimDepth(1f));
            Assert.Equal(AimFeedbackRules.PreviewDepthMax, AimFeedbackRules.ClampAimDepth(80f));
        }

        [Fact]
        public void ClampAimDepth_WithinBounds_Passthrough()
        {
            Assert.Equal(12f, AimFeedbackRules.ClampAimDepth(12f));
        }

        // ============================================================================================
        // 纯函数：目标有效性判定 + 越界×距离呈现状态机
        // ============================================================================================

        [Fact]
        public void TargetVerdict_NoTarget()
        {
            Assert.Equal(AimTargetVerdict.NoTarget, AimFeedbackRules.TargetVerdict(10f, false, 3f));
        }

        [Fact]
        public void TargetVerdict_InRange()
        {
            Assert.Equal(AimTargetVerdict.InRange, AimFeedbackRules.TargetVerdict(10f, true, 9.9f));
            Assert.Equal(AimTargetVerdict.InRange, AimFeedbackRules.TargetVerdict(10f, true, 10f));
        }

        [Fact]
        public void TargetVerdict_OutOfRange()
        {
            Assert.Equal(AimTargetVerdict.OutOfRange, AimFeedbackRules.TargetVerdict(10f, true, 10.1f));
        }

        [Fact]
        public void TargetVerdict_UnlimitedRange_NeverRed()
        {
            Assert.Equal(AimTargetVerdict.InRange, AimFeedbackRules.TargetVerdict(0f, true, 999f));
        }

        [Fact]
        public void TargetVerdict_NaNDistance_ConservativeRed()
        {
            // 垃圾距离输入绝不谎报合法：保守红
            Assert.Equal(AimTargetVerdict.OutOfRange, AimFeedbackRules.TargetVerdict(10f, true, float.NaN));
            Assert.Equal(AimTargetVerdict.OutOfRange, AimFeedbackRules.TargetVerdict(10f, true, float.PositiveInfinity));
        }

        [Fact]
        public void PresentationOf_InRange_GreenAndShows()
        {
            AimPresentation p = AimFeedbackRules.PresentationOf(AimTargetVerdict.InRange, false);
            Assert.Equal(AimTint.Green, p.Tint);
            Assert.True(p.ShowProjection);
        }

        [Fact]
        public void PresentationOf_OutOfRange_RedAndShows()
        {
            AimPresentation p = AimFeedbackRules.PresentationOf(AimTargetVerdict.OutOfRange, false);
            Assert.Equal(AimTint.Red, p.Tint);
            Assert.True(p.ShowProjection);
        }

        [Fact]
        public void PresentationOf_NoTarget_NeutralAndShows()
        {
            AimPresentation p = AimFeedbackRules.PresentationOf(AimTargetVerdict.NoTarget, false);
            Assert.Equal(AimTint.Neutral, p.Tint);
            Assert.True(p.ShowProjection);
        }

        [Fact]
        public void PresentationOf_OutOfBounds_RedAndHidesProjection_RegardlessOfTarget()
        {
            // C27：越界 → 红 + 投影不穿透误导（无论目标判定为何）
            AimPresentation inRange = AimFeedbackRules.PresentationOf(AimTargetVerdict.InRange, true);
            Assert.Equal(AimTint.Red, inRange.Tint);
            Assert.False(inRange.ShowProjection);

            AimPresentation noTarget = AimFeedbackRules.PresentationOf(AimTargetVerdict.NoTarget, true);
            Assert.Equal(AimTint.Red, noTarget.Tint);
            Assert.False(noTarget.ShowProjection);
        }

        [Fact]
        public void AimBoundsVerdict_DefaultOk_IsPermissive()
        {
            Assert.False(AimBoundsVerdict.Ok.OutOfBounds);
            Assert.Equal("", AimBoundsVerdict.Ok.Reason);
        }

        [Fact]
        public void AimBoundsVerdict_CarriesReason()
        {
            var v = new AimBoundsVerdict(true, "地牢穹顶");
            Assert.True(v.OutOfBounds);
            Assert.Equal("地牢穹顶", v.Reason);
        }

        [Fact]
        public void AimBoundsVerdict_NullReason_NormalizedToEmpty()
        {
            var v = new AimBoundsVerdict(true, null);
            Assert.Equal("", v.Reason);
        }

        // ============================================================================================
        // 装配点源码锁（宿主源码文本断言；变异自证逐条实测真红）
        // 回修轮 S1 口径：断言前先剔注释；装配锁锚定到具体方法体（禁整文件 Contains 假绿）；
        // 变异自证 = 删真实调用点/清空方法体/改真实代码制造红（禁插入注释文本制造红）。
        // 注：G16 挂接点标记 /「06 补片」归属注释是注释契约（本身即交付物），有意在原始源码上查。
        // ============================================================================================

        private static string DriverSourceRaw()
        {
            return ReadSource("src", "AimFeedbackPreview.cs");
        }

        private static string DriverSource()
        {
            return StripComments(ReadSource("src", "AimFeedbackPreview.cs"));
        }

        private static string PanelSource()
        {
            return StripComments(ReadSource("src", "SkillForgePanel.cs"));
        }

        private static string RulesSource()
        {
            return StripComments(ReadSource("src", "Core", "AimFeedbackRules.cs"));
        }

        private static string QuerySource()
        {
            return StripComments(ReadSource("src", "Core", "SkillTargetQuery.cs"));
        }

        private static string RefreshVisualsBody()
        {
            return ExtractMethodBody(DriverSource(), "private void RefreshVisuals()");
        }

        private static int CountOccurrences(string text, string needle)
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

        // ---------- 锁 1：编辑器与运行时共用同一渲染通路入口（六点挂接逐点锚定方法体 + 门面真调用） ----------

        private static bool SharedEntryInvariant(string panel)
        {
            // 门面真实调用（TryRefreshAimPreview 方法体）：BeginPreview + EndPreview 都在真实代码里
            string tryBody = ExtractMethodBody(panel, "private static void TryRefreshAimPreview()");
            // 六点挂接逐点锚定到具体方法体（禁整文件 Contains 被注释/别处代码满足的假绿）：
            // Open / Close / 选模板 / 改参 / 撤销 / 重做
            // 2026-12-07 换皮片 2′：+1 点「复制为自定义」（OnCopyAsCustom）——它同样换掉编辑区定义，
            // 不刷新就会带着上一条模板的瞄准形状（副本一生成预览就错），故同列进本不变量。
            return tryBody.Contains("DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);")
                && tryBody.Contains("DdAimFeedbackPreview.EndPreview();")
                && ExtractMethodBody(panel, "private static void Open()").Contains("TryRefreshAimPreview();")
                && ExtractMethodBody(panel, "private static void Close()").Contains("DdAimFeedbackPreview.EndPreview();")
                && ExtractMethodBody(panel, "private static void OnSelectTemplate(string id)").Contains("TryRefreshAimPreview();")
                && ExtractMethodBody(panel, "private static void OnCopyAsCustom()").Contains("TryRefreshAimPreview();")
                && ExtractMethodBody(panel, "private static void AfterEdit(SkillDefV3 def, string changedField)").Contains("TryRefreshAimPreview();")
                && ExtractMethodBody(panel, "private static void OnUndo()").Contains("TryRefreshAimPreview();")
                && ExtractMethodBody(panel, "private static void OnRedo()").Contains("TryRefreshAimPreview();");
        }

        [Fact]
        public void EditorSharesEntry_SixHooksAndFacadeCalls()
        {
            Assert.True(SharedEntryInvariant(PanelSource()),
                "编辑器必须经六点挂接（Open/Close/选模板/改参/撤销/重做）调用 TryRefreshAimPreview，" +
                "且 TryRefreshAimPreview 方法体内真实调用 DdAimFeedbackPreview.BeginPreview/EndPreview（共用渲染通路）");
        }

        [Fact]
        public void EditorSharesEntry_Mutation_DeleteBeginCall_IsCaught()
        {
            // 变异：删掉 TryRefreshAimPreview 方法体里的真实 BeginPreview 调用行 → 锁 1 红
            string panel = PanelSource();
            string mutated = panel.Replace(
                "DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);",
                "Player.m_localPlayer = Player.m_localPlayer;");
            Assert.DoesNotContain("DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);", mutated); // 自证变异真发生
            Assert.False(SharedEntryInvariant(mutated), "变异（删除编辑器真实 BeginPreview 调用）必须被锁判红");
        }

        [Fact]
        public void EditorSharesEntry_Mutation_DeleteRedoHook_IsCaught()
        {
            // 变异：删掉 OnRedo 方法体里的挂接调用（六点挂接断一点）→ 锁 1 红
            string panel = PanelSource();
            string redoBody = ExtractMethodBody(panel, "private static void OnRedo()");
            string mutated = panel.Replace(redoBody, redoBody.Replace("TryRefreshAimPreview();", "RefreshEditor();"));
            // 自证变异真发生（片 2′ 起挂接点 6 处：Open/选模板/复制/改参/撤销/重做 ⇒ 变异后 5）
            Assert.Equal(5, CountOccurrences(mutated, "TryRefreshAimPreview();"));
            Assert.False(SharedEntryInvariant(mutated), "变异（删除 OnRedo 挂接调用）必须被锁判红");
        }

        [Fact]
        public void EditorSharesEntry_CommentMentionDoesNotSatisfyLock()
        {
            // 回修轮 S1 缺陷本体回归：真实调用被注释掉后只剩注释字样 → 剔注释后锁必须红（禁注释满足锁）
            string panel = PanelSource();
            string mutated = panel.Replace(
                "DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);",
                "// DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);");
            Assert.False(SharedEntryInvariant(StripComments(mutated)), "注释里的调用字样必须不能满足锁");
        }

        // ---------- 锁 2：唯一驱动类（同一渲染通路不各写一套） ----------

        private static bool SingleDriverInvariant(string src)
        {
            return CountOccurrences(src, "class DdAimFeedbackDriver") == 1;
        }

        [Fact]
        public void SharedPath_ExactlyOneDriverClass()
        {
            Assert.True(SingleDriverInvariant(DriverSource()),
                "渲染通路必须收敛到唯一驱动 DdAimFeedbackDriver（禁止编辑器/运行时各写一套预览）");
        }

        [Fact]
        public void SharedPath_Mutation_DuplicateDriverClass_IsCaught()
        {
            string mutated = DriverSource() + "\npublic sealed class DdAimFeedbackDriver { }\n";
            Assert.False(SingleDriverInvariant(mutated), "变异（重复驱动类）必须被锁判红");
            Assert.Equal(2, CountOccurrences(mutated, "class DdAimFeedbackDriver")); // 自证变异真发生
        }

        // ---------- 锁 3：G16 PreCast 挂接点契约 ----------

        private static bool G16HookInvariant(string rawSrc, string strippedSrc)
        {
            // 挂接点标记是注释契约（10 单靠它定位接线点），有意在原始源码上查；
            // API 签名在剔注释源码上查（禁注释满足签名锁）。
            return rawSrc.Contains("G16 PreCast 挂接点（10 单接线）")
                && strippedSrc.Contains("public static void BeginPreview(")
                && strippedSrc.Contains("public static void EndPreview()");
        }

        [Fact]
        public void G16Hook_MarkerAndApiPresent()
        {
            Assert.True(G16HookInvariant(DriverSourceRaw(), DriverSource()),
                "G16 PreCast 挂接点契约（标记注释 + Begin/End 门面签名）必须存在供 10 单接线");
        }

        [Fact]
        public void G16Hook_Mutation_StripMarker_IsCaught()
        {
            // 变异：删除挂接点标记注释（契约交付物被删）→ 锁 3 红
            string mutated = DriverSourceRaw().Replace("G16 PreCast 挂接点（10 单接线）", "");
            Assert.DoesNotContain("G16 PreCast 挂接点", mutated); // 自证变异真发生
            Assert.False(G16HookInvariant(mutated, DriverSource()), "变异（删除挂接点标记）必须被锁判红");
        }

        [Fact]
        public void G16Hook_Mutation_RemoveBeginApi_IsCaught()
        {
            // 变异：真删 BeginPreview 门面签名（改名）→ 锁 3 红
            string mutated = DriverSource().Replace("public static void BeginPreview(", "public static void BeginPreviewX(");
            Assert.DoesNotContain("public static void BeginPreview(", mutated); // 自证变异真发生
            Assert.False(G16HookInvariant(DriverSourceRaw(), mutated), "变异（删除 BeginPreview 门面签名）必须被锁判红");
        }

        [Fact]
        public void G16Hook_CommentSignatureDoesNotSatisfyLock()
        {
            // 回修轮 S1 缺陷本体回归：签名只存在于注释里 → 剔注释后锁必须红（禁注释满足签名锁）
            string mutated = DriverSource().Replace("public static void BeginPreview(", "// public static void BeginPreview(");
            Assert.False(G16HookInvariant(DriverSourceRaw(), StripComments(mutated)), "注释里的签名字样必须不能满足锁");
        }

        // ---------- 锁 4：C27 判定接口消费点（驱动每帧刷新消费探针 + 呈现状态机） ----------

        private static bool C27ConsumptionInvariant(string body)
        {
            return body.Contains("AimBoundsProbeRegistry.Probe(")
                && body.Contains("AimFeedbackRules.PresentationOf(");
        }

        [Fact]
        public void C27Probe_ConsumedInRefreshVisuals()
        {
            Assert.True(C27ConsumptionInvariant(RefreshVisualsBody()),
                "每帧刷新必须消费 AimBoundsProbeRegistry.Probe + AimFeedbackRules.PresentationOf（越界转红+投影不穿透）");
        }

        [Fact]
        public void C27Probe_Mutation_RemoveProbeCall_IsCaught()
        {
            string body = RefreshVisualsBody();
            string mutated = body.Replace("AimBoundsProbeRegistry.Probe(", "BoundsSkipped(");
            Assert.False(C27ConsumptionInvariant(mutated), "变异（移除越界探针消费）必须被锁判红");
            Assert.DoesNotContain("AimBoundsProbeRegistry.Probe(", mutated); // 自证变异真发生
        }

        private static bool C27PlaceholderInvariant(string rawSrc, string strippedSrc)
        {
            // 「06 补片」归属注释是注释契约（有意在原始源码上查）；占位探针类与恒 Ok 返回值在剔注释源码上查
            return rawSrc.Contains("06 补片")
                && strippedSrc.Contains("class PermissiveBoundsProbe")
                && strippedSrc.Contains("AimBoundsVerdict.Ok");
        }

        [Fact]
        public void C27Probe_DefaultIsPermissivePlaceholder()
        {
            Assert.True(C27PlaceholderInvariant(DriverSourceRaw(), DriverSource()),
                "判定纯函数必须留空占位（默认宽容探针恒 Ok），归 06 补片接线，本单不重复造判定");
        }

        [Fact]
        public void C27Probe_Mutation_RemovePlaceholder_IsCaught()
        {
            string mutated = DriverSource().Replace("PermissiveBoundsProbe", "RenamedProbe");
            Assert.DoesNotContain("PermissiveBoundsProbe", mutated); // 自证变异真发生
            Assert.False(C27PlaceholderInvariant(DriverSourceRaw(), mutated), "变异（删除占位探针）必须被锁判红");
        }

        [Fact]
        public void C27Probe_Mutation_RemovePresentationCall_IsCaught()
        {
            // 变异：删掉呈现状态机消费（越界→转红/投影隐藏断环）→ 锁 4 红
            string body = RefreshVisualsBody();
            string mutated = body.Replace("AimFeedbackRules.PresentationOf(", "PresentationSkipped(");
            Assert.DoesNotContain("AimFeedbackRules.PresentationOf(", mutated); // 自证变异真发生
            Assert.False(C27ConsumptionInvariant(mutated), "变异（移除呈现状态机消费）必须被锁判红");
        }

        // ---------- 锁 5：raycastTarget 铁律（视觉面与交互面分治） ----------

        private static bool NoColliderInvariant(string src)
        {
            return !src.Contains("Collider");
        }

        [Fact]
        public void VisualDiscipline_NoCollidersOnVisuals()
        {
            Assert.True(NoColliderInvariant(DriverSource()),
                "全部视觉件必须零碰撞体（不拦 UI 射线、不干扰原版悬停/交互——raycastTarget 铁律的 3D 对等形式）");
        }

        [Fact]
        public void VisualDiscipline_Mutation_AddCollider_IsCaught()
        {
            string mutated = DriverSource().Replace(
                "renderer.receiveShadows = false;",
                "renderer.receiveShadows = false;\n            go.AddComponent<BoxCollider>();");
            Assert.False(NoColliderInvariant(mutated), "变异（视觉件加碰撞体）必须被锁判红");
            Assert.Contains("BoxCollider", mutated); // 自证变异真发生
        }

        private static bool NoRaycastTargetTrueInvariant(string src)
        {
            return !src.Contains("raycastTarget = true");
        }

        [Fact]
        public void VisualDiscipline_NoRaycastTargetTrue()
        {
            Assert.True(NoRaycastTargetTrueInvariant(DriverSource()),
                "视觉件不得开启 UI raycastTarget（20c 铁律：交互面与视觉面分治）");
        }

        [Fact]
        public void VisualDiscipline_Mutation_RaycastTargetTrue_IsCaught()
        {
            // 回修轮 S1：变异必须插入真实代码语句制造红，禁止以插入注释文本制造红（旧版缺陷本体）
            string mutated = DriverSource().Replace(
                "renderer.receiveShadows = false;",
                "renderer.receiveShadows = false;\n            var rt = go.AddComponent<UnityEngine.UI.Graphic>();\n            rt.raycastTarget = true;");
            Assert.Contains("raycastTarget = true", mutated); // 自证变异真发生（真实代码语句，非注释）
            Assert.False(NoRaycastTargetTrueInvariant(mutated), "变异（视觉件开 raycastTarget）必须被锁判红");
        }

        [Fact]
        public void VisualDiscipline_CommentRaycastTargetDoesNotMakeRed()
        {
            // 回修轮 S1 缺陷本体回归：注释里写着 raycastTarget = true 不能把锁判红（剔注释后锁仍绿）
            string mutated = DriverSource() + "\n// raycastTarget = true\n";
            Assert.True(NoRaycastTargetTrueInvariant(StripComments(mutated)),
                "注释里的 raycastTarget = true 必须被剔除，不得把锁误判红");
        }

        // ---------- 锁 6：零件生命周期（实例材质 OnDestroy 显式释放，范式同既有 Vfx） ----------

        private static bool LifecycleInvariant(string src)
        {
            // 方法体锁：先剔注释再提取方法体（回修轮 S1：禁整文件 Contains 被注释/别处代码满足的假绿）
            string onDestroy = ExtractMethodBody(src, "void OnDestroy()");
            string destroyVisuals = ExtractMethodBody(src, "private void DestroyVisuals()");
            string destroyVisual = ExtractMethodBody(src, "private static void DestroyVisual(ref GameObject go, ref Material mat, ref MeshFilter filter)");
            return onDestroy.Contains("DestroyVisuals();")
                && destroyVisuals.Contains("DestroyVisual(ref _areaGo, ref _areaMat, ref _areaFilter);")
                && destroyVisuals.Contains("DestroyVisual(ref _targetGo, ref _targetMat, ref _targetFilter);")
                && destroyVisuals.Contains("DestroyVisual(ref _aimGo, ref _aimMat, ref _aimFilter);")
                && destroyVisual.Contains("UnityEngine.Object.Destroy(mat)");
        }

        [Fact]
        public void Lifecycle_OnDestroyReleasesInstanceMaterials()
        {
            Assert.True(LifecycleInvariant(DriverSource()),
                "驱动必须 OnDestroy → DestroyVisuals → 三个视觉槽 → DestroyVisual 内显式释放实例材质（范式同 DdSealVfx，防 GPU 泄漏）");
        }

        [Fact]
        public void Lifecycle_Mutation_EmptyOnDestroyBody_IsCaught()
        {
            // 变异：清空 OnDestroy 方法体（回修轮 S1 缺陷本体：旧锁对空方法体仍绿）→ 锁 6 红
            string src = DriverSource();
            string mutated = src.Replace(
                "void OnDestroy()\n        {\n            DestroyVisuals();\n        }",
                "void OnDestroy()\n        {\n        }");
            Assert.Equal("{\n        }", ExtractMethodBody(mutated, "void OnDestroy()")); // 自证变异真发生（方法体已清空）
            Assert.False(LifecycleInvariant(mutated), "变异（清空 OnDestroy 方法体）必须被锁判红");
        }

        [Fact]
        public void Lifecycle_Mutation_RemoveMaterialDestroy_IsCaught()
        {
            // 变异：删掉实例材质释放语句 → 锁 6 红
            string src = DriverSource();
            string mutated = src.Replace("UnityEngine.Object.Destroy(mat);", "mat = null;");
            Assert.DoesNotContain("UnityEngine.Object.Destroy(mat)", mutated); // 自证变异真发生
            Assert.False(LifecycleInvariant(mutated), "变异（删除实例材质释放）必须被锁判红");
        }

        // ---------- 锁 7：调色板单一真源（枚举 → Color 唯一映射点，禁两份色表） ----------

        private static bool PaletteSingleInvariant(string src)
        {
            return CountOccurrences(src, "private static readonly Color TintGreen") == 1
                && CountOccurrences(src, "private static readonly Color TintRed") == 1
                && CountOccurrences(src, "private static readonly Color TintNeutral") == 1
                && src.Contains("private static Color ColorOf(AimTint tint)");
        }

        [Fact]
        public void Palette_SingleMappingPoint()
        {
            Assert.True(PaletteSingleInvariant(DriverSource()),
                "三档染色必须单一定义 + 唯一 ColorOf 映射点（核心默认值禁两份）");
        }

        [Fact]
        public void Palette_Mutation_DuplicateGreen_IsCaught()
        {
            string mutated = DriverSource().Replace(
                "private static readonly Color TintNeutral = new Color(0.55f, 0.80f, 1f, 0.70f);",
                "private static readonly Color TintNeutral = new Color(0.55f, 0.80f, 1f, 0.70f);\n        private static readonly Color TintGreen = new Color(0f, 1f, 0f, 1f);");
            Assert.False(PaletteSingleInvariant(mutated), "变异（色表双写）必须被锁判红");
            Assert.Equal(2, CountOccurrences(mutated, "private static readonly Color TintGreen")); // 自证变异真发生
        }

        // ---------- 锁 8：每帧 catch 告警 once 闩（禁 60 次/秒刷屏，回修轮 S2） ----------

        private static bool ProbeOnceLatchInvariant(string body)
        {
            int guard = body.IndexOf("if (!s_probeWarned)", StringComparison.Ordinal);
            int set = body.IndexOf("s_probeWarned = true;", StringComparison.Ordinal);
            int warn = body.IndexOf("LogWarning", StringComparison.Ordinal);
            return body.Contains("s_probeWarned = false;")
                && guard >= 0 && set > guard && warn > set; // 闩 → 置位 → 告警顺序，告警必须被闩包住
        }

        [Fact]
        public void ProbeCatch_HasOnceLatch()
        {
            string body = ExtractMethodBody(DriverSource(), "public static AimBoundsVerdict Probe(Vector3 aimPoint)");
            Assert.True(ProbeOnceLatchInvariant(body),
                "越界探针 catch 告警必须被 once 闩包住（首次告警，恢复正常后复位再报）");
        }

        [Fact]
        public void ProbeCatch_Mutation_RemoveLatch_IsCaught()
        {
            // 变异：删掉闩的守卫（告警变回每帧无条件刷屏）→ 锁 8 红
            string body = ExtractMethodBody(DriverSource(), "public static AimBoundsVerdict Probe(Vector3 aimPoint)");
            string mutated = body.Replace("if (!s_probeWarned)", "if (true)");
            Assert.DoesNotContain("if (!s_probeWarned)", mutated); // 自证变异真发生
            Assert.False(ProbeOnceLatchInvariant(mutated), "变异（删除探针告警闩守卫）必须被锁判红");
        }

        [Fact]
        public void ProbeCatch_Mutation_RemoveReset_IsCaught()
        {
            // 变异：删掉恢复复位（闩只进不出 → 恢复后不再报）→ 锁 8 红
            string body = ExtractMethodBody(DriverSource(), "public static AimBoundsVerdict Probe(Vector3 aimPoint)");
            string mutated = body.Replace("s_probeWarned = false;", "");
            Assert.DoesNotContain("s_probeWarned = false;", mutated); // 自证变异真发生
            Assert.False(ProbeOnceLatchInvariant(mutated), "变异（删除探针闩复位）必须被锁判红");
        }

        private static bool HoverOnceLatchInvariant(string body)
        {
            int guard = body.IndexOf("if (!_warnedHoverQuery)", StringComparison.Ordinal);
            int set = body.IndexOf("_warnedHoverQuery = true;", StringComparison.Ordinal);
            int warn = body.IndexOf("LogWarning", StringComparison.Ordinal);
            return body.Contains("_warnedHoverQuery = false;")
                && guard >= 0 && set > guard && warn > set;
        }

        [Fact]
        public void HoverQuery_HasOnceLatch()
        {
            string body = ExtractMethodBody(DriverSource(), "private Character ResolveHoverTarget()");
            Assert.True(HoverOnceLatchInvariant(body),
                "准星目标查询 catch 告警必须被 once 闩包住（首次告警，无异常帧后复位再报）");
        }

        [Fact]
        public void HoverQuery_Mutation_RemoveLatch_IsCaught()
        {
            // 变异：删掉闩的守卫 → 锁 8 红
            string body = ExtractMethodBody(DriverSource(), "private Character ResolveHoverTarget()");
            string mutated = body.Replace("if (!_warnedHoverQuery)", "if (true)");
            Assert.DoesNotContain("if (!_warnedHoverQuery)", mutated); // 自证变异真发生
            Assert.False(HoverOnceLatchInvariant(mutated), "变异（删除准星查询告警闩守卫）必须被锁判红");
        }

        [Fact]
        public void HoverQuery_Mutation_RemoveReset_IsCaught()
        {
            // 变异：删掉闩复位 → 锁 8 红
            string body = ExtractMethodBody(DriverSource(), "private Character ResolveHoverTarget()");
            string mutated = body.Replace("_warnedHoverQuery = false;", "");
            Assert.DoesNotContain("_warnedHoverQuery = false;", mutated); // 自证变异真发生
            Assert.False(HoverOnceLatchInvariant(mutated), "变异（删除准星查询闩复位）必须被锁判红");
        }

        // ---------- 锁 9：G14② 判定原点与真实结算同口径（圆=圆心 / 锥线=自身锚点含 offset，回修轮 F1） ----------

        private static bool JudgeOriginInvariant(string body)
        {
            return body.Contains("Vector3 judgeOrigin = _shape.Kind == AimShapeKind.Circle")
                && body.Contains("? CircleCenter(aimPoint, casterAnchor, target)")
                && body.Contains(": casterAnchor;")
                && body.Contains("HorizontalDistance(judgeOrigin, target.transform.position)")
                && body.Contains("AimFeedbackRules.EffectiveRangeOf(_shape)")
                && !body.Contains("HorizontalDistance(_caster.transform.position, target.transform.position)");
        }

        [Fact]
        public void G14b_JudgeOrigin_MirrorsRealSettlement()
        {
            Assert.True(JudgeOriginInvariant(RefreshVisualsBody()),
                "判定距离原点必须与真实结算同口径：圆域从圆心（CircleCenter）量、锥/线从自身锚点（casterAnchor 含 offset）量，" +
                "禁止从施法者裸位置量（真实结算圆域 anchor=ResolveCenter、锥线 anchor=origin+dir×Offset）");
        }

        [Fact]
        public void G14b_Mutation_BackToCasterPosition_IsCaught()
        {
            // 变异：判定距离退化回施法者裸位置（旧缺陷本体）→ 锁 9 红
            string body = RefreshVisualsBody();
            string mutated = body.Replace(
                "HorizontalDistance(judgeOrigin, target.transform.position)",
                "HorizontalDistance(_caster.transform.position, target.transform.position)");
            Assert.DoesNotContain("HorizontalDistance(judgeOrigin, target.transform.position)", mutated); // 自证变异真发生
            Assert.False(JudgeOriginInvariant(mutated), "变异（判定原点退回施法者位置）必须被锁判红");
        }

        [Fact]
        public void G14b_Mutation_CircleUsesCasterAnchor_IsCaught()
        {
            // 变异：圆域判定原点改用自身锚点（圆心语义丢失）→ 锁 9 红
            string body = RefreshVisualsBody();
            string mutated = body.Replace(
                "? CircleCenter(aimPoint, casterAnchor, target)",
                "? casterAnchor");
            Assert.DoesNotContain("CircleCenter(aimPoint, casterAnchor, target)", mutated); // 自证变异真发生
            Assert.False(JudgeOriginInvariant(mutated), "变异（圆域判定原点改用自身锚点）必须被锁判红");
        }


        // ---------- 锁 10：front_single 缺省张角单源（预览常量 = 2× 真实结算缺省半角，回修轮 S3） ----------

        private static float ParseFrontSingleHalfAngle(string querySrc)
        {
            // 真实结算 EnemyFrontSingle 分支：float halfAngle = plan.HasAngle ? plan.Angle * 0.5f : <缺省半角>f;
            const string marker = "plan.HasAngle ? plan.Angle * 0.5f : ";
            int at = querySrc.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return -1f;
            int end = querySrc.IndexOf(';', at);
            if (end < 0) return -1f;
            return ParseFloatLiteral(querySrc.Substring(at + marker.Length, end - at - marker.Length));
        }

        private static float ParsePreviewFrontSingleAngle(string rulesSrc)
        {
            const string marker = "public const float FrontSingleDefaultAngleDeg = ";
            int at = rulesSrc.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return -1f;
            int end = rulesSrc.IndexOf(';', at);
            if (end < 0) return -1f;
            return ParseFloatLiteral(rulesSrc.Substring(at + marker.Length, end - at - marker.Length));
        }

        private static float ParseFloatLiteral(string literal)
        {
            literal = literal.Trim();
            if (!literal.EndsWith("f", StringComparison.Ordinal)) return -1f;
            float value;
            if (!float.TryParse(literal.Substring(0, literal.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return -1f;
            return value;
        }

        private static bool FrontSingleIdentityInvariant(string querySrc, string rulesSrc)
        {
            float half = ParseFrontSingleHalfAngle(querySrc);
            float full = ParsePreviewFrontSingleAngle(rulesSrc);
            return half > 0f && full > 0f && Math.Abs(full - half * 2f) < 0.001f;
        }

        [Fact]
        public void FrontSingleDefault_MirrorsRealSettlement()
        {
            string query = QuerySource();
            string rules = RulesSource();
            Assert.True(FrontSingleIdentityInvariant(query, rules),
                "预览侧 FrontSingleDefaultAngleDeg 必须 = 2× 真实结算（SkillTargetQuery EnemyFrontSingle 分支）缺省半角，禁两份硬编码");
            // 编译态常量同源双重钉死：源文本解析值 ×2 必须等于编译后的常量
            Assert.Equal(AimFeedbackRules.FrontSingleDefaultAngleDeg, ParseFrontSingleHalfAngle(query) * 2f, 3);
        }

        [Fact]
        public void FrontSingleDefault_Mutation_RealSettlementHalfAngle_IsCaught()
        {
            // 变异：真实结算缺省半角从 90 改 100 → 预览常量不再同源 → 锁 10 红
            string query = QuerySource();
            string mutated = query.Replace(
                "plan.HasAngle ? plan.Angle * 0.5f : 90f",
                "plan.HasAngle ? plan.Angle * 0.5f : 100f");
            Assert.DoesNotContain(": 90f", mutated); // 自证变异真发生
            Assert.False(FrontSingleIdentityInvariant(mutated, RulesSource()), "变异（真实结算缺省半角漂移）必须被锁判红");
        }

        [Fact]
        public void FrontSingleDefault_Mutation_PreviewConstant_IsCaught()
        {
            // 变异：预览常量从 180 改 160 → 与真实结算分叉 → 锁 10 红
            string rules = RulesSource();
            string mutated = rules.Replace(
                "public const float FrontSingleDefaultAngleDeg = 180f;",
                "public const float FrontSingleDefaultAngleDeg = 160f;");
            Assert.DoesNotContain("= 180f;", mutated); // 自证变异真发生
            Assert.False(FrontSingleIdentityInvariant(QuerySource(), mutated), "变异（预览常量分叉）必须被锁判红");
        }

        // ---------- 锁 11：EffectiveRangeOf 逐形态分派（圆不吃 range，回修轮 F1 回落语义） ----------

        private static bool EffectiveRangeBodyInvariant(string body)
        {
            return body.Contains("if (!s.IsValid) return 0f;")
                && body.Contains("case AimShapeKind.Circle: return s.Radius;")
                && body.Contains("case AimShapeKind.Line: return s.Length;")
                && body.Contains("case AimShapeKind.Cone: return s.Range;")
                && !body.Contains("if (s.Range > 0f) return s.Range;");
        }

        [Fact]
        public void EffectiveRange_DispatchMatchesRealSettlement()
        {
            string body = ExtractMethodBody(RulesSource(), "public static float EffectiveRangeOf(AimShapeSpec s)");
            Assert.True(EffectiveRangeBodyInvariant(body),
                "EffectiveRangeOf 必须逐形态分派（圆=radius 不吃 range、线=length、锥=range），" +
                "禁止旧「range>0 全局换基准」写法回归（真实圆域结算从不消费 range）");
        }

        [Fact]
        public void EffectiveRange_Mutation_ReaddRangeOverride_IsCaught()
        {
            // 变异：把圆域分支替换成旧「range>0 全局换基准」写法 → 锁 11 红
            string body = ExtractMethodBody(RulesSource(), "public static float EffectiveRangeOf(AimShapeSpec s)");
            string mutated = body.Replace(
                "case AimShapeKind.Circle: return s.Radius;",
                "if (s.Range > 0f) return s.Range;");
            Assert.DoesNotContain("case AimShapeKind.Circle: return s.Radius;", mutated); // 自证变异真发生
            Assert.False(EffectiveRangeBodyInvariant(mutated), "变异（range 全局换基准回归）必须被锁判红");
        }

        // ---------- 源码读取助手（同 AdminPanelWiringLockTests 范式） ----------

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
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
