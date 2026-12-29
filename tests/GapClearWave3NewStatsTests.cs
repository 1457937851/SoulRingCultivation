using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 缺口清账波 3（换包边界级）**新增两 stat 同批**的 xUnit 契约：
    /// ① `stamina_regen_flat`（每秒定值体力直补，点/秒）；② `attack_stamina_cost_pct`（攻击体力消耗降低，出伤维扣次）。
    ///
    /// <para><b>测试边界（仓库既有口径）</b>：`tests/` 只引用 Core，宿主工程引用 Unity 无法被测试项目加载，
    /// 因此宿主接线（Tick 挂载 / 复位点 / 扣次点 / 求和钳一次）一律用**源码锁**表达（同一支纯函数/同一行语义被宿主唯一调用，
    /// 源码锁钉住调用点数/位置/顺序）；纯规则（词表、标签、`ComputeStaminaCost`、账本扣次与到期）走常规单测。
    /// 端内手感（突进 3 次攻击折扣、回涌每秒 +5）归端内回归单，不在本文件。</para>
    ///
    /// <para>用例数按规格上限收敛为 **15 例**（词表/标签/HUD/TriggerOf 的全枚举覆盖面本就由既有测试自动抓，
    /// 这里只补「新 stat 的定点值」，其余用例按规格三张真值表组织）。数据形状锁读**随包内置库**原文，不读 C# 字面量。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class GapClearWave3NewStatsTests
    {
        private const string StaminaRegenFlatWire = "stamina_regen_flat";
        private const string AttackStaminaCostWire = "attack_stamina_cost_pct";

        // ============================================================================================
        // 一、契约出口（词表三出口 / 单位 / 中文标签双处；HUD 状态格）
        // ============================================================================================

        [Fact]
        public void Contract_VocabularyUnitAndBothChineseLabels()
        {
            // 三出口（Names / TryParse / ToWire）必须同批：缺一即 BuffVocabulary_CoversEveryStatusStat 红。
            Assert.Contains(StaminaRegenFlatWire, SkillBuffVocabulary.Names);
            Assert.Contains(AttackStaminaCostWire, SkillBuffVocabulary.Names);
            StatusStat stat;
            Assert.True(SkillBuffVocabulary.TryParse(StaminaRegenFlatWire, out stat));
            Assert.Equal(StatusStat.StaminaRegenFlat, stat);
            Assert.Equal(StaminaRegenFlatWire, SkillBuffVocabulary.ToWire(StatusStat.StaminaRegenFlat));
            Assert.True(SkillBuffVocabulary.TryParse(AttackStaminaCostWire, out stat));
            Assert.Equal(StatusStat.AttackStaminaCostPct, stat);
            Assert.Equal(AttackStaminaCostWire, SkillBuffVocabulary.ToWire(StatusStat.AttackStaminaCostPct));

            // 单位出口（DdBuffs 在宿主工程 ⇒ 源码锁）：直补是「点/秒」，拼成「5%」会让玩家读成乘率。
            string unitBody = SourceLockKit.ExtractMethodBody(
                ReadSource("src", "DdBuffs.cs"), "public static string UnitOf(StatusStat stat)");
            Assert.Contains("StatusStat.StaminaRegenFlat", unitBody);
            Assert.Contains("return \"/s\";", unitBody);

            // 中文标签双处（控件词表 + 自动描述词表）：描述层是 private switch ⇒ 走公开入口生成一句话来断言。
            Assert.Equal("体力直补", SkillForgeFieldLabels.Stat(StaminaRegenFlatWire));
            Assert.Equal("攻击体力消耗", SkillForgeFieldLabels.Stat(AttackStaminaCostWire));
            Assert.Contains("体力直补", SkillForgeDescription.Generate(AutoDescDef(StaminaRegenFlatWire, "5", "10")));
            Assert.DoesNotContain(StaminaRegenFlatWire,
                SkillForgeDescription.Generate(AutoDescDef(StaminaRegenFlatWire, "5", "10")));
            Assert.Contains("攻击体力消耗", SkillForgeDescription.Generate(AutoDescDef(AttackStaminaCostWire, "-90", "8")));
            Assert.DoesNotContain(AttackStaminaCostWire,
                SkillForgeDescription.Generate(AutoDescDef(AttackStaminaCostWire, "-90", "8")));
        }

        [Fact]
        public void Contract_HudCells_StayWithinFourChars_AndUseExpectedIcons()
        {
            // label(20) ≤ 4 字符是状态格硬约束。
            string flat = StatusGridFormatter.LabelFor(Entry(StatusStat.StaminaRegenFlat, 20f));
            Assert.Equal("体补20", flat);
            Assert.True(flat.Length <= 4, "体力直补标签超长：" + flat);

            // 2026-12-16 定稿（spec §1）：AttackStaminaCostPct 属百分比属性 ⇒ 补「%」（攻耗20% = 5 字符，上限 4→5）
            string cost = StatusGridFormatter.LabelFor(Entry(StatusStat.AttackStaminaCostPct, 20f));
            Assert.Equal("攻耗20%", cost);
            Assert.True(cost.Length <= 5, "攻击体力消耗标签超长：" + cost);

            // 负值取绝对值（方向交箭头）⇒ 与正值同形（不再输出「攻耗-90」）
            Assert.Equal("攻耗90%", StatusGridFormatter.LabelFor(Entry(StatusStat.AttackStaminaCostPct, -90f)));

            // 图标：直补与 StaminaRegen 同族（default Star）；折扣与 StaminaCostPct 同族（Clock）。
            Assert.Equal(StatusGridFormatter.IconFor(StatusStat.StaminaRegen),
                StatusGridFormatter.IconFor(StatusStat.StaminaRegenFlat));
            Assert.Equal(StatusGridFormatter.IconFor(StatusStat.StaminaCostPct),
                StatusGridFormatter.IconFor(StatusStat.AttackStaminaCostPct));
        }

        // ============================================================================================
        // 二、折扣真值表（纯规则：ComputeStaminaCost 单源；求和钳一次）
        // ============================================================================================

        [Fact]
        public void Discount_SingleSourceAndOverflow_StillPayTenPercent()
        {
            // 单条 -90 ⇒ 实付 10%（新 stat 缺席时逐位旧行为）。
            Assert.Equal(10f, CombatPipeline.ComputeStaminaCost(100f, -90f), 4);
            // 越界（-180）也只到下限 10%：不会免费（下限是平衡决策，未拍板前不动）。
            Assert.Equal(10f, CombatPipeline.ComputeStaminaCost(100f, -180f), 4);
        }

        [Fact]
        public void Discount_TwoSources_SummedThenClampedOnce_NotMultiplied()
        {
            // 方案甲定稿：宿主把 StaminaCostPct + AttackStaminaCostPct **求和后钳一次**。
            // 两条 -90 的和是 -180 ⇒ 钳到 10%（**不是** 0.1×0.1 = 1%）。
            float both = CombatPipeline.ComputeStaminaCost(100f, -90f + -90f);
            Assert.Equal(10f, both, 4);
            Assert.True(Math.Abs(both - 1f) > 0.01f,
                "求和口径若被改成两次独立钳制，两条 -90 会变成 1% —— 这正是本用例要钉死的东西");
            // 正负抵消回原值（求和口径的另一面：+50 与 -50 同源 = 原价）。
            Assert.Equal(100f, CombatPipeline.ComputeStaminaCost(100f, 50f + -50f), 4);
        }

        // ============================================================================================
        // 三、扣次真值表（账本语义：3 次尽整条移除 / 8s 兜底到期 / 直补非次数型 / 触发维归属）
        // ============================================================================================

        [Fact]
        public void Charges_ThreeHits_ThenEntryRemoved()
        {
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:W05_A04a:attack_stamina_cost_pct",
                StatusStat.AttackStaminaCostPct, -90f, charges: 3, duration: 8f), 0f);
            Assert.Equal(-90f, ledger.GetStat(StatusStat.AttackStaminaCostPct, 0.1f), 4);

            for (int i = 0; i < 3; i++)
            {
                Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.AttackStaminaCostPct,
                    SkillChargeTrigger.OutgoingAttack, 0.5f + i * 0.5f));
            }

            // 3 次尽 ⇒ 整条移除（折扣回到 0，HUD 不再挂格）。
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.AttackStaminaCostPct,
                SkillChargeTrigger.OutgoingAttack, 2.5f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.AttackStaminaCostPct, 2.6f), 4);
            Assert.Empty(ledger.GetHudEntries(2.6f));
        }

        [Fact]
        public void Charges_ExpireAtEightSeconds_WhenChargesRemain()
        {
            // 8 秒兜底：次数没用完也到期消失（与既有次数条目同一 Tick 口径）。
            var ledger = new StatusLedger();
            ledger.Apply(ChargeRequest("skill:W05_A04a:attack_stamina_cost_pct",
                StatusStat.AttackStaminaCostPct, -90f, charges: 3, duration: 8f), 0f);
            Assert.Single(ledger.GetHudEntries(7.9f));
            Assert.Empty(ledger.GetHudEntries(8.1f));
            Assert.Equal(0f, ledger.GetStat(StatusStat.AttackStaminaCostPct, 8.1f), 4);
        }

        [Fact]
        public void Charges_StaminaRegenFlat_IsNotChargeBased_AndExpiresByDuration()
        {
            // 直补不是次数型（规格未给它 attack_charges 语义）：不进 TriggerOf 表 ⇒ 核销口扣不动，只按时长走。
            Assert.Equal(SkillChargeTrigger.None, SkillChargeRules.TriggerOf(StatusStat.StaminaRegenFlat));
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "skill:W13_A05a:stamina_regen_flat",
                Stat = StatusStat.StaminaRegenFlat,
                Value = 5f,
                MaxStacks = 1,
                Duration = 10f
            }, 0f);
            Assert.False(SkillChargeRules.TryConsumeFor(ledger, StatusStat.StaminaRegenFlat,
                SkillChargeTrigger.OutgoingAttack, 1f));
            Assert.Equal(5f, ledger.GetStat(StatusStat.StaminaRegenFlat, 9.9f), 4);
            Assert.Equal(0f, ledger.GetStat(StatusStat.StaminaRegenFlat, 10.1f), 4);
        }

        [Fact]
        public void Charges_AttackStaminaCost_MapsToOutgoingAttack_NotStaminaSpend()
        {
            // 定稿真值表的表头一行：折扣在 UseStamina 生效，但次数只被「出伤结算」扣
            // ⇒ 挂 OutgoingAttack，且**不**在 StaminaSpend 维（否则奔跑两步就把三次攻击折扣花光）。
            Assert.Equal(SkillChargeTrigger.OutgoingAttack, SkillChargeRules.TriggerOf(StatusStat.AttackStaminaCostPct));
            Assert.True(SkillChargeRules.ShouldConsume(StatusStat.AttackStaminaCostPct, SkillChargeTrigger.OutgoingAttack));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.AttackStaminaCostPct, SkillChargeTrigger.StaminaSpend));
            // 与老 stat 的分工：stamina_cost_pct 仍挂真实体力扣减维（两条不是同一件事）。
            Assert.Equal(SkillChargeTrigger.StaminaSpend, SkillChargeRules.TriggerOf(StatusStat.StaminaCostPct));
        }

        // ============================================================================================
        // 四、宿主接线源码锁（求和钳一次 / 扣次点 / Tick 挂载 / 两处复位）
        // ============================================================================================

        [Fact]
        public void Host_StaminaDiscount_SumsBothStats_ThenClampsOnce()
        {
            string passive = ReadSource("src", "PassiveRuntime.cs");
            string body = UseStaminaPrefixBody(passive);

            // 两条 stat 都进同一份 costPct（求和），且**只有一处** ComputeStaminaCost（= 只钳一次）。
            Assert.Equal(1, CountOf(body, "ComputeStaminaCost("));
            int sumAt = body.IndexOf("costPct += DdBuffs.Get(soul, StatusStat.AttackStaminaCostPct)", StringComparison.Ordinal);
            int clampAt = body.IndexOf("ComputeStaminaCost(", StringComparison.Ordinal);
            Assert.True(sumAt > 0, "求和行缺失：新 stat 的折扣读点必须与原 stamina_cost_pct 求和");
            Assert.True(sumAt < clampAt, "求和必须发生在钳制之前（顺序是命门）");
            Assert.Contains("StatusStat.StaminaCostPct", body);
        }

        [Fact]
        public void Host_ChargeConsume_IsAtOutgoingAttackDimension_AndNotInUseStamina()
        {
            // 扣次点唯一：出伤结算维（CombatPatches 攻击前缀）一处，与既有出伤维 stat 同处同口径。
            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Equal(1, CountOf(combat, "StatusStat.AttackStaminaCostPct"));
            Assert.Equal(1, CountOf(combat, "TryConsumeFor(soulAtk.Ledger, StatusStat.AttackStaminaCostPct,"));
            int consumeAt = combat.IndexOf("TryConsumeFor(soulAtk.Ledger, StatusStat.AttackStaminaCostPct", StringComparison.Ordinal);
            int speedAt = combat.IndexOf("TryConsumeFor(soulAtk.Ledger, StatusStat.AttackSpeedPct", StringComparison.Ordinal);
            Assert.True(consumeAt > 0, "出伤维扣次行缺失");
            Assert.True(speedAt > 0 && consumeAt > speedAt, "扣次点必须与 attack_speed_pct 同段（结算完之后）");

            // 折扣读点（UseStamina）**只读值、不扣次**：这是「奔跑吃折扣但不扣次」的登记边界。
            string body = UseStaminaPrefixBody(ReadSource("src", "PassiveRuntime.cs"));
            Assert.Equal(0, CountOf(body, "TryConsumeFor(soul.Ledger, StatusStat.AttackStaminaCostPct"));
        }

        [Fact]
        public void Host_TickStaminaRegen_FollowsHpRegenTemplate_AndNeverTouchesNativeTimer()
        {
            string body = SourceLockKit.ExtractMethodBody(ReadSource("src", "PassiveRuntime.cs"),
                "private static void TickStaminaRegen(Player player, SoulState soul, PassiveRuntimeState st, float dt, float now)");

            // ① stat ≤ 0 早退（负值不补）+ 累积器清零（与 HpRegen 同构）
            Assert.Contains("perSecond <= 0f", body);
            Assert.Contains("st.StaminaRegenAccum = 0f;", body);
            // ② 满体力早退省功（否则累积器无意义增长）
            Assert.Contains("player.GetStamina() >= player.GetMaxStamina()", body);
            // ③ 每秒累积：速率 × dt，且 dt 先钳非负（dt<0 不得倒扣）
            Assert.Contains("st.StaminaRegenAccum += perSecond * Mathf.Max(0f, dt);", body);
            // ④ 0.25s 一次落地，落地口是 AddStamina（原版自行钳上限）
            Assert.Contains("st.NextStaminaRegenAt = now + 0.25f;", body);
            Assert.Contains("player.AddStamina(st.StaminaRegenAccum);", body);
            // ⑤ 不碰原版自然回复的推迟计时器（直补只做加法）
            Assert.DoesNotContain("m_staminaRegenTimer", body);
            // ⑥ 零 try/catch（Gate b 双棘轮）
            Assert.DoesNotContain("try", body);
            Assert.DoesNotContain("catch", body);
        }

        [Fact]
        public void Host_TickStaminaRegen_IsMountedOnceInMainTick()
        {
            string passive = ReadSource("src", "PassiveRuntime.cs");
            // 声明 1 + 调用 1 = 2（多一处 = 有人私接第二个消费点）
            Assert.Equal(2, CountOf(passive, "TickStaminaRegen("));
            string tick = SourceLockKit.ExtractMethodBody(passive, "public static void Tick(Player player, SoulState soul, float dt)");
            Assert.Equal(1, CountOf(tick, "TickStaminaRegen(player, soul, st, dt, now);"));
            // 与 HpRegen 同段挂载（顺序紧随其后）
            int hpAt = tick.IndexOf("TickHpRegen(player, soul, st, dt, now);", StringComparison.Ordinal);
            int stAt = tick.IndexOf("TickStaminaRegen(player, soul, st, dt, now);", StringComparison.Ordinal);
            Assert.True(hpAt > 0 && stAt > hpAt, "TickStaminaRegen 必须紧跟 TickHpRegen 挂载");
        }

        [Fact]
        public void Host_StaminaRegenFields_AreZeroedAtDeathAndRebind()
        {
            string passive = ReadSource("src", "PassiveRuntime.cs");
            string death = SourceLockKit.ExtractBracedBlockAfter(passive, "if (player.IsDead())", "死亡分支");
            Assert.Contains("st.StaminaRegenAccum = 0f;", death);
            Assert.Contains("st.NextStaminaRegenAt = 0f;", death);

            string rebind = SourceLockKit.ExtractBracedBlockAfter(passive, "if (st.WasDead)", "重生重绑分支");
            Assert.Contains("st.StaminaRegenAccum = 0f;", rebind);
            Assert.Contains("st.NextStaminaRegenAt = 0f;", rebind);

            // 第三处：世界退出复位（规格补订 2026-12-08）——HpRegen 先例三处全清，防累积器跨世界残留。
            string exit = SourceLockKit.ExtractMethodBody(passive, "public static void ResetOnExitWorld()");
            Assert.Contains("st.StaminaRegenAccum = 0f;", exit);
            Assert.Contains("st.NextStaminaRegenAt = 0f;", exit);

            // 字段本体必须与 HpRegen 双字段并列（同一处登记，防止有人另开一份旁表）
            Assert.Contains("public float StaminaRegenAccum;", passive);
            Assert.Contains("public float NextStaminaRegenAt;", passive);
        }

        // ============================================================================================
        // 五、数据形状锁（W13_A05a 回涌 / W05_A04a 突进）
        // ============================================================================================

        [Fact]
        public void Data_W13A05a_HealThenFlatRegen_MultiplierRetired_AndDescReal()
        {
            SkillDefV3 def = FindShipped("W13_A05a");
            Assert.False(def.DescAuto, "W13_A05a 的 desc_auto 必须 false（手写 desc 已真实化）");
            Assert.Equal(2, def.Payloads.Count);

            SkillDefPayloadV3 heal = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.HealResource, heal.Kind);
            Assert.Equal("40", heal.Params["amount"]);   // [规格同步 · 2026-12-25 组合拳批] 20→40
            Assert.Equal("stamina", heal.Params["resource"]);

            SkillDefPayloadV3 buff = def.Payloads[1];
            Assert.Equal(SkillPayloadKind.ApplyBuff, buff.Kind);
            Assert.Equal(StaminaRegenFlatWire, buff.Params["stat"]);
            Assert.Equal("5", buff.Params["value"]);
            Assert.Equal("10", buff.Params["duration"]);
            // 乘率块（stamina_regen 15）必须已撤（两通道并存会把「每秒 +5 点」读成「+15% 乘率」）
            Assert.DoesNotContain("stamina_regen", buff.Params.Values);

            Assert.Equal("立即回复 40 点体力，并在随后 10 秒内每秒额外回复 5 点体力。", def.DisplayDesc);   // [组合拳批] 描述同步 20→40
            AssertDescHasNoPlaceholder(def.DisplayDesc);

            // 换包边界级改动只动字段：条数不变（防误删/误加）。
            Assert.Equal(1562, LoadShippedDefs().Count);
        }

        [Fact]
        public void Data_W05A04a_SwitchesToAttackStaminaCost_ThreeCharges_AndHookUntouched()
        {
            SkillDefV3 def = FindShipped("W05_A04a");
            Assert.False(def.DescAuto, "W05_A04a 的 desc_auto 必须 true→false（缺口占位文案已被真实 desc 替掉）");
            Assert.Single(def.Payloads);

            SkillDefPayloadV3 buff = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyBuff, buff.Kind);
            Assert.Equal(AttackStaminaCostWire, buff.Params["stat"]);
            Assert.Equal("-90", buff.Params["value"]);
            Assert.Equal("8", buff.Params["duration"]);
            Assert.Equal("1", buff.Params["max_stacks"]);
            Assert.Equal("3", buff.Params["attack_charges"]);
            // 老 stat 必须换掉（留着就是「8 秒内无限次」的旧强度）
            Assert.DoesNotContain("stamina_cost_pct", buff.Params.Values);

            Assert.Equal("向准星方向安全前冲 12 米（无敌短闪，可越过生物但不穿墙）；接下来 3 次攻击的体力消耗降低 90%，效果最多持续 8 秒。",
                def.DisplayDesc);
            AssertDescHasNoPlaceholder(def.DisplayDesc);

            // 禁动面：投送参数（位移距离 + 形态）逐位不变；handler 由 B5a 退役（形态改由 delivery_params.mode 承载）
            Assert.Equal(SkillSpecialHandler.None, def.SpecialHandler);
            Assert.Equal("12", def.DeliveryParams["distance"]);
            Assert.Equal("shadow_dash", def.DeliveryParams["mode"]);
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static void AssertDescHasNoPlaceholder(string desc)
        {
            Assert.False(string.IsNullOrEmpty(desc), "desc 为空");
            foreach (string word in new[] { "缺口", "占位", "待定", "近似", "【" })
            {
                Assert.DoesNotContain(word, desc);
            }
        }

        private static SkillDefV3 AutoDescDef(string wire, string value, string duration)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active };
            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = wire;
            buff.Params["value"] = value;
            buff.Params["duration"] = duration;
            def.Payloads.Add(buff);
            return def;
        }

        /// <summary>`PatchPassiveUseStamina` 的 Prefix 方法体（同名 Prefix 在文件里有多份 ⇒ 先定位到类锚点）。</summary>
        private static string UseStaminaPrefixBody(string passiveSource)
        {
            int classAt = passiveSource.IndexOf("class PatchPassiveUseStamina", StringComparison.Ordinal);
            Assert.True(classAt > 0, "未找到 PatchPassiveUseStamina");
            return SourceLockKit.ExtractMethodBody(passiveSource, "static void Prefix(Player __instance, ref float v)", classAt);
        }

        private static StatusHudEntry Entry(StatusStat stat, float value)
        {
            return new StatusHudEntry { Stat = stat, Value = value, Stacks = 1 };
        }

        private static StatusRequest ChargeRequest(string sourceKey, StatusStat stat, float value,
            int charges, float duration)
        {
            return new StatusRequest
            {
                SourceKey = sourceKey,
                Stat = stat,
                Value = value,
                MaxStacks = 1,
                Duration = duration,
                Charges = charges
            };
        }

        private static SkillDefV3 FindShipped(string id)
        {
            foreach (SkillDefV3 def in LoadShippedDefs())
            {
                if (def.SkillId == id) return def;
            }
            Assert.Fail("内置库里找不到定义：" + id);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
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

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
