using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// UI 结构探针波（dd_uiprobe）B1：Core 纯规则层行为测试（规格 §7.2，共 10 组 193 例）。
    ///
    /// 分工：
    ///   · 值锁：<see cref="UiProbeRules"/>（解析 / 判定 / 行拼装）与 <see cref="UiProbeCatalog"/>（目录 /
    ///     键解析 / 族基数）逐值锁死——输出即 runbook 判据面，字段序与 token 一律按字面断言。
    ///   · 目录锁：95 固定 key + 5 索引族、census expect（22/68/45/45）、src 锚形、族基数真源名。
    ///   · 覆盖面：源码接线锁（188 处 onClick）、访问器覆盖、变异测试**不在本批**（B6 的
    ///     UiProbeWiringLockTests.cs），本批零 Unity 依赖、零源码文本依赖（唯一例外：G9 读
    ///     src/UiModalIds.cs 校验 13 常量双向覆盖，只用目录里的常量名字面）。
    ///
    /// 分组与例数（规格 §7.2）：解析 18 / 面板键归一 21 / 元素键解析 20 / 类别判定 16 / 判据矩阵 34 /
    /// absent 16 / sortRel 18 / 行拼装 30 / 目录完整性 14 / reason 表 6 = 193。
    /// </summary>
    public sealed class UiProbeRulesTests
    {
        // ============================================================================================
        // 一、解析（18 例）：8 个真子命令 + Usage 兜底 = 9 个枚举值；大小写不敏感；未知/空 ⇒ Usage
        // ============================================================================================

        [Theory]
        [InlineData("panels", UiProbeRules.UiProbeSub.Panels)]
        [InlineData("panel", UiProbeRules.UiProbeSub.Panel)]
        [InlineData("els", UiProbeRules.UiProbeSub.Els)]
        [InlineData("el", UiProbeRules.UiProbeSub.El)]
        [InlineData("path", UiProbeRules.UiProbeSub.Path)]
        [InlineData("layers", UiProbeRules.UiProbeSub.Layers)]
        [InlineData("lifecycle", UiProbeRules.UiProbeSub.Lifecycle)]
        [InlineData("census", UiProbeRules.UiProbeSub.Census)]
        [InlineData("PANELS", UiProbeRules.UiProbeSub.Panels)]
        [InlineData("Panel", UiProbeRules.UiProbeSub.Panel)]
        [InlineData("ELS", UiProbeRules.UiProbeSub.Els)]
        [InlineData(" panels ", UiProbeRules.UiProbeSub.Panels)]
        [InlineData("\tcensus\t", UiProbeRules.UiProbeSub.Census)]
        [InlineData("", UiProbeRules.UiProbeSub.Usage)]
        [InlineData(null, UiProbeRules.UiProbeSub.Usage)]
        [InlineData("foo", UiProbeRules.UiProbeSub.Usage)]
        [InlineData("panelx", UiProbeRules.UiProbeSub.Usage)]
        [InlineData("usage", UiProbeRules.UiProbeSub.Usage)]
        public void ParseSub_MapsEightSubcommandsPlusUsageFallback(string raw, UiProbeRules.UiProbeSub expected)
        {
            Assert.Equal(expected, UiProbeRules.ParseSub(raw));
        }

        // ============================================================================================
        // 二、面板键归一（22 例）：18 键全覆盖（别名定向）+ 子画布键 + 未知 + 空白 + 大小写
        // ============================================================================================

        [Theory]
        [InlineData("awaken", "awaken")]
        [InlineData("alert", "alert")]
        [InlineData("animbrowser", "animbrowser")]
        [InlineData("soundbrowser", "soundbrowser")]
        [InlineData("phantomchoice", "phantomchoice")]
        [InlineData("skillforge", "skillforge")]
        [InlineData("prespicker", "prespicker")]
        [InlineData("prestuning", "prestuning")]
        [InlineData("presexport", "presexport")]
        [InlineData("skilllibadmin", "skilllibadmin")]
        [InlineData("admin", "admin")]
        [InlineData("tune", "tune")]
        [InlineData("hud", "hud")]
        [InlineData("charsheet", "charsheet")]
        [InlineData("shieldbar", "shieldbar")]
        public void NormalizePanelKey_AcceptsEveryCatalogKey(string raw, string expected)
        {
            Assert.Equal(expected, UiProbeCatalog.NormalizePanelKey(raw));
        }

        [Theory]
        [InlineData("skillforge.preview", "skillforge.preview")]
        [InlineData("skillforge.dropdown", "skillforge.dropdown")]
        [InlineData("upgradealert", "alert")]
        public void NormalizePanelKey_AcceptsSubcanvasKeysAndResolvesAlias(string raw, string expected)
        {
            Assert.Equal(expected, UiProbeCatalog.NormalizePanelKey(raw));
        }

        [Theory]
        [InlineData("HUD")]
        [InlineData("Awaken")]
        public void NormalizePanelKey_IsOrdinalExactAndRejectsCaseVariants(string raw)
        {
            Assert.Null(UiProbeCatalog.NormalizePanelKey(raw));
        }

        [Theory]
        [InlineData("   ", null)]
        [InlineData(" hud ", "hud")]
        public void NormalizePanelKey_TrimsEdgesOnly(string raw, string expected)
        {
            Assert.Equal(expected, UiProbeCatalog.NormalizePanelKey(raw));
        }

        // ============================================================================================
        // 三、元素键解析（20 例）：固定键 / 族展开 / 各族索引基 / 越界（family_overflow 判据面）
        // ============================================================================================

        [Theory]
        [InlineData("hud.badge", null, 0, false)]
        [InlineData("charsheet.tab.skills", null, 0, false)]
        [InlineData("hud.slot3", "hud.slot", 3, true)]
        [InlineData("hud.slot1", "hud.slot", 1, true)]
        [InlineData("hud.quick6", "hud.quick", 6, true)]
        [InlineData("appearance.ringslot9", "appearance.ringslot", 9, true)]
        [InlineData("appearance.bonecard3.strip", "appearance.bonecard.strip", 3, true)]
        [InlineData("equip.slot0", "equip.slot", 0, true)]
        [InlineData("skills.slot0", "skills.slot", 0, true)]
        [InlineData("stats.detailtab2", "stats.detailtab", 2, true)]
        [InlineData("anim.cat12", "anim.cat", 12, true)]
        public void TryParseElementKey_ResolvesFixedKeysAndFamilies(string raw, string family, int index, bool indexed)
        {
            string actualFamily;
            int actualIndex;
            bool actualIndexed;
            Assert.True(UiProbeCatalog.TryParseElementKey(raw, out actualFamily, out actualIndex, out actualIndexed));
            Assert.Equal(family, actualFamily);
            Assert.Equal(index, actualIndex);
            Assert.Equal(indexed, actualIndexed);
        }

        [Theory]
        [InlineData("hud.slot-1")]      // 负数索引段 ⇒ 不是族展开形
        [InlineData("hud.slotx")]       // 非数字索引段
        [InlineData("hud.foo1")]        // 族名未知
        [InlineData("foo.bar")]         // 键不在目录
        [InlineData("")]                // 空串
        [InlineData(null)]              // null
        [InlineData("hud.slot")]        // 族名缺索引段（不是合法展开形）
        public void TryParseElementKey_RejectsEverythingElse(string raw)
        {
            string family;
            int index;
            bool indexed;
            Assert.False(UiProbeCatalog.TryParseElementKey(raw, out family, out index, out indexed));
            Assert.Null(family);
            Assert.Equal(0, index);
            Assert.False(indexed);
        }

        [Fact]
        public void FamilyIndexRange_OneBasedFamilyCountsFromOne()
        {
            // hud.slot 1 基（节点名 s{i-1}）：索引 0 与 10 都在法定范围外，1..9 之内
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("hud.slot", 0, 9));
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("hud.slot", 1, 9));
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("hud.slot", 9, 9));
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("hud.slot", 10, 9));
            Assert.Equal(9, UiProbeCatalog.FamilyIndexMax("hud.slot", 9));
        }

        [Fact]
        public void FamilyIndexRange_ZeroBasedFamilyCountsFromZero()
        {
            // equip.slot 0 基（循环 i = 0..6）：7 越界，0..6 之内
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("equip.slot", 0, 9));
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("equip.slot", 6, 9));
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("equip.slot", 7, 9));
            Assert.Equal(6, UiProbeCatalog.FamilyIndexMax("equip.slot", 9));
        }

        // ============================================================================================
        // 四、类别判定（16 例）：8 token 往返 + 4 非法 + 目录/宿主类别一致性
        // ============================================================================================

        [Theory]
        [InlineData("real_button", UiProbeCategory.RealButton)]
        [InlineData("real_tab", UiProbeCategory.RealTab)]
        [InlineData("real_slot", UiProbeCategory.RealSlot)]
        [InlineData("decorative_button", UiProbeCategory.DecorativeButton)]
        [InlineData("dead_slot", UiProbeCategory.DeadSlot)]
        [InlineData("bare_key_area", UiProbeCategory.BareKeyArea)]
        [InlineData("manual_hit", UiProbeCategory.ManualHit)]
        [InlineData("pointer_click_slot", UiProbeCategory.PointerClickSlot)]
        public void TryParseCategory_AcceptsTheEightTokens(string token, UiProbeCategory expected)
        {
            UiProbeCategory actual;
            Assert.True(UiProbeRules.TryParseCategory(token, out actual));
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("container")]          // 容器不是第 9 个类别（规格 §3.1 末段：不新增类别）
        [InlineData("RealButton")]         // token 是下划线形，不是枚举名
        public void TryParseCategory_RejectsEverythingElse(string token)
        {
            UiProbeCategory actual;
            Assert.False(UiProbeRules.TryParseCategory(token, out actual));
        }

        [Fact]
        public void CategoryToken_CoversAllEightCategories()
        {
            var tokens = new List<string>();
            foreach (UiProbeCategory category in Enum.GetValues(typeof(UiProbeCategory)))
            {
                tokens.Add(UiProbeRules.CategoryToken(category));
            }
            Assert.Equal(8, tokens.Count);
            Assert.Equal(
                new[] { "real_button", "real_tab", "real_slot", "decorative_button", "dead_slot", "bare_key_area", "manual_hit", "pointer_click_slot" },
                tokens);
        }

        [Fact]
        public void CategoryMatches_SameCategoryIsTrue()
        {
            Assert.True(UiProbeRules.CategoryMatches(UiProbeCategory.BareKeyArea, "bare_key_area"));
            Assert.True(UiProbeRules.CategoryMatches(UiProbeCategory.PointerClickSlot, "pointer_click_slot"));
        }

        [Fact]
        public void CategoryMatches_DifferentCategoryIsFalse()
        {
            // 目录登记 real_button、宿主自报 real_tab ⇒ cat_mismatch（规格 §1.4）
            Assert.False(UiProbeRules.CategoryMatches(UiProbeCategory.RealButton, "real_tab"));
            Assert.False(UiProbeRules.CategoryMatches(UiProbeCategory.DeadSlot, "decorative_button"));
        }

        [Fact]
        public void CategoryMatches_UnknownTokenIsFalse()
        {
            Assert.False(UiProbeRules.CategoryMatches(UiProbeCategory.BareKeyArea, "container"));
            Assert.False(UiProbeRules.CategoryMatches(UiProbeCategory.BareKeyArea, null));
        }

        // ============================================================================================
        // 五、判据矩阵（34 例）：8 类别 × (正常 / 禁用 / 未激活 / 选中三惯例 / 选中残留 / 门禁 / 条件隐藏)
        // ============================================================================================

        [Theory]
        // ---- real_button：act / interactable / 门禁例外 / 未显示 / 链路 ----
        [InlineData("real_button", true, "1", "A", true, false, "enabled", true, false, "ok")]
        [InlineData("real_button", false, "1", "A", true, false, "enabled", true, false, "bad")]
        [InlineData("real_button", false, "1", "A", true, false, "enabled_gated", false, false, "ok")]
        [InlineData("real_button", true, "0", "A", true, false, "enabled", true, false, "bad")]
        [InlineData("real_button", false, "1", "A", false, false, "enabled", true, false, "ok")]
        [InlineData("real_button", true, "1", "none", true, false, "enabled", true, false, "bad")]
        // ---- real_tab：tab_selected 常规 / 选中残留 / tab_selected_inverse / always_enabled ----
        [InlineData("real_tab", true, "0", "A", true, true, "tab_selected", true, false, "ok")]
        [InlineData("real_tab", true, "1", "A", true, true, "tab_selected", true, false, "bad")]
        [InlineData("real_tab", true, "1", "A", true, false, "tab_selected", true, false, "ok")]
        [InlineData("real_tab", true, "0", "A", true, false, "tab_selected", true, false, "bad")]
        [InlineData("real_tab", true, "1", "A", true, true, "tab_selected_inverse", true, false, "ok")]
        [InlineData("real_tab", true, "0", "A", true, true, "tab_selected_inverse", true, false, "bad")]
        [InlineData("real_tab", true, "1", "A", true, true, "always_enabled", true, false, "ok")]
        [InlineData("real_tab", false, "1", "A", true, false, "always_enabled", true, false, "bad")]
        // ---- real_slot ----
        [InlineData("real_slot", true, "1", "A", true, false, "enabled", true, false, "ok")]
        [InlineData("real_slot", true, "na", "A", true, false, "enabled", true, false, "bad")]
        [InlineData("real_slot", false, "1", "A", true, false, "enabled", true, false, "bad")]
        // ---- decorative_button：零监听 / 出现接线 / 未激活 / 被禁用 ----
        [InlineData("decorative_button", true, "1", "none", true, false, "zero_listener", true, false, "ok")]
        [InlineData("decorative_button", true, "1", "A", true, false, "zero_listener", true, false, "bad")]
        [InlineData("decorative_button", false, "1", "none", true, false, "zero_listener", true, false, "bad")]
        [InlineData("decorative_button", true, "0", "none", true, false, "zero_listener", true, false, "bad")]
        // ---- dead_slot：interactable 必 0 / 不许接线 / 节点必须激活 ----
        [InlineData("dead_slot", true, "0", "none", true, false, "dead", true, false, "ok")]
        [InlineData("dead_slot", true, "1", "none", true, false, "dead", true, false, "bad")]
        [InlineData("dead_slot", true, "0", "A", true, false, "dead", true, false, "bad")]
        [InlineData("dead_slot", false, "0", "none", true, false, "dead", true, false, "bad")]
        // ---- bare_key_area：强制 interactable=na / act=0 必须带条件隐藏证据 ----
        [InlineData("bare_key_area", true, "na", "none", true, false, "struct_only", true, false, "ok")]
        [InlineData("bare_key_area", true, "1", "none", true, false, "struct_only", true, false, "bad")]
        [InlineData("bare_key_area", false, "na", "none", true, false, "conditional_visible", true, true, "ok")]
        [InlineData("bare_key_area", false, "na", "none", true, false, "conditional_visible", true, false, "bad")]
        [InlineData("bare_key_area", true, "na", "A", true, false, "struct_only", true, false, "bad")]
        // ---- manual_hit：强制 interactable=na / 链路 D / 窗口未开 act=0 是预期 ----
        [InlineData("manual_hit", true, "na", "D", true, false, "hit_rect", true, false, "ok")]
        [InlineData("manual_hit", false, "na", "D", false, false, "hit_rect", true, false, "ok")]
        // ---- pointer_click_slot：interactable 必 1 / 链路含 B ----
        [InlineData("pointer_click_slot", true, "1", "B+C", true, false, "click_handler", true, false, "ok")]
        [InlineData("pointer_click_slot", true, "0", "B+C", true, false, "click_handler", true, false, "bad")]
        public void ResolveVerdict_FollowsTheCategoryMatrix(string catToken, bool act, string interactable,
                                                           string chains, bool shown, bool selected, string expect,
                                                           bool gateOn, bool conditionalHidden, string expected)
        {
            UiProbeCategory category;
            Assert.True(UiProbeRules.TryParseCategory(catToken, out category));
            bool? interactableValue = interactable == "na" ? (bool?)null : interactable == "1";
            string verdict = UiProbeRules.ResolveVerdict(category, act, interactableValue, chains, shown, selected,
                                                         UiProbeRules.TabRuleFor(expect), gateOn, conditionalHidden);
            Assert.Equal(expected, verdict);
        }

        // ============================================================================================
        // 六、absent 判定（16 例）：五成因 + 优先级全序 + present=0 分支
        // ============================================================================================

        [Theory]
        [InlineData(false, true, 0, false, false, false, "absent_not_built")]
        [InlineData(false, true, 0, false, true, false, "absent_not_built")]
        [InlineData(false, true, 1, false, true, false, "absent_build_failed")]
        [InlineData(false, true, 1, true, true, true, "absent_stale_ref")]
        [InlineData(false, true, 1, true, true, false, "none")]
        [InlineData(false, false, 1, true, true, false, "absent_scene_not_ready")]
        [InlineData(true, false, 0, false, false, false, "absent_cfg_off")]
        [InlineData(false, false, 0, false, false, false, "absent_scene_not_ready")]
        [InlineData(false, true, 1, false, true, true, "absent_build_failed")]
        [InlineData(false, true, 1, true, false, true, "none")]
        [InlineData(false, true, 3, true, true, false, "none")]
        [InlineData(false, true, 0, true, true, false, "absent_not_built")]
        public void ResolveAbsent_FollowsFiveCausesAndPriority(bool cfgOff, bool sceneReady, int attempt, bool built,
                                                              bool present, bool staleRef, string expected)
        {
            Assert.Equal(expected, UiProbeRules.ResolveAbsent(cfgOff, sceneReady, attempt, built, present, staleRef));
        }

        [Theory]
        [InlineData(false, true, 2, false, false, false, "absent_not_built")]
        [InlineData(true, true, 9, true, true, true, "absent_cfg_off")]
        [InlineData(false, true, 1, true, false, false, "none")]
        public void ResolveAbsent_KeepsPresentConstraints(bool cfgOff, bool sceneReady, int attempt, bool built,
                                                         bool present, bool staleRef, string expected)
        {
            // 兜底分支：attempted>0 且 built=0 且 present=0 ⇒ not_built（build_failed 要求 present=1）
            Assert.Equal(expected, UiProbeRules.ResolveAbsent(cfgOff, sceneReady, attempt, built, present, staleRef));
        }

        [Fact]
        public void ResolveAbsent_ExhaustiveSweepKeepsPriorityInvariants()
        {
            int cases = 0;
            for (int bits = 0; bits < 32; bits++)
            {
                bool cfgOff = (bits & 1) != 0;
                bool sceneReady = (bits & 2) == 0;
                int attempt = (bits & 4) != 0 ? 2 : 0;
                bool built = (bits & 8) != 0;
                bool present = (bits & 16) != 0;
                bool staleRef = (bits & 4) != 0 && built && present;

                string absent = UiProbeRules.ResolveAbsent(cfgOff, sceneReady, attempt, built, present, staleRef);
                cases++;

                // 成因只能取五值或 none
                Assert.Contains(absent, new[]
                {
                    "absent_cfg_off", "absent_scene_not_ready", "absent_not_built",
                    "absent_build_failed", "absent_stale_ref", "none",
                });

                if (cfgOff) Assert.Equal("absent_cfg_off", absent);
                if (!cfgOff && !sceneReady) Assert.Equal("absent_scene_not_ready", absent);
                if (!cfgOff && sceneReady && attempt == 0) Assert.Equal("absent_not_built", absent);
                // build_failed / stale_ref 的定义都要求 present=1（规格 §4.1 MIN-9）
                if (absent == "absent_build_failed" || absent == "absent_stale_ref") Assert.True(present);
                if (absent == "absent_stale_ref") Assert.True(built);
            }
            Assert.Equal(32, cases);
        }

        // ============================================================================================
        // 七、sortRel 判定（18 例）：Raise 反算（含 fallback 主导 / 负值收敛 / 溢出）+ inv 未就绪
        // ============================================================================================

        [Theory]
        [InlineData(560, "100", 50, 560, "1")]           // fallback 主导：max(560, 150) = 560
        [InlineData(150, "100", 50, 560, "0")]           // 裸 delta 写法会误判成 1（MIN-18 的反例）
        [InlineData(560, "400", 50, 560, "1")]           // inv 400 ⇒ max(560, 450) = 560
        [InlineData(650, "600", 50, 560, "1")]           // inv 高 ⇒ inv + margin 主导
        [InlineData(650, "na", 50, 560, "na")]           // InventoryGui 未就绪 ⇒ 不可判
        [InlineData(650, "600", 60, 570, "0")]           // alert 期望 660
        [InlineData(660, "600", 60, 570, "1")]
        [InlineData(570, "300", 60, 570, "1")]           // picker / alert：+60
        [InlineData(580, "300", 70, 580, "1")]           // presexport：+70
        [InlineData(590, "300", 80, 590, "1")]           // skillforge.preview：+80
        [InlineData(600, "300", 90, 600, "1")]           // skillforge.dropdown：+90
        [InlineData(1060, "1000", 60, 570, "1")]         // inv 高时 alert 期望 1060
        [InlineData(1080, "1000", 80, 590, "1")]         // inv 高时 preview 期望 1080
        [InlineData(560, "0", -50, 560, "1")]            // margin 负值收敛 0 ⇒ max(560, 0)
        [InlineData(50, "0", 50, -10, "1")]              // fallback 负值收敛 0 ⇒ max(0, 50)
        [InlineData(2147483647, "2147483647", 50, 560, "1")]  // 溢出收敛 int.MaxValue
        [InlineData(100, "100", 50, 560, "0")]           // 未抬升（同序冲突）⇒ 判红
        [InlineData(700, "600", 50, 560, "0")]           // 抬太高 ⇒ 判红
        public void ResolveSortRel_RecomputesExpectedThroughRaise(int sort, string invText, int margin, int fallback, string expected)
        {
            int? inv = invText == "na" ? (int?)null : int.Parse(invText);
            Assert.Equal(expected, UiProbeRules.ResolveSortRel(sort, inv, margin, fallback));
        }

        // ============================================================================================
        // 八、行拼装（30 例）：PanelLine / ElementLine / FailLine / LayersLine 的字段序与 token
        // ============================================================================================

        [Fact]
        public void PanelLine_ModalRowKeepsContractFieldOrder()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "alert",
                Kind = UiProbePanelKind.Modal,
                Present = true,
                Built = true,
                Shown = true,
                Stacked = true,
                Sort = "570",
                SortRel = "460",
                SortOk = "1",
                Root = "Canvas/AlertModal",
                Els = 0,
                ElsFound = 0,
                ElsBad = 0,
            };
            Assert.Equal(
                "dd: uiprobe panel=alert kind=modal alias=none present=1 built=1 shown=1 stacked=1 cfg=na"
                + " sort=570 sortRel=460 sortOk=1 root=Canvas/AlertModal scr=none w=na txt=na"
                + " els=0 elsFound=0 elsBad=0 absent=none",
                UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void PanelLine_AliasRowCarriesAliasField()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "upgradealert",
                Kind = UiProbePanelKind.Alias,
                AliasKey = "alert",
                Sort = "570",
                SortOk = "1",
                Root = "Canvas/AlertModal",
            };
            string line = UiProbeRules.PanelLine(fields);
            Assert.StartsWith("dd: uiprobe panel=upgradealert kind=alias alias=alert present=0 built=0 shown=0 stacked=0", line);
        }

        [Fact]
        public void PanelLine_NotBuiltRowUsesNoneTokens()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "skillforge",
                Kind = UiProbePanelKind.Modal,
                Els = 0,
                Absent = UiProbeRules.ReasonAbsentNotBuilt,
            };
            Assert.Contains(" sort=none sortRel=none sortOk=na root=none scr=none", UiProbeRules.PanelLine(fields));
            Assert.EndsWith(" absent=absent_not_built", UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void PanelLine_CfgFieldCarriesSwitchTruthOrNa()
        {
            var cfgOff = new UiProbeRules.UiProbePanelFields
            {
                Key = "charsheet",
                Kind = UiProbePanelKind.Nested,
                Cfg = 0,
                Sort = "inherited",
                SortRel = "inherited",
                SortOk = "na",
                Els = 68,
                Absent = UiProbeRules.ReasonAbsentCfgOff,
            };
            Assert.Contains(" cfg=0 ", UiProbeRules.PanelLine(cfgOff));

            var cfgOn = new UiProbeRules.UiProbePanelFields
            {
                Key = "hud",
                Kind = UiProbePanelKind.Embedded,
                Cfg = 1,
                Sort = "400",
                Els = 22,
            };
            Assert.Contains(" cfg=1 ", UiProbeRules.PanelLine(cfgOn));

            var noCfg = new UiProbeRules.UiProbePanelFields { Key = "admin", Kind = UiProbePanelKind.Modal };
            Assert.Contains(" cfg=na ", UiProbeRules.PanelLine(noCfg));
        }

        [Fact]
        public void PanelLine_HudRowKeepsWidthAndTextNa()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "hud",
                Kind = UiProbePanelKind.Embedded,
                Present = true,
                Built = true,
                Shown = true,
                Cfg = 1,
                Sort = "400",
                SortOk = "na",
                Els = 22,
                ElsFound = 22,
            };
            Assert.Contains(" w=na txt=na els=22 elsFound=22 elsBad=0", UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void PanelLine_ShieldbarRowCarriesWidthAndText()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "shieldbar",
                Kind = UiProbePanelKind.Nested,
                Present = true,
                Built = true,
                Shown = true,
                Sort = "inherited",
                SortRel = "inherited",
                SortOk = "na",
                Width = 64f,
                Text = "护盾 120",
            };
            Assert.Contains(" scr=none w=64.00 txt=护盾 120 els=0", UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void PanelLine_SubcanvasRowHasZeroElements()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "skillforge.preview",
                Kind = UiProbePanelKind.Subcanvas,
                Present = false,
                Sort = "none",
                SortRel = "none",
                SortOk = "na",
                Els = 0,
                ElsFound = 0,
                ElsBad = 0,
                Absent = UiProbeRules.ReasonAbsentNotBuilt,
            };
            string line = UiProbeRules.PanelLine(fields);
            Assert.StartsWith("dd: uiprobe panel=skillforge.preview kind=subcanvas alias=none", line);
            Assert.EndsWith(" els=0 elsFound=0 elsBad=0 absent=absent_not_built", line);
        }

        [Fact]
        public void PanelLine_AbsentFieldCarriesReasonToken()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "charsheet",
                Kind = UiProbePanelKind.Nested,
                Cfg = 0,
                Absent = UiProbeRules.ReasonAbsentCfgOff,
            };
            Assert.Contains(" absent=absent_cfg_off", UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void PanelLine_ScreenCornersAreFourPairs()
        {
            var fields = new UiProbeRules.UiProbePanelFields
            {
                Key = "admin",
                Kind = UiProbePanelKind.Modal,
                ScreenCorners = new[] { 0f, 0f, 100f, 0f, 100f, 50f, 0f, 50f },
            };
            Assert.Contains(" scr=0.00,0.00;100.00,0.00;100.00,50.00;0.00,50.00 w=na", UiProbeRules.PanelLine(fields));
        }

        [Fact]
        public void ElementLine_RealTabRowKeepsContractFieldOrder()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "charsheet.tab.appearance",
                Category = UiProbeCategory.RealTab,
                Chains = "A",
                Expect = UiProbeCatalog.ExpectTabSelected,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                Interactable = false,
                Label = "外观",
                Screen = new[] { 100f, 200f },
                Rect = new[] { 64f, 24f, 10f, -5f },
                EsHit = true,
                EsHitTarget = false,
                PanelHit = true,
                ButtonState = "present",
                Src = "src/CraftingTabHost.cs:388",
            };
            Assert.Equal(
                "dd: uiprobe el=charsheet.tab.appearance cat=real_tab chains=A expect=tab_selected verdict=ok"
                + " act=1 interactable=0 gate=na cond=none label=外观 scr=100.00,200.00"
                + " rect=64.00,24.00,ap 10.00,-5.00 esHit=1 esHitTarget=0 esBlockedBy=none panelHit=1"
                + " btn=present src=src/CraftingTabHost.cs:388",
                UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_DecorativeButtonHasInteractableOneAndNaGate()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "appearance.ringslot1",
                Category = UiProbeCategory.DecorativeButton,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectZeroListener,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                Interactable = true,
                ButtonState = "present",
                Src = "src/CraftingTabAppearanceView.cs:269",
            };
            string line = UiProbeRules.ElementLine(fields);
            Assert.Contains(" cat=decorative_button chains=none", line);
            Assert.Contains(" interactable=1 gate=na cond=none", line);
            Assert.Contains(" esHit=na esHitTarget=na esBlockedBy=none panelHit=na", line);
        }

        [Fact]
        public void ElementLine_BareKeyAreaHasNaInteractable()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "hud.slot1",
                Category = UiProbeCategory.BareKeyArea,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectStructOnly,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                ButtonState = "absent",
                Src = "src/DouluoHud.cs:263",
            };
            Assert.Contains(" interactable=na gate=na cond=none", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_DeadSlotHasInteractableZero()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "appearance.bonecard0.badge",
                Category = UiProbeCategory.DeadSlot,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectDead,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                Interactable = false,
                ButtonState = "present",
                Src = "src/CraftingTabAppearanceView.cs:374",
            };
            Assert.Contains(" cat=dead_slot chains=none", UiProbeRules.ElementLine(fields));
            Assert.Contains(" interactable=0 ", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_ManualHitHasNaInteractableAndHitRect()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "anim.close",
                Category = UiProbeCategory.ManualHit,
                Chains = "D",
                Expect = UiProbeCatalog.ExpectHitRect,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                ButtonState = "absent",
                Src = "src/AnimBrowser.cs:128",
            };
            Assert.Contains(" cat=manual_hit chains=D expect=hit_rect", UiProbeRules.ElementLine(fields));
            Assert.Contains(" interactable=na ", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_StaleButtonStateIsCarried()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "charsheet.tab.skills",
                Category = UiProbeCategory.RealTab,
                Chains = "A",
                Expect = UiProbeCatalog.ExpectTabSelected,
                Verdict = UiProbeRules.VerdictBad,
                Interactable = null,
                ButtonState = "stale",
                Src = "src/CraftingTabHost.cs:402",
            };
            string line = UiProbeRules.ElementLine(fields);
            Assert.Contains(" interactable=na ", line);
            Assert.EndsWith(" btn=stale src=src/CraftingTabHost.cs:402", line);
        }

        [Fact]
        public void ElementLine_GatedEntryCarriesGateOff()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "charsheet.entry.admin",
                Category = UiProbeCategory.RealButton,
                Chains = "A",
                Expect = UiProbeCatalog.ExpectEnabledGated,
                Verdict = UiProbeRules.VerdictOk,
                Act = false,
                Interactable = true,
                Gate = false,
                ButtonState = "present",
                Src = "src/AdminPanel.cs:182",
            };
            Assert.Contains(" act=0 interactable=1 gate=off cond=none", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_CondTokenCarriesConditionalEvidence()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "hud.xp",
                Category = UiProbeCategory.BareKeyArea,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectStructOnly,
                Verdict = UiProbeRules.VerdictOk,
                Act = false,
                Cond = "in_inventory",
                ButtonState = "absent",
                Src = "src/DouluoHud.cs:205",
            };
            Assert.Contains(" act=0 interactable=na gate=na cond=in_inventory", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_RectAndScreenFallToNoneWhenMissing()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "hud.hint",
                Category = UiProbeCategory.BareKeyArea,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectConditionalVisible,
                Verdict = UiProbeRules.VerdictOk,
                Act = false,
                Cond = "awakened",
                ButtonState = "absent",
                Src = "src/DouluoHud.cs:353",
            };
            Assert.Contains(" scr=none rect=none esHit=na esHitTarget=na", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void ElementLine_MissingLabelFallsToNone()
        {
            var fields = new UiProbeRules.UiProbeElementFields
            {
                Key = "hud.status",
                Category = UiProbeCategory.BareKeyArea,
                Chains = "none",
                Expect = UiProbeCatalog.ExpectStructOnly,
                Verdict = UiProbeRules.VerdictOk,
                Act = true,
                ButtonState = "absent",
                Src = "src/DouluoHud.cs:345",
            };
            Assert.Contains(" label=none ", UiProbeRules.ElementLine(fields));
        }

        [Fact]
        public void FailLine_BadSubHasReasonOnly()
        {
            var fields = new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadSub };
            Assert.Equal("dd: uiprobe ok=0 reason=bad_sub", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_BadPanelCarriesPanelKey()
        {
            var fields = new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonBadPanel, Panel = "nope" };
            Assert.Equal("dd: uiprobe ok=0 reason=bad_panel panel=nope", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_BadElCarriesPanelAndElement()
        {
            var fields = new UiProbeRules.UiProbeFailFields
            {
                Reason = UiProbeRules.ReasonBadEl,
                Panel = "hud",
                El = "hud.nope",
            };
            Assert.Equal("dd: uiprobe ok=0 reason=bad_el panel=hud el=hud.nope", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_PathAmbiguousCarriesCandidateCount()
        {
            var fields = new UiProbeRules.UiProbeFailFields
            {
                Reason = UiProbeRules.ReasonPathAmbiguous,
                Candidates = 3,
            };
            Assert.Equal("dd: uiprobe ok=0 reason=path_ambiguous candidates=3", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_FamilyOverflowCarriesFamilyAndMax()
        {
            var fields = new UiProbeRules.UiProbeFailFields
            {
                Reason = UiProbeRules.ReasonFamilyOverflow,
                Panel = "hud",
                Family = "hud.slot",
                FamilyMax = 9,
            };
            Assert.Equal("dd: uiprobe ok=0 reason=family_overflow panel=hud family=hud.slot max=9", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_NoPlayerHasNoExtraField()
        {
            var fields = new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonNoPlayer, Candidates = 0 };
            Assert.Equal("dd: uiprobe ok=0 reason=no_player", UiProbeRules.FailLine(fields));
        }

        [Fact]
        public void FailLine_UsagePointsToUsageTextAndKeepsNoExtraField()
        {
            var fields = new UiProbeRules.UiProbeFailFields { Reason = UiProbeRules.ReasonUsage };
            Assert.Equal("dd: uiprobe ok=0 reason=usage", UiProbeRules.FailLine(fields));
            Assert.Contains("dd: uiprobe usage=panels", UiProbeRules.UsageText);
            foreach (string sub in new[] { "panels", "panel", "els", "el", "path", "layers", "lifecycle", "census" })
            {
                Assert.Contains(sub, UiProbeRules.UsageText);
            }
        }

        [Fact]
        public void LayersLine_RaisePanelKeepsFieldOrder()
        {
            var fields = new UiProbeRules.UiProbeLayersFields
            {
                Key = "skillforge",
                Sort = "610",
                SortRel = "60",
                SortOk = "1",
                Stacked = true,
            };
            Assert.Equal("dd: uiprobe layers panel=skillforge sort=610 sortRel=60 sortOk=1 stacked=1",
                         UiProbeRules.LayersLine(fields));
        }

        [Fact]
        public void LayersLine_InheritedPanelUsesInheritedTokens()
        {
            var fields = new UiProbeRules.UiProbeLayersFields
            {
                Key = "charsheet",
                Sort = "inherited",
                SortRel = "inherited",
                SortOk = "na",
            };
            Assert.Equal("dd: uiprobe layers panel=charsheet sort=inherited sortRel=inherited sortOk=na stacked=0",
                         UiProbeRules.LayersLine(fields));
        }

        [Fact]
        public void LayersLine_StackedFlagUsesBoolToken()
        {
            var fields = new UiProbeRules.UiProbeLayersFields { Key = "admin", Stacked = true };
            Assert.EndsWith(" stacked=1", UiProbeRules.LayersLine(fields));
            fields.Stacked = false;
            Assert.EndsWith(" stacked=0", UiProbeRules.LayersLine(fields));
        }

        [Fact]
        public void LayersLine_NotReadyInventoryFallsToNa()
        {
            var fields = new UiProbeRules.UiProbeLayersFields
            {
                Key = "presexport",
                Sort = "580",
                SortRel = "none",
                SortOk = UiProbeRules.ResolveSortRel(580, null, 70, 580),
            };
            Assert.Equal("dd: uiprobe layers panel=presexport sort=580 sortRel=none sortOk=na stacked=0",
                         UiProbeRules.LayersLine(fields));
        }

        // ============================================================================================
        // 九、目录完整性（14 例）：18 键 / 95 固定 key / 5 索引族 / census expect / src 锚形
        // ============================================================================================

        [Fact]
        public void Panels_HaveEighteenEntries()
        {
            // 单 C3：精调面板（TunePanel）增第 18 条 —— 17 → 18 与 UiModalIds 13 常量同批（模态新增必须同步目录）
            // [规格同步 · 2026-12-23 成长路线B4] growth + growth.picker + growth.warn（+3；UiModalIds 13 → 14）
            Assert.Equal(21, UiProbeCatalog.Panels.Count);
        }

        [Fact]
        public void Panels_KeysAreUnique()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbePanelSpec spec in UiProbeCatalog.Panels)
            {
                Assert.True(seen.Add(spec.Key), "重复面板键：" + spec.Key);
            }
            Assert.Equal(21, seen.Count);   // [规格同步 · 2026-12-23 成长路线B4] 18 → 21
        }

        [Fact]
        public void Panels_CoverAllFourteenModalIdConstants()
        {
            // 目录的 ModalId 是真源 src/UiModalIds.cs 的常量**名字面**（Core 不引用插件类型，故这里读源码文本对账）
            string source = ReadSource("src", "UiModalIds.cs");
            var declared = new List<string>();
            foreach (Match match in Regex.Matches(source, @"public\s+const\s+string\s+(\w+)\s*="))
            {
                declared.Add(match.Groups[1].Value);
            }
            Assert.Equal(14, declared.Count);   // [规格同步 · 2026-12-23 成长路线B4] +GrowthRoute ⇒ 13 → 14

            var catalogIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbePanelSpec spec in UiProbeCatalog.Panels)
            {
                if (!string.IsNullOrEmpty(spec.ModalId)) catalogIds.Add(spec.ModalId);
            }
            foreach (string name in declared)
            {
                Assert.True(catalogIds.Contains(name), "目录缺 UiModalIds 常量：" + name);
            }
        }

        [Fact]
        public void Panels_AliasUpgradeAlertPointsToAlert()
        {
            UiProbePanelSpec alias = UiProbeCatalog.FindPanel("upgradealert");
            Assert.NotNull(alias);
            Assert.Equal(UiProbePanelKind.Alias, alias.Kind);
            Assert.Equal("alert", alias.AliasKey);
            Assert.Equal("alert", UiProbeCatalog.NormalizePanelKey("upgradealert"));

            foreach (UiProbePanelSpec spec in UiProbeCatalog.Panels)
            {
                if (spec.Kind != UiProbePanelKind.Alias) Assert.Null(spec.AliasKey);
            }
        }

        [Fact]
        public void Panels_KindTokensCoverAllFiveKinds()
        {
            var kinds = new HashSet<UiProbePanelKind>();
            foreach (UiProbePanelSpec spec in UiProbeCatalog.Panels) kinds.Add(spec.Kind);
            Assert.Equal(5, kinds.Count);
            Assert.Equal("modal", UiProbeRules.PanelKindToken(UiProbePanelKind.Modal));
            Assert.Equal("subcanvas", UiProbeRules.PanelKindToken(UiProbePanelKind.Subcanvas));
            Assert.Equal("alias", UiProbeRules.PanelKindToken(UiProbePanelKind.Alias));
        }

        [Fact]
        public void Panels_TwoSubcanvasKeysExistAndHaveNoModalId()
        {
            foreach (string key in new[] { "skillforge.preview", "skillforge.dropdown" })
            {
                UiProbePanelSpec spec = UiProbeCatalog.FindPanel(key);
                Assert.NotNull(spec);
                Assert.Equal(UiProbePanelKind.Subcanvas, spec.Kind);
                Assert.Null(spec.ModalId);
            }
        }

        [Fact]
        public void Panels_NonModalKeysHaveNoModalIdAndNoStack()
        {
            foreach (string key in new[] { "hud", "charsheet", "shieldbar" })
            {
                UiProbePanelSpec spec = UiProbeCatalog.FindPanel(key);
                Assert.NotNull(spec);
                Assert.Null(spec.ModalId);
                Assert.NotEqual(UiProbePanelKind.Modal, spec.Kind);
            }
            Assert.Equal(UiProbeSortMode.Inherited, UiProbeCatalog.FindPanel("charsheet").SortMode);
            Assert.Equal(UiProbeSortMode.Inherited, UiProbeCatalog.FindPanel("shieldbar").SortMode);
        }

        [Fact]
        public void Elements_ExpandedKeysAreGloballyUnique()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int expanded = 0;
            foreach (UiProbePanelSpec panel in UiProbeCatalog.Panels)
            {
                // 别名键（upgradealert）与目标键共享同一批条目 ⇒ 跳过，避免重复展开误报（波 2 §2.3 MAJ-10）。
                if (panel.AliasKey != null) continue;
                foreach (UiProbeElementSpec spec in UiProbeCatalog.ElementsOf(panel.Key))
                {
                    if (!spec.IsFamily)
                    {
                        Assert.True(seen.Add(spec.Key), "重复元素键：" + spec.Key);
                        expanded++;
                        continue;
                    }
                    int count = UiProbeCatalog.FamilyCount(spec.Family, SkillSlotRules.DefaultMaxSlots);
                    if (spec.Presence == UiProbePresence.RuntimeFamily)
                    {
                        // 运行族：目录 Count 恒 0（§6.4 X-1），离线不可展开（基数只来自宿主报数）。
                        Assert.Equal(0, count);
                        continue;
                    }
                    Assert.True(count > 0, "族基数为 0：" + spec.Family);
                    for (int i = spec.IndexBase; i < spec.IndexBase + count; i++)
                    {
                        string key = spec.Prefix + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + spec.Suffix;
                        Assert.True(seen.Add(key), "重复元素键（族展开）：" + key);
                        expanded++;
                    }
                }
            }
            // 波 2：233（FixedKeyCount 口径：169 固定条目 + 64 波 1 非 Deferred 族）+ 136 常量族展开
            //   （85 波 1 索引族 + 51 波 2 常量族：Always 32 + G 19）= 369 个可离线寻址键。
            // 全面工坊化 · 波 0 · S4：skilllibadmin.chip 族从 4 档扩到 5 档（新增「内置」）⇒ 370。
            // 片 1b（换皮规格 §8 P0-8）：左栏分页两枚页脚按钮登记进目录（forge.page.prev / forge.page.next，
            // 均 Always 固定键）⇒ 可离线寻址键 370 → 372。
            // 换皮片 2′（2026-12-07）：「复制为自定义」登记进目录（forge.copycustom，Always 固定键）⇒ 372 → 373。
            // 换皮片 3/4a（2026-12-08）：摘除 forge.phase.add（FeatureGated 固定键，端内陷阱见目录注释）⇒ 373 → 372。
            // 批 C P3a（2026-12-11 单档化）：forge.tier{i} 族（撤三档，Always 族展开 3 键）退役 ⇒ 372 − 3 = 369。
            // 批 C P3b（19 编辑器归位）：46 固定条目 + 23 族退役（13 假功能 36 锚 + 改判组 13 锚 + 23 族）⇒
            // 369 − 62 = 307（独立复算：FixedKeyCount 189 / 族 56 / 运行族 37 / 常量族 16）。
            // 批 C P3c（撤专家 raw）：7 个固定锚随旧字典编辑器退役（添加参数行 payload 3 + dict 3 + 旧倍率行 1）
            // ⇒ 307 − 7 = 300（独立复算：FixedKeyCount 182 + 常量族展开 118）。族不增不减：仍是 46 / 56。
            // R-s2 s2e：+1 固定锚 forge.library.reject（FeatureGated，计入 expanded）⇒ 300 + 1 = 301。
            // D-19 阶段1 诊断探针：+1 固定锚 forge.dropdown.trigger（FeatureGated / section=dropdown.trigger）⇒ 301 + 1 = 302。
            // A06-e 给经验（2026-12-17 尘需求）：+1 固定锚 admin.grantxp（Always）⇒ 302 + 1 = 303。
            // world-profiles-ui：+1 固定锚 admin.tab.worlds（Always）⇒ 303 + 1 = 304。
            // [规格同步 · 2026-12-23 成长路线B4] +19 固定（growth 5 + picker 11 + warn 2 + charsheet.entry.growth 1）
            // + 18 常量族展开（growth.slot 9 + growth.slot.pick 9；4 运行族 0 展开）⇒ 304 + 37 = 341。
            // [规格同步 · 2026-12-23 成长路线B7] +13 固定（growth.presetpick 6 行 + 6 清除 + 取消，全 FeatureGated）⇒ 341 + 13 = 354。
            // [规格同步 · 2026-12-27 forge-audit] +4 固定（admin.tab.audit/shared/approve/reject，全 Always）⇒ 354 + 4 = 358。
            Assert.Equal(358, expanded);
        }

        [Fact]
        public void Elements_CensusExpectMatchesSpecTable()
        {
            Assert.Equal(22, UiProbeCatalog.ExpectedElementCountDefault("hud"));
            // [规格同步 · 2026-12-23 成长路线B4] charsheet +1（charsheet.entry.growth）⇒ 68 → 69。
            Assert.Equal(69, UiProbeCatalog.ExpectedElementCountDefault("charsheet"));
            Assert.Equal(45, UiProbeCatalog.ExpectedElementCountDefault("animbrowser"));
            Assert.Equal(45, UiProbeCatalog.ExpectedElementCountDefault("soundbrowser"));
            // 波 2 九个新非零面板（规格 §2.3 表；expect 只算 Presence=Always 子集）。
            Assert.Equal(32, UiProbeCatalog.ExpectedElementCountDefault("skillforge"));       // 23 固定（片 1b 分页 +2、片 2′ 复制 +1）+ cat 9（批 C P3a：tier 族 3 枚退役）
            // A06-e 给经验（2026-12-17 尘需求）：admin 固定 +1（admin.grantxp，Always）⇒ 14 + 1 = 15；5 族仍全运行族。
            // world-profiles-ui：admin 固定 +1（admin.tab.worlds，Always）⇒ 15 + 1 = 16；5 族仍全运行族。
            // [规格同步 · 2026-12-27 forge-audit] 审核页签 +4 Always 固定（tab.audit/shared/approve/reject）⇒ 16 + 4 = 20；row 族仍运行族。
            Assert.Equal(20, UiProbeCatalog.ExpectedElementCountDefault("admin"));
            Assert.Equal(11, UiProbeCatalog.ExpectedElementCountDefault("prestuning"));
            Assert.Equal(6, UiProbeCatalog.ExpectedElementCountDefault("phantomchoice"));
            Assert.Equal(21, UiProbeCatalog.ExpectedElementCountDefault("prespicker"));       // 5 固定 + cat 16（含 3 空槽）
            Assert.Equal(9, UiProbeCatalog.ExpectedElementCountDefault("skilllibadmin"));     // 4 固定 + chip 5（entry 归 G；S4 新增「内置」档）
            Assert.Equal(5, UiProbeCatalog.ExpectedElementCountDefault("awaken"));            // card 族归 G
            Assert.Equal(4, UiProbeCatalog.ExpectedElementCountDefault("presexport"));
            Assert.Equal(1, UiProbeCatalog.ExpectedElementCountDefault("alert"));
            // [规格同步 · 2026-12-23 成长路线B4] growth = 5 固定 Always + growth.slot 9 + growth.slot.pick 9 = 23；
            // growth.picker / growth.warn 全部 FeatureGated / RuntimeFamily ⇒ expect 0（不进入上方空表断言：条目非空）。
            Assert.Equal(23, UiProbeCatalog.ExpectedElementCountDefault("growth"));
            Assert.Equal(0, UiProbeCatalog.ExpectedElementCountDefault("growth.picker"));
            Assert.Equal(0, UiProbeCatalog.ExpectedElementCountDefault("growth.warn"));
            // 别名键同源（MAJ-10：NormalizePanelKey 先解析到 alert）⇒ 1，禁写 0。
            Assert.Equal(1, UiProbeCatalog.ExpectedElementCountDefault("upgradealert"));
            foreach (string key in new[] { "shieldbar", "skillforge.preview", "skillforge.dropdown" })
            {
                Assert.Equal(0, UiProbeCatalog.ExpectedElementCountDefault(key));
                Assert.Empty(UiProbeCatalog.ElementsOf(key));
            }
        }

        [Fact]
        public void Elements_FixedKeyCountIs233AndIndexedFamiliesAre60()
        {
            // 波 2：233 = 95（hud 22 + charsheet 65 + animbrowser 4 + soundbrowser 4）+ 137 波 2 固定
            //   + 1 裁决 A-1 补键（forge.toggle.offpayload.add）；55 族一律 Deferred ⇒ 不计入。
            // 片 1b：左栏分页两枚页脚按钮（forge.page.prev / forge.page.next）恒在且恒可点 ⇒ 固定键 233 → 235。
            // 片 2′：「复制为自定义」恒可点 ⇒ 固定键 235 → 236。
            // 片 4a（2026-12-08）：相位卡改路由到只读摘要，摘除 forge.phase.add（FeatureGated）⇒ 236 → 235。
            // 批 C P3b（19 编辑器归位）：46 个固定条目随 13 假功能 + 改判组退役 ⇒ 235 − 46 = 189。
            // 批 C P3c（撤专家 raw）：7 个固定锚随旧字典编辑器退役 ⇒ 189 − 7 = 182。
            // R-s2 s2e：+1 固定锚 forge.library.reject ⇒ 182 + 1 = 183。
            // D-19 阶段1 诊断探针：+1 固定锚 forge.dropdown.trigger ⇒ 183 + 1 = 184（FeatureGated 不改 census expect）。
            // A06-e 给经验（2026-12-17 尘需求）：+1 固定锚 admin.grantxp ⇒ 184 + 1 = 185。
            // world-profiles-ui：+1 固定锚 admin.tab.worlds ⇒ 185 + 1 = 186。
            // [规格同步 · 2026-12-23 成长路线B4] +19 固定条目（growth 5 + picker 11 + warn 2 + charsheet.entry.growth 1）⇒ 186 + 19 = 205。
            // [规格同步 · 2026-12-23 成长路线B7] +13 固定条目（growth.presetpick 6 行 + 6 清除 + 取消）⇒ 205 + 13 = 218。
            // [规格同步 · 2026-12-27 forge-audit] 审核页签 +4 固定（admin.tab.audit/shared/approve/reject）⇒ 218 + 4 = 222。
            Assert.Equal(222, UiProbeCatalog.FixedKeyCount());
            // 片 5b-2：+2 运行族（forge.split{i} / forge.metarow{i}）⇒ 60 → 62 / 70 → 72
            // 数值配置批 b（spec §19 四）：积分平衡页 9 运行族（page 1 + balance 8）⇒ 62 → 71 / 72 → 81
            // 批 C P3a：forge.tier{i} + forge.split{i} 两族退役 ⇒ 71 → 69 / 81 → 79
            // 批 C P3b：23 族随 19 编辑器归位退役（gate.cond 3 / gate.param 1 / tbpayload 4 / tbparam 2 /
            // segment 4 / modifier 3 / embedded 2 / toggle.offpayload 1 / env 1 / interrupt 2）⇒ 69 − 23 = 46、79 − 23 = 56。
            // 批 C P3c（撤专家 raw）：六个旧字典编辑器运行族（payload.param / dict / hybrid 各含 .del）退役
            // ⇒ IndexedFamilyCount 46 − 6 = 40、FamilySpecCount 56 − 6 = 50。
            // [规格同步 · 2026-12-23 成长路线B4] +6 族（growth.slot / growth.slot.pick / growth.slot.clear / growth.preset /
            // growth.picker.row / growth.picker.tier，全 Deferred）⇒ 40 → 46、50 → 56。
            Assert.Equal(47, UiProbeCatalog.IndexedFamilyCount());     // 46 + 1（forge-audit admin.audit.row 运行族）
            Assert.Equal(57, UiProbeCatalog.FamilySpecCount());        // 56 + 1（forge-audit admin.audit.row 运行族）

            // 目录完整性（波 2 §2.3 / §6.1，随批锁）：193 条 = 138 固定 + 55 族；
            // 存在性分布 = Always 固定 70 / FeatureGated 固定 68 / 运行族 47 / 常量族 20（Always 16 + G 4）
            // + cfg 驱动族 3（波 1 hud.slot / ringslot / skills.slot）。
            int fixedAlways = 0, fixedGated = 0, runtimeFamilies = 0, constantFamilies = 0, gatedConstantFamilies = 0, cfgFamilies = 0;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                if (!spec.IsFamily)
                {
                    if (spec.Presence == UiProbePresence.Always) fixedAlways++;
                    else if (spec.Presence == UiProbePresence.FeatureGated) fixedGated++;
                    continue;
                }
                UiProbeCountKind kind = UiProbeCatalog.FamilyCountKind(spec.Family);
                if (kind == UiProbeCountKind.Runtime) runtimeFamilies++;
                else if (kind == UiProbeCountKind.CfgDriven) cfgFamilies++;
                else
                {
                    constantFamilies++;
                    if (spec.Presence == UiProbePresence.FeatureGated) gatedConstantFamilies++;
                }
                if (spec.Presence == UiProbePresence.FeatureGated)
                {
                    Assert.False(string.IsNullOrEmpty(spec.FeatureSection), "FeatureGated 条目缺区段 id：" + spec.Key);
                }
            }
            // A06-e 给经验（2026-12-17 尘需求）：+1 固定锚 admin.grantxp（Always）⇒ 104 + 1 = 105。
            // world-profiles-ui：+1 固定锚 admin.tab.worlds（Always）⇒ 105 + 1 = 106。
            // [规格同步 · 2026-12-23 成长路线B4] +6 Always 固定（growth 5 + charsheet.entry.growth 1）⇒ 106 + 6 = 112。
            Assert.Equal(116, fixedAlways);   // [规格同步 · 2026-12-27 forge-audit] 112 + 4（审核页签 tab.audit/shared/approve/reject）
            // [规格同步 · 2026-12-23 成长路线B4] +13 FeatureGated 固定（picker 11 + warn 2）⇒ 16 + 13 = 29。
            // [规格同步 · 2026-12-23 成长路线B7] +13 FeatureGated 固定（presetpick 13）⇒ 29 + 13 = 42。
            Assert.Equal(42, fixedGated);      // 片 4a：68 → 67；批 C P3b 19 编辑器归位 −46 ⇒ 21；批 C P3c 撤专家 raw −7 ⇒ 14
                                               //（13 假功能 35 固定 + 改判组 11 固定；environment/interrupt 三锚是族，计在常量族侧）
                                               // R-s2 s2e：+1 forge.library.reject（FeatureGated）⇒ 14 + 1 = 15。
                                               // D-19 阶段1 诊断探针：+1 forge.dropdown.trigger（FeatureGated）⇒ 15 + 1 = 16。
            // 数值配置批 b：积分平衡页 9 运行族 ⇒ 49 → 58；批 C P3a 退役 forge.split{i} ⇒ 58 → 57
            // [规格同步 · 2026-12-23 成长路线B4] +4 运行族（growth.slot.clear / growth.preset / growth.picker.row / growth.picker.tier）⇒ 31 + 4 = 35。
            Assert.Equal(36, runtimeFamilies);   // [规格同步 · 2026-12-27 forge-audit] 35 + 1（admin.audit.row）
            Assert.Equal(3, cfgFamilies);
            // 批 C P3a 退役 forge.tier{i}（Always 常量族）⇒ 20 → 19
            // 批 C P3b：env{i} / interrupt{i}.on / interrupt{i}.still 三族退役（全 FeatureGated）⇒ 19 → 16、4 → 1
            // [规格同步 · 2026-12-23 成长路线B4] +2 常量族（growth.slot / growth.slot.pick，Deferred 但 CountKind=Constant）⇒ 16 + 2 = 18。
            Assert.Equal(18, constantFamilies);
            Assert.Equal(1, gatedConstantFamilies);
            // [规格同步 · 2026-12-23 成长路线B7] +13 FeatureGated 固定 ⇒ 141 + 13 = 154。
            Assert.Equal(158, fixedAlways + fixedGated);   // [规格同步 · 2026-12-27 forge-audit] 154 + 4（审核页签固定 4）

            // enabled_conditional 白名单（规格 §6.1；双向锁防扩散到「一片不判」）。
            // 批 C P3b：forge.modifier.add / forge.empower.repeat / forge.empower.addattack / forge.interrupt.still
            // 随 19 编辑器归位退役 ⇒ 16 → 12。
            // 批 C P4（必填禁保存）：forge.save 从 enabled 转 conditional（interactable = lint CanSave，两种都是合法业务态）
            // ⇒ 12 → 13。
            // 夜间批（2026-12-16，探针债停手项 ①②）：+appearance.fuseall / appearance.bonecard.strip（族）/
            // appearance.bonecard.fuse（族）/ forge.addpayload —— 均为「可见态业务置灰」（非条件隐藏，证据位语义不借用）
            // ⇒ 13 → 17 条目（12 固定 + 5 族；外观页 13 键展开 = 1 + 6 + 6）。
            var conditionalExpected = new HashSet<string>(StringComparer.Ordinal)
            {
                "forge.undo", "forge.redo", "forge.clear", "forge.empower.type",
                "forge.animloop.fullpreview", "forge.animloop.clearseg", "awaken.reroll",
                "skilllibadmin.toggle", "skilllibadmin.remove",
                "forge.card.movel", "forge.card.mover", "forge.ctlselect",
                "forge.save",
                // 夜间批新增 4 条目（外观 13 键 + ＋效果块）
                "appearance.fuseall", "appearance.bonecard.strip", "appearance.bonecard.fuse",
                "forge.addpayload",
                // [规格同步 · 2026-12-23 成长路线B4] 可见但按业务态置灰 5 条目：保存/保存到预设（只读时置灰）/
                // 槽位选技钮（已获得与第 7 槽置灰）/ 预设钮（别的武魂或只读时置灰）/ 选技行（灰行不可点）。
                "growth.save", "growth.savepreset", "growth.slot.pick", "growth.preset", "growth.picker.row",
                // [规格同步 · 2026-12-23 成长路线B7] 可见但按业务态置灰 6 条目：预设浮层 6 行钮（只读时 row.interactable=false）。
                "growth.presetpick.row1", "growth.presetpick.row2", "growth.presetpick.row3",
                "growth.presetpick.row4", "growth.presetpick.row5", "growth.presetpick.row6",
                // [规格同步 · 2026-12-27 forge-audit] 勾选框/通过/拒绝在「无选中 / 已审视图只读」下可见但按业务态置灰。
                "admin.audit.shared", "admin.audit.approve", "admin.audit.reject",
            };
            var conditionalActual = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                if (string.Equals(spec.Expect, UiProbeCatalog.ExpectEnabledConditional, StringComparison.Ordinal))
                {
                    conditionalActual.Add(spec.IsFamily ? spec.Family : spec.Key);
                }
            }
            Assert.Equal(31, conditionalActual.Count);   // [规格同步 · 2026-12-27 forge-audit] 28 + 3（admin.audit.shared/approve/reject）
            foreach (string key in conditionalExpected) Assert.True(conditionalActual.Contains(key), "白名单键缺失：" + key);
            foreach (string key in conditionalActual) Assert.True(conditionalExpected.Contains(key), "白名单外扩散：" + key);

            // ---- 波 2 §8.2 变异 M33：给白名单外的键（批 C P4 起改用 forge.saveas——forge.save 已进白名单）----
            // 副本 = 目录源码文本；上面那把「集合 == 17 条目」双向锁必须在副本上判红（锁自称 ≠ 锁有效）。
            string catalogText = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Equal(31, ConditionalKeysFromCatalogText(catalogText).Count);   // [规格同步 · 2026-12-27 forge-audit] 28 + 3
            string m33 = CatalogMutateOnce(catalogText,
                "\"forge.saveas\", \"skillforge\", UiProbeCategory.RealButton, \"A\", ExpectEnabled",
                "\"forge.saveas\", \"skillforge\", UiProbeCategory.RealButton, \"A\", ExpectEnabledConditional");
            HashSet<string> m33Keys = ConditionalKeysFromCatalogText(m33);
            Assert.Equal(32, m33Keys.Count);   // [规格同步 · 2026-12-27 forge-audit] 31 + 1（forge.saveas 变异）
            Assert.True(m33Keys.Contains("forge.saveas"), "M33 变异未生效（forge.saveas 没拿到 enabled_conditional）");
            Assert.False(m33Keys.SetEquals(conditionalExpected), "M33 存活：白名单外的 forge.saveas 拿到 enabled_conditional 后没抓住");

            // Core 侧两道检查不得因 §6.1/§6.2 改写而删（MAJ-7）：chains 与 gate 判据仍在 ResolveVerdict 体内。
            string coreRules = ReadSource("src", "Core/UiProbeRules.cs");
            Assert.Contains("if (!ChainsContain(chains, 'A')) return VerdictBad;", coreRules);
            Assert.Contains("if (!gateOn) return VerdictOk;", coreRules);
            Assert.Contains("return act || conditionalHidden ? VerdictOk : VerdictBad;", coreRules);
            Assert.Contains("if (enableRule != UiProbeEnableRule.Conditional && interactable != true) return VerdictBad;", coreRules);
        }

        [Fact]
        public void Elements_CountFromNamesAreFromTheKnownSourceSet()
        {
            var known = new HashSet<string>(StringComparer.Ordinal)
            {
                UiProbeCatalog.CountFromMaxSlots,
                UiProbeCatalog.CountFromMaxRings,
                UiProbeCatalog.CountFromSkillSlotCount,
                UiProbeCatalog.CountFromQuickbarTotal,
                UiProbeCatalog.CountFromFoodSlots,
                UiProbeCatalog.CountFromArrowSlots,
                UiProbeCatalog.CountFromBoneSlots,
                UiProbeCatalog.CountFromEquipSlots,
                UiProbeCatalog.CountFromDetailTabs,
                UiProbeCatalog.CountFromAnimCategories,
                UiProbeCatalog.CountFromAnimGrid,
                UiProbeCatalog.CountFromSoundCategories,
                UiProbeCatalog.CountFromSoundGrid,
                UiProbeCatalog.CountFromForgeCategories,
                UiProbeCatalog.CountFromForgeEnvDims,
                UiProbeCatalog.CountFromInterruptSources,
                UiProbeCatalog.CountFromPrespickerCatSlots,
                UiProbeCatalog.CountFromSkilllibChips,
                UiProbeCatalog.CountFromAwakenCards,
                // [规格同步 · 2026-12-23 成长路线B4]
                UiProbeCatalog.CountFromGrowthSlots,
            };
            int families = 0;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                if (!spec.IsFamily)
                {
                    Assert.Null(spec.CountFrom);
                    Assert.Equal(1, spec.Count);
                    Assert.False(spec.CfgDriven);
                    continue;
                }
                families++;
                if (spec.Presence == UiProbePresence.RuntimeFamily)
                {
                    // 运行族（47）：目录 Count 恒 0、CountFrom 留空（基数真源 = 宿主 ProbeFamilyCount，§6.4 X-1）。
                    Assert.Equal(UiProbeCountKind.Runtime, UiProbeCatalog.FamilyCountKind(spec.Family));
                    Assert.Equal(0, spec.Count);
                    Assert.Null(spec.CountFrom);
                    Assert.False(spec.CfgDriven);
                    continue;
                }
                Assert.True(known.Contains(spec.CountFrom), "未知基数真源名：" + spec.CountFrom);
                Assert.True(spec.Count > 0, "族基数为 0：" + spec.Key);
            }
            // 数值配置批 b：+9 运行族（积分平衡页）⇒ 72 → 81
            // 批 C P3a（单档化）：forge.tier{i}（撤三档）+ forge.split{i}（撤顶部主动/被动页签）两族退役 ⇒ 81 → 79
            // 批 C P3b（19 编辑器归位）：23 族随宿主编辑器退役（20 运行族 + 3 gate 常量族）⇒ 79 − 23 = 56。
            // 批 C P3c（撤专家 raw）：6 个旧字典编辑器运行族退役 ⇒ 56 − 6 = 50。
            Assert.Equal(57, families);   // [规格同步 · 2026-12-27 forge-audit] 56 + 1（admin.audit.row 运行族）

            // ---- 波 2 §8.2 变异 M35：把运行族 forge.template{i} 的目录 Count 从 0 写死成 3 ----
            // 副本 = 目录源码文本；`RuntimeFamily ⇒ Count==0` 不变式必须在副本上判红（§6.4 X-1 禁写死口径）。
            string catalogText = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Equal(0, RuntimeFamiliesWithHardcodedCount(catalogText));
            string m35 = CatalogMutateOnce(catalogText, "null, 0, false, 0, true, \"src/SkillForgePanel.cs:1526\"",
                "null, 3, false, 0, true, \"src/SkillForgePanel.cs:1526\"");
            Assert.Equal(1, RuntimeFamiliesWithHardcodedCount(m35));
            Assert.Equal(0, UiProbeCatalog.FamilyCount("forge.template", 0));       // 真实目录基数仍来自宿主报数（未建 = 0）
        }

        [Fact]
        public void Elements_FamilyIndexBaseMatchesSpecTable()
        {
            // 规格 §2.5 索引基表：hud.slot/hud.quick/ringslot/food/arrow 1 基；equip/bonecard/skills/detailtab/anim/sound 0 基
            Assert.Equal(1, UiProbeCatalog.FamilyIndexBase("hud.slot"));
            Assert.Equal(1, UiProbeCatalog.FamilyIndexBase("hud.quick"));
            Assert.Equal(1, UiProbeCatalog.FamilyIndexBase("appearance.ringslot"));
            Assert.Equal(1, UiProbeCatalog.FamilyIndexBase("food.slot"));
            Assert.Equal(1, UiProbeCatalog.FamilyIndexBase("arrow.slot"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("equip.slot"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("appearance.bonecard.badge"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("appearance.bonecard.strip"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("appearance.bonecard.fuse"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("skills.slot"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("stats.detailtab"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("anim.cat"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("anim.grid"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("sound.cat"));
            Assert.Equal(0, UiProbeCatalog.FamilyIndexBase("sound.grid"));
        }

        [Fact]
        public void Elements_SrcIsFileLineShapeAndNonEmpty()
        {
            var shape = new Regex(@"^src/[\w./]+\.cs:\d+$");
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                Assert.False(string.IsNullOrEmpty(spec.Src), "缺 src：" + spec.Key);
                Assert.True(shape.IsMatch(spec.Src), "src 不是 file:line 形：" + spec.Src);
            }
        }

        [Fact]
        public void Elements_PanelsReferToCatalogPanels()
        {
            var panelKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (UiProbePanelSpec spec in UiProbeCatalog.Panels) panelKeys.Add(spec.Key);
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                Assert.True(panelKeys.Contains(spec.Panel), "元素挂在不存在的面板：" + spec.Panel);
            }
            // 别名键的条目归属必须走目标键（upgradealert 解析到 alert ⇒ 两者条目集合同源，MAJ-10）。
            Assert.Single(UiProbeCatalog.ElementsOf("alert"));
            Assert.Equal(UiProbeCatalog.ElementsOf("alert").Count, UiProbeCatalog.ElementsOf("upgradealert").Count);
        }

        // ============================================================================================
        // 十、reason 表（6 例）：数量 / 唯一 / 形 / absent 族 / bad_el 与 family_overflow 互斥 / 字面集
        // ============================================================================================

        [Fact]
        public void ReasonTable_HasEighteenEntries()
        {
            // 波 2 §6.3：+ absent_feature_off（元素级第六成因，新函数 ResolveElementAbsent 使用；波 1 五成因不动）。
            Assert.Equal(18, UiProbeRules.ReasonTable.Count);
            Assert.Contains(UiProbeRules.ReasonAbsentFeatureOff, UiProbeRules.ReasonTable);
        }

        [Fact]
        public void ReasonTable_HasNoDuplicateValue()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string reason in UiProbeRules.ReasonTable)
            {
                Assert.True(seen.Add(reason), "重复 reason：" + reason);
            }
        }

        [Fact]
        public void ReasonTable_TokensAreLowercaseSnakeCaseWithoutCjk()
        {
            foreach (string reason in UiProbeRules.ReasonTable)
            {
                Assert.False(string.IsNullOrEmpty(reason));
                foreach (char c in reason)
                {
                    bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                    Assert.True(ok, "非法 reason 字符：" + reason);
                }
                Assert.False(reason.StartsWith("_", StringComparison.Ordinal));
                Assert.False(reason.EndsWith("_", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void ReasonTable_HasSixAbsentTokens()
        {
            // 波 2 §6.3：面板级五成因不变（ResolveAbsent 32 例穷举原封不动）+ 元素级 absent_feature_off 共 6 个 absent_*。
            int absent = 0;
            foreach (string reason in UiProbeRules.ReasonTable)
            {
                if (reason.StartsWith("absent_", StringComparison.Ordinal)) absent++;
            }
            Assert.Equal(6, absent);
        }

        [Fact]
        public void ReasonTable_BadElAndFamilyOverflowAreMutuallyExclusive()
        {
            Assert.NotEqual(UiProbeRules.ReasonBadEl, UiProbeRules.ReasonFamilyOverflow);
            Assert.Contains(UiProbeRules.ReasonBadEl, UiProbeRules.ReasonTable);
            Assert.Contains(UiProbeRules.ReasonFamilyOverflow, UiProbeRules.ReasonTable);
            // 越界语义唯一归 family_overflow：表里不允许再出现第二个 overflow token
            int overflow = 0;
            foreach (string reason in UiProbeRules.ReasonTable)
            {
                if (reason.Contains("overflow")) overflow++;
            }
            Assert.Equal(1, overflow);
        }

        [Fact]
        public void ReasonTable_MatchesTheSpecLiteralSet()
        {
            Assert.Equal(
                new[]
                {
                    "bad_sub", "bad_args", "bad_panel", "bad_el", "bad_path",
                    "path_not_found", "path_ambiguous", "no_player",
                    "absent_cfg_off", "absent_not_built", "absent_build_failed",
                    "absent_scene_not_ready", "absent_stale_ref", "absent_feature_off",
                    "cat_mismatch", "no_raycaster", "family_overflow", "usage",
                },
                UiProbeRules.ReasonTable);
        }

        // ============================================================================================
        // 十点五、波 2 W2-F：Core 行为例 6 条（规格 §8.1 #6-#11；数链 +6）
        // ============================================================================================

        [Fact]
        public void ResolveVerdict_EnabledConditionalSkipsInteractable()
        {
            // §6.1 定稿：enabled_conditional ⇒ interactable 双向都不判（禁用是合法业务态），仍判 act/chains/gate。
            UiProbeRules.UiProbeEnableRule cond = UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabledConditional);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Conditional, cond);
            Assert.Equal(UiProbeRules.UiProbeEnableRule.Enabled, UiProbeRules.EnableRuleFor(UiProbeCatalog.ExpectEnabled));
            // interactable=0 / 1 两向都 ok（不判）
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, true, false,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false, cond));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, true, true,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false, cond));
            // act=0 且无证据仍 bad（不判 interactable ≠ 不判 act）
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, false, false,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false, cond));
            // 对照：默认 Enabled 下 interactable=0 是 bad（白名单只对登记键生效）
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, true, false,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false));
            // 不判 interactable 也不跳过 chains / gate 两道检查
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, true, false,
                "none", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false, cond));
        }

        [Fact]
        public void ResolveVerdict_RealButtonConditionalVisibleEvidence()
        {
            // §6.2 定稿（MAJ-7）：RealButton/RealSlot 末行 `return act || conditionalHidden`——同输入下有证据 ok、无证据 bad。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, false, true,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, false, true,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false));
            // 证据不绕过前四道检查：chains 缺 A 仍 bad、gate=off 仍 ok（门禁语义独立）。
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, false, true,
                "none", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, true));
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(UiProbeCategory.RealButton, false, true,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, false, false));
            // RealTab 同型证据化（MAJ-3）：隐藏槽 act=0 且 interactable 停旧值（false）⇒ ok；无证据则按惯例比对判 bad。
            Assert.Equal(UiProbeRules.VerdictOk, UiProbeRules.ResolveVerdict(UiProbeCategory.RealTab, false, false,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, true));
            Assert.Equal(UiProbeRules.VerdictBad, UiProbeRules.ResolveVerdict(UiProbeCategory.RealTab, false, false,
                "A", true, false, UiProbeRules.UiProbeTabRule.TabSelected, true, false));
        }

        [Fact]
        public void ResolveElementAbsent_FeatureOffYieldsToken()
        {
            // §6.3 第六成因：面板健康 + G 条目 + 区段确实未启用 ⇒ 合法缺失 absent_feature_off。
            Assert.Equal(UiProbeRules.ReasonAbsentFeatureOff,
                UiProbeRules.ResolveElementAbsent(ProbeFormatRules.NoneToken, true, true, false));
            Assert.NotEqual(UiProbeRules.ReasonAbsentNotBuilt,
                UiProbeRules.ResolveElementAbsent(ProbeFormatRules.NoneToken, true, true, false));
            // 在场恒 none（成因函数不参与「在场」判定）
            Assert.Equal(ProbeFormatRules.NoneToken, UiProbeRules.ResolveElementAbsent(
                UiProbeRules.ReasonAbsentCfgOff, true, true, true));
            // 新常量进 reason 表（ReasonTable 18 的单点登记）
            Assert.Contains(UiProbeRules.ReasonAbsentFeatureOff, UiProbeRules.ReasonTable);
        }

        [Fact]
        public void ResolveElementAbsent_PanelCauseWinsAndMissingIsNotBuilt()
        {
            // 面板成因优先继承（禁把面板级五成因改写成元素级结论）
            Assert.Equal(UiProbeRules.ReasonAbsentCfgOff,
                UiProbeRules.ResolveElementAbsent(UiProbeRules.ReasonAbsentCfgOff, true, true, false));
            Assert.Equal(UiProbeRules.ReasonAbsentSceneNotReady,
                UiProbeRules.ResolveElementAbsent(UiProbeRules.ReasonAbsentSceneNotReady, false, false, false));
            // 面板健康 + 缺元素：featureOff=false ⇒ absent_not_built（真异常，有牙）；
            // 非 G 条目即使 featureOff=true 也不合法（禁 G 当「一切缺失都合法」黑洞）。
            Assert.Equal(UiProbeRules.ReasonAbsentNotBuilt,
                UiProbeRules.ResolveElementAbsent(ProbeFormatRules.NoneToken, true, false, false));
            Assert.Equal(UiProbeRules.ReasonAbsentNotBuilt,
                UiProbeRules.ResolveElementAbsent(ProbeFormatRules.NoneToken, false, true, false));
        }

        [Fact]
        public void FamilyCount_RuntimeUsesHostCount()
        {
            // §2.2 三参形：运行族基数只来自宿主报数（hostCount<0 ⇒ 0，禁回落目录 spec.Count）。
            Assert.Equal(UiProbeCountKind.Runtime, UiProbeCatalog.FamilyCountKind("forge.template"));
            Assert.Equal(0, UiProbeCatalog.FamilyCount("forge.template", 0));
            Assert.Equal(5, UiProbeCatalog.FamilyCount("forge.template", 0, 5));
            // MAJ-5：el 越界判据必须吃宿主报数（否则运行族恒 family_overflow）。
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("forge.template", 0, 0));
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("forge.template", 0, 0, 5));
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("forge.template", 4, 0, 5));
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("forge.template", 5, 0, 5));
            Assert.Equal(4, UiProbeCatalog.FamilyIndexMax("forge.template", 0, 5));   // 与越界判据同源（max= 回显）
            // 另外两类不受宿主报数影响：常量族读目录 Count、cfg 驱动族读 configuredMax。
            Assert.Equal(9, UiProbeCatalog.FamilyCount("forge.cat", 0, 5));
            Assert.Equal(9, UiProbeCatalog.FamilyCount("hud.slot", 9, 5));
            // 1 基族 + 宿主报数：hud.quick 报 6 ⇒ 合法域 [1,6]。
            Assert.True(UiProbeCatalog.IsFamilyIndexInRange("hud.quick", 1, 6, 6));
            Assert.False(UiProbeCatalog.IsFamilyIndexInRange("hud.quick", 0, 6, 6));
        }

        [Fact]
        public void FamilyCount_RuntimeUnknownIsZero()
        {
            // hostCount=-1（未报/未建）⇒ 0；未知族 ⇒ 0；两参形保持波 1 契约（运行族按未建处理）。
            Assert.Equal(0, UiProbeCatalog.FamilyCount("forge.template", 0, -1));
            Assert.Equal(0, UiProbeCatalog.FamilyCount("forge.nosuchfamily", 0, 5));
            Assert.Equal(UiProbeCountKind.Constant, UiProbeCatalog.FamilyCountKind("forge.nosuchfamily"));
            // 运行族目录 Count 恒 0（§6.4 X-1）：47 族逐条核 + hostCount=-1 时越界判据仍报 overflow（不静默放行）。
            int runtimeFamilies = 0;
            foreach (UiProbeElementSpec spec in UiProbeCatalog.Elements)
            {
                if (!spec.IsFamily || spec.Presence != UiProbePresence.RuntimeFamily) continue;
                runtimeFamilies++;
                Assert.Equal(0, spec.Count);
                Assert.Null(spec.CountFrom);
                Assert.Equal(0, UiProbeCatalog.FamilyCount(spec.Family, 0));
                Assert.False(UiProbeCatalog.IsFamilyIndexInRange(spec.Family, spec.IndexBase, 0));
            }
            // 数值配置批 b：积分平衡页 9 运行族 ⇒ 49 → 58；批 C P3a 退役 forge.split{i} ⇒ 58 → 57；
            // 批 C P3b 19 编辑器归位退役 20 运行族 ⇒ 57 − 20 = 37；批 C P3c 撤专家 raw 再退役 6 ⇒ 31。
            // [规格同步 · 2026-12-23 成长路线B4] +4 运行族 ⇒ 35。
            // [规格同步 · 2026-12-27 forge-audit] +1 运行族（admin.audit.row）⇒ 36。
            Assert.Equal(36, runtimeFamilies);
            // 常量族不吃 hostCount（-1 也按目录 Count 展开）
            Assert.Equal(16, UiProbeCatalog.FamilyCount("prespicker.cat", 0, -1));
        }

        // ============================================================================================
        // 十一、helper（读源码文本仅用于 G9 的 UiModalIds 常量名对账 + W2-F 的 M33/M35 文本变异）
        // ============================================================================================

        /// <summary>目录源码文本里「带 enabled_conditional 的键/族名」集合（族取去 {i} 名；M33 的检出面）。</summary>
        private static HashSet<string> ConditionalKeysFromCatalogText(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            Match m = Regex.Match(text, "Add(?:Fixed|Family)\\(list,([^;]*?)\\);");
            while (m.Success)
            {
                string body = m.Groups[1].Value;
                if (body.Contains("ExpectEnabledConditional"))
                {
                    Match key = Regex.Match(body, "\"([^\"]+)\"");
                    Assert.True(key.Success, "目录调用里取不到键名字面量");
                    set.Add(key.Groups[1].Value.Replace("{i}", string.Empty));
                }
                m = m.NextMatch();
            }
            return set;
        }

        /// <summary>目录源码文本里「运行族却写了非 0 Count」的条数（M35 的检出面；§6.4 X-1）。</summary>
        private static int RuntimeFamiliesWithHardcodedCount(string text)
        {
            int bad = 0;
            Match m = Regex.Match(text, "AddFamily\\(list,([^;]*?)\\);");
            while (m.Success)
            {
                string body = m.Groups[1].Value;
                if (body.Contains("UiProbePresence.RuntimeFamily"))
                {
                    Match count = Regex.Match(body, "null,\\s*(\\d+),\\s*false");
                    Assert.True(count.Success, "运行族实参形不符（countFrom=null, count, cfgDriven）");
                    if (int.Parse(count.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) != 0) bad++;
                }
                m = m.NextMatch();
            }
            return bad;
        }

        /// <summary>目录文本变异（M33/M35）：副本上做字符串替换，命中数必须恰 1（禁静默空变异）。</summary>
        private static string CatalogMutateOnce(string text, string from, string to)
        {
            int at = text.IndexOf(from, StringComparison.Ordinal);
            Assert.True(at >= 0, "目录变异锚未命中：" + from);
            Assert.Equal(at, text.LastIndexOf(from, StringComparison.Ordinal));
            return text.Replace(from, to);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
