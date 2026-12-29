using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m11「原版载体直放」试点片 1：原版光束载体常量 / 参数档 / 单发换算边界。
    // 锁面：
    //   ① 原版保真常量（prefab 名 / 20 连发 / 0.1s / 40m/s / 3s ttl / 兜底 4s / 减速 50%·3s / 借用行 S05_A04）
    //      + 平衡口径常量 TotalPlanMultiplier=3（保旧 DPS：旧 3 落点重叠吃 3 倍计划）；
    //   ② 参数档命中：只有 S05_volley 启用，其余 Volley 键（S01 落雷 / S02 根刺 / S04 冰晶 / S08 冰吐息）与空键回落禁用档；
    //   ③ 单发换算边界：总量 ÷ 发数、NaN/±Inf/≤0 归零、发数 ≤0 回落表内 20（除零闸），20 发求和等值还原；
    //   ④ 防「同语义两处各写」：同一 MechanicKey 不得同时启用原版载体档与空中扇形档 / 落雷档。
    //   ⑤ 借用行数据锁：S05_A04 必须在 active 表、带 damage 块与 slow 语义（由档内常量派生比对），
    //      且**禁声明 suppress_vanilla_ms**（命中帧在 SkillHitScope 之外，压制窗会整发拦掉伤害）与
    //      base/reaction/falloff/stagger/knockback（运行时未复刻，声明即需同步实现）；
    //   ⑥ V1 交叉锁：档内 BorrowSkillId 必须等于 TrueBodyInputRules S05 槽3 绑定的 SkillId。
    // 运行时装配（实例化 / 挂 m_onHit / 销毁链）留端内验证，源码锁见 VanillaBeamWiringLockTests。
    public sealed class VanillaBeamRulesTests
    {
        // ============================================================================================
        // 1. 原版保真常量锁
        // ============================================================================================

        [Fact]
        public void Constants_KeepVanillaFidelityValues()
        {
            Assert.Equal("projectile_beam", VanillaBeamRules.PrefabName);
            Assert.Equal(20, VanillaBeamRules.BurstCount);
            Assert.Equal(3f, VanillaBeamRules.TotalPlanMultiplier, 4);   // 保旧 DPS：旧演出 3 落点重叠吃 3 倍计划
            Assert.Equal(0.1f, VanillaBeamRules.BurstIntervalSeconds, 4);
            Assert.Equal(40f, VanillaBeamRules.BeamSpeed, 4);
            Assert.Equal(3f, VanillaBeamRules.TtlSeconds, 4);
            Assert.Equal(4f, VanillaBeamRules.BackupLifetimeSeconds, 4);
            Assert.Equal(50f, VanillaBeamRules.SlowPct, 4);
            Assert.Equal(3f, VanillaBeamRules.SlowSeconds, 4);
            Assert.Equal("S05_A08a", VanillaBeamRules.BorrowSkillId);   // S 系落库波：新库 #8 亚格焰息（唯一 fire damage 行）
            Assert.Equal("S05_volley", VanillaBeamRules.MechanicKey);
        }

        // ============================================================================================
        // 2. 参数档命中 / 回落
        // ============================================================================================

        [Fact]
        public void BeamProfileFor_S05Volley_IsEnabledWithTableValues()
        {
            VanillaBeamProfile p = VanillaBeamRules.BeamProfileFor(VanillaBeamRules.MechanicKey);

            Assert.True(p.Enabled, "S05_volley 应启用原版光束载体");
            Assert.Equal(VanillaBeamRules.PrefabName, p.PrefabName);
            Assert.Equal(VanillaBeamRules.BurstCount, p.BurstCount);
            Assert.Equal(VanillaBeamRules.BurstIntervalSeconds, p.BurstIntervalSeconds, 4);
            Assert.Equal(VanillaBeamRules.BeamSpeed, p.Speed, 4);
            Assert.Equal(VanillaBeamRules.TtlSeconds, p.TtlSeconds, 4);
            Assert.Equal(VanillaBeamRules.SlowPct, p.SlowPct, 4);
            Assert.Equal(VanillaBeamRules.SlowSeconds, p.SlowSeconds, 4);
            Assert.Equal(VanillaBeamRules.BorrowSkillId, p.BorrowSkillId);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("S01_volley")]   // 落雷档（VolleyUsesLightningStrike）
        [InlineData("S02_volley")]   // 根刺投射（空中扇形档）
        [InlineData("S04_volley")]   // 冰晶弹幕（空中扇形档 + dragon_ice_projectile 造型）
        [InlineData("S08_spikerain")]   // 冰刺雨（自管撒布，不走本表）
        [InlineData("S03_aoe")]   // 毒云载体（非 Boss 垄断 Volley 档）
        [InlineData("s05_volley")]   // 大小写不同 ⇒ 不算命中（Ordinal 口径）
        public void BeamProfileFor_OtherKeys_AreDisabled(string key)
        {
            VanillaBeamProfile p = VanillaBeamRules.BeamProfileFor(key);

            Assert.False(p.Enabled);
            Assert.Equal("", p.PrefabName);
            Assert.Equal(0, p.BurstCount);
            Assert.Equal(0f, p.BurstIntervalSeconds, 4);
            Assert.Equal(0f, p.Speed, 4);
            Assert.Equal(0f, p.TtlSeconds, 4);
        }

        [Fact]
        public void BeamProfileFor_KeyExistsInBossMechanicRules_AsVolley()
        {
            // 防「表里写了但永不触发」：本档键必须是 BossMechanicRules 已登记的 Volley 机制键
            bool found = false;
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S05"))
            {
                if (spec.Key != VanillaBeamRules.MechanicKey) continue;
                found = true;
                Assert.Equal(BossMechanicKind.Volley, spec.Kind);
            }
            Assert.True(found, "S05 机制表里必须有 " + VanillaBeamRules.MechanicKey);
        }

        [Fact]
        public void BeamProfileFor_KeyIsNotAlsoFanOrLightning()
        {
            // 防「同语义两处各写」：同一键不得同时命中空中扇形档 / 落雷档（三分支互斥由 DispatchVolley 顺序保证）
            Assert.False(BossMechanicRules.VolleyFanProfileFor(VanillaBeamRules.MechanicKey).Enabled,
                "S05_volley 改原版光束后不得再启用空中扇形档");
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(VanillaBeamRules.MechanicKey));
        }

        // ============================================================================================
        // 3. 单发换算（总量等值）与边界
        // ============================================================================================

        [Theory]
        [InlineData(1000f, 20, 50f)]
        [InlineData(20f, 20, 1f)]
        [InlineData(3f, 20, 0.15f)]
        [InlineData(0.5f, 20, 0.025f)]
        public void PerShotDamage_SplitsTotalEvenly(float total, int shots, float expected)
        {
            Assert.Equal(expected, VanillaBeamRules.PerShotDamage(total, shots), 6);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-12f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void PerShotDamage_IllegalTotal_ReturnsZero(float total)
        {
            Assert.Equal(0f, VanillaBeamRules.PerShotDamage(total, VanillaBeamRules.BurstCount), 6);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void PerShotDamage_NonPositiveShotCount_FallsBackToTableCount(int shots)
        {
            // 发数非法 ⇒ 回落表内 20（不是「除以 0」也不是「除以 1」）
            Assert.Equal(50f, VanillaBeamRules.PerShotDamage(1000f, shots), 6);
        }

        [Fact]
        public void PerShotDamage_TwentyShotsSumBackToThreeTimesPlan()
        {
            // 尘裁决「总量等值」的算术自证（2026-12-03 平衡裁决：保旧 DPS）：
            // 有效总量 = TotalPlanMultiplier(3) × 计划总量；20 发求和还原「3 倍计划总量」（容差 1e-2）。
            const float planTotal = 1234.5678f;
            float effective = planTotal * VanillaBeamRules.TotalPlanMultiplier;
            float per = VanillaBeamRules.PerShotDamage(effective, VanillaBeamRules.BurstCount);
            float sum = 0f;
            for (int i = 0; i < VanillaBeamRules.BurstCount; i++) sum += per;
            Assert.Equal(effective, sum, 2);
            Assert.Equal(3f * planTotal, sum, 2);
            // 反证：不是 1 倍计划（1 倍口径会让求和只有 1/3）
            Assert.NotEqual(planTotal, sum, 2);
        }

        [Theory]
        [InlineData(1000f, 150f)]   // 3 × 1000 ÷ 20 = 150
        [InlineData(300f, 45f)]     // 3 × 300 ÷ 20 = 45
        [InlineData(2f, 0.3f)]      // 3 × 2 ÷ 20 = 0.3
        public void PerShotDamage_SplitsThreeTimesPlanEvenly(float planTotal, float expectedPerShot)
        {
            float effective = planTotal * VanillaBeamRules.TotalPlanMultiplier;
            Assert.Equal(expectedPerShot, VanillaBeamRules.PerShotDamage(effective, VanillaBeamRules.BurstCount), 6);
        }

        [Fact]
        public void TotalPlanMultiplier_IsThree_ForLegacyOverlapDps()
        {
            // 出处锁：旧「火球连」3 个地面火圈落点重叠 ⇒ 重叠区实际吃 3 份计划伤害；新载体按 3 倍等值拆分。
            // 改这个值 = 改 Boss 强度（平衡面），必须尘重新拍板 —— 故用精确相等锁死。
            Assert.Equal(3f, VanillaBeamRules.TotalPlanMultiplier);
        }

        // ============================================================================================
        // 4. 借用行数据锁（四表真源；禁声明 suppress_vanilla_ms）
        // ============================================================================================

        [Fact]
        public void BorrowedRow_ExistsInActiveCsv_WithDamageAndSlowSemantics()
        {
            string row = ActiveRow(VanillaBeamRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.Contains("damage:", row);
            // 【S 系落库波 2026-12-07】借行已换到新库 `S05_A08a`（#8 亚格焰息，纯 damage 行）——
            // 旧借行 `S05_A04` 的 `apply_debuff:stat=slow,value=50,duration=3` 随 S 系 CSV 退役消失。
            // 光束的减速因此**只由档内常量**（SlowPct 50 / SlowSeconds 3）承担，不再有「行内减速」这第二来源；
            // 本锁改为「行内不得再出现减速/持续伤害」（防有人把旧语义又贴回新行）。
            Assert.DoesNotContain("apply_debuff", row);
            Assert.DoesNotContain("dot:", row);
            Assert.Equal(50f, VanillaBeamRules.SlowPct, 4);
            Assert.Equal(3f, VanillaBeamRules.SlowSeconds, 4);
        }

        // ============================================================================================
        // 5. V1 断环交叉锁：档内 BorrowSkillId ↔ TrueBodyInputRules 槽3 绑定（防「档里写了没人消费」）
        // ============================================================================================

        [Fact]
        public void BorrowSkillId_MatchesS05Slot3Binding()
        {
            var binding = TrueBodyInputRules.SlotBinding("S05", 3);

            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S05 槽3 应为机制位");
            Assert.Equal(VanillaBeamRules.MechanicKey, binding.Value.MechanicKey);
            // 两条链必须指向同一张借用行：机制槽绑定（宿主派单用）↔ 原版载体档（运行时自行兜底用）
            Assert.Equal(VanillaBeamRules.BorrowSkillId, binding.Value.SkillId);
        }

        // ============================================================================================
        // 6. 借用行漂移锁（Spec②/V4）：运行时**刻意不含**的四类解析，借用行一声明就必须同步实现
        // ============================================================================================

        [Theory]
        [InlineData("base=")]        // 属性源（SkillPayloadExecutor.ApplyStatBaseRatio）——未复刻
        [InlineData("reaction=")]    // 状态反应乘区（ApplyReactionMultiplier）——未复刻
        [InlineData("falloff=")]     // 范围衰减（SkillDamageFalloff）——未复刻（直击，无 AoE）
        [InlineData("stagger=")]     // payload 削韧（改用 prefab 自带 HitData 默认值）——未复刻
        [InlineData("knockback=")]   // payload 击退（改用 prefab m_attackForce）——未复刻
        public void BorrowedRow_MustNotDeclareUnimplementedPayloads(string key)
        {
            string row = ActiveRow(VanillaBeamRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.DoesNotContain(key, row);
        }

        [Fact]
        public void BorrowedRow_MustNotDeclareSuppressVanillaMs()
        {
            string row = ActiveRow(VanillaBeamRules.BorrowSkillId);

            Assert.NotNull(row);
            // 压制门 = 平砍抑制窗（CombatPatches.PatchCombatDamageGate）优先看 SkillHitScope.IsActive；
            // 而 scope 不跨帧 —— 光束命中在若干帧之后，声明 suppress 等于把自己那几帧的命中整发抹成 0 伤害。
            Assert.DoesNotContain("suppress_vanilla_ms", row);
        }

        // 【S 系落库波 2026-12-07】借行真值源 = 内置库（CSV 旧行已退役）。适配层见 BorrowedRowProbe：
        // CSV 有该 id 时返回原文（W10_A03 豁免行），否则按同列序渲染内置库定义，断言面不变。
        private static string ActiveRow(string skillId)
        {
            return BorrowedRowProbe.Text(skillId);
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
