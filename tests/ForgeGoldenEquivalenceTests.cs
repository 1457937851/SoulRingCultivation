using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4a-2（规格 §2 B1）**黄金等价 oracle**：内置库 1082 条逐条
    /// <c>compile(adapter(v4))</c> vs <c>compile(v3 原库)</c> 的**计划级 diff**（不是定义层字节差）。
    ///
    /// 口径（规格 §2 B1 / §9 B15 / §9 A6-R / §9 B14）：
    /// <list type="bullet">
    /// <item><b>比对面 = 编译后的 <see cref="SkillPrimitivePlan"/> 全字段树</b>：反射展平 public 实例字段 +
    ///   <see cref="SkillParamMap"/>（原文/逐键/键数）+ 任意 <see cref="IDictionary"/>（载荷 params 亦是字典），
    ///   路径文本索引归一定位到「第 N 块」。凡计划里能被运行时读到的值都在比对面内；
    ///   <c>Delivery.RawParams</c> 原文文本也在内（v3 显式写缺省键 ↔ v4 省键的<b>表示差</b>必须登记，
    ///   否则「缺省键被删」这类静默漂移会被当成「无差异」放行）。</item>
    /// <item><b>白名单只容许意图变更</b>：每条差异项都必须命中「该行所属类目」的谓词；每类目的枚举 id 集
    ///   必须**逐字节等于**实跑命中集（多一条少一条都红），类目并集必须**等于**差异行集
    ///   ⇒ 任何未登记的新漂移（新字段、新行、类目串台）立刻红。</item>
    /// <item><b>0 编译失败锁</b>：两侧每条 active 都必须编译成功（v3 侧 = 对照组，v4 侧 = 适配器产物）；
    ///   504 条被动由定义层逐字节等价单独锁（被动不走 TryCompile 的既有口径）。</item>
    /// <item><b>B15 过渡登记</b>：toggle 52 行只保留 zone 层（Extras.Toggle 消失）是拍板意图，非回归。</item>
    /// </list>
    /// <para>
    /// 变更纪律：本文件是**金标准**，数字与 id 全部来自实跑（2026-12-09 staged v4 首跑：390 同/188 差/0 失败；
    /// 同日 dash step 回填修复后重跑：394 同/184 差/0 失败；oracle 搬库重跑定案：406 同/172 差/0 失败；
    /// 片 4a-1R 处决并入 damage 后重跑：**408 同/170 差**——W05_A02b / W06_A07a 的处决块并入现有 damage 块后
    /// 出料位级等价（scale 钉 1 中性 + 剥 execute/hp_threshold），两行退出差异集，只剩 W05_A02a marker 块）。
    /// 片 B6-a 受击回触发层后重跑：**406 同/172 差**——W01_A06a/W19_A06a 新进差异集（载体槽 reactive_window→instant
    /// + counter_attack 折算成 damage{1,slash} + dmg_scale 0→2.88），两行退出「计划级完全一致」。
    /// 模块组装化批 B5a（v3 源库 9 行改）后重跑：**405 同/173 差**——只有 W06_A05a 一位新进差异集（删 handler 后
    /// 它与 v3 只剩 `plan.SpecialHandler` 一处差），其余 8 行原本就在差异集里（只多登记 handler 条目）；
    /// W01/W19 另多「载体槽 ChannelHold→Projectile + speed 24/interval 0.5/guide_orbit」四项（ChannelProjectileCarrier）。
    /// 注意：v3 侧读的是**冻结件**（`dev/migration/golden/skill_baseline_v3_frozen.json`，本轮改源库前的字节副本），
    /// 不是被改过的 `dev/migration/skill_baseline_v3.json`。
    /// C 平衡批 C1（2026-12-14）：W04_P06a 描述意图变更（「下一击」→「每次命中」，O-8 = N-a），
    /// 被动定义层一致数 **447 → 446**，新登记集 IntendedDescDriftIds（与 PassiveA2RetiredIds 并列、禁塞进去）。
    /// 数据或适配器改动后若本 oracle 变红 ⇒ 先判定「是登记过的意图变更吗」：是则连同规格一起改本表，
    /// 不是则是真回归——**禁止直接把实测值抄进白名单**（那会让 oracle 变成「只会复述现状的哑巴」）。
    /// </para>
    /// </summary>
    public sealed class ForgeGoldenEquivalenceTests
    {
        // ---------------------------------------------------------------- 实跑基线（首跑定案值）
        // [规格同步 · 2026-12-25 条件型被动扩充批] 冻结件 v3 恒 1082 行（不许改字节）；v4 新增 480 条 v4-only 条件被动 ⇒ 1562。
        private const int LibraryRowCount = 1082;            // 冻结件行数（v3 基准）
        private const int ActiveRowCount = 578;
        private const int PassiveRowCount = 504;             // 冻结件被动数
        private const int V4RowCount = 1562;                 // 随包 v4 行数
        private const int V4PassiveRowCount = 984;           // 随包 v4 被动数（504 + 480）
        private const int NewConditionalPassiveCount = 480;  // 新增 v4-only 条件被动（冻结件无行）
        // [规格同步 · 2026-12-24 槽位重排] ActiveSameCount 341 → 295：114 条重排主动里 46 条原为计划级一致 ⇒ 新进差异集（SlotReslot 类目）
        // [规格同步 · 2026-12-25 组合拳批] 组合拳改主动 521 行（Step1 cd/cost→1 + Step2 放大主效果）⇒ 相对冻结件
        // 计划级完全一致 295 → **2**、差异行 283 → **576**（原同集 295 里 293 行新进差异集；未编辑的 57 行多数原已在差异集）。
        // [规格同步 · 2026-12-26 conjure_food 数据回归修复] W22_A01a~A05a 的 cd/cost_spirit 恢复冻结件原值（24/38、22/36、26/40、28/42、27/41）
        // ⇒ 这 5 条与冻结件的差异清零（原仅在组合拳 Step1 被改这两字段）⇒ 计划级完全一致 2 → **7**、差异行 576 → **571**。
        private const int ActiveSameCount = 7;      // 计划级完全一致（406 → 401：legacy 退役批·R1b 的 5 行
                                                     // A11 重建值进入差异集 —— W03_A05a / W21_A05a（静态 ×1.3）/
                                                     // W08_A01a / W08_A01b（flat 折算）/ W07_A08a（瞬时医域+圈选）；
                                                     // 401 → 400：荆棘领域改开关型（W12_A09a instant→zone）进入差异集）
                                                     // [规格同步 · 2026-12-22 位移距离全翻倍] 400 → 390：内置库 17 条 dash_move
                                                     // 的 delivery_params.distance 全部 ×2，其中 10 条原本计划级完全一致的行进入差异集
                                                     // （W01_A04a / W02_A04a / W06_A05a / SHARED_BLINK / W11_A02a / W13_A02a /
                                                     // W15_A04a / W18_A04a / W19_A04a / W20_A04a）
                                                     // [规格同步 · 2026-12-22 负分调值] 390 → 341：55 条负分内置技逐条
                                                     // 调值（甲组 36 + 乙组 14 + 丙组 5），其中 49 条原计划级完全一致的
                                                     // 行新进差异集；另 6 条原已在差异集（W01_A08b / W19_A08b / W08_A01a /
                                                     // W08_A01b / SHARED_CASTLE / W06_A01a）只是多出数值面条目。
        // [规格同步 · 2026-12-24 槽位重排] ActiveDiffRowCount 237 → 283（+46 新进差异行，见 SlotReslot 类目）
        private const int ActiveDiffRowCount = 571;   // 差异行（= 白名单并集；172 → 177 = R1b 5 行 A11 重建入集；
                                                      // [规格同步 · 2026-12-26 conjure_food 修复] 576 → 571（W22_A01a~A05a 退出差异集）
                                                      // 177 → 178 = W12_A09a 荆棘领域改开关型入集）
                                                      // [规格同步 · 2026-12-22 位移距离全翻倍] 178 → 188 = 上述 10 条位移行新进差异集
                                                      // [规格同步 · 2026-12-22 负分调值] 188 → 237 = 上述 49 条调值行（+49，其余 1074 行不变）
        /// <summary>
        /// a2 纯报废（legacy 退役批·R1a，spec §4.1 / 附录 A）显式登记的 57 行：55 条 `true_body_active`
        /// + `W11_P06a` / `W18_P06a` 两条 `ally_aura`，删 `passive_condition.radius` / `duration`（光环落引擎缺省
        /// 12 米持续展开），其中 55 条真身行 `display_desc` 同步重写。这 57 行与冻结对照（da5f5dc8…）定义层
        /// 必然不同 = **意图变更**（尘拍 A1=a2），其余 447 行仍必须逐字节等价；集合逐 id 锁钉，
        /// 禁改回裸计数（多一行少一行都红）。
        /// </summary>
        private static readonly string[] PassiveA2RetiredIds =
        {
            "W01_P08a", "W02_P09a", "W03_P08a", "W04_P08a", "W05_P08a", "W06_P08a",
            "W07_P08a", "W08_P08a", "W10_P07a", "W11_P06a", "W11_P07a", "W12_P08a",
            "W13_P08a", "W15_P08a", "W16_P08a", "W17_P08a", "W18_P06a", "W18_P08a",
            "W19_P07a", "W20_P08a", "W21_P08a", "B01_P09a", "B02_P09a", "B03_P09a",
            "B04_P08a", "B05_P07a", "B06_P08a", "B07_P08a", "B08_P09a", "B09_P08a",
            "B10_P07a", "B11_P08a", "B12_P08a", "B13_P08a", "B14_P07a", "B15_P08a",
            "B16_P08a", "B17_P08a", "S01_P07a", "S02_P08a", "S03_P07a", "S04_P07a",
            "S05_P07a", "S06_P07a", "S07_P07a", "S08_P08a", "B18_P09a", "B19_P09a",
            "B20_P08a", "B21_P08a", "B22_P08a", "B23_P08a", "B24_P09a", "B25_P09a",
            "B26_P08a", "B27_P08a", "B28_P07a",
        };

        /// <summary>
        /// C 平衡批 C1（2026-12-14，O-8 = N-a 措辞定稿）：W04_P06「反击强化」描述从「全存到下一击 / 下一击伤害 +18%」
        /// 订正为「化入每一次出手 / 每次命中伤害 +18%」——**意图变更**（让文案不再承诺尚未接线的被动 proc 机制，登记池 G-2）。
        /// <para>与 <see cref="PassiveA2RetiredIds"/> 严格分开：a2 是「纯报废」（机制删键），本集是「纯文案」
        ///（只动 display_desc，键与数值一字不改）。两集合并集才等于实跑漂移集，逐 id 锁钉。</para>
        /// </summary>
        private static readonly string[] IntendedDescDriftIds =
        {
            "W04_P06a"
        };

        /// <summary>
        /// [规格同步 · 2026-12-24 槽位重排] 被动 7~9 档 168 条重排进 1~3 档（尘拍板 v2.1：被动只许住 1~6 档）。
        /// 其中 55 条原已在 <see cref="PassiveA2RetiredIds"/> 漂移集里 ⇒ 新增漂移 113 条（逐 id 锁钉；
        /// 与 <see cref="PassiveA2RetiredIds"/> / <see cref="IntendedDescDriftIds"/> 不得交叠）。
        /// </summary>
        private static readonly string[] SlotReslotPassiveIds =
        {
                "B01_P07a", "B01_P08a", "B02_P07a", "B02_P08a", "B03_P07a", "B03_P08a", "B04_P07a", "B04_P09a",
                "B05_P08a", "B05_P09a", "B06_P07a", "B06_P09a", "B07_P07a", "B07_P09a", "B08_P07a", "B08_P08a",
                "B09_P07a", "B09_P09a", "B10_P08a", "B10_P09a", "B11_P07a", "B11_P09a", "B12_P07a", "B12_P09a",
                "B13_P07a", "B13_P09a", "B14_P08a", "B14_P09a", "B15_P07a", "B15_P09a", "B16_P07a", "B16_P09a",
                "B17_P07a", "B17_P09a", "B18_P07a", "B18_P08a", "B19_P07a", "B19_P08a", "B20_P07a", "B20_P09a",
                "B21_P07a", "B21_P09a", "B22_P07a", "B22_P09a", "B23_P07a", "B23_P09a", "B24_P07a", "B24_P08a",
                "B25_P07a", "B25_P08a", "B26_P07a", "B26_P09a", "B27_P07a", "B27_P09a", "B28_P08a", "B28_P09a",
                "S01_P08a", "S01_P09a", "S02_P07a", "S02_P09a", "S03_P08a", "S03_P09a", "S04_P08a", "S04_P09a",
                "S05_P08a", "S05_P09a", "S06_P08a", "S06_P09a", "S07_P08a", "S07_P09a", "S08_P07a", "S08_P09a",
                "W01_P07a", "W01_P09a", "W02_P07a", "W02_P08a", "W03_P07a", "W03_P09a", "W04_P07a", "W04_P09a",
                "W05_P07a", "W05_P09a", "W06_P07a", "W06_P09a", "W07_P07a", "W07_P09a", "W08_P07a", "W08_P09a",
                "W10_P08a", "W10_P09a", "W11_P08a", "W11_P09a", "W12_P07a", "W12_P09a", "W13_P07a", "W13_P09a",
                "W15_P07a", "W15_P09a", "W16_P07a", "W16_P09a", "W17_P07a", "W17_P09a", "W18_P07a", "W18_P09a",
                "W19_P08a", "W19_P09a", "W20_P07a", "W20_P09a", "W21_P07a", "W21_P09a", "W22_P07a", "W22_P08a",
                "W22_P09a"
        };


        /// <summary>
        /// [规格同步 · 2026-12-25 组合拳批] 被动 504 行 695 键全部放大（吃盈余）⇒ 相对冻结件全 504 行定义层漂移。
        /// 本集 = 504 − 既有三登记集 171 = 333 条（与前三集互斥，逐 id 锁钉）。
        /// </summary>
        private static readonly string[] ComboBatchPassiveIds =
        {
                "B01_P01a", "B01_P02a", "B01_P03a", "B01_P04a", "B01_P05a", "B01_P06a", "B02_P01a", "B02_P02a", "B02_P03a", "B02_P04a",
                "B02_P05a", "B02_P06a", "B03_P01a", "B03_P02a", "B03_P03a", "B03_P04a", "B03_P05a", "B03_P06a", "B04_P01a", "B04_P02a",
                "B04_P03a", "B04_P04a", "B04_P05a", "B04_P06a", "B05_P01a", "B05_P02a", "B05_P03a", "B05_P04a", "B05_P05a", "B05_P06a",
                "B06_P01a", "B06_P02a", "B06_P03a", "B06_P04a", "B06_P05a", "B06_P06a", "B07_P01a", "B07_P02a", "B07_P03a", "B07_P04a",
                "B07_P05a", "B07_P06a", "B08_P01a", "B08_P02a", "B08_P03a", "B08_P04a", "B08_P05a", "B08_P06a", "B09_P01a", "B09_P02a",
                "B09_P03a", "B09_P04a", "B09_P05a", "B09_P06a", "B10_P01a", "B10_P02a", "B10_P03a", "B10_P04a", "B10_P05a", "B10_P06a",
                "B11_P01a", "B11_P02a", "B11_P03a", "B11_P04a", "B11_P05a", "B11_P06a", "B12_P01a", "B12_P02a", "B12_P03a", "B12_P04a",
                "B12_P05a", "B12_P06a", "B13_P01a", "B13_P02a", "B13_P03a", "B13_P04a", "B13_P05a", "B13_P06a", "B14_P01a", "B14_P02a",
                "B14_P03a", "B14_P04a", "B14_P05a", "B14_P06a", "B15_P01a", "B15_P02a", "B15_P03a", "B15_P04a", "B15_P05a", "B15_P06a",
                "B16_P01a", "B16_P02a", "B16_P03a", "B16_P04a", "B16_P05a", "B16_P06a", "B17_P01a", "B17_P02a", "B17_P03a", "B17_P04a",
                "B17_P05a", "B17_P06a", "B18_P01a", "B18_P02a", "B18_P03a", "B18_P04a", "B18_P05a", "B18_P06a", "B19_P01a", "B19_P02a",
                "B19_P03a", "B19_P04a", "B19_P05a", "B19_P06a", "B20_P01a", "B20_P02a", "B20_P03a", "B20_P04a", "B20_P05a", "B20_P06a",
                "B21_P01a", "B21_P02a", "B21_P03a", "B21_P04a", "B21_P05a", "B21_P06a", "B22_P01a", "B22_P02a", "B22_P03a", "B22_P04a",
                "B22_P05a", "B22_P06a", "B23_P01a", "B23_P02a", "B23_P03a", "B23_P04a", "B23_P05a", "B23_P06a", "B24_P01a", "B24_P02a",
                "B24_P03a", "B24_P04a", "B24_P05a", "B24_P06a", "B25_P01a", "B25_P02a", "B25_P03a", "B25_P04a", "B25_P05a", "B25_P06a",
                "B26_P01a", "B26_P02a", "B26_P03a", "B26_P04a", "B26_P05a", "B26_P06a", "B27_P01a", "B27_P02a", "B27_P03a", "B27_P04a",
                "B27_P05a", "B27_P06a", "B28_P01a", "B28_P02a", "B28_P03a", "B28_P04a", "B28_P05a", "B28_P06a", "S01_P01a", "S01_P02a",
                "S01_P03a", "S01_P04a", "S01_P05a", "S01_P06a", "S02_P01a", "S02_P02a", "S02_P03a", "S02_P04a", "S02_P05a", "S02_P06a",
                "S03_P01a", "S03_P02a", "S03_P03a", "S03_P04a", "S03_P05a", "S03_P06a", "S04_P01a", "S04_P02a", "S04_P03a", "S04_P04a",
                "S04_P05a", "S04_P06a", "S05_P01a", "S05_P02a", "S05_P03a", "S05_P04a", "S05_P05a", "S05_P06a", "S06_P01a", "S06_P02a",
                "S06_P03a", "S06_P04a", "S06_P05a", "S06_P06a", "S07_P01a", "S07_P02a", "S07_P03a", "S07_P04a", "S07_P05a", "S07_P06a",
                "S08_P01a", "S08_P02a", "S08_P03a", "S08_P04a", "S08_P05a", "S08_P06a", "W01_P01a", "W01_P02a", "W01_P03a", "W01_P04a",
                "W01_P05a", "W01_P06a", "W02_P01a", "W02_P02a", "W02_P03a", "W02_P04a", "W02_P05a", "W02_P06a", "W03_P01a", "W03_P02a",
                "W03_P03a", "W03_P04a", "W03_P05a", "W03_P06a", "W04_P01a", "W04_P02a", "W04_P03a", "W04_P04a", "W04_P05a", "W05_P01a",
                "W05_P02a", "W05_P03a", "W05_P04a", "W05_P05a", "W05_P06a", "W06_P01a", "W06_P02a", "W06_P03a", "W06_P04a", "W06_P05a",
                "W06_P06a", "W07_P01a", "W07_P02a", "W07_P03a", "W07_P04a", "W07_P05a", "W07_P06a", "W08_P01a", "W08_P02a", "W08_P03a",
                "W08_P04a", "W08_P05a", "W08_P06a", "W10_P01a", "W10_P02a", "W10_P03a", "W10_P04a", "W10_P05a", "W10_P06a", "W11_P01a",
                "W11_P02a", "W11_P03a", "W11_P04a", "W11_P05a", "W12_P01a", "W12_P02a", "W12_P03a", "W12_P04a", "W12_P05a", "W12_P06a",
                "W13_P01a", "W13_P02a", "W13_P03a", "W13_P04a", "W13_P05a", "W13_P06a", "W15_P01a", "W15_P02a", "W15_P03a", "W15_P04a",
                "W15_P05a", "W15_P06a", "W16_P01a", "W16_P02a", "W16_P03a", "W16_P04a", "W16_P05a", "W16_P06a", "W17_P01a", "W17_P02a",
                "W17_P03a", "W17_P04a", "W17_P05a", "W17_P06a", "W18_P01a", "W18_P02a", "W18_P03a", "W18_P04a", "W18_P05a", "W19_P01a",
                "W19_P02a", "W19_P03a", "W19_P04a", "W19_P05a", "W19_P06a", "W20_P01a", "W20_P02a", "W20_P03a", "W20_P04a", "W20_P05a",
                "W20_P06a", "W21_P01a", "W21_P02a", "W21_P03a", "W21_P04a", "W21_P05a", "W21_P06a", "W22_P01a", "W22_P02a", "W22_P03a",
                "W22_P04a", "W22_P05a", "W22_P06a"
        };
        /// <summary>
        /// [2026-12-25 条件型被动扩充批] 新增 480 条 v4-only 条件被动（《被动条件型扩充》candidates.tsv；冻结件 v3 无这些行）。
        /// 与旧 504 条登记集互斥：新 id 不在冻结件 ⇒ 必须逐 id 落在本表（Assert 逐条核）；旧 504 条的漂移/一致判据原样保留。
        /// </summary>
        private static readonly string[] NewConditionalPassiveIds =
        {
            "B01_P10a", "B01_P11a", "B01_P12a", "B01_P13a", "B01_P14a", "B01_P15a", "B01_P16a", "B02_P10a", "B02_P11a", "B02_P12a",
            "B02_P13a", "B02_P14a", "B02_P15a", "B02_P16a", "B02_P17a", "B03_P10a", "B03_P11a", "B03_P12a", "B03_P13a", "B03_P14a",
            "B03_P15a", "B03_P16a", "B03_P17a", "B04_P10a", "B04_P11a", "B04_P12a", "B04_P13a", "B04_P14a", "B04_P15a", "B04_P16a",
            "B04_P17a", "B04_P18a", "B05_P10a", "B05_P11a", "B05_P12a", "B05_P13a", "B05_P14a", "B05_P15a", "B05_P16a", "B05_P17a",
            "B05_P18a", "B06_P10a", "B06_P11a", "B06_P12a", "B06_P13a", "B06_P14a", "B06_P15a", "B06_P16a", "B06_P17a", "B06_P18a",
            "B07_P10a", "B07_P11a", "B07_P12a", "B07_P13a", "B07_P14a", "B07_P15a", "B07_P16a", "B07_P17a", "B07_P18a", "B08_P10a",
            "B08_P11a", "B08_P12a", "B08_P13a", "B08_P14a", "B08_P15a", "B08_P16a", "B08_P17a", "B08_P18a", "B09_P10a", "B09_P11a",
            "B09_P12a", "B09_P13a", "B09_P14a", "B09_P15a", "B09_P16a", "B09_P17a", "B09_P18a", "B10_P10a", "B10_P11a", "B10_P12a",
            "B10_P13a", "B10_P14a", "B10_P15a", "B10_P16a", "B10_P17a", "B10_P18a", "B11_P10a", "B11_P11a", "B11_P12a", "B11_P13a",
            "B11_P14a", "B11_P15a", "B11_P16a", "B11_P17a", "B11_P18a", "B12_P10a", "B12_P11a", "B12_P12a", "B12_P13a", "B12_P14a",
            "B12_P15a", "B12_P16a", "B12_P17a", "B13_P10a", "B13_P11a", "B13_P12a", "B13_P13a", "B13_P14a", "B13_P15a", "B13_P16a",
            "B13_P17a", "B13_P18a", "B14_P10a", "B14_P11a", "B14_P12a", "B14_P13a", "B14_P14a", "B14_P15a", "B14_P16a", "B14_P17a",
            "B14_P18a", "B15_P10a", "B15_P11a", "B15_P12a", "B15_P13a", "B15_P14a", "B15_P15a", "B15_P16a", "B15_P17a", "B16_P10a",
            "B16_P11a", "B16_P12a", "B16_P13a", "B16_P14a", "B16_P15a", "B16_P16a", "B16_P17a", "B17_P10a", "B17_P11a", "B17_P12a",
            "B17_P13a", "B17_P14a", "B17_P15a", "B17_P16a", "B17_P17a", "B18_P10a", "B18_P11a", "B18_P12a", "B18_P13a", "B18_P14a",
            "B18_P15a", "B18_P16a", "B19_P10a", "B19_P11a", "B19_P12a", "B19_P13a", "B19_P14a", "B19_P15a", "B19_P16a", "B19_P17a",
            "B20_P10a", "B20_P11a", "B20_P12a", "B20_P13a", "B20_P14a", "B20_P15a", "B20_P16a", "B20_P17a", "B21_P10a", "B21_P11a",
            "B21_P12a", "B21_P13a", "B21_P14a", "B21_P15a", "B21_P16a", "B21_P17a", "B22_P10a", "B22_P11a", "B22_P12a", "B22_P13a",
            "B22_P14a", "B22_P15a", "B22_P16a", "B22_P17a", "B22_P18a", "B23_P10a", "B23_P11a", "B23_P12a", "B23_P13a", "B23_P14a",
            "B23_P15a", "B23_P16a", "B23_P17a", "B23_P18a", "B24_P10a", "B24_P11a", "B24_P12a", "B24_P13a", "B24_P14a", "B24_P15a",
            "B24_P16a", "B24_P17a", "B24_P18a", "B25_P10a", "B25_P11a", "B25_P12a", "B25_P13a", "B25_P14a", "B25_P15a", "B25_P16a",
            "B25_P17a", "B26_P10a", "B26_P11a", "B26_P12a", "B26_P13a", "B26_P14a", "B26_P15a", "B26_P16a", "B26_P17a", "B26_P18a",
            "B27_P10a", "B27_P11a", "B27_P12a", "B27_P13a", "B27_P14a", "B27_P15a", "B27_P16a", "B27_P17a", "B27_P18a", "B28_P10a",
            "B28_P11a", "B28_P12a", "B28_P13a", "B28_P14a", "B28_P15a", "B28_P16a", "B28_P17a", "B28_P18a", "S01_P10a", "S01_P11a",
            "S01_P12a", "S01_P13a", "S01_P14a", "S01_P15a", "S01_P16a", "S01_P17a", "S01_P18a", "S02_P10a", "S02_P11a", "S02_P12a",
            "S02_P13a", "S02_P14a", "S02_P15a", "S02_P16a", "S02_P17a", "S02_P18a", "S03_P10a", "S03_P11a", "S03_P12a", "S03_P13a",
            "S03_P14a", "S03_P15a", "S03_P16a", "S03_P17a", "S03_P18a", "S04_P10a", "S04_P11a", "S04_P12a", "S04_P13a", "S04_P14a",
            "S04_P15a", "S04_P16a", "S04_P17a", "S04_P18a", "S05_P10a", "S05_P11a", "S05_P12a", "S05_P13a", "S05_P14a", "S05_P15a",
            "S05_P16a", "S05_P17a", "S05_P18a", "S06_P10a", "S06_P11a", "S06_P12a", "S06_P13a", "S06_P14a", "S06_P15a", "S06_P16a",
            "S06_P17a", "S06_P18a", "S07_P10a", "S07_P11a", "S07_P12a", "S07_P13a", "S07_P14a", "S07_P15a", "S07_P16a", "S07_P17a",
            "S07_P18a", "S08_P10a", "S08_P11a", "S08_P12a", "S08_P13a", "S08_P14a", "S08_P15a", "S08_P16a", "S08_P17a", "S08_P18a",
            "W01_P10a", "W01_P11a", "W01_P12a", "W01_P13a", "W01_P14a", "W01_P15a", "W01_P16a", "W01_P17a", "W02_P10a", "W02_P11a",
            "W02_P12a", "W02_P13a", "W02_P14a", "W02_P15a", "W02_P16a", "W02_P17a", "W03_P10a", "W03_P11a", "W03_P12a", "W03_P13a",
            "W03_P14a", "W03_P15a", "W03_P16a", "W03_P17a", "W03_P18a", "W04_P10a", "W04_P11a", "W04_P12a", "W04_P13a", "W04_P14a",
            "W04_P15a", "W04_P16a", "W04_P17a", "W04_P18a", "W05_P10a", "W05_P11a", "W05_P12a", "W05_P13a", "W05_P14a", "W05_P15a",
            "W05_P16a", "W05_P17a", "W05_P18a", "W06_P10a", "W06_P11a", "W06_P12a", "W06_P13a", "W06_P14a", "W06_P15a", "W06_P16a",
            "W06_P17a", "W07_P10a", "W07_P11a", "W07_P12a", "W07_P13a", "W07_P14a", "W07_P15a", "W07_P16a", "W07_P17a", "W07_P18a",
            "W08_P10a", "W08_P11a", "W08_P12a", "W08_P13a", "W08_P14a", "W08_P15a", "W08_P16a", "W08_P17a", "W08_P18a", "W10_P10a",
            "W10_P11a", "W10_P12a", "W10_P13a", "W10_P14a", "W10_P15a", "W10_P16a", "W10_P17a", "W10_P18a", "W11_P10a", "W11_P11a",
            "W11_P12a", "W11_P13a", "W11_P14a", "W11_P15a", "W11_P16a", "W11_P17a", "W12_P10a", "W12_P11a", "W12_P12a", "W12_P13a",
            "W12_P14a", "W12_P15a", "W12_P16a", "W12_P17a", "W13_P10a", "W13_P11a", "W13_P12a", "W13_P13a", "W13_P14a", "W13_P15a",
            "W13_P16a", "W13_P17a", "W13_P18a", "W15_P10a", "W15_P11a", "W15_P12a", "W15_P13a", "W15_P14a", "W15_P15a", "W15_P16a",
            "W15_P17a", "W15_P18a", "W16_P10a", "W16_P11a", "W16_P12a", "W16_P13a", "W16_P14a", "W16_P15a", "W16_P16a", "W16_P17a",
            "W16_P18a", "W17_P10a", "W17_P11a", "W17_P12a", "W17_P13a", "W17_P14a", "W17_P15a", "W17_P16a", "W17_P17a", "W17_P18a",
            "W18_P10a", "W18_P11a", "W18_P12a", "W18_P13a", "W18_P14a", "W18_P15a", "W18_P16a", "W19_P10a", "W19_P11a", "W19_P12a",
            "W19_P13a", "W19_P14a", "W19_P15a", "W19_P16a", "W19_P17a", "W19_P18a", "W20_P10a", "W20_P11a", "W20_P12a", "W20_P13a",
            "W20_P14a", "W20_P15a", "W20_P16a", "W20_P17a", "W21_P10a", "W21_P11a", "W21_P12a", "W21_P13a", "W21_P14a", "W21_P15a",
            "W21_P16a", "W21_P17a", "W21_P18a", "W22_P10a", "W22_P11a", "W22_P12a", "W22_P13a", "W22_P14a", "W22_P15a", "W22_P16a",
        };


        // C1 后：504 − 57（a2 报废）− 1（W04_P06a 文案意图变更）= 446
        // [规格同步 · 2026-12-24 槽位重排] 446 → **333**（新漂移 113 条：SlotReslotPassiveIds）
        // [规格同步 · 2026-12-25 组合拳批] 504 条被动全部被改值（504 行 / 695 键，全为放大）⇒ 相对冻结件漂移集 = 全 504 行，
        // 定义层逐字节一致 333 → **0**（新增登记集 ComboBatchPassiveIds = 504 − 原三集 171 = 333 条）。
        private const int PassiveSameCount = 0;     // 定义层逐字节一致（旧 504 全进登记集 ⇒ 0；新增 480 条不进本口径）

        // ---------------------------------------------------------------- 测试 1：差异集 == 登记类目集

        [Fact]
        public void Golden_1082Rows_PlanLevelDiff_EqualsRegisteredWhitelist()
        {
            List<PlanDiffRow> rows = BuildActiveDiffRows(out int activeSame, out List<string> compileFailures);

            // 0 编译失败锁（v3 对照组与 v4 适配器产物都必须过）
            Assert.True(compileFailures.Count == 0,
                "两侧编译失败（0 失败锁）：" + string.Join(" | ", compileFailures));
            Assert.Equal(ActiveRowCount, ActiveCount());
            Assert.Equal(ActiveSameCount, activeSame);
            Assert.Equal(ActiveDiffRowCount, rows.Count);

            var observed = rows.ToDictionary(r => r.SkillId, StringComparer.Ordinal);

            // ① 每类目：枚举 id 集 == 实跑命中该谓词的行集（多一条少一条都红）
            var problems = new List<string>();
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (GoldenCategory cat in Categories)
            {
                var listed = new HashSet<string>(cat.SkillIds, StringComparer.Ordinal);
                Assert.True(listed.Count == cat.SkillIds.Length, cat.Name + "：id 列表自身有重复");

                var hit = new HashSet<string>(
                    rows.Where(r => r.Entries.Any(e => Matches(cat.Kind, e.Path, e.V3, e.V4, r)))
                        .Select(r => r.SkillId),
                    StringComparer.Ordinal);
                covered.UnionWith(hit);

                var extra = hit.Where(x => !listed.Contains(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                var missing = cat.SkillIds.Where(x => !hit.Contains(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                var phantom = cat.SkillIds.Where(x => !observed.ContainsKey(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (extra.Count == 0 && missing.Count == 0 && phantom.Count == 0) continue;
                problems.Add(cat.Name
                             + "｜实测多出 " + extra.Count + " 条[" + string.Join(",", extra) + "]"
                             + "｜枚举多余 " + missing.Count + " 条[" + string.Join(",", missing) + "]"
                             + "｜枚举了非差异行 " + phantom.Count + " 条[" + string.Join(",", phantom) + "]");
            }
            Assert.True(problems.Count == 0,
                "白名单类目与实跑不一致（" + problems.Count + " 类）：" + Environment.NewLine + string.Join(Environment.NewLine, problems));

            // ② 类目并集 == 差异行集（未登记的差异行一条都不许漏）
            var uncoveredRows = observed.Keys.Where(x => !covered.Contains(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.True(uncoveredRows.Count == 0,
                "差异行未被任何登记类目覆盖（" + uncoveredRows.Count + " 条）：" + string.Join(",", uncoveredRows));

            // ③ 每条差异项都必须是「该行已登记类目」的谓词命中（禁未登记字段漂移）
            var strays = new List<string>();
            foreach (PlanDiffRow row in rows)
            {
                foreach (PlanDiffEntry e in row.Entries)
                {
                    bool matched = false;
                    foreach (GoldenCategory cat in Categories)
                    {
                        if (Array.IndexOf(cat.SkillIds, row.SkillId) < 0) continue;
                        if (!Matches(cat.Kind, e.Path, e.V3, e.V4, row)) continue;
                        matched = true;
                        break;
                    }
                    if (matched) continue;
                    strays.Add(row.SkillId + " " + e.Path + " :: v3=" + (e.V3 ?? "<absent>") + " | v4=" + (e.V4 ?? "<absent>"));
                }
            }
            Assert.True(strays.Count == 0,
                "未登记的字段漂移（" + strays.Count + " 项）：" + Environment.NewLine
                + string.Join(Environment.NewLine, strays.Take(40)));
        }

        // ---------------------------------------------------------------- 测试 2：逐路径行数锁

        [Fact]
        public void Golden_PathRowCounts_MatchRegisteredNumbers()
        {
            List<PlanDiffRow> rows = BuildActiveDiffRows(out int activeSame, out List<string> compileFailures);
            Assert.True(compileFailures.Count == 0, "两侧编译失败：" + string.Join(" | ", compileFailures));
            Assert.Equal(ActiveSameCount, activeSame);
            Assert.Equal(ActiveDiffRowCount, rows.Count);

            var hits = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (PlanDiffRow row in rows)
            {
                foreach (string path in row.Entries.Select(e => Normalize(e.Path)).Distinct(StringComparer.Ordinal))
                {
                    hits.TryGetValue(path, out int n);
                    hits[path] = n + 1;
                }
            }

            var mismatched = new List<string>();
            foreach (KeyValuePair<string, int> wanted in PathRowLocks)
            {
                hits.TryGetValue(wanted.Key, out int actual);
                if (actual == wanted.Value) continue;
                mismatched.Add(wanted.Key + "：登记 " + wanted.Value + " 行，实跑 " + actual + " 行");
            }
            Assert.True(mismatched.Count == 0,
                "逐路径行数漂移：" + Environment.NewLine + string.Join(Environment.NewLine, mismatched));
        }

        // ---------------------------------------------------------------- 测试 3：被动定义层等价

        [Fact]
        public void Golden_Passive504_AreDefLevelIdentical()
        {
            List<SkillDefV3> v3Defs = LoadV3Library();
            List<SkillDefV3> v4Defs = LoadAdaptedV4Library();
            Assert.Equal(LibraryRowCount, v3Defs.Count);        // 冻结件恒 1082
            Assert.Equal(V4RowCount, v4Defs.Count);             // 随包 v4 1562
            Assert.Equal(LibraryRowCount,
                v3Defs.Select(d => d.SkillId).Distinct(StringComparer.Ordinal).Count());

            var v3ById = v3Defs.ToDictionary(d => d.SkillId, StringComparer.Ordinal);
            int passives = 0;
            var drifted = new List<string>();
            var newPassiveIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDefV3 adapted in v4Defs)
            {
                if (!v3ById.ContainsKey(adapted.SkillId))
                {
                    // [规格同步 · 2026-12-25 条件型被动扩充批] 新 480 条 v4-only 条件被动不在冻结件：
                    // 必须恰为 Passive 且落在 NewConditionalPassiveIds 登记集（逐 id；多一条/少一条/错类都红）。
                    Assert.Equal(SkillDefKind.Passive, adapted.Kind);
                    Assert.True(NewConditionalPassiveIds.Contains(adapted.SkillId),
                        "v4 出现冻结件外且未登记的新 id：" + adapted.SkillId);
                    Assert.True(newPassiveIds.Add(adapted.SkillId), "新 id 重复：" + adapted.SkillId);
                    continue;
                }
                if (adapted.Kind != SkillDefKind.Passive) continue;
                passives++;
                SkillDefV3 origin = v3ById[adapted.SkillId];
                // def_version 由迁移器抬版本（版本面对齐归片 4 第四笔），比对时两侧归一
                int keepOrigin = origin.DefVersion;
                int keepAdapted = adapted.DefVersion;
                origin.DefVersion = 0;
                adapted.DefVersion = 0;
                string text3 = SkillDefV3Json.Serialize(origin);
                string text4 = SkillDefV3Json.Serialize(adapted);
                origin.DefVersion = keepOrigin;
                adapted.DefVersion = keepAdapted;
                if (!string.Equals(text3, text4, StringComparison.Ordinal)) drifted.Add(adapted.SkillId);
            }
            Assert.Equal(PassiveRowCount, passives);             // 有冻结件的旧 504 条
            Assert.Equal(NewConditionalPassiveCount, newPassiveIds.Count);   // 新增 480 条（逐 id 覆盖）
            Assert.Equal(V4PassiveRowCount, passives + newPassiveIds.Count);
            // a2 纯报废（R1a）：只有登记过的 57 行允许漂移，且漂移集必须逐 id 等于登记集（禁裸计数放行）。
            Assert.Equal(PassiveSameCount, passives - drifted.Count);
            var driftedSet = new HashSet<string>(drifted, StringComparer.Ordinal);
            var registered = new HashSet<string>(PassiveA2RetiredIds, StringComparer.Ordinal);
            foreach (string id in IntendedDescDriftIds) Assert.True(registered.Add(id), "登记集重复 id：" + id);
            // 两集合不得交叠（a2 报废 与 纯文案 是不同语义的意图变更）
            foreach (string id in IntendedDescDriftIds)
            {
                Assert.DoesNotContain(id, (IEnumerable<string>)PassiveA2RetiredIds);
            }
            // [规格同步 · 2026-12-24 槽位重排] 第三登记集（被动 7~9 档 → 1~3 档，逐 id 锁钉、不得与前两集交叠）
            foreach (string id in SlotReslotPassiveIds)
            {
                Assert.True(registered.Add(id), "SlotReslotPassiveIds 重复 id：" + id);
                Assert.DoesNotContain(id, (IEnumerable<string>)PassiveA2RetiredIds);
                Assert.DoesNotContain(id, (IEnumerable<string>)IntendedDescDriftIds);
            }
            // [规格同步 · 2026-12-25 组合拳批] 第四登记集（被动全 504 放大值，与前三集互斥）
            foreach (string id in ComboBatchPassiveIds)
            {
                Assert.True(registered.Add(id), "ComboBatchPassiveIds 重复 id：" + id);
                Assert.DoesNotContain(id, (IEnumerable<string>)PassiveA2RetiredIds);
                Assert.DoesNotContain(id, (IEnumerable<string>)IntendedDescDriftIds);
                Assert.DoesNotContain(id, (IEnumerable<string>)SlotReslotPassiveIds);
            }
            var unregistered = driftedSet.Where(x => !registered.Contains(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var missing = registered.Where(x => !driftedSet.Contains(x)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.True(unregistered.Count == 0 && missing.Count == 0,
                "被动漂移集与 a2 登记不一致：未登记[" + string.Join(",", unregistered) + "] 登记未漂移[" + string.Join(",", missing) + "]");
        }

        // ================================================================ 差异计算

        private static List<PlanDiffRow> BuildActiveDiffRows(out int activeSame, out List<string> compileFailures)
        {
            List<SkillDefV3> v3Defs = LoadV3Library();
            List<SkillDefV3> v4Defs = LoadAdaptedV4Library();
            Assert.Equal(V4RowCount, v4Defs.Count);
            var v3ById = v3Defs.ToDictionary(d => d.SkillId, StringComparer.Ordinal);

            var rows = new List<PlanDiffRow>();
            compileFailures = new List<string>();
            activeSame = 0;
            foreach (SkillDefV3 adapted in v4Defs)
            {
                if (adapted.Kind != SkillDefKind.Active) continue;   // 新增 480 条全是 Passive，不进主动差异集
                Assert.True(v3ById.ContainsKey(adapted.SkillId), "v3 库缺行：" + adapted.SkillId);

                SkillPrimitivePlan plan3, plan4;
                string error3, error4;
                bool ok3 = SkillDefV3Downcast.TryCompile(v3ById[adapted.SkillId], out plan3, out error3);
                bool ok4 = SkillDefV3Downcast.TryCompile(adapted, out plan4, out error4);
                if (!ok3 || !ok4)
                {
                    compileFailures.Add(adapted.SkillId
                                        + "：v3=" + (ok3 ? "ok" : error3)
                                        + " / v4=" + (ok4 ? "ok" : error4));
                    continue;
                }

                List<PlanDiffEntry> entries = Diff(plan3, plan4);
                if (entries.Count == 0) { activeSame++; continue; }
                rows.Add(new PlanDiffRow { SkillId = adapted.SkillId, Entries = entries });
            }
            return rows;
        }

        private static int ActiveCount()
        {
            return LoadAdaptedV4Library().Count(d => d.Kind == SkillDefKind.Active);
        }

        private static List<PlanDiffEntry> Diff(SkillPrimitivePlan plan3, SkillPrimitivePlan plan4)
        {
            SortedDictionary<string, string> map3 = Flatten(plan3);
            SortedDictionary<string, string> map4 = Flatten(plan4);
            var keys = new SortedSet<string>(map3.Keys, StringComparer.Ordinal);
            keys.UnionWith(map4.Keys);

            var entries = new List<PlanDiffEntry>();
            foreach (string key in keys)
            {
                string value3, value4;
                bool has3 = map3.TryGetValue(key, out value3);
                bool has4 = map4.TryGetValue(key, out value4);
                if (has3 && has4 && string.Equals(value3, value4, StringComparison.Ordinal)) continue;
                entries.Add(new PlanDiffEntry { Path = key, V3 = has3 ? value3 : null, V4 = has4 ? value4 : null });
            }
            return entries;
        }

        /// <summary>
        /// 计划 → 「路径 = 值」扁平表。字段树（public 实例字段）+ <see cref="SkillParamMap"/>（原文/逐键/键数）
        /// + <see cref="IDictionary"/>（载荷 params 字典，按 key 排序）+ 任意可枚举（索引定位）。
        /// 值一律 invariant 文本；引用环按当前路径链检测（同一对象在不同路径重复出现属正常，各自展开）。
        /// </summary>
        private static SortedDictionary<string, string> Flatten(object root)
        {
            var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
            Walk("plan", root, map, new List<object>(), 0);
            return map;
        }

        private static void Walk(string path, object value, IDictionary<string, string> map, List<object> chain, int depth)
        {
            if (value == null) { map[path] = "<null>"; return; }
            Type type = value.GetType();
            if (value is string text) { map[path] = "\"" + text + "\""; return; }
            if (type.IsEnum) { map[path] = type.Name + "." + value; return; }
            if (type.IsPrimitive || value is decimal)
            {
                map[path] = Convert.ToString(value, CultureInfo.InvariantCulture);
                return;
            }

            if (value is SkillParamMap paramMap)
            {
                map[path + ".Raw"] = "\"" + paramMap.Raw + "\"";
                var keys = new List<string>(paramMap.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys) map[path + "{" + key + "}"] = "\"" + paramMap.GetRaw(key) + "\"";
                map[path + ".Count"] = paramMap.Count.ToString(CultureInfo.InvariantCulture);
                return;
            }

            if (depth > 10) { map[path] = "<depth-limit:" + type.Name + ">"; return; }

            bool isReference = !type.IsValueType;
            if (isReference)
            {
                for (int i = 0; i < chain.Count; i++)
                {
                    if (ReferenceEquals(chain[i], value)) { map[path] = "<cycle>"; return; }
                }
                chain.Add(value);
            }

            if (value is IDictionary dictionary)
            {
                var keys = new List<string>();
                foreach (object key in dictionary.Keys) keys.Add(Convert.ToString(key, CultureInfo.InvariantCulture));
                keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys)
                    map[path + "{" + key + "}"] = "\"" + Convert.ToString(dictionary[key], CultureInfo.InvariantCulture) + "\"";
                map[path + ".Count"] = keys.Count.ToString(CultureInfo.InvariantCulture);
            }
            else if (value is IEnumerable sequence)
            {
                int index = 0;
                foreach (object item in sequence)
                {
                    Walk(path + "[" + index + "]", item, map, chain, depth + 1);
                    index++;
                }
                map[path + ".Count"] = index.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    Walk(path + "." + field.Name, field.GetValue(value), map, chain, depth + 1);
            }

            if (isReference) chain.RemoveAt(chain.Count - 1);
        }

        /// <summary>路径索引归一：<c>Payloads[1].Timing</c> ⇒ <c>Payloads[].Timing</c>（逐路径行数锁按块型计）。</summary>
        private static string Normalize(string path)
        {
            var sb = new StringBuilder(path.Length);
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] != '[') { sb.Append(path[i]); continue; }
                int close = path.IndexOf(']', i);
                if (close < 0) { sb.Append(path[i]); continue; }
                sb.Append("[]");
                i = close;
            }
            return sb.ToString();
        }

        // ================================================================ 数据装载

        /// <summary>
        /// golden 对照组 = **冻结件**（模块组装化批 B5a）。
        /// <para>
        /// 源库 <c>dev/migration/skill_baseline_v3.json</c> 在本批被改了 9 行（万剑归宗 2 行组装成引导×投射物 + 生命链接 2 行
        /// / traversal 5 行删 handler），而 oracle 的 v3 侧必须是**改写前**的历史原库（否则「旧库里这 9 行怎么编译」没了
        /// 对照物，差异集白名单也会整片漂移）。冻结件就是那份字节副本：md5 <c>da5f5dc88985ea7c4e9075583bc07152</c>，
        /// 与 471adcc9 期的源库逐字节相同。
        /// </para>
        /// <para>
        /// 纪律：只改**指向**，不改冻结件字节；冻结件也不参与任何生成/门禁，只服务本 oracle 与类目计数
        /// （<c>InverseTargetScaleRemoved</c> 类目的谓词依赖冻结件里那两行的 <c>inverse_target_scale</c> 键，
        /// 该键的机制+数据删除归退役批）。等价语义的口径放松见规格 §7.1 与决策记录「全删机制+数据」段。
        /// </para>
        /// </summary>
        private static List<SkillDefV3> LoadV3Library()
        {
            string path = FirstExisting("dev/migration/golden/skill_baseline_v3_frozen.json");
            List<SkillDefV3> defs;
            string error;
            // 对照组直读 codec（不进 SkillBaselineFile 的版本门：v3 归档在任何版本面下都必须可读）
            Assert.True(SkillForgeLibraryCodec.TryParse(NormalizeRetiredHandlers(ReadText(path)), out defs, out error),
                path + "：" + error);
            return defs;
        }

        /// <summary>
        /// 模块组装化批 B5b：冻结件（<c>改库前</c>的历史字节，**不许改字节**）里有 9 行挂着已硬退役的
        /// <c>special_handler</c>（orbit_weapon_volley 2 / ally_damage_share 2 / special_traversal 5），
        /// 而枚举成员已摘除 ⇒ 直读 codec 会「枚举取值非法」整库拒收。
        /// <para>这里在**载入前**做退役 wire → 空串（= none）的文本归一，**只作用于本 oracle 的对照组**；
        /// 生产侧（用户自定义库载入链）走 <see cref="SkillLegacyRejectRules"/> 的**逐条拒收**，codec 本体不加门。</para>
        /// <para>退役批 R4b：归一化表改为本类字面量 <see cref="s_frozenRetiredHandlers"/>（冻结件契约），
        /// 不再引用生产 CSV 墓碑表——那张表已摘空（4 → 0）。</para>
        /// <para>登记后果：这 9 行的 handler 差异在计划级**不可再表达**（枚举没这个值了）⇒
        /// 它们退出差异集（其中 W01/W19 仍因载体槽改造留在 <c>ChannelProjectileCarrier</c>），
        /// <c>HandlerRetirement</c> 类目随之整条下线。handler 退役的证据改由三处承担：
        /// <c>M2ActiveCsvTests.ActiveCsv_NoRetiredBattleHandlerValues_NoTombstoneWarnings</c>（22 行已真改，零警告）、
        /// <c>SkillV2SchemaTests.SpecialHandler_HasSixHooks_AndNoneIsEmptyWire</c>（Names 6 / enum 7 / 墓碑清单）、
        /// <c>ModularB5aHandlerRetirementTests.B_LibraryHandlerCensus_CombatRetiredRetainedIntact</c>（库内零回挂）与
        /// <c>SkillLegacyRejectRules</c>（用户库带退役值逐条拒收）。</para>
        /// </summary>
        private static string NormalizeRetiredHandlers(string json)
        {
            for (int i = 0; i < s_frozenRetiredHandlers.Length; i++)
            {
                string key = "\"special_handler\":\"" + s_frozenRetiredHandlers[i] + "\"";
                json = json.Replace(key, "\"special_handler\":\"\"");
            }
            return json;
        }

        /// <summary>
        /// **冻结件契约**的退役 handler 清单（固定字面量，**不随生产词表变动**）。
        /// <para>退役批 R4b 把生产侧的 CSV 墓碑表 <see cref="SkillV2Enums.RetiredSpecialHandlerNames"/> 摘空了（4 → 0），
        /// 但冻结件是「改库前的历史字节」且字节禁改（见上方 <see cref="LoadV3Library"/>）——它里面那 9 行
        /// `special_handler` 退役值永远还在。所以归一化表必须留在这里，而且**必须写成字面量**：
        /// 跟着生产表走就会在生产表清空时退化成空循环，冻结件立刻整库拒收（golden 全红）。</para>
        /// </summary>
        private static readonly string[] s_frozenRetiredHandlers =
        {
            "ally_damage_share", "special_traversal", "death_ward_seal", "orbit_weapon_volley"
        };

        private static List<SkillDefV3> LoadAdaptedV4Library()
        {
            string path = FirstExisting("data/skill_baseline_v4.json", "dev/migration/skill_baseline_v4.json");
            List<SkillDefV3> defs;
            string error;
            Assert.True(ForgeToV3Adapter.TryAdaptLibrary(ReadText(path), out defs, out error), path + "：" + error);
            return defs;
        }

        private static string FirstExisting(params string[] relativePaths)
        {
            string root = RepoRoot();
            foreach (string relative in relativePaths)
            {
                string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return path;
            }
            throw new InvalidOperationException("找不到库文件（候选：" + string.Join(" / ", relativePaths) + "）");
        }

        private static string ReadText(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ================================================================ 白名单类目

        private sealed class PlanDiffRow
        {
            public string SkillId;
            public List<PlanDiffEntry> Entries;
        }

        /// <summary>一条计划级差异项；<c>V3/V4 = null</c> 表示该侧不存在这个路径（缺键 / 缺块）。</summary>
        private sealed class PlanDiffEntry
        {
            public string Path;
            public string V3;
            public string V4;
        }

        private enum GoldenKind
        {
            ToggleNotRebuilt,
            AlliesRadiusRetarget,
            InstantToZone,
            PayloadTimingExplicit,
            ToggleOriginKey,
            DrainPctConversion,
            DotIntervalKey,
            EmpowerWindowNormalize,
            /// <summary>区域跟随恢复批（zone-follow，2026-12-20）：原名 FollowCasterRemoved（11 行）——
            /// 10 条恢复行现在两侧 follow_caster 同为 1 ⇒ 不再产生差异；仅剩 W06_A06a
            ///（v3 冻结件显式 "0" vs v4 缺键：「关 = 删键」口径），改名为 DefaultOmitted 只登记它。</summary>
            FollowCasterDefaultOmitted,
            RadiusToTargetParams,
            /// <summary>区域半径对齐 + 跟随施法者（2026-12-21，尘拍板）：两条 damage_redirect 开关域
            /// （W12_A09a / W16_A08a）半径对齐到载荷 radius=8 且跟随施法者。</summary>
            ZoneRadiusFollowAlign,
            TriggerOnEnterDefault,
            DistanceModeExplicit,
            /// <summary>位移距离翻倍批（2026-12-22 尘拍板）：官方内置库 17 条 <c>dash_move</c> 的
            /// <c>delivery_params.distance</c> 全部 ×2（6→12 / 7→14 / 8→16 / 10→20 / 12→24 / 15→30 / 25→50）。
            /// 计划面上每条恰好三处：类型化字段 <c>plan.Delivery.Distance</c>、强类型别名
            /// <c>plan.Delivery.DashDistance</c>、投送原文 <c>plan.Delivery.RawParams</c> 里的 distance 段。</summary>
            DashDistanceDoubled,
            ProjectilePatternDefault,
            InverseTargetScaleRemoved,
            BlockStunToPayload,
            WeaponScaleDefault,
            PoisonBladeDotFold,
            PayloadRefreshKeyRemoved,
            KnockbackCorrection,
            PayloadBlockAdded,
            DrainPerSecRootKey,
            // 片 B6-a（乙案）：受击回触发层 —— 载体槽解放 + counter_attack 折算成 damage
            ReactiveCarrierToModifier,
            // 模块组装化批 B5a：战斗 handler 硬退役（源库 9 行删 special_handler）+ 万剑归宗组装成引导×投射物
            HandlerRetirement,
            ChannelProjectileCarrier,
            // legacy 退役批·R1b：主动重建值（A11 三处甲案 + §4.5 mark + §4.2 payload radius 搬家）
            LegacyRetireRebuild,
            /// <summary>[规格同步 · 2026-12-22 负分调值] 55 条负分内置技逐条调值：
            /// 甲组 36（B01~B28_A01a / S01~S08_A01a）empower.attack_payload scale 1.83→1.67 + 删 stagger "2"；
            /// 乙组 14 只动 empower.attack_payload scale（逐值表见 IsEmpowerScaleRetune）；
            /// 丙组 5：SHARED_CASTLE 受伤降低 20→8 / W06_A01a 载荷 scale 4.8→3.75 /
            /// W01_A08b·W19_A08b 移速 value2 20→18 / W05_A02b 处决线 hp_threshold 0.15→0.10。</summary>
            IntegralRetune,
            /// <summary>[规格同步 · 2026-12-24 槽位重排] 282 条 slot 重排（尘拍板 v2.1）：
            /// 高环 7~12 的非伤害主动 114 条 → 4~6 档（其中剑心诀 2 条另改 30→27 秒并多出数值面差异）；
            /// 被动 7~9 档 168 条 → 1~3 档（走定义层漂移，见 SlotReslotPassiveIds，不进本计划级类目）。
            /// 本类目只认 `plan.Slot` 一条路径（v3 冻结件旧槽 vs v4 新槽）。</summary>
            SlotReslot,
            /// <summary>[规格同步 · 2026-12-25 组合拳批] 主动 521 行：Step1（cd/cost_spirit→1、开关/领域持续扣清零）+ Step2
            /// 放大主效果（payload value/scale/duration/amount/radius、empower 参数、部分 target/delivery radius）。
            /// 只认「数值/原文被改」的路径面（结构位由既有类别照旧认领）。</summary>
            ComboBatch
        }

        private sealed class GoldenCategory
        {
            public GoldenKind Kind;
            public string Name;
            public string[] SkillIds;
        }

        private static GoldenCategory Cat(GoldenKind kind, string name, string[] skillIds)
        {
            return new GoldenCategory { Kind = kind, Name = name, SkillIds = skillIds };
        }

        /// <summary>
        /// 类目谓词：只容许该类目声明的意图变更命中（路径 + 两侧值文本）。
        /// <para>片 B6-a 起多了 <paramref name="row"/> 行级上下文：有两个类目的差异面共享同一个通用路径
        /// （`plan.Delivery.Kind` 与 `plan.Payloads[].RawParams.Count`），只看路径+值无法区分「instant→zone」
        /// 与「reactive→instant」、也无法区分「删 refresh 键」与「整块载荷被换掉」；行级证据（同行有没有
        /// `{refresh}` / `DmgScale` 差异项）是唯一的诚实分界。传 null 时退化为纯路径+值判定（只有部分谓词需要行）。</para>
        /// </summary>
        /// <summary>扁平化时的字符串面带引号（`"15"`）——签名比对前统一去引号，免逐字写转义。</summary>
        private static string Unquote(string text)
        {
            if (text == null) return null;
            if (text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"') return text.Substring(1, text.Length - 2);
            return text;
        }

        private static bool IsRebuildSignatureEntry(string path, string v3, string v4)
        {
            if (!path.EndsWith("}", StringComparison.Ordinal)) return false;
            string a = Unquote(v3), b = Unquote(v4);
            if (path.EndsWith("Params{amount}", StringComparison.Ordinal))
                return string.Equals(a, "15", StringComparison.Ordinal) && string.Equals(b, "60", StringComparison.Ordinal);
            if (path.EndsWith("Params{scale}", StringComparison.Ordinal))
                // [规格同步 · 2026-12-22 负分调值] A11 折算后的 3.09 / 2.19 在本批再削到 1.61 / 0.80
                //（v3 冻结侧仍 2.79 / 1.89）；1.83 那族（甲组 36 行）不在本类目，归 IntegralRetune。
                return (string.Equals(a, "2.79", StringComparison.Ordinal) && string.Equals(b, "1.61", StringComparison.Ordinal))
                       || (string.Equals(a, "1.89", StringComparison.Ordinal) && string.Equals(b, "0.80", StringComparison.Ordinal));
            if (path.EndsWith("Params{value}", StringComparison.Ordinal))
                return (string.Equals(a, "40", StringComparison.Ordinal) && string.Equals(b, "52", StringComparison.Ordinal))
                       || (string.Equals(a, "20", StringComparison.Ordinal) && string.Equals(b, "26", StringComparison.Ordinal));
            if (path.EndsWith("Params{flat}", StringComparison.Ordinal) || path.EndsWith("Params{zone_duration}", StringComparison.Ordinal)
                || path.EndsWith("Params{crowd_scale_pct}", StringComparison.Ordinal)
                || path.EndsWith("Params{crowd_max_pct}", StringComparison.Ordinal)
                || path.EndsWith("Params{mark}", StringComparison.Ordinal))
                return v3 != null && v4 == null;
            if (path.EndsWith("Params{radius}", StringComparison.Ordinal))
                return v3 != null && v4 == null;      // payload radius 搬家（值仍在 target_params）
            return false;
        }

        private static bool Matches(GoldenKind kind, string path, string v3, string v4, PlanDiffRow row = null)
        {
            switch (kind)
            {
                case GoldenKind.ToggleNotRebuilt:
                    return path.StartsWith("plan.Extras.Toggle", StringComparison.Ordinal);

                case GoldenKind.AlliesRadiusRetarget:
                {
                    // legacy 退役批·R1b：W07_A08a 改写后也落在 `plan.Targeting.Kind/CreatureFilter` 两条**通用路径**上，
                    // 且它的 `CreatureFilter` 位移（Auto → Friendly）与 allies 行**逐字相同** ⇒ 只能靠行级签名区分：
                    // 本行 `plan.Targeting.Kind` 的 v3 原值真的是 `AlliesRadius`。
                    bool alliesSig = row != null && row.Entries.Exists(e => e.Path == "plan.Targeting.Kind"
                        && string.Equals(e.V3, "SkillTargeting.AlliesRadius", StringComparison.Ordinal));
                    if (!alliesSig) return false;
                    return path == "plan.Targeting.Kind" || path == "plan.Targeting.CreatureFilter";
                }

                case GoldenKind.InstantToZone:
                    // 片 B6-a：`plan.Delivery.Kind` 是通用路径（reactive→instant 也走它）⇒ 本类目用
                    // 目标值收窄到「真的变成 zone」的行，否则受击 4 行会蹭进本类目（extra 红）。
                    // 模块组装化批 B5a：`TickInterval/Duration/ChannelDuration` 同样是**通用投送路径**——引导×投射物
                    // （W01/W19）的 tick_interval 0→0.5 也会落到这里 ⇒ 三条子路径一律要求**同行有 zone 签名**
                    //（InstantToZone 自己的 `plan.Delivery.Kind → PersistentZone` 差异项），与 PayloadBlockAdded /
                    // ReactiveCarrierToModifier 的「行级签名」口径一致。
                    if (path == "plan.Delivery.Kind")
                        return string.Equals(v4, "SkillDelivery.PersistentZone", StringComparison.Ordinal);
                    if (path == "plan.Delivery.TickInterval" || path == "plan.Delivery.Duration"
                        || path == "plan.Delivery.ChannelDuration")
                    {
                        return row != null && row.Entries.Exists(e => e.Path == "plan.Delivery.Kind"
                            && string.Equals(e.V4, "SkillDelivery.PersistentZone", StringComparison.Ordinal));
                    }
                    return false;

                case GoldenKind.PayloadTimingExplicit:
                    return path.EndsWith(".Timing", StringComparison.Ordinal);

                case GoldenKind.ToggleOriginKey:
                    // 片 4c-3（A-new-2 方案 a 的运行期读侧）：标记键升成 DeliveryPlan.ToggleOrigin 类型化字段
                    // —— 与下面的「文本面新键」是同一意图变更的两面（同样 44 行）。
                    if (path == "plan.Delivery.ToggleOrigin") return true;
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v4, "toggle_origin") && !HasParamKey(v3, "toggle_origin");

                case GoldenKind.DrainPctConversion:
                    // 片 4c-1（B8）：v4 的 drain_*_pct 进 DeliveryParams（文本面）**且**经 4c-1 解析进配送计划的
                    // 类型化字段（plan.Delivery.DrainSpiritPct/DrainHpPct/DrainStaminaPct）——两处同一个意图变更。
                    if (path == "plan.Delivery.DrainSpiritPct" || path == "plan.Delivery.DrainHpPct"
                        || path == "plan.Delivery.DrainStaminaPct")
                    {
                        return true;
                    }
                    return IsDeliveryParamsText(path)
                           && (HasParamKey(v4, "drain_spirit_pct") || HasParamKey(v4, "drain_hp_pct")
                               || HasParamKey(v4, "drain_stamina_pct"))
                           && !HasParamKey(v3, "drain_spirit_pct") && !HasParamKey(v3, "drain_hp_pct")
                           && !HasParamKey(v3, "drain_stamina_pct");

                case GoldenKind.DotIntervalKey:
                    // legacy 退役批·R1b：`Params.Count` 是**通用载荷路径**（R1b 删 mark/flat/zone_duration 也会改它）⇒
                    // 计数变化要求同行有 `{interval}` 真删除作签名（同 PayloadRefreshKeyRemoved 口径）。
                    if (path == "plan.Extras.Empower.AttackPayload.Params{interval}") return v3 != null && v4 == null;
                    if (path == "plan.Extras.Empower.AttackPayload.Params.Count")
                    {
                        return row != null && row.Entries.Exists(e =>
                            e.Path == "plan.Extras.Empower.AttackPayload.Params{interval}" && e.V4 == null);
                    }
                    return false;

                case GoldenKind.EmpowerWindowNormalize:
                    return path == "plan.Extras.Empower.WindowType" || path == "plan.Extras.Empower.WindowTime"
                           || path == "plan.Extras.Empower.WindowCount";

                case GoldenKind.FollowCasterDefaultOmitted:
                    // 区域跟随恢复批（zone-follow）：`plan.Delivery.FollowCaster` 字段已复活，两侧同值（10 条恢复行
                    // 均 true、W06_A06a 两侧 false）⇒ 第一支只作防御保留（不再产生 diff）；第二支只命中 W06_A06a
                    //（v3 冻结件显式 "0" 键 vs v4 缺键 = 「关 = 删键」口径）。
                    // 区域半径对齐 + 跟随施法者（2026-12-21）：`plan.Delivery.FollowCaster` 现在真有 False→True 的两行
                    //（W12_A09a / W16_A08a，归 ZoneRadiusFollowAlign）⇒ 这里摘掉那条不再成立的「防御」分支，
                    // 本类目只剩 v3 显式 0 键 vs v4 缺键的 W06_A06a。
                    return IsDeliveryParamsText(path) && HasParamKey(v3, "follow_caster") && !HasParamKey(v4, "follow_caster");

                case GoldenKind.RadiusToTargetParams:
                {
                    // 区域半径对齐 + 跟随施法者（2026-12-21）：`plan.Delivery.Radius` 路径现在也有 W16_A08a 走成
                    // 0→8（self 目标不能带 target_params ⇒ 半径改走 delivery_params）⇒ 本类目收窄为
                    // 「v3 投送原文真有 radius 键」的旧归属行（W16 归 ZoneRadiusFollowAlign）。
                    bool v3HadRadiusKey = row != null && row.Entries.Exists(e =>
                        IsDeliveryParamsText(e.Path) && HasParamKey(e.V3, "radius"));
                    if (path == "plan.Delivery.Radius") return v3HadRadiusKey;
                    return IsDeliveryParamsText(path) && HasParamKey(v3, "radius") && !HasParamKey(v4, "radius");
                }

                case GoldenKind.ZoneRadiusFollowAlign:
                {
                    // 区域半径对齐 + 跟随施法者（2026-12-21，尘拍板）两条 damage_redirect 开关域：
                    //   ① follow_caster False→True；
                    //   ② 法阵半径对齐转伤载荷 8 米：W12_A09a（enemy_circle_self）target_params.radius 10→8；
                    //      W16_A08a（self，target_params 必须为空）delivery_params.radius 0→8。
                    // 行级签名 = 本行确实 Instant → PersistentZone（防别的行蹭同路径）。
                    bool instantToZone = row != null && row.Entries.Exists(e => e.Path == "plan.Delivery.Kind"
                        && string.Equals(e.V3, "SkillDelivery.Instant", StringComparison.Ordinal)
                        && string.Equals(e.V4, "SkillDelivery.PersistentZone", StringComparison.Ordinal));
                    if (!instantToZone) return false;
                    if (path == "plan.Delivery.FollowCaster")
                        return string.Equals(v3, "False", StringComparison.Ordinal) && string.Equals(v4, "True", StringComparison.Ordinal);
                    if (path == "plan.Targeting.Radius" || path == "plan.Delivery.Radius")
                        return string.Equals(v4, "8", StringComparison.Ordinal);
                    return false;
                }

                case GoldenKind.TriggerOnEnterDefault:
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v3, "trigger_on_enter") && !HasParamKey(v4, "trigger_on_enter");

                case GoldenKind.DistanceModeExplicit:
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v4, "distance_mode") && !HasParamKey(v3, "distance_mode");

                case GoldenKind.DashDistanceDoubled:
                {
                    // [规格同步 · 2026-12-22 位移距离全翻倍] 两个数值面（类型化字段 + 强类型别名）
                    // 一律要求 v4 恰为 v3 的 2 倍（不容许别的倍率或别的数值漂移蹭进本类目）。
                    if (path == "plan.Delivery.Distance" || path == "plan.Delivery.DashDistance")
                        return IsDoubledValue(v3, v4);
                    if (IsDeliveryParamsText(path))
                    {
                        // 投送原文面：只容许「键集不变、仅 distance 的值 ×2」这一种漂移；
                        // 同时另加了 distance_mode 的 6 行（DistanceModeExplicit）键集不等，不归本类目。
                        Dictionary<string, string> a = ParseRawParamMap(v3);
                        Dictionary<string, string> b = ParseRawParamMap(v4);
                        if (a.Count == 0 || a.Count != b.Count) return false;
                        string dist3, dist4;
                        if (!a.TryGetValue("distance", out dist3) || !b.TryGetValue("distance", out dist4)) return false;
                        if (!IsDoubledValue(dist3, dist4)) return false;
                        foreach (KeyValuePair<string, string> kv in a)
                        {
                            if (string.Equals(kv.Key, "distance", StringComparison.Ordinal)) continue;
                            string other;
                            if (!b.TryGetValue(kv.Key, out other)) return false;
                            if (!string.Equals(kv.Value, other, StringComparison.Ordinal)) return false;
                        }
                        return true;
                    }
                    return false;
                }

                case GoldenKind.ProjectilePatternDefault:
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v3, "pattern") && !HasParamKey(v4, "pattern");

                case GoldenKind.InverseTargetScaleRemoved:
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v3, "inverse_target_scale") && !HasParamKey(v4, "inverse_target_scale");

                case GoldenKind.BlockStunToPayload:
                    return path == "plan.Delivery.BlockStun"
                           || (IsDeliveryParamsText(path) && HasParamKey(v3, "block_stun"));

                case GoldenKind.WeaponScaleDefault:
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v3, "weapon_scale") && !HasParamKey(v4, "weapon_scale");

                case GoldenKind.PoisonBladeDotFold:
                {
                    // legacy 退役批·R1b：`{scale}` / `Params.Count` 也是通用路径（W08 的 flat→scale 折算、W07 的
                    // amount/zone_duration 都会命中）⇒ 用「同行有 value=6 → 缺」作毒刃折算签名（Q15 原判据）。
                    bool dotFold = row != null && row.Entries.Exists(e =>
                        e.Path == "plan.Extras.Empower.AttackPayload.Params{value}"
                        && string.Equals(Unquote(e.V3), "6", StringComparison.Ordinal));
                    if (!dotFold) return false;
                    return path == "plan.Extras.Empower.AttackPayload.Params{scale}"
                           || path == "plan.Extras.Empower.AttackPayload.Params{value}"
                           || path == "plan.Extras.Empower.AttackPayload.Params.Count"
                           || path == "plan.Extras.Empower.AttackPayload.Params.Raw";
                }

                case GoldenKind.PayloadRefreshKeyRemoved:
                    return path.EndsWith(".RawParams{refresh}", StringComparison.Ordinal)
                           || (path.EndsWith(".RawParams.Raw", StringComparison.Ordinal) && HasParamKey(v3, "refresh"))
                           // 计数变化本身没有键名可判 ⇒ 要求**同行**有 `{refresh}` 差异项作证据
                           //（否则任何「整块载荷被换掉」的行 —— 如 B6-a 的 counter_attack→damage —— 都会蹭到本类目）。
                           || (path.EndsWith(".RawParams.Count", StringComparison.Ordinal) && v3 != null && row != null
                               && row.Entries.Exists(e => e.Path.EndsWith(".RawParams{refresh}", StringComparison.Ordinal)));

                case GoldenKind.KnockbackCorrection:
                    return (path.EndsWith(".KnockbackMul", StringComparison.Ordinal) && v3 != null)
                           || path.EndsWith(".RawParams{knockback}", StringComparison.Ordinal)
                           || (path.EndsWith(".RawParams.Raw", StringComparison.Ordinal) && HasParamKey(v3, "knockback"));

                case GoldenKind.PayloadBlockAdded:
                    // 新增载荷块（execute 3 行 / stun 2 行）：块数 +1、曲线表同步 +1、新块整棵子树在 v3 侧不存在。
                    // 片 B6-a：counter_attack→damage 的**整块替换**行（以同行 `plan.DmgScale` 差异为签名）归
                    // ReactiveCarrierToModifier —— 否则「新键在 v3 侧不存在」的子路径会被本类目当成新增块吞掉。
                    if (row != null && row.Entries.Exists(e => e.Path == "plan.DmgScale")) return false;
                    return path == "plan.Payloads.Count" || path == "plan.Extras.PayloadCurves.Count"
                           || ((path.StartsWith("plan.Payloads[", StringComparison.Ordinal)
                                || path.StartsWith("plan.Extras.PayloadCurves[", StringComparison.Ordinal)) && v3 == null);

                case GoldenKind.DrainPerSecRootKey:
                    // 退役批·R3b：`plan.Delivery.DrainPerSec` 字段随机制删已不存在 ⇒ 判据改看**投送原文**：
                    // v3 行带 `drain_per_sec=`（v4 由迁移器折算成 drain_*_pct，键已不在）。
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v3, "drain_per_sec") && !HasParamKey(v4, "drain_per_sec");

                case GoldenKind.ReactiveCarrierToModifier:
                    // 片 B6-a（乙案）4 行（W18_A01a/b + W01_A06a/W19_A06a）：
                    //   ① 载体槽解放：v3 Kind=ReactiveWindow → v4 Kind=作者载体（本库 4 行全是 instant）；
                    //   ② 受击语义搬到 delivery_params 修饰键：v4 新增 reactive_window/hit_timing
                    //     （窗口/次数两键既有，所以只在“新增了标记键”时命中，不吞别的 raw 漂移）；
                    //   ③ 仅 W01/W19：counter_attack 固定值块 → damage 块 + dmg_scale 0→2.88（§15 折算）；
                    //      该行有 `plan.DmgScale` 差异项作签名，载荷子树差异全部属本类目。
                    if (path == "plan.Delivery.Kind")
                    {
                        return string.Equals(v3, "SkillDelivery.ReactiveWindow", StringComparison.Ordinal)
                               && string.Equals(v4, "SkillDelivery.Instant", StringComparison.Ordinal);
                    }
                    if (IsDeliveryParamsText(path))
                    {
                        return HasParamKey(v4, "reactive_window") && !HasParamKey(v3, "reactive_window");
                    }
                    // dmg_scale：只认 §15 折算的拍板位移（0 → 2.88），别的倍率漂移不许蹭进本类目
                    if (path == "plan.DmgScale")
                    {
                        return string.Equals(v3, "0", StringComparison.Ordinal)
                               && string.Equals(v4, "2.88", StringComparison.Ordinal);
                    }
                    if (path == "plan.Payloads.Count" || path.StartsWith("plan.Payloads[", StringComparison.Ordinal))
                    {
                        // 载荷子树：只对“真的做了 counter_attack→damage 折算”的行成立（以 DmgScale 差异为签名）
                        return row != null && row.Entries.Exists(e => e.Path == "plan.DmgScale");
                    }
                    return false;

                case GoldenKind.HandlerRetirement:
                    // 模块组装化批 B5a：源库 9 行删 `special_handler`（战斗 handler 硬退役的数据面）。
                    // 只容许「v3 有 handler、v4 = None」这一种位移；换成别的 handler、或 None→有，一律不许蹭。
                    return path == "plan.SpecialHandler" && v3 != null
                           && !string.Equals(v3, "SkillSpecialHandler.None", StringComparison.Ordinal)
                           && string.Equals(v4, "SkillSpecialHandler.None", StringComparison.Ordinal);

                case GoldenKind.LegacyRetireRebuild:
                {
                    // legacy 退役批·R1b（spec §4.2/§4.3/§4.4/§4.5/§4.6）：主动重建值——**逐键逐值**判定，
                    // 不得退化成「本行随便怎么漂都行」。白名单内容全部是尘拍落定值（A11 三重建 + 键退役）：
                    //   · W07_A08a：targeting enemy_front_single → enemy_circle_self（含 target 层数值面）、
                    //     amount 15→60、zone_duration 8 → 缺；
                    //   · W08_A01a/b：scale 2.79→3.09 / 1.89→2.19，flat 15 → 缺；
                    //   · W03_A05a / W21_A05a：value 40→52 / 20→26，crowd_scale_pct 15 / crowd_max_pct 60 → 缺；
                    //   · W06_A03a：mark w06_poison → 缺；
                    //   · W10_A07a / W22_A06a / SHARED_CLEANSE：payload radius 8/12/10 → 缺（值搬 target_params）。
                    // 依赖面（载荷原文/键数/类型化字段、target 层数值字段）只在**同行存在登记过的签名项**时放行。
                    if (path == "plan.Targeting.Kind")
                    {
                        return string.Equals(v3, "SkillTargeting.EnemyFrontSingle", StringComparison.Ordinal)
                               && string.Equals(v4, "SkillTargeting.EnemyCircleSelf", StringComparison.Ordinal);
                    }
                    if (path.StartsWith("plan.Targeting.", StringComparison.Ordinal))
                    {
                        return row != null && row.Entries.Exists(e => e.Path == "plan.Targeting.Kind"
                            && string.Equals(e.V3, "SkillTargeting.EnemyFrontSingle", StringComparison.Ordinal)
                            && string.Equals(e.V4, "SkillTargeting.EnemyCircleSelf", StringComparison.Ordinal));
                    }
                    if (!(path.StartsWith("plan.Payloads[", StringComparison.Ordinal)
                          || path.StartsWith("plan.Extras.Empower.AttackPayload", StringComparison.Ordinal)))
                    {
                        return false;
                    }
                    if (IsRebuildSignatureEntry(path, v3, v4)) return true;
                    bool signed = row != null && row.Entries.Exists(e => IsRebuildSignatureEntry(e.Path, e.V3, e.V4));
                    if (!signed) return false;
                    if (path.EndsWith(".RawParams.Raw", StringComparison.Ordinal)
                        || path.EndsWith(".RawParams.Count", StringComparison.Ordinal)
                        || path.EndsWith(".Params.Raw", StringComparison.Ordinal)
                        || path.EndsWith(".Params.Count", StringComparison.Ordinal)) return true;
                    // 类型化字段（PayloadPlan 逐键解出的数值）：只认被登记键对应的那几个
                    // （CrowdScalePct/CrowdMaxPct/HasCrowdScale 是 crowd 双键的结构化字段）
                    foreach (string field in new[] { ".Amount", ".Scale", ".Value", ".Radius",
                                                     ".CrowdScalePct", ".CrowdMaxPct", ".CrowdScalePctMax", ".HasCrowdScale" })
                    {
                        if (path.EndsWith(field, StringComparison.Ordinal)) return true;
                    }
                    return false;
                }

                case GoldenKind.ChannelProjectileCarrier:
                    // 模块组装化批 B5a：万剑归宗 2 行（W01_A02a/W19_A02a）由 legacy「无载体引导」组装成
                    // 「引导 × 投射物」（规格 §2 尘拍：count=1/speed=24/interval=0.5/drain=11）：
                    //   ① 载体槽：v3 ChannelHold → v4 Projectile（引导本身仍在触发层，时长/扣魂不动）；
                    //   ② 投射物参数首次进计划：speed 24 / interval 0.5（tick）—— v3 侧这些位恒 0；
                    //   ③ 环绕视觉绑定：guide_orbit true（B3 单源缺省 down，v4 不落 orbit_facing 键）；
                    //   ④ 投送原文多出载体键（channel_hold/guide_orbit/interval/speed）。
                    if (path == "plan.Delivery.Kind")
                    {
                        return string.Equals(v3, "SkillDelivery.ChannelHold", StringComparison.Ordinal)
                               && string.Equals(v4, "SkillDelivery.Projectile", StringComparison.Ordinal);
                    }
                    if (path == "plan.Delivery.Speed" || path == "plan.Delivery.Interval"
                        || path == "plan.Delivery.TickInterval")
                    {
                        // 行级签名：本行确实发生了 ChannelHold→Projectile 载体槽位移。
                        // （这三/四个数值路径是**通用投送路径**——区域行也有 tick_interval 差异，不签名就会蹭进来。）
                        return row != null && row.Entries.Exists(e => e.Path == "plan.Delivery.Kind"
                            && string.Equals(e.V3, "SkillDelivery.ChannelHold", StringComparison.Ordinal)
                            && string.Equals(e.V4, "SkillDelivery.Projectile", StringComparison.Ordinal));
                    }
                    if (path == "plan.Delivery.GuideOrbit")
                    {
                        return string.Equals(v4, "True", StringComparison.Ordinal);
                    }
                    // D22/F10：蓄力齐放开关（v3 冻结件无此键 ⇒ False；v4 两条万剑归宗开了 ⇒ True）。
                    // 同行签名 = 本行确实发生了 ChannelHold→Projectile 载体槽位移（与 GuideOrbit 同口径）。
                    if (path == "plan.Delivery.ChargeRelease")
                    {
                        return string.Equals(v4, "True", StringComparison.Ordinal)
                               && row != null && row.Entries.Exists(e => e.Path == "plan.Delivery.Kind"
                                   && string.Equals(e.V3, "SkillDelivery.ChannelHold", StringComparison.Ordinal)
                                   && string.Equals(e.V4, "SkillDelivery.Projectile", StringComparison.Ordinal));
                    }
                    return IsDeliveryParamsText(path)
                           && HasParamKey(v4, "guide_orbit") && !HasParamKey(v3, "guide_orbit");

                case GoldenKind.SlotReslot:
                {
                    // [规格同步 · 2026-12-24 槽位重排] 计划级差异面①：plan.Slot（v3 冻结件旧槽号 vs v4 新槽号）——全 114 行。
                    if (path == "plan.Slot") return true;
                    // 差异面②（只有剑心诀 2 条）：三处持续 30→27 秒（payloads[0] / payloads[1] 的 duration 与
                    // 区域时长 toggle.max_duration）。逐字签名（v3 冻结侧 30 / v4 27），禁「随便怎么漂」。
                    if (!string.Equals(row.SkillId, "W01_A08b", StringComparison.Ordinal)
                        && !string.Equals(row.SkillId, "W19_A08b", StringComparison.Ordinal)) return false;
                    if (path == "plan.Payloads[0].Duration" || path == "plan.Payloads[1].Duration")
                        return string.Equals(v3, "30", StringComparison.Ordinal) && string.Equals(v4, "27", StringComparison.Ordinal);
                    if (path == "plan.Payloads[0].RawParams{duration}" || path == "plan.Payloads[1].RawParams{duration}")
                        return string.Equals(Unquote(v3), "30", StringComparison.Ordinal) && string.Equals(Unquote(v4), "27", StringComparison.Ordinal);
                    if (path == "plan.Payloads[0].RawParams.Raw")
                    {
                        return string.Equals(v3, "\"duration=30;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=20\"", StringComparison.Ordinal)
                               && string.Equals(v4, "\"duration=27;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=18\"", StringComparison.Ordinal);
                    }
                    if (path == "plan.Payloads[1].RawParams.Raw")
                    {
                        return string.Equals(v3, "\"duration=30;stat=stamina_max;value=20\"", StringComparison.Ordinal)
                               && string.Equals(v4, "\"duration=27;stat=stamina_max;value=20\"", StringComparison.Ordinal);
                    }
                    return false;
                }

                case GoldenKind.IntegralRetune:
                {
                    // [规格同步 · 2026-12-22 负分调值] 55 条负分内置技逐条调值（数值全部来自尘拍表，见 w6 报告）。
                    // 逐值 / 逐字判定（禁「本行随便怎么漂」）：
                    //   ① 赋能 attack_payload scale：甲组 36 同值 1.83→1.67；乙组 14 逐 id 逐值（IsEmpowerScaleRetune）；
                    //   ② 甲组 36 删 stagger 键：Params{stagger} "2"→缺；同行签名的 Params.Count 3→2；
                    //   ③ 丙组 5：payload 原文 / 逐键 / 类型化字段 / 处决线，逐字签名表 s_integralRetuneEntries。
                    if (row == null) return false;
                    if (Array.IndexOf(IntegralRetuneIds, row.SkillId) < 0) return false;
                    if (path == "plan.Extras.Empower.AttackPayload.Params{scale}")
                        return IsEmpowerScaleRetune(row.SkillId, Unquote(v3), Unquote(v4));
                    if (path == "plan.Extras.Empower.AttackPayload.Params{stagger}")
                    {
                        return string.Equals(Unquote(v3), "2", StringComparison.Ordinal) && v4 == null;
                    }
                    if (path == "plan.Extras.Empower.AttackPayload.Params.Count")
                    {
                        return string.Equals(v3, "3", StringComparison.Ordinal)
                               && string.Equals(v4, "2", StringComparison.Ordinal)
                               && row.Entries.Exists(e => e.Path == "plan.Extras.Empower.AttackPayload.Params{stagger}"
                                   && string.Equals(Unquote(e.V3), "2", StringComparison.Ordinal) && e.V4 == null);
                    }
                    string[] allowed;
                    if (!IntegralRetunePayloadEntries.TryGetValue(row.SkillId, out allowed)) return false;
                    string sig = RetuneSig(path, v3 ?? "<absent>", v4 ?? "<absent>");
                    for (int i = 0; i < allowed.Length; i++)
                    {
                        if (string.Equals(allowed[i], sig, StringComparison.Ordinal)) return true;
                    }
                    return false;
                }

                case GoldenKind.ComboBatch:
                {
                    if (row == null) return false;
                    if (Array.IndexOf(ComboBatchActiveIds, row.SkillId) < 0) return false;
                    // ① 费用面：cd / cost_spirit 相对冻结件变了就算（击杀节奏重设后不再是「改成 1」而是一律回填非 1）
                    if (path == "plan.Cd" || path == "plan.SpiritCost")
                        return v3 != null && v4 != null && !string.Equals(v3, v4, StringComparison.Ordinal);
                    // ② 数值面：登记过的数值路径，两侧皆数字且值不同（放大/降低都算——Step1 是降、Step2 是升）
                    if (IsComboNumericPath(path) && IsNumericText(v3) && IsNumericText(v4)
                        && !string.Equals(Unquote(v3), Unquote(v4), StringComparison.Ordinal)) return true;
                    // ③ 原文面：载荷/赋能的 params 原文 + 投送原文（参数被改后的序列化文本；要求两侧非空且不同）
                    if ((path.EndsWith(".RawParams.Raw", StringComparison.Ordinal)
                         || path == "plan.Delivery.RawParams"
                         || path.EndsWith(".Params.Raw", StringComparison.Ordinal))
                        && v3 != null && v4 != null && !string.Equals(v3, v4, StringComparison.Ordinal)) return true;
                    return false;
                }
            }
            return false;
        }

        private static bool IsDeliveryParamsText(string path)
        {
            return string.Equals(path, "plan.Delivery.RawParams", StringComparison.Ordinal);
        }

        /// <summary>v3/v4 的 <c>delivery_params</c> 原文里是否存在该键（<c>a=1;b=2</c> 口径）。</summary>
        private static bool HasParamKey(string rawText, string key)
        {
            if (string.IsNullOrEmpty(rawText)) return false;
            string text = rawText.Trim('"');
            foreach (string part in text.Split(';'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string name = eq < 0 ? part : part.Substring(0, eq);
                if (string.Equals(name, key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary><c>delivery_params</c> 原文（<c>a=1;b=2</c>）→ 键值表（同名键后者覆盖）；用于键集/逐键比对。</summary>
        private static Dictionary<string, string> ParseRawParamMap(string rawText)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(rawText)) return map;
            string text = rawText.Trim('"');
            foreach (string part in text.Split(';'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string name = eq < 0 ? part : part.Substring(0, eq);
                string value = eq < 0 ? "" : part.Substring(eq + 1);
                map[name] = value;
            }
            return map;
        }

        /// <summary>严格判据：两侧都可解析为正数，且 <paramref name="v4"/> 恰为 <paramref name="v3"/> 的 2 倍。</summary>
        private static bool IsDoubledValue(string v3, string v4)
        {
            double a, b;
            if (!double.TryParse(Unquote(v3), NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return false;
            if (!double.TryParse(Unquote(v4), NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return false;
            return a > 0d && Math.Abs(b - a * 2d) < 1e-9;
        }

        // ================================================================ [规格同步 · 2026-12-22 负分调值]
        // 55 条负分内置技逐条调值（尘拍数据改动；源 = dev/migration/skill_baseline_v3.json → v4 重生成）。
        // 本表**逐 id 锁钉**：类目枚举 = 实跑命中集（多一条少一条都红，同其它类目口径）。


        // [规格同步 · 2026-12-25 组合拳批] 主动 521 行（Step1 + Step2）逐 id 锁钉（数据来源 .scratch/surplus-spend/combo-draft-v2.tsv
        // 里 kind=Active & changed=Y 的全部行）。类目命中集必须恰等于本表。
        private static readonly string[] ComboBatchActiveIds =
        {
            "B01_A02a", "B01_A03a", "B01_A04a", "B01_A05a", "B01_A06a", "B01_A07a", "B01_A08a", "B01_A09a", "B02_A02a", "B02_A03a",
            "B02_A04a", "B02_A05a", "B02_A06a", "B02_A07a", "B02_A08a", "B02_A09a", "B03_A02a", "B03_A03a", "B03_A04a", "B03_A05a",
            "B03_A06a", "B03_A07a", "B03_A08a", "B03_A09a", "B04_A02a", "B04_A03a", "B04_A04a", "B04_A05a", "B04_A06a", "B04_A07a",
            "B04_A08a", "B04_A09a", "B05_A02a", "B05_A03a", "B05_A04a", "B05_A05a", "B05_A06a", "B05_A07a", "B05_A08a", "B05_A09a",
            "B06_A02a", "B06_A03a", "B06_A04a", "B06_A05a", "B06_A06a", "B06_A07a", "B06_A08a", "B06_A09a", "B07_A02a", "B07_A03a",
            "B07_A04a", "B07_A05a", "B07_A06a", "B07_A07a", "B07_A08a", "B07_A09a", "B08_A02a", "B08_A03a", "B08_A04a", "B08_A05a",
            "B08_A06a", "B08_A07a", "B08_A08a", "B08_A09a", "B09_A02a", "B09_A03a", "B09_A04a", "B09_A05a", "B09_A06a", "B09_A07a",
            "B09_A08a", "B09_A09a", "B10_A02a", "B10_A03a", "B10_A04a", "B10_A05a", "B10_A06a", "B10_A07a", "B10_A08a", "B10_A09a",
            "B11_A02a", "B11_A03a", "B11_A04a", "B11_A05a", "B11_A06a", "B11_A07a", "B11_A08a", "B11_A09a", "B12_A02a", "B12_A03a",
            "B12_A04a", "B12_A05a", "B12_A06a", "B12_A07a", "B12_A08a", "B12_A09a", "B13_A02a", "B13_A03a", "B13_A04a", "B13_A05a",
            "B13_A06a", "B13_A07a", "B13_A08a", "B13_A09a", "B14_A02a", "B14_A03a", "B14_A04a", "B14_A05a", "B14_A06a", "B14_A07a",
            "B14_A08a", "B14_A09a", "B15_A02a", "B15_A03a", "B15_A04a", "B15_A05a", "B15_A06a", "B15_A07a", "B15_A08a", "B15_A09a",
            "B16_A02a", "B16_A03a", "B16_A04a", "B16_A05a", "B16_A06a", "B16_A07a", "B16_A08a", "B16_A09a", "B17_A02a", "B17_A03a",
            "B17_A04a", "B17_A05a", "B17_A06a", "B17_A07a", "B17_A08a", "B17_A09a", "B18_A02a", "B18_A03a", "B18_A04a", "B18_A05a",
            "B18_A06a", "B18_A07a", "B18_A08a", "B18_A09a", "B19_A02a", "B19_A03a", "B19_A04a", "B19_A05a", "B19_A06a", "B19_A07a",
            "B19_A08a", "B19_A09a", "B20_A02a", "B20_A03a", "B20_A04a", "B20_A05a", "B20_A06a", "B20_A07a", "B20_A08a", "B20_A09a",
            "B21_A02a", "B21_A03a", "B21_A04a", "B21_A05a", "B21_A06a", "B21_A07a", "B21_A08a", "B21_A09a", "B22_A02a", "B22_A03a",
            "B22_A04a", "B22_A05a", "B22_A06a", "B22_A07a", "B22_A08a", "B22_A09a", "B23_A02a", "B23_A03a", "B23_A04a", "B23_A05a",
            "B23_A06a", "B23_A07a", "B23_A08a", "B23_A09a", "B24_A02a", "B24_A03a", "B24_A04a", "B24_A05a", "B24_A06a", "B24_A07a",
            "B24_A08a", "B24_A09a", "B25_A02a", "B25_A03a", "B25_A04a", "B25_A05a", "B25_A06a", "B25_A07a", "B25_A08a", "B25_A09a",
            "B26_A02a", "B26_A03a", "B26_A04a", "B26_A05a", "B26_A06a", "B26_A07a", "B26_A08a", "B26_A09a", "B27_A02a", "B27_A03a",
            "B27_A04a", "B27_A05a", "B27_A06a", "B27_A07a", "B27_A08a", "B27_A09a", "B28_A02a", "B28_A03a", "B28_A04a", "B28_A05a",
            "B28_A06a", "B28_A07a", "B28_A08a", "B28_A09a", "S01_A02a", "S01_A03a", "S01_A04a", "S01_A05a", "S01_A06a", "S01_A07a",
            "S01_A08a", "S01_A09a", "S02_A02a", "S02_A03a", "S02_A04a", "S02_A05a", "S02_A06a", "S02_A07a", "S02_A08a", "S02_A09a",
            "S03_A02a", "S03_A03a", "S03_A04a", "S03_A05a", "S03_A06a", "S03_A07a", "S03_A08a", "S03_A09a", "S04_A02a", "S04_A03a",
            "S04_A04a", "S04_A05a", "S04_A06a", "S04_A07a", "S04_A08a", "S04_A09a", "S05_A02a", "S05_A03a", "S05_A04a", "S05_A05a",
            "S05_A06a", "S05_A07a", "S05_A08a", "S05_A09a", "S06_A02a", "S06_A03a", "S06_A04a", "S06_A05a", "S06_A06a", "S06_A07a",
            "S06_A08a", "S06_A09a", "S07_A02a", "S07_A03a", "S07_A04a", "S07_A05a", "S07_A06a", "S07_A07a", "S07_A08a", "S07_A09a",
            "S08_A02a", "S08_A03a", "S08_A04a", "S08_A05a", "S08_A06a", "S08_A07a", "S08_A08a", "S08_A09a", "SHARED_BLINK", "SHARED_CLEANSE",
            "SHARED_HASTE", "SHARED_TAUNT", "SHARED_WARCRY", "W01_A02a", "W01_A03a", "W01_A03b", "W01_A04a", "W01_A05a", "W01_A06a", "W01_A07a",
            "W01_A08a", "W01_A09a", "W01_A09b", "W01_A10a", "W01_A10b", "W01_A11a", "W01_A11b", "W01_A12a", "W01_A12b", "W02_A02a",
            "W02_A02b", "W02_A03a", "W02_A03b", "W02_A04a", "W02_A05a", "W02_A05b", "W02_A07a", "W02_A08a", "W02_A08b", "W02_A09a",
            "W02_A09b", "W02_A10a", "W02_A10b", "W03_A01a", "W03_A02a", "W03_A03a", "W03_A04a", "W03_A05a", "W03_A06a", "W03_A06b",
            "W03_A07a", "W03_A07b", "W03_A08a", "W03_A09a", "W03_A09b", "W03_A10a", "W03_A10b", "W03_A11a", "W03_A11b", "W04_A01a",
            "W04_A02a", "W04_A02b", "W04_A03a", "W04_A04a", "W04_A05a", "W04_A06a", "W04_A07a", "W04_A09a", "W04_A09b", "W04_A09c",
            "W04_A09d", "W05_A01a", "W05_A01b", "W05_A02a", "W05_A03a", "W05_A04a", "W05_A05a", "W05_A05b", "W05_A07a", "W05_A09a",
            "W05_A09b", "W05_A09c", "W05_A09d", "W06_A02a", "W06_A03a", "W06_A04a", "W06_A05a", "W06_A06a", "W06_A07a", "W06_A08a",
            "W06_A09a", "W07_A02a", "W07_A05a", "W07_A07a", "W07_A08a", "W07_A09a", "W08_A02a", "W08_A05a", "W08_A07a", "W08_A08a",
            "W08_A09a", "W10_A01a", "W10_A01b", "W10_A01c", "W10_A01d", "W10_A02a", "W10_A03a", "W10_A04a", "W10_A05a", "W10_A05b",
            "W10_A05c", "W10_A05d", "W10_A06a", "W10_A07a", "W10_A08a", "W10_A09a", "W11_A01a", "W11_A01b", "W11_A02a", "W11_A03a",
            "W11_A03b", "W11_A04a", "W11_A05a", "W11_A07a", "W11_A08a", "W11_A08b", "W11_A09a", "W12_A01a", "W12_A01b", "W12_A02a",
            "W12_A02b", "W12_A03a", "W12_A05a", "W12_A06a", "W12_A06b", "W12_A09a", "W13_A01a", "W13_A02a", "W13_A03a", "W13_A04a",
            "W13_A05a", "W13_A06a", "W13_A06b", "W13_A07a", "W13_A08a", "W13_A09a", "W15_A01a", "W15_A01b", "W15_A02a", "W15_A03a",
            "W15_A04a", "W15_A05a", "W15_A05b", "W15_A06a", "W15_A07a", "W15_A08a", "W15_A09a", "W16_A01a", "W16_A02a", "W16_A03a",
            "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a", "W16_A08a", "W16_A09a", "W16_A10a", "W17_A01a", "W17_A02a", "W17_A03a",
            "W17_A04a", "W17_A05a", "W17_A06a", "W17_A07a", "W17_A08a", "W17_A09a", "W18_A01a", "W18_A01b", "W18_A02a", "W18_A03a",
            "W18_A04a", "W18_A05a", "W18_A07a", "W18_A07b", "W18_A08a", "W19_A02a", "W19_A03a", "W19_A03b", "W19_A04a", "W19_A05a",
            "W19_A06a", "W19_A07a", "W19_A08a", "W19_A09a", "W19_A09b", "W19_A10a", "W19_A10b", "W19_A11a", "W19_A11b", "W19_A12a",
            "W19_A12b", "W20_A02a", "W20_A02b", "W20_A03a", "W20_A03b", "W20_A04a", "W20_A05a", "W20_A05b", "W20_A07a", "W20_A08a",
            "W20_A08b", "W20_A09a", "W20_A09b", "W20_A10a", "W20_A10b", "W21_A01a", "W21_A02a", "W21_A03a", "W21_A04a", "W21_A05a",
            "W21_A06a", "W21_A06b", "W21_A07a", "W21_A07b", "W21_A08a", "W21_A09a", "W21_A09b", "W21_A10a", "W21_A10b", "W21_A11a",
            // [规格同步 · 2026-12-26 conjure_food 修复] W22_A01a~A05a 已恢复 cd/cost_spirit 回冻结件原值 ⇒ 与冻结件等价，
            // 退出组合拳差异类目（521 → 516 行；这 5 条归 ActiveSameCount）。
            "W01_A01a", "W01_A08b", "W07_A01a", "W19_A01a", "W19_A08b", "W21_A11b", "W22_A06a", "W22_A07a", "W22_A08a", "W22_A09a", "W22_A10a"
        };

        private static bool IsNumericText(string text)
        {
            string t = Unquote(text);
            if (string.IsNullOrEmpty(t)) return false;
            double v;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static bool IsComboNumericPath(string path)
        {
            path = Normalize(path);
            if (path == "plan.Targeting.Radius" || path == "plan.Delivery.Radius") return true;
            if (path.StartsWith("plan.Payloads[]", StringComparison.Ordinal))
            {
                if (path.EndsWith(".Value", StringComparison.Ordinal)
                    || path.EndsWith(".Scale", StringComparison.Ordinal)
                    || path.EndsWith(".Duration", StringComparison.Ordinal)
                    || path.EndsWith(".Amount", StringComparison.Ordinal)
                    || path.EndsWith(".Radius", StringComparison.Ordinal)
                    || path.EndsWith(".AttackCharges", StringComparison.Ordinal)) return true;
                if (path.IndexOf(".RawParams{", StringComparison.Ordinal) >= 0) return true;
            }
            if (path.StartsWith("plan.Extras.Empower.AttackPayload", StringComparison.Ordinal))
            {
                if (path.IndexOf(".Params{", StringComparison.Ordinal) >= 0) return true;
                if (path.EndsWith(".Value", StringComparison.Ordinal)
                    || path.EndsWith(".Scale", StringComparison.Ordinal)
                    || path.EndsWith(".Duration", StringComparison.Ordinal)
                    || path.EndsWith(".Amount", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static readonly string[] IntegralRetuneIds =
        {
            // 甲组 36：B01~B28_A01a + S01~S08_A01a（empower.attack_payload：scale 1.83→1.67 + 删 stagger "2"）
            "B01_A01a", "B02_A01a", "B03_A01a", "B04_A01a", "B05_A01a", "B06_A01a", "B07_A01a", "B08_A01a",
            "B09_A01a", "B10_A01a", "B11_A01a", "B12_A01a", "B13_A01a", "B14_A01a", "B15_A01a", "B16_A01a",
            "B17_A01a", "B18_A01a", "B19_A01a", "B20_A01a", "B21_A01a", "B22_A01a", "B23_A01a", "B24_A01a",
            "B25_A01a", "B26_A01a", "B27_A01a", "B28_A01a", "S01_A01a", "S02_A01a", "S03_A01a", "S04_A01a",
            "S05_A01a", "S06_A01a", "S07_A01a", "S08_A01a",
            // 乙组 14：只改 empower.attack_payload.params.scale
            "W01_A01a", "W19_A01a", "W02_A01a", "W20_A01a", "W08_A01b", "W07_A03b", "W08_A01a", "W07_A03a",
            "W01_A01b", "W19_A01b", "W02_A01b", "W20_A01b", "W08_A04a", "W07_A01a",
            // 丙组 5：非赋能数值
            "SHARED_CASTLE", "W06_A01a", "W01_A08b", "W19_A08b", "W05_A02b",
        };

        private static string RetuneSig(string path, string v3, string v4)
        {
            return path + "\u0001" + v3 + "\u0001" + v4;
        }

        /// <summary>
        /// [规格同步 · 2026-12-22 负分调值] 丙组 5 条的**逐字**差异项签名（(path, v3, v4) 三串全等才算命中）：
        ///   · SHARED_CASTLE：payloads[1] apply_buff stat=damage_taken_pct value 20→8；
        ///   · W06_A01a：payloads[0] damage scale 4.8→3.75；
        ///   · W01_A08b / W19_A08b：payloads[0] apply_buff stat2=move_speed_pct value2 20→18；
        ///   · W05_A02b：finisher_window.hp_threshold 0.15→0.10。
        /// 每条 3 面（原文 Raw / 逐键 {key} / 类型化字段）都在册，只认这些字面值。
        /// </summary>
        private static readonly Dictionary<string, string[]> IntegralRetunePayloadEntries =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                {
                    "SHARED_CASTLE", new[]
                    {
                        RetuneSig("plan.Payloads[1].RawParams.Raw",
                            "\"duration=10;stat=damage_taken_pct;value=20\"",
                            "\"duration=10;stat=damage_taken_pct;value=8\""),
                        RetuneSig("plan.Payloads[1].RawParams{value}", "\"20\"", "\"8\""),
                        RetuneSig("plan.Payloads[1].Value", "20", "8"),
                    }
                },
                {
                    "W06_A01a", new[]
                    {
                        RetuneSig("plan.Payloads[0].RawParams.Raw", "\"scale=4.8;type=pierce\"", "\"scale=3.75;type=pierce\""),
                        RetuneSig("plan.Payloads[0].RawParams{scale}", "\"4.8\"", "\"3.75\""),
                        RetuneSig("plan.Payloads[0].Scale", "4.8", "3.75"),
                    }
                },
                {
                    "W01_A08b", new[]
                    {
                        RetuneSig("plan.Payloads[0].RawParams.Raw",
                            "\"duration=30;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=20\"",
                            "\"duration=30;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=18\""),
                        RetuneSig("plan.Payloads[0].RawParams{value2}", "\"20\"", "\"18\""),
                        RetuneSig("plan.Payloads[0].Value2", "20", "18"),
                    }
                },
                {
                    "W19_A08b", new[]
                    {
                        RetuneSig("plan.Payloads[0].RawParams.Raw",
                            "\"duration=30;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=20\"",
                            "\"duration=30;stat=attack_speed_pct;stat2=move_speed_pct;value=15;value2=18\""),
                        RetuneSig("plan.Payloads[0].RawParams{value2}", "\"20\"", "\"18\""),
                        RetuneSig("plan.Payloads[0].Value2", "20", "18"),
                    }
                },
                {
                    "W05_A02b", new[]
                    {
                        RetuneSig("plan.Extras.FinisherWindow.HpThreshold", "0.15", "0.1"),
                    }
                },
            };

        /// <summary>
        /// [规格同步 · 2026-12-22 负分调值] 赋能 attack_payload scale 的**逐值表**（v3 冻结侧 → v4）：
        /// 甲组 36 同值 1.83→1.67（且只在 B*/S* 的 _A01a 行）；乙组 14 逐 id 列在下面。
        /// </summary>
        private static bool IsEmpowerScaleRetune(string skillId, string v3, string v4)
        {
            if (string.Equals(v3, "1.83", StringComparison.Ordinal) && string.Equals(v4, "1.67", StringComparison.Ordinal))
            {
                return !string.IsNullOrEmpty(skillId) && (skillId[0] == 'B' || skillId[0] == 'S')
                       && skillId.EndsWith("_A01a", StringComparison.Ordinal);
            }
            switch (skillId)
            {
                case "W01_A01a": case "W19_A01a":
                    return string.Equals(v3, "1.52", StringComparison.Ordinal) && string.Equals(v4, "0.64", StringComparison.Ordinal);
                case "W02_A01a": case "W20_A01a":
                    return string.Equals(v3, "1.52", StringComparison.Ordinal) && string.Equals(v4, "0.65", StringComparison.Ordinal);
                case "W01_A01b": case "W19_A01b":
                    return string.Equals(v3, "2.32", StringComparison.Ordinal) && string.Equals(v4, "1.63", StringComparison.Ordinal);
                case "W02_A01b": case "W20_A01b":
                    return string.Equals(v3, "2.33", StringComparison.Ordinal) && string.Equals(v4, "1.65", StringComparison.Ordinal);
                case "W08_A01b":   // v3 冻结侧仍是 A11 折算前 1.89（现源 2.19 经本批再削到 0.80）
                    return string.Equals(v3, "1.89", StringComparison.Ordinal) && string.Equals(v4, "0.80", StringComparison.Ordinal);
                case "W07_A03b":
                    return string.Equals(v3, "1.936", StringComparison.Ordinal) && string.Equals(v4, "1.04", StringComparison.Ordinal);
                case "W08_A01a":   // v3 冻结侧 2.79（现源 3.09 → 1.61）
                    return string.Equals(v3, "2.79", StringComparison.Ordinal) && string.Equals(v4, "1.61", StringComparison.Ordinal);
                case "W07_A03a":
                    return string.Equals(v3, "2.71", StringComparison.Ordinal) && string.Equals(v4, "1.74", StringComparison.Ordinal);
                case "W08_A04a":
                    return string.Equals(v3, "2.74", StringComparison.Ordinal) && string.Equals(v4, "1.94", StringComparison.Ordinal);
                case "W07_A01a":
                    return string.Equals(v3, "1.24", StringComparison.Ordinal) && string.Equals(v4, "0.21", StringComparison.Ordinal);
            }
            return false;
        }

        // [规格同步 · 2026-12-25 组合拳批] 六个路径锁按实跑同步：Targeting.Radius 2→15｜
        // Empower.AttackPayload.Params{scale} 51→107｜Params{value} 1→2｜Payloads[].Duration 7→16｜
        // RawParams{duration} 6→15｜RawParams.Raw 17→402。
        // ================================================================ 逐路径行数锁（实跑定案值）

        private static readonly KeyValuePair<string, int>[] PathRowLocks =
        {
            new KeyValuePair<string, int>("plan.Targeting.Kind", 53),
            new KeyValuePair<string, int>("plan.Targeting.CreatureFilter", 53),
            // 41 → 45（片 B6-a：W18_A01a/b + W01_A06a/W19_A06a 的 Kind 由 ReactiveWindow 变作者载体 Instant）
            // 41 → 47（片 B6-a 41→45；B5a：W01/W19 的 Kind 由 ChannelHold 变 Projectile）
            // 47 → 48（荆棘领域改开关型：W12_A09a Instant → PersistentZone）
            new KeyValuePair<string, int>("plan.Delivery.Kind", 48),
            // 41 → 43（B5a：W01/W19 引导×投射物的 tick 0→0.5）
            // 43 → 44（荆棘领域改开关型：W12_A09a 进入 zone ⇒ 新增一行 tick 差异）
            new KeyValuePair<string, int>("plan.Delivery.TickInterval", 44),
            // 23 → 27（D21 生命诀 B 方案 F9）：W01_A09b / W19_A09b / W02_A08a / W20_A08a 四条
            // toggle.max_duration 0→10 ⇒ v4 计划 duration=10、v3 归档侧无 delivery duration 键 ⇒ 4 行新增差异
            // （仍落在 InstantToZone 类目：同行有 plan.Delivery.Kind→PersistentZone 签名）
            new KeyValuePair<string, int>("plan.Delivery.Duration", 27),
            new KeyValuePair<string, int>("plan.Delivery.ChannelDuration", 27),
            // B5a 新增：引导×投射物首次带 interval / 环绕绑定（v3 侧位均为 0/False）
            new KeyValuePair<string, int>("plan.Delivery.Interval", 2),
            new KeyValuePair<string, int>("plan.Delivery.GuideOrbit", 2),
            // D22/F10：两条万剑归宗开 charge_release=1 ⇒ v3 冻结件 False / v4 True
            new KeyValuePair<string, int>("plan.Delivery.ChargeRelease", 2),
            // 71 → 73（片 B6-a：W01/W19 旧 raw 与 v3 逐字相同，新增 reactive_window/hit_timing 后才产生差异；
            // W18 两行原先已因 block_stun 退役计入，不重复增加）
            // 74 → 85（[规格同步 · 2026-12-22 位移距离全翻倍]：17 条 dash_move 的投送原文 distance 段全变；
            // 其中 6 行（DistanceModeExplicit）原已因 distance_mode 计入 ⇒ 净增 11 行：74 + 11 = 85）
            new KeyValuePair<string, int>("plan.Delivery.RawParams", 85),
            // [规格同步 · 2026-12-22 位移距离全翻倍] 新增两条路径锁（原为 0 行）：17 条 dash_move 的
            // delivery_params.distance ×2 ⇒ 类型化字段 Distance 与强类型别名 DashDistance 各 17 行出现数值差（v4 = v3 × 2）。
            new KeyValuePair<string, int>("plan.Delivery.Distance", 17),
            new KeyValuePair<string, int>("plan.Delivery.DashDistance", 17),
            // 退役批·R3b：`plan.Delivery.DrainPerSec`（2 行）**下线**（v3 冻结件里的 drain_per_sec 仍由
            // Delivery.RawParams 原文差异登记在 DrainPctConversion 类目里）。
            // 区域跟随恢复批（zone-follow）：`plan.Delivery.FollowCaster` 字段复活，但 10 条恢复行两侧同值 true、
            // W06_A06a 两侧 false ⇒ 不产生路径差异（该类目只剩 Raw/键文本差异 1 行 W06_A06a）。
            // 区域半径对齐 + 跟随施法者（2026-12-21）：9 → 10（W16_A08a 的 self 域半径走 delivery_params.radius ⇒ 0→8）；
            // 同批新增两条路径锁：`plan.Delivery.FollowCaster` 2 行（W12/W16 False→True）、
            // `plan.Targeting.Radius` 2 行 = 既有 W07_A08a（治疗箭 allies_radius 语义重定义 → enemy_circle_self，
            // 0→4）+ 本批 W12_A09a（10→8；W16 是 self 不产生该路径差异）。
            new KeyValuePair<string, int>("plan.Delivery.Radius", 10),
            new KeyValuePair<string, int>("plan.Delivery.FollowCaster", 2),
            new KeyValuePair<string, int>("plan.Targeting.Radius", 15),
            // 0 = dash step 速度已由适配器回填（v3 speed=20 不再丢失），任何回升都是瞬移回归。
            // B5a：0 → 2 = W01/W19 引导×投射物的 speed 24（v3 侧无载体 ⇒ 0）；不是瞬移回归，
            // 而是本轮唯一两行**新形态**投射物首次带速，其余位移行仍恒 0（dash step 回填不变量不变）。
            new KeyValuePair<string, int>("plan.Delivery.Speed", 2),
            new KeyValuePair<string, int>("plan.Delivery.BlockStun", 2),
            // 模块组装化批 B5b：这条路径的锁**下线**（B5a 时是 9 行）。枚举成员摘除后，对照组在载入前
            // 已把退役 wire 归一成 none（见 NormalizeRetiredHandlers），两侧 handler 不可能再产生差异；
            // 若将来真有 `plan.SpecialHandler` 漂移，它会被「未登记的字段漂移」straight 红拦下（类目并集外），
            // 不需要这条行数锁也能兜住。
            new KeyValuePair<string, int>("plan.Extras.Toggle", 52),
            new KeyValuePair<string, int>("plan.Extras.Toggle.Enabled", 52),
            new KeyValuePair<string, int>("plan.Extras.Toggle.OffPayloads.Count", 52),
            new KeyValuePair<string, int>("plan.Payloads.Count", 3),
            new KeyValuePair<string, int>("plan.Payloads[].Timing", 54),
            new KeyValuePair<string, int>("plan.Payloads[].KnockbackMul", 4),
            new KeyValuePair<string, int>("plan.Payloads[].RawParams{refresh}", 2),
            new KeyValuePair<string, int>("plan.Payloads[].RawParams{knockback}", 1),
            new KeyValuePair<string, int>("plan.Extras.PayloadCurves.Count", 3),
            new KeyValuePair<string, int>("plan.Extras.Empower.WindowCount", 6),
            new KeyValuePair<string, int>("plan.Extras.Empower.WindowType", 8),
            new KeyValuePair<string, int>("plan.Extras.Empower.WindowTime", 2),
            new KeyValuePair<string, int>("plan.Extras.Empower.AttackPayload.Params{interval}", 40),
            // 44 → 80（[规格同步 · 2026-12-22 负分调值]：甲组 36 删 stagger 键 ⇒ Params.Count 3→2 各 +1 行，44 + 36 = 80）
            new KeyValuePair<string, int>("plan.Extras.Empower.AttackPayload.Params.Count", 80),
            // 1 → 3（legacy 退役批·R1b：W08_A01a 2.79→3.09 / W08_A01b 1.89→2.19 的 flat→scale 折算）
            // 3 → 51（[规格同步 · 2026-12-22 负分调值]：甲组 36 + 乙组 12 行新进 scale 位移；另 2 行 W08_A01a/b
            // 原已在册、只是目标值从 3.09/2.19 再削到 1.61/0.80 ⇒ 3 + 36 + 12 = 51）
            new KeyValuePair<string, int>("plan.Extras.Empower.AttackPayload.Params{scale}", 107),
            // 甲组 36 删 stagger 键（[规格同步 · 2026-12-22 负分调值] 新增路径锁，原 0 行）
            new KeyValuePair<string, int>("plan.Extras.Empower.AttackPayload.Params{stagger}", 36),
            new KeyValuePair<string, int>("plan.Extras.Empower.AttackPayload.Params{value}", 2),
            // [规格同步 · 2026-12-24 槽位重排] 新增路径锁（原 0 行）：114 条高环非伤害主动的 plan.Slot（旧槽 → 新槽）。
            new KeyValuePair<string, int>("plan.Slot", 114),
            // [规格同步 · 2026-12-24 槽位重排] 新增三条路径锁（实跑）：剑心诀 2 条（W01_A08b / W19_A08b）的 payload
            // 时长 30→27 令 `plan.Payloads[].Duration` 7 行 / `plan.Payloads[].RawParams{duration}` 6 行 /
            // `plan.Payloads[].RawParams.Raw` 17 行（每一路径都含既有类目差异行：本批各 +2 行 = 两条剑心诀；
            // 逐字签名由 SlotReslot 谓词把住，不会放宽别行）。
            new KeyValuePair<string, int>("plan.Payloads[].Duration", 16),
            new KeyValuePair<string, int>("plan.Payloads[].RawParams{duration}", 15),
            new KeyValuePair<string, int>("plan.Payloads[].RawParams.Raw", 402),
        };

        /// <summary>
        /// 白名单类目表（23 类目 / 172 行；B5b 起 HandlerRetirement 类目下线）。id 集逐条来自实跑（v4 库 + 适配器），不手填。
        /// 计数摘要：toggle 52｜allies_radius 52｜instant→zone 41｜timing 53｜toggle_origin 44｜drain_pct 43｜
        /// dot interval 40｜empower 窗口 8（6/8/2）｜follow_caster 11｜radius 9｜trigger_on_enter 4｜
        /// 区域半径对齐/跟随施法者（2026-12-21）：W12_A09a + W16_A08a 2 行（follow_caster False→True + 半径 8）｜
        /// distance_mode 6｜pattern 5｜inverse 2｜block_stun 2｜weapon_scale 1｜毒刃 1｜
        /// 位移距离翻倍（[规格同步 · 2026-12-22 位移距离全翻倍]）：DashDistanceDoubled 17 行（含 10 条新进差异集）｜
        /// 负分调值（[规格同步 · 2026-12-22 负分调值]）：IntegralRetune 55 行（含 49 条新进差异集）｜
        /// refresh 2｜击退 1｜新增载荷块 3｜drain_per_sec 2｜受击回触发层 4｜
        /// 引导×投射物 2（类目间重叠，并集 172；B5b 起 handler 退役 9 行不再计差异，见 NormalizeRetiredHandlers）。
        /// 【片 4a-2 搬库 2026-12-09】empower 窗口从 20 行降到 8 行：适配器原来用一刀切的 0 缺省读
        /// window_time/window_count，把迁移器「等于缺省就省键」的 12 行（time=5 / count=3）回填成 0 ⇒
        /// 窗口变「不限」。已修（缺省镜像迁移器的 5/3），这 12 行回到定义层等价 ⇒ 活跃同数 394 → 406。
        /// </summary>
        private static readonly GoldenCategory[] Categories =
        {
            // 52 行
            Cat(GoldenKind.ToggleNotRebuilt,
                "toggle 不重建（B15：zone 层接管，防 toggle_unlimited_drain 黄复活）",
                new[] { "W01_A08b", "W01_A09b", "W02_A05a", "W02_A08a", "W03_A01a", "W03_A02a", "W03_A03a",
                    "W03_A06a", "W03_A07a", "W03_A08a", "W04_A02a", "W04_A03a", "W04_A04a", "W04_A09a", "W04_A09c",
                    "W05_A02a", "W05_A03a", "W05_A05a", "W05_A09a", "W05_A09c", "W06_A09a", "W07_A09a", "W11_A03b",
                    "W11_A08b", "W11_A09a", "W12_A02b", "W12_A06b", "W13_A01a", "W13_A04a", "W13_A06b", "W13_A08a",
                    "W13_A09a", "W15_A05b", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a",
                    "W16_A08a", "W18_A02a", "W18_A07b", "W19_A08b", "W19_A09b", "W20_A05a", "W20_A08a", "W21_A01a",
                    "W21_A02a", "W21_A03a", "W21_A06a", "W21_A07a", "W21_A08a"
            }),
            // 52 行
            Cat(GoldenKind.AlliesRadiusRetarget,
                "allies_radius 语义重定义（target 层：allies_radius→enemy_circle_self + Friendly 过滤）",
                new[] { "B01_A09a", "B02_A09a", "B03_A09a", "B04_A09a", "B05_A09a", "B06_A09a", "B07_A09a",
                    "B08_A09a", "B09_A09a", "B10_A09a", "B11_A09a", "B12_A09a", "B13_A09a", "B14_A09a", "B15_A09a",
                    "B16_A09a", "B17_A09a", "B18_A09a", "B19_A09a", "B20_A09a", "B21_A09a", "B22_A09a", "B23_A09a",
                    "B24_A09a", "B25_A09a", "B26_A09a", "B27_A09a", "B28_A09a", "S01_A09a", "S02_A09a", "S03_A09a",
                    "S04_A09a", "S05_A09a", "S06_A09a", "S07_A09a", "S08_A09a", "SHARED_CASTLE", "SHARED_CLEANSE",
                    "W10_A06a", "W10_A07a", "W10_A08a", "W11_A04a", "W11_A05a", "W12_A05a", "W17_A06a", "W17_A08a",
                    "W18_A05a", "W18_A08a", "W22_A06a", "W22_A07a", "W22_A08a", "W22_A10a"
            }),
            // 42 行（原 41 + 荆棘领域改开关型 W12_A09a）
            Cat(GoldenKind.InstantToZone,
                "42 行 instant→zone 投送（delivery 主键/duration/tick_interval）",
                new[] { "W01_A08b", "W01_A09b", "W02_A08a", "W03_A02a", "W03_A06a", "W03_A07a", "W04_A02a",
                    "W04_A04a", "W04_A09a", "W04_A09c", "W05_A02a", "W05_A09a", "W05_A09c", "W06_A09a", "W07_A09a",
                    "W11_A03b", "W11_A08b", "W11_A09a", "W12_A02b", "W12_A06b", "W12_A09a", "W13_A01a", "W13_A04a", "W13_A06b",
                    "W13_A08a", "W13_A09a", "W15_A05b", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a",
                    "W16_A07a", "W16_A08a", "W18_A02a", "W18_A07b", "W19_A08b", "W19_A09b", "W20_A08a", "W21_A02a",
                    "W21_A06a", "W21_A07a"
            }),
            // 54 行（53 + 荆棘领域改开关型 W12_A09a：payload timing 显式 on_cast）
            Cat(GoldenKind.PayloadTimingExplicit,
                "payload timing 显式化（A6-R 保 on_cast 一次 / B-new-1 缺键态）",
                new[] { "W01_A08b", "W01_A09b", "W02_A08a", "W03_A02a", "W03_A06a", "W03_A07a", "W04_A02a",
                    "W04_A04a", "W04_A09a", "W04_A09c", "W05_A02a", "W05_A03a", "W05_A09a", "W05_A09c",
                    "W06_A09a", "W07_A02a", "W07_A07a", "W07_A09a", "W10_A02a", "W10_A03a", "W10_A04a",
                    "W10_A05a", "W10_A05b", "W10_A05c", "W10_A05d", "W11_A03b", "W11_A08b", "W11_A09a", "W12_A02b",
                    "W12_A06b", "W12_A09a", "W13_A01a", "W13_A04a", "W13_A06b", "W13_A08a", "W13_A09a", "W15_A05b", "W16_A01a",
                    "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a", "W16_A07a", "W16_A08a", "W18_A01a", "W18_A01b",
                    "W18_A02a", "W18_A07b", "W19_A08b", "W19_A09b", "W20_A08a", "W21_A02a", "W21_A06a", "W21_A07a"
            }),
            // 45 行（44 + 荆棘领域改开关型 W12_A09a 的 toggle_origin="1"）
            Cat(GoldenKind.ToggleOriginKey,
                "toggle_origin 新键（4a-1 迁移给 52 toggle 迁移行埋的隐藏标记）",
                new[] { "W01_A08b", "W01_A09b", "W02_A08a", "W03_A02a", "W03_A06a", "W03_A07a", "W03_A08a",
                    "W04_A02a", "W04_A04a", "W04_A09a", "W04_A09c", "W05_A02a", "W05_A03a", "W05_A09a", "W05_A09c",
                    "W06_A09a", "W07_A09a", "W11_A03b", "W11_A08b", "W11_A09a", "W12_A02b", "W12_A06b", "W12_A09a", "W13_A01a",
                    "W13_A04a", "W13_A06b", "W13_A08a", "W13_A09a", "W15_A05b", "W16_A01a", "W16_A03a", "W16_A04a",
                    "W16_A05a", "W16_A06a", "W16_A07a", "W16_A08a", "W18_A02a", "W18_A07b", "W19_A08b", "W19_A09b",
                    "W20_A08a", "W21_A02a", "W21_A06a", "W21_A07a", "W21_A08a"
            }),
            // [规格同步 · 2026-12-26 恢复持续扣魂] 尘拍板恢复组合拳 Step1 清掉的 41 条 drain ⇒ 本类目回满 43 行。
            Cat(GoldenKind.DrainPctConversion,
                "drain_*_pct 折算（B8 消费在 4c-1；v3 的 drain_per_sec 折算成每秒 pct）",
                new[] { "W01_A05a", "W01_A08b", "W01_A09b", "W02_A08a", "W03_A02a", "W03_A06a", "W03_A07a",
                    "W03_A08a", "W04_A04a", "W04_A09a", "W04_A09c", "W05_A02a", "W05_A03a", "W05_A09a", "W05_A09c",
                    "W11_A03b", "W11_A08b", "W11_A09a", "W12_A02b", "W12_A06b", "W13_A01a", "W13_A04a", "W13_A06b",
                    "W13_A08a", "W13_A09a", "W15_A05b", "W16_A01a", "W16_A03a", "W16_A04a", "W16_A05a", "W16_A06a",
                    "W16_A07a", "W16_A08a", "W18_A02a", "W18_A07b", "W19_A05a", "W19_A08b", "W19_A09b", "W20_A08a",
                    "W21_A02a", "W21_A06a", "W21_A07a", "W21_A08a"
            }),
            // 40 行
            Cat(GoldenKind.DotIntervalKey,
                "dot interval 键删（dot 统一走 scale，Q15；缺省 1 不落键）",
                new[] { "B01_A07a", "B02_A07a", "B03_A07a", "B04_A07a", "B05_A07a", "B06_A07a", "B07_A07a",
                    "B08_A07a", "B09_A07a", "B10_A07a", "B11_A07a", "B12_A07a", "B13_A07a", "B14_A07a", "B15_A07a",
                    "B16_A07a", "B17_A07a", "B18_A07a", "B19_A07a", "B20_A07a", "B21_A07a", "B22_A07a", "B23_A07a",
                    "B24_A07a", "B25_A07a", "B26_A07a", "B27_A07a", "B28_A07a", "S01_A07a", "S02_A07a", "S03_A07a",
                    "S04_A07a", "S05_A07a", "S06_A07a", "S07_A07a", "S08_A07a", "W02_A05a", "W02_A05b", "W20_A05a",
                    "W20_A05b"
            }),
            // 8 行（原 20 行：其中 12 行的「缺省值省键」已由适配器缺省修正回归等价，不再计入差异）
            Cat(GoldenKind.EmpowerWindowNormalize,
                "empower 窗口归一（Q12：v3 缺省 either/0 → v4 显式 time/count）",
                new[] { "W02_A05a", "W03_A01a", "W03_A03a", "W04_A03a", "W05_A05a",
                    "W20_A05a", "W21_A01a", "W21_A03a"
            }),
            // 1 行（区域跟随恢复批 zone-follow：原 11 行里 10 条恢复行两侧 follow_caster 同为 1 不再差异；
            // 仅剩 W06_A06a：v3 冻结件显式 "0" vs v4 缺键）
            Cat(GoldenKind.FollowCasterDefaultOmitted,
                "follow_caster 默认省略（v3 冻结件显式 \"0\" 键 vs v4 缺键 = 「关 = 删键」口径，仅 W06_A06a）",
                new[] { "W06_A06a"
            }),
            // 9 行
            Cat(GoldenKind.RadiusToTargetParams,
                "radius 归属 target_params（v4 单归宿 zone.radius → v3 target_params.radius）",
                new[] { "W07_A02a", "W10_A02a", "W10_A03a", "W10_A04a", "W10_A05a", "W10_A05b", "W10_A05c",
                    "W10_A05d", "W11_A04a"
            }),
            // 2 行（区域半径对齐 + 跟随施法者，2026-12-21 尘拍板：荆棘领域 W12_A09a / 工坊领域 W16_A08a）
            Cat(GoldenKind.ZoneRadiusFollowAlign,
                "区域半径对齐 + 跟随施法者（两条 damage_redirect 开关域 zone.radius=8 / follow_caster=\"1\"）",
                new[] { "W12_A09a", "W16_A08a"
            }),
            // 4 行
            Cat(GoldenKind.TriggerOnEnterDefault,
                "trigger_on_enter 缺省省略（v3 显式 0 键 → v4 省键，语义同为非陷阱）",
                new[] { "W01_A05a", "W03_A08a", "W19_A05a", "W21_A08a"
            }),
            // 6 行
            Cat(GoldenKind.DistanceModeExplicit,
                "distance_mode 显式化（v4 dash 块显式 fixed，v3 靠缺省）",
                new[] { "SHARED_CASTLE", "W04_A01a", "W04_A05a", "W05_A04a", "W06_A01a", "W18_A08a"
            }),
            // 17 行（[规格同步 · 2026-12-22 位移距离全翻倍]）：官方内置库 17 条 dash_move 的 distance ×2。
            // 每条 3 个差异项（plan.Delivery.Distance / plan.Delivery.DashDistance / 投送原文 RawParams 的 distance 段）。
            // 其中 10 条为新进差异集（原计划级完全一致）；7 条原已在差异集：
            //   DistanceModeExplicit 6 条（SHARED_CASTLE / W04_A01a / W04_A05a / W05_A04a / W06_A01a / W18_A08a，
            //   它们的 RawParams 另加了 distance_mode=fixed）+ W12_A03a（PayloadRefreshKeyRemoved）。
            Cat(GoldenKind.DashDistanceDoubled,
                "位移距离翻倍（17 条 dash_move 的 delivery_params.distance ×2）",
                new[] { "W01_A04a", "W02_A04a", "W04_A01a", "W04_A05a", "W05_A04a", "W06_A01a", "W06_A05a",
                    "SHARED_BLINK", "W11_A02a", "W12_A03a", "W13_A02a", "W15_A04a", "W18_A04a", "W18_A08a",
                    "SHARED_CASTLE", "W19_A04a", "W20_A04a"
            }),
            // 5 行
            Cat(GoldenKind.ProjectilePatternDefault,
                "projectile pattern 缺省（linear 是 v3 缺省，v4 省键）",
                new[] { "W04_A06a", "W10_A01a", "W10_A01b", "W10_A01c", "W10_A01d"
            }),
            // 2 行
            Cat(GoldenKind.InverseTargetScaleRemoved,
                "inverse_target_scale 删（Q19 乙：反比缩放恒 1.0）",
                new[] { "W01_A02a", "W19_A02a"
            }),
            // 2 行
            Cat(GoldenKind.BlockStunToPayload,
                "block_stun → 显式 stun 载荷（delivery_params 键退役，改 apply_debuff stat=stun）",
                new[] { "W18_A01a", "W18_A01b"
            }),
            // 1 行
            Cat(GoldenKind.WeaponScaleDefault,
                "weapon_scale 缺省（v3 显式 1，v4 省键）",
                new[] { "W04_A06a"
            }),
            // 1 行
            Cat(GoldenKind.PoisonBladeDotFold,
                "毒刃 W06_A03a dot 折算（尘拍：scale=0.5 当旋钮）",
                new[] { "W06_A03a"
            }),
            // 2 行
            Cat(GoldenKind.PayloadRefreshKeyRemoved,
                "apply_buff refresh 键删（v4 无 refresh 词）",
                new[] { "W11_A04a", "W12_A03a"
            }),
            // 1 行
            Cat(GoldenKind.KnockbackCorrection,
                "击退修正 W15_A02a（knockback 6→1）",
                new[] { "W15_A02a"
            }),
            // 3 行（片 4a-1R：W05_A02b / W06_A07a 的处决块并入现有 damage 块后零差异；W05_A02a 新建 marker 块保留）
            Cat(GoldenKind.PayloadBlockAdded,
                "新增载荷块（W05_A02a 处决 marker 块 1 行 + stun 载荷 2 行）",
                new[] { "W05_A02a", "W18_A01a", "W18_A01b"
            }),
            // 2 行
            Cat(GoldenKind.DrainPerSecRootKey,
                "drain_per_sec 根键（1 行×5/1 行×5 折算留痕）",
                new[] { "W01_A05a", "W19_A05a"
            }),
            // 4 行（片 B6-a 乙案：W18_A01a/b 只换载体槽；W01_A06a/W19_A06a 另含 counter_attack→damage 折算）
            Cat(GoldenKind.ReactiveCarrierToModifier,
                "受击回触发层（载体槽 reactive_window→作者载体 + 受击修饰键；W01/W19 折算 damage{1,slash}+dmg_scale 2.88）",
                new[] { "W18_A01a", "W18_A01b", "W01_A06a", "W19_A06a"
            }),
            // 9 行（模块组装化批 B5a：源库 9 行删 special_handler；三类 handler：orbit 2 / ally 2 / traversal 5）
            // 模块组装化批 B5b：HandlerRetirement 类目**已下线**——`special_handler` 战斗 4 值的枚举成员被摘除后，
            // 计划级的 `plan.SpecialHandler` 再也表达不出「v3=orbit / v4=None」这种差异（对照组的 9 行在载入前
            // 按墓碑归一成 none，见 NormalizeRetiredHandlers）。handler 退役的证据改由 M2 墓碑专测 / Names6-enum7
            // 词表锁 / B5a 库内普查三处承担，不再靠这条 oracle 类目。
            // 2 行（模块组装化批 B5a：万剑归宗 2 行组装成引导×投射物：载体槽/tick/speed/环绕/投送原文）
            Cat(GoldenKind.ChannelProjectileCarrier,
                "引导×投射物组装（W01/W19：ChannelHold→Projectile 载体 + speed24/interval0.5 tick + guide_orbit）",
                new[] { "W01_A02a", "W19_A02a"
            }),
            // 9 行（legacy 退役批·R1b：A11 三重建 5 行 + §4.5 mark 1 行 + §4.2 payload radius 搬家 3 行；
            // 后三行同时仍属 AlliesRadiusRetarget，W06_A03a 同时仍属 PoisonBladeDotFold——并集不重复计行）：
            //   W03_A05a/W21_A05a 静态 ×1.3（52/26，crowd 双键删）｜W08_A01a/b flat 折算（scale +0.30，flat 删）｜
            //   W07_A08a 瞬时医域（amount 60 / zone_duration 删 / targeting→enemy_circle_self+friendly）｜
            //   W06_A03a mark 键删｜W10_A07a/W22_A06a/SHARED_CLEANSE payload radius 键删（值搬 target_params）。
            Cat(GoldenKind.LegacyRetireRebuild,
                "主动重建值（A11 甲案三处 + §4.5 mark + §4.2 payload radius 搬家）",
                new[] { "W03_A05a", "W06_A03a", "W07_A08a", "W08_A01a", "W08_A01b", "W10_A07a", "W22_A06a",
                    "SHARED_CLEANSE", "W21_A05a"
            }),
            // 55 行（[规格同步 · 2026-12-22 负分调值]）：负分内置技逐条调值（甲组 36 + 乙组 14 + 丙组 5）。
            //   甲组 36（B01~B28_A01a / S01~S08_A01a）：empower.attack_payload scale 1.83→1.67 + 删 stagger "2"
            //     （每行 3 项：Params{scale} / Params{stagger} / Params.Count）；
            //   乙组 14：只动 empower.attack_payload scale（1 项/行；W08_A01a/b 另有 legacy R1b 的 flat/Count 旧项）；
            //   丙组 5：SHARED_CASTLE value 20→8｜W06_A01a scale 4.8→3.75｜W01_A08b·W19_A08b value2 20→18｜
            //           W05_A02b hp_threshold 0.15→0.10（各 3/3/3/3/1 项，逐字签名表 IntegralRetunePayloadEntries）。
            // 其中 49 条原计划级完全一致 ⇒ 新进差异集；6 条原已在其它类目（W01_A08b / W19_A08b / W08_A01a /
            // W08_A01b / SHARED_CASTLE / W06_A01a）只多出本批数值面条目。
            Cat(GoldenKind.IntegralRetune,
                "负分内置技逐条调值（甲组 36 删 stagger+scale 1.83→1.67｜乙组 14 只动 scale｜丙组 5 payload 数值/处决线）",
                IntegralRetuneIds
            ),

            // 516 行（[规格同步 · 2026-12-25 组合拳批] 521；[2026-12-26 conjure_food 修复] −5）：活跃差集里的组合拳改动行。
            // 差异面 = Cd/SpiritCost→1 + 数值路径（payload/empower 的 value/scale/duration/amount/radius 等）+ 原文两处；
            // 结构位（Kind/Timing/Toggle/Targeting/Slot 等）归既有类目，逐字签名不放宽。
            Cat(GoldenKind.ComboBatch,
                "组合拳批（主动 516 行：Step1 cd/cost→1 + Step2 放大主效果；5 条 conjure_food 已恢复原值退出）",
                ComboBatchActiveIds
            ),
            // 114 行（[规格同步 · 2026-12-24 槽位重排]）：高环 7~12 的非伤害主动全部 → 4~6 档
            // （112 条按耗分三等分落 4/5/6 + 剑心诀 2 条直接落 6 档并改 30→27 秒）。
            // 每行差异面：plan.Slot 一条（旧槽 → 新槽）；剑心诀另在 IntegralRetune 类目里逐字签名。
            Cat(GoldenKind.SlotReslot,
                "槽位重排（高环 7~12 非伤害主动 114 条 → 4~6 档；plan.Slot）",
                new[]
                {
                "B01_A09a", "B02_A09a", "B03_A09a", "B04_A09a", "B05_A09a", "B06_A09a", "B07_A09a", "B08_A09a",
                "B09_A09a", "B10_A09a", "B11_A09a", "B12_A09a", "B13_A09a", "B14_A09a", "B15_A09a", "B16_A09a",
                "B17_A09a", "B18_A09a", "B19_A09a", "B20_A09a", "B21_A09a", "B22_A09a", "B23_A09a", "B24_A09a",
                "B25_A09a", "B26_A09a", "B27_A09a", "B28_A09a", "S01_A09a", "S02_A09a", "S03_A09a", "S04_A09a",
                "S05_A09a", "S06_A09a", "S07_A09a", "S08_A09a", "W01_A07a", "W01_A08a", "W01_A08b", "W01_A09a",
                "W01_A09b", "W01_A10a", "W01_A10b", "W02_A07a", "W02_A08a", "W02_A08b", "W02_A09a", "W02_A09b",
                "W02_A10a", "W02_A10b", "W03_A07a", "W03_A07b", "W03_A08a", "W03_A09a", "W03_A09b", "W03_A10a",
                "W03_A10b", "W03_A11a", "W03_A11b", "W04_A07a", "W04_A09a", "W04_A09b", "W04_A09c", "W04_A09d",
                "W05_A07a", "W05_A09a", "W05_A09b", "W05_A09c", "W05_A09d", "W06_A08a", "W06_A09a", "W07_A08a",
                "W07_A09a", "W08_A07a", "W08_A08a", "W08_A09a", "W10_A07a", "W10_A08a", "W11_A07a", "W11_A08a",
                "W11_A08b", "W11_A09a", "W12_A09a", "W13_A07a", "W13_A08a", "W13_A09a", "W15_A07a", "W15_A08a",
                "W15_A09a", "W16_A07a", "W16_A08a", "W16_A10a", "W17_A07a", "W17_A08a", "W17_A09a", "W18_A07a",
                "W18_A07b", "W18_A08a", "W19_A07a", "W19_A08a", "W19_A08b", "W19_A09a", "W19_A09b", "W20_A07a",
                "W20_A08a", "W20_A08b", "W21_A07a", "W21_A07b", "W21_A08a", "W21_A09a", "W21_A09b", "W22_A07a",
                "W22_A08a", "W22_A10a"
                }
            ),
        };
    }
}
