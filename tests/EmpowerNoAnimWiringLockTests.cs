using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「赋能施放不播动作」源码锁（2026-12-07 尘拍板）。
    ///
    /// 背景（bug）：赋能（<c>delivery=empower</c>）的施放语义是「上窗口，玩家自己普攻发射」，施放本身一击都不该产出。
    /// 但 <c>SkillPrimitiveRunner.PlayPresentation</c> 会照播表现表的攻击动作（`bow_fire` / `swing_hammer` …），
    /// 而 Valheim 的动画事件会在攻击帧触发**真实攻击** ⇒ 按技能键自动射箭。弹射箭
    /// `bow_fire;delay:0.2;bow_fire` 播两次 = 射两箭，治疗箭单次 = 一箭。
    ///
    /// 修法：在动画段之前取 <c>empowerNoAnim</c> 判据，只把「动画段」（spec 解析 + dash_move / spec.HasAny /
    /// SkillChoreography.Play 三个分支）关进 <c>if (!empowerNoAnim)</c>；声音与 VFX 留在门外（那是施法反馈，
    /// 不含动画事件，吞掉会让施放彻底静默）。
    ///
    /// 锁什么（每条都真读源码，不做「常量存在」式假绿）：
    ///  1. 判据形状：`bool empowerNoAnim = ctx.Plan.Delivery.Kind == SkillDelivery.Empower;` 全方法唯一，且指向枚举而非字符串；
    ///  2. 三个动画分支**全部**在门内（调用点数在门内数相等 ⇒ 门外不存在第二个播放入口）；
    ///  3. `SkillSounds.Play` 与 `SoulSkillFx.SpawnPresentationVfx` **在门外**（位置在门块之后、且各只出现一次）；
    ///  4. 门内零 `return`（防「把 return 放太早」顺手吞掉声音/VFX）；
    ///  5. 门内零 `catch`（Gate b 双棘轮：新增静默吞异常口径会破白名单）。
    ///
    /// 天花板声明：源码锁只能钉形状，钉不住运行时真实观感——端内回归（射箭数 0）另算。
    /// </summary>
    public sealed class EmpowerNoAnimWiringLockTests
    {
        private const string RunnerFile = "src/SkillPrimitiveRunner.cs";
        private const string Signature = "internal static void PlayPresentation(SkillExecutionContext ctx)";
        private const string GateAnchor = "if (!empowerNoAnim)";

        // ============================================================================================
        // 1. 判据形状锁
        // ============================================================================================

        [Fact]
        public void Gate_DeclaredOnce_OnDeliveryKindEmpower()
        {
            string code = MethodBodyCode();

            // 判据指向投送形态枚举，而不是「技能名/特殊 handler/表现文本」之类的旁路条件
            Assert.Matches(new Regex(@"bool\s+empowerNoAnim\s*=\s*ctx\.Plan\.Delivery\.Kind\s*==\s*SkillDelivery\.Empower\s*;"),
                code);
            Assert.True(CountOf(code, @"SkillDelivery\.Empower") == 1, "判据必须指向 SkillDelivery.Empower 且只出现一次");

            // 唯一声明 + 唯一消费点（`empowerNoAnim` 全方法只出现两次：声明 1 + 门条件 1）——
            // 出现第三次即「有人在中途改判/二次使用」，语义就不再是「一处判据」。
            Assert.True(CountOf(code, @"empowerNoAnim") == 2, "empowerNoAnim 只该出现两次（声明 + 门条件）");

            // 除声明外不得再赋值（`empowerNoAnim = true/false;` 会让门变成摆设）
            Assert.True(CountOf(code, @"empowerNoAnim\s*=[^=]") == 1, "empowerNoAnim 除声明外不得再赋值");

            // 门的形态：`if (!empowerNoAnim)` 恰好一处（不是 `if (empowerNoAnim)` 反相、也不是拼进别的大条件）
            Assert.True(CountOf(code, @"if\s*\(\s*!empowerNoAnim\s*\)") == 1, "门必须恰好一处且为 !empowerNoAnim 形态");
        }

        // ============================================================================================
        // 2. 三个动画分支全部在门内（empower 路径下 PlayTriggers / Play / GetAction 不可达）
        // ============================================================================================

        [Fact]
        public void AllThreeAnimBranches_AreInsideGate()
        {
            string code = MethodBodyCode();
            string gate = GateBlock();

            // 三个分支头（dash_move / 表现行 spec / 按 skill 兜底）整棵 if-else 链都在门内
            Assert.Contains("if (ctx.Plan.Delivery.Kind == SkillDelivery.DashMove)", gate);
            Assert.Contains("else if (spec != null && spec.HasAny)", gate);
            Assert.Contains("else if (ctx.Skill != null)", gate);

            // spec 解析（Parse / 按名兜底 GetAction）也在门内：它唯一的消费者就是上面三个分支
            Assert.Contains("DdActionSpec spec = null;", gate);
            Assert.Contains("SkillActionParser.Parse(animSpec)", gate);
            Assert.Contains("SkillCustomActions.GetAction(ctx.Plan.WuhunId, ctx.Plan.NameBase)", gate);

            // 调用点总数 == 门内数（门外零入口）：这一条把「有人在门后补一条播放入口」直接判红
            AssertSameCountOutsideGate(code, gate, "SkillChoreography.PlayTriggers(", 3);
            AssertSameCountOutsideGate(code, gate, "SkillChoreography.Play(", 1);
            AssertSameCountOutsideGate(code, gate, "SkillActionParser.Parse(", 1);
            AssertSameCountOutsideGate(code, gate, "SkillCustomActions.GetAction(", 1);
            AssertSameCountOutsideGate(code, gate, "DdActionSpec spec = null;", 1);

            // dash_move 的兜底 dodge 播放也在门内（empower 施放不该摆闪避姿势）
            Assert.Contains("SkillChoreography.PlayTriggers(ctx.Caster, \"dodge\", null, 0f, 0f, 0f);", gate);
        }

        // ============================================================================================
        // 3. 声音与 VFX 留在门外（防「顺手把整个表现层都跳过」）
        // ============================================================================================

        [Fact]
        public void SoundAndVfx_StayOutsideGate_AndStillRun()
        {
            string code = MethodBodyCode();
            int gateEnd = GateEnd(code);

            int sound = IndexOfOnce(code, "SkillSounds.Play(ctx.Soul, ctx.Caster, sid, ctx.Plan.WuhunId, baseName");
            int vfx = IndexOfOnce(code, "SoulSkillFx.SpawnPresentationVfx(ctx)");

            // 位置判据：两条都在门块闭合之后（右开区间），即 empower 路径照旧执行
            Assert.True(sound > gateEnd, "SkillSounds.Play 落在 empowerNoAnim 门内 ⇒ empower 施放会静默无声");
            Assert.True(vfx > gateEnd, "SoulSkillFx.SpawnPresentationVfx 落在 empowerNoAnim 门内 ⇒ empower 施放会无视觉反馈");

            // 次序照旧：先声后 VFX（与改前一致，避免表现顺序漂移）
            Assert.True(sound < vfx, "声音必须先于 VFX（与改前次序一致）");
        }

        // ============================================================================================
        // 4. 门内零 return / 零 catch（早退与静默吞异常都不许）
        // ============================================================================================

        [Fact]
        public void GateBlock_HasNoEarlyReturnAndNoCatch()
        {
            string code = MethodBodyCode();
            string gate = GateBlock();

            // 早退 = 直接跳过门后的声音/VFX（本单最怕的就是「return 放太早」）。
            // 门内判 + 全方法判双层：前者防「在门里早退」，后者防「在门外补一句 `if (empowerNoAnim) return;`」
            // ——本方法是无返回值的表现层单出口，任何 `return` 都是「表现被截断」的信号。
            Assert.DoesNotContain("return", gate);
            Assert.DoesNotContain("return", code);

            // 反相守卫也不许（`if (empowerNoAnim) { … } else { 动画 + 声 + VFX }` 会把声/VFX 卷进 empower 分支）
            Assert.DoesNotContain("if (empowerNoAnim)", code);

            // Gate b 白名单外零 catch（新文件/新口径零容忍）
            Assert.DoesNotContain("catch", gate);
        }

        // ============================================================================================
        // 助手
        // ============================================================================================

        /// <summary>`PlayPresentation` 方法体原文（含首尾花括号，注释未剥）。</summary>
        private static string MethodBodyRaw()
        {
            return SourceLockKit.ExtractMethodBody(ReadSource(RunnerFile), Signature);
        }

        /// <summary>
        /// `PlayPresentation` 方法体的可执行代码（注释已剔除，字符串/char 字面量**保留原文**——
        /// 本锁要断言 `"dodge"` 这类字面量必须在门内，扔字面量会自毁靶面）。
        /// </summary>
        private static string MethodBodyCode()
        {
            return SourceLockKit.StripComments(MethodBodyRaw());
        }

        /// <summary>
        /// 门块（含首尾花括号）：锚点为 <c>if (!empowerNoAnim)</c>。
        /// 先断言锚点唯一（多门 = 判据分叉），再按花括号配平切块（避免裸计数被字面量/注释里的花括号骗到）。
        /// </summary>
        private static string GateBlock()
        {
            string code = MethodBodyCode();
            Assert.True(CountOf(code, @"if\s*\(\s*!empowerNoAnim\s*\)") == 1, "门必须恰好一处且为 !empowerNoAnim 形态");
            string gate = SourceLockKit.ExtractBracedBlockAfter(code, GateAnchor, "empowerNoAnim 门");
            Assert.False(string.IsNullOrEmpty(gate), "empowerNoAnim 门块为空（分支被删或花括号错配）");
            return gate;
        }

        /// <summary>门块的闭合花括号下标（供「门内 / 门外」位置判据用）。</summary>
        private static int GateEnd(string code)
        {
            int anchor = code.IndexOf(GateAnchor, StringComparison.Ordinal);
            Assert.True(anchor >= 0, "找不到 empowerNoAnim 门锚点");
            int open = SourceLockKit.IndexOfCodeBrace(code, anchor);
            Assert.True(open > anchor, "empowerNoAnim 门后缺少花括号");
            int end = SourceLockKit.FindMatchingBrace(code, open);
            Assert.True(end > open, "empowerNoAnim 门花括号不闭合");
            return end;
        }

        /// <summary>正则计数（统一走一处，便于复算）：<paramref name="pattern"/> 在靶面里的匹配次数。</summary>
        private static int CountOf(string haystack, string pattern)
        {
            return Regex.Matches(haystack, pattern).Count;
        }

        /// <summary>针串必须恰好出现一次（0 次 = 被删；≥2 次 = 出现第二份实现）。返回其下标。</summary>
        private static int IndexOfOnce(string code, string needle)
        {
            int count = CountOf(code, Regex.Escape(needle));
            Assert.True(count == 1, "期望恰好 1 处：" + needle + "，实际 " + count + " 处");
            return code.IndexOf(needle, StringComparison.Ordinal);
        }

        /// <summary>
        /// 关键调用点「全在门内」判据：方法体内出现 <paramref name="expected"/> 次，且门块内也出现同样多次。
        /// 相等 ⇒ 门外零调用。`expected` 显式给定，防「两处都变 0」式假绿。
        /// </summary>
        private static void AssertSameCountOutsideGate(string code, string gate, string needle, int expected)
        {
            int inBody = CountOf(code, Regex.Escape(needle));
            int inGate = CountOf(gate, Regex.Escape(needle));

            Assert.True(inBody == expected, "方法体内 " + needle + " 出现 " + inBody + " 次，期望 " + expected + " 次");
            Assert.True(inGate == inBody,
                needle + " 有 " + (inBody - inGate) + " 处在 empowerNoAnim 门外 ⇒ empower 施放仍会播动作");
        }

        private static string ReadSource(string relativePath)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), relativePath)).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
