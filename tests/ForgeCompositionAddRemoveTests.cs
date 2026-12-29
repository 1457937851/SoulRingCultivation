using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊伤害拆散（composition）增删段批（2026-12-18 尘需求）
    //   尘原话：「不能是输入框，玩家怎么知道输入什么是对应属性，应该是一个下拉选择属性、一个输入百分比数值」
    //   → 每段保持「类型下拉 + 百分比输入框」，另加「＋ 加一段 / － 删一段」按钮（不再是固定 4 行空槽）。
    //
    //   本类覆盖：
    //     S1 显示行数/增删段纯函数（Core：ForgePanelLayerNav.Composition* / TryAdd|TryRemoveLast）
    //     S2 面板会话记忆（Core：ForgeCompositionRowMemory）
    //     S3 面板源码锁（按钮字样 / 类型仍是下拉 + 百分比仍是输入框 / 空白行两半交互 / 清理点）
    // 本类只读 Core 静态表与面板源码，不消费进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public class ForgeCompositionAddRemoveTests
    {
        // ---------------- S1 显示行数与增删段纯函数 ----------------

        [Fact]
        public void S1_MaxSegments_Unchanged()
        {
            Assert.Equal(4, ForgePanelLayerNav.CompositionMaxSegments);
            Assert.Equal(1, ForgePanelLayerNav.CompositionMinSegments);
        }

        [Fact]
        public void S1_UsedSegmentCount_CountsNonEmptyParts()
        {
            Assert.Equal(0, ForgePanelLayerNav.CompositionUsedSegmentCount(""));
            Assert.Equal(0, ForgePanelLayerNav.CompositionUsedSegmentCount(null));
            Assert.Equal(1, ForgePanelLayerNav.CompositionUsedSegmentCount("slash@1"));
            Assert.Equal(2, ForgePanelLayerNav.CompositionUsedSegmentCount("fire@0.5+slash@0.5"));
            Assert.Equal(3, ForgePanelLayerNav.CompositionUsedSegmentCount("fire@0.5+slash@0.3+lightning@0.2"));
        }

        [Fact]
        public void S1_DisplayRowCount_AtLeastOne_AtMostFour_PrefersLarger()
        {
            // 没记忆（0）⇒ 按已用段数，至少 1 行
            Assert.Equal(1, ForgePanelLayerNav.CompositionDisplayRowCount("slash@1", 0));
            Assert.Equal(1, ForgePanelLayerNav.CompositionDisplayRowCount("", 0));
            Assert.Equal(2, ForgePanelLayerNav.CompositionDisplayRowCount("fire@0.5+slash@0.5", 0));
            // 玩家点出来的空行（期望行数更大）⇒ 多显示
            Assert.Equal(3, ForgePanelLayerNav.CompositionDisplayRowCount("slash@1", 3));
            // 已用段数更大 ⇒ 取已用段数（不会被记忆吃掉已有段）
            Assert.Equal(4, ForgePanelLayerNav.CompositionDisplayRowCount("a@0.25+b@0.25+c@0.25+d@0.25", 1));
            // 越界夹紧 1~4
            Assert.Equal(4, ForgePanelLayerNav.CompositionDisplayRowCount("slash@1", 99));
            Assert.Equal(1, ForgePanelLayerNav.CompositionDisplayRowCount("slash@1", -3));
        }

        [Fact]
        public void S1_CanAddAndRemove_Boundaries()
        {
            Assert.False(ForgePanelLayerNav.CanRemoveCompositionSegment(1));
            Assert.True(ForgePanelLayerNav.CanRemoveCompositionSegment(2));
            Assert.True(ForgePanelLayerNav.CanAddCompositionSegment(1));
            Assert.True(ForgePanelLayerNav.CanAddCompositionSegment(3));
            Assert.False(ForgePanelLayerNav.CanAddCompositionSegment(4));
        }

        [Fact]
        public void S1_TryAdd_IncrementsUntilFourThenRefuses()
        {
            int next;
            Assert.True(ForgePanelLayerNav.TryAddCompositionSegment(1, out next));
            Assert.Equal(2, next);
            Assert.True(ForgePanelLayerNav.TryAddCompositionSegment(3, out next));
            Assert.Equal(4, next);
            Assert.False(ForgePanelLayerNav.TryAddCompositionSegment(4, out next));
            Assert.Equal(4, next); // 拒绝时行数原样不动（置灰兜底）
        }

        [Fact]
        public void S1_RemoveLast_BlankRow_LeavesRawUnchanged()
        {
            // 第 2 行只是空行（raw 里只有 1 段）⇒ 直接收掉这一行，raw 一字不动
            string newRaw;
            int newRows;
            Assert.True(ForgePanelLayerNav.TryRemoveLastCompositionSegment("slash@1", 2, out newRaw, out newRows));
            Assert.Equal("slash@1", newRaw);
            Assert.Equal(1, newRows);
        }

        [Fact]
        public void S1_RemoveLast_ContentRow_RewritesViaCompose()
        {
            string newRaw;
            int newRows;
            Assert.True(ForgePanelLayerNav.TryRemoveLastCompositionSegment("slash@1+fire@0.5", 2, out newRaw, out newRows));
            Assert.Equal("slash@1", newRaw);
            Assert.Equal(1, newRows);
            Assert.Equal("合计 100%", ForgePanelLayerNav.CompositionSumText(newRaw));

            Assert.True(ForgePanelLayerNav.TryRemoveLastCompositionSegment(
                "fire@0.5+slash@0.3+lightning@0.2", 3, out newRaw, out newRows));
            Assert.Equal("fire@0.5+slash@0.3", newRaw);
            Assert.Equal(2, newRows);

            // 4 段 → 3 段
            Assert.True(ForgePanelLayerNav.TryRemoveLastCompositionSegment(
                "fire@0.25+slash@0.25+lightning@0.25+ice@0.25", 4, out newRaw, out newRows));
            Assert.Equal("fire@0.25+slash@0.25+lightning@0.25", newRaw);
            Assert.Equal(3, newRows);
        }

        [Fact]
        public void S1_RemoveLast_AtOneRow_Refuses()
        {
            string newRaw;
            int newRows;
            Assert.False(ForgePanelLayerNav.TryRemoveLastCompositionSegment("slash@1", 1, out newRaw, out newRows));
            Assert.Equal("slash@1", newRaw); // 拒绝时不改 raw
            Assert.Equal(1, newRows);
        }

        [Fact]
        public void S1_AddThenRemove_RemoveStillDeletesRealLastSegment()
        {
            // 「先加一段（空行）→ 再删」：若末行真有内容，删掉的仍是最后那段数据（不是只收行）
            int rows;
            Assert.True(ForgePanelLayerNav.TryAddCompositionSegment(1, out rows));
            Assert.Equal(2, rows);
            string newRaw;
            int afterRows;
            Assert.True(ForgePanelLayerNav.TryRemoveLastCompositionSegment("fire@0.6+slash@0.4", rows, out newRaw, out afterRows));
            Assert.Equal("fire@0.6", newRaw); // 第 2 段有内容 ⇒ 确实删掉了最后一段
            Assert.Equal(1, afterRows);
        }

        // ---------------- S2 面板会话记忆 ----------------

        [Fact]
        public void S2_Memory_SetGetForgetClear()
        {
            var mem = new ForgeCompositionRowMemory();
            Assert.Equal(0, mem.RequestedRows("k1"));
            Assert.Equal(0, mem.Count);

            mem.SetRequestedRows("k1", 3);
            Assert.Equal(3, mem.RequestedRows("k1"));
            Assert.Equal(1, mem.Count);
            Assert.Equal(0, mem.RequestedRows("k2")); // 别的块键不命中

            mem.SetRequestedRows("k1", 4); // 覆盖不叠加
            Assert.Equal(4, mem.RequestedRows("k1"));
            Assert.Equal(1, mem.Count);

            mem.SetRequestedRows("k1", 0); // ≤0 ⇒ 忘掉这条
            Assert.Equal(0, mem.RequestedRows("k1"));
            Assert.Equal(0, mem.Count);

            mem.SetRequestedRows("a", 2);
            mem.SetRequestedRows("b", 3);
            mem.Forget("a");
            Assert.Equal(0, mem.RequestedRows("a"));
            Assert.Equal(3, mem.RequestedRows("b"));
            mem.Clear();
            Assert.Equal(0, mem.Count);
            Assert.Equal(0, mem.RequestedRows("b"));
        }

        [Fact]
        public void S2_Memory_EmptyKeyIgnored_AndNoDictionary()
        {
            var mem = new ForgeCompositionRowMemory();
            mem.SetRequestedRows("", 3);
            mem.SetRequestedRows(null, 3);
            Assert.Equal(0, mem.Count);
            Assert.Equal(0, mem.RequestedRows(null));
            // 面板文件有「禁新增 Dictionary< 影子索引」源码锁 ⇒ 记忆类只用 List<KeyValuePair>
            string src = Src("src/Core/ForgeCompositionRowMemory.cs");
            Assert.DoesNotContain("Dictionary<", src);
            Assert.Contains("List<KeyValuePair<string, int>>", src);
        }

        // ---------------- S3 面板源码锁 ----------------

        [Fact]
        public void S3_Panel_CompositionRow_HasAddRemoveButtons_WiredToCore()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string body = MethodBody(panel, "private static void BuildCompositionRow(");

            // 按钮字样（尘需求两个按钮）
            Assert.Contains("＋ 加一段", body);
            Assert.Contains("－ 删一段", body);
            // 接线全部走 Core 纯函数（不在面板里另写一份行数/边界算术）
            Assert.Contains("ForgePanelLayerNav.CompositionDisplayRowCount(", body);
            Assert.Contains("ForgePanelLayerNav.CanAddCompositionSegment(", body);
            Assert.Contains("ForgePanelLayerNav.CanRemoveCompositionSegment(", body);
            Assert.Contains("ForgePanelLayerNav.TryAddCompositionSegment(", body);
            Assert.Contains("ForgePanelLayerNav.TryRemoveLastCompositionSegment(", body);
            // 空行记忆：读 + 写 + 到上限/下限置灰
            Assert.Contains("s_compositionRowState.RequestedRows(stateKey)", body);
            Assert.Contains("s_compositionRowState.SetRequestedRows(stateKey, nextRows)", body);
            Assert.Contains("s_compositionRowState.SetRequestedRows(stateKey, newRows)", body);
            Assert.Contains("interactable = false;", body);
            // 2026-12-19 配色语义统一（尘拍方案 A）：加/删段钮经工坊动作按钮工厂 ForgeTab 创建，
            // 不可点态自动是真灰（浅灰玻璃底+无框+淡灰字），不再逐处调旧的 SetDisabledLookDim。
            Assert.Contains("ForgeTab(segBtnRow.Root, \"AddSeg\",", body);
            Assert.Contains("ForgeTab(segBtnRow.Root, \"RemoveSeg\",", body);
            Assert.DoesNotContain("SetDisabledLookDim", body);
            // 删段重写仍走 ComposeComposition 单源（存储文法不变）
            Assert.Contains("ForgePanelLayerNav.ComposeComposition(parts)", body);
            Assert.Contains("ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, newRaw)", body);
            // 显示行数来自 displayRows（不再是固定 CompositionMaxSegments 循环）
            Assert.Contains("for (int slot = 0; slot < displayRows; slot++)", body);
            Assert.DoesNotContain("for (int slot = 0; slot < ForgePanelLayerNav.CompositionMaxSegments; slot++)", body);
        }

        [Fact]
        public void S3_Panel_TypeStaysDropdown_PercentStaysNumericInput()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string body = MethodBody(panel, "private static void BuildCompositionRow(");

            // 尘硬要求：每段「属性 = 下拉选择」「比例 = 数值输入框」——类型绝不是文本输入框
            Assert.Contains("ForgeTab(row.Root, \"Type\", CompositionTypeLabel(typeOptions, typeNow),", body);
            Assert.Contains("DdUiKit.AttachDropdownCaret(row.Button)", body);
            Assert.Contains("OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), typeLabel, typeWires, typeNow,", body);
            Assert.Contains("wire => CompositionTypeLabel(typeOptions, wire)", body);
            Assert.DoesNotContain("BuildRawInput(row.Root, \"Type\"", body);
            // 百分比仍是带占位 0~100 的输入框
            Assert.Contains("row.Input = BuildRawInput(row.Root, \"Input\", 182f, 86f, pctNow, \"0~100\")", body);
            // 合计/保存闸仍走既有单源
            Assert.Contains("ForgePanelLayerNav.CompositionSumText(raw)", body);
            Assert.Contains("ForgePanelLayerNav.CompositionSumOk(raw)", body);
        }

        [Fact]
        public void S3_Panel_PercentSuffixLabel_AfterInput_DisplayOnly()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string body = MethodBody(panel, "private static void BuildCompositionRow(");

            // % 后缀小修（2026-12-18 尘要求「后面加个百分比就行了」）：静态显示后缀，紧贴百分比输入框右侧
            // （输入框 x=182 w=86 ⇒ 右缘 268；后缀 270 起 12 宽）
            Assert.Contains("DdUiKit.NativeText(row.Root, \"PercentSuffix\", new Vector2(270f, 4f), new Vector2(12f, 18f),", body);
            Assert.Contains("if (pctSuffix != null) pctSuffix.text = \"%\";", body);
            Assert.Contains("DdUiKit.NativePalette.DimText", body);
            // 纯显示：输入框仍收纯数字 pctNow（不带 %），占位仍 0~100
            Assert.Contains("row.Input = BuildRawInput(row.Root, \"Input\", 182f, 86f, pctNow, \"0~100\")", body);
            Assert.DoesNotContain("pctNow + \"%\"", body);
            Assert.DoesNotContain("entered.TrimEnd('%')", body);
            // Error 起点右移避开后缀（272/292 → 286/278），末端仍对齐行内 564
            Assert.Contains("row.Error = DdUiKit.NativeText(row.Root, \"Error\", new Vector2(286f, 4f), new Vector2(278f, 18f),", body);
        }

        [Fact]
        public void S3_Panel_BlankRowHalfInput_KeptWithExplicitHint()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string body = MethodBody(panel, "private static void BuildCompositionRow(");

            // 空白行：先选类型（百分比空）⇒ 按钮显已选中文名 + 明确红字，不写盘不报「无法继续」
            Assert.Contains("if (typeLabel != null) typeLabel.text = CompositionTypeLabel(typeOptions, typeNow);", body);
            Assert.Contains("if (typeNow.Length > 0 && pctNow.Length == 0)", body);
            Assert.Contains("SetRowError(row, \"请填写百分比（0~100）\");", body);
            // 空白行：先填百分比（类型空）⇒ 保住输入 + 明确红字
            Assert.Contains("ForgePanelLayerNav.TryCompositionRatioFromPercent(entered, out ratioOnly, out pctErr)", body);
            Assert.Contains("pctNow = entered;", body);
            Assert.Contains("SetRowError(row, \"请选择伤害类型\");", body);
            // 越界/非数字仍回弹旧值 + 红字（既有口径不变）
            Assert.Contains("row.Input.text = pctNow;", body);
            Assert.Contains("SetRowError(row, err ?? \"比例非法\")", body);
            // 没改动（两空 = 空段）不写盘、不刷历史
            Assert.Contains("if (string.Equals(composed, raw, StringComparison.Ordinal))", body);
        }

        [Fact]
        public void S3_Panel_RowStateKeyedByDefinitionInstance()
        {
            string panel = Src("src/SkillForgePanel.cs");
            string keyBody = MethodBody(panel, "private static string CompositionRowStateKey(");
            Assert.Contains("RuntimeHelpers.GetHashCode(def)", keyBody);
            Assert.Contains("index", keyBody);
            Assert.Contains("layer", keyBody);
            Assert.Contains("field", keyBody);
            Assert.Contains("private static readonly ForgeCompositionRowMemory s_compositionRowState = new ForgeCompositionRowMemory();", panel);
        }

        [Fact]
        public void S3_Panel_RowStateCleared_OnSessionAndBlockChanges()
        {
            string panel = Src("src/SkillForgePanel.cs");
            // 换定义/复制
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void ResetEditorForDefinition("));
            // 分享码导入（镜像 ResetEditorForDefinition）
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void OnConfirmShareImport()"));
            // 效果块增删移 / 换种类（防下标复用串到新块）
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void OnAddPayload()"));
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void OnRemovePayload("));
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void OnMovePayload("));
            Assert.Contains("s_compositionRowState.Clear();", MethodBody(panel, "private static void BuildEffectKindRow("));
            // 关掉/打开拆散开关 ⇒ 忘掉该块行数记忆（再开回到 1 行种子）
            Assert.Contains("s_compositionRowState.Forget(stateKey);", MethodBody(panel, "private static void BuildCompositionRow("));
        }

        private static string MethodBody(string text, string signature)
        {
            int at = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到方法：" + signature);
            int depth = 0;
            for (int i = at; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(at, i - at + 1);
                }
            }
            Assert.Fail("方法体不配平：" + signature);
            return null;
        }

        private static string Src(string rel, [CallerFilePath] string thisFile = null)
        {
            // OutDir 隔离后 AppContext.BaseDirectory 在仓外 ⇒ 以本测试文件路径找仓库根（同既有源码锁范式）
            DirectoryInfo dir = new FileInfo(thisFile).Directory;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DouluoDalu.csproj")))
                dir = dir.Parent;
            Assert.True(dir != null, "找不到仓库根（DouluoDalu.csproj）");
            return File.ReadAllText(Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar)));
        }
    }
}
