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
    // 15b 片 xUnit：触发被动扩充（on_kill/on_block/on_dodge）+ ICD 内置冷却 + 概率确定性 +
    // G31 写时联动契约 + 基线零变化回归。宿主侧（Unity）不可直调，装配点走源码锁（仓库既有先例）。
    // ============================================================================================
    public sealed class PassiveTriggerEventIcdTests
    {
        // ---------------- 枚举值域 / 模式完全划分 ----------------

        [Fact]
        public void NewTriggers_AreEventModeOnly_AndRoundTrip()
        {
            foreach (var t in new[] { PassiveTrigger.OnKill, PassiveTrigger.OnBlock, PassiveTrigger.OnDodge })
            {
                string wire = SkillV2Enums.ToWire(t);
                PassiveTrigger parsed;
                Assert.True(SkillV2Enums.TryParsePassiveTrigger(wire, out parsed), wire);
                Assert.Equal(t, parsed);
                Assert.True(SkillV2Enums.IsPassiveTriggerAllowed(PassiveMode.Event, t), wire);
                Assert.False(SkillV2Enums.IsPassiveTriggerAllowed(PassiveMode.Permanent, t), wire);
                Assert.False(SkillV2Enums.IsPassiveTriggerAllowed(PassiveMode.Conditional, t), wire);
                Assert.False(SkillV2Enums.IsPassiveTriggerAllowed(PassiveMode.Aura, t), wire);
                Assert.False(SkillV2Enums.IsPassiveTriggerAllowed(PassiveMode.TrueBodyLink, t), wire);
            }
        }

        [Fact]
        public void NewTriggers_ParseAsEventRowsInCsv_ConditionIcdChanceRoundTrip()
        {
            var errors = new List<string>();
            string csv =
                "skill_id|wuhun_id|slot|name_base|display_desc|mode|trigger|condition|scope_tag|effects|special_handler\n"
                + "W01_P99|W01|99|测试击杀|desc|event|on_kill|chance=50;icd=3||damage_pct=10|\n"
                + "W01_P98|W01|98|测试格挡|desc|event|on_block|icd=1.5||shield_hp=20|\n"
                + "W01_P97|W01|97|测试翻滚|desc|event|on_dodge|||move_speed_pct=12|\n";
            var rows = SkillCsvV2Parser.ParsePassiveCsv(csv, "test.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(3, rows.Count);

            Assert.Equal(PassiveTrigger.OnKill, rows[0].Trigger);
            Assert.Equal(3f, rows[0].Condition.GetFloat(SkillParamRules.IcdKey, -1f));
            Assert.Equal(50f, rows[0].Condition.GetFloat("chance", -1f));

            Assert.Equal(PassiveTrigger.OnBlock, rows[1].Trigger);
            Assert.Equal(1.5f, rows[1].Condition.GetFloat(SkillParamRules.IcdKey, -1f));

            Assert.Equal(PassiveTrigger.OnDodge, rows[2].Trigger);
            Assert.Equal(-1f, rows[2].Condition.GetFloat(SkillParamRules.IcdKey, -1f));
        }

        // ---------------- icd 参数四链 ----------------

        [Fact]
        public void IcdKey_FourChains_WhitelistParseConsumeSeedUi()
        {
            // 链① 白名单：只在被动 condition 域（不进 payload 域，同键两域不串味）
            Assert.Contains(SkillParamRules.IcdKey, SkillParamRules.ConditionKeys);
            Assert.DoesNotContain(SkillParamRules.IcdKey, SkillParamRules.PayloadParamKeys);

            // 链② 解析值域：[0, 1 小时] 双闭（0 = 缺省关）；非数字/负数/超上限硬拒；非事件触发器硬拒
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.OnKill, "icd=3.5", out map, out error), error);
            Assert.Equal(3.5f, map.GetFloat(SkillParamRules.IcdKey, -1f));
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.OnKill, "icd=0", out map, out error), error);
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.OnDodge, "icd=" + SkillParamRules.MaxConditionIcdSeconds, out map, out error), error);
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.OnKill, "icd=-1", out map, out error));
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.OnKill, "icd=abc", out map, out error));
            Assert.Contains("必须是数字", error);
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.OnKill, "icd=3600.1", out map, out error));
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.HpBelow, "icd=5", out map, out error));
            Assert.Contains("只对离散事件触发器生效", error);
            Assert.False(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, "icd=5", out map, out error));

            // 链③ 运行时消费（源码锁：宿主侧不可直调；回修轮 S1 口径——先 StripComments 剔注释再匹配）
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            Assert.Contains("PassiveEventGateRules.ResolveEventIcd(entries, trigger)", runtime);
            Assert.Contains("st.EventIcdLastAt[trigger] = now", runtime);
            Assert.Contains("PassiveEventGateRules.IsIcdElapsed(now, lastAt, icd)", runtime);

            // 链④ def 层 icd 字段存在性锁（05b2 既有，本片零改动）：def.PassiveIcd 是编辑器/JSON 持久化种子
            // （消费者 = SkillForgeEditing 读写 / JSON 往返 / Lint 值域 / Migrator / Extras 构建），
            // 但 15b 运行时 icd 消费不经过 def 层——消费走行级 condition.icd（ResolveEventIcd，链③）；
            // def 层运行时承接位 TriggerIcd 现为写而不读的死端（M8-10 记债②），本锁只锁存在性，勿读作消费链。
            Assert.Contains("public float PassiveIcd = 0f;", StripComments(ReadSource("src", "Core", "SkillDefV3.cs")));
            Assert.Contains("case \"icd\": return Fmt(def.PassiveIcd);", StripComments(ReadSource("src", "Core", "SkillForgeEditing.cs")));
            Assert.Contains("(\"icd\", Float(def.PassiveIcd))", StripComments(ReadSource("src", "Core", "SkillDefV3Json.cs")));
        }

        [Fact]
        public void NewTriggerLabels_PresentInForgeTriggerLabelTable()
        {
            // 三新触发器的中文标签锁：锁真实 switch case 行（禁注释造假），存在于 SkillForgeFieldLabels 的 trigger 词表分支
            string labels = StripComments(ReadSource("src", "Core", "SkillForgeFieldLabels.cs"));
            string kill = "case \"on_kill\": return \"击杀后\";";
            string block = "case \"on_block\": return \"格挡后\";";
            string dodge = "case \"on_dodge\": return \"翻滚后\";";
            bool LockHolds(string s) => s.Contains(kill) && s.Contains(block) && s.Contains(dodge);
            Assert.True(LockHolds(labels), "锁主体：击杀后/格挡后/翻滚后 三标签必须在触发词表里");
            // 变异自证（有判别力）：删任一标签的变异源上，同一判定式必须翻红；判定式弱化为恒真此处即翻红
            Assert.False(LockHolds(labels.Replace(kill, "")), "删除任一标签后锁必须翻红，否则锁无判别力");
        }

        // ---------------- ICD 计时（时间注入：纯函数） ----------------

        [Fact]
        public void Icd_GateTiming_IsDeterministicOnInjectedTime()
        {
            // icd<=0（缺省 = 旧行为无冷却）恒放行
            Assert.True(PassiveEventGateRules.IsIcdElapsed(0f, -999f, 0f));
            Assert.True(PassiveEventGateRules.IsIcdElapsed(0f, 0f, -1f));

            // 距上次成功触发不足 icd → 拦截；到点/超点 → 放行（边界 now == last+icd 放行）
            Assert.False(PassiveEventGateRules.IsIcdElapsed(4f, 0f, 5f));
            Assert.True(PassiveEventGateRules.IsIcdElapsed(5f, 0f, 5f));
            Assert.True(PassiveEventGateRules.IsIcdElapsed(10f, 0f, 5f));
        }

        [Fact]
        public void Icd_ResolveEventIcd_TakesLongestAcrossMatchingRowsOnly()
        {
            var entries = new List<PassiveSkillEntry>
            {
                Entry(PassiveTrigger.OnKill, "chance=50;icd=3"),
                Entry(PassiveTrigger.OnKill, "icd=8"),
                Entry(PassiveTrigger.OnHit, "icd=99"),
                Entry(PassiveTrigger.HpBelow, "icd=7"),
                Entry(PassiveTrigger.OnBlock, null)
            };
            // 只统计同触发器的行；多行取最长；未声明/无条件行按 0 计
            Assert.Equal(8f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnKill));
            Assert.Equal(99f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnHit));
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.HpBelow)); // 非离散事件触发器：防御校验直接 0（微补轮 M4）
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnBlock));
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnDodge));
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(null, PassiveTrigger.OnKill));
        }

        [Fact]
        public void ResolveEventIcd_NonIcdEligibleTrigger_AlwaysZero_GuardLocked()
        {
            // 行为锁：非离散事件触发器（解析侧拒收 icd 的）即便运行时构造绕过解析，也一律 0（ICD 禁用语义）
            var entries = new List<PassiveSkillEntry>
            {
                Entry(PassiveTrigger.HpBelow, "icd=7"),
                Entry(PassiveTrigger.AllyAura, "icd=12")
            };
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.HpBelow));
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.AllyAura));
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.None));

            // 源码锁：防御校验须在 ResolveEventIcd 方法体内（删校验 → 行为锁 7≠0 翻红，闸门手动变异同口径）
            string engine = StripComments(ReadSource("src", "Core", "PassiveEngine.cs"));
            string guard = "if (!SupportsIcd(trigger)) return 0f;";
            bool LockHolds(string s) => s.Contains(guard);
            Assert.True(LockHolds(engine), "锁主体：ResolveEventIcd 必须带非离散事件触发器的防御校验");
            Assert.False(LockHolds(engine.Replace(guard, "")), "删除防御校验后锁必须翻红，否则锁无判别力");
        }

        // ---------------- 概率确定性（固定 roll01 种子锁） ----------------

        [Fact]
        public void RollPasses_DeterministicThresholds()
        {
            // >=99.99 恒真；<=0 恒假（与宿主旧 RollChance 同口径，不依赖随机源）
            Assert.True(PassiveEventGateRules.RollPasses(99.99f, 0f));
            Assert.True(PassiveEventGateRules.RollPasses(100f, 0f));
            Assert.False(PassiveEventGateRules.RollPasses(0f, 0f));
            Assert.False(PassiveEventGateRules.RollPasses(-1f, 0.999999f));

            // 其余：roll01 * 100 < chancePct（roll01 ∈ [0,1)）
            Assert.True(PassiveEventGateRules.RollPasses(50f, 0.499999f));
            Assert.False(PassiveEventGateRules.RollPasses(50f, 0.5f));
            Assert.True(PassiveEventGateRules.RollPasses(1f, 0.009999f));
            Assert.False(PassiveEventGateRules.RollPasses(1f, 0.01f));
        }

        // ---------------- 新求值器：只在各自事件旗标下触发 ----------------

        [Fact]
        public void NewEvaluators_OnlyFireOnTheirOwnEventFlag()
        {
            var kill = new List<PassiveSkillEntry> { Entry(PassiveTrigger.OnKill, "chance=100") };
            var block = new List<PassiveSkillEntry> { Entry(PassiveTrigger.OnBlock, "chance=100") };
            var dodge = new List<PassiveSkillEntry> { Entry(PassiveTrigger.OnDodge, "chance=100") };
            var ctx = new PassiveContext { SoulId = "W01" };

            var on = PassiveEngine.EvaluateOnKill(kill, ctx, new PassiveEventInput { HasKill = true });
            Assert.True(on.Triggered);
            Assert.Equal(PassiveTrigger.OnKill, on.Trigger);
            var off = PassiveEngine.EvaluateOnKill(kill, ctx, new PassiveEventInput { HasBlock = true, HasDodge = true });
            Assert.False(off.Triggered);

            Assert.True(PassiveEngine.EvaluateOnBlock(block, ctx, new PassiveEventInput { HasBlock = true }).Triggered);
            Assert.False(PassiveEngine.EvaluateOnBlock(block, ctx, new PassiveEventInput { HasKill = true }).Triggered);
            Assert.True(PassiveEngine.EvaluateOnDodge(dodge, ctx, new PassiveEventInput { HasDodge = true }).Triggered);
            Assert.False(PassiveEngine.EvaluateOnDodge(dodge, ctx, new PassiveEventInput { HasKill = true }).Triggered);

            // EvaluateTrigger 分发到正确触发器（事件输入旗标互不串味）
            var dispatched = PassiveEngine.EvaluateTrigger(dodge, ctx, PassiveTrigger.OnDodge, new PassiveEventInput { HasDodge = true });
            Assert.True(dispatched.Triggered);
            Assert.Equal(PassiveTrigger.OnDodge, dispatched.Trigger);
        }

        // ---------------- G31 写时联动契约（降级片：契约解析可测，运行时钩子源码锁） ----------------

        // ---------------- 基线零变化回归 ----------------

        [Fact]
        public void BaselinePassiveCsv_HasNoNewKeysOrTriggers()
        {
            // 基线零变化的前提：存量 CSV 一笔 icd / 新触发器都没有 ⇒ 行为逐字节不变
            string csv = ReadDataText("passive_skill_defs.csv");
            Assert.Equal(-1, csv.IndexOf("icd", StringComparison.Ordinal));
            Assert.Equal(-1, csv.IndexOf("on_kill", StringComparison.Ordinal));
            Assert.Equal(-1, csv.IndexOf("on_block", StringComparison.Ordinal));
            Assert.Equal(-1, csv.IndexOf("on_dodge", StringComparison.Ordinal));
        }

        [Fact]
        public void Baseline_ZeroChange_NoIcdDeclaredMeansGateAlwaysOpen()
        {
            // 未声明 icd ⇒ Resolve=0 ⇒ IsIcdElapsed 恒真 ⇒ 与旧「每触发独立」逐条一致
            var entries = new List<PassiveSkillEntry> { Entry(PassiveTrigger.OnHit, "chance=30"), Entry(PassiveTrigger.OnHitTaken, null) };
            Assert.Equal(0f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnHit));
            Assert.True(PassiveEventGateRules.IsIcdElapsed(0f, -1f, PassiveEventGateRules.ResolveEventIcd(entries, PassiveTrigger.OnHit)));
        }

        // ---------------- 生产装配点源码锁 + 变异自证 ----------------

        [Fact]
        public void KillHook_IsAtExistingDeathSettlementPoint()
        {
            string body = StripComments(ReadSource("src", "CombatPatches.cs"));
            Assert.Contains("PassiveRuntime.TriggerOnKill(player, killerSoul);", body);
            Assert.Contains("PatchCharacterDamage.RewardKill(__instance, hit, player);", body);
            // 位置锁：击杀触发必须先于/紧随击杀奖励同一结算点（DdDeathSettled 一次闸之内），
            // 锚点 = 触发调用行在奖励调用行之前（保证不落在别的死亡路径上）。
            int triggerAt = body.IndexOf("PassiveRuntime.TriggerOnKill(player, killerSoul);", StringComparison.Ordinal);
            int rewardAt = body.IndexOf("PatchCharacterDamage.RewardKill(__instance, hit, player);", StringComparison.Ordinal);
            Assert.True(triggerAt >= 0 && rewardAt > triggerAt, "on-kill 触发必须与击杀奖励同一结算点且在其之前");
        }

        [Fact]
        public void KillHook_RemovingCall_IsCaughtByLock()
        {
            string body = StripComments(ReadSource("src", "CombatPatches.cs"));
            string needle = "PassiveRuntime.TriggerOnKill(player, killerSoul);";
            string anchor = "PatchCharacterDamage.RewardKill(__instance, hit, player);";
            // 锁判定式（与 KillHook_IsAtExistingDeathSettlementPoint 同口径）：触发调用须存在且位于结算锚点之前
            bool LockHolds(string s)
            {
                int t = s.IndexOf(needle, StringComparison.Ordinal);
                int r = s.IndexOf(anchor, StringComparison.Ordinal);
                return t >= 0 && r > t;
            }
            Assert.True(LockHolds(body), "锁主体：真实源码必须含 on-kill 触发调用且位于结算锚点之前");
            // 变异自证（有判别力）：只删触发调用的变异源上，同一判定式必须翻红——
            // 若判定式被弱化为恒真，此处立即翻红；闸门手动变异（删真源调用重跑）复核同口径
            Assert.False(LockHolds(body.Replace(needle, "")), "删除触发调用后锁必须翻红，否则锁无判别力");
        }

        [Fact]
        public void BlockAndDodgeHooks_PatchVanillaSymbols()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            Assert.Contains("[HarmonyPatch(typeof(Humanoid), \"BlockAttack\")]", runtime);
            Assert.Contains("[HarmonyPatch(typeof(Player), \"UpdateDodge\")]", runtime);
            Assert.Contains("static void Postfix(Humanoid __instance, bool __result)", runtime);
            Assert.Contains("__instance.IsDodgeInvincible()", runtime);
            Assert.Contains("st.WasDodgeInvincible = inv;", runtime);
            Assert.Contains("if (inv && !was)", runtime);
            Assert.Contains("s_warned = true;", runtime); // 每帧路径 catch 告警 once 闩
        }

        [Fact]
        public void BlockHook_SymbolMutation_IsCaughtByLock()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            // 锁判定式（与 BlockAndDodgeHooks_PatchVanillaSymbols 同口径）：原版符号 + Postfix 签名须同时存在
            string symbol = "[HarmonyPatch(typeof(Humanoid), \"BlockAttack\")]";
            string postfix = "static void Postfix(Humanoid __instance, bool __result)";
            bool LockHolds(string s) => s.Contains(symbol) && s.Contains(postfix);
            Assert.True(LockHolds(runtime), "锁主体：on-block 钩子必须钉在原版 BlockAttack 符号上");
            // 变异自证（有判别力）：把符号变异成 BlockAttackXXX 的变异源上，同一判定式必须翻红——
            // 旧写法只断言「变异真发生」（DoesNotContain 恒真），不证明锁有判别力（双轴打回，名不符实）。
            string mutated = runtime.Replace(symbol, "[HarmonyPatch(typeof(Humanoid), \"BlockAttackXXX\")]");
            Assert.Contains("BlockAttackXXX", mutated); // 自证变异真发生（锁主体已绿 ⇒ 符号必存在 ⇒ 替换必命中）
            Assert.False(LockHolds(mutated), "符号变异后锁必须翻红，否则锁无判别力");
        }

        [Fact]
        public void KillHook_IndependentTryCatch_AndRewardKillOutside()
        {
            string patch = StripComments(ReadSource("src", "CombatPatches.cs"));
            string body = ExtractMethodBody(patch, "static void Postfix(Character __instance, HitData hit, WardHitState __state)");
            string needle = "PassiveRuntime.TriggerOnKill(player, killerSoul);";
            string anchor = "PatchCharacterDamage.RewardKill(__instance, hit, player);";
            // 锁判定式：触发调用存在、奖励结算在其后，且两者之间有独立 catch 闭合——
            // 证明 TriggerOnKill 被独立 try/catch 包裹（自身异常只告警），RewardKill 在包裹之外继续执行。
            bool LockHolds(string s)
            {
                int t = s.IndexOf(needle, StringComparison.Ordinal);
                int r = s.IndexOf(anchor, StringComparison.Ordinal);
                if (t < 0 || r <= t) return false;
                int c = s.IndexOf("catch (Exception", t, StringComparison.Ordinal);
                return c > t && c < r;
            }
            Assert.True(LockHolds(body), "锁主体：TriggerOnKill 必须独立 try/catch，RewardKill 在包裹之外");
            // 变异自证（有判别力）：删掉独立 catch 块的变异源上，同一判定式必须翻红（触发调用仍在，只丢包裹）
            string indepCatch = "catch (Exception e)\n                    {\n                        DouluoPlugin.Log.LogWarning(\"[Combat] on-kill passive failed: \" + e.Message);\n                    }";
            string mutated = body.Replace(indepCatch, "");
            Assert.True(mutated.Length < body.Length, "变异未生效：找不到独立 catch 块");
            Assert.False(LockHolds(mutated), "删除独立包裹后锁必须翻红，否则锁无判别力");
        }

        [Fact]
        public void EventIcdTimer_IsClearedOnExitWorld_AndOnDeath()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            // 出世界清空调用点：ResetOnExitWorld 方法体内必须清 ICD 计时（冷却不进跨世界）
            string exitBody = ExtractMethodBody(runtime, "public static void ResetOnExitWorld()");
            Assert.Contains("st.EventIcdLastAt.Clear();", exitBody);

            // 死亡复位调用点：Tick 死亡首次帧块（player.IsDead() 与 if (st.WasDead) 之间）内必须清 ICD 计时
            bool DeathLockHolds(string t)
            {
                int d = t.IndexOf("if (player.IsDead())", StringComparison.Ordinal);
                int w = t.IndexOf("if (st.WasDead)", StringComparison.Ordinal);
                int c = t.IndexOf("st.EventIcdLastAt.Clear();", StringComparison.Ordinal);
                return d >= 0 && w > d && c > d && c < w;
            }
            string tickBody = ExtractMethodBody(runtime, "public static void Tick(Player player, SoulState soul, float dt)");
            Assert.True(DeathLockHolds(tickBody), "锁主体：死亡首次帧分支必须清 ICD 计时（复活后不被旧冷却滞留）");
            // 变异自证（有判别力）：删掉死亡分支清空行的变异源上，同一判定式必须翻红（出世界清空仍在）
            string mutatedRuntime = runtime.Replace("\n                    st.EventIcdLastAt.Clear();", "");
            Assert.True(mutatedRuntime.Length < runtime.Length, "变异未生效：找不到死亡分支的 ICD 清空行");
            string mutatedTick = ExtractMethodBody(mutatedRuntime, "public static void Tick(Player player, SoulState soul, float dt)");
            Assert.False(DeathLockHolds(mutatedTick), "删除死亡分支清空后锁必须翻红，否则锁无判别力");
        }

        [Fact]
        public void NewTriggerFunctions_DoNotDuplicateLocalPlayerGuard_CallSitesOwnTheGuard()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            // 三新触发函数体内不得重复内判本地玩家（判定唯一归属调用点，对齐 TriggerOnHit/OnHitTaken 范式）
            string sigKill = "public static void TriggerOnKill(Player player, SoulState soul)";
            string sigBlock = "public static void TriggerOnBlock(Player player, SoulState soul)";
            string sigDodge = "public static void TriggerOnDodge(Player player, SoulState soul)";
            bool NoInnerGuard(string s, string sig)
            {
                return !ExtractMethodBody(s, sig).Contains("player != Player.m_localPlayer");
            }
            Assert.True(NoInnerGuard(runtime, sigKill), "TriggerOnKill 函数体不得重复内判本地玩家");
            Assert.True(NoInnerGuard(runtime, sigBlock), "TriggerOnBlock 函数体不得重复内判本地玩家");
            Assert.True(NoInnerGuard(runtime, sigDodge), "TriggerOnDodge 函数体不得重复内判本地玩家");

            // 调用点判定锁：三处调用点各自持有本地玩家门禁
            string patch = StripComments(ReadSource("src", "CombatPatches.cs"));
            string killSite = ExtractMethodBody(patch, "static void Postfix(Character __instance, HitData hit, WardHitState __state)");
            Assert.Contains("if (player == Player.m_localPlayer)", killSite);
            Assert.Contains("PassiveRuntime.TriggerOnKill(player, killerSoul);", killSite);

            string blockSite = ExtractMethodBody(runtime, "static void Postfix(Humanoid __instance, bool __result)");
            Assert.Contains("if (player == null || player != Player.m_localPlayer) return;", blockSite);
            Assert.Contains("PassiveRuntime.TriggerOnBlock(player, soul);", blockSite);

            string dodgeSite = ExtractMethodBody(runtime, "static void Postfix(Player __instance)");
            Assert.Contains("__instance == null || __instance != Player.m_localPlayer", dodgeSite);
            Assert.Contains("PassiveRuntime.TriggerOnDodge(__instance, soul);", dodgeSite);

            // 变异自证（有判别力）：把内判塞回 TriggerOnKill 的变异源上，同一判定式必须翻红
            string mutatedRuntime = runtime.Replace(
                "public static void TriggerOnKill(Player player, SoulState soul)\n        {\n            if (player == null || soul == null) return;\n",
                "public static void TriggerOnKill(Player player, SoulState soul)\n        {\n            if (player == null || soul == null) return;\n            if (player != Player.m_localPlayer) return;\n");
            Assert.True(mutatedRuntime.Length > runtime.Length, "变异未生效：找不到 TriggerOnKill 入口");
            Assert.False(NoInnerGuard(mutatedRuntime, sigKill), "内判回归后锁必须翻红，否则锁无判别力");
        }

        [Fact]
        public void AllSixEventTriggers_RouteThroughSharedGate()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            string call = "PassEventGate(soul, entries, PassiveTrigger.";
            Assert.Equal(6, CountOccurrences(runtime, call));
            Assert.Contains(call + "Backstab, res)", runtime);
            Assert.Contains(call + "OnHit, res)", runtime);
            Assert.Contains(call + "OnHitTaken, res)", runtime);
            Assert.Contains(call + "OnKill, res)", runtime);
            Assert.Contains(call + "OnBlock, res)", runtime);
            Assert.Contains(call + "OnDodge, res)", runtime);
        }

        [Fact]
        public void SharedGate_RemovingOneRoute_IsCaughtByLock()
        {
            string runtime = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            string call = "PassEventGate(soul, entries, PassiveTrigger.";
            string needle = call + "OnDodge, res)";
            // 锁判定式（与 AllSixEventTriggers_RouteThroughSharedGate 同口径）：六条路由全走共享门
            bool LockHolds(string s) => CountOccurrences(s, call) == 6 && s.Contains(needle);
            Assert.True(LockHolds(runtime), "锁主体：六条事件路由必须全部走共享门（旁路任一 → 红）");
            // 变异自证（有判别力）：把 OnDodge 路由旁路成 RollChance 的变异源上，同一判定式必须翻红——
            // 若判定式被弱化（如 6 改 5），此处立即翻红；闸门手动变异（真源旁路重跑）复核同口径
            Assert.False(LockHolds(runtime.Replace(needle, "RollChance(res.ChancePct)")), "旁路一条路由后锁必须翻红，否则锁无判别力");
        }

        // ---------------- 辅助 ----------------

        private static PassiveSkillEntry Entry(PassiveTrigger trigger, string condition)
        {
            SkillParamMap map = SkillParamMap.Empty;
            if (!string.IsNullOrEmpty(condition))
            {
                SkillParamMap parsed;
                string error;
                if (!SkillParamSyntax.TryParseParamMap(condition, out parsed, out error))
                {
                    throw new InvalidOperationException("测试夹具 condition 非法：" + error);
                }
                map = parsed;
            }
            var row = new PassiveSkillRowV2
            {
                SkillId = "T_" + trigger,
                WuhunId = "W01",
                Slot = 1,
                Mode = PassiveMode.Event,
                Trigger = trigger,
                Condition = map,
                Effects = SkillParamMap.Empty
            };
            return new PassiveSkillEntry(row, 10f, 1);
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n");
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        /// <summary>按签名提取方法体（花括号计数；锁定断言须锚定方法体防全文件假命中，同 ReflectHookTests 先例）。</summary>
        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
