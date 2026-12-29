using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· 发送时机 / TTL / 频率预算的纯规则（零 Unity / BepInEx 引用）
    //
    // 数字单一归属：全部阈值收敛在 SkillStateBitLimits（14 单网络频率预算的唯一消费点，
    // 禁止在宿主层再写死第二套数字）。
    // 发送引擎 = 变化沿 + 心跳 + TTL（提案 §2.3 选择 A2）：
    //   签名变化 ⇒ 发（去抖 0.25s）；签名未变且非空 ⇒ 每 2s 心跳校正；
    //   签名由非空变空 ⇒ 发结束/回满包（引导 c 型 value=-1；充能 h 型 value=max）。
    //   发送端消失（退服/崩溃/换区）由接收端 5s TTL 自愈，无需离场包。
    // ============================================================================================

    /// <summary>
    /// G43 状态位频率预算常量（14 单消费点）。引导中 1 玩家 ≈0.5 包/秒/玩家（心跳 2s），
    /// 低于既有 ZDO 镜像 4 Hz（CoopSyncManager.TickVisualMirror）与光环脉冲 2 Hz（PassiveRuntime）。
    /// </summary>
    public static class SkillStateBitLimits
    {
        /// <summary>发送去抖（= 采集拍子 0.25s，与 ZDO 镜像 / 注册表限速同量级）。</summary>
        public const float SendDebounceSeconds = 0.25f;

        /// <summary>非空状态的心跳周期（引导进度靠远端外推，心跳只负责校正与丢包自愈）。</summary>
        public const float HeartbeatSeconds = 2.0f;

        /// <summary>接收端条目老化时长（≥ 2×心跳 + 1 次丢包容忍；= SkillRegistrySync.RequestTimeoutSeconds 同量级）。</summary>
        public const float ReceiveTtlSeconds = 5.0f;

        /// <summary>每玩家每秒发包硬顶（14 单接治理后由它接管判定）。</summary>
        public const int MaxPacketsPerSecondPerPlayer = 4;

        /// <summary>同屏活跃状态玩家的头顶标签数上限（8 人房防撑屏；超出按距离截断）。</summary>
        public const int MaxRemotePlayersRendered = 4;

        /// <summary>
        /// 开关态（t）发送总开关：**G45 / G27-C1 已翻转 true**（通用 toggle 框架落地，零协议变更，
        /// 仍是同一条 DdSkillStateBit 通道、同一个 ddcaststate1 七段格式；t 型 value 0/1 早已在载荷层实现）。
        /// 关闭态的变化沿是一包 value=0；发送端消失由接收端 5s TTL 自愈（沿用既有机制）。
        /// </summary>
        public const bool ToggleEmitEnabled = true;
    }

    /// <summary>接收端条目新鲜度档位（TTL 判定输出）。</summary>
    public enum SkillStateBitFreshness
    {
        /// <summary>未过 TTL，可正常显示。</summary>
        Fresh = 0,
        /// <summary>已过 TTL（或时间戳非法），引导位移除、充能位降级。</summary>
        Stale = 1,
    }

    /// <summary>单个技能的充能快照（发送侧签名差分用；纯数据）。</summary>
    public struct SkillChargeSnapshot
    {
        public int Order;
        public int Remaining;
        public int Max;
    }

    /// <summary>状态位发送/老化/外推/标签截断的纯函数集（xUnit 直测，宿主层只负责喂参）。</summary>
    public static class SkillStateBitRules
    {
        /// <summary>
        /// 开关态签名（发送侧差分用）：同一玩家可能在册多条开关技 ⇒ 签名按 order 升序拼，
        /// 单个条目 = <c>t:&lt;skillId&gt;:&lt;order&gt;</c>。空表 = 无开关态（结束沿的判据）。
        /// </summary>
        public static string ToggleSignature(string skillId, int order)
        {
            return "t:" + (skillId ?? "") + ":" + order.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 变化沿 + 心跳 + 结束沿的统一发送判定（纯函数，见类头注释）：
        /// cur 空 &amp;&amp; prev 非空 ⇒ true（发结束/回满包）；cur 非空 &amp;&amp; 变化 ⇒ 过去抖即 true；
        /// cur 非空 &amp;&amp; 未变 ⇒ 到心跳即 true；其余 false。
        /// </summary>
        public static bool ShouldSend(string prevSig, string curSig, float now, float lastSentAt)
        {
            if (string.IsNullOrEmpty(curSig))
            {
                return !string.IsNullOrEmpty(prevSig);
            }
            bool changed = !string.Equals(prevSig, curSig, StringComparison.Ordinal);
            if (changed)
            {
                return now - lastSentAt >= SkillStateBitLimits.SendDebounceSeconds;
            }
            return now - lastSentAt >= SkillStateBitLimits.HeartbeatSeconds;
        }

        /// <summary>预算闸纯判定：本秒（窗口内）已发数达到硬顶 ⇒ false（跨秒由宿主重置窗口）。</summary>
        public static bool BudgetAllows(int sentInCurrentSecond)
        {
            return sentInCurrentSecond < SkillStateBitLimits.MaxPacketsPerSecondPerPlayer;
        }

        /// <summary>
        /// TTL 新鲜度：now - recvAt &lt; ReceiveTtlSeconds ⇒ Fresh；≥ ⇒ Stale；
        /// NaN / 无穷 / 负年龄（时钟回退）一律 Stale（绝不污染显示面）。
        /// </summary>
        public static SkillStateBitFreshness ResolveFreshness(float now, float recvAt)
        {
            if (float.IsNaN(now) || float.IsNaN(recvAt) || float.IsInfinity(now) || float.IsInfinity(recvAt))
            {
                return SkillStateBitFreshness.Stale;
            }
            float age = now - recvAt;
            if (age < 0f || age >= SkillStateBitLimits.ReceiveTtlSeconds)
            {
                return SkillStateBitFreshness.Stale;
            }
            return SkillStateBitFreshness.Fresh;
        }

        /// <summary>
        /// 引导进度远端外推（只传起点，不传每帧值）：elapsed = sentMs + (now - recvAt)*1000。
        /// 钳 [0, maxMs × 1.05]（1.05 = 心跳校正前的显示余量）；时钟回退 / 参数 NaN ⇒ 回落 sentMs 钳值。
        /// 返回毫秒（可带小数）。
        /// </summary>
        public static float ExtrapolateElapsed(int sentMs, float sentAtLocal, float nowLocal, int maxMs)
        {
            // 结束哨兵（-1）不得外推：调用方应在 Apply 前用 IsClear 消化；误用防御 → 0（不产生移动进度条）
            if (sentMs < 0) return 0f;
            float cap = maxMs > 0 ? maxMs * 1.05f : 0f;
            if (float.IsNaN(sentAtLocal) || float.IsNaN(nowLocal) || float.IsInfinity(sentAtLocal) || float.IsInfinity(nowLocal))
            {
                return ClampMs(sentMs, cap);
            }
            float dt = nowLocal - sentAtLocal;
            if (dt < 0f)
            {
                return ClampMs(sentMs, cap);
            }
            return ClampMs(sentMs + dt * 1000f, cap);
        }

        private static float ClampMs(float v, float cap)
        {
            if (v < 0f) return 0f;
            if (v > cap) return cap;
            return v;
        }

        /// <summary>引导签名段（变化沿判定的输入；格式单源，发送侧只调本函数拼串）。</summary>
        public static string ChannelSignature(string skillId, int slot, int maxMs)
        {
            return "c|" + skillId + "|" + slot.ToString(CultureInfo.InvariantCulture) + "|" + maxMs.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>充能签名段（单段格式单源；宿主按 order 升序用 ";" 拼接成整串）。</summary>
        public static string ChargeSegment(int order, int remaining, int max)
        {
            return "h|" + order.ToString(CultureInfo.InvariantCulture) + "|" + remaining.ToString(CultureInfo.InvariantCulture)
                + "/" + max.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 充能变化沿差分（纯函数）：返回 cur 中「值或上限变了 / 新出现且已消耗」的 order 升序列表。
        /// 从 cur 消失（中途卸载定义）不报——远端条目由 TTL 老化自然降级。
        /// </summary>
        public static List<int> ChangedChargeOrders(Dictionary<int, SkillChargeSnapshot> prev, Dictionary<int, SkillChargeSnapshot> cur)
        {
            var changed = new List<int>();
            if (cur == null) return changed;
            foreach (var kv in cur)
            {
                SkillChargeSnapshot p;
                if (prev != null && prev.TryGetValue(kv.Key, out p))
                {
                    if (p.Remaining != kv.Value.Remaining || p.Max != kv.Value.Max) changed.Add(kv.Key);
                }
                else if (kv.Value.Remaining < kv.Value.Max)
                {
                    changed.Add(kv.Key);
                }
            }
            changed.Sort();
            return changed;
        }

        /// <summary>
        /// 充能发送候选合成（纯函数，闸门 P2-1）：变化沿分支里，若距上次充能包 ≥ 心跳周期，
        /// 把不在 <paramref name="changedOrders"/> 里的已消耗条目一并重发——否则高频变化的那条技
        /// 每次都会把全局心跳计时清零，另一条已消耗技永远得不到重发，远端 5s TTL 过期后凭空消失。
        /// 输出恒为 order 升序、无重复；changed/depleted 为 null 时按空表处理。
        /// </summary>
        public static List<int> ChargeOrdersToSend(List<int> changedOrders, List<int> depletedOrders, float now, float lastSentAt)
        {
            var result = new List<int>();
            if (changedOrders != null)
            {
                for (int i = 0; i < changedOrders.Count; i++) result.Add(changedOrders[i]);
            }
            if (now - lastSentAt >= SkillStateBitLimits.HeartbeatSeconds && depletedOrders != null)
            {
                for (int i = 0; i < depletedOrders.Count; i++)
                {
                    int order = depletedOrders[i];
                    if (!result.Contains(order)) result.Add(order);
                }
            }
            result.Sort();
            return result;
        }

        /// <summary>
        /// 标签截断（纯函数）：按距离升序取前 <paramref name="maxCount"/> 个玩家 id（距离并列按 id 升序，
        /// 保证确定性）。宿主喂 sqrMagnitude 即可（只比大小不求开方）。
        /// </summary>
        public static List<int> NearestPlayers(Dictionary<int, float> distanceById, int maxCount)
        {
            var pairs = new List<KeyValuePair<int, float>>();
            if (distanceById != null)
            {
                foreach (var kv in distanceById) pairs.Add(kv);
            }
            pairs.Sort(delegate (KeyValuePair<int, float> a, KeyValuePair<int, float> b)
            {
                int c = a.Value.CompareTo(b.Value);
                if (c != 0) return c;
                return a.Key.CompareTo(b.Key);
            });
            var result = new List<int>();
            int n = maxCount > 0 ? maxCount : 0;
            for (int i = 0; i < pairs.Count && i < n; i++) result.Add(pairs[i].Key);
            return result;
        }
    }
}
