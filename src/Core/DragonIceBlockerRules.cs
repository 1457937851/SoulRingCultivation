using System;

namespace DouluoDalu
{
    // S04 冰霜龙母「IceBlocker 冰障」真源（m14 S04 剩余技能对齐波 片 1）。
    //
    // 取证（E:/tools/dd-backlog/boss-carrier-forensics.md §四 / boss-attack-inventory.md S04 节）：
    //   原版 dragon_ice_projectile（冰球）`m_spawnOnHit = IceBlocker, chance=1, count=1`，
    //   onTerrain / onChars / onWearNTear 全 1 ⇒ **冰球命中处孵化一个冰障实体**。
    //   IceBlocker 本身是**障碍不是单位**：root=[Destructible(health=10, type=Default) + ZNetView(**persistent=1**)
    //   + StaticPhysics]，碰撞在子物件 Capsule（非 trigger），视觉 7 根 IceSpike02 + 冰蓝点光，无 Character/MonsterAI。
    //
    // 本波选**路径 B：mod 侧生成**（取舍见下），因此「什么时候该孵一个冰障」的判据必须单源在本文件：
    //   * 只认**机制层**投射物造型覆写（SkillExecutionContext.ProjectilePrefabOverride）== 原版冰球 prefab，
    //     即真身 S04 槽 1「冰晶弹幕」（BossVolleyFanProfile.ProjectilePrefab）打出来的那批弹；
    //     CSV `prefab=` 键（玩家自制技）不孵化 —— 原版只有 Boss 的冰球会留冰障。
    //   * 施法者 soulId 必须是 S04（与 m10 吐息门控同口径：按施法者身份门控，不按 plan.WuhunId，
    //     防借行武魂误产冰障——m16 之前 S08 冰霜巨人借过 S04_A04，该借行关系已随 S08 换对象退役，
    //     但「按施法者门控」这条判据不变）。
    //
    // 红线（guide §4「零新持久 ZDO 键」）：
    //   IceBlocker 的原版 prefab 自带 `ZNetView.m_persistent = 1`，直接 `Instantiate` 会在 ZNetView.Awake 里
    //   `m_zdo.Persistent = m_persistent`（ZNetView.cs:92 反编译实证）把实例写成**持久 ZDO**（进世界存档）。
    //   所以运行时走「非激活暂存实例化 → 先把 m_persistent 翻 false → 再激活」四步（见 DragonIceBlockerRuntime），
    //   把 ZDO 从出生就是非持久的；寿命由 mod TTL 接管（到期 ZNetView.Destroy 双端自毁）。
    //
    // 参数单源：TTL 直接复用实体障碍族同一档（<see cref="BossMechanicRules.ClampObstacleTtl"/> 6~8s），
    // 本文件**不复制** 6/8 字面量；冰障 HP 走原版 prefab 值（10）不注入（原版保真，玩家一下打碎）。
    // 本文件纯 Core（零 Unity），供离线 xUnit 锁门控真值表与钳制边界。

    /// <summary>
    /// S04 冰霜龙母「冰球命中孵化 IceBlocker 冰障」的判据/常量真源（零 Unity）。
    /// </summary>
    public static class DragonIceBlockerRules
    {
        /// <summary>施法者武魂 id（只认冰霜龙母本尊；其它武魂借行一律不孵化）。</summary>
        public const string SoulId = "S04";

        /// <summary>原版冰障 prefab 名（`ZNetScene.GetPrefab` 命中；资产为障碍非单位，取证见文件头）。</summary>
        public const string PrefabName = "IceBlocker";

        /// <summary>原版冰球投射物 prefab 名（= 机制层造型覆写命中值；本波孵化的唯一触发载体）。</summary>
        public const string IceProjectilePrefab = "dragon_ice_projectile";

        /// <summary>
        /// 同一施法者同时存活的冰障上限（超过则淘汰最老的一件）。
        /// 依据：真身槽 1 一轮 7 发（<see cref="BossMechanicRules"/> 的 S04_volley VolleyCount=7），
        /// 8 = 一轮 7 发全命中 + 1 件余量；原版无上限（且永不过期），mod 侧必须封顶防刷屏挡路。
        /// **这是出厂常量、不是可配值**（1.0 前不加 cfg）⇒ 运行时直读，不再提供二次钳函数
        /// （三审 V7：`ClampMaxActive(常量)` 恒等自钳已删，避免恒等层与死代码）。
        /// </summary>
        public const int MaxActivePerCaster = 8;

        /// <summary>出生点地面吸附的上抬距离（米）：冰球贴地飞行，命中点常在脚面以下。</summary>
        public const float GroundSnapLiftMeters = 4f;

        /// <summary>出生点地面吸附的下探距离（米）：山坡/台阶下方也能吸到地。</summary>
        public const float GroundSnapDropMeters = 24f;

        /// <summary>
        /// 该发冰球命中后是否孵一个冰障。
        /// <paramref name="projectilePrefabOverride"/> = 本次施放的**机制层**造型覆写（CSV prefab 键不在其内）；
        /// <paramref name="casterSoulId"/> = 施法者武魂 id。
        /// 两者任一不匹配都返回 false（不孵化、不告警 —— 绝大多数弹道走这条正常路径，不能刷日志）。
        /// </summary>
        public static bool ShouldSpawnOnHit(string projectilePrefabOverride, string casterSoulId)
        {
            if (string.IsNullOrEmpty(projectilePrefabOverride)) return false;
            if (!string.Equals(projectilePrefabOverride, IceProjectilePrefab, StringComparison.Ordinal)) return false;
            return string.Equals(casterSoulId, SoulId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 冰障寿命（秒）：实体障碍族同一档 6~8s 严钳（单源 = <see cref="BossMechanicRules.ClampObstacleTtl"/>），
        /// 默认取上限 8s —— 原版冰障永不消失（persistent），mod 侧必须给一个短期寿命才能守住「零持久 ZDO」。
        /// </summary>
        public static float TtlSeconds
        {
            get { return BossMechanicRules.ClampObstacleTtl(BossMechanicRules.MaxObstacleTtlSeconds); }
        }
    }
}
