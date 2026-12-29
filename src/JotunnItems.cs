using System;
using Jotunn;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    public enum DdItemKind
    {
        Ring,
        Bone,
        RingBottle,
        RingStorage,
        SealedRing
    }

    // 用 Jotunn 注册全部斗罗专属物品 prefab（魂环 / 魂骨 / 聚环瓶 / 储环器 / 封存魂环）及配方
    public static class JotunnItems
    {
        public static GameObject RingPrefab;
        public static GameObject BonePrefab;
        public static GameObject BottlePrefab;
        public static GameObject StoragePrefab;
        public static GameObject SealedRingPrefab;

        public const string RingName = "DdSoulRing";
        public const string BoneName = "DdSoulBone";
        public const string BottleName = "DdRingBottle";
        public const string StorageName = "DdRingStorage";
        public const string SealedRingName = "DdSealedRing";

        /// <summary>原版载体物品：提前注册裸克隆**只**认这一个来源（不依赖 Jotunn PrefabManager 的任何就绪条件）。</summary>
        public const string AmberName = "Amber";

        /// <summary>本 mod 自建的全部物品 prefab 名（5 件核心物品；魂肴 5 件由 SoulFoodRules.Recipes 真源补上）。</summary>
        public static readonly string[] ItemPrefabNames = new string[]
        {
            RingName, BoneName, BottleName, StorageName, SealedRingName
        };

        private static float s_lastTry = -99f;
        private static bool s_loggedFail;
        // 载体未就绪（菜单相位/DS 预世界）跳过物品构建只报一次：Ensure 每 2 秒一轮，不加闩降噪会变成新刷屏
        private static bool s_loggedBuildDeferred;
        // 菜单态裸注册跳过同样只报一次（同族：Ensure 每 2 秒一轮会重复打同一句）
        private static bool s_loggedBareMenuSkip;
        private static bool s_recipesAdded;
        private static bool s_hooked;
        // 完整升级（共享数据重配 + 魂环本体视觉 + 配方 + 祭坛）跑完一次就置真：
        // 提前注册会把 5 件物品都塞进 ObjectDB，若仍用「引用非空」当完工判据，完整升级将永远不跑（视觉/配方丢失）。
        private static bool s_fullyUpgraded;
        private static bool s_loggedFullUpgrade;
        private static bool s_loggedHashCheckOk;
        // 菜单态跳过自检只报一次（Ensure 每 2 秒一轮，不加闩就会把降噪变成新刷屏）
        private static bool s_loggedHashCheckMenuSkip;
        private static string s_lastMissingSignature = "";
        private static bool s_loggedBareStart;
        private static bool s_loggedRingMatWait;
        private static GameObject s_ringBodyVisualTarget;
        // 模板停放容器（镜像 Jotunn PrefabManager.PrefabContainer：非活动 + DontDestroyOnLoad）
        private static GameObject s_prefabContainer;
        // 当前 ObjectDB 实例：Awake postfix 发现换了实例就把「已完成/已登记」类标志全部复位
        private static ObjectDB s_currentObjectDb;
        private static System.Reflection.FieldInfo s_itemByHashField;
        private static bool s_itemByHashFieldProbed;

        public static void HookEarly()
        {
            if (s_hooked) return;
            s_hooked = true;
            try
            {
                var t = typeof(PrefabManager);
                var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
                foreach (var fieldName in new string[] { "OnVanillaPrefabsAvailable", "OnPrefabsRegistered" })
                {
                    var f = t.GetField(fieldName, bf);
                    if (f == null) continue;
                    var act = f.GetValue(null) as Action;
                    act += Ensure;
                    f.SetValue(null, act);
                }
                DouluoPlugin.Log.LogInfo("[JotunnItems] early hook installed");
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] early hook failed: " + e.Message); }
        }

        public static void Ensure()
        {
            if (s_fullyUpgraded && SoulFoodRuntime.AllPrefabsAndEffectsReady)
            {
                CoopSyncManager.EnsureStatusEffects();
                return;
            }
            if (Time.time - s_lastTry < 2f) return;
            s_lastTry = Time.time;
            try
            {
                if (ObjectDB.instance == null) return;

                // (1) 不依赖 PrefabManager 的裸克隆补登：任何时点都幂等，缺谁补谁（存档身份靠它，不能等 Jotunn）
                RegisterBareItems("Ensure", null);

                // (2) Jotunn 就绪后做完整升级：共享数据重配 + 魂环本体视觉 + 配方 + 祭坛。
                //     升级是在**同一个** prefab 实例上补全，绝不另建第二个同名 prefab（两条路径唯一所有者是 ObjectDB 里那一个）。
                var pm = PrefabManager.Instance;
                if (pm != null)
                {
                    // 载体就绪门（与 Build 载体前置语义等价，另加 instance 空判防护）：菜单相位 / DS 预世界的 ObjectDB 还没 populate，
                    // 此刻走完整升级必然让 Build 失败（5 条 Error + 1 条 fallback 警告）。未就绪就不尝试 build，
                    // 下一轮 Ensure / 世界态 ObjectDB.Awake 自动重试（谓词判的就是 Build 取载体那一步，不挡本可成功的时点）。
                    bool carrierReady = CarrierPrefabReady();
                    if (carrierReady)
                    {
                        RingPrefab = UpgradeItem(pm, RingName, "魂环", DdItemKind.Ring);
                        BonePrefab = UpgradeItem(pm, BoneName, "魂骨", DdItemKind.Bone);
                        BottlePrefab = UpgradeItem(pm, BottleName, "聚环瓶", DdItemKind.RingBottle);
                        StoragePrefab = UpgradeItem(pm, StorageName, "储环器", DdItemKind.RingStorage);
                        SealedRingPrefab = UpgradeItem(pm, SealedRingName, "封存魂环", DdItemKind.SealedRing);
                    }
                    else if (!s_loggedBuildDeferred)
                    {
                        s_loggedBuildDeferred = true;
                        DouluoPlugin.Log.LogInfo("[ItemPersist] item build deferred: carrier \"" + AmberName + "\" not ready (menu phase)");
                    }

                    SoulFoodRuntime.EnsurePrefabsAndEffects(pm);
                    EnsureRecipes();
                    BoneWallRuntime.EnsurePrefab();

                    bool itemsOk = RingPrefab != null && BonePrefab != null && BottlePrefab != null && StoragePrefab != null && SealedRingPrefab != null;
                    // 魂环本体视觉没挂上（材质模板探针未就绪）不算完工：否则“视觉没挂”会被永久当成已完成而不再重试
                    bool ringVisualOk = RingPrefab == null || ReferenceEquals(s_ringBodyVisualTarget, RingPrefab);
                    s_fullyUpgraded = itemsOk && ringVisualOk && s_recipesAdded && SoulFoodRuntime.AllPrefabsAndEffectsReady;

                    if (s_fullyUpgraded && !s_loggedFullUpgrade)
                    {
                        s_loggedFullUpgrade = true;
                        DouluoPlugin.Log.LogInfo("[JotunnItems] registered ring=" + (RingPrefab != null)
                            + " bone=" + (BonePrefab != null)
                            + " bottle=" + (BottlePrefab != null)
                            + " storage=" + (StoragePrefab != null)
                            + " sealed=" + (SealedRingPrefab != null)
                            + " dbRing=" + (ObjectDB.instance.GetItemPrefab(RingName) != null)
                            + " dbBone=" + (ObjectDB.instance.GetItemPrefab(BoneName) != null));
                    }
                    else if (carrierReady && !itemsOk && !s_loggedFail)
                    {
                        s_loggedFail = true;
                        DouluoPlugin.Log.LogWarning("[JotunnItems] prefab registration failed (fallback to Amber)");
                    }
                }

                CoopSyncManager.EnsureStatusEffects();
                VerifyItemHashes("Ensure", ObjectDB.instance);
                // 注册就绪即排空读档暂存队列（选项3 兜底的重放触发点；Update 里另有一秒一次的机会）
                ItemLoadReplay.DrainIfReady();
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] failed: " + e.Message); }
        }

        /// <summary>
        /// 完整升级一件物品 prefab（幂等）：ObjectDB 里若已有同名 prefab（提前注册建的 / 上一轮建的），
        /// 就在**原实例**上把共享数据、魂环本体视觉与 ZNetScene 登记补齐，绝不重建；一个都没有才走 Jotunn Build。
        /// </summary>
        private static GameObject UpgradeItem(PrefabManager pm, string name, string display, DdItemKind kind)
        {
            var db = ObjectDB.instance;
            var existing = db != null ? db.GetItemPrefab(name) : null;
            if (existing == null) existing = CachedPrefab(kind);
            if (existing != null)
            {
                ConfigureItemPrefabShared(existing, display, kind);
                if (kind == DdItemKind.Ring) ApplyRingBodyVisual(existing);
                RegisterManually(existing, db);
                return existing;
            }
            return Build(pm, name, display, kind);
        }

        private static void EnsureRecipes()
        {
            if (s_recipesAdded || ObjectDB.instance == null || ZNetScene.instance == null) return;
            try
            {
                var im = ItemManager.Instance;
                if (im == null) return;

                bool bottleOk = EnsureOneRecipe(im, BottleName, BottlePrefab, BottleRecipeConfig());
                bool storageOk = EnsureOneRecipe(im, StorageName, StoragePrefab, StorageRecipeConfig());
                // 置位以两条都成功为前提（任一早退都不得置位，否则该世界本条配方永久缺失且不再重试）
                if (bottleOk && storageOk)
                {
                    s_recipesAdded = true;
                    RefreshPlayerKnownRecipes();
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] EnsureRecipes failed: " + e.Message);
            }
            // 觉醒祭坛单独 try：配方失败不应连带拖垮魂环/聚环瓶注册
            try { EnsureAltarPiece(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] EnsureAltarPiece failed: " + e.Message); }
        }

        private static ItemConfig BottleRecipeConfig()
        {
            return new ItemConfig
            {
                Name = "聚环瓶",
                Description = "黑森林青铜期一次性魂导容器：对着地面魂环按 [E] 封存带走，吸收后碎裂不返还。",
                CraftingStation = "piece_workbench",
                MinStationLevel = 2,
                Amount = 1,
                Requirements = new[]
                {
                    new RequirementConfig("Copper", 1, 0, false),
                    new RequirementConfig("Resin", 4, 0, false),
                    new RequirementConfig("GreydwarfEye", 2, 0, false)
                }
            };
        }

        private static ItemConfig StorageRecipeConfig()
        {
            return new ItemConfig
            {
                Name = "储环器",
                Description = "雪山银器期永久性魂导器：携带在身即可无限次将地面魂环按 [E] 封存进背包（优先于聚环瓶使用）。",
                CraftingStation = "forge",
                MinStationLevel = 2,
                Amount = 1,
                Requirements = new[]
                {
                    new RequirementConfig("Silver", 8, 0, false),
                    new RequirementConfig("Crystal", 5, 0, false),
                    new RequirementConfig("Obsidian", 6, 0, false),
                    new RequirementConfig("SurtlingCore", 2, 0, false)
                }
            };
        }

        /// <summary>
        /// 单条 mod 配方的「DB 同名去重 + 直接写 m_recipes + 现取引用」综合根治：
        /// 1) ObjectDB.m_recipes 已有同名 Recipe_…（上一世界 Jotunn prefix 灌入的 stale 实例）→ 只刷新字段，绝不重复 Add；
        /// 2) 没有 → 新建 Recipe 并**直接追加进 ObjectDB.m_recipes**（不等下次 ObjectDB.Awake，修首世界工作台无 mod 配方）；
        /// 3) m_item / m_craftingStation / m_resources 每次从当前 prefab / 当前 ZNetScene 现取（不缓存跨世界引用，修站点门槛失效）。
        /// </summary>
        private static bool EnsureOneRecipe(ItemManager im, string itemName, GameObject itemPrefab, ItemConfig cfg)
        {
            if (itemPrefab == null)
            {
                // 早退不静默：早退由调用方不置 s_recipesAdded，下轮 Ensure 仍会重试
                DouluoPlugin.Log.LogWarning("[JotunnItems] recipe skipped: item prefab not ready name=" + itemName);
                return false;
            }
            var db = ObjectDB.instance;
            if (db == null || db.m_recipes == null)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] recipe skipped: ObjectDB unavailable name=" + itemName);
                return false;
            }
            string recipeName = "Recipe_" + itemName;

            Recipe existing = null;
            for (int i = 0; i < db.m_recipes.Count; i++)
            {
                var r = db.m_recipes[i];
                if (r != null && r.name == recipeName) { existing = r; break; }
            }

            if (existing != null)
            {
                // DB 已有同名（上一世界 stale 实例）→ 刷新引用为当前世界对象，不重复 Add（修重复增长 + 站点失效）
                if (!RefreshRecipeFields(existing, itemPrefab, cfg)) return false;
                if (existing.m_item == null)
                {
                    // 对称守卫：新建分支有 LogError，这里同口径（防 itemPrefab 无 ItemDrop 时配方静默从面板消失）
                    DouluoPlugin.Log.LogError("[JotunnItems] recipe " + recipeName + " refreshed but m_item null (prefab has no ItemDrop)");
                    return false;
                }
                return true;
            }

            var recipe = ScriptableObject.CreateInstance<Recipe>();
            recipe.name = recipeName;
            if (!RefreshRecipeFields(recipe, itemPrefab, cfg)) return false;
            if (recipe.m_item == null)
            {
                DouluoPlugin.Log.LogError("[JotunnItems] recipe " + recipeName + " aborted: item prefab has no ItemDrop");
                return false;
            }
            db.m_recipes.Add(recipe);   // 直接写：不等下次 ObjectDB.Awake 的 Jotunn prefix（修首世界无配方）
            im.AddRecipe(new CustomRecipe(recipe, true, true));   // 进 Jotunn 缓存（CustomRecipe 按 name 去重，同名返回 false）
            return true;
        }

        /// <summary>把 Recipe 的全部引用字段刷成「当前世界对象」（m_item/m_craftingStation/m_resources 现取，绝不沿用跨世界 stale 引用）。材料解析失败返回 false 且不覆盖 m_resources（防减配永久化）。</summary>
        private static bool RefreshRecipeFields(Recipe recipe, GameObject itemPrefab, ItemConfig cfg)
        {
            var reqs = BuildRequirements(cfg.Requirements);
            if (reqs == null)
            {
                // 材料解析失败：不覆盖 m_resources（保留原值），由调用方返回 false → 本轮不置位、下轮重试
                return false;
            }
            recipe.m_item = itemPrefab.GetComponent<ItemDrop>();
            recipe.m_amount = cfg.Amount;
            recipe.m_enabled = true;
            // 站点现取：必须来自当前场景 ZNetScene（跨世界缓存旧 CraftingStation 会让 GetRequiredStation 返回 null → 门槛失效）
            recipe.m_craftingStation = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(cfg.CraftingStation)?.GetComponent<CraftingStation>() : null;
            recipe.m_minStationLevel = cfg.MinStationLevel;
            recipe.m_resources = reqs;
            return true;
        }

        /// <summary>
        /// 直接解析材料为当前 ObjectDB 的真实 ItemDrop（不用 Jotunn 的 mock：mock 依赖下一次 Awake 的 FixReferences，
        /// 而本仓把配方直接写进 m_recipes，不会再走那条灌入管线，mock 会残留成「永远查不到」的材料）。
        /// 任一材料查不到 → 返回 null（不返回残缺数组）：调用方不得拿少项材料覆盖 m_resources，否则减配配方永久化。
        /// </summary>
        private static Piece.Requirement[] BuildRequirements(RequirementConfig[] reqs)
        {
            var list = new System.Collections.Generic.List<Piece.Requirement>();
            if (reqs != null)
            {
                for (int i = 0; i < reqs.Length; i++)
                {
                    var rc = reqs[i];
                    if (rc == null || string.IsNullOrEmpty(rc.Item)) continue;
                    var item = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(rc.Item) : null;
                    var drop = item != null ? item.GetComponent<ItemDrop>() : null;
                    if (drop == null)
                    {
                        DouluoPlugin.Log.LogError("[JotunnItems] recipe requirement prefab missing: " + rc.Item);
                        return null;
                    }
                    list.Add(new Piece.Requirement
                    {
                        m_resItem = drop,
                        m_amount = rc.Amount,
                        m_amountPerLevel = rc.AmountPerLevel,
                        m_recover = rc.Recover
                    });
                }
            }
            return list.ToArray();
        }

        /// <summary>
        /// I节：首世界配方落在玩家 spawn 之后（Ensure 2s 节流），玩家 m_knownRecipes 已在 spawn 时算过一轮，
        /// 此刻配方虽已进 ObjectDB.m_recipes 但老角色面板不会自动重算（Player.m_knownRecipes 只在 Awake / 新站升级 /
        /// 新物料类型时重算，本 mod 全文无刷新调用）。镜像 Jotunn 口径：反射调 Player 的已知配方刷新方法
        /// （IL 核实 1.0.21：private void UpdateKnownRecipesList()，无参无重载），仅当本地玩家在场时。
        /// </summary>
        private static void RefreshPlayerKnownRecipes()
        {
            var player = Player.m_localPlayer;
            if (player == null) return;
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");
                if (m != null)
                {
                    m.Invoke(player, null);
                    DouluoPlugin.Log.LogInfo("[JotunnItems] known recipes refreshed after recipe registration");
                }
                else
                {
                    DouluoPlugin.Log.LogError("[JotunnItems] Player.UpdateKnownRecipesList not found — 首世界面板可能看不到 mod 配方");
                }
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[JotunnItems] known recipes refresh failed: " + e.Message);
            }
        }

        // ---------- 可自建武魂祭坛（零工作台门槛，锤子直接建造）----------
        // 天然祭坛不可破坏、不可移除；玩家自建版走正常 Piece 建造流程，可拆可修。
        public const string AltarPieceName = "DdSimpleAwakenAltar";
        public static GameObject AltarPrefab;
        private static bool s_altarIconFallbackLogged;
        private static bool s_altarPieceAdded;

        private static void EnsureAltarPiece()
        {
            if (s_altarPieceAdded) return;
            if (ObjectDB.instance == null || ZNetScene.instance == null) return;

            var pm = Jotunn.Managers.PieceManager.Instance;
            if (pm == null)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] PieceManager unavailable, altar piece skipped");
                return;
            }

            // 优先用石制件做底（更贴切祭坛），找不到就回退木地板，两都不在则记录跳过
            string[] bases = new string[] { "stone_floor", "stone_pillar", "wood_floor" };
            GameObject source = null;
            for (int i = 0; i < bases.Length && source == null; i++)
            {
                source = ZNetScene.instance.GetPrefab(bases[i]);
                if (source == null) DouluoPlugin.Log.LogWarning("[JotunnItems] altar base prefab missing: " + bases[i]);
            }
            if (source == null)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] no usable base prefab for altar piece");
                return;
            }

            // 同族硬化：祭坛也是「模板 prefab」克隆（Piece 带 ZNetView.m_persistent=true），此对点 ZDOMan 已存在，
            // 裸 Instantiate 会按源名（stone_floor/wood_floor）建出脏 ZDO 并持久化进世界档，同样挂到非活动容器。
            var clone = UnityEngine.Object.Instantiate(source, PrefabContainer());
            clone.name = AltarPieceName;
            var piece = clone.GetComponent<Piece>();
            if (piece == null)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] altar base has no Piece component: " + source.name);
                ZNetDestroyUtil.SafeDestroyZNet(clone);
                return;
            }
            // 改名安全性指引（2026-12-17 S7 实核，别看到「显示名进存档」就以为改名会毁档）：
            // 下面的 m_name（= 这里的显示名）会随 AddKnownPiece 写进玩家档的 m_knownRecipes，但原版
            // Player.UpdateKnownRecipesList() 会在 Player.Awake()（每次进世界/重生）与 OnInventoryChanged()
            // （任何背包变化）自动重跑，按「已认识的材料」（m_knownMaterial，同样存在角色档里）把本件重新记入
            // ⇒ 改显示名安全（老档最多重弹一次「解锁新建造件」提示 + m_knownRecipes 留一条旧名孤儿串）。
            // 真正不能改的是 prefab 名 AltarPieceName（已放置祭坛的 ZDO 存档身份）。
            piece.m_name = AwakenAltarNaming.DisplayNameZh;   // 直接给中文名（单源 Core.AwakenAltarNaming）：Localization.AddWord 是 private，Jotunn 的 $token 查不到就会原样显示
            piece.m_description = "自建" + AwakenAltarNaming.DisplayNameZh + "：靠近按 E 打开觉醒与洗练界面。";
            piece.m_canBeRemoved = true;
            piece.m_groundPiece = false;

            // 建造菜单图标（2026-12-25 尘拍板）：换成原版守护石（guard_stone）的建造图标。
            // 原版 guard_stone prefab 带 Piece 组件，它的 m_icon 就是原版锤子菜单里守护石的图标（Sprite 外链资源，
            // 不进 data/Icons ⇒ 不动图标目录 71 张硬计数门禁）。cfg 未设 Icon ⇒ PieceConfig.Apply 不会覆盖这里。
            // 取不到时保持底 prefab（stone_floor）的图标并告警一次（不静默）。
            try
            {
                GameObject guardstonePrefab = VanillaAssetLookup.Resolve(AltarRingTowerRules.GuardstonePrefabName);
                Piece guardstonePiece = guardstonePrefab != null ? guardstonePrefab.GetComponent<Piece>() : null;
                Sprite guardstoneIcon = guardstonePiece != null ? guardstonePiece.m_icon : null;
                if (guardstoneIcon != null)
                {
                    piece.m_icon = guardstoneIcon;
                    DouluoPlugin.Log.LogInfo("[JotunnItems] altar piece icon copied from guard_stone: " + guardstoneIcon.name);
                }
                else if (!s_altarIconFallbackLogged)
                {
                    s_altarIconFallbackLogged = true;
                    DouluoPlugin.Log.LogWarning("[JotunnItems] guard_stone Piece icon unavailable, altar keeps base prefab icon: " + source.name);
                }
            }
            catch (Exception ie)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] altar icon copy failed: " + ie.Message);
            }

            // 2026-12-24 尘拍板：祭坛外观整体替换为六环环塔（旧石台删除）。
            // 底 prefab（stone_floor 等）自带的石地板只有视觉网格——关闭其全部 Renderer 即可让石地板不可见；
            // 保留 MeshFilter/Collider/ZNetView/Piece 与 prefab 名（DdSimpleAwakenAltar）不动。
            // 已反编译核实（assembly_valheim Piece / Player.UpdatePlacementGhost）：放置定位与合法性判定
            // 只读 Collider（ClosestPoint / TestGhostClipping / OverlapSphere），不依赖 MeshRenderer 或网格包围盒。
            try
            {
                var baseRenderers = clone.GetComponentsInChildren<Renderer>(true);
                for (int ri = 0; ri < baseRenderers.Length; ri++)
                {
                    if (baseRenderers[ri] != null) baseRenderers[ri].enabled = false;
                }
            }
            catch (Exception re)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] hide altar base renderers failed: " + re.Message);
            }

            // 外观换成六环环塔（位于被隐藏的石地板原网格之上）
            try
            {
                var visual = DdAwakenAltar.BuildAltarVisuals("dd_altar_visual", false);
                if (visual != null)
                {
                    // 自建祭坛碰撞（2026-12-25 第二版口径）：交互与放置统一走 visual 里的守护石凸包 MeshCollider。
                    // 复核原版 guard_stone prefab：它的 MeshCollider 是凸包（m_Convex=True）⇒ 我们照抄出来的
                    // AltarGuardstoneVisual 碰撞也是 convex=true。反编译核实原版放置流程（Player.UpdatePlacementGhost
                    // 落位循环 / CheckPlacementGhostVSPlayers）只跳过「非凸」MeshCollider
                    // （`if (!(meshCollider != null) || meshCollider.convex)`）、TestGhostClipping 的
                    // Physics.ComputePenetration 也不支持非凸网格 ⇒ 凸包 MeshCollider 三种放置判定与射线悬停都正常支持。
                    // ⇒ clone（stone_floor）自带 Collider 全部移除（先关 enabled 再 Destroy：Destroy 是帧末延迟生效，
                    // 关掉 enabled 保证同一帧内也不再参与碰撞），只留 visual 里的守护石凸包 MeshCollider。
                    // 注意顺序：必须在 visual 挂进 clone 之前取 clone 自己的 Collider，否则会把 visual 的凸包也扫进来。
                    // visual 里没有任何 Collider（守护石取件/构建失败）时不动 clone 自带碰撞，保证仍能放置与交互。
                    bool visualHasCollider = visual.GetComponentInChildren<Collider>(true) != null;
                    if (visualHasCollider)
                    {
                        int removedCloneColliders = 0;
                        try
                        {
                            var cloneCols = clone.GetComponentsInChildren<Collider>(true);
                            for (int ci = 0; ci < cloneCols.Length; ci++)
                            {
                                if (cloneCols[ci] == null) continue;
                                cloneCols[ci].enabled = false;
                                UnityEngine.Object.Destroy(cloneCols[ci]);
                                removedCloneColliders++;
                            }
                        }
                        catch (Exception ce)
                        {
                            DouluoPlugin.Log.LogWarning("[JotunnItems] remove altar clone colliders failed: " + ce.Message);
                        }
                        DouluoPlugin.Log.LogInfo("[JotunnItems] altar collider = guardstone convex MeshCollider, clone colliders removed=" + removedCloneColliders);
                    }
                    else
                    {
                        DouluoPlugin.Log.LogWarning("[JotunnItems] altar visual has no collider, keeping clone collider as fallback: " + source.name);
                    }
                    visual.transform.SetParent(clone.transform, false);
                    visual.transform.localPosition = new Vector3(0f, 0.02f, 0f);
                    var visualAltar = visual.GetComponent<DdAwakenAltar>();
                    if (visualAltar != null) UnityEngine.Object.Destroy(visualAltar);  // 交互组件只留一个
                }
            }
            catch (Exception ve)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] altar visual build failed: " + ve.Message);
            }

            if (clone.GetComponent<DdAwakenAltar>() == null) clone.AddComponent<DdAwakenAltar>();

            var cfg = new PieceConfig
            {
                Name = AwakenAltarNaming.DisplayNameZh,
                Description = "靠近按 E 打开觉醒与洗练界面（洗练默认仅未吸收首个魂环前可用）。",
                PieceTable = "Hammer",
                Category = "Misc",
                // 零工作台门槛：不设 CraftingStation，开荒第一步就能自己搭一个
                Requirements = new[]
                {
                    new RequirementConfig("Stone", 8, 0, false),
                    new RequirementConfig("Resin", 4, 0, false)
                }
            };

            // 用 2 参数构造（3 参数重载会把 UnityEngine.AssetBundleModule 拖进程序集引用，
            // 而插件允许引用的程序集白名单里没有它）。该构造被 Jotunn 标记过时但行为就是 FixReference=true。
