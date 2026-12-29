using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // M5-04 切片 S1：Boss 机制垄断真源表（纯 Core 零 Unity）。
    //
    // 权威 = m5-04-recon.md §G2（推荐架构）+ m5-proposal-tables.md §P4 裁剪表
    //        + 工单 issue 04 监工拍板 9 条。
    //
    // 口径：
    // - Boss 靠「机制垄断」区别于普通兽，面板 = 兽包（§H，数值唯一真源在 TrueBodyRules，本表零数值改动）。
    // - 每 Boss ≥1 维普通兽没有的机制；机制类型枚举 BossMechanicKind：
    //   Volley（战场级多落点齐射/弹幕）/ Obstacle（限时实体障碍）/ Summon（幻影召唤）/
    //   Zone（领域）/ Flight（拍翼续航）/ Shake（屏震，演出压迫）。
    // - 红线：禁加 CSV 行（504 硬锁）、禁加 SkillSpecialHandler 枚举值（会同时打爆 schema 白名单与四表指纹）、
    //   怪物动作中文名不进 CSV anim_spec / docs §三（只留本 Core 表，拍板 10）。
    // - 本表是「真源」：S2 实体障碍 / S3 幻影召唤+齐射+屏震 / S4 映射接入 全部消费这里的 Kind/参数；
    //   每个机制的 Key 即 MechanicKey，S4 时以可空字段挂到 TrueBodyInputBinding 上做映射接入。
    // - 障碍 TTL / 召唤上限数值对齐 BoneWallRules 6~8s / 拍板 3 的 3~5 口径，但 Boss 障碍独立真源可单独调参。
    // - M5-12 的 4 条兽缺口机制（B04 角挑 / B15 分裂 / B20 投虱 / B27 树根）已按 P8 甲（B8 兽真身重做）整表删除：
    //   原版没有的全部废掉，兽段绑定表改 Gap()；本表只服务 S01~S08 Boss 机制垄断。

    /// <summary>Boss 机制类型枚举（垄断维）：普通兽没有的机制。</summary>
    public enum BossMechanicKind
    {
        /// <summary>战场级多落点齐射/弹幕（雷电齐射 / 冰晶弹幕 / 火焰光束 / 冰吐息）。</summary>
        Volley,

        /// <summary>限时实体障碍（根须地刺 / 冰锥 / 陨石新星 / 陨石雨 / 冰柱），不碰高度图。</summary>
        Obstacle,

        /// <summary>幻影召唤（召根 / 召软泥 / 召虫；S07 召灰烬并入陨石雨演出，不单列）。</summary>
        Summon,

        /// <summary>领域（毒域 / 酸域）。</summary>
        Zone,

        /// <summary>飞行（S04 拍翼续航，复用滑翔钳 0，非真反重力）。</summary>
        Flight,

        /// <summary>屏震（演出压迫，GameCamera.AddShake 收口）。</summary>
        Shake,

        /// <summary>
        /// 陨石天降（m8-s07-meteor 片 4：S07 真身槽 3）：打开大地图中键选落点 → 升空变陨石俯冲落地。
        /// **尾追加**（禁插中间：序数虽无存档依赖，但测试与探针都按 ToString 回显）。
        /// 与 <see cref="Obstacle"/> 的「陨石雨」不是同一件事：Obstacle 是 Boss 自动刷的天降陨石，
        /// 本类型是玩家自己按槽位施放的传送技（含落点校验 + 演出控制器）。
        /// </summary>
        MeteorDescent,

        /// <summary>
        /// 原版 Aoe 载体直放（m14 S05 亚格鲁斯槽 1「火焰新星」）：实例化原版 `aoe_nova`，
        /// 落点内每秒跳伤 / ttl 自毁 / 演出全部归原版 `Aoe` 与 `fx_goblinking_*`。
        /// **尾追加**（同 <see cref="MeteorDescent"/> 口径：禁插中间，测试与探针按 ToString 回显）。
        /// 与 <see cref="Zone"/> 的区别：Zone 是 mod 程序化的领域跳伤（`DdBossZone` 自算伤害），
        /// 本类型是**原版载体**（伤害经 `Aoe.Setup` 注入、生命周期原版自管）——两者不是同一套实现，
        /// 禁把本类型并进 Zone 分支（会把原版载体与程序化领域搅成两套口径）。
        /// </summary>
        Nova,

        /// <summary>
        /// 自身瞬移位移（m14-s06-queen：S06 真身槽 3「闪烁」）。
        /// **尾追加**。与原版蜂后 <c>TeleportAbility</c> 对齐的**语义位**：原版是锚点式（找 tag 物件随机选一个），
        /// 我们世界没有锚点 ⇒ 尘裁决「复用现有自身位移」：实现在 08 单的
        /// <c>delivery=dash_move</c> + <c>destination_mode</c> 四态上，本类型不引入任何新的位移数学，
        /// 只标记「这个机制键走位移链」以区别于齐射/召唤/障碍。
        /// </summary>
        Teleport,

        /// <summary>
        /// 自身周围限定范围伤害（m14-s06-queen：S06 真身槽 4「穿刺地面」，原版 <c>SeekerQueen_PierceAOE</c>）。
        /// **尾追加**。与 <see cref="Volley"/> 的区别是本类型**不看瞄准点**：范围以施法者自身为轴
        /// （原版 Area 攻击 angle=146.62 / ray=4.5 的近身横扫），并直放原版地面穿刺演出。
        /// </summary>
        PierceArea
    }

    /// <summary>
    /// 实体障碍的视觉类型（S2 实体障碍泛化）：冰柱 / 根须 / 灰岩三套程序化视觉，
    /// 全部由 <see cref="BossObstacleRuntime"/> 用 ProcAssets 程序化生成，零 AssetBundle、零 CSV。
    /// </summary>
    public enum BossObstacleVisual
    {
        /// <summary>冰柱/冰锥（S04 冰霜龙母；S08 自 m16 起因真身槽重排不再有冰柱障碍，此处仍列 S04）：锐利冰蓝晶体。</summary>
        Ice,

        /// <summary>根须（S02 古树长老）：盘曲褐色木质根柱。</summary>
        Root,

        /// <summary>灰岩/陨石（S05 亚格鲁斯陨石新星 / S07 青焰龙王陨石雨）：粗糙灰色岩柱。</summary>
        Rock
    }

    /// <summary>
    /// 单条实体障碍的几何规格（S2 消费）：视觉类型 + 数量 + 单根尺寸 + 散布半径。
    /// TTL 不在这里（由 <see cref="BossMechanicSpec.ObstacleTtlSeconds"/> 提供，运行时经
    /// <see cref="BossMechanicRules.ClampObstacleTtl"/> 严钳 6~8s）。零 Unity，可单测。
    /// </summary>
    public readonly struct BossObstacleLayout
    {
        public BossObstacleLayout(BossObstacleVisual visual, int count, float sizeMeters, float spreadRadiusMeters)
        {
            Visual = visual;
            Count = count;
            SizeMeters = sizeMeters;
            SpreadRadiusMeters = spreadRadiusMeters;
        }

        /// <summary>视觉类型（冰柱 / 根须 / 灰岩）。</summary>
        public BossObstacleVisual Visual { get; }

        /// <summary>同批障碍数量（钳 1~8）。</summary>
        public int Count { get; }

        /// <summary>单根障碍尺寸（米，钳 0.5~3.0）。</summary>
        public float SizeMeters { get; }

        /// <summary>围绕中心落点的散布半径（米，钳 1~6）。</summary>
        public float SpreadRadiusMeters { get; }
    }

    /// <summary>
    /// 天降陨石多波驱动参数档（P0 片 2）：波数 / 每波颗数 / 散布半径 / 波间隔 / 下落时长 / 落地残留开关 / 借用伤害计划 id。
    /// 通用可选结构：Enabled=false 时该 Obstacle 键走旧 SpawnFor 实体路径（S02 根须 / S04 冰柱 / B27 树根零变化）。
    /// 屏震沿用 <see cref="BossMechanicSpec.ShakeStrength"/>（S05/S07 = <see cref="BossMechanicRules.ShakeHeavy"/>，单一真源不另存）。
    /// 数值为 recon 近似（原版 Yagluth 陨石 / Fader 陨石雨精确波数与伤害待端内取证后校准）。
    /// </summary>
    public readonly struct BossMeteorProfile
    {
        public BossMeteorProfile(bool enabled, int waves, int perWaveCount, float spreadRadiusMeters, float waveIntervalSeconds, float fallSeconds, bool spawnResidual, string borrowSkillId)
        {
            Enabled = enabled;
            Waves = waves;
            PerWaveCount = perWaveCount;
            SpreadRadiusMeters = spreadRadiusMeters;
            WaveIntervalSeconds = waveIntervalSeconds;
            FallSeconds = fallSeconds;
            SpawnResidual = spawnResidual;
            BorrowSkillId = borrowSkillId ?? "";
        }

        /// <summary>是否启用天降陨石驱动（false = 旧 SpawnFor 实体障碍路径）。</summary>
        public bool Enabled { get; }

        /// <summary>波数（1 = 单波齐射「新星」；>1 = 多波持续「雨」）。</summary>
        public int Waves { get; }

        /// <summary>每波颗数。</summary>
        public int PerWaveCount { get; }

        /// <summary>落点散布半径（米，复用 ClampObstacleSpread 1~6 口径）。</summary>
        public float SpreadRadiusMeters { get; }

        /// <summary>波间隔（秒；单波无意义但恒取默认值）。</summary>
        public float WaveIntervalSeconds { get; }

        /// <summary>单颗陨石下落时长（秒）。</summary>
        public float FallSeconds { get; }

        /// <summary>落地是否残留岩柱（默认关：原版 Yagluth/Fader 都不留岩柱实体）。</summary>
        public bool SpawnResidual { get; }

        /// <summary>借用 CSV 伤害计划 id（落地瞬时按 overrideAimPoint 结算；运行时 TryGetPlan 解析）。</summary>
        public string BorrowSkillId { get; }

        /// <summary>未配置回落的禁用档（旧 SpawnFor 实体路径）。</summary>
        public static readonly BossMeteorProfile Disabled = new BossMeteorProfile(false, 0, 0, 0f, 0f, 0f, false, "");
    }

    /// <summary>
    /// Volley 空中扇形散射弹幕参数档（P0 片 3）：张角 / 瞄准距离 / 原版投射物造型名。发数沿用 spec.VolleyCount（BuildMechanics 单一真源）。
    /// 通用可选结构：Enabled=false 时保持原 Volley 演出（S01 落雷键门 / 其余环状落点）零变化。
    /// 弹道与结算复用 DdPrimitiveProjectile 既有投射物消费路径（借用 CSV 投射行，零新弹道体系）。
    /// </summary>
    public readonly struct BossVolleyFanProfile
    {
        public BossVolleyFanProfile(bool enabled, float spreadDegrees, float aimDistanceMeters, string projectilePrefab)
        {
            Enabled = enabled;
            SpreadDegrees = spreadDegrees;
            AimDistanceMeters = aimDistanceMeters;
            ProjectilePrefab = projectilePrefab ?? "";
        }

        /// <summary>是否启用空中扇形散射（false = 原 Volley 演出）。</summary>
        public bool Enabled { get; }

        /// <summary>扇形总张角（度，以瞄准方向为中线左右对半分）。</summary>
        public float SpreadDegrees { get; }

        /// <summary>各发瞄准点距离（米，施法者胸口起算）。</summary>
        public float AimDistanceMeters { get; }

        /// <summary>
        /// 机制档指定的原版投射物造型名（已按「可写入形式 + 白名单」归一；"" = 不指定 = 程序化造型）。
        /// m10 龙母演出对齐波：S04 冰晶弹幕 = `dragon_ice_projectile`，S02 根刺 / 其余键留空（造型链零变化）。
        /// </summary>
        public string ProjectilePrefab { get; }

        /// <summary>未配置回落的禁用档（原 Volley 演出）。</summary>
        public static readonly BossVolleyFanProfile Disabled = new BossVolleyFanProfile(false, 0f, 0f, "");
    }

    /// <summary>
    /// 实体障碍「站入范围受伤害 + 减速」tick 参数档（P0 片 1b）：伤害系数 / 减速% / tick 间隔 / 作用半径。
    /// 通用可选结构：Enabled=false 时实体为纯障碍（冰柱/灰岩旧行为零变化）；S02 根须启用。
    /// 数值为 recon 近似（原版 Elder 根须缠绕定身/伤害精确数值待端内取证后校准）。
    /// </summary>
    public readonly struct BossObstacleTickProfile
    {
        public BossObstacleTickProfile(bool enabled, float damageCoeff, float slowPct, float tickIntervalSeconds, float radiusMeters)
        {
            Enabled = enabled;
            DamageCoeff = damageCoeff;
            SlowPct = slowPct;
            TickIntervalSeconds = tickIntervalSeconds;
            RadiusMeters = radiusMeters;
        }

        /// <summary>是否启用站入伤害/减速 tick（false = 纯实体障碍）。</summary>
        public bool Enabled { get; }

        /// <summary>每次 tick 伤害系数（×技能公式，克制）。</summary>
        public float DamageCoeff { get; }

        /// <summary>每次 tick 施加的减速%（0 = 无减速）。</summary>
        public float SlowPct { get; }

        /// <summary>tick 间隔（秒）。</summary>
        public float TickIntervalSeconds { get; }

        /// <summary>作用半径（米，围绕障碍根）。</summary>
        public float RadiusMeters { get; }

        /// <summary>未配置回落的禁用档（纯实体障碍，零伤害零减速）。</summary>
        public static readonly BossObstacleTickProfile Disabled = new BossObstacleTickProfile(false, 0f, 0f, 0f, 0f);
    }

    /// <summary>单条 Boss 机制规格：Key（MechanicKey）+ 类型 + 各类型专属参数。</summary>
    public readonly struct BossMechanicSpec
    {
        public BossMechanicSpec(string key, BossMechanicKind kind, int volleyCount, float obstacleTtlSeconds, int summonCap, float shakeStrength)
        {
            Key = key ?? "";
            Kind = kind;
            VolleyCount = volleyCount;
            ObstacleTtlSeconds = obstacleTtlSeconds;
            SummonCap = summonCap;
            ShakeStrength = shakeStrength;
        }

        /// <summary>机制唯一键（= MechanicKey，S4 映射接入时挂到 TrueBodyInputBinding）。</summary>
        public string Key { get; }

        /// <summary>机制类型。</summary>
        public BossMechanicKind Kind { get; }

        /// <summary>Volley 落点数（多落点齐射发数；冰吐息=1 表示单锥纯伤害）。非 Volley 恒 0。</summary>
        public int VolleyCount { get; }

        /// <summary>Obstacle 实体障碍 TTL（秒，钳 6~8）。非 Obstacle 恒 0。</summary>
        public float ObstacleTtlSeconds { get; }

        /// <summary>Summon 同屏召唤上限（钳 3~5）。非 Summon 恒 0。</summary>
        public int SummonCap { get; }

        /// <summary>屏震强度（0=无屏震；0.5 轻 / 1.0 重，压迫演出用）。</summary>
        public float ShakeStrength { get; }
    }

    public static class BossMechanicRules
    {
        // ---------- Boss 机制运行时数值唯一真源（M5-13：宿主散写 const 收编至此，行为保持） ----------
        // 这些数值是 BossMechanicRuntime（幻影召唤 / Zone 领域 / 屏震）运行时行为的唯一真源；
        // 宿主不再散写，改值仅此一处。单测锁值防漂移。
        public const float SummonTickInterval = 1.0f;    // 幻影伤害 tick 间隔（秒）
        public const float SummonRadius = 3.5f;          // 幻影伤害半径（米）
        public const float SummonDamageCoeff = 0.35f;    // 幻影伤害系数（×技能公式，克制）
        public const float SummonVisualScale = 1.0f;     // 幻影剪影缩放
        public const float MechanicCdSeconds = 6f;       // Boss 机制槽 runtime CD 基准值（秒）——同时是 T4-a 缩放下限
        /// <summary>
        /// 5 个 Summon 机制键（S02_summon/S03_summon/S03_mixsummon/S06_summon/S08_summon）的 runtime CD
        /// （K-B14，2026-12-19 尘拍板「召唤键统一 60s」）：登记进每键覆盖表 <c>s_mechanicCdOverrides</c>，
        /// 覆盖表先于缩放返回 ⇒ 60s 独立于 <see cref="MaxScaledMechanicCdSeconds"/>（30），不参与时长缩放。
        /// 与「每次召满＋TTL 30s」对冲（施放频率 1/10）；记账点与 HUD 冷却环分母同一入口自动一致。
        /// </summary>
        public const float SummonMechanicCdSeconds = 60f;
        // T4-a（需求 truebody-v1 §E1）：机制槽防连刷 CD = clamp(本次真身时长 × 0.10, 6, 30)。
        // 25s 档 ×0.10 = 2.5 被下限抬到 6 ⇒ **与改前逐位一致（零回归）**；300s 档 → 30。
        // 特殊机制（毒云 28 / S08 横扫 3 / 陨石 300 / 5 个召唤键 60（K-B14））走覆盖表与 kind 分支先返回，不参与缩放（E1-b）。
        public const float MechanicCdScaleRatio = 0.10f;
        public const float MaxScaledMechanicCdSeconds = 30f;
        public const float ZoneTickInterval = 0.5f;      // Zone 领域伤害 tick 间隔（秒）
        public const float ZoneRadius = 4f;              // Zone 领域伤害半径（米）
        public const float ZoneDamageCoeff = 0.30f;      // Zone 领域伤害系数（×技能公式，克制）
        public const float ZoneDurationSeconds = 6f;     // Zone 领域持续时间（秒）
        public const float ShakeRadius = 30f;            // 屏震有感半径（米，收窄自原版 50 防误震）

        // ---------- 参数定档（m5-04-recon.md §H3/§H4 拍板 3 + 拍板 8） ----------
        public const int MinSummonCap = 3;              // 召唤同屏下限（拍板 3：3~5）
        public const int MaxSummonCap = 5;              // 召唤同屏上限
        public const int DefaultSummonCap = 3;          // 未配置回落
        public const float MinObstacleTtlSeconds = 6f;  // 障碍寿命下限（对齐 BoneWallRules）
        public const float MaxObstacleTtlSeconds = 8f;  // 障碍寿命上限
        public const float DefaultObstacleTtlSeconds = 7f; // 障碍默认寿命

        // 屏震强度定档（拍板 8：演出压迫克制，仅落点/陨石类机制带屏震）
        public const float ShakeNone = 0f;
        public const float ShakeLight = 0.5f;   // 雷电齐射
        public const float ShakeHeavy = 1f;     // 陨石新星 / 陨石雨

        // ---------- 实体障碍几何定档（S2 泛化 BoneWall 范式） ----------
        public const int MinObstacleCount = 1;          // 同批障碍数量下限
        public const int MaxObstacleCount = 8;          // 同批障碍数量上限（防满屏刷屏）
        public const int DefaultObstacleCount = 3;      // 未配置回落
        public const float MinObstacleSize = 0.5f;      // 单根尺寸下限（米）
        public const float MaxObstacleSize = 3.0f;      // 单根尺寸上限（米）
        public const float DefaultObstacleSize = 1.5f;  // 未配置回落
        public const float MinObstacleSpread = 1f;      // 散布半径下限（米）
        public const float MaxObstacleSpread = 6f;      // 散布半径上限（米）
        public const float DefaultObstacleSpread = 3f;  // 未配置回落

        /// <summary>未知/非法 MechanicKey 的回落布局（灰岩 × 3，中性几何）。</summary>
        public static readonly BossObstacleLayout DefaultObstacleLayout =
            new BossObstacleLayout(BossObstacleVisual.Rock, DefaultObstacleCount, DefaultObstacleSize, DefaultObstacleSpread);

        // ---------- 机制表（8 Boss = S01..S08，§P4 裁剪表） ----------

        private static readonly Dictionary<string, BossMechanicSpec[]> s_mechanics = BuildMechanics();

        private static readonly Dictionary<string, BossObstacleLayout> s_obstacleLayouts = BuildObstacleLayouts();

        private static readonly Dictionary<string, BossObstacleTickProfile> s_obstacleTickProfiles = BuildObstacleTickProfiles();

        private static readonly Dictionary<string, BossMeteorProfile> s_meteorProfiles = BuildMeteorProfiles();

        private static readonly Dictionary<string, BossVolleyFanProfile> s_volleyFanProfiles = BuildVolleyFanProfiles();

        /// <summary>已登记机制的 Boss 武魂 id 集合（S01..S08，共 8 个）。</summary>
        public static IReadOnlyCollection<string> BossSouls => s_mechanics.Keys;

        /// <summary>取某武魂的机制规格列表：Boss（S01..S08）；其余（普通兽 / 器 / 未知 / 空 id）返回空列表。</summary>
        public static IReadOnlyList<BossMechanicSpec> MechanicFor(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return Array.Empty<BossMechanicSpec>();
            BossMechanicSpec[] specs;
            return s_mechanics.TryGetValue(soulId, out specs) ? specs : Array.Empty<BossMechanicSpec>();
        }

        /// <summary>该武魂是否拥有 Boss 机制垄断（Boss true，普通兽/器武魂 false）。</summary>
        public static bool HasMonopoly(string soulId)
        {
            if (string.IsNullOrEmpty(soulId)) return false;
            BossMechanicSpec[] specs;
            return s_mechanics.TryGetValue(soulId, out specs) && specs.Length > 0;
        }

        /// <summary>某 Boss 是否拥有指定类型的机制（供运行时按 Kind 分派）。</summary>
        public static bool HasMechanic(string soulId, BossMechanicKind kind)
        {
            foreach (BossMechanicSpec spec in MechanicFor(soulId))
            {
                if (spec.Kind == kind) return true;
            }
            return false;
        }

        /// <summary>
        /// 按 MechanicKey 精确取规格（m8-s07-meteor 片 4 新增）：`BossMechanicRuntime.DispatchByKey` 与
        /// 真身槽 CD 口径共用同一份查找，避免「分派认这个键、CD 认那个键」两处各写一份。
        /// 未知键 / 空 id 返回 false。
        /// </summary>
        public static bool TryGetSpec(string soulId, string mechanicKey, out BossMechanicSpec spec)
        {
            spec = default(BossMechanicSpec);
            if (string.IsNullOrEmpty(mechanicKey)) return false;
            foreach (BossMechanicSpec candidate in MechanicFor(soulId))
            {
                if (!string.Equals(candidate.Key, mechanicKey, StringComparison.Ordinal)) continue;
                spec = candidate;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 真身槽运行时 CD 的记账时机（片 4 建，m14-s06-queen 微补片 G4 扩到 <see cref="BossMechanicKind.Teleport"/>）：
        /// 「**按下去不一定算发动**」的两类机制必须分派成功后才记 CD，否则被拒的一发会白吃 CD：
        /// <list type="bullet">
        /// <item><see cref="BossMechanicKind.MeteorDescent"/>：**两步操作**（无落点先武装选点，再按一次才真施放），
        ///   若在分派前记 CD，玩家第一次按 3 进入选点后就被 6 秒 CD 锁死，根本走不到第二步；</item>
        /// <item><see cref="BossMechanicKind.Teleport"/>（尘裁决）：闪烁是**位移技**，落点会因太近/未探索/被挡/
        ///   骑乘/施法者死亡而被拒——这些拒绝玩家往往立刻想换个方向再按一次；先记 CD 就变成「按了一下什么
        ///   也没发生，还得等 6 秒」。拒绝不是发动 ⇒ 不记账（真身怪物技本就不扣魂力，所以「退费」的实际
        ///   落点就是「不记 CD」）。</item>
        /// </list>
        /// 其余机制保持旧行为（先记 CD 再分派，防重入）。
        /// </summary>
        public static bool CommitsCooldownBeforeDispatch(BossMechanicKind kind)
        {
            return kind != BossMechanicKind.MeteorDescent && kind != BossMechanicKind.Teleport;
        }

        /// <summary>
        /// 真身槽机制位的**防连刷 CD 缩放**单源（需求 truebody-v1 §E1，尘 2026-12-07 拍板）：
        /// <c>clamp(本次真身时长 × 0.10, 6, 30)</c>。
        /// <para>· 25s → 6（×0.10 = 2.5 被下限抬到 6，**与 T4 之前完全一致，零回归**）；60s → 6；120s → 12；300s → 30。</para>
        /// <para>· <b>为什么取「本次时长」而不是 canon 默认</b>：E5 拍板「真身时长 = 本次生效值快照」，
        /// 房主把 cfg 改成 120s 时机制节奏必须跟着变；因此本函数**只收参数、绝不读 cfg / 不读静态字段**。</para>
        /// <para>· <b>特殊机制不参与缩放</b>（E1-b）：毒云 28s（<see cref="VanillaAoeCloudRules.MechanicCdSeconds"/>）、
        /// S08 横扫 3s（<see cref="FrozenKingSkillRules.SweepMechanicCdSeconds"/>）与陨石天降 300s 都在
        /// <see cref="ResolveMechanicCdSecondsForKey"/> 的覆盖表 / <see cref="ResolveMechanicCdSeconds"/> 的
        /// 陨石分支里**先于本函数**返回，永远拿不到缩放值。</para>
        /// <para>· 非有限入参（NaN / ±∞）一律回落下限 6s：NaN 一旦流进 <c>Time.time + cd</c> 会让「冷却中」
        /// 判定恒假/恒真，宁可按最短 CD 算（对玩家最无害）。</para>
        /// </summary>
        public static float ResolveScaledMechanicCdSeconds(float trueBodyDurationSeconds)
        {
            if (float.IsNaN(trueBodyDurationSeconds) || float.IsInfinity(trueBodyDurationSeconds))
                return MechanicCdSeconds;
            return Math.Clamp(trueBodyDurationSeconds * MechanicCdScaleRatio, MechanicCdSeconds, MaxScaledMechanicCdSeconds);
        }

        /// <summary>
        /// 真身槽机制位的**运行时 CD 长度**单源（片 6，尘 2026-12-03 拍板 300s；T4-a 加时长缩放）：
        /// <list type="bullet">
        /// <item><see cref="BossMechanicKind.MeteorDescent"/> → <see cref="MeteorDescentRules.MeteorDescentCdSeconds"/>
        ///   （300s，**不参与缩放**，E1-b。它是位移 + 范围伤害的终极大招，通用 6s 会把它变成位移刷子）；</item>
        /// <item>其余机制 → <see cref="ResolveScaledMechanicCdSeconds"/>（默认 6s 档，随本次真身时长缩放）。</item>
        /// </list>
        /// 记账点（<c>TrueBodyInput.CastMonsterMechanic</c>）与 HUD 冷却环分母（<c>DouluoHud</c>）
        /// 都必须走这一处：两处各写一份就会出现「账本记 300 秒、环按 6 秒画」的错位（环前 294 秒都满格）。
        /// </summary>
        public static float ResolveMechanicCdSeconds(BossMechanicKind kind, float trueBodyDurationSeconds)
        {
            return kind == BossMechanicKind.MeteorDescent
                ? MeteorDescentRules.MeteorDescentCdSeconds
                : ResolveScaledMechanicCdSeconds(trueBodyDurationSeconds);
        }

        /// <summary>
        /// 按 MechanicKey 取运行时 CD（记账点 + HUD 冷却环共用）：
        /// <list type="bullet">
        /// <item>**按键覆盖表**优先（m14：S03 毒云 = 28s，见 <see cref="VanillaAoeCloudRules.MechanicCdSeconds"/>；
        ///   m16：S08 双横扫 = 3s；K-B14：5 个召唤键 = <see cref="SummonMechanicCdSeconds"/> 60s）——
        ///   **特殊机制不参与缩放**（E1-b），直接返回表值；</item>
        /// <item>已知键按 <see cref="ResolveMechanicCdSeconds"/> 分流（陨石天降 300s 不缩放 / 其余随时长缩放）；</item>
        /// <item>未知键/空 id 回落 <see cref="ResolveScaledMechanicCdSeconds"/>（与错账前的旧行为同口径，
        ///   永远不会返回 0 骗出「已经好了」）。</item>
        /// </list>
        /// <paramref name="trueBodyDurationSeconds"/> = **本次真身时长快照**（E5，由 <c>TrueBodyInput</c> 提供）；
        /// 本函数不读 cfg、也不读任何静态默认值，避免「每拍现读 cfg」在 cfg 热改后把账本与环拆开。
        /// </summary>
        public static float ResolveMechanicCdSecondsForKey(string soulId, string mechanicKey, float trueBodyDurationSeconds)
        {
            float overridden;
            if (!string.IsNullOrEmpty(mechanicKey) && s_mechanicCdOverrides.TryGetValue(mechanicKey, out overridden))
            {
                return overridden;
            }
            BossMechanicSpec spec;
            return TryGetSpec(soulId, mechanicKey, out spec)
                ? ResolveMechanicCdSeconds(spec.Kind, trueBodyDurationSeconds)
                : ResolveScaledMechanicCdSeconds(trueBodyDurationSeconds);
        }

        // 每键 CD 覆盖表（m14）：只登记「与原版节奏绑定、不能被 kind 通用 6s 抹平」的机制键。
        // 为什么值写在各自的 Rules 文件里而不在本表：机制键的节奏参数属于该载体（毒云 28s = 原版 aiInterval 30 同量级 +
        // CSV 行 cd 列），本表只做**登记**（单源取值，不做第二处字面量）。
        private static readonly Dictionary<string, float> s_mechanicCdOverrides = BuildMechanicCdOverrides();

        private static Dictionary<string, float> BuildMechanicCdOverrides()
        {
            var l = new Dictionary<string, float>(StringComparer.Ordinal);
            // m14 S03：原版 bonemass_aoe 载体直放——15s 场地云，通用 6s CD 会变铺地刷子。
            l[VanillaAoeCloudRules.MechanicKey] = VanillaAoeCloudRules.MechanicCdSeconds;
            // m16 S08：右键「双横扫」是**机制位近身重击**（PierceArea 档表达 2 跳），通用 6s 会把
            // 右键节奏砍半 ⇒ 登记为 3.0s（= TrueBodyInputRules.ActionCdHeavySeconds 同值，单源在 FrozenKingSkillRules）。
            l[FrozenKingSkillRules.SweepMechanicKey] = FrozenKingSkillRules.SweepMechanicCdSeconds;
            // K-B14（2026-12-19 尘拍板）：5 个 Summon 机制键统一 60s——每次召满上限＋TTL 30s 的强度对冲
            // （施放频率旧 6s→1/10），值单源 SummonMechanicCdSeconds；覆盖表先于缩放 ⇒ 独立于上限 30。
            l[SummonMechanicKeyElderRoots] = SummonMechanicCdSeconds;          // S02_summon 召根
            l["S03_summon"] = SummonMechanicCdSeconds;                         // S03 召软泥
            l["S03_mixsummon"] = SummonMechanicCdSeconds;                      // S03 骷髅混合召
            l["S06_summon"] = SummonMechanicCdSeconds;                         // S06 召虫
            l[SummonMechanicKeyFrozenKingTendrils] = SummonMechanicCdSeconds;  // S08_summon 召触手
            return l;
        }

        /// <summary>取某 MechanicKey 的实体障碍几何布局；未知/非法键回落 <see cref="DefaultObstacleLayout"/>，并强制钳制。</summary>
        public static BossObstacleLayout ObstacleLayoutFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return DefaultObstacleLayout;
            BossObstacleLayout layout;
            if (!s_obstacleLayouts.TryGetValue(mechanicKey, out layout)) return DefaultObstacleLayout;
            return new BossObstacleLayout(
                layout.Visual,
                ClampObstacleCount(layout.Count),
                ClampObstacleSize(layout.SizeMeters),
                ClampObstacleSpread(layout.SpreadRadiusMeters));
        }

        /// <summary>同批障碍数量钳到 1~8；非法/未配置回落默认 3（零 Unity，可单测）。</summary>
        public static int ClampObstacleCount(int requested)
        {
            if (requested <= 0) return DefaultObstacleCount;
            return Math.Clamp(requested, MinObstacleCount, MaxObstacleCount);
        }

        /// <summary>单根障碍尺寸钳到 0.5~3.0 米；非法/未配置回落默认 1.5 米（零 Unity，可单测）。</summary>
        public static float ClampObstacleSize(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultObstacleSize;
            return Math.Clamp(requested, MinObstacleSize, MaxObstacleSize);
        }

        /// <summary>散布半径钳到 1~6 米；非法/未配置回落默认 3 米（零 Unity，可单测）。</summary>
        public static float ClampObstacleSpread(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultObstacleSpread;
            return Math.Clamp(requested, MinObstacleSpread, MaxObstacleSpread);
        }

        /// <summary>
        /// 围绕中心落点把 <paramref name="count"/> 根障碍均匀散布在一个圆环上，返回各障碍相对中心
        /// 的**水平**偏移（Y 恒 0，宿主自行贴地）。count=1 时返回单个 (0,0,0)；数量/半径均先钳制。
        /// <paramref name="phaseDegrees"/>（P0 片 2）：环起点相位（度），天降陨石多波落点错开用；默认 0 = 旧行为零变化。
        /// 结果数量恒等于 <see cref="ClampObstacleCount"/> 后的数量，绝不产出 NaN。
        /// </summary>
        public static IReadOnlyList<DdVec3> ComputeObstacleOffsets(int count, float spreadRadiusMeters, float phaseDegrees = 0f)
        {
            int n = ClampObstacleCount(count);
            if (n <= 1) return new[] { DdVec3.Zero };

            float radius = ClampObstacleSpread(spreadRadiusMeters);
            float phaseRad = phaseDegrees * (MathF.PI / 180f);
            DdVec3[] offsets = new DdVec3[n];
            for (int i = 0; i < n; i++)
            {
                float angle = phaseRad + (2f * MathF.PI * i) / n;
                offsets[i] = new DdVec3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
            }
            return offsets;
        }

        /// <summary>召唤同屏上限钳到 3~5；非法/未配置回落默认 3（零 Unity，可单测）。</summary>
        public static int ClampSummonCap(int requested)
        {
            if (requested <= 0) return DefaultSummonCap;
            return Math.Clamp(requested, MinSummonCap, MaxSummonCap);
        }

        /// <summary>障碍 TTL 严钳到 6~8 秒；非法/未配置回落默认 7 秒（零 Unity，可单测）。</summary>
        public static float ClampObstacleTtl(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultObstacleTtlSeconds;
            return Math.Clamp(requested, MinObstacleTtlSeconds, MaxObstacleTtlSeconds);
        }

        // ---------- 召唤幻影寿命定档（拍板 3：召唤 TTL 对齐障碍 6~8s 口径，上限由 SummonCap 钳 3~5） ----------
        // ⚠ K-B14（2026-12-19）后本组 6~8 常量/ClampSummonTtl **只服务幻影路径与工坊回落**（SkillEntityParams
        // EffectiveLifetime/EffectiveLifetimeWorkshop ＋ BossMechanicRuntime 幻影 Init/Clamp ＋ SkillForgeDescription 展示）；
        // Boss 真单位（bind=true）改走下方 MaxBossRealSummonTtlSeconds/DefaultBossRealSummonTtlSeconds/ClampBossRealSummonTtl（6~30）。
        public const float MinSummonTtlSeconds = 6f;     // 召唤幻影寿命下限（同时是 Boss 真单位域/工坊域下限）
        public const float MaxSummonTtlSeconds = 8f;     // 召唤幻影寿命上限
        public const float DefaultSummonTtlSeconds = 7f; // 召唤幻影默认寿命（同时是工坊回落默认）

        /// <summary>召唤幻影 TTL 严钳到 6~8 秒；非法/未配置回落默认 7 秒（零 Unity，可单测）。Boss 真单位不走本钳（见 ClampBossRealSummonTtl）。</summary>
        public static float ClampSummonTtl(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultSummonTtlSeconds;
            return Math.Clamp(requested, MinSummonTtlSeconds, MaxSummonTtlSeconds);
        }

        /// <summary>
        /// **工坊** summon 真单位存续上限（待办 #20 拆闸，2026-12-09）：工坊写门 6~30 秒，Boss 侧仍是 6~8。
        /// <para>为什么分域：Boss 召唤的 6~8 秒是拍板后的压迫节奏，工坊是玩家自定义技——一张尺会把工坊的设计空间锁死。
        /// 分域信号用现有的 <c>bindTrueBodyWindow</c>（Boss = true / 工坊 = false），不新引入标识字段。</para>
        /// </summary>
        public const float MaxSummonTtlWorkshopSeconds = 30f;

        /// <summary>
        /// 工坊召唤 TTL 严钳到 6~30 秒；非法/未配置回落默认 7 秒（零 Unity，可单测）。
        /// 下限共用 <see cref="MinSummonTtlSeconds"/>（6 秒），上限单源 <see cref="MaxSummonTtlWorkshopSeconds"/>。
        /// </summary>
        public static float ClampSummonTtlWorkshop(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultSummonTtlSeconds;
            return Math.Clamp(requested, MinSummonTtlSeconds, MaxSummonTtlWorkshopSeconds);
        }

        // ---------- Boss 真单位召唤 TTL 域（K-B14，2026-12-19 尘拍板：Boss 召唤 TTL 7s→30s；T-B12 分域落点） ----------
        // 为什么另开新域而不改旧 MaxSummonTtlSeconds(8)/DefaultSummonTtlSeconds(7)/ClampSummonTtl：
        //   实读发现旧常量另有 4 个工坊/幻影消费点（SkillEntityParams.cs:374/:384、BossMechanicRuntime.cs:1544、
        //   SkillForgeDescription.cs:892）——照拍板字面改旧常量会连带改工坊回落/幻影钳制（违反零波及铁律）。
        //   本域只服务 Boss 真单位（bindTrueBodyWindow=true：BossSummonUnitRuntime 三个入口＋DdBossSummonUnit.Configure
        //   bind=true 分支）；旧常量一字未动（幻影/工坊回落零波及，BossMechanicRuntimeTests 旧钳硬锁全绿避免）。
        // 产品行为与 K-B14 逐字一致：Boss 召唤存活上限 30s（真身窗口收尾早于 30s 仍提前收，bind 语义保留）；
        // 下限共用 MinSummonTtlSeconds(6)（禁第二份 6）；工坊域 6~30 不动。
        /// <summary>Boss 真单位召唤寿命上限（30 秒；K-B14，独立于旧幻影/工坊域上限 8）。</summary>
        public const float MaxBossRealSummonTtlSeconds = 30f;

        /// <summary>Boss 真单位召唤默认寿命（30 秒；K-B14；非法/未配置回落值）。</summary>
        public const float DefaultBossRealSummonTtlSeconds = 30f;

        /// <summary>
        /// Boss 真单位召唤 TTL 钳到 6~30 秒（下限共用 <see cref="MinSummonTtlSeconds"/>，上限单源
        /// <see cref="MaxBossRealSummonTtlSeconds"/>）；非法/未配置回落 <see cref="DefaultBossRealSummonTtlSeconds"/>（30）（零 Unity，可单测）。
        /// </summary>
        public static float ClampBossRealSummonTtl(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultBossRealSummonTtlSeconds;
            return Math.Clamp(requested, MinSummonTtlSeconds, MaxBossRealSummonTtlSeconds);
        }

        // ---------- 真单位召唤定档（M9 Boss 追平 P0 片 4：三处 Boss 召唤从幻影换成真 AI 单位） ----------
        // 行为口径（尘拍板）：自主参战 = 友方化（不攻击玩家与友方）+ 自主索敌（主动打玩家的敌人）+ TTL 到点自毁。
        // prefab 选型 = 原版 Boss 实际召唤物口径，取主名写入本表便于校准（真名依据 = 游戏 prefab 名清单
        // char-top-prefabs.txt:233/237（TheCharred 目录下仅 Charred_Archer_Fader / Charred_Melee_Fader 两种 _Fader
        // 变体）+ 本波简报；recon §D4 是技能→CSV 映射表，不含召唤构成）：
        //   S03 邪骨恶灵（原版 Bonemass 召 Blob/BlobElite）→ Blob；
        //   S06 蜂后（原版 SeekerQueen 召 Seeker/SeekerBrood）→ Seeker；
        //   S07 青焰龙王（原版 Fader 战刷灰烬）→ Charred_Melee_Fader / Charred_Archer_Fader
        //   （真名取自游戏 prefab 名清单 char-top-prefabs.txt，TheCharred 目录下仅这两种 _Fader 变体）。
        // 强度 = 原版 prefab 原生属性：生成后打「年份墓碑」（Year=0/Init=true 封死 MonsterYear 年份缩放链，
        // 宿主 BossSummonUnitRuntime.NeutralizeYear），不按玩家缩放、不掉环不掉骨。
        // m13：四个名字的**字面量单源**已挪到 `SkillSummonUnitCatalog`（工坊可选怪池），这里只做转发，
        // 保持 public API 逐字不变（Boss 侧调用点、既有源码锁与测试零改动）。
        public const string SummonUnitPrefabBlob = SkillSummonUnitCatalog.PrefabBlob;
        public const string SummonUnitPrefabSeeker = SkillSummonUnitCatalog.PrefabSeeker;
        public const string SummonUnitPrefabCharredMeleeFader = SkillSummonUnitCatalog.PrefabCharredMeleeFader;
        public const string SummonUnitPrefabCharredArcherFader = SkillSummonUnitCatalog.PrefabCharredArcherFader;

        /// <summary>骷髅（m14 S03 波扩池第 5 只；字面量单源在 <see cref="SkillSummonUnitCatalog.PrefabSkeleton"/>）。</summary>
        public const string SummonUnitPrefabSkeleton = SkillSummonUnitCatalog.PrefabSkeleton;

        // ---------- 混合召唤定档（m14 S03 波：原版 Bonemass 投掷召怪 = Skeleton/Blob 随机混召） ----------
        // 取证（`E:/tools/dd-backlog/boss-carrier-forensics.md` §三 bonemass_spawn）：
        //   SpawnAbility spawnPrefab=[Skeleton,Blob]、minToSpawn=maxToSpawn=4、maxSpawned=8、spawnAtTarget=1；
        //   4 只**逐只独立随机**选 Skeleton 或 Blob（SpawnAbility.cs:192）⇒ 「随机混合×4」而非固定 2+2。
        // mod 侧不直放该载体（SpawnAbility 不友方化 ⇒ 会召出敌对单位），而是逐只走真单位路径
        // （`SummonUnitRuntime.Spawn`：白名单 → 零掉落双链 → MakeTame 友方化 → TTL），即范式 B。

        /// <summary>
        /// 混合召每次施放生成的单位数 = <see cref="MixedSummonCap"/>（= 4）。
        /// <para>
        /// K-B14（2026-12-19 尘拍板「每次施放直接召满上限」）：原值 2 作废，每次施放直接召满同源上限。
        /// ① 单次施放 = 4 ≤ 5（`SkillGovernanceLimits.MaxSummonsPerSkillCast` 默认值，工坊写门口径）；
        /// ② 同源同屏上限 <see cref="MixedSummonCap"/>（4 = 原版一次的口径）；
        /// ③ 强度对冲：召唤键 runtime CD 统一 60s（<see cref="SummonMechanicCdSeconds"/>，施放频率 1/10）。
        /// 改这个值 = 改 Boss 强度，属平衡面，须尘重新拍板（单源在本行）。
        /// </para>
        /// </summary>
        public const int MixedSummonPerCast = MixedSummonCap;

        /// <summary>混合召同源同屏上限（= 原版一次 4 只；同时落在 <see cref="ClampSummonCap"/> 的 3~5 域内）。</summary>
        public const int MixedSummonCap = 4;

        /// <summary>
        /// S03 召软泥同屏上限（cap）＝每次施放数（K-B14「每次施放直接召满上限」）。
        /// 单源：机制表 `S("S03_summon", S03SummonCap)` 与 <see cref="SummonUnitPerCastFor"/> 共用本常量（禁第二份字面量）。
        /// </summary>
        public const int S03SummonCap = 3;

        /// <summary>
        /// S06 召虫同屏上限（cap）＝每次施放数（K-B14「每次施放直接召满上限」）。
        /// 单源：机制表 `S("S06_summon", S06SummonCap)` 与 <see cref="SummonUnitPerCastFor"/> 共用本常量（禁第二份字面量）。
        /// </summary>
        public const int S06SummonCap = 5;

        /// <summary>
        /// 混合召落点散布半径（米）——**与 <see cref="MeteorAshlandSpreadRadiusMeters"/> 同值但不同语义**
        /// （那是陨石雨灰烬围绕**落点**散布；这是召唤物围绕**施法瞄准点**散布，防两只重叠卡位）。
        /// 消费点 = `BossSummonUnitRuntime.SpawnMixedFor` 调 <see cref="ComputeObstacleOffsets"/>
        /// （纯几何均布，宿主不再自己写黄金角/半径字面量）；落进 <see cref="ClampObstacleSpread"/> 1~6 域内。
        /// </summary>
        public const float MixedSummonSpreadRadiusMeters = 1.2f;

        // 机制键 → 混合召 prefab 池（顺序 = 随机取样池顺序；m14 只有 S03 一条）。
        private static readonly Dictionary<string, string[]> s_mixedSummonPrefabs =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "S03_mixsummon", new[] { SummonUnitPrefabSkeleton, SummonUnitPrefabBlob } }
            };

        /// <summary>S07 陨石雨每波落地召的灰烬数量（拍板 9：并入陨石雨，不单列槽位）。</summary>
        public const int MeteorAshlandPerWave = 2;

        /// <summary>每波灰烬落点散布半径（米，消费于 BossSummonUnitRuntime.SpawnMeteorAshlands 的 ComputeObstacleOffsets；ClampObstacleSpread 1~6 域内）。</summary>
        public const float MeteorAshlandSpreadRadiusMeters = 1.2f;

        // ---------- m14 S02 召根真单位化定档（原版 gd_king rootspawn → spawn_roots → SpawnAbility TentaRoot×15） ----------
        // 取证（E:/tools/dd-backlog/boss-carrier-forensics.md §二 TentaRoot 条）：
        //   Character(Humanoid) + MonsterAI + ZNetView(persistent=1) 齐备；health=20；faction=Boss；
        //   randomWeapon=[tentaroot_attack]（MakeTame 后武器保留）；**无 CharacterDrop**（零掉落天然满足，
        //   通用零掉落双链须容忍组件缺失）；**CharacterTimedDestruction 18~20s / triggerOnAwake=1**（须接管，见
        //   SummonUnitRuntime.Spawn 的「寿命单一所有权」段）。
        // 数量与散布（**尘平衡裁决 B1，2026-12-04：放宽为原版**）：
        //   原版一次召 **15** 只（min=max=15、maxSpawned=30、spawnRadius=15、groundOffset=0.2）；
        //   本波起 `ElderRootSpawnPerCastCount = 15` / `ElderRootSpawnSpreadRadiusMeters = 15`，**与取证值逐项一致**。
        //   ⚠ 这是**数值治理变更**（推翻了首版「守 ClampSummonCap 3~5 取 5」的收敛做法），已在
        //   `docs/参数契约.md` §8.5 m14 登记块按尘裁决登记；幻影治理闸 `ClampSummonCap` **域不变（3~5）**，
        //   真单位走独立的成组闸 `ClampSummonGroupCount`(1~30) / `ClampSummonGroupRadius`(0~20)，
        //   同源上限由 `SummonUnitCapFor` 给召根特例值（见下），三处分工明确、互不借用域。
        /// <summary>S02 召根真单位 prefab（原版 gd_king 召根链的实召单位名；取证见本段注释）。</summary>
        public const string SummonUnitPrefabTentaRoot = "TentaRoot";

        /// <summary>S02 召根机制键（字面量单源；`ElderSkillFxRules.RootSpawnMechanicKey` 转发本常量）。</summary>
        public const string SummonMechanicKeyElderRoots = "S02_summon";

        /// <summary>每次施放召几只 S02 根须（= 原版 SpawnAbility `minToSpawn=maxToSpawn=15`；尘裁决 B1）。</summary>
        public const int ElderRootSpawnPerCastCount = 15;

        /// <summary>根须落点散布半径（米，= 原版 SpawnAbility `spawnRadius=15`；尘裁决 B1；消费点 SummonUnitSpreadRadiusFor）。</summary>
        public const float ElderRootSpawnSpreadRadiusMeters = 15f;

        // ---------- m16 S08 召触手定档（范式 B 真单位；取证 forensics §gap-7） ----------
        // 原版链：`tendrilspawn` 武器 → `spawn_tendril`（SpawnAbility）→ **Tendril×9**（min=max=9，maxSpawned=30，
        // r15 circleSpawn=1，atTarget=1）。Tendril 是**远程闪电投掷手**（randomWeapon=[tendril_attack]，
        // aiRange=40 / interval=5 / projectile=JotunWitch_projectile_lightningbolt），HP80 / faction=Boss /
        // 无 CharacterDrop / CTD 9~12s（`SummonUnitRuntime.Spawn` 生成即摘，寿命归 DdBossSummonUnit 单源）。
        // 数量与散布**逐项对齐原版**（9 只 / 15m），字面量单源在 <see cref="FrozenKingSkillRules"/>。

        /// <summary>S08 召触手机制键（字面量单源；转发 <see cref="FrozenKingSkillRules.SummonTendrilMechanicKey"/>）。</summary>
        public const string SummonMechanicKeyFrozenKingTendrils = FrozenKingSkillRules.SummonTendrilMechanicKey;

        /// <summary>S08 召触手真单位 prefab（原版 spawn_tendril 的实召单位名；Boss 独佔，不进工坊怪池）。</summary>
        public const string SummonUnitPrefabTendril = FrozenKingSkillRules.TendrilPrefabName;

        /// <summary>召触手每次施放数（= 原版 min=max=9；字面量单源在 <see cref="FrozenKingSkillRules.TendrilPerCastCount"/>）。</summary>
        public const int FrozenKingTendrilSpawnPerCastCount = FrozenKingSkillRules.TendrilPerCastCount;

        /// <summary>召触手落点散布半径（米，= 原版 spawnRadius=15）。</summary>
        public const float FrozenKingTendrilSpawnSpreadRadiusMeters = FrozenKingSkillRules.TendrilSpawnSpreadRadiusMeters;

        // ---------- 真单位成组召唤闸（与幻影治理闸 ClampSummonCap 3~5 分域，禁互相借用） ----------
        /// <summary>成组召唤数量上限（= 原版 SpawnAbility `maxSpawned=30` 的容量口径）。</summary>
        public const int MaxSummonGroupCount = 30;

        /// <summary>成组召唤散布半径上限（米；原版 spawnRadius=15，留 5m 余量给将来的大范围召唤物）。</summary>
        public const float MaxSummonGroupRadiusMeters = 20f;

        /// <summary>成组召唤数量钳 1~30；非法/未配置回落 1（零 Unity，可单测）。</summary>
        public static int ClampSummonGroupCount(int requested)
        {
            if (requested <= 0) return 1;
            return Math.Clamp(requested, 1, MaxSummonGroupCount);
        }

        /// <summary>成组召唤散布半径钳 0~20 米；非法/负值回落 0 = 全部落在中心点（零 Unity，可单测）。</summary>
        public static float ClampSummonGroupRadius(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Min(requested, MaxSummonGroupRadiusMeters);
        }

        /// <summary>
        /// 成组召唤落点：把 <paramref name="count"/> 个单位**铺满**半径 <paramref name="spreadRadiusMeters"/>
        /// 的圆盘（向日葵/黄金角分布：第 i 个半径 = R·√((i+0.5)/n)、方位角 = i×137.5°），
        /// 返回相对中心的**水平**偏移（Y 恒 0，宿主自行贴地）。
        ///
        /// 为什么不用 <see cref="ComputeObstacleOffsets"/>（障碍环）：① 那道闸把数量钳到 1~8、半径钳到 1~6
        /// （障碍语义），15 只/15m 会被静默压成 8 只/6m；② 原版 `SpawnAbility` 是**在半径内随机取点**
        /// （`spawnAtTarget=1 snapToTerrain=1`），环状分布会让 15 只挤在同一个圆周上——观感与「一片根须破土」
        /// 不符。黄金角盘面分布是**确定性纯函数**（无随机源漂移、可复现、可单测），既铺满面积又不扎堆。
        /// count ≤ 1 或半径为 0 时返回单个 (0,0,0)（旧单只路径逐字零变化）。结果数量恒等于钳制后的数量。
        /// </summary>
        public static IReadOnlyList<DdVec3> ComputeSummonGroupOffsets(int count, float spreadRadiusMeters)
        {
            int n = ClampSummonGroupCount(count);
            if (n <= 1) return new[] { DdVec3.Zero };

            float radius = ClampSummonGroupRadius(spreadRadiusMeters);
            DdVec3[] offsets = new DdVec3[n];
            if (radius <= 0f)
            {
                // 半径退化：数量仍保 n（结果数量恒等于钳制后的数量，调用方的循环上限不会被静默改小），
                // 全部落在中心点。宿主不会走这条（S02/S08 成组键走 15m，S03/S06 走 1.2m 散布），保留为确定性兜底。
                for (int i = 0; i < n; i++) offsets[i] = DdVec3.Zero;
                return offsets;
            }

            const float goldenAngleRad = 2.39996323f; // 137.507764°（黄金角；向日葵排布）
            for (int i = 0; i < n; i++)
            {
                float r = radius * MathF.Sqrt((i + 0.5f) / n);
                float angle = goldenAngleRad * i;
                offsets[i] = new DdVec3(MathF.Cos(angle) * r, 0f, MathF.Sin(angle) * r);
            }
            return offsets;
        }

        /// <summary>
        /// 真单位的**同源上限**（一层薄分派，吃 spec 的 SummonCap）：
        ///   · 成组召唤键（召根 <see cref="SummonMechanicKeyElderRoots"/> 15 只 / 召触手
        ///     <see cref="SummonMechanicKeyFrozenKingTendrils"/> 9 只）= 每次施放数的成组闸值——
        ///     一次施放就得铺满全部，若仍按幻影闸 3~5 会被自己挤掉；
        ///   · 其余（S03/S06 …）= 幻影口径 <see cref="ClampSummonCap"/>（3~5），旧行为零变化。
        /// ⚠ 与「本次出几只」<see cref="SummonUnitPerCastFor"/> 严格区分：本方法是**同屏最多几只**。
        /// </summary>
        public static int SummonUnitCapFor(string mechanicKey, int specSummonCap)
        {
            int perCast;
            if (TryGetSummonGroup(mechanicKey, out perCast))
            {
                return Math.Max(ClampSummonGroupCount(perCast), ClampSummonCap(specSummonCap));
            }
            return ClampSummonCap(specSummonCap);
        }

        // ---------- 成组召唤定档表（m16：手写两个 if 收敛成一张表，单源派生三处消费） ----------
        // 为什么不是继续堆 `IsElderRootSummon(...)` 的判断：m16 来了第二只成组召唤物（触手 9 只 / 15m），
        // 三处消费（同屏上限 / 本次出几只 / 散布半径）各写一份 if 就会漏改一处 = 静默变成 1 只或半径 0。
        // 表内数值全部转发各自 Rules 常量（不写字面量）。
        private readonly struct SummonGroupSpec
        {
            public SummonGroupSpec(int perCast, float spreadRadiusMeters)
            {
                PerCast = perCast;
                SpreadRadiusMeters = spreadRadiusMeters;
            }

            public int PerCast { get; }
            public float SpreadRadiusMeters { get; }
        }

        private static readonly Dictionary<string, SummonGroupSpec> s_summonGroups = BuildSummonGroups();

        private static Dictionary<string, SummonGroupSpec> BuildSummonGroups()
        {
            var l = new Dictionary<string, SummonGroupSpec>(StringComparer.Ordinal);
            l[SummonMechanicKeyElderRoots] = new SummonGroupSpec(ElderRootSpawnPerCastCount, ElderRootSpawnSpreadRadiusMeters);
            l[SummonMechanicKeyFrozenKingTendrils] = new SummonGroupSpec(FrozenKingTendrilSpawnPerCastCount, FrozenKingTendrilSpawnSpreadRadiusMeters);
            return l;
        }

        private static bool TryGetSummonGroup(string mechanicKey, out int perCast)
        {
            perCast = 0;
            if (string.IsNullOrEmpty(mechanicKey)) return false;
            SummonGroupSpec spec;
            if (!s_summonGroups.TryGetValue(mechanicKey.Trim(), out spec)) return false;
            perCast = spec.PerCast;
            return true;
        }

        private static bool TryGetSummonGroup(string mechanicKey, out SummonGroupSpec spec)
        {
            spec = default(SummonGroupSpec);
            if (string.IsNullOrEmpty(mechanicKey)) return false;
            return s_summonGroups.TryGetValue(mechanicKey.Trim(), out spec);
        }

        // ---------- 满员召唤定档表（K-B14：每次施放直接召满上限） ----------
        // s_summonGroups 只登记走「成组闸（1~30）＋大散布（15m）」的召根/触手；S03 召软泥(3)/S06 召虫(5)/S03 混召(4)
        // 按 K-B14 起也「每次施放＝同源 cap」，登记在本表（值全部引用常量，禁第二份字面量）。
        // 散布（T-B11 技术裁定，可推翻改 0）：召满 3/5 只同点叠放会物理挤推抖动 ⇒ 复用混召散布先例
        // MixedSummonSpreadRadiusMeters=1.2f（黄金角盘面布点，混召 4 只已用同值）。
        // 本表只影响「本次出几只／落点散布」，不参与同源上限计算（SummonUnitCapFor 仍走 ClampSummonCap 3~5 域，
        // 3/4/5 均在该域内且与 cap 同值）。
        private readonly struct SummonPerCastSpec
        {
            public SummonPerCastSpec(int perCast, float spreadRadiusMeters)
            {
                PerCast = perCast;
                SpreadRadiusMeters = spreadRadiusMeters;
            }

            public int PerCast { get; }
            public float SpreadRadiusMeters { get; }
        }

        private static readonly Dictionary<string, SummonPerCastSpec> s_summonPerCastOverrides = BuildSummonPerCastOverrides();

        private static Dictionary<string, SummonPerCastSpec> BuildSummonPerCastOverrides()
        {
            var l = new Dictionary<string, SummonPerCastSpec>(StringComparer.Ordinal);
            // K-B14：S03 召软泥 1→3、S06 召虫 1→5（= 同源 cap 常量）；S03 混召 2→4（= MixedSummonCap）。
            l["S03_summon"] = new SummonPerCastSpec(S03SummonCap, MixedSummonSpreadRadiusMeters);
            l["S03_mixsummon"] = new SummonPerCastSpec(MixedSummonPerCast, MixedSummonSpreadRadiusMeters);
            l["S06_summon"] = new SummonPerCastSpec(S06SummonCap, MixedSummonSpreadRadiusMeters);
            return l;
        }

        private static bool TryGetSummonPerCastOverride(string mechanicKey, out SummonPerCastSpec spec)
        {
            spec = default(SummonPerCastSpec);
            if (string.IsNullOrEmpty(mechanicKey)) return false;
            return s_summonPerCastOverrides.TryGetValue(mechanicKey.Trim(), out spec);
        }

        // 真单位 prefab 白名单（安全锁）：运行时实例化前必须命中本表，防 MechanicKey 被改后实例化任意 prefab。
        // m13：集合**由 SkillSummonUnitCatalog.Entries 生成**（单源派生，不再手抄第二份名字表）——
        // 工坊可选怪池与 Boss 安全锁从此同一张表，扩池只改 catalog 一处。
        //
        // m14 S02：安全锁 = catalog entries **∪** Boss 独占的 <see cref="BossOnlySummonUnitPrefabs"/>。
        // 两处来源分工（禁混为一谈）：
        //   · catalog（5 只，m14 S03 波 +Skeleton）= **玩家可选面**：要过编辑器下拉 + 04 lint 值域 + 18 外放 schema 枚举，
        //     扩池节奏受 m13 裁决「工坊怪池先 4 只」约束 ⇒ TentaRoot **不**加进 catalog；
        //   · Boss 独占（本波 1 只 TentaRoot）= **运行时候选**：只被机制键映射命中，玩家选不到、不进下拉、
        //     不进 schema ⇒ 扩它零外放面影响。两者合起来仍是「同一张安全锁」，只是来源分列。
        // ⚠ **声明顺序敏感（F8）**：本字段必须在 `s_summonUnitPrefabWhitelist` **之前**声明——
        // C# 静态字段按声明序初始化，`BuildSummonUnitPrefabWhitelist()` 会读它；倒序会让白名单生成器
        // 读到 null 并在类型初始化（cctor）阶段抛 NullReferenceException（本波施工中实测踩过一次）。
        // 挪动本字段位置 = 改初始化顺序，务必跑 `BossMechanicRulesTests` 全类。
        /// <summary>
        /// Boss 机制独占的真单位 prefab（**不进工坊可选怪池** `SkillSummonUnitCatalog`；仅安全锁与机制键映射消费）。
        /// 现存 1 只：S02 召根 <see cref="SummonUnitPrefabTentaRoot"/>（原版 gd_king 的实召单位）。
        /// 为什么单列而不直接进 catalog：工坊怪池是玩家可选面（下拉 + lint 值域 + 外放 schema 枚举），
        /// m13 裁决「怪池先 4 只，扩大另立单」——扩工坊面与本波「Boss 侧对齐原版」是两件事。
        /// </summary>
        public static readonly IReadOnlyList<string> BossOnlySummonUnitPrefabs = new[]
        {
            SummonUnitPrefabTentaRoot,
            SummonUnitPrefabTendril
        };

        private static readonly HashSet<string> s_summonUnitPrefabWhitelist = BuildSummonUnitPrefabWhitelist();

        private static HashSet<string> BuildSummonUnitPrefabWhitelist()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<SkillSummonUnitEntry> entries = SkillSummonUnitCatalog.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] == null || string.IsNullOrEmpty(entries[i].Prefab)) continue;
                set.Add(entries[i].Prefab);
            }
            // Boss 独占项同样过安全锁（同一生成器派生，不手抄第二份名字表）
            for (int i = 0; i < BossOnlySummonUnitPrefabs.Count; i++)
            {
                if (!string.IsNullOrEmpty(BossOnlySummonUnitPrefabs[i])) set.Add(BossOnlySummonUnitPrefabs[i]);
            }
            return set;
        }

        // 机制键 → 真单位 prefab（S02/S03/S06 三条；S07 灰烬走陨石雨每波 2 只，不在此表）。
        private static readonly Dictionary<string, string> s_summonUnitPrefabByKey =
            new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { SummonMechanicKeyElderRoots, SummonUnitPrefabTentaRoot },
            { "S03_summon", SummonUnitPrefabBlob },
            { "S06_summon", SummonUnitPrefabSeeker },
            // m16 S08：召触手（原版 spawn_tendril → Tendril×9；Boss 独佔白名单，不进工坊可选怪池）
            { SummonMechanicKeyFrozenKingTendrils, SummonUnitPrefabTendril }
        };

        /// <summary>
        /// 真单位 prefab 白名单（安全锁，只读）。
        /// ⚠ **`HashSet` 顺序不保证**：本集合只用于 Contains 型安全判定，**禁作 UI/下拉/外放 schema 的顺序源**；
        /// 有序可选池请走 `SkillSummonUnitCatalog.ParamOptions` / `PrefabNames`（同一张表的有序视图）。
        /// </summary>
        public static IReadOnlyCollection<string> SummonUnitPrefabWhitelist => s_summonUnitPrefabWhitelist;

        /// <summary>prefab 名是否在真单位白名单内（运行时实例化前置校验；null/空恒 false）。</summary>
        public static bool IsAllowedSummonUnitPrefab(string prefabName)
        {
            return !string.IsNullOrEmpty(prefabName) && s_summonUnitPrefabWhitelist.Contains(prefabName);
        }

        /// <summary>取某 Summon 机制键对应的真单位 prefab；仅 S02_summon(召根)/S03_summon(软泥)/S06_summon(召虫)，其余（B15 分裂/B20 投虱）返回 null = 幻影口径。</summary>
        public static string SummonUnitPrefabFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return null;
            string key = mechanicKey.Trim(); // 与 SummonUnitPerCastFor / SummonUnitSpreadRadiusFor 同口径（三处一致）
            string prefab;
            return s_summonUnitPrefabByKey.TryGetValue(key, out prefab) ? prefab : null;
        }

        /// <summary>该 Summon 机制键是否走真 AI 单位（S02_summon 召根/S03_summon 软泥/S06_summon 召虫；B15 分裂/B20 投虱仍为幻影）。</summary>
        public static bool SummonUsesRealUnits(string mechanicKey)
        {
            return SummonUnitPrefabFor(mechanicKey) != null;
        }

        /// <summary>
        /// 取某 Summon 机制键的**混合召 prefab 池**（m14 S03：Skeleton+Blob）；非混合召键返回空数组。
        /// 池顺序 = 原版 `bonemass_spawn.spawnPrefab` 顺序（取证），也 = 随机取样数组顺序。
        /// </summary>
        public static IReadOnlyList<string> MixedSummonPrefabsFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return Array.Empty<string>();
            string[] pool;
            return s_mixedSummonPrefabs.TryGetValue(mechanicKey, out pool) ? pool : Array.Empty<string>();
        }

        /// <summary>该 Summon 机制键是否走混合召真单位路径（m14 仅 S03_mixsummon）。</summary>
        public static bool MixedSummonUsesRealUnits(string mechanicKey)
        {
            return MixedSummonPrefabsFor(mechanicKey).Count > 0;
        }

        /// <summary>
        /// 混合召第 <paramref name="roll"/> 只取哪个 prefab（纯函数，零 Unity 可单测）：
        /// 原版口径是「逐只独立随机」⇒ 调用方每只传一个独立随机数（`UnityEngine.Random.Range`）即可复现；
        /// 非法 roll（负数/越界）按取模回落（不抛异常、不返回 null——池非空时恒返回池内名字）。
        /// 池为空返回空串（调用方据此如实告警，禁拿空名去 GetPrefab）。
        /// </summary>
        public static string MixedSummonPrefabAt(string mechanicKey, int roll)
        {
            IReadOnlyList<string> pool = MixedSummonPrefabsFor(mechanicKey);
            if (pool.Count == 0) return "";
            int index = roll % pool.Count;
            if (index < 0) index += pool.Count;
            return pool[index];
        }

        /// <summary>
        /// 该 Summon 机制键**每次施放**召几只真单位（K-B14「每次施放直接召满上限」＝与同源 cap 同值）：
        /// S02 召根 = <see cref="ElderRootSpawnPerCastCount"/>（15，原版口径）、
        /// S03 召软泥 = <see cref="S03SummonCap"/>（3）、S03 混召 = <see cref="MixedSummonPerCast"/>（4）、
        /// S06 召虫 = <see cref="S06SummonCap"/>（5）、S08 召触手 = <see cref="FrozenKingTendrilSpawnPerCastCount"/>（9）；
        /// 其它非召唤键 / 未知键 / 空键 = 1（旧行为零变化）。
        /// ⚠ 与「同屏上限」<see cref="ClampSummonCap"/> 严格区分：本方法是**本次出几只**，上限是**同屏最多几只**
        /// （3~5）；两者混用会把「只召 1 只」误钳成 3 只（M8-09 refine#2 教训）。
        /// </summary>
        public static int SummonUnitPerCastFor(string mechanicKey)
        {
            SummonPerCastSpec capPerCast;
            if (TryGetSummonPerCastOverride(mechanicKey, out capPerCast)) return capPerCast.PerCast;
            int perCast;
            return TryGetSummonGroup(mechanicKey, out perCast) ? perCast : 1;
        }

        /// <summary>
        /// 该 Summon 机制键**每次施放**的落点散布半径（米）：S02 召根 = <see cref="ElderRootSpawnSpreadRadiusMeters"/>（15）、
        /// S08 召触手 = <see cref="FrozenKingTendrilSpawnSpreadRadiusMeters"/>（15）、
        /// S03 召软泥 / S06 召虫 / S03 混召 = <see cref="MixedSummonSpreadRadiusMeters"/>（1.2，T-B11 满员散布）；
        /// 其余非召唤键 = 0（无散布）。消费点：`BossSummonUnitRuntime.SpawnFor` 经
        /// <see cref="ComputeSummonGroupOffsets"/> 盘面布点。
        /// </summary>
        public static float SummonUnitSpreadRadiusFor(string mechanicKey)
        {
            SummonPerCastSpec capPerCast;
            if (TryGetSummonPerCastOverride(mechanicKey, out capPerCast)) return capPerCast.SpreadRadiusMeters;
            SummonGroupSpec spec;
            return TryGetSummonGroup(mechanicKey, out spec) ? spec.SpreadRadiusMeters : 0f;
        }

        /// <summary>S07 陨石雨每波灰烬 prefab 对（1 近战 + 1 弓手，原版 Fader 战两种灰烬变体）。</summary>
        public static string[] MeteorAshlandPrefabs()
        {
            return new[] { SummonUnitPrefabCharredMeleeFader, SummonUnitPrefabCharredArcherFader };
        }

        /// <summary>该机制键每波落地的灰烬数量；仅 S07_obstacle（陨石雨）= <see cref="MeteorAshlandPerWave"/>，其余 0。</summary>
        public static int MeteorAshlandCountFor(string mechanicKey)
        {
            return string.Equals(mechanicKey, "S07_obstacle", StringComparison.Ordinal) ? MeteorAshlandPerWave : 0;
        }

        // ---------- 齐射落点定档（战场级多落点：落点数钳 1~7，散布半径钳 1.5~8 米） ----------
        public const int MinVolleyCount = 1;             // 齐射落点数下限（1 = 单点纯伤害，如冰吐息）
        public const int MaxVolleyCount = 7;             // 齐射落点数上限（防满屏刷屏）
        public const int DefaultVolleyCount = 3;         // 未配置回落
        public const float MinVolleySpread = 1.5f;       // 散布半径下限（米）
        public const float MaxVolleySpread = 8f;         // 散布半径上限（米）
        public const float DefaultVolleySpread = 4f;     // 未配置回落

        /// <summary>齐射落点数钳到 1~7；非法/未配置回落默认 3（零 Unity，可单测）。</summary>
        public static int ClampVolleyCount(int requested)
        {
            if (requested <= 0) return DefaultVolleyCount;
            return Math.Clamp(requested, MinVolleyCount, MaxVolleyCount);
        }

        /// <summary>齐射散布半径钳到 1.5~8 米；非法/未配置回落默认 4 米（零 Unity，可单测）。</summary>
        public static float ClampVolleySpread(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultVolleySpread;
            return Math.Clamp(requested, MinVolleySpread, MaxVolleySpread);
        }

        /// <summary>
        /// 围绕中心落点把 <paramref name="count"/> 个齐射落点均匀散布在圆环上，返回各落点相对中心
        /// 的**水平**偏移（Y 恒 0，宿主自行贴地）。count=1 时返回单个 (0,0,0)；数量/半径均先钳制。
        /// 结果数量恒等于 <see cref="ClampVolleyCount"/> 后的数量，绝不产出 NaN。
        /// </summary>
        public static IReadOnlyList<DdVec3> ComputeVolleyOffsets(int count, float spreadRadiusMeters)
        {
            int n = ClampVolleyCount(count);
            if (n <= 1) return new[] { DdVec3.Zero };

            float radius = ClampVolleySpread(spreadRadiusMeters);
            DdVec3[] offsets = new DdVec3[n];
            for (int i = 0; i < n; i++)
            {
                float angle = (2f * MathF.PI * i) / n;
                offsets[i] = new DdVec3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
            }
            return offsets;
        }

        // ---------- 屏震强度定档（拍板 8：仅落点/陨石类机制带屏震，钳 0~1） ----------
        public const float MaxShakeStrength = 1f;        // 屏震强度上限（ShakeHeavy）

        /// <summary>屏震强度钳到 0~1；NaN/非正回落 0（无屏震，零 Unity，可单测）。</summary>
        public static float ClampShakeStrength(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return ShakeNone;
            return Math.Clamp(requested, ShakeNone, MaxShakeStrength);
        }

        // ---------- S01 雷电齐射「自上而下落雷」演出定档（P0 片 1b，纯演出；伤害计划不变） ----------
        public const float LightningStrikeTelegraphSeconds = 0.6f; // 落点预告时长（秒）
        public const float LightningStrikeStaggerSeconds = 0.25f;  // 相邻落点雷击间隔（秒）
        public const float LightningStrikeHeightMeters = 16f;      // 雷击弧光天空起点高度（米）
        public const float LightningStrikeBoltSeconds = 0.3f;      // 雷击弧光存续（秒）

        /// <summary>
        /// 该 Volley 机制键是否用「自上而下落雷」演出（P0 片 1b）：仅 S01 雷电齐射；其余齐射
        /// （B04 角挑）保持原环状落点演出零变化；S05 火焰光束走原版载体直放（见 m11 试点补充注释）；
        /// S08 的 Volley 键 m16 起是冰刺雨（自管撒布，见 <see cref="FrozenKingSkillRules.SpikeProfileFor"/>），不进本判据。
        /// </summary>
        public static bool VolleyUsesLightningStrike(string mechanicKey)
        {
            return string.Equals(mechanicKey, "S01_volley", StringComparison.Ordinal);
        }

        // ---------- Volley 空中扇形散射定档（P0 片 3：S02 根刺投射 / S04 冰晶弹幕） ----------
        public const float VolleyFanStaggerSeconds = 0.07f; // 连发间隔（秒）
        public const float MinFanSpreadDeg = 0f;            // 扇形张角下限（度）
        public const float MaxFanSpreadDeg = 90f;           // 扇形张角上限（度）
        public const float DefaultFanSpreadDeg = 40f;       // 未配置回落
        public const float MinFanAimDistance = 6f;          // 瞄准距离下限（米）
        public const float MaxFanAimDistance = 30f;         // 瞄准距离上限（米）
        public const float DefaultFanAimDistance = 14f;     // 未配置回落

        /// <summary>扇形张角钳到 0~90 度；NaN/非正回落默认 40 度（零 Unity，可单测）。</summary>
        public static float ClampFanSpreadDeg(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultFanSpreadDeg;
            return Math.Clamp(requested, MinFanSpreadDeg, MaxFanSpreadDeg);
        }

        /// <summary>扇形瞄准距离钳到 6~30 米；NaN/非正回落默认 14 米（零 Unity，可单测）。</summary>
        public static float ClampFanAimDistance(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultFanAimDistance;
            return Math.Clamp(requested, MinFanAimDistance, MaxFanAimDistance);
        }

        /// <summary>
        /// 取某 Volley 机制键的空中扇形散射参数档；未登记/未知键回落 <see cref="BossVolleyFanProfile.Disabled"/>
        /// （原 Volley 演出）。本表**只剩 S04_volley 冰晶弹幕**（P0 片 3 范围收窄）。
        /// m11 试点补充：S05_volley 已改走原版载体直放表（VanillaBeamRules.BeamProfileFor）——本表**不得**再为该键启用，
        /// 否则同一键命中两套演出（防「同语义两处各写」；DispatchVolley 分支顺序 beam 在 fan 之前，启用也永远走不到）。
        /// m12：**S02_volley 同法退出本表**（改走 RootBarrageRules.RootBarrageProfileFor 的原版根刺弹幕直放）——
        /// 同样禁在本表复活：DispatchVolley 里 rootBarrage 分支同样排在 fan 之前，两处同时登记 = 后一处永不执行（
        /// 「写了没人消费」断环；数据锁 `RootBarrage_KeyNotAlsoFan` 钉住）。
        /// </summary>
        public static BossVolleyFanProfile VolleyFanProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return BossVolleyFanProfile.Disabled;
            BossVolleyFanProfile p;
            if (!s_volleyFanProfiles.TryGetValue(mechanicKey, out p)) return BossVolleyFanProfile.Disabled;
            return new BossVolleyFanProfile(
                p.Enabled,
                ClampFanSpreadDeg(p.SpreadDegrees),
                ClampFanAimDistance(p.AimDistanceMeters),
                p.ProjectilePrefab);
        }

        /// <summary>
        /// 机制档原版投射物造型名的**唯一**归一收口（m10 龙母演出对齐波）：与 CSV `prefab=` 走同一处
        /// <see cref="SkillParamRules.TryResolveWritablePrefab"/>（可写入形式 + 白名单双判），白名单外 / typo /
        /// 空串一律回落 ""（= 不指定造型，运行时程序化回退），绝不把脏名字带进 ZNetScene.GetPrefab。
        /// 归一放在表构造期：运行时取档不需要再判一次，也不会出现「表里写了但永远取不到」的静默断环。
        /// （public 仅为让离线 xUnit 能直接锁住「白名单外 → 空串」与「可写入名 → 精确名」两侧语义，运行时无其它调用方。）
        /// </summary>
        public static string ResolveVolleyFanProjectilePrefab(string raw)
        {
            string prefabName;
            return SkillParamRules.TryResolveWritablePrefab(raw, out prefabName) ? prefabName : "";
        }

        // 空中扇形散射参数真源表：键 = Volley MechanicKey；只有 S04 启用（P0 片 3 剩余范围；
        // S02 已于 m12 改原版根刺弹幕直放、S05 已于 m11 改原版光束直放，两者都不得回到本表）。
        private static Dictionary<string, BossVolleyFanProfile> BuildVolleyFanProfiles()
        {
            var l = new Dictionary<string, BossVolleyFanProfile>(StringComparer.Ordinal);
            // S02 古树长老条已移除：m12「原版根刺弹幕直放」（gdking_root_projectile 25 连发，见 RootBarrageRules），
            // 旧的「5 发穿刺尖刺扇射（张角 40/瞄准 14m/程序化造型）」演出整体被取代，不要再填回来。
            // S04 冰霜龙母：冰晶弹幕（7 发冰晶扇射，张角 50，瞄准 14m——原 7 地面圈改空中散射）
            // 造型：原版 `dragon_ice_projectile`（龙霜吐息冰晶）——与「冰霜龙母」身份对齐，取代程序化球体
            l["S04_volley"] = new BossVolleyFanProfile(
                true, 50f, 14f, ResolveVolleyFanProjectilePrefab("dragon_ice_projectile"));
            return l;
        }

        // ---------- 表构造 ----------

        private static BossMechanicSpec V(string key, int volleyCount, float shake = ShakeNone)
            => new BossMechanicSpec(key, BossMechanicKind.Volley, volleyCount, 0f, 0, shake);

        private static BossMechanicSpec O(string key, float ttlSeconds, float shake = ShakeNone)
            => new BossMechanicSpec(key, BossMechanicKind.Obstacle, 0, ttlSeconds, 0, shake);

        private static BossMechanicSpec S(string key, int cap)
            => new BossMechanicSpec(key, BossMechanicKind.Summon, 0, 0f, cap, ShakeNone);

        private static BossMechanicSpec Z(string key)
            => new BossMechanicSpec(key, BossMechanicKind.Zone, 0, 0f, 0, ShakeNone);

        private static BossMechanicSpec F(string key)
            => new BossMechanicSpec(key, BossMechanicKind.Flight, 0, 0f, 0, ShakeNone);

        // 咆哮槽（m14 S04 片 1）：原版 dragon_taunt 是 `None` 无伤害、零视觉（只有 sfx_dragon_scream + 动画），
        // 机制层不需要任何伤害/几何参数 ⇒ 挂既有 Shake 载体、强度留 ShakeNone（**不震屏**，对齐原版）。
        // 真正的演出（音效 + 动画）由 BossRoarRules 表 + BossRoarRuntime 承担，本规格只负责
        // 「占位 + 记 CD + 让 dispatch 走到 Done」——零新枚举（红线），语义由 MechanicKey 精确区分。
        private static BossMechanicSpec Sh(string key)
            => new BossMechanicSpec(key, BossMechanicKind.Shake, 0, 0f, 0, ShakeNone);

        // 陨石天降（片 4）：无专属参数（仰冲高度/时长/时序全在 MeteorDescentRules 的出厂常量，
        // 屏震在演出落地帧由控制器直接调 ShakeScreen）⇒ 屏震字段留 ShakeNone 防「两处各震一次」。
        private static BossMechanicSpec MD(string key)
            => new BossMechanicSpec(key, BossMechanicKind.MeteorDescent, 0, 0f, 0, ShakeNone);

        // 原版 Aoe 载体直放（m14 S05 火焰新星）：几何 / 半径 / 跳间隔全部在档内（VanillaNovaRules），
        // 本 spec 只带屏震（轻）—— 火场落地一记轻震是这个技能的压迫感来源；
        // 演出 fx 的 CamShaker 在克隆期已剥（范式 C），震屏只有这一处来源，不会两处各震一次。
        private static BossMechanicSpec N(string key, float shake = ShakeNone)
            => new BossMechanicSpec(key, BossMechanicKind.Nova, 0, 0f, 0, shake);

        // 闪烁（m14-s06-queen）：无专属参数（目的地语义/距离预算单源在 SkillDisplacementRules +
        // QueenSkillRules）；屏震留 ShakeNone（位移不出声不震屏，与原版 TeleportAbility 一致）。
        private static BossMechanicSpec TP(string key)
            => new BossMechanicSpec(key, BossMechanicKind.Teleport, 0, 0f, 0, ShakeNone);

        // 穿刺地面（m14-s06-queen）：无专属参数（张角/射程单源在 QueenSkillRules；屏震由原版
        // fx_QueenPierceGround 自带的双 CamShaker 承担）⇒ 这里留 ShakeNone 防「两处各震一次」。
        private static BossMechanicSpec PA(string key)
            => new BossMechanicSpec(key, BossMechanicKind.PierceArea, 0, 0f, 0, ShakeNone);

        // ---------- 实体障碍站入伤害/减速 tick 定档（P0 片 1b，recon 近似，待原版数值校准） ----------
        public const float ObstacleTickDamageCoeff = 0.20f; // S02 根须 tick 伤害系数（×技能公式）
        public const float ObstacleSlowPct = 50f;           // S02 根须减速%（recon 近似）
        public const float ObstacleSlowSeconds = 1.0f;      // 每次 tick 减速持续（秒，与 tick 间隔同长=持续站入持续减速）
        public const float ObstacleTickInterval = 1.0f;     // S02 根须 tick 间隔（秒）
        public const float ObstacleTickRadius = 2.8f;       // S02 根须作用半径（米）

        public const float MinTickDamageCoeff = 0f;         // tick 伤害系数下限（0=纯减速）
        public const float MaxTickDamageCoeff = 3f;         // tick 伤害系数上限
        public const float MinTickSlowPct = 0f;             // 减速%下限
        public const float MaxTickSlowPct = 95f;            // 减速%上限（对齐 CombatPipeline 攻速减速钳）
        public const float MinTickInterval = 0.25f;         // tick 间隔下限（秒）
        public const float MaxTickInterval = 3f;            // tick 间隔上限（秒）
        public const float MinTickRadius = 1f;              // 作用半径下限（米）
        public const float MaxTickRadius = 8f;              // 作用半径上限（米）

        /// <summary>tick 伤害系数钳到 0~3；NaN/非正回落 0（纯减速，零 Unity，可单测）。</summary>
        public static float ClampTickDamageCoeff(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Clamp(requested, MinTickDamageCoeff, MaxTickDamageCoeff);
        }

        /// <summary>tick 减速%钳到 0~95；NaN/非正回落 0（无减速，零 Unity，可单测）。</summary>
        public static float ClampTickSlowPct(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return 0f;
            return Math.Clamp(requested, MinTickSlowPct, MaxTickSlowPct);
        }

        /// <summary>tick 间隔钳到 0.25~3 秒；NaN/非正回落默认 1 秒（零 Unity，可单测）。</summary>
        public static float ClampTickInterval(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return ObstacleTickInterval;
            return Math.Clamp(requested, MinTickInterval, MaxTickInterval);
        }

        /// <summary>tick 作用半径钳到 1~8 米；NaN/非正回落默认 2.8 米（零 Unity，可单测）。</summary>
        public static float ClampTickRadius(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return ObstacleTickRadius;
            return Math.Clamp(requested, MinTickRadius, MaxTickRadius);
        }

        /// <summary>
        /// 取某 MechanicKey 的站入伤害/减速 tick 参数档；未登记/未知键回落 <see cref="BossObstacleTickProfile.Disabled"/>
        /// （纯实体障碍）。本片仅 S02 根须启用；S05/S07 已改天降陨石驱动（BuildMeteorProfiles），不经本 tick；
        /// S04 冰柱 / B27 树根保持纯实体（S08 自 m16 起无 Obstacle 机制）。
        /// </summary>
        public static BossObstacleTickProfile TickProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return BossObstacleTickProfile.Disabled;
            BossObstacleTickProfile p;
            if (!s_obstacleTickProfiles.TryGetValue(mechanicKey, out p)) return BossObstacleTickProfile.Disabled;
            return new BossObstacleTickProfile(
                p.Enabled,
                ClampTickDamageCoeff(p.DamageCoeff),
                ClampTickSlowPct(p.SlowPct),
                ClampTickInterval(p.TickIntervalSeconds),
                ClampTickRadius(p.RadiusMeters));
        }

        // 实体障碍 tick 参数真源表：键 = MechanicKey；只有 S02 根须启用（P0 片 1b 范围，其余后续片再挂）。
        private static Dictionary<string, BossObstacleTickProfile> BuildObstacleTickProfiles()
        {
            var l = new Dictionary<string, BossObstacleTickProfile>(StringComparer.Ordinal);
            // S02 古树长老：根须地刺（站入钝击 dot + 50% 减速，recon 近似）
            l["S02_obstacle"] = new BossObstacleTickProfile(
                true, ObstacleTickDamageCoeff, ObstacleSlowPct, ObstacleTickInterval, ObstacleTickRadius);
            return l;
        }

        // ---------- 天降陨石多波驱动定档（P0 片 2，recon 近似，待原版数值校准） ----------
        public const float MeteorStartHeightMeters = 14f;      // 陨石下落起点高度（米）
        public const float MeteorPerRockStaggerSeconds = 0.2f; // 同波内相邻陨石下落错峰（秒）
        public const float MeteorWavePhaseStepDegrees = 60f;   // 相邻波落点环相位错开（度）
        public const float MeteorResidualTtlSeconds = 8f;      // 落地残留岩柱寿命（秒；SpawnResidual 开启时）

        public const int MinMeteorWaves = 1;                   // 波数下限
        public const int MaxMeteorWaves = 5;                   // 波数上限
        public const int MinMeteorPerWave = 1;                 // 每波颗数下限
        public const int MaxMeteorPerWave = 8;                 // 每波颗数上限
        public const int DefaultMeteorPerWave = 3;             // 每波颗数未配置回落
        public const float MinMeteorWaveInterval = 0.6f;       // 波间隔下限（秒）
        public const float MaxMeteorWaveInterval = 4f;         // 波间隔上限（秒）
        public const float DefaultMeteorWaveInterval = 1.2f;   // 波间隔未配置回落
        public const float MinMeteorFall = 0.3f;               // 下落时长下限（秒）
        public const float MaxMeteorFall = 2f;                 // 下落时长上限（秒）
        public const float DefaultMeteorFall = 0.7f;           // 下落时长未配置回落

        /// <summary>波数钳到 1~5；非法/未配置回落 1（零 Unity，可单测）。</summary>
        public static int ClampMeteorWaves(int requested)
        {
            if (requested <= 0) return MinMeteorWaves;
            return Math.Clamp(requested, MinMeteorWaves, MaxMeteorWaves);
        }

        /// <summary>每波颗数钳到 1~8；非法/未配置回落 3（零 Unity，可单测）。</summary>
        public static int ClampMeteorPerWave(int requested)
        {
            if (requested <= 0) return DefaultMeteorPerWave;
            return Math.Clamp(requested, MinMeteorPerWave, MaxMeteorPerWave);
        }

        /// <summary>波间隔钳到 0.6~4 秒；NaN/非正回落默认 1.2 秒（零 Unity，可单测）。</summary>
        public static float ClampMeteorWaveInterval(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultMeteorWaveInterval;
            return Math.Clamp(requested, MinMeteorWaveInterval, MaxMeteorWaveInterval);
        }

        /// <summary>下落时长钳到 0.3~2 秒；NaN/非正回落默认 0.7 秒（零 Unity，可单测）。</summary>
        public static float ClampMeteorFall(float requested)
        {
            if (float.IsNaN(requested) || requested <= 0f) return DefaultMeteorFall;
            return Math.Clamp(requested, MinMeteorFall, MaxMeteorFall);
        }

        /// <summary>
        /// 取某 MechanicKey 的天降陨石驱动参数档；未登记/未知键回落 <see cref="BossMeteorProfile.Disabled"/>
        /// （旧 SpawnFor 实体障碍路径）。本片仅 S05 陨石新星 / S07 陨石雨启用；S02/S04/B27 保持旧路径（S08 自 m16 起无 Obstacle）。
        /// </summary>
        public static BossMeteorProfile MeteorProfileFor(string mechanicKey)
        {
            if (string.IsNullOrEmpty(mechanicKey)) return BossMeteorProfile.Disabled;
            BossMeteorProfile p;
            if (!s_meteorProfiles.TryGetValue(mechanicKey, out p)) return BossMeteorProfile.Disabled;
            return new BossMeteorProfile(
                p.Enabled,
                ClampMeteorWaves(p.Waves),
                ClampMeteorPerWave(p.PerWaveCount),
                ClampObstacleSpread(p.SpreadRadiusMeters),
                ClampMeteorWaveInterval(p.WaveIntervalSeconds),
                ClampMeteorFall(p.FallSeconds),
                p.SpawnResidual,
                p.BorrowSkillId);
        }

        // 天降陨石参数真源表：键 = MechanicKey；只有 S05/S07 启用（P0 片 2 范围）。
        private static Dictionary<string, BossMeteorProfile> BuildMeteorProfiles()
        {
            var l = new Dictionary<string, BossMeteorProfile>(StringComparer.Ordinal);
            // S05 亚格鲁斯：陨石新星（单波 5 颗齐射保留「新星」语义，散布 3.5，下落 0.8s，无残留）。
            // 【S 系落库波 2026-12-07】借行 `S05_A06` → `S05_A08a`：新库 #6 是亚格嗜血（纯 apply_buff，无伤害块）。
            // #8 亚格焰息是 S05 唯一 fire damage 行（砸伤不得漂成物理）。
            l["S05_obstacle"] = new BossMeteorProfile(true, 1, 5, 3.5f, DefaultMeteorWaveInterval, 0.8f, false, "S05_A08a");
            // S07 青焰龙王：陨石雨（3 波 × 4 颗持续，散布 4.5，波间隔 1.2s，下落 0.7s，无残留）。
            // 借行 `S07_A02` → `S07_A08a`：新库 #2 龙王震踏是 slash 物理，#8 龙王焰息才是 fire damage 行。
            l["S07_obstacle"] = new BossMeteorProfile(true, 3, 4, 4.5f, DefaultMeteorWaveInterval, 0.7f, false, "S07_A08a");
            return l;
        }

        // 实体障碍几何真源表：键 = 各 Boss 的 Obstacle MechanicKey（与 BuildMechanics 对齐）。
        private static Dictionary<string, BossObstacleLayout> BuildObstacleLayouts()
        {
            var l = new Dictionary<string, BossObstacleLayout>(StringComparer.Ordinal);

            // S02 古树长老：根须地刺（根柱 × 3，贴地散布）
            l["S02_obstacle"] = new BossObstacleLayout(BossObstacleVisual.Root, 3, 1.6f, 2.5f);
            // S04 冰霜龙母：冰锥（冰柱 × 4）
            l["S04_obstacle"] = new BossObstacleLayout(BossObstacleVisual.Ice, 4, 1.4f, 3.0f);
            // S05 亚格鲁斯：陨石新星——P0 片 2 起天降多波驱动（BuildMeteorProfiles）不消费本行，**废弃留作校准参考**；
            // 散布 3.5 与 BuildMeteorProfiles 的 S05_obstacle spread 同值但两表独立，改值须两处同改防漂移。
            l["S05_obstacle"] = new BossObstacleLayout(BossObstacleVisual.Rock, 5, 1.3f, 3.5f);
            // S07 青焰龙王：陨石雨——同 S05 注释：天降路径不消费，废弃留作校准参考；散布 4.5 与 meteor spread 同值防漂移。
            l["S07_obstacle"] = new BossObstacleLayout(BossObstacleVisual.Rock, 6, 1.1f, 4.5f);
            // m16：`S08_obstacle`（冰柱）行**已删除**。S08 真身槽重排后不再有冰柱 Obstacle 机制
            // （原版 FrozenKing 八招里没有「立冰柱」这一招，冰柱是旧 CSV 原创三槽之一，随本波真身槽改绑退场）；
            // 留着这一行就是「写了没人调」的死档（与清尾波 ② 同一纪律）。
            // P8 甲（B8）：原兽缺口 `B27_root` 树根行已随兽机制位整表删除。

            return l;
        }

        private static Dictionary<string, BossMechanicSpec[]> BuildMechanics()
        {
            var m = new Dictionary<string, BossMechanicSpec[]>(StringComparer.Ordinal);

            // S01 赤血灵鹿：雷电齐射（战场级多落点）——垄断维 Volley
            m["S01"] = new[] { V("S01_volley", 5, ShakeLight) };

            // S02 古树长老：根须地刺（改地形）+ 召根 + 根刺投射（P0 片 3 补招牌远程；m12 改为原版
            // gdking_root_projectile 25 连发直放，见 RootBarrageRules）——垄断维 Obstacle + Summon + Volley。
            // 注：V 的 volleyCount=5 已不被根刺档消费（发数取档内 BurstCount=25）；保留 5 是为了与
            // 「旧 5 发扇射」的历史口径对得上，且 BossMechanicRulesTests 的机制表断言锁在案。
            m["S02"] = new[]
            {
                O("S02_obstacle", DefaultObstacleTtlSeconds),
                // G3（三审）：召根上限吃常量单源（= 每次施放数 15，尘裁决 B1）——不再写第二份字面量 5。
                // 幻影闸 ClampSummonCap(3~5) 仍作用于幻影路径；真单位上限由 SummonUnitCapFor 给召根特例值。
                S("S02_summon", ElderRootSpawnPerCastCount),
                V("S02_volley", 5)
            };

            // S03 邪骨恶灵（m14 原版对齐共四机制）：
            //   召软泥 Summon（m9 真单位 Blob）+ 毒域 Zone（原 §P4 同槽伴生，不动）；
            //   m14 新增：骷髅混合召 Summon（原版 bonemass_spawn = Skeleton/Blob 随机混召，逐只走真单位）
            //   + 毒云 Volley（原版 bonemass_aoe 载体直放，借 S03_A02 只消费 damage 块，见 VanillaAoeCloudRules）。
            // VolleyCount=1：载体只放一片云，落点数语义被载体取代（不沿用「多落点」）。
            m["S03"] = new[]
            {
                S("S03_summon", S03SummonCap),
                Z("S03_zone"),
                S("S03_mixsummon", MixedSummonCap),
                V("S03_aoe", 1)
            };

            // S04 冰霜龙母：飞行（拍翼续航）+ 冰晶弹幕 + 冰锥 + 咆哮——垄断维 Flight + Volley + Obstacle + Shake(咆哮)
            // m14 片 1：槽 4 补原版 dragon_taunt 咆哮（原版 6 招里此前唯一没有对应的一条；演出=音效+动画，无视觉）。
            m["S04"] = new[]
            {
                F("S04_flight"),
                V("S04_volley", 7),
                O("S04_obstacle", DefaultObstacleTtlSeconds),
                Sh(BossRoarRules.DragonRoarKey)
            };

            // S05 亚格鲁斯：火焰新星（原版 aoe_nova 载体直放）+ 火焰光束（原版载体直放）+ 陨石新星（改地形）
            // ——垄断维 Nova + Volley + Obstacle。
            // m14 补槽 1：旧 CSV 绑定 `S05_A06` 火灵熔爆是 mod 程序化一次性范围伤害（与「原版新星」形态近似），
            // 本波换成原版载体（见 VanillaNovaRules）——机制键 `S05_nova`，借用行仍是 `S05_A06`（只消费 damage 块）。
            m["S05"] = new[]
            {
                N("S05_nova", ShakeLight),
                V("S05_volley", 3),
                O("S05_obstacle", DefaultObstacleTtlSeconds, ShakeHeavy)
            };

            // S06 蜂后（m14-s06-queen 补三招）：召虫群 + 酸域（m9）+ 闪烁位移 + 穿刺地面 + 酸液弹幕
            // ——垄断维扩到 Summon + Zone + Volley + Teleport + PierceArea。
            // 为什么现在才补：原版 7 招里「传送 / 穿刺 / 酸液 bursts20」直到本波才有可复用的实现面
            // （传送复用 08 位移四态；穿刺 = 自身扇形 + 原版演出；酸液 = 范式 A 第三棒原版载体直放）。
            // 顺序：既有两条在前（历史断言按序取），三招尾追加。
            m["S06"] = new[]
            {
                S("S06_summon", S06SummonCap),
                Z("S06_zone"),
                // ⚠ 三个新键**必须引用 QueenSkillRules 的常量**（微补片 V2/G4）：键字面量只有一处，
                //   本表散写就等于「机制键单源断链」——改常量时本表不跟，真身槽绑定与机制表就会对不上，
                //   玩家端表现是「按了没反应」。源码锁 QueenWaveWiringLockTests.MechanicKeys_AreSingleSourced 钉住。
                // VolleyCount = 1：**落点数**只有瞄准点一个（酸液的 20 连发来自载体档 BurstCount，不来自本字段，
                // 与光束/根刺同构）。写 20 会撞上 ClampVolleyCount 的 1~7 自洽不变量，
                // 而那个钳制的语义就是「多落点齐射的落点数」，不是弹幕发数。
                V(QueenSkillRules.SpitMechanicKey, 1),
                TP(QueenSkillRules.TeleportMechanicKey),
                PA(QueenSkillRules.PierceMechanicKey)
            };

            // S07 青焰龙王：陨石雨（改地形，召灰烬并入演出，不单列）+ 陨石天降（真身槽 3 传送技，片 4）
            // ——垄断维 Obstacle + MeteorDescent
            m["S07"] = new[]
            {
                O("S07_obstacle", DefaultObstacleTtlSeconds, ShakeHeavy),
                MD("S07_meteor")
            };

            // S08 冰霜之王（m16 S08 立项，FrozenKing_p3 满配 8 招原版对齐）——垄断维 Volley + Summon + PierceArea。
            // 旧表两行（V("S08_volley",1) 冰吐息 / O("S08_obstacle") 冰柱）是 **CSV 原创冰技**的真身槽绑定，
            // 本波按尘裁决「满配 8 招原版对齐」整体退役：冰吐息/冰柱/寒域三个 CSV 原创真身槽绑定去掉，
            // 换 FrozenKing 原版招（旋风/冰刺雨/召触手/拳震/乱舞/冲撞）+ 左右键两招原版对齐。
            // **CSV 行 S08_A01..A09 一字不改**（仍是常态魂技真源，本波只换真身槽绑定）。
            // 顺序 = 真身槽序（右键 → 槽 1..6）；左右键里左键走 CSV 计划（B 绑定，不占机制位）。
            m["S08"] = new[]
            {
                PA(FrozenKingSkillRules.SweepMechanicKey),
                PA(FrozenKingSkillRules.WhirlMechanicKey),
                // VolleyCount = 1：冰刺雨的落点只有瞄准方向一个（20 发来自档内 ShotCount，不来自本字段，
                // 与光束/根刺/酸液同构——写 20 会撞 ClampVolleyCount 的 1~7 自洽不变量）。
                V(FrozenKingSkillRules.SpikeRainMechanicKey, 1),
                // SummonCap 吃常量单源（= 每次施放 9 只，同原版；成组闸 SummonUnitCapFor 给特例值）。
                S(FrozenKingSkillRules.SummonTendrilMechanicKey, FrozenKingTendrilSpawnPerCastCount),
                PA(FrozenKingSkillRules.PunchMechanicKey),
                PA(FrozenKingSkillRules.FlurryMechanicKey),
                PA(FrozenKingSkillRules.RushMechanicKey)
            };

            return m;
        }
    }
}
