using System;

namespace DouluoDalu
{
    /// <summary>
    /// 原版「龙王陨石降临」演出的**资源名单 / 落地时长 / 落地时刻同步**单源
    /// （M8 S07 波片 5 建立，片 6.1 修正单补网络面时刻同步）。
    ///
    /// 背景：原版 Fader（青焰龙王）在祭坛召唤时会播一整套陨石演出——预兆粒子 + 震动音 + 一颗从 1000 米外斜飞过来的火球
    /// （25.014 秒后落地）+ 落地冲击音 + 镜头震动。我们只接**一处**（片 6.2 收口）：
    /// <list type="bullet">
    /// <item><b>陨石天降</b>（真身槽 3 传送技，片 6 起传送先行 + 垂直砸落）：火球 7 秒落地，与玩家垂直俯冲同帧抵达落点 =「人即陨石」。</item>
    /// <item><s>真身开启</s>：片 5 曾接过「2 秒火球 + 预兆」作进身仪式，**片 6.2 按尘 2026-12-03 拍板整段取消**
    ///   （与真身槽 3 的陨石抢戏）。`EntryFxPrefabsFor` 名单、预兆接点、2.0s 落地时长随之删除并加锁防回潮。</item>
    /// </list>
    ///
    /// 为什么名单与时长一定要在 Core（而不是散在宿主里）：宿主 `FaderEntranceFx` / `SkillSystem` / `MeteorDescentRuntime`
    /// 都引用 Unity，xUnit 加载不了；把「哪些武魂播哪些资源」「落地几秒」「远端还剩几秒落地」下沉成纯函数，
    /// 才有离线可测出点（红队 A4 同型教训：宿主层资源名/时长变异全绿）。
    ///
    /// 资源事实（`E:/tools/dd-tmp/fader-spawn/` 摸底实证，466MB CAB 反解，本波直接采信）：
    /// <list type="bullet">
    /// <item><c>fx_fader_meteorsmash</c>（ZNetScene 1268）= 火球本体：<c>MeteorSmash</c> 驱动（m_timeToLand=25.014 /
    ///   m_spawnDistance=1000 / m_spawnAngle=45），子物体 Meteor（粒子）+ 子物体 <c>sfx_fader_spawn_meteor_arrival</c>
    ///   （**自带 ZNetView + TimedDestruction(30s) + 17.014s 接近音**——全层级唯一的嵌套网络实体）+
    ///   Explosion（落地才激活）；根上还挂 <c>TimedDestruction(30s)</c> 与 <c>CamShaker(strength=2, range=50, m_delay=25.014)</c>。</item>
    /// <item><c>vfx_prespawn_fader</c>（4415）预兆粒子，原版自毁 25.014s；<c>sfx_prespawn_fader</c>（3182）预兆震动音，
    ///   自带 <c>CamShaker(continous)</c> = 一直持续震，靠宿主按时销毁收尾。</item>
    /// <item><c>sfx_fader_spawn_meteor_impact</c>（2834）落地冲击音（自毁 9s，ZSFX clip=Enemy_Father_Spawn_MeteorImpact
    ///   vol 2.0，pitch 0.9~1.1）。</item>
    /// <item><c>Fader_MeteorSmash_AOE</c>（974）= **原版伤害逻辑 prefab**（献祭 doneEffects 第一项，Instantiate(Fader) 同帧），
    ///   不是特效 ⇒ 我们**禁播**（播它 = 白送一发原版伤害）。因此它绝不进任何名单。</item>
    /// </list>
    ///
    /// 联机口径（片 6.1 终态，尘 2026-12-03 拍板「火球也全队可见，接受换包边界」）：
    /// <list type="bullet">
    /// <item><b>根 ZNetView 保留</b> ⇒ 原版同步链把火球复制给同步距离内的队友；</item>
    /// <item><b>嵌套子实体的网络面一律拔掉</b>（<see cref="MeteorArrivalChildName"/>）：本地在激活前摘、远端在
    ///   <c>ZNetView.Awake</c> 处拦（连 ZDO 都不让它建）⇒ 任何一端都不留子 ZDO（片 6 红队 S-1）；</item>
    /// <item><b>落地时刻走 ZDO 键 <see cref="MeteorLandZdoKey"/></b>（服务器时钟 ticks）⇒ 远端自己算剩余飞行、同刻引爆，
    ///   不再吃 prefab 资产默认的 25.014s（片 6 红队 S-2）；</item>
    /// <item>销毁一律走 <c>ZNetDestroyUtil.SafeDestroyZNetTree</c>（递归清 ZDO 的接口保留，主路径已是「单根、无僵尸」）。</item>
    /// </list>
    ///
    /// 换包边界（片 6.1）：**新增 ZDO 键 <see cref="MeteorLandZdoKey"/>** = 换包边界（尘已拍板）。旧客户端读不到该键时
    /// 火球仍按 25.014s 落地（不会崩，只是时间线不一致）；1.0 分发时干净树重打；ModVersion **不因此 bump**（握手指纹不含 ZDO 键）。
    /// </summary>
    public static class FaderEntranceFxRules
    {
        /// <summary>火球本体（<c>MeteorSmash</c> 驱动，落地时刻激活 Explosion 子物体）。</summary>
        public const string MeteorSmashPrefab = "fx_fader_meteorsmash";

