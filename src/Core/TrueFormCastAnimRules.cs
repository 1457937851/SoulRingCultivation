using System;
using System.Collections.Generic;

namespace DouluoDalu
{
    // m15「真身演出协调」轻量版片 1：真身施法 → 克隆体攻击 trigger 的**唯一真源表**（纯 Core，零 Unity）。
    //
    // 要治的病（摸底报告 §1.4）：真身期玩家本体模型被 HidePlayerVisuals 藏起来，观感全由克隆体承担；
    // 而克隆体的攻击动作今天只有一条通路 —— DdTrueFormAnimDriver.Update 在「源玩家进入 attack 状态」的
    // 上升沿**随机轮换**打一个候选 trigger（BeastTrueFormAnim.cs 的 _validAttackTriggers）。
    // 于是「吐息放成爪击」「毒刺完全不动」两种脱节同时存在：动作与技能语义没有任何对应关系。
    //
    // 本表把「哪个技能该播哪个原版攻击动作」写成一张静态映射（唯一真源）：
    //   键 = soulId + "|" + key，key 取 TrueBodyInputRules 里**既有**的 SkillId（左/右键/槽的 CSV 行）
    //        或 MechanicKey（机制位）——零新枚举、零 CSV、零 cfg、零 RPC、零 ZDO。
    //   值 = trigger 候选数组（按序试，命中即打；全不命中 = 静默回落现有轮换）。
    //
    // 红线（尘四裁决，2026-12-04）：
    //   ① trigger 名与锁窗秒数**只**进本文件常量（不进 CSV anim_spec、不进 docs §三 玩家基线白名单）；
    //   ② 不恢复 CharacterAnimEvent（PrepareClone 一字不改）—— 本表只是「给克隆体 Animator 递一串 SetTrigger」，
    //      伤害仍走武魂管线 SkillPrimitiveRunner.Execute，动画长短不影响结算（原版靠动画事件结算那条链不复刻）；
    //   ③ 无对应 trigger 的技能回落现有轮换（Q4=a），绝不编造「最接近的招」；
    //   ④ 锁窗时长 = 运行时动画长度（在 src/TrueFormCastRuntime.cs 里读 Animator state.length），
    //      本文件只提供「读不到/读数判废时的回落固定值」与「读数有效性判据」两条收口（K5 三道防护的判据单源）。
    //
    // 覆盖范围（尘裁决 Q1=a）：先 8 只 Boss（S01~S08）；兽 22 只本波不铺（表结构按 soulId 键天然支持后续逐行补）。
    //
    // 取证（E:/tools/dd-backlog/boss-trueanim-trigger-inventory.md，2026-12-03 端内 dd_trueanim 实测）：
    //   下表每个 trigger 名都必须是该 Boss 克隆体 Animator 上**真实存在**的 Trigger 参数
    //   （测试 TrueFormCastAnimRulesTests 用同一份实测名单做交叉锁，禁凭推导名乱填）。
    //   三条实测要点直接影响本表写法：
    //   · randAnim≥2 的裸名**不存在**（S02 stomp → stomp0/stomp1、S03 punch → punch0/punch1）⇒ 必须写编号名；
    //     编号语义的权威出处：原版反编译 Attack.cs:423-426（`m_attackRandomAnimations >= 2` →
    //     `SetTrigger(m_attackAnimation + Random.Range(0, n))`，0-based）；
    //   · S06 slash 是 **1-based**（attack_slash1..4；attack_slash0 不存在）⇒ 全用 slash1~slash4 全集，
    //     比原版触发域（武器 roll 0..3，其中 slash0 打在不存在参数上=原版自身怪癖）多一个 slash4，
    //     但观感完整、且四个都是真实参数；
    //   · S05 taunt / S07 taunt 是真实 Trigger 但被驱动攻击白名单刻意排除（非攻击动作语义）——
    //     演出层走 TryTestTrigger 通道可直打，故本表可以显式登记（S05_A07 / S07_obstacle）。
    //   实测来源逐 Boss：S01/S02/S03/S05/S06/S07 = boss-trueanim-trigger-inventory.md §一（`dd_trueanim` 原文）；
    //   S04 = m7-08-verify.txt:83（`attack=5 [attack_bite, attack_claw_left, attack_claw_right,
    //   attack_iceball, attack_breath]`）；S08 = `frozenking-forensics.md` §gap-2（P3 克隆体 18 个 Trigger / 攻击白名单 14 个实测，
    //   m16 立项时重新采集；旧「JotunWarrior probe 结论」已随对象更换整体退役）。
    public static class TrueFormCastAnimRules
    {
        // ============================================================================================
        // 锁窗数值（Q2=B：运行时读动画长度；以下三个只是「读不到/识别失败」的回落值）
        // 分档依据 = 操作手感量级，与 TrueBodyInputRules 的左/左右键 CD 同源判断：
        //   左键普攻（0.9s CD）的快招 → 0.45s；右键重击（3.0s CD）的重招 → 0.75s；机制/槽技（演出型）→ 0.9s。
        // ============================================================================================

