using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // 单 C1：精调（= 魂力投入）纯规则（零 Unity / 零 BepInEx / 零 Harmony，xUnit 可直测）。
    //
    // 语义（方案 random-ring-tune-spec-draft-2026-12-07.md §5 / 定案 #12，2026-12-07 尘拍板；
    // 同日「两段手动分配」修订：投入拆成**伤害段**与 **CD 段**，玩家自己分配，不再由单一投入量自动双开）：
    //   · 玩家向「已学主动魂技」分别投入**整数魂力**：
    //       伤害段 → 效果段：+0.5%/点（1 + 0.005×伤害段）
    //               **口径按技能类型解释**（P1，2026-12-07）：伤害技=伤害、位移技=距离、治疗技=治疗量；
    //               不在三类里的技能效果段不生效（只能调 CD 段）—— 判定单源见本文件 ClassifyForTune。
    //       CD 段  → CD  −1%/点（1 − 0.01×CD 段，下限原 CD 的 50% = 50 点即触底）
    //       单发魂力消耗 = 基础消耗 + 伤害段 + CD 段（不再另设总池上限，蓝条自然约束）
    //   · 伤害段上限 = min(玩家魂力上限, 追平高环投入)；
    //     追平高环投入 = (环 9 系数 ÷ 本环系数 − 1) ÷ 0.005 —— 高环天然上限低、低环上限高，
    //     「精调只能追平高环、不能超越」是自然约束，不是人工封顶（评审 2026-12-07 §5.2 重算定案）；
    //   · CD 段上限 = MaxCooldownInvestment（50 点）——再投纯浪费（已触地板）；
    //   · 档位持久（存玩家存档的 dd 键，见 SoulSaveCodec.KeyTune），不是每战重置；调低不是削弱（地板 = 环缩放基础值）；
    //   · 只能在「脱战 + Rested + 契合度 100%」时修改 —— 那三条是**宿主侧条件闸**（TuneInvestmentRuntime.CanModify），
    //     不在本文件；本文件只承载「给多少投入 → 上限/倍率/消耗是多少」的确定性算术。
    //
    // 为什么环系数必须转调 ArchetypeRules.RingYearCoefficient：环系数单源只有那一份（单 B 落地），
    //   本文件只做「系数 → 投入上限」的兑换，禁另写一份 log10 曲线（第二份公式 = 环位排序崩的开始）。
    public static class TuneInvestmentRules
    {
        // ---------------- 兑换系数（常量单源：全仓只此一份，宿主/UI/探针一律转调本文件） ----------------

        /// <summary>伤害路兑换：每 1 点魂力投入 = +0.5% 伤害（倍率 +0.005）。</summary>
        public const float DamagePerSpirit = 0.005f;

        /// <summary>CD 路兑换：每 1 点魂力投入 = −1% 冷却（倍率 −0.01），触底见 <see cref="MinCooldownMultiplier"/>。</summary>
        public const float CooldownPerSpirit = 0.01f;

        /// <summary>CD 倍率地板：投入再高也不低于原 CD 的 50%（1 ÷ 0.01 = 50 点即触底，防「零 CD」刷屏）。</summary>
        public const float MinCooldownMultiplier = 0.5f;

        /// <summary>
        /// CD 段投入上限（整数魂力）= 50：CD 倍率 = 1 − 0.01 × 50 = 0.5 = <see cref="MinCooldownMultiplier" />，
        /// 再往上投不产生任何收益（纯浪费），所以在写入口就封顶。与地板的绑定关系由单测锁定
        /// （改 <see cref="CooldownPerSpirit" /> 或地板而不改本值会立刻红）。
        /// </summary>
        public const int MaxCooldownInvestment = 50;

        /// <summary>契合度满值（精调门槛「契合度 100%」）。契合度字段域 0~100（SoulSaveCodec.KeyMastery），不是 0~1。</summary>
        public const float FullMastery = 100f;

        /// <summary>
        /// 环系数不可用时的追平投入兜底 = (1 ÷ 0.2 − 1) ÷ 0.005 = 800（环系数下限 0.2 = 十年档）。
        /// 只在环系数 ≤ 0 / NaN 等异常入参上生效；正常入参一律经 <see cref="ArchetypeRules.RingYearCoefficient"/> 求值。
        /// 与 <see cref="ArchetypeRules.RingCoefficientMin"/> 的关系由单测锁定（改下限而不改本值会立刻红）。
        /// </summary>
        public const int MaxInvestmentFallback = 800;

        /// <summary>环 9 满档系数（= 150 万年年份的环系数）。只求值一次，避免每次算伤都走一遍 log10。</summary>
        private static readonly float s_fullRingCoefficient = ArchetypeRules.RingYearCoefficient(ArchetypeRules.RingCoefficientFullYear);

        // ---------------- 上限 ----------------

        /// <summary>
        /// 追平高环投入（未与魂力上限取 min 的原始值）：(环 9 系数 ÷ 本环系数 − 1) ÷ 每点伤害兑换。
        /// 环 9（系数 1.0）⇒ 0；环 8（8 万年，系数 ≈0.754）⇒ ≈65.2；环 1（423 年，系数 ≈0.314）⇒ ≈436.4。
        /// 入参年 ≤ 10 / NaN 时 <see cref="ArchetypeRules.RingYearCoefficient"/> 自身返回下限 0.2 ⇒ 800。
        /// </summary>
        public static float CatchUpInvestment(float ringYearOfSkill)
        {
            float coeff = ArchetypeRules.RingYearCoefficient(ringYearOfSkill);
            // 防御分支：ArchetypeRules 现口径恒返回 [0.2, 1.0]，不满足时按兜底（800）而不是除零/负数。
            if (float.IsNaN(coeff) || coeff <= 0f) return MaxInvestmentFallback;
            double ratio = (double)s_fullRingCoefficient / coeff;
            double catchUp = (ratio - 1.0) / DamagePerSpirit;
            if (double.IsNaN(catchUp) || catchUp <= 0.0) return 0f;
            if (catchUp > int.MaxValue) return int.MaxValue;
            return (float)catchUp;
        }

        /// <summary>
        /// 投入上限（整数魂力）= min(玩家魂力上限, 追平高环投入)，**向下取整**（绝不越过追平点）。
        /// 魂力上限 ≤ 0 / NaN ⇒ 0（没魂力就没得投）。
        /// </summary>
        public static int MaxInvestment(float ringYearOfSkill, float spiritMax)
        {
            if (float.IsNaN(spiritMax) || spiritMax <= 0f) return 0;
            double limit = Math.Min((double)spiritMax, CatchUpInvestment(ringYearOfSkill));
            if (double.IsNaN(limit) || limit <= 0.0) return 0;
            if (limit > int.MaxValue) return int.MaxValue;
            // 1e-4 只为吃掉 float→double 的尾差（如 65.00000001 不该被 floor 成 64）。
            return (int)Math.Floor(limit + 1e-4);
        }

        /// <summary>钳制任意入参到 [0, <see cref="MaxInvestment"/>]：负数 / 超上限一律收口。</summary>
        public static int ClampInvestment(int raw, float ringYearOfSkill, float spiritMax)
        {
            if (raw <= 0) return 0;
            int max = MaxInvestment(ringYearOfSkill, spiritMax);
            return raw > max ? max : raw;
        }

        // ---------------- 两段投入（伤害段 / CD 段）的别名与钳制 ----------------
        // 单值 API 与两段 API 是**同一套算术**：伤害段的上限口径就是原来的 MaxInvestment，
        // 唯一的差别是 CD 段另有独立封顶（MaxCooldownInvestment = 50）。禁止在调用方另写一份 min/floor。

        /// <summary>
        /// 伤害段投入上限 = <see cref="MaxInvestment"/> 的同义名（两段版命名）。
        /// 保留两个名字是因为既有单测/调用点用的是单值口径，不因拆分重构而漂移。
        /// </summary>
        public static int MaxDamageInvestment(float ringYearOfSkill, float spiritMax)
        {
            return MaxInvestment(ringYearOfSkill, spiritMax);
        }

        /// <summary>伤害段钳制到 [0, <see cref="MaxDamageInvestment"/>]（负数 / 超上限一律收口）。</summary>
        public static int ClampDamageInvestment(int raw, float ringYearOfSkill, float spiritMax)
        {
            return ClampInvestment(raw, ringYearOfSkill, spiritMax);
        }

        /// <summary>CD 段钳制到 [0, <see cref="MaxCooldownInvestment"/>]（负数收 0，60 → 50）。</summary>
        public static int ClampCooldownInvestment(int raw)
        {
            if (raw <= 0) return 0;
            return raw > MaxCooldownInvestment ? MaxCooldownInvestment : raw;
        }

        // ---------------- 加成 ----------------

        /// <summary>伤害增幅 = 1 + 0.005 × 投入（投入 ≤ 0 ⇒ 恰好 1f，未投入时逐位不变）。</summary>
        public static float DamageMultiplier(int investment)
        {
            if (investment <= 0) return 1f;
            return 1f + DamagePerSpirit * investment;
        }

        /// <summary>CD 减幅 = max(0.5, 1 − 0.01 × CD 段)（≤ 0 ⇒ 恰好 1f；50 点起触底 0.5 = <see cref="MaxCooldownInvestment"/>）。</summary>
        public static float CooldownMultiplier(int investment)
        {
            if (investment <= 0) return 1f;
            float mult = 1f - CooldownPerSpirit * investment;
            return mult < MinCooldownMultiplier ? MinCooldownMultiplier : mult;
        }

        // ---------------- 效果段类型（P1：位移 / 治疗也吃精调） ----------------
        // 效果段（= TuneEntry.Damage，历史字段名沿用）在不同类型技能上语义不同 ——
        //   伤害型 ⇒ 伤害倍率（CombatDamageApplier 消费，既有）；
        //   位移型 ⇒ **位移距离**倍率（TraversalRuntime.EffectiveDashDistance 消费）；
        //   治疗型 ⇒ **治疗量**倍率（SkillPayloadExecutor.ExecuteHealResource 消费）；
        //   其余   ⇒ 效果段不生效（仍可调 CD 段），面板给「暂不支持效果强化」提示。
        // 判定顺序 = 数据口径（**顺序不可调换**，逐条单测锁定）：
        //   ① delivery == dash_move ⇒ 位移（纯位移技也可带 apply_buff 附赠状态，仍算位移）；
        //   ② 有 heal_resource 载荷且**无**伤害族载荷 ⇒ 治疗；
        //   ③ 有伤害族载荷（damage / dot / launch_projectile，含 empower.attack_payload 嵌套）⇒ 伤害；
        //   ④ 其余 ⇒ 未支持。
        // 为什么「治疗 + 伤害」归伤害而不是治疗：一条效果段只能放大一处（基线唯一混合型 = W05_A03a，
        //   持续域 damage + 每 tick heal 4）；归伤害时面板显示「伤害」而治疗量**不**被放大 ⇒ 显示与实际一致，
        //   不会出现「面板写着伤害、治疗也偷偷涨 30%」的双倍放大。
        // 为什么 empower 的 attack_payload 必须计入：它不在 def.Payloads / plan.Payloads 里（旁表另存），
        //   漏了它 W01_A01a（赋能 + 剑气 = 纯伤害型）会被误判成「未支持」。

        /// <summary>伤害族载荷（放大伤害的那三种）。判定单源，禁在调用方散写三目。</summary>
        public static bool IsDamageFamilyPayload(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.Damage || kind == SkillPayloadKind.Dot || kind == SkillPayloadKind.LaunchProjectile;
        }

        /// <summary>治疗载荷（放大治疗量的那一种）。</summary>
        public static bool IsHealPayload(SkillPayloadKind kind)
        {
            return kind == SkillPayloadKind.HealResource;
        }

        /// <summary>
        /// 分类的**唯一顺序实现**（入参已归约成两个布尔）：先位移、再「治疗（无伤害）」、再伤害、最后未支持。
        /// 改顺序 = 改数据口径（W04_A01a 位移 + 伤害必须仍算位移；W05_A03a 治疗 + 伤害必须算伤害），单测锁定。
        /// </summary>
        public static TuneSkillKind Classify(SkillDelivery delivery, bool hasHealPayload, bool hasDamagePayload)
        {
            if (delivery == SkillDelivery.DashMove) return TuneSkillKind.Displacement;
            if (hasHealPayload && !hasDamagePayload) return TuneSkillKind.Heal;
            if (hasDamagePayload) return TuneSkillKind.Damage;
            return TuneSkillKind.Unsupported;
        }

        /// <summary>
        /// 按 V3 定义分类（含 empower.attack_payload 嵌套载荷）。null ⇒ <see cref="TuneSkillKind.Unsupported" />
        /// （不认识的定义一律不放大：宁可少放大，不可放大错的那一处）。
        /// </summary>
        public static TuneSkillKind ClassifyForTune(SkillDefV3 def)
        {
            if (def == null) return TuneSkillKind.Unsupported;
            bool heal = false;
            bool damage = false;
            ScanPayloadKinds(def.Payloads, ref heal, ref damage);
            if (def.Empower != null) ScanPayloadKind(def.Empower.AttackPayload, ref heal, ref damage);
            return Classify(def.Delivery, heal, damage);
        }

        /// <summary>
        /// 按**执行计划**分类（宿主唯一入口：面板 / dd_tune / 治疗闸都走这条）—— 与 def 版共用同一条
        /// <see cref="Classify" /> 顺序，只换成运行时可达的数据形态（plan.Payloads + plan.Extras.Empower.AttackPayload）。
        /// 为什么要 plan 版：面板拿 LearnedSkill 造不出 SkillDefV3（那要走 SkillDefinitionLookup 全库深拷贝），
        /// 而执行计划本来就已经在 SkillPrimitiveRunner 里缓存着；两版共用同一条顺序 ⇒ 不会分叉。
        /// </summary>
        public static TuneSkillKind ClassifyForTune(SkillPrimitivePlan plan)
        {
            if (plan == null) return TuneSkillKind.Unsupported;
            bool heal = false;
            bool damage = false;
            ScanPayloadKinds(plan.Payloads, ref heal, ref damage);
            if (plan.Extras != null && plan.Extras.Empower != null)
            {
                ScanPayloadKind(plan.Extras.Empower.AttackPayload, ref heal, ref damage);
            }
            return Classify(plan.Delivery.Kind, heal, damage);
        }

        private static void ScanPayloadKinds(IReadOnlyList<SkillDefPayloadV3> payloads, ref bool heal, ref bool damage)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++) ScanPayloadKind(payloads[i], ref heal, ref damage);
        }

        private static void ScanPayloadKinds(IReadOnlyList<PayloadPlan> payloads, ref bool heal, ref bool damage)
        {
            if (payloads == null) return;
            for (int i = 0; i < payloads.Count; i++)
            {
                PayloadPlan payload = payloads[i];
                if (payload == null) continue;
                if (IsHealPayload(payload.Kind)) heal = true;
                else if (IsDamageFamilyPayload(payload.Kind)) damage = true;
            }
        }

        private static void ScanPayloadKind(SkillDefPayloadV3 payload, ref bool heal, ref bool damage)
        {
            if (payload == null) return;
            if (IsHealPayload(payload.Kind)) heal = true;
            else if (IsDamageFamilyPayload(payload.Kind)) damage = true;
        }

        /// <summary>类型显示名（命令 / 提示用；词表单源，禁调用方自拼）：伤害 / 位移 / 治疗 / 未支持。</summary>
        public static string KindLabel(TuneSkillKind kind)
        {
            switch (kind)
            {
                case TuneSkillKind.Damage: return "伤害";
                case TuneSkillKind.Displacement: return "位移";
                case TuneSkillKind.Heal: return "治疗";
                default: return "未支持";
            }
        }

        /// <summary>
        /// 效果段在面板上的**段名**（UI 只打印，禁再写一套 if 链）：伤害 / 距离 / 治疗量；
        /// 未支持返回空串（该行整个不渲染，改显示「暂不支持效果强化」提示）。
        /// </summary>
        public static string EffectSegmentLabel(TuneSkillKind kind)
        {
            switch (kind)
            {
                case TuneSkillKind.Damage: return "伤害";
                case TuneSkillKind.Displacement: return "距离";
                case TuneSkillKind.Heal: return "治疗量";
                default: return "";
            }
        }

        /// <summary>该类型是否有「效果段」可调（未支持只有 CD 段）。</summary>
        public static bool HasEffectSegment(TuneSkillKind kind)
        {
            return kind != TuneSkillKind.Unsupported;
        }

        /// <summary>
        /// 倍率 → 百分比增量文本（1.3 ⇒ "+30%"，1.005 ⇒ "+0.5%"）。
        /// 为什么放 Core：位移/治疗行的「+30%」与「基础 → 精调后」两处数字必须同源，UI 里再写一份
        /// ×100 / 取整就是第二份公式（面板源码锁禁止 UI 出现规则算术）。NaN ⇒ 破折号（绝不猜一个数）。
        /// </summary>
        public static string PercentDeltaText(float multiplier)
        {
            if (float.IsNaN(multiplier)) return "—";
            float percent = (multiplier - 1f) * 100f;
            string sign = percent >= 0f ? "+" : "";
            return sign + percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>
        /// 效果段对**任意效果数值**的放大（位移米数 / 治疗量 / 伤害同一条乘区）：
        /// 未投入 ⇒ **原样返回 baseValue（逐位不变）**；投入 ⇒ baseValue × <see cref="DamageMultiplier" />。
        /// </summary>
        public static float ScaleEffectAmount(float baseValue, int investment)
        {
            if (investment <= 0) return baseValue;
            return baseValue * DamageMultiplier(investment);
        }

        /// <summary>
        /// 计划侧「基础回复量」= 主载荷表里全部 heal_resource 载荷的 amount 之和。
        /// <para>只算 amount 分量：ratio 型回复（按上限百分比回）没有绝对基础值 ⇒ 返回 0，面板只显示百分比
        /// （与「取不到基础 CD 就只显示倍率」同一条纪律：**绝不猜一个数**）。</para>
        /// <para>不计 empower.attack_payload 里的回复：那一份只有原文 params（无已解析 amount），
        /// 面板对该形态只显示百分比 —— 端口径宁可少显示，不在 UI 里另起一份参数解析。</para>
        /// </summary>
        public static float BaseHealAmount(SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan payload = plan.Payloads[i];
                if (payload == null || !IsHealPayload(payload.Kind)) continue;
                if (payload.Amount > 0f) sum += payload.Amount;
            }
            return sum;
        }

        /// <summary>
        /// 单发消耗 = 基础消耗 + 投入（投入 ≤ 0 ⇒ 原样返回 baseCost，含 0 费技）。
        /// 基础消耗为负/NaN 时按 0 收口后再加投入（绝不制造负消耗 = 白给魂力）。
        /// </summary>
        public static float EffectiveCost(float baseCost, int investment)
        {
            float baseValue = (float.IsNaN(baseCost) || baseCost < 0f) ? 0f : baseCost;
            if (investment <= 0) return baseValue;
            return baseValue + investment;
        }

        /// <summary>
        /// 两段版单发消耗 = 基础消耗 + 伤害段 + CD 段（两段都 ≤ 0 ⇒ **原样返回 baseCost**，逐位不变）。
        /// 基础消耗为负/NaN 时同样按 0 收口。总池不设额外上限（蓝条自然约束，玩家自己分配）。
        /// </summary>
        public static float EffectiveCost(float baseCost, int damageInvestment, int cooldownInvestment)
        {
            return EffectiveCost(EffectiveCost(baseCost, damageInvestment), cooldownInvestment);
        }

        // ---------------- 持久化编码（单键逗号分隔：`skillId:伤害段:CD段`） ----------------

        /// <summary>
        /// 解析存档串。两种段数都认（向后兼容）：
        ///   · 旧格式 `skillId:value` ⇒ Damage = value、Cooldown = 0（全部计入伤害段）；
        ///   · 新格式 `skillId:dmg:cd`。
        /// 契约：空串/空段/空 id/空段值/非整数/段数 ∉ {2,3} ⇒ 跳过；重复 id ⇒ 后者胜；
        /// 负数段按 0 收口，两段都 ≤ 0 ⇒ 视为「无投入」（同 id 的 0 值会移除先前条目，同样是后者胜）。
        /// 结果按 <see cref="StringComparer.Ordinal"/> 建表，不依赖插入顺序。
        /// </summary>
        public static Dictionary<string, TuneEntry> ParseTable(string raw)
        {
            var table = new Dictionary<string, TuneEntry>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(raw)) return table;

            string[] segments = raw.Split(',');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (string.IsNullOrEmpty(segment)) continue;

                string[] parts = segment.Split(':');
                if (parts.Length != 2 && parts.Length != 3) continue;   // 缺冒号 / 段数过多

                string id = parts[0].Trim();
                if (id.Length == 0) continue;

                int damage;
                if (!TryParseSegment(parts[1], out damage)) continue;    // 空值 / 非整数
                int cooldown = 0;
                if (parts.Length == 3 && !TryParseSegment(parts[2], out cooldown)) continue;

                if (damage < 0) damage = 0;
                if (cooldown < 0) cooldown = 0;
                if (damage == 0 && cooldown == 0)
                {
                    table.Remove(id);   // 后者胜：显式写 0/0 = 归零
                    continue;
                }
                table[id] = new TuneEntry(damage, cooldown);
            }
            return table;
        }

        /// <summary>解析单个数值段：空串/空白/非整数 ⇒ false（不抛异常）。</summary>
        private static bool TryParseSegment(string text, out int value)
        {
            value = 0;
            if (text == null) return false;
            string trimmed = text.Trim();
            if (trimmed.Length == 0) return false;
            return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// 序列化为存档串（幂等、确定）：格式恒为 `skillId:dmg:cd`，**只写任一段 &gt; 0 的条目**，
        /// 键按 Ordinal 排序 ⇒ 同一张表永远同一串。空表 / 全零表述 ⇒ 空串（调用方据此把键写成空值，而不是删键）。
        /// </summary>
        public static string FormatTable(IReadOnlyDictionary<string, TuneEntry> table)
        {
            if (table == null || table.Count == 0) return "";

            var keys = new List<string>(table.Count);
            foreach (KeyValuePair<string, TuneEntry> kv in table)
            {
                if (kv.Key == null || kv.Key.Length == 0 || kv.Value.IsEmpty) continue;
                keys.Add(kv.Key);
            }
            if (keys.Count == 0) return "";
            keys.Sort(StringComparer.Ordinal);

            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (sb.Length > 0) sb.Append(',');
                TuneEntry entry = table[keys[i]];
                int damage = entry.Damage > 0 ? entry.Damage : 0;
                int cooldown = entry.Cooldown > 0 ? entry.Cooldown : 0;
                sb.Append(keys[i]).Append(':').Append(damage.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(cooldown.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>读表（缺表 / 缺键 ⇒ 全零条目）。禁调用方自己 `TryGetValue` 后再决定默认值（默认值单源在此）。</summary>
        public static TuneEntry Get(IReadOnlyDictionary<string, TuneEntry> table, string skillId)
        {
            if (table == null || string.IsNullOrEmpty(skillId)) return default(TuneEntry);
            TuneEntry entry;
            if (!table.TryGetValue(skillId, out entry)) return default(TuneEntry);
            return new TuneEntry(entry.Damage > 0 ? entry.Damage : 0, entry.Cooldown > 0 ? entry.Cooldown : 0);
        }

        // ---------------- 环位显示名（面板「10 万年魂环」一栏，词表单源转调） ----------------

        /// <summary>
        /// 魂环档位显示名（UI 专用，零算术）：年 ≤ 0 ⇒ <c>未关联魂环</c>；否则 =
        /// <see cref="MonsterScalingRules.TierName"/> + <c>魂环</c>（词表单源 <see cref="MonsterScalingRules.RingTierNames"/>）。
        /// 为什么放这里：UI 层不得自带「十年/百年/千年…」if 链（第二份档位边界 = 显示与掉落分档漂移的开始）。
        /// </summary>
        public static string RingLabel(int ringYear)
        {
            if (ringYear <= 0) return "未关联魂环";
            return MonsterScalingRules.TierName(ringYear) + "魂环";
        }

        // ---------------- Rested 状态名（宿主按状态效果名判定，口径单源在此，便于直测） ----------------

        /// <summary>
        /// 原版「休息中」状态效果的可接受名字：prefab 名 <c>SE_Rested</c> / m_name 的本地化键 <c>$se_rested</c> /
        /// 简名 <c>Rested</c>。三者在不同读取口径（资产名 vs m_name）下都可能出现，故全部接受，避免漏判。
        /// </summary>
        public static readonly string[] RestedStatusNames = { "SE_Rested", "Rested", "$se_rested" };

        /// <summary>
        /// 状态效果名是否等于「休息中」。容忍 Unity 克隆后缀 <c>(Clone)</c>（SEMan 添加时会 Instantiate 一份）。
        /// </summary>
        public static bool IsRestedStatusName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim();
            const string cloneSuffix = "(Clone)";
            if (n.EndsWith(cloneSuffix, StringComparison.Ordinal))
            {
                n = n.Substring(0, n.Length - cloneSuffix.Length).Trim();
            }
            for (int i = 0; i < RestedStatusNames.Length; i++)
            {
                if (string.Equals(n, RestedStatusNames[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }


    /// <summary>
    /// 精调「效果段」（= <see cref="TuneEntry.Damage" /> 那一段，历史字段名沿用）在不同技能类型上的语义：
    /// <see cref="Damage" /> 放大伤害、<see cref="Displacement" /> 放大位移距离、<see cref="Heal" /> 放大治疗量，
    /// <see cref="Unsupported" /> 效果段不生效（面板只给 CD 段 + 提示）。
    /// <para>分类单源 = <see cref="TuneInvestmentRules.ClassifyForTune(SkillDefV3)" />（顺序见该文件注释）；
    /// 本枚举只承载「类型」这一件事，不承载任何数值。</para>
    /// </summary>
    public enum TuneSkillKind
    {
        Damage,
        Displacement,
        Heal,
        Unsupported
    }

    /// <summary>
    /// 单条精调档位（两段）= 某技能上玩家手动分配的两段投入。
    /// 字段语义：值 = 该段已投入的**整数魂力点数**（≥ 0）。不可变值类型：解析/钳制一律造新值，禁就地改。
    /// </summary>
    public struct TuneEntry
    {
        /// <summary>伤害段投入点数（+0.5% 伤害/点）。</summary>
        public int Damage;

        /// <summary>CD 段投入点数（−1% 冷却/点，上限 50）。</summary>
        public int Cooldown;

        public TuneEntry(int damage, int cooldown)
        {
            Damage = damage > 0 ? damage : 0;
            Cooldown = cooldown > 0 ? cooldown : 0;
        }

        /// <summary>两段之和（0 = 空条目，序列化时跳过）。</summary>
        public int Total { get { return Damage + Cooldown; } }

        /// <summary>两段都 ≤ 0（= 无投入，不写存档）。</summary>
        public bool IsEmpty { get { return Damage <= 0 && Cooldown <= 0; } }

        public override string ToString()
        {
            return Damage.ToString(CultureInfo.InvariantCulture) + ":" + Cooldown.ToString(CultureInfo.InvariantCulture);
        }
    }
}
