using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// G6b（伤害范围可视化波次）实体障碍视觉原版化换皮：把三套自拼几何（4 Cube 冰柱 / 3 Cylinder 根须 / 3 Cube 灰岩）
    /// 换成原版资产。**联网壳/血量/碰撞/行为零改动，只换视觉子节点**（壳的碰撞盒赋值与 ZDO 键在
    /// <see cref="BossObstacleRuntime.ApplyObstacleShape"/> 里一行未动）。
    ///
    /// <para>
    /// <b>三条换皮路线（规格书 §5-G6 路线裁决，v3）</b>：
    /// <list type="bullet">
    /// <item><b>冰</b> = <c>IceBlocker</c> 子树（7 根 IceSpike02 + 冰蓝点光，11 节点；先例 m14 S04 冰障，
    ///   <see cref="DragonIceBlockerRules.PrefabName"/> 单源）——多部件 ⇒ 整节点子树克隆。</item>
    /// <item><b>根</b> = 候选表 <see cref="StructureCloneRules.RootSubtreePrefabCandidates"/>（首选 <c>HugeRoot1</c>）——
    ///   多部件 ⇒ 整节点子树克隆。</item>
    /// <item><b>岩</b> = <c>fx_fader_meteorsmash</c> 的子物件 <c>Meteor</c> 网格 + <c>mat_fader_meteor</c>
    ///   （<see cref="FaderEntranceFx.TryGetMeteorRockModel"/> 先例：只读 prefab 资产，零 Instantiate、零新材质实例）——
    ///   单网格共享资产，不参与材质实例化 ⇒ 也**绝不能**交给 <see cref="SkillProjectiles.DestroyClonedMaterials"/> 盲扫
    ///   （那一下会把游戏原版共享材质删掉，是材质污染事故的反面）。</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// <b>整节点子树克隆四步（SpiritPhantom / DdVanillaFxClone 范式）</b>：
    /// ① 非激活 staging 里 <c>Instantiate</c>（挂起 Awake）；② 剥离建筑/世界道具组件（名单单源
    /// <see cref="StructureCloneRules"/>，物理组件走基类）；③ 量包围盒 + 纯 Core 拟合
    /// （<see cref="StructureVisualFitRules.Resolve"/>）算根缩放与贴地位移；④ 换材质实例后 <c>SetParent</c> 出去 = 激活。
    /// **子树内部各部件相对 TRS 一律不动**（整节点实例化天然保持；这正是本片不走
    /// <c>SkillProjectiles.CloneRenderers</c> 的原因——它把每个部件归零到原点）。
    /// </para>
    ///
    /// <para>
    /// <b>确定性约束（红线）</b>：换皮必须是 <c>(visual, size)</c> 决定的**确定性函数**——双端各自重建必须逐位一致。
    /// 因此本文件：零 <c>Random</c>、零 <c>Time</c>、零生物群系/世界种子判据、候选 prefab 按固定顺序取第一个命中的。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实（豁免边，规格书 §5-G6 显式登记）</b>：取件失败 / 量不到几何 / 拟合退化 ⇒ 返回 false 并
    /// **只告警一次**，由调用方回落到旧程序化视觉（隐形障碍比自拼更糟）。这是禁令的唯一豁免边：
    /// 正常路径恒为克隆件，端内视觉终把关必须确认。
    /// </para>
    /// </summary>
    internal static class VanillaStructureVisual
    {
        /// <summary>失败告警去重表（同一个失败点只吵一次，防 8 件障碍 × 每次施放刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>整节点克隆的暂存父节点名（探针/端内目检可搜）。</summary>
        private const string StagingName = "dd_structure_staging";

        /// <summary>
        /// 为某套视觉生成原版换皮外观，挂到 <paramref name="parent"/>（= <c>dd_obstacle_visual</c>）下。
        /// 返回 true = 真的接上了原版资产；false = 调用方必须走程序化回落。
        /// <paramref name="s"/> 必须已是 <see cref="BossMechanicRules.ClampObstacleSize"/> 钳制后的值
        /// （<see cref="BossObstacleRuntime.ApplyObstacleShape"/> 传进来就是钳制值，此处不再二次钳——恒等自钳是死代码）。
        /// </summary>
        public static bool TryBuild(Transform parent, int layer, BossObstacleVisual visual, float s, Color tint)
        {
            if (parent == null) return false;
            try
            {
                switch (visual)
                {
                    case BossObstacleVisual.Rock:
                        return TryBuildMeteorRock(parent, layer, s);

                    case BossObstacleVisual.Root:
                        return TryBuildClonedSubtree(parent, layer, s, ResolveRootPrefab(visual), visual, tint);

                    default:
                        // Ice（枚举三值语义不重命名、不新增：默认分支就是冰，与 ApplyObstacleShape 的 switch 同构）
                        return TryBuildClonedSubtree(parent, layer, s, ResolveNamedPrefab(DragonIceBlockerRules.PrefabName, visual), visual, tint);
                }
            }
            catch (Exception e)
            {
                // 本 catch **直接写日志**（不走 WarnOnce，也不吞 Exception）：Gate b catch 双棘轮只认
                // catch 块内的日志调用，经辅助方法转发会被计成 silent；拆出 TakeWarnSlot 后行为一字不差：
                // 同一文案（含 "[Obstacle] " 前缀）、同一去重表（s_warned 同 key）、同一行。
                string warnKey = "build-" + visual;
                if (TakeWarnSlot(warnKey))
                {
                    DouluoPlugin.Log.LogWarning("[Obstacle] 原版 " + visual
                        + " 视觉构建异常（本件回落程序化外观，碰撞/血量/寿命零变化）：" + e.Message);
                }
                return false;
            }
        }

        // ---------- 岩：单网格共享资产（零 Instantiate、零新材质） ----------

        /// <summary>
        /// 灰岩 = 原版火球落地那颗石头的**网格 + 材质**（与 <c>MeteorDescentRuntime.BuildNativeRock</c> 同一个资源）。
        /// 新建的 GameObject 只挂 MeshFilter/MeshRenderer（无碰撞体、无 ZDO、无动画），缩放/贴地由 Core 拟合给出。
        /// 共享资产的代价与收益都如实：材质不染色（原版 mat_fader_meteor 的岩体+裂痕观感原样保留）、
        /// 销毁时**不需要也不允许**释放材质（那会删掉游戏资产）。
        /// </summary>
        private static bool TryBuildMeteorRock(Transform parent, int layer, float s)
        {
            Mesh mesh;
            Material material;
            if (!FaderEntranceFx.TryGetMeteorRockModel(out mesh, out material) || mesh == null || material == null)
            {
                WarnOnce("rock-asset", "原版陨石石体取不到（fx_fader_meteorsmash/Meteor 与 projectile_meteor_fader 均无可用网格）"
                    + " —— 灰岩回落程序化外观（观感降级，碰撞/血量/寿命零变化）");
                return false;
            }

            GameObject go = new GameObject("dd_obstacle_rock_meteor");
            go.layer = layer;
            go.transform.SetParent(parent, false);

            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;                       // 共享资产：不复制网格
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;             // 共享资产：不实例化材质 ⇒ 零泄漏

            StructureVisualFit fit = StructureVisualFitRules.Resolve(
                new DdVec3(mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z),
                new DdVec3(mesh.bounds.center.x, mesh.bounds.center.y, mesh.bounds.center.z),
                ObstacleBox(s));
            if (!fit.IsValid)
            {
                WarnOnce("rock-fit", "灰岩拟合退化（原版石体包围盒尺寸非法：" + mesh.bounds.size + "）—— 灰岩回落程序化外观");
                UnityEngine.Object.Destroy(go);
                return false;
            }

            ApplyFit(go.transform, fit);
            return true;
        }

        // ---------- 冰 / 根：整节点子树克隆 ----------

        private static bool TryBuildClonedSubtree(
            Transform parent, int layer, float s, GameObject prefab, BossObstacleVisual visual, Color tint)
        {
            if (prefab == null) return false;   // 取件失败已在 Resolve* 里告警过（VanillaAssetLookup 自带去重）

            GameObject staging = new GameObject(StagingName);
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，剥离才有效
            GameObject clone = null;
            Material[] owned = null;
            try
            {
                clone = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (clone == null)
                {
                    WarnOnce("instantiate-" + visual, "原版 " + visual + " 克隆实例化返回 null —— 本件回落程序化外观");
                    return false;
                }
                clone.name = "dd_obstacle_" + visual + "_vanilla";

                // ① 剥离（staging 非激活 ⇒ DestroyImmediate 安全；激活时这些组件已物理不存在）
                StripStructureComponents(clone);

                // ② 量**克隆根局部单位**下的包围盒（与根自身缩放无关；子树内部 TRS 一个都不读改）
                Vector3 size;
                Vector3 center;
                if (!TryMeasureLocalBounds(clone, out size, out center))
                {
                    WarnOnce("bounds-" + visual, "原版 " + visual + " 子树量不到网格几何 —— 本件回落程序化外观");
                    return false;
                }

                // ③ 拟合（纯 Core 纯函数：只由（资产几何, s）决定 ⇒ 双端确定性）
                StructureVisualFit fit = StructureVisualFitRules.Resolve(
                    new DdVec3(size.x, size.y, size.z),
                    new DdVec3(center.x, center.y, center.z),
                    ObstacleBox(s));
                if (!fit.IsValid)
                {
                    WarnOnce("fit-" + visual, "原版 " + visual + " 拟合退化（局部包围盒 " + size + "）—— 本件回落程序化外观");
                    return false;
                }

                // ④ 挂到视觉根 = 脱离非激活暂存即激活（联网/物理/自毁/音效组件已剥 ⇒ 激活面安全）。
                //    显式 SetActive(true) 是防御位：若原版 prefab 根是非激活模板，克隆一挂上去会整个隐形。
                clone.transform.SetParent(parent, false);
                clone.SetActive(true);
                ApplyFit(clone.transform, fit);
                SetLayerRecursive(clone, layer);

                // ⑤ 材质实例化 + 记录归属（复用 SkillProjectiles 的材质单源；返回的列表**只含我们自己 new 的实例**）
                owned = SkillProjectiles.InstanceClonedMaterials(clone, tint);
                if (owned == null || owned.Length == 0)
                {
                    WarnOnce("materials-" + visual, "原版 " + visual + " 克隆件没有可用渲染材质 —— 本件回落程序化外观");
                    return false;
                }

                // ⑥ 材质回收挂视觉根：宿主销毁（到期/被拆/重建/退世界）时释放本轮实例。
                //    只在冰/根这条路挂——岩走共享资产，**没有**我们的实例可释放（盲扫会删掉游戏材质）。
                DdStructureVisualLifetime lifetime = parent.GetComponent<DdStructureVisualLifetime>();
                if (lifetime == null) lifetime = parent.gameObject.AddComponent<DdStructureVisualLifetime>();
                lifetime.Track(owned);
                owned = null;   // 归属已移交回收组件，退出时不得再销毁

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogDebug("[Obstacle] 换皮 " + visual + " prefab=" + prefab.name
                        + " nodes=" + clone.transform.childCount + " scale=" + fit.Scale.ToString()
                        + " offset=" + fit.Offset.ToString() + " s=" + s.ToString("0.0"));
                }
                return true;
            }
            finally
            {
                // 失败路径（owned 仍非 null = 归属未移交回收组件）：
                // ① 本轮已实例化的材质必须自己收回（视觉根这时还没挂回收组件，指望不上它）；
                // ② 已挂到视觉根上的半成品克隆要拆掉（还挂在 staging 里的那份随 staging 一起回收）。
                if (owned != null)
                {
                    for (int i = 0; i < owned.Length; i++)
                    {
                        if (owned[i] != null) UnityEngine.Object.Destroy(owned[i]);
                    }
                    if (clone != null) UnityEngine.Object.Destroy(clone);
                }
                // 暂存父节点绝不泄漏（成功时克隆已脱离；失败时残留实例随父节点一起回收）
                if (staging != null) UnityEngine.Object.Destroy(staging);
            }
        }

        /// <summary>取件（冰：固定名字）：三级回落 + 缓存 + 落空告警一次，全部复用 <see cref="VanillaAssetLookup"/>。</summary>
        private static GameObject ResolveNamedPrefab(string prefabName, BossObstacleVisual visual)
        {
            GameObject prefab = VanillaAssetLookup.Resolve(prefabName);
            if (prefab == null)
            {
                WarnOnce("prefab-" + visual, "原版 " + visual + " prefab 取件失败（资源改名/移除？）：" + prefabName
                    + " —— 本件回落程序化外观");
            }
            return prefab;
        }

        /// <summary>
        /// 取件（根：候选表按**固定顺序**取第一个命中的）。顺序单源在
        /// <see cref="StructureCloneRules.RootSubtreePrefabCandidates"/>：禁随机、禁按群系换皮（双端确定性红线）。
        /// </summary>
        private static GameObject ResolveRootPrefab(BossObstacleVisual visual)
        {
            IReadOnlyList<string> candidates = StructureCloneRules.RootSubtreePrefabCandidates;
            for (int i = 0; i < candidates.Count; i++)
            {
                GameObject prefab = VanillaAssetLookup.Resolve(candidates[i]);
                if (prefab != null) return prefab;
            }
            WarnOnce("prefab-" + visual, "原版 " + visual + " prefab 全部取件失败（候选："
                + string.Join(" / ", candidates) + "）—— 本件回落程序化外观");
            return null;
        }

        // ---------- 剥离 ----------

        /// <summary>
        /// 剥离建筑/世界道具侧组件：① 类型名名单单源 <see cref="StructureCloneRules.IsCloneStripName"/>；
        /// ② <see cref="Collider"/> / <see cref="Rigidbody"/> 按**基类**判定（覆盖 Box/Sphere/Mesh/Capsule 全部子类，
        /// 与 <c>SkillProjectiles.StripInteractiveComponents</c> 同口径——按名字列会漏掉子类）；
        /// ③ 残余 <see cref="AudioSource"/> 静音（个别 prefab 直接挂 AudioSource 而不走 ZSFX）。
        /// 全部 <c>DestroyImmediate</c>：此时克隆挂在非激活 staging 下，同步销毁安全且「激活即不存在」。
        /// </summary>
        private static void StripStructureComponents(GameObject clone)
        {
            if (clone == null) return;

            MonoBehaviour[] behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour c = behaviours[i];
                if (c == null) continue;
                if (!StructureCloneRules.IsCloneStripName(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }

            Collider[] colliders = clone.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null) UnityEngine.Object.DestroyImmediate(colliders[i]);
            }

            Rigidbody[] bodies = clone.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] != null) UnityEngine.Object.DestroyImmediate(bodies[i]);
            }

            AudioSource[] sources = clone.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] != null) sources[i].mute = true;
            }
        }

        // ---------- 度量 / 落位 ----------

        /// <summary>
        /// 累加子树里全部静态网格在**克隆根局部单位**下的包围盒。
        /// 用 <c>MeshFilter.sharedMesh.bounds</c>（资产数据）而不是 <c>Renderer.bounds</c>（受启用/动画/相机影响），
        /// 保证同一个 prefab 双端量出逐位相同的数——这是确定性约束的度量侧保证。
        /// 矩阵口径：<c>worldToLocalMatrix(根) × localToWorldMatrix(网格)</c> = 网格相对根的局部链（根的自身缩放被抵消），
        /// 于是「根缩放 = 拟合缩放」时代的最终尺寸恒等于 <c>局部尺寸 × 拟合缩放</c>。
        /// </summary>
        private static bool TryMeasureLocalBounds(GameObject cloneRoot, out Vector3 size, out Vector3 center)
        {
            size = Vector3.zero;
            center = Vector3.zero;
            if (cloneRoot == null) return false;

            Matrix4x4 toRoot = cloneRoot.transform.worldToLocalMatrix;
            bool has = false;
            Bounds acc = default(Bounds);

            MeshFilter[] filters = cloneRoot.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;
                Accumulate(ref has, ref acc, filter.sharedMesh.bounds, toRoot * filter.transform.localToWorldMatrix);
            }

            // 蒙皮网格兜底（世界道具通常没有；有也只量 bind pose 包围盒，作为几何存在性判据足够）
            SkinnedMeshRenderer[] skins = cloneRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < skins.Length; i++)
            {
                SkinnedMeshRenderer skin = skins[i];
                if (skin == null || skin.sharedMesh == null) continue;
                Accumulate(ref has, ref acc, skin.sharedMesh.bounds, toRoot * skin.transform.localToWorldMatrix);
            }

            if (!has) return false;
            size = acc.size;
            center = acc.center;
            return true;
        }

        private static void Accumulate(ref bool has, ref Bounds acc, Bounds localBounds, Matrix4x4 matrix)
        {
            Vector3 c = localBounds.center;
            Vector3 e = localBounds.extents;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = new Vector3(
                    c.x + ((corner & 1) == 0 ? -e.x : e.x),
                    c.y + ((corner & 2) == 0 ? -e.y : e.y),
                    c.z + ((corner & 4) == 0 ? -e.z : e.z));
                Vector3 transformed = matrix.MultiplyPoint3x4(point);
                if (!has)
                {
                    acc = new Bounds(transformed, Vector3.zero);
                    has = true;
                }
                else
                {
                    acc.Encapsulate(transformed);
                }
            }
        }

        /// <summary>目标碰撞盒三轴尺寸（米）——系数单源在 Core（与碰撞盒赋值行交叉锁）。</summary>
        private static DdVec3 ObstacleBox(float s)
        {
            return new DdVec3(
                StructureVisualFitRules.ObstacleColliderWidthMeters * s,
                StructureVisualFitRules.ObstacleColliderHeightMeters * s,
                StructureVisualFitRules.ObstacleColliderWidthMeters * s);
        }

        /// <summary>
        /// 唯一写根变换的地方（整文件只有这一处写 <c>localPosition/localRotation/localScale</c>）：
        /// 子树挂到视觉根、朝向归零（不受宿主朝向之外的随机量影响）、缩放与贴地位移吃 Core 拟合结果。
        /// **禁在别处再写子树内部节点的 TRS**——那就是「拍平」故障的复发口。
        /// </summary>
        private static void ApplyFit(Transform t, StructureVisualFit fit)
        {
            if (t == null || !fit.IsValid) return;
            t.localPosition = new Vector3(fit.Offset.X, fit.Offset.Y, fit.Offset.Z);
            t.localRotation = Quaternion.identity;
            t.localScale = new Vector3(fit.Scale.X, fit.Scale.Y, fit.Scale.Z);
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            if (root == null) return;
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }

        /// <summary>
        /// 告警闩的「占槽」半步：日志通道不可用 ⇒ false（不白吃掉槽）；同 key 已占 ⇒ false。
        /// 顺序就是原来的语义（先判 Log null 再占槽）——拆出来只为了让 catch 体内能**直接**写日志：
        /// Gate b 的 silent 判定只看 catch 块内有无日志调用，转发给 <see cref="WarnOnce"/> 会被计成 silent。
        /// </summary>
        private static bool TakeWarnSlot(string key)
        {
            if (DouluoPlugin.Log == null) return false;
            return s_warned.Add(key);
        }

        private static void WarnOnce(string key, string message)
        {
            if (!TakeWarnSlot(key)) return;
            DouluoPlugin.Log.LogWarning("[Obstacle] " + message);
        }
    }

    /// <summary>
    /// 实体障碍换皮视觉的**材质回收组件**（挂视觉根 <c>dd_obstacle_visual</c> 上）。
    /// 宿主销毁（TTL 到期 / 被拆 / <c>ApplyObstacleShape</c> 重建成型 / 退出世界）时释放本轮克隆出来的材质实例。
    ///
    /// <para>
    /// <b>为什么只 Destroy 记录在案的实例、绝不盲扫</b>：岩（灰岩）走的是原版共享资产
    /// （<c>mat_fader_meteor</c>），盲扫把共享材质 Destroy 掉 = 游戏里所有用同一材质的物件集体变洋红。
    /// 冰/根走独立实例（<see cref="SkillProjectiles.InstanceClonedMaterials"/> 保证每个渲染器都是新实例），
    /// 所以「谁 new 的谁销毁」这条账必须以**列表**显式持有，而不是靠扫场景。
    /// </para>
    /// </summary>
    public sealed class DdStructureVisualLifetime : MonoBehaviour
    {
        private Material[] _ownedMaterials;

        /// <summary>登记本组件负责释放的材质实例（由 <see cref="VanillaStructureVisual"/> 在换材质后立刻移交归属）。</summary>
        public void Track(Material[] owned)
        {
            _ownedMaterials = owned;
        }

        void OnDestroy()
        {
            Material[] owned = _ownedMaterials;
            _ownedMaterials = null;
            if (owned == null) return;
            for (int i = 0; i < owned.Length; i++)
            {
                if (owned[i] != null) UnityEngine.Object.Destroy(owned[i]);
            }
        }
    }
}
