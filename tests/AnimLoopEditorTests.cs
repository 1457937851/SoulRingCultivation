using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-演出精校（动作循环单）：anim_spec 循环段可视化编辑器纯核心规则 + UI 源码锁。
    ///
    /// 可测边界（如实声明）：tests 只引用 Core 程序集（SkillForgePanel / PreviewCloneRig 属插件侧），所以：
    ///   · 纯核心规则（AnimLoopEditorRules / SkillActionParser 写口径 / ResolveClipPlan 同口径）→ 直接行为断言；
    ///   · 插件侧 UI（时间轴区高度、speed 所有权、预览路由不回落玩家）→ 源码锁范式（读源码字符串断言）。
    /// 纯渲染不可测部分：拖拽手感、TMP 像素、冻结帧观感——只能端内看，本文件不假装覆盖。
    /// 本地化断言依赖 L.UseEnglish=false：本类与 AffixTests 等同放 StaticRuntimeState collection 串行，杜绝注入残留假红。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class AnimLoopEditorTests : IDisposable
    {
        private readonly bool _origEnglish;

        public AnimLoopEditorTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------------- 含引导判定 ----------------

        [Fact]
        public void IsChanneled_NullDef_False()
        {
            Assert.False(AnimLoopEditorRules.IsChanneled(null));
        }

        [Fact]
        public void IsChanneled_DurationZeroOrNegative_False()
        {
            var zero = new SkillDefV3();
            zero.Channel.Duration = 0f;
            Assert.False(AnimLoopEditorRules.IsChanneled(zero));

            var neg = new SkillDefV3();
            neg.Channel.Duration = -1f; // schema MinOnly(0) 已拦，此处防御手写 JSON 绕过
            Assert.False(AnimLoopEditorRules.IsChanneled(neg));
        }

        [Fact]
        public void IsChanneled_PositiveDuration_True()
        {
            var def = new SkillDefV3();
            def.Channel.Duration = 1.5f;
            Assert.True(AnimLoopEditorRules.IsChanneled(def));
        }

        [Fact]
        public void IsChanneled_NullChannel_False()
        {
            var def = new SkillDefV3();
            def.Channel = null;
            Assert.False(AnimLoopEditorRules.IsChanneled(def));
        }

        // ---------------- 拖柄钳制（a<b 且 a,b∈[0,1]，最小段宽） ----------------

        [Fact]
        public void ClampSegStart_ClampsToZeroOneAndBelowEndMinusGap()
        {
            Assert.Equal(0.5f, AnimLoopEditorRules.ClampSegStart(0.5f, 0.8f), 4);
            Assert.Equal(0.7f, AnimLoopEditorRules.ClampSegStart(0.9f, 0.8f), 4);   // 撞终点柄：钳到 end-0.1
            Assert.Equal(0f, AnimLoopEditorRules.ClampSegStart(-0.2f, 0.8f), 4);
            Assert.Equal(0f, AnimLoopEditorRules.ClampSegStart(0.03f, 0.05f), 4);   // end<最小段宽：起点落 0
            Assert.Equal(0f, AnimLoopEditorRules.ClampSegStart(float.NaN, 0.5f), 4);
        }

        [Fact]
        public void ClampSegEnd_ClampsToZeroOneAndAboveStartPlusGap()
        {
            Assert.Equal(0.8f, AnimLoopEditorRules.ClampSegEnd(0.2f, 0.8f), 4);
            Assert.Equal(0.3f, AnimLoopEditorRules.ClampSegEnd(0.2f, 0.25f), 4);    // 不足最小段宽：顶到 start+0.1
            Assert.Equal(1f, AnimLoopEditorRules.ClampSegEnd(0.95f, 1.5f), 4);
            Assert.Equal(1f, AnimLoopEditorRules.ClampSegEnd(0.95f, 1.0f), 4);      // start+gap 超 1：终点落 1
            Assert.Equal(1f, AnimLoopEditorRules.ClampSegEnd(1.0f, 0.5f), 4);
            Assert.Equal(0.1f, AnimLoopEditorRules.ClampSegEnd(0f, float.NaN), 4);
        }

        [Fact]
        public void ClampSegPair_AlwaysProducesValidSegment()
        {
            float[][] cases = new[]
            {
                new[] { 1f, 1f }, new[] { 0.95f, 0.05f }, new[] { 0.5f, 0.5f },
                new[] { 0f, 0f }, new[] { -1f, 2f }, new[] { float.NaN, 0.5f },
            };
            foreach (float[] c in cases)
            {
                float a = c[0], b = c[1];
                AnimLoopEditorRules.ClampSegPair(ref a, ref b);
                Assert.True(a >= 0f && a <= 1f, "起点越界：" + a);
                Assert.True(b >= 0f && b <= 1f, "终点越界：" + b);
                Assert.True(b - a >= AnimLoopEditorRules.MinSegGap - 1e-5f, "段宽不足：" + a + ".." + b);
                Assert.True(a < b, "未保持 a<b：" + a + ".." + b);
            }
        }

        [Fact]
        public void ClampSegPair_OrderingMatters_StartClampedBeforeEnd()
        {
            // 顺序锁：必须先钳起点（用原 end 做上界）、再用钳后起点钳终点。
            // (0.9,0.1) 有区分度（旧用例 (1,1) 两序都得 (0.9,1) 无区分度，已换）：
            //   正序 = ClampSegStart(0.9,0.1)=0 → ClampSegEnd(0,0.1)=0.1 ⇒ (0,0.1)；
            //   反序 = ClampSegEnd(0.9,0.1)=1 → ClampSegStart(0.9,1)=0.9 ⇒ (0.9,1)。
            float a = 0.9f, b = 0.1f;
            AnimLoopEditorRules.ClampSegPair(ref a, ref b);
            Assert.Equal(0f, a, 4);
            Assert.Equal(0.1f, b, 4);

            // 反序 oracle：先钳终点再钳起点的结果必须与正序显著不同（区分度自证，防回退到两序同果的废用例）
            float ra = 0.9f, rb = 0.1f;
            float revEnd = AnimLoopEditorRules.ClampSegEnd(ra, rb);
            float revStart = AnimLoopEditorRules.ClampSegStart(ra, revEnd);
            Assert.Equal(0.9f, revStart, 4);
            Assert.Equal(1f, revEnd, 4);
            Assert.True(Math.Abs(revStart - a) > 0.5f && Math.Abs(revEnd - b) > 0.5f,
                "反序与正序结果无区分度（|Δstart|=" + Math.Abs(revStart - a) + ", |Δend|=" + Math.Abs(revEnd - b) + "），用例失去顺序锚定");
        }

        // ---------------- seg 写口径（SkillActionParser 单源手术） ----------------

        [Fact]
        public void WithSegment_NoExistingSeg_AppendsCanonical()
        {
            Assert.Equal("swing_axe0; seg:0.2,0.8", SkillActionParser.WithSegment("swing_axe0", 0.2f, 0.8f));
            Assert.Equal("swing_axe0; seg:0.2,0.8", SkillActionParser.WithSegment("swing_axe0;", 0.2f, 0.8f)); // 尾部分隔符收口
        }

        [Fact]
        public void WithSegment_ExistingSeg_ReplacedInPlace_PreservingOtherTokens()
        {
            Assert.Equal("swing_axe0; seg:0.3,0.7", SkillActionParser.WithSegment("swing_axe0; seg:0.2,0.8", 0.3f, 0.7f));
            Assert.Equal("swing_axe0+swing_axe2; dash:1.2; hold:0.5; seg:0.3,0.7",
                SkillActionParser.WithSegment("swing_axe0+swing_axe2; dash:1.2; hold:0.5; seg:0.2,0.8", 0.3f, 0.7f));
            // 中文逗号写法的 seg 也原位替换
            Assert.Equal("swing_axe0; seg:0.3,0.7", SkillActionParser.WithSegment("swing_axe0; seg:0.2，0.8", 0.3f, 0.7f));
        }

        [Fact]
        public void WithSegment_TokenContainingSegSubstring_Untouched()
        {
            // 「myseg:1,2」里的 "seg:1,2" 子串不得被手术误伤（前一字非标识符守卫）
            string r = SkillActionParser.WithSegment("myseg:1,2; swing_axe0; seg:0.2,0.8", 0.3f, 0.7f);
            Assert.Equal("myseg:1,2; swing_axe0; seg:0.3,0.7", r);
        }

        [Fact]
        public void WithSegment_NoActionOrExplicitNone_ReturnsUnchanged()
        {
            Assert.Equal("none", SkillActionParser.WithSegment("none", 0.2f, 0.8f));
            Assert.Equal("", SkillActionParser.WithSegment("", 0.2f, 0.8f));
            Assert.Equal("", SkillActionParser.WithSegment(null, 0.2f, 0.8f));
            Assert.Equal("seg:0.2,0.8", SkillActionParser.WithSegment("seg:0.2,0.8", 0.3f, 0.7f)); // 无动作 token：seg 无从挂靠，原样
        }

        [Fact]
        public void WithoutSegment_RemovesSegOnly_PreservingOtherTokens()
        {
            Assert.Equal("swing_axe0", SkillActionParser.WithoutSegment("swing_axe0; seg:0.2,0.8"));
            Assert.Equal("swing_axe0; dash:1.2", SkillActionParser.WithoutSegment("swing_axe0; seg:0.2,0.8; dash:1.2"));
            Assert.Equal("swing_axe0,dash:1.5", SkillActionParser.WithoutSegment("swing_axe0,seg:0.2,0.8,dash:1.5")); // 逗号分隔符残留收口
            Assert.Equal("", SkillActionParser.WithoutSegment("seg:0.2,0.8"));
            Assert.Equal("swing_axe0", SkillActionParser.WithoutSegment("swing_axe0")); // 无 seg 原样
            Assert.Equal("none", SkillActionParser.WithoutSegment("none"));
        }

        [Fact]
        public void WithAction_ReplacesFirstTrigger_PreservingSegAndOthers()
        {
            Assert.Equal("swing_axe1; seg:0.2,0.8", SkillActionParser.WithAction("swing_axe0; seg:0.2,0.8", "swing_axe1"));
            Assert.Equal("swing_longsword0+swing_axe2; dash:1.2",
                SkillActionParser.WithAction("swing_axe0+swing_axe2; dash:1.2", "swing_longsword0"));
            Assert.Equal("swing_axe0", SkillActionParser.WithAction("", "swing_axe0"));
            Assert.Equal("swing_axe0", SkillActionParser.WithAction(null, "swing_axe0"));
            Assert.Equal("swing_axe0", SkillActionParser.WithAction("none", "swing_axe0"));
            Assert.Equal("swing_axe1", SkillActionParser.WithAction("swing_axe0", "  swing_axe1 ")); // 动作名 trim
        }

        [Fact]
        public void WithAction_NoneOrEmpty_ClearsToExplicitNone()
        {
            Assert.Equal("none", SkillActionParser.WithAction("swing_axe0; seg:0.2,0.8", "none"));
            Assert.Equal("none", SkillActionParser.WithAction("swing_axe0; seg:0.2,0.8", "  none "));
            Assert.Equal("none", SkillActionParser.WithAction("swing_axe0; seg:0.2,0.8", ""));
            Assert.Equal("none", SkillActionParser.WithAction("swing_axe0; seg:0.2,0.8", null));
        }

        // ---------------- 写入 ↔ ResolveClipPlan 同一口径（写回值原样生效） ----------------

        // ---------------- 摘要与兜底提示 ----------------

        [Fact]
        public void SegSummary_FormatsPercentRoundTrip()
        {
            Assert.Equal("循环 20%~80%", AnimLoopEditorRules.SegSummary(0.2f, 0.8f));
            Assert.Equal("循环 35%~85%", AnimLoopEditorRules.SegSummary(0.345f, 0.845f)); // 四舍五入（离零）
            Assert.Equal("循环 0%~100%", AnimLoopEditorRules.SegSummary(float.NaN, 1.5f)); // 先钳再取整
        }

        [Fact]
        public void PercentLabel_ClampsAndRounds()
        {
            Assert.Equal(20, AnimLoopEditorRules.PercentLabel(0.2f));
            Assert.Equal(100, AnimLoopEditorRules.PercentLabel(0.995f));
            Assert.Equal(99, AnimLoopEditorRules.PercentLabel(0.994f));
            Assert.Equal(0, AnimLoopEditorRules.PercentLabel(float.NaN));
            Assert.Equal(0, AnimLoopEditorRules.PercentLabel(-0.5f));
            Assert.Equal(100, AnimLoopEditorRules.PercentLabel(1.5f));
        }

        [Fact]
        public void RowSummary_ChanneledWithSeg_ShowsActionAndLoopSegment()
        {
            Assert.Equal("swing_axe0 · 循环 20%~80%", AnimLoopEditorRules.RowSummary("swing_axe0; seg:0.2,0.8", true));
            // seg 值经 ResolveClipPlan 同口径取出：窄段补齐在摘要里如实呈现
            Assert.Equal("swing_axe0 · 循环 85%~100%", AnimLoopEditorRules.RowSummary("swing_axe0; seg:0.85,0.86", true));
            Assert.Equal("swing_axe0 · 循环 20%~80%（带位移）", AnimLoopEditorRules.RowSummary("swing_axe0; dash:1.2; seg:0.2,0.8", true));
        }

        [Fact]
        public void RowSummary_NoSegOrNonChanneled_ShowsActionOnly()
        {
            Assert.Equal("swing_axe0", AnimLoopEditorRules.RowSummary("swing_axe0", true));
            Assert.Equal("swing_axe0", AnimLoopEditorRules.RowSummary("swing_axe0; seg:0.2,0.8", false)); // 无引导：完整形态不展示
            Assert.Equal("swing_axe0（带位移）", AnimLoopEditorRules.RowSummary("swing_axe0; dash:1.2", false));
            Assert.Equal("", AnimLoopEditorRules.RowSummary("", true));
            Assert.Equal("", AnimLoopEditorRules.RowSummary("none", true));
            Assert.Equal("", AnimLoopEditorRules.RowSummary(null, true));
        }

        [Fact]
        public void NeedsSegmentHint_ChanneledNoSegNoHold_True()
        {
            var def = new SkillDefV3();
            def.Channel.Duration = 2f;
            Assert.True(AnimLoopEditorRules.NeedsSegmentHint(def, "swing_axe0"));
        }

        [Fact]
        public void NeedsSegmentHint_SegOrHoldOrNoChannelOrNoAction_False()
        {
            var channeled = new SkillDefV3();
            channeled.Channel.Duration = 2f;
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(channeled, "swing_axe0; seg:0.2,0.8")); // 有 seg → 不提示
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(channeled, "swing_axe0; hold:0.9"));    // 有 hold（冻结姿态同样规避整段反复）→ 不提示
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(channeled, ""));                        // 无动作 → 不提示
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(channeled, "none"));
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(channeled, null));

            var noChannel = new SkillDefV3();
            noChannel.Channel.Duration = 0f;
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(noChannel, "swing_axe0"));              // 无引导 → 不提示
            Assert.False(AnimLoopEditorRules.NeedsSegmentHint(null, "swing_axe0"));
        }

        // ---------------- 完整引导预览按钮启停（克隆缺失置灰，不回落玩家） ----------------

        [Fact]
        public void FullPreviewEnabled_RequiresCloneRoutableAndValidPlan()
        {
            var plan = SkillActionParser.ResolveClipPlan(SkillActionParser.Parse("swing_axe0; seg:0.2,0.8"), 0f);
            Assert.True(plan.IsValid);
            Assert.True(AnimLoopEditorRules.FullPreviewEnabled(true, plan));   // 克隆可路由 + 片段有效 → 可点
            Assert.False(AnimLoopEditorRules.FullPreviewEnabled(false, plan)); // 克隆缺失/不可路由 → 置灰（绝不回落真玩家）
            Assert.False(AnimLoopEditorRules.FullPreviewEnabled(true, DdAnimClipPlan.None));
            Assert.False(AnimLoopEditorRules.FullPreviewEnabled(false, DdAnimClipPlan.None));
        }

        // ---------------- 常量契约 ----------------

        [Fact]
        public void MinSegGap_ExceedsResolveClipPlanWidenThreshold()
        {
            Assert.Equal(0.1f, AnimLoopEditorRules.MinSegGap, 4);
            Assert.True(AnimLoopEditorRules.MinSegGap > 0.05f,
                "UI 最小段宽必须大于 ResolveClipPlan 的 0.05 宽度补齐阈值，否则拖柄写回值会被运行时补齐篡改（口径漂移）");
            Assert.Equal(2, AnimLoopEditorRules.FullPreviewLoopRounds);
        }

        // ---------------- 本地化键登记 ----------------

        [Fact]
        public void AnimLoopLocalizationKeys_AreDeclaredAndFormat()
        {
            string loc = ReadSource("src", "Core", "Localization.cs");
            foreach (string key in new[] { "forge_animloop_seg_summary", "forge_animloop_toggle", "forge_animloop_full_preview", "forge_animloop_clear_seg", "forge_animloop_progress", "forge_animloop_hint" })
            {
                Assert.Contains("\"" + key + "\"", loc, StringComparison.Ordinal);
            }
            Assert.Equal("循环 20%~80%", L.F("forge_animloop_seg_summary", 20, 80));
            Assert.Equal("建议设置循环段，否则引导期将反复完整播放动作", L.T("forge_animloop_hint"));
            Assert.Equal("循环段", L.T("forge_animloop_toggle"));
        }

        // ---------------- UI 源码锁（插件侧零 Unity 运行时的替代锚定） ----------------

        [Fact]
        public void PreviewCloneRig_SpeedTouches_OnlyOnCloneAnimator()
        {
            // Animator.speed 所有权锁：克隆预览文件里每个 .speed 触点的宿主必须只能是克隆体 Animator/速度暂存字段，
            // 真玩家本体 speed（DdBuffs 单一合成器所有）永不触碰——攻击期 Animator.speed 所有权教训。
            // 锁先剔注释再匹配（记债经验：文本锁先剔注释，防注释里的名词假锚定/假红）。
            string src = StripComments(ReadSource("src", "PreviewCloneRig.cs"));
            var matches = Regex.Matches(src, @"(\w+)\.speed");
            Assert.True(matches.Count > 0, "PreviewCloneRig.cs 里没有 .speed 触点（锁失去锚定，检查锁本身）");
            foreach (Match m in matches)
            {
                string owner = m.Groups[1].Value;
                Assert.True(owner == "_cloneAnim" || owner == "_frozenSpeed",
                    "PreviewCloneRig.cs 出现非克隆体 Animator 的 .speed 触点：" + owner);
            }
        }

        [Fact]
        public void SkillForgePanel_NeverTouchesAnimatorSpeed()
        {
            // 面板层零 Animator.speed 触点：冻结/回常态全部委托 PreviewCloneRig（只打克隆体）；先剔注释再匹配
            string src = StripComments(ReadSource("src", "SkillForgePanel.cs"));
            Assert.DoesNotContain(".speed", src, StringComparison.Ordinal);
        }

        [Fact]
        public void FreezeAnimLoopAt_NeverFallsBackToPlayer()
        {
            // 冻结预览路由锁：克隆缺失/无动作静默跳过——方法体里不允许出现任何真玩家播放路由（先剔注释再匹配）
            string src = StripComments(ReadSource("src", "SkillForgePanel.cs"));
            string body = ExtractMethodBody(src, "private static void FreezeAnimLoopAt");
            Assert.Contains("s_previewRig.FreezeAt(", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SharedAnimRouter", body, StringComparison.Ordinal);
            Assert.DoesNotContain("PlayOnPlayer", body, StringComparison.Ordinal);
            Assert.DoesNotContain("AnimBrowser", body, StringComparison.Ordinal);
        }

        [Fact]
        public void PreviewCloneRig_FreezeAndFullPreview_NeverFallBackToPlayer()
        {
            // rig 侧回落零锁（面板侧代理锁防不住 rig 内部静默回落——闸门实证：FreezeAt 克隆缺失回落
            // SharedAnimRouter 时 32/32 全绿未红）：FreezeAt/StartFullPreview 方法体（剔注释后）不允许任何
            // 真玩家播放路由（SharedAnimRouter 回落 / AnimBrowser / Player.m_localPlayer）。
            string src = StripComments(ReadSource("src", "PreviewCloneRig.cs"));

            string freeze = ExtractMethodBody(src, "public bool FreezeAt(string stateName, float t)");
            Assert.Contains("_cloneAnim.Play(", freeze, StringComparison.Ordinal); // 正向锚点：锁的确实是真实方法体
            Assert.DoesNotContain("SharedAnimRouter", freeze, StringComparison.Ordinal);
            Assert.DoesNotContain("AnimBrowser", freeze, StringComparison.Ordinal);
            Assert.DoesNotContain("m_localPlayer", freeze, StringComparison.Ordinal);

            string full = ExtractMethodBody(src, "public bool StartFullPreview(DdAnimClipPlan plan)");
            Assert.Contains("_cloneAnim.Play(", full, StringComparison.Ordinal); // 正向锚点：锁的确实是真实方法体
            Assert.DoesNotContain("SharedAnimRouter", full, StringComparison.Ordinal);
            Assert.DoesNotContain("AnimBrowser", full, StringComparison.Ordinal);
            Assert.DoesNotContain("m_localPlayer", full, StringComparison.Ordinal);
        }

        [Fact]
        public void AnimLoopAreaExpanded_FitsViewportWithFieldRow()
        {
            // 视口核算锁不动自证：字段行 + 展开时间轴区（含提示行）无需滚动即可同屏（视口 222 常量不变，
            // 由既有 SkillForgePanelViewportEmptyStateTests 继续锚定 222 与 7 行核算，本锁只加「不挤爆」约束）
            string src = ReadSource("src", "SkillForgePanel.cs");
            float rowH = ConstFloat(src, "ParamPanelRowHeight");
            float viewport = ConstFloat(src, "ParamPanelViewportHeight");
            float hintH = ConstFloat(src, "AnimLoopAreaHintH");
            float plainH = ConstFloat(src, "AnimLoopAreaPlainH");
            Assert.Equal(26f, rowH, 3);
            Assert.Equal(222f, viewport, 3);
            Assert.Equal(112f, hintH, 3);
            Assert.Equal(92f, plainH, 3);
            Assert.True(plainH < hintH, "含提示行高度应大于无提示行高度");
            Assert.True(hintH + rowH <= viewport, "展开（含提示行）时 字段行+时间轴区 应同屏可见（" + (hintH + rowH) + " > " + viewport + "）");
            Assert.True(plainH + rowH <= viewport, "展开（无提示行）时 字段行+时间轴区 应同屏可见");
        }

        // ---------------- 源码锁辅助 ----------------

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧拷贝不识别 char 字面量，遇到 `'"'` 会错进字符串状态并漏剥后续注释（探针：ConsoleCommands 一处漏剥）；本文件过本助手的输入（PreviewCloneRig/SkillForgePanel）逐字节不变（Localization.cs 只 ReadSource、不过本助手）。</summary>
        private static string StripComments(string src)
        {
            return SourceLockKit.StripComments(src);
        }

        private static string ExtractMethodBody(string src, string anchor)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(src, anchor);
        }

        private static float ConstFloat(string src, string name)
        {
            var m = Regex.Match(src, @"const\s+(?:float|int)\s+" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)f?\s*;");
            Assert.True(m.Success, "源码里找不到常量：" + name);
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