        /// <summary>左键普攻回落锁窗秒数（读不到动画长度时使用）。</summary>
        public const float LeftFallbackSeconds = 0.45f;

        /// <summary>右键重击回落锁窗秒数。</summary>
        public const float HeavyFallbackSeconds = 0.75f;

        /// <summary>槽位机制/演出技回落锁窗秒数。</summary>
        public const float MechanicFallbackSeconds = 0.9f;

        /// <summary>
        /// 锁窗可信上限（K5/P10 甲，2026-12-18；**B23 阈值修复 2026-12-18·口径卡 §45：8.0f→10.0f**）：
        /// 演出锁锁窗时长＝实测动画长度（`AnimatorStateInfo.length`，已折算状态自带速度倍率、并被 Animator.speed 除）。
        /// 取值 10.0s = 覆盖「最长有效墙钟时长」的保守上界：最长 clip 6.333s（B27 attack_back_slam）÷ 最小状态倍率 0.7
        /// ≈ 9.05s（现役招最坏实测 B23 attack_breath：clip 6.0 ÷ 状态 0.7 = 8.571s），＋余量 ≈0.95s。
        /// 旧值 8.0s 只按 clip 最长 6.333s 推、未计状态倍率 ⇒ 吐息 8.571 &gt; 8.0 恒判废回落（B11 端内暴露，口径卡 §44.3）。
        /// <b>超过本上限的读数一律判废走回落（见 <see cref="ResolveLockSeconds(float,float,float,out int)"/>），
        /// 不再「钳到上限仍按上限锁」</b>——速度=0 时 length 会爆成 15277s，钳到上限仍是事故（口径卡 §10.3）。
        /// </summary>
        public const float MaxLockSeconds = 10.0f;

        /// <summary>锁窗硬下限：读数异常偏小（如过渡期读到 0.02s 的空状态）时不至于锁成 0。</summary>
        public const float MinLockSeconds = 0.05f;

        /// <summary>
        /// 测量帧动画器速度有效下限（K5 防护①，阻断级）：测量帧同时读 Animator.speed，
        /// <c>speed ≤ 本值</c>（含 NaN/Inf）⇒ 整次测量作废走回落，**不是钳**。
        /// 依据（口径卡 §10.3 端内实测）：AnimatorStateInfo.length 会被 Animator.speed 除——
        /// speed=1.00 → len 1.53；speed=2.00 → len 0.76；<b>speed=0.00 → len 15277.78</b>（≈4.24 小时）。
        /// 玩家重击期间动画器 speed 会短暂为 0（实测约 0.13s），故速度门不是理论值。
        /// </summary>
        public const float MinTrustedAnimatorSpeed = 0.05f;

        /// <summary>
        /// 轮换抑制窗长度（显式施法 trigger 打出后，驱动在此期间**不得**再打轮换 trigger，防同帧双打）。
        /// <b>B4/P10 起与 <see cref="MaxLockSeconds"/> 解耦成独立常量，仍固定 1.5f</b>——
        /// 锁窗上限（8.0s 起，B23 后 10.0s）只服务「演出锁时长＝实测动画长度」，抑制窗是「防同帧双打」的短窗，
        /// 若继续写 <c>= MaxLockSeconds</c> 会让轮换抑制窗跟着变成上限秒数（错）。
        /// **运行时实际抑制截止 = min(本值, 本次锁窗秒数)**，入口 <see cref="ResolveRotationSuppressSeconds"/>（禁宿主自乘系数）。
        /// </summary>
        public const float RotationSuppressSeconds = 1.5f;

