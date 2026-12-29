using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 片 5a 第 3 笔锁面：效果块上限 lint（M1）/ 20 独特技清单（M2/H10）/ 权限黑名单 / S2 受击缺省统一
    //   C1 上限 lint：8 块不报、9 块红（码 = payload_count_exceeded），上限常量引 meta 单源
    //   C2 独特技清单：20 条显式字面锁 + 计数锁 + IsUnique（禁谓词派生）+ 20 id 在随包内置库真实存在
    //   C3 权限：源 id 命中 ⇒ 可浏览不可创造（host/admin/开关全放行也拒），拒绝键单源
    //   C4 S2：meta 缺省 == ForgeModelDefaults.TriggerHitTiming == "on_block"；内置受击行全 on_block
    // 本类读静态表 + 随包内置库原文；不消费进程级静态账本 ⇒ 不挂 [Collection]。
    // ============================================================================================
    public class ForgePayloadCountAndUniqueSkillTests
    {
        // ---- C1 上限 lint ----

        [Fact]
        public void C1_PayloadCount_EightGreen_NineRed()
        {
            Assert.Equal(8, ForgeFieldMetaTable.MaxEffectBlocks);

            SkillDefLintReport eight = SkillDefV3Lint.LintSingle(DefWithBlocks(ForgeFieldMetaTable.MaxEffectBlocks));
            Assert.DoesNotContain(eight.Issues, i => i.Code == SkillDefV3Lint.RPayloadCountExceeded);

            SkillDefLintReport nine = SkillDefV3Lint.LintSingle(DefWithBlocks(ForgeFieldMetaTable.MaxEffectBlocks + 1));
            SkillDefLintIssue hit = Assert.Single(nine.Issues, i => i.Code == SkillDefV3Lint.RPayloadCountExceeded);
            Assert.Equal(SkillDefLintSeverity.Red, hit.Severity);
            Assert.Equal("payloads", hit.Field);
            Assert.Contains("上限 8", hit.Message);
            Assert.Contains("9", hit.Message);
            Assert.False(string.IsNullOrEmpty(hit.Suggestion));

            // 上限值涨落时消息跟着变（证明引的是常量而不是第二份字面量）
            SkillDefLintReport twelve = SkillDefV3Lint.LintSingle(DefWithBlocks(12));
            Assert.Contains("12", Assert.Single(twelve.Issues, i => i.Code == SkillDefV3Lint.RPayloadCountExceeded).Message);
        }

        [Fact]
        public void C1b_PayloadCount_EmptyAndNull_NoIssue()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_custom_count_probe", WuhunId = "W01" };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.RPayloadCountExceeded);
            var nullPayloads = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "dd_custom_count_probe2", WuhunId = "W01" };
            nullPayloads.Payloads = null;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(nullPayloads).Issues, i => i.Code == SkillDefV3Lint.RPayloadCountExceeded);
        }

        // ---- C2 独特技清单 ----

        [Fact]
        public void C2_UniqueCatalog_TwentyIds_ExplicitLock()
        {
            // 显式字面锁（禁谓词派生：special_handler≠none = 31、wuhun_id 谓词会误纳战斗技）
            Assert.Equal(new[]
            {
                "W15_A06a", "W15_A07a",
                "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a",
                "W16_A06a", "W16_A07a", "W16_A08a", "W16_A10a",
                "W17_A02a", "W17_A03a", "W17_A04a", "W17_A07a", "W17_A09a",
                "W22_A01a", "W22_A02a", "W22_A03a", "W22_A04a", "W22_A05a"
            }, ForgeUniqueSkillCatalog.Ids.ToArray());

            // 计数锁（常量 ↔ 实际条数 ↔ 去重后条数）
            Assert.Equal(20, ForgeUniqueSkillCatalog.Count);
            Assert.Equal(ForgeUniqueSkillCatalog.Count, ForgeUniqueSkillCatalog.Ids.Count);
            Assert.Equal(ForgeUniqueSkillCatalog.Count, ForgeUniqueSkillCatalog.Ids.Distinct(StringComparer.Ordinal).Count());

            // 分组计数锁：W15=2 / W16=8 / W17=5 / W22=5
            Assert.Equal(2, ForgeUniqueSkillCatalog.Ids.Count(id => id.StartsWith("W15_", StringComparison.Ordinal)));
            Assert.Equal(8, ForgeUniqueSkillCatalog.Ids.Count(id => id.StartsWith("W16_", StringComparison.Ordinal)));
            Assert.Equal(5, ForgeUniqueSkillCatalog.Ids.Count(id => id.StartsWith("W17_", StringComparison.Ordinal)));
            Assert.Equal(5, ForgeUniqueSkillCatalog.Ids.Count(id => id.StartsWith("W22_", StringComparison.Ordinal)));

            foreach (string id in ForgeUniqueSkillCatalog.Ids)
            {
                Assert.True(ForgeUniqueSkillCatalog.IsUnique(id), "清单内 id 应命中：" + id);
                Assert.True(ForgeUniqueSkillCatalog.IsUnique(id), "大小写敏感精确匹配（重复校验）：" + id);
            }
            // 负例：同族但不在清单 / 变体 / 自定义 / 空
            foreach (string id in new[] { "W16_A02a", "W16_A01b", "W15_A05a", "W17_A01a", "W22_A06a",
                                          "w16_a01a", "dd_custom_x", "", null })
            {
                Assert.False(ForgeUniqueSkillCatalog.IsUnique(id), "不应命中：" + (id ?? "<null>"));
            }
            Assert.False(string.IsNullOrEmpty(ForgeUniqueSkillCatalog.LockReasonKey));
            Assert.Contains("独特技", ForgeUniqueSkillCatalog.LockReasonText());
        }

        [Fact]
        public void C2b_UniqueIds_ExistInShippedLibrary()
        {
            // 禁发明：20 条必须在随包内置库里真实存在（读库原文，不读 C# 字面量）
            var shipped = new HashSet<string>(LoadShippedDefs().Select(d => d.SkillId), StringComparer.Ordinal);
            foreach (string id in ForgeUniqueSkillCatalog.Ids)
            {
                Assert.True(shipped.Contains(id), "独特技清单里的 id 在内置库不存在（禁发明）：" + id);
            }
        }

        // ---- C3 权限 ----

        [Fact]
        public void C3_Permission_UniqueSourceId_BlocksCreation_EvenForHost()
        {
            ForgePermissionVerdict unique = ForgePermission.Evaluate(true, true, true, true, "W16_A03a");
            Assert.False(unique.CanCreate);
            Assert.False(unique.CanSubmit); // 黑名单双关：独特技禁改/禁复制/禁导出延伸到禁投稿
            Assert.True(unique.CanUse);   // 可浏览/试放（Q13 只锁改/复制/导出）
            Assert.Equal(ForgeUniqueSkillCatalog.LockReasonKey, unique.ReasonKey);

            ForgePermissionVerdict normal = ForgePermission.Evaluate(true, true, false, false, "W01_A01a");
            Assert.True(normal.CanCreate);
            Assert.True(normal.CanSubmit);
            Assert.Equal("", normal.ReasonKey);

            // 复制为自定义：源 id 命中即拒（新 id dd_custom_ 按新 id 判会漏 —— 所以拦截点必须在复制前）
            ForgePermissionVerdict copySource = ForgePermission.Evaluate(true, false, false, true, "W22_A01a");
            Assert.False(copySource.CanCreate);
            Assert.False(copySource.CanSubmit);
            Assert.Equal(ForgeUniqueSkillCatalog.LockReasonKey, copySource.ReasonKey);
            ForgePermissionVerdict copied = ForgePermission.Evaluate(true, false, false, true, "dd_custom_copy_of_W22_A01a");
            Assert.True(copied.CanCreate);   // 复制出来的新定义可保存（内容仍要过治理闸）
            Assert.True(copied.CanSubmit);

            // 非黑名单源 id：CanSubmit 与四参口径一致（forge-audit 后 CanCreate=false 不再是拒绝理由）
            ForgePermissionVerdict dedicated = ForgePermission.Evaluate(true, false, false, false, null);
            Assert.False(dedicated.CanCreate);
            Assert.True(dedicated.CanSubmit);
            Assert.Equal("", dedicated.ReasonKey);
        }

        // ---- C4 S2 ----

        [Fact]
        public void C4_HitTimingDefault_UnifiedOnBlock()
        {
            Assert.Equal("on_block", ForgeModelDefaults.TriggerHitTiming);

            ForgeFieldMeta meta = ForgeFieldMetaTable.All.Single(m => m.Layer == "trigger" && m.Field == "hit_timing");
            Assert.Equal("on_block", meta.Default);
            Assert.Contains("on_block", meta.Notes);
            Assert.Contains(meta.EnumValues, e => e.Wire == "on_block");
            Assert.DoesNotContain(meta.EnumValues, e => e.Wire == "on_parry");   // 阶段 2 立项，禁入枚举

            // 内置库受击行（delivery_params.reactive_window=1）全是 on_block（缺省与数据同口径）
            var reactive = LoadShippedDefs()
                .Where(d => d.DeliveryParams != null
                            && d.DeliveryParams.TryGetValue(SkillReactiveRules.ReactiveWindowParamKey, out string flag)
                            && flag == "1")
                .ToList();
            Assert.True(reactive.Count > 0, "内置库应含受击行（B6 载体形态）");
            foreach (SkillDefV3 def in reactive)
            {
                string timing;
                Assert.True(def.DeliveryParams.TryGetValue(SkillReactiveRules.HitTimingParamKey, out timing), def.SkillId);
                Assert.Equal(ForgeModelDefaults.TriggerHitTiming, timing);
            }
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 DefWithBlocks(int count)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_count_" + count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                WuhunId = "W01",
                School = "强攻",
                Name = "块数探针",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            for (int i = 0; i < count; i++)
            {
                var block = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
                block.Params["stat"] = "damage_pct";
                block.Params["value"] = "10";
                block.Params["duration"] = "5";
                def.Payloads.Add(block);
            }
            return def;
        }

        private static string LibraryPath()
        {
            return Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = LibraryPath();
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
