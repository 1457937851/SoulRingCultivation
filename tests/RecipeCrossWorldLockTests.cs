using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「配方跨世界综合根治」源码锁（纯源码锁，不引 Unity/BepInEx）。
    ///
    /// 反编译复核结论（Jotunn 2.30.0 / assembly_valheim 1.0.21）：
    /// 1) <c>ItemManager.AddRecipe</c> 只进 <c>Recipes</c>（HashSet&lt;CustomRecipe&gt;，CustomRecipe.Equals/GetHashCode 按
    ///    <c>Recipe.name</c> 稳定哈希去重，非引用身份）；真正写 <c>ObjectDB.m_recipes</c> 的是 <c>RegisterCustomRecipes</c>，
    ///    只在 <c>ObjectDB.Awake</c> 的 prefix（<c>RegisterCustomData</c>，场景名 "main"）被调用一次，且**无去重**地 Add。
    /// 2) <c>Recipe.GetRequiredStation</c> 用 <c>(bool)m_craftingStation</c>（销毁对象为 false）→ null；
    ///    <c>MockManager.FixReferences</c> 对 UnityObject 字段只解析 JVLmock_/VLmock_ 前缀 mock，真实引用不重解。
    /// 3) <c>Inventory.AddItem(int prefabHash, …)</c> 外层无条件 return true，内层 x&lt;0||y&lt;0 落位失败被丢掉（假成功）。
    /// 4) <c>Player.m_knownRecipes</c> 只在 Awake / AddKnownStation / AddKnownItem 重算，mod 全文无刷新调用 →
    ///    首世界配方落在 spawn 之后时面板不重算（I节）。
    ///
    /// 锁点（全部锁生产装配点，不只纯函数）：
    /// A) EnsureOneRecipe 的 DB 同名去重分支不得重复 Add，新建才直接写 m_recipes（不等下次 Awake）；
    /// B) RefreshRecipeFields 的 m_craftingStation/m_item/m_resources 必须现取当前场景对象（禁缓存跨世界引用、禁用 mock）；
    /// C) RegisterBareItems 载体缺失：菜单态（非 main）降噪 LogInfo，世界态（main）仍 LogError；
    /// D) DrainIfReady 的 ExactPosition 强制 InBounds（不接受 skip 豁免）+ 两分支落位复核后才 MarkSucceeded；
    /// E) EnsureRecipes 置位以两条配方都成功为前提 + 成功后反射刷新玩家已知配方（I节）；
    /// F) EnsureOneRecipe 返回 bool，itemPrefab 缺失 / existing m_item null / 材料解析失败均不静默、不置位（adv-1/2/3）。
    /// </summary>
    public sealed class RecipeCrossWorldLockTests
    {
        private const string ItemsFile = "JotunnItems.cs";
        private const string ReplayFile = "ItemLoadReplayPatch.cs";

        // ---------- A. MAJ-1：DB 同名去重 + 直接写 m_recipes ----------

        [Fact]
        public void EnsureOneRecipe_DeduplicatesByNameAndWritesDirectlyToMRecipes()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static bool EnsureOneRecipe(");
            Assert.NotEmpty(body);

            // 1) 查 DB 已有同名（按 recipe.name 遍历 m_recipes）
            Assert.Contains("db.m_recipes", body);
            Assert.Contains("r.name == recipeName", body);

            // 2) 已有同名 → 只刷新，绝不重复 Add（生产装配点锁：existing 分支到 return true 之间不得出现 m_recipes.Add）
            int existingBranch = body.IndexOf("if (existing != null)", StringComparison.Ordinal);
            int refreshInExisting = body.IndexOf("RefreshRecipeFields(existing, itemPrefab, cfg)", existingBranch, StringComparison.Ordinal);
            Assert.True(existingBranch >= 0 && refreshInExisting > existingBranch, "已有同名分支未刷新字段");
            int returnTrueAfterRefresh = body.IndexOf("return true;", refreshInExisting, StringComparison.Ordinal);
            Assert.True(returnTrueAfterRefresh > refreshInExisting, "已有同名分支未 return true");
            string existingSegment = body.Substring(existingBranch, returnTrueAfterRefresh - existingBranch);
            Assert.DoesNotContain("m_recipes.Add", existingSegment);

            // 3) 新建 → 直接写 m_recipes（不等下次 Awake），且必须先于 Jotunn 缓存 AddRecipe
            Assert.Contains("db.m_recipes.Add(recipe);", body);
            int directAdd = body.IndexOf("db.m_recipes.Add(recipe);", StringComparison.Ordinal);
            int jotunnAdd = body.IndexOf("im.AddRecipe(new CustomRecipe(recipe", StringComparison.Ordinal);
            Assert.True(directAdd >= 0 && jotunnAdd > directAdd, "直接写 m_recipes 必须先于 Jotunn 缓存 AddRecipe");
        }

        [Fact]
        public void EnsureRecipes_DelegatesToEnsureOneRecipeWithSingleSourceConfigs()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void EnsureRecipes()");
            Assert.NotEmpty(body);

            Assert.Contains("EnsureOneRecipe(im, BottleName, BottlePrefab, BottleRecipeConfig())", body);
            Assert.Contains("EnsureOneRecipe(im, StorageName, StoragePrefab, StorageRecipeConfig())", body);
            Assert.Contains("BottleRecipeConfig()", body);
            Assert.Contains("StorageRecipeConfig()", body);

            // 配方 config 单源抽离：禁 inline 两份 ItemConfig（历史：两处各写一份 → 字段口径分叉）
            Assert.Equal(1, CountOf(items, "private static ItemConfig BottleRecipeConfig()"));
            Assert.Equal(1, CountOf(items, "private static ItemConfig StorageRecipeConfig()"));
        }

        // ---------- B. 现取引用：station/item/resources 禁缓存、禁 mock ----------

        [Fact]
        public void RefreshRecipeFields_ResolvesStationAndItemFromCurrentWorld()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static bool RefreshRecipeFields(");
            Assert.NotEmpty(body);

            // m_craftingStation 必须现取当前场景 ZNetScene（跨世界缓存旧 CraftingStation → GetRequiredStation null → 门槛失效）
            Assert.Contains("recipe.m_craftingStation = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(cfg.CraftingStation)?.GetComponent<CraftingStation>() : null;", body);
            // m_item 现取当前 prefab
            Assert.Contains("recipe.m_item = itemPrefab.GetComponent<ItemDrop>();", body);
            // m_resources 走 BuildRequirements（现取真实 ItemDrop，不经 Jotunn mock）
            Assert.Contains("BuildRequirements(cfg.Requirements)", body);
            Assert.Contains("recipe.m_resources = reqs;", body);
        }

        [Fact]
        public void BuildRequirements_ResolvesRealItemDropsNotMocks()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static Piece.Requirement[] BuildRequirements(");
            Assert.NotEmpty(body);

            // 必须用 ObjectDB.instance.GetItemPrefab 现取真实 prefab（mock 依赖下一次 Awake 的 FixReferences，直接写 m_recipes 时不会再跑）
            Assert.Contains("ObjectDB.instance.GetItemPrefab(rc.Item)", body);
            Assert.Contains("GetComponent<ItemDrop>()", body);
            // 反向锁：不得再用 Jotunn 的 mock（GetRequirements 会返回 JVLmock_ 引用）
            Assert.DoesNotContain("GetRequirements()", body);
            Assert.DoesNotContain("Mock<", body);
            // 材料缺失必须 LogError（不静默跳过）
            Assert.Contains("recipe requirement prefab missing", body);
            Assert.Contains("LogError(", body);
        }

        // ---------- C. ADV-1：菜单态降噪 + 世界态不降噪 ----------

        [Fact]
        public void BareRegister_MenuPhaseCarrierMissingIsInfoNotError()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void RegisterBareItems(");
            Assert.NotEmpty(body);

            // 载体缺失分支：世界态（main）LogError，菜单态降噪 LogInfo
            Assert.Contains("if (IsMainScene())", body);
            Assert.Contains("bare register ABORTED", body);
            Assert.Contains("bare register skipped (menu phase", body);

            // 顺序锁：IsMainScene 判断在 LogError 之前，菜单态降噪在 LogError 之后（else 分支）
            int mainSceneAt = body.IndexOf("if (IsMainScene())", StringComparison.Ordinal);
            int abortAt = body.IndexOf("bare register ABORTED", StringComparison.Ordinal);
            int skipAt = body.IndexOf("bare register skipped (menu phase", StringComparison.Ordinal);
            Assert.True(mainSceneAt >= 0 && abortAt > mainSceneAt, "世界态 LogError 必须在 IsMainScene 分支内");
            Assert.True(skipAt > abortAt, "菜单态降噪必须在世界态 LogError 之后（else 分支）");

            // 世界态真 ABORTED 仍 LogError 不降级（端内验收口径只看这条）
            Assert.Contains("DouluoPlugin.Log.LogError(", body);
            Assert.Contains("DouluoPlugin.Log.LogInfo(", body);
        }

        [Fact]
        public void IsMainScene_UsesActiveSceneNameMain()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static bool IsMainScene()");
            Assert.NotEmpty(body);

            Assert.Contains("SceneManager.GetActiveScene()", body);
            Assert.Contains("== \"main\"", body);
        }

        // ---------- D. ADV-2：ExactPosition InBounds 强制 + 落位复核 ----------

        [Fact]
        public void ReplayDrain_ExactPositionForcesInBoundsAndVerifiesLanding()
        {
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "public static void DrainIfReady()");
            Assert.NotEmpty(body);

            // InBounds 强制：ExactPosition 分支不得再接受 SkipValidPositionCheck 豁免越界
            Assert.Contains("bool inBounds = FreeSlotRules.InBounds(", body);
            Assert.DoesNotContain("|| entry.Item.SkipValidPositionCheck", body);

            // 落位复核：exact pos 的 GetItemAt != null 必须在 MarkSucceeded 之前（生产装配点锁）
            int landingCheck = body.IndexOf("inventory.GetItemAt(entry.Item.PosX, entry.Item.PosY) != null", StringComparison.Ordinal);
            int markExact = body.IndexOf("s_queue.MarkSucceeded(entry);", StringComparison.Ordinal);
            Assert.True(landingCheck >= 0 && landingCheck < markExact, "exact pos 落位复核必须早于 MarkSucceeded");

            // fallback slot 同样复核落位
            int fallbackLanding = body.IndexOf("inventory.GetItemAt(slot.X, slot.Y) != null", StringComparison.Ordinal);
            int markFallback = body.IndexOf("s_queue.MarkSucceeded(entry);", markExact + 1, StringComparison.Ordinal);
            Assert.True(fallbackLanding >= 0 && markFallback > fallbackLanding, "fallback slot 落位复核必须早于 MarkSucceeded");

            // 未落位必须打 LogError（不得静默判成功）
            Assert.Contains("replay claimed ok but NOT landed (exact pos)", body);
            Assert.Contains("replay claimed ok but NOT landed (fallback slot)", body);
        }

        // ---------- E. I节 + adv-3：置位以成功为前提 + 刷新玩家已知配方 ----------

        [Fact]
        public void EnsureRecipes_SetsFlagOnlyWhenBothRecipesSucceedAndRefreshesPlayerRecipes()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void EnsureRecipes()");
            Assert.NotEmpty(body);

            // EnsureOneRecipe 返回 bool，两条结果都要被消费
            Assert.Contains("bool bottleOk = EnsureOneRecipe(", body);
            Assert.Contains("bool storageOk = EnsureOneRecipe(", body);

            // 置位以成功为前提：s_recipesAdded = true 必须在 if (bottleOk && storageOk) 内（否则任一早退该世界永久缺失且不重试）
            int okGuard = body.IndexOf("if (bottleOk && storageOk)", StringComparison.Ordinal);
            int flagSet = body.IndexOf("s_recipesAdded = true;", StringComparison.Ordinal);
            Assert.True(okGuard >= 0 && flagSet > okGuard, "s_recipesAdded = true 必须在两条都成功的 if 内");

            // 置位后必须刷新玩家已知配方（I节：首世界配方落在 spawn 之后，面板需手动触发一次重算）
            int refresh = body.IndexOf("RefreshPlayerKnownRecipes();", StringComparison.Ordinal);
            Assert.True(refresh > flagSet, "置位后必须刷新玩家已知配方");
        }

        [Fact]
        public void RefreshPlayerKnownRecipes_ReflectsUpdateKnownRecipesList()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void RefreshPlayerKnownRecipes()");
            Assert.NotEmpty(body);

            // 本地玩家判空（spawn 前 m_localPlayer 为 null，不得误调）
            Assert.Contains("Player.m_localPlayer", body);
            Assert.Contains("if (player == null) return;", body);
            // 精确方法名（IL 核实 1.0.21：private void UpdateKnownRecipesList()，无参无重载）
            Assert.Contains("AccessTools.Method(typeof(Player), \"UpdateKnownRecipesList\")", body);
            Assert.Contains("m.Invoke(player, null);", body);
            // 方法缺失必须 LogError（不静默，首世界面板看不到配方时要有证据）
            Assert.Contains("not found", body);
            Assert.Contains("LogError(", body);
        }

        // ---------- F. adv-1/2：静默失败硬化 ----------

        [Fact]
        public void EnsureOneRecipe_GuardsExistingItemNullSymmetricToNew()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static bool EnsureOneRecipe(");
            Assert.NotEmpty(body);

            // existing 分支：刷新后 m_item null 必须 LogError（对称新建分支，防配方静默从面板消失）
            int existingBranch = body.IndexOf("if (existing != null)", StringComparison.Ordinal);
            Assert.True(existingBranch >= 0);
            int returnTrue = body.IndexOf("return true;", existingBranch, StringComparison.Ordinal);
            Assert.True(returnTrue > existingBranch);
            string existingSeg = body.Substring(existingBranch, returnTrue - existingBranch);
            Assert.Contains("existing.m_item == null", existingSeg);
            Assert.Contains("refreshed but m_item null", existingSeg);
            Assert.Contains("LogError(", existingSeg);

            // 早退不静默：itemPrefab null / ObjectDB unavailable 都打 LogWarning
            Assert.Contains("recipe skipped: item prefab not ready", body);
            Assert.Contains("recipe skipped: ObjectDB unavailable", body);
            Assert.Contains("LogWarning(", body);
        }

        [Fact]
        public void BuildRequirements_ReturnsNullOnMissingRequirementInsteadOfShortArray()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static Piece.Requirement[] BuildRequirements(");
            Assert.NotEmpty(body);

            // 材料查不到必须 return null（不得 continue 后返回残缺数组 → 减配配方永久化）
            Assert.Contains("recipe requirement prefab missing", body);
            Assert.Contains("return null;", body);

            // RefreshRecipeFields 收到 null 必须 return false（不覆盖 m_resources，保留原值）
            string refresh = ExtractMethodBody(items, "private static bool RefreshRecipeFields(");
            Assert.Contains("var reqs = BuildRequirements(cfg.Requirements);", refresh);
            Assert.Contains("if (reqs == null)", refresh);
            Assert.Contains("return false;", refresh);
            // 材料解析成功才覆盖 m_resources（覆盖动作在 reqs==null 守卫之后）
            int nullGuard = refresh.IndexOf("if (reqs == null)", StringComparison.Ordinal);
            int assign = refresh.IndexOf("recipe.m_resources = reqs;", StringComparison.Ordinal);
            Assert.True(nullGuard >= 0 && assign > nullGuard, "m_resources 覆盖必须在 reqs==null 守卫之后");
        }

        // ---------- helpers ----------

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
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
