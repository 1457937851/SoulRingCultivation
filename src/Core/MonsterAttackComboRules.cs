namespace DouluoDalu
{
    // ============================================================================================
    // 兽武魂真身重做 B3 · 单游标轮播 ＋ 输入排队（纯 Core 零 Unity / 零 BepInEx / 零 Random / 零 catch）
    //
    // 口径真源（`.scratch/mp-a13-keys/decision-card-truebody-rework.md`）：
    //   · K3  左键＝单游标轮播整池：同一个游标同时决定「播哪个动作」与「用哪条招的判定」；
    //   · K4  闲置重置＝当前动作播完 ＋ 之后 0.6 秒无新按键 ⇒ 回第一段；
    //   · §14.2（尘拍板 T-09）输入排队深度 1：锁窗/冷却期间被拒的左键＝缓冲至多 1 次下一招，
    //     多按丢弃不堆积；当前演出结束且冷却允许时自动放出缓冲招（游标 +1）；
    //     任何物理左键按下刷新 LastInputTime（含被拒的）；安全阀强制解锁同时清缓冲。
    //   · §16.2 / 规格 v2.2 §2.1/§2.3 的 M-6 三不变量：
    //       ① 同帧 cast 成功按键禁入缓冲（防「无按键自动连招」的反向事故）；
    //       ② flush 失败（非锁/CD 原因，如体力不足/队列满）⇒ 清缓冲不重试；
    //       ③ 非锁/CD 拒按（体力/队列满）不缓冲，但 LastInputTime 仍无条件刷新。
    //
    // 宿主 `TrueBodyInput` 只持有状态、按下面纯函数执行；秒数/深度常量只在本类出现（宿主禁第二份字面量）。
    // ============================================================================================

    /// <summary>游标＋输入排队状态（宿主 `TrueBodyInput` 持有；进/退真身清空）。</summary>
    public struct MonsterAttackComboState
    {
        /// <summary>下一条该出的池下标（0 基）。</summary>
        public int NextIndex;

        /// <summary>当前动作预计播完的时刻（秒；由 CommitPress 先按兜底写、测量回传后按实测改写）。</summary>
        public float ActionEndAt;

        /// <summary>最近一次**物理左键按下**的时刻（秒；任何物理按键都刷新，含被拒的）。</summary>
        public float LastInputTime;

        /// <summary>是否有一条待放出的缓冲招（深度恒 1）。</summary>
        public bool HasBufferedPress;
    }

    public static class MonsterAttackComboRules
    {
        /// <summary>闲置重置阈值：当前动作播完后再过这么多秒没有新按键（且无待放缓冲）⇒ 游标归 0（K4）。</summary>
        public const float IdleResetSeconds = 0.6f;

        /// <summary>输入缓冲深度恒为 1（§14.2：多按丢弃不堆积，防一排 queued 演出罚站）。</summary>
        public const int BufferDepth = 1;

        /// <summary>
        /// 这次按下该用池里第几招（纯函数，不改状态）：
        /// <code>
        /// count &lt;= 0                                  → -1（空池：调用方早退）
        /// now &gt;= ActionEndAt + idle
        ///   ∧ now - LastInputTime &gt;= idle
        ///   ∧ !HasBufferedPress                       → 重置回 0（K4＋§14.2 精确化）
        /// 否则                                         → NextIndex 对 count 取模（负数也安全归一）
        /// </code>
        /// 三条重置条件缺一不可：动作没播完不算停手、刚按过不算停手、有排队的下一招时**不许**回 0
        /// （否则「连按后等缓冲放出」会从第一招开始，违反 §14.2）。
        /// </summary>
        public static int ResolveIndexOnPress(int nextIndex, int count, float now, float actionEndAt,
            float lastInputTime, bool hasBufferedPress, float idleSeconds)
        {
            if (count <= 0) return -1;
            bool reset = now >= actionEndAt + idleSeconds
                && now - lastInputTime >= idleSeconds
                && !hasBufferedPress;
            if (reset) return 0;
            return ((nextIndex % count) + count) % count;
        }

        /// <summary>同上，使用 Core 唯一真源阈值 <see cref="IdleResetSeconds"/>（宿主走这个重载）。</summary>
        public static int ResolveIndexOnPress(int nextIndex, int count, float now, float actionEndAt,
            float lastInputTime, bool hasBufferedPress)
        {
            return ResolveIndexOnPress(nextIndex, count, now, actionEndAt, lastInputTime,
                hasBufferedPress, IdleResetSeconds);
        }

        /// <summary>
        /// 出招成功后提交：游标推进到 <paramref name="usedIndex"/>+1（取模）、刷新最近按键时刻、
        /// 动作结束时刻先按兜底时长记（测量回传后由 <see cref="OnMeasuredLength"/> 改写）、清缓冲。
        /// </summary>
        public static void CommitPress(ref int nextIndex, ref float actionEndAt, ref float lastInputTime,
            ref bool hasBufferedPress, int usedIndex, int count, float now, float fallbackActionSeconds)
        {
            nextIndex = count > 0 ? (((usedIndex + 1) % count) + count) % count : 0;
            lastInputTime = now;
            actionEndAt = now + fallbackActionSeconds;
            hasBufferedPress = false;
        }

        /// <summary>
        /// 物理左键按下（M-6 单点接线，宿主闸后兽侧分支每帧至多调一次）：
        /// <list type="number">
        /// <item><b>LastInputTime = now 无条件</b>（M-6③：体力/队列满拒按不缓冲但仍算「按了鼠标」）；</item>
        /// <item><b>castSucceededThisFrame ⇒ return</b>（M-6①：cast 成功后同帧 GetButtonDown 仍 true，
        /// 朴素实现会把刚成功那一下再缓冲一次＝无按键自动连招）；</item>
        /// <item>仅 <c>isLocking || cdRemaining &gt; 0</c> ⇒ <c>HasBufferedPress = true</c>（深度 1：已有缓冲时
        /// 再按只是保持 true，多余按键丢弃不堆积）；</item>
        /// <item>非锁/CD 拒按（体力不足/队列满）不缓冲（忠实 §14.2「只覆盖锁/CD」），但第 1 步已刷新时刻。</item>
        /// </list>
        /// </summary>
        public static void OnPhysicalPress(ref float lastInputTime, ref bool hasBufferedPress, float now,
            bool isLocking, float cdRemaining, bool castSucceededThisFrame)
        {
            lastInputTime = now;
            if (castSucceededThisFrame) return;
            if (isLocking || cdRemaining > 0f) hasBufferedPress = true;
        }

        /// <summary>
        /// 当前是否该自动放出缓冲招：有缓冲 ∧ 不在锁窗 ∧ 冷却已转好。
        /// </summary>
        public static bool ShouldFlushBuffer(bool hasBufferedPress, bool isLocking, float cdRemaining)
        {
            return hasBufferedPress && !isLocking && cdRemaining <= 0f;
        }

        /// <summary>
        /// M-6②（监工 §16.2 裁定，可推翻）：flush 调 CastTemplateAttack 返回 false（非锁/CD 原因，
        /// 如体力不足/队列满）⇒ 清缓冲不重试。保留重试会有「体力恢复后突然放出旧招」＋ hasBuffer
        /// 永久阻塞闲置重置残留。flush 成功走 CommitPress 已清缓冲。
        /// </summary>
        public static void OnFlushFailed(ref bool hasBufferedPress)
        {
            hasBufferedPress = false;
        }

        /// <summary>安全阀强制解锁 / 进退真身时清缓冲（§14.2：防解锁后突然放出旧招）。</summary>
        public static void ClearBuffer(ref bool hasBufferedPress)
        {
            hasBufferedPress = false;
        }

        /// <summary>
        /// 测量值晚到（下一帧）：以本次按键时刻 <paramref name="pressAt"/> 为基准改写动作结束时刻
        /// （不白送读长度那一两帧）；坏读数（NaN/Inf/≤0）回落 <see cref="MonsterAttackTimingRules.FallbackAttackLengthSeconds"/>。
        /// </summary>
        public static void OnMeasuredLength(ref float actionEndAt, float pressAt, float measuredSeconds)
        {
            actionEndAt = pressAt + SanitizeLength(measuredSeconds);
        }

        /// <summary>动作被打断（受击硬直 / 取消）：结束时刻置为当前、同时清缓冲（§2.3）。</summary>
        public static void OnActionInterrupted(ref float actionEndAt, ref bool hasBufferedPress, float now)
        {
            actionEndAt = now;
            hasBufferedPress = false;
        }

        private static float SanitizeLength(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
                return MonsterAttackTimingRules.FallbackAttackLengthSeconds;
            return seconds;
        }
    }
}
