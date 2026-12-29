using System;

namespace DouluoDalu
{
    // ============================================================================================
    // Boss 真身 · 演出锁串联状态机 Core 表与判据（纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 真源（施工单 BA6）：
    //   · `spec-boss-truebody-v1.1.md` §2.1.3（演出锁＋★串联状态机 K-B6）／§6 OB-13／§7 T-B06
    //   · `decision-supplement-n1n2.md` K-B6（S08 两条串联状态机招＝支持串联）
    //   · `forensics-boss-anim-events.md` §3.3-B（N1 离线遍历第一手数据）
    //
    // ★要治的病：S08 冰霜之王 `attack_chain_slamL_double` / `attack_chain_slamR_double` 两条招的
    //   动画状态机在 56% 处用**无条件 exit-time 转移**链到第二状态 `Double Second`
    //   （clip 3.667s、状态倍率 1.2）⇒ 整招实际 2 段命中（≈1.429s、≈2.763s）、总墙钟 ≈4.628s。
    //   只读第一个状态（clip 3.667s）会漏掉第二段命中，且演出锁早放 ≈0.96 秒
    //   （违反尘「播放期间完全不能动」的口径）。
    //
    // ★为什么是**离线烘焙表**（T-B06）：AnimatorController 的状态/转移是 UnityEditor 专属 API，
    //   运行时（RuntimeAnimatorController）读不到转移表 ⇒ 不能在运行时遍历转移。
    //   唯一可行路＝把 N1 `probe_state_graph.py` 离线遍历取证的结果烘焙成 Core 表（**仅 2 条**）。
    //   运行时检测「当前状态是 chain 第一状态」用 AnimatorStateInfo.shortNameHash（运行时可读）；
    //   hash 数值不是猜的：来自同一个 AnimatorController 资产 m_TOS 表（Unity 自己写的
    //   StringToHash(name) 映射，与 `Animator.StringToHash(状态名)` 同值，已与参数条件 EventID 交叉核对）。
    //
    // ★单源纪律：烘焙数值**只在本文件出现一次**（宿主 BeastTrueFormAnim 零秒数/零比例字面量，
    //   只调 ResolveChainedLockAndSegments 并把结果当「本次实测长度」用）。改烘焙值只改这里。
    //
    // ★仅影响这 2 条：表中只有两条描述符；其余 45 条 Boss 招（含 clip 内多段的 5 条）hash 不命中
    //   ⇒ ResolveChainedLockAndSegments 返回 Chained=false，调用方走既有单 clip/命中比例路径不变。
    // ============================================================================================

