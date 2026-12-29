using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14「S03 邪骨恶灵真身剩余技能原版对齐」片 2：原版毒云载体（bonemass_aoe）参数真源单源锁。
    //
    // 锁面：
    //   ① 载体身份/几何/节奏 = 原版 prefab 取证实测值（r9 / ttl15 / interval1），跳数与两者自洽；
    //   ② 伤害等值配平（8 倍总量 ÷ 15 跳）+ 边界（NaN/Inf/≤0 ⇒ 0；tickCount 非法回落表内值）；
    //   ③ 手感回填四值 = 取证（blockable false / dodgeable true / force 0 / backstab 4）；
    //   ④ 机制键唯一且不与 beam/rootBarrage 两张老表撞键（撞键 = 后者永不执行）；
    //   ⑤ **数据锁**：借用行 S03_A02 的 cd / 持续区域参数 / 伤害类型 与本档常量逐字一致
    //      （改 CSV 行不改本档即红；这是「旧演出总量 8 份」与「CD 28s」两条口径的出处锚）。
    public sealed class VanillaAoeCloudRulesTests
    {
        private static string RepoRoot([CallerFilePath] string thisFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile), ".."));
        }

        // 【S 系落库波 2026-12-07】借行真值源 = 内置库（CSV 旧行已退役）。适配层见 BorrowedRowProbe：
        // CSV 有该 id 时返回原文，否则按同列序渲染内置库定义（列名→下标仍走 ColumnIndex，禁手编下标）。
        private static string[] CsvRow(string skillId)
        {
            string[] cells = BorrowedRowProbe.Columns(skillId);
            return new[]
            {
                cells[BorrowedRowProbe.ColumnIndex("cd")],
                cells[BorrowedRowProbe.ColumnIndex("delivery")],
                cells[BorrowedRowProbe.ColumnIndex("delivery_params")],
                cells[BorrowedRowProbe.ColumnIndex("payloads")],
            };
        }

        // ---------- ① 载体身份与节奏 ----------

        [Fact]
        public void PrefabName_IsTheVanillaBonemassCloud()
        {
            Assert.Equal("bonemass_aoe", VanillaAoeCloudRules.PrefabName);
            Assert.Equal("S03_aoe", VanillaAoeCloudRules.MechanicKey);
            Assert.Equal("fx_Bonemass_aoe_start", VanillaAoeCloudRules.StartFxPrefab);
            Assert.Equal("S03_A08a", VanillaAoeCloudRules.BorrowSkillId);   // S 系落库波：新库 #8 邪骨蚀息（poison）
        }

        [Fact]
        public void GeometryAndCadence_MatchForensics()
        {
            Assert.Equal(9f, VanillaAoeCloudRules.RadiusMeters);
            Assert.Equal(15f, VanillaAoeCloudRules.TtlSeconds);
            Assert.Equal(1f, VanillaAoeCloudRules.HitIntervalSeconds);
        }

        [Fact]
        public void TickCount_IsDerivedFromTtlAndInterval()
        {
            // 跳数只能是 ttl ÷ interval 的整数值：改其一漏改其二立刻红
            Assert.Equal(VanillaAoeCloudRules.TickCount,
                (int)(VanillaAoeCloudRules.TtlSeconds / VanillaAoeCloudRules.HitIntervalSeconds));
            Assert.Equal(15, VanillaAoeCloudRules.TickCount);
        }

        [Fact]
        public void BackupLifetime_CoversTtlWithMargin()
        {
            Assert.Equal(VanillaAoeCloudRules.TtlSeconds + VanillaAoeCloudRules.BackupLifetimeMarginSeconds,
                VanillaAoeCloudRules.BackupLifetimeSeconds);
            Assert.True(VanillaAoeCloudRules.BackupLifetimeSeconds > VanillaAoeCloudRules.TtlSeconds);
        }

        // ---------- ② 伤害等值配平与边界 ----------

        [Fact]
        public void PerTickDamage_SplitsThePlanTotalAcrossFifteenTicks()
        {
            // 名义总量 = 300 × 8（m_skill=None 无技能税，倍率只保旧 8 份）摊到 15 跳
            float perTick = VanillaAoeCloudRules.PerTickDamage(300f, VanillaAoeCloudRules.TickCount);
            Assert.Equal(300f * VanillaAoeCloudRules.TotalPlanMultiplier / 15f, perTick, 3);
            Assert.Equal(300f * VanillaAoeCloudRules.TotalPlanMultiplier,
                perTick * VanillaAoeCloudRules.TickCount, 1);
        }

        [Fact]
        public void PerTickDamage_NoSkillTax_KeepsLegacyZoneOutput()
        {
            // 尘裁决 B1「保旧输出」+ m14 合并裁决「m_skill=None 与 S05 统一」：
            // None 不乘 GetRandomSkillFactor ⇒ 无技能税，站满 15 跳 × 每跳 = 计划 × 8 = 旧毒域 8 份（精确等值，非期望近似）
            float perTick = VanillaAoeCloudRules.PerTickDamage(100f, VanillaAoeCloudRules.TickCount);
            float effective = perTick * VanillaAoeCloudRules.TickCount;
            Assert.Equal(100f * VanillaAoeCloudRules.LegacyZonePlanDoses, effective, 1);
            Assert.Equal(800f, effective, 1);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-5f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void PerTickDamage_IllegalTotal_IsZero(float planTotal)
        {
            Assert.Equal(0f, VanillaAoeCloudRules.PerTickDamage(planTotal, VanillaAoeCloudRules.TickCount));
        }

        [Fact]
        public void PerTickDamage_IllegalTickCount_FallsBackToTableValue()
        {
            float expected = VanillaAoeCloudRules.PerTickDamage(150f, VanillaAoeCloudRules.TickCount);
            Assert.Equal(expected, VanillaAoeCloudRules.PerTickDamage(150f, 0));
            Assert.Equal(expected, VanillaAoeCloudRules.PerTickDamage(150f, -3));
        }

        [Fact]
        public void TotalPlanMultiplier_IsLegacyDosesWithoutSkillTax()
        {
            // 旧「毒雾」= persistent_zone duration 8 / tick 1 ⇒ 8 跳 × 每跳一整份计划伤害（无原版技能税）
            Assert.Equal(8f, VanillaAoeCloudRules.LegacyZonePlanDoses);
            // m_skill=None（与 S05 统一）⇒ 无技能税，倍率 = 8 ÷ 1.0 = 8（历史 ElementalMagic 口径曾 ÷0.40=20，合并时统一）
            Assert.Equal(VanillaAoeCloudRules.LegacyZonePlanDoses / 1.0f,
                VanillaAoeCloudRules.TotalPlanMultiplier, 3);
            Assert.Equal(8f, VanillaAoeCloudRules.TotalPlanMultiplier, 3);
        }

        // ---------- ③ 手感回填 ----------

        [Fact]
        public void FeelConstants_MatchForensics()
        {
            Assert.False(VanillaAoeCloudRules.VanillaBlockable);
            Assert.True(VanillaAoeCloudRules.VanillaDodgeable);
            Assert.Equal(0f, VanillaAoeCloudRules.VanillaAttackForce);
            Assert.Equal(4f, VanillaAoeCloudRules.VanillaBackstabBonus);
        }

        [Fact]
        public void DamagePathConstants_MatchForensics()
        {
            // 取证：距离判定（非碰撞触发）+ 命中生物（F9 哑云守卫的两个开关）
            Assert.False(VanillaAoeCloudRules.VanillaUseTriggers);
            Assert.True(VanillaAoeCloudRules.VanillaHitCharacters);
        }

        // ---------- ④ 档表与互斥 ----------

        [Fact]
        public void ProfileFor_S03Aoe_IsEnabledWithTableValues()
        {
            VanillaAoeCloudProfile p = VanillaAoeCloudRules.CloudProfileFor("S03_aoe");
            Assert.True(p.Enabled);
            Assert.Equal(VanillaAoeCloudRules.PrefabName, p.PrefabName);
            Assert.Equal(VanillaAoeCloudRules.RadiusMeters, p.RadiusMeters);
            Assert.Equal(VanillaAoeCloudRules.TtlSeconds, p.TtlSeconds);
            Assert.Equal(VanillaAoeCloudRules.HitIntervalSeconds, p.HitIntervalSeconds);
            Assert.Equal(VanillaAoeCloudRules.TotalPlanMultiplier, p.TotalPlanMultiplier);
            Assert.Equal(VanillaAoeCloudRules.BorrowSkillId, p.BorrowSkillId);
        }

        [Theory]
        [InlineData("S02_volley")]
        [InlineData("S05_volley")]
        [InlineData("S04_volley")]
        [InlineData("")]
        [InlineData(null)]
        public void ProfileFor_OtherKeys_AreDisabled(string key)
        {
            VanillaAoeCloudProfile p = VanillaAoeCloudRules.CloudProfileFor(key);
            Assert.False(p.Enabled);
            Assert.Equal("", p.PrefabName);
        }

        [Fact]
        public void Profile_KeyNotAlsoHandledByBeamOrRootBarrage()
        {
            // 同一键命中两张表 = DispatchVolley 里先到先得，后者永不执行（m11/m12 同款互斥锁）
            Assert.False(VanillaBeamRules.BeamProfileFor(VanillaAoeCloudRules.MechanicKey).Enabled);
            Assert.False(RootBarrageRules.RootBarrageProfileFor(VanillaAoeCloudRules.MechanicKey).Enabled);
            Assert.False(VanillaAoeCloudRules.CloudProfileFor("S02_volley").Enabled);
            Assert.False(VanillaAoeCloudRules.CloudProfileFor("S05_volley").Enabled);
        }

        // ---------- ⑤ 数据锁（CSV 行出处） ----------

        [Fact]
        public void MechanicCd_IsTheCoreConstant_AndBorrowRowIsOffCadence()
        {
            // 【S 系落库波 2026-12-07】旧口径是「借行 cd 列 = 机制 CD 常量」（同一行两处口径互校）。
            // 新库借行 `S03_A08a`（#8 邪骨蚀息）cd = 12，而毒云机制 CD 恒 28（真身机制 CD 不参与缩放，
            // 单源 = `VanillaAoeCloudRules.MechanicCdSeconds`）⇒ 两者**不再相等**是预期：
            // 借行只供 damage 块，节奏归常量。本锁改为「常量仍是 28」+「借行确实存在」。
            Assert.Equal(28f, VanillaAoeCloudRules.MechanicCdSeconds);
            Assert.NotNull(BorrowedRowProbe.Text(VanillaAoeCloudRules.BorrowSkillId));
        }

        [Fact]
        public void ZoneCadence_IsTheCoreConstant_NotTheBorrowRow()
        {
            // 【S 系落库波 2026-12-07】旧口径「8 跳来自借行的 persistent_zone + duration=8 + tick_interval=1」
            // 随 S 系 CSV 退役失效：新库借行 `S03_A08a` 是 instant 瞬时伤害行。毒云的 8 跳节奏**本来**
            // 就由本载体自管（`LegacyZonePlanDoses` / ttl / tick 常量），借行只供 damage 块 ⇒ 本条改锁常量面。
            Assert.Equal(8f, VanillaAoeCloudRules.LegacyZonePlanDoses);
            string[] row = CsvRow(VanillaAoeCloudRules.BorrowSkillId);
            Assert.Equal("instant", row[1]);
        }

        [Fact]
        public void BorrowRow_DamagePayload_IsPoisonType()
        {
            // 毒云 = poison 伤害类型（原版 attackStatusEffect 为空 ⇒ 毒不是 SE）。
            // S 系落库波：借行已换到新库 #8 邪骨蚀息（poison），payload 仍是 `damage:scale=1,type=poison`。
            string[] row = CsvRow(VanillaAoeCloudRules.BorrowSkillId);
            Assert.Contains("damage:", row[3]);
            Assert.Contains("type=poison", row[3]);
        }

        [Fact]
        public void MechanicCdOverride_IsWiredForTheKey()
        {
            // T4-a（需求 truebody-v1 §E1-b）：特殊机制 CD **不参与缩放**——无论本次真身时长是 25s 还是 300s，
            // 毒云恒 28s / 陨石恒 300s / S08 横扫恒 3s；只有默认 6s 档会随 时长×0.10 缩放。
            foreach (float duration in new[] { 1f, 25f, 60f, 120f, 300f, 3600f })
            {
                Assert.Equal(VanillaAoeCloudRules.MechanicCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", VanillaAoeCloudRules.MechanicKey, duration));
                Assert.Equal(MeteorDescentRules.MeteorDescentCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S07", "S07_meteor", duration));
                Assert.Equal(FrozenKingSkillRules.SweepMechanicCdSeconds,
                    BossMechanicRules.ResolveMechanicCdSecondsForKey("S08", FrozenKingSkillRules.SweepMechanicKey, duration));
            }
            // 守护：覆盖表不得污染其它键（d=25s 帧下 普通机制仍 6s，与改前逐位一致）
            // K-B14 后 S03_summon 已进覆盖表（=60s，见 BossSummonBalanceBa0Tests.O23）；守护改用非召唤键 S03_zone。
            Assert.Equal(BossMechanicRules.MechanicCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", "S03_zone", 25f));
            Assert.Equal(BossMechanicRules.MechanicCdSeconds,
                BossMechanicRules.ResolveMechanicCdSecondsForKey("S03", "不存在的键", 25f));
        }
    }
}
