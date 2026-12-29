using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M2 四张 |-CSV 的强类型原语契约（纯核心层，零 Unity / BepInEx / Harmony / Jotunn 引用）
    // 见 docs/adr/0005、docs/adr/0007、.scratch/m2-skills-and-balance/issues/03
    // ============================================================================================

    /// <summary>选目标原语：8 种（`targeting` 列）+ M8-26c 新增「无」（编辑器删卡真删回写，additive 追加）。</summary>
    public enum SkillTargeting
    {
        Self,
        AlliesRadius,
        EnemyFrontSingle,
        EnemyCone,
        EnemyCircleSelf,
        EnemyCirclePoint,
        EnemyLine,
        WorldTerrain,
        None
    }

    /// <summary>
    /// 投送形态原语：8 种基线 + M8-04c 新增「赋能」+ M8-26c 新增「无」（编辑器删卡真删回写，additive 追加）
    /// + melee-qi 新增第 11 种「挥砍释放」（`swing_launch`，2026-12-05 拍板：**物理位置在 None 之后**、
    /// 序数 = 10，既有 10 项 0..9 逐位不变 —— 序数稳定优先于「物理末尾哨兵」的位置美观，见 spec §5.1/§5.2）。
    /// 赋能 = 施放不发射，进入赋能态窗口内每次合格攻击携带效果块（G29/H5）。
    /// </summary>
    public enum SkillDelivery
    {
        Instant,
        Projectile,
        ChainJump,
        DashMove,
        PersistentZone,
        ChannelHold,
        ReactiveWindow,
        Empower,
        None
    }

    /// <summary>
    /// `projectile` 投送形态的弹道预设：5 种（`delivery_params` 的 `pattern`）。
    /// 只描述弹道造型与命中口径，伤害与效果仍由 payload 决定（ADR-0005 正交原则）。
    /// </summary>
    public enum SkillProjectilePattern
    {
        /// <summary>直线单向弹道（缺省；最朴素的一颗飞行物）。</summary>
        Linear,
        /// <summary>扇形散射：`count` 决定弹数（总散射角现固定为多射弹自动散开的 12°；`spread_deg` 键已随 R4a 真删）。</summary>
        Spread,
        /// <summary>穿透弹道：`pierce=1` 时不因首次命中销毁，可贯穿多个目标。</summary>
        Pierce,
        /// <summary>命中溅射：`splash_radius` 决定命中点周围的次生伤害半径。</summary>
        Splash,
        /// <summary>月牙剑气预设：沿用现有 `SpawnCrescent` 的造型与约 83° 半角。</summary>
        Crescent
    }

    /// <summary>
    /// 效果负载原语：11 种（`payloads` 列内的一项；第 10 种 summon 由 M8-09 追加），
    /// 第 11 种 teleport_targets 由 M8-R3-c/D6 追加（**只登记 schema，权威执行归 13/14 单**）。
    /// </summary>
    public enum SkillPayloadKind
    {
        Damage,
        Dot,
        HealResource,
        ApplyBuff,
        ApplyDebuff,
        Cleanse,
        BreakTerrain,
        SetCooldownOrFlag,
        AllyDamageShare,
        /// <summary>M8-09：召唤（本地剪影幻影，零 ZDO；参数 count/duration/scale/formation/radius）。</summary>
        Summon,
        /// <summary>
        /// M8-R3-c/D6：**传送目标**（把被选中的目标挪到 `destination_mode` 指定的地方）。
        /// 08 单先交 schema（词表 / 全局+per-kind 白名单 / 中文标签 / 解析 / lint 值域），
        /// **权威执行由 13c（G3）实装**：服务器校验 → 目标 owner 客户端执行
        /// （<see cref="SkillTeleportRuntime"/> + <c>DdTeleportTargetsRequest/Deliver/Result</c>）。
        /// 自身位移不走本 kind（走 `delivery=dash_move` + `destination_mode`，08 单已实装）。
        /// 键集（per-kind 放行）：`destination_mode`（四态，`none` 不收）/ `radius` / `count`。
        /// </summary>
        TeleportTargets,
        /// <summary>
        /// melee-empower-qi：**发射投射物**（近战赋能命中时从刀锋发射剑气；第 12 种载荷）。
        /// S1 片交 schema（词表 / 全局+per-kind 白名单 / 语法层值域 / 符号键族 / 中文标签 / 落种 / 预算折入 /
        /// lint 值域），S2 片接执行端（原 `SkillLaunchProjectileRuntime` 单入口，运行期已随 R3b-2b 留口批删）。
        /// 键集（per-kind 放行 = 14 枚，判据单源 <see cref="SkillLaunchProjectileRules"/>）：
        /// `direction` / `speed` / `distance` / `min_distance` / `radius` / `count` / `pierce` /
        /// `pattern` / `prefab` / `scale` / `ratio` / `type` / `stagger` / `knockback`；
        /// 弹道形态键（fall/gravity/homing/bounce/lifetime/spawn_height/splash_radius/spread_deg）
        /// 与压制窗/变速键（suppress_vanilla_ms/tempo_*）**故意不放行**。
        /// 全键有缺省 ⇒ 必需键表为空（<see cref="PayloadRequiredKeys.ForKind"/> 返回空集）。
        /// </summary>
        LaunchProjectile,
        /// <summary>
        /// C 波 · S4 · C3（伤害重定向）：**你受伤时把伤害转出去**（第 13 种载荷；两变体共用一族运行时）。
        /// 键集（per-kind 放行 = 5 枚，判据单源 <see cref="DamageRedirectRules"/>）：
        /// `redirect_mode`（必填，`to_enemies` / `to_buildings`）/ `ratio` / `radius` / `count` / `self_take_pct`。
        /// 语义口径（片 4c-1 均分，推翻 R3 的 A3「吃满」）：**每只目标吃 `total × ratio / count`**（均分，
        /// 目标间总量守恒 = `total × ratio`）；自身承受 = 怪变体 `total × (1−ratio)`（由 ratio 直算）、
        /// 建筑变体 `total × self_take_pct`。count 只决定「分给几只」，不放大大盘。
        /// `per_target_cap` 键**已撤销**（R3），禁以任何形式复活。
        /// 必需键：`redirect_mode`（无模式 = 不知道分给谁）。
        /// </summary>
        DamageRedirect,
        /// <summary>
        /// C 波 · S6 · C6：**脚下平台**（空中漫步 / 水上行走；第 14 种载荷）。
        /// 执行器 `switch (p.Kind)` 无 default ⇒ 本 kind 天然被跳过，靠 `special_handler=foot_platform` 消费：
        /// 纯本地 GameObject（零 ZNetView / 零 ZDO / 零 RPC），开关存续即存在。
        /// 键集（per-kind 放行 = 3 枚，判据单源 <see cref="FootPlatformRules"/>）：
        /// `platform_mode`（air|water，缺省 air）/ `platform_thickness`（米，钳 0.1~0.5）/ `descend_speed`（米/秒，钳 0.5~8）。
        /// 全键有缺省 ⇒ 必需键表为空。
        /// </summary>
        FootPlatform,
        /// <summary>
        /// C 波 · S6 · C7：**多段跳**（第 15 种载荷）。
        /// 同样无执行器分支，靠 `special_handler=air_jump` + `Character.Jump` Prefix 消费：
        /// 开关开启期间空中按跳可再蹬一脚（扣魂力 + 走原版体力）。
        /// 键集（per-kind 放行 = 3 枚，判据单源 <see cref="AirJumpRules"/>）：
        /// `air_jump_count`（段数，钳 1~5，缺省 2）/ `air_jump_spirit`（每次魂力，≥0，缺省 20）/
        /// `air_jump_up_speed`（米/秒，钳 3~12，缺省 7.0）。全键有缺省 ⇒ 必需键表为空。
        /// </summary>
        AirJump
        // 片 4a-1R（尘裁决二 / 规格 §15 B4）：第 16 种载荷 `execute` **退役** —— 处决是伤害的条件效果修饰，
        // 挂 damage 块属性（v4 damage.execute=1 + hp_threshold + scale=处决倍率），不设独立块。
        // v3 语法面（wire 名/必需键/白名单/全局键）同批删除；前 15 项序数与 wire 名一字不动。
        // 注：`finisher_window.execute`（SkillDefV3Json 的 bool）是**另一概念**（运行期窗口开关），不受影响。
    }

    /// <summary>
    /// 扩展钩子：6 个（`special_handler` 列）；<see cref="None"/> 表示无钩子（空串 / `none`）。
    /// <para>模块组装化批 B5b：战斗 4 值（`ally_damage_share` / `special_traversal` / `death_ward_seal` /
    /// `orbit_weapon_volley`）**硬退役**——它们的能力全部转由通用模块承载（投射物/引导/位移/`apply_buff death_ward`），
    /// 枚举成员与 wire 名一并摘除（旧定义撞新词表 ⇒ 用户自定义库**逐条拒收**，见 <see cref="SkillLegacyRejectRules"/>）。
    /// 退役批 R4b：CSV 侧墓碑容忍已摘空（<see cref="SkillV2Enums.RetiredSpecialHandlerNames"/> 恒为 0 值）。</para>
    /// </summary>
    public enum SkillSpecialHandler
    {
        None,
        ValheimWorldHook,
        SpawnObstacle,
        ConjureFood,
        /// <summary>C 波 · S6 · C6：脚下平台（空中漫步 / 水上行走）。</summary>
        FootPlatform,
        /// <summary>C 波 · S6 · C7：多段跳。</summary>
        AirJump,
        /// <summary>
        /// D 波 · S1：**制作工坊**（第 10 个真实钩子；W16 天工锤 D1/D4/D5/D6 的持续能力）。
        /// <para>为什么不复用 `valheim_world_hook`：`WorldHookGate.BypassesWorkbenchGate` 恒 false
        /// 是「任何世界钩子不得绕工作台门槛」的铁律，而 D1 的产品语义就是「免工作台制作」——
        /// 给它独立一族，铁律继续为真（规格 §0.7 裁决 A1）。</para>
        /// <para>能力状态**挂在开关态上**（SkillToggleRuntime.IsActive）⇒ 手动关 / 魂力耗尽 / 死亡 /
        /// 换魂 / 退世界 / 定义卸载六条失效白送。零 ZDO / 零 RPC / 零存档：制作是纯本地系统（§0.6）。</para>
        /// <para>换包边界：旧端 `SkillV2Enums` 词表无此值 ⇒ 挂它的定义在旧端整条被拒收（§0.5）。</para>
        /// </summary>
        CraftWorkshop
    }

    /// <summary>被动作用模式：5 种（`mode` 列）。</summary>
    public enum PassiveMode
    {
        /// <summary>常驻：无需任何触发器，`trigger` 必须为 none。</summary>
        Permanent,
        /// <summary>条件：依赖状态条件（半血 / 背击 / 脱战）。</summary>
        Conditional,
        /// <summary>事件：由战斗事件驱动（命中 / 受击）。</summary>
        Event,
        /// <summary>光环：对半径内队友常驻生效。</summary>
        Aura,
        /// <summary>真身联动：平时小额常驻 + 70 级武魂真身期间激活。</summary>
        TrueBodyLink
    }

    /// <summary>
    /// 被动事件触发器：10 个事件/条件触发器 + <see cref="None"/>（仅常驻）。
    /// 15b 增补 <see cref="OnKill"/>/<see cref="OnBlock"/>/<see cref="OnDodge"/>（事件挂接点施工核实见 PassiveRuntime）。
    /// </summary>
    public enum PassiveTrigger
    {
        None,
        HpBelow,
        Backstab,
        OnHit,
        OnHitTaken,
        OutOfCombat,
        AllyAura,
        TrueBodyActive,
        // 15b：击杀/格挡/翻滚事件（原版符号：Character 死亡结算 ApplyDamage 死亡边沿、Humanoid.BlockAttack、Player.UpdateDodge）
        OnKill,
        OnBlock,
        OnDodge
    }

    /// <summary>
    /// 枚举线序列名（CSV 单元格里逐字书写的字符串）与强类型解析器。
    /// 一律大小写敏感、不做中文别名兼容——表格写错就报错，不允许静默兜底。
    /// </summary>
    public static class SkillV2Enums
    {
        public static readonly IReadOnlyList<string> TargetingNames = new[]
        {
            "self", "allies_radius", "enemy_front_single", "enemy_cone",
            "enemy_circle_self", "enemy_circle_point", "enemy_line", "world_terrain", "none"
        };

        public static readonly IReadOnlyList<string> DeliveryNames = new[]
        {
            "instant", "projectile", "chain_jump",
            "dash_move", "persistent_zone", "channel_hold", "reactive_window", "empower", "none"
        };

        public static readonly IReadOnlyList<string> PayloadKindNames = new[]
        {
            "damage", "dot", "heal_resource", "apply_buff", "apply_debuff", "cleanse",
            "break_terrain", "set_cooldown_or_flag", "ally_damage_share", "summon",
            // M8-R3-c/D6：传送目标（schema 定义；他人目标权威执行归 13/14）
            "teleport_targets",
            // melee-empower-qi S1：发射投射物（第 12 项，追加在尾部；既有 11 项序数/wire 名一字不动）
            "launch_projectile",
            // C 波 · S4 · C3：伤害重定向（第 13 项，同样只追加在尾部；前 12 项的序数与 wire 名一字不动）
            "damage_redirect",
            // C 波 S6：第 14/15 项（脚下平台 / 多段跳）同样追加在尾部——既有 13 项序数/wire 名一字不动
            "foot_platform", "air_jump"
            // 片 4a-1R：第 16 项 execute 已退役（处决并入 damage 块属性，规格 §15 B4）
        };

        /// <summary>
        /// 6 个真实钩子的线序列名（不含 none / 空串）。
        /// <para>模块组装化批 B5b：由 10 收口到 6 —— 战斗 4 值（`ally_damage_share` / `special_traversal` /
        /// `death_ward_seal` / `orbit_weapon_volley`）随模块组装化硬退役；`SkillPayloadKind.AllyDamageShare`
        /// **是另一个概念（载荷 kind，仍然开放）**，不要与本清单的退役 wire 名混读。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> SpecialHandlerNames = new[]
        {
            "valheim_world_hook", "spawn_obstacle", "conjure_food",
            // C 波 S6：脚下平台 / 多段跳（handler 登记清单见 SkillSpecialHooks）
            "foot_platform", "air_jump",
            // D 波 S1：制作工坊
            "craft_workshop"
        };

        /// <summary>
        /// 模块组装化批 B5b 硬退役的 4 个 `special_handler` wire 名（墓碑清单）——**退役批 R4b 已摘空（4 → 0）**。
        /// <para>为什么现在是空表：B/C 过渡期那张墓碑表（`ally_damage_share` / `special_traversal` / `death_ward_seal` /
        /// `orbit_weapon_volley`）只为「CSV 字节零变化仍能进房」而存在。R4b 已把 `active_skill_defs.csv` 那 22 行
        /// 的 `special_handler` **真改清空**（换包边界代价：进房指纹变），CSV 侧不再有任何退役值可容忍 ⇒ 墓碑无存在理由。</para>
        /// <para>保留空表（而不是删掉字段）是为了留一个**负锁锚点**：`SkillLegacyRejectRules` 侧负责「用户自定义库带退役值
        /// ⇒ 逐条拒收」，而这张表必须恒为空——任何值重新登记进来 = 有人又把「容忍」开回来了（`SkillV2SchemaTests` 钉死 0）。</para>
        /// </summary>
        public static readonly IReadOnlyList<string> RetiredSpecialHandlerNames = new string[0];

        public static readonly IReadOnlyList<string> PassiveModeNames = new[]
        {
            "permanent", "conditional", "event", "aura", "true_body_link"
        };

        /// <summary>10 个事件/条件触发器 + `none`（仅常驻），共 11 个线序列名（15b 增补 on_kill/on_block/on_dodge）。</summary>
        public static readonly IReadOnlyList<string> PassiveTriggerNames = new[]
        {
            "none", "hp_below", "backstab", "on_hit", "on_hit_taken", "on_kill", "on_block", "on_dodge",
            "out_of_combat", "ally_aura", "true_body_active"
        };

        /// <summary>`projectile` 的 `pattern` 取值：5 个弹道预设线序列名。</summary>
        public static readonly IReadOnlyList<string> ProjectilePatternNames = new[]
        {
            "linear", "spread", "pierce", "splash", "crescent"
        };

        public static string TargetingWireList { get { return Join(TargetingNames); } }
        public static string DeliveryWireList { get { return Join(DeliveryNames); } }
        public static string PayloadKindWireList { get { return Join(PayloadKindNames); } }
        public static string SpecialHandlerWireList { get { return Join(SpecialHandlerNames); } }
        public static string PassiveModeWireList { get { return Join(PassiveModeNames); } }
        public static string PassiveTriggerWireList { get { return Join(PassiveTriggerNames); } }
        public static string ProjectilePatternWireList { get { return Join(ProjectilePatternNames); } }

        /// <summary>`pattern` 是否属于 5 个弹道预设之一（大小写敏感，空/null 一律 false）。</summary>
        public static bool IsProjectilePattern(string raw)
        {
            SkillProjectilePattern ignored;
            return TryParseProjectilePattern(raw, out ignored);
        }

        /// <summary>把 `pattern` 线序列名解析成强类型弹道预设（大小写敏感，空/null 一律 false）。</summary>
        public static bool TryParseProjectilePattern(string raw, out SkillProjectilePattern pattern)
        {
            pattern = SkillProjectilePattern.Linear;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "linear": pattern = SkillProjectilePattern.Linear; return true;
                case "spread": pattern = SkillProjectilePattern.Spread; return true;
                case "pierce": pattern = SkillProjectilePattern.Pierce; return true;
                case "splash": pattern = SkillProjectilePattern.Splash; return true;
                case "crescent": pattern = SkillProjectilePattern.Crescent; return true;
                default: return false;
            }
        }

        private static readonly Dictionary<string, SkillTargeting> s_targeting = BuildTargeting();
        private static readonly Dictionary<string, SkillDelivery> s_delivery = BuildDelivery();
        private static readonly Dictionary<string, SkillPayloadKind> s_payload = BuildPayload();
        private static readonly Dictionary<string, SkillSpecialHandler> s_handler = BuildHandler();
        private static readonly Dictionary<string, PassiveMode> s_mode = BuildMode();
        private static readonly Dictionary<string, PassiveTrigger> s_trigger = BuildTrigger();

        private static Dictionary<string, SkillTargeting> BuildTargeting()
        {
            var map = new Dictionary<string, SkillTargeting>(StringComparer.Ordinal)
            {
                { "self", SkillTargeting.Self },
                { "allies_radius", SkillTargeting.AlliesRadius },
                { "enemy_front_single", SkillTargeting.EnemyFrontSingle },
                { "enemy_cone", SkillTargeting.EnemyCone },
                { "enemy_circle_self", SkillTargeting.EnemyCircleSelf },
                { "enemy_circle_point", SkillTargeting.EnemyCirclePoint },
                { "enemy_line", SkillTargeting.EnemyLine },
                { "world_terrain", SkillTargeting.WorldTerrain },
                { "none", SkillTargeting.None }
            };
            return map;
        }

        private static Dictionary<string, SkillDelivery> BuildDelivery()
        {
            return new Dictionary<string, SkillDelivery>(StringComparer.Ordinal)
            {
                { "instant", SkillDelivery.Instant },
                { "projectile", SkillDelivery.Projectile },
                { "chain_jump", SkillDelivery.ChainJump },
                { "dash_move", SkillDelivery.DashMove },
                { "persistent_zone", SkillDelivery.PersistentZone },
                { "channel_hold", SkillDelivery.ChannelHold },
                { "reactive_window", SkillDelivery.ReactiveWindow },
                { "empower", SkillDelivery.Empower },
                { "none", SkillDelivery.None }
            };
        }

        private static Dictionary<string, SkillPayloadKind> BuildPayload()
        {
            return new Dictionary<string, SkillPayloadKind>(StringComparer.Ordinal)
            {
                { "damage", SkillPayloadKind.Damage },
                { "dot", SkillPayloadKind.Dot },
                { "heal_resource", SkillPayloadKind.HealResource },
                { "apply_buff", SkillPayloadKind.ApplyBuff },
                { "apply_debuff", SkillPayloadKind.ApplyDebuff },
                { "cleanse", SkillPayloadKind.Cleanse },
                { "break_terrain", SkillPayloadKind.BreakTerrain },
                { "set_cooldown_or_flag", SkillPayloadKind.SetCooldownOrFlag },
                { "ally_damage_share", SkillPayloadKind.AllyDamageShare },
                { "summon", SkillPayloadKind.Summon },
                // M8-R3-c/D6：传送目标（只登记 schema；执行端归 13/14）
                { "teleport_targets", SkillPayloadKind.TeleportTargets },
                // melee-empower-qi S1：发射投射物（schema-only；执行端归 S2）
                { "launch_projectile", SkillPayloadKind.LaunchProjectile },
                // C 波 · S4 · C3：伤害重定向（schema + 执行端同片落地）
                { "damage_redirect", SkillPayloadKind.DamageRedirect },
                // C 波 S6：脚下平台（C6）/ 多段跳（C7）
                { "foot_platform", SkillPayloadKind.FootPlatform },
                { "air_jump", SkillPayloadKind.AirJump }
                // 片 4a-1R：`execute` wire 名退役（处决并入 damage 块属性）
            };
        }

        private static Dictionary<string, SkillSpecialHandler> BuildHandler()
        {
            // none / 空串都代表「无钩子」；其余 6 个是唯一认可的钩子名（数量口径 = SpecialHandlerNames.Count）
            // 模块组装化批 B5b：战斗 4 值（ally_damage_share / special_traversal / death_ward_seal / orbit_weapon_volley）
            // 已硬退役不再登记 —— 旧定义撞新词表 ⇒ 用户自定义库逐条拒收（SkillLegacyRejectRules）；
            // R4b 起 CSV 侧墓碑容忍也不再接受这 4 值（RetiredSpecialHandlerNames 已空，写回即解析硬错）。
            return new Dictionary<string, SkillSpecialHandler>(StringComparer.Ordinal)
            {
                { "", SkillSpecialHandler.None },
                { "none", SkillSpecialHandler.None },
                { "valheim_world_hook", SkillSpecialHandler.ValheimWorldHook },
                { "spawn_obstacle", SkillSpecialHandler.SpawnObstacle },
                { "conjure_food", SkillSpecialHandler.ConjureFood },
                // C 波 S6
                { "foot_platform", SkillSpecialHandler.FootPlatform },
                { "air_jump", SkillSpecialHandler.AirJump },
                // D 波 S1：制作工坊
                { "craft_workshop", SkillSpecialHandler.CraftWorkshop }
            };
        }

        private static Dictionary<string, PassiveMode> BuildMode()
        {
            return new Dictionary<string, PassiveMode>(StringComparer.Ordinal)
            {
                { "permanent", PassiveMode.Permanent },
                { "conditional", PassiveMode.Conditional },
                { "event", PassiveMode.Event },
                { "aura", PassiveMode.Aura },
                { "true_body_link", PassiveMode.TrueBodyLink }
            };
        }

        private static Dictionary<string, PassiveTrigger> BuildTrigger()
        {
            return new Dictionary<string, PassiveTrigger>(StringComparer.Ordinal)
            {
                { "none", PassiveTrigger.None },
                { "hp_below", PassiveTrigger.HpBelow },
                { "backstab", PassiveTrigger.Backstab },
                { "on_hit", PassiveTrigger.OnHit },
                { "on_hit_taken", PassiveTrigger.OnHitTaken },
                { "on_kill", PassiveTrigger.OnKill },
                { "on_block", PassiveTrigger.OnBlock },
                { "on_dodge", PassiveTrigger.OnDodge },
                { "out_of_combat", PassiveTrigger.OutOfCombat },
                { "ally_aura", PassiveTrigger.AllyAura },
                { "true_body_active", PassiveTrigger.TrueBodyActive }
            };
        }

        public static string ToWire(SkillTargeting value)
        {
            switch (value)
            {
                case SkillTargeting.Self: return "self";
                case SkillTargeting.AlliesRadius: return "allies_radius";
                case SkillTargeting.EnemyFrontSingle: return "enemy_front_single";
                case SkillTargeting.EnemyCone: return "enemy_cone";
                case SkillTargeting.EnemyCircleSelf: return "enemy_circle_self";
                case SkillTargeting.EnemyCirclePoint: return "enemy_circle_point";
                case SkillTargeting.EnemyLine: return "enemy_line";
                case SkillTargeting.WorldTerrain: return "world_terrain";
                case SkillTargeting.None: return "none";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static string ToWire(SkillDelivery value)
        {
            switch (value)
            {
                case SkillDelivery.Instant: return "instant";
                case SkillDelivery.Projectile: return "projectile";
                case SkillDelivery.ChainJump: return "chain_jump";
                case SkillDelivery.DashMove: return "dash_move";
                case SkillDelivery.PersistentZone: return "persistent_zone";
                case SkillDelivery.ChannelHold: return "channel_hold";
                case SkillDelivery.ReactiveWindow: return "reactive_window";
                case SkillDelivery.Empower: return "empower";
                case SkillDelivery.None: return "none";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static string ToWire(SkillPayloadKind value)
        {
            switch (value)
            {
                case SkillPayloadKind.Damage: return "damage";
                case SkillPayloadKind.Dot: return "dot";
                case SkillPayloadKind.HealResource: return "heal_resource";
                case SkillPayloadKind.ApplyBuff: return "apply_buff";
                case SkillPayloadKind.ApplyDebuff: return "apply_debuff";
                case SkillPayloadKind.Cleanse: return "cleanse";
                case SkillPayloadKind.BreakTerrain: return "break_terrain";
                case SkillPayloadKind.SetCooldownOrFlag: return "set_cooldown_or_flag";
                case SkillPayloadKind.AllyDamageShare: return "ally_damage_share";
                case SkillPayloadKind.Summon: return "summon";
                // M8-R3-c/D6：传送目标（schema-only，执行端归 13/14）
                case SkillPayloadKind.TeleportTargets: return "teleport_targets";
                // melee-empower-qi S1：发射投射物（schema-only；执行端归 S2）
                case SkillPayloadKind.LaunchProjectile: return "launch_projectile";
                // C 波 · S4 · C3：伤害重定向
                case SkillPayloadKind.DamageRedirect: return "damage_redirect";
                case SkillPayloadKind.FootPlatform: return "foot_platform";
                case SkillPayloadKind.AirJump: return "air_jump";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static string ToWire(SkillSpecialHandler value)
        {
            switch (value)
            {
                case SkillSpecialHandler.None: return "";
                case SkillSpecialHandler.ValheimWorldHook: return "valheim_world_hook";
                case SkillSpecialHandler.SpawnObstacle: return "spawn_obstacle";
                case SkillSpecialHandler.ConjureFood: return "conjure_food";
                case SkillSpecialHandler.FootPlatform: return "foot_platform";
                case SkillSpecialHandler.AirJump: return "air_jump";
                case SkillSpecialHandler.CraftWorkshop: return "craft_workshop";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static string ToWire(PassiveMode value)
        {
            switch (value)
            {
                case PassiveMode.Permanent: return "permanent";
                case PassiveMode.Conditional: return "conditional";
                case PassiveMode.Event: return "event";
                case PassiveMode.Aura: return "aura";
                case PassiveMode.TrueBodyLink: return "true_body_link";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static string ToWire(PassiveTrigger value)
        {
            switch (value)
            {
                case PassiveTrigger.None: return "none";
                case PassiveTrigger.HpBelow: return "hp_below";
                case PassiveTrigger.Backstab: return "backstab";
                case PassiveTrigger.OnHit: return "on_hit";
                case PassiveTrigger.OnHitTaken: return "on_hit_taken";
                case PassiveTrigger.OnKill: return "on_kill";
                case PassiveTrigger.OnBlock: return "on_block";
                case PassiveTrigger.OnDodge: return "on_dodge";
                case PassiveTrigger.OutOfCombat: return "out_of_combat";
                case PassiveTrigger.AllyAura: return "ally_aura";
                case PassiveTrigger.TrueBodyActive: return "true_body_active";
                default: throw new ArgumentOutOfRangeException("value");
            }
        }

        public static bool TryParseTargeting(string raw, out SkillTargeting value)
        {
            return s_targeting.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        public static bool TryParseDelivery(string raw, out SkillDelivery value)
        {
            return s_delivery.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        public static bool TryParsePayloadKind(string raw, out SkillPayloadKind value)
        {
            return s_payload.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        /// <summary>`special_handler` 列：空串 / `none` → <see cref="SkillSpecialHandler.None"/>，其它非空只认 6 个钩子。</summary>
        public static bool TryParseSpecialHandler(string raw, out SkillSpecialHandler value)
        {
            return s_handler.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        public static bool TryParsePassiveMode(string raw, out PassiveMode value)
        {
            return s_mode.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        public static bool TryParsePassiveTrigger(string raw, out PassiveTrigger value)
        {
            return s_trigger.TryGetValue(raw == null ? "" : raw.Trim(), out value);
        }

        /// <summary>
        /// 被动模式与触发器是「完全划分」关系，两列不允许自由组合：
        /// permanent↔none、conditional↔{hp_below,backstab,out_of_combat}、event↔{on_hit,on_hit_taken,on_kill,on_block,on_dodge}、
        /// aura↔{ally_aura}、true_body_link↔{true_body_active}。
        /// </summary>
        public static bool IsPassiveTriggerAllowed(PassiveMode mode, PassiveTrigger trigger)
        {
            var allowed = AllowedTriggers(mode);
            for (int i = 0; i < allowed.Count; i++)
            {
                if (allowed[i] == trigger) return true;
            }
            return false;
        }

        public static IReadOnlyList<PassiveTrigger> AllowedTriggers(PassiveMode mode)
        {
            switch (mode)
            {
                case PassiveMode.Permanent:
                    return new[] { PassiveTrigger.None };
                case PassiveMode.Conditional:
                    return new[] { PassiveTrigger.HpBelow, PassiveTrigger.Backstab, PassiveTrigger.OutOfCombat };
                case PassiveMode.Event:
                    // 15b：event 模式增补三种战斗事件触发器（on_kill/on_block/on_dodge）
                    return new[] { PassiveTrigger.OnHit, PassiveTrigger.OnHitTaken, PassiveTrigger.OnKill, PassiveTrigger.OnBlock, PassiveTrigger.OnDodge };
                case PassiveMode.Aura:
                    return new[] { PassiveTrigger.AllyAura };
                case PassiveMode.TrueBodyLink:
                    return new[] { PassiveTrigger.TrueBodyActive };
                default:
                    return Array.Empty<PassiveTrigger>();
            }
        }

        public static string DescribeAllowedTriggers(PassiveMode mode)
        {
            var names = new List<string>();
            foreach (var t in AllowedTriggers(mode)) names.Add(ToWire(t));
            return Join(names);
        }

        /// <summary>枚举全集（静态缓存：反查不该每次修改都分配一份数组）。</summary>
        private static readonly PassiveMode[] s_allModes = (PassiveMode[])Enum.GetValues(typeof(PassiveMode));

        /// <summary>
        /// 触发器 → 所属被动模式。<b>从 <see cref="AllowedTriggers"/> 反查派生</b>，禁手写第二份 switch
        /// （mode×trigger 是完全划分 ⇒ 每个 trigger 恰好属于一个 mode；两份表一旦漂移，工坊改 trigger 就会设出非法组合）。
        /// <para>不在任何模式的 AllowedTriggers 里（枚举闭集，实际不可达）时回落 <see cref="PassiveMode.Permanent"/>；
        /// 需要严格判定请用 <see cref="TryModeForTrigger"/>。</para>
        /// </summary>
        public static PassiveMode ModeForTrigger(PassiveTrigger trigger)
        {
            PassiveMode mode;
            return TryModeForTrigger(trigger, out mode) ? mode : PassiveMode.Permanent;
        }

        /// <summary>触发器 → 所属被动模式（覆盖全 11 值）；无法反查时返回 false。</summary>
        public static bool TryModeForTrigger(PassiveTrigger trigger, out PassiveMode mode)
        {
            for (int i = 0; i < s_allModes.Length; i++)
            {
                PassiveMode candidate = s_allModes[i];
                var allowed = AllowedTriggers(candidate);
                for (int j = 0; j < allowed.Count; j++)
                {
                    if (allowed[j] != trigger) continue;
                    mode = candidate;
                    return true;
                }
            }
            mode = PassiveMode.Permanent;
            return false;
        }

        private static string Join(IReadOnlyList<string> names)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(names[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 不可变的参数键值集合（`k=v` 形式）。只保存原始字符串，数字由调用方按需解析。
    /// </summary>
    public sealed class SkillParamMap
    {
        public static readonly SkillParamMap Empty = new SkillParamMap(new Dictionary<string, string>(StringComparer.Ordinal), "");

        private readonly Dictionary<string, string> _values;

        private SkillParamMap(Dictionary<string, string> values, string raw)
        {
            _values = values ?? new Dictionary<string, string>(StringComparer.Ordinal);
            Raw = raw == null ? "" : raw;
        }

        public string Raw { get; private set; }

        public static SkillParamMap FromDictionary(Dictionary<string, string> values, string raw)
        {
            return new SkillParamMap(values, raw);
        }

        public bool IsEmpty { get { return _values.Count == 0; } }

        public int Count { get { return _values.Count; } }

        public IEnumerable<string> Keys { get { return _values.Keys; } }

        public bool Has(string key)
        {
            return !string.IsNullOrEmpty(key) && _values.ContainsKey(key);
        }

        public string GetRaw(string key)
        {
            string v;
            return !string.IsNullOrEmpty(key) && _values.TryGetValue(key, out v) ? v : null;
        }

        public bool TryGetFloat(string key, out float value)
        {
            value = 0f;
            string raw = GetRaw(key);
            return raw != null && SkillParamSyntax.TryParseNumber(raw, out value);
        }

        public float GetFloat(string key, float fallback)
        {
            float v;
            return TryGetFloat(key, out v) ? v : fallback;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            foreach (var kv in _values)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }
    }

    /// <summary>`payloads` 列解析后的一项：效果负载种类 + 该种类的内联参数。</summary>
    public sealed class SkillPayloadSpec
    {
        public SkillPayloadKind Kind;
        public SkillParamMap Params;
        public string Raw;

        /// <summary>
        /// P2 波 · P2-5：V3 定义里 <c>payloads[].condition</c> 的**降型承接位**（<c>null</c> = 无条件）。
        /// <para>
        /// 为何放在这里：V3 → <see cref="ActiveSkillRowV2"/> 的降型层（<c>SkillDefV3Downcast.ToActiveRowV2</c>）
        /// 只映射 17 列线语法，而效果块级条件不是线语法的一部分（CSV 路径永远没有它）。
        /// 本字段是「V3 定义 → 编译链」的桥：所有从 <c>SkillDefPayloadV3</c> 合成 spec 的地方
        /// （降型主路径 / 段计划 / 赋能旁表 / 开关 off_payloads）都必须把它传进来，否则条件会在编译前静默丢失。
        /// </para>
        /// <para>CSV / 语法层解析出来的 spec 一律传 <c>null</c>（线语法无此概念，旧行为）。</para>
        /// </summary>
        public SkillDefConditionV3 Condition;

        /// <summary>
        /// 片 4a-2（A2）：块级 `timing` 原文（`null` = 缺键态）。
        /// 与 <see cref="Condition"/> 同款「V3 定义 → 编译链」桥：所有从 <c>SkillDefPayloadV3</c> 合成 spec 的地方
        /// 必须逐值透传，否则时机在编译前静默丢失（缺键 vs 显式 on_cast 的差别会消失）。
        /// CSV / 语法层解析出来的 spec 一律传 <c>null</c>（线语法无此概念）。
        /// </summary>
        public string Timing;

        public SkillPayloadSpec(SkillPayloadKind kind, SkillParamMap prms, string raw, SkillDefConditionV3 condition = null, string timing = null)
        {
            Kind = kind;
            Params = prms ?? SkillParamMap.Empty;
            Raw = raw == null ? "" : raw;
            Condition = condition;
            Timing = timing;
        }

        public string WireName { get { return SkillV2Enums.ToWire(Kind); } }
    }

    /// <summary>
    /// 纯语法层：`k=v` 键值对与 `kind[:k=v,k=v][;kind...]` 列表的解析。
    /// 只管「写得对不对」，不管「这个键对当前原语是否有意义」（后者在 <see cref="SkillParamRules"/>）。
    /// </summary>
    public static class SkillParamSyntax
    {
        public const char PairSeparator = ';';
        public const char PayloadParamSeparator = ',';
        public const char PayloadKindSeparator = ':';

        /// <summary>解析 `k=v;k=v` 形式；空白串视为空集合。</summary>
        public static bool TryParseParamMap(string raw, out SkillParamMap map, out string error)
        {
            map = SkillParamMap.Empty;
            error = null;
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0) return true;

            var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!TryParsePairs(raw, PairSeparator, pairs, out error)) return false;
            map = SkillParamMap.FromDictionary(pairs, raw);
            return true;
        }

        /// <summary>解析 `damage:scale=1.2;dot:duration=3` 形式（种类之间 ';'，一项内参数之间 ','）。</summary>
        public static bool TryParsePayloadList(string raw, out List<SkillPayloadSpec> payloads, out string error)
        {
            payloads = null;
            error = null;
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0)
            {
                error = "payloads 不能为空（至少声明一个效果负载）";
                return false;
            }

            var list = new List<SkillPayloadSpec>();
            var seen = new HashSet<SkillPayloadKind>();
            string[] items = raw.Split(PairSeparator);
            for (int i = 0; i < items.Length; i++)
            {
                string item = items[i].Trim();
                if (item.Length == 0)
                {
                    error = "payloads 第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 项为空（多余的分号）";
                    return false;
                }

                string kindRaw = item;
                string paramRaw = null;
                int colon = item.IndexOf(PayloadKindSeparator);
                if (colon >= 0)
                {
                    kindRaw = item.Substring(0, colon).Trim();
                    paramRaw = item.Substring(colon + 1).Trim();
                }

                SkillPayloadKind kind;
                if (!SkillV2Enums.TryParsePayloadKind(kindRaw, out kind))
                {
                    error = "未知 payload 种类 '" + kindRaw + "'（合法值：" + SkillV2Enums.PayloadKindWireList + "）";
                    return false;
                }
                if (!seen.Add(kind))
                {
                    error = "payload '" + kindRaw + "' 重复声明";
                    return false;
                }

                var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
                if (paramRaw != null)
                {
                    if (paramRaw.Length == 0)
                    {
                        error = "payload '" + kindRaw + "' 的 ':' 后缺少参数";
                        return false;
                    }
                    if (!TryParsePairs(paramRaw, PayloadParamSeparator, pairs, out error))
                    {
                        error = "payload '" + kindRaw + "' 参数非法：" + error;
                        return false;
                    }
                }

                list.Add(new SkillPayloadSpec(kind, SkillParamMap.FromDictionary(pairs, paramRaw), item));
            }

            payloads = list;
            return true;
        }

        /// <summary>解析一串 `k=v`（分隔符由调用方给），键必须唯一、值必须是有限数字或小写标识符。</summary>
        public static bool TryParsePairs(string raw, char separator, Dictionary<string, string> into, out string error)
        {
            error = null;
            if (into == null)
            {
                error = "内部错误：目标字典为空";
                return false;
            }
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0) return true;

            string[] parts = raw.Split(separator);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0)
                {
                    error = "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 项为空（多余的分隔符）";
                    return false;
                }
                int eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    error = "'" + part + "' 不是 key=value 形式";
                    return false;
                }
                string key = part.Substring(0, eq).Trim();
                string value = part.Substring(eq + 1).Trim();
                if (!IsKeyword(key))
                {
                    error = "参数键 '" + key + "' 必须是小写标识符（a-z0-9_）";
                    return false;
                }
                if (value.Length == 0)
                {
                    // 07 refine#4 P0：符号键的空值 = 未设（编辑器落种会写 `prefab=`），
                    // 保留空串进字典而不是报语法错，让 lint/编辑器/运行时在同一口径上说话。
                    if (!SkillParamRules.AllowsEmptyValueAsUnset(key))
                    {
                        error = "参数 '" + key + "' 缺少取值";
                        return false;
                    }
                    if (into.ContainsKey(key))
                    {
                        error = "参数 '" + key + "' 重复定义";
                        return false;
                    }
                    into[key] = value;
                    continue;
                }
                if (!IsIdentifier(value) && !IsNumber(value)
                    && !(IsCompositionValueKey(key) && IsCompositionText(value))
                    && !(AllowsPlusAlias(key) && IsPlusAliasText(value))
                    && !AllowsMixedCaseEnumToken(key, value))
                {
                    error = "参数 '" + key + "' 的取值 '" + value + "' 既不是有限数字也不是小写标识符";
                    return false;
                }
                if (into.ContainsKey(key))
                {
                    error = "参数 '" + key + "' 重复定义";
                    return false;
                }
                into[key] = value;
            }
            return true;
        }

        public static bool TryParseNumber(string raw, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(raw)) return false;
            if (!float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static bool IsNumber(string raw)
        {
            float ignored;
            return TryParseNumber(raw, out ignored);
        }

        /// <summary>小写标识符：`[a-z_][a-z0-9_]*`。</summary>
        public static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            char c0 = s[0];
            if (!(c0 >= 'a' && c0 <= 'z') && c0 != '_') return false;
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>参数键只允许小写标识符（不允许数字开头）。</summary>
        public static bool IsKeyword(string s)
        {
            return IsIdentifier(s) && !(s[0] >= '0' && s[0] <= '9');
        }

        /// <summary>取值是「伤害组成文本」（`type@ratio+type@ratio`）的参数键：语法层放行、值域校验交给 <see cref="SkillDamageComposition.TryParse"/>。</summary>
        public static bool IsCompositionValueKey(string key)
        {
            return key == "composition";
        }

        /// <summary>
        /// `+` 容错**别名**键集（R3a2 起**为空**：唯一成员 `cleanse_tag` 已随机制删）：
        /// DSL 规范写法是单个小写标识符；此键集只为「CSV 回流/程序构造的多段别名」留范式。
        /// 语法层放行字符集，词表/段校验交语义层（与 <see cref="IsCompositionValueKey"/> 同一
        /// 「语法层豁免 + 语义层封口」范式，**仅对本键集生效**，不污染通用取值规则）。
        /// </summary>
        public static readonly IReadOnlyList<string> PlusAliasValueKeys = new string[0];

        /// <summary>该键是否允许 `+` 别名写法（单源判定，语法层/lint/文档共用）。</summary>
        public static bool AllowsPlusAlias(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < PlusAliasValueKeys.Count; i++)
            {
                if (string.Equals(PlusAliasValueKeys[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// W2b-7/B9：`lifetime` 的枚举 token 是**驼峰** `whileChanneling`，而参数串解析器的通用口径是
        /// 「取值 = 有限数字 或 全小写标识符」—— 没有这条豁免，合法 token 在语法层就会被判
        /// 「既不是有限数字也不是小写标识符」而**整张卡编译不出来**（本波唯一 JSON 形态变化必须打通的链）。
        ///
        /// 豁免面刻意收窄到「本键的值域目录里真有的那个驼峰 token」：键 = KeyLifetime，值判据单源 =
        /// <see cref="SkillProjectileExtras.IsWhileChannelingToken"/>（大小写不敏感）。
        /// **不给其它键（含未来枚举键）开「任意大小写标识符」的口子** —— 那会让 `stat=Attack` 这类拼写漂移
        /// 混进字典，在词表校验之前就进了 schema（同族先例：<see cref="AllowsPlusAlias"/> 的「语法层豁免 +
        /// 语义层封口」范式）。
        /// </summary>
        public static bool AllowsMixedCaseEnumToken(string key, string value)
        {
            return string.Equals(key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal)
                   && SkillProjectileExtras.IsWhileChannelingToken(value);
        }

        /// <summary>
        /// `+` 别名文本的字符集校验：`tag` 或 `tag+tag+...`，每段必须是小写标识符（或通配词 `all`）。
        /// 只校「段形状」，段数上限/去重/归一化交 <see cref="CleanseTagRules.Parse"/>。
        /// </summary>
        public static bool IsPlusAliasText(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            string[] parts = v.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) return false;
                if (IsIdentifier(part)) continue;
                if (string.Equals(part, "all", StringComparison.OrdinalIgnoreCase)) continue;
                return false;
            }
            return true;
        }

        /// <summary>
        /// 伤害组成文本的可写入形式校验：只收小写标识符/数字/`.`/`@`/`+`（段间 `+`、段内 `@`）。
        /// 只校「字符集」，段结构/词表/占比交给 <see cref="SkillDamageComposition.TryParse"/>。
        /// </summary>
        public static bool IsCompositionText(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '.' || c == '@' || c == '+';
                if (!ok) return false;
            }
            return true;
        }

        public static string Fmt(float v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 语义层：按当前原语种类校验参数键白名单、必需键与取值范围。
    /// 白名单是刻意收紧的——写错键名（`raduis`）必须报错，不能静默当默认值。
    /// </summary>
    public static class SkillParamRules
    {
        // ---------------- target_params ----------------

        public static readonly IReadOnlyList<string> TargetParamKeys = new[]
        {
            "radius", "angle", "range", "length", "width",
            // 06 瞄准/过滤/排序/超距（消费端归 06 单）：中心点、排序策略、
            // 地图远程选点、选目标时机、超距行为、生物类型过滤、视线遮挡、含玩家(PvP)
            // 退役批 R3a：不使用 pile 的 max_targets / offset / inner_radius / hover_unit / max_height_diff 已删
            // （v4 0 行、零消费；删键后写这些键会被白名单直接拒绝）。
            "center", "sort_by", "map_point", "targeting_phase",
            "over_range", "creature_filter", "line_of_sight", "include_players"
        };

        // ---------------- delivery_params ----------------

        /// <summary>
        /// 片 4a-2（B-2）：toggle 迁移行在 zone 层携带的**隐藏标记键**（wire 值钉 "1"）。
        /// 归属 persistent_zone 专属；值域属 flag 键族（只收 "0"/"1"，<c>IsFlagOn</c> 只认字面 "1"）。
        /// 键名单源 = 本常量（迁移器/适配器/单源归属表均引用它，禁另写字面量）。
        /// </summary>
        public const string ToggleOriginParamKey = "toggle_origin";
        /// <summary>
        /// 区域跟随恢复批（zone-follow，2026-12-20 尘拍板 · 方案 A）：持续区域「跟随施法者」开关键
        /// （复用旧 legacy 键；wire = delivery_params.follow_caster，v4 存放 delivery.zone.follow_caster）。
        /// 键名单源 = <see cref="ZoneFollowRules.ParamKey"/>（本常量只是同一字面量的别名，禁再写字面量）。
        /// </summary>
        public const string FollowCasterParamKey = ZoneFollowRules.ParamKey;

        /// <summary>
        /// fix 批 5 · D-16（审察 B-8 单源）：本定义是否**开关型**——
        /// ① 根 <c>def.Toggle</c> 启用（旧库形态）；② <c>delivery_params.toggle_origin == "1"</c>（v4 44 行迁移标记）。
        /// <para>键名引 <see cref="ToggleOriginParamKey"/>，值只认字面 <c>"1"</c>（写 "true" 会静默读假，同
        /// <see cref="ReadsFlagToken"/> 口径）。**判据唯一实现**：描述层
        /// <c>SkillForgeDescription.IsToggleOriginMarked</c> 与计价层 <c>SkillForgeIntegralRules</c> 都只消费本函数，
        /// 禁在任何其它文件再写第二份判据体（M8 断环教训：同语义两处各写）。</para>
        /// </summary>
        public static bool IsToggleZoneOn(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.Toggle != null && def.Toggle.Enabled) return true;
            return IsToggleZoneOn(def.DeliveryParams);
        }

        /// <summary>同上，只看投送参数字典（供已经持有 <c>def.DeliveryParams</c> 的调用方复用同一判据）。</summary>
        public static bool IsToggleZoneOn(IDictionary<string, string> deliveryParams)
        {
            if (deliveryParams == null) return false;
            string raw;
            if (!deliveryParams.TryGetValue(ToggleOriginParamKey, out raw)) return false;
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 投送参数白名单。前半段是八种投送形态共用的键；后半段是工单 04 追加的 **形态专属键**：
        /// 它们在语法层合法，但只在 <see cref="IsDeliveryKeyAllowed"/> 指定的那一种投送形态下才有意义，
        /// 写进其它形态一律报错（不让 `pattern` 乱窜到 `persistent_zone`）。
        ///
        /// 工单 11 追加的两个键同属 `persistent_zone`：
        /// `follow_caster`（持续域跟随施法者；区域跟随恢复批 zone-follow 已恢复现役，键名单源
        /// <see cref="ZoneFollowRules.ParamKey"/>）与 `drain_per_sec`（区域每秒扣魂力）。
        /// </summary>
        public static readonly IReadOnlyList<string> DeliveryParamKeys = new[]
        {
            "count", "interval", "duration", "speed", "distance", "radius",
            "lock_move", "delay", "window", "charges",
            "trigger_on_enter", "tick_interval", "pattern",
            "splash_radius", "pierce",
            // 片 4c-1（Q19 乙 / B18）：`inverse_target_scale` **已退役**（反比缩放恒 1.0）——
            // 白名单留口只为**旧定义仍能编译**（同 `refresh` 键的历史先例）：它已从专属归属表
            // `s_deliveryExclusiveOwners` 摘下，所以写在任何形态上都不再硬拒；运行期零消费
            // （R4c 起由 lint 黄码 `legacy_key_deprecated` 显式提示「写了不生效」，不再靠「静默」兜底）。
            // 写侧已不再落种（SkillForgeEditing.SeedParamDefaults），新建卡不会带它出厂。
            "inverse_target_scale",
            // 区域跟随恢复批（zone-follow）：键名单源 = ZoneFollowRules.ParamKey（已恢复现役，不再报废弃黄）。
            ZoneFollowRules.ParamKey, "drain_per_sec",
            // 退役批·R2b：别名键 `traversal_mode` 已从白名单摘除（死键清；运行期只认 `mode`，数据 0 行）。
            "mode",
            // 07 弹道参数包（消费端归 07 单）：垂直下落出生高/落地模式/重力/追踪/弹射/存续/命中半径/武器尺寸。
            // hit_radius=0 是「未设」哨兵：07 单须显式按 0=未设回退默认命中半径，勿当 0 半径实算。
            "spawn_height", "fall", "gravity", "homing", "bounce", "lifetime", "hit_radius", "weapon_scale",
            // 07 refine#3（闸门 16801）：原版弹道造型。取值不是数字/0-1/枚举词表，而是**引用名**（资源白名单），
            // 归符号键族（IsSymbolicDeliveryKey，与数值/开关/枚举键四者并列不重叠）；
            // 值域单源 = SkillVanillaProjectileCatalog（44 条取证过的原版投射物 prefab）。
            SkillVanillaProjectileCatalog.ParamKey,
            // R4-b/C28：原版**武器**造型（G8）。与 `prefab` 同为符号键族但**值域不同表**
            // （值域单源 = SkillVanillaWeaponCatalog，78 条取证过的原版武器 prefab），
            // 消费形态与 `weapon_scale` 同一对：projectile（天降武器/武器陨石）+ channel_hold（引导飞剑）。
            SkillVanillaWeaponCatalog.ParamKey,
            // 08 位移家族（消费端归 08 单）：传送目的地模式(G3) / 位移距离语义(G15)。
            // distance_mode 是 delivery_params 里的运行时位移距离语义（G15），与 SkillDefV3TemplateJson 根级
            // Interaction.DistanceMode（编辑器瞄准反馈，值域重叠 fixed/to_target）是两套字典，08 单消费时勿混读。
            "destination_mode", "distance_mode",
            // C 波 · S1 · C10（盾反眩晕）：`block_stun` 秒数（只属于 reactive_window）。
            // 键名单源 = SkillReactiveRules.BlockStunKey（本表只引用常量，禁另写字面量）。
            SkillReactiveRules.BlockStunKey,
            // 片 B6-a（乙案）：受击 = 触发层。两个**跨载体共用**的修饰键（instant / projectile /
            // persistent_zone 均可携）：`reactive_window`（flag 族，"1" = 本投送为受击触发）+
            // `hit_timing`（枚举族 on_damage/on_block）。它们**非形态专属** ⇒ 不进
            // s_deliveryExclusiveOwners、不增专属键冻结数；但与 reactive_window=1 一起出现在
            // instant 上时，走 `IsReactiveModifierOnlySet` 的 C1 例外（本片 M-A）。
            SkillReactiveRules.ReactiveWindowParamKey,
            SkillReactiveRules.HitTimingParamKey,
            // 模块组装化批 B2（引导载体 = 触发层，与 B6-a 受击同构）：三个**跨载体共用**的键。
            // `channel_hold`（flag 族，“1” = 本投送是「按住引导」触发；现已不是只有 wire 值——它必须能写在
            //   delivery_params 里，否则 B2 的引导×投射物编码根本写不进）+ 引导专属环绕两键：
            // `guide_orbit`（flag 族，引导期绕身）+ `orbit_facing`（枚举族 aim/up/down/outward）。
            // 三键均**非形态专属** ⇒ 不进 s_deliveryExclusiveOwners、不增专属键冻结数；
            // 漏登在这里 ⇒ 引导×投射物整条定义编译红（语法白名单首行硬闸）。
            SkillChannelCarrierRules.ChannelHoldParamKey,
            SkillChannelCarrierRules.GuideOrbitParamKey,
            SkillChannelCarrierRules.OrbitFacingParamKey,
            // D22/F10：`charge_release`（flag 族，“1” = 引导期间只蓄不发、松手一波齐放）——同属引导修饰键
            // 非形态专属 ⇒ 不进 s_deliveryExclusiveOwners；漏登这里 ⇒ 两条万剑归宗编译红。
            SkillChannelCarrierRules.ChargeReleaseParamKey,
            // 片 4a-2（B-2 / B16）：持续区域的**按百分比扣资源**三键（spirit/hp/stamina 独立勾选）
            // + toggle 迁移行的隐藏标记键。四键均归 persistent_zone 专属（见 s_deliveryExclusiveOwners）。
            // 漏登在这里 ⇒ 4a-2 验收门 44 条 toggle 迁移行整批编译红（TryValidateDeliveryParams 首行硬白名单）。
            "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct",
            ToggleOriginParamKey
        };

        /// <summary>
        /// 形态专属键 → 归属形态的**唯一真源**（28 单/C35）。改前是「名单 + <see cref="IsDeliveryKeyAllowed"/>
        /// + <see cref="DeliveryKeyOwner"/>」三份手工同步副本，新增专属键漏改任一处都没有测试报红；
        /// 现在名单 <see cref="DeliveryExclusiveParamKeys"/>、硬白名单、归属、软形态归属
        /// <see cref="IsDeliveryKeyConsumedByShape"/> 与消费形态人话 <see cref="DeliveryKeyConsumedShapeLabel"/>
        /// **全部从这张表推导**。新增专属键只改这里 + <see cref="DeliveryParamKeys"/>（语法白名单，缺了整键不可写）。
        /// 锁：`DeliveryExclusiveOwnershipTests` 逐键核对四处一致，并钉死两个判据函数体内不得再出现 `case "键名"`
        /// （防有人回头补一份 switch 副本）。
        /// </summary>
        private readonly struct DeliveryExclusiveOwner
        {
            public DeliveryExclusiveOwner(string key, SkillDelivery owner)
            {
                Key = key;
                Owner = owner;
            }

            public string Key { get; }
            public SkillDelivery Owner { get; }
        }

        private static readonly DeliveryExclusiveOwner[] s_deliveryExclusiveOwners = new[]
        {
            new DeliveryExclusiveOwner("trigger_on_enter", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner("tick_interval", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner(ZoneFollowRules.ParamKey, SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner("drain_per_sec", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner("pattern", SkillDelivery.Projectile),
            new DeliveryExclusiveOwner("splash_radius", SkillDelivery.Projectile),
            new DeliveryExclusiveOwner("pierce", SkillDelivery.Projectile),
            // 片 4c-1（Q19 乙 / B18）：`inverse_target_scale` 已从本表**摘除**——反比缩放退役后它不再属于
            // 任何形态（旧的「只准 channel_hold 写」硬拒会误杀玩家手里已存的历史引导卡）。
            // 键本身仍在语法白名单里留口（旧定义可编译、运行期零消费），见 DeliveryParamKeys 注释。
            // C 波 · S1 · C10：盾反眩晕秒数只属于 reactive_window（弹反窗口）。
            // 【片 B6-a（乙案）18 → 17 → 16】`block_stun` 已从本表**摘除**（循 `inverse_target_scale` 先例）：
            // 眩晕改由载荷 `apply_debuff{stun}` 表达（迁移器早已折算），运行期对 delivery_params.block_stun
            // **零消费**；但键仍在语法白名单 / 数值键族里留口，让旧用户库的 reactive_window 行仍能编译（双轨）。
            // 摘表后它在任何形态上都不再硬拒、也不报黄（恒 consumed=true）——「请改用 apply_debuff」的黄码归 B6-c。
            // 片 4a-2（B-2）：zone drain 三键 + toggle 迁移标记键专属 persistent_zone。
            // 单一真源表 ⇒ 硬白名单 / 归属 / 软形态归属 / 消费形态人话自动跟随
            // （锁：tests/DeliveryExclusiveOwnershipTests 四处一致 + 键数冻结）。
            new DeliveryExclusiveOwner("drain_spirit_pct", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner("drain_hp_pct", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner("drain_stamina_pct", SkillDelivery.PersistentZone),
            new DeliveryExclusiveOwner(ToggleOriginParamKey, SkillDelivery.PersistentZone)
        };

        /// <summary>形态专属键的完整名单（只属于某一种投送形态；由 <see cref="s_deliveryExclusiveOwners"/> 推导，勿在此另写键名）。</summary>
        public static readonly IReadOnlyList<string> DeliveryExclusiveParamKeys = BuildDeliveryExclusiveKeys();

        private static IReadOnlyList<string> BuildDeliveryExclusiveKeys()
        {
            var keys = new string[s_deliveryExclusiveOwners.Length];
            for (int i = 0; i < s_deliveryExclusiveOwners.Length; i++) keys[i] = s_deliveryExclusiveOwners[i].Key;
            return keys;
        }

        /// <summary>该键是否形态专属；是则给出归属形态（C35 单源查表，其它判据只许调这里）。</summary>
        public static bool TryGetDeliveryExclusiveOwner(string key, out SkillDelivery owner)
        {
            owner = SkillDelivery.None;
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < s_deliveryExclusiveOwners.Length; i++)
            {
                if (!string.Equals(s_deliveryExclusiveOwners[i].Key, key, StringComparison.Ordinal)) continue;
                owner = s_deliveryExclusiveOwners[i].Owner;
                return true;
            }
            return false;
        }

        // ---------------- 被动 effects（真实生效槽位） ----------------

        // `PassiveEngine`（工单 07）的 36 个 wire 键 → 35 个真实槽位：
        // `attack_pct` 与 `damage_pct` 同属攻击乘区（两者可叠加，引擎内合并累加）。
        // `hit_slow_pct` 是**唯一对敌槽位**（命中减速，作用在目标身上；无 StatusStat 映射，进不了玩家账本）。
        // 增补原则：只补工单 07 明确要求但先前缺失的「维度」，绝不改名或移除既有键。
        public static readonly IReadOnlyList<string> EffectKeys = new[]
        {
            "damage_pct", "attack_pct", "crit_chance_pct", "crit_damage_pct", "attack_speed_pct", "move_speed_pct",
            "armor_pct", "armor_flat", "phys_res_pct", "elem_res_pct", "res_all_pct", "block_value", "block_reduce_pct",
            "fire_res_pct", "frost_res_pct", "lightning_res_pct", "poison_res_pct",
            "lifesteal_pct", "spirit_max", "spirit_regen", "hp_regen", "hp_max_pct", "hp_max_flat", "cooldown_pct",
            "next_attack_pct", "shield_hp", "stamina_max", "stamina_regen", "stamina_cost_pct", "carry_weight",
            "swim_speed_pct", "stagger_pct", "knockback_pct", "affinity", "fall_dmg_reduce_pct",
            // 被动对敌槽位（唯一一个）：命中时给目标挂 X% 减速，不作用于玩家自身。
            "hit_slow_pct"
        };

        /// <summary>
        /// 被动 `effects` **属性行数上限**（键数上限的唯一常量，2026-12-10 被动平衡重设计批 1 定案 = 3）。
        /// <para>为什么需要：每个属性行独立落一个槽位，行数不设限时工坊被动可以「全效果满值堆」——36 键全开
        /// 等于一个白送的无限增益容器。上限取 **3** = 内置 504 条的实际最大键数（1 键 314 行 / 2 键 189 行 /
        /// 3 键 1 行 = W15_P01a），因此随包数据零冲突（内置全行校验见 tests 的数据驱动帽锁）。</para>
        /// <para>消费面（三处共用本常量，禁第二份字面量）：解析层 <see cref="TryParseEffects"/>（CSV 列、V3 容器
        /// <see cref="PassiveDefParamRules.TryValidateEffects"/>、入池 <see cref="PassiveDefRows.TryBuild"/> 全部经此）、
        /// lint 红码 <see cref="SkillDefV3Lint.RPassiveEffectCountExceeded"/>、工坊新增行拦截
        /// （<c>SkillForgePanel.OnPassiveEffectAdd</c>）。</para>
        /// </summary>
        public const int MaxPassiveEffects = 3;

        // ---------------- 被动 condition ----------------

        /// <summary>
        /// 15b：事件触发器内置冷却键名（`condition.icd`，秒；缺省 0 = 旧行为「每触发独立」）。
        /// 键名单一真源：运行时读取（<see cref="PassiveEventGateRules.ResolveEventIcd"/>）与值域校验
        /// （<see cref="TryParseCondition"/>）都引用本常量，不各写一份字面量。
        /// </summary>
        public const string IcdKey = "icd";

        /// <summary>
        /// 被动触发几率键名（`condition.chance`，百分比 0~100）。
        /// 键名单一真源：V3 顶层已有 <c>chance</c> 字段，<c>passive_condition</c> 容器**不收**本键
        /// （<see cref="PassiveDefParamRules.TryValidateCondition"/> 按本常量拒收），故三处（词表 / 值域 / 容器拒收）同源。
        /// </summary>
        public const string ChanceKey = "chance";

        /// <summary>
        /// 15b：内置冷却上限（秒，1 小时）。超过此值在游戏节奏上没有意义，
        /// 与「逐键一个上限常量」范式一致（如 <see cref="SkillProjectileExtras.MaxSpawnHeight"/> 一族）。
        /// </summary>
        public const float MaxConditionIcdSeconds = 3600f;

        public static readonly IReadOnlyList<string> ConditionKeys = new[]
        {
            "hp_pct", ChanceKey, "stack", "duration", "radius", "distance", "tag",
            // M8-11/C33：光环作用集合是否含施法者自身（0/1，缺省 1 = 旧行为）。
            // 键名单源 = AuraPulseRules.IncludeSelfKey（取键规则同一处 ResolveIncludeSelf）。
            AuraPulseRules.IncludeSelfKey,
            // 15b：内置冷却（秒，0 = 旧行为；只对事件触发器生效，值域见 TryParseCondition）
            IcdKey
        };

        // ---------------- payload 内联参数 ----------------

        /// <summary>
        /// payload 内联参数白名单（形状层）。其中四个符号键（`stat` / `flag` / `resource` / `type`）
        /// 与工单 11 追加的符号键（`stat2`）只校形状，词表在
        /// <see cref="SkillPrimitivePlan.TryCompile"/> 封口。
        /// </summary>
        public static readonly IReadOnlyList<string> PayloadParamKeys = new[]
        {
            "scale", "ratio", "amount", "duration", "interval", "radius",
            "stat", "value", "max_stacks", "flag", "cooldown", "resource", "count", "type",
            // 工单 11：`apply_buff` 的双属性增益（一条 buff = 一对主/副属性，原子落地）
            "stat2", "value2",
            // 工单 11：`damage` / `dot` 的可选效果扩展
            // legacy 退役批·R4a：`secondary_type` / `secondary_ratio` / `suppress_vanilla_ms` /
            // `tempo_scale` / `tempo_duration` 五键**已真删**（R3a2 删机制 + R4a 改 CSV 12 行后摘白名单），
            // 再写上去是白名单硬拒（不是静默忽略）。
            "stagger", "knockback",
            // 工单 11：`break_terrain` 的地形伤害倍率
            "mult",
            // 06 伤害组成(G10) / 类别掩码(G9，break_terrain)
            "composition", "mask",
            // 09 实体面：formation = 召唤/创造物排布形态（single/circle/line/random）；
            // refresh = 护盾刷新语义。R3a2 已删 field_finisher / field_tag / shatter / shatter_radius /
            // overflow 五键（机制整删，零数据）。
            "formation", "refresh",
            // legacy 退役批·R3c：`heal_resource:zone_duration` 的机制（命中落点持续回复领域）已整删 ⇒
            // 本键只剩**语法留口**（只为 v3 冻结件 W07_A08a 仍写该键 / 旧用户库解析容忍，写了静默无效）。
            // 键名走 SkillEntityParamKeys 常量（禁裸字面量第二源）。
            SkillEntityParamKeys.ZoneDuration,
            // m13：`unit` = 召唤真单位（symbolic；值域单源 SkillSummonUnitCatalog，空串 = 幻影）。
            // 键名走 SkillEntityParamKeys.Unit 常量（禁裸字面量第二源）。
            SkillEntityParamKeys.Unit,
            // 标记引爆(G23)。R3a2 已删 stack_mode / immune_window / cleanse_tag / first_tick_delay /
            // reaction 五键（机制整删，零数据；叠加恢复为账本缺省、免疫窗口/标签/首跳/反应表全无）。
            "mark",
            // 10 跨技冷却作用域(G37)：三个键依次是「作用范围 / 范围取值 / 动作」；
            // 合法取值不在本表复述（词表单源 = SkillCostRules，抄一份值清单就是第二套词表）。
            "cd_scope", "cd_scope_value", "cd_op",
            // M8-R3-c/D6：`teleport_targets` 效果块的目的地模式（四态，`none` 不收）。
            // 本来只活在 `delivery_params`（08 单 dash_move 自身位移），现同键复用给效果块域：
            // 值域与解析仍单源 `SkillDisplacementRules`（TryParseDestinationMode +
            // TryResolveTeleportDestinationMode），本表只负责「语法层允许写」。
            "destination_mode",
            // M8-R4-d/C16：`apply_debuff:mark=` 的引爆伤害专用键（双义拆分；旧 value/scale 仍兼容）。
            // 键名单源 = PayloadSemanticsKeys.MarkBlastFlat / MarkBlastScale（解析在同一处 TryParseMark）。
            PayloadSemanticsKeys.MarkBlastFlat, PayloadSemanticsKeys.MarkBlastScale,
            // v3.2 第 2 步：`base` 伤害基数属性源（damage/dot 效果块；词表单源 StatSourceVocabulary 七词，
            // 缺省 power = 官方锚点 = 现状零回归；语法层值域校验见 CheckStatBase）
            StatSourceVocabulary.ParamKey,
            // melee-empower-qi S1：第 12 种载荷 `launch_projectile` 的自有键（其余 9 枚复用上面已有的
            // radius/count/scale/ratio/type/stagger/knockback）。
            // 键名单源 = SkillLaunchParams 常量（direction/min_distance 是本波新名；speed/distance/pierce/pattern
            // 与投送域同名同键、值域各管各域，prefab 与投送域同名同表 ⇒ 复用 SkillVanillaProjectileCatalog.ParamKey）。
            // 只登记「语法层允许写」——谁消费谁仍由 per-kind 放行表（AllowedPayloadKeys）决定，
            // 既有 11 种 kind 不消费这些键 ⇒ 写上去照样由 CheckWhitelist 拒红（零漂移，spec §6#3）。
            SkillLaunchParams.DirectionKey, SkillLaunchParams.MinDistanceKey,
            "speed", "distance", "pierce", "pattern",
            SkillVanillaProjectileCatalog.ParamKey,
            // 机制补齐波 M5-part0（P0-7）：载荷域核销次数（仅 `apply_buff` 放行）。
            // **禁碰投送域 `charges`**（窗口次数，同名不同义）：载荷域永不复用旧名（B9 裁决）。
            // 值域单源 = <see cref="MaxAttackCharges"/>（整数 1..99；0 只作「未声明」哨兵，不可显式写出）。
            AttackChargesKey,
            // C 波 · S3 · C8（闪身步）：闪烁两键（仅 `apply_buff:stat=hit_immune` 放行）。
            // 键名单源 = <see cref="BlinkOnHitRules"/>（此处只引用常量，禁另写字面量第二源）：
            //   blink_distance = 闪多远（米，0.5~15，缺省 4）；
            //   blink_pierce   = 能不能穿怪（0/1，缺省 1 = 可穿怪不可穿墙）。
            // **历史双计数器键已删**（规格 M3：次数与免疫层共用账本 HitImmune 条目的 Charges）——
            // 不要因为「看着像缺一个次数键」就把它补回来（源码锁：全仓无该字面量）。
            BlinkOnHitRules.BlinkDistanceKey, BlinkOnHitRules.BlinkPierceKey,
            // 机制补齐波批 3 · S2（载荷域新键片）：
            //   stagger_flat = damage 的定值削韧通道（与乘区正交，docs/参数契约.md §5.7）；
            //   shield_max_cap = 盾上限覆盖%（只服务 apply_buff:stat=shield_hp）。
            // 键名单源：stagger_flat = PayloadSemanticsKeys 常量（禁裸字面量第二源）；shield_max_cap 与
            // refresh 同族 ⇒ 常量归 SkillEntityParamKeys（八键种子清单之外的扩展键，见该常量注释）。
            // legacy 退役批·R3b：flat / crowd_scale_pct / crowd_max_pct 三键**机制已删**（v4 零行、不计价），
            // 常量仍登记在册 = 语法白名单留口（v3 冻结件/旧库仍写）。R4 尘拍乙：**永久留口 + 标已废弃**
            // （真删会让冻结件编译红）；写了不生效由 lint 黄码 `legacy_key_deprecated` 显式提示。
            PayloadSemanticsKeys.Flat, PayloadSemanticsKeys.StaggerFlat,
            SkillEntityParamKeys.ShieldMaxCap,
            PayloadSemanticsKeys.CrowdScalePct, PayloadSemanticsKeys.CrowdMaxPct,
            // C 波 · S2 · C1（免死金牌）：触发载荷三键（仅 `apply_buff:stat=death_ward` 消费）。
            // 键名单源 = <see cref="DeathWardSaveRules"/>（此处只引用常量，禁另写第二份字面量）：
            //   on_lethal_heal_pct = 保命之后回多少血（% 上限血，钳到 0~100）；
            //   on_lethal_cleanse  = 清哪些负面（none / all / custom / vanilla，真复用 SkillCleanseScope + none）；
            //   on_lethal_cd_s     = 给该技写多少秒冷却（0 = 不写）。
            // **换包边界**：旧端白名单没这三键 ⇒ 整条定义编译被拒（不是静默无效），见规格 §1.4。
            DeathWardSaveRules.OnLethalHealPctKey, DeathWardSaveRules.OnLethalCleanseKey, DeathWardSaveRules.OnLethalCooldownKey,
            // C 波 · S4 · C3（伤害重定向）：本 kind 的两个新键（`ratio`/`radius`/`count` 复用上面已有的同名键）。
            // 键名单源 = <see cref="DamageRedirectRules"/>（此处只引用常量，禁另写字面量第二源）：
            //   redirect_mode  = 分给怪还是转给建筑（必填，两值闭集）；
            //   self_take_pct  = 自身仍承受多少（只有建筑变体消费，缺省 0 = 全额转嫁）。
            // **R3 已撤 `per_target_cap`**（吃满口径不再需要单只上限）：禁以任何形式把它补回来。
            DamageRedirectRules.RedirectModeKey, DamageRedirectRules.SelfTakePctKey,
            // C 波 · S6 · C6/C7（脚下平台 / 多段跳）：两个新 kind 各自的键（都是载荷域，**不写 delivery_params**）。
            // 键名单源 = FootPlatformRules / AirJumpRules（此处只引用常量，禁另写字面量第二源）：
            //   platform_mode      = air|water（符号键，值域见 FootPlatformRules.TryParseMode）；
            //   platform_thickness = 板厚（米，钳 0.1~0.5）；
            //   descend_speed      = 蹲键按住时的下降速度（米/秒，钳 0.5~8）；
            //   air_jump_count     = 空中跳段数（整数 1~5，缺省 2）；
            //   air_jump_spirit    = 每次空中跳的魂力（≥0，0 = 免费，缺省 20）；
            //   air_jump_up_speed  = 每次空中跳的竖直速度（米/秒，钳 3~12，缺省 7.0）。
            // **换包边界**：旧端白名单没这六键 ⇒ 整条定义编译被拒（不是静默无效），见规格 §0.4 C6/C7 行。
            FootPlatformRules.ModeKey, FootPlatformRules.ThicknessKey, FootPlatformRules.DescendKey,
            AirJumpRules.CountKey, AirJumpRules.SpiritKey, AirJumpRules.UpSpeedKey
        };

        // ---------------- 工单 11 可选效果扩展的取值范围 ----------------

        /// <summary>削韧倍率上限（`stagger`，1 = 标准踉跄，0 = 关闭）。</summary>
        public const float MaxStaggerMul = 10f;

        /// <summary>
        /// 批 3 · P1-9：削韧**点数**上限（`stagger_flat`）。1000 点 ≈ 万血目标的半条削韧条；
        /// 再高已不是「附带削韧」而是「一击必硬」——硬直量级由目标 `maxHp × m_staggerDamageFactor` 决定，
        /// 作者写成 10000 一定是误把点数当伤害。与 <see cref="MaxStaggerMul"/>（倍率）**量纲不同，禁混用**。
        /// </summary>
        public const float MaxStaggerFlatPoints = 1000f;


        /// <summary>击退倍率上限（`knockback`，1 = 标准击退，0 = 关闭）。</summary>
        public const float MaxKnockbackMul = 10f;

        /// <summary>
        /// 击退**倍率 → 米**的换算系数（wire 里 `knockback` 是倍率，运行时 <c>hit.m_pushForce = 倍率 × 本常量</c>，
        /// 面板/文案一律按米显示）。
        /// <para>**单源纪律**：执行器写 <c>m_pushForce</c> 与工坊实时上限文案（<see cref="SkillForgeLimitRules"/>）都读本常量，
        /// 禁在任何地方写裸 <c>10f</c> 换算或把「帽 100 米」抄成第二个数（100 米 = <see cref="MaxKnockbackMul"/> × 本常量）。</para>
        /// </summary>
        public const float KnockbackMetersPerMul = 10f;

        /// <summary>地形伤害倍率上限（`mult`）。</summary>
        public const float MaxTerrainMult = 10f;

        /// <summary>
        /// 机制补齐波 M5-part0（P0-7）：载荷域 `attack_charges`（核销次数）上限。
        /// 为什么是 99：这是「一放就生效几十次」的短窗计数（设计典型 2~5 次），不是时长；
        /// 三位数已是「整个牌局都生效」的量级，超过就说明作者本意是恒定 buff（应该不写本键），
        /// 而不是次数。上限由语法层硬拒（`TryValidatePayload` 的 CheckRange）与 lint 红
        /// `attack_charges_invalid` 共读本常量——禁两边各写一份数字。
        /// </summary>
        public const int MaxAttackCharges = 99;

        /// <summary>
        /// 载荷域核销次数的键名单源（wire 名固定为 `attack_charges`）。
        /// 与投送域 <see cref="DeliveryParamKeys"/> 的 `charges`（窗口次数）**不同义且永不复用**：
        /// 载荷域写 `charges` 的旧说法已永久废弃（B9 裁决）。
        /// </summary>
        public const string AttackChargesKey = "attack_charges";

        private static readonly HashSet<string> s_targetKeys = ToSet(TargetParamKeys);
        private static readonly HashSet<string> s_deliveryKeys = ToSet(DeliveryParamKeys);
        private static readonly HashSet<string> s_effectKeys = ToSet(EffectKeys);
        private static readonly HashSet<string> s_conditionKeys = ToSet(ConditionKeys);

        // 正数投送键（min > 0）：本表只表达「0 非法」这一半。
        // （R4a：`spread_deg` 已随 CSV 改写真删，不再有该键的上限特例分支。）
        // R2-E1-r3/J1：先前两处都判「0 非法」，本表这一份是永远走不到的 else-if，已删（判据单点）。
        private static readonly HashSet<string> s_deliveryPositive = ToSet(new[]
        {
            "interval", "duration", "speed", "distance", "radius", "delay", "window",
            "tick_interval", "splash_radius", "drain_per_sec"
        });

        private static readonly HashSet<string> s_deliveryInteger = ToSet(new[]
        {
            "count", "charges"
        });

        private static readonly HashSet<string> s_payloadPositive = ToSet(new[]
        {
            "duration", "radius", "amount", "interval",
            // C 波 · S6：板厚 / 下降速度 / 空中跳竖直速度是「必须 >0 才有意义」的量（≤0 写出来就是无效）——
            // 语法层直接拒，不交给运行时的钳制（钳制只兜脏账本/旧定义；方向见各规则的 Clamp*/Effective*）。
            FootPlatformRules.ThicknessKey, FootPlatformRules.DescendKey, AirJumpRules.UpSpeedKey
        });

        private static readonly HashSet<string> s_payloadInteger = ToSet(new[]
        {
            // M5-part0：attack_charges 走「整数 + 下限 1」的同一道 CheckInteger（非整数/0/负值一律编译错），
            // 上限另走一次 CheckRange（1..MaxAttackCharges），与 lint 红同读一个常量。
            "count", "max_stacks", AttackChargesKey,
            // C 波 · S6 · C7：空中跳段数（整数，下限 1 由 CheckInteger，上限 5 由 CheckPayloadExtensions 的 CheckRange）。
            AirJumpRules.CountKey
        });

        /// <summary>
        /// 要求数值取值的参数键（target/delivery/payload 三字典共享；lint「参数值非数字/空值」与编辑器数值回弹的单一真源）。
        /// 符号/枚举/标识符键（stat/flag/resource/type/mode/pattern/destination_mode/distance_mode/…）不在此列。
        /// </summary>
        private static readonly HashSet<string> s_numericParamKeys = ToSet(new[]
        {
            // target_params 数值键（含 06 待实装几何键）
            "radius", "angle", "range", "length", "width",
            // delivery_params 数值键（flag/enum 键 lock_move/pierce/fall/pattern/mode/destination_mode/distance_mode 除外）
            "count", "interval", "duration", "speed", "distance", "delay", "window", "charges",
            "tick_interval", "splash_radius", "drain_per_sec",
            // 片 4a-2（B-2/B16）：持续区域按百分比扣资源的三个数值键（可写 0 = 不扣）。
            // 刻意**不进** s_deliveryPositive：「0 = 不扣」是合法值（同 block_stun 的口径）。
            "drain_spirit_pct", "drain_hp_pct", "drain_stamina_pct",
            // W2b-7/B9：`lifetime` **移出**本表 —— 它现在收「数值秒 | whileChanneling」两种取值，
            // 归「数值或枚举」键族（IsEnumParamKey + TryParseEnumParamValue 按数字优先判真）。
            // 留在这里会让合法 token 被 lint 的「数值键非数字」分支误红（RParamValueNotNumber）。
            "spawn_height", "gravity", "homing", "bounce", "hit_radius", "weapon_scale",
            // payload 数值键（符号键 stat/flag/resource/type/stat2/composition/mask/mark 除外）
            // R3a2：secondary_ratio / suppress_vanilla_ms / tempo_scale / tempo_duration / first_tick_delay /
            // immune_window 六键已从数值键族摘除（机制删；前四枚仅语法白名单留口，不再做数值校验）。
            "scale", "ratio", "amount", "value", "value2", "cooldown", "max_stacks",
            "stagger", "knockback", "mult",
            // M5-part0：载荷域核销次数（数值键——lint「非数字」红与编辑器数值回弹同一单源）
            AttackChargesKey,
            // M8-R4-d/C16：标记引爆专用键（数值；非负，解析处 clamp 到 0）
            PayloadSemanticsKeys.MarkBlastFlat, PayloadSemanticsKeys.MarkBlastScale,
            // melee-empower-qi S1：`launch_projectile` 的贴脸免判距离（payload 域数值键）。
            // speed/distance/radius/count 已在上面投送/目标段落登记（同名同键、数值口径一致），
            // `pierce` 属 0/1 flag 键族（s_flagParamKeys），`direction`/`pattern`/`prefab` 属符号键族——
            // 四口径互斥由 SelfCheck 硬锁。
            SkillLaunchParams.MinDistanceKey,
            // C 波 S1（C10）：盾反眩晕秒数（数值键；0 = 未声明 = 不眩晕，所以**不进** s_deliveryPositive，
            // 否则作者写 0 会被整条拒。值域下限 0 在 TryValidateDeliveryParams 的 reactive_window 分支单独判）。
            SkillReactiveRules.BlockStunKey,
            // C 波 · S3 · C8：闪烁距离（数值键；0/负值/超越上限一律由 CheckPayloadExtensions 硬拒，
            // 所以**不进** s_payloadPositive——那会是同一语义的第二道口径）。
            BlinkOnHitRules.BlinkDistanceKey,
            // C 波 · S2 · C1：免死触发的两个数值键（回血 % / 冷却秒）。**故意不进** s_payloadPositive：
            // 0 是它们的合法值（= 不回血 / 不写冷却），进那张表会让「显式写 0」被整条拒收。
            // 值域（0~100 / 0~600）不在这里判，钳制单源在 DeathWardSaveRules.ResolveSavePlan（规格 §1.3-1）。
            DeathWardSaveRules.OnLethalHealPctKey, DeathWardSaveRules.OnLethalCooldownKey,
            // C 波 · S4 · C3：自留比例（只有建筑变体重定向消费）。**故意不进** s_payloadPositive：
            // 0 是它最常见且合法的值（= 全额转嫁，规格 G2 的缺省），进那张表会让「显式写 0」被整条拒收。
            // 值域（0~1）在 CheckPayloadExtensions 用闭区间判，钳制单源 DamageRedirectRules.ClampSelfTakePct。
            DamageRedirectRules.SelfTakePctKey,
            // C 波 · S6 · C6/C7：平台三键里除 platform_mode（符号键）以外的两枚 + 多段跳三枚。
            // `air_jump_spirit` 进本表（“必须是数字”）但**不进** s_payloadPositive：0 是合法值（免费）。
            FootPlatformRules.ThicknessKey, FootPlatformRules.DescendKey,
            AirJumpRules.CountKey, AirJumpRules.SpiritKey, AirJumpRules.UpSpeedKey,
            // legacy 退役批·R3c：`zone_duration`（秒）机制已删，只剩语法留口 ⇒ 仍进数值键表（lint 判「非数字」），
            // **不进** s_payloadPositive（0 曾是合法值；值域校验随机制一并退役）。
            SkillEntityParamKeys.ZoneDuration
        });

        /// <summary>
        /// 参数键是否要求**数值**取值（lint「参数值非数字/空值」与编辑器数值回弹的单一真源）。
        /// 覆盖范围：target_params / delivery_params / payload 内联参数里的数值键；
        /// **不含** passive EffectKeys/ConditionKeys（独立校验域）与 flag 键（见 <see cref="IsFlagParamKey"/>，与数值键口径并列不重叠）。
        /// 符号/枚举/标识符键（stat/flag/resource/type/mode/pattern/destination_mode/distance_mode/…）返回 false。
        /// </summary>
        public static bool IsNumericParamKey(string key)
        {
            return key != null && s_numericParamKeys.Contains(key);
        }

        /// <summary>
        /// 0/1 开关键（flag 键）单一真源：这些键的取值只能是 "0" 或 "1"（lint 红 + 编辑器回弹）。
        /// 与 <see cref="IsNumericParamKey"/> 并列且不重叠（flag 键不是数值键）；仅覆盖 delivery_params 的开关键。
        /// </summary>
        private static readonly HashSet<string> s_flagParamKeys = ToSet(new[]
        {
            "lock_move", "trigger_on_enter", "pierce",
            // 片 4c-1（Q19 乙 / B18）：`inverse_target_scale` 已退役（零消费），仍留在 flag 键族只为
            // **旧定义的值域不变**（历史行写的是 0/1；从 flag 族摘下会让脏值静默通过校验）。
            "inverse_target_scale", ZoneFollowRules.ParamKey,
            // 片 4a-2（B-2）：toggle 迁移行的隐藏标记键（wire 值钉 "1"；运行期 IsFlagOn 只认字面 "1"，
            // 适配器若出 "true" 会静默读假——所以它属 flag 键族，值域由 IsFlagValue 在语法层/lint/编辑器三处共管）。
            ToggleOriginParamKey,
            // 28 单/C38：`fall`（弹道垂直下落模式）原本错登在数值集，导致 `fall=2`/`fall=0.5`
            // 语法层放行、`Math.Abs(v)>0.0001f` 均判「开」（口径裂缝）。并入 flag 集后由
            // `IsFlagValue` 在语法层/lint/编辑器回弹三处同口径接管 0/1；
            // 消费端 `SkillProjectileExtras.Parse` 的宽容解析不改（0=关、1=开 行为不变，
            // 非 0/1 已在语法层被拦，进不到运行期）。
            "fall",
            // C 波 · S3 · C8：闪烁穿怪（0/1）。缺省 1 = 可穿怪（规格 G2），0 = 撞到角色即停。
            // 与投送域 `pierce`（弹道穿透）同名不同域、各自值域，禁合并。
            BlinkOnHitRules.BlinkPierceKey,
            // 片 B6-a（乙案）：受击触发标记（wire 钉 "1"）。进 flag 族是为了值域三处同口径：
            // 语法层 / lint / 编辑器回弹都只收 0/1。`IsReactiveModifierOnlySet` 读它作例外门槛，
            // `DeliveryPlan.IsReactive` 走 `ReadsFlagToken`（只认字面 "1"）。
            SkillReactiveRules.ReactiveWindowParamKey,
            // 模块组装化批 B2：引导触发标记（钉 "1"）+ 引导专属环绕开关（钉 "1"）。两者都是 flag 族 ⇒
            // 值域由 `IsFlagValue` 在语法层/lint/编辑器回弹三处同口径接管；`DeliveryPlan.IsChannel` 走
            // `ReadsFlagToken`（只认字面 "1"）。跨载体共用 ⇒ 不是形态专属键（不增专属键冻结数）。
            SkillChannelCarrierRules.ChannelHoldParamKey,
            SkillChannelCarrierRules.GuideOrbitParamKey,
            // D22/F10：蓄力齐放标记（wire 钉 "1"）同属 flag 族 ⇒ 值域由 IsFlagValue 在语法/lint/编辑器三处共管；
            // 消费端 DeliveryPlan.ChargeRelease 走 ReadsFlagToken（只认字面 "1"）。
            SkillChannelCarrierRules.ChargeReleaseParamKey
        });

        /// <summary>参数键是否为 0/1 开关键（lint「flag 值非法」与编辑器回弹的单一真源）。</summary>
        public static bool IsFlagParamKey(string key)
        {
            return key != null && s_flagParamKeys.Contains(key);
        }

        /// <summary>
        /// 片 4c-3（A-new-2 方案 a 的运行期读侧）：从 `delivery_params` **原文**读一个 flag 键是否开着。
        /// <para>为何不直接用 <see cref="SkillParamMap"/>：<see cref="DeliveryPlan"/> 只存活原串（<c>RawParams</c>），
        /// 而这里的扫描必须容忍落种写入的空值键（`prefab=`）—— 与 `SkillProjectileExtras.ParseTolerant`
        /// 同一容忍口径（那里是 private，这里重写一份最小扫描并明确注释：两边都只做「k=v 跳过空对」）。</para>
        /// <para>值只认字面 <c>"1"</c>（与 `SkillPrimitivePlan.IsFlagOn` 逐字同口径）：JSON bool 经适配器
        /// 字符串化成 `"true"` 时静默读假是已知陷阱（六审 B-2），所以值域得在写侧把关，读侧不宽容。</para>
        /// </summary>
        public static bool ReadsFlagToken(string rawParams, string key)
        {
            string value = ReadParamToken(rawParams, key);
            return value != null && string.Equals(value, "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 从 `delivery_params` **原文**读一个键的原始取值（缺键 / 空串 / 无 `=` ⇒ <c>null</c>）。
        /// <para>片 B6-a：`hit_timing` 需要一个「读 token 原文」的入口（`ReadsFlagToken` 只能答 0/1），
        /// 两者共用同一扫描（本函数就是那把唯一扇子，禁再写第三份 `Split(';')`）；容忍口径同
        /// <see cref="ReadsFlagToken"/>：空值对（`prefab=`）跳过不报。</para>
        /// </summary>
        public static string ReadParamToken(string rawParams, string key)
        {
            if (string.IsNullOrEmpty(rawParams) || string.IsNullOrEmpty(key)) return null;
            string[] parts = rawParams.Split(SkillParamSyntax.PairSeparator);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (!string.Equals(part.Substring(0, eq).Trim(), key, StringComparison.Ordinal)) continue;
                string value = part.Substring(eq + 1).Trim();
                return value.Length == 0 ? null : value;
            }
            return null;
        }

        /// <summary>
        /// flag 键的合法取值（"0"/"1"）判定单源：lint 红 / 编辑器回弹 / 运行时参数校验三处共用，
        /// 收敛分散的 "0"/"1" 字面量，防口径漂移。
        /// </summary>
        public static bool IsFlagValue(string v)
        {
            return v == "0" || v == "1";
        }

        // ---------------- 入口 ----------------

        public static bool TryParseTargetParams(SkillTargeting targeting, string raw, out SkillParamMap map, out string error)
        {
            map = SkillParamMap.Empty;
            if (!SkillParamSyntax.TryParseParamMap(raw, out map, out error)) return false;
            return TryValidateTargetParams(targeting, map, out error);
        }

        /// <summary>
        /// 校验一份**已经解析好的** target_params（供计划编译层复用：宿主/测试直接给集合时不必绕回字符串）。
        /// </summary>
        public static bool TryValidateTargetParams(SkillTargeting targeting, SkillParamMap map, out string error)
        {
            error = null;
            if (map == null) map = SkillParamMap.Empty;

            string ctx = "targeting=" + SkillV2Enums.ToWire(targeting);
            if (!CheckWhitelist(map, s_targetKeys, TargetParamKeys, "参数", ctx, out error)) return false;

            if (!CheckPositive(map, "radius", ctx, out error)) return false;
            if (!CheckPositive(map, "range", ctx, out error)) return false;
            if (!CheckPositive(map, "length", ctx, out error)) return false;
            if (!CheckPositive(map, "width", ctx, out error)) return false;
            if (!CheckRange(map, "angle", 0f, 360f, true, true, ctx, out error)) return false;

            switch (targeting)
            {
                case SkillTargeting.Self:
                    if (!map.IsEmpty)
                    {
                        error = ctx + " 不接受任何参数（实际 '" + map.Describe() + "'）";
                        return false;
                    }
                    return true;
                case SkillTargeting.AlliesRadius:
                case SkillTargeting.EnemyCircleSelf:
                case SkillTargeting.EnemyCirclePoint:
                case SkillTargeting.WorldTerrain:
                    return RequireKey(map, "radius", ctx, out error);
                case SkillTargeting.EnemyFrontSingle:
                    return RequireKey(map, "range", ctx, out error);
                case SkillTargeting.EnemyCone:
                    return RequireKey(map, "angle", ctx, out error);
                case SkillTargeting.EnemyLine:
                    return RequireKey(map, "length", ctx, out error);
                case SkillTargeting.None:
                    error = "瞄准阶段缺失（targeting=none），卡片流不完整，请先添加瞄准阶段卡";
                    return false;
                default:
                    error = ctx + " 不是合法的 targeting";
                    return false;
            }
        }

        public static bool TryParseDeliveryParams(SkillDelivery delivery, string raw, out SkillParamMap map, out string error)
        {
            map = SkillParamMap.Empty;
            if (!SkillParamSyntax.TryParseParamMap(raw, out map, out error)) return false;
            return TryValidateDeliveryParams(delivery, map, out error);
        }

        /// <summary>
        /// 该投送形态在语法层是否**要求空参数**（空字典才是合法形；写了任何键 ⇒ 整条技能编译失败）。
        ///
        /// **单源纪律**：本函数是「哪些形态不收参数」的唯一判据 ——
        ///   * 语法层 <see cref="TryValidateDeliveryParams"/> 在 switch 之前转调它（不再写 case 清单）；
        ///   * lint 红 <see cref="SkillDefV3Lint.RDeliveryParamsRejectedByShape"/> 转调它（不写第二份的
        ///     instant/empower 字面量清单，防「校验改了、lint 没改」的断环）；
        ///   * 编辑器落种 `SkillForgeEditing.ShapeAcceptsNoParams` 的 delivery 分支也转调它。
        ///
        /// 为什么 `none` **不在**本列：`none` 是「投送阶段缺失」，无论有没有参数都非法（另一种错因）；
        /// 把它算进来会把「缺阶段」误报成「参数写多了」。
        /// </summary>
        public static bool AcceptsNoDeliveryParams(SkillDelivery delivery)
        {
            // instant：瞬发不消费投送参数。
            // empower：窗口（window_type/window_time/window_count/repeat）与载荷（attack_payload）全在 empower 块里，
            //          投送阶段无键可收（W2b-5a / B4，G29 赋能状态机）。
            return delivery == SkillDelivery.Instant || delivery == SkillDelivery.Empower;
        }

        /// <summary>
        /// 「要求空参数」形态的**错因文案**（与判据分开：文案不参与形态归属判定，改文案不影响 lint 口径）。
        /// </summary>
        private static string NoDeliveryParamsReason(SkillDelivery delivery)
        {
            return delivery == SkillDelivery.Empower
                ? "赋能的窗口/载荷在 empower 块里"
                : "瞬发不会消费投送参数";
        }

        /// <summary>
        /// 片 B6-a（乙案）C1/M-A：**受击修饰键唯一例外**——`instant` 形态
        /// **仅当**带 `reactive_window=1` 且**所有键都属受击修饰键组**时放行。
        /// <para>片 B6-c（O1 收窄）：形态门从 `AcceptsNoDeliveryParams`（Instant ∨ Empower）**收窄到 instant**。
        /// 起因是 B6-a 合并签字第 2 条：empower 本来也落在例外里，于是用户库手写
        /// `delivery=empower` + `delivery_params{reactive_window=1;…}` 能编译通过，运行期被 ⑨ 施放分派桥
        /// 按 `IsReactive` 劫持成**受击窗口**（走 `ApplyReactiveWindow` 而不是赋能态）——作者以为配了赋能窗口，
        /// 端内却是一个等不到受击的「永远不生效」技。适配器与内置库都产不出这个形状（适配器 empower 走
        /// `BuildEmpower`），所以收窄不影响任何现役数据；它只拦手写/编辑器直构的那一条边。</para>
        /// <para>为什么要这个例外：乙案把受击从 delivery 枚举槽搬回触发层后，4 条内置行出料
        /// `delivery=instant` + `delivery_params{reactive_window=1;hit_timing=…;window=…;charges=…}`。
        /// 若不放行，这 4 行会被 instant 空参闸整条拒收（历史事故 W15_A07a/W17_A02a/A03a/A09a 同型）。</para>
        /// <para>**为何不改谓词**：`AcceptsNoDeliveryParams` 是三道源码锁（SkillDefLintShapeParamsTests R5/R6、
        /// SkillForgeSeedRequiredKeysTests）夹住的纯函数（真集恰 = Instant/Empower）；把它改成带参判断会破 R5
        /// 的枚举扫描语义，且 TryValidateDeliveryParams 的 switch 无 Instant case ⇒ 翻谓词会落 default 编译红。
        /// 所以谓词一字不动，例外只在本侧（与 lint 侧）以一个**单源助手**表达。</para>
        /// <para>值域不在这里重校：调用方在到达本助手前已经跑过白名单 / 形态归属 / 逐键值域三道循环
        /// （reactive_window 走 flag 族 0/1、hit_timing 走枚举词表、window/charges 走正数），本助手只答
        /// 「这个非空集合能不能当成变异合法携带」。</para>
        /// </summary>
        public static bool IsReactiveModifierOnlySet(SkillDelivery delivery, SkillParamMap map)
        {
            // 只为「不收参数的形态里的 instant」开例外（其它形态本来就能带键，无需此门；
            // empower 虽是空参形态，但它的语义是武装窗口，放它进来 = ⑨ 桥劫持 —— 见上方 O1 段）。
            if (delivery != SkillDelivery.Instant) return false;
            if (map == null || map.IsEmpty) return false;
            string flag = map.GetRaw(SkillReactiveRules.ReactiveWindowParamKey);
            if (!string.Equals(flag, "1", StringComparison.Ordinal)) return false;
            foreach (string key in map.Keys)
            {
                if (!SkillReactiveRules.IsReactiveModifierKey(key)) return false;
            }
            return true;
        }

        /// <summary>
        /// 模块组装化批 B2：从已解析的投送参数里读一个 **flag 族**键是否开着（只认字面 "1"）。
        /// <para>为何不用 `SkillPrimitivePlan.IsFlagOn`：那是运行期计划层（宿主面）的私有口径，语法层不能反向依赖；
        /// 本助手与 `SkillParamRules.ReadsFlagToken`（原串面）逐字同口径（都只认 "1"）。</para>
        /// </summary>
        private static bool IsFlagToken(SkillParamMap map, string key)
        {
            string raw = map == null ? null : map.GetRaw(key);
            return string.Equals(raw == null ? null : raw.Trim(), "1", StringComparison.Ordinal);
        }

        /// <summary>
        /// 校验一份**已经解析好的** delivery_params（同上，包含形态归属检查）。
        /// </summary>
        public static bool TryValidateDeliveryParams(SkillDelivery delivery, SkillParamMap map, out string error)
        {
            error = null;
            if (map == null) map = SkillParamMap.Empty;

            string ctx = "delivery=" + SkillV2Enums.ToWire(delivery);
            if (!CheckWhitelist(map, s_deliveryKeys, DeliveryParamKeys, "参数", ctx, out error)) return false;

            // 模块组装化批 B2：引导载体白名单硬闸（防「配得进、端内无派发器」的死配置）。
            // 修饰键写在 zone/chain 上 = 引导期没有逐 tick 派发它们的语义（有 instant 等价替代）⇒ 语法层就拒，
            // 与矩阵禁格、lint 三处同口径。instant 上的修饰键由下方的「不收参数形态」闸自然拦下（新编码用
            // legacy channel_hold wire 表达无载体引导，永远走不到这里）。
            if (delivery != SkillDelivery.Projectile
                && delivery != SkillDelivery.ChannelHold
                && IsFlagToken(map, SkillChannelCarrierRules.ChannelHoldParamKey))
            {
                error = ctx + " 不接受引导标记 " + SkillChannelCarrierRules.ChannelHoldParamKey
                        + "=1（引导目前只开 " + SkillChannelCarrierRules.SupportedCarrierWireList
                        + " 载体；区域/连锁引导有瞬发等价替代）";
                return false;
            }

            // 形态归属：专属键只能在它自己的投送形态里出现
            foreach (string key in map.Keys)
            {
                if (IsDeliveryKeyAllowed(delivery, key)) continue;
                error = ctx + " 不接受参数 '" + key + "'（该键只属于 delivery="
                        + SkillV2Enums.ToWire(DeliveryKeyOwner(key))
                        + "，不能用在 delivery=" + SkillV2Enums.ToWire(delivery) + " 上）";
                return false;
            }

            foreach (string key in map.Keys)
            {
                string vraw = map.GetRaw(key);
                if (s_deliveryPositive.Contains(key))
                {
                    // 片 4a-2（A7 前移的契约面）：`persistent_zone` 的 duration 允许 0 = **无限存续**
                    // （18 条 toggle 迁移行；运行期语义归 4c-1 的 Spawn 分支）。值域在下面的 zone 分支
                    // 用 CheckRange(0, +∞, 闭, 闭) 表达，此处跳过「正数」这一半，防两条口径打架。
                    if (string.Equals(key, "duration", StringComparison.Ordinal) && delivery == SkillDelivery.PersistentZone) continue;
                    if (!CheckPositive(map, key, ctx, out error)) return false;
                }
                else if (s_deliveryInteger.Contains(key))
                {
                    if (!CheckInteger(map, key, 1, ctx, out error)) return false;
                }
                else if (IsDeliveryFlagKey(key))
                {
                    if (!IsFlagValue(vraw))
                    {
                        error = ctx + " 参数 '" + key + "' 只能是 0 或 1（实际 '" + vraw + "'）";
                        return false;
                    }
                }
                else if (IsEnumParamKey(key))
                {
                    // N12：枚举键（pattern/mode/destination_mode/distance_mode）走枚举校验，
                    // 不再落进末尾「取值不是数字」分支。值域与合法值文案单源在 TryParseEnumParamValue。
                    string allowed;
                    if (!TryParseEnumParamValue(key, vraw, out allowed))
                    {
                        error = ctx + " 参数 '" + key + "' 只能是 " + allowed
                                + "（实际 '" + vraw + "'）";
                        return false;
                    }
                }
                else if (IsSymbolicDeliveryKey(key))
                {
                    // 07 refine#3：符号键（prefab / weapon_prefab）取值走资源白名单校验，
                    // 值域单源分别是 SkillVanillaProjectileCatalog / SkillVanillaWeaponCatalog（分派在
                    // TryParseSymbolicDeliveryValue 内部按 s_symbolicDeliveryHandlers 查表，本处不写键名）。
                    // 必须排在末尾 IsNumber 分支之前，否则会被当「取值不是数字」误报。
                    string symError;
                    string symHint;
                    if (!TryParseSymbolicDeliveryValue(key, vraw, out symError, out symHint))
                    {
                        error = ctx + " 参数 '" + key + "'：" + symError + "（建议：" + symHint + "）";
                        return false;
                    }
                }
                else if (!SkillParamSyntax.IsNumber(vraw))
                {
                    error = ctx + " 参数 '" + key + "' 的取值 '" + vraw + "' 不是数字";
                    return false;
                }
            }

            // 形态层「要求空参数」：判据单源 = AcceptsNoDeliveryParams（instant / empower 两支已从 switch 收口到
            // 这一处，switch 里不再写 case 清单）。文案走 NoDeliveryParamsReason（instant 与 empower 的错因不同，
            // 但「谁收空参」只有一份判据）。
            if (AcceptsNoDeliveryParams(delivery))
            {
                if (!map.IsEmpty)
                {
                    // 片 B6-a（乙案）C1/M-A：受击修饰键**唯一例外**（单源 = IsReactiveModifierOnlySet）。
                    // 命中 ⇒ 本形态可携 reactive_window=1 + hit_timing/window/charges（值域已在上面逐键校过）；
                    // 不命中（无标记/混了载体参数）⇒ 原红（仍是「瞬时不吃参数」的历史口径）。
                    if (IsReactiveModifierOnlySet(delivery, map)) return true;
                    error = ctx + " 不接受任何参数（" + NoDeliveryParamsReason(delivery)
                            + "，实际 '" + map.Describe() + "'）";
                    return false;
                }
                return true;
            }

            switch (delivery)
            {
                case SkillDelivery.Projectile:
                    if (!RequireKey(map, "speed", ctx, out error)) return false;
                    // 模块组装化批 B2：引导×投射物（`channel_hold=1` 修饰键）多一个必需键 `duration` ——
                    // 引导时长是「总弹数 = (floor(duration/tick)+1)×count」的分母，缺它运行时按 0 秒算 =
                    // 施放即结（作者看不到任何报错）。与 legacy channel_hold 的 duration 必需同口径。
                    if (IsFlagToken(map, SkillChannelCarrierRules.ChannelHoldParamKey))
                        return RequireKey(map, "duration", ctx, out error);
                    return true;
                case SkillDelivery.ChainJump:
                    return RequireKey(map, "count", ctx, out error);
                case SkillDelivery.DashMove:
                    return RequireKey(map, "distance", ctx, out error);
                case SkillDelivery.PersistentZone:
                    // 片 4a-2：duration=0 合法（无限存续；4c-1 接 Spawn 层 +∞ 哨兵语义），负值仍拒
                    return RequireKey(map, "duration", ctx, out error)
                           && CheckRange(map, "duration", 0f, float.MaxValue, true, true, ctx, out error);
                case SkillDelivery.ChannelHold:
                    return RequireKey(map, "duration", ctx, out error);
                case SkillDelivery.ReactiveWindow:
                    return RequireKey(map, "window", ctx, out error) && CheckBlockStunRange(map, ctx, out error);
                case SkillDelivery.None:
                    error = "投送阶段缺失（delivery=none），卡片流不完整，请先添加投送阶段卡";
                    return false;
                default:
                    error = ctx + " 不是合法的 delivery";
                    return false;
            }
        }

        /// <summary>
        /// C 波 S1（C10）：`reactive_window` 的 `block_stun`（盾反眩晕秒数）值域。
        /// **只拒负值与非数字/非有限值**：0 = 未声明 = 不眩晕（等价于不写本键，G3 的逐位旧行为）；
        /// 正数 = 眩晕秒数。
        /// <para>为什么**不在语法层**设上限：上限 <see cref="SkillReactiveRules.MaxBlockStunSeconds"/> 是
        /// 「运行时钳制 + 黄 lint」两件套（照 `armor_break` 的「钳制 + 黄」范式）：硬拒会把「写 3.5 想表达很强」
        /// 的定义整条变成编译失败，而运行时钳到 3s 已经保证不会出现无限硬控（C 波规格 m26：红码冗余，只留 3s 上限黄）。</para>
        /// </summary>
        private static bool CheckBlockStunRange(SkillParamMap map, string ctx, out string error)
        {
            error = null;
            string key = SkillReactiveRules.BlockStunKey;
            if (!map.Has(key)) return true;
            float v;
            if (!map.TryGetFloat(key, out v) || float.IsNaN(v) || float.IsInfinity(v))
            {
                error = ctx + " 参数 '" + key + "' 必须是数字（实际 '" + map.GetRaw(key) + "'）";
                return false;
            }
            if (v < 0f)
            {
                error = ctx + " 参数 '" + key + "' 不能为负（实际 " + SkillParamSyntax.Fmt(v)
                        + "；0 = 不眩晕，正数 = 眩晕秒数）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 枚举型投送参数键（取值非数字、走词表校验）单一真源：
        /// `pattern`（弹道预设）、`mode`（安全位移模式）、
        /// `destination_mode`（G3 传送目的地）、`distance_mode`（G15 位移距离语义）、
        /// `lifetime`（W2b-7/B9：**数值或枚举**混合键，取值同时接受秒数与 `whileChanneling`；
        /// 负值语法层放行、运行时 clamp 到 0，故对外文案写「秒数（负值按 0 处理）」，W2b-9a 订正 N2）。
        /// 与 <see cref="IsNumericParamKey"/> / <see cref="IsFlagParamKey"/> 三者并列不重叠：
        /// 枚举键既不是数值键也不是 0/1 开关键，校验入口统一为 <see cref="TryParseEnumParamValue"/>。
        /// </summary>
        public static bool IsEnumParamKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            switch (key)
            {
                case "pattern":
                case "destination_mode":
                case "distance_mode":
                    return true;
                // 片 B6-a（乙案）：受击时机（on_damage / on_block）。枚举值域单源 = SkillReactiveRules（
                // IsReactiveModifierOnlySet 的例外只放行本键，不放行任意自由文本）。
                case SkillReactiveRules.HitTimingParamKey:
                    return true;
                // 模块组装化批 B2：引导环绕朝向（aim/up/down/outward）。值域单源 = SkillChannelCarrierRules。
                case SkillChannelCarrierRules.OrbitFacingParamKey:
                    return true;
                default:
                    // W2b-7/B9：`lifetime` 是唯一的「数字优先 + 枚举兑底」混合键（值域单源同下方函数）
                    return key == TraversalRules.ModeParamKey
                           || string.Equals(key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// 枚举型投送参数的取值校验（单一真源）：合法返回 true 并把该键的合法值文案写进 <paramref name="allowedWireList"/>，
        /// 非法返回 false（文案同样给出，供报错直接用）。运行时参数校验、编辑器回弹、lint 三方共用本入口。
        /// </summary>
        public static bool TryParseEnumParamValue(string key, string raw, out string allowedWireList)
        {
            if (string.Equals(key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal))
            {
                // W2b-7/B9：`lifetime` 是**数字优先 + 枚举兑底**的混合键 —— 数字串先认（旧数值路径逐位不变，
                // 负值依旧语法层放行、运行时 clamp 到 0，与 07 口径一致），非数字才认 `whileChanneling`；
                // 两者都不是 ⇒ 红（本函数就是语法层与 lint 共用的词表源，禁在别处再写一份 token 判定）。
                allowedWireList = "秒数（负值按 0 处理）或 " + SkillProjectileExtras.WhileChannelingToken;
                return SkillParamSyntax.IsNumber(raw) || SkillProjectileExtras.IsWhileChannelingToken(raw);
            }
            if (key == "pattern")
            {
                allowedWireList = SkillV2Enums.ProjectilePatternWireList;
                return SkillV2Enums.IsProjectilePattern(raw);
            }
            if (key == TraversalRules.ModeParamKey)
            {
                allowedWireList = string.Join(", ", TraversalRules.ModeWireNames);
                SpecialTraversalMode ignoredMode;
                return TraversalRules.TryParseMode(raw, out ignoredMode);
            }
            if (key == SkillDisplacementRules.DestinationModeKey)
            {
                allowedWireList = SkillDisplacementRules.DestinationModeWireList;
                SkillDestinationMode ignoredDestination;
                return SkillDisplacementRules.TryParseDestinationMode(raw, out ignoredDestination);
            }
            if (key == SkillDisplacementRules.DistanceModeKey)
            {
                allowedWireList = SkillDisplacementRules.DistanceModeWireList;
                SkillDistanceMode ignoredDistance;
                return SkillDisplacementRules.TryParseDistanceMode(raw, out ignoredDistance);
            }
            if (string.Equals(key, SkillReactiveRules.HitTimingParamKey, StringComparison.Ordinal))
            {
                // 片 B6-a：受击时机两档（on_damage/on_block）。词表与解析同源 = SkillReactiveRules
                // （N2 口径：这里只做转发，不另写一份 token 判定）。
                allowedWireList = SkillReactiveRules.HitTimingWireList;
                SkillHitTiming ignoredTiming;
                return SkillReactiveRules.TryParseHitTiming(raw, out ignoredTiming);
            }
            if (string.Equals(key, SkillChannelCarrierRules.OrbitFacingParamKey, StringComparison.Ordinal))
            {
                // 模块组装化批 B2：环绕朝向四值。词表与解析同源 = SkillChannelCarrierRules
                // （只做转发，禁另写一份 token 判定）。
                allowedWireList = string.Join(", ", SkillChannelCarrierRules.OrbitFacingWireNames);
                string ignoredFacing;
                return SkillChannelCarrierRules.TryParseOrbitFacing(raw, out ignoredFacing);
            }

            allowedWireList = "";
            return false;
        }

        // ---------------- 07 refine#3：符号型投送参数（引用名）+ 形态消费软提示 ----------------

        /// <summary>
        /// 符号型投送参数键（取值是「引用名」，值域在各自的资源白名单里）单一真源。
        /// 与 <see cref="IsNumericParamKey"/> / <see cref="IsFlagParamKey"/> / <see cref="IsEnumParamKey"/> 四者并列不重叠：
        /// 符号键既不进数值判定、也不进 0/1 开关判定、也不走枚举词表。
        /// 目前两个键（`s_symbolicDeliveryHandlers` 是唯一名单，新增符号键只改那张表）：
        /// `prefab`（值域 = <see cref="SkillVanillaProjectileCatalog"/> 的 44 条原版投射物造型）、
        /// `weapon_prefab`（值域 = <see cref="SkillVanillaWeaponCatalog"/> 的 78 条原版武器造型）。
        /// </summary>
        public static bool IsSymbolicDeliveryKey(string key)
        {
            SymbolicDeliveryHandler handler;
            return TryGetSymbolicHandler(key, out handler);
        }

        /// <summary>符号键的值域目录：一个符号键 = 一套「名字表 + 三个文案口子」，校验逻辑共用一份。</summary>
        private delegate bool SymbolicNormalize(string raw, out string canonicalName);

        /// <summary>
        /// 符号型投送参数的**唯一名单**（键 → 值域目录）。此前只有 `prefab` 一个键，校验逻辑直接内联写死了
        /// 四遍 `SkillVanillaProjectileCatalog` 调用；R4-b/C28 加第二个键时不能把那四行再抄一份
        /// （「同语义两处各写」是 M8 三大断环根因），所以改成表驱动：新增符号键只在这里加一行。
        /// </summary>
        private readonly struct SymbolicDeliveryHandler
        {
            public readonly string Key;
            /// <summary>人话名词（报错文案里说「原版造型」还是「原版武器造型」）。</summary>
            public readonly string Noun;
            public readonly SymbolicNormalize TryNormalize;
            public readonly Func<string, string> WritableOf;
            public readonly Func<string, string> AliasOf;
            public readonly Func<string> ExamplesHint;
            public readonly Func<string, string> RejectReason;

            public SymbolicDeliveryHandler(string key, string noun,
                SymbolicNormalize tryNormalize, Func<string, string> writableOf, Func<string, string> aliasOf,
                Func<string> examplesHint, Func<string, string> rejectReason)
            {
                Key = key;
                Noun = noun;
                TryNormalize = tryNormalize;
                WritableOf = writableOf;
                AliasOf = aliasOf;
                ExamplesHint = examplesHint;
                RejectReason = rejectReason;
            }
        }

        private static readonly SymbolicDeliveryHandler[] s_symbolicDeliveryHandlers = new[]
        {
            new SymbolicDeliveryHandler(SkillVanillaProjectileCatalog.ParamKey, "原版造型",
                SkillVanillaProjectileCatalog.TryNormalize, SkillVanillaProjectileCatalog.WritableOf,
                SkillVanillaProjectileCatalog.AliasOf, () => SkillVanillaProjectileCatalog.ExamplesHint,
                SkillVanillaProjectileCatalog.RejectReason),
            new SymbolicDeliveryHandler(SkillVanillaWeaponCatalog.ParamKey, "原版武器造型",
                SkillVanillaWeaponCatalog.TryNormalize, SkillVanillaWeaponCatalog.WritableOf,
                SkillVanillaWeaponCatalog.AliasOf, () => SkillVanillaWeaponCatalog.ExamplesHint,
                SkillVanillaWeaponCatalog.RejectReason),
        };

        /// <summary>按键名取符号键的值域目录（无此键返回 false）。</summary>
        private static bool TryGetSymbolicHandler(string key, out SymbolicDeliveryHandler handler)
        {
            handler = default(SymbolicDeliveryHandler);
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < s_symbolicDeliveryHandlers.Length; i++)
            {
                if (string.Equals(s_symbolicDeliveryHandlers[i].Key, key, StringComparison.Ordinal))
                {
                    handler = s_symbolicDeliveryHandlers[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 符号型投送参数的取值校验（单一真源）：语法层、运行期计划编译、编辑器回弹、lint 四方共用。
        /// **空值 = 未设**（refine#4 P0：照 `hit_radius=0` 哨兵范式，落种会写 `prefab=` 空串），返回 true 不报错；
        /// 非空则必须是「可写入形式」（小写标识符）且命中白名单。
        /// 失败时 <paramref name="error"/> 是人话原因、<paramref name="hint"/> 是「怎么改」的建议（带示例）。
        /// 值域目录由 <paramref name="key"/> 在 `s_symbolicDeliveryHandlers` 里查（单源；本函数不写任何具体键名）。
        /// </summary>
        public static bool TryParseSymbolicDeliveryValue(string key, string raw, out string error, out string hint)
        {
            error = null;
            hint = null;
            SymbolicDeliveryHandler handler;
            if (!TryGetSymbolicHandler(key, out handler)) return true;

            string v = raw == null ? "" : raw.Trim();
            if (v.Length == 0) return true;   // 未设 = 自制造型（旧行为），不红不报

            // 先卡「可写入形式」：`delivery_params` 只收小写标识符，带大写/中文的写法存进去必报语法错
            if (!SkillParamSyntax.IsIdentifier(v))
            {
                string canonical;
                if (handler.TryNormalize(v, out canonical))
                {
                    error = handler.Noun + "取值「" + v + "」必须写成全小写（字母/数字/下划线）";
                    hint = "改成 " + handler.WritableOf(canonical) + "（" + handler.AliasOf(canonical) + "）";
                }
                else
                {
                    error = handler.RejectReason(v);
                    hint = handler.ExamplesHint();
                }
                return false;
            }

            string name;
            if (TryResolveWritableSymbolicValue(key, v, out name)) return true;

            error = handler.RejectReason(v);
            hint = handler.ExamplesHint();
            return false;
        }

        /// <summary>
        /// 符号键存储值的「可写入形式」解析单源：必须是小写标识符（`delivery_params`
        /// 语法层只收这种）且命中**该键自己的**白名单（值域目录由键名在 `s_symbolicDeliveryHandlers` 查）。
        /// 运行期参数包、编辑器回弹、lint、CSV 校验全走这一处；空串 = 未设，返回 false（不归错）。
        /// 白名单表本身保持纯表（不反向依赖 SkillParamRules）。
        /// </summary>
        public static bool TryResolveWritableSymbolicValue(string key, string raw, out string canonicalName)
        {
            canonicalName = "";
            SymbolicDeliveryHandler handler;
            if (!TryGetSymbolicHandler(key, out handler)) return false;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            if (v.Length == 0 || !SkillParamSyntax.IsIdentifier(v)) return false;
            return handler.TryNormalize(v, out canonicalName);
        }

        /// <summary>
        /// 符号键 `prefab`（原版弹道造型）的专用壳——既有调用点/测试沿用，内里与其它符号键同一条路径。
        /// </summary>
        public static bool TryResolveWritablePrefab(string raw, out string prefabName)
        {
            return TryResolveWritableSymbolicValue(SkillVanillaProjectileCatalog.ParamKey, raw, out prefabName);
        }

        /// <summary>符号键 `weapon_prefab`（原版武器造型）的专用壳。</summary>
        public static bool TryResolveWritableWeaponPrefab(string raw, out string weaponPrefabName)
        {
            return TryResolveWritableSymbolicValue(SkillVanillaWeaponCatalog.ParamKey, raw, out weaponPrefabName);
        }

        /// <summary>
        /// 该键是否允许「空值 = 未设」（lint 空值红字的豁免单源）。
        /// 符号键照 `hit_radius=0` 哨兵范式：空串就是「没选原版造型」，属于合法缺省，不能当「值为空」报红。
        /// </summary>
        public static bool AllowsEmptyValueAsUnset(string key)
        {
            if (IsSymbolicDeliveryKey(key)) return true;
            // 09：field_tag 空串 = 未设（照 prefab= 空哨兵范式；编辑器落种/清空不报「缺少取值」）
            if (SkillEntityParamKeys.AllowsEmptyValueAsUnset(key)) return true;
            // G3 收口片：位移枚举键空值 = 未设（distance_mode= / destination_mode=），与 prefab= 空哨兵同口径，
            // 避免编辑器落种写空串时报「缺少取值」（潜伏修：当前无活跃空值键，补断言防复发）。
            return key == SkillDisplacementRules.DistanceModeKey || key == SkillDisplacementRules.DestinationModeKey;
        }

        /// <summary>
        /// 07 弹道参数包里**只被 `projectile` 弹道消费**的键：写在别的投送形态上语法合法，但运行时不读
        /// （闸门 16801：此前被静默忽略，lint 也不报）。
        /// <para>
        /// **例外（W2b-7/B9）**：本表里的 `lifetime` 已扩成三形态（projectile + persistent_zone +
        /// dash_move:portal）。本表仍包含它（保留「07 弹道家族」归属与分种子次序），但
        /// <see cref="IsDeliveryKeyConsumedByShape"/> / <see cref="DeliveryKeyConsumedShapeLabel"/>
        /// 在循环前**先特判**它 —— 新增消费形态只改那两处，不要往循环里塞分支。
        /// </para>
        /// </summary>
        public static readonly IReadOnlyList<string> ProjectileOnlyParamKeys = new[]
        {
            "spawn_height", "fall", "gravity", "homing", "bounce", "lifetime", "hit_radius",
            SkillVanillaProjectileCatalog.ParamKey
        };

        /// <summary>
        /// 投送参数键是否会被**当前投送形态**真的消费（软提示用；共享键一律 true）。
        /// 与 <see cref="IsDeliveryKeyAllowed"/> 分工：后者是硬错误白名单（写错形态直接编译失败），
        /// 本函数只回答「这个形态读不读这个键」，供 lint 黄字提醒。
        /// `weapon_scale` / `weapon_prefab` 是两个跨形态的 07 键：projectile 管弹道造型与尺寸，
        /// channel_hold 管引导飞剑模型（W01_A02 万剑归宗 = channel_hold + orbit_weapon_volley，
        /// 见 data/active_skill_defs.csv:3），所以不能一刀切只放行 projectile，否则会给能用的键报假警。
        ///
        /// 本表是**形态归属的唯一判据**（lint 黄、C34/C36 均走这里，禁再建第三个白名单）：
        /// <list type="bullet">
        /// <item>`spawn_height`/`fall`/…/`prefab`（<see cref="ProjectileOnlyParamKeys"/>）与 `weapon_scale`：07 弹道家族；</item>
        /// <item>`destination_mode`/`distance_mode`（08 位移语义）：**只有** `dash_move` 读它
        ///   （`SkillDisplacementRules.TryResolve` → `TraversalRuntime`），写成 projectile 的
        ///   `destination_mode=to_caster` 以前永远不生效也无提示（C34）。</item>
        /// <item>**形态专属键**（<see cref="DeliveryExclusiveParamKeys"/>，R4a 后现值 11 枚：`pattern`/`splash_radius`/
        ///   `pierce`/`trigger_on_enter`/`tick_interval`/`follow_caster`/`drain_per_sec`
        ///   + zone drain 三键 + `toggle_origin`）：
        ///   以前本函数根本不查它们，写错形态全无黄（C24 残余）——现由 <see cref="TryGetDeliveryExclusiveOwner"/> 同一张表判。
        ///   注：`inverse_target_scale` 已随片 4c-1（Q19 乙）退役并摘出本表，不再参与本判据。</item>
        /// </list>
        /// 注：`count` **不归本函数**——它在多数形态上真有读者（chain_jump 跳数 /
        /// dash_move 传送门数），唯一「键在没人读」的组合是 `channel_hold` + 不读 count 的钩子，
        /// 判据归 <see cref="IsDeliveryCountConsumedBy"/>（special_handler 维度，不是形态维度）。
        /// </summary>
        public static bool IsDeliveryKeyConsumedByShape(SkillDelivery delivery, string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            // `weapon_scale` 与 `weapon_prefab`（R4-b/C28）是唯一两个跨形态的 07 键：
            // projectile 管弹道本体造型/尺寸，channel_hold 管引导飞剑模型；两者同一对消费形态，不拆开写。
            if (string.Equals(key, "weapon_scale", StringComparison.Ordinal)
                || string.Equals(key, SkillVanillaWeaponCatalog.ParamKey, StringComparison.Ordinal))
            {
                return delivery == SkillDelivery.Projectile || delivery == SkillDelivery.ChannelHold;
            }
            // C34：08 位移语义两键只被冲刺位移消费（终点/距离都走 TraversalRuntime 同一条路径）
            if (string.Equals(key, SkillDisplacementRules.DistanceModeKey, StringComparison.Ordinal)
                || string.Equals(key, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal))
            {
                return delivery == SkillDelivery.DashMove;
            }
            // W2b-7/B9：`lifetime` 从「只被弹道消费」扩到**三形态**（projectile + persistent_zone + dash_move:portal）。
            // 它仍留在 ProjectileOnlyParamKeys 名单里（那张表还管着 spawn_height/fall/… 六个纯弹道键），
            // 所以必须在本循环前先特判 —— 否则 zone/portal 上合法的 lifetime 会被误报「写了没人读」黄字。
            if (string.Equals(key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal))
            {
                return delivery == SkillDelivery.Projectile
                       || delivery == SkillDelivery.PersistentZone
                       || delivery == SkillDelivery.DashMove;
            }
            for (int i = 0; i < ProjectileOnlyParamKeys.Count; i++)
            {
                if (string.Equals(ProjectileOnlyParamKeys[i], key, StringComparison.Ordinal))
                {
                    return delivery == SkillDelivery.Projectile;
                }
            }
            // C24（28 单）：形态专属键（DeliveryExclusiveParamKeys，现 13 枚）也必须在这里判 ——
            // 原先只认 weapon_scale + 07 弹道包，专属键写错形态全无黄（静默忽略）。
            // 判据复用同一张单源表（TryGetDeliveryExclusiveOwner），**不另建第三个白名单**；
            // 排在上面三类特例之后：那些是「跨形态/软归属」键，不在专属表里。
            SkillDelivery exclusiveOwner;
            if (TryGetDeliveryExclusiveOwner(key, out exclusiveOwner)) return delivery == exclusiveOwner;
            return true;
        }

        /// <summary>
        /// 该键会被消费的投送形态人话（软提示文案用；共享键返回空串）。
        /// 文案单源 = <see cref="SkillForgeFieldLabels.Delivery"/>：本函数**不持有任何中文形态名**，
        /// 形态改名只改标签表（与判据层 <see cref="IsDeliveryKeyConsumedByShape"/> 同一批形态）。
        /// </summary>
        public static string DeliveryKeyConsumedShapeLabel(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            // 唯一跨形态的 07 键：projectile 管原版造型/武器模型，channel_hold 管引导飞剑模型
            // （`weapon_prefab` 与 `weapon_scale` 同一对形态，R4-b/C28）
            if (string.Equals(key, "weapon_scale", StringComparison.Ordinal)
                || string.Equals(key, SkillVanillaWeaponCatalog.ParamKey, StringComparison.Ordinal))
            {
                return SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.Projectile))
                       + " / " + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.ChannelHold));
            }
            // C34：08 位移两键的唯一消费者
            if (string.Equals(key, SkillDisplacementRules.DistanceModeKey, StringComparison.Ordinal)
                || string.Equals(key, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal))
            {
                return SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.DashMove));
            }
            // W2b-7/B9：`lifetime` 的三形态消费人话（与 IsDeliveryKeyConsumedByShape 同一张判据，禁分叉）
            if (string.Equals(key, SkillProjectileExtras.KeyLifetime, StringComparison.Ordinal))
            {
                return SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.Projectile))
                       + " / " + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.PersistentZone))
                       + " / " + SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.DashMove));
            }
            for (int i = 0; i < ProjectileOnlyParamKeys.Count; i++)
            {
                if (string.Equals(ProjectileOnlyParamKeys[i], key, StringComparison.Ordinal))
                {
                    return SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(SkillDelivery.Projectile));
                }
            }
            // C24（28 单）：形态专属键的消费形态人话也从同一张归属表推导
            SkillDelivery exclusiveOwner;
            if (TryGetDeliveryExclusiveOwner(key, out exclusiveOwner))
            {
                return SkillForgeFieldLabels.Delivery(SkillV2Enums.ToWire(exclusiveOwner));
            }
            return "";
        }

        /// <summary>
        /// `count` 的消费归属（C36 方案 A，F3 裁决口径）：**判据落在 `special_handler` 维度，不是投送形态维度**。
        /// 实测：`channel_hold` 的**通用引导路径**（`DdPrimitiveChannel`）全文件不读 `Delivery.Count`；
        /// 读它的是**钩子分支**——具体哪几个钩子读 `count`、各自用在哪（发数 / 目标数 / 产量），
        /// **唯一真源是本函数下方的 return 表达式**（R2-E1-r2/O-1 扩过判据集）；
        /// 本注释与其它文件都**不再抄一份名单**（抄一份就漏一处 = M8 三大断环根因「同语义两处各写」）。
        /// 所以「键在、没人读」只发生在 `channel_hold` + 不读 `count` 的钩子（含无钩子）上。
        /// <para>
        /// **事实校正（模块组装化批 B1，2026-12-11）**：引导**不是**「只结算一次」——`DdPrimitiveChannel`
        /// 每 tick 走 `ExecutePulse`，载荷是**全周期结算**的（旧矩阵禁因那句「引导只结算一次」是错的，本批已改真话）。
        /// 通用引导不读 `count` 的真因是它**没有载体派发器**：每个脉冲仍是一次单体结算，不按 `count` 连发。
        /// 批 B2 实装「引导内逐 tick 派发载体」后的口径（模块组装化批 2，2026-12-11）：带载体的引导编码为
        /// `delivery=projectile` + `delivery_params.channel_hold="1"`，逐 tick SpawnVolley 真的按 `count` 连发 ⇒
        /// `count` 是真消费键；但那个形状的 `delivery` **不是** ChannelHold ⇒ 本函数第一个分支已直接返回 true，
        /// **逻辑无需改动**（B1 预留的「ChannelHold 返回 true」翻面实际不做：本分支现在只服务 legacy
        /// `delivery=channel_hold`（无载体、逐脉冲单体直结算，仍不读 count），翻面会把 legacy 行的真实黄字消隐）。
        /// </para>
        /// 
        /// 两种返回值语义（两侧同源：lint 黄 + 编辑器保留键）：
        /// <list type="bullet">
        /// <item>false：本组合没人读 `count` ⇒ lint 黄（<see cref="SkillDefV3Lint.YChannelCountNotConsumed"/>），
        ///   编辑器不因「键没人读」而落种（<see cref="SkillForgeEditing.SeedCarryOverKeys"/> 按保留键处置）。</item>
        /// <item>true：本规则不管。`channel_hold` + 读 `count` 的钩子确实读它；其它形态下 `count` 各有读者
        ///   （chain_jump 跳数 / dash_move 传送门数）；`projectile` 的弹数归 07 弹道家族另管，
        ///   而且 projectile 出厂自带 `count=1`，在这里判黄会让每张新建卡出厂即黄（F3 明确禁止）。</item>
        /// </list>
        /// 落种侧传 <see cref="SkillSpecialHandler.None"/>（卡片新建时还没有钩子信息）= 通用引导不落 `count`；
        /// 玩家要配某个读 `count` 的钩子时自行添加该键（钩子权威列表见 `docs/参数契约.md` §5）。
        /// </summary>
        public static bool IsDeliveryCountConsumedBy(SkillDelivery delivery, SkillSpecialHandler handler)
        {
            if (delivery != SkillDelivery.ChannelHold) return true;
            // R2-E1-r2/O-1：下面这几行 return 表达式就是钩子全集；新增读者只改这一处
            // （lint 黄 + 落种保留键自动跟随，黄文案也从本函数推导）。
            // 模块组装化 B5b：环绕齐射 / 位移跨越两臂随枚举硬退役摘除（引导×投射物新编码 Kind=Projectile，
            // 首行 `delivery != ChannelHold` 直接 return true，不走本判据）。
            return handler == SkillSpecialHandler.ConjureFood;
        }

        /// <summary>
        /// 形态专属键的归属：`trigger_on_enter`/`tick_interval` 只属于 `persistent_zone`（踩踏陷阱 + 独立脉冲间隔），
        /// `follow_caster`/`drain_per_sec` 也只属于 `persistent_zone`（跟随施法者 + 区域持续扣魂），
        /// `pattern`/`splash_radius`/`pierce` 只属于 `projectile`（弹道预设与溅射穿透）。
        /// （片 4c-1 / Q19 乙：旧的 `inverse_target_scale` → `channel_hold` 归属已随反比缩放退役摘除；
        /// 该键在语法白名单里仍可写（旧定义能编译），但不再归任何形态、运行期零消费。）
        /// 其它共享键（interval/duration/...）对任意形态都返回 true。
        ///
        /// 注意两层的分工（C34/C36 后更明显）：本函数是**硬**白名单，只收「写错形态就该编译失败」的形态专属键；
        /// 而「语法合法、但当前形态/钩子下没人读」的软形态归属（位移两键 / `count`）
        /// 归 <see cref="IsDeliveryKeyConsumedByShape"/> / <see cref="IsDeliveryCountConsumedBy"/>，只报 lint 黄。
        /// 两者刻意不同手段：硬拒会让历史 CSV 回流/手写定义**整条技能静默消失**（运行时只写一条 LogWarning），
        /// 而这类 P3 缺口的目标是「让静默变可见」，不是把旧定义打死。
        /// </summary>
        public static bool IsDeliveryKeyAllowed(SkillDelivery delivery, string key)
        {
            SkillDelivery owner;
            if (!TryGetDeliveryExclusiveOwner(key, out owner)) return true;
            return delivery == owner;
        }

        /// <summary>形态专属键的归属形态（仅用于报错文案；共享键不在此列）。</summary>
        public static SkillDelivery DeliveryKeyOwner(string key)
        {
            SkillDelivery owner;
            if (!TryGetDeliveryExclusiveOwner(key, out owner))
            {
                throw new ArgumentOutOfRangeException("key", "'" + key + "' 不是形态专属投送参数");
            }
            return owner;
        }

        // ---------------- 07 refine#4 P2：参数键四口径互斥硬锁 ----------------

        /// <summary>
        /// 参数键四口径（数值 / 0-1 开关 / 枚举 / 符号）**互斥**自检：同一个键不得被两族同时认领。
        /// 注册处（四个 IsXxx）本身是软约束（写重判定会让验证走错分支却不报），本自检把它升成硬锁：
        /// xUnit 断言为空 + 插件加载期 SelfTest 打日志（总判定里重叠 = FAIL；收口片已移除静态构造 Debug.Assert，防 TypeInitializationException）。
        /// 返回问题清单（空 = 通过）。
        /// </summary>
        public static IReadOnlyList<string> SelfCheck()
        {
            var problems = new List<string>();
            var keys = new List<string>();
            CollectKeys(keys, TargetParamKeys);
            CollectKeys(keys, DeliveryParamKeys);
            CollectKeys(keys, PayloadParamKeys);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                if (!seen.Add(key)) continue;   // 同名键在多张表里是正常的（radius 等），去重
                int claims = 0;
                if (IsNumericParamKey(key)) claims++;
                if (IsFlagParamKey(key)) claims++;
                if (IsEnumParamKey(key)) claims++;
                if (IsSymbolicDeliveryKey(key)) claims++;
                if (claims > 1)
                {
                    problems.Add("参数键「" + key + "」同时命中 " + claims
                                 + " 类取值口径（数值/开关/枚举/符号），四口径互斥被破坏");
                }
            }

            // 符号键必须在投送白名单里（否则会出现「校验能过但 lint 当未知键」的断链）。
            // 名单单源 = s_symbolicDeliveryHandlers（新增符号键只要进了那张表，本循环自动盯上）
            for (int i = 0; i < s_symbolicDeliveryHandlers.Length; i++)
            {
                string symKey = s_symbolicDeliveryHandlers[i].Key;
                if (!Contains(DeliveryParamKeys, symKey))
                {
                    problems.Add("符号键「" + symKey + "」未登记在 DeliveryParamKeys");
                }
            }
            return problems;
        }

        private static void CollectKeys(List<string> into, IReadOnlyList<string> from)
        {
            if (from == null) return;
            for (int i = 0; i < from.Count; i++) into.Add(from[i]);
        }

        private static bool Contains(IReadOnlyList<string> list, string key)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        static SkillParamRules()
        {
            // 收口片：静态构造里不再 Debug.Assert（Debug 构建下断言失败会抛异常 → TypeInitializationException，
            // 把整个 SkillParamRules 类炸掉）。四口径互斥改由 SelfTest 加载期日志 + xUnit 兜底锁定。
        }

        /// <summary>布尔开关型投送参数：只认字面量 "0" / "1"（写 true/yes 一律报错）。</summary>
        public static bool IsDeliveryFlagKey(string key)
        {
            // 单一真源：交付参数里的 0/1 开关键均收敛到 IsFlagParamKey（与数值键口径并列）
            return IsFlagParamKey(key);
        }

        public static bool TryParsePayloads(string raw, out List<SkillPayloadSpec> payloads, out string error)
        {
            if (!SkillParamSyntax.TryParsePayloadList(raw, out payloads, out error)) return false;

            for (int i = 0; i < payloads.Count; i++)
            {
                if (!TryValidatePayload(payloads[i], out error)) return false;
            }
            return true;
        }

        /// <summary>校验单个 payload（种类专属白名单 + 必需键 + 取值范围；符号键只校形状，词表在计划编译层封口）。</summary>
        public static bool TryValidatePayload(SkillPayloadSpec spec, out string error)
        {
            error = null;
            string ctx = "payload=" + spec.WireName;
            HashSet<string> allowed = AllowedPayloadKeys(spec.Kind);
            // ownerHint 走中文渲染（refine#2）：拒红文案里的效果块名不许出现 wire 英文名
            if (!CheckWhitelist(spec.Params, allowed, null, "参数", ctx, out error, PayloadKeyConsumedKindsLabel)) return false;

            foreach (string key in spec.Params.Keys)
            {
                if (IsSymbolicPayloadKey(key)) continue;
                if (s_payloadPositive.Contains(key))
                {
                    if (!CheckPositive(spec.Params, key, ctx, out error)) return false;
                }
                else if (s_payloadInteger.Contains(key))
                {
                    if (!CheckInteger(spec.Params, key, 1, ctx, out error)) return false;
                }
                else if (key == "ratio")
                {
                    if (!CheckRange(spec.Params, key, 0f, 1f, true, true, ctx, out error)) return false;
                }
                else if (!spec.Params.TryGetFloat(key, out float _))
                {
                    error = ctx + " 参数 '" + key + "' 的取值 '" + spec.Params.GetRaw(key) + "' 不是数字";
                    return false;
                }
            }

            // M5-part0（P0-7）：`attack_charges` 上限。下限 1 与非整数已由 s_payloadInteger 的 CheckInteger 拒掉，
            // 本处只管上限（1..MaxAttackCharges）；上限常量与 lint 红 `attack_charges_invalid` 共读一个常量。
            // 为什么不静默钳制：次数是作者语义（写 200 次本意肯定是「恒效」），静默改成 99 会让他看不出错。
            if (!CheckRange(spec.Params, AttackChargesKey, 1f, MaxAttackCharges, true, true, ctx, out error)) return false;

            if (!CheckPayloadExtensions(spec, ctx, out error)) return false;

            // v3.2 第 2 步：`base` 属性源值域校验放在 switch 之前（只对 damage/dot 生效——其它 kind 写 base
            // 由 per-kind 白名单先拒；不放 switch 内是为了保住 tests/SkillForgeSeedRequiredKeysTests 的
            // per-kind switch 源码提取锚「每 kind 的 RequireKey 行紧贴 case」，防 stacked-case 误归属）。
            if ((spec.Kind == SkillPayloadKind.Damage || spec.Kind == SkillPayloadKind.Dot)
                && !CheckStatBase(spec, ctx, out error))
            {
                return false;
            }

            switch (spec.Kind)
            {
                case SkillPayloadKind.Dot:
                    return RequireKey(spec.Params, "duration", ctx, out error);
                case SkillPayloadKind.HealResource:
                    return RequireSymbol(spec.Params, "resource", ctx, out error);
                case SkillPayloadKind.ApplyBuff:
                case SkillPayloadKind.ApplyDebuff:
                    return RequireSymbol(spec.Params, "stat", ctx, out error);
                case SkillPayloadKind.BreakTerrain:
                    return RequireKey(spec.Params, "radius", ctx, out error);
                case SkillPayloadKind.SetCooldownOrFlag:
                    return RequireSymbol(spec.Params, "flag", ctx, out error);
                case SkillPayloadKind.AllyDamageShare:
                    if (!RequireKey(spec.Params, "ratio", ctx, out error)) return false;
                    return CheckRange(spec.Params, "ratio", 0f, 1f, false, true, ctx, out error);
                case SkillPayloadKind.TeleportTargets:
                    // M8-R3-c/D6：目的地四态是硬必需键（无目的地 = 不知道往哪挪）。
                    // 注：这里的字面量 "destination_mode" 与 SkillDisplacementRules.DestinationModeKey 同值，
                    // 不用常量是因为 tests/SkillForgeSeedRequiredKeysTests 的源码锁只认字面量写法；
                    // 等值由 SkillTeleportTargetsSchemaTests 钉住（常量漂移即红）。
                    if (!RequireSymbol(spec.Params, "destination_mode", ctx, out error)) return false;
                    return CheckTeleportDestinationMode(spec, ctx, out error);
                case SkillPayloadKind.DamageRedirect:
                    // C 波 · S4 · C3：`redirect_mode` 必填（无模式 = 不知道分给谁，安静跑成「不重定向」是更难查的错）。
                    // 注：字面量与 DamageRedirectRules.RedirectModeKey 同值，不用常量是因为
                    // tests/SkillForgeSeedRequiredKeysTests 的源码锁只认字面量写法；
                    // 等值由 tests/DamageRedirectLockTests 的常量锁钉住（漂移即红）。
                    // 值域（两词闭集）与其它键区间在 CheckPayloadExtensions 里判（早于本 switch，不重复）。
                    return RequireSymbol(spec.Params, "redirect_mode", ctx, out error);
                default:
                    return true;
            }
        }

        /// <summary>
        /// M8-R3-c/D6：`teleport_targets` 的 `destination_mode` 值域校验（四态，`none` 不收）。
        /// 判据单源 <see cref="SkillDisplacementRules.TryResolveTeleportDestinationMode"/> ——
        /// 语法层（本处）与 lint 红（`SkillDefV3Lint.CheckTeleportTargetDestination`）调**同一个函数**，
        /// 禁在任一侧重写一份四值/`none` 判据（同语义两处各写 = 下次改词表必断一环）。
        /// </summary>
        private static bool CheckTeleportDestinationMode(SkillPayloadSpec spec, string ctx, out string error)
        {
            error = null;
            SkillParamMap map = spec.Params ?? SkillParamMap.Empty;
            string raw = map.GetRaw(SkillDisplacementRules.DestinationModeKey);
            SkillDestinationMode mode;
            if (SkillDisplacementRules.TryResolveTeleportDestinationMode(raw, out mode, out error)) return true;
            error = ctx + " 的 " + SkillDisplacementRules.DestinationModeKey + "：" + error;
            return false;
        }

        /// <summary>
        /// v3.2 第 2 步：`base` 属性源值域校验（七词，判据单源 <see cref="StatSourceVocabulary.TryParse"/>，
        /// lint 红与运行时求值用同一张表）。缺省（不写）= power = 官方锚点现状（零回归）；
        /// 词表外一律硬拒（红）——写错词会让技能编译失败、运行时静默消失，宁可报错不放行
        /// （与 stat/resource/type 同族口径）。
        /// </summary>
        private static bool CheckStatBase(SkillPayloadSpec spec, string ctx, out string error)
        {
            error = null;
            SkillParamMap map = spec.Params ?? SkillParamMap.Empty;
            string raw = map.GetRaw(StatSourceVocabulary.ParamKey);
            if (string.IsNullOrEmpty(raw)) return true;   // 缺省 power
            StatSourceKind kind;
            if (StatSourceVocabulary.TryParse(raw, out kind)) return true;
            error = ctx + " 的 base '" + raw + "' 不在属性源词表内（合法值：" + StatSourceVocabulary.Choices() + "）";
            return false;
        }

        /// <summary>
        /// 工单 11 可选效果扩展的取值范围与「成对出现」规则：
        /// <list type="bullet">
        /// <item>`stagger` / `knockback` 是**倍率**（1 = 基准，0 = 关闭），所以允许 0。</item>
        /// <item>`stat2` + `value2` 必须成对（副属性要给名字与数值，避免静默 0 值增益）。</item>
        /// </list>
        /// R3a2：`secondary_type`/`secondary_ratio` / `tempo_*` / `suppress_vanilla_ms` / `immune_window` /
        /// `first_tick_delay` 六键机制已删 ⇒ 值域与成对规则一并撤除（语法白名单留口的键不再校值）。
        /// 词表（`stat2` 是不是合法增益槽位）仍在 <see cref="SkillPrimitivePlan.TryCompile"/> 封口，这里只校形状与数值区间。
        /// </summary>
        private static bool CheckPayloadExtensions(SkillPayloadSpec spec, string ctx, out string error)
        {
            error = null;
            SkillParamMap map = spec.Params ?? SkillParamMap.Empty;

            if (!CheckRange(map, "stagger", 0f, MaxStaggerMul, true, true, ctx, out error)) return false;
            if (!CheckRange(map, "knockback", 0f, MaxKnockbackMul, true, true, ctx, out error)) return false;
            if (!CheckRange(map, "mult", 0f, MaxTerrainMult, false, true, ctx, out error)) return false;

            // 批 3 · S2：五个新载荷键的值域（区间常量全单源，禁在本处写裸数字）。
            //   stagger_flat 的**下限 0 是合法值**（= 不生效），
            //   故不收进 s_payloadPositive（那里要求 > 0），只在本处用闭区间 [0, 上限]。
            if (!CheckRange(map, PayloadSemanticsKeys.StaggerFlat, 0f, MaxStaggerFlatPoints, true, true, ctx, out error)) return false;

            // 11 refine#3 G1：mask 的取值词表单源在 SkillTerrainMaskRules（词名或 0..31 位掩码），
            // per-kind 放行之后这里补值域校验，避免「写得进去但编译期才炸」。
            if (map.Has("mask") && !SkillTerrainMaskRules.TryParse(map.GetRaw("mask"), out SkillTerrainMask _))
            {
                error = ctx + " 的 mask '" + map.GetRaw("mask") + "' 非法（合法值："
                        + SkillVocabularyFormat.Join(SkillTerrainMaskRules.Names) + "，或 0..31 位掩码）";
                return false;
            }

            // 收口片：composition 值域（词表 + 占比 > 0 + 段数 ≤10）单源在 SkillDamageComposition.TryParse。
            // R3a2：`falloff` 键机制已删（SkillDamageFalloff 整删）⇒ 无值域校验。
            if (map.Has("composition"))
            {
                SkillDamageComposition ignoredComp;
                string compError;
                if (!SkillDamageComposition.TryParse(map.GetRaw("composition"), out ignoredComp, out compError))
                {
                    error = ctx + " 的 composition 非法：" + compError;
                    return false;
                }
            }

            // 09 实体面：排布形态 / 护盾刷新语义 / 召唤单位的取值校验（值域单源 SkillEntityParamKeys）
            string entitySymError;
            string entitySymHint;
            for (int i = 0; i < SkillEntityParamKeys.Symbolic.Count; i++)
            {
                string symKey = SkillEntityParamKeys.Symbolic[i];
                if (!map.Has(symKey)) continue;
                if (!SkillEntityParamKeys.TryValidateSymbolicValue(symKey, map.GetRaw(symKey), out entitySymError, out entitySymHint))
                {
                    error = ctx + " 的 " + symKey + "：" + entitySymError + "（建议：" + entitySymHint + "）";
                    return false;
                }
            }

            // 批 3 · P1-10：盾上限覆盖%（比例 1%..500% 最大生命；只服务下方「护盾产出」守卫放行的路径）
            if (!CheckRange(map, SkillEntityParamKeys.ShieldMaxCap, SkillEntityParamKeys.MinShieldMaxCapPct, SkillEntityParamKeys.MaxShieldMaxCapPct, true, true, ctx, out error)) return false;

            // 09：refresh 只在护盾产出路径上有意义（`apply_buff:stat=shield_hp` 的盾）。
            // R3a2：`shatter` / `shatter_radius` / `overflow` 三键机制已删，同族守卫只剩 refresh / shield_max_cap。
            bool isShieldBuff = spec.Kind == SkillPayloadKind.ApplyBuff
                && string.Equals((map.GetRaw("stat") ?? "").Trim(), "shield_hp", StringComparison.Ordinal);
            if (!isShieldBuff
                && (map.Has(SkillEntityParamKeys.Refresh)
                    // 批 3 · P1-10：`shield_max_cap` 与 refresh 同一条守卫（写在非护盾产出上 = 静默无效，故拒红）
                    || map.Has(SkillEntityParamKeys.ShieldMaxCap)))
            {
                error = ctx + " 的 refresh/shield_max_cap 只适用于护盾产出（apply_buff:stat=shield_hp）";
                return false;
            }

            // C 波 · S3 · C8（闪身步）：两个闪烁键只服务 `apply_buff:stat=hit_immune`。
            // 与上面 refresh/shatter 的「只适用于护盾产出」同族守卫：写在别的属性上 = 静默无效，
            // 所以语法层硬拒（**不另开 lint 红码** —— 规格 m27 的裁决：能硬拒的不要只靠提示）。
            if (map.Has(BlinkOnHitRules.BlinkDistanceKey) || map.Has(BlinkOnHitRules.BlinkPierceKey))
            {
                bool isHitImmuneBuff = spec.Kind == SkillPayloadKind.ApplyBuff
                    && (string.Equals((map.GetRaw("stat") ?? "").Trim(), BlinkOnHitRules.HitImmuneWireName, StringComparison.Ordinal)
                        || string.Equals((map.GetRaw("stat2") ?? "").Trim(), BlinkOnHitRules.HitImmuneWireName, StringComparison.Ordinal));
                if (!isHitImmuneBuff)
                {
                    error = ctx + " 的 " + BlinkOnHitRules.BlinkDistanceKey + "/" + BlinkOnHitRules.BlinkPierceKey
                            + " 只适用于 apply_buff:stat=" + BlinkOnHitRules.HitImmuneWireName + "（闪身步的免伤层）";
                    return false;
                }

                // 距离区间与运行时钳制同源（BlinkOnHitRules 一对常量），越界硬拒而非静默钳——
                // 静默钳会让「写了 40 米」的作者永远不知道自己的数没生效（与 attack_charges 同口径）。
                if (!CheckRange(map, BlinkOnHitRules.BlinkDistanceKey,
                        BlinkOnHitRules.MinBlinkDistanceMeters, BlinkOnHitRules.MaxBlinkDistanceMeters,
                        true, true, ctx, out error)) return false;

                if (map.Has(BlinkOnHitRules.BlinkPierceKey) && !IsFlagValue(map.GetRaw(BlinkOnHitRules.BlinkPierceKey)))
                {
                    error = ctx + " 参数 '" + BlinkOnHitRules.BlinkPierceKey + "' 只能是 0 或 1（实际 '"
                            + map.GetRaw(BlinkOnHitRules.BlinkPierceKey) + "'）";
                    return false;
                }
            }

            // C 波 · S2 · C1（免死金牌）：`on_lethal_cleanse` 的四词词表硬拒（规格 §1.3-2 / M6）。
            // 与 mask / falloff / composition 同一造法：键在 per-kind 白名单里（apply_buff），
            // 但取值不是数字、也不是 SkillCleanseScope 的线上词全集（多一个 `none`）——
            // 不在这里拒，非法词会静默落成「不清负面」（作者以为清了，实际什么也没发生）。
            // 词表与解析同一单源 = DeathWardSaveRules.TryParseCleanse（禁在本处另写一份 case 表）。
            if (map.Has(DeathWardSaveRules.OnLethalCleanseKey))
            {
                bool hasCleanse;
                SkillCleanseScope scope;
                if (!DeathWardSaveRules.TryParseCleanse(map.GetRaw(DeathWardSaveRules.OnLethalCleanseKey), out hasCleanse, out scope))
                {
                    error = ctx + " 的 " + DeathWardSaveRules.OnLethalCleanseKey + " '"
                            + map.GetRaw(DeathWardSaveRules.OnLethalCleanseKey) + "' 非法（合法值："
                            + DeathWardSaveRules.CleanseWireList + "）";
                    return false;
                }
            }

            // C 波 · S4 · C3（伤害重定向）：两值方向闭集 + `self_take_pct` 闭区间。
            // 分工：`ratio` 的 0~1 广域区间已由上面 `key == "ratio"` 分支判（
            // 本 kind 的 0.9 上钳是**运行时钳制** + lint 黄 `redirect_ratio_extreme`，不是语法错）；
            // `count` ≥1 整数与 `radius` >0 已分别在 `s_payloadInteger` / `s_payloadPositive` 单源里判。
            // 区间常量一律引用 `DamageRedirectRules`（禁在语法层写裸数字，否则「写 0.95」在语法层与运行时两处不一致）。
            if (spec.Kind == SkillPayloadKind.DamageRedirect)
            {
                if (map.Has(DamageRedirectRules.RedirectModeKey))
                {
                    RedirectAim aim;
                    string aimError;
                    if (!DamageRedirectRules.TryParseAim(map.GetRaw(DamageRedirectRules.RedirectModeKey), out aim, out aimError))
                    {
                        error = ctx + " 的 " + DamageRedirectRules.RedirectModeKey + " " + aimError;
                        return false;
                    }
                }
                if (!CheckRange(map, DamageRedirectRules.SelfTakePctKey,
                        DamageRedirectRules.MinSelfTakePct, DamageRedirectRules.MaxSelfTakePct,
                        true, true, ctx, out error)) return false;
            }

            // C 波 · S6 · C6（脚下平台）：`platform_mode` 只能取 `air` / `water`。
            // 与 `on_lethal_cleanse` 同一造法（键在 per-kind 白名单里，但取值不是数字）：不在这里拒，
            // 写错的值会静默落成「缺省 air」——作者以为配了水上行走，实际开了空中漫步。
            // 词表与解析单源 = <see cref="FootPlatformRules.TryParseMode"/>（lint 红 `platform_mode_invalid`
            // 调同一个函数；两层同读一份词表，禁任一侧另写 case 表）。
            if (map.Has(FootPlatformRules.ModeKey))
            {
                FootPlatformMode mode;
                if (!FootPlatformRules.TryParseMode(map.GetRaw(FootPlatformRules.ModeKey), out mode))
                {
                    error = ctx + " 的 " + FootPlatformRules.ModeKey + " '"
                            + map.GetRaw(FootPlatformRules.ModeKey) + "' 非法（合法值："
                            + FootPlatformRules.ModeWireList + "）";
                    return false;
                }
            }

            // C 波 · S6 · C7（多段跳）：段数上限 1..5（下限与非整数已由 s_payloadInteger 的 CheckInteger 拒掉）。
            // 与 `attack_charges` 同口径：上限常量与 lint 红 `air_jump_bad_count` 共读一个常量，
            // **不静默钳制**（段数是作者语义，写 9 段的本意是「飞行」而不是 5 段）。
            if (!CheckRange(map, AirJumpRules.CountKey, AirJumpRules.MinCount, AirJumpRules.MaxCount, true, true, ctx, out error))
            {
                return false;
            }

            // C 波 · S6 · C7：魂力成本 ≥ 0（0 = 免费二段跳是合法写法，所以**不进** s_payloadPositive，只在这里拒负值）。
            // 非数字已由 s_numericParamKeys 的数值循环拒掉，这里只管符号。
            if (map.Has(AirJumpRules.SpiritKey) && map.GetFloat(AirJumpRules.SpiritKey, 0f) < 0f)
            {
                error = ctx + " 的 " + AirJumpRules.SpiritKey + " 不能为负（实际 "
                        + map.GetRaw(AirJumpRules.SpiritKey) + "；0 = 免费）";
                return false;
            }

            if (map.Has("stat2") != map.Has("value2"))
            {
                error = ctx + " 的 stat2 与 value2 必须成对出现（副属性要给名字与数值）";
                return false;
            }

            // melee-empower-qi S1：`launch_projectile` 的自有键值域（spec §3.1.2 逐行）。
            // 放在成对规则之后、只对本 kind 生效：既有 11 种 kind 的 radius/count/pierce 等共享键口径一字不动。
            if (spec.Kind == SkillPayloadKind.LaunchProjectile
                && !CheckLaunchProjectileExtensions(map, ctx, out error))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// melee-empower-qi S1：`launch_projectile` 的键值域（spec §3.1.2 / §3.1.9「值域」行）。
        /// 判据单源：区间常量与方向/造型闭集全部取 <see cref="SkillLaunchProjectileRules"/>（Core 常量表），
        /// `prefab` 值域复用 <see cref="TryParseSymbolicDeliveryValue"/>（与投送域同一张原版投射物造型表，
        /// 禁在本处再写一份 44 条词表）；lint 侧只补「组合语义」四条（§3.1.9），值域不再各写一份。
        /// 越界 = 语法层硬拒（整条定义编译失败），与既有 `CheckRange` 家族同口径。
        /// </summary>
        private static bool CheckLaunchProjectileExtensions(SkillParamMap map, string ctx, out string error)
        {
            error = null;

            if (!CheckRange(map, SkillLaunchParams.SpeedKey, SkillLaunchParams.MinSpeed, SkillLaunchParams.MaxSpeed, true, true, ctx, out error)) return false;
            // distance / radius 是 (0, 上限]：0 在语义上是「原地不出弹 / 零半径」，不按「0 = 不限」放行
            if (!CheckRange(map, SkillLaunchParams.DistanceKey, 0f, SkillLaunchParams.MaxDistance, false, true, ctx, out error)) return false;
            // min_distance 是 [0, 上限]：0 = 关闭贴脸免判（允许贴脸命中），是合法取值
            if (!CheckRange(map, SkillLaunchParams.MinDistanceKey, 0f, SkillLaunchParams.MaxMinDistance, true, true, ctx, out error)) return false;
            if (!CheckRange(map, SkillLaunchParams.RadiusKey, 0f, SkillLaunchParams.MaxRadius, false, true, ctx, out error)) return false;
            if (!CheckRange(map, SkillLaunchParams.CountKey, SkillLaunchParams.MinRingCount, SkillLaunchParams.MaxRingCount, true, true, ctx, out error)) return false;

            if (map.Has(SkillLaunchParams.PierceKey) && !IsFlagValue(map.GetRaw(SkillLaunchParams.PierceKey)))
            {
                error = ctx + " 参数 '" + SkillLaunchParams.PierceKey + "' 只能是 0 或 1（实际 '"
                        + map.GetRaw(SkillLaunchParams.PierceKey) + "'）";
                return false;
            }

            // 方向码：闭集大小写敏感（空串 = 未设 ⇒ 缺省 auto，属符号键空值口径，不红）
            string directionRaw = map.GetRaw(SkillLaunchParams.DirectionKey);
            if (!string.IsNullOrEmpty(directionRaw))
            {
                string normalized;
                if (!SkillLaunchProjectileRules.TryParseDirection(directionRaw, out normalized))
                {
                    error = ctx + " 的 " + SkillLaunchParams.DirectionKey + " '" + directionRaw
                            + "' 不在方向闭集内（合法值：" + SkillLaunchProjectileRules.DirectionWireList
                            + "；大小写敏感，全部小写）";
                    return false;
                }
            }

            // 造型覆写：闭集大小写敏感（空串 = 按方向自动，合法缺省，不红）
            string patternRaw = map.GetRaw(SkillLaunchParams.PatternKey);
            if (!string.IsNullOrEmpty(patternRaw))
            {
                string normalizedPattern;
                if (!SkillLaunchProjectileRules.TryParsePattern(patternRaw, out normalizedPattern))
                {
                    error = ctx + " 的 " + SkillLaunchParams.PatternKey + " '" + patternRaw
                            + "' 不在造型闭集内（合法值：" + SkillLaunchProjectileRules.PatternWireList
                            + "；留空 = 按方向自动）";
                    return false;
                }
            }

            // 原版造型引用名：值域 = SkillVanillaProjectileCatalog（与投送域同一张表、同一个判据函数）
            string prefabRaw = map.GetRaw(SkillLaunchParams.PrefabKey);
            if (!string.IsNullOrEmpty(prefabRaw))
            {
                string symError;
                string symHint;
                if (!TryParseSymbolicDeliveryValue(SkillLaunchParams.PrefabKey, prefabRaw, out symError, out symHint))
                {
                    error = ctx + " 的 " + SkillLaunchParams.PrefabKey + "：" + symError
                            + (string.IsNullOrEmpty(symHint) ? "" : "（建议：" + symHint + "）");
                    return false;
                }
            }

            return true;
        }

        private static bool IsSymbolicPayloadKey(string key)
        {
            // 11 单的符号键（mark）与 06 的 mask 取值不是数字，不排除就会被下面的数值循环判「不是数字」——
            // 词表校验由 lint/计划编译各自单源接手。收口片：composition（type@ratio 列表）也不是纯数字。
            // R3a2：stack_mode / cleanse_tag / reaction 已删。
            // R4a：`secondary_type` 已真删（R3a2 删机制 + CSV 改写 + 白名单摘除），本族不再豁免它。
            return key == "stat" || key == "flag" || key == "resource" || key == "type"
                || key == "stat2"
                || key == "mask"
                || key == "composition"
                // 10 G37：跨技冷却作用范围/范围取值/动作也不是数字（slot/school/tag/all、槽位号、set/reset/add），
                // 词表校验在 SkillPrimitivePlan.TryBuildPayload（cd_scope/cd_op 非法即编译错）
                || key == "cd_scope" || key == "cd_scope_value" || key == "cd_op"
                // v3.2 第 2 步：`base` 是属性源词表键（七词，非数字）——不排除会被数值循环判「不是数字」，
                // 词表校验由语法层 CheckStatBase 与 lint RParamValueInvalid 各自单源接手。
                || string.Equals(key, StatSourceVocabulary.ParamKey, StringComparison.Ordinal)
                // M8-R3-c/D6：teleport_targets 的目的地模式是枚举键（四态），不是数字
                || string.Equals(key, SkillDisplacementRules.DestinationModeKey, StringComparison.Ordinal)
                // melee-empower-qi S1：launch_projectile 的三枚符号/枚举键——
                // direction（闭集 auto/h/v/d/u/t/r/x）、pattern（crescent/lance）、prefab（原版造型白名单）
                // 都不是数字；值域校验由语法层 CheckLaunchProjectileExtensions 与 lint 各自单源接手。
                // 注：pattern/prefab 与投送域同名键共享键名但**值域各管各域**（pattern：投送域五值 / 载荷域两值；
                // prefab：两域同一张表）——与 destination_mode「两域共用词表」的先例同型，禁在此另写词表。
                || string.Equals(key, SkillLaunchParams.DirectionKey, StringComparison.Ordinal)
                || string.Equals(key, SkillLaunchParams.PatternKey, StringComparison.Ordinal)
                || string.Equals(key, SkillLaunchParams.PrefabKey, StringComparison.Ordinal)
                // C 波 · S2 · C1：`on_lethal_cleanse` 是四词词表键（none/all/custom/vanilla），不是数字——
                // 不排除会被下面的数值循环判「不是数字」；值域校验在 CheckPayloadExtensions（见该处注释）。
                || string.Equals(key, DeathWardSaveRules.OnLethalCleanseKey, StringComparison.Ordinal)
                // C 波 · S4 · C3：`redirect_mode` 是两词词表键（to_enemies / to_buildings），不是数字——
                // 不排除会被下面的数值循环判「不是数字」；值域校验在 CheckPayloadExtensions（判据单源
                // DamageRedirectRules.TryParseAim，与运行时参数包、编辑器下拉、lint 同源）。
                || string.Equals(key, DamageRedirectRules.RedirectModeKey, StringComparison.Ordinal)
                // C 波 · S6 · C6：`platform_mode` 是两词枚举键（air|water），不是数字——
                // 不排除会被下面的数值循环判「不是数字」；值域校验在 CheckPayloadExtensions（单源 FootPlatformRules.TryParseMode）。
                || string.Equals(key, FootPlatformRules.ModeKey, StringComparison.Ordinal)
                || SkillEntityParamKeys.IsSymbolicKey(key)
                || PayloadSemanticsKeys.IsSymbolicKey(key);
        }

        private static HashSet<string> AllowedPayloadKeys(SkillPayloadKind kind)
        {
            switch (kind)
            {
                case SkillPayloadKind.Damage:
                    // 工单 11：伤害类 payload 额外允许「击退削韧」；收口片：composition（G10 任意伤害组成）
                    // 批 3 · P1-9：stagger_flat（削韧点数）——定值通道，与乘区（scale/ratio/stagger）正交。
                    // legacy 退役批·R3b：`flat` 定值伤害**机制已删**（v4 零行；W08_A01a/b 由 R1b 折进 scale），
                    //   本表保留它只为语法白名单留口（v3 冻结件仍写 flat=15，不能整条编译失败）。
                    // R3a2：reaction / falloff / secondary_type / secondary_ratio / suppress_vanilla_ms /
                    //   tempo_scale / tempo_duration 七键机制已删；R4a 已把后五枚连 CSV 一起真删（本表不再放行）。
                    return ToSet(new[]
                    {
                        "scale", "ratio", "type",
                        "stagger", "knockback",
                        "composition",
                        PayloadSemanticsKeys.Flat, PayloadSemanticsKeys.StaggerFlat,
                        StatSourceVocabulary.ParamKey
                    });
                case SkillPayloadKind.Dot:
                    // 与 damage 同一套扩展键；dot 另有自己的 duration/interval
                    // 收口片：dot 也放行 composition/falloff（执行端按效果块下标各取各的）
                    // 11 refine#11（找茬 28858②）：dot 也吃状态反应表——放行 reaction，
                    // 消费点 SkillPayloadExecutor.ExecuteDot 与 damage 共用 CombatDamageApplier.ApplyReactionMultiplier。
                    // M8-R1b（C13）：不放行 stagger/knockback——DoT 逐跳只 WriteDamage，放行＝静默无效，故拒红。
                    // v3.2 第 2 步：dot 同 damage 放行 `base`（属性源词表，与 damage 同一消费链）。
                    // 批 3 · P1-9 口径：dot **不放行 stagger_flat** —— 与 stagger/knockback 同一道理
                    //   （逐跳无削韧消费点，放行＝静默无效）。legacy 退役批·R3b：`flat` 机制已删，
                    //   本表留口只为 v3 冻结件/旧库仍写该键（写了静默无效）。
                    return ToSet(new[]
                    {
                        "scale", "ratio", "type", "duration", "interval",
                        // R3a2：secondary_* / suppress_vanilla_ms / tempo_* 五枚机制已删；R4a 已连 CSV 一起真删（不再放行）。
                        //   first_tick_delay / composition 之外的 reaction / falloff 与 field_tag / field_finisher 已整删。
                        "composition",
                        PayloadSemanticsKeys.Flat,
                        StatSourceVocabulary.ParamKey
                    });
                case SkillPayloadKind.HealResource:
                    // legacy 退役批·R3c：`zone_duration`（命中改持续回复领域）机制已整删（零数据零消费）⇒
                    // 本键只作**语法留口**留在 per-kind 表里（v3 冻结件 W07_A08a 仍写它；写了静默无效）；
                    // 只归 heal_resource，别种效果块写了必被 per-kind 白名单拒红。
                    // R3a2：`overflow`（治疗过量转护盾）机制已删 ⇒ 连带撤掉两枚只为它存在的键：
                    //   `refresh`（转出来的盾的刷新语义）与 `duration`（转盾存续）——两者在 heal 上已**零消费**，
                    //   留在表里就是「写了静默无效」。v4/v3/冻结三源 heal 块实测均不含这两枚（0 行）。
                    return ToSet(new[]
                    {
                        "amount", "ratio", "resource", "radius",
                        SkillEntityParamKeys.ZoneDuration
                    });
                case SkillPayloadKind.ApplyBuff:
                    // 工单 11：一条 buff 可携带一对主/副属性（stat2/value2），仍只算一个状态窗口
                    // 11 refine#3：stack_mode/immune_window/cleanse_tag 消费点在 ApplySingleBuffEntry 族
                    // M8-R1b（C12）：放行 radius——执行端 ExecuteApplyBuff 按 p.Radius 半径选友方
                    // （SkillPayloadExecutor.ResolveFriendlyPlayers），此前 per-kind 缺键导致群体增益被自己封死。
                    // M5-part0（P0-7）：放行 attack_charges（核销次数）——本批只落字段与解析，
                    // 消费点（ApplySingleBuffEntry → Charges）归 M5 后续片；其它效果块写本键仍按白名单拒红。
                    // 批 3 · P1-10：放行 shield_max_cap（盾上限覆盖%；只由 ExecuteApplyBuff 的 shield_hp 路径传）。
                    // legacy 退役批·R3b：crowd_scale_pct / crowd_max_pct **机制已删**（v4 零行；
                    //   W03/W21_A05a 守魄 4 块已由 R1b 静态重建为 shield_hp/damage_taken_pct 定值）。
                    //   本表留口：v3 冻结件（golden 对照组）仍写两键，不能整条编译失败。
                    return ToSet(new[]
                    {
                        "stat", "value", "duration", "max_stacks", "stat2", "value2", "radius",
                        AttackChargesKey,
                        SkillEntityParamKeys.ShieldMaxCap,
                        // C 波 · S3 · C8：闪烁两键——只由 ExecuteApplyBuff 的 hit_immune 路径消费（写别的 stat
                        // 在语法层 CheckPayloadExtensions 就拒了，不靠本表）。
                        BlinkOnHitRules.BlinkDistanceKey, BlinkOnHitRules.BlinkPierceKey,
                        // C 波 · S2 · C1：免死触发三键——只由 ApplySingleBuffEntry 的 death_ward 分支消费
                        // （写别的 stat 不会生效：拦截面只认账本 DeathWard 条目，由 lint 红
                        // `on_lethal_keys_without_death_ward` 说清——与闪烁两键的硬拒口径不同，因为
                        // 「只生效一半」在这里是可表达的（同一块里 stat=death_ward、stat2=别的）。
                        DeathWardSaveRules.OnLethalHealPctKey, DeathWardSaveRules.OnLethalCleanseKey,
                        DeathWardSaveRules.OnLethalCooldownKey,
                        PayloadSemanticsKeys.CrowdScalePct, PayloadSemanticsKeys.CrowdMaxPct,
                        SkillEntityParamKeys.Refresh
                    });
                case SkillPayloadKind.ApplyDebuff:
                    // 11 refine#3：immune_window 门控 + mark 层数累积/阈值引爆（消费点 ExecuteApplyDebuff）
                    // 收口片裁决 G2：**不放行 cleanse_tag**（敌人侧标签登记/跨端驱散归 13 单，记债不修）
                    // M8-R4-d/C16：放行 mark 引爆的两个专用键。
                    //
                    // 【片 4a-2 解析承载（Q15/4c-1 提前放行 `scale`）】原口径是「故意不补 scale」（减益幅度读
                    // `value`、引爆倍率走 mark_blast_scale），但片 4a-1 已把零刃 W06_A03a 的 dot 块从
                    // `value` 折算成 `scale=0.5`（尘拍：不必精确保绝对量）⇒ 不放行就会让该块**整条编译失败**
                    // （违反 4a-2 的「1082 条全绿编译」验收门）。因此本片先放行解析，执行端消费点在片 4c-1 补齐。
                    // 【片 4c-1 已消费（D6 措辞修订）】：`apply_debuff:stat=dot` 的幅度现在**统一读 `scale`**
                    // （消费点 SkillPayloadExecutor 的 SkillDebuffKind.Dot 分支，与 `kind=dot` 同一条
                    // ComputePayloadScaleRules.ComputePayloadCoeff 链）。**未写 scale 不等于「幅度 0」**：回退
                    // SkillPayloadScaleRules.DefaultDotTickScale = 0.35（与 dot 块同一兜底常量，单一源）。
                    // 旧口径（读 `value`：≤5 当系数、>5 当绝对点数）已废——`value` 在 dot 上不再有任何消费点。
                    // 批 3 · P1-8：放行 `type`（**既有键的新 per-kind 放行，不新增键名**）——`type` 的
                    // 第 4 语境 = 引爆伤害类型（另三语境：cleanse=净化范围 / break_terrain=地形类型 /
                    // damage·dot=伤害类型）。DetonateMark 已按 p.HasDamageType 取，本处只补解析与白名单。
                    // **禁改名**（改成 blast_type 会让旧定义拒收）。不写 type = 旧行为（引爆落 "damage"）。
                    return ToSet(new[]
                    {
                        "stat", "value", "scale", "duration", "max_stacks",
                        "mark", "type",
                        PayloadSemanticsKeys.MarkBlastFlat, PayloadSemanticsKeys.MarkBlastScale
                    });
                case SkillPayloadKind.Cleanse:
                    // M8-R1b（C12）：放行 radius——执行端 ExecuteCleanse 按 p.Radius 半径选友方，
                    // 此前 per-kind 缺键导致群体驱散被自己封死。
                    // R3a2：`cleanse_tag` 参数机制已删（标签过滤恒 null，按 scope 全清 = 旧路径）。
                    return ToSet(new[] { "count", "type", "radius" });
                case SkillPayloadKind.BreakTerrain:
                    // 工单 11：`mult` = 对树木/岩石/矿脉的地形伤害倍率
                    // 11 refine#3 G1①：`mask` = 类别掩码（此前只在全局白名单，per-kind 缺失导致写了必被拒）
                    return ToSet(new[] { "radius", "type", "mult", "mask" });
                case SkillPayloadKind.SetCooldownOrFlag:
                    // 10 G37：cd_scope / cd_scope_value / cd_op 只在本 kind 被消费（改的是谁/怎么改）
                    // B 波 D 片：放行 `duration`——世界钩子/障碍窗的**时长合法载体**。
                    // 背景：这四条技（W15_A07a / W17_A02a / A03a / A09a）都是 `delivery=instant`，
                    // 而 instant 形态的投送参数**必须为空**（`AcceptsNoDeliveryParams`）⇒ 时长此前无键可写，
                    // 三个宿主读点只能各写死兜底（12 / 25 / 骨墙 7）。本键让作者面能声明窗口秒数，
                    // 解析单源 `HookDurationRules.Resolve`（投送时长优先 → 本键兜底，对齐 C14 `ally_damage_share` 先例）。
                    // **与 `cooldown` 互不替代**：`cooldown` 是冷却/旗标 TTL（`SetCooldownOrFlag` 的冷却语义），
                    // `duration` 是「这个窗口开多久」，两个键同日可写、各读各的（lint 另有黄码提示多 flag 歧义）。
                    return ToSet(new[] { "flag", "cooldown", "value", "cd_scope", "cd_scope_value", "cd_op", "duration" });
                case SkillPayloadKind.AllyDamageShare:
                    // M8-R1b（C14）：放行 duration——AllyDamageShareRuntime 的
                    // 「delivery.Duration 优先 → payload.Duration 兜底」第二段此前因 per-kind 缺键恒不可达（死分支）。
                    return ToSet(new[] { "ratio", "radius", "duration" });
                case SkillPayloadKind.Summon:
                    // 09：本地剪影召唤（零 ZDO）。count/duration/radius/scale 为现有共享键，
                    // formation 只在本 kind 下被消费（词表/钳制单源 SkillFormationVocabulary + SummonParams）
                    // m13：`unit` 只在本 kind 下被消费（写了才召真单位，空/缺键 = 原幻影路径）——
                    // 与 PayloadParamKeys 同批登记，缺一侧就会被 CheckWhitelist 拒红/死键。
                    return ToSet(new[]
                    {
                        "count", "duration", "scale", "radius", SkillEntityParamKeys.Formation,
                        SkillEntityParamKeys.Unit
                    });
                case SkillPayloadKind.TeleportTargets:
                    // M8-R3-c/D6：传送目标只认三键——目的地（四态，必需）+ 选目标半径 + 选目标上限。
                    // 不另造「目标过滤」键：选谁由 targeting 层（creature_filter/radius/include_players）决定，
                    // 与 damage 等其它效果块同一正交口径（ADR-0005），这里只描述「挪到哪」。
                    return ToSet(new[]
                    {
                        SkillDisplacementRules.DestinationModeKey, "radius", "count"
                    });
                case SkillPayloadKind.LaunchProjectile:
                    // melee-empower-qi S1：发射投射物只认 16 枚键（spec §3.1.2）。
                    // 弹道形态键（fall/gravity/homing/bounce/lifetime/spawn_height/splash_radius/spread_deg）
                    // 与「本体写键」（suppress_vanilla_ms/tempo_scale/tempo_duration）、实体面
                    // field_finisher **故意不放行**：剑气是水平定直飞，写了由本表直接拒红（不需要新 lint 码）。
                    // 伤害面键（scale/ratio/type/stagger/knockback）与 damage 同义，
                    // S2 的子伤害计划按它们合成单发 Damage 块（§3.1.4），预算也按它们折入（§6#11）。
                    // R4a：`secondary_type` / `secondary_ratio` 已随 CSV 改写真删（launch 域键面收口到 14 枚）。
                    return ToSet(new[]
                    {
                        SkillLaunchParams.DirectionKey, "speed", "distance", SkillLaunchParams.MinDistanceKey,
                        "radius", "count", "pierce", "pattern", SkillVanillaProjectileCatalog.ParamKey,
                        "scale", "ratio", "type",
                        "stagger", "knockback"
                    });
                case SkillPayloadKind.DamageRedirect:
                    // C 波 · S4 · C3：伤害重定向只认五枚键（R3 已撤 `per_target_cap`，spec §3.3-2）。
                    // 伤害面键（scale/type/stagger/knockback…）**故意不放行**：转出去的量由受击本身派生
                    // （`total × ratio`），再乘一个倍率就是第二条伤害公式（规格 §3.3-5 「禁第二份伤害公式」）。
                    // 同样不放行 `duration`：生效时长取投送层（同 C14 `ally_damage_share` 的单源先例），
                    // 放开第六枚键会直接挪「5 键」这个已定口径（见施工报告的挂账）。
                    return ToSet(new[]
                    {
                        DamageRedirectRules.RedirectModeKey, "ratio", "radius", "count",
                        DamageRedirectRules.SelfTakePctKey
                    });
                case SkillPayloadKind.FootPlatform:
                    // C 波 · S6 · C6：脚下平台只认三枚自有键（全缺省，无不写就拒的必需键）。
                    // 其余所有键一律拒红：写在空载荷上 = 静默无效，放在本表外才是诚实口径。
                    return ToSet(new[]
                    {
                        FootPlatformRules.ModeKey, FootPlatformRules.ThicknessKey, FootPlatformRules.DescendKey
                    });
                case SkillPayloadKind.AirJump:
                    // C 波 · S6 · C7：多段跳只认三枚 `air_jump_*` 键（前缀族防与投送域 `count` 同名不同域）。
                    return ToSet(new[]
                    {
                        AirJumpRules.CountKey, AirJumpRules.SpiritKey, AirJumpRules.UpSpeedKey
                    });
                default:
                    return ToSet(Array.Empty<string>());
            }
        }

        /// <summary>
        /// payload 参数键是否会被**当前效果块 kind**真的消费（软提示/编辑器候选过滤用；G1 收口片）。
        /// 与 per-kind 放行表 <see cref="AllowedPayloadKeys"/> 同一张表（硬错误白名单），
        /// 本函数只回答「这个 kind 读不读这个键」，供 lint 黄字提醒与编辑器候选过滤。
        /// </summary>
        public static bool IsPayloadKeyConsumedByKind(SkillPayloadKind kind, string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            return AllowedPayloadKeys(kind).Contains(key);
        }

        /// <summary>
        /// 会消费该 payload 键的效果块 kind **线名（wire）清单——英文名，英文逗号 + 空格分隔**（如 "damage, dot"）。
        /// 口径说明：这里**不**用顿号，因为该串是给程序消费的（lint 侧比对、日志），中文顿号只出现在面向玩家的文案里；
        /// 需要中文文案请调 <see cref="PayloadKeyConsumedKindsLabel"/>（同一张表 + 同一套标签单源）。
        /// </summary>
        public static string PayloadKeyConsumedKindsWire(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            var kinds = new List<string>();
            foreach (SkillPayloadKind k in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                if (AllowedPayloadKeys(k).Contains(key)) kinds.Add(SkillV2Enums.ToWire(k));
            }
            return string.Join(", ", kinds);
        }

        /// <summary>
        /// <see cref="PayloadKeyConsumedKindsWire"/> 的中文渲染（拒红/提示文案用）：逐个 wire 名经
        /// <see cref="SkillForgeFieldLabels.PayloadKind"/> 中文化（与编辑器字段标签共用一套映射，禁第二套），多个用顿号连接。
        /// 只换写法、不改「谁消费谁」——那张表仍是 <see cref="AllowedPayloadKeys"/>。
        /// </summary>
        public static string PayloadKeyConsumedKindsLabel(string key)
        {
            string wire = PayloadKeyConsumedKindsWire(key);
            if (wire.Length == 0) return "";
            // 分隔符必须是上面 string.Join(", ", ...) 的口径；中文文案自己用顿号重连
            string[] parts = wire.Split(new[] { ", " }, StringSplitOptions.None);
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (sb.Length > 0) sb.Append("、");
                sb.Append(SkillForgeFieldLabels.PayloadKind(parts[i]));
            }
            return sb.ToString();
        }

        public static bool TryParseEffects(string raw, out SkillParamMap map, out string error)
        {
            map = SkillParamMap.Empty;
            if (!SkillParamSyntax.TryParseParamMap(raw, out map, out error)) return false;
            if (map.IsEmpty)
            {
                error = "effects 不能为空（被动必须至少写入一个真实生效槽位）";
                return false;
            }
            if (!CheckWhitelist(map, s_effectKeys, EffectKeys, "参数", "effects", out error)) return false;

            // 键数上限（单源 = <see cref="MaxPassiveEffects"/>）：第 4 个属性一律在解析层拒收。
            // 为什么放在值域之前：键数超限与「某个值越帽」是两件事，先报键数能让玩家直接看到要删几行。
            if (map.Count > MaxPassiveEffects)
            {
                error = "effects 最多写 " + MaxPassiveEffects.ToString(CultureInfo.InvariantCulture)
                        + " 个属性（实际 " + map.Count.ToString(CultureInfo.InvariantCulture)
                        + " 个）：内置被动的最大键数就是 " + MaxPassiveEffects.ToString(CultureInfo.InvariantCulture)
                        + "，请删到上限内（想加的属性可以拆成别的被动）";
                return false;
            }

            foreach (string key in map.Keys)
            {
                float v;
                if (!map.TryGetFloat(key, out v))
                {
                    error = "effects 槽位 '" + key + "' 的取值 '" + map.GetRaw(key) + "' 不是数字";
                    return false;
                }
                if (v == 0f)
                {
                    error = "effects 槽位 '" + key + "' 写成 0 等于没有效果，请删除或改成实际数值";
                    return false;
                }
                // 单键声明值帽（单源 = <see cref="PassiveSlotKeys.DeclaredCap"/>：百分比类 100 / 定值类 内置最大值 × 10，再×键数系数 f(n)，
                // 按槽登记、wire 别名继承）。帽对称（|value| ≤ 帽）⇒ stamina_cost_pct 这类负值键自动是「向下限 −帽」。
                // n 取**本次 effects 的行数**（map.Count）：属性行越多，每键上限越低（1 键 1.0 / 2 键 0.6 / 3 键 0.5）。
                float cap;
                if (PassiveSlotKeys.TryGetDeclaredCap(key, map.Count, out cap) && Math.Abs(v) > cap)
                {
                    error = "effects 槽位 '" + key + "' 的取值 " + SkillParamSyntax.Fmt(v)
                            + " 超过上限 " + SkillParamSyntax.Fmt(-cap) + "~" + SkillParamSyntax.Fmt(cap)
                            + "（" + PassiveSlotKeys.DeclaredCapRuleText(key) + "：本被动写 "
                            + map.Count.ToString(CultureInfo.InvariantCulture)
                            + " 行，行数越多每键上限越低；负值同样受限）";
                    return false;
                }
            }
            return true;
        }

        public static bool TryParseCondition(PassiveTrigger trigger, string raw, out SkillParamMap map, out string error)
        {
            map = SkillParamMap.Empty;
            if (!SkillParamSyntax.TryParseParamMap(raw, out map, out error)) return false;

            string ctx = "trigger=" + SkillV2Enums.ToWire(trigger);
            if (!CheckWhitelist(map, s_conditionKeys, ConditionKeys, "参数", "condition", out error)) return false;

            if (trigger == PassiveTrigger.None)
            {
                if (!map.IsEmpty)
                {
                    error = "trigger=none（仅常驻）不接受 condition（实际 '" + map.Describe() + "'）";
                    return false;
                }
                return true;
            }

            if (!CheckRange(map, "hp_pct", 0f, 100f, false, true, ctx, out error)) return false;
            if (!CheckRange(map, ChanceKey, 0f, 100f, false, true, ctx, out error)) return false;
            if (!CheckPositive(map, "stack", ctx, out error)) return false;
            if (!CheckPositive(map, "duration", ctx, out error)) return false;
            if (!CheckPositive(map, "radius", ctx, out error)) return false;
            if (!CheckPositive(map, "distance", ctx, out error)) return false;
            // 15b：icd（秒）值域 [0, 1 小时] 双闭（0 = 缺省 = 旧行为无冷却），只对离散事件触发器生效——
            // 状态型条件（hp_below/out_of_combat/ally_aura/true_body_active）是定频脉冲语义，没有
            // 「单次事件触发」概念，写 icd 静默不消费，一律硬拒（写了没人调口径）。
            if (!CheckRange(map, IcdKey, 0f, MaxConditionIcdSeconds, true, true, ctx, out error)) return false;
            if (map.Has(IcdKey) && !PassiveEventGateRules.SupportsIcd(trigger))
            {
                error = "condition 参数 '" + IcdKey + "' 只对离散事件触发器生效（合法 trigger："
                        + PassiveEventGateRules.IcdEligibleTriggerWireList + "），当前 trigger="
                        + SkillV2Enums.ToWire(trigger) + " 不接受";
                return false;
            }
            if (map.Has("tag") && !SkillParamSyntax.IsIdentifier(map.GetRaw("tag")))
            {
                error = "condition 参数 'tag' 必须是小写标识符（实际 '" + map.GetRaw("tag") + "'）";
                return false;
            }

            // M8-11/C33：include_self 是 0/1 开关（缺省 1 = 含自身 = 旧行为）。
            // 不共用 IsFlagParamKey（那张表只服务 delivery_params），避免把被动域键塞进投送域口径。
            if (map.Has(AuraPulseRules.IncludeSelfKey) && !IsFlagValue(map.GetRaw(AuraPulseRules.IncludeSelfKey)))
            {
                error = "condition 参数 '" + AuraPulseRules.IncludeSelfKey + "' 只认 0/1（实际 '"
                        + map.GetRaw(AuraPulseRules.IncludeSelfKey) + "'；缺省 1 = 含自身）";
                return false;
            }

            if (trigger == PassiveTrigger.HpBelow)
            {
                string hp = map.GetRaw("hp_pct");
                if (hp == null)
                {
                    error = "trigger=hp_below 必须在 condition 里给出 hp_pct（0~100，不含 0）";
                    return false;
                }
            }
            return true;
        }

        // ---------------- 通用小工具 ----------------

        private static HashSet<string> ToSet(IReadOnlyList<string> names)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++) set.Add(names[i]);
            return set;
        }

        /// <summary>
        /// 白名单硬拒（单一真源）。<paramref name="ownerHint"/> 非空时把「该键到底属于谁」写进错误文案，
        /// 让被拒的人知道下一步改哪儿（不给 hint 时文案保持原样，其余四种白名单零变化）。
        /// </summary>
        private static bool CheckWhitelist(SkillParamMap map, HashSet<string> allowed, IReadOnlyList<string> names, string what, string ctx, out string error, Func<string, string> ownerHint = null)
        {
            error = null;
            foreach (string key in map.Keys)
            {
                if (allowed.Contains(key)) continue;
                string legal = names != null ? Join(names) : Join(allowed);
                string owner = ownerHint != null ? ownerHint(key) : null;
                error = string.IsNullOrEmpty(owner)
                        ? ctx + " 不接受" + what + " '" + key + "'（合法键：" + legal + "）"
                        : ctx + " 不接受" + what + " '" + key + "'（该键只被以下效果块消费：" + owner + "；本效果块不消费它；合法键：" + legal + "）";
                return false;
            }
            return true;
        }

        private static string Join(IEnumerable<string> names)
        {
            var sb = new StringBuilder();
            foreach (string n in names)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(n);
            }
            return sb.ToString();
        }

        private static bool RequireKey(SkillParamMap map, string key, string ctx, out string error)
        {
            error = null;
            if (map.Has(key)) return true;
            error = ctx + " 缺少必需参数 '" + key + "'";
            return false;
        }

        private static bool RequireSymbol(SkillParamMap map, string key, string ctx, out string error)
        {
            error = null;
            string raw = map.GetRaw(key);
            if (raw == null)
            {
                error = ctx + " 缺少必需参数 '" + key + "'";
                return false;
            }
            if (!SkillParamSyntax.IsIdentifier(raw))
            {
                error = ctx + " 参数 '" + key + "' 必须是小写标识符（实际 '" + raw + "'）";
                return false;
            }
            return true;
        }

        private static bool CheckPositive(SkillParamMap map, string key, string ctx, out string error)
        {
            return CheckRange(map, key, 0f, float.MaxValue, false, true, ctx, out error);
        }

        private static bool CheckInteger(SkillParamMap map, string key, int min, string ctx, out string error)
        {
            error = null;
            if (!map.Has(key)) return true;
            float v;
            if (!map.TryGetFloat(key, out v))
            {
                error = ctx + " 参数 '" + key + "' 必须是整数（实际 '" + map.GetRaw(key) + "'）";
                return false;
            }
            if (v != Math.Floor(v))
            {
                error = ctx + " 参数 '" + key + "' 必须是整数（实际 '" + SkillParamSyntax.Fmt(v) + "'）";
                return false;
            }
            if (v < min)
            {
                error = ctx + " 参数 '" + key + "' 必须 >= " + min.ToString(CultureInfo.InvariantCulture) + "（实际 " + SkillParamSyntax.Fmt(v) + "）";
                return false;
            }
            return true;
        }

        private static bool CheckRange(SkillParamMap map, string key, float min, float max, bool minInclusive, bool maxInclusive, string ctx, out string error)
        {
            error = null;
            if (!map.Has(key)) return true;
            float v;
            if (!map.TryGetFloat(key, out v))
            {
                error = ctx + " 参数 '" + key + "' 必须是数字（实际 '" + map.GetRaw(key) + "'）";
                return false;
            }
            bool minOk = minInclusive ? v >= min : v > min;
            bool maxOk = maxInclusive ? v <= max : v < max;
            if (!minOk || !maxOk)
            {
                error = ctx + " 参数 '" + key + "' 超出范围（实际 " + SkillParamSyntax.Fmt(v) + "，要求"
                        + (minInclusive ? "[" : "(") + SkillParamSyntax.Fmt(min) + ", " + SkillParamSyntax.Fmt(max)
                        + (maxInclusive ? "]" : ")");
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 显式冲突校验：`payloads` 声明了 `ally_damage_share` 时，`special_handler` 必须留空（避免两个处理器重复接管）。
    /// 依据 spec §2「Payload 保留分摊意图声明，实际减伤与分摊逻辑统一收口至共享处理器」。
    /// <para>模块组装化批 B5b：`special_handler=ally_damage_share` 已硬退役，所以「只写钩子不写载荷」那条
    /// 矛盾消失；本函数只剩载荷侧与留存钩子的互斥校验。</para>
    /// </summary>
    public static class SkillV2ConflictRules
    {
        /// <summary>返回 null 表示无冲突，否则返回错误说明。</summary>
        public static string CheckAllyDamageShareConflict(
            IList<SkillPayloadSpec> payloads,
            SkillParamMap targetParams,
            SkillParamMap deliveryParams,
            SkillSpecialHandler specialHandler)
        {
            SkillPayloadSpec share = null;
            if (payloads != null)
            {
                for (int i = 0; i < payloads.Count; i++)
                {
                    if (payloads[i] != null && payloads[i].Kind == SkillPayloadKind.AllyDamageShare)
                    {
                        share = payloads[i];
                        break;
                    }
                }
            }

            // 模块组装化批 B5b：`special_handler=ally_damage_share` 已硬退役（枚举成员摘除）⇒
            // 「只写钩子不写载荷」那条矛盾不复存在；载荷侧仍需与任何**留存**钩子互斥：
            // 分摊逻辑唯一收口在 AllyDamageShareRuntime（载荷侧驱动），别让其它钩子再接管同一张卡。
            if (share == null) return null;

            if (specialHandler != SkillSpecialHandler.None)
            {
                return "payloads 声明了 ally_damage_share，但 special_handler 填了 "
                       + SkillV2Enums.ToWire(specialHandler)
                       + "（分摊逻辑只由 ally_damage_share 载荷驱动，special_handler 必须留空，否则两个处理器重复接管）";
            }

            float minRatio, maxRatio;
            if (TryCollectRange(share.Params, targetParams, deliveryParams, "ratio", out minRatio, out maxRatio)
                && Math.Abs(maxRatio - minRatio) > 0.0001f)
            {
                return "ally_damage_share 的 'ratio' 在多处写了不一致的值（"
                       + SkillParamSyntax.Fmt(minRatio) + " vs " + SkillParamSyntax.Fmt(maxRatio) + "）";
            }

            float minRadius, maxRadius;
            if (TryCollectRange(share.Params, targetParams, deliveryParams, "radius", out minRadius, out maxRadius)
                && Math.Abs(maxRadius - minRadius) > 0.0001f)
            {
                return "ally_damage_share 的 'radius' 在多处写了不一致的值（"
                       + SkillParamSyntax.Fmt(minRadius) + " vs " + SkillParamSyntax.Fmt(maxRadius) + "）";
            }

            return null;
        }

        private static bool TryCollectRange(SkillParamMap a, SkillParamMap b, SkillParamMap c, string key, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            bool any = false;
            any |= Take(a, key, ref min, ref max);
            any |= Take(b, key, ref min, ref max);
            any |= Take(c, key, ref min, ref max);
            if (!any)
            {
                min = 0f;
                max = 0f;
            }
            return any;
        }

        private static bool Take(SkillParamMap map, string key, ref float min, ref float max)
        {
            if (map == null) return false;
            float v;
            if (!map.TryGetFloat(key, out v)) return false;
            if (v < min) min = v;
            if (v > max) max = v;
            return true;
        }
    }

    // ============================================================================================
    // 四个符号键（stat / resource / type / flag）的闭集词表
    // 03 只校验「长得像小写标识符」，没做语义封口；这里把词表补齐，未知符号一律返回 false，
    // 由调用方（SkillPrimitivePlan.TryCompile）转成带上下文的错误说明，不做静默兜底。
    // ============================================================================================

    /// <summary>词表共用小工具：把线序列名列表拼成 `a, b, c` 形式的报错文案。</summary>
    internal static class SkillVocabularyFormat
    {
        internal static string Join(IReadOnlyList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(names[i]);
            }
            return sb.ToString();
        }
    }

    /// <summary>`cleanse:type=` 的作用域：自定义异常 / 原版异常 / 两者都清。</summary>
    public enum SkillCleanseScope
    {
        /// <summary>自定义 SE 与原版异常全部清除（缺省语义）。</summary>
        All = 0,
        /// <summary>只清本 Mod 自定义的 SE（如 `SE_DdSlow`）。</summary>
        Custom = 1,
        /// <summary>只清原版异常（毒/燃烧/冰/焦油）。</summary>
        Vanilla = 2,
        // ---- 片 4c-2（Q16 / C11）：按**效果性质**分档，替换旧的 custom/vanilla 二分去表达「清控制 / 清伤害」。
        // 追加在末尾 + 显式序数：旧三维的线上整数（0/1/2）与解析语义逐字节不变（换包边界：旧端收到 3/4 会用
        // Enum.IsDefined 判越界后丢弃，不会误清）。分类表单源 = SkillCleanseTaxonomy。
        /// <summary>只清控制（减速/攻速减速/眩晕/嘲讽/定身/霜冻/焦油）+ 破防踉跄。</summary>
        Control = 3,
        /// <summary>只清持续伤害（中毒/燃烧/魂技 DOT）。</summary>
        Dot = 4
    }

    /// <summary>`cleanse:type=` 的符号词表：`all` / `custom` / `vanilla` / `control` / `dot`
    ///（后两个是片 4c-2 追加的效果性质分档，前三词一字不动）。</summary>
    public static class SkillCleanseVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[] { "all", "custom", "vanilla", "control", "dot" };

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        public static bool TryParse(string raw, out SkillCleanseScope scope)
        {
            scope = SkillCleanseScope.All;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "all": scope = SkillCleanseScope.All; return true;
                case "custom": scope = SkillCleanseScope.Custom; return true;
                case "vanilla": scope = SkillCleanseScope.Vanilla; return true;
                case "control": scope = SkillCleanseScope.Control; return true;
                case "dot": scope = SkillCleanseScope.Dot; return true;
                default: return false;
            }
        }

        public static string ToWire(SkillCleanseScope scope)
        {
            switch (scope)
            {
                case SkillCleanseScope.All: return "all";
                case SkillCleanseScope.Custom: return "custom";
                case SkillCleanseScope.Vanilla: return "vanilla";
                case SkillCleanseScope.Control: return "control";
                case SkillCleanseScope.Dot: return "dot";
                default: throw new ArgumentOutOfRangeException("scope");
            }
        }
    }

    /// <summary>敌方减益维度：对应 `DdEnemyDebuffs` 的现有能力 + 新增的眩晕与嘲讽。</summary>
    public enum SkillDebuffKind
    {
        /// <summary>移速降低（现有 `ApplySlow`，同时自动带同值攻速降）。</summary>
        Slow,
        /// <summary>仅攻速降低（现有 `ApplyAttackSlow`）。</summary>
        AttackSlow,
        /// <summary>易伤（现有 `ApplyVulnerability`）。</summary>
        Vulnerable,
        /// <summary>眩晕（现有仅靠 `Character.Stagger`，需新增 SE 承载）。</summary>
        Stun,
        /// <summary>真嘲讽（需要新增 `MonsterAI` 侧目标注入）。</summary>
        Taunt,
        /// <summary>持续伤害（与 `dot` payload 共用衰减规则）。</summary>
        Dot,
        /// <summary>
        /// 破甲（机制补齐波 M2 / P0-4）：有甲世界（`Game.m_worldLevel &gt; 0`）削原版 `ac` 入参，
        /// 无甲世界（默认世界）转为易伤、只作用于物理四类。口径单源 <see cref="ArmorBreakRules"/>。
        /// </summary>
        ArmorBreak,
        /// <summary>
        /// 束缚/定身（机制补齐波批 3 · P1-4）：移速归零但可攻击/转身。
        /// value=100 ⇒ 清零组件 <see cref="DdEnemyRoot"/>（owner 端每帧零 m_moveDir + StopMoving）；
        /// value&lt;100 ⇒ 退化为 <see cref="ApplySlow"/> 同通道（等价 -value% 移速，lint 黄提示）。
        /// 吃控制递减（<see cref="SkillControlDrRules.IsControlKind"/> 闭集）；带 RPC + ZDO（唯一高危项）。
        /// </summary>
        Root
    }

    /// <summary>`apply_debuff:stat=` 的符号词表：`slow` / `attack_slow` / `vuln` / `stun` / `taunt` / `dot` / `armor_break` / `root`。</summary>
    public static class SkillDebuffVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[] { "slow", "attack_slow", "vuln", "stun", "taunt", "dot", "armor_break", "root" };

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        public static bool TryParse(string raw, out SkillDebuffKind kind)
        {
            kind = SkillDebuffKind.Slow;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "slow": kind = SkillDebuffKind.Slow; return true;
                case "attack_slow": kind = SkillDebuffKind.AttackSlow; return true;
                case "vuln": kind = SkillDebuffKind.Vulnerable; return true;
                case "stun": kind = SkillDebuffKind.Stun; return true;
                case "taunt": kind = SkillDebuffKind.Taunt; return true;
                case "dot": kind = SkillDebuffKind.Dot; return true;
                case "armor_break": kind = SkillDebuffKind.ArmorBreak; return true;
                case "root": kind = SkillDebuffKind.Root; return true;
                default: return false;
            }
        }

        public static string ToWire(SkillDebuffKind kind)
        {
            switch (kind)
            {
                case SkillDebuffKind.Slow: return "slow";
                case SkillDebuffKind.AttackSlow: return "attack_slow";
                case SkillDebuffKind.Vulnerable: return "vuln";
                case SkillDebuffKind.Stun: return "stun";
                case SkillDebuffKind.Taunt: return "taunt";
                case SkillDebuffKind.Dot: return "dot";
                case SkillDebuffKind.ArmorBreak: return "armor_break";
                case SkillDebuffKind.Root: return "root";
                default: throw new ArgumentOutOfRangeException("kind");
            }
        }
    }

    /// <summary>`heal_resource:resource=` 的三种资源。</summary>
    public enum SkillResourceKind
    {
        Hp,
        Spirit,
        Stamina
    }

    /// <summary>`heal_resource:resource=` 的符号词表：`hp` / `spirit` / `stamina`。</summary>
    public static class SkillResourceVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[] { "hp", "spirit", "stamina" };

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        public static bool TryParse(string raw, out SkillResourceKind resource)
        {
            resource = SkillResourceKind.Hp;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "hp": resource = SkillResourceKind.Hp; return true;
                case "spirit": resource = SkillResourceKind.Spirit; return true;
                case "stamina": resource = SkillResourceKind.Stamina; return true;
                default: return false;
            }
        }

        public static string ToWire(SkillResourceKind resource)
        {
            switch (resource)
            {
                case SkillResourceKind.Hp: return "hp";
                case SkillResourceKind.Spirit: return "spirit";
                case SkillResourceKind.Stamina: return "stamina";
                default: throw new ArgumentOutOfRangeException("resource");
            }
        }
    }

    /// <summary>主伤害类型：与 Valheim `HitData.DamageType` 维度对齐 + 本 Mod 的 `spirit`。</summary>
    public enum SkillDamageType
    {
        Slash,
        Blunt,
        Pierce,
        Chop,
        Pickaxe,
        Spirit,
        Fire,
        Frost,
        Lightning,
        Poison
    }

    /// <summary>`damage:type=` / `dot:type=` 的符号词表（10 项）。</summary>
    public static class SkillDamageTypeVocabulary
    {
        /// <summary>线名（wire）单一真源：10 个有属性类型，顺序与 <see cref="SkillDamageType"/> 枚举成员一一对应。</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "slash", "blunt", "pierce", "chop", "pickaxe", "spirit", "fire", "frost", "lightning", "poison"
        };

        // 由 Names 反查表（大小写不敏感，与伤害组成的大小写口径对齐）：TryParse 单源，防 Names/TryParse/ToWire 三处漂移。
        private static readonly Dictionary<string, SkillDamageType> s_byWire = BuildWireMap();

        private static Dictionary<string, SkillDamageType> BuildWireMap()
        {
            var map = new Dictionary<string, SkillDamageType>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Names.Count; i++)
            {
                map[Names[i]] = (SkillDamageType)i;
            }
            return map;
        }

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        /// <summary>
        /// 解析伤害类型线名。大小写不敏感（与 <see cref="SkillDamageComposition.IsKnownType"/> 同口径）：
        /// `Fire`/`FIRE` 都归一成小写 wire `fire`。词表外返回 false。
        /// </summary>
        public static bool TryParse(string raw, out SkillDamageType type)
        {
            type = SkillDamageType.Slash;
            if (string.IsNullOrEmpty(raw)) return false;
            SkillDamageType found;
            if (s_byWire.TryGetValue(raw.Trim(), out found))
            {
                type = found;
                return true;
            }
            return false;
        }

        /// <summary>枚举 → 线名（单源：直接取 <see cref="Names"/> 下标，与枚举顺序一一对应）。</summary>
        public static string ToWire(SkillDamageType type)
        {
            int i = (int)type;
            if (i < 0 || i >= Names.Count) throw new ArgumentOutOfRangeException("type");
            return Names[i];
        }
    }

    /// <summary>
    /// `apply_buff:stat=` 的符号词表：直接复用被动 `effects` 的槽位名，统一映射到 <see cref="StatusStat"/>。
    /// 对全部 `StatusStat` 全覆盖（条数与枚举长度由测试 `BuffVocabulary_CoversEveryStatusStat` 互锁，此处不写硬数字以免漂移）。
    /// </summary>
    public static class SkillBuffVocabulary
    {
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "damage_pct", "crit_chance_pct", "crit_damage_pct", "attack_speed_pct", "move_speed_pct",
            "armor_pct", "armor_flat", "phys_res_pct", "elem_res_pct", "res_all_pct", "block_value",
            "lifesteal_pct", "spirit_max", "cooldown_pct", "next_attack_pct", "hp_max_pct",
            "build_cost_scale_pct", "parry", "counter_attack", "shield_hp",
            "hp_max_flat", "spirit_regen", "hp_regen", "fire_res_pct", "frost_res_pct",
            "lightning_res_pct", "poison_res_pct", "stamina_max", "stamina_regen", "stamina_cost_pct",
            "carry_weight", "swim_speed_pct", "stagger_pct", "knockback_pct", "affinity",
            "block_reduce_pct", "fall_dmg_reduce_pct", "death_ward",
            "hp_regen_pct", "spirit_regen_pct",
            "spirit_cost_pct", "damage_taken_pct", "reflect_pct", "knockback_immune",
            // m8-flatmitigation：固定减伤点数（定值，受击管道步骤 1 消费；点数池甲类/盾写入的同一个 stat）。
            // 列入词表是「枚举全覆盖」不变式的要求（每个 StatusStat 都能被 apply_buff 写出来），
            // 本波零 CSV 使用；将来若要给增益/技能发固定减伤，直接用这个线名。
            "damage_taken_flat",
            // 批 3 · S2 · P1-10：伤害转护盾（**禁复用 `lifesteal_pct`**：那是「回血」，语义不同）。
            // 消费点 = `CombatPatches` 的命中结算（吸血行旁，同口同源）：本次伤害 × pct/100 变盾，
            // 同源 `Refresh` 取大、盾量吃 archetype 帽（`CurrentCaps`）。值域由运行时按
            // `CombatPipeline.MaxLifeShieldPct` 封顶，词表只负责「能写出来 + 双向解析」。
            "life_shield_pct",
            // 批 3 · S3 · P1-3：弩射击间隔豁免（**禁复用 `attack_speed_pct`**：它不作用于弩的 s_crossbowNext 门）。
            // 消费点 = SkillSystem 弩门的 CombatPipeline.ComputeAttackInterval；次数核销维 ShotFired。
            "attack_interval_pct",
            // C 波 · S1 · C10：盾反眩晕秒数。列入词表是「枚举全覆盖」不变式的要求
            // （`BuffVocabulary_CoversEveryStatusStat`：每个 StatusStat 都必须能被 apply_buff 写出来）。
            // 正常来源是 `reactive_window` 的 delivery_params.block_stun（SkillReactiveRules.BlockStunKey），
            // 走 apply_buff 写它等价于「手工授一个弹反窗口的眩晕秒数」（次数仍需 attack_charges 声明）。
            SkillReactiveRules.BlockStunKey,
            // C 波 · S3 · C8（闪身步）：一次性受击免伤层。同样受「枚举全覆盖」不变式要求必须能被 apply_buff 写出来。
            // 正常来源是技能授一层（`attack_charges` 给层数）；**没写 attack_charges 就一层都没有**
            //（本 stat 不在 IsLegacyChargeStat 旧三闭集里 —— lint 黄 `hit_immune_without_charges` 负责说清）。
            BlinkOnHitRules.HitImmuneWireName,
            // 小机制片 A（W15 负重如山）：矿石类物品的负重减免百分比（50 = 矿重按一半计）。
            // 消费点 = `OreWeightRuntime` 的 `Inventory.GetTotalWeight` postfix（唯一算术与白名单单源是
            // `OreWeightRules`）。**禁复用 `carry_weight`**：那是「上限 +N」的定值通道，改上限 ≠ 改物品重量。
            "ore_weight_pct",
            // P0-3（2026-12-08）：伤害元素转换（**禁复用 `damage_pct`**：那是放大总伤，净增 > 0；转换是净增 0）。
            // 两项必须**成对**写：`stat=damage_convert_pct,value=35,stat2=damage_convert_type,value2=2`。
            // 消费点 = CombatPatches 本地玩家攻击前缀，取值 = `StatusLedger.TryResolveElementConversion`
            //（按来源组配对 + 取最强，禁 GetStat 求和）；零新 RPC/ZDO——账本在施法者本机，联机经既有 buff 同步。
            "damage_convert_pct",
            // 目标元素编码（1 火 / 2 冰 / 3 雷 / 4 毒，0 = 不转），单源 `ElementConvertRules`。
            "damage_convert_type",
            // 缺口清账波 3（2026-12-08）：每秒定值体力直补（点/秒，**不是乘率**）。
            // 消费点 = `PassiveRuntime.TickStaminaRegen`（照 TickHpRegen 模板，主 tick 挂载），与 `stamina_regen` 并存不冲突。
            "stamina_regen_flat",
            // 缺口清账波 3（2026-12-08）：攻击体力消耗降低（百分比，负值 = 降低；只承诺「接下来 N 次攻击」，出伤维核销）。
            // **禁复用 `stamina_cost_pct`**：那条是所有体力支出的折扣，本项只作用于攻击且走次数通道。
            "attack_stamina_cost_pct"
        };

        public static string WireList { get { return SkillVocabularyFormat.Join(Names); } }

        public static bool TryParse(string raw, out StatusStat stat)
        {
            stat = StatusStat.DamagePct;
            if (string.IsNullOrEmpty(raw)) return false;
            switch (raw.Trim())
            {
                case "damage_pct": stat = StatusStat.DamagePct; return true;
                case "crit_chance_pct": stat = StatusStat.CritChancePct; return true;
                case "crit_damage_pct": stat = StatusStat.CritDamagePct; return true;
                case "attack_speed_pct": stat = StatusStat.AttackSpeedPct; return true;
                case "move_speed_pct": stat = StatusStat.MoveSpeedPct; return true;
                case "armor_pct": stat = StatusStat.ArmorPct; return true;
                case "armor_flat": stat = StatusStat.ArmorFlat; return true;
                case "phys_res_pct": stat = StatusStat.PhysResPct; return true;
                case "elem_res_pct": stat = StatusStat.ElemResPct; return true;
                case "res_all_pct": stat = StatusStat.ResAllPct; return true;
                case "block_value": stat = StatusStat.BlockValueFlat; return true;
                case "lifesteal_pct": stat = StatusStat.LifestealPct; return true;
                case "spirit_max": stat = StatusStat.SpiritMaxFlat; return true;
                case "cooldown_pct": stat = StatusStat.CooldownPct; return true;
                case "next_attack_pct": stat = StatusStat.NextAttackPct; return true;
                case "hp_max_pct": stat = StatusStat.MaxHpPct; return true;
                case "build_cost_scale_pct": stat = StatusStat.BuildCostScalePct; return true;
                case "parry": stat = StatusStat.Parry; return true;
                case "counter_attack": stat = StatusStat.CounterAttack; return true;
                case "shield_hp": stat = StatusStat.ShieldHP; return true;
                case "hp_max_flat": stat = StatusStat.MaxHpFlat; return true;
                case "spirit_regen": stat = StatusStat.SpiritRegen; return true;
                case "hp_regen": stat = StatusStat.HpRegen; return true;
                case "fire_res_pct": stat = StatusStat.FireResPct; return true;
                case "frost_res_pct": stat = StatusStat.FrostResPct; return true;
                case "lightning_res_pct": stat = StatusStat.LightningResPct; return true;
                case "poison_res_pct": stat = StatusStat.PoisonResPct; return true;
                case "stamina_max": stat = StatusStat.StaminaMax; return true;
                case "stamina_regen": stat = StatusStat.StaminaRegen; return true;
                case "stamina_cost_pct": stat = StatusStat.StaminaCostPct; return true;
                case "carry_weight": stat = StatusStat.CarryWeight; return true;
                case "swim_speed_pct": stat = StatusStat.SwimSpeedPct; return true;
                case "stagger_pct": stat = StatusStat.StaggerPct; return true;
                case "knockback_pct": stat = StatusStat.KnockbackPct; return true;
                case "affinity": stat = StatusStat.AffinityGainPct; return true;
                case "block_reduce_pct": stat = StatusStat.BlockReducePct; return true;
                case "fall_dmg_reduce_pct": stat = StatusStat.FallDmgReducePct; return true;
                case "death_ward": stat = StatusStat.DeathWard; return true;
                case "hp_regen_pct": stat = StatusStat.HpRegenPct; return true;
                case "spirit_regen_pct": stat = StatusStat.SpiritRegenPct; return true;
                case "spirit_cost_pct": stat = StatusStat.SpiritCostPct; return true;
                case "damage_taken_pct": stat = StatusStat.DamageTakenPct; return true;
                case "reflect_pct": stat = StatusStat.ReflectPct; return true;
                case "knockback_immune": stat = StatusStat.KnockbackImmune; return true;
                case "damage_taken_flat": stat = StatusStat.DamageTakenFlat; return true;
                case "life_shield_pct": stat = StatusStat.LifeShieldPct; return true;
                case "attack_interval_pct": stat = StatusStat.AttackIntervalPct; return true;
                case SkillReactiveRules.BlockStunKey: stat = StatusStat.BlockStun; return true;
                case BlinkOnHitRules.HitImmuneWireName: stat = StatusStat.HitImmune; return true;
                case "ore_weight_pct": stat = StatusStat.OreWeightPct; return true;
                case "damage_convert_pct": stat = StatusStat.DamageConvertPct; return true;
                case "damage_convert_type": stat = StatusStat.DamageConvertType; return true;
                case "stamina_regen_flat": stat = StatusStat.StaminaRegenFlat; return true;
                case "attack_stamina_cost_pct": stat = StatusStat.AttackStaminaCostPct; return true;
                default: return false;
            }
        }

        /// <summary>
        /// `apply_buff` 的主属性 `stat` 与副属性 `stat2` 是否同一个槽位（判据单源：两者都解析成同一 StatusStat）。
        /// 计划编译期同规则（SkillPrimitivePlan.TryBuildPayload 报「stat 与 stat2 是同一个属性」）；
        /// 这里供面板写口（TryWritePayloadParam 拒写）、下拉过滤（ForgePanelLayerNav.AllowedApplyBuffStat2Wires）
        /// 与 lint 兜底（SkillDefV3Lint 复用 param_value_symbol）共读，禁各写一份比较。
        /// </summary>
        public static bool AreSameStat(string stat, string stat2)
        {
            if (string.IsNullOrEmpty(stat) || string.IsNullOrEmpty(stat2)) return false;
            StatusStat a;
            StatusStat b;
            if (!TryParse(stat, out a) || !TryParse(stat2, out b)) return false;
            return a == b;
        }

        public static string ToWire(StatusStat stat)
        {
            switch (stat)
            {
                case StatusStat.DamagePct: return "damage_pct";
                case StatusStat.CritChancePct: return "crit_chance_pct";
                case StatusStat.CritDamagePct: return "crit_damage_pct";
                case StatusStat.AttackSpeedPct: return "attack_speed_pct";
                case StatusStat.MoveSpeedPct: return "move_speed_pct";
                case StatusStat.ArmorPct: return "armor_pct";
                case StatusStat.ArmorFlat: return "armor_flat";
                case StatusStat.PhysResPct: return "phys_res_pct";
                case StatusStat.ElemResPct: return "elem_res_pct";
                case StatusStat.ResAllPct: return "res_all_pct";
                case StatusStat.BlockValueFlat: return "block_value";
                case StatusStat.LifestealPct: return "lifesteal_pct";
                case StatusStat.SpiritMaxFlat: return "spirit_max";
                case StatusStat.CooldownPct: return "cooldown_pct";
                case StatusStat.NextAttackPct: return "next_attack_pct";
                case StatusStat.MaxHpPct: return "hp_max_pct";
                case StatusStat.BuildCostScalePct: return "build_cost_scale_pct";
                case StatusStat.Parry: return "parry";
                case StatusStat.CounterAttack: return "counter_attack";
                case StatusStat.ShieldHP: return "shield_hp";
                case StatusStat.MaxHpFlat: return "hp_max_flat";
                case StatusStat.SpiritRegen: return "spirit_regen";
                case StatusStat.HpRegen: return "hp_regen";
                case StatusStat.FireResPct: return "fire_res_pct";
                case StatusStat.FrostResPct: return "frost_res_pct";
                case StatusStat.LightningResPct: return "lightning_res_pct";
                case StatusStat.PoisonResPct: return "poison_res_pct";
                case StatusStat.StaminaMax: return "stamina_max";
                case StatusStat.StaminaRegen: return "stamina_regen";
                case StatusStat.StaminaCostPct: return "stamina_cost_pct";
                case StatusStat.CarryWeight: return "carry_weight";
                case StatusStat.SwimSpeedPct: return "swim_speed_pct";
                case StatusStat.StaggerPct: return "stagger_pct";
                case StatusStat.KnockbackPct: return "knockback_pct";
                case StatusStat.AffinityGainPct: return "affinity";
                case StatusStat.BlockReducePct: return "block_reduce_pct";
                case StatusStat.FallDmgReducePct: return "fall_dmg_reduce_pct";
                case StatusStat.DeathWard: return "death_ward";
                case StatusStat.HpRegenPct: return "hp_regen_pct";
                case StatusStat.SpiritRegenPct: return "spirit_regen_pct";
                case StatusStat.SpiritCostPct: return "spirit_cost_pct";
                case StatusStat.DamageTakenPct: return "damage_taken_pct";
                case StatusStat.ReflectPct: return "reflect_pct";
                case StatusStat.KnockbackImmune: return "knockback_immune";
                case StatusStat.DamageTakenFlat: return "damage_taken_flat";
                case StatusStat.LifeShieldPct: return "life_shield_pct";
                case StatusStat.AttackIntervalPct: return "attack_interval_pct";
                case StatusStat.BlockStun: return SkillReactiveRules.BlockStunKey;
                case StatusStat.HitImmune: return BlinkOnHitRules.HitImmuneWireName;
                case StatusStat.OreWeightPct: return "ore_weight_pct";
                case StatusStat.DamageConvertPct: return "damage_convert_pct";
                case StatusStat.DamageConvertType: return "damage_convert_type";
                case StatusStat.StaminaRegenFlat: return "stamina_regen_flat";
                case StatusStat.AttackStaminaCostPct: return "attack_stamina_cost_pct";
                default: throw new ArgumentOutOfRangeException("stat");
            }
        }
    }
}
