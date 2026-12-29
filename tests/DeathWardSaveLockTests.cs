using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S2 · C1（免死金牌）**宿主面源码锁**（规格 §1.6 的 ①–⑤ 与 §1.8 的风险锁）。
    ///
    /// <para>为什么必须锁：本片的三个高风险点全在 <c>src/*.cs</c>（宿主），tests 不引用宿主工程 ⇒
    /// 只能用文本断言把「只准一处 / 顺序是命门 / 反爆不许删」钉住。锁的锚点一律用**方法签名 + 调用点**
    /// （不用行号），行号漂移不会假红，但语义漂移一定会红。</para>
    ///
    /// <para><b>规格 R1（最高风险）</b>：既有反爆 <c>DeathWardRuntime.TriggerCounterExplosion</c> 必须原样保留 ——
    /// 库里两条定义（W11_A09a / W06_A09a）不只是「保底 1 血」，还各带一发范围爆；删掉 = 强度腰斩。</para>
    /// </summary>
    public sealed class DeathWardSaveLockTests
    {
        // ============================================================================================
        // 一、核销收口（规格 M8：直调 ConsumeCharge → TryConsumeFor，零行为变化）
        // ============================================================================================

        /// <summary>
        /// 锁①：`StatusStat.DeathWard` 的核销点全仓恰好 1 处，且必须走唯一入口
        /// <c>SkillChargeRules.TryConsumeFor</c>；直调 <c>Ledger.ConsumeCharge</c> 一处都不许剩
        /// （旧写法绕过了「触发维归属自检」）。
        /// </summary>
        [Fact]
        public void SourceLock01_WardConsumptionGoesThroughTryConsumeFor_ExactlyOnce()
        {
            var sites = new List<string>();
            var direct = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file);
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.IndexOf("StatusStat.DeathWard", StringComparison.Ordinal) < 0) continue;
                    if (line.IndexOf("TryConsumeFor(", StringComparison.Ordinal) >= 0) sites.Add(Name(file) + ":" + (i + 1));
                    if (line.IndexOf("ConsumeCharge(StatusStat.DeathWard", StringComparison.Ordinal) >= 0
                        || line.IndexOf("TryConsumeCharge(StatusStat.DeathWard", StringComparison.Ordinal) >= 0)
                    {
                        direct.Add(Name(file) + ":" + (i + 1));
                    }
                }
            }

            Assert.True(sites.Count == 1, "DeathWard 必须恰好 1 处走 TryConsumeFor，实际：" + string.Join(" / ", sites));
            Assert.Equal("CombatPatches.cs", sites[0].Split(':')[0]);
            Assert.True(direct.Count == 0, "仍有直调核销（绕过归属自检）：" + string.Join(" / ", direct));
        }

        /// <summary>锁①-b：`SkillChargeRules.ShouldConsume(DeathWard, Lethal)` 的口径没被改（归属表本身）。</summary>
        [Fact]
        public void TriggerOf_DeathWard_IsStillLethal()
        {
            Assert.Equal(SkillChargeTrigger.Lethal, SkillChargeRules.TriggerOf(StatusStat.DeathWard));
            Assert.True(SkillChargeRules.ShouldConsume(StatusStat.DeathWard, SkillChargeTrigger.Lethal));
            Assert.False(SkillChargeRules.ShouldConsume(StatusStat.DeathWard, SkillChargeTrigger.IncomingHit));
        }

        // ============================================================================================
        // 二、拦截点唯一 + 两段式（规格 B1：Prefix 只置标志，Postfix 才回血）
        // ============================================================================================

        /// <summary>锁②：`DeathWardRules.TryTriggerLethalSave(` 全仓恰好 1 个调用点（新建第二套免死会在这里红）。</summary>
        [Fact]
        public void SourceLock02_LethalSaveIsCalledFromExactlyOnePlace()
        {
            var callers = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file);
                int at = 0;
                while (true)
                {
                    int hit = text.IndexOf("TryTriggerLethalSave(", at, StringComparison.Ordinal);
                    if (hit < 0) break;
                    // 定义行（"public static DeathWardOutcome TryTriggerLethalSave("）不算调用点
                    bool isDefinition = text.LastIndexOf("static DeathWardOutcome", hit, StringComparison.Ordinal) >= 0
                        && text.LastIndexOf("static DeathWardOutcome", hit, StringComparison.Ordinal) > hit - 80;
                    if (!isDefinition) callers.Add(Name(file));
                    at = hit + 1;
                }
            }

            Assert.Equal(new[] { "CombatPatches.cs" }, callers.ToArray());
        }

        /// <summary>
        /// 锁③：`__state` 载体必须是结构体 <c>WardHitState</c>（装「受击前血量」+「本次已免死」两件事），
        /// 且 Prefix/Postfix 用的是同一个类型（类型不一致 = Harmony 注入不上，运行期静默失效）。
        /// </summary>
        [Fact]
        public void SourceLock03_WardHitStateCarriesBothFacts_AndBothPatchesAgree()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string structBody = SourceLockKit.ExtractBracedBlockAfter(combat, "public struct WardHitState", "WardHitState 结构体");
            Assert.Contains("public float HealthBefore;", structBody);
            Assert.Contains("public bool WardSaved;", structBody);

            // Prefix 写两个字段、Postfix 读两个字段（签名同类型）
            string prefix = SourceLockKit.ExtractMethodBody(combat, "static void Prefix(Character __instance, HitData hit, out WardHitState __state)");
            Assert.Contains("__state.HealthBefore =", prefix);
            Assert.Contains("__state.WardSaved = true;", prefix);

            string postfix = SourceLockKit.ExtractMethodBody(combat, "static void Postfix(Character __instance, HitData hit, WardHitState __state)");
            Assert.Contains("__state.WardSaved", postfix);
            Assert.Contains("__state.HealthBefore <= 0f", postfix);
            // 旧的 float 判据必须彻底消失（残留 = 编译不过，但防有人「两套都在」）
            Assert.DoesNotContain("float __state", combat);
        }

        /// <summary>
        /// 锁④（规格 §1.6④ 顺序锁）：`DeathWardSaveRuntime.OnSaved(` 全仓恰好 1 个调用点，且落在 Postfix 体内，
        /// **并且在「只处理怪物死亡结算、`__instance is Player` 早退」之前** —— 插在早退之后等于对玩家永不执行。
        /// </summary>
        [Fact]
        public void SourceLock04_OnSavedIsCalledOnceInPostfix_BeforeTheMonsterDeathEarlyExit()
        {
            var callers = new List<string>();
            foreach (string file in SourceFiles())
            {
                if (File.ReadAllText(file).IndexOf("DeathWardSaveRuntime.OnSaved(", StringComparison.Ordinal) >= 0)
                {
                    callers.Add(Name(file));
                }
            }
            Assert.Equal(new[] { "CombatPatches.cs" }, callers.ToArray());

            string combat = ReadSource("src", "CombatPatches.cs");
            string postfix = SourceLockKit.ExtractMethodBody(combat, "static void Postfix(Character __instance, HitData hit, WardHitState __state)");

            int callAt = postfix.IndexOf("DeathWardSaveRuntime.OnSaved(", StringComparison.Ordinal);
            int earlyExitAt = postfix.IndexOf("if (__instance == null || __instance is Player) return;", StringComparison.Ordinal);
            Assert.True(callAt > 0, "Postfix 体内找不到 OnSaved 调用");
            Assert.True(earlyExitAt > 0, "Postfix 的怪物死亡结算早退锚点不见了（被改写？）");
            Assert.True(callAt < earlyExitAt,
                "OnSaved 必须在 `__instance is Player` 早退之前（插在之后 ⇒ 对玩家永不执行）");

            // 只有本地玩家才走这一段（客机/怪物的受击不该动本机血条）
            string guard = postfix.Substring(0, callAt);
            Assert.Contains("wardOwner == Player.m_localPlayer", guard);
            Assert.Contains("__state.WardSaved", guard);
        }

        /// <summary>锁④-b：Prefix 里**不许**做载荷（回血/清负面/写冷却只能在 Postfix：原版还没结算，B1）。</summary>
        [Fact]
        public void SourceLock04b_PrefixDoesNoPayloadWork()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            string prefix = SourceLockKit.ExtractMethodBody(combat, "static void Prefix(Character __instance, HitData hit, out WardHitState __state)");

            Assert.DoesNotContain("DeathWardSaveRuntime", prefix);
            Assert.DoesNotContain("SkillCleanse.Apply", prefix);
            Assert.DoesNotContain("StartCooldown", prefix);
            // Prefix 仍然只做「改 hit.m_damage + 置标志 + 反爆」
            Assert.Contains("hit.m_damage = new HitData.DamageTypes();", prefix);
            Assert.Contains("__state.WardSaved = true;", prefix);
        }

        // ============================================================================================
        // 三、反爆必须原样保留（规格 R1：最高风险）
        // ============================================================================================

        /// <summary>
        /// 锁⑤：`DeathWardRuntime.TriggerCounterExplosion` 定义 1 处、调用 1 处，且调用点仍在 **Prefix** 段
        /// （Postfix 段不许出现）。删掉它 = 库内两条定义强度腰斩，这是规格点名「否决顺手删」的那一项。
        /// </summary>
        [Fact]
        public void SourceLock05_CounterExplosionKeepsItsSinglePrefixCallSite()
        {
            int definitions = 0;
            var callers = new List<string>();
            foreach (string file in SourceFiles())
            {
                string text = File.ReadAllText(file);
                definitions += CountOf(text, "public static void TriggerCounterExplosion(");
                int at = 0;
                while (true)
                {
                    int hit = text.IndexOf("DeathWardRuntime.TriggerCounterExplosion(", at, StringComparison.Ordinal);
                    if (hit < 0) break;
                    callers.Add(Name(file));
                    at = hit + 1;
                }
            }

            Assert.Equal(1, definitions);
            Assert.Equal(new[] { "CombatPatches.cs" }, callers.ToArray());

            string combat = ReadSource("src", "CombatPatches.cs");
            string prefix = SourceLockKit.ExtractMethodBody(combat, "static void Prefix(Character __instance, HitData hit, out WardHitState __state)");
            string postfix = SourceLockKit.ExtractMethodBody(combat, "static void Postfix(Character __instance, HitData hit, WardHitState __state)");
            Assert.Contains("DeathWardRuntime.TriggerCounterExplosion(player, soul);", prefix);
            Assert.DoesNotContain("TriggerCounterExplosion(", postfix);
        }

        /// <summary>
        /// 锁⑤-b：反爆的**无 profile fallback**（`SkillPower(...) * 2.2f`）必须仍在 —— 这是「apply_buff 写 death_ward
        /// 也会反爆」的强度来源（规格 §1.1 隐性现状②），删了它两条内置定义只剩 1 血保护。
        /// </summary>
        [Fact]
        public void SourceLock05b_CounterExplosionFallbackMultiplier2_2IsIntact()
        {
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.Contains("SkillDamageCalculator.SkillPower(soul.Level, soul.RingsAbsorbed) * 2.2f", hooks);
            // 有 profile 时走同一倍率（两条都是 2.2，禁一处改成 1.1 这种「温柔削弱」）
            Assert.Contains("CombatDamageApplier.ComputeSkillDamage(soul, profile.Skill, profile.Plan, 2.2f, primaryType)", hooks);
            // 反爆半径/近战参数也原样（PowerStrike 32 / 3.5）
            Assert.Contains("SkillCombatHelpers.PowerStrike(player, center, radius, counterDmg, 32f, 3.5f)", hooks);
        }

        // ============================================================================================
        // 四、载荷三段（回血 → 清负面 → 冷却）与一次性消费
        // ============================================================================================

        /// <summary>
        /// 锁⑥：`OnSaved` 内部严格按 ① 回血 ② 清负面 ③ 写冷却 的次序（规格 G1 的顺序），
        /// 且 `SetHealth` 用的是「保命后血量」而不是「原伤害结算前血量」。
        /// </summary>
        [Fact]
        public void SourceLock06_OnSavedRunsHealThenCleanseThenCooldown()
        {
            string runtime = ReadSource("src", "DeathWardSaveRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime, "public static bool OnSaved(Player player, SoulState soul, float now)");

            int healAt = body.IndexOf("ComputeHealAmount(", StringComparison.Ordinal);
            int setHpAt = body.IndexOf("player.SetHealth(", StringComparison.Ordinal);
            int cleanseAt = body.IndexOf("SkillCleanse.Apply(", StringComparison.Ordinal);
            int cdAt = body.IndexOf("SkillProjectiles.StartCooldown(", StringComparison.Ordinal);

            Assert.True(healAt > 0 && setHpAt > healAt, "回血必须先算 heal 再 SetHealth");
            Assert.True(cleanseAt > setHpAt, "清负面必须在回血之后（G1 的①→②）");
            Assert.True(cdAt > cleanseAt, "写冷却必须在最后（G1 的②→③）");

            // 血量必须走单源纯规则（禁在宿主里内联 min/max 第二份算式）
            Assert.Contains("DeathWardSaveRules.ComputeSavedHealth(", body);
            Assert.Contains("DeathWardSaveRules.ShouldWriteCooldown(", body);
        }

        /// <summary>锁⑥-b：profile 是一次性消费（先摘再执行），防「同一帧第二次 ApplyDamage」吃第二份回血（规格 R2）。</summary>
        [Fact]
        public void SourceLock06b_ProfileIsConsumedBeforeApplying()
        {
            string runtime = ReadSource("src", "DeathWardSaveRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime, "public static bool OnSaved(Player player, SoulState soul, float now)");

            int removeAt = body.IndexOf("s_profiles.Remove(soul);", StringComparison.Ordinal);
            int setHpAt = body.IndexOf("player.SetHealth(", StringComparison.Ordinal);
            Assert.True(removeAt > 0, "OnSaved 必须摘掉 profile（一次性消费）");
            Assert.True(removeAt < setHpAt, "必须先摘 profile 再回血（否则同帧第二击还能再回一次）");
            // 到期判据（规格 R4：旧 profile 不许串新护印）
            Assert.Contains("profile.ExpireAt", body);
        }

        /// <summary>锁⑥-c：写冷却用「回查已学技能」而不是裸 Order（G4：换魂/洗技后跳过 + WARN）。</summary>
        [Fact]
        public void SourceLock06c_CooldownWriteIsGuardedByLearnedSkillLookup()
        {
            string runtime = ReadSource("src", "DeathWardSaveRuntime.cs");
            Assert.Contains("FindLearned(soul, profile)", runtime);
            Assert.Contains("SkillSystem.FindLearnedByOrder(soul, profile.Order)", runtime);
            // G4 的提示必须是 Warning（不是静默跳过、也不是 Error 刷屏）
            Assert.Contains("LogWarning(\"[DeathWard] on_lethal_cd_s=", runtime);
        }

        // ============================================================================================
        // 五、写入点唯一 + 退世界清场 + 零新 RPC/ZDO
        // ============================================================================================

        /// <summary>
        /// 锁⑦：`DeathWardSaveRuntime.Register(` 全仓恰好 1 个调用点，且必须落在
        /// `ApplySingleBuffEntry` 的**本地本体分支**（`Ledger.Apply` 之后）。
        /// </summary>
        [Fact]
        public void SourceLock07_RegisterHasExactlyOneCallSite_InsideApplySingleBuffEntry()
        {
            var callers = new List<string>();
            foreach (string file in SourceFiles())
            {
                if (File.ReadAllText(file).IndexOf("DeathWardSaveRuntime.Register(", StringComparison.Ordinal) >= 0)
                {
                    callers.Add(Name(file));
                }
            }
            Assert.Equal(new[] { "SkillPayloadExecutor.cs" }, callers.ToArray());

            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            string body = SourceLockKit.ExtractMethodBody(executor, "private static string ApplySingleBuffEntry(");
            // R3a2：`stack_mode` 机制删 ⇒ 落账改回账本直写 `ctx.Soul.Ledger.Apply(`
            int applyAt = body.IndexOf("ctx.Soul.Ledger.Apply(request, now)", StringComparison.Ordinal);
            int registerAt = body.IndexOf("DeathWardSaveRuntime.Register(", StringComparison.Ordinal);
            Assert.True(applyAt > 0 && registerAt > applyAt, "登记必须在 Ledger.Apply 之后（落账了才算数）");
            // 归属谓词走 Core 单源（宿主禁写 `stat == StatusStat.DeathWard` 字面量）
            Assert.Contains("DeathWardSaveRules.IsSaveTriggeringStat(stat)", body);
            Assert.DoesNotContain("stat == StatusStat.DeathWard", body);
        }

        /// <summary>锁⑧：退世界/重生必须清 profile（CWT 弱键回收时机不确定，账本语义要求确定性复原）。</summary>
        [Fact]
        public void SourceLock08_ProfileIsClearedOnWorldExit()
        {
            Assert.Contains("DeathWardSaveRuntime.ClearAll()", ReadSource("src", "SkillSpecialHooks.cs"));
        }

        /// <summary>锁⑨：零新 RPC / 零持久 ZDO（规格 §1.4 的联机口径）——运行时里不许出现网络/ZDO 符号。</summary>
        [Fact]
        public void SourceLock09_NoNewRpcOrZdoInTheRuntime()
        {
            string runtime = ReadSource("src", "DeathWardSaveRuntime.cs");
            string[] forbidden =
            {
                "ZRoutedRpc", "ZNetView", "ZDOID", "SendApplyAllyBuff", "m_persistent", "DdApplyAllyBuff", "InvokeRPC"
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                Assert.DoesNotContain(forbidden[i], runtime);
            }
        }

        /// <summary>锁⑩：三个键的字面量在 `src/` 里各出现**恰好一次**（只在 <c>DeathWardSaveRules</c> 的常量声明处）。</summary>
        [Fact]
        public void SourceLock10_KeyLiteralsHaveASingleSource()
        {
            string[] keys =
            {
                DeathWardSaveRules.OnLethalHealPctKey,
                DeathWardSaveRules.OnLethalCleanseKey,
                DeathWardSaveRules.OnLethalCooldownKey
            };
            for (int k = 0; k < keys.Length; k++)
            {
                var hits = new List<string>();
                foreach (string file in SourceFiles())
                {
                    int count = CountOf(File.ReadAllText(file), "\"" + keys[k] + "\"");
                    if (count > 0) hits.Add(Name(file) + "×" + count);
                }
                Assert.Equal(new[] { "DeathWardSaveRules.cs×1" }, hits.ToArray());
            }
        }

        /// <summary>
        /// 锁⑪（G3 主约束）：三键全缺省时 `Register` 必须**摘掉**旧 profile（同一 soul 单槽），
        /// 否则上一条带载荷的护印会把计划串到这条「纯 1 血」护印上。
        /// </summary>
        [Fact]
        public void SourceLock11_RegisterWithoutPlanRemovesStaleProfile()
        {
            string runtime = ReadSource("src", "DeathWardSaveRuntime.cs");
            string body = SourceLockKit.ExtractMethodBody(runtime, "public static void Register(SoulState soul, string skillId, int order, DeathWardSavePlan plan,");
            int guardAt = body.IndexOf("if (!plan.HasAny)", StringComparison.Ordinal);
            int removeAt = body.IndexOf("s_profiles.Remove(soul);", StringComparison.Ordinal);
            Assert.True(guardAt >= 0, "Register 必须显式处理 HasAny=false");
            Assert.True(removeAt > guardAt, "HasAny=false 分支里必须摘掉旧 profile（防旧技载荷串新护印）");
            Assert.Contains("s_profiles.Add(soul, profile);", body);
        }

        /// <summary>
        /// 锁⑫（legacy 退役批·R2 **翻面**）：`DeathWardRuntime.Handle` 死方法（B5b 已摘注册、本批删方法）不再存在
        /// ⇒ 原「清旧计划在 ExecutePayloads 之前」的源码文本锁失去对象，改为**负锁**：死方法不得回潮，
        /// 增益机制本体（DeathWardSaveRuntime.ClearOne / TriggerCounterExplosion 载荷链）必须仍在。
        /// </summary>
        [Fact]
        public void SourceLock12_DeadHandleRemoved_AndGainMechanismKept()
        {
            string hooks = ReadSource("src", "SkillSpecialHooks.cs");
            Assert.DoesNotContain("public static bool Handle(SkillExecutionContext ctx)", hooks);
            // 增益机制本体保留：反炸入口 + 存档清账仍在（Handle 是 B5b 已摘注册的死形态，删它不动机制）
            Assert.Contains("public static void TriggerCounterExplosion(Player player, SoulState soul)", hooks);
            Assert.Contains("DeathWardSaveRuntime.ClearAll();", hooks);
            Assert.Contains("DeathWardRuntime.TriggerCounterExplosion(player, soul);", ReadSource("src", "CombatPatches.cs"));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static string Name(string path)
        {
            return Path.GetFileName(path);
        }

        private static IEnumerable<string> SourceFiles()
        {
            string root = Path.Combine(RepoRoot(), "src");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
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
