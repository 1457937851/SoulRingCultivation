using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B06 源码锁：可建祭坛注册成功后必须立刻刷新玩家「已知配方/已知建造件」。
    ///
    /// 背景（2026-12-17 诊断 D4）：原版锤子建造件要先被 `Player.UpdateKnownRecipesList()` 记进
    /// `m_knownRecipes` 才会在建造列表显示，而它要求玩家已认识该件全部材料；已认识的材料再捡起不触发
    /// 重算，`SetPlaceMode` 也不重算。本 mod 的 `EnsureRecipes()` 里 `RefreshPlayerKnownRecipes()`
    /// 排在 `EnsureAltarPiece()` 之前，祭坛注册成功后再没刷过 ⇒ 可能长期看不见「简易觉醒祭坛」。
    ///
    /// tests 工程不引用插件程序集（Unity/原版行为跑不了），这里只钉「顺序与接线」这类离线可证的事实：
    ///   ① `EnsureAltarPiece` 的成功分支（`if (!ok)` 早退块之后）恰有 1 次 `RefreshPlayerKnownRecipes()`，
    ///      且位置在 `RegisterManually` 之后；
    ///   ② 该刷新实现自身对 `Player.m_localPlayer == null` 提前 return（新调用点在 spawn 前也安全）。
    /// </summary>
    public sealed class AltarPieceKnownRecipesRefreshLockTests
    {
        [Fact]
        public void SourceLock_EnsureAltarPieceRefreshesKnownRecipesAfterRegistration()
        {
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // ① 成功分支必须有且仅有一次刷新调用（去注释后匹配，防只写在注释里）
            const string call = "RefreshPlayerKnownRecipes();";
            Assert.Equal(1, CountOf(body, call));
            int idxRefresh = body.IndexOf(call, StringComparison.Ordinal);

            // ② 必须在 AddPiece 失败早退块之后（失败分支不得刷新——clone 已被销毁，注册根本没成）
            int idxGuard = body.IndexOf("if (!ok)", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0, "EnsureAltarPiece 里找不到 AddPiece 结果守卫 if (!ok)");
            int openGuard = body.IndexOf('{', idxGuard);
            Assert.True(openGuard > idxGuard, "if (!ok) 块缺方法体");
            int closeGuard = SourceLockKit.FindMatchingBrace(body, openGuard);
            Assert.True(closeGuard > openGuard, "if (!ok) 块花括号不配平");
            Assert.True(idxRefresh > closeGuard, "刷新调用必须落在成功分支（if (!ok) 早退块之后）");

            // ③ 顺序：先置位/登记（s_altarPieceAdded / RegisterManually），再刷新已知列表
            int idxFlag = body.IndexOf("s_altarPieceAdded = true;", StringComparison.Ordinal);
            int idxRegister = body.IndexOf("RegisterManually(clone, null);", StringComparison.Ordinal);
            Assert.True(idxFlag >= 0 && idxRegister >= 0, "成功分支的置位/登记语句缺失");
            Assert.True(idxFlag < idxRegister, "s_altarPieceAdded = true 必须在 RegisterManually 之前（原有顺序）");
            Assert.True(idxRegister < idxRefresh, "RefreshPlayerKnownRecipes() 必须在 RegisterManually 之后（注册成功再刷新）");
        }

        [Fact]
        public void SourceLock_RefreshPlayerKnownRecipesIsNullSafeForLocalPlayer()
        {
            // 新调用点在 EnsureAltarPiece 注册成功那一刻（可能早于本地玩家 spawn）⇒ 被调方法必须自己判空。
            // 若哪天要去掉这个判空/改签名，请连同 EnsureAltarPiece 调用点一起评估（本锁会先红）。
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void RefreshPlayerKnownRecipes()");
            Assert.Contains("Player.m_localPlayer", body);
            Assert.Contains("if (player == null) return;", body);
        }

        [Fact]
        public void SourceLock_EnsureRecipesStillCallsEnsureAltarPiece()
        {
            // 对照锁：刷新补在 EnsureAltarPiece 内部；EnsureRecipes 对 EnsureAltarPiece 的调用点不得被删
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureRecipes()");
            Assert.Contains("EnsureAltarPiece();", body);
        }

        [Fact]
        public void SourceLock_EnsureAltarPieceRegistersIntoHammerPieceTableExplicitly()
        {
            // 2026-12-24 尘反馈：锤子建造菜单里搜不到「武魂祭坛」（自建祭坛件 `DdSimpleAwakenAltar`），debug 模式也搜不到。
            // 反编译 Jotunn 2.30 核实：`PieceManager.AddPiece(CustomPiece)` 只把件放进 `Pieces` 字典 + `PrefabManager.AddPrefab`，
            // 并不写 Hammer 的 `PieceTable.m_pieces`；真正写表的是 `RegisterInPieceTables()`→`RegisterCustomPiece`→
            // `RegisterPieceInPieceTable`，它只由 `ObjectDB.Awake` 的 Harmony Postfix `RegisterCustomData` 触发。
            // 我们的 `EnsureAltarPiece()` 跑得比 `ObjectDB.Awake` 晚（日志顺序：ObjectDB 早已初始化，之后才首访
            // `PieceManager.Instance` → Initializing PieceManager）⇒ 那次钩子早已跑过（当时 Pieces 为空）⇒
            // 件永远进不了 PieceTable ⇒ 锤子菜单搜不到。故 AddPiece 成功后必须显式调
            // `RegisterPieceInPieceTable`（Jotunn 公开方法，内部 `m_pieces.Contains(prefab)` 早退防重复）。
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // ① 成功分支必须有且仅有一次显式上表调用（表/分类取 cfg 同一份值，不另写字面量分叉）
            const string call = "pm.RegisterPieceInPieceTable(clone, cfg.PieceTable, cfg.Category);";
            Assert.Equal(1, CountOf(body, call));
            int idxCall = body.IndexOf(call, StringComparison.Ordinal);

            // ② 必须在 AddPiece 失败早退块（if (!ok) {...}）之后（失败分支 clone 已销毁，绝不能上表）
            int idxGuard = body.IndexOf("if (!ok)", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0, "EnsureAltarPiece 里找不到 AddPiece 结果守卫 if (!ok)");
            int openGuard = body.IndexOf('{', idxGuard);
            Assert.True(openGuard > idxGuard, "if (!ok) 块缺方法体");
            int closeGuard = SourceLockKit.FindMatchingBrace(body, openGuard);
            Assert.True(closeGuard > openGuard, "if (!ok) 块花括号不配平");
            Assert.True(idxCall > closeGuard, "RegisterPieceInPieceTable 必须落在成功分支（if (!ok) 早退块之后）");

            // ③ 顺序：先 RegisterManually（ObjectDB/ZNetScene）→ 再上 PieceTable → 最后 RefreshPlayerKnownRecipes
            int idxRegister = body.IndexOf("RegisterManually(clone, null);", StringComparison.Ordinal);
            int idxRefresh = body.IndexOf("RefreshPlayerKnownRecipes();", StringComparison.Ordinal);
            Assert.True(idxRegister >= 0 && idxRefresh >= 0, "成功分支的登记/刷新调用缺失");
            Assert.True(idxRegister < idxCall, "RegisterPieceInPieceTable 必须在 RegisterManually 之后");
            Assert.True(idxCall < idxRefresh, "RegisterPieceInPieceTable 必须在 RefreshPlayerKnownRecipes() 之前（刷已知列表时件得已在表里）");

            // ④ 失败兜底：调用必须包在 try/catch 里，且 catch 块必须有日志（不许空/silent catch，也不许裸调让异常拖垮已成功的注册）
            int idxTry = body.LastIndexOf("try\n", idxCall, StringComparison.Ordinal);
            Assert.True(idxTry >= 0 && idxTry < idxCall, "RegisterPieceInPieceTable 调用必须包在 try 里");
            int idxCatch = body.IndexOf("catch (Exception", idxCall, StringComparison.Ordinal);
            Assert.True(idxCatch > idxCall && idxCatch < idxRefresh, "RegisterPieceInPieceTable 之后缺少紧邻的 catch (Exception ...)");
            int openCatch = body.IndexOf('{', idxCatch);
            int closeCatch = SourceLockKit.FindMatchingBrace(body, openCatch);
            Assert.True(closeCatch > openCatch, "catch 块花括号不配平");
            string catchBlock = body.Substring(openCatch, closeCatch - openCatch + 1);
            Assert.Contains("DouluoPlugin.Log.LogWarning", catchBlock);
        }

        [Fact]
        public void SourceLock_EnsureAltarPieceCallsFixReferencesBeforePieceTableRegistration()
        {
            // 2026-12-25 尘反馈：装完第一次进世界开 debug 打开建造菜单报 NRE（重进世界后就好了）。
            // 根因：`PieceConfig.Requirements` 里的 Stone/Resin 是 Jotunn 用 `Mock<ItemDrop>.Create(Item)` 造的空壳
            // `JVLmock_Stone` / `JVLmock_Resin`（`m_itemData.m_shared == null`）。Jotunn 正常流程在
            // `ObjectDB.Awake` 钩子 → `RegisterInPieceTables` → `RegisterCustomPiece` 里调
            // `PiecePrefab.FixReferences(customPiece.FixReference)` 把 mock 换回真物品；我们跑得比那次钩子晚、
            // 又绕过了 RegisterCustomPiece 直接调 `RegisterPieceInPieceTable` ⇒ FixReferences 从未跑过 ⇒
            // 首次进世界建造菜单造按钮时原版 `BuildUiPieceButton.RefreshSearchTerm` 读
            // `requirement.m_resItem.m_itemData.m_shared.m_name` 抛 NRE（重进世界时 Jotunn 钩子已挂上、补跑 ⇒ 好了）。
            // 故必须在显式 RegisterPieceInPieceTable 之前自己补跑一次 `clone.FixReferences(false)`（try/catch 带告警）。
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            const string fixCall = "clone.FixReferences(false);";
            Assert.Equal(1, CountOf(body, fixCall));
            int idxFix = body.IndexOf(fixCall, StringComparison.Ordinal);

            // ① 必须在 AddPiece 成功分支（if (!ok) 早退块之后）
            int idxGuard = body.IndexOf("if (!ok)", StringComparison.Ordinal);
            Assert.True(idxGuard >= 0, "EnsureAltarPiece 里找不到 AddPiece 结果守卫 if (!ok)");
            int openGuard = body.IndexOf('{', idxGuard);
            int closeGuard = SourceLockKit.FindMatchingBrace(body, openGuard);
            Assert.True(closeGuard > openGuard, "if (!ok) 块花括号不配平");
            Assert.True(idxFix > closeGuard, "FixReferences 必须落在 AddPiece 成功分支（if (!ok) 早退块之后）");

            // ② 必须在显式 RegisterPieceInPieceTable 之前（否则上表时 mock 还在，首世界建造菜单 NRE 依旧）
            const string regCall = "pm.RegisterPieceInPieceTable(clone, cfg.PieceTable, cfg.Category);";
            int idxReg = body.IndexOf(regCall, StringComparison.Ordinal);
            Assert.True(idxReg > idxFix, "clone.FixReferences(false) 必须在 RegisterPieceInPieceTable 之前");
            int idxRefresh = body.IndexOf("RefreshPlayerKnownRecipes();", StringComparison.Ordinal);
            Assert.True(idxRefresh > idxReg, "顺序应为 FixReferences → RegisterPieceInPieceTable → RefreshPlayerKnownRecipes");

            // ③ 必须包在 try/catch 里且 catch 有 LogWarning（不许空/silent catch，也不许裸调拖垮注册）
            int idxTry = body.LastIndexOf("try\n", idxFix, StringComparison.Ordinal);
            Assert.True(idxTry >= 0 && idxTry < idxFix, "FixReferences 调用必须包在 try 里");
            int idxCatch = body.IndexOf("catch (Exception", idxFix, StringComparison.Ordinal);
            Assert.True(idxCatch > idxFix && idxCatch < idxReg, "FixReferences 之后缺少紧邻的 catch (Exception ...)");
            int openCatch = body.IndexOf('{', idxCatch);
            int closeCatch = SourceLockKit.FindMatchingBrace(body, openCatch);
            Assert.True(closeCatch > openCatch, "catch 块花括号不配平");
            string catchBlock = body.Substring(openCatch, closeCatch - openCatch + 1);
            Assert.Contains("DouluoPlugin.Log.LogWarning", catchBlock);
        }

        [Fact]
        public void SourceLock_EnsureAltarPieceCopiesGuardstoneBuildIcon()
        {
            // 2026-12-25 尘拍板：锤子建造菜单里祭坛的图标换成原版守护石（guard_stone）建造图标。
            // 原版 guard_stone prefab 带 Piece 组件，其 `m_icon` 就是原版菜单里守护石的图标（外链 Sprite，不在 data/Icons
            // 里 ⇒ 不动 71 张图标硬计数门禁）；cfg 未设 Icon ⇒ PieceConfig.Apply 不会覆盖。
            // 取不到时保持底 prefab 图标并告警一次（不静默）。
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            const string resolve = "VanillaAssetLookup.Resolve(AltarRingTowerRules.GuardstonePrefabName);";
            Assert.Equal(1, CountOf(body, resolve));
            Assert.Contains("guardstonePrefab.GetComponent<Piece>()", body);
            Assert.Contains("guardstonePiece != null ? guardstonePiece.m_icon : null;", body);
            Assert.Contains("piece.m_icon = guardstoneIcon;", body);
            Assert.Contains("guard_stone Piece icon unavailable, altar keeps base prefab icon", body);

            // 抄图标必须发生在 AddPiece 之前（IsValid 会查 m_icon 非空，且 AddPiece 后 prefab 已登记）
            int idxIcon = body.IndexOf("piece.m_icon = guardstoneIcon;", StringComparison.Ordinal);
            int idxAdd = body.IndexOf("pm.AddPiece(new CustomPiece(clone, cfg));", StringComparison.Ordinal);
            Assert.True(idxIcon > 0 && idxAdd > idxIcon, "抄守护石图标必须在 pm.AddPiece 之前");

            // cfg 仍不设 Icon（否则 PieceConfig.Apply 会把我们的图标覆盖回去）
            string cfgBlock = SourceLockKit.ExtractBracedBlockAfter(body, "new PieceConfig", "PieceConfig 初始化块");
            Assert.DoesNotContain("Icon", cfgBlock);
        }

        [Fact]
        public void SourceLock_EnsureAltarPieceDropsCloneCollidersKeepingGuardstoneConvexMeshCollider()
        {
            // 2026-12-25 碰撞口径（第二版）：复核原版 guard_stone prefab，其 MeshCollider 是凸包（m_Convex=True）⇒
            // AltarGuardstoneVisual 照抄成 convex=true；反编译原版 Player.UpdatePlacementGhost（落位偏移）与
            // CheckPlacementGhostVSPlayers 只跳过「非凸」MeshCollider（`if (!(meshCollider != null) ||
            // meshCollider.convex)`）、TestGhostClipping 的 Physics.ComputePenetration 也不支持非凸网格
            // ⇒ 凸包 MeshCollider 在放置流程里正常可用（snap / 支撑判定不依赖 clone 自带 Collider）。
            // 所以自建祭坛改为：移除 clone（stone_floor）自带的 Collider，保留 visual 里守护石的凸包 MeshCollider，
            // 让「按 E 交互 / 悬停射线」与「锤子放置」都走同一块凸包碰撞。
            // 关键安全点：① 必须在 visual 挂进 clone 之前取 clone 自己的 Collider（否则 GetComponentsInChildren 会把
            // visual 的凸包也扫进来删掉）；② visual 里没有 Collider（守护石取件/构建失败）时不动 clone 自带碰撞。
            string source = SourceLockKit.StripComments(ReadSource("src", "JotunnItems.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "private static void EnsureAltarPiece()");

            // ① 先判 visual 有没有碰撞（守护石凸包 / 兜底盒），有才移除 clone 自带碰撞
            Assert.Contains("bool visualHasCollider = visual.GetComponentInChildren<Collider>(true) != null;", body);
            string removeBlock = SourceLockKit.ExtractBracedBlockAfter(body, "if (visualHasCollider)", "移除 clone 碰撞守卫块");
            Assert.Contains("clone.GetComponentsInChildren<Collider>(true)", removeBlock);
            Assert.Contains("cloneCols[ci].enabled = false;", removeBlock);
            Assert.Contains("UnityEngine.Object.Destroy(cloneCols[ci]);", removeBlock);
            Assert.Contains("remove altar clone colliders failed: ", removeBlock);
            Assert.Contains("altar collider = guardstone convex MeshCollider, clone colliders removed=", removeBlock);
            // 移除块内不得碰 visual 的 Collider（凸包 MeshCollider 必须保留）
            Assert.DoesNotContain("visual.GetComponentsInChildren<Collider>", removeBlock);

            // ② 取 clone 自身 Collider 必须早于 visual 挂进 clone（顺序即安全边界）
            int idxCapture = body.IndexOf("clone.GetComponentsInChildren<Collider>(true)", StringComparison.Ordinal);
            int idxParent = body.IndexOf("visual.transform.SetParent(clone.transform, false);", StringComparison.Ordinal);
            Assert.True(idxCapture > 0 && idxParent > idxCapture, "clone 碰撞必须在 visual 挂进 clone 之前取出，否则会误删守护石凸包碰撞");

            // ③ 降级分支：visual 无碰撞时保留 clone 自带碰撞并告警（不静默）
            Assert.Contains("altar visual has no collider, keeping clone collider as fallback: ", body);

            // ④ 旧口径负锁：上一版「把视觉子树 Collider 全 Destroy」已删
            Assert.DoesNotContain("visualCols", body);
            Assert.DoesNotContain("visual.GetComponentsInChildren<Collider>(true)", body);
            Assert.DoesNotContain("remove altar visual colliders", body);
            Assert.DoesNotContain("visual.GetComponent<Collider>()", body);
            // clone 自带碰撞只在这一处移除（防重复/防漏网）
            Assert.Equal(1, CountOf(body, "cloneCols[ci].enabled = false;"));
            Assert.Equal(1, CountOf(body, "UnityEngine.Object.Destroy(cloneCols[ci]);"));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
