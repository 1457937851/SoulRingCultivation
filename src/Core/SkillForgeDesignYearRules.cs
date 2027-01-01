using System;
using System.Collections.Generic;
using System.Globalization;

namespace DouluoDalu
{
    // ============================================================================================
    // 积分片 c（2026-12-10）· A3 收口：工坊面板「设计年份 / 魂技位 / 加成项」的**文案与判定单源**。
    //
    // 为什么单独建类（而不是写在面板里）：面板跑在 Unity 进程，xUnit 进不去；而「两上限告知」「牵制提示」
    // 「超限额外积分越界」全是**算术 + 文案**，写死在面板里就只剩源码字面量可锁（看不到算错）。
    // 本类全纯函数、零 Unity / BepInEx 引用，xUnit 直接断言。
    //
    // 口径来源（禁在本文件另立第二份）：
    //   · 槽原始上限 ⇒ SkillForgeIntegralRules.SlotCap（cfg 实机值，宿主注入 SlotCapResolver）
    //   · 环系数     ⇒ ArchetypeRules.RingYearCoefficient（转调，不抄公式）
    //   · 牵制系数   ⇒ SkillBoostRules.RestraintFactor（与运行期兑现同一份实现）
    //   · 额度拆分   ⇒ SkillForgeIntegralRules.QuotaBreakdown（基础 + 正常年份 + 超限额外）
    //   · 加成项费率 ⇒ SkillBoostRules.Multiplier / PercentPerPoint
    //
    // 尘拍板口径（spec §15 二）：**额外积分一律按原始上限算**（体质抬高的二段上限不该削减超限奖励）；
    // 体质后二段上限只是**震荡阈值**告知——两条上限必须分别讲清楚，玩家才知道「填到哪会死」。
    // ============================================================================================

    /// <summary>设计年份 / 魂技位 / 加成项 的面板文案与判定（纯逻辑，UI 只渲染字符串）。</summary>
    public static class SkillForgeDesignYearRules
    {
        /// <summary>魂技位数（真源 = SkillSlotRules.MaxSlots，禁另写 9）。</summary>
        public static int SlotCount { get { return SkillSlotRules.MaxSlots; } }

        /// <summary>
        /// 下拉选项文案：「第 3 档 · 上限 300 年（服务器当前）」。上限取 cfg 实机值（<see cref="SkillForgeIntegralRules.SlotCap"/>），
        /// 不读编译期出厂值——房主改过各槽吸收上限时，面板必须显示**实机**上限（摸底歧义 6）。
        /// <para>2026-12-21 基础卡文案批（尘拍板）：字段「魂技位」改名「预设魂环年限」，下拉项统一叫「第 N 档」，
        /// 并明示上限是「服务器当前」（房主改 cfg 后会变）——不写「魂技位」以免与玩家吸到的魂环混淆。</para>
        /// </summary>
        public static string SlotOptionLabel(int slot)
        {
            int cap = SkillForgeIntegralRules.SlotCap(slot);
            return "第 " + slot.ToString(CultureInfo.InvariantCulture) + " 档 · 上限 "
                + cap.ToString(CultureInfo.InvariantCulture) + " 年（服务器当前）";
        }

        /// <summary>全部魂技位下拉选项（声明序 = 1..SlotCount）。</summary>
        public static IReadOnlyList<string> SlotOptions()
        {
            var list = new List<string>(SlotCount);
            for (int slot = 1; slot <= SlotCount; slot++) list.Add(SlotOptionLabel(slot));
            return list;
        }

        /// <summary>当前魂技位（def.Slot；0/越界 ⇒ 1 —— 与 SlotCap 对 slot&lt;1 的钳制同口径）。</summary>
        public static int ClampSlot(int slot)
        {
            if (slot < 1) return 1;
            if (slot > SlotCount) return SlotCount;
            return slot;
        }

