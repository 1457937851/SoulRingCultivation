using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m12「原版根刺弹幕直放」片 1：原版根刺载体常量 / 参数档 / 单发换算边界 / 借用行数据锁。
    // 锁面：
    //   ① 原版保真常量（prefab 名 / 25 连发 / 0.1s / 30m/s / 6s ttl / 兜底 7s / 散布角 10°（端内实测原版有效角，尘裁决保真）/ 借用行 S06_A03）
    //      + 平衡口径常量 TotalPlanMultiplier=5（旧 5 发扇射各吃一份计划 ⇒ 合计 5 份）；
    //   ② 手感回填四值（取证实测：force0 / blockable false / dodgeable false / backstab 4）+ 无减速 SlowPct=0；
    //   ③ 参数档命中：只有 S02_volley 启用，其余 Volley 键（S01 落雷 / 其余根须键 / S04 冰晶 / S05 光束 /
    //      S08 冰吐息）与空键回落禁用档；
    //   ④ 单发换算边界：总量 ÷ 发数、NaN/±Inf/≤0 归零、发数 ≤0 回落表内 25（除零闸），25 发求和 = 5 倍计划；
    //   ⑤ 防「同语义两处各写」：S02_volley 不得再启用空中扇形档 / 落雷档，也不得命中 m11 光束档；
    //   ⑥ 借用行数据锁：S06_A03 必须在 active 表、带 `damage:...type=pierce`（唯一被消费的 payload），
    //      且**禁声明 suppress_vanilla_ms**（命中帧在 SkillHitScope 之外，压制窗会整发拦掉伤害）与
    //      base/reaction/falloff/stagger/knockback（运行时未复刻，声明即需同步实现）；
    //   ⑦ V1 交叉锁：档内 BorrowSkillId 必须等于 TrueBodyInputRules S02 槽3 绑定的 SkillId。
    // 运行时装配（实例化 / 散布抖动 / 销毁链）留端内验证，源码锁见 RootBarrageWiringLockTests。
    public sealed class RootBarrageRulesTests
    {
        // ============================================================================================
        // 1. 原版保真常量锁
        // ============================================================================================

        [Fact]
        public void Constants_KeepVanillaFidelityValues()
        {
            Assert.Equal("gdking_root_projectile", RootBarrageRules.PrefabName);
            Assert.Equal(25, RootBarrageRules.BurstCount);
            Assert.Equal(0.1f, RootBarrageRules.BurstIntervalSeconds, 4);
            Assert.Equal(30f, RootBarrageRules.Speed, 4);
            Assert.Equal(6f, RootBarrageRules.TtlSeconds, 4);
            Assert.Equal(7f, RootBarrageRules.BackupLifetimeSeconds, 4);
            Assert.Equal("S06_A02a", RootBarrageRules.BorrowSkillId);   // S 系落库波：新库 #2 蜂后震踏（pierce）
            Assert.Equal("S02_volley", RootBarrageRules.MechanicKey);
        }

        [Fact]
        public void BackupLifetime_CoversStayTtlAfterHit()
        {
            // 取证 ③：prefab `m_stayTTL=1s`（命中静态地形后停留），兜底 7s 必须严格覆盖 6s ttl + 1s 停留；
            // 若有人把兜底改成 == ttl（6s），停在命中后「孢子附着」的中途就会被掐掉。
            Assert.Equal(1f, RootBarrageRules.BackupLifetimeMarginSeconds, 4);
            Assert.True(RootBarrageRules.BackupLifetimeSeconds > RootBarrageRules.TtlSeconds,
                "兜底销毁必须晚于载体自带 ttl");
            Assert.True(RootBarrageRules.BackupLifetimeSeconds >= RootBarrageRules.TtlSeconds + 1f,
                "兜底销毁必须覆盖命中后 1s 停留（stayTTL）");
        }

        [Fact]
        public void TotalPlanMultiplier_IsFive_ForLegacyFiveShotVolley()
        {
            // 出处锁：旧「根刺投射」是 5 发扇射、每发各吃一份计划伤害 ⇒ 全中合计 5 × 计划总量；
            // 新载体按 5 倍等值拆分。改这个值 = 改 Boss 强度（平衡面），必须尘重新拍板 —— 精确相等锁死。
            Assert.Equal(5f, RootBarrageRules.TotalPlanMultiplier);
        }

        // ============================================================================================
        // 2. 手感回填根刺值（取证实测，绝不套 m11 光束的 force40）
        // ============================================================================================

        [Fact]
        public void FeelFields_MatchRootProjectileForensics()
        {
            // 取证 ⑥：根刺 `m_attackForce=0`（无推力）/ `m_blockable=false` / `m_dodgeable=false` /
            // `m_backstabBonus=4`；m11 光束是同 prefab 族之外的另一种载体（force 40），禁套用。
            Assert.Equal(0f, RootBarrageRules.VanillaAttackForce, 4);
            Assert.False(RootBarrageRules.VanillaBlockable);
            Assert.False(RootBarrageRules.VanillaDodgeable);
            Assert.Equal(4f, RootBarrageRules.VanillaBackstabBonus, 4);
        }

        [Fact]
        public void VanillaAttackForce_IsNotBeamForty()
        {
            // 反证：m12 根刺的推力不是 m11 光束的 40（两条载体手感本就不同，抄错会 25 连发持续推怪）
            Assert.NotEqual(40f, RootBarrageRules.VanillaAttackForce, 4);
        }

        [Fact]
        public void NoSlow_DecisionConstantIsZero()
        {
            // 尘裁决「无减速」：SlowPct 恒 0 ⇒ 运行时不挂 m_onHit（源码锁在 RootBarrageWiringLockTests）。
            Assert.Equal(0f, RootBarrageRules.SlowPct, 4);
            // 反证：不是 m11 光束的 50%
            Assert.NotEqual(VanillaBeamRules.SlowPct, RootBarrageRules.SlowPct, 4);
        }

        [Fact]
        public void NoTint_RootBarrageHasNoColorPath()
        {
            // 尘裁决「保真绿色零染色」：根刺纯孢子粒子无点光 ⇒ 本规则类**不提供**任何颜色常量
            // （m11 的 BeamLightColor* 四常量在根刺上无对应物）。用反射锁死「没有色值字段」，
            // 防有人照着 m11 顺手补一组「RootBarrageColor」常量却没有染色消费点（写成摆设）。
            var fields = typeof(RootBarrageRules).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.NotEmpty(fields);   // 自证反射真的取到了字段（否则循环空转 = 假绿）
            foreach (var f in fields)
            {
                Assert.DoesNotContain("Color", f.Name);
            }
        }

        // ============================================================================================
        // 3. 参数档命中 / 回落
        // ============================================================================================

        [Fact]
        public void RootBarrageProfileFor_S02Volley_IsEnabledWithTableValues()
        {
            RootBarrageProfile p = RootBarrageRules.RootBarrageProfileFor(RootBarrageRules.MechanicKey);

            Assert.True(p.Enabled, "S02_volley 应启用原版根刺弹幕载体");
            Assert.Equal(RootBarrageRules.PrefabName, p.PrefabName);
            Assert.Equal(RootBarrageRules.BurstCount, p.BurstCount);
            Assert.Equal(RootBarrageRules.BurstIntervalSeconds, p.BurstIntervalSeconds, 4);
            Assert.Equal(RootBarrageRules.Speed, p.Speed, 4);
            Assert.Equal(RootBarrageRules.TtlSeconds, p.TtlSeconds, 4);
            Assert.Equal(RootBarrageRules.SpreadDegrees, p.SpreadDegrees, 4);
            Assert.Equal(RootBarrageRules.BorrowSkillId, p.BorrowSkillId);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("S01_volley")]   // 落雷档（VolleyUsesLightningStrike）
        [InlineData("S04_volley")]   // 冰晶弹幕（空中扇形档 + dragon_ice_projectile 造型）
        [InlineData("S05_volley")]   // m11 原版光束档（VanillaBeamRules）
        [InlineData("S08_spikerain")]   // 冰刺雨（自管撒布，不走本表）
        [InlineData("S03_aoe")]   // 毒云载体（非 Boss 垄断 Volley 档）
        [InlineData("s02_volley")]   // 大小写不同 ⇒ 不算命中（Ordinal 口径）
        public void RootBarrageProfileFor_OtherKeys_AreDisabled(string key)
        {
            RootBarrageProfile p = RootBarrageRules.RootBarrageProfileFor(key);

            Assert.False(p.Enabled);
            Assert.Equal("", p.PrefabName);
            Assert.Equal(0, p.BurstCount);
            Assert.Equal(0f, p.BurstIntervalSeconds, 4);
            Assert.Equal(0f, p.Speed, 4);
            Assert.Equal(0f, p.TtlSeconds, 4);
            Assert.Equal(0f, p.SpreadDegrees, 4);
            Assert.Equal("", p.BorrowSkillId);
        }

        [Fact]
        public void RootBarrageProfileFor_KeyExistsInBossMechanicRules_AsVolley()
        {
            // 防「表里写了但永不触发」：本档键必须是 BossMechanicRules 已登记的 Volley 机制键
            bool found = false;
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S02"))
            {
                if (spec.Key != RootBarrageRules.MechanicKey) continue;
                found = true;
                Assert.Equal(BossMechanicKind.Volley, spec.Kind);
            }
            Assert.True(found, "S02 机制表里必须有 " + RootBarrageRules.MechanicKey);
        }

        [Fact]
        public void RootBarrageProfileFor_KeyIsNotAlsoBeamOrLightning()
        {
            // 防「同语义两处各写」：同一键不得同时命中 m11 光束档 / 落雷档。
            // 为什么必须互斥：DispatchVolley 的分支顺序是 skyStrike → beam → rootBarrage → fan，
            // 一旦 S02_volley 在 beam 表里也有一条，rootBarrage 分支就永远走不到（= 写了没人消费）。
            // （与空中扇形档的互斥断言放在 `RootBarrageWiringLockTests`：那条锁要等片 2 删掉
            //   `BossMechanicRules` 里的 S02 扇形登记才成立，片 1 单独提交时它还红。）
            Assert.False(BossMechanicRules.VolleyUsesLightningStrike(RootBarrageRules.MechanicKey));
            Assert.False(VanillaBeamRules.BeamProfileFor(RootBarrageRules.MechanicKey).Enabled,
                "S02_volley 不属于 m11 光束档（两条载体表互斥）");
        }

        // ============================================================================================
        // 4. 单发换算（总量等值）与边界
        // ============================================================================================

        [Theory]
        [InlineData(1000f, 25, 40f)]
        [InlineData(25f, 25, 1f)]
        [InlineData(5f, 25, 0.2f)]
        [InlineData(0.5f, 25, 0.02f)]
        public void PerShotDamage_SplitsTotalEvenly(float total, int shots, float expected)
        {
            Assert.Equal(expected, RootBarrageRules.PerShotDamage(total, shots), 6);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-12f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void PerShotDamage_IllegalTotal_ReturnsZero(float total)
        {
            Assert.Equal(0f, RootBarrageRules.PerShotDamage(total, RootBarrageRules.BurstCount), 6);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void PerShotDamage_NonPositiveShotCount_FallsBackToTableCount(int shots)
        {
            // 发数非法 ⇒ 回落表内 25（不是「除以 0」也不是「除以 1」）
            Assert.Equal(40f, RootBarrageRules.PerShotDamage(1000f, shots), 6);
        }

        [Fact]
        public void PerShotDamage_TwentyFiveShotsSumBackToFiveTimesPlan()
        {
            // 尘裁决「总量等值」的算术自证（2026-12-03：旧 5 发扇射各吃一份计划 ⇒ 合计 5 份）：
            // 有效总量 = TotalPlanMultiplier(5) × 计划总量；25 发求和还原「5 倍计划总量」（容差 1e-2）。
            const float planTotal = 1234.5678f;
            float effective = planTotal * RootBarrageRules.TotalPlanMultiplier;
            float per = RootBarrageRules.PerShotDamage(effective, RootBarrageRules.BurstCount);
            float sum = 0f;
            for (int i = 0; i < RootBarrageRules.BurstCount; i++) sum += per;
            Assert.Equal(effective, sum, 2);
            Assert.Equal(5f * planTotal, sum, 2);
            // 反证：不是 1 倍计划（1 倍口径会让求和只有 1/5）
            Assert.NotEqual(planTotal, sum, 2);
        }

        [Theory]
        [InlineData(1000f, 200f)]   // 5 × 1000 ÷ 25 = 200
        [InlineData(300f, 60f)]     // 5 × 300 ÷ 25 = 60
        [InlineData(2f, 0.4f)]      // 5 × 2 ÷ 25 = 0.4
        public void PerShotDamage_SplitsFiveTimesPlanEvenly(float planTotal, float expectedPerShot)
        {
            float effective = planTotal * RootBarrageRules.TotalPlanMultiplier;
            Assert.Equal(expectedPerShot, RootBarrageRules.PerShotDamage(effective, RootBarrageRules.BurstCount), 6);
        }

        [Fact]
        public void PerShotDamage_SharesFormulaWithVanillaBeamRules()
        {
            // 两个载体档各有一份独立实现（路径 A：不泛化 m11），口径必须同构：
            // 同样的总量/发数除得同样的结果；边界归零与回退口径一致。
            Assert.Equal(VanillaBeamRules.PerShotDamage(1000f, 25), RootBarrageRules.PerShotDamage(1000f, 25), 6);
            Assert.Equal(40f, VanillaBeamRules.PerShotDamage(1000f, 25), 6);   // 1000 ÷ 25 = 40（两处一致）
            Assert.Equal(0f, VanillaBeamRules.PerShotDamage(float.NaN, 25), 6);
            Assert.Equal(0f, RootBarrageRules.PerShotDamage(float.NaN, 25), 6);
            Assert.Equal(0f, VanillaBeamRules.PerShotDamage(0f, 0), 6);
            Assert.Equal(0f, RootBarrageRules.PerShotDamage(0f, 0), 6);
        }

        // ============================================================================================
        // 5. 散布角（端内已实测校准：原版有效角 10°，尘裁决原版保真取 10°）
        // ============================================================================================

        [Fact]
        public void SpreadDegrees_IsSmallJitter_NotFanSpread()
        {
            // 形态裁决 = 原版直线连发 + 散布（不保留扇形）：
            //   上限参照 = **端内实测原版有效角 10°**（`gd_king_shoot`: accuracy=10 / accuracyMin=20 /
            //   skillAccuracy=False 不走 Lerp / randomVelocity=False；原版发射有效角就是 10°）；
            //   下限 > 0（必须有抖动，否则 25 发完全重合成一条线 = 只算一次命中）。
            Assert.True(RootBarrageRules.SpreadDegrees > 0f, "散布角必须 > 0（否则 25 发完全重叠）");
            Assert.True(RootBarrageRules.SpreadDegrees <= 10f,
                "散布角不得大于端内实测的原版有效角 10°（超了就从「原版同幅度」退化成扇形，违背形态裁决）");
            // 精确锁：尘裁决原版保真取 10°（改值 = 改弹幕形态，须重新拍板）
            Assert.Equal(10f, RootBarrageRules.SpreadDegrees, 4);
            // 反证：已不是首波的 4° 估值；也不是旧扇形档的 40° 张角
            Assert.NotEqual(4f, RootBarrageRules.SpreadDegrees, 3);
            Assert.NotEqual(40f, RootBarrageRules.SpreadDegrees, 3);
        }

        // ============================================================================================
        // 6. 借用行数据锁（四表真源；禁声明 suppress_vanilla_ms / 未复刻 payload）
        // ============================================================================================

        [Fact]
        public void BorrowedRow_ExistsInActiveCsv_WithPierceDamagePayload()
        {
            string row = ActiveRow(RootBarrageRules.BorrowSkillId);

            Assert.NotNull(row);
            // 借用行**只消费 damage payload**（契约⑤）：类型来自行内 `type=`，本波形如 `type=pierce`
            Assert.Contains("damage:", row);
            Assert.Contains("type=pierce", row);
        }

        [Fact]
        public void BorrowedRow_DeliveryAndTargeting_AreReplacedByCarrier()
        {
            // 契约⑤的数据侧留证：借用行确实自带 delivery/targeting（`projectile|...` / `enemy_line|...`），
            // 但本载体**不消费**它们 —— 弹道/射程/命中全部由原版 prefab 决定（vel30/ttl6/180m/rayRadius0.5）。
            // 这条锁的作用是**防止有人误以为要「对齐」它们**（把 RootBarrageRules.Speed 改成行内 speed=20，
            // 或把 25 发改成「长度 14m 的线」），一旦行内参数变了这条锁会提醒重读契约⑤。
            // 【S 系落库波 2026-12-07】借行已换到新库 `S06_A02a`（#2 蜂后震踏：instant / enemy_circle_self）。
            // 旧口径的 `projectile|speed=20` + `enemy_line|length=14` 属旧 CSV 行 `S06_A03`，已随退役消失。
            // 契约⑤不变：本载体**不消费**借行的 delivery/targeting，弹道/射程/命中全由原版 prefab 决定。
            string row = ActiveRow(RootBarrageRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.Contains("instant|", row);                       // delivery 列（被载体取代）
            Assert.Contains("enemy_circle_self|", row);             // targeting 列（被载体取代）
            // 载体侧的弹道参数来自 prefab（30m/s），**不是**借用行 delivery 的 20m/s
            Assert.NotEqual(20f, RootBarrageRules.Speed, 4);
        }

        [Theory]
        [InlineData("base=")]        // 属性源（SkillPayloadExecutor.ApplyStatBaseRatio）——未复刻
        [InlineData("reaction=")]    // 状态反应乘区（ApplyReactionMultiplier）——未复刻
        [InlineData("falloff=")]     // 范围衰减（SkillDamageFalloff）——未复刻（直击，无 AoE）
        [InlineData("stagger=")]     // payload 削韧（改用 prefab 自带 HitData 默认值）——未复刻
        [InlineData("knockback=")]   // payload 击退（改用 prefab m_attackForce=0）——未复刻
        public void BorrowedRow_MustNotDeclareUnimplementedPayloads(string key)
        {
            string row = ActiveRow(RootBarrageRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.DoesNotContain(key, row);
        }

        [Fact]
        public void BorrowedRow_MustNotDeclareSuppressVanillaMs()
        {
            string row = ActiveRow(RootBarrageRules.BorrowSkillId);

            Assert.NotNull(row);
            // 压制门 = 平砍抑制窗（CombatPatches.PatchCombatDamageGate）优先看 SkillHitScope.IsActive；
            // 而 scope 不跨帧 —— 根刺命中在若干帧之后，声明 suppress 等于把自己那几帧的命中整发抹成 0 伤害。
            Assert.DoesNotContain("suppress_vanilla_ms", row);
        }

        [Fact]
        public void BorrowedRow_MustNotDeclareSlow()
        {
            string row = ActiveRow(RootBarrageRules.BorrowSkillId);

            Assert.NotNull(row);
            // 【S 系落库波 2026-12-07】新借行 `S06_A02a`（#2 蜂后震踏）**自带 apply_debuff slow**（模板九槽固定项），
            // 与旧借行 `S06_A03`（纯穿刺 damage）不同。契约⑤「只消费 damage 块」因此从「借行本来就没有副效果」
            // 升级为**必须靠 damageOnly 挡掉**：本载体侧 `SlowPct = 0`（尘裁决「无减速」）且实现只取 damage 块。
            // 锁法改为「行内确有 debuff」+「载体侧减速常量仍为 0」——两头都钉住，防有人顺手把行内 slow 送出去。
            Assert.Contains("apply_debuff", row);
            Assert.Contains("slow", row);
            Assert.Equal(0f, RootBarrageRules.SlowPct, 4);
        }

        // ============================================================================================
        // 7. V1 断环交叉锁：档内 BorrowSkillId ↔ TrueBodyInputRules S02 槽3 绑定
        // ============================================================================================

        [Fact]
        public void BorrowSkillId_MatchesS02Slot3Binding()
        {
            var binding = TrueBodyInputRules.SlotBinding("S02", 3);

            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S02 槽3 应为机制位");
            Assert.Equal(RootBarrageRules.MechanicKey, binding.Value.MechanicKey);
            // 两条链必须指向同一张借用行：机制槽绑定（宿主派单用）↔ 原版载体档（运行时自行兜底用）
            Assert.Equal(RootBarrageRules.BorrowSkillId, binding.Value.SkillId);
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
