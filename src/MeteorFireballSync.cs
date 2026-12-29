using System;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8 S07 波·片 6.1 修正单：**陨石火球的全队可见 + 落地时刻同步**（红队 S-1/S-2 的正面解）。
    //
    // 片 6 的做法是把原版火球整棵层级（含根 ZNetView）交给原版同步链，结果两条 S 级硬伤：
    //   S-1：火球层级里的嵌套实体 `sfx_fader_spawn_meteor_arrival` 在**远端**实例化时会自建一个 ZDO
    //        （owner=远端自己），而根 ZDO 被我们 30.5s 的销毁包清掉后，子 ZDO 仍挂在那台客户端上 ⇒ 该点
    //        `IsAreaReady` 永久 false（队友在同一点再放必失败、附近传送门卡死）。
    //   S-2：`MeteorSmash.m_timeToLand` 是 **prefab 资产字段、不走 ZDO** ⇒ 远端克隆永远用资产默认 25.014s，
    //        队友时间线 = 7s 你的爆炸 → 17s 迟到接近音 → 25s 第二发爆炸 + 未钳位 2.0 屏震。
    //
    // 片 6.1 的三条口径（尘 2026-12-03 拍板「火球也全队可见，接受换包边界」）：
    //   ① **根 ZNetView 保留**（唯一的网络实体）；层级里**所有嵌套 ZNetView 一律在 Awake 之前消失**：
    //      本地激活前 `DestroyImmediate`，远端克隆由 `PatchNestedArrivalZNetView` 置 `m_forceDisableInit`
    //      让原版 `Awake` 自己走「禁用创建」分支（不建 ZDO、不进 `m_scene.m_instances`）⇒ **任何一端零子 ZDO**。
    //   ② **落地时刻走新增 ZDO 键 `dd_meteor_land`**（服务器时钟 ticks，`FaderEntranceFxRules.MeteorLandZdoKey`）：
    //      施放端写一次（<see cref="PublishLandDeadline"/>，全仓唯一写入点），两端每帧用
    //      `FaderEntranceFxRules.ShouldIgniteMeteor` 判到点并**手动引爆**（点亮 Explosion + 钳位屏震），
    //      `MeteorSmash.m_timeToLand` 由服务器时钟倒推（`ResolveFlightSeconds`）⇒ 不再依赖资产时长。
    //   ③ 原版那条按 25s 配时的 **17.014s 接近音**重定时到 0（本地激活前改 public 字段；远端由
    //      `PatchMeteorArrivalSfxAwake` 在 `ZSFX.Awake` 采样前改）⇒ 两端都是「下坠一开始就呼啸」。
    //   ④ 片 7：落地那一刻把**石体**（`MeteorSmash.m_meteorObject`）收起来——原版石体的粒子寿命 25.014s 是
    //      按原版飞行时长配的，我们把飞行压到 7s 后石体就会在落点上多躺 ~18s（见
    //      `RetireMeteorRock`）；纯本地视觉、两端各自做，零 RPC / 零 ZDO。
    //
    // 换包边界：**新增 ZDO 键**（尘已拍板）。旧客户端读不到键 ⇒ 火球仍按 25s 落地（不崩，只是时间线不一致）；
    // 1.0 分发时干净树重打；ModVersion 不因此 bump（握手指纹不含 ZDO 键）。零新增 RPC。
    // ============================================================================================

    /// <summary>
    /// 陨石火球网络面 / 落地时刻同步的宿主侧单点（读写封装、嵌套实体剥离、引爆动作）。
    /// 判定与时间算术全部在 <see cref="FaderEntranceFxRules"/>（Core 纯函数，xUnit 直测）。
    /// </summary>
    public static class MeteorFireballSync
    {
        /// <summary>
        /// **全仓唯一的 ZDO 写入点**：把「落地时刻（服务器时钟 ticks）」写进火球根 ZDO。
        /// <paramref name="landTicks"/> ≤ 0（时钟不可用 / 时长非法）⇒ 不写 —— 远端退化成资产时长（旧行为），
        /// 本地仍按 Core 常量落地，绝不因为写不进去把演出卡住。
        /// </summary>
        internal static void PublishLandDeadline(GameObject fireball, long landTicks)
        {
            if (fireball == null || landTicks <= 0) return;
            ZNetView view = fireball.GetComponent<ZNetView>();
            if (view == null || !view.IsValid())
            {
                // 世界还没起来 / ZDOMan 不可用：没有网络面可写。本地照常演（m_timeToLand 已按 Core 常量设好）。
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[Meteor] 火球没有可用 ZNetView，落地时刻未同步（远端将按原版时长落地）");
                }
                return;
            }
            view.GetZDO().Set(FaderEntranceFxRules.MeteorLandZdoKey, landTicks);
        }

        /// <summary>**全仓唯一的 ZDO 读取点**：取火球根 ZDO 里的落地时刻（无键/无网络面 ⇒ false）。</summary>
        internal static bool TryReadLandDeadline(ZNetView view, out long landTicks)
        {
            landTicks = 0L;
            if (view == null || !view.IsValid()) return false;
            landTicks = view.GetZDO().GetLong(FaderEntranceFxRules.MeteorLandZdoKey, 0L);
            return landTicks > 0;
        }

        /// <summary>
        /// 服务器时钟（ticks）。**两端必须读同一台服务器的时钟**才对得齐 —— 这也是我们用 ticks 而不是
        /// 「还剩几秒」的原因。世界未就绪（<c>ZNet.instance == null</c>）返回 0：调用方据此「不写键、不引爆」，
        /// 绝不拿本机时钟冒充服务器时钟。
        /// </summary>
        internal static long ServerNowTicks()
        {
            ZNet znet = ZNet.instance;
            return znet != null ? znet.GetTime().Ticks : 0L;
        }

        /// <summary>这个 ZNetView 是不是「我们自己发起、带落地时刻」的火球（原版祭坛火球没有这个键）。</summary>
        internal static bool IsOurFireball(ZNetView view)
        {
            long ticks;
            return TryReadLandDeadline(view, out ticks);
        }

        /// <summary>层级里的嵌套网络实体名判定（<c>sfx_fader_spawn_meteor_arrival</c>，含 Unity 可能加的后缀）。</summary>
        internal static bool IsNestedArrivalChild(GameObject go)
        {
            if (go == null || go.name == null) return false;
            return go.name.StartsWith(FaderEntranceFxRules.MeteorArrivalChildName, StringComparison.Ordinal);
        }

        /// <summary>从子物体往上找**祖先** ZNetView（不含自己）——远端克隆里那就是火球根。</summary>
        internal static ZNetView FindRootNetView(GameObject child)
        {
            if (child == null) return null;
            for (Transform t = child.transform.parent; t != null; t = t.parent)
            {
                ZNetView view = t.GetComponent<ZNetView>();
                if (view != null) return view;
            }
            return null;
        }

        /// <summary>
        /// **本地**：激活前把火球层级里的网络面削成「单根」——
        /// 摘掉除根以外所有 <c>ZNetView</c>（S-1 的僵尸源）与所有 <c>TimedDestruction</c>（避免它抢跑拆根），
        /// 并把原版 17.014s 接近音重定时到 0（S-2 残余：按 25s 飞行配时的音效在 7s 演出里是「炸完 10 秒才呼啸」）。
        /// 必须在 <c>ZNetView.Awake</c> 之前做（普通 <c>Destroy</c> 等帧末，那时 ZDO 已经建出来了）。
        /// </summary>
        internal static void StripNestedNetworkFace(GameObject root)
        {
            if (root == null) return;

            ZNetView[] views = root.GetComponentsInChildren<ZNetView>(true);
            for (int i = 0; i < views.Length; i++)
            {
                ZNetView view = views[i];
                if (view == null || view.gameObject == root) continue;   // 根 ZNetView 保留 = 唯一的网络实体
                UnityEngine.Object.DestroyImmediate(view);
            }

            TimedDestruction[] timers = root.GetComponentsInChildren<TimedDestruction>(true);
            for (int i = 0; i < timers.Length; i++)
            {
                if (timers[i] != null) UnityEngine.Object.DestroyImmediate(timers[i]);
            }

            ZSFX[] sfx = root.GetComponentsInChildren<ZSFX>(true);
            for (int i = 0; i < sfx.Length; i++)
            {
                if (sfx[i] == null || !IsNestedArrivalChild(sfx[i].gameObject)) continue;
                RetimeArrivalSfx(sfx[i]);
            }
        }

        /// <summary>把接近音从「25s 飞行配时的 17.014s」改成「下坠起点就响」（两端同一个口径）。</summary>
        internal static void RetimeArrivalSfx(ZSFX sfx)
        {
            if (sfx == null) return;
            sfx.m_minDelay = 0f;
            sfx.m_maxDelay = 0f;
        }

        /// <summary>给火球挂上「到点手动引爆」组件（本地与远端都由 <c>MeteorSmash.Start</c> 补丁调到这里 = 单一挂载点）。</summary>
        internal static void PrepareForLanding(MeteorSmash smash)
        {
            if (smash == null) return;
            if (smash.GetComponent<DdMeteorFireballFlight>() == null)
            {
                smash.gameObject.AddComponent<DdMeteorFireballFlight>();
            }
        }

        /// <summary>
        /// **引爆**（两端共用的唯一动作）：点亮 Explosion 粒子组（与 <c>MeteorSmash</c> 自己的激活幂等）+ 屏震。
        /// 屏震在**引爆这一刻**才钳到 Core 上限——远端克隆的 <c>CamShaker</c> 是 prefab 原值 2.0（片 6.1 红队 S-2：
        /// 远端 25s 那一发带着未钳位的 2.0 屏震；现在是 7s 同刻、同款钳位）。
        /// </summary>
        internal static void Ignite(GameObject fireball)
        {
            if (fireball == null) return;

            MeteorSmash smash = fireball.GetComponent<MeteorSmash>();
            if (smash != null && smash.m_landingEffect != null && !smash.m_landingEffect.activeSelf)
            {
                smash.m_landingEffect.SetActive(true);
            }

            // 片 7：落地**收石**（炸开同帧把石体收走，不让它躺在落点上）。必须在下面那条
            // “连续性屏震直接 return”之前，否则带 m_continous 的 prefab 会把收石一起跳掉。
            RetireMeteorRock(smash);

            // 联机表现 C · Wave 1（#37）：落地冲击环**单一放点**（本地/远端同走本方法：两端同一个落地
            // 信号，颜色/半径/时长走 Core 常量单源）—— 本地端 MeteorDescentRuntime.PlayLandingExplosion
            // 已删去旧的那一次（否则本地看双环）；纯表现，不碰结算/网络面。
            DdNovaRing.Spawn(fireball.transform.position,
                SkillProjectiles.ElementColor(MeteorDescentRules.LandingRingElement),
                MeteorDescentRules.LandingRingRadiusMeters, MeteorDescentRules.LandingRingSeconds);

            CamShaker shaker = fireball.GetComponent<CamShaker>();
            if (shaker == null || shaker.m_continous) return;   // 只处理一次性屏震（连续震动不是本 prefab 的口径）
            shaker.m_strength = Mathf.Min(shaker.m_strength, FaderEntranceFxRules.MeteorShakeStrengthCap);
            // 资产里的 m_delay=25.014 已被 CamShaker.Start 排进 Invoke；引爆这一刻撤掉它，改成「当场震」。
            shaker.CancelInvoke("Trigger");
            shaker.Invoke("Trigger", 0f);
        }

        /// <summary>
        /// 落地那一刻把**石体**收起来（片 7，尘端内观感：「落地不需要在地上显示石头」）。
        ///
        /// <para>
        /// 根因（CAB 实证，不是“原版自己会藏”）：火球根下的 <c>Meteor</c> 子物体是一颗 mesh 粒子，它的
        /// <c>startLifetime</c> 就是 **25.014s = 原版飞行时长**，而 <c>MeteorSmash</c> 落点只做
        /// <c>m_landingEffect.SetActive(true)</c>、**从不去关石体** ⇒ 原版之所以“落地即消失”是因为寿命与飞行对齐，
        /// 不是代码藏的。我们把飞行压到 7s 而粒子寿命还是 25s ⇒ 石体在落点上多躺约 18s（尘看到的就是这个）。
        /// </para>
        /// <para>
        /// 修法 = 引爆这一刻 <c>SetActive(false)</c>（Explosion 粒子同帧起来遮住这一下消失）：纯本地视觉，
        /// 两端各按自己算出的落地时刻做（<see cref="DdMeteorFireballFlight"/>）⇒ **零 RPC、零 ZDO 键、零新层级实体**。
        /// 只对“带落地时刻键”的火球生效（只有它才会被挂上 <see cref="DdMeteorFireballFlight"/> 并调到这里）
        /// ⇒ 原版祭坛火球的 25s 石体**零改动**。
        /// </para>
        /// <para>
        /// <b>已知降级路径</b>：时钟不可用（<c>ZNet.instance == null</c> / 时长非法 ⇒ 不写 <c>dd_meteor_land</c> 键）时
        /// 远端与本地都不会调 <see cref="Ignite"/>，石体退回“按资产寿命自行到期”（旧行为，不崩）。
        /// </para>
        /// </summary>
        internal static void RetireMeteorRock(MeteorSmash smash)
        {
            if (smash == null) return;
            GameObject rock = smash.m_meteorObject;
            if (rock == null || !rock.activeSelf) return;
            rock.SetActive(false);
        }
    }

    /// <summary>
    /// 陨石火球的**到点引爆器**（片 6.1）。挂在火球根上（本地/远端都由 <c>MeteorSmash.Start</c> 补丁挂 = 单点），
    /// 每帧用服务器时钟对齐着陆时刻：
    /// <list type="number">
    /// <item>把 <c>MeteorSmash.m_timeToLand</c> 改成「已飞 + 剩余」⇒ 原版那条飞行/缩放曲线按**我们的**时刻表走
    ///   （远端不再吃资产默认 25.014s）；</item>
    /// <item>到点（<see cref="FaderEntranceFxRules.ShouldIgniteMeteor"/>）→ <see cref="MeteorFireballSync.Ignite"/>
    ///   → 自禁用（不留每帧开销）。</item>
    /// </list>
    /// 没有 ZDO 键时（原版祭坛火球）本组件根本不会被挂上（补丁先判键）。
    /// </summary>
    public sealed class DdMeteorFireballFlight : MonoBehaviour
    {
        private ZNetView _view;
        private MeteorSmash _smash;
        private long _landTicks;
        private float _age;      // 自本组件挂上（≈MeteorSmash.Start 同帧）起的秒数，用来补 m_timeToLand 的「已飞」段
        private bool _ignited;

        private void Update()
        {
            if (_ignited) return;
            _age += Time.deltaTime;

            if (_view == null) _view = GetComponent<ZNetView>();
            if (_landTicks <= 0 && !MeteorFireballSync.TryReadLandDeadline(_view, out _landTicks)) return;

            long now = MeteorFireballSync.ServerNowTicks();
            if (_smash == null) _smash = GetComponent<MeteorSmash>();

            // 剩余秒数 < 0 = 键脏/时钟离谱（Core 判定为不可信）⇒ 不动 m_timeToLand，只等 ShouldIgnite 兜底。
            float remaining = FaderEntranceFxRules.ResolveFlightSeconds(_landTicks, now, -1f);
            if (_smash != null && remaining >= 0f)
            {
                _smash.m_timeToLand = remaining + _age;
            }

            if (!FaderEntranceFxRules.ShouldIgniteMeteor(_landTicks, now)) return;

            _ignited = true;
            MeteorFireballSync.Ignite(gameObject);
            enabled = false;
        }
    }

    /// <summary>
    /// <c>MeteorSmash.Start</c> 补丁（片 6.1）：只给「带落地时刻键」的火球挂引爆器（原版祭坛火球零改动）。
    /// 为什么挂在 Start 而不是 Awake：<c>Awake</c> 时根 ZNetView 刚建好 ZDO，键可能还没写（本地施放端在同一帧稍后才写），
    /// 而 <c>Start</c> 一定排在施放端写键之后。
    /// </summary>
    [HarmonyPatch(typeof(MeteorSmash), "Start")]
    public static class PatchMeteorSmashStart
    {
        private static void Postfix(MeteorSmash __instance)
        {
            if (__instance == null) return;
            ZNetView view = __instance.GetComponent<ZNetView>();
            if (!MeteorFireballSync.IsOurFireball(view)) return;   // 无键 ⇒ 原版祭坛火球，零改动
            MeteorFireballSync.PrepareForLanding(__instance);
        }
    }

    /// <summary>
    /// <c>ZNetView.Awake</c> 补丁（片 6.1，S-1 的正面解）：远端克隆的**嵌套**火球接近音实体在 Awake 里
    /// 会自建 ZDO（owner=远端自己）；根 ZDO 被我们销毁后它就变成僵尸（该点 <c>IsAreaReady</c> 永久 false）。
    /// 这里在它 Awake **之前**把原版静态开关 <c>m_forceDisableInit</c> 置 true ⇒ 原版自己走
    /// <c>Object.Destroy(this); return;</c> 分支：**连 ZDO 都不建**（比「建完再清」更干净，且不需要新增 RPC）。
    /// 网关极窄：只认具名子物体 + 祖先根 ZDO 带我们的键（其余任何 ZNetView 一律原样，逐帧零成本差异可忽略）。
    /// </summary>
    [HarmonyPatch(typeof(ZNetView), "Awake")]
    public static class PatchNestedMeteorArrivalZNetView
    {
        private static void Prefix(ZNetView __instance, out bool __state)
        {
            __state = ZNetView.m_forceDisableInit;
            if (__instance == null) return;
            if (!MeteorFireballSync.IsNestedArrivalChild(__instance.gameObject)) return;

            ZNetView root = MeteorFireballSync.FindRootNetView(__instance.gameObject);
            if (root == null || !MeteorFireballSync.IsOurFireball(root)) return;

            // 它自己那条 TimedDestruction(30s) 会到点拆掉这个子物体（虽不致命，但没必要留一个自毁实体）
            TimedDestruction timer = __instance.GetComponent<TimedDestruction>();
            if (timer != null) UnityEngine.Object.Destroy(timer);

            ZNetView.m_forceDisableInit = true;
        }

        private static void Postfix(bool __state)
        {
            ZNetView.m_forceDisableInit = __state;
        }
    }

    /// <summary>
    /// <c>ZSFX.Awake</c> 补丁（片 6.1）：远端克隆的接近音在 Awake 里采样 <c>m_minDelay/m_maxDelay</c>（原版 17.014s，
    /// 按 25s 飞行配时）⇒ 我们的 7s 演出会「炸完 10 秒才呼啸」。这里在采样**之前**把它改成 0（下坠起点就响），
    /// 与本地激活前的 <see cref="MeteorFireballSync.RetimeArrivalSfx"/> 同一口径。
    /// </summary>
    [HarmonyPatch(typeof(ZSFX), "Awake")]
    public static class PatchMeteorArrivalSfxAwake
    {
        private static void Prefix(ZSFX __instance)
        {
            if (__instance == null) return;
            if (!MeteorFireballSync.IsNestedArrivalChild(__instance.gameObject)) return;

            ZNetView root = MeteorFireballSync.FindRootNetView(__instance.gameObject);
            if (root == null || !MeteorFireballSync.IsOurFireball(root)) return;

            MeteorFireballSync.RetimeArrivalSfx(__instance);
        }
    }
}