        // ============================================================================================
        // 锁窗质量三态（探针 castsrc= 用）：区分「实测可用」「实测超上限被钳」「读数不可用回落」，
        // 之前宿主把后两者写在同一个 bool 里，会出现「被钳到 1.5s 却报 fallback」的谎报（三审 G5/S2）。
        // 用整数常量而非新枚举：与仓内「零新枚举」红线一致（结构体取值 + 名称纯函数）。
        // ============================================================================================

        /// <summary>锁窗质量：用了实测动画长度，未触任何钳制。</summary>
        public const int LockQualityRuntime = 0;

        /// <summary>
        /// 锁窗质量：实测值超硬上限、曾被钳到 <see cref="MaxLockSeconds"/>（历史口径）。
        /// <b>B4/K5 防护②起 <see cref="ResolveLockSeconds(float,float,float,out int)"/> 不再产出本档</b>——
        /// 超上限判坏值走 <see cref="LockQualityFallback"/>（15277 钳到上限仍是事故）；
        /// 常量与名称仅保留供旧探针口径兼容。
        /// </summary>
        public const int LockQualityClamped = 1;

        /// <summary>锁窗质量：读数不可用（NaN/Inf/≤0），回落分档固定值。</summary>
        public const int LockQualityFallback = 2;

        // ============================================================================================
        // 映射表（唯一真源）：soulId|key|trigger1,trigger2,...
        //   · 第三段留空 = **明确登记「本技能无对应原版动作」** ⇒ 运行时短路返回，回落现有轮换（Q4=a）；
        //   · 不登记整行 = 同义（未登记也是回落），但两种写法语义不同：登记空行是「已评估过、确实没有」，
        //     不登记是「还没评估」。二者对运行时行为等价，对文档/审察不等价。
        //   · 顺序即候选序（先试第一个，命中即停）。
        // ============================================================================================
        private static readonly string[] Table =
        {
            // ---------- S01 赤血灵鹿（Eikthyr：attack1 / attack2 / attack_stomp / attack_flegs 裸名直存） ----------
            // 左键「雷角冲撞」= 原版 charge 突进（manifest 校正为位移语义）⇒ attack2；
            // 右键「雷鹿奔袭」= 鹿角近战 ⇒ attack1；槽 2「雷域」= 范围震地形态 ⇒ attack_stomp（近似）；
            // 槽 1「雷电齐射」= 原版无雷电弹幕 ⇒ 登记空行（回落轮换）。
            "S01|S01_A02a|attack2",
            "S01|S01_A04a|attack1",
            "S01|S01_A09a|attack_stomp",
            "S01|S01_volley|",

            // ---------- S02 古树长老（gd_king：spawn / scream / shoot / stomp0,stomp1 / punch） ----------
            // 槽 1「召根」= 原版 rootspawn ⇒ spawn；槽 3「根刺投射」= 原版 shoot（25 连发）⇒ shoot；
            // 槽 2「森林领域」= gd_king_scream 姿态 ⇒ scream；右键「根须地刺」= stomp 形态（randAnim=2 ⇒ 编号名）；
            // 左键「缠绕」= 原版无缠绕近战 ⇒ 空行。
            "S02|S02_summon|spawn",
            "S02|S02_volley|shoot",
            "S02|S02_A02a|scream",
            "S02|S02_obstacle|stomp0,stomp1",
            "S02|S02_A06a|",

            // ---------- S03 邪骨恶灵（Bonemass：aoe / punch0,punch1 / spawn） ----------
            // 右键「毒雾」= 原版 bonemass_attack_aoe ⇒ aoe；槽 1/槽 2（软泥/骷髅混合召）= 原版投掷召怪 ⇒ spawn；
            // 左键「骨刺」= punch 形态（randAnim=2 ⇒ 编号名 punch0/punch1）。
            "S03|S03_aoe|aoe",
            "S03|S03_summon|spawn",
            "S03|S03_mixsummon|spawn",
            "S03|S03_A03a|punch0,punch1",

            // ---------- S04 冰霜龙母（Dragon：attack_bite / attack_claw_left / attack_claw_right /
            //                          attack_iceball / attack_breath；attack_taunt 由咆哮轴独占） ----------
            // 左键「翼击」= 双爪；右键「冰龙吐息」= attack_breath；槽 1「冰晶弹幕」= attack_iceball；
            // 槽 2「霜翼俯冲」= attack_bite（近似）；槽 3「冰锥」= CSV 原创，原版无对应 ⇒ 空行。
            // **槽 4「龙吼」(S04_roar) 刻意不入表**：演出已由 BossRoarRuntime 打 attack_taunt（m14 落地），
            // 本表再登记 = 同一次施法两个 SetTrigger 抢状态（双打）。
            "S04|S04_A06a|attack_claw_left,attack_claw_right",
            "S04|S04_A04a|attack_breath",
            "S04|S04_volley|attack_iceball",
            "S04|S04_A08a|attack_bite",
            "S04|S04_obstacle|",

            // ---------- S05 亚格鲁斯（GoblinKing：beam / cast1 / nova / punch / throw / swing_logv / swing_logh；
            //                            taunt 真实存在但被攻击白名单排除，演出层直打可用） ----------
            // 槽 1「火焰新星」= nova；槽 3「火焰光束」= beam；槽 2「陨石新星」= cast1（原版 Meteors 的 anim）；
            // 左键「火焰重击」= nova 形态（近似）；右键「灼烧」= taunt（显式登记）。
            // **两轴分工（与 m14 的音效轴互补，禁重复）**：BossRoarRules.RoarSfxFor(S05|S05_A07) 那条轴只播
            // sfx_goblinking_taunt **音效**、不打动画；本表这条轴只打 taunt **动画**、不播音效 —— 同一次施法
            // 一个出声一个出手，各管一半，不构成双打（BossRoarRuntime.PlaySkillRow 的注释里已是同一口径）。
            "S05|S05_nova|nova",
            "S05|S05_volley|beam",
            "S05|S05_obstacle|cast1",
            "S05|S05_A02a|nova",
            "S05|S05_A08a|taunt",

            // ---------- S06 蜂后（SeekerQueen：attack_teleport / attack_rush / attack_bite / attack_call /
            //                        attack_spit / attack_slash1..4 / attack_pierce） ----------
            // 槽 3「闪烁」= attack_teleport；槽 1「俯冲」= attack_rush；槽 2「召虫」= attack_call；
            // 槽 5「酸液弹幕」= attack_spit（**注意键名**：该机制位在 TrueBodyInputRules 里挂的是
            //   QueenSkillRules.SpitMechanicKey = "S06_volley"，不是 "S06_spit"——按语义名写会打不中；
            //   交叉锁测试 TrueFormCastAnimRulesTests 会先红）；槽 4「穿刺地面」= attack_pierce；
            // 左键「毒刺」= attack_spit（近似）；右键「麻痹」= attack_slash1~4。
            "S06|S06_teleport|attack_teleport",
            "S06|S06_A08a|attack_rush",
            "S06|S06_summon|attack_call",
            "S06|S06_volley|attack_spit",
            "S06|S06_pierce|attack_pierce",
            "S06|S06_A02a|attack_spit",
            "S06|S06_A06a|attack_slash1,attack_slash2,attack_slash3,attack_slash4",

            // ---------- S07 青焰龙王（Fader：attack_Fissure / attack_bite / attack_ClawL / attack_ClawR /
            //                          attack_Spin / attack_flamebreath / attack_roar / attack_WallOfFire；taunt） ----------
            // 右键「青焰吐息」= attack_flamebreath；槽 2「龙尾扫」= attack_Spin；
            // 左键「青焰斩」= 双爪 + 咬（三候选）；槽 1「陨石雨」= taunt（**显式**：原版 Fader_Meteors 的
            //   m_attackAnimation 就是 taunt，攻击白名单拿不到它，必须直打）；
            // 槽 3「陨石天降」（S07_meteor，位移演出=传送落地，原版本体无对应动作）⇒ 空行。
            "S07|S07_A08a|attack_flamebreath",
            "S07|S07_A09a|attack_Spin",
            "S07|S07_A04a|attack_ClawL,attack_ClawR,attack_bite",
            "S07|S07_obstacle|taunt",
            "S07|S07_meteor|",

            // ---------- S08 冰霜之王（m16：对象换 FrozenKing_p3，8 招全部对得上实测 Trigger） ----------
            // 取证（`E:/tools/dd-backlog/frozenking-forensics.md` §gap-2：P3 克隆体 dd_trueanim 实测，attack 白名单 14）：
            //   左键 锁链砸击 = attack_chain_slamL_double；右键 双横扫 = attack_double_sweep；
            //   槽1 旋风 = attack_chain_whirl；槽2 冰刺雨 = attack_spike_rain；槽3 召触手 = **spawn**
            //   （`attack_tendrilspawn` **不存在**，实测确认——写成那个名永远打不中）；槽4 拳震 = attack_punch_aoe；
            //   槽5 乱舞 = attack_chain_flurry；槽6 冲撞 = attack_rush（P1 武器 anim，P3 animator 共享保留）。
            // FrozenKing 全武器 `randAnim = 0` ⇒ **无编号名问题**（不同 S02 stomp0/stomp1 那种坑）。
            "S08|S08_A02a|attack_chain_slamL_double",
            "S08|S08_sweep|attack_double_sweep",
            "S08|S08_whirl|attack_chain_whirl",
            "S08|S08_spikerain|attack_spike_rain",
            "S08|S08_summon|spawn",
            "S08|S08_punch|attack_punch_aoe",
            "S08|S08_flurry|attack_chain_flurry",
            "S08|S08_rush|attack_rush",
        };

