using System;
using System.Collections.Generic;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// S04 冰霜龙母「IceBlocker 冰障」运行时（m14 S04 片 2，路径 B：mod 侧生成）。
    ///
    /// <para>
    /// <b>为什么是路径 B，而不是「保留原版 m_spawnOnHit 让原版孵化」（路径 A）</b>：
    /// 原版 <c>Projectile.SpawnOnHit</c>（Projectile.cs:804-808 反编译实证）直接
    /// <c>UnityEngine.Object.Instantiate(m_spawnOnHit, …)</c>，实例化瞬间 <c>ZNetView.Awake</c> 就把
    /// <c>m_zdo.Persistent = m_persistent</c>（ZNetView.cs:92）写成 **true**（IceBlocker prefab 自带 persistent=1）。
    /// 那条路上我们**拿不到持久标志置 false 的时机**——只能事后全场景扫描补救，而「事后」已经可能被存档 tick 落盘。
    /// guide §4 的「零新持久 ZDO 键」是硬红线，所以本波选路径 B：由 mod 自己实例化冰障，
    /// 走「非激活暂存 → 先把 <c>m_persistent</c> 翻 false → 再激活」四步（与 <c>DdVanillaBeam</c> 同款姿势），
    /// **ZDO 从出生就是非持久的**，寿命 100% 由本文件的 TTL 接管。代价：冰球仍是 mod 自造弹道（m10 已有），
    /// 孵化点由命中点决定，与「原版 Projectile 的 spawnOffset」差一个常数（原版 spawnOffset 在此载体为 0）。
    /// </para>
    ///
    /// <para>
    /// <b>触发判据</b>单源在 Core：<see cref="DragonIceBlockerRules.ShouldSpawnOnHit"/>（机制层造型覆写 ==
    /// 原版冰球 prefab 且施法者 soulId == S04）。调用点是 <c>DdPrimitiveProjectile</c> 的两个命中分支
    /// （命中敌人 / 命中地形墙体）——与原版 onChars / onTerrain / onWearNTear 全开同口径；
    /// **弹道超时/超射程不孵化**（原版 ttl 到期也不 spawnOnHit）。
    /// </para>
    ///
    /// <para>
    /// <b>原版事实与 mod 差异（如实登记）</b>：
    /// ① IceBlocker 是**障碍不是单位**（Destructible HP10 + StaticPhysics + 子物件 Capsule 碰撞 + 7 根 IceSpike02），
    ///    HP 走 prefab 原值 10 不注入 —— 玩家一击即碎，和原版一致；
    /// ② 原版冰障 **永不过期**（persistent）；mod 版寿命 = <see cref="DragonIceBlockerRules.TtlSeconds"/>（8s，障碍族 6~8s 钳制上限），
    ///    到期 Owner 端 <c>ZNetView.Destroy()</c> 双端自毁；非持久 ZDO 存档不落地 ⇒ 玩家退出再进世界不会有残留；
    /// ③ 原版无同屏上限；mod 版同施法者上限 <see cref="DragonIceBlockerRules.MaxActivePerCaster"/>（8，超出淘汰最老），
    ///    防一轮轮弹幕在场地里堆成迷宫；
    /// ④ StaticPhysics 的首次自检（下坠/顶起）在 20s 后（StaticPhysics.cs 的 m_updateWaitTime=20f），
    ///    8s TTL 先到期 ⇒ 不会出现冰障自己往下沉/往上顶的观感问题。
    /// </para>
    ///
    /// <para>
    /// <b>失败诚实</b>：取件失败 / 无 ZNetView / 实例化异常 —— 一律 <see cref="WarnOnce"/> 说人话并返回 false，
    /// 绝不静默生成一个没有联网面的假冰障（那种东西会永远留在客户端场景里）。
    /// 激活**之后**抛异常时额外调 <see cref="ZNetDestroyUtil.SafeDestroyZNet"/> 回收该实例（它已脱暂存，
    /// finally 里的 staging 回收带不走它）——否则会留下一个永不 TTL 的孤儿冰障。
    /// </para>
    ///
    /// <para>
    /// <b>双端口径（三审 G3 如实修正）</b>：驱动组件 <see cref="DdIceBlockerBehaviour"/> **只在本端生成时挂**
    /// （原版 IceBlocker prefab 不含它），因此远端队友看到的是**纯 prefab 实例**（有 Destructible/ZNetView，
    /// 无 mod 驱动）：
    /// ① 寿命对齐靠 **Owner 端销毁传播**（生成端 `ZNetView.Destroy()` → ZDO 消失 → 远端对象跟着走）；
    /// ② 生成端异常退出时由**原版自己**打扫：`ZDOMan.RemoveOrphanNonPersistentZDOS`（ZDOMan.cs:1472，
    ///    `RemovePeer` 里服务端执行——凡 `!Persistent && 拥有者已断线` 的 ZDO 全数销毁，日志 `Destroying abandoned
    ///    non persistent zdo`）。这正是「冰障一律非持久」带来的附带保障。
    /// ③ 因此 `dd_iceblocker_expire_net` 今天**没有远端消费者**（驱动只在生成端），它作为内存级非持久键保留，
    ///    为将来「远端也挂驱动」的自愈口径/探针对账留位；当前不得当作已在消费的双端机制。
    /// </para>
    /// </summary>
    public static class DragonIceBlockerRuntime
    {
        /// <summary>
        /// 冰障到期时刻（网络时间）。内存级非持久键（不进存档）：与原版 <c>dd_obstacle_expire_net</c> /
        /// <c>dd_summon_unit_expire_net</c> 同族。**当前无远端消费者**：驱动组件只在本端生成时挂，远端实例是纯 prefab，
        /// 寿命靠 Owner 销毁传播（见类头「双端口径」）；本键保留作将来自愈/探针对账位，禁当成已在消费的双端机制。
        /// </summary>
        public const string ZdoExpireNetKey = "dd_iceblocker_expire_net";

        /// <summary>已告警过的失败点（同一失败只吵一次，防 7 连发弹幕刷屏）。</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>每施法者存活冰障登记表（仅本端；退出世界由 <see cref="ResetOnExitWorld"/> 清空）。</summary>
        private static readonly Dictionary<Player, List<DdIceBlockerBehaviour>> s_active =
            new Dictionary<Player, List<DdIceBlockerBehaviour>>();

        /// <summary>
        /// 当前存活冰障数（探针/端内验收读取）。数的是**挂了 <see cref="DdIceBlockerBehaviour"/> 的实例**
        /// ⇒ 只计本端生成的冰障；远端同步过来的纯 prefab 冰障不在此计数（它们保持原版外观，随 Owner 销毁传播消失）。
        /// </summary>
        public static int ActiveBlockerCount
        {
            get
            {
                DdIceBlockerBehaviour[] all = UnityEngine.Object.FindObjectsByType<DdIceBlockerBehaviour>(FindObjectsSortMode.None);
                return all == null ? 0 : all.Length;
            }
        }

        /// <summary>
        /// 一次投射物命中尝试孵化冰障。判据全部在 Core（见类头），本方法只管落地与寿命。
        /// 返回 true = 真的生成了一件（探针/日志口径），false = 判据不命中或前置失败。
        /// </summary>
        public static bool TrySpawnOnHit(Player caster, SoulState soul, string projectilePrefabOverride, Vector3 hitPoint)
        {
            if (caster == null) return false;
            string soulId = soul != null ? soul.SoulId : null;
            if (!DragonIceBlockerRules.ShouldSpawnOnHit(projectilePrefabOverride, soulId)) return false;

            if (ZNetScene.instance == null)
            {
                WarnOnce("no-znet-scene", "ZNetScene 不可用，冰障未生成");
                return false;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(DragonIceBlockerRules.PrefabName);
            if (prefab == null)
            {
                WarnOnce("prefab-" + DragonIceBlockerRules.PrefabName,
                    "原版 prefab 取件失败（资源改名/移除？）：" + DragonIceBlockerRules.PrefabName + " —— 本发不产冰障");
                return false;
            }

            List<DdIceBlockerBehaviour> list = GetOrCreateList(caster);
            PruneDestroyed(list);

            float ttl = DragonIceBlockerRules.TtlSeconds;
            Vector3 pos = SnapToGround(hitPoint);
            // 朝向只影响观感（冰晶束怎么转），随机一圈更自然；不影响碰撞/伤害，故不列入确定性口径。
            Quaternion rot = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

            // 暂存与实例变量提到 try 外：catch 里要能回收「已脱暂存但后续抛异常」的实例（G3 异常窗口）。
            GameObject go = null;
            bool activated = false;
            var staging = new GameObject("dd_iceblocker_staging");
            staging.SetActive(false);   // 非激活暂存：Instantiate 出来的实例 Awake 不跑，持久标志可先改
            try
            {
                go = UnityEngine.Object.Instantiate(prefab, staging.transform);
                if (go == null)
                {
                    WarnOnce("instantiate-null", "Instantiate 返回 null，冰障未生成：" + DragonIceBlockerRules.PrefabName);
                    return false;
                }
                go.transform.position = pos;
                go.transform.rotation = rot;

                var nv = go.GetComponent<ZNetView>();
                if (nv == null)
                {
                    // 无联网面 = 只是个本地模型，会永远留在场景里 ⇒ 不采用（直接随 staging 回收）
                    WarnOnce("no-znetview", "prefab 缺 ZNetView（不是联网障碍？），冰障未生成：" + DragonIceBlockerRules.PrefabName);
                    return false;
                }
                // ★ 红线核心：激活**之前**翻掉持久标志。ZNetView.Awake 建 ZDO 时才读这个字段，
                //   所以 ZDO 从出生就是非持久的（不存在「已落盘再补救」的时间窗）。
                nv.m_persistent = false;
                nv.m_distant = false;

                go.transform.SetParent(null, true);   // 脱离非激活暂存 = 激活（ZNetView.Awake 当场建 ZDO）
                activated = true;

                var driver = go.GetComponent<DdIceBlockerBehaviour>();
                if (driver == null) driver = go.AddComponent<DdIceBlockerBehaviour>();
                driver.Configure(ttl);

                if (nv.IsValid())
                {
                    ZDO zdo = nv.GetZDO();
                    if (zdo != null)
                    {
                        zdo.Persistent = false;   // 二次镇压（Awake 之后立刻按一次，与驱动组件每帧防线双保险）
                        zdo.Set(ZdoExpireNetKey, SoulRing.NetNow() + ttl);
                    }
                }
                else
                {
                    WarnOnce("zdo-invalid", "冰障 ZDO 无效（ZDOMan 未就绪？），仅本地可见：" + DragonIceBlockerRules.PrefabName);
                }

                // 上限淘汰放在**生成成功之后**（三审 V8）：失败路径不该白丢一件仍在场的存活冰障。
                // 上限是出厂常量（DragonIceBlockerRules.MaxActivePerCaster），运行期不再二次钳（V7 冗余自钳恒等）。
                EvictToCap(list);
                list.Add(driver);

                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[IceBlocker] spawn prefab=" + DragonIceBlockerRules.PrefabName
                        + " ttl=" + ttl.ToString("0.#") + "s active=" + list.Count
                        + " pos=" + pos.x.ToString("0.0") + "," + pos.y.ToString("0.0") + "," + pos.z.ToString("0.0"));
                }
                return true;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogWarning("[IceBlocker] 生成异常，本件作废：" + e.Message);
                }
                // G3 激活后异常窗口：实例已脱暂存（finally 里回收 staging 带不走它），不自己收就是
                // 一个「无驱动组件的孤儿冰障」（永不 TTL、一直挡路）——安全销毁，宁可不生成也不能留垃圾。
                if (go != null && activated)
                {
                    ZNetDestroyUtil.SafeDestroyZNet(go);
                }
                return false;
            }
            finally
            {
                // 暂存父节点绝不泄漏（成功时子物体已脱离；失败时残留实例随父节点一起回收）
                ZNetDestroyUtil.SafeDestroyZNetTree(staging);
            }
        }

        /// <summary>退出世界/重生过渡清场：销毁登记表里仍存活的冰障并清表（防跨档泄漏）。</summary>
        public static void ResetOnExitWorld()
        {
            foreach (KeyValuePair<Player, List<DdIceBlockerBehaviour>> kv in s_active)
            {
                List<DdIceBlockerBehaviour> list = kv.Value;
                if (list == null) continue;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i] != null) list[i].ForceDestroy();
                }
            }
            s_active.Clear();
        }

        private static List<DdIceBlockerBehaviour> GetOrCreateList(Player caster)
        {
            List<DdIceBlockerBehaviour> list;
            if (!s_active.TryGetValue(caster, out list))
            {
                list = new List<DdIceBlockerBehaviour>();
                s_active[caster] = list;
            }
            return list;
        }

        private static void PruneDestroyed(List<DdIceBlockerBehaviour> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
            }
        }

        /// <summary>超上限淘汰最老（列表按生成顺序追加，故 list[0] 恒为最老）。</summary>
        private static void EvictToCap(List<DdIceBlockerBehaviour> list)
        {
            // 上限是出厂常量（DragonIceBlockerRules.MaxActivePerCaster）：运行期不再二次钳（V7 冗余自钳恒等）
            int cap = DragonIceBlockerRules.MaxActivePerCaster;
            while (list.Count >= cap && list.Count > 0)
            {
                DdIceBlockerBehaviour victim = list[0];
                list.RemoveAt(0);
                if (victim != null) victim.ForceDestroy();
            }
        }

        /// <summary>
        /// 驱动组件自注销（三审 V6，照 <c>SummonUnitRuntime.UnregisterUnit</c> 范式）：随 <c>OnDestroy</c> 调用。
        /// 不注销的后果：登记表里堆满「已销毁的假 null 条目」，上限淘汰会先白淘汰它们占的位（实际存活数没降），
        /// 施放越多越容易在新生成时白丢一件在场冰障。
        /// </summary>
        internal static void UnregisterBlocker(DdIceBlockerBehaviour blocker)
        {
            if (blocker == null || s_active.Count == 0) return;
            var emptyKeys = new List<Player>(1);
            foreach (KeyValuePair<Player, List<DdIceBlockerBehaviour>> kv in s_active)
            {
                List<DdIceBlockerBehaviour> list = kv.Value;
                if (list == null)
                {
                    emptyKeys.Add(kv.Key);
                    continue;
                }
                list.Remove(blocker);
                if (list.Count == 0) emptyKeys.Add(kv.Key);
            }
            // 先收键再删，不在遍历中改字典
            for (int i = 0; i < emptyKeys.Count; i++) s_active.Remove(emptyKeys[i]);
        }

        private static Vector3 SnapToGround(Vector3 candidate)
        {
            int groundMask = LayerMask.GetMask("terrain", "static_solid", "piece", "Default");
            if (groundMask == 0) groundMask = ~0;
            float lift = DragonIceBlockerRules.GroundSnapLiftMeters;
            float drop = DragonIceBlockerRules.GroundSnapDropMeters;
            if (Physics.Raycast(candidate + Vector3.up * lift, Vector3.down, out RaycastHit gh, lift + drop, groundMask, QueryTriggerInteraction.Ignore))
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

        private static void WarnOnce(string key, string message)
        {
            if (DouluoPlugin.Log == null) return;
            if (!s_warned.Add(key)) return;
            DouluoPlugin.Log.LogWarning("[IceBlocker] " + message);
        }
    }

    /// <summary>
    /// 冰障实例的寿命驱动（m14 S04 片 2）：每帧把 <c>ZDO.Persistent</c> 压回 false（任何路径翻回持久都立即镇压，
    /// 与 <c>DdBossSummonUnit</c>/<c>DdBossObstacleBehaviour</c> 同款「存档残留防线」），
    /// 到期由 Owner 端 <c>ZNetView.Destroy()</c> 双端自毁（远端实例按 ZDO 到期键对齐）。
    /// 玩家打碎由原版 <see cref="Destructible"/> 负责（HP10，<c>ZNetScene.instance.Destroy</c> 会连 ZDO 一起清），
    /// 本组件只把「被打碎」这件事记进日志（端内验收要能看到）。
    /// </summary>
    public sealed class DdIceBlockerBehaviour : MonoBehaviour
    {
        private ZNetView _nview;
        private Destructible _destructible;
        private bool _configuredLocal;
        private bool _destructibleHooked;
        private bool _destroying;
        private float _spawnedAt;
        private float _expireAtLocal;
        private float _expireAtNet;

        /// <summary>
        /// 本地生成端调用：登记寿命。
        /// **入参契约：必须已是钳制后的值**（生成端传 <see cref="DragonIceBlockerRules.TtlSeconds"/>，
        /// 它已走 <see cref="BossMechanicRules.ClampObstacleTtl"/>）；此处不再二次钳（V7 冗余自钳恒等），
        /// 将来若出现其它调用方，钳制责任在调用方或 Core。
        /// </summary>
        public void Configure(float ttlSeconds)
        {
            _configuredLocal = true;
            _spawnedAt = Time.time;
            _expireAtLocal = Time.time + ttlSeconds;
            _expireAtNet = SoulRing.NetNow() + ttlSeconds;
            if (_destructible == null) _destructible = GetComponent<Destructible>();
            HookDestructibleEvents();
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
            _destructible.m_onDestroyed += OnBrokenByDamage;
        }

        private void OnBrokenByDamage()
        {
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogInfo("[IceBlocker] 被打碎 age=" + (Time.time - _spawnedAt).ToString("0.0") + "s");
            }
        }

        void Start()
        {
            if (_nview == null) _nview = GetComponent<ZNetView>();
            if (_nview == null || !_nview.IsValid()) return;
            ZDO zdo = _nview.GetZDO();
            if (zdo == null) return;
            zdo.Persistent = false;
            if (_configuredLocal) return;
            // ⚠ 防御性保留（永远不会走到）：本组件只在本端生成时 AddComponent，prefab 不含它
            //   ⇒ 远端队友身上的冰障是纯 prefab 实例（无本组件），不会执行到这里。
            //   远端寿命靠 Owner 端销毁传播 + 原版 RemoveOrphanNonPersistentZDOS 孤儿清理（见类头「双端口径」）。
            //   保留此分支的代价只是几行不会执行的兜底代码，好处是将来若把驱动挂进 prefab/远端，自愈逻辑已就位。
            float ttl = DragonIceBlockerRules.TtlSeconds;
            float netExpire = zdo.GetFloat(DragonIceBlockerRuntime.ZdoExpireNetKey, 0f);
            _expireAtNet = netExpire > 0f ? netExpire : (SoulRing.NetNow() + ttl);
            float remain = Math.Max(0f, _expireAtNet - SoulRing.NetNow());
            _expireAtLocal = Time.time + (remain > 0f ? remain : ttl);
        }

        void Update()
        {
            if (_destroying) return;

            if (_nview == null || !_nview.IsValid())
            {
                if (Time.time >= _expireAtLocal)
                {
                    _destroying = true;
                    // 联网面已失效时也走安全销毁（防僵尸 ZDO），与障碍/召唤同口径
                    ZNetDestroyUtil.SafeDestroyZNet(gameObject);
                }
                return;
            }

            ZDO zdo = _nview.GetZDO();
            if (zdo != null && zdo.Persistent)
            {
                zdo.Persistent = false;   // 存档残留防线：任何路径翻回持久都立即压回
            }

            if (!_nview.IsOwner()) return;

            if (Time.time >= _expireAtLocal || SoulRing.NetNow() >= _expireAtNet)
            {
                _destroying = true;
                if (DouluoPlugin.Log != null)
                {
                    DouluoPlugin.Log.LogInfo("[IceBlocker] 到期自毁 age=" + (Time.time - _spawnedAt).ToString("0.0") + "s");
                }
                _nview.Destroy();
            }
        }

        /// <summary>提前收场（超上限淘汰 / 退出世界清场）：Owner 走原版销毁路由，非 Owner 走安全销毁兜底。</summary>
        public void ForceDestroy()
        {
            if (_destroying) return;
            _destroying = true;
            if (_nview != null && _nview.IsValid() && _nview.IsOwner())
            {
                _nview.Destroy();
                return;
            }
            ZNetDestroyUtil.SafeDestroyZNet(gameObject);
        }

        /// <summary>
        /// 自注销（三审 V6，照 <c>DdBossSummonUnit.OnDestroy</c> 范式）：登记表必须随实例销毁清表，
        /// 否则一轮轮施放后表里堆满假 null 条目（上限淘汰会先白淘汰它们，实际存活数不降）。
        /// 同时摘回 Destructible 回调（不摘会留一个指向已销毁组件的委托）。
        /// </summary>
        void OnDestroy()
        {
            if (_destructibleHooked && _destructible != null)
            {
                _destructible.m_onDestroyed -= OnBrokenByDamage;
            }
            _destructibleHooked = false;
            DragonIceBlockerRuntime.UnregisterBlocker(this);
        }
    }
}
