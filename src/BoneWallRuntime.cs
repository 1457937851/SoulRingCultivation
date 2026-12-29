using System;
using System.Collections.Generic;
using System.Reflection;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 工单 05 钩子 1：`spawn_obstacle`（B10 / B28 物理骨墙）宿主运行时。
    /// 使用 Jotunn <see cref="PrefabManager"/> 注册联网预制体 `DdBoneWall`
    /// （带 `ZNetView`、`Destructible`、`BoxCollider` 与程序化骨刺网格，`ZDO.Persistent = false`），
    /// 在 <see cref="BoneWallRules.ClampLifetime"/>（6~8 秒）后由 ZDO Owner 调用 `ZNetView.Destroy()`。
    /// </summary>
    public static class BoneWallRuntime
    {
        public const string BoneWallPrefabName = "DdBoneWall";
        public const string ZdoHpKey = "dd_wall_hp";
        public const string ZdoTtlKey = "dd_wall_ttl";
        public const string ZdoExpireNetKey = "dd_wall_expire_net";

        /// <summary>
        /// B 波 V 片：实例皮肤键（`0` = 骨、`1` = 藤，编解码单源在
        /// <see cref="BoneWallSkinRules.ToZdoInt"/>/<see cref="BoneWallSkinRules.FromZdoInt"/>）。
        /// <para>
        /// **非持久键**：墙实例本就 `ZDO.Persistent = false`（<see cref="SpawnWallObject"/> 顺手再压一次），
        /// 所以皮肤不落盘、不进存档；远端玩家看到同一套皮肤靠的是 ZDO 复制（规格 §6.2 T4）。
        /// 缺省值取 `0` 而不是新值，是因为 CSV 里的骨墙（B10_A02 / B28_A02）永远不会写这个键——
        /// 读不到就必须是骨，否则既有的两面骨墙会凭空换皮。
        /// </para>
        /// </summary>
        public const string ZdoSkinKey = "dd_wall_skin";

        /// <summary>
        /// 视觉子节点名（G6a 保留原样）：<see cref="EnsureInstanceVisuals"/> 的幂等判据
        /// （<c>transform.Find</c>）与视觉构建器共用这一个常量，两处各写一份字面量 = 断环根因。
        /// </summary>
        public const string VisualRootName = "dd_bonewall_visual";

        private static GameObject s_prefab;
        private static Mesh s_spikeMesh;

        /// <summary>
        /// 长骨染色源（骨色）：经 <c>CloneTintedMaterial</c> 后仍保留「骨」的可识别性（30% 原色 + 70% 本色）。
        /// B 波 V 片起**颜色值不再写在这里**，单源移到 <see cref="BoneWallSkinRules.TintOf(BoneWallSkin)"/>（骨档逐位同值），
        /// 本字段只剩「核心层纯 RGB → Unity Color」的翻译（见 <see cref="ToColor"/>）。
        /// </summary>
        private static readonly Color BoneTint = ToColor(BoneWallSkinRules.TintOf(BoneWallSkin.Bone));

        /// <summary>头骨冠染色源（魂力色）：与骨墙冲击环（<c>DdNovaRing</c> 的紫）同一家族，标识「术法产物」。</summary>
        private static readonly Color SoulBoneTint = ToColor(BoneWallSkinRules.AccentTintOf(BoneWallSkin.Bone));

        /// <summary>
        /// 紧急回落告警闸（G6a，**一次性**）：原版骨件一件都接不上时才会置真。
        /// 纪律同「先判日志通道再占去重槽」——<see cref="WarnVanillaBoneFallbackOnce"/> 里
        /// 日志不可用**不占闸**，否则闸被白吃、之后同一次会话再也喊不出来。
        /// </summary>
        private static bool s_vanillaBoneFallbackWarned;
        private static readonly FieldInfo NamedPrefabsField = typeof(ZNetScene).GetField(
            "m_namedPrefabs", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>最近一次骨墙放置结果记忆（工单 09 黑盒探针：dd_bonewalls 只读回显避脚下位移契约）。</summary>
        public static bool LastPushedOut;
        public static bool LastClamped;

        public static GameObject Prefab { get { return s_prefab; } }

        public static void EnsurePrefab()
        {
            try
            {
                var pm = PrefabManager.Instance;
                if (pm == null) return;

                if (s_prefab == null)
                {
                    s_prefab = pm.GetPrefab(BoneWallPrefabName);
                }

                if (s_prefab == null)
                {
                    GameObject created = pm.CreateEmptyPrefab(BoneWallPrefabName, true);
                    if (created == null)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[BoneWall] PrefabManager.CreateEmptyPrefab returned null");
                        }
                        return;
                    }

                    ConfigurePrefabComponents(created);
                    s_prefab = created;

                    if (pm.GetPrefab(BoneWallPrefabName) == null)
                    {
                        pm.AddPrefab(s_prefab);
                    }
                }
                else
                {
                    ConfigurePrefabComponents(s_prefab);
                }

                RegisterIntoZNetScene(pm, s_prefab);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BoneWall] EnsurePrefab failed: " + e.Message);
                }
            }
        }

        private static void ConfigurePrefabComponents(GameObject root)
        {
            if (root == null) return;

            int layer = ResolveWallLayer();
            root.layer = layer;

            var nv = root.GetComponent<ZNetView>();
            if (nv == null) nv = root.AddComponent<ZNetView>();
            nv.m_persistent = false;
            nv.m_distant = false;
            nv.m_type = ZDO.ObjectType.Solid;
            nv.m_syncInitialScale = false;

            var box = root.GetComponent<BoxCollider>();
            if (box == null) box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.3f, 0f);
            box.size = new Vector3(4.2f, 2.6f, 0.9f);
            box.isTrigger = false;

            var dest = root.GetComponent<Destructible>();
            if (dest == null) dest = root.AddComponent<Destructible>();
            dest.m_destructibleType = DestructibleType.Default;
            dest.m_health = BoneWallRules.ComputeBoneWallHp(0, 0, 1f);
            dest.m_minToolTier = 0;
            dest.m_minDamageTreshold = 0f;
            dest.m_autoCreateFragments = false;
            dest.m_ttl = 0f;
            dest.m_hitNoise = 15f;
            dest.m_destroyNoise = 25f;
            dest.m_damages = default(HitData.DamageModifiers);

            if (root.GetComponent<DdBoneWallBehaviour>() == null)
            {
                root.AddComponent<DdBoneWallBehaviour>();
            }

            StripRootPrimitiveVisual(root);

            // 视觉**不在 prefab 上建**：prefab 是所有墙实例的共享模板，材质会跟着被共享 ⇒
            // 任何一面墙销毁时都可能带走全场的克隆材质（第 1 轮端内 FAIL 的洋红根因面）。
            // 改由每个实例在 <see cref="DdBoneWallBehaviour.Start"/> 里本地构建自己的视觉与材质
            // （与 G6b 实体障碍换皮同一套生命周期：谁 new 的谁销毁）。
        }

        /// <summary>
        /// 剥掉 prefab 根自带的那颗 Cube 网格（第 1 轮端内 FAIL 缺陷③「中央一块 ~1.2×1.0m 平板件」的真身）。
        /// <para>
        /// 实证：Jotunn <c>PrefabManager.CreateEmptyPrefab</c> 用 <c>GameObject.CreatePrimitive(PrimitiveType.Cube)</c>
        /// 造 prefab 根 —— 它自带 <c>MeshFilter</c> + <c>MeshRenderer</c>，材质是 Unity 内置 <c>Default-Material</c>
        /// （Standard 在 Unity 6 Valheim 被剥离）⇒ 每面墙中央都挂着一颗 1m 的**纯洋红方块**。
        /// 我们只要它的 <c>BoxCollider</c>（下面已改写为 4.2×2.6×0.9），网格必须剥掉。
        /// 只动渲染组件，碰撞盒/壳组件零改动。
        /// </para>
        /// </summary>
        private static void StripRootPrimitiveVisual(GameObject root)
        {
            if (root == null) return;
            // 必须**同步**剥（DestroyImmediate）：本例紧接着就 Instantiate 这面墙，
            // 延迟到帧末的 Destroy 会让同一帧实例化出来的第一面墙仍带着那颗洋红方块。
            // prefab 根是运行时 GameObject（非资产）且处于非激活态 ⇒ DestroyImmediate 安全。
            var filter = root.GetComponent<MeshFilter>();
            if (filter != null) UnityEngine.Object.DestroyImmediate(filter);
            var renderer = root.GetComponent<MeshRenderer>();
            if (renderer != null) UnityEngine.Object.DestroyImmediate(renderer);
        }

        private static void RegisterIntoZNetScene(PrefabManager pm, GameObject prefab)
        {
            if (prefab == null) return;
            var zns = ZNetScene.instance;
            if (zns == null) return;

            try
            {
                if (zns.GetPrefab(BoneWallPrefabName) == null)
                {
                    pm.RegisterToZNetScene(prefab);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BoneWall] RegisterToZNetScene failed: " + e.Message);
                }
            }

            if (!zns.m_prefabs.Contains(prefab))
            {
                zns.m_prefabs.Add(prefab);
            }

            if (NamedPrefabsField != null)
            {
                var dict = NamedPrefabsField.GetValue(zns) as Dictionary<int, GameObject>;
                if (dict != null)
                {
                    int hash = BoneWallPrefabName.GetStableHashCode();
                    dict[hash] = prefab;
                }
            }
        }

        private static int ResolveWallLayer()
        {
            int piece = LayerMask.NameToLayer("piece");
            if (piece >= 0) return piece;
            int solid = LayerMask.NameToLayer("static_solid");
            if (solid >= 0) return solid;
            return 0;
        }

        /// <summary>
        /// 骨墙视觉构建（G6a：**原版骨件拼装**，不再自拼几何体）。
        /// <para>
        /// 正常路径：<see cref="BoneWallVisualLayoutRules.BuildAssembly"/> 的每一件 →
        /// <see cref="SkillProjectiles.CloneVanillaVisualTo"/>（三级取件 + 单网格渲染器克隆 + 材质实例染色）→
        /// holder 摆位（归一化缩放 + 长轴对齐）。全部接上才算成功，成功后给视觉根挂材质回收组件。
        /// </para>
        /// <para>
        /// 紧急回落（**本片唯一豁免边**，尘已在规格书 §5-G6 知情）：原版骨件在本版本取不到（资源漂移/改名）时
        /// 保留旧程序化骨刺视觉并告警一次——隐形障碍比旧视觉更糟；机制/碰撞/血量/联网壳零影响。
        /// 正常路径**不得**出现 <c>GameObject.CreatePrimitive</c>（有负向源码锁钉死）。
        /// </para>
        /// </summary>
        private static void BuildBoneWallVisuals(Transform parent, int layer, BoneWallSkin skin)
        {
            var visualRoot = new GameObject(VisualRootName);
            visualRoot.layer = layer;
            visualRoot.transform.SetParent(parent, false);

            if (!TryBuildVanillaBoneWallVisuals(visualRoot.transform, layer, skin))
            {
                WarnVanillaBoneFallbackOnce();
                BuildProceduralBoneWallVisuals(visualRoot.transform, layer);
            }

            // 材质归属：只登记**本视觉子树里的实例材质**（克隆路径全部经 CloneTintedMaterial、回落路径经
            // ProcAssets.GetMaterial/GetGlowMaterial，两者都每次 new），交给 G6b 的归属组件按列表释放。
            // **绝不盲扫全场景**：把一个原版共享材质 Destroy 掉 = 游戏里所有用它的物件集体洋红。
            var lifetime = visualRoot.AddComponent<DdStructureVisualLifetime>();
            lifetime.Track(CollectVisualMaterials(visualRoot));

            // 洋红防线（第 1 轮端内 ① 的诊断盲区）：建完立刻验一遍材质与 shader，坏的那一环点名报一次。
            ValidateVisualMaterials(visualRoot);
        }

        /// <summary>
        /// 给一面骨墙实例补齐视觉（幂等：已有 <see cref="VisualRootName"/> 子节点就直接返回）。
        /// 由 <see cref="DdBoneWallBehaviour.Start"/> 调用——**每面墙自己一份**视觉与材质，
        /// 彻底避开「prefab 共享材质被兄弟实例销毁」那一类洋红。
        /// </summary>
        public static void EnsureInstanceVisuals(GameObject wallRoot)
        {
            if (wallRoot == null) return;
            if (wallRoot.transform.Find(VisualRootName) != null) return;
            int layer = ResolveWallLayer();
            wallRoot.layer = layer;
            // B 波 V 片：皮肤从**实例 ZDO**读（不是从预制体、也不是静态字段）——
            // 远端玩家的墙是同一个 prefab 的代理实例，ZDO 随创建一起到，Start 里读到的就是同一套皮肤（T4）；
            // 每面墙自己的视觉仍各自构建（材质实例归属纪律不变，见下方 BuildBoneWallVisuals 的材质登记）。
            BuildBoneWallVisuals(wallRoot.transform, layer, ResolveInstanceSkin(wallRoot));
        }

        /// <summary>
        /// 读实例皮肤（`dd_wall_skin`）：拿不到 ZNetView/ZDO 一律当骨（= V 片之前的旧行为，视觉必然存在）。
        /// 编解码单源在 <see cref="BoneWallSkinRules.FromZdoInt"/>（未知值也回落骨）。
        /// </summary>
        private static BoneWallSkin ResolveInstanceSkin(GameObject wallRoot)
        {
            if (wallRoot == null) return BoneWallSkin.Bone;
            var nv = wallRoot.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid()) return BoneWallSkin.Bone;
            ZDO zdo = nv.GetZDO();
            if (zdo == null) return BoneWallSkin.Bone;
            return BoneWallSkinRules.FromZdoInt(zdo.GetInt(ZdoSkinKey, BoneWallSkinRules.ToZdoInt(BoneWallSkin.Bone)));
        }

        /// <summary>
        /// 收集视觉子树里的材质实例（登记给 <see cref="DdStructureVisualLifetime"/> 释放）。
        /// 前提与 <c>DestroyClonedMaterials</c> 同一条：进视觉子树的每个渲染器材质**都已实例化**——
        /// 克隆路径由 <c>CloneTintedMaterial</c> 保证，回落路径由 <c>ProcAssets.GetMaterial/GetGlowMaterial</c>
        /// （每次调用都 new）保证；原版共享材质一个都不会进这张表。
        /// </summary>
        private static Material[] CollectVisualMaterials(GameObject visualRoot)
        {
            if (visualRoot == null) return Array.Empty<Material>();
            var renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            var owned = new List<Material>(renderers.Length);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null) owned.Add(mats[m]);
                }
            }
            return owned.ToArray();
        }

        /// <summary>洋红防线：把视觉子树交给 <see cref="SkillProjectiles.ValidateClonedMaterials"/> 体检（判据与告警都在那一处单源）。</summary>
        internal static bool ValidateVisualMaterials(GameObject visualRoot)
        {
            if (visualRoot == null) return true;
            return SkillProjectiles.ValidateClonedMaterials(visualRoot, "骨墙视觉");
        }

        /// <summary>
        /// 原版骨件拼装（正常路径）。全部件接上返回 true；任一件取不到即整墙放弃（返回 false，
        /// 由 <see cref="BuildBoneWallVisuals"/> 走紧急回落）——只拼一半的骨墙比两种视觉都不是更糟。
        /// 构建在**非激活 staging** 里完成：不会先闪一帧半成品，失败时也能整块无害销毁。
        /// </summary>
        private static bool TryBuildVanillaBoneWallVisuals(Transform visualRoot, int layer, BoneWallSkin skin)
        {
            if (visualRoot == null) return false;

            BoneWallVisualPiece[] pieces = BoneWallSkinRules.BuildAssembly(skin);
            if (pieces == null || pieces.Length == 0) return false;

            var staging = new GameObject("dd_bonewall_vanilla_staging");
            staging.layer = layer;
            staging.SetActive(false);
            try
            {
                int cloned = 0;
                for (int i = 0; i < pieces.Length; i++)
                {
                    BoneWallVisualPiece piece = pieces[i];
                    if (!BoneWallSkinRules.IsKnownPrefabFor(skin, piece.PrefabName)) continue;

                    var holder = new GameObject(BoneWallSkinRules.SlugOf(skin) + "_" + i.ToString() + "_" + piece.PrefabName);
                    holder.layer = layer;
                    holder.transform.SetParent(staging.transform, false);

                    GameObject clone = SkillProjectiles.CloneVanillaVisualTo(holder.transform, piece.PrefabName, TintOf(skin, piece));
                    if (clone == null)
                    {
                        UnityEngine.Object.Destroy(holder);
                        continue;
                    }

                    FitVanillaBonePiece(holder.transform, clone.transform, piece);
                    cloned++;
                }

                if (cloned < pieces.Length)
                {
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[BoneWall] 原版骨件只接上 " + cloned + "/" + pieces.Length
                            + " 件（取件失败见 [VanillaAsset] 告警）；整墙回落到程序化视觉，机制/碰撞/血量零影响");
                    }
                    return false;
                }

                // 摆好再整体激活，然后交给视觉根（一旦 SetParent 成功就不再由 finally 清理）
                staging.name = "vanilla_bones";
                staging.transform.SetParent(visualRoot, false);
                staging.SetActive(true);
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BoneWall] 原版骨件拼装失败，回落程序化视觉：" + e.Message);
                }
                return false;
            }
            finally
            {
                // 失败路径：staging 未被视觉根收养 ⇒ 连克隆材质一起释放（材质是独立实例，不 Destroy 就泄漏）
                if (staging != null && staging.transform.parent == null)
                {
                    SkillProjectiles.DestroyClonedMaterials(staging);
                    UnityEngine.Object.Destroy(staging);
                }
            }
        }

        /// <summary>
        /// 件的染色源：第二染色位（`piece.SoulTint`）= 骨档的魂力紫冠 / 藤档的花点缀；否则主体色。
        /// 颜色值本身全部在 <see cref="BoneWallSkinRules"/>（单源），这里只做 `BoneWallTint → Color` 的翻译。
        /// </summary>
        private static Color TintOf(BoneWallSkin skin, BoneWallVisualPiece piece)
        {
            return ToColor(BoneWallSkinRules.TintOf(skin, piece.SoulTint));
        }

        /// <summary>纯核心层 RGB（0~1）→ Unity <c>Color</c> 的**唯一**翻译点（alpha 恒 1，与旧常量同口径）。</summary>
        private static Color ToColor(BoneWallTint tint)
        {
            return new Color(tint.R, tint.G, tint.B, 1f);
        }

        /// <summary>
        /// 摆一件：量克隆体的可见包围盒 → 最长边归一到目标米数 → 长轴对齐到件要求的方向 → 摆位。
        /// 中心对齐的必要性：<see cref="SkillProjectiles.CloneRenderers"/> 把每个部件 localPosition 归零，
        /// 而网格原点不一定在几何中心（原版件以物品/道具为原点）——不扣中心的话每件都会偏出摆位格。
        /// 量不到尺寸（网格缺失）时只摆位不缩放：退化但可见，绝不产出 NaN transform。
        /// </summary>
        private static void FitVanillaBonePiece(Transform holder, Transform cloneRoot, BoneWallVisualPiece piece)
        {
            Vector3 target = new Vector3(piece.X, piece.Y, piece.Z);
            Vector3 size;
            Vector3 center;
            if (!TryMeasureClonedPiece(cloneRoot, out size, out center))
            {
                holder.localPosition = target;
                return;
            }

            float fit = BoneWallVisualLayoutRules.ResolvePieceFitScale(size.x, size.y, size.z, piece.TargetLongestMeters);
            int longestAxis = BoneWallVisualLayoutRules.ResolveLongestAxisIndex(size.x, size.y, size.z);
            Quaternion rotation = AxisFixToRotation(BoneWallVisualLayoutRules.ResolveAxisFix(piece.AxisMode, longestAxis))
                * Quaternion.Euler(piece.PitchDegrees, piece.YawDegrees, piece.RollDegrees);

            holder.localScale = Vector3.one * fit;
            holder.localRotation = rotation;
            // holder 的缩放/旋转同样作用在子件偏移上：扣掉「几何中心相对 holder 的偏移 × 缩放」后按旋转搬过去
            holder.localPosition = target - rotation * (center * fit);
        }

        /// <summary>量克隆体的可见包围盒：<see cref="SkillProjectiles.CloneRenderers"/> 只保留部件的 lossyScale，
        /// 所以部件空间尺寸 = <c>mesh.bounds.size × part.localScale</c>；多部件取并集（骨件是单网格，并集退化为本身）。</summary>
        private static bool TryMeasureClonedPiece(Transform cloneRoot, out Vector3 size, out Vector3 center)
        {
            size = Vector3.zero;
            center = Vector3.zero;
            if (cloneRoot == null) return false;

            var filters = cloneRoot.GetComponentsInChildren<MeshFilter>(true);
            bool any = false;
            Vector3 min = Vector3.zero;
            Vector3 max = Vector3.zero;
            for (int i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;

                Bounds meshBounds = filter.sharedMesh.bounds;
                Vector3 partScale = filter.transform.localScale;   // CloneRenderers 只保留源件 lossyScale
                Vector3 partCenter = Vector3.Scale(meshBounds.center, partScale);
                Vector3 partHalf = Vector3.Scale(meshBounds.size, partScale) * 0.5f;
                Vector3 partMin = partCenter - partHalf;
                Vector3 partMax = partCenter + partHalf;

                if (!any)
                {
                    min = partMin;
                    max = partMax;
                    any = true;
                }
                else
                {
                    min = Vector3.Min(min, partMin);
                    max = Vector3.Max(max, partMax);
                }
            }

            if (!any) return false;
            size = max - min;
            center = (min + max) * 0.5f;
            return true;
        }

        /// <summary>纯枚举 → Unity 四元数的**唯一**翻译点（表在 <see cref="BoneWallVisualLayoutRules.ResolveAxisFix"/>）。</summary>
        private static Quaternion AxisFixToRotation(BoneWallVisualAxisFix fix)
        {
            switch (fix)
            {
                case BoneWallVisualAxisFix.RollPlus90: return Quaternion.Euler(0f, 0f, 90f);
                case BoneWallVisualAxisFix.YawPlus90: return Quaternion.Euler(0f, 90f, 0f);
                case BoneWallVisualAxisFix.PitchMinus90: return Quaternion.Euler(-90f, 0f, 0f);
                default: return Quaternion.identity;
            }
        }

        /// <summary>
        /// 紧急回落告警（一次性）。顺序纪律同「先判日志通道、后占去重槽」：
        /// 日志不可用时**不占闸**，否则这一次会话里再也喊不出来。
        /// </summary>
        private static void WarnVanillaBoneFallbackOnce()
        {
            if (s_vanillaBoneFallbackWarned) return;
            if (DouluoPlugin.Log == null) return;
            s_vanillaBoneFallbackWarned = true;
            DouluoPlugin.Log.LogWarning("[BoneWall] 原版骨件取件失败，骨墙视觉回落到旧程序化拼块"
                + "（规格书 §5-G6 唯一豁免边；碰撞盒/血量/联网/行为零改动）");
        }

        /// <summary>
        /// 旧程序化骨墙视觉（**紧急回落专用**，G6a 之前的主路径）：底座 Cube + 7 根自拼尖刺 + 魂力光柱。
        /// 只由 <see cref="BuildBoneWallVisuals"/> 的回落分支调用（正常路径禁 <c>CreatePrimitive</c>，有源码锁钉死）。
        /// 保留原样是为了「原版件取不到时也不出现隐形障碍」；不再投入美术迭代。
        /// </summary>
        private static void BuildProceduralBoneWallVisuals(Transform visualRoot, int layer)
        {
            if (visualRoot == null) return;

            Material boneMat = ProcAssets.GetMaterial(BoneTint);
            Material darkBoneMat = ProcAssets.GetMaterial(new Color(0.56f, 0.50f, 0.44f, 1f));
            Material glowMat = ProcAssets.GetGlowMaterial(new Color(SoulBoneTint.r, SoulBoneTint.g, SoulBoneTint.b, 0.9f));

            // 骨墙底座（贴地脊骨）
            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cube);
            StripCollider(plinth);
            plinth.name = "bone_plinth";
            plinth.layer = layer;
            plinth.transform.SetParent(visualRoot, false);
            plinth.transform.localPosition = new Vector3(0f, 0.22f, 0f);
            plinth.transform.localScale = new Vector3(4.1f, 0.44f, 0.82f);
            ApplyMaterial(plinth, darkBoneMat);

            // 7 根程序化骨刺沿横向排列形成真实障碍轮廓
            Mesh spikeMesh = GetOrCreateSpikeMesh();
            float[] xs = { -1.65f, -1.10f, -0.55f, 0f, 0.55f, 1.10f, 1.65f };
            float[] heights = { 1.75f, 2.20f, 2.45f, 2.70f, 2.40f, 2.15f, 1.70f };
            float[] widths = { 0.46f, 0.52f, 0.56f, 0.62f, 0.56f, 0.52f, 0.46f };
            float[] rollDegs = { 10f, 5f, -3f, 0f, 3f, -5f, -10f };
            float[] pitchDegs = { 6f, -4f, 5f, 0f, -5f, 4f, -6f };

            for (int i = 0; i < xs.Length; i++)
            {
                var spike = new GameObject("bone_spike_" + i);
                spike.layer = layer;
                spike.transform.SetParent(visualRoot, false);
                spike.transform.localPosition = new Vector3(xs[i], 0.15f, 0f);
                spike.transform.localRotation = Quaternion.Euler(pitchDegs[i], (i % 2 == 0 ? 12f : -12f), rollDegs[i]);
                spike.transform.localScale = new Vector3(widths[i], heights[i], widths[i] * 1.1f);

                var mf = spike.AddComponent<MeshFilter>();
                mf.sharedMesh = spikeMesh;
                var mr = spike.AddComponent<MeshRenderer>();
                if (boneMat != null) mr.sharedMaterial = boneMat;
            }

            // 核心魂力骨纹光柱（居中低强度发亮提示障碍边界）
            var core = GameObject.CreatePrimitive(PrimitiveType.Cube);
            StripCollider(core);
            core.name = "bone_core_glow";
            core.layer = layer;
            core.transform.SetParent(visualRoot, false);
            core.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            core.transform.localScale = new Vector3(3.5f, 0.12f, 0.22f);
            ApplyMaterial(core, glowMat);
        }

        private static Mesh GetOrCreateSpikeMesh()
        {
            if (s_spikeMesh != null) return s_spikeMesh;

            // 四棱尖刺网格（底面 y=0 宽 1x1，顶脊 y=1 收尖，带法线用于光照）
            var verts = new Vector3[]
            {
                // Front face
                new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.08f, 1f, 0.06f),
                new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.08f, 1f, 0.06f), new Vector3(-0.08f, 1f, 0.06f),
                // Back face
                new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.08f, 1f, -0.06f),
                new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.08f, 1f, -0.06f), new Vector3(0.08f, 1f, -0.06f),
                // Left face
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(-0.08f, 1f, 0.06f),
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.08f, 1f, 0.06f), new Vector3(-0.08f, 1f, -0.06f),
                // Right face
                new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(0.08f, 1f, -0.06f),
                new Vector3(0.5f, 0f, 0.5f), new Vector3(0.08f, 1f, -0.06f), new Vector3(0.08f, 1f, 0.06f),
                // Top cap
                new Vector3(-0.08f, 1f, 0.06f), new Vector3(0.08f, 1f, 0.06f), new Vector3(0.08f, 1f, -0.06f),
                new Vector3(-0.08f, 1f, 0.06f), new Vector3(0.08f, 1f, -0.06f), new Vector3(-0.08f, 1f, -0.06f)
            };
            var tris = new int[verts.Length];
            for (int i = 0; i < tris.Length; i++) tris[i] = i;

            var mesh = new Mesh();
            mesh.name = "dd_bone_spike_mesh";
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_spikeMesh = mesh;
            return s_spikeMesh;
        }

        private static void StripCollider(GameObject go)
        {
            if (go == null) return;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
        }

        private static void ApplyMaterial(GameObject go, Material mat)
        {
            if (go == null || mat == null) return;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
        }

        public static bool Handle(SkillExecutionContext ctx)
        {
            if (ctx == null || ctx.Caster == null || ctx.Soul == null || ctx.Plan == null) return false;

            EnsurePrefab();
            SkillPrimitiveRunner.PlayPresentation(ctx);

            Vector3 casterPos = ctx.Caster.transform.position;
            Vector3 casterFwd = ctx.Caster.transform.forward;
            Vector3 aimPoint = SkillProjectiles.AimPoint(ctx.Caster);

            float configuredDist = ctx.Plan.Delivery.Distance > 0f
                ? ctx.Plan.Delivery.Distance
                : ctx.Plan.Targeting.Range;
            float maxDist = BoneWallRules.ResolveMaxCastDistance(configuredDist);

            BoneWallPlacement placement = BoneWallRules.ResolvePlacement(
                new DdVec3(casterPos.x, casterPos.y, casterPos.z),
                new DdVec3(casterFwd.x, casterFwd.y, casterFwd.z),
                new DdVec3(aimPoint.x, aimPoint.y, aimPoint.z),
                maxDist,
                BoneWallRules.MinSafeDistanceFromCaster);

            if (!placement.IsValid)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BoneWall] placement rejected: " + placement.RejectReason);
                }
                return false;
            }

            Vector3 pos = SnapToGround(new Vector3(placement.Position.X, placement.Position.Y, placement.Position.Z));
            Quaternion rot = Quaternion.Euler(0f, placement.FacingYawDegrees, 0f);

            // B 波 D 片：壁存续秒数走单源 HookDurationRules（投送时长 > 载荷 `duration` > 骨墙默认 7s）。
            // 6~8s 的钳制仍**只由** `BoneWallRules.ClampLifetime` 负责（本处 min/max 故意开区间）：
            // 规则常量与本函数不各写一份 6/8，`ClampLifetime` 仍是唯一钳制点（其 NaN/0 ⇒ 默认 7 的兜底也不会空转）。
            float requestedLife = HookDurationRules.Resolve(
                ctx.Plan.Delivery.Duration,
                ctx.Plan.Payloads,
                BoneWallRules.DefaultLifetimeSeconds,
                0f,
                float.MaxValue);
            float lifetime = BoneWallRules.ClampLifetime(requestedLife);

            // B 波 V 片：皮肤由**本发计划里的声明**决定（`set_cooldown_or_flag{flag=dd_w17_vine_wall}`）——
            // 不能在钩子入口 `TryConsumeFlag`：施法编排里 special_handler 在第 1 步分发，而 set_cooldown_or_flag
            // 载荷要到第 3 步（instant 分支）/ 本方法的 ExecuteSecondaryPayloads 才结算⇒ 入口读到的只会是上一发残留的旗标，
            // 第一发藤蔓墙会变骨墙。读声明则第一发就对，也不靠旗标生命周期（取证与取舍见 BoneWallSkinRules 类头）。
            BoneWallSkin skin = BoneWallSkinRules.ResolveFromFlag(BoneWallSkinRules.HasVineWallFlag(ctx.Plan.Payloads));

            // 工单 09：记录最近一次放置的避脚下/限距位移结果（供 dd_bonewalls 只读回显）
            LastPushedOut = placement.PushedOutOfCaster;
            LastClamped = placement.DistanceClamped;

            // 骨墙属**召唤物**：HP 按 2026-12-07 拍板保留**旧年份倍率**（ArchetypeRules.RingYearMultiplier 1.0~1.6），
            // 不跟技能伤害环系数（0.2~1.0）同步 —— 否则环 9 骨墙凭空降 37%（1.60 → 1.00），召唤物不该随伤害曲线走。
            // cfg 仍读「年限倍率步长/上限」两根旋钮：经 SkillSystem.SkillQualityStepPct/CapPct 同一对 accessor
            //（与年份质量层共用，缺省同源 ArchetypeRules 常量）—— 禁在宿主再抄一份 cfg 读取。
            float yearMult = ctx.Skill != null
                ? ArchetypeRules.RingYearMultiplier(
                    SkillSystem.EffectiveRingYear(ctx.Soul, ctx.Skill),
                    SkillSystem.SkillQualityStepPct,
                    SkillSystem.SkillQualityCapPct)
                : 1f;
            int hp = BoneWallRules.ComputeBoneWallHp(ctx.Soul.Level, ctx.Soul.RingsAbsorbed, yearMult);

            GameObject wall = SpawnWallObject(pos, rot, hp, lifetime, skin);
            if (wall == null) return false;

            SkillSystem.SpawnVfx("fx_crit", pos + Vector3.up * 0.6f);
            DdNovaRing.Spawn(pos, new Color(0.75f, 0.68f, 0.92f, 1f), 2.8f, 0.35f);
            // 联机表现 C · Wave 3（#32）：骨墙/藤蔓墙升起的远端重建（fxKind 12 CritRing）
            RemoteCastFxRuntime.SendEventFx(ctx.Caster, ctx.Plan.SkillId, SkillFxEventFxKind.CritRing,
                pos, pos + Vector3.up * 0.6f, 2.8f, 0.35f, new Color(0.75f, 0.68f, 0.92f, 1f), 0f);

            // 若技能同时配置了附带伤害/减益/增益负载，在骨墙落点附近结算一次
            ExecuteSecondaryPayloads(ctx, pos);

            // 声明用旗标即用即清：皮肤判定已按「计划声明」完成（上面），旗标本身没有任何运行时消费者——
            // 不消费的话它会带着 duration 在魂力标志表里躺满 7 秒，被下一发/别的读点误读。
            // 与 SkillPrimitiveRunner.SetFlag/TryConsumeFlag 同一张表（同一把 Trim 口径）。
            float declaredFlagValue;
            SkillPrimitiveRunner.TryConsumeFlag(ctx.Soul, BoneWallSkinRules.VineWallFlag, out declaredFlagValue);

            DouluoPlugin.ShowMsg(ctx.DisplayName + "：升起" + BoneWallSkinRules.DescribeWallNoun(skin)
                + "（HP " + hp + "，持续 " + lifetime.ToString("0.#") + "s）");
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BoneWall] spawned skin=" + BoneWallSkinRules.SlugOf(skin)
                    + " pos=" + pos.ToString("0.0")
                    + " yaw=" + placement.FacingYawDegrees.ToString("0")
                    + " hp=" + hp + " ttl=" + lifetime.ToString("0.#")
                    + " pushedOut=" + placement.PushedOutOfCaster
                    + " clamped=" + placement.DistanceClamped);
            }
            return true;
        }

        private static GameObject SpawnWallObject(Vector3 pos, Quaternion rot, int hp, float lifetime, BoneWallSkin skin)
        {
            GameObject template = s_prefab ?? (ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(BoneWallPrefabName) : null);
            GameObject go;

            if (template != null)
            {
                go = UnityEngine.Object.Instantiate(template, pos, rot);
            }
            else
            {
                // 极早期兜底：仅在 PrefabManager 尚未就绪时本地创建基础墙体
                go = new GameObject(BoneWallPrefabName);
                go.transform.position = pos;
                go.transform.rotation = rot;
                ConfigurePrefabComponents(go);
            }

            if (go == null) return null;

            var dest = go.GetComponent<Destructible>();
            if (dest != null)
            {
                dest.m_health = hp;
            }

            var nv = go.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                var zdo = nv.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    zdo.Set("health", (float)hp);
                    zdo.Set(ZdoHpKey, (float)hp);
                    zdo.Set(ZdoTtlKey, lifetime);
                    zdo.Set(ZdoExpireNetKey, SoulRing.NetNow() + lifetime);
                    // 皮肤跟着实例走（非持久键）：远端靠这一行看到同一套视觉（§6.2 T4）
                    zdo.Set(ZdoSkinKey, BoneWallSkinRules.ToZdoInt(skin));
                }
            }

            var timer = go.GetComponent<DdBoneWallBehaviour>() ?? go.AddComponent<DdBoneWallBehaviour>();
            timer.Configure(hp, lifetime);
            return go;
        }

        private static Vector3 SnapToGround(Vector3 candidate)
        {
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            if (Physics.Raycast(candidate + Vector3.up * 6f, Vector3.down, out RaycastHit gh, 24f, groundMask, QueryTriggerInteraction.Ignore))
            {
                candidate.y = gh.point.y;
                return candidate;
            }
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(candidate, out float zh))
            {
                candidate.y = zh;
            }
            return candidate;
        }

        private static void ExecuteSecondaryPayloads(SkillExecutionContext ctx, Vector3 wallPos)
        {
            if (ctx.Plan.Payloads == null || ctx.Plan.Payloads.Count == 0) return;
            IReadOnlyList<Character> targets = ctx.Selection != null ? ctx.Selection.Characters : Array.Empty<Character>();
            if (targets.Count == 0 && (ctx.Plan.Targeting.Kind == SkillTargeting.Self || ctx.Plan.Targeting.Kind == SkillTargeting.WorldTerrain))
            {
                float r = ctx.Plan.Delivery.Radius > 0f ? ctx.Plan.Delivery.Radius * Mathf.Max(0.1f, ctx.RadiusMultiplier) : 3.2f;
                targets = SkillTargetProvider.QuerySphereCharacters(ctx.Caster, wallPos, r).EnemyCharacters;
            }
            SkillPayloadExecutor.ExecutePayloads(ctx, targets, wallPos, 1f, skipBreakTerrain: true);
        }
    }

    /// <summary>
    /// 骨墙实例生命周期与 HP 同步组件：
    /// 强制 `ZDO.Persistent = false`，读取同步血量写入 <see cref="Destructible.m_health"/>，
    /// 在 <see cref="BoneWallRules.ClampLifetime"/>（6~8 秒）到期后于 Owner 端调用 `ZNetView.Destroy()`。
    /// </summary>
    public sealed class DdBoneWallBehaviour : MonoBehaviour
    {
        private ZNetView _nview;
        private Destructible _destructible;
        private bool _configuredLocal;
        private float _expireAtLocal;
        private float _expireAtNet;
        private bool _destroying;
        private float _spawnedAt;
        private bool _destructibleHooked;
        private bool _visualChecked;
        private float _lastReadZdoHp;

        public void Configure(int hp, float lifetimeSeconds)
        {
            _configuredLocal = true;
            _spawnedAt = Time.time;
            float clampedTtl = BoneWallRules.ClampLifetime(lifetimeSeconds);
            _expireAtLocal = Time.time + clampedTtl;
            _expireAtNet = SoulRing.NetNow() + clampedTtl;

            if (_destructible == null) _destructible = GetComponent<Destructible>();
            if (_destructible != null && hp > 0)
            {
                _destructible.m_health = hp;
            }
            HookDestructibleEvents();
        }

        void Awake()
        {
            _nview = GetComponent<ZNetView>();
            _destructible = GetComponent<Destructible>();
            if (_spawnedAt <= 0f) _spawnedAt = Time.time;
            HookDestructibleEvents();
        }

        // 真实伤害管道（Destructible.Damage -> RPC_Damage -> Destroy）命中时落日志，供端内回归断言「可被攻击击破」
        private void HookDestructibleEvents()
        {
            if (_destructibleHooked || _destructible == null) return;
            _destructibleHooked = true;
            _destructible.m_onDestroyed += OnWallDestroyedByDamage;
        }

        private void OnWallDestroyedByDamage()
        {
            if (_destroying) return;
            _destroying = true;
            long owner = 0L;
            try
            {
                if (_nview != null && _nview.IsValid())
                {
                    var zdo = _nview.GetZDO();
                    if (zdo != null)
                    {
                        owner = zdo.GetOwner();
                        // 血量真源是 ZDO 的 health 键（Destructible.RPC_Damage 只回写 ZDO，m_health 只剩初始化值）
                        _lastReadZdoHp = zdo.GetFloat("health", _destructible != null ? _destructible.m_health : 0f);
                    }
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BoneWall] owner read failed: " + e.Message);
            }
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BoneWall] destroyed by damage hp=" + _lastReadZdoHp.ToString("0") + " owner=" + owner);
            }
        }

        void Start()
        {
            // G6a：每面墙建自己的骨件视觉（材质实例归自己，销毁时一并释放）。
            // 放在 Start 而不是 prefab 上：prefab 是全实例共享模板，材质共享会引出「兄弟墙销毁带走全场材质」的洋红。
            BoneWallRuntime.EnsureInstanceVisuals(gameObject);

            if (_nview == null) _nview = GetComponent<ZNetView>();
            if (_destructible == null) _destructible = GetComponent<Destructible>();

            if (_nview != null && _nview.IsValid())
            {
                ZDO zdo = _nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    float zdoHp = zdo.GetFloat(BoneWallRuntime.ZdoHpKey, 0f);
                    if (zdoHp > 0f && _destructible != null)
                    {
                        _destructible.m_health = zdoHp;
                    }

                    if (!_configuredLocal)
                    {
                        float ttl = BoneWallRules.ClampLifetime(zdo.GetFloat(BoneWallRuntime.ZdoTtlKey, BoneWallRules.DefaultLifetimeSeconds));
                        float netExpire = zdo.GetFloat(BoneWallRuntime.ZdoExpireNetKey, 0f);
                        _expireAtNet = netExpire > 0f ? netExpire : (SoulRing.NetNow() + ttl);
                        _expireAtLocal = Time.time + ttl;
                    }
                }
            }
            else if (!_configuredLocal)
            {
                float ttl = BoneWallRules.DefaultLifetimeSeconds;
                _expireAtLocal = Time.time + ttl;
                _expireAtNet = SoulRing.NetNow() + ttl;
            }
        }

        void Update()
        {
            if (_destroying) return;

            // 洋红防线第二道（一次性）：出生 1 秒后复检一次材质。
            // 建库时体检通过、之后被谁销毁/踢回默认材质 —— 这一档只有「活着的墙自己看自己」才发现得了（第 1 轮端内洋红无日志=盲区）。
            if (!_visualChecked && Time.time >= _spawnedAt + 1f)
            {
                _visualChecked = true;
                var visual = transform.Find(BoneWallRuntime.VisualRootName);
                if (visual != null) BoneWallRuntime.ValidateVisualMaterials(visual.gameObject);
            }

            if (_nview == null || !_nview.IsValid())
            {
                if (Time.time >= _expireAtLocal)
                {
                    _destroying = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[BoneWall] expired age=" + (Time.time - _spawnedAt).ToString("0.0"));
                    }
                    // 工单 13：nview 无效也不能直接 Destroy —— 若 ZDO 仍挂在 ZDOMan 会留僵尸引用；统一走安全销毁
                    ZNetDestroyUtil.SafeDestroyZNet(gameObject);
                }
                return;
            }

            ZDO zdo = _nview.GetZDO();
            if (zdo != null && zdo.Persistent)
            {
                zdo.Persistent = false;
            }

            if (!_nview.IsOwner()) return;

            float expireNet = zdo != null ? zdo.GetFloat(BoneWallRuntime.ZdoExpireNetKey, _expireAtNet) : _expireAtNet;
            if (SoulRing.NetNow() >= expireNet || Time.time >= _expireAtLocal)
            {
                _destroying = true;
                SkillSystem.SpawnVfx("vfx_HitSparks", transform.position + Vector3.up * 0.9f);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[BoneWall] expired age=" + (Time.time - _spawnedAt).ToString("0.0"));
                }
                _nview.Destroy();
            }
        }
    }
}
