namespace DouluoDalu
{
    /// <summary>
    /// 环绕朝向（`delivery_params.orbit_facing`）的四种取值——**纯视觉**语义。
    /// <para>wire 词表单源 = <see cref="SkillChannelCarrierRules.OrbitFacingWireNames"/>（aim/up/down/outward）；
    /// 本枚举只给运行期一个不碰字符串的强类型落点，禁在别处再写第二份词表。</para>
    /// </summary>
    public enum SkillOrbitFacingMode
    {
        /// <summary>`aim`：剑尖指向准星落点（每帧现算，各剑朝向收敛到同一个点）。</summary>
        TowardAim = 0,

        /// <summary>`up`：剑尖朝上（模型 +Y 向上 = 恒等姿态，只吃环绕偏航）。</summary>
        Up = 1,

        /// <summary>`down`：剑尖朝下（绕本地 Z 翻 180°，= 旧万剑归宗的环绕姿态）。</summary>
        Down = 2,

        /// <summary>`outward`：剑尖沿「圆心 → 剑体」半径朝外。</summary>
        Outward = 3
    }

    /// <summary>
    /// 模块组装化批 B3：**通用引导环绕**的纯数学/纯判据单源（零 Unity 类型，宿主只做 Vector3/Quaternion 装换）。
    /// <para>
    /// 为什么数学必须落在 Core：环绕是「同一套常量 + 同一套朝向规则」被三处消费（旧万剑归宗视觉、
    /// 新通用生成器、测试锁）。散在宿主里就必然出现「测试测的是 A、端内跑的是 B」的漂移；
    /// 抽到这里后宿主只剩 <c>SkillOrbitVisualRules.OffsetAt → new Vector3(...)</c> 这种逐字装换。
    /// </para>
    /// <para>
    /// <b>常量来源</b>：半径 1.0 / 中心抬升 1.35 / 角速 2.2 / 浮动 0.2（频率 3Hz）/ 朝下翻 180°
    /// 全部实读自 <c>src/SkillProjectiles.cs</c> 里 DdChargedSwords.Update 的环绕段（B3 施工时逐位核对，
    /// 数值零改动）——新生成器因此与旧万剑归宗看起来是同一个圈，而不是两个手感。
    /// </para>
    /// <para>
    /// <b>边界</b>：本类**只管表现**（位置 / 朝向 / 过渡曲线）。伤害、命中、结算、投送一律不在此处——
    /// 环绕件是纯视觉件，禁把任何 gameplay 判定塞进来（负控锁 <c>OrbitVisual_HasNoGameplayCalls</c> 钉死）。
    /// </para>
    /// </summary>
    public static class SkillOrbitVisualRules
    {
        // ============================================================================================
        // ① 环绕几何常量（与旧万剑归宗逐位一致；改这里 = 同时改新旧两条视觉，禁单点改）
        // ============================================================================================

        /// <summary>环绕半径（米）。</summary>
        public const float OrbitRadiusMeters = 1.0f;

        /// <summary>环绕圆心相对施法者脚底的抬升（米）——剑圈在腰胸之间。</summary>
        public const float OrbitCenterHeightMeters = 1.35f;

        /// <summary>环绕角速度（弧度/秒）：2.2 ⇒ 约 2.86 秒转一圈。</summary>
        public const float OrbitAngularSpeedRad = 2.2f;

        /// <summary>上下浮动幅度（米）。</summary>
        public const float OrbitBobAmplitudeMeters = 0.2f;

        /// <summary>上下浮动频率（Hz 量纲，进 sin 的角速度系数）。</summary>
        public const float OrbitBobFrequency = 3.0f;

        /// <summary>朝下姿态的翻转角（度，绕本地 Z）：模型 +Y 为剑尖 ⇒ 翻 180° 剑尖朝下。</summary>
        public const float FacingDownFlipDegrees = 180.0f;

        /// <summary>
        /// 发射瞬间的**朝向过渡时长**（秒）：环绕姿态 → 齐射前向的插值窗口。
        /// 纯手感值（0.2s ≈ 一次挥剑的前摇感），无 gameplay 影响；旧万剑归宗没有这段（它是「剑直接变弹」），
        /// 新生成器加它是为了让「环绕中的剑」和「飞出去的弹」在同一帧上不硬切。
        /// </summary>
        public const float FireTransitionSeconds = 0.2f;

        /// <summary>
        /// 环绕体数量上限。取 13 = 万剑归宗「6 秒 / 0.5 tick 的 13 发」口径（含终段），
        /// 超过这个数不但没有参照物，也没人分得清——多出来的 count 不画。
        /// </summary>
        public const int MaxVisualSwords = 13;

        // ============================================================================================
        // ② 是否该起环绕视觉（纯判据；宿主不再自己拼条件）
        // ============================================================================================

