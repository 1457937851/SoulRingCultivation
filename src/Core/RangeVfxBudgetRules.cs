using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 G2（R1 主体 / D3 落地）：**常驻范围特效**的纯核心规则层。
    // 纯核心：零 Unity / BepInEx / Harmony / Jotunn 引用，xUnit 直接编译断言。
    //
    // 两份视觉、两套生命周期（三层分治里的「真实几何层」，规格书 §4）：
    //   ① 领域常驻边界（DdZoneBoundaryVfx，宿主 = dd_primitive_zone / dd_primitive_trap 子节点）
    //      —— 尺寸 = 宿主 `_radius` 字段（已含 mul），**禁再乘、禁钳制**；与宿主同生死、无独立 TTL；
    //         挂起期由宿主 SetActive(false)（显隐消费 ShouldSuspend 同一判定）；恒定 alpha 呼吸 ±10%。
    //   ② 瞬时技范围余留轮廓（DdRangeLingerVfx）—— 尺寸 = G1 `RangeGeometry` 快照逐字段
    //      （扇 = Range×mul/Angle、圆 = Radius×mul、线 = Length×mul/Width×mul），前 70% 恒亮、
    //      后 30% 线性淡出，1.8s 自毁，并发帽 8 FIFO。引导技（ChannelHold）与领域/陷阱（PersistentZone）
    //      不出瞬时轮廓：前者归 G4，后者已有常驻边界本体（见 ShouldSpawnLinger 注释三条理由）。
    //
    // 本文件只放**常量真源 + 纯函数**：alpha 曲线、呼吸曲线、cfg 收敛、并发帽 FIFO 账本。
    // 宿主层（src/RangeVfx.cs）与 cfg 读取（SkillGovernanceConfig）都从这里取缺省值，
    // 禁在渲染层/cfg 绑定处再写一份 1.8f / 0.7f / 8 / 0.05f（文档↔常量锁 G5 钉这一条）。
    // ============================================================================================

    /// <summary>
    /// 范围可视化常量与纯函数（G2）。取值全部为「视觉预算」而非结算参数：
    /// 改这里只影响看得见的东西，不改变任何伤害/选敌/联机行为。
    /// </summary>
    public static class RangeVfxBudgetRules
    {
        // ---------------- cfg（节名 + 缺省值单源） ----------------

        /// <summary>
        /// cfg 节名（本波次新增的视觉节；G8 的「自身增益光环显示」同归此节，键名各自独立）。
        /// 宿主绑定处（SkillGovernanceConfig.Bind）与本常量必须同值，源码锁钉住。
        /// </summary>
        public const string CfgSection = "范围可视化";

        // ---------------- ① 领域常驻边界 ----------------

        /// <summary>边界恒定 alpha（呼吸的基准值）。乘 1.1 上限后仍 &lt; 1，不会因呼吸把环闪爆。</summary>
        public const float BoundaryAlpha = 0.42f;

        /// <summary>边界 alpha 呼吸幅度（±10%，规格书 §5-G2 硬指标）。</summary>
        public const float BoundaryBreathAmplitude = 0.1f;

        /// <summary>边界呼吸频率（Hz；0.35 ⇒ 一个完整呼吸约 2.86 秒，慢到不抢视线）。</summary>
        public const float BoundaryBreathHz = 0.35f;

        /// <summary>
        /// 贴地间隙（米）：边界环与地面之间抬这么高，避免与原版地面贴片 z-fighting。
        /// 瞬时技余留轮廓复用同一常量（同为贴地线框，两处抬同高才不会被看成一高一低）。
        /// </summary>
        public const float GroundGapMeters = 0.05f;

        /// <summary>领域边界显示开关缺省值（cfg `领域边界显示` 的回落值）。</summary>
        public const bool DefaultBoundaryEnabled = true;

        /// <summary>领域法阵粒子开关缺省值（cfg `[范围可视化] 领域法阵粒子` 的回落值；每人自选，默认开）。</summary>
        public const bool DefaultParticlesEnabled = true;

        // ---------------- ② 瞬时技范围余留轮廓 ----------------

        /// <summary>余留总时长（秒；规格书定值 1.8s）。</summary>
        public const float LingerSeconds = 1.8f;

        /// <summary>恒亮段占比（前 70% 恒 alpha，后 30% 线性淡出）。</summary>
        public const float LingerHoldAlphaFraction = 0.7f;

        /// <summary>余留轮廓恒亮段 alpha（淡出段从它线性降到 0）。</summary>
        public const float LingerAlpha = 0.55f;

        /// <summary>余留轮廓并发上限（FIFO：第 9 个 spawn 淘汰最旧的）。</summary>
        public const int LingerMaxConcurrent = 8;

        /// <summary>
        /// cfg 手改的并发上限天花板：手改 cfg 不能把一个「防刷爆」的帽子改到失控
        /// （超出按本值收敛，与 SkillGovernanceLimitValues.Sanitize 同思路）。
        /// </summary>
        public const int LingerMaxConcurrentCeiling = 32;

        /// <summary>余留时长下限（秒；cfg 填 0.01 这类值按 0.2 收敛，短于它等于看不见）。</summary>
        public const float LingerMinSeconds = 0.2f;

        /// <summary>余留时长上限（秒；cfg 手填 60s 会长期糊屏，按 10s 收敛）。</summary>
        public const float LingerMaxSeconds = 10f;

        // ---------------- 纯函数：alpha 曲线 ----------------

        /// <summary>
        /// 余留轮廓 alpha 曲线（纯函数，规格书「前 70% 恒 alpha、后 30% 线性淡出」）：
        ///   t ≤ 0        ⇒ <see cref="LingerAlpha"/>（起手恒亮；负 t 视为 0）
        ///   0 &lt; t ≤ 0.7 ⇒ <see cref="LingerAlpha"/>（恒亮段）
        ///   0.7 &lt; t &lt; 1 ⇒ 线性降到 0
        ///   t ≥ 1 / NaN / Infinity ⇒ 0（生命周期终点，调用方据此自毁）
        /// </summary>
        public static float LingerAlphaAt(float t)
        {
            if (float.IsNaN(t) || float.IsInfinity(t) || t >= 1f) return 0f;
            if (t <= LingerHoldAlphaFraction) return LingerAlpha;
            float fade = (t - LingerHoldAlphaFraction) / (1f - LingerHoldAlphaFraction);
            return LingerAlpha * (1f - fade);
        }

        /// <summary>
        /// 边界呼吸 alpha（纯函数）：基准 <see cref="BoundaryAlpha"/> × (1 + 0.1·sin(2π·f·t + phase))，
        /// 值域严格落在基准的 ±10% 带内（测试扫点断言）。时间/相位是垃圾输入时回落基准值（不闪不炸）。
        /// </summary>
        public static float BoundaryAlphaAt(float timeSeconds, float phaseOffset)
        {
            if (float.IsNaN(timeSeconds) || float.IsInfinity(timeSeconds)) return BoundaryAlpha;
            if (float.IsNaN(phaseOffset) || float.IsInfinity(phaseOffset)) phaseOffset = 0f;
            double wave = Math.Sin(2.0 * Math.PI * BoundaryBreathHz * timeSeconds + phaseOffset);
            return BoundaryAlpha * (1f + BoundaryBreathAmplitude * (float)wave);
        }

        // ---------------- 纯函数：cfg 收敛 ----------------

        /// <summary>
        /// 余留秒数收敛：NaN/Infinity ⇒ 默认 1.8；≤ 0 ⇒ 0（= 关闭范围余留，玩家显式要关就真关）；
        /// 其余钳进 [<see cref="LingerMinSeconds"/>, <see cref="LingerMaxSeconds"/>]。
        /// </summary>
        public static float SanitizeLingerSeconds(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return LingerSeconds;
            if (value <= 0f) return 0f;
            if (value < LingerMinSeconds) return LingerMinSeconds;
            if (value > LingerMaxSeconds) return LingerMaxSeconds;
            return value;
        }

        /// <summary>
        /// 并发帽收敛：≤ 0 ⇒ 默认 8（0 当「关闭」没有意义——那是关余留开关的活）；
        /// 超过 <see cref="LingerMaxConcurrentCeiling"/> ⇒ 收敛到天花板。
        /// </summary>
        public static int SanitizeConcurrency(int value)
        {
            if (value <= 0) return LingerMaxConcurrent;
            return value > LingerMaxConcurrentCeiling ? LingerMaxConcurrentCeiling : value;
        }

        /// <summary>
        /// 本发施放是否出余留轮廓（纯谓词，G2 验收的「跳过分支」单源）。三条排除理由：
        ///   · 引导技（<see cref="SkillDelivery.ChannelHold"/>）归 G4——引导期有专用双层指示器，不叠瞬时轮廓；
        ///   · 领域/陷阱（<see cref="SkillDelivery.PersistentZone"/>）已有自己的常驻边界（本片本体）——再叠一圈
        ///     1.8s 淡出快照环无信息增量；且 linger 是**施放瞬间快照**（不跟随），follow_caster 域会留一圈
        ///     「鬼影环」；工坊自定义域若 delivery.radius ≠ targeting.radius，linger 会画错半径（所见非所伤）；
        ///   · 秒数 ≤ 0 = 玩家显式关了。
        /// 判据吃 <see cref="SkillDelivery"/> 枚举（禁按中文技能名判类型——W2b 既有纪律）。
        /// </summary>
        public static bool ShouldSpawnLinger(SkillDelivery delivery, float lingerSeconds)
        {
            return ShouldSpawnLinger(delivery, false, lingerSeconds);
        }

        /// <summary>
        /// 同上，但认得「引导触发 + 载体」这套新编码（批 B2/B3）：引导×投射物的 `delivery.Kind` 是 `Projectile`，
        /// 只按枚举判会给它**多画一圈**瞬时轮廓——而引导期已经有 G4 的专用双层指示器（内圈进度 + 外圈落点），
        /// 再叠一圈 1.8s 淡出快照就是三重同信息。
        /// <para>判据来源：调用方传运行期 <c>DeliveryPlan.IsChannel</c>（引导单源，含 legacy `ChannelHold` 与修饰键），
        /// **不**在这里再拼一份「是不是引导」的条件。</para>
        /// </summary>
        public static bool ShouldSpawnLinger(SkillDelivery delivery, bool isChannel, float lingerSeconds)
        {
            if (isChannel) return false;            // 引导（含引导×投射物新编码）归 G4，不叠瞬时轮廓
            if (delivery == SkillDelivery.ChannelHold) return false;
            if (delivery == SkillDelivery.PersistentZone) return false;
            return lingerSeconds > 0f;
        }
    }

    /// <summary>
    /// 余留轮廓并发帽窗口（纯数据、零 Unity；**不是**实体账本 DdEntityLedger，纯视觉件不入实体账）：
    /// FIFO —— 满帽时淘汰**最旧**的句柄，
    /// 句柄由本窗口发号（1 起，0 = 未登记）。渲染层只按 `evicted` 销毁对应 GameObject，
    /// 淘汰策略本身不在渲染层重算（规格书「并发帽纯函数」验收项）。
    /// </summary>
    public sealed class RangeVfxLingerWindow
    {
        private readonly List<int> _fifo = new List<int>();   // 最旧在前
        private int _nextHandle = 1;

        /// <summary>当前活跃条目数（≤ 生效的帽）。</summary>
        public int Count { get { return _fifo.Count; } }

        /// <summary>活跃句柄快照（最旧在前；测试与长局探针用）。</summary>
        public IReadOnlyList<int> ActiveHandles { get { return _fifo; } }

        /// <summary>
        /// 申请一个槽位：满帽时先把最旧句柄摘下来并经 <paramref name="evicted"/> 交还
        /// （调用方负责销毁对应视觉件）。返回新句柄（恒 &gt; 0）。
        /// </summary>
        public int Acquire(int capacity, out int evicted)
        {
            evicted = 0;
            int cap = capacity < 1 ? 1 : capacity;
            if (_fifo.Count >= cap)
            {
                evicted = _fifo[0];
                _fifo.RemoveAt(0);
            }
            int handle = _nextHandle;
            _nextHandle = _nextHandle == int.MaxValue ? 1 : _nextHandle + 1;
            _fifo.Add(handle);
            return handle;
        }

        /// <summary>归还句柄（自毁/被淘汰后调；重复归还与未知句柄静默忽略）。</summary>
        public void Release(int handle)
        {
            if (handle > 0) _fifo.Remove(handle);
        }

        /// <summary>清零（出世界/重置用；句柄发号也回 1，避免长局发号器无限膨胀）。</summary>
        public void Clear()
        {
            _fifo.Clear();
            _nextHandle = 1;
        }
    }
}
