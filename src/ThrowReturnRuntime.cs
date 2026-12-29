using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    /// <summary>
    /// B 波 · T（投掷回手 + 矛落点传送）**运行时账本**。
    ///
    /// <para><b>它做的事只有三件</b>：①`Projectile.Setup` 时刻判断这一发要不要接管（门控见
    /// <see cref="ThrowReturnRules.ShouldArm"/>），接管则把 <c>m_spawnItem</c> 摘空并持有原件；
    /// ②`Projectile.OnHit` 时刻记下落点（飞雷神用，30s）+ 起 0.35s 回手闹钟；③<see cref="Tick"/>
    /// 每帧结算「到点 / 超时 / 弹体没了」三种回包时机。</para>
    ///
    /// <para><b>为什么必须把 <c>m_spawnItem</c> 摘空</b>（反编译为据）：<c>Projectile.Setup</c> :442-445
    /// 在 <c>m_respawnItemOnHit</c> 为真时把原件挂到 <c>m_spawnItem</c>；命中后 <c>SpawnOnHit</c> :843-846
    /// 调 <c>ItemDrop.DropItem(m_spawnItem, 1, pos, rot)</c>，而 <c>ItemDrop.DropItem</c>
    /// 会 <b>Clone</b> 一份 ItemData 掉在地上。也就是说：原件永远在弹体手里，地上那份只是副本。
    /// 我们把它摘空 ⇒ 原版 <c>SpawnOnHit</c> 的两处判空（:687 的条件式、:843 的取值）一起跳过，
    /// 地面**不产生副本**，而原件（品质/耐久/词条逐位不变）由本账本还给玩家。</para>
    ///
    /// <para><b>零 RPC / 零 ZDO / 零 cfg</b>（规格 §5.4）：落点与待回包件都是**本机状态**，
    /// 传送本身也是本地动作；队友看到的只是「他的矛没掉在地上」（他们那边本来也收不到我们的 Projectile，
    /// <c>OnHit</c> 跑在 owner 端的 <c>FixedUpdate</c> 里）。他只处理 <see cref="Player.m_localPlayer"/>
    /// 自己投的那一发 ⇒ 队友/敌人投掷零影响（T6）。</para>
    /// </summary>
    public static class ThrowReturnRuntime
    {
        /// <summary>一次投掷的账本条目。<see cref="Item"/> 为 null ⇒ 只记落点（门控关闭或原版本来就不掉物）。</summary>
        private sealed class Flight
        {
            public Projectile Projectile;
            public ItemDrop.ItemData Item;
            public float FlightStartedAt;
            public bool HasHit;
            public float ReturnAt;
        }

        // 同时在飞的投掷件：正常 0~2 条（矛一次一把、命中 0.35s 后就摘掉），容量给 4 足够且零扩容。
        private static readonly List<Flight> s_flights = new List<Flight>(4);

        // 落点单槽（规格 T4）：**最新一次投掷覆盖旧的**——飞雷神要的是「我刚扔出去那把矛在哪」，
        // 不是历史清单；做成多槽会让「最近的」与「最早的」在语义上打架。
        private static bool s_hasMark;
        private static Vector3 s_markPoint;
        private static float s_markAt;

        // 探针（只读；端内回归与报告取数用，零行为影响）。
        public static int PendingFlights { get { return s_flights.Count; } }
        public static bool HasMark { get { return s_hasMark; } }
        public static int ReturnedTotal { get; private set; }
        public static int DroppedTotal { get; private set; }
        public static int FallbackTotal { get; private set; }

        // ============================================================================================
        // ① Setup：接管 / 只记落点 / 完全不碰（三选一，判据全在 Core）
        // ============================================================================================

        /// <summary>
        /// <c>Projectile.Setup</c> Postfix 的落地口（宿主只做反射取数与字段写入）。
        /// 参数取目标方法的**命名参数** <c>owner</c> / <c>item</c>：<c>m_owner</c> 是 private，
        /// 且 Setup 里刚赋完值的那一刻参数就是真值，比事后读字段更可靠。
        /// </summary>
        public static void OnProjectileSetup(Projectile projectile, Character owner, ItemDrop.ItemData item)
        {
            if (projectile == null) return;

            Player local = Player.m_localPlayer;
            bool localOwner = local != null && owner != null && owner == local;
            // 天然白名单：只有「原版会为它掉一把」的投掷件才有原件可接管（矛系 m_respawnItemOnHit=1）。
            bool vanillaWouldDrop = projectile.m_spawnItem != null;
            bool modEnabled = DouluoPlugin.CfgEnabled != null && DouluoPlugin.CfgEnabled.Value;
            if (!ThrowReturnRules.ShouldTrackMark(modEnabled, localOwner, vanillaWouldDrop)) return;
            if (item == null) return;

            // 门控（规格拍板 #12 选项 b）：只有 W04_A04a 开着才把「掉地上一把」改成「飞回背包」。
            // 关着也照样登记 ⇒ 落点仍可用（飞雷神与回手是两件事，见 ThrowReturnRules.ShouldArm 注释）。
            bool gateOn = SkillToggleRuntime.IsActive(owner.GetInstanceID(), ThrowReturnRules.GatingSkillId);
            bool armed = ThrowReturnRules.ShouldArm(modEnabled, localOwner, gateOn, vanillaWouldDrop);

            ItemDrop.ItemData carried = null;
            if (armed)
            {
                carried = projectile.m_spawnItem;
                // 摘空的唯一目的：让原版 SpawnOnHit 的两处判空一起跳过（地面不出现副本），
                // 同时原件仍活在本账本里。**这一行是整个回手的支点**，删掉就是「复制一把矛」。
                projectile.m_spawnItem = null;
            }

            s_flights.Add(new Flight
            {
                Projectile = projectile,
                Item = carried,
                FlightStartedAt = Time.time,
                HasHit = false,
                ReturnAt = 0f
            });
        }

        // ============================================================================================
        // ② OnHit：记落点 + 起闹钟
        // ============================================================================================

        /// <summary>
        /// <c>Projectile.OnHit</c> Prefix 的落地口。<c>hitPoint</c> 就是落点（水域命中传的是水面高度）。
        /// 为什么要 Prefix：命中后原版把 <c>m_ttl</c> 压成 <c>m_stayTTL</c>（1s）并在 1s 后销毁弹体，
        /// 0.35s 的回手闹钟必须在这一次调用里就起算，晚了就没得取。
        /// </summary>
        public static void OnProjectileHit(Projectile projectile, Vector3 hitPoint)
        {
            if (projectile == null) return;
            for (int i = 0; i < s_flights.Count; i++)
            {
                Flight flight = s_flights[i];
                if (!ReferenceEquals(flight.Projectile, projectile)) continue;
                flight.HasHit = true;
                flight.ReturnAt = Time.time + ThrowReturnRules.ReturnDelaySeconds;
                // T4：落点保留 30s（有效期判据在 Core.IsMarkFresh，这里只落时间戳）。
                s_hasMark = true;
                s_markPoint = hitPoint;
                s_markAt = Time.time;
                return;
            }
        }

        // ============================================================================================
        // ③ Tick：结算回包
        // ============================================================================================

        /// <summary>
        /// 每帧结算（挂 <c>DouluoPlugin.Update</c>，无账本时首行早退 ⇒ 零开销）。
        /// 倒序遍历：回包会摘条目，正序会跳项。
        /// </summary>
        public static void Tick()
        {
            if (s_flights.Count == 0) return;
            float now = Time.time;
            for (int i = s_flights.Count - 1; i >= 0; i--)
            {
                Flight flight = s_flights[i];
                bool alive = flight.Projectile != null;

                if (flight.Item == null)
                {
                    // 只记落点的条目：弹体没了 / 飞满 8s 就再没有信息价值，摘掉防账本越攒越长。
                    if (!alive || now - flight.FlightStartedAt >= ThrowReturnRules.MaxFlightSeconds)
                    {
                        s_flights.RemoveAt(i);
                    }
                    continue;
                }

                ThrowReturnTrigger trigger = ThrowReturnRules.Decide(
                    alive, flight.HasHit, flight.ReturnAt, flight.FlightStartedAt, now);
                if (trigger == ThrowReturnTrigger.None) continue;

                if (trigger != ThrowReturnTrigger.HitDelayElapsed) FallbackTotal++;
                ReturnOne(flight, trigger);
                s_flights.RemoveAt(i);
            }
        }

        /// <summary>把一件投掷物还给玩家；还不了就落在脚下（T5：绝不吞）。</summary>
        private static void ReturnOne(Flight flight, ThrowReturnTrigger trigger)
        {
            ItemDrop.ItemData item = flight.Item;
            if (item == null)
            {
                DestroyProjectile(flight.Projectile);
                return;
            }

            Player player = Player.m_localPlayer;
            bool returned = false;
            if (player != null && !player.IsDead())
            {
                Inventory inventory = player.GetInventory();
                // 防御：同一实例已经在背包里（叠放型投掷件被 ConsumeItem 只减栈、没真离手）⇒ 不再加一份，
                // 否则一次投掷变两把。矛系堆叠上限 1 走不到这里，但账本不能只对今天的预制体成立。
                if (inventory != null && !inventory.ContainsItem(item))
                {
                    returned = inventory.AddItem(item);
                }
            }

            if (returned)
            {
                ReturnedTotal++;
            }
            else
            {
                Vector3 dropAt = player != null
                    ? player.transform.position
                    : (flight.Projectile != null ? flight.Projectile.transform.position : Vector3.zero);
                try
                {
                    ItemDrop.DropItem(item, 1, dropAt, Quaternion.identity);
                    DroppedTotal++;
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] 投掷回手：背包满且就地掉落失败，武器可能丢失（" + trigger + "）：" + e.Message);
                }
            }

            DestroyProjectile(flight.Projectile);
        }

        /// <summary>销毁已经交回武器的弹体（原地留着只会再插 0.65s 然后自己消失）。</summary>
        private static void DestroyProjectile(Projectile projectile)
        {
            if (projectile == null) return;
            try
            {
                if (ZNetScene.instance != null) ZNetScene.instance.Destroy(projectile.gameObject);
                else UnityEngine.Object.Destroy(projectile.gameObject);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] 投掷回手：弹体销毁失败（无行为影响，原版 TTL 会兜底）：" + e.Message);
            }
        }

        // ============================================================================================
        // ④ 落点消费（飞雷神 destination_mode=to_throw_mark）
        // ============================================================================================

        /// <summary>
        /// 取走落点（**取后即清**）：一发飞雷神只吃一个标记，否则同一次投掷可以反复瞬移。
        /// 返回 false ⇒ 30s 内没有落点（或已被取走），调用方回落瞄准点并提示。
        /// </summary>
        public static bool TryConsumeMark(out Vector3 position)
        {
            position = s_markPoint;
            float now = Time.time;
            if (!ThrowReturnRules.IsMarkFresh(s_hasMark, s_markAt, now))
            {
                s_hasMark = false;
                return false;
            }
            s_hasMark = false;
            return true;
        }

        // ============================================================================================
        // ⑤ 清场（退世界 / 换角）
        // ============================================================================================

        /// <summary>
        /// 退世界 / 重生的确定性清场口（挂 <c>SkillSpecialHooks.ResetOnExitWorld</c>）。
        /// **必须先把待回包的件还回去**：原件已经从背包摘出来了（<c>m_spawnItem</c> 也摘空了），
        /// 直接清账本 = 玩家白白损失一把矛。还不了才记日志放弃。
        /// </summary>
        public static void ClearAll()
        {
            for (int i = 0; i < s_flights.Count; i++)
            {
                ItemDrop.ItemData item = s_flights[i].Item;
                if (item == null) continue;
                try
                {
                    Player player = Player.m_localPlayer;
                    Inventory inventory = player != null ? player.GetInventory() : null;
                    if (inventory != null && !inventory.ContainsItem(item) && inventory.AddItem(item)) continue;
                    if (player != null) ItemDrop.DropItem(item, 1, player.transform.position, Quaternion.identity);
                    else if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] 投掷回手：退世界时玩家已不可用，一件投掷武器随账本清空（无法归还）");
                }
                catch (Exception e)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] 投掷回手：退世界归还失败：" + e.Message);
                }
            }
            s_flights.Clear();
            s_hasMark = false;
            s_markPoint = Vector3.zero;
            s_markAt = 0f;
        }

    }

    // ================================================================================================
    // Harmony 接线（两处，各 1 处；签名取反编译实参名）
    // ================================================================================================

    /// <summary>`Projectile.Setup(Character owner, Vector3 velocity, float hitNoise, HitData hitData, ItemDrop.ItemData item, ItemDrop.ItemData ammo)` 的 Postfix。</summary>
    [HarmonyPatch(typeof(Projectile), "Setup")]
    public static class PatchThrowReturnProjectileSetup
    {
        static void Postfix(Projectile __instance, Character owner, ItemDrop.ItemData item)
        {
            try
            {
                ThrowReturnRuntime.OnProjectileSetup(__instance, owner, item);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] setup failed: " + e.Message);
            }
        }
    }

    /// <summary>`Projectile.OnHit(Collider collider, Vector3 hitPoint, bool water, Vector3 normal)` 的 Prefix。</summary>
    [HarmonyPatch(typeof(Projectile), "OnHit")]
    public static class PatchThrowReturnProjectileOnHit
    {
        static void Prefix(Projectile __instance, Vector3 hitPoint)
        {
            try
            {
                ThrowReturnRuntime.OnProjectileHit(__instance, hitPoint);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[ThrowReturn] onhit failed: " + e.Message);
            }
        }
    }
}
