using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 兽武魂真身重做 B3 离线锁（B 面：宿主接线 + Boss 零波及 + K9 + 去随机）
    //   · O-13 去随机按存在性取第一个＋BeastAttackRuntime 禁 Random.Range
    //   · O-14 禁本体攻击 Prefix 第二参恒 false（＋Core 三态不动 O-15）
    //   · O-16 废中键 / 兽槽键（只左键有效；Tick 两鼠标分支留闸内给 Boss）
    //   · O-17 ★Boss 零波及守卫（全 8 只 S：AppliesTo=false＋门恒 Block＋29 机制＋14 借行）
    //   · O-24 flush 走 CastTemplateAttack（单一执行/发送点）
    //   · O-25 首个 Attack 在闸内＋缓冲读兽侧闸后＋M-6 宿主三守卫
    // ============================================================================================
    public sealed class TrueBodyReworkB3WiringLockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadCode(string relPath)
        {
            string raw = File.ReadAllText(Path.Combine(RepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));
            return SourceLockKit.StripComments(raw).Replace("\r\n", "\n");
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }

        private static string MethodBody(string code, string signature)
        {
            return SourceLockKit.ExtractMethodBody(code, signature);
        }

        private static readonly string[] SBosses = { "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08" };

        private static IEnumerable<TrueBodyInputBinding> AllBindings(TrueBodyInputMap map)
        {
            yield return map.Left;
            yield return map.Right;
            for (int i = 0; i < map.Slots.Length; i++) yield return map.Slots[i];
        }

        // ============================================================================================
        // O-13 去随机（按存在性取第一个）
        // ============================================================================================

        [Fact]
        public void O13_SelectAnimationCandidate_PicksFirstExisting_InExpandedOrder()
        {
            // S06 attack_slash rand=4：展开出 attack_slash0（不存在）＋ slash1..3
            var slash = new MonsterAttackTemplate("w", 0, "attack_slash", 2f, 0.6f, 90f, 0f, false,
                MonsterAttackKind.Horizontal, 0, 4);
            IReadOnlyList<string> candidates = MonsterAttackTemplateRules.ExpandAnimationCandidates(in slash);
            Assert.Equal(4, candidates.Count);
            Assert.Equal("attack_slash0", candidates[0]);
            Assert.Equal("attack_slash1", candidates[1]);

            string picked = MonsterAttackTemplateRules.SelectAnimationCandidate(in slash,
                name => name == "attack_slash1" || name == "attack_slash2");
            Assert.Equal("attack_slash1", picked);
            Assert.NotEqual("attack_slash0", picked);

            // 只存在第二个变体时也必须选它（防盲取第一个）
            string pickedLater = MonsterAttackTemplateRules.SelectAnimationCandidate(in slash,
                name => name == "attack_slash3");
            Assert.Equal("attack_slash3", pickedLater);
        }

        [Fact]
        public void O13_SelectAnimationCandidate_FallsBackToFirst_WhenDriverAbsentOrNoneExist()
        {
            // B03 base_attack rand=4 形态：一个都不存在（= 驱动/克隆体不在场 R-6）⇒ 回落展开序第一个
            var baseAttack = new MonsterAttackTemplate("w", 0, "base_attack", 2f, 0.6f, 90f, 0f, false,
                MonsterAttackKind.Horizontal, 0, 4);
            Assert.Equal("base_attack0",
                MonsterAttackTemplateRules.SelectAnimationCandidate(in baseAttack, _ => false));
            Assert.Equal("base_attack0",
                MonsterAttackTemplateRules.SelectAnimationCandidate(in baseAttack, null));

            // 无变体单名：存在才返回原名；不存在也回落原名（保「trigger 打不出但判定照常结算」）
            var single = new MonsterAttackTemplate("w", 0, "attack_bite", 2f, 0.6f, 90f, 0f, false,
                MonsterAttackKind.Horizontal);
            Assert.Equal("attack_bite",
                MonsterAttackTemplateRules.SelectAnimationCandidate(in single, _ => false));
            Assert.Equal("attack_bite",
                MonsterAttackTemplateRules.SelectAnimationCandidate(in single, name => name == "attack_bite"));
        }

        [Fact]
        public void O13_SelectAnimationCandidate_ChainAndInvalidTemplates()
        {
            // 连段优先（chain>1 追加 "0"），与既有 ExpandAnimationAt 同源
            var chain = new MonsterAttackTemplate("w", 0, "attack_slash", 2f, 0.6f, 90f, 0f, false,
                MonsterAttackKind.Horizontal, 3, 0);
            Assert.Equal("attack_slash0",
                MonsterAttackTemplateRules.SelectAnimationCandidate(in chain, _ => false));

            // 无效招（空动画名）→ 空串，不拼任何东西
            var invalid = new MonsterAttackTemplate("w", 0, "   ", 2f, 0.6f, 90f, 0f, false,
                MonsterAttackKind.Horizontal);
            Assert.Equal(string.Empty,
                MonsterAttackTemplateRules.SelectAnimationCandidate(in invalid, _ => true));
        }

        private static bool NoRandomInBeastAttackRuntimeInvariant(string runtimeCode)
        {
            return !runtimeCode.Contains("Random.Range(")
                && !runtimeCode.Contains("Random.value")
                && runtimeCode.Contains("MonsterAttackTemplateRules.SelectAnimationCandidate(")
                && runtimeCode.Contains("DdTrueFormAnimDriver.HasTriggerParam(player, candidate)");
        }

        [Fact]
        public void O13_BeastAttackRuntime_HasNoRandomRange_AndUsesCoreSelector()
        {
            string runtime = ReadCode("src/BeastAttackRuntime.cs");
            Assert.True(NoRandomInBeastAttackRuntimeInvariant(runtime),
                "B3/K3 去随机：BeastAttackRuntime 必须禁 Random.Range 且改走 Core 存在性选择器 + HasTriggerParam");
            // 变异反例：改回随机取一个必红
            string mutated = runtime.Replace("string anim = MonsterAttackTemplateRules.SelectAnimationCandidate(",
                "int variant = variants > 1 ? UnityEngine.Random.Range(0, variants) : 0;\n            string anim = ExpandAt(");
            Assert.Contains("Random.Range(", mutated);
            Assert.False(NoRandomInBeastAttackRuntimeInvariant(mutated));
        }

        [Fact]
        public void O13_HasTriggerParam_IsReadOnlyEntry_InAnimDriver()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            Assert.Contains("public static bool HasTriggerParam(Player source, string name)", anim);
            string body = MethodBody(anim, "public static bool HasTriggerParam(Player source, string name)");
            Assert.Contains("DriverForSource(source)", body);
            Assert.Contains("driver.IsTriggerParam(Animator.StringToHash(name))", body);
            // 只读：不得依赖 TriggerForSource/TryPlayCastTrigger 的副作用（不会打 trigger）
            Assert.DoesNotContain("TriggerForSource(", body);
            Assert.DoesNotContain("TryPlayCastTrigger(", body);
            Assert.DoesNotContain("SetTrigger(", body);
        }

        // ============================================================================================
        // O-14 禁本体攻击（K9）＋ O-15 Core 三态不动
        // ============================================================================================

        private static bool PrefixSecondArgConstantFalseInvariant(string prefixCode)
        {
            int decideAt = prefixCode.IndexOf("TrueBodyAttackGateRules.Decide(", StringComparison.Ordinal);
            if (decideAt < 0) return false;
            int unarmedAt = prefixCode.IndexOf("IsHoldingVanillaUnarmed(p)", decideAt, StringComparison.Ordinal);
            if (unarmedAt < 0) return false;
            string between = prefixCode.Substring(decideAt, unarmedAt - decideAt);
            return between.Contains("trueBodyActive")
                && between.Contains("false")
                && !between.Contains("SoulNeedsRealHit")
                && !between.Contains("ActiveSoulId");
        }

        [Fact]
        public void O14_Prefix_SecondArgIsConstantFalse()
        {
            string skill = ReadCode("src/SkillSystem.cs");
            string prefix = MethodBody(skill, "static bool Prefix(Humanoid __instance, Character target, bool secondaryAttack)");
            Assert.Contains("TrueBodyAttackGateRules.Decide(", prefix);
            Assert.DoesNotContain("SoulNeedsRealHit(", prefix);
            Assert.True(PrefixSecondArgConstantFalseInvariant(prefix),
                "K9：Prefix 第二参必须恒 false（徒手例外一起退场）");

            // 变异反例：改回 trueBodyActive && SoulNeedsRealHit(TrueBodyInput.ActiveSoulId) ⇒ 锁红
            string mutated = prefix.Replace("trueBodyActive,\n                    false,",
                "trueBodyActive,\n                    trueBodyActive && SoulNeedsRealHit(TrueBodyInput.ActiveSoulId),");
            Assert.Contains("SoulNeedsRealHit(", mutated);
            Assert.False(PrefixSecondArgConstantFalseInvariant(mutated));
        }

        [Fact]
        public void O14_SoulNeedsRealHitMethodAndProbeSync_AreRetained()
        {
            string skill = ReadCode("src/SkillSystem.cs");
            // 方法本体保留（N-09 锁它的判据域；只删调用不删方法）
            Assert.Contains("internal static bool SoulNeedsRealHit(string soulId)", skill);
            string body = MethodBody(skill, "internal static bool SoulNeedsRealHit(string soulId)");
            Assert.Contains("TrueBodyInputRules.SlotBinding(soulId, slot)", body);
            Assert.Contains("TrueBodyInputRules.MonsterSlotCount", body);

            // T-11：探针独立重算必须与 Prefix 同源第二参恒 false（否则探针说谎）
            string console = ReadCode("src/ConsoleCommands.cs");
            Assert.DoesNotContain("PatchSoulAttackGate.SoulNeedsRealHit(soulId)", console);
            int probeDecide = console.IndexOf("TrueBodyAttackGateRules.Decide(", StringComparison.Ordinal);
            Assert.True(probeDecide >= 0);
            int probeUnarmed = console.IndexOf("bareHanded)", probeDecide, StringComparison.Ordinal);
            Assert.True(probeUnarmed > probeDecide);
            string between = console.Substring(probeDecide, probeUnarmed - probeDecide);
            Assert.Contains("trueBodyActive", between);
            Assert.Contains("false", between);
            Assert.DoesNotContain("SoulNeedsRealHit", between);
        }

        [Fact]
        public void O14_ApplyClawShared_NotTouchedByK9()
        {
            // K9 禁的是「真身期 StartAttack 空手例外」；附体/普通形态的本体爪击公式（ApplyClawShared）不在本波范围。
            string skill = ReadCode("src/SkillSystem.cs");
            Assert.Contains("private static void ApplyClawShared(SoulState soul, Player player, bool needSnapshot)", skill);
            string body = MethodBody(skill, "private static void ApplyClawShared(SoulState soul, Player player, bool needSnapshot)");
            Assert.Contains("BeastFormRules.ClawDamageType(soul.SoulId)", body);
            Assert.Contains("sd.m_damages = ToDamageTypes(type, dmg);", body);
            Assert.Contains("player.m_unarmedWeapon.m_itemData.m_shared = sd;", body);
        }

        [Fact]
        public void O15_CoreThreeStateTruthTable_Unchanged()
        {
            // O-15：Core 三态真值表保留不动（L-28a 绿）
            Assert.Equal(TrueBodyAttackGate.PassThrough, TrueBodyAttackGateRules.Decide(false, false, false));
            Assert.Equal(TrueBodyAttackGate.PassThrough, TrueBodyAttackGateRules.Decide(false, true, true));
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, false, true));
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, false, false));
            Assert.Equal(TrueBodyAttackGate.AllowUnarmedHit, TrueBodyAttackGateRules.Decide(true, true, true));
            Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, true, false));
            Assert.Equal("pass", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.PassThrough));
            Assert.Equal("allow_unarmed", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.AllowUnarmedHit));
            Assert.Equal("block", TrueBodyAttackGateRules.ToWire(TrueBodyAttackGate.Block));
            Assert.True(TrueBodyAttackGateRules.DeliveryWaitsForRealHit(SkillDelivery.Empower));
        }

        // ============================================================================================
        // O-16 废中键/槽键（兽侧）＋ Boss 路由保留
        // ============================================================================================

        private static bool CastTemplateLeftKeyOnlyInvariant(string body)
        {
            int guard = body.IndexOf("if (key != LeftKey) return false;", StringComparison.Ordinal);
            int cursor = body.IndexOf("MonsterAttackComboRules.ResolveIndexOnPress(", StringComparison.Ordinal);
            int cd = body.IndexOf("RemainingCd(key)", StringComparison.Ordinal);
            return guard >= 0 && cursor > guard && cd > guard;
        }

        [Fact]
        public void O16_CastTemplateAttack_RejectsNonLeftKey_BeforeAnythingElse()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string body = MethodBody(input,
                "private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)");
            Assert.True(CastTemplateLeftKeyOnlyInvariant(body),
                "K1：兽模板真身只认鼠标左键；中键（HeavyKey）进来必须静默 false，且在任何 CD/游标/扣费之前");

            // 变异反例：去掉中键守卫（加回中键分支）⇒ 锁红
            string mutated = body.Replace("if (key != LeftKey) return false;", "");
            Assert.DoesNotContain("if (key != LeftKey) return false;", mutated);
            Assert.False(CastTemplateLeftKeyOnlyInvariant(mutated));
        }

        private static bool CastMonsterSkillTemplateGuardInvariant(string body)
        {
            int templateAt = body.IndexOf("bool template = UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s_soulId);",
                StringComparison.Ordinal);
            // BA5（K-B1/K-B13）：守卫改 template ∧ RetiresKey（拆门）；仍须在 template 计算之后、机制路由之前
            int guardAt = body.IndexOf("if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;",
                StringComparison.Ordinal);
            int mechanicAt = body.IndexOf("if (binding != null && binding.Value.IsMechanic)", StringComparison.Ordinal);
            return templateAt >= 0 && guardAt > templateAt && mechanicAt > guardAt;
        }

        [Fact]
        public void O16_CastMonsterSkill_TemplateGuard_BeforeMechanicRouting()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string body = MethodBody(input,
                "public static bool CastMonsterSkill(Player player, SoulState soul, int slot)");
            Assert.True(CastMonsterSkillTemplateGuardInvariant(body),
                "K1/T-03＋BA5：兽槽键与 Boss 退役槽键必须静默 false（template ∧ RetiresKey，放在 template 计算之后、机制路由之前）；Boss 保留键（RetiresKey=false）落机制路由");
            // L-19 原句保留
            Assert.Contains("bool template = UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(s_soulId);", body);
            Assert.Contains("if (!template && (binding == null || (binding.Value.IsGap && !binding.Value.IsMechanic)))", body);
            // BA5 新增：保留键达机制路由（守卫是条件化的 RetiresKey，不是无条件 template；机制路由原句仍在）
            Assert.Contains("if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;", body);
            Assert.Contains("return CastMonsterMechanic(player, soul, slot, binding.Value);", body);

            // 变异反例 A：去掉模板守卫
            string removed = body.Replace("if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;", "");
            Assert.False(CastMonsterSkillTemplateGuardInvariant(removed));
            // 变异反例 B：守卫挪到机制路由之后（退役槽键会先走机制位）
            string guardText = "if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;";
            int at = body.IndexOf(guardText, StringComparison.Ordinal);
            string without = body.Remove(at, guardText.Length);
            int mechanicAt = without.IndexOf("if (binding != null && binding.Value.IsMechanic)", StringComparison.Ordinal);
            int mechanicClose = SourceLockKit.IndexOfCodeBrace(without, mechanicAt);
            int mechanicEnd = SourceLockKit.FindMatchingBrace(without, mechanicClose);
            string moved = without.Insert(mechanicEnd + 1, "\n            " + guardText);
            Assert.False(CastMonsterSkillTemplateGuardInvariant(moved));
            // 变异反例 C（BA5）：守卫退回无条件 template（保留键被吞）⇒ 拆门不变量必须抓出
            string unconditional = body.Replace(guardText, "if (template) return false;");
            Assert.False(CastMonsterSkillTemplateGuardInvariant(unconditional));
        }

        [Fact]
        public void O16_TickStillKeepsBothMouseBranchesInsideLockGate_ForBoss()
        {
            // Boss 左键走闸内左分支→池分支轮播（BA5 起），中键由 CastMonsterAttack 退役门静默挡掉；悬停仍在闸外
            string input = ReadCode("src/TrueBodyInput.cs");
            string tick = MethodBody(input, "public static void Tick(Player player, SoulState soul)");
            int gate = tick.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            Assert.True(gate >= 0);
            int open = SourceLockKit.IndexOfCodeBrace(tick, gate);
            int close = SourceLockKit.FindMatchingBrace(tick, open);
            int attack = tick.IndexOf("ZInput.GetButtonDown(\"Attack\")", StringComparison.Ordinal);
            int secondary = tick.IndexOf("ZInput.GetButtonDown(\"SecondaryAttack\")", StringComparison.Ordinal);
            int hover = tick.IndexOf("BossMechanicRuntime.TickFlightHover(player, soul);", StringComparison.Ordinal);
            Assert.True(attack > open && attack < close, "左键分支必须留在 !IsLocking 闸内（Boss 左键经池分支轮播）");
            Assert.True(secondary > open && secondary < close, "中键分支必须留在 !IsLocking 闸内（退役门在 CastMonsterAttack 内挡）");
            Assert.True(hover > close, "悬停留在闸外");
            Assert.DoesNotContain("CastMonsterSkill", tick);
        }

        // ============================================================================================
        // O-17 ★Boss 进池守卫（全 8 只 S；BA5 反转：旧「Boss 零波及」已被 K-B1 推翻）
        // ============================================================================================

        [Fact]
        public void O17_AllEightBosses_AppliesToTemplate_IsTrue()
        {
            foreach (string soul in SBosses)
            {
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul),
                    soul + " 是 Boss：BA5（K-B1）起 AppliesTo 必须 true（左键轮播原生招进池）");
            }
            // 对照：至少一只兽为 true，证不是门整片坏掉
            Assert.True(MonsterAttackTemplateRules.AppliesTo("B01"));
        }

        [Fact]
        public void O17_AllEightBosses_AttackGateIsBlock_WithEmpowerAbsenceProvenFromData()
        {
            // 等价于 SoulNeedsRealHit(S0x) 的数据判据（tests 不引用插件程序集）：
            // 逐个绑定查是否 empower（BorrowedRowProbe 走内置库定义）；L-36 保 Boss 永不绑 empower ⇒ 恒 false。
            foreach (string soul in SBosses)
            {
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                Assert.NotNull(map);
                Assert.Equal(6, map.Slots.Length);

                bool needsRealHit = false;
                foreach (TrueBodyInputBinding b in AllBindings(map))
                {
                    if (string.IsNullOrEmpty(b.SkillId)) continue;
                    if (BorrowedRowProbe.IsEmpower(b.SkillId)) needsRealHit = true;
                }
                Assert.False(needsRealHit, soul + " 绑了 empower ⇒ SoulNeedsRealHit 会变 true（违反 L-36）");

                TrueBodyAttackGate gateBare = TrueBodyAttackGateRules.Decide(true, needsRealHit, true);
                TrueBodyAttackGate gateArmed = TrueBodyAttackGateRules.Decide(true, needsRealHit, false);
                Assert.Equal(TrueBodyAttackGate.Block, gateBare);
                Assert.Equal(TrueBodyAttackGate.Block, gateArmed);
                // 直接按「Boss 恒 false」口径也钉一遍（防数据判据本身被架空）
                Assert.Equal(TrueBodyAttackGate.Block, TrueBodyAttackGateRules.Decide(true, false, true));
            }
        }

        [Fact]
        public void O17_BossMechanics29_AndSlotBindings_Untouched()
        {
            var expectedMechanics = new Dictionary<string, int>
            {
                { "S01", 1 }, { "S02", 3 }, { "S03", 4 }, { "S04", 4 },
                { "S05", 3 }, { "S06", 5 }, { "S07", 2 }, { "S08", 7 }
            };
            int totalMechanics = 0;
            int borrows = 0;
            foreach (string soul in SBosses)
            {
                TrueBodyInputMap map = TrueBodyInputRules.MappingFor(soul);
                Assert.NotNull(map);
                Assert.Equal(6, map.Slots.Length);

                int mechanics = BossMechanicRules.MechanicFor(soul).Count;
                Assert.Equal(expectedMechanics[soul], mechanics);
                Assert.True(BossMechanicRules.HasMonopoly(soul), soul + " Boss 机制垄断维必须保留");
                totalMechanics += mechanics;

                foreach (TrueBodyInputBinding b in AllBindings(map))
                {
                    if (!b.IsMechanic || string.IsNullOrEmpty(b.SkillId)) continue;
                    if (b.SkillId == "W10_A03") continue; // S04 冰晶弹幕借豁免行
                    Assert.True(BorrowedRowProbe.HasDamagePayload(b.SkillId),
                        soul + " 的机制借用行 " + b.SkillId + " 没有 damage 块");
                    borrows++;
                }
            }
            Assert.Equal(29, totalMechanics);
            Assert.Equal(14, borrows);
        }

        [Fact]
        public void O17_BossRotation_MouseKeys_MechanicPath_KeptBySource()
        {
            string anim = ReadCode("src/BeastTrueFormAnim.cs");
            string update = MethodBody(anim, "private void Update()");
            // 轮换停用守卫按 AppliesTo 分流 ⇒ BA5 起 Boss（true）也停上升沿轮播（字面量保留，门自动覆盖）
            Assert.Contains("&& !MonsterAttackTemplateRules.AppliesTo(SoulId)", update);
            // 变异反例：改成无条件停用轮播（波及非模板魂）⇒ 源码锁必须抓出来
            string mutated = update.Replace("&& !MonsterAttackTemplateRules.AppliesTo(SoulId)", "&& false");
            Assert.DoesNotContain("AppliesTo(SoulId)", mutated);
            Assert.False(RotationSplitByAppliesToInvariant(mutated));

            // BA5 新增：Boss rotation disabled 行为锁——全 8 只 Boss AppliesTo=true ⇒ 上升沿轮播对 Boss 停用
            foreach (string soul in SBosses)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul), soul + " Boss 上升沿轮播必须停用（进池门）");

            // CastMonsterSkill 的槽键抑制按 template ∧ RetiresKey 条件化（BA5 拆门），保留键落机制路由
            string input = ReadCode("src/TrueBodyInput.cs");
            string castSkill = MethodBody(input, "public static bool CastMonsterSkill(Player player, SoulState soul, int slot)");
            Assert.Contains("if (template && MonsterAttackTemplateRules.RetiresKey(s_soulId, slot)) return false;", castSkill);
            Assert.DoesNotContain("if (MonsterAttackTemplateRules.AppliesTo(s_soulId)) return false;", castSkill);
            // Boss 机制位本体仍在（CastMonsterMechanic 保留 + 被 CastMonsterSkill 调用）
            Assert.Contains("private static bool CastMonsterMechanic(Player player, SoulState soul, int key, TrueBodyInputBinding binding)",
                input);
            Assert.Contains("return CastMonsterMechanic(player, soul, slot, binding.Value);", castSkill);
        }

        private static bool RotationSplitByAppliesToInvariant(string updateBody)
        {
            return updateBody.Contains("!MonsterAttackTemplateRules.AppliesTo(SoulId)");
        }

        // ============================================================================================
        // O-24 flush 走 CastTemplateAttack（单一执行/发送点）
        // ============================================================================================

        private static bool FlushSingleSendPointInvariant(string inputCode)
        {
            string tick = MethodBody(inputCode, "public static void Tick(Player player, SoulState soul)");
            string cast = MethodBody(inputCode,
                "private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)");
            bool tickCallsCast = tick.Contains("CastTemplateAttack(player, soul, LeftKey, costStamina: true)");
            bool tickNoSend = !tick.Contains("SendTrueFormAttackAnim")
                && !tick.Contains("SendTrueBodyCastVisual")
                && !tick.Contains("BeastAttackRuntime.TryExecute(");
            bool singleSend = CountOf(inputCode, "SendTrueFormAttackAnim") == 1
                && CountOf(cast, "SendTrueFormAttackAnim") == 1;
            bool singleExec = CountOf(inputCode, "BeastAttackRuntime.TryExecute(") == 1
                && CountOf(cast, "BeastAttackRuntime.TryExecute(") == 1;
            return tickCallsCast && tickNoSend && singleSend && singleExec;
        }

        [Fact]
        public void O24_FlushUsesCastTemplateAttack_SingleSendPoint()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            Assert.True(FlushSingleSendPointInvariant(input),
                "§14.2/L-13：flush 必须走 CastTemplateAttack（单一执行/发送点）；Tick 不得新增 Send/TryExecute 调用点");

            // 变异反例：flush 分支里另起一处 Send 调用点 ⇒ 锁红
            string mutated = input.Replace("CastTemplateAttack(player, soul, LeftKey, costStamina: true)",
                "CastTemplateAttack(player, soul, LeftKey, costStamina: true); CoopSyncManager.SendTrueFormAttackAnim(player, \"x\")");
            Assert.Equal(2, CountOf(mutated, "SendTrueFormAttackAnim"));
            Assert.False(FlushSingleSendPointInvariant(mutated));
        }

        // ============================================================================================
        // O-25 首个 Attack 闸内＋缓冲读模板侧（兽+Boss）闸后＋M-6 宿主三守卫
        // ============================================================================================

        private static bool TickQueuePlacementInvariant(string tick)
        {
            int gate = tick.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            if (gate < 0) return false;
            int open = SourceLockKit.IndexOfCodeBrace(tick, gate);
            if (open < 0) return false;
            int close = SourceLockKit.FindMatchingBrace(tick, open);
            if (close < open) return false;

            string marker = "ZInput.GetButtonDown(\"Attack\")";
            int first = tick.IndexOf(marker, StringComparison.Ordinal);
            int second = first < 0 ? -1 : tick.IndexOf(marker, first + marker.Length, StringComparison.Ordinal);
            int hover = tick.IndexOf("BossMechanicRuntime.TickFlightHover(player, soul);", StringComparison.Ordinal);
            int beastGuard = tick.IndexOf("if (UseTemplateAttacks && MonsterAttackTemplateRules.AppliesTo(soul.SoulId))",
                StringComparison.Ordinal);

            bool firstInside = first > open && first < close;
            bool secondAfterGate = second > close && second < hover;
            bool beastGuardBetween = beastGuard > close && beastGuard < second;
            bool hoverOutsideGate = hover > close;
            bool noSlotInTick = !tick.Contains("CastMonsterSkill");
            return firstInside && secondAfterGate && beastGuardBetween && hoverOutsideGate && noSlotInTick;
        }

        [Fact]
        public void O25_FirstAttackLiteralInsideGate_BufferReadTemplateAfterGate()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string tick = MethodBody(input, "public static void Tick(Player player, SoulState soul)");
            Assert.True(TickQueuePlacementInvariant(tick),
                "L-14：首个 ZInput.GetButtonDown(\"Attack\") 字面量必须在 !IsLocking 闸内；缓冲读是闸后模板侧（兽+Boss）AppliesTo 分支的第二处（hover 前）");

            // 变异反例：把首个 Attack 读移出闸外 ⇒ 锁红
            const string marker = "if (ZInput.GetButtonDown(\"Attack\"))";
            int firstAt = tick.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(firstAt > 0);
            string without = tick.Remove(firstAt, marker.Length);
            int gate2 = without.IndexOf("if (!TrueFormCastRuntime.IsLocking(player))", StringComparison.Ordinal);
            string mutated = without.Insert(gate2, marker + " { }\n            ");
            Assert.True(mutated.IndexOf(marker, StringComparison.Ordinal) <= gate2);
            Assert.False(TickQueuePlacementInvariant(mutated));

            // Boss 有缓冲（BA5 反转）：闸后分支由 AppliesTo 守卫，BA5 起 Boss 恒 true ⇒ 与兽同样进缓冲
            foreach (string soul in SBosses)
                Assert.True(MonsterAttackTemplateRules.AppliesTo(soul));
        }

        private static bool FlushBeforeBufferInvariant(string tick)
        {
            string marker = "ZInput.GetButtonDown(\"Attack\")";
            int first = tick.IndexOf(marker, StringComparison.Ordinal);
            int second = first < 0 ? -1 : tick.IndexOf(marker, first + marker.Length, StringComparison.Ordinal);
            int flushCall = tick.IndexOf("MonsterAttackComboRules.ShouldFlushBuffer(", StringComparison.Ordinal);
            int flushFailed = tick.IndexOf("MonsterAttackComboRules.OnFlushFailed(", StringComparison.Ordinal);
            int physical = tick.IndexOf("MonsterAttackComboRules.OnPhysicalPress(", StringComparison.Ordinal);
            return flushCall >= 0 && flushFailed > flushCall && physical > flushFailed
                && second > 0 && physical > second && flushCall < physical;
        }

        [Fact]
        public void O25_FlushRunsBeforeBufferJudgement()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            string tick = MethodBody(input, "public static void Tick(Player player, SoulState soul)");
            Assert.True(FlushBeforeBufferInvariant(tick),
                "§14.2：兽侧分支必须**先 flush 后缓冲判定**（先 ShouldFlushBuffer→CastTemplateAttack/OnFlushFailed，再 OnPhysicalPress）");

            // 变异反例：把 flush 块挪到缓冲判定之后 ⇒ 锁红
            int flushAt = tick.IndexOf("if (MonsterAttackComboRules.ShouldFlushBuffer(", StringComparison.Ordinal);
            int flushOpen = SourceLockKit.IndexOfCodeBrace(tick, flushAt);
            int flushClose = SourceLockKit.FindMatchingBrace(tick, flushOpen);
            string flushBlock = tick.Substring(flushAt, flushClose - flushAt + 1);
            string withoutFlush = tick.Remove(flushAt, flushClose - flushAt + 1);
            // 闸内另有一处 Attack 读（第一处，Boss 用）；要挪动的是兽侧闸后的那处（第二处）
            int beastGuardAt = withoutFlush.IndexOf("MonsterAttackTemplateRules.AppliesTo(soul.SoulId)", StringComparison.Ordinal);
            int bufAt = withoutFlush.IndexOf("if (ZInput.GetButtonDown(\"Attack\"))", beastGuardAt, StringComparison.Ordinal);
            int bufOpen = SourceLockKit.IndexOfCodeBrace(withoutFlush, bufAt);
            int bufClose = SourceLockKit.FindMatchingBrace(withoutFlush, bufOpen);
            string mutated = withoutFlush.Insert(bufClose + 1, "\n                " + flushBlock);
            Assert.Contains(flushBlock, mutated);
            Assert.False(FlushBeforeBufferInvariant(mutated), "flush 挪到缓冲判定之后必须被 O-25 锁抓出");
        }

        private static bool HostSuccessFrameGuardInvariant(string inputCode)
        {
            string tick = MethodBody(inputCode, "public static void Tick(Player player, SoulState soul)");
            string cast = MethodBody(inputCode,
                "private static bool CastTemplateAttack(Player player, SoulState soul, int key, bool costStamina)");
            int guard = tick.IndexOf("bool castSucceededThisFrame = s_lastCastFrame == Time.frameCount;",
                StringComparison.Ordinal);
            int press = tick.IndexOf("MonsterAttackComboRules.OnPhysicalPress(", StringComparison.Ordinal);
            int record = cast.IndexOf("s_lastCastFrame = Time.frameCount;", StringComparison.Ordinal);
            return guard >= 0 && press > guard && record >= 0;
        }

        [Fact]
        public void O25_M6_HostSuccessFrameGuard_ExistsBeforeBufferJudgement()
        {
            string input = ReadCode("src/TrueBodyInput.cs");
            Assert.True(HostSuccessFrameGuardInvariant(input),
                "M-6① 宿主守卫：成功帧标志 s_lastCastFrame==Time.frameCount 必须在缓冲判定（OnPhysicalPress）之前算好并传入；成功出招处落账");

            // 变异反例：删掉成功帧守卫（朴素 pressed&&(IsLocking||CD>0)）⇒ 锁红
            string mutated = input.Replace("bool castSucceededThisFrame = s_lastCastFrame == Time.frameCount;", "");
            Assert.False(HostSuccessFrameGuardInvariant(mutated));
        }

        private static bool CorePhysicalPressOrderInvariant(string coreCode)
        {
            string body = MethodBody(coreCode,
                "public static void OnPhysicalPress(ref float lastInputTime, ref bool hasBufferedPress, float now,\n            bool isLocking, float cdRemaining, bool castSucceededThisFrame)");
            int refresh = body.IndexOf("lastInputTime = now;", StringComparison.Ordinal);
            int successGuard = body.IndexOf("if (castSucceededThisFrame) return;", StringComparison.Ordinal);
            int buffer = body.IndexOf("if (isLocking || cdRemaining > 0f) hasBufferedPress = true;",
                StringComparison.Ordinal);
            return refresh > 0 && successGuard > refresh && buffer > successGuard;
        }

        [Fact]
        public void O25_M6_CorePhysicalPress_RefreshFirstThenSuccessGuardThenBuffer()
        {
            string core = ReadCode("src/Core/MonsterAttackComboRules.cs");
            Assert.True(CorePhysicalPressOrderInvariant(core),
                "M-6③/①：OnPhysicalPress 必须首步无条件刷 lastInputTime，再同帧成功守卫 return，最后才判锁/CD 缓冲");

            // 变异反例：把 lastInputTime 刷新挪到同帧成功守卫后面 ⇒ 非锁/CD 拒按/成功帧就不刷了（锁红）
            string body = MethodBody(core,
                "public static void OnPhysicalPress(ref float lastInputTime, ref bool hasBufferedPress, float now,\n            bool isLocking, float cdRemaining, bool castSucceededThisFrame)");
            int success = body.IndexOf("if (castSucceededThisFrame) return;", StringComparison.Ordinal);
            string withoutRefresh = body.Replace("lastInputTime = now;", "");
            int success2 = withoutRefresh.IndexOf("if (castSucceededThisFrame) return;", StringComparison.Ordinal);
            string mutatedBody = withoutRefresh.Insert(success2 + "if (castSucceededThisFrame) return;".Length,
                "\n            lastInputTime = now;");
            string mutatedCore = core.Replace(body, mutatedBody);
            Assert.False(CorePhysicalPressOrderInvariant(mutatedCore));
            Assert.True(success > 0);
        }
    }
}