        /// <summary>
        /// **两上限告知**（尘明确要求）：①槽原始上限（CapForSlot，超限额外积分按它算）
        /// ②体质后二段上限（AbsorbCapWithBonus，**超过它才震荡**）。
        /// <para><paramref name="bonusCap"/> 由面板喂 SoulState.AbsorbCapWithBonusForSlot（宿主值，Core 不自己读）；
        /// ≤ 0 / NaN ⇒ 只说原始上限（并显式说明「体质加成读不到」），绝不编一个数。</para>
        /// </summary>
        public static string CapsNote(int slot, float bonusCap)
        {
            int s = ClampSlot(slot);
            int raw = SkillForgeIntegralRules.SlotCap(s);
            string head = "这一档的上限：原始 " + raw.ToString(CultureInfo.InvariantCulture) + " 年（超限额外积分按它算）";
            if (!float.IsFinite(bonusCap) || bonusCap <= 0f)
            {
                return head + "；体质后二段上限读不到（超过它才震荡，以实际角色面板为准）";
            }
            int bonus = (int)Math.Floor(bonusCap);
            return head + " / 体质后 " + bonus.ToString(CultureInfo.InvariantCulture)
                + " 年（超过它才震荡）";
        }

        /// <summary>
        /// **牵制提示**：设计年份 &gt; 实际环年份 ⇒ 该魂技受当前魂等级牵制只能发挥 X%。
        /// <para><paramref name="actualYear"/> 由面板喂玩家**实际吸到的环年份**（SoulState.Local.Rings 各槽），
        /// 不是 EffectiveRingYear —— 新建未装备技能没有 LearnedSkill（M6 喂值契约）。</para>
        /// <para>≤ 0（未装备 / 读不到）⇒ 按槽原始上限算（不误报牵制）；设计年份 ≤ 实际 ⇒ null（不渲染，零噪声）。</para>
        /// </summary>
        public static string RestraintNote(int designYear, int slot, int actualYear)
        {
            int s = ClampSlot(slot);
            int cap = SkillForgeIntegralRules.SlotCap(s);
            int design = designYear > 0 ? designYear : cap;
            int actual = actualYear > 0 ? actualYear : cap;
            if (actual >= design) return null;
            float factor = SkillBoostRules.RestraintFactor(actual, design);
            if (!(factor < 1f)) return null;
            // 基础卡文案批（2026-12-21 · FINAL-copy-spec §4）：去「受当前魂等级牵制」黑话，点名「额外强化项」
            // 才是被打折的那部分，并说死「基础伤害按实际环年份系数算，不受这条影响」。
            return "超限年份 " + design.ToString(CultureInfo.InvariantCulture) + " 年 > 实际环年份 "
                + actual.ToString(CultureInfo.InvariantCulture) + " 年 ⇒「额外强化项」只能发挥 "
                + Pct(factor) + "%（基础伤害按实际环年份系数算，不受这条影响）。";
        }

        // ============================================================================================
        // 2026-12-22 年份额度改造 · 超限爆死提示
        //
        // 背景：额度公式改成「年份 = 额度」（额度 = 8 + 6.5 × T(年)），设计年份可以填得远超这一档的吸收上限。
        // 这个年份只是**设计额度**（不是真的要去吸的环年份）；但真拿同年的环硬吸会吃灵魂震荡——
        // 本方法按 SoulShockRules 单源现算震荡代价（H(槽位) × f(R)，见 §3.5）。
        // 数字全部现调单源（禁抄字面量）：SlotCap / DamageRatio / PerRoundDamage / RoundCount / 档位阈值。
        // ============================================================================================