    /// <summary>
    /// 一条「串联状态机」描述符（N1 离线遍历结果）。字段全部来自 N1 第一手取证
    /// （`forensics-boss-anim-events.tsv` 的 states/hits 与 `state_graph.txt` 的转移行），不运行时推导。
    /// </summary>
    public readonly struct MonsterAttackChainDescriptor
    {
        public MonsterAttackChainDescriptor(
            string soulId, string triggerName,
            string firstStateName, int firstStateHash, string firstClipName,
            float firstClipLength, float firstStateSpeed, float firstHitClipTime,
            string secondStateName, int secondStateHash, string secondClipName,
            float secondClipLength, float secondStateSpeed, float secondHitClipTime,
            float exitTimeRatio, float transitionDurationSeconds, float destinationOffsetRatio)
        {
            SoulId = soulId;
            TriggerName = triggerName;
            FirstStateName = firstStateName;
            FirstStateHash = firstStateHash;
            FirstClipName = firstClipName;
            FirstClipLength = firstClipLength;
            FirstStateSpeed = firstStateSpeed;
            FirstHitClipTime = firstHitClipTime;
            SecondStateName = secondStateName;
            SecondStateHash = secondStateHash;
            SecondClipName = secondClipName;
            SecondClipLength = secondClipLength;
            SecondStateSpeed = secondStateSpeed;
            SecondHitClipTime = secondHitClipTime;
            ExitTimeRatio = exitTimeRatio;
            TransitionDurationSeconds = transitionDurationSeconds;
            DestinationOffsetRatio = destinationOffsetRatio;
        }

        /// <summary>魂号（本表仅 `S08`）。</summary>
        public string SoulId { get; }

        /// <summary>打出该招的 Animator trigger 参数名（= 池内 trigger 名；仅供日志/快照锁，不参与判据）。</summary>
        public string TriggerName { get; }

        /// <summary>第一状态名（短名，`Animator.StringToHash` 的输入；仅供文档/快照锁）。</summary>
        public string FirstStateName { get; }

        /// <summary>第一状态短名哈希（= <c>AnimatorStateInfo.shortNameHash</c> 运行时可读值；判据键）。</summary>
        public int FirstStateHash { get; }

        /// <summary>第一状态所播 clip 名（仅供快照锁）。</summary>
        public string FirstClipName { get; }

        /// <summary>第一状态 clip 时长（秒，未除状态倍率；N1=3.6666667）。</summary>
        public float FirstClipLength { get; }

        /// <summary>第一状态倍率（N1=1.0）。</summary>
        public float FirstStateSpeed { get; }

        /// <summary>第一段命中事件在 clip 内的时刻（秒；N1=1.4285715）。</summary>
        public float FirstHitClipTime { get; }

        /// <summary>第二状态名（短名；仅供文档/快照锁）。</summary>
        public string SecondStateName { get; }

        /// <summary>第二状态短名哈希（<c>Animator.StringToHash</c> 同值；仅供快照锁）。</summary>
        public int SecondStateHash { get; }

        /// <summary>第二状态所播 clip 名（仅供快照锁）。</summary>
        public string SecondClipName { get; }

        /// <summary>第二状态 clip 时长（秒，未除状态倍率；N1=3.6666667）。</summary>
        public float SecondClipLength { get; }

        /// <summary>第二状态倍率（N1=1.2）。</summary>
        public float SecondStateSpeed { get; }

        /// <summary>第二段命中事件在第二 clip 内的时刻（秒；N1=1.4285715）。</summary>
        public float SecondHitClipTime { get; }

        /// <summary>无条件 exit-time 转移的出口归一化时刻（N1=0.56 ⇒ 出口=0.56×第一状态墙钟）。</summary>
        public float ExitTimeRatio { get; }

        /// <summary>转移混合时长（秒；N1=0.4，按 N1 估算口径**不计入**总墙钟，只登记备查）。</summary>
        public float TransitionDurationSeconds { get; }

        /// <summary>第二状态起播的归一化偏移（N1=0.1573458；第二状态从 clip 的这个比例处开始播）。</summary>
        public float DestinationOffsetRatio { get; }
    }

    /// <summary>
    /// 一条串联招的结算结论：合并后的锁窗秒数＋按链合并后的各段命中时刻（从 trigger 时刻起算）。
    /// <para><see cref="Chained"/>=false 时其余字段无意义（调用方走既有单 clip 路径，绝不读它们）。</para>
    /// </summary>
    public readonly struct MonsterAttackChainResolution
    {
        internal MonsterAttackChainResolution(bool chained, float lockSeconds, float[] segmentSeconds,
            float[] segmentHitRatios)
        {
            Chained = chained;
            LockSeconds = lockSeconds;
            SegmentSeconds = segmentSeconds;
            SegmentHitRatios = segmentHitRatios;
        }

        /// <summary>是否命中串联表（true ⇒ 本招必须按整链结算；false ⇒ 未命中，调用方保持既有口径）。</summary>
        public bool Chained { get; }

        /// <summary>整链总墙钟（秒）＝合并后的锁窗时长（含第二段；N1≈4.628，旧单状态口径 3.667）。</summary>
        public float LockSeconds { get; }

        /// <summary>
        /// 合并后的绝对命中时刻列表（秒，从 trigger 时刻起算，升序；N1≈[1.429, 2.763]）。
        /// 第一段来自第一状态 clip 事件表，第二段按 exit-time 转移＋目标起播偏移＋倍率折算。
        /// </summary>
        public float[] SegmentSeconds { get; }

        /// <summary>
        /// 命中比例列表（= 每段时刻 ÷ <see cref="LockSeconds"/>）。下游既有
        /// <see cref="MonsterAttackTimingRules.ResolveStrikeDelaySeconds(float, float, float[])"/> 以
        /// `实测长度 × 比例` 复算延迟：这里把「实测长度」语义升级为整链总墙钟，比例随之派生
        /// ⇒ 复算结果精确等于 <see cref="SegmentSeconds"/>，零下游改口径。
        /// </summary>
        public float[] SegmentHitRatios { get; }

        /// <summary>未命中串联表时的空结论（单例语义；不含任何分配）。</summary>
        public static MonsterAttackChainResolution NotChained
        {
            get { return new MonsterAttackChainResolution(false, 0f, new float[0], new float[0]); }
        }
    }

