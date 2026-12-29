using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillLaunchProjectileRules：第 12 种载荷 `launch_projectile`（近战赋能剑气）的
    // **参数包 + 常量单源**（melee-empower-qi S1 片；纯核心层，零 Unity / BepInEx / Harmony 引用）。
    //
    // 口径切分（spec §8-S1/S2，2026-12-05）：
    //   * S1 只交 schema 面：枚举/wire 名、全局 + per-kind 键白名单、语法层值域、符号键族、
    //     编辑器标签/下拉/落种、预算折入、lint 新码、文档登记节；
    //   * S2 执行端（几何纯函数/子伤害计划/宿主运行时）与 S3 动作映射表（MeleeQiMapRules）均随 legacy 退役批
    //     R3b-2b 留口批删；本文件只剩迁移/分类/计价/lint 面用的词表与常量（运行期零消费）。
    //
    // 本文件职责：参数包（解析/钳制/脏值）+ 常量单源（方向/造型闭集、缺省与帽值）。
    // 几何（ResolveShots）与子计划合成在各自文件里，但它们的**常量值**全部取自本文件/本类——
    // 禁在 S2/S3 各自再造一份字面量。
    //
    // 缺省契约（关键，与 `SkillProjectileExtras` 同范式）：
    //   全键缺省 ⇒ 一把「水平前飞月牙剑气」：direction=auto / speed=20 / distance=12 / min_distance=1.5 /
    //   radius=1.2 / count=8（只在 direction=r 时被消费）/ pierce=1（贯穿）/ pattern=""（按方向自动）/
    //   prefab=""（程序化造型）。全缺省的对象与 <see cref="Default"/> 逐字段等价 ⇒ 既有 11 种 kind
    //   与其定义零影响（本 kind 在基线 505 行里 0 命中，见 spec §6#1）。
    //
    // 脏值方向（spec §3.1.11）：NaN/±Inf/负值/闭集外枚举/非 0-1 的 pierce ⇒ <see cref="SkillLaunchParams.Dirty"/>
    //   = true ⇒ 运行时**拒绝发射该块**（中性）+ 一次性日志。**绝不回落 0/不限**——0 语义下回落就是白送强度。
    //   越界但方向正确（speed=999）⇒ 钳到边界（lint 管红字，运行时管不崩），照 `SkillProjectileExtras` 范式。
    //   `prefab` 白名单外**不算脏值**：运行时回退程序化造型 + 说人话日志（既有 AttachVanillaProjectileVisual 行为）。
    // ============================================================================================

    /// <summary>`launch_projectile` 效果块的参数包（九个键：direction/speed/distance/min_distance/radius/count/pierce/pattern/prefab）。</summary>
    public sealed class SkillLaunchParams
    {
        // ---------------- 键名常量（禁裸字面量第二源，仿 SkillVanillaProjectileCatalog.ParamKey） ----------------

        /// <summary>`direction`：方向码（闭集，大小写敏感）。</summary>
        public const string DirectionKey = "direction";

        /// <summary>`speed`：飞行速度（m/s）。</summary>
        public const string SpeedKey = "speed";

        /// <summary>`distance`：最大射程（米；走完即销毁 = 自然到期，无 lifetime 键）。</summary>
        public const string DistanceKey = "distance";

        /// <summary>`min_distance`：贴脸免判距离（米；0 = 关闭）。</summary>
        public const string MinDistanceKey = "min_distance";

        /// <summary>`radius`：命中半径（米）。</summary>
        public const string RadiusKey = "radius";

        /// <summary>`count`：环形弹数（只有 direction=r 消费；X 是一道剑气、不消费 count）。</summary>
        public const string CountKey = "count";

        /// <summary>`pierce`：贯穿开关（0/1）。</summary>
        public const string PierceKey = "pierce";

        /// <summary>`pattern`：造型覆写（crescent/lance；空 = 按方向自动）。</summary>
        public const string PatternKey = "pattern";

        /// <summary>
        /// `prefab`：原版投射物**模型**引用名。键名单源复用 <see cref="SkillVanillaProjectileCatalog.ParamKey"/>
        /// （与 `delivery_params` 的 `prefab` 同一个键名、同一张值域表，禁第二份词表）。
        /// </summary>
        public const string PrefabKey = SkillVanillaProjectileCatalog.ParamKey;

        // ---------------- 缺省与值域常量（spec §3.1.2 表逐行对应；改值 = 改锁 = 显式拍板） ----------------

        /// <summary>`speed` 缺省（m/s，W01 月牙 speed=20 先例）。</summary>
        public const float DefaultSpeed = 20f;

        /// <summary>`speed` 下限（m/s）：低于 1 的剑气贴在脸上不动，等同于常驻伤害域。</summary>
        public const float MinSpeed = 1f;

        /// <summary>`speed` 上限（m/s）。</summary>
        public const float MaxSpeed = 60f;

        /// <summary>`distance` 缺省（米）。</summary>
        public const float DefaultDistance = 12f;

        /// <summary>`distance` 上限（米）：跑完即销毁 ⇒ 存续上界 = 40/1 = 40 秒（实际缺省 0.6 秒）。</summary>
        public const float MaxDistance = 40f;

        /// <summary>`min_distance` 缺省（米）：贴脸免判圈。</summary>
        public const float DefaultMinDistance = 1.5f;

        /// <summary>`min_distance` 上限（米）：再大就不是「贴脸免判」而是「近战全免」了。</summary>
        public const float MaxMinDistance = 5f;

        /// <summary>`radius` 缺省（米）：比既有月牙缺省 1.8 收紧（剑气是窄波不是大拱环，spec §9-R10 可推翻）。</summary>
        public const float DefaultRadius = 1.2f;

        /// <summary>
        /// `radius` 上限（米）：**复用**投送域命中半径上限 <see cref="SkillProjectileExtras.MaxHitRadius"/>
        /// （12 米）——同一个「判定球多大算离谱」的判断，禁在两边各写一份数字。
        /// </summary>
        public const float MaxRadius = SkillProjectileExtras.MaxHitRadius;

        /// <summary>`count` 缺省（发）：环形剑气数量。</summary>
        public const int DefaultRingCount = 8;

        /// <summary>`count` 下限（发）：0 发 = 配了等于没配，语法层直接拒。</summary>
        public const int MinRingCount = 1;

        /// <summary>`count` 上限（发）：单次命中最多 16 发环形剑气。</summary>
        public const int MaxRingCount = 16;

        /// <summary>`pierce` 缺省（1 = 贯穿多敌）：剑气默认不因命中而消失。</summary>
        public const bool DefaultPierce = true;

        /// <summary>
        /// 单次**命中事件**（一次 Damage Postfix 调用）内的 launch 总发射数帽（spec §3.1.7 限流闸）。
        /// 超出部分按 (Order, SkillId) 确定性顺序跳过 + 一次性警告（扣次已发生，如实登记）。
        /// 帽值可推翻（spec §9-R10），改值 = 改本常量 = 改锁。
        /// <para>帽额 = **发射次数**，不是弹体数：普通方向一个弹体占 1 额，环形 `R` 一整道环只占 1 额
        /// （`count` 个弹体是同一发的形状；判据 = 原 `SkillQiGeometryRules.CapCostOfShot`，运行期随 R3b-2b 删，
        /// 2026-12-05 端内实证后尘拍板）。</para>
        /// </summary>
        public const int MaxLaunchesPerHit = 4;

        // ---------------- 方向码（spec §3.2.1：内部常量大写，wire 小写映射单源） ----------------
        // 几何（ResolveShots）归 S2 片，本片只钉常量与闭集——S2/S3 不许另写一份字母表。

        /// <summary>跟随动作（按映射表解析；映射表归 S3，S2 期兜底 H）。</summary>
        public const string DirectionAuto = "auto";

        /// <summary>水平横斩（弧带侧立、滚转 90° ⇒ 从玩家看一条横线）。</summary>
        public const string DirectionH = "h";

        /// <summary>垂直竖劈（滚转 0° 侧立基态 ⇒ 竖线）。</summary>
        public const string DirectionV = "v";

        /// <summary>斜（`\`）（滚转 −45°，符号以视觉验收片实机定稿）。</summary>
        public const string DirectionD = "d";

        /// <summary>斜（`/`）（滚转 +45°，与 D 反号）。</summary>
        public const string DirectionU = "u";

        /// <summary>直刺（forward = 水平前向；枪尖网格）。2026-12-05 晚尘拍板：不吃视线/俯仰。</summary>
        public const string DirectionT = "t";

        /// <summary>环形扩散（以玩家为心 360° 均分 count 发，各发按 V 基态）。</summary>
        public const string DirectionR = "r";

        /// <summary>交叉（一道剑气：单弹体双网格；spec §9-R2 12-05 晚修正，不消费 count）。</summary>
        public const string DirectionX = "x";

        /// <summary>
        /// `direction` 闭集（大小写敏感，顺序 = 文档/下拉顺序）。
        /// `x` 入闭集的依据是 spec §9-R2「✅ 已拍板 2026-12-05：X 码入闭集（第 7 项）」——
        /// spec §3.1.2 表格里「`x` 暂不入闭集」是 R2 拍板前的旧行文（施工读取时以 §9-R2 为准，已登记偏差）。
        /// </summary>
        public static readonly IReadOnlyList<string> DirectionWireNames = new[]
        {
            DirectionAuto, DirectionH, DirectionV, DirectionD, DirectionU, DirectionT, DirectionR, DirectionX
        };

        /// <summary>`direction` 合法值人话清单（lint/语法层报错文案单源）。</summary>
        public static readonly string DirectionWireList = string.Join(", ", DirectionWireNames);

        /// <summary>`pattern` 缺省（空串 = 按方向自动：H/V/D/U/R/X→月牙网格，T→枪尖网格）。</summary>
        public const string PatternAuto = "";

        /// <summary>`pattern=crescent`：强制月牙弧带网格。</summary>
        public const string PatternCrescent = "crescent";

        /// <summary>`pattern=lance`：强制枪尖网格。</summary>
        public const string PatternLance = "lance";

        /// <summary>`pattern` 显式值闭集（空串 = 不写 ⇒ 按方向自动，故不在表内）。</summary>
        public static readonly IReadOnlyList<string> PatternWireNames = new[] { PatternCrescent, PatternLance };

        /// <summary>`pattern` 合法值人话清单（lint/语法层报错文案单源）。</summary>
        public static readonly string PatternWireList = string.Join(", ", PatternWireNames);

        // ---------------- 实例字段 ----------------

        /// <summary>方向码（归一后小写；闭集外/脏值 ⇒ 原样保留原文供日志，且 <see cref="Dirty"/>=true）。</summary>
        public readonly string Direction;

        /// <summary>飞行速度（m/s，已钳到 [MinSpeed, MaxSpeed]）。</summary>
        public readonly float Speed;

        /// <summary>最大射程（米，已钳到 (0, MaxDistance]）。</summary>
        public readonly float Distance;

        /// <summary>贴脸免判距离（米，已钳到 [0, MaxMinDistance]；0 = 关闭）。</summary>
        public readonly float MinDistance;

        /// <summary>命中半径（米，已钳到 (0, MaxRadius]）。</summary>
        public readonly float Radius;

        /// <summary>环形弹数（已钳到 [MinRingCount, MaxRingCount]；只在 r 被消费）。</summary>
        public readonly int Count;

        /// <summary>贯穿（命中不销毁，逐目标去重）。</summary>
        public readonly bool Pierce;

        /// <summary>造型覆写（""=按方向自动 / "crescent" / "lance"）。</summary>
        public readonly string Pattern;

        /// <summary>白名单命中的原版投射物 prefab 名；"" = 程序化造型。</summary>
        public readonly string Prefab;

        /// <summary>`prefab` 的原始输入（未命中也留着，供说人话日志用）；"" = 没写这个键。</summary>
        public readonly string PrefabRaw;

        /// <summary>
        /// 脏值标记（NaN/±Inf/负值/闭集外枚举/非 0-1 的 pierce/非整数 count）⇒ 运行时**拒绝发射该块**。
        /// 中性方向：宁可这一发没有剑气，也不回落「0 = 不限」白送强度（spec §3.1.11）。
        /// </summary>
        public readonly bool Dirty;

        private SkillLaunchParams(
            string direction,
            float speed,
            float distance,
            float minDistance,
            float radius,
            int count,
            bool pierce,
            string pattern,
            string prefab,
            string prefabRaw,
            bool dirty)
        {
            Direction = direction ?? DirectionAuto;
            Speed = speed;
            Distance = distance;
            MinDistance = minDistance;
            Radius = radius;
            Count = count;
            Pierce = pierce;
            Pattern = pattern ?? "";
            Prefab = prefab ?? "";
            PrefabRaw = prefabRaw ?? "";
            Dirty = dirty;
        }

        /// <summary>缺省态（= 全键缺省契约：一把水平前飞月牙剑气）。</summary>
        public static readonly SkillLaunchParams Default = new SkillLaunchParams(
            DirectionAuto, DefaultSpeed, DefaultDistance, DefaultMinDistance, DefaultRadius,
            DefaultRingCount, DefaultPierce, PatternAuto, "", "", false);

        /// <summary>是否为缺省态（运行时可直接当「什么都不用改」的判据）。</summary>
        public bool IsDefault
        {
            get
            {
                return string.Equals(Direction, DirectionAuto, StringComparison.Ordinal)
                       && Speed == DefaultSpeed && Distance == DefaultDistance
                       && MinDistance == DefaultMinDistance && Radius == DefaultRadius
                       && Count == DefaultRingCount && Pierce == DefaultPierce
                       && Pattern.Length == 0 && Prefab.Length == 0 && !Dirty;
            }
        }

        /// <summary>`count` 是否会被本方向码消费（**只有环形 r**；X = 单弹体双网格，不消费 count）。</summary>
        public bool ConsumesCount
        {
            get
            {
                return string.Equals(Direction, DirectionR, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// 预算折入用的「弹数」（spec §6#11 / §9-R11：按自带伤害参数计分，**不乘赋能窗口次数**；
        /// count 只在 r 被消费 ⇒ 其它方向（含 x）恒按 1 发折算）。
        /// </summary>
        public int BudgetShotCount { get { return ConsumesCount ? Count : 1; } }

        /// <summary>`prefab` 写了但不在白名单（运行时据此打一次说人话日志后回退程序化造型）。</summary>
        public bool HasRejectedPrefab { get { return PrefabRaw.Length > 0 && Prefab.Length == 0; } }

        /// <summary>
        /// 从 payload 参数原文解析（<see cref="SkillParamMap"/> 入口，与其它 Core 参数包同签名）。
        /// 不做严格语法校验（值合法与否归语法层/lint），只保证：越界钳边界、脏值打 <see cref="Dirty"/>、缺省取契约值。
        /// </summary>
        public static SkillLaunchParams Parse(SkillParamMap raw)
        {
            if (raw == null || raw.IsEmpty) return Default;
            bool dirty = false;

            string directionRaw = raw.GetRaw(DirectionKey);
            string direction = DirectionAuto;
            if (!string.IsNullOrEmpty(directionRaw))
            {
                string trimmed = directionRaw.Trim();
                string normalized;
                if (SkillLaunchProjectileRules.TryParseDirection(trimmed, out normalized))
                {
                    direction = normalized;
                }
                else
                {
                    // 闭集外：原样留着进日志，但标记脏值（运行时拒发射）
                    direction = trimmed;
                    dirty = true;
                }
            }

            float speed = ReadClamped(raw, SpeedKey, DefaultSpeed, MinSpeed, MaxSpeed, true, ref dirty);
            float distance = ReadClamped(raw, DistanceKey, DefaultDistance, 0f, MaxDistance, false, ref dirty);
            float minDistance = ReadClamped(raw, MinDistanceKey, DefaultMinDistance, 0f, MaxMinDistance, true, ref dirty);
            float radius = ReadClamped(raw, RadiusKey, DefaultRadius, 0f, MaxRadius, false, ref dirty);
            int count = ReadCount(raw, ref dirty);
            bool pierce = ReadPierce(raw, ref dirty);

            string patternRaw = raw.GetRaw(PatternKey);
            string pattern = PatternAuto;
            if (!string.IsNullOrEmpty(patternRaw))
            {
                string trimmedPattern = patternRaw.Trim();
                string normalizedPattern;
                if (SkillLaunchProjectileRules.TryParsePattern(trimmedPattern, out normalizedPattern))
                {
                    pattern = normalizedPattern;
                }
                else
                {
                    pattern = trimmedPattern;
                    dirty = true;
                }
            }

            string prefabRaw = raw.GetRaw(PrefabKey) ?? "";
            string prefabName;
            // 只认「可写入形式」（小写标识符 + 白名单），与校验层/CSV/lint 同一口径；
            // 空串 = 未设 = 自制造型（不报、不红、也不算脏值）
            bool whitelisted = SkillParamRules.TryResolveWritablePrefab(prefabRaw, out prefabName);

            return new SkillLaunchParams(
                direction, speed, distance, minDistance, radius, count, pierce,
                pattern, whitelisted ? prefabName : "", prefabRaw, dirty);
        }

        /// <summary>字典入口（payload 的 `Params` 就是 <see cref="Dictionary{TKey,TValue}"/>，省掉调用点包一层）。</summary>
        public static SkillLaunchParams Parse(Dictionary<string, string> raw)
        {
            if (raw == null) return Default;
            return Parse(SkillParamMap.FromDictionary(raw, ""));
        }

        /// <summary>
        /// 数值键读取单点：缺省/空串 ⇒ fallback；非数字 ⇒ 脏值 + fallback；负值 ⇒ 脏值（**不**钳到 0）；
        /// 正向越界 ⇒ 钳到边界。`minInclusive=false` 表示该键的最小合法值是「严格大于 min」（0 非法）。
        /// </summary>
        private static float ReadClamped(SkillParamMap map, string key, float fallback, float min, float max, bool minInclusive, ref bool dirty)
        {
            if (!map.Has(key)) return fallback;
            string rawText = map.GetRaw(key);
            if (rawText == null || rawText.Trim().Length == 0) return fallback;
            float value;
            if (!map.TryGetFloat(key, out value))
            {
                dirty = true;   // 非数字 / NaN / ±Inf（TryParseNumber 已把后两者判为失败）
                return fallback;
            }
            if (value < 0f)
            {
                dirty = true;   // 负值一律脏：绝不回落「0 = 不限」白送强度
                return fallback;
            }
            if (!minInclusive && value <= min)
            {
                dirty = true;   // 0 对 speed/distance/radius 无意义（原地产出/永不落地）
                return fallback;
            }
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>整数键读取（count）：非整数 / 非正 / 负值 ⇒ 脏值 + 缺省；越界钳到 [MinRingCount, MaxRingCount]。</summary>
        private static int ReadCount(SkillParamMap map, ref bool dirty)
        {
            if (!map.Has(CountKey)) return DefaultRingCount;
            string rawText = map.GetRaw(CountKey);
            if (rawText == null || rawText.Trim().Length == 0) return DefaultRingCount;
            float value;
            if (!map.TryGetFloat(CountKey, out value))
            {
                dirty = true;
                return DefaultRingCount;
            }
            if (value < 0f || value != (float)Math.Floor(value))
            {
                dirty = true;
                return DefaultRingCount;
            }
            int rounded = (int)value;
            if (rounded < MinRingCount)
            {
                dirty = true;   // 0 发 = 配了等于没配 ⇒ 脏值（不钳到 1：那是替作者编值）
                return DefaultRingCount;
            }
            if (rounded > MaxRingCount) return MaxRingCount;
            return rounded;
        }

        /// <summary>0/1 开关读取（pierce）：缺省 = 贯穿；非 0/1 ⇒ 脏值（取值文案由 lint 红负责）。</summary>
        private static bool ReadPierce(SkillParamMap map, ref bool dirty)
        {
            if (!map.Has(PierceKey)) return DefaultPierce;
            string rawText = map.GetRaw(PierceKey);
            if (rawText == null || rawText.Trim().Length == 0) return DefaultPierce;
            string v = rawText.Trim();
            if (v == "0") return false;
            if (v == "1") return true;
            dirty = true;
            return DefaultPierce;
        }
    }

    /// <summary>
    /// `launch_projectile` 的**闭集词表与常量判定单源**（语法层值域 / lint 红 / 编辑器下拉 / 运行时参数包
    /// 五处只许调这里，禁在别处再写一份字母表或帽值）。
    /// 几何纯函数（`SkillQiGeometryRules.ResolveShots`）与动作映射表（原 `MeleeQiMapRules`）归运行时侧，
    /// 两者均随 R3b-2b 删；本文件只保留迁移/分类/计价/lint 面需要的常量。
    /// </summary>
    public static class SkillLaunchProjectileRules
    {
        /// <summary>`direction=auto`：按动作映射表解析（映射表归 S3；S2 期兜底 <see cref="FallbackDirection"/>）。</summary>
        public const string DirectionAuto = SkillLaunchParams.DirectionAuto;

        /// <summary>方向码闭集（引用参数包常量，禁第二份字母表）。</summary>
        public static IReadOnlyList<string> DirectionWireNames { get { return SkillLaunchParams.DirectionWireNames; } }

        /// <summary>`direction` 合法值人话清单（报错文案单源）。</summary>
        public static string DirectionWireList { get { return SkillLaunchParams.DirectionWireList; } }

        /// <summary>`pattern` 显式值闭集（crescent / lance）；空串 = 按方向自动。</summary>
        public static IReadOnlyList<string> PatternWireNames { get { return SkillLaunchParams.PatternWireNames; } }

        /// <summary>`pattern` 合法值人话清单。</summary>
        public static string PatternWireList { get { return SkillLaunchParams.PatternWireList; } }

        /// <summary>
        /// 动作事实缺失 / 映射无匹配时的兜底方向码（spec §3.2.6：兜底 H 水平前飞，不拒发射）。
        /// 原 S3 映射表（`MeleeQiMapRules.FallbackCode`，随 R3b-2b 删）曾与本常量对齐；现仅作词表常量保留。
        /// </summary>
        public const string FallbackDirection = SkillLaunchParams.DirectionH;

        /// <summary>`direction` 是否为「消费 count」的那个码（只有 r）——lint 红 `launch_count_not_consumed` 判据单源。</summary>
        public static bool IsCountConsumingDirection(string direction)
        {
            return string.Equals(direction, SkillLaunchParams.DirectionR, StringComparison.Ordinal);
        }

        /// <summary>
        /// 解析 `direction` 值（**大小写敏感**闭集，首尾空白容忍）：合法返回 true 并给出归一后的小写值。
        /// 空串/null 一律 false（缺省 = auto 由调用点决定，本函数只判「写了个合法码吗」）。
        /// </summary>
        public static bool TryParseDirection(string raw, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            for (int i = 0; i < SkillLaunchParams.DirectionWireNames.Count; i++)
            {
                if (string.Equals(SkillLaunchParams.DirectionWireNames[i], v, StringComparison.Ordinal))
                {
                    normalized = v;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 解析 `pattern` 值（**大小写敏感**闭集 crescent/lance）：合法返回 true 并给出归一值。
        /// 空串/null 一律 false（空 = 按方向自动，属合法缺省，由调用点放行）。
        /// </summary>
        public static bool TryParsePattern(string raw, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string v = raw.Trim();
            for (int i = 0; i < SkillLaunchParams.PatternWireNames.Count; i++)
            {
                if (string.Equals(SkillLaunchParams.PatternWireNames[i], v, StringComparison.Ordinal))
                {
                    normalized = v;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 预算折入的弹数（spec §6#11 / §9-R11）：count 只被 r 消费 ⇒ 其余方向（含 x）恒 1 发。
        /// 脏值 ⇒ 1（运行时也不发射，按发折算不虚高）。
        /// </summary>
        public static int BudgetShotCount(SkillParamMap raw)
        {
            SkillLaunchParams p = SkillLaunchParams.Parse(raw);
            return p.Dirty ? 1 : p.BudgetShotCount;
        }

        /// <summary>字典重载（预算/编辑器调用点直接给 `payload.Params`）。</summary>
        public static int BudgetShotCount(Dictionary<string, string> raw)
        {
            SkillLaunchParams p = SkillLaunchParams.Parse(raw);
            return p.Dirty ? 1 : p.BudgetShotCount;
        }
    }
}
