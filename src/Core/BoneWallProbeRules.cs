namespace DouluoDalu
{
    // ============================================================================================
    // 工单 [377]：dd_bonewallhit 探针的「击后判定」纯核心规则（零 Unity / BepInEx 引用）。
    //
    // 为什么需要一条规则（真因，反编译四环确证）：
    //   致死一击走同步 RPC —— Destructible.Damage → m_nview.InvokeRPC("RPC_Damage") → ZRoutedRpc
    //   单机 owner==本机 同步本地派发 → RPC_Damage 写 ZDO health 并 Destroy → ZNetScene.Destroy 立刻
    //   ResetZDO（m_zdo=null；GameObject 的 UnityEngine.Object.Destroy 延迟到帧尾）。
    //   探针随后读 ZDO health 时 IsValid()=false ⇒ 回退到陈旧初始 m_health（RPC_Damage 只写 ZDO，
    //   从不更新 m_health）⇒ 误报 destroyed=False。墙确实被击破了。
    //
    // 必须区分的两种情形（否则修成「ZDO 失效一律算击破」会把「墙没生成」误报成「击破」＝假绿）：
    //   1) 击前就没找到目标（found=false）⇒ 不存在「被击破」，destroyed 恒 false、hpAfter 恒 0；
    //      调用方传进来的陈旧血量一律忽略（不得回显 m_health）。
    //   2) 击前有目标 + 本次真打了 + 击后目标消失（GameObject 已销毁）或击前有效的 ZDO 被置空
    //      ⇒ 本次击破，destroyed=true、hpAfter 明确给 0（绝不回退陈旧初始值）。
    //   3) 其余（还活着）：照实回显读到的心跳血量；只有真打了且读数 <=0 才算击破。
    // ============================================================================================

    /// <summary>dd_bonewallhit 的击后判定结果（found / destroyed / hpAfter 三字段单源）。</summary>
    public readonly struct BoneWallHitProbeResult
    {
        public BoneWallHitProbeResult(bool found, bool destroyed, float hpAfter)
        {
            Found = found;
            Destroyed = destroyed;
            HpAfter = hpAfter;
        }

        /// <summary>击前是否找到了目标墙（false ⇒ 回显 <c>found=False</c>，不是击破）。</summary>
        public bool Found { get; }

        /// <summary>本次探针是否把墙击破了（只在击前有目标且击后消失/失效时为 true）。</summary>
        public bool Destroyed { get; }

        /// <summary>击后血量回显值；已销毁时恒 0（绝不回退陈旧初始 m_health）。</summary>
        public float HpAfter { get; }
    }

    /// <summary>dd_bonewallhit 探针的击后判定规则（单源；宿主只喂事实、不自己拼判据）。</summary>
    public static class BoneWallProbeRules
    {
        /// <summary>
        /// 解析「dd_bonewallhit 击后该回显什么」。
        /// </summary>
        /// <param name="found">击前是否找到目标墙。</param>
        /// <param name="damaged">本次是否真的调了 <c>Destructible.Damage</c>（目标有 Destructible 组件）。</param>
        /// <param name="zdoValidBefore">击前目标 ZNetView 的 ZDO 是否有效。</param>
        /// <param name="zdoValidAfter">击后目标 ZNetView 的 ZDO 是否有效。</param>
        /// <param name="gone">击后目标 GameObject 是否已销毁（Unity 空引用）。</param>
        /// <param name="liveHpAfter">击后现读的心跳血量（ZDO 失效时调用方可能给到陈旧回退值）。</param>
        public static BoneWallHitProbeResult ResolveHitProbe(
            bool found,
            bool damaged,
            bool zdoValidBefore,
            bool zdoValidAfter,
            bool gone,
            float liveHpAfter)
        {
            // 情形 1：击前就没找到墙 ⇒ 不得报 destroyed=True（那是把「没生成」误报成「被击破」＝假绿）
            if (!found) return new BoneWallHitProbeResult(false, false, 0f);

            // 情形 2：击前有目标 + 真打了 + 击后目标消失 或 击前有效 ZDO 被置空（同步 RPC 的 Destroy→ResetZDO）
            bool zdoCleared = zdoValidBefore && !zdoValidAfter;
            if (damaged && (gone || zdoCleared))
                return new BoneWallHitProbeResult(true, true, 0f);

            // 情形 3：没被销毁（含击前 ZDO 本就无效的异常墙）⇒ 照实回显；只有真打了且读数 <=0 才算击破
            float hp = liveHpAfter;
            bool destroyed = damaged && hp <= 0f;
            return new BoneWallHitProbeResult(true, destroyed, hp);
        }

        /// <summary>
        /// 解析「这面骨墙现在还算不算存在（存活）」——dd_bonewalls 列表统计与 dd_bonewallprobe 候选筛选的单源判据。
        ///
        /// 语义（与 [377] 单目标击后判定不同，不要混用）：
        /// - 骨墙以 ZNetView/ZDO 为网络实体身份；ZDO 失效（ResetZDO：ZNetScene.Destroy 里立即置空、
        ///   GameObject 销毁延迟到帧尾）或 ZDO health &lt;= 0 ⇒ 墙已销毁/待销毁 ⇒ Alive=false、Gone=true、Hp=0。
        ///   绝不能把陈旧初始 m_health（例如 240）当存活血量计入统计（否则 count/hp 骗人）。
        /// - ZDO 有效且 health &gt; 0 ⇒ Alive=true，Hp 用 ZDO health 真值。
        /// - 调用方在调用前已过滤的场景对象缺失（null/未激活）不进入本判据（既不计存活也不计 gone）。
        /// </summary>
        public static BoneWallPresence ResolveWallPresence(bool zdoValid, float zdoHealth)
        {
            // ZDO 失效：已销毁/待销毁；调用方传入的任何血量（可能是陈旧 m_health）一律忽略
            if (!zdoValid) return new BoneWallPresence(false, true, 0f);
            // ZDO 有效但血量非正（含 NaN，fail-closed）：不再计入存活
            if (!(zdoHealth > 0f)) return new BoneWallPresence(false, true, 0f);
            return new BoneWallPresence(true, false, zdoHealth);
        }
    }

    /// <summary>dd_bonewalls / dd_bonewallprobe 单面墙的存在性判定结果（存活 / 已销毁残留 gone）。</summary>
    public readonly struct BoneWallPresence
    {
        public BoneWallPresence(bool alive, bool gone, float hp)
        {
            Alive = alive;
            Gone = gone;
            Hp = hp;
        }

        /// <summary>ZDO 有效且血量 &gt; 0：计入存活统计（hp 为 ZDO health 真值）。</summary>
        public bool Alive { get; }

        /// <summary>对象还在场景里但 ZDO 失效或血量 &lt;= 0（已销毁/待销毁）：不得计入存活、应明确记 gone。</summary>
        public bool Gone { get; }

        /// <summary>存活时的血量真值（ZDO health）；非存活恒 0（绝不回退陈旧初始 m_health）。</summary>
        public float Hp { get; }
    }
}
