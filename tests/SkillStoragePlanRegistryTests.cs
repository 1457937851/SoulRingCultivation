using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;
using AcquireRequest = DouluoDalu.SkillCustomGrantRegistry.SkillAcquireRequest;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-12b1（12 单 b1 片）：
    /// 1) dd_skills 存储扩展（定义引用哈希列 + 旧档向后兼容 + 读档定义缺失回落判定）；
    /// 2) G1 自定义执行计划注册（旁表查重/查询）；
    /// 3) G-1/O-2 定义库加载点（集合与计划同步填充、空库不残留）；
    /// 4) #6 身份键统一（补发去重按 skill_id，同名不同 id 不静默丢）；
    /// 5) O-1 降型后按 id 配对失败 -> 人话诊断。
    /// <para>
    /// 2026-12-08 现状注记：D1 补发已下线（洗练终态 = 普通武魂技能 0 条），本文件第四节那些
    /// <c>PlanRerollSupplement</c> 用例测的是「保留中的规则载体」而非线上路径，详见 MinYearFieldTests 类头注。
    /// </para>
    /// 纯核心层测试：不引 Unity / BepInEx；宿主侧接线用源码锁钉（同仓既有做法）。
    /// </summary>
    // M8-17：MaxRings 参数化测试会短暂改写 SkillSlotRules.ConfiguredMaxSlots 静态注入点，
    // 本类（读 MaxSlots 的槽位行为）同放 StaticRuntimeState collection 串行，杜绝跨类并行读到注入残留的假红窗口。
    [Collection("StaticRuntimeState")]
    public sealed class SkillStoragePlanRegistryTests
    {
        // 12b1 之前生产的「标准 10 列」技能记录（基线技/旧档都是这个形状）
        private const string LegacyRecord = "W01|W01_A01|剑气斩|active|1|1|30|fire|2|烈焰·";

        // ============================================================================================
        // 一、存储扩展：dd_skills 第 11 列（定义引用哈希）
        // ============================================================================================

        [Fact]
        public void LegacyRecord_Decode_HasNoDefHash()
        {
            var rec = SoulSaveCodec.DecodeSkillRecord(LegacyRecord);
            Assert.NotNull(rec);
            Assert.Equal("W01", rec.WuhunId);
            Assert.Equal("W01_A01", rec.SkillId);
            Assert.Equal("剑气斩", rec.Name);
            Assert.Equal("active", rec.Type);
            Assert.Equal(1, rec.Slot);
            Assert.Equal(1, rec.Order);
            Assert.Equal(30, rec.RingYear);
            Assert.Equal("fire", rec.Element);
            Assert.Equal(2, rec.AffixCount);
            Assert.Equal("烈焰·", rec.Prefix);
            // 旧档没有第 11 列 => 空串 = 不做定义引用校验（逐位等价旧行为）
            Assert.Equal("", rec.DefHash);
        }

        [Fact]
        public void LegacyRecord_Reencode_IsByteIdentical()
        {
            // 基线/旧档零变化：解码再编码必须一字不差（不许多出第 11 个 |）
            var rec = SoulSaveCodec.DecodeSkillRecord(LegacyRecord);
            Assert.Equal(LegacyRecord, SoulSaveCodec.EncodeSkillRecord(rec));
        }

        [Fact]
        public void CustomRecord_RoundTrip_PreservesDefHash()
        {
            var hash = new string('a', 64);
            var rec = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "dd_custom_fire",
                Name = "自定义火技",
                Type = "active",
                Slot = 3,
                Order = 2,
                RingYear = 12,
                Element = "fire",
                AffixCount = 1,
                Prefix = "烈焰·",
                DefHash = hash
            };
            string text = SoulSaveCodec.EncodeSkillRecord(rec);
            Assert.Contains("|" + hash, text);
            var back = SoulSaveCodec.DecodeSkillRecord(text);
            Assert.Equal("dd_custom_fire", back.SkillId);
            Assert.Equal(hash, back.DefHash);
            // 往返稳定
            Assert.Equal(text, SoulSaveCodec.EncodeSkillRecord(back));
        }

        [Fact]
        public void EncodeSkills_MixedLegacyAndCustom_LegacyKeepsTenFields()
        {
            var legacy = SoulSaveCodec.DecodeSkillRecord(LegacyRecord);
            var custom = new SkillRefRecord
            {
                WuhunId = "W01",
                SkillId = "dd_custom_x",
                Name = "自定义",
                Type = "active",
                Slot = 2,
                Order = 2,
                DefHash = new string('b', 64)
            };
            string text = SoulSaveCodec.EncodeSkills(new[] { legacy, custom });
            var parts = SoulSaveCodec.SplitRaw(text, ';');
            Assert.Equal(2, parts.Count);
            Assert.Equal(10, SoulSaveCodec.SplitRaw(parts[0], '|').Count);
            Assert.Equal(11, SoulSaveCodec.SplitRaw(parts[1], '|').Count);

            var decoded = SoulSaveCodec.DecodeSkills(text);
            Assert.Equal(2, decoded.Count);
            Assert.Equal("", decoded[0].DefHash);
            Assert.Equal(new string('b', 64), decoded[1].DefHash);
        }

        [Fact]
        public void EncodeSkillRecord_TrailingEmptyDefHash_EqualsLegacyShape()
        {
            // 宽容读：手写成 11 列但最后一列为空，等价于旧档
            var rec = SoulSaveCodec.DecodeSkillRecord(LegacyRecord + "|");
            Assert.NotNull(rec);
            Assert.Equal("", rec.DefHash);
            Assert.Equal(LegacyRecord, SoulSaveCodec.EncodeSkillRecord(rec));
        }

        [Fact]
        public void OldSaveText_MigratesWithoutChangingBytes()
        {
            // 12b1 之前的真实形状：三条（主动/被动/真身）用 ; 分隔，全部 10 列
            string oldText = "W01|W01_A01|剑气斩|active|1|1|30|fire|2|烈焰·"
                + ";W01|W01_P02|气血|passive|3|2|12||1|"
                + ";W01|truebody|武魂真身|truebody|7|3|40||1|";
            var decoded = SoulSaveCodec.DecodeSkills(oldText);
            Assert.Equal(3, decoded.Count);
            Assert.All(decoded, r => Assert.Equal("", r.DefHash));
            // 旧档 = 零迁移：编码回来必须一字不差（读档不会把存档改写）
            Assert.Equal(oldText, SoulSaveCodec.EncodeSkills(decoded));
        }

        [Fact]
        public void DecodeSkillRecord_TooFewFields_StillRejected()
        {
            // 旧行为锁：不足 4 列仍是坏记录（不因新增列放宽）
            Assert.Null(SoulSaveCodec.DecodeSkillRecord("W01|W01_A01|剑气斩"));
            Assert.Null(SoulSaveCodec.DecodeSkillRecord(""));
        }

        // ============================================================================================
        // 二、定义引用判定（读档「缺失回落 + 审计」的口径单一真源）
        // ============================================================================================

        [Theory]
        [InlineData("", null, SkillDefRefStatus.Baseline)]
        [InlineData("", "h1", SkillDefRefStatus.Baseline)]
        [InlineData("h1", "h1", SkillDefRefStatus.Present)]
        [InlineData("h1", "h2", SkillDefRefStatus.Updated)]
        [InlineData("h1", null, SkillDefRefStatus.Missing)]
        [InlineData("h1", "", SkillDefRefStatus.Missing)]
        public void Classify_Matrix(string stored, string current, SkillDefRefStatus expected)
        {
            Assert.Equal(expected, SkillDefRefRules.Classify(stored, current));
        }

        [Fact]
        public void LooksCustom_ByHashOrSessionSet()
        {
            var ids = new HashSet<string>(StringComparer.Ordinal) { "dd_hash_in_set" };
            // 存档带哈希：定义已删也算自定义（必须回落占位，不能按槽位改成基线技）
            Assert.True(SkillDefRefRules.LooksCustom("dd_gone", "deadbeef", ids));
            // 会话集合里有：算自定义
            Assert.True(SkillDefRefRules.LooksCustom("dd_hash_in_set", "", ids));
            // 两边都没有：不是自定义（交给基线解析，含旧档回填 id）
            Assert.False(SkillDefRefRules.LooksCustom("W01_A01", "", ids));
            Assert.False(SkillDefRefRules.LooksCustom("", "", ids));
            Assert.False(SkillDefRefRules.LooksCustom("dd_x", "", null));
        }

        [Fact]
        public void IsNonBaselineId_OnlyForNonNormalizableNonEmptyIds()
        {
            Assert.True(SkillDefRefRules.IsNonBaselineId("dd_custom_x"));
            Assert.True(SkillDefRefRules.IsNonBaselineId("CUST_F3"));
            Assert.False(SkillDefRefRules.IsNonBaselineId("W01_A01"));
            Assert.False(SkillDefRefRules.IsNonBaselineId("W01_active_1"));
            // 空 id 不算：旧存档靠 Resolve 回填 id，不能让它们掉出回填链
            Assert.False(SkillDefRefRules.IsNonBaselineId(""));
            Assert.False(SkillDefRefRules.IsNonBaselineId(null));
        }

        [Fact]
        public void SlotCompaction_WorksWithCustomSkillsMixedIn()
        {
            // 压紧按“槽位 + 真身标记”判定，不关心技能来自基线还是自定义 ⇒ 自定义技零改动兼容。
            // 场景：自定义技在 5 号位、基线技在 2 号位、真身在 7 号位 -> 压紧成 1、2、7
            var slots = new[] { 2, 5, 7 };
            var isTrueBody = new[] { false, false, true };
            var compacted = SkillSlotRules.NormalizeSlotAssignments(slots, isTrueBody);
            Assert.Equal(new[] { 1, 2, 7 }, compacted);
            // 8 个普通 + 1 真身（满位）仍合法，真身不挪位
            var full = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var flags = new[] { false, false, false, false, false, false, true, false, false };
            var compactedFull = SkillSlotRules.NormalizeSlotAssignments(full, flags);
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, compactedFull);
        }

        // ============================================================================================
        // 三、G1 自定义执行计划旁表
        // ============================================================================================

        [Fact]
        public void PlanRegistry_Register_ThenLookupByCustomId()
        {
            SkillCustomPlanRegistry.Clear();
            var diagnostics = new List<string>();
            int applied = SkillCustomPlanRegistry.Register(
                new[] { Row("CUST_F3", "W01") }, new[] { "W01_A01" }, diagnostics);

            Assert.Equal(1, applied);
            Assert.Empty(diagnostics);
            Assert.Equal(1, SkillCustomPlanRegistry.Count);

            SkillPrimitivePlan plan;
            Assert.True(SkillCustomPlanRegistry.TryGet("CUST_F3", out plan));
            Assert.Equal("CUST_F3", plan.SkillId);
            // 大小写不敏感（与基线表 OrdinalIgnoreCase 同口径）
            Assert.True(SkillCustomPlanRegistry.TryGet("cust_f3", out plan));
            Assert.False(SkillCustomPlanRegistry.TryGet("CUST_NOPE", out plan));
            SkillCustomPlanRegistry.Clear();
        }

        [Fact]
        public void PlanRegistry_CollisionWithBaselineId_RejectedWithHumanDiagnostic()
        {
            SkillCustomPlanRegistry.Clear();
            var diagnostics = new List<string>();
            int applied = SkillCustomPlanRegistry.Register(
                new[] { Row("W01_A01", "W01") }, new[] { "W01_A01", "W01_A02" }, diagnostics);

            Assert.Equal(0, applied);
            Assert.Equal(0, SkillCustomPlanRegistry.Count);
            Assert.Single(diagnostics);
            Assert.Contains("撞名", diagnostics[0]);
            Assert.Contains("W01_A01", diagnostics[0]);
            Assert.Contains("基线优先", diagnostics[0]);
            SkillCustomPlanRegistry.Clear();
        }

        [Fact]
        public void PlanRegistry_SameIdTwice_RefreshesInsteadOfDuplicating()
        {
            SkillCustomPlanRegistry.Clear();
            var diagnostics = new List<string>();
            SkillCustomPlanRegistry.Register(new[] { Row("CUST_R", "W01") }, null, diagnostics);
            // 同 id 再来一次 = 定义刚被编辑，覆盖成最新（不是拒收，也不是两条）
            int applied = SkillCustomPlanRegistry.Register(new[] { Row("CUST_R", "W01", "刷新后名字") }, null, diagnostics);

            Assert.Equal(1, applied);
            Assert.Equal(1, SkillCustomPlanRegistry.Count);
            Assert.Empty(diagnostics);
            SkillPrimitivePlan plan;
            Assert.True(SkillCustomPlanRegistry.TryGet("CUST_R", out plan));
            Assert.Equal("刷新后名字", plan.NameBase);
            SkillCustomPlanRegistry.Clear();
        }

        [Fact]
        public void PlanRegistry_DuplicateIdInOneBatch_OnlyFirstWithDiagnostic()
        {
            SkillCustomPlanRegistry.Clear();
            var diagnostics = new List<string>();
            int applied = SkillCustomPlanRegistry.Register(
                new[] { Row("CUST_D", "W01"), Row("CUST_D", "W01") }, null, diagnostics);

            Assert.Equal(1, applied);
            Assert.Equal(1, SkillCustomPlanRegistry.Count);
            Assert.Single(diagnostics);
            Assert.Contains("只收第一条", diagnostics[0]);
            SkillCustomPlanRegistry.Clear();
        }

        [Fact]
        public void PlanRegistry_CompileFailure_DiagnosticAndNoEntry()
        {
            SkillCustomPlanRegistry.Clear();
            var diagnostics = new List<string>();
            // delivery 参数键不在词表内 => TryCompile 失败（不是抛异常、不是静默）
            var bad = Row("CUST_BAD", "W01");
            bad.DeliveryParams = SkillParamMap.FromDictionary(
                new Dictionary<string, string>(StringComparer.Ordinal) { { "bogus_key", "1" } }, "bogus_key=1");
            int applied = SkillCustomPlanRegistry.Register(new[] { bad }, null, diagnostics);

            Assert.Equal(0, applied);
            Assert.Equal(0, SkillCustomPlanRegistry.Count);
            Assert.Single(diagnostics);
            Assert.Contains("CUST_BAD", diagnostics[0]);
            Assert.Contains("编译失败", diagnostics[0]);
            SkillCustomPlanRegistry.Clear();
        }

        [Fact]
        public void PlanRegistry_EmptyAndNullInput_AreNoOps()
        {
            SkillCustomPlanRegistry.Clear();
            Assert.Equal(0, SkillCustomPlanRegistry.Register(null, null, null));
            Assert.Equal(0, SkillCustomPlanRegistry.Register(new ActiveSkillRowV2[0], null, null));
            Assert.Equal(0, SkillCustomPlanRegistry.Count);
        }

        [Fact]
        public void PlanRegistry_Clear_RemovesCustomPlansOnly()
        {
            SkillCustomPlanRegistry.Clear();
            SkillCustomPlanRegistry.Register(new[] { Row("CUST_KEEP", "W01") }, null, null);
            Assert.Equal(1, SkillCustomPlanRegistry.Count);
            SkillCustomPlanRegistry.Clear();
            Assert.Equal(0, SkillCustomPlanRegistry.Count);
            SkillPrimitivePlan plan;
            Assert.False(SkillCustomPlanRegistry.TryGet("CUST_KEEP", out plan));
            // 清完还能再注册（定义库删光后又新建，不残留旧状态）
            Assert.Equal(1, SkillCustomPlanRegistry.Register(new[] { Row("CUST_KEEP", "W01") }, null, null));
            SkillCustomPlanRegistry.Clear();
        }

        // ============================================================================================
        // 四、注册表产物：降型行暴露给计划注册（G1 输入）+ O-1 配对失败 + 定义哈希
        // ============================================================================================

        [Fact]
        public void Registry_ExposesDowncastRows_ForPlanRegistration()
        {
            var def = BuildDef("CUST_PLAN", "W01", 1, 0, 1f);
            var built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Single(built.Entries);
            Assert.Single(built.Plans);
            Assert.Equal("CUST_PLAN", built.Plans[0].SkillId);
            Assert.Equal("W01", built.Plans[0].WuhunId);
            // 同一批 rows 能直接编译成计划（抽得到 / 放得出 同源）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(built.Plans[0], out plan, out error), error);
            Assert.Equal("CUST_PLAN", plan.SkillId);
        }

        [Fact]
        public void Registry_RejectedDefinition_DoesNotLeakIntoPlans()
        {
            var good = BuildDef("CUST_OK", "W01", 1, 0, 1f);
            var bad = BuildDef("CUST_BADLINT", "W01", 1, 0, 1f);
            bad.Delivery = SkillDelivery.Projectile;
            bad.DeliveryParams.Remove("speed");
            var built = SkillCustomGrantRegistry.Build(new[] { good, bad });

            Assert.Single(built.Entries);
            Assert.Single(built.Plans);
            Assert.Equal("CUST_OK", built.Plans[0].SkillId);
            Assert.Equal(1, built.SkippedCount);
        }

        [Fact]
        public void Registry_EntryCarriesDefinitionHash()
        {
            var def = BuildDef("CUST_HASH", "W01", 1, 0, 1f);
            var built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Single(built.Entries);
            string expected = SkillDefV3Hash.ComputeSha256(def);
            Assert.Equal(64, expected.Length);
            Assert.Equal(expected, built.Entries[0].DefHash);
            // 定义改了 => 哈希跟着变（读档「定义已更新」审计的依据）
            def.Name = "改过名字";
            Assert.NotEqual(expected, SkillDefV3Hash.ComputeSha256(def));
        }

        [Fact]
        public void BaselineEntry_HasNoDefinitionHash()
        {
            // 505 基线零变化的前提：基线条目不带定义哈希
            var entry = SkillGrantEntry.FromFields("W01_A01", "W01", "active", "强攻", "剑气斩", 1, 1, 0, 1f);
            Assert.Equal("", entry.DefHash);
        }

        [Fact]
        public void BindAcquireRecords_PairingFailure_RejectsWithHumanDiagnostic()
        {
            // O-1：降型后按 id 配对失败不许静默 continue
            var result = new SkillCustomRegistryResult();
            var built = new List<SkillDefData>
            {
                new SkillDefData { SkillId = "W01_A03", WuhunId = "W01", Type = "active", Name = "被归一化的自定义技" }
            };
            var acquire = new Dictionary<string, AcquireRequest>(StringComparer.Ordinal);

            SkillCustomGrantRegistry.BindAcquireRecords(built, acquire, null, result);

            Assert.Empty(result.Entries);
            Assert.Empty(result.Plans);
            Assert.Equal(1, result.SkippedCount);
            Assert.Single(result.Diagnostics);
            Assert.Contains("配对失败", result.Diagnostics[0]);
            // 人话：说清怎么办（别写成基线形态）
            Assert.Contains("dd_custom_", result.Diagnostics[0]);
        }

        [Fact]
        public void BindAcquireRecords_PairsFieldsHashAndPlanRows()
        {
            var result = new SkillCustomRegistryResult();
            var built = new List<SkillDefData>
            {
                new SkillDefData { SkillId = "dd_custom_a", WuhunId = "W01", Type = "active", Name = "甲" }
            };
            var acquire = new Dictionary<string, AcquireRequest>(StringComparer.Ordinal)
            {
                { "dd_custom_a", new AcquireRequest(3, 4, 2.5f, "hash-a") }
            };
            var rows = new Dictionary<string, ActiveSkillRowV2>(StringComparer.Ordinal)
            {
                { "dd_custom_a", Row("dd_custom_a", "W01") }
            };

            SkillCustomGrantRegistry.BindAcquireRecords(built, acquire, rows, result);

            Assert.Single(result.Entries);
            Assert.Equal(3, result.Entries[0].MinRing);
            Assert.Equal(4, result.Entries[0].FixedRing);
            Assert.Equal(2.5f, result.Entries[0].Weight);
            Assert.Equal("hash-a", result.Entries[0].DefHash);
            Assert.Single(result.Plans);
            Assert.Equal("dd_custom_a", result.Plans[0].SkillId);
            Assert.Empty(result.Diagnostics);
        }

        // ============================================================================================
        // 五、#6 身份键统一：补发按 skill_id 去重（同名不同 id 不静默丢 + 诊断）
        // ============================================================================================

        [Fact]
        public void RerollSupplement_SameNameDifferentId_BothGrantedWithDiagnostic()
        {
            var pool = new List<SkillGrantEntry>
            {
                SkillGrantEntry.FromFields("CUST_SAME_A", "W01", "active", "强攻", "同名魂技", 2, 1, 2, 1f),
                SkillGrantEntry.FromFields("CUST_SAME_B", "W01", "active", "强攻", "同名魂技", 2, 1, 3, 1f)
            };
            var diagnostics = new List<string>();
            var plan = SkillGrantRules.PlanRerollSupplement(
                pool, 4, 5, null, null, new List<string>(), diagnostics);

            // 两条都补（以前按名字去重会把第二条静默丢掉）
            Assert.Equal(2, plan.Count);
            Assert.Contains(plan, e => e.SkillId == "CUST_SAME_A");
            Assert.Contains(plan, e => e.SkillId == "CUST_SAME_B");
            // 且必须留一条人话诊断（界面只显示名字，服主该改名）
            Assert.Single(diagnostics);
            Assert.Contains("重名", diagnostics[0]);
            Assert.Contains("同名魂技", diagnostics[0]);
            Assert.Contains("CUST_SAME_A", diagnostics[0]);
            Assert.Contains("CUST_SAME_B", diagnostics[0]);
        }

        [Fact]
        public void RerollSupplement_SameIdTwice_StillDeduped()
        {
            var pool = new List<SkillGrantEntry>
            {
                SkillGrantEntry.FromFields("CUST_DUP", "W01", "active", "强攻", "甲", 2, 1, 2, 1f),
                SkillGrantEntry.FromFields("CUST_DUP", "W01", "active", "强攻", "乙", 2, 1, 3, 1f)
            };
            var diagnostics = new List<string>();
            var plan = SkillGrantRules.PlanRerollSupplement(
                pool, 4, 5, null, null, new List<string>(), diagnostics);

            Assert.Single(plan);
            Assert.Equal("CUST_DUP", plan[0].SkillId);
            Assert.Empty(diagnostics);
        }

        [Fact]
        public void RerollSupplement_DistinctNames_NoDiagnostics()
        {
            var pool = new List<SkillGrantEntry>
            {
                SkillGrantEntry.FromFields("CUST_N1", "W01", "active", "强攻", "甲", 2, 1, 2, 1f),
                SkillGrantEntry.FromFields("CUST_N2", "W01", "active", "强攻", "乙", 2, 1, 3, 1f)
            };
            var diagnostics = new List<string>();
            var plan = SkillGrantRules.PlanRerollSupplement(
                pool, 4, 5, null, null, new List<string>(), diagnostics);

            Assert.Equal(2, plan.Count);
            Assert.Empty(diagnostics);
        }

        [Fact]
        public void RerollSupplement_NoDiagnosticsParam_StillWorks()
        {
            // 老调用形状（6 参，不传诊断集合）保持可用 —— 缺省 = 旧行为
            var pool = new List<SkillGrantEntry>
            {
                SkillGrantEntry.FromFields("CUST_ONLY", "W01", "active", "强攻", "甲", 2, 1, 2, 1f)
            };
            var plan = SkillGrantRules.PlanRerollSupplement(pool, 4, 5, null, null, new List<string>());
            Assert.Single(plan);
        }

        // ============================================================================================
        // 六、宿主侧接线源码锁（防「写了没人调」/ 顺序类缺陷）
        // ============================================================================================

        [Fact]
        public void SourceLock_DefinitionLibraryLoadPoint_FillsSetHashAndPlans()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");

            int loadIdx = skillSystem.IndexOf("private static SkillCustomRegistryResult LoadCustomDefinitions()", StringComparison.Ordinal);
            Assert.True(loadIdx > 0, "缺少定义库加载点（唯一）");
            // 集合/哈希在同一点填充（G-1：不再只靠授予时序）
            int setIdx = skillSystem.IndexOf("s_customSkillIds.Add(e.SkillId);", StringComparison.Ordinal);
            int hashIdx = skillSystem.IndexOf("s_customHashes[e.SkillId] = e.DefHash;", StringComparison.Ordinal);
            Assert.True(setIdx > loadIdx && hashIdx > loadIdx, "集合与哈希必须由定义库加载点填充");
            // 计划注册也在加载点（G1；M8-12c P1-1：extras 与 rows 同序传入，G44 slot_replace 随计划进运行时）
            Assert.Contains("SkillPrimitiveRunner.RegisterAdditionalPlans(built.Plans, built.Extras)", skillSystem);
            // O-2：定义库空也清（不残留上一轮 id / 计划）
            Assert.Contains("SkillPrimitiveRunner.ClearAdditionalPlans();", skillSystem);
            int emptyIdx = skillSystem.IndexOf("if (defs == null || defs.Count == 0)", StringComparison.Ordinal);
            int clearIdx = skillSystem.IndexOf("SkillPrimitiveRunner.ClearAdditionalPlans();", StringComparison.Ordinal);
            Assert.True(emptyIdx > 0 && clearIdx > emptyIdx, "空库清理必须在空库分支里");
        }

        /// <summary>
        /// 12b1-r2（gate-12b1 观察 A）：O-2「空库清三件」的锁粒度。
        /// 为何要切片：s_customSkillIds.Clear() / s_customHashes.Clear() 在正常分支也各出现一次，
        /// 全文件 Contains 对「空库分支里删掉那两行」不敏感（变异 M5b 存活）。
        /// </summary>
        [Fact]
        public void SourceLock_O2_EmptyLibraryBranch_ClearsIdsHashesAndPlans()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");

            int emptyIdx = skillSystem.IndexOf("if (defs == null || defs.Count == 0)", StringComparison.Ordinal);
            Assert.True(emptyIdx > 0, "缺少空库分支（O-2）");
            int emptyEnd = skillSystem.IndexOf("var built = SkillCustomGrantRegistry.Build(defs);", emptyIdx, StringComparison.Ordinal);
            Assert.True(emptyEnd > emptyIdx, "空库分支必须以正常分支起点收尾");

            // 只在这个切片里查：三件清缺任一件必须红
            string emptyBranch = skillSystem.Substring(emptyIdx, emptyEnd - emptyIdx);
            Assert.Contains("s_customSkillIds.Clear();", emptyBranch);
            Assert.Contains("s_customHashes.Clear();", emptyBranch);
            Assert.Contains("SkillPrimitiveRunner.ClearAdditionalPlans();", emptyBranch);
        }

        [Fact]
        public void SourceLock_NormalizeLearned_RunsLoadPointBeforeResolve()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");
            int methodIdx = skillSystem.IndexOf("public static void NormalizeLearned(SoulState soul)", StringComparison.Ordinal);
            Assert.True(methodIdx > 0);
            int bodyIdx = skillSystem.IndexOf("LoadCustomDefinitions();", methodIdx, StringComparison.Ordinal);
            int parseIdx = skillSystem.IndexOf("ParseLearned(soul.LearnedSkills)", methodIdx, StringComparison.Ordinal);
            Assert.True(bodyIdx > methodIdx, "NormalizeLearned 必须先跑定义库加载点（G-1）");
            Assert.True(parseIdx > bodyIdx, "加载点要早于读档解析");

            // 自定义技必须先于基线 Resolve 分流（否则会被按槽位改写成同槽基线技）
            int customGate = skillSystem.IndexOf("SkillDefRefRules.LooksCustom(list[i].SkillId", StringComparison.Ordinal);
            int isNonBase = skillSystem.IndexOf("SkillDefRefRules.IsNonBaselineId(list[i].SkillId)", StringComparison.Ordinal);
            int resolveIdx = skillSystem.IndexOf("var r = Resolve(list[i]);", StringComparison.Ordinal);
            Assert.True(customGate > 0 && isNonBase > 0 && resolveIdx > 0);
            Assert.True(customGate < resolveIdx, "自定义技分流必须排在 Resolve 之前");
            Assert.True(isNonBase < resolveIdx, "非基线 id 分流必须排在 Resolve 之前");
            // 读档定义引用审计（缺失 -> 回落占位 + 不静默）
            Assert.Contains("AuditCustomDefinitionRef(list[i]);", skillSystem);
            Assert.Contains("定义已不在定义库", skillSystem);
        }

        [Fact]
        public void SourceLock_ApplyGrant_StampsDefinitionHash()
        {
            string skillSystem = ReadSource("src/SkillSystem.cs");
            Assert.Contains("skill.DefHash = def.DefHash ?? \"\";", skillSystem);
            // 存档往返带哈希（否则每次读档都会误判「定义缺失」）
            Assert.Contains("DefHash = DefHash ?? \"\"", skillSystem);
            Assert.Contains("DefHash = r.DefHash ?? \"\"", skillSystem);
        }

        [Fact]
        public void SourceLock_PlanLookup_IsTwoLayeredAndBaselineFirst()
        {
            string runner = ReadSource("src/SkillPrimitiveRunner.cs");

            int coreIdx = runner.IndexOf("private static bool TryGetPlanCore(string skillId, out SkillPrimitivePlan plan)", StringComparison.Ordinal);
            Assert.True(coreIdx > 0, "计划查询必须收口成 TryGetPlanCore（唯一实现）");
            int baselineIdx = runner.IndexOf("if (s_plansBySkillId.TryGetValue(trimmed, out plan)) return true;", coreIdx, StringComparison.Ordinal);
            int customIdx = runner.IndexOf("return SkillCustomPlanRegistry.TryGet(trimmed, out plan);", coreIdx, StringComparison.Ordinal);
            Assert.True(baselineIdx > coreIdx, "先查基线表");
            Assert.True(customIdx > baselineIdx, "基线表没有才查自定义旁表（基线优先）");
            // 两个重载都走同一实现（防同语义两套写法）
            // 定义 1 处 + 两个重载各调 1 处 = 3（不再有第三套查表实现）
            Assert.Equal(3, CountOccurrences(runner, "TryGetPlanCore("));

            // G1 注册必须传基线 id 做撞名对照，且不清基线表
            int regIdx = runner.IndexOf("public static int RegisterAdditionalPlans(IEnumerable<ActiveSkillRowV2> rows, IEnumerable<SkillRuntimeExtras> extras = null)", StringComparison.Ordinal);
            Assert.True(regIdx > 0);
            int regBodyEnd = runner.IndexOf("public static void ClearAdditionalPlans()", regIdx, StringComparison.Ordinal);
            Assert.True(regBodyEnd > regIdx);
            string regBody = runner.Substring(regIdx, regBodyEnd - regIdx);
            Assert.Contains("s_plansBySkillId.Keys", regBody);
            // 只清自定义旁表（基线表一行不动），且从不同接写基线表（否则同 id 两套写法）
            Assert.Contains("SkillCustomPlanRegistry.Clear();", regBody);
            Assert.DoesNotContain("s_plansBySkillId.Clear", regBody);
            Assert.DoesNotContain("s_plansBySkillId[", regBody);
        }

        [Fact]
        public void SourceLock_IdentityKey_NoNameBasedDedupeLeft()
        {
            string catalog = ReadSource("src/Core/SkillCatalog.cs");
            // #6：名字不再作为去重身份
            Assert.DoesNotContain("ContainsName(", catalog);
            Assert.Contains("ContainsSameSkill(plan, e)", catalog);
            Assert.Contains("NoteDuplicateName(plan, e, diagnostics)", catalog);
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static SkillDefV3 BuildDef(string skillId, string wuhunId, int minRing, int fixedRing, float weight)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = wuhunId,
                School = "强攻",
                Name = "测试技",
                DescAuto = true,
                Enabled = true,
                AcquireMode = fixedRing >= 1 ? SkillDefAcquireMode.Fixed : SkillDefAcquireMode.Random,
                MinRing = minRing,
                FixedRing = fixedRing,
                Weight = weight,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 5f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static ActiveSkillRowV2 Row(string skillId, string wuhunId, string name = null)
        {
            return ParseRow(skillId, wuhunId, "instant", "", name);
        }

        // 走真实 CSV 解析（与运行时同一条链路），避免手搓 ActiveSkillRowV2 与解析口径漂移
        private static ActiveSkillRowV2 ParseRow(string skillId, string wuhunId, string delivery, string deliveryParams, string name = null)
        {
            string csv = string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                + string.Join("|", new[]
                {
                    skillId, wuhunId, "1", "强攻", string.IsNullOrEmpty(name) ? skillId : name, "描述", "tpl",
                    "10", "20", "0", "2.0",
                    "self", "", delivery, deliveryParams, "damage:scale=1", ""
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
