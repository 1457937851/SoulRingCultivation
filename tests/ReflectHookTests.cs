using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 单5（技能名实对齐波 §1.6-3）：「反伤结算抽独立钩子」防复发锁。
    ///
    /// 背景（记债①）：全仓唯一的反伤结算读点原先埋在受击被动触发链的下游——
    /// <c>PassiveRuntime.TriggerOnHitTaken</c> → 无 V2 被动条目 return → 被动未触发/概率未过 return → 才读
    /// <c>soul.Ledger.GetStat(StatusStat.ReflectPct)</c> 造反射 HitData。
    /// 后果：玩家没有触发型 <c>on_hit_taken</c> 被动（或概率没过）时，主动反伤 buff（W12_A03/W12_A04 荆棘）
    /// 与防具真身 +20% 反伤全部静默失效。
    ///
    /// 现在反伤结算移入独立的 <c>TriggerReflectOnHitTaken</c>，挂在 <c>CombatPatches</c> 的受击补丁上、
    /// 被动门控之外，只依赖「账本 ReflectPct + on_hit_taken 被动 damage_pct 聚合」，不掷概率。
    /// 本文件锁三件事：①反伤读点不在被动门控内（源码锁）②反射 HitData 构造与反伤结算单源
    /// ③纯函数（叠加/封顶/零值不反/保底 1 点）真值表。
    /// 硬化 A3 追加两项：④纯函数对 NaN/±Inf 入参返回 0（不把「算不出来」当「算出 1 点」）
    /// ⑤受击三段早退序列收口到 `TryPrepareIncomingHit` 单源，且保底常数只许在 Core 存在一份。
    /// </summary>
    public sealed class ReflectHookTests
    {
        // ---------- 1. 纯函数真值表：被动 + 账本反伤叠加与封顶（口径与改前一致） ----------

        [Theory]
        [InlineData(0f, 20f, 20f)]      // 只有账本（防具真身 +20% 反伤 / W12_A03·A04 荆棘 buff 20%）：改前静默失效的那条路
        [InlineData(8f, 20f, 28f)]      // 被动 W12_P05 8% + 真身 20% → 叠加（改前口径，不是取 max）
        [InlineData(6f, 20f, 26f)]      // 被动 B15_P02 6% + 真身 20%
        [InlineData(10f, 0f, 10f)]      // 只有被动反伤，无 buff/真身
        [InlineData(0f, 0f, 0f)]        // 两边都为 0 → 不反伤
        [InlineData(-5f, 10f, 10f)]     // 负值不参与合计（只钳 0）
        [InlineData(60f, 60f, 100f)]    // 合计封顶 100%：反射不超过受击伤害
        [InlineData(200f, 200f, 100f)]  // 极端值同样封顶 100%
        public void CombineReflectPct_SumsPassiveAndLedgerThenCapsAtHundred(
            float passiveReflectPct, float statusReflectPct, float expected)
        {
            Assert.Equal(expected, CombatPipeline.CombineReflectPct(passiveReflectPct, statusReflectPct), 3);
        }

        // ---------- 2. 纯函数真值表：反伤伤害（零百分比不反、保底 1 点、比例换算） ----------

        [Theory]
        [InlineData(100f, 0f, 0f)]      // 无反伤百分比（账本与被动的合计为 0）→ 不结算、不造 HitData
        [InlineData(100f, -20f, 0f)]    // 负值同样不反
        [InlineData(0f, 20f, 0f)]       // 零伤害来袭（如全被抗性/格挡吃干）→ 不反
        [InlineData(100f, 20f, 20f)]    // 正常：受击 100 × 20% = 20
        [InlineData(100f, 100f, 100f)]  // 封顶后最多等量反射
        [InlineData(1000f, 50f, 500f)]  // 大伤害按比例
        [InlineData(10f, 5f, 1f)]       // 0.5 → 保底 1 点（改前 Mathf.Max(1f, ...) 口径）
        [InlineData(0.5f, 100f, 1f)]    // 0.5 → 保底 1 点
        // 硬化 A3（与 M8 攻速波 GAP-3 同族口径）：非有限入参一律「不成立的反伤」→ 返回 0 不结算。
        // 改前 NaN 两关都拦不住（`<= 0f` 对 NaN 为 false、`raw > 1f` 对 NaN 也为 false）会落到保底 1 点，
        // ±Inf 则会把 Inf 写进攻击者血量——这两种都是「算不出来还硬结」，比不反更危险。
        [InlineData(float.NaN, 20f, 0f)]                    // 来袭伤害 NaN → 不反（改前会假反 1 点）
        [InlineData(100f, float.NaN, 0f)]                   // 反伤百分比 NaN → 不反（改前会假反 1 点）
        [InlineData(float.PositiveInfinity, 20f, 0f)]       // 来袭伤害 +Inf → 不反（改前会把 +Inf 结算出去）
        [InlineData(float.NegativeInfinity, 20f, 0f)]       // 来袭伤害 -Inf → 不反
        [InlineData(100f, float.PositiveInfinity, 0f)]      // 反伤百分比 +Inf → 不反
        [InlineData(100f, float.NegativeInfinity, 0f)]      // 反伤百分比 -Inf → 不反
        [InlineData(float.NaN, float.NaN, 0f)]              // 两边都非法 → 不反
        public void ComputeReflectDamage_ZeroPctDoesNotReflectAndMinDamageIsOne(
            float incomingTotal, float reflectPct, float expected)
        {
            Assert.Equal(expected, CombatPipeline.ComputeReflectDamage(incomingTotal, reflectPct), 3);
        }

        [Fact]
        public void ComputeReflectDamage_IsPureCoreFunctionWithoutHostState()
        {
            string core = StripComments(ReadSource("src", "Core", "CombatPipeline.cs"));
            string body = ExtractMethodBody(core, "public static float ComputeReflectDamage(");

            // 纯函数：不得反向依赖宿主（Player/Time/UnityEngine 随机），否则离线真值表无法证明反伤口径
            Assert.DoesNotContain("Time.", body);
            Assert.DoesNotContain("Player.", body);
            Assert.DoesNotContain("UnityEngine.Random", body);
            // 保底伤害必须是命名常量单源，不得再在宿主里手写 Mathf.Max(1f, ...)
            Assert.Contains("ReflectMinDamage", body);
        }

        // ---------- 3. 源码锁：反伤读点已离开受击被动门控 ----------

        [Fact]
        public void SourceLock_PassiveOnHitTakenPipelineNoLongerSettlesReflect()
        {
            string body = OnHitTakenBody();

            // 门控仍在（被动管线其余逻辑零改动；15b 掷点已收口进共享门 PassEventGate，语义不变）
            Assert.Contains("EvaluateOnHitTaken", body);
            Assert.Contains("PassEventGate(soul, entries, PassiveTrigger.OnHitTaken, res)", body);
            Assert.Contains("ApplyEventBuffPackage", body);
            // 但反伤读数与反射 HitData 构造必须已经搬走：留第二份＝同语义两处各写，本断言必须失败
            Assert.DoesNotContain("ReflectPct", body);
            Assert.DoesNotContain("CombineReflectPct", body);
            Assert.DoesNotContain("m_ranged = true", body);
            Assert.DoesNotContain("vfx_HitSparks", body);
        }

        [Fact]
        public void SourceLock_IndependentHookReadsLedgerWithoutPassiveTriggerGate()
        {
            string body = ReflectHookBody();

            // 只依赖账本 + 被动聚合读数
            Assert.Contains("GetStat(StatusStat.ReflectPct", body);
            Assert.Contains("CombineReflectPct(", body);
            Assert.Contains("ComputeReflectDamage(", body);
            // 不得重新引入被动门控：没有概率掷骰、不看 Triggered、不数 entries（否则回到记债①的病）
            Assert.DoesNotContain("RollChance", body);
            Assert.DoesNotContain(".Triggered", body);
            Assert.DoesNotContain("entries.Count", body);
            // 顺序：先读账本，再算百分比，再算伤害，最后才结算到攻击者
            int idxRead = body.IndexOf("GetStat(StatusStat.ReflectPct", StringComparison.Ordinal);
            int idxCombine = body.IndexOf("CombineReflectPct(", StringComparison.Ordinal);
            int idxDmg = body.IndexOf("ComputeReflectDamage(", StringComparison.Ordinal);
            int idxSettle = body.IndexOf("attacker.Damage(", StringComparison.Ordinal);
            Assert.True(idxRead >= 0 && idxCombine > idxRead, "反伤必须先读账本再合并百分比");
            Assert.True(idxDmg > idxCombine, "反伤伤害必须由合并后的百分比算出");
            Assert.True(idxSettle > idxDmg, "必须先算反射伤害再结算到攻击者");
        }

        [Fact]
        public void SourceLock_PassiveReflectReadingDoesNotRollChance()
        {
            string source = StripComments(ReadSource("src", "PassiveRuntime.cs"));
            string body = ExtractMethodBody(source, "private static float ResolveOnHitTakenPassiveReflectPct(");

            // on_hit_taken 的 damage_pct（引擎按反伤解释）只取聚合读数，不掷概率——
            // 现值数据 4 行 chance 均为默认 100，去掉掷骰对既有数据零行为变化（见交付报告语义说明）
            Assert.Contains("EvaluateOnHitTaken", body);
            Assert.Contains("ReflectPct", body);
            Assert.DoesNotContain("RollChance", body);
            // 仍受 V2 被动启用门控（被动不存在时不得凭空产生反伤）
            Assert.Contains("usesV2", body);
        }

        // ---------- 4. 源码锁：反伤结算与反射 HitData 构造单源 ----------

        [Fact]
        public void SourceLock_ReflectHitIsConstructedInExactlyOnePlace()
        {
            string src = RepoRoot() + Path.DirectorySeparatorChar + "src";
            int reflectMarkerFiles = 0;
            int reflectMarkerHits = 0;
            int ledgerReads = 0;
            int combineCalls = 0;
            int hookCalls = 0;

            // 反射 HitData 的远程标记（`reflectHit.m_ranged = true;`）只能有一处构造，且必须全在同一文件里（＝单源）。
            // 片 B6-c（D2）：针眼收窄到 `reflectHit.` 前缀 —— 受击投送侧的 `hit.m_ranged = true;`（PvP 反伤回环护栏）
            // 是本片**故意**新增的第二个远程标记点，与反伤无关（它标的是投送命中，不是反射命中）。
            // 旧针眼 `m_ranged = true;` 会把这两处混成一类，锁的本意（反伤不得有两份）反而被扩成「全仓只能有一处远程标记」，
            // 那不是本锁要守的事实。
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string text = StripComments(File.ReadAllText(file).Replace("\r\n", "\n"));
                if (Path.GetFileName(file) == "CombatPipeline.cs") continue; // 纯函数定义处不算结算点

                reflectMarkerHits += CountOf(text, "reflectHit.m_ranged = true;");
                if (CountOf(text, "reflectHit.m_ranged = true;") > 0) reflectMarkerFiles++;
                ledgerReads += CountOf(text, "GetStat(StatusStat.ReflectPct");
                combineCalls += CountOf(text, "CombatPipeline.CombineReflectPct(");
                hookCalls += CountOf(text, "PassiveRuntime.TriggerReflectOnHitTaken(");
            }

            // 反射 HitData（m_ranged=true）只能有一处构造，且必须全在同一文件里（＝单源）
            Assert.Equal(1, reflectMarkerHits);
            Assert.Equal(1, reflectMarkerFiles);
            // 账本 ReflectPct 只有一个读点（改前那一处已搬走，原位置不留第二份）
            Assert.Equal(1, ledgerReads);
            // 百分比合并只有一处调用（CombineReflectPct 本身定义在 Core，调用点唯一）
            Assert.Equal(1, combineCalls);
            // 独立钩子在全仓只有一处调用点（钩子挂一次，不在多处重复结算）
            Assert.Equal(1, hookCalls);
        }

        // ---------- 5. 源码锁：调用点挂在同一受击伤害钩子上、被动门控之外与减伤写回之前 ----------

        [Fact]
        public void SourceLock_CallSiteSitsInVictimDamagePatchBeforeMitigationAndPassivePipeline()
        {
            string patch = StripComments(ReadSource("src", "CombatPatches.cs"));
            int classAt = patch.IndexOf("public static class PatchCombatVictimDefense", StringComparison.Ordinal);
            Assert.True(classAt >= 0, "受击防御补丁类 PatchCombatVictimDefense 不存在，源码锁失效");
            string prefixBody = ExtractMethodBody(patch.Substring(classAt), "static bool Prefix(Character __instance, long sender, HitData hit)");

            int idxSoul = prefixBody.IndexOf("var soul = SoulState.Ensure(player);", StringComparison.Ordinal);
            int idxReflect = prefixBody.IndexOf("PassiveRuntime.TriggerReflectOnHitTaken(", StringComparison.Ordinal);
            int idxPassive = prefixBody.IndexOf("PassiveRuntime.TriggerOnHitTaken(", StringComparison.Ordinal);
            int idxMitigation = prefixBody.IndexOf("hit.m_damage = d;", StringComparison.Ordinal);

            Assert.True(idxSoul >= 0, "受击补丁不再取 SoulState，源码锁失效");
            Assert.True(idxReflect >= 0, "受击补丁未调用反伤独立钩子——反伤会重新退回被动门控内");
            Assert.True(idxPassive >= 0, "受击补丁不再调用受击被动管线，源码锁失效");
            Assert.True(idxMitigation >= 0, "受击补丁不再写回减伤结果，源码锁失效");

            Assert.True(idxSoul < idxReflect, "反伤钩子必须在取出 SoulState 之后调用");
            // 反伤在被动管线之前：被动条目缺失/未触发/概率未过/被动自身异常都拦不住反伤
            Assert.True(idxReflect < idxPassive, "反伤钩子必须在受击被动管线之前调用（否则被动早退仍会吞掉反伤）");
            // 反射伤害基数保持改前口径：防御减伤写回 hit.m_damage 之前取 GetTotalDamage()
            Assert.True(idxReflect < idxMitigation, "反伤必须在防御减伤写回之前结算（改前基数口径）");
            // 同一个受击补丁内只能挂一次反伤结算
            Assert.Equal(1, CountOf(prefixBody, "PassiveRuntime.TriggerReflectOnHitTaken("));
        }

        // ---------- 6. 源码锁：触发语义清单与改前一致（环境自伤/持续跳伤过滤、仅近战） ----------

        [Fact]
        public void SourceLock_ReflectKeepsSameHitEligibilitySemanticsAsBefore()
        {
            string source = StripComments(ReadSource("src", "PassiveRuntime.cs"));

            // 环境自伤与自然持续跳伤清单仍是同一份（被动管线与反伤共用谓词，不各写一份）
            string gate = ExtractMethodBody(source, "private static bool IsCombatIncomingHit(HitData hit)");
            foreach (string excluded in new[]
                     {
                         "HitData.HitType.Self", "HitData.HitType.Fall", "HitData.HitType.Drowning",
                         "HitData.HitType.Burning", "HitData.HitType.Freezing", "HitData.HitType.Poisoned",
                         "HitData.HitType.Smoke", "HitData.HitType.Water"
                     })
            {
                Assert.Contains(excluded, gate);
            }

            // 玩家对玩家需要 PVP 开启；m_ignorePVP 放行
            string hostile = ExtractMethodBody(source, "private static bool IsHostileIncomingSource(Player player, HitData hit, Character attacker)");
            Assert.Contains("IsPVPEnabled", hostile);
            Assert.Contains("m_ignorePVP", hostile);

            // 只反近战命中（改前 !hit.m_ranged 口径）；反射伤害自身 m_ranged=true 因此不会链式反伤
            string hook = ReflectHookBody();
            Assert.Contains("if (hit.m_ranged) return;", hook);
            Assert.Contains("reflectHit.m_ranged = true;", hook);
            // 攻击者必须存在、存活、不是自己
            Assert.Contains("attacker == null || attacker == player || attacker.IsDead()", hook);

            // 保底 1 点只许存在于 Core 的 ReflectMinDamage 单源：宿主再手写一份即双写回归（硬化 A3）
            Assert.DoesNotContain("Mathf.Max(1f", hook);
            Assert.DoesNotContain("ReflectMinDamage", hook);
        }

        // ---------- 7. 源码锁：三段早退序列已收口到共用方法（硬化 A3） ----------

        [Fact]
        public void SourceLock_IncomingHitEarlyReturnSequenceIsSingleSourced()
        {
            string source = StripComments(ReadSource("src", "PassiveRuntime.cs"));

            // 三段早退（环境/持续跳伤过滤 → 零伤害跳过 → 攻击者归因）只在共用方法里出现一次
            const string signature = "private static bool TryPrepareIncomingHit(Player player, HitData hit";
            Assert.Equal(1, CountOf(source, signature));
            string shared = ExtractMethodBody(source, signature);
            Assert.Contains("IsCombatIncomingHit(hit)", shared);
            Assert.Contains("hit.GetTotalDamage()", shared);
            Assert.Contains("hit.GetAttacker()", shared);
            Assert.Contains("IsHostileIncomingSource(player, hit, source)", shared);

            // 顺序与改前两处手写序列一致：先过滤环境/持续跳伤，再判伤害，再取攻击者归因
            int idxGate = shared.IndexOf("IsCombatIncomingHit(hit)", StringComparison.Ordinal);
            int idxDamage = shared.IndexOf("hit.GetTotalDamage()", StringComparison.Ordinal);
            int idxAttacker = shared.IndexOf("hit.GetAttacker()", StringComparison.Ordinal);
            int idxHostile = shared.IndexOf("IsHostileIncomingSource(player, hit, source)", StringComparison.Ordinal);
            Assert.True(idxGate >= 0 && idxDamage > idxGate, "必须先过滤环境自伤/持续跳伤再判伤害");
            Assert.True(idxAttacker > idxDamage, "必须判过伤害再取攻击者（改前顺序）");
            Assert.True(idxHostile > idxAttacker, "攻击者归因判定必须在取到攻击者之后");

            // 尾部结构锚点：防 ExtractMethodBody 因花括号异常截短而让上面的顺序锁变成“截出来就算过”
            Assert.Equal(4, CountOf(shared, "return false;"));
            Assert.Equal(1, CountOf(shared, "return true;"));
            Assert.Contains("incomingTotal = total;", shared);

            // 两个钩子都只调用共用方法，不再各写一份序列（出现任一段即双写回归）
            foreach (string body in new[] { OnHitTakenBody(), ReflectHookBody() })
            {
                Assert.Contains("TryPrepareIncomingHit(", body);
                Assert.DoesNotContain("IsCombatIncomingHit(", body);
                Assert.DoesNotContain("GetTotalDamage()", body);
                Assert.DoesNotContain("GetAttacker()", body);
                Assert.DoesNotContain("IsHostileIncomingSource(", body);
            }

            // 共用序列恰好两个调用点（受击被动管线 + 反伤结算钩子），多一处即有人又重新手写
            Assert.Equal(2, CountOf(source, "TryPrepareIncomingHit(player, hit"));
        }

        // ---------- helpers ----------

        private static string OnHitTakenBody()
        {
            return ExtractMethodBody(StripComments(ReadSource("src", "PassiveRuntime.cs")),
                "public static void TriggerOnHitTaken(Player player, SoulState soul, HitData hit)");
        }

        private static string ReflectHookBody()
        {
            return ExtractMethodBody(StripComments(ReadSource("src", "PassiveRuntime.cs")),
                "public static void TriggerReflectOnHitTaken(Player player, SoulState soul, HitData hit)");
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(text, signature);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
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
