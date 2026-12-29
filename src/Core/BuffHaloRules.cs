using System;

namespace DouluoDalu
{
    // ============================================================================================
    // G8 自身增益常驻光环（伤害范围可视化波次 §5-G8）——纯核心规则层：零 Unity / BepInEx 依赖，
    // xUnit 离线直断。渲染层（src/BuffHaloRuntime.cs）只按这里的判定去摆 GameObject 与换材质。
    //
    // 为什么必须纯核心：
    //   「该不该亮、亮多亮、半径多大」全是判定，可以离线证伪；一旦把半径/透明度/淡入淡出写成
    //   Unity 层字面量，端内实调后两处各写一遍必然漂移（本仓 m18 N3 / W2b 公式自相矛盾的教训）。
    //
    // 数据单源（摸底单 2026-12-04 已定谳，本文件不另立口径）：
    //   自身增益的唯一账本 = SoulState.Ledger（StatusLedger 全仓唯一生产实例）。条目 SourceKey
    //   前缀 "skill:" 且 !IsPermanent 即「自身增益」；时长唯一权威 = StatusEntry.ExpiresAt，
    //   到期靠 Tick 轮询剔除（6.7Hz），任何查询入口都先 Tick 自洽。
    //   本文件不持有任何时间状态、不建计时器、不缓存到期时刻 —— 禁自建 TTL 是硬约束
    //   （账本才是权威；自建计时一出现，死亡/退世界/重施刷新三条路径就会与账本分叉）。
    //
    // 三闸口径（形态与优先级都写在这里，宿主只调用不判断）：
    //   ① 计数归零灭（count == 0）：引用计数语义 —— 任一自身增益在期即亮；**最晚到期者决定熄灯**
    //      （Max(ExpiresAt)），「最早到期者驱动隐藏」的字面口径已作废（规格书 §5-G8 口径决策①）。
    //   ② 死亡灭（player.IsDead()）：`skill:` 条目死亡**不清账本**（PassiveRuntime 只撤 passive/form
    //      系），所以死亡闸只能长在视觉层；**绝禁顺手清账本**（会砍掉增益时长 = 改玩法）。
    //   ③ 真身期抑制（Time.time < soul.TrueBodyUntil）：真身期角色已有双层视觉（贴地同心环 +
    //      第 7 环竖立光环，TrueBodyRingHaloRules），再叠一圈常驻光环会视觉打架（R12）——
    //      该时段归真身视觉统一裁决，光环不画。
    //   另有 cfg 单列（本波次唯一新键「自身增益光环显示」，**默认关**：尘 2026-12-04 拍板「可以不要」）：
    //   打开 = 画一圈元素色常驻光环；关掉 = 零视觉，不是零账本。
    // ============================================================================================
    public static class BuffHaloRules
    {
        // ---------- 账本口径 ----------

        /// <summary>自身增益条目在 <see cref="StatusLedger"/> 里的 SourceKey 前缀（唯一识别口径）。</summary>
        public const string SelfBuffSourcePrefix = "skill:";

        // ---------- cfg 键身份（宿主绑定行必须是字面量；这里只放节/键「身份」与出厂默认值）----------

        /// <summary>cfg 节名（本波次新增视觉节；G1/G3/G4 的范围可视化键同归此节）。</summary>
        public const string CfgSection = "范围可视化";

        /// <summary>cfg 键名：自身增益光环显示。</summary>
        public const string CfgKeyShowHalo = "自身增益光环显示";

        /// <summary>
        /// 出厂默认：**关**（尘 2026-12-04 拍板「可以不要」，追加片 C 翻默认）。纯视觉，不影响任何结算；
        /// 打开只是多画一圈，关掉只是不画。注意：老玩家 cfg 里已落盘 true，翻默认**不会**回写旧文件
        /// （BepInEx 只补缺失键）——想要默认效果得自己改 cfg 或删键重建。
        /// </summary>
        public const bool CfgDefaultShowHalo = false;

        // ---------- 几何 ----------

