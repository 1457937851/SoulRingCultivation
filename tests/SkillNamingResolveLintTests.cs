using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-12b2（12 单 b2 片）：
    /// 1) G5 描述：自定义技 Resolve 的名字/流派/描述/冷却/耗魂全部取定义库，缺失回落占位（IsFallback）不猜槽位；
    /// 2) 范围 7：自定义定义写基线形态 skill_id → lint 红（只对「自定义库口径」生效，缺省不变）；
    /// 3) 观察 B：已学门身份键 skill_id 优先、名字/改名别名兜底，同名不同 id 要能被识别成「需诊断」；
    /// 4) 宿主接线源码锁（加载点登记显示条目 / 异常清三件 / 工坊 lint 门先后顺序 / #1 常量单源）。
    /// 纯核心层测试：不引 Unity / BepInEx；宿主侧接线用源码锁钉（同仓既有做法）。
    /// </summary>
    // M8-17：MaxRings 参数化测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots 静态注入点，
    // 本类（源码锁 Equal(9)）同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class SkillNamingResolveLintTests
    {
        // 基线 W01 池：槽位 1/2/3 —— 自定义技故意用 Slot=2，验证「不会被按槽位错显成基线技」
        private const string BaselineSlot1 = "甲技";
        private const string BaselineSlot2 = "乙技";
        private const string BaselineSlot3 = "丙技";

        // ============================================================================================
        // 一、G5：自定义定义被 Resolve 命中（名字/流派/描述/冷却/耗魂/别名前缀）
        // ============================================================================================

        [Fact]
        public void Resolve_CustomDef_TakesEverythingFromDefinitionLibrary()
        {
            var catalog = BaselineCatalog();
            var def = CustomDef();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(def) });

            var r = catalog.Resolve(CustomRecord(slot: 2));

            Assert.False(r.IsFallback);
            Assert.Equal("dd_custom_fire", r.SkillId);
            Assert.Equal("烈焰新星", r.Name);        // 名字来自定义库，不是基线同槽「乙技」
            Assert.Equal("强攻", r.School);          // 流派来自定义库（旧链 fallback 为空，角色页没流派行）
            Assert.Equal(8f, r.Cd);                  // 冷却取定义，不是基线同槽的 20
            Assert.Equal(12f, r.Spirit);             // 耗魂取定义，不是基线同槽的 99
            Assert.Equal(2.5f, r.DmgScale);
            Assert.NotEqual(BaselineSlot2, r.Name);  // 关键：绝不按槽位猜成基线技（G2 同口径）
        }

        [Fact]
        public void Resolve_CustomDef_DescriptionMatchesForgePreview()
        {
            // 「自动描述接入」的单源锁：角色页描述 == 编辑器预览描述（同一个 SkillForgeDescription.Resolve 口径）
            var catalog = BaselineCatalog();
            var def = CustomDef();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(def) });

            var r = catalog.Resolve(CustomRecord(slot: 2));

            string preview = SkillForgeDescription.Resolve(def);
            Assert.False(string.IsNullOrEmpty(preview));
            Assert.Equal(preview, r.DisplayDesc);
            Assert.Equal(preview, r.EffectText); // 自定义定义没有 presentation 行 ⇒ effect_text 与描述同源
        }

        [Fact]
        public void Resolve_CustomDef_ManualDesc_WinsOverAuto()
        {
            var catalog = BaselineCatalog();
            var def = CustomDef(descAuto: false, displayDesc: "手改描述：命中后灼烧 3 秒");
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(def) });

            var r = catalog.Resolve(CustomRecord(slot: 2));
            Assert.Equal("手改描述：命中后灼烧 3 秒", r.DisplayDesc);
        }

        [Fact]
        public void Resolve_CustomDef_KeepsAffixPrefixOnDisplayName()
        {
            // 命名管线：词缀前缀（存档字段）× 定义库名字；HUD/角色页显示 DisplayName
            var catalog = BaselineCatalog();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(CustomDef()) });

            var record = CustomRecord(slot: 2);
            record.Prefix = "烈焰·";
            var r = catalog.Resolve(record);

            Assert.Equal("烈焰·", r.Prefix);
            Assert.Equal("烈焰·烈焰新星", r.DisplayName);
        }

        [Fact]
        public void Resolve_UnregisteredCustomId_FallsBackWithoutSlotGuess()
        {
            // 定义已删（会话集合里也没有）：必须回落占位（IsFallback），绝不能被「按槽位回落」改写成基线乙技
            var catalog = BaselineCatalog();

            var r = catalog.Resolve(CustomRecord(slot: 2, skillId: "dd_custom_gone"));

            Assert.True(r.IsFallback);
            Assert.Equal("dd_custom_gone", r.SkillId);
            Assert.Equal("烈焰新星", r.Name);                     // 记录里存的名字原样透传
            Assert.Equal(SkillCatalog.FallbackCd, r.Cd);          // 占位数值，不是基线同槽的 20
            Assert.NotEqual(BaselineSlot2, r.Name);
        }

        [Fact]
        public void Resolve_BaselineRecord_SlotFallbackStillWorks()
        {
            // 缺省 = 旧行为：基线技名字对不上时仍按槽位回找（工单 09 改名兜底），一个字节都不许变
            var catalog = BaselineCatalog();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(CustomDef()) });

            var r = catalog.Resolve(new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "W01_A02",
                Name = "改过名的乙技",
                Type = "active",
                Slot = 2,
                Order = 1
            });

            Assert.False(r.IsFallback);
            Assert.Equal(BaselineSlot2, r.Name);
            Assert.Equal(20f, r.Cd);
            Assert.Equal(99f, r.Spirit);
        }

        [Fact]
        public void Resolve_BaselinePoolsStayIntact_AfterCustomRegistration()
        {
            var catalog = BaselineCatalog();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(CustomDef()) });

            var r = catalog.Resolve(new SkillRefRecord { WuhunId = "W01", SkillId = "W01_A02", Type = "active", Slot = 2, Order = 1 });
            Assert.Equal(BaselineSlot2, r.Name);
            Assert.False(r.IsFallback);
        }

        [Fact]
        public void RegisterCustomDefs_NullClear_LeavesNoResidue()
        {
            // 与 O-2 同口径：定义库清空后不得残留上一轮的自定义定义
            var catalog = BaselineCatalog();
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(CustomDef()) });
            Assert.Equal(1, catalog.CustomDefCount);

            catalog.RegisterCustomDefs(null);

            Assert.Equal(0, catalog.CustomDefCount);
            var r = catalog.Resolve(CustomRecord(slot: 2));
            Assert.True(r.IsFallback);
        }

        [Fact]
        public void CustomDefLookup_NormalizableKeyKeepsAliasLookup()
        {
            // 12b2-r2（gate-12b2 O-2）：热路径早退不能把「规范回查」一起砍掉——
            // 登记表里若还有可归一化的 key，别的写法仍要能命中（生产口径下这类 key 已被形态门拒收，
            // 但登记表是公开入口，不能靠上游自觉）。
            var catalog = BaselineCatalog();
            var def = CustomDef();
            def.SkillId = "W01_A01";
            catalog.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(def) });

            SkillDefData hit;
            Assert.True(catalog.TryGetCustomDef("W01_A01", out hit));       // 精确命中
            Assert.True(catalog.TryGetCustomDef("W01_active_1", out hit)); // 归一化后命中同一条目
            Assert.Equal("W01_A01", hit.SkillId);

            // 认不出的 dd_custom_* key 不会因此丢掉「两端空白仍认」的旧行为（早退条件里留了这个口子）
            var catalog2 = BaselineCatalog();
            catalog2.RegisterCustomDefs(new[] { SkillCatalog.CreateCustomDefData(CustomDef()) });
            Assert.True(catalog2.TryGetCustomDef(" dd_custom_fire ", out hit));
            Assert.Equal("dd_custom_fire", hit.SkillId);
            Assert.False(catalog2.TryGetCustomDef("dd_custom_gone", out hit));
        }

        // ============================================================================================
        // 二、范围 7：基线形态 skill_id 的 lint 红（治理档口径 LintOptions(RuntimeLimits)）+ 注册表门
        // ============================================================================================

        [Fact]
        public void Lint_GovernanceOptions_BaselineShapeId_IsRed()
        {
            var def = ValidActive();
            def.SkillId = "W01_A03"; // 会被 SkillIdFormat.Normalize 归一化 = 与基线撞形

            var report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));

            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.False(report.CanSave);
            Assert.Contains("dd_custom_", issue.Suggestion);
        }

        [Fact]
        public void Lint_GovernanceOptions_LegacyStyleId_IsRed()
        {
            // 12b2-r2（gate-12b2 O-1）：判据放宽到「能被归一化」——旧写法同样会被 Normalize 改写成基线 id，
            // 只认规范形态会漏掉它（定义删后读档归一化会把它改写成同槽基线技）。
            var def = ValidActive();
            def.SkillId = "w01_active_1";

            var report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            var issue = Assert.Single(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.False(report.CanSave);
            // 诊断要告诉玩家「会被改成什么」，否则他看不出这串 id 哪里像基线
            Assert.Contains(SkillIdFormat.NormalizeStrict("w01_active_1"), issue.Message);
            Assert.Contains("dd_custom_", issue.Suggestion);

            // 缺省 = 旧行为：基线定义本来就用这些写法（505 行 lint 恒绿是既有契约）
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape);
        }

        [Fact]
        public void Lint_DefaultOptions_BaselineShapeId_NotFlagged()
        {
            // 缺省 = 旧行为：基线定义本来就用这种 id（505 行 lint 恒绿是既有契约）
            var def = ValidActive();
            def.SkillId = "W01_A03";

            var report = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape);
        }

        [Theory]
        [InlineData("dd_custom_fire")]
        [InlineData("CUST_R6")]
        [InlineData("test_my_skill")]
        public void Lint_GovernanceOptions_NonBaselineId_NoShapeRed(string skillId)
        {
            var def = ValidActive();
            def.SkillId = skillId;

            var report = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RSkillIdBaselineShape);
        }

        [Fact]
        public void Lint_CustomLibraryConstant_Removed_NoResurrection()
        {
            // P1-4/R3 销账收口：SkillDefLintOptions.CustomLibrary 常量已删（生产三处 + 测试 5 处改 LintOptions(RuntimeLimits) 单源）；
            // 扫 src/ 禁再出现声明与点号用法（注释里提旧名不拦，防回潮锁真实引用与重声明）。
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string relative = file.Substring(srcRoot.Length + 1).Replace('\\', '/');
                string body = ReadSource("src/" + relative);
                Assert.False(body.Contains("SkillDefLintOptions.CustomLibrary"),
                    "已删常量的点号用法在 " + relative + " 死灰复燃");
                Assert.False(body.Contains("SkillDefLintOptions CustomLibrary ="),
                    "已删常量的重声明在 " + relative + " 死灰复燃");
            }
        }

        [Fact]
        public void Registry_BaselineShapeCustomId_RejectedWithHumanDiagnostic()
        {
            var def = ValidActive();
            def.SkillId = "W01_A03";

            var result = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Empty(result.Entries);
            Assert.Empty(result.DisplayDefs);
            Assert.Equal(1, result.SkippedCount);
            string diag = Assert.Single(result.Diagnostics);
            Assert.Contains("基线形态", diag);
            Assert.Contains("dd_custom_", diag);
        }

        [Fact]
        public void Registry_DisplayDefs_OnlyAcceptedDefinitions()
        {
            var good = ValidActive();
            good.SkillId = "dd_custom_ok";
            good.Name = "好定义";
            var bad = ValidActive();
            bad.SkillId = "W01_A03";

            var result = SkillCustomGrantRegistry.Build(new[] { good, bad });

            Assert.Single(result.Entries);
            var display = Assert.Single(result.DisplayDefs);
            Assert.Equal("dd_custom_ok", display.SkillId);
            Assert.Equal("好定义", display.Name);
        }

        [Fact]
        public void Registry_DisplayDefs_CarryAutoDescription()
        {
            var def = ValidActive();
            def.SkillId = "dd_custom_desc";
            def.DescAuto = true;
            def.DisplayDesc = "";
            def.Cd = 8f;         // 无效果块时也有可描述内容（冷却/消耗行）
            def.CostSpirit = 12f;

            var result = SkillCustomGrantRegistry.Build(new[] { def });

            var display = Assert.Single(result.DisplayDefs);
            Assert.Equal(SkillForgeDescription.Resolve(def), display.DisplayDesc);
            Assert.False(string.IsNullOrEmpty(display.DisplayDesc));
        }

        // ============================================================================================
        // 三、观察 B：已学门身份键（id 优先、名字别名兜底、同名不同 id 需诊断）
        // ============================================================================================

        [Fact]
        public void LearnedGate_IdBeatsName()
        {
            var learned = new List<LearnedSkillKey>
            {
                new LearnedSkillKey { SkillId = "CUST_A", Name = "剑气斩" }
            };

            // 同 id 不同名：仍算已学（身份键优先，名字只是显示）
            Assert.Equal(LearnedGateOutcome.LearnedById,
                SkillLearnedGate.Classify(Entry("CUST_A", "另一个名字"), learned));
        }

        [Fact]
        public void LearnedGate_SameNameDifferentId_IsFlaggedForDiagnostic()
        {
            var learned = new List<LearnedSkillKey>
            {
                new LearnedSkillKey { SkillId = "CUST_A", Name = "剑气斩" }
            };

            Assert.Equal(LearnedGateOutcome.LearnedByNameDifferentId,
                SkillLearnedGate.Classify(Entry("CUST_B", "剑气斩"), learned));
        }

        [Fact]
        public void LearnedGate_DifferentNameDifferentId_IsNew()
        {
            var learned = new List<LearnedSkillKey>
            {
                new LearnedSkillKey { SkillId = "CUST_A", Name = "剑气斩" }
            };

            Assert.Equal(LearnedGateOutcome.New, SkillLearnedGate.Classify(Entry("CUST_B", "烈焰新星"), learned));
        }

        [Fact]
        public void LearnedGate_AliasName_LegacyIdFormat_StillLearned()
        {
            // 改名兜底：老存档存旧名 + 旧口径 id。名字命中即算已学；
            // id 形式不同会被标成「需诊断」态，但宿主只在自定义参与时出日志（旧口径 id 不刷屏）。
            var learned = new List<LearnedSkillKey>
            {
                new LearnedSkillKey { SkillId = "W01_active_2", Name = "旧乙技", AliasName = "乙技" }
            };

            var outcome = SkillLearnedGate.Classify(Entry("W01_A02", "乙技"), learned);
            Assert.NotEqual(LearnedGateOutcome.New, outcome);
            Assert.Equal(LearnedGateOutcome.LearnedByNameDifferentId, outcome);
        }

        [Fact]
        public void LearnedGate_LegacyRecordWithoutId_MatchesByName()
        {
            // 旧档记录没写 skill_id：名字兜底，且不算「不同 id」（否则每次都要诊断）
            var learned = new List<LearnedSkillKey>
            {
                new LearnedSkillKey { SkillId = "", Name = "剑气斩" }
            };

            Assert.Equal(LearnedGateOutcome.LearnedByName, SkillLearnedGate.Classify(Entry("W01_A01", "剑气斩"), learned));
        }

        [Fact]
        public void LearnedGate_EmptyInputs_ReturnsNew()
        {
            Assert.Equal(LearnedGateOutcome.New, SkillLearnedGate.Classify(null, new List<LearnedSkillKey>()));
            Assert.Equal(LearnedGateOutcome.New, SkillLearnedGate.Classify(Entry("CUST_A", "甲"), null));
        }

        // ============================================================================================
        // 四、宿主接线源码锁（防「写了没人调」/ 顺序类缺陷）
        // ============================================================================================

        [Fact]
        public void SourceLock_LearnedGate_BothGrantSitesUseIdFirst()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");

            // 两处授予路径（主授予 + Reroll 补发）都走同一判据，且旧的名字判定已彻底退休
            Assert.Equal(2, CountOccurrences(skillSystem, "var isLearned = new Func<SkillGrantEntry, bool>(d => IsLearnedEntry(learnedKeys, d));"));
            Assert.DoesNotContain("HasSkill(learned, d.Name)", skillSystem);
            Assert.DoesNotContain("private static bool HasSkill(", skillSystem);
            // 诊断去重（N1：不静默也不刷屏）
            Assert.Contains("LogCustomDiagnostic(\"[Grant] 已学门按名字拦截：", skillSystem);
        }

        [Fact]
        public void SourceLock_LoadPoint_RegistersDisplayDefs()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");

            int loadIdx = skillSystem.IndexOf("private static SkillCustomRegistryResult LoadCustomDefinitions()", StringComparison.Ordinal);
            Assert.True(loadIdx > 0);
            // 先确保基线目录已建（否则登记会落进 Catalog.Empty 而丢失）
            int ensureIdx = skillSystem.IndexOf("EnsureLoaded();", loadIdx, StringComparison.Ordinal);
            int loadAllIdx = skillSystem.IndexOf("SkillForgeLibraryStore.LoadAll()", loadIdx, StringComparison.Ordinal);
            Assert.True(ensureIdx > loadIdx && loadAllIdx > ensureIdx, "登记前必须先 EnsureLoaded（否则落进 Catalog.Empty）");
            // G5：同一批定义登记为显示来源
            Assert.Contains("Catalog.RegisterCustomDefs(built.DisplayDefs);", skillSystem);
        }

        [Fact]
        public void SourceLock_G5_CatchAndEmptyBranchClearEveryResidue()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");

            // 空库分支：id / 哈希 / 计划 / 显示条目四件全清（O-2 同口径）
            int emptyIdx = skillSystem.IndexOf("if (defs == null || defs.Count == 0)", StringComparison.Ordinal);
            int builtIdx = skillSystem.IndexOf("var built = SkillCustomGrantRegistry.Build(defs);", emptyIdx, StringComparison.Ordinal);
            Assert.True(emptyIdx > 0 && builtIdx > emptyIdx);
            string emptyBranch = skillSystem.Substring(emptyIdx, builtIdx - emptyIdx);
            Assert.Contains("s_customSkillIds.Clear();", emptyBranch);
            Assert.Contains("s_customHashes.Clear();", emptyBranch);
            Assert.Contains("SkillPrimitiveRunner.ClearAdditionalPlans();", emptyBranch);
            Assert.Contains("Catalog.RegisterCustomDefs(null);", emptyBranch);

            // 观察 G：异常分支同样不得残留（与 O-2 同口径）
            int catchIdx = skillSystem.IndexOf("catch (Exception e)", emptyIdx, StringComparison.Ordinal);
            int catchEnd = skillSystem.IndexOf("private static void LogCustomDiagnostic", catchIdx, StringComparison.Ordinal);
            Assert.True(catchIdx > 0 && catchEnd > catchIdx);
            string catchBranch = skillSystem.Substring(catchIdx, catchEnd - catchIdx);
            Assert.Contains("s_customSkillIds.Clear();", catchBranch);
            Assert.Contains("s_customHashes.Clear();", catchBranch);
            Assert.Contains("SkillPrimitiveRunner.ClearAdditionalPlans();", catchBranch);
            Assert.Contains("Catalog.RegisterCustomDefs(null);", catchBranch);
        }

        [Fact]
        public void SourceLock_G7_ForgePanelLintGateBeforeWrap()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");

            int loadIdx = panel.IndexOf("private static void LoadSavedCustoms()", StringComparison.Ordinal);
            int noteIdx = panel.IndexOf("private static void NoteSkippedLibraryDef(", loadIdx, StringComparison.Ordinal);
            Assert.True(loadIdx > 0 && noteIdx > loadIdx);
            string body = panel.Substring(loadIdx, noteIdx - loadIdx);

            int lintIdx = body.IndexOf("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", StringComparison.Ordinal);
            int wrapIdx = body.IndexOf("SkillForgeEditing.WrapCustomForCatalog(def, existing, out error)", StringComparison.Ordinal);
            Assert.True(lintIdx > 0, "LoadSavedCustoms 必须先过 lint 门（G7）");
            Assert.True(wrapIdx > lintIdx, "lint 门要排在 WrapCustomForCatalog 之前");
            Assert.Contains("NoteSkippedLibraryDef(def, lint);", body); // 红跳过 + 人话日志（不静默）
        }

        [Fact]
        public void SourceLock_SaveToLibrary_CustomGateBeforeStoreSave()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");

            int saveIdx = panel.IndexOf("private static void OnSaveToLibrary()", StringComparison.Ordinal);
            int nextIdx = panel.IndexOf("private static void OnToggleDescAuto()", saveIdx, StringComparison.Ordinal);
            Assert.True(saveIdx > 0 && nextIdx > saveIdx);
            string body = panel.Substring(saveIdx, nextIdx - saveIdx);

            int gateIdx = body.IndexOf("SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits))", StringComparison.Ordinal);
            int storeIdx = body.IndexOf("SkillForgeLibraryStore.Save(def)", StringComparison.Ordinal);
            Assert.True(gateIdx > 0 && storeIdx > gateIdx, "写盘前必须先过自定义库口径 lint 门（范围 7 防写入）");
        }

        [Fact]
        public void SourceLock_SingleSource_TypeConstantsAndSlotCap()
        {
            string catalog = ReadSource("src/Core/SkillCatalog.cs");
            string skillSystem = ReadSource("src/SkillSystem.cs");

            // 类型串只有一套真源（SkillIdFormat）：别名类里不再各写一份字面量
            Assert.DoesNotContain("const string TypeActive = \"active\"", catalog);
            Assert.DoesNotContain("const string TypePassive = \"passive\"", catalog);
            Assert.DoesNotContain("\"active\"", skillSystem);
            Assert.DoesNotContain("\"passive\"", skillSystem);

            // 魂技位上限只认 SkillSlotRules.MaxSlots（旧名字保留给 ConsoleCommands 调用点；M8-17 参数化后为访问器）
            Assert.Contains("public static int MaxSkills { get { return SkillSlotRules.MaxSlots; } }", skillSystem);
            Assert.Equal(9, SkillSlotRules.MaxSlots);
        }

        [Fact]
        public void SourceLock_MaxRingsRefreshBounds_MinOfActiveMaxSlotsAndBuiltArrays()
        {
            // M8-17 G1 源码锁：Unity 层槽位数组是构建期定长（启动时 MaxSlots），刷新循环必须取
            // min(活动 MaxSlots, 数组长度) 上界——shrink 隐藏陈旧格、grow 不越界。
            // 若有人把刷新循环改回「直接读活动 MaxSlots 循环到构建数组下标」或反过来，这里会红。
            string hud = ReadSource("src/DouluoHud.cs");
            string boneView = ReadSource("src/CraftingTabBoneView.cs");
            string appearanceView = ReadSource("src/CraftingTabAppearanceView.cs");

            Assert.Contains("int renderable = SkillSlotRules.RenderableSlots(slotBg.Length);", hud);
            // T4′（J10）：技能页魂环档案整块撤除 ⇒ s_skills.RingRows 数组随 RefreshRingArchive 一并删除，
            // 原 RingRows 断言无对应数组可锁；同一判据（固定数组刷新上界 = min(活动 MaxSlots, 数组长度)）
            // 由下方 SlotCards / DetailCards（原竖表 SkillRows 迁入 9 详情卡数组）两条接管，强度不降。
            Assert.Contains("int renderable = SkillSlotRules.RenderableSlots(s_skills.SlotCards.Length);", boneView);
            Assert.Contains("int renderable = SkillSlotRules.RenderableSlots(s_skills.DetailCards.Length);", boneView);
            Assert.Contains("int renderable = SkillSlotRules.RenderableSlots(_ringPreviewSlots.Length);", appearanceView);
            // shrink 后陈旧格必须逐帧隐藏（HUD 真六格，不残留 7/8/9 格画面）——锁隐藏段真实文本
            // （DouluoHud.cs 中各自唯一命中；笼统的 "gameObject.SetActive(false)" 有 13 处命中属虚锁，不可用）
            Assert.Contains("for (int i = renderable; i < slotBg.Length; i++)", hud);
            Assert.Contains("slotBorder[i].transform.parent.gameObject.SetActive(false);", hud);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 CustomDef(bool descAuto = true, string displayDesc = "")
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_fire",
                WuhunId = "W01",
                School = "强攻",
                Name = "烈焰新星",
                Slot = 2,
                DescAuto = descAuto,
                DisplayDesc = displayDesc,
                Cd = 8f,
                CostSpirit = 12f,
                DmgScale = 2.5f,
                Delivery = SkillDelivery.Instant,
                Targeting = SkillTargeting.Self
            };
        }

        private static SkillRefRecord CustomRecord(int slot, string skillId = "dd_custom_fire")
        {
            return new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = skillId,
                Name = "烈焰新星",
                Type = "active",
                Slot = slot,
                Order = 1,
                Prefix = ""
            };
        }

        private static SkillGrantEntry Entry(string skillId, string name)
        {
            return SkillGrantEntry.FromFields(skillId, "W01", "active", "强攻", name, 2, 1, 0, 1f);
        }

        private static SkillDefV3 ValidActive()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                CostSpirit = 10f, // 紧跟小批①：严·双必须红门（cd>0 且 有代价）⇒ 探针同时给 CD 5 与魂力 10
                Cd = 5f, // C 平衡批 C3：主动定义须有代价（探针统一 CD 5）
                SkillId = "CUST_TEST",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试技"
            };
        }

        /// <summary>基线 W01 三槽池（槽 1/2/3：甲/乙/丙，冷却 10/20/30，耗魂 11/99/33）。</summary>
        private static SkillCatalog BaselineCatalog()
        {
            var rows = new List<ActiveSkillRowV2>
            {
                Row("W01_A01", 1, BaselineSlot1, "10", "11"),
                Row("W01_A02", 2, BaselineSlot2, "20", "99"),
                Row("W01_A03", 3, BaselineSlot3, "30", "33")
            };
            return SkillCatalog.CreateFromV2Rows(rows, null, null, null, null);
        }

        // 走真实 CSV 解析（与运行时同一条链路），避免手搓 ActiveSkillRowV2 与解析口径漂移
        private static ActiveSkillRowV2 Row(string skillId, int slot, string name, string cd, string spirit)
        {
            string csv = string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                + string.Join("|", new[]
                {
                    skillId, "W01", slot.ToString(System.Globalization.CultureInfo.InvariantCulture), "强攻", name, "描述", "tpl",
                    cd, spirit, "0", "2.0",
                    "self", "", "instant", "", "damage:scale=1", ""
                }) + "\n";
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "test.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);
            return rows[0];
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
