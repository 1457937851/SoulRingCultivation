namespace DouluoDalu
{
    // ============================================================================================
    // 伤害范围可视化波次 · 视觉改造第 3 批（visual3）②：**近战演出特效的腰部高度单源**。
    // 纯核心：零 Unity / BepInEx 依赖，xUnit 直接编译断言。
    //
    // 为什么要分层（审查/后人必读）：
    //   本 Mod 的特效分两种语义，高度口径**相反**，混用会同时得罪两边：
    //     · **武器挥击演出**（扇形扫光 / 弧光 / 枪尖突刺 / 盾弧）：这是「角色挥了一记」的视觉，
    //       玩家的武器在腰部以上划过 ⇒ 特效必须与武器齐平，贴地会看起来像「从脚底冒出的地面技」。
    //     · **地面范围投影**（法阵 / 领域边界 / 环形脉冲 / 瞬时技余留轮廓）：这是「地上这一片会挨打」的
    //       诚实范围指示，越贴地越可信 ⇒ 一律用贴地间隙（RangeVfxBudgetRules.GroundGapMeters），
    //       **禁止**被本常量抬高（负向锁在 tests/RangeVfxVisual3Tests.cs 里钉死）。
    //   链弧（DdChainArcVfx）**不抬**：它是两个世界坐标点之间的能量链接（命中点之间的电弧），
    //   不是武器轨迹，抬到腰部反而会让「从哪连到哪」变得不诚实。
    // ============================================================================================

    /// <summary>
    /// 近战演出特效（武器挥击语义）的高度口径单源：抬到**腰/胸之间的武器高度**，与武器轨迹齐平。
    /// </summary>
    public static class MeleeFxRules
    {
        /// <summary>
        /// 近战演出特效的世界高度（米，自施法者脚下 y 起算）：1.0m ≈ 玩家腰部（角色身高约 1.8m）。
        /// 取值区间 [0.9, 1.1]：低于 0.9 读作「地面技」，高于 1.1 会与胸口/头部动作打架。
        /// **改这一个数 = 四类近战特效一起动**（禁在调用点再写一份字面量）。
        /// </summary>
        public const float MeleeFxHeight = 1.0f;

        /// <summary>高度合法区间下限（米）：测试与文档锚，改值须同步改区间说明。</summary>
        public const float MeleeFxHeightMin = 0.9f;

        /// <summary>高度合法区间上限（米）：同上。</summary>
        public const float MeleeFxHeightMax = 1.1f;

        /// <summary>
        /// 抬高的近战演出类名单（**判断依据逐条写死**，供源码锁与报告对账）：
        ///   · 扇形扫光 <c>DdConeSweepVfx</c> —— 战锤/大剑横扫的动作轨迹；
        ///   · 弧光 <c>DdSlashArcVfx</c> —— 剑类挥砍的月牙状残影；
        ///   · 枪尖突刺 <c>DdPierceThrustVfx</c> —— 直刺的枪/矛轨迹；
        ///   · 盾弧 <c>DdShieldVfx</c> —— 举盾格挡的架势壳（贴着身体，不在脚下）。
        /// 不在名单里的（法阵 / 领域边界 / 脉冲环 / 余留轮廓 / 链弧）一律保持原高度不动。
        /// </summary>
        public static readonly string[] RaisedClasses =
        {
            "DdConeSweepVfx", "DdSlashArcVfx", "DdPierceThrustVfx", "DdShieldVfx",
        };

        /// <summary>
        /// 保持贴地（地面范围投影语义）的类名单：**禁**被 <see cref="MeleeFxHeight"/> 抬高。
        /// 与 <see cref="RaisedClasses"/> 一起构成「抬高面」的显式边界，防后人「顺手一起抬」。
        /// </summary>
        public static readonly string[] GroundProjectionClasses =
        {
            "DdSealVfx", "DdZoneBoundaryVfx", "DdNovaRing", "DdRangeLingerVfx", "DdChannelRangeIndicator",
        };

        /// <summary>实测高度是否落在合法区间（纯函数；供文档/常量锁与改值时的自检）。</summary>
        public static bool IsInBand(float height)
        {
            return height >= MeleeFxHeightMin && height <= MeleeFxHeightMax;
        }
    }
}
