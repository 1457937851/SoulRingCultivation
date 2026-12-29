using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S1 · C10（盾反眩晕：格挡期间攻你者被眩晕）xUnit 契约。
    ///
    /// 规格 = `E:/tools/dd-backlog/skill-rewrite/c-wave-spec.md` §9（R2 修订稿，m26 裁决）。
    /// 数据落点在 `reactive_window` 的 `delivery_params.block_stun`（秒数）；**未写 / 0 ⇒ 逐位旧行为**。
    ///
    /// 测试边界（规格 §0.5）：tests 只引用 Core、不引用宿主工程 ⇒ 本文件三类用例：
    ///   ① Core xUnit：`BuildRequests` 条目形状、`EffectiveBlockStunSeconds` 值口径、触发维表、
    ///      `DeliveryPlan` 解析与承接、语法层归属硬拒、lint 黄；
    ///   ② 源码锁：键名单源（字面量只准出现一处）、宿主消费点的「先取值后核销 / 在弹反分支内 / 无 DR」；
    ///   ③ 端内（归 W4 串行）：开盾牌猛击 → 引 3 只怪 → 每挡一下对应怪定住 S 秒、反击伤害不变。
    ///
    /// 注意：**眩晕本体（`DdEnemyDebuffs.ApplyStun` / `DdEnemyStun`）在宿主层**，本文件不假装它是 Core 行为；
    /// 本端只证明「该调用什么值、什么时候核销、调用点在哪一行」这三件事。
    /// </summary>
    public sealed class BlockStunTests
    {
        private const float Now = 100f;

        // ============================================================================================
        // 一、账本请求生成：三条目形状（G1）与「未写 = 旧行为」（G3）
        // ============================================================================================

        /// <summary>
        /// G3：`stunSeconds` 缺省 / 显式 0 ⇒ 请求列表与 C10 之前**逐位一致**（只有 Parry [+ CounterAttack]）。
        /// 这条是「老定义手感零变化」的唯一守卫：BuildRequests 的默认参 + 不追加条目。
        /// </summary>
        [Fact]
        public void BuildRequests_NoStun_KeepsExactlyTheOldRequests()
        {
            // 有反击伤害：2 条（parry + counter），与 C10 之前逐位相同
            List<StatusRequest> withCounter = SkillReactiveRules.BuildRequests(
                "skill:W18_A01a", "盾牌猛击", "盾牌猛击", 10f, 1, 180f);
            Assert.Equal(2, withCounter.Count);
            Assert.Equal(StatusStat.Parry, withCounter[0].Stat);
            Assert.Equal(StatusStat.CounterAttack, withCounter[1].Stat);

            // 无反击伤害（真身盾反 SkillSystem.cs 的调用形）：1 条
            List<StatusRequest> parryOnly = SkillReactiveRules.BuildRequests(
                "form:truebody:shield", "武魂真身·盾反", "盾牌", 8f, 2, 0f);
            Assert.Single(parryOnly);
            Assert.Equal(StatusStat.Parry, parryOnly[0].Stat);

            // 显式 stunSeconds = 0：必须与缺省一模一样（G3 的「block_stun = 0」字面）
            List<StatusRequest> explicitZero = SkillReactiveRules.BuildRequests(
                "skill:W18_A01a", "盾牌猛击", "盾牌猛击", 10f, 1, 180f, 0f);
            Assert.Equal(2, explicitZero.Count);
            Assert.DoesNotContain(explicitZero, r => r.Stat == StatusStat.BlockStun);
        }

        /// <summary>
        /// G1：写了 `block_stun=S` ⇒ 第三条 BlockStun 条目，**次数/时长与 Parry 同口径**（同一窗口、同一层数）。
        /// </summary>
        [Fact]
        public void BuildRequests_WithStun_AppendsBlockStunSourcedFromTheSameWindow()
        {
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests(
                "skill:W18_A01b", "盾牌猛击", "盾牌猛击", 6f, 3, 120f, 2f);

            Assert.Equal(3, reqs.Count);
            StatusRequest parry = reqs[0];
            StatusRequest stun = reqs[2];

            Assert.Equal(StatusStat.BlockStun, stun.Stat);
            Assert.Equal(2f, stun.Value, 3);
            Assert.Equal(parry.Charges, stun.Charges);      // 同一层数口径（G4：每挡一下核销一层）
            Assert.Equal(parry.Duration, stun.Duration);    // 同一窗口时长
            Assert.Equal(1, stun.MaxStacks);
            Assert.Equal("skill:W18_A01b:" + SkillReactiveRules.BlockStunKey, stun.SourceKey);
            Assert.Contains("眩晕", stun.DisplayName);
        }

        /// <summary>缺省显示名时 BlockStun 条目的 fallback 名称（与 Parry/Counter 同族，不吐空串）。</summary>
        [Fact]
        public void BuildRequests_WithoutDisplayName_StunEntryGetsFallbackName()
        {
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("", "", "", 5f, 1, 0f, 1.5f);
            Assert.Equal(2, reqs.Count);
            Assert.Equal("skill:reactive:parry", reqs[0].SourceKey);
            Assert.Equal("格挡眩晕", reqs[1].DisplayName);
            Assert.Equal("skill:reactive:" + SkillReactiveRules.BlockStunKey, reqs[1].SourceKey);
        }

        /// <summary>
        /// 脏值不落库：负值 / NaN / ±Inf 一律不追加条目（禁把 Inf 写成「永久眩晕」）。
        /// </summary>
        [Theory]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void BuildRequests_DirtyStunValue_DoesNotAppendEntry(float stun)
        {
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:X", "x", "x", 5f, 1, 0f, stun);
            Assert.Single(reqs);
            Assert.Equal(StatusStat.Parry, reqs[0].Stat);
        }

        // ============================================================================================
        // 二、秒数口径（钳制 / 脏值单源）
        // ============================================================================================

        /// <summary>上限是 3 秒（规格 §9.3-5 / m26：黄码与运行时钳制同读这一个常量）。</summary>
        [Fact]
        public void MaxBlockStunSeconds_IsThreeSeconds()
        {
            Assert.Equal(3f, SkillReactiveRules.MaxBlockStunSeconds, 3);
        }

        [Theory]
        [InlineData(0f, 0f)]        // 未写 / 0 = 不眩晕
        [InlineData(-2f, 0f)]       // 负值 = 不眩晕
        [InlineData(float.NaN, 0f)]
        [InlineData(float.PositiveInfinity, 0f)]
        [InlineData(0.25f, 0.25f)]
        [InlineData(1.5f, 1.5f)]
        [InlineData(3f, 3f)]        // 边界：恰好上限，不钳
        [InlineData(3.25f, 3f)]     // 超顶 ⇒ 钳到 3
        [InlineData(600f, 3f)]
        public void EffectiveBlockStunSeconds_ClampsDirtyAndOverCapValues(float input, float expected)
        {
            Assert.Equal(expected, SkillReactiveRules.EffectiveBlockStunSeconds(input), 3);
        }

        /// <summary>超顶值经 BuildRequests 落库时就已经钳好（账本里不会出现 3 秒以上的秒数）。</summary>
        [Fact]
        public void BuildRequests_OverCapStun_IsClampedBeforeItReachesTheLedger()
        {
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:X", "x", "x", 5f, 1, 0f, 9f);
            Assert.Equal(2, reqs.Count);
            Assert.Equal(SkillReactiveRules.MaxBlockStunSeconds, reqs[1].Value, 3);
        }

        // ============================================================================================
        // 三、账本行为：次数型、按次数核销、用尽即移除（G1/G4）
        // ============================================================================================

        [Fact]
        public void Ledger_BlockStunEntry_IsChargeBased_ConsumedOncePerParry_ThenRemoved()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests(
                "skill:W18_A01b", "盾牌猛击", "盾牌猛击", 6f, 3, 100f, 2f);
            for (int i = 0; i < reqs.Count; i++) ledger.Apply(reqs[i], Now);

            // 秒数在册（GetStat 汇总 = 条目原值，不被 Stacks 放大）
            Assert.Equal(2f, ledger.GetStat(StatusStat.BlockStun, Now + 0.5f), 3);

            // 每弹反一次核销一层（与 Parry 同一维）
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.BlockStun, SkillChargeTrigger.Block, Now + 0.5f));
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.BlockStun, SkillChargeTrigger.Block, Now + 0.6f));
            Assert.Equal(2f, ledger.GetStat(StatusStat.BlockStun, Now + 0.7f), 3); // 还有 1 层，秒数不变
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.BlockStun, SkillChargeTrigger.Block, Now + 0.8f));

            // 用尽即移除 ⇒ 读不到值 ⇒ 宿主不会再眩晕
            Assert.Equal(0f, ledger.GetStat(StatusStat.BlockStun, Now + 0.9f), 3);
            Assert.False(ledger.HasActiveCharge(StatusStat.BlockStun, Now + 0.9f));
        }

        [Fact]
        public void Ledger_BlockStunEntry_ExpiresWithTheWindow()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:X", "x", "x", 1f, 1, 0f, 2f);
            for (int i = 0; i < reqs.Count; i++) ledger.Apply(reqs[i], Now);

            Assert.True(ledger.HasActiveCharge(StatusStat.BlockStun, Now + 0.99f));
            Assert.False(ledger.HasActiveCharge(StatusStat.BlockStun, Now + 1.01f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.BlockStun, Now + 1.01f), 3);
        }

        // ============================================================================================
        // 四、触发维表（一次弹反一层的归属自检）
        // ============================================================================================

        [Fact]
        public void TriggerOf_BlockStun_IsBlock_AndItIsNotALegacyChargeStat()
        {
            Assert.Equal(SkillChargeTrigger.Block, SkillChargeRules.TriggerOf(StatusStat.BlockStun));
            Assert.True(SkillChargeRules.HasConsumer(StatusStat.BlockStun));
            // 旧三 stat 闭集不得扩容（扩容 = 旧定义行为漂移）
            Assert.False(SkillChargeRules.IsLegacyChargeStat(StatusStat.BlockStun));
        }

        [Fact]
        public void TryConsumeFor_BlockStun_OnlyForBlockTrigger()
        {
            var ledger = new StatusLedger();
            var req = new StatusRequest
            {
                SourceKey = "skill:test:block_stun",
                Stat = StatusStat.BlockStun,
                Value = 2f,
                Duration = 10f,
                Charges = 1
            };
            ledger.Apply(req, Now);

            // 别的维不许越权核销（归属自检：受击维扣不动它）
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.BlockStun, SkillChargeTrigger.IncomingHit, Now + 0.1f));
            Assert.Equal(2f, ledger.GetStat(StatusStat.BlockStun, Now + 0.2f), 3);

            // 本维照常扣
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.BlockStun, SkillChargeTrigger.Block, Now + 0.3f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.BlockStun, Now + 0.4f), 3);
        }

        // ============================================================================================
        // 五、投送计划解析与承接（数据落点：delivery_params.block_stun）
        // ============================================================================================

        [Fact]
        public void DeliveryPlan_ParsesBlockStunFromReactiveWindowParams()
        {
            SkillDefV3 def = ReactiveDef("CUST_C10_PARSE");
            def.DeliveryParams["window"] = "6";
            def.DeliveryParams["charges"] = "3";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "2";

            SkillPrimitivePlan plan = Compile(def);

            Assert.Equal(SkillDelivery.ReactiveWindow, plan.Delivery.Kind);
            Assert.Equal(6f, plan.Delivery.ReactiveWindow, 3);
            Assert.Equal(3, plan.Delivery.Charges);
            Assert.Equal(2f, plan.Delivery.BlockStun, 3);
        }

        [Fact]
        public void DeliveryPlan_BlockStunDefaultsToZero_WhenKeyAbsent()
        {
            SkillDefV3 def = ReactiveDef("CUST_C10_ABSENT");
            def.DeliveryParams["window"] = "6";
            SkillPrimitivePlan plan = Compile(def);
            Assert.Equal(0f, plan.Delivery.BlockStun, 3);
        }

        // ============================================================================================
        // 六、语法层：片 B6-a 起 `block_stun` **退役出专属表**（循 inverse_target_scale 先例）：
        //     眩晕真源 = 载荷 `apply_debuff{stun}`；旧键留语法白名单让旧用户库能编译，运行期零消费。
        // ============================================================================================

        [Fact]
        public void Syntax_BlockStun_RetiredFromExclusiveTable_StillCompilesAnyShape()
        {
            // 键仍在语法白名单里（旧定义能编译）
            Assert.Contains(SkillReactiveRules.BlockStunKey, SkillParamRules.DeliveryParamKeys);

            // 但**不再归属任何投送形态**（17 → 16）：写进任何形态都不硬拒（inverse_target_scale 同型先例）。
            // 「请改用 apply_debuff」的黄码归 B6-c（摘表后恒 consumed=true，不会自劝黄）。
            SkillDelivery owner;
            Assert.False(SkillParamRules.TryGetDeliveryExclusiveOwner(SkillReactiveRules.BlockStunKey, out owner));
            Assert.True(SkillParamRules.IsDeliveryKeyAllowed(SkillDelivery.ReactiveWindow, SkillReactiveRules.BlockStunKey));
            Assert.True(SkillParamRules.IsDeliveryKeyAllowed(SkillDelivery.ChannelHold, SkillReactiveRules.BlockStunKey));
        }

        [Fact]
        public void Syntax_BlockStunOnWrongShape_NoLongerHardRejected_ButZeroConsumption()
        {
            // 旧路径（v3 用户库 reactive_window 行）仍带 block_stun；双轨保留 = 语法层不再拦
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.ChannelHold, "duration=4;" + SkillReactiveRules.BlockStunKey + "=2", out map, out error), error);
            Assert.Equal("2", map.GetRaw(SkillReactiveRules.BlockStunKey));

            // 而新语义下眩晕只由载荷表达：迁移器把 4 条内置行的 block_stun 折成 apply_debuff{stun}（见迁移报告）。
            // 运行期对 delivery_params.block_stun 的消费口（DeliveryPlan.BlockStun）仅服务旧库兼容。
        }

        [Theory]
        [InlineData("window=5;block_stun=2", true)]
        [InlineData("window=5;block_stun=0", true)]      // 0 = 未声明 = 不眩晕（G3 字面口径）
        [InlineData("window=5;block_stun=0.5", true)]
        [InlineData("window=5", true)]                   // 不写 = 旧行为
        [InlineData("window=5;block_stun=-1", false)]    // 负值硬拒
        [InlineData("window=5;block_stun=abc", false)]   // 非数字硬拒
        public void Syntax_BlockStunValueDomain(string paramsText, bool expectedOk)
        {
            SkillParamMap map;
            string error;
            // 采样串用键常量拼装，避免在测试里另写一份 wire 名
            string text = paramsText.Replace("block_stun", SkillReactiveRules.BlockStunKey);
            Assert.Equal(expectedOk, SkillParamRules.TryParseDeliveryParams(
                SkillDelivery.ReactiveWindow, text, out map, out error));
        }

        // ============================================================================================
        // 七、lint 黄：block_stun_over_cap（值与上限同源；不判形态、不双报）
        // ============================================================================================

        [Fact]
        public void Lint_BlockStunOverCap_IsYellowAndSaysItWillBeClamped()
        {
            SkillDefV3 def = ReactiveDef("CUST_C10_LINT");
            def.DeliveryParams["window"] = "6";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "4";

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YBlockStunOverCap);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("delivery_params", issue.Field);
            Assert.Contains("3", issue.Message);          // 上限值出现在文案里（单源常量）
            Assert.Contains("钳", issue.Suggestion);      // 「写了不会更久」必须说清
        }

        [Theory]
        [InlineData("3")]     // 恰好上限：运行行为与作者预期一致 ⇒ 不报
        [InlineData("1.5")]
        [InlineData("0")]
        public void Lint_BlockStunAtOrUnderCap_NoYellow(string value)
        {
            SkillDefV3 def = ReactiveDef("CUST_C10_LINT_OK");
            def.DeliveryParams["window"] = "6";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = value;

            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YBlockStunOverCap);
        }

        /// <summary>错的形态不报「超上限」黄（那样会与 `param_not_consumed_by_shape` 双报同一个症状）。</summary>
        [Fact]
        public void Lint_BlockStunOverCap_NotReportedOnWrongShape()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_C10_WRONG_SHAPE",
                WuhunId = "W01",
                School = "强攻",
                Name = "错形态眩晕",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.ChannelHold,
                Enabled = true
            };
            def.DeliveryParams["duration"] = "4";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "9";
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_pct";
            buff.Params["value"] = "10";
            buff.Params["duration"] = "4";
            def.Payloads.Add(buff);

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YBlockStunOverCap);
            // 片 B6-a：block_stun 已退役出专属表 ⇒ 写错形态也不再报 param_not_consumed_by_shape
            //（退役黄码「请改用 apply_debuff」归 B6-c，需新黄码显式特判）。
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YParamNotConsumedByShape);
        }

        /// <summary>非数字/负值不报「超上限」黄（值域红归语法层，禁双报）。</summary>
        [Theory]
        [InlineData("-3")]
        [InlineData("abc")]
        public void Lint_BlockStunOverCap_IgnoresNonNumericOrNegative(string value)
        {
            SkillDefV3 def = ReactiveDef("CUST_C10_LINT_DIRTY");
            def.DeliveryParams["window"] = "6";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = value;
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YBlockStunOverCap);
        }

        // ============================================================================================
        // 八、防御链：格挡态是眩晕的前置（G2），核销与施加都在宿主弹反分支（Core 侧不改）
        // ============================================================================================

        /// <summary>
        /// G2 的 Core 面：**没在格挡 ⇒ 不弹反**（`CombatPipeline` 的 `isBlocking &&` 门），
        /// 所以 BlockStun 条目不会被读/被扣（眩晕根本无从谈起）。变异「删掉 isBlocking 门」必红。
        /// </summary>
        [Fact]
        public void Pipeline_NotBlocking_NeverParries_AndKeepsBlockStunCharges()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:X", "x", "x", 5f, 2, 50f, 2f);
            for (int i = 0; i < reqs.Count; i++) ledger.Apply(reqs[i], Now);

            bool parried;
            float counter;
            var mitigated = CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f }, ledger, new PlayerDefenseProfile(),
                isBlocking: false, now: Now + 0.1f, out parried, out counter);

            Assert.False(parried);
            Assert.Equal(0f, counter, 3);
            Assert.True(mitigated.TotalDamage > 0f);                       // 伤害照常结算（不是弹反）
            Assert.Equal(2f, ledger.GetStat(StatusStat.BlockStun, Now + 0.2f), 3); // 层数与秒数原封不动
            Assert.True(ledger.HasActiveCharge(StatusStat.BlockStun, Now + 0.2f));
        }

        /// <summary>
        /// 消费者归属：`CombatPipeline` **只**核销 Parry/CounterAttack，不碰 BlockStun——
        /// 眩晕必须由宿主「施加成功才核销」（Core 层没有 Character，不可能替宿主扣）。
        /// </summary>
        [Fact]
        public void Pipeline_Blocking_ParriesButLeavesBlockStunToTheHost()
        {
            var ledger = new StatusLedger();
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests("skill:X", "x", "x", 5f, 2, 50f, 2f);
            for (int i = 0; i < reqs.Count; i++) ledger.Apply(reqs[i], Now);

            bool parried;
            float counter;
            CombatPipeline.ApplyDefenseMitigationBeforeShield(
                new IncomingDamagePacket { Blunt = 100f }, ledger, new PlayerDefenseProfile(),
                isBlocking: true, now: Now + 0.1f, out parried, out counter);

            Assert.True(parried);
            Assert.Equal(50f, counter, 3);
            Assert.Equal(2f, ledger.GetStat(StatusStat.BlockStun, Now + 0.2f), 3);
            Assert.True(ledger.HasActiveCharge(StatusStat.BlockStun, Now + 0.2f));
        }

        // ============================================================================================
        // 九、源码锁（宿主行为只能在源码层锁，禁写成 Core 假绿）
        // ============================================================================================

        /// <summary>
        /// 锁①（键名单源，规格 §9.6）：`"block_stun"` 字面量在 `src/**` 里**只准出现一次**（常量定义处）。
        /// 白名单 / 归属表 / 解析点 / lint / 词表 / 中文标签全部只准引用 `SkillReactiveRules.BlockStunKey`——
        /// 任何一处回头抄字面量，改键名时就会出现「一半改了一半没改」的静默分裂。
        /// </summary>
        [Fact]
        public void SourceLock_BlockStunLiteral_IsSingleSource()
        {
            var offenders = new List<string>();
            int literalCount = 0;
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file).Replace("\r\n", "\n");
                int count = CountOf(text, "\"block_stun\"");
                if (count > 0) offenders.Add(Path.GetFileName(file) + "×" + count);
                literalCount += count;
            }
            Assert.Equal(1, literalCount);
            Assert.Equal(new[] { "SkillPrimitiveRules.cs×1" }, offenders);

            // 常量本身必须仍指向那个 wire 名（防「把常量值改了但数据/文档还在写 block_stun」）
            Assert.Equal("block_stun", SkillReactiveRules.BlockStunKey);

            // 三个消费面都必须引用常量（白名单 / 归属表 / 计划解析），缺一处就不叫单源
            string enums = ReadSource("src", "Core", "SkillV2Enums.cs");
            Assert.Contains("SkillReactiveRules.BlockStunKey", enums);
            string plan = ReadSource("src", "Core", "SkillPrimitivePlan.cs");
            Assert.Contains("SkillReactiveRules.BlockStunKey", plan);
        }

        /// <summary>
        /// 锁②（规格 §9.6）：`ApplyStun(` 在 `CombatPatches.cs` 恰好出现 1 次；
        /// 且整段落在 `if (parried)` 分支内（格挡态的守卫就是那个 bool，挪出去 = 任何受击都眩晕）。
        /// </summary>
        [Fact]
        public void SourceLock_CombatPatches_StunsInsideTheParryBranch_Once()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Equal(1, CountOf(combat, "DdEnemyDebuffs.ApplyStun("));

            int parriedAt = combat.IndexOf("if (parried)", StringComparison.Ordinal);
            int stunAt = combat.IndexOf("DdEnemyDebuffs.ApplyStun(", StringComparison.Ordinal);
            int branchEndAt = combat.IndexOf("d.m_damage = mitigated.Generic;", StringComparison.Ordinal);

            Assert.True(parriedAt > 0, "找不到弹反分支锚点 if (parried)");
            Assert.True(stunAt > parriedAt, "眩晕调用必须写在 if (parried) 之后");
            Assert.True(branchEndAt > stunAt, "眩晕调用跑出了弹反分支（应早于减伤写回 d.m_damage = mitigated.Generic）");
        }

        /// <summary>
        /// 锁③（顺序是命门）：先 `GetStat(StatusStat.BlockStun, …)` 取值，后 `TryConsumeFor(…, Block, …)` 核销。
        /// 反过来写就永远读到 0（层数已被扣掉/条目已移除）⇒ 眩晕静默失效，且没有任何测试会红，只能靠本锁。
        /// </summary>
        [Fact]
        public void SourceLock_CombatPatches_ReadsStunBeforeConsuming()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            int readAt = combat.IndexOf("GetStat(StatusStat.BlockStun", StringComparison.Ordinal);
            int consumeAt = combat.IndexOf("TryConsumeFor(soul.Ledger, StatusStat.BlockStun, SkillChargeTrigger.Block", StringComparison.Ordinal);
            Assert.True(readAt > 0, "找不到 BlockStun 取值点");
            Assert.True(consumeAt > readAt, "核销必须写在取值之后（先扣再读 = 永远读到 0）");
            // 只在施加成功时核销（ApplyStun 的返回值做判据），否则目标已死也会白扣一层
            Assert.Contains("DdEnemyDebuffs.ApplyStun(attacker, player, blockStun)", combat);

            // 攻击者身份过滤（玩家不当眩晕目标）：判据必须落在**弹反分支内、ApplyStun 之前**这一段里。
            // 不能全文件 Contains——本文件别处另有一道同样写法的门（攻击者端补丁），
            // 全局 Contains 会在「本段的门被删掉」时照样通过（变异 M9 实测：全局 Contains 假绿）。
            int parriedAtForGuard = combat.IndexOf("if (parried)", StringComparison.Ordinal);
            int applyStunAt = combat.IndexOf("DdEnemyDebuffs.ApplyStun(", StringComparison.Ordinal);
            Assert.True(parriedAtForGuard > 0);
            Assert.True(applyStunAt > parriedAtForGuard);
            string parryRegion = combat.Substring(parriedAtForGuard, applyStunAt - parriedAtForGuard);
            Assert.Contains("if (attacker != null && !(attacker is Player))", parryRegion);
        }

        /// <summary>
        /// 锁④（裁决 A9）：首版**不进** `control_dr`——弹反点没有施法上下文，为其造 SourceKey 回查旁路
        /// 收益小于复杂度；DR 三数（0.5/4/3）并入定档批。本锁防有人「顺手」把 DR 接进来而不改规格。
        /// </summary>
        [Fact]
        public void SourceLock_CombatPatches_StunDoesNotGoThroughControlDr()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            int bodyAt = combat.IndexOf("static bool Prefix(Character __instance, long sender, HitData hit)", StringComparison.Ordinal);
            Assert.True(bodyAt > 0);
            string body = combat.Substring(bodyAt);
            int end = body.IndexOf("[HarmonyPatch(", StringComparison.Ordinal);
            if (end > 0) body = body.Substring(0, end);
            Assert.DoesNotContain("ControlDr", body);
            Assert.DoesNotContain("control_dr", body);
        }

        /// <summary>
        /// 锁⑤：执行器必须把计划里的秒数（`d.BlockStun`）经单源口径传给 `BuildRequests`——
        /// 漏传 = 数据写了 block_stun 但账本里没有条目（静默失效）。
        /// </summary>
        [Fact]
        public void SourceLock_Executor_PassesPlannedStunIntoRequests()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("SkillReactiveRules.EffectiveBlockStunSeconds(d.BlockStun)", executor);
            // 片 B6-b（乙案）：反击值位固定传 0f——反击伤害已由受击投送接管（账本不写 CounterAttack，防双倍）；
            // 这条锁改盯「不把 counterDmg 再写回账本」，否则没人拦得住后人把双倍伤害接回来。
            Assert.Contains("window, charges, 0f, blockStun)", executor);
        }

        // ============================================================================================
        // 构造与读取辅助
        // ============================================================================================

        private static SkillDefV3 ReactiveDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W18",
                School = "强攻",
                Name = "盾反眩晕单测",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.ReactiveWindow,
                Enabled = true,
                DmgScale = 1f,
                DefVersion = 3
            };
            // 反击伤害来源（真表 W18_A01a/b 是 damage 载荷 + dmg_scale）
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["scale"] = "1";
            damage.Params["type"] = "blunt";
            def.Payloads.Add(damage);
            return def;
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            return plan;
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = RepoRoot();
            string src = Path.Combine(root, "src");
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                yield return file;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
