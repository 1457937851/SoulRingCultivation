using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    public enum StatusStat
    {
        DamagePct,
        CritChancePct,
        CritDamagePct,
        AttackSpeedPct,
        MoveSpeedPct,
        ArmorPct,
        PhysResPct,
        ElemResPct,
        ResAllPct,
        BlockValueFlat,
        LifestealPct,
        SpiritMaxFlat,
        CooldownPct,
        NextAttackPct,
        Parry,
        CounterAttack,
        ShieldHP,
        // W16 天工锤「天工造物」省材状态的标记位：值 = 材料折算百分比（50 = 材料按 50% 折算）
        BuildCostScalePct,
        // 固定护甲值（不走百分比）：兽/Boss 武魂附体的「固定护甲」维度，由 GetBodyArmor 收口管道消费
        ArmorFlat,
        // 最大生命百分比：兽/Boss 武魂附体的「生命上限加成」，由 GetMaxHealth 收口管道消费
        MaxHpPct,
        // 工单 07 切片 B：补齐被动引擎全 34 槽位在 StatusLedger 中的独立消费通道
        MaxHpFlat,
        SpiritRegen,
        HpRegen,
        FireResPct,
        FrostResPct,
        LightningResPct,
        PoisonResPct,
        StaminaMax,
        StaminaRegen,
        StaminaCostPct,
        CarryWeight,
        SwimSpeedPct,
        StaggerPct,
        KnockbackPct,
        AffinityGainPct,
        BlockReducePct,
        FallDmgReducePct,
        // 工单 05：死志护印的「一次致死免疫」次数通道（Value=1，Charges=1）。
        // 该 stat 不被 GetStat 汇总加成，只用 HasActiveCharge / ConsumeCharge 核销。
        DeathWard,
        // 工单 07：rested 式回复乘率百分点增量（非 flat 加法）。
        // 语义与原版 Rested 一致：只放大已有食物 / Rested 基础回复速率，绝不凭空补值；
        // 体力回复已有 StaminaRegen 乘率通道，严禁新增 StaminaRegenPct。
        // **裁决补充（2026-12-08 尘拍板，缺口清账波 3）**：本禁令只禁「体力的百分比第二乘率通道」；
        // 定值每秒直补 `StaminaRegenFlat` 是另一个量纲（点数/秒，不是乘率），**不在禁令内**——
        // 它与 StaminaRegen 并存不冲突（乘率放大原版自然回复，定值另加一份固定量）。
        HpRegenPct,
        SpiritRegenPct,
        // 工单 06（M5）：武魂真身三分类 canon 新 key（引擎消费留 S3/S5 切片，本切片仅登记枚举）。
        // SpiritCostPct：魂力消耗乘率（50 = 消耗×0.5，即 -50%；**负值 = 加价**，-100 = 消耗×2，
        // 合计值先钳 [-200,100] 再乘，见 TrueBodyRules.SpiritCostAfterDiscount）；DamageTakenPct：独立减伤乘区（不与抗性混算，
        // 不受 60% 抗性封顶）；ReflectPct：受击反伤百分比；KnockbackImmune：布尔语义（>0 免疫击退，无百分比单位）。
        SpiritCostPct,
        DamageTakenPct,
        ReflectPct,
        KnockbackImmune,
        // m8-flatmitigation（2026-12-02 尘拍板）：固定减伤点数（定值通道，单位 = 每次受击抵扣的伤害点数）。
        // **消费点 = CombatPipeline.ApplyDefenseMitigationBeforeShield 的步骤 1**：在**任何抗性/护甲/格挡之前**
        // 先按点数抵扣总伤（例：怪 30 伤 → 先扣 N → 余值才进抗性/护甲/格挡公式），再按
        // scale = max(0, 总伤 − N) / max(总伤, ε) 等比缩放**全部伤害分量**（保伤害类型分布，
        // 禁「按分量依次扣」那种偏袒物理的口径）；总伤 ≤ N ⇒ 整份伤害归零。
        // **顺序后果**：削掉的是「原始伤害」量级，先于抗性 60% 封顶；**副作用**：各分量被等比削小，
        // 原版踉跄条（Stagger）累积同步减轻（文档口径见 配置说明/玩家手册/ADR-0007 修订节）。
        // 开关式：由开武魂条目写入、随 form:weapon: 前缀整体撤销（收武魂/退形态/退世界即失效）。
        // 不收 StatusCaps 上钳（定值通道惯例：GetStat 走 default 分支直接求和）。
        DamageTakenFlat,
        // 批 3 · S2 · P1-10（m8 之后新增）：伤害转护盾百分比（每次命中把本次伤害的 X% 挂成本端护盾）。
        // **消费点 = `CombatPatches` 的命中结算**（吸血行旁，同口同源）；**禁复用 LifestealPct**
        //（那是回血 SetHealth，本项是护盾池）：同键双义会让「吸血 30%」被读成「转盾 30%」。
        // GetStat 走 default 分支直接求和（同 DamageTakenFlat 的定值/无帽通道口径）。
        LifeShieldPct,
        // 批 3 · S3 · P1-3：弩射击间隔豁免百分比（100 = 连发，不写 s_crossbowNext；[0,100) 按比例缩短）。
        // **消费点 = `SkillSystem.PatchSoulAttackGate` 的弩门**（唯一）；**禁复用 AttackSpeedPct**——
        // 它走拉弓路径（BowHaste），对弩的 s_crossbowNext 门零作用。次数核销挂 <see cref="SkillChargeTrigger.ShotFired"/>。
        AttackIntervalPct,
        // C 波 · S1 · C10（盾反眩晕）：`block_stun` 承载「弹反时把攻击者定住多少秒」，单位 = 秒。
        // **来源**：`reactive_window` 的 delivery_params.block_stun 经
        // `SkillReactiveRules.BuildRequests` 写成一条次数型条目（Value = 秒数、Charges = 窗口次数、
        // Duration = 窗口时长），与 Parry/CounterAttack 同一窗口、同一次数口径。
        // **消费点 = `CombatPatches.PatchCombatVictimDefense` 的 parried 分支**（唯一，先取值后核销）；
        // **禁**把它当「被动属性」读（它没有 GetStat 加成语义，只有弹反点的秒数语义）；
        // 次数核销挂 <see cref="SkillChargeTrigger.Block"/>（与 Parry/CounterAttack 同维）。
        // 运行时钳制上限单源 = <see cref="SkillReactiveRules.MaxBlockStunSeconds"/>（3s，与 lint 黄同源）。
        BlockStun,
        // C 波 · S3 · C8（闪身步「免第一次伤害 + 受击闪烁」）：**一次性受击免伤层**（次数/布尔语义，值恒 1）。
        // **来源**：`apply_buff:stat=hit_immune` 的载荷域 `attack_charges`（次数 = 层数；重施沿账本「取 max」不叠加）。
        // **消费点**：`CombatPipeline.ApplyDefenseMitigationBeforeShield` 的**步骤 0.5**（弹反分支之后、固定减伤之前，
        //   唯一）。命中即有 ≥1 层 ⇒ 该次伤害整份归零（与伤害数值/类型无关）并核销 1 层；
        //   层用尽 ⇒ **既不免疫也不闪**（同一条件，规格 M3 单源）。
        // **不参与 GetStat 求和**：本 stat 只有「有没有层」的语义，求和值无意义（与 <see cref="DeathWard"/> 同族写法）；
        //   只由 HasActiveCharge / TryConsumeFor 消费，禁在减伤公式里读它的值。
        // **只由显式 `attack_charges` 给次数**：本 stat 不进 <see cref="SkillChargeRules.IsLegacyChargeStat"/> 的旧三闭集，
        //   没写 `attack_charges` ⇒ 条目不是次数型（Charges=0）⇒ 一层也没有（lint 黄 `hit_immune_without_charges` 负责说清）。
        // **禁另设闪烁计数器**（M3）：闪烁次数与免疫层数共用本条目 Charges，历史双计数器键已删、禁复活（源码锁：全仓无该字面量）。
        HitImmune,
        // 小机制片 A（W15 负重如山「矿物重量减半」）：**矿石类物品的负重减免百分比**
        //（50 = 矿石物品重量按 50% 计，100 = 矿石完全不占负重；单位是百分比，不是定值）。
        // **消费点 = `OreWeightRuntime` 的 `Inventory.GetTotalWeight` postfix**（唯一）：把「本机玩家背包里
        // 矿石类物品的堆叠重量」从总重里按本百分比扣掉 ⇒ 超重判定（`Player.IsEncumbered`）、自动拾取
        // （`Player.AutoPickup`）、重量 UI 三条下游同时生效（三者读的都是同一个 `GetTotalWeight`）。
        // **禁复用 CarryWeight**（那是「上限 +N」的定值通道，改上限 ≠ 改物品重量）；矿石白名单与算术
        // 单源在 <see cref="OreWeightRules"/>。**不要求 attack_charges**（常驻型时长 buff，无事件核销维）。
        OreWeightPct,
        // P0-3（2026-12-08 尘拍板）「伤害元素转换」：武器平砍伤害的 X% **从原类型搬到目标元素**（净增 0）。
        // 本项 = 百分比（0..100，运行时经 `ElementConvertRules.ClampPct` 钳制）。
        // **禁复用 `damage_pct`**（那是放大总伤，净增 > 0，与「转换」是两件事）；**禁复用 `life_shield_pct`**（那是转盾）。
        // **消费点 = `CombatPatches.PatchCombatAttackScale` 的本地玩家攻击前缀**（唯一，见 `ElementConvertRules`）。
        // **按「来源组」与 <see cref="DamageConvertType"/> 配对**：pct 条目与 type 条目由同一个 apply_buff 块写出，
        // 来源键只差末尾的 stat 名（`skill:<技能 id>:damage_convert_pct` / `…:damage_convert_type`），
        // 因此取值必须走 <see cref="TryResolveElementConversion"/>（按组配对 + 取最强），**禁直接 GetStat 求和**：
        // 多来源求和会把两条 30% 读成 60%，而「类型」根本没有可加的语义。
        DamageConvertPct,
        // 目标元素编码（0 = None/非法 = 不转换；1 火 / 2 冰 / 3 雷 / 4 毒，单源 `ElementConvertRules`）。
        // 独立 stat 而非复用 `damage_convert_pct` 的值域：百分比与元素名是两个量纲，塞进一个 float 只能靠
        // 「小数点后几位编码元素」这种隐式约定，改一次就得同时改宿主/探针/HUD 三处解析。
        // **不参与 GetStat 求和**（求和值无意义），只由 <see cref="TryResolveElementConversion"/> 与 HUD 读。
        DamageConvertType,
        // 缺口清账波 3（2026-12-08 尘拍板）「每秒定值体力直补」：每秒**直补 N 点体力**（单位 = 点/秒，定值）。
        // **禁复用 `StaminaRegen`**：那是原版 `ModifyStaminaRegen` 的**乘率**通道（放大自然回复速度），
        // 本项是「凭空每秒加 N 点」，两者量纲不同、可并存（见上方 HpRegenPct 处的裁决补充）。
        // **消费点 = `PassiveRuntime.TickStaminaRegen` 的主 tick**（唯一，照 `TickHpRegen` 模板：
        // 累积 + 每 0.25s 用 `Player.AddStamina` 落地、原版自行钳上限），**不碰 `m_staminaRegenTimer`**
        //（直补不得推迟原版自然回复）。stat ≤ 0 早退（负值不补）；满体力早退省功。
        StaminaRegenFlat,
        // 缺口清账波 3（2026-12-08 尘拍板）「攻击体力消耗降低」：本项 = 百分比（负值 = 降低，-90 = 实付 10%）。
        // **禁复用 `StaminaCostPct`**：那条是**所有**体力支出的折扣（奔跑/跳跃/游泳/翻滚/格挡/技能/真身攻击），
        // 本项只承诺「接下来 N 次攻击」（次数型，出伤维核销）；两条同源时**先求和再钳一次**
        //（`PatchPassiveUseStamina` 里 `StaminaCostPct + AttackStaminaCostPct` 后交给
        // `CombatPipeline.ComputeStaminaCost`，两条 -90 仍是 10%，不是 1%）。
        // **扣次点 = 出伤结算维**（`CombatPatches` 攻击前缀，与既有出伤维 stat 同处同口径、不加特殊门）：
        // 一次伤害结算（每只敌人一次）扣 1 次；挥空不扣；奔跑/跳跃等非攻击支出**吃折扣但不扣次**
        //（登记边界，比 attack_charges 的「泄漏且扣次」严格更轻）。
        AttackStaminaCostPct
    }

    public sealed class StatusRequest
    {
        public string SourceKey = "";
        public string DisplayName = "";
        public string SourceLabel = "";
        public StatusStat Stat;
        public float Value;
        public int MaxStacks = 1;
        public float Duration;
        public int Charges;
        public float ShieldMaxCap;
        /// <summary>M8-09：护盾刷新语义（只对 <see cref="StatusStat.ShieldHP"/> 生效；缺省叠加 = 旧行为）。</summary>
        public ShieldRefreshMode ShieldRefresh = ShieldRefreshMode.Add;
    }

    public sealed class StatusEntry
    {
        public string SourceKey { get; internal set; } = "";
        public string DisplayName { get; internal set; } = "";
        public string SourceLabel { get; internal set; } = "";
        public StatusStat Stat { get; internal set; }
        public float Value { get; internal set; }
        public int MaxStacks { get; internal set; } = 1;
        public int Stacks { get; internal set; } = 1;
        public float Duration { get; internal set; }
        public float ExpiresAt { get; internal set; }
        public int Charges { get; internal set; }
        public bool IsChargeBased { get; internal set; }

        public bool IsPermanent => float.IsPositiveInfinity(ExpiresAt);

        /// <summary>
        /// 条目有效值（所有消费点与 HUD 都读这里，禁各处自算）：
        /// <para>① <see cref="StatusStat.ShieldHP"/>：原样（护盾是吸收池，不是百分比，历史口径不动）；</para>
        /// <para>② <b>次数型</b>（<see cref="IsChargeBased"/>）：**按原值**——次数即层数，<see cref="Stacks"/> 不参与取值
        ///   （M5 / P0-7：旧口径 `Value * Stacks` 会把「N 次」放大成 N 倍值，与「每次按原值结算一次」正面打架；
        ///   `max_stacks` 对次数条目只剩 HUD 层数观感，规格 §5.3）；</para>
        /// <para>③ 其余：`Value * Stacks`（叠层乘值，逐位旧行为）。</para>
        /// </summary>
        public float EffectiveValue => Stat == StatusStat.ShieldHP
            ? Value
            : (IsChargeBased ? Value : Value * Stacks);

        public float Remaining(float now)
        {
            return IsPermanent ? float.PositiveInfinity : Math.Max(0f, ExpiresAt - now);
        }
    }

    public sealed class StatusCaps
    {
        public float AttackSpeedCapPct { get; set; } = 100f;
        public float CooldownCapPct { get; set; } = 50f;
        public float ResistCapPct { get; set; } = 60f;
        public float CritChanceCapPct { get; set; } = 100f;
        public float ShieldMaxCap { get; set; } = float.PositiveInfinity;

        public static readonly StatusCaps Default = new StatusCaps();
    }

    public readonly struct ShieldAbsorbResult
    {
        public ShieldAbsorbResult(float absorbed, float remainingDamage, float remainingShield)
        {
            Absorbed = absorbed;
            RemainingDamage = remainingDamage;
            RemainingShield = remainingShield;
        }

        public float Absorbed { get; }
        public float RemainingDamage { get; }
        public float RemainingShield { get; }
    }

    public sealed class StatusHudEntry
    {
        public string SourceKey { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string SourceLabel { get; set; } = "";
        public StatusStat Stat { get; set; }
        public float Value { get; set; }
        public int Stacks { get; set; }
        public float RemainingSeconds { get; set; }
        public int RemainingCharges { get; set; }
        public bool IsChargeBased { get; set; }
        public bool IsPermanent { get; set; }
    }

    // 统一状态效果深模块：支持同源刷新叠层、异源叠加与全局上限、次数核销、真实 ShieldHP 吸收池及唯一 HUD 视图
    public sealed class StatusLedger
    {
        public const float HardCooldownCapPct = 50f;

        /// <summary>
        /// 非有限数值拒收告警回调（宿主注入；Core 零 BepInEx 依赖，Affix.WarningSink 同族范式）。
        /// </summary>
        public static Action<string> WarningSink;

        private readonly List<StatusEntry> _entries = new List<StatusEntry>();
        private bool _nonFiniteWarned;

        public StatusEntry Apply(StatusRequest request, float now)
        {
            Tick(now);
            if (request == null || string.IsNullOrEmpty(request.SourceKey)) return null;
            // F5（2026-12-17）有限性收口：NaN/±Inf 一律 fail-closed 拒收（否则一次 NaN 进账本会污染 GetStat 求和，
            // 并经 SetMaxStamina / ModifyStaminaRegen 把原版 m_stamina 永久写成 NaN）。正常有限值逐位不变。
            if (!FiniteGuardRules.IsFinite(request.Value))
            {
                WarnNonFiniteOnce(request);
                return null;
            }

            float expiresAt = float.IsPositiveInfinity(request.Duration)
                ? float.PositiveInfinity
                : now + Math.Max(0f, request.Duration);
            if (!float.IsPositiveInfinity(expiresAt) && expiresAt <= now) return null;

            if (request.Stat == StatusStat.ShieldHP)
            {
                return ApplyShield(request, expiresAt);
            }

            int maxStacks = Math.Max(1, request.MaxStacks);
            bool isCharge = request.Charges > 0;
            StatusEntry existing = FindEntry(request.SourceKey, request.Stat);
            if (existing != null)
            {
                existing.Value = (existing.Value >= 0f && request.Value >= 0f)
                    ? Math.Max(existing.Value, request.Value)
                    : request.Value;
                existing.MaxStacks = maxStacks;
                if (maxStacks > 1 && existing.Stacks < maxStacks) existing.Stacks++;
                existing.Duration = request.Duration;
                existing.ExpiresAt = (float.IsPositiveInfinity(expiresAt) || float.IsPositiveInfinity(existing.ExpiresAt))
                    ? expiresAt
                    : Math.Max(existing.ExpiresAt, expiresAt);
                if (isCharge)
                {
                    existing.IsChargeBased = true;
                    existing.Charges = Math.Max(existing.Charges, request.Charges);
                }
                if (!string.IsNullOrEmpty(request.DisplayName)) existing.DisplayName = request.DisplayName;
                if (!string.IsNullOrEmpty(request.SourceLabel)) existing.SourceLabel = request.SourceLabel;
                return existing;
            }

            var created = new StatusEntry
            {
                SourceKey = request.SourceKey,
                DisplayName = request.DisplayName ?? "",
                SourceLabel = request.SourceLabel ?? "",
                Stat = request.Stat,
                Value = request.Value,
                MaxStacks = maxStacks,
                Stacks = 1,
                Duration = request.Duration,
                ExpiresAt = expiresAt,
                IsChargeBased = isCharge,
                Charges = isCharge ? request.Charges : 0
            };
            _entries.Add(created);
            return created;
        }

        public float GetStat(StatusStat stat, float now, StatusCaps caps = null)
        {
            Tick(now);
            float sum = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat) sum += e.EffectiveValue;
            }
            return ApplyStatCaps(stat, sum, caps);
        }

        /// <summary>
        /// 原始合计（**不套 <see cref="ApplyStatCaps"/> 上限**）：与 <see cref="GetStat"/> 同一 <see cref="Tick"/>、
        /// 同一 <c>EffectiveValue</c> 叠层口径，唯一差别是不做封顶 / 底钳。
        /// <para>仅兼属性页显示「未封顶合计」用（2026-12-30 尘拍板：八系抗性卡显示单系 + 全抗同层相加的原始值，
        /// 再由页面与上限对照）；**禁用作战斗 / 结算消费点**（数值口径一律走 <see cref="GetStat"/>）。</para>
        /// </summary>
        public float GetStatUncapped(StatusStat stat, float now)
        {
            Tick(now);
            float sum = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat) sum += e.EffectiveValue;
            }
            return sum;
        }

        /// <summary>
        /// F2（附体增伤条件化，2026-12-06 尘拍板）：**排除某来源前缀后**取 stat —— 与 <see cref="GetStat"/>
        /// **同一求和 + 同一上限口径**（同一 <see cref="Tick"/> 到期自洽、同一 <c>EffectiveValue</c> 含层数、
        /// 同一 <see cref="ApplyStatCaps"/> 上限函数），唯一差别是跳过 <c>SourceKey</c> 以
        /// <paramref name="excludePrefix"/> 开头的条目。
        /// <para>· <paramref name="excludePrefix"/> 为 null/空串 ⇒ **逐位等价** <see cref="GetStat"/>
        ///   （直接转调，不另算一份）；</para>
        /// <para>· 前缀是 Ordinal 前缀匹配：`form:beast:` 只命中 `form:beast:*`，绝不误伤
        ///   `form:truebody:*` / `form:claws:` / `form:weapon:*`（真身与附体分层叠加，双算红线）；</para>
        /// <para>· **不改 <see cref="GetStat"/> 本体语义**：多处消费点（HUD / 属性面板 / 防御管道 / 探针）
        ///   依赖全量合计，一律仍走 GetStat。</para>
        /// <para>当前唯一消费点 = 本地玩家攻击乘区（<c>CombatPipeline.EvaluatePlayerAttackMultiplier</c> 传
        /// `form:beast:`）：手持非徒手武器时附体增伤不进乘区，账本条目本身仍在 ⇒ 面板/HUD 加值照旧显示。</para>
        /// </summary>
        public float GetStatExcludingSourcePrefix(StatusStat stat, string excludePrefix, float now, StatusCaps caps = null)
        {
            if (string.IsNullOrEmpty(excludePrefix)) return GetStat(stat, now, caps);
            Tick(now);
            float sum = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat != stat) continue;
                if (e.SourceKey != null && e.SourceKey.StartsWith(excludePrefix, StringComparison.Ordinal)) continue;
                sum += e.EffectiveValue;
            }
            return ApplyStatCaps(stat, sum, caps);
        }

        // 求和之后的上限口径**唯一实现**（GetStat 与 GetStatExcludingSourcePrefix 共用同一条 switch）：
        // 禁在排除查询旁另抄一份上限代码——两份一旦漂移，就会静默变成「扣了前缀却换了帽」的错值。
        private static float ApplyStatCaps(StatusStat stat, float sum, StatusCaps caps)
        {
            var c = caps ?? StatusCaps.Default;
            switch (stat)
            {
                case StatusStat.AttackSpeedPct:
                    return Math.Min(sum, Math.Max(0f, c.AttackSpeedCapPct));
                case StatusStat.CooldownPct:
                    return Math.Clamp(sum, 0f, Math.Min(HardCooldownCapPct, Math.Max(0f, c.CooldownCapPct)));
                case StatusStat.PhysResPct:
                case StatusStat.ElemResPct:
                case StatusStat.ResAllPct:
                case StatusStat.FireResPct:
                case StatusStat.FrostResPct:
                case StatusStat.LightningResPct:
                case StatusStat.PoisonResPct:
                    return Math.Clamp(sum, 0f, BalanceClampRules.ResistCapPct(c.ResistCapPct));
                case StatusStat.CritChancePct:
                    return Math.Clamp(sum, 0f, Math.Max(0f, c.CritChanceCapPct));
                case StatusStat.ShieldHP:
                    return float.IsPositiveInfinity(c.ShieldMaxCap)
                        ? Math.Max(0f, sum)
                        : Math.Clamp(sum, 0f, Math.Max(0f, c.ShieldMaxCap));
                default:
                    return sum;
            }
        }

        /// <summary>
        /// 被动单源化（记债①）：只汇总指定来源前缀下的条目实时值（EffectiveValue，含层数），
        /// 供探针 / 被动专属展示读取。不施加上限——被动聚合在 PassiveEngine 内已按抗性/冷却封顶，
        /// 挂账值即最终值，此处再钳会与聚合口径漂移；跨来源全量合成仍走 <see cref="GetStat"/>。
        /// 账本被清空（如 dd_buffclear）后自然归 0，探针与实效同源，不再有镜像分叉。
        /// </summary>
        public float GetStatBySourcePrefix(StatusStat stat, string sourcePrefix, float now)
        {
            Tick(now);
            if (string.IsNullOrEmpty(sourcePrefix)) return 0f;
            float sum = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat && e.SourceKey != null && e.SourceKey.StartsWith(sourcePrefix, StringComparison.Ordinal))
                    sum += e.EffectiveValue;
            }
            return sum;
        }

        /// <summary>
        /// G8 自身增益光环：统计「来源前缀匹配」且在期的条目数（先 Tick 自洽，与账本内所有查询入口同口径）。
        ///
        /// <para>口径：</para>
        /// ① <b>零分配</b>：只用 for 循环 + <see cref="string.StartsWith(string, StringComparison)"/>，不组列表不排序；
        /// ② <paramref name="excludePermanent"/> 缺省 true = 只数**有时限**的条目（自身增益口径：
        ///    permanent 条目是 passive:perm:* 那类常驻被动，不该点亮「增益持续期」视觉）；
        /// ③ 空前缀（null/空串）返回 0 —— 不用「空前缀匹配全部」那种危险前缀语义；
        /// ④ 不改任何既有行为：只读，不加减条目，不做叠加/刷新。
        /// </summary>
        public int CountActive(string sourcePrefix, float now, bool excludePermanent = true)
        {
            if (string.IsNullOrEmpty(sourcePrefix)) return 0;
            Tick(now);
            int count = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.SourceKey == null || !e.SourceKey.StartsWith(sourcePrefix, StringComparison.Ordinal)) continue;
                if (excludePermanent && e.IsPermanent) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// G8 自身增益光环：取「来源前缀匹配」条目的**最晚到期时刻**（引用计数语义 —— 最晚到期者决定熄灯）。
        ///
        /// <para>口径：</para>
        /// ① 先 <see cref="Tick"/>(now) 自洽，再取 Max(ExpiresAt)：已到期条目不会参与（不会把 +∞ 之外的旧值带出来）；
        /// ② <paramref name="excludePermanent"/> 缺省 true，与 <see cref="CountActive"/> **同一缺省口径**：
        ///    永久条目（ExpiresAt = +∞）不参与，否则返回值会是 +∞ 而计数却是 0（两把尺子各说一套）；
        /// ③ 零分配；无匹配条目时**不抛异常**，<paramref name="expiresAt"/> 归 0 并返回 false；
        /// ④ 本方法不持有时间状态、不建计时器：到期时刻的唯一权威仍是 <see cref="StatusEntry.ExpiresAt"/>。
        /// </summary>
        public bool TryMaxExpiresAt(string sourcePrefix, float now, out float expiresAt, bool excludePermanent = true)
        {
            expiresAt = 0f;
            if (string.IsNullOrEmpty(sourcePrefix)) return false;
            Tick(now);
            bool any = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.SourceKey == null || !e.SourceKey.StartsWith(sourcePrefix, StringComparison.Ordinal)) continue;
                if (excludePermanent && e.IsPermanent) continue;
                if (!any || e.ExpiresAt > expiresAt)
                {
                    expiresAt = e.ExpiresAt;
                    any = true;
                }
            }
            if (!any) expiresAt = 0f;
            return any;
        }

        /// <summary>
        /// 批 3 · S2 · P1-10：按 **stat** 取「该 stat 条目的最晚到期时刻」（转换盾沿用增益剩余时长）。
        ///
        /// <para>为什么不能直接用前缀版：`life_shield_pct` 的来源键是 `skill:&lt;技能 id&gt;:life_shield_pct`，
        /// 命中结算时拿不到技能 id（`CombatPatches` 是原版受击补丁，上下文里只有 attacker/受击者）。
        /// 用 `skill:` 前缀会把别的长时增益的到期时刻算进来（盾活到别的 buff 结束 = 错），
        /// 所以按 stat 精确匹配。</para>
        ///
        /// <para>口径与 <see cref="TryMaxExpiresAt"/> 逐条对齐：先 Tick 自洽；永久条目**不参与**
        /// （否则返回值是 +∞，调用方拿不到「剩余秒数」）；无匹配返回 false 且 out 归 0；零分配。</para>
        /// </summary>
        public bool TryMaxExpiresAtForStat(StatusStat stat, float now, out float expiresAt, bool excludePermanent = true)
        {
            expiresAt = 0f;
            Tick(now);
            bool any = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat != stat) continue;
                if (excludePermanent && e.IsPermanent) continue;
                if (!any || e.ExpiresAt > expiresAt)
                {
                    expiresAt = e.ExpiresAt;
                    any = true;
                }
            }
            if (!any) expiresAt = 0f;
            return any;
        }

        /// <summary>
        /// P0-3 伤害元素转换的**唯一取值口**：按「来源组」把 <see cref="StatusStat.DamageConvertPct"/> 与其配对的
        /// <see cref="StatusStat.DamageConvertType"/> 配起来，取**转换百分比最大的那一组**（多来源不叠加——
        /// 两条 30% 不是 60%，否则「转换 100%」这种上限会被叠穿；与易伤/破甲「取强不叠」同一裁决口径）。
        ///
        /// <para><b>来源组</b> = 来源键去掉末尾 `:&lt;stat 线名&gt;` 段。apply_buff 写出的两条条目
        /// （主属性 + `stat2`）来源键分别形如 `skill:W04_A09a:damage_convert_pct` 与
        /// `skill:W04_A09a:damage_convert_type`，去掉末段后同为 `skill:W04_A09a` ⇒ 表示「这俩是同一份转换」。</para>
        ///
        /// <para><b>缺半边 ⇒ 不转换</b>：只有 pct 没有 type（或 type 编码非法/越界）一律跳过该组——
        /// 宁可不转，也绝不替作者猜一个元素（猜错 = 玩家打出的伤害类型与画面/说明不符，排查成本极高）。</para>
        ///
        /// <para><b>不算技能伤害</b>：本方法只回答「账本要求怎么转」，是否真的作用到某一次伤害由调用方按
        /// <see cref="ElementConvertRules.ShouldConvert"/> 裁决（技能伤害必须排除）。</para>
        /// </summary>
        /// <returns>true = 有一组可用的转换（<paramref name="pct"/> 已钳 [0,100]，<paramref name="element"/> 非 None）。</returns>
        public bool TryResolveElementConversion(float now, out float pct, out ElementConvertElement element)
        {
            pct = 0f;
            element = ElementConvertElement.None;
            Tick(now);
            float bestPct = 0f;
            ElementConvertElement bestElement = ElementConvertElement.None;
            for (int i = 0; i < _entries.Count; i++)
            {
                var pctEntry = _entries[i];
                if (pctEntry.Stat != StatusStat.DamageConvertPct) continue;
                float candidatePct = ElementConvertRules.ClampPct(pctEntry.EffectiveValue);
                if (candidatePct <= 0f) continue;
                string group = SourceGroupOf(pctEntry.SourceKey);
                if (group == null) continue;

                ElementConvertElement candidateElement = ElementConvertElement.None;
                for (int j = 0; j < _entries.Count; j++)
                {
                    var typeEntry = _entries[j];
                    if (typeEntry.Stat != StatusStat.DamageConvertType) continue;
                    if (!string.Equals(SourceGroupOf(typeEntry.SourceKey), group, StringComparison.Ordinal)) continue;
                    candidateElement = ElementConvertRules.FromCode(typeEntry.EffectiveValue);
                    break;
                }
                if (candidateElement == ElementConvertElement.None) continue;

                // 取最强：严格大于才换（同值时先出现的组胜出 ⇒ 结果与遍历顺序稳定，不随重排抖动）。
                if (candidatePct > bestPct)
                {
                    bestPct = candidatePct;
                    bestElement = candidateElement;
                }
            }
            if (bestElement == ElementConvertElement.None || bestPct <= 0f) return false;
            pct = bestPct;
            element = bestElement;
            return true;
        }

        /// <summary>
        /// 来源键的「组」= 去掉末尾 `:&lt;stat 线名&gt;` 段（最后一个冒号之前）。
        /// 无冒号 / 冒号在首位 / 空键 ⇒ null（不参与配对，与 <see cref="TryResolveElementConversion"/> 同口径）。
        /// </summary>
        internal static string SourceGroupOf(string sourceKey)
        {
            if (string.IsNullOrEmpty(sourceKey)) return null;
            int idx = sourceKey.LastIndexOf(':');
            if (idx <= 0) return null;
            return sourceKey.Substring(0, idx);
        }

        public bool HasActiveCharge(StatusStat stat, float now)
        {
            Tick(now);
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat && e.IsChargeBased && e.Charges > 0) return true;
            }
            return false;
        }

        /// <summary>
        /// 该 stat 是否有**任一未过期条目**（不限次数型，也不看 <see cref="StatusEntry.Charges"/>）。
        /// <para>与 <see cref="HasActiveCharge"/> 并列的第二个谓词，语义分工：
        /// `HasActiveCharge` 问「还剩几层可用」（一次性资源，次数型且 Charges&gt;0）；
        /// 本谓词问「此刻还在不在」（duration 窗口，不关心次数）。</para>
        /// <para>**为什么必须有独立谓词**（积分-d 单 1a）：`apply_buff:stat=parry` 不写 `attack_charges` 时
        /// 落账为 Charges=0 的**非次数型**条目（duration 窗口），而弹反门槛原本只认次数型 ⇒
        /// 「8 秒内格挡必弹反不限次数」永远不生效。弹反门槛改读本谓词后，核销仍走 `ConsumeCharge`
        /// （`TryConsumeCharge` 对非次数条目自动跳过 ⇒ 期间每次格挡都弹反）。
        /// **禁在消费点内联循环**（门槛的唯一判据必须住在这里，否则「哪些算活跃」会出第二份口径）。</para>
        /// </summary>
        public bool HasActiveStat(StatusStat stat, float now)
        {
            Tick(now);
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Stat == stat) return true;
            }
            return false;
        }

        public float ConsumeCharge(StatusStat stat, float now)
        {
            float consumed;
            TryConsumeCharge(stat, now, out consumed);
            return consumed;
        }

        /// <summary>
        /// 核销一次次数型条目（**次数型唯一计数器** = <see cref="StatusEntry.Charges"/>）：
        /// 逐条扣 1 次，归零即移除；<see cref="StatusEntry.Stacks"/> **不动**（M5：次数即层数，已由次数表达，
        /// 再减层会与 HUD 观感打架）。返回值合计取 <see cref="StatusEntry.EffectiveValue"/> ——
        /// 次数型条目恒为原值（不吃 `Stacks` 乘区，规格 §5.3「每次按原值结算一次」）。
        /// </summary>
        public bool TryConsumeCharge(StatusStat stat, float now, out float totalConsumed)
        {
            Tick(now);
            totalConsumed = 0f;
            bool any = false;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (e.Stat != stat || !e.IsChargeBased || e.Charges <= 0) continue;
                totalConsumed += e.EffectiveValue;
                e.Charges--;
                any = true;
                if (e.Charges <= 0)
                {
                    _entries.RemoveAt(i);
                }
            }
            return any;
        }

        public bool RemoveBySource(string sourceKey)
        {
            if (string.IsNullOrEmpty(sourceKey)) return false;
            bool removed = false;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_entries[i].SourceKey, sourceKey, StringComparison.Ordinal))
                {
                    _entries.RemoveAt(i);
                    removed = true;
                }
            }
            return removed;
        }

        public int RemoveBySourcePrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return 0;
            int count = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].SourceKey != null && _entries[i].SourceKey.StartsWith(prefix, StringComparison.Ordinal))
                {
                    _entries.RemoveAt(i);
                    count++;
                }
            }
            return count;
        }

        public void Clear()
        {
            _entries.Clear();
        }

        public List<StatusHudEntry> GetHudEntries(float now)
        {
            Tick(now);
            var list = new List<StatusHudEntry>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                list.Add(new StatusHudEntry
                {
                    SourceKey = e.SourceKey,
                    DisplayName = e.DisplayName,
                    SourceLabel = e.SourceLabel,
                    Stat = e.Stat,
                    Value = e.EffectiveValue,
                    Stacks = e.Stacks,
                    RemainingSeconds = e.Remaining(now),
                    RemainingCharges = e.Charges,
                    IsChargeBased = e.IsChargeBased,
                    IsPermanent = e.IsPermanent
                });
            }
            return list;
        }

        public void Tick(float now)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (!e.IsPermanent && now >= e.ExpiresAt)
                {
                    _entries.RemoveAt(i);
                    continue;
                }
                if (e.IsChargeBased && e.Charges <= 0)
                {
                    _entries.RemoveAt(i);
                    continue;
                }
                if (e.Stat == StatusStat.ShieldHP && e.Value <= 0.0001f)
                {
                    _entries.RemoveAt(i);
                }
            }
        }

        public ShieldAbsorbResult AbsorbWithShield(float incomingDamage, float now)
        {
            Tick(now);
            if (incomingDamage <= 0f)
            {
                return new ShieldAbsorbResult(0f, 0f, SumRawStat(StatusStat.ShieldHP));
            }

            var shieldEntries = new List<StatusEntry>();
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == StatusStat.ShieldHP && e.Value > 0.0001f) shieldEntries.Add(e);
            }

            if (shieldEntries.Count == 0)
            {
                return new ShieldAbsorbResult(0f, incomingDamage, 0f);
            }

            shieldEntries.Sort((a, b) => a.ExpiresAt.CompareTo(b.ExpiresAt));

            float remaining = incomingDamage;
            float absorbed = 0f;
            for (int i = 0; i < shieldEntries.Count && remaining > 0f; i++)
            {
                var e = shieldEntries[i];
                float take = Math.Min(e.Value, remaining);
                e.Value -= take;
                remaining -= take;
                absorbed += take;
            }

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (e.Stat == StatusStat.ShieldHP && e.Value <= 0.0001f)
                {
                    _entries.RemoveAt(i);
                }
            }

            float remainingShield = SumRawStat(StatusStat.ShieldHP);
            return new ShieldAbsorbResult(absorbed, remaining, remainingShield);
        }

        private StatusEntry ApplyShield(StatusRequest request, float expiresAt)
        {
            if (request.Value <= 0f) return null;

            float cap = request.ShieldMaxCap > 0f ? request.ShieldMaxCap : float.PositiveInfinity;
            float currentTotal = SumRawStat(StatusStat.ShieldHP);
            float headroom = float.IsPositiveInfinity(cap)
                ? request.Value
                : Math.Max(0f, cap - currentTotal);
            float add = Math.Min(request.Value, headroom);
            StatusEntry existing = FindEntry(request.SourceKey, StatusStat.ShieldHP);
            if (existing != null)
            {
                // M8-09：刷新语义（缺省 Add = 旧行为，逐字段等价）
                //   Add        —— 护盾池累加（旧行为）；`add` 已被 headroom（cap - 现有总量）限过，
                //                 **不得再二次钳位**（那会把既有护盾往下调）——refine#2 ⑤
                //   Refresh    —— 取「已有 / 本次」较大值（重施不凭空膨胀）
                //   Overwrite  —— 直接用本次数值（可增可减）
                // Refresh/Overwrite 才需要按「其它来源已占用量」收顶；三者的同源上限均由 cap 约束
                float nextValue;
                bool clampToCap = true;
                switch (request.ShieldRefresh)
                {
                    case ShieldRefreshMode.Refresh:
                        nextValue = Math.Max(existing.Value, add);
                        break;
                    case ShieldRefreshMode.Overwrite:
                        nextValue = add;
                        break;
                    default:
                        nextValue = existing.Value + add;
                        clampToCap = false;   // 基线保留：只钳新增，不下调既有
                        break;
                }
                if (clampToCap && !float.IsPositiveInfinity(cap))
                {
                    float others = Math.Max(0f, currentTotal - existing.Value);
                    nextValue = Math.Min(nextValue, Math.Max(0f, cap - others));
                }
                existing.Value = nextValue;
                existing.Duration = request.Duration;
                existing.ExpiresAt = (float.IsPositiveInfinity(expiresAt) || float.IsPositiveInfinity(existing.ExpiresAt))
                    ? expiresAt
                    : Math.Max(existing.ExpiresAt, expiresAt);
                if (!string.IsNullOrEmpty(request.DisplayName)) existing.DisplayName = request.DisplayName;
                if (!string.IsNullOrEmpty(request.SourceLabel)) existing.SourceLabel = request.SourceLabel;
                return existing;
            }

            if (add <= 0.0001f) return null;

            var created = new StatusEntry
            {
                SourceKey = request.SourceKey,
                DisplayName = request.DisplayName ?? "",
                SourceLabel = request.SourceLabel ?? "",
                Stat = StatusStat.ShieldHP,
                Value = add,
                MaxStacks = 1,
                Stacks = 1,
                Duration = request.Duration,
                ExpiresAt = expiresAt,
                IsChargeBased = false,
                Charges = 0
            };
            _entries.Add(created);
            return created;
        }

        private float SumRawStat(StatusStat stat)
        {
            float sum = 0f;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat) sum += e.EffectiveValue;
            }
            return sum;
        }

        private void WarnNonFiniteOnce(StatusRequest request)
        {
            if (_nonFiniteWarned) return;
            _nonFiniteWarned = true;
            var sink = WarningSink;
            if (sink != null)
            {
                sink("[StatusLedger] 拒绝非有限数值（NaN/Inf），已丢弃该条目：stat=" + request.Stat + " value=" + request.Value);
            }
        }

        private StatusEntry FindEntry(string sourceKey, StatusStat stat)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Stat == stat && string.Equals(e.SourceKey, sourceKey, StringComparison.Ordinal))
                    return e;
            }
            return null;
        }
    }
}
