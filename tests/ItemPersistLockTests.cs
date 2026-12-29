using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 「mod 物品跨重登丢失」修复源码锁（纯源码锁，不引 Unity/BepInEx）。
    ///
    /// 缺陷链条（已 IL/日志/存档字节三方取证）：存档身份 = m_dropPrefab.name.GetStableHashCode；
    /// 读档 <c>Inventory.Load → AddItem(hash) → ObjectDB.GetItemPrefab(hash)</c> 查 null 就丢条目；
    /// mod prefab 走 Jotunn PrefabManager 管线，首次成功构建被推到世界 spawn 之后（晚于背包反序列化）→ 全丢。
    ///
    /// 锁点：
    /// 1) ObjectDB.Awake postfix（比背包反序列化早约 9 秒）必须调用**不依赖 PrefabManager** 的提前注册，
    ///    且 Amber 载体探针与「注册后自检 LogError」都在（缺一即静默复发）；
    /// 2) Build 的每个静默早退分支必须有日志（长期没人发现的根因之一）；
    /// 3) 兜底重放补丁必须精确瞄准 AddItem(int prefabHash, …) 那个私有重载，miss 入队 / 就绪 drain；
    /// 4) 共享数据配置单源：两条构建路径调同一个函数，禁两份语义。
    /// 所有断言先剔注释（仓库既有教训：注释里写着同样字样会误命中），ExtractMethodBody 失败显式红。
    /// </summary>
    public sealed class ItemPersistLockTests
    {
        private const string ItemsFile = "JotunnItems.cs";
        private const string FoodFile = "SoulFoodRuntime.cs";
        private const string ReplayFile = "ItemLoadReplayPatch.cs";

        // ---------- 1. 选项4：ObjectDB.Awake postfix 内的提前注册 ----------

        [Fact]
        public void ObjectDbAwakePostfix_CallsBareRegisterBeforeEnsure()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "static void Postfix(ObjectDB __instance)");
            Assert.NotEmpty(body);

            // 裸克隆提前注册（不依赖 Jotunn PrefabManager）必须在 postfix 里被调用
            Assert.Contains("JotunnItems.RegisterBareItems(\"ObjectDB.Awake\", __instance);", body);
            // 原有 Ensure 仍保留（Jotunn 就绪后做完整升级/补登）
            Assert.Contains("JotunnItems.Ensure();", body);

            // 顺序锁：提前注册必须排在 Ensure 之前（Ensure 内部有 PrefabManager 依赖，反序就丢了本窗口）
            int bareAt = body.IndexOf("JotunnItems.RegisterBareItems(", StringComparison.Ordinal);
            int ensureAt = body.IndexOf("JotunnItems.Ensure();", StringComparison.Ordinal);
            Assert.True(bareAt >= 0 && ensureAt > bareAt, "提前注册必须先于 Ensure 执行");

            // Amber 载体探针（非 null 才能克隆）+ instance 就绪探针，缺一都等于静默
            Assert.Contains("sameAsPatchArg=", body);
            Assert.Contains("ObjectDB.instance != null", body);
        }

        [Fact]
        public void BareRegister_ProbesAmberCarrierAndLogsErrorWhenMissing()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void RegisterBareItems(");
            Assert.NotEmpty(body);

            // 载体来自原版 Amber（GetItemPrefab(AmberName)），取不到必须 LogError 并交回 Ensure/重放
            Assert.Contains("db.GetItemPrefab(AmberName)", body);
            Assert.Contains("carrier == null", body);
            Assert.Contains("LogError(", body);
            Assert.Contains("bare register ABORTED", body);

            // ObjectDB.instance 未就绪时不得擅自 Instantiate（ItemDrop.Awake 会 NRE），必须显式让位
            Assert.Contains("ObjectDB.instance == null", body);
            Assert.Contains("bare register POSTPONED", body);

            // 五件核心物品 + 魂肴（RegisterBarePrefabs）+ 自检（VerifyItemHashes）都必须被提前注册覆盖
            Assert.Equal(5, CountOf(body, "BareRegisterOne(db, carrier, "));
            Assert.Contains("SoulFoodRuntime.RegisterBarePrefabs(reason);", body);
            Assert.Contains("VerifyItemHashes(reason, db);", body);
        }

        [Fact]
        public void BareRegisterOne_IsIdempotentAndRegistersHashTable()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static GameObject BareRegisterOne(");
            Assert.NotEmpty(body);

            // 幂等闸门：已在 ObjectDB 里就只补缓存/补登，绝不重复建第二个同名 prefab
            int existingAt = body.IndexOf("var existing = db != null ? db.GetItemPrefab(name) : null;", StringComparison.Ordinal);
            int instantiateAt = body.IndexOf("UnityEngine.Object.Instantiate(carrier", StringComparison.Ordinal);
            Assert.True(existingAt >= 0, "提前注册缺少幂等查表");
            Assert.True(instantiateAt > existingAt, "幂等查表必须早于 Instantiate（否则每次都会新建 prefab）");
            Assert.Contains("if (existing != null)", body);

            // 改名必须早于登记：存档身份 = GameObject 名哈希
            int renameAt = body.IndexOf("clone.name = name;", StringComparison.Ordinal);
            int registerAt = body.IndexOf("RegisterManually(clone, db);", StringComparison.Ordinal);
            Assert.True(renameAt >= 0 && registerAt > renameAt, "改名必须先于登记（哈希口径）");

            // 登记后仍查不到 → LogError（不静默）
            Assert.Contains("bare register MISSING after register", body);
        }

        [Fact]
        public void SelfCheck_IteratesExpectedHashesAndLogsErrorOnMissing()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void VerifyItemHashes(");
            Assert.NotEmpty(body);

            Assert.Contains("GetStableHashCode()", body);
            Assert.Contains("db.GetItemPrefab(names[i]) == null", body);
            Assert.Contains("hash self-check FAILED", body);
            Assert.Contains("LogError(", body);

            // 期望清单必须由 Core 真源派生（核心 5 件 + 魂肴取自 SoulFoodRules.Recipes），禁另抄一份
            string expected = ExtractMethodBody(items, "public static System.Collections.Generic.List<string> ExpectedItemPrefabNames(");
            Assert.Contains("new System.Collections.Generic.List<string>(ItemPrefabNames)", expected);
            Assert.Contains("SoulFoodRules.Recipes", expected);
        }

        [Fact]
        public void SelfCheck_MenuPhaseSkipsWithInfoAndWorldPhaseKeepsError()
        {
            // D-1 家族菜单态噪声（D-2 调查报告 §9 相邻发现）：menu 阶段 VerifyItemHashes 曾每进一次菜单
            // 就打一条带「永久消失」措辞的红色 ERROR，而彼时裸克隆尚未登记，缺项是预期。
            // 口径同 ADV-1：菜单态降 LogInfo 且**不执行自检**；世界态真失败绝不降级（第一不变式）。
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void VerifyItemHashes(");
            Assert.NotEmpty(body);

            // 判据单源：直接调 IsMainScene()（与 ADV-1 bare register 同一助手），本方法体内禁第二份场景名字面量
            Assert.Contains("if (!IsMainScene())", body);
            Assert.DoesNotContain("\"main\"", body);
            Assert.DoesNotContain("scene.name", body);
            Assert.Equal(1, CountOf(items, "private static bool IsMainScene()"));
            Assert.Contains("scene.name == \"main\"", items);   // 帮手本体仍在（防被改成恒真/恒假）

            // 顺序锁：菜单态闸门必须早于缺失计算循环 —— 菜单态是「不执行自检」，不是「算出缺失再降级」
            int guardAt = body.IndexOf("if (!IsMainScene())", StringComparison.Ordinal);
            int loopAt = body.IndexOf("db.GetItemPrefab(names[i]) == null", StringComparison.Ordinal);
            int namesAt = body.IndexOf("var names = ExpectedItemPrefabNames();", StringComparison.Ordinal);
            Assert.True(guardAt >= 0 && namesAt > guardAt, "菜单态闸门必须先于期望清单/缺失计算");
            Assert.True(loopAt > guardAt, "菜单态闸门必须先于缺失计算循环");

            // 菜单分支：LogInfo + 「skipped (menu phase」措辞，且带一次性闩（否则每 2 秒一轮变新刷屏）；禁 LogError
            string menuBranch = body.Substring(guardAt, namesAt - guardAt);
            Assert.Contains("LogInfo(", menuBranch);
            Assert.Contains("hash self-check skipped (menu phase", menuBranch);
            Assert.Contains("if (!s_loggedHashCheckMenuSkip)", menuBranch);
            Assert.Contains("s_loggedHashCheckMenuSkip = true;", menuBranch);
            Assert.DoesNotContain("LogError(", menuBranch);
            Assert.DoesNotContain("FAILED", menuBranch);
            // 行为锁（闸门 N1 / M3 变异实证）：「不执行自检」靠的是闸门里的 return;
            // 删掉它 → Info 打完继续算缺失、再打红 FAILED（本单修的问题静默复发），只锁文本位置挡不住。
            Assert.Contains("return;", menuBranch);
            Assert.True(guardAt + menuBranch.IndexOf("return;", StringComparison.Ordinal) < namesAt,
                "菜单态闸门的 return; 必须先于期望清单/缺失计算（否则菜单态会继续跑自检）");
            // 换代复位（第二个世界/新 ObjectDB 后仍能再报一次菜单态跳过）
            string reset = ExtractMethodBody(items, "public static void OnObjectDbAwake(");
            Assert.Contains("s_loggedHashCheckMenuSkip = false;", reset);

            // 世界态不变：真失败仍 LogError + 原措辞；成功仍 LogInfo ok（既不降级也不升级）
            int failAt = body.IndexOf("hash self-check FAILED", StringComparison.Ordinal);
            Assert.True(failAt > loopAt, "世界态 FAILED 必须落在缺失计算之后（不能被菜单分支吞掉）");
            string worldTail = body.Substring(loopAt);
            Assert.Contains("LogError(", worldTail);
            Assert.Contains("永久消失", worldTail);
            // 结构锁：世界态尾部（缺失计算之后的世界路径）不得引用一次性闩 —— 「世界态不被闩吞」
            Assert.DoesNotContain("s_loggedHashCheckMenuSkip", worldTail);
            Assert.Contains("hash self-check ok prefabs=", body);
        }

        [Fact]
        public void HashTableWrite_CoversJotunnPathAndDirectFallback()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void RegisterIntoObjectDb(");
            Assert.NotEmpty(body);

            // 1) Jotunn 官方入口（直写 m_items + m_itemByHash）
            Assert.Contains("im.RegisterItemInObjectDB(clone);", body);
            // 2) 直写兜底：m_items + 私有 m_itemByHash（ObjectDB 只在 Awake/CopyOtherDB 重建这两张表）
            Assert.Contains("db.m_items", body);
            Assert.Contains("EnsureItemByHash(db)", body);
            // 3) 终检 LogError
            Assert.Contains("objectdb register FAILED", body);
            Assert.Contains("LogError(", body);

            string byHash = ExtractMethodBody(items, "private static System.Collections.Generic.Dictionary<int, GameObject> ItemByHash(");
            Assert.Contains("\"m_itemByHash\"", byHash);
            Assert.Contains("System.Reflection.BindingFlags.NonPublic", byHash);
        }

        [Fact]
        public void Ensure_RegistersBareItemsEvenWithoutPrefabManager()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void Ensure()");
            Assert.NotEmpty(body);

            // 提前注册在 Ensure 里也要跑，且必须排在 PrefabManager 判空之前（pm 为 null 时也要能补登）
            int bareAt = body.IndexOf("RegisterBareItems(\"Ensure\", null);", StringComparison.Ordinal);
            int pmAt = body.IndexOf("var pm = PrefabManager.Instance;", StringComparison.Ordinal);
            Assert.True(bareAt >= 0, "Ensure 未跑裸克隆补登");
            Assert.True(pmAt > bareAt, "裸克隆补登必须早于 PrefabManager 就绪判断");

            // 完整升级仍要做（在同一个 prefab 实例上补全，不新建），并且必须触发重放排空
            Assert.Contains("UpgradeItem(pm, RingName", body);
            Assert.Contains("ItemLoadReplay.DrainIfReady();", body);
            // 魂环本体视觉没挂上不算完工（否则“视觉未挂”被永久当成已完成，不再重试）
            Assert.Contains("bool ringVisualOk = RingPrefab == null || ReferenceEquals(s_ringBodyVisualTarget, RingPrefab);", body);
        }

        [Fact]
        public void RingBodyVisual_NeverWritesNullMaterialAndRetriesUntilReady()
        {
            // 提前注册把本体视觉拉到 ObjectDB.Awake 早期窗口，而材质模板探针可能要 ZNetScene 才有料。
            // 因此：取不到材质时绝不写 null 材质（写了＝魂环本体永久不显示），也不计作已挂（要能重试）。
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void ApplyRingBodyVisual(");
            Assert.NotEmpty(body);

            Assert.Contains("Material body = ProcAssets.GetOrCreateSoulRingItemMaterial(50);", body);
            Assert.Contains("if (body != null)", body);
            Assert.Contains("ring body material not ready yet, will retry", body);
            // 反向锁：不得再把可能为 null 的材质直接写进渲染器
            Assert.DoesNotContain("mr.sharedMaterial = ProcAssets.GetOrCreateSoulRingItemMaterial(50);", body);
            Assert.DoesNotContain("mrs[i].sharedMaterial = ProcAssets.GetOrCreateSoulRingItemMaterial(50);", body);
        }

        [Fact]
        public void UpgradeItem_ReconfiguresExistingPrefabInsteadOfRebuilding()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static GameObject UpgradeItem(");
            Assert.NotEmpty(body);

            Assert.Contains("db.GetItemPrefab(name)", body);
            Assert.Contains("ConfigureItemPrefabShared(existing, display, kind);", body);
            Assert.Contains("ApplyRingBodyVisual(existing);", body);
            Assert.Contains("RegisterManually(existing, db);", body);
            // 只有“一个都没有”才允许 Build —— 否则两条路径会造出两个同名 prefab
            int buildAt = body.IndexOf("return Build(pm, name, display, kind);", StringComparison.Ordinal);
            int existingAt = body.IndexOf("if (existing != null)", StringComparison.Ordinal);
            Assert.True(existingAt >= 0 && buildAt > existingAt, "Build 只能作为「查无此 prefab」的兜底");
        }

        // ---------- 1b. P0：裸克隆生命周期卫生（无脏 ZDO / 不自毁 ZNetView） ----------

        [Fact]
        public void PrefabContainer_IsInactiveAndDontDestroyOnLoad()
        {
            // ZNetView.Awake（已反编译自核）：activeInHierarchy 时要么 CreateNewZDO(源名哈希)（脏 ZDO 进存档），
            // 要么在 ZDOMan.instance==null 时 Destroy(this) 自毁组件。非活动父节点是标准解（Jotunn 同构）。
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static Transform PrefabContainer()");
            Assert.NotEmpty(body);

            Assert.Contains("new GameObject(\"DouluoDalu_Prefabs\")", body);
            Assert.Contains("UnityEngine.Object.DontDestroyOnLoad(s_prefabContainer);", body);
            Assert.Contains("s_prefabContainer.SetActive(false);", body);

            // 顺序锁：先 DDOL 后失活（失活后再 DDOL 在无场景时会有边界问题，口径钉死）
            int ddolAt = body.IndexOf("DontDestroyOnLoad(s_prefabContainer);", StringComparison.Ordinal);
            int disableAt = body.IndexOf("SetActive(false);", StringComparison.Ordinal);
            Assert.True(ddolAt >= 0 && disableAt > ddolAt, "容器必须 DontDestroyOnLoad 之后再失活");
        }

        [Fact]
        public void BareClones_AllHangUnderInactiveContainerAndNeverUseForceDisableInit()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string food = StripComments(ReadSource("src", FoodFile));

            // 三处模板克隆（核心件 / 魂肴 / 祭坛 Piece）全部挂非活动容器，不留裸 Instantiate
            Assert.Contains("UnityEngine.Object.Instantiate(carrier, PrefabContainer())", items);
            Assert.Contains("UnityEngine.Object.Instantiate(source, PrefabContainer())", items);      // 祭坛
            Assert.Contains("UnityEngine.Object.Instantiate(source, JotunnItems.PrefabContainer())", food);
            Assert.DoesNotContain("UnityEngine.Object.Instantiate(carrier);", items);
            Assert.DoesNotContain("UnityEngine.Object.Instantiate(source);", items);
            Assert.DoesNotContain("UnityEngine.Object.Instantiate(source);", food);

            // 反向锁：绝不得用 forceDisableInit 自毁路径（那条分支是 Destroy(this)，模板会失去网络同步）
            Assert.DoesNotContain("m_forceDisableInit", items);
            Assert.DoesNotContain("m_forceDisableInit", food);
        }

        [Fact]
        public void ConfigureItemPrefabShared_SelfReferencesDropPrefab()
        {
            // 模板停在非活动容器里 Awake 不会跑，m_dropPrefab 不会自愈；
            // 它为 null 时 ItemData.Save 不写 prefab 名 → 条目下次存盘就消失。与魂肴侧口径对齐。
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static void ConfigureItemPrefabShared(");
            Assert.Contains("drop.m_itemData.m_dropPrefab = clone;", body);

            string food = StripComments(ReadSource("src", FoodFile));
            string foodBody = ExtractMethodBody(food, "private static void ConfigureFoodPrefabShared(");
            Assert.Contains("drop.m_itemData.m_dropPrefab = prefab;", foodBody);
        }

        [Fact]
        public void ObjectDbAwake_ResetsStaleFlagsOnNewInstance()
        {
            // 退菜单进第二个世界 → 新 ObjectDB → 上一轮的完工/已登记标志必须全部复位
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void OnObjectDbAwake(");
            Assert.NotEmpty(body);

            Assert.Contains("if (ReferenceEquals(s_currentObjectDb, db)) return;", body);
            Assert.Contains("s_fullyUpgraded = false;", body);
            Assert.Contains("s_recipesAdded = false;", body);
            Assert.Contains("s_altarPieceAdded = false;", body);
            Assert.Contains("s_ringBodyVisualTarget = null;", body);
            Assert.Contains("SoulFoodRuntime.ResetPrefabCache(", body);

            // postfix 里必须接上，且早于提前注册（复位后才能正确重登）
            string postfix = ExtractMethodBody(items, "static void Postfix(ObjectDB __instance)");
            int resetAt = postfix.IndexOf("JotunnItems.OnObjectDbAwake(__instance);", StringComparison.Ordinal);
            int bareAt = postfix.IndexOf("JotunnItems.RegisterBareItems(", StringComparison.Ordinal);
            Assert.True(resetAt >= 0 && bareAt > resetAt, "换代复位必须先于提前注册");
        }

        // ---------- 2. Build 早退分支必须有日志 ----------
        [Fact]
        public void Build_EveryEarlyReturnLogs()
        {
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "private static GameObject Build(");
            Assert.NotEmpty(body);

            // 三个静默早退点（载体缺失 / PrefabManager 未就绪 / 克隆返回 null）都必须留下证据
            Assert.Contains("aborted: carrier prefab", body);
            Assert.Contains("aborted: PrefabManager is null", body);
            Assert.Contains("aborted: CreateClonedPrefab returned null", body);

            // 反向锁：方法体内不得再出现「无日志的裸 return null」——每个 return null 所在的块，
            // 从最近的 '{' 到它之间必须有一次日志调用（防止将来又添一个静默早退）
            AssertEveryReturnNullIsLogged(body);
            Assert.Contains("build \" + name + \" failed", body);
        }

        /// <summary>逐个 return null; 检查它所在块（最近一个 '{' 到它之间）内是否有日志调用。</summary>
        private static void AssertEveryReturnNullIsLogged(string body)
        {
            int at = 0;
            int seen = 0;
            while (true)
            {
                int hit = body.IndexOf("return null;", at, StringComparison.Ordinal);
                if (hit < 0) break;
                int brace = body.LastIndexOf('{', hit);
                Assert.True(brace >= 0, "return null; 不在任何代码块内");
                string segment = body.Substring(brace, hit - brace);
                Assert.True(segment.Contains("Log.", StringComparison.Ordinal),
                    "Build 内存在无日志的裸 return null（又一次静默早退）：" + segment);
                seen++;
                at = hit + 1;
            }
            Assert.True(seen >= 4, "Build 内 return null; 数量异常（预期 3 个早退 + catch 共 4 处，实际 " + seen + "）");
        }

        // ---------- 3. 共享数据配置单源 ----------

        [Fact]
        public void ConfigureItemPrefabShared_IsSingleDefinitionUsedByBothPaths()
        {
            string items = StripComments(ReadSource("src", ItemsFile));

            // 定义只有一处
            Assert.Equal(1, CountOf(items, "private static void ConfigureItemPrefabShared("));

            // 三条构建/升级路径全部委托给同一函数（Jotunn Build / 提前注册 / 升级）
            Assert.Contains("ConfigureItemPrefabShared(clone, display, kind);", ExtractMethodBody(items, "private static GameObject Build("));
            Assert.Contains("ConfigureItemPrefabShared(clone, display, kind);", ExtractMethodBody(items, "private static GameObject BareRegisterOne("));
            Assert.Contains("ConfigureItemPrefabShared(existing, display, kind);", ExtractMethodBody(items, "private static GameObject UpgradeItem("));

            string body = ExtractMethodBody(items, "private static void ConfigureItemPrefabShared(");
            // 关键共享字段口径写在这一个函数里（不许在别处再写一份）
            Assert.Contains("sd.m_name = display;", body);
            Assert.Contains("sd.m_maxStackSize =", body);
            Assert.Contains("sd.m_teleportable = true;", body);
            Assert.Contains("drop.m_autoPickup = kind != DdItemKind.Ring;", body);
        }

        [Fact]
        public void SoulFoodBareRegister_ReusesSingleSourceConfig()
        {
            string food = StripComments(ReadSource("src", FoodFile));
            string body = ExtractMethodBody(food, "public static void RegisterBarePrefabs(");
            Assert.NotEmpty(body);

            // 魂肴两侧同样共用 ConfigureFoodPrefabShared（禁第二份字段口径）
            Assert.Contains("ConfigureFoodPrefabShared(", body);
            Assert.Equal(1, CountOf(food, "private static void ConfigureFoodPrefabShared("));

            // 幂等：已在 ObjectDB 就重配 + 补登
            Assert.Contains("if (existing != null)", body);
            Assert.Contains("JotunnItems.RegisterPrefabManually(existing);", body);

            // 改名先于登记 + 复制失败必须 LogError
            int renameAt = body.IndexOf("clone.name = recipe.Prefab;", StringComparison.Ordinal);
            int registerAt = body.IndexOf("JotunnItems.RegisterPrefabManually(clone);", StringComparison.Ordinal);
            Assert.True(renameAt >= 0 && registerAt > renameAt, "魂肴也必须先改名再登记");
            Assert.Contains("LogError(", body);
        }

        // ---------- 4. 选项3：兜底重放补丁 ----------

        [Fact]
        public void ReplayPatch_TargetsExactlyThePrivateAddItemByHashOverload()
        {
            string src = StripComments(ReadSource("src", ReplayFile));
            string norm = NormalizeWhitespace(src);

            // 精确 targeting：Inventory + "AddItem" + 14 个实参类型（对照 ILSpy Inventory.cs:1051 核过）。
            // 少一个/错一个类型 → Harmony 解析到别的重载（例如 3 参 ItemData 版）→ 读档链根本没兜住。
            Assert.Contains("[HarmonyPatch(typeof(Inventory), \"AddItem\", new Type[]", norm);
            Assert.Contains("public static class PatchInventoryAddItemReplay", src);

            // 白空格归一后数**两份**完整类型序列：①HarmonyPatch 属性处 ②运行期 AccessTools 用的字段数组。
            // （历史漏洞：旧锁只咬 8 空格缩进的属性处，把字段数组的 Vector2i 改成 Vector3 也能全绿 = 假绿，
            //   而那会让 AccessTools.Method 返回 null → 兜底完全失效 → 回到丢档。）
            const string signatureSeq = "typeof(int), typeof(int), typeof(float), typeof(Vector2i), typeof(bool), typeof(int), typeof(int), typeof(long), typeof(string), typeof(Dictionary<string, string>), typeof(int), typeof(bool), typeof(bool), typeof(bool)";
            Assert.Equal(2, CountOf(norm, signatureSeq));

            // 且字段数组必须真被 AccessTools 消费（防「声明了没人用」）
            Assert.Contains("public static readonly Type[] AddItemByHashSignature = new Type[]", norm);
            Assert.Contains("AccessTools.Method(typeof(Inventory), \"AddItem\", AddItemByHashSignature)", norm);
        }

        [Fact]
        public void ReplayPrefix_InterceptsOnlyWhenPrefabMissing()
        {
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "static bool Prefix(Inventory __instance");
            Assert.NotEmpty(body);

            // prefab 在场一律零干预；缺失才接管（跳过原版丢弃分支）并显式置 __result=false
            Assert.Contains("if (!ItemLoadReplay.ShouldIntercept(prefabHash)) return true;", body);
            Assert.Contains("__result = ItemLoadReplay.HandleMiss(", body);
            Assert.Contains("return false;", body);

            string should = ExtractMethodBody(src, "public static bool ShouldIntercept(");
            Assert.Contains("if (!s_initialized || s_inReplay) return false;", should);
            Assert.Contains("s_queue.IsKnownPrefab(prefabHash)", should);
            Assert.Contains("return db.GetItemPrefab(prefabHash) == null;", should);
        }

        [Fact]
        public void ReplayHandleMiss_EnqueuesInsteadOfDroppingItem()
        {
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "internal static bool HandleMiss(");
            Assert.NotEmpty(body);

            // 全部实参逐字搬进 PendingItemLoad（含 customData 深拷）
            Assert.Contains("PrefabHash = prefabHash,", body);
            Assert.Contains("Durability = durability,", body);
            Assert.Contains("PosX = pos.x,", body);
            Assert.Contains("PosY = pos.y,", body);
            Assert.Contains("CrafterId = crafterId,", body);
            Assert.Contains("SkipValidPositionCheck = skipValidPositionCheck", body);
            Assert.Contains("item.CustomData[kv.Key] = kv.Value;", body);

            // 入队 / 重复 / 满 / 非法 四种结局都有明账，绝不静默
            Assert.Contains("s_queue.TryEnqueue(inventory, item, out entry);", body);
            Assert.Contains("ItemReplayEnqueue.Duplicate", body);
            Assert.Contains("ItemReplayEnqueue.Full", body);
            Assert.Contains("LogError(", body);
            Assert.Contains("return false;", body);
        }

        [Fact]
        public void ReplayDrain_RetriesExactPositionThenFreeSlotAndLogsFailures()
        {
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "public static void DrainIfReady()");
            Assert.NotEmpty(body);

            // 就绪判定 = prefab 哈希此刻查得到
            Assert.Contains("s_queue.CollectReady(hash => db.GetItemPrefab(hash) != null)", body);

            // 原位优先 → 被占升阶 → 同序首个空位回落 → 失败 LogError 并按上限收口
            Assert.Contains("ItemReplayStage.ExactPosition", body);
            Assert.Contains("s_queue.EscalateToAnyPosition(entry);", body);
            Assert.Contains("FreeSlotRules.FindFirstFree(", body);
            Assert.Contains("s_queue.MarkSucceeded(entry);", body);
            Assert.Contains("s_queue.MarkAttemptFailed(entry);", body);
            Assert.Contains("replay attempt FAILED", body);

            // 重放期间必须自锁，防重入再入队
            Assert.Contains("s_inReplay = true;", body);
            Assert.Contains("s_inReplay = false;", body);
        }

        [Fact]
        public void ReplayDrain_DefersOnFullInventoryInsteadOfDroppingItem()
        {
            // M2：满格（24/24 常见）是「暂时不可行」不是「不可恢复」——不得 MarkAbandoned、不得消耗尝试次数，
            // 必须留着等玩家腾格；且「满格」与「参数非法」是两条不同的账。
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "public static void DrainIfReady()");

            int fullAt = body.IndexOf("if (!slot.Valid)", StringComparison.Ordinal);
            Assert.True(fullAt >= 0, "drain 缺少满格分支");
            int deferAt = body.IndexOf("s_queue.DeferForFullInventory(entry)", fullAt, StringComparison.Ordinal);
            Assert.True(deferAt > fullAt, "满格分支未调用 DeferForFullInventory");
            // 满格分支内不得出现弃件/计数
            int branchEnd = body.IndexOf("continue;", deferAt, StringComparison.Ordinal);
            Assert.True(branchEnd > deferAt, "满格分支未 continue（会落入后续弃件路径）");
            string fullBranch = body.Substring(fullAt, branchEnd - fullAt);
            Assert.DoesNotContain("MarkAbandoned", fullBranch);
            Assert.DoesNotContain("MarkAttemptFailed", fullBranch);
            // 两条不同的明账
            Assert.Contains("replay DEFERRED (inventory full", fullBranch);
            Assert.Contains("replay DROPPED (owner inventory gone/stale world)", body);
            Assert.Contains("LogError(", fullBranch);
        }

        [Fact]
        public void ReplayDrain_VerifiesOwnerIdentityBeforeReplaying()
        {
            // M1：Inventory 是普通 C# 类（销毁后引用不变 null），因此必须靠「本地玩家背包实例身份」+
            // 「世界世代」判活；失效 owner 条目不得静默 Remove（必须 LogError）。
            string src = StripComments(ReadSource("src", ReplayFile));
            string drain = ExtractMethodBody(src, "public static void DrainIfReady()");
            Assert.Contains("if (!IsOwnerUsable(inventory, entry.Item))", drain);
            Assert.Contains("s_queue.MarkAbandoned(entry);", drain);
            Assert.Contains("replay DROPPED (owner inventory gone/stale world)", drain);
            // MAJ-1（闸门）：生产装配点锁——回落空位必须清装备态（CopyForSlot 第4参 clearEquipped:true），
            // 只锁 Core 纯函数不够：装配点改 false 会造成「装备着又在格子里」双算而全量仍绿。
            Assert.Contains("entry.Item.CopyForSlot(slot.X, slot.Y, false, true)", drain);

            string usable = ExtractMethodBody(src, "private static bool IsOwnerUsable(");
            Assert.Contains("if (item.WorldEpoch != s_worldEpoch) return false;", usable);
            Assert.Contains("if (item.OwnerWasLocalPlayer)", usable);
            Assert.Contains("return ReferenceEquals(player.GetInventory(), inventory);", usable);

            // 入队时就记下「这是不是本地玩家背包」（否则重放时无从判身份）
            string miss = ExtractMethodBody(src, "internal static bool HandleMiss(");
            Assert.Contains("item.OwnerWasLocalPlayer = localPlayer != null && ReferenceEquals(localPlayer.GetInventory(), inventory);", miss);
            Assert.Contains("WorldEpoch = s_worldEpoch", miss);

            // 世界就绪门：不在世界里既不清也不重放（清会把条目当「owner 已死」误丢）
            string drainHead = ExtractMethodBody(src, "public static void DrainIfReady()");
            int sceneGuardAt = drainHead.IndexOf("if (ZNetScene.instance == null) return;", StringComparison.Ordinal);
            int collectAt = drainHead.IndexOf("s_queue.CollectReady(", StringComparison.Ordinal);
            Assert.True(sceneGuardAt >= 0 && collectAt > sceneGuardAt, "drain 必须先判「是否在世界里」，否则退世界瞬间会误弃条目");

            // Tick 必须真接线 DropWhere（历史漏洞：Core 有 DropWhere 但全仓无生产调用点 = 死代码）
            string tick = ExtractMethodBody(src, "public static void Tick()");
            Assert.Contains("TrackWorldTransition();", tick);
            Assert.Contains("s_queue.DropWhere(", tick);
            // ADV-1（闸门）：Tick 清理谓词必须带世界世代子句——否则旧世代条目滞留队列，日志口径失真。
            Assert.Contains("item.WorldEpoch == s_worldEpoch", tick);
            Assert.Contains("stale replay entr", tick);
            Assert.Contains("LogError(", tick);
        }

        [Fact]
        public void ReplayWorldEpoch_BumpsOnlyOnWorldExit()
        {
            // 世代只在「退世界」+1：进世界不加，才能保证新世界里录入的条目世代==当前世代（不与进世界那一帧抢跑）
            string src = StripComments(ReadSource("src", ReplayFile));
            string body = ExtractMethodBody(src, "private static void TrackWorldTransition()");
            int bumpAt = body.IndexOf("s_worldEpoch++;", StringComparison.Ordinal);
            Assert.True(bumpAt > 0, "TrackWorldTransition 未推进世代");
            int inWorldReturn = body.IndexOf("if (inWorld) return;", StringComparison.Ordinal);
            Assert.True(inWorldReturn > 0 && inWorldReturn < bumpAt, "进世界不得改世代（必须在 +1 之前 return）");
            Assert.Contains("bool inWorld = ZNetScene.instance != null && Hud.instance != null;", body);
        }

        [Fact]
        public void ReplayTemporaryInventory_IsNotQueued()
        {
            // 临时背包（new Inventory(true)）走 AddTempItem，条目本就不落档，入队重放只会变成假成功
            string src = StripComments(ReadSource("src", ReplayFile));
            string miss = ExtractMethodBody(src, "internal static bool HandleMiss(");
            Assert.Contains("if (IsTemporaryInventory(inventory))", miss);

            int tempAt = miss.IndexOf("if (IsTemporaryInventory(inventory))", StringComparison.Ordinal);
            int enqueueAt = miss.IndexOf("s_queue.TryEnqueue(inventory, item, out entry);", StringComparison.Ordinal);
            Assert.True(tempAt >= 0 && enqueueAt > tempAt, "临时背包判断必须早于入队");
            Assert.Contains("m_temoraryInventory", src);
        }

        [Fact]
        public void ReplayWiring_InitializedAtAwakeAndTickedEveryFrame()
        {
            string plugin = StripComments(ReadSource("src", "DouluoDalu.cs"));

            // 白名单在 Awake 早期初始化（先于任何读档入包）
            int initAt = plugin.IndexOf("ItemLoadReplay.Initialize();", StringComparison.Ordinal);
            Assert.True(initAt >= 0, "插件 Awake 未初始化重放白名单");

            // Update 顶部驱动（节流语义在 Tick 内部），且不受模块总开关影响
            string update = ExtractMethodBody(plugin, "void Update()");
            int tickAt = update.IndexOf("ItemLoadReplay.Tick();", StringComparison.Ordinal);
            int cfgAt = update.IndexOf("if (!CfgEnabled.Value) return;", StringComparison.Ordinal);
            Assert.True(tickAt >= 0, "Update 未驱动 ItemLoadReplay.Tick()");
            Assert.True(cfgAt > tickAt, "重放驱动必须在 CfgEnabled 早退之前（否则关模块就等于放弃读档条目）");
        }

        // ---------- 2b. 载体就绪门：ObjectDB 未 populate 时不许尝试 build ----------

        [Fact]
        public void ItemBuild_DeferredUntilCarrierReady()
        {
            // 根因（端内-1 / DS server-load 唯一红）：Ensure 在 PrefabManager 就绪时无条件对 5 件物品调
            // UpgradeItem→Build，而 Build 只以「ObjectDB 能否取到载体 Amber」为前置；菜单相位/DS 预世界的
            // ObjectDB 尚未 populate（FejdStartup.SetupObjectDB 的 AddComponent<ObjectDB> 立即跑 Awake）→
            // 5 次必败 = 5 条 Error + 1 条 fallback 警告。修法 = Ensure 级载体就绪门（与 Build 载体前置语义等价，
            // 另加 instance 空判防护；Build 不调用该谓词）。
            string items = StripComments(ReadSource("src", ItemsFile));
            string body = ExtractMethodBody(items, "public static void Ensure()");
            Assert.NotEmpty(body);

            // 1) 门在构建之前：carrierReady 必须在第一次 UpgradeItem 之前算出来
            int gateAt = body.IndexOf("bool carrierReady = CarrierPrefabReady();", StringComparison.Ordinal);
            int buildAt = body.IndexOf("UpgradeItem(pm, RingName", StringComparison.Ordinal);
            Assert.True(gateAt >= 0, "Ensure 缺载体就绪门（菜单相位会继续尝试 build）");
            Assert.True(buildAt > gateAt, "载体就绪门必须先于物品构建");

            // 2) 门是「判据单源谓词」，不是场景名字面量（场景名只可用于日志分档）
            Assert.Contains("if (carrierReady)", body);

            // 3) 未就绪分支：一次性 INFO（Ensure 每 2 秒一轮，不加闩就变新刷屏）
            Assert.Contains("s_loggedBuildDeferred", body);
            Assert.Contains("item build deferred", body);

            // 4) fallback 警告同门控：未就绪不许再报「registration failed」
            Assert.Contains("carrierReady && !itemsOk", body);

            // 5) 谓词本体与 Build 取载体同一句（ObjectDB.instance + GetItemPrefab(AmberName)），另带 instance 空判
            string ready = ExtractMethodBody(items, "private static bool CarrierPrefabReady()");
            Assert.NotEmpty(ready);
            Assert.Contains("ObjectDB.instance", ready);
            Assert.Contains("GetItemPrefab(AmberName)", ready);

            // 6) 一次性闩必须随换代复位（否则第二个世界静默且不再告警）
            string reset = ExtractMethodBody(items, "public static void OnObjectDbAwake(");
            Assert.Contains("s_loggedBuildDeferred = false;", reset);

            // 7) 结构锁（变异实证靶面）：5 次 UpgradeItem **逐个**核「在 if (carrierReady) 块内」——
            //    只锁首尾调用点 + 总数挡不住「中间三次移到 if 之前/之后」（首尾次序与总数都不变 ⇒ 假绿），
            //    所以每个调用点都拿块本身核一遍（SourceLockKit.IsInsideBracedBlock）。
            Assert.Equal(5, CountOf(body, "= UpgradeItem(pm,"));
            int ifReadyAt = body.IndexOf("if (carrierReady)", StringComparison.Ordinal);
            Assert.True(ifReadyAt >= 0, "Ensure 缺 if (carrierReady) 块");
            string[] upgradeCalls =
            {
                "RingPrefab = UpgradeItem(pm,", "BonePrefab = UpgradeItem(pm,", "BottlePrefab = UpgradeItem(pm,",
                "StoragePrefab = UpgradeItem(pm,", "SealedRingPrefab = UpgradeItem(pm,",
            };
            int prevCallAt = ifReadyAt;
            foreach (string call in upgradeCalls)
            {
                int callAt = body.IndexOf(call, StringComparison.Ordinal);
                Assert.True(callAt > prevCallAt, "UpgradeItem 调用点缺失或顺序异常：" + call);
                Assert.True(SourceLockKit.IsInsideBracedBlock(body, ifReadyAt, callAt),
                    "每次 UpgradeItem 都必须在 if (carrierReady) 块内（门不许漏掉任何一件物品）：" + call);
                prevCallAt = callAt;
            }
            // 块内恰好这 5 次升级（防「门里留 5 次、门外又补一遍」式双份构建）
            string readyBlock = SourceLockKit.SliceBracedBlock(body, body.IndexOf('{', ifReadyAt));
            Assert.NotEmpty(readyBlock);
            Assert.Equal(5, CountOf(readyBlock, "= UpgradeItem(pm,"));

            // 8) 第二道保险（A′）：Build 自己按场景分档——菜单相位不报 Error，世界态照旧 LogError。
            //    单靠「文案在 if (IsMainScene()) 之后」证明力不足：把世界态 Log.LogError 换成 LogInfo，文案仍在那句
            //    字符串里 ⇒ 旧断言照旧绿。所以日志**级别**必须与分支结构绑死：世界态块内必须出现 LogError 且不许有
            //    LogInfo；else 块内必须出现 LogInfo 且不许有 LogError（级别一改，两条断言同时红）。
            string build = ExtractMethodBody(items, "private static GameObject Build(");
            int sceneAt = build.IndexOf("if (IsMainScene())", StringComparison.Ordinal);
            int errAt = build.IndexOf("aborted: carrier prefab", StringComparison.Ordinal);
            Assert.True(sceneAt >= 0, "Build 缺场景分档（第二道保险丢失）");
            Assert.True(errAt > sceneAt, "世界态载体缺失必须仍落 LogError（禁降级）");
            Assert.Contains("deferred (menu phase", build);

            string mainBlock = SourceLockKit.ExtractBracedBlockAfter(build, "if (IsMainScene())", "Build 世界态分支");
            Assert.NotEmpty(mainBlock);
            Assert.Contains("DouluoPlugin.Log.LogError(\"[JotunnItems] build \" + name + \" aborted: carrier prefab", mainBlock);
            Assert.DoesNotContain("LogInfo", mainBlock);

            string afterMain = build.Substring(build.IndexOf(mainBlock, StringComparison.Ordinal) + mainBlock.Length);
            string menuBlock = SourceLockKit.ExtractBracedBlockAfter(afterMain, "else", "Build 菜单分支");
            Assert.NotEmpty(menuBlock);
            Assert.Contains("DouluoPlugin.Log.LogInfo(\"[JotunnItems] build \" + name + \" deferred (menu phase", menuBlock);
            Assert.DoesNotContain("LogError", menuBlock);
        }

        [Fact]
        public void MenuPhaseOnceLatches_ResetPerObjectDb()
        {
            // 同族债（D3/D5）：菜单态降噪必须配一次性闩，且一次性闩/失败闩必须随 OnObjectDbAwake 换代复位。
            // s_loggedFail 原先不复位 = 第二个世界真失败不会再告警（静默复发）。
            string items = StripComments(ReadSource("src", ItemsFile));

            string bare = ExtractMethodBody(items, "public static void RegisterBareItems(");
            Assert.Contains("if (!s_loggedBareMenuSkip)", bare);
            Assert.Contains("s_loggedBareMenuSkip = true;", bare);

            string reset = ExtractMethodBody(items, "public static void OnObjectDbAwake(");
            Assert.Contains("s_loggedBareMenuSkip = false;", reset);
            Assert.Contains("s_loggedFail = false;", reset);
            Assert.Contains("s_loggedBuildDeferred = false;", reset);
        }

        // ---------- helpers ----------

        /// <summary>空白归一（连续空白压成一个空格并去首尾）：跨缩进做同构断言，防“只咬住某一处缩进”的假绿。</summary>
        private static string NormalizeWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool lastWasSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool isSpace = char.IsWhiteSpace(c);
                if (isSpace)
                {
                    if (!lastWasSpace) sb.Append(' ');
                    lastWasSpace = true;
                    continue;
                }
                lastWasSpace = false;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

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