        /// <summary>
        /// 超限爆死提示（面板「超限年份」输入框下方那一行）：只有 overAbsorbYear &gt; 这一档上限才出，否则 null（零噪声）。
        /// <para>数字全部现调单源（禁抄字面量）：档位阈值 = <see cref="SoulShockRules.Tier1MaxRatio"/> /
        /// <see cref="SoulShockRules.Tier2MaxRatio"/>；单轮比例 = <see cref="SoulShockRules.DamageRatio"/>
        /// （2026-12-30 起为分段线性 f(R)，不再是四档表）；单轮点数 = <see cref="SoulShockRules.PerRoundDamage"/>
        /// （= H(槽位) × f(R)，不再乘最大生命、无固定真伤项）；轮数 = <see cref="SoulShockRules.RoundCount"/>：</para>
        /// <list type="bullet">
        /// <item>R ≤ Tier1（轻档）：血量够能挺过去。</item>
        /// <item>Tier1 &lt; R ≤ Tier2（中档）：血量不够会爆体致死。</item>
        /// <item>R &gt; Tier2（<paramref name="fatal"/> = true）：**重档**（旗标名沿用旧名，语义已从「必死」改为「重档」）——
        /// 直接按档位阈值单源判定（不再间接用「4 轮合计≥100%」推）。</item>
        /// </list>
        /// <para><paramref name="fatal"/> = <c>ratio &gt; Tier2MaxRatio ‖ 合计 ≥ 1</c>（两条都判，RoundCount 改动不脱钩）。</para>
        /// <para><b>口径提醒（审核 M1）</b>：本方法的 R 与点数拿的都是**原始槽上限**（<see cref="SkillForgeIntegralRules.SlotCap"/>），
        /// 而运行期震荡阈值是**体质二段上限**（<c>AbsorbCapWithBonus</c>，见上方 <see cref="CapsNote"/>）——
        /// 有体质加成时震荡阈值更高、实际伤害更轻甚至不震荡 ⇒ 文案尾部明说「按原始上限算的最坏情况」以消解两行矛盾。</para>
        /// </summary>
        public static string OverLimitShockNote(int overAbsorbYear, int slot, out bool fatal)
        {
            fatal = false;
            if (overAbsorbYear <= 0) return null;
            int s = ClampSlot(slot);
            int cap = SkillForgeIntegralRules.SlotCap(s);
            if (cap <= 0 || overAbsorbYear <= cap) return null;

            float damageRatio = SoulShockRules.DamageRatio(overAbsorbYear, cap);
            if (!(damageRatio > 0f)) return null;
            float ratio = (float)overAbsorbYear / cap;
            int rounds = SoulShockRules.RoundCount;
            float perRound = SoulShockRules.PerRoundDamage(overAbsorbYear, cap, s);
            float totalRatio = damageRatio * rounds;          // 4 轮合计占 H 的倍数
            float totalDamage = perRound * rounds;

            // N4（审核）＋ O-4(c)（2026-12-30 已裁决）：
            //   light  = R ≤ Tier1MaxRatio 且 四轮合计 < 1×H
            //   fatal  = R > Tier2MaxRatio 或 四轮合计 ≥ 1×H  ——「重档」（不再是「必死」；旗标名不改）
            //   medium = 其余
            // 两条条件都判（RoundCount / f 锚点改动不脱钩）。订正（旧注释有误）：
            //   「totalRatio ≥ 1 等价于 R > 1.85」不成立——分段线性化后
            //   4×f(R) ≥ 1 ⇔ f(R) ≥ 0.25 ⇔ R ≈ 1.67（落在 Tier2..Tier3 段内），既非 1.85 也与 R > 1.55 不等价；
            //   重档边界以 fatal 的第一条件 R > Tier2MaxRatio（1.55）为准。
            bool light = ratio <= SoulShockRules.Tier1MaxRatio && totalRatio < 1f;
            fatal = ratio > SoulShockRules.Tier2MaxRatio || totalRatio >= 1f;
            bool medium = !light && !fatal;

            string head = "⚠ 超限年份 " + overAbsorbYear.ToString(CultureInfo.InvariantCulture) + " 年（这一档上限 "
                + cap.ToString(CultureInfo.InvariantCulture) + " 年的 " + Fmt(ratio) + " 倍）：";
            string body = "真拿同年份的魂环硬吸会灵魂震荡 " + rounds.ToString(CultureInfo.InvariantCulture) + " 轮，每轮扣 "
                + Fmt(perRound) + " 点真伤（合计约 " + Fmt(totalDamage) + " 点；先扣护盾再扣真伤、无视护甲）";
            string verdict;
            if (light) verdict = "，血量够能挺过去。";
            else if (medium) verdict = "—— 血量不够会爆体致死。";
            else
            {
                // 重档合计倍数 K = RoundCount × f(Tier2MaxRatio) 现算（当前锚点下 = 0.84），禁手写
                float heavyMultiple = rounds * SoulShockRules.DamageRatio(SoulShockRules.Tier2MaxRatio);
                verdict = "—— 重档：" + rounds.ToString(CultureInfo.InvariantCulture) + " 轮合计超过基准血量 H 的 "
                    + Fmt(heavyMultiple) + " 倍，多数构筑扛不住；实际生死看你当前血量/护盾与角色面板的动态上限。";
            }
            return head + body + verdict + "这里的年份只是设计额度（不是真要去吸的环）；真拿同年的环来吸就按上述震荡算。"
                + "（注意：以上按原始上限算，是没体质加成时的最坏情况；你有体质加成时震荡阈值更高（见上方两上限行），伤害会更轻甚至不震荡。）";
        }