        /// <summary>落地冲击音。</summary>
        public const string ImpactSfxPrefab = "sfx_fader_spawn_meteor_impact";

        /// <summary>
        /// 火球层级里承载**石体**的具名子物体（<c>fx_fader_meteorsmash</c> 的 <c>Meteor</c>）——片 7 实证：
        /// 它同时是「空中那颗火球的石体」与「落地时显示在落点上的那颗石头」（同一颗 mesh 粒子：网格 190 面 /
        /// 材质 <c>mat_fader_meteor</c> = 深色岩体 + 绿莹裂痕，原版按 <c>startSize = 2</c> 放大绘制）。
        /// 片 7 起空中玩家岩块改为复用这一份**网格 + 材质** ⇒ 空中与落地是同一个模型（尘 2026-12-03 端内观感）。
        /// </summary>
        public const string MeteorRockChildName = "Meteor";

        /// <summary>
        /// 原版陨石弹 prefab（Fader 的远程攻击）：<c>visual/stone</c> 是**同一颗石体**的低面数版（网格 AABB 与
        /// <see cref="MeteorRockChildName"/> 那颗逐位相同：中心 (0.294, 1.077, -0.093) / 半径 (2.104, 2.243, 3.592)），
        /// 用的是同一个 <c>mat_fader_meteor</c>，而且它本身就是 <c>MeshFilter/MeshRenderer</c> 用法 —— 片 7 取石体
        /// 模型的**第一级兜底源**（火球的 <c>Meteor</c> 子物体若被改名/移除，仍能取到同一颗石头）。
        /// </summary>
        public const string MeteorProjectilePrefab = "projectile_meteor_fader";

        /// <summary>
        /// 空中岩块的**最长边目标尺寸（米）**：片 7 之前的程序化球体口径 = 「球（直径 1）× localScale(1.5, 1.35, 1.6)」
        /// ⇒ 约 <b>1.6m</b> 最长边。原版石体裸网格是 4.21×4.49×7.18m（CAB 实证 <c>m_LocalAABB</c>），照搬会是一颗
        /// 7 米长的巨岩挡满屏幕 ⇒ 按最长边归一到这个目标尺寸（屏幕上与旧口径同量级）。
        /// </summary>
        public const float MeteorAirRockLongestEdgeMeters = 1.6f;

        /// <summary>
        /// 网格最长边低于它就判为「拿不到有效 bounds」（退化阈值，见 <see cref="ResolveAirRockUniformScale"/>）。
        /// </summary>
        public const float MeteorAirRockDegenerateExtentMeters = 0.01f;

        /// <summary>陨石天降落地爆炸视效（自带 10s TimedDestruction + CamShaker 1.34）。</summary>
        public const string LandingHitFxPrefab = "fx_fader_meteor_hit";

        /// <summary>陨石天降落地吼叫视效（自带 7s TimedDestruction + CamShaker 0.5）。</summary>
        public const string LandingRoarFxPrefab = "fx_Fader_Roar";

        /// <summary>
        /// 火球自带 <c>CamShaker</c> 的强度上限（片 5.1 修正单 A-4）。
        ///
        /// 为什么必须钳：<b><c>GameCamera.AddShake</c> 是「取最大」语义，不是相加</b>（反编译 GameCamera.cs：
        /// <c>intensity = strength × (1 − max(1,d)/range)</c>，只有大于当前强度才覆写），而最终镜头摆幅又取
        /// <c>intensity³</c>（<c>GetAttenuatedShakeIntensity</c>）。原版火球自带 <c>strength = 2.0 / range = 50</c> ⇒
        /// 玩家脚下的有效强度 ≈1.96、摆幅 ≈7.53、持续 ≈1.96s；而本波之前落地帧的峰值来自 <c>fx_fader_meteor_hit</c>
        /// 自带的 1.34（≈1.31 / ≈2.26 / ≈1.31s）。不钳就是**约 3.3 倍峰值摆幅 + 1.5 倍时长**，比旧双屏震的总量还大。
        /// 钳到 1.0 后火球那一下回落到 ≈0.98（摆幅 ≈0.94），不再抬高峰值，只补一个「砸地」短震。
        /// 注：区间不是「删 fx_Fader_Roar 少 0.5」——它的 0.5 从来被取最大语义盖住，那是空操作。
        /// **片 6.1：远端克隆的 CamShaker 是 prefab 原值 2.0，必须在引爆那一刻同样钳到本上限**（不能只钳本地）。
        /// </summary>
        public const float MeteorShakeStrengthCap = 1f;

