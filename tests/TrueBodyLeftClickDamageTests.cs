using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // T5-pre（真身左键出伤，P0 死链）：真身期「empower 型怪物技 → 徒手真攻 → 载荷消费」三段锁。
    //
    // 死链事实（本单已逐环坐实，行号见工单报告）：
    //   `PatchSoulAttackGate.Prefix`（Humanoid.StartAttack）真身期整段 `return false`
    //   → 原版唯一的 Attack 实例工厂被拦死 → `Character.Damage` 永不发生
    //   → empower 载荷的唯一消费点 `PatchCombatEmpowerHit`（Postfix）永不执行。
    //   而 empower / swing_launch 的施放语义是「只上窗口、不打伤害」⇒ 那 30 条兽/Boss 绑定按键永远零伤害。
    //
    // 本文件的锁（三层，缺一层都可能「改了个不生效的修法」）：
    //   ① 判据层：`TrueBodyAttackGateRules.Decide` 三态真值表（真身 ∧ 等真实命中 ∧ 徒手 = 放行）；
    //   ② 数据层：13 只左键绑定的**真实内置库定义**确实是 empower 且武器过滤只认 unarmed
    //      （⇒ 真身期放行的那一拳正是它们唯一的载荷入口）；
    //   ③ 消费层：按宿主**逐参数相同**的方式 Arm 之后，一次 `attackSkillType=Unarmed` 的命中消费 1 次并带
    //      载荷计划，`attackSkillType=Clubs`（真武器）命中消费 0 次；
    //   ④ 接线层：`PatchSoulAttackGate.Prefix` 真的调用 Core 判据 + 徒手判据走引用比较 + 旧的整段早退不再存在。
    // ============================================================================================
    // 测试隔离（与 main `28057a4` 的 P0 热修同口径）：本类写的是**跨类共享静态**——`SkillEmpowerPayloadRegistry`
    // （赋能载荷旁表）与 `SkillEmpowerRuntime`（赋账本）。与集合外用例并行会互踩（首跑红、复跑绿）⇒
    // 必须归进既有的 "StaticRuntimeState" 串行集合（与 SkillEmpowerRulesTests / EmpowerHitRadiusTests 同集合）。
    [Collection("StaticRuntimeState")]
    public sealed class TrueBodyLeftClickDamageTests : System.IDisposable
    {
        /// <summary>测试卫生：两个全局静态每个用例后清场（与同集合其他类同口径）。</summary>
        public void Dispose()
        {
            SkillEmpowerRuntime.ClearAll();
            SkillEmpowerPayloadRegistry.Clear();
        }
        // 13 只「左键 = empower」的真身武魂（= 本单 P0 清单；数据锁逐只校验，不靠注释背书）
        private static readonly string[] EmpowerLeftClickSouls =
        {
            "B01", "B03", "B06", "B07", "B10", "B14", "B15",
            "B17", "B19", "B20", "B23", "B25", "B28"
        };

        // ---------- ① 判据层：三态真值表 ----------

        [Fact]
        public void Decide_NotInTrueBody_PassesThrough()
        {
            // 非真身接管期：不表态（交回原有武魂门 = 逐字节旧行为），徒手/持械都不影响
            Assert.Equal(TrueBodyAttackGate.PassThrough,
                TrueBodyAttackGateRules.Decide(false, false, false));
            Assert.Equal(TrueBodyAttackGate.PassThrough,
                TrueBodyAttackGateRules.Decide(false, true, true));
            Assert.Equal(TrueBodyAttackGate.PassThrough,
                TrueBodyAttackGateRules.Decide(false, false, true));
        }

        [Fact]
        public void Decide_TrueBody_EmpowerBinding_BareHanded_AllowsUnarmedHit()
        {
            // 本单的修法面：真身 ∧ 本键怪物技等真实命中 ∧ 手持徒手件 ⇒ 放行这一拳
            Assert.Equal(TrueBodyAttackGate.AllowUnarmedHit,
                TrueBodyAttackGateRules.Decide(true, true, true));
        }

        [Fact]
        public void Decide_TrueBody_EmpowerBinding_HoldingWeapon_StillBlocked()
        {
            // M5-03 S2「真身期禁武器操作」不变：手持真武器/工具照旧拦
            Assert.Equal(TrueBodyAttackGate.Block,
                TrueBodyAttackGateRules.Decide(true, true, false));
        }

        [Fact]
        public void Decide_TrueBody_NonEmpowerBinding_BlockedEvenBareHanded()
        {
            // instant/projectile 等自投送载荷的技能不需要真实命中 ⇒ 真身期徒手也照旧拦
            // （否则 9 只 instant 左键兽会平白多出一拳的伤害与耐力开销）
            Assert.Equal(TrueBodyAttackGate.Block,
                TrueBodyAttackGateRules.Decide(true, false, true));
            Assert.Equal(TrueBodyAttackGate.Block,
                TrueBodyAttackGateRules.Decide(true, false, false));
        }

        [Fact]
        public void DeliveryWaitsForRealHit_OnlyEmpowerAndSwingLaunch()
        {
            Assert.True(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.Empower));

            // 其余 delivery 在施放时就自己投送载荷（SkillPrimitiveRunner 的 switch 各自调 ExecutePayloads/生成组件），
            // 不依赖真实命中 ⇒ 必须恒 false，否则真身期会凭空放开一批「本来不需要出拳」的技能。
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.Instant));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.Projectile));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.ChainJump));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.DashMove));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.PersistentZone));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.ChannelHold));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.ReactiveWindow));
            Assert.False(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.None));
        }

        [Fact]
        public void SoulNeedsRealHit_Rationale_B26HasOnlySlotEmpower()
        {
            // 判据域为「魂」而不是「本键」的**数据事实**：B26 的唯一 empower 绑在槽 2（左/右都是 instant）
            // ⇒ 若按本键判，B26 槽 2 开的窗口永远等不到命中。这条用例把理由钉在数据上，防有人把判据改回按本键。
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var byId = new Dictionary<string, SkillDefV3>();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && !string.IsNullOrEmpty(defs[i].SkillId)) byId[defs[i].SkillId] = defs[i];
            }

            TrueBodyInputBinding? left = TrueBodyInputRules.LeftSkill("B26");
            TrueBodyInputBinding? right = TrueBodyInputRules.RightSkill("B26");
            Assert.True(left != null && right != null);
            Assert.NotEqual(SkillDelivery.Empower, byId[left.Value.SkillId].Delivery);
            Assert.NotEqual(SkillDelivery.Empower, byId[right.Value.SkillId].Delivery);

            int empowerSlots = 0;
            for (int slot = 1; slot <= TrueBodyInputRules.MonsterSlotCount; slot++)
            {
                TrueBodyInputBinding? b = TrueBodyInputRules.SlotBinding("B26", slot);
                if (b == null || b.Value.IsMechanic || string.IsNullOrEmpty(b.Value.SkillId)) continue;
                SkillDefV3 def;
                if (!byId.TryGetValue(b.Value.SkillId, out def)) continue;
                if (def.Delivery == SkillDelivery.Empower) empowerSlots++;
            }
            Assert.Equal(1, empowerSlots);
        }


        // ---------- ② 数据层：13 只左键绑定 = empower ∧ 武器过滤只认 unarmed ----------

        [Fact]
        public void ThirteenEmpowerLeftClicks_AreEmpowerAndAcceptOnlyUnarmed()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            var byId = new Dictionary<string, SkillDefV3>();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && !string.IsNullOrEmpty(defs[i].SkillId)) byId[defs[i].SkillId] = defs[i];
            }

            var checkedIds = new List<string>();
            for (int i = 0; i < EmpowerLeftClickSouls.Length; i++)
            {
                string soulId = EmpowerLeftClickSouls[i];
                TrueBodyInputBinding? binding = TrueBodyInputRules.LeftSkill(soulId);
                Assert.True(binding != null, soulId + " 缺真身输入映射（BuildMaps 被改？）");
                string skillId = binding.Value.SkillId;
                Assert.False(string.IsNullOrEmpty(skillId), soulId + " 左键绑定是缺口位（本单清单已失效，需重核）");

                SkillDefV3 def;
                Assert.True(byId.TryGetValue(skillId, out def), soulId + " 左键 " + skillId + " 不在随包内置库里");
                Assert.Equal(SkillDelivery.Empower, def.Delivery);
                Assert.NotNull(def.Empower);
                Assert.NotNull(def.Empower.AttackPayload);
                Assert.True(def.Payloads == null || def.Payloads.Count == 0,
                    soulId + " 左键 " + skillId + " 竟自带 payloads：施放即出伤的话本单前提不成立，需重核");

                // 武器过滤必须只认 unarmed：放行的那一拳（m_skill=Unarmed=11）才可能携带载荷，
                // 而「手持真武器的一击」（例 Clubs=3）必须判不合格 —— 否则修法会把载荷挂到武器命中上。
                WeaponFilterSpec spec = SkillWeaponFilterRules.Resolve(def.WeaponFilter);
                Assert.True(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed, 0),
                    soulId + " 左键 " + skillId + " 的武器过滤不认 unarmed，徒手命中携带不了载荷");
                Assert.True(SkillWeaponFilterRules.Match(spec, SkillEmpowerRules.WeaponSkillUnarmed, 3),
                    soulId + " 左键 " + skillId + " 的武器过滤声明了 hands 门（itemType 变化会改变判定，需补端内取证）");
                Assert.False(SkillWeaponFilterRules.Match(spec, 3, 0),
                    soulId + " 左键 " + skillId + " 的武器过滤放行了真武器（Clubs），与「徒手例外」的前提冲突");

                checkedIds.Add(skillId);
            }

            Assert.Equal(EmpowerLeftClickSouls.Length, checkedIds.Count);
        }

        // ---------- ③ 消费层：徒手命中消费载荷、真武器命中不消费 ----------

        [Fact]
        public void UnarmedHit_ConsumesEmpowerPayload_RealWeaponHitDoesNot()
        {
            SkillDefV3 def = RequireDef("B01_A01a");
            const int owner = 9701;
            try
            {
                // 完全照宿主 SkillPrimitiveRunner 的 Empower 分支喂参数（Arm 的五样事实：skillId / order /
                // empower 块 / 载荷计划 / 武器过滤快照）
                SkillPrimitivePlan payloadPlan = RegisterAndGetPayloadPlan(def);
                Assert.NotNull(payloadPlan);
                Assert.True(payloadPlan.Payloads != null && payloadPlan.Payloads.Count > 0,
                    "attack_payload 计划必须至少带一条载荷（否则 O 窗口即使被消费也不出伤）");

                Assert.True(SkillEmpowerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                    SkillWeaponFilterRules.Resolve(def.WeaponFilter), 0f));

                var carry = new List<SkillEmpowerState>();

                // 真武器命中（Clubs=3）：窗口不得被扣次、不得携带
                Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(
                    owner, 0f, 3, 0, carry));
                SkillEmpowerState peeked;
                Assert.True(SkillEmpowerRuntime.TryPeek(owner, def.SkillId, 0f, out peeked));
                Assert.Equal(4, peeked.Remaining);   // 原样没动

                // 徒手命中（Unarmed=11）：这一次就是真身左键那一拳 —— 消费 1 次并携带载荷计划
                Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(
                    owner, 0f, SkillEmpowerRules.WeaponSkillUnarmed, 0, carry));
                Assert.Same(payloadPlan, carry[0].AttackPayloadPlan);
                Assert.True(SkillEmpowerRuntime.TryPeek(owner, def.SkillId, 0f, out peeked));
                Assert.Equal(3, peeked.Remaining);
            }
            finally
            {
                SkillEmpowerRuntime.ClearAll();
                SkillEmpowerPayloadRegistry.Clear();
            }
        }

        [Fact]
        public void AllThirteenSouls_PayloadPlanRegistered_AndConsumedByUnarmedHits()
        {
            // 逐只验：13 只的左键 empower 载荷都能编译成计划，且 `window_count=4` 的徒手消耗节奏成立
            // （第 1-4 拳各携带一次，第 5 拳不再携带 —— 这正是「左键出伤」期望的节奏）。
            const int owner = 9702;
            try
            {
                for (int i = 0; i < EmpowerLeftClickSouls.Length; i++)
                {
                    string soulId = EmpowerLeftClickSouls[i];
                    TrueBodyInputBinding? binding = TrueBodyInputRules.LeftSkill(soulId);
                    Assert.True(binding != null);
                    SkillDefV3 def = RequireDef(binding.Value.SkillId);

                    SkillPrimitivePlan payloadPlan = RegisterAndGetPayloadPlan(def);
                    Assert.True(payloadPlan != null, soulId + " 的 attack_payload 计划编译失败（载荷永不发射）");

                    Assert.True(SkillEmpowerRuntime.Arm(owner, def.SkillId, 1, def.Empower, payloadPlan,
                        SkillWeaponFilterRules.Resolve(def.WeaponFilter), 0f), soulId + " 赋能武装被拒");

                    var carry = new List<SkillEmpowerState>();
                    for (int hit = 1; hit <= 4; hit++)
                    {
                        Assert.Equal(1, SkillEmpowerRuntime.CollectCarryHits(
                            owner, 0f, SkillEmpowerRules.WeaponSkillUnarmed, 0, carry));
                        Assert.Same(payloadPlan, carry[0].AttackPayloadPlan);
                    }
                    // 窗口用尽：第 5 拳不再携带（下一次按键会 refresh 重新武装）
                    Assert.Equal(0, SkillEmpowerRuntime.CollectCarryHits(
                        owner, 0f, SkillEmpowerRules.WeaponSkillUnarmed, 0, carry));

                    SkillEmpowerRuntime.ClearAll();
                }
            }
            finally
            {
                SkillEmpowerRuntime.ClearAll();
                SkillEmpowerPayloadRegistry.Clear();
            }
        }

        // ---------- ④ 接线层：宿主真的调用 Core 判据 ----------

        [Fact]
        public void PatchSoulAttackGate_Prefix_CallsCoreGate_AndNoLongerBlocksEverything()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string prefix = SourceLockKit.ExtractMethodBody(source,
                "static bool Prefix(Humanoid __instance, Character target, bool secondaryAttack)");
            string code = SourceLockKit.StripComments(prefix);

            Assert.Contains("TrueBodyAttackGateRules.Decide(", code);
            Assert.Contains("IsHoldingVanillaUnarmed(", code);
            Assert.Contains("TrueBodyAttackGate.AllowUnarmedHit", code);
            Assert.Contains("TrueBodyAttackGate.Block", code);

            // B3/K9（口径卡 §四 / 规格 §2.7，L-28b 同步）：禁掉玩家本体攻击 ⇒ 第二参**恒 false**
            // （不再传 trueBodyActive && SoulNeedsRealHit(...)）；SoulNeedsRealHit 方法本体保留（N-09 锁）。
            Assert.DoesNotContain("SoulNeedsRealHit(", code);
            Assert.True(PrefixSecondArgIsConstantFalse(code),
                "Prefix 传给 Decide 的第二参必须是常量 false（K9 禁本体，徒手例外一起退场）");

            // 旧的「真身期整段 return false」不得复活（它就是本单的死链入口）
            Assert.DoesNotContain("TrueBodyInput.IsActive) return false;", code);
        }

        /// <summary>
        /// L-28b 辅助不变量：Decide(…) 的实参里第二参为字面量 false（K9 口径）。
        /// 只截到第三个实参 IsHoldingVanillaUnarmed(p) 之前，避开其余代码干扰。
        /// </summary>
        private static bool PrefixSecondArgIsConstantFalse(string code)
        {
            int decideAt = code.IndexOf("TrueBodyAttackGateRules.Decide(", StringComparison.Ordinal);
            if (decideAt < 0) return false;
            int unarmedAt = code.IndexOf("IsHoldingVanillaUnarmed(p)", decideAt, StringComparison.Ordinal);
            if (unarmedAt < 0) return false;
            string between = code.Substring(decideAt, unarmedAt - decideAt);
            return between.Contains("trueBodyActive") && between.Contains("false")
                && !between.Contains("SoulNeedsRealHit");
        }

        [Fact]
        public void PatchSoulAttackGate_BareHandCheck_UsesReferenceComparison()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillSystem.cs"));
            string body = SourceLockKit.ExtractMethodBody(source, "internal static bool IsHoldingVanillaUnarmed(Player p)");
            string code = SourceLockKit.StripComments(body);

            Assert.Contains("m_unarmedWeapon", code);
            Assert.Contains("ReferenceEquals(", code);
            Assert.Contains("GetCurrentWeapon()", code);
            // 形状锁（防「恒真假修」）：整句必须是引用比较的**直接返回**——写成 `return true;` 这类
            // 宽松化形态会立刻变红（那等于真身期彻底放开武器操作，与 M5-03 S2 冲突）。
            Assert.Contains("return ReferenceEquals(p.GetCurrentWeapon(), p.m_unarmedWeapon.m_itemData);", code);

            // 判据必须落在「绑定表的左/右键」上（不得改读槽位表：槽技不是左/右键输入）
            string bindingBody = SourceLockKit.ExtractMethodBody(source,
                "internal static bool BindingWaitsForRealHit(string soulId, bool secondaryAttack)");
            string bindingCode = SourceLockKit.StripComments(bindingBody);
            Assert.Contains("TrueBodyInputRules.RightSkill(soulId)", bindingCode);
            Assert.Contains("TrueBodyInputRules.LeftSkill(soulId)", bindingCode);
            Assert.Contains("PlanWaitsForRealHit(", bindingCode);
            Assert.Contains("TrueBodyAttackGateRules.DeliveryWaitsForRealHit(", SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(source, "internal static bool PlanWaitsForRealHit(string skillId)")));

            // 判据域 = 魂：必须扫到槽 1-6（B26 的唯一 empower 在槽 2，只扫左/右会漏）
            string soulBody = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(source, "internal static bool SoulNeedsRealHit(string soulId)"));
            Assert.Contains("TrueBodyInputRules.SlotBinding(soulId, slot)", soulBody);
            Assert.Contains("TrueBodyInputRules.MonsterSlotCount", soulBody);
        }

        [Fact]
        public void TrueBodyInput_ExposesActiveSoulId()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "TrueBodyInput.cs"));
            string code = SourceLockKit.StripComments(source);
            Assert.Contains("public static string ActiveSoulId => IsActive ? s_soulId : \"\";", code);
        }

        [Fact]
        public void ToWire_NamesAreStable()
        {
            // 端内探针/日志读这三列判修法是否生效，名字不得改（改了 = regression.ps1 的 f30 门禁静默失效）
            Assert.Equal("pass", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.PassThrough));
            Assert.Equal("allow_unarmed", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.AllowUnarmedHit));
            Assert.Equal("block", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.Block));
        }

        [Fact]
        public void Probe_DdTrueInput_PrintsGateFacts()
        {
            // 端内取证面：真身门禁必须可读。B3/K9（T-11，N-08 同步）：探针是独立重算，必须与 Prefix 同源把第二参改恒 false。
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ConsoleCommands.cs"));
            string code = SourceLockKit.StripComments(source);
            Assert.Contains("gate=", code);
            Assert.Contains("PatchSoulAttackGate.IsHoldingVanillaUnarmed(p)", code);
            Assert.Contains("TrueBodyAttackGateRules.ToWire(", code);
            Assert.DoesNotContain("PatchSoulAttackGate.SoulNeedsRealHit(soulId)", code);
            int probeDecide = code.IndexOf("TrueBodyAttackGateRules.Decide(", StringComparison.Ordinal);
            Assert.True(probeDecide >= 0, "dd_trueinput 的 gate 回显必须走 Core 三态判据");
            int probeUnarmed = code.IndexOf("bareHanded)", probeDecide, StringComparison.Ordinal);
            Assert.True(probeUnarmed > probeDecide, "探针 Decide 第三参必须是 bareHanded");
            string between = code.Substring(probeDecide, probeUnarmed - probeDecide);
            Assert.Contains("trueBodyActive", between);
            Assert.Contains("false", between);
            Assert.DoesNotContain("SoulNeedsRealHit", between);
        }

        [Fact]
        public void RegressionF30_LocksGateBlock_AfterK9()
        {
            // runbook 同源锁（B3/K9，L-28c 预留口子同步）：原 T5-pre 断言（gate=allow_unarmed / 空手 start=True）
            // 按新口径**反转**为 gate=block / 空手 start=False——不是删断言，而是行为面依然被探针读数＋行为双向钉住。
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "dev", "regression.ps1"));
            Assert.Contains("Assert 'f30 truebody gate block (K9)' $f30Input 'gate=block'", source);
            Assert.Contains("Assert 'f30 trueinput bare-hand' $f30Input 'bare=1'", source);
            Assert.Contains("Assert 'f30 attack bare-hand blocked' (RunCmd 'dd_attack') 'start=False'", source);
            Assert.DoesNotContain("gate=allow_unarmed", source);
            Assert.DoesNotContain("Assert 'f30 attack bare-hand start' (RunCmd 'dd_attack') 'start=True'", source);
            Assert.DoesNotContain("Assert 'f30 attack disabled during truebody'", source);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>
        /// 按宿主同一入口注册 attack_payload 旁表并取回计划：`SkillEmpowerPayloadRegistry.Register` 只接受
        /// 「delivery=empower 且有 attack_payload」的定义（与本用例的前提完全同口径），不另写编译配方。
        /// </summary>
        private static SkillPrimitivePlan RegisterAndGetPayloadPlan(SkillDefV3 def)
        {
            var diagnostics = new List<string>();
            SkillEmpowerPayloadRegistry.Register(new[] { def }, diagnostics, null);
            Assert.True(diagnostics.Count == 0,
                "载荷旁表注册出现诊断（计划编译失败）: " + (diagnostics.Count > 0 ? diagnostics[0] : ""));
            return SkillEmpowerPayloadRegistry.PlanOf(def.SkillId);
        }

        private static SkillDefV3 RequireDef(string skillId)
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && string.Equals(defs[i].SkillId, skillId, System.StringComparison.Ordinal))
                    return defs[i];
            }
            Assert.Fail("随包内置库里找不到 " + skillId);
            return null;
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入: " + result.Error);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