        private static readonly Dictionary<string, string[]> s_triggers;

        /// <summary>格式不合法的行数（静态构造时统计；测试用格式锁要求恒为 0）。</summary>
        private static readonly int s_malformedRowCount;

        static TrueFormCastAnimRules()
        {
            s_malformedRowCount = CountMalformedRows(Table);
            s_triggers = BuildTable();
        }

        /// <summary>已登记键集合（"soulId|key" 形式；含登记空行的「已评估无动作」项）。</summary>
        public static IReadOnlyCollection<string> RegisteredKeys
        {
            get { return s_triggers.Keys; }
        }

        /// <summary>原始行（只读留档：测试用它做格式锁与「无重复键」锁）。</summary>
        public static IReadOnlyList<string> Rows
        {
            get { return Table; }
        }

        /// <summary>
        /// 表里是否有格式不合法的行（真 = 有人写错了一个字段，导致该行被构造期丢弃）。
        /// 契约：解析器不许把坏行静默当成「未登记」——测试 TrueFormCastAnimRulesTests 钉住本值为 false。
        /// </summary>
        public static bool HasMalformedRows
        {
            get { return s_malformedRowCount > 0; }
        }

        /// <summary>格式不合法行数（探针/诊断用）。</summary>
        public static int MalformedRowCount
        {
            get { return s_malformedRowCount; }
        }

