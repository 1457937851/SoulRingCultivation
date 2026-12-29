using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 B6-c（乙案收官）**受击投送行为级**判据（Core 可测段；宿主面由
    /// <see cref="ReactiveDeliveryLockTests"/> 的源码锁兜住）。
    ///
    /// 为什么这四条要单独成类（B6-a 签字第 1 条 + B6-b 交接 D2/D3）：
    ///   · 受击钩子本体跑在 `Character.RPC_Damage`（xUnit 拉不起来），但「投什么」的判据全在 Core：
    ///     账本请求生成（`BuildRequests`）、逐 kind 路由（`RouteOf` / `SplitForReactive`）、时机解析。
    ///     这四条里任何一条错了，端内都是**静默**的：
    ///     账本再写 CounterAttack ⇒ 同一发打两次（双倍反击）；眩晕块路由错 ⇒ W18 眩晕死洞复活；
    ///     targets 改 self ⇒ 敌我门把伤害/眩晕全吃掉；empower 被 ⑨ 桥劫持 ⇒ 赋能态永远不生效。
    ///   · 与 <see cref="SkillReactiveRoutingTests"/> 的分工：那一类钉「路由表本身」（B6-b 施工期），
    ///     本类钉「收口后的整体契约」（防双倍 + 眩晕落地 + 时机判别 + O1 收窄），含变异靶对应的断言。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class ReactiveDeliveryTests
    {
        // ============================================================================================
        // 一、防双倍：账本只写 Parry（反击值位固定 0）——B6-b 账本解耦的 Core 侧契约
        // ============================================================================================

        [Fact]
        public void AntiDouble_LedgerRequestsCarryParryOnly_NoCounterAttackEntry()
        {
            // 宿主 ApplyReactiveWindow 的调用形状：counterDamage 位固定 0f（源码锁在 ReactiveDeliveryLockTests）。
            List<StatusRequest> reqs = SkillReactiveRules.BuildRequests(
                "skill:dd_probe_anti_double", "防双倍探针", "dd_probe_anti_double", 5f, 1, 0f);

            Assert.Single(reqs);
            Assert.Equal(StatusStat.Parry, reqs[0].Stat);
            // 关键断言：账本里没有 CounterAttack 条目 ⇒ 弹反分支（CombatPipeline 步骤 0）的
            // counterDamage 恒 0 ⇒ 反击动作只剩受击投送一条路（不存在「账本 + 投送」双份）。
            Assert.DoesNotContain(reqs, r => r.Stat == StatusStat.CounterAttack);

            // 旧口径对照（protects the legacy semantic of the generator itself）：传正数才会多一条反击条目，
            // 说明「0 = 不写」不是被别的门挡掉，而是本函数真按值分支。
            List<StatusRequest> legacy = SkillReactiveRules.BuildRequests(
                "skill:dd_probe_anti_double", "防双倍探针", "dd_probe_anti_double", 5f, 1, 120f);
            Assert.Contains(legacy, r => r.Stat == StatusStat.CounterAttack);
        }

        [Fact]
        public void AntiDouble_CounterAttackAndParryBuffs_ExecuteInNeitherBatch()
        {
            // 旧用户库形状：reactive 行里塞 apply_buff{counter_attack}。投送接管后它既不是攻击者批的伤害、
            // 也不是施法者批的真 buff（账本机制载体）⇒ 一条都不执行 = 不会与 damage 载荷打两次。
            SkillPrimitivePlan counter = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt;apply_buff:stat=counter_attack,value=120,duration=5");

            var toAttacker = new List<PayloadPlan>();
            var toCaster = new List<PayloadPlan>();
            SkillReactiveRules.SplitForReactive(counter.Payloads, toAttacker, toCaster);

            Assert.Single(toAttacker);                       // 只有 damage 块
            Assert.Equal(SkillPayloadKind.Damage, toAttacker[0].Kind);
            Assert.Empty(toCaster);                          // counter_attack 不进施法者批
            Assert.DoesNotContain(counter.Payloads, p => SkillReactiveRules.RouteOf(p)
                != SkillReactiveRules.ReactivePayloadRoute.None && p.Kind == SkillPayloadKind.ApplyBuff);
        }

        // ============================================================================================
        // 二、眩晕落地：apply_debuff{stun} 投攻击者 + 账本秒数口径（1.5 保留 / 超顶钳 3 / 0 不追加）
        // ============================================================================================

        [Fact]
        public void Stun_LandsOnAttacker_AndLedgerEntryUsesClampedSeconds()
        {
            // W18 形状：apply_debuff{stat=stun,duration=1.5} —— 路由必须给攻击者（投 self 会被敌我门吃掉）。
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=10",
                "apply_debuff:stat=stun,duration=1.5");
            Assert.Single(plan.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, plan.Payloads[0].Kind);
            Assert.Equal(SkillReactiveRules.ReactivePayloadRoute.Attacker,
                SkillReactiveRules.RouteOf(plan.Payloads[0]));

            // 账本侧（legacy `delivery_params.block_stun` 通道仍在该链上）：1.5 原值 / 3.5 钳到上限 / 0 不追加条目。
            Assert.Equal(1.5f, SkillReactiveRules.EffectiveBlockStunSeconds(1.5f), 3);
            Assert.Equal(SkillReactiveRules.MaxBlockStunSeconds,
                SkillReactiveRules.EffectiveBlockStunSeconds(3.5f), 3);
            Assert.Equal(0f, SkillReactiveRules.EffectiveBlockStunSeconds(0f), 3);

            List<StatusRequest> withStun = SkillReactiveRules.BuildRequests(
                "skill:dd_probe_stun", "眩晕探针", "dd_probe_stun", 10f, 1, 0f, 1.5f);
            Assert.Contains(withStun, r => r.Stat == StatusStat.BlockStun && r.Value == 1.5f);

            List<StatusRequest> noStun = SkillReactiveRules.BuildRequests(
                "skill:dd_probe_stun", "眩晕探针", "dd_probe_stun", 10f, 1, 0f, 0f);
            Assert.DoesNotContain(noStun, r => r.Stat == StatusStat.BlockStun);
        }

        // ============================================================================================
        // 三、targets = 攻击者：逐 kind 拆两批（damage/dot/apply_debuff → 攻击者，apply_buff → 施法者）
        // ============================================================================================

        [Fact]
        public void TargetsAreAttacker_DamageAndDebuffToAttacker_BuffToCaster()
        {
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt;apply_debuff:stat=slow,duration=2;"
                + "apply_buff:stat=damage_pct,value=20,duration=5");

            var toAttacker = new List<PayloadPlan>();
            var toCaster = new List<PayloadPlan>();
            SkillReactiveRules.SplitForReactive(plan.Payloads, toAttacker, toCaster);

            Assert.Equal(new[] { SkillPayloadKind.Damage, SkillPayloadKind.ApplyDebuff },
                toAttacker.Select(p => p.Kind));
            Assert.Equal(SkillPayloadKind.ApplyBuff, Assert.Single(toCaster).Kind);

            // 两批各走一次 ExecutePayloads 的「签名不动」前提：浅重建保留技能身份与载体（不是新计划）。
            SkillPrimitivePlan attackerPlan = plan.WithPayloads(toAttacker.ToArray());
            Assert.Equal(plan.SkillId, attackerPlan.SkillId);
            Assert.True(attackerPlan.Delivery.IsReactive);
            Assert.Equal(toAttacker.Count, attackerPlan.Payloads.Count);
            Assert.Same(toAttacker[0], attackerPlan.Payloads[0]);
        }

        // ============================================================================================
        // 四、hit_timing 判别：缺键 = on_block（4 条内置行现行为）；on_damage 显式解析；legacy 双轨
        // ============================================================================================

        [Fact]
        public void HitTiming_DefaultsToOnBlock_AndParsesOnDamage()
        {
            SkillPrimitivePlan implicitTiming = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt");
            Assert.True(implicitTiming.Delivery.IsReactive);
            Assert.Equal(SkillHitTiming.OnBlock, implicitTiming.Delivery.HitTiming);

            SkillPrimitivePlan explicitTiming = Compile("instant",
                "reactive_window=1;window=5;hit_timing=on_damage", "damage:scale=1,type=blunt");
            Assert.Equal(SkillHitTiming.OnDamage, explicitTiming.Delivery.HitTiming);

            // legacy 双轨（C2 保留枚举值）：旧用户库写 delivery="reactive_window" 仍然 IsReactive，
            // 缺省 on_block —— 这条若翻面，旧库的受击技会静默不触发。
            SkillPrimitivePlan legacy = Compile("reactive_window", "window=5;charges=1",
                "damage:scale=1,type=blunt");
            Assert.True(legacy.Delivery.IsReactive);
            Assert.Equal(SkillHitTiming.OnBlock, legacy.Delivery.HitTiming);

            // 词表大小写不宽容（与语法层同一道门）：脏值回落 on_block，不静默接受 ON_DAMAGE。
            Assert.Equal(SkillHitTiming.OnBlock, SkillReactiveRules.ReadHitTiming("reactive_window=1;hit_timing=ON_DAMAGE"));
            Assert.Equal(SkillHitTiming.OnDamage, SkillReactiveRules.ReadHitTiming("reactive_window=1;hit_timing=on_damage"));
        }

        // ============================================================================================
        // 五、O1 收窄：empower + 受击修饰键 ⇒ 语法层拒；运行时兜底 IsReactive=false（防 ⑨ 桥劫持）
        // ============================================================================================

        [Fact]
        public void O1_EmpowerWithReactiveModifier_IsRejectedBySyntax_AndStaysNonReactive()
        {
            // ① 用户库手写形状：语法层整条拒（例外只对 instant 开）——作者当场知道这条边不成立。
            Assert.False(TryCompile("empower", "reactive_window=1;window=5", "damage:scale=1,type=blunt",
                out string error));
            Assert.Contains("不接受", error);

            // ② 运行时兜底（防直构定义绕过语法层）：同样 rawParams，empower 的 IsReactive 必须为 false。
            DeliveryPlan empower = MakePlan(SkillDelivery.Empower, "reactive_window=1;window=5");
            Assert.False(empower.IsReactive);
            DeliveryPlan instant = MakePlan(SkillDelivery.Instant, "reactive_window=1;window=5");
            Assert.True(instant.IsReactive);
            // legacy 枚举值不受 O1 影响（它本来就是受击形态）。
            Assert.True(MakePlan(SkillDelivery.ReactiveWindow, "window=5").IsReactive);
        }

        // ============================================================================================
        // 六、legacy 黄码（片 B6-c）：block_stun 手写键 / counter_attack 反击块 / 不支持载体（g9）
        // ============================================================================================

        [Fact]
        public void Lint_LegacyBlockStunKey_IsYellow_OnReactiveAndNonReactiveRows()
        {
            // 受击行（新形状）：仍生效，但引导改写成载荷（两处写眩晕 = 叠控）
            SkillDefV3 reactive = MakeDef(SkillDelivery.Instant, "dd_probe_bs_react");
            reactive.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            reactive.DeliveryParams["window"] = "5";
            reactive.DeliveryParams[SkillReactiveRules.BlockStunKey] = "2";
            SkillDefLintIssue onReactive = SingleWithCode(SkillDefV3Lint.LintSingle(reactive), SkillDefV3Lint.YBlockStunDeprecated);
            Assert.Equal(SkillDefLintSeverity.Yellow, onReactive.Severity);
            Assert.Contains("apply_debuff", onReactive.Suggestion);
            Assert.Contains("仍生效", onReactive.Message);

            // 非受击行：这个键“永远没人读”（旧自动化黄已随摘表消失 ⇒ 必须靠本码显式特判）
            SkillDefV3 channel = MakeDef(SkillDelivery.ChannelHold, "dd_probe_bs_channel");
            channel.DeliveryParams["duration"] = "4";
            channel.DeliveryParams[SkillReactiveRules.BlockStunKey] = "2";
            SkillDefLintIssue onChannel = SingleWithCode(SkillDefV3Lint.LintSingle(channel), SkillDefV3Lint.YBlockStunDeprecated);
            Assert.Contains("不读它", onChannel.Message);
            // 与超上限黄不双报（本行秒数在限额内）
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(channel).Issues,
                i => i.Code == SkillDefV3Lint.YBlockStunOverCap);
        }

        [Fact]
        public void Lint_BlockStunOverCap_AlsoCoversNewShapeReactiveRows()
        {
            // 片 B6-c：形态门改 IsReactiveRow —— 新形状（instant+修饰键）也真会被 ApplyReactiveWindow 读，
            // 旧字面只认 Kind 会漏报「写了 4 秒其实祗 3 秒」的全部新行。
            SkillDefV3 def = MakeDef(SkillDelivery.Instant, "dd_probe_bs_overcap_new");
            def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            def.DeliveryParams["window"] = "5";
            def.DeliveryParams[SkillReactiveRules.BlockStunKey] = "4";
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues, i => i.Code == SkillDefV3Lint.YBlockStunOverCap);
        }

        [Fact]
        public void Lint_CounterAttackBuffBlock_IsYellow()
        {
            SkillDefV3 def = MakeDef(SkillDelivery.Instant, "dd_probe_counter_buff");
            def.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            def.DeliveryParams["window"] = "5";
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "counter_attack";
            buff.Params["value"] = "120";
            buff.Params["duration"] = "5";
            def.Payloads.Add(buff);

            SkillDefLintIssue issue = SingleWithCode(SkillDefV3Lint.LintSingle(def),
                SkillDefV3Lint.YCounterAttackBuffRetired);
            Assert.Contains("damage", issue.Suggestion);
            Assert.Contains("payloads[0]", issue.Field);

            // 反向闸门：真 buff（damage_pct）不得报本码
            SkillDefV3 clean = MakeDef(SkillDelivery.Instant, "dd_probe_counter_buff_clean");
            clean.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            clean.DeliveryParams["window"] = "5";
            var good = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            good.Params["stat"] = "damage_pct";
            good.Params["value"] = "20";
            good.Params["duration"] = "5";
            clean.Payloads.Add(good);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(clean).Issues,
                i => i.Code == SkillDefV3Lint.YCounterAttackBuffRetired);
        }

        [Fact]
        public void Lint_ReactiveModifierWithUnsupportedCarrier_IsYellow_OnlyForThatCombination()
        {
            // dash_move + 修饰键 ⇒ 黄（受击链上根本不会位移，只瞬发执行载荷）
            SkillDefV3 dash = MakeDef(SkillDelivery.DashMove, "dd_probe_react_dash");
            dash.DeliveryParams["distance"] = "6";
            dash.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            dash.DeliveryParams["window"] = "5";
            SkillDefLintIssue issue = SingleWithCode(SkillDefV3Lint.LintSingle(dash),
                SkillDefV3Lint.YReactiveCarrierUnsupported);
            Assert.Contains("instant", issue.Suggestion);

            // 支持载体（instant）⇒ 不报
            SkillDefV3 instant = MakeDef(SkillDelivery.Instant, "dd_probe_react_instant");
            instant.DeliveryParams[SkillReactiveRules.ReactiveWindowParamKey] = "1";
            instant.DeliveryParams["window"] = "5";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(instant).Issues,
                i => i.Code == SkillDefV3Lint.YReactiveCarrierUnsupported);

            // 不带受击修饰键的 dash ⇒ 也不报（那不是受击行）
            SkillDefV3 plainDash = MakeDef(SkillDelivery.DashMove, "dd_probe_dash_plain");
            plainDash.DeliveryParams["distance"] = "6";
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(plainDash).Issues,
                i => i.Code == SkillDefV3Lint.YReactiveCarrierUnsupported);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 MakeDef(SkillDelivery delivery, string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                Name = "受击黄码探针",
                DisplayDesc = "探针描述",
                School = "强攻",
                Targeting = SkillTargeting.Self,
                Delivery = delivery,
                Enabled = true
            };
        }

        private static SkillDefLintIssue SingleWithCode(SkillDefLintReport report, string code)
        {
            var hits = new List<SkillDefLintIssue>();
            foreach (SkillDefLintIssue issue in report.Issues)
            {
                if (issue.Code == code) hits.Add(issue);
            }
            Assert.True(hits.Count == 1, "期望恰好 1 条 " + code + "，实际 " + hits.Count + " 条");
            return hits[0];
        }

        private static SkillPrimitivePlan Compile(string delivery, string deliveryParams, string payloads)
        {
            List<ActiveSkillRowV2> rows = ParseRows(delivery, deliveryParams, payloads, out List<string> errors);
            Assert.Empty(errors);
            Assert.Single(rows);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(rows[0], out plan, out error), error);
            return plan;
        }

        /// <summary>
        /// 「能不能编过」：语法层的拒绝可能发生在**CSV 解析期**（`delivery_params` 逐键校验）
        /// 也可能在 `TryCompile` 期，两条都算拒收 —— 本助手把两层的错因并成一个 error 串回到。
        /// </summary>
        private static bool TryCompile(string delivery, string deliveryParams, string payloads, out string error)
        {
            List<ActiveSkillRowV2> rows = ParseRows(delivery, deliveryParams, payloads, out List<string> errors);
            if (errors.Count > 0)
            {
                error = string.Join(" | ", errors);
                return false;
            }

            SkillPrimitivePlan plan;
            return SkillPrimitivePlan.TryCompile(rows[0], out plan, out error);
        }

        private static List<ActiveSkillRowV2> ParseRows(
            string delivery, string deliveryParams, string payloads, out List<string> errors)
        {
            string csv = string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                + string.Join("|", new[]
                {
                    "W18_T99", "W18", "1", "强攻", "受击投送测试", "描述", "tpl",
                    "10", "20", "0", "2.0",
                    "self", "", delivery, deliveryParams, payloads, ""
                }) + "\n";

            var collected = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "test.csv", collected);
            errors = collected;
            return rows;
        }

        /// <summary>直构 <see cref="DeliveryPlan"/>（绕过语法层）：只给 kind 与 rawParams，其余中性缺省。</summary>
        private static DeliveryPlan MakePlan(SkillDelivery kind, string rawParams)
        {
            return new DeliveryPlan(
                kind, 0, 0f, 0f, 0f, 0f, 0f, 0f, 0, 5f, false,
                false, 0f, 0f, false, rawParams);
        }
    }
}
