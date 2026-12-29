using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // m14 S05「火焰新星」原版 Aoe 载体直放 · 片 1：常量 / 参数档 / 跳伤换算 / 借用行数据锁。
    //
    // 锁面：
    //   ① 原版保真常量（prefab 名 aoe_nova / 半径 10 / ttl 10 / 跳间隔 1 / 落点 4.51m·0.36m /
    //      可闪避·不可格挡 / 推力 0 / 背刺 1 / 借用行 S05_A06 / 机制键 S05_nova）；
    //   ② 载体实例字段口径（`useAttackSettings`=true 翻 1、友军伤害 false、敌人 true、自己 false）——
    //      这四项是「吃注入 / 不误伤队友」的成立前提，写错一处就是行为级事故；
    //   ③ 跳数派生（ttl ÷ 跳间隔 = 10，且**不另存一份常量**）+ 单跳换算边界（NaN/±Inf/≤0 归零、
    //      跳数 ≤0 回落派生跳数、10 跳求和等值还原 1 倍计划总量）；
    //   ④ 参数档命中：只有 S05_nova 启用，其余键（齐射/障碍/领域/兽机制/大小写差异）回落禁用档；
    //      且该键必须在 BossMechanicRules 里登记为 Nova 类（防「表里写了但永不触发」）；
    //   ⑤ 借用行数据锁：S05_A06 必须在 active 表、带 damage 块，且**不声明**运行时未复刻的四类解析
    //      （base/reaction/falloff/stagger/knockback）+ 不声明 suppress_vanilla_ms；
    //   ⑥ 交叉锁：档内 BorrowSkillId == TrueBodyInputRules S05 槽 1 绑定的 SkillId（防「档里写了没人消费」）。
    // 运行时装配（实例化 / 翻字段 / Setup / 演出 / 销毁链）留端内验证，源码锁见 VanillaNovaWiringLockTests。
    public sealed class VanillaNovaRulesTests
    {
        // ============================================================================================
        // 1. 原版保真常量锁
        // ============================================================================================

        [Fact]
        public void Constants_KeepVanillaFidelityValues()
        {
            Assert.Equal("aoe_nova", VanillaNovaRules.PrefabName);
            Assert.Equal(10f, VanillaNovaRules.RadiusMeters, 4);
            Assert.Equal(10f, VanillaNovaRules.TtlSeconds, 4);
            Assert.Equal(1f, VanillaNovaRules.HitIntervalSeconds, 4);
            Assert.Equal(4.51f, VanillaNovaRules.ForwardOffsetMeters, 4);
            Assert.Equal(0.36f, VanillaNovaRules.HeightMeters, 4);
            Assert.True(VanillaNovaRules.Dodgeable);
            Assert.False(VanillaNovaRules.Blockable);
            Assert.Equal(0f, VanillaNovaRules.AttackForce, 4);
            Assert.Equal(1f, VanillaNovaRules.BackstabBonus, 4);
            Assert.Equal("S05_A08a", VanillaNovaRules.BorrowSkillId);   // S 系落库波：新库 #8 亚格焰息（唯一 fire damage 行）
            Assert.Equal("S05_nova", VanillaNovaRules.MechanicKey);
        }

        [Fact]
        public void PresentationPrefabs_AreVanillaNovaFxAndVoice()
        {
            // fx_goblinking_nova = 视觉（7 PS + 蓝点光）；fx_goblinking_vo_nova = **纯音频**（零 PS）。
            // 两条都是 GoblinKing_Nova 武器上的原版演出资产，不是自造特效名。
            Assert.Equal("fx_goblinking_nova", VanillaNovaRules.FxPrefab);
            Assert.Equal("fx_goblinking_vo_nova", VanillaNovaRules.VoicePrefab);
            Assert.Equal(11f, VanillaNovaRules.PresentFxLifetimeSeconds, 4);
            Assert.Equal(11f, VanillaNovaRules.BackupLifetimeSeconds, 4);
        }

        // ============================================================================================
        // 2. 载体实例字段口径（翻 useAttackSettings / 联机安全三连）
        // ============================================================================================

        [Fact]
        public void UseAttackSettings_IsFlippedOnInstance()
        {
            // 取证：aoe_nova prefab 的 m_useAttackSettings=0；而 Aoe.Setup:531 只在它为真时
            // 才把注入的 HitData 抄进实例（m_damage/m_blockable/m_dodgeable/m_attackForce/...）——不翻就永远 fire=100。
            Assert.True(VanillaNovaRules.UseAttackSettings,
                "aoe_nova 必须实例翻 m_useAttackSettings=1，否则武魂伤害注入整份被忽略");
        }

        [Fact]
        public void HostilityFields_DoNotHitFriendliesOrSelf()
        {
            // 原版 prefab 是 Boss 丢给玩家吃的（m_hitFriendly 默认为真）；真身玩家施放时必须显式关掉，
            // 否则队友/驯服动物会被每秒 1 跳的火场烧。这条是联机安全硬要求，不是手感项。
            Assert.False(VanillaNovaRules.HitFriendly, "真身火场不得误伤队友/驯服动物");
            Assert.True(VanillaNovaRules.HitEnemy, "真身火场必须能烧敌人");
            Assert.False(VanillaNovaRules.HitOwner, "真身火场不得烧施法者自己");
        }

        [Fact]
        public void TotalPlanMultiplier_IsFivePointTwo_ForLegacySlot1Output()
        {
            // 尘 2026-12 平衡裁决 B1：旧槽 1（S05_A06 火灵熔爆）的输出 = damage 块 1 份 +
            // dot 块（scale=0.7 × 6 跳 = 4.2 份）≈ 5.2 份；本载体不复刻 dot（否则与原版 Aoe 每跳结算双写）
            // ⇒ 用 5.2 倍把「站满 10 秒」补回旧槽 1 的量级。改这个值 = 改 Boss 强度，须重新拍板。
            Assert.Equal(5.2f, VanillaNovaRules.TotalPlanMultiplier, 4);
        }

        [Fact]
        public void TotalPlanMultiplier_IsTheCoreConstant_NotDerivedFromBorrowRow()
        {
            // 【S 系落库波 2026-12-07】旧口径从借行 `S05_A06`（火灵熔爆，damage + dot）复算倍率 = 1 + 4.2 = 5.2。
            // 新借行 `S05_A08a`（#8 亚格焰息）**只有一块 damage**（无 dot）⇒ 倍率不再能从行内推导，
            // 它作为「等值配平常量」单源在本档（改动必须走本档常量，不许偷偷乘系数）。
            string row = ActiveRow(VanillaNovaRules.BorrowSkillId);
            Assert.NotNull(row);
            Assert.Contains("damage:", row);
            Assert.DoesNotContain("dot:", row);
            // 常量仍是 5.2（火灵熔爆时代的等值配平值）；本条锁它的唯一来源与数值，不给「行内推导」留第二口径。
            Assert.Equal(5.2f, VanillaNovaRules.TotalPlanMultiplier, 4);
        }

        /// <summary>从 CSV 行的 `marker` 段落里取 `key=` 后的浮点值（找不到返回 0）。</summary>
        private static float ParseParam(string row, string marker, string key)
        {
            int at = row.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return 0f;
            int k = row.IndexOf(key, at, StringComparison.Ordinal);
            if (k < 0) return 0f;
            int start = k + key.Length;
            int end = start;
            while (end < row.Length && (char.IsDigit(row[end]) || row[end] == '.')) end++;
            float v;
            return float.TryParse(row.Substring(start, end - start),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0f;
        }

        // ============================================================================================
        // 3. 跳数派生 + 单跳换算边界
        // ============================================================================================

        [Fact]
        public void TickCount_DerivedFromTableTimes_IsTen()
        {
            // 跳数**从档内 ttl/hitInterval 派生**（不另存 TickCount 常量 ⇒ 参数单源）
            Assert.Equal(10, VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds));
        }

        [Theory]
        [InlineData(0f, 1f)]
        [InlineData(-10f, 1f)]
        [InlineData(10f, 0f)]
        [InlineData(10f, -1f)]
        [InlineData(float.NaN, 1f)]
        [InlineData(10f, float.NaN)]
        [InlineData(float.PositiveInfinity, 1f)]
        public void TickCount_IllegalTimes_FallsBackToOne(float ttl, float interval)
        {
            Assert.Equal(1, VanillaNovaRules.TickCountFor(ttl, interval));
        }

        [Theory]
        [InlineData(1000f, 10, 100f)]
        [InlineData(10f, 10, 1f)]
        [InlineData(3.5f, 10, 0.35f)]
        public void PerTickDamage_SplitsTotalEvenly(float total, int ticks, float expected)
        {
            Assert.Equal(expected, VanillaNovaRules.PerTickDamage(total, ticks), 6);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-12f)]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void PerTickDamage_IllegalTotal_ReturnsZero(float total)
        {
            Assert.Equal(0f, VanillaNovaRules.PerTickDamage(total, 10), 6);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void PerTickDamage_NonPositiveTickCount_FallsBackToDerivedCount(int ticks)
        {
            // 跳数非法 ⇒ 回落派生跳数（10），不是「除以 0」也不是「除以 1」
            Assert.Equal(100f, VanillaNovaRules.PerTickDamage(1000f, ticks), 6);
        }

        [Fact]
        public void PerTickDamage_TenTicksSumBackToEffectiveTotal()
        {
            // 「总量等值」的算术自证：站满全程 10 跳 = 有效总量 = 5.2 × 计划 damage 块（容差 1e-2）
            const float planTotal = 1234.5678f;
            int ticks = VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds);
            float effective = planTotal * VanillaNovaRules.TotalPlanMultiplier;
            float per = VanillaNovaRules.PerTickDamage(effective, ticks);
            float sum = 0f;
            for (int i = 0; i < ticks; i++) sum += per;
            Assert.Equal(effective, sum, 2);
            Assert.Equal(5.2f * planTotal, sum, 1);
            // 反证：既不是 1 倍计划（漏掉 dot 补偿），也不是每跳一份计划（那会变成 10 倍）
            Assert.NotEqual(planTotal, sum, 1);
            Assert.NotEqual(10f * planTotal, sum, 1);
        }

        // ============================================================================================
        // 3b. 跳数语义实例钉住（m14 端内回归 FAIL2 收敛项）
        // ============================================================================================

        [Fact]
        public void HitAfterTtl_IsOff_SoStandingFullTimeLandsExactlyTickCount()
        {
            // 原版 `Aoe.CustomFixedUpdate` 尾部：ttl 归零时 `if (m_hitAfterTtl) Initiate();` 再补一跳。
            // 摊分口径按 10 跳算，若载体补跳就会多整整一跳（总量 = 设计 11/10）。故本档必须钉 false。
            Assert.False(VanillaNovaRules.HitAfterTtl);
            Assert.Equal(10, VanillaNovaRules.TickCountFor(VanillaNovaRules.TtlSeconds, VanillaNovaRules.HitIntervalSeconds));
        }

        // ============================================================================================
        // 4. 参数档命中 / 回落 + 机制表登记
        // ============================================================================================

        [Fact]
        public void NovaProfileFor_S05Nova_IsEnabledWithTableValues()
        {
            VanillaNovaProfile p = VanillaNovaRules.NovaProfileFor(VanillaNovaRules.MechanicKey);

            Assert.True(p.Enabled, "S05_nova 应启用原版 Aoe 载体");
            Assert.Equal(VanillaNovaRules.PrefabName, p.PrefabName);
            Assert.Equal(VanillaNovaRules.RadiusMeters, p.RadiusMeters, 4);
            Assert.Equal(VanillaNovaRules.TtlSeconds, p.TtlSeconds, 4);
            Assert.Equal(VanillaNovaRules.HitIntervalSeconds, p.HitIntervalSeconds, 4);
            Assert.Equal(VanillaNovaRules.ForwardOffsetMeters, p.ForwardOffsetMeters, 4);
            Assert.Equal(VanillaNovaRules.HeightMeters, p.HeightMeters, 4);
            Assert.Equal(VanillaNovaRules.TotalPlanMultiplier, p.TotalPlanMultiplier, 4);
            Assert.Equal(VanillaNovaRules.Dodgeable, p.Dodgeable);
            Assert.Equal(VanillaNovaRules.Blockable, p.Blockable);
            Assert.Equal(VanillaNovaRules.AttackForce, p.AttackForce, 4);
            Assert.Equal(VanillaNovaRules.BackstabBonus, p.BackstabBonus, 4);
            Assert.Equal(VanillaNovaRules.BorrowSkillId, p.BorrowSkillId);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("S05_volley")]    // 原版光束（VanillaBeamRules）
        [InlineData("S05_obstacle")]  // 天降陨石（BossMeteorProfile）
        [InlineData("S03_zone")]      // 毒域（DdBossZone 程序化）
        [InlineData("S04_volley")]    // 冰晶弹幕
        [InlineData("S02_summon")]    // 招根真单位（非 Nova 档）
        [InlineData("s05_nova")]      // 大小写不同 ⇒ 不算命中（Ordinal 口径）
        public void NovaProfileFor_OtherKeys_AreDisabled(string key)
        {
            VanillaNovaProfile p = VanillaNovaRules.NovaProfileFor(key);

            Assert.False(p.Enabled);
            Assert.Equal("", p.PrefabName);
            Assert.Equal(0f, p.RadiusMeters, 4);
            Assert.Equal(0f, p.TtlSeconds, 4);
            Assert.Equal("", p.BorrowSkillId);
        }

        [Fact]
        public void NovaProfileFor_KeyIsRegisteredInBossMechanicRules_AsNova()
        {
            // 防「表里写了但永不触发」：本档键必须是 BossMechanicRules 已登记的 **Nova** 类机制键
            bool found = false;
            foreach (BossMechanicSpec spec in BossMechanicRules.MechanicFor("S05"))
            {
                if (spec.Key != VanillaNovaRules.MechanicKey) continue;
                found = true;
                Assert.Equal(BossMechanicKind.Nova, spec.Kind);
            }
            Assert.True(found, "S05 机制表里必须有 " + VanillaNovaRules.MechanicKey);
        }

        // ============================================================================================
        // 5. 借用行数据锁
        // ============================================================================================

        [Fact]
        public void BorrowedRow_ExistsInActiveCsv_WithDamageBlock()
        {
            string row = ActiveRow(VanillaNovaRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.Contains("damage:", row);
        }

        [Theory]
        [InlineData("base=")]        // 属性源（SkillPayloadExecutor.ApplyStatBaseRatio）——未复刻
        [InlineData("reaction=")]    // 状态反应乘区（ApplyReactionMultiplier）——未复刻
        [InlineData("falloff=")]     // 范围衰减——未复刻（Aoe 半径内全额，原版语义）
        [InlineData("stagger=")]     // payload 削韧（改用 HitData 默认值）——未复刻
        [InlineData("knockback=")]   // payload 击退（改用 prefab m_attackForce=0）——未复刻
        public void BorrowedRow_MustNotDeclareUnimplementedPayloads(string key)
        {
            string row = ActiveRow(VanillaNovaRules.BorrowSkillId);

            Assert.NotNull(row);
            Assert.DoesNotContain(key, row);
        }

        [Fact]
        public void BorrowedRow_MustNotDeclareSuppressVanillaMs()
        {
            string row = ActiveRow(VanillaNovaRules.BorrowSkillId);

            Assert.NotNull(row);
            // 压制门（CombatPatches.PatchCombatDamageGate）看 SkillHitScope.IsActive，而 scope 不跨帧；
            // 火场跳伤全在施放帧之后 ⇒ 声明 suppress 会把每一跳都抹成 0 伤害。
            Assert.DoesNotContain("suppress_vanilla_ms", row);
        }

        // ============================================================================================
        // 6. 交叉锁：档内 BorrowSkillId ↔ 真身槽 1 绑定（防「档里写了没人消费」）
        // ============================================================================================

        [Fact]
        public void BorrowSkillId_MatchesS05Slot1Binding()
        {
            var binding = TrueBodyInputRules.SlotBinding("S05", 1);

            Assert.NotNull(binding);
            Assert.True(binding.Value.IsMechanic, "S05 槽1 应为机制位（火焰新星）");
            Assert.Equal(VanillaNovaRules.MechanicKey, binding.Value.MechanicKey);
            // 两条链必须指向同一张借用行：机制槽绑定（宿主派单用）↔ 原版载体档（运行时自行兜底用）
            Assert.Equal(VanillaNovaRules.BorrowSkillId, binding.Value.SkillId);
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
