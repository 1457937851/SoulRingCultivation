using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 怪物年份词缀战斗行为批（spec: .scratch/mp-affix-impl/spec.md，2026-12-23 尘拍板）：
    /// keen 暴击 / leech 吸血 / poison·flame·frost 元素状态 / thunder 感电（踉跄×1.5 + 雷伤 20%）/ swift 攻速 ×1.2。
    /// 第 1 组 = Core 纯函数锁值；第 2 组 = 宿主接线源码锁（防「写了没人调」/「放进错误门」/「热路径每帧解析」）。
    /// </summary>
    public sealed class MonsterAffixCombatRulesTests
    {
        // ---------- 1. 纯函数 ----------

        [Theory]
        [InlineData("swift", 1.2f)]
        [InlineData("swift,heavy", 1.2f)]       // heavy 只影响移速（×0.85），不叠进攻速
        [InlineData("sharp,swift,poison", 1.2f)]
        [InlineData("sharp", 1f)]
        [InlineData("heavy", 1f)]
        [InlineData("", 1f)]
        [InlineData(null, 1f)]
        public void AttackSpeedMultiplier_OnlySwiftGivesBonus(string csv, float expected)
        {
            Assert.Equal(expected, MonsterAffixCombatRules.AttackSpeedMultiplier(csv), 4);
        }

        [Theory]
        [InlineData("keen", 0f, 1.5f)]
        [InlineData("keen", 0.1f, 1.5f)]
        [InlineData("keen", 0.1499f, 1.5f)]    // 阈值内（< 0.15）
        [InlineData("keen", 0.15f, 1f)]        // 恰在阈值 = 不暴击
        [InlineData("keen", 0.9f, 1f)]
        [InlineData("keen", float.NaN, 1f)]
        [InlineData("keen", -0.1f, 1f)]
        [InlineData("sharp,keen", 0.01f, 1.5f)]
        [InlineData("sharp", 0.01f, 1f)]       // 非 keen 永不暴击
        [InlineData("swift,leech", 0.01f, 1f)]
        [InlineData("", 0.01f, 1f)]
        [InlineData(null, 0.01f, 1f)]
        public void CritMultiplier_KeenOnlyAtFifteenPercentChanceForOnePointFive(string csv, float roll01, float expected)
        {
            Assert.Equal(expected, MonsterAffixCombatRules.CritMultiplier(csv, roll01), 4);
        }

        [Fact]
        public void CritMultiplier_ConstantsMatchSpec()
        {
            Assert.Equal(15f, MonsterAffixCombatRules.KeenCritChancePct);
            Assert.Equal(1.5f, MonsterAffixCombatRules.KeenCritMult);
        }

        [Fact]
        public void LifestealHeal_TakesSmallerOfDamagePctAndMaxHpCap()
        {
            // 伤害主导：1000 × 15% = 150 < 5000 × 10% = 500 ⇒ 150
            Assert.Equal(150f, MonsterAffixCombatRules.LifestealHeal("leech", 1000f, 5000f), 3);
            // 生命帽主导：10000 × 15% = 1500 > 1000 × 10% = 100 ⇒ 100
            Assert.Equal(100f, MonsterAffixCombatRules.LifestealHeal("leech", 10000f, 1000f), 3);
            // 组合词缀仍按 leech 生效
            Assert.Equal(150f, MonsterAffixCombatRules.LifestealHeal("sharp,leech,keen", 1000f, 5000f), 3);
        }

        [Theory]
        [InlineData("keen", 1000f, 5000f)]     // 非 leech → 0
        [InlineData("sharp", 1000f, 5000f)]
        [InlineData("", 1000f, 5000f)]
        [InlineData(null, 1000f, 5000f)]
        [InlineData("leech", 0f, 5000f)]       // 0 伤害 → 0
        [InlineData("leech", -100f, 5000f)]    // 负伤害 → 0
        [InlineData("leech", float.NaN, 5000f)]
        [InlineData("leech", 1000f, 0f)]       // 非法最大生命 → 0
        [InlineData("leech", 1000f, -5f)]
        [InlineData("leech", 1000f, float.NaN)]
        public void LifestealHeal_InvalidOrNonLeech_ReturnsZero(string csv, float damage, float maxHealth)
        {
            float heal = MonsterAffixCombatRules.LifestealHeal(csv, damage, maxHealth);
            Assert.False(float.IsNaN(heal) || float.IsInfinity(heal), "回血不得为非有限值");
            Assert.Equal(0f, heal);
        }

        [Theory]
        [InlineData("thunder", 1.5f)]
        [InlineData("sharp,thunder", 1.5f)]
        [InlineData("sharp", 1f)]
        [InlineData("flame", 1f)]
        [InlineData("", 1f)]
        [InlineData(null, 1f)]
        public void ShockStaggerMultiplier_OnlyThunder(string csv, float expected)
        {
            Assert.Equal(expected, MonsterAffixCombatRules.ShockStaggerMultiplier(csv), 4);
        }

        [Theory]
        [InlineData("thunder", 20f)]
        [InlineData("sharp,thunder", 20f)]
        [InlineData("sharp", 0f)]              // spec §3.6：非 thunder 返 0（非 thunder 不该加雷电伤害）
        [InlineData("flame", 0f)]
        [InlineData("", 0f)]
        [InlineData(null, 0f)]
        public void ShockLightningBonusPct_OnlyThunderReturnsTwenty(string csv, float expected)
        {
            Assert.Equal(expected, MonsterAffixCombatRules.ShockLightningBonusPct(csv), 4);
        }

        [Fact]
        public void Shock_ConstantsMatchSpec()
        {
            Assert.Equal(1.5f, MonsterAffixCombatRules.ShockStaggerMult, 4);
            Assert.Equal(50f, MonsterAffixCombatRules.ShockStaggerBonusPct, 4);
            Assert.Equal(20f, MonsterAffixCombatRules.ShockLightningPct, 4);
            Assert.Equal(15f, MonsterAffixCombatRules.LeechPct, 4);
            Assert.Equal(10f, MonsterAffixCombatRules.LeechMaxHpCapPct, 4);
            Assert.Equal(1.2f, MonsterAffixCombatRules.SwiftAtkMult, 4);
        }

        // ---------- 2. 宿主接线源码锁 ----------

        [Fact]
        public void SourceLock_CombatPatches_MonsterBranchWiresAllSixAffixBehaviors()
        {
            string raw = ReadSource("src", "CombatPatches.cs");
            string clean = StripComments(raw);

            Assert.True(CombatLockPasses(clean), "怪物词缀战斗行为接线源码锁不过：" + CombatLockFailReason(clean));

            // 自证一（封假绿）：把 keen 暴击调用行注释掉 → 剔注释后计数变 0 → 锁必须判红。
            string critLine = "float critMul = MonsterAffixCombatRules.CritMultiplier(affixCsv, UnityEngine.Random.value);";
            string critCommented = StripComments(CommentOutCodeLine(raw, critLine));
            Assert.NotEqual(clean, critCommented);
            Assert.False(CombatLockPasses(critCommented), "注释掉 keen 暴击调用后锁必须变红");

            // 自证二（封假绿）：删掉 thunder 踉跄的 m_staggerMultiplier > 0 门 → 锁必须判红（防凭空造踉跄）。
            string noGate = clean.Replace("if (shockMul > 1f && hit.m_staggerMultiplier > 0f)", "if (shockMul > 1f)");
            Assert.NotEqual(clean, noGate);
            Assert.False(CombatLockPasses(noGate), "删掉踉跄 >0 门后锁必须变红");

            // 自证三（封假绿）：删掉任一元素独立挂状态行（仅保留 2 处）→ 锁必须判红。
            string noFrost = clean.Replace("if (affixCsv.Contains(\"frost\")) CombatDamageApplier.ApplyElementStatus(__instance, \"frost\");", "");
            Assert.NotEqual(clean, noFrost);
            Assert.False(CombatLockPasses(noFrost), "删掉冰霜独立挂状态行后锁必须变红");

            // 自证四（封假红）：文件末尾追加注释引用调用原文 → 剔注释后锁必须仍绿。
            string quoted = StripComments(raw + "\n// 引用：float critMul = MonsterAffixCombatRules.CritMultiplier(affixCsv, UnityEngine.Random.value);\n");
            Assert.True(CombatLockPasses(quoted), "注释里引用调用原文不得假红");
        }

        [Fact]
        public void SourceLock_DdBuffs_SwiftAttackSpeedWiredWithoutPerFrameParsing()
        {
            string raw = ReadSource("src", "DdBuffs.cs");
            string clean = StripComments(raw);

            Assert.True(BuffsLockPasses(clean), "DdBuffs swift 攻速接线源码锁不过");

            // 自证一（封假绿）：每帧钩子去掉 swift 追踪 → 锁必须判红（否则 swift 怪物每步被原版复位抹掉加成）。
            string noTrack = clean.Replace("else if (DdAttackSlow.IsTracked(ch) || IsSwiftMonster(ch))", "else if (DdAttackSlow.IsTracked(ch))");
            Assert.NotEqual(clean, noTrack);
            Assert.False(BuffsLockPasses(noTrack), "去掉 swift 每帧追踪后锁必须变红");

            // 自证二（封假绿）：合成器退回「无减益即早退」旧守卫 → 锁必须判红（swift 被吞）。
            string oldGuard = clean.Replace("if (slowPct <= 0.01f && monsterAtkPct <= 0.01f) return;", "if (slowPct <= 0.01f) return;");
            Assert.NotEqual(clean, oldGuard);
            Assert.False(BuffsLockPasses(oldGuard), "退回旧守卫后锁必须变红");
        }

        [Fact]
        public void SourceLock_MonsterAffixEffects_NotCachedIntoRefreshCache()
        {
            // spec §5：新效果一律读实时 info.AffixCsv（dd_affix 不刷 RefreshCache）；缓存字段里不得偷偷存新效果。
            string monsterYear = StripComments(ReadSource("src", "MonsterYear.cs"));
            string refresh = SourceLockKit.ExtractMethodBody(monsterYear, "public void RefreshCache()");
            Assert.DoesNotContain("MonsterAffixCombatRules", refresh);
            Assert.DoesNotContain("swift", refresh);
            Assert.DoesNotContain("keen", refresh);
            Assert.DoesNotContain("leech", refresh);
        }

        // ---------- 3. 源码锁本体（纯函数，便于变异自证） ----------

        private static bool CombatLockPasses(string clean)
        {
            string reason;
            return CombatLockCheck(clean, out reason);
        }

        private static string CombatLockFailReason(string clean)
        {
            string reason;
            CombatLockCheck(clean, out reason);
            return reason;
        }

        private static bool CombatLockCheck(string clean, out string reason)
        {
            reason = "";
            if (CountOf(clean, "MonsterAffixCombatRules.CritMultiplier(") != 1) { reason = "CritMultiplier 调用点应恰 1 处"; return false; }
            if (CountOf(clean, "MonsterAffixCombatRules.LifestealHeal(") != 1) { reason = "LifestealHeal 调用点应恰 1 处"; return false; }
            if (CountOf(clean, "MonsterAffixCombatRules.ShockStaggerMultiplier(") != 1) { reason = "ShockStaggerMultiplier 调用点应恰 1 处"; return false; }
            if (CountOf(clean, "MonsterAffixCombatRules.ShockLightningBonusPct(") != 1) { reason = "ShockLightningBonusPct 调用点应恰 1 处"; return false; }
            if (CountOf(clean, "CombatDamageApplier.ApplyElementStatus(") != 3) { reason = "ApplyElementStatus 在 CombatPatches 应恰 3 处（poison/flame/frost 各自独立）"; return false; }

            // 切出怪物攻击者分支（不使用 Assert 版工具，失败返回 false 供变异自证）
            int branchAnchor = clean.IndexOf("if (attacker != null && !(attacker is Player))", StringComparison.Ordinal);
            if (branchAnchor < 0) { reason = "找不到怪物分支锚点"; return false; }
            int open = clean.IndexOf('{', branchAnchor);
            if (open < 0) { reason = "怪物分支缺花括号"; return false; }
            int close = SourceLockKit.FindMatchingBrace(clean, open);
            if (close <= open) { reason = "怪物分支花括号不闭合"; return false; }
            string branch = clean.Substring(open, close - open + 1);

            if (!branch.Contains("MonsterAffixCombatRules.CritMultiplier(")) { reason = "keen 暴击必须在怪物分支内"; return false; }
            if (!branch.Contains("MonsterAffixCombatRules.LifestealHeal(")) { reason = "leech 吸血必须在怪物分支内"; return false; }
            if (!branch.Contains("MonsterAffixCombatRules.ShockStaggerMultiplier(")) { reason = "thunder 踉跄必须在怪物分支内"; return false; }
            if (!branch.Contains("MonsterAffixCombatRules.ShockLightningBonusPct(")) { reason = "thunder 雷伤必须在怪物分支内"; return false; }
            // 多元素词缀：poison/flame/frost 各自独立判断各挂一次状态（不得退回 Affix.ElementOf 只挂首个元素）
            string statusPoison = "if (affixCsv.Contains(\"poison\")) CombatDamageApplier.ApplyElementStatus(__instance, \"poison\");";
            string statusFlame = "if (affixCsv.Contains(\"flame\")) CombatDamageApplier.ApplyElementStatus(__instance, \"fire\");";
            string statusFrost = "if (affixCsv.Contains(\"frost\")) CombatDamageApplier.ApplyElementStatus(__instance, \"frost\");";
            if (!branch.Contains(statusPoison)) { reason = "剧毒状态须独立判断挂到受害者 __instance"; return false; }
            if (!branch.Contains(statusFlame)) { reason = "烈焰状态须独立判断挂到受害者 __instance"; return false; }
            if (!branch.Contains(statusFrost)) { reason = "冰霜状态须独立判断挂到受害者 __instance"; return false; }
            if (branch.Contains("Affix.ElementOf(")) { reason = "元素状态须三行独立判断，不得用 Affix.ElementOf（只返回首个元素）"; return false; }

            // keen 在元素添头之前（烘进 total 基数的口径）
            int idxCrit = branch.IndexOf("MonsterAffixCombatRules.CritMultiplier(", StringComparison.Ordinal);
            int idxFlame = branch.IndexOf("if (affixCsv.Contains(\"flame\"))", StringComparison.Ordinal);
            if (idxFlame < 0 || idxCrit > idxFlame) { reason = "keen 暴击须在元素添头之前"; return false; }

            // thunder 雷伤行改走 ShockLightningBonusPct，不再保留旧的硬编码 0.15
            if (!branch.Contains("if (affixCsv.Contains(\"thunder\")) d.m_lightning += total * (MonsterAffixCombatRules.ShockLightningBonusPct(affixCsv) / 100f);"))
            { reason = "thunder 雷伤行未接入 ShockLightningBonusPct"; return false; }
            if (branch.Contains("d.m_lightning += total * 0.15f")) { reason = "thunder 雷伤行残留旧 0.15"; return false; }

            // 状态/感电只在 __instance is Player 门内
            int idxPlayerGate = branch.IndexOf("if (__instance is Player)", StringComparison.Ordinal);
            int idxStagger = branch.IndexOf("MonsterAffixCombatRules.ShockStaggerMultiplier(", StringComparison.Ordinal);
            int idxStatus = branch.IndexOf("CombatDamageApplier.ApplyElementStatus(", StringComparison.Ordinal);
            if (idxPlayerGate < 0 || idxStagger < idxPlayerGate || idxStatus < idxPlayerGate)
            { reason = "元素状态与 thunder 踉跄必须在 __instance is Player 门内"; return false; }
            if (branch.IndexOf(statusPoison, StringComparison.Ordinal) < idxPlayerGate
                || branch.IndexOf(statusFlame, StringComparison.Ordinal) < idxPlayerGate
                || branch.IndexOf(statusFrost, StringComparison.Ordinal) < idxPlayerGate)
            { reason = "三行元素状态都必须在 __instance is Player 门内"; return false; }

            // thunder 踉跄：必须带 m_staggerMultiplier > 0 门（防无踉跄攻击被凭空乘出 1.5）
            if (!branch.Contains("if (shockMul > 1f && hit.m_staggerMultiplier > 0f)"))
            { reason = "thunder 踉跄缺少 m_staggerMultiplier > 0 门"; return false; }
            if (!branch.Contains("CombatPipeline.ComputeStaggerMultiplier("))
            { reason = "thunder 踉跄未走 CombatPipeline.ComputeStaggerMultiplier 单源"; return false; }

            // leech 在 hit.m_damage = d（元素添头写完）之后按最终伤害结算
            int idxDamageWrite = branch.IndexOf("hit.m_damage = d;", StringComparison.Ordinal);
            int idxLeech = branch.IndexOf("MonsterAffixCombatRules.LifestealHeal(", StringComparison.Ordinal);
            if (idxDamageWrite < 0 || idxLeech < idxDamageWrite)
            { reason = "leech 吸血须在元素添头写完之后结算"; return false; }
            if (!branch.Contains("hit.GetTotalDamage()"))
            { reason = "leech 吸血基数须读最终 hit.GetTotalDamage()"; return false; }
            if (!branch.Contains("attacker.SetHealth(Mathf.Min(attacker.GetMaxHealth(), attacker.GetHealth() + leechHeal))"))
            { reason = "leech 回血须按上限钳制写入 attacker"; return false; }

            return true;
        }

        private static bool BuffsLockPasses(string clean)
        {
            string sync = SourceLockKit.ExtractMethodBody(clean, "public static void SyncCharacterAnimatorSpeed(");
            if (!sync.Contains("monsterInfo.AffixCsv.Contains(\"swift\")")) return false;
            if (!sync.Contains("monsterAtkPct = (MonsterAffixCombatRules.SwiftAtkMult - 1f) * 100f;")) return false;
            if (!sync.Contains("if (slowPct <= 0.01f && monsterAtkPct <= 0.01f) return;")) return false;
            if (!sync.Contains("anim.speed = CombatPipeline.ComputeAnimatorSpeed(monsterAtkPct, 100f, 1f, slowPct);")) return false;
            // 热路径不得每帧调 FromCsv / AttackSpeedMultiplier（零分配直判）
            if (sync.Contains("Affix.FromCsv(")) return false;
            if (sync.Contains("MonsterAffixCombatRules.AttackSpeedMultiplier(")) return false;

            int idxRead = sync.IndexOf("monsterInfo.AffixCsv.Contains(\"swift\")", StringComparison.Ordinal);
            int idxGuard = sync.IndexOf("if (slowPct <= 0.01f && monsterAtkPct <= 0.01f) return;", StringComparison.Ordinal);
            int idxWrite = sync.IndexOf("anim.speed = CombatPipeline.ComputeAnimatorSpeed(monsterAtkPct,", StringComparison.Ordinal);
            if (idxRead < 0 || idxGuard < 0 || idxWrite < 0 || !(idxRead < idxGuard && idxGuard < idxWrite)) return false;

            string hook = SourceLockKit.ExtractMethodBody(clean, "static void Postfix(CharacterAnimEvent __instance)");
            if (!hook.Contains("else if (DdAttackSlow.IsTracked(ch) || IsSwiftMonster(ch))")) return false;

            string helper = SourceLockKit.ExtractMethodBody(clean, "private static bool IsSwiftMonster(Character ch)");
            if (!helper.Contains("info.AffixCsv.Contains(\"swift\")")) return false;
            return true;
        }

        // ---------- helpers ----------

        private static string CommentOutCodeLine(string text, string codeLine)
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim() == codeLine)
                {
                    lines[i] = "// " + lines[i];
                    break;
                }
            }
            return string.Join("\n", lines);
        }

        private static int CountOf(string text, string needle)
        {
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
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }
    }
}