    /// <summary>
    /// 串联状态机烘焙表（N1 第一手，**仅 2 条**）＋纯函数 <see cref="ResolveChainedLockAndSegments"/>。
    /// </summary>
    public static class MonsterAttackChainRules
    {
        // N1 取证原始值（forensics-boss-anim-events.tsv:41-42 / state_graph.txt:160-163）：
        //   第一状态 `... Double First`：clip 3.6666667s、状态倍率 1.0、Hit@1.4285715；
        //   第二状态 `... Double Second`：clip 3.6666667s、状态倍率 1.2、Hit@1.4285715；
        //   转移：conds=[]（无条件）、hasExitTime=True、exitTime=0.56、duration=0.4、offset=0.1573458。
        // 两条招的数值除状态名/clip 名/hash（L/R 互换）外完全同值。
        private const float FirstClipLen = 3.6666667f;
        private const float FirstSpeed = 1.0f;
        private const float FirstHitTime = 1.4285715f;
        private const float SecondClipLen = 3.6666667f;
        private const float SecondSpeed = 1.2f;
        private const float SecondHitTime = 1.4285715f;
        private const float ExitRatio = 0.56f;
        private const float TransitionDur = 0.4f;

        // 第一状态短名 hash：取自 FrozenKing_animator 资产 m_TOS 表
        //   'attack Chain Slam L Double First' -> 3928477076 -> unchecked (int) -366490220
        //   'attack Chain Slam R Double First' -> 1192141944
        // （m_TOS 是 Unity 自己写的 StringToHash(name) 映射，已与状态机转移条件 EventID 交叉核对。）
        private const int FirstHashL = unchecked((int)3928477076);
        private const int FirstHashR = unchecked((int)1192141944);
        // 第二状态短名 hash（仅供快照锁，判据不消费）
        private const int SecondHashL = unchecked((int)3020608576);
        private const int SecondHashR = unchecked((int)488330106);

        private static readonly MonsterAttackChainDescriptor[] s_descriptors =
        {
            // S08 池#0：attack_chain_slamL_double（第一状态播 Attack Chain Slam L，转第二状态播 Attack Chain Slam R）
            new MonsterAttackChainDescriptor(
                "S08", "attack_chain_slamL_double",
                "attack Chain Slam L Double First", FirstHashL, "Attack Chain Slam L",
                FirstClipLen, FirstSpeed, FirstHitTime,
                "attack Chain Slam L Double Second", SecondHashL, "Attack Chain Slam R",
                SecondClipLen, SecondSpeed, SecondHitTime,
                ExitRatio, TransitionDur, 0.15734580159187317f),
            // S08 池#1：attack_chain_slamR_double（第一状态播 Attack Chain Slam R，转第二状态播 Attack Chain Slam L）
            new MonsterAttackChainDescriptor(
                "S08", "attack_chain_slamR_double",
                "attack Chain Slam R Double First", FirstHashR, "Attack Chain Slam R",
                FirstClipLen, FirstSpeed, FirstHitTime,
                "attack Chain Slam R Double Second", SecondHashR, "Attack Chain Slam L",
                SecondClipLen, SecondSpeed, SecondHitTime,
                ExitRatio, TransitionDur, 0.15734584629535675f),
        };

        /// <summary>串联描述符表（只读视图；OB-13 快照锁消费）。</summary>
        public static System.Collections.Generic.IReadOnlyList<MonsterAttackChainDescriptor> Descriptors
        {
            get { return s_descriptors; }
        }

        /// <summary>描述符条数（N1 全库仅 2 条；OB-13「仅 2 条命中」守卫）。</summary>
        public static int Count
        {
            get { return s_descriptors.Length; }
        }

        /// <summary>按状态短名 hash 取描述符（未命中 ⇒ false）。</summary>
        public static bool TryGetDescriptor(int firstNameHash, out MonsterAttackChainDescriptor descriptor)
        {
            for (int i = 0; i < s_descriptors.Length; i++)
            {
                if (s_descriptors[i].FirstStateHash == firstNameHash)
                {
                    descriptor = s_descriptors[i];
                    return true;
                }
            }
            descriptor = default(MonsterAttackChainDescriptor);
            return false;
        }

        /// <summary>该 hash 是不是串联表第一状态（仅 2 个 hash 返回 true；其余一律 false）。</summary>
        public static bool IsChainFirstState(int firstNameHash)
        {
            MonsterAttackChainDescriptor unused;
            return TryGetDescriptor(firstNameHash, out unused);
        }