        /// <summary>
        /// 光环外径（世界米）。必须大于魂环常驻带最外圈
        /// （<see cref="SoulRingOrbitTimeline.PersistentRadiusBaseMeters"/> + 8 ×
        /// <see cref="SoulRingOrbitTimeline.PersistentRadiusStepMeters"/> = 1.25m，9 环满配），
        /// 否则光环会与魂环叠在一起读成「又多一个环」。1.70m 留 0.45m 净空，读作「脚下外圈」。
        /// 单位圆环网格（ProcAssets.GetOrCreateUnitTorusMesh）网格半径 = 1，故本值即 localScale。
        /// </summary>
        public const float HaloRadiusMeters = 1.70f;

        /// <summary>光环离脚底高度（米）：0.08 = 贴地细环，略高于地形防 z-fight，低于最内魂环常驻高度（0.08~0.19m 区间下沿）。</summary>
        public const float HaloHeightMeters = 0.08f;

        // ---------- 透明度曲线 ----------

        /// <summary>透明度上限（0..1）：加色发光材质下 0.55 已明显可见但不会盖住魂环细纹。</summary>
        public const float MaxAlpha = 0.55f;

        /// <summary>进场淡入时长（秒）：从 buff 生效那刻起在此时长内升到 <see cref="MaxAlpha"/>。</summary>
        public const float FadeInSec = 0.30f;

        /// <summary>退场淡出时长（秒）：剩余时长 ≤ 本值时按剩余比例线性收敛到 0（熄灯前不再跳变）。</summary>
        public const float FadeOutSec = 0.45f;

        /// <summary>alpha 归一化下限：低于此值视为已熄灭（宿主据此隐藏单例 GO，避免留一个全透明网格）。</summary>
        public const float AlphaEpsilon = 0.001f;

        /// <summary>除法下限（防 0 除；NaN 由 <see cref="Clamp01"/> 统一归 0）。</summary>
        private const float SecEpsilon = 0.0001f;

        /// <summary>
        /// 对账节拍（秒）= 宿主挂接点那个 0.15s 块（与 StatusRuntimeAdapter.Tick 同块同源）。
        /// 用途：视觉平滑每拍推进多少秒——**不是计时器**，不参与任何「多久后熄灭」的判定
        /// （熄灯只由账本的 ExpiresAt 决定）。不用 Time.deltaTime 的原因：本函数每 0.15s 才被调
        /// 一次，而 Time.deltaTime 是**上一帧**的帧时长（~0.016s），拿它推进会比预期慢 ~9 倍。
        /// </summary>
        public const float TickIntervalSeconds = 0.15f;

