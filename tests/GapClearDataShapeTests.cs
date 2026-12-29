using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 数据级缺口清零批（2026-12-08）· **数据形状锁**
    //
    // 为什么必须新开这组锁（不是预防性担忧，是 F2–F6 的实测缺口）：本批交的东西**全部是数据内容**
    // ——`empower.hit_radius` 填了没有、`condition` 挂在哪一块、`damage_redirect` 的五枚键是什么、
    // `attack_charges` 是不是 3、惰性旗标换成了真载荷没有。这些字段**没有任何一条既有测试在看内容**：
    //   · F2/F3/F4/F5 只管「定义能不能编译」→ 把 hit_radius 删掉、把 condition 删掉，全量零红；
    //   · F6 只管「黄码分码计数」→ 同上，一字不变；
    //   · D 波 F7 只锁 W16 那 7 条（数据批的既有先例，本文件是同一教训在 W01–W21 这批上的复刻）。
    // 所以本文件把「本批拍板后的长相」逐条钉住：多一个键、少一个键、条件挂错块、正负号反过来、话术留回去，
    // 都会在这里红一次，而不是等下一个人重新发现它又变回占位。
    //
    // 口径：全部读**随包内置库**（`CoreTableCatalog.BuiltinLibraryFiles[0]`）的 V3 定义原文，
    // 不读 C# 字面量——数据批的靶面就是那份 JSON。
    // ============================================================================================
    public sealed class GapClearDataShapeTests
    {
        private const string SlowConditionName = "slow";

        // ---------------------------------------------------------------- 1. 爆裂箭 / 爆裂弩（M4 载荷命中半径）
        [Theory]
        [InlineData("W07_A03a", 3)]
        [InlineData("W07_A03b", 5)]
        [InlineData("W08_A04a", 3)]
        public void EmpoweringBurstSkills_CarryHitRadiusThree(string skillId, int windowCount)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.NotNull(def.Empower);
            // 键值本身就是本批的交付物：0 = 未声明 = 逐位旧行为（只打被命中那一个），
            // 写回 0 或删键 ⇒ 「范围爆炸」这句话又变成空话。
            Assert.Equal(3f, def.Empower.HitRadius, 3);
            // 窗口语义不许被顺手改掉（改动半径不该动次数）
            Assert.Equal(windowCount, def.Empower.WindowCount);
            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.NotNull(def.Empower.AttackPayload);
            Assert.Equal(SkillPayloadKind.Damage, def.Empower.AttackPayload.Kind);
        }

        // ---------------------------------------------------------------- 2. 瞬步两档（P1-6 移动方向位移）
        [Fact]
        public void SharedBlink_FollowsInputDirection()
        {
            SkillDefV3 def = Find("SHARED_BLINK");
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.Equal("input_direction", def.DeliveryParams["distance_mode"]);
            Assert.Equal("16", def.DeliveryParams["distance"]);
        }

        [Fact]
        public void ShadowBlink_KeepsTraversalMode_AndFollowsInputDirection()
        {
            SkillDefV3 def = Find("W06_A05a");
            Assert.Equal(SkillDelivery.DashMove, def.Delivery);
            Assert.Equal("input_direction", def.DeliveryParams["distance_mode"]);
            // 幽影闪袭（无敌短闪、只穿怪不穿墙）由 `mode` 承载，与方向源是两件事：不许被方向改动挤掉
            Assert.Equal("shadow_dash", def.DeliveryParams["mode"]);
            Assert.Equal("14", def.DeliveryParams["distance"]);
        }

        // ---------------------------------------------------------------- 3. 铁壁（M5 次数型减伤）
        [Theory]
        [InlineData("W02_A07a")]
        [InlineData("W20_A07a")]
        public void IronWall_DamageReductionCarriesThreeCharges(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(3, def.Payloads.Count);
            SkillDefPayloadV3 block = def.Payloads[2];
            Assert.Equal(SkillPayloadKind.ApplyBuff, block.Kind);
            Assert.Equal("damage_taken_pct", block.Params["stat"]);
            // 减伤幅度没动（50 = 减伤 50%），只是多了「最多抵 3 次」
            // 标准分批 b 调值：减伤 50%/12s → 25%/6s（五五开；次数 3 不动）
            Assert.Equal("25", block.Params["value"]);
            Assert.Equal("6", block.Params["duration"]);
            Assert.Equal("3", block.Params["attack_charges"]);
            // 另外两块（防御/生命上限）**不带**次数：它们应当整段 12 秒有效
            Assert.False(def.Payloads[0].Params.ContainsKey("attack_charges"));
            Assert.False(def.Payloads[1].Params.ContainsKey("attack_charges"));
        }

        // ---------------------------------------------------------------- 4. 眩晕锤（P2-5 目标状态条件）
        [Theory]
        [InlineData("W03_A04a")]
        [InlineData("W21_A04a")]
        public void StunHammer_DamageOnlyOnAlreadySlowedTargets(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Equal(2, def.Payloads.Count);

            // 减速块必须**无条件**（否则「减速也要目标已减速」= 永远不生效）
            SkillDefPayloadV3 slow = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.ApplyDebuff, slow.Kind);
            Assert.Equal("slow", slow.Params["stat"]);
            Assert.True(slow.Condition == null || slow.Condition.Kind == SkillDefConditionKind.StatusEffect && slow.Condition.Params.Count == 0,
                "减速块不得带条件");

            // 伤害块带 target_debuff / slow，且与 W16_A02a 已落写法逐字同形（negate=false + params.name）
            SkillDefPayloadV3 dmg = def.Payloads[1];
            Assert.Equal(SkillPayloadKind.Damage, dmg.Kind);
            Assert.NotNull(dmg.Condition);
            Assert.Equal(SkillDefConditionKind.TargetDebuff, dmg.Condition.Kind);
            Assert.False(dmg.Condition.Negate);
            Assert.Equal(SlowConditionName, dmg.Condition.Params["name"]);
            Assert.Equal("2", dmg.Params["stagger"]);
        }

        // ---------------------------------------------------------------- 5. 荆棘领域（C3 伤害重定向）
        [Fact]
        public void ThornsDomain_RedirectsDamageToEnemies()
        {
            SkillDefV3 def = Find("W12_A09a");
            // 投送：荆棘领域 2026-12-21 改为开关型（尘拍板：与工坊领域同走 toggle 基础设施）
            // ⇒ v4 形态是 persistent_zone + toggle_origin="1"，且 duration 必须是 0（无限 = 无隐藏时限，
            // 与 D7 工坊领域同一条口径：写 duration 就是给开关加了个隐藏时限）。
            Assert.Equal(SkillDelivery.PersistentZone, def.Delivery);
            Assert.NotNull(def.DeliveryParams);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W12_A09a 缺 toggle_origin=1（开关型身份丢了）");
            string durationRaw;
            Assert.True(def.DeliveryParams.TryGetValue("duration", out durationRaw), "zone 层缺 duration 键（缺键=1s 缺省，等于给开关加隐藏时限）");
            Assert.Equal("0", durationRaw);
            // 荆棘领域不持续耗魂 ⇒ 不得出现任何 drain_*_pct 键（v3 源 toggle.drain_per_sec=0 折算不出键）
            Assert.False(def.DeliveryParams.ContainsKey("drain_spirit_pct"));
            Assert.False(def.DeliveryParams.ContainsKey("drain_hp_pct"));
            Assert.False(def.DeliveryParams.ContainsKey("drain_stamina_pct"));
            // [规格同步 · 2026-12-26 击杀节奏重设] Step1 回填：cost_spirit 1→15 / cd 1→10
            Assert.Equal(15f, def.CostSpirit);
            Assert.Equal(10f, def.Cd);

            Assert.Single(def.Payloads);
            SkillDefPayloadV3 redirect = def.Payloads[0];
            Assert.Equal(SkillPayloadKind.DamageRedirect, redirect.Kind);
            // 五枚键**恰好**这五枚（per_target_cap 已被 R3 撤销，写回来当場红）
            Assert.Equal(5, redirect.Params.Count);
            Assert.Equal("to_enemies", redirect.Params["redirect_mode"]);
            Assert.Equal("0.6", redirect.Params["ratio"]);
            Assert.Equal("8", redirect.Params["radius"]);
            Assert.Equal("4", redirect.Params["count"]);
            Assert.Equal("0", redirect.Params["self_take_pct"]);
            // 旧 apply_buff 减伤块必须删干净（否则「只受 40%」与「再减 25%」叠加，玩家看到的血量对不上文案）
            foreach (SkillDefPayloadV3 p in def.Payloads)
            {
                Assert.NotEqual(SkillPayloadKind.ApplyBuff, p.Kind);
            }
        }

        // ---------------------------------------------------------------- 6. 弩生盾（P1-10 伤害转护盾）
        [Fact]
        public void CrossbowShield_ConvertsDamageIntoShield()
        {
            SkillDefV3 def = Find("W08_A08a");
            SkillDefPayloadV3 block = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, block.Kind);
            Assert.Equal("life_shield_pct", block.Params["stat"]);
            // 标准分批 b 调值：30%/8s → 15%/4s（五五开）；[规格同步 · 2026-12-25 组合拳批] Step2 15→30
            Assert.Equal("30", block.Params["value"]);
            Assert.Equal("4", block.Params["duration"]);
            // B2 降级裁决：转换盾**不吃** shield_max_cap（恒吃 archetype 帽）；写了会被 compile 硬拒，
            // 本行同时防「有人补键绕过」与「有人把 stat 写回 shield_hp（一次盾占位）」
            Assert.False(block.Params.ContainsKey("shield_max_cap"));
            Assert.False(block.Params.ContainsKey("refresh"));
        }

        // ---------------------------------------------------------------- 7. 藤蔓缠绕（root + P2-5 条件）
        [Fact]
        public void VineSnare_SlowsAlways_AndRootsAlreadySlowedTargets()
        {
            SkillDefV3 def = Find("W17_A01a");
            Assert.Equal(3, def.Payloads.Count);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, def.Payloads[0].Kind);
            Assert.Equal("slow", def.Payloads[0].Params["stat"]);
            Assert.Equal(SkillPayloadKind.Damage, def.Payloads[1].Kind);

            SkillDefPayloadV3 root = def.Payloads[2];
            Assert.Equal(SkillPayloadKind.ApplyDebuff, root.Kind);
            Assert.Equal("root", root.Params["stat"]);
            // value=100 是真定身（SkillRootRules.RouteOf：≥100 才进清零组件，<100 退化成减速）
            Assert.Equal("100", root.Params["value"]);
            Assert.Equal("2", root.Params["duration"]);
            Assert.NotNull(root.Condition);
            Assert.Equal(SkillDefConditionKind.TargetDebuff, root.Condition.Kind);
            Assert.Equal(SlowConditionName, root.Condition.Params["name"]);

            // 惰性旗标必须**彻底退场**（全库 0 处）：留着就是「两条路径都以为对方在干活」
            Assert.Equal(0, CountInLibrary("dd_pending_w17_slow_to_root"));
        }

        // ---------------------------------------------------------------- 8. 重弩射击（P1-2 固定点数伤害）
        // 【标准分批 a · 2026-12-10】载荷 scale 随重表达变：W08_A01a 1.2×3.84=4.608 / W08_A01b 0.8×3.84=3.072
        // （根 3.84 → 1，乘积不变 ⇒ 伤害不漂）。本用例守的是 flat 通道，scale 只作同批锚点。
        // 【标准分批 b · 2026-12-10】164 负分调值再削两行：4.608 → 2.79 / 3.072 → 1.89
        // 【legacy 退役批·R1b · A11 甲折算 2026-12-11】flat 15（damage 块唯一免费权力，积分不读 flat）
        // 折进 scale：**+0.30**（锚 X_eff≈50 = SkillPower(18+1.8×lvl+6×环)×年份×精通×流派）
        // ⇒ 2.79 → 3.09 / 1.89 → 2.19，`flat` 键删。本锁从「守 flat 通道」翻面为「守折算后的 scale +
        // flat 键不得回添」（成长漂移与剩余积分转负已由尘签字）。
        [Theory]
        // [规格同步 · 2026-12-22 负分调值] 乙组赋能再削：W08_A01a 3.09 → 1.61 / W08_A01b 2.19 → 0.80
        [InlineData("W08_A01a", "1.61")]
        [InlineData("W08_A01b", "0.80")]
        public void HeavyCrossbow_AddsFlatPuncturePoints(string skillId, string scale)
        {
            SkillDefV3 def = Find(skillId);
            Assert.NotNull(def.Empower);
            SkillDefPayloadV3 payload = def.Empower.AttackPayload;
            Assert.NotNull(payload);
            Assert.Equal(SkillPayloadKind.Damage, payload.Kind);
            Assert.Equal(scale, payload.Params["scale"]);
            // A11 甲折算：固定加伤份额已折入 scale 计价面；flat 键回添 = 又一份免费权力（双重计费）
            Assert.False(payload.Params.ContainsKey("flat"), skillId + " 的 flat 键已随 A11 折算退役，禁回添");
        }

        // ---------------------------------------------------------------- 9. 魂力箭（P1-1 负值 = 翻倍）
        [Fact]
        public void SpiritArrow_DoublesSpiritCost_NegativeIsTheSignal()
        {
            SkillDefV3 def = Find("W07_A09a");
            // 片 4a-2 搬库：开关期承载搬到 zone 层（v4 无 toggle 层，B15 过渡）
            Assert.Null(def.Toggle);
            string origin;
            Assert.True(def.DeliveryParams.TryGetValue(SkillParamRules.ToggleOriginParamKey, out origin) && origin == "1",
                "W07_A09a 缺 toggle_origin=1（开关型身份丢了）");
            Assert.Equal(2, def.Payloads.Count);
            SkillDefPayloadV3 cost = def.Payloads[1];
            Assert.Equal(SkillPayloadKind.ApplyBuff, cost.Kind);
            Assert.Equal("spirit_cost_pct", cost.Params["stat"]);
            // **负值 = 翻倍**（P1-1）；写成 +100 会被当成「魂耗按 0 折」⇒ 意思正好反了，本条专抓正负号
            Assert.Equal("-100", cost.Params["value"]);
            // 不写 duration ⇒ 跟随开关（P1-12：开关技 + 自身 + 未写 duration = ∞，关断即摘）；
            // 写了 duration 就变成「开 5 秒后魂耗恢复、伤害加成还在」的半截态。
            Assert.False(cost.Params.ContainsKey("duration"));
        }

        // ---------------------------------------------------------------- 10. 缴械（P0-5 开关承载 on-hit）
        [Fact]
        public void Disarm_ToggleCarriesRealOnHitSlow()
        {
            SkillDefV3 def = Find("W05_A05a");
            // 开关型 on-hit：效果只能挂在 empower 上（toggle 关断时 M3 会把同 skillId 的 empower 账本摘掉）
            Assert.Equal(SkillDelivery.Empower, def.Delivery);
            Assert.Empty(def.Payloads);   // 惰性旗标块已退场
            // 片 4a-2 搬库：本条属「8 条 empower+toggle」——v4 走 empower 窗口，**没有 zone 层**
            // ⇒ toggle 层整体消失（Q12 已拍：姿态扣魂行为丢弃，登记「无域活性」），活性由 empower 窗口承载。
            Assert.Null(def.Toggle);
            Assert.False(def.DeliveryParams.ContainsKey(SkillParamRules.ToggleOriginParamKey),
                "empower+toggle 行不应有 zone 层标记（B15/§11：这 8 行不进域活性账本）");

            Assert.NotNull(def.Empower);
            // Q12 拍板：either/0 → count 20 次（与断筋的时间型姊妹 W05_A05b 只差窗口类型）
            Assert.Equal(SkillDefWindowType.Count, def.Empower.WindowType);
            Assert.Equal(20, def.Empower.WindowCount);
            Assert.Equal(0f, def.Empower.WindowTime, 3);
            SkillDefPayloadV3 onHit = def.Empower.AttackPayload;
            Assert.NotNull(onHit);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, onHit.Kind);
            Assert.Equal("slow", onHit.Params["stat"]);
            // 标准分批 b 调值：50%/3s → 35%/2s（形状不动，只削数值与时长）
            Assert.Equal("35", onHit.Params["value"]);
            // [规格同步 · 2026-12-25 组合拳批] Step2 empower.attack_payload duration 2→3.071
            Assert.Equal("3.071", onHit.Params["duration"]);
            Assert.Equal(0, CountInLibrary("w05_attack_slow"));
        }

        // ---------------------------------------------------------------- 11. 种植两条（旗标名 = 宿主字面量锚点）
        // 这两条的旗标**名字带 dd_pending_ 但早已在用**（WorldHookRuntime 的 TryConsumeFlag）。
        // 本批实测的失效模式：只改数据不改宿主（或反过来）= 双侧静默失效（技能照样扣魂扣 CD，就是不种地）。
        // 因此这里锁的是**两侧一致**：数据写的旗标名必须先出现在宿主源码的 TryConsumeFlag 调用里。
        [Theory]
        [InlineData("W17_A04a", "dd_pending_w17_bulk_plant")]
        [InlineData("W17_A07a", "dd_pending_w17_simple_plant")]
        public void PlantSkills_FlagMatchesHostConsumer(string skillId, string expectedFlag)
        {
            SkillDefV3 def = Find(skillId);
            SkillDefPayloadV3 only = Assert.Single(def.Payloads);
            Assert.Equal(SkillPayloadKind.SetCooldownOrFlag, only.Kind);
            Assert.Equal(expectedFlag, only.Params["flag"]);

            string host = ReadSource("src", "WorldHookRuntime.cs");
            Assert.Contains("TryConsumeFlag(ctx.Soul, \"" + expectedFlag + "\"", host);
        }

        // ---------------------------------------------------------------- 12. 断筋（单块流血 = 拍板现状）
        [Theory]
        [InlineData("W02_A05a")]
        [InlineData("W20_A05a")]
        public void TendonRend_KeepsSingleBleedBlock(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.Empty(def.Payloads);   // 开关型：载荷全在 empower 攻击位
            Assert.NotNull(def.Empower);
            SkillDefPayloadV3 dot = def.Empower.AttackPayload;
            Assert.NotNull(dot);
            Assert.Equal(SkillPayloadKind.Dot, dot.Kind);
            Assert.Equal("slash", dot.Params["type"]);
            Assert.Equal("6", dot.Params["duration"]);
            // 「命中同时减速」已被拍板**不做**：第二块若被谁补回来，本行立刻红（单块载荷是现状正确）
            // 片 4a-2 搬库：这两条属「8 条 empower+toggle」⇒ 无 zone 层、无 toggle 层（Q12 折成 empower 窗口）
            Assert.Null(def.Toggle);
            Assert.Equal(SkillDefWindowType.Time, def.Empower.WindowType);
            Assert.Equal(20f, def.Empower.WindowTime, 3);
            Assert.False(def.DeliveryParams.ContainsKey(SkillParamRules.ToggleOriginParamKey));
        }

        // ---------------------------------------------------------------- 13. 文案：缺口话术归零 + desc_auto 原样
        private static readonly string[] TouchedIds =
        {
            "W02_A05a", "W02_A07a", "W03_A04a", "W05_A05a", "W06_A05a", "SHARED_BLINK",
            "W07_A03a", "W07_A03b", "W07_A09a", "W08_A01a", "W08_A01b", "W08_A04a", "W08_A08a",
            "W12_A09a", "W15_A08a", "W17_A01a", "W17_A04a", "W17_A07a", "W20_A05a", "W20_A07a", "W21_A04a",
        };

        private static readonly string[] ForbiddenWording =
        {
            "缺口", "占位", "部分支持", "待定", "未落", "未实装", "待机制", "惰性",
        };

        public static IEnumerable<object[]> TouchedIdCases()
        {
            foreach (string id in TouchedIds) yield return new object[] { id };
        }

        [Theory]
        [MemberData(nameof(TouchedIdCases))]
        public void TouchedDefinition_HasNoPlaceholderWording(string skillId)
        {
            SkillDefV3 def = Find(skillId);
            Assert.False(string.IsNullOrWhiteSpace(def.DisplayDesc), skillId + " 的 display_desc 为空");
            foreach (string word in ForbiddenWording)
            {
                Assert.False(def.DisplayDesc.Contains(word),
                    skillId + " 的 display_desc 仍含缺口话术「" + word + "」：" + def.DisplayDesc);
            }
        }

        [Theory]
        [InlineData("W20_A07a")]
        [InlineData("W21_A04a")]
        [InlineData("W12_A09a")]
        [InlineData("W20_A05a")]
        public void HandWrittenDescriptions_KeepDescAutoFalse(string skillId)
        {
            // 这四条是手写文案（玩家读的就是 display_desc）；desc_auto 翻成 true 会让自动生成串把
            // 内部键名/标记写进 tooltip ⇒ 本批一律保持 false
            Assert.False(Find(skillId).DescAuto);
        }

        // ---------------------------------------------------------------- 14. 全库：惰性旗标残留
        [Fact]
        public void Library_HasNoLazyPendingFlagsLeft()
        {
            // 本批清零后，全库仍带 `dd_pending_` 前缀的只剩三类，且都不是「惰性占位」：
            //   ① `dd_pending_w17_bulk_plant` / `dd_pending_w17_simple_plant` —— **活的**：WorldHookRuntime
            //      的 TryConsumeFlag 正在消费（名字带 pending 是历史命名债，改名需数据+宿主+生成器+测试同批，
            //      归「命名债」单；本条上诉 11 号用例已锁住两侧一致）；
            //   ② `dd_pending_w18_boomerang` —— 已拍板**延后**（回旋飞盾属机制级缺口，见本批施工报告挂账表）。
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "dd_pending_w17_bulk_plant", "dd_pending_w17_simple_plant", "dd_pending_w18_boomerang",
            };
            var found = new SortedSet<string>(StringComparer.Ordinal);
            string text = File.ReadAllText(LibraryPath(), Encoding.UTF8);
            int at = 0;
            while (true)
            {
                at = text.IndexOf("dd_pending_", at, StringComparison.Ordinal);
                if (at < 0) break;
                int end = at;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
                string flag = text.Substring(at, end - at);
                if (!allowed.Contains(flag)) found.Add(flag);
                at = end;
            }
            Assert.True(found.Count == 0, "内置库仍有惰性占位旗标：" + string.Join(" / ", found));
        }

        // ============================================================================================
        // 夹具
        // ============================================================================================
        private static SkillDefV3 Find(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal)) return defs[i];
            }
            Assert.Fail("内置库找不到技能：" + skillId);
            return null;
        }

        private static int CountInLibrary(string needle)
        {
            string text = File.ReadAllText(LibraryPath(), Encoding.UTF8);
            int count = 0, at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string LibraryPath()
        {
            return Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = LibraryPath();
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            return result.Defs;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
