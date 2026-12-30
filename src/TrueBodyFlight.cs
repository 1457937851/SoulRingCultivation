using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DouluoDalu
{
    // ============================================================================================
    // M8 真身自由飞行（波次 m8-truebodyflight 片 1）：宿主层挂载 / 状态机 / 反射读写。
    //
    // 通道（简报 §2.1，拍板 1）：借原版飞行通道 —— 只写 Character 的 m_flying / m_fly* / m_moveDir，
    // 让原版 UpdateFlying 自己算速度、管重力、管动画、管同步。**不**替换 UpdateFlying、**不**自建速度、
    // **不**用 m_debugFly（白送免伤 + AI 无视 + 睡怪不醒）。
    //
    // 挂载点为什么是 Character.UpdateMotion（private，按名 patch，Prefix 返回 void 不跳过原版）：
    // 它是 `IsSwimming / m_flying / else` 分流判定的**上游**，同一物理 tick 内先写 m_flying 再分流
    // → 同 tick 确定生效（没有「MonoBehaviour.Update 写字段 → 下一物理 tick 才生效」的延迟）；
    // 而且 Player.SetControls 每 tick 会把 m_moveDir 的 Y 抹掉，只有紧贴 UpdateMotion 之前写才抢得到。
    //
    // 摔伤（简报 §2.2）：飞行免摔是「UpdateFlying 每 tick 把 m_maxAirAltitude 钉在当前 y」的副作用，
    // 不是真免伤。所以退出飞行必须经「降落中」缓冲：每 tick 反射钉 m_maxAirAltitude 直到 IsOnGround()，
    // 落地时 m_maxAirAltitude - y ≈ 0 → 零摔伤。禁在飞行中直接切回未飞。
    // 「本 tick 要不要钉」由 Core 纯函数 ShouldPinMaxAirAltitude(Descending, onGround) 单源裁决（片 1.1 修正 5）：
    // 片 1 把这条调用写在宿主层时，红队删掉 TickDescending 里的调用 39 项测试全绿 —— 本波唯一的安全承诺
    // 零自动化保护。现已下沉并在本文件真实调用（不是「写了没人调」）。
    //
    // 生命周期（简报 §2.7）：SkillSystem.TrueBody 进身 → Mount；EndTrueBody 收尾 → Unmount。
    // Unmount **不**再无条件拆 registry（片 1.1 修正 1「孤儿降落」）：真身结束时人可能正在 60m 高空，
    // 拆掉 registry 就等于把基准钉死在撤离高度 → 落地 Clamp01((50-4)/16)*100 = 100 点满摔伤
    //（同帧 EndTrueBody 又已撤掉 50% 滑翔摔伤减免），尘第一次试飞等真身超时就会撞上。
    // 三路出口由 Core 纯函数 ResolveUnmountOutcome(mode) 裁决，宿主层只照表执行：
    //   Flying → 置 Descending + Orphaned（保留 registry，继续钉基准）；Descending → 只补 Orphaned；
    //   None → 照旧移除。孤儿降落在 Tick 里**先于**一切真身态判定短路（真身结束后 GatesPass 恒假，
    // 走通用守卫会把降落就地打死在半空），唯一出口是「玩家死了 → 移除」；落地后移除 registry
    // 且**不**重挂滑翔（EndTrueBody 已 TrueBodyGlide.Unmount 过，重挂 = 挂出没有真身的滑翔控制器）。
    //
    // 片 1.1 修正清单（红队复检）：① 孤儿降落；② ForceExit 出口补挂滑翔（否则「起飞 → 落水 → 强退」
    // 之后滑翔永久消失直到下次真身）；③ UI 输入让权面对齐原版 PlayerController.TakeInput；
    // ④ Prefix 排除角色调试飞行 IsDebugFlying（不污染 UpdateDebugFly，也保住 Shift）；⑤ 安全承诺下沉纯函数；
    // ⑥ Descending 允许飞行键打断起飞（防 IsOnGround 判据坏掉后永久卡在降落态）。
    //
    // 片 1.2 修正清单（聚焦复检）：A ForceExit 加 Mode 跳变守卫（否则飞行中入水时每物理 tick 重建滑翔控制器）；
    // B 闸门失败的空中判据改为 Mode != None + Core 纯函数 ShouldEnterOrphanOnGateFailure（禁用 IsOnGround，
    // 它含 m_body.IsSleeping 分支，悬停时会给假「贴地」→ 真身到期仍摔死）；C dd_trueinput/dd_fly 补 y=/hp=
    // （端内验零摔伤的客观依据）；D 孤儿降落途中落水即交还 registry（否则我们钉基准会吞掉 UpdateSwimming 的
    // m_onLand 落水回调）；E UI 让权补 Minimap.InTextInput，并改正 freefly/F5 与 Hud 省略理由三处注释。
    //
    // 互斥（简报 §6.7）：飞行态期间卸下滑翔控制器（TrueBodyGlide.Unmount），落地回 None 时重挂 ——
    // 滑翔会钳 vel.y=-2.2 / 水平封顶 8，与 UpdateFlying 抢速度，两个控制器绝不能同时活。
    //
    // 入水（简报 §2.1 守卫 5 vs §2.3 状态机：两处表述不一致，本波取 §2.1 = 强退）：
    // 反编译核实 UpdateSwimming 自己就把 m_maxAirAltitude 复位到当前 y（Character.cs:1493），
    // 所以入水不需要我们再钉基准（§2.3「降落中」的唯一作用就是钉基准）——选强退少一个悬挂态，
    // 避免「在深水里一直停在 Descending、不上岸就再也切不回去」这种死态。
    // ============================================================================================

    /// <summary>真身自由飞行的挂载 / 切换 / 探针（纯静态，TrueBody 与 EndTrueBody 驱动）。</summary>
    public static class TrueBodyFlight
    {
        /// <summary>单个玩家的飞行运行时态（绝不写 ZDO / 存档，纯本地演出）。</summary>
        private sealed class FlightState
        {
            public Player Player;                          // 反查用（Player 销毁即视为失效）
            public string SoulId = "";                     // 进身快照的武魂 id（防切魂 / 洗练漂移）
            public TrueBodyFlyMode Mode = TrueBodyFlyMode.None;
            public float LastPoweredAt;                    // 最近一次动力输入（W/S）的时刻，驱动松手悬停计时
            /// <summary>
            /// 孤儿降落（修正 1）：真身已经结束 / 已被 EndTrueBody 收尾，但玩家还挂在空中，
            /// 本状态唯一义务是把 m_maxAirAltitude 一路钉到落地。
            /// 置位后：不再重复真身态/武魂态检查（它们恒假），不可再起飞，落地即交还 registry。
            /// </summary>
            public bool Orphaned;
            /// <summary>
            /// 进入 Descending 后经过的物理 tick 数（片 4 任务 0 第③层）：落地判定必须 ≥ MinDescendTicks。
            /// 进缓冲时归零，TickDescending 判定后自增。
            /// </summary>
            public int DescendTicks;
        }

        private static readonly Dictionary<int, FlightState> s_states = new Dictionary<int, FlightState>();

        // 反射缓存（照 SkillChannelRoot.cs:24 / TrueBodyTraversal.cs:66 范式：静态懒加载一次，命中后零开销）
        private static readonly FieldInfo MoveDirField = typeof(Character).GetField(
            "m_moveDir", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo MaxAirAltitudeField = CharacterAirAltitude.Field;
        // 片 4 任务 0：m_body 是 protected Rigidbody（反编译 Character.cs:340），飞行的「安全降落」需要它 ——
        // 悬停时刚体会睡着，原版 IsOnGround() 在 m_lastGroundTouch >= 0.2 时直接返回 m_body.IsSleeping()，
        // 入降那一 tick 就会假「贴地」。降之前必须把它叫醒。
        private static readonly FieldInfo BodyField = typeof(Character).GetField(
            "m_body", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>反射缺字段告警去重旗（同一次会话只打一次 Warning）。</summary>
        private static bool s_reflectionWarned;

        /// <summary>
        /// 已挂载玩家数。UpdateMotion Prefix 的首行快速短路靠它（平时没人飞行 = 零字典查找、零反射）；
        /// 直接读字典计数而不另设 int 计数器 —— 单源，杜绝「计数器与字典不同步」这类经典漂移。
        /// </summary>
        public static int ActiveCount { get { return s_states.Count; } }

        // ---------- 生命周期 ----------

        /// <summary>
        /// 进身时挂载（仅 6 只翼兽 —— S07 青焰龙王 2026-12-03 因单侧翅膀移除，真源 = TrueBodyInputRules.CanFly；非可飞武魂内部守卫为空操作 + 卸旧，先卸防重复）。
        /// 紧邻 TrueBodyGlide.Mount 调用（SkillSystem.TrueBody），两者各自管各自的状态，互不覆盖。
        /// </summary>
        public static void Mount(Player player, string soulId)
        {
            if (player == null) return;
            if (!TrueBodyInputRules.CanFly(soulId))
            {
                Unmount(player); // 切魂由可飞 → 不可飞：确保不残留（照 TrueBodyGlide.Mount 的守卫范式）
                return;
            }
            WarnIfReflectionMissing();

            int id = player.GetInstanceID();
            FlightState existing;
            if (s_states.TryGetValue(id, out existing) && existing.Player != null
                && existing.Orphaned && TrueBodyFlightRules.IsDescending(existing.Mode))
            {
                // 上一轮真身留下的「孤儿降落」还没落地（真身 CD 短于下落时间时会撞上）：
                // 绝不能用一份新手态把它盖掉 —— 盖掉就等于把基准停在撤离高度，人立刻按原版结算成满摔伤。
                // 复用同一份状态：撤下 Orphaned、换武魂快照，Mode 留在 Descending；
                // 玩家要么一路钉基准落地回 None（落地时重挂滑翔），要么按飞行键直接打断起飞（Toggle 的 Descending 分支）。
                existing.Orphaned = false;
                existing.SoulId = soulId ?? "";
                existing.LastPoweredAt = Time.time;
                // 互斥红线：本状态仍是 Descending（KeepsGlideMounted=false），而 SkillSystem 刚刚已调过
                // TrueBodyGlide.Mount —— 这里必须把滑翔再卸一次，否则滑翔控制器会与本态并存，
                // 把 vel.y 钳到 -2.2（不致命但与单源判定相背）。落地时 TickDescending 会按 None 重新挂回。
                // 片 4 任务 6：改走 SyncGlideMount 而不内联 TrueBodyGlide.Unmount。此处 Mode 必然是
                // Descending（分支条件就是 IsDescending），KeepsGlideMounted(Descending) = false
                // ⇒ 行为完全等价；好处是「挂/卸真源」只剩 KeepsGlideMounted 一处，将来改互斥口径不会与这里漂移。
                SyncGlideMount(player, existing);
                return;
            }

            Unmount(player); // 先卸旧，防重复挂载叠状态
            var st = new FlightState
            {
                Player = player,
                SoulId = soulId ?? "",
                Mode = TrueBodyFlyMode.None,
                LastPoweredAt = Time.time
            };
            s_states[id] = st;
        }

        /// <summary>
        /// 收尾 / 切魂 / 退世界统一卸载。**不再无条件拆 registry**（修正 1「孤儿降落」）：
        /// 真身结束时人可能正在高空，拆掉 registry = 基准停在撤离高度 = 落地满摔伤。
        /// 三路出口按 Core 纯函数 <see cref="TrueBodyFlightRules.ResolveUnmountOutcome"/> 裁决：
        /// Flying → Descending + Orphaned（保留）；Descending → 只补 Orphaned（保留）；None → 正常移除。
        /// 无论哪一路，try/finally 都保证 m_flying=false 写入 + registry 结局确定（抛异常也不会漏收尾）。
        /// </summary>
        public static void Unmount(Player player)
        {
            if (player == null) return;
            int id = player.GetInstanceID();
            FlightState st;
            if (!s_states.TryGetValue(id, out st))
            {
                // 未挂载（例如切到不可飞武魂 / 重复收尾）：仍然保证不残留飞行态。
                WriteFlyingFalse(player, "unmount (not mounted)");
                return;
            }

            TrueBodyUnmountOutcome outcome = TrueBodyFlightRules.ResolveUnmountOutcome(st.Mode);
            try
            {
                if (outcome == TrueBodyUnmountOutcome.RemoveRegistry)
                {
                    st.Mode = TrueBodyFlyMode.None;
                    WriteFlyingFalse(player, "unmount");
                }
                else
                {
                    // 修正 1 灵魂所在：**不从 registry 移除**。真身结束了，但还要每 tick 钉 m_maxAirAltitude 直到落地。
                    st.Orphaned = true;
                    st.Mode = TrueBodyFlyMode.Descending;
                    // 片 4 任务 0：这也是一条「进入 Descending」的路径（真身到期 / 死亡 / 切魂的收尾），
                    // 与 EnterDescending 同款防护：先唤醒刚体（真身到期正是「悬停睡着」最常见的触发场景，
                    // 漏这一路等于修复无效），再把 tick 计数归零（重新给 MinDescendTicks 个物理 tick）。
                    WakeBody(player);
                    st.DescendTicks = 0;
                    st.LastPoweredAt = Time.time; // 本态不再读它，顺手归一，避免陈旧值在重用路径上溢出
                    WriteFlyingFalse(player, "unmount -> orphan descending");
                }
            }
            finally
            {
                // 唯一允许保留 registry 的两条路（Flying→孤儿降落、Descending→继续降落）直接读纯函数结果，
                // 不用可变局部变量保存结论 —— 中途抛异常也不会误删或误留。
                if (outcome == TrueBodyUnmountOutcome.RemoveRegistry) s_states.Remove(id);
            }
        }

        /// <summary>
        /// 强制退出飞行态（死亡 / 入水 / 翻滚 / 真身窗口掉线）：清态 + 写 m_flying=false。
        /// **不是**真身收尾路径（真身收尾走 <see cref="Unmount"/>，它有自己的三路裁决）：
        /// 本方法是「飞行中被环境打断」的第三条出口，TakeOff 当时已把滑翔卸下，所以末尾必须按
        /// KeepsGlideMounted(None)==true 重挂回去（修正 2）—— 否则玩家「起飞 → 入水 → 强退」之后
        /// 滑翔永久消失直到下次真身，白白削弱已上线功能。
        /// 死亡时不重挂（不在尸体上造控制器；EndTrueBody 会自己 TrueBodyGlide.Unmount）。
        /// </summary>
        public static void ForceExit(Player player)
        {
            if (player == null) return;
            int id = player.GetInstanceID();
            FlightState st;
            bool mounted = s_states.TryGetValue(id, out st);
            TrueBodyFlyMode prev = mounted ? st.Mode : TrueBodyFlyMode.None;
            if (mounted) st.Mode = TrueBodyFlyMode.None;
            WriteFlyingFalse(player, "force exit");
            // 跳变守卫（片 1.2 修正 A）：本方法在「飞行中入水」时**每个物理 tick 都会被执行**
            //（Tick 的 GatesPass 因 swimming 恒假 → ForceExit → Mode 已置 None，下一 tick 依旧失败 → 又进来），
            // 而 TrueBodyGlide.Mount 内部是「先 Unmount 再 new GameObject」—— 无守卫就是 50 次/秒
            // Destroy + new + AddComponent，最长持续整个真身时长（默认 300s ≈ 15000 个对象）。
            // 所以只有「进入前 Mode 不是 None」（= 这一次确实是从飞行/降落被打断）才补挂；重复调用自动空转。
            // 不要改成拆 registry —— 游泳退出后玩家还得能再次起飞。
            if (mounted && prev != TrueBodyFlyMode.None && !player.IsDead()) SyncGlideMount(player, st);
        }

        /// <summary>退世界 / 重生兜底（SkillSystem.ResetOnExitWorld 调用）：清空 registry，防跨档泄漏。
        /// 玩家对象本身随场景销毁，m_flying 由对象一起消失；这里只写一次字段兜底 + 清静态账本。
        /// 刻意不走 ForceExit：退世界时不许再往场里造滑翔控制器（对象正在销毁，白造一个立刻 NRE 的组件）。</summary>
        public static void ResetOnExitWorld(Player player)
        {
            if (player != null) WriteFlyingFalse(player, "reset on exit world");
            s_states.Clear();
        }

        /// <summary>写 m_flying=false（m_flying 是 public 字段，理论上不抛；保留 try 是照既有范式：
        /// 异常只记警告、绝不阻断收尾——否则一个字段写失败会把整个 registry 留在半空）。</summary>
        private static void WriteFlyingFalse(Player player, string why)
        {
            try
            {
                bool wasFlying = player.m_flying;
                player.m_flying = false;
                // A01（联机飞行镜像）：降落/收尾边沿立即把飞行位写进玩家 ZDO（与起飞边沿成对）。
                if (wasFlying) CoopSyncManager.WriteLocalFlyingVisual(player);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[Flight] write m_flying=false failed (" + why + "): " + e.Message);
            }
        }

        // ---------- 切换（键位 / dd_fly 共用） ----------

        /// <summary>
        /// 切换飞行态（键位语义，简报 §2.3）：
        /// None → 起飞；Flying → 降落（进缓冲，不直接落地）；Descending（真身还在）→ 打断降落重新起飞（修正 6）；孤儿降落 → 拒绝。
        /// 修正 6（采纳红队 A-1）：片 1 初版在 Descending 一律忽略，一旦 IsOnGround() 判据坏掉
        /// （刚体睡眠误判 / 卡几何 / 反射失败），玩家会永久停在 Descending，只剩 dd_fly on 能救。
        /// 现在真身还在时允许按飞行键打断降落重新起飞（TakeOff 会把 Mode 置 Flying，缓冲随之作废）；
        /// 连点抖动不必担心：起飞后立刻再按 = 主动降落，是正常操作。
        /// </summary>
        public static bool Toggle(Player player)
        {
            FlightState st;
            if (!TryGetState(player, out st)) return false;
            if (st.Mode == TrueBodyFlyMode.None) return TakeOff(player);
            if (st.Mode == TrueBodyFlyMode.Flying) return Land(player);
            // Descending（修正 6）：真身还在 → 清缓冲直接起飞（TakeOff 会把 Mode 置 Flying，降落缓冲随之作废）；
            // 孤儿降落（真身已结束）不得再飞 —— 否则挂出无真身飞行态，见 TakeOff 的同名守卫。
            if (st.Orphaned) return false;
            return TakeOff(player);
        }

        /// <summary>显式起飞（dd_fly on）：降落中也可打断（先清 Descending 再起飞）。门禁不过则返回 false。
        /// 孤儿降落不可起飞（修正 1）：真身已结束，飞起来就是无真身飞行，而且这个态的职责只是把基准钉到落地。</summary>
        public static bool TakeOff(Player player)
        {
            FlightState st;
            if (!TryGetState(player, out st)) return false;
            if (st.Orphaned) return false;
            if (st.Mode == TrueBodyFlyMode.Flying) return true;
            // 片 4 任务 1：没有「钉基准 / 唤刚体」能力时一律不许起飞。
            // 缺 m_maxAirAltitude ⇒ 降落缓冲退化为普通坠落（会摔伤）；缺 m_body ⇒ 无法 WakeUp，
            // 悬停睡眠假落地会绕过 tick 门槛。两个 FieldInfo 都是类型级一次性静态值（不会中途变好），
            // 所以正确处置是把最坏结局从「摔死」降为「飞不了」，而不是运行时找替代字段。
            // dd_fly on / 飞行键都走本方法 ⇒ 失败时 ok=false 直接回显，不另加 reason 字段。
            if (!CanGuaranteeSafeExit())
            {
                WarnIfReflectionMissing();
                return false;
            }
            if (!GatesPass(player, st)) return false;
            st.Mode = TrueBodyFlyMode.Flying;
            st.LastPoweredAt = Time.time; // 起飞瞬间重置悬停计时：先给满 3 秒悬停，不会一起飞就缓降
            SyncGlideMount(player, st);   // 互斥：飞行态期间滑翔控制器必须让位（两者都要写垂直速度）
            return true;
        }

        /// <summary>显式降落（dd_fly off / 再按飞行键）：进「降落中」缓冲，绝不直接从半空落地。</summary>
        public static bool Land(Player player)
        {
            FlightState st;
            if (!TryGetState(player, out st)) return false;
            if (st.Mode != TrueBodyFlyMode.Flying) return false;
            EnterDescending(player, st);
            return true;
        }

        // ---------- 只读探针（dd_trueinput / dd_fly / BossMechanicRuntime 消费） ----------

        /// <summary>是否正在飞行（供 S04 拍翼悬停短路与端内探针）。</summary>
        public static bool IsFlying(Player player)
        {
            FlightState st;
            return TryGetState(player, out st) && TrueBodyFlightRules.IsFlying(st.Mode);
        }

        /// <summary>本地玩家是否已挂载飞行态（= 正处于可飞真身内；dd_fly / 端内探针消费）。</summary>
        public static bool IsMounted(Player player)
        {
            FlightState st;
            return TryGetState(player, out st);
        }

        /// <summary>当前飞行态（未挂载 = <see cref="TrueBodyFlyMode.None"/>）。</summary>
        public static TrueBodyFlyMode ModeOf(Player player)
        {
            FlightState st;
            return TryGetState(player, out st) ? st.Mode : TrueBodyFlyMode.None;
        }

        /// <summary>是否处于「孤儿降落」（真身已结束、仍在空中钉基准）：dd_trueinput / dd_fly 端内探针消费。</summary>
        public static bool IsOrphaned(Player player)
        {
            FlightState st;
            return TryGetState(player, out st) && st.Orphaned;
        }

        /// <summary>反射读 m_maxAirAltitude（只读探针：降落缓冲是否在钉基准，端内可直读）。失败返回 NaN（如实暴露，不假装 0）。</summary>
        public static float MaxAirAltitude(Player player)
        {
            return CharacterAirAltitude.Read(player);
        }

        // ---------- 每物理 tick 执行体（PatchTrueBodyFlightMotion 调用） ----------

        /// <summary>
        /// UpdateMotion Prefix 的执行体（只在本地玩家身上、且已挂载时被调用）。
        /// 守卫顺序按「从快到慢」：自毁兜底 → 准入 → 分态写字段。
        /// </summary>
        internal static void Tick(Player player)
        {
            FlightState st;
            if (!TryGetState(player, out st)) return;

            // 孤儿降落（修正 1）：真身已经结束，但人还在天上 —— 本态唯一的义务是把 m_maxAirAltitude
            // 一路钉到落地。**必须先于所有真身态判定短路**：真身结束后 GatesPass 恒假（trueActive /
            // BeastMorph.TrueActive / SkillTrueBodyState 全不在了），走下面的通用守卫会当场 ForceExit，
            // 把「半空退出零摔伤」这条承诺打回「60m 落地 100 点满摔伤」。
            // 出口只有两个：玩家死了（或对象没了）、孤儿降落途中落水 —— 都交还 registry；
            // 真身态 / 武魂态 / 翻滚一概不查（它们在孤儿态下不是「该不该活着」的判据）。
            // 不锁移动也不改速度：玩家走正常 UpdateWalking，能走能跳能游，唯一副作用是每 tick 写一个 protected 字段。
            if (st.Orphaned)
            {
                if (player == null || player.IsDead())
                {
                    // TryGetState 已过滤掉 null；这里保留 null 判定是「最后一道兜底」，不指望它真跑到。
                    if (player != null) s_states.Remove(player.GetInstanceID());
                    return;
                }
                // 片 1.2 修正 D：孤儿降落途中掉进深水 → 立刻退出。
                // 原版 UpdateSwimming（Character.cs:1485-1494）自己会把 m_maxAirAltitude 复位到当前 y，
                // 并用「m_maxAirAltitude - y > 0.5」决定要不要触发 m_onLand（落水音效/回调）——
                // 我们若继续每 tick 钉基准，就把这个差值抹成 ≈0，落水回调被吞（听感上「掉水里没声」）。
                // 不钉也不会摔：水里没有摔伤，且 UpdateSwimming 每 tick 自己复位基准；
                // registry 交还后玩家上岸想再飞，得等下一次真身（本态本来也不允许起飞）。
                if (player.IsSwimming())
                {
                    s_states.Remove(player.GetInstanceID());
                    return;
                }
                TickDescending(player, st);
                return;
            }

            // 自毁兜底（照 TrueBodyTraversal.cs:88-101 范式）：死亡 / 真身窗口不在 / 切魂 → 强退。
            // 宁可少飞一秒，也绝不让真身结束后还挂着飞行态。
            if (player.IsDead())
            {
                ForceExit(player);
                return;
            }

            if (!GatesPass(player, st))
            {
                // 修正 1 的必要补充：真身态消失（窗口到期 / 切魂 / 真身克隆拆了）→ 走孤儿降落，而不是 ForceExit。
                // 竞态分析（为什么不能只靠 Unmount 里那三路）：本 Prefix 在 FixedUpdate、EndTrueBody 在 Update，
                // Unity 每帧先 FixedUpdate 后 Update —— 「真身到期的第一帧」总是本 Prefix 先看到 IsActive=false，
                // 那一刻 EndTrueBody 还没跑。若这里 ForceExit（Mode=None），紧接着的 Unmount 就落到
                // RemoveRegistry 出口，基准停在撤离高度 → 落地 100 点满摔伤，而这正是**最常见**的触发路径
                // （尘第一次试飞、真身到期），不接就等于修正 1 无效。
                //
                // 分派判据下沉到 Core 纯函数（片 1.2 修正 B），**不用 IsOnGround()**：
                // 原版 Character.IsOnGround()（Character.cs:2854-2861）在 m_lastGroundTouch >= 0.2 时返回
                // m_body.IsSleeping()，而 UpdateFlying 从不重置 m_lastGroundTouch —— 飞行中的 IsOnGround()
                // 实际等价于「刚体是否睡眠」。高空静止悬停一旦让刚体进 sleep 就被判「贴地」，
                // 拿它当空中判据 → 「上天 → 松手悬停 → 等真身到期」直接掉进 ForceExit → 100 点满摔伤。
                // 真正的空中判据是 Mode != None（上一 tick 跑过 UpdateFlying / 正在降落缓冲）。
                // （onGround 形参仅为把「它不参与判定」钉进真值表，传进去也不会影响结果。）
                //
                // 入口处不因入水/翻滚进孤儿：入水由 UpdateSwimming 自己复位基准（见 Character.cs:1485-1494），
                // 翻滚是瞬间贴地动作；已在孤儿态中途落水的出口见 Tick 的孤儿分支（片 1.2 修正 D）。
                if (TrueBodyFlightRules.ShouldEnterOrphanOnGateFailure(
                        st.Mode, player.IsSwimming(), player.InDodge(), player.IsOnGround()))
                {
                    st.Orphaned = true;
                    EnterDescending(player, st);
                    return;
                }

                // 其余强退（入水 / 翻滚 / 贴地时的真身收尾）：ForceExit 内部会在非死亡时重挂滑翔（修正 2）。
                ForceExit(player);
                return;
            }

            if (st.Mode == TrueBodyFlyMode.Flying)
            {
                TickFlying(player, st);
                return;
            }

            if (st.Mode == TrueBodyFlyMode.Descending)
            {
                TickDescending(player, st);
            }
        }

        private static void TickFlying(Player player, FlightState st)
        {
            TrueBodyFlightMove move = ResolveInput(player, st);

            // 顺序要紧：m_flying 必须在原版 UpdateMotion 分流之前写（Prefix 内即可，同 tick 生效）；
            // m_moveDir 必须紧跟在它之前写 —— Player.SetControls 每 tick 把 Y 抹掉，
            // 任何早于 SetControls 的写入都会被盖掉，唯有紧贴 UpdateMotion 这一发抢得到。
            bool wasFlying = player.m_flying;
            player.m_flying = true;
            // A01（联机飞行镜像）：起飞边沿立即把飞行位写进玩家 ZDO（不让远端等到下一个 4Hz 写拍）。
            if (!wasFlying) CoopSyncManager.WriteLocalFlyingVisual(player);
            player.m_flyTurnSpeed = TrueBodyFlightRules.FlyTurnDegPerSec;
            // 两档速度同写：Player.SetControls 每 tick 会写 m_run，而 SetControls 与本 Prefix 在
            // FixedUpdate 阶段谁先谁后不保证 —— 只写 slow 档会在「SetControls 后跑」的 tick 里
            // 被 m_run=true 带去打 m_flyFastSpeed（12 m/s 的原版默认值），出现速度跳变。
            // 同写两档 + 关竞走 = 顺序无关，恒等于裁决速度。
            player.m_flySlowSpeed = move.SpeedMps;
            player.m_flyFastSpeed = move.SpeedMps;
            player.SetRun(false);
            WriteMoveDir(player, ToVector3(move.Dir));
            // A1（飞行冲刺耗体力）：W+Shift 冲刺档按原版 Player.CheckRun 同一公式扣体力（普通飞行不扣）。
            if (TrueBodyFlightRules.IsSprinting(move)) DrainSprintStamina(player, move);
        }

        /// <summary>
        /// A1（2026-12-30 尘拍板）：飞行冲刺扣体力。逐句对应反编译 <c>Player.CheckRun</c>（见 Core <see cref="TrueBodyFlightRules.SprintStaminaPerSecond"/>）：
        /// 每秒消耗 = m_runStaminaDrain(10) × Lerp(1,0.5,跑步技能) × 装备移速修正 × 装备奔跑修正 × SE 修正 × Game.m_moveStaminaRate，
        /// 本 tick 扣量再 × <c>Time.fixedDeltaTime</c>（本补丁挂在 UpdateMotion —— 由 FixedUpdate 以 fixedDeltaTime 调）。
        /// 走 <c>player.UseStamina</c> ⇒ mod 的体力消耗折扣补丁（PatchPassiveUseStamina）同样生效，与地面跑步一致。
        /// 体力耗尽：本函数照常扣到 0；下一 tick ResolveInput 的 <c>CanSprint(..., HaveStamina())</c> 看到没体力
        /// ⇒ 冲刺档作废、回落 13 m/s 普通飞行（照原版 CheckRun「UseStamina 后 HaveStamina() 为假就停跑」）。
        /// 刻意不做：原版 CheckRun 的跑步技能升级与经验（本批只按拍板扣体力）。
        /// </summary>
        private static void DrainSprintStamina(Player player, TrueBodyFlightMove move)
        {
            float skillFactor = player.GetSkillFactor(Skills.SkillType.Run);
            float perSecond = TrueBodyFlightRules.SprintStaminaPerSecond(skillFactor,
                player.GetEquipmentMovementModifier(), player.GetEquipmentRunStaminaModifier());
            // SE 修正（原版 m_seman.ModifyRunStaminaDrain(num2, ref num2, moveDir) 必须走原版这一句，
            // 否则「湿身/缓降」等状态对奔跑体力消耗的修正会在飞行中缺席）。
            var seman = player.GetSEMan();
            if (seman != null && perSecond > 0f)
            {
                float drain = perSecond;
                seman.ModifyRunStaminaDrain(perSecond, ref drain, ToVector3(move.Dir));
                perSecond = drain > 0f ? drain : 0f;
            }
            float cost = TrueBodyFlightRules.SprintStaminaPerTick(perSecond, Game.m_moveStaminaRate, Time.fixedDeltaTime);
            if (cost > 0f) player.UseStamina(cost);
        }

        private static void TickDescending(Player player, FlightState st)
        {
            player.m_flying = false;

            // 本波唯一的安全承诺落在这两行：要不要钉基准由 Core 纯函数单源裁决（修正 5，测试与变异自证都盯它）。
            // 摔伤结算读的是 m_maxAirAltitude - position.y，只要基准一直跟着当前高度走，落地差值 ≈ 0 → 零摔伤，
            // 且不新增任何摔伤账本项。落地那一 tick 不钉（ShouldPin 的 !onGround）：此时基准是上一物理 tick 的高度，
            // 差值小于一帧落距（远低于 4m 起伤线）。
            bool onGround = player.IsOnGround();
            // 片 4 任务 0 第③层：落地判据下沉到 Core 纯函数（onGround ∧ 已过 MinDescendTicks 个物理 tick）。
            // 为什么不直接用 onGround：IsOnGround() 在 m_lastGroundTouch >= 0.2 时返回 m_body.IsSleeping()，
            // 悬停睡着 → 一入降就是假「贴地」→ 立即释放 registry、停钉基准 → 从悬停高度自由落体。
            // 主防线是 EnterDescending 里的 WakeBody；这里再卡一个 tick 门槛，避免「唤醒当 tick 就判」。
            bool finish = TrueBodyFlightRules.ShouldFinishDescending(onGround, st.DescendTicks);
            // 计数在判定之后自增：进缓冲那一 tick 计 0（尚未经过任何物理 tick）。
            st.DescendTicks++;
            if (TrueBodyFlightRules.ShouldPinMaxAirAltitude(st.Mode, onGround)) PinMaxAirAltitude(player);
            if (!finish) return;

            st.Mode = TrueBodyFlyMode.None;
            if (st.Orphaned)
            {
                // 孤儿降落的终点（修正 1）：真身早已结束，绝不能重挂滑翔 —— EndTrueBody 已调过
                // TrueBodyGlide.Unmount，重挂会挂出一个没有真身的滑翔控制器（白造 + 抢 vel.y）。
                // 落地即使命完成：直接交还 registry（与「RemoveRegistry」出口同一结局，只是晚到一步）。
                s_states.Remove(player.GetInstanceID());
                return;
            }

            // 真身还在的正常降落：把让位给飞行的滑翔控制器还回去（继续享有滑翔手感）。
            SyncGlideMount(player, st);
        }

        /// <summary>
        /// 互斥落实：按当前态挂 / 卸滑翔控制器（判定真源 = Core 的 KeepsGlideMounted，测试同锁）。
        /// 三个调用点：起飞（卸）、正常降落落地（重挂）、ForceExit（修正 2 重挂）。
        /// 真身收尾（Unmount）**不**走这里：孤儿降落两路根本不调用它，RemoveRegistry 路也不需要重挂
        /// （EndTrueBody 紧接着自己会 TrueBodyGlide.Unmount，重挂只会白造一个立刻销毁的控制器）。
        /// </summary>
        private static void SyncGlideMount(Player player, FlightState st)
        {
            if (TrueBodyFlightRules.KeepsGlideMounted(st.Mode)) TrueBodyGlide.Mount(player, st.SoulId);
            else TrueBodyGlide.Unmount(player);
        }

        /// <summary>输入 → 三维裁决（纯逻辑在 Core，这里只取输入与朝向）。</summary>
        private static TrueBodyFlightMove ResolveInput(Player player, FlightState st)
        {
            bool forward = ZInput.GetButton("Forward");
            bool backward = ZInput.GetButton("Backward");
            // A1：没体力不能冲刺（照原版 CheckRun）—— 只压冲刺档，run=false ⇒ 回落普通飞行速度，不影响起飞/前进。
            bool run = TrueBodyFlightRules.CanSprint(ZInput.GetButton("Run"), player.HaveStamina());
            float now = Time.time;

            // UI 占输入 / 引导根锁期间：交出移动权（原地悬停），判定源 = InputBlockedByUi（修正 3）。
            // - 打字：ZInput 读的是裸按键，玩家在聊天框里敲 w/s 也会被读成前进 → 边打字边飘；
            // - 菜单 / 输入框 / 自由视角 / 我方模态（修正 3）：原版 PlayerController.TakeInput 会让角色站定，
            //   而本 Prefix 在其后写回 m_moveDir → 会「开着菜单以 13~24 m/s 一路飞走」；
            // - 根锁：PatchChannelRootControls 在 SetControls 里把 m_moveDir 清零，而本 Prefix 在其后
            //   写回 m_moveDir，会把引导根锁整条绕过（M5-05 修过的真锁移动缺陷复发）。
            // 以上统一成「无动力输入 + 刚输入过」= 悬停，不引入新分支语义。
            bool inputBlocked = InputBlockedByUi(player); // 修正 3：完整让权面见 InputBlockedByUi 的注释
            if (inputBlocked)
            {
                forward = false;
                backward = false;
                run = false;
            }

            if (forward || backward) st.LastPoweredAt = now;
            float sincePowered = inputBlocked ? 0f : now - st.LastPoweredAt;

            Vector3 look = player.GetLookDir();
            Vector3 fwd = player.transform.forward;
            return TrueBodyFlightRules.ResolveMove(
                new DdVec3(look.x, look.y, look.z),
                new DdVec3(fwd.x, fwd.y, fwd.z),
                forward, backward, run,
                player.IsOnGround(),
                sincePowered);
        }

        // ---------- 内部工具 ----------

        /// <summary>
        /// UI 输入让权判定（修正 3），对齐原版 <c>PlayerController.TakeInput</c>（PlayerController.cs:223-241）的让权面：
        /// 原版在这些场合让角色站定；而我们在 UpdateMotion Prefix 里写 m_moveDir，所以必须同步让权。
        /// 否则飞行中按 Esc 开菜单 / 给传送门改名 / 建造 UI 搜字 → 开着菜单以 13~24 m/s 一路飞走，回来时人在几百米外。
        ///
        /// 刻意不覆盖的项与理由（逐个在反编译源里核过）：
        /// - <c>Hud.instance.m_buildUi.SearchFieldFocused</c>（BuildUi.cs:117）：Hud.instance 在 Hud.Awake 里置位
        ///   （Hud.cs:381），玩家 UpdateMotion 跑起来时必然已建；m_buildUi 是序列化 public 字段（Hud.cs:59）——
        ///   所以省它的真实理由**不是** NRE 风险，而是可达性极低（必须先打开建造 UI、再点进搜索框，
        ///   而这两步本身就会让角色停下），不值得为这种极低频路径再加一个判据。
        /// - <c>InventoryGui.IsVisible()</c> / <c>StoreGui.IsVisible()</c> / <c>Hud.IsPieceSelectionVisible()</c>：
        ///   原版只在 <c>ZInput.IsGamepadActive()</c> 时才拦（键鼠下背包/商店开着仍可移动），与原版一致即可；
        /// - <c>PlayerCustomizaton.IsBarberGuiVisible()</c>：理发店只能在基地按钮打开，与飞行态无交集。
        ///
        /// 以上成员的可见性均已对照反编译源确认：Menu.IsVisible / TextInput.IsVisible / GameCamera.InFreeFly /
        /// Minimap.InTextInput 均为 <c>public static bool</c> 方法（非属性），且 Minimap.InTextInput 自带
        /// <c>(bool)s_instance</c> 空判断（Minimap.cs:495-502），不需要我们再加 null 守卫；
        /// Console/Chat 已包在 <see cref="DouluoPlugin.IsTyping"/> 里。
        ///
        /// m15 补充：真身施法动作锁窗（<see cref="TrueFormCastRuntime.IsLocking"/>）也走这里让权——
        /// 它是「第三个锁源」在飞行侧的对应面：只抹 forward/backward/run（原地悬停），不碰 jump。
        /// </summary>
        private static bool InputBlockedByUi(Player player)
        {
            if (DouluoPlugin.IsTyping()) return true;  // 控制台 / 聊天（DouluoDalu.cs:1105）
            if (Menu.IsVisible()) return true;         // Esc 暂停菜单（Menu.cs:291）
            if (TextInput.IsVisible()) return true;    // 命名输入框（TextInput.cs:34）
            if (Minimap.InTextInput()) return true;    // 地图标记命名框（Minimap.cs:495；片 1.2 修正 E）
            // freefly 自由视角（GameCamera.cs:793 → m_instance.m_freeFly，开关是控制台命令 freefly，
            // Terminal.cs:1292 → GameCamera.ToggleFreeFly）。注意：**不是**「F5 自由视角」——F5 在反编译源里
            // 没有任何 KeyCode 绑定（是输入表里的控制台开关），角色调试飞行是另一件事：
            // 作弊模式（m_debugMode && IsCheatsEnabled）+ Z 键 → Player.ToggleDebugFly（Player.cs:885-887），
            // 已由修正 4 的 IsDebugFlying() 早退单独排除。
            if (GameCamera.InFreeFly()) return true;
            if (UiModalStack.IsAnyOpen) return true;   // 我方模态栈（觉醒面板 / 工坊 / 动作浏览器 / 管理面板）
            // m15（真身演出协调片 3）：真身施法动作锁窗内**飞行也停**——本 Prefix 在 SetControls 之后写回
            // m_moveDir，会把地面侧刚加的施法锁整条绕过（与上面 root 锁同一个理由）；不接这一处就会出现
            // 「地面锁住了，一起飞就又开始满速前进」。
            // 注意：这里只把 forward/backward/run 抹成 false（= 原地悬停），**不碰 jump 通道**——
            // 悬停/升降靠 m_jumpHold（Q6 裁决），清它等于把玩家从天上垂下来。
            return SkillProjectiles.IsRooting || TrueFormCastRuntime.IsLocking(player); // 引导根锁（M5-05）
        }

        private static bool TryGetState(Player player, out FlightState state)
        {
            state = null;
            if (player == null) return false;
            FlightState found;
            if (!s_states.TryGetValue(player.GetInstanceID(), out found)) return false;
            // Player 对象被销毁（退世界/重生）时 Unity 假 null；守住它，绝不让已销毁对象进 Tick
            if (found.Player == null)
            {
                s_states.Remove(player.GetInstanceID());
                return false;
            }
            state = found;
            return true;
        }

        /// <summary>准入判定（简报 §2.1 守卫 4/5 + §2.8）：真身窗口 ∧ 真身克隆 ∧ 同一武魂 ∧ 可飞 ∧ 非死/泳/翻滚。</summary>
        private static bool GatesPass(Player player, FlightState st)
        {
            var soul = SoulState.Local;
            bool sameSoul = soul != null && string.Equals(soul.SoulId, st.SoulId, StringComparison.Ordinal);
            // 真身两份口径都要过：BeastMorph.TrueActive（真身克隆还挂着，与滑翔同口径）
            // + SkillTrueBodyState.IsActive（真身窗口没到期，简报 §2.8）。
            bool trueActive = sameSoul && BeastMorph.TrueActive && SkillTrueBodyState.IsActive(soul);
            return TrueBodyFlightRules.ShouldFly(
                trueActive,
                sameSoul && TrueBodyInputRules.CanFly(st.SoulId),
                player.IsSwimming(),
                player.InDodge(),
                player.IsDead(),
                player.IsOnGround());
        }

        private static void EnterDescending(Player player, FlightState st)
        {
            // 片 4 任务 0 第②层（根因）：先唤醒刚体再入缓冲。原版 IsOnGround()
            // （Character.cs:2854-2861）在 m_lastGroundTouch >= 0.2 时返回 m_body.IsSleeping()；
            // 高空悬停（无 W/S、速度 0）可能让刚体睡着，不叫醒的话下一 tick 就被判「已贴地」→
            // 释放 registry、停钉基准 → 从悬停高度自由落体（40m 即 100 点满摔伤）。
            WakeBody(player);
            st.Mode = TrueBodyFlyMode.Descending;
            st.DescendTicks = 0; // 第③层：落地判定至少 MinDescendTicks 个物理 tick 之后
            WriteFlyingFalse(player, "enter descending");
            // 防御性守卫（片 4 任务 1）：理论上到不了 —— 进 Descending 必先经 TakeOff 成功（那里已硬拒），
            // 而反射字段是类型级一次性静态值、不会中途消失。但「任何进入 Descending 的路径
            // 都不能在没有 pin 能力时静默进入」值这一行：至少留一条日志痕迹。
            WarnIfReflectionMissing();
            // 进缓冲的那一瞬先钉一次（不等下一 tick）：本 tick 原版 UpdateMotion 还会跑，
            // 若基准没跟着走，它自己会拿 max(旧基准, 当前y) 去结算。后续每 tick 由纯函数 ShouldPinMaxAirAltitude 接管。
            PinMaxAirAltitude(player);
        }

        /// <summary>
        /// 唤醒刚体（片 4 任务 0 第②层）：保证下一物理 tick 的 IsOnGround() 不再被 IsSleeping() 污染，
        /// 同时让重力真的接管（否则悬停中按降落 = 原地不动却已释放 registry）。
        /// 反射失败不致命（TakeOff 已把无 m_body 的情况挡在起飞前），但仍留一条去重告警。
        /// </summary>
        private static void WakeBody(Player player)
        {
            if (player == null || BodyField == null) return;
            try
            {
                var body = BodyField.GetValue(player) as Rigidbody;
                if (body != null) body.WakeUp();
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Flight] wake body failed: " + e.Message);
            }
        }

        /// <summary>
        /// 起飞硬前置（片 4 任务 1）：两个反射字段决定「能不能保证安全退出」。
        /// 缺 <c>m_maxAirAltitude</c> ⇒ 降落缓冲无法钉基准（半空退出 = 普通坠落 = 会摔伤）；
        /// 缺 <c>m_body</c> ⇒ 无法 WakeUp，悬停睡眠假落地无法排除。
        /// FieldInfo 解析失败会一直失败，所以拒绝起飞是唯一正确处置（不找替代字段、不运行时补反射）。
        /// </summary>
        private static bool CanGuaranteeSafeExit()
        {
            return MaxAirAltitudeField != null && BodyField != null;
        }

        /// <summary>
        /// 把 m_maxAirAltitude 钉到当前高度（降落缓冲的唯一手段，禁碰其它摔伤字段）。
        /// 反射实现已下沉到 <see cref="CharacterAirAltitude"/>（m8-s07-meteor 片 2.1）：传送链与飞行为
        /// 同一字段的两个写入方，字段名/写入语义必须单源；本方法保留为飞行侧的语义化入口（调用点不变、
        /// 源码锁仍钉这个名字），只做委托。
        /// </summary>
        private static void PinMaxAirAltitude(Player player)
        {
            CharacterAirAltitude.PinToCurrentHeight(player);
        }

        /// <summary>反射缓存缺失告警（只打一次）：缺了就飞不了 / 落不了地，绝不能静默降级。</summary>
        private static void WarnIfReflectionMissing()
        {
            if (MoveDirField != null && MaxAirAltitudeField != null && BodyField != null) return;
            if (s_reflectionWarned) return;
            s_reflectionWarned = true;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[Flight] reflection miss: m_moveDir=" + (MoveDirField != null)
                    + " m_maxAirAltitude=" + (MaxAirAltitudeField != null)
                    + " m_body=" + (BodyField != null)
                    + " —— 真身飞行将不可用（版本不匹配？）");
            }
        }

        private static void WriteMoveDir(Player player, Vector3 dir)
        {
            if (player == null || MoveDirField == null) return;
            try
            {
                MoveDirField.SetValue(player, dir);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[Flight] write moveDir failed: " + e.Message);
            }
        }

        private static Vector3 ToVector3(DdVec3 v)
        {
            // Core 已做有限性护栏，这里再兜一次底：脏值进物理会让玩家瞬移/永久卡死。
            if (!TrueBodyFlightRules.IsFinite(v)) return Vector3.zero;
            return new Vector3(v.X, v.Y, v.Z);
        }
    }

    // 挂载点：Character.UpdateMotion（private，Harmony 按名 patch 可及）。
    // Prefix 返回 void ⇒ 绝不跳过原版：UpdateFlying 的重力 / 动画 / 同步 / 力钳位全部照旧跑。
    // 没人在飞时（ActiveCount == 0）第一行就 return —— 全场每只怪每物理 tick 都进这个 Prefix，
    // 静态计数短路把常态开销压到「一次字段读 + 一次比较」。
    [HarmonyPatch(typeof(Character), "UpdateMotion")]
    public static class PatchTrueBodyFlightMotion
    {
        static void Prefix(Character __instance)
        {
            try
            {
                if (TrueBodyFlight.ActiveCount <= 0) return;
                if (__instance == null) return;
                var player = Player.m_localPlayer;
                if (player == null || __instance != player) return; // 飞龙 / Boss / 怪物零影响
                // 修正 4：角色调试飞行期间让原版 UpdateDebugFly 独占（与 Character.cs:1381 同款早退）。
                // 不排除的话，我们写的三维 m_moveDir 会污染 UpdateDebugFly（出现「没按跳跃却在升降」），
                // 而 SetRun(false) 会让 Shift 加速失效。IsDebugFlying() 是 public virtual
                // （Character.cs:3859，Player.cs:4507 重写为 m_debugFly），无需反射。
                // 触发方式：作弊模式（m_debugMode && Console.IsCheatsEnabled）+ Z 键 → Player.ToggleDebugFly
                //（Player.cs:885-887）。**不是 F5** —— F5 在反编译源里没有 KeyCode 绑定（是输入表里的控制台开关）。
                // 退出调试飞行后 m_flying / 本状态原样保留，飞行自然继续（不需要额外重建）。
                // InIntro()（Character.cs:1386）刻意不排除：intro 是开局动画期，那时不可能有 70 级真身，
                // 飞行态在数学上挂不上；而原版 intro 分支自己就把 m_maxAirAltitude 复位、速度清零，
                // 多一层排除只会让我们少写一次 m_flying=false 兜底（反而多一个悬挂风险）。
                if (__instance.IsDebugFlying()) return;
                TrueBodyFlight.Tick(player);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null)
                    DouluoPlugin.Log.LogWarning("[Flight] UpdateMotion prefix failed: " + e.Message);
            }
        }
    }
}