        /// <summary>
        /// 长寿命 spawn 的**兜底**销毁时刻（秒）。只在 prefab 根本没有 <c>TimedDestruction</c> 时才会用到
        /// （正常路径的寿命 = prefab 自带 timeout，在激活前被读走接管；火球 30s / 落地视效 10s·7s / 冲击音 9s）。
        /// 它的唯一作用是防「将来游戏版本把 TimedDestruction 拿掉」之后粒子永久驻留。
        /// </summary>
        public const float BackupDestroySeconds = 32f;

        /// <summary>
        /// 陨石火球「**落地时刻**」同步用的 ZDO 键（片 6.1，尘 2026-12-03 拍板「火球也全队可见，接受换包边界」）。
        ///
        /// 值是 <c>DateTime.Ticks</c>（long，**服务器时钟** <c>ZNet.instance.GetTime()</c>）：两端读的是同一台
        /// 服务器的时钟，天然对齐，不需要传「飞多久」（传时长反而要把网络延迟算进去）。
        ///
        /// **为什么必须新增这个键**：<c>MeteorSmash.m_timeToLand</c> 是 prefab 资产字段、**不走 ZDO** ⇒ 远端克隆
        /// 永远用资产默认 25.014s 飞行（片 6 红队 S-2：队友时间线上 7s 你的爆炸 → 25s 又炸一发）。
        /// 只有把落地时刻放进 ZDO，远端才能自己算出「还剩多久落地」并在同一刻引爆。
        ///
        /// **换包边界**：旧客户端不认识这个键也不会崩（ZDO 多一个字段而已），只是仍按 25s 落地；
        /// 1.0 分发时干净树重打；ModVersion 不因此 bump（握手指纹不含 ZDO 键）。
        /// 键名是**字面量单源**：ZDO 键按 <c>GetStableHashCode()</c> 匹配，改一个字符两端就对不上。
        /// </summary>
        public const string MeteorLandZdoKey = "dd_meteor_land";

        /// <summary>
        /// 火球层级里的**嵌套网络实体**名（原版 <c>fx_fader_meteorsmash</c> 的子物体：自带 ZNetView + TimedDestruction(30s)
        /// + 一条按原版 25s 飞行配时的 17.014s 接近音）。片 6.1 的网络面方案把它当成**具名目标**处理：
        /// 本地在激活前摘掉它的网络面（ZNetView/TimedDestruction）并重定时音效；远端克隆在 <c>ZNetView.Awake</c> 处
        /// 拦住它的 ZDO 创建（连建都不建 ⇒ 零僵尸）。名字是原版 prefab 的常量，两端必须一致。
        /// </summary>
        public const string MeteorArrivalChildName = "sfx_fader_spawn_meteor_arrival";

        /// <summary>
        /// 远端算出的剩余飞行时长下限（秒）：ZDO 里的落地时刻已经过去（网络延迟/掉帧）时用它——让火球**立刻落地**，
        /// 而不是给一个 ≤ 0 的 <c>m_timeToLand</c>（那会让 <c>MeteorSmash.Update</c> 的 <c>m_timer / m_timeToLand</c> 变成 ±Inf/NaN）。
        /// </summary>
        public const float MeteorLandMinRemainingSeconds = 0.05f;

        /// <summary>
        /// 剩余飞行时长的**上限（秒）**：超过它说明 ZDO 里的时刻或服务器时钟离谱（脏键/时钟漂移），不再当真，
        /// 回落调用方给的时长（本地是 Core 单源的 7s，远端是资产值）——宁可退化成旧行为，也不把一颗火球飞上几分钟。
        /// </summary>
        public const float MeteorLandMaxFlightSeconds = 60f;

        /// <summary>
        /// 陨石天降火球落地耗时（秒）单源 = **俯冲时长本身**（火球必须与玩家垂直俯冲同帧抵达落点 =「人即陨石」，
        /// 所以两个时长只能是同一个数，改一个另一个自动跟随）。
        /// 片 6.2：接点 A（真身开启 2.0s）取消后，这里不再需要 <c>bool</c> 分支，宿主禁写 7.0f 字面量（源码锁在案）。
        /// </summary>
        public static float MeteorDescentLandSeconds
        {
            get { return MeteorDescentRules.MeteorDescentDurationSeconds; }
        }

