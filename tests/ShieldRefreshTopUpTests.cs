using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // C 波 · C2（持续补盾 / 精神屏障）· 验证测试
    //
    // 规格：`c-wave-spec.md` §2（R2 修订稿）。裁决 = **不新建「补盾运行时」**：用 `persistent_zone`
    // 自跟随 + 每秒重跑全量载荷（`DdPersistentZone.PulseAll`）+ `apply_buff:stat=shield_hp` 的
    // `refresh` 刷新语义，把「被打掉多少补多少」表达成**既有数据的组合**（零新机制、零新键）。
    //
    // 本片交付 3 组用例，都是**离线可证**的那部分：
    //   A 组（形态锁）：随包 `W11_A04a` 改型后的真实数据 —— 能整份载入、能编译成计划、键在位、
    //                  参数落在规格值上、单条 lint 零红、**禁忌锁**（禁写 `immune_window`）。
    //   B 组（语义锁）：账本层 `refresh` 的补盾语义（满盾不膨胀 / 打掉多少补多少 / 吃空重建 /
    //                  收顶 / 让路其它来源），以及**为什么必须禁免疫窗口**的可执行反证。
    //   C 组（源码锁）：执行器把 `refresh` 参数递到护盾挂账、域 tick 走唯一的全量脉冲入口、
    //                  免疫窗口闩在施加之前 —— 三处一旦漂移，A/B 的结论就不再对运行时成立。
    //
    // 端内验收（W11 开屏障 → 怪连打 → 护盾条回填节奏 / 圆环视觉 A1）归 W4 串行批，不在此自证。
    // ============================================================================================
    public sealed class ShieldRefreshTopUpTests
    {
        private const string SkillId = "W11_A04a";

        // 规格 §2.3 sketch 的初值（duration/radius/tick 三值；数值定档批可调，届时同批改这里与断言）
        private const float ExpectedRadius = 2f;
        private const float ExpectedDuration = 12f;
        private const float ExpectedTickInterval = 1f;
        private const float ExpectedShield = 60f;
        // [规格同步 · 2026-12-25 组合拳批] 随包 W11_A04a 的 shield_hp 值由 60→120（Step2 翻倍）；
        // B 组账本语义用 ExpectedShield=60 作任意测试值保持不变，只有「随包定义锁」改看 ShippedShieldValue。
        private const float ShippedShieldValue = 120f;

        // ============================================================================================
        // A 组：随包定义形态锁（8 例）
        // ============================================================================================

        [Fact]
        public void Builtin_W11A04a_CompilesAsPersistentZone()
        {
            SkillDefV3 def = BuiltinDef();
            SkillPrimitivePlan plan = Compile(def);

            // 改型核心：一次性上盾 → 自跟随持续域
            Assert.Equal(SkillDelivery.PersistentZone, plan.Delivery.Kind);
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            // 逐字锁：形状不得回退成 instant（回归即红）
            Assert.NotEqual(SkillDelivery.Instant, def.Delivery);
        }

        [Fact]
        public void Builtin_W11A04a_DeliveryShape_FollowsCasterWithOneSecondTick()
        {
            SkillDefV3 def = BuiltinDef();
            SkillPrimitivePlan plan = Compile(def);

            // 键在位（**不依赖缺省**：tick_interval 缺席时计划 TickInterval 会回落成 0，
            // 运行时再兜 1s —— 那样「每秒补盾」就只剩运行时兜底，数据层看不出来，故逐键锁存在）
            Assert.True(def.DeliveryParams.ContainsKey("duration"), "delivery_params 缺 duration");
            Assert.True(def.DeliveryParams.ContainsKey("tick_interval"), "delivery_params 缺 tick_interval");
            // 片 4a-2 搬库：radius 归属搬进 target_params（v4 单归宿 zone.radius → v3 target_params.radius，
            // 迁移报告 radius 类目 9 行）——投送参数侧反而不得再写一份。
            Assert.False(def.DeliveryParams.ContainsKey("radius"), "radius 已归属 target_params，delivery_params 不应重复");
            Assert.True(def.TargetParams.ContainsKey("radius"), "target_params 缺 radius");
            // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板）：`follow_caster` 恢复现役（v3 源加回 "1" →
            // 迁移器写 delivery.zone.follow_caster="1" → 适配器落回 delivery_params["follow_caster"]="1"）。
            // 本锁按预留口子翻面：W11_A04a 精神屏障（「精神屏障、跟随移动 12 秒」）的域真的每帧跟施法者。
            Assert.True(def.DeliveryParams.ContainsKey(SkillParamRules.FollowCasterParamKey), "W11_A04a 应恢复 follow_caster 键");
            Assert.Equal("1", def.DeliveryParams[SkillParamRules.FollowCasterParamKey]);
            Assert.True(plan.Delivery.FollowCaster);
            Assert.Equal(ExpectedTickInterval, plan.Delivery.TickInterval, 3);         // G1：≤1 秒回填
            // 片 4a-2 搬库：radius 单归宿改成 target_params（迁移报告 radius 类目 9 行）⇒ 投送层半径落 0，
            // 域半径由 Targeting.Radius 承载（下面那条断言即旧的「域半径 = 2 米」口径的新落点）。
            Assert.Equal(0f, plan.Delivery.Radius, 3);
            Assert.Equal(ExpectedRadius, plan.Targeting.Radius, 3);
            Assert.Equal(ExpectedDuration, plan.Delivery.Duration, 3);
            Assert.False(plan.Delivery.TriggerOnEnter);                                // 常驻域，不是踏入陷阱
            // legacy 退役批·R3b：`drain_per_sec` 定值扣租通道已删 ⇒ 本行扣租只看 drain_*_pct 三键。
            Assert.Equal(0f, plan.Delivery.DrainSpiritPct, 3);
            Assert.Equal(0f, plan.Delivery.DrainHpPct, 3);
            Assert.Equal(0f, plan.Delivery.DrainStaminaPct, 3);
        }

        [Fact]
        public void Builtin_W11A04a_Targeting_IsAlliesRadius()
        {
            SkillDefV3 def = BuiltinDef();
            SkillPrimitivePlan plan = Compile(def);

            // allies_radius 是「域内友军（含本人）」的唯一来源；`ResolveFriendlyPlayers` 在
            // payload 未写 radius 时正是靠它把 targets 里的 Player 收下来（Self 也走同一分支）。
            // 片 4a-2 搬库：v4 把「友军范围」重定义为 enemy_circle_self + creature_filter=friendly
            // （等价语义，迁移报告 target.allies_radius 类目）⇒ 这里锁的是**语义载体**而不是旧 wire 值。
            Assert.Equal(SkillTargeting.EnemyCircleSelf, plan.Targeting.Kind);
            Assert.Equal(SkillTargeting.EnemyCircleSelf, def.Targeting);
            string filter;
            Assert.True(def.TargetParams.TryGetValue("creature_filter", out filter) && filter == "friendly",
                "target_params.creature_filter 不是 friendly（友军收件人靠它）");
            Assert.True(def.TargetParams.ContainsKey("radius"), "target_params 缺 radius（选友军半径）");
            Assert.Equal(ExpectedRadius, plan.Targeting.Radius, 3);

            // 反向锁：不能让作者顺手加个 payload 半径把收件人换成payload 球（那会绕开域）
            Assert.Equal(0f, plan.Payloads[0].Radius, 3);
        }

        [Fact]
        public void Builtin_W11A04a_ShieldPayload_IsRefreshShieldHp()
        {
            SkillDefV3 def = BuiltinDef();
            SkillPrimitivePlan plan = Compile(def);

            Assert.Single(plan.Payloads);
            PayloadPlan p = plan.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyBuff, p.Kind);
            Assert.True(p.HasBuffStat);
            Assert.Equal(StatusStat.ShieldHP, p.BuffStat);
            Assert.Equal(ShippedShieldValue, p.Value, 3);   // [组合拳批] 随包值 60→120
            // 条目时长 = 域时长：域消失后护盾按自身时长自然到期（G3 无残留）
            Assert.Equal(ExpectedDuration, p.Duration, 3);
            Assert.True(p.HasDuration, "payload 必须显式写 duration（缺省会被开关绑定规则改写）");

            // 【片 4a-2 过渡登记】`refresh` 键被迁移器删除（迁移报告原文：「refresh 键删除（设计固定叠加）」
            // ⇒ 真源 data 上这条 apply_buff 现在是缺省 Add）。本锁改成反向锁：键一旦回来立刻红。
            // 端内「每秒补盾不膨胀」的语义保障因此暂缺，登记在片 4 的 dot/buff 折算批（4c-1）。
            Assert.False(p.RawParams.Has(SkillEntityParamKeys.Refresh), "refresh 键已被迁移删除；若恢复实现请改本锁");
            SkillEntityParamsBundle bundle = SkillEntityParamsCache.Get(p.RawParams);
            Assert.Equal(ShieldRefreshMode.Add, bundle.Shield.RefreshMode);
            Assert.False(bundle.Shield.HasRefreshMode);

            // 上限口径：本片**不写** `shield_max_cap`（规格 sketch 标 X = 待定）⇒ 哨兵 0 = 不覆盖，
            // 继续吃 archetype 帽（80/110/130% 最大生命，`DdBuffs.CurrentCaps`）。
            // 值与它同族的 W12_A03a / W18_A05a 一致——只给一条挂帽会让三条同构护盾口径分叉。
            Assert.False(bundle.Shield.HasShieldMaxCap, "本片不声明 shield_max_cap（上限归 archetype 帽，定档批再议）");
            Assert.Equal(0f, bundle.Shield.EffectiveShieldMaxCapPct, 3);
        }

        [Fact]
        public void Builtin_W11A04a_NoImmuneWindow_Taboo()
        {
            SkillDefV3 def = BuiltinDef();
            SkillPrimitivePlan plan = Compile(def);
            PayloadPlan p = plan.Payloads[0];

            // R3a2：`immune_window` 键机制已删（免疫窗口闩整体消失）⇒ 每秒补盾不再有被节流的可能。
            // 数据面仍然锁「不写该键」（键已不在白名单，写了会直接拒红）。
            Assert.False(p.RawParams.Has("immune_window"), SkillId + " 不应写 immune_window");

            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(p.RawParams, out sem, out error), error);
            Assert.True(sem.IsDefault, "W11_A04a 的盾载荷不应带任何语义键");
        }

        [Fact]
        public void Builtin_W11A04a_SingleLint_NoRed()
        {
            SkillDefV3 def = BuiltinDef();
            // 内置口径与 F2 门同一方言（`SkillDefV3Lint.PackagingGateOptions()`：不做基线 id 形态红 + 未知参数键升红）
            SkillDefLintOptions options = SkillDefV3Lint.PackagingGateOptions();
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def, options);
            Assert.True(report.RedCount == 0, SkillId + " 在单条 lint 下有 " + report.RedCount + " 条红");
        }

        [Fact]
        public void Builtin_W11A04a_HasExactlyOneShieldPayload()
        {
            SkillDefV3 def = BuiltinDef();
            // 改型只动「投送形态 + 收件人 + 时长口径」，不得顺手加伤害/减伤等第二块载荷
            Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Payloads[0].Kind);
            Assert.Equal("shield_hp", def.Payloads[0].Params["stat"]);
        }

        [Fact]
        public void Builtin_W11A04a_CostAndCooldownUntouched()
        {
            SkillDefV3 def = BuiltinDef();
            // [规格同步 · 2026-12-26 击杀节奏重设] Step1 回填：cost_spirit 1→24 / cd 1→15
            Assert.Equal(24f, def.CostSpirit, 3);
            Assert.Equal(15f, def.Cd, 3);
            Assert.Equal(0f, def.CostStamina, 3);
            Assert.Equal(0f, def.CostHp, 3);
        }

        // ============================================================================================
        // B 组：账本层补盾语义（8 例，纯 Core，零 Unity）
        //
        // **本组最要紧的发现（实读 `StatusLedger.ApplyShield` + 数值复算）**：`refresh` 的「补」不是无条件补满。
        // 单源刷新时 `headroom = cap − currentTotal`，而 `currentTotal` **含本条目自身**，所以
        //   add = min(P, cap − x)，next = max(x, add)
        // 由此得两条口径：
        //   ① cap 无限（未写 `shield_max_cap` 且无 archetype 帽）⇒ 任意损耗都补满；
        //   ② cap 有限 ⇒ **只有「打掉 ≥ 2P − cap」才补满**，小于这个数的碎伤害落进「顶部死区」，护盾停在原值。
        //     W11 = 防御系 ⇒ archetype 帽 110% 最大生命 ⇒ 满血线 100 时阈值 d ≥ 10；
        //     最大生命 ≥ 109.1 时 2P ≤ cap，**恒全补**。规格 §2.2 G1 的「≤1 秒回填到 min(P, 帽)」
        //     只在满足该不等式时逐字成立 —— 这条已登记进施工报告挂账（定档批可调 P 或写 `shield_max_cap`）。
        // ============================================================================================

        /// <summary>
        /// 一次「域 tick 补盾」：与执行器同口径 —— 同源键、同值、`Refresh` 语义、可选上限。
        /// （`ApplySingleBuffEntry` 的 shield_hp 分支就是把这三个参数递给 `StatusLedger.ApplyShield`。）
        /// </summary>
        private static void TopUpTick(StatusLedger ledger, float now, float value = ExpectedShield,
            float cap = 0f, float duration = ExpectedDuration)
        {
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:" + SkillId + ":shield_hp",
                DisplayName = "精神屏障",
                Stat = StatusStat.ShieldHP,
                Value = value,
                Duration = duration,
                ShieldMaxCap = cap,
                ShieldRefresh = ShieldRefreshMode.Refresh
            }, now);
        }

        [Fact]
        public void Ledger_TopUpTicks_DoNotInflateAtFull()
        {
            // G2：护盾满值、无伤害 ⇒ 每秒仍 = 60（不叠加、不膨胀）
            var ledger = new StatusLedger();
            TopUpTick(ledger, 0f);
            for (int i = 1; i <= 5; i++)
            {
                TopUpTick(ledger, i * ExpectedTickInterval);
                Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, i * ExpectedTickInterval), 3);
            }
        }

        [Fact]
        public void Ledger_TopUpTick_RefillsExactlyWhatWasLost()
        {
            // G1：被打掉多少补多少（60 → 吃 40 → 剩 20 → 下一 tick 回 60）
            var ledger = new StatusLedger();
            TopUpTick(ledger, 0f);
            ShieldAbsorbResult absorb = ledger.AbsorbWithShield(40f, 0.5f);
            Assert.Equal(40f, absorb.Absorbed, 3);
            Assert.Equal(20f, absorb.RemainingShield, 3);

            TopUpTick(ledger, ExpectedTickInterval);
            Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, ExpectedTickInterval), 3);

            // 逐档再验一遍「部分损耗 → 补齐」：吃 15 补 15、吃 55 补 55
            ledger.AbsorbWithShield(15f, 1.5f);
            TopUpTick(ledger, 2f);
            Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, 2f), 3);

            ledger.AbsorbWithShield(55f, 2.5f);
            TopUpTick(ledger, 3f);
            Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, 3f), 3);
        }

        [Fact]
        public void Ledger_TopUpTick_RebuildsAfterShieldIsEatenEmpty()
        {
            // 「吃空即从账本移除」⇒ 下一 tick 的 refresh 是**重建**（不是刷新既有条目）
            var ledger = new StatusLedger();
            TopUpTick(ledger, 0f);
            ShieldAbsorbResult absorb = ledger.AbsorbWithShield(ExpectedShield, 0.5f);
            Assert.Equal(ExpectedShield, absorb.Absorbed, 3);
            Assert.Equal(0f, absorb.RemainingShield, 3);
            Assert.Equal(0f, absorb.RemainingDamage, 3);
            // 条目已被删干净（不是留一个 0 值壳）
            Assert.Equal(0f, ledger.GetStat(StatusStat.ShieldHP, 0.5f), 3);

            TopUpTick(ledger, ExpectedTickInterval);
            Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, ExpectedTickInterval), 3);

            // 重建后仍按 refresh 语义工作：再来一轮吃空 → 再补满
            ledger.AbsorbWithShield(ExpectedShield + 30f, 1.5f);
            TopUpTick(ledger, 2f);
            Assert.Equal(ExpectedShield, ledger.GetStat(StatusStat.ShieldHP, 2f), 3);
        }

        [Fact]
        public void Ledger_TopUpTick_CappedRefillHasTwoRegimes()
        {
            // ① cap ≥ 2P（这里 cap = 120 = 2P）⇒ **任意损耗都补满**（无死区）
            var wide = new StatusLedger();
            TopUpTick(wide, 0f, ExpectedShield, 120f);
            Assert.Equal(ExpectedShield, wide.GetStat(StatusStat.ShieldHP, 0f), 3);
            wide.AbsorbWithShield(5f, 0.5f);                                   // 碎伤害 5
            Assert.Equal(55f, wide.GetStat(StatusStat.ShieldHP, 0.5f), 3);
            TopUpTick(wide, ExpectedTickInterval, ExpectedShield, 120f);
            Assert.Equal(ExpectedShield, wide.GetStat(StatusStat.ShieldHP, ExpectedTickInterval), 3);

            // ② cap = 110（= W11 防御系帽在满血线 100 的实际点数）⇒ 全补阈值 = 2P − cap = 10
            var tight = new StatusLedger();
            TopUpTick(tight, 0f, ExpectedShield, 110f);
            tight.AbsorbWithShield(5f, 0.5f);                                  // 5 < 10 ⇒ 顶部死区：不补
            TopUpTick(tight, ExpectedTickInterval, ExpectedShield, 110f);
            Assert.Equal(55f, tight.GetStat(StatusStat.ShieldHP, ExpectedTickInterval), 3);

            tight.AbsorbWithShield(5f, 1.5f);                                  // 累计已掉 10 ⇒ 恰好到阈值
            TopUpTick(tight, 2f, ExpectedShield, 110f);
            Assert.Equal(ExpectedShield, tight.GetStat(StatusStat.ShieldHP, 2f), 3);
        }

        [Fact]
        public void Ledger_TopUpTick_LeavesRoomForOtherShieldSources()
        {
            // 同源上限按「其它来源已占用量」收顶：另一来源占 30（cap 60）⇒ 本条目最多再占 30，
            // **不把别人的盾挤掉**（`StatusLedger.ApplyShield` 的 others 让路分支）。
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "passive:lifeshield", Stat = StatusStat.ShieldHP, Value = 30f, Duration = 10f
            }, 0f);

            TopUpTick(ledger, 0.1f, ExpectedShield, 60f);
            Assert.Equal(60f, ledger.GetStat(StatusStat.ShieldHP, 0.1f), 3);   // 30 + 30 = 60（帽），不是 30 + 60

            // 吃 40：先吃临近到期的 lifeshield 30，再吃本条目 10 ⇒ 本条目剩 20、总量 20
            ShieldAbsorbResult absorb = ledger.AbsorbWithShield(40f, 0.5f);
            Assert.Equal(40f, absorb.Absorbed, 3);
            Assert.Equal(20f, ledger.GetStat(StatusStat.ShieldHP, 0.5f), 3);

            // 下一 tick：headroom = cap − 总量 = 40 ⇒ add = min(60, 40) = 40 ⇒ 本条目补到 40（止于帽，不越）
            TopUpTick(ledger, ExpectedTickInterval, ExpectedShield, 60f);
            Assert.Equal(40f, ledger.GetStat(StatusStat.ShieldHP, ExpectedTickInterval), 3);
        }

        [Fact]
        public void Ledger_RefreshModeIsWhatStopsInflation_AddWouldAccumulate()
        {
            // 反证：同一组 tick 若走缺省 Add（= 有人把数据里的 `refresh` 键删掉），护盾会**每秒 60 地涨**。
            // 这条把「refresh 键」从「风格问题」变成可证伪的语义差异。
            var addLedger = new StatusLedger();
            for (int i = 0; i <= 3; i++)
            {
                addLedger.Apply(new StatusRequest
                {
                    SourceKey = "skill:" + SkillId + ":shield_hp",
                    Stat = StatusStat.ShieldHP,
                    Value = ExpectedShield,
                    Duration = ExpectedDuration
                }, i * ExpectedTickInterval);
            }
            Assert.Equal(ExpectedShield * 4f, addLedger.GetStat(StatusStat.ShieldHP, 3f), 3);

            var refreshLedger = new StatusLedger();
            for (int i = 0; i <= 3; i++) TopUpTick(refreshLedger, i * ExpectedTickInterval);
            Assert.Equal(ExpectedShield, refreshLedger.GetStat(StatusStat.ShieldHP, 3f), 3);
        }

        [Fact]
        public void ShippedCapComesFromArchetype_AndTheFullTopUpThreshold()
        {
            // 本定义**不写** `shield_max_cap` ⇒ 上限吃 archetype 帽。把这两个常量锁成可读断言，
            // 免得日后有人以为「没写上限 = 无上限」：W11 = 防御系 ⇒ 110% 最大生命；自盾效能 1.0（不缩放）。
            Assert.Equal(WuhunArchetype.DefenseArmor, ArchetypeRules.Classify("W11", null));
            Assert.Equal(110f, ArchetypeRules.ShieldMaxCapPct("W11"), 3);
            Assert.Equal(1f, ArchetypeRules.SelfShieldUtilityMultiplier("W11"), 3);

            // 全补门槛：cap = 1.1 × 最大生命 ≥ 2P = 120 ⇒ 最大生命 ≥ 120 / 1.1 ≈ 109.1
            const float threshold = 2f * ExpectedShield / 1.1f;
            Assert.Equal(109.0909f, threshold, 3);

            // 线上代表的两种最大生命：120 恒全补；100 需「打掉 ≥ 10」才补满（与本文件 B 组的口径一致）
            Assert.True(120f * 1.1f >= 2f * ExpectedShield);
            Assert.True(100f * 1.1f < 2f * ExpectedShield);
        }

        // ============================================================================================
        // C 组：源码锁（3 例）
        // ============================================================================================

        [Fact]
        public void SourceLock_ExecutorPassesRefreshModeAndCapIntoShieldLedger()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            // 数据里的 `refresh` 键 → `ShieldParams.RefreshMode` → `ApplySingleBuffEntry` → `DdBuffs.ApplyShield`。
            // 任一跳被删，数据写得再对也只是「缺省 Add」⇒ 每秒累加。
            Assert.Contains("ShieldParams shield = entityParams.Shield;", executor);
            Assert.Contains("shield.RefreshMode, shield.EffectiveShieldMaxCapPct", executor);
            Assert.Contains("DdBuffs.ApplyShield(ctx.Soul, ctx.Caster, sourceKey, displayName, val, dur, shieldRefresh, shieldMaxCapPct);", executor);
        }

        [Fact]
        public void SourceLock_ZoneTickReappliesThroughSinglePayloadEntry()
        {
            string components = ReadSource("src", "SkillPrimitiveComponents.cs");
            // 持续域每跳重跑载荷（唯一入口 ExecutePayloads），不另写一份「补盾」分支。
            // 片 4c-1（Q11/A8）：自然跳走 PerTick 阶段（缺省参数）—— apply_buff 无 timing（缺键态）= 每跳旧行为，
            // 所以“每秒补盾”语义不变；但不得再回到「不传 phase 的裸全量」（那会让 on_cast 块每跳续杯）。
            Assert.Contains("private void PulseAll(SkillPayloadTimingPhase phase = SkillPayloadTimingPhase.PerTick)", components);
            Assert.Contains("SkillPayloadExecutor.ExecutePayloads(_ctx, sel.Characters, transform.position, 1f, timing: phase);", components);
            // 区域跟随恢复批（zone-follow，2026-12-20 尘拍板）：`follow_caster` 恢复现役 ⇒ 域每帧贴施法者位置。
            // 本锁按预留口子翻面：字段在 + 贴位行在，且贴位在 ShouldDespawn 销毁早退之后、ShouldSuspend 挂起之前
            //（否则跟随域会被挂起冻结 / 到期帧还去贴位）。
            Assert.Contains("_followCaster", components);
            Assert.Contains("transform.position = _ctx.Caster.transform.position;", components);
            int despawnIdx = components.IndexOf("ShouldDespawn(", StringComparison.Ordinal);
            int placeIdx = components.IndexOf("transform.position = _ctx.Caster.transform.position;", StringComparison.Ordinal);
            int suspendIdx = components.IndexOf("bool suspended = DdEntityLifecycleRules.ShouldSuspend(CasterDistanceMeters());", StringComparison.Ordinal);
            Assert.True(despawnIdx >= 0 && placeIdx > despawnIdx && suspendIdx > placeIdx,
                "贴位行必须位于 ShouldDespawn 早退之后、ShouldSuspend 挂起判定之前");
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 BuiltinDef()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入，实际 status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);

            for (int i = 0; i < result.Defs.Count; i++)
            {
                if (string.Equals(result.Defs[i].SkillId, SkillId, StringComparison.Ordinal)) return result.Defs[i];
            }
            Assert.Fail("随包内置库里找不到 " + SkillId);
            return null;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), SkillId + " 编译失败：" + error);
            return plan;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件: " + path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            // tests/ 的父目录 = 仓库根（CallerFilePath 取编译期路径，跨 worktree 正确）
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile), ".."));
        }
    }
}
