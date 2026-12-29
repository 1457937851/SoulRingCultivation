using System;
using System.Collections.Generic;
using System.Reflection;
using Jotunn.Managers;
using UnityEngine;

namespace DouluoDalu
{
    // M5-04 切片 S2：实体障碍泛化（冰柱 / 根须 / 灰岩）。
    //
    // 复用 BoneWallRuntime 的联网实体范式（Jotunn PrefabManager 注册 + ZNetView + Destructible +
    // ZDO.Persistent=false + 6~8s TTL + Owner 侧安全销毁），把「单套骨墙」泛化成三套程序化视觉：
    //   * Ice  = 冰柱/冰锥（S04 冰霜龙母；S08 冰柱随 m16 真身槽重排退役，Ice 视觉仍供 S04 使用）
    //   * Root = 根须（S02 古树长老）
    //   * Rock = 灰岩/陨石——P0 片 2 起无运行时消费（S05/S07 走天降陨石驱动、不经 SpawnFor），仅默认档/校准参考
    //
    // 红线：
    //   - 绝不碰高度图 / 永久地形（只放限时实体，ZDO.Persistent=false + 到期安全销毁，不污染存档）；
    //   - 限时到期安全销毁：复用 ZNetDestroyUtil（工单 13 收口，防僵尸 ZDO 卡死出生点）；
    //   - 程序化视觉零 AssetBundle、零 CSV；不新增枚举到 SkillSpecialHandler / SkillPayloadKind。
    //
    // 入口 SpawnFor(Player, BossMechanicSpec)：由 S4 映射接入在真身期调用；本切片只提供完整运行时，
    // 障碍 HP 暂用骨墙基准（S4 再接线真实等级/环数/年份）。

    public static class BossObstacleRuntime
    {
        public const string ObstaclePrefabName = "DdBossObstacle";
        public const string ZdoHpKey = "dd_obstacle_hp";
        public const string ZdoTtlKey = "dd_obstacle_ttl";
        public const string ZdoExpireNetKey = "dd_obstacle_expire_net";
        public const string ZdoVisualKey = "dd_obstacle_visual"; // 0=Ice 1=Root 2=Rock
        public const string ZdoSizeKey = "dd_obstacle_size";

        private static GameObject s_prefab;

        /// <summary>G6b 换皮回落告警闩（同一种视觉只报一次；见 <see cref="WarnReskinFallbackOnce"/>）。</summary>
        private static readonly HashSet<string> s_reskinFallbackWarned = new HashSet<string>(StringComparer.Ordinal);
        private static readonly FieldInfo NamedPrefabsField = typeof(ZNetScene).GetField(
            "m_namedPrefabs", BindingFlags.NonPublic | BindingFlags.Instance);

        public static GameObject Prefab { get { return s_prefab; } }

        public static void EnsurePrefab()
        {
            try
            {
                var pm = PrefabManager.Instance;
                if (pm == null) return;

                if (s_prefab == null)
                {
                    s_prefab = pm.GetPrefab(ObstaclePrefabName);
                }

                if (s_prefab == null)
                {
                    GameObject created = pm.CreateEmptyPrefab(ObstaclePrefabName, true);
                    if (created == null)
                    {
                        if (DouluoPlugin.Log != null)
                        {
                            DouluoPlugin.Log.LogWarning("[BossObstacle] PrefabManager.CreateEmptyPrefab returned null");
                        }
                        return;
                    }

                    ConfigurePrefabComponents(created);
                    s_prefab = created;

                    if (pm.GetPrefab(ObstaclePrefabName) == null)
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
                    DouluoPlugin.Log.LogWarning("[BossObstacle] EnsurePrefab failed: " + e.Message);
                }
            }
        }