        /// <summary>
        /// 施放端算「落地时刻」（服务器时钟 ticks，写进 ZDO 的就是这个值）。纯函数，零 Unity。
        /// <paramref name="nowTicks"/> ≤ 0（时钟不可用）或时长非法 ⇒ 返回 0 = **不写键**（远端退化成资产时长，不崩）。
        /// </summary>
        public static long ResolveLandDeadlineTicks(long nowTicks, float landSeconds)
        {
            if (nowTicks <= 0) return 0;
            if (float.IsNaN(landSeconds) || landSeconds <= 0f) return 0;
            return nowTicks + (long)(landSeconds * TimeSpan.TicksPerSecond);
        }

        /// <summary>
        /// 两端统一：把「ZDO 里的落地时刻」换算成本端该给 <c>MeteorSmash.m_timeToLand</c> 的**剩余飞行秒数**。
        /// <list type="bullet">
        /// <item>键缺失/时钟不可用（≤0）⇒ 原样返回 <paramref name="fallbackSeconds"/>（未知=不当我们的火球）；</item>
        /// <item>已过点（剩余 ≤ 0，网络延迟/掉帧）⇒ <see cref="MeteorLandMinRemainingSeconds"/>（立刻落地，不喂 NaN）；</item>
        /// <item>剩余超过 <see cref="MeteorLandMaxFlightSeconds"/> ⇒ 判为脏键，回落 <paramref name="fallbackSeconds"/>；</item>
        /// <item>其余 ⇒ 真实剩余秒数。</item>
        /// </list>
        /// 宿主把它加上「已经飞了多久」再写进 <c>m_timeToLand</c>（<c>MeteorSmash.Update</c> 的进度是
        /// <c>m_timer / m_timeToLand</c>，所以总时长口径必须是「已飞 + 剩余」）。
        /// </summary>
        public static float ResolveFlightSeconds(long landTicks, long nowTicks, float fallbackSeconds)
        {
            if (landTicks <= 0 || nowTicks <= 0) return fallbackSeconds;
            long delta = landTicks - nowTicks;
            if (delta <= 0) return MeteorLandMinRemainingSeconds;
            double seconds = (double)delta / TimeSpan.TicksPerSecond;
            if (seconds > MeteorLandMaxFlightSeconds) return fallbackSeconds;
            return (float)seconds;
        }

        /// <summary>
        /// 到点判定（服务器时钟）：**两端共用的唯一引爆判据**。键缺失/时钟不可用 ⇒ 永不引爆（返回 false），
        /// 由 <c>MeteorSmash</c> 自己的资产时长兜底（旧行为），绝不因为脏数据提前炸。
        /// </summary>
        public static bool ShouldIgniteMeteor(long landTicks, long nowTicks)
        {
            if (landTicks <= 0 || nowTicks <= 0) return false;
            return nowTicks >= landTicks;
        }

        /// <summary>
        /// 片 7：把原版石体网格归一到玩家尺度用的**统一缩放**（纯函数，零 Unity）。
        /// 取值 = <c>targetLongestEdge / max(|x|,|y|,|z|)</c>（最长边对齐旧程序化口径的
        /// <see cref="MeteorAirRockLongestEdgeMeters"/>），三轴等比 ⇒ 岩块形状不被拉伸。
        ///
        /// 退化保护（**绝不把 0/NaN/Inf 喂进 <c>localScale</c>**——那会让岩块永久隐形或变成无穷大）：任一边 NaN/Inf、
        /// 最长边 ≤ <see cref="MeteorAirRockDegenerateExtentMeters"/>、目标尺寸 ≤ 0 或 NaN ⇒ 返回 1（不缩放）。
        /// 宁可留一颗原尺寸巨岩（看得见、可诊断），也不静默把视觉做成 0 或 NaN。
        /// </summary>
        public static float ResolveAirRockUniformScale(float sizeX, float sizeY, float sizeZ, float targetLongestEdgeMeters)
        {
            if (float.IsNaN(sizeX) || float.IsNaN(sizeY) || float.IsNaN(sizeZ)) return 1f;
            if (float.IsInfinity(sizeX) || float.IsInfinity(sizeY) || float.IsInfinity(sizeZ)) return 1f;
            if (float.IsNaN(targetLongestEdgeMeters) || float.IsInfinity(targetLongestEdgeMeters)) return 1f;
            if (targetLongestEdgeMeters <= 0f) return 1f;

            float longest = sizeX;
            if (sizeY > longest) longest = sizeY;
            if (sizeZ > longest) longest = sizeZ;
            if (longest <= MeteorAirRockDegenerateExtentMeters) return 1f;

            return targetLongestEdgeMeters / longest;
        }
    }
}