        /// <summary>
        /// 该投送是否要起**通用环绕视觉**：引导（含 legacy `channel_hold` 与引导修饰键）+ 载体为投射物
        /// + `guide_orbit=1`。
        /// <para>三条缺一不可：引导外的投射物没有「绕身」语义；非投射物载体由各自的节奏派发，
        /// 环绕件没有「发射」这一拍可以对上；`guide_orbit` 是作者显式开关（缺省关）。</para>
        /// <para>注意：legacy 万剑归宗（`delivery=channel_hold`，无载体）由 <c>DdChargedSwords</c> 自己的
        /// 聚剑视觉负责，本判据对它恒 false —— 两条视觉不会同时出现。</para>
        /// </summary>
        public static bool IsEnabled(DeliveryPlan delivery)
        {
            if (delivery == null) return false;
            if (!delivery.IsChannel) return false;
            if (delivery.Kind != SkillDelivery.Projectile) return false;
            return delivery.GuideOrbit;
        }

        /// <summary>环绕体数量（吃作者 `count`，钳 [1, <see cref="MaxVisualSwords"/>]）。</summary>
        public static int VisualCount(DeliveryPlan delivery)
        {
            int count = delivery == null ? 1 : delivery.Count;
            if (count < 1) count = 1;
            if (count > MaxVisualSwords) count = MaxVisualSwords;
            return count;
        }

        // ============================================================================================
        // ③ 位置（角度 / 偏移）—— 旧环绕段的逐位等价重写
        // ============================================================================================

        /// <summary>
        /// 第 <paramref name="index"/> 把剑在 <paramref name="time"/> 时刻的环绕角（弧度）。
        /// 公式 = <c>time × 角速 + index × 2π / count</c>（均匀分布，count 至少按 1 算防除零）。
        /// </summary>
        public static float AngleAt(float time, int index, int count)
        {
            int safeCount = count > 0 ? count : 1;
            return time * OrbitAngularSpeedRad + index * (float)System.Math.PI * 2f / safeCount;
        }

        /// <summary>
        /// 第 <paramref name="index"/> 把剑相对**环绕圆心**的偏移（米）。
        /// x/z 走环绕圆，y 走上下浮动（每把剑相位错开 index，看起来像鱼群而不是整体升降）。
        /// </summary>
        public static void OffsetAt(float time, int index, int count, out float x, out float y, out float z)
        {
            float angle = AngleAt(time, index, count);
            x = (float)System.Math.Cos(angle) * OrbitRadiusMeters;
            y = (float)System.Math.Sin(time * OrbitBobFrequency + index) * OrbitBobAmplitudeMeters;
            z = (float)System.Math.Sin(angle) * OrbitRadiusMeters;
        }

        /// <summary>环绕偏航角（度）：喂 Euler 的 Y 分量（旧实现 <c>ang × Rad2Deg</c> 的同一算式）。</summary>
        public static float YawDegrees(float angle)
        {
            return angle * (float)(180.0 / System.Math.PI);
        }

        // ============================================================================================
        // ④ 朝向（四值词表 + 过渡曲线）
        // ============================================================================================

        /// <summary>
        /// wire → 朝向模式。**词表不在这里**：先经 <see cref="SkillChannelCarrierRules.TryParseOrbitFacing"/>
        /// 归一（缺词表外的值一律 false），再映射成枚举；缺键 / 脏值由调用方回落缺省
        /// （= <see cref="SkillChannelCarrierRules.OrbitFacingDefault"/> = `down`，2026-12-11 裁决；旧文写 `aim` 已作废）。
        /// </summary>
        public static bool TryResolveFacing(string wire, out SkillOrbitFacingMode mode)
        {
            mode = SkillOrbitFacingMode.TowardAim;
            string canonical;
            if (!SkillChannelCarrierRules.TryParseOrbitFacing(wire, out canonical)) return false;
            if (string.Equals(canonical, SkillChannelCarrierRules.OrbitFacingUp, System.StringComparison.Ordinal))
            {
                mode = SkillOrbitFacingMode.Up;
                return true;
            }
            if (string.Equals(canonical, SkillChannelCarrierRules.OrbitFacingDown, System.StringComparison.Ordinal))
            {
                mode = SkillOrbitFacingMode.Down;
                return true;
            }
            if (string.Equals(canonical, SkillChannelCarrierRules.OrbitFacingOutward, System.StringComparison.Ordinal))
            {
                mode = SkillOrbitFacingMode.Outward;
                return true;
            }
            // aim（或未来新增但未接线的值）⇒ 瞄准收敛，是四个里最不会「看起来坏了」的兜底
            return true;
        }

        /// <summary>
        /// 朝向过渡的插值权重：<paramref name="sinceFire"/> = 距上一次发射的秒数。
        /// 返回 1 = 完全朝发射方向，0 = 完全环绕姿态；线性衰减（曲线复杂度对 0.2s 的窗口没有意义）。
        /// </summary>
        public static float FireTransitionBlend(float sinceFire)
        {
            if (sinceFire <= 0f) return 1f;
            if (sinceFire >= FireTransitionSeconds) return 0f;
            return 1f - sinceFire / FireTransitionSeconds;
        }
    }
}
