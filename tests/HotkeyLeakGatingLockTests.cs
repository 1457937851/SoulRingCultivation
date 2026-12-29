using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 2026-12-16 尘报「魂技工坊打字会开武魂吸魂环」修复的源码锁：
    ///   ① 吸收魂环键 / 放弃归属键补上 suppressGameHotkeys 门（与相邻热键同款）；
    ///   ② 主循环 Update 里**每一个** ShortcutInput 热键消费点都必须过门，或落在显式白名单（面板开关键，有注释理由）；
    ///   ③ 打字判据扩成「控制台/聊天 + 原版命名框 + 本 mod 文本框聚焦」，且 IsTyping() 本体语义不动；
    ///   ④ 本 mod 文本框探针必须同时覆盖 TMP_InputField 与 legacy InputField；
    ///   ⑤ 原版输入已被 PatchCombatTakeInput 在模态打开时挡住（本轮不扩原版输入链）。
    /// </summary>
    public sealed class HotkeyLeakGatingLockTests
    {
        // ---------- ① 吸收 / 放弃两键补门 ----------

        [Fact]
        public void AbsorbKey_IsGuardedBySuppressGameHotkeys_AndStillCallsAbsorbHandler()
        {
            string update = StripComments(ExtractUpdateBody());
            string line = LineContaining(update, "ShortcutInput.IsDown(CfgAbsorbKey", "吸收魂环键消费点");
            Assert.Contains("!suppressGameHotkeys &&", line);
            Assert.Contains("HandleAbsorbKeyPress(player, soul);", update);
        }

        [Fact]
        public void AbandonLootKey_IsGuardedBySuppressGameHotkeys()
        {
            string update = StripComments(ExtractUpdateBody());
            string line = LineContaining(update, "ShortcutInput.IsDown(CfgAbandonLootKey", "放弃归属键消费点");
            Assert.Contains("!suppressGameHotkeys &&", line);
        }

        // ---------- ② 全量枚举：Update 内每个 ShortcutInput 消费点都过门或明确豁免 ----------

        [Fact]
        public void EveryShortcutInputConsumptionInUpdate_IsGuardedOrExplicitlyExempt()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            string updateRaw = ExtractUpdateBody();
            string update = StripComments(updateRaw);

            // 白名单：面板自身的开关键（既有设计：面板自身是模态窗，开关键需要在自身模态打开时仍能关闭）。
            // 它们靠 typing 门（打字时不吃键）防误触，不靠 suppressGameHotkeys。
            var exemptMarkers = new[]
            {
                "ShortcutInput.IsDown(CfgAnimBrowserKey, typing)",
                "ShortcutInput.IsDown(CfgTunePanelKey, typing)",
                "ShortcutInput.IsDown(CfgSoundBrowserKey, typing)",
            };

            // 越白名单的豁免必须有注释理由留在源码里
            Assert.Contains("面板自身是模态窗", plugin);

            var guardedFlags = ComputeBlockGuards(update);
            var lines = update.Split('\n');
            int shortcutCalls = 0;
            int exemptCalls = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.IndexOf("ShortcutInput.IsDown(", StringComparison.Ordinal) < 0
                    && line.IndexOf("ShortcutInput.IsDownCoexist(", StringComparison.Ordinal) < 0) continue;
                shortcutCalls++;

                bool sameLineGuard = line.Contains("!suppressGameHotkeys");
                bool blockGuard = i < guardedFlags.Count && guardedFlags[i];
                if (sameLineGuard || blockGuard) continue;

                bool exempt = false;
                foreach (string marker in exemptMarkers)
                {
                    if (line.Contains(marker)) { exempt = true; break; }
                }
                Assert.True(exempt, "发现未过 suppressGameHotkeys 门、也不在白名单的热键消费点：" + line.Trim());
                if (exempt) exemptCalls++;
            }

            // 实际有呼叫点被枚举到（防锚点漂移导致空断言）
            Assert.True(shortcutCalls >= 9, "Update 内 ShortcutInput 消费点少于预期（锚点漂移？）：" + shortcutCalls);
            Assert.Equal(3, exemptCalls);

            // 食物 / 箭矢快捷栏（内部循环调 ShortcutInput）也必须过门
            Assert.Contains("if (!suppressGameHotkeys) FoodQuickbarRuntime.Tick(player, typing);", update);
            Assert.Contains("if (!suppressGameHotkeys) FoodQuickbarRuntime.TickArrow(player, typing);", update);

            // 飞行键（IsDownCoexist）必须同行带门
            Assert.Contains("if (!suppressGameHotkeys && ShortcutInput.IsDownCoexist(CfgFlightKey, typing))", update);

            // 真身长按取消走 suppressGameHotkeys 入参
            Assert.Contains("TrueBodyHoldCancel.Tick(player, soul, suppressGameHotkeys);", update);

            // 魂技槽循环必须在 `if (!suppressGameHotkeys && CfgSkillSlotKeys != null)` 块内
            Assert.Contains("if (!suppressGameHotkeys && CfgSkillSlotKeys != null)", update);
        }

        // ---------- ③ 打字判据扩展（含 mod 文本框 + 原版命名框） ----------

        [Fact]
        public void TypingPredicate_CoversModTextFieldsAndVanillaTextInputs()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains(
                "bool typing = HotkeyGatingRules.IsTextInputActive(IsTyping(), VanillaTextInputVisible(), ModTextInputFocusProbe.AnyFocused());",
                plugin);

            // 原版探针只收「命名输入」两类，不得把背包/商店/菜单顺手算进来（背包开着不是打字）
            string vanillaProbe = SourceLockKit.ExtractMethodBody(plugin, "private static bool VanillaTextInputVisible()");
            Assert.Contains("TextInput.IsVisible()", vanillaProbe);
            Assert.Contains("Minimap.InTextInput()", vanillaProbe);
            Assert.DoesNotContain("InventoryGui", vanillaProbe);
            Assert.DoesNotContain("StoreGui", vanillaProbe);
            Assert.DoesNotContain("Menu.IsVisible", vanillaProbe);

            // IsTyping() 本体语义不动（仍只判 Console/Chat）：避免误伤 CursorFreedom / AwakenPanel 等其它消费点
            string isTyping = SourceLockKit.ExtractMethodBody(plugin, "public static bool IsTyping()");
            Assert.Contains("Console.IsVisible()", isTyping);
            Assert.Contains("Chat.instance", isTyping);
            Assert.DoesNotContain("InputField", isTyping);

            // suppressGameHotkeys 继续由 HotkeyGatingRules.SuppressGameHotkeys 单源合成（typing 已含文本框焦点）
            Assert.Contains("bool suppressGameHotkeys = HotkeyGatingRules.SuppressGameHotkeys(typing, UiModalStack.IsAnyOpen);", plugin);
        }

        [Fact]
        public void ModTextInputProbe_CoversTmpAndLegacyInputFields_ViaEventSystem()
        {
            string probe = ReadSource("src", "TextInputFocusProbe.cs");
            Assert.Contains("EventSystem.current", probe);
            Assert.Contains("currentSelectedGameObject", probe);
            Assert.Contains("GetComponent<TMP_InputField>()", probe);
            Assert.Contains("tmp.isFocused", probe);
            Assert.Contains("GetComponent<InputField>()", probe);
            Assert.Contains("legacy.isFocused", probe);
            Assert.Contains("public static bool AnyFocused()", probe);
            // 探针不得新增 catch（Gate b 棘轮）；空场景安全靠 null 判断（先剔注释再查，注释里会提到 catch）
            Assert.DoesNotContain("catch", SourceLockKit.StripComments(probe));
        }

        [Fact]
        public void CoreHotkeyGatingRules_ExposesThreeSourceTypingPredicate()
        {
            string core = ReadSource("src", "Core", "HotkeyGatingRules.cs");
            Assert.Contains("public static bool IsTextInputActive(bool consoleOrChatFocused, bool vanillaTextInputVisible, bool modTextInputFocused)", core);
            Assert.Contains("return consoleOrChatFocused || vanillaTextInputVisible || modTextInputFocused;", core);
            Assert.Contains("return isTyping || anyModalOpen;", core);
        }

        // ---------- ⑤ 原版输入已被 PatchCombatTakeInput 在模态打开时挡住 ----------

        [Fact]
        public void TakeInputPatch_BlocksVanillaInputWhileModalOpen()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string prefix = SourceLockKit.ExtractMethodBody(
                combat,
                "static bool Prefix(Player __instance, ref bool __result)");
            int modalGate = prefix.IndexOf("if (UiModalStack.IsAnyOpen)", StringComparison.Ordinal);
            Assert.True(modalGate >= 0, "PatchCombatTakeInput 缺少 UiModalStack.IsAnyOpen 门");
            Assert.Contains("__result = false;", prefix.Substring(modalGate, 120));
        }

        // ---------- 工具 ----------

        private string ExtractUpdateBody()
        {
            string plugin = ReadSource("src", "DouluoDalu.cs");
            return SourceLockKit.ExtractMethodBody(plugin, "void Update()");
        }

        /// <summary>逐行计算「该行是否处在某个 `if (!suppressGameHotkeys...)` 块内部」（扫描剥注释后的代码）。</summary>
        private static List<bool> ComputeBlockGuards(string code)
        {
            string[] lines = code.Split('\n');
            var result = new List<bool>(lines.Length);
            var stack = new Stack<bool>();
            bool pendingGuardHeader = false;
            const string header = "if (!suppressGameHotkeys";
            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li];
                bool guardedInLine = stack.Count > 0 && stack.Peek();
                int scanFrom = 0;
                while (true)
                {
                    int nextGuard = line.IndexOf(header, scanFrom, StringComparison.Ordinal);
                    // 逐字符处理花括号与分号（顺序很重要：先看本行剩下部分里有没有 guard 头）
                    int upto = nextGuard >= 0 ? nextGuard : line.Length;
                    for (int i = scanFrom; i < upto; i++)
                    {
                        char c = line[i];
                        if (c == '{')
                        {
                            bool inherit = stack.Count > 0 && stack.Peek();
                            bool guarded = pendingGuardHeader || inherit;
                            stack.Push(guarded);
                            pendingGuardHeader = false;
                            if (guarded) guardedInLine = true;
                        }
                        else if (c == '}')
                        {
                            if (stack.Count > 0) stack.Pop();
                            guardedInLine = stack.Count > 0 && stack.Peek();
                        }
                        else if (c == ';')
                        {
                            // 单行 if 语句到这里结束：未接花括号的 guard 头不得泄漏给下一行
                            pendingGuardHeader = false;
                        }
                    }
                    if (nextGuard < 0) break;
                    pendingGuardHeader = true;
                    scanFrom = nextGuard + header.Length;
                }
                result.Add(guardedInLine);
            }
            return result;
        }

        private static string LineContaining(string text, string needle, string what)
        {
            string[] lines = text.Split('\n');
            string found = null;
            int count = 0;
            foreach (string line in lines)
            {
                if (line.IndexOf(needle, StringComparison.Ordinal) >= 0) { found = line; count++; }
            }
            Assert.True(count > 0, "找不到热键消费点（" + what + "）：" + needle);
            return found;
        }

        private static string StripComments(string source)
        {
            return SourceLockKit.StripComments(source);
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