        // ============================================================================================
        // 基础卡文案批（2026-12-21 · FINAL-copy-spec §3）：档位（slot）↔ 必得环（fixed_ring）联动提示。
        //
        // 为什么放 Core：5 种情况全是「两个整数 + 两档上限」的纯判定，面板只 render；放这里 xUnit 可逐分支直测
        // （含「远 = 差 ≥2 档才黄字」的边界）。文案与面板 BuildHintRow/BuildWarnHintRow 一一对应：
        // Warn=true ⇒ 黄字警示行；false ⇒ 常灰提示行。
        // ============================================================================================

        /// <summary>
        /// 挂在「预设魂环年限」下方的主联动提示（5 种情况：没设必得环 / 档位=必得环 / 差 1 档 / 档位高于必得环
        /// 且差 ≥2（黄）/ 档位低于必得环且差 ≥2（黄））。
        /// </summary>
        /// <param name="slot">def.Slot（0/越界钳到 1..SlotCount）</param>
        /// <param name="fixedRing">def.FixedRing（0 = 没设；7 保留给武魂真身，照常参与比较）</param>
        /// <param name="warn">true ⇒ 该句应渲染为黄字警示行（只出现在差 ≥2 档的两种「远」情形）</param>
        public static string SlotFixedRingHint(int slot, int fixedRing, out bool warn)
        {
            warn = false;
            int s = ClampSlot(slot);
            string a = s.ToString(CultureInfo.InvariantCulture);
            string x = SkillForgeIntegralRules.SlotCap(s).ToString(CultureInfo.InvariantCulture);
            if (fixedRing < 1)
            {
                return "还没设「指定第几环必得」—— 这条技能走随机抽签，第几环拿到不一定（从「指定第几环进随机池」那一环起才可能抽到）。";
            }
            int b = fixedRing > SlotCount ? SlotCount : fixedRing;
            string bb = b.ToString(CultureInfo.InvariantCulture);
            string y = SkillForgeIntegralRules.SlotCap(b).ToString(CultureInfo.InvariantCulture);
            if (s == b)
            {
                return "档位和必得环一致：借第 " + a + " 档上限 " + x + " 年算额度，并在第 " + a + " 环必得。";
            }
            if (Math.Abs(s - b) == 1)
            {
                return "档位是第 " + a + " 档（上限 " + x + " 年），但必得环是第 " + bb + " 环（上限 " + y
                    + " 年）—— 额度按第 " + a + " 档借，技能在第 " + bb + " 环必得。";
            }
            warn = true;
            if (s > b)
            {
                return "⚠ 档位（第 " + a + " 档，上限 " + x + " 年）远高于必得环（第 " + bb + " 环，上限 " + y
                    + " 年）：超限更难达成、能买的强化项更少，且「额外强化项」会被牵制打折。基础伤害按玩家实际吸到的环年份算，跟档位无关。";
            }
            return "⚠ 档位（第 " + a + " 档，上限 " + x + " 年）远低于必得环（第 " + bb + " 环，上限 " + y
                + " 年）：额度借低了，能拿的积分偏少；技能实际在第 " + bb + " 环拿到。";
        }