        /// <summary>
        /// 跟随无条件 exit-time 转移的**唯一纯函数**（规格 §2.1.3 / T-B06 / OB-13）。
        /// <para>输入：<paramref name="firstNameHash"/> = 测量帧观察到的状态短名 hash
        /// （<c>AnimatorStateInfo.shortNameHash</c>）；<paramref name="measuredFirstLength"/> = 该第一状态的
        /// 实测墙钟长度（<c>AnimatorStateInfo.length</c>，N1≈3.6667，已含状态倍率/动画器速度折算）。</para>
        /// <para>输出：未命中串联表 ⇒ <see cref="MonsterAttackChainResolution.Chained"/>=false（调用方保持旧口径）；
        /// 命中 ⇒ 把锁窗从「第一状态长度」升级为「整链总墙钟（含第二段）」，并把两段命中时刻按链合并。</para>
        /// <para>算账（N1 口径，<paramref name="measuredFirstLength"/>=3.6667、比例系数=1）：
        /// 出口时刻 = 0.56×3.6667 = 2.0533；
        /// 第二段 = 出口 + (1.4286 − 0.1573458×3.6667) ÷ 1.2 = 2.0533 + 0.7097 = 2.7630；
        /// 总墙钟 = 出口 + (3.6667 − 0.1573458×3.6667) ÷ 1.2 = 2.0533 + 2.5748 = 4.6281。
        /// （未计 0.4 秒混合时长，与 N1 估算口径一致。）</para>
        /// <para>比例系数 <c>scale = measuredFirstLength ÷ 烘焙第一状态墙钟</c>：正常态 measured=3.6667 ⇒
        /// scale=1（精确回到 N1 值）；若动画器速度/状态倍率让实测第一状态变短/变长，整链按同一系数缩放
        /// （AnimatorStateInfo.length 已反映 animator.speed，第二段也同比例受影响）。坏读数（NaN/Inf/≤0）
        /// 回退烘焙长度（scale=1），绝不拿坏值算出 NaN。</para>
        /// </summary>
        public static MonsterAttackChainResolution ResolveChainedLockAndSegments(int firstNameHash,
            float measuredFirstLength)
        {
            MonsterAttackChainDescriptor d;
            if (!TryGetDescriptor(firstNameHash, out d)) return MonsterAttackChainResolution.NotChained;

            float bakedFirstSeconds = d.FirstClipLength / d.FirstStateSpeed;
            bool usable = !float.IsNaN(measuredFirstLength) && !float.IsInfinity(measuredFirstLength)
                && measuredFirstLength > 0f;
            float scale = usable ? measuredFirstLength / bakedFirstSeconds : 1f;
            float firstLength = usable ? measuredFirstLength : bakedFirstSeconds;

            // 出口时刻：exitTime 是第一状态归一化时刻 ⇒ 0.56 × 第一状态墙钟
            float exitTime = d.ExitTimeRatio * firstLength;
            // 第二状态起播已跳过 clip 的前 offset 比例（offset 对 clip 归一化）
            float secondStartClipTime = d.DestinationOffsetRatio * d.SecondClipLength;
            float secondRemainingClip = d.SecondClipLength - secondStartClipTime;
            float secondRemainingSeconds = (secondRemainingClip / d.SecondStateSpeed) * scale;

            float firstSegment = (d.FirstHitClipTime / d.FirstStateSpeed) * scale;
            float secondSegment = exitTime
                + ((d.SecondHitClipTime - secondStartClipTime) / d.SecondStateSpeed) * scale;
            float lockSeconds = exitTime + secondRemainingSeconds;

            if (lockSeconds <= 0f || float.IsNaN(lockSeconds) || float.IsInfinity(lockSeconds))
                return MonsterAttackChainResolution.NotChained;
            if (secondSegment < 0f) secondSegment = 0f;

            float[] segments = new float[2];
            segments[0] = firstSegment;
            segments[1] = secondSegment;
            if (segments[1] < segments[0])
            {
                float tmp = segments[0];
                segments[0] = segments[1];
                segments[1] = tmp;
            }
            float[] ratios = new float[2];
            ratios[0] = segments[0] / lockSeconds;
            ratios[1] = segments[1] / lockSeconds;
            return new MonsterAttackChainResolution(true, lockSeconds, segments, ratios);
        }
    }
}
