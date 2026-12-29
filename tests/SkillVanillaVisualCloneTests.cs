using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// m10 龙母演出对齐波 片 2.5 xUnit：原版造型接入器扩「粒子 + 点光」。
    ///
    /// 取证事实（本片输入）：`dragon_ice_projectile` = 1 MeshFilter + 1 MeshRenderer（片 1 已克隆）
    /// + `flames` / `sparcs_world` 两个 ParticleSystem(+ParticleSystemRenderer) + 1 个 Point light(Light+LightFlicker)。
    /// 片 1 只克隆网格，于是火光/火花/点光全被丢掉——本片补上，并守住三条纪律：
    ///   ① 造型与伤害分离（ADR-0005）：整节点克隆时把 Projectile/ZNetView/ZSyncTransform/TimedDestruction/
    ///      CamShaker/Aoe/HitArea/Destructible/Collider/Rigidbody 在**非激活 staging 里**剥掉；
    ///   ② 材质必须是独立实例（`new Material(...)`）：写进原版共享材质 = 全服串色/洋红事故的唯一根因；
    ///   ③ 零 CSV 行 / 零枚举 / 零 RPC / 零 ZDO / 零 cfg、不改原版资产。
    ///
    /// **诚实声明**：Unity 侧运行时行为（真的克隆出几套粒子/几盏灯、材质是不是独立实例）在本工程里无法离线断言
    /// ——测试工程只引 Core（tests/DouluoDalu.Tests.csproj 无 UnityEngine 引用）。所以本类锁的是**结构与单源**
    /// （克隆路径走没走、剥离名单从哪来、材质在哪一处实例化、回收口径覆盖哪些渲染器、输入面是否零 diff），
    /// 运行时数量与观感由端内回归 + 尘目检签字兜底（见交付义务）。
    /// </summary>
    public sealed class SkillVanillaVisualCloneTests
    {
        // ============================================================================================
        // 1. 克隆覆盖面：网格 + 粒子 + 点光三条路径都在 CloneRenderers 里
        // ============================================================================================

        [Fact]
        public void CloneRenderers_CoversMeshParticlesAndLights()
        {
            string body = ProjectilesBody("private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)");

            // 三条路径各自从源 prefab 子树取元件（含未激活子物件）
            Assert.Contains("GetComponentsInChildren<MeshFilter>(true)", body);
            Assert.Contains("GetComponentsInChildren<ParticleSystem>(true)", body);
            Assert.Contains("GetComponentsInChildren<Light>(true)", body);
            // 粒子/点光走「整节点克隆」两个入口（网格仍是逐 MeshFilter 复制）
            Assert.Contains("CloneParticleSystemNode(ps, src, dst, color)", body);
            Assert.Contains("CloneLightNode(light, src, dst, color)", body);
            // 计数口径：每成功克隆一个视觉元件 n++，n > 0 才算「接上了」
            Assert.Contains("n++;", body);
            Assert.Contains("return n > 0;", body);
        }

        [Fact]
        public void VfxCloning_IsScopedToProjectileVisual_WeaponVisualStaysOldBehaviour()
        {
            // 影响面收敛的唯一手段：粒子/点光只在 includeVfx=true 时克隆，而只有投射物接入器传 true
            // （武器链有一条「克隆手持活物件 ItemDrop 实例」的路径，不在本片范围）
            string clone = ProjectilesBody("private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)");
            int gateAt = clone.IndexOf("if (includeVfx)", StringComparison.Ordinal);
            int psAt = clone.IndexOf("GetComponentsInChildren<ParticleSystem>(true)", StringComparison.Ordinal);
            int lightAt = clone.IndexOf("GetComponentsInChildren<Light>(true)", StringComparison.Ordinal);
            int meshAt = clone.IndexOf("GetComponentsInChildren<MeshFilter>(true)", StringComparison.Ordinal);
            Assert.True(gateAt >= 0 && psAt > gateAt && lightAt > gateAt,
                "粒子/点光两段必须在 if (includeVfx) 里，否则武器造型也会被动改变");
            Assert.True(meshAt >= 0 && meshAt < gateAt, "网格克隆不受 includeVfx 影响（旧口径逐字节保留）");

            // 两个公开接入器的口径：投射物 true / 武器 false
            string projectileAccessor = ProjectilesBody("public static bool AttachVanillaProjectileVisual(");
            Assert.Contains("includeVfx: true);", projectileAccessor);
            string weaponAccessor = ProjectilesBody("public static bool AttachVanillaWeaponVisual(");
            // 片 4c-4：武器接入器多了朝向校正实参（orientationFixDegX），includeVfx 口径本身不变（仍 false）
            Assert.Contains("includeVfx: false", weaponAccessor);
            Assert.Contains("orientationFixDegX: ForgeShapeCatalog.OrientationFixOf(ForgeShapeCatalog.KindWeapon)", weaponAccessor);

            // CreateSwordVisual 三条克隆路径（钉死 prefab / 手持武器 / 兜底 prefab）全部保持旧口径
            string file = ProjectilesSource();
            Assert.Contains("CloneRenderers(pinned.transform, root.transform, color, includeVfx: false)", file);
            Assert.Contains("CloneRenderers(d.transform, root.transform, color, includeVfx: false)", file);
            Assert.Contains("CloneRenderers(prefab.transform, root.transform, color, includeVfx: false)", file);
            Assert.Equal(3, CountOccurrences(file, "got = CloneRenderers("));   // 只 CreateSwordVisual 的三处
            // G 片（cast-gate 规格 §5-5）新增**第 4 条**克隆路由「背包里的魂绑武器」，走独立小方法
            // （`return CloneRenderers(...)` 形态，故不进上面的 `got = ` 计数），仍复用同一克隆口径与
            // includeVfx:false；上面三条旧路由的调用串与计数逐字未变。
            string bagRoute = ProjectilesBody(
                "private static bool CloneSoulboundBagWeapon(Player p, Transform dst, Color color)");
            Assert.Contains("SkillSystem.FindSoulboundHandItem(p)", bagRoute);
            Assert.Contains("CloneRenderers(prefab.transform, dst, color, includeVfx: false)", bagRoute);
        }

        [Fact]
        public void CloneRenderers_SkipsNodesAlreadyCarriedByOuterVisualNode()
        {
            string body = ProjectilesBody("private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)");
            string candidate = ProjectilesBody("private static bool IsCloneCandidateNode(Transform node, Transform prefabRoot)");

            // 粒子/点光循环都先过「该不该整节点克隆」判据（防同一套视觉挂两份）
            Assert.Contains("IsCloneCandidateNode(ps.transform, src)", body);
            Assert.Contains("IsCloneCandidateNode(light.transform, src)", body);
            // 网格路径同一判据（子网格若已随最外层粒子/点光节点带走，不再单独克隆）
            Assert.Contains("includeVfx && HasVisualAncestorUnder(mf.transform, src)", body);   // 武器链（includeVfx=false）网格克隆逐字节不变

            // prefab 根不整节点克隆：根携带 Projectile/ZNetView，且根下网格已由网格路径单独克隆
            Assert.Contains("if (node == prefabRoot) return false;", candidate);
            Assert.Contains("HasVisualAncestorUnder(node, prefabRoot)", candidate);
        }

        [Fact]
        public void SameGameObject_WithParticleAndLight_IsClonedOnlyOnce()
        {
            string body = ProjectilesBody("private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)");

            // 整节点实例化会带走同节点的兄弟组件：粒子节点同时挂光、或两盏灯同节点时，只克隆一次
            Assert.Contains("var clonedOwners = new HashSet<GameObject>();", body);
            Assert.Equal(2, CountOccurrences(body, "if (!clonedOwners.Add("));
            int psAdd = body.IndexOf("if (!clonedOwners.Add(ps.gameObject)) continue;", StringComparison.Ordinal);
            int lightAdd = body.IndexOf("if (!clonedOwners.Add(light.gameObject)) continue;", StringComparison.Ordinal);
            int psClone = body.IndexOf("CloneParticleSystemNode(ps, src, dst, color)", StringComparison.Ordinal);
            int lightClone = body.IndexOf("CloneLightNode(light, src, dst, color)", StringComparison.Ordinal);
            Assert.True(psAdd >= 0 && psClone > psAdd, "粒子的去重必须在克隆之前");
            Assert.True(lightAdd >= 0 && lightClone > lightAdd, "点光的去重必须在克隆之前");
        }

        [Fact]
        public void VisualAncestorRule_IsSingleSource_ForAllThreePaths()
        {
            string helper = ProjectilesBody("private static bool HasVisualAncestorUnder(Transform node, Transform prefabRoot)");

            Assert.Contains("p.GetComponent<ParticleSystem>() != null", helper);
            Assert.Contains("p.GetComponent<Light>() != null", helper);
            // 判据只此一处：三条路径都调它，不各自再抄一遍祖先遍历
            string file = ProjectilesSource();
            Assert.Equal(1, CountOccurrences(file, "p.GetComponent<ParticleSystem>() != null"));
        }

        // ============================================================================================
        // 2. 造型与伤害分离：剥在激活前，且整份 prefab 绝不实例化
        // ============================================================================================

        [Fact]
        public void NodeClone_InstantiatesInInactiveStaging_StripsBeforeReparent()
        {
            string body = ProjectilesBody("private static GameObject CloneVisualNode(GameObject srcNode, Transform srcRoot, Transform dst, string label, Color color)");

            // ① staging 先 SetActive(false)（Awake/OnEnable 挂起）→ ② 才实例化
            int deactivate = body.IndexOf("SetActive(false)", StringComparison.Ordinal);
            int instantiate = body.IndexOf("UnityEngine.Object.Instantiate(srcNode", StringComparison.Ordinal);
            int prepare = body.IndexOf("PrepareVisualClone(clone, color)", StringComparison.Ordinal);
            int reparent = body.IndexOf("clone.transform.SetParent(dst, false)", StringComparison.Ordinal);
            int cleanup = body.IndexOf("UnityEngine.Object.Destroy(staging)", StringComparison.Ordinal);

            Assert.True(deactivate >= 0, "staging 必须显式非激活");
            Assert.True(instantiate > deactivate, "必须先关激活再实例化，否则 Awake 已经跑过、剥离失去意义");
            Assert.True(prepare > instantiate, "剥离/材质准备必须发生在实例化之后");
            Assert.True(reparent > prepare, "必须在剥离完成之后才挂到 holder（那一刻 activeInHierarchy 变真）");
            Assert.True(cleanup > reparent, "staging 在克隆体脱离后销毁");
            Assert.Contains("finally", body);   // 异常路径也不许泄漏 staging
        }

        [Fact]
        public void PrepareVisualClone_OrderIsStripThenFlickerCheckThenMaterials()
        {
            string body = ProjectilesBody("private static void PrepareVisualClone(GameObject clone, Color color)");

            int strip = body.IndexOf("StripInteractiveComponents(clone)", StringComparison.Ordinal);
            int flicker = body.IndexOf("StripOrphanLightFlickers(clone)", StringComparison.Ordinal);
            int mats = body.IndexOf("InstanceRendererMaterials(clone, color)", StringComparison.Ordinal);

            Assert.True(strip >= 0 && flicker > strip && mats > flicker,
                "三件准备必须按「剥交互组件 → LightFlicker 引用自检 → 材质实例化」顺序执行");
        }

        [Fact]
        public void InteractiveComponentsAreStripped_ByBaseTypeAndByNameSingleSource()
        {
            string strip = ProjectilesBody("private static void StripInteractiveComponents(GameObject go)");
            string names = ProjectilesBody("private static bool IsStrippedTypeName(string typeName)");

            // 物理组件走基类判定（覆盖 Box/Sphere/Mesh/Capsule 全部子类，不按名字列）
            Assert.Contains("c is Collider", strip);
            Assert.Contains("c is Rigidbody", strip);
            Assert.Contains("IsStrippedTypeName(c.GetType().Name)", strip);
            Assert.Contains("UnityEngine.Object.DestroyImmediate(c)", strip);

            // 投射物造型独有的交互组件在本文件列表里，联网/限时/震屏沿用 Core 既有名单（不重抄）
            Assert.Contains("s_strippedOnVisualClone", names);
            Assert.Contains("DragonBreathFxRules.ShouldStripComponent(typeName)", names);
        }

        [Fact]
        public void StripList_ContainsProjectileSideInteraction_ButNotDuplicatedNetworkingNames()
        {
            string file = ProjectilesSource();
            int at = file.IndexOf("private static readonly string[] s_strippedOnVisualClone", StringComparison.Ordinal);
            Assert.True(at > 0, "找不到剥离名单字段");
            string fieldRegion = file.Substring(at, 260);

            foreach (string name in new[] { "\"Projectile\"", "\"Aoe\"", "\"HitArea\"", "\"Destructible\"" })
            {
                Assert.Contains(name, fieldRegion);
            }

            // 联网/限时/震屏不在这里重抄一遍（单源在 DragonBreathFxRules）
            foreach (string name in new[] { "\"ZNetView\"", "\"ZSyncTransform\"", "\"TimedDestruction\"", "\"CamShaker\"" })
            {
                Assert.DoesNotContain(name, fieldRegion);
            }

            // Core 侧名单的行为断言（这一层是能真跑的）：四个联网/限时/震屏类型必须被判为剥离
            foreach (string name in new[] { "ZNetView", "ZSyncTransform", "TimedDestruction", "CamShaker" })
            {
                Assert.True(DragonBreathFxRules.ShouldStripComponent(name), name + " 必须沿用既有剥离名单");
            }
            // 投射物侧独有的名字不混进 Core 名单（两张语义不同的名单不合并）
            foreach (string name in new[] { "Projectile", "Aoe", "HitArea", "Destructible" })
            {
                Assert.False(DragonBreathFxRules.ShouldStripComponent(name), name + " 不该进吐息名单");
            }
        }

        [Fact]
        public void VanillaVisual_NeverAddsInteractiveComponents_AndNeverInstantiatesWholePrefab()
        {
            string file = ProjectilesSource();
            string attach = ProjectilesBody("private static bool AttachWhitelistedVisual(Transform parent, string prefabName, Color color, string missingMessage, bool includeVfx, float? orientationFixDegX = null)");

            // 整份 prefab 实例化 = 把 ZNetView/Projectile 一起带进来（僵尸 ZDO + 自派伤害），本文件绝不许出现
            Assert.DoesNotContain("Instantiate(prefab", file);
            // 挂载实现只做「取 prefab → 挂 holder → 克隆视觉元件」
            Assert.Contains("CloneRenderers(prefab.transform, holder.transform, color, includeVfx)", attach);
            Assert.DoesNotContain("Instantiate(", attach);

            // 绝不凭空造交互组件（造型只借，不建）
            foreach (string banned in new[]
            {
                "AddComponent<Projectile>", "AddComponent<ZNetView>", "AddComponent<ZSyncTransform>",
                "AddComponent<Collider>", "AddComponent<Rigidbody>", "AddComponent<Aoe>", "AddComponent<HitArea>"
            })
            {
                Assert.DoesNotContain(banned, file);
            }
        }

        // ============================================================================================
        // 3. 材质口径：独立实例单源 + 与网格克隆同一套 _Color/_EmissionColor 处理
        // ============================================================================================

        [Fact]
        public void TintedMaterial_IsAlwaysNewInstance_WithSharedColorAndEmissionRecipe()
        {
            string body = ProjectilesBody("private static Material CloneTintedMaterial(Material baseMat, Color color)");

            // 独立实例（两条来源：源材质 / ProcAssets 兜底），绝不写进共享材质
            Assert.Contains("new Material(baseMat)", body);
            Assert.Contains("ProcAssets.GetMaterial(color)", body);   // G4：GetMaterial 每次 new，直接用即可（不再包一层孤儿）
            Assert.DoesNotContain("sharedMaterial", body);

            // 上色口径：先 HasProperty 再写；_Color 保留 30% 原色 + 70% 元素色；_EmissionColor = 元素色 ×0.35
            int colorCheck = body.IndexOf("mat.HasProperty(\"_Color\")", StringComparison.Ordinal);
            int colorSet = body.IndexOf("mat.SetColor(\"_Color\"", StringComparison.Ordinal);
            int emCheck = body.IndexOf("mat.HasProperty(\"_EmissionColor\")", StringComparison.Ordinal);
            int emSet = body.IndexOf("mat.SetColor(\"_EmissionColor\"", StringComparison.Ordinal);
            Assert.True(colorCheck >= 0 && colorSet > colorCheck, "必须先 HasProperty(_Color) 再 SetColor(_Color)");
            Assert.True(emCheck >= 0 && emSet > emCheck, "必须先 HasProperty(_EmissionColor) 再 SetColor(_EmissionColor)");
            Assert.Contains("color.r * 0.7f + c.r * 0.3f", body);
            Assert.Contains("color * 0.35f", body);
            Assert.Contains("mat.EnableKeyword(\"_EMISSION\")", body);
        }

        [Fact]
        public void MaterialInstancing_IsSingleSource_GridPathDelegatesToHelper()
        {
            string clone = ProjectilesBody("private static bool CloneRenderers(Transform src, Transform dst, Color color, bool includeVfx)");
            string instance = ProjectilesBody("private static void InstanceRendererMaterials(GameObject go, Color color)");

            // 网格路径不再自己 new Material（同语义两处各写 = 断链根因）
            Assert.DoesNotContain("new Material(", clone);
            Assert.Contains("CloneTintedMaterial(sourceRenderer.sharedMaterials[m], color)", clone);

            // 节点克隆路径：每个渲染器都换实例 + 粒子拖尾材质单独处理
            Assert.Contains("GetComponentsInChildren<Renderer>(true)", instance);
            Assert.Contains("copies[m] = CloneTintedMaterial(mats[m], color)", instance);
            // G5：本版本 ParticleSystemRenderer 没有 trailSharedMaterial（只有会就地实例化的 trailMaterial），
            // 而我们从不写 trail 材质 ⇒ 代码里干脆不提它（既无孤儿副本也无共享污染）
            Assert.DoesNotContain("trailMaterial", instance);
            Assert.DoesNotContain("ParticleSystemRenderer", instance);
        }

        [Fact]
        public void DestroyClonedMaterials_SweepsAllRenderers_AndLeavesTrailMaterialsAlone()
        {
            string body = ProjectilesBody("public static void DestroyClonedMaterials(GameObject root)");

            // 回收口覆盖粒子（片 2.5 前只扫 MeshRenderer ⇒ 每发粒子材质都泄漏）
            Assert.Contains("GetComponentsInChildren<Renderer>(true)", body);
            Assert.DoesNotContain("GetComponentsInChildren<MeshRenderer>", body);
            Assert.DoesNotContain("trailMaterial", body);   // G5：回收口不读 trailMaterial（读即实例化副本）
            // 仍然只 Destroy 实例材质（回收口径：先解引用再销毁）
            Assert.Contains("UnityEngine.Object.Destroy(mats[m])", body);
        }

        [Fact]
        public void MaterialCleanupInvariant_EveryClonedRendererIsInstancedFirst()
        {
            // DestroyClonedMaterials 敢盲扫全类型 Renderer 的前提：进 holder 的渲染器材质都已实例化。
            // 两条克隆路径都必须经过 CloneTintedMaterial（网格）或 InstanceRendererMaterials（整节点）。
            string file = ProjectilesSource();
            Assert.Equal(1, CountOccurrences(file, "private static Material CloneTintedMaterial("));
            Assert.Equal(1, CountOccurrences(file, "private static void InstanceRendererMaterials("));

            string holderBody = ProjectilesBody("private static bool AttachWhitelistedVisual(Transform parent, string prefabName, Color color, string missingMessage, bool includeVfx, float? orientationFixDegX = null)");
            Assert.Contains("SkillProjectileExtras.VanillaVisualHolderName", holderBody);   // 回收点找的就是这个节点名
        }

        // ============================================================================================
        // 4. 粒子 / 点光的保真边界
        // ============================================================================================

        [Fact]
        public void ParticleClone_KeepsModulesViaNodeInstantiate_AndPlaysExplicitly()
        {
            string body = ProjectilesBody("private static bool CloneParticleSystemNode(ParticleSystem ps, Transform srcRoot, Transform dst, Color color)");

            // 走整节点克隆（模块/曲线/贴图由 Unity 自己复制，本类不手抄任何模块字段）
            Assert.Contains("CloneVisualNode(ps.gameObject, srcRoot, dst, \"particles\", color)", body);
            Assert.DoesNotContain("main.startSpeed", body);
            Assert.DoesNotContain("emission.rateOverTime", body);
            // playOnAwake 不为 true 的 prefab：激活后显式起播（含子发射器）
            Assert.Contains("!sys.isPlaying", body);
            Assert.Contains("sys.Play(true)", body);
        }

        [Fact]
        public void LightClone_KeepsOriginalLightParameters_NoTuningAtAll()
        {
            string raw = ProjectilesBody("private static bool CloneLightNode(Light light, Transform srcRoot, Transform dst, Color color)");
            string code = ProjectilesBodyCode("private static bool CloneLightNode(Light light, Transform srcRoot, Transform dst, Color color)");

            Assert.Contains("CloneVisualNode(light.gameObject, srcRoot, dst, \"light\", color)", raw);
            // 光参数一个字都不改（cullingMask / intensity / color / range / shadow 全随实例继承）；
            // 负向锁跑「剔注释」版本，免得解释性中文注释把断言弄假红
            foreach (string banned in new[] { ".cullingMask", ".intensity", ".range", ".color", ".shadows", ".shadowStrength" })
            {
                Assert.DoesNotContain(banned, code);
            }
            Assert.Contains("GetComponentsInChildren<Light>(true)", code);
        }

        [Fact]
        public void LightFlicker_SelfBindingIsExplained_AndOrphanOnesAreStrippedPreActivation()
        {
            string flicker = ProjectilesBody("private static void StripOrphanLightFlickers(GameObject go)");
            string file = ProjectilesSource();

            // 引用自洽判据：同节点有 Light 就保留（Awake 里 m_light = GetComponent<Light>() 自绑）
            Assert.Contains("f.GetComponent<Light>() != null", flicker);
            Assert.Contains("continue", flicker);
            // 无光可绑 ⇒ 激活前剥掉（否则 Awake 里 m_light.intensity 直接 NRE）
            Assert.Contains("UnityEngine.Object.DestroyImmediate(f)", flicker);

            // 依据写进代码，别让后人以为是拍脑袋：实证字段面是 private 非序列化 + Awake 自绑定
            Assert.Contains("GetComponent<Light>()", file);
            Assert.Contains("非序列化字段", file);
            Assert.Contains("assembly_valheim.dll", file);
        }

        // ============================================================================================
        // 5. 红线：本片输入面零 diff（零 CSV 行 / 零 cfg / 零 RPC / 白名单不变）
        // ============================================================================================

        [Fact]
        public void NoCsvRowUsesPrefabKey_SoBlastRadiusIsS04VolleyOnly()
        {
            // 505 行 active 表 + 其余三表：全无 `prefab=` ⇒ 本次扩接入器只影响机制档覆写（真身 S04 冰晶弹幕）
            foreach (string table in new[] { "active_skill_defs.csv", "passive_skill_defs.csv", "wuhun.csv", "skill_presentation.csv" })
            {
                string text = ReadSource("data", table);
                Assert.DoesNotContain("prefab=", text);
            }
        }

        [Fact]
        public void ProjectileWhitelist_Unchanged_AndDragonIceIsWhitelisted()
        {
            Assert.Equal(44, SkillVanillaProjectileCatalog.Count);
            Assert.True(SkillVanillaProjectileCatalog.IsWhitelisted("dragon_ice_projectile"));
            // 片 1 的机制档造型取值一字未动（S04_volley 断言的第二道反锁）
            Assert.Equal("dragon_ice_projectile", BossMechanicRules.ResolveVolleyFanProjectilePrefab("dragon_ice_projectile"));
            Assert.Equal("", BossMechanicRules.ResolveVolleyFanProjectilePrefab("不存在的造型"));
        }

        [Fact]
        public void AccessorFile_AddsNoCfgRpcOrZdoSurface()
        {
            string file = ProjectilesSource();

            // 红线：零 cfg 键、零新 RPC、零 ZDO 触碰（本片只动视觉克隆；命中伤害仍走 DdPrimitiveProjectile）
            Assert.DoesNotContain("Config.Bind", file);
            Assert.DoesNotContain("ConfigEntry", file);
            Assert.DoesNotContain("RPC_", file);
            Assert.DoesNotContain("GetZDO", file);
            Assert.DoesNotContain("m_nview", file);
        }


        // ============================================================================================
        // 6. 三审修正锁（片 2.5 修缺单）：日志诚实度与去重槽纪律
        // ============================================================================================

        [Fact]
        public void VisualSourceLog_IsSkippedForProcedural_AndNeverBurnsTheDedupeSlot()
        {
            // S4：① 程序化回退是常态路径 → 不刷日志；② 先判 Log == null 再占去重槽（旧实现先 Add，
            //     日志通道不可用那次把槽白吃了，之后同一组合再也喊不出来）。
            string body = ReadSourceBody("SkillPrimitiveComponents.cs", "private static void LogVisualSourceOnce(string source, string prefab)");

            int procedural = body.IndexOf("if (source == VisualSourceProcedural) return;", StringComparison.Ordinal);
            int logNull = body.IndexOf("if (DouluoPlugin.Log == null) return;", StringComparison.Ordinal);
            int add = body.IndexOf("s_loggedVisualSource.Add(key)", StringComparison.Ordinal);

            Assert.True(procedural >= 0, "procedural 必须提前 return（否则每发弹道刷一条 Info）");
            Assert.True(logNull >= 0, "日志通道判空必须存在");
            Assert.True(add > logNull, "必须先判 Log == null 再占去重槽（否则槽被吞）");
            Assert.True(procedural < add, "procedural 短路必须早于去重槽写入");
        }

        [Fact]
        public void VisualCloneWarnings_AreHonestAndDedupedByLabel()
        {
            string helper = ProjectilesBody("private static void WarnVisualCloneOnce(string label, string message)");
            string light = ProjectilesBody("private static bool CloneLightNode(Light light, Transform srcRoot, Transform dst, Color color)");
            string node = ProjectilesBody("private static GameObject CloneVisualNode(GameObject srcNode, Transform srcRoot, Transform dst, string label, Color color)");

            // S7 单源去重：先判 Log 再占槽；key = label（particles / light 各喊一次，不刷屏）
            Assert.Contains("if (DouluoPlugin.Log == null) return;", helper);
            Assert.Contains("s_warnedVisualClone.Add(label", helper);
            Assert.True(helper.IndexOf("DouluoPlugin.Log == null", StringComparison.Ordinal)
                        < helper.IndexOf("s_warnedVisualClone.Add(", StringComparison.Ordinal),
                "去重槽必须在日志可用之后才写");

            // ① 点光节点克隆后不含 Light ⇒ 丢弃且报名字（不再静默退化成「这一发没点光」）
            Assert.Contains("WarnVisualCloneOnce(\"light\"", light);
            Assert.Contains("srcRoot.name", light);
            // ② 实例化返回 null ⇒ 报元件名
            Assert.Contains("WarnVisualCloneOnce(label", node);
        }

        [Fact]
        public void TintedMaterialFallback_IsARealInstanceNotWrappedInAnOrphan()
        {
            // G4：ProcAssets.GetMaterial 每次都是 new Material（实证 src/ProcAssets.cs:95-121），
            // 直接用它即可；再包一层 new Material(fallback) 只会多一份没人 Destroy 的孤儿。
            string body = ProjectilesBody("private static Material CloneTintedMaterial(Material baseMat, Color color)");
            Assert.Contains("baseMat != null ? new Material(baseMat) : ProcAssets.GetMaterial(color)", body);
            Assert.DoesNotContain("new Material(fallback)", body);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string ProjectilesSource()
        {
            return ReadSource("src", "SkillProjectiles.cs");
        }

        private static string ProjectilesBody(string signature)
        {
            return SourceLockKit.ExtractMethodBody(ProjectilesSource(), signature);
        }

        private static string ReadSourceBody(string fileName, string signature)
        {
            return SourceLockKit.ExtractMethodBody(ReadSource("src", fileName), signature);
        }

        /// <summary>同上去掉注释与字符串内容（用于「body 里不许出现某词」这类易被注释干扰的锁）。</summary>
        private static string ProjectilesBodyCode(string signature)
        {
            return SourceLockKit.ExtractMethodBodyCode(ProjectilesSource(), signature);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
