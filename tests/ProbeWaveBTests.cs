using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 探针波 B（剩余缺口收口波）测试：六组探针/字段 + 两项技术债的**行为锁 + 源码锁**。
    ///
    /// 分工（对应简报 §四.2「派生值一律下沉 Core」与「存在性锁 != 行为锁」）：
    ///   · 行为锁：Core 可离线驱动的部分 —— <see cref="ProbeFormatRules"/> 的引导扣魂速率换算 /
    ///     赋能文本 / 到期剩余 / 容器格子文本、<see cref="SkillControlDrRuntime"/> 账本只读快照、
    ///     <see cref="HudViewModel"/> 槽位冷却文本。全部断**具体值 + 非默认值分歧**（波 A MAJ-1 教训）。
    ///   · 源码锁：宿主装配（ConsoleCommands 的探针与字段扩展、SkillProjectiles/DdEnemyTaunt/
    ///     SkillPrimitiveComponents/DdFieldRuntime 的只读出口）。Unity 侧无法在 xUnit 里构造。
    ///
    /// 测试局限（如实登记）：探针在真实客户端里的取值由后续 W4 补验轮兑底；本波验证 = 编译 + xUnit + 源码锁。
    /// </summary>
    // 测试隔离：<see cref="SkillControlDrRuntime"/> 是跨类共享静态账本，本类读它 ⇒ 并入统一串行域
    // StaticRuntimeState（说明见 SkillControlDrTests.cs 同名注释），避免与既有账本测试并行互踩。
    [Collection("StaticRuntimeState")]
    public sealed class ProbeWaveBTests : IDisposable
    {
        public void Dispose()
        {
            SkillControlDrRuntime.Clear();
        }

        // ============================================================================================
        // 一、dd_channelstate 扩字段：引导扣魂速率换算（W2b#1 drain 曲线）
        // ============================================================================================

        [Theory]
        [InlineData(15f, 1.0f, 0.5f, 30f)]     // 未配曲线（倍数恰 1.0）= 生产基准 15/剑，每 0.5s 一把
        [InlineData(15f, 1.5f, 0.5f, 45f)]     // 曲线 0.5 斜率 1 秒后：1.5 倍
        [InlineData(15f, 2.0f, 0.5f, 60f)]     // 同一基线的第 2 个采样点（分歧例：值必须随倍数线性变化）
        [InlineData(5f, 1.0f, 0.5f, 10f)]      // 基准钳下限 5（Mathf.Max(5, Spirit) 的真实下界）
        [InlineData(20f, 1.0f, 1.0f, 20f)]     // 间隔换成 1.0s（非默认间隔分歧例）
        public void ChannelDrainPerSecond_DividesByTickInterval_AndTracksCurveMultiplier(
            float baseCost, float mul, float interval, float expected)
        {
            Assert.Equal(expected, ProbeFormatRules.ChannelDrainPerSecond(baseCost, mul, interval), 3);
        }

        [Fact]
        public void ChannelDrainPerSecond_SlopeIsLinearInMultiplier()
        {
            // 「每秒扣魂随引导变多」= 对倍数线性（0.5 斜率曲线的可值锁形态）
            float m1 = ProbeFormatRules.ChannelDrainPerSecond(15f, 1.0f, 0.5f);
            float m2 = ProbeFormatRules.ChannelDrainPerSecond(15f, 1.5f, 0.5f);
            float m3 = ProbeFormatRules.ChannelDrainPerSecond(15f, 2.0f, 0.5f);
            Assert.Equal(30f, m1, 3);
            Assert.Equal(m1 + 15f, m2, 3);
            Assert.Equal(m1 + 30f, m3, 3);
        }

        [Theory]
        [InlineData(15f, 1f, 0f)]              // 间隔 0 ⇒ 0（不除零、不打 Inf）
        [InlineData(15f, 1f, -0.5f)]           // 间隔负 ⇒ 0
        [InlineData(float.NaN, 1f, 0.5f)]      // 基准脏 ⇒ 0
        [InlineData(15f, float.NaN, 0.5f)]     // 倍数脏 ⇒ 0
        [InlineData(float.PositiveInfinity, 1f, 0.5f)]  // 基准 Inf ⇒ 0
        [InlineData(15f, 1f, float.PositiveInfinity)]   // 间隔 Inf ⇒ 0
        public void ChannelDrainPerSecond_DegenerateInputsCollapseToZero(float baseCost, float mul, float interval)
        {
            Assert.Equal(0f, ProbeFormatRules.ChannelDrainPerSecond(baseCost, mul, interval));
        }

        [Fact]
        public void ChannelDrainPerSecText_IsTwoDecimalsOrExplicitZero()
        {
            Assert.Equal("30.00", ProbeFormatRules.ChannelDrainPerSecText(15f, 1f, 0.5f));
            Assert.Equal("45.00", ProbeFormatRules.ChannelDrainPerSecText(15f, 1.5f, 0.5f));
            // 无引导（三量全 0）⇒ 显式 "0.00"（判据要能读「恰好零」，不是 none）
            Assert.Equal("0.00", ProbeFormatRules.ChannelDrainPerSecText(0f, 0f, 0f));
        }

        [Theory]
        [InlineData(15f, 15f, 1.00f)]   // 未配曲线：实扣 = 基准 ⇒ 倍数恰 1.0
        [InlineData(22.5f, 15f, 1.50f)] // 曲线 0.5 斜率 1 秒后：实扣 22.5 ⇒ 1.5 倍
        [InlineData(45f, 15f, 3.00f)]   // 非默认分歧例：实扣 3 倍 ⇒ 3.00（防「倍数恒 1」硬编码）
        [InlineData(0f, 15f, 0.00f)]    // 尚未刷过剑（实扣 0）⇒ 0.00（不假装曲线已生效）
        [InlineData(10f, 0f, 0.00f)]    // 基准 0（无 resolvedSkill）⇒ 0.00（不除零）
        [InlineData(float.NaN, 15f, 0.00f)]
        public void DrainMultiplierFromLastTick_DividesByProductionBase(float lastTickCost, float baseCost, float expected)
        {
            Assert.Equal(expected, ProbeFormatRules.DrainMultiplierFromLastTick(lastTickCost, baseCost), 3);
        }

        [Fact]
        public void SourceLock_ChannelStateProbe_KeepsOldFieldsVerbatim_AndAppendsDrain()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdChannelState(Terminal.ConsoleEventArgs args)");
            // 旧四字段逐字保留（runbook v2.1 已引用旧字段）
            Assert.Contains("\"dd: channel charging=\"", body);
            Assert.Contains("\" slot=\"", body);
            Assert.Contains("\" rooting=\"", body);
            Assert.Contains("\" blockedInput=\"", body);
            Assert.Contains("\" blockedMoveDir=\"", body);
            // 新字段只追加
            Assert.Contains("ChannelDrainProbeText()", body);

            string helper = ExtractMethodBody(console, "private static string ChannelDrainProbeText()");
            Assert.Contains("\" drainPerSec=\"", helper);
            Assert.Contains("\" drainMul=\"", helper);
            Assert.Contains("\" drainBase=\"", helper);
            Assert.Contains("\" spentTotal=\"", helper);
            Assert.Contains("\" tickInterval=\"", helper);
            // 取值来自运行时段（禁从定义重算）
            Assert.Contains("SkillProjectiles.TryGetActiveChannel(out channel)", helper);
            Assert.Contains("channel.TryGetDrainProbe(out baseCost, out mul, out interval)", helper);
            Assert.Contains("channel.SpentSpirit", helper);
            // 换算与格式化单源在 Core（禁探针自拼除法）
            Assert.Contains("ProbeFormatRules.ChannelDrainPerSecText(baseCost, mul, interval)", helper);
            Assert.DoesNotContain("/ interval", helper);
            Assert.DoesNotContain("* mul", helper);
        }

        [Fact]
        public void SourceLock_ChannelDrain_ExposesRuntimeStateAndSingleTickInterval()
        {
            string projectiles = StripComments(ReadSource("src", "SkillProjectiles.cs"));
            // 也只读出口：累计实扣 + 曲线快照（基类虚方法 / 子类覆盖）
            Assert.Contains("public float SpentSpirit { get { return spentSpirit; } }", projectiles);
            Assert.Contains("public virtual bool TryGetDrainProbe(out float baseCost, out float curveMultiplier, out float tickInterval)", projectiles);
            Assert.Contains("public override bool TryGetDrainProbe(out float baseCost, out float curveMultiplier, out float tickInterval)", projectiles);
            Assert.Contains("public static bool TryGetActiveChannel(out DdChannelBase channel)", projectiles);
            // 刷剑间隔单源：Update 调用 ResolveTickInterval()，表达式只存在一份
            Assert.Equal(1, CountOf(projectiles, "private float ResolveTickInterval()"));
            Assert.Contains("float interval = ResolveTickInterval();", projectiles);
            Assert.Equal(1, CountOf(projectiles, "_v2Ctx.Plan.Delivery.TickInterval > 0f"));
            // 只读回显不许新增曲线求值点（既有接线锁：本文件 Evaluate 恰 1 处）：读「最近一拍实扣」而非复算
            Assert.Equal(1, CountOf(projectiles, "SkillChannelCurveRules.Evaluate("));
            Assert.Contains("curveMultiplier = ProbeFormatRules.DrainMultiplierFromLastTick(_probeLastTickCost, baseCost);", projectiles);
            Assert.Contains("_probeLastTickCost = drainCost;", projectiles);
        }

        // ============================================================================================
        // 二、dd_controldr（新增）+ dd_dummyhp 追加 stunLeft=：控制递减账本（W2b#2）
        // ============================================================================================

        [Fact]
        public void ControlDrLedgerCollect_IsReadOnlyAndOrdered_AndSeesRecordedCounts()
        {
            var buffer = new System.Collections.Generic.List<SkillControlDrRuntime.Entry>();
            Assert.Equal(0, SkillControlDrRuntime.Collect(buffer));       // 空表 ⇒ 0（探针写 targets=0）
            Assert.Empty(buffer);

            var keyB = new SkillControlDrRuntime.Key(2L, 20u, 200, SkillDebuffKind.Stun, "S07_B");
            var keyA = new SkillControlDrRuntime.Key(1L, 10u, 100, SkillDebuffKind.Stun, "S07_A");
            Assert.False(SkillControlDrRuntime.Record(keyB, 2, 100f));
            Assert.False(SkillControlDrRuntime.Record(keyA, 3, 200f));

            Assert.Equal(2, SkillControlDrRuntime.Collect(buffer));
            // 排序：技能 id 序数升序（S07_A < S07_B）——与字典遍历顺序无关，端内多次输出可逐字比对
            Assert.Equal("s07_a", buffer[0].Key.Skill);   // 账本键归一到小写（Key.NormalizeSkill 单源）
            Assert.Equal(3, buffer[0].Count);
            Assert.Equal(200f, buffer[0].LastAt);
            Assert.Equal("s07_b", buffer[1].Key.Skill);
            Assert.Equal(2, buffer[1].Count);

            // 只读：快照不清理、不改计数（账本条目数仍是 2），连读两次结果一致
            Assert.Equal(2, SkillControlDrRuntime.Count);
            Assert.Equal(2, SkillControlDrRuntime.Collect(buffer));
            Assert.Equal("s07_a", buffer[0].Key.Skill);   // 账本键归一到小写（Key.NormalizeSkill 单源）

            // null 缓冲不抛（脏调用保守返回 0）
            Assert.Equal(0, SkillControlDrRuntime.Collect(null));
        }

        [Fact]
        public void ControlDrNextHit_IsSingleSourcedFromRules_ForFullFullHalfThenImmune()
        {
            // 探针 target 行的 nextFactor/nextImmune = Apply(1, cfg, 已记下 count, 0) 的返回值：
            // 阶梯（2026-12-07 改造）：ratio=0.5 / immune_at=4 ⇒ 已记 0 次→1.00（第 1 次）、1 次→1.00（第 2 次，全额档）、
            // 2 次→0.50（第 3 次 = 免疫前一次，半额档）、3 次→**免疫**
            var cfg = new SkillControlDrConfig(true, 0.5f, 0f, 4);
            Assert.Equal(1.00f, SkillControlDrRules.Apply(1f, cfg, 0, 0f).Factor, 3);   // n=1
            Assert.Equal(1.00f, SkillControlDrRules.Apply(1f, cfg, 1, 0f).Factor, 3);   // n=2 ⇒ 仍全额（乘性时代这里是 0.5）
            Assert.Equal(0.50f, SkillControlDrRules.Apply(1f, cfg, 2, 0f).Factor, 3);   // n=3 ⇒ 半额档 1−ratio
            SkillControlDrDecision immune = SkillControlDrRules.Apply(1f, cfg, 3, 0f);  // n=4 ⇒ 免疫
            Assert.True(immune.Immune, "count=3 的下一次是第 4 次 ⇒ immune_at=4 必须判免疫");
            Assert.Equal(0f, immune.Duration);
            Assert.Equal(0f, immune.Factor);

            // 非默认分歧例：ratio=0.2 / 永不免疫 ⇒ 半额平台 0.80（n=2、n=3 都是 0.80）
            // （若把保留写成 ratio 本身，这里会变成 0.20 ⇒ 必红；若乘性回流，n=3 会变成 0.64 ⇒ 必红）
            var cfg2 = new SkillControlDrConfig(true, 0.2f, 0f, 0);
            Assert.Equal(0.80f, SkillControlDrRules.Apply(1f, cfg2, 1, 0f).Factor, 3);
            Assert.Equal(0.80f, SkillControlDrRules.Apply(1f, cfg2, 2, 0f).Factor, 3);
        }

        [Fact]
        public void SourceLock_ControlDrProbe_ReadsLedgerAndCallsRulesSingleSource()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdControlDr(Terminal.ConsoleEventArgs args)");
            Assert.Contains("SkillControlDrRuntime.Collect(s_controlDrProbeScratch)", body);   // 运行时账本单源
            Assert.Contains("\"dd: controldr targets=\"", body);                            // 空态显式 targets=0
            Assert.Contains("\"dd: controldr target kind=\"", body);
            Assert.Contains("\" count=\"", body);
            Assert.Contains("\" ratio=\"", body);
            Assert.Contains("\" window=\"", body);
            Assert.Contains("\" nextFactor=\"", body);
            Assert.Contains("\" immuneAt=\"", body);
            Assert.Contains("\" nextImmune=\"", body);
            Assert.Contains("SkillControlDrRules.ConfigOf(def.ControlDr)", body);              // 配置搬运用单源
            Assert.Contains("SkillControlDrRules.Apply(1f, cfg, entry.Count, now - entry.LastAt)", body);   // 下一次裁决用单源 + 真实 elapsed（微补 M-1）
            Assert.Contains("nextFactor = next.Factor;", body);
            Assert.Contains("ProbeFormatRules.TwoDecimals(nextFactor)", body);
            // 微补轮 2（Spec R-M1）：nextImmune 的**接线两段**必须逐字钉死 ——
            // 此前只有 `" nextImmune="` 前缀的存在性锁，把规则层裁决换成常量（nextImmune = false）
            // 仍 63/63 全绿存活 ⇒ W2b#2「第 immune_at 次免控」的核心判据字段可被硬编码而不红。
            Assert.Contains("nextImmune = next.Immune;", body);
            Assert.Contains("\" nextImmune=\" + (nextImmune ? \"1\" : \"0\")", body);
            // 探针禁自写递减数学
            Assert.DoesNotContain("Math.Pow", body);

            // 注册档位 = 只读（禁写盘/不改玩法）
            Assert.Contains("RegisterReadOnly(\"dd_controldr\"", console);
        }

        [Fact]
        public void SourceLock_DummyHpProbe_KeepsOldFields_AndAppendsStunLeft()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdDummyHp(Terminal.ConsoleEventArgs args)");
            Assert.Contains("\"dd: dummy hp=\"", body);
            Assert.Contains("\" dead=\"", body);
            Assert.Contains("\" atkSlow=\"", body);
            Assert.Contains("\" animSpeed=\"", body);
            Assert.Contains("\" stunned=\"", body);
            Assert.Contains("\" stunLeft=\"", body);
            Assert.Contains("DdEnemyStun.RemainingSeconds(s_testDummy)", body);

            // 剩余眩晕秒的读数只读、时钟与 IsStunned 同源（不给 DdEnemyStun 加任何写路径）
            string stun = StripComments(ReadSource("src", "DdEnemyTaunt.cs"));
            Assert.Contains("public static float RemainingSeconds(Character target)", stun);
            string remaining = ExtractMethodBody(stun, "public static float RemainingSeconds(Character target)");
            Assert.Contains("entry._expireAtNet - SoulRing.NetNow()", remaining);
            Assert.DoesNotContain("_expireAtNet =", remaining);      // 探针口径禁写回
            Assert.DoesNotContain("Apply(", remaining);
        }

        // ============================================================================================
        // 三、dd_skills 每槽追加 empower=<剩余>/<上限>（W2b#5）
        // ============================================================================================

        [Theory]
        [InlineData(true, true, 3, 4, "3/4")]            // 武装且受次数约束：剩余/上限
        [InlineData(true, true, 0, 4, "0/4")]            // 用完归零（命中扣到 0 的可值锁形态）
        [InlineData(true, true, 0, 2, "0/2")]            // 非默认上限分歧例：同一 rem=0，上限不同 ⇒ 文本必须不同
        [InlineData(true, false, -1, 0, "armed/inf")]    // 纯时间窗（不限次数）
        [InlineData(false, true, -1, 4, "unarmed/4")]    // 已配置但当前没有活跃窗口
        [InlineData(false, false, -1, 0, "unarmed/inf")] // 已配置、纯时间窗、未武装
        public void EmpowerText_CoversArmedUnarmedAndUnlimited(bool armed, bool countLimited, int remaining, int windowCount, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.EmpowerText(armed, countLimited, remaining, windowCount));
        }

        [Fact]
        public void EmpowerText_ClampsDirtyCountsInsteadOfPrintingGarbage()
        {
            Assert.Equal("0/4", ProbeFormatRules.EmpowerText(true, true, -7, 4));   // 脏剩余 ⇒ 0
            Assert.Equal("unarmed/0", ProbeFormatRules.EmpowerText(false, true, -1, -3)); // 脏上限 ⇒ 0
        }

        [Fact]
        public void SourceLock_SkillsProbe_KeepsOldFields_AndAppendsEmpowerFromRuntimeLedger()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdSkills(Terminal.ConsoleEventArgs args)");
            // 旧行逐字保留（runbook v2.1 的 W2b 判据引用旧字段）
            Assert.Contains("\"dd: \" + tag + \" \" + r.DisplayName + \" [\"", body);
            Assert.Contains("\" CD\" + r.Cd.ToString(\"0\") + \" 魂力\"", body);
            Assert.Contains("cdTxt", body);
            // 只追加 empower
            Assert.Contains("EmpowerProbeText(p.GetInstanceID(), r, Time.time)", body);

            string helper = ExtractMethodBody(console, "private static string EmpowerProbeText(int ownerId, ResolvedSkill resolved, float now)");
            Assert.Contains("SkillDefinitionLookup.Find(resolved.SkillId)", helper);   // 上限取定义库当前配置（S4：含内置）
            Assert.Contains("SkillEmpowerRules.Resolve(def != null ? def.Empower : null)", helper);
            Assert.Contains("SkillEmpowerRuntime.TryPeek(ownerId, resolved.SkillId, now, out state)", helper); // 剩余取运行时账本
            Assert.Contains("ProbeFormatRules.EmpowerText(armed, countLimited, remaining, spec.WindowCount)", helper);
            Assert.Contains("return \" empower=none\";", helper);                      // 未配置显式 none
            Assert.DoesNotContain("ToString(\"0", helper);                              // 禁探针自拼格式化
        }

        // ============================================================================================
        // 四、dd_fields（新增）：活跃域/投射物 + whileChanneling 存续（W2b#7）
        // ============================================================================================

        [Theory]
        [InlineData(100f, 90f, "10.00")]    // 正常剩余
        [InlineData(100f, 100f, "0.00")]    // 恰到期
        [InlineData(100f, 130f, "0.00")]    // 已过期 ⇒ 钳 0（不打负数）
        [InlineData(0f, 10f, "none")]       // 无到期 ⇒ 显式 none
        [InlineData(-5f, 0f, "none")]       // 负到期时刻 ⇒ none
        [InlineData(float.NaN, 0f, "none")] // 脏值 ⇒ none（不打印 NaN）
        [InlineData(float.PositiveInfinity, 0f, "none")]
        public void ExpireIn_ClampsOrMarksNone(float expireAt, float now, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.ExpireIn(expireAt, now));
        }

        [Fact]
        public void NoneIfEmpty_MarksExplicitNone()
        {
            Assert.Equal("none", ProbeFormatRules.NoneIfEmpty(null));
            Assert.Equal("none", ProbeFormatRules.NoneIfEmpty(""));
            Assert.Equal("S07_A05", ProbeFormatRules.NoneIfEmpty("S07_A05"));
        }

        [Fact]
        public void SourceLock_FieldsProbe_ListsZonesAndProjectilesReadOnly()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdFields(Terminal.ConsoleEventArgs args)");
            Assert.Contains("UnityEngine.Object.FindObjectsByType<DdPersistentZone>(FindObjectsSortMode.None)", body);
            Assert.Contains("UnityEngine.Object.FindObjectsByType<DdPrimitiveProjectile>(FindObjectsSortMode.None)", body);
            // 空态显式：fields=0 zones=0 projectiles=0
            Assert.Contains("\"dd: fields fields=\"", body);
            Assert.Contains("\" zones=\"", body);
            Assert.Contains("\" projectiles=\"", body);
            // 每条五要素（值侧逐字锁：映射必须调 Core token，禁回落到宿主三元 —— 微补 M-3）
            Assert.Contains("\"dd: fields entry kind=\"", body);
            // R3a2：` tag=` 一列随领域标签（field_tag）机制一起删除
            Assert.DoesNotContain("\" tag=\"", body);
            Assert.Contains("\" owner=\"", body);
            Assert.Contains("\" lifetime=\"", body);
            Assert.Contains("\" whileChanneling=\"", body);
            Assert.Contains("\" expireIn=\"", body);
            Assert.Contains("\" owner=\" + ProbeFormatRules.OwnerToken(z.ProbeOwnedByLocalPlayer)", body);
            Assert.Contains("\" owner=\" + ProbeFormatRules.OwnerToken(pr.ProbeOwnedByLocalPlayer)", body);
            Assert.Contains("\" lifetime=\" + ProbeFormatRules.ZoneLifetimeToken(z.ProbeChannelBound)", body);
            Assert.Contains("\" whileChanneling=\" + ProbeFormatRules.BoolToken(z.ProbeChannelBound)", body);
            // 区域跟随恢复批（zone-follow §5.2）：dd_fields 行尾追加只读 follow= 列（不破既有前缀锁）
            Assert.Contains("\" follow=\" + ProbeFormatRules.BoolToken(z.ProbeFollowCaster)", body);
            Assert.Contains("\" whileChanneling=\" + ProbeFormatRules.BoolToken(pr.ProbeChannelBound)", body);
            // 微补轮 2（Spec R-m1）：域 kind= 的 trap/zone 三元目前是唯一未下沉 Core 的字段映射，
            // 用逐字锁兜住（恒 "zone" 变异曾 63/63 存活）。
            Assert.Contains("(z.ProbeIsTrap ? \"trap\" : \"zone\")", body);
            // 宿主里不许再出现这些字段的裸三元（恒 0/翻转类变异即在此被拦下）
            Assert.DoesNotContain("? \"1\" : \"0\"", body);
            Assert.DoesNotContain("? \"self\" : \"other\"", body);
            Assert.DoesNotContain("? \"whileChanneling\" : \"duration\"", body);
            // 换算/格式化单源在 Core
            Assert.Contains("ProbeFormatRules.ExpireIn(", body);
            Assert.Contains("s_fieldsProbeLines.Sort(StringComparer.Ordinal)", body);   // 输出顺序确定
            // 只读探针：不许构造/销毁实体
            Assert.DoesNotContain("Destroy(", body);
            Assert.DoesNotContain("Instantiate", body);
            Assert.DoesNotContain("AddComponent", body);
            Assert.Contains("RegisterReadOnly(\"dd_fields\"", console);
        }

        [Fact]
        public void SourceLock_EntityProbeProps_AreReadOnlySnapshots()
        {
            string comps = StripComments(ReadSource("src", "SkillPrimitiveComponents.cs"));
            // 弹道：绑定位 / 声明形态 / 到期时刻 / 归属 / 技能 id
            Assert.Contains("public bool ProbeChannelBound { get { return _whileChanneling; } }", comps);
            Assert.Contains("public string ProbeLifetimeMode { get { return _probeLifetimeMode; } }", comps);
            Assert.Contains("public float ProbeExpireAt { get { return _expireAt; } }", comps);
            // 退役批 R3a：数值 lifetime 路径已删 ⇒ 声明形态只剩 whileChanneling / default 两态
            Assert.Contains("_probeLifetimeMode = e.WhileChanneling ? \"whileChanneling\" : \"default\";", comps);
            // R3a2：`field_tag` / `field_finisher` 机制已删 ⇒ 领域的标签快照（ProbeTag/_probeTag）
            // 与领域登记表一起消失；探针只剩陷阱/存续/归属几项只读出口。
            Assert.DoesNotContain("ProbeTag", comps);
            Assert.Contains("public bool ProbeIsTrap { get { return _triggerOnEnter; } }", comps);
            // owner 归属判据 = 施法者身份（不是玩家坐标/距离）
            Assert.Contains("_ctx.Caster == Player.m_localPlayer", comps);
            // 声明 whileChanneling 但生成时无引导的回落态：绑定快照串是 `&& SkillProjectiles.IsCharging`（逐字保留）
            Assert.Contains("_whileChanneling = e.WhileChanneling && SkillProjectiles.IsCharging;", comps);
        }

        // ============================================================================================
        // 五、dd_box [dist]（新增）：容器逐格 name/customData/icon（B6）
        // ============================================================================================

        [Fact]
        public void CustomDataText_IsKeySortedAndEmptyWhenAbsent()
        {
            Assert.Equal("", ProbeFormatRules.CustomDataText(null));
            Assert.Equal("", ProbeFormatRules.CustomDataText(new System.Collections.Generic.Dictionary<string, string>()));
            var data = new System.Collections.Generic.Dictionary<string, string>();
            data["dd_bone_year"] = "15000";
            data["dd_bone"] = "legR";
            // 键序数序（dd_bone < dd_bone_year），与插入/遍历顺序无关 ⇒ 端内可逐字比对
            Assert.Equal("dd_bone=legR dd_bone_year=15000", ProbeFormatRules.CustomDataText(data));
            // 非默认分歧例：值不同 ⇒ 文本必须不同（防「只判键存在」的假锁）
            data["dd_bone"] = "head";
            Assert.Equal("dd_bone=head dd_bone_year=15000", ProbeFormatRules.CustomDataText(data));
        }

        [Fact]
        public void SourceLock_BoxProbe_IsReadOnlyAndSharesIconCsvWithInv()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdBox(Terminal.ConsoleEventArgs args)");
            Assert.Contains("UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None)", body);
            Assert.Contains("dd: box: none within ", body);                 // 无容器显式空心态
            Assert.Contains("ProbeFormatRules.TwoDecimals(dist)", body);
            Assert.Contains("\"dd: box=\"", body);
            Assert.Contains("\" dist=\"", body);
            Assert.Contains("\"dd: box slot=\"", body);
            Assert.Contains("\" name=\"", body);
            Assert.Contains("\" icon=\"", body);
            // 图标口径与 dd_inv 同源（实例级 m_shared.m_icons → ProbeFormatRules.IconCsv）
            Assert.Contains("var icons = it.m_shared.m_icons;", body);
            Assert.Contains("ProbeFormatRules.IconCsv(iconNames)", body);
            // customData 走 Core（键排序后再打印）
            Assert.Contains("ProbeFormatRules.CustomDataText(it.m_customData)", body);
            // 只读：不开容器/不取出/不改写
            Assert.DoesNotContain("Destroy(", body);
            Assert.DoesNotContain("Instantiate", body);
            Assert.DoesNotContain("AddItem(", body);
            Assert.DoesNotContain("RemoveItem", body);
            Assert.DoesNotContain("Interact(", body);
            // 默认距离与 dd_items 同范式（8m），排序确定（近→远）
            Assert.Contains("float dist = 8f;", body);
            Assert.Contains("s_boxProbeScratch.Sort((a, b) => a.Key.CompareTo(b.Key));", body);
            Assert.Contains("RegisterReadOnly(\"dd_box\"", console);
        }

        // ============================================================================================
        // 六、dd_hud 追加槽位渲染文本快照（§七#7 HUD 一位小数）
        // ============================================================================================

        private static HudSkillSlotInput HudInput(float remainingCd, float baseCd = 10f, float cdrPct = 0f)
        {
            return new HudSkillSlotInput
            {
                Slot = 1,
                KeyLabel = "Q",
                SkillName = "剑气斩",
                Type = "active",
                IsLocked = false,
                IsCharging = false,
                CurrentSpirit = 100f,
                SpiritCost = 10f,
                RemainingCd = remainingCd,
                BaseCd = baseCd,
                CdrPct = cdrPct
            };
        }

        [Theory]
        [InlineData(0.84f, "0.8")]   // <1s 一位小数（0.84 → "0.8"，不是 "0.84"）
        [InlineData(0.94f, "0.9")]   // 非默认分歧例：进位后仍一位小数（若写成 0.84 直出，这里必红）
        [InlineData(3.4f, "3")]      // >=1s 取整
        [InlineData(1.0f, "1")]
        public void HudSlotCooldownText_IsSingleDecimalFormatFromSingleSource(float remaining, string expected)
        {
            var view = HudViewModel.ComputeSlot(HudInput(remaining));
            Assert.Equal(HudSlotState.Cooling, view.State);
            // 探针打印的 cdText 就是这里的 CooldownText（禁在探针里再格式化一遍）
            Assert.Equal(expected, view.CooldownText);
        }

        [Fact]
        public void HudSlotCooldownText_NoCooldownIsEmpty_AndCdrShrinksDenominator()
        {
            var ready = HudViewModel.ComputeSlot(HudInput(0f));
            Assert.Equal(HudSlotState.Ready, ready.State);
            Assert.Equal("", ready.CooldownText);          // 探针侧 NoneIfEmpty ⇒ "none"

            var noCdr = HudViewModel.ComputeSlot(HudInput(5f, 10f, 0f));
            var withCdr = HudViewModel.ComputeSlot(HudInput(5f, 10f, 50f));
            Assert.Equal(0.5f, noCdr.CooldownFill, 3);
            Assert.Equal(1.0f, withCdr.CooldownFill, 3);  // 分母 = CDR 折算后总冷却（非原始 CD）
        }

        [Fact]
        public void SourceLock_HudProbe_KeepsOldLines_AndDelegatesFormattingToCore()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string hud = ExtractMethodBody(console, "private static void DdHud(Terminal.ConsoleEventArgs args)");
            // 现有输出逐字保留（runbook 旧积压判据引用）
            Assert.Contains("\"dd: HUD 未创建\"", hud);
            Assert.Contains("\"dd: HUD 已创建，visible=\"", hud);
            Assert.Contains("DdHudSlots(args)", hud);

            string slots = ExtractMethodBody(console, "private static void DdHudSlots(Terminal.ConsoleEventArgs args)");
            // 状态与冷却文本一律走 Core 单源（禁探针自拼格式化）
            Assert.Contains("HudViewModel.ComputeSlot(input)", slots);
            Assert.Contains("ProbeFormatRules.NoneIfEmpty(view.CooldownText)", slots);
            Assert.Contains("\" state=\"", slots);
            Assert.Contains("\" cdText=\"", slots);
            Assert.Contains("\" cdFill=\"", slots);
            Assert.DoesNotContain("ToString(\"0.0\"", slots);
            Assert.DoesNotContain("ToString(\"0\"", slots);
            // 输入装配与 HUD 同源：微补 J-1 后装配体只有一份（HudSlotInputBuilder），探针只做「装配 + 打印」
            Assert.Contains("SkillSlotRebindRuntime.TryResolve(soul, slot, out LearnedSkill rebound)", slots);
            Assert.Contains("HudSlotInputBuilder.FillNormalSlot(input, soul, found, soulActive, cdrPct, spirit)", slots);
            Assert.Contains("DdBuffs.Get(soul, StatusStat.CooldownPct)", slots);
            Assert.Contains("state=truebody cdText=none", slots);
            // 禁在探针侧再写一份装配（J-1 的原始缺陷形态）
            Assert.DoesNotContain("input.RemainingCd = soul.GetCooldown(found.Order);", slots);
            Assert.DoesNotContain("input.SpiritCost = resolved != null ? resolved.Spirit : 0f;", slots);
            // 只读：不改玩家/账本
            Assert.DoesNotContain("SetCooldown", slots);
            Assert.DoesNotContain("Spirit -=", slots);
        }

        // ============================================================================================
        // 七、技术债 D-1：三条清场链的「先记录原因、紧接清表」顺序断言（波 A 报告 §9.5 / Spec S-7）
        // ============================================================================================

        [Fact]
        public void SourceLock_ClearChains_RecordReasonImmediatelyBeforeClear_OnAllThreePaths()
        {
            string system = StripComments(ReadSource("src", "SkillSystem.cs"));
            string definitionGone = "SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.DefinitionGone, Time.time);";
            string worldExit = "SkillToggleRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, Time.time);";
            const string clear = "SkillToggleRuntime.ClearAll();";

            // 两条定义链（定义库空 O-2 / 异常回落 gate-12b1）各一处 + 退世界链一处
            Assert.Equal(2, CountOf(system, definitionGone));
            Assert.Equal(1, CountOf(system, worldExit));
            Assert.Equal(3, CountOf(system, clear));

            // 顺序 = 「记录行之后 1~2 行内必须是清表行」。
            // 为什么按行窗口而不是 IndexOf(记录 → 之后任一 ClearAll)：后者在「记录被挪到 ClearAll() 之后」时
            // 会顺延命中**下一条链**的 ClearAll（或退世界链那一处）而假绿 —— 波 B 变异自验实测（挪 1 行即穿透）。
            AssertNoteImmediatelyBeforeClear(system, definitionGone, clear, "定义链（2 处）");
            AssertNoteImmediatelyBeforeClear(system, worldExit, clear, "退世界链");
        }

        // ============================================================================================
        // 八、微补轮 · Spec B-1：dd_controldr 按归一化技能 id 解析定义（大小写不敏感）
        // ============================================================================================

        private static SkillDefV3 ProbeDef(string skillId)
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "探针测试技",
                Enabled = true,
                DefVersion = 3,
            };
        }

        [Fact]
        public void IndexOfSkillIdNormalized_ResolvesLowercaseLedgerKeyAgainstUppercaseLibraryIds()
        {
            var defs = new List<SkillDefV3> { ProbeDef("W01_A01"), ProbeDef("S07_A05"), ProbeDef("S07_A06") };

            // 生产形态：库内全大写（CSV / 自定义定义），账本键被 Key.NormalizeSkill 归一成小写 ⇒ 必须命中。
            // 若匹配退回 Ordinal（不分大小写而归一），这一行必红（波 B Spec B-1 的分歧 fixture：
            // 查询键与库内 id **大小写不同**，正是原实现整库 miss 的场景）。
            Assert.Equal(1, ProbeFormatRules.IndexOfSkillIdNormalized(defs, "s07_a05"));
            // 非默认分歧例：同库里的另一条（同前缀、尾号不同）必须区分，防「命中任意一条就算过」
            Assert.Equal(2, ProbeFormatRules.IndexOfSkillIdNormalized(defs, "S07_A06"));
            Assert.Equal(0, ProbeFormatRules.IndexOfSkillIdNormalized(defs, "w01_a01"));
            // Trim 口径（账本键写入前就 Trim，此处只是把同一归一函数两侧对齐）
            Assert.Equal(1, ProbeFormatRules.IndexOfSkillIdNormalized(defs, "  S07_a05  "));
            // 未命中 / 空 / 脏输入 ⇒ −1（探针侧显式 none，禁静默默认值）
            Assert.Equal(-1, ProbeFormatRules.IndexOfSkillIdNormalized(defs, "s07_a07"));
            Assert.Equal(-1, ProbeFormatRules.IndexOfSkillIdNormalized(defs, ""));
            Assert.Equal(-1, ProbeFormatRules.IndexOfSkillIdNormalized(defs, null));
            Assert.Equal(-1, ProbeFormatRules.IndexOfSkillIdNormalized(null, "s07_a05"));
            Assert.Equal(-1, ProbeFormatRules.IndexOfSkillIdNormalized(new List<SkillDefV3> { null }, "s07_a05"));
            // 归一幂等：账本侧反复归一不改变查询口径（跨块状态联动）
            Assert.Equal("s07_a05", SkillControlDrRuntime.Key.NormalizeSkill(SkillControlDrRuntime.Key.NormalizeSkill("S07_A05")));
        }

        [Fact]
        public void SourceLock_ControlDrProbe_ResolvesDefinitionThroughNormalizedLookup()
        {
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string body = ExtractMethodBody(console, "private static void DdControlDr(Terminal.ConsoleEventArgs args)");
            Assert.Contains("SkillDefinitionLookup.FindByNormalizedSkillId(skillId)", body);
            // 禁回落到 Ordinal 查找（B-1 的原始缺陷形态）；也禁回落到只查用户库的归一化实现（S4：内置同样要命中）
            Assert.DoesNotContain("SkillForgeLibraryStore.Find(skillId)", body);
            Assert.DoesNotContain("SkillForgeLibraryStore.FindByNormalizedSkillId(skillId)", body);

            string store = StripComments(ReadSource("src", "SkillForgeLibraryStore.cs"));
            string finder = ExtractMethodBody(store, "public static SkillDefV3 FindByNormalizedSkillId(string skillId)");
            // 匹配口径单源 = Core（值锁在上一条测试），库侧只做「锁 + 加载 + 克隆」
            Assert.Contains("ProbeFormatRules.IndexOfSkillIdNormalized(s_defs, skillId)", finder);
            Assert.Contains("return at >= 0 ? Clone(s_defs[at]) : null;", finder);
            // 口径不许两套：库侧不得再写一份忽略大小写的比较
            Assert.DoesNotContain("OrdinalIgnoreCase", finder);
            Assert.DoesNotContain("ToLowerInvariant", finder);
        }

        // ============================================================================================
        // 九、微补轮 · Spec M-1：nextFactor 传真实 elapsed（窗口过期 ⇒ 计数重置 1）
        // ============================================================================================

        [Fact]
        public void ControlDrNextHit_UsesRealElapsed_SoExpiredWindowResetsToFirstHit()
        {
            // 探针 target 行的 nextFactor/nextImmune = Apply(1, cfg, 账本 count, now − LastAt)：
            // 与生产 SkillPayloadExecutor 同口径（真实 elapsed），窗口过期 ⇒ n 重置 1。
            var cfg = new SkillControlDrConfig(true, 0.5f, 4f, 4);

            // 窗口内（elapsed=3 ≤ window=4，count=3）⇒ n=4 ⇒ immune_at=4 命中 ⇒ 免疫
            SkillControlDrDecision inWindow = SkillControlDrRules.Apply(1f, cfg, 3, 3f);
            Assert.True(inWindow.Immune);
            Assert.Equal(0f, inWindow.Factor);

            // 窗口已过期（elapsed=10 > window=4）⇒ n 重置 1 ⇒ factor 恰 1.00、不免疫
            // （若探针仍旧传 0f，这里会退化成 immune/0.00 ⇒ 与生产分歧，本条即锁）
            SkillControlDrDecision expired = SkillControlDrRules.Apply(1f, cfg, 3, 10f);
            Assert.False(expired.Immune);
            Assert.Equal(1.00f, expired.Factor, 3);
            Assert.Equal(1, expired.Count);

            // 边界：恰卡在窗口端点（elapsed == window）仍算窗口内（<= 口径）
            Assert.True(SkillControlDrRules.Apply(1f, cfg, 3, 4f).Immune);
            // window ≤ 0 = 不重置（永远在窗口内）
            var noReset = new SkillControlDrConfig(true, 0.5f, 0f, 4);
            Assert.True(SkillControlDrRules.Apply(1f, noReset, 3, 1e6f).Immune);
            // 非默认分歧例：ratio=0.2 / immune_at=0 / window=1 ⇒ 过期后 1.00（n=1），窗口内 n=3 为半额档 0.80
            var cfg2 = new SkillControlDrConfig(true, 0.2f, 1f, 0);
            Assert.Equal(0.80f, SkillControlDrRules.Apply(1f, cfg2, 2, 0.5f).Factor, 3);
            Assert.Equal(1.00f, SkillControlDrRules.Apply(1f, cfg2, 2, 1.5f).Factor, 3);
        }

        // ============================================================================================
        // 十、微补轮 · Spec M-3：dd_fields 的 bool → token 映射下沉 Core（两侧分歧值锁）
        // ============================================================================================

        [Theory]
        [InlineData(true, "1")]
        [InlineData(false, "0")]
        public void BoolToken_MapsBothBranches(bool value, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.BoolToken(value));
        }

        [Theory]
        [InlineData(true, "self")]
        [InlineData(false, "other")]
        public void OwnerToken_MapsBothBranches(bool ownedByLocalPlayer, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.OwnerToken(ownedByLocalPlayer));
        }

        [Theory]
        [InlineData(true, "whileChanneling")]
        [InlineData(false, "duration")]
        public void ZoneLifetimeToken_ReportsBindingStateBothBranches(bool boundToChannel, string expected)
        {
            Assert.Equal(expected, ProbeFormatRules.ZoneLifetimeToken(boundToChannel));
        }

        [Fact]
        public void FieldTokens_AreDistinctAcrossBranches_SoHardcodedValuesCannotPass()
        {
            // 三条映射的两侧取值必须互不相同（否则「恒 0 / 恒 self / 恒 duration」的硬编码变异无法被值锁区分）
            Assert.NotEqual(ProbeFormatRules.BoolToken(true), ProbeFormatRules.BoolToken(false));
            Assert.NotEqual(ProbeFormatRules.OwnerToken(true), ProbeFormatRules.OwnerToken(false));
            Assert.NotEqual(ProbeFormatRules.ZoneLifetimeToken(true), ProbeFormatRules.ZoneLifetimeToken(false));
            // 且与 runbook 判据字面一致
            Assert.Equal("1", ProbeFormatRules.BoolToken(true));
            Assert.Equal("whileChanneling", ProbeFormatRules.ZoneLifetimeToken(true));
        }

        // ============================================================================================
        // 十一、微补轮 · Standards J-1：HUD 槽输入装配单源（RefreshSkills 与 dd_hud 同调一函数）
        // ============================================================================================

        [Fact]
        public void SourceLock_HudSlotInputAssembly_IsSingleSourced_ForHudAndProbe()
        {
            const string call = "HudSlotInputBuilder.FillNormalSlot(input, soul, found, soulActive, cdrPct, spirit)";

            // ① HUD 产品路径（RefreshSkills）调单源，且不再保留第二份装配
            string hudSrc = StripComments(ReadSource("src", "DouluoHud.cs"));
            string refresh = ExtractMethodBody(hudSrc, "private void RefreshSkills(SoulState soul)");
            Assert.Contains(call, refresh);
            Assert.DoesNotContain("input.RemainingCd = soul.GetCooldown(found.Order);", refresh);
            Assert.DoesNotContain("input.IsCharging = SkillProjectiles.IsCharging", refresh);
            // 真身期分支必须仍留在原位（只搬非真身装配，防蔓延）
            Assert.Contains("TrueBodyInputRules.SlotBinding(soul.SoulId, slot)", refresh);

            // ② 探针调同一单源
            string console = StripComments(ReadSource("src", "ConsoleCommands.cs"));
            string slots = ExtractMethodBody(console, "private static void DdHudSlots(Terminal.ConsoleEventArgs args)");
            Assert.Contains(call, slots);

            // ③ 装配体只有一处实现（全 src 恰 2 调用点 + 1 定义点）
            string builder = StripComments(ReadSource("src", "HudSlotInputBuilder.cs"));
            string fill = ExtractMethodBody(builder, "internal static void FillNormalSlot(");
            Assert.Contains("input.RemainingCd = soul.GetCooldown(found.Order);", fill);
            Assert.Contains("input.CdrPct = cdrPct;", fill);
            Assert.Contains("input.IsCharging = SkillProjectiles.IsCharging && SkillProjectiles.CurrentSlot == slot;", fill);
            // 只读：装配不写玩家/账本
            Assert.DoesNotContain("SetCooldown", fill);
            Assert.DoesNotContain("Spirit -=", fill);
            Assert.DoesNotContain("soul.Save", fill);

            string all = hudSrc + "\n" + console;
            Assert.Equal(2, CountOf(all, call));
            Assert.Equal(1, CountOf(builder, "internal static void FillNormalSlot("));
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>
        /// 「记录行紧接清表行」的行窗口断言：每个 <paramref name="note"/> 所在行的**后续 2 行内**
        /// 必须出现 <paramref name="clear"/>（既有代码形态 = 下一行）。挪到 ClearAll() 之后即变红。
        /// </summary>
        private static void AssertNoteImmediatelyBeforeClear(string text, string note, string clear, string label)
        {
            string[] lines = text.Split('\n');
            int found = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].IndexOf(note, StringComparison.Ordinal) < 0) continue;
                found++;
                bool ok = false;
                for (int j = i + 1; j < lines.Length && j <= i + 2; j++)
                {
                    if (lines[j].IndexOf(clear, StringComparison.Ordinal) >= 0) { ok = true; break; }
                }
                Assert.True(ok, label + "：第 " + (i + 1) + " 行的记录之后必须紧接 " + clear + "（挪到清表之后 ⇒ reason 永远读不到）");
            }
            Assert.True(found > 0, label + "：一处留原因记录都没有");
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

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string ExtractMethodBody(string text, string signature)
        {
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
    }
}