        /// <summary>组合键（"soulId|key"，Ordinal；CSV id 全大写）。</summary>
        public static string ComposeKey(string soulId, string key)
        {
            return (soulId ?? "") + "|" + (key ?? "");
        }

        /// <summary>
        /// 取该 (灵魂, 技能键) 的 trigger 候选数组（按序试）。未登记 / 登记空行 / 入参为空 → 空数组
        /// （运行时据此**零开销短跑**：不打 trigger、不锁窗、不写日志 = 今天的行为，回落现有轮换）。
        /// 返回的数组是表内实例，只读契约：调用方禁改（改它等于改全局单源）。
        /// </summary>
        public static string[] TriggersFor(string soulId, string key)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(key)) return Array.Empty<string>();
            string[] found;
            return s_triggers.TryGetValue(ComposeKey(soulId, key), out found) ? found : Array.Empty<string>();
        }

        /// <summary>
        /// 该 (灵魂, 技能键) 是否在表里出现过（含登记空行的「已评估无动作」项）。
        /// <b>内部注：本方法供测试/契约使用，无运行时消费点</b>——运行时只走
        /// <see cref="TriggersFor"/>（未登记与登记空行都返回空数组，行为等价），
        /// 因此别拿它当热路径判据，也别以为删掉它会影响行为（它守的是断言面）。
        /// </summary>
        public static bool IsRegistered(string soulId, string key)
        {
            if (string.IsNullOrEmpty(soulId) || string.IsNullOrEmpty(key)) return false;
            return s_triggers.ContainsKey(ComposeKey(soulId, key));
        }

        /// <summary>
        /// 锁窗秒数结算（Q2=B）：<paramref name="measuredSeconds"/> = 运行时从克隆体 Animator 读到的
        /// 当前状态动画长度；读不到 / NaN / Inf / ≤0 / 超上限 一律回落 <paramref name="fallbackSeconds"/>（分档固定值），
        /// 最后统一钳到 [MinLockSeconds, MaxLockSeconds]。
        /// 本重载不携带动画器速度 ⇒ 按速度可信（1.0f）处理（既有调用点/旧测试口径兼容）。
        /// </summary>
        public static float ResolveLockSeconds(float measuredSeconds, float fallbackSeconds)
        {
            int unused;
            return ResolveLockSeconds(measuredSeconds, fallbackSeconds, 1f, out unused);
        }

        /// <summary>
        /// 同上，并返回**锁窗质量**（<see cref="LockQualityRuntime"/> / <see cref="LockQualityFallback"/>）。
        /// 为什么下沉到 Core（三审中低-5）：宿主原先自己写「读数是否 sane」与「是否超上限」两个判断，
        /// 等于把判废逻辑写了两份；现在宿主只转述本函数的结论（探针 castsrc= 直接取质量名）。
        /// 本重载不携带动画器速度 ⇒ 按速度可信（1.0f）处理。
        /// </summary>
        public static float ResolveLockSeconds(float measuredSeconds, float fallbackSeconds, out int quality)
        {
            return ResolveLockSeconds(measuredSeconds, fallbackSeconds, 1f, out quality);
        }

        /// <summary>
        /// <b>K5 三道防护的判据单源（阻断级）</b>：锁窗秒数结算＋速度门＋坏值门。
        /// <list type="number">
        /// <item><b>防护①速度有效性门</b>：<paramref name="animatorSpeed"/> = 测量那一帧 clone Animator.speed，
        /// <c>speed ≤ <see cref="MinTrustedAnimatorSpeed"/></c>（含 NaN/Inf）⇒ <b>整次测量作废走回落</b>（不是钳）；</item>
        /// <item><b>防护②坏值门</b>：<paramref name="measuredSeconds"/> 读不到/NaN/Inf/≤0 <b>或 &gt; <see cref="MaxLockSeconds"/></b>
        /// ⇒ 判 <see cref="LockQualityFallback"/> 走回落（<b>不再判 Clamped 钳到上限</b>——钳到上限对 15277s 毫无保命意义）；</item>
        /// <item>其余 ⇒ <see cref="LockQualityRuntime"/>，取实测长度并钳到 [MinLockSeconds, MaxLockSeconds]。</item>
        /// </list>
        /// 有效性判定全在 Core，宿主（TrueFormCastRuntime.OnAnimLengthMeasured）禁自判。
        /// </summary>
        public static float ResolveLockSeconds(float measuredSeconds, float fallbackSeconds, float animatorSpeed, out int quality)
        {
            bool speedTrusted = !float.IsNaN(animatorSpeed) && !float.IsInfinity(animatorSpeed)
                && animatorSpeed > MinTrustedAnimatorSpeed;
            float value = measuredSeconds;
            bool readingUsable = !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
            if (!speedTrusted || !readingUsable || value > MaxLockSeconds)
            {
                quality = LockQualityFallback;
                value = SanitizeFallback(fallbackSeconds);
                // 回落值本身也可能超上限/低于下限（SanitizeFallback 已钳），此时仍算 fallback（读数不可用/判废）
            }
            else
            {
                quality = LockQualityRuntime;
            }
            if (value > MaxLockSeconds) value = MaxLockSeconds;
            if (value < MinLockSeconds) value = MinLockSeconds;
            return value;
        }

        /// <summary>
        /// <b>K5 防护③（六安全阀判据单源）</b>：死亡 / 受击硬直 / 传送 / 过场 / 真身不在（到期或已收身）
        /// 任一成立 ⇒ 立刻强制解锁（调用方同时清输入缓冲：<c>MonsterAttackComboRules.OnActionInterrupted</c>）。
        /// 判据全在 Core、宿主只传布尔；「退真身/切魂/退世界」走 <c>TrueBodyInput.Reset()</c> 既有清点。
        /// 宿主以 <c>player.IsDead()/IsStaggering()/IsTeleporting()/InCutscene()</c> 与自身 <c>IsActive</c> 供值。
        /// </summary>
        public static bool ShouldForceReleaseCastLock(bool dead, bool staggering, bool teleporting, bool cutscene, bool trueBodyActive)
        {
            return dead || staggering || teleporting || cutscene || !trueBodyActive;
        }

        /// <summary>锁窗质量名（探针 castsrc= 用，禁宿主自造字符串）。</summary>
        public static string LockQualityName(int quality)
        {
            if (quality == LockQualityClamped) return "clamped";
            if (quality == LockQualityFallback) return "fallback";
            return "runtime";
        }

        /// <summary>
        /// 轮换抑制窗秒数 = min(<see cref="RotationSuppressSeconds"/>, 本次锁窗秒数)。
        /// 为什么不是固定值（三审中低-4 + 中低-3）：锁窗现在跟真实动画长度走，短动画（如普攻 0.3s）
        /// 施法后仍按 1.5s 抑制轮换会留下「1.5s 内放空行键完全无动作」的死区。
        /// 入参非法（NaN/Inf/≤0）→ 退化为 <see cref="RotationSuppressSeconds"/>（宁长不短，防双打优先）。
        /// </summary>
        public static float ResolveRotationSuppressSeconds(float lockSeconds)
        {
            if (float.IsNaN(lockSeconds) || float.IsInfinity(lockSeconds) || lockSeconds <= 0f) return RotationSuppressSeconds;
            return lockSeconds < RotationSuppressSeconds ? lockSeconds : RotationSuppressSeconds;
        }

        /// <summary>回落固定值自身的净化：非法（NaN/Inf/≤0）→ 机制档默认值；超上限 → 上限。</summary>
        public static float SanitizeFallback(float fallbackSeconds)
        {
            float value = fallbackSeconds;
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) value = MechanicFallbackSeconds;
            if (value > MaxLockSeconds) value = MaxLockSeconds;
            if (value < MinLockSeconds) value = MinLockSeconds;
            return value;
        }

        /// <summary>
        /// 按**键位**取回落锁窗秒数（左键 0.45 / 右键 0.75 / 其余=槽技·机制 0.9）。
        /// 判据单源放在这里、由宿主传两个布尔（TrueBodyInput 的键是私有负键 -1/-2，Core 不认那个编码），
        /// 运行时禁再写一份秒数字面量。
        /// </summary>
        public static float FallbackSecondsForAction(bool isLeftButton, bool isHeavyButton)
        {
            if (isLeftButton) return LeftFallbackSeconds;
            if (isHeavyButton) return HeavyFallbackSeconds;
            return MechanicFallbackSeconds;
        }

        /// <summary>
        /// 单行格式判定（构造期与测试共用同一判据，禁两处各写）：
        /// 恰好三段（soulId|key|triggers）、soulId 与 key 非空、key 以 "soulId_" 开头、trigger 段每项非空。
        /// </summary>
        public static bool IsRowWellFormed(string row)
        {
            if (string.IsNullOrEmpty(row)) return false;
            string[] parts = row.Split('|');
            if (parts.Length != 3) return false;
            string soulId = parts[0].Trim();
            string key = parts[1].Trim();
            if (soulId.Length == 0 || key.Length == 0) return false;
            if (!key.StartsWith(soulId + "_", StringComparison.Ordinal)) return false;
            string triggerField = parts[2].Trim();
            if (triggerField.Length == 0) return true; // 登记空行 = 「已评估，无对应动作」
            string[] triggers = triggerField.Split(',');
            for (int i = 0; i < triggers.Length; i++)
            {
                string t = triggers[i].Trim();
                if (t.Length == 0) return false;
            }
            return true;
        }

        private static int CountMalformedRows(string[] rows)
        {
            if (rows == null) return 0;
            int bad = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                if (!IsRowWellFormed(rows[i])) bad++;
            }
            return bad;
        }

        private static Dictionary<string, string[]> BuildTable()
        {
            var table = new Dictionary<string, string[]>(Table.Length, StringComparer.Ordinal);
            for (int i = 0; i < Table.Length; i++)
            {
                string row = Table[i];
                if (!IsRowWellFormed(row)) continue; // 坏行丢弃（数量由 HasMalformedRows 暴露、测试钉 0，绝不静默）
                string[] parts = row.Split('|');
                string soulId = parts[0].Trim();
                string key = parts[1].Trim();
                string triggerField = parts[2].Trim();
                string[] triggers;
                if (triggerField.Length == 0)
                {
                    triggers = Array.Empty<string>();
                }
                else
                {
                    string[] raw = triggerField.Split(',');
                    triggers = new string[raw.Length];
                    for (int t = 0; t < raw.Length; t++) triggers[t] = raw[t].Trim();
                }
                // 重复键 = 后行覆盖前行（静默）⇒ 由测试「无重复键」锁死，构造期不做二次判断。
                table[ComposeKey(soulId, key)] = triggers;
            }
            return table;
        }
    }
}
