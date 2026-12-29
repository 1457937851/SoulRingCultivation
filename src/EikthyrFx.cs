using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // m14 S01 赤血灵鹿（Eikthyr）演出对齐波 片 2：原版冲击波 / 践踏波纹的宿主生成链
    // --------------------------------------------------------------------------------------------
    // 范式 C（演出对齐，模板 = m10 `DdDragonBreathFx`）：原版 fx prefab 从 `ZNetScene.GetPrefab`
    // 现取 → **非激活 staging** 里实例化 → `DestroyImmediate` 剥掉联网/限时/震屏组件 → 定位定向 →
    // 脱离 staging（激活，此刻粒子与 ZSFX 起播）→ 统一安全销毁收尾。
    //
    // 三条纪律：
    //  ① **只实例化、不改原版资产**（红线）：prefab 只在实例上工作，`ZNetScene.GetPrefab` 拿到的资产一个字段都不写。
    //  ② **剥离必须早于激活**：激活那一刻 `Awake` 就跑 —— ZNetView 会建 ZDO（红线：零新 ZDO）、
    //     TimedDestruction 会开始倒计时（与我们的存活秒数打架）、CamShaker 会震屏。
    //     名单不在这里抄：直接沿用 Core 单源 `DragonBreathFxRules.ShouldStripComponent`
    //     （= ZNetView / ZSyncTransform / TimedDestruction / CamShaker；m10 三审 S6 已把语义从「玩家侧」
    //     泛化到「克隆侧」，吐息 staging、投射物造型整节点克隆、本波 fx staging 三处共用一份）。
    //  ③ **保留原版手感元件**：ParticleSystem / Light / LightFlicker / ZSFX 一律不动 ——
    //     原版两个 fx 的点光是冰蓝 (0.227,0.783,1)（与雷电主题一致，**别想当然调火橙**：
    //     m11 光束点火橙是那波的裁决，不适用这里），ZSFX 是原版自己的 `sfx_shockwave` 等音效。
    //
    // 材质口径（洋红防线的诚实交代）：本路径**不** `new Material(...)`。理由是「整份 prefab 实例化」
    // 会连它自己的材质引用一起带过来（材质随 bundle 加载，不经我们的手，也没有染色写入 ⇒ 无洋红、
    // 也无「删了共享资产」的风险）；`new Material` 只在**克隆造型 + 染色**路径才是必须的
    // （`SkillProjectiles.CloneTintedMaterial`，那里会写 `_Color`/`_EmissionColor`）。洋红防线只做诊断：
    // 渲染器缺材质、或材质在但 shader 为 null / `isSupported == false`（gate G2：Unity 6 剥离内置 Standard 后
    // 「材质有、shader 不受支持」正是洋红的常见形态）→ 按 prefab 名去重报一次诚实告警，让端内能一眼定位，
    // 而不是静默画成洋红。
    // ============================================================================================

    /// <summary>
    /// 把**原版** Eikthyr 的冲撞冲击波 / 践踏波纹生成到指定世界坐标（纯本地演出，零 ZDO、零 RPC）。
    ///
    /// 门控**不在这里**：调用点必须已过 <see cref="EikthyrFxRules.ResolveFxKind"/>；本类只负责
    /// 「名字 → 实例化 → 剥离 → 定位 → 激活 → 定时回收」。
    /// </summary>
    internal static class DdEikthyrFx
    {
        // 缺失 prefab 告警去重（照 `src/SkillProjectiles.cs` 里 `s_missingVanillaPrefab` 的口径）：同名字只喊一次
        private static readonly HashSet<string> s_missingPrefab = new HashSet<string>(StringComparer.Ordinal);

        // 缺材质告警去重（key = prefab 名）：同一个 prefab 只喊一次，避免逐次施放刷屏
        private static readonly HashSet<string> s_warnedMissingMaterial = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 演出链入口（供 `SoulSkillFx.SpawnPresentationVfx` 调用）：把「该不该演」整个交给本类 +
        /// Core 判据，调用点只传施法者 soulId / 技能行 id / 落点 / 朝向。
        ///
        /// <b>为什么真身标记在这里读、而不在 `SoulSkillFx` 里读</b>（重要，别挪回去）：
        /// `tests/SkillTrueBodyVariantWiringTests.LayerTwo_Code_ReadsNoTrueBodyInput` 是既有**双口径铁律**
        /// 结构锁——G41 层 2（真身态变体）代码只许用「真身态口径」（`SkillTrueBodyState.IsActive` /
        /// `soul.TrueBodyUntil`），`TrueBodyInput`（第 0 层输入接管的「真身窗口 ∧ 有怪物技映射」口径）
        /// **不得出现在 `src/SoulSkillFx.cs`**。本波要的不是那个口径，而是第 0 层自己的
        /// 「真身怪物技 CSV 施放中」标记（`TrueBodyInput.IsMonsterSkillCastActive`，来源级），
        /// 它属于第 0 层，所以由本演出 runtime 读、不污染演出层的口径面。
        /// 锁：`EikthyrFxRulesTests` 同时钉「SoulSkillFx 零 `TrueBodyInput`」与「本方法确实读该标记」。
        /// </summary>
        public static void PlayForSkill(string casterSoulId, string skillId, Vector3 position, Vector3 forward)
        {
            EikthyrFxKind kind = EikthyrFxRules.ResolveFxKind(
                casterSoulId, skillId, TrueBodyInput.IsMonsterSkillCastActive);
            if (kind == EikthyrFxKind.None) return;
            Play(kind, position, forward);
        }

        /// <summary>
        /// 生成一场原版演出。调用点已过门控；<paramref name="kind"/> 为
        /// <see cref="EikthyrFxKind.None"/> 时本方法立刻返回（绝不拿空名去 GetPrefab、
        /// 也绝不按 0 秒存活排程）。
        /// </summary>
        /// <param name="position">
        /// 演出原点：冲撞 = 施法者脚下（`ctx.Origin`，`enemy_cone` 的 impactPos 就是它）；
        /// 践踏 = 技能落点（`enemy_circle_point` 的选择球心 / `impactPos`）——与原版「跺在自己脚下」
        /// 的差别是 mod 这一招本来就是**指定区域**（`S01_A09` 雷域，range 12），落在区域内才有可读性。
        /// </param>
        /// <param name="forward">水平朝向（内部再拍平一次，退化时回落 +Z）。</param>
        public static void Play(EikthyrFxKind kind, Vector3 position, Vector3 forward)
        {
            if (kind == EikthyrFxKind.None) return;
            try
            {
                string prefabName = EikthyrFxRules.PrefabFor(kind);
                if (string.IsNullOrEmpty(prefabName)) return;
                // 朝向拍平单源（m10 三审 S5 收敛的 DdHorizontalAim）：粒子/冲击波平面按水平朝向铺开
                Vector3 fwd = DdHorizontalAim.Flatten(forward, Vector3.forward);
                SpawnStaged(prefabName, position, fwd, EikthyrFxRules.OriginalTimedDestructionSeconds);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[EikthyrFx] 原版演出生成失败: " + e.Message);
                }
            }
        }

        /// <summary>
        /// 「非激活 staging 实例化 → 剥离 → 定位 → 激活」四步走；一个 prefab 一份实例，
        /// 存活到 <paramref name="lifetimeSeconds"/> 后由统一安全销毁收尾。
        /// </summary>
        private static void SpawnStaged(string prefabName, Vector3 pos, Vector3 forward, float lifetimeSeconds)
        {
            if (string.IsNullOrEmpty(prefabName)) return;
            try
            {
                var scene = ZNetScene.instance;
                if (scene == null) return;
                // 取不到就诚实报一次名字（不静默吞）：本波演出跳过，其余观感零变化
                GameObject prefab = scene.GetPrefab(prefabName);
                if (prefab == null)
                {
                    // 先判 Log 再占去重槽（照 `SkillPrimitiveComponents.LogVisualSourceOnce` 的三审 S4 口径）：
                    // 原写法先 Add 再判 Log，日志通道不可用那次就把槽白吃了，之后同一名字再也喊不出来。
                    if (DouluoPlugin.Log != null && s_missingPrefab.Add(prefabName))
                    {
                        DouluoPlugin.Log.LogWarning("[EikthyrFx] 本版本取不到 prefab: " + prefabName + "（本波演出跳过）");
                    }
                    return;
                }

                // ① 非激活 staging：挂起 Awake/OnEnable，剥离才有意义（激活前组件必须物理不存在）
                GameObject staging = new GameObject("dd_eikthyrfx_staging");
                staging.SetActive(false);
                try
                {
                    var go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                    if (go == null) return;
                    go.name = "dd_eikthyrfx_" + prefabName;

                    // ② 剥离联网/限时/震屏组件（名单单源 DragonBreathFxRules；staging 非激活 ⇒ DestroyImmediate 安全）
                    StripCloneComponents(go);
                    // 洋红防线（只报告不改造，口径见类头）
                    WarnMissingMaterialsOnce(go, prefabName);

                    // ②.5 残留联网组件体检（**必须早于 ④ 激活**）：漏剥的 ZNetView 一旦被激活就立刻建 ZDO
                    // （红线：零新 ZDO），事后只能清理、不能预防。staging 非激活态下
                    // GetComponentsInChildren<ZNetView>(true) 照样扫得到全层级组件（includeInactive:true），
                    // 所以这一条体检放在这里就能在「建 ZDO 之前」判死，④ 只负责按体检结果选销毁入口。
                    bool residualZNet = go.GetComponentsInChildren<ZNetView>(true).Length > 0;
                    if (residualZNet && DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[EikthyrFx] prefab '" + prefabName
                            + "' 剥离后仍有 ZNetView（名单漂移？）——激活会建 ZDO，已改用递归销毁兜底");
                    }

                    // ③ 定位到演出原点 + 朝向 = 施法者水平朝向（粒子是 World 空间，激活那一刻的坐标即发射原点）
                    go.transform.position = pos;
                    go.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);

                    // ④ 脱离 staging 的那一刻 activeInHierarchy 变真 ⇒ Awake / ZSFX 起播 / 粒子 playOnAwake 同时生效
                    go.transform.SetParent(null, true);
                    if (residualZNet)
                    {
                        // 防御分支（正常走不到）：递归入口会逐个 ZDO 走原版销毁链，
                        // 绝不 Object.Destroy 留下僵尸 ZDO（m8 教训）。
                        ZNetDestroyUtil.ScheduleDestroyTree(go, lifetimeSeconds);
                    }
                    else
                    {
                        // 存活秒数到期走统一安全销毁（无 ZNetView 时即普通 Destroy；有 ZDO 也不会留僵尸）
                        ZNetDestroyUtil.ScheduleDestroy(go, lifetimeSeconds);
                    }
                }
                finally
                {
                    // 绝不泄漏 staging（子物件已在 ④ 脱离，销毁父节点不会连带带走演出实例）
                    if (staging != null) UnityEngine.Object.Destroy(staging);
                }
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[EikthyrFx] prefab '" + prefabName + "' 生成失败: " + e.Message);
                }
            }
        }

        // 剥离名单消费点：只按类型名（单源在 DragonBreathFxRules）逐个子物件同步销毁。
        private static void StripCloneComponents(GameObject go)
        {
            if (go == null) return;
            var comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (!DragonBreathFxRules.ShouldStripComponent(c.GetType().Name)) continue;
                c.enabled = false;
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>
        /// 洋红防线：子树里若有渲染器拿不到材质、或材质在但 shader 缺失/不受支持（Unity 两种情况都会画成
        /// 缺失 shader 的粉色材质），按 prefab 名去重报一次。**不改材质**（口径见类头）——这里只负责让
        /// 「洋红」这件事在日志里可定位。
        /// </summary>
        private static void WarnMissingMaterialsOnce(GameObject go, string prefabName)
        {
            if (go == null) return;
            // 先判 Log 再占去重槽（否则日志通道不可用那次白吃槽，之后同一 prefab 再也喊不出来）
            if (DouluoPlugin.Log == null) return;
            if (s_warnedMissingMaterial.Contains(prefabName)) return;

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                string problem = MaterialProblemOf(r);
                if (problem == null) continue;
                s_warnedMissingMaterial.Add(prefabName);
                DouluoPlugin.Log.LogWarning("[EikthyrFx] prefab '" + prefabName + "' 的渲染器 '" + r.name
                    + "' " + problem + "（Unity 会画成洋红）——端内若见洋红先查此处");
                return;
            }
        }

        /// <summary>
        /// 洋红判据单源（两档都返回非 null 的说明文字，正常 ⇒ null）：
        /// ① 根本没有材质（<see cref="Renderer.sharedMaterial"/> 为 null）；
        /// ② 材质在但 <c>shader</c> 为 null 或 <c>shader.isSupported == false</c>——这一档是 gate G2 补的：
        ///    材质对象存在并不等于能画，Unity 6 剥离内置 Standard 后「材质有、shader 不受支持」正是洋红的常见形态。
        /// </summary>
        private static string MaterialProblemOf(Renderer r)
        {
            Material mat = r.sharedMaterial;
            if (mat == null) return "缺材质";
            Shader shader = mat.shader;
            if (shader == null) return "材质缺 shader";
            if (!shader.isSupported) return "材质的 shader 不受支持（" + shader.name + "）";
            return null;
        }
    }
}
