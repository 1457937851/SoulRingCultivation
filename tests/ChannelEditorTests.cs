using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 动作循环缺口修复（channel 编辑器）：引导矩阵专用编辑器 Core 访问器 + UI 源码锁。
    ///
    /// 背景（端内回归真缺口）：时间轴编辑区规则=「仅含引导（channel.duration>0）的技能显示」，但内置 19 模板
    /// 全无 channel，channel 字段在编辑器里是「引导矩阵：专用编辑器」灰占位（不可点）——纯 UI 路径永远进不了
    /// 时间轴。本波把 channel Group 换成专用编辑器（duration/move_policy/release_mode/release_on_interrupt/
    /// drain 曲线），duration>0 提交后整面板重建，anim_spec 行按 AnimLoopEditorRules.IsChanneled 重判换
    /// 时间轴形态（衔接锁见 Panel_DurationEdit_RebuildsPanel_ForTimelineForm）。
    ///
    /// 可测边界：tests 只引用 Core 程序集（SkillForgePanel 属插件侧），访问器直接行为断言；
    /// 插件侧 UI（分派、附注渲染、重建衔接）走源码锁范式（剔注释 + 锚生产调用点）。
    /// 本地化断言依赖 L.UseEnglish=false：与 AnimLoopEditorTests 等同放 StaticRuntimeState collection 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ChannelEditorTests : IDisposable
    {
        private readonly bool _origEnglish;

        public ChannelEditorTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------------- 一、访问器往返 ---------------- 

        [Fact]
        public void ChannelAccessors_RoundTrip_AllEditedFields()
        {
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.SetChannelDuration(def, 2.5f));
            Assert.True(SkillForgeEditing.SetChannelMovePolicy(def, "slow"));
            Assert.True(SkillForgeEditing.SetChannelReleaseMode(def, "on_complete"));
            Assert.True(SkillForgeEditing.SetChannelReleaseOnInterrupt(def, true));
            Assert.True(SkillForgeEditing.SetChannelDrainKind(def, "exponential"));
            Assert.True(SkillForgeEditing.SetChannelDrainRate(def, 0.5f));
            Assert.True(SkillForgeEditing.SetChannelDrainCap(def, 3f));

            Assert.Equal(2.5f, SkillForgeEditing.GetChannelDuration(def), 4);
            Assert.Equal("slow", SkillForgeEditing.GetChannelMovePolicy(def));
            Assert.Equal("on_complete", SkillForgeEditing.GetChannelReleaseMode(def));
            Assert.True(SkillForgeEditing.GetChannelReleaseOnInterrupt(def));
            Assert.Equal("exponential", SkillForgeEditing.GetChannelDrainKind(def));
            Assert.Equal(0.5f, SkillForgeEditing.GetChannelDrainRate(def), 4);
            Assert.Equal(3f, SkillForgeEditing.GetChannelDrainCap(def), 4);
        }

        [Fact]
        public void ChannelAccessors_JsonRoundTrip_StableBytes()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            Assert.True(SkillForgeEditing.SetChannelDuration(def, 2.5f));
            Assert.True(SkillForgeEditing.SetChannelMovePolicy(def, "free"));
            Assert.True(SkillForgeEditing.SetChannelReleaseMode(def, "on_release"));
            Assert.True(SkillForgeEditing.SetChannelReleaseOnInterrupt(def, true));
            Assert.True(SkillForgeEditing.SetChannelDrainKind(def, "step"));
            Assert.True(SkillForgeEditing.SetChannelDrainRate(def, 0.25f));
            Assert.True(SkillForgeEditing.SetChannelDrainCap(def, 2f));

            string json = SkillDefV3Json.Serialize(def);
            Assert.True(SkillDefV3Json.TryDeserialize(json, out SkillDefV3 back, out string error), error);
            Assert.Equal(2.5f, SkillForgeEditing.GetChannelDuration(back), 4);
            Assert.Equal("free", SkillForgeEditing.GetChannelMovePolicy(back));
            Assert.Equal("on_release", SkillForgeEditing.GetChannelReleaseMode(back));
            Assert.True(SkillForgeEditing.GetChannelReleaseOnInterrupt(back));
            Assert.Equal("step", SkillForgeEditing.GetChannelDrainKind(back));
            Assert.Equal(0.25f, SkillForgeEditing.GetChannelDrainRate(back), 4);
            Assert.Equal(2f, SkillForgeEditing.GetChannelDrainCap(back), 4);
            Assert.Equal(json, SkillDefV3Json.Serialize(back)); // 规范化字节稳定
        }

        [Fact]
        public void ChannelAccessors_DefaultReads_FromClassAndMetaSingleSource()
        {
            var def = new SkillDefV3(); // Channel 恒非空（SkillDefV3 初值），读回落=结构缺省
            Assert.Equal(0f, SkillForgeEditing.GetChannelDuration(def), 4);
            Assert.Equal("locked", SkillForgeEditing.GetChannelMovePolicy(def));
            Assert.Equal("on_release", SkillForgeEditing.GetChannelReleaseMode(def));
            Assert.False(SkillForgeEditing.GetChannelReleaseOnInterrupt(def));
            Assert.Equal("linear", SkillForgeEditing.GetChannelDrainKind(def));
            Assert.Equal(0f, SkillForgeEditing.GetChannelDrainRate(def), 4);
            Assert.Equal(0f, SkillForgeEditing.GetChannelDrainCap(def), 4);

            // Channel 置空（防御路径）回落不另写字面量：move_policy/release_mode 缺省读元数据 Default 单源（G13）
            var nullCh = new SkillDefV3();
            nullCh.Channel = null;
            Assert.Equal(0f, SkillForgeEditing.GetChannelDuration(nullCh), 4);
            Assert.Equal("linear", SkillForgeEditing.GetChannelDrainKind(nullCh));
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("channel.move_policy", out meta));
            Assert.Equal(meta.Default, SkillForgeEditing.GetChannelMovePolicy(nullCh));
            Assert.True(SkillDefFieldMetaTable.TryGet("channel.release_mode", out meta));
            Assert.Equal(meta.Default, SkillForgeEditing.GetChannelReleaseMode(nullCh));
            // 元数据缺省与运行时 Parse 回落语义一致（locked / on_release = 旧行为缺省）
            Assert.Equal("locked", SkillForgeEditing.GetChannelMovePolicy(nullCh));
            Assert.Equal("on_release", SkillForgeEditing.GetChannelReleaseMode(nullCh));
        }

        // ---------------- 二、坏输入拒绝（零基线：拒绝后序列化字节不变） ---------------- 

        [Fact]
        public void ChannelAccessors_BadInput_RejectedWithoutTouchingDef()
        {
            var def = new SkillDefV3();
            string before = SkillDefV3Json.Serialize(def);

            Assert.False(SkillForgeEditing.SetChannelDuration(def, -1f));
            Assert.False(SkillForgeEditing.SetChannelDuration(def, float.NaN));
            Assert.False(SkillForgeEditing.SetChannelDuration(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetChannelDuration(def, float.NegativeInfinity));
            Assert.False(SkillForgeEditing.SetChannelMovePolicy(def, "rooted"));   // 词表外
            Assert.False(SkillForgeEditing.SetChannelMovePolicy(def, null));
            Assert.False(SkillForgeEditing.SetChannelMovePolicy(def, ""));
            Assert.False(SkillForgeEditing.SetChannelMovePolicy(def, "LOCKED"));   // 大小写不认（词表 Ordinal）
            Assert.False(SkillForgeEditing.SetChannelReleaseMode(def, "on_hold")); // 词表外
            Assert.False(SkillForgeEditing.SetChannelReleaseMode(def, ""));
            Assert.False(SkillForgeEditing.SetChannelDrainKind(def, "quadratic")); // 词表外
            Assert.False(SkillForgeEditing.SetChannelDrainKind(def, ""));
            Assert.False(SkillForgeEditing.SetChannelDrainRate(def, -0.1f));
            Assert.False(SkillForgeEditing.SetChannelDrainRate(def, float.NaN));
            Assert.False(SkillForgeEditing.SetChannelDrainRate(def, float.PositiveInfinity));
            Assert.False(SkillForgeEditing.SetChannelDrainCap(def, float.NegativeInfinity));

            Assert.Equal(before, SkillDefV3Json.Serialize(def)); // 零基线：坏输入不碰 def（序列化字节不变）
            Assert.Equal(0f, SkillForgeEditing.GetChannelDuration(def), 4);
            Assert.Equal("locked", SkillForgeEditing.GetChannelMovePolicy(def));
            Assert.Equal("on_release", SkillForgeEditing.GetChannelReleaseMode(def));
            Assert.False(SkillForgeEditing.GetChannelReleaseOnInterrupt(def));
            Assert.Equal("linear", SkillForgeEditing.GetChannelDrainKind(def));
        }

        // ---------------- 三、词表单源（编辑器/运行时解析/lint 三处同源） ---------------- 

        [Fact]
        public void ChannelWordLists_AreMetaTableSingleSource_AndMatchRuntimeParser()
        {
            SkillDefFieldMeta mp;
            Assert.True(SkillDefFieldMetaTable.TryGet("channel.move_policy", out mp));
            Assert.Equal(new[] { "locked", "slow", "free" }, mp.RangeSpec.Allowed);

            SkillDefFieldMeta rm;
            Assert.True(SkillDefFieldMetaTable.TryGet("channel.release_mode", out rm));
            Assert.Equal(new[] { "on_release", "on_complete", "either" }, rm.RangeSpec.Allowed);

            // 每个词表项都必须被运行时解析器认出（不回落缺省档）——编辑面与消费面词表同源锁
            Assert.Equal(SkillChannelMovePolicy.Locked, SkillChannelMatrixRules.ParseMovePolicy("locked", null));
            Assert.Equal(SkillChannelMovePolicy.Slow, SkillChannelMatrixRules.ParseMovePolicy("slow", null));
            Assert.Equal(SkillChannelMovePolicy.Free, SkillChannelMatrixRules.ParseMovePolicy("free", null));
            Assert.Equal(SkillChannelReleaseMode.OnRelease, SkillChannelMatrixRules.ParseReleaseMode("on_release", null));
            Assert.Equal(SkillChannelReleaseMode.OnComplete, SkillChannelMatrixRules.ParseReleaseMode("on_complete", null));
            Assert.Equal(SkillChannelReleaseMode.Either, SkillChannelMatrixRules.ParseReleaseMode("either", null));

            // 访问器 Set 与 lint CheckEnumValue 同源（同一份 RangeSpec.Allowed）
            var def = new SkillDefV3();
            Assert.True(SkillForgeEditing.SetChannelMovePolicy(def, "free"));
            Assert.True(SkillForgeEditing.SetChannelReleaseMode(def, "either"));
            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Field == "channel.move_policy" || i.Field == "channel.release_mode");
        }

        // ---------------- 四、drain 曲线真值锁（编辑器可编 ⇔ 运行时真消费；W2b-8b-1 消 F-1 假背书） ---------------- 

        [Fact]
        public void ChannelDrain_EditorEditable_ImpliesRuntimeConsumed()
        {
            // 接线锁（防 F-1 复发）：面板把 drain 三键画成可编辑 ⇒ 两个宿主必须**真把曲线喂进求值器**。
            // 判据只看求值器调用的实参，不看向导/注释（W2b-8a 就是被「注释说零消费」骗过去的）。
            string prim = StripComments(ReadSource("src", "DdPrimitiveChannel.cs"));
            string swords = StripComments(ReadSource("src", "SkillProjectiles.cs"));
            Assert.Contains("SkillChannelCurveRules.Evaluate(_ctx.Plan.Extras?.Channel?.Drain", prim, StringComparison.Ordinal);
            Assert.Contains("SkillChannelCurveRules.Evaluate(_drainCurveKind, _drainRate, _drainCap", swords, StringComparison.Ordinal);
        }

        // ---------------- 五、分派锁（channel Group 灰占位替换为专用编辑器） ---------------- 

        // ---------------- 六、duration>0 → 时间轴形态 衔接锁（本波核心可达性） ---------------- 

        [Fact]
        public void DurationPositive_CoreChain_IsChanneledTrueAndHintApplies()
        {
            // Core 行为链：duration>0 ⇒ IsChanneled ⇒ 含动作无 seg 时出兜底提示（时间轴形态/完整预览的前提判定）
            var def = new SkillDefV3();
            Assert.False(AnimLoopEditorRules.IsChanneled(def)); // 缺省 0 = 无引导（时间轴不可达，旧缺口）
            Assert.True(SkillForgeEditing.SetChannelDuration(def, 2f));
            Assert.True(AnimLoopEditorRules.IsChanneled(def));
            Assert.True(AnimLoopEditorRules.NeedsSegmentHint(def, "swing_axe0"));
            // 时长回到 0 ⇒ 形态收起（判定与 SkillForgeBudget.ChannelDurationSeconds 同口径）
            Assert.True(SkillForgeEditing.SetChannelDuration(def, 0f));
            Assert.False(AnimLoopEditorRules.IsChanneled(def));
        }

        // ---------------- 源码锁辅助 ---------------- 

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧拷贝不识别 char 字面量，遇到 `'"'` 会错进字符串状态并漏剥后续注释；本文件实际输入（SkillForgePanel）逐字节不变。</summary>
        private static string StripComments(string src)
        {
            return SourceLockKit.StripComments(src);
        }

        private static string ExtractMethodBody(string src, string anchor)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(src, anchor);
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
