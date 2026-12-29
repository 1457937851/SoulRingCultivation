using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波 · 批 1 · M1（年份 = 质量）Core 纯规则层测试。
    /// 用例编号与规格 R4 §1.6 一一对应（用例 1..16 + 源码锁）。
    /// <para>
    /// 测试边界（审察 M5）：本类只测 Core 纯规则与计划重建；宿主插点行为归 §7 端内验收（M1-b）。
    /// 基线 505 行（2 参 TryCompile，extras=null）编译层零漂移 ⇒ 本类所有「不变」断言都以
    /// 「质量层原引用返回」或「白名单外字段逐字段相等」表达，不碰任何宿主文件。
    /// </para>
    /// <para>
    /// 倍率口径：默认旋钮 = ArchetypeRules.DefaultYearStepPct / DefaultYearMaxPct（每 10 倍年份一档、
    /// 封顶 +60%）；范围是半步/半封顶派生。绝对值断言（1.60 / 1.30 / 1.15）是主判据，
    /// 「与单源同值」只作交叉核对（防委托自证，审察 m9）。
    /// </para>
    /// </summary>
    public sealed class SkillRingQualityRulesTests
    {
        // ============================================================================================
        // 用例 1..16（规格 §1.6）
        // ============================================================================================

        /// <summary>用例 1：默认旋钮由 ArchetypeRules 常量派生，绝对值 1.60 / 1.30 为主判据。</summary>
        [Fact]
        public void UseCase01_Defaults_DerivedFromArchetype()
        {
            float step = ArchetypeRules.DefaultYearStepPct;
            float cap = ArchetypeRules.DefaultYearMaxPct;

            // 十万年环（tiers=4）封顶：数值 ×1.60、范围 ×1.30（半封顶）
            Assert.Equal(1.60f, SkillRingQualityRules.ValueMultiplier(100000f, step, cap), 5);
            Assert.Equal(1.30f, SkillRingQualityRules.RangeMultiplier(100000f, step, cap), 5);
            Assert.Equal(1.60f, SkillRingQualityRules.SummonMultiplier(100000f, step, cap), 5);

            // 千年环（tiers=2）：数值 ×1.30、范围 ×1.15（半步）
            Assert.Equal(1.30f, SkillRingQualityRules.ValueMultiplier(1000f, step, cap), 5);
            Assert.Equal(1.15f, SkillRingQualityRules.RangeMultiplier(1000f, step, cap), 5);

            // 附加核对（不是主判据）：三条曲线都转调魂环年份倍率单源
            Assert.Equal(ArchetypeRules.RingYearMultiplier(100000f, step, cap),
                SkillRingQualityRules.ValueMultiplier(100000f, step, cap));
            Assert.Equal(ArchetypeRules.RingYearMultiplier(1000f, step / 2f, cap / 2f),
                SkillRingQualityRules.RangeMultiplier(1000f, step, cap));
            Assert.Equal(ArchetypeRules.RingYearMultiplier(100000f, step, cap),
                SkillRingQualityRules.SummonMultiplier(100000f, step, cap));
        }

        /// <summary>用例 2：环年 ≤ 10 / 0 / 负值 / 未关联环 ⇒ 恒 ×1.00（中性）。</summary>
        [Theory]
        [InlineData(0f)]
        [InlineData(1f)]
        [InlineData(10f)]
        [InlineData(-5f)]
        public void UseCase02_TenYearAndZero_AreNeutral(float year)
        {
            SkillRingQuality q = SkillRingQualityRules.Evaluate(
                year, ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct);
            Assert.True(q.IsNeutral);
            Assert.Equal(1f, q.Value);
            Assert.Equal(1f, q.Range);
        }

        /// <summary>
        /// 用例 2b：病态年份不另造语义 —— NaN / -∞ → 中性（与单源的 year &lt;= 10 早退同轨）；
        /// +∞ 不是合法年份，本层直接跟单源封顶值（不另写一套异常年份语义）。
        /// </summary>
        [Fact]
        public void UseCase02b_PathologicalYears_FollowSingleSource()
        {
            Assert.True(SkillRingQualityRules.Evaluate(float.NaN, 15f, 60f).IsNeutral);
            Assert.True(SkillRingQualityRules.Evaluate(float.NegativeInfinity, 15f, 60f).IsNeutral);
            Assert.Equal(1.60f, SkillRingQualityRules.ValueMultiplier(float.PositiveInfinity, 15f, 60f), 5);
            Assert.Equal(ArchetypeRules.RingYearMultiplier(float.PositiveInfinity, 15f, 60f),
                SkillRingQualityRules.ValueMultiplier(float.PositiveInfinity, 15f, 60f));
        }

        /// <summary>用例 3：apply_buff 数值缩放（60 → 78 @千年 / 96 @十万年），stat2/value2 同步。</summary>
        [Fact]
        public void UseCase03_BuffValue_Scaled()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q03", Buff("shield_hp", "60", "12")));
            Assert.Equal(78f, Apply(plan, 1000f).Payloads[0].Value, 4);
            Assert.Equal(96f, Apply(plan, 100000f).Payloads[0].Value, 4);
            Assert.Equal(60f, plan.Payloads[0].Value, 4);   // 源计划零写

            SkillPrimitivePlan paired = Compile(Def("CUST_Q03b",
                Buff("move_speed_pct", "25", "10", stat2: "next_attack_pct", value2: "60")));
            PayloadPlan p = Apply(paired, 1000f).Payloads[0];
            Assert.Equal(32.5f, p.Value, 4);
            Assert.Equal(78f, p.Value2, 4);
        }

        /// <summary>用例 4：heal_resource 只缩 Amount（45 → 65.25 @万年），ratio 与溢出转盾时长不缩（m4）。</summary>
        [Fact]
        public void UseCase04_HealAmount_Scaled()
        {
            // R3a2：heal 的 `duration` 已摘出白名单（overflow 转盾删 ⇒ 该键在 heal 上零消费）
            SkillPrimitivePlan plan = Compile(Def("CUST_Q04", Heal("45", ratio: "0.2")));
            PayloadPlan p = Apply(plan, 10000f).Payloads[0];
            Assert.Equal(65.25f, p.Amount, 4);   // 45 × 1.45
            Assert.Equal(0.2f, p.Ratio, 4);      // m4：ratio 不缩
        }

        /// <summary>用例 5：减益幅度缩放（vuln 20 → 26 @千年），减益时长不变（T3）。</summary>
        [Fact]
        public void UseCase05_DebuffMagnitude_Scaled_DurationNot()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q05", Debuff("vuln", "20", "6")));
            PayloadPlan p = Apply(plan, 1000f).Payloads[0];
            Assert.Equal(26f, p.Value, 4);
            Assert.Equal(6f, p.Duration, 4);
        }

        /// <summary>用例 6：apply_buff 时长缩放（10 → 13.0s @千年）。</summary>
        [Fact]
        public void UseCase06_BuffDuration_Scaled()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q06", Buff("move_speed_pct", "1", "10")));
            PayloadPlan p = Apply(plan, 1000f).Payloads[0];
            Assert.Equal(13f, p.Duration, 4);
            Assert.Equal(1.3f, p.Value, 4);
        }

        /// <summary>用例 7：伤害 Scale/Ratio 与削韧/击退恒不动（M1-2 变异靶面）。</summary>
        [Fact]
        public void UseCase07_DamageScale_Ratio_Untouched()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q07",
                Damage("1.6", ratio: "0.3", type: "slash", stagger: "1.5", knockback: "2")));
            PayloadPlan p = Apply(plan, 100000f).Payloads[0];
            Assert.Equal(1.6f, p.Scale, 4);
            Assert.Equal(0.3f, p.Ratio, 4);
            Assert.Equal(1.5f, p.StaggerMul, 4);
            Assert.Equal(2f, p.KnockbackMul, 4);
        }

        /// <summary>用例 8：效果块半径走半步曲线（4 → 4.6 @千年、5.2 @十万年；radius=0 恒 0）。</summary>
        [Fact]
        public void UseCase08_PayloadRadius_HalfStep()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q08",
                Buff("move_speed_pct", "1", "10", radius: "4"),
                Buff("move_speed_pct", "1", "10")));   // 无 radius 的对照块
            Assert.Equal(4.6f, Apply(plan, 1000f).Payloads[0].Radius, 4);
            Assert.Equal(5.2f, Apply(plan, 100000f).Payloads[0].Radius, 4);
            Assert.Equal(0f, Apply(plan, 100000f).Payloads[1].Radius, 4);
        }

        /// <summary>用例 10：总开关 false ⇒ 原引用返回（逐位旧行为，M1-5 变异靶面）。</summary>
        [Fact]
        public void UseCase10_Disabled_SameReference()
        {
            SkillPrimitivePlan plan = Compile(Def("CUST_Q10", Buff("move_speed_pct", "10", "10")));
            SkillPrimitivePlan off = SkillRingQualityRules.ApplyForYear(
                plan, 100000f, ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct, false);
            Assert.Same(plan, off);

            // 对照：同一个 plan 开关打开 ⇒ 必然重建
            Assert.NotSame(plan, Apply(plan, 100000f));
        }

        /// <summary>用例 12：apply_debuff:stat=dot 的 Value（伤害系数）与 dot 块 Scale 不被质量二次放大（B1）。</summary>
        [Fact]
        public void UseCase12_ApplyDebuffDot_ValueUntouched()
        {
            SkillPrimitivePlan debuffDot = Compile(Def("CUST_Q12a", Debuff("dot", "0.6", "8")));
            PayloadPlan p = Apply(debuffDot, 100000f).Payloads[0];
            Assert.Equal(0.6f, p.Value, 6);
            Assert.Equal(8f, p.Duration, 4);

            SkillPrimitivePlan dotBlock = Compile(Def("CUST_Q12b", Dot("0.5", "4", "1", "poison")));
            PayloadPlan d = Apply(dotBlock, 100000f).Payloads[0];
            Assert.Equal(0.5f, d.Scale, 4);
            Assert.Equal(4f, d.Duration, 4);

            // 白名单判据真值表（单源 ScalesValue）
            Assert.False(SkillRingQualityRules.ScalesValue(SkillPayloadKind.Damage, SkillDebuffKind.Slow, false));
            Assert.False(SkillRingQualityRules.ScalesValue(SkillPayloadKind.Dot, SkillDebuffKind.Slow, false));
            Assert.False(SkillRingQualityRules.ScalesValue(SkillPayloadKind.ApplyDebuff, SkillDebuffKind.Dot, true));
            Assert.True(SkillRingQualityRules.ScalesValue(SkillPayloadKind.ApplyDebuff, SkillDebuffKind.Vulnerable, true));
            Assert.True(SkillRingQualityRules.ScalesValue(SkillPayloadKind.ApplyDebuff, SkillDebuffKind.Dot, false));
            Assert.True(SkillRingQualityRules.ScalesValue(SkillPayloadKind.ApplyBuff, SkillDebuffKind.Slow, false));
            Assert.True(SkillRingQualityRules.ScalesValue(SkillPayloadKind.HealResource, SkillDebuffKind.Slow, false));
        }

        /// <summary>用例 14：cfg 改旋钮即透传（step=20 / cap=80 ⇒ 数值 1.80、范围 1.40）。</summary>
        [Fact]
        public void UseCase14_CustomStepCap_Propagates()
        {
            Assert.Equal(1.80f, SkillRingQualityRules.ValueMultiplier(100000f, 20f, 80f), 5);
            Assert.Equal(1.40f, SkillRingQualityRules.RangeMultiplier(100000f, 20f, 80f), 5);

            SkillPrimitivePlan plan = Compile(Def("CUST_Q14", Buff("shield_hp", "60", "12", radius: "4")));
            PayloadPlan p = SkillRingQualityRules.ApplyForYear(plan, 100000f, 20f, 80f, true).Payloads[0];
            Assert.Equal(108f, p.Value, 4);    // 60 × 1.8
            Assert.Equal(5.6f, p.Radius, 4);   // 4 × 1.4
        }

        /// <summary>用例 15：召唤质量倍率 = 数值曲线且 +60% 封顶（M1-6 变异靶面）。</summary>
        [Fact]
        public void UseCase15_SummonMultiplier_Cap160()
        {
            Assert.Equal(1.60f, SkillRingQualityRules.SummonMultiplier(100000f, 15f, 60f), 5);
            Assert.Equal(1.60f, SkillRingQualityRules.SummonMultiplier(1000000000f, 15f, 60f), 5);   // 封顶不溢出
            Assert.Equal(1.30f, SkillRingQualityRules.SummonMultiplier(1000f, 15f, 60f), 5);
            Assert.Equal(1f, SkillRingQualityRules.SummonMultiplier(10f, 15f, 60f), 6);
        }

        /// <summary>
        /// 用例 16：重建反射防漂移锁（照 RescaledForYear 的 CopyFidelity 范式，M7）——
        /// 枚举 SkillPrimitivePlan / PayloadPlan 的全部 public instance 字段，
        /// 断言「除白名单字段外与源计划逐字段相等」；同时钉住 AttackCharges 原值复制（M5-part0 承接④）。
        /// </summary>
        [Fact]
        public void UseCase16_RescaledForQuality_CopyFidelity()
        {
            SkillPrimitivePlan plan = Compile(FidelityDef());
            plan.VfxPreset = "dd_probe_preset";   // 非空哨兵：复制构造漏拷 VfxPreset 才抓得住
            SkillRingQuality q = SkillRingQualityRules.Evaluate(
                1000f, ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct);
            Assert.False(q.IsNeutral);

            SkillPrimitivePlan scaled = plan.RescaledForQuality(q);
            Assert.NotSame(plan, scaled);

            // 计划层：只有 Payloads 换新；几何/消耗/矩阵/演出原引用原值（质量层不碰 T7 那批字段）
            Assert.Same(plan.Targeting, scaled.Targeting);
            Assert.Same(plan.Delivery, scaled.Delivery);
            Assert.Same(plan.Extras, scaled.Extras);
            Assert.Same(plan.ChannelMatrix, scaled.ChannelMatrix);
            foreach (FieldInfo f in PublicInstanceFields(typeof(SkillPrimitivePlan)))
            {
                if (f.Name == "Payloads") continue;
                Assert.Equal(f.GetValue(plan), f.GetValue(scaled));
            }
            Assert.Equal("dd_probe_preset", scaled.VfxPreset);
            Assert.Equal(plan.Payloads.Count, scaled.Payloads.Count);

            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                AssertQualityPayloadFields(plan.Payloads[i], scaled.Payloads[i], q);
            }

            // M5-part0 承接④：核销次数原值复制（源 3 ⇒ 重建后仍 3；漏拷 = 静默归 0）
            Assert.Equal(3, plan.Payloads[0].AttackCharges);
            Assert.Equal(3, scaled.Payloads[0].AttackCharges);

            // 源计划零写（注册表共享计划只读）
            Assert.Equal(25f, plan.Payloads[0].Value, 4);
            Assert.Equal(4f, plan.Payloads[0].Radius, 4);
            Assert.Equal(10f, plan.Payloads[0].Duration, 4);
        }

        // ============================================================================================
        // 源码锁（Core 可离线断言部分；宿主插点锁归 M1-b）
        // ============================================================================================

        /// <summary>
        /// 锁②（B7）：全仓 <c>MathF.Log10(</c> 命中文件白名单固定为三处历史单源，
        /// 质量层不得成为第四处；本文件计数为 0。
        /// </summary>
        [Fact]
        public void SourceLock02_RepoLog10Whitelist_Unchanged()
        {
            var hits = new List<string>();
            string[] files = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                string normalized = files[i].Replace(Path.DirectorySeparatorChar, '/');
                if (normalized.Contains("/obj/") || normalized.Contains("/bin/")) continue;
                if (File.ReadAllText(files[i]).Contains("MathF.Log10(")) hits.Add(Path.GetFileName(files[i]));
            }
            Assert.Equal(new[] { "ArchetypeRules.cs", "MonsterScalingRules.cs", "SoulProgression.cs" }, hits);
        }

        /// <summary>锁③：既有 4 处 <c>ScaleForYear(</c> 调用文本仍在（3 处 SkillSystem + 1 处预瞄），质量层不替换它们。</summary>
        [Fact]
        public void SourceLock03_ExistingYearScaleCalls_Intact()
        {
            // legacy 退役批·R2（A12 保函数名 ScaleForYear 最小改）：year_scale 年份曲线机制删除后，
            // 原第三处调用（空放 fallback 换载荷后的二次年份缩放）随 empty_cast 机制一起退场
            // ⇒ SkillSystem 由 3 处变 2 处（主施放 + 冷却组写入），PreCastAimRuntime 预览 1 处不变。
            // 赋能·纯次数型冷却（2026-12-22，尘拍板）：次数耗尽写点 ApplyEmpowerExhaustCooldown 按本技魂环年份
            // 缩放 plan 后取 Cd（与 CastSkill 主路径同口径）⇒ SkillSystem 回 3 处（+1 = 赋能耗尽写 CD）。
            // 函数壳本身 + ApplyToPlan 兑现链的源码锁见 LegacyRetireR2aDataLocksTests。
            Assert.Equal(3, CountOf(ReadSource("src", "SkillSystem.cs"), "SkillYearScalingRules.ScaleForYear"));
            Assert.Equal(1, CountOf(ReadSource("src", "PreCastAimRuntime.cs"), "SkillYearScalingRules.ScaleForYear"));
        }




        /// <summary>
        /// 锁⑦（M1-b，B4 方案①）：召唤跨端质量——执行器把倍率传入 Spawn（可选参默认 1f，Boss 调用点零改动）；
        /// Spawn 在 NeutralizeYear 之后写 QualityMult（全仓唯一赋值）+ 非持久 ZDO dd_quality（唯一写点），
        /// 随后再 SetHealth(GetMaxHealth()) 一次（出生满血 = 质量后的新上限）。
        /// </summary>
        [Fact]
        public void SourceLock07_SummonQuality_WriteOnce_ThenBornFullHealth()
        {
            string executor = ReadSource("src", "SkillPayloadExecutor.cs");
            Assert.Contains("float qualityMult = ctx.SummonQualityMult;", executor);
            Assert.Contains("qualityMult: qualityMult);", executor);
            // 倍率只在主施放链单点求值（ctx 字段）；off_payloads 直构 ctx 不写该字段 ⇒ 恒 1f
            string runner = ReadSource("src", "SkillPrimitiveRunner.cs");
            Assert.Equal(1, CountOf(runner, "SummonQualityMult = SkillSystem.SummonQualityMultiplier(soul, effectiveSkill)"));
            Assert.Contains("public float SummonQualityMult = 1f;", runner);

            string runtime = ReadSource("src", "SummonUnitRuntime.cs");
            // 可选参在签名里（ExtractMethodBody 从方法体首花括号起算，不含参数表）
            Assert.Contains("float qualityMult = 1f)", runtime);
            string spawnBody = SourceLockKit.ExtractMethodBody(runtime, "public static DdBossSummonUnit Spawn(");
            int neutralize = spawnBody.IndexOf("NeutralizeYear(character);", StringComparison.Ordinal);
            int write = spawnBody.IndexOf(".QualityMult = qualityMult;", StringComparison.Ordinal);
            int zdoWrite = spawnBody.IndexOf("qualityZdo.Set(ZdoQualityKey, qualityMult);", StringComparison.Ordinal);
            int heal = spawnBody.IndexOf("character.SetHealth(character.GetMaxHealth());", StringComparison.Ordinal);
            Assert.True(neutralize >= 0, "NeutralizeYear 调用缺失（年份墓碑链）");
            Assert.True(write > neutralize, "QualityMult 必须在 NeutralizeYear 之后写（墓碑的 RefreshCache 不得冲掉质量）");
            Assert.True(zdoWrite > write, "ZDO dd_quality 写必须在 QualityMult 写入之后（同一质量块）");
            Assert.True(heal > zdoWrite, "出生满血 SetHealth 必须在质量写入之后（否则按旧上限补满）");

            // 全仓唯一赋值点 + dd_quality 字面量唯一（常量处）+ 写 1 读 1
            var files = new List<string>();
            string[] all = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories);
            for (int i = 0; i < all.Length; i++)
            {
                string normalized = all[i].Replace(Path.DirectorySeparatorChar, '/');
                if (normalized.Contains("/obj/") || normalized.Contains("/bin/")) continue;
                files.Add(File.ReadAllText(all[i]));
            }
            int assigns = 0;
            int literals = 0;
            for (int i = 0; i < files.Count; i++)
            {
                assigns += CountOf(files[i], ".QualityMult = ");
                literals += CountOf(files[i], "\"dd_quality\"");
            }
            Assert.Equal(1, assigns);
            Assert.Equal(1, literals);
            Assert.Equal(1, CountOf(ReadSource("src", "SummonUnitRuntime.cs"), ".Set(ZdoQualityKey"));
            Assert.Equal(1, CountOf(ReadSource("src", "MonsterYear.cs"), "GetFloat(SummonUnitRuntime.ZdoQualityKey"));
        }

        /// <summary>
        /// 锁⑧（M1-b，B4）：读取路径——GetMaxHealth 补丁 gate 扩为「Year&gt;0 || QualityMult != 1f」，
        /// info == null（客机非 owner）从 ZDO dd_quality 回读；出伤 owner 侧用 DmgMult * QualityMult。
        /// </summary>
        [Fact]
        public void SourceLock08_GetMaxHealthGate_Extended_ZdoRead_AndAttackScale()
        {
            string monster = ReadSource("src", "MonsterYear.cs");
            string body = SourceLockKit.ExtractMethodBody(monster, "public static class PatchGetMaxHealth");
            Assert.Contains("if (info != null)", body);
            Assert.Contains("if (info.Year > 0) __result *= info.HpMult;", body);
            Assert.Contains("if (info.QualityMult != 1f) __result *= info.QualityMult;", body);
            Assert.Contains("float quality = zdo.GetFloat(SummonUnitRuntime.ZdoQualityKey, 1f);", body);
            Assert.Contains("if (quality != 1f) __result *= quality;", body);

            string combat = ReadSource("src", "CombatPatches.cs");
            Assert.Contains("if (info != null && (info.Year > 0 || info.QualityMult != 1f))", combat);
            Assert.Contains("ScaleHit(hit, info.DmgMult * info.QualityMult);", combat);
        }

        // ============================================================================================
        // 反射逐字段断言
        // ============================================================================================

        private static void AssertQualityPayloadFields(PayloadPlan src, PayloadPlan act, SkillRingQuality q)
        {
            Assert.NotSame(src, act);
            // 期望值**独立写出**（照规格 §1.3 白名单），不复用被测的 ScalesValue：
            // 复用被测判据 = 委托自证，判据本身被改坏时反射锁会跟着一致通过（变异 MA-2 实测过）。
            bool valueScaled = src.Kind != SkillPayloadKind.Damage
                && src.Kind != SkillPayloadKind.Dot
                && !(src.Kind == SkillPayloadKind.ApplyDebuff && src.HasDebuffKind && src.DebuffKind == SkillDebuffKind.Dot);
            foreach (FieldInfo f in PublicInstanceFields(typeof(PayloadPlan)))
            {
                object s = f.GetValue(src);
                object a = f.GetValue(act);
                switch (f.Name)
                {
                    case "Value":
                    case "Value2":
                        Assert.Equal(valueScaled ? (float)s * q.Value : (float)s, (float)a, 4);
                        break;
                    case "Amount":
                        Assert.Equal(src.Kind == SkillPayloadKind.HealResource ? (float)s * q.Value : (float)s, (float)a, 4);
                        break;
                    case "Radius":
                        Assert.Equal((float)s > 0f ? (float)s * q.Range : (float)s, (float)a, 4);
                        break;
                    case "Duration":
                        Assert.Equal(src.Kind == SkillPayloadKind.ApplyBuff ? (float)s * q.Value : (float)s, (float)a, 4);
                        break;
                    default:
                        // Scale/Ratio/Count/MaxStacks/Cooldown/Interval/Stagger/Knockback/AttackCharges/词表…：漏拷必红
                        Assert.Equal(s, a);
                        break;
                }
            }
        }

        private static FieldInfo[] PublicInstanceFields(Type t)
        {
            return t.GetFields(BindingFlags.Public | BindingFlags.Instance);
        }

        // ============================================================================================
        // 构造辅助
        // ============================================================================================

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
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

        private static SkillPrimitivePlan Apply(SkillPrimitivePlan plan, float year)
        {
            return SkillRingQualityRules.ApplyForYear(
                plan, year, ArchetypeRules.DefaultYearStepPct, ArchetypeRules.DefaultYearMaxPct, true);
        }

        private static SkillPrimitivePlan Compile(SkillDefV3 def)
        {
            Assert.True(SkillDefV3Migrator.TryCompile(def, out SkillPrimitivePlan plan, out string error), error);
            return plan;
        }

        /// <summary>最小可编译定义（自身 + 瞬发）+ 指定效果块。</summary>
        private static SkillDefV3 Def(string skillId, params SkillDefPayloadV3[] payloads)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W01",
                School = "强攻",
                Name = "质量规则测试技",
                Enabled = true,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 8f,
                CostSpirit = 10f,
                DefVersion = 3
            };
            for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            return def;
        }

        /// <summary>用例 16 的复合定义：buff（多哨兵）+ damage + dot + heal 四块，覆盖各类白名单分支。</summary>
        private static SkillDefV3 FidelityDef()
        {
            // R3a2：`immune_window` 键机制已删 ⇒ 复合定义不再带它（其余哨兵字段照旧覆盖白名单分支）
            return Def("CUST_Q16",
                Buff("move_speed_pct", "25", "10", radius: "4", stat2: "next_attack_pct", value2: "60",
                    attackCharges: "3", maxStacks: "3"),
                Damage("1.6", ratio: "0.3", type: "slash", stagger: "1.5", knockback: "2"),
                Dot("0.5", "4", "1", "poison"),
                Heal("45", ratio: "0.2"));
        }

        private static SkillDefPayloadV3 Buff(
            string stat, string value, string duration,
            string radius = null, string stat2 = null, string value2 = null,
            string attackCharges = null, string maxStacks = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            if (duration != null) p.Params["duration"] = duration;
            if (radius != null) p.Params["radius"] = radius;
            if (stat2 != null) p.Params["stat2"] = stat2;
            if (value2 != null) p.Params["value2"] = value2;
            if (attackCharges != null) p.Params[SkillParamRules.AttackChargesKey] = attackCharges;
            if (maxStacks != null) p.Params["max_stacks"] = maxStacks;
            return p;
        }

        private static SkillDefPayloadV3 Debuff(string stat, string value, string duration)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            p.Params["stat"] = stat;
            p.Params["value"] = value;
            if (duration != null) p.Params["duration"] = duration;
            return p;
        }

        private static SkillDefPayloadV3 Heal(string amount, string ratio = null, string duration = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource };
            p.Params["resource"] = "hp";
            p.Params["amount"] = amount;
            if (ratio != null) p.Params["ratio"] = ratio;
            if (duration != null) p.Params["duration"] = duration;
            return p;
        }

        private static SkillDefPayloadV3 Damage(string scale, string ratio = null, string type = "slash",
            string stagger = null, string knockback = null)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            p.Params["scale"] = scale;
            if (ratio != null) p.Params["ratio"] = ratio;
            p.Params["type"] = type;
            if (stagger != null) p.Params["stagger"] = stagger;
            if (knockback != null) p.Params["knockback"] = knockback;
            return p;
        }

        private static SkillDefPayloadV3 Dot(string scale, string duration, string interval, string type)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            p.Params["scale"] = scale;
            p.Params["duration"] = duration;
            p.Params["interval"] = interval;
            p.Params["type"] = type;
            return p;
        }
    }
}