        /// <summary>0..1 钳制，且 **NaN 归 0**（Math.Clamp 对 NaN 返回 NaN，会把 NaN 传进材质/缩放）。</summary>
        public static float Clamp01(float value)
        {
            if (float.IsNaN(value)) return 0f;
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        /// <summary>
        /// 该 SourceKey 是否属于「自身增益」系（前缀 <see cref="SelfBuffSourcePrefix"/>，大小写敏感、
        /// 序数比较 —— 与 <see cref="StatusLedger"/> 既有的前缀查询口径逐位一致）。
        /// 注意：前缀判定不含「是否永久」，永久条目的剔除由 <see cref="StatusLedger.CountActive"/>
        /// 的 excludePermanent 缺省 true 负责（一处口径，禁两处各判一次）。
        /// </summary>
        public static bool IsSelfBuffKey(string sourceKey)
        {
            return !string.IsNullOrEmpty(sourceKey)
                && sourceKey.StartsWith(SelfBuffSourcePrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// 三闸 + cfg 真值表（纯函数，宿主只调用不判断）：
        /// <paramref name="activeCount"/> = 账本在期自身增益条目数（由 CountActive 给出，先 Tick 自洽）；
        /// <paramref name="isDead"/> = 玩家是否死亡（死亡闸只能长在视觉层，账本死亡不清）；
        /// <paramref name="trueBodyActive"/> = 是否处于武魂真身期（真身期归真身双层视觉裁决）；
        /// <paramref name="cfgEnabled"/> = cfg「自身增益光环显示」当前值。
        /// 四者任一不满足即隐藏 —— 隐藏 **不等于** 清账本，也不等于销毁单例 GO（只切可见性）。
        /// </summary>
        public static bool ShouldShow(int activeCount, bool isDead, bool trueBodyActive, bool cfgEnabled)
        {
            if (!cfgEnabled) return false;
            if (activeCount <= 0) return false;
            if (isDead) return false;
            if (trueBodyActive) return false;
            return true;
        }

        /// <summary>
        /// 目标透明度曲线（0..MaxAlpha）：
        ///   <paramref name="remainingSeconds"/> = 账本给出的「最晚到期时刻 − 现在」；
        ///   <paramref name="durationSeconds"/> = 本次增益生效时的满长估计（宿主用「观测到的最大剩余」近似，
        ///   纯显示用，**不参与任何可见性判定**，因此不构成自建 TTL）。
        /// 口径：
        ///   ① 剩余 ≤ 0 → 0（到期即灭，不靠宿主计时）；
        ///   ② 进场：elapsed = duration − remaining，在 <see cref="FadeInSec"/> 内线性升到满；
        ///      时长估计未知（duration ≤ 0）或增益本身短于 FadeInSec 时**不做进场淡入**（否则短增益永远亮不起来）；
        ///   ③ 退场：remaining ≤ <see cref="FadeOutSec"/> 时按 remaining/FadeOutSec 线性衰减到 0；
        ///   ④ 中间段恒 <see cref="MaxAlpha"/>。NaN 任意入参 → 0（绝不把 NaN 传进材质 alpha）。
        /// </summary>
        public static float AlphaFor(float remainingSeconds, float durationSeconds)
        {
            if (float.IsNaN(remainingSeconds) || float.IsNaN(durationSeconds)) return 0f;
            if (remainingSeconds <= 0f) return 0f;
            // 永久条目理论上已被 excludePermanent 挡在门外；万一漏进来也按满亮画，绝不因 inf−inf 出 NaN
            if (float.IsPositiveInfinity(remainingSeconds)) return MaxAlpha;

            float fadeIn;
            if (durationSeconds <= 0f || durationSeconds <= FadeInSec)
            {
                // 时长估计不可用，或增益本身短于淡入窗：直接按满亮进场（6.7Hz 节拍下这段也看不出淡入）
                fadeIn = 1f;
            }
            else
            {
                float elapsed = durationSeconds - remainingSeconds;
                fadeIn = Clamp01(elapsed / Math.Max(SecEpsilon, FadeInSec));
            }

            float fadeOut = Clamp01(remainingSeconds / Math.Max(SecEpsilon, FadeOutSec));
            return MaxAlpha * fadeIn * fadeOut;
        }

        /// <summary>
        /// alpha 平滑逼近（宿主每 6.7Hz 拍推进一次）：把 <paramref name="current"/> 以
        /// 「满量程 MaxAlpha 在 <paramref name="fadeSeconds"/> 秒内走完」的速率移向 <paramref name="target"/>，
        /// 用于压平 6.7Hz 节拍造成的透明度台阶（账本仍是唯一时长权威，这里只做视觉平滑）。
        /// 非有限入参一律按 0 处理；fadeSeconds ≤ 0 → 直接取 target（不做平滑）。
        /// </summary>
        public static float Approach(float current, float target, float deltaTime, float fadeSeconds)
        {
            // 两者都是**绝对 alpha**（0..MaxAlpha），与 AlphaFor 的返回值同量纲；越界/NaN 统一收敛。
            if (float.IsNaN(current) || float.IsInfinity(current)) current = 0f;
            if (float.IsNaN(target) || float.IsInfinity(target)) target = 0f;
            if (target < 0f) target = 0f;
            if (target > MaxAlpha) target = MaxAlpha;
            if (current > MaxAlpha) current = MaxAlpha;
            if (current < 0f) current = 0f;

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f) return current;
            if (float.IsNaN(fadeSeconds) || fadeSeconds <= SecEpsilon) return target;

            float step = MaxAlpha * (deltaTime / fadeSeconds);
            if (step < 0f) step = 0f;
            if (current < target)
            {
                current += step;
                return current > target ? target : current;
            }
            if (current > target)
            {
                current -= step;
                return current < target ? target : current;
            }
            return target;
        }
    }
}
