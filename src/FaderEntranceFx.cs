using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// 原版「龙王陨石降临」演出接线（M8 S07 波片 5 建立；片 6.2 收口为**只有一个接点**）。一句话讲清：
    /// <list type="bullet">
    /// <item><b>陨石天降</b>（真身槽 3，片 6 起传送先行）= 火球从落点正上方砸 <b>7 秒</b>，与玩家垂直俯冲同帧抵达落点（「人即陨石」）；
    ///   全队可见（单根 ZNetView + `dd_meteor_land` 落地时刻同步，见 <see cref="MeteorFireballSync"/>）。</item>
    /// <item><b>真身开启</b>：片 5 曾接过「预兆 + 2 秒火球」，**片 6.2 按尘 2026-12-03 拍板整段取消**（与真身槽 3 抢戏）——
    ///   本类的 <c>PlayPrespawn</c> 与名单闸已删除，源码锁反锁防回潮。</item>
    /// </list>
    ///
    /// <para>
    /// <b>为什么不用 <c>SkillSystem.SpawnVfx</c></b>（最容易踩的坑）：它对每个 spawn 都挂
    /// <c>ZNetDestroyUtil.ScheduleDestroy(go, 3f)</c>（`src/SkillSystem.cs:1659`），3 秒后一律销毁。
    /// 而这几个 prefab 的真实寿命是 7~30 秒（火球落地后爆炸粒子还要再飞几秒），3 秒销毁 = 火球飞一半凭空消失。
    /// 它们的「该活多久」由 prefab 自带 <c>TimedDestruction.m_timeout</c> 决定 —— 本文件在**激活前**读走这个值
    /// 并把组件摘掉（见 <see cref="SpawnStaged"/>），改由自己按时接管，保证销毁时机可预测。
    /// </para>
    ///
    /// <para>
    /// <b>为什么强类型改字段（不用反射）</b>：<c>MeteorSmash.m_timeToLand</c> 与 <c>CamShaker.m_delay</c> 都是
    /// assembly_valheim 的 **public 字段**（反编译核对：MeteorSmash.cs 的 <c>public float m_timeToLand = 10f;</c>、
    /// CamShaker.cs 的 <c>public float m_delay;</c>），csproj 已引该程序集 ⇒ 直接赋值，零反射、零字符串字段名。
    /// </para>
    ///
    /// <para>
    /// <b>为什么必须在「非激活层级」里改字段</b>：<c>MeteorSmash.Start()</c> 一上来就拿 <c>m_timeToLand</c> 建起点与曲线，
    /// <c>CamShaker.Start()</c> 把 <c>m_delay</c> 变成 <c>Invoke("Trigger", m_delay)</c> —— 两者都在 GameObject **激活那一刻**执行。
    /// 所以先 Instantiate 到一个 <c>SetActive(false)</c> 的暂存父节点（`src/BeastMorph.cs:859-870` 的真实先例：
    /// 「创建非激活暂存父节点 ⇒ 挂起 Awake ⇒ 同帧安全唤醒」），改完字段再脱离父节点激活。
    /// 直接 Instantiate 到场景里再改字段是**错的**：Start 已经跑过，改字段对本次演出完全无效。
    /// </para>
    ///
    /// <para>
    /// <b>禁播 <c>Fader_MeteorSmash_AOE</c></b>：那是原版献祭的**伤害**逻辑 prefab（<c>OfferingBowl</c> doneEffects 第一项，
    /// 与 Instantiate(Fader) 同帧），不是特效。播它 = 白送一发原版伤害，我们的落地伤害归各自的结算链（陨石天降走
    /// <c>SkillDashSweep.ApplyDashPayloads</c>）。本类里不出现这个名字（源码锁在案）。
    /// </para>
    ///
    /// <para>
    /// <b>联机口径（片 6.1 终态：落点附近全队可见 + 落地时刻同步）</b>：尘 2026-12-03 拍板「火球也全队可见，接受换包边界」。
    /// 实现 = **只保留根一个 ZNetView**（本地 Instantiate 建 ZDO → 原版同步链按同步距离把火球复制给队友，零新增 RPC）；
    /// 层级里嵌套的 <c>sfx_fader_spawn_meteor_arrival</c> 在本地激活前摘掉网络面、在远端克隆里拦住 ZDO 创建（零子 ZDO）；
    /// 落地时刻走新增 ZDO 键 <see cref="FaderEntranceFxRules.MeteorLandZdoKey"/> 同步，两端手动引爆（见 <see cref="MeteorFireballSync"/>）。
    /// 销毁纪律仍然成立：<b>销毁一律走 <see cref="ZNetDestroyUtil.ScheduleDestroyTree"/> / <c>SafeDestroyZNetTree</c></b>
    /// （递归清理接口保留作防回潮）；<b>禁</b>裸 <c>ZNetScene.instance.Destroy(根)</c>、<b>禁</b>裸 <c>UnityEngine.Object.Destroy</c>。
    /// 玩家自己身上的燃烧岩块皮肤仍是纯本地（队友看到的是玩家本体从天而降 —— 位置天然同步）。
    /// </para>
    /// </summary>
    public static class FaderEntranceFx
    {
        /// <summary>已告警过的缺失 prefab（只吵一次：原版资源改名/移除时别刷屏）。</summary>
        private static readonly HashSet<string> s_warnedMissing = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>陨石石体取不到时只告警一次（同上：资源漂移不该每发施放都刷一行）。</summary>
        private static bool s_warnedRockModel;

        // ============================================================================================
        // ① 火球（陨石天降 7s；真身开启那个接点已在片 6.2 取消）
        // ============================================================================================

        /// <summary>
        /// 在 <paramref name="pos"/> 正上方「从天而降」一颗原版火球，<paramref name="landSeconds"/> 秒后砸到 <paramref name="pos"/>。
        /// 落地时：<c>MeteorSmash</c> 自己点亮 Explosion 子物体（火焰/烟/冲击波/闪光），挂在同一个 prefab 根上的
        /// <c>CamShaker</c> 也在同一刻触屏震 —— 这就是「火球落地」的完整观感，不需要我们再补爆炸粒子。
        /// 音效另算：Explosion 子物体**不含**冲击音，所以两个接点各自定时补一声（真身开启=延时 2.0s；陨石天降=下坠起点用
        /// 同一个俯冲时长延时，与火球落地同帧）。
        /// 生命周期：prefab 自带 <c>TimedDestruction(30s)</c> 的时长在激活前被读走并摘除，改由本文件按同一时长接管（见 <see cref="SpawnStaged"/>）。
        /// </summary>
        public static void PlayMeteorSmash(Vector3 pos, float landSeconds)
        {
            try
            {
                // 防御：≤0 / NaN 会让 MeteorSmash.Update 的 m_timer / m_timeToLand 变成 ±Inf/NaN（火球永远不落地或瞬移消失）。
                // 两个调用点都只传 Core 常量，这里只是最后一道闸。
                float land = landSeconds > 0f ? landSeconds : FaderEntranceFxRules.MeteorDescentLandSeconds;

                // 片 6.1：落地时刻写进根 ZDO（全仓唯一写入点）——远端据此同刻引爆 + 同款屏震钳位。
                // 时钟不可用时 landTicks=0（不写键）：本地仍按 Core 常量落地，远端退化成资产时长（旧行为，不崩）。
                long landTicks = FaderEntranceFxRules.ResolveLandDeadlineTicks(MeteorFireballSync.ServerNowTicks(), land);

                GameObject go = SpawnStaged(FaderEntranceFxRules.MeteorSmashPrefab, pos, staged =>
                {
                    // 片 6.1 / S-1：激活前把网络面削成「单根」——摘掉嵌套 ZNetView（僵尸源）与 TimedDestruction，
                    // 并把原版 17.014s 接近音重定时到 0（S-2 残余：按 25s 飞行配时的音效在 7s 演出里是「炸完 10 秒才呼啸」）。
                    MeteorFireballSync.StripNestedNetworkFace(staged);

                    // 以下两个字段必须在激活前写：MeteorSmash.Start 把 m_timeToLand 固化进曲线，
                    // CamShaker.Start 把 m_delay 变成 Invoke 延迟；激活后再写对本次演出完全无效。
                    var smash = staged.GetComponent<MeteorSmash>();
                    if (smash != null) smash.m_timeToLand = land;
                    var shaker = staged.GetComponent<CamShaker>();
                    if (shaker != null)
                    {
                        shaker.m_delay = land;   // 屏震与落地同帧（原版 25.014 → 我们的落地时刻）
                        // A-4（片 5.1）：原版 strength=2.0 在「取最大 + 立方律」下会把峰值摆幅抬到旧值的约 3.3 倍，钳回 1.0。
                        shaker.m_strength = Mathf.Min(shaker.m_strength, FaderEntranceFxRules.MeteorShakeStrengthCap);
                    }
                }, 0f);

                // 激活后立刻写（ZDO 由根 ZNetView.Awake 建好；写在这一帧 ⇒ 首包就带着键，远端 Start 读得到）
                MeteorFireballSync.PublishLandDeadline(go, landTicks);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[FaderFx] meteor smash failed: " + e.Message);
            }
        }

        // ============================================================================================
        // ③ 落地冲击音（两个接点都走「延时播」：落点 = 火球落地那一帧）
        // ============================================================================================

        /// <summary>落地冲击音（当帧播的原子操作）：<c>sfx_fader_spawn_meteor_impact</c> 自带 <c>TimedDestruction(9s)</c> 的时长被读走接管。
        /// 陨石天降通过 <see cref="PlayImpactSfxDelayed"/> 延到火球落地那一帧才调它（7s）；
        /// 直接当帧调它只适用于「火球就在此刻落地」的场景。</summary>
        public static void PlayImpactSfx(Vector3 pos)
        {
            SpawnLongLived(FaderEntranceFxRules.ImpactSfxPrefab, pos);
        }

        /// <summary>
        /// 延时播落地冲击音：火球要飞 <see cref="FaderEntranceFxRules.MeteorDescentLandSeconds"/> 秒才落地，
        /// 施放帧就播 = 「声到，火球还在天上」的错位。语义要求：**与火球爆炸同帧**。
        /// 实现 = 一个只做「到点播一次 + 自毁」的极简 MonoBehaviour（<see cref="DdDelayedImpactSfx"/>）：
        /// 全仓 <c>src/</c> 无一处 <c>StartCoroutine</c>，既有延时结构一律是「MonoBehaviour + 到期时刻」
        /// （<see cref="ZNetDestroyUtil.DdTimedZNetDestroy"/> 是同族先例），不在这里新开一套协程范式。
        /// <paramref name="delaySeconds"/> ≤ 0 或 NaN ⇒ 立即播（安全侧：宁早不丢）。
        /// </summary>
        public static void PlayImpactSfxDelayed(Vector3 pos, float delaySeconds)
        {
            if (!(delaySeconds > 0f))
            {
                PlayImpactSfx(pos);
                return;
            }
            try
            {
                var go = new GameObject("dd_fader_impact_sfx_timer");
                go.transform.position = pos;
                var timer = go.AddComponent<DdDelayedImpactSfx>();
                timer.Position = pos;
                timer.FireAt = Time.time + delaySeconds;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[FaderFx] delayed impact sfx failed: " + e.Message);
                PlayImpactSfx(pos);   // 计时器起不来也别把音效整个丢了
            }
        }

        // ============================================================================================
        // ④ 陨石天降落地视效（长寿命版，替代被 3s 销毁砍断的 SpawnVfx）
        // ============================================================================================

        /// <summary>
        /// 落地爆炸视效：<c>fx_fader_meteor_hit</c>（10s）+ <c>fx_Fader_Roar</c>（7s）。
        /// 与 <c>SkillSystem.SpawnVfx</c> 的唯一差别就是**没有 3 秒短销毁**（那会把两段 7~10 秒的特效拦腰砍断）。
        /// 注意 <c>fx_fader_meteor_hit</c> 内嵌子物体 <c>sfx_fader_meteor_impact</c>（同一条冲击音的 4s 版本），
        /// 它会在本帧自己出声 —— 与 <see cref="PlayImpactSfx"/> 的关系见 <c>MeteorDescentRuntime.PlayLandingExplosion</c> 注释。
        ///
        /// <para>
        /// <b>片 7 核实（尘「落地不需要在地上显示石头」）：这个 prefab 里<u>没有</u>石体模型</b>——CAB 层级实证：
        /// <c>fx_fader_meteor_hit</c> = 烟/火尖/火花/点光/冲击波/失真 + 一个名为 <c>Rocks</c> 的粒子（同样的陨石网格、
        /// <c>coal</c> 材质、<c>startSize=0.1</c>、<c>startLifetime=5</c>、开碰撞）——那是**飞溅碎屑**，跟着 prefab
        /// 一起在 10s 内自行结束，不是“杵在地上的那颗石头”。真正“躺在落点上”的是**火球自己的石体**
        /// （<c>fx_fader_meteorsmash/Meteor</c>，粒子寿命 25.014s），收它的是 <see cref="MeteorFireballSync.RetireMeteorRock"/>。
        /// 所以本方法**不动**：不动名单、不动粒子、不动碎屑（碎屑本身就是冲击的一部分，不属“石头”）。
        /// </para>
        /// </summary>
        public static void PlayLandingFx(Vector3 pos)
        {
            SpawnLongLived(FaderEntranceFxRules.LandingHitFxPrefab, pos);
            SpawnLongLived(FaderEntranceFxRules.LandingRoarFxPrefab, pos);
        }

        // ============================================================================================
        // spawn 内核（三条：短命主动销毁 / 长寿命自清 + 兜底 / 取 prefab）
        // ============================================================================================

        /// <summary>取原版 prefab；缺失时告警一次（游戏版本漂移）并返回 null，演出降级为「没特效」，不影响技能本体。</summary>
        private static GameObject Prefab(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;
            if (ZNetScene.instance == null) return null;
            GameObject prefab = ZNetScene.instance.GetPrefab(prefabName);
            if (prefab != null) return prefab;
            if (DouluoPlugin.Log != null && s_warnedMissing.Add(prefabName))
            {
                DouluoPlugin.Log.LogWarning("[FaderFx] 原版 prefab 缺失（资源改名/移除？演出降级为无特效）：" + prefabName);
            }
            return null;
        }

        /// <summary>
        /// 取原版「落地那颗石头」的模型（网格 + 材质）——片 7：空中玩家岩块与落地石体统一成**同一个资源**。
        ///
        /// 两级来源（都只**读 prefab 资产**：零 Instantiate、零 ZDO、零场景对象、零新材质实例——
        /// 拿到的是原版共享 mesh/材质，和落地那颗石头是同一份，所以不会随岩块销毁泄漏）：
        /// <list type="number">
        /// <item><c>fx_fader_meteorsmash</c> 的子物体 <see cref="FaderEntranceFxRules.MeteorRockChildName"/>：它就是
        ///   「落地显示的那颗石头」。它是**单颗 mesh 粒子**（<c>ParticleSystemRenderer</c> 渲染模式 Mesh），
        ///   网格是普通 Mesh 资产 ⇒ 同一份网格放在 <c>MeshRenderer</c> 上画出来是同一个模型（材质也是同一个
        ///   <c>mat_fader_meteor</c>）。</item>
        /// <item><c>projectile_meteor_fader</c> 的 <c>visual/stone</c>：同一颗石体的低面数版（AABB 逐位相同）+ 同一个
        ///   材质，而且原版就是 <c>MeshFilter/MeshRenderer</c> 用法 ⇒ 最保险的等价物。用来兑「火球子物体被改名」。</item>
        /// </list>
        /// 两级都取不到 ⇒ 返回 false 并告警一次（<b>不抛异常、不静默</b>）：调用方回落到旧程序化拼块，
        /// 视觉降级但演出、机制、伤害、文案零影响。
        /// </summary>
        internal static bool TryGetMeteorRockModel(out Mesh mesh, out Material material)
        {
            mesh = null;
            material = null;

            GameObject smashPrefab = Prefab(FaderEntranceFxRules.MeteorSmashPrefab);
            if (smashPrefab != null)
            {
                Transform rock = smashPrefab.transform.Find(FaderEntranceFxRules.MeteorRockChildName);
                if (rock != null)
                {
                    ParticleSystemRenderer particleRenderer = rock.GetComponent<ParticleSystemRenderer>();
                    if (particleRenderer != null && particleRenderer.mesh != null && particleRenderer.sharedMaterial != null)
                    {
                        mesh = particleRenderer.mesh;
                        material = particleRenderer.sharedMaterial;
                        return true;
                    }
                }
            }

            GameObject projectilePrefab = Prefab(FaderEntranceFxRules.MeteorProjectilePrefab);
            if (projectilePrefab != null)
            {
                // 陨石弹里唯一的 MeshRenderer 就是 visual/stone（其余全是粒子/灯光）：不硬编码嵌套路径，
                // 原版重排层级时也不会突然取不到。
                MeshRenderer stoneRenderer = projectilePrefab.GetComponentInChildren<MeshRenderer>(true);
                if (stoneRenderer != null)
                {
                    MeshFilter stoneFilter = stoneRenderer.GetComponent<MeshFilter>();
                    if (stoneFilter != null && stoneFilter.sharedMesh != null && stoneRenderer.sharedMaterial != null)
                    {
                        mesh = stoneFilter.sharedMesh;
                        material = stoneRenderer.sharedMaterial;
                        return true;
                    }
                }
            }

            if (DouluoPlugin.Log != null && !s_warnedRockModel)
            {
                s_warnedRockModel = true;
                DouluoPlugin.Log.LogWarning("[FaderFx] 原版陨石石体取不到（" + FaderEntranceFxRules.MeteorSmashPrefab + "/"
                    + FaderEntranceFxRules.MeteorRockChildName + " 与 " + FaderEntranceFxRules.MeteorProjectilePrefab
                    + " 均无可用网格）——空中岩块回落程序化拼块（观感降级，机制不受影响）");
            }
            return false;
        }

        /// <summary>长寿命 spawn：寿命 = prefab 自带 <c>TimedDestruction</c> 的最长 timeout（缺失时回落 32s 兜底）。</summary>
        private static GameObject SpawnLongLived(string prefabName, Vector3 pos)
        {
            return SpawnStaged(prefabName, pos, null, 0f);
        }

        /// <summary>
        /// **本片唯一 spawn 内核**（片 5.1 S-1 后所有 spawn 都走这里，片 6 改「保留网络面 + 递归清理」）：
        /// <list type="number">
        /// <item>在非激活暂存节点里 Instantiate（挂起 Awake/OnEnable —— 这是「激活前改字段/摘定时器」能成立的前提）；</item>
        /// <item>读走并摘掉层级内全部 <c>TimedDestruction</c>（<see cref="StripSelfTimers"/>）—— 只做自毁的组件，
        ///   留着会在到期时抢先拆根、把我们还没清理的嵌套子 ZDO 变成僵尸；</item>
        /// <item>交给调用方在激活前改字段（火球时长/屏震钳位）；</item>
        /// <item>脱离暂存 = 立即激活（<c>ZNetView.Awake</c> 在此建 ZDO ⇒ 原版同步链把演出复制给全队）；</item>
        /// <item>挂**递归**定时销毁（<see cref="ZNetDestroyUtil.ScheduleDestroyTree"/>）。finally 销毁暂存节点。</item>
        /// </list>
        ///
        /// <b>为什么要递归清理 ZDO（片 6 / 片 5.1 S-1 的正面解）</b>：<c>fx_fader_meteorsmash</c> 是全仓第一个**嵌套**
        /// ZNetView prefab（根 + 子物体 <c>sfx_fader_spawn_meteor_arrival</c> 各一个）。<c>ZNetScene.Destroy(go)</c> 只处理
        /// <c>go.GetComponent&lt;ZNetView&gt;()</c>（**根**，不含子物体，反编译 ZNetScene.cs:116-130）⇒ 子 ZDO 留在 ZDOMan 里
        /// Created=true 却无活实例（僵尸），该点 <c>IsAreaReady</c> 永久 false ⇒ 同一点第二次陨石天降必被拉回起点。
        /// 片 5.1 的止血是「激活前摘掉全部 ZNetView」（代价：演出纯本地，队友看不见）；片 6 尘拍板全队可见 ⇒ 保留**根**
        /// ZNetView，改由 <see cref="ZNetDestroyUtil.SafeDestroyZNetTree"/> 在销毁时逐个 ZDO 走原版链。
        /// 片 6.1（红队 S-1）进一步收口：层级里**只允许根一个 ZNetView** —— 嵌套的 <c>sfx_fader_spawn_meteor_arrival</c>
        /// 在本地激活前被 <see cref="MeteorFireballSync.StripNestedNetworkFace"/> 摘掉、在远端克隆里由
        /// <c>PatchNestedMeteorArrivalZNetView</c> 拦住 ZDO 创建 ⇒ 任何一端都不再有子 ZDO（递归清理的接口保留作防回潮）。
        ///
        /// <paramref name="lifetimeSeconds"/> ≤ 0 ⇒ 用 prefab 自带的 timeout（缺失时回落 32s 兜底）；
        /// &gt; 0 ⇒ 精确用这个秒数（预兆 1.5s）。片 6.1 删掉了片 6 那个基于错误因果的「收尾余量」。
        /// </summary>
        private static GameObject SpawnStaged(string prefabName, Vector3 pos, Action<GameObject> beforeActivate,
            float lifetimeSeconds)
        {
            GameObject prefab = Prefab(prefabName);
            if (prefab == null) return null;

            GameObject staging = new GameObject("dd_fader_staging");
            staging.SetActive(false);
            try
            {
                var go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                go.transform.position = pos;
                go.transform.rotation = Quaternion.identity;

                // 片 6：ZNetView **不摘**（全队可见的前提）；只摘掉会抢跑销毁的 TimedDestruction。
                float prefabLifetime = StripSelfTimers(go);

                if (beforeActivate != null) beforeActivate(go);

                go.transform.SetParent(null, true);   // 脱离非激活暂存 = 激活（Awake/OnEnable 当场跑）

                float lifetime;
                if (lifetimeSeconds > 0f)
                {
                    lifetime = lifetimeSeconds;
                }
                else
                {
                    lifetime = prefabLifetime > 0f ? prefabLifetime : FaderEntranceFxRules.BackupDestroySeconds;
                }
                // 销毁统一走递归版（层级内每个 ZDO 都清），禁裸 ZNetScene.Destroy / 裸 Object.Destroy。
                ZNetDestroyUtil.ScheduleDestroyTree(go, lifetime);
                return go;
            }
            finally
            {
                // 暂存父节点绝不泄漏（子物体已脱离，销毁父节点不会带走实例）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>
        /// 读走并摘掉层级内全部 <c>TimedDestruction</c>，返回其中**最长**的 timeout（没有 ⇒ 0）。
        /// 为什么必须摘：它只做「到点自毁」，而且销毁路径是<b>根级</b> <c>ZNetScene.Destroy</c>（owner 侧）——
        /// 根先到期就会把还没清 ZDO 的嵌套子物体一起带走 ⇒ 僵尸 ZDO（片 5.1 S-1 的成因）。
        /// 摘掉后寿命由 <see cref="SpawnStaged"/> 按**同一个值**接管，视觉与存活时长保持原版口径。
        /// 必须在激活前摘：<c>m_triggerOnAwake</c> 的组件在 Awake 就会 <c>InvokeRepeating</c>，激活后再摘已经排上了。
        /// </summary>
        private static float StripSelfTimers(GameObject go)
        {
            float lifetime = 0f;
            TimedDestruction[] timers = go.GetComponentsInChildren<TimedDestruction>(true);
            for (int i = 0; i < timers.Length; i++)
            {
                TimedDestruction timer = timers[i];
                if (timer == null) continue;
                if (timer.m_timeout > lifetime) lifetime = timer.m_timeout;
                UnityEngine.Object.DestroyImmediate(timer);
            }
            return lifetime;
        }
    }

    /// <summary>
    /// 极简延时播宿主（S07 波片 5 新增，全仓唯一用途 = 把落地冲击音推迟到火球真正落地的那一刻）。
    /// 结构刻意与 <see cref="ZNetDestroyUtil.DdTimedZNetDestroy"/> 同型：只持「到期时刻 + 一个位置」，
    /// <c>Update</c> 到点播一次然后自毁；不实现 OnDisable/OnDestroy —— 对象被别的路径提前销毁（退世界/重载）就什么都不做，
    /// 不会在下一个世界补播一发旧位置的音效（最坏情况是这个 7 秒窗口里的仪式音没响，技能本体零影响）；
    /// 即便真的残留到世界卸载之后，到点时 <c>ZNetScene.instance</c> 已为空 ⇒ <see cref="FaderEntranceFx.PlayImpactSfx"/> 空转、
    /// 本对象照常自毁，不会在菜单/下一个世界里补响一声旧坐标的爆炸。
    /// </summary>
    public sealed class DdDelayedImpactSfx : MonoBehaviour
    {
        /// <summary>冲击音播放位置（施放瞬间记下的落点，不跟随玩家）。</summary>
        public Vector3 Position;

        /// <summary>到期时刻（<see cref="Time.time"/> 口径，&lt;0 = 未武装）。</summary>
        public float FireAt = -1f;

        private bool _fired;

        private void Update()
        {
            if (_fired || FireAt < 0f || Time.time < FireAt) return;
            _fired = true;   // 防重入：销毁在帧末生效，本帧后面的 Update 不再重复播
            FaderEntranceFx.PlayImpactSfx(Position);
            // 计时器本体没有任何 ZNetView：走同一个树接口收口（本文件禁裸 Object.Destroy）。
            ZNetDestroyUtil.SafeDestroyZNetTree(gameObject);
        }
    }
}
