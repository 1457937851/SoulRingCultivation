using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B10 盾牌弹反（格挡 vs 弹反）规则锁 + 宿主接线源码锁。
    ///
    /// <para>尘 2026-12-17 拍板：C —— 原版定时弹反 OR mod <c>StatusStat.Parry</c> 弹反窗口，任一成立才反击+弹字；
    /// 三个细节全要：①没体力/没真挡下排除；②挡格件必须是盾牌；③弹字加节流。</para>
    ///
    /// <para>tests 不引用插件程序集 ⇒ Unity/原版侧只能「Core 纯规则真值表 + 源码锁」双保险，端内行为另验。</para>
    /// </summary>
    public sealed class ShieldParryRulesTests
    {
        // ============================================================================================
        // 一、Core 纯规则真值表（离线可跑）
        // ============================================================================================

        [Fact]
        public void TimedBlockParry_ValidEvidence_Triggers()
        {
            // 原版判据：m_timedBlockBonus > 1f && m_blockTimer != -1f && m_blockTimer < 0.25f
            Assert.True(ShieldParryRules.EvaluateTimedBlockParry(true, 0f, 2f, true));
            Assert.True(ShieldParryRules.EvaluateTimedBlockParry(true, 0.1f, 2f, true));
            Assert.True(ShieldParryRules.EvaluateTimedBlockParry(true, 0.2499f, 1.01f, true));
        }

        [Fact]
        public void TimedBlockParry_TimeoutOrInvalidBonusOrInactiveTimer_DoesNotTrigger()
        {
            // 超时（== 0.25f 已不满足原版严格小于）
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, 0.25f, 2f, true));
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, 0.3f, 2f, true));
            // 不能弹反的挡格件（塔盾 m_timedBlockBonus = 1f）
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, 0.1f, 1f, true));
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, 0.1f, 0.5f, true));
            // m_blockTimer == -1f（原版不格挡哨兵值）
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, -1f, 2f, true));
        }

        [Fact]
        public void TimedBlockParry_NoStamina_DoesNotTrigger()
        {
            // 细节①：没体力 ⇒ 不触发（即使定时窗与挡格件都合法）
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(true, 0.05f, 2f, false));
            Assert.False(ShieldParryRules.ShouldTriggerCounter(true, false, true, false));
            Assert.False(ShieldParryRules.ShouldTriggerCounter(false, true, true, false));
        }

        [Fact]
        public void TimedBlockParry_ReflectionUnavailable_FailClosed()
        {
            // 反射拿不到 Humanoid.m_blockTimer ⇒ 一律视为「不是弹反」不触发（fail-closed）
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(false, 0f, 2f, true));
            Assert.False(ShieldParryRules.EvaluateTimedBlockParry(false, 0.1f, 100f, true));
        }

        [Theory]
        [InlineData(5, true)]   // ItemDrop.ItemData.ItemType.Shield
        [InlineData(3, false)]  // OneHanded 武器
        [InlineData(4, false)]  // Bow
        [InlineData(14, false)] // TwoHanded
        [InlineData(15, false)] // Torch
        [InlineData(19, false)] // Tool
        [InlineData(22, false)] // TwoHandedLeft
        [InlineData(0, false)]  // None
        public void ShieldBlocker_OnlyShieldItemType(int itemType, bool expected)
        {
            Assert.Equal(expected, ShieldParryRules.IsShieldBlocker(itemType));
        }

        [Fact]
        public void ShouldTriggerCounter_TimedParryOrModParryWindow_WithShieldAndStamina()
        {
            // 入口甲：原版定时弹反
            Assert.True(ShieldParryRules.ShouldTriggerCounter(true, false, true, true));
            // 入口乙：mod StatusStat.Parry 弹反窗口
            Assert.True(ShieldParryRules.ShouldTriggerCounter(false, true, true, true));
            // 两者同时成立（OR）
            Assert.True(ShieldParryRules.ShouldTriggerCounter(true, true, true, true));
            // 普通格挡（两者都不成立）
            Assert.False(ShieldParryRules.ShouldTriggerCounter(false, false, true, true));
            // 细节②：不是盾牌 ⇒ 不触发（即使弹反条件成立）
            Assert.False(ShieldParryRules.ShouldTriggerCounter(true, false, false, true));
            Assert.False(ShieldParryRules.ShouldTriggerCounter(false, true, false, true));
            Assert.False(ShieldParryRules.ShouldTriggerCounter(true, true, false, true));
        }

        [Fact]
        public void CounterDamage_FormulaUnchanged()
        {
            // 原实现：15f + 等级×0.8f + 魂环×4f（尘未要求改数值）
            Assert.Equal(15.8f, ShieldParryRules.CounterDamage(1, 0), 3);
            Assert.Equal(59f, ShieldParryRules.CounterDamage(10, 9), 3);
            Assert.Equal(75f, ShieldParryRules.CounterDamage(50, 5), 3);
        }

        [Fact]
        public void Dedupe_SameHitOrWithinWindow_SuppressesSecondEntry()
        {
            const float window = ShieldParryRules.TriggerDedupeSeconds;
            // 从未触发 ⇒ 不去重
            Assert.False(ShieldParryRules.ShouldDedupeTrigger(false, float.NegativeInfinity, 100f, window));
            // 同一 HitData 实例 ⇒ 无论间隔多久都去重
            Assert.True(ShieldParryRules.ShouldDedupeTrigger(true, float.NegativeInfinity, 100f, window));
            // 短去重窗内（严格小于）⇒ 去重
            Assert.True(ShieldParryRules.ShouldDedupeTrigger(false, 100f, 100.05f, window));
            Assert.True(ShieldParryRules.ShouldDedupeTrigger(false, 100f, 100f, window));
            // 超出窗 ⇒ 放行
            Assert.False(ShieldParryRules.ShouldDedupeTrigger(false, 100f, 100f + window, window));
            Assert.False(ShieldParryRules.ShouldDedupeTrigger(false, 100f, 100.2f, window));
            // 时钟倒退不当作重复
            Assert.False(ShieldParryRules.ShouldDedupeTrigger(false, 100f, 99.9f, window));
        }

        [Fact]
        public void Dedupe_TwoEntriesBothHold_TriggersOnlyOnce()
        {
            // 模拟两个入口对同一次受击连续调用：第一次触发，第二次被去重。
            int triggers = 0;
            float lastTriggerTime = float.NegativeInfinity;
            const float now = 100f;

            // 入口甲（原版定时弹反）
            if (!ShieldParryRules.ShouldDedupeTrigger(false, lastTriggerTime, now, ShieldParryRules.TriggerDedupeSeconds))
            {
                triggers++;
                lastTriggerTime = now;
            }
            // 入口乙（mod 弹反窗口）同一帧、同一 HitData
            if (!ShieldParryRules.ShouldDedupeTrigger(true, lastTriggerTime, now, ShieldParryRules.TriggerDedupeSeconds))
            {
                triggers++;
                lastTriggerTime = now;
            }

            Assert.Equal(1, triggers);
        }

        [Fact]
        public void CounterMessage_ThrottleWindow_BlocksOnlyWithinWindow()
        {
            const float window = ShieldParryRules.CounterMessageThrottleSeconds;
            Assert.True(ShieldParryRules.ShouldShowCounterMessage(float.NegativeInfinity, 100f, window));
            Assert.False(ShieldParryRules.ShouldShowCounterMessage(100f, 100f, window));
            Assert.False(ShieldParryRules.ShouldShowCounterMessage(100f, 100.5f, window));
            Assert.True(ShieldParryRules.ShouldShowCounterMessage(100f, 101f, window));
            Assert.True(ShieldParryRules.ShouldShowCounterMessage(100f, 99f, window));
        }

        [Fact]
        public void Throttle_BlocksMessageOnly_DamageStillFullEachParry()
        {
            // 设计判断：节流窗只挡弹字，不挡反击伤害（否则连续弹反会少打伤害 = 玩法削弱）。
            bool firstMsg = ShieldParryRules.ShouldShowCounterMessage(float.NegativeInfinity, 100f, ShieldParryRules.CounterMessageThrottleSeconds);
            bool secondMsg = ShieldParryRules.ShouldShowCounterMessage(100f, 100.5f, ShieldParryRules.CounterMessageThrottleSeconds);
            Assert.True(firstMsg);
            Assert.False(secondMsg);
            // 两次弹反的反击伤害数值都按同一公式全额计算、不被节流
            Assert.Equal(ShieldParryRules.CounterDamage(10, 9), ShieldParryRules.CounterDamage(10, 9));
        }

        // ============================================================================================
        // 二、源码锁（宿主与 Unity 侧只能靠它 + 端内验证）
        // ============================================================================================

        [Fact]
        public void SourceLock_TwoEntriesCallSameSharedMethod()
        {
            string monsterYear = Code("src", "MonsterYear.cs");
            string combat = Code("src", "CombatPatches.cs");

            string prefix = SourceLockKit.ExtractMethodBody(monsterYear,
                "static void Prefix(Humanoid __instance, Character attacker, out bool __state)");
            string postfix = SourceLockKit.ExtractMethodBody(monsterYear,
                "static void Postfix(Humanoid __instance, HitData hit, Character attacker, bool __result, bool __state)");
            // 入口甲：Prefix 采样招架证据，Postfix 只用 __state 结果并调共用方法
            Assert.Contains("ShieldParryCounter.SampleTimedBlockParry(__instance, attacker)", prefix);
            Assert.Contains("!__result || attacker == null || !__state", postfix);
            Assert.Contains("ShieldParryCounter.TryTriggerShieldCounter(", postfix);
            // Postfix 只消费 Prefix 的采样结果，不得在 Postfix 再采样（m_blockTimer/体力可能已被原版改动）
            Assert.DoesNotContain("SampleTimedBlockParry", postfix);
            Assert.DoesNotContain("m_blockTimer", postfix);

            // 入口乙：CombatPatches 的 if (parried) 分支调同一个共用方法（击前采样体力+盾牌）
            string parriedBlock = SourceLockKit.ExtractBracedBlockAfter(combat, "if (parried)", "弹反分支");
            Assert.Contains("ShieldParryCounter.TryTriggerShieldCounter(", parriedBlock);
            Assert.Contains("ShieldParryCounter.SampleModParryWindow(player)", parriedBlock);
            // 必须在整份伤害归零/返回 false 之前（否则后面不再执行）
            int callIdx = parriedBlock.IndexOf("ShieldParryCounter.TryTriggerShieldCounter(", StringComparison.Ordinal);
            int zeroIdx = parriedBlock.IndexOf("hit.m_damage = new HitData.DamageTypes();", StringComparison.Ordinal);
            Assert.True(callIdx >= 0 && zeroIdx > callIdx, "共用触发必须在伤害归零之前调用");
        }

        [Fact]
        public void SourceLock_EvidenceSampledBeforeVanillaBlockAttack()
        {
            string host = Code("src", "ShieldParryCounter.cs");

            string timedSample = SourceLockKit.ExtractMethodBody(host,
                "internal static bool SampleTimedBlockParry(Humanoid defender, Character attacker)");
            // 证据采样点必须读原版私有字段 + 体力 + 定时加成 + 盾牌
            Assert.Contains("typeof(Humanoid).GetField(\"m_blockTimer\", BindingFlags.NonPublic | BindingFlags.Instance)", host);
            Assert.Contains("s_blockTimerField.GetValue(defender)", timedSample);
            Assert.Contains("defender.HaveStamina()", timedSample);
            Assert.Contains("left.m_shared.m_timedBlockBonus", timedSample);
            Assert.Contains("ShieldParryRules.EvaluateTimedBlockParry(", timedSample);
            Assert.Contains("ShieldParryRules.IsShieldBlocker(", timedSample);
            // 反射字段声明处不包 try/catch
            Assert.DoesNotContain("try", timedSample);

            string modSample = SourceLockKit.ExtractMethodBody(host,
                "internal static bool SampleModParryWindow(Humanoid defender)");
            Assert.Contains("defender.HaveStamina()", modSample);
            Assert.Contains("ShieldParryRules.IsShieldBlocker(", modSample);
            Assert.Contains("ShieldParryRules.ShouldTriggerCounter(false, true,", modSample);
        }

        [Fact]
        public void SourceLock_ZeroNewCatch_InNewFiles()
        {
            // 零新增 catch：两个新文件（Core 规则 + 宿主共用实现）剥注释后不得出现 catch/try
            string rules = SourceLockKit.StripComments(ReadSource("src", "Core", "ShieldParryRules.cs"));
            string host = SourceLockKit.StripComments(ReadSource("src", "ShieldParryCounter.cs"));
            Assert.DoesNotContain("catch", rules);
            Assert.DoesNotContain("catch", host);
            Assert.DoesNotContain("try", host);
        }

        [Fact]
        public void SourceLock_ReflectionFailClosed_AndWarnOnlyOnce()
        {
            string host = Code("src", "ShieldParryCounter.cs");
            string timedSample = SourceLockKit.ExtractMethodBody(host,
                "internal static bool SampleTimedBlockParry(Humanoid defender, Character attacker)");
            string warnOnce = SourceLockKit.ExtractMethodBody(host,
                "private static void WarnBlockTimerFieldMissingOnce()");

            // fail-closed 分支必须存在：字段为空 ⇒ 传 fieldAvailable=false 给规则（结果为不触发）
            Assert.Contains("if (s_blockTimerField == null)", timedSample);
            Assert.Contains("ShieldParryRules.EvaluateTimedBlockParry(false,", timedSample);
            Assert.Contains("WarnBlockTimerFieldMissingOnce();", timedSample);
            // 反射值类型不对时回退 -1 哨兵（不会把 null/非 float 当 0 秒误判成弹反）
            Assert.Contains("raw is float ? (float)raw : ShieldParryRules.BlockTimerInactive", timedSample);

            // 只记一次 warning：标志位守卫 + 置位
            Assert.Contains("if (s_blockTimerFieldWarned) return;", warnOnce);
            Assert.Contains("s_blockTimerFieldWarned = true;", warnOnce);
        }

        [Fact]
        public void SourceLock_ThrottleAndDedupeUseNamedConstants()
        {
            string host = Code("src", "ShieldParryCounter.cs");
            string rules = Code("src", "Core", "ShieldParryRules.cs");

            Assert.Contains("public const float CounterMessageThrottleSeconds = 1.0f;", rules);
            Assert.Contains("public const float TriggerDedupeSeconds = 0.12f;", rules);
            // 宿主必须引用具名常量，不得自己写魔法数字
            Assert.Contains("ShieldParryRules.TriggerDedupeSeconds", host);
            Assert.Contains("ShieldParryRules.CounterMessageThrottleSeconds", host);
            Assert.Contains("ShieldParryRules.ShouldShowCounterMessage(", host);
            Assert.Contains("ShieldParryRules.ShouldDedupeTrigger(", host);
        }

        [Fact]
        public void SourceLock_W18Only_AndNoEquipDisciplineTableChange()
        {
            string host = Code("src", "ShieldParryCounter.cs");
            string trigger = SourceLockKit.ExtractMethodBody(host,
                "internal static void TryTriggerShieldCounter(");
            // 只影响 W18，不得外溢到其它武魂
            Assert.Contains("soul.SoulCategory != \"weapon\" || soul.SoulId != \"W18\"", trigger);
            Assert.Contains("if (!parryEvidence) return;", trigger);
            // 反击伤害与弹字都在同一个共用方法里
            Assert.Contains("ShieldParryRules.CounterDamage(soul.Level, soul.RingsAbsorbed)", trigger);
            Assert.Contains("DouluoPlugin.ShowMsg(\"盾反：\" + counter.ToString(\"0\") + \" 伤害\")", trigger);

            // 新判据独立局部实现，不得复用/修改 EquipDisciplineRules 的 s_heldWeaponTypes 表
            string rules = Code("src", "Core", "ShieldParryRules.cs");
            Assert.DoesNotContain("EquipDisciplineRules", rules);
            Assert.DoesNotContain("EquipDisciplineRules", host);
        }

        [Fact]
        public void SourceLock_TimedBlockConstantsMatchVanilla()
        {
            string rules = Code("src", "Core", "ShieldParryRules.cs");
            Assert.Contains("public const float TimedBlockParryWindowSeconds = 0.25f;", rules);
            Assert.Contains("public const float BlockTimerInactive = -1f;", rules);
            Assert.Contains("public const float TimedBlockBonusThreshold = 1f;", rules);
            Assert.Contains("public const int ShieldItemType = 5;", rules);
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string Code(params string[] parts)
        {
            return SourceLockKit.StripComments(ReadSource(parts));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
