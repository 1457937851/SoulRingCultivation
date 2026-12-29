using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 标准分统一批 · 标准-a（2026-12-10）· 结构修正面的**值锁**
    //
    // 规格：spec-forge-ui-integral-2026-12-10 §21（范围）+ §22（H1/H2/H3 修法）。
    // 本批动了三件结构面的事，每件都必须有能反向抓到的锁：
    //   ① 253 行「dmg_scale 重表达进块」（H1：252 锚点 + W05_A03a）：根统一 1、乘积不变（保值）；
    //   ② W05_A02a conform：hp_threshold 0.3 → 0.1（群体治理帽）+ 文案 30% → 10%；
    //   ③ 处决窗口计价窗口化（H2）：判据读 def.FinisherWindow（Enabled+Execute），**技能级一次性**计入。
    //
    // 锁面分工（其余锁在既有文件里翻面，不在此重复）：
    //   · 数据形状：DmgFinalValuesShapeTests（有效倍率口径）/ GapClearDataShapeTests / EmpowerBounceTests；
    //   · 迁移器：ForgeSkillMigratorTests（hp 数组 + 源库 md5）、SkillBaselineGateTests（黄码 133→132）；
    //   · 计价口径：SkillFinisherBudgetTests / SkillForgeBudgetTests（判据从 payload 改读窗口）。
    //
    // 集合口径：本类读**进程级静态注入面**（SkillGovernanceRules.RuntimeLimits 参与处决线计价帽）
    // ⇒ 挂 StaticRuntimeState 串行（与 SkillFinisherBudgetTests 同口径）。
    // ============================================================================================
    [Collection("StaticRuntimeState")]
    public sealed class SkillStandardABatchLocksTests
    {
        // ---------------------------------------------------------------- ① 重表达：根倍率不变量

        /// <summary>
        /// 豁免 9 行（spec §21 范围 2 / §22 M1·M5）：EXEC_EXEMPT 2（处决倍率住 multiplier/scale 前缀合计）
        /// + MIGRATOR_SYNTH 2（迁移器写死 root 2.88）+ DEAD_ROOT 5（无伤害实例可选清）⇒ **字节不动**，
        /// 根倍率因此是**非 0/1** 的唯一来源。多一行少一行都红（新增豁免必须同时改这里）。
        /// </summary>
        private static readonly string[] ExemptNonNeutralRootRows =
        {
            "W01_A06a", "W05_A02b", "W06_A07a", "W19_A06a",
            "W07_A04a", "W08_A02a", "W08_A03a", "W08_A05a", "W08_A09a",
        };

        [Fact]
        public void Reexpression_NonNeutralRoots_AreExactlyTheNineExemptRows()
        {
            var actual = new List<string>();
            foreach (SkillDefV3 def in LoadDefs())
            {
                float root = def.DmgScale;
                if (root == 0f || root == 1f) continue;
                actual.Add(def.SkillId);
            }
            actual.Sort(StringComparer.Ordinal);
            var expected = new List<string>(ExemptNonNeutralRootRows);
            expected.Sort(StringComparer.Ordinal);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void Reexpression_RootIsZeroOrOne_AndCountsAreLocked()
        {
            int zero = 0, one = 0, exempt = 0;
            foreach (SkillDefV3 def in LoadDefs())
            {
                if (def.DmgScale == 0f) zero++;
                else if (def.DmgScale == 1f) one++;
                else exempt++;
            }
            // 计数口径 = **适配器出料后的运行期视图**（SkillBaselineFile.Load → ForgeToV3Adapter），
            // 不是 v4 原文：v4 里 dmg_scale=0 有 820 行，但适配器把 504 条被动容器的根倍率填成 1
            // （被动无伤害实例，DmgScale 只是容器默认值；这就是 316 哨兵的由来）。
            Assert.Equal(316, zero);    // 「0 = 不出伤」哨兵：本批一条不动
            Assert.Equal(1237, one);    // = 757（253 主动容器 + 504 被动容器）+ 480 新增被动容器（1562 批）
            Assert.Equal(9, exempt);    // 豁免 9 行
            Assert.Equal(1562, zero + one + exempt);
        }

        // ---------------------------------------------------------------- ① 保值（M4 · ε 等价）

        /// <summary>
        /// 处决窗口三行（计价本批才有值，故从保值摘要里排除，单独逐行字面锁）。
        /// </summary>
        private static readonly string[] ExecuteRows = { "W05_A02a", "W05_A02b", "W06_A07a" };

        [Fact]
        public void Reexpression_NonExecuteTotals_DigestIsPreserved()
        {
            // M4 保值锁（ε 等价）：253 行重表达只搬「根 × 块内」两个因子的位置，乘积不变 ⇒ 积分耗分应逐行不变。
            // 摘要口径：全库除三行处决技外，按 SkillId 排序，把 Total **量化到 1e-3 格**后打 FNV-1a 64。
            // 为什么量化而不是位级：重表达把「根 × 块内」两个因子的位置换了一下（0.4×2.88 vs 1.152×1），
            // 十进制往返 + 乘序换位会产生 ulp 级漂移（实测最大 |ΔTotal| = 1.5e-5，worst = W02_A05a）——
            // 这是 M4 明写允许的 ε 等价（|ΔTotal| ≤ 1e-3），不是保值破坏。位级相等会假红。
            // 常数来源：**改前库**（重表达前）1079 行同一口径的摘要，与改后逐位相等（实跑核对，见标准-a 报告）。
            // 标准分批 b（2026-12-10）：164 负分调值改的是**数据值**（不是乘序换位），摘要按新库重算；
            // 本锁的语义随之翻面：它现在守「调值后的终值集合不再漂移」，保值性证据见标准-b 报告（逐行 before/after 锚点表）。
            // 积分-d 单 1a · D1（2026-12-10）：W04_A07a 补 `attack_charges="1"` ⇒ cost 3 → 3.5（+0.5 次数费）
            // ⇒ 它的 Total 位移 19.9631 → 19.4631，摘要按实跑重算（其余 1078 行逐位不变）。
            // 积分-d 单 1a · A 计价（同批）：W18_A02a duration-based parry 按 8×2.5=20 计 ⇒
            // Total 22.9036 → 5.9036，摘要再翻一次（其余 1078 行逐位不变）。
            // 被动平衡批 3a（2026-12-10，丙计耗分）：被动不再是免费容器 ⇒ 被动 504 行的 Total
            // 从「== 额度」变为「额度 − 被动耗分」。本锁按 **kind 拆成两把摘要**：
            //   · Active 578：本批**必须逐行不变**（Estimate 只在 Kind==Passive 支改逻辑）⇒ 原「全库摘要」口径
            //     不再适用（混了被动），改记 Active 专属摘要，语义反而更硬；
            //   · Passive 504：本批新登记，守「费率/模式权重/scope 折扣/符号语义」四项不再漂移。
            // 两把摘要都用同一套量化 1e-3 + FNV-1a 64 口径。
            // 模块组装化批 B1（2026-12-11）：引导产分口径修正（CreditsOf / ChannelAmplifier 改读 delivery_params）
            // ⇒ 库内唯一两行引导技 W01_A02a / W19_A02a 的 Credits 1.4 → 16.6（+15.2 引导段产分，Cd 21 部门不变）
            // ⇒ Total 19.5969 → 34.7969 / 18.6369 → 33.8369（+15.2 各一行）。摘要按实跑翻面重算（翻面实跑红定案）；
            // 其余 573 主动行逐位不变，504 被动行摘要原地不动（PassiveDigest 未改；tsv 全 1082 行 diff 仅上述 2 行）。
            // 模块组装化批 B5a（2026-12-11）：源库 9 行改（万剑归宗 2 行组装成引导×投射物 + 生命链接/traversal 7 行删 handler）
            // ⇒ 只有 W01_A02a / W19_A02a 两行的 Total 变（其余 7 行删 handler 不进积分面）：
            //   34.7969 → 7.9649 / 33.8369 → 7.1969。
            //   两行位移 = ① 引导产分 ×载体强度（×0.8：16.6 → 13.56）；② 载荷耗分 ×0.8（投射物强度系数）；
            //   ③ 弹数耗分开始吃到「总弹数 13 发」（(13−1)×2 = 24，此前 count 缺键被当成 0 而清零 —— 同批修）。
            // 摘要按实跑翻面重算（翻面实跑红定案）；其余 573 主动行与 504 被动行逐位不变（tsv 全 1082 行 diff 仅 2 行）。
            // legacy 退役批·R1b（主动 A11 重建 + §4.2 余下主动改写，2026-12-11）：6 行 Total 位移（逐行实跑）——
            //   · W03_A05a / W21_A05a：12.9026 → **9.8066**（静态 ×1.3：shield 40→52、dmg_taken 20→26，耗分 10.32→13.416）；
            //   · W07_A08a：23.2638 → **21.7638**（amount 15→60：耗分 0.5→2.0；zone_duration 不计价的免费段一并消失）；
            //   · W08_A01a / W08_A01b：0.5216 → **−3.0784** / 0.6416 → **−6.5584**（flat 15 折进 scale +0.30，耗分 ×triggers）；
            //   · W22_A06a：21.4643 → **21.8643**（payload radius 12 搬到 target_params.radius ⇒ 几何费不再双计：0.8→0.4）。
            // 其余 572 主动行与 504 被动行逐位不变（tsv 全 1082 行 diff 恰 6 行）。摘要按实跑翻面重算（翻面实跑红定案）。
            // fix 批 5 · D-16（开关型 zone 持续时间不计加成）：44 行 toggle zone 中 **41 行** rate≠0 ⇒ Total 位移
            // （3 行三项扣租全 0 不动：W04_A02a / W06_A09a / W07_A09a）；Active 摘要按实跑翻面重算
            // （743789987687380548 → 16382333988644919352），被动摘要逐位不变（被动无 zone 载体）。
            // 逐行位移见同批重生成的 dev/diagnostics/integral.tsv（41 行 diff，恰等于 44 − 3 零影响行）。
            // C 平衡批 · C4（2026-12-14，O-5 = R-1 / O-12）：目标几何新增 range 费率 + 缺 angle 的 front_single
            // 按生效 180° 计费 ⇒ 119 行 Total 下降（总 Δ −410.6，逐行实跑）⇒ Active 摘要翻面重算
            // （16382333988644919352 → **18366922582554574512**）；被动摘要逐位不变（C4 只动主动几何面）。
            // 计价缺口批（2026-12-15 P1=(c)）：cost_spirit 每 20 点 +1 分 ⇒ 577 行 Total 上移、Active 摘要按实跑翻面重算
            // （18366922582554574512 → **7737973465970090663**）；被动摘要逐位不变（**11038896298055361134**，被动无四键+封线 :767）。
            // D21 生命诀 B 方案（F9，尘批准）：4 条 toggle zone duration 0→10
            // ⇒ 积分 cost 列各 6→6.4（geometry 0→0.4）、Total 各 −0.4（W01_A09b / W19_A09b 19.6167→19.2167、
            // W02_A08a / W20_A08a 18.7138→18.3138；逐行见重生成的 dev/diagnostics/integral.tsv），
            // 其余 1074 行与被动 504 逐位不变 ⇒ Active 摘要 7737973465970090663 → **16300662582620045031**（实跑翻面重算）。
            // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)，高槽额度抬高）：
            //   被动 504 也吃额度位移（被动 Total = 额度 − 被动耗分）⇒ 两把摘要均按实跑翻面重算：
            //   Active 16300662582620045031 → **3986659368824006574**；
            //   Passive 11038896298055361134 → **16102634539249755464**。
            // 2026-12-22 第 2 批 伤害当量池统一：内置 empower/DoT 行耗分重算 ⇒ Active 摘要翻面
            // （3986659368824006574 → **4716260889335077486**）；被动 504 无 payloads ⇒ 逐位不变。
            // 2026-12-22 第 3 批（增益归一化 + 4 处漏斗补齐）：136 行主动 Total 位移
            // （stat2 计费 / dash 计费 / 受击窗口计费 / 分母与固定值口径改）⇒ Active 摘要翻面
            // （4716260889335077486 → **6041743582550654555**）；被动 504 不吃分母与 payloads ⇒ 逐位不变。
            // 2026-12-22 第 5 批（dash destination_mode 补收：behind_target / to_throw_mark 各 +2）：
            //   内置只动 2 行 —— W04_A05a（to_throw_mark，geometry 11.5 → 13.5，Total 6.1762 → 4.1762）与
            //   W06_A01a（behind_target，geometry 9.5 → 11.5，Total −2.1785 → −4.1785），其余 1074 行 + 被动 504 逐位不变；
            //   Active 摘要翻面（6041743582550654555 → **5686486191199275835**）；被动 504 逐位不变。
            // 2026-12-22 第 6 批 负分调值（55 条负分内置技调值）：55 行 Total 位移（其中 W05_A02b 属处决三行、不进本摘要）
            // ⇒ Active 摘要翻面（5686486191199275835 → **13939401123293784159**）；被动 504 逐位不变。
            // 被动条件细化批（passive-condition-tiering，2026-12-23）：触发折扣细化（hp_below 按 hp_pct 分档；on_hit_taken 0.5→0.45）
            // ⇒ 内置 504 条被动中 8 条耗分下降：hp50 ×2（W02_P04a / W20_P04a：5.25→4.725）、hp35 ×2（B02_P01a / B25_P01a：5.5→4.4）、
            // on_hit_taken ×4（W12_P05a / B15_P02a / B20_P02a：4→3.6；W18_P03a：5.8→5.22）；其余 496 条逐位不变，
            // 全库零负分不变（minPassive 10.1882 仍 W15_P01a）；逐行实跑见同批重生成的 dev/diagnostics/integral.tsv（恰 8 行 diff）。
            //   Active 摘要逐位不变（13939401123293784159）；Passive 摘要翻面 16102634539249755464 → **6619909331458213248**。
            // [规格同步 · 2026-12-24 槽位重排] 282 条 slot 重排（114 主动 + 168 被动）+ 剑心诀 2 条 30→27 秒
            // ⇒ Active 摘要 13939401123293784159 → **18059807998650051731**（实跑重算）
            // [规格同步 · 2026-12-25 组合拳批] 全库数值改动 ⇒ 两把摘要按实跑翻面重算：
            //   Active 18059807998650051731 → **11351463507306764029**；Passive 14811491359628905242 → **14833854579057830688**。
            // [规格同步 · 2026-12-26 conjure_food 数据回归修复] W22_A01a~A05a 的 cd/cost_spirit 恢复原值
            // ⇒ 耗分/产分随魂力消耗恢复而变化（5 行 Total 上移）⇒ Active 摘要翻面 11351463507306764029 → **11505782472289967142**。
            // [规格同步 · 2026-12-26 击杀节奏重设] 507 条 cd/cost_spirit + scale 重设 ⇒ Active 摘要 11505782472289967142 → 14336169376946558078
            const ulong ActiveDigest = 16843388909752075773UL;   // Active 575 行（578 − 处决三行）
            // [规格同步 · 2026-12-24 槽位重排] 被动 7~9 档 168 条重排进 1~3 档（额度变）
            // ⇒ Passive 摘要 6619909331458213248 → **14690137843402748238**（实跑重算）
            // [规格同步 · 2026-12-24 槽位重排·第 2 轮 被动保序映射] 168 条改 7→1/8→2/9→3（分布各 56 不变、总额不变，逐条额度变）
            // ⇒ Passive 摘要 14690137843402748238 → **14811491359628905242**（实跑重算）
            // [规格同步 · 2026-12-25 条件型被动扩充批] 被动 504 → 984（+480 条条件被动；9 条旧同档同键修补耗分近等）
            // ⇒ Passive 摘要 14833854579057830688 → **12250542129446735295**（实跑翻面重算）；Active 摘要逐位不变。
            const ulong PassiveDigest = 12250542129446735295UL;    // 被动 984
            ulong activeDigest, passiveDigest;
            int activeRows = TotalDigest(SkillDefKind.Active, out activeDigest);
            int passiveRows = TotalDigest(SkillDefKind.Passive, out passiveDigest);
            Assert.Equal(575, activeRows);   // 578 主动 − 处决三行（那三行由 FinisherWindow_Pricing 精确锁）
            Assert.Equal(984, passiveRows);
            Assert.Equal(ActiveDigest, activeDigest);
            Assert.Equal(PassiveDigest, passiveDigest);
        }

        /// <summary>
        /// **指定 kind** 的 Total 摘要（FNV-1a 64，量化 1e-3）。
        /// <para>被动平衡批 3a 起按 kind 分表：主动锁「逐位不变」，被动锁「计耗分终值集合」。
        /// 处决三行（W05_A02a/W05_A02b/W06_A07a）只在 Active 口径里排除（它们是主动技的窗口化计价行）。</para>
        /// </summary>
        private static int TotalDigest(SkillDefKind kind, out ulong digest)
        {
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            var ids = new List<string>();
            var byId = new Dictionary<string, SkillDefV3>(StringComparer.Ordinal);
            foreach (SkillDefV3 def in defs)
            {
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                if (def.Kind != kind) continue;
                if (kind == SkillDefKind.Active && IsExecuteRow(def.SkillId)) continue;
                ids.Add(def.SkillId);
                byId[def.SkillId] = def;
            }
            ids.Sort(StringComparer.Ordinal);
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            digest = offset;
            foreach (string id in ids)
            {
                float? total = SkillForgeIntegralRules.Score(byId[id]);
                // 量化 1e-3（ε 口径）：非有限值用哨兵格，避免 NaN 静默混过。
                ulong cell;
                if (!total.HasValue || float.IsNaN(total.Value) || float.IsInfinity(total.Value)) cell = 0x7FC00DEADBEEF01UL;
                else cell = (ulong)(long)Math.Round((double)total.Value * 1000.0);
                digest ^= cell;
                digest *= prime;
                foreach (char c in id)
                {
                    digest ^= c;
                    digest *= prime;
                }
            }
            return ids.Count;
        }

        private static bool IsExecuteRow(string skillId)
        {
            for (int i = 0; i < ExecuteRows.Length; i++)
            {
                if (string.Equals(ExecuteRows[i], skillId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- ③ 处决计价窗口化（H2）

        [Fact]
        public void FinisherWindow_Pricing_ThreeRows_ExactTotals()
        {
            // 三行精确 Δ（spec §22 H2）：处决倍率经 MaxPossibleFactor 折进伤害费率 + 处决线按治理帽封顶。
            //   线：W05_A02a 群体帽 0.1 ⇒ 2；W05_A02b 单体 0.3 ⇒ 6；W06_A07a 0.15 ⇒ 3
            //   倍率差量：W05_A02a 4 / W05_A02b 15.36 / W06_A07a 17.92
            // 【标准分批 b · 2026-12-10 调值后】W05_A02b 11.34 → −10.02 →（mult 1.5 + 线 0.15）0.66；
            //   W06_A07a 0.45 → −20.47 →（mult 2 + 线 0.1 + vuln 15%/10s）0.74；W05_A02a 22.70 无需动。
            var expect = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                // fix 批 5 · D-16：W05_A02a 是开关型 zone（rate 0.1 × duration 60 = 6 → ×1 = 0.1）⇒ 22.70 → 16.80。
                // C 平衡批 · C4（2026-12-14）：W05_A02b / W06_A07a 都是缺 angle 的 enemy_front_single ⇒ 按生效 180° 各 +3 分
                //（16.80 不动：W05_A02a 是 self/zone，无目标几何键）；实跑 0.6636 → **−2.3364** / 0.7431 → **−2.2569**。
                // 计价缺口批（2026-12-15）：cost_spirit 每 20 点 +1 分 ⇒ 三行 Total 实跑上移：
                //   W05_A02a 16.80 → **18.05**（+25/20）；W05_A02b −2.34 → **−1.09**（+25/20）；W06_A07a −2.26 → **−1.16**（+22/20）。
                // 负分只黄不拦（O-12 已接受 2→13），本锁只守「处决计价窗口化后的终值集合不再漂移」。
                // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)）⇒ 三行 Total 按实跑上升：
                //   W05_A02a 18.05 → **18.65**（槽 2 quota +0.5932）；W05_A02b −1.09 → **−0.49**（同槽 +0.5932）；
                //   W06_A07a −1.16 → **7.60**（槽 7 quota 22.4297 → 31.1908，+8.761）。
                // 2026-12-22 第 6 批 负分调值：W05_A02b 处决线 hp_threshold 0.15 → 0.10 ⇒ 处决线费 −1
                // ⇒ W05_A02b −0.49 → **0.51**（另有 scale/cost 面不变）；其余两行逐位不动。
                // [规格同步 · 2026-12-26 击杀节奏重设] W05_A02a 15.95→17.25；W06_A07a 4.89→10.44（cd/spirit 回填）；W05_A02b 未改（0.51）
                { "W05_A02a", 17.35f },
                { "W05_A02b", 0.51f },
                { "W06_A07a", 10.44f },
            };
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            foreach (var kv in expect)
            {
                SkillDefV3 def = Find(defs, kv.Key);
                float? total = SkillForgeIntegralRules.Score(def);
                Assert.NotNull(total);
                Assert.Equal(kv.Value, total.Value, 2);
            }
        }

        [Fact]
        public void FinisherWindow_Pricing_IsChargedOncePerSkill_NotPerDamageBlock()
        {
            // 两个 damage 块 + 一个窗口：窗口耗分必须**只计一次**（自定义多块双计是 H2 点名要堵的洞）。
            SkillDefV3 one = FinisherDef(blocks: 1);
            SkillDefV3 two = FinisherDef(blocks: 2);
            float oneCost = SkillForgeBudget.Estimate(one).EffectCost;
            float twoCost = SkillForgeBudget.Estimate(two).EffectCost;
            float oneBlockOnly = SkillForgeBudget.DamageComponentWithPayloads(one, one.Payloads);
            float twoBlockOnly = SkillForgeBudget.DamageComponentWithPayloads(two, two.Payloads);

            // 窗口面（倍率差量 + 处决线）在两个定义上完全相同 ⇒ 各自只收一次窗口费。
            // D24（推荐 B，2026-12-17）：多 damage 块合计倍率只领一次免费档 ⇒ twoBlockOnly = Tiered(2×1.0) = 4
            //（不再走旧「每块各自免费 = 0」口径；本锁只守窗口技能级一次性）。
            float window = oneCost - oneBlockOnly;
            Assert.True(window > 0f, "窗口耗分为 0：execute 判据没读 def.FinisherWindow");
            Assert.Equal(oneBlockOnly + window, oneCost, 3);
            Assert.Equal(twoBlockOnly + window, twoCost, 3);
            Assert.True(twoCost < twoBlockOnly + 2f * window, "双块把窗口倍率/处决线各计了一次（应技能级一次性）");
        }

        [Fact]
        public void FinisherWindow_Pricing_NoDamageBlock_IsStillCharged()
        {
            // 「无块漏计」：W05_A02a 原形（只有 marker 块、不出伤）也必须付窗口钱。
            // 2026-12-22 伤害当量池：峰值倍率折成伤害当量增量 base×(peak−1) = 1×1 = 1.0，
            // 无 damage 块时整技能当量 = 1.0 恰在免费档内 ⇒ 倍率部分 0；处决线 6（0.3/0.05，单体帽）照收。
            // （旧口径 10 = 差量 4 + 6；新口径合并到同一当量池共享免费档 ⇒ 6。）
            SkillDefV3 def = FinisherDef(blocks: 0);
            float cost = SkillForgeBudget.Estimate(def).EffectCost;
            Assert.Equal(6f, cost, 3);
        }

        [Fact]
        public void FinisherWindow_Pricing_EnabledWithoutExecute_IsFree()
        {
            // 「低血增伤」不是处决：Enabled=true 但 Execute=false ⇒ 零窗口耗分（判据含 Execute 的必要性）。
            SkillDefV3 def = FinisherDef(blocks: 1);
            def.FinisherWindow.Execute = false;
            float withWindow = SkillForgeBudget.Estimate(def).EffectCost;
            def.FinisherWindow = null;
            float without = SkillForgeBudget.Estimate(def).EffectCost;
            Assert.Equal(without, withWindow, 3);
        }

        // ---------------------------------------------------------------- ② conform 回退变异锁

        [Fact]
        public void Conform_RollbackToPointThree_ReproducesGroupCapYellow()
        {
            // 变异靶（spec §21 验收）：把 W05_A02a 的 hp_threshold 写回 0.3 ⇒ 群体帽黄码 `finisher_threshold_group_cap`
            // 必须复现；保持 conform 的 0.1 ⇒ 该码零触发。这条同时守住「conform 真的落库了」。
            SkillDefV3 def = Find(LoadDefs(), "W05_A02a");
            Assert.NotNull(def.FinisherWindow);
            Assert.Equal(0.1f, def.FinisherWindow.HpThreshold, 4);
            Assert.DoesNotContain(def.DisplayDesc, "30%");
            Assert.Contains("10%", def.DisplayDesc);

            Assert.Equal(0, CountYellow(def, SkillDefV3Lint.YFinisherThresholdGroupCap));
            float original = def.FinisherWindow.HpThreshold;
            try
            {
                def.FinisherWindow.HpThreshold = 0.3f;   // 回退到重表达前的值
                Assert.Equal(1, CountYellow(def, SkillDefV3Lint.YFinisherThresholdGroupCap));
            }
            finally
            {
                def.FinisherWindow.HpThreshold = original;
            }
        }

        // ---------------------------------------------------------------- ④ M6：旧档读档走 Updated 分支

        [Fact]
        public void OldSave_DefinitionChanged_GoesToUpdatedBranch_NeverMissing()
        {
            // 数据批改了 253 行定义内容 ⇒ 老档里带 def_hash 的自定义技会命中 AuditCustomDefinitionRef 的
            // **Updated** 分支（信息级「按当前定义生效」）：技能照常可放，不丢技、不重授。
            // 本用例在 codec 层钉死这条：同 id、内容变了 ⇒ Updated；定义缺席才是 Missing。
            SkillDefV3 current = Find(LoadDefs(), "W05_A03a");
            string currentHash = SkillDefV3Hash.ComputeSha256(current);

            var legacy = (SkillDefV3)CloneViaJson(current);
            legacy.DmgScale = 0.8f;                                  // 重表达前的根倍率
            legacy.Payloads[0].Params["scale"] = "1";                // 重表达前的块内系数
            string legacyHash = SkillDefV3Hash.ComputeSha256(legacy);

            Assert.NotEqual(legacyHash, currentHash);
            Assert.Equal(SkillDefRefStatus.Updated, SkillDefRefRules.Classify(legacyHash, currentHash));
            Assert.Equal(SkillDefRefStatus.Missing, SkillDefRefRules.Classify(legacyHash, null));
            // 基线技（不带 def_hash）根本不进这条判定：旧档不会被判成缺失
            Assert.Equal(SkillDefRefStatus.Baseline, SkillDefRefRules.Classify("", currentHash));
            // 技能身份（id / 名 / 槽）在定义内容变化前后一致 ⇒ 不丢技、不重授
            Assert.Equal(current.SkillId, legacy.SkillId);
            Assert.Equal(current.Name, legacy.Name);
            Assert.Equal(current.Slot, legacy.Slot);
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================

        /// <summary>一个「单块/双块/无块 + 处决窗口」的可控定义（scale 1 块 ⇒ 块自身零耗分，窗口面干净）。</summary>
        private static SkillDefV3 FinisherDef(int blocks)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_STD_A_FINISHER",
                WuhunId = "W01",
                School = "强攻",
                Name = "标准分批 a 处决窗口测试技",
                Enabled = true,
                Targeting = SkillTargeting.EnemyFrontSingle,
                Delivery = SkillDelivery.Instant,
                Cd = 0f,
                CostSpirit = 0f,
                DefVersion = 3,
                Slot = 4,
                DmgScale = 1f,
                FinisherWindow = new SkillDefFinisherWindowV3
                {
                    Enabled = true,
                    Trigger = SkillFinisherTrigger.LowHp,
                    HpThreshold = SkillFinisherRules.DefaultHpThreshold,
                    Multiplier = 2f,
                    Execute = true,
                    Cost = SkillFinisherRules.ExecuteMinCost,
                },
            };
            def.TargetParams["range"] = "3";
            for (int i = 0; i < blocks; i++)
            {
                var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
                payload.Params["scale"] = "1";
                payload.Params["type"] = "slash";
                def.Payloads.Add(payload);
            }
            return def;
        }

        private static object CloneViaJson(SkillDefV3 def)
        {
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 copy;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out copy, out error), error);
            return copy;
        }

        private static int CountYellow(SkillDefV3 def, string code)
        {
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, null);
            int count = 0;
            foreach (SkillDefLintIssue issue in report.Issues)
            {
                if (issue.Severity != SkillDefLintSeverity.Yellow) continue;
                if (string.Equals(issue.Code, code, StringComparison.Ordinal)) count++;
            }
            return count;
        }

        private static SkillDefV3 Find(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        /// <summary>随包内置库（经适配器 = 运行期看到的那份定义）。</summary>
        private static IReadOnlyList<SkillDefV3> LoadDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