        private static void ConfigurePrefabComponents(GameObject root)
        {
            if (root == null) return;

            int layer = ResolveObstacleLayer();
            root.layer = layer;

            var nv = root.GetComponent<ZNetView>();
            if (nv == null) nv = root.AddComponent<ZNetView>();
            nv.m_persistent = false;
            nv.m_distant = false;
            nv.m_type = ZDO.ObjectType.Solid;
            nv.m_syncInitialScale = false;

            var box = root.GetComponent<BoxCollider>();
            if (box == null) box = root.AddComponent<BoxCollider>();
            // 默认形状在 ApplyObstacleShape 按实际尺寸覆写；此处只给一个合法初值
            box.center = new Vector3(0f, 1.0f, 0f);
            box.size = new Vector3(1.1f, 2.0f, 1.1f);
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

            if (root.GetComponent<DdBossObstacleBehaviour>() == null)
            {
                root.AddComponent<DdBossObstacleBehaviour>();
            }

            StripRootPrimitiveVisual(root);
        }

        /// <summary>
        /// 剥掉 prefab 根自带的那颗 Cube 网格（端内回归 regC 缺陷「冰障碍底座洋红方块」的真身）。
        ///
        /// <para>
        /// 实证（与 G6a 骨墙同一病根）：Jotunn <c>PrefabManager.CreateEmptyPrefab</c> 用
        /// <c>GameObject.CreatePrimitive(PrimitiveType.Cube)</c> 造 prefab 根——它自带 <c>MeshFilter</c> +
        /// <c>MeshRenderer</c>，材质是 Unity 内置 <c>Default-Material</c>（Standard 在 Unity 6 Valheim 被剥离）
        /// ⇒ 每件障碍底部都挂着一颗 1m 的**纯洋红方块**。换皮前它被自拼视觉（Cube 底座类）遮住大半，
        /// 换成原版冰刺簇/巨根/陨石后裸露出来（regC：冰刺形状正确、底座洋红）。
        /// 我们只要它的 <c>BoxCollider</c>（形状由 <see cref="ApplyObstacleShape"/> 按 s 覆写），网格必须剥掉。
        /// </para>
        /// <para>
        /// <b>必须同步剥（DestroyImmediate）</b>：本例紧接着就 Instantiate 障碍实例，延迟到帧末的 <c>Destroy</c>
        /// 会让同一帧生成的第一件仍带着洋红方块（G6a 第一轮同款坑，已端内实证）。prefab 根是运行时 GameObject
        /// （非资产）且处于非激活态 ⇒ DestroyImmediate 安全。<b>碰撞盒/壳组件零改动</b>。
        /// </para>
        /// <para>
        /// 与 <c>BoneWallRuntime.StripRootPrimitiveVisual</c>（G6a 先例）是同一病根的两份**就地**实现：那份被
        /// <c>tests/BoneWallVanillaVisualTests</c> 的方法体锁锚定在 BoneWallRuntime.cs 里，本片为「只动 G6b 归属文件」
        /// 不跨片抽公共助手（否则要同步改 G6a 已端内回归的调用与锁）；两处将来若要改，须同批改（登记为收敛债）。
        /// </para>
        /// </summary>
        private static void StripRootPrimitiveVisual(GameObject root)
        {
            if (root == null) return;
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
                if (zns.GetPrefab(ObstaclePrefabName) == null)
                {
                    pm.RegisterToZNetScene(prefab);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BossObstacle] RegisterToZNetScene failed: " + e.Message);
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
                    int hash = ObstaclePrefabName.GetStableHashCode();
                    dict[hash] = prefab;
                }
            }
        }

        private static int ResolveObstacleLayer()
        {
            int piece = LayerMask.NameToLayer("piece");
            if (piece >= 0) return piece;
            int solid = LayerMask.NameToLayer("static_solid");
            if (solid >= 0) return solid;
            return 0;
        }

        /// <summary>
        /// 为某 Boss 的 Obstacle 机制生成一批实体障碍（落点/数量/尺寸/散布全部消费
        /// <see cref="BossMechanicRules.ObstacleLayoutFor"/>）。非 Obstacle 规格返回 false 并落日志。
        /// P0 片 1b：多收 <paramref name="soul"/> 供站入伤害/减速 tick（仅 S02 根须启用，见
        /// <see cref="BossMechanicRules.TickProfileFor"/>）；未启用档实体行为与旧版零变化。
        /// </summary>
        public static bool SpawnFor(Player caster, SoulState soul, BossMechanicSpec spec)
        {
            if (caster == null)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BossObstacle] SpawnFor: caster null");
                return false;
            }
            if (soul == null)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[BossObstacle] SpawnFor: soul null");
                return false;
            }
            if (spec.Kind != BossMechanicKind.Obstacle)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BossObstacle] SpawnFor: spec kind=" + spec.Kind + " is not Obstacle (key=" + spec.Key + ")");
                }
                return false;
            }

            EnsurePrefab();

            Vector3 casterPos = caster.transform.position;
            Vector3 casterFwd = caster.transform.forward;
            Vector3 aimPoint = SkillProjectiles.AimPoint(caster);

            BossObstacleLayout layout = BossMechanicRules.ObstacleLayoutFor(spec.Key);

            BoneWallPlacement placement = BoneWallRules.ResolvePlacement(
                new DdVec3(casterPos.x, casterPos.y, casterPos.z),
                new DdVec3(casterFwd.x, casterFwd.y, casterFwd.z),
                new DdVec3(aimPoint.x, aimPoint.y, aimPoint.z),
                BoneWallRules.MaxCastDistance,
                BoneWallRules.MinSafeDistanceFromCaster);

            if (!placement.IsValid)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[BossObstacle] placement rejected: " + placement.RejectReason);
                }
                return false;
            }

            Vector3 center = SnapToGround(new Vector3(placement.Position.X, placement.Position.Y, placement.Position.Z));

            float ttl = BossMechanicRules.ClampObstacleTtl(spec.ObstacleTtlSeconds);
            // 障碍 HP 暂用骨墙基准（0 级 0 环 1 倍年份）；S4 映射接入时接线真实等级/环数/年份
            int hp = BoneWallRules.ComputeBoneWallHp(0, 0, 1f);

            IReadOnlyList<DdVec3> offsets = BossMechanicRules.ComputeObstacleOffsets(layout.Count, layout.SpreadRadiusMeters);

            int spawned = 0;
            for (int i = 0; i < offsets.Count; i++)
            {
                DdVec3 off = offsets[i];
                Vector3 pos = new Vector3(center.x + off.X, center.y, center.z + off.Z);
                pos = SnapToGround(pos);
                Quaternion rot = Quaternion.Euler(0f, placement.FacingYawDegrees, 0f);

                GameObject go = SpawnObstacleObject(pos, rot, layout.Visual, layout.SizeMeters, hp, ttl, caster, soul, spec.Key);
                if (go != null) spawned++;
            }

            SkillSystem.SpawnVfx("vfx_HitSparks", center + Vector3.up * 0.9f);
            DdNovaRing.Spawn(center, VisualTintColor(layout.Visual), 2.2f, 0.35f);

            DouluoPlugin.ShowMsg("升起实体障碍（" + VisualDisplayName(layout.Visual) + " × " + spawned + "，持续 " + ttl.ToString("0.#") + "s）");
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossObstacle] spawned visual=" + layout.Visual
                    + " count=" + spawned + " size=" + layout.SizeMeters.ToString("0.0")
                    + " spread=" + layout.SpreadRadiusMeters.ToString("0.0")
                    + " ttl=" + ttl.ToString("0.#") + " hp=" + hp);
            }
            return spawned > 0;
        }

        private static GameObject SpawnObstacleObject(
            Vector3 pos, Quaternion rot, BossObstacleVisual visual, float size, int hp, float ttl,
            Player caster, SoulState soul, string mechanicKey)
        {
            GameObject template = s_prefab ?? (ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(ObstaclePrefabName) : null);
            GameObject go;

            if (template != null)
            {
                go = UnityEngine.Object.Instantiate(template, pos, rot);
            }
            else
            {
                // 极早期兜底：PrefabManager 尚未就绪时本地创建基础实体
                go = new GameObject(ObstaclePrefabName);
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
                    zdo.Set(ZdoTtlKey, ttl);
                    zdo.Set(ZdoExpireNetKey, SoulRing.NetNow() + ttl);
                    zdo.Set(ZdoVisualKey, (int)visual);
                    zdo.Set(ZdoSizeKey, size);
                }
            }

            ApplyObstacleShape(go, visual, size);

            var timer = go.GetComponent<DdBossObstacleBehaviour>() ?? go.AddComponent<DdBossObstacleBehaviour>();
            timer.Configure(hp, ttl, visual, size);
            timer.ConfigureTick(caster, soul, mechanicKey);
            return go;
        }

        /// <summary>把实例的碰撞体与程序化视觉按（视觉类型 + 尺寸）重建，供本地生成与远端 Start 共用。</summary>
        public static void ApplyObstacleShape(GameObject go, BossObstacleVisual visual, float size)
        {
            if (go == null) return;

            float s = BossMechanicRules.ClampObstacleSize(size);
            int layer = go.layer;

            var box = go.GetComponent<BoxCollider>();
            if (box != null)
            {
                box.center = new Vector3(0f, 1.0f * s, 0f);
                box.size = new Vector3(1.1f * s, 2.0f * s, 1.1f * s);
            }

            Transform existing = go.transform.Find("dd_obstacle_visual");
            if (existing != null)
            {
                UnityEngine.Object.Destroy(existing.gameObject);
            }

            var visualRoot = new GameObject("dd_obstacle_visual");
            visualRoot.layer = layer;
            visualRoot.transform.SetParent(go.transform, false);

            switch (visual)
            {
                case BossObstacleVisual.Ice:
                    BuildIceVisual(visualRoot.transform, layer, s);
                    break;
                case BossObstacleVisual.Root:
                    BuildRootVisual(visualRoot.transform, layer, s);
                    break;
                default:
                    BuildRockVisual(visualRoot.transform, layer, s);
                    break;
            }
        }

        private static void BuildIceVisual(Transform parent, int layer, float s)
        {
            // G6b（伤害范围可视化波次）：原版 IceBlocker 子树整节点克隆换皮（多部件 ⇒ 走整节点路线）。
            // 取件失败/退化 ⇒ 告警一次 + 旧程序化视觉紧急回落（规格书 §5-G6 唯一豁免边：隐形障碍比自拼更糟）。
            if (VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Ice, s, VisualTintColor(BossObstacleVisual.Ice)))
            {
                return;
            }
            WarnReskinFallbackOnce(BossObstacleVisual.Ice);
            BuildIceVisualFallback(parent, layer, s);
        }

        private static void BuildRootVisual(Transform parent, int layer, float s)
        {
            // G6b：原版沼泽巨根子树整节点克隆换皮（候选表按固定顺序取第一个命中的，禁随机/禁群系换皮）。
            if (VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Root, s, VisualTintColor(BossObstacleVisual.Root)))
            {
                return;
            }
            WarnReskinFallbackOnce(BossObstacleVisual.Root);
            BuildRootVisualFallback(parent, layer, s);
        }

        private static void BuildRockVisual(Transform parent, int layer, float s)
        {
            // G6b：原版陨石石体单网格共享资产（网格+材质零 Instantiate，MeteorDescentRuntime 先例）。
            if (VanillaStructureVisual.TryBuild(parent, layer, BossObstacleVisual.Rock, s, VisualTintColor(BossObstacleVisual.Rock)))
            {
                return;
            }
            WarnReskinFallbackOnce(BossObstacleVisual.Rock);
            BuildRockVisualFallback(parent, layer, s);
        }

        /// <summary>
        /// G6b 换皮回落告警闩：同一种视觉只吵一次（8 件障碍 × 每次施放全刷 = 刷屏），
        /// 且必须说人话（「观感降级，碰撞/血量/寿命零变化」）——回落是禁令的唯一豁免边，不许静默。
        /// </summary>
        private static void WarnReskinFallbackOnce(BossObstacleVisual visual)
        {
            if (DouluoPlugin.Log == null) return;
            string key = "reskin-fallback-" + visual;
            if (!s_reskinFallbackWarned.Add(key)) return;
            DouluoPlugin.Log.LogWarning("[BossObstacle] 原版 " + visual + " 视觉取件失败 —— 本端回落旧程序化外观"
                + "（观感降级，碰撞/血量/寿命零变化；该告警只报一次）");
        }

        // ---- 以下三个 *Fallback = G6b 前的自拼几何（紧急回落专用；正常路径永远不执行到这里） ----

        private static void BuildIceVisualFallback(Transform parent, int layer, float s)
        {
            Material iceMat = ProcAssets.GetMaterial(new Color(0.62f, 0.78f, 0.95f, 1f));
            Material iceGlow = ProcAssets.GetGlowMaterial(new Color(0.55f, 0.72f, 0.98f, 0.85f));

            GameObject main = CreatePrimitiveNoCollider(PrimitiveType.Cube, "ice_shard_main", layer, parent);
            main.transform.localPosition = new Vector3(0f, 0.9f * s, 0f);
            main.transform.localScale = new Vector3(0.62f * s, 1.8f * s, 0.62f * s);
            ApplyMaterial(main, iceMat);

            GameObject left = CreatePrimitiveNoCollider(PrimitiveType.Cube, "ice_shard_left", layer, parent);
            left.transform.localPosition = new Vector3(-0.32f * s, 0.5f * s, 0.08f * s);
            left.transform.localRotation = Quaternion.Euler(0f, 0f, -16f);
            left.transform.localScale = new Vector3(0.34f * s, 1.0f * s, 0.34f * s);
            ApplyMaterial(left, iceMat);

            GameObject right = CreatePrimitiveNoCollider(PrimitiveType.Cube, "ice_shard_right", layer, parent);
            right.transform.localPosition = new Vector3(0.32f * s, 0.5f * s, -0.08f * s);
            right.transform.localRotation = Quaternion.Euler(0f, 0f, 16f);
            right.transform.localScale = new Vector3(0.34f * s, 1.0f * s, 0.34f * s);
            ApplyMaterial(right, iceMat);

            GameObject core = CreatePrimitiveNoCollider(PrimitiveType.Cube, "ice_core_glow", layer, parent);
            core.transform.localPosition = new Vector3(0f, 1.75f * s, 0f);
            core.transform.localScale = new Vector3(0.24f * s, 0.5f * s, 0.24f * s);
            ApplyMaterial(core, iceGlow);
        }

        private static void BuildRootVisualFallback(Transform parent, int layer, float s)
        {
            Material rootMat = ProcAssets.GetMaterial(new Color(0.45f, 0.30f, 0.16f, 1f));
            Material rootGlow = ProcAssets.GetGlowMaterial(new Color(0.42f, 0.26f, 0.12f, 0.7f));

            GameObject trunk = CreatePrimitiveNoCollider(PrimitiveType.Cylinder, "root_trunk", layer, parent);
            trunk.transform.localPosition = new Vector3(0f, 0.8f * s, 0f);
            trunk.transform.localScale = new Vector3(0.30f * s, 0.8f * s, 0.30f * s);
            ApplyMaterial(trunk, rootMat);

            GameObject branch1 = CreatePrimitiveNoCollider(PrimitiveType.Cylinder, "root_branch_1", layer, parent);
            branch1.transform.localPosition = new Vector3(-0.28f * s, 0.55f * s, 0.12f * s);
            branch1.transform.localRotation = Quaternion.Euler(0f, 0f, 32f);
            branch1.transform.localScale = new Vector3(0.16f * s, 0.6f * s, 0.16f * s);
            ApplyMaterial(branch1, rootMat);

            GameObject branch2 = CreatePrimitiveNoCollider(PrimitiveType.Cylinder, "root_branch_2", layer, parent);
            branch2.transform.localPosition = new Vector3(0.30f * s, 0.58f * s, -0.10f * s);
            branch2.transform.localRotation = Quaternion.Euler(0f, 0f, -28f);
            branch2.transform.localScale = new Vector3(0.16f * s, 0.6f * s, 0.16f * s);
            ApplyMaterial(branch2, rootMat);

            GameObject core = CreatePrimitiveNoCollider(PrimitiveType.Cube, "root_core_glow", layer, parent);
            core.transform.localPosition = new Vector3(0f, 0.3f * s, 0f);
            core.transform.localScale = new Vector3(0.36f * s, 0.2f * s, 0.36f * s);
            ApplyMaterial(core, rootGlow);
        }

        private static void BuildRockVisualFallback(Transform parent, int layer, float s)
        {
            Material rockMat = ProcAssets.GetMaterial(new Color(0.45f, 0.45f, 0.48f, 1f));
            Material rockGlow = ProcAssets.GetGlowMaterial(new Color(0.55f, 0.42f, 0.28f, 0.55f));

            GameObject boulder = CreatePrimitiveNoCollider(PrimitiveType.Cube, "rock_boulder", layer, parent);
            boulder.transform.localPosition = new Vector3(0f, 0.55f * s, 0f);
            boulder.transform.localRotation = Quaternion.Euler(8f, 22f, 11f);
            boulder.transform.localScale = new Vector3(1.0f * s, 1.15f * s, 0.95f * s);
            ApplyMaterial(boulder, rockMat);

            GameObject baseRock = CreatePrimitiveNoCollider(PrimitiveType.Cube, "rock_base", layer, parent);
            baseRock.transform.localPosition = new Vector3(0f, 0.17f * s, 0f);
            baseRock.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            baseRock.transform.localScale = new Vector3(1.15f * s, 0.35f * s, 1.1f * s);
            ApplyMaterial(baseRock, rockMat);

            GameObject core = CreatePrimitiveNoCollider(PrimitiveType.Cube, "rock_core_glow", layer, parent);
            core.transform.localPosition = new Vector3(0f, 0.9f * s, 0f);
            core.transform.localScale = new Vector3(0.4f * s, 0.3f * s, 0.4f * s);
            ApplyMaterial(core, rockGlow);
        }

        private static GameObject CreatePrimitiveNoCollider(PrimitiveType type, string name, int layer, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = layer;
            go.transform.SetParent(parent, false);
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            return go;
        }

        private static void ApplyMaterial(GameObject go, Material mat)
        {
            if (go == null || mat == null) return;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
        }

        private static Color VisualTintColor(BossObstacleVisual visual)
        {
            switch (visual)
            {
                case BossObstacleVisual.Ice: return new Color(0.55f, 0.72f, 0.98f, 1f);
                case BossObstacleVisual.Root: return new Color(0.42f, 0.26f, 0.12f, 1f);
                default: return new Color(0.55f, 0.42f, 0.28f, 1f);
            }
        }

        private static string VisualDisplayName(BossObstacleVisual visual)
        {
            switch (visual)
            {
                case BossObstacleVisual.Ice: return "冰柱";
                case BossObstacleVisual.Root: return "根须";
                default: return "灰岩";
            }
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
    }

    /// <summary>
    /// 实体障碍实例生命周期与 HP 同步组件（泛化自 DdBoneWallBehaviour）：
    /// 强制 ZDO.Persistent=false、同步血量到 Destructible、按 ZDO 视觉键重建程序化外观，
    /// 到期（TTL 经 <see cref="BossMechanicRules.ClampObstacleTtl"/> 严钳 6~8s）由 Owner 端
    /// 走 <see cref="ZNetDestroyUtil.SafeDestroyZNet"/> 安全销毁，绝不污染存档。
    /// </summary>
    public sealed class DdBossObstacleBehaviour : MonoBehaviour
    {
        private ZNetView _nview;
        private Destructible _destructible;
        private bool _configuredLocal;
        private float _expireAtLocal;
        private float _expireAtNet;
        private bool _destroying;
        private float _spawnedAt;
        private bool _destructibleHooked;

        // P0 片 1b：站入伤害/减速 tick（仅 S02 根须启用；仅 Owner 端生效，远端实例零开销零伤害）
        private Player _tickCaster;
        private SoulState _tickSoul;
        private LearnedSkill _tickSkill;
        private BossObstacleTickProfile _tickProfile;
        private float _nextTickAt;

        public void Configure(int hp, float lifetimeSeconds, BossObstacleVisual visual, float size)
        {
            _configuredLocal = true;
            _spawnedAt = Time.time;
            float clampedTtl = BossMechanicRules.ClampObstacleTtl(lifetimeSeconds);
            _expireAtLocal = Time.time + clampedTtl;
            _expireAtNet = SoulRing.NetNow() + clampedTtl;

            if (_destructible == null) _destructible = GetComponent<Destructible>();
            if (_destructible != null && hp > 0)
            {
                _destructible.m_health = hp;
            }
            BossObstacleRuntime.ApplyObstacleShape(gameObject, visual, size);
            HookDestructibleEvents();
        }

        /// <summary>
        /// P0 片 1b：挂「站入范围受伤害 + 减速」tick。参数档来自 <see cref="BossMechanicRules.TickProfileFor"/>；
        /// 未启用（Disabled）/非本片范围（S04 冰锥 / S05·S07 陨石灰岩 / B27 树根；S08 自 m16 起无 Obstacle）时不挂
        /// 任何 tick，实体行为与旧版零变化。
        /// 仅生成端（本地 Owner）调用：远端实例不经 ConfigureTick，自然零 tick（tick 伤害由 Owner 端对怪结算，
        /// 经 <see cref="Character.Damage"/> 原版路由同步，减速复用 <see cref="DdEnemyDebuffs.ApplySlow"/> 跨端路由）。
        /// </summary>
        public void ConfigureTick(Player caster, SoulState soul, string mechanicKey)
        {
            _tickProfile = BossMechanicRules.TickProfileFor(mechanicKey);
            if (!_tickProfile.Enabled) return;
            _tickCaster = caster;
            _tickSoul = soul;
            _tickSkill = new LearnedSkill
            {
                WuhunId = soul != null ? soul.SoulId : "",
                SkillId = string.IsNullOrEmpty(mechanicKey) ? "dd_obstacle_tick" : mechanicKey,
                Name = "根须缠绕",
                Type = "active",
                Slot = 1,
                Order = 1
            };
            _nextTickAt = Time.time + _tickProfile.TickIntervalSeconds;
        }

        void Awake()
        {
            _nview = GetComponent<ZNetView>();
            _destructible = GetComponent<Destructible>();
            if (_spawnedAt <= 0f) _spawnedAt = Time.time;
            HookDestructibleEvents();
        }

        private void HookDestructibleEvents()
        {
            if (_destructibleHooked || _destructible == null) return;
            _destructibleHooked = true;
            _destructible.m_onDestroyed += OnObstacleDestroyedByDamage;
        }

        private void OnObstacleDestroyedByDamage()
        {
            if (_destroying) return;
            _destroying = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[BossObstacle] destroyed by damage hp="
                    + (_destructible != null ? _destructible.m_health.ToString("0") : "?"));
            }
        }

        void Start()
        {
            if (_nview == null) _nview = GetComponent<ZNetView>();
            if (_destructible == null) _destructible = GetComponent<Destructible>();

            if (_nview != null && _nview.IsValid())
            {
                ZDO zdo = _nview.GetZDO();
                if (zdo != null)
                {
                    zdo.Persistent = false;
                    float zdoHp = zdo.GetFloat(BossObstacleRuntime.ZdoHpKey, 0f);
                    if (zdoHp > 0f && _destructible != null)
                    {
                        _destructible.m_health = zdoHp;
                    }

                    if (!_configuredLocal)
                    {
                        BossObstacleVisual visual = (BossObstacleVisual)Math.Clamp(
                            zdo.GetInt(BossObstacleRuntime.ZdoVisualKey, 0), 0, 2);
                        float size = zdo.GetFloat(BossObstacleRuntime.ZdoSizeKey, BossMechanicRules.DefaultObstacleSize);
                        BossObstacleRuntime.ApplyObstacleShape(gameObject, visual, size);

                        float ttl = BossMechanicRules.ClampObstacleTtl(
                            zdo.GetFloat(BossObstacleRuntime.ZdoTtlKey, BossMechanicRules.DefaultObstacleTtlSeconds));
                        float netExpire = zdo.GetFloat(BossObstacleRuntime.ZdoExpireNetKey, 0f);
                        _expireAtNet = netExpire > 0f ? netExpire : (SoulRing.NetNow() + ttl);
                        _expireAtLocal = Time.time + ttl;
                    }
                }
            }
            else if (!_configuredLocal)
            {
                float ttl = BossMechanicRules.DefaultObstacleTtlSeconds;
                _expireAtLocal = Time.time + ttl;
                _expireAtNet = SoulRing.NetNow() + ttl;
            }
        }

        void Update()
        {
            if (_destroying) return;

            if (_nview == null || !_nview.IsValid())
            {
                if (Time.time >= _expireAtLocal)
                {
                    _destroying = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogInfo("[BossObstacle] expired age=" + (Time.time - _spawnedAt).ToString("0.0"));
                    }
                    // 工单 13：nview 无效也不直接 Destroy —— 走安全销毁，防僵尸 ZDO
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

            float expireNet = zdo != null ? zdo.GetFloat(BossObstacleRuntime.ZdoExpireNetKey, _expireAtNet) : _expireAtNet;
            if (SoulRing.NetNow() >= expireNet || Time.time >= _expireAtLocal)
            {
                _destroying = true;
                SkillSystem.SpawnVfx("vfx_HitSparks", transform.position + Vector3.up * 0.9f);
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[BossObstacle] expired age=" + (Time.time - _spawnedAt).ToString("0.0"));
                }
                _nview.Destroy();
                return;
            }

            // P0 片 1b：站入范围伤害 + 减速 tick（仅启用档且施法者存活时；未启用档恒跳过零开销；
            // 死亡判与其它驱动同口径：幻影/领域/陨石/落雷均判 IsDead）
            if (_tickProfile.Enabled && _tickCaster != null && !_tickCaster.IsDead() && Time.time >= _nextTickAt)
            {
                _nextTickAt = Time.time + _tickProfile.TickIntervalSeconds;
                TickDamage();
            }
        }

        /// <summary>
        /// 站入 tick 结算（P0 片 1b）：范围内敌对目标吃钝击 dot + 减速。伤害/减速通路与幻影/领域同款：
        /// 伤害经 <see cref="CombatDamageApplier.ComputeSkillDamage"/> + <see cref="Character.Damage"/>（原版路由同步），
        /// 减速经 <see cref="DdEnemyDebuffs.ApplySlow"/>（SE_DdSlow 移速 + 攻速组件 + 跨端 RPC 路由）。
        /// </summary>
        private void TickDamage()
        {
            if (_tickCaster == null || _tickSoul == null || _tickSkill == null || !_tickProfile.Enabled) return;

            SkillTargetSelection sel = SkillTargetProvider.QuerySphereCharacters(_tickCaster, transform.position, _tickProfile.RadiusMeters);
            if (sel.EnemyCharacters.Count == 0) return;

            SkillDamageResult dmg = CombatDamageApplier.ComputeSkillDamage(_tickSoul, _tickSkill, _tickProfile.DamageCoeff, "blunt");

            using (SkillHitScope.Enter())
            {
                for (int i = 0; i < sel.EnemyCharacters.Count; i++)
                {
                    Character c = sel.EnemyCharacters[i];
                    if (!SkillTargetSnapshot.IsHostileEnemy(_tickCaster, c)) continue;

                    var hit = new HitData();
                    CombatDamageApplier.WriteDamage(hit, dmg);
                    hit.m_point = c.transform.position + Vector3.up * 0.8f;
                    Vector3 dir = c.transform.position - transform.position;
                    dir.y = 0f;
                    hit.m_dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.forward;
                    hit.m_staggerMultiplier = 0.2f; // 缠绕轻踉跄，不击退
                    hit.m_hitType = HitData.HitType.PlayerHit;
                    hit.m_skill = Skills.SkillType.ElementalMagic;
                    hit.SetAttacker(_tickCaster);
                    c.Damage(hit);

                    // 减速复用仓内既有通路（SE_DdSlow 移速 + DdAttackSlow 攻速 + 跨端 RPC 路由）
                    DdEnemyDebuffs.ApplySlow(c, _tickProfile.SlowPct, BossMechanicRules.ObstacleSlowSeconds);
                }
            }
        }
    }
}
