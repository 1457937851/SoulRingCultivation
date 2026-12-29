using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UI 结构探针波 B6b：**5 个行拼装 builder 的行为测试 15 例**（规格 §7.2「行拼装-新格式（B6b 追加，R4-13）」
    /// 组：`LifecycleLine` 3 / `CensusLine` 3 / `PanelsSummaryLine` 3 / `CatsLine` 3 / `PathLine` 3）。
    ///
    /// 落点说明（为何新开文件而不追加到 B1 的 `UiProbeRulesTests.cs`）：B1 的 193 例在本批文件面冻结
    /// （B6b 只新增锁测试与 builder 测试两个文件），故这 15 例单列一文件；例数照 §7.2 分组（15 = 5 × 3），
    /// 数链 `276 = 193 + 68 + 15` 不变。
    ///
    /// 锁的是**行契约**本身：字段序（runbook 判据 grep 面，§1.3「字段序固定」）、bool/int token 口径
    /// （`BoolToken` 1/0、`NoneIfEmpty` → `none`）、列表逗号连接、`hit=1` 固定输出、两位小数与 `none` 回退。
    /// 一律用**显式独立输入**断言（不读宿主、不读 Unity、不读状态），属可离线穷举的 Core 行为面。
    /// </summary>
    public sealed class UiProbeBuilderLineTests
    {
        // ============================================================================================
        // 一、LifecycleLine（3 例）：字段序契约 / token 口径 / 空态回退
        // ============================================================================================

        [Fact]
        public void LifecycleLine_FieldOrderIsContract()
        {
            // 规格 §1.2 interim 字段清单 + §6.2 builder 清单：present/built/attempted/shown/rebuild/absent 顺序即契约。
            var fields = new UiProbeRules.UiProbeLifecycleFields
            {
                Key = "charsheet",
                Present = true,
                Built = true,
                Attempted = 3,
                Shown = true,
                Rebuild = 2,
                Absent = null,
            };
            Assert.Equal(
                "dd: uiprobe lifecycle panel=charsheet present=1 built=1 attempted=3 shown=1 rebuild=2 absent=none",
                UiProbeRules.LifecycleLine(fields));
        }

        [Fact]
        public void LifecycleLine_UsesBoolAndRawIntTokens()
        {
            // bool 一律 BoolToken（1/0）；attempted / rebuild 是原始整数，禁两位小数或百分比化。
            var fields = new UiProbeRules.UiProbeLifecycleFields
            {
                Key = "hud",
                Present = false,
                Built = false,
                Attempted = 0,
                Shown = false,
                Rebuild = 17,
                Absent = UiProbeRules.ReasonAbsentNotBuilt,
            };
            Assert.Equal(
                "dd: uiprobe lifecycle panel=hud present=0 built=0 attempted=0 shown=0 rebuild=17 absent=absent_not_built",
                UiProbeRules.LifecycleLine(fields));
        }

        [Fact]
        public void LifecycleLine_EmptyKeyAndAbsentFallBackToNone()
        {
            // 空键 / 空 absent 一律 NoneIfEmpty → none（空态显式标记，禁静默空输出）。
            var fields = new UiProbeRules.UiProbeLifecycleFields
            {
                Key = string.Empty,
                Present = true,
                Built = false,
                Attempted = 1,
                Shown = false,
                Rebuild = 0,
                Absent = string.Empty,
            };
            Assert.Equal(
                "dd: uiprobe lifecycle panel=none present=1 built=0 attempted=1 shown=0 rebuild=0 absent=none",
                UiProbeRules.LifecycleLine(fields));
        }

        // ============================================================================================
        // 二、CensusLine（3 例）：字段序 + 逗号列表 / none + §3.5 样例逐字
        // ============================================================================================

        [Fact]
        public void CensusLine_FieldOrderMatchesSpecSample()
        {
            // 规格 §3.5 样例逐字：`dd: uiprobe census panel=hud expect=22 found=22 missing=none extra=none`。
            var fields = new UiProbeRules.UiProbeCensusFields
            {
                Key = "hud",
                Expect = 22,
                Found = 22,
                Missing = null,
                Extra = new List<string>(),
            };
            Assert.Equal("dd: uiprobe census panel=hud expect=22 found=22 missing=none extra=none",
                UiProbeRules.CensusLine(fields));
        }

        [Fact]
        public void CensusLine_MissingKeyRendersBareKey()
        {
            // 规格 §3.5 第二行样例：missing 里是**目录全键**（不折叠成族名）。
            var fields = new UiProbeRules.UiProbeCensusFields
            {
                Key = "charsheet",
                Expect = 68,
                Found = 67,
                Missing = new List<string> { "charsheet.entry.admin" },
                Extra = null,
            };
            Assert.Equal("dd: uiprobe census panel=charsheet expect=68 found=67 missing=charsheet.entry.admin extra=none",
                UiProbeRules.CensusLine(fields));
        }

        [Fact]
        public void CensusLine_JoinsListsWithCommaInGivenOrder()
        {
            // 列表一律 `,` 连接且保序（禁排序/去重：顺序即注册表遍历序，改动会让 runbook grep 面漂移）。
            var fields = new UiProbeRules.UiProbeCensusFields
            {
                Key = "animbrowser",
                Expect = 45,
                Found = 43,
                Missing = new List<string> { "anim.cat12", "anim.grid27" },
                Extra = new List<string> { "anim.ghost" },
            };
            Assert.Equal("dd: uiprobe census panel=animbrowser expect=45 found=43 missing=anim.cat12,anim.grid27 extra=anim.ghost",
                UiProbeRules.CensusLine(fields));
        }

        // ============================================================================================
        // 三、PanelsSummaryLine（3 例）：字段序 / 聚合计数 / 空态与全 absent
        // ============================================================================================

        [Fact]
        public void PanelsSummaryLine_FieldOrderIsContract()
        {
            // 规格 §1.3 panels 汇总行（R4-4）：total/present/built/shown/absent 顺序固定。
            var fields = new UiProbeRules.UiProbePanelsSummaryFields
            {
                Total = 17,
                Present = 9,
                Built = 7,
                Shown = 3,
                Absent = 8,
            };
            Assert.Equal("dd: uiprobe panels total=17 present=9 built=7 shown=3 absent=8",
                UiProbeRules.PanelsSummaryLine(fields));
        }

        [Fact]
        public void PanelsSummaryLine_AllAbsentAtStartup()
        {
            // 全未建（进世界前的空态）：total 恒 17，present/built/shown 全 0，absent = 17（键数，不是列表）。
            var fields = new UiProbeRules.UiProbePanelsSummaryFields
            {
                Total = 17,
                Present = 0,
                Built = 0,
                Shown = 0,
                Absent = 17,
            };
            Assert.Equal("dd: uiprobe panels total=17 present=0 built=0 shown=0 absent=17",
                UiProbeRules.PanelsSummaryLine(fields));
        }

        [Fact]
        public void PanelsSummaryLine_CountsAreRawIntegers()
        {
            // 计数是 Core 侧聚合的原始整数（禁百分比 / 小数）；present 可以等于 shown 也可以不等。
            var fields = new UiProbeRules.UiProbePanelsSummaryFields
            {
                Total = 17,
                Present = 17,
                Built = 16,
                Shown = 1,
                Absent = 1,
            };
            Assert.Equal("dd: uiprobe panels total=17 present=17 built=16 shown=1 absent=1",
                UiProbeRules.PanelsSummaryLine(fields));
        }

        // ============================================================================================
        // 四、CatsLine（3 例）：字段序 / 八类别 token / n = ok + bad + na
        // ============================================================================================

        [Fact]
        public void CatsLine_FieldOrderIsContract()
        {
            // 规格 §1.3 cats 分组行（R4-5）：panel/cat/n/ok/bad/na 顺序固定。
            var fields = new UiProbeRules.UiProbeCatsFields
            {
                Key = "hud",
                Category = UiProbeCategory.BareKeyArea,
                N = 22,
                Ok = 20,
                Bad = 1,
                Na = 1,
            };
            Assert.Equal("dd: uiprobe cats panel=hud cat=bare_key_area n=22 ok=20 bad=1 na=1",
                UiProbeRules.CatsLine(fields));
        }

        [Fact]
        public void CatsLine_RendersAllEightCategoryTokens()
        {
            // 八类别 token 逐一落位（cat= 只允许 §3.1 八 token 之一）。
            object[][] cases =
            {
                new object[] { UiProbeCategory.RealButton, "real_button" },
                new object[] { UiProbeCategory.RealTab, "real_tab" },
                new object[] { UiProbeCategory.RealSlot, "real_slot" },
                new object[] { UiProbeCategory.DecorativeButton, "decorative_button" },
                new object[] { UiProbeCategory.DeadSlot, "dead_slot" },
                new object[] { UiProbeCategory.BareKeyArea, "bare_key_area" },
                new object[] { UiProbeCategory.ManualHit, "manual_hit" },
                new object[] { UiProbeCategory.PointerClickSlot, "pointer_click_slot" },
            };
            for (int i = 0; i < cases.Length; i++)
            {
                var fields = new UiProbeRules.UiProbeCatsFields
                {
                    Key = "charsheet",
                    Category = (UiProbeCategory)cases[i][0],
                    N = 1,
                    Ok = 1,
                    Bad = 0,
                    Na = 0,
                };
                string token = (string)cases[i][1];
                Assert.Equal("dd: uiprobe cats panel=charsheet cat=" + token + " n=1 ok=1 bad=0 na=0",
                    UiProbeRules.CatsLine(fields));
            }
        }

        [Fact]
        public void CatsLine_CountersAreIndependentAndEmptyKeyIsNone()
        {
            // n 与 ok/bad/na 各自独立输出（builder 不做 n = ok+bad+na 的重算，聚合归宿主→Core 计数侧）；
            // 空键一律 none（无元素面板零行的判据由宿主控制，builder 只负责有 input 就出字段）。
            var fields = new UiProbeRules.UiProbeCatsFields
            {
                Key = null,
                Category = UiProbeCategory.ManualHit,
                N = 45,
                Ok = 40,
                Bad = 0,
                Na = 5,
            };
            Assert.Equal("dd: uiprobe cats panel=none cat=manual_hit n=45 ok=40 bad=0 na=5",
                UiProbeRules.CatsLine(fields));
        }

        // ============================================================================================
        // 五、PathLine（3 例）：字段序 + hit=1 固定 / act + scr=none / 两位小数
        // ============================================================================================

        [Fact]
        public void PathLine_FieldOrderAndHitAlwaysOne()
        {
            // 规格 §1.3 path 命中行（R4-6）：自有 schema，`hit=1` 由 builder 固定输出（唯一命中才调用本 builder）。
            var fields = new UiProbeRules.UiProbePathFields
            {
                Path = "/GuiRoot/Hud/DdHudRoot/SoulBadge",
                Act = true,
                Screen = new List<float> { 12.345f, 567.8f },
            };
            Assert.Equal("dd: uiprobe path=/GuiRoot/Hud/DdHudRoot/SoulBadge hit=1 act=1 scr=12.35,567.80",
                UiProbeRules.PathLine(fields));
        }

        [Fact]
        public void PathLine_ScrNoneWhenPointUnavailable()
        {
            // 未激活 / 不可投影 ⇒ 宿主传 null 或非 2 元 ⇒ scr=none（不打印半截坐标）。
            var noPoint = new UiProbeRules.UiProbePathFields
            {
                Path = "/GuiRoot/Hud/Foo",
                Act = false,
                Screen = null,
            };
            Assert.Equal("dd: uiprobe path=/GuiRoot/Hud/Foo hit=1 act=0 scr=none",
                UiProbeRules.PathLine(noPoint));

            var shortPoint = new UiProbeRules.UiProbePathFields
            {
                Path = "/GuiRoot/Hud/Foo",
                Act = false,
                Screen = new List<float> { 1f },
            };
            Assert.Equal("dd: uiprobe path=/GuiRoot/Hud/Foo hit=1 act=0 scr=none",
                UiProbeRules.PathLine(shortPoint));
        }

        [Fact]
        public void PathLine_TwoDecimalsAndEmptyPathIsNone()
        {
            // 坐标一律两位小数（InvariantCulture，负值照实）；空路径 → path=none；NaN 坐标 → scr=none。
            var negative = new UiProbeRules.UiProbePathFields
            {
                Path = "/GuiRoot/A/B",
                Act = true,
                Screen = new List<float> { -0.5f, 0f },
            };
            Assert.Equal("dd: uiprobe path=/GuiRoot/A/B hit=1 act=1 scr=-0.50,0.00",
                UiProbeRules.PathLine(negative));

            var emptyPath = new UiProbeRules.UiProbePathFields
            {
                Path = string.Empty,
                Act = true,
                Screen = new List<float> { float.NaN, float.PositiveInfinity },
            };
            Assert.Equal("dd: uiprobe path=none hit=1 act=1 scr=none,none",
                UiProbeRules.PathLine(emptyPath));
        }
    }
}