        /// <summary>
        /// 挂在「指定第几环必得」下方的**镜像提示**（§3 末段 · 尘拍「镜像提示 = 开」）：
        /// 已设必得环 ⇒「它的额度档位是第 A 档（上限 X 年）」（与必得环不一致时同样按黄字口径 warn=true）；
        /// 没设（fixed_ring &lt; 1）⇒ null（不显示——与上方主提示同一事实，主提示已说清）。
        /// </summary>
        public static string FixedRingMirrorHint(int slot, int fixedRing, out bool warn)
        {
            warn = false;
            if (fixedRing < 1) return null;
            int s = ClampSlot(slot);
            string x = SkillForgeIntegralRules.SlotCap(s).ToString(CultureInfo.InvariantCulture);
            int b = fixedRing > SlotCount ? SlotCount : fixedRing;
            if (s != b) warn = true;
            return "它的额度档位是第 " + s.ToString(CultureInfo.InvariantCulture) + " 档（上限 " + x + " 年）";
        }

        /// <summary>
        /// 额度拆分告知：「设计年份 400 年 ⇒ 正常年份积分 1.9 + 超限额外积分 13（可全部分配给加成项）」。
        /// 缺省（0）时明确说「= 槽原始上限，满正常年份无超限」，避免玩家以为没算。
        /// <para>数值配置批 b（spec §20 E11）：尾接**上下界原因句**——超额是随**当前世界槽上限**变的，
        /// 玩家看到数值跳动时必须知道是「位面差距」而不是「技能被削」。原因句单源在
        /// <see cref="OverQuotaReasonNote"/>（面板禁自拼）。</para>
        /// </summary>
        public static string QuotaNote(int slot, int designYear)
        {
            int s = ClampSlot(slot);
            float baseScore, yearQuota, overQuota;
            SkillForgeIntegralRules.QuotaBreakdown(s, designYear, out baseScore, out yearQuota, out overQuota);
            int cap = SkillForgeIntegralRules.SlotCap(s);
            int design = designYear > 0 ? designYear : cap;
            // 基础卡文案批 · 第 2 轮（2026-12-21）：派生句统一新术语（设计年份→超限年份 / 加成项→额外强化项 /
            // 槽原始上限→这一档上限 / 分配量→投入积分数）。数字与含义零改动，只换词改说法。
            string head = designYear > 0
                ? "超限年份 " + design.ToString(CultureInfo.InvariantCulture) + " 年"
                : "没填超限年份（= 按这一档上限 " + cap.ToString(CultureInfo.InvariantCulture) + " 年，无超限）";
            return head + " ⇒ 正常年份积分 " + Fmt(yearQuota) + " + 超限额外积分 " + Fmt(overQuota)
                + "（超限额外积分只能用来买额外强化项）" + OverQuotaReasonNote(s, designYear);
        }

