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
    // 器武魂「留包即可」波 · A 片：**技能能力位规则**的验收锁（规格 cast-gate-spec-draft.md §2.2 / §7-A）。
    //
    // 本文件锁三层东西，缺一层都等于没锁住：
    //   ① **254 条器武魂快照**：从 `data/skill_baseline_v4.json`（随包内置库，运行时真源）中取「器武魂 + 共享定义」
    //      这一段（W19-W21 落库波后整库 506 条，取值域收窄单源在 `LoadBaseline` / `InWeaponSoulScope`）逐条走
    //      「V3 定义 → 17 列行 → SkillPrimitivePlan」的**同一条编译链**，再按运行时口径分类，
    //      锁住能力位数字（伤害 41 / 赋能 56 / 并集 94 / 豁免 2 ⇒ BLOCK 92 / ALLOW 111）与四条伤害通道的
    //      **精确命中 id 集合**。数字写死在测试里是刻意的：数据批/设计批一旦动了「哪条技有伤害」，
    //      本波已拍板的门禁边界就必须被重新看一遍（宁可红一次，不要静默漂移）。
    //   ② **判据单测**：四条通道各自一正一反、豁免正反、`delivery==empower` 的赋能位、`dash_move` /
    //      `special_traversal` 的位移位 —— 保证快照数字是「判据真的有用」，而不是「恰好数对了」。
    //   ③ **源码锁**：本波零新增数据键（豁免是 Core 常量）、预算只复用 kind 枚举面且文本锚不漂。
    //
    // 规格数字与实测的一处差异（**如实登记，不粉饰**）：
    //   规格 §0/§2.2 写「伤害位 29（通道①26 + ②2 + ④1）」—— 那一行**漏了通道③**（W06_A03a 的
    //   `apply_debuff:stat=dot`）。四条通道在**当时的 121 条**上互不重叠 ⇒ 伤害位实测 = 26 + 2 + 1 + 1 = 30，
    //   而并集 77 / BLOCK 75 / ALLOW 46 三个拍板数字**全部成立**（伤害∩赋能 = 3：W01_A01a / W01_A01b /
    //   W06_A03a，30 + 50 − 3 = 77）。该批按**实测 30** 断言，并在 §「通道③」用例里单独证明
    //   那一条确实只出现在赋能块里（这正是规格点名要防的漏技能形态）。
    //
    // 【W11-W18 落库波翻牌 2026-12-07】域 121 → **193**（+69 条 W 系 + 3 条新共享定义）。这是**域内合法增量**，
    //   不是收窄：W11-W18 的 wuhun_id 是 W11/W12/W13/W15/W16/W17/W18 与 shared，天然命中 `InWeaponSoulScope`。
    //   实测 40 / 56 / 93 / 91 / 102 = 旧值 + 新增条目的机械叠加（逐项口径见落库波报告 §5）。
    //
    // 【W22 落库波翻牌 2026-12-07】域 193 → **203**（+10：W22_A01a..W22_A10a，wuhun_id=W22 天然命中域）。
    //   逐项机械叠加（每一条都可单点验算，无一组是「为了湊总数」）：
    //     · 伤害位 40 → **41**：只有 W22_A09a（`payloads[].kind=damage` 通道①）新增；其余 9 条零伤害载荷。
    //     · 赋能位 56 → **56**：10 条全部 `delivery=instant`，赋能位不动。
    //     · 并集 93 → **94**（41 + 56 − 3，交集仍是 W01_A01a/W01_A01b/W06_A03a 三条）。
    //     · BLOCK 91 → **92**（並集 − 豁免 2），ALLOW 102 → **111**（203 − 92）。
    //     · InertFlag 18 → **23**：W22_A01a..W22_A05a（造食五式）载荷**全是** `set_cooldown_or_flag`。
    //     · 位移位 13 / 潜伏伤害 30 两数零变化（无 dash_move / special_traversal / empower 载荷）。
    //   W22 的五条造食技是内置库**首次**出现 `special_handler=conjure_food`（以往只在 CSV 旧行），
    //   但造食路径不产生任何能力位（载荷只置旗标）⇒ 入 InertFlag，入池/门禁面与旧口径逐位一致。
    //
    // 【W19-W21 落库波翻牌 2026-12-07】域 203 → **254**（+51：W19 19 / W20 16 / W21 16，wuhun_id 前缀 `W` 天然命中域）。
    //   全部数字取自 **254 条域实跑**（不是按源码推演，也不是照抄规格预测；取证程序跑 Core 同一条编译链后逐条打印）：
    //     · 伤害位 41 → **50**：四条通道 43 + 4 + 1 + 2 = 50（新增 6 条通道①、2 条通道②、1 条通道④）。
    //     · 赋能位 56 → **82**（+26）：W19 8 条 + W20 10 条 + W21 8 条 `delivery=empower`（W01/W02/W03 同名技的照抄）。
    //     · 并集 94 → **127** = 50 + 82 − 5；交集 3 → **5**：新增 W19_A01a / W19_A01b
    //       （剑气斩/剑气连 = 通道② `launch_projectile` 弹体伤害 + 赋能位，与 W01_A01a/A01b 完全同构）。
    //     · BLOCK 92 → **125**（並集 − 豁免 2），ALLOW 111 → **129**（254 − 125）。
    //     · InertFlag 23 → **23**（零变化：本批 51 条无一条「只置旗标」）。
    //     · 位移位 13 → **15**：W19_A04a 剑影步 dash_move:6 / W20_A04a 狂暴冲锋 dash_move:10（两条均无直伤 ⇒ 仍放行）。
    //     · 潜伏伤害 30 → **46**（+16 = 新赋能技里 `attack_payload` 本身是 damage 的 14 条 + dot 的 2 条；
    //       剩下 10 条新赋能技的载荷是 apply_debuff 6 + heal_resource 2 + launch_projectile 2，不入登记位）。
    //     · `reactive_window` 3 → **4**：新增 W19_A06a 格挡反击（通道④，buff 为 counter_attack）。
    //   连带翻牌：`Snapshot_ParsedVocabularyAgreesWithRaw` 的 `counter_attack` 原文串计数 1 → **2**（W19_A06a 引入了
    //   第二条 `apply_buff:stat=counter_attack`）。它不是快照拍板数字，而是「解析后词表 ↔ 原文串」等价性计数的
    //   直接后果，因此一并按实跑重算。
    //
    // 【片 B6-a 受击回触发层翻牌 2026-12-09】W01_A06a/W19_A06a 的 `apply_buff:counter_attack` 块被折算成
    //   `damage{scale:1,type:slash}`（尘拍「随强度技能缩放」）⇒ 两条同时从通道④（`HasCounterAttackReactiveWindow`）
    //   转到通道①（`HasDirectDamagePayload`）：
    //     · 通道① 44 → **46**；通道④ 2 → **0**（库内已无 counter_attack buff）；净伤害位 51 不变（44+4+1+2 = 46+4+1+0）；
    //     · `counter_attack` 原文串 2 → **0**（两条都已无此块）；`reactive_window` 载体仍 4 条（转成 delivery_params 修饰键）。
    //   W01/W19 载体 Kind 均从 ReactiveWindow 变成作者载体 Instant ⇒ 快照改钉 `DeliveryPlan.IsReactive`。
    // ============================================================================================
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Score"/> →
    /// <c>SkillForgeIntegralRules.Estimate</c> → 额度四键 + 槽帽 resolver ⇒ 必须挂 StaticRuntimeState 串行
    /// （写者 = SkillIntegralQuotaConfigTests / SkillForgeIntegralRulesTests / SkillForgeDesignYearRulesTests）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillCastCapabilityRulesTests
    {
        // ---------- 拍板快照数字（规格 §0 表 A / §2.2；W19-W21 落库波 2026-12-07 按 254 条域实跑重算）----------

        /// <summary>域内条数（历史：迁移单 B 的 121 = 122 草案 − W02_A06a 副本；W11-W18 落库波 +72 = 193；W22 落库波 +10 = 203；W19-W21 落库波 +51 = 254）。</summary>
        private const int ExpectedTotal = 254;

        /// <summary>伤害位（四条通道并集，互不重叠）：44 + 4 + 1 + 2。</summary>
        // 【片 4a-1R 2026-12-09：伤害 50 → **51**，通道① 43 → **44**，并集 113 → **114**，BLOCK 111 → **112**，
        //   ALLOW 143 → **142**。唯一位移 = W05_A02a：处决窗口并入 damage 块后，适配器出料的 marker 块
        //   （scale 钉 1 中性 + execute/hp_threshold 剥掉）在计划里是一块普通 damage 载荷 ⇒ 通道① 判据
        //   （kind-based）把它算作直伤位。块本身运行期惰性（targeting=self + timing=on_cast），但**门禁
        //   效果是真实的**：未手持战戟时该技被留包门禁拦（W05 是 weapon 魂）。规格 §15 B7 明确保留
        //   「块 0→1」（oracle PayloadBlockAdded 留 W05_A02a），此处按实跑登记，非静默漂移。】
        private const int ExpectedDamage = 51;

        // 【数据级缺口清零批 2026-12-08：赋能位 82 → **83**，惰性旗标 24 → **23**，并集/门禁随动 +1】
        // 唯一位移 = `W05_A05a` 缴械：由 `delivery=instant` + 死旗标 `w05_attack_slow`（玩家侧零行为）改成
        // `delivery=empower` + `empower.attack_payload:apply_debuff{slow}`（开关承载，M3/P0-5 关闭联退赋能已建）。
        // 为何是有意位移而不是漏闭合：缴械的语义就是「开启期间你的每次攻击使目标减速」，只有 empower 能表达；
        // 姊妹变体 `W05_A05b`（时间型）早就是这个形态（window_type=time），本条只是把「开关型」那一半点真。
        // 副作用（已复核，门禁语义正确）：赋能位 ⇒ Blocks=true（留包门禁：手里没有枪系武器不能施放），
        // 与「攻击附带减速」需要武器的直觉一致；intersect 仍 5（缴械无伤害载荷）。

        // 【小机制片 A 2026-12-08：赋能位 83 → **82**，惰性/并集/门禁随动 −1（128 → 127、126 → 125、128 → 129）】
        // 唯一位移 = `W08_A02a` 连弩：由 `empower`（`empower.attack_payload:damage` 占位近似「接下来 5 次」）改成
        // `instant + self` + `apply_buff:attack_interval_pct{100, attack_charges=5}`（真间隔豁免）。
        // 为何是有意位移而不是漏闭合：empower 交付**永不执行主载荷**（SkillPrimitiveRunner 的 Empower 分支刻意
        // 不调 ExecutePayloads），所以「5 发免间隔」只能靠施放瞬间给自己挂一条时长+次数型 buff —— 这条形态只有
        // instant 能表达。副作用（已复核，门禁语义正确）：该技离开赋能位 ⇒ 不再被「手里必须拿弩」的留包门禁
        // BLOCK（连弩 buff 本身不依赖当前手持武器，且消费点只在弩门上）；intersect 仍 5（它没有主伤害载荷）。
        /// <summary>赋能位（`delivery == empower`）。</summary>
        /// <summary>并集（伤害 ∪ 赋能）= 50 + 82 − 5。</summary>
        // 【元素转换片 2026-12-08（P0-3）：赋能位 83 → **69**，并集/门禁/潜伏伤害随动 −14】
        // 唯一位移 = 本片 18 条元素技里的 **14 条非开关变体**（W04_A09b/d、W05_A09b/d、W01_A10a/b、
        // W02_A09a/b、W02_A10a/b、W03_A10a/b、W03_A11a/b）：由 `delivery=empower` + `attack_payload:damage`
        //（= 每次命中额外附一份元素伤害）改成 `delivery=instant` + `apply_buff{damage_convert_pct/type}`
        //（= 武器伤害按比例转元素，净增 0）。这不是收窄域，是**形态位移**：
        //   · 转换是「账本里的一个百分比」，不是「每次命中的附伤载荷」——挂在 empower 窗口上无法表达
        //     （窗口只在命中时执行载荷，而那一下的伤害早已结算完，窗口内第一击永远转不到）；
        //   · 4 条开关变体（W04_A09a/c、W05_A09a/c）本来就是 `instant + toggle`，改的只是载荷 ⇒ 位数不动。
        // 逐项机械叠加：赋能 83 − 14 = 69；并集 128 − 14 = 114（伤害 50 / 交集 5 均不动，它们本来就无直伤位）；
        // BLOCK 114 − 2 = 112；ALLOW 254 − 112 = 142；潜伏伤害 46 − 14 = 32（14 条的 attack_payload 都退场了）。
        /// <summary>赋能位（`delivery == empower`）。</summary>
        /// <summary>并集（伤害 ∪ 赋能）= 50 + 69 − 5。</summary>
        // 【合并 2026-12-08：A(−1 W08_A02a) + 元素转换(−14) 叠加 ⇒ 赋能 83 → **68**，并集 50+68−5=113。】

        /// <summary>赋能位（`delivery == empower`）。</summary>
        private const int ExpectedEmpower = 68;

        /// <summary>并集（伤害 ∪ 赋能）= 51 + 68 − 5。</summary>
        private const int ExpectedUnion = 114;

        /// <summary>落在并集里的豁免条数（两条豁免都有伤害位）。</summary>
        private const int ExpectedExemptInUnion = 2;

        /// <summary>BLOCK = 114 − 2。</summary>
        private const int ExpectedBlock = 112;

        /// <summary>ALLOW = 254 − 112。</summary>
        private const int ExpectedAllow = 142;

        /// <summary>潜伏伤害位（赋能攻击载荷本身是 damage/dot）条数，登记位、不参与门禁。</summary>
        /// <summary>BLOCK = 127 − 2。</summary>
        /// <summary>ALLOW = 254 − 125。</summary>
        /// <summary>潜伏伤害位（赋能攻击载荷本身是 damage/dot）条数，登记位、不参与门禁。</summary>
        // 【小机制片 A 2026-12-08：46 → 45，位移 = W08_A02a 连弩改 instant+间隔豁免 buff，退出潜伏伤害位】
        // 【P2 小机制片 B 2026-12-08：45 → 44，位移 = W08_A07a 瞄准去掉占位附伤载荷（改为纯追踪通道）】
        // 【合并 2026-12-08：A+B 两片叠加 ⇒ 46 → **44**（两侧各 −1，git 自动取值 45 是错的，已修正）】
        // 【元素转换片 2026-12-08：44 → **30**，14 条非开关元素技的 attack_payload 附伤退场（−14）】
        private const int ExpectedLatentDamage = 30;

        private static readonly string[] ExpectedChannelOne =
        {
            "W01_A02a", "W01_A06a", "W01_A12a", "W01_A12b", "W02_A02a", "W02_A02b", "W03_A04a", "W04_A01a",
            "W04_A06a", "W05_A02a", "W05_A02b", "W05_A03a", "W06_A01a", "W06_A07a", "W07_A02a", "W07_A07a",
            "W10_A01a", "W10_A01b", "W10_A01c", "W10_A01d", "W10_A02a", "W10_A03a", "W10_A04a",
            "W10_A05a", "W10_A05b", "W10_A05c", "W10_A05d", "W10_A09a",
            "W15_A02a", "W15_A03a", "W15_A04a", "W16_A02a", "W16_A09a", "W17_A01a",
            "W18_A01a", "W18_A01b", "W18_A03a", "W18_A04a",
            "W19_A02a", "W19_A06a", "W19_A12a", "W19_A12b", "W20_A02a", "W20_A02b", "W21_A04a",
            "W22_A09a",
        };

        private static readonly string[] ExpectedChannelTwo = { "W01_A01a", "W01_A01b", "W19_A01a", "W19_A01b" };

        private static readonly string[] ExpectedChannelThree = { "W06_A03a" };

        // 片 B6-a：通道④（counter_attack + reactive_window）库内 **0 命中**——W01/W19 的 counter_attack 块已折算成
        // damage 块（转通道①）。保留空集而不是删通道④测试：判据仍有单测（Unit_ChannelFour_*）且要供 legacy 库读取。
        private static readonly string[] ExpectedChannelFour = { };

        private static readonly string[] ExpectedInertFlag =
        {
            // 【元素转换片 2026-12-08：23 → **19**】四条开关变法（W04_A09a/W04_A09c/W05_A09a/W05_A09c）
            // 从「只置惰性旗标」改成 `apply_buff{damage_convert_pct/type}`（真载荷）⇒ 退出 InertFlag 集合。
            // 门禁结论不变（None → 有载荷但无伤害/赋能位，仍是 Blocks=false），只是形态描述从「惰性旗标」变成「真 buff」。
            // 【合并注：W05_A02a 已由小机制片 B 摘掉（payloads 清空转 finisher_window），首行 5 条全部退场 ⇒ 23 → **18**】
            "W15_A07a", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a",
            "W16_A07a", "W16_A10a", "W17_A02a", "W17_A03a", "W17_A04a", "W17_A07a", "W17_A09a",
            "W22_A01a", "W22_A02a", "W22_A03a", "W22_A04a", "W22_A05a",
        };

        // 批 A（C 波数据 sketch 落库，2026-12-07）：SHARED_CASTLE（王车易位）与 W18_A08a（援护）由 instant 改
        // `dash_move + special_traversal` ⇒ Move 位 15 → 17；两条都无直伤通道，所以「位移 ∩ 拦截」仍是 2 条。
        private static readonly string[] ExpectedMove =
        {
            "SHARED_BLINK", "SHARED_CASTLE", "W01_A04a", "W02_A04a", "W04_A01a", "W04_A05a", "W05_A04a",
            "W06_A01a", "W06_A05a",
            "W11_A02a", "W12_A03a", "W13_A02a", "W15_A04a", "W18_A04a", "W18_A08a",
            "W19_A04a", "W20_A04a",
        };

        private static readonly string[] ExpectedExempt = { "W04_A01a", "W06_A01a" };

        // 【元素转换片 2026-12-08：46 → **32**】14 条元素技的 `empower.attack_payload:damage` 全部退场
        //（W01_A10a/b、W02_A09a/b、W02_A10a/b、W03_A10a/b、W03_A11a/b、W04_A09b/d、W05_A09b/d）——
        // 转换不再是「命中时发一份元素伤害」，所以不再有潜伏伤害位。
        private static readonly string[] ExpectedLatent =
        {
            "W01_A11a", "W01_A11b", "W02_A01a", "W02_A01b", "W02_A05a",
            "W02_A05b", "W05_A01a", "W05_A01b",
            // 【小机制片 A：`W08_A02a` 连弩由 empower+damage 占位改 instant+间隔豁免 buff ⇒ 退出本登记位（46 → 45）】
            // 【P2 小机制片 B：`W08_A07a` 瞄准去掉占位附伤载荷改纯追踪 ⇒ 退出本登记位（45 → 44）】
            // 【元素转换片：14 条元素技（W01_A10a/b、W02_A09a/b、W02_A10a/b、W03_A10a/b、W03_A11a/b、W04_A09b/d、W05_A09b/d）附伤退场 ⇒ 44 → **30**】
            "W07_A01a", "W07_A03a", "W07_A03b", "W08_A01a", "W08_A01b",
            "W08_A04a",
            "W19_A10a", "W19_A10b", "W19_A11a", "W19_A11b", "W20_A01a", "W20_A01b",
            "W20_A05a", "W20_A05b", "W20_A09a", "W20_A09b", "W20_A10a", "W20_A10b",
            "W21_A10a", "W21_A10b", "W21_A11a", "W21_A11b",
        };

        // ============================================================================================
        // 〇、夹具：随包内置库 → 计划（与运行时同一条编译链）
        // ============================================================================================

        private sealed class Entry
        {
            public string SkillId;
            public SkillPrimitivePlan Plan;
            public SkillPrimitivePlan EmpowerPlan;
            public SkillCapability Caps;
            public bool Blocks;
        }

        private static readonly Lazy<List<Entry>> s_snapshot = new Lazy<List<Entry>>(BuildSnapshot);

        private static List<Entry> Snapshot()
        {
            return s_snapshot.Value;
        }

        private static List<Entry> BuildSnapshot()
        {
            IReadOnlyList<SkillDefV3> defs = LoadBaseline();
            var list = new List<Entry>(defs.Count);
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                SkillPrimitivePlan plan = CompileMainPlan(def);
                SkillPrimitivePlan empowerPlan = ComposeEmpowerCarrierPlan(def);
                SkillCapability caps = SkillCastCapabilityRules.Classify(plan, empowerPlan);
                list.Add(new Entry
                {
                    SkillId = def.SkillId,
                    Plan = plan,
                    EmpowerPlan = empowerPlan,
                    Caps = caps,
                    Blocks = SkillCastCapabilityRules.BlocksWhenUnarmed(def.SkillId, caps),
                });
            }
            return list;
        }

        /// <summary>
        /// 随包内置库 → **本锁的语义域**（器武魂 + 共享定义）。
        ///
        /// 【兽落库单 C 裁决 2026-12-06 · 选项 1】本文件的拍板数字（30 / 50 / 77 / 75 / 46 / 26 / 30…）是
        /// 「器武魂留包门禁」这一波的**器武魂专属边界**，不是「随包库总条数」。兽落库（252 条，`wuhun_id` = B01–B28）
        /// 把随包库推到 373 条后，若仍按整库取值，这组数字会被兽技的 84 条伤害位 / 56 条赋能位整体顶走，
        /// 既改写了本波的拍板值，也把两套语义（`weapon_filter{unarmed}` 赋能通道 vs 器武魂留包门禁）混成一张表。
        /// 因此取值域在此**单源收窄**：只取「器武魂（`wuhun_id` 前缀 `W`）+ 共享哨兵
        /// （<see cref="SkillDefV3Wire.SharedWuhunId"/>，其技能 id 形如 `SHARED_*`）」，**兽技不在域内**
        /// （兽侧施法门走 `ShouldDenyUnarmedCast` 的 `!isWeaponSoul` 第一闸，天然放行，与本锁无关）。
        ///
        /// 注：整库条数**刻意不在这里锁** —— 它会随每个数据批变化（121 → 373 → 445 → 455 → 506 → …），条数口径归
        /// `SkillBaselineFileTests.A1`；本锁只锁「域内 254 条的能力位边界」（W19-W21 落库波 203 → 254）。
        ///
        /// 【被动入池波 S4 2026-12-07 域收窄（拍板⑩）】本谓词改为 **器武魂 + 共享定义 + `Kind == Active`**：
        /// 随包库自此首次出现 `type=passive`（9 条 `W22_P0Na`，wuhun_id=W22 天然命中 `W` 前缀），
        /// 而本锁的语义是「**施法能力位**」——能力位由 `CompileMainPlan`（`ToActiveRowV2` → `TryCompile`）产出，
        /// 被动没有施放面、降型必失败 ⇒ 不加 kind 过滤会直接打死 `Builtin_*` 那组断言，而且数字也失去了意义。
        /// 收窄后域内仍是 **254** 条、八个快照数字一字不变（不是把被动「数进去再剔除」，而是根本不在域内）。
        /// </summary>
        private static bool InWeaponSoulScope(SkillDefV3 def)
        {
            if (def == null) return false;
            if (def.Kind != SkillDefKind.Active) return false;   // 被动无施法能力位（S4 收窄）
            string wuhunId = def.WuhunId ?? "";
            if (wuhunId.StartsWith("W", StringComparison.Ordinal)) return true;
            return string.Equals(wuhunId, SkillDefV3Wire.SharedWuhunId, StringComparison.Ordinal);
        }

        private static IReadOnlyList<SkillDefV3> LoadBaseline()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);

            // 取值域收窄的唯一落点（此处以外不许再过滤/再放宽；见 InWeaponSoulScope 的裁决注释）。
            IReadOnlyList<SkillDefV3> shipped = result.Defs;
            var scoped = new List<SkillDefV3>(shipped.Count);
            for (int i = 0; i < shipped.Count; i++)
            {
                if (InWeaponSoulScope(shipped[i])) scoped.Add(shipped[i]);
            }
            Assert.True(scoped.Count > 0, "器武魂 + 共享定义的取值域为空：过滤器写错，或随包库整份丢了器武魂");
            return scoped;
        }

        /// <summary>V3 定义 → 17 列行 → 计划（与 `SkillCustomPlanRegistry` / 旁表同一份降型+编译链）。</summary>
        private static SkillPrimitivePlan CompileMainPlan(SkillDefV3 def)
        {
            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out error),
                "「" + DescribeId(def) + "」V3→V2 降型失败：" + error);
            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, SkillRuntimeExtras.Capture(def), out plan, out error),
                "「" + DescribeId(def) + "」主计划编译失败：" + error);
            Assert.NotNull(plan);
            return plan;
        }

        /// <summary>
        /// 赋能攻击载荷的**载体计划**（`empower.attack_payload` 单独成一个只含该载荷的计划）。
        ///
        /// 为什么不用 `SkillEmpowerPayloadRegistry.Register` 走真表：旁表是**进程级静态字典**，而
        /// `SkillEmpowerRulesTests` 会 `Clear()` / `Register(单条)` 它；xUnit 默认按测试类并行 ⇒ 从本文件
        /// 触发 Register 会给那条既有用例制造真实竞态（`Assert.Equal(1, Count)` 会被本文件清掉）。
        /// 所以这里**逐字复刻** `SkillEmpowerRules.TryCompilePayloadPlan` 的合成四步（同一条
        /// `ToActiveRowV2` → 只换 payloads → 投送位压成 Instant + 清空投送参数 → 同一 `TryCompile`），
        /// 复刻口径由 `Lock_EmpowerCarrierCompositionMirrorsRuntime` 做源码锁盯着（漂移即红）。
        /// 唯一的口径差异：运行时走 `SkillDefV3ParamCodec.ToParamMap`（Core 内部可见性，测试项目拿不到），
        /// 这里用公开的 `SkillParamMap.FromDictionary`——两者都是「字典→不可变参数集」，编译期只读，行为等价。
        /// </summary>
        private static SkillPrimitivePlan ComposeEmpowerCarrierPlan(SkillDefV3 def)
        {
            if (def == null || def.Delivery != SkillDelivery.Empower) return null;
            SkillDefEmpowerV3 empower = def.Empower;
            if (empower == null || empower.AttackPayload == null) return null;

            ActiveSkillRowV2 row;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out error),
                "「" + DescribeId(def) + "」V3→V2 降型失败：" + error);

            row.Payloads = new List<SkillPayloadSpec>(1)
            {
                new SkillPayloadSpec(empower.AttackPayload.Kind,
                    SkillParamMap.FromDictionary(empower.AttackPayload.Params, ""), "")
            };
            row.Delivery = SkillDelivery.Instant;
            row.DeliveryParams = SkillParamMap.Empty;

            SkillPrimitivePlan carrier;
            Assert.True(SkillPrimitivePlan.TryCompile(row, SkillRuntimeExtras.Capture(def), out carrier, out error),
                "「" + DescribeId(def) + "」赋能载荷载体计划编译失败：" + error);
            Assert.NotNull(carrier);
            return carrier;
        }

        private static string DescribeId(SkillDefV3 def)
        {
            return def == null ? "<null>" : def.SkillId;
        }

        // ---------- 查询助手 ----------

        private static string[] Ids(Func<Entry, bool> predicate)
        {
            List<Entry> snap = Snapshot();
            var ids = new List<string>();
            for (int i = 0; i < snap.Count; i++)
            {
                if (predicate(snap[i])) ids.Add(snap[i].SkillId);
            }
            ids.Sort(StringComparer.Ordinal);
            return ids.ToArray();
        }

        private static int CountOf(Func<Entry, bool> predicate)
        {
            return Ids(predicate).Length;
        }

        private static Entry Find(string skillId)
        {
            List<Entry> snap = Snapshot();
            for (int i = 0; i < snap.Count; i++)
            {
                if (string.Equals(snap[i].SkillId, skillId, StringComparison.Ordinal)) return snap[i];
            }
            Assert.Fail("快照里没有「" + skillId + "」——254 条域内不允许缺条");
            return null;
        }

        private static bool Has(Entry e, SkillCapability bit)
        {
            return (e.Caps & bit) != SkillCapability.None;
        }

        private static bool Gates(Entry e)
        {
            return (e.Caps & (SkillCapability.Damage | SkillCapability.Empower)) != SkillCapability.None;
        }

        // ============================================================================================
        // 一、254 条全量快照（拍板数字）
        // ============================================================================================

        [Fact]
        public void Snapshot_ChannelOne_DirectDamageHitSet()
        {
            string[] actual = Ids(e => SkillCastCapabilityRules.HasDirectDamagePayload(e.Plan));
            Assert.Equal(46, actual.Length);   // 43 → 44（片 4a-1R：W05_A02a 处决 marker 块）→ 46（片 B6-a：W01/W19 折算 damage）
            Assert.Equal(ExpectedChannelOne, actual);
        }

        [Fact]
        public void Snapshot_ChannelTwo_LaunchProjectileHitSet()
        {
            string[] actual = Ids(e => SkillCastCapabilityRules.HasEmpowerLaunchProjectile(e.EmpowerPlan));
            Assert.Equal(ExpectedChannelTwo, actual);

            // 这 4 条的伤害**只在弹体子计划上**：主 plan 的 payloads 必须是空的
            // （否则②就是在替①数数，通道判据会被「顺手看见主载荷」蒙混过关）
            foreach (string id in ExpectedChannelTwo)
            {
                Entry e = Find(id);
                Assert.Empty(e.Plan.Payloads);
                Assert.NotNull(e.EmpowerPlan);
                Assert.NotEmpty(e.EmpowerPlan.Payloads);
            }
        }

        [Fact]
        public void Snapshot_ChannelThree_EmpowerDotDebuffHitSet()
        {
            // 规格点名的坑：W06_A03a 的 `apply_debuff:stat=dot` 在 `empower.attack_payload` 里，
            // 不在主 `payloads[]`。只看主计划会把它判成「纯赋能、无伤害」。
            string[] actual = Ids(e => SkillCastCapabilityRules.HasEmpowerDotDebuff(e.EmpowerPlan));
            Assert.Equal(ExpectedChannelThree, actual);

            Entry w06 = Find("W06_A03a");
            Assert.Empty(w06.Plan.Payloads);                       // 主载荷空 ⇒ 通道①看不见它
            Assert.False(SkillCastCapabilityRules.HasDirectDamagePayload(w06.Plan));
            Assert.NotNull(w06.EmpowerPlan);
            Assert.Single(w06.EmpowerPlan.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, w06.EmpowerPlan.Payloads[0].Kind);
            Assert.True(SkillCastCapabilityRules.IsDotStat(w06.EmpowerPlan.Payloads[0].StatRaw));
            Assert.True(Has(w06, SkillCapability.Damage));         // 仍必须进伤害位
        }

        [Fact]
        public void Snapshot_ChannelFour_CounterAttackReactiveWindowHitSet()
        {
            string[] actual = Ids(e => SkillCastCapabilityRules.HasCounterAttackReactiveWindow(e.Plan));
            Assert.Equal(ExpectedChannelFour, actual);

            // 片 B6-a 翻面：库内 `reactive_window` 受击技仍 **4** 条，但全都改走 delivery_params 修饰键
            //（载体 Kind = 作者载体 Instant）⇒ 载体 Kind 层 ReactiveWindow 计数 4 → **0**，判别面改钉 DeliveryPlan.IsReactive。
            // W18_A01a/b 仍靠 stun 载荷（BlockStunToPayload）入伤害位，但它们的 buff 不是 counter_attack ⇒ 本来就不入通道④；
            // W01_A06a/W19_A06a 已无 counter_attack buff（折算成 damage）⇒ 通道④ 2 → **0**。
            Assert.Equal(0, CountOf(e => e.Plan.Delivery != null && e.Plan.Delivery.Kind == SkillDelivery.ReactiveWindow));
            Assert.Equal(4, CountOf(e => e.Plan.Delivery != null && e.Plan.Delivery.IsReactive));
            Entry w01 = Find("W01_A06a");
            Assert.NotNull(w01.Plan.Delivery);
            Assert.True(w01.Plan.Delivery.IsReactive);
            Assert.Equal(SkillDelivery.Instant, w01.Plan.Delivery.Kind);
        }

        [Fact]
        public void Snapshot_DamageBitIsExactlyFourChannels()
        {
            // 伤害位**必须**等于四条通道的并集（既不能漏一条通道，也不能有别处偷偷置位）
            string[] damage = Ids(e => Has(e, SkillCapability.Damage));
            var union = new List<string>();
            union.AddRange(Ids(e => SkillCastCapabilityRules.HasDirectDamagePayload(e.Plan)));
            union.AddRange(Ids(e => SkillCastCapabilityRules.HasEmpowerLaunchProjectile(e.EmpowerPlan)));
            union.AddRange(Ids(e => SkillCastCapabilityRules.HasEmpowerDotDebuff(e.EmpowerPlan)));
            union.AddRange(Ids(e => SkillCastCapabilityRules.HasCounterAttackReactiveWindow(e.Plan)));
            union.Sort(StringComparer.Ordinal);

            Assert.Equal(damage, union.ToArray());
            Assert.Equal(ExpectedDamage, damage.Length);

            // 四条通道在 254 条上互不重叠（46 + 4 + 1 + 0 = 51 的前提，破了就是数字解释漂移）
            Assert.Equal(46, Ids(e => SkillCastCapabilityRules.HasDirectDamagePayload(e.Plan)).Length);
            Assert.Empty(Intersect(ExpectedChannelOne, ExpectedChannelTwo));
            Assert.Empty(Intersect(ExpectedChannelOne, ExpectedChannelThree));
            Assert.Empty(Intersect(ExpectedChannelOne, ExpectedChannelFour));
            Assert.Empty(Intersect(ExpectedChannelTwo, ExpectedChannelThree));
        }

        [Fact]
        public void Snapshot_MobilityExemptExactlyTwo()
        {
            // 白名单是 Core 常量，**恰好两条**且顺序即声明顺序（禁新增数据键 ⇒ 禁 cfg/JSON 化）
            Assert.Equal(ExpectedExempt, SkillCastCapabilityRules.MobilityExemptSkillIds);
            Assert.Equal(2, SkillCastCapabilityRules.MobilityExemptCount);

            foreach (string id in ExpectedExempt)
            {
                Entry e = Find(id);
                Assert.True(SkillCastCapabilityRules.IsMobilityExempt(id));
                Assert.True(Has(e, SkillCapability.Damage));   // 落在 BLOCK 集合里（有害伤位）
                Assert.False(e.Blocks);                        // 但门禁排除它
            }

            // 反例：同样有害伤位、不在白名单里的技必须被拦（防「豁免判据写成恒 true」）
            Entry other = Find("W01_A02a");
            Assert.True(Has(other, SkillCapability.Damage));
            Assert.False(SkillCastCapabilityRules.IsMobilityExempt("W01_A02a"));
            Assert.True(other.Blocks);

            // 边界：空/null/大小写变体都不豁免（宁可多拦一次，也不静默放行）
            Assert.False(SkillCastCapabilityRules.IsMobilityExempt(null));
            Assert.False(SkillCastCapabilityRules.IsMobilityExempt(""));
            Assert.False(SkillCastCapabilityRules.IsMobilityExempt("w04_a01a"));
        }

        [Fact]
        public void Snapshot_InertFlagEighteen()
        {
            // 【数据级缺口清零批 2026-12-08：24 → 23，唯一位移 = W05_A05a 缴械改 empower（见上方赋能位注释）】
            // 【P2 小机制片 B 2026-12-08：23 → 22，唯一位移 = W05_A02a 斩马摘掉零消费者惰性旗标 ⇒ 载荷为空、
            //  不再是「载荷全是 set_cooldown_or_flag」的旗标技（它现在是开关 + 处决窗口，走 finisher_window 通道）】
            // 23 条「只置旗标（载荷全是 set_cooldown_or_flag）、无伤害/赋能位」的技：判成 InertFlag，
            // 而**不是** Damage/Empower（它们今日放行；误判成伤害位会凭空把 BLOCK 抬高）。
            // B 波 V 片：W17_A09a 从 break_terrain 死载荷换成 `set_cooldown_or_flag{flag=dd_w17_vine_wall}`
            // ⇒ 落进本快照（23 → 24）。注意本位只描述**载荷形状**：那条旗标在骨墙运行时里真的被消费
            // （选藤蔓皮肤），所以「Inert」不等于「无效」；门禁结论两位下都是「不拦」（None → InertFlag 均 Blocks=false）。
            // 【合并 2026-12-08：B(−1 W05_A02a) + 元素转换(−4 开关变法 W04/W05_A09a/c) ⇒ 23 → **18**，方法名随动 Eighteen。】
            string[] actual = Ids(e => Has(e, SkillCapability.InertFlag));
            Assert.Equal(ExpectedInertFlag, actual);

            foreach (string id in ExpectedInertFlag)
            {
                Entry e = Find(id);
                Assert.True(Has(e, SkillCapability.InertFlag));
                Assert.False(Has(e, SkillCapability.Damage));
                Assert.False(Has(e, SkillCapability.Empower));
                Assert.False(Has(e, SkillCapability.Move));
                Assert.False(Has(e, SkillCapability.LatentDamage));
                Assert.False(e.Blocks);
                // 形态自证：载荷全是 set_cooldown_or_flag
                Assert.True(SkillCastCapabilityRules.HasOnlyInertFlagPayloads(e.Plan));
            }

            // InertFlag 与门禁位互斥（判据里的守卫；破了就是「有伤害的技被旗标位盖成零效果」）
            Assert.Equal(0, CountOf(e => Has(e, SkillCapability.InertFlag) && Gates(e)));
        }

        [Fact]
        public void Snapshot_MoveBitSeventeen()
        {
            string[] actual = Ids(e => Has(e, SkillCapability.Move));
            Assert.Equal(ExpectedMove, actual);

            // 17 = 17 条 dash_move；B5a 之前其中 5 条另挂 special_traversal（两判据是「或」，不是「与」）。
            // 模块组装化批 B5b：`special_traversal` 枚举成员已摘除、`IsMovePlan` 的 handler 臂已删 ⇒
            // 位移位**只能**由 dash_move 提供；17 条一条不少就是「删臂不塌位」的实证。
            Assert.Equal(17, CountOf(e => e.Plan.Delivery != null && e.Plan.Delivery.Kind == SkillDelivery.DashMove));

            // W11-W18 落库波：位移 ∩ 拦截 = **2** 条（W15_A04a 裂地突进 / W18_A04a 盾冲）——两者既是 dash_move
            // 又有通道①直伤，`.BlocksWhenUnarmed` 按「伤害位 ∧ 非豁免」照常拦；其余 13 条位移技仍放行。
            // （批 A 新增的两条位移技 SHARED_CASTLE / W18_A08a 载荷只有增益/减益，无直伤 ⇒ 不抬高拦截数。）
            // 旧断言写 0 是 121 条期的**观察值**（当时位移位只在两条豁免上与伤害位相交），不是判据本身。
            Assert.Equal(2, CountOf(e => Has(e, SkillCapability.Move) && e.Blocks));
            string[] blockedMovers = Ids(e => Has(e, SkillCapability.Move) && e.Blocks);
            Assert.Equal(new[] { "W15_A04a", "W18_A04a" }, blockedMovers);
        }

        [Fact]
        public void Snapshot_ReservedBitsHaveNoProducer()
        {
            // Heal / Control / Buff 是本波**预留**位：门禁不读、也没有判据落地。
            // 这条锁的作用：将来谁想给它们接判据，必须先改这条（顺带重新审一遍门禁边界）。
            Assert.Equal(0, CountOf(e => Has(e, SkillCapability.Heal)));
            Assert.Equal(0, CountOf(e => Has(e, SkillCapability.Control)));
            Assert.Equal(0, CountOf(e => Has(e, SkillCapability.Buff)));

            // 顺便锁住「预留位不参与门禁」：掩掉这三位的任意组合，BLOCK 结论不变
            List<Entry> snap = Snapshot();
            SkillCapability reserved = SkillCapability.Heal | SkillCapability.Control | SkillCapability.Buff;
            for (int i = 0; i < snap.Count; i++)
            {
                Assert.Equal(snap[i].Blocks,
                    SkillCastCapabilityRules.BlocksWhenUnarmed(snap[i].SkillId, snap[i].Caps & ~reserved));
            }
        }

        [Fact]
        public void Snapshot_ParsedVocabularyAgreesWithRaw()
        {
            // 判据用的是**解析后的**词表（StatusStat.CounterAttack / SkillDebuffKind.Dot），
            // 预算与旧口径用的是**原文串**。两者在 254 条上必须逐条等价，否则「同一件事两种读法」
            // 会在换一种写法（大小写/别名）时静默分叉。本条把等价性锁在快照上。
            List<Entry> snap = Snapshot();
            int debuffDot = 0;
            int counterAttack = 0;
            for (int i = 0; i < snap.Count; i++)
            {
                CheckPayloads(snap[i].SkillId, snap[i].Plan);
                CheckPayloads(snap[i].SkillId, snap[i].EmpowerPlan);
            }
            // 片 B6-a：W01/W19 的 `apply_buff:stat=counter_attack` 已折算成 `damage{scale:1,type:slash}` ⇒ 原文串计数 2 → **0**
            //（词表↔原文等价性锁保留：以后有谁再引入 counter_attack buff，两边仍必须同时看见）；`dot` 仍 1 条。
            Assert.Equal(1, debuffDot);
            Assert.Equal(0, counterAttack);

            void CheckPayloads(string skillId, SkillPrimitivePlan plan)
            {
                if (plan == null || plan.Payloads == null) return;
                for (int i = 0; i < plan.Payloads.Count; i++)
                {
                    PayloadPlan p = plan.Payloads[i];
                    if (p == null) continue;
                    if (p.Kind == SkillPayloadKind.ApplyDebuff)
                    {
                        bool raw = SkillCastCapabilityRules.IsDotStat(p.StatRaw);
                        bool parsed = p.HasDebuffKind && p.DebuffKind == SkillDebuffKind.Dot;
                        Assert.Equal(parsed, raw);
                        if (raw) debuffDot++;
                    }
                    if (p.Kind == SkillPayloadKind.ApplyBuff)
                    {
                        bool raw = string.Equals(p.StatRaw, "counter_attack", StringComparison.Ordinal);
                        bool parsed = p.HasBuffStat && p.BuffStat == StatusStat.CounterAttack;
                        Assert.Equal(parsed, raw);
                        if (raw) counterAttack++;
                    }
                }
            }
        }

        // ============================================================================================
        // 二、判据单测（每通道一正一反 + 豁免 + 赋能位 + 位移位）
        // ============================================================================================

        [Fact]
        public void Unit_ChannelOne_PositiveAndNegative()
        {
            // 正例：damage 载荷
            SkillDefV3 damage = NewDef("CAP_TEST_C1_DAMAGE", SkillDelivery.Instant);
            damage.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            SkillPrimitivePlan damagePlan = CompileMainPlan(damage);
            Assert.True(SkillCastCapabilityRules.HasDirectDamagePayload(damagePlan));
            Assert.True(SkillCastCapabilityRules.Classify(damagePlan, null).HasFlag(SkillCapability.Damage));
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed(damagePlan, null));

            // 正例：dot 载荷同样算通道①
            SkillDefV3 dot = NewDef("CAP_TEST_C1_DOT", SkillDelivery.Instant);
            dot.Payloads.Add(Payload(SkillPayloadKind.Dot, "scale", "1", "type", "poison", "duration", "4", "interval", "1"));
            Assert.True(SkillCastCapabilityRules.HasDirectDamagePayload(CompileMainPlan(dot)));

            // 反例：只置旗标（无伤害）
            SkillDefV3 flag = NewDef("CAP_TEST_C1_FLAG", SkillDelivery.Instant);
            flag.Payloads.Add(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "cap_test_flag"));
            SkillPrimitivePlan flagPlan = CompileMainPlan(flag);
            Assert.False(SkillCastCapabilityRules.HasDirectDamagePayload(flagPlan));
            Assert.False(SkillCastCapabilityRules.Classify(flagPlan, null).HasFlag(SkillCapability.Damage));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed(flagPlan, null));
            Assert.True(SkillCastCapabilityRules.Classify(flagPlan, null).HasFlag(SkillCapability.InertFlag));
        }

        [Fact]
        public void Unit_ChannelTwo_PositiveAndNegative()
        {
            // 正例：empower + attack_payload = launch_projectile ⇒ 伤害位 + 赋能位
            SkillDefV3 launch = NewEmpowerDef("CAP_TEST_C2_LAUNCH",
                Payload(SkillPayloadKind.LaunchProjectile, "direction", "auto", "scale", "1", "type", "slash"));
            SkillPrimitivePlan launchPlan = CompileMainPlan(launch);
            SkillPrimitivePlan launchCarrier = ComposeEmpowerCarrierPlan(launch);
            Assert.True(SkillCastCapabilityRules.HasEmpowerLaunchProjectile(launchCarrier));
            SkillCapability caps = SkillCastCapabilityRules.Classify(launchPlan, launchCarrier);
            Assert.True(caps.HasFlag(SkillCapability.Damage));
            Assert.True(caps.HasFlag(SkillCapability.Empower));
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed(launchPlan, launchCarrier));

            // 反例：empower + attack_payload = damage ⇒ 不算通道②（但仍因 empower 门禁拦住，
            // 这正是「②只影响审计位、不影响闸门」的证明）
            SkillDefV3 dmg = NewEmpowerDef("CAP_TEST_C2_DAMAGE",
                Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            SkillPrimitivePlan dmgCarrier = ComposeEmpowerCarrierPlan(dmg);
            Assert.False(SkillCastCapabilityRules.HasEmpowerLaunchProjectile(dmgCarrier));
            Assert.False(SkillCastCapabilityRules.HasDirectDamagePayload(CompileMainPlan(dmg)));
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed(CompileMainPlan(dmg), dmgCarrier));

            // 反例：非 empower 技即便真挂了 launch 载荷，也没有载体计划可查 ⇒ 通道②不成立
            SkillDefV3 plain = NewDef("CAP_TEST_C2_PLAIN", SkillDelivery.Instant);
            plain.Payloads.Add(Payload(SkillPayloadKind.LaunchProjectile, "direction", "auto", "scale", "1"));
            Assert.Null(ComposeEmpowerCarrierPlan(plain));
            Assert.False(SkillCastCapabilityRules.HasEmpowerLaunchProjectile(null));
        }

        [Fact]
        public void Unit_ChannelThree_PositiveAndNegative()
        {
            // 正例：empower + attack_payload = apply_debuff:stat=dot
            SkillDefV3 dotDebuff = NewEmpowerDef("CAP_TEST_C3_DOTDEBUFF",
                Payload(SkillPayloadKind.ApplyDebuff, "stat", "dot", "value", "6", "duration", "4"));
            SkillPrimitivePlan carrier = ComposeEmpowerCarrierPlan(dotDebuff);
            Assert.True(SkillCastCapabilityRules.HasEmpowerDotDebuff(carrier));
            Assert.True(SkillCastCapabilityRules.Classify(CompileMainPlan(dotDebuff), carrier).HasFlag(SkillCapability.Damage));

            // 反例：stat=slow 的减益不是 DoT 伤害
            SkillDefV3 slow = NewEmpowerDef("CAP_TEST_C3_SLOW",
                Payload(SkillPayloadKind.ApplyDebuff, "stat", "slow", "value", "30", "duration", "3"));
            SkillPrimitivePlan slowCarrier = ComposeEmpowerCarrierPlan(slow);
            Assert.False(SkillCastCapabilityRules.HasEmpowerDotDebuff(slowCarrier));

            // 边界：主载荷里的 `apply_debuff:stat=dot` **不算**四条伤害通道 —— 规格 §2.2 通道① 只认
            // `damage` / `dot` 两种 kind，通道③ 明写「位置在 empower.attack_payload 内」。
            // 这里同时验两件事：
            //   ① 形状判据（HasEmpowerDotDebuff）只看载荷块，主计划送进去也返回 true —— 所以载体身份
            //      必须由调用方（旁表/宿主）保证，不能拿主计划凑；
            //   ② Classify 里的「赋能投送」守卫拦住了这个误用：非 empower 技即便被误传主计划当载体，
            //      也不会凭空多出伤害位。
            SkillDefV3 mainDebuff = NewDef("CAP_TEST_C3_MAIN", SkillDelivery.Instant);
            mainDebuff.Payloads.Add(Payload(SkillPayloadKind.ApplyDebuff, "stat", "dot", "value", "6", "duration", "4"));
            SkillPrimitivePlan mainPlan = CompileMainPlan(mainDebuff);
            Assert.True(SkillCastCapabilityRules.HasEmpowerDotDebuff(mainPlan));
            Assert.False(SkillCastCapabilityRules.Classify(mainPlan, mainPlan).HasFlag(SkillCapability.Damage));
            Assert.False(SkillCastCapabilityRules.Classify(mainPlan, null).HasFlag(SkillCapability.Damage));
            Assert.False(SkillCastCapabilityRules.HasDirectDamagePayload(mainPlan));
        }

        [Fact]
        public void Unit_ChannelFour_PositiveAndNegative()
        {
            // 正例：reactive_window + apply_buff:stat=counter_attack
            SkillDefV3 parry = NewDef("CAP_TEST_C4_PARRY", SkillDelivery.ReactiveWindow);
            parry.DeliveryParams["window"] = "5";
            parry.DeliveryParams["charges"] = "1";
            parry.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "counter_attack", "value", "120", "duration", "5"));
            SkillPrimitivePlan parryPlan = CompileMainPlan(parry);
            Assert.True(SkillCastCapabilityRules.HasCounterAttackReactiveWindow(parryPlan));
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed(parryPlan, null));

            // 反例 1：同样是 reactive_window，但 buff 不是 counter_attack
            SkillDefV3 notCounter = NewDef("CAP_TEST_C4_OTHER", SkillDelivery.ReactiveWindow);
            notCounter.DeliveryParams["window"] = "5";
            notCounter.DeliveryParams["charges"] = "1";
            notCounter.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "20", "duration", "5"));
            Assert.False(SkillCastCapabilityRules.HasCounterAttackReactiveWindow(CompileMainPlan(notCounter)));

            // 反例 2：counter_attack 挂在别的投送上（不是弹反窗口）⇒ 通道④不成立
            SkillDefV3 instantCounter = NewDef("CAP_TEST_C4_INSTANT", SkillDelivery.Instant);
            instantCounter.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "counter_attack", "value", "120", "duration", "5"));
            Assert.False(SkillCastCapabilityRules.HasCounterAttackReactiveWindow(CompileMainPlan(instantCounter)));
        }

        [Fact]
        public void Unit_EmpowerBit()
        {
            SkillDefV3 empower = NewEmpowerDef("CAP_TEST_EMP", Payload(SkillPayloadKind.HealResource, "resource", "hp", "amount", "10"));
            SkillPrimitivePlan plan = CompileMainPlan(empower);
            SkillCapability caps = SkillCastCapabilityRules.Classify(plan, ComposeEmpowerCarrierPlan(empower));
            Assert.True(caps.HasFlag(SkillCapability.Empower));
            // 治疗载荷不该被错判成伤害位（通道①只认 damage/dot）
            Assert.False(caps.HasFlag(SkillCapability.Damage));

            SkillDefV3 instant = NewDef("CAP_TEST_NOEMP", SkillDelivery.Instant);
            instant.Payloads.Add(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "cap_test_noemp"));
            Assert.False(SkillCastCapabilityRules.Classify(CompileMainPlan(instant), null).HasFlag(SkillCapability.Empower));
        }

        [Fact]
        public void Unit_MoveBit()
        {
            // dash_move 投送
            SkillDefV3 dash = NewDef("CAP_TEST_MOVE_DASH", SkillDelivery.DashMove);
            dash.DeliveryParams["distance"] = "8";
            dash.DeliveryParams["mode"] = "charge";
            SkillPrimitivePlan dashPlan = CompileMainPlan(dash);
            Assert.True(SkillCastCapabilityRules.IsMovePlan(dashPlan));
            Assert.True(SkillCastCapabilityRules.Classify(dashPlan, null).HasFlag(SkillCapability.Move));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed(dashPlan, null));

            // 模块组装化批 B5b 翻面：`special_traversal` 钩子已硬退役，**投送不是 dash_move 就不再算位移位**
            // （旧行为：钩子单独给位移位）。这张卡保留成反例，钉住「位移位只认 dash_move」的新口径。
            SkillDefV3 traversal = NewDef("CAP_TEST_MOVE_TRAVERSAL", SkillDelivery.Instant);
            traversal.Payloads.Add(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "cap_test_traversal"));
            SkillPrimitivePlan traversalPlan = CompileMainPlan(traversal);
            Assert.False(SkillCastCapabilityRules.IsMovePlan(traversalPlan));
            Assert.False(SkillCastCapabilityRules.Classify(traversalPlan, null).HasFlag(SkillCapability.Move));

            // 反例：普通技没有位移位
            SkillDefV3 plain = NewDef("CAP_TEST_MOVE_PLAIN", SkillDelivery.Instant);
            plain.Payloads.Add(Payload(SkillPayloadKind.SetCooldownOrFlag, "flag", "cap_test_plain"));
            Assert.False(SkillCastCapabilityRules.IsMovePlan(CompileMainPlan(plain)));
            Assert.False(SkillCastCapabilityRules.IsMovePlan(null));
        }

        [Fact]
        public void Unit_BlocksWhenUnarmed_ExemptAndNonExempt()
        {
            // 豁免正例：白名单 id + 伤害位 ⇒ 放行
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed("W04_A01a", SkillCapability.Damage));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed("W06_A01a", SkillCapability.Damage | SkillCapability.Move));
            // 豁免反例：非白名单 id + 伤害位 ⇒ 拦
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed("W01_A02a", SkillCapability.Damage));
            // 赋能位同样拦（规格拍板 A：全部赋能，含非伤害赋能）
            Assert.True(SkillCastCapabilityRules.BlocksWhenUnarmed("W01_A01a", SkillCapability.Empower));
            // 无伤害/赋能位 ⇒ 任何 id 都放行（位移、治疗、辅助、惰性旗标）
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed("W01_A04a", SkillCapability.Move));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed("CAP_ANY", SkillCapability.InertFlag | SkillCapability.LatentDamage));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed("CAP_ANY", SkillCapability.None));
            // null 计划不拦（宿主在「无 plan」路径本来就走 DataMissing 硬拒，不该在这里二次拒）
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed((SkillPrimitivePlan)null));
            Assert.False(SkillCastCapabilityRules.BlocksWhenUnarmed(null, null));
        }

        [Fact]
        public void Unit_ConvenienceOverload_MatchesTwoArgForm()
        {
            // 宿主只调 `Classify(plan)` / `BlocksWhenUnarmed(plan)`（内部查赋能旁表一次）。
            // 这两条重载必须与显式传参逐位一致 —— 否则门禁与 HUD 会读到两份不同答案。
            // 用合成 id 避开旁表里可能存在的真实条目（旁表按 skillId 索引）。
            SkillDefV3 def = NewDef("CAP_TEST_OVERLOAD", SkillDelivery.Instant);
            def.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale", "1", "type", "slash"));
            SkillPrimitivePlan plan = CompileMainPlan(def);
            Assert.Equal(SkillCastCapabilityRules.Classify(plan, null), SkillCastCapabilityRules.Classify(plan));
            Assert.Equal(SkillCastCapabilityRules.BlocksWhenUnarmed(plan, null), SkillCastCapabilityRules.BlocksWhenUnarmed(plan));
            Assert.Equal(SkillCapability.None, SkillCastCapabilityRules.Classify((SkillPrimitivePlan)null));
        }

        [Fact]
        public void Unit_Describe()
        {
            Assert.Equal("None", SkillCastCapabilityRules.Describe(SkillCapability.None));
            Assert.Equal("Damage|Empower", SkillCastCapabilityRules.Describe(SkillCapability.Damage | SkillCapability.Empower));
            Assert.Equal("Move|InertFlag", SkillCastCapabilityRules.Describe(SkillCapability.Move | SkillCapability.InertFlag));
        }

        // ============================================================================================
        // 三、源码锁（零新增数据键 / 预算只复用枚举面且锚不漂 / 载体合成与运行时同形）
        // ============================================================================================

        [Fact]
        public void Lock_CapabilityRuleFile_NoNewDataKeys_WhitelistIsConstant()
        {
            string code = SourceLockKit.StripComments(ReadSource("src", "Core", "SkillCastCapabilityRules.cs"));

            // ① 纯核心层：零 Unity / BepInEx / Harmony 引用（去掉注释后再判，避免注释里的说明文字误伤）
            Assert.DoesNotContain("UnityEngine", code);
            Assert.DoesNotContain("BepInEx", code);
            Assert.DoesNotContain("Harmony", code);

            // ② 零数据/配置读入：本波明令「禁新增任何数据键 / JSON 键 / cfg 键」
            Assert.DoesNotContain("DataPaths", code);
            Assert.DoesNotContain("GetConfig", code);
            Assert.DoesNotContain("File.", code);
            Assert.DoesNotContain("MiniJson", code);
            Assert.DoesNotContain("SkillForgeLibraryCodec", code);
            foreach (string forbidden in new[] { "cast_gate", "CastGate", "capability_bits", "blocks_unarmed", "mobility_exempt" })
            {
                Assert.DoesNotContain(forbidden, code);
            }

            // ③ 白名单是 Core 常量：位移豁免两条 + 背包施法豁免三只（W16/W17/W22）都在常量数组里
            Assert.Equal(2, CountOccurrences(code, "\"W0"));
            Assert.Contains("\"W04_A01a\"", code);
            Assert.Contains("\"W06_A01a\"", code);
            // 2026-12-20 小修批 F-17：背包施法豁免白名单（三只各出现一次，防散落第二份）
            Assert.Equal(1, CountOccurrences(code, "\"W16\""));
            Assert.Equal(1, CountOccurrences(code, "\"W17\""));
            Assert.Equal(1, CountOccurrences(code, "\"W22\""));

            // ④ 唯一的外部依赖 = 赋能旁表的一次查询（禁在本类里再拼第二份计划/校验链）
            Assert.Equal(1, CountOccurrences(code, "SkillEmpowerPayloadRegistry.PlanOf("));
            Assert.DoesNotContain("SkillPrimitivePlan.TryCompile", code);
            Assert.DoesNotContain("SkillDefV3Downcast", code);

            // ⑤ 数据侧同锁：随包内置库与四表的表头都不得出现本波候选键（出现即联机换包边界）
            string baseline = File.ReadAllText(
                Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]), Encoding.UTF8);
            foreach (string forbidden in new[] { "cast_gate", "capability_bits", "blocks_unarmed", "mobility_exempt", "hold_weapon" })
            {
                Assert.DoesNotContain(forbidden, baseline);
            }
            string csvHeader = FirstLine(Path.Combine(RepoRoot(), "data", "active_skill_defs.csv"));
            foreach (string forbidden in new[] { "gate", "capabilit" })
            {
                Assert.DoesNotContain(forbidden, csvHeader);
            }
        }

        [Fact]
        public void Lock_BudgetReusesEnumFace_AnchorsIntact()
        {
            string budget = ReadSource("src", "Core", "SkillForgeBudget.cs");
            Assert.DoesNotContain("SkillCastCapabilityRules", budget);
            Assert.DoesNotContain("Math.Max(", budget);
            Assert.Contains("SkillForgeIntegralRules.Estimate", budget);
            Assert.DoesNotContain("SkillCapability.", budget);
            Assert.DoesNotContain("BlocksWhenUnarmed", budget);

            string engine = ReadSource("src", "Core", "SkillForgeIntegralRules.cs");
            Assert.Contains("case SkillPayloadKind.Dot:", engine);
            Assert.Contains("case SkillPayloadKind.ApplyDebuff:", engine);
        }

        [Fact]
        public void Lock_EmpowerCarrierCompositionMirrorsRuntime()
        {
            // 本文件的载体合成助手复刻 `SkillEmpowerRules.TryCompilePayloadPlan` 的合成四步（理由见该助手注释：
            // 不走真表是为了不给 SkillEmpowerRulesTests 制造静态旁表竞态）。运行时合成链一旦改形，
            // 这里必须同步 —— 否则快照判的就是「另一个合成结果」。
            // 四步 = ① 只换 payloads（单块）；② 投送位压成 Instant；③ 清空投送参数；④ 同一 TryCompile。
            // 注：第①步调参数集构造器（Core 内部可见性）在测试侧换成公开的 FromDictionary，故锁的是
            // 「单块 SkillPayloadSpec(kind, 参数集, "")」这个形状 + 后三步原文。
            // P2 波 · 片 1a：形状 +1 项——第 5 个参数是块级条件承接位（P2-5，`attackPayload.Condition`），
            // 漏传就会让赋能攻击载荷的 `condition{target_debuff}` 在编译前静默丢失。
            // 片 4a-2：再 +1 项——第 6 个参数是块级时机承接位（`attackPayload.Timing`，缺键态 null 保真）。
            string empowerRules = ReadSource("src", "Core", "SkillEmpowerRules.cs");
            Assert.Contains("new SkillPayloadSpec(attackPayload.Kind, SkillDefV3ParamCodec.ToParamMap(attackPayload.Params), \"\", attackPayload.Condition, attackPayload.Timing)", empowerRules);
            Assert.Contains("row.Payloads = new List<SkillPayloadSpec>(1)", empowerRules);
            Assert.Contains("row.Delivery = SkillDelivery.Instant;", empowerRules);
            Assert.Contains("row.DeliveryParams = SkillParamMap.Empty;", empowerRules);
            Assert.Contains("SkillPrimitivePlan.TryCompile(row, extras, out plan, out error);", empowerRules);
        }

        [Fact]
        public void Budget_DotAndDebuffDot_NowUseDifferentChannels_20261222()
        {
            // 2026-12-22 伤害当量池：Dot 载荷走当量池（每跳倍率×跳数×0.9，共享免费档）；
            // ApplyDebuff:stat=dot 属非伤害块，**仍走原 PayloadCost 不动**（总倍率×4，无免费档）⇒ 两者不再等值。
            // 夹具 scale 2 / duration 6 / interval 2 ⇒ 3 跳：
            //   Dot 当量 = 2×3×0.9 = 5.4 ⇒ (5.4−1)×4 = 17.6 分；
            //   ApplyDebuff dot 原口径 = 2×3×4 = 24 分。
            float? dotScore = SkillForgeBudget.Score(DotShapeDef("CAP_BUDGET_DOT", SkillPayloadKind.Dot));
            float? debuffScore = SkillForgeBudget.Score(DotShapeDef("CAP_BUDGET_DEBUFF", SkillPayloadKind.ApplyDebuff));
            Assert.True(dotScore.HasValue && debuffScore.HasValue);
            float dotCost = SkillForgeIntegralRules.DamageEquivalentCost(2f * 3f * SkillIntegralRates.DotEquivalentDiscount);
            float debuffCost = 2f * 3f * SkillIntegralRates.DamageCostPerEquivalent;
            Assert.Equal(17.6f, dotCost, 3);
            Assert.Equal(24f, debuffCost, 3);
            Assert.Equal(debuffCost - dotCost, dotScore.Value - debuffScore.Value, 3);   // 剩余积分：耗分高的 dot 更低

            float? damageScore = SkillForgeBudget.Score(DotShapeDef("CAP_BUDGET_DAMAGE", SkillPayloadKind.Damage));
            Assert.True(damageScore.HasValue);
            Assert.NotEqual(dotScore.Value, damageScore.Value, 3);

        }

        // ============================================================================================
        // 四、夹具助手
        // ============================================================================================

        private static SkillDefV3 NewDef(string skillId, SkillDelivery delivery)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "测试",
                Name = "能力位单测",
                Delivery = delivery,
                Enabled = true,
                DmgScale = 1f,
            };
        }

        private static SkillDefV3 NewEmpowerDef(string skillId, SkillDefPayloadV3 attackPayload)
        {
            SkillDefV3 def = NewDef(skillId, SkillDelivery.Empower);
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Time,
                WindowTime = 6f,
                Repeat = SkillDefRepeatMode.Refresh,
                AttackPayload = attackPayload,
            };
            return def;
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] keyValues)
        {
            var payload = new SkillDefPayloadV3
            {
                Kind = kind,
                Params = new Dictionary<string, string>(StringComparer.Ordinal),
            };
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                payload.Params[keyValues[i]] = keyValues[i + 1];
            }
            return payload;
        }

        /// <summary>预算对照夹具：同一组参数分别以 dot / apply_debuff / damage 承载（只差 kind）。</summary>
        private static SkillDefV3 DotShapeDef(string skillId, SkillPayloadKind kind)
        {
            SkillDefV3 def = NewDef(skillId, SkillDelivery.Instant);
            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "scale", "2" },
                { "duration", "6" },
                { "interval", "2" },
                { "type", "poison" },
            };
            if (kind == SkillPayloadKind.ApplyDebuff) map["stat"] = "dot";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = kind, Params = map });
            return def;
        }

        // ---------- 通用小工具 ----------

        private static string[] Intersect(string[] a, string[] b)
        {
            var hit = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                for (int j = 0; j < b.Length; j++)
                {
                    if (string.Equals(a[i], b[j], StringComparison.Ordinal)) hit.Add(a[i]);
                }
            }
            hit.Sort(StringComparer.Ordinal);
            return hit.ToArray();
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string FirstLine(string path)
        {
            using (var reader = new StreamReader(path, Encoding.UTF8))
            {
                return reader.ReadLine() ?? "";
            }
        }

        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
