using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G8 自身增益常驻光环（伤害范围可视化波次 §5-G8）锁定测试。
    ///
    /// 分三层：
    /// ① 账本读助手（StatusLedger.CountActive / TryMaxExpiresAt）——先 Tick 自洽、零分配、空集返回 0/false、
    ///    excludePermanent 口径与自身增益定义一致；
    /// ② 纯核心规则（BuffHaloRules）——三闸 + cfg 真值表、alpha 曲线、半径常量与魂环带的**常驻影子**；
    /// ③ 源码锁——接线两处存在性（0.15s 拍 + 退世界）、真身期抑制存在性、生命周期负向锁（禁自建计时 /
    ///    禁 GetHudEntries 轮询 / 禁在施放入口挂 spawn / 禁清账本）、纯视觉负向锁（禁碰撞 / 禁 ZDO / 禁 RPC /
    ///    禁结算）、单例帽 1 与材质销毁纪律。源码锁统一先剔注释（仓库教训：注释里的同样字样会误命中）。
    /// 常驻影子口径：光环半径 vs 魂环常驻带最外圈（SoulRingOrbitTimeline 真源）——两者任一被改都会红，
    /// 逼改的人回来重新拍板「1.7m 是否还够」；这就是本文件的分歧断言，不是放水式 InRange。
    /// </summary>
    public sealed class BuffHaloTests
    {
        // ============================================================================================
        // ① 账本读助手
        // ============================================================================================

        [Fact]
        public void CountActive_CountsOnlyPrefixedActiveEntries()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 30f), now);
            // 同一魂技的第二条 buff（SourceKey 不同 = 独立条目）也必须各算一条：计数是「条目数」不是「技数」
            ledger.Apply(new StatusRequest { SourceKey = "skill:W01_A02:crit_chance_pct", Stat = StatusStat.CritChancePct, Value = 5f, Duration = 30f }, now);
            // 非 skill: 前缀（常驻被动 / 武魂形态）一律不算
            ledger.Apply(new StatusRequest { SourceKey = "passive:perm:armor", Stat = StatusStat.ArmorPct, Value = 5f, Duration = float.PositiveInfinity }, now);
            ledger.Apply(new StatusRequest { SourceKey = "form:weapon:armor", Stat = StatusStat.ArmorFlat, Value = 2f, Duration = 20f }, now);

            Assert.Equal(2, ledger.CountActive(BuffHaloRules.SelfBuffSourcePrefix, now));
            // 前缀子集统计（元素色解析用的就是这一路）：只数指定魂技
            Assert.Equal(2, ledger.CountActive("skill:W01_A02:", now));
            Assert.Equal(0, ledger.CountActive("skill:W09_X:", now));
        }

        [Fact]
        public void CountActive_ExcludePermanentToggleMatchesSelfBuffDefinition()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 30f), now);
            ledger.Apply(new StatusRequest { SourceKey = "skill:perm_buff:x", Stat = StatusStat.MoveSpeedPct, Value = 1f, Duration = float.PositiveInfinity }, now);

            // 缺省 true：永久条目不算「增益持续期」（自身增益定义 = skill: 且 !IsPermanent）
            Assert.Equal(1, ledger.CountActive("skill:", now));
            // 显式 false：永久条目也数进来（口径开关，不是两套实现）
            Assert.Equal(2, ledger.CountActive("skill:", now, excludePermanent: false));
        }

        [Fact]
        public void CountActive_TicksFirstSoExpiredEntriesNeverCount()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 5f), now);   // 105 到期

            Assert.Equal(1, ledger.CountActive("skill:", 104.9f));
            // 越过后直接查（**不手动 Tick**）：查询入口自洽，过期条目已被剔除
            Assert.Equal(0, ledger.CountActive("skill:", 105f));
            Assert.Equal(0, ledger.CountActive("skill:", 200f));
            // 账本本身也真的清了（视觉层不靠本地倒计时兜底）
            Assert.Equal(0f, ledger.GetStat(StatusStat.DamagePct, 200f));
        }

        [Fact]
        public void CountActive_EmptyLedgerOrEmptyPrefixIsZero()
        {
            var ledger = new StatusLedger();
            float now = 10f;
            Assert.Equal(0, ledger.CountActive("skill:", now));

            ledger.Apply(Buff("skill:W01_A02:damage_pct", 30f), now);
            // 空前缀/空串不用「匹配全部」那种危险语义
            Assert.Equal(0, ledger.CountActive("", now));
            Assert.Equal(0, ledger.CountActive(null, now));
            // 大小写敏感（与账本既有前缀查询口径逐位一致）
            Assert.Equal(0, ledger.CountActive("Skill:", now));
        }

        [Fact]
        public void CountActive_DoesNotAllocate()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 600f), now);
            ledger.Apply(new StatusRequest { SourceKey = "form:weapon:armor", Stat = StatusStat.ArmorFlat, Value = 2f, Duration = 600f }, now);

            // 预热（JIT + StartsWith 首次调用）
            for (int i = 0; i < 16; i++) ledger.CountActive("skill:", now);

            long before = GC.GetAllocatedBytesForCurrentThread();
            int total = 0;
            for (int i = 0; i < 200; i++) total += ledger.CountActive("skill:", now);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, delta);
            Assert.Equal(200, total);
        }

        [Fact]
        public void TryMaxExpiresAt_ReturnsLatestExpiryNotEarliest()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 5f), now);    // 105
            ledger.Apply(new StatusRequest { SourceKey = "skill:W05_A01:armor_pct", Stat = StatusStat.ArmorPct, Value = 5f, Duration = 30f }, now); // 130
            ledger.Apply(new StatusRequest { SourceKey = "skill:W05_A01:move_speed_pct", Stat = StatusStat.MoveSpeedPct, Value = 5f, Duration = 12f }, now); // 112

            float expiresAt;
            Assert.True(ledger.TryMaxExpiresAt(BuffHaloRules.SelfBuffSourcePrefix, now, out expiresAt));
            Assert.Equal(130f, expiresAt, 3);   // 引用计数语义 = **最晚**到期者决定熄灯（口径决策①）
        }

        [Fact]
        public void TryMaxExpiresAt_EmptySetReturnsFalseAndZero()
        {
            var ledger = new StatusLedger();
            float now = 10f;
            float expiresAt = -1f;
            Assert.False(ledger.TryMaxExpiresAt("skill:", now, out expiresAt));
            Assert.Equal(0f, expiresAt, 3);

            // 只有非 skill: 条目时同样 false（前缀不匹配，不是「账本空」）
            ledger.Apply(new StatusRequest { SourceKey = "passive:perm:armor", Stat = StatusStat.ArmorPct, Value = 5f, Duration = float.PositiveInfinity }, now);
            Assert.False(ledger.TryMaxExpiresAt("skill:", now, out expiresAt));
            Assert.Equal(0f, expiresAt, 3);
        }

        [Fact]
        public void TryMaxExpiresAt_SkipsPermanentByDefaultAndTicksFirst()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(new StatusRequest { SourceKey = "skill:perm_buff:x", Stat = StatusStat.MoveSpeedPct, Value = 1f, Duration = float.PositiveInfinity }, now);
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 10f), now);  // 110

            float expiresAt;
            // 永久条目被跳过：否则返回 +∞ 而计数却是 0（两把尺子各说一套）
            Assert.True(ledger.TryMaxExpiresAt("skill:", now, out expiresAt));
            Assert.Equal(110f, expiresAt, 3);

            // excludePermanent: false 才能看到 +∞
            Assert.True(ledger.TryMaxExpiresAt("skill:", now, out expiresAt, excludePermanent: false));
            Assert.True(float.IsPositiveInfinity(expiresAt));

            // 越过到期时刻直查：先 Tick 自洽 ⇒ 只剩永久条目（缺省口径下 false）
            Assert.False(ledger.TryMaxExpiresAt("skill:", 120f, out expiresAt));
            Assert.Equal(0f, expiresAt, 3);
        }

        [Fact]
        public void TryMaxExpiresAt_DoesNotAllocate()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 600f), now);
            ledger.Apply(new StatusRequest { SourceKey = "form:weapon:armor", Stat = StatusStat.ArmorFlat, Value = 2f, Duration = 600f }, now);

            float expiresAt = 0f;
            for (int i = 0; i < 16; i++) ledger.TryMaxExpiresAt("skill:", now, out expiresAt);

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool any = false;
            for (int i = 0; i < 200; i++) any = ledger.TryMaxExpiresAt("skill:", now, out expiresAt);
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, delta);
            Assert.True(any);
            Assert.Equal(700f, expiresAt, 3);
        }

        [Fact]
        public void LedgerHelpers_AreReadOnly()
        {
            var ledger = new StatusLedger();
            float now = 100f;
            ledger.Apply(Buff("skill:W01_A02:damage_pct", 30f), now);

            float expiresAt;
            ledger.TryMaxExpiresAt("skill:", now, out expiresAt);
            ledger.CountActive("skill:", now);

            // 读助手不得改叠加/刷时长/增减条目（「只读」是硬约束，改玩法风险全在这里）
            Assert.Equal(10f, ledger.GetStat(StatusStat.DamagePct, now), 3);
            Assert.True(ledger.TryMaxExpiresAt("skill:", now + 5f, out expiresAt));
            Assert.Equal(130f, expiresAt, 3);   // 没被「查询时顺手刷新」延长
            Assert.Equal(1, ledger.CountActive("skill:", now + 5f));
        }

        // ============================================================================================
        // ② 纯核心规则
        // ============================================================================================

        [Fact]
        public void Constants_PinHaloOutsideSoulRingBand()
        {
            // 影子（常驻对账口径）：魂环常驻带最外圈 = base + 8 × step，改动任一常量本测试立刻红，
            // 逼改的人回来核「光环 1.70m 是否仍在外圈之外」，而不是让光环某天悄悄叠进魂环带。
            float bandOuter = SoulRingOrbitTimeline.PersistentRadiusBaseMeters
                + 8f * SoulRingOrbitTimeline.PersistentRadiusStepMeters;
            Assert.Equal(1.25f, bandOuter, 3);
            Assert.Equal(1.70f, BuffHaloRules.HaloRadiusMeters, 3);
            // 期望至少 0.4m 净空（不是「刚好大一点点」那种放水式大于号）
            Assert.True(BuffHaloRules.HaloRadiusMeters - bandOuter >= 0.4f,
                "光环外径必须明显大于魂环常驻带最外圈（否则读成多出来一个环）：" + BuffHaloRules.HaloRadiusMeters);
            // 脚下细环：离地高度落在魂环常驻高度区间下沿附近，且必须 > 0（防 z-fight）
            Assert.InRange(BuffHaloRules.HaloHeightMeters, 0.02f, 0.20f);
            // 透明度曲线口径
            Assert.InRange(BuffHaloRules.MaxAlpha, 0.2f, 0.9f);
            Assert.InRange(BuffHaloRules.FadeInSec, 0.05f, 1.5f);
            Assert.InRange(BuffHaloRules.FadeOutSec, 0.05f, 1.5f);
            Assert.True(BuffHaloRules.AlphaEpsilon > 0f && BuffHaloRules.AlphaEpsilon < 0.05f);
            // 对账节拍口径（不是计时器）：与宿主 0.15s 块同源；淡入 2 拍、淡出 3 拍
            Assert.Equal(0.15f, BuffHaloRules.TickIntervalSeconds, 3);
            Assert.Equal(2f, BuffHaloRules.FadeInSec / BuffHaloRules.TickIntervalSeconds, 3);
            Assert.Equal(3f, BuffHaloRules.FadeOutSec / BuffHaloRules.TickIntervalSeconds, 3);
        }

        [Fact]
        public void CfgIdentity_IsChineseDefaultOff()
        {
            Assert.Equal("范围可视化", BuffHaloRules.CfgSection);
            Assert.Equal("自身增益光环显示", BuffHaloRules.CfgKeyShowHalo);
            // 出厂默认关（尘 2026-12-04 拍板「可以不要」，追加片 C 翻默认）：
            // 关掉 = 零视觉，不是零账本；打开只是多画一圈。
            Assert.False(BuffHaloRules.CfgDefaultShowHalo);
        }

        [Theory]
        [InlineData("skill:W01_A02:damage_pct", true)]
        [InlineData("skill:", true)]                       // 单纯前缀也按口径算真（与账本前缀查询一致）
        [InlineData("skill:degraded:ally_share:W01", true)]
        [InlineData("passive:perm:armor", false)]
        [InlineData("form:weapon:armor", false)]
        [InlineData("Skill:W01", false)]                   // 大小写敏感
        [InlineData("xskill:y", false)]                    // 前缀必须从头匹配
        [InlineData("skill", false)]                       // 少了冒号
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsSelfBuffKey_TruthTable(string sourceKey, bool expected)
        {
            Assert.Equal(expected, BuffHaloRules.IsSelfBuffKey(sourceKey));
        }

        [Theory]
        // count, isDead, trueBody, cfg → 期望
        [InlineData(1, false, false, true, true)]     // 唯一亮灯组合
        [InlineData(3, false, false, true, true)]     // 多条叠加仍是一圈（帽 1）
        [InlineData(0, false, false, true, false)]    // 闸① 计数归零
        [InlineData(-1, false, false, true, false)]   // 脏输入按灭处理
        [InlineData(1, true, false, true, false)]     // 闸② 死亡（账本死亡不清，只能在这拦）
        [InlineData(1, false, true, true, false)]     // 闸③ 真身期抑制（真身已有双层视觉）
        [InlineData(1, false, false, false, false)]   // cfg 关 = 零视觉
        [InlineData(1, true, true, true, false)]      // 双闸同时触发
        [InlineData(1, true, true, false, false)]     // 三闸 + cfg 全灭
        [InlineData(0, true, true, false, false)]
        [InlineData(0, true, false, false, false)]
        [InlineData(0, false, true, false, false)]
        public void ShouldShow_TruthTable(int activeCount, bool isDead, bool trueBodyActive, bool cfgEnabled, bool expected)
        {
            Assert.Equal(expected, BuffHaloRules.ShouldShow(activeCount, isDead, trueBodyActive, cfgEnabled));
        }

        [Theory]
        [InlineData(10f, 10f, 0f)]        // 刚生效：进场淡入从 0 起
        [InlineData(9.85f, 10f, 0.275f)]  // 进场中点：0.55 × (0.15/0.30)
        [InlineData(9.70f, 10f, 0.55f)]   // 进场结束：满亮
        [InlineData(5f, 10f, 0.55f)]      // 中段恒满
        [InlineData(0.45f, 10f, 0.55f)]   // 淡出起点
        [InlineData(0.225f, 10f, 0.275f)] // 淡出中点：0.55 × (0.225/0.45)
        [InlineData(0.01f, 10f, 0.01222f)]// 临近到期：几乎透明
        [InlineData(0f, 10f, 0f)]         // 到期
        [InlineData(-3f, 10f, 0f)]        // 越界
        [InlineData(5f, 0f, 0.55f)]       // 满长未知：不做进场淡入
        [InlineData(0.3f, 0.2f, 0.36667f)]// 增益本身短于淡入窗：直接满亮进场，仅剩退场衰减
        public void AlphaFor_Curve(float remaining, float duration, float expected)
        {
            Assert.Equal(expected, BuffHaloRules.AlphaFor(remaining, duration), 4);
        }

        [Fact]
        public void AlphaFor_NaNAndNonPositiveNeverLeak()
        {
            Assert.Equal(0f, BuffHaloRules.AlphaFor(float.NaN, 10f), 4);
            Assert.Equal(0f, BuffHaloRules.AlphaFor(5f, float.NaN), 4);
            Assert.Equal(0f, BuffHaloRules.AlphaFor(float.NegativeInfinity, 10f), 4);
            // 正无穷剩余（永久条目，理论上已被 excludePermanent 挡在门外）：钳到满亮而不是 NaN
            Assert.Equal(BuffHaloRules.MaxAlpha, BuffHaloRules.AlphaFor(float.PositiveInfinity, 10f), 4);
        }

        [Fact]
        public void Approach_MovesTowardTargetAndClamps()
        {
            // 一个 FadeInSec 走完满量程
            Assert.Equal(BuffHaloRules.MaxAlpha,
                BuffHaloRules.Approach(0f, BuffHaloRules.MaxAlpha, BuffHaloRules.FadeInSec, BuffHaloRules.FadeInSec), 4);
            // 半程
            Assert.Equal(BuffHaloRules.MaxAlpha * 0.5f,
                BuffHaloRules.Approach(0f, BuffHaloRules.MaxAlpha, BuffHaloRules.FadeInSec * 0.5f, BuffHaloRules.FadeInSec), 4);
            // 退场
            Assert.Equal(0f,
                BuffHaloRules.Approach(BuffHaloRules.MaxAlpha, 0f, BuffHaloRules.FadeOutSec, BuffHaloRules.FadeOutSec), 4);
            // 越过目标不越界（不出现过冲抖动）
            Assert.Equal(BuffHaloRules.MaxAlpha,
                BuffHaloRules.Approach(BuffHaloRules.MaxAlpha * 0.9f, BuffHaloRules.MaxAlpha, 10f, BuffHaloRules.FadeInSec), 4);
            // 目标越界钳到 MaxAlpha；负目标钳到 0
            Assert.Equal(BuffHaloRules.MaxAlpha, BuffHaloRules.Approach(0f, 99f, 10f, BuffHaloRules.FadeInSec), 4);
            Assert.Equal(0f, BuffHaloRules.Approach(0.1f, -5f, 10f, BuffHaloRules.FadeOutSec), 4);
            // 非法入参一律不把 NaN 传出去：current = NaN 按 0 处理后再按拍推进（不是直接归 0）
            Assert.Equal(BuffHaloRules.MaxAlpha * 0.5f,
                BuffHaloRules.Approach(float.NaN, BuffHaloRules.MaxAlpha, BuffHaloRules.FadeInSec * 0.5f, BuffHaloRules.FadeInSec), 4);
            Assert.False(float.IsNaN(BuffHaloRules.Approach(float.NaN, BuffHaloRules.MaxAlpha, 0.15f, BuffHaloRules.FadeInSec)));
            Assert.Equal(0f, BuffHaloRules.Approach(0f, float.NaN, 0.15f, BuffHaloRules.FadeInSec), 4);
            Assert.True(!float.IsNaN(BuffHaloRules.Approach(0.2f, BuffHaloRules.MaxAlpha, float.NaN, BuffHaloRules.FadeInSec)));
            // deltaTime = 0 原地不动（节拍未推进）
            Assert.Equal(0.2f, BuffHaloRules.Approach(0.2f, BuffHaloRules.MaxAlpha, 0f, BuffHaloRules.FadeInSec), 4);
            // fadeSeconds ≤ 0：直接取目标（不平滑）
            Assert.Equal(BuffHaloRules.MaxAlpha, BuffHaloRules.Approach(0f, BuffHaloRules.MaxAlpha, 0.15f, 0f), 4);
        }

        [Fact]
        public void MappingTable_HasBuffHaloEntryWithPlaceholderOldKey()
        {
            ConfigLocalizationMapping found = null;
            foreach (ConfigLocalizationMapping mapping in ConfigLocalizationRules.Mappings)
            {
                if (mapping.NewSection == BuffHaloRules.CfgSection && mapping.NewKey == BuffHaloRules.CfgKeyShowHalo) found = mapping;
            }
            Assert.NotNull(found);
            // 全新键没有真实旧键可搬：给一个从未用过的占位旧键，老 cfg 里必然查不到 → 不搬不动（照分档帽先例）
            Assert.Equal("RangeVfx", found.OldSection);
            Assert.Equal("BuffHaloShow", found.OldKey);
            Assert.Equal(ConfigKeyMigrateAction.None, ConfigLocalizationRules.Decide(false, false));
        }

        // ============================================================================================
        // ③ 源码锁（接线 / 生命周期负向 / 纯视觉负向）
        // ============================================================================================

        [Fact]
        public void SourceLock_LifecycleComesFromLedgerNotLocalTimer()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "BuffHaloRuntime.cs"));

            // 正向：唯一数据源 = 账本的两个读助手（缺一个就是断环：有计数没有到期时刻 ⇒ 曲线失效）
            Assert.Contains("soul.Ledger.CountActive(BuffHaloRules.SelfBuffSourcePrefix, now)", runtime);
            Assert.Contains("soul.Ledger.TryMaxExpiresAt(BuffHaloRules.SelfBuffSourcePrefix, now, out expiresAt)", runtime);
            // 负向：禁自建计时 / 独立 TTL（任何「记录起始时刻再减」的形态都算违约）
            Assert.DoesNotContain("Time.time -", runtime);
            Assert.DoesNotContain("DateTime", runtime);
            Assert.DoesNotContain("Stopwatch", runtime);
            Assert.DoesNotContain("_startTime", runtime);
            Assert.DoesNotContain("fireAt", runtime);
            // 负向：禁 GetHudEntries 轮询（那会每拍 new List 并绕开零分配口径）
            Assert.DoesNotContain("GetHudEntries", runtime);
            // 负向：对账只读——不得改账本（清条目/写条目/写 StatusRequest）
            Assert.DoesNotContain("Ledger.Clear", runtime);
            Assert.DoesNotContain("Ledger.Apply", runtime);
            Assert.DoesNotContain("RemoveBySource", runtime);
            Assert.DoesNotContain("StatusRequest", runtime);
            // 负向：禁在施放入口挂 spawn（本片是 reconciler，不挂 ExecuteApplyBuff）
            Assert.DoesNotContain("BuffHaloRuntime", ReadSource("src", "SkillPayloadExecutor.cs"));

            // 三闸真值表消费点存在（阈值/闸门逻辑本身在 Core，宿主只喂入参）
            Assert.Contains("BuffHaloRules.ShouldShow(count, player.IsDead(), trueBodyActive, cfgEnabled)", runtime);
            Assert.Contains("now < soul.TrueBodyUntil", runtime);   // 真身期抑制存在性
        }

        [Fact]
        public void SourceLock_RuntimeIsPureVisualOnly()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "BuffHaloRuntime.cs"));

            // 纯视觉：零碰撞、零 ZDO/ZNetView、零 RPC、零结算
            Assert.DoesNotContain("Collider", runtime);
            Assert.DoesNotContain("ZNetView", runtime);
            Assert.DoesNotContain("ZDO", runtime);
            Assert.DoesNotContain("RPC", runtime);
            Assert.DoesNotContain("Damage", runtime);
            Assert.DoesNotContain("Spirit", runtime);
            Assert.DoesNotContain("DouluoHud", runtime);
            // 不复用 DdNovaRing（一次性爆发环自带生命周期计时，与对账模型冲突）
            Assert.DoesNotContain("DdNovaRing", runtime);
            // 不碰 G2 文件面（SkillPrimitiveComponents / SoulSkillFx）
            Assert.DoesNotContain("SkillPrimitive", runtime);
            Assert.DoesNotContain("SoulSkillFx", runtime);
        }

        [Fact]
        public void SourceLock_SingleHaloObjectAndMaterialDiscipline()
        {
            string runtime = SourceLockKit.StripComments(ReadSource("src", "BuffHaloRuntime.cs"));

            // 帽 1：整个运行时只有一处 new GameObject（可见性只切 SetActive，不 Destroy/重建）
            int creates = CountOccurrences(runtime, "new GameObject(");
            Assert.Equal(1, creates);
            Assert.Contains("s_haloGo.SetActive(visible)", runtime);
            // cfg 关 = 零视觉（连网格都不建）：建单例必须发生在三闸/cfg 判定与 alpha 归一之后
            int gate = runtime.IndexOf("BuffHaloRules.ShouldShow(", StringComparison.Ordinal);
            int ensure = runtime.IndexOf("EnsureHalo();", StringComparison.Ordinal);
            Assert.True(gate > 0 && ensure > gate, "EnsureHalo 必须排在 ShouldShow 之后（否则 cfg 关也会建网格）");
            // 材质纪律：GetGlowMaterial 每次 new Material ⇒ 换色时销毁旧的，退世界销毁当前实例
            Assert.Contains("UnityEngine.Object.Destroy(old)", runtime);
            Assert.Contains("UnityEngine.Object.Destroy(s_haloMat)", runtime);
            // 位置跟随 + 半径/高度/alpha 全部取自 Core 常量（禁 Unity 层写字面量）
            Assert.Contains("t.position + Vector3.up * BuffHaloRules.HaloHeightMeters", runtime);
            Assert.Contains("float r = BuffHaloRules.HaloRadiusMeters;", runtime);
            Assert.Contains("c.a = s_alpha;", runtime);
            // 平滑推进量必须用对账节拍常量（Time.deltaTime 是上一帧帧时长，拿它推进会慢 ~9 倍）
            Assert.Contains("BuffHaloRules.Approach(s_alpha, target, BuffHaloRules.TickIntervalSeconds, fadeSec)", runtime);
            Assert.DoesNotContain("Time.deltaTime", runtime);
        }

        [Fact]
        public void SourceLock_TickAndExitResetAreWired()
        {
            string plugin = SourceLockKit.StripComments(ReadSource("src", "DouluoDalu.cs"));

            // 挂接点①：与 StatusRuntimeAdapter.Tick 同一 0.15s 块内（节拍同源）
            int tickBlock = plugin.IndexOf("if (hudTimer >= 0.15f", StringComparison.Ordinal);
            Assert.True(tickBlock > 0, "找不到 0.15s 节拍块");
            int statusTick = plugin.IndexOf("StatusRuntimeAdapter.Tick(player, soul);", StringComparison.Ordinal);
            int haloTick = plugin.IndexOf("BuffHaloRuntime.Tick(player, soul);", StringComparison.Ordinal);
            Assert.True(statusTick > tickBlock && haloTick > statusTick, "光环对账必须在 status tick 之后、同块内");
            Assert.True(SourceLockKit.IsInsideBracedBlock(plugin, tickBlock, haloTick),
                "BuffHaloRuntime.Tick 不在 0.15s 节拍块内（会被每帧调或根本不被调）");

            // 挂接点②：退世界清理串在 !inWorld 分支里、且在 Ledger.Clear 之后
            int notInWorld = plugin.IndexOf("if (!inWorld)", StringComparison.Ordinal);
            int ledgerClear = plugin.IndexOf("SoulState.Local.Ledger.Clear();", StringComparison.Ordinal);
            int haloReset = plugin.IndexOf("BuffHaloRuntime.ResetOnExitWorld();", StringComparison.Ordinal);
            Assert.True(notInWorld > 0 && ledgerClear > notInWorld && haloReset > ledgerClear,
                "退世界清理必须长在 !inWorld 分支、且排在 Ledger.Clear 之后");
            Assert.True(SourceLockKit.IsInsideBracedBlock(plugin, notInWorld, haloReset),
                "BuffHaloRuntime.ResetOnExitWorld 不在 !inWorld 分支内");

            // cfg 键：宿主绑定用字面量节名/键名（映射表两把源码锁只认字面量），默认值取 Core 单源
            Assert.Contains("CfgBuffHalo = BindLocal(\"" + BuffHaloRules.CfgSection + "\", \"" + BuffHaloRules.CfgKeyShowHalo + "\", BuffHaloRules.CfgDefaultShowHalo,", plugin);
        }

        // ---------- 辅助 ----------

        private static StatusRequest Buff(string key, float duration)
        {
            return new StatusRequest
            {
                SourceKey = key,
                Stat = StatusStat.DamagePct,
                Value = 10f,
                Duration = duration
            };
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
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
    }
}
