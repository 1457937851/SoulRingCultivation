using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // 探针波 A（高 ROI 子集）的**纯格式化 / 派生规则**（零 Unity / 零 BepInEx / 零状态 / 零 IO）。
    //
    // 职责边界：本文件只回答「一段运行时数据该被渲染成什么文本」，不读任何运行时账本、不改任何状态。
    // 宿主（src/ConsoleCommands.cs 的 dd_* 探针）负责取**运行时真实数据**（实例级 m_shared.m_icons /
    // 生物身上的 AffixCsv / transform.localScale / SkillToggleRuntime 快照 / 段计划 — 段计划面已随 legacy 退役批·R2 删除），
    // 取到后一律交给本类格式化 ⇒ 格式化口径可被 xUnit 值锁钉死（探针只做「取值 + 打印」，禁在探针里拼格式）。
    //
    // 为什么放 Core：tests 工程只引用 Core（Unity 侧 ConsoleCommands 无法离线构造），
    // 把格式/派生逻辑下沉到 Core 是「探针也能有行为锁」的唯一路径（红线 7：存在性锁 != 行为锁）。
    //
    // 红线遵守：零新 cfg / schema / ZDO / RPC / CSV 键；不改任何产品行为；不碰日志级别。
    // ============================================================================================

    /// <summary>探针波 A 的纯格式化规则（dd_inv 图标 / 词缀条数 / 体型 / 采样统计 / 段计划摘要）。</summary>
    public static class ProbeFormatRules
    {
        /// <summary>空串/null ⇒ <see cref="NoneToken"/>，否则原样（探针可选标识统一口径，如 skill=/tag=）。</summary>
        public static string NoneIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? NoneToken : value;
        }

        /// <summary>空态显式标记（简报红线 3：空态/未找到一律显式标记，禁静默空输出）。</summary>
        public const string NoneToken = "none";

        /// <summary>多值分隔符（图标清单 / 采样逐只值）。</summary>
        public const char CsvSeparator = ',';

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------------- dd_inv：实例级图标清单（m_shared.m_icons → texture.name） ----------------

        /// <summary>
        /// 图标名清单 → 探针文本（顺序稳定 = 数组原序）。
        /// 空数组 / null 清单 ⇒ <see cref="NoneToken"/>；数组里某个 Sprite 缺 texture / 无名 ⇒ 该位写
        /// <see cref="NoneToken"/>（**不静默跳过**——跳过会让「第 2 个图标缺失」看起来像「只有一个图标」）。
        /// 多图标 ⇒ 逗号分隔全量输出（简报 §二.1）。
        /// </summary>
        public static string IconCsv(IList<string> textureNames)
        {
            if (textureNames == null || textureNames.Count == 0) return NoneToken;
            var sb = new StringBuilder();
            for (int i = 0; i < textureNames.Count; i++)
            {
                if (i > 0) sb.Append(CsvSeparator);
                string name = textureNames[i];
                sb.Append(string.IsNullOrEmpty(name) ? NoneToken : name);
            }
            return sb.ToString();
        }

        // ---------------- dd_nearest / dd_affix：词缀条数 + 体型 ----------------

        /// <summary>
        /// 生物身上**真实词缀串** → 条数。
        /// 走 <see cref="Affix.FromCsv"/>（战斗/HUD 同一份解析单源：未知 id 与空串都不计数），
        /// 保证探针报的条数与产品实际生效的词缀条数逐字一致（禁在探针里另写一份拆分规则）。
        /// </summary>
        public static int AffixCount(string affixCsv)
        {
            return Affix.FromCsv(affixCsv).Count;
        }

        /// <summary>词缀串回显：空 ⇒ <see cref="NoneToken"/>（显式空态，非空转义）。</summary>
        public static string AffixCsvText(string affixCsv)
        {
            return string.IsNullOrEmpty(affixCsv) ? NoneToken : affixCsv;
        }

        /// <summary>体型（目标生物 transform.localScale.x）→ 两位小数文本；脏值 ⇒ <see cref="NoneToken"/>（不打印 NaN）。
        /// 口径委托 <see cref="TwoDecimals"/>（体型与秒/距离共用同一份舍入规则，禁第二份实现）。</summary>
        public static string Scale(float scale)
        {
            return TwoDecimals(scale);
        }

        /// <summary>秒/距离等两位小数（探针里 onSeconds / cdRemaining 等统一口径）；脏值 ⇒ none。</summary>
        public static string TwoDecimals(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return NoneToken;
            return value.ToString("0.00", Inv);
        }

        // ---------------- dd_castqueue：补放窗口剩余（remaining） ----------------

        /// <summary>
        /// dd_castqueue 的 <c>remaining</c> 派生（**单源**）：<c>window - (now - pressAt)</c>，负值钳 0。
        ///
        /// 为什么在 Core：remaining 是 G27 #4/#5「补放窗口还剩多少」的核心量；留在宿主里就没有任何值锁
        /// （宿主 ConsoleCommands 无法离线构造）。符号/钳制一旦回归（例如写成 window + elapsed），
        /// 离线必须能抓住——本函数由 xUnit 逐值锁覆盖（正常剩余 / 恰到期 / 过期已久 / 脏值 none）。
        ///
        /// 口径不变量：与旧宿主内联实现逐字相同（钳 0 后交 <see cref="TwoDecimals"/>；NaN 传播 ⇒ none）。
        /// </summary>
        public static string CastQueueRemainingText(float pressAt, float now, float window)
        {
            float remaining = window - (now - pressAt);
            if (remaining < 0f) remaining = 0f;
            return TwoDecimals(remaining);
        }

        // ---------------- 探针波 B（dd_channelstate）：引导扣魂速率换算（W2b#1 drain 曲线） ----------------

        /// <summary>
        /// 引导期**每秒扣魂** = 每次刷剑基准魂力 × 曲线倍数 ÷ 刷剑间隔。
        ///
        /// 产品真值单源在宿主 `DdChargedSwords.Update`（drain = Max(5, Spirit) × mul，每 interval 一次）；
        /// 探针拿到的是**同一组运行期量**（基准 / 曲线倍数 / 间隔），换算放在 Core 才能被 xUnit 逐值锁住
        /// （波 A MAJ-2 教训：派生值留在宿主 = 零锁，符号翻转也能穿透）。退化输入（间隔 ≤0 / 非有限）
        /// ⇒ 0（不打印 NaN/Inf，探针红线 3）。
        /// </summary>
        public static float ChannelDrainPerSecond(float baseCost, float mul, float tickInterval)
        {
            if (float.IsNaN(baseCost) || float.IsInfinity(baseCost)) return 0f;
            if (float.IsNaN(mul) || float.IsInfinity(mul)) return 0f;
            if (!(tickInterval > 0f) || float.IsInfinity(tickInterval)) return 0f;
            float perSec = (baseCost * mul) / tickInterval;
            if (float.IsNaN(perSec) || float.IsInfinity(perSec)) return 0f;
            return perSec;
        }

        // ---------------- 探针波 B（dd_box）：容器格子的 customData 回显（B6） ----------------

        /// <summary>
        /// customData → `k=v k2=v2` 文本（空/未设 ⇒ 空串，调用方**不**写花括号）。
        /// 键按序数序排序：`Dictionary` 遍历顺序不稳定，排序后才能跨次逐字比对（判据要读「这一格带哪些键」）。
        /// </summary>
        public static string CustomDataText(IDictionary<string, string> data)
        {
            if (data == null || data.Count == 0) return "";
            var keys = new List<string>(data.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(keys[i]).Append('=').Append(data[keys[i]]);
            }
            return sb.ToString();
        }

        // ---------------- 探针波 B（dd_fields）：实体到期剩余（W2b#7） ----------------

        /// <summary>
        /// 实体到期剩余秒文本：<paramref name="expireAt"/> ≤0 或非有限 ⇒ none（= 无到期，显式标记）；
        /// 已过期 ⇒ 0.00（钳 0，不给负数）。与 <see cref="CastQueueRemainingText"/> 同族口径（钳 0 → 两位小数）。
        /// </summary>
        public static string ExpireIn(float expireAt, float now)
        {
            if (float.IsNaN(expireAt) || float.IsInfinity(expireAt)) return NoneToken;
            if (expireAt <= 0f) return NoneToken;
            float remaining = expireAt - now;
            if (float.IsNaN(remaining) || float.IsInfinity(remaining)) return NoneToken;
            if (remaining < 0f) remaining = 0f;
            return TwoDecimals(remaining);
        }

        // ---------------- 探针波 B（dd_skills）：赋能窗口「剩余/上限」（W2b#5） ----------------

        /// <summary>
        /// 赋能窗口文本（dd_skills 每槽 `empower=` 字段）：
        /// <list type="bullet">
        /// <item>未配置 empower 块 ⇒ 宿主直接写 none（不进本函数）；</item>
        /// <item>已武装且受次数约束 ⇒ `剩余/上限`（例 `3/4`；扣到 0 写 `0/4`）；</item>
        /// <item>已武装但纯时间窗（不限次数）⇒ `armed/inf`；</item>
        /// <item>已配置但当前没有活跃窗口 ⇒ `unarmed/上限`（上限未知/不限 ⇒ `unarmed/inf`）。</item>
        /// </list>
        ///
        /// **端内可达性（Spec 微补 m-5）**：`armed` 且 `remaining=0` 在客户端**不可达**——
        /// `SkillEmpowerRules.ShouldPrune` 对「次数用尽」判过期，读口 `TryPeek` 会先回收并返回 false，
        /// 于是「用完」在端内呈现为 `unarmed/上限`（与 HUD 小字消失同拍）。`0/上限` 只是本函数的
        /// **防御钳制态**（脏入参/直调），runbook 判据请按「逐 hit 递减 → 1/上限 → unarmed/上限」。
        /// 上限来自**定义库当前配置**（运行时账本 SkillEmpowerState 只存剩余次数，不存原始上限——
        /// 这是账本的既有形态，探针不改它）；剩余来自运行时段。
        /// </summary>
        public static string EmpowerText(bool armed, bool countLimited, int remaining, int windowCount)
        {
            string max = countLimited
                ? (windowCount < 0 ? 0 : windowCount).ToString(Inv)
                : "inf";
            if (!armed) return "unarmed/" + max;
            if (!countLimited) return "armed/" + max;
            return (remaining < 0 ? 0 : remaining).ToString(Inv) + "/" + max;
        }

        /// <summary>
        /// 最近一拍**实扣魂力** → **总倍数**（= 实扣 ÷ 基准；基准 ≤0 / 非有限 ⇒ 0）。
        ///
        /// **语义订正（Spec 微补 M-2）**：这不是「纯曲线倍数」，而是
        /// **曲线倍数 × 魂耗折价系数**——生产实扣走 `SkillSystem.SpendSpirit`，其内部按
        /// `TrueBodyRules.SpiritCostAfterDiscount(base, DdBuffs.Get(soul, SpiritCostPct))` 折扣
        /// （节魂被动 / 真身法杖 −50% / 魂骨 tb_stat_spirit_cost）。所以：
        /// · **不配曲线**时该值是「折价后的常数」（20% 节魂 ⇒ 0.80），**不能**用 `== 1.00` 当「未配置」判据；
        ///   正确判据是「**不随引导时长增长**」（折价是常数因子，曲线才有斜率）。
        /// · 需要精确曲线值（`1 + rate×t`）时必须先让 `SpiritCostPct = 0`。
        /// · 批 3 · P1-1 起负数 pct = **加价**（`-100` ⇒ ×2，钳 `[-200,100]`），所以本值 > 1 也是合法读数；
        ///   分母仍是同一 `baseCost`，禁把 >1 当异常。
        ///
        /// 为什么从实扣反推而不是再调一次求值器：`SkillChannelCurveRules.Evaluate` 在
        /// `src/SkillProjectiles.cs` 里必须**恰 1 处**（既有接线锁 SkillChannelDrainWiringLockTests /
        /// ChannelRangeVfxTests 双向钉住）。读「实际被扣掉的那一笔」既是最真的运行时段，也不新增求值点。
        /// </summary>
        public static float DrainMultiplierFromLastTick(float lastTickCost, float baseCost)
        {
            if (float.IsNaN(lastTickCost) || float.IsInfinity(lastTickCost)) return 0f;
            if (float.IsNaN(baseCost) || float.IsInfinity(baseCost) || baseCost <= 0f) return 0f;
            float mul = lastTickCost / baseCost;
            if (float.IsNaN(mul) || float.IsInfinity(mul)) return 0f;
            return mul;
        }

        /// <summary>换算结果的两位小数文本：脏值写 0.00（显式零值，判据要能读「恰好零」而不是 none）。</summary>
        public static string ChannelDrainPerSecText(float baseCost, float mul, float tickInterval)
        {
            return TwoDecimals(ChannelDrainPerSecond(baseCost, mul, tickInterval));
        }

        // ---------------- 探针波 B 微补（M-3）：dd_fields 的 bool → token 映射（下沉 Core 才有值锁） ----------------

        /// <summary>
        /// bool → `1`/`0`（dd_fields 的 `whileChanneling=` 字段）。
        ///
        /// 为什么下沉 Core：W2b#7 的核心判据就是「引导结束/打断 ⇒ whileChanneling 实体消失」，而宿主里
        /// `(bound ? "1" : "0")` 这种三元映射留在 ConsoleCommands 就只有存在性锁 —— 波 B Spec 审察的
        /// MS-3/MS-3b（域/弹道恒 "0"）两个变异**双双存活**即是实证。下沉后两侧分歧可离线值锁。
        /// </summary>
        public static string BoolToken(bool value)
        {
            return value ? "1" : "0";
        }

        /// <summary>施法者归属 → `self`/`other`（dd_fields 的 `owner=` 字段；判据 = 施法者身份，非坐标距离）。</summary>
        public static string OwnerToken(bool ownedByLocalPlayer)
        {
            return ownedByLocalPlayer ? "self" : "other";
        }

        /// <summary>
        /// 域/陷阱的 `lifetime=` → `whileChanneling`/`duration`。
        ///
        /// **语义订正（Spec 微补 m-2）**：域没有「声明形态」快照，本值来自**绑定实况**（与 `whileChanneling=`
        /// 同源）⇒ 声明了 whileChanneling 但生成时无引导的域会显示 `duration`（域的回落态不可见，已登记）。
        /// 弹道的三态声明形态（whileChanneling/seconds/default）走组件侧 `ProbeLifetimeMode`，不经本函数。
        /// </summary>
        public static string ZoneLifetimeToken(bool boundToChannel)
        {
            return boundToChannel ? "whileChanneling" : "duration";
        }

        // ---------------- 探针波 B 微补（B-1）：按归一化技能 id 查定义（dd_controldr） ----------------

        /// <summary>
        /// 在定义集合里按**归一化技能 id** 找下标（找到返回 0 基下标，找不到返回 −1）。
        ///
        /// 为什么需要：控制递减账本（<see cref="SkillControlDrRuntime.Key"/>）在**写入时**就把 skill id
        /// 归一成小写（<see cref="SkillControlDrRuntime.Key.NormalizeSkill"/> = Trim + ToLowerInvariant），
        /// 而定义库里的 `skill_id` 保留原大小写（CSV/自定义定义多为全大写，如 `S07_A05`）。
        /// 拿归一键去调 Ordinal 比较的查找会**整库 miss** ⇒ dd_controldr 的配置侧（ratio/window/immune_at）
        /// 对全部生产技能恒空（波 B Spec 审察 B-1 实锤）。
        ///
        /// 本函数把「两侧同口径归一后 Ordinal 比较」定为**唯一匹配口径**，放在 Core 才能被 xUnit 用
        /// 「大写库 ID + 小写查询键」的非默认 fixture 逐值锁死（波 A MAJ-1 教训：fixture 恰好同大小写则变异存活）。
        /// 只读纯函数：不排序、不改库内 id、不改账本写入侧。
        /// </summary>
        public static int IndexOfSkillIdNormalized(IList<SkillDefV3> defs, string skillId)
        {
            if (defs == null) return -1;
            string wanted = SkillControlDrRuntime.Key.NormalizeSkill(skillId);
            if (wanted.Length == 0) return -1;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null) continue;
                if (!string.Equals(SkillControlDrRuntime.Key.NormalizeSkill(def.SkillId), wanted, StringComparison.Ordinal)) continue;
                return i;
            }
            return -1;
        }

        // ---------------- dd_affixstat：采样统计（min / max / 逐只值） ----------------

        /// <summary>
        /// 采样统计结果：<see cref="Text"/> 是机器可读行，Min/Max/Avg 供判据与测试。
        /// 用返回值承载三件套，避免三个 out 参数在调用方「声明了却不使用」的半死签名。
        /// </summary>
        public readonly struct AffixStat
        {
            public AffixStat(int min, int max, double avg, string text)
            {
                Min = min;
                Max = max;
                Avg = avg;
                Text = text;
            }

            public int Min { get; }
            public int Max { get; }
            public double Avg { get; }
            public string Text { get; }
        }

        /// <summary>
        /// 采样得到的 affixCount 序列 → "min=X max=Y avg=Z.ZZ"（顺序固定，机器可读）。
        /// 空序列 ⇒ <c>Text == ""</c> 且三个数值均为 0（调用方据此打 <see cref="NoneToken"/> 或跳过该行）。
        /// </summary>
        public static AffixStat AffixStatSummary(IList<int> counts)
        {
            if (counts == null || counts.Count == 0) return new AffixStat(0, 0, 0d, "");
            int min = int.MaxValue;
            int max = int.MinValue;
            long sum = 0;
            for (int i = 0; i < counts.Count; i++)
            {
                int c = counts[i];
                if (c < min) min = c;
                if (c > max) max = c;
                sum += c;
            }
            double avg = (double)sum / counts.Count;
            return new AffixStat(min, max, avg,
                "min=" + min.ToString(Inv) + " max=" + max.ToString(Inv)
                + " avg=" + avg.ToString("0.00", Inv));
        }

        /// <summary>逐只采样值 → "3,4,5"（顺序 = 采样顺序，不做排序：排序会抹掉「区间漂移」的时间信息）。</summary>
        public static string AffixStatSamples(IList<int> counts)
        {
            if (counts == null || counts.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < counts.Count; i++)
            {
                if (i > 0) sb.Append(CsvSeparator);
                sb.Append(counts[i].ToString(Inv));
            }
            return sb.ToString();
        }

        // ---------------- dd_caststate：段计划摘要（planDigest） ----------------

        /// <summary>
        /// 段计划摘要（8 位小写十六进制，稳定哈希）：把「本定义各段**实际会执行**的载荷关键参数」拼成规范串后
        /// 做 FNV-1a 32 位散列。
        ///
        /// 为什么这么设计（简报 §二.5「须能区分『第 2 段用自己的 radius』与『抄第 1 段』」）：
        ///   · 逐段独立取指纹 ⇒ 第 2 段有覆盖时它与第 1 段/主定义的指纹必然不同；没有覆盖时该段回落主定义
        ///     ⇒ 摘要与「未配置段覆盖」逐字相同（这正是「抄第 1 段」的可观测形态）；
        ///   · 参与散列的字段 = PayloadPlan 的**执行期数值**（radius / amount / duration / interval / value /
        ///     ratio / scale / count），不含作者名/描述等无关字段 ⇒ 改无关字段摘要不变，改段参数摘要必变。
        ///
        /// 不变量：同一份运行时数据多次调用结果逐字相同（无时间戳、无字典遍历序、无区域设置依赖）。
        /// </summary>
        /// <param name="mainPlan">主定义计划（提供段数/窗口/未覆盖段的回落载荷）。null ⇒ <see cref="NoneToken"/>。</param>
        /// <param name="segmentCount">段数（≥1；&lt;1 按 1 处理）。</param>
        /// <param name="segmentPlans">段计划数组（下标 i-1 = 第 i 段；null 槽位 = 该段未覆盖 ⇒ 回落主计划）。</param>
        public static string PlanDigest(SkillPrimitivePlan mainPlan, int segmentCount, IList<SkillPrimitivePlan> segmentPlans)
        {
            if (mainPlan == null) return NoneToken;
            if (segmentCount < 1) segmentCount = 1;

            var sb = new StringBuilder(256);
            sb.Append("seg=").Append(segmentCount.ToString(Inv));
            for (int index = 1; index <= segmentCount; index++)
            {
                SkillPrimitivePlan plan = mainPlan;
                int slot = index - 1;
                if (segmentPlans != null && slot < segmentPlans.Count && segmentPlans[slot] != null)
                    plan = segmentPlans[slot];
                sb.Append('|').Append(index.ToString(Inv)).Append(':');
                AppendPayloadFingerprint(sb, plan);
            }
            return Fnv1a32Hex(sb.ToString());
        }

        /// <summary>载荷指纹主体（单段；值为 null 时写 '-'，表示「无载荷」也是一种可区分状态）。</summary>
        private static void AppendPayloadFingerprint(StringBuilder sb, SkillPrimitivePlan plan)
        {
            if (plan == null || plan.Payloads == null || plan.Payloads.Count == 0)
            {
                sb.Append('-');
                return;
            }
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                PayloadPlan p = plan.Payloads[i];
                if (p == null) continue;
                if (i > 0) sb.Append(',');
                sb.Append(p.Kind.ToString()).Append('/')
                  .Append(Raw(p.Radius)).Append('/')
                  .Append(Raw(p.Amount)).Append('/')
                  .Append(Raw(p.Duration)).Append('/')
                  .Append(Raw(p.Interval)).Append('/')
                  .Append(Raw(p.Value)).Append('/')
                  .Append(Raw(p.Ratio)).Append('/')
                  .Append(Raw(p.Scale)).Append('/')
                  .Append(p.Count.ToString(Inv));
            }
        }

        /// <summary>浮点原文（R 格式 = 可无损往返，跨平台/跨区域设置逐字稳定）。</summary>
        private static string Raw(float value)
        {
            return value.ToString("R", Inv);
        }

        /// <summary>FNV-1a 32 位 → 8 位小写十六进制（纯 ASCII 输入，逐字符两字节参与，零分配）。</summary>
        private static string Fnv1a32Hex(string text)
        {
            uint hash = 2166136261u;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                hash ^= (byte)(ch & 0xFF);
                hash *= 16777619u;
                hash ^= (byte)((ch >> 8) & 0xFF);
                hash *= 16777619u;
            }
            return hash.ToString("x8", Inv);
        }
    }
}
