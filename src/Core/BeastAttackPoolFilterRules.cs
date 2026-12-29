namespace DouluoDalu
{
    // ============================================================================================
    // 真身 · 怪物招池剔除判据（**唯一真源**，纯 Core 零 UnityEngine / 零 BepInEx / 零 try-catch）
    //
    // 规格真源：
    //   · 兽波：`.scratch/mp-a13-keys/spec-truebody-rework-v2.md` §2.9（B1 · 口径卡 K10 定稿）
    //     「剔 7 条，池 62→55」：
    //       ① 非攻击动作（`m_attackType == None`，嘲讽）——4 条：B06#1 / B18#0 / B20#3 / B23#1
    //       ② 飞行开关（`m_toggleFlying == true`）  ——2 条：B16#0 起飞 / B16#1 降落
    //       ③ 命中生成真怪（弹体的「命中时生成」指向带 `SpawnAbility` 的生成器）——1 条：B20#1 产卵
    //     **★保留不剔**：巨魔砸地 B08#1 / B17#1（口径卡 P1＝「接」，不是召唤：它的生成物是 `Aoe`，无
    //     `SpawnAbility`）、灰巨人回身砸 B27#4（K14 端内实证打得到人）。
    //   · Boss 波（施工单 BA1）：`spec-boss-truebody-v1.1.md` §2.2.1 / §2.2.3 / §2.2.6
    //     ＋`decision-supplement-n1n2.md` K-B5 / K-B10 / K-B11 / K-B12 / K-B13 —— 新增 4 类（Boss 47 条）：
    //       ④ 弹体本身是生成器（读弹体**根组件**，禁 GetComponentInChildren）：
    //          ④a 根 `SpawnAbility` ∧ 生成物含 `Character`（刷敌对怪）→ 剔（S02#0 / S08#6）
    //          ④b 根 `TeleportAbility` / `TriggerSpawnAbility`（动作载体）→ 剔（S06#0 / S06#3）
    //          ④c 根 `SpawnAbility` ∧ 生成物是 Projectile/Aoe 伤害载体 → **Keep + TakeoverPending**（禁剔；
    //             S05#1 / S07#0/#6/#8/#9/#10 / S08#5 七条留 BA3 接管）
    //       ⑤ `Attack.m_spawnOnTrigger` 非空 → **Keep + TakeoverPending**（S05#2 新星，留 BA3 接管；禁剔）
    //       ⑥ 三处 spawnOnHit 的**直接生成物**（禁递归）带 `ZNetView.persistent=true` → 剔；
    //         **豁免白名单 `{IceBlocker}`**（K-B5：S04#4 冰球 16 发留下的冰障 ttl30 自毁＋persistent=1，保留）
    //         ＋ **剥离白名单豁免**（B17 投掷：弹体 ∈ `BossPoolStripWhitelist` 时其 spawnOnHit 池路径会剥
    //         ⇒ 直接靶不再生成 ⇒ ⑥ 同样豁免留池）
    //       ⑦ 弹体根 `Aoe` ∧ `m_useAttackSettings == 0` → **Keep + TakeoverPending**（S07#5 吐息，留 BA3；禁剔）
    //     ＋③ 剥离豁免（K-B10）：弹体在剥离白名单 `{SeekerQueen_projectile_spit}` 内时 ③ 豁免（留池，
    //       「剥离待接线」——实际剥 m_spawnOnHit 的 Prefix 归 BA4）。
    //
    // 判据**按机制不按技能名**（钉技能名会随数据漂移失效）。所有事实由宿主（`BeastAttackPool`）从 prefab
    // 读出后按值传入，本文件只做纯判定、不碰 Unity 对象。白名单/产品表在 `BossPoolCarouselExclusions.cs`。
    //
    // ★为什么「非攻击动作」那条要写 `&& !toggleFlying`（读三遍再改）：
    //   邪蛛 B16 的起飞/降落两条**既是 `attackType == None` 又是 `toggleFlying == true`**（原版飞行开关
    //   本来就走 `DoNonAttack`）。若 `None` 判据写成无条件，飞行开关判据就成了「被 None 吞掉的死分支」——
    //   把它删掉池子一条不少、变异锁没牙（规格 O-11 要求「去飞行开关判据 ⇒ 池 55→57 必红」）。
    //   加上 `&& !toggleFlying` 后三类判据**互不重叠**（4 + 2 + 1 = 7，与规格逐类条数逐字吻合）：
    //   删任何一条，对应条目就回到池里 ⇒ 快照锁必红。
    //
    // ★新判据的优先级与兽池 55 零变化（L-24 生死线）：
    //   ① → ② → ③（含白名单）→ ④（a/b/c）→ ⑥（含豁免）→ 其余 Keep。新类 ④/⑤/⑦ 在兽池 62 条上命中 0；
    //   ⑥ 只命中 B16#1 seeker_land（直接被 ① 先剔、不在 55 条内，且 IceBlocker 在白名单内双重不误伤）。
    //   ⇒ 兽池 55 条逐条不变（`BeastAttackPoolFilterRulesTests` 反向守卫逐条钉死）。
    // ============================================================================================

    /// <summary>
    /// 宿主读出的事实：这条招**命中时生成**的物件属于哪一类（宿主看 prefab 上的组件，Core 只认这个枚举）。
    /// </summary>
    public enum BeastAttackSpawnOnHitKind
    {
        /// <summary>没有「命中时生成」（`m_spawnOnHit` 全空）。</summary>
        None = 0,

        /// <summary>
        /// 有「命中时生成」，但生成物**不带** `SpawnAbility`——例：砸地的 `troll_groundslam_aoe`（`Aoe` 范围伤）、
        /// 冰墙 `IceBlocker`（`Destructible`）。**不属于召唤，不剔**。
        /// </summary>
        Other = 1,

        /// <summary>
        /// 生成物**带** `SpawnAbility` ⇒ 命中会真的孵出怪物。例：产卵 `gjall_egg_projectile → gjall_egg_spawn`
        /// （`SpawnAbility`：壁虱幼体 1 只、上限 8）。**属于召唤类，剔**（剥离白名单内弹体除外，见 K-B10）。
        /// </summary>
        SpawnAbility = 2,
    }

    /// <summary>
    /// 宿主读出的**弹体根组件**类别（`atk.m_attackProjectile` 根上的 `GetComponent&lt;T&gt;`，**禁 InChildren**）。
    /// 对应规格 §2.2.1 的 ④（生成器）与 ⑦（弹体根 Aoe 固定伤害）。
    /// </summary>
    public enum BeastAttackProjectileRootKind
    {
        /// <summary>无弹体，或弹体根不是下列任何一类（异常 prefab，按干净弹体处理）。</summary>
        None = 0,

        /// <summary>普通 `Projectile`（吃武器/玩家属性伤害，不剔）。</summary>
        Projectile = 1,

        /// <summary>弹体根是 `Aoe`（⑦ 只在 `m_useAttackSettings == 0` 时标待接管）。</summary>
        Aoe = 2,

        /// <summary>弹体根是 `SpawnAbility`（④：生成物类别由 <see cref="BeastAttackSpawnedTargetKind"/> 定 a/c）。</summary>
        SpawnAbility = 3,

        /// <summary>弹体根是 `TeleportAbility`（④b 动作载体：把玩家本体瞬移，无伤害）。</summary>
        TeleportAbility = 4,

        /// <summary>弹体根是 `TriggerSpawnAbility`（④b 动作载体：触发场景预置刷怪点）。</summary>
        TriggerSpawnAbility = 5,
    }

    /// <summary>
    /// `SpawnAbility.m_spawnPrefab` 里**直接生成物**的类别（宿主读生成物 prefab 的根组件）。
    /// </summary>
    public enum BeastAttackSpawnedTargetKind
    {
        /// <summary>没有生成物 / 未读。</summary>
        None = 0,

        /// <summary>生成物含 `Character`（含 `Humanoid`）⇒ ④a 刷敌对怪物。</summary>
        Character = 1,

        /// <summary>生成物是 `Projectile` / `Aoe` 伤害载体（④c 固定伤害，留池待接管）。</summary>
        DamageCarrier = 2,

        /// <summary>其它（未知生成物类型）：保守留池待接管（禁静默剔）。</summary>
        Other = 3,
    }

    /// <summary>剔除判定的结果（<see cref="Keep"/> 之外的值都进剔除日志，便于端内归因）。</summary>
    public enum BeastAttackPoolVerdict
    {
        /// <summary>留在池里。</summary>
        Keep = 0,

        /// <summary>飞行开关招（`m_toggleFlying`）。</summary>
        FlightToggle = 1,

        /// <summary>非攻击动作（`attackType == None` 且不是飞行开关；嘲讽类，真无伤）。</summary>
        NonAttack = 2,

        /// <summary>命中生成真怪（生成物带 `SpawnAbility`；剥离白名单内弹体豁免）。</summary>
        SummonOnHit = 3,

        /// <summary>④a 弹体根 `SpawnAbility` ∧ 生成物含 `Character`（刷敌对怪物）。</summary>
        HostileSpawn = 4,

        /// <summary>④b 弹体根 `TeleportAbility` / `TriggerSpawnAbility`（动作载体，非攻击招）。</summary>
        ActionCarrier = 5,

        /// <summary>⑥ 命中生成持久实体（直接生成物 `ZNetView.persistent=true`，不在豁免白名单）。</summary>
        PersistentOnHit = 6,
    }

    /// <summary>
    /// 「留池 + 待接管」的标记（**不是**剔除：④c / ⑤ / ⑦ 三条都 Keep，留给 BA3 二级载体伤害接管）。
    /// </summary>
    public enum BeastAttackTakeoverPending
    {
        /// <summary>不需接管。</summary>
        None = 0,

        /// <summary>④c 弹体根 `SpawnAbility` 生成固定伤害载体（Projectile/Aoe）。</summary>
        SpawnedDamageCarrier = 1,

        /// <summary>⑤ `Attack.m_spawnOnTrigger` 生成固定伤害载体。</summary>
        SpawnOnTrigger = 2,

        /// <summary>⑦ 弹体根 `Aoe` 且 `m_useAttackSettings == 0`（吃 prefab 固定伤害，不吃玩家属性）。</summary>
        PrototypeAoeFixedDamage = 3,
    }

    /// <summary>
    /// 宿主从 prefab 读出的**一条招的全部事实**（喂 <see cref="BeastAttackPoolFilterRules.Classify"/>；
    /// 值类型、纯数据、无 Unity 引用 ⇒ Core 可离线直测）。
    /// </summary>
    public struct BeastAttackPoolFacts
    {
        /// <summary>`(int)atk.m_attackType`（用 <see cref="MonsterAttackKind"/> 的 int 常量）。</summary>
        public int AttackType;

        /// <summary>`atk.m_toggleFlying`。</summary>
        public bool ToggleFlying;

        /// <summary>三处 spawnOnHit（shared / attack / 弹体 Projectile）是否指向带 SpawnAbility 的生成器。</summary>
        public BeastAttackSpawnOnHitKind SpawnOnHitKind;

        /// <summary>三处 spawnOnHit 的**直接生成物**是否带 `ZNetView.persistent == true`（不递归）。</summary>
        public bool SpawnOnHitDirectPersistent;

        /// <summary>直接生成物 prefab 名（⑥ 豁免白名单按名比对；无则空串；多个用 `,` 连接）。</summary>
        public string SpawnOnHitDirectName;

        /// <summary>弹体 prefab 名（③ 剥离白名单按名比对；无则空串）。</summary>
        public string ProjectilePrefabName;

        /// <summary>弹体根组件类别（④ / ⑦ 用；读 `GetComponent&lt;T&gt;` 只看根）。</summary>
        public BeastAttackProjectileRootKind ProjectileRootKind;

        /// <summary>`SpawnAbility` 生成物类别（仅 <see cref="BeastAttackProjectileRootKind.SpawnAbility"/> 时有意义）。</summary>
        public BeastAttackSpawnedTargetKind SpawnedTargetKind;

        /// <summary>弹体根 `Aoe.m_useAttackSettings`（仅根是 Aoe 时有意义；默认 true＝吃武器，不误伤）。</summary>
        public bool ProjectileAoeUseAttackSettings;

        /// <summary>`atk.m_spawnOnTrigger != null`（⑤）。</summary>
        public bool SpawnOnTriggerPresent;

        /// <summary>
        /// 只有兽波三判据事实的构造器（其余新事实取「不命中」缺省值：无弹体 / 无生成物 / 不持久 /
        /// 无 spawnOnTrigger / Aoe useAttackSettings=true）。旧三参数真值表与兽池观测表可用它保持原口径。
        /// </summary>
        public static BeastAttackPoolFacts Basic(int attackType, bool toggleFlying,
            BeastAttackSpawnOnHitKind spawnOnHitKind)
        {
            BeastAttackPoolFacts f = new BeastAttackPoolFacts();
            f.AttackType = attackType;
            f.ToggleFlying = toggleFlying;
            f.SpawnOnHitKind = spawnOnHitKind;
            f.SpawnOnHitDirectPersistent = false;
            f.SpawnOnHitDirectName = "";
            f.ProjectilePrefabName = "";
            f.ProjectileRootKind = BeastAttackProjectileRootKind.None;
            f.SpawnedTargetKind = BeastAttackSpawnedTargetKind.None;
            f.ProjectileAoeUseAttackSettings = true;
            f.SpawnOnTriggerPresent = false;
            return f;
        }
    }

    /// <summary>
    /// 怪物招池剔除判据（纯函数）。宿主 `BeastAttackPool.AppendWeapon` 在 `IsUsable` / noproj 守卫之后调用
    /// <see cref="Classify(BeastAttackPoolFacts)"/>，**宿主不得另写第二份判据**（源码锁：`BeastAttackPool.cs`
    /// 里不许出现 `MonsterAttackKind.None` 的字面比较）。
    /// </summary>
    public static class BeastAttackPoolFilterRules
    {
        /// <summary>
        /// 判一条招该留还是该剔（顺序即优先级：① 飞行开关 → ② 非攻击 → ③ 命中生成真怪 → ④ 弹体生成器 →
        /// ⑥ 命中生成持久实体 → 留）。④c / ⑤ / ⑦ 是**留池**（由 <see cref="ClassifyTakeoverPending"/> 标待接管）。
        /// <para>输入是**宿主读出的事实**（prefab 字段的镜像），不碰 Unity 对象。</para>
        /// </summary>
        public static BeastAttackPoolVerdict Classify(BeastAttackPoolFacts facts)
        {
            // ① 飞行开关：原版 `Attack.OnAttackTrigger` 会把施法者（＝玩家的克隆体）强行起飞/降落，
            //    不是攻击招 ⇒ 剔（K10）。判在最前面：B16 那两条同时也是 attackType==None。
            if (facts.ToggleFlying) return BeastAttackPoolVerdict.FlightToggle;

            // ② 非攻击动作（嘲讽）：原版 `DoNonAttack` 分支不打任何伤害（`ApplyOurDamage` 覆写 m_damages 也没用）
            //    ⇒ 按下去 = 白按一次 ⇒ 剔（K10）。`&& !toggleFlying` 的用途见文件头。
            if (facts.AttackType == MonsterAttackKind.None && !facts.ToggleFlying) return BeastAttackPoolVerdict.NonAttack;

            // ③ 命中生成真怪：生成物带 `SpawnAbility` ⇒ 命中真的孵怪（有 AI / 掉落 / 上限）⇒ 剔（K10）。
            //    `Other`（砸地 Aoe / 冰墙 Destructible）**不剔**（P1 砸地保留接属性）。
            //    ★剥离白名单（K-B10）：名单内弹体（SeekerQueen_projectile_spit）池路径会剥 m_spawnOnHit
            //    （BA4 接线）⇒ 此处豁免，判 Keep（`IsStripPending` 为 true ⇒ 标「剥离待接线」）。
            if (facts.SpawnOnHitKind == BeastAttackSpawnOnHitKind.SpawnAbility
                && !BossPoolStripWhitelist.Contains(facts.ProjectilePrefabName))
                return BeastAttackPoolVerdict.SummonOnHit;

            // ④ 弹体本身是生成器（只看弹体**根组件**；GetComponent<T>，禁 InChildren）。
            if (facts.ProjectileRootKind == BeastAttackProjectileRootKind.SpawnAbility)
            {
                // ④a 刷敌对怪物：生成物含 Character ⇒ 剔（S02#0 召根 15 只 / S08#6 召触手 9 只）。
                if (facts.SpawnedTargetKind == BeastAttackSpawnedTargetKind.Character)
                    return BeastAttackPoolVerdict.HostileSpawn;
                // ④c 生成伤害载体（Projectile/Aoe 或未知类型）⇒ **留池 + 待接管**（禁一刀切剔）。
                return BeastAttackPoolVerdict.Keep;
            }
            // ④b 动作载体：TeleportAbility（把玩家瞬移）/ TriggerSpawnAbility（触发预置刷怪点）⇒ 剔。
            if (facts.ProjectileRootKind == BeastAttackProjectileRootKind.TeleportAbility
                || facts.ProjectileRootKind == BeastAttackProjectileRootKind.TriggerSpawnAbility)
                return BeastAttackPoolVerdict.ActionCarrier;

            // ⑥ 命中生成持久实体：三处 spawnOnHit 的**直接生成物**（禁递归）带 ZNetView.persistent=true ⇒ 剔。
            //    ★豁免白名单 `{IceBlocker}`（K-B5）：S04#4 冰球的冰障 ttl30 自毁、不是永久残留 ⇒ 留池。
            //    兽池 B16#1 seeker_land 也命中本条（共用 dragon_ice_projectile），但它已被 ① 先剔、且同在白名单。
            //    ★剥离白名单豁免（B17 投掷补）：弹体 ∈ `BossPoolStripWhitelist` ⇒ 池路径 Prefix（BA4 三门控）
            //    已把 `m_spawnOnHit` 剥成 null ⇒ 命中不会生成持久实体 ⇒ 与 ③ 同口径豁免留池
            //    （`trollsnow_throw` 的弹体 trollsnow_throw_projectile → 持久雪松原木，剥后保留投掷招）。
            if (facts.SpawnOnHitDirectPersistent
                && !SpawnOnHitPersistentWhitelist.Contains(facts.SpawnOnHitDirectName)
                && !BossPoolStripWhitelist.Contains(facts.ProjectilePrefabName))
                return BeastAttackPoolVerdict.PersistentOnHit;

            // ⑤ spawnOnTrigger / ⑦ 弹体根 Aoe 且 useAttackSettings=0 都**不剔**（Keep，待接管见下一方法）。
            return BeastAttackPoolVerdict.Keep;
        }

        /// <summary>是否剔除（= <see cref="Classify(BeastAttackPoolFacts)"/> 不是 <see cref="BeastAttackPoolVerdict.Keep"/>）。</summary>
        public static bool IsExcluded(BeastAttackPoolFacts facts)
        {
            return Classify(facts) != BeastAttackPoolVerdict.Keep;
        }

        /// <summary>兼容重载：只有兽波三判据事实（其余新事实取缺省「不命中」值）。</summary>
        public static BeastAttackPoolVerdict Classify(int attackType, bool toggleFlying,
            BeastAttackSpawnOnHitKind spawnOnHitKind)
        {
            return Classify(BeastAttackPoolFacts.Basic(attackType, toggleFlying, spawnOnHitKind));
        }

        /// <summary>兼容重载：只有兽波三判据事实。</summary>
        public static bool IsExcluded(int attackType, bool toggleFlying, BeastAttackSpawnOnHitKind spawnOnHitKind)
        {
            return IsExcluded(BeastAttackPoolFacts.Basic(attackType, toggleFlying, spawnOnHitKind));
        }

        /// <summary>
        /// 这条（**留池**的）招是否属于「固定伤害载体、待 BA3 接管」：④c / ⑤ / ⑦ 三选一。
        /// <para>先过 <see cref="Classify(BeastAttackPoolFacts)"/>：被剔的招谈不上接管（返回 None）。</para>
        /// </summary>
        public static BeastAttackTakeoverPending ClassifyTakeoverPending(BeastAttackPoolFacts facts)
        {
            if (Classify(facts) != BeastAttackPoolVerdict.Keep) return BeastAttackTakeoverPending.None;

            // ④c 弹体根 SpawnAbility 生成伤害载体（S05#1 陨石 / S07 裂隙·火墙·陨石 / S08#5 冰刺雨）。
            if (facts.ProjectileRootKind == BeastAttackProjectileRootKind.SpawnAbility)
                return BeastAttackTakeoverPending.SpawnedDamageCarrier;

            // ⑤ Attack.m_spawnOnTrigger 非空（S05#2 新星）。
            if (facts.SpawnOnTriggerPresent)
                return BeastAttackTakeoverPending.SpawnOnTrigger;

            // ⑦ 弹体根 Aoe 且 m_useAttackSettings==0（S07#5 吐息；bonemass_aoe 是 =1 ⇒ 不命中）。
            if (facts.ProjectileRootKind == BeastAttackProjectileRootKind.Aoe
                && !facts.ProjectileAoeUseAttackSettings)
                return BeastAttackTakeoverPending.PrototypeAoeFixedDamage;

            return BeastAttackTakeoverPending.None;
        }

        /// <summary>
        /// ③ 剥离待接线标记（K-B10）：弹体在剥离白名单内且命中会生成真怪 ⇒ 当前判据已豁免留池，
        /// 实际剥 `m_spawnOnHit` 的 Prefix 归 BA4。宿主据此打一行「剥离待接线」日志；BA4 接线后语义不变。
        /// </summary>
        public static bool IsStripPending(BeastAttackPoolFacts facts)
        {
            return facts.SpawnOnHitKind == BeastAttackSpawnOnHitKind.SpawnAbility
                && BossPoolStripWhitelist.Contains(facts.ProjectilePrefabName);
        }

        /// <summary>
        /// 判定结果的 wire 名（只用于**日志回显**，禁写成数据格式灌进四表/内置库）：
        /// <c>keep</c> / <c>flight_toggle</c> / <c>non_attack</c> / <c>summon_on_hit</c> /
        /// <c>hostile_spawn</c> / <c>action_carrier</c> / <c>persistent_on_hit</c>。
        /// </summary>
        public static string VerdictWire(BeastAttackPoolVerdict verdict)
        {
            switch (verdict)
            {
                case BeastAttackPoolVerdict.Keep: return "keep";
                case BeastAttackPoolVerdict.FlightToggle: return "flight_toggle";
                case BeastAttackPoolVerdict.NonAttack: return "non_attack";
                case BeastAttackPoolVerdict.SummonOnHit: return "summon_on_hit";
                case BeastAttackPoolVerdict.HostileSpawn: return "hostile_spawn";
                case BeastAttackPoolVerdict.ActionCarrier: return "action_carrier";
                case BeastAttackPoolVerdict.PersistentOnHit: return "persistent_on_hit";
                default: return "unknown";
            }
        }

        /// <summary>
        /// 「待接管」标记的 wire 名（只用于日志回显）：
        /// <c>none</c> / <c>spawned_damage_carrier</c> / <c>spawn_on_trigger</c> / <c>prototype_aoe_fixed_damage</c>。
        /// </summary>
        public static string PendingWire(BeastAttackTakeoverPending pending)
        {
            switch (pending)
            {
                case BeastAttackTakeoverPending.None: return "none";
                case BeastAttackTakeoverPending.SpawnedDamageCarrier: return "spawned_damage_carrier";
                case BeastAttackTakeoverPending.SpawnOnTrigger: return "spawn_on_trigger";
                case BeastAttackTakeoverPending.PrototypeAoeFixedDamage: return "prototype_aoe_fixed_damage";
                default: return "unknown";
            }
        }
    }
}
