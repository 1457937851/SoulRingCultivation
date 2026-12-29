using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8 真身飞行波片 2：键位共存规则（简报 §任务 1，补齐片 1 测试第 8 项）。
    ///
    /// 两半：
    /// ① <see cref="ShortcutModifierRules"/>（Core 纯函数）—— 裸修饰键排除的真值表；
    /// ② 宿主 <c>src/ShortcutInput.cs</c> 的源码锁 —— xUnit 工程只引用 Core（UnityEngine 进不来），
    ///    所以「IsDownCoexist 到底走不走排除」只能靠切片源码锁钉住。切片 + 剥注释后再匹配，
    ///    避免注释里出现方法名就假绿（仓库铁律：源码锁先剔注释再匹配）。
    ///
    /// 为什么这条分界线要认真锁：IsDown / IsHeld / IsComboHeld 被 U 键、H 键、魂技九槽、食物三键、
    /// 箭矢三键、放弃归属等十几个消费点共用，它们的裸修饰键排除是防串键的必要保护；
    /// 飞行键是**唯一**需要跳过排除的消费点（飞行中必须按住 Shift 冲刺）。
    /// </summary>
    public sealed class ShortcutModifierRulesTests
    {
        // ---------- ① Core 纯函数真值表 ----------

        [Fact]
        public void BareModifierBlocks_FourCombinationTruthTable()
        {
            // 简报 §任务 1 四组合，逐项钉死
            Assert.False(ShortcutModifierRules.BareModifierBlocks(0, false));
            Assert.True(ShortcutModifierRules.BareModifierBlocks(0, true));
            Assert.False(ShortcutModifierRules.BareModifierBlocks(1, false));
            Assert.False(ShortcutModifierRules.BareModifierBlocks(1, true));
        }

        [Fact]
        public void BareModifierBlocks_DeclaredModifierMeansNoBlock_IsTheReasonCoexistWorks()
        {
            // 补充回归锁（简报明文要求）：声明了修饰键时裸修饰键不阻挡。
            // 这正是 coexist 读法能工作的根据 —— Shift 是玩家自己的冲刺键，不是抢键者。
            Assert.False(ShortcutModifierRules.BareModifierBlocks(1, true));
            Assert.False(ShortcutModifierRules.BareModifierBlocks(2, true));
            Assert.False(ShortcutModifierRules.BareModifierBlocks(3, true));
        }

        [Fact]
        public void HasDeclaredModifiers_Boundaries()
        {
            Assert.False(ShortcutModifierRules.HasDeclaredModifiers(0));
            Assert.True(ShortcutModifierRules.HasDeclaredModifiers(1));
            Assert.True(ShortcutModifierRules.HasDeclaredModifiers(2));
            Assert.True(ShortcutModifierRules.HasDeclaredModifiers(9));
        }

        [Fact]
        public void NegativeCounts_AreTreatedAsNoDeclaration_ByBothPredicates()
        {
            // 负数口径（本单自定并注释）：KeyboardShortcut.Modifiers 的枚举不可能给出负数，
            // 这里把非法输入钉成「与 0 同语义」——两个谓词口径一致，不会各说各话：
            //   HasDeclaredModifiers(-1) = false（没声明）
            //   BareModifierBlocks(-1, true) = true（既然算「没声明」，手上按着裸修饰键就该挡）
            Assert.False(ShortcutModifierRules.HasDeclaredModifiers(-1));
            Assert.True(ShortcutModifierRules.BareModifierBlocks(-1, true));
            Assert.False(ShortcutModifierRules.BareModifierBlocks(-1, false));
        }

        [Fact]
        public void BothPredicates_AgreeOnNonPositiveCounts()
        {
            // 互斥性：同一个计数下「有声明」与「裸修饰键该挡」不能同时为真（否则语义自相矛盾）
            for (int declared = -2; declared <= 4; declared++)
            {
                Assert.False(
                    ShortcutModifierRules.HasDeclaredModifiers(declared)
                    && ShortcutModifierRules.BareModifierBlocks(declared, true),
                    "declared=" + declared + " 时两个谓词同时为真 —— 语义矛盾");
            }
        }

        // ---------- ② 宿主源码锁 ----------

        /// <summary>
        /// coexist 读法必须只跳「裸修饰键排除」这一条：isTyping / IsBound / 声明修饰键 / GetKeyDown 四道全在，
        /// 且**不得**调用 ModifiersSatisfied 或 BareModifierBlocks（变异自证：改回调用 ModifiersSatisfied 必红）。
        /// </summary>
        [Fact]
        public void SourceLock_IsDownCoexistSkipsOnlyBareModifierExclusion()
        {
            string shortcut = ReadSource("src", "ShortcutInput.cs");

            string coexist = StripComments(MethodSlice(
                shortcut,
                "public static bool IsDownCoexist(KeyboardShortcut sc, bool isTyping)",
                "public static bool IsHeld("));

            // 四道门禁逐条在（顺序也钉住：先 isTyping，再 IsBound，再声明修饰键，最后 GetKeyDown）
            int typing = coexist.IndexOf("if (isTyping) return false;", StringComparison.Ordinal);
            int bound = coexist.IndexOf("if (!IsBound(sc)) return false;", StringComparison.Ordinal);
            int declared = coexist.IndexOf("if (!DeclaredModifiersHeld(sc, out _)) return false;", StringComparison.Ordinal);
            int keyDown = coexist.IndexOf("return Input.GetKeyDown(sc.MainKey);", StringComparison.Ordinal);
            Assert.True(typing > 0, "coexist 读法必须保留 isTyping 门禁");
            Assert.True(bound > typing, "IsBound 门禁必须在 isTyping 之后");
            Assert.True(declared > bound, "声明的修饰键校验必须在 IsBound 之后");
            Assert.True(keyDown > declared, "GetKeyDown 必须是最后一步");

            // 反向：绝不能退回 IsDown 语义（调用 ModifiersSatisfied），也不能自己再算一遍排除
            Assert.DoesNotContain("ModifiersSatisfied", coexist);
            Assert.DoesNotContain("BareModifierBlocks", coexist);
            Assert.DoesNotContain("AnyBareModifierHeld", coexist);
        }

        /// <summary>
        /// 反面对照：既有 IsDown / IsHeld 仍然走 ModifiersSatisfied，也就是说排除逻辑本身没被搬走或删掉
        /// （否则「跳过排除」就没有可跳的对象，功能会静默退化）。
        /// </summary>
        [Fact]
        public void SourceLock_LegacyIsDownAndIsHeldStillUseModifiersSatisfied()
        {
            string shortcut = ReadSource("src", "ShortcutInput.cs");

            string isDown = StripComments(MethodSlice(
                shortcut,
                "public static bool IsDown(KeyboardShortcut sc, bool isTyping)",
                "public static bool IsDownCoexist(ConfigEntry<KeyboardShortcut> entry"));
            Assert.Contains("if (!ModifiersSatisfied(sc)) return false;", isDown);
            Assert.Contains("return Input.GetKeyDown(sc.MainKey);", isDown);

            string isHeld = StripComments(MethodSlice(
                shortcut,
                "public static bool IsHeld(KeyboardShortcut sc, bool isTyping)",
                "public static bool IsComboHeld("));
            Assert.Contains("if (!ModifiersSatisfied(sc)) return false;", isHeld);
            Assert.Contains("return Input.GetKey(sc.MainKey);", isHeld);

            // ModifiersSatisfied 本体：判定已下沉纯函数（这是「可单测」的前提），且仍然做完整排除
            string modifiers = StripComments(MethodSlice(
                shortcut,
                "private static bool ModifiersSatisfied(KeyboardShortcut sc)",
                "private static bool DeclaredModifiersHeld("));
            Assert.Contains("ShortcutModifierRules.HasDeclaredModifiers(declared)", modifiers);
            Assert.Contains("ShortcutModifierRules.BareModifierBlocks(declared, AnyBareModifierHeld())", modifiers);
            Assert.Contains("return !ShortcutModifierRules.BareModifierBlocks", modifiers);

            // ModifiersSatisfied 的调用点恰好两个（IsDown + IsHeld）：多一个就意味着有新消费点继承了排除
            // （IsComboHeld 走 ChannelInputRules，不在此列）
            int callSites = Regex.Matches(StripComments(shortcut), @"if \(!ModifiersSatisfied\(sc\)\) return false;").Count;
            Assert.Equal(2, callSites);
        }

        /// <summary>
        /// 飞行键接线链（field → BindLocal → Update 消费）四段源码锁：
        /// 消费点必须过 suppressGameHotkeys 门禁、必须用 coexist 读法、必须边沿触发语义、必须调 Toggle。
        /// </summary>
        [Fact]
        public void SourceLock_FlightKeyChainIsWiredWithCoexistRead()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");

            // ① 字段声明
            Assert.Contains("public static ConfigEntry<KeyboardShortcut> CfgFlightKey;", plugin);
            // ② 绑定（节名/键名必须是字面量，两把映射表源码锁依赖它）
            Assert.Contains("CfgFlightKey = BindLocal(\"按键\", \"飞行键\"", plugin);
            // 默认值 Y（唯一空闲字母键）与「避开原版 F/G/V/C/X 与我方 Z」的依据写在注释里，锁住 KeyCode.Y
            Assert.Contains("new KeyboardShortcut(KeyCode.Y)", plugin);

            // ③ 消费点：门禁 + coexist 读法 + Toggle 在同一分支里
            int consume = plugin.IndexOf("ShortcutInput.IsDownCoexist(CfgFlightKey, typing)", StringComparison.Ordinal);
            Assert.True(consume > 0, "Update 里找不到飞行键消费点");
            int lineStart = plugin.LastIndexOf('\n', consume) + 1;
            int lineEnd = plugin.IndexOf('\n', consume);
            string consumeLine = plugin.Substring(lineStart, lineEnd - lineStart);
            Assert.Contains("if (!suppressGameHotkeys &&", consumeLine);

            int toggle = plugin.IndexOf("TrueBodyFlight.Toggle(player);", consume, StringComparison.Ordinal);
            Assert.True(toggle > consume, "飞行键分支里必须调用 TrueBodyFlight.Toggle(player)");
            Assert.True(toggle - consume < 300, "Toggle 必须紧跟飞行键判定（不许被别的逻辑隔开）");

            // ④ 反向：飞行键不得走 IsDown（否则按住 Shift 冲刺时读不到，降落会失效）
            Assert.DoesNotContain("IsDown(CfgFlightKey", plugin);

            // ⑤ U 键（既有消费点）行为不变：仍用 IsDown，不跟着换 coexist
            Assert.Contains("ShortcutInput.IsDown(CfgSoulActivateKey, typing)", plugin);
        }

        // ---------- 辅助 ----------

        private static string MethodSlice(string source, string fromMarker, string toMarker)
        {
            int start = source.IndexOf(fromMarker, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到方法起点：" + fromMarker);
            int end = source.IndexOf(toMarker, start + fromMarker.Length, StringComparison.Ordinal);
            Assert.True(end > start, "找不到方法终点：" + toMarker);
            return source.Substring(start, end - start);
        }

        // 源码锁先剔注释再匹配（仓库铁律）：注释里提到方法名不算调用。
        // 这里的方法体不含字符串字面量里的 "//"，所以按行尾注释直接剥即可。
        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）。旧实现是正则 `//[^\n]*`（不认字符串、不剥块注释）；探针核对本文件实际输入 src 语料逐字节相同，委托后字符串内 // 不再被误剥。</summary>
        private static string StripComments(string source)
        {
            return SourceLockKit.StripComments(source);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            // 仓库 src 文件是 CRLF，File.ReadAllText 不归一化换行，含换行的断言必须先归一化
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
