using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // ============================================================================================
    // SkillProjectileExtras：`projectile` 投送形态的弹道参数包（M8-07 单，G7 垂直下落 + G8 武器尺寸）。
    // 纯核心层：零 Unity / BepInEx / Harmony 引用，只做「delivery_params 原文 → 已钳制的弹道语义」。
    //
    // 为什么从这里读、而不是给 DeliveryPlan 加字段：DeliveryPlan（src/Core/SkillPrimitivePlan.cs）是 06 单
    // 的在建文件，07 单不碰它；DeliveryPlan.RawParams 本就为「扩展钩子解析补充参数」保留原文
    // （译注见 SkillPrimitivePlan.cs:130），所以 07 的八个键全部在这一层二次解析。
    //
    // **缺省契约（关键）**：八个键全缺省 ⇒ 本对象与 <see cref="Default"/> 逐字段等价 ⇒ 弹道行为与 07 之前
    // 一模一样（505 行基线 + W01/W02 两个引导技 + 既有投射物技零变化）。所有哨兵值都按「未设」处理：
    //   * hit_radius=0    → 未设哨兵，回退旧默认命中半径（1.3/1.8 × 目标倍率），绝不当 0 半径实算
    //   * spawn_height=0  → 未设，fall 模式下回落到 <see cref="DefaultFallHeight"/>，否则不抬高
    //   * weapon_scale=1  → 原尺寸
    //   * 其余 0          → 该能力关闭（旧直线弹道）
    // R4-b/C28 追加 `weapon_prefab`（原版武器造型，值域 SkillVanillaWeaponCatalog）：空串 = 不指定，
    // 仍然走「手持武器 → 武魂兜底 → 程序化轮廓」旧链路，故也是「缺省 = 旧行为」。
    //
    // W2b-7/B9：`lifetime` 值域扩成「数值秒 | whileChanneling」（本波唯一 JSON 形态变化 = 换包边界在案）。
    //   * 语义：实体存续绑施法者引导窗口 —— 引导结束/打断即到期；生成瞬间无引导则回落该形态数值缺省（不永生）。
    //   * 与 Lifetime **互斥**：枚举 token 时 Lifetime 恒 0（同一条 JSON 里不可能既写数值又写 token）；
    //     运行时消费方先看 <see cref="WhileChanneling"/>，为 false 时旧数值路径逐位不变。
    //   * 消费形态：projectile + persistent_zone + dash_move:portal（三形态，见
    //     SkillParamRules.IsDeliveryKeyConsumedByShape）；召唤物**不接**（存续走 payload duration 域）。
    // ============================================================================================

    /// <summary>`projectile` 弹道参数包（八个键 + 原版造型名 + 原版武器造型名 + 引导存续）的解析结果。</summary>
    public sealed class SkillProjectileExtras
    {
        // ---------------- 钳制边界（越界一律压到边界，不报错：lint 管红字，运行时管不崩） ----------------
        /// <summary>`spawn_height` 上限（米）：比 40m 更高的天降已经看不到起手动作，纯属穿云。</summary>
        public const float MaxSpawnHeight = 40f;
        /// <summary>`fall=1` 且没写 `spawn_height` 时的默认出生高度（米，约 6 层楼，落点仍在视野内）。</summary>
        public const float DefaultFallHeight = 18f;
        /// <summary>`gravity` 上限（m/s²，地球 9.8 的两倍多，再高就成激光下折）。</summary>
        /// <summary>`homing` 转向速率上限（度/秒；720 已是瞬间贴脸，再高等于锁定不可躲）。</summary>
        public const float MaxHomingDegPerSec = 720f;
        /// <summary>
        /// `homing` 追踪目标的搜索半径（米；单源）：技能弹道（`DdPrimitiveProjectile.SteerTowardNearestEnemy`）
        /// 与瞄准型赋能的原版弹道追踪（`DdProjectileHoming`）共用同一个半径，禁各写一份。
        /// </summary>
        public const float HomingSearchRadius = 32f;
        /// <summary>
        /// `lifetime` 存续时间上限（秒）。W2b-7/B9：`whileChanneling` 绑定态也吃这顶帽子
        /// （生成瞬间的有限上界 = 本常量，见 <see cref="SkillChannelLifetimeRules.BoundSeconds"/>），
        /// 与预算折算的保守帽同一顶 ⇒ 引导窗口再长也不会凭空多出无限存续。
        /// </summary>
        public const float MaxLifetime = 30f;
        /// <summary>`hit_radius` 上限（米）：超过 12m 的判定球会把整片怪都算成擦到。</summary>
        public const float MaxHitRadius = 12f;
        /// <summary>`weapon_scale` 下限 / 上限（倍）。</summary>
        public const float MinWeaponScale = 0.5f;
        public const float MaxWeaponScale = 3f;

        /// <summary>
        /// `lifetime` 的枚举取值（小写驼峰，与既有枚举键 `whileChanneling` 写法一致）。
        /// 值域单源 = <see cref="IsWhileChannelingToken"/>（大小写不敏感），语法层
        /// <see cref="SkillParamRules.TryParseEnumParamValue"/> 与本类解析共用它，禁再写字面量副本。
        /// </summary>
        public const string WhileChannelingToken = "whileChanneling";

        /// <summary>`spawn_height`：出生高度（米）；0 = 未设（fall 模式回落默认，否则不抬高）。</summary>
        public readonly float SpawnHeight;
        /// <summary>`fall`：垂直下落模式（非 0 即开）。</summary>
        public readonly bool Fall;
        /// <summary>
        /// `lifetime=whileChanneling`：存续绑施法者引导窗口（W2b-7/B9，zone/portal 侧仍在用）。
        /// </summary>
        public readonly bool WhileChanneling;
        /// <summary>`hit_radius`：命中半径（米）；0 = 未设哨兵 → 回退旧默认命中半径。</summary>
        public readonly float HitRadius;
        /// <summary>`weapon_scale`：武器模型/原版造型尺寸倍率；1 = 原尺寸（旧行为）。</summary>
        public readonly float WeaponScale;
        /// <summary>`prefab`：白名单命中的原版投射物 prefab 名；"" = 自造造型（旧行为）。</summary>
        public readonly string Prefab;
        /// <summary>`prefab` 的原始输入（未命中也留着，供说人话日志用）；"" = 没写这个键。</summary>
        public readonly string PrefabRaw;
        /// <summary>`weapon_prefab`：白名单命中的原版**武器** prefab 名；"" = 不指定（走手持/武魂兜底旧链路）。</summary>
        public readonly string WeaponPrefab;
        /// <summary>`weapon_prefab` 的原始输入（未命中也留着，供说人话日志用）；"" = 没写这个键。</summary>
        public readonly string WeaponPrefabRaw;

        private SkillProjectileExtras(
            float spawnHeight,
            bool fall,
            bool whileChanneling,
            float hitRadius,
            float weaponScale,
            string prefab,
            string prefabRaw,
            string weaponPrefab,
            string weaponPrefabRaw)
        {
            SpawnHeight = spawnHeight;
            Fall = fall;
            WhileChanneling = whileChanneling;
            HitRadius = hitRadius;
            WeaponScale = weaponScale;
            Prefab = prefab ?? "";
            PrefabRaw = prefabRaw ?? "";
            WeaponPrefab = weaponPrefab ?? "";
            WeaponPrefabRaw = weaponPrefabRaw ?? "";
        }

        /// <summary>缺省态（= 07 之前的旧行为）。运行时可以直接拿它当「什么都不用改」的判据。</summary>
        public static readonly SkillProjectileExtras Default = new SkillProjectileExtras(
            0f, false, false, 0f, 1f, "", "", "", "");

        /// <summary>
        /// 原版造型挂在弹道下的子节点名（单源常量：接入处建节点、销毁处找节点、测试锁名字全走这里）。
        /// </summary>
        public const string VanillaVisualHolderName = "vanilla_visual";

        /// <summary>
        /// `weapon_scale` 的**唯一**收口（refine#2 P1）：NaN/非正 → 1（未设 = 原尺寸），其余钳到 0.5~3。
        /// <see cref="Parse"/> 与表现层（SkillProjectiles 的武器模型 / 原版造型根节点）都只走这一处，
        /// 禁止再写第二套钳制/NaN 口径。
        /// </summary>
        public static float ResolveWeaponScale(float weaponScale)
        {
            if (float.IsNaN(weaponScale) || weaponScale <= 0f) return 1f;
            return Clamp(weaponScale, MinWeaponScale, MaxWeaponScale);
        }

        /// <summary>是否为缺省态（无任何 07 参数生效）。</summary>
        public bool IsDefault
        {
            get
            {
                return SpawnHeight == 0f && !Fall && !WhileChanneling && HitRadius == 0f && WeaponScale == 1f
                       && string.IsNullOrEmpty(Prefab) && string.IsNullOrEmpty(WeaponPrefab);
            }
        }

        /// <summary>是否有显式命中半径（`hit_radius` 非 0 哨兵）。</summary>
        public bool HasHitRadiusOverride { get { return HitRadius > 0f; } }

        /// <summary>实际出生高度：fall 模式没写 spawn_height 时用 <see cref="DefaultFallHeight"/>。</summary>
        public float EffectiveSpawnHeight
        {
            get
            {
                if (Fall && SpawnHeight <= 0f) return DefaultFallHeight;
                return SpawnHeight;
            }
        }

        /// <summary>是否声明了原版造型（已在白名单内）。</summary>
        public bool HasPrefab { get { return !string.IsNullOrEmpty(Prefab); } }

        /// <summary>是否声明了原版武器造型（已在白名单内）。</summary>
        public bool HasWeaponPrefab { get { return !string.IsNullOrEmpty(WeaponPrefab); } }

        /// <summary>
        /// `lifetime` 的枚举取值判定**单源**（大小写不敏感，前后空白容忍）：运行时解析
        /// （<see cref="Parse"/> / <see cref="DeclaresWhileChannelingLifetime"/>）与语法层值域校验
        /// （<see cref="SkillParamRules.TryParseEnumParamValue"/>）都只调这一处。
        /// 空串 / 纯数字 / 词表外值一律 false（**不**在这里抛错：脏值报红归语法层与 lint）。
        /// </summary>
        public static bool IsWhileChannelingToken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            return string.Equals(raw.Trim(), WhileChannelingToken, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 轻量入口：`delivery_params` 原文是否声明了 `lifetime=whileChanneling`。
        /// 给**不解析整包弹道参数**的形态用（`persistent_zone` / `dash_move:portal`：它们只关心这一个值），
        /// 容错扫描与 <see cref="Parse"/> 同一份（<see cref="ParseTolerant"/>），`prefab=` 之类空值键不拖垮整串。
        /// </summary>
        public static bool DeclaresWhileChannelingLifetime(string rawParams)
        {
            if (string.IsNullOrEmpty(rawParams) || rawParams.Trim().Length == 0) return false;
            SkillParamMap map = ParseTolerant(rawParams);
            if (map.IsEmpty) return false;
            return IsWhileChannelingToken(map.GetRaw(KeyLifetime));
        }

        /// <summary>
        /// 从 `delivery_params` 原文解析。运行时不走严格语法校验（值合不合法由 lint/校验层管），
        /// 但必须能容忍落种写入的**空值键**：编辑器会写 `prefab=`（空 = 未设哨兵，照 hit_radius=0 范例），
        /// 若用严格的 SkillParamSyntax.TryParseParamMap，整串会被判非法 → 八个键全部静默回默认（refine#4 P0）。
        /// 所以这里逐对容错扫描：空值/脏对跳过，其余键正常生效，**一个空值不拖垮整串**。
        ///
        /// W2b-7/B9：`lifetime` 的解析顺序 = **枚举 token 优先识别、数字路径原样**（写 5 就是 5 秒、写
        /// `whileChanneling` 就是绑引导），互斥保证 `WhileChanneling=true` 时 `Lifetime` 恒 0。
        /// 词表外的非数字（如 `lifetime=abc`）⇒ 两个字段都取缺省（0/false），由语法层与 lint 报红
        /// （**不**在这里静默当成 whileChanneling，也**不**产出 NaN）。
        /// </summary>
        public static SkillProjectileExtras Parse(string rawParams)
        {
            if (string.IsNullOrEmpty(rawParams) || rawParams.Trim().Length == 0) return Default;

            SkillParamMap map = ParseTolerant(rawParams);
            if (map.IsEmpty) return Default;
            float spawnHeight = Clamp(map.GetFloat(KeySpawnHeight, 0f), 0f, MaxSpawnHeight);
            bool fall = Math.Abs(map.GetFloat(KeyFall, 0f)) > 0.0001f;
            // 退役批 R3a：`gravity` / `homing` / `bounce` / 数值 `lifetime` 四键机制已删
            // （不使用 pile：v4 0 行、零消费）。`lifetime=whileChanneling` token 仍归 zone/portal 侧消费。
            bool whileChanneling = IsWhileChannelingToken(map.GetRaw(KeyLifetime));
            float hitRadius = Clamp(map.GetFloat(KeyHitRadius, 0f), 0f, MaxHitRadius);

            // weapon_scale：没写过 1 也不奇怪；写了 0/负数视为「没设」——统一交给单源收口
            float weaponScale = ResolveWeaponScale(map.Has(KeyWeaponScale) ? map.GetFloat(KeyWeaponScale, 1f) : 1f);

            string prefabRaw = map.GetRaw(SkillVanillaProjectileCatalog.ParamKey) ?? "";
            string prefabName;
            // 只认「可写入形式」（全小写标识符 + 白名单），与校验层/CSV/lint 同一口径；
            // 空串 = 未设 = 自制造型（不报、不红）
            bool whitelisted = SkillParamRules.TryResolveWritablePrefab(prefabRaw, out prefabName);

            // R4-b/C28：`weapon_prefab` 与 `prefab` 同口径解析（值域另一张表 = SkillVanillaWeaponCatalog）；
            // 空串 = 不指定武器造型（旧链路：手持武器 → 武魂兜底 → 程序化轮廓）
            string weaponRaw = map.GetRaw(SkillVanillaWeaponCatalog.ParamKey) ?? "";
            string weaponName;
            bool weaponWhitelisted = SkillParamRules.TryResolveWritableWeaponPrefab(weaponRaw, out weaponName);

            return new SkillProjectileExtras(
                spawnHeight,
                fall,
                whileChanneling,
                hitRadius,
                weaponScale,
                whitelisted ? prefabName : "",
                prefabRaw,
                weaponWhitelisted ? weaponName : "",
                weaponRaw);
        }

        /// <summary>`prefab` 写了但不在白名单（运行时据此打一次说人话日志后回退自造造型）。</summary>
        public bool HasRejectedPrefab
        {
            get { return !string.IsNullOrEmpty(PrefabRaw) && !HasPrefab; }
        }

        /// <summary>`weapon_prefab` 写了但不在白名单（运行时据此打一次说人话日志后回退旧造型链路）。</summary>
        public bool HasRejectedWeaponPrefab
        {
            get { return !string.IsNullOrEmpty(WeaponPrefabRaw) && !HasWeaponPrefab; }
        }

        // ---------------- 键名常量（与 SkillParamRules.DeliveryParamKeys 白名单逐字一致） ----------------
        public const string KeySpawnHeight = "spawn_height";
        public const string KeyFall = "fall";
        public const string KeyLifetime = "lifetime";
        public const string KeyHitRadius = "hit_radius";
        public const string KeyWeaponScale = "weapon_scale";
        /// <summary>`weapon_prefab`（R4-b/C28，原版武器造型；值域单源 <see cref="SkillVanillaWeaponCatalog"/>）。</summary>
        public const string KeyWeaponPrefab = SkillVanillaWeaponCatalog.ParamKey;

        /// <summary>
        /// 容错参数扫描：`k=v;k=v`，空值或无等号的脏对直接跳过（= 未设）。
        /// 与 <see cref="SkillParamSyntax.TryParseParamMap"/> 的区别就在这里：严格版把空值当语法错，
        /// 而落种会写 `prefab=`（空 = 未设哨兵），严格版会让整串作废。
        /// </summary>
        private static SkillParamMap ParseTolerant(string rawParams)
        {
            var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
            string[] parts = rawParams.Split(SkillParamSyntax.PairSeparator);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq).Trim();
                string value = part.Substring(eq + 1).Trim();
                if (key.Length == 0 || value.Length == 0) continue;   // 空值 = 未设，不影响其它键
                pairs[key] = value;
            }
            return pairs.Count == 0 ? SkillParamMap.Empty : SkillParamMap.FromDictionary(pairs, rawParams);
        }

        private static float Clamp(float v, float min, float max)
        {
            if (float.IsNaN(v)) return min;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    /// <summary>
    /// W2b-7/B9（`lifetime: whileChanneling`）引导窗口绑定判据**单源**：
    /// 三种实体形态（`projectile` / `persistent_zone` / `dash_move:portal`）在生成时问一次
    /// <see cref="BoundSeconds"/>、之后每帧问一次 <see cref="ExpiredByChannel"/> —— 禁止各写一份
    /// 「引导没了就到期」的判定（同语义两处各写 = 三大断环根因）。
    /// 纯核心层：时间轴、Unity、实体引用都不进本类，真值表可在 xUnit 直测。
    /// </summary>
    public static class SkillChannelLifetimeRules
    {
        /// <summary>
        /// 实体是否应因「引导窗口关闭」立刻到期。
        /// 只有**声明了 whileChanneling 且生成时真绑上了窗口**（<paramref name="boundToChannel"/> = true）
        /// 的实体才受本判据管：生成时无引导的实体已在 <see cref="BoundSeconds"/> 回落成数值缺省，
        /// 此后永不被本判据杀（照旧走自己的 TTL）。
        /// </summary>
        public static bool ExpiredByChannel(bool boundToChannel, bool channelActive)
        {
            return boundToChannel && !channelActive;
        }

        /// <summary>
        /// 生成瞬间的存续上限（秒）单源。三条分支都给出**有限值**（防「无引导可绑 ⇒ 永生」）：
        /// <list type="bullet">
        /// <item>绑定态（whileChanneling 且生成时有活跃引导）⇒ <see cref="SkillProjectileExtras.MaxLifetime"/>
        ///   保守帽（与预算折算同一顶帽；引导本身另有 MaxChannelSeconds 钳制，正常远早于帽子由
        ///   <see cref="ExpiredByChannel"/> 收掉）；</item>
        /// <item>显式数值 lifetime（&gt;0）⇒ 原值**逐位不变**（07 旧口径，`Time.time + value` 同一表达式）；</item>
        /// <item>否则 ⇒ 该形态既有缺省（projectile = 射程/速度 + 0.35s；zone = duration；portal = 默认 30s）。</item>
        /// </list>
        /// </summary>
        public static float BoundSeconds(bool boundToChannel, float numericSeconds, float fallbackSeconds)
        {
            if (boundToChannel) return SkillProjectileExtras.MaxLifetime;
            // 非有限值（NaN/Infinity）一律不当「有效数值」：Infinity 直透上去会让实体永不进期（本函数存在的意义就是防这个）
            if (!float.IsNaN(numericSeconds) && !float.IsInfinity(numericSeconds) && numericSeconds > 0f) return numericSeconds;
            if (float.IsNaN(fallbackSeconds) || float.IsInfinity(fallbackSeconds)) return 0f;
            return fallbackSeconds;
        }
    }
}