        /// <summary>
        /// **超额涨跌原因句**（spec §19 五 / §20 E11；纯算术 + 两句中文，零新状态）：
        /// <list type="bullet">
        /// <item>设计年份 &gt; 当前世界槽上限（下界位面）⇒「低于你设定 ⇒ 超额额外 +N」：
        /// 设计越超上本世界的年限，拿到的超限分越多（但环年份低、兑现打折）。</item>
        /// <item>设计年份 ≤ 当前世界槽上限（上界位面）⇒「高于/不低于你设定 ⇒ 无超额额外（上界）」：
        /// 去更高年限的世界里，你这张卡原本能拿的超限分就没了。</item>
        /// <item>设计年份缺省（0）⇒ 文案区分：恒不超限，不是被削。</item>
        /// </list>
        /// <para>调用方：<see cref="QuotaNote"/> 固定尾接；面板只渲染不拼字。</para>
        /// </summary>
        public static string OverQuotaReasonNote(int slot, int designYear)
        {
            int s = ClampSlot(slot);
            int cap = SkillForgeIntegralRules.SlotCap(s);
            string slotText = "当前世界第 " + s.ToString(CultureInfo.InvariantCulture) + " 环位年限上限 "
                + cap.ToString(CultureInfo.InvariantCulture) + " 年";
            if (designYear <= 0)
            {
                return "；" + slotText + "（没填超限年份 = 按该上限 ⇒ 恒无超额额外，不是被削）";
            }
            float baseScore, yearQuota, overQuota;
            SkillForgeIntegralRules.QuotaBreakdown(s, designYear, out baseScore, out yearQuota, out overQuota);
            string designText = designYear.ToString(CultureInfo.InvariantCulture) + " 年";
            if (designYear > cap)
            {
                return "；" + slotText + "，低于你设定时 " + designText + " ⇒ 超额额外 +"
                    + Fmt(overQuota);
            }
            return "；" + slotText + "，不低于你设定时 " + designText + " ⇒ 无超额额外（上界：换到年限更低的世界才有）";
        }

        /// <summary>
        /// 加成项倍率显示：「积分倍率 ×1.15（= 1 + 15 分 × 5%/分）」；层数型走「+2 层」；未启用 ⇒ null。
        /// </summary>
        public static string BoostMultiplierNote(SkillBoostKind kind, float points)
        {
            if (kind == SkillBoostKind.None) return null;
            if (!float.IsFinite(points) || points <= 0f) return null;
            string pts = Fmt(points);
            if (kind == SkillBoostKind.Stacks)
            {
                int stacks = SkillBoostRules.StackBonus(points);
                return "积分倍率：层数 +" + stacks.ToString(CultureInfo.InvariantCulture) + " 层（每 "
                    + Fmt(SkillIntegralRates.BoostStacksPointsPerLayer) + " 分 +1 层，共 " + pts + " 分）";
            }
            float mult = SkillBoostRules.Multiplier(kind, points);
            return "积分倍率 ×" + mult.ToString("0.###", CultureInfo.InvariantCulture)
                + "（= 1 + " + pts + " 分 × " + Fmt(SkillBoostRules.PercentPerPoint(kind)) + "%/分）";
        }

        /// <summary>
        /// R2 乙 越界黄字：分配量 &gt; 超限额外积分 ⇒ 「超出 X 分」。合规 / 未分配 ⇒ null（不渲染，零噪声）。
        /// </summary>
        /// <summary>
        /// 超限溢出提示（描述补全批 C · §9 小单 2）：**只做文案**——溢出量由调用方直接传入，
        /// 单源 = 引擎门面 <see cref="SkillForgeBudget.Estimate"/> 的 `BoostOverflow` 字段
        /// （引擎 `SkillForgeIntegralRules` 里 `BoostCost` 已按「可用积分」算好，面板不再自算第二套）。
        /// </summary>
        public static string BoostOverflowNote(float overflow)
        {
            if (!(overflow > 0f)) return null;
            return "投入积分数超出本技超限额外积分 " + Fmt(overflow)
                + " 分（额外强化项只能由超限额外积分支付：先把超限年份填到超过这一档上限）";
        }

        /// <summary>百分比显示（0.##，×100）。</summary>
        private static string Pct(float ratio)
        {
            double v = Math.Round((double)ratio * 100d, 2, MidpointRounding.AwayFromZero);
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Fmt(float value)
        {
            if (!float.IsFinite(value)) return "0";
            double rounded = Math.Round((double)value, 2, MidpointRounding.AwayFromZero);
            return rounded.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
