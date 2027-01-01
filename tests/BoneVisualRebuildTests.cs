using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // 「魂骨跨重登视觉回模板」修复（债⑪ 同族）测试：
    //   1. 名字真值表（六部位 × 年份 × 特殊增益，裸数字年份禁千分位）；
    //   2. 幂等判定（模板名 / 已定制 / 换部位 / 换年份 / 特殊增益变化 / 空名）；
    //   3. 年份键可用性守卫（R1：魂骨 codec 缺键/非法一律静默回落 10000，照读即「造出假年份」）；
    //   4. 装配点源码锁（生成点单源化、三路载入挂钩、环门顺序、遍历核心、Core 纯性、禁新增空 catch）；
    //   5. 常驻影子 + 强制分歧（影子与真源逐例一致，且错误变体必须在至少一个输入上分歧——防影子退化成恒等式）。
    // 测试局限（与魂环同族记债，不得以源码锁替代端内验收）：装配层源码锁只防字符串漂移、不防可达性改变
    //（ItemDrop.ItemData 无法在 Core 侧离线构造）；门禁语义由端内回归兑底（简报 §8 B1–B10）。
    [Collection("StaticRuntimeState")]
    public sealed class BoneVisualRebuildTests : IDisposable
    {
        private readonly bool _origEnglish;

        public BoneVisualRebuildTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------- 1. 名字真值表（与生成点历史内联口径逐字对齐） ----------

        [Theory]
        [InlineData("head", 15000, "魂骨·头骨·15000年")]
        [InlineData("torso", 15000, "魂骨·躯干骨·15000年")]
        [InlineData("armL", 15000, "魂骨·左臂骨·15000年")]
        [InlineData("armR", 15000, "魂骨·右臂骨·15000年")]
        [InlineData("legL", 15000, "魂骨·左腿骨·15000年")]
        [InlineData("legR", 15000, "魂骨·右腿骨·15000年")]
        [InlineData("legR", 1, "魂骨·右腿骨·1年")]
        [InlineData("legR", 423, "魂骨·右腿骨·423年")]
        [InlineData("legR", 10000, "魂骨·右腿骨·10000年")]     // 裸数字：禁千分位（regression.ps1 断言「魂骨·右腿骨」子串）
        [InlineData("legR", 100000, "魂骨·右腿骨·100000年")]
        public void BaseName_MatchesGenerationPointFormat(string slot, int year, string expected)
        {
            Assert.Equal(expected, BoneVisualRules.BaseName(slot, year));
        }

        [Theory]
        [InlineData("legR", 15000, "fire", "魂骨·右腿骨·15000年·烈焰")]
        [InlineData("head", 423, "frost", "魂骨·头骨·423年·寒霜")]
        [InlineData("armL", 100000, "soul", "魂骨·左臂骨·100000年·灵韵")]
        [InlineData("legR", 15000, "", "魂骨·右腿骨·15000年")]              // 无特殊增益 → 只有三节
        [InlineData("legR", 15000, "bogus", "魂骨·右腿骨·15000年")]         // 未知词条 id → 不追加段（历史口径）
        [InlineData("legR", 15000, "fire,frost", "魂骨·右腿骨·15000年")]    // 逗号串不是单 id → 不追加段（历史口径）
        public void DisplayName_AppendsSpecialSegmentOnlyWhenDefined(string slot, int year, string affix, string expected)
        {
            Assert.Equal(expected, BoneVisualRules.DisplayName(slot, year, affix));
        }

        [Fact]
        public void DisplayName_SpecialNameComesFromBoneSpecialSingleSource()
        {
            // 交叉断言：特殊增益名必须来自 BoneSpecial.Get(...).Name 单源（防第二份映射表漂移）
            foreach (var def in BoneSpecial.All)
            {
                var got = BoneSpecial.Get(def.Id);
                Assert.NotNull(got);
                Assert.Equal(def.Name, got.Name);
                Assert.EndsWith("·" + def.Name, BoneVisualRules.DisplayName("legR", 15000, def.Id), StringComparison.Ordinal);
            }
            Assert.Null(BoneSpecial.Get(""));
            Assert.Null(BoneSpecial.Get(null));
        }

        // ---------- 2. 幂等判定 ----------

        [Fact]
        public void NeedsNameRebuild_TemplateDefaultName_Rebuilds()
        {
            // 读档后 m_shared 由 prefab 模板重建（ConfigureItemPrefabShared 的 display = 「魂骨」）
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨", "legR", 15000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨", "head", 100000, "fire"));
        }

        [Fact]
        public void NeedsNameRebuild_AlreadyCustomized_Skips()
        {
            // 生成点已定制或上次载入已重建 → 不重复克隆 m_shared（悬停每帧调 ItemDrop.Load 的前提）
            Assert.False(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年", "legR", 15000, ""));
            Assert.False(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年·烈焰", "legR", 15000, "fire"));
            Assert.False(BoneVisualRules.NeedsNameRebuild("魂骨·头骨·100000年", "head", 100000, ""));
        }

        [Fact]
        public void NeedsNameRebuild_SlotYearOrAffixChanged_Rebuilds()
        {
            // 魂骨比魂环多一维（部位）：换部位 / 换年份 / 加减特殊增益都必须重判
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年", "legL", 15000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年", "legR", 16000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年", "legR", 15000, "fire"));
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年·烈焰", "legR", 15000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("魂骨·右腿骨·15000年·烈焰", "legR", 15000, "frost"));
        }

        [Fact]
        public void NeedsNameRebuild_NullOrEmptyName_Rebuilds()
        {
            Assert.True(BoneVisualRules.NeedsNameRebuild(null, "legR", 15000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("", "legR", 15000, ""));
            Assert.True(BoneVisualRules.NeedsNameRebuild("  ", "legR", 15000, ""));
        }

        // ---------- 3. 年份键可用性守卫（R1） ----------

        [Theory]
        [InlineData("15000", true)]
        [InlineData("1", true)]
        [InlineData(" 15000 ", true)]
        [InlineData("0", false)]            // codec 会把 0 回落 10000 → 不得当作真相
        [InlineData("-5", false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("abc", false)]
        [InlineData("1.5", false)]
        [InlineData("99999999999999", false)]   // 溢出 → 非法
        public void HasUsableYearKey_TruthTable(string rawYear, bool expected)
        {
            var customData = new Dictionary<string, string>();
            customData["dd_bone"] = "legR";
            customData["dd_bone_year"] = rawYear;
            Assert.Equal(expected, BoneVisualRules.HasUsableYearKey(customData));
        }

        [Fact]
        public void HasUsableYearKey_MissingKeyOrNullDictionary_IsFalse()
        {
            Assert.False(BoneVisualRules.HasUsableYearKey(null));
            var customData = new Dictionary<string, string>();
            customData["dd_bone"] = "legR";
            Assert.False(BoneVisualRules.HasUsableYearKey(customData));
        }

        [Fact]
        public void Codec_FallsBackTo10000_SoGuardMustRejectBeforeRebuild()
        {
            // R1 实证：魂骨 codec 缺年份键/给 0 都不返回 false，而是静默回落 10000。
            // 若组装层照读出的 Year 重建，玩家会看到「魂骨·右腿骨·10000年」这个假年份；
            // 故 HasUsableYearKey 必须与「缺键/0」同时为 false（源码锁另行钉住组装层真的调它）。
            var noYear = new Dictionary<string, string>();
            noYear["dd_bone"] = "legR";
            Assert.True(SoulSaveCodec.TryReadBoneItemData(noYear, out var noYearData));
            Assert.Equal(10000, noYearData.Year);
            Assert.False(noYearData.IsFutureSchema);
            Assert.False(BoneVisualRules.HasUsableYearKey(noYear));

            var zeroYear = new Dictionary<string, string>();
            zeroYear["dd_bone"] = "legR";
            zeroYear["dd_bone_year"] = "0";
            Assert.True(SoulSaveCodec.TryReadBoneItemData(zeroYear, out var zeroData));
            Assert.Equal(10000, zeroData.Year);
            Assert.False(BoneVisualRules.HasUsableYearKey(zeroYear));

            var valid = new Dictionary<string, string>();
            valid["dd_bone"] = "legR";
            valid["dd_bone_year"] = "15000";
            Assert.True(SoulSaveCodec.TryReadBoneItemData(valid, out var validData));
            Assert.Equal(15000, validData.Year);
            Assert.True(BoneVisualRules.HasUsableYearKey(valid));
        }

        [Fact]
        public void Codec_MissingSlotOrFutureSchema_IsNotRebuildCandidate()
        {
            var noSlot = new Dictionary<string, string>();
            noSlot["dd_bone_year"] = "15000";
            Assert.False(SoulSaveCodec.TryReadBoneItemData(noSlot, out _));

            var emptySlot = new Dictionary<string, string>();
            emptySlot["dd_bone"] = "";
            Assert.False(SoulSaveCodec.TryReadBoneItemData(emptySlot, out _));

            var future = new Dictionary<string, string>();
            future["dd_bone"] = "legR";
            future["dd_bone_year"] = "15000";
            future["dd_item_schema"] = "99";
            Assert.True(SoulSaveCodec.TryReadBoneItemData(future, out var futureData));
            Assert.True(futureData.IsFutureSchema);   // 组装层按 IsFutureSchema 跳过（源码锁锚定）
        }

        // ---------- 4. 装配点源码锁 ----------

        [Fact]
        public void SourceLock_GenerationPointsShareSingleRebuildFunction()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));

            // 2026-12-30：BuildBoneItem 拆成 4 参（保留旧签名，转调 5 参）+ 5 参（含自带被动 dd_bone_passive，真实实现体）。
            // 本锁盯的是「真实实现体」⇒ 锚点改指 5 参重载；断言一字未改（仍是 先写 customData 再 TryRebuildItemVisual）。
            string buildBody = ExtractMethodBody(soulBone, "public static ItemDrop.ItemData BuildBoneItem(string slot, int year, string affix, string source, string passive)");
            Assert.DoesNotContain("CloneByFields", buildBody);      // 内联定制块已删（禁两处语义）
            Assert.DoesNotContain("m_icons", buildBody);
            Assert.Contains("TryRebuildItemVisual(data);", buildBody);
            int writeAt = buildBody.IndexOf("SoulSaveCodec.WriteBoneItemData", StringComparison.Ordinal);
            int rebuildAt = buildBody.IndexOf("TryRebuildItemVisual(data);", StringComparison.Ordinal);
            Assert.True(writeAt >= 0 && rebuildAt > writeAt, "退包生成点必须先写 customData 再重建");

            string dropBody = ExtractMethodBody(soulBone, "public static void DropBone(int year, Vector3 pos, string monsterName, long ownerPeerId = 0L, string ownerName = \"\",");
            Assert.DoesNotContain("CloneByFields", dropBody);
            Assert.DoesNotContain("m_icons", dropBody);
            Assert.DoesNotContain("\"魂骨·\"", dropBody);           // 名字不再内联
            Assert.Contains("TryRebuildItemVisual(data);", dropBody);
            int dropWriteAt = dropBody.IndexOf("SoulSaveCodec.WriteBoneItemData", StringComparison.Ordinal);
            int dropRebuildAt = dropBody.IndexOf("TryRebuildItemVisual(data);", StringComparison.Ordinal);
            Assert.True(dropWriteAt >= 0 && dropRebuildAt > dropWriteAt,
                "掉落生成点必须先写 customData 再重建（原实现顺序相反，写反=静默不重建）");

            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string ddBody = ExtractMethodBody(console, "private static void DdBone(");
            Assert.DoesNotContain("CloneByFields", ddBody);
            Assert.DoesNotContain("m_icons", ddBody);
            Assert.DoesNotContain("\"魂骨·\"", ddBody);
            Assert.Contains("SoulBone.TryRebuildItemVisual(item);", ddBody);
            int ddWriteAt = ddBody.IndexOf("SoulSaveCodec.WriteBoneItemData", StringComparison.Ordinal);
            int ddRebuildAt = ddBody.IndexOf("SoulBone.TryRebuildItemVisual(item);", StringComparison.Ordinal);
            Assert.True(ddWriteAt >= 0 && ddRebuildAt > ddWriteAt, "dd_bone 必须先写 customData 再重建");
            // 2026-12-30：dd_bone 可选第 5/6 参 source/passive（端内验证同源/自带被动；命令数不变）
            Assert.Contains("SoulSaveCodec.WriteBoneItemData(item.m_customData, slot, year, sp, source, passive);", ddBody);
            Assert.Contains("args.Length > 4 ? args.Args[4] : \"\"", ddBody);
            Assert.Contains("args.Length > 5 ? args.Args[5] : \"\"", ddBody);
            Assert.Contains("来源=", ddBody);
            Assert.Contains("被动=", ddBody);
        }

        [Fact]
        public void SourceLock_DisplayNameDelegatesToCoreRules()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));
            string body = ExtractMethodBody(soulBone, "public static string DisplayName(ItemDrop.ItemData it)");
            Assert.Contains("BoneVisualRules.DisplayName", body);
            Assert.DoesNotContain("\"魂骨·\"", body);              // 名字拼接不再内联（单源）
        }

        [Fact]
        public void SourceLock_NameBaseLiteralLivesOnlyInBoneVisualRules()
        {
            // 全仓名字基干字面量唯一化：改造前有 4 处（SoulBone.DisplayName / DropBone / dd_bone / 地面悬停首行）
            string srcRoot = Path.Combine(RepoRoot(), "src");
            int total = 0;
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                total += CountOf(StripComments(File.ReadAllText(file).Replace("\r\n", "\n")), "\"魂骨·\"");
            }
            Assert.Equal(1, total);
            Assert.Equal(1, CountOf(StripComments(ReadSource("src", "Core", "BoneVisualRules.cs")), "\"魂骨·\""));

            // 第 4 处（地面悬停）改调单源，但仍只输出基干（不吃 DisplayName，避免重复输出特殊段）
            string hover = StripComments(ReadSource("src", "Core", "GroundLootHoverFormatter.cs"));
            string nameLineBody = ExtractMethodBody(hover, "public static string FormatNameLine(GroundLootHoverInput input)");
            Assert.Contains("BoneVisualRules.BaseName(input.BoneSlot, input.Year)", nameLineBody);
            Assert.DoesNotContain("\"魂骨·\"", nameLineBody);
        }

        [Fact]
        public void SourceLock_RebuildFunctionGuardsYearKeyFutureSchemaAndKeepsIconFallback()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));
            string body = ExtractMethodBody(soulBone, "public static bool TryRebuildItemVisual(ItemDrop.ItemData item)");
            // 全表达式锁（存在性锁可被 `&& false` 短路残留字符串穿过）
            Assert.Contains("if (!SoulSaveCodec.TryReadBoneItemData(item.m_customData, out boneData)) return false;", body);
            Assert.Contains("if (boneData.IsFutureSchema) return false;", body);
            Assert.Contains("if (!BoneVisualRules.HasUsableYearKey(item.m_customData)) return false;", body);
            Assert.Contains("if (!BoneVisualRules.NeedsNameRebuild(item.m_shared.m_name, boneData.Slot, boneData.Year, boneData.Affix)) return false;", body);
            Assert.Contains("BoneVisualRules.DisplayName", body);
            Assert.Contains("IconKeyRules.BoneIconKey(boneData.Slot)", body);
            Assert.Contains("ProcAssets.CreateIcon(true, ProcAssets.BoneColor(boneData.Slot))", body);

            // 幂等哨兵必须先于任何 ProcAssets 调用（悬停每帧 Load，禁在早退前解析图标）
            int guardAt = body.IndexOf("NeedsNameRebuild", StringComparison.Ordinal);
            int iconAt = body.IndexOf("ProcAssets.Resolve", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && iconAt > guardAt, "名字幂等早退必须先于图标解析");

            // 图标失败只丢图标（名字不得随图标一起丢）：
            //   ① 名字赋值必须先于图标解析；② 图标解析之后不得再出现 return false；③ 收尾仍是 return true。
            int iconTryAt = body.IndexOf("ProcAssets.Resolve", StringComparison.Ordinal);
            int nameAt = body.IndexOf("sd.m_name = BoneVisualRules.DisplayName", StringComparison.Ordinal);
            Assert.True(nameAt >= 0 && nameAt < iconTryAt, "名字赋值必须先于图标解析（图标抛异常不得连名字一起丢）");
            Assert.Equal(-1, body.IndexOf("return false;", iconTryAt, StringComparison.Ordinal));
            int tailTrueAt = body.LastIndexOf("return true;", StringComparison.Ordinal);
            Assert.True(tailTrueAt > iconTryAt, "图标分支之后必须保留 return true（图标失败不吞名字）");
            Assert.Contains("[Bone] visual rebuild clone failed: ", body);
            Assert.Contains("[Bone] visual rebuild icon failed: ", body);
        }

        [Fact]
        public void SourceLock_InventoryTraversalCorePreserved()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));
            string body = ExtractMethodBody(soulBone, "public static int RebuildInventoryVisuals(Inventory inv)");
            Assert.Contains("inv.GetAllItems()", body);
            Assert.Contains("if (items[i] != null && IsBoneItem(items[i]) && TryRebuildItemVisual(items[i])) rebuilt++;", body);
            Assert.Contains("[Bone] inventory visual rebuild failed: ", body);

            // 魂环遍历核心不受影响（独立遍历函数的理由：那份全表达式锁仍在）
            string soulRing = StripComments(ReadSource("src", "SoulRing.cs"));
            string ringBody = ExtractMethodBody(soulRing, "public static int RebuildInventoryVisuals(Inventory inv)");
            Assert.Contains("if (items[i] != null && IsRing(items[i]) && TryRebuildItemVisual(items[i])) rebuilt++;", ringBody);
            Assert.DoesNotContain("IsBoneItem", ringBody);
        }

        [Fact]
        public void SourceLock_GroundRebuildSitsBeforeRingGateAndUsesOwnSentinel()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));
            string groundBody = ExtractMethodBody(soulBone, "public static void TryRebuildGroundVisual(ItemDrop drop)");
            Assert.Contains("GetComponent<DdBoneGroundVisualApplied>() != null", groundBody);
            Assert.Contains("AddComponent<DdBoneGroundVisualApplied>()", groundBody);
            Assert.Contains("if (!IsBoneItem(drop.m_itemData)) return;", groundBody);
            // 哨兵早退必须先于任何 customData 解析/重建
            int sentinelAt = groundBody.IndexOf("GetComponent<DdBoneGroundVisualApplied>() != null", StringComparison.Ordinal);
            int rebuildAt = groundBody.IndexOf("TryRebuildItemVisual(drop.m_itemData)", StringComparison.Ordinal);
            Assert.True(sentinelAt >= 0 && rebuildAt > sentinelAt, "哨兵早退必须先于重建");
            Assert.Contains("public sealed class DdBoneGroundVisualApplied : MonoBehaviour { }", StripComments(ReadSource("src", "SoulBone.cs")));

            string replay = StripComments(ReadSource("src", "ItemLoadReplayPatch.cs"));
            string ensureBody = ExtractMethodBody(replay, "public static void Ensure(ItemDrop drop)");
            int boneAt = ensureBody.IndexOf("SoulBone.TryRebuildGroundVisual(drop);", StringComparison.Ordinal);
            int ringGateAt = ensureBody.IndexOf("if (!SoulRing.IsRing(drop.m_itemData)) return;", StringComparison.Ordinal);
            Assert.True(boneAt >= 0, "Ensure 必须调魂骨接地重建");
            Assert.True(ringGateAt > boneAt, "魂骨接地重建必须插在环门之前（门后=静默不生效）");
        }

        [Fact]
        public void SourceLock_LoadHookWiringCounts()
        {
            string replay = StripComments(ReadSource("src", "ItemLoadReplayPatch.cs"));
            // 两个 Inventory.Load 重载仍挂同一 handler（魂骨复用，零新增 patch 类）
            Assert.Equal(2, CountOf(replay, "GroundRingVisualRebuild.RebuildInventory(__instance);"));
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"Load\", new Type[] { typeof(ZPackage) })]", replay);
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"Load\", new Type[] { typeof(ZPackage), typeof(bool) })]", replay);
            Assert.Contains("[HarmonyPatch(typeof(ItemDrop), \"Load\")]", replay);

            string handlerBody = ExtractMethodBody(replay, "public static void RebuildInventory(Inventory inv)");
            Assert.Contains("SoulRing.RebuildInventoryVisuals(inv);", handlerBody);
            Assert.Contains("SoulBone.RebuildInventoryVisuals(inv);", handlerBody);
            Assert.Equal(1, CountOf(replay, "SoulBone.RebuildInventoryVisuals(inv);"));

            // 重放落位两分支（exact pos / fallback slot）都调魂骨单源
            Assert.Equal(2, CountOf(replay, "SoulBone.TryRebuildItemVisual(inventory.GetItemAt("));
            Assert.Equal(1, CountOf(replay, "SoulBone.TryRebuildGroundVisual(drop);"));
            // 既有环路径零改动（两处环重建调用仍在）
            Assert.Equal(2, CountOf(replay, "SoulRing.TryRebuildItemVisual(inventory.GetItemAt("));
        }

        [Fact]
        public void SourceLock_NewRebuildPathsAddNoEmptyCatch()
        {
            string soulBone = StripComments(ReadSource("src", "SoulBone.cs"));
            Assert.DoesNotContain("catch {", ExtractMethodBody(soulBone, "public static bool TryRebuildItemVisual(ItemDrop.ItemData item)"));
            Assert.DoesNotContain("catch {", ExtractMethodBody(soulBone, "public static int RebuildInventoryVisuals(Inventory inv)"));
            Assert.DoesNotContain("catch {", ExtractMethodBody(soulBone, "public static void TryRebuildGroundVisual(ItemDrop drop)"));
            Assert.DoesNotContain("catch {", ExtractMethodBody(soulBone, "public static void DropBone(int year, Vector3 pos, string monsterName, long ownerPeerId = 0L, string ownerName = \"\","));
            Assert.DoesNotContain("catch {", ExtractMethodBody(soulBone, "public static ItemDrop.ItemData BuildBoneItem(string slot, int year, string affix, string source)"));

            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            Assert.DoesNotContain("catch {", ExtractMethodBody(console, "private static void DdBone("));
        }

        [Fact]
        public void SourceLock_RulesLiveInCoreWithoutUnityReferences()
        {
            string rules = StripComments(ReadSource("src", "Core", "BoneVisualRules.cs"));
            Assert.DoesNotContain("UnityEngine", rules);
            Assert.DoesNotContain("ItemDrop", rules);
            Assert.DoesNotContain("Sprite", rules);
            Assert.DoesNotContain("ProcAssets", rules);
        }

        // ---------- 5. 常驻影子 + 强制分歧 ----------

        [Fact]
        public void Shadow_MatchesRulesOnWholeTruthTable()
        {
            string[] slots = { "head", "torso", "armL", "armR", "legL", "legR" };
            int[] years = { 1, 423, 10000, 15000, 100000 };
            string[] affixes = { "", "fire", "frost", "soul", "bogus" };
            int compared = 0;
            foreach (string slot in slots)
            {
                foreach (int year in years)
                {
                    foreach (string affix in affixes)
                    {
                        Assert.Equal(ShadowGenerationPointName(slot, year, affix),
                            BoneVisualRules.DisplayName(slot, year, affix));
                        compared++;
                    }
                }
            }
            Assert.Equal(slots.Length * years.Length * affixes.Length, compared);
        }

        [Fact]
        public void Shadow_ForcedDivergenceOnWrongVariants()
        {
            // 影子只有在「错误变体确实会分歧」时才有鉴别力：否则影子与真源同步漂移也全绿。
            int thousandsDiverged = 0;
            int missingSpecialDiverged = 0;
            string[] slots = { "head", "legR" };
            int[] years = { 423, 10000, 15000, 100000 };
            foreach (string slot in slots)
            {
                foreach (int year in years)
                {
                    string canonical = BoneVisualRules.DisplayName(slot, year, "fire");
                    if (!string.Equals(canonical, ShadowThousandsVariant(slot, year, "fire"), StringComparison.Ordinal)) thousandsDiverged++;

                    string withoutSpecial = BoneVisualRules.DisplayName(slot, year, "");
                    if (!string.Equals(canonical, withoutSpecial, StringComparison.Ordinal)) missingSpecialDiverged++;
                }
            }
            // 千分位变体：>=10000 的每一年都必须分歧（禁千分位是本单硬约束 R4）
            Assert.Equal(6, thousandsDiverged);   // 2 部位 × 3 个 ≥10000 的年份
            Assert.True(missingSpecialDiverged > 0, "丢特殊段的变体必须在至少一个输入上与真源分歧");

            // 同时钉住：影子本身在这些输入上仍等于真源（影子是可用的对照面，不是随口写的错误期望）
            Assert.Equal(BoneVisualRules.DisplayName("legR", 15000, "fire"), ShadowGenerationPointName("legR", 15000, "fire"));
            Assert.NotEqual(BoneVisualRules.DisplayName("legR", 15000, "fire"), ShadowThousandsVariant("legR", 15000, "fire"));
        }

        // ---------- 影子实现（复刻改造前生成点的手拼口径，独立于 Core 真源） ----------

        /// <summary>改造前 DropBone / dd_bone 的手拼口径（裸数字年份 + 有定义才追加「·名称」）。</summary>
        private static string ShadowGenerationPointName(string slot, int year, string affix)
        {
            string specialName = "";
            var def = BoneSpecial.Get(affix);
            if (def != null) specialName = "·" + def.Name;
            return "魂骨·" + SoulBoneRules.SlotName(slot) + "·" + year + "年" + specialName;
        }

        /// <summary>错误变体：年份走千分位（回归脚本与历史口径都不允许）。</summary>
        private static string ShadowThousandsVariant(string slot, int year, string affix)
        {
            string specialName = "";
            var def = BoneSpecial.Get(affix);
            if (def != null) specialName = "·" + def.Name;
            return "魂骨·" + SoulBoneRules.SlotName(slot) + "·" + year.ToString("N0", CultureInfo.InvariantCulture) + "年" + specialName;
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