#pragma warning disable CS0618
            bool ok = pm.AddPiece(new CustomPiece(clone, cfg));
#pragma warning restore CS0618
            if (!ok)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] AddPiece returned false for altar");
                ZNetDestroyUtil.SafeDestroyZNet(clone);
                return;
            }

            AltarPrefab = clone;
            s_altarPieceAdded = true;
            RegisterManually(clone, null);
            // 「首次进世界打开建造菜单 NRE」根因修复（2026-12-25）：
            // PieceConfig.Requirements 生成时走 RequirementConfig.GetRequirement() → Mock<ItemDrop>.Create(Item)，
            // 造出来的是空壳 JVLmock_Stone / JVLmock_Resin（m_itemData.m_shared == null）。Jotunn 正常流程会在
            // ObjectDB.Awake 钩子 → RegisterInPieceTables → RegisterCustomPiece 里调 PiecePrefab.FixReferences(...)
            // 把 mock 换回真物品；但我们跑得比那次钩子晚（当时 Pieces 为空）、又绕过了 RegisterCustomPiece 直接调用
            // RegisterPieceInPieceTable ⇒ FixReferences 从未跑过。首次进世界锤子建造菜单造按钮时，原版
            // BuildUiPieceButton.RefreshSearchTerm 读 requirement.m_resItem.m_itemData.m_shared.m_name 就抛 NRE
            // （重进世界时 Jotunn 钩子已挂上、FixReferences 补跑，所以又好了）。
            // 故必须在显式 RegisterPieceInPieceTable 之前自己补跑一次（recursive=false 与 Jotunn 对 2 参 CustomPiece
            // 的 FixConfig 分支一致：mock 都在根节点 Piece.m_resources 里）。不修 ≈ 首次进世界建造菜单 NRE。
            try
            {
                clone.FixReferences(false);
            }
            catch (Exception fe)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] altar piece FixReferences failed: " + fe.Message);
            }
            // 进锤子建造菜单的关键一句（2026-12-24 修复「锤子里搜不到武魂祭坛」）：
            // Jotunn 的 AddPiece 只把件放进 Pieces 字典 + PrefabManager.AddPrefab，并不写 Hammer 的
            // PieceTable.m_pieces；真正写表的是 RegisterInPieceTables()，它只由 ObjectDB.Awake 的
            // Harmony Postfix（RegisterCustomData）触发。本方法跑在 ObjectDB.Awake 之后（日志顺序：
            // ObjectDB 早已初始化 → 才首访 PieceManager.Instance 打出 Initializing PieceManager），
            // 那次钩子早跑完了（当时 Pieces 还是空）⇒ 不显式补这一句，祭坛永远进不了 PieceTable，
            // 锤子建造菜单（含 debug 模式）都搜不到。
            // 幂等：RegisterPieceInPieceTable 内部 m_pieces.Contains(prefab) 早退防重复，缺 prefab 时自动
            // AddPrefab/RegisterToZNetScene，并 AddPieceCategory(category)；PieceTable/Category 取 cfg 里同一份
            // 值（PieceConfig setter 已归一化成内部名 "_HammerPieceTable" / "Misc"，GetPieceTable 认内部名）。
            try
            {
                pm.RegisterPieceInPieceTable(clone, cfg.PieceTable, cfg.Category);
            }
            catch (Exception pe)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] altar piece table registration failed: " + pe.Message);
            }
            // B06：原版锤子建造件只有先被 Player.UpdateKnownRecipesList 记进 m_knownRecipes 才会显示，
            // 且要求「已认识全部材料」；已认识的材料再捡起不触发重算，SetPlaceMode 也不重算。
            // EnsureRecipes() 里那次 RefreshPlayerKnownRecipes() 排在 EnsureAltarPiece() 之前 ⇒
            // 祭坛注册成功后必须再刷一次（复用同一实现，不写第二份反射）。
            RefreshPlayerKnownRecipes();
            DouluoPlugin.Log.LogInfo("[JotunnItems] altar piece registered base=" + source.name + " hash=" + clone.name.GetStableHashCode());
        }

        internal static void RegisterPrefabManually(GameObject clone)
        {
            RegisterManually(clone, null);
        }

        /// <summary>
        /// 幂等登记（可反复调用，只在状态真变化时打日志）：
        /// 1) ObjectDB：Jotunn 官方入口 RegisterItemInObjectDB（IL 已核：直写 m_items + m_itemByHash）；
        ///    该入口不可用（ItemManager 未就绪 / ObjectDB.instance 尚未赋值）时**直写兜底**——
        ///    m_items + 反射写私有 m_itemByHash（ObjectDB 只在 Awake/CopyOtherDB 由 UpdateRegisters 重建这两张表，
        ///    Awake 早已跑过，所以迟到的 m_items.Add 不会自动进哈希表，必须自己写）。
        /// 2) ZNetScene：m_prefabs + 私有 m_namedPrefabs[hash]（地面 ZDO 解析靠它）。
        /// 3) 终检：登记后仍查不到 → LogError（绝不静默，否则下一次存档照样丢条目）。
        /// </summary>
        private static void RegisterManually(GameObject clone, ObjectDB dbOverride)
        {
            try
            {
                if (clone == null) return;
                var db = dbOverride ?? ObjectDB.instance;
                if (db != null) RegisterIntoObjectDb(db, clone);

                var zns = ZNetScene.instance;
                if (zns != null)
                {
                    if (!zns.m_prefabs.Contains(clone)) zns.m_prefabs.Add(clone);
                    var f = typeof(ZNetScene).GetField("m_namedPrefabs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (f != null)
                    {
                        var dict = f.GetValue(zns) as System.Collections.Generic.Dictionary<int, GameObject>;
                        if (dict != null)
                        {
                            int hash = clone.name.GetStableHashCode();
                            GameObject current;
                            bool changed = !dict.TryGetValue(hash, out current) || current != clone;
                            dict[hash] = clone;
                            if (changed)
                                DouluoPlugin.Log.LogInfo("[JotunnItems] zdo hash " + clone.name + "=" + hash + " znet=" + (zns.GetPrefab(hash) != null));
                        }
                    }
                }
            }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] manual register failed: " + e.Message); }
        }

        private static void RegisterIntoObjectDb(ObjectDB db, GameObject clone)
        {
            if (db == null || clone == null) return;
            string name = clone.name;
            int hash = name.GetStableHashCode();
            if (db.GetItemPrefab(name) != null) return;

            try
            {
                var im = ItemManager.Instance;
                if (im != null) im.RegisterItemInObjectDB(clone);
            }
            catch (Exception re)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] RegisterItemInObjectDB failed: " + re.Message);
            }

            if (db.GetItemPrefab(name) == null)
            {
                if (db.m_items != null && !db.m_items.Contains(clone)) db.m_items.Add(clone);
                var byHash = EnsureItemByHash(db);
                if (byHash != null) byHash[hash] = clone;
            }

            if (db.GetItemPrefab(name) == null)
            {
                DouluoPlugin.Log.LogError("[JotunnItems] objectdb register FAILED name=" + name + " hash=" + hash + " byHashReady=" + (ItemByHash(db) != null));
            }
        }

        /// <summary>反射取 ObjectDB 私有哈希表（存档身份查找的唯一真源）。取不到返回 null 由调用方报错。</summary>
        private static System.Collections.Generic.Dictionary<int, GameObject> ItemByHash(ObjectDB db)
        {
            if (db == null) return null;
            if (!s_itemByHashFieldProbed)
            {
                s_itemByHashFieldProbed = true;
                s_itemByHashField = typeof(ObjectDB).GetField("m_itemByHash", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (s_itemByHashField == null)
                    DouluoPlugin.Log.LogError("[JotunnItems] ObjectDB.m_itemByHash field not found — 提前注册无法直写哈希表");
            }
            if (s_itemByHashField == null) return null;
            return s_itemByHashField.GetValue(db) as System.Collections.Generic.Dictionary<int, GameObject>;
        }

        /// <summary>同 <see cref="ItemByHash"/>，但表为 null 时现建一个并回写字段（Awake 尚未跑 UpdateRegisters 的极端时点）。</summary>
        private static System.Collections.Generic.Dictionary<int, GameObject> EnsureItemByHash(ObjectDB db)
        {
            var byHash = ItemByHash(db);
            if (byHash != null) return byHash;
            if (s_itemByHashField == null) return null;
            byHash = new System.Collections.Generic.Dictionary<int, GameObject>();
            s_itemByHashField.SetValue(db, byHash);
            DouluoPlugin.Log.LogWarning("[JotunnItems] ObjectDB.m_itemByHash was null — created fresh table for early registration");
            return byHash;
        }

        // ---------------- 选项4 主修：不依赖 Jotunn PrefabManager 的提前注册 ----------------

        /// <summary>
        /// 模板停放容器。必须**非活动**：<see cref="ZNetView"/>.<c>Awake</c>（已反编译自核）在 activeInHierarchy 时
        /// 会对世界产生两种破坏性副作用：
        ///   · <c>ZDOMan.instance != null</c> → <c>CreateNewZDO(position, GetPrefabName().GetStableHashCode())</c>
        ///     —— 我们改名在 Instantiate 之后，此刻读到的还是源名（Amber/Sausages），会建出脏 ZDO 并持久化进世界档；
        ///   · <c>ZDOMan.instance == null</c> → <c>Destroy(this)</c> 自毁 ZNetView 组件 —— 模板就失去网络同步能力。
        /// 也绝不能用 <c>ZNetView.m_forceDisableInit</c> 抑制：那条分支同样是 <c>Destroy(this)</c> 自毁。
        /// 非活动父节点 → 克隆体的 activeInHierarchy=false → Awake 不跑 → 无副作用；组件保留在模板上，
        /// 游戏后续真正 Instantiate 使用时活体实例的 Awake 照常跑。
        /// </summary>
        public static Transform PrefabContainer()
        {
            if (s_prefabContainer != null) return s_prefabContainer.transform;
            s_prefabContainer = new GameObject("DouluoDalu_Prefabs");
            UnityEngine.Object.DontDestroyOnLoad(s_prefabContainer);
            s_prefabContainer.SetActive(false);
            DouluoPlugin.Log.LogInfo("[ItemPersist] prefab container ready (inactive + DontDestroyOnLoad)");
            return s_prefabContainer.transform;
        }

        /// <summary>
        /// 每轮 ObjectDB.Awake 都调一次：换了 ObjectDB 实例（另一个世界/重载）时把上一轮的完工标志全部复位，
        /// 否则 <c>s_fullyUpgraded</c>/<c>s_recipesAdded</c>/<c>s_ringBodyVisualTarget</c>/<c>s_altarPieceAdded</c>
        /// 会让新 DB 跳过注册/视觉/配方（退菜单进第二个世界就是这条 stale 路径）。
        /// </summary>
        public static void OnObjectDbAwake(ObjectDB db)
        {
            if (db == null) return;
            if (ReferenceEquals(s_currentObjectDb, db)) return;
            s_currentObjectDb = db;
            s_fullyUpgraded = false;
            s_recipesAdded = false;
            s_altarPieceAdded = false;
            s_ringBodyVisualTarget = null;
            s_loggedFullUpgrade = false;
            s_loggedFail = false;
            s_loggedBuildDeferred = false;
            s_loggedBareMenuSkip = false;
            s_loggedHashCheckOk = false;
            s_loggedHashCheckMenuSkip = false;
            s_loggedBareStart = false;
            s_loggedRingMatWait = false;
            s_lastMissingSignature = "";
            RingPrefab = null; BonePrefab = null; BottlePrefab = null; StoragePrefab = null; SealedRingPrefab = null;
            AltarPrefab = null;
            SoulFoodRuntime.ResetPrefabCache("new ObjectDB");
            DouluoPlugin.Log.LogInfo("[ItemPersist] new ObjectDB instance detected -> upgrade flags reset");
        }

        /// <summary>
        /// 提前注册（选项4 主修）：把全部 mod 物品 prefab 以「裸克隆」方式塞进 ObjectDB 的哈希表。
        /// 触发点 = ObjectDB.Awake postfix（实测比玩家背包反序列化早约 9 秒）与 Ensure（幂等补登）。
        /// 不依赖 PrefabManager / ItemManager 任何就绪条件，只用 ObjectDB.instance.GetItemPrefab(Amber) 与 Object.Instantiate。
        /// 幂等：哈希已在表里就只补齐缓存与 ZNetScene 登记，绝不重复建第二个同名 prefab。
        /// </summary>
        public static void RegisterBareItems(string reason, ObjectDB dbOverride)
        {
            var db = dbOverride ?? ObjectDB.instance;
            if (db == null)
            {
                DouluoPlugin.Log.LogWarning("[ItemPersist] bare register skipped (ObjectDB unavailable) reason=" + reason);
                return;
            }
            if (ObjectDB.instance == null)
            {
                // 裸克隆会走到 ItemDrop.Awake 里的 ObjectDB.instance.GetItemPrefab(name)（原版无 null 保护），
                // instance 未赋值时 Instantiate 会抛 NRE、留下半成品 prefab，故这里绝不冒险；
                // 本时点的缺失由选项3 读档暂存重放兜住（下个 Ensure/世界载入后重放）。
                DouluoPlugin.Log.LogError("[ItemPersist] bare register POSTPONED: ObjectDB.instance is null reason=" + reason);
                return;
            }

            var carrier = db.GetItemPrefab(AmberName);
            if (carrier == null)
            {
                // 菜单态（场景名 != main）：FejdStartup.SetupObjectDB 的 AddComponent<ObjectDB> 立即跑 Awake，
                // 此刻 CopyOtherDB 尚未灌数据，m_items 为空，载体缺失是**预期**——降噪 LogInfo，不报假 ABORTED。
                // 世界态（main）：载体都取不到说明原版登记表坏了，仍必须 LogError（端内验收口径只看这条）。
                if (IsMainScene())
                {
                    DouluoPlugin.Log.LogError("[ItemPersist] bare register ABORTED: carrier prefab \"" + AmberName + "\" not found in ObjectDB reason=" + reason);
                }
                else if (!s_loggedBareMenuSkip)
                {
                    // 一次性闩（随 OnObjectDbAwake 换代复位）：Ensure 每 2 秒一轮，菜单相位禁重复打同一句
                    s_loggedBareMenuSkip = true;
                    DouluoPlugin.Log.LogInfo("[ItemPersist] bare register skipped (menu phase, ObjectDB not populated yet) reason=" + reason);
                }
                return;
            }
            if (!s_loggedBareStart)
            {
                s_loggedBareStart = true;
                DouluoPlugin.Log.LogInfo("[ItemPersist] bare register start reason=" + reason + " carrier=" + AmberName + " ok");
            }

            BareRegisterOne(db, carrier, RingName, "魂环", DdItemKind.Ring);
            BareRegisterOne(db, carrier, BoneName, "魂骨", DdItemKind.Bone);
            BareRegisterOne(db, carrier, BottleName, "聚环瓶", DdItemKind.RingBottle);
            BareRegisterOne(db, carrier, StorageName, "储环器", DdItemKind.RingStorage);
            BareRegisterOne(db, carrier, SealedRingName, "封存魂环", DdItemKind.SealedRing);

            SoulFoodRuntime.RegisterBarePrefabs(reason);
            VerifyItemHashes(reason, db);
        }

        /// <summary>
        /// 物品构建就绪判据：ObjectDB 里能取到原版载体（Amber）。与 Build 的载体前置语义等价（同一句取载体），
        /// 但**另加 instance 空判防护**：Build 自己不判 instance，也不调用本谓词 ⇒ 本判据只会在「Build 必然失败
        /// 或因 instance 为空而 NRE」的时点返回 false；菜单相位/DS 预世界 DB 未 populate 时为 false 属预期。
        /// </summary>
        private static bool CarrierPrefabReady()
        {
            var db = ObjectDB.instance;
            return db != null && db.GetItemPrefab(AmberName) != null;
        }

        /// <summary>是否已进入世界场景（对照 Jotunn RegisterCustomData 同一口径：SceneManager.GetActiveScene().name == "main"）。</summary>
        private static bool IsMainScene()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            return scene.IsValid() && scene.name == "main";
        }

        private static GameObject BareRegisterOne(ObjectDB db, GameObject carrier, string name, string display, DdItemKind kind)
        {
            try
            {
                var existing = db != null ? db.GetItemPrefab(name) : null;
                if (existing != null)
                {
                    SetPrefabCache(kind, existing);
                    RegisterManually(existing, db);
                    return existing;
                }

                var clone = UnityEngine.Object.Instantiate(carrier, PrefabContainer());   // 非活动父节点：ZNetView.Awake 不跑，不建脏 ZDO
                clone.name = name;                                  // 必须在登记前改名：存档身份 = 名字哈希
                ConfigureItemPrefabShared(clone, display, kind);     // 与 Build 共用同一份共享数据语义
                RegisterManually(clone, db);
                SetPrefabCache(kind, clone);

                var registered = db != null ? db.GetItemPrefab(name) : null;
                if (registered == null)
                    DouluoPlugin.Log.LogError("[ItemPersist] bare register MISSING after register name=" + name + " hash=" + name.GetStableHashCode());
                else
                    DouluoPlugin.Log.LogInfo("[ItemPersist] bare register ok name=" + name + " hash=" + name.GetStableHashCode() + " sameInstance=" + (registered == clone));
                return clone;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogError("[ItemPersist] bare register crashed name=" + name + " : " + e.Message);
                return null;
            }
        }

        private static void SetPrefabCache(DdItemKind kind, GameObject go)
        {
            if (go == null) return;
            switch (kind)
            {
                case DdItemKind.Bone: BonePrefab = go; break;
                case DdItemKind.RingBottle: BottlePrefab = go; break;
                case DdItemKind.RingStorage: StoragePrefab = go; break;
                case DdItemKind.SealedRing: SealedRingPrefab = go; break;
                default: RingPrefab = go; break;
            }
        }

        private static GameObject CachedPrefab(DdItemKind kind)
        {
            switch (kind)
            {
                case DdItemKind.Bone: return BonePrefab;
                case DdItemKind.RingBottle: return BottlePrefab;
                case DdItemKind.RingStorage: return StoragePrefab;
                case DdItemKind.SealedRing: return SealedRingPrefab;
                default: return RingPrefab;
            }
        }

        /// <summary>本 mod 全部物品 prefab 名（核心 5 件 + 魂肴 5 件，魂肴清单取 Core 真源，禁另抄一份）。</summary>
        public static System.Collections.Generic.List<string> ExpectedItemPrefabNames()
        {
            var names = new System.Collections.Generic.List<string>(ItemPrefabNames);
            var recipes = SoulFoodRules.Recipes;
            for (int i = 0; i < recipes.Count; i++)
            {
                string prefab = recipes[i].Prefab;
                if (!string.IsNullOrEmpty(prefab) && !names.Contains(prefab)) names.Add(prefab);
            }
            return names;
        }

        /// <summary>
        /// 启动自检：逐个校验预期哈希是否都在 ObjectDB 里。缺任一 → LogError 列出缺失键。
        /// 「注册过」不等于「查得到」：本缺陷长期没人发现的根因就是静默早退，这里必须吵。
        /// 例外：菜单态（!IsMainScene）**不执行自检**——FejdStartup 的 ObjectDB.Awake 时点裸克隆尚未登记，
        /// 缺项是预期，只降噪 LogInfo 一次（一次性闩 s_loggedHashCheckMenuSkip，随 OnObjectDbAwake 换代复位）；
        /// 世界态（main）真失败绝不降级（照旧 LogError）。判据单源 = IsMainScene()（与 ADV-1 bare register 共用）。
        /// </summary>
        public static void VerifyItemHashes(string reason, ObjectDB dbOverride)
        {
            var db = dbOverride ?? ObjectDB.instance;
            if (db == null) return;
            // 菜单态（场景名 != main，判据单源 IsMainScene 与 ADV-1 bare register 共用）：
            // FejdStartup.SetupObjectDB 的 AddComponent<ObjectDB> 立即跑 Awake，此刻裸克隆尚未登记，
            // 缺项是**预期**——降噪 LogInfo 不判失败，不报带「永久消失」措辞的假 ERROR。
            // 世界态（main）：真失败必须照旧 LogError（第一不变式：绝不降级）。
            if (!IsMainScene())
            {
                if (!s_loggedHashCheckMenuSkip)
                {
                    s_loggedHashCheckMenuSkip = true;
                    DouluoPlugin.Log.LogInfo("[ItemPersist] hash self-check skipped (menu phase, bare register not applied yet) reason=" + reason);
                }
                return;
            }
            var names = ExpectedItemPrefabNames();
            var missing = new System.Collections.Generic.List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                if (db.GetItemPrefab(names[i]) == null) missing.Add(names[i] + "=" + names[i].GetStableHashCode());
            }
            if (missing.Count == 0)
            {
                s_lastMissingSignature = "";
                if (!s_loggedHashCheckOk)
                {
                    s_loggedHashCheckOk = true;
                    DouluoPlugin.Log.LogInfo("[ItemPersist] hash self-check ok prefabs=" + names.Count + " reason=" + reason);
                }
                return;
            }
            // 只缺失集合变了才重报（Ensure 每 2 秒一轮，防刷屏但不允许静默）
            string signature = string.Join(",", missing.ToArray());
            if (signature == s_lastMissingSignature) return;
            s_lastMissingSignature = signature;
            DouluoPlugin.Log.LogError("[ItemPersist] hash self-check FAILED reason=" + reason + " missing=" + signature
                + " (读档时这些哈希查不到 → 背包条目会被原版直接丢弃并永久消失)");
        }

        private static GameObject Build(PrefabManager pm, string name, string display, DdItemKind kind)
        {
            try
            {
                var source = ObjectDB.instance.GetItemPrefab(AmberName);
                if (source == null)
                {
                    // 静默早退是本缺陷长期没人发现的原因之一：载体缺失必须留下证据（否则「物品没注册」看起来像「NRE 没发生」）。
                    // 但按场景分档（判据单源 IsMainScene，与 ADV-1 bare register 完全同构）：世界态（main）载体取不到
                    // 说明原版登记表坏了，仍必须 LogError；菜单相位/DS 预世界 DB 尚未 populate，缺失是预期 → 降 LogInfo。
                    // 这是 Ensure 载体就绪门之外的第二道保险（防将来有人从别的路径调 Build）。
                    if (IsMainScene())
                    {
                        DouluoPlugin.Log.LogError("[JotunnItems] build " + name + " aborted: carrier prefab \"" + AmberName + "\" not found in ObjectDB");
                    }
                    else
                    {
                        DouluoPlugin.Log.LogInfo("[JotunnItems] build " + name + " deferred (menu phase, carrier prefab \"" + AmberName + "\" not in ObjectDB yet)");
                    }
                    return null;
                }
                if (pm == null)
                {
                    DouluoPlugin.Log.LogError("[JotunnItems] build " + name + " aborted: PrefabManager is null");
                    return null;
                }
                var clone = pm.CreateClonedPrefab(name, source);
                if (clone == null)
                {
                    DouluoPlugin.Log.LogError("[JotunnItems] build " + name + " aborted: CreateClonedPrefab returned null (source=" + source.name + ")");
                    return null;
                }

                ConfigureItemPrefabShared(clone, display, kind);

                if (kind == DdItemKind.Ring) ApplyRingBodyVisual(clone);
                clone.name = name;
                pm.AddPrefab(clone);
                try { pm.RegisterToZNetScene(clone); }
                catch (Exception ze) { DouluoPlugin.Log.LogWarning("[JotunnItems] RegisterToZNetScene failed: " + ze.Message); }
                RegisterManually(clone, null);
                return clone;
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] build " + name + " failed: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// 物品 prefab「共享数据」配置单源：Jotunn 构建路径（<see cref="Build"/>）与不依赖 PrefabManager 的
        /// 提前注册路径（<see cref="BareRegisterOne"/>）**必须调用同一个函数**——任何字段口径分叉都会让两条路径
        /// 产出不同 m_shared（显示名/重量/叠量/图标/描述漂移），而 m_shared 又是存档载入后实例的取值来源。
        /// 幂等：可对同一个 prefab 反复调用（每次都基于当前 m_shared 克隆后整套覆写）。
        /// </summary>
        private static void ConfigureItemPrefabShared(GameObject clone, string display, DdItemKind kind)
        {
            if (clone == null) return;
            var drop = clone.GetComponent<ItemDrop>();
            if (drop == null)
            {
                DouluoPlugin.Log.LogError("[JotunnItems] configure " + display + " aborted: clone has no ItemDrop");
                return;
            }
            drop.m_autoPickup = kind != DdItemKind.Ring;
            if (drop.m_itemData == null || drop.m_itemData.m_shared == null)
            {
                DouluoPlugin.Log.LogError("[JotunnItems] configure " + display + " aborted: ItemData/SharedData missing");
                return;
            }

            var sd = SkillSystem.CloneByFields(drop.m_itemData.m_shared);
            sd.m_name = display;
            sd.m_weight = kind == DdItemKind.RingBottle ? 0.5f : (kind == DdItemKind.RingStorage ? 1.5f : 0f);
            sd.m_value = 0;
            sd.m_maxStackSize = kind == DdItemKind.RingBottle ? 20 : 1;
            sd.m_teleportable = true;
            sd.m_description = DescriptionFor(kind);
            Color iconCol = IconColorFor(kind);
            try
            {
                // Ring prefab 默认图走染色入口（金色）：存档载入时 m_shared 由 prefab 重建、全仓无载入后重挂 m_icons 路径，
                // 故默认图必须是有色染色图而非白灰 PNG（波前即金色程序化图，此处维持有色语义，尘裁决 2026-12-01 选①）。
                // 其余种类（Bone/容器/SealedRing）保持原 Resolve 路径不动（SealedRing 仍走 ring_sealed 无 PNG 回退程序化封存样式）。
                Sprite prefabIcon = kind == DdItemKind.Ring
                    ? ProcAssets.ResolveTinted("ring", iconCol, () => ProcAssets.CreateContainerOrItemIcon(kind, iconCol))
                    : ProcAssets.Resolve(IconKeyFor(kind), () => ProcAssets.CreateContainerOrItemIcon(kind, iconCol));
                sd.m_icons = new Sprite[] { prefabIcon };
            }
            catch (Exception ie)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] CreateIcon failed: " + ie.Message);
            }
            drop.m_itemData.m_shared = sd;
            // 自指：模板停在非活动容器里 Awake 不会跑，m_dropPrefab 不会自愈；
            // 它为 null 时 ItemData.Save 根本不写 prefab 名（条目在下次存盘时直接消失），必须显式设。
            // 与魂肴侧 ConfigureFoodPrefabShared 已有口径对齐。
            drop.m_itemData.m_dropPrefab = clone;
            if (drop.m_itemData.m_customData != null) drop.m_itemData.m_customData.Remove("dd_bone");
        }

        // 魂环物品本体换程序化环网格（prefab 级，随 ZDO 同步保证本地/队友端一致）：
        // attach/model 换 sharedMesh + 默认十年档 sharedMaterial + 挂 DdRingItemBodyVisual（实例按年份换档材质）。
        private static void ApplyRingBodyVisual(GameObject clone)
        {
            if (clone == null) return;
            // 幂等（按 prefab 实例记账）：提前注册路径与完整升级路径都会调，同一 prefab 只挂一次；
            // 换了 prefab 实例（例如新 ObjectDB）会重新挂，不会因旧标记而漏挂。
            if (ReferenceEquals(s_ringBodyVisualTarget, clone)) return;
            try
            {
                var model = clone.transform.Find("attach/model");
                bool degraded = false;
                bool materialOk = false;
                if (model != null)
                {
                    var mf = model.GetComponent<MeshFilter>();
                    var mr = model.GetComponent<MeshRenderer>();
                    if (mf != null) mf.sharedMesh = ProcAssets.GetOrCreateSoulRingItemMesh();
                    if (mr != null)
                    {
                        // 材质探针（ZNetScene/ObjectDB 扫 Alpha Blended 模板）在极早期可能还取不到：
                        // 取不到时**不得写 null 材质**，也不得计作已挂（否则魂环本体永久不显示且不再重试）。
                        Material body = ProcAssets.GetOrCreateSoulRingItemMaterial(50); // 默认十年档
                        if (body != null)
                        {
                            mr.sharedMaterial = body;
                            materialOk = true;
                        }
                    }
                    // 万年黑档本体加色光晕子节点（prefab 级建一次，实例期由 DdRingItemBodyVisual 按档开关；
                    // 不新增 dd_soul_ring_model 哨兵名，不参与拾取/悬停，无 Collider）
                    if (model.Find("dd_soul_ring_body_glow") == null)
                        ProcAssets.CreateSoulRingBodyGlow(model);
                }
                else
                {
                    degraded = true;
                    materialOk = true;
                    var mrs = clone.GetComponentsInChildren<MeshRenderer>(true);
                    for (int i = 0; i < mrs.Length; i++)
                    {
                        if (mrs[i] == null) continue;
                        var mf = mrs[i].GetComponent<MeshFilter>();
                        if (mf != null) mf.sharedMesh = ProcAssets.GetOrCreateSoulRingItemMesh();
                        Material body = ProcAssets.GetOrCreateSoulRingItemMaterial(50);
                        if (body != null) mrs[i].sharedMaterial = body;
                        else materialOk = false;
                    }
                }
                if (clone.GetComponent<DdRingItemBodyVisual>() == null)
                    clone.AddComponent<DdRingItemBodyVisual>();
                if (!materialOk)
                {
                    // 每 2 秒一轮的 Ensure 会反复调到这里：只报一次，免刷屏（但绝不静默）
                    if (!s_loggedRingMatWait)
                    {
                        s_loggedRingMatWait = true;
                        DouluoPlugin.Log.LogWarning("[JotunnItems] ring body material not ready yet, will retry (prefab keeps Amber material)");
                    }
                    return;
                }
                s_ringBodyVisualTarget = clone;
                if (degraded)
                    DouluoPlugin.Log.LogWarning("[JotunnItems] ring body visual degraded: attach/model not found, applied to all child renderers");
                else
                    DouluoPlugin.Log.LogInfo("[JotunnItems] ring body mesh applied path=attach/model");
            }
            catch (Exception e)
            {
                DouluoPlugin.Log.LogWarning("[JotunnItems] ApplyRingBodyVisual failed: " + e.Message);
            }
        }

        private static string DescriptionFor(DdItemKind kind)
        {
            switch (kind)
            {
                case DdItemKind.RingBottle: return "一次性魂导器：封装地面魂环为「封存魂环」，吸收时消耗 1 瓶。";
                case DdItemKind.RingStorage: return "永久性魂导器：携带即可无限次按 [E] 封装地面魂环（优先于聚环瓶使用）。";
                case DdItemKind.SealedRing: return "已封存的魂环：吸收后获得对应年份魂环。";
                case DdItemKind.Bone: return "高阶魂兽凝聚的魂骨：可融合至对应部位，支持传送门携带与队友转交。背包内双击或 Shift/Alt+左键快捷融合，单击可整理/存箱/丢弃；背包满时无法从部位剥离。";
                default: return "魂兽陨落凝聚而成的魂环结晶，不可裸手拾取，可原地引导吸收或使用容器封装。";
            }
        }

        // prefab 默认图标配色：Ring 无显式分支 → 走 default 金色，现由 Build 的 ResolveTinted("ring", iconCol, ...) 染色消费
        // （存档载入态用 prefab 默认图，故必须有色；实例期 m_icons 会被年份色染色图覆盖）。Bone/容器/封存环仍走 Resolve 程序化路径。
        private static Color IconColorFor(DdItemKind kind)
        {
            switch (kind)
            {
                case DdItemKind.Bone: return new Color(0.95f, 0.90f, 0.80f, 1f);
                case DdItemKind.RingBottle: return new Color(0.45f, 0.85f, 0.95f, 1f);
                case DdItemKind.RingStorage: return new Color(0.78f, 0.55f, 1f, 1f);
                case DdItemKind.SealedRing: return new Color(1f, 0.72f, 0.28f, 1f);
                default: return new Color(0.95f, 0.80f, 0.30f, 1f);
            }
        }

        // 自绘图标键分派（M4 工单 09）：瓶两型走 IconKeyRules 真源映射；ring 现有 PNG（未封存环染色真源），
        // bone_generic/ring_sealed 仍为无 PNG 的回退键（缺图时走程序化图）。
        private static string IconKeyFor(DdItemKind kind)
        {
            string bottleKey = IconKeyRules.BottleIconKey(kind.ToString());
            if (bottleKey != null) return bottleKey;
            switch (kind)
            {
                case DdItemKind.Bone: return "bone_generic";
                case DdItemKind.Ring: return "ring";
                case DdItemKind.SealedRing: return "ring_sealed";
            }
            return "ring";
        }

        public static string NameOf(DdItemKind kind)
        {
            switch (kind)
            {
                case DdItemKind.Bone: return BoneName;
                case DdItemKind.RingBottle: return BottleName;
                case DdItemKind.RingStorage: return StorageName;
                case DdItemKind.SealedRing: return SealedRingName;
                default: return RingName;
            }
        }

        public static string ItemPrefabName(bool bone)
        {
            return ItemPrefabName(bone ? DdItemKind.Bone : DdItemKind.Ring);
        }

        public static string ItemPrefabName(DdItemKind kind)
        {
            Ensure();
            if (ObjectDB.instance == null) return "Amber";
            string want = NameOf(kind);
            if (ObjectDB.instance.GetItemPrefab(want) != null) return want;
            return "Amber";
        }

        public static GameObject GetPrefab(bool bone)
        {
            return GetPrefab(bone ? DdItemKind.Bone : DdItemKind.Ring);
        }

        public static GameObject GetPrefab(DdItemKind kind)
        {
            Ensure();
            GameObject go = null;
            switch (kind)
            {
                case DdItemKind.Bone: go = BonePrefab; break;
                case DdItemKind.RingBottle: go = BottlePrefab; break;
                case DdItemKind.RingStorage: go = StoragePrefab; break;
                case DdItemKind.SealedRing: go = SealedRingPrefab; break;
                default: go = RingPrefab; break;
            }
            if (go != null) return go;
            return ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab("Amber") : null;
        }

        public static string PrefabNameOf(GameObject go)
        {
            return go != null ? go.name : "";
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ZNetScene), "Awake")]
    public static class PatchZNetSceneAwakeItems
    {
        static void Postfix()
        {
            try { DouluoPlugin.Log.LogInfo("[JotunnItems] ZNetScene.Awake -> register"); JotunnItems.Ensure(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] ZNetScene Awake failed: " + e.Message); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ObjectDB), "Awake")]
    public static class PatchObjectDbAwakeItems
    {
        static void Postfix(ObjectDB __instance)
        {
            // 选项4 主修的唯一窗口：ObjectDB.Awake postfix（实测 15:46:22）比玩家背包反序列化（15:46:31）早约 9 秒。
            // 此刻把 mod 物品哈希先塞进 ObjectDB 哈希表，读档链 Inventory.AddItem(hash) 才查得到 prefab。
            // 这条路径不依赖 Jotunn PrefabManager（其首次成功构建被推到世界 spawn 之后），只用 __instance + Amber 裸克隆。
            try
            {
                // 探针（必打，不静默）：确认 ObjectDB.instance 与 __instance 都已就绪；为 null 时下面的提前注册会自报 POSTPONED
                DouluoPlugin.Log.LogInfo("[JotunnItems] ObjectDB.Awake -> bare register (pre-inventory-load window) instance="
                    + (ObjectDB.instance != null) + " sameAsPatchArg=" + ReferenceEquals(ObjectDB.instance, __instance));
                // 换代复位：换了 ObjectDB 实例（另一世界/重载）必须把上一轮完工标志清掉，否则新 DB 会被当成已完工
                JotunnItems.OnObjectDbAwake(__instance);
                JotunnItems.RegisterBareItems("ObjectDB.Awake", __instance);
            }
            catch (Exception e) { DouluoPlugin.Log.LogError("[JotunnItems] ObjectDB.Awake bare register failed: " + e.Message); }

            try { DouluoPlugin.Log.LogInfo("[JotunnItems] ObjectDB.Awake -> register"); JotunnItems.Ensure(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] ObjectDB Awake failed: " + e.Message); }

            try { RefreshKnownStatusEffectNames(__instance); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[JotunnItems] ObjectDB status effect name refresh failed: " + e.Message); }
        }

        /// <summary>
        /// W2b-9b-1：把 ObjectDB 现有状态效果的查表名（`StatusEffect.name`，运行期 `GetStatusEffect(hash)` 的键）
        /// 投影给 lint 的静态兜底槽 <see cref="SkillDefLintOptions.HostStatusEffectNames"/>（`passive_link` 媒介撞名黄）。
        /// 每轮 `ObjectDB.Awake` 调一次（换世界/重载 ⇒ 新 DB ⇒ 名册整体重投）；Core 侧整赋快照，读者永不见半张表。
        /// 语义边界（如实登记，勿当缺陷）：快照只含**此刻已在册**的 SE —— 本 mod 的联动媒介 SE 与别家 mod 在 Awake
        /// 之后追加的 SE 都不在内；本仓自己读写的三个真实名另有硬编码兜底（`PassiveLinkMarkerNameCollisions`）。
        /// 名字不做大小写归一：`GetStableHashCode` 逐字符取原码（大小写敏感），归一反而会造出运行时并不存在的撞名。
        /// </summary>
        private static void RefreshKnownStatusEffectNames(ObjectDB db)
        {
            if (db == null) return;
            var names = new System.Collections.Generic.List<string>();
            var list = db.m_StatusEffects;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var se = list[i];
                    if (se != null) names.Add(se.name);
                }
            }
            SkillDefLintOptions.SetHostStatusEffectNames(names);
            DouluoPlugin.Log.LogInfo("[JotunnItems] known status effect names -> " + names.Count);
        }
    }
}
