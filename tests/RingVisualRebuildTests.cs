using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 「魂环跨重登琥珀化」修复（D-1 丢档波延伸缺陷）测试：
    //   1. 名称口径真值表（与生成点单源对齐：未封存=裸数字、封存=YearText 千分位）；
    //   2. 幂等判定（模板默认名/已定制名/旧千分位口径/空名）；
    //   3. 旧档无 dd_year / 未来 schema 零干预（重建判定前提，SoulSaveCodec 真源）；
    //   4. 装配点源码锁：生成点共用单源函数、DisplayName 单源化、两条载入挂钩、重放落位两分支、地面重建哨兵幂等、
    //      中段委托链与遍历核心（M5 缺口补锁）；
    // 测试局限记债（M4b，闸门 2026-12 如实记录）：装配层（TryRebuildItemVisual/GroundRingVisualRebuild.Ensure）
    // 的源码锁只防字符串漂移、不防可达性改变——在 dd_year 门禁前插一条早退型 return false 仍全绿
    // （ItemDrop.ItemData 无法在 Core 侧离线构造的固有限制，不强求锁以免造出假锁）；门禁语义由端内回归兑底。
    public sealed class RingVisualRebuildTests
    {
        // ---------- 1. 名称口径（与生成点单源对齐） ----------

        [Theory]
        [InlineData(423, false, "魂环·423年")]
        [InlineData(1, false, "魂环·1年")]
        [InlineData(10000, false, "魂环·10000年")]       // 未封存=裸数字（掉落路径既有口径，DdRing 旧千分位口径被归一）
        [InlineData(423, true, "封存魂环·423年")]
        [InlineData(10000, true, "封存魂环·10,000年")]   // 封存=MonsterScalingRules.YearText 千分位（封存路径既有口径）
        [InlineData(100000, true, "封存魂环·100,000年")]
        public void DisplayName_MatchesGenerationPoints(int year, bool sealedRing, string expected)
        {
            Assert.Equal(expected, RingVisualRules.DisplayName(year, sealedRing));
        }

        [Fact]
        public void RawRingName_MatchesDropRingLegacyFormat()
        {
            // 掉落路径既有口径「魂环·」+ year + 「年」逐字对齐（防回归时无意改成千分位/空档名）
            Assert.Equal("魂环·423年", RingVisualRules.RawRingName(423));
            Assert.Equal("魂环·10000年", RingVisualRules.RawRingName(10000));
        }

        [Fact]
        public void SealedRingName_UsesYearTextThousandsSeparator()
        {
            Assert.Equal("封存魂环·10,000年", RingVisualRules.SealedRingName(10000));
            Assert.Equal("封存魂环·423年", RingVisualRules.SealedRingName(423));
        }

        // ---------- 2. 幂等判定 ----------

        [Fact]
        public void NeedsNameRebuild_TemplateDefaultName_Rebuilds()
        {
            // 读档后 m_shared 从 prefab 模板重建（ConfigureItemPrefabShared 的 display）：未封存「魂环」/封存「封存魂环」
            Assert.True(RingVisualRules.NeedsNameRebuild("魂环", 423, false));
            Assert.True(RingVisualRules.NeedsNameRebuild("封存魂环", 423, true));
        }

        [Fact]
        public void NeedsNameRebuild_AlreadyCustomized_Skips()
        {
            // 生成点已定制（DdRing/DropRingItem/封存）或上次载入已重建 → 不重复克隆 m_shared
            Assert.False(RingVisualRules.NeedsNameRebuild("魂环·423年", 423, false));
            Assert.False(RingVisualRules.NeedsNameRebuild("封存魂环·423年", 423, true));
            Assert.False(RingVisualRules.NeedsNameRebuild("封存魂环·10,000年", 10000, true));
        }

        [Fact]
        public void NeedsNameRebuild_LegacyThousandsFormat_RebuildsToCanonical()
        {
            // DdRing 旧口径「魂环·10,000年」（YearText 千分位）≠ 单源裸数字「魂环·10000年」→ 需要重建归一
            Assert.True(RingVisualRules.NeedsNameRebuild("魂环·10,000年", 10000, false));
        }

        [Fact]
        public void NeedsNameRebuild_NullOrEmptyName_Rebuilds()
        {
            Assert.True(RingVisualRules.NeedsNameRebuild(null, 423, false));
            Assert.True(RingVisualRules.NeedsNameRebuild("", 423, false));
            Assert.True(RingVisualRules.NeedsNameRebuild("  ", 10000, true));
        }

        // ---------- 3. 旧档无 dd_year / 未来 schema 零干预 ----------

        [Fact]
        public void LegacyItem_WithoutDdYear_IsNotRebuildCandidate()
        {
            var customData = new Dictionary<string, string>();
            Assert.False(SoulSaveCodec.TryReadRingItemData(customData, out _));

            // 有 dd_sealed 无 dd_year 的旧档条目同样不重建（不因封存键误判成环）
            customData["dd_sealed"] = "1";
            Assert.False(SoulSaveCodec.TryReadRingItemData(customData, out _));
        }

        [Fact]
        public void FutureSchemaItem_IsNotRebuildCandidate()
        {
            var customData = new Dictionary<string, string>();
            customData["dd_item_schema"] = "99";
            customData["dd_year"] = "500";
            Assert.True(SoulSaveCodec.TryReadRingItemData(customData, out var data));
            Assert.True(data.IsFutureSchema); // 组装层按 IsFutureSchema 跳过（源码锁锚定该判据存在）
        }

        // ---------- 4. 装配点源码锁 ----------

        [Fact]
        public void SourceLock_GenerationPointsShareSingleRebuildFunction()
        {
            string soulRing = StripComments(ReadSource("src", "SoulRing.cs"));
            string dropBody = ExtractMethodBody(soulRing, "public static ItemDrop DropRingItem(");
            Assert.DoesNotContain("CloneByFields", dropBody);            // 内联定制块已删（禁两处语义）
            Assert.Contains("TryRebuildItemVisual(data);", dropBody);

            string packBody = ExtractMethodBody(soulRing, "public static bool TryPackageGroundRing(");
            Assert.DoesNotContain("CloneByFields", packBody);
            Assert.Contains("TryRebuildItemVisual(sealedItem);", packBody);

            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string ddRingBody = ExtractMethodBody(console, "private static void DdRing(");
            Assert.DoesNotContain("CloneByFields", ddRingBody);
            Assert.Contains("SoulRing.TryRebuildItemVisual(item);", ddRingBody);
        }

        [Fact]
        public void SourceLock_DisplayNameUsesSingleSourceRules()
        {
            string soulRing = StripComments(ReadSource("src", "SoulRing.cs"));
            string body = ExtractMethodBody(soulRing, "public static string DisplayName(ItemDrop.ItemData item)");
            Assert.Contains("RingVisualRules.DisplayName", body);
            Assert.DoesNotContain("\"封存魂环·\"", body); // 名字拼接不再内联（单源）
        }

        [Fact]
        public void SourceLock_RebuildFunctionGuardsLegacyAndFutureSchema()
        {
            string soulRing = StripComments(ReadSource("src", "SoulRing.cs"));
            string body = ExtractMethodBody(soulRing, "public static bool TryRebuildItemVisual(");
            // 全表达式锁（存在性锁可被 `&& false` 短路残留字符串穿过）：
            // dd_year 无效 → 不重建（旧档无年份）；未来 schema 不重建；年份非法不重建。
            Assert.Contains("if (!SoulSaveCodec.TryReadRingItemData(item.m_customData, out ringData)) return false;", body);
            Assert.Contains("if (ringData.IsFutureSchema || ringData.Year <= 0) return false;", body);
            Assert.Contains("NeedsNameRebuild", body);          // 幂等判定
            Assert.Contains("RingVisualRules.DisplayName", body);
            Assert.Contains("m_icons", body);
        }

        [Fact]
        public void SourceLock_InventoryLoadAndItemDropLoadWiring()
        {
            string replay = StripComments(ReadSource("src", "ItemLoadReplayPatch.cs"));
            // 两个 Inventory.Load 重载都挂（玩家背包 + 箱子/墓碑统一覆盖）
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"Load\", new Type[] { typeof(ZPackage) })]", replay);
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"Load\", new Type[] { typeof(ZPackage), typeof(bool) })]", replay);
            Assert.Contains("GroundRingVisualRebuild.RebuildInventory(__instance);", replay);
            // 两个 Inventory.Load 重载都必须接 handler（漂移一个即漏一条载入链）
            Assert.Equal(2, CountOf(replay, "GroundRingVisualRebuild.RebuildInventory(__instance);"));
            // ItemDrop.Load 地面物重建挂钩
            Assert.Contains("[HarmonyPatch(typeof(ItemDrop), \"Load\")]", replay);
            Assert.Contains("GroundRingVisualRebuild.Ensure(__instance);", replay);
            // 重放落位两分支（exact pos / fallback slot）都调同一单源重建
            Assert.Equal(2, CountOf(replay, "SoulRing.TryRebuildItemVisual(inventory.GetItemAt("));
        }

        [Fact]
        public void SourceLock_RebuildInventoryHandlerDelegatesToTraversal()
        {
            // M5 缺口（闸门 2026-12）：postfix 只锁了 handler 调用环，中段委托链零断言——
            // 掏空 RebuildInventory 核心（删委托调用）仍全绿。这里钉死委托层的真调用。
            string replay = StripComments(ReadSource("src", "ItemLoadReplayPatch.cs"));
            string handlerBody = ExtractMethodBody(replay, "public static void RebuildInventory(Inventory inv)");
            Assert.Contains("SoulRing.RebuildInventoryVisuals(inv);", handlerBody);
            Assert.Contains("if (inv == null) return;", handlerBody);
        }

        [Fact]
        public void SourceLock_InventoryVisualTraversalCorePreserved()
        {
            // M5 缺口（闸门 2026-12）：遍历核心（IsRing 门 + 单源重建调用）一并删除仍全绿——
            // 这里钉死遍历源与核心行全表达式（ExtractMethodBody 限定方法体，剔注释防字符串残留）。
            string soulRing = StripComments(ReadSource("src", "SoulRing.cs"));
            string coreBody = ExtractMethodBody(soulRing, "public static int RebuildInventoryVisuals(");
            Assert.Contains("inv.GetAllItems()", coreBody);
            Assert.Contains("if (items[i] != null && IsRing(items[i]) && TryRebuildItemVisual(items[i])) rebuilt++;", coreBody);
        }

        [Fact]
        public void SourceLock_GroundRebuildIsIdempotentWithSentinel()
        {
            string replay = StripComments(ReadSource("src", "ItemLoadReplayPatch.cs"));
            string body = ExtractMethodBody(replay, "public static void Ensure(ItemDrop drop)");
            // 哨兵幂等：已重建实例零成本早退（悬停每帧调 Load）——早退检查必须先于任何本体/材质重建（顺序锁）
            Assert.Contains("GetComponent<DdGroundRingVisualApplied>() != null", body);
            int sentinelAt = body.IndexOf("GetComponent<DdGroundRingVisualApplied>() != null", StringComparison.Ordinal);
            int meshAt = body.IndexOf("GetOrCreateSoulRingItemMesh", StringComparison.Ordinal);
            Assert.True(sentinelAt >= 0 && meshAt > sentinelAt, "哨兵早退必须先于本体重建");
            Assert.Contains("AddComponent<DdGroundRingVisualApplied>()", body);
            // 本体三件套：网格 / 材质 / 光晕补建 + DdRingItemBodyVisual 组件接管
            Assert.Contains("GetOrCreateSoulRingItemMesh", body);
            Assert.Contains("GetOrCreateSoulRingItemMaterial", body);
            Assert.Contains("CreateSoulRingBodyGlow", body);
            Assert.Contains("AddComponent<DdRingItemBodyVisual>", body);
            // 名字/图标与背包路径同一单源（悬停显示年份后缀）
            Assert.Contains("SoulRing.TryRebuildItemVisual(drop.m_itemData);", body);
        }

        [Fact]
        public void SourceLock_RulesLiveInCoreWithoutUnityReferences()
        {
            string rules = StripComments(ReadSource("src", "Core", "RingVisualRules.cs"));
            Assert.DoesNotContain("UnityEngine", rules);   // Core 项目硬约束
            Assert.DoesNotContain("ItemDrop", rules);
            Assert.DoesNotContain("Sprite", rules);
        }

        // ---------- 源码锁 helper（仓库惯例：每测试文件私有一份） ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按花括号配平切方法体；签名不存在或花括号不闭合时显式失败（不静默返回空串）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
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
